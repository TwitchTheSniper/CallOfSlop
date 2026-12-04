namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Windows seen through (Karl, 2026-11-27: in the game a window was a pale panel inside and out). A room's wall is opened behind each
/// Window piece that looks out of it, as a doorway is (<see cref="WindowAt"/>: the shell, the interior cladding and the room's colliders
/// leave it open). The room-wall hull window went on 2026-11-29 (Karl: windows are pieces placed in the Hull and Plan views; a hull
/// window on a room out to the hull could lie on skin past another room, and opened into that room).
/// </summary>
public static partial class DesignScene
{
    /// <summary>
    /// A window's opening in a room's wall, in a doorway's form (<see cref="DoorAt"/>, world frame): its foot (the sill, in the middle of the
    /// opening along the wall), half its width, its height, the window mark (2), the wall's normal axis, and how far from that point along the
    /// normal a wall is still cut (a room lined out to the hull has its wall on the skin, up to <see cref="WindowMaxGap"/> out).
    /// </summary>
    public static double[] WindowAt(double[] foot, double half, double top, int normal, double reach) =>
        [foot[0], foot[1], foot[2], half, top, 2, normal, reach];

    public static bool IsWindow(double[] q) => q.Length > 7 && q[5] > 1.5;

    /// <summary>How far in from its glass a Window piece looks for the wall of the room it opens into, past its own depth.</summary>
    public const double WindowMaxGap = 1.0;

    /// <summary>A window's opening mark when it has no inside frame: still a window (<see cref="IsWindow"/>), framed by nothing.</summary>
    public const double FramelessMark = 3;

    /// <summary>Is opening <paramref name="q"/> framed (a door, or a window with its inside frame)?</summary>
    public static bool IsFramed(double[] q) => !(IsWindow(q) && q[5] > 2.5);

    /// <summary>How far round a window's glass its wall's opening reaches.</summary>
    private const double WindowMargin = 0.05;

    /// <summary>The openings every window in the design makes in the room walls behind it (<see cref="WindowAt"/>).</summary>
    public static List<double[]> WindowWays(ShipDesign d)
    {
        var o = new List<double[]>();
        // Merged windows (DesignWindowGroups.cs): one opening a group, the box round its panel, and its twin on a pair's other body.
        var groups = WindowGroups(d);
        foreach (var g in groups)
        {
            var l = GroupLay(d, g, null);
            if (l.Opens.Q is not { } gq)
                continue;
            o.Add(gq);
            if (g[0].P.Pair && d.Hull(g[0].P.Hull) is { Copies: 2 })
                if (PieceWindow(d, [.. l.Corners.Select(c => new[] { -c[0], c[1], c[2] })], [l.W.Y[0], -l.W.Y[1], -l.W.Y[2]], true).Q is { } pq)
                    o.Add(pq);
        }
        foreach (var p in d.Pieces)
        {
            if (PieceKinds.Find(p.Kind) is not { Socket: "window" } kind || d.Hull(p.Hull) is not { } h)
                continue;
            if (groups.Any(g => g.Any(m => m.P == p)))
                continue;
            // (wrapped round its skin's bends: a doorway's form in the wall behind each near-flat patch of it, DesignWindowWrap.cs)
            var sets = Glazed(p) ? [.. WrapOpenings(h, p).Select(o => (o.C, o.In))] : new List<(List<double[]> C, double[] In)> { PieceGlass(h, p, kind) };
            if (p.Mirror)
            {
                var cx = h.CopyX(Math.Min(p.Copy, h.Copies - 1));
                for (int k = 0, m = sets.Count; k < m; k++)
                    sets.Add(Mirrored(sets[k], cx));
            }
            if (p.Pair && h.Copies == 2)
                for (int k = 0, m = sets.Count; k < m; k++)
                    sets.Add(Mirrored(sets[k], 0));
            foreach (var (cs, inward) in sets)
                if (PieceWindow(d, cs, inward, true).Q is { } q)
                    o.Add(q);
        }
        o.AddRange(GlassWays(d)); // (the rooms' glass walls and canopies: DesignRoomGlass.cs)
        return o;

        static (List<double[]>, double[]) Mirrored((List<double[]> C, double[] In) a, double cx) =>
            ([.. a.C.Select(c => new[] { 2 * cx - c[0], c[1], c[2] })], [-a.In[0], a.In[1], a.In[2]]);
    }

    /// <summary>
    /// A Window piece's glass's four corners (the box round its glass as shaped, <see cref="DesignWindowPieces.Extent"/>, unless given), round the ring (-x -z, +x -z, +x +z, -x +z), <paramref name="y"/> along its frame's +Y (out of the skin) in its frame's units, and its way in (-Y).
    /// </summary>
    private static (List<double[]> C, double[] In) PieceGlass(HullBody h, Piece p, PieceKind kind, double y = 0, double hx = -1, double hz = -1)
    {
        if (hx < 0)
            (hx, hz) = DesignWindowPieces.Extent(p);
        var w = Where(h, p);
        var across = kind.Footprint is not null ? p.Hole : 1;
        var corners = new List<double[]>();
        foreach (var (sx, sz) in new[] { (-1.0, -1.0), (1, -1), (1, 1), (-1, 1) })
        {
            var c = new double[3];
            for (var k = 0; k < 3; k++)
                c[k] = w.O[k] - w.Y[k] * p.Recess + ((w.X[k] * sx * hx + w.Z[k] * sz * hz) * across + w.Y[k] * y) * p.Size;
            corners.Add(c);
        }
        return (corners, [-w.Y[0], -w.Y[1], -w.Y[2]]);
    }

    /// <summary>The most a window's skin may turn from the wall of the room behind it (degrees) and still be laid straight out of that wall (<see cref="PieceRay"/>).</summary>
    public const double MaxWallRay = 30;

    /// <summary>
    /// The way out a Window piece is laid along onto its skin and cut through it (Karl, 2026-11-28: the hole outside was skewed and shifted
    /// against the frame of the opening inside): straight out of the wall of the room it looks out of, as a hull window is laid, so every
    /// point of its glass, frame and hole sits over the same place on that wall however the skin slopes or tapers under it, and the opening
    /// in the wall (the flat glass's outline on it) frames it exactly. Along its own normal (+Y) when no room's wall is behind it. With it,
    /// the cut's frame: the wall's along and up axes (null when laid along +Y, the piece's own frame then).
    /// </summary>
    public static (double[] Out, double[]? Along, double[]? Up) PieceRay(ShipDesign d, HullBody h, Piece p, PieceKind kind)
    {
        var w = Where(h, p);
        var (cs, inward) = PieceGlass(h, p, kind);
        if (PieceWindow(d, cs, inward, true).Q is not { } q)
            return (w.Y, null, null);
        int n = (int)q[6], up = d.Stacked ? 2 : 1, al = n == 0 ? (d.Stacked ? 1 : 2) : 0;
        var o = new double[3];
        o[n] = inward[n] > 0 ? -1 : 1;
        // A skin that slopes far from the wall (Karl, 2026-12-01: a window on a sloped nose cast flat out of the bridge's end wall ran along
        // the skin, not through it; its rim missed the skin past the slope's crease and its frame stood off the hull as a shelf): laid
        // along its own normal then, as a window with no room behind is.
        if (o[0] * w.Y[0] + o[1] * w.Y[1] + o[2] * w.Y[2] < Math.Cos(MaxWallRay * Math.PI / 180))
            return (w.Y, null, null);
        var a = new double[3];
        a[al] = 1;
        var u = new double[3];
        u[n == up ? 2 : up] = 1; // (a ceiling window: its cut laid on the ceiling's across and along)
        return (o, a, u);
    }

    /// <summary>
    /// A Window piece's cut through its skin, in its shape (<see cref="DesignWindowPieces.Outline"/>) scaled by <paramref name="hs"/> (its size
    /// times its hole): in its own frame, or (laid straight out of its room's wall: <see cref="PieceRay"/>) in the wall's, its outline as it
    /// falls on that wall. With the box round the outline's half sides.
    /// </summary>
    public static (Place W, double Hx, double Hz, List<(double U, double V)> Poly) PieceCut(ShipDesign d, HullBody h, Piece p, PieceKind kind, Place w, double hs)
    {
        var outline = DesignWindowPieces.Outline(p);
        var (o, al, up) = PieceRay(d, h, p, kind);
        var poly = new List<(double U, double V)>(outline.Count);
        if (al is null || up is null)
        {
            foreach (var (u, v) in outline)
                poly.Add((u * hs, v * hs));
        }
        else
        {
            foreach (var (u, v) in outline)
            {
                var c = new double[3];
                for (var k = 0; k < 3; k++)
                    c[k] = (w.X[k] * u + w.Z[k] * v) * hs;
                poly.Add((c[0] * al[0] + c[1] * al[1] + c[2] * al[2], c[0] * up[0] + c[1] * up[1] + c[2] * up[2]));
            }
            w = new Place(w.O, al, o, up);
        }
        DesignWindowPieces.Ccw(poly);
        return (w, poly.Max(q => Math.Abs(q.U)), poly.Max(q => Math.Abs(q.V)), poly);
    }

