namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A Hull window glazed into its skin (Sean, 2026-12-04, option C of the window wrap review: a cockpit canopy like a helicopter's, flat
/// panes joined by frame strips on the nose's creases). It replaces the old projection for a window with the wrap tick
/// (<see cref="Piece.Wrap"/>).
///
/// A hull is a loft: rings, each a half profile, straight skin between. Every skin point has skin coordinates, along (metres along the
/// skin's line through the window's middle, fore and aft) and round (metres round the hull at the window's middle, running on over the
/// spine or keel onto the other side). The window's outline is a polygon in those coordinates, its flat outline's width and height read
/// as metres on the skin, so a saved design keeps its size. Each hull face (one band between two rings, one profile segment) is clipped
/// once by that polygon (<see cref="Glaze"/>): inside is a pane, flat on its face; outside is skin. The same clip is the hole in the skin
/// and the cladding's trim (<see cref="SkinChart.Frame"/> as a <see cref="Cutout"/>'s map), and the frame band between the glass's outline
/// and the frame's. No rays, no depth grid, no tolerance tests. On a taper a rectangle narrows with the hull (round is a share of the
/// girth, measured at the middle), and one window lies on one body.
/// </summary>
public static partial class DesignScene
{
    /// <summary>
    /// A window's skin coordinates on its body, in the body's own frame (hull-local, the +x copy, unmirrored): <see cref="Frame"/> takes a
    /// point on or near the skin to the window's outline frame (U along its X, V along its Z, metres, as its flat outline is laid, turned
    /// with it; N out of the skin), <see cref="Skin"/> the other way. Built from a copy of the body's rings, so it never reads a body the
    /// editor changes after.
    /// </summary>
    internal sealed class SkinChart
    {
        private readonly double[] _rz;
        private readonly double[][] _ah, _ay, _bh, _by;
        private readonly int[] _n;
        private readonly double[] _along; // (metres along the skin's line at the middle's share round, at each ring, from the first)
        private readonly double _sig0, _l0, _a0, _c, _s;
        public readonly double Front, Back;

        /// <summary>A point further round than this share of the half girth from the middle is on the far side: never in a window.</summary>
        private const double FarSigma = 0.9;

        /// <summary>A far point's frame place (outside every outline).</summary>
        public const double Far = 1e6;

        /// <summary>How near a point is to a ring or a profile corner to count as on it (a crease), metres.</summary>
        private const double OnEps = 1e-5;

        public SkinChart(HullBody h, double z0, double t0, int side, double turnDeg)
        {
            var ring = h.Ring;
            var nb = Math.Max(1, ring.Count - 1);
            _rz = [.. ring.Select(r => r.Z)];
            (_ah, _ay, _bh, _by, _n) = (new double[nb][], new double[nb][], new double[nb][], new double[nb][], new int[nb]);
            for (var i = 0; i < nb && ring.Count > 1; i++)
            {
                (_ah[i], _ay[i], _bh[i], _by[i]) = (new double[HullBody.MaxLoft], new double[HullBody.MaxLoft], new double[HullBody.MaxLoft], new double[HullBody.MaxLoft]);
                _n[i] = h.Pair(i, _ah[i], _ay[i], _bh[i], _by[i]);
            }
            (Front, Back) = (_rz[0], _rz[^1]);
            var t = Math.Clamp(t0, 0, 1);
            _sig0 = (side < 0 ? -1 : 1) * t;
            z0 = Math.Clamp(z0, Front, Back);
            _l0 = Math.Max(1e-3, Girth(z0));
            // (along: the skin's line through the middle's share round, ring to ring: straight between, so a line of one along is one z)
            _along = new double[_rz.Length];
            Span<double> hs = stackalloc double[HullBody.MaxLoft + 2];
            Span<double> ys = stackalloc double[HullBody.MaxLoft + 2];
            (double H, double Y) prev = default;
            for (var i = 0; i < _rz.Length; i++)
            {
                var b = Math.Min(i, nb - 1);
                var m = Path(b, _rz[i], hs, ys);
                var q = PointAt(hs, ys, m, t * Len(hs, ys, m));
                if (i > 0)
                    _along[i] = _along[i - 1] + Math.Sqrt(Math.Pow(q.H - prev.H, 2) + Math.Pow(q.Y - prev.Y, 2) + Math.Pow(_rz[i] - _rz[i - 1], 2));
                prev = (q.H, q.Y);
            }
            _a0 = Along(z0);
            var a = turnDeg * Math.PI / 180;
            (_c, _s) = (Math.Cos(a), Math.Sin(a));
        }

        private int Bands => _n.Length;

        private int BandOf(double z)
        {
            for (var i = 0; i < Bands - 1; i++)
                if (z <= _rz[i + 1] + 1e-9)
                    return i;
            return Bands - 1;
        }

        /// <summary>The path round the half profile at z in band b: the keel's middle, the profile's points, the spine's middle.</summary>
        private int Path(int b, double z, Span<double> hs, Span<double> ys)
        {
            var n = _n[b];
            if (n == 0)
                return 0;
            var dz = _rz[b + 1] - _rz[b];
            var t = dz < 1e-9 ? 0 : Math.Clamp((z - _rz[b]) / dz, 0, 1);
            for (var k = 0; k < n; k++)
            {
                hs[k + 1] = _ah[b][k] + (_bh[b][k] - _ah[b][k]) * t;
                ys[k + 1] = _ay[b][k] + (_by[b][k] - _ay[b][k]) * t;
            }
            (hs[0], ys[0], hs[n + 1], ys[n + 1]) = (0, ys[1], 0, ys[n]);
            return n + 2;
        }

        private static double Len(ReadOnlySpan<double> hs, ReadOnlySpan<double> ys, int m)
        {
            var l = 0.0;
            for (var k = 0; k < m - 1; k++)
                l += Math.Sqrt(Math.Pow(hs[k + 1] - hs[k], 2) + Math.Pow(ys[k + 1] - ys[k], 2));
            return l;
        }

        private static (double H, double Y, int K) PointAt(ReadOnlySpan<double> hs, ReadOnlySpan<double> ys, int m, double arc)
        {
            for (var k = 0; k < m - 1; k++)
            {
                double dx = hs[k + 1] - hs[k], dy = ys[k + 1] - ys[k], l = Math.Sqrt(dx * dx + dy * dy);
                if (arc <= l || k == m - 2)
                {
                    var f = l < 1e-12 ? 0 : Math.Clamp(arc / l, 0, 1);
                    return (hs[k] + dx * f, ys[k] + dy * f, k);
                }
                arc -= l;
            }
            return (0, m > 0 ? ys[0] : 0, 0);
        }

        /// <summary>Half the girth at z: the path's length from the keel's middle round one side to the spine's.</summary>
        private double Girth(double z)
        {
            Span<double> hs = stackalloc double[HullBody.MaxLoft + 2];
            Span<double> ys = stackalloc double[HullBody.MaxLoft + 2];
            var m = Path(BandOf(z), z, hs, ys);
            return Len(hs, ys, m);
        }

        private double Along(double z)
        {
            if (z <= _rz[0])
                return _along[0];
            for (var i = 0; i < _rz.Length - 1; i++)
                if (z <= _rz[i + 1])
                {
                    var dz = _rz[i + 1] - _rz[i];
                    return dz < 1e-12 ? _along[i + 1] : _along[i] + (_along[i + 1] - _along[i]) * (z - _rz[i]) / dz;
                }
            return _along[^1];
        }

        private double ZOf(double along)
        {
            if (along <= _along[0])
                return _rz[0];
            for (var i = 0; i < _rz.Length - 1; i++)
                if (along <= _along[i + 1])
                {
                    var da = _along[i + 1] - _along[i];
                    return da < 1e-12 ? _rz[i + 1] : _rz[i] + (_rz[i + 1] - _rz[i]) * (along - _along[i]) / da;
                }
            return _rz[^1];
        }

        /// <summary>
        /// A hull-local point on or near the skin in the window's frame: U and V (metres, as its flat outline lies; <see cref="Far"/> on the
        /// far side of the body) and N, metres out of the skin.
        /// </summary>
        public (double U, double V, double N) Frame(double x, double y, double z)
        {
            Span<double> hs = stackalloc double[HullBody.MaxLoft + 2];
            Span<double> ys = stackalloc double[HullBody.MaxLoft + 2];
            var zc = Math.Clamp(z, Front, Back);
            var m = Path(BandOf(zc), zc, hs, ys);
            if (m < 2)
                return (Far, Far, 0);
            double ax = Math.Abs(x), total = 0, best = double.MaxValue, arc = 0, n = 0;
            for (var k = 0; k < m - 1; k++)
            {
                double dx = hs[k + 1] - hs[k], dy = ys[k + 1] - ys[k], l = Math.Sqrt(dx * dx + dy * dy);
                if (l < 1e-12)
                    continue;
                var f = Math.Clamp(((ax - hs[k]) * dx + (y - ys[k]) * dy) / (l * l), 0, 1);
                double ex = ax - (hs[k] + dx * f), ey = y - (ys[k] + dy * f), dd = ex * ex + ey * ey;
                if (dd < best)
                    (best, arc, n) = (dd, total + f * l, ((ax - hs[k]) * dy - (y - ys[k]) * dx) / l);
                total += l;
            }
            if (total < 1e-9)
                return (Far, Far, n);
            var sig = (x < 0 ? -1 : 1) * arc / total;
            var ds = sig - _sig0;
            ds -= 2 * Math.Round(ds / 2);
            if (Math.Abs(ds) > FarSigma)
                return (Far, Far, n);
            double round = ds * _l0, fore = -(Along(zc) - _a0);
            return (round * _c + fore * _s, fore * _c - round * _s, n);
        }

        /// <summary>The skin point (hull-local) at frame place (u, v) and the face's outward normal there; null past the body's ends.</summary>
        public (double[] P, double[] N)? Skin(double u, double v, bool clamp = false)
        {
            double round = u * _c - v * _s, fore = u * _s + v * _c;
            var along = _a0 - fore;
            if (!clamp && (along < _along[0] - 1e-6 || along > _along[^1] + 1e-6))
                return null;
            along = Math.Clamp(along, _along[0], _along[^1]);
            var z = ZOf(along);
            var sig = _sig0 + round / _l0;
            sig -= 2 * Math.Round(sig / 2);
            var side = sig < 0 ? -1 : 1;
            Span<double> hs = stackalloc double[HullBody.MaxLoft + 2];
            Span<double> ys = stackalloc double[HullBody.MaxLoft + 2];
            var b = BandOf(z);
            var m = Path(b, z, hs, ys);
            var q = PointAt(hs, ys, m, Math.Abs(sig) * Len(hs, ys, m));
            return ([side * q.H, q.Y, z], FaceNormal(b, q.K, side));
        }

        /// <summary>The outward normal of the face of band b on path segment k, side s (from its four corners, so it leans with a taper).</summary>
        private double[] FaceNormal(int b, int k, int side)
        {
            Span<double> ha = stackalloc double[HullBody.MaxLoft + 2];
            Span<double> ya = stackalloc double[HullBody.MaxLoft + 2];
            Span<double> hb = stackalloc double[HullBody.MaxLoft + 2];
            Span<double> yb = stackalloc double[HullBody.MaxLoft + 2];
            double za = _rz[b], zb = _rz[Math.Min(b + 1, _rz.Length - 1)];
            var m = Path(b, za, ha, ya);
            Path(b, zb, hb, yb);
            k = Math.Clamp(k, 0, Math.Max(0, m - 2));
            double[] A0 = [side * ha[k], ya[k], za], A1 = [side * ha[k + 1], ya[k + 1], za], B0 = [side * hb[k], yb[k], zb], B1 = [side * hb[k + 1], yb[k + 1], zb];
            var d1 = new[] { B1[0] - A0[0], B1[1] - A0[1], B1[2] - A0[2] };
            var d2 = new[] { A1[0] - B0[0], A1[1] - B0[1], A1[2] - B0[2] };
            var nrm = new[] { d1[1] * d2[2] - d1[2] * d2[1], d1[2] * d2[0] - d1[0] * d2[2], d1[0] * d2[1] - d1[1] * d2[0] };
            // (the profile's own outward way: (dy, -dx) round the +x side)
            double ex = (ha[k + 1] - ha[k] + hb[k + 1] - hb[k]) / 2, ey = (ya[k + 1] - ya[k] + yb[k + 1] - yb[k]) / 2;
            double[] o = [side * ey, -ex, 0];
            var l = Math.Sqrt(nrm[0] * nrm[0] + nrm[1] * nrm[1] + nrm[2] * nrm[2]);
            if (l < 1e-12)
            {
                var lo = Math.Max(1e-12, Math.Sqrt(o[0] * o[0] + o[1] * o[1]));
                return [o[0] / lo, o[1] / lo, 0];
            }
            var sg = nrm[0] * o[0] + nrm[1] * o[1] < 0 ? -1 : 1;
            return [sg * nrm[0] / l, sg * nrm[1] / l, sg * nrm[2] / l];
        }

        /// <summary>The normals of every face a skin point lies on: one inside a face, two on a crease, more at a corner.</summary>
        private List<double[]> NormalsAt(double x, double y, double z)
        {
            var r = new List<double[]>(4);
            Span<double> hs = stackalloc double[HullBody.MaxLoft + 2];
            Span<double> ys = stackalloc double[HullBody.MaxLoft + 2];
            double ax = Math.Abs(x);
            var side = x < 0 ? -1 : 1;
            for (var b = 0; b < Bands; b++)
            {
                if (z < _rz[b] - OnEps || z > _rz[b + 1] + OnEps)
                    continue;
                var m = Path(b, Math.Clamp(z, _rz[b], _rz[b + 1]), hs, ys);
                // (the nearest segment, and any other that point is on)
                double best = double.MaxValue;
                var bk = 0;
                for (var k = 0; k < m - 1; k++)
                {
                    double dx = hs[k + 1] - hs[k], dy = ys[k + 1] - ys[k], l2 = dx * dx + dy * dy;
                    var f = l2 < 1e-24 ? 0 : Math.Clamp(((ax - hs[k]) * dx + (y - ys[k]) * dy) / l2, 0, 1);
                    double ex = ax - (hs[k] + dx * f), ey = y - (ys[k] + dy * f), d = Math.Sqrt(ex * ex + ey * ey);
                    if (l2 < 1e-24)
                        continue;
                    if (d < best)
                        (best, bk) = (d, k);
                    if (d < OnEps)
                        Add(FaceNormal(b, k, side));
                }
                if (best >= OnEps)
                    Add(FaceNormal(b, bk, side));
            }
            if (r.Count == 0)
                r.Add([x < 0 ? -1 : 1, 0, 0]);
            return r;

            void Add(double[] nv)
            {
                foreach (var e in r)
                    if (e[0] * nv[0] + e[1] * nv[1] + e[2] * nv[2] > 0.99999)
                        return;
                r.Add(nv);
            }
        }

        /// <summary>
        /// The lines (frame metres, two points each) along the body's middle, the spine and the keel, where a mirrored window meets its own
        /// twin; each with the face's outward normal just off it on this side.
        /// </summary>
        public List<((double U, double V) A, (double U, double V) B, double[] N)> Middles()
        {
            var r = new List<((double U, double V), (double U, double V), double[])>(2);
            foreach (var sg in (ReadOnlySpan<double>)[1.0, 0.0])
            {
                var ds = sg - _sig0;
                ds -= 2 * Math.Round(ds / 2);
                if (Math.Abs(ds) > FarSigma)
                    continue;
                var round = ds * _l0;
                (double U, double V) At(double rd, double fore) => (rd * _c + fore * _s, fore * _c - rd * _s);
                // (the face just this side of the line, 1 cm in towards the window's middle)
                var o = At(round - Math.Sign(round) * 0.01, 0);
                if (Skin(o.U, o.V, true) is not { } sk)
                    continue;
                r.Add((At(round, -1000), At(round, 1000), sk.N));
            }
            return r;
        }

        /// <summary>
        /// Whether the face whose outward normal is <paramref name="own"/> takes the wall on a skin point's crease: of two faces meeting
        /// there, only the one lower down (then further to port) does, so one crease never gets two walls in one place. True off a crease.
        /// </summary>
        public bool OwnsCrease((double X, double Y, double Z) p, double[] own, double cosTurn)
        {
            var ns = NormalsAt(p.X, p.Y, p.Z);
            foreach (var n in ns)
            {
                var dot = n[0] * own[0] + n[1] * own[1] + n[2] * own[2];
                if (dot >= cosTurn)
                    continue; // (own face, or one flat with it)
                if (n[1] < own[1] - 1e-9 || Math.Abs(n[1] - own[1]) <= 1e-9 && n[0] < own[0])
                    return false;
            }
            return true;
        }

        /// <summary>Is a skin point on a crease: on two faces that turn more than the angle whose cosine is <paramref name="cosTurn"/>?</summary>
        public bool Crease((double X, double Y, double Z) p, double cosTurn)
        {
            var ns = NormalsAt(p.X, p.Y, p.Z);
            for (var i = 0; i < ns.Count; i++)
                for (var j = i + 1; j < ns.Count; j++)
                    if (ns[i][0] * ns[j][0] + ns[i][1] * ns[j][1] + ns[i][2] * ns[j][2] < cosTurn)
                        return true;
            return false;
        }

        /// <summary>
        /// A skin point carried <paramref name="d"/> metres out of the skin (in, below 0), mitred: on a crease or a corner it lands on every
        /// face's own offset plane, so pieces laid off neighbouring faces meet there with no gap and no overlap.
        /// </summary>
        public (double, double, double) Offset((double X, double Y, double Z) p, double d)
        {
            if (d == 0)
                return p;
            var ns = NormalsAt(p.X, p.Y, p.Z);
            double mx, my, mz;
            if (ns.Count == 1)
                (mx, my, mz) = (ns[0][0] * d, ns[0][1] * d, ns[0][2] * d);
            else
            {
                // (least squares, n . m = d for every face's n: (sum n n^T + small I) m = d sum n)
                double a00 = 1e-6, a01 = 0, a02 = 0, a11 = 1e-6, a12 = 0, a22 = 1e-6, b0 = 0, b1 = 0, b2 = 0;
                foreach (var n in ns)
                {
                    (a00, a01, a02, a11, a12, a22) = (a00 + n[0] * n[0], a01 + n[0] * n[1], a02 + n[0] * n[2], a11 + n[1] * n[1], a12 + n[1] * n[2], a22 + n[2] * n[2]);
                    (b0, b1, b2) = (b0 + n[0] * d, b1 + n[1] * d, b2 + n[2] * d);
                }
                var det = a00 * (a11 * a22 - a12 * a12) - a01 * (a01 * a22 - a12 * a02) + a02 * (a01 * a12 - a11 * a02);
                mx = (b0 * (a11 * a22 - a12 * a12) - a01 * (b1 * a22 - a12 * b2) + a02 * (b1 * a12 - a11 * b2)) / det;
                my = (a00 * (b1 * a22 - a12 * b2) - b0 * (a01 * a22 - a12 * a02) + a02 * (a01 * b2 - b1 * a02)) / det;
                mz = (a00 * (a11 * b2 - b1 * a12) - a01 * (a01 * b2 - b1 * a02) + b0 * (a01 * a12 - a11 * a02)) / det;
                var ml = Math.Sqrt(mx * mx + my * my + mz * mz);
                var cap = 3 * Math.Abs(d); // (a sharp crease: no spike)
                if (ml > cap)
                    (mx, my, mz) = (mx * cap / ml, my * cap / ml, mz * cap / ml);
            }
            return (p.X + mx, p.Y + my, p.Z + mz);
        }

        /// <summary>Every face of the body (hull-local corners, wound out of the skin) whose frame box meets [u0, u1] x [v0, v1].</summary>
        public IEnumerable<List<(double X, double Y, double Z)>> Faces(double u0, double u1, double v0, double v1)
        {
            var ha = new double[HullBody.MaxLoft + 2];
            var ya = new double[HullBody.MaxLoft + 2];
            var hb = new double[HullBody.MaxLoft + 2];
            var yb = new double[HullBody.MaxLoft + 2];
            for (var b = 0; b < Bands; b++)
            {
                if (_n[b] == 0)
                    continue;
                double za = _rz[b], zb = _rz[b + 1];
                if (zb - za < 1e-9)
                    continue;
                var m = Path(b, za, ha, ya);
                Path(b, zb, hb, yb);
                foreach (var side in new[] { 1, -1 })
                    for (var k = 0; k < m - 1; k++)
                    {
                        (double, double, double) a0 = (side * ha[k], ya[k], za), a1 = (side * ha[k + 1], ya[k + 1], za);
                        (double, double, double) b0 = (side * hb[k], yb[k], zb), b1 = (side * hb[k + 1], yb[k + 1], zb);
                        if (Math.Abs(ha[k] - ha[k + 1]) + Math.Abs(ya[k] - ya[k + 1]) + Math.Abs(hb[k] - hb[k + 1]) + Math.Abs(yb[k] - yb[k + 1]) < 1e-9)
                            continue;
                        double fu0 = double.MaxValue, fu1 = double.MinValue, fv0 = double.MaxValue, fv1 = double.MinValue;
                        var far = false;
                        foreach (var q in new[] { a0, a1, b0, b1 })
                        {
                            var f = Frame(q.Item1, q.Item2, q.Item3);
                            if (f.U >= Far)
                            {
                                far = true;
                                break;
                            }
                            (fu0, fu1, fv0, fv1) = (Math.Min(fu0, f.U), Math.Max(fu1, f.U), Math.Min(fv0, f.V), Math.Max(fv1, f.V));
                        }
                        if (far || fu1 < u0 || fu0 > u1 || fv1 < v0 || fv0 > v1)
                            continue;
                        // (wound so its right-hand normal is out of the skin: the +x side runs keel to spine then aft)
                        yield return side > 0 ? [a0, a1, b1, b0] : [a0, b0, b1, a1];
                    }
            }
        }
    }

    /// <summary>A point of a clipped face: hull-local, its window-frame place, and the edge that starts at it (<see cref="GlazeEdge"/>).</summary>
    internal readonly record struct GlazePt(double X, double Y, double Z, double U, double V, int Tag)
    {
        public (double, double, double) P => (X, Y, Z);
    }

    /// <summary>What an edge of a clipped face lies on: a face's own edge (crease or ring), the glass's outline's edge i
    /// (<see cref="GlazeRim"/> + i) or the frame's (<see cref="GlazeOuter"/> + i).</summary>
    internal const int GlazeEdge = -1, GlazeRim = 0, GlazeOuter = 100_000;
    /// <summary>An edge on the body's middle where a mirrored window meets its twin (<see cref="GlazeMiddle"/>: a crease there, so a
    /// mullion runs on it; <see cref="GlazeMiddleFlat"/>: none), or along a flat window the glazed one gives way to (<see cref="GlazeKeep"/>).</summary>
    internal const int GlazeMiddle = -2, GlazeKeep = -3, GlazeMiddleFlat = -4, GlazeSplit = -5;

    private static GlazePt GlazeAt(SkinChart c, (double X, double Y, double Z) p, int tag)
    {
        var f = c.Frame(p.X, p.Y, p.Z);
        return new GlazePt(p.X, p.Y, p.Z, f.U, f.V, tag);
    }

    /// <summary>
    /// The part of polygon <paramref name="p"/> left of the outline's edge a to b (inside a counter-clockwise outline) or, <paramref name="outside"/>,
    /// right of it; each new point placed by its frame place (as <see cref="Cutout.Subtract"/> cuts the skin, so the hole and the glass
    /// share one edge), and the run along the edge tagged <paramref name="tag"/>.
    /// </summary>
    private static List<GlazePt> GlazeClip(SkinChart c, List<GlazePt> p, (double U, double V) a, (double U, double V) b, bool outside, int tag)
    {
        double F(GlazePt q) => (outside ? -1 : 1) * ((b.U - a.U) * (q.V - a.V) - (b.V - a.V) * (q.U - a.U));
        var r = new List<GlazePt>(p.Count + 2);
        for (var i = 0; i < p.Count; i++)
        {
            var (s, e) = (p[i], p[(i + 1) % p.Count]);
            double fs = F(s), fe = F(e);
            if (fs >= 0)
                r.Add(s);
            if (fs >= 0 != fe >= 0)
            {
                var t = fs / (fs - fe);
                r.Add(GlazeAt(c, (s.X + (e.X - s.X) * t, s.Y + (e.Y - s.Y) * t, s.Z + (e.Z - s.Z) * t), fs >= 0 ? tag : s.Tag));
            }
        }
        return r;
    }

    /// <summary>
    /// The skin clipped by a window's outlines (frame metres, counter-clockwise, convex): each face's part inside <paramref name="rim"/> (a pane),
    /// and, with <paramref name="outer"/>, each face's part inside it and outside the rim (the frame's band), hull-local.
    /// </summary>
    internal static (List<List<GlazePt>> Panes, List<List<GlazePt>> Band) Glaze(SkinChart c, List<(double U, double V)> rim, List<(double U, double V)>? outer,
        List<((double U, double V) A, (double U, double V) B, int Tag)>? cuts = null, List<List<(double U, double V)>>? keep = null,
        List<List<(double U, double V)>>? keepWide = null)
    {
        var big = outer ?? rim;
        double u0 = big.Min(q => q.U), u1 = big.Max(q => q.U), v0 = big.Min(q => q.V), v1 = big.Max(q => q.V);
        var panes = new List<List<GlazePt>>();
        var band = new List<List<GlazePt>>();
        foreach (var face in c.Faces(u0, u1, v0, v1))
        {
            var p = face.Select(q => GlazeAt(c, q, GlazeEdge)).ToList();
            // (kept to the window's side of the body's middle, where it meets its own mirror: window wrap step 3)
            foreach (var (a, b, tag) in cuts ?? [])
                if (p.Count >= 3)
                    p = GlazeClip(c, p, a, b, false, tag);
            if (p.Count < 3)
                continue;
            if (outer is not null)
            {
                for (var i = 0; i < outer.Count && p.Count >= 3; i++)
                    p = GlazeClip(c, p, outer[i], outer[(i + 1) % outer.Count], false, GlazeOuter + i);
                if (p.Count < 3)
                    continue;
            }
            for (var i = 0; i < rim.Count && p.Count >= 3; i++)
            {
                if (outer is not null)
                {
                    var o = GlazeClip(c, p, rim[i], rim[(i + 1) % rim.Count], true, GlazeRim + i);
                    if (o.Count >= 3)
                        band.AddRange(GlazeKeepOut(c, o, keepWide ?? keep));
                }
                p = GlazeClip(c, p, rim[i], rim[(i + 1) % rim.Count], false, GlazeRim + i);
            }
            if (p.Count >= 3)
                panes.AddRange(GlazeKeepOut(c, p, keep));
        }
        return (panes, band);
    }

    /// <summary>The parts of a clipped face outside every one of <paramref name="keep"/> (convex, counter-clockwise, frame metres): each
    /// a convex piece, its edges along a keep-out tagged <see cref="GlazeKeep"/>.</summary>
    private static IEnumerable<List<GlazePt>> GlazeKeepOut(SkinChart c, List<GlazePt> p, List<List<(double U, double V)>>? keep)
    {
        var parts = new List<List<GlazePt>> { p };
        foreach (var k in keep ?? [])
        {
            var next = new List<List<GlazePt>>();
            foreach (var q in parts)
            {
                var rest = q;
                for (var i = 0; i < k.Count && rest.Count >= 3; i++)
                {
                    var o = GlazeClip(c, rest, k[i], k[(i + 1) % k.Count], true, GlazeSplit);
                    if (o.Count >= 3)
                        next.Add(o);
                    rest = GlazeClip(c, rest, k[i], k[(i + 1) % k.Count], false, GlazeSplit);
                }
                // (what is left is inside the keep-out: the flat window there is laid instead)
            }
            // (a cut runs on along each keep-out edge's line past its ends, between the pieces outside it: only the run on the
            // keep-out's own outline is its edge; the rest is a seam inside the glass, with no wall)
            for (var n = 0; n < next.Count; n++)
                for (var i = 0; i < next[n].Count; i++)
                    if (next[n][i].Tag == GlazeSplit)
                    {
                        var (a, b) = (next[n][i], next[n][(i + 1) % next[n].Count]);
                        double mu = (a.U + b.U) / 2, mv = (a.V + b.V) / 2;
                        var on = true;
                        for (var j = 0; j < k.Count && on; j++)
                        {
                            var (e0, e1) = (k[j], k[(j + 1) % k.Count]);
                            on = (e1.U - e0.U) * (mv - e0.V) - (e1.V - e0.V) * (mu - e0.U) >= -1e-6 * Math.Max(1, Math.Abs(e1.U - e0.U) + Math.Abs(e1.V - e0.V));
                        }
                        if (on)
                            next[n][i] = a with { Tag = GlazeKeep };
                    }
            parts = next;
        }
        return parts;
    }

    /// <summary>A glazed window's chart, kept by its body's shape and its place on it (capped like every static cache).</summary>
    private static readonly Dictionary<string, SkinChart> GlazeCharts = [];
    private const int GlazeChartMax = 64;

    /// <summary>Is window piece p glazed into its skin: wrap ticked, on the skin (on a bow or stern cap it is laid flat until the
    /// cap is a face a window can run onto, step 3 of the briefs).</summary>
    /// <summary>
    /// Is window <paramref name="p"/> glazed into its skin? Its wrap ticked, or a flat one on the skin lying across a bend of hull
    /// <paramref name="h"/> (<see cref="FlatAcrossBend"/>): laid flat, its glass stood off the hull with its plate showing through it and
    /// its opening reached along the ship as a slot in the lining (Sean's Grafter S side window, 2026-12-04), so it is glazed as a
    /// wrapped one is.
    /// </summary>
    internal static bool Glazed(Piece p, HullBody? h) =>
        p.Wrap ? p.Surface is not ("fore" or "aft") : h is not null && p.Surface == "skin" && DesignWindowPieces.Is(p) && FlatAcrossBend(h, p);

    internal static SkinChart GlazeChart(HullBody h, Piece p)
    {
        var key = h.ShapeKey() + "|" + R(p.Z) + "|" + R(p.T) + "|" + p.Side + "|" + R(p.Turn);
        lock (GlazeCharts)
        {
            if (GlazeCharts.TryGetValue(key, out var hit))
                return hit;
            if (GlazeCharts.Count >= GlazeChartMax)
                GlazeCharts.Clear();
            var c = new SkinChart(h, p.Z, p.T, p.Side, p.Turn);
            GlazeCharts[key] = c;
            return c;
        }
    }

    /// <summary>A glazed window's cut through its skin on one copy (world points), as a <see cref="Cutout"/>: its glass's outline in its
    /// skin's frame (<paramref name="flip"/>: the copy across its body's middle, a mirror or a pair's twin).</summary>
    private static Cutout GlazeCut(SkinChart c, List<(double U, double V)> poly, double cx, HullBody h, bool flip) =>
        new([0, 0, 0], [1, 0, 0], [0, 1, 0], [0, 0, 1], poly)
        {
            Map = q => c.Frame(flip ? -(q.Item1 - cx) : q.Item1 - cx, q.Item2 - h.Y, q.Item3 - h.Z),
        };

    /// <summary>
    /// One pane of a glazed window: a face's part inside its glass's outline (<see cref="Poly"/>, hull-local on its own copy), flat on that
    /// face. With the box round it on its face's plane (ship's frame: middle <see cref="O"/>, axes <see cref="X"/> and <see cref="Z"/>, its
    /// sides <see cref="A0"/>..<see cref="B1"/>), its corners recessed as the piece is (<see cref="C"/>: -x -z, +x -z, +x +z, -x +z, as
    /// <see cref="PieceGlass"/>'s) and the way in, so it opens whichever room lies behind it as a window of its own (<see cref="Opens"/>).
    /// </summary>
    internal sealed class GlazePane
    {
        public required List<GlazePt> Poly;
        public required double[] N, O, X, Z, In;
        public required List<double[]> C;
        public double A0, A1, B0, B1;
        public (double[]? Q, double T, Room? Room) Opens;

        /// <summary>A ship's-frame point's place in the pane's box (0 to 1 along X and Z).</summary>
        public (double A, double B) In01((double X, double Y, double Z) p)
        {
            double dx = p.X - O[0], dy = p.Y - O[1], dz = p.Z - O[2];
            double a = dx * X[0] + dy * X[1] + dz * X[2], b = dx * Z[0] + dy * Z[1] + dz * Z[2];
            return ((a - A0) / Math.Max(1e-6, A1 - A0), (b - B0) / Math.Max(1e-6, B1 - B0));
        }
    }

    /// <summary>A glazed window as laid on its own copy of its body: its chart, its panes, its frame's band and its glass's outline (frame metres).</summary>
    internal sealed class GlazeLay
    {
        public required SkinChart Chart;
        public required double Cx, Hy, Hz;
        public required List<GlazePane> Panes;
        public required List<List<GlazePt>> Band;
        public required List<(double U, double V)> Rim;
        public bool Mullions;
        public double MullionW;
        /// <summary>Faces too narrow for glass between two mullions (under twice a mullion's width): laid as one solid post, crease to
        /// crease, as a canopy's corner post is (Fable's review of step 2, 2026-12-04).</summary>
        public List<List<GlazePt>> Posts = [];
        /// <summary>Flat windows inside this one (frame metres): its glass gives way to their glass (running on under their frames, so
        /// no slit of hole shows beside them), its frame band and mullions to their frames with a margin (<see cref="KeepWide"/>: a
        /// mullion meeting one at a slant stopped short of its frame, not through it).</summary>
        public List<List<(double U, double V)>> Keep = [], KeepWide = [];

        public (double, double, double) World((double X, double Y, double Z) p) => (Cx + p.X, Hy + p.Y, Hz + p.Z);
    }

    /// <summary>
    /// Window p glazed into its body (<see cref="Glazed"/>): its glass's outline (its size and hole) and its frame's clipped from every face
    /// once (<see cref="Glaze"/>), and each pane's box on its face. Its <see cref="GlazePane.Opens"/> are left for the caller, who has the design.
    /// </summary>
    internal static GlazeLay GlazeLayOf(HullBody h, Piece p, ShipDesign? d = null)
    {
        var c = GlazeChart(h, p);
        var across = PieceKinds.Find(p.Kind)?.Footprint is not null ? p.Hole : 1;
        var S = p.Size * across;
        var rim = DesignWindowPieces.Ccw(DesignWindowPieces.Outline(p).Select(q => (q.U * S, q.V * S)).ToList());
        var outer = DesignWindowPieces.Ccw(DesignWindowPieces.Outline(p, p.FrameW / p.Size).Select(q => (q.U * S, q.V * S)).ToList());
        var cx = h.CopyX(Math.Min(p.Copy, h.Copies - 1));
        // Mirrored: kept to its own side of the spine and keel, where it meets its twin; one mullion on the middle where that is a crease
        // (each side lays its half), none where it is flat (Fable's review of step 2, 2026-12-04: two frames side by side read as a bar).
        var cuts = new List<((double U, double V) A, (double U, double V) B, int Tag)>();
        if (p.Mirror)
            foreach (var (a, b, n) in c.Middles())
            {
                // (the window's middle, the frame's origin, on the left of a to b: inside, as a counter-clockwise outline's edges run)
                var left = (b.U - a.U) * (0 - a.V) - (b.V - a.V) * (0 - a.U) > 0;
                var crease = Math.Abs(n[0]) > Math.Sin(MullionTurn / 2 * Math.PI / 180);
                cuts.Add(left ? (a, b, crease ? GlazeMiddle : GlazeMiddleFlat) : (b, a, crease ? GlazeMiddle : GlazeMiddleFlat));
            }
        var keep = d is null ? [] : GlazeKeeps(d, h, p, c, cx, outer, 0.5, 0); // (under the middle of its frame: the two
        // shapes differ a few cm where the flat one is cast down its own normal onto a sloping skin)
        var keepWide = d is null ? [] : GlazeKeeps(d, h, p, c, cx, outer, 1, 0.02 + p.MullionW / 2);
        var (polys, band) = Glaze(c, rim, outer, cuts, keep, keepWide);
        var l = new GlazeLay
        {
            Chart = c, Cx = cx, Hy = h.Y, Hz = h.Z, Panes = [], Band = band, Rim = rim, Mullions = p.Mullions, MullionW = p.MullionW, Keep = keep, KeepWide = keepWide,
        };
        foreach (var poly in polys)
        {
            // (its plane: the normal of its polygon, which lies on one face; its X along the outline's own U where that lies in the plane)
            double nx = 0, ny = 0, nz = 0, mx = 0, my = 0, mz = 0;
            for (var i = 0; i < poly.Count; i++)
            {
                var (a, b) = (poly[i], poly[(i + 1) % poly.Count]);
                nx += (a.Y - b.Y) * (a.Z + b.Z);
                ny += (a.Z - b.Z) * (a.X + b.X);
                nz += (a.X - b.X) * (a.Y + b.Y);
                (mx, my, mz) = (mx + a.X / poly.Count, my + a.Y / poly.Count, mz + a.Z / poly.Count);
            }
            var nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (nl < 1e-9)
                continue;
            double[] n = [nx / nl, ny / nl, nz / nl]; // (the polygon is wound out of the skin)
            double uc = poly.Average(q => q.U), vc = poly.Average(q => q.V);
            var x = c.Skin(uc + 0.05, vc, true) is { } s1 && c.Skin(uc - 0.05, vc, true) is { } s0
                ? new[] { s1.P[0] - s0.P[0], s1.P[1] - s0.P[1], s1.P[2] - s0.P[2] } : [1.0, 0, 0];
            var xn = x[0] * n[0] + x[1] * n[1] + x[2] * n[2];
            x = [x[0] - n[0] * xn, x[1] - n[1] * xn, x[2] - n[2] * xn];
            var xl = Math.Sqrt(x[0] * x[0] + x[1] * x[1] + x[2] * x[2]);
            if (xl < 1e-9)
                x = Math.Abs(n[1]) < 0.9 ? [n[2], 0, -n[0]] : [1, 0, 0];
            xl = Math.Sqrt(x[0] * x[0] + x[1] * x[1] + x[2] * x[2]);
            x = [x[0] / xl, x[1] / xl, x[2] / xl];
            // (Z = X x N... so X, N (as Y) and Z run as a Place's X, Y, Z do: X = Y x Z)
            double[] z = [n[1] * x[2] - n[2] * x[1], n[2] * x[0] - n[0] * x[2], n[0] * x[1] - n[1] * x[0]];
            var o = l.World((mx, my, mz));
            double[] ow = [o.Item1, o.Item2, o.Item3];
            double a0 = double.MaxValue, a1 = double.MinValue, b0 = double.MaxValue, b1 = double.MinValue;
            foreach (var q in poly)
            {
                var w = l.World(q.P);
                double dx = w.Item1 - ow[0], dy = w.Item2 - ow[1], dz = w.Item3 - ow[2];
                double qa = dx * x[0] + dy * x[1] + dz * x[2], qb = dx * z[0] + dy * z[1] + dz * z[2];
                (a0, a1, b0, b1) = (Math.Min(a0, qa), Math.Max(a1, qa), Math.Min(b0, qb), Math.Max(b1, qb));
            }
            // (a long sliver between creases, not a scrap left where the glass gives way to a flat window or a rim's corner)
            // (a strip's shape: its area near its box's, not a triangle where a ring seam meets a crease)
            var (narrow, along) = (Math.Min(a1 - a0, b1 - b0), Math.Max(a1 - a0, b1 - b0));
            if (p.Mullions && narrow < 2 * p.MullionW && along > 3 * narrow && nl / 2 > 0.6 * narrow * along
                && poly.Any(q => q.Tag == GlazeEdge) && poly.All(q => q.Tag is not (GlazeKeep or GlazeSplit)))
            {
                l.Posts.Add(poly);
                continue;
            }
            var cs = new List<double[]>(4);
            foreach (var (sa, sb) in new[] { (a0, b0), (a1, b0), (a1, b1), (a0, b1) })
                cs.Add([ow[0] + x[0] * sa + z[0] * sb - n[0] * p.Recess, ow[1] + x[1] * sa + z[1] * sb - n[1] * p.Recess, ow[2] + x[2] * sa + z[2] * sb - n[2] * p.Recess]);
            l.Panes.Add(new GlazePane { Poly = poly, N = n, O = ow, X = x, Z = z, In = [-n[0], -n[1], -n[2]], C = cs, A0 = a0, A1 = a1, B0 = b0, B1 = b1 });
        }
        return l;
    }

    /// <summary>
    /// The flat (unglazed) hull windows on the same body that lie inside glazed window p's frame (frame metres, counter-clockwise): its glass
    /// gives way to each, rather than both being drawn (Fable's review of step 2, 2026-12-04: a flat nose window inside a canopy tangled
    /// their frames). Each is its frame's outline, on its own place or its mirror twin's, whichever lies on this side.
    /// </summary>
    private static List<List<(double U, double V)>> GlazeKeeps(ShipDesign d, HullBody h, Piece p, SkinChart c, double cx, List<(double U, double V)> outer,
        double frameShare, double extra, List<Piece>? bent = null)
    {
        var r = new List<List<(double U, double V)>>();
        double u0 = outer.Min(q => q.U), u1 = outer.Max(q => q.U), v0 = outer.Min(q => q.V), v1 = outer.Max(q => q.V);
        foreach (var q in d.Pieces)
        {
            if (q == p || q.Hull != p.Hull || !DesignWindowPieces.Is(q) || Glazed(q, h) || PieceKinds.Find(q.Kind) is not { } kind)
                continue;
            // (a mirrored or paired glazed window is laid once and copied: it gives way only to a flat window its twin meets the same
            // way, a mirrored or paired one or one on the middle, or the copy would give way to nothing, a hole open to the sky)
            var onMiddle = Math.Abs(Where(h, q).O[0] - cx) < 0.05;
            if (p.Mirror && !q.Mirror && !onMiddle || p.Pair && !q.Pair && !onMiddle)
                continue;
            var qs = q.Size * (kind.Footprint is not null ? q.Hole : 1);
            var ring = DesignWindowPieces.Outline(q, (q.FrameW * frameShare + extra) / q.Size); // (out to a share of its own frame, and on)
            var wq = Where(h, q);
            foreach (var w in q.Mirror ? [wq, MirrorPlace(wq, h.CopyX(Math.Min(q.Copy, h.Copies - 1)))] : new[] { wq })
            {
                var poly = new List<(double U, double V)>(ring.Count);
                foreach (var (u, v) in ring)
                {
                    double x = w.O[0] + w.X[0] * u * qs + w.Z[0] * v * qs, y = w.O[1] + w.X[1] * u * qs + w.Z[1] * v * qs, z = w.O[2] + w.X[2] * u * qs + w.Z[2] * v * qs;
                    var f = c.Frame(x - cx, y - h.Y, z - h.Z);
                    if (f.U >= SkinChart.Far || Math.Abs(f.N) > 2)
                        break;
                    poly.Add((f.U, f.V));
                }
                if (poly.Count < ring.Count || poly.Max(t => t.U) < u0 || poly.Min(t => t.U) > u1 || poly.Max(t => t.V) < v0 || poly.Min(t => t.V) > v1)
                    continue;
                // (one cast across a crease of the skin bends in the chart; the cut is a convex outline's, and its hull overshoots the
                // flat window there, so it is left to the Checks' warning and both are drawn)
                var hull = Hull2(poly);
                if (Area2(poly) < 0.97 * Area2(hull))
                {
                    bent?.Add(q);
                    continue;
                }
                r.Add(hull);
            }
        }
        return r;
    }

    /// <summary>A crease mullion's height as a share of the frame's (its width is the piece's, <see cref="Piece.MullionW"/>: by default half
    /// the frame's band, Fable's review of step 1, 2026-12-04).</summary>
    private const double MullionHeight = 0.7;

    /// <summary>The least turn between two faces (degrees) that is a crease a mullion runs along: a flat seam between two bands gets none.</summary>
    private const double MullionTurn = 2;

    /// <summary>
    /// A glazed window's glass, reveal, frame, crease mullions, plates and sleeves, into <paramref name="m"/> in the ship's frame
    /// (<see cref="LayWindow"/> for a glazed window). Every point is a skin point carried out of the skin mitred (<see cref="SkinChart.Offset"/>),
    /// so the panes on two faces meet on their crease and a strip turns it as one piece. Each pane is closed behind by a plate where no room
    /// is behind it, lined in to the opening of a box room behind it, or (a room out to the hull) closed out to its opening's box.
    /// </summary>
    private static void LayGlazed(ShipDesign d, WindowLay l, GlazeLay g, DesignMesh m)
    {
        var c = g.Chart;
        var glass = DesignMesh.Hex(PieceKinds.Glow);
        var gun = DesignMesh.Hex(PieceKinds.Gun);
        var armour = DesignMesh.Hex(PieceKinds.Armour);
        var rc = l.Recess;
        var well = l.Depth + 0.06;
        (double, double, double) Out(GlazePt q, double dd) => g.World(c.Offset(q.P, dd));
        // Into a room out to the hull, the glass stands no further in than the lining's face, and its reveal ends just past it, where the
        // lining (cut to the glass's outline, GlazeCut) covers its end: deeper, the glass stood in the room in a dark box of reveal, and
        // where two of its edges met at a sharp tip they made a dark pocket (Sean's Grafter S sill corners, 2026-12-05).
        double Cap(GlazePane p) => p.Opens is { Q: not null, Room: { ToHull: true } r } ? ShellInset + Math.Clamp(r.WallThick, 0, Room.WallThickMax) - rc : double.MaxValue;
        double Back(GlazePane p, double back) => Math.Max(Math.Min(back, Cap(p) - 0.005), l.Double && back > 0.02 ? 0.03 : 0);
        double WellOf(GlazePane p) => Math.Min(well, Math.Max(Back(p, l.Depth) + 0.01, Cap(p) + 0.01));
        // (a polygon wound out of the skin; inward: drawn the other way round, as the flat window's glass is)
        void Poly(List<GlazePt> p, double dd, (byte, byte, byte) col, bool inward)
        {
            var w = p.Select(q => Out(q, dd)).ToList();
            for (var i = 1; i < w.Count - 1; i++)
                if (inward)
                    m.Tri(w[0], w[i + 1], w[i], col, false);
                else
                    m.Tri(w[0], w[i], w[i + 1], col, false);
        }
        static IEnumerable<(GlazePt A, GlazePt B)> Edges(List<GlazePt> p, Func<int, bool> on)
        {
            for (var i = 0; i < p.Count; i++)
                if (on(p[i].Tag))
                    yield return (p[i], p[(i + 1) % p.Count]);
        }
        static bool OnRim(int t) => t >= GlazeRim && t < GlazeOuter;
        static bool OnOuter(int t) => t >= GlazeOuter;
        // The glass: each pane flat on its face, the inner one its depth in, both recessed as the piece asks.
        void Panes(double back) => m.Pane(() =>
        {
            foreach (var p in g.Panes)
                Poly(p.Poly, -rc - Back(p, back), glass, true);
        });
        if (l.Double)
            Panes(0.02);
        Panes(l.Depth);
        // The reveal from the skin in to just past the inner pane, round the glass's outline.
        foreach (var p in g.Panes)
        {
            var pw = WellOf(p);
            // (into a room out to the hull: dark to the glass, then the lining's own colour on through the shell and its panels, an embrasure
            // closing the cut edges of the lining round the glass, which showed open as dark hairlines and slits, Sean's Grafter S 2026-12-05)
            var emb = p.Opens is { Q: not null, Room: { ToHull: true } er } ? er : null;
            var gw = emb is null ? pw : Back(p, l.Depth);
            var ew = emb is null ? 0 : Cap(p) + (emb.Interior != "Off" ? Math.Min(EmbrasurePanels + (emb.Wear is "Worn" or "Wrecked" ? DesignScene.WearDepth : 0), LiningUnder) : 0.004);
            // (a shade under the panels' own colour: the sill caught the cabin lights as a white line across the front wall, 2026-12-05)
            var ec = emb is null ? gun : DesignMesh.Tone(DesignMesh.Hex(DesignRecess.RevealColour(emb)), EmbrasureTone);
            foreach (var (a, b) in Edges(p.Poly, t => OnRim(t) || t == GlazeKeep)) // (and where it gives way to a flat window: no slit beside it)
            {
                m.Quad(Out(b, 0.02 - rc), Out(a, 0.02 - rc), Out(a, -rc - gw), Out(b, -rc - gw), gun, false);
                if (emb is not null && ew > gw)
                    m.Quad(Out(b, -rc - gw), Out(a, -rc - gw), Out(a, -rc - ew), Out(b, -rc - ew), ec, false);
            }
        }
        // The frame: a strip round the glass on the skin, standing proud of it (as PieceKinds.WindowFrame's armour), its top mitred over
        // every crease it crosses, its inner side down to the reveal and its outer side into the skin.
        var top = l.Proud - rc;
        foreach (var p in g.Band)
        {
            Poly(p, top, armour, false);
            foreach (var (a, b) in Edges(p, OnRim))
                m.Quad(Out(a, top), Out(b, top), Out(b, 0.02 - rc), Out(a, 0.02 - rc), armour, false);
            foreach (var (a, b) in Edges(p, t => OnOuter(t) || t == GlazeKeep)) // (and where it stops short of a flat window's frame)
                m.Quad(Out(a, top), Out(b, top), Out(b, -0.02 - rc), Out(a, -0.02 - rc), armour, false);
        }
        // Crease mullions (Sean's canopy, Fable's review 2026-12-04): on every crease inside the glass a strip half the frame's width, half
        // of it on each pane, mitred over the crease as the frame is, so the panes read as joined panes, not one bent sheet.
        if (g.Mullions)
        {
            var hw = g.MullionW / 2;
            var mt = MullionHeight * l.Proud - rc;
            var cosTurn = Math.Cos(MullionTurn * Math.PI / 180);
            foreach (var p in g.Panes)
                foreach (var (a, b) in Edges(p.Poly, t => t is GlazeEdge or GlazeMiddle))
                {
                    var mid = ((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);
                    if (a.Tag == GlazeEdge && !c.Crease(mid, cosTurn))
                        continue;
                    // (its half on this pane: in from the crease along the pane's plane, square to the crease)
                    double ex = b.X - a.X, ey = b.Y - a.Y, ez = b.Z - a.Z;
                    var n = p.N;
                    double px = n[1] * ez - n[2] * ey, py = n[2] * ex - n[0] * ez, pz = n[0] * ey - n[1] * ex;
                    var pl = Math.Sqrt(px * px + py * py + pz * pz);
                    if (pl < 1e-9)
                        continue;
                    double cxm = p.Poly.Average(q => q.X) - mid.Item1, cym = p.Poly.Average(q => q.Y) - mid.Item2, czm = p.Poly.Average(q => q.Z) - mid.Item3;
                    var sg = px * cxm + py * cym + pz * czm < 0 ? -1 : 1;
                    (px, py, pz) = (sg * px * hw / pl, sg * py * hw / pl, sg * pz * hw / pl);
                    var strip = new List<GlazePt>
                    {
                        a with { Tag = GlazeEdge }, GlazeAt(c, (a.X + px, a.Y + py, a.Z + pz), GlazeEdge),
                        GlazeAt(c, (b.X + px, b.Y + py, b.Z + pz), GlazeEdge), b with { Tag = GlazeEdge },
                    };
                    // (wound out of the skin as the pane is: a, b run with the pane, so the strip runs a, a+, b+, b the other way round)
                    strip.Reverse();
                    for (var i = 0; i < g.Rim.Count && strip.Count >= 3; i++)
                        strip = GlazeClip(c, strip, g.Rim[i], g.Rim[(i + 1) % g.Rim.Count], false, GlazeRim + i);
                    if (strip.Count < 3)
                        continue;
                    // (stopping at a flat window's frame the glass gives way to)
                    foreach (var part in GlazeKeepOut(c, strip, g.KeepWide))
                    {
                        Poly(part, mt, armour, false);
                        // (its side down to the glass: the edge in from the crease, not the one on it, the rim or a flat window's frame)
                        for (var i = 0; i < part.Count; i++)
                        {
                            var (q0, q1) = (part[i], part[(i + 1) % part.Count]);
                            if (OnRim(q0.Tag) || q0.Tag is GlazeKeep or GlazeSplit || OnSegment(((q0.X + q1.X) / 2, (q0.Y + q1.Y) / 2, (q0.Z + q1.Z) / 2), a, b))
                                continue;
                            m.Quad(Out(q0, mt), Out(q1, mt), Out(q1, -rc - 0.01), Out(q0, -rc - 0.01), armour, false);
                        }
                    }
                }
        }
        // Posts: a face too narrow for glass between two mullions, one solid piece from crease to crease, its top a few mm under the
        // mullions' (no shared face) and its sides down past the reveal, so the hole under it is closed (Fable's review of step 2).
        if (g.Posts.Count > 0)
        {
            var postWell = g.Panes.Count > 0 ? g.Panes.Min(WellOf) : well; // (a post beside panes into a room out to the hull ends as their reveal does)
            var ptop = (g.Mullions ? MullionHeight * l.Proud : l.Proud) - rc - 0.004;
            var cosTurn = Math.Cos(MullionTurn * Math.PI / 180);
            // (a crease two posts share gets one wall, from the lower face, so the hairline crack where their tops meet shows it, not the
            // hole under it: two walls on one crease drew as a dashed line, Fable's review of step 3)
            foreach (var p in g.Posts)
            {
                // (its face's outward normal, hull-local: the polygon is wound out of the skin)
                double nx = 0, ny = 0, nz = 0;
                for (var i = 0; i < p.Count; i++)
                {
                    var (a, b) = (p[i], p[(i + 1) % p.Count]);
                    (nx, ny, nz) = (nx + (a.Y - b.Y) * (a.Z + b.Z), ny + (a.Z - b.Z) * (a.X + b.X), nz + (a.X - b.X) * (a.Y + b.Y));
                }
                var nl = Math.Max(1e-12, Math.Sqrt(nx * nx + ny * ny + nz * nz));
                double[] pn = [nx / nl, ny / nl, nz / nl];
                Poly(p, ptop, armour, false);
                Poly(p, -rc - postWell, armour, true);
                for (var i = 0; i < p.Count; i++)
                {
                    var (q0, q1) = (p[i], p[(i + 1) % p.Count]);
                    var mq = ((q0.X + q1.X) / 2, (q0.Y + q1.Y) / 2, (q0.Z + q1.Z) / 2);
                    // (beside a pane, whose mullion meets it, it always walls; beside another post only the lower one does)
                    if (!c.OwnsCrease(mq, pn, cosTurn) && g.Posts.Any(o => o != p && Enumerable.Range(0, o.Count).Any(j => OnSegment(mq, o[j], o[(j + 1) % o.Count]))))
                        continue;
                    // (on a crease it stands 3 mm over the tops, a hairline ridge: the two faces' tops meet there at different points,
                    // and the cracks between showed pale as a dashed line)
                    var wt = c.Crease(mq, cosTurn) ? ptop + 0.003 : ptop;
                    m.Quad(Out(q0, wt), Out(q1, wt), Out(q1, -rc - postWell), Out(q0, -rc - postWell), armour, false);
                }
            }
        }
        // Behind each pane: whichever room is behind that pane (Sean's "Cabin window opaque in the Bridge": a window across two rooms opens
        // both), as a flat window's is.
        var plate = DesignMesh.Hex(DesignRecess.RevealColour(null));
        foreach (var p in g.Panes)
        {
            switch (p.Opens)
            {
                case { Q: null }:
                    // No room behind it: a plate closes the reveal's inner end, so the glass is seen against it, not a dark well.
                    Poly(p.Poly, -rc - well, plate, true);
                    break;
                case { Q: { } q, Room: { ToHull: false } room }:
                {
                    // A box room behind: lined from the reveal's inner end in to the opening in its wall, each point placed between the
                    // opening's corners as it lies in the pane's box.
                    var inner = p.C.Select(v => new[] { v[0] - p.N[0] * well, v[1] - p.N[1] * well, v[2] - p.N[2] * well }).ToList();
                    var wall = OpeningCorners(d, q, inner);
                    (double, double, double) OnWall(GlazePt v)
                    {
                        var (fa, fb) = p.In01(g.World(v.P));
                        (fa, fb) = (Math.Clamp(fa, 0, 1), Math.Clamp(fb, 0, 1));
                        var o = new double[3];
                        for (var k = 0; k < 3; k++)
                            o[k] = (1 - fb) * ((1 - fa) * wall[0][k] + fa * wall[1][k]) + fb * ((1 - fa) * wall[3][k] + fa * wall[2][k]);
                        return (o[0], o[1], o[2]);
                    }
                    var col = DesignMesh.Hex(l.RevealClad ? DesignRecess.RevealColour(room) : PieceKinds.Gun);
                    foreach (var (a, b) in Edges(p.Poly, OnRim))
                        m.Quad(Out(b, -rc - well), Out(a, -rc - well), OnWall(a), OnWall(b), col, false);
                    break;
                }
                case { Q: not null, Room: { ToHull: true } }:
                    // A room out to the hull behind: its lining and panels end at the glass's own outline (LiningCuts), where the reveal
                    // meets them, so nothing closes it. (A plate over the box round the pane, out to where the lining was opened, stood in
                    // Sean's Grafter S cockpit as a grey slab across a long slanting pane, 2026-12-04.)
                    break;
            }
        }
    }

    /// <summary>
    /// A glazed pane's cut through the lining of a room out to the hull behind it: the pane's outline on its plane (O, X, Z, outward N),
    /// carried in along -N to <see cref="Deep"/> and out a little past the skin. The lining and the interior panels lose what lies inside it,
    /// so they end at the glass's own outline (Sean's Grafter S, 2026-12-04: the box round a long slanting pane opened them far past the
    /// glass, and the plate that closed the box stood in the cockpit as a grey slab).
    /// </summary>
    internal sealed class LiningCut
    {
        public required double[] O, X, Z, N;
        public required List<(double A, double B)> Poly;
        public double Deep, Sg;
        public double[] Lo = [], Hi = [];
    }

    /// <summary>The cuts of every glazed window's panes that open a room out to the hull (mirrored and paired copies too).</summary>
    internal static List<LiningCut> LiningCuts(ShipDesign d, double lining = double.MaxValue)
    {
        var o = new List<LiningCut>();
        foreach (var p in d.Pieces)
        {
            if (d.Hull(p.Hull) is not { } h || !Glazed(p, h) || PieceKinds.Find(p.Kind) is not { Socket: "window" })
                continue;
            var gl = GlazeLayOf(h, p, d);
            var mine = new List<LiningCut>();
            foreach (var pane in gl.Panes)
            {
                if (pane.Opens.Room is not { ToHull: true } && PieceWindow(d, pane.C, pane.In, true).Room is not { ToHull: true })
                    continue;
                var deep = Math.Min(p.Recess + Math.Max(0.05, p.Depth) + 0.06 + 0.05, lining);
                // (its creases and seams cut right to the line: the lining is cut once it lies on the skin, so a cut square to its face
                // meets the next face's lining only past the crease, outside its outline; held 1.5 cm in, the lining left on each crease showed
                // as a grey bar down a windscreen's spine and along its mullions, Sean's Grafter S, 2026-12-04)
                var pts = InsetRim(pane, gl, CutInset, 0); // (3 mm past the embrasure that closes its edge: LayGlazed)
                if (pts.Count < 3)
                    continue;
                var cut = MakeCut(pane.O, pane.X, pane.Z, pane.N, pts, deep);
                if (Convex(cut))
                    mine.Add(cut);
                else
                    for (var i = 1; i + 1 < pts.Count; i++) // (a bent outline's pane: in a fan of triangles, each convex)
                        mine.Add(MakeCut(pane.O, pane.X, pane.Z, pane.N, [pts[0], pts[i], pts[i + 1]], deep));
            }
            var cx = h.CopyX(Math.Min(p.Copy, h.Copies - 1));
            if (p.Mirror)
                foreach (var c in mine.ToArray())
                    mine.Add(MirrorCut(c, cx));
            if (p.Pair && h.Copies == 2)
                foreach (var c in mine.ToArray())
                    mine.Add(MirrorCut(c, 0));
            o.AddRange(mine);
        }
        return o;

        static bool Convex(LiningCut c)
        {
            var q = c.Poly;
            for (var i = 0; i < q.Count; i++)
            {
                var (a, b, e) = (q[i], q[(i + 1) % q.Count], q[(i + 2) % q.Count]);
                if (c.Sg * ((b.A - a.A) * (e.B - b.B) - (b.B - a.B) * (e.A - b.A)) < -1e-9)
                    return false;
            }
            return true;
        }

        static LiningCut MirrorCut(LiningCut c, double cx)
        {
            var pts = c.Poly.Select(v => new[] { 2 * cx - (c.O[0] + c.X[0] * v.A + c.Z[0] * v.B), c.O[1] + c.X[1] * v.A + c.Z[1] * v.B, c.O[2] + c.X[2] * v.A + c.Z[2] * v.B }).ToList();
            return MakeCut([2 * cx - c.O[0], c.O[1], c.O[2]], [-c.X[0], c.X[1], c.X[2]], [-c.Z[0], c.Z[1], c.Z[2]], [-c.N[0], c.N[1], c.N[2]], pts, c.Deep);
        }
    }

    /// <summary>How far in from the glass's rim a pane's <see cref="LiningCut"/> runs (m): the lining's cut edge tucks behind the reveal's
    /// wall, whose foot follows the skin's normals at the rim, not the pane's, and a slit showed the bare skin between them.</summary>
    private const double CutInset = 0.003;

    /// <summary>How far past the lining's face a glazed pane's embrasure reaches in a room with interior panels: through the panels to
    /// their faces (<see cref="LayGlazed"/>), which stand <see cref="DesignScene.HullSideOff"/> off a side out to the hull (3 cm left
    /// their cut edges open as a dark step round the windscreen, Sean's Grafter S 2026-12-05). A worn room's panels stand further off.</summary>
    private const double EmbrasurePanels = DesignScene.HullSideOff + 0.012;

    /// <summary>The embrasure's shade against the room's panel colour.</summary>
    private const double EmbrasureTone = 0.8;

    /// <summary>How far under a room's shell its interior panels reach, at most (InteriorInset and the panels' own depth): a pane's
    /// cut goes no deeper (<see cref="GlazeCut"/>).</summary>
    private const double LiningUnder = 0.15;

    /// <summary>A pane's outline (ship frame) with its rim's edges moved in by e on its plane, and its creases and seams by
    /// <paramref name="crease"/>: a pane's cut, square to its own face, reaches past a crease into the lining under the next face where
    /// the glass ends there, and the bare skin showed in a sliver; under a mullion the lining left on the crease is out of sight. Points a
    /// few mm apart are merged first, so no edge is too short to have a direction.</summary>
    private static List<double[]> InsetRim(GlazePane pane, GlazeLay gl, double e, double crease)
    {
        var pp = new List<(double A, double B)>();
        var rim = new List<bool>();
        foreach (var v in pane.Poly)
        {
            var w = gl.World(v.P);
            double dx = w.Item1 - pane.O[0], dy = w.Item2 - pane.O[1], dz = w.Item3 - pane.O[2];
            (double A, double B) q = (dx * pane.X[0] + dy * pane.X[1] + dz * pane.X[2], dx * pane.Z[0] + dy * pane.Z[1] + dz * pane.Z[2]);
            var onRim = v.Tag >= GlazeRim && v.Tag < GlazeOuter;
            if (pp.Count > 0 && Math.Abs(q.A - pp[^1].A) + Math.Abs(q.B - pp[^1].B) < 0.006)
            {
                rim[^1] = onRim;
                continue;
            }
            pp.Add(q);
            rim.Add(onRim);
        }
        while (pp.Count > 3 && Math.Abs(pp[^1].A - pp[0].A) + Math.Abs(pp[^1].B - pp[0].B) < 0.006)
        {
            pp.RemoveAt(pp.Count - 1);
            rim.RemoveAt(rim.Count - 1);
        }
        if (pp.Count < 3)
            return [];
        var area = 0.0;
        for (var i = 0; i < pp.Count; i++)
            area += pp[i].A * pp[(i + 1) % pp.Count].B - pp[(i + 1) % pp.Count].A * pp[i].B;
        var sg = area >= 0 ? 1 : -1;
        (double A, double B) Nin(int i)
        {
            var (e0, e1) = (pp[i], pp[(i + 1) % pp.Count]);
            double da = e1.A - e0.A, db = e1.B - e0.B, dl = Math.Max(1e-9, Math.Sqrt(da * da + db * db));
            return (-sg * db / dl, sg * da / dl);
        }
        var o = new List<double[]>(pp.Count);
        for (var i = 0; i < pp.Count; i++)
        {
            var j = (i + pp.Count - 1) % pp.Count;
            var (n0, n1) = (Nin(j), Nin(i));
            double w0 = rim[j] ? e : crease, w1 = rim[i] ? e : crease;
            var det = n0.A * n1.B - n0.B * n1.A;
            (double A, double B) d = Math.Abs(det) < 1e-6 ? (n1.A * Math.Max(w0, w1), n1.B * Math.Max(w0, w1))
                : ((w0 * n1.B - w1 * n0.B) / det, (n0.A * w1 - n1.A * w0) / det);
            var dl = Math.Sqrt(d.A * d.A + d.B * d.B);
            if (dl > 3 * e)
                d = (d.A * 3 * e / dl, d.B * 3 * e / dl);
            double a = pp[i].A + d.A, b = pp[i].B + d.B;
            o.Add([pane.O[0] + pane.X[0] * a + pane.Z[0] * b, pane.O[1] + pane.X[1] * a + pane.Z[1] * b, pane.O[2] + pane.X[2] * a + pane.Z[2] * b]);
        }
        return o;
    }

    /// <summary>The cuts as a cache key's part: a room's shell and panels change with them (DesignScene's room meshes).</summary>
    internal static string CutsKey(List<LiningCut> cuts)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in cuts)
        {
            sb.Append('|').Append(Math.Round(c.O[0], 3)).Append(',').Append(Math.Round(c.O[1], 3)).Append(',').Append(Math.Round(c.O[2], 3)).Append(',').Append(Math.Round(c.Deep, 3));
            foreach (var (a, b) in c.Poly)
                sb.Append(';').Append(Math.Round(a, 3)).Append(',').Append(Math.Round(b, 3));
        }
        return sb.ToString();
    }

    private static LiningCut MakeCut(double[] o, double[] x, double[] z, double[] n, List<double[]> pts, double deep)
    {
        var poly = pts.Select(w => (A: (w[0] - o[0]) * x[0] + (w[1] - o[1]) * x[1] + (w[2] - o[2]) * x[2], B: (w[0] - o[0]) * z[0] + (w[1] - o[1]) * z[1] + (w[2] - o[2]) * z[2])).ToList();
        var area = 0.0;
        for (var i = 0; i < poly.Count; i++)
            area += poly[i].A * poly[(i + 1) % poly.Count].B - poly[(i + 1) % poly.Count].A * poly[i].B;
        var c = new LiningCut { O = o, X = x, Z = z, N = n, Poly = poly, Deep = deep, Sg = area >= 0 ? 1 : -1, Lo = [double.MaxValue, double.MaxValue, double.MaxValue], Hi = [double.MinValue, double.MinValue, double.MinValue] };
        foreach (var w in pts)
            foreach (var h in new[] { CutOut, -deep })
                for (var k = 0; k < 3; k++)
                {
                    c.Lo[k] = Math.Min(c.Lo[k], w[k] + n[k] * h - 0.01);
                    c.Hi[k] = Math.Max(c.Hi[k], w[k] + n[k] * h + 0.01);
                }
        return c;
    }

    /// <summary>How far out past its pane's plane a <see cref="LiningCut"/> reaches (m): the lining bent onto the skin just under it.</summary>
    private const double CutOut = 0.1;

    /// <summary>
    /// Takes out of triangles <paramref name="from"/> on of mesh m (world frame) what lies inside any of the cuts, keeping the rest of each
    /// triangle (its colour and winding), and moves the mesh's tagged runs to match.
    /// </summary>
    /// <summary>
    /// A room out to the hull's meshes (its shell, its interior's panels and strips), once clipped to the skin (<see cref="ClipToHulls"/>), cut to
    /// each glazed pane's own outline (<see cref="LiningCuts"/>). After the clip, not before: a box cell the clip bends onto the skin (a ceiling
    /// under a raked windscreen) lies in front of the glass only then (Sean's Grafter S, 2026-12-04: its windscreen was lined over from inside).
    /// </summary>
    public static void GlazeCut(ShipDesign d, Room r, params DesignMesh[] ms)
    {
        // (only as deep as its lining lies under the skin, shell and panels: deeper, a cut square to a pane on a sloping shoulder took the
        // flat ceiling under it, inside the room, 2026-12-04)
        if (!r.ToHull || LiningCuts(d, ShellInset + Math.Clamp(r.WallThick, 0, Room.WallThickMax) + LiningUnder) is not { Count: > 0 } cuts)
            return;
        foreach (var m in ms)
            CutGlazed(m, 0, cuts);
    }

    /// <summary>What a glazed window's embrasures read from the rooms (their panels on or off, and colour), for its mesh key: the rooms' plans
    /// leave those out.</summary>
    internal static string EmbrasureKey(ShipDesign d, Piece p) =>
        DesignWindowPieces.Is(p) && d.Hull(p.Hull) is { } h && Glazed(p, h) ? "/emb" + string.Join(',', d.Rooms.Where(r => r.ToHull).Select(r => r.Id + r.Interior + DesignRecess.RevealColour(r))) : "";

    internal static void CutGlazed(DesignMesh m, int from, List<LiningCut> cuts)
    {
        if (cuts.Count == 0 || m.Tris <= from)
            return;
        var end = m.Tris;
        var np = new List<double>();
        var nc = new List<byte>();
        var start = new int[end - from + 1];
        var touched = false;
        var segs = new List<CutSeg>();
        for (var t = from; t < end; t++)
        {
            start[t - from] = np.Count / 9;
            var tri = new List<double[]>(3);
            for (var v = 0; v < 3; v++)
                tri.Add([m.P[t * 9 + v * 3], m.P[t * 9 + v * 3 + 1], m.P[t * 9 + v * 3 + 2]]);
            var col = (m.C[t * 9], m.C[t * 9 + 1], m.C[t * 9 + 2]);
            var tn = Normal3(tri[0], tri[1], tri[2]);
            var pieces = new List<List<double[]>> { tri };
            foreach (var c in cuts)
            {
                if (pieces.Count == 0)
                    break;
                var next = new List<List<double[]>>();
                foreach (var pc in pieces)
                {
                    var hit = true;
                    for (var k = 0; k < 3 && hit; k++)
                        hit = pc.Any(v => v[k] >= c.Lo[k]) && pc.Any(v => v[k] <= c.Hi[k]);
                    if (!hit)
                    {
                        next.Add(pc);
                        continue;
                    }
                    // (the planes bounding the cut, each as f(v) >= 0 inside: the outline's edges, then its two caps)
                    var rest = pc;
                    var planes = c.Poly.Count + 2;
                    var outs = new List<List<double[]>>();
                    for (var i = 0; i < planes && rest.Count >= 3; i++)
                    {
                        var f = PlaneOf(c, i);
                        var outside = Clip3(rest, v => -f(v));
                        if (outside.Count >= 3 && Area3(outside) > 1e-10)
                            outs.Add(outside);
                        rest = Clip3(rest, f);
                    }
                    // (nothing inside the cut: kept whole, not split for nothing)
                    if (rest.Count >= 3 && Area3(rest) > 1e-8)
                    {
                        touched = true;
                        next.AddRange(outs);
                        CutEdges(c, rest, tn, col, segs);
                    }
                    else
                        next.Add(pc);
                }
                pieces = next;
            }
            foreach (var pc in pieces)
                for (var i = 1; i + 1 < pc.Count; i++)
                    foreach (var v in new[] { pc[0], pc[i], pc[i + 1] })
                    {
                        np.Add(v[0]); np.Add(v[1]); np.Add(v[2]);
                        nc.Add(col.Item1); nc.Add(col.Item2); nc.Add(col.Item3);
                    }
        }
        if (!touched)
            return;
        start[end - from] = np.Count / 9;
        // (the cut's own walls, after the region's last triangle so no tagged run takes them in)
        CapCuts(segs, np, nc);
        int Map(int t) => t < from ? t : t >= end ? t - end + from + start[end - from] : from + start[t - from];
        m.P.RemoveRange(from * 9, (end - from) * 9);
        m.C.RemoveRange(from * 9, (end - from) * 9);
        m.P.InsertRange(from * 9, np);
        m.C.InsertRange(from * 9, nc);
        if (m.Glows is { } gs)
            for (var i = 0; i < gs.Count; i++)
                gs[i] = (Map(gs[i].From), Map(gs[i].To));
        if (m.Panes is { } ps)
            for (var i = 0; i < ps.Count; i++)
                ps[i] = (Map(ps[i].From), Map(ps[i].To));
        if (m.Leaves is { } ls)
            for (var i = 0; i < ls.Count; i++)
                ls[i] = (Map(ls[i].From), Map(ls[i].To), ls[i].Leaf);
        if (m.Anims is { } an)
            for (var i = 0; i < an.Count; i++)
                an[i] = (Map(an[i].From), Map(an[i].To), an[i].Kind);
        if (m.Plates is { } pl)
            for (var i = 0; i < pl.Count; i++)
                pl[i] = Map(pl[i]);

        static Func<double[], double> PlaneOf(LiningCut c, int i)
        {
            if (i == c.Poly.Count)
                return v => CutOut - Dot(c, v, c.N);
            if (i == c.Poly.Count + 1)
                return v => Dot(c, v, c.N) + c.Deep;
            var (e0, e1) = (c.Poly[i], c.Poly[(i + 1) % c.Poly.Count]);
            return v =>
            {
                double a = Dot(c, v, c.X), b = Dot(c, v, c.Z);
                return c.Sg * ((e1.A - e0.A) * (b - e0.B) - (e1.B - e0.B) * (a - e0.A));
            };
        }
        static double Dot(LiningCut c, double[] v, double[] ax) => (v[0] - c.O[0]) * ax[0] + (v[1] - c.O[1]) * ax[1] + (v[2] - c.O[2]) * ax[2];
    }

    /// <summary>Where a cut took part of a face: the edge it left on one of the cut's sides (Plane: which), with the face's normal and colour.</summary>
    private readonly record struct CutSeg(LiningCut Cut, int Plane, double[] A, double[] B, double[] N, (byte, byte, byte) Col);

    /// <summary>How thick a slab a cut's wall closes, at most (m): a shell, a wall panel or a box wall standing off the skin.</summary>
    private const double CapThickMax = 0.3;

    /// <summary>A triangle's unit normal (its winding's), or zero.</summary>
    private static double[] Normal3(double[] a, double[] b, double[] c)
    {
        double ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2], vx = c[0] - a[0], vy = c[1] - a[1], vz = c[2] - a[2];
        double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
        var l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        return l < 1e-12 ? [0, 0, 0] : [nx / l, ny / l, nz / l];
    }

    /// <summary>The edges of the part a cut took from a face (<paramref name="inside"/>) that lie on one of the cut's sides, kept for
    /// <see cref="CapCuts"/>.</summary>
    private static void CutEdges(LiningCut c, List<double[]> inside, double[] n, (byte, byte, byte) col, List<CutSeg> segs)
    {
        if (n[0] == 0 && n[1] == 0 && n[2] == 0)
            return;
        for (var i = 0; i < c.Poly.Count; i++)
        {
            var (e0, e1) = (c.Poly[i], c.Poly[(i + 1) % c.Poly.Count]);
            var el = Math.Sqrt((e1.A - e0.A) * (e1.A - e0.A) + (e1.B - e0.B) * (e1.B - e0.B));
            if (el < 1e-9)
                continue;
            double F(double[] v)
            {
                double a = Dot3(c, v, c.X), b = Dot3(c, v, c.Z);
                return ((e1.A - e0.A) * (b - e0.B) - (e1.B - e0.B) * (a - e0.A)) / el;
            }
            for (var k = 0; k < inside.Count; k++)
            {
                var (a, b) = (inside[k], inside[(k + 1) % inside.Count]);
                if (Math.Abs(F(a)) < 1e-6 && Math.Abs(F(b)) < 1e-6 && Dist3(a, b) > 1e-4)
                    segs.Add(new(c, i, a, b, n, col));
            }
        }
    }

    /// <summary>
    /// Closes the cut edges of the slabs a pane's cut went through (Sean's Grafter S, 2026-12-05: a box wall standing off the skin under the
    /// windscreen, cut through, showed its open edge as a dark step; the side panes' tips as slits). On each of a cut's sides, an edge the cut
    /// left in one face of a slab is joined to the edge it left in the face opposite it (facing away, behind it, within
    /// <see cref="CapThickMax"/>) by a wall in that face's colour, a shade darker, facing into the opening.
    /// </summary>
    private static void CapCuts(List<CutSeg> segs, List<double> np, List<byte> nc)
    {
        for (var i = 0; i < segs.Count; i++)
        {
            var sa = segs[i];
            var da = Sub3(sa.B, sa.A);
            var la = Math.Sqrt(Dot3v(da, da));
            for (var k = 0; k < 3; k++)
                da[k] /= la;
            var best = -1;
            var bestD = CapThickMax;
            double t0 = 0, t1 = 0;
            for (var j = 0; j < segs.Count; j++)
            {
                var sb = segs[j];
                if (j == i || !ReferenceEquals(sb.Cut, sa.Cut) || sb.Plane != sa.Plane || Dot3v(sa.N, sb.N) > -0.3)
                    continue;
                // (behind this face, and this face behind that one: the slab's two sides; not a gap between two slabs facing each other)
                var mid = Mid3(sb.A, sb.B);
                var off = Dot3v(Sub3(mid, Mid3(sa.A, sa.B)), sa.N);
                if (off >= -1e-4 || Dot3v(Sub3(Mid3(sa.A, sa.B), mid), sb.N) >= -1e-4)
                    continue;
                double ua = Dot3v(Sub3(sb.A, sa.A), da), ub = Dot3v(Sub3(sb.B, sa.A), da);
                double lo = Math.Max(0, Math.Min(ua, ub)), hi = Math.Min(la, Math.Max(ua, ub));
                if (hi - lo < 1e-3 || -off >= bestD)
                    continue;
                (best, bestD, t0, t1) = (j, -off, lo, hi);
            }
            if (best < 0)
                continue;
            var b = segs[best];
            // (each pair once: from the face that found the other first, or alone)
            if (best < i && Partner(segs, best) == i)
                continue;
            var db = Sub3(b.B, b.A);
            var lb2 = Dot3v(db, db);
            double[] OnB(double t)
            {
                var p = new[] { sa.A[0] + da[0] * t, sa.A[1] + da[1] * t, sa.A[2] + da[2] * t };
                var u = lb2 < 1e-12 ? 0 : Math.Clamp(Dot3v(Sub3(p, b.A), db) / lb2, 0, 1);
                return [b.A[0] + db[0] * u, b.A[1] + db[1] * u, b.A[2] + db[2] * u];
            }
            double[] A0 = [sa.A[0] + da[0] * t0, sa.A[1] + da[1] * t0, sa.A[2] + da[2] * t0];
            double[] A1 = [sa.A[0] + da[0] * t1, sa.A[1] + da[1] * t1, sa.A[2] + da[2] * t1];
            double[] B0 = OnB(t0), B1 = OnB(t1);
            // (facing into the opening: the cut's side function rises inward)
            var n = Normal3(A0, A1, B1);
            var c = sa.Cut;
            var (e0, e1) = (c.Poly[sa.Plane], c.Poly[(sa.Plane + 1) % c.Poly.Count]);
            double In(double[] v) => c.Sg * ((e1.A - e0.A) * (Dot3(c, v, c.Z) - e0.B) - (e1.B - e0.B) * (Dot3(c, v, c.X) - e0.A));
            var ctr = Mid3(Mid3(A0, A1), Mid3(B0, B1));
            var flip = In([ctr[0] + n[0] * 0.01, ctr[1] + n[1] * 0.01, ctr[2] + n[2] * 0.01]) < In(ctr);
            var col = DesignMesh.Tone(sa.Col, 0.85);
            void V(double[] v)
            {
                np.Add(v[0]); np.Add(v[1]); np.Add(v[2]);
                nc.Add(col.Item1); nc.Add(col.Item2); nc.Add(col.Item3);
            }
            foreach (var tri in flip ? new[] { (A0, B1, A1), (A0, B0, B1) } : new[] { (A0, A1, B1), (A0, B1, B0) })
            {
                V(tri.Item1); V(tri.Item2); V(tri.Item3);
            }
        }

        static int Partner(List<CutSeg> segs, int i)
        {
            var sa = segs[i];
            var best = -1;
            var bestD = CapThickMax;
            var ma = Mid3(sa.A, sa.B);
            var da = Sub3(sa.B, sa.A);
            var la = Math.Sqrt(Dot3v(da, da));
            for (var j = 0; j < segs.Count; j++)
            {
                var sb = segs[j];
                if (j == i || !ReferenceEquals(sb.Cut, sa.Cut) || sb.Plane != sa.Plane || Dot3v(sa.N, sb.N) > -0.3)
                    continue;
                var mb = Mid3(sb.A, sb.B);
                var off = Dot3v(Sub3(mb, ma), sa.N);
                if (off >= -1e-4 || Dot3v(Sub3(ma, mb), sb.N) >= -1e-4)
                    continue;
                double ua = Dot3v(Sub3(sb.A, sa.A), da) / la, ub = Dot3v(Sub3(sb.B, sa.A), da) / la;
                if (Math.Min(la, Math.Max(ua, ub)) - Math.Max(0, Math.Min(ua, ub)) < 1e-3 || -off >= bestD)
                    continue;
                (best, bestD) = (j, -off);
            }
            return best;
        }
    }

    private static double Dot3(LiningCut c, double[] v, double[] ax) => (v[0] - c.O[0]) * ax[0] + (v[1] - c.O[1]) * ax[1] + (v[2] - c.O[2]) * ax[2];
    private static double Dot3v(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
    private static double[] Sub3(double[] a, double[] b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
    private static double[] Mid3(double[] a, double[] b) => [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2, (a[2] + b[2]) / 2];

    private static List<double[]> Clip3(List<double[]> p, Func<double[], double> f)
    {
        var r = new List<double[]>(p.Count + 2);
        for (var i = 0; i < p.Count; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Count]);
            double fa = f(a), fb = f(b);
            if (fa >= 0)
                r.Add(a);
            if (fa >= 0 != fb >= 0)
            {
                var t = fa / (fa - fb);
                r.Add([a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t]);
            }
        }
        return r;
    }

    private static double Area3(List<double[]> p)
    {
        double x = 0, y = 0, z = 0;
        for (var i = 1; i + 1 < p.Count; i++)
        {
            double ux = p[i][0] - p[0][0], uy = p[i][1] - p[0][1], uz = p[i][2] - p[0][2];
            double vx = p[i + 1][0] - p[0][0], vy = p[i + 1][1] - p[0][1], vz = p[i + 1][2] - p[0][2];
            x += uy * vz - uz * vy; y += uz * vx - ux * vz; z += ux * vy - uy * vx;
        }
        return Math.Sqrt(x * x + y * y + z * z) / 2;
    }

    private static double Area2(List<(double U, double V)> p)
    {
        var a = 0.0;
        for (var i = 0; i < p.Count; i++)
            a += p[i].U * p[(i + 1) % p.Count].V - p[(i + 1) % p.Count].U * p[i].V;
        return Math.Abs(a) / 2;
    }

    /// <summary>
    /// The Checks' warning for a flat hull window inside a glazed one where the glazed one can't give way to it (it lies across a crease
    /// of the skin): both are drawn, their frames tangled (window wrap step 3).
    /// </summary>
    internal static void GlazeChecks(ShipDesign d, Check c)
    {
        foreach (var p in d.Pieces)
        {
            if (d.Hull(p.Hull) is not { } h || !Glazed(p, h))
                continue;
            var ch = GlazeChart(h, p);
            var across = PieceKinds.Find(p.Kind)?.Footprint is not null ? p.Hole : 1;
            var S = p.Size * across;
            var outer = DesignWindowPieces.Outline(p, p.FrameW / p.Size).Select(q => (q.U * S, q.V * S)).ToList();
            var bent = new List<Piece>();
            GlazeKeeps(d, h, p, ch, h.CopyX(Math.Min(p.Copy, h.Copies - 1)), outer, 0.5, 0, bent);
            foreach (var q in bent.Distinct())
                c.Issues.Add(new("warn", $"A hull window lies inside a wrapped window across a bend of the skin: both are drawn over each other. Move it out, or untick its wrap", $"piece:{q.Id}"));
        }
    }

    /// <summary>The most the skin may fall away from a flat hull window's plane under its outline (m) before the Checks ask for it to be
    /// wrapped.</summary>
    private const double FlatBendGap = 0.08;

    /// <summary>
    /// Does flat window p lie across a bend of its skin (Sean's Grafter S, 2026-12-04: a side window over the 18 deg step between two faces
    /// drew as grey slabs inside and out)? How far the skin under its outline lies off the plane of the skin under its middle.
    /// </summary>
    private static bool FlatAcrossBend(HullBody h, Piece p)
    {
        var ch = GlazeChart(h, p);
        var across = PieceKinds.Find(p.Kind)?.Footprint is not null ? p.Hole : 1;
        var S = p.Size * across;
        if (ch.Skin(0, 0) is not { } mid)
            return false;
        foreach (var (u, v) in DesignWindowPieces.Outline(p).Select(q => (q.U * S, q.V * S)))
            if (ch.Skin(u, v) is { } sk && Math.Abs((sk.P[0] - mid.P[0]) * mid.N[0] + (sk.P[1] - mid.P[1]) * mid.N[1] + (sk.P[2] - mid.P[2]) * mid.N[2]) > FlatBendGap)
                return true;
        return false;
    }

    /// <summary>Does hull-local point q lie on the segment a to b (within a millimetre)?</summary>
    private static bool OnSegment((double X, double Y, double Z) q, GlazePt a, GlazePt b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z, l2 = dx * dx + dy * dy + dz * dz;
        if (l2 < 1e-12)
            return false;
        var t = Math.Clamp(((q.X - a.X) * dx + (q.Y - a.Y) * dy + (q.Z - a.Z) * dz) / l2, 0, 1);
        double ex = q.X - a.X - dx * t, ey = q.Y - a.Y - dy * t, ez = q.Z - a.Z - dz * t;
        return ex * ex + ey * ey + ez * ez < 1e-6;
    }

    /// <summary>The part of a 2D polygon where f is at least 0.</summary>
    private static List<(double A, double B)> Clip2(List<(double A, double B)> p, Func<(double A, double B), double> f)
    {
        var r = new List<(double A, double B)>(p.Count + 2);
        for (var i = 0; i < p.Count; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Count]);
            double fa = f(a), fb = f(b);
            if (fa >= 0)
                r.Add(a);
            if (fa >= 0 != fb >= 0)
            {
                var t = fa / (fa - fb);
                r.Add((a.A + (b.A - a.A) * t, a.B + (b.B - a.B) * t));
            }
        }
        return r;
    }

    private static string R(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
}
