using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A hand cut (Sean, 2026-11-28): a line across one hull body where the slicer must cut. An "h" cut is a height (hull-local y, m), a "v" cut
/// a place along the body (hull-local z, m). Both apply whatever the bands' direction.
/// </summary>
public sealed class SliceCut
{
    public int Id;
    public int Hull;
    public string Dir = "v";
    public double At;
}

/// <summary>
/// How a design is sliced into production pieces (docs/sandbox/SHIP-DESIGNER.md "Slicing"; design page and contract:
/// /mnt/project-files/ship-slicer/CONTRACT.md): the auto bands' direction and size, whether a horizontal band's edge snaps to a profile
/// corner, the largest piece the works can make, and the hand cuts. Saved in the design file's "slice" object only when it is not the
/// default, and left out of a spawned ship's hash (DesignParts.Canon): slicing changes how a ship is made, never the ship.
/// </summary>
public sealed class SliceSettings
{
    public const double MinSize = 0.5, MaxSize = 32;
    public const int MaxCuts = 200;
    public static readonly string[] Limits = ["oven", "ovenXL", "section"];

    public string Dir = "h";
    public double Size = 3;
    public bool Snap = true;
    public string Limit = "oven";
    /// <summary>The panel length (Sean, 2026-11-28 20:55), m: a horizontal strip gets a joint every Length along the ship, a vertical ring is
    /// split round its girth at about Length; 0 is auto (as long as the largest piece allows). Size and Length together make a grid.</summary>
    public double Length;
    /// <summary>Joints along a strip: "stagger" (half a panel on in every other band, like brickwork; the default) or "parallel" (in line).</summary>
    public string Joints = "stagger";
    /// <summary>A deck's sub-assembly length (Sean, 2026-11-28 22:01), m: 0, the whole deck as one piece; else the works cut each deck on
    /// band edges into ceil(length / DeckPiece) equal pieces. 0 to MaxDeckPiece (the tab's slider runs 6 to 48).</summary>
    public double DeckPiece;
    public const double MaxDeckPiece = 200;
    public List<SliceCut> Cuts = [];

    /// <summary>A limit's size in metres: the long side and the short side a piece laid flat may have.</summary>
    public static (double Long, double Short) LimitSize(string limit) => limit switch
    {
        "ovenXL" => (50, 34),
        "section" => (32, 32),
        _ => (20, 6),
    };

    public bool IsDefault => Dir == "h" && Size == 3 && Snap && Limit == "oven" && Length == 0 && Joints == "stagger" && DeckPiece == 0 && Cuts.Count == 0;

    public JsonObject ToJson(ShipDesign d) => new()
    {
        ["dir"] = Dir, ["size"] = ShipDesign.R(Size), ["snap"] = Snap, ["limit"] = Limit, ["length"] = ShipDesign.R(Length), ["joints"] = Joints, ["deckPiece"] = ShipDesign.R(DeckPiece),
        ["cuts"] = new JsonArray([.. Cuts.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["hull"] = d.HullIndex(c.Hull), ["dir"] = c.Dir, ["at"] = ShipDesign.R(c.At) })]),
    };

    /// <summary>Read from a design file; hand cuts name their body by its place in the list (ids are made fresh on reading).</summary>
    public static SliceSettings FromJson(JsonObject? o, ShipDesign d)
    {
        var s = new SliceSettings();
        if (o is null)
            return s;
        s.Dir = (string?)o["dir"] == "v" ? "v" : "h";
        s.Size = Math.Clamp(ShipDesign.F(o["size"], 3), MinSize, MaxSize);
        s.Length = ClampLength(ShipDesign.F(o["length"], 0));
        s.Joints = (string?)o["joints"] == "parallel" ? "parallel" : "stagger";
        s.DeckPiece = Math.Clamp(ShipDesign.F(o["deckPiece"], 0), 0, MaxDeckPiece);
        s.Snap = (bool?)o["snap"] ?? true;
        s.Limit = Limits.Contains((string?)o["limit"]) ? (string)o["limit"]! : "oven";
        foreach (var c in o["cuts"]?.AsArray() ?? [])
            if (c is JsonObject co && s.Cuts.Count < MaxCuts && (int?)co["hull"] is int hi && hi >= 0 && hi < d.Hulls.Count)
                s.Cuts.Add(new SliceCut { Id = (int?)co["id"] is int id && id > 0 && s.Cuts.All(k => k.Id != id) ? id : s.Cuts.Count == 0 ? 1 : s.Cuts.Max(k => k.Id) + 1, Hull = d.Hulls[hi].Id, Dir = (string?)co["dir"] == "h" ? "h" : "v", At = ShipDesign.F(co["at"], 0) });
        return s;
    }

    /// <summary>A panel length as kept: 0 (auto), else MinSize to MaxSize.</summary>
    public static double ClampLength(double m) => m <= 0 ? 0 : Math.Clamp(m, MinSize, MaxSize);

    public int NewCutId() => Cuts.Count == 0 ? 1 : Cuts.Max(k => k.Id) + 1;
}

