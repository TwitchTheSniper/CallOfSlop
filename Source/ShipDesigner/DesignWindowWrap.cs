namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A Hull window wrapped round its hull's bends (Sean, 2026-12-03: "wrap windows around corners. it will maintain the curvature of the hull
/// underneath, but will be a window"). A plain window is laid along one way out onto the skin from its flat place, so a corner dragged past a
/// bend (a nose's crease onto the side) fell beyond the cast's reach: its glass went flat and its frame stood off the hull. A wrapped one
/// (<see cref="Piece.Wrap"/>) is unrolled over the skin instead: each point of its outline is found by walking out from its middle over the
/// skin in the section through its normal (<see cref="WrapMap"/>), so its glass, frame and reveal follow every bend and keep their sizes
/// measured along the skin. Its cut through the skin is a set of near-flat patches (<see cref="WrapCuts"/>), and it opens into the rooms
/// behind it patch by patch (<see cref="WrapOpenings"/>). A wrapped window merged with others is laid as the merged panel (unwrapped).
/// </summary>
public static partial class DesignScene
{
    /// <summary>How far each step of a walk over the skin goes, metres.</summary>
    private const double WrapStep = 0.04;

    /// <summary>The most a cut patch's skin turns from its middle's (degrees) and its smallest side (metres): finer is closer to the skin, more cuts.</summary>
    private const double WrapCutTurn = 5, WrapCutMin = 0.08;

    /// <summary>The same for the patches a wrapped window opens into its rooms by (each a doorway's form in a wall): coarser.</summary>
    private const double WrapOpenTurn = 20, WrapOpenMin = 0.35;

    /// <summary>Is window piece p laid wrapped round its skin (asked for, and not merged with another window)?</summary>
    public static bool Wraps(ShipDesign d, Piece p) => p.Wrap && WindowGroupOf(d, p) is null;

    /// <summary>
    /// A window's skin unrolled from its middle: <see cref="At"/> takes a point of its flat place (metres along its X and Z) to the skin, the
    /// distance from the middle kept along the skin in the section through the window's normal and that point, with the skin's outward
    /// normal there. Spokes walked once and kept.
    /// </summary>
    public sealed class WrapMap
    {
        private readonly HullBody _h;
        private readonly double[] _c, _x, _y, _z;
        private readonly Dictionary<long, Spoke> _spokes = [];
        private double _reach;

        /// <summary>False: no skin under the window's middle (nothing is laid then).</summary>
        public readonly bool Ok;

        /// <summary>The window's middle on the skin and its normal there.</summary>
        public double[] Mid => _c;
        public double[] Normal => _y;

        private sealed class Spoke
        {
            public double[] D = [];
            public double Reach;
            public readonly List<double> Len = [];
            public readonly List<(double A, double B)> P = [];
            public readonly List<(double A, double B)> N = [];
        }

        public WrapMap(HullBody h, Place w, double reach)
        {
            (_h, _x, _y, _z, _reach) = (h, w.X, w.Y, w.Z, Math.Max(0.1, reach));
            // The middle: where the skin crosses the window's normal through its flat place, the crossing nearest it.
            bool In(double t) => h.Depth(w.O[0] + w.Y[0] * t, w.O[1] + w.Y[1] * t, w.O[2] + w.Y[2] * t) > 0;
            var best = double.NaN;
            var was = In(-0.8);
            for (var t = -0.8; t < 0.8; t += 0.02)
            {
                var next = In(t + 0.02);
                if (was && !next && (double.IsNaN(best) || Math.Abs(t) < Math.Abs(best)))
                {
                    double lo = t, hi = t + 0.02;
                    for (var it = 0; it < 12; it++)
                    {
                        var mid = (lo + hi) / 2;
                        if (In(mid)) lo = mid; else hi = mid;
                    }
                    best = (lo + hi) / 2;
                }
                was = next;
            }
            Ok = !double.IsNaN(best);
            var b = Ok ? best : 0;
            _c = [w.O[0] + w.Y[0] * b, w.O[1] + w.Y[1] * b, w.O[2] + w.Y[2] * b];
        }

