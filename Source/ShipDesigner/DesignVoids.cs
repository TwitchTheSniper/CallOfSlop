namespace CallOfSlop.ShipDesigner;

public static partial class DesignScene
{
    /// <summary>
    /// A space a piece through the skin keeps clear inside the hull (Karl, 2026-11-27: an open hangar or airlock showed a room's shell
    /// across it, so nothing could be seen or flown through): a box in the piece's own frame, O its middle on the skin, X/Y/Z unit axes
    /// (Y out of the skin), from <c>Lo</c> to <c>Hi</c> on each. <c>Bore</c>: a module's way in through the rooms (<see cref="Bores"/>), whose
    /// cut a room's shell lines and splits its cells at; <c>Round</c>: a round socket's, lined round (<see cref="BoreFrames"/>).
    /// </summary>
    public readonly record struct Void(double[] O, double[] X, double[] Y, double[] Z, double[] Lo, double[] Hi, bool Bore = false, bool Round = false)
    {
        public bool Holds(double[] p)
        {
            double dx = p[0] - O[0], dy = p[1] - O[1], dz = p[2] - O[2];
            double a = dx * X[0] + dy * X[1] + dz * X[2], b = dx * Y[0] + dy * Y[1] + dz * Y[2], c = dx * Z[0] + dy * Z[1] + dz * Z[2];
            return a > Lo[0] && a < Hi[0] && b > Lo[1] && b < Hi[1] && c > Lo[2] && c < Hi[2];
        }
    }

    /// <summary>
    /// The spaces every hangar bay keeps clear (each copy: mirrored and paired as the pieces are): its whole volume. Room shells leave
    /// out every cell in one. (The airlock's chamber was one too, until the airlock was taken out for rework: Karl, 2026-11-27.) And each
    /// module's bore (<see cref="Bores"/>).
    /// </summary>
    public static List<Void> PieceVoids(ShipDesign d)
    {
        var o = new List<Void>();
        foreach (var p in d.Pieces)
        {
            if (d.Hull(p.Hull) is not { } h)
                continue;
            if (DesignHangar.Of(p) is not { } b)
                continue;
            var w = Where(h, p);
            var (ex, ey, ez) = DesignHangar.Extent(b, w);
            var boxes = new List<(double[] Lo, double[] Hi)> { ([-ex / 2, -ey - 0.3, -ez / 2], [ex / 2, 0.5, ez / 2]) };
            var o0 = Add(w.O, w.Y, -p.Recess);
            var places = new List<Place> { w with { O = o0 } };
            if (p.Mirror)
                places.Add(MirrorPlace(places[0], h.CopyX(Math.Min(p.Copy, h.Copies - 1))));
            if (p.Pair && h.Copies == 2)
                for (int k = 0, n = places.Count; k < n; k++)
                    places.Add(MirrorPlace(places[k], 0));
            foreach (var pl in places)
                foreach (var (lo, hi) in boxes)
                    o.Add(new Void(pl.O, pl.X, pl.Y, pl.Z, lo, hi));
        }
        o.AddRange(Bores(d));
        return o;
    }

    /// <summary>
    /// The way each module goes in through the hull (Sean, 2026-12-03: "Modules should cut a nice hole through floors on the interior skin
    /// as well as walls on the interior skin. The hole should have a nice frame to it"): a socketed engine's bell and train
    /// (<see cref="DesignEngines.Reach"/>), and a module socket's module as deep as its kind goes (<see cref="PieceWeapons.ModuleDepth"/>,
    /// an Opening socket with a module set), its plug's width and a little across. Every copy, mirrored and paired as the pieces are. A
    /// room's shell leaves out its cells in one, cut at its edges, and frames the hole (<see cref="BoreFrames"/>), so its colliders open too.
    /// </summary>
    public static List<Void> Bores(ShipDesign d)
    {
        var o = new List<Void>();
        foreach (var p in d.Pieces)
        {
            if (d.Hull(p.Hull) is not { } h)
                continue;
            double hx, hz, deep;
            bool round;
            if (DesignEngines.Socketed(p.Kind) && DesignEngines.Footprint(p.Kind) is { } ef)
                (hx, hz, deep, round) = (ef.Hx + BoreSide, ef.Hz + BoreSide, EngineBoreDeep(p), ef.Round);
            else if (PieceWeapons.MountOf(p.Kind) is { Module: > 0 } mk && PieceWeapons.Opening(mk) && p.Module.Length > 0 && PieceWeapons.ModuleDepth(mk) > 0)
                (hx, hz, deep, round) = (mk.Module / 2 + BoreSide, (mk.ModL > 0 ? mk.ModL : mk.Module) / 2.0 + BoreSide, PieceWeapons.ModulePlate + PieceWeapons.ModuleDepth(mk) + 0.1, mk.Ring && mk.ModL == 0);
            else
                continue;
            foreach (var pl in Places(h, p))
                o.Add(new Void(pl.O, pl.X, pl.Y, pl.Z, [-hx, -deep, -hz], [hx, 0.5 + p.Recess, hz], Bore: true, Round: round)); // (out past the skin too: a room's lining bent onto a curved skin lies a little outside the piece's own point)
        }
        return o;
    }