/// <summary>
/// The slicer (Sean, 2026-11-28): a design's skin cut into Hull Sections (HullLoft.Section.cs in the game: one side of a straight loft
/// between two half profiles, facets K0 to K1), each a piece the works can make (Extruder sheet, Panel Former skin, dress, Bake Oven) and
/// the Building Station fits back where it was. Only the skin: decks, rooms and fittings are left as they are.
/// <para>
/// A Hull Section is one straight loft, so a piece never runs across a station where the skin bends: a body is first split into runs of
/// stations whose loft is straight (a parallel middle body is one run), and every run edge is a cut. Inside a run the auto bands go one way:
/// horizontal (strips at a height, each band's edge snapped to the nearest profile corner, or a corner added there) with joints where a
/// strip passes the largest piece, staggered band to band; or vertical (rings every band size along the body, a ring's girth split by facets
/// where it passes the largest piece). Hand cuts of both directions cut too.
/// </para>
/// </summary>
public static partial class DesignSlice
{
    /// <summary>A Hull Section key's limits (HullLoft.Section.cs: SectionMinCm, SectionMaxCm, SectionMaxHalfCm, SectionMaxYCm, SectionMaxPoints).</summary>
    public const int KeyMinCm = 50, KeyMaxCm = 3200, KeyMaxHalfCm = 1600, KeyMaxYCm = 1600, KeyMinPoints = 3, KeyMaxPoints = 8;

    /// <summary>How far a piece's drawn patch stands off the skin (m), so the tab's colours sit over the hull.</summary>
    public const double MeshLift = 0.02;

    /// <summary>A cut is never closer than this (m) to another or to a run's end: no piece is shorter than a key allows.</summary>
    public const double MinPiece = KeyMinCm / 100.0;

    /// <summary>The most pieces a design is sliced into (a safety cap; the Zero Day makes a few hundred).</summary>
    public const int MaxPieces = 4000;

    public sealed class SlicePiece
    {
        public string Id = "";
        public int Hull, HullIndex, Copy, Side; // Side -1 port, +1 starboard
        public int Band; // the band's place from the keel (0), then each joint along it
        public double Z0, Z1; // hull-local
        public double[] AH = [], AY = [], BH = [], BY = []; // the key's profile at Z0 and Z1 (hull-local m, H out from the centreline)
        public int K0, K1; // facets, one-based (facet k from point k-1 to k)
        public double Len, Width; // laid flat: the long and the short side
        public string Fits = "";
        public string Key = "";
        public string Why = ""; // the key past a key's limits, or ""
        public double X0, Y0, Z0World; // the key's origin in design metres (the hull copy's centreline, the body's y, the front end)
    }

    /// <summary>A cut line on a body: hull-local (an "h" line's At a height, a "v" line's a z); Cut is the hand cut's id, 0 for an auto line.</summary>
    public sealed record Line(int Hull, string Dir, double At, int Cut);

    public sealed class Result
    {
        public List<SlicePiece> Pieces = [];
        public List<Line> Lines = [];
        /// <summary>Runs left unsliced, with the reason (their two end profiles disagree): --slice-check prints them.</summary>
        public List<string> Skipped = [];
        /// <summary>The decks' strips (DesignSliceDecks.cs).</summary>
        public List<DeckStrip> Decks = [];
        public int TooBig => Pieces.Count(p => p.Fits.Length == 0);
    }

    // ---------- the slicing

