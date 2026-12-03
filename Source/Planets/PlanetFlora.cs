using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Where a planetoid's plants stand (docs/planets/BIOMES.md): a fixed function of the world, never stored or sent. Each
/// layer of plants has a lattice of sample points on the six faces' grids (one point per <see cref="Spacing"/> metres, jittered
/// by its hash); a point takes a plant from the biomes under it by their weights and each plant's density, or none.
/// The drawing (FoliageRendererPlanet.cs) makes whole cells of a layer on worker threads; the trunk question
/// (<see cref="GatherTrunks"/>, for constructs near trees) asks only the points it needs, through a small cache.
/// Everything here reads the features' height (<see cref="Planetoid.HeightAt"/>), so any thread may ask.
/// </summary>
public sealed class PlanetFlora
{
    /// <summary>Layers: ground cover, brush, trees and boulders, monoliths.</summary>
    public const int Layers = 4;

    /// <summary>The layer of the big standing rocks (pillars, arches, needles, tors): solid to everything.</summary>
    public const int MonolithLayer = 3;

    /// <summary>Metres between a layer's sample points.</summary>
    public static readonly float[] Spacing = [0.9f, 1.8f, 4.5f, 40f];

    /// <summary>A layer's drawing cell, in metres (rounded to a power of two of the world's grid cells).</summary>
    private static readonly float[] CellMetres = [64f, 150f, 300f, 2048f];

    /// <summary>Which layer a plant grows in (-1: not a planet plant).</summary>
    public static int LayerOf(FoliageType t) => t switch
    {
        FoliageType.Grass or FoliageType.Heather or FoliageType.Scree or FoliageType.Flowers or FoliageType.Rice => 0,
        FoliageType.Shrub or FoliageType.Bracken or FoliageType.Reed or FoliageType.Bush or FoliageType.GiantFern or FoliageType.TeaBush or FoliageType.Maize => 1,
        FoliageType.Tree or FoliageType.Pine or FoliageType.Birch or FoliageType.Spruce or FoliageType.ScotsPine or FoliageType.Palm or FoliageType.Boulder or FoliageType.Log or FoliageType.MossyStones
            or FoliageType.Emergent or FoliageType.Acacia or FoliageType.Understory or FoliageType.Bamboo or FoliageType.TreeFern or FoliageType.Mangrove or FoliageType.Snag
            or FoliageType.TermiteMound or FoliageType.Banana => 2,
        FoliageType.Pillar or FoliageType.Arch or FoliageType.Needle or FoliageType.Tor => MonolithLayer,
        _ => -1,
    };

    /// <summary>
    /// The closest rows (and plants along a row) a layer may be planted: each slot must lie in a sample point's own cell, one
    /// slot at most a cell, so the slot in a cell is always the one nearest its middle (<see cref="RowSlot"/>).
    /// </summary>
    public static float RowLeast(int layer) => layer < 0 ? 0 : Spacing[layer] * 1.6f;

    /// <summary>The thickest a plant of a layer may grow (one a sample point).</summary>
    public static float MaxDensity(int layer) => layer < 0 ? 0 : 1f / (Spacing[layer] * Spacing[layer]);

    /// <summary>A planet tree's trunk (a <see cref="FoliageType.Stem"/>) as a share of the tree's height.</summary>
    public static float StemShare(FoliageType t) => t switch
    {
        FoliageType.ScotsPine => 0.86f,
        FoliageType.Palm => 0.92f,
        FoliageType.Spruce or FoliageType.Pine => 0.55f,
        FoliageType.Birch => 0.7f,
        FoliageType.Emergent => 0.72f,
        FoliageType.Acacia => 0.6f,
        FoliageType.Understory => 0.44f,
        FoliageType.TreeFern => 0.88f,
        FoliageType.Mangrove => 0.52f,
        FoliageType.Snag => 0.8f,
        _ => 0.66f,
    };

    /// <summary>How far plants are sunk into the ground (slopes leave no gap under them).</summary>
    private static float Sink(FoliageType t) => Foliage.IsTree(t) ? 0.35f : t switch
    {
        FoliageType.Boulder or FoliageType.Log or FoliageType.MossyStones => 0f,
        _ when Foliage.IsMonolith(t) => 0f,
        FoliageType.Bamboo or FoliageType.Banana => 0.02f, // (its scale is its height in metres)
        FoliageType.TermiteMound => 0.04f,
        _ => 0.06f,
    };

    public readonly Planetoid Planet;
    public readonly PlanetBiomes Biomes;

    /// <summary>Per layer: grid cells a drawing cell spans (a power of two) and how many sample points a grid cell holds across.</summary>
    public readonly int[] CellGrid = new int[Layers];

    private readonly double[] _step = new double[Layers]; // grid cells per sample point
    private readonly float[] _layerMax = new float[Layers]; // the most density any one place's biomes can add up to, per layer
    private readonly float[] _waterMax = new float[Layers]; // the same for the plants that stand in a sea's shallows (BiomePlant.Shallows)
    private readonly (Vector3 Dir, float Cos, float CosInner)[] _clear; // (inside Cos: no plants; between it and CosInner, the flat's own radius, ground dressing still lies: IsDressing)
    private readonly double _cell;

