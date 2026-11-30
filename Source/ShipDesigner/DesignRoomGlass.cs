using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A room's glass walls (Karl, 2026-11-30: cockpit glass that fits the interior system, "being able to make tight cockpit spaces"; it
/// replaced the hull wraparound window): a band of flat framed panes on the walls picked, from <see cref="Sill"/> over the floor to
/// <see cref="Head"/> under the ceiling. Each pane's corners are cast straight out of its wall to the skin, so the glass lies on the hull
/// (a raked nose gives a raked windscreen, a curved side glass leaning in) and always lines up with the room's floor, ceiling and corners.
/// A box room's wall opening is lined out to the glass by a sleeve; a room out to the hull has the skin for its wall, so its lining just
/// opens. Saved on the room: moving, resizing or deleting it carries its glass. The canopy (<see cref="Canopy"/>) is a bubble over a small
/// room's roof instead (DesignRoomCanopy.cs).
/// </summary>
public sealed class RoomGlass
{
    /// <summary>The walls that can be glazed, as a room's extensions name them: z0 fore (down on a Stacked ship), x0 port, x1 starboard, z1 aft.</summary>
    public static readonly string[] Sides = ["z0", "x0", "x1", "z1"];
    public const double MaxSill = 2.5, MaxHead = 1.5, MinPane = 0.4, MaxPane = 4, MinPost = 0.03, MaxPost = 0.3, MaxWrap = 30;
    public const double MinCanopyH = 0.3, MaxCanopyH = 2.5, MinCanopyFrame = 0.03, MaxCanopyFrame = 0.3;
    public const int MaxRibs = 8;

    public List<string> On = [];   // the glazed walls (Sides)
    public double Wrap = 1.5;      // how far the side glass runs aft from a glazed fore wall (or fore from a glazed aft one), m; 0: the whole wall
    public double Sill = 0.9;      // the glass's foot over the floor (console height), m
    public double Head = 0.15;     // how far under the ceiling the glass stops, m
    public double Pane = 1.2;      // the panes' width, as near as divides each wall evenly, m
    public double Post = 0.08;     // the posts', sill's and header's width, m
    // The canopy (Karl, 2026-11-30, a fighter's bubble canopy for the smallest ships): DesignRoomCanopy.cs.
    public bool Canopy;
    public double CanopyH = 0.7;      // its crown over the skin, m
    public double CanopyPoint = 0.5;  // 0..1: how far forward it pinches in to a point
    public int Ribs = 2;              // frame hoops across it
    public double CanopyFrame = 0.07; // its frame's width, m

    public bool Walls => On.Count > 0;
    public bool Any => On.Count > 0 || Canopy;

    public JsonObject ToJson() => new()
    {
        ["on"] = new JsonArray([.. On.Select(s => (JsonNode)s)]), ["wrap"] = ShipDesign.R(Wrap), ["sill"] = ShipDesign.R(Sill), ["head"] = ShipDesign.R(Head),
        ["pane"] = ShipDesign.R(Pane), ["post"] = ShipDesign.R(Post), ["canopy"] = Canopy, ["canopyH"] = ShipDesign.R(CanopyH),
        ["canopyPoint"] = ShipDesign.R(CanopyPoint), ["ribs"] = Ribs, ["canopyFrame"] = ShipDesign.R(CanopyFrame),
    };