    /// <summary>
    /// A Window piece's sleeve (into <paramref name="m"/>, in the ship's frame): from the inner end of its glazing's reveal on in to the opening its
    /// room's wall has for it (<see cref="PieceWindow"/>), each corner to the wall opening's corner on its side, so the gap between the skin and
    /// the wall is lined, not open onto the hull's insides, and the view out stays clear however the skin slopes. Nothing with no room behind.
    /// </summary>
    public static void WindowSleeve(ShipDesign d, HullBody h, Piece p, PieceKind kind, DesignMesh m)
    {
        var (skin, inward) = PieceGlass(h, p, kind);
        if (PieceWindow(d, skin, inward, true) is not { Q: { } q, Room: { ToHull: false } room })
            return; // (a room lined out to the hull has its wall on the skin: no sleeve stands into it, Karl 2026-11-27)
        var inner = PieceGlass(h, p, kind, -(Math.Max(p.Depth / Math.Max(0.05, p.Size), 0.05) + 0.06)).C; // (where Glazing's well ends)
        var wall = new List<(double, double, double)>();
        foreach (var v in OpeningCorners(d, q, inner))
            wall.Add((v[0], v[1], v[2]));
        var col = DesignMesh.Hex(p.RevealClad ? DesignRecess.RevealColour(room) : PieceKinds.Gun); // (lined with a wall panel when asked: DesignRecess)
        for (var k = 0; k < 4; k++)
        {
            var (a, b) = (inner[k], inner[(k + 1) % 4]);
            m.Quad((a[0], a[1], a[2]), (b[0], b[1], b[2]), wall[(k + 1) % 4], wall[k], col, false);
        }
    }

    /// <summary>
    /// A Window piece laid on its skin (Karl, 2026-11-27: "doesn't match hull shape or room shape"), into <paramref name="m"/> in the ship's
    /// frame: its glass, its frame and its reveal follow the skin wherever it slopes or curves,
    /// each point found along the piece's own way out from its flat place (its glass in its own size and shape, DesignWindowPieces, the frame 15 cm
    /// round it), and the sleeve runs from the reveal's inner end to the opening in the wall of the room behind it. False (nothing drawn) when
    /// no point of it lies on the skin: the flat piece is drawn then.
    /// </summary>
    public static bool PieceWindowLaid(ShipDesign d, HullBody h, Piece p, PieceKind kind, DesignMesh m)
    {
        // Touching another window, it is drawn as its share of the one merged window they make (DesignWindowGroups.cs, Karl 2026-11-30).
        if (WindowGroupOf(d, p) is { } g)
            return LayWindow(d, GroupLay(d, g, p), m);
        var w = Where(h, p);
        var across = kind.Footprint is not null ? p.Hole : 1;
        var (gx, gz) = DesignWindowPieces.Extent(p); // (the box round its glass as shaped: a Round one's circle, not its width and height)
        var (skin, inward) = PieceGlass(h, p, kind);
        if (Glazed(p))
        {
            // Wrapped round its skin's bends (Sean, 2026-12-03: DesignWindowWrap.cs): unrolled over the skin from its middle, and opened
            // into the rooms behind it patch by patch.
            var map = new GlazeView(GlazeChart(h, p), h.CopyX(Math.Min(p.Copy, h.Copies - 1)), h.Y, h.Z);
            if (map.Off(0, 0))
                return false;
            var patches = WrapOpenings(h, p);
            var wl = new WindowLay
            {
                Hull = h, W = w, S = p.Size * across, Ray = w.Y, Wrap = map,
                Recess = p.Recess, Depth = Math.Max(0.05, p.Depth), Proud = 0.12 * p.Size, Double = p.Double, Boxy = p.Shape == "Rect", RevealClad = p.RevealClad,
                Rim = DesignWindowPieces.Outline(p), Outer = DesignWindowPieces.Outline(p, DesignWindowPieces.FrameBand / p.Size),
                U0 = -gx, U1 = gx, V0 = -gz, V1 = gz, Ext = Math.Max(gx * p.Size * across, gz * p.Size * across),
                Patches = [.. patches.Select(o => (o.C, o.U0, o.U1, o.V0, o.V1, o.N, PieceWindow(d, o.C, o.In, true)))],
                Own = [p],
            };
            wl.Opens = wl.Patches.Select(q => q.Opens).FirstOrDefault(q => q.Q is not null && q.Room is { ToHull: true }, wl.Patches.Select(q => q.Opens).FirstOrDefault(q => q.Q is not null));
            return LayWindow(d, wl, m);
        }
        var lay = new WindowLay
        {
            Hull = h, W = w, S = p.Size * across, Ray = PieceRay(d, h, p, kind).Out, // (straight out of the room's wall, so the glass sits square in the wall's opening)
            Recess = p.Recess, Depth = Math.Max(0.05, p.Depth), Proud = 0.12 * p.Size, Double = p.Double, Boxy = p.Shape == "Rect", RevealClad = p.RevealClad,
            Rim = DesignWindowPieces.Outline(p), Outer = DesignWindowPieces.Outline(p, DesignWindowPieces.FrameBand / p.Size),
            U0 = -gx, U1 = gx, V0 = -gz, V1 = gz, Ext = Math.Max(gx * p.Size * across, gz * p.Size * across),
            Opens = PieceWindow(d, skin, inward, true),
            Inner = PieceGlass(h, p, kind, -(Math.Max(p.Depth / Math.Max(0.05, p.Size), 0.05) + 0.06)).C,
            Own = [p],
        };
        return LayWindow(d, lay, m);
    }

    /// <summary>
    /// What <see cref="LayWindow"/> lays: a window's flat place (<see cref="W"/>, its outline in X and Z at <see cref="S"/> metres a unit), the
    /// way it is laid out onto the skin, its glass's rim and its frame's (paired point for point), the box round the rim, the opening in the
    /// wall of the room behind it and the corners of its well's inner end; and (a window merged with others) which parts of it are its own.
    /// </summary>
    internal sealed class WindowLay
    {
        public (double U, double V)[] Mids = []; // (a merged one: its members' middles, for each one's share)
        public WindowLaid Laid = new(); // (shared by every share of one merged panel: the skin under it, found once)
        public WindowLay Copy() => (WindowLay)MemberwiseClone();
        public HullBody? Hull;
        public Place W;
        public double S = 1, Recess, Depth, Proud, Ext, Reach = 0.8;
        public double[] Ray = [];
        public double[]? Along, Up; // (the cut's frame when laid straight out of a room's wall: PieceRay)
        public bool Double, Boxy, RevealClad;
        public List<(double U, double V)> Rim = [], Outer = [];
        public double U0, U1, V0, V1;
        public (double[]? Q, double T, Room? Room) Opens;
        public List<double[]> Inner = [], Corners = []; // (its well's inner end and (a merged one) its glass's box at the skin: -x -z, +x -z, +x +z, -x +z)
        public Func<double, double, bool>? Mine; // (null: all of it)
        public GlazeView? Wrap; // (glazed into its skin: DesignWindowGlaze.cs; its Ray and Laid's distances then unused)
        public List<(List<double[]> C, double U0, double U1, double V0, double V1, double[] N, (double[]? Q, double T, Room? Room) Opens)>? Patches; // (a wrapped one's patches, metres in its flat place)
        public bool Owns(double u, double v) => Mine is null || Mine(u, v);
        public Piece[] Own = []; // (its pieces: a merged one's members; other windows' openings are kept clear of its reveal plate)
    }

    /// <summary>A window's skin grid (<see cref="LayWindow"/>): its rings' and its frame's distances out to the skin, once found.</summary>
    internal sealed class WindowLaid
    {
        public double[]? Grid, OutT;
        public int Rings;
        public bool Any;
    }

