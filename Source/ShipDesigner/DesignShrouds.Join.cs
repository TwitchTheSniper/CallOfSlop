namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Joined shrouds (engine shrouds brief 3): engines on the same skin face, Join neighbours on, the same style and size, parallel axes, whose
/// shrouds would touch or come within <see cref="JoinGap"/> D of each other, share one shroud. Its outline at every station is the hull of
/// the members' outlines there (a stadium for two, a rounded block for more), each engine keeps its own clear hole, and its length is the
/// group's longest. Petals and Cage never join. Each engine draws its own share, the part of the joined shroud nearer its axis than any
/// other member's (so a mirrored pair, each drawn at its own place, comes out mirrored, and each share's mass goes with its engine).
/// </summary>
public static partial class DesignShrouds
{
    /// <summary>Whether a style joins its neighbours'.</summary>
    public static bool Joins(string style) => style is Collar or Cowl or Boat or Box;

    /// <summary>How near (D) two shrouds may come apart and still join.</summary>
    public const double JoinGap = 0.25;

    /// <summary>A chevron rim's wall (D), in from the joined outline (the Fable look check, 2026-12-06: a 0.04 D rim on a joined Collar read as a
    /// thin fence round the engines).</summary>
    private const double RimW = 0.09;

    /// <summary>A joined group seen from one member: every member's axis in that member's frame (U, V; in D), this member first at the
    /// origin, and the group's length (D).</summary>
    private sealed record JoinGroup(List<(double X, double Y)> C, double L, List<Piece> Pieces);

    /// <summary>A piece's places: its own, its mirror's and its pair's (as DesignParts.Pieces lays its copies).</summary>
    private static List<DesignScene.Place> PlacesOf(HullBody h, Piece q)
    {
        var list = new List<DesignScene.Place> { DesignScene.Where(h, q) };
        static DesignScene.Place Mirror(DesignScene.Place w, double cx)
        {
            static double[] F(double[] v) => [-v[0], v[1], v[2]];
            return new DesignScene.Place([2 * cx - w.O[0], w.O[1], w.O[2]], F(w.X), F(w.Y), F(w.Z));
        }
        if (q.Mirror)
            list.Add(Mirror(list[0], h.CopyX(Math.Min(q.Copy, h.Copies - 1))));
        if (q.Pair && h.Copies == 2)
            for (int k = 0, n = list.Count; k < n; k++)
                list.Add(Mirror(list[k], 0));
        return list;
    }

    private static double OuterMax(string style, double l) =>
        Profile(style, l).Max(s => s.Ro) * (style == Box ? Math.Sqrt(1 + BoxFlat * BoxFlat) : 1);

    /// <summary>The group a piece's shroud at frame <paramref name="f"/> joins, or null when it stands alone.</summary>
    private static JoinGroup? GroupOf(ShipDesign d, HullBody h, Piece p, Frame f, double dm)
    {
        if (!Has(p) || !Joins(p.Shroud) || !p.ShroudJoin)
            return null;
        var cands = new List<((double X, double Y) C, Piece P, double L)>();
        foreach (var q in d.Pieces)
        {
            if (q.Hull != p.Hull || !Has(q) || !q.ShroudJoin || q.Shroud != p.Shroud || Math.Abs(Diameter(q) - dm) > 0.01 * dm)
                continue;
            var lq = Length(q) / dm;
            foreach (var w in PlacesOf(h, q))
            {
                var fq = FrameOf(d, h, q, w);
                if (Dot(fq.A, f.A) < 0.999)
                    continue;
                double[] rel = [fq.O[0] - f.O[0], fq.O[1] - f.O[1], fq.O[2] - f.O[2]];
                if (Math.Abs(Dot(rel, f.A)) > 0.05 * dm)
                    continue;
                var c = (Dot(rel, f.U) / dm, Dot(rel, f.V) / dm);
                if (c.Item1 * c.Item1 + c.Item2 * c.Item2 < 1e-8)
                    continue; // (itself)
                cands.Add((c, q, lq));
            }
        }
        var l0 = Length(p) / dm;
        var group = new List<((double X, double Y) C, Piece P, double L)> { ((0, 0), p, l0) };
        for (var i = 0; i < group.Count; i++)
            for (var j = cands.Count - 1; j >= 0; j--)
            {
                var (a, b) = (group[i], cands[j]);
                double dx = a.C.X - b.C.X, dy = a.C.Y - b.C.Y;
                if (Math.Sqrt(dx * dx + dy * dy) <= OuterMax(p.Shroud, a.L) + OuterMax(p.Shroud, b.L) + JoinGap)
                {
                    group.Add(b);
                    cands.RemoveAt(j);
                }
            }
        if (group.Count < 2)
            return null;
        return new JoinGroup([.. group.Select(g => g.C)], group.Max(g => g.L), [.. group.Select(g => g.P).Distinct()]);
    }