    /// <summary>The design's pieces and the cut lines they were made with.</summary>
    public static Result Slice(ShipDesign d)
    {
        var r = new Result();
        var s = d.Slice;
        var (lim, limShort) = SliceSettings.LimitSize(s.Limit);
        for (var hi = 0; hi < d.Hulls.Count; hi++)
        {
            var h = d.Hulls[hi];
            if (h.Stations.Count < 2)
                continue;
            var vCuts = s.Cuts.Where(c => c.Hull == h.Id && c.Dir == "v").Select(c => c.At).ToList();
            var hCuts = s.Cuts.Where(c => c.Hull == h.Id && c.Dir == "h").Select(c => c.At).ToList();
            var runs = Runs(h);
            // Auto bands, measured from the body's front (vertical) or its lowest point (horizontal), so they line up across runs.
            var yLow = h.Ring.Min(st => st.P.Min(q => q.Y));
            var yHigh = h.Ring.Max(st => st.P.Max(q => q.Y));
            for (var copy = 0; copy < h.Copies; copy++)
            {
                foreach (var side in new[] { -1, 1 })
                {
                    var band0 = 0;
                    foreach (var (za, zb) in runs)
                    {
                        Profile(h, za + Inside, out var ah, out var ay);
                        Profile(h, zb - Inside, out var bh, out var by);
                        if (ah.Length != bh.Length || ah.Length < 2)
                        {
                            if (copy == 0 && side == -1)
                                r.Skipped.Add($"{h.Name} {za:0.##}..{zb:0.##} m: its ends have {ah.Length} and {bh.Length} points");
                            continue;
                        }
                        Centre(ref ah, ref ay, ref bh, ref by); // (the keel's and the spine's middles: a half profile runs from the centreline to the centreline)
                        var zs = s.Dir == "v" ? Grid(za, zb, h.Front, s.Size) : [za, zb];
                        zs = Merge(zs, vCuts.Where(z => z > za && z < zb), za, zb);
                        // Height boundaries: horizontal bands every Size from the lowest point, and the hand cuts.
                        var ys = new List<double>(hCuts);
                        if (s.Dir == "h")
                            for (var y = yLow + s.Size; y < yHigh - AutoMin(s.Size); y += s.Size)
                                ys.Add(y);
                        var (eah, eay, ebh, eby, marks) = Bounds(ah, ay, bh, by, ys, s.Snap);
                        // Facet groups between the marks (point indices); each a band.
                        var groups = new List<(int P0, int P1)>();
                        for (var m = 0; m < marks.Count - 1; m++)
                            if (marks[m + 1] > marks[m])
                                groups.Add((marks[m], marks[m + 1]));
                        for (var gi = 0; gi < groups.Count; gi++)
                        {
                            var (p0, p1) = groups[gi];
                            // A ring's girth (vertical) or a strip's height (horizontal) past the limit's short side: split by facets.
                            foreach (var (q0, q1) in SplitGirth(eah, eay, ebh, eby, p0, p1, s.Dir == "v" && s.Length > 0 ? Math.Min(limShort, s.Length) : limShort))
                            {
                                // Joints along: a horizontal strip passing the limit's long side, staggered band to band.
                                var along = s.Dir == "h" ? Joints(zs, lim, gi, s, h.Front) : zs;
                                for (var j = 0; j < along.Count - 1; j++)
                                {
                                    if (r.Pieces.Count >= MaxPieces)
                                        return r;
                                    var p = Piece(h, hi, copy, side, eah, eay, ebh, eby, za, zb, along[j], along[j + 1], q0, q1);
                                    p.Band = band0 + gi;
                                    p.Id = $"H{hi}{(copy == 1 ? "m" : "")}{(side < 0 ? "p" : "s")}-{p.Band}-{Math.Round(along[j], 1).ToString(CultureInfo.InvariantCulture)}-{q0}";
                                    var (l, w) = (Math.Max(p.Len, p.Width), Math.Min(p.Len, p.Width));
                                    p.Fits = Smallest(l, w);
                                    r.Pieces.Add(p);
                                }
                            }
                        }
                        if (copy == 0 && side == 1)
                        {
                            foreach (var z in zs.Skip(1).SkipLast(1).Where(z => !vCuts.Contains(z)))
                                r.Lines.Add(new(h.Id, "v", z, 0));
                            if (za > h.Ring[0].Z + 1e-6)
                                r.Lines.Add(new(h.Id, "v", za, 0)); // (a run's end: where the skin bends)
                            foreach (var y in ys.Where(y => !hCuts.Contains(y)))
                                r.Lines.Add(new(h.Id, "h", y, 0));
                        }
                    }
                }
            }
        }
        // Auto lines once per body, then every hand cut with its id.
        r.Lines = r.Lines.GroupBy(l => (l.Hull, l.Dir, Math.Round(l.At, 3))).Select(g => g.First()).ToList();
        foreach (var c in s.Cuts)
            if (d.Hull(c.Hull) is not null)
                r.Lines.Add(new(c.Hull, c.Dir, c.At, c.Id));
        Decks(d, r);
        return r;
    }

    private static bool Fits(string limit, double l, double w)
    {
        var (a, b) = SliceSettings.LimitSize(limit);
        return l <= a + 1e-6 && w <= b + 1e-6 && l <= KeyMaxCm / 100.0 + 1e-6;
    }

    /// <summary>The smallest limit a piece laid flat fits, or "".</summary>
    private static string Smallest(double l, double w) => SliceSettings.Limits.FirstOrDefault(k => Fits(k, l, w)) ?? "";

    /// <summary>
    /// The body's runs of stations whose loft is straight: a station where the skin keeps on in a straight line (every point of its
    /// profile on the line between its neighbours', within 5 mm, with the same point count) is not a run's end.
    /// </summary>
    public static List<(double A, double B)> Runs(HullBody h)
    {
        var ring = h.Ring;
        var runs = new List<(double, double)>();
        if (ring.Count < 2)
            return runs;
        var start = ring[0].Z;
        for (var i = 1; i < ring.Count - 1; i++)
            if (!Straight(ring[i - 1], ring[i], ring[i + 1]))
            {
                if (ring[i].Z - start >= MinPiece)
                {
                    runs.Add((start, ring[i].Z));
                    start = ring[i].Z;
                }
            }
        if (ring[^1].Z - start >= MinPiece || runs.Count == 0)
            runs.Add((start, ring[^1].Z));
        else
            runs[^1] = (runs[^1].Item1, ring[^1].Z);
        return runs;
    }

