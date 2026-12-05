using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// A planetoid (docs/planets/PLANETS.md): a whole world kilometres across, with ground all the way round and gravity
/// towards its centre. Its surface is a <b>cube-sphere</b>: six faces of a cube, each a grid of <see cref="N"/> x
/// <see cref="N"/> cells, pushed out onto a sphere (equiangular, so the cells are nearly square everywhere) and raised
/// along "up" (away from the centre) by the map's terrain features. Nothing is built whole: a vertex's height is a
/// function of its direction alone (<see cref="HeightAt"/>), so any part of the world can be worked out on its own, the
/// same on every peer, and the vertices on a face's edge are bit for bit the neighbouring face's.
/// <para>
/// Collision: two triangles per cell (split along the cell's (0,0)-(1,1) diagonal, as the drawing splits them), handed to
/// the capsule mover and shape casts by <see cref="Gather"/>; rays march along the ray and settle on the triangles
/// (<see cref="Raycast"/>). Vertices are cached in small tiles (<see cref="Tile"/>) made on first use and dropped when
/// unused. Drawing: <see cref="PlanetRenderer"/> (CDLOD per face).
/// </para>
/// Directions use the world's axes: the faces are +X, -X, +Y, -Y, +Z, -Z in that order.
/// </summary>
public sealed partial class Planetoid
{
    /// <summary>The centre (world metres).</summary>
    public double Cx, Cy, Cz;

    /// <summary>The radius of the ground at height 0 (metres).</summary>
    public double Radius;

    /// <summary>Cells along a face's side (a power of two, at least 64).</summary>
    public int N;

    /// <summary>Height of the ground before any feature (metres).</summary>
    public double Base;

    /// <summary>The one height every height over this world is measured from (m from its centre): <see cref="Radius"/> plus <see cref="Base"/>. The air, the sky and the HUD's heights all use it.</summary>
    public float Ground => (float)(Radius + Base);

    /// <summary>Gravity at the surface (m/s2).</summary>
    public float Strength;

    /// <summary>Colours of the ground (grass, dirt, rock, sand, snow, slope rules): as a flat terrain's.</summary>
    public TerrainSurface Surface = new();

    /// <summary>The world's biomes (docs/planets/BIOMES.md), or null: one surface everywhere and no plants.</summary>
    public PlanetBiomes? Biomes;

    /// <summary>The biomes as written in the map file (written back as they were).</summary>
    public string? BiomesJson;

    private PlanetFlora? _flora;

    /// <summary>Where the biomes' plants stand (null without biomes). Made on first use.</summary>
    public PlanetFlora? Flora => Biomes is { } b ? _flora ??= new PlanetFlora(this, b) : null;

    /// <summary>The terrain features (noise, mountain, flatten, crater), in order.</summary>
    public List<TerrainFeature> Features = new();

    /// <summary>Lowest and highest the ground can be (metres above <see cref="Radius"/>), worked out from the features' own limits.</summary>
    public float MinHeight, MaxHeight;

    // ---- A hollow planetoid (PLANETS.md "Hollow planetoids"): a crust round a glowing cavity ----------------------------

    /// <summary>How thick the crust is under the base height (metres; 0: solid all the way down).</summary>
    public double Crust;

    /// <summary>The cavity's light: its walls' glowing seams and the core's colour.</summary>
    public Vector3 Glow = new(1f, 0.55f, 0.2f);

    /// <summary>The radius of the glowing core at the centre (metres; 0: none). A light only: nothing touches it.</summary>
    public float CoreRadius;

    /// <summary>
    /// The heaviest ship that may land from space (tonnes, with what it carries; 0: no limit), and why, as its riders are
    /// told (WORLDS.md "Landing limits": a capital ship waits in orbit and a shuttle goes down).
    /// </summary>
    public double LandingTonnes;

    public string LandingWhy = "";

    /// <summary>Is there a cavity inside?</summary>
    public bool Hollow => Crust > 0;

    /// <summary>The cavity's roof as an altitude (metres above <see cref="Radius"/>): everything below it is air. -infinity when solid.</summary>
    public float Inner => Crust > 0 ? (float)(Base - Crust) : float.NegativeInfinity;

    /// <summary>The cavity's radius (0 when solid).</summary>
    public double InnerRadius => Crust > 0 ? Radius + Base - Crust : 0;

    /// <summary>How far inside the cavity the pull turns round under a hole dug through the crust (metres).</summary>
    public const float HoleLip = 2.1f;

    /// <summary>
    /// Where the pull turns round along a point's line from the centre (<paramref name="rel"/>, <paramref name="d"/> long):
    /// the cavity's wall, or <see cref="HoleLip"/> inside it under a column dug right through. Someone who falls through
    /// a hole comes to rest just inside the cavity, clear of the hole's rim whichever way they stand, and walks off over the
    /// roof round it, dropping onto it; turned at the wall itself they would hang level with the rim and catch on it.
    /// </summary>
    public float TurnRadius(Vector3 rel, float d)
    {
        var inner = (float)InnerRadius;
        if (d > inner - HoleLip && d < inner + HoleLip && _edits is { OpenToCavity: true } e && e.TryColumn(rel.X / d, rel.Y / d, rel.Z / d, out var spans) && spans[1] <= Inner)
            return inner - HoleLip;
        return inner;
    }

    public Vector3 Center => new((float)Cx, (float)Cy, (float)Cz);

    /// <summary>A cell's side along the ground at the middle of a face (metres): a quarter of the circumference over <see cref="N"/>.</summary>
    public double Cell => Radius * Math.PI / 2 / N;

    /// <summary>The level-of-detail levels: level 0 is <see cref="PageCells"/> cells across, the top one a whole face.</summary>
    public int Levels => (int)Math.Round(Math.Log2(N / (double)PageCells)) + 1;

    public const int PageCells = 64;

    /// <summary>Cells along a cached tile's side (its vertices: one more).</summary>
    public const int Tile = 32;

    private const int TileVerts = Tile + 1;

    /// <summary>Cached tiles kept before the least recently used are dropped (17 KB each).</summary>
    public const int Budget = 1024;

    public const double Quantum = TerrainGen.Quantum;

    /// <summary>Feature types and their keys (lat / lon in degrees; lat 90 is the +Y pole, lon 0 faces +Z, 90 faces +X).</summary>
    private static readonly Dictionary<string, (string[] Keys, string[] Required)> Schema = new(StringComparer.OrdinalIgnoreCase)
    {
        ["noise"] = (["amplitude", "scale", "octaves", "persistence", "lacunarity", "seed", "ridged", "lat", "lon", "radius", "edge"], ["amplitude", "scale"]),
        ["mountain"] = (["lat", "lon", "radius", "height", "seed", "ridges", "erosion", "warp"], ["lat", "lon", "radius", "height"]),
        ["flatten"] = (["lat", "lon", "radius", "height", "edge"], ["lat", "lon", "radius"]),
        ["crater"] = (["lat", "lon", "radius", "depth", "rim"], ["lat", "lon", "radius", "depth"]),
        ["rift"] = (["lat", "lon", "bearing", "length", "width", "depth", "floor", "wander", "seed", "steps", "sharp", "fall", "sides", "sideLength"], ["lat", "lon", "length", "width", "depth"]),
        ["terrace"] = (["step", "sharp", "lat", "lon", "radius", "edge"], ["step"]),
        ["ridge"] = (["lat", "lon", "bearing", "length", "width", "height", "peaks", "rough", "wander", "seed"], ["lat", "lon", "length", "width", "height"]),
        ["crevasses"] = (["lat", "lon", "radius", "edge", "bearing", "spacing", "length", "width", "depth", "share", "spread", "lip", "seed"], ["lat", "lon", "radius"]),
        ["cave"] = (["lat", "lon", "bearing", "radius", "chamber", "cover", "climb", "wander", "seed"], ["lat", "lon", "bearing"]),
        ["drifts"] = (["lat", "lon", "radius", "edge", "bearing", "amplitude", "scale", "stretch", "octaves", "seed"], ["lat", "lon", "radius", "amplitude"]),
        ["sea"] = (["lat", "lon", "radius", "edge", "depth", "coast", "rough", "water", "seed"], ["lat", "lon", "radius", "depth"]),
        ["karst"] = (["lat", "lon", "radius", "edge", "spacing", "width", "height", "flat", "share", "seed"], ["lat", "lon", "radius"]),
        ["escarpment"] = (["lat", "lon", "radius", "height", "edge", "wall", "wander", "tilt", "rough", "talus", "open", "bearing", "length", "seed"], ["lat", "lon", "radius", "height"]),
        ["hummocks"] = (["lat", "lon", "radius", "edge", "spacing", "width", "height", "share", "stretch", "bearing", "seed"], ["lat", "lon", "radius"]),
        ["gullies"] = (["lat", "lon", "radius", "edge", "inner", "depth", "spacing", "stretch", "octaves", "seed"], ["lat", "lon", "radius"]),
        ["outcrops"] = (["lat", "lon", "radius", "edge", "spacing", "width", "height", "share", "stretch", "wall", "dip", "layer", "patch", "patchScale", "seed"], ["lat", "lon", "radius"]),
        ["river"] = (["lat", "lon", "path", "toLat", "toLon", "steer", "bearing", "length", "width", "mouth", "depth", "drop", "bank", "fall", "wander", "meander", "bends", "bendLength", "zigzag", "rough", "silt", "forest", "seed"], ["lat", "lon", "width"]),
        ["field"] = (["lat", "lon", "length", "width", "bearing", "square", "wander", "edge", "step", "sharp", "flat", "cut", "crop", "overgrown", "seed"], ["lat", "lon", "length", "width"]),
    };

    public static IEnumerable<string> FeatureTypes => Schema.Keys;

    // ---- Faces ----------------------------------------------------------------------------------------------------

    // Each face: its outward normal and the axes its grid's i and j run along, chosen so v x u = n (the same handedness as
    // the flat terrain's x and z: the drawing's index list and the collision's winding are then the flat ones). Every axis
    // is a unit vector along a world axis, so a cube point's components are exactly 1, -1 or a warped coordinate.
    private static readonly (int N, int U, int V)[] FaceAxes =
    [
        // (axis index * 2 + (negative ? 1 : 0)) for normal, u, v: 0 +X, 1 -X, 2 +Y, 3 -Y, 4 +Z, 5 -Z
        (0, 2, 5), // +X: u +Y, v -Z
        (1, 2, 4), // -X: u +Y, v +Z
        (2, 5, 0), // +Y: u -Z, v +X
        (3, 4, 0), // -Y: u +Z, v +X
        (4, 2, 0), // +Z: u +Y, v +X
        (5, 2, 1), // -Z: u +Y, v -X
    ];

    private static void Axis(int a, out double x, out double y, out double z)
    {
        var s = (a & 1) == 0 ? 1.0 : -1.0;
        x = a >> 1 == 0 ? s : 0;
        y = a >> 1 == 1 ? s : 0;
        z = a >> 1 == 2 ? s : 0;
    }

    /// <summary>A face's normal and grid axes as vectors.</summary>
    public static void FaceBasis(int face, out Vector3 n, out Vector3 u, out Vector3 v)
    {
        var (fn, fu, fv) = FaceAxes[face];
        Axis(fn, out var x, out var y, out var z);
        n = new Vector3((float)x, (float)y, (float)z);
        Axis(fu, out x, out y, out z);
        u = new Vector3((float)x, (float)y, (float)z);
        Axis(fv, out x, out y, out z);
        v = new Vector3((float)x, (float)y, (float)z);
    }

    /// <summary>Equiangular warp of a face coordinate in -1..1 (exactly odd, and exactly 0 and +-1 at the middle and edges).</summary>
    public static double Warp(double a)
    {
        if (a == 0)
            return 0;
        var m = Math.Abs(a);
        var w = m == 1 ? 1 : Math.Tan(m * (Math.PI / 4));
        return a < 0 ? -w : w;
    }

    internal static double Unwarp(double w) => Math.Atan(w) * (4 / Math.PI);

    /// <summary>
    /// The unit direction of grid point (<paramref name="fi"/>, <paramref name="fj"/>) on <paramref name="face"/> (0..N
    /// along each side; outside that range it carries on over the cube face's plane, for the drawing's aprons).
    /// </summary>
    public void DirOf(int face, double fi, double fj, out double x, out double y, out double z)
    {
        var wa = Warp(2 * fi / N - 1);
        var wb = Warp(2 * fj / N - 1);
        var (fn, fu, fv) = FaceAxes[face];
        double px = 0, py = 0, pz = 0;
        Add(fn, 1, ref px, ref py, ref pz);
        Add(fu, wa, ref px, ref py, ref pz);
        Add(fv, wb, ref px, ref py, ref pz);
        var len = Math.Sqrt(px * px + py * py + pz * pz);
        x = px / len;
        y = py / len;
        z = pz / len;

        static void Add(int a, double w, ref double px, ref double py, ref double pz)
        {
            var v = (a & 1) == 0 ? w : -w;
            switch (a >> 1)
            {
                case 0: px = v; break;
                case 1: py = v; break;
                default: pz = v; break;
            }
        }
    }

    /// <summary>Which face a direction is on, and where on its grid (continuous, 0..N).</summary>
    public void Locate(double x, double y, double z, out int face, out double fi, out double fj)
    {
        double ax = Math.Abs(x), ay = Math.Abs(y), az = Math.Abs(z);
        if (ax >= ay && ax >= az)
            face = x >= 0 ? 0 : 1;
        else if (ay >= az)
            face = y >= 0 ? 2 : 3;
        else
            face = z >= 0 ? 4 : 5;
        var (fn, fu, fv) = FaceAxes[face];
        var dn = Comp(fn, x, y, z);
        fi = (Unwarp(Comp(fu, x, y, z) / dn) + 1) * 0.5 * N;
        fj = (Unwarp(Comp(fv, x, y, z) / dn) + 1) * 0.5 * N;

        static double Comp(int a, double x, double y, double z)
        {
            var c = (a >> 1) switch { 0 => x, 1 => y, _ => z };
            return (a & 1) == 0 ? c : -c;
        }
    }

    // ---- Heights --------------------------------------------------------------------------------------------------

    private sealed class Placed
    {
        public required TerrainFeature F;
        public double Dx, Dy, Dz; // centre direction (features placed by lat / lon)
        public double Ex, Ey, Ez, Nx, Ny, Nz; // east and north there
        public double CosReach = -2; // dot(dir, centre) above this: inside the feature's reach
        public TerrainGen.Mountain? Mountain;
        public bool Local; // placed by lat / lon
        // The feature's numbers, read once (HeightAt runs for every vertex: a lookup by name there cost more than the noise):
        // noise: A amplitude, B scale, C persistence, D lacunarity, I octaves, J seed, Flag ridged, R radius, E edge (R 0: everywhere)
        // flatten: R radius, E edge, A height; crater: R radius, A depth, B rim
        // rift: A depth, B half length, C half width, D floor share, E wander, G wander's wavelength, Sin / Cos of the bearing, J seed,
        //   S step (0: smooth walls), T a riser's share of a step, M fall (metres a metre along), Floor the level floor's heights
        //   along its length (with "fall"), Side its side canyons (SideStride numbers each)
        // escarpment: A height, R radius (open: the high ground's depth behind the wall), E apron, C wall, D wander, H tilt,
        //   K rough, L talus share, G the top's level (worked out from the ground at its foot), Flag open, B half length,
        //   Sin / Cos of the bearing, J seed
        // hummocks: R radius, E edge, G spacing (across), C knoll radius, A knoll height, D share, K stretch, Sin / Cos, J seed
        // gullies: R radius, E edge, B inner radius, A depth, C spacing, K stretch, G the middle radius, I octaves, J seed
        // terrace: A step, B the riser's share of a step, R radius, E edge (R 0: everywhere)
        // ridge: A height, B half length, C half width, D peaks (how far the crest dips into passes), E wander, G the
        //   crest's wavelength, H rough, Sin / Cos of the bearing, J seed
        // crevasses: R radius, E edge, A depth, B half length, C half width, G spacing, D share, H spread (radians), K lip,
        //   Sin / Cos of the bearing, J seed
        // karst: R radius, E edge, C tower radius, A tower height, D share, G spacing, H flat top's share, J seed
        // drifts: R radius, E edge, A amplitude, B scale (across the wind), D stretch (along it), I octaves, J seed, Sin / Cos
        // field: A step (0: no terraces), T a riser's share of a step, B half length, C half width, M squareness (2 an
        //   ellipse), H wander, E edge, D flat, K cut, G the level (worked out from the ground round it), S crop, L overgrown,
        //   Sin / Cos of the bearing, J seed (PlanetFields.cs)
        // sea: R radius, E edge (the shore's width), A depth, H coast (how ragged), B the coast's noise scale, K rough (a dry
        //   bed's own relief), G the water's level (worked out from the ground round it), Flag water, J seed
        public double A, B, C, D, E, G, H, K, L, M, R, S, T, Sin, Cos;
        public int I, J;
        public bool Flag;
        public double[]? Floor, Side;
        public RiverData? River; // river: its course, levels and bins (PlanetoidRivers.cs)
    }

    [NotBaked]
    private Placed[]? _placed;

