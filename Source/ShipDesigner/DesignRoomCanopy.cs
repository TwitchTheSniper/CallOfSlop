namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A room's canopy (Karl, 2026-11-30, a fighter's bubble canopy "for even smaller ships"): a glass dome over the room's roof, standing
/// <see cref="RoomGlass.CanopyH"/> proud of the skin at its crown, its footprint the room's plan pinched in towards the fore end
/// (<see cref="RoomGlass.CanopyPoint"/>), its foot on the skin all round. Hoops of frame cross it (<see cref="RoomGlass.Ribs"/>) and a frame
/// runs round its foot and along its spine. The skin under it is cut, the room's ceiling opens under it and a short well lines the
/// way up from the ceiling to the skin, so a seated pilot's head is in the glass.
/// </summary>
public static partial class DesignScene
{
    /// <summary>A canopy laid: a grid of points over the dome (<see cref="CanopyLay.Nu"/> across from port to starboard, <see cref="CanopyLay.Nv"/>
    /// along from fore to aft), its foot ring on the skin and on the room's ceiling, the body it stands on.</summary>
    public sealed class CanopyLay
    {
        public bool Ok = true;
        public string Why = "";
        public int Nu, Nv, Hull;
        public double[][][] Dome = [];       // the dome's points [i across][j along]
        public double[][] FootSkin = [], FootCeil = []; // the rim round the footprint (port side fore to aft, then starboard aft to fore)
        public List<double[]> Holes = [];    // its ceiling's holes (DesignClad.DoorAt with hole)
        public double[] Up = new double[3];
        public int UpAxis = 1;               // the ship's up axis (2 on a tower) and which way is up along it
        public double Dir = 1;
    }

    /// <summary><see cref="LayCanopy"/>, kept under the room's glass key.</summary>
    public static CanopyLay CanopyOnce(ShipDesign d, Room r)
    {
        if (!r.Glass.Canopy)
            return new CanopyLay();
        var key = "c" + GlassKey(d, r);
        var laid = Ctx.CanopyLaid;
        if (laid.TryGetValue(r.Id, out var hit) && hit.Key == key)
            return hit.L;
        if (laid.Count > 256)
            laid.Clear();
        var l = LayCanopy(d, r);
        laid[r.Id] = (key, l);
        return l;
    }

    /// <summary>
    /// Lays a canopy: the footprint is the room's plan less 5% each side, its half width pinched in towards the fore end; at each point of it
    /// the skin's height is found by casting up from just under the room's ceiling, and the dome stands over that by the crown height times
    /// a profile that is nought at the footprint's edge (an ellipse across, rising from the fore point and falling at the aft end).
    /// </summary>
    public static CanopyLay LayCanopy(ShipDesign d, Room r)
    {
        var l = new CanopyLay();
        var g = r.Glass;
        var b = d.Box(r);
        int ax = 0, al = d.Stacked ? 1 : 2, up = d.Stacked ? 2 : 1;
        double fl = d.Stacked ? b[5] : b[2], ce = d.Stacked ? b[4] : b[3], dir = d.Stacked ? -1 : 1;
        double x0 = b[0], x1 = b[1], l0 = d.Stacked ? b[2] : b[4], l1 = d.Stacked ? b[3] : b[5];
        l.Up[up] = dir;
        (l.UpAxis, l.Dir) = (up, dir);
        double xc = (x0 + x1) / 2, hw = (x1 - x0) / 2 * 0.95, len = l1 - l0;
        const int nu = 13, nv = 17;
        (l.Nu, l.Nv) = (nu, nv);
        double W(double t) => hw * ((1 - g.CanopyPoint) + g.CanopyPoint * Math.Sqrt(Math.Min(1, t / 0.45)));
        double Rise(double t) => t < 0.35 ? Math.Sin(t / 0.35 * Math.PI / 2) : t > 0.85 ? Math.Cos((t - 0.85) / 0.15 * Math.PI / 2) : 1;
        double[] At(double x, double a, double u) { var p = new double[3]; p[ax] = x; p[al] = a; p[up] = u; return p; }
        // The skin's height over a plan point: cast up from just under the ceiling to where it leaves every body.
        double? Skin(double x, double a)
        {
            var start = ce - dir * 0.1;
            if (!InAnyHull(d, At(x, a, start), out var hl))
            {
                // (the skin is lower than the ceiling here, in a room out to the hull whose ceiling bends down onto it: down to the skin)
                var room = Math.Abs(ce - fl) - 0.6;
                for (var t = 0.02; t < room; t += 0.02)
                {
                    if (!InAnyHull(d, At(x, a, start - dir * t), out var h3))
                        continue;
                    double lo = t - 0.02, hi = t;
                    for (var it = 0; it < 12; it++)
                    {
                        var m = (lo + hi) / 2;
                        if (InAnyHull(d, At(x, a, start - dir * m), out _)) hi = m; else lo = m;
                    }
                    l.Hull = h3;
                    return start - dir * lo;
                }
                return null;
            }
            const double step = 0.02;
            for (var t = step; t < 6; t += step)
            {
                if (InAnyHull(d, At(x, a, start + dir * t), out var h2))
                {
                    hl = h2;
                    continue;
                }
                double lo = t - step, hi = t;
                for (var it = 0; it < 12; it++)
                {
                    var m = (lo + hi) / 2;
                    if (InAnyHull(d, At(x, a, start + dir * m), out _)) lo = m; else hi = m;
                }
                l.Hull = hl;
                return start + dir * hi;
            }
            return null;
        }
        var dome = new double[nu][][];
        for (var i = 0; i < nu; i++)
            dome[i] = new double[nv][];
        for (var j = 0; j < nv; j++)
        {
            var t = (double)j / (nv - 1);
            var a = l0 + len * (0.02 + 0.96 * t);
            for (var i = 0; i < nu; i++)
            {
                var s = -1 + 2.0 * i / (nu - 1);
                var x = xc + s * W(t);
                if (Skin(x, a) is not { } sk)
                {
                    l.Ok = false;
                    l.Why = "its roof is not under the skin everywhere: move the room up under the hull, or make it smaller";
                    return l;
                }
                var h = g.CanopyH * Rise(t) * Math.Sqrt(Math.Max(0, 1 - s * s));
                dome[i][j] = At(x, a, sk + dir * h);
            }
        }
        l.Dome = dome;
        // The rim: the dome's edge (its h is nought there), and the same points on the ceiling.
        var rim = new List<double[]>();
        for (var j = 0; j < nv; j++) rim.Add(dome[0][j]);
        for (var j = nv - 1; j >= 0; j--) rim.Add(dome[nu - 1][j]);
        l.FootSkin = [.. rim];
        l.FootCeil = [.. rim.Select(p => { var q = (double[])p.Clone(); q[up] = ce; return q; })];
        // The ceiling's holes: 0.5 m squares over the footprint's plan (a hole cuts a square: DesignClad.Keep).
        const double cell = 0.5;
        for (var a = l0 + cell / 2; a < l1; a += cell)
        {
            var t = (a - l0) / len;
            var w = W(t);
            for (var x = xc - w + cell / 2; x < xc + w + cell / 4; x += cell)
                l.Holes.Add(DoorAt(At(Math.Min(x, xc + w - cell / 2), a, ce), cell / 2, 0.3, true));
        }
        return l;
    }