    private static bool Straight(Station a, Station m, Station b)
    {
        if (a.P.Count != m.P.Count || m.P.Count != b.P.Count || b.Z - a.Z < 1e-6)
            return false;
        var t = (m.Z - a.Z) / (b.Z - a.Z);
        for (var k = 0; k < m.P.Count; k++)
        {
            var h = a.P[k].H + (b.P[k].H - a.P[k].H) * t;
            var y = a.P[k].Y + (b.P[k].Y - a.P[k].Y) * t;
            if (Math.Abs(h - m.P[k].H) > 0.005 || Math.Abs(y - m.P[k].Y) > 0.005)
                return false;
        }
        return true;
    }

    /// <summary>The skin's half profile at hull-local z, inside one straight run (its own points: the run's stations share a count).</summary>
    /// <summary>How far inside a run its end profiles are read (HullBody.At takes the segment before a station at the station itself).</summary>
    private const double Inside = 1e-6;

    private static void Profile(HullBody h, double z, out double[] hs, out double[] ys)
    {
        // Taken a hair inside the run, so a station at a run's end gives that run's own segment's points (At picks the segment z is in).
        Span<double> sh = stackalloc double[HullBody.MaxLoft];
        Span<double> sy = stackalloc double[HullBody.MaxLoft];
        var n = h.At(z, sh, sy);
        hs = sh[..n].ToArray();
        ys = sy[..n].ToArray();
    }

    /// <summary>
    /// The skin's path as the designer draws it (HullBody.OnSkin: from the keel's middle out along the keel, up the side and in along the
    /// spine to its middle): a point on the centreline before the keel and after the spine, at both ends of a run, where the profile's end
    /// stands off the centreline (by 5 mm at either end of the run), so the port and starboard pieces close the keel and the spine.
    /// </summary>
    private static void Centre(ref double[] ah, ref double[] ay, ref double[] bh, ref double[] by)
    {
        if (Math.Max(ah[0], bh[0]) > 0.005)
        {
            (ah, ay, bh, by) = ([0, .. ah], [ay[0], .. ay], [0, .. bh], [by[0], .. by]);
        }
        if (Math.Max(ah[^1], bh[^1]) > 0.005)
        {
            (ah, ay, bh, by) = ([.. ah, 0], [.. ay, ay[^1]], [.. bh, 0], [.. by, by[^1]]);
        }
    }

    /// <summary>Points from a run's start to its end every <paramref name="size"/> from the body's front, the ends kept, none closer than a piece's least.</summary>
    /// <summary>The shortest piece an auto band leaves at a run's end or the hull's top (a band line nearer than this is dropped, so the
    /// piece beside it grows instead of leaving a sliver where a line falls just past a station): 1 m, or half the band when it is small.</summary>
    public static double AutoMin(double size) => Math.Max(MinPiece, Math.Min(1.0, size / 2));

    private static List<double> Grid(double za, double zb, double front, double size)
    {
        var zs = new List<double> { za };
        var first = front + Math.Ceiling((za - front) / size + 1e-9) * size;
        var min = AutoMin(size);
        for (var z = first; z < zb - min + 1e-9; z += size)
            if (z - zs[^1] >= min - 1e-9)
                zs.Add(z);
        zs.Add(zb);
        return zs;
    }

    /// <summary>The cut list with hand cuts added; a cut too close to another moves nothing and is left out.</summary>
    private static List<double> Merge(List<double> zs, IEnumerable<double> extra, double za, double zb)
    {
        var all = zs.Concat(extra.Where(z => z - za >= MinPiece && zb - z >= MinPiece)).OrderBy(z => z).ToList();
        var outList = new List<double> { all[0] };
        foreach (var z in all.Skip(1))
            if (z - outList[^1] >= MinPiece - 1e-9)
                outList.Add(z);
            else if (z == zb)
                outList[^1] = zb;
        if (outList[^1] < zb - 1e-9)
            outList.Add(zb);
        return outList;
    }

    /// <summary>
    /// The profile's points with the height boundaries marked: snapped, a boundary is the point whose height (the mean of the run's two ends)
    /// is nearest it; else a point is added where the facet crosses it, at the same fraction of the facet at both ends. Marks are point
    /// indices, keel (0) to spine (last), the first and last always among them.
    /// </summary>
    private static (double[] AH, double[] AY, double[] BH, double[] BY, List<int> Marks) Bounds(double[] ah, double[] ay, double[] bh, double[] by, List<double> ys, bool snap)
    {
        var lah = ah.ToList(); var lay = ay.ToList(); var lbh = bh.ToList(); var lby = by.ToList();
        double Mean(int k) => (lay[k] + lby[k]) / 2;
        if (!snap)
            foreach (var y in ys.OrderBy(v => v))
                for (var k = 0; k < lay.Count - 1; k++)
                {
                    double m0 = Mean(k), m1 = Mean(k + 1);
                    if ((y - m0) * (y - m1) >= 0 || Math.Abs(m1 - m0) < 1e-9)
                        continue;
                    var f = (y - m0) / (m1 - m0);
                    if (f < 0.02 || f > 0.98)
                        break;
                    lah.Insert(k + 1, lah[k] + (lah[k + 1] - lah[k]) * f);
                    lay.Insert(k + 1, lay[k] + (lay[k + 1] - lay[k]) * f);
                    lbh.Insert(k + 1, lbh[k] + (lbh[k + 1] - lbh[k]) * f);
                    lby.Insert(k + 1, lby[k] + (lby[k + 1] - lby[k]) * f);
                    break;
                }
        var marks = new SortedSet<int> { 0, lay.Count - 1 };
        foreach (var y in ys)
        {
            var best = 0;
            for (var k = 1; k < lay.Count; k++)
                if (Math.Abs(Mean(k) - y) < Math.Abs(Mean(best) - y))
                    best = k;
            if (Mean(0) < y && Mean(lay.Count - 1) > y)
                marks.Add(best);
        }
        return (lah.ToArray(), lay.ToArray(), lbh.ToArray(), lby.ToArray(), marks.ToList());
    }

