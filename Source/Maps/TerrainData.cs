using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A generated heightfield: pure data, no collision logic. Samples sit on a regular grid,
/// x = <see cref="OriginX"/> + i * <see cref="Cell"/>, z = <see cref="OriginZ"/> + j * <see cref="Cell"/>,
/// stored row by row in <see cref="Heights"/> (index j * CountX + i), with one <see cref="TerrainMaterial"/> per sample.
/// Between samples the surface is bilinear. This is everything a physics engine needs to build its own
/// heightfield shape (e.g. a Jolt HeightFieldShape: square, so pad to max(CountX, CountZ) rounded up to its block size,
/// offset = (OriginX, 0, OriginZ), scale = (Cell, 1, Cell); Jolt triangulates cells, which differs from bilinear by a few
/// centimetres on smooth ground).
/// </summary>
public sealed class TerrainData
{
    public readonly int CountX, CountZ;
    public readonly float Cell, OriginX, OriginZ;

    /// <summary>Raw heights in metres, row-major (j * CountX + i). Multiples of 1/1024 m.</summary>
    public readonly float[] Heights;

    /// <summary>Surface type per sample (<see cref="TerrainMaterial"/>), same layout as <see cref="Heights"/>.</summary>
    public readonly byte[] MaterialIds;

    /// <summary>
    /// Lowest and highest ground. <see cref="MinHeight"/> includes hole and cave floors (so clamps never push anyone up
    /// out of a cave); <see cref="MaxHeight"/> is the highest surface sample.
    /// </summary>
    public readonly float MinHeight, MaxHeight;

    public readonly TerrainSurface Surface;

    /// <summary>Holes and caves (null: none, the plain heightfield it always was). See <see cref="TerrainVoids"/>.</summary>
    public readonly TerrainVoids? Voids;

    /// <summary>FNV-1a fingerprint of the grid size, heights and materials (part of <see cref="Map.ContentHash"/>).</summary>
    public readonly uint Hash;

    /// <summary>
    /// A streamed terrain (<see cref="TerrainSpec.Stream"/>): the heights and materials live in tiles made on demand, and
    /// <see cref="Heights"/> and <see cref="MaterialIds"/> are empty. Read samples through <see cref="Height"/>,
    /// <see cref="Material"/> and <see cref="CellCorners"/>, which work for both kinds.
    /// </summary>
    public readonly TerrainStream? Stream;

    /// <summary>Is this a streamed terrain (no whole grid in memory)?</summary>
    public bool IsStreamed => Stream != null;

    public float MaxX => OriginX + (CountX - 1) * Cell;
    public float MaxZ => OriginZ + (CountZ - 1) * Cell;

    public TerrainData(int countX, int countZ, float cell, float originX, float originZ, float[] heights, byte[] materials, TerrainSurface surface,
        TerrainVoids? voids = null)
    {
        if (countX < 2 || countZ < 2 || heights.Length != countX * countZ || materials.Length != heights.Length)
            throw new ArgumentException("terrain grid size doesn't match its data");
        CountX = countX;
        CountZ = countZ;
        Cell = cell;
        OriginX = originX;
        OriginZ = originZ;
        Heights = heights;
        MaterialIds = materials;
        Surface = surface;
        Voids = voids;
        MinHeight = heights.Min();
        MaxHeight = heights.Max();
        if (voids != null)
        {
            if (voids.Kinds.Length != (countX - 1) * (countZ - 1) || voids.Floor.Length != heights.Length || voids.Ceiling.Length != heights.Length)
                throw new ArgumentException("terrain hole data doesn't match its grid");
            MinHeight = MathF.Min(MinHeight, voids.MinFloor);
        }
        Hash = ComputeHash();
    }

    /// <summary>A streamed terrain (<see cref="TerrainStream.Create"/>): sizes and bounds from the stream, no grid.</summary>
    internal TerrainData(TerrainStream s)
    {
        Stream = s;
        CountX = s.Nx;
        CountZ = s.Nz;
        Cell = (float)s.Cell;
        OriginX = (float)s.Ox;
        OriginZ = (float)s.Oz;
        Heights = [];
        MaterialIds = [];
        Surface = s.Spec.Surface;
        MinHeight = s.MinHeight;
        MaxHeight = s.MaxHeight;
        Hash = s.Hash();
    }

    public float Height(int i, int j) => Stream is { } s ? s.Height(i, j) : Heights[j * CountX + i];

    /// <summary>Surface type of sample (i, j) (<see cref="TerrainMaterial"/>).</summary>
    public byte Material(int i, int j) => Stream is { } s ? s.Material(i, j) : MaterialIds[j * CountX + i];

    /// <summary>The surface heights at cell (i, j)'s corners: (i, j), (i + 1, j), (i, j + 1), (i + 1, j + 1).</summary>
    public void CellCorners(int i, int j, out float h00, out float h10, out float h01, out float h11)
    {
        if (Stream is { } s)
        {
            s.Corners(i, j, out h00, out h10, out h01, out h11);
            return;
        }
        var k = j * CountX + i;
        h00 = Heights[k];
        h10 = Heights[k + 1];
        h01 = Heights[k + CountX];
        h11 = Heights[k + CountX + 1];
    }

    private float SurfaceAt(int i, int j, float tx, float tz)
    {
        CellCorners(i, j, out var h00, out var h10, out var h01, out var h11);
        return (h00 * (1 - tx) + h10 * tx) * (1 - tz) + (h01 * (1 - tx) + h11 * tx) * tz;
    }