    /// <summary>
    /// The skin's place along a window's way out through a point of its flat place (lu, lv in its frame's units): metres from the flat
    /// place, the crossing nearest it within its reach; NaN where the skin isn't within reach.
    /// </summary>
    private static double LaySkin(HullBody h, WindowLay l, double lu, double lv)
    {
        const double step = 0.02;
        var (w, ray, reach) = (l.W, l.Ray, l.Reach);
        var o = new double[3];
        for (var k = 0; k < 3; k++)
            o[k] = w.O[k] + w.X[k] * lu * l.S + w.Z[k] * lv * l.S;
        bool In(double t) => h.Depth(o[0] + ray[0] * t, o[1] + ray[1] * t, o[2] + ray[2] * t) > 0;
        if (reach > 0.8)
        {
            // (a merged window's longer reach: out from the flat place both ways at once, so the nearest crossing ends the search)
            bool pos = In(0), neg = pos;
            for (var s = 0.0; s < reach; s += step)
            {
                bool np = In(s + step), nn = In(-s - step);
                double lo = double.NaN, hi = 0;
                if (pos && !np) (lo, hi) = (s, s + step);
                else if (nn && !neg) (lo, hi) = (-s - step, -s);
                if (!double.IsNaN(lo))
                {
                    for (var it = 0; it < 10; it++)
                    {
                        var mid = (lo + hi) / 2;
                        if (In(mid)) lo = mid; else hi = mid;
                    }
                    return hi;
                }
                (pos, neg) = (np, nn);
            }
            return double.NaN;
        }
        var best = double.NaN;
        var was = In(-reach);
        for (var t = -reach; t < reach; t += step)
        {
            var next = In(t + step);
            if (was && !next && (double.IsNaN(best) || Math.Abs(t) < Math.Abs(best)))
            {
                double lo = t, hi = t + step;
                for (var it = 0; it < 10; it++)
                {
                    var mid = (lo + hi) / 2;
                    if (In(mid)) lo = mid; else hi = mid;
                }
                best = hi;
            }
            was = next;
        }
        return best;
    }

    /// <summary>
    /// Other hull windows near a window's reveal plate (<see cref="LayWindow"/>): each one's flat place, its glass's outline (frame units,
    /// grown 2 cm), its size, its box's half sides in metres grown by a plate's 6 cm, and whether its own plate covers that box where a
    /// plate laid earlier in id order leaves it; mirror twins as well, but none of the window's own pieces or (merged) their twins.
    /// </summary>
    private static List<(Place W, List<(double U, double V)> Rim, double Size, double Hu, double Hv, bool Covers)> PlateOthers(ShipDesign d, WindowLay l)
    {
        var o = new List<(Place, List<(double U, double V)>, double, double, double, bool)>();
        var me = l.Own.Length == 0 ? int.MaxValue : l.Own.Min(q => q.Id);
        foreach (var (q, h, wq, twin, own) in PlateNear(d, l.W, PlateReach(l.U0, l.U1, l.V0, l.V1, l.S), l.Own, l.Wrap is not null))
        {
            var (gx, gz) = DesignWindowPieces.Extent(q);
            // (only a shaped window into a room lined out to the hull lays a plate of its own (a wrapped one's off its flat place); of two
            // that do, the earlier id's covers where their boxes meet; its own twin's plate is its own mirrored, so neither leaves it)
            var covers = !own && q.Shape != "Rect" && !q.Wrap && q.Id < me && PieceKinds.Find(q.Kind) is { } kind && PlateRoom(d, h, q, kind, twin);
            o.Add((wq, DesignWindowPieces.Outline(q, 0.02 / q.Size), q.Size, gx * q.Size + 0.06, gz * q.Size + 0.06, covers));
        }
        return o;
    }

    private static double PlateReach(double u0, double u1, double v0, double v1, double s) =>
        Math.Max(Math.Max(Math.Abs(u0), Math.Abs(u1)), Math.Max(Math.Abs(v0), Math.Abs(v1))) * s + 0.5;

    /// <summary>
    /// Hull windows whose boxes could reach a window's plate (<paramref name="reach"/> metres round <paramref name="w"/>'s middle), with their
    /// mirror twins: none of <paramref name="own"/>, nor their twins unless <paramref name="ownTwins"/> (a wrapped window, which never
    /// merges with its twin).
    /// </summary>
    private static IEnumerable<(Piece Q, HullBody H, Place W, bool Twin, bool Own)> PlateNear(ShipDesign d, Place w, double reach, Piece[] own, bool ownTwins)
    {
        foreach (var q in d.Pieces)
        {
            if (!DesignWindowPieces.Is(q) || d.Hull(q.Hull) is not { } h)
                continue;
            var mine = Array.IndexOf(own, q) >= 0;
            if (mine && !(ownTwins && q.Mirror))
                continue;
            var (gx, gz) = DesignWindowPieces.Extent(q);
            var r = reach + Math.Max(gx, gz) * q.Size + 0.06;
            var wq = Where(h, q);
            if (!mine && Near(wq))
                yield return (q, h, wq, false, false);
            if (q.Mirror && MirrorPlace(wq, h.CopyX(Math.Min(q.Copy, h.Copies - 1))) is var tw && Near(tw))
                yield return (q, h, tw, true, mine);

            bool Near(Place p)
            {
                double dx = p.O[0] - w.O[0], dy = p.O[1] - w.O[1], dz = p.O[2] - w.O[2];
                return dx * dx + dy * dy + dz * dz < r * r;
            }
        }
    }

    /// <summary>Whether a window (or its twin) opens into a room lined out to the hull, so lays a reveal plate if shaped.</summary>
    private static bool PlateRoom(ShipDesign d, HullBody h, Piece q, PieceKind kind, bool twin)
    {
        var (cs, inward) = PieceGlass(h, q, kind);
        if (twin)
        {
            var cx = h.CopyX(Math.Min(q.Copy, h.Copies - 1));
            (cs, inward) = ([.. cs.Select(c => new[] { 2 * cx - c[0], c[1], c[2] })], [-inward[0], inward[1], inward[2]]);
        }
        return PieceWindow(d, cs, inward, true) is { Q: not null, Room.ToHull: true };
    }

    /// <summary>
    /// The windows a hull window's reveal plate is cut round (<see cref="PlateOthers"/>), for its mesh's key: moving one beside it changes
    /// its plate. Empty for any other piece.
    /// </summary>
    public static string PlateKey(ShipDesign d, Piece p)
    {
        if (!DesignWindowPieces.Is(p) || d.Hull(p.Hull) is not { } h)
            return "";
        var (gx, gz) = DesignWindowPieces.Extent(p);
        var sb = new System.Text.StringBuilder();
        // (a merged window's members reach no further than its whole box; its own key already holds them: WindowGroupKey)
        var own = WindowGroupOf(d, p) is { } g ? [.. g.Select(m => m.P).Distinct()] : new[] { p };
        var reach = PlateReach(-gx, gx, -gz, gz, p.Size) + (own.Length > 1 ? own.Max(m => Math.Max(DesignWindowPieces.Extent(m).Hx, DesignWindowPieces.Extent(m).Hz) * m.Size) * 2 : 0);
        foreach (var (q, _, _, twin, _) in PlateNear(d, Where(h, p), reach, own, p.Wrap))
            sb.Append("|pl").Append(q.Id).Append(twin ? "~" : "").Append(q.ToJson().ToJsonString());
        return sb.ToString();
    }