    /// <summary>Draws a room's canopy into <paramref name="m"/>: the dome's glass, the frame round its foot, along its spine and in hoops across it,
    /// and the well from the room's ceiling up to the skin.</summary>
    private static void CanopyDraw(ShipDesign d, Room r, DesignMesh m)
    {
        var l = CanopyOnce(d, r);
        if (!l.Ok || l.Dome.Length == 0)
            return;
        var g = r.Glass;
        var dome = l.Dome;
        int nu = l.Nu, nv = l.Nv;
        var glass = DesignMesh.Hex(PieceKinds.Glow);
        var frame = DesignMesh.Hex(PieceKinds.Armour);
        var well = DesignMesh.Hex(DesignRecess.RevealColour(r) is var rc && rc.Length == 7 ? rc : PieceKinds.Gun);
        m.Pane(() =>
        {
            for (var j = 0; j < nv - 1; j++)
                for (var i = 0; i < nu - 1; i++)
                    m.Quad(WrTp(dome[i][j]), WrTp(dome[i + 1][j]), WrTp(dome[i + 1][j + 1]), WrTp(dome[i][j + 1]), glass, false);
        });
        // The dome's outward normal at a grid point (from its neighbours).
        double[] Nm(int i, int j)
        {
            var du = WrAdd(dome[Math.Min(nu - 1, i + 1)][j], dome[Math.Max(0, i - 1)][j], -1);
            var dv = WrAdd(dome[i][Math.Min(nv - 1, j + 1)], dome[i][Math.Max(0, j - 1)], -1);
            var n = Unit(WrCross3(du, dv));
            return WrDot3(n, l.Up) < 0 ? [-n[0], -n[1], -n[2]] : n;
        }
        var fw = g.CanopyFrame;
        // A strip of frame along a run of grid points, fw wide (across the run, in the dome), standing 3 cm proud.
        void Run(IList<(int I, int J)> pts)
        {
            for (var k = 0; k < pts.Count - 1; k++)
            {
                var (a, b) = (pts[k], pts[k + 1]);
                var (pa, pb) = (dome[a.I][a.J], dome[b.I][b.J]);
                var (na, nb) = (Nm(a.I, a.J), Nm(b.I, b.J));
                var along = Unit(WrAdd(pb, pa, -1));
                var sa = Unit(WrCross3(na, along));
                var sb = Unit(WrCross3(nb, along));
                double[] A0 = WrAdd(pa, sa, -fw / 2), A1 = WrAdd(pa, sa, fw / 2), B0 = WrAdd(pb, sb, -fw / 2), B1 = WrAdd(pb, sb, fw / 2);
                const double rise = 0.03;
                double[] A0u = WrAdd(A0, na, rise), A1u = WrAdd(A1, na, rise), B0u = WrAdd(B0, nb, rise), B1u = WrAdd(B1, nb, rise);
                m.Quad(WrTp(A0u), WrTp(A1u), WrTp(B1u), WrTp(B0u), frame, false);
                m.Quad(WrTp(A0), WrTp(A0u), WrTp(B0u), WrTp(B0), frame, false);
                m.Quad(WrTp(A1u), WrTp(A1), WrTp(B1), WrTp(B1u), frame, false);
            }
        }
        // Round its foot, along its spine, and its hoops.
        Run([.. Enumerable.Range(0, nv).Select(j => (0, j))]);
        Run([.. Enumerable.Range(0, nv).Select(j => (nu - 1, j))]);
        Run([.. Enumerable.Range(0, nu).Select(i => (i, nv - 1))]);
        Run([.. Enumerable.Range(0, nu).Select(i => (i, 0))]);
        Run([.. Enumerable.Range(0, nv).Select(j => (nu / 2, j))]);
        for (var k = 1; k <= g.Ribs; k++)
        {
            var j = (int)Math.Round((nv - 1) * (0.2 + 0.7 * k / (g.Ribs + 1.0)));
            Run([.. Enumerable.Range(0, nu).Select(i => (i, j))]);
        }
        // The well: from the ceiling's rim up to the skin's, facing in.
        var fs = l.FootSkin;
        var fc = l.FootCeil;
        for (var k = 0; k < fs.Length; k++)
        {
            var k1 = (k + 1) % fs.Length;
            if (WrDot3(WrAdd(fs[k], fc[k], -1), WrAdd(fs[k], fc[k], -1)) < 1e-4 && WrDot3(WrAdd(fs[k1], fc[k1], -1), WrAdd(fs[k1], fc[k1], -1)) < 1e-4)
                continue;
            // (a little past both ends, so it meets the ceiling's edge and the skin's cut edge with no slit between; where the skin is lower
            // than the ceiling, a room out to the hull's ceiling bent down onto it, the well starts at the skin)
            double[] Lift(double[] p, double by) { var q = (double[])p.Clone(); q[l.UpAxis] += by; return q; }
            double[] Low(double[] c, double[] sk) => l.Dir * (sk[l.UpAxis] - c[l.UpAxis]) < 0 ? sk : c;
            m.Quad(WrTp(Lift(Low(fc[k], fs[k]), -l.Dir * 0.02)), WrTp(Lift(Low(fc[k1], fs[k1]), -l.Dir * 0.02)), WrTp(Lift(fs[k1], l.Dir * 0.03)), WrTp(Lift(fs[k], l.Dir * 0.03)), well, false);
        }
    }

