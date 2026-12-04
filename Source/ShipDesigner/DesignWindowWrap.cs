namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A Hull window wrapped round its hull's bends (Sean, 2026-12-03: "wrap windows around corners. it will maintain the curvature of the hull
/// underneath, but will be a window"). A plain window is laid along one way out onto the skin from its flat place within a short reach, so a
/// corner dragged past a bend (a nose's crease onto the side) fell beyond it: its glass went flat and its frame stood off the hull. A wrapped
/// one (<see cref="Piece.Wrap"/>) is its flat outline projected onto the skin (Sean, 2026-12-03: "you'll draw a 2D segment and then it's
/// projected onto the surface and wrapped around"): each point of its flat place is cast along the window's normal onto the first skin it
/// meets from outside, however far down the bend that is, through a fine grid of casts (<see cref="WrapMap"/>), so its glass, frame and
/// reveal lie on the skin and round every crease smoothly. Its cut through the skin is its outline along that same way, taking only the skin it lies on
/// (<see cref="WrapCut"/>), and it opens into the rooms behind it patch by patch (<see cref="WrapOpenings"/>). The first version walked each
/// point out over the skin from the middle; its creases came out jagged (Sean's shots, 2026-12-03). A wrapped window merged with others is
/// laid as the merged panel (unwrapped).
/// </summary>
public static partial class DesignScene
{
    /// <summary>The cast grid's cell, metres: the skin under a wrapped window is read at its corners and eased between them.</summary>
    private const double WrapCell = 0.03;

    /// <summary>How far off the depth a wrapped window is projected to a piece of skin may lie and still be cut as the skin under it, metres.</summary>
    private const double WrapSkinTol = 0.12;
    private const int WrapSlopeSpan = 4; // (cells: 12 cm either side)
    private const double WrapMaxSlope = 3.73; // (tan 75 deg)
    private const double WrapEdgeSlope = 5.67; // (tan 80 deg: steeper is the window's edge)
    private const int WrapCellCap = 200_000; // (casts kept per map: a 13 m square at 3 cm)

    /// <summary>A wrapped window's glass's grid cell, metres (its panes are laid on a square grid over its flat outline).</summary>
    private const double WrapGlassCell = 0.04;

    /// <summary>The patches a wrapped window opens into its rooms by (each a doorway's form in a wall): the most their skin turns (degrees), their smallest side.</summary>
    private const double WrapOpenTurn = 20, WrapOpenMin = 0.35;

    /// <summary>How far a wrapped window is cast: from this far out over its flat place, down to this far in.</summary>
    private const double WrapAbove = 0.5, WrapBelow = 4;

    /// <summary>Is window piece p laid wrapped round its skin (asked for, and not merged with another window)?</summary>
    public static bool Wraps(ShipDesign d, Piece p) => p.Wrap && WindowGroupOf(d, p) is null;

    /// <summary>
    /// A window's flat outline projected onto its skin: <see cref="At"/> takes a point of its flat place (metres along its X and Z) down its
    /// normal to the skin, with the skin's outward normal there. The casts are made on a grid of <see cref="WrapCell"/> as they are asked for
    /// and kept; between them the depth and its slope are eased, so a crease is rounded over a few centimetres, never stepped. A point past the
    /// skin's edge (seen from over the window no skin is under it) takes the last skin on the line in from it to the middle.
    /// </summary>
    public sealed class WrapMap
    {
        private readonly HullBody _h;
        private readonly double[] _o, _x, _y, _z, _c;
        private readonly Dictionary<long, (double T, double S)> _t = [];

        /// <summary>False: no skin under the window's middle (nothing is laid then).</summary>
        public readonly bool Ok;

        /// <summary>The window's middle on the skin and its normal there.</summary>
        public double[] Mid => _c;
        public double[] Normal => _y;

        public WrapMap(HullBody h, Place w)
        {
            (_h, _o, _x, _y, _z) = (h, w.O, w.X, w.Y, w.Z);
            var t0 = Cast(0, 0);
            Ok = !double.IsNaN(t0);
            var b = Ok ? t0 : 0;
            _c = [_o[0] + _y[0] * b, _o[1] + _y[1] * b, _o[2] + _y[2] * b];
        }

        private bool In(double x, double z, double t) =>
            _h.Depth(_o[0] + _x[0] * x + _z[0] * z + _y[0] * t, _o[1] + _x[1] * x + _z[1] * z + _y[1] * t, _o[2] + _x[2] * x + _z[2] * z + _y[2] * t) > 0;