        /// <summary>The skin point and its outward normal for flat-place point (x along X, z along Z), metres.</summary>
        public (double[] P, double[] N) At(double x, double z)
        {
            var r = Math.Sqrt(x * x + z * z);
            if (r < 1e-7 || !Ok)
                return (_c, _y);
            var ang = Math.Atan2(z, x);
            var key = (long)Math.Round(ang * 1e7);
            Spoke? s;
            double reach;
            lock (_spokes) // (one map is shared by every build that lays the window: the skin cut, the piece's mesh, the openings)
            {
                _spokes.TryGetValue(key, out s);
                if (s is not null && s.Reach < r - 1e-9)
                    s = null;
                if (s is null)
                    _reach = Math.Max(_reach, r + 0.05);
                reach = _reach;
            }
            if (s is null)
            {
                s = Walk(Math.Cos(ang), Math.Sin(ang), reach);
                lock (_spokes)
                    _spokes[key] = s;
            }
            // Along the spoke to arc length r (past its end, on along its last chord).
            int i = 0, n = s.Len.Count;
            if (r >= s.Len[n - 1])
                i = n - 2;
            else
                while (i < n - 2 && s.Len[i + 1] < r)
                    i++;
            double l0 = s.Len[i], l1 = s.Len[i + 1], f = l1 - l0 < 1e-12 ? 0 : (r - l0) / (l1 - l0);
            double a = s.P[i].A + (s.P[i + 1].A - s.P[i].A) * f, bb = s.P[i].B + (s.P[i + 1].B - s.P[i].B) * f;
            var fc = Math.Clamp(f, 0, 1);
            double na = s.N[i].A + (s.N[i + 1].A - s.N[i].A) * fc, nb = s.N[i].B + (s.N[i + 1].B - s.N[i].B) * fc;
            var nl = Math.Sqrt(na * na + nb * nb);
            (na, nb) = nl < 1e-12 ? (0, 1) : (na / nl, nb / nl);
            var d = s.D;
            return ([_c[0] + d[0] * a + _y[0] * bb, _c[1] + d[1] * a + _y[1] * bb, _c[2] + d[2] * a + _y[2] * bb],
                [d[0] * na + _y[0] * nb, d[1] * na + _y[1] * nb, d[2] * na + _y[2] * nb]);
        }

        /// <summary>
        /// The flat-place point (metres along X and Z) whose skin point is nearest <paramref name="q"/> (a point on or near the skin): its way
        /// round the middle from q's place in the window's plane, its distance the spoke's length to where it passes q closest. For the
        /// corner handles of a wrapped window, dragged over the skin.
        /// </summary>
        public (double X, double Z) Unwrap(double[] q)
        {
            double dx = q[0] - _c[0], dy = q[1] - _c[1], dz = q[2] - _c[2];
            double x = dx * _x[0] + dy * _x[1] + dz * _x[2], z = dx * _z[0] + dy * _z[1] + dz * _z[2];
            var far = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (!Ok || Math.Sqrt(x * x + z * z) < 1e-6)
                return (x, z);
            var ang = Math.Atan2(z, x);
            var s = Walk(Math.Cos(ang), Math.Sin(ang), Math.Min(12, 2 * far + 0.2));
            double best = double.MaxValue, r = 0;
            for (var i = 0; i + 1 < s.P.Count; i++)
            {
                // (closest point of each chord to q, in the section's plane and out of it alike)
                double[] p0 = Pt(s, i), p1 = Pt(s, i + 1);
                double ex = p1[0] - p0[0], ey = p1[1] - p0[1], ez = p1[2] - p0[2], el = ex * ex + ey * ey + ez * ez;
                var f = el < 1e-12 ? 0 : Math.Clamp(((q[0] - p0[0]) * ex + (q[1] - p0[1]) * ey + (q[2] - p0[2]) * ez) / el, 0, 1);
                double cx = p0[0] + ex * f - q[0], cy = p0[1] + ey * f - q[1], cz = p0[2] + ez * f - q[2], dd = cx * cx + cy * cy + cz * cz;
                if (dd < best)
                    (best, r) = (dd, s.Len[i] + (s.Len[i + 1] - s.Len[i]) * f);
            }
            return (r * Math.Cos(ang), r * Math.Sin(ang));
        }

