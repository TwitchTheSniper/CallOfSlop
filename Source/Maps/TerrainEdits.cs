using System.Numerics;
using System.Runtime.CompilerServices;

namespace CallOfSlop;

/// <summary>One change to the ground: what it was and where (the server's log, sent to every client and to joiners).
/// <para><paramref name="Slice"/> of <paramref name="Slices"/> (protocol 195): a big crater is dug a band of its footprint's rows at a time over several
/// ticks (Game.MegaDigTick), each band an op of its own in the log, so no tick and no peer digs a whole one at once (docs/sandbox/TERRAIN-DIGGING.md,
/// "Big craters"). Slices 0 or 1: the whole op.</para>
/// <para>A <see cref="DigKind.PitBlock"/> (protocol 538) carries no place: <paramref name="Key"/> names its drawing block and <paramref name="Blob"/>
/// holds the block's columns as they stood when it was written (<see cref="PitBlocks"/>).</para></summary>
public readonly record struct DigOp(DigKind Kind, Vector3 At, float Radius, byte Slice = 0, byte Slices = 0, Vector3 To = default, int Key = 0, byte[]? Blob = null)
{
    /// <summary>The extra bytes of a grade (<see cref="DigKind.GradeDirt"/>..: its far end, <see cref="To"/>), on the wire and in a save.</summary>
    public const int ToBytes = 12;

    /// <summary>Bytes of an op on the wire: kind, centre, radius in centimetres (a sliced op adds its slice and slices: <see cref="SliceBytes"/>).</summary>
    public const int WireBytes = 1 + 12 + 2;

    /// <summary>The extra bytes of a sliced op (its kind byte carries <see cref="SlicedMark"/>).</summary>
    public const int SliceBytes = 2;

    /// <summary>The kind byte's mark for a sliced op.</summary>
    public const byte SlicedMark = 0x80;

    /// <summary>The op as the wire carries it (radius rounded to a centimetre), so the server applies exactly what clients will.</summary>
    public DigOp Quantised => this with { Radius = MathF.Round(Math.Clamp(Radius, 0.05f, 600f) * 100f) / 100f };

    /// <summary>Is this one band of a sliced op?</summary>
    public bool Sliced => Slices > 1;

    /// <summary>The rows <paramref name="lo"/>..<paramref name="hi"/> of a footprint's <paramref name="cj0"/>..<paramref name="cj1"/> this op digs: all of them, or its band.</summary>
    public void Rows(int cj0, int cj1, out int lo, out int hi)
    {
        if (!Sliced || cj1 < cj0)
        {
            (lo, hi) = (cj0, cj1);
            return;
        }
        var n = cj1 - cj0 + 1;
        var k = Math.Min((int)Slice, Slices - 1);
        lo = cj0 + n * k / Slices;
        hi = cj0 + n * (k + 1) / Slices - 1;
    }
}

/// <summary>Kinds of ground change. Wire bytes: add new kinds at the end.</summary>
public enum DigKind : byte
{
    /// <summary>A blast's crater: a flattened ball of ground (as deep as <see cref="TerrainEdits.CraterDepth"/> of its radius) taken out.</summary>
    Crater,

    /// <summary>A round scoop taken out (a shovel or a drill): a ball of ground, as tall as it is wide.</summary>
    Scoop,

    /// <summary>Ground put back, made of dirt (protocol 113; <see cref="TerrainEdits.FillSpan"/>): a ball of ground added, a small gap under it closed.</summary>
    FillDirt,

    /// <summary>The same, made of stone.</summary>
    FillStone,

    /// <summary>The same, made of sand.</summary>
    FillSand,

    /// <summary>
    /// The ground drill's Flatten and Fill slope (protocol 215; TerrainEditsShape.cs, docs/sandbox/TERRAIN-DIGGING.md "Shaping"): the
    /// ground along the segment <see cref="DigOp.At"/>..<see cref="DigOp.To"/>, as wide as twice the radius, is made a ramp between the
    /// two ends' heights (a flat pad when they are the same point): ground over it is cut away (<see cref="GroundShape.Headroom"/>), the
    /// gap under it filled with dirt (<see cref="GroundShape.Depth"/> at most). Carries <see cref="DigOp.ToBytes"/> more.
    /// </summary>
    GradeDirt,

    /// <summary>The same, filled with stone.</summary>
    GradeStone,

    /// <summary>The same, filled with sand.</summary>
    GradeSand,

    /// <summary>
    /// The ground drill's Clean holes: pits and ragged dig marks in the disc are filled with dirt up to the ground around them (a closing
    /// of the surface by <see cref="GroundShape.Kernel"/>, so slopes and bumps stay as they are). Fills only.
    /// </summary>
    SmoothDirt,

    /// <summary>The same, with stone.</summary>
    SmoothStone,

    /// <summary>The same, with sand.</summary>
    SmoothSand,

    /// <summary>
    /// A bench cut (protocol 538; <see cref="GroundShape"/>, docs/sandbox/TERRAIN-DIGGING.md "Bench cuts"): a box in the ground's own frame, from
    /// <see cref="DigOp.At"/> to <see cref="DigOp.To"/> across the ground and twice the radius wide, is cut out from a level floor at
    /// <see cref="DigOp.At"/>'s height (a planetoid: its altitude) up to <see cref="DigOp.To"/>'s, and a roof thinner than
    /// <see cref="TerrainEdits.MinRoof"/> over it falls in. Cuts only. Carries <see cref="DigOp.ToBytes"/> more, as a grade does.
    /// </summary>
    BenchCut,

    /// <summary>
    /// A pit block (protocol 538; <see cref="PitBlocks"/>): one drawing block's columns as they stand, what a world save and a joiner get in place
    /// of the ops that made them. Never asked for: the ground writes it itself (<see cref="IDigGround.State"/>).
    /// </summary>
    PitBlock,

    /// <summary>
    /// A bore (protocol 556; <see cref="GroundBore"/>, docs/sandbox/TERRAIN-DIGGING.md "Bores"): a round cut of the radius along the straight
    /// line <see cref="DigOp.At"/> to <see cref="DigOp.To"/>, any way at all (down: a shaft; sloped: a decline; level: a tunnel), its ends
    /// round, at most <see cref="GroundBore.MaxLength"/> long. A roof thinner than <see cref="TerrainEdits.MinRoof"/> over it falls in, as
    /// over a scoop. Cuts only. Carries <see cref="DigOp.ToBytes"/> more, as a grade does.
    /// </summary>
    Bore,

    /// <summary>The same with a flat floor (<see cref="GroundBore.FloorDrop"/> of the radius under its line, for wheels).</summary>
    BoreFlat,

    /// <summary>The same, held (lined or supported): its roof stands, however thin (a portal in a hillside, a shaft's collar).</summary>
    BoreHeld,

    /// <summary>Held and flat floored.</summary>
    BoreHeldFlat,
}

/// <summary>What ground is made of, as digging sees it (<see cref="DigKind.FillDirt"/> + this is the fill of it).</summary>
public enum GroundKind : byte
{
    Dirt,
    Stone,
    Sand,
    COUNT,
}

/// <summary>Receives the faces of dug ground (drawing and physics share one face list).</summary>
public interface IDigFaceSink
{
    /// <summary>A quad a-b-c-d, wound counter-clockwise seen from the side <paramref name="n"/> points to.</summary>
    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector3 color, float rock);

    /// <summary>
    /// A column's sloping top (<see cref="GroundTops"/>): the two triangles a-b-c and a-c-d, wound counter-clockwise seen from
    /// above, with a shading normal and a colour (rgb, rockiness in w) at each corner, both shared with the columns it makes
    /// one surface with there.
    /// </summary>
    void Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector4 ca, Vector4 cb, Vector4 cc, Vector4 cd);

    /// <summary>One triangle of a column's sloping top (a fan round its middle: <see cref="GroundTops.Fans"/>), wound and shaded as <see cref="Smooth"/>.</summary>
    void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector4 ca, Vector4 cb, Vector4 cc);

    /// <summary>Does this sink use colours and shading normals (drawing)? Collision doesn't, and isn't given them.</summary>
    bool Shaded { get; }
}

/// <summary>
/// Dug ground (craters, scoops, tunnels): the terrain as layered material stacks where it has been changed (after
/// Peytavie et al., "Arches", 2009). Untouched ground stays the map's heightfield (with its holes and caves) and costs
/// nothing; the first change in a terrain cell turns that cell into <see cref="Sub"/> x <see cref="Sub"/> columns about
/// half a metre wide, each a short list of solid spans (bottom, top; the lowest reaches down for ever), read off the
/// heightfield at the column's middle. A dig takes an interval out of the columns it covers, so craters, overhangs,
/// tunnels and caves above caves are all the same thing: spans. Drawn as blocks (only the faces where solid meets air),
/// and every terrain query (<see cref="TerrainData"/>, so movement, rays, grenades, physics bodies) answers from the spans.
/// <para>Runtime state only: never baked, never in the map's fingerprint, cleared when a match restarts the map
/// (<see cref="Map.RestoreBuildings"/>). Every peer applies the server's ops
/// in the same order with the same maths (no trigonometry), so every peer ends with the same ground.</para>
/// </summary>
public sealed partial class TerrainEdits : IDigGround
{
    /// <summary>The width a column aims for (metres); a terrain cell splits into a whole number of columns.</summary>
    public const float TargetSize = 0.5f;

    /// <summary>Terrain cells per side of a drawing chunk (the terrain renderer's chunks).</summary>
    public const int ChunkCells = 32;

    /// <summary>Slivers of ground thinner than this (metres) are taken away with the dig.</summary>
    public const float MinSpan = 0.05f;