    /// <summary>
    /// A cell of a window's reveal plate (corners in its own parameters, <paramref name="at"/> placing one) cut round each of
    /// <see cref="PlateOthers"/> it lies over (within 0.5 m of its plane): the parts outside its glass (or, where its plate covers, its box)
    /// handed to <paramref name="keep"/>, each a convex polygon in the cell's winding.
    /// </summary>
    private static void PlateCut(List<(Place W, List<(double U, double V)> Rim, double Size, double Hu, double Hv, bool Covers)> others,
        (int Al, double Lo, double Hi)? span, List<(double A, double B)> cell, Func<(double A, double B), (double, double, double)> at, Action<List<(double A, double B)>> keep)
    {
        if (span is { } sp)
        {
            // (first cut to its room's length, the part inside kept)
            double Along((double A, double B) q) { var (x, y, z) = at(q); return sp.Al == 1 ? y : z; }
            cell = Half(Half(cell, q => Along(q) - sp.Lo), q => sp.Hi - Along(q));
            if (cell.Count < 3)
                return;
        }
        var polys = new List<List<(double A, double B)>> { cell };
        foreach (var (p, rim, size, hu, hv, covers) in others)
        {
            (double U, double V, double Y) Uv((double A, double B) q)
            {
                var (x, y, z) = at(q);
                double ex = x - p.O[0], ey = y - p.O[1], ez = z - p.O[2];
                return (ex * p.X[0] + ey * p.X[1] + ez * p.X[2], ex * p.Z[0] + ey * p.Z[1] + ez * p.Z[2], ex * p.Y[0] + ey * p.Y[1] + ez * p.Y[2]);
            }
            // (only a cell some corner of which is in its box and near its plane)
            var touches = false;
            foreach (var q in cell)
            {
                var (u, v, y) = Uv(q);
                touches |= Math.Abs(y) < 0.5 && Math.Abs(u) < hu && Math.Abs(v) < hv;
            }
            if (!touches)
            {
                var (mu, mv, my) = Uv(((cell[0].A + cell[2].A) / 2, (cell[0].B + cell[2].B) / 2));
                touches = Math.Abs(my) < 0.5 && Math.Abs(mu) < hu + 0.1 && Math.Abs(mv) < hv + 0.1;
            }
            if (!touches)
                continue;
            List<(double U, double V)> region = covers ? [(-hu, -hv), (hu, -hv), (hu, hv), (-hu, hv)] : [.. rim.Select(r => (r.U * size, r.V * size))];
            var next = new List<List<(double A, double B)>>();
            foreach (var poly in polys)
            {
                var rest = poly;
                for (var e = 0; e < region.Count && rest.Count >= 3; e++)
                {
                    var (ra, rb) = (region[e], region[(e + 1) % region.Count]);
                    double F((double A, double B) q) { var (u, v, _) = Uv(q); return (rb.U - ra.U) * (v - ra.V) - (rb.V - ra.V) * (u - ra.U); }
                    var fs = rest.Select(F).ToArray();
                    List<(double A, double B)> outside = [], inside = [];
                    for (var i = 0; i < rest.Count; i++)
                    {
                        var j = (i + 1) % rest.Count;
                        (fs[i] < 0 ? outside : inside).Add(rest[i]);
                        if (fs[i] < 0 != fs[j] < 0)
                        {
                            var t = fs[i] / (fs[i] - fs[j]);
                            var c = (rest[i].A + (rest[j].A - rest[i].A) * t, rest[i].B + (rest[j].B - rest[i].B) * t);
                            outside.Add(c);
                            inside.Add(c);
                        }
                    }
                    if (outside.Count >= 3)
                        next.Add(outside);
                    rest = inside;
                }
            }
            polys = next;
            if (polys.Count == 0)
                return;
        }
        foreach (var poly in polys)
            keep(poly);

        // The part of a convex polygon where f is not below nought.
        static List<(double A, double B)> Half(List<(double A, double B)> poly, Func<(double A, double B), double> f)
        {
            var o = new List<(double A, double B)>(poly.Count + 1);
            for (var i = 0; i < poly.Count; i++)
            {
                var j = (i + 1) % poly.Count;
                double fi = f(poly[i]), fj = f(poly[j]);
                if (fi >= 0)
                    o.Add(poly[i]);
                if (fi >= 0 != fj >= 0)
                {
                    var t = fi / (fi - fj);
                    o.Add((poly[i].A + (poly[j].A - poly[i].A) * t, poly[i].B + (poly[j].B - poly[i].B) * t));
                }
            }
            return o;
        }
    }

    /// <summary>
    /// Whether a point of a window's reveal plate is to be left out for one of <see cref="PlateOthers"/> (within 0.5 m of its plane): over
    /// its glass, or in its box where its own plate covers. <paramref name="any"/>: whether it lies in any of their boxes at all.
    /// </summary>
    private static bool PlateOver(List<(Place W, List<(double U, double V)> Rim, double Size, double Hu, double Hv, bool Covers)> others, double x, double y, double z, bool any = false)
    {
        foreach (var (p, rim, size, hu, hv, covers) in others)
        {
            double ex = x - p.O[0], ey = y - p.O[1], ez = z - p.O[2];
            if (Math.Abs(ex * p.Y[0] + ey * p.Y[1] + ez * p.Y[2]) >= 0.5)
                continue;
            double u = ex * p.X[0] + ey * p.X[1] + ez * p.X[2], v = ex * p.Z[0] + ey * p.Z[1] + ez * p.Z[2];
            if (Math.Abs(u) >= hu || Math.Abs(v) >= hv)
                continue;
            if (any || covers || DesignWindowPieces.Inside(rim, u / size, v / size))
                return true;
        }
        return false;
    }