        private double[] Pt(Spoke s, int i) =>
            [_c[0] + s.D[0] * s.P[i].A + _y[0] * s.P[i].B, _c[1] + s.D[1] * s.P[i].A + _y[1] * s.P[i].B, _c[2] + s.D[2] * s.P[i].A + _y[2] * s.P[i].B];

        /// <summary>
        /// One spoke: over the skin from the middle in the section plane through the normal and direction (cos, sin) of the flat place, in
        /// steps of <see cref="WrapStep"/>, each the point on a circle of that radius round the last where the skin crosses it nearest straight
        /// on, so it turns over a crease of any angle as well as round a curve.
        /// </summary>
        private Spoke Walk(double cs, double sn, double reach)
        {
            var d = new double[3];
            for (var k = 0; k < 3; k++)
                d[k] = _x[k] * cs + _z[k] * sn;
            var dl = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
            for (var k = 0; k < 3; k++)
                d[k] /= dl;
            var s = new Spoke { D = d, Reach = reach };
            bool In(double a, double b) => _h.Depth(_c[0] + d[0] * a + _y[0] * b, _c[1] + d[1] * a + _y[1] * b, _c[2] + d[2] * a + _y[2] * b) > 0;
            double qa = 0, qb = 0, ta = 1, tb = 0, len = 0;
            s.Len.Add(0);
            s.P.Add((0, 0));
            var chords = new List<(double A, double B)>();
            const double turn = 12 * Math.PI / 180;
            while (len < reach)
            {
                double na = -tb, nb = ta; // (out of the skin: the way along turned a right angle towards its normal)
                bool Probe(double th) => In(qa + WrapStep * (ta * Math.Cos(th) + na * Math.Sin(th)), qb + WrapStep * (tb * Math.Cos(th) + nb * Math.Sin(th)));
                var in0 = Probe(0);
                double lo = double.NaN, hi = double.NaN; // (lo inside, hi outside)
                for (var j = 1; j * turn <= 2.7; j++)
                {
                    var th = in0 ? j * turn : -j * turn; // (in the skin: turn out of it; in the air: turn down into it)
                    if (Probe(th) != in0)
                    {
                        (lo, hi) = in0 ? ((j - 1) * turn, th) : (th, -(j - 1) * turn);
                        break;
                    }
                }
                if (double.IsNaN(lo))
                    break; // (off the skin's end, or wholly inside: the spoke runs on straight from here)
                for (var it = 0; it < 8; it++)
                {
                    var mid = (lo + hi) / 2;
                    if (Probe(mid)) lo = mid; else hi = mid;
                }
                var t = (lo + hi) / 2;
                double ua = ta * Math.Cos(t) + na * Math.Sin(t), ub = tb * Math.Cos(t) + nb * Math.Sin(t);
                (qa, qb) = (qa + WrapStep * ua, qb + WrapStep * ub);
                (ta, tb) = (ua, ub);
                len += WrapStep;
                s.Len.Add(len);
                s.P.Add((qa, qb));
                chords.Add((ta, tb));
            }
            if (s.P.Count == 1)
            {
                // (no skin past the middle: straight on in the flat place)
                s.Len.Add(reach);
                s.P.Add((reach, 0));
                chords.Add((1, 0));
            }
            // Each point's normal: square to the mean of the chords either side of it.
            for (var i = 0; i < s.P.Count; i++)
            {
                var (a0, b0) = i == 0 ? chords[0] : chords[i - 1];
                var (a1, b1) = i < chords.Count ? chords[i] : chords[^1];
                double ma = a0 + a1, mb = b0 + b1, ml = Math.Sqrt(ma * ma + mb * mb);
                s.N.Add(ml < 1e-9 ? (-b1, a1) : (-mb / ml, ma / ml));
            }
            return s;
        }
    }

    /// <summary>A near-flat patch of a wrapped window: its part of the outline in the flat place (metres), and its plane on the skin.</summary>
    internal sealed record WrapPatch(List<(double U, double V)> Poly, double[] O, double[] X, double[] Y, double[] Z);