    /// <summary>A piece's places on its hull, recessed: its own, its mirror's and a pair's twins'.</summary>
    private static List<Place> Places(HullBody h, Piece p)
    {
        var w = Where(h, p);
        var places = new List<Place> { w with { O = Add(w.O, w.Y, -p.Recess) } };
        if (p.Mirror)
            places.Add(MirrorPlace(places[0], h.CopyX(Math.Min(p.Copy, h.Copies - 1))));
        if (p.Pair && h.Copies == 2)
            for (int k = 0, n = places.Count; k < n; k++)
                places.Add(MirrorPlace(places[k], 0));
        return places;
    }

    /// <summary>
    /// How far in from the skin a socketed engine's bore runs: as deep as the game sets its socket (DesignParts.Engines: its reach behind the
    /// face and 10 cm, up to the socket's next depth step, Constructs/ModuleSockets.json "depth.step"), and 5 cm more.
    /// </summary>
    private static double EngineBoreDeep(Piece p)
    {
        var face = DesignEngines.SocketFace(p.Kind);
        return Math.Ceiling((DesignEngines.Reach(p) + face + 0.1) / SocketDepthStep - 1e-6) * SocketDepthStep + 0.05; // (its room runs the plate's thickness and the depth back from the face: ModuleSockets, Behind)
    }

    /// <summary>A module socket's depth step (m): Constructs/ModuleSockets.json "depth.step", which the game rounds a socket's depth up to.</summary>
    public const double SocketDepthStep = 0.25;

    /// <summary>A bore's room past its plug's edge, a side (m): the module's side clearance in its socket's room and a little more.</summary>
    public const double BoreSide = 0.05;

    /// <summary>
    /// A bore's rim: the burnt steel a hand-placed Opening socket's cut is lined with in the game (DesignParts.Cuts.cs CutRim, 0.16 0.13 0.11),
    /// so a designer socket's hole through a room reads as one cut by hand (Sean, 2026-12-04: "match the hand placed sockets").
    /// </summary>
    public const string BoreRimColour = "#29211c";

    /// <summary>A bore's rim stands this far inside its hole's edge (m), clear of the lining's cut faces there, and its back face this much
    /// further out (seen from between the skins).</summary>
    public const double BoreRimOff = 0.003, BoreRimBack = 0.002;

    /// <summary>A round bore's fill stands this far proud of the lining's inner face (m): a box room's end walls stand 3 mm into the room
    /// past its side walls and floor, so 5 mm leaves it 2 mm clear of them all.</summary>
    public const double BoreFillProud = 0.005;

    /// <summary>How far an interior's panels' faces stand in from the room's shell (m, DesignInterior: P 3 mm, then the panel): a ceiling's
    /// 12 mm panels, a wall's 8 mm ones, and a worn room's, on studs <see cref="WearDepth"/> off the wall.</summary>
    public const double BoreCeilingPanel = 0.015, BoreWallPanel = 0.011, BoreWornPanel = 0.003 + WearDepth + 0.008;

    /// <summary>A round bore's fill laps the lining past its square cut by this much (m), <see cref="BoreFillProud"/> proud of it.</summary>
    public const double BoreFillLap = 0.01;