    /// <summary>Nothing digs deeper than this far below the map's lowest ground (bedrock).</summary>
    public const float BedrockDepth = 24f;

    /// <summary>A crater is this deep for its radius (a flattened ball).</summary>
    public const float CraterDepth = 0.55f;

    /// <summary>
    /// A crater is open upwards. Over its flattened ball the ground up to a radius above the blast goes too, and a roof
    /// left over that which is thinner than the radius (or <see cref="MinRoof"/>) falls in with it: the top <paramref name="hi"/>
    /// of what a crater of radius <paramref name="r"/> cuts from a column of spans <paramref name="s"/>. So a blast on the
    /// floor of an earlier crater, or at the foot of its side, leaves no lip of ground hanging over the new hole (blocks
    /// and spikes stood round every crater made by several blasts). A thicker roof still stands.
    /// </summary>
    public static float CraterTop(ReadOnlySpan<float> s, float hi, float r) => RoofTop(s, hi, MathF.Max(r, MinRoof));

    /// <summary>
    /// A roof of ground thinner than this (metres) over a hole falls in with the dig that made it, a drill's scoop as
    /// much as a blast: the top of every open hole is then one sloping surface (<see cref="GroundTops"/>), where lips
    /// and ledges hanging over it drew as blocks with dark sides. A tunnel wants this much ground over it.
    /// </summary>
    public const float MinRoof = 6f;

    /// <summary>The top <paramref name="hi"/> of what a dig cuts from a column of spans <paramref name="s"/>, taken up through a roof thinner than <paramref name="roof"/>.</summary>
    public static float RoofTop(ReadOnlySpan<float> s, float hi, float roof)
    {
        for (var k = 0; k + 1 < s.Length; k += 2)
            if (s[k] < hi && s[k + 1] > hi && s[k + 1] - hi < roof)
                return s[k + 1];
        return hi;
    }

    /// <summary>Most spans a column holds; a dig that would split a column past it leaves that column as it is.</summary>
    public const int MaxSpans = 16;

    private readonly TerrainData _t;

    /// <summary>Columns per terrain cell side.</summary>
    public readonly int Sub;

    /// <summary>Column width (metres).</summary>
    public readonly float Size;

    /// <summary>Columns across the whole terrain.</summary>
    public readonly int ColsX, ColsZ;

    /// <summary>Drawing chunks across the terrain (<see cref="ChunkCells"/> cells each).</summary>
    public readonly int ChunksX, ChunksZ;

    /// <summary>The lowest height anything can be dug to.</summary>
    public readonly float Bedrock;

    /// <summary>Bumped when a chunk's dug ground changes (the renderer rebuilds what it has seen change).</summary>
    public readonly int[] ChunkVersion;

    /// <summary>The drawing blocks whose dug ground changed (key: row x <see cref="BlocksX"/> + column).</summary>
    public readonly DigBlocks Blocks = new();

    /// <summary>Drawing blocks across the terrain (<see cref="DigBlocks.Cells"/> cells each).</summary>
    public int BlocksX => (_cellsX + DigBlocks.Cells - 1) / DigBlocks.Cells;

    /// <summary>Bumped on every change anywhere (one compare per frame for the renderer).</summary>
    public int Version { get; private set; }

    /// <summary>The recent ops applied, in order (<see cref="PitBlocks.LogWindow"/>; saves and joiners get the state by block: <see cref="State"/>).</summary>
    public readonly List<DigOp> Log = new();

    List<DigOp> IDigGround.Ops => Log;

    /// <summary>How far a point is above the surface as built straight under it (a dug column's top as built, else the heightfield's).</summary>
    public float AboveBuilt(Vector3 p) => p.Y - (TryBuiltTop(p.X, p.Z, out var top) ? top : _t.BaseGroundTop(p.X, p.Z));

    private readonly int _cellsX, _cellsZ;
    // Per terrain cell: 0 = untouched, else 1 + the index of its first column (Sub x Sub in a row). Paged in blocks of
    // SlotPage x SlotPage cells made on first dig, so a 25 km streamed map doesn't hold a slot for every cell.
    private const int SlotShift = 6, SlotPage = 1 << SlotShift, SlotMask = SlotPage - 1;
    private int[]?[]? _slot;
    private readonly int _slotPagesX;
    private float[][] _spans = [];
    private int[] _count = [];
    private float[] _orig = [];
    private byte[] _fillKind = []; // per column: 0 none, else 1 + the GroundKind of the last fill here
    private float[] _fillLo = []; // per column: the ground from here up reads as that fill (one fill per column, the last one: FillLo's note)
    private int _cols;
    private readonly List<int> _touchedCells = new();
    private readonly TerrainIsland[] _islands;

    public TerrainEdits(TerrainData t)
    {
        _t = t;
        Sub = Math.Max(1, (int)MathF.Round(t.Cell / TargetSize));
        Size = t.Cell / Sub;
        _cellsX = t.CountX - 1;
        _cellsZ = t.CountZ - 1;
        ColsX = _cellsX * Sub;
        ColsZ = _cellsZ * Sub;
        ChunksX = (_cellsX + ChunkCells - 1) / ChunkCells;
        ChunksZ = (_cellsZ + ChunkCells - 1) / ChunkCells;
        ChunkVersion = new int[ChunksX * ChunksZ];
        _slotPagesX = (_cellsX + SlotMask) >> SlotShift;
        Bedrock = MathF.Min(t.MinHeight, t.Voids?.MinFloor ?? t.MinHeight) - BedrockDepth;
        Highest = t.MaxHeight;
        _islands = TerrainIsland.Of(t);
        foreach (var island in _islands)
            Bedrock = MathF.Min(Bedrock, (float)island.LowestFloor(t) - BedrockDepth);
        BuildIslands();
    }

    /// <summary>The map's floating islands (part of its own ground: rebuilt by <see cref="Clear"/>, never in <see cref="Log"/>).</summary>
    public IReadOnlyList<TerrainIsland> Islands => _islands;

    /// <summary>
    /// Lifts every floating island out of the ground: each column inside one keeps the ground below its hole and gets a
    /// second span, the island, the same shape as the hole and <see cref="TerrainIsland.Top"/> high. Same maths on every peer.
    /// </summary>
    /// <summary>A floating island's underside and its hole's floor go in steps this tall.</summary>
    public const float IslandStep = 0.5f;

    private void BuildIslands()
    {
        foreach (var island in _islands)
        {
            var reach = (float)island.Reach;
            float cx = (float)island.X, cz = (float)island.Z;
            var ci0 = Math.Max((int)MathF.Floor((cx - reach - _t.OriginX) / Size), 0);
            var ci1 = Math.Min((int)MathF.Floor((cx + reach - _t.OriginX) / Size), ColsX - 1);
            var cj0 = Math.Max((int)MathF.Floor((cz - reach - _t.OriginZ) / Size), 0);
            var cj1 = Math.Min((int)MathF.Floor((cz + reach - _t.OriginZ) / Size), ColsZ - 1);
            for (var cj = cj0; cj <= cj1; cj++)
            for (var ci = ci0; ci <= ci1; ci++)
            {
                double x = _t.OriginX + (ci + 0.5) * Size, z = _t.OriginZ + (cj + 0.5) * Size;
                var thick = island.Thickness(x, z);
                if (thick < MinSpan * 4)
                    continue;
                var col = Col(ci, cj);
                if (col < 0)
                    col = Touch(ci / Sub, cj / Sub) + cj % Sub * Sub + ci % Sub;
                var s = _spans[col];
                var ground = s[_count[col] * 2 - 1];
                // Heights in whole steps, so neighbouring columns mostly line up and only the steps between them get
                // sides (a smooth underside would wall every column against every neighbour: about 4x the faces).
                var thickQ = MathF.Max(MathF.Round((float)thick / IslandStep) * IslandStep, (float)TerrainIsland.RimThickness);
                var top = (float)island.TopAt(x, z);
                var floor = MathF.Max(MathF.Floor((ground - thickQ) / IslandStep) * IslandStep, Bedrock);
                var bottom = top - thickQ;
                if (bottom <= ground + MinSpan)
                    continue; // (the island would sit in the ground here: leave the column as it is)
                if (s.Length < 4)
                    _spans[col] = s = new float[8];
                s[0] = float.NegativeInfinity;
                s[1] = floor;
                s[2] = bottom;
                s[3] = top;
                _count[col] = 2;
                _orig[col] = top; // (its top is the island's surface: grass, not dug dirt)
                Highest = MathF.Max(Highest, top);
            }
            Bump(ci0 / Sub - 1, cj0 / Sub - 1, ci1 / Sub + 1, cj1 / Sub + 1);
        }
    }

    /// <summary>The highest solid ground can be right now: the map's highest sample, or the top of a fill or an island over it.</summary>
    public float Highest { get; private set; }

    /// <summary>Has any ground been dug?</summary>
    public bool Any => _cols > 0;

    /// <summary>Terrain cells turned into columns so far.</summary>
    public int TouchedCells => _touchedCells.Count;

    /// <summary>Has terrain cell (i, j) been dug (so its columns, not the heightfield, are the ground there)?</summary>
    public bool Touched(int i, int j) => _slot != null && (uint)i < (uint)_cellsX && (uint)j < (uint)_cellsZ && SlotAt(i, j) != 0;

    private int SlotAt(int i, int j) => _slot![(j >> SlotShift) * _slotPagesX + (i >> SlotShift)] is { } p ? p[((j & SlotMask) << SlotShift) | (i & SlotMask)] : 0;