    private Placed[] PlacedFeatures => _placed ??= Place();

    private Placed[] Place()
    {
        var shapes = Features.Where(f => f.Type != "cave").ToList(); // (a cave is dug, not drawn: PlanetCaves.cs)
        var list = new Placed[shapes.Count];
        for (var k = 0; k < shapes.Count; k++)
        {
            var f = shapes[k];
            var p = new Placed { F = f, Local = f.Has("lat") };
            switch (f.Type)
            {
                case "noise":
                    p.A = f.Num("amplitude", 0); p.B = f.Num("scale", 100); p.C = f.Num("persistence", 0.5); p.D = f.Num("lacunarity", 2);
                    p.I = (int)f.Num("octaves", 4); p.J = (int)f.Num("seed", 1); p.Flag = f.Get("ridged") is true;
                    p.R = p.Local ? f.Num("radius", 1) : 0; p.E = Math.Max(f.Num("edge", p.R * 0.5), 0.01);
                    break;
                case "flatten":
                    p.R = f.Num("radius", 1); p.E = Math.Max(f.Num("edge", 20), 0.01); p.A = f.Num("height", 0);
                    break;
                case "crater":
                    p.R = f.Num("radius", 1); p.A = f.Num("depth", 1); p.B = f.Num("rim", p.A * 0.25);
                    break;
                case "rift":
                    p.A = f.Num("depth", 1); p.B = f.Num("length", 1) * 0.5; p.C = f.Num("width", 1) * 0.5;
                    p.D = Math.Clamp(f.Num("floor", 0.3), 0, 0.95); p.E = Math.Abs(f.Num("wander", 0)); p.G = Math.Max(p.C * 8, 1);
                    p.Sin = Math.Sin(f.Num("bearing", 0) * Math.PI / 180); p.Cos = Math.Cos(f.Num("bearing", 0) * Math.PI / 180);
                    p.J = (int)f.Num("seed", 1);
                    p.S = Math.Max(f.Num("steps", 0), 0); p.T = 1 - Math.Clamp(f.Num("sharp", 0.8), 0, 0.98);
                    p.M = Math.Max(f.Num("fall", 0), 0) / 1000;
                    p.Side = RiftSides(f, p);
                    break;
                case "escarpment":
                    p.A = f.Num("height", 100); p.R = f.Num("radius", 1); p.E = Math.Max(f.Num("edge", p.A * 1.2), 1);
                    p.C = Math.Max(f.Num("wall", Math.Max(p.A * 0.18, 6)), 1); p.D = Math.Clamp(f.Num("wander", 0.25), 0, 0.45);
                    p.H = f.Num("tilt", p.A * 0.06); p.K = Math.Max(f.Num("rough", p.A * 0.03), 0); p.L = Math.Clamp(f.Num("talus", 0.22), 0, 0.6);
                    p.Flag = f.Get("open") is true; p.B = f.Num("length", 0) * 0.5;
                    p.Sin = Math.Sin(f.Num("bearing", 0) * Math.PI / 180); p.Cos = Math.Cos(f.Num("bearing", 0) * Math.PI / 180);
                    p.J = (int)f.Num("seed", 1);
                    break;
                case "hummocks":
                    p.R = f.Num("radius", 1); p.E = Math.Max(f.Num("edge", p.R * 0.3), 0.01);
                    p.C = f.Num("width", 55); p.A = f.Num("height", 16); p.D = Math.Clamp(f.Num("share", 0.6), 0, 1);
                    p.G = Math.Max(f.Num("spacing", 150), p.C * 1.75); p.K = Math.Max(f.Num("stretch", 1), 1);
                    p.Sin = Math.Sin(f.Num("bearing", 0) * Math.PI / 180); p.Cos = Math.Cos(f.Num("bearing", 0) * Math.PI / 180);
                    p.J = (int)f.Num("seed", 1);
                    break;
                case "outcrops":
                    p.R = f.Num("radius", 1); p.E = Math.Max(f.Num("edge", p.R * 0.3), 0.01);
                    p.C = f.Num("width", 6); p.A = f.Num("height", 3); p.D = Math.Clamp(f.Num("share", 0.5), 0, 1);
                    p.K = Math.Clamp(f.Num("stretch", 1.8), 1, 4); p.H = Math.Clamp(f.Num("wall", 0.45), 0.05, 1); // (a face narrower than about two ground cells saws into teeth on the 1.5 m grid)
                    p.M = Math.Clamp(f.Num("dip", 0.6), 0, 1); p.S = Math.Max(f.Num("layer", 0), 0); // (ledges off unless asked: steps under a cell high saw too)
                    p.L = Math.Clamp(f.Num("patch", 0.85), 0, 1); p.B = Math.Max(f.Num("patchScale", 400), 10);
                    p.G = Math.Max(f.Num("spacing", 40), p.C * 1.4 * p.K * OutcropSpan); // (a rock reaches at most one cell from its own)
                    p.J = (int)f.Num("seed", 1);
                    break;
                case "gullies":
                    p.R = f.Num("radius", 1); p.E = Math.Max(f.Num("edge", p.R * 0.3), 0.01); p.B = Math.Max(f.Num("inner", p.R * 0.15), 0);
                    p.A = f.Num("depth", 12); p.C = f.Num("spacing", 90); p.K = Math.Max(f.Num("stretch", 4), 1);
                    p.G = Math.Max(p.B + (p.R - p.B) * 0.5, p.C); p.I = (int)f.Num("octaves", 3); p.J = (int)f.Num("seed", 1);
                    break;
                case "terrace":
                    p.A = f.Num("step", 1); p.B = 1 - Math.Clamp(f.Num("sharp", 0.8), 0, 0.98);
                    p.R = p.Local ? f.Num("radius", 1) : 0; p.E = Math.Max(f.Num("edge", p.R * 0.5), 0.01);
                    break;
                case "ridge":
                    p.A = f.Num("height", 1); p.B = f.Num("length", 1) * 0.5; p.C = f.Num("width", 1) * 0.5;
                    p.D = Math.Clamp(f.Num("peaks", 0.5), 0, 0.95); p.H = Math.Clamp(f.Num("rough", 0.15), 0, 0.5);
                    p.E = Math.Abs(f.Num("wander", 0)); p.G = Math.Max(p.C * 3, 1);
                    p.Sin = Math.Sin(f.Num("bearing", 0) * Math.PI / 180); p.Cos = Math.Cos(f.Num("bearing", 0) * Math.PI / 180);
                    p.J = (int)f.Num("seed", 1);
                    break;
                case "crevasses":
                    p.R = f.Num("radius", 1); p.E = Math.Max(f.Num("edge", p.R * 0.3), 0.01);
                    p.A = f.Num("depth", 25); p.B = f.Num("length", 90) * 0.5; p.C = f.Num("width", 8) * 0.5;
                    p.G = Math.Max(f.Num("spacing", 70), p.C * 6); p.D = Math.Clamp(f.Num("share", 0.5), 0, 1);
                    p.H = f.Num("spread", 20) * Math.PI / 180; p.K = f.Num("lip", 0.8);
                    p.Sin = Math.Sin(f.Num("bearing", 0) * Math.PI / 180); p.Cos = Math.Cos(f.Num("bearing", 0) * Math.PI / 180);
                    p.J = (int)f.Num("seed", 1);
                    break;
                case "drifts":
                    p.R = f.Num("radius", 1); p.E = Math.Max(f.Num("edge", p.R * 0.3), 0.01);
                    p.A = f.Num("amplitude", 0.5); p.B = f.Num("scale", 6); p.D = Math.Max(f.Num("stretch", 5), 1);
                    p.I = (int)f.Num("octaves", 2); p.J = (int)f.Num("seed", 1);
                    p.Sin = Math.Sin(f.Num("bearing", 0) * Math.PI / 180); p.Cos = Math.Cos(f.Num("bearing", 0) * Math.PI / 180);
                    break;
                case "karst":
                    p.R = f.Num("radius", 1); p.E = Math.Max(f.Num("edge", p.R * 0.3), 0.01);
                    p.C = f.Num("width", 28); p.A = f.Num("height", 95); p.D = Math.Clamp(f.Num("share", 0.45), 0, 1);
                    p.G = Math.Max(f.Num("spacing", 90), p.C * KarstSpan); p.H = Math.Clamp(f.Num("flat", 0.4), 0.05, 0.9);
                    p.J = (int)f.Num("seed", 1);
                    break;
                case "field":
                    p.B = f.Num("length", 1) * 0.5; p.C = f.Num("width", 1) * 0.5; p.M = Math.Clamp(f.Num("square", 4), 2, 12);
                    p.H = Math.Clamp(f.Num("wander", 0.15), 0, 0.4); p.E = Math.Max(f.Num("edge", 25), 1);
                    p.A = Math.Max(f.Num("step", 0), 0); p.T = 1 - Math.Clamp(f.Num("sharp", 0.8), 0, 0.98);
                    p.D = Math.Clamp(f.Num("flat", 0), 0, 1); p.K = Math.Max(f.Num("cut", 6), 0);
                    p.S = Math.Clamp(Math.Round(f.Num("crop", 0)), 0, MaxCrop); p.L = Math.Clamp(f.Num("overgrown", 0), 0, 1);
                    p.Sin = Math.Sin(f.Num("bearing", 0) * Math.PI / 180); p.Cos = Math.Cos(f.Num("bearing", 0) * Math.PI / 180);
                    p.J = (int)f.Num("seed", 1);
                    break;
                case "sea":
                    p.R = f.Num("radius", 1); p.E = Math.Max(f.Num("edge", p.R * 0.4), 1); p.A = Math.Max(f.Num("depth", 1), 0);
                    p.H = Math.Clamp(f.Num("coast", 0.35), 0, 0.6); p.B = Math.Max(p.R * 0.35, 20); p.K = Math.Max(f.Num("rough", 2), 0);
                    p.Flag = f.Get("water") is true; p.J = (int)f.Num("seed", 1);
                    break;
            }
            if (p.Local)
            {
                double lat = f.Num("lat", 0) * Math.PI / 180, lon = f.Num("lon", 0) * Math.PI / 180;
                p.Dx = Math.Cos(lat) * Math.Sin(lon);
                p.Dy = Math.Sin(lat);
                p.Dz = Math.Cos(lat) * Math.Cos(lon);
                // East: up x north-pole axis (along increasing longitude); north = east x up... any fixed tangent frame works
                // (the feature's local x, z), as long as it's smooth over the feature: at a pole, pick -Z for north.
                double ex = p.Dz, ey = 0, ez = -p.Dx;
                var el = Math.Sqrt(ex * ex + ez * ez);
                if (el < 1e-9)
                {
                    ex = 1;
                    ez = 0;
                    el = 1;
                }
                p.Ex = ex / el; p.Ey = ey / el; p.Ez = ez / el;
                // north = up x east
                p.Nx = p.Dy * p.Ez - p.Dz * p.Ey;
                p.Ny = p.Dz * p.Ex - p.Dx * p.Ez;
                p.Nz = p.Dx * p.Ey - p.Dy * p.Ex;
                var reach = ReachOf(f);
                p.CosReach = Math.Cos(Math.Min(reach / Radius, Math.PI));
                if (f.Type == "mountain")
                    p.Mountain = new TerrainGen.Mountain(new TerrainFeature { Type = "mountain" }
                        .With("x", 0.0).With("z", 0.0).With("radius", f.Num("radius", 1)).With("height", f.Num("height", 0))
                        .With("seed", f.Num("seed", 1)).With("ridges", f.Num("ridges", 0.6)).With("erosion", f.Num("erosion", 0.6)).With("warp", f.Num("warp", 0.35)));
            }
            list[k] = p;
        }
        for (var k = 0; k < list.Length; k++) // (in order: each reads the ground the features before it made)
            switch (list[k].F.Type)
            {
                case "sea":
                    list[k].G = SeaLevel(list, k); // (always from the rim: a given level could leave the ground outside the bounds Swing promises)
                    break;
                case "escarpment":
                    list[k].G = EscarpmentTop(list, k);
                    break;
                case "field":
                    list[k].G = FieldLevel(list, k);
                    break;
                case "rift" when list[k].F.Has("fall"):
                    list[k].Floor = RiftFloor(list, k);
                    break;
                case "river":
                    BuildRiver(list, k);
                    break;
            }
        return list;
    }

    /// <summary>The ground's height (metres above <see cref="Radius"/>) in unit direction (x, y, z): the features in order, rounded to <see cref="Quantum"/>.</summary>
    public double HeightAt(double x, double y, double z) => Math.Round(HeightOver(PlacedFeatures, int.MaxValue, x, y, z) / Quantum) * Quantum;