    /// <summary>A bore's sleeve and fill keep this far inside the skin (m), clear of the room's clip (ClipToHulls pulls what is nearer than
    /// its inset onto the nearest skin, a side's for a point by an end).</summary>
    public const double BoreSkinClear = 0.05;

    /// <summary>Two holes closer than this in one face (m): the lining between them is filled over as one cut's edge (Sean's Grafter, 2026-12-04:
    /// engines 1 m apart, 1.1 m across; the panels' trim there is left out, DesignInterior's HoleScrap).</summary>
    public const double BoreJoinGap = 0.15;

    /// <summary>A void's extent along world axis <paramref name="k"/> (its eight corners').</summary>
    public static (double Lo, double Hi) Span(in Void v, int k)
    {
        double lo = double.MaxValue, hi = double.MinValue;
        for (var c = 0; c < 8; c++)
        {
            double a = (c & 1) == 0 ? v.Lo[0] : v.Hi[0], b = (c & 2) == 0 ? v.Lo[1] : v.Hi[1], z = (c & 4) == 0 ? v.Lo[2] : v.Hi[2];
            var x = v.O[k] + v.X[k] * a + v.Y[k] * b + v.Z[k] * z;
            lo = Math.Min(lo, x);
            hi = Math.Max(hi, x);
        }
        return (lo, hi);
    }