    /// <summary>A canopy's cuts in the skin of body h: the footprint in slices along it, each cut straight up (convex quads in plan).</summary>
    private static IEnumerable<Cutout> CanopyCuts(ShipDesign d, HullBody h)
    {
        int ax = 0, al = d.Stacked ? 1 : 2, up = d.Stacked ? 2 : 1;
        foreach (var r in d.Rooms)
        {
            if (!r.Glass.Canopy)
                continue;
            var l = CanopyOnce(d, r);
            if (!l.Ok || l.Hull != h.Id)
                continue;
            var dome = l.Dome;
            int nu = l.Nu, nv = l.Nv;
            var nrm = l.Up;
            var u = new double[3];
            u[ax] = 1;
            var v = WrCross3(nrm, u);
            for (var j = 0; j < nv - 1; j += 2)
            {
                var j1 = Math.Min(nv - 1, j + 2);
                double[][] pts = [dome[0][j], dome[0][j1], dome[nu - 1][j1], dome[nu - 1][j]];
                var o = new double[3];
                foreach (var c in pts)
                    (o[0], o[1], o[2]) = (o[0] + c[0] / 4, o[1] + c[1] / 4, o[2] + c[2] / 4);
                var poly = new List<(double U, double V)>();
                double lo = double.MaxValue, hi = double.MinValue;
                // (the skin across the footprint rises over its edge: the band reaches up to the dome's crown there)
                for (var i = 0; i < nu; i++)
                    foreach (var jj in new[] { j, j1 })
                    {
                        var q = WrAdd(dome[i][jj], o, -1);
                        (lo, hi) = (Math.Min(lo, WrDot3(q, nrm)), Math.Max(hi, WrDot3(q, nrm)));
                    }
                foreach (var c in pts)
                {
                    var q = WrAdd(c, o, -1);
                    poly.Add((WrDot3(q, u), WrDot3(q, v)));
                }
                yield return new Cutout(o, u, nrm, v, Ccw(poly), 0, (lo - 0.3, hi + 0.05)) { GapSet = 0.04 };
            }
            _ = al; _ = up;
        }
    }
}