    /// <summary>
    /// The outline (metres in the flat place) split into patches whose skin turns no more than <paramref name="turnDeg"/> from their
    /// middle's, halving the side the skin bends most along, down to <paramref name="minSide"/>.
    /// </summary>
    internal static List<WrapPatch> WrapPatches(WrapMap m, List<(double U, double V)> outline, double turnDeg, double minSide)
    {
        var r = new List<WrapPatch>();
        var cosT = Math.Cos(turnDeg * Math.PI / 180);
        void Split(double u0, double u1, double v0, double v1, int depth)
        {
            var poly = ClipBox(outline, u0, u1, v0, v1);
            if (poly.Count < 3)
                return;
            double pu0 = poly.Min(q => q.U), pu1 = poly.Max(q => q.U), pv0 = poly.Min(q => q.V), pv1 = poly.Max(q => q.V);
            double cu = (pu0 + pu1) / 2, cv = (pv0 + pv1) / 2;
            var nc = m.At(cu, cv).N;
            double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
            double du = Math.Min(Dot(m.At(pu0, cv).N, nc), Dot(m.At(pu1, cv).N, nc));
            double dv = Math.Min(Dot(m.At(cu, pv0).N, nc), Dot(m.At(cu, pv1).N, nc));
            var worst = Math.Min(Math.Min(du, dv), poly.Min(q => Dot(m.At(q.U, q.V).N, nc)));
            bool canU = pu1 - pu0 > 2 * minSide, canV = pv1 - pv0 > 2 * minSide;
            if (worst >= cosT || depth > 12 || !canU && !canV)
            {
                r.Add(Patch(m, poly, cu, cv));
                return;
            }
            // (split across the way the skin turns most; a sharp turn on a short side still halves the long one)
            var alongU = canU && (!canV || du <= dv);
            if (alongU)
            {
                Split(pu0, cu, pv0, pv1, depth + 1);
                Split(cu, pu1, pv0, pv1, depth + 1);
            }
            else
            {
                Split(pu0, pu1, pv0, cv, depth + 1);
                Split(pu0, pu1, cv, pv1, depth + 1);
            }
        }
        Split(outline.Min(q => q.U), outline.Max(q => q.U), outline.Min(q => q.V), outline.Max(q => q.V), 0);
        return r;
    }