    /// <summary>
    /// A window laid on its skin (<see cref="PieceWindowLaid"/>; a merged one, <see cref="GroupLay"/>): its panes, reveal, frame and the
    /// lining on in to its room's wall, into <paramref name="m"/> in the ship's frame. False (nothing drawn) when no point of it lies on the skin.
    /// </summary>
    private static bool LayWindow(ShipDesign d, WindowLay l, DesignMesh m)
    {
        var h = l.Hull ?? throw new InvalidOperationException("a window lay needs its body");
        var w = l.W;
        var ray = l.Ray;
        double S = l.S;
        var rim = l.Rim;
        var outer = l.Outer;
        var wrap = l.Wrap;
        double Skin(double lu, double lv) => wrap is not null ? 0 : LaySkin(h, l, lu, lv);
        // The glass as rings from its middle out to its rim (ring 0 the middle), each point laid on the skin.
        var rings = Math.Clamp((int)Math.Ceiling(l.Ext / 0.1) + 1, 2, 30);
        double Lu(int j, int k) => rim[k].U * j / (rings - 1);
        double Lv(int j, int k) => rim[k].V * j / (rings - 1);
        // A point the skin missed (a corner over an edge) takes the middle's place.
        double Fill(double t, double near) => double.IsNaN(t) ? near : t;
        var laid = l.Laid;
        if (laid.Grid is null)
        {
            var g0 = new double[rings * rim.Count];
            var any = false;
            for (var j = 0; j < rings; j++)
                for (var k = 0; k < rim.Count; k++)
                {
                    var t = j == 0 && k > 0 ? g0[0] : Skin(Lu(j, k), Lv(j, k));
                    any |= !double.IsNaN(t);
                    g0[j * rim.Count + k] = t;
                }
            var c0 = double.IsNaN(g0[0]) ? 0 : g0[0];
            for (var k = 0; k < g0.Length; k++)
                g0[k] = Fill(g0[k], c0);
            (laid.Grid, laid.Any, laid.Rings) = (g0, any, rings);
        }
        if (!laid.Any)
            return false;
        var grid = laid.Grid;
        (double, double, double) At(double lu, double lv, double t)
        {
            if (wrap is not null)
            {
                // (on the skin unrolled from its middle, t out along the skin's own normal there)
                var (sp, sn) = wrap.At(lu * S, lv * S);
                var o = t - l.Recess;
                return (sp[0] + sn[0] * o, sp[1] + sn[1] * o, sp[2] + sn[2] * o);
            }
            var v = new double[3];
            for (var k = 0; k < 3; k++)
                v[k] = w.O[k] + w.X[k] * lu * S + w.Z[k] * lv * S + ray[k] * t - w.Y[k] * l.Recess;
            return (v[0], v[1], v[2]);
        }
        // A wrapped window's patch over a point of its flat place (frame units): the one whose box holds it, else the nearest.
        int PatchAt(double lu, double lv)
        {
            var ps = l.Patches!;
            double mu = lu * S, mv = lv * S, bestD = double.MaxValue;
            var best = 0;
            for (var i = 0; i < ps.Count; i++)
            {
                var dd = Math.Max(Math.Max(ps[i].U0 - mu, mu - ps[i].U1), Math.Max(ps[i].V0 - mv, mv - ps[i].V1));
                if (dd < bestD)
                    (bestD, best) = (dd, i);
            }
            return best;
        }
        // Closed at its well's inner end there: no room behind (a wrapped one: none behind that patch).
        bool Shut(double lu, double lv) => l.Patches is { Count: > 0 } pp ? pp[PatchAt(lu, lv)].Opens.Q is null : l.Opens.Q is null;
        (double, double, double) G(int j, int k, double back) => At(Lu(j, k), Lv(j, k), grid[j * rim.Count + k] - back);
        bool Seg(int k, int k1) => l.Owns((rim[k].U + rim[k1].U) / 2, (rim[k].V + rim[k1].V) / 2);
        var glass = DesignMesh.Hex(PieceKinds.Glow);
        var gun = DesignMesh.Hex(PieceKinds.Gun);
        var armour = DesignMesh.Hex(PieceKinds.Armour);
        var depth = l.Depth;
        // A wrapped window's pane (or plate) on a fine square grid over its flat outline (DesignWindowWrap.cs, Sean 2026-12-03): rings round
        // its middle crossed its skin's creases at a slant, so each crease showed as a sawtooth of flat triangles.
        void WrapFill(double back, (byte, byte, byte) col, Func<double, double, bool> keep)
        {
            var rm = rim.Select(q => (q.U * S, q.V * S)).ToList();
            double u0 = rm.Min(q => q.Item1), u1 = rm.Max(q => q.Item1), v0 = rm.Min(q => q.Item2), v1 = rm.Max(q => q.Item2);
            int nu = Math.Clamp((int)Math.Ceiling((u1 - u0) / WrapGlassCell), 1, 400), nv = Math.Clamp((int)Math.Ceiling((v1 - v0) / WrapGlassCell), 1, 400);
            double du = (u1 - u0) / nu, dv = (v1 - v0) / nv;
            for (var a = 0; a < nu; a++)
                for (var b = 0; b < nv; b++)
                {
                    double cu0 = u0 + a * du, cv0 = v0 + b * dv;
                    if (!keep((cu0 + du / 2) / S, (cv0 + dv / 2) / S) || wrap!.Off(cu0 + du / 2, cv0 + dv / 2))
                        continue; // (past the skin's edge the window ends: nothing is laid in the air)
                    var cell = ClipBox(rm, cu0, cu0 + du, cv0, cv0 + dv);
                    if (cell.Count < 3)
                        continue;
                    var p0 = At(cell[0].U / S, cell[0].V / S, -back);
                    for (var i = 1; i < cell.Count - 1; i++)
                        m.Tri(p0, At(cell[i].U / S, cell[i].V / S, -back), At(cell[i + 1].U / S, cell[i + 1].V / S, -back), col, false);
                }
        }
        void Pane(double back) => m.Pane(() =>
        {
            if (wrap is not null)
            {
                WrapFill(back, glass, (_, _) => true);
                return;
            }
            for (var k = 0; k < rim.Count; k++)
            {
                var k1 = (k + 1) % rim.Count;
                if (l.Owns((rim[k].U + rim[k1].U) / (3 * (rings - 1)), (rim[k].V + rim[k1].V) / (3 * (rings - 1))))
                    m.Tri(G(0, 0, back), G(1, k, back), G(1, k1, back), glass, false);
                for (var j = 1; j < rings - 1; j++)
                    if (l.Owns((rim[k].U + rim[k1].U) * (j + 0.5) / (2 * (rings - 1)), (rim[k].V + rim[k1].V) * (j + 0.5) / (2 * (rings - 1))))
                        m.Quad(G(j, k, back), G(j + 1, k, back), G(j + 1, k1, back), G(j, k1, back), glass, false);
            }
        });
        // Glazed into its skin (DesignWindowGlaze.cs): its panes, reveal, plate and frame by one clip of each face.
        if (wrap is not null)
            LayGlazed(l, wrap, m, Shut);
        else
        {
            if (l.Double)
                Pane(0.02);
            Pane(depth);
        }
        var rimT = new double[rim.Count];
        for (var k = 0; k < rim.Count; k++)
            rimT[k] = grid[(rings - 1) * rim.Count + k];
        // The reveal from the skin in to just past the inner pane, round the glass's rim (each rim point's own skin).
        var well = depth + 0.06;
        for (var k = 0; k < rim.Count && wrap is null; k++)
        {
            var k1 = (k + 1) % rim.Count;
            if (Seg(k, k1))
                m.Quad(At(rim[k].U, rim[k].V, rimT[k] + 0.02), At(rim[k1].U, rim[k1].V, rimT[k1] + 0.02),
                    At(rim[k1].U, rim[k1].V, rimT[k1] - well), At(rim[k].U, rim[k].V, rimT[k] - well), gun, false);
        }
        // No room behind it: a plate closes the reveal's inner end, so the glass is seen against it, not as a black well onto the hull's
        // unlit insides (Karl's game shot, 2026-11-30: no glass to be seen, only a dark hole).
        if (wrap is null && l.Opens.Q is null)
        {
            var plate = DesignMesh.Hex(DesignRecess.RevealColour(null));
            if (wrap is not null)
                WrapFill(well, plate, Shut);
            for (var k = 0; k < rim.Count && wrap is null; k++)
            {
                var k1 = (k + 1) % rim.Count;
                double cu = (rim[k].U + rim[k1].U) / (3 * (rings - 1)), cv = (rim[k].V + rim[k1].V) / (3 * (rings - 1));
                if (l.Owns(cu, cv) && Shut(cu, cv))
                    m.Tri(G(0, 0, well), G(1, k, well), G(1, k1, well), plate, false);
                for (var j = 1; j < rings - 1; j++)
                    if (l.Owns((rim[k].U + rim[k1].U) * (j + 0.5) / (2 * (rings - 1)), (rim[k].V + rim[k1].V) * (j + 0.5) / (2 * (rings - 1)))
                        && Shut((rim[k].U + rim[k1].U) * (j + 0.5) / (2 * (rings - 1)), (rim[k].V + rim[k1].V) * (j + 0.5) / (2 * (rings - 1))))
                        m.Quad(G(j, k, well), G(j + 1, k, well), G(j + 1, k1, well), G(j, k1, well), plate, false);
            }
        }
        // The frame: a band laid on the skin from the glass's rim out to the frame's, standing 12 cm proud of it along the way out
        // (as PieceKinds.WindowFrame's armour), its outer edge closed down to the skin.
        if (laid.OutT is null)
        {
            var o0 = new double[outer.Count];
            for (var k = 0; k < outer.Count; k++)
                o0[k] = Fill(Skin(outer[k].U, outer[k].V), rimT[k]);
            laid.OutT = o0;
        }
        var outT = laid.OutT;
        for (var k = 0; k < rim.Count && wrap is null; k++)
        {
            var k1 = (k + 1) % rim.Count;
            if (!Seg(k, k1))
                continue;
            double li = l.Proud, a0 = rimT[k], a1 = rimT[k1], b0 = outT[k], b1 = outT[k1];
            if (wrap is not null)
            {
                // (wrapped: each segment in short pieces, along and across its band, so the frame rounds a crease with the glass)
                double su = (rim[k1].U - rim[k].U) * S, sv = (rim[k1].V - rim[k].V) * S;
                var n = Math.Clamp((int)Math.Ceiling(Math.Sqrt(su * su + sv * sv) / WrapGlassCell), 1, 16);
                const int across = 4;
                (double, double) Rp(double f) => (rim[k].U + (rim[k1].U - rim[k].U) * f, rim[k].V + (rim[k1].V - rim[k].V) * f);
                (double, double) Op(double f) => (outer[k].U + (outer[k1].U - outer[k].U) * f, outer[k].V + (outer[k1].V - outer[k].V) * f);
                (double, double, double) Band(double f, double g, double t)
                {
                    var (ru, rv) = Rp(f);
                    var (ou, ov) = Op(f);
                    return At(ru + (ou - ru) * g, rv + (ov - rv) * g, t);
                }
                // (none of it past the skin's edge or where the skin runs edge-on: there the rim and its band are pulled in onto the edge, and
                // their pieces piled up in combs, Sean 2026-12-04; the band ends there with an end wall)
                bool Off(double f, double g)
                {
                    var (ru, rv) = Rp(f);
                    var (ou, ov) = Op(f);
                    return wrap.Off((ru + (ou - ru) * g) * S, (rv + (ov - rv) * g) * S);
                }
                var prev = across; // (how far across the last piece reached: where two pieces end at different widths, a side wall between)
                for (var e = 0; e < n; e++)
                {
                    double f0 = (double)e / n, f1 = (double)(e + 1) / n, fm = (f0 + f1) / 2;
                    var last = across;
                    for (var c = 0; c < across; c++)
                    {
                        double g0 = (double)c / across, g1 = (double)(c + 1) / across;
                        if (Off(fm, (g0 + g1) / 2) || Off(f0, g1) || Off(f1, g1))
                        {
                            last = c;
                            break;
                        }
                        m.Quad(Band(f0, g0, li), Band(f1, g0, li), Band(f1, g1, li), Band(f0, g1, li), armour, false);
                    }
                    if (e > 0 && last != prev)
                    {
                        double ga = (double)Math.Min(last, prev) / across, gb = (double)Math.Max(last, prev) / across;
                        var fwd = last < prev; // (the face looks toward the shorter piece)
                        var (p0, p1) = fwd ? (Band(f0, ga, li), Band(f0, gb, li)) : (Band(f0, gb, li), Band(f0, ga, li));
                        var (q1, q0) = fwd ? (Band(f0, gb, -0.02), Band(f0, ga, -0.02)) : (Band(f0, ga, -0.02), Band(f0, gb, -0.02));
                        m.Quad(p0, p1, q1, q0, armour, false);
                    }
                    prev = last;
                    if (last == 0)
                        continue;
                    var gl = (double)last / across;
                    m.Quad(Band(f0, gl, li), Band(f1, gl, li), Band(f1, gl, -0.02), Band(f0, gl, -0.02), armour, false);
                    m.Quad(Band(f1, 0, li), Band(f0, 0, li), Band(f0, 0, 0.02), Band(f1, 0, 0.02), armour, false);
                }
                continue;
            }
            m.Quad(At(rim[k].U, rim[k].V, a0 + li), At(rim[k1].U, rim[k1].V, a1 + li), At(outer[k1].U, outer[k1].V, b1 + li), At(outer[k].U, outer[k].V, b0 + li), armour, false);
            m.Quad(At(outer[k].U, outer[k].V, b0 + li), At(outer[k1].U, outer[k1].V, b1 + li), At(outer[k1].U, outer[k1].V, b1 - 0.02), At(outer[k].U, outer[k].V, b0 - 0.02), armour, false);
            m.Quad(At(rim[k1].U, rim[k1].V, a1 + li), At(rim[k].U, rim[k].V, a0 + li), At(rim[k].U, rim[k].V, a0 + 0.02), At(rim[k1].U, rim[k1].V, a1 + 0.02), armour, false);
        }
        // The sleeve: from the reveal's inner end on in to the room wall's opening (its four corners there, each rim point placed between
        // them as it is round the glass), lining the gap between the skin and the wall. None into a room lined out to the hull.
        var opens = l.Opens;
        if (opens is { Q: not null, Room.ToHull: true } && !l.Boxy)
        {
            // A shaped window into a room lined out to the hull: the lining's opening is the box round the glass (a doorway's form), so a
            // plate closes the reveal's inner end out to that box, or the bare skin showed in its corners (2026-11-29, --gaps).
            var col = DesignMesh.Hex(l.RevealClad ? DesignRecess.RevealColour(opens.Room!) : PieceKinds.Gun);
            double bu0 = l.U0 - 0.06 / S, bu1 = l.U1 + 0.06 / S, bv0 = l.V0 - 0.06 / S, bv1 = l.V1 + 0.06 / S;
            // Laid in small cells, and a cell over another window's opening left out (Sean, 2026-12-04: on the Grafter S two cockpit
            // windows side by side each had their plate out to its box across the other's glass, a full-size panel over the window seen
            // from in the room); a narrow gap between two openings keeps only the small cells that close it.
            var others = PlateOthers(d, l);
            // (and kept to its room's length: a window running on past the room's end wall had its plate on over the next room's lining,
            // a bright panel round its glass seen from there: Sean's Grafter S, the Cabin's front window seen from the Bridge)
            int al = d.Stacked ? 1 : 2;
            (int Al, double Lo, double Hi)? span = l.Wrap is null && Outer(d, opens.Room!) is var ob ? (al, ob[2 * al], ob[2 * al + 1]) : null;
            for (var k = 0; k < rim.Count; k++)
            {
                var k1 = (k + 1) % rim.Count;
                if (!Seg(k, k1))
                    continue;
                (double, double) Box((double U, double V) r) { var f = 1 / Math.Max(r.U > 0 ? r.U / bu1 : r.U / bu0, r.V > 0 ? r.V / bv1 : r.V / bv0); return (r.U * f, r.V * f); }
                var (o0, o1) = (Box(rim[k]), Box(rim[k1]));
                // (a segment whose plate meets no other window's box is laid whole: tested at nine points over it)
                var meets = false;
                for (var i = 0; i < 9 && (others.Count > 0 || span is not null) && !meets; i++)
                {
                    double ta = i % 3 * 0.5, tb = i / 3 * 0.5;
                    var (pu, pv) = (rim[k].U + (rim[k1].U - rim[k].U) * ta, rim[k].V + (rim[k1].V - rim[k].V) * ta);
                    var (qu, qv) = (o0.Item1 + (o1.Item1 - o0.Item1) * ta, o0.Item2 + (o1.Item2 - o0.Item2) * ta);
                    var (sx, sy, sz) = At(pu + (qu - pu) * tb, pv + (qv - pv) * tb, rimT[k] + (rimT[k1] - rimT[k]) * ta - well);
                    var sa = al == 1 ? sy : sz;
                    meets = PlateOver(others, sx, sy, sz, true) || span is { } sp && (sa < sp.Lo || sa > sp.Hi);
                }
                if (!meets)
                {
                    m.Quad(At(rim[k].U, rim[k].V, rimT[k] - well), At(o0.Item1, o0.Item2, rimT[k] - well), At(o1.Item1, o1.Item2, rimT[k1] - well), At(rim[k1].U, rim[k1].V, rimT[k1] - well), col, false);
                    continue;
                }
                // (a cell at (a along the rim's segment, b out from the rim to the box), 5 cm or so a side)
                (double U, double V, double T) P(double a, double b) =>
                    (rim[k].U + (rim[k1].U - rim[k].U) * a + ((o0.Item1 - rim[k].U) * (1 - a) + (o1.Item1 - rim[k1].U) * a) * b,
                     rim[k].V + (rim[k1].V - rim[k].V) * a + ((o0.Item2 - rim[k].V) * (1 - a) + (o1.Item2 - rim[k1].V) * a) * b,
                     rimT[k] + (rimT[k1] - rimT[k]) * a - well);
                double Len(double u0, double v0, double u1, double v1) => Math.Sqrt((u1 - u0) * (u1 - u0) + (v1 - v0) * (v1 - v0)) * S;
                var na = Math.Clamp((int)Math.Ceiling(Len(rim[k].U, rim[k].V, rim[k1].U, rim[k1].V) / 0.05), 1, 8);
                var nb = Math.Clamp((int)Math.Ceiling(Math.Max(Len(rim[k].U, rim[k].V, o0.Item1, o0.Item2), Len(rim[k1].U, rim[k1].V, o1.Item1, o1.Item2)) / 0.05), 1, 40);
                (double, double, double) Pt((double A, double B) q) { var r = P(q.A, q.B); return At(r.U, r.V, r.T); }
                for (var ia = 0; ia < na; ia++)
                    for (var ib = 0; ib < nb; ib++)
                    {
                        double a0 = (double)ia / na, a1 = (double)(ia + 1) / na, b0 = (double)ib / nb, b1 = (double)(ib + 1) / nb;
                        // Each cell cut along the other windows' glass (or, where theirs covers, their boxes), the part outside kept, so the
                        // plate's edge follows the glass's rather than stepping round it cell by cell.
                        PlateCut(others, span, [(a0, b0), (a0, b1), (a1, b1), (a1, b0)], Pt, poly =>
                        {
                            var p0 = Pt(poly[0]);
                            for (var i = 1; i + 1 < poly.Count; i++)
                                m.Tri(p0, Pt(poly[i]), Pt(poly[i + 1]), col, false);
                        });
                    }
            }
        }
        if (l.Patches is { Count: > 0 } wps)
        {
            // Wrapped: each rim segment lined in to the opening of the patch it lies over (each patch's corners carried in along its normal
            // to its well's inner end, then onto its wall as a flat window's are).
            var walls = new double[wps.Count][][];
            for (var i = 0; i < wps.Count; i++)
            {
                if (wps[i].Opens is not { Q: { } pq, Room.ToHull: false })
                    continue;
                var inner = wps[i].C.Select(c => new[] { c[0] - wps[i].N[0] * well, c[1] - wps[i].N[1] * well, c[2] - wps[i].N[2] * well }).ToList();
                walls[i] = OpeningCorners(d, pq, inner);
            }
            for (var k = 0; k < rim.Count; k++)
            {
                var k1 = (k + 1) % rim.Count;
                if (!Seg(k, k1))
                    continue;
                var i = PatchAt((rim[k].U + rim[k1].U) / 2, (rim[k].V + rim[k1].V) / 2);
                if (walls[i] is not { } wall)
                    continue;
                var pt = wps[i];
                (double, double, double) OnPatch(double u, double v)
                {
                    double a = Math.Clamp((u * S - pt.U0) / Math.Max(1e-6, pt.U1 - pt.U0), 0, 1), b = Math.Clamp((v * S - pt.V0) / Math.Max(1e-6, pt.V1 - pt.V0), 0, 1);
                    var o = new double[3];
                    for (var c = 0; c < 3; c++)
                        o[c] = (1 - b) * ((1 - a) * wall[0][c] + a * wall[1][c]) + b * ((1 - a) * wall[3][c] + a * wall[2][c]);
                    return (o[0], o[1], o[2]);
                }
                var col = DesignMesh.Hex(l.RevealClad ? DesignRecess.RevealColour(pt.Opens.Room) : PieceKinds.Gun);
                m.Quad(At(rim[k].U, rim[k].V, rimT[k] - well), At(rim[k1].U, rim[k1].V, rimT[k1] - well), OnPatch(rim[k1].U, rim[k1].V), OnPatch(rim[k].U, rim[k].V), col, false);
            }
        }
        else if (opens is { Q: { } q, Room.ToHull: false } pw)
        {
            var wall = OpeningCorners(d, q, l.Inner);
            (double, double, double) OnWall(double u, double v)
            {
                double a = (u - l.U0) / (l.U1 - l.U0), b = (v - l.V0) / (l.V1 - l.V0); // (corners: -x -z, +x -z, +x +z, -x +z)
                var o = new double[3];
                for (var k = 0; k < 3; k++)
                    o[k] = (1 - b) * ((1 - a) * wall[0][k] + a * wall[1][k]) + b * ((1 - a) * wall[3][k] + a * wall[2][k]);
                return (o[0], o[1], o[2]);
            }
            var col = DesignMesh.Hex(l.RevealClad ? DesignRecess.RevealColour(pw.Room) : PieceKinds.Gun);
            for (var k = 0; k < rim.Count; k++)
            {
                var k1 = (k + 1) % rim.Count;
                if (Seg(k, k1))
                    m.Quad(At(rim[k].U, rim[k].V, rimT[k] - well), At(rim[k1].U, rim[k1].V, rimT[k1] - well), OnWall(rim[k1].U, rim[k1].V), OnWall(rim[k].U, rim[k].V), col, false);
            }
        }
        return true;
    }

