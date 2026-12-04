namespace CallOfSlop.ShipDesigner;

public static partial class DesignScene
{
    /// <summary>
    /// A space a piece through the skin keeps clear inside the hull (Karl, 2026-11-27: an open hangar or airlock showed a room's shell
    /// across it, so nothing could be seen or flown through): a box in the piece's own frame, O its middle on the skin, X/Y/Z unit axes
    /// (Y out of the skin), from <c>Lo</c> to <c>Hi</c> on each. <c>Bore</c>: a module's way in through the rooms (<see cref="Bores"/>), whose
    /// cut a room's shell frames and splits its cells at.
    /// </summary>
    public readonly record struct Void(double[] O, double[] X, double[] Y, double[] Z, double[] Lo, double[] Hi, bool Bore = false)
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
            if (DesignEngines.Socketed(p.Kind) && DesignEngines.Footprint(p.Kind) is { } ef)
                (hx, hz, deep) = (ef.Hx + BoreSide, ef.Hz + BoreSide, EngineBoreDeep(p));
            else if (PieceWeapons.MountOf(p.Kind) is { Module: > 0 } mk && PieceWeapons.Opening(mk) && p.Module.Length > 0 && PieceWeapons.ModuleDepth(mk) > 0)
                (hx, hz, deep) = (mk.Module / 2 + BoreSide, (mk.ModL > 0 ? mk.ModL : mk.Module) / 2.0 + BoreSide, PieceWeapons.ModulePlate + PieceWeapons.ModuleDepth(mk) + 0.1);
            else
                continue;
            var w = Where(h, p);
            var places = new List<Place> { w with { O = Add(w.O, w.Y, -p.Recess) } };
            if (p.Mirror)
                places.Add(MirrorPlace(places[0], h.CopyX(Math.Min(p.Copy, h.Copies - 1))));
            if (p.Pair && h.Copies == 2)
                for (int k = 0, n = places.Count; k < n; k++)
                    places.Add(MirrorPlace(places[k], 0));
            foreach (var pl in places)
                o.Add(new Void(pl.O, pl.X, pl.Y, pl.Z, [-hx, -deep, -hz], [hx, 0.5, hz], Bore: true)); // (out past the skin too: a room's lining bent onto a curved skin lies a little outside the piece's own point)
        }
        return o;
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

    /// <summary>A bore's frame: its width round the hole, and how far it stands proud of the lining it is cut in (m).</summary>
    public const double BoreFrameW = 0.07, BoreFrameProud = 0.03;

    /// <summary>The thickness of the walls lining a bore's sides from the lining it comes in through out to the skin (m).</summary>
    public const double BoreBlankThick = 0.02;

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
    /// A frame round each bore where it goes through room r's lining (<see cref="Bores"/>): its floor or ceiling, or a wall of a box room
    /// (a room out to the hull has the skin for its sides, where the socket's own plate covers the cut), a bore square to it only. Four
    /// bars in the trim's dark metal round the hole's edges, through the lining's thickness from just outside it to
    /// <see cref="BoreFrameProud"/> proud of its inner face. lo and hi: the room's box; t: its lining's thickness.
    /// </summary>
    public static void BoreFrames(ShipDesign d, Room r, DesignMesh m, List<Void> voids, double[] lo, double[] hi, double t, List<(double S0, double S1, double H0, double H1)>? floorHoles = null)
    {
        int al = d.Stacked ? 1 : 2, up = d.Stacked ? 2 : 1;
        double fl = d.Stacked ? hi[up] : lo[up];
        const double g = ShellGap, fw = BoreFrameW;
        foreach (var v in voids)
        {
            if (!v.Bore)
                continue;
            var n = Math.Abs(v.Y[0]) > 0.9 ? 0 : Math.Abs(v.Y[1]) > 0.9 ? 1 : Math.Abs(v.Y[2]) > 0.9 ? 2 : -1;
            if (n < 0)
                continue; // (a bore at a slant: its cells cut, no frame)
            if (n != up && r.ToHull)
                continue;
            int i = n == 0 ? 1 : 0, j = n == 2 ? 1 : 2;
            var entry = Math.Max((lo[n] - v.O[n]) / v.Y[n], (hi[n] - v.O[n]) / v.Y[n]); // (the face it comes in through from the skin: nearer it)
            foreach (var plane in (double[])[lo[n], hi[n]])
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
                double fi0 = lo[i] + g, fi1 = hi[i] - g, fj0 = lo[j] + g, fj1 = hi[j] - g; // (the lining's face, inside the box)
                if (i1 <= fi0 || i0 >= fi1 || j1 <= fj0 || j0 >= fj1)
                    continue; // (not through this face)
                var inward = plane == lo[n] ? 1.0 : -1.0;
                double n0 = plane - inward * 0.01, n1 = plane + inward * (g + t + BoreFrameProud);
                void Bar(double a0, double a1, double b0, double b1)
                {
                    a0 = Math.Max(a0, fi0);
                    a1 = Math.Min(a1, fi1);
                    b0 = Math.Max(b0, fj0);
                    b1 = Math.Min(b1, fj1);
                    if (a1 - a0 < 0.005 || b1 - b0 < 0.005)
                        return;
                    var p0 = new double[3];
                    var p1 = new double[3];
                    (p0[i], p1[i], p0[j], p1[j], p0[n], p1[n]) = (a0, a1, b0, b1, Math.Min(n0, n1), Math.Max(n0, n1));
                    m.Box(p0[0], p0[1], p0[2], p1[0], p1[1], p1[2], PieceWeapons.TrimColour);
                }
                Bar(i0 - fw, i0, j0 - fw, j1 + fw);
                Bar(i1, i1 + fw, j0 - fw, j1 + fw);
                Bar(i0, i1, j0 - fw, j0);
                Bar(i0, i1, j1, j1 + fw);
                if (y == entry && y < -0.05)
                {
                    // Its sides lined from the lining out to the skin (Sean, 2026-12-04: "a small blanking sides added to the hole so that you can't
                    // see through the gap and into the skin area"): four thin walls just outside the bore's sides, 3 mm off the frame's inner faces.
                    const double bt = BoreBlankThick, off = 0.003;
                    double s0 = Math.Min(plane, v.O[n] - v.Y[n] * off), s1 = Math.Max(plane, v.O[n] - v.Y[n] * off);
                    void Side(double a0, double a1, double b0, double b1)
                    {
                        var p0 = new double[3];
                        var p1 = new double[3];
                        (p0[i], p1[i], p0[j], p1[j], p0[n], p1[n]) = (a0, a1, b0, b1, s0, s1);
                        m.Box(p0[0], p0[1], p0[2], p1[0], p1[1], p1[2], PieceWeapons.TrimColour);
                    }
                    Side(i0 - off - bt, i0 - off, j0 - off - bt, j1 + off + bt);
                    Side(i1 + off, i1 + off + bt, j0 - off - bt, j1 + off + bt);
                    Side(i0 - off, i1 + off, j0 - off - bt, j0 - off);
                    Side(i0 - off, i1 + off, j1 + off, j1 + off + bt);
                }
                if (floorHoles is not null && n == up && Math.Abs(plane - fl) < 1e-6)
                    floorHoles.Add(i == al ? (i0 - fw, i1 + fw, j0 - fw, j1 + fw) : (j0 - fw, j1 + fw, i0 - fw, i1 + fw)); // (the floor's dressing kept off the hole and its frame: along, then across)
            }
        }
    }

    private static double[] Add(double[] a, double[] v, double s) => [a[0] + v[0] * s, a[1] + v[1] * s, a[2] + v[2] * s];

    private static Place MirrorPlace(Place w, double cx)
    {
        static double[] F(double[] v) => [-v[0], v[1], v[2]];
        return new Place([2 * cx - w.O[0], w.O[1], w.O[2]], F(w.X), F(w.Y), F(w.Z));
    }
}