    /// <summary>Takes the settings in <paramref name="o"/> that are there, each clamped (a saved room and the editor's set both come here).
    /// "on" replaces the glazed walls; "side" with "glazed" turns one wall on or off.</summary>
    public void Set(JsonObject o)
    {
        static double F(JsonNode? n, double or) => n is null ? or : (double)n;
        if (o["on"] is JsonArray a)
            On = [.. Sides.Where(s => a.Any(n => (string?)n == s))];
        if ((string?)o["side"] is { } side && Sides.Contains(side) && o["glazed"] is not null)
        {
            On.Remove(side);
            if ((bool)o["glazed"]!)
                On.Add(side);
            On = [.. Sides.Where(On.Contains)];
        }
        Wrap = Math.Clamp(F(o["wrap"], Wrap), 0, MaxWrap);
        Sill = Math.Clamp(F(o["sill"], Sill), 0, MaxSill);
        Head = Math.Clamp(F(o["head"], Head), 0, MaxHead);
        Pane = Math.Clamp(F(o["pane"], Pane), MinPane, MaxPane);
        Post = Math.Clamp(F(o["post"], Post), MinPost, MaxPost);
        Canopy = (bool?)o["canopy"] ?? Canopy;
        CanopyH = Math.Clamp(F(o["canopyH"], CanopyH), MinCanopyH, MaxCanopyH);
        CanopyPoint = Math.Clamp(F(o["canopyPoint"], CanopyPoint), 0, 1);
        Ribs = Math.Clamp((int?)o["ribs"] ?? Ribs, 0, MaxRibs);
        CanopyFrame = Math.Clamp(F(o["canopyFrame"], CanopyFrame), MinCanopyFrame, MaxCanopyFrame);
    }

    public string Key => !Any ? "" :
        $"{string.Join(',', On)}:{Wrap:R}:{Sill:R}:{Head:R}:{Pane:R}:{Post:R}:{Canopy}:{CanopyH:R}:{CanopyPoint:R}:{Ribs}:{CanopyFrame:R}";

    public RoomGlass Clone()
    {
        var g = (RoomGlass)MemberwiseClone();
        g.On = [.. On];
        return g;
    }
}

