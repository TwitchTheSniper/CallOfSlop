using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>One strip of a deck: a flat plate across the ship, its hull ends laser-trimmed (a Cut Plate's corner cuts).</summary>
public sealed class DeckStrip
{
    public string Id = "";
    public int Deck, Hull, Copy, Band, Part, Parts;
    /// <summary>Design metres: the strip's across span (x), its fore and aft edges (z), its floor (the plate's top).</summary>
    public double X0, X1, Z0, Z1, Floor;
    /// <summary>The sheet, cm: L across the ship (the plate's length, its part z), W along it (the plate's width).</summary>
    public int L, W;
    /// <summary>The corner cuts, cm: (K, A along the length, B along the width), K 0 aft left, 1 fore left, 2 fore right, 3 aft right.</summary>
    public List<(int K, int A, int B)> Corners = [];
    public string Fits = "", Key = "", Why = "";
    /// <summary>Its outline on the floor, design metres (x, z), the corners cut.</summary>
    public List<(double X, double Z)> Outline = [];
}

/// <summary>
/// Decks (Sean, 2026-11-28): a deck is made apart from the skin, of long wide strips across the ship from wall to wall, one band deep
/// along it. A strip too long for the largest piece is split symmetrically into equal parts, and its two hull ends are laser-cut on the
/// slant the hull takes over the band (a Cut Plate's corner triangles). A deck's strips are welded into one sub-assembly
/// (<see cref="DeckBlueprint"/>), built off the main pads and set into the ship whole at <see cref="DeckPlace"/>.
/// </summary>
public static partial class DesignSlice
{
    /// <summary>The plate's section height in cm (a plate section is a quarter of it thick: 25 mm) and its material.</summary>
    public const int DeckPlateHCm = 10;
    public const string DeckMaterial = "steel";
    /// <summary>How far a strip stands in from the skin (m), the narrowest a deck is laid (m), and the sheet's caps (HullLoft.Cuts.cs).</summary>
    public const double DeckInset = 0.03, DeckMinWidth = 0.6;
    /// <summary>The longest run-time part name (ConstructParts.MaxRuntimeName; --slice-check reads it back).</summary>
    public const int KeyMaxName = 240;
    /// <summary>An extrusion's length step (Extrusion.StepCm).</summary>
    public const int ExtrusionStepCm = 5;
    public const int PlateMinCm = 20, PlateMaxCm = 3200, PlateShortCm = 1600, CornerMinCm = 5, CornerWebCm = 3;
    public static double DeckThick => DeckPlateHCm * 2.5 / 1000.0;
    /// <summary>The turn from a strip's own frame (its length along z) to the ship's (across, x): a quarter about y.</summary>
    public static readonly double[] DeckRot = [0, Math.Sqrt(0.5), 0, Math.Sqrt(0.5)];

    /// <summary>The body a deck lies in: its own, else the first.</summary>
    public static HullBody? DeckBody(ShipDesign d, Deck dk) => dk.Hull != 0 && d.Hull(dk.Hull) is { } h ? h : d.Hulls.Count > 0 ? d.Hulls[0] : null;

    /// <summary>The body's inner half width at local z and local height y: the widest point where its half profile crosses y, less the inset; 0 where y is outside it.</summary>
    public static double HalfWidth(HullBody h, double z, double y)
    {
        Span<double> hs = stackalloc double[HullBody.MaxLoft];
        Span<double> ys = stackalloc double[HullBody.MaxLoft];
        var n = h.At(z, hs, ys);
        var best = 0.0;
        for (var i = 1; i < n; i++)
        {
            double y0 = ys[i - 1], y1 = ys[i];
            if ((y < Math.Min(y0, y1)) || (y > Math.Max(y0, y1)) || Math.Abs(y1 - y0) < 1e-9)
                continue;
            var t = (y - y0) / (y1 - y0);
            best = Math.Max(best, hs[i - 1] + t * (hs[i] - hs[i - 1]));
        }
        return Math.Max(0, best - DeckInset);
    }

    private static void Decks(ShipDesign d, Result r)
    {
        var s = d.Slice;
        var (lim, limShort) = SliceSettings.LimitSize(s.Limit);
        var longest = Math.Min(lim, PlateMaxCm / 100.0);
        if (d.Stacked)
            return; // (a stacked ship's deck floors are places along z, not heights: its decks are not sliced yet)
        for (var di = 0; di < d.Decks.Count; di++)
        {
            var dk = d.Decks[di];
            if (DeckBody(d, dk) is not { } h || h.Stations.Count < 2)
                continue;
            var y = dk.Floor - h.Y;
            // Where the deck is wide enough to lay, in 10 cm steps along the body.
            double za = double.NaN, zb = double.NaN;
            for (var z = h.Front; z <= h.Back + 1e-9; z += 0.1)
                if (HalfWidth(h, z, y) * 2 >= DeckMinWidth)
                {
                    if (double.IsNaN(za)) za = z;
                    zb = z;
                }
            if (double.IsNaN(za) || zb - za < MinPiece)
                continue;
            var zs = Grid(za, zb, h.Front, s.Size);
            for (var copy = 0; copy < h.Copies; copy++)
                for (var band = 0; band + 1 < zs.Count; band++)
                {
                    double z0 = zs[band], z1 = zs[band + 1];
                    var w0 = HalfWidth(h, z0 + Inside, y);
                    var w1 = HalfWidth(h, z1 - Inside, y);
                    var wm = Math.Max(w0, w1);
                    for (var k = 1; k < 8; k++)
                        wm = Math.Max(wm, HalfWidth(h, z0 + (z1 - z0) * k / 8, y));
                    var depth = z1 - z0;
                    var across = 2 * wm;
                    var parts = Math.Max(1, (int)Math.Ceiling(across / longest - 1e-9));
                    if (Math.Min(across / parts, depth) > limShort + 1e-9)
                        parts = Math.Max(parts, (int)Math.Ceiling(across / limShort - 1e-9));
                    var cx = h.CopyX(copy);
                    for (var p = 0; p < parts; p++)
                        r.Decks.Add(Strip(d, di, h, copy, band, p, parts, cx - wm + across * p / parts, cx - wm + across * (p + 1) / parts, h.Z + z0, h.Z + z1, dk.Floor, wm - w0, wm - w1));
                }
        }
    }

    /// <summary>One strip: its sheet in whole cm, its corner cuts (only an end at the hull is cut: the first part's left, the last's right),
    /// the key a Laser Cutter makes it by, the smallest piece limit it fits and its outline.</summary>
    private static DeckStrip Strip(ShipDesign d, int deck, HullBody h, int copy, int band, int part, int parts, double x0, double x1, double z0, double z1, double floor, double foreIn, double aftIn)
    {
        // An extrusion's length goes in 5 cm steps: the strip shrinks about its middle to a whole step.
        var lcm = (int)Math.Floor((x1 - x0) * 100 / ExtrusionStepCm + 1e-6) * ExtrusionStepCm;
        var xm = (x0 + x1) / 2;
        (x0, x1) = (xm - lcm / 200.0, xm + lcm / 200.0);
        var st = new DeckStrip
        {
            Id = $"D{deck}-{h.Id}-{copy}-{band}-{part}", Deck = deck, Hull = h.Id, Copy = copy, Band = band, Part = part, Parts = parts,
            X0 = x0, X1 = x1, Z0 = z0, Z1 = z1, Floor = floor,
            L = lcm, W = (int)Math.Floor((z1 - z0) * 100 + 1e-6) - 1, // (a centimetre short, so neighbouring strips never overlap)
        };
        int l = st.L, w = st.W;
        int A(double m) => (int)Math.Round(m * 100);
        // The slant at each end: fore (z0) at the sheet's V = W edge, aft (z1) at V = 0 (the strip's x runs along the ship's -z).
        var fore = Math.Min(A(foreIn), Math.Max(0, (parts == 1 ? (l - CornerWebCm) / 2 : l - CornerMinCm) - 1));
        var aft = Math.Min(A(aftIn), Math.Max(0, (parts == 1 ? (l - CornerWebCm) / 2 : l - CornerMinCm) - 1));
        bool f = fore >= CornerMinCm, a = aft >= CornerMinCm;
        var b = f && a ? (w - CornerWebCm) / 2 - 1 : w - CornerMinCm;
        if (b >= CornerMinCm)
        {
            if (part == 0)
            {
                if (a) st.Corners.Add((0, aft, b));
                if (f) st.Corners.Add((1, fore, b));
            }
            if (part == parts - 1)
            {
                if (f) st.Corners.Add((2, fore, b));
                if (a) st.Corners.Add((3, aft, b));
            }
        }
        st.Corners.Sort((p, q) => p.K.CompareTo(q.K));
        var blank = $"plate {w}x{DeckPlateHCm}x{l} {DeckMaterial}";
        st.Key = st.Corners.Count == 0 ? "Extrusion " + blank : "Cut Plate (" + blank + " | " + string.Join(' ', st.Corners.Select(c => string.Create(CultureInfo.InvariantCulture, $"m{c.K},{c.A},{c.B}"))) + ")";
        if (l < PlateMinCm || w < PlateMinCm)
            st.Why = $"a strip {l} x {w} cm is under a cut plate's {PlateMinCm} cm";
        else if (l > PlateMaxCm || w > PlateMaxCm || Math.Min(l, w) > PlateShortCm)
            st.Why = $"a strip {l / 100.0:0.##} x {w / 100.0:0.##} m is past the largest Laser Cutter's {PlateMaxCm / 100} x {PlateShortCm / 100} m";
        else if (st.Key.Length > KeyMaxName)
            st.Why = $"its key is {st.Key.Length} characters, the most {KeyMaxName}";
        st.Fits = Smallest(Math.Max(l, w) / 100.0, Math.Min(l, w) / 100.0);
        // The outline on the sheet (U along x from x0, V along -z from z1), corners replaced by their cut edges, then in design metres.
        var cut = st.Corners.ToDictionary(c => c.K, c => (c.A, c.B));
        var uv = new List<(int U, int V)>();
        void Corner(int k, (int, int) plain, (int, int) first, (int, int) second)
        {
            if (cut.ContainsKey(k)) { uv.Add(first); uv.Add(second); }
            else uv.Add(plain);
        }
        cut.TryGetValue(0, out var c0); cut.TryGetValue(1, out var c1); cut.TryGetValue(2, out var c2); cut.TryGetValue(3, out var c3);
        Corner(0, (0, 0), (0, c0.B), (c0.A, 0));
        Corner(3, (l, 0), (l - c3.A, 0), (l, c3.B));
        Corner(2, (l, w), (l, w - c2.B), (l - c2.A, w));
        Corner(1, (0, w), (c1.A, w), (0, w - c1.B));
        foreach (var (u, v) in uv)
            st.Outline.Add((x0 + u / 100.0, z1 - v / 100.0));
        return st;
    }

    /// <summary>The deck strips as the scene's "decks" array (design metres): ids, places, sheets, keys, fits and outlines at the floor.</summary>
    private static void DecksJson(Result r, StringBuilder sb)
    {
        sb.Append('[');
        for (var i = 0; i < r.Decks.Count; i++)
        {
            var s = r.Decks[i];
            sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(DesignScene.Q(s.Id)).Append(",\"deck\":").Append(s.Deck).Append(",\"hull\":").Append(s.Hull).Append(",\"copy\":").Append(s.Copy)
              .Append(",\"band\":").Append(s.Band).Append(",\"part\":").Append(s.Part).Append(",\"parts\":").Append(s.Parts)
              .Append(",\"x0\":").Append(ShipDesign.S(s.X0)).Append(",\"x1\":").Append(ShipDesign.S(s.X1)).Append(",\"z0\":").Append(ShipDesign.S(s.Z0)).Append(",\"z1\":").Append(ShipDesign.S(s.Z1))
              .Append(",\"floor\":").Append(ShipDesign.S(s.Floor)).Append(",\"len\":").Append(ShipDesign.S(s.L / 100.0)).Append(",\"w\":").Append(ShipDesign.S(s.W / 100.0))
              .Append(",\"fits\":").Append(DesignScene.Q(s.Fits)).Append(",\"key\":").Append(DesignScene.Q(s.Key)).Append(",\"why\":").Append(DesignScene.Q(s.Why)).Append(",\"outline\":[");
            var y = ShipDesign.S(s.Floor + MeshLift);
            for (var k = 0; k < s.Outline.Count; k++)
                sb.Append(k > 0 ? "," : "").Append('[').Append(ShipDesign.S(s.Outline[k].X)).Append(',').Append(y).Append(',').Append(ShipDesign.S(s.Outline[k].Z)).Append(']');
            sb.Append("]}");
        }
        sb.Append(']');
    }

    /// <summary>Each deck's length along the ship per body copy (its first strip's fore edge to its last's aft edge), for the tab's
    /// "deck 1: 3 pieces of 15.5 m": [{deck, copy, z0, z1, len, bands}].</summary>
    private static void DeckRunsJson(Result r, StringBuilder sb)
    {
        sb.Append('[');
        var first = true;
        foreach (var g in r.Decks.GroupBy(s => (s.Deck, s.Copy)))
        {
            double z0 = g.Min(s => s.Z0), z1 = g.Max(s => s.Z1);
            sb.Append(first ? "" : ",").Append("{\"deck\":").Append(g.Key.Deck).Append(",\"copy\":").Append(g.Key.Copy).Append(",\"z0\":").Append(ShipDesign.S(z0))
              .Append(",\"z1\":").Append(ShipDesign.S(z1)).Append(",\"len\":").Append(ShipDesign.S(z1 - z0)).Append(",\"bands\":").Append(g.Select(s => s.Band).Distinct().Count()).Append('}');
            first = false;
        }
        sb.Append(']');
    }

    /// <summary>A strip's part origin (the sheet's U = 0 end, the middle of its width and thickness) in design metres.</summary>
    private static (double X, double Y, double Z) StripOrigin(DeckStrip s) => (s.X0, s.Floor - DeckThick / 2, (s.Z0 + s.Z1) / 2);

    /// <summary>
    /// One deck's sub-assembly as a flat blueprint, "NAME deck K" (one per body copy when the deck's body is mirrored: "NAME deck K copy C"):
    /// its first strip stands alone, the rest are welded freeform onto it, keel band first. The blueprint's frame is the first strip's own
    /// (its length along z); <see cref="DeckPlace"/> says where that frame sits in the design. Null with a reason when there is nothing to build.
    /// </summary>
    public static string? DeckBlueprint(ShipDesign d, int deck, int copy, out string why)
    {
        why = "";
        var r = Slice(d);
        var ss = r.Decks.Where(s => s.Deck == deck && s.Copy == copy).ToList();
        var ok = ss.Where(s => s.Why.Length == 0).OrderBy(s => s.Band).ThenBy(s => s.Part).ToList();
        if (ok.Count == 0)
        {
            why = ss.Count == 0 ? $"deck {deck + 1} has no strips" : "no strip is within a cut plate's limits: " + ss[0].Why;
            return null;
        }
        var o = StripOrigin(ok[0]);
        var steps = new JsonArray();
        for (var i = 0; i < ok.Count; i++)
        {
            var st = new JsonObject { ["part"] = ok[i].Key };
            if (i > 0)
            {
                var p = StripOrigin(ok[i]);
                // Into the first strip's frame: the ship's x is its z, the ship's z its -x.
                st["weld"] = new JsonObject
                {
                    ["on"] = 0,
                    ["pos"] = new JsonArray(Math.Round(-(p.Z - o.Z), 4), Math.Round(p.Y - o.Y, 4), Math.Round(p.X - o.X, 4)),
                    ["rot"] = new JsonArray(0, 0, 0, 1),
                };
            }
            steps.Add(st);
        }
        if (ok.Count < ss.Count)
            why = $"{ss.Count - ok.Count} strip(s) past a cut plate's limits were left out";
        var bp = new JsonObject
        {
            ["format"] = "call-of-slop-construct-blueprint/1",
            ["name"] = DeckBlueprintName(d, deck, copy),
            ["description"] = $"{d.Name}'s deck {deck + 1} in {ok.Count} strips across the ship, {ShipDesign.S(d.Slice.Size)} m deep, sliced in the Ship Designer.",
            ["steps"] = steps,
        };
        return bp.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    public static string DeckBlueprintName(ShipDesign d, int deck, int copy) => $"{d.Name} deck {deck + 1}{(copy > 0 ? " copy " + (copy + 1) : "")}";

    /// <summary>Where a deck's sub-assembly sits in the design: its first strip's origin (design metres) and the turn of its frame (<see cref="DeckRot"/>, a quaternion x, y, z, w); null when it has no strip.</summary>
    public static (double X, double Y, double Z, double[] Rot)? DeckPlace(ShipDesign d, int deck, int copy)
    {
        var first = Slice(d).Decks.Where(s => s.Deck == deck && s.Copy == copy && s.Why.Length == 0).OrderBy(s => s.Band).ThenBy(s => s.Part).FirstOrDefault();
        if (first is null)
            return null;
        var o = StripOrigin(first);
        return (o.X, o.Y, o.Z, DeckRot);
    }
}