    private static double Facet(double[] h, double[] y, int k) => Math.Sqrt((h[k + 1] - h[k]) * (h[k + 1] - h[k]) + (y[k + 1] - y[k]) * (y[k + 1] - y[k]));

    /// <summary>A facet group split into parts no wider round the profile than <paramref name="most"/> (m) nor over a key's points, as evenly as the facets allow.</summary>
    private static List<(int, int)> SplitGirth(double[] ah, double[] ay, double[] bh, double[] by, int p0, int p1, double most)
    {
        var outList = new List<(int, int)>();
        var start = p0;
        double run = 0;
        for (var k = p0; k < p1; k++)
        {
            var w = Math.Max(Facet(ah, ay, k), Facet(bh, by, k));
            var points = k + 1 - start + 1;
            if (k > start && (run + w > most + 1e-6 || points > KeyMaxPoints))
            {
                outList.Add((start, k));
                start = k;
                run = 0;
            }
            run += w;
        }
        outList.Add((start, p1));
        return outList;
    }

    /// <summary>
    /// A strip's joints along: its cut points, with extra joints where a stretch passes the longest piece, or every panel length on a grid
    /// from the body's front; staggered, every other band's joints are half a step on.
    /// </summary>
    private static List<double> Joints(List<double> zs, double most, int band, SliceSettings s, double front)
    {
        var outList = new List<double> { zs[0] };
        most = Math.Min(most, KeyMaxCm / 100.0);
        var stagger = s.Joints != "parallel" && band % 2 == 1;
        if (s.Length > 0)
        {
            var step = Math.Min(s.Length, most);
            var min = AutoMin(step);
            if (step + min > most) // (an end piece may be up to step + min long: keep it within the largest piece)
                step = most - min;
            for (var i = 0; i < zs.Count - 1; i++)
            {
                double a = zs[i], b = zs[i + 1];
                var start = front + (stagger ? step / 2 : 0);
                var k0 = Math.Ceiling((a - start) / step + 1e-9);
                for (var z = start + k0 * step; z < b - min + 1e-9; z += step)
                    if (z - outList[^1] >= min - 1e-9)
                        outList.Add(z);
                outList.Add(b);
            }
            return outList;
        }
        for (var i = 0; i < zs.Count - 1; i++)
        {
            double a = zs[i], b = zs[i + 1];
            var n = (int)Math.Ceiling((b - a) / most - 1e-9);
            if (n > 1)
            {
                var step = (b - a) / n;
                var off = stagger ? step / 2 : 0;
                if (off > 0 && step / 2 >= MinPiece)
                {
                    // Staggered: a half piece at the start, whole ones, a half at the end (each under the limit).
                    outList.Add(a + off);
                    for (var k = 1; k < n; k++)
                        outList.Add(a + off + k * step);
                }
                else
                    for (var k = 1; k < n; k++)
                        outList.Add(a + k * step);
            }
            outList.Add(b);
        }
        return outList;
    }

