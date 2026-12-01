using System.Numerics;

namespace CallOfSlop;

/// <summary>The kinds of plant a map's "foliage" section can place (see Maps/README.md, "Foliage").</summary>
public enum FoliageType : byte
{
    Grass, // knee-high blade clumps
    Bush, // round leafy blobs, waist to chest high
    Shrub, // spiky fern-like fronds, knee to waist high
    Tree, // broadleaf tree: solid trunk + leafy canopy
    Pine, // conifer: solid trunk + stacked cones
    Trunk, // a drawn trunk for trees with no solid box (a Sandbox world's forests: ResourceField.cs); not placed by map files
    Stump, // what a felled tree of those forests leaves (a low cut trunk, not solid); not placed by map files
    Outcrop, // a rock showing an underground deposit (a Sandbox world's veins: ResourceOutcrops.cs); not placed by map files
    // (2026-11-22, planet biomes: docs/planets/BIOMES.md. New kinds go on the end.)
    Birch, // a tall thin broadleaf with a narrow, high canopy (its pale trunk is a Trunk instance)
    Spruce, // a narrow, very tall conifer: many short tiers down to the ground
    ScotsPine, // a long bare trunk with a flat, broken crown at the top
    Heather, // a low woody cushion, ankle to knee high
    Reed, // a stand of tall thin stems (wet ground)
    Bracken, // a waist-high fern with broad flat fronds
    Boulder, // a loose rock lying on the ground (no deposit under it)
    Scree, // a scatter of small flat stones
    Stem, // a planet tree's thin trunk, 1 unit tall (PlanetFlora.cs); not placed by map files
    // (2026-11-23, Sean: "monolith terrain pieces, big pillars, arches". Planets only, solid: PlanetFlora.MonolithBoxes.)
    Pillar, // a stack of rock blocks about 23 m tall at scale 1
    Arch, // two rock legs and a lintel, about 20 m across and 16 m high
    Needle, // a thin tapering rock spire about 24 m tall
    Tor, // a squat pile of weathered slabs about 9 m high
    // (2026-11-23, Sean: "improve far-off tree rendering ... so they don't pop in". Planets only: FoliageRendererPlanet.cs.)
    FarBroadleaf, // one in nine broadleaves and birches beyond the trees' reach, as a wide low lump standing for its neighbours
    FarConifer, // the same for the pines and spruces: a wide low-sided cone
    // (2026-11-29, Karl: a jungle world, Tangle. Planets and flat maps.)
    Palm, // a tall bare stem with a crown of long drooping fronds at the top
    // (2026-12-01, Tangle look step 6: ground dressing. Planets and flat maps; not solid, like boulders.)
    Log, // a fallen trunk lying on the ground, 1 unit long, with its torn root plate up at one end and two broken branches
    MossyStones, // a low cluster of four weathered stones about 1 unit across
    // (2026-12-01, the Tangle redesign: faceted crowns and new kinds. Planets and flat maps.)
    Emergent, // a jungle giant: buttressed stem, forked limbs and tiers of flat umbrella pads
    Acacia, // a flat-topped umbrella tree on a leaning forked stem (savanna, highland)
    GiantFern, // a wide fan of big arched fronds, chest to head high (jungle understory)
    Understory, // a small pagoda tree under the canopy: a short stem and three tiers of flat leaf pads
    // (2026-12-01, Tangle terrain variety, plants and rocks: /mnt/project-files/tangle-terrain/BRIEFS.md section 3.)
    Bamboo, // a grove clump of tall jointed culms arching out at the top, with feathery leaf sprays (not solid)
    TreeFern, // a slim stem with a wide crown of long fronds and a skirt of dead ones hanging under it (cloud forest)
    Mangrove, // a low broad crown over a cage of arching stilt roots (coasts and river mouths; may stand in shallow water)
    Snag, // a dead tree: a bare grey stem, its top broken off, a few bare limbs (swamps)
    TermiteMound, // a knobbly earth spire with smaller turrets round it, 1 unit tall (savanna; not solid)
    Flowers, // a low carpet of leaves and flower heads about half a metre across
    // (2026-12-01, Tangle terrain variety, fields: BRIEFS.md section 5. Crops planted in rows in a field feature; looks only.)
    Rice, // a clump of upright rice blades with nodding gold-green heads, knee high (paddy terraces)
    Banana, // a banana plant 1 unit tall (its scale is its height): a soft pseudostem with a crown of big torn paddle leaves (not solid)
    TeaBush, // a clipped tea bush about a metre high and wide, flat-topped, planted in hedges
    Maize, // a maize stalk about 2.2 m tall at scale 1: strap leaves up its length and a tassel on top
}

/// <summary>Foliage detail setting (Settings > Video). Off draws nothing (trunks still show as plain boxes).</summary>
public enum FoliageQuality : byte
{
    Off,
    Low,
    Medium,
    High,
}

/// <summary>One placed plant. Deterministic: the same map file gives the same list on every PC.</summary>
public readonly record struct FoliageInstance(FoliageType Type, Vector3 Position, float Scale, float Yaw01, float Rand, Vector3 Color)
{
    /// <summary>For trees: the trunk's collision box (Scale is the tree height in metres).</summary>
    public Box TrunkBox => Foliage.TrunkBox(Type, Position, Scale);
}

