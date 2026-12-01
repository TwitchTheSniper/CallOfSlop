namespace CallOfSlop;

/// <summary>
/// Fields and clearings (Tangle terrain variety, brief 5, Sean 2026-12-01: "overgrown, looks only"): a <c>field</c> feature is
/// a patch of worked ground, an ellipse or a rounded box <c>length</c> by <c>width</c> along <c>bearing</c> whose outline
/// wanders by <c>wander</c>, fading into the land round it over <c>edge</c> metres. Its ground is stepped into paddy
/// terraces (<c>step</c>: treads following the contours, a riser over the last <c>1 - sharp</c> of each step) and/or eased
/// towards a level (<c>flat</c>, 0 to 1, by at most <c>cut</c> metres: the median ground round it). Its <c>crop</c> names
/// the field biome (a biome with the same <c>field</c> number) whose soil colours and plants take over inside it: rows of
/// rice, bananas, tea or maize, or a glade's grass and flowers for a clearing. <c>overgrown</c> (0 to 1) gives patches back
/// to the land round it, so the jungle and its saplings creep in. No farming: the plants are the flora's, a function of
/// the place like every other.
/// </summary>
public sealed partial class Planetoid
{
    /// <summary>The fields, in order (no allocation once made).</summary>
    [NotBaked]
    private Placed[]? _fields;

    private Placed[] Fields => _fields ??= PlacedFeatures.Where(p => p.F.Type == "field").ToArray();

    /// <summary>Does this world have any fields? (The biomes skip the question otherwise.)</summary>
    public bool HasFields => Fields.Length > 0;

    /// <summary>The highest crop number a field may name (a biome's <c>field</c>).</summary>
    public const int MaxCrop = 32;

    /// <summary>Where a point lies in a field.</summary>
    public struct FieldHit
    {
        /// <summary>The field biome's number (0: none, a bare clearing).</summary>
        public int Crop;

        /// <summary>How much the field holds here (0 to 1: 1 inside, falling over its edge and in its overgrown patches).</summary>
        public float Share;

        /// <summary>Metres along the field's bearing and across it from its centre (rows run along).</summary>
        public double Along, Across;

        /// <summary>The field's own index among the fields (rows are each field's own).</summary>
        public int Index;
    }

    /// <summary>The field that holds a unit direction most (the first of equals), if any.</summary>
    public bool FieldAt(double x, double y, double z, out FieldHit hit)
    {
        hit = default;
        var fields = Fields;
        var best = 0.0;
        for (var i = 0; i < fields.Length; i++)
        {
            var p = fields[i];
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            Local(p, x, y, z, c, out var lx, out var lz, out _);
            double north = -lz, along = lx * p.Sin + north * p.Cos, across = lx * p.Cos - north * p.Sin;
            var share = FieldShare(p, along, across);
            if (share <= best)
                continue;
            if (p.L > 0) // (overgrown: patches of the land round it, about a fifth of the field across)
            {
                var n = Noise3(along / FieldPatch, across / FieldPatch, 0.37, p.J + 17) * 0.5 + 0.5; // (0 to 1)
                share *= 1 - p.L * TerrainGen.Smoothstep(Math.Clamp((n - 0.35) / 0.3, 0, 1));
                if (share <= best)
                    continue;
            }
            best = share;
            hit = new FieldHit { Crop = (int)p.S, Share = (float)share, Along = along, Across = across, Index = i };
        }
        return best > 0;
    }

    /// <summary>How wide an overgrown field's patches are (metres).</summary>
    private const double FieldPatch = 28;

    /// <summary>A unit direction for a point in field <paramref name="index"/>'s own frame (a row plant's place).</summary>
    public (double X, double Y, double Z) FieldDir(int index, double along, double across)
    {
        var p = Fields[index];
        return LocalDir(p, along * p.Sin + across * p.Cos, along * p.Cos - across * p.Sin);
    }

    /// <summary>A unit direction's place in field <paramref name="index"/>'s own frame (metres along its bearing and across).</summary>
    public void FieldLocal(int index, double x, double y, double z, out double along, out double across)
    {
        var p = Fields[index];
        Local(p, x, y, z, x * p.Dx + y * p.Dy + z * p.Dz, out var lx, out var lz, out _);
        double north = -lz;
        along = lx * p.Sin + north * p.Cos;
        across = lx * p.Cos - north * p.Sin;
    }

    /// <summary>The field's share at a point in its frame: 1 inside its wandering outline, 0 past its edge.</summary>
    private static double FieldShare(Placed p, double along, double across)
    {
        double u = Math.Abs(along) / p.B, v = Math.Abs(across) / p.C;
        var q = Math.Pow(Math.Pow(u, p.M) + Math.Pow(v, p.M), 1 / p.M); // (a superellipse: 2 an ellipse, more a rounded box)
        if (p.H > 0)
            q -= p.H * Noise3(along / (p.C * 1.2), across / (p.C * 1.2), 0.71, p.J);
        var d = (q - 1) * Math.Min(p.B, p.C); // (metres past the outline, roughly)
        return d <= 0 ? 1 : d >= p.E ? 0 : 1 - TerrainGen.Smoothstep(d / p.E);
    }

    /// <summary>The ground a field makes from <paramref name="h"/>: eased to its level, then stepped into terraces.</summary>
    private static double Field(Placed p, double h, double lx, double lz)
    {
        double north = -lz, along = lx * p.Sin + north * p.Cos, across = lx * p.Cos - north * p.Sin;
        var far = 1 + p.H + p.E / Math.Min(p.B, p.C); // (past it the outline's share is 0: FieldShare)
        if (Math.Abs(along) > p.B * far || Math.Abs(across) > p.C * far)
            return h;
        var w = FieldShare(p, along, across);
        if (w <= 0)
            return h;
        var v = h;
        if (p.D > 0)
            v += Math.Clamp((p.G - v) * p.D, -p.K, p.K);
        if (p.A > 0)
            v = Terrace(p.A, p.T, v);
        return h + (v - h) * w;
    }

    /// <summary>
    /// A field's level: the median ground the features before it make round its outline and at its middle, worked out
    /// once when the features are placed (only a field that eases its ground needs one).
    /// </summary>
    private double FieldLevel(Placed[] list, int k)
    {
        var p = list[k];
        if (p.D <= 0)
            return 0;
        var hs = new List<double>(49) { HeightOver(list, k, (p.Dx, p.Dy, p.Dz)) };
        for (var i = 0; i < 48; i++)
        {
            var a = i * 2 * Math.PI / 48;
            var r = i % 2 == 0 ? 1.0 : 0.5; // (the outline and halfway in)
            double along = Math.Cos(a) * p.B * r, across = Math.Sin(a) * p.C * r;
            hs.Add(HeightOver(list, k, LocalDir(p, along * p.Sin + across * p.Cos, along * p.Cos - across * p.Sin)));
        }
        hs.Sort();
        return hs[hs.Count / 2];
    }
}