    private Vector3 SurfaceNormal(int i, int j, float tx, float tz)
    {
        CellCorners(i, j, out var h00, out var h10, out var h01, out var h11);
        var dx = ((h10 - h00) * (1 - tz) + (h11 - h01) * tz) / Cell;
        var dz = ((h01 - h00) * (1 - tx) + (h11 - h10) * tx) / Cell;
        return Vector3.Normalize(new Vector3(-dx, 1, -dz));
    }

    // ---- Dug ground (TerrainEdits.cs): runtime changes, never baked or fingerprinted ----------------------

    [NotBaked]
    private TerrainEdits? _edits;

    /// <summary>The ore under this ground (the Sandbox resource field, set when it is made): dug faces through a body draw in its colour.</summary>
    [NotBaked]
    public IOreShade? OreShade;

    /// <summary>This terrain's dug ground (made on first use; untouched ground costs nothing).</summary>
    public TerrainEdits Edits => _edits ??= new TerrainEdits(this);

    /// <summary>Has floating islands ("island" features: TerrainIslands.cs), which live in the dug ground (<see cref="Edits"/> makes them).</summary>
    public bool HasIslands => Stream is { } s && s.Spec.Features.Exists(static f => f.Type == "island");

    /// <summary>The dug ground if any was ever made (null on maps nobody has dug).</summary>
    public TerrainEdits? EditsIfMade => _edits;

    /// <summary>The lowest ground can be: <see cref="MinHeight"/>, or bedrock once anything has been dug.</summary>
    public float LowestGround => _edits is { Any: true } e ? e.Bedrock : MinHeight;

    /// <summary>The highest ground can be: <see cref="MaxHeight"/>, or the top of whatever was filled or floats over it (anything asking "can this reach the ground?" asks this).</summary>
    public float HighestGround => _edits?.Highest ?? MaxHeight;

    /// <summary>Has any ground been dug (so every query must look at the dug columns too)?</summary>
    public bool IsDug => _edits is { Any: true };

    /// <summary>The solid spans of the dug column at (x, z); false where the ground is the map's own.</summary>
    private bool DugColumn(float x, float z, out ReadOnlySpan<float> spans)
    {
        if (_edits is { Any: true } e)
            return e.TryColumn(x, z, out spans);
        spans = default;
        return false;
    }

    /// <summary><see cref="DugColumn(float, float, out ReadOnlySpan{float})"/>, and the column's top right at (x, z) (its highest span ends there: <see cref="GroundTops"/>).</summary>
    private bool DugColumn(float x, float z, out ReadOnlySpan<float> spans, out float top)
    {
        if (_edits is { Any: true } e)
            return e.TryColumn(x, z, out spans, out top);
        spans = default;
        top = 0;
        return false;
    }

    /// <summary>The dug column at (x, z) as the joined skin has it right there (every span end sloping: <see cref="GroundSkin"/>), in <paramref name="into"/>; false where the ground is the map's own.</summary>
    private bool DugSkin(float x, float z, Span<float> into, out ReadOnlySpan<float> spans)
    {
        if (_edits is { Any: true } e)
            return e.TrySkin(x, z, into, out spans);
        spans = default;
        return false;
    }

    /// <summary>The map's own ground top at (x, z), ignoring anything dug: the surface, or in a hole its floor.</summary>
    public float BaseGroundTop(float x, float z)
    {
        Locate(x, z, out var i, out var j, out var tx, out var tz);
        var k = j * CountX + i;
        if (Voids != null && Voids.Kinds[j * (CountX - 1) + i] == TerrainVoids.Open)
            return Bilerp(Voids.Floor, k, tx, tz);
        return SurfaceAt(i, j, tx, tz);
    }

    /// <summary>
    /// Bilinear height at a world position (clamped to the grid's edge): the terrain surface, or in a hole the floor under
    /// it (the next surface down). Over a roofed cave this is the surface on top; see <see cref="GroundBelow"/>.
    /// </summary>
    public float Sample(float x, float z)
    {
        if (DugColumn(x, z, out _, out var dugTop))
            return dugTop;
        Locate(x, z, out var i, out var j, out var tx, out var tz);
        var k = j * CountX + i;
        if (Voids != null && Voids.Kinds[j * (CountX - 1) + i] == TerrainVoids.Open)
            return Bilerp(Voids.Floor, k, tx, tz);
        return SurfaceAt(i, j, tx, tz);
    }

    /// <summary>Surface normal of the bilinear patch at a world position (in a hole: of the floor under it).</summary>
    public Vector3 SampleNormal(float x, float z)
    {
        if (DugColumn(x, z, out _))
            return _edits!.NormalAt(x, z, float.PositiveInfinity); // dug ground: its top's slope (GroundTops)
        Locate(x, z, out var i, out var j, out var tx, out var tz);
        var k = j * CountX + i;
        if (Voids != null && Voids.Kinds[j * (CountX - 1) + i] == TerrainVoids.Open)
            return PatchNormal(Voids.Floor, k, tx, tz);
        return SurfaceNormal(i, j, tx, tz);
    }

    private Vector3 PatchNormal(float[] a, int k, float tx, float tz)
    {
        var h00 = a[k];
        var h10 = a[k + 1];
        var h01 = a[k + CountX];
        var h11 = a[k + CountX + 1];
        var dx = ((h10 - h00) * (1 - tz) + (h11 - h01) * tz) / Cell;
        var dz = ((h01 - h00) * (1 - tx) + (h11 - h10) * tx) / Cell;
        return Vector3.Normalize(new Vector3(-dx, 1, -dz));
    }