/// <summary>The area a scatter region covers.</summary>
public enum FoliageAreaKind : byte
{
    Rect,
    Circle,
    Polygon,
}

/// <summary>A rectangle (x0, z0, x1, z1), a circle (x, z, r) or a polygon of (x, z) points.</summary>
public sealed record FoliageArea(FoliageAreaKind Kind, float[] Values)
{
    public bool Contains(float x, float z)
    {
        var v = Values;
        switch (Kind)
        {
            case FoliageAreaKind.Rect:
                return x >= MathF.Min(v[0], v[2]) && x <= MathF.Max(v[0], v[2]) && z >= MathF.Min(v[1], v[3]) && z <= MathF.Max(v[1], v[3]);
            case FoliageAreaKind.Circle:
            {
                float dx = x - v[0], dz = z - v[1];
                return dx * dx + dz * dz <= v[2] * v[2];
            }
            default:
            {
                // Even-odd rule (only + - * / and comparisons, so it's bit-identical everywhere).
                var inside = false;
                var n = v.Length / 2;
                for (int i = 0, j = n - 1; i < n; j = i++)
                {
                    float xi = v[i * 2], zi = v[i * 2 + 1], xj = v[j * 2], zj = v[j * 2 + 1];
                    if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi)
                        inside = !inside;
                }
                return inside;
            }
        }
    }

    /// <summary>Bounding rectangle (minX, minZ, maxX, maxZ).</summary>
    public (float X0, float Z0, float X1, float Z1) Bounds
    {
        get
        {
            var v = Values;
            if (Kind == FoliageAreaKind.Rect)
                return (MathF.Min(v[0], v[2]), MathF.Min(v[1], v[3]), MathF.Max(v[0], v[2]), MathF.Max(v[1], v[3]));
            if (Kind == FoliageAreaKind.Circle)
                return (v[0] - v[2], v[1] - v[2], v[0] + v[2], v[1] + v[2]);
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            for (var i = 0; i + 1 < v.Length; i += 2)
            {
                x0 = MathF.Min(x0, v[i]);
                x1 = MathF.Max(x1, v[i]);
                z0 = MathF.Min(z0, v[i + 1]);
                z1 = MathF.Max(z1, v[i + 1]);
            }
            return (x0, z0, x1, z1);
        }
    }

    public bool Equals(FoliageArea? other) => other != null && Kind == other.Kind && Values.AsSpan().SequenceEqual(other.Values);

    public override int GetHashCode() => HashCode.Combine(Kind, Values.Length);
}

/// <summary>A scatter region: plants of one type spread over an area at a given density.</summary>
public sealed class FoliageRegion
{
    public FoliageType Type;

    /// <summary>Plants per square metre (at High quality; lower settings draw a subset).</summary>
    public float Density;

    public required FoliageArea Area;
    public int Seed;

    /// <summary>Size range: a scale multiplier, or for trees the height in metres.</summary>
    public float SizeMin, SizeMax;

    public Vector3? Color;
    public bool AvoidSolid = true;
    public bool AvoidPaths = true;

    /// <summary>0 = even cover, 1 = strongly clumped into patches.</summary>
    public float Patchiness;
}

/// <summary>A single hand-placed plant.</summary>
public sealed record FoliageItem(FoliageType Type, float X, float Z, float Size, Vector3? Color);

/// <summary>
/// A path (polyline of x, z points) that scatter regions keep clear. <paramref name="Density"/> is how much of the normal
/// density still grows on it (0 = nothing, an intact road; 0.1 = busted pavement with the odd tuft).
/// </summary>
public sealed record FoliagePath(float[] Points, float Width, float Density = 0f);

/// <summary>
/// An explicit foliage zone (FoliageNoGo.cs): an "exclude" area where scattered plants grow at <see cref="Density"/> of
/// normal (0 = none), or an "include" area where the automatic indoor and pavement rules are switched off (a courtyard
/// garden; with <see cref="OnTop"/> plants sit on the roof or box surface there, a rooftop planter). The shape uses the
/// boundary shape code (<see cref="MapBoundary"/>): rect, circle, ellipse, polygon or smooth.
/// </summary>
public sealed class FoliageZone
{
    public required BoundarySpec Shape;

    /// <summary>The built outline (point-in-shape).</summary>
    public required MapBoundary Outline;

    /// <summary>Exclude zones: fraction of the normal density that still grows (0 to 1).</summary>
    public float Density;

    /// <summary>Include zones: plants sit on top of whatever is there (roof, box, mesh) instead of on the ground.</summary>
    public bool OnTop;

    public bool Contains(float x, float z) =>
        x >= Outline.Min.X && x <= Outline.Max.X && z >= Outline.Min.Y && z <= Outline.Max.Y && Outline.Contains(x, z);
}

/// <summary>A map's "foliage" section, as written in the map file.</summary>
public sealed class FoliageSpec
{
    public int Seed;
    public readonly List<FoliagePath> Paths = new();
    public readonly List<FoliageRegion> Regions = new();
    public readonly List<FoliageItem> Items = new();

    /// <summary>The automatic no-go rules (indoors, under roofs, inside geometry, pavement). Default on; "auto": false turns them off.</summary>
    public bool Auto = true;

    /// <summary>No-go (or thinned) areas, see <see cref="FoliageZone"/>.</summary>
    public readonly List<FoliageZone> Exclude = new();