    /// <summary>The windows' openings in room r's walls (those <see cref="DoorsOf"/> takes for it).</summary>
    public static List<double[]> RoomWindows(ShipDesign d, Room r) => DoorsOf(d, r, WindowWays(d));

    private static int Axis(double[] v) => Math.Abs(v[0]) >= Math.Abs(v[1]) && Math.Abs(v[0]) >= Math.Abs(v[2]) ? 0 : Math.Abs(v[1]) >= Math.Abs(v[2]) ? 1 : 2;

    /// <summary>
    /// A Window piece's opening in the wall of the room it looks out of: the first room's side wall its glass's middle meets going in from
    /// the skin (within <see cref="WindowMaxGap"/> past the piece's own depth), the glass's corners laid flat on that wall. Null: none.
    /// </summary>
    private static (double[]? Q, double T, Room? Room) PieceWindow(ShipDesign d, List<double[]> corners, double[] inward, bool outer = false, bool ceilings = true)
    {
        int up = d.Stacked ? 2 : 1;
        var mid = new double[3];
        foreach (var c in corners)
            for (var k = 0; k < 3; k++)
                mid[k] += c[k] / corners.Count;
        double best = WindowMaxGap + 1.5;
        double[]? hit = null;
        Room? room = null;
        foreach (var r in d.Rooms)
        {
            // (a room out to the hull has its walls on the skin, metres past its box: its outer box, 2026-11-29, a Hull window put on the
            // Mess's outside wall in the Plan view found no room within reach of its box and opened nothing)
            var b = outer ? Outer(d, r) : d.Box(r);
            // The ray mid + t * inward into the box (slabs): where it enters, and through which face.
            double t0 = 0, t1 = best;
            var face = -1;
            var ok = true;
            for (var k = 0; k < 3 && ok; k++)
            {
                double lo = b[2 * k], hi = b[2 * k + 1];
                if (Math.Abs(inward[k]) < 1e-9)
                {
                    ok = mid[k] > lo && mid[k] < hi;
                    continue;
                }
                double ta = (lo - mid[k]) / inward[k], tb = (hi - mid[k]) / inward[k];
                if (ta > tb)
                    (ta, tb) = (tb, ta);
                if (ta > t0)
                    (t0, face) = (ta, k);
                t1 = Math.Min(t1, tb);
                ok = t0 <= t1;
            }
            if (outer && ok && face < 0)
            {
                // Its glass already within the room's outer box (a room out to the hull reaches the skin under it): the wall it faces, or
                // its ceiling when it looks straight down into the room (a roof window).
                face = Math.Abs(inward[0]) >= Math.Abs(inward[up == 1 ? 2 : 1]) ? 0 : up == 1 ? 2 : 1;
                t0 = 0;
                // (looking more down than across, at the ceiling: a roof window, below; else the wall it faces, as before)
                if (ceilings && !d.Stacked && inward[up] < 0 && Math.Abs(inward[up]) > Math.Abs(inward[face]) && CeilingWindow(d, r, corners, mid, outer) is { } oq)
                {
                    (best, hit, room) = (t0, oq, r);
                    continue;
                }
            }
            if (!ok || face < 0 || t0 >= best)
                continue;
            if (face == up)
            {
                // A window over the room, looking down into it (Karl's Grafter, 2026-12-01: its roof windows cut nothing, so the ceiling's
                // lining and panels ran on under the glass): an opening in its ceiling. Not on stacked decks (their up is along the ship),
                // nor for a cargo hatch's well (ceilings false: its depth is the 1.4 m of a hatch through a deck, as before).
                if (!ceilings || d.Stacked || inward[up] >= 0 || CeilingWindow(d, r, corners, mid, outer) is not { } cq)
                    continue;
                (best, hit, room) = (t0, cq, r);
                continue;
            }
            best = t0;
            b = d.Box(r); // (the opening is cut at its box's wall, reaching out to the glass: DoorsOf takes a room's openings by its box)
            var al = face == 0 ? (d.Stacked ? 1 : 2) : 0; // (along the wall)
            var plane = inward[face] > 0 ? b[2 * face] : b[2 * face + 1];
            var gap = Math.Abs(mid[face] - plane);
            double s0 = double.MaxValue, s1 = double.MinValue, u0 = double.MaxValue, u1 = double.MinValue;
            foreach (var c in corners)
            {
                (s0, s1) = (Math.Min(s0, c[al]), Math.Max(s1, c[al]));
                (u0, u1) = (Math.Min(u0, c[up]), Math.Max(u1, c[up]));
            }
            var (g0, g1) = (s0, s1);
            (s0, s1) = (Math.Max(s0 - WindowMargin, b[2 * al]), Math.Min(s1 + WindowMargin, b[2 * al + 1]));
            (u0, u1) = (Math.Max(u0 - WindowMargin, b[2 * up]), Math.Min(u1 + WindowMargin, b[2 * up + 1]));
            var onSkin = false;
            if (s1 - s0 < 0.1 && outer && r.ToHull)
            {
                // A window in a room out to the hull, on skin wholly beside its box (Karl's Grafter, 2026-12-02: a tall window on the hull's
                // step, facing forward out past the bridge's side, opened nothing and showed its closing plate): the opening is on the glass's
                // own plane, its spans kept within the room's outer box, which reaches the skin there.
                // (across the ship, the lining cells the glass is seen through: LiningSpan)
                var ob = Outer(d, r);
                var ls = al == 0 ? LiningSpan(d, r, corners, inward) : null;
                (s0, s1) = ls is { } lsp ? (Math.Max(lsp.Span.Lo, ob[0]), Math.Min(lsp.Span.Hi, ob[1]))
                    : (Math.Max(g0 - WindowMargin, ob[2 * al]), Math.Min(g1 + WindowMargin, ob[2 * al + 1]));
                plane = ls?.Plane ?? mid[face];
                gap = 0;
                onSkin = true;
            }
            if (s1 - s0 < 0.1 || u1 - u0 < 0.1)
            {
                (hit, room) = (null, null);
                continue;
            }
            var foot = new double[3];
            foot[face] = plane;
            foot[al] = (s0 + s1) / 2;
            foot[up] = d.Stacked ? u1 : u0; // (a stacked plan's floor is its box's top)
            // Its reach: out to the skin (a room lined out to the hull has its lining there, past its box), and in a room lined out to the
            // hull past the glass's farthest corner from the wall: a raked nose window runs a metre or more back from the room's end wall
            // under its sloping lining, and the lining over its upper part was left whole (Karl's Grafter bridge, 2026-12-01).
            var reach = onSkin ? 0.3 : Math.Max(0.6, gap + 0.3);
            if (r.ToHull)
                foreach (var c in corners)
                    reach = Math.Max(reach, Math.Abs(c[face] - plane) + 0.1);
            (hit, room) = (WindowAt(foot, (s1 - s0) / 2, u1 - u0, face, reach), r);
        }
        return (hit, hit is null ? 0 : best, room);
    }