/// <summary>A room's glass walls laid (<see cref="RoomGlass"/>): the panes, the walls it refused and why, its openings in the room's walls.</summary>
public static partial class DesignScene
{
    private static double[] WrAdd(double[] a, double[] b, double s = 1) => [a[0] + b[0] * s, a[1] + b[1] * s, a[2] + b[2] * s];
    private static double WrDot3(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    private static double[] WrCross3(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
    private static (double, double, double) WrTp(double[] v) => (v[0], v[1], v[2]);

    /// <summary>The size of the quads a skin facet that a room's glass reaches is cut in before the glass's cuts take their bites (m).</summary>
    private const double GlassFacetStep = 0.25;

    /// <summary>A mesh's panes and the rest apart (the page's glass and frame).</summary>
    public static (DesignMesh Solid, DesignMesh Glass) SplitPanes(DesignMesh m)
    {
        var (a, b) = (new DesignMesh(), new DesignMesh());
        for (var t = 0; t < m.Tris; t++)
        {
            var o = m.InPane(t) ? b : a;
            o.P.AddRange(m.P.GetRange(t * 9, 9));
            o.C.AddRange(m.C.GetRange(t * 9, 9));
        }
        return (a, b);
    }

    /// <summary>How far past a box room's wall its glass may lie on the skin (m): beyond it the sleeve would be a tunnel (Karl, 2026-11-30).</summary>
    public const double GlassReach = 1.0;

    /// <summary>Each pane's grid of points on the skin, each way (<see cref="GlassPane.Grid"/>).</summary>
    public const int GlassSub = 8;

    /// <summary>How far past a room out to the hull's box its glass looks for the skin (m).</summary>
    public const double GlassReachToHull = 8;

    /// <summary>One pane: its corners on the skin (G) and on its wall (F), each round as foot-start, foot-end, top-end, top-start; its
    /// wall's outward axis normal (N), the body its glass lies on, and whether it starts or ends its wall's band.</summary>
    public sealed class GlassPane
    {
        public double[][] G = new double[4][], F = new double[4][];
        /// <summary>Its glass on the skin as a grid (<see cref="GlassSub"/> + 1 each way: [along][up]), so it follows the skin's curve and
        /// meets the skin's cut edge all round.</summary>
        public double[][][] Grid = [];
        public double[] N = new double[3];
        public int Hull;
        public string Side = "";
        public bool First, Last;
    }

    public sealed class GlassLay
    {
        public List<GlassPane> Panes = [];
        public List<(string Side, string Why)> Refused = [];
        public List<double[]> Ways = [];
        public bool Canopy; // (DesignRoomCanopy.cs lays its own)
    }

    /// <summary>A wall's name as the panel shows it.</summary>
    public static string GlassSideName(ShipDesign d, string side) => side switch
    {
        "x0" => "port", "x1" => "starboard", "z0" => d.Stacked ? "bottom" : "fore", _ => d.Stacked ? "top" : "aft",
    };

    /// <summary>What the room's glass is laid from: its box, its glass, the bodies' shapes and the other rooms' boxes (what stands in the way).</summary>
    private static string GlassKey(ShipDesign d, Room r)
    {
        var k = new StringBuilder();
        k.Append(r.Id).Append(':').Append(string.Join(',', d.Box(r).Select(v => v.ToString("R")))).Append(':').Append(r.ToHull).Append(':').Append(r.Group).Append(':').Append(r.Glass.Key);
        k.Append(d.Stacked ? "|S" : "|A");
        foreach (var h in d.Hulls)
            k.Append('|').Append(h.ShapeKey());
        foreach (var o in d.Rooms)
            if (o != r)
                k.Append('/').Append(o.Id).Append(':').Append(o.Group).Append(':').Append(string.Join(',', d.Box(o).Select(v => v.ToString("R"))));
        return k.ToString();
    }

    /// <summary><see cref="LayGlass"/>, kept under <see cref="GlassKey"/>.</summary>
    public static GlassLay GlassOnce(ShipDesign d, Room r)
    {
        if (!r.Glass.Walls)
            return new GlassLay();
        var key = GlassKey(d, r);
        var laid = Ctx.GlassLaid;
        if (laid.TryGetValue(r.Id, out var hit) && hit.Key == key)
            return hit.L;
        if (laid.Count > 256)
            laid.Clear();
        var l = LayGlass(d, r);
        laid[r.Id] = (key, l);
        return l;
    }

    private static bool InAnyHull(ShipDesign d, double[] p, out int hull)
    {
        hull = 0;
        var best = 0.0;
        foreach (var h in d.Hulls)
            if (h.Depth(p[0], p[1], p[2]) is var dp && dp > best)
                (best, hull) = (dp, h.Id);
        return best > 0;
    }

    /// <summary>
    /// Lays a room's glass walls: each glazed wall's band (from the sill to the head, along the wall, the side walls only as far as
    /// <see cref="RoomGlass.Wrap"/> from a glazed end) cut into even panes, each corner cast straight out of the wall to where it leaves the
    /// skin. A wall whose skin is out of reach, or with another room behind it, is refused and says why.
    /// </summary>
    public static GlassLay LayGlass(ShipDesign d, Room r)
    {
        var lay = new GlassLay();
        var g = r.Glass;
        if (!g.Walls || d.Rooms.All(q => q != r))
            return lay;
        var b = d.Box(r);
        int ax = 0, al = d.Stacked ? 1 : 2, up = d.Stacked ? 2 : 1;
        double fl = d.Stacked ? b[5] : b[2], ce = d.Stacked ? b[4] : b[3], dir = d.Stacked ? -1 : 1;
        double x0 = b[0], x1 = b[1], l0 = d.Stacked ? b[2] : b[4], l1 = d.Stacked ? b[3] : b[5];
        var height = Math.Abs(ce - fl);
        double u0 = g.Sill, u1 = height - g.Head;
        if (u1 - u0 < 0.2)
        {
            foreach (var s in g.On)
                lay.Refused.Add((s, "its glass is under 20 cm tall: lower the sill or raise the head"));
            return lay;
        }
        var reach = r.ToHull ? GlassReachToHull : GlassReach;
        var others = d.Rooms.Where(o => o != r && (r.Group == 0 || o.Group != r.Group)).Select(d.Box).ToList();
        foreach (var side in g.On)
        {
            var n = side[0] == 'x' ? ax : al;
            double sgn = side[1] == '0' ? -1 : 1;
            var a = n == ax ? al : ax;
            var face = n == ax ? (sgn < 0 ? x0 : x1) : (sgn < 0 ? l0 : l1);
            double s0, s1;
            if (a == ax)
                (s0, s1) = (x0, x1);
            else
            {
                (s0, s1) = (l0, l1);
                if (g.Wrap > 0 && g.On.Contains("z0"))
                    s1 = Math.Min(l1, l0 + g.Wrap);
                else if (g.Wrap > 0 && g.On.Contains("z1"))
                    s0 = Math.Max(l0, l1 - g.Wrap);
            }
            if (s1 - s0 < 0.2)
            {
                lay.Refused.Add((side, "its wall is too short for glass"));
                continue;
            }
            var np = Math.Clamp((int)Math.Round((s1 - s0) / g.Pane), 1, 40);
            var nrm = new double[3];
            nrm[n] = sgn;
            double[] At(double s, double u, double off)
            {
                var p = new double[3];
                p[n] = face + off;
                p[a] = s;
                p[up] = fl + dir * u;
                return p;
            }
            // Each corner of the grid (np + 1 along, foot and top) cast out of the wall to the skin.
            const int S = GlassSub;
            int ni = np * S + 1, nj = S + 1;
            var gs = new double[ni, nj][];
            var fs = new double[ni, nj][];
            var hulls = new int[ni, nj];
            string? why = null;
            var far = 0.0;
            for (var i = 0; i < ni && why is null; i++)
                for (var j = 0; j < nj && why is null; j++)
                {
                    var s = s0 + (s1 - s0) * i / (ni - 1);
                    var u = u0 + (u1 - u0) * j / (nj - 1);
                    fs[i, j] = At(s, u, 0);
                    var start = At(s, u, -sgn * 0.05);
                    if (!InAnyHull(d, start, out var hl))
                    {
                        // The wall stands out of the skin here (a raked nose behind a room's end, a hull narrowing past its side): the
                        // room's wall there is the skin, so the glass goes in, back across the room to where the skin is.
                        double? inT = null;
                        var depth = Math.Max(0.2, (n == ax ? x1 - x0 : l1 - l0) * 0.75);
                        for (var t = 0.02; t <= depth + 1e-9; t += 0.02)
                        {
                            if (!InAnyHull(d, At(s, u, -sgn * t), out var h3))
                                continue;
                            double lo = t - 0.02, hi = t;
                            for (var it = 0; it < 12; it++)
                            {
                                var m = (lo + hi) / 2;
                                if (InAnyHull(d, At(s, u, -sgn * m), out _)) hi = m; else lo = m;
                            }
                            inT = hi;
                            hl = h3;
                            break;
                        }
                        if (inT is { } it2)
                        {
                            gs[i, j] = At(s, u, -sgn * it2);
                            far = Math.Max(far, it2); // (the wall's opening reaches back to it too: its ceiling opens there)
                            hulls[i, j] = hl;
                            continue;
                        }
                        // No skin across the room at this height (a roof lower than the glass's head here): down the wall onto the skin.
                        gs[i, j] = fs[i, j];
                        hulls[i, j] = 0;
                        for (var du = 0.02; du <= u - u0 + 1e-9; du += 0.02)
                        {
                            if (!InAnyHull(d, At(s, u - du, 0), out var h4))
                                continue;
                            double lo = du - 0.02, hi = du;
                            for (var it = 0; it < 12; it++)
                            {
                                var m = (lo + hi) / 2;
                                if (InAnyHull(d, At(s, u - m, 0), out _)) hi = m; else lo = m;
                            }
                            gs[i, j] = At(s, u - hi, 0);
                            hulls[i, j] = h4;
                            break;
                        }
                        continue;
                    }
                    double? hitT = null;
                    const double step = 0.02;
                    for (var t = step; t <= reach + 0.05 + 1e-9; t += step)
                    {
                        if (InAnyHull(d, At(s, u, -sgn * 0.05 + sgn * t), out var h2))
                        {
                            hl = h2;
                            continue;
                        }
                        double lo = t - step, hi = t;
                        for (var it = 0; it < 12; it++)
                        {
                            var m = (lo + hi) / 2;
                            if (InAnyHull(d, At(s, u, -sgn * 0.05 + sgn * m), out _)) lo = m; else hi = m;
                        }
                        hitT = hi - 0.05;
                        break;
                    }
                    if (hitT is not { } ht)
                    {
                        why = r.ToHull ? $"no skin within {GlassReachToHull:0} m of it" : $"the skin is more than {GlassReach:0.#} m beyond it: move the room out to the hull";
                        break;
                    }
                    ht = Math.Max(0, ht);
                    gs[i, j] = At(s, u, sgn * ht);
                    hulls[i, j] = hl;
                    far = Math.Max(far, ht);
                    // Another room between the wall and the skin: the glass would look into it.
                    var mid = At(s, u, sgn * ht / 2);
                    if (ht > 0.15 && others.Any(o => mid[0] > o[0] + 0.02 && mid[0] < o[1] - 0.02 && mid[1] > o[2] + 0.02 && mid[1] < o[3] - 0.02 && mid[2] > o[4] + 0.02 && mid[2] < o[5] - 0.02))
                        why = "another room is behind it";
                }
            if (why is not null)
            {
                lay.Refused.Add((side, why));
                continue;
            }
            for (var k = 0; k < np; k++)
            {
                int i0 = k * S, i1 = (k + 1) * S;
                var p = new GlassPane { Side = side, First = k == 0, Last = k == np - 1, N = nrm };
                (p.G[0], p.G[1], p.G[2], p.G[3]) = (gs[i0, 0], gs[i1, 0], gs[i1, S], gs[i0, S]);
                (p.F[0], p.F[1], p.F[2], p.F[3]) = (fs[i0, 0], fs[i1, 0], fs[i1, S], fs[i0, S]);
                p.Grid = new double[S + 1][][];
                for (var a2 = 0; a2 <= S; a2++)
                {
                    p.Grid[a2] = new double[S + 1][];
                    for (var j = 0; j <= S; j++)
                        p.Grid[a2][j] = gs[i0 + a2, j];
                }
                for (var a2 = i0; a2 <= i1 && p.Hull == 0; a2++)
                    for (var j = 0; j <= S && p.Hull == 0; j++)
                        p.Hull = hulls[a2, j];
                lay.Panes.Add(p);
            }
            // Its opening in the room's walls: a window's (DesignWindows.IsWindow), along the wall's whole band, out as far as the glass.
            var q = new double[9];
            q[n] = face;
            q[a] = (s0 + s1) / 2;
            q[up] = fl + dir * u0;
            q[3] = (s1 - s0) / 2;
            q[4] = u1 - u0;
            q[5] = 2;
            q[6] = n;
            q[7] = far + 0.35;
            q[8] = 1; // (IsGlassWay)
            lay.Ways.Add(q);
        }
        return lay;
    }

    /// <summary>A room's glass opening (not a hull window's): it opens a ceiling bent down onto the skin under the glass too.</summary>
    public static bool IsGlassWay(double[] q) => q.Length > 8 && q[8] > 0.5 && IsWindow(q);

    /// <summary>Every room's glass openings in the walls (with the windows': <see cref="WindowWays"/>).</summary>
    private static IEnumerable<double[]> GlassWays(ShipDesign d)
    {
        foreach (var r in d.Rooms)
        {
            if (r.Glass.Walls)
                foreach (var q in GlassOnce(d, r).Ways)
                    yield return q;
            if (r.Glass.Canopy && CanopyOnce(d, r) is { Ok: true } cl)
                foreach (var q in cl.Holes)
                    yield return q;
        }
    }

    /// <summary>A pane's outward normal, from its corners (the axis normal when it is flat in its wall).</summary>
    private static double[] PaneNormal(GlassPane p)
    {
        var nm = Unit(WrCross3(WrAdd(p.G[1], p.G[0], -1), WrAdd(p.G[3], p.G[0], -1)));
        if (WrDot3(nm, nm) < 0.5)
            return p.N;
        return WrDot3(nm, p.N) < 0 ? [-nm[0], -nm[1], -nm[2]] : nm;
    }

    /// <summary>
    /// A room's glass mesh in the ship's frame (its canopy's too: <see cref="CanopyDraw"/>): the panes (<see cref="DesignMesh.Panes"/>), the posts between them and at each band's ends,
    /// the sill and header along them standing proud of the glass, and (a box room) the sleeve lining its wall's opening out to the glass.
    /// </summary>
    public static DesignMesh GlassMesh(ShipDesign d, Room r)
    {
        var m = new DesignMesh();
        m.World();
        if (r.Glass.Canopy)
            CanopyDraw(d, r, m);
        var l = GlassOnce(d, r);
        if (l.Panes.Count == 0)
            return m;
        var g = r.Glass;
        var glass = DesignMesh.Hex(PieceKinds.Glow);
        var frame = DesignMesh.Hex(PieceKinds.Armour);
        var sleeve = DesignMesh.Hex(DesignRecess.RevealColour(r) is var rc && rc.Length == 7 ? rc : PieceKinds.Gun);
        const int S = GlassSub;
        m.Pane(() =>
        {
            foreach (var p in l.Panes)
                for (var i = 0; i < S; i++)
                    for (var j = 0; j < S; j++)
                        m.Quad(WrTp(p.Grid[i][j]), WrTp(p.Grid[i + 1][j]), WrTp(p.Grid[i + 1][j + 1]), WrTp(p.Grid[i][j + 1]), glass, false);
        });
        static double Len(double[] a, double[] b) => Math.Sqrt(WrDot3(WrAdd(a, b, -1), WrAdd(a, b, -1)));
        // A bar standing proud of the glass between two lines along it (a0..a1 and b0..b1), raised along the pane's normal, and closed
        // down to the glass on all four sides.
        void Bar(double[] a0, double[] a1, double[] b0, double[] b1, double[] nm, double rise)
        {
            double[] A0 = WrAdd(a0, nm, rise), A1 = WrAdd(a1, nm, rise), B0 = WrAdd(b0, nm, rise), B1 = WrAdd(b1, nm, rise);
            m.Quad(WrTp(A0), WrTp(A1), WrTp(B1), WrTp(B0), frame, false);
            m.Quad(WrTp(a0), WrTp(a1), WrTp(A1), WrTp(A0), frame, false);
            m.Quad(WrTp(b0), WrTp(b1), WrTp(B1), WrTp(B0), frame, false);
            m.Quad(WrTp(a0), WrTp(b0), WrTp(B0), WrTp(A0), frame, false);
            m.Quad(WrTp(a1), WrTp(b1), WrTp(B1), WrTp(A1), frame, false);
        }
        const double rise = 0.03;
        foreach (var p in l.Panes)
        {
            var nm = PaneNormal(p);
            var gr = p.Grid;
            var w = g.Post;
            // Each segment of the rim follows the skin: the sill along the foot, the header along the top (inset up or down the glass),
            // the posts up its two ends (inset along it: half a post between panes, a whole one at the band's end).
            for (var i = 0; i < S; i++)
            {
                double[] UpAt(int a) => Unit(WrAdd(gr[a][S], gr[a][0], -1));
                double fa = Math.Min(w, Len(gr[i][S], gr[i][0]) / 3), fb = Math.Min(w, Len(gr[i + 1][S], gr[i + 1][0]) / 3);
                Bar(gr[i][0], gr[i + 1][0], WrAdd(gr[i][0], UpAt(i), fa), WrAdd(gr[i + 1][0], UpAt(i + 1), fb), nm, rise);
                Bar(WrAdd(gr[i][S], UpAt(i), -fa), WrAdd(gr[i + 1][S], UpAt(i + 1), -fb), gr[i][S], gr[i + 1][S], nm, rise);
            }
            var wide = Len(p.G[1], p.G[0]);
            var pw = Math.Min(wide / 3, p.First ? w : w / 2);
            var pe = Math.Min(wide / 3, p.Last ? w : w / 2);
            for (var j = 0; j < S; j++)
            {
                double[] AlongAt(int jj, bool end) => end ? Unit(WrAdd(gr[S][jj], gr[S - 1][jj], -1)) : Unit(WrAdd(gr[1][jj], gr[0][jj], -1));
                Bar(gr[0][j], gr[0][j + 1], WrAdd(gr[0][j], AlongAt(j, false), pw), WrAdd(gr[0][j + 1], AlongAt(j + 1, false), pw), nm, rise + 0.005);
                Bar(WrAdd(gr[S][j], AlongAt(j, true), -pe), WrAdd(gr[S][j + 1], AlongAt(j + 1, true), -pe), gr[S][j], gr[S][j + 1], nm, rise + 0.005);
            }
        }
        // The sleeve: a box room's wall opening lined out to the glass (none in a room out to the hull, whose wall is the skin).
        if (!r.ToHull)
            foreach (var p in l.Panes)
            {
                var gr = p.Grid;
                // (the wall's point under a grid point: back along the wall's normal onto its face)
                double[] Face(double[] q) { var f = (double[])q.Clone(); var n = Math.Abs(p.N[0]) > 0.5 ? 0 : Math.Abs(p.N[1]) > 0.5 ? 1 : 2; f[n] = p.F[0][n]; return f; }
                void Strip(double[] a, double[] b)
                {
                    if (Len(a, Face(a)) < 0.01 && Len(b, Face(b)) < 0.01)
                        return;
                    m.Quad(WrTp(Face(a)), WrTp(Face(b)), WrTp(b), WrTp(a), sleeve, false);
                }
                for (var i = 0; i < S; i++)
                {
                    Strip(gr[i][0], gr[i + 1][0]); // (the sill's floor)
                    Strip(gr[i + 1][S], gr[i][S]); // (the head's roof)
                }
                for (var j = 0; j < S; j++)
                {
                    if (p.First)
                        Strip(gr[0][j + 1], gr[0][j]);
                    if (p.Last)
                        Strip(gr[S][j], gr[S][j + 1]);
                }
            }
        return m;
    }

    /// <summary>The cuts the glass walls lying on body <paramref name="h"/> make in its skin: one a pane, the outline of its four corners in
    /// its own plane.</summary>
    private static IEnumerable<Cutout> GlassCuts(ShipDesign d, HullBody h)
    {
        foreach (var r in d.Rooms)
        {
            if (!r.Glass.Walls)
                continue;
            foreach (var p in GlassOnce(d, r).Panes)
            {
                if (p.Hull != h.Id)
                    continue;
                var o = new double[3];
                foreach (var c in p.G)
                    (o[0], o[1], o[2]) = (o[0] + c[0] / 4, o[1] + c[1] / 4, o[2] + c[2] / 4);
                // (cut along the wall's normal, the way each grid point was cast out to the skin: the pane's outline then lies on the skin it
                // follows; along the pane's own tilted normal, a pane bent over a raked nose's top cut the roof behind it away)
                var nrm = p.N;
                var u = Unit(WrAdd(WrAdd(p.G[1], p.G[0], -1), WrAdd(p.G[2], p.G[3], -1)));
                u = Unit(WrAdd(u, nrm, -WrDot3(u, nrm)));
                var v = WrCross3(nrm, u);
                if (WrDot3(v, v) < 0.5)
                    continue;
                var poly = new List<(double U, double V)>();
                double lo = double.MaxValue, hi = double.MinValue;
                var gr = p.Grid;
                const int S = GlassSub;
                foreach (var c in p.G)
                {
                    var q = WrAdd(c, o, -1);
                    poly.Add((WrDot3(q, u), WrDot3(q, v)));
                }
                foreach (var row in gr)
                    foreach (var c in row)
                    {
                        var q = WrAdd(c, o, -1);
                        (lo, hi) = (Math.Min(lo, WrDot3(q, nrm)), Math.Max(hi, WrDot3(q, nrm)));
                    }
                _ = S;
                yield return new Cutout(o, u, nrm, v, Ccw(poly), 0, (lo - 0.2, hi + 0.1)) { GapSet = r.ToHull ? 0 : 0.04 }; // (a box room's sleeve meets the wider cut; a room out to the hull has none)
            }
        }
    }

    /// <summary>A cut's outline counter-clockwise, as <see cref="Cutout.Subtract"/> takes it (inside to the left of each edge).</summary>
    private static List<(double U, double V)> Ccw(List<(double U, double V)> poly)
    {
        double area = 0;
        for (var i = 0; i < poly.Count; i++)
            area += poly[i].U * poly[(i + 1) % poly.Count].V - poly[(i + 1) % poly.Count].U * poly[i].V;
        if (area < 0)
            poly.Reverse();
        return poly;
    }

    /// <summary>The text of the glass walls' cuts on body h, for its mesh key.</summary>
    private static string GlassCutKey(ShipDesign d, HullBody h)
    {
        var k = new StringBuilder();
        foreach (var r in d.Rooms)
            if (r.Glass.Walls && GlassOnce(d, r).Panes.Any(p => p.Hull == h.Id) || r.Glass.Canopy && CanopyOnce(d, r).Hull == h.Id)
                k.Append("^g").Append(r.Id).Append(':').Append(string.Join(',', d.Box(r).Select(v => v.ToString("R")))).Append(':').Append(r.Glass.Key).Append(r.ToHull ? ":h" : ""); // (out to the hull: no sleeve, so a tighter cut)
        return k.ToString();
    }

    /// <summary>Checks: a glazed wall that couldn't take its glass says why.</summary>
    private static void GlassChecks(ShipDesign d, Check c)
    {
        foreach (var r in d.Rooms)
        {
            if (r.Glass.Walls)
                foreach (var (side, why) in GlassOnce(d, r).Refused)
                    c.Issues.Add(new("warn", $"{Name(r)}'s {GlassSideName(d, side)} wall can't take glass: {why}", $"room:{r.Id}"));
            if (r.Glass.Canopy && CanopyOnce(d, r) is { Ok: false } cl)
                c.Issues.Add(new("warn", $"{Name(r)}'s canopy can't be laid: {cl.Why}", $"room:{r.Id}"));
        }
    }

    /// <summary>The scene's entry for a room's glass: the room's id, whether every glazed wall took its glass, its frame and its panes.</summary>
    private static string GlassJson(ShipDesign d, Room r)
    {
        var l = GlassOnce(d, r);
        var (solid, glass) = SplitPanes(GlassMesh(d, r));
        var t = new StringBuilder("{\"id\":").Append(r.Id).Append(",\"ok\":").Append(l.Refused.Count == 0 && (!r.Glass.Canopy || CanopyOnce(d, r).Ok) ? "true" : "false");
        var why = string.Join("; ", l.Refused.Select(x => $"{GlassSideName(d, x.Side)}: {x.Why}").Concat(r.Glass.Canopy && CanopyOnce(d, r) is { Ok: false } cl ? [cl.Why] : []));
        t.Append(",\"why\":").Append(Q(why)).Append(",\"mesh\":");
        solid.Write(t, Made("gs" + r.Id));
        t.Append(",\"glass\":");
        glass.Write(t, Made("gg" + r.Id));
        return t.Append('}').ToString();
    }
}