    /// <summary>Areas where the automatic rules don't apply.</summary>
    public readonly List<FoliageZone> Include = new();

    /// <summary>Per-surface allowances that replace the built-in ones (<see cref="Foliage.SurfaceDefaults"/>), by name.</summary>
    public readonly SortedDictionary<string, float> Surfaces = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Foliage placement: turns a map's <see cref="FoliageSpec"/> into a fixed list of <see cref="FoliageInstance"/>s.
/// Only tree trunks are solid (they become boxes in <see cref="Map.Solid"/>); grass, bushes, shrubs and canopies
/// are purely cosmetic. Placement uses its own integer hash RNG and only exactly-rounded float maths (+ - * /),
/// so the result is bit-identical on every PC (trunk boxes have to match for collision and multiplayer).
/// </summary>
public static class Foliage
{
    /// <summary>Most plants one map may have (about 14 MB of GPU instance data); the rest are dropped with a warning.</summary>
    public const int MaxInstances = 400_000;

    /// <summary>Highest density a region may ask for (plants per square metre).</summary>
    public const float MaxDensity = 20f;

    public static readonly Vector3 GrassGreen = new(0.36f, 0.52f, 0.21f);
    public static readonly Vector3 BushGreen = new(0.24f, 0.42f, 0.17f);
    public static readonly Vector3 ShrubGreen = new(0.31f, 0.47f, 0.20f);
    public static readonly Vector3 PineGreen = new(0.17f, 0.35f, 0.19f);

    public static bool IsTree(FoliageType t) => t is FoliageType.Tree or FoliageType.Pine or FoliageType.Birch or FoliageType.Spruce or FoliageType.ScotsPine or FoliageType.Palm
        or FoliageType.Emergent or FoliageType.Acacia or FoliageType.Understory or FoliageType.TreeFern or FoliageType.Mangrove or FoliageType.Snag;

    /// <summary>Types only a world's resource field draws: map files can't place them.</summary>
    public static bool IsGenerated(FoliageType t) => t is FoliageType.Trunk or FoliageType.Stump or FoliageType.Outcrop or FoliageType.Stem or FoliageType.FarBroadleaf or FoliageType.FarConifer || IsMonolith(t);

    /// <summary>A planet's big standing rock (PlanetFlora.MonolithBoxes): solid, drawn even at foliage quality Off.</summary>
    public static bool IsMonolith(FoliageType t) => t is FoliageType.Pillar or FoliageType.Arch or FoliageType.Needle or FoliageType.Tor;

    /// <summary>
    /// Built-in foliage allowance per surface (fraction of the normal density that may grow there, 0 to 1). Box and mesh
    /// surfaces go by their texture material (<see cref="Material"/>), terrain by its surface type, "Ground" is a flat map's
    /// ground slab and "Plain" an untextured mesh or a model. Paved and built surfaces default to 0, earth and grass to 1.
    /// A map's "surfaces" table overrides any of them (e.g. "Concrete": 0.1 for cracked concrete).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, float> SurfaceDefaults = new SortedDictionary<string, float>(StringComparer.OrdinalIgnoreCase)
    {
        ["Concrete"] = 0f,
        ["Tiles"] = 0f,
        ["Brick"] = 0f,
        ["Wood"] = 0f,
        ["Metal"] = 0f,
        ["Grid"] = 0f,
        ["Plain"] = 0f,
        ["Dirt"] = 1f,
        ["Ground"] = 1f,
        ["Grass"] = 1f,
        ["Rock"] = 1f,
        ["Sand"] = 1f,
    };

    /// <summary>
    /// How much of an allowance a plant type uses: on partly allowed ground (busted pavement) tufts of grass and small
    /// shrubs come through the cracks, bushes half as often, trees never (unless the ground is fully allowed).
    /// </summary>
    public static float AllowanceFactor(FoliageType t) => t switch
    {
        FoliageType.Grass or FoliageType.Shrub or FoliageType.Heather or FoliageType.Reed or FoliageType.Bracken or FoliageType.Scree or FoliageType.Flowers or FoliageType.Rice => 1f,
        FoliageType.Bush or FoliageType.GiantFern or FoliageType.TeaBush or FoliageType.Maize => 0.5f,
        _ => 0f,
    };

    public static Vector3 DefaultColor(FoliageType t) => t switch
    {
        FoliageType.Grass => GrassGreen,
        FoliageType.Bush => BushGreen,
        FoliageType.Shrub => ShrubGreen,
        FoliageType.Pine or FoliageType.Spruce or FoliageType.ScotsPine => PineGreen,
        FoliageType.Heather => new Vector3(0.42f, 0.27f, 0.36f),
        FoliageType.Reed => new Vector3(0.5f, 0.52f, 0.3f),
        FoliageType.Bracken => new Vector3(0.38f, 0.5f, 0.2f),
        FoliageType.GiantFern => new Vector3(0.22f, 0.42f, 0.15f),
        FoliageType.Boulder or FoliageType.Scree => new Vector3(0.45f, 0.44f, 0.42f),
        FoliageType.Log => new Vector3(0.3f, 0.27f, 0.2f),
        FoliageType.MossyStones => new Vector3(0.38f, 0.42f, 0.33f),
        FoliageType.Pillar or FoliageType.Arch or FoliageType.Needle or FoliageType.Tor => new Vector3(0.48f, 0.46f, 0.43f),
        FoliageType.Bamboo => new Vector3(0.42f, 0.52f, 0.2f),
        FoliageType.Snag => new Vector3(0.5f, 0.47f, 0.42f),
        FoliageType.TermiteMound => new Vector3(0.58f, 0.4f, 0.26f),
        FoliageType.Flowers => new Vector3(0.72f, 0.3f, 0.52f),
        FoliageType.Rice => new Vector3(0.5f, 0.6f, 0.22f),
        FoliageType.Banana => new Vector3(0.32f, 0.52f, 0.18f),
        FoliageType.TeaBush => new Vector3(0.2f, 0.38f, 0.14f),
        FoliageType.Maize => new Vector3(0.4f, 0.52f, 0.2f),
        _ => Map.Leaf,
    };