    private ref int SlotRef(int i, int j)
    {
        _slot ??= new int[]?[_slotPagesX * ((_cellsZ + SlotMask) >> SlotShift)];
        var p = _slot[(j >> SlotShift) * _slotPagesX + (i >> SlotShift)] ??= new int[SlotPage * SlotPage];
        return ref p[((j & SlotMask) << SlotShift) | (i & SlotMask)];
    }

    /// <summary>Column (ci, cj) of the whole terrain (clamped to it).</summary>
    public void ColumnOf(float x, float z, out int ci, out int cj)
    {
        ci = Math.Clamp((int)MathF.Floor((x - _t.OriginX) / Size), 0, ColsX - 1);
        cj = Math.Clamp((int)MathF.Floor((z - _t.OriginZ) / Size), 0, ColsZ - 1);
    }

    /// <summary>The solid spans (bottom, top pairs, lowest first) of the dug column at (x, z); false where the ground is untouched.</summary>
    public bool TryColumn(float x, float z, out ReadOnlySpan<float> spans)
    {
        spans = default;
        if (_slot == null)
            return false;
        ColumnOf(x, z, out var ci, out var cj);
        var c = Col(ci, cj);
        if (c < 0)
            return false;
        spans = new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2);
        return true;
    }

    /// <summary>The top the dug column at (x, z) had as built (a floating island's surface included); false where the ground is untouched.</summary>
    public bool TryBuiltTop(float x, float z, out float top)
    {
        top = 0;
        ColumnOf(x, z, out var ci, out var cj);
        var c = Col(ci, cj);
        if (c < 0)
            return false;
        top = _orig[c];
        return true;
    }

    /// <summary>The column index of (ci, cj) in this object's storage, or -1 when its cell is untouched.</summary>
    private int Col(int ci, int cj)
    {
        if (_slot == null || (uint)ci >= (uint)ColsX || (uint)cj >= (uint)ColsZ)
            return -1;
        var s = SlotAt(ci / Sub, cj / Sub);
        return s == 0 ? -1 : s - 1 + cj % Sub * Sub + ci % Sub;
    }

    // ---- Queries on a column's spans ---------------------------------------------------------------------------

    /// <summary>The top of the highest span.</summary>
    public static float Top(ReadOnlySpan<float> s) => s[^1];

    /// <summary>The ground under a point at height <paramref name="y"/>: the top of the span it is in, else of the highest span below it.</summary>
    public static float GroundBelow(ReadOnlySpan<float> s, float y)
    {
        for (var k = s.Length - 2; k > 0; k -= 2)
            if (y >= s[k])
                return s[k + 1];
        return s[1];
    }

    /// <summary>The underside of the lowest span above a point in the open, else +infinity (in solid ground too).</summary>
    public static float CeilingAbove(ReadOnlySpan<float> s, float y)
    {
        for (var k = 0; k < s.Length; k += 2)
        {
            if (y > s[k + 1])
                continue;
            return y >= s[k] ? float.PositiveInfinity : s[k];
        }
        return float.PositiveInfinity;
    }

    /// <summary>Is height <paramref name="y"/> inside one of the spans?</summary>
    public static bool Solid(ReadOnlySpan<float> s, float y)
    {
        for (var k = 0; k < s.Length; k += 2)
            if (y <= s[k + 1])
                return y >= s[k];
        return false;
    }

    /// <summary>
    /// Normal at a ray hit in a dug column: up on a span's top, down on its underside, else a wall facing back along the
    /// ray across the nearer column line.
    /// </summary>
    public Vector3 HitNormal(ReadOnlySpan<float> s, Vector3 p, Vector3 dir)
    {
        const float near = 0.04f;
        if (ColumnAt(p.X, p.Z, out _, out _, out var u, out var v, out var c))
        {
            // Every end slopes (GroundSkin): the nearest within reach, the highest top first.
            Span<float> skin = stackalloc float[GroundSkin.MaxEnds];
            var k = Skin(c, u, v, skin);
            if (MathF.Abs(p.Y - k[^1]) < near)
                return TopNormal(c, u, v);
            for (var e = k.Length - 2; e > 0; e--)
                if (MathF.Abs(p.Y - k[e]) < near)
                    return EndNormal(c, e, u, v);
        }
        var fx = (p.X - _t.OriginX) / Size;
        var fz = (p.Z - _t.OriginZ) / Size;
        var ex = MathF.Abs(fx - MathF.Round(fx));
        var ez = MathF.Abs(fz - MathF.Round(fz));
        if (ex < ez && MathF.Abs(dir.X) > 1e-4f)
            return new Vector3(-MathF.Sign(dir.X), 0, 0);
        if (MathF.Abs(dir.Z) > 1e-4f)
            return new Vector3(0, 0, -MathF.Sign(dir.Z));
        return dir.Y > 0 ? -Vector3.UnitY : Vector3.UnitY;
    }

    // ---- Changes ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Applies one op (logged; quantise it first when it will be sent). Returns the columns it changed (0: nothing to dig,
    /// nothing to fill, or out of the map).
    /// </summary>
    public int Apply(DigOp op)
    {
        if (op.Kind == DigKind.PitBlock)
            return ApplyPitBlock(in op);
        if (!(op.Radius > 0) || !float.IsFinite(op.At.X + op.At.Y + op.At.Z))
            return 0;
        if (op.Kind == DigKind.BenchCut)
            return Logged(ApplyBench(in op), in op);
        if (GroundShape.IsBore(op.Kind))
            return Logged(ApplyBore(in op), in op);
        if (GroundShape.IsShape(op.Kind))
            return Logged(ApplyShape(in op), in op);
        var r = op.Radius;
        var vs = op.Kind == DigKind.Crater ? CraterDepth : 1f;
        var r2 = r * r;
        var c = op.At;
        Footprint(c, r, out var ci0, out var ci1, out var cj0, out var cj1);
        op.Rows(cj0, cj1, out cj0, out cj1); // (a big crater's band: Game.MegaDigTick)
        var changed = 0;
        for (var cj = cj0; cj <= cj1; cj++)
        for (var ci = ci0; ci <= ci1; ci++)
        {
            if (op.Kind >= DigKind.FillDirt)
            {
                if (!FillSpan(in op, ci, cj, out var fillLo, out var fillHi))
                    continue;
                var filled = Col(ci, cj);
                if (filled < 0)
                    filled = Touch(ci / Sub, cj / Sub) + cj % Sub * Sub + ci % Sub;
                if (Add(filled, fillLo, fillHi, op.Kind))
                    changed++;
                continue;
            }
            var dx = _t.OriginX + (ci + 0.5f) * Size - c.X;
            var dz = _t.OriginZ + (cj + 0.5f) * Size - c.Z;
            var d2 = dx * dx + dz * dz;
            if (d2 >= r2)
                continue;
            var h = MathF.Sqrt(r2 - d2) * vs;
            var lo = MathF.Max(c.Y - h, Bedrock);
            var hi = c.Y + h;
            if (op.Kind == DigKind.Crater)
                hi = c.Y + r; // (a blast throws out what is over it too: CraterTop)
            else if (hi - lo < MinSpan)
                continue; // the rim of the ball: too thin to dig (no air slivers)
            // Only touch a cell the dig really reaches (its column has solid ground in the interval).
            var col = Col(ci, cj);
            if (col < 0)
            {
                var top = _t.BaseGroundTop(_t.OriginX + (ci + 0.5f) * Size, _t.OriginZ + (cj + 0.5f) * Size);
                if (lo >= top)
                    continue;
                col = Touch(ci / Sub, cj / Sub) + cj % Sub * Sub + ci % Sub;
            }
            hi = op.Kind == DigKind.Crater ? CraterTop(new ReadOnlySpan<float>(_spans[col], 0, _count[col] * 2), hi, r)
                : RoofTop(new ReadOnlySpan<float>(_spans[col], 0, _count[col] * 2), hi, MinRoof);
            if (Subtract(col, lo, hi))
            {
                changed++;
                TouchBeside(ci, cj);
            }
        }
        if (changed > 0)
            Bump(ci0 / Sub - 1, cj0 / Sub - 1, ci1 / Sub + 1, cj1 / Sub + 1);
        return Logged(changed, in op); // (only ops that changed something: what clients and joiners replay)
    }

    /// <summary>The columns a ball of radius <paramref name="r"/> at <paramref name="c"/> can reach (clamped to the terrain).</summary>
    private void Footprint(Vector3 c, float r, out int ci0, out int ci1, out int cj0, out int cj1)
    {
        ci0 = Math.Max((int)MathF.Floor((c.X - r - _t.OriginX) / Size), 0);
        ci1 = Math.Min((int)MathF.Floor((c.X + r - _t.OriginX) / Size), ColsX - 1);
        cj0 = Math.Max((int)MathF.Floor((c.Z - r - _t.OriginZ) / Size), 0);
        cj1 = Math.Min((int)MathF.Floor((c.Z + r - _t.OriginZ) / Size), ColsZ - 1);
    }

    /// <summary>
    /// The interval a fill adds to column (ci, cj): the ball of <paramref name="op"/> over that column, reaching down to the
    /// ground under it when the gap is no taller than the ball's radius (on a slope a ball's downhill side would otherwise
    /// float over an air gap). False when the ball misses the column or is only a sliver there.
    /// </summary>
    public bool FillSpan(in DigOp op, int ci, int cj, out float lo, out float hi)
    {
        lo = hi = 0;
        var c = op.At;
        var dx = _t.OriginX + (ci + 0.5f) * Size - c.X;
        var dz = _t.OriginZ + (cj + 0.5f) * Size - c.Z;
        var r2 = op.Radius * op.Radius;
        var d2 = dx * dx + dz * dz;
        if (d2 >= r2)
            return false;
        var h = MathF.Sqrt(r2 - d2);
        lo = MathF.Max(c.Y - h, Bedrock);
        hi = c.Y + h;
        if (hi - lo < MinSpan)
            return false;
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        var below = TerrainEdits.GroundBelow(ColumnNow(ci, cj, s), lo);
        if (below < lo && lo - below <= op.Radius)
            lo = below;
        return true;
    }

    /// <summary>The solid spans of column (ci, cj) now, dug or not, without touching it (<paramref name="into"/> holds them for an untouched column).</summary>
    private ReadOnlySpan<float> ColumnNow(int ci, int cj, Span<float> into)
    {
        var c = Col(ci, cj);
        if (c >= 0)
            return new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2);
        var n = BaseSpans(_t.OriginX + (ci + 0.5f) * Size, _t.OriginZ + (cj + 0.5f) * Size, into, out _);
        return into[..(n * 2)];
    }

    /// <summary>The spans of the map's own ground at (x, z): one, or two over a roofed cave. Returns how many; <paramref name="orig"/> is its top as built.</summary>
    private int BaseSpans(float x, float z, Span<float> s, out float orig)
    {
        var kind = _t.Column(x, z, out var floor, out var ceiling, out var top, out var hollow);
        s[0] = float.NegativeInfinity;
        if (kind == TerrainVoids.Open)
        {
            s[1] = orig = floor;
            return 1;
        }
        if (kind == TerrainVoids.Cave && hollow)
        {
            s[1] = floor;
            s[2] = ceiling;
            s[3] = orig = top;
            return 2;
        }
        s[1] = orig = top;
        return 1;
    }

    /// <summary>
    /// What <paramref name="op"/> would change, without changing it: the cubic metres it would take out, by what they are made
    /// of (a dig), or put in (a fill, all under its own kind). Returns the total. A dig reads each column: what a fill laid
    /// there is that fill; the rest is the surface's material (<paramref name="surfaceGives"/>, by <see cref="TerrainMaterial"/>)
    /// down to <paramref name="stoneDepth"/> under the surface as built, then stone. Allocates nothing.
    /// </summary>
    public float Measure(in DigOp op, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> byKind)
    {
        byKind.Clear();
        if (!(op.Radius > 0) || !float.IsFinite(op.At.X + op.At.Y + op.At.Z))
            return 0;
        if (op.Kind == DigKind.PitBlock)
            return 0;
        if (GroundShape.IsBore(op.Kind))
            return MeasureBore(in op, surfaceGives, stoneDepth, byKind);
        if (GroundShape.IsShape(op.Kind) || op.Kind == DigKind.BenchCut)
            return MeasureShape(in op, surfaceGives, stoneDepth, byKind, out _);
        var vs = op.Kind == DigKind.Crater ? CraterDepth : 1f;
        var r2 = op.Radius * op.Radius;
        var cell = Size * Size;
        var c = op.At;
        Footprint(c, op.Radius, out var ci0, out var ci1, out var cj0, out var cj1);
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        var total = 0f;
        for (var cj = cj0; cj <= cj1; cj++)
        for (var ci = ci0; ci <= ci1; ci++)
        {
            float lo, hi;
            if (op.Kind >= DigKind.FillDirt)
            {
                if (!FillSpan(in op, ci, cj, out lo, out hi))
                    continue;
                var open = hi - lo;
                var have = ColumnNow(ci, cj, s);
                for (var k = 0; k < have.Length; k += 2)
                    open -= MathF.Max(MathF.Min(have[k + 1], hi) - MathF.Max(have[k], lo), 0);
                if (open > 0)
                {
                    byKind[op.Kind - DigKind.FillDirt] += open * cell;
                    total += open * cell;
                }
                continue;
            }
            var dx = _t.OriginX + (ci + 0.5f) * Size - c.X;
            var dz = _t.OriginZ + (cj + 0.5f) * Size - c.Z;
            var d2 = dx * dx + dz * dz;
            if (d2 >= r2)
                continue;
            var h = MathF.Sqrt(r2 - d2) * vs;
            lo = MathF.Max(c.Y - h, Bedrock);
            hi = c.Y + h;
            if (op.Kind == DigKind.Crater)
                hi = c.Y + op.Radius;
            else if (hi - lo < MinSpan)
                continue;
            total += CutVolume(ci, cj, lo, hi, surfaceGives, stoneDepth, byKind, s);
        }
        return total;
    }

    /// <summary>The cubic metres [lo, hi] of column (ci, cj) would give if cut out, added to <paramref name="byKind"/> by what they are made of (<see cref="Measure"/>'s rule). Returns them.</summary>
    private float CutVolume(int ci, int cj, float lo, float hi, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> byKind, Span<float> s)
    {
        var cell = Size * Size;
        var total = 0f;
        var col = Col(ci, cj);
        var spans = ColumnNow(ci, cj, s);
        var orig = col >= 0 ? _orig[col] : _t.BaseGroundTop(_t.OriginX + (ci + 0.5f) * Size, _t.OriginZ + (cj + 0.5f) * Size);
        var surface = (int)SurfaceKindAt(ci, cj, col, surfaceGives);
        var stoneBelow = orig - stoneDepth;
        var fillFrom = col >= 0 && _fillKind[col] != 0 ? _fillLo[col] : float.PositiveInfinity;
        var fillKind = col >= 0 && _fillKind[col] != 0 ? _fillKind[col] - 1 : 0;
        for (var k = 0; k < spans.Length; k += 2)
        {
            var a = MathF.Max(spans[k], lo);
            var b = MathF.Min(spans[k + 1], hi);
            if (b <= a)
                continue;
            total += (b - a) * cell;
            var inFill = MathF.Max(b - MathF.Max(a, fillFrom), 0); // (the part that was laid down, the rest is the map's own ground)
            byKind[fillKind] += inFill * cell;
            b -= inFill;
            var inStone = MathF.Max(MathF.Min(b, stoneBelow) - a, 0);
            byKind[(int)GroundKind.Stone] += inStone * cell;
            byKind[surface] += MathF.Max(b - a - inStone, 0) * cell;
        }
        return total;
    }

    /// <summary>What the surface over column (ci, cj) gives: its nearest terrain sample's material through the table (a floating island's is grass).</summary>
    private GroundKind SurfaceKindAt(int ci, int cj, int col, ReadOnlySpan<GroundKind> gives)
    {
        if (col >= 0 && _islands.Length > 0 && IslandColumn(col, ci, cj))
            return gives[(int)TerrainMaterial.Grass];
        var i = Math.Clamp((int)MathF.Round((ci + 0.5f) / Sub), 0, _t.CountX - 1);
        var j = Math.Clamp((int)MathF.Round((cj + 0.5f) / Sub), 0, _t.CountZ - 1);
        return gives[Math.Min((int)_t.Material(i, j), gives.Length - 1)];
    }

    /// <summary>
    /// Would <paramref name="op"/> (a fill) put ground inside the box <paramref name="min"/>..<paramref name="max"/>? Column by
    /// column, the gap it closes included, so a body beside a heap is left alone. Only new ground counts: a box already in the
    /// ground isn't "buried" by a fill that adds nothing to it.
    /// </summary>
    public bool FillTouches(in DigOp op, Vector3 min, Vector3 max)
    {
        if (!GroundShape.Adds(op.Kind))
            return false; // (a bench cut or a folded block puts nothing in)
        if (GroundShape.IsShape(op.Kind))
            return ShapeFillTouches(in op, min, max);
        ColumnOf(min.X, min.Z, out var bi0, out var bj0);
        ColumnOf(max.X, max.Z, out var bi1, out var bj1);
        Footprint(op.At, op.Radius, out var ci0, out var ci1, out var cj0, out var cj1);
        ci0 = Math.Max(ci0, bi0);
        ci1 = Math.Min(ci1, bi1);
        cj0 = Math.Max(cj0, bj0);
        cj1 = Math.Min(cj1, bj1);
        Span<float> s = stackalloc float[(MaxSpans + 1) * 2];
        for (var cj = cj0; cj <= cj1; cj++)
        for (var ci = ci0; ci <= ci1; ci++)
        {
            if (!FillSpan(in op, ci, cj, out var lo, out var hi))
                continue;
            lo = MathF.Max(lo, min.Y);
            hi = MathF.Min(hi, max.Y);
            if (hi <= lo)
                continue;
            var open = hi - lo;
            var have = ColumnNow(ci, cj, s);
            for (var k = 0; k < have.Length; k += 2)
                open -= MathF.Max(MathF.Min(have[k + 1], hi) - MathF.Max(have[k], lo), 0);
            if (open > 0.001f)
                return true;
        }
        return false;
    }

    /// <summary>Every dug cell back to the map's own ground and the log emptied (a new match on this map).</summary>
    public void Clear()
    {
        foreach (var k in _touchedCells)
        {
            int i = k % _cellsX, j = k / _cellsX;
            SlotRef(i, j) = 0;
            ChunkVersion[j / ChunkCells * ChunksX + i / ChunkCells]++;
        }
        _touchedCells.Clear();
        Blocks.BumpAll();
        _cols = 0;
        _reserved = 0; // (the span lists made stay: Reserve walks past them)
        Log.Clear();
        Pits.Clear();
        ForgetTops();
        Highest = _t.MaxHeight;
        Version++;
        BuildIslands(); // (the map's own floating islands come back with its ground)
    }

    private void Bump(int i0, int j0, int i1, int j1)
    {
        // A column's top leans on the columns next to it, and a rim's level tops reach a column further (GroundTops,
        // TerrainEditsSmooth.cs): three columns from a change, which is one cell unless cells are small.
        var pad = Sub >= 3 ? 0 : 1;
        (i0, j0, i1, j1) = (i0 - pad, j0 - pad, i1 + pad, j1 + pad);
        ForgetTops(i0, j0, i1, j1);
        var a0 = Math.Max(i0, 0) / ChunkCells;
        var a1 = Math.Min(i1, _cellsX - 1) / ChunkCells;
        var b0 = Math.Max(j0, 0) / ChunkCells;
        var b1 = Math.Min(j1, _cellsZ - 1) / ChunkCells;
        for (var b = b0; b <= b1; b++)
        for (var a = a0; a <= a1; a++)
            ChunkVersion[b * ChunksX + a]++;
        var per = BlocksX;
        for (var b = Math.Max(j0, 0) / DigBlocks.Cells; b <= Math.Min(j1, _cellsZ - 1) / DigBlocks.Cells; b++)
        for (var a = Math.Max(i0, 0) / DigBlocks.Cells; a <= Math.Min(i1, _cellsX - 1) / DigBlocks.Cells; a++)
            Blocks.Bump(b * per + a);
        Version++;
    }

    /// <summary>Turns terrain cell (i, j) into columns read off the heightfield (and its holes and caves) at their middles. Returns its first column.</summary>
    /// <inheritdoc cref="IDigGround.Reserve"/>
    public int Reserve(int columns, int most)
    {
        var from = Math.Max(_reserved, _cols);
        var want = from + Math.Max(0, columns);
        if (_spans.Length < want)
        {
            var size = Math.Max(64, want);
            Array.Resize(ref _spans, size); // (once, to the crater's size: not doubling as it digs)
            Array.Resize(ref _count, size);
            Array.Resize(ref _orig, size);
            Array.Resize(ref _fillKind, size);
            Array.Resize(ref _fillLo, size);
            GrowTops();
        }
        var made = 0;
        _reserved = from;
        while (_reserved < want && made < most)
        {
            if (_spans[_reserved] == null)
            {
                _spans[_reserved] = new float[8]; // (what Touch would make)
                made++;
            }
            _reserved++;
        }
        return want - _reserved;
    }

    /// <summary>
    /// A column on its cell's border was dug: the cells it borders become dug cells too (still the ground as built), so
    /// the hole's side can run out across the border as a slope (<see cref="GroundTops"/>) and isn't held to a cell's
    /// straight edge.
    /// </summary>
    private void TouchBeside(int ci, int cj)
    {
        int a = ci % Sub, b = cj % Sub;
        int di = a == 0 ? -1 : a == Sub - 1 ? 1 : 0, dj = b == 0 ? -1 : b == Sub - 1 ? 1 : 0;
        if (di != 0 && (uint)(ci + di) < (uint)ColsX)
            Touch((ci + di) / Sub, cj / Sub);
        if (dj != 0 && (uint)(cj + dj) < (uint)ColsZ)
            Touch(ci / Sub, (cj + dj) / Sub);
        if (di != 0 && dj != 0 && (uint)(ci + di) < (uint)ColsX && (uint)(cj + dj) < (uint)ColsZ)
            Touch((ci + di) / Sub, (cj + dj) / Sub);
    }

    private int _reserved; // (Reserve's cursor: every span list below it is made)

    private int Touch(int i, int j)
    {
        var k = j * _cellsX + i;
        ref var slot = ref SlotRef(i, j);
        if (slot != 0)
            return slot - 1;
        var first = _cols;
        var n = Sub * Sub;
        if (_cols + n > _spans.Length)
        {
            var size = Math.Max(64, Math.Max(_spans.Length * 2, _cols + n));
            Array.Resize(ref _spans, size);
            Array.Resize(ref _count, size);
            Array.Resize(ref _orig, size);
            Array.Resize(ref _fillKind, size);
            Array.Resize(ref _fillLo, size);
            GrowTops();
        }
        for (var b = 0; b < Sub; b++)
        for (var a = 0; a < Sub; a++)
        {
            var c = first + b * Sub + a;
            var s = _spans[c] ??= new float[8];
            var x = _t.OriginX + (i * Sub + a + 0.5f) * Size;
            var z = _t.OriginZ + (j * Sub + b + 0.5f) * Size;
            _count[c] = BaseSpans(x, z, s, out _orig[c]);
            LowerRoom(c); // (the skin's room is made with the spans, so a query never allocates)
            _fillKind[c] = 0;
        }
        _cols += n;
        slot = first + 1;
        ForgetCell(first);
        _touchedCells.Add(k);
        return first;
    }

    /// <summary>Takes [lo, hi] out of column <paramref name="c"/>'s spans. False when nothing solid was there.</summary>
    private bool Subtract(int c, float lo, float hi)
    {
        var s = _spans[c];
        Span<float> o = stackalloc float[(MaxSpans + 1) * 2];
        var m = SubtractSpans(new ReadOnlySpan<float>(s, 0, _count[c] * 2), lo, hi, Bedrock, o);
        if (m < 0)
            return false;
        if (s.Length < m)
            _spans[c] = s = new float[Math.Max(m, s.Length * 2)];
        o[..m].CopyTo(s);
        _count[c] = m / 2;
        LowerRoom(c); // (the skin's room is made with the spans, so a query never allocates)
        return true;
    }

    /// <summary>
    /// A column's spans <paramref name="s"/> with [lo, hi] taken out, into <paramref name="o"/> (room for MaxSpans + 1
    /// spans). Returns the floats written, or -1 when nothing solid was there or the column would need more than
    /// <see cref="MaxSpans"/> spans. Shared by flat ground and planetoids (PlanetEdits.cs).
    /// </summary>
    public static int SubtractSpans(ReadOnlySpan<float> s, float lo, float hi, float bedrock, Span<float> o)
    {
        var n = s.Length / 2;
        var m = 0;
        var any = false;
        for (var k = 0; k < n; k++)
        {
            float b = s[2 * k], t = s[2 * k + 1];
            if (t <= lo || b >= hi)
            {
                o[m++] = b;
                o[m++] = t;
                continue;
            }
            any = true;
            if (b < lo && (lo - b >= MinSpan || float.IsNegativeInfinity(b)))
            {
                o[m++] = b;
                o[m++] = lo;
            }
            if (t > hi && t - hi >= MinSpan)
            {
                o[m++] = hi;
                o[m++] = t;
            }
        }
        if (!any || m / 2 > MaxSpans)
            return -1;
        if (m == 0)
        {
            // Never dig a column away entirely (the bottom span reaches down for ever, so only a bedrock clamp gets here).
            o[m++] = float.NegativeInfinity;
            o[m++] = bedrock;
        }
        return m;
    }

    /// <summary>
    /// Adds [lo, hi] to column <paramref name="c"/>'s spans, joining what it meets (a gap under <see cref="MinSpan"/> closes
    /// too), and remembers the fill. False when it was all solid already, or the column has no room for another span.
    /// <para>A column remembers one fill, the last one, from its lowest point up: a fill of another kind over it changes
    /// how the fill below reads and is drawn, so a stack of stone with dirt on top digs as dirt. Spans per kind would
    /// be exact and cost a list per column; the simple rule has no way to make ground out of nothing.</para>
    /// </summary>
    private bool Add(int c, float lo, float hi, DigKind kind)
    {
        var s = _spans[c];
        Span<float> o = stackalloc float[(MaxSpans + 1) * 2];
        var m = AddSpans(new ReadOnlySpan<float>(s, 0, _count[c] * 2), lo, hi, o, out var airFrom);
        if (m < 0)
            return false;
        if (s.Length < m)
            _spans[c] = s = new float[Math.Max(m, s.Length * 2)];
        o[..m].CopyTo(s);
        _count[c] = m / 2;
        LowerRoom(c); // (the skin's room is made with the spans, so a query never allocates)
        _fillLo[c] = _fillKind[c] == 0 ? airFrom : MathF.Min(_fillLo[c], airFrom);
        _fillKind[c] = (byte)(GroundShape.GroundOf(kind) + 1);
        Highest = MathF.Max(Highest, s[m - 1]);
        return true;
    }

    /// <summary>
    /// A column's spans <paramref name="s"/> with [lo, hi] added (joining what it meets; a gap under <see cref="MinSpan"/>
    /// closes too), into <paramref name="o"/>. Returns the floats written, or -1 when it was all solid already or the column
    /// has no room for another span; <paramref name="airFrom"/> is where the new ground starts. Shared by flat ground and
    /// planetoids (PlanetEdits.cs).
    /// </summary>
    public static int AddSpans(ReadOnlySpan<float> s, float lo, float hi, Span<float> o, out float airFrom)
    {
        var n = s.Length / 2;
        var m = 0;
        var placed = false;
        float wantLo = lo, wantHi = hi;
        airFrom = lo; // (where the new ground starts: the part of the ball inside old ground stays what it was)
        for (var k = 0; k < n; k++)
        {
            float b = s[2 * k], t = s[2 * k + 1];
            if (b <= wantLo && t >= wantHi)
                return -1; // (it's solid already)
            if (b <= airFrom && t >= airFrom)
                airFrom = t;
            if (t < lo - MinSpan)
            {
                o[m++] = b;
                o[m++] = t;
                continue;
            }
            if (b > hi + MinSpan)
            {
                if (!placed)
                {
                    o[m++] = lo;
                    o[m++] = hi;
                    placed = true;
                }
                o[m++] = b;
                o[m++] = t;
                continue;
            }
            lo = MathF.Min(lo, b);
            hi = MathF.Max(hi, t);
        }
        if (!placed)
        {
            o[m++] = lo;
            o[m++] = hi;
        }
        return m / 2 > MaxSpans ? -1 : m;
    }

    // ---- Faces -------------------------------------------------------------------------------------------------

    /// <summary>
    /// The faces of dug terrain cell (i, j) (nothing when untouched): each span's top and underside, and the sides where a
    /// span meets air in the next column (or air meets the next column's ground, when that one is untouched heightfield,
    /// up to its sloping surface so the seam is closed). Untouched ground draws itself.
    /// <para><paramref name="smooth"/> (drawing only): rims are drawn with cut and filled corners (TerrainEditsSmooth.cs),
    /// so a hole's outline reads as a smooth curve, not a staircase of columns. Collision stays the columns.</para>
    /// </summary>
    [SkipLocalsInit] // (stack scratch, written before it is read)
    public void CellFaces<T>(int i, int j, ref T sink, bool smooth = false) where T : struct, IDigFaceSink
    {
        if (!Touched(i, j))
            return;
        var vs = Sub + 1;
        Span<bool> rim = stackalloc bool[vs * vs];
        var anyRim = smooth && RimVertices(i, j, rim);
        var first = EnsureTops(i, j);
        var cornerBase = new ReadOnlySpan<float>(_cornerBase, CellOrdinal(first) * vs * vs, vs * vs);
        var shaded = sink.Shaded;
        if (shaded)
            EnsureColours(i, j, first);
        // This cell's columns and the ring round them: their tops' corners (NaN where a column isn't dug), for the sides
        // against the next column and for the shading across columns.
        var rs = Sub + 2;
        Span<float> ring = stackalloc float[rs * rs * GroundTops.Stride];
        Span<int> ringCol = stackalloc int[rs * rs];
        for (var b = -1; b <= Sub; b++)
        for (var a = -1; a <= Sub; a++)
        {
            var k = (b + 1) * rs + a + 1;
            int ci = i * Sub + a, cj = j * Sub + b;
            var c = Col(ci, cj);
            ringCol[k] = c;
            if (c < 0)
            {
                ring.Slice(k * GroundTops.Stride, GroundTops.Stride).Fill(float.NaN);
                continue;
            }
            if ((uint)a >= (uint)Sub || (uint)b >= (uint)Sub)
            {
                var other = EnsureTops(ci / Sub, cj / Sub);
                if (shaded)
                    EnsureColours(ci / Sub, cj / Sub, other);
            }
            Tops(c).CopyTo(ring.Slice(k * GroundTops.Stride, GroundTops.Stride));
        }
        for (var b = 0; b < Sub; b++)
        for (var a = 0; a < Sub; a++)
        {
            int ci = i * Sub + a, cj = j * Sub + b;
            var c = first + b * Sub + a;
            if (anyRim && (rim[b * vs + a] || rim[b * vs + a + 1] || rim[(b + 1) * vs + a] || rim[(b + 1) * vs + a + 1]))
            {
                RimColumn(ref sink, ci, cj, c, rim.Slice(b * vs + a), vs);
                continue;
            }
            var s = new ReadOnlySpan<float>(_spans[c], 0, _count[c] * 2);
            float x0 = _t.OriginX + ci * Size, x1 = x0 + Size, z0 = _t.OriginZ + cj * Size, z1 = z0 + Size;
            var island = _islands.Length > 0 && IslandColumn(c, ci, cj); // (a floating island's column: TerrainIslands.cs)
            var rk = (b + 1) * rs + a + 1;
            var t = ring.Slice(rk * GroundTops.Stride, GroundTops.Stride);
            for (var k = 0; k < s.Length; k += 2)
            {
                float lo = s[k], hi = s[k + 1];
                var covered = k + 2 < s.Length;
                if (covered)
                {
                    // A lower top: it slopes between its corners too (GroundSkin).
                    var (col, rock) = shaded ? TopShade(c, ci, cj, End(c, k + 1)[4], covered) : default;
                    EndFace(ref sink, c, k + 1, ringCol, rs, a, b, x0, x1, z0, z1, new Vector4(col, Math.Clamp(rock, 0f, 1f)));
                }
                else
                {
                    // Its sloping top (GroundTops): two triangles, or a fan round its middle.
                    Vector3 p00 = new(x0, t[0], z0), p10 = new(x1, t[1], z0), p01 = new(x0, t[2], z1), p11 = new(x1, t[3], z1);
                    Vector3 n00 = Vector3.UnitY, n10 = Vector3.UnitY, n01 = Vector3.UnitY, n11 = Vector3.UnitY, nm = Vector3.UnitY;
                    Vector4 c00 = default, c10 = default, c01 = default, c11 = default, cm = default;
                    if (shaded)
                    {
                        TopVertex(ring, ringCol, rs, a, b, 0, out n00, out c00);
                        TopVertex(ring, ringCol, rs, a, b, 1, out n10, out c10);
                        TopVertex(ring, ringCol, rs, a, b, 2, out n01, out c01);
                        TopVertex(ring, ringCol, rs, a, b, 3, out n11, out c11);
                    }
                    if (!GroundTops.Fans(t))
                        sink.Smooth(p00, p01, p11, p10, n00, n01, n11, n10, c00, c01, c11, c10);
                    else
                    {
                        var pm = new Vector3(x0 + Size * 0.5f, t[4], z0 + Size * 0.5f);
                        if (shaded)
                        {
                            cm = _topColour[c];
                            nm = Vector3.Normalize(new Vector3(-(t[1] + t[3] - t[0] - t[2]) * 0.5f, Size, -(t[2] + t[3] - t[0] - t[1]) * 0.5f));
                        }
                        sink.Tri(pm, p00, p01, nm, n00, n01, cm, c00, c01);
                        sink.Tri(pm, p01, p11, nm, n01, n11, cm, c01, c11);
                        sink.Tri(pm, p11, p10, nm, n11, n10, cm, c11, c10);
                        sink.Tri(pm, p10, p00, nm, n10, n00, cm, c10, c00);
                    }
                }
                if (k > 0)
                {
                    // An underside: it slopes between its corners too (GroundSkin).
                    var (bc, br) = shaded ? Shade(c, End(c, k)[4], !island, x0 + Size * 0.5f, z0 + Size * 0.5f) : default; // (an island's underside sees the sky below: not darkened as cover)
                    EndFace(ref sink, c, k, ringCol, rs, a, b, x0, x1, z0, z1, new Vector4(bc * 0.85f, Math.Clamp(br, 0f, 1f)));
                }
            }
            // Each side: the edge p..q, this column's corners at its ends, the next column and its corners there.
            Side(ref sink, s, c, ci - 1, cj, new(x0, z0), new(x0, z1), -Vector3.UnitX, 0, 2, ringCol[rk - 1], 1, 3, cornerBase[b * vs + a], cornerBase[(b + 1) * vs + a]);
            Side(ref sink, s, c, ci + 1, cj, new(x1, z1), new(x1, z0), Vector3.UnitX, 3, 1, ringCol[rk + 1], 2, 0, cornerBase[(b + 1) * vs + a + 1], cornerBase[b * vs + a + 1]);
            Side(ref sink, s, c, ci, cj - 1, new(x1, z0), new(x0, z0), -Vector3.UnitZ, 1, 0, ringCol[rk - rs], 3, 2, cornerBase[b * vs + a + 1], cornerBase[b * vs + a]);
            Side(ref sink, s, c, ci, cj + 1, new(x0, z1), new(x1, z1), Vector3.UnitZ, 2, 3, ringCol[rk + rs], 0, 1, cornerBase[(b + 1) * vs + a], cornerBase[(b + 1) * vs + a + 1]);
        }
    }

    /// <summary>
    /// A lower end of column <paramref name="c"/> (a covered top, odd <paramref name="e"/>, or an underside, even), sloping
    /// between its corners (<see cref="GroundSkin"/>): two triangles, or a fan round its middle, facing up or down, with
    /// shading normals shared with the ends beside it that meet it at a corner. (a, b): the column in its cell.
    /// </summary>
    private void EndFace<T>(ref T sink, int c, int e, ReadOnlySpan<int> ringCol, int rs, int a, int b, float x0, float x1, float z0, float z1, Vector4 colour)
        where T : struct, IDigFaceSink
    {
        var t = End(c, e);
        var down = (e & 1) == 0;
        Vector3 p00 = new(x0, t[0], z0), p10 = new(x1, t[1], z0), p01 = new(x0, t[2], z1), p11 = new(x1, t[3], z1);
        var up = down ? -Vector3.UnitY : Vector3.UnitY;
        Vector3 n00 = up, n10 = up, n01 = up, n11 = up, nm = up;
        if (sink.Shaded)
        {
            n00 = EndVertex(ringCol, rs, a, b, 0, e, t[0], down);
            n10 = EndVertex(ringCol, rs, a, b, 1, e, t[1], down);
            n01 = EndVertex(ringCol, rs, a, b, 2, e, t[2], down);
            n11 = EndVertex(ringCol, rs, a, b, 3, e, t[3], down);
            nm = Vector3.Normalize(new Vector3(-(t[1] + t[3] - t[0] - t[2]) * 0.5f, Size, -(t[2] + t[3] - t[0] - t[1]) * 0.5f)) * (down ? -1 : 1);
        }
        if (!GroundTops.Fans(t))
        {
            if (down)
                sink.Smooth(p00, p10, p11, p01, n00, n10, n11, n01, colour, colour, colour, colour);
            else
                sink.Smooth(p00, p01, p11, p10, n00, n01, n11, n10, colour, colour, colour, colour);
            return;
        }
        var pm = new Vector3((x0 + x1) * 0.5f, t[4], (z0 + z1) * 0.5f);
        if (down)
        {
            sink.Tri(pm, p01, p00, nm, n01, n00, colour, colour, colour);
            sink.Tri(pm, p11, p01, nm, n11, n01, colour, colour, colour);
            sink.Tri(pm, p10, p11, nm, n10, n11, colour, colour, colour);
            sink.Tri(pm, p00, p10, nm, n00, n10, colour, colour, colour);
        }
        else
        {
            sink.Tri(pm, p00, p01, nm, n00, n01, colour, colour, colour);
            sink.Tri(pm, p01, p11, nm, n01, n11, colour, colour, colour);
            sink.Tri(pm, p11, p10, nm, n11, n10, colour, colour, colour);
            sink.Tri(pm, p10, p00, nm, n10, n00, colour, colour, colour);
        }
    }

    /// <summary>
    /// The shading normal of a lower end at its corner <paramref name="q"/> (height <paramref name="mine"/>): the mean slope
    /// of the ends of the same kind in the columns round the corner that meet it there, as <see cref="TopVertex"/> does for
    /// the highest tops, so a tunnel's roof is lit as one surface and not a facet a column.
    /// </summary>
    private Vector3 EndVertex(ReadOnlySpan<int> ringCol, int rs, int a, int b, int q, int e, float mine, bool down)
    {
        int va = a + 1 + (q & 1), vb = b + 1 + (q >> 1);
        float dx = 0, dz = 0;
        var n = 0;
        for (var k = 0; k < 4; k++)
        {
            var nc = ringCol[(vb - 1 + (k >> 1)) * rs + va - 1 + (k & 1)];
            if (nc < 0)
                continue;
            var len = _count[nc] * 2;
            for (var f = (e & 1) == 1 ? 1 : 2; f < len; f += 2)
            {
                if (!(MathF.Abs(EndCorner(nc, f, 3 - k) - mine) < GroundSkin.SameSurface))
                    continue;
                var t = End(nc, f);
                dx += (t[1] + t[3] - t[0] - t[2]) * 0.5f;
                dz += (t[2] + t[3] - t[0] - t[1]) * 0.5f;
                n++;
                break;
            }
        }
        if (n == 0)
            return down ? -Vector3.UnitY : Vector3.UnitY;
        var nv = Vector3.Normalize(new Vector3(-dx / n, Size, -dz / n));
        return down ? -nv : nv;
    }

    /// <summary>
    /// The shading normal and the colour of column (a, b)'s top at its corner <paramref name="q"/> (0..3): the mean slope and
    /// colour of the columns that share the corner's height there (one surface: <see cref="GroundTops"/>), so a slope is lit
    /// as one face, not a facet a column, and grass runs into dug dirt without a saw's edge. <paramref name="ring"/> holds
    /// the tops of the cell's columns and the ring round them.
    /// </summary>
    private void TopVertex(ReadOnlySpan<float> ring, ReadOnlySpan<int> ringCol, int rs, int a, int b, int q, out Vector3 normal, out Vector4 colour)
    {
        var mine = ring[((b + 1) * rs + a + 1) * GroundTops.Stride + q];
        // The corner in ring coordinates, and the four columns round it.
        int va = a + 1 + (q & 1), vb = b + 1 + (q >> 1);
        float dx = 0, dz = 0;
        var n = 0;
        colour = default;
        for (var k = 0; k < 4; k++)
        {
            int ma = va - 1 + (k & 1), mb = vb - 1 + (k >> 1);
            var t = ring.Slice((mb * rs + ma) * GroundTops.Stride, GroundTops.Stride);
            if (!(MathF.Abs(t[3 - k] - mine) < 0.03f))
                continue; // (not dug, or a top of its own there)
            dx += (t[1] + t[3] - t[0] - t[2]) * 0.5f;
            dz += (t[2] + t[3] - t[0] - t[1]) * 0.5f;
            colour += _topColour[ringCol[mb * rs + ma]];
            n++;
        }
        colour /= n; // (its own column is always one of them)
        normal = Vector3.Normalize(new Vector3(-dx / n, Size, -dz / n));
    }

    /// <summary>
    /// The sides of one column facing neighbour (ni, nj) along the edge p..q (outward normal <paramref name="n"/>): where
    /// this column is solid and the next is not, from both columns' span ends at the edge's ends (this one's corners
    /// <paramref name="qp"/>, <paramref name="qq"/>; the next one's, <paramref name="nc"/>, at <paramref name="np"/>,
    /// <paramref name="nq"/>), every end sloping (<see cref="GroundSkin.Walls"/>). Where the next column is untouched
    /// (<paramref name="nc"/> -1) it is solid up to the ground as built, <paramref name="sp"/> to <paramref name="sq"/>
    /// along the edge, and this column draws the faces both ways (untouched ground draws only its surface).
    /// </summary>
    [SkipLocalsInit] // (stack scratch, written before it is read)
    private void Side<T>(ref T sink, ReadOnlySpan<float> s, int c, int ni, int nj, Vector2 p, Vector2 q, Vector3 n,
        int qp, int qq, int nc, int np, int nq, float sp, float sq) where T : struct, IDigFaceSink
    {
        if ((uint)ni >= (uint)ColsX || (uint)nj >= (uint)ColsZ)
            return; // the terrain's edge
        var len = s.Length;
        Span<float> aP = stackalloc float[GroundSkin.MaxEnds];
        Span<float> aQ = stackalloc float[GroundSkin.MaxEnds];
        Span<float> bP = stackalloc float[GroundSkin.MaxEnds];
        Span<float> bQ = stackalloc float[GroundSkin.MaxEnds];
        // The lowest span reaches down for ever: clamp it under bedrock so the walls' lines stay finite (-inf less -inf is NaN).
        var floor = Bedrock - 1000f;
        for (var e = 0; e < len; e++)
        {
            aP[e] = MathF.Max(EndCorner(c, e, qp), floor);
            aQ[e] = MathF.Max(EndCorner(c, e, qq), floor);
        }
        Span<GroundSkin.WallPiece> pieces = stackalloc GroundSkin.WallPiece[GroundSkin.MaxPieces];
        var topSpan = len / 2 - 1;
        int nlen, w;
        if (nc >= 0)
        {
            nlen = _count[nc] * 2;
            for (var f = 0; f < nlen; f++)
            {
                bP[f] = MathF.Max(EndCorner(nc, f, np), floor);
                bQ[f] = MathF.Max(EndCorner(nc, f, nq), floor);
            }
            w = GroundSkin.Walls(aP[..len], aQ[..len], bP[..nlen], bQ[..nlen], pieces);
            for (var k = 0; k < w; k++)
                Piece(ref sink, p, q, pieces[k], n, c, pieces[k].Span < topSpan);
            return;
        }
        // The next column is untouched heightfield: solid up to its surface along the shared edge.
        (bP[0], bP[1], bQ[0], bQ[1]) = (floor, MathF.Max(sp, floor), floor, MathF.Max(sq, floor));
        w = GroundSkin.Walls(aP[..len], aQ[..len], bP[..2], bQ[..2], pieces);
        for (var k = 0; k < w; k++)
            Piece(ref sink, p, q, pieces[k], n, c, pieces[k].Span < topSpan);
        // Air in this column under the next one's surface: the dug wall, facing in.
        w = GroundSkin.Walls(bP[..2], bQ[..2], aP[..len], aQ[..len], pieces);
        for (var k = 0; k < w; k++)
            Piece(ref sink, p, q, pieces[k], -n, c, pieces[k].Under < topSpan || MathF.Max(sp, sq) < s[^1]);
    }

    private void Piece<T>(ref T sink, Vector2 p, Vector2 q, in GroundSkin.WallPiece w, Vector3 n, int c, bool covered) where T : struct, IDigFaceSink =>
        Wall(ref sink, Vector2.Lerp(p, q, w.U0), Vector2.Lerp(p, q, w.U1), w.Lo0, w.Lo1, w.Hi0, w.Hi1, n, c, covered);

    /// <summary>
    /// <see cref="Side{T}"/> for a column with a level top (a smoothed rim's: TerrainEditsSmooth.cs), whose neighbours'
    /// tops are level along the shared edge too.
    /// </summary>
    private void SideLevel<T>(ref T sink, ReadOnlySpan<float> s, int c, float top, int ni, int nj, Vector2 p, Vector2 q, Vector3 n) where T : struct, IDigFaceSink
    {
        if ((uint)ni >= (uint)ColsX || (uint)nj >= (uint)ColsZ)
            return; // the terrain's edge
        var nc = Col(ni, nj);
        if (nc >= 0)
        {
            // Both dug: where this column is solid and the next is not, facing out (the next column draws its own).
            var ns = new ReadOnlySpan<float>(_spans[nc], 0, _count[nc] * 2);
            for (var k = 0; k < s.Length; k += 2)
            {
                var lo = s[k];
                var hi = s[k + 1];
                var covered = k + 2 < s.Length;
                // Walk the next column's spans that overlap [lo, hi]: the gaps between them are open faces.
                var y = lo;
                for (var m = 0; m < ns.Length && y < hi; m += 2)
                {
                    if (ns[m + 1] <= y)
                        continue;
                    if (ns[m] >= hi)
                        break;
                    if (ns[m] > y)
                        Wall(ref sink, p, q, y, y, ns[m], ns[m], n, c, covered);
                    y = MathF.Max(y, ns[m + 1]);
                }
                if (y < hi)
                    Wall(ref sink, p, q, y, y, hi, hi, n, c, covered);
            }
            return;
        }
        // The next column is untouched heightfield: solid up to its surface along the shared edge.
        var sp = _t.BaseGroundTop(p.X, p.Y);
        var sq = _t.BaseGroundTop(q.X, q.Y);
        for (var k = 0; k < s.Length; k += 2)
        {
            float lo = s[k], hi = s[k + 1];
            var covered = k + 2 < s.Length;
            // This column's ground standing above the next one's surface: faces out. Air over this span (up to the next
            // span, or the sky) below the next column's surface: the dug wall, facing in.
            var g1 = covered ? s[k + 2] : float.PositiveInfinity;
            Sloped(ref sink, p, q, sp, sq, lo, hi, true, n, c, covered);
            Sloped(ref sink, p, q, sp, sq, hi, g1, false, -n, c, covered || MathF.Max(sp, sq) < top);
        }
    }

    /// <summary>
    /// A wall between a dug column and untouched ground whose surface runs from <paramref name="sp"/> to <paramref name="sq"/>
    /// along the edge: <paramref name="above"/>, the part of [lo, hi] over the surface; else the part under it. Split where
    /// the surface crosses lo or hi, so every piece's edges are straight and the seam is exact.
    /// </summary>
    private void Sloped<T>(ref T sink, Vector2 p, Vector2 q, float sp, float sq, float lo, float hi, bool above, Vector3 n, int c, bool covered)
        where T : struct, IDigFaceSink
    {
        Span<float> us = stackalloc float[4];
        var nu = 0;
        us[nu++] = 0;
        foreach (var y in (ReadOnlySpan<float>)[lo, hi])
        {
            if (!float.IsFinite(y) || (sp - y) * (sq - y) >= 0)
                continue;
            var u = (y - sp) / (sq - sp);
            if (u > 1e-4f && u < 1 - 1e-4f)
                us[nu++] = u;
        }
        us[nu++] = 1;
        us[1..(nu - 1)].Sort();
        for (var k = 0; k + 1 < nu; k++)
        {
            float u0 = us[k], u1 = us[k + 1];
            float s0 = sp + (sq - sp) * u0, s1 = sp + (sq - sp) * u1;
            var a = Vector2.Lerp(p, q, u0);
            var b = Vector2.Lerp(p, q, u1);
            if (above)
            {
                float l0 = MathF.Min(MathF.Max(lo, s0), hi), l1 = MathF.Min(MathF.Max(lo, s1), hi);
                if (hi - l0 > 0.001f || hi - l1 > 0.001f)
                    Wall(ref sink, a, b, l0, l1, hi, hi, n, c, covered);
            }
            else
            {
                float h0 = MathF.Max(MathF.Min(hi, s0), lo), h1 = MathF.Max(MathF.Min(hi, s1), lo);
                if (h0 - lo > 0.001f || h1 - lo > 0.001f)
                    Wall(ref sink, a, b, lo, lo, h0, h1, n, c, covered);
            }
        }
    }

    private void Wall<T>(ref T sink, Vector2 p, Vector2 q, float loP, float loQ, float hiP, float hiQ, Vector3 n, int c, bool covered)
        where T : struct, IDigFaceSink
    {
        var (col, rock) = Shade(c, (MathF.Min(loP, loQ) + MathF.Max(hiP, hiQ)) * 0.5f, covered, (p.X + q.X) * 0.5f, (p.Y + q.Y) * 0.5f);
        Emit(ref sink, new(p.X, loP, p.Y), new(q.X, loQ, q.Y), new(q.X, hiQ, q.Y), new(p.X, hiP, p.Y), n, col * 0.92f, rock);
    }

    /// <summary>Hands a quad on wound to face <paramref name="n"/> (diagonals' cross product, robust when one end is a point).</summary>
    private static void Emit<T>(ref T sink, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector3 col, float rock) where T : struct, IDigFaceSink
    {
        if (Vector3.Dot(Vector3.Cross(c - a, d - b), n) < 0)
            (b, d) = (d, b);
        sink.Quad(a, b, c, d, n, col, rock);
    }

    /// <summary>
    /// How column <paramref name="c"/> looks at height <paramref name="y"/> on a dug face: what a fill laid there is made of
    /// (the map's own dirt, rock or sand colour), else freshly dug ground by its depth, in the world's own colours (<see cref="DugShade"/>).
    /// </summary>
    private (Vector3 Color, float Rock) Shade(int c, float y, bool covered, float x, float z)
    {
        var (col, rock) = Shade(c, y, covered);
        if (_t.OreShade is not { } ore || _fillKind[c] != 0 && y >= _fillLo[c] - 0.01f)
            return (col, rock);
        var depth = _orig[c] - y;
        return depth > OreShadeFrom && ore.OreTint(new Vector3(x, y, z), depth, out var tint) ? (Vector3.Lerp(col, tint * (covered ? 0.6f : 1f), OreShadeShare), rock) : (col, rock);
    }

    /// <summary>A dug face through an ore body takes this much of its kind's outcrop colour (ResourceField.OreTint), deeper than <see cref="OreShadeFrom"/> m.</summary>
    public const float OreShadeShare = 0.8f, OreShadeFrom = 0.05f;

    private (Vector3 Color, float Rock) Shade(int c, float y, bool covered)
    {
        var sf = _t.Surface;
        if (_fillKind[c] == 0 || y < _fillLo[c] - 0.01f)
            return DugShade(sf, OwnColour(c), _orig[c] - y, covered);
        var (col, rock) = (GroundKind)(_fillKind[c] - 1) switch
        {
            GroundKind.Stone => (sf.StoneFill, 1f),
            GroundKind.Sand => (sf.Sand, 0.2f),
            _ => (sf.Dirt, 0.25f),
        };
        return (col * (covered ? 0.6f : 1f), rock);
    }

    /// <summary>A cut shallower than this (metres) still shows some of the surface's own colour, so a crater's edge fades into the ground round it.</summary>
    public const float ShadeFade = 0.6f;

    /// <summary><see cref="Shade"/> for a span's top: open ground as built keeps the surface's own colour, and a shallow cut fades from it (<see cref="ShadeFade"/>).</summary>
    private (Vector3 Color, float Rock) TopShade(int c, int ci, int cj, float y, bool covered)
    {
        var depth = _orig[c] - y;
        float x = _t.OriginX + (ci + 0.5f) * Size, z = _t.OriginZ + (cj + 0.5f) * Size;
        if (covered || _fillKind[c] != 0 || depth >= ShadeFade || depth <= -0.01f)
            return Shade(c, y, covered, x, z);
        var own = SurfaceColour(ci, cj, IslandColumn(c, ci, cj) ? _orig[c] : float.NaN);
        if (depth < 0.01f)
            return own;
        var (col, rock) = Shade(c, y, false, x, z);
        var f = depth / ShadeFade;
        return (Vector3.Lerp(own.Item1, col, f), own.Item2 + (rock - own.Item2) * f);
    }

    /// <summary>
    /// Freshly dug ground, in the world's own colours: just under the surface it is the ground's top colour there
    /// (<paramref name="own"/>: a snowy world digs white, a red one red) with a touch of its dirt, and deeper down it
    /// turns towards its rock and darkens; darker still under cover. Shared with <see cref="PlanetEdits"/>.
    /// </summary>
    public static (Vector3 Color, float Rock) DugShade(TerrainSurface sf, Vector3 own, float depth, bool covered) =>
        DugShade(sf.Dirt, sf.Rock, own, depth, covered);

    /// <summary><see cref="DugShade(TerrainSurface, Vector3, float, bool)"/> with the dirt and rock colours given (a planet's biomes there).</summary>
    public static (Vector3 Color, float Rock) DugShade(Vector3 dirt, Vector3 rockCol, Vector3 own, float depth, bool covered)
    {
        var f = Math.Clamp(depth / DugDeep, 0f, 1f);
        var near = Vector3.Lerp(own, dirt, DugDirt) * 0.92f;
        var deep = Vector3.Lerp(own, rockCol, DugRock) * 0.78f;
        var col = Vector3.Lerp(near, deep, f) * (covered ? 0.6f : 1f);
        return (col, Math.Clamp(0.25f + depth / 3f, 0.25f, 1f));
    }

    /// <summary>How much of the world's dirt colour shows just under the surface, and of its rock at <see cref="DugDeep"/> metres down.</summary>
    public const float DugDirt = 0.2f, DugRock = 0.4f;

    /// <summary>Depth (metres) at which dug ground has turned fully to its deep colour.</summary>
    public const float DugDeep = 4f;

    /// <summary>Column <paramref name="c"/>'s ground colour as built (made with its cell's top colours, <see cref="EnsureColours"/>).</summary>
    private Vector3 OwnColour(int c) => c < _ownColour.Length ? _ownColour[c] : _t.Surface.Grass;

    /// <summary>The surface's own colour at a column (its nearest terrain sample), for the undug tops of a dug cell; an island's top (<paramref name="top"/> finite) by the surface rules at its height.</summary>
    private (Vector3, float) SurfaceColour(int ci, int cj, float top)
    {
        if (float.IsFinite(top))
            return TerrainData.ColourOf(_t.Surface, Vector3.UnitY, top, (byte)TerrainMaterial.Grass, _t.OriginX + (ci + 0.5f) * Size, _t.OriginZ + (cj + 0.5f) * Size);
        var i = Math.Clamp((int)MathF.Round((ci + 0.5f) / Sub), 0, _t.CountX - 1);
        var j = Math.Clamp((int)MathF.Round((cj + 0.5f) / Sub), 0, _t.CountZ - 1);
        return _t.VertexColor(i, j);
    }
}
