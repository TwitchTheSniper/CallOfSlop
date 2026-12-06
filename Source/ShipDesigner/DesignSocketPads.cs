namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Tilted socket plates (Sean, 2026-12-04: "tilt socket plates to follow the skin, for every ship ... the general system should work
/// flawlessly on any ship"; he chose truly tilted plates over flat pads). A socketed engine's plate and a module socket's plate are game
/// parts, which turn only in square steps (Rot24) on a body's grid, so on a sloped or curved skin one side of the flat plate sank under the
/// skin and the other stood off it with the sky between (New Horizon's belly engines and Module sockets). Now each such plate, and all that
/// stands on it (an engine's plug, bell and train), is laid out square as before about the piece's foot and then turned as one by
/// <see cref="Tilt.R"/> onto the skin's own slope (across the ring and along the ship): in the game it rides a freeform weld (a segment at
/// any angle, ConstructFreeform.cs) on its band, with every part on that segment's own grid, so its socket still takes modules. A flat
/// plate on a curved skin still stands off it towards its rim, so it is lifted clear where the skin rises (<see cref="Pad.Lift"/>) and a
/// skirt in the skin's colour closes the gap from its rim down into the skin all round. The skin is never cut (a cut under a plate showed
/// the ground through it, PR 1163). The designer draws the turn, the lift and the skirt in the piece's mesh (DesignScene.PieceMesh); the
/// game builds the same turn and lift (DesignParts.Pieces.cs). A recessed piece keeps its well, square.
/// </summary>
public static class DesignSocketPads
{
    /// <summary>A lift under this (m) is none: a plate on a flat or barely curved skin stays where it was.</summary>
    public const double MinLift = 0.004;

    /// <summary>How far a turned or lifted plate stands over the skin's highest point under it (m).</summary>
    public const double Clear = 0.02;

    /// <summary>A turn under this (radians, about 0.1 deg) is none: a plate square to the ship stays on the body's own grid.</summary>
    public const double MinTurn = 0.002;

    /// <summary>How far past the plate's outline the skirt stands (m): clear of its rim's side, so no two faces share a plane.</summary>
    public const double Out = 0.005;

    /// <summary>
    /// A module socket's skirt and lid (m): its side controls stand 2-5 cm out of its side (the lock's track and knob, the eject button) and
    /// showed through a skirt 5 mm out (PC, 2026-12-05). Such a plate's skirt stands <see cref="LidOut"/> out, and a lid closes the band from
    /// <see cref="LidIn"/> inside the outline, <see cref="LidDrop"/> under the face (no plane shared with it: a lid 2 mm under an engine
    /// ring's face flickered), out to the skirt's top. An engine's ring has no side controls: its skirt stands <see cref="Out"/> out, no lid.
    /// </summary>
    public const double LidOut = 0.06, LidIn = 0.04, LidDrop = 0.02;

    /// <summary>How far an engine's skirt stands out past its ring (m): at <see cref="Out"/> (5 mm) it showed a flickering line along the ring's edge seen edge-on from metres off (PC, 2026-12-05).</summary>
    public const double EngineOut = 0.012;

    /// <summary>How far under the plate's face the skirt's top edge stands (m): at 2 mm its edge flickered along an engine ring's (PC, 2026-12-05).</summary>
    public const double SkirtUnder = 0.008;

    /// <summary>How far the skirt's foot runs on into the skin (m), so no crack shows where it meets a curve between its samples.</summary>
    public const double Sink = 0.03;

    /// <summary>How far along the normal the skin is looked for from a rim point (m).</summary>
    private const double Reach = 2.0;

    /// <summary>A plate's pad: its frame (its game part's axes as turned onto the skin, Y out of it), the point its module face is on (the
    /// piece's foot), how far the plate is lifted along Y, and its outline in its own X and Z about the foot.</summary>
    public readonly record struct Pad(double[] Foot, double[] X, double[] Y, double[] Z, double Lift, double U0, double U1, double V0, double V1, bool Round);

    /// <summary>
    /// A socket plate's turn onto the skin: a point v of its square layout (laid out about <see cref="Foot"/> on the square frame, as the
    /// game lays its parts) stands at O + R (v - Foot). R is row-major. <see cref="Moves"/>: it is turned or lifted at all.
    /// </summary>
    public readonly record struct Tilt(double[] Foot, double[] O, double[] R, Pad Pad, bool Moves);

    /// <summary>Whether a piece kind's plate turns onto the skin: a socketed engine's (not a pod's) and a module socket's.</summary>
    public static bool Tilts(string kind) =>
        DesignEngines.Socketed(kind) && !DesignEngines.IsPod(kind) || PieceWeapons.MountOf(kind) is { Module: > 0 };

    /// <summary>The turn and pad of a piece's plate at a place of it (its own or a mirror's); null when it has none (not a socket plate,
    /// recessed, on an end cap, or its part unknown).</summary>
    public static Tilt? Of(HullBody h, Piece p, DesignScene.Place w)
    {
        if (p.Recess > 0 || p.Surface != "skin" || !Tilts(p.Kind))
            return null;
        // The square frame the layout stands on, and the skin's own (both right-handed: a mirror's place is reflected).
        var (sx, sy, sz) = MountFrame(w);
        var (tx, ty, tz) = TrueFrame(w);
        DesignEngines.Part part;
        Func<double[], double[], double[], (double[], double[], double[])> axes;
        if (DesignEngines.Socketed(p.Kind) && DesignEngines.PartOf(DesignEngines.MountOf(p.Kind)) is { Known: true } mp)
        {
            // (the engine socket: its own x the engine's, y out of the skin, z the engine's -y: DesignEngines.PlateFrame, PartAxes)
            part = mp;
            axes = (fx, fy, fz) => (Neg(fx), fy, Neg(fz));
        }
        else if (PieceWeapons.MountOf(p.Kind) is { Module: > 0 } k && PieceWeapons.GamePartOf(k) is { } sp)
        {
            var (px, py, pz) = PieceWeapons.PartAxes(k);
            part = sp;
            axes = (fx, fy, fz) => (In(px, fx, fy, fz), In(py, fx, fy, fz), In(pz, fx, fy, fz));
        }
        else
            return null;
        var f = part.Sockets.TryGetValue("module", out var m) ? m : [0, 0, 0];
        double[] foot = [w.O[0], w.O[1], w.O[2]];
        // An engine's socket face stands its layout's first step out along the engine's axis (DesignEngines.Draw, DesignParts.Engines.cs):
        // the pad is measured and its skirt drawn from that face, not from the foot, or the ring hangs off the skirt's edge (PC, 2026-12-05).
        var faceOut = DesignEngines.Socketed(p.Kind) && DesignEngines.Layout(p) is { Count: > 0 } lay ? Math.Max(0, lay[0].At) : 0;
        var round = part.Name.StartsWith("Round ", StringComparison.Ordinal);
        var (u0, u1, v0, v1) = (part.Min[0] - f[0], part.Max[0] - f[0], part.Min[2] - f[2], part.Max[2] - f[2]);
        var spots = new List<(double U, double V)>(49);
        spots.AddRange(Outline(u0, u1, v0, v1, round, 32, 1));
        spots.AddRange(Outline(u0, u1, v0, v1, round, 16, 0.5));
        spots.Add(((u0 + u1) / 2, (v0 + v1) / 2));
        double[] x, y, z, face = foot;
        var lift = 0.0;
        // The plate's plane: the skin's normal at the foot first, then for a module socket the plane fitted through the skin under the plate
        // (least squares), so a plate over a crease or a strong curve leans with the skin it covers, not with one facet at its middle (PC,
        // 2026-12-05: a 0.8 m skirt along one edge of a socket on New Horizon's shoulder).
        for (var pass = 0; ; pass++)
        {
            (x, y, z) = axes(tx, ty, tz);
            face = [foot[0] + ty[0] * faceOut, foot[1] + ty[1] * faceOut, foot[2] + ty[2] * faceOut];
            double n = 0, su = 0, sv = 0, ss = 0, suu = 0, svv = 0, suv = 0, sus = 0, svs = 0;
            lift = 0.0;
            foreach (var (u, v) in spots)
            {
                if (Skin(h, At(face, x, z, u, v), y) is not { } sk)
                    continue;
                lift = Math.Max(lift, sk);
                (n, su, sv, ss) = (n + 1, su + u, sv + v, ss + sk);
                (suu, svv, suv, sus, svs) = (suu + u * u, svv + v * v, suv + u * v, sus + u * sk, svs + v * sk);
            }
            if (pass == 1 || n < 6 || faceOut > 0 || DesignEngines.Socketed(p.Kind))
                break; // (an engine keeps the skin's normal at its foot: its thrust's line is the piece's own, and a long train swung by a fit meets what is behind it)
            // (heights centred: s - mean = a (u - mean) + b (v - mean))
            double cuu = suu - su * su / n, cvv = svv - sv * sv / n, cuv = suv - su * sv / n, cus = sus - su * ss / n, cvs = svs - sv * ss / n;
            var det = cuu * cvv - cuv * cuv;
            if (Math.Abs(det) < 1e-9)
                break;
            double a = (cus * cvv - cvs * cuv) / det, b = (cvs * cuu - cus * cuv) / det;
            if (Math.Abs(a) < 1e-4 && Math.Abs(b) < 1e-4)
                break;
            double[] ny = [y[0] - a * x[0] - b * z[0], y[1] - a * x[1] - b * z[1], y[2] - a * x[2] - b * z[2]];
            ty = Unit(ny);
            var d = Dot(tz, ty);
            tz = Unit([tz[0] - ty[0] * d, tz[1] - ty[1] * d, tz[2] - ty[2] * d]);
            tx = Cross(ty, tz);
        }
        // R: the square frame onto the skin's (columns t, rows s): R = T S^T.
        var r = new double[9];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                r[i * 3 + j] = tx[i] * sx[j] + ty[i] * sy[j] + tz[i] * sz[j];
        var turn = Math.Acos(Math.Clamp((r[0] + r[4] + r[8] - 1) / 2, -1, 1));
        // (a turned or lifted plate stands Clear over the skin's model too: the drawn skin is facets between its stations, up to a centimetre
        // or so off the smooth body the lift is measured on, and hid most of a plate's face where it stood a few millimetres high, New Horizon)
        lift = turn > MinTurn || lift >= MinLift ? lift + Clear : 0;
        double[] o = [foot[0] + ty[0] * lift, foot[1] + ty[1] * lift, foot[2] + ty[2] * lift];
        return new Tilt(foot, o, r, new Pad(face, x, y, z, lift, u0, u1, v0, v1, round), turn > MinTurn || lift > 0);
    }

    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    private static double[] Unit(double[] v)
    {
        var l = Math.Sqrt(Dot(v, v));
        return l < 1e-12 ? v : [v[0] / l, v[1] / l, v[2] / l];
    }

    /// <summary>A point of the square layout where the tilt puts it.</summary>
    public static double[] Apply(Tilt t, double[] v)
    {
        double dx = v[0] - t.Foot[0], dy = v[1] - t.Foot[1], dz = v[2] - t.Foot[2];
        return [t.O[0] + t.R[0] * dx + t.R[1] * dy + t.R[2] * dz, t.O[1] + t.R[3] * dx + t.R[4] * dy + t.R[5] * dz, t.O[2] + t.R[6] * dx + t.R[7] * dy + t.R[8] * dz];
    }

    /// <summary>Turns the vertices of <paramref name="m"/> from vertex <paramref name="from"/> on by the tilt (the square layout drawn there).</summary>
    public static void Apply(Tilt t, DesignMesh m, int from)
    {
        for (var i = from * 3; i + 2 < m.P.Count; i += 3)
        {
            var v = Apply(t, [m.P[i], m.P[i + 1], m.P[i + 2]]);
            (m.P[i], m.P[i + 1], m.P[i + 2]) = (v[0], v[1], v[2]);
        }
    }

    /// <summary>The skin's own frame at a place (X = Y x Z, so a mirror's reflected place is right-handed again).</summary>
    public static (double[] X, double[] Y, double[] Z) TrueFrame(DesignScene.Place w) => (Cross(w.Y, w.Z), w.Y, w.Z);

    private static double[] Neg(double[] v) => [-v[0], -v[1], -v[2]];

    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

    /// <summary>A mount's frame on its place, turned square (Y out of the skin to the nearest of the ship's ways, Z to the nearest square
    /// to that): the module socket's part stands on it as on its piece's frame (PieceWeapons.PartAxes), as the game builds it.</summary>
    public static (double[] X, double[] Y, double[] Z) MountFrame(DesignScene.Place w) => DesignCatalogue.Axes(w);

    /// <summary>
    /// Draws a pad's skirt in the ship's frame (<paramref name="m"/>'s frame is left as it was): a band from just under the lifted plate's
    /// face down past the skin, all round its outline, wherever the skin stands off it.
    /// </summary>
    public static void Skirt(HullBody h, Pad pad, DesignMesh m, (byte, byte, byte) colour, bool controls)
    {
        var o = controls ? LidOut : EngineOut;
        if (pad.Lift <= 0 && !Falls(h, pad))
            return;
        var n = pad.Round ? 48 : 40;
        var rim = Outline(pad.U0 - o, pad.U1 + o, pad.V0 - o, pad.V1 + o, pad.Round, n, 1).ToList();
        var inner = Outline(pad.U0 + LidIn, pad.U1 - LidIn, pad.V0 + LidIn, pad.V1 - LidIn, pad.Round, n, 1).ToList();
        var top = new (double, double, double)[rim.Count];
        var lid = new (double, double, double)[rim.Count];
        var bot = new (double, double, double)[rim.Count];
        var gap = new bool[rim.Count];
        var up = pad.Lift - SkirtUnder; // (under the face: the plate's own rim stands over it)
        for (var i = 0; i < rim.Count; i++)
        {
            var at = At(pad.Foot, pad.X, pad.Z, rim[i].U, rim[i].V);
            var s = Skin(h, at, pad.Y) ?? up - 0.3;
            gap[i] = s < up - 0.003;
            var lo = Math.Min(s, up) - Sink;
            top[i] = (at[0] + pad.Y[0] * up, at[1] + pad.Y[1] * up, at[2] + pad.Y[2] * up);
            var li = At(pad.Foot, pad.X, pad.Z, inner[i].U, inner[i].V);
            lid[i] = (li[0] + pad.Y[0] * (up - LidDrop), li[1] + pad.Y[1] * (up - LidDrop), li[2] + pad.Y[2] * (up - LidDrop));
            bot[i] = (at[0] + pad.Y[0] * lo, at[1] + pad.Y[1] * lo, at[2] + pad.Y[2] * lo);
        }
        double cu = (pad.U0 + pad.U1) / 2, cv = (pad.V0 + pad.V1) / 2;
        for (var i = 0; i < rim.Count; i++)
        {
            var j = (i + 1) % rim.Count;
            if (!gap[i] && !gap[j])
                continue;
            // Outward: away from the outline's middle, square to the normal.
            var mu = (rim[i].U + rim[j].U) / 2 - cu;
            var mv = (rim[i].V + rim[j].V) / 2 - cv;
            double[] outw = [pad.X[0] * mu + pad.Z[0] * mv, pad.X[1] * mu + pad.Z[1] * mv, pad.X[2] * mu + pad.Z[2] * mv];
            var (a, b, c) = (top[i], top[j], bot[j]);
            var e1 = (b.Item1 - a.Item1, b.Item2 - a.Item2, b.Item3 - a.Item3);
            var e2 = (c.Item1 - a.Item1, c.Item2 - a.Item2, c.Item3 - a.Item3);
            var nx = e1.Item2 * e2.Item3 - e1.Item3 * e2.Item2;
            var ny = e1.Item3 * e2.Item1 - e1.Item1 * e2.Item3;
            var nz = e1.Item1 * e2.Item2 - e1.Item2 * e2.Item1;
            var shade = DesignMesh.Tone(colour, 0.8 + 0.2 * Math.Abs(nx * 0.3 + ny * 0.9 + nz * 0.3) / Math.Max(1e-9, Math.Sqrt(nx * nx + ny * ny + nz * nz)));
            if (nx * outw[0] + ny * outw[1] + nz * outw[2] >= 0)
                m.Quad(top[i], top[j], bot[j], bot[i], shade, false);
            else
                m.Quad(top[j], top[i], bot[i], bot[j], shade, false);
            if (!controls)
                continue;
            // (the lid, facing out along Y: from under the plate's rim out to the skirt's top)
            var (f1, f2) = ((lid[j].Item1 - lid[i].Item1, lid[j].Item2 - lid[i].Item2, lid[j].Item3 - lid[i].Item3), (top[j].Item1 - lid[i].Item1, top[j].Item2 - lid[i].Item2, top[j].Item3 - lid[i].Item3));
            var ly = (f1.Item2 * f2.Item3 - f1.Item3 * f2.Item2) * pad.Y[0] + (f1.Item3 * f2.Item1 - f1.Item1 * f2.Item3) * pad.Y[1] + (f1.Item1 * f2.Item2 - f1.Item2 * f2.Item1) * pad.Y[2];
            var lidShade = DesignMesh.Tone(colour, 0.95);
            if (ly >= 0)
                m.Quad(lid[i], lid[j], top[j], top[i], lidShade, false);
            else
                m.Quad(lid[j], lid[i], top[i], top[j], lidShade, false);
        }
    }

    /// <summary>
    /// How far a box (<paramref name="lo"/>..<paramref name="hi"/>, the design's frame) must go in along <paramref name="n"/> (out of the skin)
    /// for every corner to be <paramref name="margin"/> under the skin: a store laid beside a socket along the skin's tangent stands out of a
    /// curved hull (PC look, 2026-12-05). 0 when it is under already.
    /// </summary>
    public static double SinkUnder(HullBody h, double[] lo, double[] hi, double[] n, double margin)
    {
        var most = 0.0;
        for (var c = 0; c < 8; c++)
        {
            double[] p = [(c & 1) == 0 ? lo[0] : hi[0], (c & 2) == 0 ? lo[1] : hi[1], (c & 4) == 0 ? lo[2] : hi[2]];
            if (Skin(h, p, n) is { } s)
                most = Math.Max(most, margin - s);
        }
        return most;
    }

    /// <summary>Whether the skin falls away from an unlifted plate's rim anywhere (a plate standing proud on a convex curve: its skirt closes it).</summary>
    private static bool Falls(HullBody h, Pad pad)
    {
        foreach (var (u, v) in Outline(pad.U0, pad.U1, pad.V0, pad.V1, pad.Round, 16, 1))
            if (Skin(h, At(pad.Foot, pad.X, pad.Z, u, v), pad.Y) is not { } s || s < pad.Lift - 0.005)
                return true;
        return false;
    }

    /// <summary>Points round an outline in a plate's X and Z (an ellipse for a round plate, the box's edge for the rest), scaled about its middle.</summary>
    private static IEnumerable<(double U, double V)> Outline(double u0, double u1, double v0, double v1, bool round, int n, double scale)
    {
        double cu = (u0 + u1) / 2, cv = (v0 + v1) / 2, ru = (u1 - u0) / 2 * scale, rv = (v1 - v0) / 2 * scale;
        for (var i = 0; i < n; i++)
        {
            var a = 2 * Math.PI * i / n;
            double c = Math.Cos(a), s = Math.Sin(a);
            if (!round)
            {
                // (onto the box's edge along the same direction)
                var k = 1 / Math.Max(Math.Abs(c), Math.Abs(s));
                (c, s) = (Math.Clamp(c * k, -1, 1), Math.Clamp(s * k, -1, 1));
            }
            yield return (cu + ru * c, cv + rv * s);
        }
    }

    /// <summary>How far along <paramref name="n"/> from <paramref name="p"/> the body's skin is (positive: out, the point is under the skin);
    /// null where no skin crosses within <see cref="Reach"/>.</summary>
    internal static double? Skin(HullBody h, double[] p, double[] n)
    {
        bool Inside(double s) => h.Depth(p[0] + n[0] * s, p[1] + n[1] * s, p[2] + n[2] * s) > 0;
        var inside = Inside(0);
        // (walked out in steps to the first crossing, never judged by the far end alone: HullJoin.SkinCross)
        double a = 0, b = 0;
        var step = inside ? 0.05 : -0.05;
        var found = false;
        for (var k = 1; k * Math.Abs(step) <= Reach + 1e-9; k++)
        {
            b = k * step;
            if (Inside(b) != inside)
            {
                found = true;
                break;
            }
            a = b;
        }
        if (!found)
            return null;
        for (var k = 0; k < 16; k++)
        {
            var mid = (a + b) / 2;
            if (Inside(mid) == inside)
                a = mid;
            else
                b = mid;
        }
        return (a + b) / 2;
    }

    private static double[] At(double[] o, double[] x, double[] z, double u, double v) =>
        [o[0] + x[0] * u + z[0] * v, o[1] + x[1] * u + z[1] * v, o[2] + x[2] * u + z[2] * v];

    /// <summary>A vector given in a frame's (x, y, z), in the ship's frame.</summary>
    private static double[] In(double[] v, double[] fx, double[] fy, double[] fz) =>
        [fx[0] * v[0] + fy[0] * v[1] + fz[0] * v[2], fx[1] * v[0] + fy[1] * v[1] + fz[1] * v[2], fx[2] * v[0] + fy[2] * v[1] + fz[2] * v[2]];
}