    /// <summary>What a piece's drawing follows of its neighbours' (DesignScene's mesh key): the pieces its shroud is joined with.</summary>
    public static string JoinKey(ShipDesign d, Piece p)
    {
        if (!Has(p) || !Joins(p.Shroud) || !p.ShroudJoin || d.Hull(p.Hull) is not { } h)
            return "";
        var dm = Diameter(p);
        var parts = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var w in PlacesOf(h, p))
            if (GroupOf(d, h, p, FrameOf(d, h, p, w), dm) is { } g)
                foreach (var q in g.Pieces)
                    if (q != p)
                        parts.Add(q.Id + ":" + q.ToJson().ToJsonString());
        return parts.Count == 0 ? "" : "|join " + string.Join(",", parts);
    }

    // ---- plane geometry (D, in a member's U, V)

    private static List<(double X, double Y)> Hull2(List<(double X, double Y)> pts)
    {
        pts.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        static double Cr((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<(double X, double Y)>(pts.Count + 1);
        foreach (var pass in new[] { 0, 1 })
        {
            var start = hull.Count;
            for (var i = 0; i < pts.Count; i++)
            {
                var q = pts[pass == 0 ? i : pts.Count - 1 - i];
                while (hull.Count >= start + 2 && Cr(hull[^2], hull[^1], q) <= 1e-12)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(q);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull; // (counter-clockwise)
    }

    /// <summary>A member's outline points at outer radius <paramref name="r"/> (D): a circle, or the Armoured box's octagon.</summary>
    private static IEnumerable<(double X, double Y)> Shape((double X, double Y) c, double r, bool box)
    {
        if (box)
        {
            var va = Math.Atan2(BoxFlat, 1);
            foreach (var q in new[] { va, Math.PI / 2 - va })
                for (var k = 0; k < 4; k++)
                {
                    var a = q + k * Math.PI / 2;
                    var rr = r * Oct(a);
                    yield return (c.X + rr * Math.Cos(a), c.Y + rr * Math.Sin(a));
                }
            yield break;
        }
        const int n = 72;
        for (var k = 0; k < n; k++)
        {
            var a = 2 * Math.PI * k / n;
            yield return (c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
        }
    }

    /// <summary>A convex polygon cut to the side of the line through <paramref name="m"/> that normal <paramref name="n"/> points away from.</summary>
    private static List<(double X, double Y)> Clip(List<(double X, double Y)> poly, (double X, double Y) m, (double X, double Y) n)
    {
        var o = new List<(double X, double Y)>(poly.Count + 2);
        double S((double X, double Y) q) => (q.X - m.X) * n.X + (q.Y - m.Y) * n.Y;
        for (var i = 0; i < poly.Count; i++)
        {
            var (a, b) = (poly[i], poly[(i + 1) % poly.Count]);
            double sa = S(a), sb = S(b);
            if (sa <= 0)
                o.Add(a);
            if ((sa < 0 && sb > 0) || (sa > 0 && sb < 0))
            {
                var t = sa / (sa - sb);
                o.Add((a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
            }
        }
        return o;
    }

    /// <summary>How far out from the origin along angle <paramref name="a"/> a convex polygon round it reaches.</summary>
    private static double Ray(List<(double X, double Y)> poly, double a)
    {
        double dx = Math.Cos(a), dy = Math.Sin(a);
        var best = double.MaxValue;
        for (var i = 0; i < poly.Count; i++)
        {
            var (p0, p1) = (poly[i], poly[(i + 1) % poly.Count]);
            double ex = p1.X - p0.X, ey = p1.Y - p0.Y;
            var den = dx * ey - dy * ex;
            if (Math.Abs(den) < 1e-12)
                continue;
            var t = (p0.X * ey - p0.Y * ex) / den;
            var s = (p0.X * dy - p0.Y * dx) / den;
            if (t > 1e-9 && s >= -1e-9 && s <= 1 + 1e-9)
                best = Math.Min(best, t);
        }
        return best == double.MaxValue ? 0 : best;
    }

    /// <summary>How far round the joined outline (from the point straight up from the group's middle) a point on it is.</summary>
    private static double Along(List<(double X, double Y)> g, double startAt, (double X, double Y) q)
    {
        var (bestD, bestS, run) = (double.MaxValue, 0.0, 0.0);
        for (var i = 0; i < g.Count; i++)
        {
            var (a, b) = (g[i], g[(i + 1) % g.Count]);
            double ex = b.X - a.X, ey = b.Y - a.Y, len = Math.Sqrt(ex * ex + ey * ey);
            if (len < 1e-12)
                continue;
            var t = Math.Clamp(((q.X - a.X) * ex + (q.Y - a.Y) * ey) / (len * len), 0, 1);
            double px = a.X + ex * t - q.X, py = a.Y + ey * t - q.Y, dd = px * px + py * py;
            if (dd < bestD)
                (bestD, bestS) = (dd, run + t * len);
            run += len;
        }
        return bestS - startAt;
    }

    private static double Perimeter(List<(double X, double Y)> g)
    {
        var run = 0.0;
        for (var i = 0; i < g.Count; i++)
        {
            var (a, b) = (g[i], g[(i + 1) % g.Count]);
            run += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        }
        return run;
    }

    /// <summary>
    /// This member's share of a joined shroud: the joined outline at each of the style's stations, cut where another member's axis is
    /// nearer; its outer walls (none along the cuts, where the shares meet), its own hole's wall, the trailing edge's face (on a slant for a
    /// Scarf cut, across the whole group) and, for Chevron, a toothed rim along the outline, its teeth counted round the whole group.
    /// </summary>
    private static void DrawJoined(HullBody h, Piece p, Frame f, double dm, JoinGroup g, (byte, byte, byte) col, DesignMesh m)
    {
        var l = g.L;
        var box = p.Shroud == Box;
        var edge = HasEdge(p.Shroud) ? p.ShroudEdge : Plain;
        var lBody = edge == Chevron ? l - ChevronIn : l;
        var st = Profile(p.Shroud, lBody);
        if (st.Length < 2)
            return;
        var n = st.Length;
        var outline = new List<(double X, double Y)>[n];
        var cell = new List<(double X, double Y)>[n];
        var cuts = new List<((double X, double Y) M, (double X, double Y) N)>();
        foreach (var c in g.C.Skip(1))
        {
            var len = Math.Sqrt(c.X * c.X + c.Y * c.Y);
            cuts.Add(((c.X / 2, c.Y / 2), (c.X / len, c.Y / len)));
        }
        for (var k = 0; k < n; k++)
        {
            outline[k] = Hull2([.. g.C.SelectMany(c => Shape(c, st[k].Ro, box))]);
            var poly = outline[k];
            foreach (var (cm, cn) in cuts)
                poly = Clip(poly, cm, cn);
            cell[k] = poly;
        }
        // The whole group's trailing edge: its middle, its top (for a Scarf cut) and, for Chevron, its teeth round it.
        var G = outline[^1];
        double cx = g.C.Average(c => c.X), cy = g.C.Average(c => c.Y);
        var vmax = Math.Max(1e-6, G.Max(q => q.Y - cy));
        var start = 0.0;
        {
            // (the outline straight up from the group's middle: a mirror leaves it where it is, so mirrored pairs' teeth match)
            var shifted = G.Select(q => (q.X - cx, q.Y - cy)).ToList();
            var up = Ray(shifted, Math.PI / 2);
            start = Along(G, 0, (cx, cy + up));
        }
        var perim = Perimeter(G);
        var teeth = Math.Max(8, (int)Math.Round(perim / (2 * Math.PI * st[^1].Ro / (box ? 8 : 12))));
        var pitch = perim / teeth;
        double End((double X, double Y) q) => edge == Scarf ? l * (0.925 + 0.225 * (q.Y - cy) / vmax) : lBody;
        double Tooth((double X, double Y) q)
        {
            var t = Along(G, start, q) / pitch;
            var fr = t - Math.Floor(t);
            return l + ChevronOut - (ChevronOut + ChevronIn) * (1 - Math.Abs(2 * fr - 1));
        }
        // The angles round this member's axis: every corner of its share at every station, the hole's round and, for Chevron, each tooth's point and valley.
        var must = new List<double>();
        foreach (var poly in cell)
            foreach (var q in poly)
                must.Add(Math.Atan2(q.Y, q.X));
        if (edge == Chevron)
        {
            // (points along the outline every half tooth, walked edge by edge)
            var want = start;
            for (var k = 0; k < 2 * teeth; k++, want += pitch / 2)
            {
                var s = ((want % perim) + perim) % perim;
                var run = 0.0;
                for (var i = 0; i < G.Count; i++)
                {
                    var (a, b) = (G[i], G[(i + 1) % G.Count]);
                    var len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                    if (run + len >= s)
                    {
                        var t = len < 1e-12 ? 0 : (s - run) / len;
                        must.Add(Math.Atan2(a.Y + (b.Y - a.Y) * t, a.X + (b.X - a.X) * t));
                        break;
                    }
                    run += len;
                }
            }
        }
        var angles = Angles(Sides(st.Max(s => s.Ro) * dm, 8), must);
        var na = angles.Count;
        bool OnCut((double X, double Y) q) => cuts.Exists(c => Math.Abs((q.X - c.M.X) * c.N.X + (q.Y - c.M.Y) * c.N.Y) < 1e-7);
        // Each angle's points: outer (on the share's edge) and inner (on the hole), base row first.
        var rows = n + 1;
        var qo = new (double X, double Y)[na, rows];
        var xo = new double[na, rows];
        var xi = new double[na, rows];
        var ri = new double[na, rows];
        for (var j = 0; j < na; j++)
        {
            var a = angles[j];
            for (var k = 0; k < n; k++)
            {
                var rho = Ray(cell[k], a);
                qo[j, k + 1] = (rho * Math.Cos(a), rho * Math.Sin(a));
                ri[j, k + 1] = st[k].Ri;
                var hole = (st[k].Ri * Math.Cos(a), st[k].Ri * Math.Sin(a));
                (xo[j, k + 1], xi[j, k + 1]) = st[k].FromEnd ? (End(qo[j, k + 1]) - st[k].Off, End(hole) - st[k].Off) : (st[k].X, st[k].X);
                if (k > 0)
                {
                    xo[j, k + 1] = Math.Max(xo[j, k + 1], xo[j, k] + 1e-4);
                    xi[j, k + 1] = Math.Max(xi[j, k + 1], xi[j, k] + 1e-4);
                }
            }
            var r0 = Math.Sqrt(qo[j, 1].X * qo[j, 1].X + qo[j, 1].Y * qo[j, 1].Y);
            var foot = Math.Min(Foot(h, f, r0 * dm, a, dm), Foot(h, f, ri[j, 1] * dm, a, dm)) / dm;
            (qo[j, 0], xo[j, 0], xi[j, 0], ri[j, 0]) = (qo[j, 1], foot, foot, ri[j, 1]);
        }
        double[] P((double X, double Y) q, double x) => f.At(x * dm, Math.Sqrt(q.X * q.X + q.Y * q.Y) * dm, Math.Atan2(q.Y, q.X));
        double[] Ph(double x, double r, double a) => f.At(x * dm, r * dm, a);
        for (var j = 0; j < na; j++)
        {
            var j2 = (j + 1) % na;
            double a0 = angles[j], a1 = angles[j2] + (j2 == 0 ? 2 * Math.PI : 0), am = (a0 + a1) / 2;
            for (var k = 0; k + 1 < rows; k++)
            {
                // Outer wall, but not along a cut (where this share meets the next).
                var (q0, q1, u0, u1) = (qo[j, k], qo[j2, k], qo[j, k + 1], qo[j2, k + 1]);
                if (!OnCut(((q0.X + q1.X) / 2, (q0.Y + q1.Y) / 2)) && !OnCut(((u0.X + u1.X) / 2, (u0.Y + u1.Y) / 2)))
                {
                    double ex = q1.X - q0.X, ey = q1.Y - q0.Y;
                    var nAng = Math.Atan2(-ex, ey); // (the segment's normal, out from the axis: the outline runs counter-clockwise)
                    double mx = (q0.X + q1.X) / 2, my = (q0.Y + q1.Y) / 2;
                    if (Math.Cos(nAng) * mx + Math.Sin(nAng) * my < 0)
                        nAng += Math.PI;
                    double dr = Math.Sqrt(((u0.X + u1.X) / 2) * ((u0.X + u1.X) / 2) + ((u0.Y + u1.Y) / 2) * ((u0.Y + u1.Y) / 2)) - Math.Sqrt(mx * mx + my * my);
                    var dx = (xo[j, k + 1] + xo[j2, k + 1] - xo[j, k] - xo[j2, k]) / 2;
                    Face(m, P(q0, xo[j, k]), P(q1, xo[j2, k]), P(u1, xo[j2, k + 1]), P(u0, xo[j, k + 1]), f.Dir(-dr, dx, nAng), col);
                }
                // The hole's wall, looking in.
                double ix = xi[j, k + 1] - xi[j, k], ir = ri[j, k + 1] - ri[j, k];
                Face(m, Ph(xi[j, k], ri[j, k], a0), Ph(xi[j2, k], ri[j2, k], a1), Ph(xi[j2, k + 1], ri[j2, k + 1], a1), Ph(xi[j, k + 1], ri[j, k + 1], a0), f.Dir(ir, -ix, am), col);
            }
            // The trailing edge's face, from the share's edge in to the hole.
            var e = rows - 1;
            Face(m, P(qo[j, e], xo[j, e]), P(qo[j2, e], xo[j2, e]), Ph(xi[j2, e], ri[j2, e], a1), Ph(xi[j, e], ri[j, e], a0), f.Dir(1, 0, am), col); // (the body's own tone: a darker face between the holes read as a gap down to the skin)
            // A chevron's rim: a thin wall on the outline from the face up to its teeth.
            if (edge == Chevron)
            {
                var (q0, q1) = (qo[j, e], qo[j2, e]);
                if (OnCut(((q0.X + q1.X) / 2, (q0.Y + q1.Y) / 2)))
                    continue;
                (double X, double Y) In((double X, double Y) q)
                {
                    var r = Math.Sqrt(q.X * q.X + q.Y * q.Y);
                    return r < 1e-9 ? q : (q.X * (1 - RimW / r), q.Y * (1 - RimW / r));
                }
                var (w0, w1) = (In(q0), In(q1));
                double t0 = Tooth(q0), t1 = Tooth(q1);
                double b0 = xo[j, e], b1 = xo[j2, e];
                Face(m, P(q0, b0), P(q1, b1), P(q1, t1), P(q0, t0), f.Dir(0, 1, am), col);
                Face(m, P(w0, b0), P(w1, b1), P(w1, t1), P(w0, t0), f.Dir(0, -1, am), col);
                Face(m, P(q0, t0), P(q1, t1), P(w1, t1), P(w0, t0), f.Dir(1, 0, am), DesignMesh.Tone(col, 0.92));
            }
        }
    }

    /// <summary>This member's colliders in a joined shroud: its own ring of arcs, each kept out of the other members' holes.</summary>
    private static List<List<double[]>> JoinedHulls(Piece p, Frame f, double dm, JoinGroup g, int sectors)
    {
        var all = new List<List<double[]>>();
        var l = g.L;
        var st = Profile(p.Shroud, l);
        var ro = st.Max(s => s.Ro) * (p.Shroud == Box ? Math.Sqrt(1 + BoxFlat * BoxFlat) : 1);
        double hi = p.ShroudEdge == Scarf ? 1.15 * l : p.ShroudEdge == Chevron ? l + ChevronOut : l;
        var half = Math.PI / sectors;
        var ri = Hole / Math.Cos(half);
        for (var k = 0; k < sectors; k++)
        {
            double a0 = 2 * Math.PI * k / sectors, a1 = a0 + 2 * half, am = a0 + half;
            var roS = ro / Math.Cos(half);
            foreach (var c in g.C.Skip(1))
            {
                var dist = Math.Sqrt(c.X * c.X + c.Y * c.Y);
                var off = Math.Abs(Math.IEEERemainder(Math.Atan2(c.Y, c.X) - am, 2 * Math.PI));
                if (off < Math.PI / 3)
                    roS = Math.Min(roS, (dist - Hole - 0.02) / Math.Max(0.5, Math.Cos(off) + Math.Sin(off) * 0.6));
            }
            if (roS < ri + 0.03)
                continue;
            var pts = new List<double[]>(8);
            foreach (var x in new[] { -Sink / dm, hi })
                foreach (var (r, a) in new[] { (ri, a0), (ri, a1), (roS, a0), (roS, a1) })
                    pts.Add(f.At(x * dm, r * dm, a));
            all.Add(pts);
        }
        return all;
    }
}