    /// <summary>
    /// Each bore's cut where it goes through room r's lining (<see cref="Bores"/>): its floor or ceiling, or a wall of a box room (a room out
    /// to the hull has the skin for its sides, where the socket's own plate covers the cut), a bore square to it only. As a hand-placed Opening
    /// socket's cut is in the game (Sean, 2026-12-04): a round socket's hole is round (the lining's square cut filled round it, flush with its
    /// inner face, in the lining's colour <paramref name="lining"/>), and the hole is lined with a short sleeve of burnt steel
    /// (<see cref="BoreRimColour"/>) through the lining's thickness only, none across the room. Where the bore comes in from the skin, the
    /// sleeve runs on out to the skin, so the gap between the skins can't be seen down it (Sean, 2026-12-04). lo and hi: the room's box; t: its
    /// lining's thickness.
    /// </summary>
    public static void BoreFrames(ShipDesign d, Room r, DesignMesh m, List<Void> voids, double[] lo, double[] hi, double t, (byte, byte, byte) lining, List<(double S0, double S1, double H0, double H1)>? floorHoles = null)
    {
        int al = d.Stacked ? 1 : 2, up = d.Stacked ? 2 : 1;
        double fl = d.Stacked ? hi[up] : lo[up];
        const double g = ShellGap;
        var rim = DesignMesh.Hex(BoreRimColour);
        // A room out to the hull: its faces reach out to its outer box (its walls are on the skin), and its end walls stand at its Span.
        var ob = r.ToHull ? Outer(d, r) : null;
        var (sp0, sp1) = r.ToHull ? Span(d, r) : (0.0, 0.0);
        var home = r.ToHull ? HomeBody(d, r) : null; // (the body whose skin the room's clip bends its shell onto)
        // Two passes: the first finds each bore's hole in each face, so where two holes overlap (Sean's Grafter, 2026-12-04: engines 1 m
        // apart, 1.1 m across) the second lines and fills round both as one: no sleeve across the other's hole, no fill over it.
        var cuts = new List<(Void V, int N, double Plane, double Ci, double Cj, double Ri, double Rj)>();
        for (var pass = 0; pass < 2; pass++)
        foreach (var v in voids)
        {
            if (!v.Bore)
                continue;
            var n = Math.Abs(v.Y[0]) > 0.9 ? 0 : Math.Abs(v.Y[1]) > 0.9 ? 1 : Math.Abs(v.Y[2]) > 0.9 ? 2 : -1;
            if (n < 0)
                continue; // (a bore at a slant: its cells cut, no rim)
            if (r.ToHull && (n == 0 || n == al && d.Stacked))
                continue; // (its sides are the skin, where the socket's plate covers the cut; a stacked room out to the hull: not lined)
            int i = n == 0 ? 1 : 0, j = n == 2 ? 1 : 2;
            double pl0 = r.ToHull && n == al ? sp0 : lo[n], pl1 = r.ToHull && n == al ? sp1 : hi[n];
            var entry = Math.Max((pl0 - v.O[n]) / v.Y[n], (pl1 - v.O[n]) / v.Y[n]); // (the face it comes in through from the skin: nearer it)
            foreach (var plane in (double[])[pl0, pl1])
            {
                var y = (plane - v.O[n]) / v.Y[n]; // (the bore's axis meets the plane this far along its Y)
                if (y <= v.Lo[1] || y >= -0.02)
                    continue;
                double i0 = double.MaxValue, i1 = double.MinValue, j0 = double.MaxValue, j1 = double.MinValue;
                for (var c = 0; c < 4; c++)
                {
                    double a = (c & 1) == 0 ? v.Lo[0] : v.Hi[0], z = (c & 2) == 0 ? v.Lo[2] : v.Hi[2];
                    double pi = v.O[i] + v.X[i] * a + v.Y[i] * y + v.Z[i] * z, pj = v.O[j] + v.X[j] * a + v.Y[j] * y + v.Z[j] * z;
                    (i0, i1, j0, j1) = (Math.Min(i0, pi), Math.Max(i1, pi), Math.Min(j0, pj), Math.Max(j1, pj));
                }
                var (bl, bh) = ob is null ? (lo, hi) : (new[] { ob[0], ob[2], ob[4] }, new[] { ob[1], ob[3], ob[5] });
                double fi0 = bl[i] + g, fi1 = bh[i] - g, fj0 = bl[j] + g, fj1 = bh[j] - g; // (the lining's face, inside the box: the outer box out to the hull)
                if (i1 <= fi0 || i0 >= fi1 || j1 <= fj0 || j0 >= fj1)
                    continue; // (not through this face)
                var inward = plane == pl0 ? 1.0 : -1.0;
                // The face the room sees, and the fill proud of it (it laps the cut's edge): the floor's top on a floor, the interior's panels'
                // faces where it has them (DesignInterior: 15 mm in from the shell), else the lining's.
                var onFloor = n == up && Math.Abs(plane - fl) < 1e-6;
                var face = onFloor ? Math.Max(g + t, FloorTop(r))
                    : r.Interior == "Off" ? g + t
                    : ShellDepth(r) + (n == up ? BoreCeilingPanel : r.Wear is "Worn" or "Wrecked" ? BoreWornPanel : BoreWallPanel);
                var inner = plane + inward * (face + BoreFillProud);
                // (the fill shaded as a box's face the same way is: DesignMesh.Box)
                var fillCol = DesignMesh.Tone(!onFloor && r.Interior != "Off" ? DesignMesh.Hex(r.PanelColour) : lining, n == 0 ? (inward > 0 ? 0.9 : 0.85) : n == 1 ? (inward > 0 ? 1.0 : 0.7) : (inward > 0 ? 0.95 : 0.8));
                double ci = (i0 + i1) / 2, cj = (j0 + j1) / 2, ri = (i1 - i0) / 2 - BoreRimOff, rj = (j1 - j0) / 2 - BoreRimOff;
                if (pass == 0)
                {
                    cuts.Add((v, n, plane, ci, cj, (i1 - i0) / 2, (j1 - j0) / 2));
                    continue;
                }
                // The other holes in this face (round, or square), and how far along a line from a to b it runs before it enters one.
                var others = cuts.Where(c => c.V != v && c.N == n && Math.Abs(c.Plane - plane) < 1e-6
                    && Math.Abs(c.Ci - ci) < c.Ri + ri + BoreJoinGap + 0.05 && Math.Abs(c.Cj - cj) < c.Rj + rj + BoreJoinGap + 0.05).ToList();
                bool InOther(double a, double b) => others.Any(c => c.V.Round
                    ? Sq((a - c.Ci) / c.Ri) + Sq((b - c.Cj) / c.Rj) < 1 : Math.Abs(a - c.Ci) < c.Ri && Math.Abs(b - c.Cj) < c.Rj);
                double Reach(double a0, double b0, double a1, double b1)
                {
                    var t = 1.0;
                    foreach (var c in others)
                    {
                        double pa = a0 - c.Ci, pb = b0 - c.Cj, da = a1 - a0, db = b1 - b0;
                        if (c.V.Round)
                        {
                            double qa = da / c.Ri, qb = db / c.Rj, ra = pa / c.Ri, rb = pb / c.Rj;
                            double A = qa * qa + qb * qb, B = 2 * (qa * ra + qb * rb), C = ra * ra + rb * rb - 1;
                            if (C <= 0)
                                return 0;
                            var disc = B * B - 4 * A * C;
                            if (A < 1e-12 || disc < 0)
                                continue;
                            var t0 = (-B - Math.Sqrt(disc)) / (2 * A);
                            if (t0 >= 0 && t0 < t)
                                t = t0;
                        }
                        else
                        {
                            double e0 = 0, e1 = 1;
                            foreach (var (p, dd, h) in new[] { (pa, da, c.Ri), (pb, db, c.Rj) })
                            {
                                if (Math.Abs(dd) < 1e-12)
                                {
                                    if (Math.Abs(p) >= h)
                                        e0 = 2;
                                    continue;
                                }
                                double u0 = (-h - p) / dd, u1 = (h - p) / dd;
                                (e0, e1) = (Math.Max(e0, Math.Min(u0, u1)), Math.Min(e1, Math.Max(u0, u1)));
                            }
                            if (e0 <= e1 && e0 < t)
                                t = e0;
                        }
                    }
                    return t;
                }
                var outer = plane - inward * 0.01;
                if (y == entry && y < -0.05)
                {
                    // From the skin side: out to the skin where it comes in, or to the next room's lining it passes through on the way (that
                    // room lines its own crossing), never as a sleeve across another room.
                    outer = v.O[n] - v.Y[n] * BoreRimOff;
                    foreach (var o in d.Rooms)
                    {
                        if (o == r)
                            continue;
                        var b = d.Box(o);
                        double[] olo = [b[0], b[2], b[4]], ohi = [b[1], b[3], b[5]];
                        if (ci <= olo[i] || ci >= ohi[i] || cj <= olo[j] || cj >= ohi[j])
                            continue;
                        var near = inward > 0 ? ohi[n] : olo[n]; // (its face toward this room)
                        if ((near - plane) * -inward >= -0.01 && (outer - near) * -inward > 0)
                            outer = near + inward * 0.01;
                    }
                }
                // (its outer end BoreSkinClear inside the skin too: an end cap as near as that is the nearest skin to the clip, which
                // then moves the ring onto the hull's side)
                for (var k = 0; k < 30 && home is not null && Dep(Pt(ci, cj, outer)) < BoreSkinClear && (outer - inner) * -inward > 0.02; k++)
                    outer += inward * 0.01;
                // Its outline round the hole, a hair inside its edge: a round socket's, else the square's corners.
                var sides = v.Round ? Math.Clamp((int)Math.Ceiling(2 * Math.PI * Math.Max(ri, rj) / 0.15 / 8) * 8, 16, 64) : 4;
                var ring = new (double I, double J)[sides];
                for (var k = 0; k < sides; k++)
                {
                    var a = v.Round ? 2 * Math.PI * k / sides : Math.PI / 4 + Math.PI / 2 * k;
                    var (ca, sa) = (Math.Cos(a), Math.Sin(a));
                    var sq = v.Round ? 1.0 : 1 / Math.Max(Math.Abs(ca), Math.Abs(sa));
                    ring[k] = (ci + ri * ca * sq, cj + rj * sa * sq);
                }
                bool Off(double a, double b) => a < fi0 || a > fi1 || b < fj0 || b > fj1;
                (double, double, double) P(double a, double b, double c)
                {
                    var p = new double[3];
                    (p[i], p[j], p[n]) = (Math.Clamp(a, fi0, fi1), Math.Clamp(b, fj0, fj1), c);
                    if (home is not null && Dep((p[0], p[1], p[2])) < BoreSkinClear && Dep(Pt(ci, cj, c)) >= BoreSkinClear)
                    {
                        // Out near or past the skin (a hole by the hull's side, or a sleeve run out to a tapering end): drawn in towards the
                        // hole's middle until it is BoreSkinClear inside, or the room's clip (ClipToHulls) pulls it onto the nearest skin and
                        // drags the sleeve out of shape (Sean's Grafter, 2026-12-04: teeth on the top engine's sleeve, the middle one's
                        // dragged to the hull's side).
                        double t0 = 0, t1 = 1;
                        double ca = p[i], cb = p[j];
                        for (var k = 0; k < 10; k++)
                        {
                            var tm = (t0 + t1) / 2;
                            if (Dep(Pt(ci + (ca - ci) * tm, cj + (cb - cj) * tm, c)) >= BoreSkinClear)
                                t0 = tm;
                            else
                                t1 = tm;
                        }
                        (p[i], p[j]) = (ci + (ca - ci) * t0, cj + (cb - cj) * t0);
                    }
                    return (p[0], p[1], p[2]);
                }
                double Dep((double X, double Y, double Z) q) => home!.Depth(q.X, q.Y, q.Z);
                (double, double, double) Pt(double a, double b, double c)
                {
                    var q = new double[3];
                    (q[i], q[j], q[n]) = (a, b, c);
                    return (q[0], q[1], q[2]);
                }
                // A quad facing f (into the hole's middle, out of it, or into the room): wound so its normal points that way.
                void Face((double, double, double) a, (double, double, double) b, (double, double, double) c, (double, double, double) e, double[] f, (byte, byte, byte) col)
                {
                    double ux = b.Item1 - a.Item1, uy = b.Item2 - a.Item2, uz = b.Item3 - a.Item3, wx = c.Item1 - a.Item1, wy = c.Item2 - a.Item2, wz = c.Item3 - a.Item3;
                    var dot = (uy * wz - uz * wy) * f[0] + (uz * wx - ux * wz) * f[1] + (ux * wy - uy * wx) * f[2];
                    if (dot >= 0)
                        m.Quad(a, b, c, e, col);
                    else
                        m.Quad(a, e, c, b, col);
                }
                for (var k = 0; k < sides; k++)
                {
                    var (a0, b0) = ring[k];
                    var (a1, b1) = ring[(k + 1) % sides];
                    if (InOther(a0, b0) ? InOther(a1, b1) : !InOther(a1, b1) && InOther((a0 + a1) / 2, (b0 + b1) / 2))
                        continue; // (within another hole: the two are one opening here)
                    if (others.Count > 0)
                    {
                        // (an end within another hole: stopped on that hole's edge, so the two sleeves meet)
                        if (InOther(a0, b0))
                        {
                            var tc = Reach(a1, b1, a0, b0);
                            (a0, b0) = (a1 + (a0 - a1) * tc, b1 + (b0 - b1) * tc);
                        }
                        else if (InOther(a1, b1))
                        {
                            var tc = Reach(a0, b0, a1, b1);
                            (a1, b1) = (a0 + (a1 - a0) * tc, b0 + (b1 - b0) * tc);
                        }
                    }
                    // The sleeve: facing the hole's middle, and a back face just behind it facing out (seen from between the skins).
                    var mid = new double[3];
                    (mid[i], mid[j], mid[n]) = (ci - (a0 + a1) / 2, cj - (b0 + b1) / 2, 0);
                    var away = new double[3];
                    (away[i], away[j], away[n]) = (-mid[i], -mid[j], 0);
                    Face(P(a0, b0, outer), P(a1, b1, outer), P(a1, b1, inner), P(a0, b0, inner), mid, rim);
                    double ex0 = a0 + (a0 - ci) / ri * BoreRimBack, ey0 = b0 + (b0 - cj) / rj * BoreRimBack, ex1 = a1 + (a1 - ci) / ri * BoreRimBack, ey1 = b1 + (b1 - cj) / rj * BoreRimBack;
                    if (!Off(a0, b0) && !Off(a1, b1))
                        Face(P(ex0, ey0, outer), P(ex1, ey1, outer), P(ex1, ey1, inner), P(ex0, ey0, inner), away, DesignMesh.Tone(rim, 0.8));
                    // (where the hole runs past the face's edge the sleeve is pressed onto that edge, and its back face would lie on it: none there)
                    if (!v.Round)
                        continue;
                    // The lining's square cut filled out to the round hole, flush with its inner face, facing into the room.
                    var room = new double[3];
                    room[n] = inward;
                    double sq0 = 1 / Math.Max(Math.Abs(a0 - ci) / ri, Math.Abs(b0 - cj) / rj), sq1 = 1 / Math.Max(Math.Abs(a1 - ci) / ri, Math.Abs(b1 - cj) / rj);
                    double hi0 = ((i1 - i0) / 2 + BoreFillLap) / ri, hj0 = ((j1 - j0) / 2 + BoreFillLap) / rj; // (out past the cut's own edge, over the lining)
                    double fa0 = ci + (a0 - ci) * sq0 * hi0, fb0 = cj + (b0 - cj) * sq0 * hj0, fa1 = ci + (a1 - ci) * sq1 * hi0, fb1 = cj + (b1 - cj) * sq1 * hj0;
                    if (others.Count > 0)
                    {
                        // (stopped where it meets another hole, so that hole's own round edge shows)
                        double t0 = Reach(a0, b0, fa0, fb0), t1 = Reach(a1, b1, fa1, fb1);
                        if (t0 <= 1e-6 && t1 <= 1e-6)
                            continue;
                        (fa0, fb0, fa1, fb1) = (a0 + (fa0 - a0) * t0, b0 + (fb0 - b0) * t0, a1 + (fa1 - a1) * t1, b1 + (fb1 - b1) * t1);
                    }
                    Face(P(a0, b0, inner), P(a1, b1, inner), P(fa1, fb1, inner), P(fa0, fb0, inner), room, fillCol);
                }
                // A strip of lining between this hole and the next one along, narrower than the panels' scraps (DesignInterior.HoleScrap: the
                // panels' trim there is left out), is filled over as the cut's edge is, so the two holes read as one cut.
                foreach (var c in others)
                {
                    if (cuts.IndexOf(c) < cuts.FindIndex(e => e.V == v && Math.Abs(e.Plane - plane) < 1e-6))
                        continue; // (once per pair)
                    double gi = Math.Abs(c.Ci - ci) - c.Ri - (i1 - i0) / 2, gj = Math.Abs(c.Cj - cj) - c.Rj - (j1 - j0) / 2;
                    double o0, o1, g0, g1;
                    bool alongJ = gj >= -1e-6 && gj < BoreJoinGap && gi < 0;
                    if (alongJ)
                        (o0, o1, g0, g1) = (Math.Max(i0, c.Ci - c.Ri), Math.Min(i1, c.Ci + c.Ri), Math.Min(cj, c.Cj) + (cj < c.Cj ? (j1 - j0) / 2 : c.Rj), Math.Max(cj, c.Cj) - (cj < c.Cj ? c.Rj : (j1 - j0) / 2));
                    else if (gi >= -1e-6 && gi < BoreJoinGap && gj < 0)
                        (o0, o1, g0, g1) = (Math.Max(j0, c.Cj - c.Rj), Math.Min(j1, c.Cj + c.Rj), Math.Min(ci, c.Ci) + (ci < c.Ci ? (i1 - i0) / 2 : c.Ri), Math.Max(ci, c.Ci) - (ci < c.Ci ? c.Ri : (i1 - i0) / 2));
                    else
                        continue;
                    var room = new double[3];
                    room[n] = inward;
                    (double, double, double) Q(double along, double gap) => alongJ ? P(along, gap, inner) : P(gap, along, inner);
                    Face(Q(o0, g0), Q(o1, g0), Q(o1, g1), Q(o0, g1), room, fillCol); // (the holes' own fills lap over its ends)
                }
                if (floorHoles is not null && n == up && Math.Abs(plane - fl) < 1e-6)
                    floorHoles.Add(i == al ? (i0, i1, j0, j1) : (j0, j1, i0, i1)); // (the floor's dressing kept off the hole: along, then across)
            }
        }
    }

    private static double Sq(double x) => x * x;

    private static double[] Add(double[] a, double[] v, double s) => [a[0] + v[0] * s, a[1] + v[1] * s, a[2] + v[2] * s];

    private static Place MirrorPlace(Place w, double cx)
    {
        static double[] F(double[] v) => [-v[0], v[1], v[2]];
        return new Place([2 * cx - w.O[0], w.O[1], w.O[2]], F(w.X), F(w.Y), F(w.Z));
    }
}