    private float Bilerp(float[] a, int k, float tx, float tz) =>
        (a[k] * (1 - tx) + a[k + 1] * tx) * (1 - tz) + (a[k + CountX] * (1 - tx) + a[k + CountX + 1] * tx) * tz;

    // ---- Holes and caves (all of these answer as plain terrain when Voids is null) ----------------

    /// <summary>Does the map have holes or caves?</summary>
    public bool HasVoids => Voids != null;

    /// <summary>Kind of cell (i, j): <see cref="TerrainVoids.Solid"/>, <see cref="TerrainVoids.Open"/> or <see cref="TerrainVoids.Cave"/>.</summary>
    public byte CellKind(int i, int j) => Voids == null ? TerrainVoids.Solid : Voids.Kinds[j * (CountX - 1) + i];

    /// <summary>Kind of the cell under a world position.</summary>
    public byte KindAt(float x, float z)
    {
        if (Voids == null)
            return TerrainVoids.Solid;
        Locate(x, z, out var i, out var j, out _, out _);
        return Voids.Kinds[j * (CountX - 1) + i];
    }

    /// <summary>Is (x, z) over a hole (no terrain surface there)?</summary>
    public bool IsHole(float x, float z) => KindAt(x, z) == TerrainVoids.Open;

    /// <summary>Is any hole within <paramref name="radius"/> of (x, z) (checked at the centre and 8 points round it)?</summary>
    public bool HoleNear(float x, float z, float radius)
    {
        if (Voids == null || Voids.OpenCells == 0)
            return false;
        if (IsHole(x, z))
            return true;
        for (var a = 0; a < 8; a++)
        {
            var ang = a * (MathF.PI / 4);
            if (IsHole(x + MathF.Cos(ang) * radius, z + MathF.Sin(ang) * radius))
                return true;
        }
        return false;
    }

    /// <summary>
    /// The floor, ceiling and surface heights of the column at (x, z) and its cell kind. In a roofed cave cell where the
    /// ceiling has come down to the floor (a cave wall) <paramref name="hollow"/> is false.
    /// </summary>
    public byte Column(float x, float z, out float floor, out float ceiling, out float top, out bool hollow)
    {
        Locate(x, z, out var i, out var j, out var tx, out var tz);
        return ColumnInCell(i, j, tx, tz, out floor, out ceiling, out top, out hollow);
    }

    /// <summary><see cref="Column"/> for a known cell and a position inside it (0..1).</summary>
    public byte ColumnInCell(int i, int j, float tx, float tz, out float floor, out float ceiling, out float top, out bool hollow)
    {
        if (DugColumn(OriginX + (i + tx) * Cell, OriginZ + (j + tz) * Cell, out _, out var dugTop))
        {
            // Dug ground answers as plain ground at its top (callers that need the spans ask GroundBelow, CeilingAbove, SolidAt).
            top = floor = ceiling = dugTop;
            hollow = false;
            return TerrainVoids.Solid;
        }
        var k = j * CountX + i;
        top = SurfaceAt(i, j, tx, tz);
        floor = ceiling = top;
        hollow = false;
        if (Voids == null)
            return TerrainVoids.Solid;
        var kind = Voids.Kinds[j * (CountX - 1) + i];
        if (kind == TerrainVoids.Solid)
            return kind;
        floor = Bilerp(Voids.Floor, k, tx, tz);
        if (kind == TerrainVoids.Open)
        {
            ceiling = float.PositiveInfinity;
            hollow = true;
            return kind;
        }
        ceiling = Bilerp(Voids.Ceiling, k, tx, tz);
        hollow = ceiling > floor + TerrainVoids.MinGap;
        return kind;
    }

    /// <summary>
    /// The ground under a point at height <paramref name="y"/>: the terrain surface, or in a hole the floor below, or in a
    /// roofed cave the floor when the point is in the cave (below the middle of its roof) and the surface when it's on top.
    /// </summary>
    public float GroundBelow(float x, float z, float y)
    {
        Span<float> skin = stackalloc float[GroundSkin.MaxEnds];
        if (DugSkin(x, z, skin, out var dug))
            return TerrainEdits.GroundBelow(dug, y);
        if (Voids == null)
            return Sample(x, z);
        var kind = Column(x, z, out var floor, out var ceiling, out var top, out var hollow);
        return kind switch
        {
            TerrainVoids.Open => floor,
            TerrainVoids.Cave when hollow && y < (ceiling + top) * 0.5f => floor,
            _ => top,
        };
    }

    /// <summary>The cave ceiling over a point in a cave (below the middle of its roof), else +infinity.</summary>
    public float CeilingAbove(float x, float z, float y)
    {
        Span<float> skin = stackalloc float[GroundSkin.MaxEnds];
        if (DugSkin(x, z, skin, out var dug))
            return TerrainEdits.CeilingAbove(dug, y);
        if (Voids == null)
            return float.PositiveInfinity;
        var kind = Column(x, z, out _, out var ceiling, out var top, out var hollow);
        return kind == TerrainVoids.Cave && hollow && y < (ceiling + top) * 0.5f ? ceiling : float.PositiveInfinity;
    }

    /// <summary>Normal of the surface <see cref="GroundBelow"/> picks.</summary>
    public Vector3 NormalBelow(float x, float z, float y)
    {
        if (DugColumn(x, z, out _))
            return _edits!.NormalAt(x, z, y);
        if (Voids == null)
            return SampleNormal(x, z);
        Locate(x, z, out var i, out var j, out var tx, out var tz);
        var kind = ColumnInCell(i, j, tx, tz, out _, out var ceiling, out var top, out var hollow);
        var k = j * CountX + i;
        if (kind == TerrainVoids.Open || (kind == TerrainVoids.Cave && hollow && y < (ceiling + top) * 0.5f))
            return PatchNormal(Voids.Floor, k, tx, tz);
        return SurfaceNormal(i, j, tx, tz);
    }