    /// <summary>Default size range: scale for small plants, height in metres for trees.</summary>
    public static (float Min, float Max) DefaultSize(FoliageType t) => t switch
    {
        FoliageType.Tree => (5f, 8f),
        FoliageType.Pine => (6f, 10f),
        FoliageType.Birch => (8f, 14f),
        FoliageType.Spruce => (12f, 22f),
        FoliageType.ScotsPine => (10f, 18f),
        FoliageType.Palm => (8f, 16f),
        FoliageType.Emergent => (30f, 48f),
        FoliageType.Acacia => (10f, 20f),
        FoliageType.Understory => (5f, 10f),
        FoliageType.TreeFern => (4f, 8f),
        FoliageType.Mangrove => (5f, 10f),
        FoliageType.Snag => (6f, 14f),
        FoliageType.Bamboo => (7f, 13f),
        FoliageType.Banana => (3f, 6f),
        FoliageType.TermiteMound => (1.5f, 4f),
        FoliageType.GiantFern => (1.3f, 2.2f),
        FoliageType.Boulder => (0.3f, 1.8f),
        FoliageType.Log => (5f, 11f),
        FoliageType.MossyStones => (0.8f, 1.8f),
        FoliageType.Pillar or FoliageType.Arch or FoliageType.Needle or FoliageType.Tor => (0.7f, 1.6f),
        _ => (0.8f, 1.25f),
    };

    public static float DefaultPatchiness(FoliageType t) => t == FoliageType.Grass ? 0.35f : IsTree(t) ? 0f : 0.25f;

    /// <summary>Trunk width (metres) for a tree of height <paramref name="h"/>.</summary>
    public static float TrunkWidth(float h) => Round2(Math.Clamp(0.07f * h + 0.1f, 0.35f, 0.9f));

    /// <summary>Trunk height: up into the canopy, so the box ends where the leaves hide it.</summary>
    public static float TrunkHeight(FoliageType t, float h) => Round2(h * t switch
    {
        FoliageType.Pine or FoliageType.Spruce => 0.5f,
        FoliageType.ScotsPine or FoliageType.Palm => 0.8f,
        FoliageType.Emergent => 0.7f,
        FoliageType.Acacia => 0.58f,
        FoliageType.Understory => 0.42f,
        FoliageType.TreeFern => 0.85f,
        FoliageType.Mangrove => 0.5f,
        FoliageType.Snag => 0.78f,
        _ => 0.62f,
    });

    public static Box TrunkBox(FoliageType t, Vector3 pos, float h)
    {
        var w = TrunkWidth(h);
        var th = TrunkHeight(t, h);
        const float sink = 0.1f; // a little into the ground, so slopes don't leave a gap under it
        return new Box(new Vector3(pos.X, pos.Y + (th - sink) / 2, pos.Z), new Vector3(w / 2, (th + sink) / 2, w / 2));
    }

    private static float Round2(float f) => MathF.Round(f * 100f) / 100f;

    // ---- Quality ---------------------------------------------------------------------------------

    /// <summary>Fraction of a type's plants kept at a quality level (applied at build time, a nested subset).</summary>
    public static float DensityFor(FoliageType t, FoliageQuality q)
    {
        if (q == FoliageQuality.Off)
            return 0f;
        if (IsTree(t) || IsGenerated(t))
            return 1f; // trunks are solid: every tree is always drawn (and outcrops are how players find veins)
        return t switch
        {
            FoliageType.Grass => q switch { FoliageQuality.Low => 0.4f, FoliageQuality.Medium => 0.7f, _ => 1f },
            FoliageType.Shrub or FoliageType.Heather or FoliageType.Reed or FoliageType.Scree or FoliageType.Flowers or FoliageType.Rice => q switch { FoliageQuality.Low => 0.6f, FoliageQuality.Medium => 0.85f, _ => 1f },
            _ => q switch { FoliageQuality.Low => 0.7f, _ => 1f },
        };
    }

    // Per quality (Low, Medium, High), in metres.
    private static readonly float[] FadeGrass = [22f, 38f, 60f], FadeShrub = [45f, 70f, 110f], FadeBush = [60f, 95f, 150f];
    private static readonly float[] LodGrass = [10f, 16f, 25f], LodShrub = [20f, 30f, 45f], LodBush = [25f, 40f, 60f], LodTree = [40f, 60f, 90f];

    /// <summary>Trees never thin out with distance (their trunks are solid boxes that are always drawn).</summary>
    public const float NoFade = 1e6f;