        /// <summary>
        /// Metres along the normal from the flat place to the skin under (x, z): the first way into the body going down from over the window,
        /// or (the flat place's point already in the body there, under an overhang) the crossing out of it nearest the flat place. NaN: none.
        /// </summary>
        private double Cast(double x, double z)
        {
            const double step = 0.04;
            if (!In(x, z, WrapAbove))
            {
                for (var t = WrapAbove; t > -WrapBelow; t -= step)
                    if (In(x, z, t - step))
                    {
                        double hi = t, lo = t - step; // (hi outside, lo inside)
                        for (var it = 0; it < 10; it++)
                        {
                            var mid = (lo + hi) / 2;
                            if (In(x, z, mid)) lo = mid; else hi = mid;
                        }
                        return (lo + hi) / 2;
                    }
                return double.NaN;
            }
            for (var t = WrapAbove; t < WrapAbove + 1; t += step)
                if (!In(x, z, t + step))
                {
                    double lo = t, hi = t + step;
                    for (var it = 0; it < 10; it++)
                    {
                        var mid = (lo + hi) / 2;
                        if (In(x, z, mid)) lo = mid; else hi = mid;
                    }
                    return (lo + hi) / 2;
                }
            return double.NaN;
        }

        /// <summary>
        /// The cast at grid corner (i, j), kept, and how far out along the line from the middle the point it lands under is (1; past the skin's
        /// edge, the last skin on the line in from it, so the window ends on the edge instead of standing off into the air).
        /// </summary>
        private (double T, double S) TS(int i, int j)
        {
            var key = ((long)i << 32) ^ (uint)j;
            lock (_t)
                if (_t.TryGetValue(key, out var v))
                    return v;
            double x = i * WrapCell, z = j * WrapCell, s = 1;
            var t = Cast(x, z);
            if (double.IsNaN(t) || Steep(x, z, t))
            {
                // (over the edge, or where the skin runs nearly edge-on to the window (a roof seen from a side window: its depth leaps
                // cell to cell and the frame stood there in combs, Sean 2026-12-04): in along the line to the middle until there is skin
                // facing it, then that skin's depth, so the window ends there as at an edge)
                double lo = 0, hi = 1; // (fractions of the way out: lo has skin, hi none)
                for (var it = 0; it < 12; it++)
                {
                    var mid = (lo + hi) / 2;
                    var tm = Cast(x * mid, z * mid);
                    if (double.IsNaN(tm) || Steep(x * mid, z * mid, tm)) hi = mid; else lo = mid;
                }
                (t, s) = (Cast(x * lo, z * lo), lo);
                if (double.IsNaN(t))
                    t = 0;
            }
            lock (_t)
            {
                if (_t.Count >= WrapCellCap) // (capped like every static cache: a long session's edits start it again)
                    _t.Clear();
                _t[key] = (t, s);
            }
            return (t, s);
        }

        private double T(int i, int j) => TS(i, j).T;

        /// <summary>Does the skin at flat-place point (x, z), depth t, run nearly edge-on to the window, outward from its middle?</summary>
        private bool Steep(double x, double z, double t)
        {
            var r = Math.Sqrt(x * x + z * z);
            if (r < WrapCell)
                return false;
            var f = 1 + WrapCell / r;
            var t2 = Cast(x * f, z * f);
            return !double.IsNaN(t2) && Math.Abs(t2 - t) > WrapEdgeSlope * WrapCell;
        }

        /// <summary>
        /// The depth's slope at grid corner (i, j) along X and Z, from the corners <see cref="WrapSlopeSpan"/> either side: a normal turns
        /// round a crease over that span rather than within one cell, so what is laid out along it (the frame, 12 cm proud) rounds the
        /// crease instead of fanning out in spikes (Sean, 2026-12-04).
        /// </summary>
        private (double Dx, double Dz) Slope(int i, int j) =>
            ((T(i + WrapSlopeSpan, j) - T(i - WrapSlopeSpan, j)) / (2 * WrapSlopeSpan * WrapCell), (T(i, j + WrapSlopeSpan) - T(i, j - WrapSlopeSpan)) / (2 * WrapSlopeSpan * WrapCell));