    /// <summary>Downward-facing normal of a cave's ceiling at (x, z) (for hits from below).</summary>
    public Vector3 CeilingNormal(float x, float z)
    {
        if (Voids == null)
            return -Vector3.UnitY;
        Locate(x, z, out var i, out var j, out var tx, out var tz);
        return -PatchNormal(Voids.Ceiling, j * CountX + i, tx, tz);
    }

    /// <summary>Is the point inside solid ground (counting holes and caves)?</summary>
    public bool SolidAt(float x, float z, float y)
    {
        Locate(x, z, out var i, out var j, out var tx, out var tz);
        return SolidInCell(i, j, tx, tz, y);
    }

    internal bool SolidInCell(int i, int j, float tx, float tz, float y)
    {
        Span<float> skin = stackalloc float[GroundSkin.MaxEnds];
        if (DugSkin(OriginX + (i + tx) * Cell, OriginZ + (j + tz) * Cell, skin, out var dug))
            return TerrainEdits.Solid(dug, y);
        var kind = ColumnInCell(i, j, tx, tz, out var floor, out var ceiling, out var top, out var hollow);
        return kind switch
        {
            TerrainVoids.Open => y <= floor,
            TerrainVoids.Cave when hollow => y <= floor || (y >= ceiling && y <= top),
            _ => y <= top,
        };
    }

    /// <summary>Cell containing (x, z) and the position inside it (0..1), clamped to the grid.</summary>
    public void Locate(float x, float z, out int i, out int j, out float tx, out float tz)
    {
        var fx = Math.Clamp((x - OriginX) / Cell, 0f, CountX - 1);
        var fz = Math.Clamp((z - OriginZ) / Cell, 0f, CountZ - 1);
        i = Math.Min((int)fx, CountX - 2);
        j = Math.Min((int)fz, CountZ - 2);
        tx = fx - i;
        tz = fz - j;
    }

    /// <summary>Smooth per-sample normal (central differences): used for drawing.</summary>
    public Vector3 VertexNormal(int i, int j)
    {
        var hl = Height(Math.Max(i - 1, 0), j);
        var hr = Height(Math.Min(i + 1, CountX - 1), j);
        var hd = Height(i, Math.Max(j - 1, 0));
        var hu = Height(i, Math.Min(j + 1, CountZ - 1));
        var sx = (Math.Min(i + 1, CountX - 1) - Math.Max(i - 1, 0)) * Cell;
        var sz = (Math.Min(j + 1, CountZ - 1) - Math.Max(j - 1, 0)) * Cell;
        return Vector3.Normalize(new Vector3(-(hr - hl) / sx, 1, -(hu - hd) / sz));
    }

    /// <summary>
    /// Drawing colour of a sample (blended smoothly by slope and height from the <see cref="Surface"/> rules, painted
    /// samples use their material's colour) and how rocky it looks (0-1, picks the cliff texture).
    /// </summary>
    public (Vector3 Color, float Rock) VertexColor(int i, int j) =>
        ColourOf(Surface, VertexNormal(i, j), Height(i, j), Material(i, j), OriginX + i * Cell, OriginZ + j * Cell);