    /// <summary>One piece: its key's profile (the points P0 to P1 of the run's profile, at z0 and z1 by the run's straight loft) and its key.</summary>
    private static SlicePiece Piece(HullBody h, int hi, int copy, int side, double[] ah, double[] ay, double[] bh, double[] by, double za, double zb, double z0, double z1, int p0, int p1)
    {
        double T(double z) => zb - za < 1e-9 ? 0 : (z - za) / (zb - za);
        double[] Lerp(double[] a, double[] b, double t, int i0, int i1) => [.. Enumerable.Range(i0, i1 - i0 + 1).Select(k => a[k] + (b[k] - a[k]) * t)];
        var (t0, t1) = (T(z0), T(z1));
        var p = new SlicePiece
        {
            Hull = h.Id, HullIndex = hi, Copy = copy, Side = side, Z0 = z0, Z1 = z1,
            AH = Lerp(ah, bh, t0, p0, p1), AY = Lerp(ay, by, t0, p0, p1), BH = Lerp(ah, bh, t1, p0, p1), BY = Lerp(ay, by, t1, p0, p1),
            X0 = h.CopyX(copy), Y0 = h.Y, Z0World = h.Z + z0,
        };
        // A key's profile has 3 points at least: a one-facet piece gets its facet's middle as a third.
        if (p.AH.Length == 2)
        {
            p.AH = [p.AH[0], (p.AH[0] + p.AH[1]) / 2, p.AH[1]]; p.AY = [p.AY[0], (p.AY[0] + p.AY[1]) / 2, p.AY[1]];
            p.BH = [p.BH[0], (p.BH[0] + p.BH[1]) / 2, p.BH[1]]; p.BY = [p.BY[0], (p.BY[0] + p.BY[1]) / 2, p.BY[1]];
        }
        p.K0 = 1;
        p.K1 = p.AH.Length - 1;
        // Laid flat: the longest edge along, the wider end's facets added across.
        var len = z1 - z0;
        double a = 0, b = 0;
        for (var k = 0; k < p.AH.Length - 1; k++)
        {
            a += Facet(p.AH, p.AY, k);
            b += Facet(p.BH, p.BY, k);
        }
        for (var k = 0; k < p.AH.Length; k++)
        {
            double dh = p.BH[k] - p.AH[k], dy = p.BY[k] - p.AY[k];
            len = Math.Max(len, Math.Sqrt(dh * dh + dy * dy + (z1 - z0) * (z1 - z0)));
        }
        (p.Len, p.Width) = (len, Math.Max(a, b));
        p.Key = Key(p, out p.Why);
        return p;
    }

    /// <summary>The piece's Hull Section key (a plain skin: style -, salt 0, no extras), and why it is past a key's limits ("" when it isn't).</summary>
    public static string Key(SlicePiece p, out string why)
    {
        why = "";
        var l = (int)Math.Round((p.Z1 - p.Z0) * 100);
        if (l < KeyMinCm || l > KeyMaxCm)
            why = $"its length {l} cm is past a hull section's {KeyMinCm} to {KeyMaxCm} cm";
        var sb = new StringBuilder("Hull Section (");
        sb.Append(CultureInfo.InvariantCulture, $"{l} f{p.K0}-{p.K1} {(p.Side < 0 ? 'p' : 's')} - 0 - | ");
        var a = Prof(p.AH, p.AY, ref why);
        var b = Prof(p.BH, p.BY, ref why);
        sb.Append(a).Append(" | ").Append(a == b ? "=" : b).Append(')');
        return sb.ToString();
    }

    private static string Prof(double[] hs, double[] ys, ref string why)
    {
        var sb = new StringBuilder();
        for (var k = 0; k < hs.Length; k++)
        {
            var h = (int)Math.Round(Math.Max(0, hs[k]) * 100);
            var y = (int)Math.Round(ys[k] * 100);
            if (h > KeyMaxHalfCm || Math.Abs(y) > KeyMaxYCm)
                why = $"a point {h},{y} cm is past a hull section's half width {KeyMaxHalfCm} or height {KeyMaxYCm} cm";
            sb.Append(k == 0 ? "" : " ").Append(CultureInfo.InvariantCulture, $"{h},{y}");
        }
        if (hs.Length > KeyMaxPoints)
            why = $"its profile has {hs.Length} points, a hull section {KeyMaxPoints} at most";
        return sb.ToString();
    }

    // ---------- the drawn patch and the outline (design metres)

    /// <summary>A point of the piece's skin in design metres: profile point k at end 0 (z0) or 1 (z1), pushed out along the facet normal by lift.</summary>
    private static (double X, double Y, double Z) Point(SlicePiece p, int k, int end, double lift)
    {
        var (hs, ys, z) = end == 0 ? (p.AH, p.AY, p.Z0World) : (p.BH, p.BY, p.Z0World + (p.Z1 - p.Z0));
        // The outward normal at a point: the mean of its facets' (dy, -dh) (DesignMesh's OnSkin: (dy, -dx) round the +x side).
        double nh = 0, ny = 0;
        if (k > 0) { var (dh, dy) = (hs[k] - hs[k - 1], ys[k] - ys[k - 1]); var l = Math.Max(1e-9, Math.Sqrt(dh * dh + dy * dy)); nh += dy / l; ny -= dh / l; }
        if (k < hs.Length - 1) { var (dh, dy) = (hs[k + 1] - hs[k], ys[k + 1] - ys[k]); var l = Math.Max(1e-9, Math.Sqrt(dh * dh + dy * dy)); nh += dy / l; ny -= dh / l; }
        var nl = Math.Max(1e-9, Math.Sqrt(nh * nh + ny * ny));
        return (p.X0 + p.Side * (hs[k] + nh / nl * lift), p.Y0 + ys[k] + ny / nl * lift, z);
    }

    public static void Mesh(SlicePiece p, StringBuilder sb)
    {
        sb.Append("{\"p\":[");
        var first = true;
        void V((double X, double Y, double Z) v)
        {
            sb.Append(first ? "" : ",").Append(ShipDesign.S(v.X)).Append(',').Append(ShipDesign.S(v.Y)).Append(',').Append(ShipDesign.S(v.Z));
            first = false;
        }
        for (var k = p.K0; k <= p.K1; k++)
        {
            var (a0, a1, b0, b1) = (Point(p, k - 1, 0, MeshLift), Point(p, k, 0, MeshLift), Point(p, k - 1, 1, MeshLift), Point(p, k, 1, MeshLift));
            // Wound outward on the starboard side; port is mirrored, so its winding turns.
            if (p.Side > 0) { V(a0); V(b0); V(a1); V(a1); V(b0); V(b1); }
            else { V(a0); V(a1); V(b0); V(a1); V(b1); V(b0); }
        }
        sb.Append("]}");
    }

