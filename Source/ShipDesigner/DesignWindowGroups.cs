namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Hull windows that touch merge into one (Karl, 2026-11-30: "merging windows together", a canopy made of window pieces). Two windows on
/// the same body (and copy, mirrored and paired alike) whose frames come within <see cref="WindowTouch"/> of each other, at less than
/// 75 degrees between their faces, are one group, and a mirrored window's twin counts as a window of its own, so one put at a nose with
/// Mirror on meets its twin across the centreline. A group is drawn as one glazed panel: the outline round all its windows' glass (the
/// convex hull, laid on the skin in a frame of their mean facing), one frame round that, one cut through the skin and one opening in the
/// wall of the room behind it. Each window still is a piece of its own (picked, dragged, deleted and saved alone): it draws the part of
/// the panel nearest its own middle, so a mirror of it draws its twin's part and the game takes each share as that piece's element.
/// The first window of a group (by id) gives the panel its glazing (depth, double, recess, reveal lining) and cuts the skin for it.
/// </summary>
public static partial class DesignScene
{
    /// <summary>How near two windows' frames come before the windows merge, metres.</summary>
    public const double WindowTouch = 0.1;

    /// <summary>A window in a group: its piece, whether it is that piece's mirrored twin, its flat place and its reach round its middle.</summary>
    public sealed record WinMember(Piece P, bool Twin, Place W, double R, int Room);