    public PlanetFlora(Planetoid planet, PlanetBiomes biomes)
    {
        Planet = planet;
        Biomes = biomes;
        _cell = planet.Cell;
        for (var l = 0; l < Layers; l++)
        {
            var g = (int)Math.Pow(2, Math.Round(Math.Log2(CellMetres[l] / _cell)));
            CellGrid[l] = Math.Clamp(g, 8, planet.N);
            _step[l] = Spacing[l] / _cell;
        }
        foreach (var b in biomes.List)
        {
            Span<float> sum = stackalloc float[Layers];
            Span<float> wet = stackalloc float[Layers];
            foreach (var p in b.Plants)
            {
                var area = Spacing[LayerOf(p.Type)] * Spacing[LayerOf(p.Type)];
                sum[LayerOf(p.Type)] += p.Rows > 0 ? p.Density / area : p.Density * (1 + p.Stand) * (1 + p.CliffFoot); // (a row plant: one a slot, at most one a sample point)
                if (p.Shallows > 0)
                    wet[LayerOf(p.Type)] += p.Density * (1 + p.Stand);
            }
            for (var l = 0; l < Layers; l++)
            {
                _layerMax[l] = MathF.Max(_layerMax[l], sum[l]);
                _waterMax[l] = MathF.Max(_waterMax[l], wet[l]);
            }
        }
        var clear = new List<(Vector3, float, float)>();
        if (biomes.ClearFlats)
            foreach (var f in planet.Features)
                if (f.Type == "flatten")
                {
                    var lat = f.Num("lat", 0) * Math.PI / 180;
                    var lon = f.Num("lon", 0) * Math.PI / 180;
                    var dir = new Vector3((float)(Math.Cos(lat) * Math.Sin(lon)), (float)Math.Sin(lat), (float)(Math.Cos(lat) * Math.Cos(lon)));
                    var reach = (f.Num("radius", 50) + f.Num("edge", 20) * 0.5) / planet.Radius;
                    clear.Add((dir, (float)Math.Cos(reach), (float)Math.Cos(f.Num("radius", 50) / planet.Radius)));
                }
        _clear = clear.ToArray();
    }

    /// <summary>Does this layer grow anything anywhere?</summary>
    public bool Grows(int layer) => _layerMax[layer] > 0;

    /// <summary>A plant at a sample point.</summary>
    public struct Plant
    {
        public FoliageType Type;
        public Vector3 Pos;   // its foot, a little sunk into the ground
        public Vector3 Up;
        public float Scale;   // trees: height in metres; others: a multiplier
        public float Yaw01;
        public float Rand;    // 0..1, for the quality filter
        public Vector3 Color, Bark;
    }

    /// <summary>Sample points along a face's grid in a layer.</summary>
    public int PointsAcross(int layer) => (int)Math.Ceiling(Planet.N / _step[layer]);

    /// <summary>The range of sample points (a0..a1, end excluded) whose base lies in drawing cell <paramref name="c"/> of a layer.</summary>
    public (int A0, int A1) PointsInCell(int layer, int c) => PointsInCell(layer, c, CellGrid[layer]);

    /// <summary>The same for cells <paramref name="g"/> grid cells across (the far trees' bigger cells).</summary>
    public (int A0, int A1) PointsInCell(int layer, int c, int g)
    {
        var s = _step[layer];
        int a0 = (int)Math.Ceiling(c * g / s), a1 = (int)Math.Ceiling((c + 1) * g / s);
        return (a0, Math.Min(a1, PointsAcross(layer)));
    }

    [ThreadStatic] private static float[]? _w;