        /// <summary>The skin point and its outward normal for flat-place point (x along X, z along Z), metres.</summary>
        public (double[] P, double[] N) At(double x, double z)
        {
            if (!Ok)
                return (_c, _y);
            double fx = x / WrapCell, fz = z / WrapCell;
            int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
            double a = fx - i, b = fz - j;
            double Lerp(double v00, double v10, double v01, double v11) => (1 - b) * ((1 - a) * v00 + a * v10) + b * ((1 - a) * v01 + a * v11);
            var (c00, c10, c01, c11) = (TS(i, j), TS(i + 1, j), TS(i, j + 1), TS(i + 1, j + 1));
            var t = Lerp(c00.T, c10.T, c01.T, c11.T);
            var sc = Lerp(c00.S, c10.S, c01.S, c11.S);
            (x, z) = (x * sc, z * sc);
            if (sc < 0.999)
            {
                // (past the skin's edge: the slope where the point lands, not where it was cast from, whose clamped neighbours' depths are
                // noise: the frame stood off there in spikes, Sean 2026-12-04)
                (fx, fz) = (x / WrapCell, z / WrapCell);
                (i, j) = ((int)Math.Floor(fx), (int)Math.Floor(fz));
                (a, b) = (fx - i, fz - j);
            }
            var (s00, s10, s01, s11) = (Slope(i, j), Slope(i + 1, j), Slope(i, j + 1), Slope(i + 1, j + 1));
            double dx = Lerp(s00.Dx, s10.Dx, s01.Dx, s11.Dx), dz = Lerp(s00.Dz, s10.Dz, s01.Dz, s11.Dz);
            var g = Math.Sqrt(dx * dx + dz * dz);
            if (g > WrapMaxSlope)
                (dx, dz) = (dx * WrapMaxSlope / g, dz * WrapMaxSlope / g); // (a cell across a crease or the edge: no normal turned past 75 deg)
            // (the skin's normal: square to its two slopes, X + Y dx and Z + Y dz, out along +Y)
            var n = new double[3];
            for (var k = 0; k < 3; k++)
                n[k] = _y[k] - _x[k] * dx - _z[k] * dz;
            var nl = Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
            for (var k = 0; k < 3; k++)
                n[k] /= nl;
            return ([_o[0] + _x[0] * x + _z[0] * z + _y[0] * t, _o[1] + _x[1] * x + _z[1] * z + _y[1] * t, _o[2] + _x[2] * x + _z[2] * z + _y[2] * t], n);
        }

        /// <summary>Is flat-place point (x, z) past the skin's edge (seen from over the window, no skin under it)?</summary>
        public bool Off(double x, double z)
        {
            if (!Ok)
                return true;
            int i = (int)Math.Round(x / WrapCell), j = (int)Math.Round(z / WrapCell);
            return TS(i, j).S < 0.999;
        }

        /// <summary>The cast's depth (metres along the normal from the flat place) at flat-place point (x, z).</summary>
        public double Depth(double x, double z) => Ok ? (At(x, z).P is var p ? (p[0] - _o[0]) * _y[0] + (p[1] - _o[1]) * _y[1] + (p[2] - _o[2]) * _y[2] : 0) : 0;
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
        public List<WrapPatch>? Opens;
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
                map = new WrapMap(h.Clone(h.Id), w);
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

    /// <summary>
    /// A wrapped window p's cut through its skin: its outline (its hole's size) in its flat place, cut straight down its normal as it is
    /// projected, within the band of depths it reaches, and (<c>OnSkin</c>) only where a piece of skin lies at the depth the window is
    /// projected onto there: a tall window's ends reach past a bend over the keel or the far side within that band, and those stay whole.
    /// A grid of cuts, one band each, did the same but split the skin into thousands of pieces.
    /// </summary>
    internal static (Place W, List<(double U, double V)> Poly, (double Lo, double Hi) Band, Func<double, double, double, bool> OnSkin)? WrapCut(HullBody h, Piece p)
    {
        var data = WrapOf(h, p, out var w);
        if (!data.Map.Ok)
            return null;
        var map = data.Map;
        var hs = p.Size * p.Hole;
        var poly = DesignWindowPieces.Ccw(DesignWindowPieces.Outline(p).Select(q => (q.U * hs, q.V * hs)).ToList());
        double lo = map.Depth(0, 0), hi = lo;
        foreach (var (u, v) in poly)
            for (var f = 0.25; f <= 1.001; f += 0.25)
                if (!map.Off(u * f, v * f))
                {
                    var t = map.Depth(u * f, v * f);
                    (lo, hi) = (Math.Min(lo, t), Math.Max(hi, t));
                }
        return (w, poly, (lo - 0.25, hi + 0.15), (u, v, n) => !map.Off(u, v) && Math.Abs(n - map.Depth(u, v)) < WrapSkinTol);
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