    /// <summary>The height the first <paramref name="count"/> features make (not rounded): a sea's level is worked out from it.</summary>
    private double HeightOver(Placed[] list, int count, double x, double y, double z)
    {
        var h = Base;
        count = Math.Min(count, list.Length);
        for (var n = 0; n < count; n++)
        {
            var p = list[n];
            var f = p.F;
            if (!p.Local)
            {
                if (f.Type == "noise")
                    h += Noise(p, x, y, z);
                else if (f.Type == "terrace")
                    h = Terrace(p, h);
                continue;
            }
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            // Local ground coordinates round the feature's centre (azimuthal equidistant: true distance along the
            // ground from the centre, true bearing), metres.
            double tx = x - c * p.Dx, ty = y - c * p.Dy, tz = z - c * p.Dz;
            var s = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            var ang = Math.Atan2(s, c);
            var d = ang * Radius;
            double lx = 0, lz = 0;
            if (s > 1e-12)
            {
                var k = ang * Radius / s;
                lx = (tx * p.Ex + ty * p.Ey + tz * p.Ez) * k;
                lz = -(tx * p.Nx + ty * p.Ny + tz * p.Nz) * k;
            }
            switch (f.Type)
            {
                case "noise": // (a patch of noise: dunes in one basin, rough ground on one side)
                    if (d < p.R + p.E)
                        h += Noise(p, x, y, z) * (d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E));
                    break;
                case "terrace":
                    if (d < p.R + p.E)
                        h += (Terrace(p, h) - h) * (d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E));
                    break;
                case "ridge":
                    h += Ridge(p, lx, lz, x, y, z);
                    break;
                case "crevasses":
                    if (d < p.R + p.E)
                        h += Crevasses(p, lx, lz) * (d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E));
                    break;
                case "drifts":
                    if (d < p.R + p.E)
                        h += Drifts(p, lx, lz) * (d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E));
                    break;
                case "karst":
                    if (d < p.R + p.E)
                        h += Karst(p, lx, lz) * (d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E));
                    break;
                case "sea":
                    h = Sea(p, h, x, y, z, d);
                    break;
                case "rift":
                    h = Rift(p, h, lx, lz);
                    break;
                case "escarpment":
                    h = Escarpment(p, h, x, y, z, lx, lz, d);
                    break;
                case "river":
                    h = River(p, h, x, y, z);
                    break;
                case "hummocks":
                    if (d < p.R + p.E)
                        h += Hummocks(p, lx, lz) * (d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E));
                    break;
                case "field":
                    h = Field(p, h, lx, lz);
                    break;
                case "outcrops":
                    if (d < p.R + p.E)
                        h += Outcrops(p, lx, lz, out _) * (d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E));
                    break;
                case "gullies":
                    if (d < p.R + p.E && d > p.B)
                        h -= Gullies(p, lx, lz, d) * (d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E));
                    break;
                default:
                    h = Apply(p, h, lx, lz, d);
                    break;
            }
        }
        return h;
    }

    /// <summary>
    /// A ridge along a bearing: a crest <c>height</c> high falling away to the ground either side over half its width,
    /// steeper near the top, ends that taper over its width, a crest that dips into passes (<c>peaks</c>: 0 an even crest,
    /// 0.9 deep saddles between peaks) and broken rock on its flanks (<c>rough</c>: a share of the height).
    /// </summary>
    private double Ridge(Placed p, double lx, double lz, double x, double y, double z)
    {
        double north = -lz, along = lx * p.Sin + north * p.Cos, across = lx * p.Cos - north * p.Sin;
        var end = (p.B - Math.Abs(along)) / (p.C * 2);
        if (end <= 0)
            return 0;
        if (p.E > 0)
            across += p.E * Noise3(along / (p.G * 4), 0.5, 0.5, p.J);
        var t = Math.Abs(across) / p.C;
        if (t >= 1)
            return 0;
        // Its shoulders: concave towards the foot (scree), steep up to a narrow crest.
        var u = 1 - t;
        var side = u * u * (3 - 2 * u);
        side *= 0.35 + 0.65 * u;
        var crest = 1 - p.D * (0.5 + 0.5 * Noise3(along / p.G, 1.5, 0.5, p.J + 7));
        var rough = p.H > 0 ? p.H * (1 - 2 * Math.Abs(Fbm3(x * Radius, y * Radius, z * Radius, Math.Max(p.C * 0.35, 4), 2, 0.5, 2, p.J + 11))) : 0;
        return p.A * side * (crest + rough) * (end >= 1 ? 1 : TerrainGen.Smoothstep(end));
    }

    /// <summary>
    /// A field of crevasses: the ground cut into a lattice of cells along the bearing (<c>spacing</c> across, the crack's
    /// length along), each holding a crack or not (<c>share</c>), its middle, length, width and line jittered by its own hash,
    /// turned up to <c>spread</c> degrees. A crack is a slot with near-upright walls, <c>depth</c> deep in its middle and
    /// pinching out at its ends, with a low lip of thrown-up snow along each side. Only the nine cells round a point are
    /// asked, so a field costs the same however big it is.
    /// </summary>
    private static double Crevasses(Placed p, double lx, double lz)
    {
        double north = -lz, along = lx * p.Sin + north * p.Cos, across = lx * p.Cos - north * p.Sin;
        double cellA = Math.Max(p.B * 2.4, p.G), cellC = p.G;
        var ia = (int)Math.Floor(along / cellA);
        var ic = (int)Math.Floor(across / cellC);
        double cut = 0, lip = 0;
        for (var da = -1; da <= 1; da++)
            for (var dc = -1; dc <= 1; dc++)
            {
                int a = ia + da, cc = ic + dc;
                if ((Hash3(a, cc, 0, p.J) + 1) * 0.5 >= p.D)
                    continue;
                // Its middle somewhere in the cell's middle half, its own length, width and turn.
                var ma = (a + 0.5 + 0.25 * Hash3(a, cc, 1, p.J)) * cellA;
                var mc = (cc + 0.5 + 0.25 * Hash3(a, cc, 2, p.J)) * cellC;
                var half = p.B * (0.8 + 0.2 * Hash3(a, cc, 3, p.J));
                var hw = p.C * (0.8 + 0.2 * Hash3(a, cc, 4, p.J));
                var turn = p.H * Hash3(a, cc, 5, p.J);
                double sa = Math.Sin(turn), ca = Math.Cos(turn);
                double ra = along - ma, rc = across - mc;
                var al = ra * ca + rc * sa;
                var ac = -ra * sa + rc * ca;
                var e = 1 - Math.Abs(al) / half;
                if (e <= 0)
                    continue;
                // (a gentle bow along its length, so a crack isn't ruler-straight)
                ac += hw * 1.5 * Hash3(a, cc, 6, p.J) * (1 - e) * (1 - e);
                var w = hw * Math.Sqrt(Math.Min(e * 3, 1)); // (pinching to a point over its last third)
                var t = Math.Abs(ac) / w;
                if (t < 1)
                {
                    var wall = 1 - t * t * t * t; // (near-upright walls, a V at the bottom)
                    cut = Math.Max(cut, p.A * wall * Math.Min(e * 2.5, 1) * (0.7 + 0.3 * Hash3(a, cc, 7, p.J)));
                }
                else if (t < 2.5)
                    lip = Math.Max(lip, p.K * (1 - TerrainGen.Smoothstep((t - 1) / 1.5)) * Math.Min(e * 2.5, 1));
            }
        return cut > 0 ? -cut : lip;
    }

    /// <summary>How far a karst tower's foot reaches, in its own radius: its scree skirt ends there (KarstHeight).</summary>
    private const double KarstSpan = 1.3 * 1.15 * 1.7;

    /// <summary>
    /// A field of karst towers (Neon's Tangle review, Sean 2026-11-30: tower karst as ground, so plants grow on the tops and
    /// the walls are solid like any ground): the land cut into a lattice of <c>spacing</c> m cells, each holding a tower or
    /// not (<c>share</c>), its middle jittered, its radius (<c>width</c> x 0.7 to 1.3) and height (<c>height</c> x 0.6 to
    /// 1.25) its own. A tower has a gently domed top out to <c>flat</c> of its radius, near-upright walls fluted round its
    /// girth and a concave scree skirt at its foot. Only the nine cells round a point are asked, so a field costs the same
    /// however big it is; where towers' skirts meet the higher wins.
    /// </summary>
    private static double Karst(Placed p, double lx, double lz)
    {
        var cell = p.G;
        var ix = (int)Math.Floor(lx / cell);
        var iz = (int)Math.Floor(lz / cell);
        double best = 0;
        for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                int a = ix + dx, b = iz + dz;
                if ((Hash3(a, b, 10, p.J) + 1) * 0.5 >= p.D)
                    continue;
                var rw = p.C * (1 + 0.3 * Hash3(a, b, 13, p.J));
                var span = rw * KarstSpan / 1.3; // (its skirt's reach with the widest fluting)
                // Its middle anywhere in its cell: the cell is at least the widest skirt's reach, so the nine cells round
                // a point hold every tower that reaches it. Neighbours may crowd and merge (the higher wins).
                var mx = (a + 0.5 + 0.5 * Hash3(a, b, 11, p.J)) * cell;
                var mz = (b + 0.5 + 0.5 * Hash3(a, b, 12, p.J)) * cell;
                double rx = lx - mx, rz = lz - mz;
                var r2 = rx * rx + rz * rz;
                if (r2 >= span * span)
                    continue;
                var rh = p.A * (0.925 + 0.325 * Hash3(a, b, 14, p.J));
                best = Math.Max(best, KarstHeight(p, Math.Sqrt(r2), Math.Atan2(rz, rx), rw, rh, Hash3(a, b, 15, p.J)));
            }
        return best;
    }

    /// <summary>One tower's height at <paramref name="r"/> m from its middle, at angle <paramref name="ang"/>.</summary>
    private static double KarstHeight(Placed p, double r, double ang, double rw, double rh, double phase)
    {
        // Fluting: the wall's line wanders in and out round the girth, so the tower is ribbed, not a cylinder.
        var flute = 1 + 0.1 * Math.Sin(5 * ang + phase * 6) + 0.05 * Math.Sin(9 * ang + phase * 11);
        var t = r / (rw * flute);
        var skirt = rh * 0.14;
        if (t <= p.H)
        {
            var u = t / p.H;
            return rh * (1 - 0.04 * u * u); // (the top: gently domed)
        }
        if (t < 1)
        {
            var u = (t - p.H) / (1 - p.H);
            return skirt + (rh * 0.96 - skirt) * (1 - u * u * u); // (the wall: steepening to near-upright at its foot)
        }
        if (t < 1.7)
        {
            var u = 1 - (t - 1) / 0.7;
            return skirt * u * u; // (the scree skirt: concave, dying into the ground)
        }
        return 0;
    }

    /// <summary>
    /// Wind drifts (sastrugi): ridged noise stretched along the wind's bearing, sharp crests a few metres apart across it.
    /// </summary>
    private static double Drifts(Placed p, double lx, double lz)
    {
        double north = -lz, along = lx * p.Sin + north * p.Cos, across = lx * p.Cos - north * p.Sin;
        var n = Fbm3(along / p.D, across, 0.5, p.B, p.I, 0.5, 2, p.J);
        return p.A * (0.5 - Math.Abs(n)); // (sharp crests about half the amplitude up, rounded troughs as far down)
    }

    /// <summary>The most side canyons a rift takes.</summary>
    private const int MaxRiftSides = 12;

    /// <summary>Numbers kept per side canyon: where it leaves the main line (along), the sine and cosine of its turn off
    /// it, its half length, half width and depth.</summary>
    private const int SideStride = 6;

    /// <summary>
    /// A rift (a trench along a bearing, 0 north, 90 east): a flat floor, sides rising to the ground either side, ends that
    /// taper out over its width, and a line that wanders. A negative depth is a wall or a dyke. With <c>fall</c> its floor
    /// is a level (<see cref="RiftFloor"/>: flat across, falling one way along its length and never climbing, so a river can
    /// follow it later); with <c>steps</c> its walls are benches that high (a riser over <c>1 - sharp</c> of each); with
    /// <c>sides</c> short side canyons leave it, hanging at its floor (Tangle terrain, Sean 2026-12-01).
    /// </summary>
    /// <summary>The narrowest a rift's bench riser is across, metres: a few of the ground mesh's cells at the distance a
    /// gorge wall is seen from, so its edge stays a line, not a sawtooth.</summary>
    private const double RiftRiserWidth = 10;

    private static double Rift(Placed p, double h, double lx, double lz)
    {
        double north = -lz, along = lx * p.Sin + north * p.Cos, across = lx * p.Cos - north * p.Sin;
        if (p.E > 0)
            across += p.E * Noise3(along / p.G, 0.5, 0.5, p.J);
        var level = p.Floor != null;
        var floor = level ? FloorAt(p, along) : h - p.A;
        var result = h;
        var end = (p.B - Math.Abs(along)) / (p.C * 2);
        var t = Math.Abs(across) / p.C;
        if (end > 0 && t < 1)
        {
            var side = t <= p.D ? 1 : 1 - TerrainGen.Smoothstep((t - p.D) / (1 - p.D));
            var endS = end >= 1 ? 1 : TerrainGen.Smoothstep(end);
            var cut = (h - floor) * side * endS;
            if (level)
                cut = Math.Max(cut, 0); // (ground already under the level stays: the floor never fills)
            result = h - cut;
            if (p.S > 0 && cut > 0)
            {
                // Benches: the wall's height over the floor stepped into treads, the steps fading out at the rim so the
                // last one meets the ground round it. A riser is at least RiftRiserWidth across: on a steep wall a share
                // of the step made risers 3-4 m wide, under the ground mesh's cells past the nearest ring, so each bench
                // edge zigzagged from cell to cell into a sawtooth down the whole wall (Sean, 2026-12-01). The wall's own
                // slope there (the cut's fall across, from the side's smoothstep) says how wide a share is.
                var us = t <= p.D ? 0 : (t - p.D) / (1 - p.D);
                var fall = (h - floor) * endS * 6 * us * (1 - us) / ((1 - p.D) * p.C);
                var riser = Math.Min(Math.Max(p.T, RiftRiserWidth * fall / p.S), Math.Max(p.T, 0.9));
                var q = (result - floor) / p.S;
                var fl = Math.Floor(q);
                var u = (q - fl - (1 - riser)) / riser;
                var stepped = floor + (fl + (u <= 0 ? 0 : TerrainGen.Smoothstep(u))) * p.S;
                var smooth = Math.Max(TerrainGen.Smoothstep(Math.Clamp((t - 0.82) / 0.18, 0, 1)), 1 - endS); // (and over its tapering ends)
                result = stepped + (result - stepped) * smooth;
            }
        }
        if (p.Side is { } sides)
            for (var i = 0; i < sides.Length; i += SideStride)
            {
                double ra = along - sides[i], sn = sides[i + 1], cs = sides[i + 2], half = sides[i + 3], hw = sides[i + 4];
                var sa = ra * cs + across * sn;
                if (sa < -hw || sa > half * 2)
                    continue;
                var sc = -ra * sn + across * cs + hw * 0.8 * Noise3(sa / (hw * 7), 2.5, 0.5, p.J + i);
                var ts = Math.Abs(sc) / hw;
                if (ts >= 1)
                    continue;
                var es = Math.Min(Math.Min((half * 2 - sa) / (hw * 2), (sa + hw) / hw), 1);
                var shape = ts <= 0.25 ? 1 : 1 - TerrainGen.Smoothstep((ts - 0.25) / 0.75);
                var ys = h - sides[i + 5] * shape * TerrainGen.Smoothstep(es);
                if (level)
                    ys = Math.Max(ys, floor); // (it hangs at the main floor, never under it)
                result = Math.Min(result, ys);
            }
        return result;
    }

    /// <summary>A rift's side canyons, worked out once from its numbers (null: none).</summary>
    private static double[]? RiftSides(TerrainFeature f, Placed p)
    {
        var n = (int)f.Num("sides", 0);
        if (n <= 0 || p.A <= 0)
            return null;
        var half = f.Num("sideLength", f.Num("length", 1) * 0.12) * 0.5;
        var list = new double[n * SideStride];
        for (var i = 0; i < n; i++)
        {
            var at = (-0.8 + 1.6 * (i + 0.5 + 0.35 * Hash3(i, 1, 20, p.J)) / n) * p.B;
            var sign = Hash3(i, 2, 20, p.J) >= 0 ? 1 : -1;
            var turn = sign * (45 + 15 * (1 + Hash3(i, 3, 20, p.J))) * Math.PI / 180;
            var k = i * SideStride;
            list[k] = at;
            list[k + 1] = Math.Sin(turn);
            list[k + 2] = Math.Cos(turn);
            list[k + 3] = half * (0.75 + 0.25 * Hash3(i, 4, 20, p.J));
            list[k + 4] = p.C * 0.45;
            list[k + 5] = p.A * 0.55;
        }
        return list;
    }

    /// <summary>How far past the main line a rift's side canyons reach (metres).</summary>
    private static double SideReach(TerrainFeature f) =>
        f.Num("sides", 0) > 0 ? f.Num("sideLength", f.Num("length", 1) * 0.12) + f.Num("width", 1) * 0.45 : 0;

    /// <summary>Samples along a level rift floor.</summary>
    private const int FloorSamples = 129;

    /// <summary>
    /// A level rift floor: the ground the features before it make along its centre line, less its depth, kept as the
    /// running lowest from one end, falling at least <c>fall</c> m a km. So the floor is flat across and only ever falls
    /// along its length. It runs the way the ground does: of the two ends, it starts from the one that digs the less.
    /// </summary>
    private double[] RiftFloor(Placed[] list, int k)
    {
        var p = list[k];
        var ground = new double[FloorSamples];
        var step = p.B * 2 / (FloorSamples - 1);
        for (var i = 0; i < FloorSamples; i++)
        {
            var along = -p.B + i * step;
            var across = p.E > 0 ? -p.E * Noise3(along / p.G, 0.5, 0.5, p.J) : 0; // (on the wandering centre line)
            double lx = along * p.Sin + across * p.Cos, north = along * p.Cos - across * p.Sin;
            ground[i] = HeightOver(list, k, LocalDir(p, lx, north)) - p.A;
        }
        var fwd = Run(ground, 0, 1, p.M * step, out var digFwd);
        var back = Run(ground, FloorSamples - 1, -1, p.M * step, out var digBack);
        return digBack < digFwd ? back : fwd;

        static double[] Run(double[] ground, int from, int dir, double drop, out double dug)
        {
            var floor = new double[ground.Length];
            var low = ground[from];
            dug = 0;
            for (int n = 0, i = from; n < ground.Length; n++, i += dir)
            {
                low = n == 0 ? ground[i] : Math.Min(low - drop, ground[i]);
                floor[i] = low;
                dug += ground[i] - low;
            }
            return floor;
        }
    }

    private static double FloorAt(Placed p, double along)
    {
        var f = p.Floor!;
        var u = Math.Clamp((along + p.B) / (p.B * 2), 0, 1) * (f.Length - 1);
        var i = Math.Min((int)u, f.Length - 2);
        return f[i] + (f[i + 1] - f[i]) * (u - i);
    }

    /// <summary>A placed feature's local point (metres east, metres north of its centre) as a unit direction.</summary>
    private (double X, double Y, double Z) LocalDir(Placed p, double east, double north)
    {
        var d = Math.Sqrt(east * east + north * north);
        if (d < 1e-9)
            return (p.Dx, p.Dy, p.Dz);
        SeaPoint(p, east / d, north / d, d, out var x, out var y, out var z);
        return (x, y, z);
    }

    private double HeightOver(Placed[] list, int count, (double X, double Y, double Z) dir) => HeightOver(list, count, dir.X, dir.Y, dir.Z);

    /// <summary>How far an escarpment's ground reaches from its centre (blob) or its wall's line (open), metres.</summary>
    private static double EscarpmentDepth(TerrainFeature f)
    {
        var h = Math.Abs(f.Num("height", 100));
        double r = f.Num("radius", 1), d = Math.Clamp(f.Num("wander", 0.25), 0, 0.45);
        var edge = Math.Max(f.Num("edge", h * 1.2), 1) + Math.Max(f.Num("wall", Math.Max(h * 0.18, 6)), 1) * 0.4;
        return f.Get("open") is true ? Math.Max(r * 2, edge) + d * r : r * (1 + 2 * d) + edge;
    }

    /// <summary>
    /// An escarpment's signed distance to its wall's foot (negative inside, on the high ground), its outline wandering and
    /// its wall's line jittered so the cliff is buttressed and fluted, not ruled. <paramref name="weight"/>: an open one's
    /// ends and the back of its high ground fading out (0: nothing here).
    /// </summary>
    private double EscarpmentSd(Placed p, double x, double y, double z, double lx, double lz, out double weight, out double back)
    {
        weight = 1;
        back = 0;
        double sd;
        double north = -lz;
        if (p.Flag)
        {
            double along = lx * p.Sin + north * p.Cos, across = lx * p.Cos - north * p.Sin;
            var e = (p.B + p.R - Math.Abs(along)) / p.R;
            if (e <= 0)
            {
                weight = 0;
                return 0;
            }
            weight = e >= 1 ? 1 : TerrainGen.Smoothstep(e);
            sd = across + p.D * p.R * Noise3(along / (p.R * 1.5), 0.5, 0.5, p.J);
            back = Math.Clamp(-sd / p.R, 0, 1);
            if (sd < -p.R)
                weight *= 1 - TerrainGen.Smoothstep(Math.Min((-sd - p.R) / p.R, 1)); // (the high ground falls back to the country behind)
        }
        else
        {
            sd = Math.Sqrt(lx * lx + lz * lz) - EscarpmentRim(p, Math.Atan2(lz, lx));
            back = (lx * p.Sin + north * p.Cos) / p.R; // (the tilt's share: -1 to 1 across the top)
        }
        var j = p.C * 2;
        return sd + 0.4 * p.C * Noise3(x * Radius / j, y * Radius / j, z * Radius / j, p.J + 5);
    }

    /// <summary>A round escarpment's outline: its radius along angle <paramref name="a"/> (wandering by <c>wander</c>).</summary>
    private static double EscarpmentRim(Placed p, double a) =>
        p.R * Math.Max(1 + 2 * p.D * Fbm3(Math.Cos(a) * 1.6, Math.Sin(a) * 1.6, 0.37, 1, 3, 0.5, 2, p.J), 0.1);

    /// <summary>
    /// An escarpment (Tangle terrain, Sean 2026-12-01): a table mountain (tepui) or, <c>open</c>, a long fault scarp.
    /// High ground with a near-flat top (its level the ground at its foot plus <c>height</c>, tilted by <c>tilt</c> and
    /// roughened by <c>rough</c> m), a sheer wall <c>wall</c> m across, and a concave talus apron <c>edge</c> wide holding
    /// <c>talus</c> of the wall's height. Its outline wanders by <c>wander</c> of its radius. Round: the outline is a blob
    /// round its centre. Open: the wall runs <c>length</c> along <c>bearing</c> with the high ground on its left, <c>radius</c>
    /// deep before it falls back, and its ends fade out over the radius. The wall's height is the top over the ground at its
    /// foot, so it is tallest over valleys.
    /// </summary>
    private double Escarpment(Placed p, double h, double x, double y, double z, double lx, double lz, double d)
    {
        var sd = EscarpmentSd(p, x, y, z, lx, lz, out var w, out var back);
        if (w <= 0 || sd >= p.E)
            return h;
        var top = p.G - p.H * back; // (open: falling back from the rim; round: tilted across)
        if (p.K > 0) // (everywhere, so the wall's foot and the apron meet)
            top += p.K * 2 * Fbm3(x * Radius, y * Radius, z * Radius, Math.Max(p.R * 0.35, 30), 2, 0.5, 2, p.J + 3);
        var drop = Math.Max(top - h, 0);
        double v;
        if (sd >= 0)
        {
            var u = 1 - sd / p.E;
            v = h + p.L * drop * u * u; // (the talus apron: concave, dying into the ground)
        }
        else if (sd > -p.C)
        {
            var foot = h + p.L * drop;
            v = Math.Max(foot + (top - foot) * Math.Sin(-sd / p.C * (Math.PI / 2)), h); // (the wall: sheer, its rim rounded)
        }
        else
            v = Math.Max(h, top);
        return h + (v - h) * w;
    }

    /// <summary>An escarpment's top level: the ground the features before it make just outside its wall's foot (the median
    /// round the outline, or along an open one's wall), plus its height. Worked out once, when the features are placed.</summary>
    private double EscarpmentTop(Placed[] list, int k)
    {
        var p = list[k];
        var hs = new List<double>(96);
        if (p.Flag)
            for (var i = 0; i < 48; i++)
            {
                var along = -p.B + 2 * p.B * (i + 0.5) / 48;
                var across = p.E * 0.5 - p.D * p.R * Noise3(along / (p.R * 1.5), 0.5, 0.5, p.J);
                hs.Add(HeightOver(list, k, LocalDir(p, along * p.Sin + across * p.Cos, along * p.Cos - across * p.Sin)));
            }
        else
            for (var i = 0; i < 96; i++)
            {
                var a = i * 2 * Math.PI / 96;
                var r = EscarpmentRim(p, a) + p.E * 0.5;
                hs.Add(HeightOver(list, k, LocalDir(p, r * Math.Cos(a), -r * Math.Sin(a)))); // (lx east, lz south)
            }
        hs.Sort();
        return Math.Round((hs[hs.Count / 2] + p.A) / Quantum) * Quantum;
    }

    /// <summary>
    /// Hummocks (Tangle terrain, Sean 2026-12-01): soft knolls in a lattice of <c>spacing</c> m cells, a <c>share</c> of
    /// cells holding one, its radius <c>width</c> x 0.7 to 1.3 and height <c>height</c> x 0.5 to 1.2, a rounded bell. A
    /// <c>stretch</c> over 1 draws them out along <c>bearing</c> into drumlins, blunt at the end the bearing comes from.
    /// Only the nine cells round a point are asked.
    /// </summary>
    private static double Hummocks(Placed p, double lx, double lz)
    {
        double north = -lz, along = lx * p.Sin + north * p.Cos, across = lx * p.Cos - north * p.Sin;
        double cellA = p.G * p.K, cellC = p.G;
        var ia = (int)Math.Floor(along / cellA);
        var ic = (int)Math.Floor(across / cellC);
        double best = 0;
        for (var da = -1; da <= 1; da++)
            for (var dc = -1; dc <= 1; dc++)
            {
                int a = ia + da, c = ic + dc;
                if ((Hash3(a, c, 30, p.J) + 1) * 0.5 >= p.D)
                    continue;
                var rw = p.C * (1 + 0.3 * Hash3(a, c, 31, p.J));
                var ra = (along - (a + 0.5 + 0.5 * Hash3(a, c, 32, p.J)) * cellA) / p.K;
                var rc = across - (c + 0.5 + 0.5 * Hash3(a, c, 33, p.J)) * cellC;
                if (ra > 0 && p.K > 1)
                    ra *= 0.75; // (the tail: longer, the way the ice went)
                var r2 = (ra * ra + rc * rc) / (rw * rw);
                if (r2 >= 1)
                    continue;
                var u = 1 - r2;
                best = Math.Max(best, p.A * (0.85 + 0.35 * Hash3(a, c, 34, p.J)) * u * u);
            }
        return best;
    }

    /// <summary>How far an outcrop's scree reaches, in its own radius (with the ragged outline's widest jag).</summary>
    private const double OutcropSpan = 1.35 * 1.19;

    /// <summary>
    /// Rock outcrops (Sean, 2026-12-01: "smaller detailed rock outcroppings"): broken rocks a few metres high in a lattice of
    /// <c>spacing</c> m cells. A <c>share</c> of cells hold one, thinned in a slow <c>patch</c> field (<c>patchScale</c> m
    /// across) so they gather in rocky ground and leave bare stretches between. Each is a ragged slab <c>width</c> x 0.6 to
    /// 1.4 in radius, drawn out up to <c>stretch</c> times along its own bearing and <c>height</c> x 0.5 to 1.35 high,
    /// tilted (<c>dip</c>): a sheer face (<c>wall</c>: the share of its radius the face takes) on one side, a longer back
    /// slope on the other, its top broken into ledges <c>layer</c> m apart, with a low scree skirt. Only the nine cells
    /// round a point are asked. <paramref name="core"/>: how far into a rock or its skirt the point lies (0 to 1, for scree).
    /// </summary>
    private static double Outcrops(Placed p, double lx, double lz, out double core)
    {
        var cell = p.G;
        var ix = (int)Math.Floor(lx / cell);
        var iz = (int)Math.Floor(lz / cell);
        double best = 0;
        core = 0;
        var share = p.D;
        if (p.L > 0) // (the patch field, asked once at the point: it changes far slower than a cell)
            share *= 1 - p.L + p.L * 2 * TerrainGen.Smoothstep(0.5 + 1.2 * Noise3(lx / p.B, lz / p.B, 0.37, p.J + 5));
        if (share <= 0)
            return 0;
        for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                int a = ix + dx, b = iz + dz;
                if ((Hash3(a, b, 50, p.J) + 1) * 0.5 >= share)
                    continue;
                var stretch = 1 + (p.K - 1) * (Hash3(a, b, 51, p.J) + 1) * 0.5;
                var rw = p.C * (1 + 0.4 * Hash3(a, b, 52, p.J));
                var span = rw * stretch * OutcropSpan;
                // Its middle anywhere in its cell (the cell is at least the widest rock's reach, so the nine cells round a
                // point hold every rock that reaches it): rocks crowd and leave gaps, never a grid.
                var mx = (a + 0.5 + 0.5 * Hash3(a, b, 53, p.J)) * cell;
                var mz = (b + 0.5 + 0.5 * Hash3(a, b, 54, p.J)) * cell;
                double rx = lx - mx, rz = lz - mz;
                if (rx * rx + rz * rz >= span * span)
                    continue;
                var turn = Math.PI * Hash3(a, b, 55, p.J);
                double ct = Math.Cos(turn), st = Math.Sin(turn);
                var u = (rx * ct + rz * st) / (rw * stretch); // (along its length; its sheer face looks to -u or +u)
                var v = (-rx * st + rz * ct) / rw;
                var ang = Math.Atan2(v, u);
                var ph = Hash3(a, b, 56, p.J) * 7;
                var e = Math.Sqrt(u * u + v * v) / (1 + 0.09 * Math.Sin(3 * ang + ph) + 0.06 * Math.Sin(5 * ang + ph * 1.7) + 0.035 * Math.Sin(11 * ang + ph * 2.3)); // (a ragged, broken outline)
                var rh = p.A * (0.925 + 0.425 * Hash3(a, b, 57, p.J));
                if (e >= 1.35)
                    continue;
                var face = Hash3(a, b, 58, p.J) < 0 ? -1.0 : 1.0;
                var back = Math.Max(0, -face * u); // (0 at the face side, up to 1 towards the back)
                double hh;
                if (e < 1)
                {
                    var wall = p.H * (1 + 3.5 * p.M * back); // (sheer at the face, a long slope at the back)
                    var t = Math.Min((1 - e) / Math.Min(wall, 1), 1);
                    hh = rh * (1 - (1 - t) * (1 - t)) * (1 - p.M * 0.45 * back); // (the slab's top falls towards its back)
                    if (p.S > 0 && hh > p.S) // (ledges: the top broken into beds)
                    {
                        var q = hh / p.S;
                        var fl = Math.Floor(q);
                        hh = Math.Min((fl + TerrainGen.Smoothstep((q - fl - 0.6) / 0.4)) * p.S, hh); // (never over the slab: Swing bounds it)
                    }
                    core = Math.Max(core, 1);
                }
                else
                {
                    var k = 1 - (e - 1) / 0.35;
                    hh = rh * 0.1 * k * k; // (the scree skirt)
                    core = Math.Max(core, k);
                }
                best = Math.Max(best, hh);
            }
        return best;
    }

    /// <summary>
    /// Gullies (Tangle terrain, Sean 2026-12-01): V cuts running down a mountain's flanks from its centre, about
    /// <c>spacing</c> m apart halfway out and <c>stretch</c> times longer than that; each octave adds finer, shallower ones
    /// between (the side gullies feeding them). None within <c>inner</c> of the centre (the summit), full by half as far
    /// again. Returns how deep it cuts.
    /// </summary>
    private static double Gullies(Placed p, double lx, double lz, double d)
    {
        var ang = Math.Atan2(lz, lx);
        double k = p.G / p.C, ca = Math.Cos(ang) * k, sa = Math.Sin(ang) * k, rz = d / (p.C * p.K);
        double cut = 0, amp = p.A, f = 1;
        for (var o = 0; o < p.I; o++)
        {
            var v = 1 - Math.Abs(Noise3(ca * f, sa * f, rz * f, p.J + o * 1013)) * 5;
            if (v > 0)
                cut = Math.Max(cut, amp * v * v);
            amp *= 0.55;
            f *= 2;
        }
        var inner = (d - p.B) / Math.Max(p.B * 0.5, p.C);
        return cut * (inner >= 1 ? 1 : TerrainGen.Smoothstep(inner));
    }

    /// <summary>
    /// A sea (Sean, 2026-11-24): a wide basin whose ground is drawn down towards a bed under the water's level, deepest in
    /// its middle, with a ragged coast (bays and headlands from noise on the distance) and a shore <c>edge</c> wide where
    /// the old ground slopes down into it. With <c>water</c> the basin holds water up to its level: its flat top is
    /// ground walked on like any other, coloured by <see cref="SeaTint"/> and drawn as water by the ground's shader
    /// (waves, the sky's reflection, the sun's glint and shore foam: PlanetRenderer). Without it the basin is a dried-out sea bed, its
    /// floor a little rough. The level is the ground round the basin's rim (low in it, so the water meets the ground
    /// almost everywhere).
    /// </summary>
    private double Sea(Placed p, double h, double x, double y, double z, double d)
    {
        var w = SeaWeight(p, x, y, z, d, out var dw);
        if (w <= 0)
            return h;
        var mid = Math.Clamp(dw / p.R, 0, 1);
        var bed = p.G - p.A * (0.35 + 0.65 * (1 - mid * mid));
        if (!p.Flag && p.K > 0)
            bed += p.K * Fbm3(x * Radius, y * Radius, z * Radius, 90, 3, 0.5, 2, p.J + 31); // (a dry bed's own swells and hollows)
        var dry = h + (bed - h) * w * (p.Flag ? 1 : 0.92); // (a dry bed keeps a trace of the ground that was there)
        if (!p.Flag)
            return dry;
        // The water's flat top fills whatever the basin drew under its level. Where the old ground round it was already
        // lower than the level (a gap in the rim), the ground rises to the water over the shore's outer half, a bank, so
        // nothing steps and no dry moat rings the sea.
        var top = Math.Min(p.G, h) + (p.G - Math.Min(p.G, h)) * TerrainGen.Smoothstep(Math.Min(w * 2, 1));
        return Math.Max(dry, top);
    }

    /// <summary>How much of a sea's basin is at a point (1 inside the coast's line, falling to 0 across the shore), and
    /// the point's distance warped by the coast's noise.</summary>
    private double SeaWeight(Placed p, double x, double y, double z, double d, out double dw)
    {
        var n = Fbm3(x * Radius, y * Radius, z * Radius, p.B, 4, 0.5, 2, p.J);
        dw = d / Math.Max(1 + p.H * n * 1.6, 0.3);
        return dw <= p.R ? 1 : dw >= p.R + p.E ? 0 : 1 - TerrainGen.Smoothstep((dw - p.R) / p.E);
    }

    private static double SeaReach(double r, double e, double coast) => (r + e) * Math.Max(1 + coast * 1.6, 1) + 2;

    /// <summary>
    /// A sea's level when the feature gives none: the ground the features before it make along its rim (where the basin
    /// fades out), low in that ring (its tenth lowest share), less a metre and a half, so the water's edge lies inside the
    /// shore nearly all round. Worked out once, when the features are placed.
    /// </summary>
    private double SeaLevel(Placed[] list, int k)
    {
        var p = list[k];
        const int Spokes = 96;
        var hs = new List<double>(Spokes * 2);
        for (var a = 0; a < Spokes; a++)
        {
            var b = a * 2 * Math.PI / Spokes;
            double ce = Math.Sin(b), cn = Math.Cos(b);
            foreach (var share in new[] { 0.7, 1.0 })
            {
                // The rim along this bearing: where the warped distance reaches radius + edge (a few steps of the warp).
                var d = (p.R + p.E * share);
                double sx = 0, sy = 0, sz = 0;
                for (var it = 0; it < 5; it++)
                {
                    SeaPoint(p, ce, cn, d, out sx, out sy, out sz);
                    var n = Fbm3(sx * Radius, sy * Radius, sz * Radius, p.B, 4, 0.5, 2, p.J);
                    d = (p.R + p.E * share) * Math.Max(1 + p.H * n * 1.6, 0.3);
                }
                SeaPoint(p, ce, cn, d, out sx, out sy, out sz);
                hs.Add(HeightOver(list, k, sx, sy, sz));
            }
        }
        hs.Sort();
        return Math.Round((hs[hs.Count / 10] - 1.5) / Quantum) * Quantum;
    }

    /// <summary>The unit direction d metres from a placed feature's centre along a bearing (east and north shares).</summary>
    private void SeaPoint(Placed p, double east, double north, double d, out double x, out double y, out double z)
    {
        var ang = d / Radius;
        double c = Math.Cos(ang), s = Math.Sin(ang);
        double tx = p.Ex * east + p.Nx * north, ty = p.Ey * east + p.Ny * north, tz = p.Ez * east + p.Nz * north;
        x = p.Dx * c + tx * s;
        y = p.Dy * c + ty * s;
        z = p.Dz * c + tz * s;
    }

    /// <summary>Does this world have seas (wet or dry) or rivers? Read every vertex, so worked out once.</summary>
    public bool HasSeasCached => Seas.Length > 0 || Rivers.Length > 0;

    [NotBaked]
    private Placed[]? _seas;

    private Placed[] Seas => _seas ??= PlacedFeatures.Where(p => p.F.Type == "sea").ToArray();

    /// <summary>Each sea in a line: where it is, wet or dry, its level.</summary>
    public IEnumerable<string> SeaSummary() => Seas.Select(p =>
        $"{(p.Flag ? "sea" : "dry bed")} at {p.F.Num("lat", 0):0.#}, {p.F.Num("lon", 0):0.#} ({p.R / 1000:0.#} km) level {p.G:0} m");

    [NotBaked]
    private Placed[]? _tops;

    /// <summary>The features with high flat tops: round escarpments (tepuis) and karst fields.</summary>
    private Placed[] Tops => _tops ??= PlacedFeatures.Where(p => p.Local && (p.F.Type == "karst" || (p.F.Type == "escarpment" && !p.Flag))).ToArray();

    /// <summary>
    /// Is unit direction (x, y, z) on a high flat top behind sheer walls: a tepui's top inside its wall, or a karst tower's
    /// top (Tangle wilds, Sean 2026-12-02: walkers can't climb there, so nothing rises there; they make base sites). Only
    /// the few top features are asked, each by its own cheap shape, so it costs far less than a height.
    /// </summary>
    public bool OnHighTop(double x, double y, double z)
    {
        foreach (var p in Tops)
        {
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            double tx = x - c * p.Dx, ty = y - c * p.Dy, tz = z - c * p.Dz;
            var s = Math.Sqrt(tx * tx + ty * ty + tz * tz);
            var ang = Math.Atan2(s, c);
            var d = ang * Radius;
            double lx = 0, lz = 0;
            if (s > 1e-12)
            {
                var k = ang * Radius / s;
                lx = (tx * p.Ex + ty * p.Ey + tz * p.Ez) * k;
                lz = -(tx * p.Nx + ty * p.Ny + tz * p.Nz) * k;
            }
            if (p.F.Type == "karst")
            {
                if (d <= p.R && Karst(p, lx, lz) >= 0.5 * p.A) // (a tower's top: at least 0.6 of the field's height; its walls are past the slope rule anyway)
                    return true;
            }
            else if (EscarpmentSd(p, x, y, z, lx, lz, out var wgt, out _) < -p.C && wgt > 0)
                return true;
        }
        return false;
    }

    /// <summary>Is the ground at unit direction (x, y, z), height h, a sea's water (its flat top)?</summary>
    public bool IsWater(double x, double y, double z, double h)
    {
        foreach (var p in Seas)
        {
            if (!p.Flag || Math.Abs(h - p.G) > Quantum)
                continue;
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            if (SeaWeight(p, x, y, z, Math.Acos(Math.Clamp(c, -1, 1)) * Radius, out _) > 0)
                return true;
        }
        return Rivers.Length > 0 && RiverWater(x, y, z, h, out _, out _, out _);
    }

    /// <summary>
    /// How far the ground at unit direction (x, y, z), height h, lies above the water of a (wet) sea whose reach it is in:
    /// the least over all of them, never below 0 (on the water: 0); +infinity away from every sea. Plants' shores.
    /// </summary>
    public double OverSea(double x, double y, double z, double h)
    {
        var best = double.PositiveInfinity;
        foreach (var p in Seas)
        {
            if (!p.Flag || x * p.Dx + y * p.Dy + z * p.Dz <= p.CosReach)
                continue;
            var above = h - p.G;
            if (above >= -Quantum)
                best = Math.Min(best, Math.Max(above, 0));
        }
        return Rivers.Length > 0 ? Math.Min(best, OverRiver(x, y, z, h)) : best;
    }

    /// <summary>
    /// The ground's colour over the seas (drawing only): the water blue, darker towards a sea's middle, a sandy shore a few
    /// metres above it, and a dry sea's bed pale and patchy (salt and silt). Called after the ground's own colour.
    /// </summary>
    public Vector3 SeaTint(double x, double y, double z, double h, Vector3 col) => SeaTint(x, y, z, h, col, out _);

    /// <summary>
    /// <see cref="SeaTint(double, double, double, double, Vector3)"/>, also giving the water's depth over its bed there in
    /// metres (-1: not water). The depth is the basin's own (its bed under the level, faded across the shore), so it falls
    /// to nothing at the water's edge: the water shader's colour and shore foam read it (PlanetRenderer).
    /// </summary>
    public Vector3 SeaTint(double x, double y, double z, double h, Vector3 col, out float water)
    {
        water = -1;
        var list = Seas;
        var s = Surface;
        foreach (var p in list)
        {
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            var w = SeaWeight(p, x, y, z, Math.Acos(Math.Clamp(c, -1, 1)) * Radius, out var dw);
            if (w <= 0)
                continue;
            if (p.Flag)
            {
                if (Math.Abs(h - p.G) <= Quantum)
                {
                    var mid = Math.Clamp(dw / p.R, 0, 1);
                    var bed = p.G - p.A * (0.35 + 0.65 * (1 - mid * mid));
                    var before = HeightOver(PlacedFeatures, Array.IndexOf(PlacedFeatures, p), x, y, z); // (the ground before the sea: water vertices only)
                    var depth = Math.Max(p.G - (before + (bed - before) * w), 0); // (as Sea draws the bed: nothing at the water's edge)
                    water = (float)depth;
                    var deep = TerrainGen.Smoothstep(Math.Clamp((depth - p.A * 0.2) / Math.Max(p.A * 0.8, 1), 0, 1));
                    var ripple = 1 + 0.04 * Noise3(x * Radius / 40, y * Radius / 40, z * Radius / 40, p.J + 51);
                    return Vector3.Lerp(s.Sea ?? DefaultSea, s.SeaDeep ?? DefaultSeaDeep, (float)deep) * (float)ripple;
                }
                var above = h - p.G;
                if (above is > 0 and < 4) // (the beach: sand up to a few metres over the water, thinning out)
                    col = Vector3.Lerp(col, s.SeaShore ?? s.Sand, (float)((1 - TerrainGen.Smoothstep(above / 4)) * Math.Min(w * 3, 1)));
            }
            else
            {
                var pan = 0.5 + 0.5 * Fbm3(x * Radius, y * Radius, z * Radius, 260, 3, 0.5, 2, p.J + 41); // (pale salt pans among darker silt)
                var bed = Vector3.Lerp(s.SeaBed ?? DefaultSeaBed, (s.SeaBed ?? DefaultSeaBed) * 1.18f, (float)TerrainGen.Smoothstep(Math.Clamp((pan - 0.45) / 0.2, 0, 1)));
                col = Vector3.Lerp(col, bed, (float)(TerrainGen.Smoothstep(w) * 0.85));
            }
        }
        if (Rivers.Length > 0 && RiverWater(x, y, z, h, out var rd, out _, out var river))
        {
            water = (float)rd;
            var ripple = 1 + 0.04 * Noise3(x * Radius / 25, y * Radius / 25, z * Radius / 25, 53);
            return RiverColour(river!, rd) * (float)ripple;
        }
        return col;
    }

    private static readonly Vector3 DefaultSea = new(0.16f, 0.36f, 0.52f);
    private static readonly Vector3 DefaultSeaDeep = new(0.06f, 0.17f, 0.32f);
    private static readonly Vector3 DefaultSeaBed = new(0.62f, 0.58f, 0.50f);

    private double Noise(Placed p, double x, double y, double z)
    {
        var n = Fbm3(x * Radius, y * Radius, z * Radius, p.B, p.I, p.C, p.D, p.J);
        if (p.Flag)
            n = 1 - 2 * Math.Abs(n);
        return p.A * n;
    }

    /// <summary>
    /// The height stepped into terraces <c>step</c> high: flat treads with a riser over the last <c>1 - sharp</c> of each
    /// step (mesas, benches, a layered crust). It never leaves the step the height was in.
    /// </summary>
    private static double Terrace(Placed p, double h) => Terrace(p.A, p.B, h);

    /// <summary>The same with the step and a riser's share given.</summary>
    private static double Terrace(double step, double riser, double h)
    {
        var q = h / step;
        var floor = Math.Floor(q);
        var t = (q - floor - (1 - riser)) / riser;
        return (floor + (t <= 0 ? 0 : TerrainGen.Smoothstep(t))) * step;
    }

    private static double Apply(Placed p, double h, double lx, double lz, double d)
    {
        switch (p.F.Type)
        {
            case "mountain":
                return h + p.Mountain!.HeightAt(lx, lz);
            case "flatten":
            {
                var t = d <= p.R ? 1 : 1 - TerrainGen.Smoothstep((d - p.R) / p.E);
                return h + (p.A - h) * t;
            }
            case "crater":
            {
                var t = d / p.R;
                if (t < 1)
                    return h - p.A * (1 - t * t) + p.B * TerrainGen.Smoothstep(t);
                return t < 2 ? h + p.B * (1 - TerrainGen.Smoothstep(t - 1)) : h;
            }
            default:
                return h;
        }
    }

    /// <summary>How far along the ground from its centre a feature placed by lat / lon can change the height (metres).</summary>
    private double ReachOf(TerrainFeature f) => f.Type switch
    {
        "mountain" => f.Num("radius", 1) * (1 + f.Num("warp", 0.35) * 0.35) + 10,
        "flatten" => f.Num("radius", 1) + f.Num("edge", 20) + 2,
        "crater" => f.Num("radius", 1) * 2 + 2,
        "rift" => Math.Sqrt(f.Num("length", 1) * f.Num("length", 1) * 0.25 + Math.Pow(f.Num("width", 1) * 0.5 + Math.Abs(f.Num("wander", 0)) + SideReach(f), 2)) + 2,
        "escarpment" => f.Get("open") is true
            ? Math.Sqrt(Math.Pow(f.Num("length", 0) * 0.5 + f.Num("radius", 1), 2) + Math.Pow(EscarpmentDepth(f), 2)) + 2
            : EscarpmentDepth(f) + 2,
        "hummocks" or "gullies" or "outcrops" => f.Num("radius", 1) + Math.Max(f.Num("edge", f.Num("radius", 1) * 0.3), 0.01) + 2,
        "noise" or "terrace" => f.Num("radius", 1) + Math.Max(f.Num("edge", f.Num("radius", 1) * 0.5), 0.01) + 2,
        "cave" => 0,
        "river" => RiverReach(f),
        "field" => Math.Sqrt(f.Num("length", 1) * f.Num("length", 1) + f.Num("width", 1) * f.Num("width", 1)) * 0.5
                   * (1 + Math.Clamp(f.Num("wander", 0.15), 0, 0.4) + Math.Max(f.Num("edge", 25), 1) / (Math.Min(f.Num("length", 1), f.Num("width", 1)) * 0.5)) + 2, // (the box's corner, past the outline's wander and its edge: PlanetFields.FieldShare)
        "crevasses" or "drifts" or "karst" => f.Num("radius", 1) + Math.Max(f.Num("edge", f.Num("radius", 1) * 0.3), 0.01) + 2,
        "ridge" => Math.Sqrt(f.Num("length", 1) * f.Num("length", 1) * 0.25 + Math.Pow(f.Num("width", 1) * 0.5 + Math.Abs(f.Num("wander", 0)), 2)) + 2,
        "sea" => SeaReach(f.Num("radius", 1), Math.Max(f.Num("edge", f.Num("radius", 1) * 0.4), 1), Math.Clamp(f.Num("coast", 0.35), 0, 0.6)),
        _ => Radius * 4,
    };

    /// <summary>The most a feature can lower and raise the ground it reaches, from its own limits.</summary>
    private static (double Down, double Up) Swing(TerrainFeature f)
    {
        switch (f.Type)
        {
            case "noise":
                var a = Math.Abs(f.Num("amplitude", 0));
                return (a, a);
            case "mountain":
                var mh = Math.Abs(f.Num("height", 0));
                var ridges = f.Num("ridges", 0.6);
                return (mh * (0.7 * ridges + 0.1), mh * (1 + 1.5 * ridges));
            case "crater":
                return (f.Num("depth", 0), Math.Abs(f.Num("rim", f.Num("depth", 0) * 0.25)));
            case "rift": // (a level floor lies at most its depth and its fall under the lowest ground along its line, which the features before it bound)
                var fall = Math.Max(f.Num("fall", 0), 0) / 1000 * f.Num("length", 1);
                return (Math.Max(f.Num("depth", 0), 0) + fall, Math.Max(-f.Num("depth", 0), 0));
            case "escarpment": // (its top is the ground at its foot plus its height, tilt and roughness: that ground the features before it bound)
                var eh = Math.Abs(f.Num("height", 100));
                var lean = f.Get("open") is true ? 0 : 1 + 2 * Math.Clamp(f.Num("wander", 0.25), 0, 0.45); // (a round top's tilt reaches past its radius with the outline)
                return (0, eh + Math.Abs(f.Num("tilt", eh * 0.06)) * lean + Math.Abs(f.Num("rough", eh * 0.03)) * 2 + 1);
            case "hummocks":
                return (0, Math.Abs(f.Num("height", 16)) * 1.2);
            case "gullies":
                return (Math.Abs(f.Num("depth", 12)), 0);
            case "outcrops": // (a rock rises at most 1.35 times its height and never digs)
                return (0, Math.Abs(f.Num("height", 3)) * 1.35 + 0.5);
            case "ridge":
                var rh = f.Num("height", 0);
                var lift = Math.Abs(rh) * (1 + Math.Clamp(f.Num("rough", 0.15), 0, 0.5));
                return rh >= 0 ? (0, lift) : (lift, 0);
            case "crevasses":
                return (Math.Abs(f.Num("depth", 25)), Math.Abs(f.Num("lip", 0.8)));
            case "drifts":
                var da = Math.Abs(f.Num("amplitude", 0.5));
                return (da, da);
            case "karst": // (a tower rises at most 1.25 times its height; it never digs)
                return (0, Math.Abs(f.Num("height", 95)) * 1.25);
            case "sea": // (its bed lies at most its depth and its roughness under its level, which is ground round it; the water never rises over that ground)
                return (Math.Max(f.Num("depth", 1), 0) + Math.Max(f.Num("rough", 2), 0) + 1, 0);
            case "river": // (its water lies at most its drop and its fall under the lowest ground along its course, which the features before it bound; banks only shelve between the two)
                return (Math.Max(f.Num("drop", 2.5), 0) + Math.Max(f.Num("fall", 0.5), 0) / 1000 * MaxRiverLength * 1.6 + 1, 0);
            case "field": // (eased by at most its cut, then stepped within a step)
                var fs = Math.Max(f.Num("step", 0), 0) + (f.Num("flat", 0) > 0 ? Math.Max(f.Num("cut", 6), 0) : 0);
                return (fs, fs);
            case "terrace": // (a height stays within its own step: a step either way covers it)
                var step = Math.Abs(f.Num("step", 0));
                return (step, step);
            default:
                return (0, 0);
        }
    }

    /// <summary>
    /// Lowest and highest the features can make the ground, from their own limits (not a sampling: always safe). Features
    /// that are everywhere add up. Features placed by lat / lon add up only where they can meet: the bound is the worst
    /// group of them that all reach one another (eight mountains spread round a world bound it as its worst cluster,
    /// not as eight stacked: the far plane, the drawing's culling and every ray's shell come from these two numbers).
    /// A flatten sets the ground to its height, give or take what comes after it.
    /// </summary>
    public void WorkOutBounds()
    {
        double everyDown = 0, everyUp = 0;
        var local = new List<(double X, double Y, double Z, double Reach, double Down, double Up)>();
        foreach (var f in Features)
        {
            if (f.Type is "flatten" or "cave")
                continue;
            var (down, up) = Swing(f);
            if (f.Type == "river" || !f.Has("lat") || ReachOf(f) > Radius * Math.PI * 0.5) // (one that reaches half the world is as good as everywhere)
            {
                everyDown += down;
                everyUp += up;
                continue;
            }
            double lat = f.Num("lat", 0) * Math.PI / 180, lon = f.Num("lon", 0) * Math.PI / 180;
            local.Add((Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat), Math.Cos(lat) * Math.Cos(lon), ReachOf(f), down, up));
        }
        double localDown = 0, localUp = 0;
        foreach (var a in local)
        {
            double down = 0, up = 0;
            foreach (var b in local) // (a itself too: its angle to itself is 0)
                if (Math.Acos(Math.Clamp(a.X * b.X + a.Y * b.Y + a.Z * b.Z, -1, 1)) * Radius < a.Reach + b.Reach)
                {
                    down += b.Down;
                    up += b.Up;
                }
            localDown = Math.Max(localDown, down);
            localUp = Math.Max(localUp, up);
        }
        double lo = Base - everyDown - localDown, hi = Base + everyUp + localUp;
        for (var k = 0; k < Features.Count; k++)
        {
            if (Features[k].Type != "flatten")
                continue;
            double afterDown = 0, afterUp = 0;
            for (var j = k + 1; j < Features.Count; j++)
            {
                var (down, up) = Swing(Features[j]);
                afterDown += down;
                afterUp += up;
            }
            var t = Features[k].Num("height", 0);
            lo = Math.Min(lo, t - afterDown);
            hi = Math.Max(hi, t + afterUp);
        }
        MinHeight = (float)Math.Floor(lo - 1);
        MaxHeight = (float)Math.Ceiling(hi + 1);
    }

    // ---- 3D value noise (fBm), a function of position alone --------------------------------------------------------

    private static double Hash3(int ix, int iy, int iz, int seed)
    {
        unchecked
        {
            var h = (uint)(ix * 374761393 + iy * 668265263 + iz * 1274126177 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            h *= 2246822519u;
            h ^= h >> 13;
            return (h & 0xFFFFFF) / (double)0xFFFFFF * 2.0 - 1.0;
        }
    }

    /// <summary>Smooth value noise in -1..1 with one lattice point per unit.</summary>
    public static double Noise3(double x, double y, double z, int seed)
    {
        double fx0 = Math.Floor(x), fy0 = Math.Floor(y), fz0 = Math.Floor(z);
        int ix = (int)fx0, iy = (int)fy0, iz = (int)fz0;
        double fx = x - fx0, fy = y - fy0, fz = z - fz0;
        double sx = fx * fx * (3 - 2 * fx), sy = fy * fy * (3 - 2 * fy), sz = fz * fz * (3 - 2 * fz);
        var a0 = Lerp(Hash3(ix, iy, iz, seed), Hash3(ix + 1, iy, iz, seed), sx);
        var a1 = Lerp(Hash3(ix, iy + 1, iz, seed), Hash3(ix + 1, iy + 1, iz, seed), sx);
        var b0 = Lerp(Hash3(ix, iy, iz + 1, seed), Hash3(ix + 1, iy, iz + 1, seed), sx);
        var b1 = Lerp(Hash3(ix, iy + 1, iz + 1, seed), Hash3(ix + 1, iy + 1, iz + 1, seed), sx);
        return Lerp(Lerp(a0, a1, sy), Lerp(b0, b1, sy), sz);

        static double Lerp(double a, double b, double t) => a + (b - a) * t;
    }

    public static double Fbm3(double x, double y, double z, double scale, int octaves, double persistence, double lacunarity, int seed)
    {
        double sum = 0, ampSum = 0, amp = 1, freq = 1 / scale;
        for (var o = 0; o < octaves; o++)
        {
            sum += amp * Noise3(x * freq, y * freq, z * freq, seed + o * 1013);
            ampSum += amp;
            amp *= persistence;
            freq *= lacunarity;
        }
        return ampSum > 0 ? sum / ampSum : 0;
    }

    // ---- Dug ground (PlanetEdits.cs): runtime changes, never baked or fingerprinted -------------------------------

    [NotBaked]
    private PlanetEdits? _edits;

    /// <summary>Dug ground (craters, scoops, fills), made on first use.</summary>
    public PlanetEdits Edits => _edits ??= new PlanetEdits(this);

    /// <summary>The ore under this world's ground (the Sandbox resource field, set when it is made): dug faces through a body draw in its colour.</summary>
    [NotBaked]
    public IOreShade? OreShade;

    /// <summary>The dug ground if anything has asked for it.</summary>
    public PlanetEdits? EditsIfMade => _edits;

    private PlanetEdits? Dug => _edits is { Any: true } e ? e : null;

    /// <summary>Is the ground dug (or filled) along unit direction <paramref name="dir"/>?</summary>
    public bool IsDugAt(Vector3 dir) => Dug is { } e && e.TryColumn(dir.X, dir.Y, dir.Z, out _);

    /// <summary>Changes each time the dug ground does (0: never dug).</summary>
    public int DugVersion => _edits?.Version ?? 0;

    /// <summary>The highest solid ground can be right now (metres above <see cref="Radius"/>): fills can stand over the features' own.</summary>
    public float HighestNow => MaxHeight + (_edits?.MaxRise ?? 0);

    /// <summary>The lowest solid ground can be right now: digging goes down to bedrock.</summary>
    public float LowestNow => _edits is { Any: true } e ? MathF.Min(MinHeight, e.Bedrock) : MinHeight;

    // ---- Cached vertices --------------------------------------------------------------------------------------------

    /// <summary>A tile's vertices: positions relative to the centre (x, y, z) per vertex, row by row.</summary>
    private sealed class TileData(float[] p)
    {
        public readonly float[] P = p;
    }

    private sealed class Runtime(int tiles)
    {
        public readonly TileData?[] Tiles = new TileData?[tiles];
        public readonly int[] Used = new int[tiles];
        public int Clock, Held, Made;
        public readonly object TrimLock = new();
    }

    [NotBaked]
    private Runtime? _rt;

    private Runtime Rt => Volatile.Read(ref _rt) ?? MakeRuntime();

    private Runtime MakeRuntime()
    {
        Interlocked.CompareExchange(ref _rt, new Runtime(6 * TilesPerSide * TilesPerSide), null);
        return _rt!;
    }

    private int TilesPerSide => N / Tile;

    /// <summary>Tiles held and made since load (the self-test).</summary>
    public (int Held, int Made) TileStats => _rt is { } r ? (r.Held, r.Made) : default;

    /// <summary>Vertex (<paramref name="i"/>, <paramref name="j"/>) of <paramref name="face"/> (0..N), relative to the centre.</summary>
    public Vector3 VertexRel(int face, int i, int j)
    {
        var t = TilesPerSide;
        int ti = Math.Min(i / Tile, t - 1), tj = Math.Min(j / Tile, t - 1);
        var k = (face * t + tj) * t + ti;
        var rt = Rt;
        var tile = Volatile.Read(ref rt.Tiles[k]) ?? MakeTile(rt, face, ti, tj, k);
        rt.Used[k] = ++rt.Clock;
        var o = ((j - tj * Tile) * TileVerts + (i - ti * Tile)) * 3;
        return new Vector3(tile.P[o], tile.P[o + 1], tile.P[o + 2]);
    }

    /// <summary>A grid vertex in world space.</summary>
    public Vector3 Vertex(int face, int i, int j) => Center + VertexRel(face, i, j);

    /// <summary>
    /// Are the cached tiles under the ground within <paramref name="reach"/> m of <paramref name="at"/> all made (terrain brief P)?
    /// Making one runs the world's height sum over its 33 x 33 vertices, a few ms: a blast far from anyone (where nothing had
    /// asked for the ground yet) paid for its tiles in the tick that dug it. Sampled a half tile apart, with a tile's margin
    /// for a cell's far corner. Makes nothing.
    /// </summary>
    public bool TilesMadeAround(Vector3 at, float reach) => TilesAround(at, reach, make: false);

    /// <summary>Makes the tiles <see cref="TilesMadeAround"/> asks about (safe from any thread: a worker does it, ahead of the tick that needs them).</summary>
    public void MakeTilesAround(Vector3 at, float reach) => TilesAround(at, reach, make: true);

    private bool TilesAround(Vector3 at, float reach, bool make)
    {
        var rel = at - Center;
        var len = rel.Length();
        if (len < 1e-3f)
            return true;
        var up = rel / len;
        var e1 = Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var e2 = Vector3.Cross(e1, up);
        var step = (float)(Tile * Cell * 0.5);
        var r = reach + (float)Cell * 2;
        var n = (int)MathF.Ceiling(r / step);
        var t = TilesPerSide;
        var rt = Rt;
        for (var b = -n; b <= n; b++)
            for (var a = -n; a <= n; a++)
            {
                var d = rel + e1 * MathF.Max(-r, MathF.Min(r, a * step)) + e2 * MathF.Max(-r, MathF.Min(r, b * step));
                var l = d.Length();
                if (l < 1e-3f)
                    continue;
                Locate(d.X / l, d.Y / l, d.Z / l, out var face, out var fi, out var fj);
                int ti = Math.Clamp((int)(fi / Tile), 0, t - 1), tj = Math.Clamp((int)(fj / Tile), 0, t - 1);
                var k = (face * t + tj) * t + ti;
                if (Volatile.Read(ref rt.Tiles[k]) != null)
                {
                    if (!make)
                        rt.Used[k] = ++rt.Clock; // (the server's own look, on its thread: a tile the worker made counts as used, so Trim keeps it until the crater is dug)
                    continue;
                }
                if (!make)
                    return false;
                MakeTile(rt, face, ti, tj, k);
            }
        return true;
    }

    private TileData MakeTile(Runtime rt, int face, int ti, int tj, int k)
    {
        var p = new float[TileVerts * TileVerts * 3];
        var o = 0;
        for (var j = 0; j < TileVerts; j++)
        for (var i = 0; i < TileVerts; i++)
        {
            DirOf(face, ti * Tile + i, tj * Tile + j, out var x, out var y, out var z);
            var r = Radius + HeightAt(x, y, z);
            p[o++] = (float)(x * r);
            p[o++] = (float)(y * r);
            p[o++] = (float)(z * r);
        }
        var tile = new TileData(p);
        if (Interlocked.CompareExchange(ref rt.Tiles[k], tile, null) is { } other)
            return other;
        Interlocked.Increment(ref rt.Made);
        if (Interlocked.Increment(ref rt.Held) > Budget)
            Trim(rt);
        return tile;
    }

    private static void Trim(Runtime rt)
    {
        lock (rt.TrimLock)
        {
            if (rt.Held <= Budget)
                return;
            // Drop the older half of what's held (a rare sweep: tiles are 64 m across and players walk).
            var cut = rt.Clock - Budget * 64;
            var drop = 0;
            for (var pass = 0; pass < 3 && rt.Held - drop > Budget * 3 / 4; pass++, cut += Budget * 64)
                for (var k = 0; k < rt.Tiles.Length; k++)
                    if (rt.Tiles[k] != null && rt.Used[k] < cut)
                    {
                        Volatile.Write(ref rt.Tiles[k], null);
                        drop++;
                    }
            Interlocked.Add(ref rt.Held, -drop);
        }
    }

    // ---- The surface as triangles ----------------------------------------------------------------------------------

    /// <summary>
    /// The ground's distance from the centre straight along unit direction <paramref name="dir"/>: where that line meets the
    /// cell's triangle (exactly the collision surface). Also gives that triangle's outward normal.
    /// </summary>
    public float SurfaceRadius(Vector3 dir, out Vector3 normal)
    {
        Locate(dir.X, dir.Y, dir.Z, out var f, out var fi, out var fj);
        int i = Math.Clamp((int)Math.Floor(fi), 0, N - 1), j = Math.Clamp((int)Math.Floor(fj), 0, N - 1);
        var a = VertexRel(f, i, j);
        var e = VertexRel(f, i + 1, j + 1);
        // The diagonal a-e splits the cell; which side of the plane through the centre, a and e is the direction on?
        var side = Vector3.Cross(a, e);
        Vector3 b, c;
        if (Vector3.Dot(side, dir) * Vector3.Dot(side, VertexRel(f, i, j + 1)) >= 0)
        {
            b = VertexRel(f, i, j + 1);
            c = e; // (a, (i, j+1), e): front faces out
        }
        else
        {
            b = e;
            c = VertexRel(f, i + 1, j); // (a, e, (i+1, j))
        }
        var n = Vector3.Cross(b - a, c - a);
        var len = n.Length();
        normal = len > 1e-12f ? n / len : dir;
        var dn = Vector3.Dot(normal, dir);
        return dn > 1e-6f ? Vector3.Dot(normal, a) / dn : a.Length();
    }

    /// <summary>How far above the ground a world point is (negative: under it), straight along "up".</summary>
    public float Altitude(Vector3 p)
    {
        var rel = p - Center;
        var d = rel.Length();
        if (d < 1e-3f)
            return -(float)Radius;
        var dir = rel / d;
        if (Crust > 0 && d - (float)Radius < Inner)
            return Inner - (d - (float)Radius); // in the cavity: how far from its walls, the inside of the crust (gravity holds things to them)
        Span<float> skin = stackalloc float[GroundSkin.MaxEnds];
        if (Dug is { } e && e.TrySkin(dir.X, dir.Y, dir.Z, skin, out var spans))
        {
            // Dug ground: over the span the point is in (negative, inside it), else over the highest span below it (every
            // end slopes: GroundSkin).
            var a = d - (float)Radius;
            return a - TerrainEdits.GroundBelow(spans, a);
        }
        return d - SurfaceRadius(dir, out _);
    }

    /// <summary>
    /// <see cref="Altitude"/> from the features' smooth height straight under the point instead of the triangles (within a
    /// few centimetres of it on the planetoid's 2 m cells), with no cached tiles: for marching rays far from the ground.
    /// </summary>
    public float RoughAltitude(Vector3 p)
    {
        double x = p.X - Cx, y = p.Y - Cy, z = p.Z - Cz;
        var d = Math.Sqrt(x * x + y * y + z * z);
        if (d < 1e-3)
            return -(float)Radius;
        var rise = _edits?.MaxRise ?? 0; // (a fill can stand over the features' own ground)
        if (Crust > 0 && d < InnerRadius)
            return (float)(InnerRadius - d); // (the cavity)
        if (d > Radius + MaxHeight + rise)
            return (float)(d - Radius - MaxHeight - rise);
        return (float)(d - Radius - HeightAt(x / d, y / d, z / d) - rise);
    }

    /// <summary>The ground's normal under a world point.</summary>
    public Vector3 NormalUnder(Vector3 p)
    {
        var rel = p - Center;
        var d = rel.Length();
        var dir = d > 1e-3f ? rel / d : Vector3.UnitY;
        if (Crust > 0 && d - (float)Radius < Inner)
            return -dir; // the cavity's walls face the centre
        if (Dug is { } e && e.TryColumn(dir.X, dir.Y, dir.Z, out _))
            return e.NormalAt(dir.X, dir.Y, dir.Z, d - (float)Radius); // (a dug column: its top's slope, or "up" on a ledge under it)
        SurfaceRadius(dir, out var n);
        return n;
    }

    /// <summary>The ground point straight under (or over) a world point.</summary>
    public Vector3 GroundUnder(Vector3 p)
    {
        var rel = p - Center;
        var d = rel.Length();
        var dir = d > 1e-3f ? rel / d : Vector3.UnitY;
        if (Crust > 0 && d - (float)Radius < Inner)
            return Center + dir * (float)InnerRadius; // the cavity: its wall straight "under" (outwards)
        Span<float> skin = stackalloc float[GroundSkin.MaxEnds];
        if (Dug is { } e && e.TrySkin(dir.X, dir.Y, dir.Z, skin, out var spans))
            return Center + dir * ((float)Radius + TerrainEdits.GroundBelow(spans, d - (float)Radius));
        return Center + dir * SurfaceRadius(dir, out _);
    }

    /// <summary>
    /// Every ground triangle whose bounds reach min..max, front faces out (up), as contact shapes for capsule queries
    /// (<see cref="ShapeKind.Terrain"/>, index = the cell, sub 0 or 1). Deterministic order: by face, then row, then cell.
    /// </summary>
    public void Gather(Vector3 min, Vector3 max, List<ContactShape> into)
    {
        var c = Center;
        var mid = (min + max) * 0.5f - c;
        var half = (max - min).Length() * 0.5f;
        var dm = mid.Length();
        if (dm - half > Radius + HighestNow + 1 || dm + half < Radius + (Crust > 0 ? Inner : LowestNow) - 1)
            return; // all above the highest ground, or all deep inside the planet (or in a hollow one's cavity)
        var hollow = Crust > 0 && dm - half < InnerRadius + 1; // (the cavity's walls too)
        var inner = (float)InnerRadius;
        Span<Vector3> corners = stackalloc Vector3[8];
        for (var k = 0; k < 8; k++)
            corners[k] = new Vector3((k & 1) == 0 ? min.X : max.X, (k & 2) == 0 ? min.Y : max.Y, (k & 4) == 0 ? min.Z : max.Z) - c;
        for (var f = 0; f < 6; f++)
        {
            FaceBasis(f, out var fn, out var fu, out var fv);
            double lo0 = double.MaxValue, hi0 = double.MinValue, lo1 = double.MaxValue, hi1 = double.MinValue;
            var any = false;
            foreach (var p in corners)
            {
                var dn = Vector3.Dot(p, fn);
                if (dn <= 0.1f * p.Length())
                    continue;
                double gi = (Unwarp(Vector3.Dot(p, fu) / dn) + 1) * 0.5 * N, gj = (Unwarp(Vector3.Dot(p, fv) / dn) + 1) * 0.5 * N;
                lo0 = Math.Min(lo0, gi);
                hi0 = Math.Max(hi0, gi);
                lo1 = Math.Min(lo1, gj);
                hi1 = Math.Max(hi1, gj);
                any = true;
            }
            if (!any || hi0 < -1 || lo0 > N + 1 || hi1 < -1 || lo1 > N + 1)
                continue;
            int i0 = Math.Max(0, (int)Math.Floor(lo0) - 1), i1 = Math.Min(N - 1, (int)Math.Floor(hi0) + 1);
            int j0 = Math.Max(0, (int)Math.Floor(lo1) - 1), j1 = Math.Min(N - 1, (int)Math.Floor(hi1) + 1);
            var dug = Dug;
            for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                if (dug != null && dug.Touched(f, i, j))
                {
                    // A dug cell: its columns' faces, two-sided (PlanetEdits.cs).
                    var dugCell = (f * N + j) * N + i;
                    if (DugFacesCached(dug, f, i, j, dugCell, out var start, out var count, out var clo, out var chi))
                    {
                        if (!(chi.X < min.X || clo.X > max.X || chi.Y < min.Y || clo.Y > max.Y || chi.Z < min.Z || clo.Z > max.Z))
                            EmitDugFaces(start, count, dugCell, min, max, into); // (a cell the box misses, often the ring of cells round its own, is passed whole)
                        continue;
                    }
                    var sink = new DugContacts { Into = into, Min = min, Max = max, Cell = dugCell };
                    dug.CellFaces(f, i, j, 0, 0, 0, ref sink);
                    continue;
                }
                Vector3 ra = VertexRel(f, i, j), rb = VertexRel(f, i + 1, j), rd = VertexRel(f, i, j + 1), re = VertexRel(f, i + 1, j + 1);
                var cell = (f * N + j) * N + i;
                if (hollow)
                {
                    // The cavity's wall under this cell: the same grid on the inner sphere, front faces towards the centre.
                    Vector3 ia = Vector3.Normalize(ra) * inner + c, ib = Vector3.Normalize(rb) * inner + c, id = Vector3.Normalize(rd) * inner + c, ie = Vector3.Normalize(re) * inner + c;
                    var imin = Vector3.Min(Vector3.Min(ia, ib), Vector3.Min(id, ie));
                    var imax = Vector3.Max(Vector3.Max(ia, ib), Vector3.Max(id, ie));
                    if (!(imin.X > max.X || imax.X < min.X || imin.Y > max.Y || imax.Y < min.Y || imin.Z > max.Z || imax.Z < min.Z))
                    {
                        into.Add(ContactShape.FromTriangle(ia, ie, id, new ShapeId(ShapeKind.Terrain, cell, 2), true));
                        into.Add(ContactShape.FromTriangle(ia, ib, ie, new ShapeId(ShapeKind.Terrain, cell, 3), true));
                    }
                }
                Vector3 a = ra + c, b = rb + c, d = rd + c, e = re + c;
                var tmin = Vector3.Min(Vector3.Min(a, b), Vector3.Min(d, e));
                var tmax = Vector3.Max(Vector3.Max(a, b), Vector3.Max(d, e));
                if (tmin.X > max.X || tmax.X < min.X || tmin.Y > max.Y || tmax.Y < min.Y || tmin.Z > max.Z || tmax.Z < min.Z)
                    continue;
                into.Add(ContactShape.FromTriangle(a, d, e, new ShapeId(ShapeKind.Terrain, cell, 0), true));
                into.Add(ContactShape.FromTriangle(a, e, b, new ShapeId(ShapeKind.Terrain, cell, 1), true));
            }
        }
    }

    // ---- Collision's cache of dug cells' faces ----------------------------------------------------------------------
    // Working out a dug cell's faces (PlanetEdits.CellFaces) costs about 5 us, and every mover gathers the cells round it
    // every tick: on the colony's levelled ground that was 0.5-0.7 ms of each server tick (the benchmark's slow-tick trace,
    // docs/perf/BENCHMARK.md). The faces only change when the ground does, so they are kept per cell until the edits'
    // version or generation moves on, and filtered by the query box on the way out exactly as DugContacts does (the same
    // triangles, in the same order, with the same sub ids). Only the thread that filled the cache uses it (the game's).

    private struct DugPrim
    {
        public Vector3 A, B, C, D, Lo, Hi;
        public bool Quad;
    }

    private PlanetEdits? _dfEdits;
    private int _dfGeneration = -1, _dfThread = -1;
    private readonly Dictionary<int, (int Start, int Count, int Stamp, int Room, Vector3 Lo, Vector3 Hi)> _dfCells = new();
    private readonly List<DugPrim> _dfPrims = new();

    /// <summary>
    /// The change counts of the chunks round a cell (2 cells either way), summed: they only grow, so a cell's faces are
    /// still good while it is the same. Kept per cell, not the edits' whole version: a slump or a rig digging a few columns
    /// a tick elsewhere used to throw every mover's cached faces away each time (terrain brief J: a horde at a ditch).
    /// </summary>
    private static int DugStamp(PlanetEdits dug, int f, int i, int j)
    {
        var per = dug.ChunksPerSide;
        int n = dug.ChunksPerSide * PlanetEdits.ChunkCells;
        int a0 = Math.Max(0, i - 2) / PlanetEdits.ChunkCells, a1 = Math.Min(n - 1, i + 2) / PlanetEdits.ChunkCells;
        int b0 = Math.Max(0, j - 2) / PlanetEdits.ChunkCells, b1 = Math.Min(n - 1, j + 2) / PlanetEdits.ChunkCells;
        var stamp = 0;
        for (var b = b0; b <= b1; b++)
            for (var a = a0; a <= a1; a++)
                stamp += dug.ChunkVersion((f * per + b) * per + a);
        return stamp;
    }

    /// <summary>
    /// The cell's faces from the cache (worked out and kept the first time, again when the ground round it changes), and their
    /// bounds. Worked out again, they go back where they were if they fit (a slumping ditch changes the same cells over and
    /// over: appended each time, the store grew, and the tick allocated). False: not this thread's cache, use the plain path.
    /// </summary>
    private bool DugFacesCached(PlanetEdits dug, int f, int i, int j, int cell, out int start, out int count, out Vector3 lo, out Vector3 hi)
    {
        start = count = 0;
        lo = hi = default;
        var me = Environment.CurrentManagedThreadId;
        if (dug.ChunkThread != 0 && dug.ChunkThread != me)
            return false; // (the chunk counts are the editing thread's: another thread takes the plain path)
        if (_dfThread == -1)
            _dfThread = me;
        else if (_dfThread != me)
            return false;
        if (i < 2 || j < 2 || i >= N - 2 || j >= N - 2)
            return false; // (by a face's seam the ground across it counts too: the plain path)
        if (!ReferenceEquals(_dfEdits, dug) || _dfGeneration != dug.Generation || _dfPrims.Count > 1 << 18)
        {
            _dfEdits = dug;
            _dfGeneration = dug.Generation;
            _dfCells.Clear();
            _dfPrims.Clear();
        }
        var stamp = DugStamp(dug, f, i, j);
        var had = _dfCells.TryGetValue(cell, out var at);
        if (had && at.Stamp == stamp)
        {
            (start, count, _, _, lo, hi) = at;
            return true;
        }
        var end = _dfPrims.Count;
        var rec = new DugRecord { Into = _dfPrims };
        dug.CellFaces(f, i, j, 0, 0, 0, ref rec);
        count = _dfPrims.Count - end;
        var room = count;
        if (had && count <= at.Room)
        {
            // Back in its old place (as many or fewer faces than it had room for), the new ones taken off the end.
            var prims = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dfPrims);
            prims.Slice(end, count).CopyTo(prims.Slice(at.Start, count));
            _dfPrims.RemoveRange(end, count);
            start = at.Start;
            room = at.Room;
        }
        else
            start = end;
        lo = new Vector3(float.MaxValue);
        hi = new Vector3(float.MinValue);
        foreach (ref readonly var p in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dfPrims).Slice(start, count))
        {
            lo = Vector3.Min(lo, p.Lo);
            hi = Vector3.Max(hi, p.Hi);
        }
        _dfCells[cell] = (start, count, stamp, room, lo, hi);
        return true;
    }

    /// <summary>The cached faces that reach min..max, as <see cref="DugContacts"/> would have added them.</summary>
    private void EmitDugFaces(int start, int count, int cell, Vector3 min, Vector3 max, List<ContactShape> into)
    {
        var sub = 0;
        var prims = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_dfPrims).Slice(start, count);
        foreach (ref readonly var p in prims)
        {
            if (p.Hi.X < min.X || p.Lo.X > max.X || p.Hi.Y < min.Y || p.Lo.Y > max.Y || p.Hi.Z < min.Z || p.Lo.Z > max.Z)
                continue;
            into.Add(ContactShape.FromTriangle(p.A, p.B, p.C, new ShapeId(ShapeKind.Terrain, cell, sub++)));
            if (p.Quad)
                into.Add(ContactShape.FromTriangle(p.A, p.C, p.D, new ShapeId(ShapeKind.Terrain, cell, sub++)));
        }
    }

    /// <summary>Records a dug cell's faces for the cache, unfiltered (the same calls <see cref="DugContacts"/> takes).</summary>
    private struct DugRecord : IDigFaceSink
    {
        public List<DugPrim> Into;

        public void Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector4 ca, Vector4 cb, Vector4 cc, Vector4 cd) =>
            Quad(a, b, c, d, default, default, 0);

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector4 ca, Vector4 cb, Vector4 cc) =>
            Into.Add(new DugPrim { A = a, B = b, C = c, Lo = Vector3.Min(Vector3.Min(a, b), c), Hi = Vector3.Max(Vector3.Max(a, b), c) });

        public bool Shaded => false;

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector3 color, float rock) =>
            Into.Add(new DugPrim { A = a, B = b, C = c, D = d, Quad = true, Lo = Vector3.Min(Vector3.Min(a, b), Vector3.Min(c, d)), Hi = Vector3.Max(Vector3.Max(a, b), Vector3.Max(c, d)) });
    }

    private struct DugContacts : IDigFaceSink
    {
        public List<ContactShape> Into;
        public Vector3 Min, Max;
        public int Cell, Sub;

        public void Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector4 ca, Vector4 cb, Vector4 cc, Vector4 cd) =>
            Quad(a, b, c, d, default, default, 0);

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector4 ca, Vector4 cb, Vector4 cc)
        {
            var lo = Vector3.Min(Vector3.Min(a, b), c);
            var hi = Vector3.Max(Vector3.Max(a, b), c);
            if (hi.X < Min.X || lo.X > Max.X || hi.Y < Min.Y || lo.Y > Max.Y || hi.Z < Min.Z || lo.Z > Max.Z)
                return;
            Into.Add(ContactShape.FromTriangle(a, b, c, new ShapeId(ShapeKind.Terrain, Cell, Sub++)));
        }

        public bool Shaded => false;


        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector3 color, float rock)
        {
            var lo = Vector3.Min(Vector3.Min(a, b), Vector3.Min(c, d));
            var hi = Vector3.Max(Vector3.Max(a, b), Vector3.Max(c, d));
            if (hi.X < Min.X || lo.X > Max.X || hi.Y < Min.Y || lo.Y > Max.Y || hi.Z < Min.Z || lo.Z > Max.Z)
                return;
            Into.Add(ContactShape.FromTriangle(a, b, c, new ShapeId(ShapeKind.Terrain, Cell, Sub++)));
            Into.Add(ContactShape.FromTriangle(a, c, d, new ShapeId(ShapeKind.Terrain, Cell, Sub++)));
        }
    }

    /// <summary>
    /// Distance along a unit ray to the ground, or <paramref name="maxDist"/> if it doesn't reach it. Marches by half the
    /// height above the ground (at least 25 cm), then halves the last step down onto the triangles. A ray starting under
    /// the ground hits at 0.
    /// </summary>
    public float Raycast(Vector3 o, Vector3 d, float maxDist, out Vector3 normal)
    {
        normal = -d;
        var rel = o - Center;
        var rmax = (float)(Radius + HighestNow + 1);
        var b = Vector3.Dot(rel, d);
        var cc = rel.LengthSquared() - rmax * rmax;
        var disc = b * b - cc;
        if (disc <= 0)
            return maxDist;
        var sq = MathF.Sqrt(disc);
        float t0 = -b - sq, t1 = -b + sq;
        if (t1 < 0)
            return maxDist;
        var t = MathF.Max(t0, 0);
        var end = MathF.Min(t1, maxDist);
        // Past where the ray enters the lowest possible ground there's nothing to look for.
        var rmin = (float)(Radius + LowestNow - 1);
        var cin = rel.LengthSquared() - rmin * rmin;
        var din = b * b - cin;
        if (din > 0 && Crust <= 0) // (a hollow planetoid: a ray can go down a shaft, across the cavity and on to its far wall)
        {
            var tin = -b - MathF.Sqrt(din);
            if (tin >= 0)
                end = MathF.Min(end, tin + 0.01f);
        }
        if (t > end)
            return maxDist;
        var alt = Altitude(o + d * t);
        if (alt <= 0)
        {
            if (t <= 0)
                return 0;
            return Settle(o, d, t, t, out normal); // (can't happen above the highest ground; kept safe)
        }
        var dug = Dug;
        var rough = dug == null ? 0f : RoughAltitude(o + d * t);
        for (var steps = 0; steps < 100000; steps++)
        {
            var prev = t;
            var step = MathF.Max(alt * 0.5f, 0.25f);
            // Next to dug ground the height over what's under the point says nothing about a wall beside it (dug walls
            // stand straight up): step by the height over the ground as built (the features', less what fills may have
            // added), and finely in or by a hole, and look along each step for the columns it crosses (PlanetEdits.SegmentHit),
            // so a wall, a lip or a rim's corner isn't stepped over.
            var byDug = false;
            if (dug != null && rough < 3f)
            {
                var q = o + d * t - Center;
                if (dug.NearDug(q.X, q.Y, q.Z))
                {
                    // (the height over the ground as built bounds the step for the untouched ground about; what fills have
                    // added is columns, which the look along the step finds whatever its length)
                    step = MathF.Max(MathF.Min(alt, rough + dug.MaxRise) * 0.5f, DugStep);
                    byDug = true;
                }
            }
            t = MathF.Min(t + step, end);
            if (byDug)
            {
                var u = dug!.SegmentHit(o + d * prev - Center, o + d * t - Center);
                if (u >= 0)
                {
                    var th = prev + (t - prev) * u;
                    if (Altitude(o + d * th) <= 0)
                        return Settle(o, d, prev, th, out normal); // (untouched ground came first, in the same step)
                    normal = dug.HitNormal(o + d * (th + 1e-3f), d);
                    return th;
                }
            }
            // Well clear of the ground the features' own smooth height is near enough (no cached tiles made for a long
            // ray's whole path); close to it, the triangles decide.
            alt = rough = RoughAltitude(o + d * t);
            if (alt < 1f)
                alt = Altitude(o + d * t);
            if (alt <= 0)
                return Settle(o, d, prev, t, out normal);
            if (t >= end)
                break;
        }
        return maxDist;
    }

    /// <summary>
    /// The shortest step a ray takes next to dug ground: as short as its shortest anywhere. Dug columns are met exactly
    /// along a step (PlanetEdits.SegmentHit), so only untouched ground's slivers thinner than this can be stepped over.
    /// </summary>
    public const float DugStep = 0.25f;

    private float Settle(Vector3 o, Vector3 d, float above, float below, out Vector3 normal)
    {
        for (var k = 0; k < 24 && below - above > 1e-4f; k++)
        {
            var m = (above + below) * 0.5f;
            if (Altitude(o + d * m) <= 0)
                below = m;
            else
                above = m;
        }
        var at = o + d * below;
        var rel = at - Center;
        if (Dug is { } e && rel.LengthSquared() > 1e-6f && e.TryColumn(rel.X, rel.Y, rel.Z, out _))
            normal = e.HitNormal(at, d); // (a dug column: its top, underside or wall)
        else
            normal = NormalUnder(at);
        if (Vector3.Dot(normal, d) > 0)
            normal = -normal;
        return above;
    }

    // ---- Map file ----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The map's top-level <c>"planetoid"</c> object: <c>radius</c> (metres, 500 to 40000), <c>cell</c> (about this many
    /// metres per cell; rounded so a face has a power-of-two number of them), <c>strength</c> (gravity at the surface,
    /// default 11), <c>base</c>, <c>surface</c> (as a terrain's) and <c>features</c>. The centre is straight under the
    /// world's origin, so the +Y pole (latitude 90) is at (0, 0, 0) plus its height: spawns go there.
    /// </summary>
    public static Planetoid Parse(JsonElement e, string source)
    {
        var where = $"{source}: planetoid";
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{where} should be an object");
        var p = new Planetoid { Radius = 10000, Strength = 11 };
        var cell = 2.0;
        foreach (var kv in e.EnumerateObject())
        {
            switch (kv.Name.ToLowerInvariant())
            {
                case "radius": p.Radius = Range(Num(kv.Value, where, "radius"), 500, 40000, where, "radius"); break; // (Karl, 2026-11-19: the worlds at 4x, Glacier 32 km; past 16 km the ground is in float steps of 2-4 mm, PLANETS.md "Origin")
                case "cell": cell = Range(Num(kv.Value, where, "cell"), 0.5, 16, where, "cell"); break;
                case "strength": p.Strength = (float)Range(Num(kv.Value, where, "strength"), 1, 60, where, "strength"); break;
                case "base": p.Base = Num(kv.Value, where, "base"); break;
                case "surface": p.Surface = TerrainSpec.ParseSurface(kv.Value, where); break;
                case "cavity": ParseCavity(p, kv.Value, where + ".cavity"); break;
                case "landing": ParseLanding(p, kv.Value, where + ".landing"); break;
                case "biomes": p.Biomes = PlanetBiomes.Parse(kv.Value, where + ".biomes"); p.BiomesJson = kv.Value.GetRawText(); break;
                case "places": ParsePlaces(p, kv.Value, where + ".places"); break;
                case "features":
                    if (kv.Value.ValueKind != JsonValueKind.Array)
                        throw new MapFileException($"{where}.features should be a list");
                    var k = 0;
                    foreach (var fe in kv.Value.EnumerateArray())
                        p.Features.Add(ParseFeature(fe, $"{where}.features[{k++}]"));
                    break;
                default:
                    throw new MapFileException($"{where}: no key \"{kv.Name}\" (it takes: radius, cell, strength, base, surface, cavity, landing, biomes, places, features)");
            }
        }
        var arc = p.Radius * Math.PI / 2;
        var cells = (int)Math.Clamp(Math.Pow(2, Math.Round(Math.Log2(arc / cell))), PageCells, 16384);
        p.N = cells;
        p.Cx = 0;
        p.Cy = 0; // the centre is the World's origin: float precision is the same all round (PLANETS.md "Origin")
        p.Cz = 0;
        p.WorkOutBounds();
        if (p.Biomes is { FeatureWetAdd: > 0 } bw)
            bw.FeatureWet = p.FeatureWetness;
        foreach (var f in p.Features)
            if (f.Type == "field" && f.Num("crop", 0) is var crop and > 0 && (p.Biomes == null || p.Biomes.FieldBiome((int)Math.Round(crop)) < 0))
                throw new MapFileException($"{where}: a field's \"crop\" {crop} names no biome with \"field\": {crop}");
        if (p.Crust > 0)
        {
            if (p.Radius > 4000)
                throw new MapFileException($"{where}.cavity: a hollow planetoid is at most 4000 m in radius (its cavity's drawing keeps a bit for every cell)");
            if (p.Crust > p.Radius * 0.8)
                throw new MapFileException($"{where}.cavity: \"crust\" is at most 80% of the radius");
            if (p.MinHeight - p.Inner < MinCrust)
                throw new MapFileException($"{where}.cavity: the crust is only {p.MinHeight - p.Inner:0.#} m thick where the ground can be lowest (its features reach down to {p.MinHeight:0.#} m); it needs at least {MinCrust} m");
            if (p.InnerRadius < p.CoreRadius + 50)
                throw new MapFileException($"{where}.cavity: the cavity ({p.InnerRadius:0} m across the middle) needs room round its core");
        }
        return p;
    }

    /// <summary>The thinnest a hollow planetoid's crust may be where its features dig deepest (metres).</summary>
    public const float MinCrust = 8;

    /// <summary><c>"landing": { "tonnes": 40, "why": "the crust won't bear more" }</c>: the heaviest ship that may land from space.</summary>
    private static void ParseLanding(Planetoid p, JsonElement e, string where)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{where} should be an object like {{ \"tonnes\": 40 }}");
        foreach (var kv in e.EnumerateObject())
        {
            switch (kv.Name.ToLowerInvariant())
            {
                case "tonnes": p.LandingTonnes = Range(Num(kv.Value, where, "tonnes"), 1, 100000, where, "tonnes"); break;
                case "why":
                    p.LandingWhy = kv.Value.ValueKind == JsonValueKind.String ? kv.Value.GetString()! : "";
                    if (p.LandingWhy.Length is 0 or > 80 || p.LandingWhy.Any(ch => ch is < ' ' or > '~'))
                        throw new MapFileException($"{where}.why should be a short line of plain text (up to 80 characters)");
                    break;
                default:
                    throw new MapFileException($"{where}: no key \"{kv.Name}\" (it takes: tonnes, why)");
            }
        }
        if (p.LandingTonnes <= 0)
            throw new MapFileException($"{where}: needs \"tonnes\"");
    }

    /// <summary><c>"cavity": { "crust": 180, "glow": "#ff8c33", "core": 40 }</c>: a hollow planetoid (PLANETS.md "Hollow planetoids").</summary>
    private static void ParseCavity(Planetoid p, JsonElement e, string where)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{where} should be an object like {{ \"crust\": 180 }}");
        foreach (var kv in e.EnumerateObject())
        {
            switch (kv.Name.ToLowerInvariant())
            {
                case "crust": p.Crust = Range(Num(kv.Value, where, "crust"), 10, 2000, where, "crust"); break;
                case "glow": p.Glow = MapFile.ToColour(kv.Value, ".glow", where); break;
                case "core": p.CoreRadius = (float)Range(Num(kv.Value, where, "core"), 0, 500, where, "core"); break;
                default:
                    throw new MapFileException($"{where}: no key \"{kv.Name}\" (it takes: crust, glow, core)");
            }
        }
        if (p.Crust <= 0)
            throw new MapFileException($"{where}: needs \"crust\"");
    }

    private static TerrainFeature ParseFeature(JsonElement e, string where)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{where}: should be an object like {{ \"type\": \"noise\", ... }}");
        string? type = null;
        foreach (var kv in e.EnumerateObject())
            if (kv.Name.Equals("type", StringComparison.OrdinalIgnoreCase) && kv.Value.ValueKind == JsonValueKind.String)
                type = kv.Value.GetString()!.ToLowerInvariant();
        if (type == null || !Schema.TryGetValue(type, out var schema))
            throw new MapFileException($"{where}: unknown or missing \"type\". Known: {string.Join(", ", Schema.Keys)}");
        where += $" ({type})";
        var f = new TerrainFeature { Type = type };
        foreach (var kv in e.EnumerateObject())
        {
            if (kv.Name.Equals("type", StringComparison.OrdinalIgnoreCase))
                continue;
            var key = schema.Keys.FirstOrDefault(k => k.Equals(kv.Name, StringComparison.OrdinalIgnoreCase))
                      ?? throw new MapFileException($"{where}: no parameter \"{kv.Name}\" (it takes: {string.Join(", ", schema.Keys)})");
            if (key == "path")
            {
                f.Params.Add(new(key, ParsePath(kv.Value, $"{where}.path")));
                continue;
            }
            f.Params.Add(new(key, kv.Value.ValueKind switch
            {
                JsonValueKind.Number => kv.Value.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw new MapFileException($"{where}.{key} should be a number"),
            }));
        }
        foreach (var r in schema.Required)
            if (!f.Has(r))
                throw new MapFileException($"{where}: needs \"{r}\"");
        if (f.Has("lat") && Math.Abs(f.Num("lat", 0)) > 90)
            throw new MapFileException($"{where}: \"lat\" is -90 to 90");
        if (f.Has("radius") && f.Num("radius", 1) <= 0 || f.Has("scale") && f.Num("scale", 1) <= 0)
            throw new MapFileException($"{where}: \"radius\" and \"scale\" are more than 0");
        if (f.Has("octaves") && f.Num("octaves", 1) is < 1 or > 10)
            throw new MapFileException($"{where}: \"octaves\" is 1 to 10");
        if (f.Has("lat") != f.Has("lon") || type is "noise" or "terrace" && f.Has("lat") != f.Has("radius"))
            throw new MapFileException($"{where}: a place is \"lat\", \"lon\" and \"radius\" together");
        if (type == "terrace" && f.Num("step", 1) < 0.5)
            throw new MapFileException($"{where}: \"step\" is at least 0.5");
        if (type == "ridge" && (f.Num("length", 1) <= 0 || f.Num("width", 1) < 4 || f.Num("width", 1) > f.Num("length", 1)))
            throw new MapFileException($"{where}: \"width\" is 4 m to the \"length\"");
        if (type == "crevasses" && (f.Num("width", 8) < 2 || f.Num("length", 90) < f.Num("width", 8) * 2 || f.Num("depth", 25) < 0))
            throw new MapFileException($"{where}: a crack is at least 2 m wide, twice as long as it is wide, and \"depth\" is not below 0");
        if (type == "cave" && (f.Num("radius", 2.6) is < 1.5 or > 6 || f.Num("chamber", 8) is < 0 or > 20 || f.Num("climb", 8) is < -30 or > 30))
            throw new MapFileException($"{where}: a cave's \"radius\" is 1.5 to 6 m, its \"chamber\" 0 to 20 m and its \"climb\" -30 to 30 degrees");
        if (type == "karst" && (f.Num("width", 28) < 4 || f.Num("height", 95) < 0 || f.Num("spacing", 130) <= 0))
            throw new MapFileException($"{where}: a karst tower is at least 4 m in radius, its \"height\" not below 0 and its \"spacing\" more than 0");
        if (type == "drifts" && f.Num("scale", 6) <= 0.5)
            throw new MapFileException($"{where}: \"scale\" is more than 0.5 m");
        if (type == "rift" && (f.Num("length", 1) <= 0 || f.Num("width", 1) < 4 || f.Num("width", 1) > f.Num("length", 1)))
            throw new MapFileException($"{where}: \"width\" is 4 m to the \"length\"");
        if (type == "rift" && (f.Has("steps") && f.Num("steps", 0) < 2 || f.Num("fall", 0) is < 0 or > 200 || f.Num("sides", 0) is < 0 or > MaxRiftSides || f.Num("sideLength", 1) <= 0
                                || f.Num("sideLength", 1) > f.Num("length", 1) * 0.5))
            throw new MapFileException($"{where}: \"steps\" is at least 2 m, \"fall\" 0 to 200 m a km, \"sides\" 0 to {MaxRiftSides} and \"sideLength\" more than 0 and at most half the length");
        if (type == "rift" && f.Has("fall") && f.Num("depth", 1) <= 0)
            throw new MapFileException($"{where}: a level floor (\"fall\") needs a \"depth\" more than 0");
        if (type == "escarpment" && (f.Num("height", 100) is < 5 or > 1000 || f.Num("radius", 1) < 50 || f.Has("wall") && f.Num("wall", 10) < 1
                                     || f.Get("open") is true && f.Num("length", 0) < f.Num("radius", 1)))
            throw new MapFileException($"{where}: an escarpment is 5 to 1000 m high, its \"radius\" at least 50 m, its \"wall\" at least 1 m, and an open one's \"length\" at least its radius");
        if (type == "hummocks" && (f.Num("width", 55) < 4 || f.Num("height", 16) < 0 || f.Num("spacing", 150) <= 0 || f.Num("stretch", 1) is < 1 or > 8))
            throw new MapFileException($"{where}: a knoll is at least 4 m in radius, its \"height\" not below 0, its \"spacing\" more than 0 and its \"stretch\" 1 to 8");
        if (type == "outcrops" && (f.Num("width", 6) is < 1.5 or > 80 || f.Num("height", 3) is < 0 or > 60 || f.Num("spacing", 40) <= 0 || f.Num("stretch", 1.8) is < 1 or > 4))
            throw new MapFileException($"{where}: an outcrop is 1.5 to 80 m in radius, 0 to 60 m high, its \"spacing\" more than 0 and its \"stretch\" 1 to 4");
        if (type == "river" && (f.Num("width", 10) is < 2 or > 400 || f.Num("mouth", f.Num("width", 10)) < f.Num("width", 10) || f.Num("mouth", 0) > 600
                                || f.Num("depth", 1) is < 0.2 or > 40 || f.Num("drop", 2.5) is < 0 or > 30 || f.Has("bank") && f.Num("bank", 10) is < 2 or > 400
                                || f.Num("fall", 0.5) is < 0 or > 50 || f.Num("length", 20000) is < 100 or > MaxRiverLength || f.Num("wander", 0) < 0
                                || f.Has("meander") && f.Num("meander", 100) < 30 || f.Num("bends", 0) is < 0 or > 3000 || f.Has("bendLength") && f.Num("bendLength", 100) < 60
                                || f.Num("zigzag", 0) is < 0 or > 1 || f.Num("rough", 0.3) is < 0 or > 0.8 || f.Num("forest", 150) is < 0 or > 2000
                                || f.Has("toLat") != f.Has("toLon") || Math.Abs(f.Num("toLat", 0)) > 90 || f.Num("steer", 14) is < 0 or > 200))
            throw new MapFileException($"{where}: a river is 2 to 400 m wide, its \"mouth\" no narrower and at most 600 m, its \"depth\" 0.2 to 40 m, \"drop\" 0 to 30 m, \"bank\" 2 to 400 m, "
                                       + $"\"fall\" 0 to 50 m a km, \"length\" 100 to {MaxRiverLength} m, \"wander\" not below 0, \"meander\" at least 30 m, \"bends\" 0 to 3000 m, \"bendLength\" at least 60 m, \"zigzag\" 0 to 1, \"rough\" 0 to 0.8, \"forest\" 0 to 2000 m, \"steer\" 0 to 200 m, and \"toLat\" and \"toLon\" together");
        if (type == "field" && (f.Num("length", 1) < 10 || f.Num("width", 1) < 10 || f.Num("width", 1) > f.Num("length", 1) || f.Has("step") && f.Num("step", 0) is not 0 and (< 0.5 or > 10)
                                || f.Num("cut", 6) is < 0 or > 40 || f.Num("crop", 0) is < 0 or > MaxCrop || f.Num("edge", 25) is < 1 or > 500))
            throw new MapFileException($"{where}: a field is at least 10 m across and no wider than it is long, its \"step\" 0 or 0.5 to 10 m, \"cut\" 0 to 40 m, \"crop\" 0 to {MaxCrop} and \"edge\" 1 to 500 m");
        if (type == "gullies" && (f.Num("depth", 12) < 0 || f.Num("spacing", 90) < 10 || f.Num("stretch", 4) is < 1 or > 20 || f.Num("inner", 0) >= f.Num("radius", 1)))
            throw new MapFileException($"{where}: gullies are not below 0 deep, at least 10 m apart, \"stretch\" 1 to 20, and \"inner\" less than the radius");
        return f;
    }

    /// <summary>A river's <c>path</c>: a list of [lat, lon] points after its source.</summary>
    private static double[][] ParsePath(JsonElement e, string where)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() is < 1 or > 256)
            throw new MapFileException($"{where}: should be a list of 1 to 256 points like [[10, 20], [11, 21]]");
        var pts = new List<double[]>();
        foreach (var q in e.EnumerateArray())
        {
            if (q.ValueKind != JsonValueKind.Array || q.GetArrayLength() != 2 || q[0].ValueKind != JsonValueKind.Number || q[1].ValueKind != JsonValueKind.Number)
                throw new MapFileException($"{where}: each point is [lat, lon]");
            if (Math.Abs(q[0].GetDouble()) > 90)
                throw new MapFileException($"{where}: \"lat\" is -90 to 90");
            pts.Add([q[0].GetDouble(), q[1].GetDouble()]);
        }
        return pts.ToArray();
    }

    private static double Num(JsonElement e, string where, string key) =>
        e.ValueKind == JsonValueKind.Number ? e.GetDouble() : throw new MapFileException($"{where}.{key} should be a number");

    private static double Range(double v, double lo, double hi, string where, string key) =>
        v >= lo && v <= hi ? v : throw new MapFileException($"{where}.{key} is {lo} to {hi}, got {v}");

    /// <summary>The "planetoid" object as map-file JSON (reads back to the same planetoid).</summary>
    public string ToJson(string indent)
    {
        var i2 = indent + "  ";
        var cell = Radius * Math.PI / 2 / N;
        return "{\n"
               + $"{i2}\"radius\": {Radius.ToString("R", System.Globalization.CultureInfo.InvariantCulture)},\n"
               + $"{i2}\"cell\": {cell.ToString("R", System.Globalization.CultureInfo.InvariantCulture)},\n"
               + $"{i2}\"strength\": {Strength.ToString("R", System.Globalization.CultureInfo.InvariantCulture)},\n"
               + (Base != 0 ? $"{i2}\"base\": {Base.ToString("R", System.Globalization.CultureInfo.InvariantCulture)},\n" : "")
               + $"{i2}\"surface\": {TerrainSpec.SurfaceJson(Surface)},\n"
               + (BiomesJson != null ? $"{i2}\"biomes\": {BiomesJson},\n" : "")
               + PlacesJson(i2)
               + (Crust > 0 ? $"{i2}\"cavity\": {{ \"crust\": {Js(Crust)}, \"glow\": [{Js(Glow.X)}, {Js(Glow.Y)}, {Js(Glow.Z)}], \"core\": {Js(CoreRadius)} }},\n" : "")
               + TerrainSpec.FeaturesJson(Features, i2) + $"\n{indent}}}";

        static string Js(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Fingerprint data: every input the ground is made from.</summary>
    public void Mix(Action<float> mix)
    {
        mix((float)Radius);
        mix(N);
        mix((float)Base);
        mix(Strength);
        foreach (var f in Features)
        {
            mix(f.Type.Length);
            foreach (var ch in f.Type)
                mix(ch);
            foreach (var kv in f.Params)
                if (kv.Value is double[][] pts)
                    foreach (var q in pts)
                        foreach (var c in q)
                            mix((float)c);
                else
                    mix(kv.Value is double d ? (float)d : kv.Value is true ? 1 : 0);
        }
        var s = Surface;
        foreach (var v in new[] { s.Grass, s.Dirt, s.Rock, s.Sand, s.Snow })
        {
            mix(v.X); mix(v.Y); mix(v.Z);
        }
        mix((float)s.DirtSlope);
        mix((float)s.RockSlope);
        mix((float)(s.SandBelow ?? -1e6));
        mix((float)(s.SnowAbove ?? 1e6));
        foreach (var v in new[] { s.Sea, s.SeaDeep, s.SeaShore, s.SeaBed }) // (worlds without sea colours keep the fingerprint they had)
            if (v is { } c)
            {
                mix(c.X); mix(c.Y); mix(c.Z);
            }
        Biomes?.Mix(mix); // (worlds without biomes keep the fingerprint they had)
        if (Crust > 0) // (solid planetoids keep the fingerprint they had)
        {
            mix((float)Crust);
            mix(CoreRadius);
            mix(Glow.X); mix(Glow.Y); mix(Glow.Z);
        }
    }
}