    /// <summary>
    /// Distance (metres) at which a type has completely thinned out; it starts thinning at <see cref="FadeStartFraction"/>
    /// of this. Each plant gets its own cutoff in between and fades out with a dither, so nothing pops.
    /// </summary>
    public static float FadeDistance(FoliageType t, FoliageQuality q)
    {
        var i = Math.Clamp((int)q - 1, 0, 2);
        return t switch
        {
            FoliageType.Grass => FadeGrass[i],
            FoliageType.Shrub => FadeShrub[i],
            FoliageType.Bush or FoliageType.Bracken or FoliageType.Log or FoliageType.MossyStones or FoliageType.GiantFern or FoliageType.TeaBush or FoliageType.Maize => FadeBush[i],
            FoliageType.Heather or FoliageType.Reed or FoliageType.Scree or FoliageType.Flowers or FoliageType.Rice => FadeShrub[i],
            _ => NoFade,
        };
    }

    /// <summary>Where distance thinning starts, as a fraction of <see cref="FadeDistance"/>.</summary>
    public const float FadeStartFraction = 0.45f;

    /// <summary>Beyond this distance a type is drawn with its low-detail mesh.</summary>
    public static float LodDistance(FoliageType t, FoliageQuality q)
    {
        var i = Math.Clamp((int)q - 1, 0, 2);
        return t switch
        {
            FoliageType.Grass => LodGrass[i],
            FoliageType.Shrub => LodShrub[i],
            FoliageType.Bush or FoliageType.Bracken or FoliageType.Log or FoliageType.MossyStones or FoliageType.GiantFern or FoliageType.TeaBush or FoliageType.Maize => LodBush[i],
            FoliageType.Heather or FoliageType.Reed or FoliageType.Scree or FoliageType.Flowers or FoliageType.Rice => LodShrub[i],
            _ => LodTree[i],
        };
    }

    /// <summary>Does this instance survive the quality filter?</summary>
    public static bool Kept(in FoliageInstance f, FoliageQuality q) => f.Rand < DensityFor(f.Type, q);

    /// <summary>How many plants of each type a quality level keeps (what the renderer uploads).</summary>
    public static int[] CountFor(IReadOnlyList<FoliageInstance> all, FoliageQuality q)
    {
        var counts = new int[FoliageMeshes.TypeCount];
        foreach (var f in all)
            if (Kept(f, q))
                counts[(int)f.Type]++;
        return counts;
    }

    // ---- Deterministic random numbers --------------------------------------------------------------

    public static uint Hash(uint a)
    {
        a ^= a >> 16;
        a *= 0x7feb352du;
        a ^= a >> 15;
        a *= 0x846ca68bu;
        a ^= a >> 16;
        return a;
    }

    /// <summary>A tiny deterministic generator (one per grid cell, so editing one spot doesn't reshuffle the rest).</summary>
    public struct Rng(uint seed)
    {
        private uint _s = Hash(seed ^ 0x9e3779b9u) | 1u;

        public uint NextU()
        {
            _s ^= _s << 13;
            _s ^= _s >> 17;
            _s ^= _s << 5;
            return _s;
        }

        /// <summary>[0, 1) with 24 bits, exact in float.</summary>
        public float Next() => (NextU() >> 8) * (1f / 16777216f);
    }

    /// <summary>Smooth value noise in [0, 1] on a 7 m lattice (for patchy cover).</summary>
    public static float Noise(float x, float z, uint seed)
    {
        const float cell = 7f;
        float gx = x / cell, gz = z / cell;
        float fx = MathF.Floor(gx), fz = MathF.Floor(gz);
        int ix = (int)fx, iz = (int)fz;
        float tx = gx - fx, tz = gz - fz;
        tx = tx * tx * (3f - 2f * tx);
        tz = tz * tz * (3f - 2f * tz);
        float Corner(int cx, int cz) => (Hash(seed ^ Hash((uint)cx * 73856093u ^ (uint)cz * 19349663u)) >> 8) * (1f / 16777216f);
        float a = Corner(ix, iz), b = Corner(ix + 1, iz), c = Corner(ix, iz + 1), d = Corner(ix + 1, iz + 1);
        float top = a + (b - a) * tx, bottom = c + (d - c) * tx;
        return top + (bottom - top) * tz;
    }
}

public sealed partial class Map
{
    /// <summary>The map file's "foliage" section (null: none).</summary>
    public FoliageSpec? FoliageSection;

    /// <summary>Every plant on the map at full (High) density, in a fixed order. Empty without foliage.</summary>
    public FoliageInstance[] FoliageInstances = [];

    /// <summary>Tree trunk boxes are <see cref="Solid"/>[TrunkStart .. TrunkStart + TrunkCount).</summary>
    public int TrunkStart = -1;

    public int TrunkCount;

    /// <summary>Is <see cref="Solid"/>[i] a foliage tree trunk?</summary>
    public bool IsTrunk(int i) => TrunkCount > 0 && i >= TrunkStart && i < TrunkStart + TrunkCount;

    /// <summary>
    /// Ground height under (x, z) for foliage placement. Everything that sits on the ground goes through here:
    /// the terrain on terrain maps, y = 0 on flat ones (so their plants and fingerprints don't change).
    /// </summary>
    private float FoliageGround(float x, float z) => GroundHeight(x, z);