    /// <summary>
    /// A window facing along the ship in room r (out to the hull) on a side wall that runs out across the ship as it goes (a hull's step):
    /// the span across the ship of the lining cells it is seen through, in the x the shell's cells are kept by (their probe, just outside
    /// the shell at <see cref="DesignScene.Edges"/>), and the middle of that along the ship. Each glass corner is carried out along the
    /// window's normal to the lining's room face and to its face on the skin's side, and each meets the cell whose probe x is taken. Null
    /// when the glass is on no side wall (stacked decks, or a corner on neither side of the room).
    /// (Karl's Grafter, 2026-12-02: the step window's glass sits recessed ~20 cm in x behind the sloping lining, so its own x span named
    /// cells 5-10 cm along the slope from those it is seen through; the next cell's edge, the shell's 10 cm cut straight across the ship,
    /// stood across the glass's aft part as a dark strip.)
    /// </summary>
    private static ((double Lo, double Hi) Span, double Plane)? LiningSpan(ShipDesign d, Room r, List<double[]> corners, double[] inward)
    {
        if (d.Stacked || Math.Abs(inward[0]) < 0.05)
            return null;
        var dk = d.DeckOf(r);
        var t = ShellDepth(r);
        double lo = double.MaxValue, hi = double.MinValue, sum = 0;
        var n = 0;
        foreach (var c in corners)
        {
            var (l0, r0) = Edges(d, r, c[2], c[1] - dk.Floor);
            var sg = c[0] > (l0 + r0) / 2 ? 1 : -1; // (the side it's on: its lining faces away from the room's middle)
            for (var f = 0; f < 2; f++)
            {
                var inset = f == 0 ? t : ShellGap;
                // Out along the normal (against inward) until the corner meets that face of the lining: x past the edge less the inset.
                double x = c[0], y = c[1], z = c[2];
                for (var step = 0; step < 100; step++)
                {
                    var (l, rr) = Edges(d, r, z, y - dk.Floor);
                    if ((sg > 0 ? x - (rr - inset) : (l + inset) - x) >= 0)
                        break;
                    (x, y, z) = (x - inward[0] * 0.005, y - inward[1] * 0.005, z - inward[2] * 0.005);
                }
                var (l2, r2) = Edges(d, r, z, y - dk.Floor);
                var px = sg > 0 ? r2 + 0.03 : l2 - 0.03;
                (lo, hi) = (Math.Min(lo, px), Math.Max(hi, px));
                sum += z;
                n++;
            }
        }
        return n == 0 ? null : ((lo, hi), sum / n);
    }