    /// <summary>
    /// <see cref="VertexColor"/> from its inputs: the surface rules, the ground's normal, height and painted material at
    /// (x, z). Shared with the streamed terrain's drawing pages (StreamedTerrainRenderer), which work them out themselves.
    /// A planetoid also gives how wet the ground is and how much scree lies on it, 0 to 1 each (Planetoid.GroundMarks):
    /// wet ground darkens with patches of mud, scree tints gentle ground at a cliff's foot.
    /// </summary>
    /// <para>
    /// <paramref name="strata"/>: NaN works the rock's strata out here with a warp from (x, z); a planetoid passes the warp
    /// from its point's position (<see cref="StrataWarp"/>, as its ground shader does), or +infinity to leave them out
    /// because the shader draws them per pixel (PlanetRenderer).
    /// </para>
    public static (Vector3 Color, float Rock) ColourOf(TerrainSurface s, Vector3 n, float h, byte painted, float x, float z, float wet = 0, float scree = 0, float strata = float.NaN)
    {
        var slope = MathF.Acos(Math.Clamp(n.Y, -1f, 1f)) * (180f / MathF.PI);
        var rock = Smooth((slope - ((float)s.RockSlope - 4f)) / 8f);
        var rockCol = s.Strata != null && (rock > 0 || scree > 0) && !float.IsPositiveInfinity(strata)
            ? StrataRock(s, h, float.IsNaN(strata) ? (float)(s.StrataTilt * TerrainGen.ValueNoise(x / 900.0, z / 900.0, 6151) + s.StrataWobble * TerrainGen.ValueNoise(x / 31.0, z / 31.0, 6152)) : strata)
            : s.Rock;
        Vector3 color;
        if (!PaintedAuto(s, slope, h, painted))
            color = Vector3.Lerp(s.ColorOf((TerrainMaterial)painted), rockCol, rock * 0.6f);
        else
        {
            var dirt = Smooth((slope - ((float)s.DirtSlope - 4f)) / 8f) * (1 - rock);
            var sand = s.SandBelow is { } sb ? Smooth(((float)sb + 0.75f - h) / 1.5f) * (1 - rock - dirt) : 0f;
            var grass = MathF.Max(0, 1 - rock - dirt - sand);
            color = s.Grass * grass + s.Dirt * dirt + rockCol * rock + s.Sand * sand;
            if (s.IcePatches > 0 && grass > 0)
            {
                // Bare ice where the wind scours the snow off: low patches with ragged edges, on gentle ground only.
                var nz = TerrainGen.ValueNoise(x / s.IceScale, z / s.IceScale, 5151) * 0.75 + TerrainGen.ValueNoise(x / (s.IceScale * 0.23), z / (s.IceScale * 0.23), 5152) * 0.25;
                var ice = Smooth(((float)nz - (0.5f - (float)s.IcePatches) * 1.1f) / 0.07f) * grass;
                color = Vector3.Lerp(color, s.Ice, ice);
            }
        }
        if (scree > 0 && rock < 1)
        {
            // Broken rock fallen from the wall above: speckled, thinning out from the foot, on the ground that isn't wall.
            var speck = 0.6f + 0.4f * (float)TerrainGen.ValueNoise(x / 5.0, z / 5.0, 6171);
            var col = s.Scree ?? Vector3.Lerp(rockCol, s.Dirt, 0.25f) * 1.08f;
            color = Vector3.Lerp(color, col, Math.Clamp(scree * speck, 0f, 1f) * 0.85f * (1 - rock));
        }
        if (wet > 0)
        {
            // Mud in patches on gentle wet ground, then everything wet darkens (rock walls less: they shed the water).
            var patch = (float)(TerrainGen.ValueNoise(x / 23.0, z / 23.0, 6181) * 0.7 + TerrainGen.ValueNoise(x / 7.0, z / 7.0, 6182) * 0.3);
            var mud = Smooth((wet - 0.35f) / 0.5f) * Smooth((patch + 0.15f) / 0.3f) * (1 - rock) * 0.85f;
            color = Vector3.Lerp(color, s.Mud, mud);
            color *= 1 - (float)s.WetDark * wet * (1 - rock * 0.6f);
        }
        var vary = 1f + (float)(s.Variation * TerrainGen.ValueNoise(x / 9.0, z / 9.0, 4242));
        if (s.SnowAbove is { } line)
        {
            // A ragged snow line (it wanders about 40 m), thinning on steep ground: cliffs stay bare.
            var above = h - (float)(line + 40 * TerrainGen.ValueNoise(x / 220.0, z / 220.0, 977));
            var snow = Smooth(above / 30f) * (1 - Smooth((slope - ((float)s.RockSlope + 6f)) / 14f)); // (snow holds on slopes up to about 50 degrees)
            color = Vector3.Lerp(color, s.Snow, snow);
        }
        return (color * vary, rock);
    }

    /// <summary>
    /// The rock's colour in its strata (<see cref="TerrainSurface.Strata"/>): bands by height, each band's shade picked by
    /// a hash of its number (so neighbouring bands differ and the sequence never repeats short), its brightness a little
    /// its own, its top edge soft over a fifth of the band, scaled so the bands keep the plain rock's brightness on the
    /// whole (a pale limestone biome stays pale, a mossy one dark). <paramref name="warp"/> lifts or drops the band
    /// surfaces (metres). The planetoid ground shader (PlanetRenderer, StrataRock) works the same out per pixel: keep them
    /// alike.
    /// </summary>
    public static Vector3 StrataRock(TerrainSurface s, float h, float warp)
    {
        var shades = s.Strata!;
        var u = (h + warp) / s.StrataBand;
        u += 0.4 * Math.Sin(u * 0.9 + 1.3 * Math.Sin(u * 0.37)); // (bands thick and thin: still rising with the height)
        var fi = Math.Floor(u);
        var i = (int)fi;
        var f = (float)(u - fi);
        var c = Vector3.Lerp(StrataBand(shades, i), StrataBand(shades, i + 1), Smooth((f - 0.8f) / 0.2f));
        c *= Lum(s.Rock) / MathF.Max(Lum(StrataMean(shades)), 0.02f);
        return Vector3.Lerp(s.Rock, c, (float)s.StrataMix);
    }

    /// <summary>One band's shade (the shader's StrataBand does the same).</summary>
    public static Vector3 StrataBand(Vector3[] shades, int i)
    {
        var hsh = unchecked((uint)i * 2654435761u) ^ 0x5bd1e995u;
        hsh ^= hsh >> 15;
        hsh *= 0x2c1b3c6du;
        hsh ^= hsh >> 12;
        return shades[(int)(hsh % (uint)shades.Length)] * (0.92f + 0.16f * ((hsh >> 8) & 0xFF) / 255f);
    }

    /// <summary>The shades' mean (each band's brightness jitter averages 1).</summary>
    public static Vector3 StrataMean(Vector3[] shades)
    {
        var m = Vector3.Zero;
        foreach (var c in shades)
            m += c;
        return m / shades.Length;
    }

    private static float Lum(Vector3 c) => 0.299f * c.X + 0.587f * c.Y + 0.114f * c.Z;

    /// <summary>
    /// A planetoid's strata warp at a point <paramref name="rel"/> metres from its centre: a broad dip over a kilometre or
    /// two and a wobble along a wall (the ground shader's StrataWarp, the same formula).
    /// </summary>
    public static float StrataWarp(TerrainSurface s, Vector3 rel)
    {
        float x = rel.X, y = rel.Y, z = rel.Z;
        return (float)s.StrataTilt * MathF.Sin(x / 1300f + 1.7f * MathF.Sin(z / 1700f)) * MathF.Cos(z / 1100f + 1.3f * MathF.Sin(y / 1500f))
            + (float)s.StrataWobble * MathF.Sin(x / 37f + z / 53f) * MathF.Cos(y / 41f - z / 29f);
    }