    /// <summary>
    /// Places the plants described by <see cref="Foliage"/> (after the ops have built the map, so they can keep out
    /// of buildings) and adds a solid box for every tree trunk. Called by the map loader; deterministic.
    /// </summary>
    public void PlantFoliage()
    {
        var spec = FoliageSection;
        if (spec == null)
            return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var list = new List<FoliageInstance>();
        var trunks = new List<Box>();
        var grid = new BoxGrid(Solid);
        var stats = new FoliageNoGoStats();
        FoliageStats = stats;
        // The no-go rules' query world is built before any trunk exists, so trees never count as roofs.
        var nogo = LegacyFoliage || spec.Regions.Count == 0 ? null : new FoliageNoGo(this, spec, stats);

        // Hand-placed plants first: they always appear, and scattered trees keep out of their way.
        var itemIndex = 0;
        foreach (var it in spec.Items)
        {
            var rng = new Foliage.Rng((uint)spec.Seed * 2654435761u ^ (uint)itemIndex++ * 40503u ^ 0x51ed27u);
            if (HasTerrainVoids && IsTerrainHole(it.X, it.Z))
            {
                Console.WriteLine($"Map '{Name}': a hand-placed {it.Type} at ({it.X:0.#}, {it.Z:0.#}) is over a terrain hole and is left out");
                continue;
            }
            var y = FoliageGround(it.X, it.Z);
            var yaw = rng.Next();
            var tint = 0.92f + rng.Next() * 0.16f;
            rng.Next(); // reserved
            var inst = new FoliageInstance(it.Type, new Vector3(it.X, y, it.Z), it.Size, yaw, 0f, (it.Color ?? Foliage.DefaultColor(it.Type)) * tint);
            list.Add(inst);
            if (Foliage.IsTree(it.Type))
            {
                var b = inst.TrunkBox;
                trunks.Add(b);
                grid.Add(b);
            }
        }

        for (var r = 0; r < spec.Regions.Count; r++)
            Scatter(spec, spec.Regions[r], list, trunks, grid, nogo, stats);

        if (list.Count > Foliage.MaxInstances)
        {
            Console.WriteLine($"Map '{Name}': {list.Count} plants is more than the limit of {Foliage.MaxInstances}; the rest are dropped. Lower some densities.");
            list.RemoveRange(Foliage.MaxInstances, list.Count - Foliage.MaxInstances);
            trunks.Clear();
            foreach (var f in list)
                if (Foliage.IsTree(f.Type))
                    trunks.Add(f.TrunkBox);
        }

        FoliageInstances = list.ToArray();
        ResetFoliageCover(); // bot sight cover is built from these (FoliageCover.cs)
        FoliageHash = HashFoliage(FoliageInstances);
        AddTrunkColliders(trunks);
        stats.PlantMs = clock.Elapsed.TotalMilliseconds;
        if (nogo != null)
            Console.WriteLine($"Map '{Name}': {FoliageInstances.Length} plants; no-go rules removed {stats}");
    }

    /// <summary>
    /// The one place foliage touches collision: every tree trunk becomes a solid box, so movement, bullets and bot
    /// sight treat it like any other box. (When the game moves to Jolt, this is where trunks become static bodies.)
    /// Trunks go straight into <see cref="Solid"/>, not through Block, which would record them as ops and write them
    /// back out to the file.
    /// </summary>
    private void AddTrunkColliders(List<Box> trunks)
    {
        TrunkStart = Solid.Count;
        TrunkCount = trunks.Count;
        foreach (var b in trunks)
        {
            Solid.Add(b);
            Colors.Add(TrunkBrown);
        }
        _materials = null;
    }

    /// <summary>A fingerprint of every placed plant (0 when there are none), mixed into <see cref="ContentHash"/>.</summary>
    public uint FoliageHash;

    private static uint HashFoliage(FoliageInstance[] all)
    {
        if (all.Length == 0)
            return 0;
        var h = 2166136261u;
        void Mix(uint v)
        {
            for (var i = 0; i < 4; i++)
            {
                h ^= (v >> (i * 8)) & 0xFF;
                h *= 16777619u;
            }
        }
        Mix((uint)all.Length);
        foreach (var f in all)
        {
            Mix((uint)f.Type);
            Mix(BitConverter.SingleToUInt32Bits(f.Position.X));
            Mix(BitConverter.SingleToUInt32Bits(f.Position.Y));
            Mix(BitConverter.SingleToUInt32Bits(f.Position.Z));
            Mix(BitConverter.SingleToUInt32Bits(f.Scale));
            Mix(BitConverter.SingleToUInt32Bits(f.Yaw01));
            Mix(BitConverter.SingleToUInt32Bits(f.Rand));
        }
        return h == 0 ? 1u : h;
    }