    /// <summary>
    /// What grows at sample point (a, b) of a layer on a face, if anything. Deterministic, any thread when
    /// <paramref name="dug"/> is false; with it (the simulation's thread only: the dug ground is changed there) a point on
    /// dug ground grows nothing. The drawing's workers leave it out and hide dug plants as they upload (<see cref="IsDug"/>).
    /// </summary>
    public bool At(int layer, int face, int a, int b, out Plant plant, bool dug = false)
    {
        plant = default;
        var max = _layerMax[layer];
        if (max <= 0)
            return false;
        var key = Foliage.Hash((uint)(Biomes.Seed * 7919) ^ Foliage.Hash((uint)(face * 3 + layer) ^ Foliage.Hash((uint)a * 0x9E3779B1u ^ Foliage.Hash((uint)b))));
        var r = Unit(key);
        var area = Spacing[layer] * Spacing[layer];
        var rocks = layer == MonolithLayer; // (monoliths don't swell with the thickets: they're the land's, not its growth)
        if (r >= max * area * (rocks ? 1 : 1 + Biomes.Clumps * (PlanetBiomes.MaxVigour - 1)))
            return false; // (nothing anywhere grows this thick: the cheap answer, before any height is asked)
        var k2 = Foliage.Hash(key + 1);
        var k3 = Foliage.Hash(key + 2);
        var s = _step[layer];
        var n = Planet.N;
        double fi = (a + Unit(k2)) * s, fj = (b + Unit(k3)) * s;
        if (fi >= n || fj >= n)
            return false;
        var pl = Planet;
        pl.DirOf(face, fi, fj, out var x, out var y, out var z);
        var dir = new Vector3((float)x, (float)y, (float)z);
        var rim = false; // (in a clearing's rim: only ground dressing, framing it)
        foreach (var (cd, cos, inner) in _clear)
        {
            var dot = Vector3.Dot(cd, dir);
            if (dot > cos)
            {
                if (layer != 2 || dot > inner)
                    return false;
                rim = true;
            }
        }
        if (dug && pl.IsDugAt(dir))
            return false;
        var h = pl.HeightAt(x, y, z);
        var depth = -1f; // (over a sea's water: how deep it is there; only plants that stand in shallows grow on it)
        if (pl.HasSeasCached && pl.IsWater(x, y, z, h))
        {
            if (r >= _waterMax[layer] * area * (1 + Biomes.Clumps * (PlanetBiomes.MaxVigour - 1)))
                return false; // (nothing grows on a sea's water, but for the shallows' plants: the cheap answer first)
            pl.SeaTint(x, y, z, h, default, out depth);
            if (depth < 0)
                depth = 0;
        }
        // The slope, across one grid cell each way.
        double e = 0.7;
        pl.DirOf(face, fi + e, fj, out var x1, out var y1, out var z1);
        pl.DirOf(face, fi, fj + e, out var x2, out var y2, out var z2);
        double h1 = pl.HeightAt(x1, y1, z1), h2 = pl.HeightAt(x2, y2, z2);
        double rad = pl.Radius;
        var p0 = new Vector3((float)(x * (rad + h)), (float)(y * (rad + h)), (float)(z * (rad + h)));
        var p1 = new Vector3((float)(x1 * (rad + h1)), (float)(y1 * (rad + h1)), (float)(z1 * (rad + h1)));
        var p2 = new Vector3((float)(x2 * (rad + h2)), (float)(y2 * (rad + h2)), (float)(z2 * (rad + h2)));
        var nrm = Vector3.Cross(p2 - p0, p1 - p0);
        var nl = nrm.Length();
        var cosUp = nl > 1e-9f ? MathF.Abs(Vector3.Dot(nrm / nl, dir)) : 1f;
        var slope = depth >= 0 ? 0f : MathF.Acos(Math.Clamp(cosUp, -1f, 1f)) * (180f / MathF.PI);
        var w = _w ??= new float[PlanetBiomes.MaxBiomes];
        if (Biomes.Weights(x, y, z, rad, (float)h, slope, w, pl, out var field) <= 0)
            return false;
        var list = Biomes.List;
        var vigour = rocks ? 1f : Biomes.Vigour(x, y, z, rad); // (thickets and clearings, shared by every plant)
        if (vigour <= 0.01f)
            return false;
        // Stands (Sean, 2026-11-23: "groups of one type of tree together"): each kind's field here, and the highest of the
        // kinds that could grow here.
        var stands = _stands ??= new float[FoliageMeshes.TypeCount];
        var top = float.MinValue;
        if (layer == 2)
            for (var bi = 0; bi < list.Count; bi++)
            {
                if (w[bi] <= 0)
                    continue;
                foreach (var p in list[bi].Plants)
                {
                    if (p.Stand <= 0 || LayerOf(p.Type) != layer || slope > p.Slope || HeightFade(p, (float)h) <= 0 || depth >= 0 && depth > p.Shallows)
                        continue;
                    var sv = stands[(int)p.Type] = Biomes.StandAt(p.Type, x, y, z, rad);
                    top = MathF.Max(top, sv);
                }
            }
        var acc = 0f;
        var foot = -1f; // (how much this point is a cliff's foot, asked once, by the first plant that wants it)
        for (var bi = 0; bi < list.Count; bi++)
        {
            if (w[bi] <= 0)
                continue;
            foreach (var p in list[bi].Plants)
            {
                if (LayerOf(p.Type) != layer || slope > p.Slope || rim && !IsDressing(p.Type) || depth >= 0 && depth > p.Shallows)
                    continue;
                if (p.Rows > 0)
                {
                    // (a crop in rows: this point plants the slot in its own cell, if there is one; Unit(k5) leaves gaps)
                    var rs = w[bi] * p.Density;
                    if (r >= acc + rs)
                    {
                        acc += rs;
                        continue;
                    }
                    if (field.Share <= 0 || !RowSlot(layer, face, a, b, field.Index, p, out var sx, out var sy, out var sz, out var yaw))
                        continue;
                    var sh = pl.HeightAt(sx, sy, sz);
                    var sdir = new Vector3((float)sx, (float)sy, (float)sz);
                    var ku = Unit(Foliage.Hash(key + 3));
                    var rsize = p.SizeMin + (p.SizeMax - p.SizeMin) * (p.Skew == 1 ? ku : MathF.Pow(ku, p.Skew));
                    var rtint = 1f + p.Jitter * (Unit(Foliage.Hash(key + 4)) * 2 - 1);
                    plant.Type = p.Type;
                    plant.Up = sdir;
                    plant.Pos = new Vector3((float)(pl.Cx + sx * (rad + sh)), (float)(pl.Cy + sy * (rad + sh)), (float)(pl.Cz + sz * (rad + sh))) - sdir * (Sink(p.Type) * (Foliage.IsTree(p.Type) ? 1 : rsize));
                    plant.Scale = rsize;
                    plant.Yaw01 = p.Type is FoliageType.TeaBush or FoliageType.Maize ? yaw + 0.012f * (Unit(Foliage.Hash(key + 6)) * 2 - 1) : Unit(Foliage.Hash(key + 6)); // (a hedge or a row of maize along its row, a few degrees off)
                    plant.Rand = Unit(Foliage.Hash(key + 7));
                    plant.Color = p.Color * rtint;
                    plant.Bark = p.Bark * (0.85f + 0.3f * Unit(Foliage.Hash(key + 8)));
                    return true;
                }
                var d = p.Density * HeightFade(p, (float)h) * (rim ? 8 : 1); // (a rim takes more: the clearing's frame)
                if (d <= 0)
                    continue;
                if (p.Shore > 0 && !(pl.HasSeasCached && pl.OverSea(x, y, z, h) <= p.Shore))
                    continue; // (only on a sea's shore)
                if (p.Stand > 0 && top > float.MinValue)
                    d *= 1 + p.Stand - 2 * p.Stand * Math.Clamp((top - stands[(int)p.Type]) / StandEdge, 0f, 1f); // (1 + stand where it leads, 1 - stand where another kind does)
                if (p.Patch > 0)
                {
                    var nz = Planetoid.Noise3(x * rad / p.PatchScale, y * rad / p.PatchScale, z * rad / p.PatchScale, p.Seed + 3001);
                    d *= Math.Clamp(1 - p.Patch + p.Patch * (float)(nz * 2.4 + 1.0), 0f, 2.5f); // (about 0 to 2.2: clumps of this plant, bare between)
                }
                var share = w[bi] * d * vigour * area;
                if (p.CliffFoot > 0)
                {
                    // (thicker at a cliff's foot; the foot is asked only when the point could take this plant there: else
                    // it counts at its plain share)
                    if (r < acc + share * (1 + p.CliffFoot))
                    {
                        if (foot < 0)
                            foot = CliffFoot(face, fi, fj, h);
                        share *= 1 + p.CliffFoot * foot;
                    }
                }
                acc += share;
                if (r >= acc)
                    continue;
                var k4 = Foliage.Hash(key + 3);
                var k5 = Foliage.Hash(key + 4);
                var u = Unit(k4);
                var size = p.SizeMin + (p.SizeMax - p.SizeMin) * (p.Skew == 1 ? u : MathF.Pow(u, p.Skew));
                var tint = 1f + p.Jitter * (Unit(k5) * 2 - 1);
                var hue = 1f + p.Jitter * 0.6f * (Unit(Foliage.Hash(key + 5)) * 2 - 1);
                plant.Type = p.Type;
                plant.Up = dir;
                plant.Pos = new Vector3((float)(pl.Cx + x * (rad + h)), (float)(pl.Cy + y * (rad + h)), (float)(pl.Cz + z * (rad + h))) - dir * (Sink(p.Type) * (Foliage.IsTree(p.Type) ? 1 : size));
                plant.Scale = size;
                plant.Yaw01 = Unit(Foliage.Hash(key + 6));
                plant.Rand = Unit(Foliage.Hash(key + 7));
                plant.Color = new Vector3(p.Color.X * tint * hue, p.Color.Y * tint, p.Color.Z * tint / hue);
                plant.Bark = p.Bark * (0.85f + 0.3f * Unit(Foliage.Hash(key + 8)));
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The row slot in sample point (a, b)'s own cell of a layer on a face, for a crop in rows in field
    /// <paramref name="field"/>: the slot nearest the cell's middle, if it lies in that cell (each slot belongs to one cell,
    /// and rows at least <see cref="RowLeast"/> apart put at most one in a cell). Its unit direction, and the plant's turn
    /// (0 to 1, as the foliage shader turns it) that lays its +X along the row.
    /// </summary>
    private bool RowSlot(int layer, int face, int a, int b, int field, BiomePlant p, out double sx, out double sy, out double sz, out float yaw)
    {
        sx = sy = sz = 0;
        yaw = 0;
        var pl = Planet;
        var s = _step[layer];
        pl.DirOf(face, (a + 0.5) * s, (b + 0.5) * s, out var cx, out var cy, out var cz);
        pl.FieldLocal(field, cx, cy, cz, out var along, out var across);
        double sa = Math.Round(along / p.RowSpacing) * p.RowSpacing, sr = Math.Round(across / p.Rows) * p.Rows;
        (sx, sy, sz) = pl.FieldDir(field, sa, sr);
        pl.Locate(sx, sy, sz, out var f2, out var fi, out var fj);
        if (f2 != face || (int)Math.Floor(fi / s) != a || (int)Math.Floor(fj / s) != b)
            return false;
        var (nx, ny, nz) = pl.FieldDir(field, sa + 1, sr);
        var up = new Vector3((float)sx, (float)sy, (float)sz);
        var t = new Vector3((float)(nx - sx), (float)(ny - sy), (float)(nz - sz));
        var ex = Vector3.Normalize(Vector3.Cross(MathF.Abs(up.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX, up)); // (the frame RockObb and the shader use)
        var ez = Vector3.Cross(ex, up);
        var turn = MathF.Atan2(Vector3.Dot(t, ez), Vector3.Dot(t, ex)) / MathF.Tau;
        yaw = turn < 0 ? turn + 1 : turn;
        return true;
    }

    /// <summary>How far the ground climbs round a cliff's foot is looked for (metres), and the climbs that make one.</summary>
    private const double FootReach = 16, FootFrom = 0.6, FootFull = 1.3;

    /// <summary>
    /// 0 to 1: how much a point lies at the foot of steep ground (BiomePlant.CliffFoot: talus boulders under cliffs and
    /// tower walls). The steepest rise from it to four points <see cref="FootReach"/> metres off along the face's grid, as a
    /// gradient: from about 31 degrees (<see cref="FootFrom"/>) to full at about 52 (<see cref="FootFull"/>). Four heights.
    /// </summary>
    private float CliffFoot(int face, double fi, double fj, double h)
    {
        var pl = Planet;
        var k = FootReach / _cell;
        var rise = 0.0;
        for (var q = 0; q < 4; q++)
        {
            double a = fi + (q == 0 ? k : q == 1 ? -k : 0), b = fj + (q == 2 ? k : q == 3 ? -k : 0);
            pl.DirOf(face, a, b, out var x, out var y, out var z);
            rise = Math.Max(rise, pl.HeightAt(x, y, z) - h);
        }
        return (float)Math.Clamp((rise / FootReach - FootFrom) / (FootFull - FootFrom), 0, 1);
    }

    /// <summary>Ground dressing: lies in a clearing's rim (fallen logs, stones and boulders frame a landing ground).</summary>
    public static bool IsDressing(FoliageType t) => t is FoliageType.Log or FoliageType.MossyStones or FoliageType.Boulder;

    private static float Unit(uint h) => (h >> 8) * (1f / 16777216f);

    [ThreadStatic] private static float[]? _stands;

    /// <summary>How far behind the leading kind's stand field a kind must be to be thinned all the way (the stands' edge).</summary>
    private const float StandEdge = 0.1f;

    /// <summary>A plant's share at a height: 1 inside its heights, fading over the biomes' height edge outside them.</summary>
    private float HeightFade(BiomePlant p, float h)
    {
        if (h >= p.HeightMin && h <= p.HeightMax)
            return 1;
        var e = (h < p.HeightMin ? p.HeightMin - h : h - p.HeightMax) / Biomes.HeightSoft;
        if (e >= 1)
            return 0;
        return 1 - e * e * (3 - 2 * e);
    }

    /// <summary>Is a plant's foot on dug ground? (The simulation's thread only.)</summary>
    public bool IsDug(Vector3 foot)
    {
        var rel = foot - Planet.Center;
        var len = rel.Length();
        return len > 1 && Planet.IsDugAt(rel / len);
    }

    // ---- Trunks for constructs ------------------------------------------------------------------------------------

    /// <summary>The tallest tree a planet grows (metres): sizes are capped by the map file. 60 for the giants (Sean, 2026-11-23).</summary>
    public const float MaxTreeHeight = 60;

    // A direct-mapped cache of the tree layer's points (key, then whether a tree stands there and its plant): no
    // allocation, a fixed size, and a miss only costs the one point. Cleared when the dug ground changes. One per thread
    // (the construct contacts, the players' and zombies' movers and the shots may ask from different threads), made on a
    // thread's first question and kept for its life; a cache made for another planet is cleared.
    private const int CacheBits = 14;

    private sealed class TrunkCache
    {
        public readonly long[] Key = new long[1 << CacheBits];
        public readonly Plant[] Plant = new Plant[1 << CacheBits];
        public readonly bool[] Tree = new bool[1 << CacheBits];
        public int Dug = -1;
        public PlanetFlora? Owner;
        public readonly List<ContactShape> Scratch = new(64);
    }

    [ThreadStatic] private static TrunkCache? _cache;
    private bool _bigLogged;

    private TrunkCache CacheFor()
    {
        var c = _cache ??= new TrunkCache();
        if (!ReferenceEquals(c.Owner, this) || c.Dug != Planet.DugVersion)
        {
            Array.Clear(c.Key); // (keys are stored + 1: 0 is empty)
            c.Owner = this;
            c.Dug = Planet.DugVersion;
        }
        return c;
    }

    /// <summary>The most tree-layer points one question asks (about 90 m across): a bigger box asks none, once logged.</summary>
    private const int MaxPoints = 400;

    /// <summary>
    /// The solid trunks of the trees whose points lie round <paramref name="min"/>..<paramref name="max"/>, as boxes standing
    /// along "up" (<see cref="ShapeKind.Trunk"/>). Solid to everything (Karl, 2026-11-30: people, shots and zombies too, not
    /// only constructs as before): the world's queries ask it under <see cref="QueryLayers.Trunks"/> (PhysicsWorld.cs), and
    /// the construct contacts, whose filters leave trunks out, ask it themselves with their clearings. One face's points only
    /// (a box over a cube edge misses the far face's trees), and a group more than about 90 m across meets no trees (logged
    /// once). The navigation filter leaves trunks out (zombies steer round them on a field of their own: CurvedFlow.cs).
    /// <paramref name="rough"/>: the box's middle's <see cref="Planetoid.RoughAltitude"/> if the caller has it (it runs the world's height sum).
    /// </summary>
    public void GatherTrunks(Vector3 min, Vector3 max, List<ContactShape> into, PlanetClearings? clear = null, float rough = float.NaN)
    {
        if (!Grows(2))
            return;
        clear ??= Clear;
        var pl = Planet;
        var mid = (min + max) * 0.5f;
        var half = (max - min).Length() * 0.5f;
        if ((float.IsNaN(rough) ? pl.RoughAltitude(mid) : rough) > half + MaxTreeHeight)
            return;
        var rel = mid - pl.Center;
        var len = rel.Length();
        if (len < 1)
            return;
        var c = CacheFor();
        pl.Locate(rel.X / len, rel.Y / len, rel.Z / len, out var face, out var fi, out var fj);
        var s = _step[2];
        var reach = (half + 1.5) / _cell / s; // (in points; a trunk is at most about 1 m thick)
        int a0 = (int)Math.Floor(fi / s - reach), a1 = (int)Math.Floor(fi / s + reach);
        int b0 = (int)Math.Floor(fj / s - reach), b1 = (int)Math.Floor(fj / s + reach);
        if ((long)(a1 - a0 + 1) * (b1 - b0 + 1) > MaxPoints)
        {
            if (!_bigLogged)
                Console.WriteLine($"[flora] a group {half * 2:0} m across meets no planet trees (at most about {Math.Sqrt(MaxPoints) * Spacing[2]:0} m)");
            _bigLogged = true;
            return;
        }
        var across = PointsAcross(2);
        for (var b = Math.Max(b0, 0); b <= Math.Min(b1, across - 1); b++)
        for (var a = Math.Max(a0, 0); a <= Math.Min(a1, across - 1); a++)
        {
            var key = ((long)face << 56) | ((long)a << 28) | (uint)b;
            var slot = (int)(Foliage.Hash((uint)key ^ Foliage.Hash((uint)(key >> 28))) & ((1 << CacheBits) - 1));
            if (c.Key[slot] != key + 1)
            {
                c.Tree[slot] = At(2, face, a, b, out c.Plant[slot], dug: true) && Foliage.IsTree(c.Plant[slot].Type);
                c.Key[slot] = key + 1;
            }
            if (!c.Tree[slot])
                continue;
            var box = TrunkBox(c.Plant[slot]);
            box.Bounds(out var lo, out var hi);
            if (hi.X < min.X || lo.X > max.X || hi.Y < min.Y || lo.Y > max.Y || hi.Z < min.Z || lo.Z > max.Z)
                continue;
            if (clear is { Boxes.Count: > 0 } && clear.AnyCovers(c.Plant[slot].Pos, c.Plant[slot].Up, 0.5f))
                continue; // (cleared for an anchored base: PlanetClearings.cs)
            into.Add(ContactShape.FromObb(box, new ShapeId(ShapeKind.Trunk, (int)(key & 0x7FFFFFFF), face)));
        }
    }

    /// <summary>
    /// The clearings of the construct world last stepped on this planet (ConstructPhysics.Step): a trunk inside an anchored
    /// base is drawn folded away, so no query meets it (people, shots, zombies, placing), not only the construct contacts.
    /// </summary>
    public PlanetClearings? Clear;

    /// <summary>Does a box overlap any tree trunk? (A body or a point inside the world: spawn spots, World.Blocked.)</summary>
    public bool ObbInTrunk(in Obb box)
    {
        if (!Grows(2))
            return false;
        box.Bounds(out var lo, out var hi);
        var list = CacheFor().Scratch;
        list.Clear();
        GatherTrunks(lo, hi, list);
        for (var i = 0; i < list.Count; i++)
            if (Geometry.ObbOverlap(box, TrunkObb(list[i])))
            {
                list.Clear();
                return true;
            }
        list.Clear();
        return false;
    }

    /// <summary>The nearest tree trunk along a ray within <paramref name="maxDist"/>, or maxDist (shots, sight).</summary>
    public float RayTrunks(Vector3 o, Vector3 d, float maxDist, out Vector3 normal)
    {
        normal = default;
        if (!Grows(2))
            return maxDist;
        var best = maxDist;
        var list = CacheFor().Scratch;
        // In pieces of at most 24 m (a few dozen tree points each), skipping a piece that is all above the tallest tree.
        const float Piece = 24f;
        for (var t0 = 0f; t0 < best; t0 += Piece)
        {
            var t1 = MathF.Min(t0 + Piece, best);
            var a = o + d * t0;
            var b = o + d * t1;
            if (Planet.RoughAltitude((a + b) * 0.5f) > (t1 - t0) * 0.5f + MaxTreeHeight)
                continue;
            list.Clear();
            GatherTrunks(Vector3.Min(a, b) - new Vector3(0.1f), Vector3.Max(a, b) + new Vector3(0.1f), list);
            for (var i = 0; i < list.Count; i++)
            {
                var box = TrunkObb(list[i]);
                if (Geometry.RayObb(box, o, d, best) is { } t && t < best)
                {
                    var n = Geometry.ObbEntryNormal(box, o, d, t);
                    if (Vector3.Dot(n, box.AxisY) > 0.7f)
                        continue; // (its top, under the crown: a ray down for the ground, a spawn or a ghost, never lands on a trunk)
                    best = t;
                    normal = n;
                }
            }
            if (best <= t1)
                break;
        }
        list.Clear();
        return best;
    }

    private static Obb TrunkObb(in ContactShape s) => s.Box;

    /// <summary>A tree's trunk as a box: as tall as its stem, as thick as the stem's middle.</summary>
    public static Obb TrunkBox(in Plant p)
    {
        var up = p.Up;
        var ex = Vector3.Normalize(Vector3.Cross(MathF.Abs(up.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX, up));
        var ez = Vector3.Cross(ex, up);
        var stem = p.Scale * StemShare(p.Type);
        var r = stem * 0.024f;
        return new Obb(p.Pos + up * (stem * 0.5f), new Vector3(r, stem * 0.5f, r), ex, up, ez);
    }

    // ---- Monoliths ------------------------------------------------------------------------------------------------

    /// <summary>The biggest scale a monolith may have in a map file (an arch at 2.5 is 50 m across).</summary>
    public const float MaxMonolithScale = 2.5f;

    /// <summary>One block of a monolith at scale 1: its middle and half sizes, in the rock's own frame (+Y up, the foot at 0).</summary>
    public readonly record struct RockBox(Vector3 Mid, Vector3 Half);

    private static RockBox B(float x, float y0, float y1, float z, float hx, float hz) =>
        new(new Vector3(x, (y0 + y1) * 0.5f, z), new Vector3(hx, (y1 - y0) * 0.5f, hz));

    // Each starts 3 m under its foot, so it meets sloping ground; stacked blocks overlap by 0.3 m (no shared faces).
    private static readonly RockBox[] PillarBoxes =
        [B(0, -3, 6.2f, 0, 3.2f, 3), B(0.3f, 5.9f, 11.2f, -0.2f, 2.8f, 2.6f), B(-0.2f, 10.9f, 16.2f, 0.2f, 2.6f, 2.4f),
         B(0.2f, 15.9f, 21.2f, 0, 2.3f, 2.2f), B(0, 20.9f, 23, 0.1f, 1.8f, 1.7f)];
    private static readonly RockBox[] NeedleBoxes =
        [B(0, -3, 8.2f, 0, 2, 2), B(0.2f, 7.9f, 14.2f, 0, 1.5f, 1.4f), B(0, 13.9f, 20.2f, 0.2f, 1, 1), B(0.1f, 19.9f, 24, 0, 0.6f, 0.6f)];
    private static readonly RockBox[] ArchBoxes =
        [B(-8, -3, 1.6f, 0, 3.1f, 3.2f), B(8, -3, 1.6f, 0, 3.1f, 3.2f), B(-8, -3, 12.2f, 0.1f, 2.4f, 2.6f), B(8, -3, 12.2f, -0.1f, 2.4f, 2.6f),
         B(-6.5f, 11.7f, 15.6f, 0, 4, 2.4f), B(0, 12.9f, 16.4f, 0.05f, 4, 2.3f), B(6.5f, 11.7f, 15.6f, 0, 4, 2.4f)];
    private static readonly RockBox[] TorBoxes =
        [B(0, -3, 3, 0, 5, 4), B(0.6f, 2.7f, 5.2f, 0.3f, 4, 3.4f), B(-0.4f, 4.9f, 6.9f, -0.2f, 3.2f, 2.8f), B(0.3f, 6.6f, 8.4f, 0.2f, 2.2f, 2)];

    /// <summary>A monolith's blocks at scale 1 (the drawing's mesh and the solid boxes are both made from these).</summary>
    public static RockBox[] MonolithBoxes(FoliageType t) => t switch
    {
        FoliageType.Pillar => PillarBoxes,
        FoliageType.Needle => NeedleBoxes,
        FoliageType.Arch => ArchBoxes,
        FoliageType.Tor => TorBoxes,
        _ => [],
    };

    /// <summary>The furthest any monolith block reaches from its foot, sideways or up, at scale 1 (metres).</summary>
    private const float MonolithReach = 25;

    /// <summary>The solid box's share of a block's size: the drawn corners are pulled in 0 to 7% (FoliageMeshes.RockBlock).</summary>
    private const float DrawnShare = 0.965f;

    /// <summary>A monolith's block as a world box: the plant's frame (as the foliage shader makes it), its yaw and scale.</summary>
    public static Obb RockObb(in Plant p, in RockBox b)
    {
        var up = p.Up;
        var ex = Vector3.Normalize(Vector3.Cross(MathF.Abs(up.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX, up));
        var ez = Vector3.Cross(ex, up);
        var a = p.Yaw01 * MathF.Tau;
        float c = MathF.Cos(a), sn = MathF.Sin(a);
        var ax = ex * c + ez * sn; // (the mesh's +X after the shader's yaw)
        var az = ez * c - ex * sn;
        var m = b.Mid * p.Scale;
        return new Obb(p.Pos + ax * m.X + up * m.Y + az * m.Z, b.Half * (p.Scale * DrawnShare), ax, up, az);
    }

    // The monolith points a question has met, per thread (players, shots and constructs ask from the simulation; a
    // window's camera may ask too): a small direct-mapped cache, keyed by the flora and the point.
    [ThreadStatic] private static long[]? _rockKey;
    [ThreadStatic] private static Plant[]? _rockPlant;
    [ThreadStatic] private static bool[]? _rockHas;
    [ThreadStatic] private static PlanetFlora? _rockOwner;
    private const int RockCacheBits = 10;

    private bool RockAt(int face, int a, int b, out Plant p)
    {
        if (!ReferenceEquals(_rockOwner, this) || _rockKey == null)
        {
            _rockKey = new long[1 << RockCacheBits];
            _rockPlant = new Plant[1 << RockCacheBits];
            _rockHas = new bool[1 << RockCacheBits];
            _rockOwner = this;
        }
        var key = ((long)face << 56) | ((long)a << 28) | (uint)b;
        var slot = (int)(Foliage.Hash((uint)key ^ Foliage.Hash((uint)(key >> 28))) & ((1 << RockCacheBits) - 1));
        if (_rockKey[slot] != key + 1)
        {
            _rockHas![slot] = At(MonolithLayer, face, a, b, out _rockPlant![slot]); // (monoliths stand whatever is dug round them)
            _rockKey[slot] = key + 1;
        }
        p = _rockPlant![slot];
        return _rockHas![slot];
    }

    /// <summary>
    /// The monolith points of face <paramref name="f"/> whose rocks may reach a sphere round <paramref name="mid"/>; false if
    /// none can (callers ask all six faces: near a cube edge both faces' rocks count). <paramref name="rough"/> is the
    /// point's <see cref="Planetoid.RoughAltitude"/>, worked out by the first face that needs it (NaN until then): it runs the
    /// world's whole height sum, and asked by each of six faces it was most of a zombie's ground gather (terrain brief P).
    /// </summary>
    private bool RockRange(Vector3 mid, float half, int f, ref float rough, out int a0, out int a1, out int b0, out int b1)
    {
        a0 = a1 = b0 = b1 = 0;
        if (!Grows(MonolithLayer))
            return false;
        var pl = Planet;
        var reach = MonolithReach * MaxMonolithScale + half;
        var rel = mid - pl.Center;
        var len = rel.Length();
        if (len < 1)
            return false;
        var dir = rel / len;
        Planetoid.FaceBasis(f, out var fn, out var fu, out var fv);
        var dn = Vector3.Dot(dir, fn);
        if (dn < 0.5f)
            return false; // (more than 60 degrees round from this face's middle: past its edge by far more than any reach)
        if (float.IsNaN(rough))
            rough = pl.RoughAltitude(mid);
        if (rough > reach)
            return false;
        var s = _step[MonolithLayer];
        var r = reach / _cell / s * 1.5; // (the equiangular grid's cells shrink by under a third towards a face's edges)
        if (r > 16)
            return false; // (a question over about 600 m across: nothing asks one)
        var n = Planet.N;
        double fi = (Planetoid.Unwarp(Vector3.Dot(dir, fu) / dn) + 1) * 0.5 * n, fj = (Planetoid.Unwarp(Vector3.Dot(dir, fv) / dn) + 1) * 0.5 * n;
        var across = PointsAcross(MonolithLayer);
        a0 = Math.Max((int)Math.Floor(fi / s - r), 0);
        a1 = Math.Min((int)Math.Floor(fi / s + r), across - 1);
        b0 = Math.Max((int)Math.Floor(fj / s - r), 0);
        b1 = Math.Min((int)Math.Floor(fj / s + r), across - 1);
        return a0 <= a1 && b0 <= b1;
    }

    /// <summary>
    /// The monoliths' blocks round <paramref name="min"/>..<paramref name="max"/> as boxes (<see cref="ShapeKind.Rock"/>,
    /// index = the point, sub = the block). Solid to everything: people, constructs and shots (PhysicsWorld, the construct
    /// contacts).
    /// <paramref name="rough"/>: as <see cref="GatherTrunks"/>'s.
    /// </summary>
    public void GatherRocks(Vector3 min, Vector3 max, List<ContactShape> into, float rough = float.NaN)
    {
        var mid = (min + max) * 0.5f;
        var half = (max - min).Length() * 0.5f;
        for (var f = 0; f < 6; f++)
        {
            if (!RockRange(mid, half, f, ref rough, out var a0, out var a1, out var b0, out var b1))
                continue;
            for (var b = b0; b <= b1; b++)
            for (var a = a0; a <= a1; a++)
            {
                if (!RockAt(f, a, b, out var p))
                    continue;
                var boxes = MonolithBoxes(p.Type);
                for (var k = 0; k < boxes.Length; k++)
                {
                    var box = RockObb(p, boxes[k]);
                    box.Bounds(out var lo, out var hi);
                    if (hi.X < min.X || lo.X > max.X || hi.Y < min.Y || lo.Y > max.Y || hi.Z < min.Z || lo.Z > max.Z)
                        continue;
                    into.Add(ContactShape.FromObb(box, new ShapeId(ShapeKind.Rock, (f << 24) ^ (a << 12) ^ b, k)));
                }
            }
        }
    }

    /// <summary>Does a box overlap any monolith block? (Placing parts and ghosts, a body or a point inside the world.)</summary>
    public bool ObbInRock(in Obb box)
    {
        box.Bounds(out var min, out var max);
        var mid = (min + max) * 0.5f;
        var half = (max - min).Length() * 0.5f;
        var rough = float.NaN;
        for (var f = 0; f < 6; f++)
        {
            if (!RockRange(mid, half, f, ref rough, out var a0, out var a1, out var b0, out var b1))
                continue;
            for (var b = b0; b <= b1; b++)
            for (var a = a0; a <= a1; a++)
            {
                if (!RockAt(f, a, b, out var p))
                    continue;
                foreach (var rb in MonolithBoxes(p.Type))
                    if (Geometry.ObbOverlap(box, RockObb(p, rb)))
                        return true;
            }
        }
        return false;
    }

    /// <summary>The nearest monolith block along a ray within <paramref name="maxDist"/>, or maxDist.</summary>
    public float RayRocks(Vector3 o, Vector3 d, float maxDist, out Vector3 normal)
    {
        normal = default;
        var best = maxDist;
        // (Long rays are asked in pieces of at most 400 m, so each piece asks a few points.)
        for (var t0 = 0f; t0 < best; t0 += 400f)
        {
            var t1 = MathF.Min(t0 + 400f, best);
            var mid = o + d * ((t0 + t1) * 0.5f);
            var rough = float.NaN;
            for (var f = 0; f < 6; f++)
            {
                if (!RockRange(mid, (t1 - t0) * 0.5f, f, ref rough, out var a0, out var a1, out var b0, out var b1))
                    continue;
                for (var b = b0; b <= b1; b++)
                for (var a = a0; a <= a1; a++)
                {
                    if (!RockAt(f, a, b, out var p))
                        continue;
                    foreach (var rb in MonolithBoxes(p.Type))
                    {
                        var box = RockObb(p, rb);
                        if (Geometry.RayObb(box, o, d, best) is { } t && t < best)
                        {
                            best = t;
                            normal = Geometry.ObbEntryNormal(box, o, d, t);
                        }
                    }
                }
            }
            if (best <= t1)
                break;
        }
        return best;
    }
}