    public static void Outline(SlicePiece p, StringBuilder sb)
    {
        sb.Append('[');
        var pts = new List<(double, double, double)>();
        for (var k = p.K0 - 1; k <= p.K1; k++) pts.Add(Point(p, k, 0, MeshLift));
        for (var k = p.K1; k >= p.K0 - 1; k--) pts.Add(Point(p, k, 1, MeshLift));
        for (var i = 0; i < pts.Count; i++)
            sb.Append(i == 0 ? "" : ",").Append('[').Append(ShipDesign.S(pts[i].Item1)).Append(',').Append(ShipDesign.S(pts[i].Item2)).Append(',').Append(ShipDesign.S(pts[i].Item3)).Append(']');
        sb.Append(']');
    }

    // ---------- the scene's "slices"

    private static (string Key, string Json)? _json;

    /// <summary>The scene's slices, kept while the bodies' shapes and the slice settings stay the same (bodies' shapes, decks' floors and the settings; one entry: every designer
    /// answer carries it, a drag tick of a room or a piece too, and the Zero Day takes about 40 ms to slice).</summary>
    public static void Json(ShipDesign d, StringBuilder sb)
    {
        var k = new StringBuilder(d.Stacked ? "S" : "A").Append(d.Slice.ToJson(d).ToJsonString());
        foreach (var h in d.Hulls)
            k.Append('|').Append(h.ShapeKey());
        foreach (var dk in d.Decks) // (the deck strips: DesignSliceDecks.cs)
            k.Append('/').Append(ShipDesign.R(dk.Floor)).Append(',').Append(dk.Hull);
        var key = k.ToString();
        if (_json is not { } c || c.Key != key)
        {
            var o = new StringBuilder();
            Write(d, o);
            _json = c = (key, o.ToString());
        }
        sb.Append(c.Json);
    }

    private static void Write(ShipDesign d, StringBuilder sb)
    {
        var s = d.Slice;
        var r = Slice(d);
        var (l, w) = SliceSettings.LimitSize(s.Limit);
        sb.Append("{\"dir\":").Append(DesignScene.Q(s.Dir)).Append(",\"size\":").Append(ShipDesign.S(s.Size)).Append(",\"snap\":").Append(s.Snap ? "true" : "false").Append(",\"length\":").Append(ShipDesign.S(s.Length)).Append(",\"joints\":").Append(DesignScene.Q(s.Joints)).Append(",\"deckPiece\":").Append(ShipDesign.S(s.DeckPiece))
          .Append(",\"limit\":").Append(DesignScene.Q(s.Limit)).Append(",\"limitSize\":[").Append(ShipDesign.S(l)).Append(',').Append(ShipDesign.S(w)).Append("],\"cuts\":[");
        for (var i = 0; i < s.Cuts.Count; i++)
        {
            var c = s.Cuts[i];
            sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(c.Id).Append(",\"hull\":").Append(c.Hull).Append(",\"dir\":").Append(DesignScene.Q(c.Dir)).Append(",\"at\":").Append(ShipDesign.S(ToDesign(d, c.Hull, c.Dir, c.At))).Append(",\"auto\":false}");
        }
        sb.Append("],\"lines\":[");
        for (var i = 0; i < r.Lines.Count; i++)
        {
            var k = r.Lines[i];
            sb.Append(i > 0 ? "," : "").Append("{\"hull\":").Append(k.Hull).Append(",\"dir\":").Append(DesignScene.Q(k.Dir)).Append(",\"at\":").Append(ShipDesign.S(ToDesign(d, k.Hull, k.Dir, k.At))).Append(",\"auto\":").Append(k.Cut == 0 ? "true" : "false");
            if (k.Cut != 0)
                sb.Append(",\"id\":").Append(k.Cut);
            sb.Append('}');
        }
        sb.Append("],\"pieces\":[");
        for (var i = 0; i < r.Pieces.Count; i++)
        {
            var p = r.Pieces[i];
            sb.Append(i > 0 ? "," : "").Append("{\"id\":").Append(DesignScene.Q(p.Id)).Append(",\"hull\":").Append(p.Hull).Append(",\"copy\":").Append(p.Copy)
              .Append(",\"side\":").Append(p.Side < 0 ? "\"p\"" : "\"s\"").Append(",\"band\":").Append(p.Band)
              .Append(",\"z0\":").Append(ShipDesign.S(p.Z0World)).Append(",\"z1\":").Append(ShipDesign.S(p.Z0World + p.Z1 - p.Z0))
              .Append(",\"k0\":").Append(p.K0).Append(",\"k1\":").Append(p.K1).Append(",\"len\":").Append(ShipDesign.S(p.Len)).Append(",\"w\":").Append(ShipDesign.S(p.Width))
              .Append(",\"fits\":").Append(DesignScene.Q(p.Fits)).Append(",\"key\":").Append(DesignScene.Q(p.Key)).Append(",\"why\":").Append(DesignScene.Q(p.Why)).Append(",\"outline\":");
            Outline(p, sb);
            sb.Append(",\"mesh\":");
            Mesh(p, sb);
            sb.Append('}');
        }
        sb.Append("],\"count\":").Append(r.Pieces.Count).Append(",\"tooBig\":").Append(r.TooBig).Append(",\"decks\":");
        DecksJson(r, sb);
        sb.Append(",\"deckRuns\":");
        DeckRunsJson(r, sb);
        sb.Append(",\"deckCount\":").Append(r.Decks.Count).Append('}');
    }