    private void Scatter(FoliageSpec spec, FoliageRegion reg, List<FoliageInstance> list, List<Box> trunks, BoxGrid grid, FoliageNoGo? nogo, FoliageNoGoStats stats)
    {
        var density = Math.Clamp(reg.Density, 0f, Foliage.MaxDensity);
        if (density <= 0f)
            return;
        var tree = Foliage.IsTree(reg.Type);
        var cell = 1f / MathF.Sqrt(density);
        var jitter = tree ? 0.7f : 1f; // trees keep at least 30% of a cell apart
        var (bx0, bz0, bx1, bz1) = reg.Area.Bounds;
        bx0 = MathF.Max(bx0, -HalfX);
        bz0 = MathF.Max(bz0, -HalfZ);
        bx1 = MathF.Min(bx1, HalfX);
        bz1 = MathF.Min(bz1, HalfZ);
        if (bx1 <= bx0 || bz1 <= bz0)
            return;
        // Cells are on a world grid (not relative to the region), so moving a region's edge doesn't reshuffle the inside.
        var ix0 = (int)MathF.Floor(bx0 / cell);
        var ix1 = (int)MathF.Floor(bx1 / cell);
        var iz0 = (int)MathF.Floor(bz0 / cell);
        var iz1 = (int)MathF.Floor(bz1 / cell);
        var seed = Foliage.Hash((uint)spec.Seed * 0x9E3779B1u ^ (uint)reg.Seed * 0x85EBCA77u ^ (uint)reg.Type * 0xC2B2AE3Du);
        var color = reg.Color ?? Foliage.DefaultColor(reg.Type);
        var patch = Math.Clamp(reg.Patchiness, 0f, 1f);
        // How far plants keep from walls and boxes, and how high above the ground a box has to reach to count.
        var margin = reg.Type switch { FoliageType.Grass => 0.1f, FoliageType.Shrub => 0.3f, FoliageType.Bush => 0.5f, _ => 1.0f };

        for (var iz = iz0; iz <= iz1; iz++)
        for (var ix = ix0; ix <= ix1; ix++)
        {
            // Always draw the same numbers per cell, whatever gets rejected, so placement is stable under edits.
            var rng = new Foliage.Rng(seed ^ Foliage.Hash((uint)ix * 73856093u ^ (uint)iz * 19349663u));
            var x = (ix + 0.5f + (rng.Next() - 0.5f) * jitter) * cell;
            var z = (iz + 0.5f + (rng.Next() - 0.5f) * jitter) * cell;
            var accept = rng.Next();
            var size = rng.Next();
            var yaw = rng.Next();
            var rand = rng.Next();
            var tint = 0.9f + rng.Next() * 0.2f;
            var hueShift = rng.Next() - 0.5f;
            var thin = rng.Next(); // drawn last, so it changes none of the numbers above (partly allowed ground)

            if (x < bx0 || x > bx1 || z < bz0 || z > bz1 || !reg.Area.Contains(x, z))
                continue;
            if (patch > 0f)
            {
                var n = Foliage.Noise(x, z, seed);
                n = Math.Clamp((n - 0.2f) / 0.6f, 0f, 1f);
                n = n * n * (3f - 2f * n);
                if (accept >= 1f - patch + patch * n)
                    continue;
            }
            if (Boundary != null && !Boundary.Inside(x, z, margin + (tree ? 1f : 0.3f)))
                continue; // only inside the map's outline (MapEdges.cs)
            if (HasTerrainVoids && TerrainHoleNear(x, z, margin + (tree ? 1.5f : 0.4f)))
                continue; // nothing grows over (or hanging over the edge of) a terrain hole
            if (PlacedBuildings.Count > 0 && InsideBuilding(x, z))
            {
                stats.Indoors++;
                continue; // never inside a building, roof or not (MapBuildings.cs)
            }
            // How much of the normal density may grow here (1 = all; busted paths, thinned zones and pavement are less).
            var allow = 1f;
            var why = 0; // what set the allowance: 1 path, 2 exclude zone, 3 surface
            if (reg.AvoidPaths)
            {
                var pd = PathAllowance(spec, x, z, margin);
                if (pd <= 0f)
                    continue;
                if (pd < 1f)
                    (allow, why) = (pd, 1);
            }
            FoliageZone? include = null;
            if (nogo != null)
            {
                foreach (var zone in spec.Exclude)
                    if (zone.Density < allow && zone.Contains(x, z))
                        (allow, why) = (zone.Density, 2);
                if (allow <= 0f)
                {
                    stats.Excluded++;
                    continue;
                }
                foreach (var zone in spec.Include)
                    if (zone.Contains(x, z))
                    {
                        include = zone;
                        break;
                    }
            }
            var g = FoliageGround(x, z);
            var onTop = false;
            if (include is { OnTop: true } && nogo!.TopAt(x, z, g) is { } roof && roof > g + 0.05f)
            {
                g = roof; // a rooftop garden or planter: on the roof, whatever the terrain below does
                onTop = true;
            }
            else if (HasTerrain && GroundNormal(x, z).Y < World.MinWalkNormalY)
                continue; // nothing grows on cliff faces
            var s = reg.SizeMin + (reg.SizeMax - reg.SizeMin) * size;
            var top = tree ? s : 1.6f * s;
            if (reg.AvoidSolid && grid.Blocks(x, z, margin + (tree ? Foliage.TrunkWidth(s) / 2 : 0f), g + 0.05f, g + top))
                continue;
            if (nogo != null && spec.Auto && include == null)
            {
                // Indoors: under a roof, a floor above, a bridge or an awning, or inside a box or mesh. Bushes and shrubs
                // check their footprint's edge too, so they don't poke through a wall or out from under an eave.
                if (nogo.Covered(x, z, g, reg.Type is FoliageType.Bush or FoliageType.Shrub ? margin : 0f))
                {
                    stats.Indoors++;
                    continue;
                }
                var sa = nogo.Allowance(x, z, g, out var surface);
                if (sa < allow)
                {
                    (allow, why) = (sa, 3);
                    if (sa <= 0f)
                    {
                        stats.Surface++;
                        stats.BySurface[surface] = stats.BySurface.GetValueOrDefault(surface) + 1;
                        continue;
                    }
                }
            }
            if (allow < 1f)
            {
                // Partly allowed ground: grass and small shrubs through the cracks, bushes half as often, no trees.
                if (thin >= allow * Foliage.AllowanceFactor(reg.Type))
                {
                    if (why == 1)
                        stats.PathThinned++;
                    else if (why == 2)
                        stats.Excluded++;
                    else
                        stats.Surface++;
                    continue;
                }
                stats.Sparse++;
            }
            if (onTop)
                stats.OnTop++;
            if (tree)
            {
                var near = false;
                foreach (var sp in Spawns)
                {
                    float dx = sp.X - x, dz = sp.Z - z;
                    if (dx * dx + dz * dz < 2.25f) // keep 1.5 m clear of spawn points
                    {
                        near = true;
                        break;
                    }
                }
                if (near)
                    continue;
            }
            // Slight per-plant colour variation: brightness plus a nudge between yellow-green and blue-green.
            var c = color * tint + new Vector3(hueShift * 0.06f, 0f, -hueShift * 0.04f);
            c = Vector3.Clamp(c, Vector3.Zero, Vector3.One);
            var inst = new FoliageInstance(reg.Type, new Vector3(x, g, z), tree ? MathF.Round(s * 100f) / 100f : s, yaw, rand, c);
            if (tree)
            {
                var b = inst.TrunkBox;
                trunks.Add(b);
                grid.Add(b);
            }
            list.Add(inst);
        }
    }