    // A sample "follows the rules" unless a feature painted it something the rules wouldn't pick.
    private static bool PaintedAuto(TerrainSurface s, float slope, float h, byte painted)
    {
        var rule = slope >= s.RockSlope ? TerrainMaterial.Rock
            : slope >= s.DirtSlope ? TerrainMaterial.Dirt
            : s.SandBelow is { } sb && h <= sb ? TerrainMaterial.Sand
            : TerrainMaterial.Grass;
        return (TerrainMaterial)painted == rule;
    }

    private static float Smooth(float e)
    {
        var t = Math.Clamp(e, 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    private uint ComputeHash()
    {
        var h = 2166136261u;
        void Mix(uint v)
        {
            for (var b = 0; b < 4; b++)
            {
                h ^= (v >> (b * 8)) & 0xFF;
                h *= 16777619u;
            }
        }
        Mix((uint)CountX);
        Mix((uint)CountZ);
        foreach (var v in Heights)
            Mix(BitConverter.SingleToUInt32Bits(v));
        foreach (var m in MaterialIds)
        {
            h ^= m;
            h *= 16777619u;
        }
        if (Voids != null) // only maps with holes or caves: every other terrain keeps its fingerprint
            h = Voids.Mix(h);
        return h;
    }
}

/// <summary>
/// Collision queries against the ground. Movement, ray casts, throwables, spawns and bots only use this interface, so
/// the custom heightfield code below can be swapped for a physics engine's heightfield (e.g. Jolt) built from <see cref="Data"/>.
/// </summary>
public interface ITerrainCollision
{
    /// <summary>The heightfield this collision was built from.</summary>
    TerrainData Data { get; }

    /// <summary>Ground height at (x, z).</summary>
    float HeightAt(float x, float z);

    /// <summary>Unit surface normal at (x, z).</summary>
    Vector3 NormalAt(float x, float z);

    /// <summary>Distance along a normalised ray to the ground, or <paramref name="maxDist"/> if it doesn't hit within that.</summary>
    float Raycast(Vector3 origin, Vector3 dir, float maxDist);

    // ---- Holes and caves (TerrainVoids.cs). The defaults are the plain heightfield, so other implementations keep working. ----

    /// <summary>Does this ground have holes or caves (so a point's height matters, not just its x and z)?</summary>
    bool HasVoids => false;

    /// <summary>The ground under a point at height <paramref name="y"/> (in a cave: its floor; on top of it: the surface).</summary>
    float GroundBelow(float x, float z, float y) => HeightAt(x, z);

    /// <summary>A cave's ceiling over a point in it, else +infinity.</summary>
    float CeilingAbove(float x, float z, float y) => float.PositiveInfinity;

    /// <summary>
    /// This ground as seen from height <paramref name="y"/>: a view whose <see cref="HeightAt"/> and <see cref="NormalAt"/>
    /// answer <see cref="GroundBelow"/> for that height, for code that samples the ground around a body (slope rules,
    /// movers). Plain ground returns itself (no allocation).
    /// </summary>
    ITerrainCollision Layer(float y) => this;

    /// <summary>Normal at a ray hit (walls and ceilings of holes and caves included).</summary>
    Vector3 HitNormal(Vector3 point, Vector3 dir) => NormalAt(point.X, point.Z);
}

/// <summary>
/// The game's own heightfield collision: bilinear heights and normals, and an exact ray cast that walks the grid
/// cell by cell (2D DDA) and solves the ray against each cell's bilinear patch, skipping cells the ray passes above.
/// </summary>
public sealed class HeightfieldCollision(TerrainData data) : ITerrainCollision
{
    public TerrainData Data { get; } = data;

    public float HeightAt(float x, float z) => Data.Sample(x, z);

    public Vector3 NormalAt(float x, float z) => Data.SampleNormal(x, z);

    public bool HasVoids => Data.Voids != null || Data.IsDug;

    public float GroundBelow(float x, float z, float y) => Data.GroundBelow(x, z, y);

    public float CeilingAbove(float x, float z, float y) => Data.CeilingAbove(x, z, y);

    public ITerrainCollision Layer(float y)
    {
        if (Data.Voids == null && !Data.IsDug)
            return this;
        // A view per call would allocate for every body, every tick, on every cave map: reuse a small per-thread ring of
        // them instead. Callers only hold a view for the length of one query or one movement step (at most two at once),
        // far fewer than the ring's size, so a view is never reused while someone still reads it.
        var ring = _layers ??= new TerrainLayer[LayerRing];
        var i = _nextLayer = (_nextLayer + 1) & (LayerRing - 1);
        var view = ring[i] ??= new TerrainLayer();
        view.Set(this, y);
        return view;
    }

    private const int LayerRing = 16;

    [ThreadStatic]
    private static TerrainLayer[]? _layers;

    [ThreadStatic]
    private static int _nextLayer;

    public Vector3 HitNormal(Vector3 point, Vector3 dir)
    {
        var d = Data;
        if (d.IsDug && d.Edits.TryColumn(point.X, point.Z, out var dug))
            return d.Edits.HitNormal(dug, point, dir);
        if (d.Voids == null)
            return d.SampleNormal(point.X, point.Z);
        const float near = 0.08f;
        var kind = d.Column(point.X, point.Z, out var floor, out var ceiling, out var top, out var hollow);
        if (kind == TerrainVoids.Solid || (kind == TerrainVoids.Cave && !hollow))
        {
            if (point.Y >= top - near)
                return d.SampleNormal(point.X, point.Z);
        }
        else
        {
            if (MathF.Abs(point.Y - floor) < near)
                return d.NormalBelow(point.X, point.Z, floor + 0.01f);
            if (kind == TerrainVoids.Cave && MathF.Abs(point.Y - ceiling) < near)
                return d.CeilingNormal(point.X, point.Z);
            if (kind == TerrainVoids.Cave && point.Y >= top - near)
                return d.NormalBelow(point.X, point.Z, top);
        }
        // A wall (a hole's side or a cave's): face back along the ray, across the nearer cell line.
        var fx = (point.X - d.OriginX) / d.Cell;
        var fz = (point.Z - d.OriginZ) / d.Cell;
        var ex = MathF.Abs(fx - MathF.Round(fx));
        var ez = MathF.Abs(fz - MathF.Round(fz));
        if (ex < ez && MathF.Abs(dir.X) > 1e-4f)
            return new Vector3(-MathF.Sign(dir.X), 0, 0);
        if (MathF.Abs(dir.Z) > 1e-4f)
            return new Vector3(0, 0, -MathF.Sign(dir.Z));
        var flat = new Vector3(-dir.X, 0, -dir.Z);
        return flat.LengthSquared() > 1e-8f ? Vector3.Normalize(flat) : Vector3.UnitY;
    }

    public float Raycast(Vector3 origin, Vector3 dir, float maxDist)
    {
        var d = Data;
        float t0 = 0, t1 = maxDist;
        if (!Clip(origin.X, dir.X, d.OriginX, d.MaxX, ref t0, ref t1) || !Clip(origin.Z, dir.Z, d.OriginZ, d.MaxZ, ref t0, ref t1))
            return maxDist;
        // Only the stretch of the ray below the highest sample can touch the ground.
        if (MathF.Abs(dir.Y) < 1e-9f)
        {
            if (origin.Y > d.HighestGround)
                return maxDist;
        }
        else
        {
            var highest = d.HighestGround;
            var tTop = (highest - origin.Y) / dir.Y;
            if (dir.Y > 0)
                t1 = MathF.Min(t1, origin.Y > highest ? -1 : tTop);
            else
                t0 = MathF.Max(t0, tTop);
        }
        if (t0 > t1)
            return maxDist;

        var cell = d.Cell;
        var start = origin + dir * t0;
        d.Locate(start.X, start.Z, out var i, out var j, out _, out _);
        var stepX = dir.X > 0 ? 1 : dir.X < 0 ? -1 : 0;
        var stepZ = dir.Z > 0 ? 1 : dir.Z < 0 ? -1 : 0;
        var tNextX = stepX == 0 ? float.MaxValue : (d.OriginX + (i + (stepX > 0 ? 1 : 0)) * cell - origin.X) / dir.X;
        var tNextZ = stepZ == 0 ? float.MaxValue : (d.OriginZ + (j + (stepZ > 0 ? 1 : 0)) * cell - origin.Z) / dir.Z;
        var tDeltaX = stepX == 0 ? float.MaxValue : cell / MathF.Abs(dir.X);
        var tDeltaZ = stepZ == 0 ? float.MaxValue : cell / MathF.Abs(dir.Z);
        var tEnter = t0;
        var dug = d.IsDug;
        for (var guard = 0; guard < 1 << 16; guard++)
        {
            var tExit = MathF.Min(MathF.Min(tNextX, tNextZ), t1);
            if (tExit >= tEnter && (d.Voids == null && !(dug && d.Edits.Touched(i, j)) ? CellHit(i, j, origin, dir, tEnter, tExit) : VoidCellHit(i, j, origin, dir, tEnter, tExit)) is { } hit)
                return hit;
            if (tExit >= t1)
                break;
            if (tNextX < tNextZ)
            {
                i += stepX;
                tNextX += tDeltaX;
            }
            else
            {
                j += stepZ;
                tNextZ += tDeltaZ;
            }
            if (i < 0 || j < 0 || i > d.CountX - 2 || j > d.CountZ - 2)
                break;
            tEnter = tExit;
        }
        return maxDist;
    }

    private static bool Clip(float o, float dir, float lo, float hi, ref float t0, ref float t1)
    {
        if (MathF.Abs(dir) < 1e-9f)
            return o >= lo && o <= hi;
        var a = (lo - o) / dir;
        var b = (hi - o) / dir;
        if (a > b)
            (a, b) = (b, a);
        t0 = MathF.Max(t0, a);
        t1 = MathF.Min(t1, b);
        return t0 <= t1;
    }

    /// <summary>
    /// <see cref="CellHit(int, int, Vector3, Vector3, float, float)"/> on a map with holes and caves: solid cells as always,
    /// holes against their floor patch, roofed caves by marching the ray through the cell (10 cm steps, then bisection)
    /// against the solid parts of the column (below the floor, between ceiling and surface, walls).
    /// </summary>
    private float? VoidCellHit(int i, int j, Vector3 o, Vector3 dir, float tEnter, float tExit)
    {
        var d = Data;
        var dugCell = d.IsDug && d.Edits.Touched(i, j); // dug ground: marched like a cave (SolidInCell reads the spans)
        var kind = d.CellKind(i, j);
        if (kind == TerrainVoids.Solid && !dugCell)
            return CellHit(i, j, o, dir, tEnter, tExit);
        if (kind == TerrainVoids.Open && !dugCell)
            return CellHit(i, j, o, dir, tEnter, tExit, d.Voids!.Floor);
        bool Solid(float t)
        {
            var p = o + dir * t;
            var tx = Math.Clamp((p.X - (d.OriginX + i * d.Cell)) / d.Cell, 0f, 1f);
            var tz = Math.Clamp((p.Z - (d.OriginZ + j * d.Cell)) / d.Cell, 0f, 1f);
            return d.SolidInCell(i, j, tx, tz, p.Y);
        }
        if (Solid(tEnter))
            return tEnter;
        var span = tExit - tEnter;
        var steps = Math.Clamp((int)MathF.Ceiling(span / 0.1f), 1, 256);
        var prev = tEnter;
        for (var s = 1; s <= steps; s++)
        {
            var t = tEnter + span * s / steps;
            if (!Solid(t))
            {
                prev = t;
                continue;
            }
            float lo = prev, hi = t;
            for (var b = 0; b < 10; b++)
            {
                var mid = (lo + hi) * 0.5f;
                if (Solid(mid))
                    hi = mid;
                else
                    lo = mid;
            }
            return hi;
        }
        return null;
    }

    /// <summary>First point in [tEnter, tExit] where the ray meets cell (i, j)'s bilinear patch, or null.</summary>
    private float? CellHit(int i, int j, Vector3 o, Vector3 dir, float tEnter, float tExit)
    {
        Data.CellCorners(i, j, out var h00, out var h10, out var h01, out var h11);
        return CellHit(i, j, o, dir, tEnter, tExit, h00, h10, h01, h11);
    }

    /// <summary>The same against another sheet of samples on the grid (a hole's floor).</summary>
    private float? CellHit(int i, int j, Vector3 o, Vector3 dir, float tEnter, float tExit, float[] heights)
    {
        var k = j * Data.CountX + i;
        return CellHit(i, j, o, dir, tEnter, tExit, heights[k], heights[k + 1], heights[k + Data.CountX], heights[k + Data.CountX + 1]);
    }

    private float? CellHit(int i, int j, Vector3 o, Vector3 dir, float tEnter, float tExit, double h00, double h10, double h01, double h11)
    {
        var d = Data;
        var yA = o.Y + dir.Y * tEnter;
        var yB = o.Y + dir.Y * tExit;
        if (MathF.Min(yA, yB) > Math.Max(Math.Max(h00, h10), Math.Max(h01, h11)))
            return null; // passes above the whole cell

        // h(u, v) = a + b u + c v + e u v over the cell (u, v in 0..1); the ray enters at (u0, v0, y0).
        double cell = d.Cell;
        double u0 = (o.X + (double)dir.X * tEnter - (d.OriginX + i * cell)) / cell;
        double v0 = (o.Z + (double)dir.Z * tEnter - (d.OriginZ + j * cell)) / cell;
        double y0 = yA;
        double du = dir.X / cell, dv = dir.Z / cell;
        double a = h00, b = h10 - h00, c = h01 - h00, e = h00 - h10 - h01 + h11;
        // f(s) = height under the ray minus the ray's height, s = distance past tEnter. Hit where f >= 0.
        var C = a + b * u0 + c * v0 + e * u0 * v0 - y0;
        if (C >= 0)
            return tEnter; // already at or under the ground here
        var B = b * du + c * dv + e * (u0 * dv + v0 * du) - dir.Y;
        var A = e * du * dv;
        double span = tExit - tEnter;
        double s;
        if (Math.Abs(A) < 1e-12)
        {
            if (B <= 0)
                return null;
            s = -C / B;
        }
        else
        {
            var disc = B * B - 4 * A * C;
            if (disc < 0)
                return null;
            var sq = Math.Sqrt(disc);
            var r1 = (-B - sq) / (2 * A);
            var r2 = (-B + sq) / (2 * A);
            if (r1 > r2)
                (r1, r2) = (r2, r1);
            s = r1 >= 0 ? r1 : r2;
        }
        return s >= 0 && s <= span ? (float)(tEnter + s) : null;
    }
}

/// <summary>
/// Ground with holes and caves as seen from one height (<see cref="ITerrainCollision.Layer"/>): HeightAt and NormalAt pick
/// the floor in a cave and the surface on top of it, so code that samples the ground round a body (the slope rules, the
/// movers) works the same in a tunnel as on a hillside.
/// </summary>
public sealed class TerrainLayer : ITerrainCollision
{
    private HeightfieldCollision _ground = null!;

    /// <summary>A view of <paramref name="ground"/> from height <paramref name="y"/>.</summary>
    public TerrainLayer(HeightfieldCollision ground, float y) => Set(ground, y);

    /// <summary>An empty view for <see cref="HeightfieldCollision.Layer"/>'s ring (set before use).</summary>
    internal TerrainLayer()
    {
    }

    /// <summary>Points this (reused) view at <paramref name="ground"/> from height <paramref name="y"/>.</summary>
    internal void Set(HeightfieldCollision ground, float y)
    {
        _ground = ground;
        Y = y;
    }

    /// <summary>The height this view looks from.</summary>
    public float Y { get; private set; }

    public TerrainData Data => _ground.Data;

    public float HeightAt(float x, float z) => _ground.Data.GroundBelow(x, z, Y);

    public Vector3 NormalAt(float x, float z) => _ground.Data.NormalBelow(x, z, Y);

    public float Raycast(Vector3 origin, Vector3 dir, float maxDist) => _ground.Raycast(origin, dir, maxDist);

    public bool HasVoids => true;

    public float GroundBelow(float x, float z, float y) => _ground.Data.GroundBelow(x, z, y);

    public float CeilingAbove(float x, float z, float y) => _ground.Data.CeilingAbove(x, z, y);

    public ITerrainCollision Layer(float y) => _ground.Layer(y);

    public Vector3 HitNormal(Vector3 point, Vector3 dir) => _ground.HitNormal(point, dir);
}