    /// <summary>
    /// A window over room r looking down into it: its opening in the ceiling, the glass's corners over the
    /// room's plan, out to the skin's line in a room lined out to the hull. Laid as a window's opening (<see cref="WindowAt"/>) whose normal is
    /// up, its foot on the ceiling under the glass's middle, q[3] its half across and q[9] its half along, its top and reach up to the glass.
    /// Null: it lies over none of the room's ceiling, or too high over it.
    /// </summary>
    private static double[]? CeilingWindow(ShipDesign d, Room r, List<double[]> corners, double[] mid, bool outer)
    {
        const int up = 1, al = 2;
        var b = outer ? Outer(d, r) : d.Box(r);
        double a0 = double.MaxValue, a1 = double.MinValue, l0 = double.MaxValue, l1 = double.MinValue, top = double.MinValue;
        foreach (var c in corners)
        {
            (a0, a1) = (Math.Min(a0, c[0]), Math.Max(a1, c[0]));
            (l0, l1) = (Math.Min(l0, c[al]), Math.Max(l1, c[al]));
            top = Math.Max(top, c[up]);
        }
        // (cut to the glass itself: a margin round it showed the skin's inner face between the lining's edge and the glass, looking up)
        (a0, a1) = (Math.Max(a0, b[0]), Math.Min(a1, b[1]));
        (l0, l1) = (Math.Max(l0, b[4]), Math.Min(l1, b[5]));
        var ceiling = b[3];
        if (a1 - a0 < 0.1 || l1 - l0 < 0.1 || mid[up] < ceiling - 0.5 || top - ceiling > WindowMaxGap + 0.5)
            return null;
        var foot = new double[3];
        foot[0] = (a0 + a1) / 2;
        foot[up] = ceiling;
        foot[al] = (l0 + l1) / 2;
        var reach = Math.Max(0.3, top - ceiling + 0.1);
        return [.. WindowAt(foot, (a1 - a0) / 2, reach, up, reach), 0, (l1 - l0) / 2];
    }

    /// <summary>
    /// The corners of window opening q on its wall (or ceiling), one for each of the glass's four <paramref name="corners"/>, on the same side
    /// of the opening's middle as that corner is of theirs: where a sleeve from the glass meets the wall.
    /// </summary>
    public static double[][] OpeningCorners(ShipDesign d, double[] q, List<double[]> corners)
    {
        int up = d.Stacked ? 2 : 1, n = (int)q[6], al = n == 0 ? (d.Stacked ? 1 : 2) : 0;
        var ceiling = n == up;
        if (ceiling)
            al = d.Stacked ? 1 : 2;
        double sx = 0, sm = 0, um = 0;
        foreach (var c in corners)
            (sx, sm, um) = (sx + c[0] / corners.Count, sm + c[al] / corners.Count, um + c[up] / corners.Count);
        var dir = d.Stacked ? -1 : 1;
        var o = new double[corners.Count][];
        for (var k = 0; k < corners.Count; k++)
        {
            var (c, v) = (corners[k], new double[3]);
            v[n] = q[n];
            if (ceiling)
            {
                v[0] = q[0] + (c[0] < sx ? -1 : 1) * DoorHalf(q);
                v[al] = q[al] + (c[al] < sm ? -1 : 1) * CeilingHalfAlong(q);
            }
            else
            {
                v[al] = q[al] + (c[al] < sm ? -1 : 1) * DoorHalf(q);
                v[up] = q[up] + (c[up] < um == (dir > 0) ? 0 : dir * DoorTop(q));
            }
            o[k] = v;
        }
        return o;
    }

    /// <summary>Is q a window's opening in its room's ceiling (<see cref="CeilingWindow"/>)?</summary>
    public static bool IsCeilingWindow(ShipDesign d, double[] q) => IsWindow(q) && (int)q[6] == (d.Stacked ? 2 : 1);

    /// <summary>A ceiling window's half along the room (q[9]).</summary>
    public static double CeilingHalfAlong(double[] q) => q.Length > 9 ? q[9] : DoorHalf(q);

    /// <summary>
    /// How deep a cargo hatch's well runs in, in its frame's units (Karl, 2026-11-27: its 1.4 m well stood out into the hold as a box): on in
    /// to the wall of the side room behind it, lining the gap, but never past it; a hand's depth in a room lined out to the hull (its wall is
    /// the skin); 1.4 where no side wall is behind it (a hatch through a deck: the hole in the floor).
    /// </summary>
    public static double CargoWell(ShipDesign d, Piece p, PieceKind kind) => CargoWellSlant(d, p, kind).Well;

    /// <summary>
    /// A cargo hatch's well (<see cref="CargoWell"/>, in its frame's units) and how its depth changes across the frame (per unit of the
    /// frame's X and Z) so its inner end lies on the wall of the box room behind it: the well is tilted with the skin, so one depth for all
    /// its sides left its upper side short of the wall and its lower one through it (2026-11-29, --gaps on New Horizon: the void behind the
    /// hold's wall seen past the well's top). Flat (0, 0) out to the hull, or where its depth is clamped.
    /// </summary>
    public static (double Well, double Kx, double Kz) CargoWellSlant(ShipDesign d, Piece p, PieceKind kind)
    {
        const double flush = 0.15, alone = 1.4;
        if (d.Hull(p.Hull) is not { } h || kind.Opening is not { } op)
            return (alone, 0, 0);
        var (cs, inward) = PieceGlass(h, p, kind, 0, op.Hx, op.Hz);
        var (q, t, r) = PieceWindow(d, cs, inward, ceilings: false);
        if (q is null || r is null)
            return (alone, 0, 0);
        var size = Math.Max(0.2, p.Size);
        if (r.ToHull)
            return (flush, 0, 0);
        var well = Math.Clamp(t / size, flush, Math.Max(flush, kind.Reach / size));
        var w = Where(h, p);
        var f = (int)q[6];
        if (Math.Abs(well - t / size) > 1e-6 || Math.Abs(w.Y[f]) < 0.2)
            return (well, 0, 0);
        // (a point x, z across the frame and its depth y in lies on the wall where its world f is the wall's: depth = well + (X[f] x + Z[f] z) / Y[f])
        return (well, w.X[f] / w.Y[f], w.Z[f] / w.Y[f]);
    }
}