    /// <summary>
    /// The lowest density of the paths (x, z) is on (1 when it's on none). Paths are full no-go (0) unless they say
    /// otherwise; the self-test's "before" pass (<see cref="LegacyFoliage"/>) treats every path as one.
    /// </summary>
    private static float PathAllowance(FoliageSpec spec, float x, float z, float margin)
    {
        var allow = 1f;
        foreach (var p in spec.Paths)
        {
            var d = LegacyFoliage ? 0f : Math.Clamp(p.Density, 0f, 1f);
            if (d < allow && OnPath(p, x, z, margin))
            {
                allow = d;
                if (d <= 0f)
                    break;
            }
        }
        return allow;
    }

    private static bool OnPath(FoliagePath p, float x, float z, float margin)
    {
        var r = p.Width / 2 + margin;
        var r2 = r * r;
        var pts = p.Points;
        for (var i = 0; i + 3 < pts.Length; i += 2)
        {
            float ax = pts[i], az = pts[i + 1], bx = pts[i + 2], bz = pts[i + 3];
            float dx = bx - ax, dz = bz - az;
            var len2 = dx * dx + dz * dz;
            var t = len2 > 0f ? Math.Clamp(((x - ax) * dx + (z - az) * dz) / len2, 0f, 1f) : 0f;
            float qx = ax + dx * t - x, qz = az + dz * t - z;
            if (qx * qx + qz * qz < r2)
                return true;
        }
        if (pts.Length == 2)
        {
            float qx = pts[0] - x, qz = pts[1] - z;
            if (qx * qx + qz * qz < r2)
                return true;
        }
        return false;
    }

    /// <summary>A coarse 4 m grid over the solid boxes, so "is this spot inside something" is quick for thousands of plants.</summary>
    private sealed class BoxGrid
    {
        private const float CellSize = 4f;
        private readonly Dictionary<long, List<Box>> _cells = new();

        public BoxGrid(List<Box> boxes)
        {
            foreach (var b in boxes)
                Add(b);
        }

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        public void Add(Box b)
        {
            var min = b.Min;
            var max = b.Max;
            // Huge boxes (the ground slab, perimeter walls) span many cells; that's fine, there are few of them.
            int x0 = (int)MathF.Floor(min.X / CellSize), x1 = (int)MathF.Floor(max.X / CellSize);
            int z0 = (int)MathF.Floor(min.Z / CellSize), z1 = (int)MathF.Floor(max.Z / CellSize);
            if ((long)(x1 - x0 + 1) * (z1 - z0 + 1) > 1_000_000)
                return; // absurd box; ignore rather than allocate forever
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                if (!_cells.TryGetValue(Key(x, z), out var l))
                    _cells[Key(x, z)] = l = new List<Box>(4);
                l.Add(b);
            }
        }

        /// <summary>Does a box come within <paramref name="margin"/> of (x, z) somewhere between heights y0 and y1?</summary>
        public bool Blocks(float x, float z, float margin, float y0, float y1)
        {
            int cx0 = (int)MathF.Floor((x - margin) / CellSize), cx1 = (int)MathF.Floor((x + margin) / CellSize);
            int cz0 = (int)MathF.Floor((z - margin) / CellSize), cz1 = (int)MathF.Floor((z + margin) / CellSize);
            for (var cz = cz0; cz <= cz1; cz++)
            for (var cx = cx0; cx <= cx1; cx++)
            {
                if (!_cells.TryGetValue(Key(cx, cz), out var l))
                    continue;
                foreach (var b in l)
                {
                    var min = b.Min;
                    var max = b.Max;
                    if (max.Y > y0 && min.Y < y1 && x + margin > min.X && x - margin < max.X && z + margin > min.Z && z - margin < max.Z)
                        return true;
                }
            }
            return false;
        }
    }
}