    private static WrapPatch Patch(WrapMap m, List<(double U, double V)> poly, double cu, double cv)
    {
        var (o, n) = m.At(cu, cv);
        const double e = 0.02;
        var x = Sub(m.At(cu + e, cv).P, m.At(cu - e, cv).P);
        x = Unit(Sub(x, Scale(n, Dot3(x, n))));
        var z = Sub(m.At(cu, cv + e).P, m.At(cu, cv - e).P);
        z = Sub(z, Scale(n, Dot3(z, n)));
        z = Unit(Sub(z, Scale(x, Dot3(z, x))));
        return new WrapPatch(poly, o, x, n, z);

        static double[] Sub(double[] a, double[] b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
        static double[] Scale(double[] a, double s) => [a[0] * s, a[1] * s, a[2] * s];
        static double Dot3(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        static double[] Unit(double[] a)
        {
            var l = Math.Sqrt(a[0] * a[0] + a[1] * a[1] + a[2] * a[2]);
            return l < 1e-12 ? [1, 0, 0] : [a[0] / l, a[1] / l, a[2] / l];
        }
    }

    /// <summary>A convex polygon clipped to a box (Sutherland-Hodgman).</summary>
    private static List<(double U, double V)> ClipBox(List<(double U, double V)> poly, double u0, double u1, double v0, double v1)
    {
        var r = poly;
        r = ClipHalf(r, q => q.U - u0);
        r = ClipHalf(r, q => u1 - q.U);
        r = ClipHalf(r, q => q.V - v0);
        r = ClipHalf(r, q => v1 - q.V);
        return r;

        static List<(double U, double V)> ClipHalf(List<(double U, double V)> p, Func<(double U, double V), double> f)
        {
            var o = new List<(double U, double V)>(p.Count + 2);
            for (var i = 0; i < p.Count; i++)
            {
                var (a, b) = (p[i], p[(i + 1) % p.Count]);
                double fa = f(a), fb = f(b);
                if (fa >= 0)
                    o.Add(a);
                if (fa >= 0 != fb >= 0)
                {
                    var t = fa / (fa - fb);
                    o.Add((a.U + (b.U - a.U) * t, a.V + (b.V - a.V) * t));
                }
            }
            return o;
        }
    }

    /// <summary>The points' convex hull, counter-clockwise (monotone chain).</summary>
    private static List<(double U, double V)> WrapHull(List<(double U, double V)> pts)
    {
        var p = pts.Distinct().OrderBy(q => q.U).ThenBy(q => q.V).ToList();
        if (p.Count < 3)
            return p;
        var h = new List<(double U, double V)>(2 * p.Count);
        static double Cr((double U, double V) o, (double U, double V) a, (double U, double V) b) => (a.U - o.U) * (b.V - o.V) - (a.V - o.V) * (b.U - o.U);
        foreach (var q in p)
        {
            while (h.Count >= 2 && Cr(h[^2], h[^1], q) <= 0)
                h.RemoveAt(h.Count - 1);
            h.Add(q);
        }
        var lower = h.Count + 1;
        for (var i = p.Count - 2; i >= 0; i--)
        {
            while (h.Count >= lower && Cr(h[^2], h[^1], p[i]) <= 0)
                h.RemoveAt(h.Count - 1);
            h.Add(p[i]);
        }
        h.RemoveAt(h.Count - 1);
        return h;
    }

    /// <summary>Metres a unit of a window's frame (its glass's outline): its size, and its hole too where its kind is cut across by it.</summary>
    internal static double WrapScale(Piece p) => p.Size * (PieceKinds.Find(p.Kind)?.Footprint is not null ? p.Hole : 1);

    /// <summary>What a wrapped window's laying needs: its skin map, kept by its body's shape and its place (the spokes are the slow part), and
    /// its patches, kept by that and its outline.</summary>
    private sealed class WrapData
    {
        public required WrapMap Map;
        public List<WrapPatch>? Cuts, Opens;
    }

    private static readonly Dictionary<string, WrapMap> WrapMaps = [];
    private static readonly Dictionary<string, WrapData> WrapCache = [];
    private static readonly object WrapLock = new();
    private const int WrapCacheMax = 64;

    private static string R(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Window p's skin map and patches. The map is walked on a copy of its body as it was when the map was made (the editor changes bodies
    /// in place, and a build of the same shape on another thread may share it), so a key taken from the body's shape always names the skin
    /// it walks; a corner dragged (its outline changed) keeps the map and makes only new patches.
    /// </summary>
    private static WrapData WrapOf(HullBody h, Piece p, out Place w)
    {
        w = Where(h, p);
        var reach = DesignWindowPieces.Outline(p, DesignWindowPieces.FrameBand / p.Size).Max(q => Math.Sqrt(q.U * q.U + q.V * q.V)) * p.Size * Math.Max(1, p.Hole) + 0.15;
        var mapKey = h.ShapeKey() + "|" + h.Copies + "|" + string.Join(',', w.O.Concat(w.X).Concat(w.Y).Concat(w.Z).Select(R));
        var key = mapKey + "|" + R(p.Size) + "|" + R(p.Hole) + "|" + p.Shape + "|" + R(p.GlassW) + "|" + R(p.GlassH) + "|" + string.Join(';', p.Pts.Select(R)) + "|" + string.Join(';', p.Bends.Select(R));
        lock (WrapLock)
        {
            if (WrapCache.TryGetValue(key, out var hit))
                return hit;
            if (WrapCache.Count >= WrapCacheMax)
                WrapCache.Clear();
            if (!WrapMaps.TryGetValue(mapKey, out var map))
            {
                if (WrapMaps.Count >= WrapCacheMax)
                    WrapMaps.Clear();
                map = new WrapMap(h.Clone(h.Id), w, reach);
                WrapMaps[mapKey] = map;
            }
            var data = new WrapData { Map = map };
            WrapCache[key] = data;
            return data;
        }
    }

    /// <summary>A wrapped window's skin map, or null when there is no skin under its middle.</summary>
    public static WrapMap? WrapMapOf(HullBody h, Piece p)
    {
        var data = WrapOf(h, p, out _);
        return data.Map.Ok ? data.Map : null;
    }

    /// <summary>A wrapped window p's cuts through its skin: each patch's plane, its outline there and the band it cuts within.</summary>
    internal static List<(Place W, List<(double U, double V)> Poly, (double Lo, double Hi) Band)> WrapCuts(HullBody h, Piece p)
    {
        var data = WrapOf(h, p, out _);
        var r = new List<(Place, List<(double U, double V)>, (double, double))>();
        if (!data.Map.Ok)
            return r;
        var hs = p.Size * p.Hole;
        lock (WrapLock)
            data.Cuts ??= WrapPatches(data.Map, [.. DesignWindowPieces.Outline(p).Select(q => (q.U * hs, q.V * hs))], WrapCutTurn, WrapCutMin);
        foreach (var c in data.Cuts)
        {
            // Grown a little into its neighbours, so no sliver of skin is left between two patches' cuts; never past the window's own outline.
            double u0 = c.Poly.Min(q => q.U), u1 = c.Poly.Max(q => q.U), v0 = c.Poly.Min(q => q.V), v1 = c.Poly.Max(q => q.V);
            var grown = ClipBox([.. DesignWindowPieces.Outline(p).Select(q => (q.U * hs, q.V * hs))], u0 - 0.03, u1 + 0.03, v0 - 0.03, v1 + 0.03);
            var pts = new List<(double U, double V)>(grown.Count);
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var (u, v) in grown)
            {
                var q = data.Map.At(u, v).P;
                double dx = q[0] - c.O[0], dy = q[1] - c.O[1], dz = q[2] - c.O[2];
                pts.Add((dx * c.X[0] + dy * c.X[1] + dz * c.X[2], dx * c.Z[0] + dy * c.Z[1] + dz * c.Z[2]));
                var n = dx * c.Y[0] + dy * c.Y[1] + dz * c.Y[2];
                (lo, hi) = (Math.Min(lo, n), Math.Max(hi, n));
            }
            var poly = WrapHull(pts);
            if (poly.Count >= 3)
                r.Add((new Place(c.O, c.X, c.Y, c.Z), poly, (lo - 0.25, hi + 0.15)));
        }
        return r;
    }

    /// <summary>
    /// A wrapped window p's coarse patches as glass for the room openings behind it (<see cref="PieceWindow"/>'s form: four corners at the
    /// skin, -x -z, +x -z, +x +z, -x +z, and the way in), with each patch's box in the flat place (metres) for the sleeve's corners.
    /// </summary>
    internal static List<(List<double[]> C, double[] In, double U0, double U1, double V0, double V1, double[] N)> WrapOpenings(HullBody h, Piece p)
    {
        var data = WrapOf(h, p, out _);
        var r = new List<(List<double[]>, double[], double, double, double, double, double[])>();
        if (!data.Map.Ok)
            return r;
        var across = WrapScale(p);
        lock (WrapLock)
            data.Opens ??= WrapPatches(data.Map, [.. DesignWindowPieces.Outline(p).Select(q => (q.U * across, q.V * across))], WrapOpenTurn, WrapOpenMin);
        foreach (var c in data.Opens)
        {
            double a0 = double.MaxValue, a1 = double.MinValue, b0 = double.MaxValue, b1 = double.MinValue;
            foreach (var (u, v) in c.Poly)
            {
                var q = data.Map.At(u, v).P;
                double dx = q[0] - c.O[0], dy = q[1] - c.O[1], dz = q[2] - c.O[2];
                double a = dx * c.X[0] + dy * c.X[1] + dz * c.X[2], b = dx * c.Z[0] + dy * c.Z[1] + dz * c.Z[2];
                (a0, a1, b0, b1) = (Math.Min(a0, a), Math.Max(a1, a), Math.Min(b0, b), Math.Max(b1, b));
            }
            var cs = new List<double[]>();
            foreach (var (sa, sb) in new[] { (a0, b0), (a1, b0), (a1, b1), (a0, b1) })
                cs.Add([c.O[0] + c.X[0] * sa + c.Z[0] * sb - c.Y[0] * p.Recess, c.O[1] + c.X[1] * sa + c.Z[1] * sb - c.Y[1] * p.Recess, c.O[2] + c.X[2] * sa + c.Z[2] * sb - c.Y[2] * p.Recess]);
            r.Add((cs, [-c.Y[0], -c.Y[1], -c.Y[2]], c.Poly.Min(q => q.U), c.Poly.Max(q => q.U), c.Poly.Min(q => q.V), c.Poly.Max(q => q.V), c.Y));
        }
        return r;
    }
}