    /// <summary>A cut's place from hull-local (as kept) to design metres (as the scene and the commands give it): a height adds the body's y, a z its z.</summary>
    public static double ToDesign(ShipDesign d, int hull, string dir, double at) => d.Hull(hull) is { } h ? at + (dir == "h" ? h.Y : h.Z) : at;

    public static double FromDesign(ShipDesign d, int hull, string dir, double at) => d.Hull(hull) is { } h ? at - (dir == "h" ? h.Y : h.Z) : at;

    // ---------- hand cuts clear of the pieces on the hull

    /// <summary>
    /// A hand cut moved clear of the pieces on its body's skin (a gun, a drive, a window, a socket: a cut never goes through one), to the
    /// nearest clear place; the piece it moved off, or null. Its reach round a piece is the piece's size (1 m at size 1) plus 0.3 m.
    /// </summary>
    public static string? Clear(ShipDesign d, SliceCut c)
    {
        var h = d.Hull(c.Hull);
        if (h is null)
            return null;
        var spans = new List<(double Lo, double Hi, string Kind)>();
        foreach (var p in d.Pieces)
            if (p.Hull == h.Id && p.Surface == "skin")
            {
                var r = Math.Max(0.5, p.Size) + 0.3;
                var at = c.Dir == "v" ? p.Z : h.OnSkin(p.Z, p.T, p.Side).Y;
                spans.Add((at - r, at + r, p.Kind));
            }
        string? hit = null;
        for (var pass = 0; pass < 8; pass++)
        {
            var inside = spans.FirstOrDefault(sp => c.At > sp.Lo && c.At < sp.Hi);
            if (inside.Kind is null)
                break;
            hit ??= inside.Kind;
            c.At = c.At - inside.Lo < inside.Hi - c.At ? inside.Lo : inside.Hi;
        }
        return hit;
    }

    // ---------- the sliced blueprint

    /// <summary>
    /// The pieces as a flat blueprint (call-of-slop-construct-blueprint/1, "NAME (sliced)"): each a plain Hull Section, the first standing alone
    /// and every other welded freeform onto it where it sat in the design (a key's frame: x and y as the design's, z from its front end; no
    /// turn). Keel bands first, then bow to stern, then upward. Null when nothing could be sliced, with why.
    /// </summary>
    public static string? Blueprint(ShipDesign d, out string why)
    {
        why = "";
        var r = Slice(d);
        var ps = r.Pieces.Where(p => p.Why.Length == 0).OrderBy(p => p.Band).ThenBy(p => p.Z0World).ThenBy(p => p.AY.Min()).ThenBy(p => p.Copy).ThenBy(p => p.Side).ToList();
        if (ps.Count == 0)
        {
            why = r.Pieces.Count == 0 ? "the design has no hull to slice" : "no piece is within a hull section's limits: " + r.Pieces[0].Why;
            return null;
        }
        var o = ps[0];
        var steps = new JsonArray();
        for (var i = 0; i < ps.Count; i++)
        {
            var p = ps[i];
            var st = new JsonObject { ["part"] = p.Key };
            if (i > 0)
                st["weld"] = new JsonObject
                {
                    ["on"] = 0,
                    ["pos"] = new JsonArray(Math.Round(p.X0 - o.X0, 4), Math.Round(p.Y0 - o.Y0, 4), Math.Round(p.Z0World - o.Z0World, 4)),
                    ["rot"] = new JsonArray(0, 0, 0, 1),
                };
            steps.Add(st);
        }
        var bp = new JsonObject
        {
            ["format"] = "call-of-slop-construct-blueprint/1",
            ["name"] = BlueprintName(d),
            ["description"] = $"{d.Name}'s skin in {ps.Count} hull sections, sliced in the Ship Designer ({(d.Slice.Dir == "h" ? "horizontal" : "vertical")} bands of {ShipDesign.S(d.Slice.Size)} m).",
            ["steps"] = steps,
        };
        if (ps.Count < r.Pieces.Count)
            why = $"{r.Pieces.Count - ps.Count} piece(s) past a hull section's limits were left out";
        return bp.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    public static string BlueprintName(ShipDesign d) => d.Name + " (sliced)";
}