    private static double Dot3(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    private static double[] Norm3(double[] v)
    {
        var l = Math.Sqrt(Dot3(v, v));
        return l < 1e-9 ? [0, 1, 0] : [v[0] / l, v[1] / l, v[2] / l];
    }

    /// <summary>Every group of two or more touching hull windows in the design, each listed by piece id (a piece before its twin).</summary>
    public static List<List<WinMember>> WindowGroups(ShipDesign d)
    {
        // (kept for the build under the key of all it reads: the windows, the bodies' shapes and the rooms' plans)
        var key = new System.Text.StringBuilder();
        foreach (var p in d.Pieces)
            if (DesignWindowPieces.Is(p))
                key.Append(p.Id).Append(':').Append(p.Hull).Append(':').Append(p.ToJson().ToJsonString()).Append('|');
        if (key.Length == 0)
            return [];
        key.Append(Shapes(d)).Append('#').Append(Plans(d));
        var ks = key.ToString();
        if (Ctx.WinGroups is { } hit && hit.Key == ks)
            return hit.G;
        var groups = FindWindowGroups(d);
        Ctx.WinGroups = (ks, groups);
        Ctx.WinLaid.Clear();
        return groups;
    }

    private static List<List<WinMember>> FindWindowGroups(ShipDesign d)
    {
        var v = new List<WinMember>();
        foreach (var p in d.Pieces)
        {
            if (!DesignWindowPieces.Is(p) || p.Surface != "skin" || d.Hull(p.Hull) is not { } h || PieceKinds.Find(p.Kind) is not { } kind)
                continue;
            // A wrapped window keeps to itself (Sean, 2026-12-04: one touching another, or its own mirror at the middle, was drawn as its
            // share of a flat merged window over the wrapped hole): its glass follows the skin, which a merged window's plane can't.
            if (p.Wrap)
                continue;
            var w = Where(h, p);
            var r = DesignWindowPieces.Outline(p, DesignWindowPieces.FrameBand / p.Size).Max(q => Math.Sqrt(q.U * q.U + q.V * q.V)) * p.Size;
            // The room it opens into: windows into different rooms never merge (each room's wall is cut only for its own glass).
            var (cs, inward) = PieceGlass(h, p, kind);
            var room = PieceWindow(d, cs, inward, true).Room?.Id ?? 0;
            v.Add(new(p, false, w, r, room));
            if (p.Mirror)
            {
                var cx = h.CopyX(Math.Min(p.Copy, h.Copies - 1));
                var twinRoom = PieceWindow(d, [.. cs.Select(c => new[] { 2 * cx - c[0], c[1], c[2] })], [-inward[0], inward[1], inward[2]], true).Room?.Id ?? 0;
                v.Add(new(p, true, MirrorPlace(w, cx), r, twinRoom));
            }
        }
        var groups = new List<List<WinMember>>();
        if (v.Count < 2)
            return groups;
        var root = Enumerable.Range(0, v.Count).ToArray();
        int Find(int i) { while (root[i] != i) i = root[i] = root[root[i]]; return i; }
        for (var i = 0; i < v.Count; i++)
            for (var j = i + 1; j < v.Count; j++)
                if (Find(i) != Find(j) && Touch(d, v[i], v[j]))
                    root[Find(i)] = Find(j);
        foreach (var g in Enumerable.Range(0, v.Count).GroupBy(Find))
            if (g.Count() > 1)
                groups.Add([.. g.Select(i => v[i]).OrderBy(m => m.P.Id).ThenBy(m => m.Twin)]);
        return groups;
    }

    /// <summary>The group the window piece <paramref name="p"/> (not its twin) is in; null when it touches no other window.</summary>
    public static List<WinMember>? WindowGroupOf(ShipDesign d, Piece p)
    {
        if (!DesignWindowPieces.Is(p))
            return null;
        foreach (var g in WindowGroups(d))
            if (g.Any(m => m.P == p && !m.Twin))
                return g;
        return null;
    }

    /// <summary>What a window's mesh reads of the windows it is merged with, for its key (empty when it is alone).</summary>
    public static string WindowGroupKey(ShipDesign d, Piece p) =>
        WindowGroupOf(d, p) is { } g ? "|wg" + string.Join(',', g.Select(m => (m.Twin ? "~" : "") + m.P.ToJson().ToJsonString())) : "";

    private static bool Touch(ShipDesign d, WinMember a, WinMember b)
    {
        var (p, q) = (a.P, b.P);
        if (p.Hull != q.Hull || p.Mirror != q.Mirror || a.Room != b.Room || d.Hull(p.Hull) is not { } h)
            return false;
        if (Math.Min(p.Copy, h.Copies - 1) != Math.Min(q.Copy, h.Copies - 1) || (p.Pair && h.Copies == 2) != (q.Pair && h.Copies == 2))
            return false;
        if (Dot3(a.W.Y, b.W.Y) < 0.26)
            return false;
        double dx = a.W.O[0] - b.W.O[0], dy = a.W.O[1] - b.W.O[1], dz = a.W.O[2] - b.W.O[2];
        if (Math.Sqrt(dx * dx + dy * dy + dz * dz) > a.R + b.R + WindowTouch + 0.05)
            return false;
        return Reaches(a, b) || Reaches(b, a);

        // Whether a point of a's frame (grown by half the touch) lies in b's (grown so), near b's face.
        static bool Reaches(WinMember a, WinMember b)
        {
            var grow = DesignWindowPieces.FrameBand + WindowTouch / 2;
            var poly = DesignWindowPieces.Outline(b.P, grow / b.P.Size);
            var (sa, sb) = (a.P.Size, b.P.Size);
            foreach (var (u, v) in DesignWindowPieces.Outline(a.P, grow / sa))
            {
                var e = new double[3];
                for (var k = 0; k < 3; k++)
                    e[k] = a.W.O[k] + (a.W.X[k] * u + a.W.Z[k] * v) * sa - b.W.O[k];
                if (Math.Abs(Dot3(e, b.W.Y)) < 0.5 && DesignWindowPieces.Inside(poly, Dot3(e, b.W.X) / sb, Dot3(e, b.W.Z) / sb))
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// A group's merged window as <paramref name="p"/>'s share of it (<see cref="LayWindow"/>; the whole of it for a null piece): the
    /// outline round every member's glass in a frame of their mean facing (metres, round its middle), laid along the way its members share
    /// out of their room's wall, or along that facing when they differ.
    /// </summary>
    private static WindowLay GroupLay(ShipDesign d, List<WinMember> g, Piece? p)
    {
        // The panel is laid once a build (and kept while its windows, the shapes and the plans stand: WindowGroups clears it), each
        // member's share a copy of it with its own filter, the skin grid shared (Laid).
        var key = string.Join(',', g.Select(m => m.P.Id + (m.Twin ? "~" : "")));
        var lay = Ctx.WinLaid.TryGetValue(key, out var hit) ? hit : null;
        if (lay is null)
        {
            if (Ctx.WinLaid.Count >= 64)
                Ctx.WinLaid.Clear();
            Ctx.WinLaid[key] = lay = GroupLayBase(d, g);
        }
        var me = p is null ? -1 : g.FindIndex(m => m.P == p && !m.Twin);
        if (me < 0)
            return lay;
        var mids = lay.Mids;
        var share = lay.Copy();
        share.Mine = (u, v) =>
        {
            // Its share: the part of the panel nearer its own middle than any other member's.
            var best = 0;
            var bd = double.MaxValue;
            for (var i = 0; i < mids.Length; i++)
            {
                var dd = (u - mids[i].U) * (u - mids[i].U) + (v - mids[i].V) * (v - mids[i].V);
                if (dd < bd - 1e-9)
                    (best, bd) = (i, dd);
            }
            return best == me;
        };
        return share;
    }

    private static WindowLay GroupLayBase(ShipDesign d, List<WinMember> g)
    {
        var lead = g[0].P;
        var h = d.Hull(lead.Hull)!;
        var kind = PieceKinds.Find(lead.Kind)!;
        // The frame: the members' mean facing, Z as near the first one's as it can be, its middle the members' to start with.
        double[] ys = [0, 0, 0], o0 = [0, 0, 0];
        foreach (var m in g)
            for (var k = 0; k < 3; k++)
                (ys[k], o0[k]) = (ys[k] + m.W.Y[k], o0[k] + m.W.O[k] / g.Count);
        var y = Norm3(ys);
        var zr = g[0].W.Z;
        var zd = Dot3(zr, y);
        var z = Norm3([zr[0] - zd * y[0], zr[1] - zd * y[1], zr[2] - zd * y[2]]);
        var x = Cross(y, z);
        // Every member's glass outline on that plane, and the convex hull round them all.
        var pts = new List<(double U, double V)>();
        foreach (var m in g)
            foreach (var (u, v) in DesignWindowPieces.Outline(m.P))
            {
                var e = new double[3];
                for (var k = 0; k < 3; k++)
                    e[k] = m.W.O[k] + (m.W.X[k] * u + m.W.Z[k] * v) * m.P.Size - o0[k];
                pts.Add((Dot3(e, x), Dot3(e, z)));
            }
        var hull = Hull2(pts);
        // Its middle (the hull's centroid), so the rings laid from it reach every rim point inside the outline.
        double a2 = 0, cu = 0, cv = 0;
        for (var i = 0; i < hull.Count; i++)
        {
            var (s, t) = (hull[i], hull[(i + 1) % hull.Count]);
            var c = s.U * t.V - t.U * s.V;
            (a2, cu, cv) = (a2 + c, cu + (s.U + t.U) * c, cv + (s.V + t.V) * c);
        }
        if (Math.Abs(a2) > 1e-9)
            (cu, cv) = (cu / (3 * a2), cv / (3 * a2));
        else
            (cu, cv) = (hull.Average(q => q.U), hull.Average(q => q.V));
        var o = new double[3];
        for (var k = 0; k < 3; k++)
            o[k] = o0[k] + x[k] * cu + z[k] * cv;
        for (var i = 0; i < hull.Count; i++)
            hull[i] = (hull[i].U - cu, hull[i].V - cv);
        var rim = RimEvery(hull, 0.1);
        var outer = Offset(rim, g.Max(m => m.P.FrameW)); // (its members' widest frame, Sean 2026-12-04)
        var w = new Place(o, x, y, z);
        // The way out: the members' own when they share one (straight out of one room's wall), else the mean facing.
        double[]? ray = null, along = null, upv = null;
        var shared = true;
        foreach (var m in g)
        {
            var (ro, ra, ru) = PieceRay(d, h, m.P, kind);
            if (m.Twin)
            {
                ro = new[] { -ro[0], ro[1], ro[2] };
                ra = ra is null ? null : new[] { -ra[0], ra[1], ra[2] };
                ru = ru is null ? null : new[] { -ru[0], ru[1], ru[2] };
            }
            if (ray is null)
                (ray, along, upv) = (ro, ra, ru);
            else if (Math.Abs(ray[0] - ro[0]) + Math.Abs(ray[1] - ro[1]) + Math.Abs(ray[2] - ro[2]) > 1e-6)
                shared = false;
        }
        if (!shared || along is null || upv is null)
            (ray, along, upv) = (y, null, null);
        double u0 = rim.Min(q => q.U), u1 = rim.Max(q => q.U), v0 = rim.Min(q => q.V), v1 = rim.Max(q => q.V);
        var ext = rim.Max(q => Math.Max(Math.Abs(q.U), Math.Abs(q.V)));
        List<double[]> Box(double back)
        {
            var cs = new List<double[]>();
            foreach (var (bu, bv) in new[] { (u0, v0), (u1, v0), (u1, v1), (u0, v1) })
            {
                var c = new double[3];
                for (var k = 0; k < 3; k++)
                    c[k] = o[k] - y[k] * lead.Recess + x[k] * bu + z[k] * bv + y[k] * back * lead.Size;
                cs.Add(c);
            }
            return cs;
        }
        var lay = new WindowLay
        {
            Hull = h, W = w, S = 1, Ray = ray!, Along = along, Up = upv, Reach = Math.Max(0.8, 0.6 * ext + 0.4),
            Recess = lead.Recess, Depth = Math.Max(0.05, lead.Depth), Proud = 0.12 * lead.Size, Double = lead.Double, Boxy = false, RevealClad = lead.RevealClad,
            Rim = rim, Outer = outer, U0 = u0, U1 = u1, V0 = v0, V1 = v1, Ext = ext,
            Corners = Box(0), Opens = PieceWindow(d, Box(0), [-y[0], -y[1], -y[2]], true),
            Inner = Box(-(Math.Max(lead.Depth / Math.Max(0.05, lead.Size), 0.05) + 0.06)),
            Own = [.. g.Select(m => m.P).Distinct()],
            InnerW = g.Any(m => m.P.InnerFrame) ? g.Max(m => m.P.FrameW) : 0,
        };
        lay.Mids = [.. g.Select(m =>
        {
            var e = new double[3];
            for (var k = 0; k < 3; k++)
                e[k] = m.W.O[k] - o[k];
            return (Dot3(e, x), Dot3(e, z));
        })];
        return lay;
    }

    /// <summary>
    /// The cut a window piece makes through its skin when it is in a group: the whole merged outline for the group's first window (in the
    /// cut's own frame, and the slice along it the skin lies in when the panel curves past the plain cut's reach), nothing for the others.
    /// False when it is in no group (its own cut, <see cref="PieceCut"/>).
    /// </summary>
    public static bool GroupCut(ShipDesign d, Piece p, out (Place W, double Hx, double Hz, List<(double U, double V)> Poly, (double Lo, double Hi)? Band)? cut)
    {
        cut = null;
        if (WindowGroupOf(d, p) is not { } g)
            return false;
        if (g[0].P != p || g[0].Twin)
            return true;
        var l = GroupLay(d, g, null);
        var poly = new List<(double U, double V)>(l.Rim.Count);
        Place cw;
        if (l.Along is { } al && l.Up is { } up)
        {
            foreach (var (u, v) in l.Rim)
            {
                var c = new double[3];
                for (var k = 0; k < 3; k++)
                    c[k] = l.W.X[k] * u + l.W.Z[k] * v;
                poly.Add((Dot3(c, al), Dot3(c, up)));
            }
            cw = new Place(l.W.O, al, l.Ray, up);
        }
        else
        {
            poly.AddRange(l.Rim);
            cw = l.W;
        }
        DesignWindowPieces.Ccw(poly);
        // How far along the cut's axis the skin under it lies (a sample of the rim and the middle): a slice when past the plain cut's 0.3 m.
        double lo = double.MaxValue, hi = double.MinValue;
        var stepK = Math.Max(1, l.Rim.Count / 24);
        for (var k = -1; k < l.Rim.Count; k += k < 0 ? 1 : stepK)
        {
            var (u, v) = k < 0 ? (0.0, 0.0) : l.Rim[k];
            var t = LaySkin(l.Hull!, l, u, v);
            if (double.IsNaN(t))
                continue;
            var n = t;
            for (var c = 0; c < 3; c++)
                n += (l.W.X[c] * u + l.W.Z[c] * v) * cw.Y[c];
            (lo, hi) = (Math.Min(lo, n), Math.Max(hi, n));
        }
        (double, double)? band = lo <= hi && (lo < -0.25 || hi > 0.25) ? (lo - 0.3, hi + 0.3) : null;
        cut = (cw, poly.Max(q => Math.Abs(q.U)), poly.Max(q => Math.Abs(q.V)), poly, band);
        return true;
    }

    /// <summary>The convex hull of points, counter-clockwise (monotone chain).</summary>
    private static List<(double U, double V)> Hull2(List<(double U, double V)> pts)
    {
        var s = pts.Distinct().OrderBy(q => q.U).ThenBy(q => q.V).ToList();
        if (s.Count < 3)
            return s;
        static double X((double U, double V) o, (double U, double V) a, (double U, double V) b) => (a.U - o.U) * (b.V - o.V) - (a.V - o.V) * (b.U - o.U);
        var h = new List<(double U, double V)>();
        foreach (var q in s)
        {
            while (h.Count >= 2 && X(h[^2], h[^1], q) <= 1e-12) h.RemoveAt(h.Count - 1);
            h.Add(q);
        }
        var lower = h.Count + 1;
        for (var i = s.Count - 2; i >= 0; i--)
        {
            while (h.Count >= lower && X(h[^2], h[^1], s[i]) <= 1e-12) h.RemoveAt(h.Count - 1);
            h.Add(s[i]);
        }
        h.RemoveAt(h.Count - 1);
        return h;
    }

    /// <summary>A closed outline with points put in along each side, none more than <paramref name="step"/> apart (its corners kept).</summary>
    private static List<(double U, double V)> RimEvery(List<(double U, double V)> poly, double step)
    {
        var r = new List<(double U, double V)>();
        for (var i = 0; i < poly.Count; i++)
        {
            var (a, b) = (poly[i], poly[(i + 1) % poly.Count]);
            var n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((b.U - a.U) * (b.U - a.U) + (b.V - a.V) * (b.V - a.V)) / step));
            for (var j = 0; j < n; j++)
                r.Add((a.U + (b.U - a.U) * j / n, a.V + (b.V - a.V) * j / n));
        }
        return r;
    }

    /// <summary>A convex counter-clockwise outline grown out by <paramref name="by"/> point for point (mitred at its corners, at most 3x).</summary>
    private static List<(double U, double V)> Offset(List<(double U, double V)> poly, double by)
    {
        var r = new List<(double U, double V)>(poly.Count);
        for (var i = 0; i < poly.Count; i++)
        {
            var (p, a, b) = (poly[(i + poly.Count - 1) % poly.Count], poly[i], poly[(i + 1) % poly.Count]);
            // Each side's outward normal (to the right of a counter-clockwise run).
            static (double, double) N((double U, double V) s, (double U, double V) t)
            {
                double eu = t.U - s.U, ev = t.V - s.V, l = Math.Max(1e-12, Math.Sqrt(eu * eu + ev * ev));
                return (ev / l, -eu / l);
            }
            var (n0u, n0v) = N(p, a);
            var (n1u, n1v) = N(a, b);
            double mu = n0u + n1u, mv = n0v + n1v, ml = Math.Sqrt(mu * mu + mv * mv);
            if (ml < 1e-9)
                (mu, mv, ml) = (n1u, n1v, 1);
            (mu, mv) = (mu / ml, mv / ml);
            var cos = Math.Max(1 / 3.0, mu * n1u + mv * n1v);
            r.Add((a.U + mu * by / cos, a.V + mv * by / cos));
        }
        return r;
    }
}
