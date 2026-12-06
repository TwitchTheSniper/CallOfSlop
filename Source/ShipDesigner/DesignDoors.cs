namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Doors as pieces (Karl, 2026-12-02: "remove 'Add a door' from the right, and instead add the door part to the left pieces list so it can
/// be dragged in"; "there will be a piece for sliding doors"). Like the Interior window, the two door pieces are never pieces in the design,
/// only the palette's way of placing a door between two rooms (a <see cref="RoomDoor"/> of kind Door, the plan views' placeInteriorDoor).
/// A picked door switches between Sliding (one leaf or two) and Hinged (which room it opens into, which end its hinge is at); the game makes
/// its leaves move so (DesignParts.Doors.cs) and the plan draws them so.
/// </summary>
public static class DesignDoors
{
    public const string Sliding = "Sliding", Hinged = "Hinged";
    public const string Door = "Door", SlidingDoor = "Sliding door"; // (the palette's two pieces)

    public static bool IsPiece(string? kind) => kind is Door or SlidingDoor;

    public static readonly PieceKind[] Kinds =
    [
        new(Door, "Doors", "room", "interior", "two rooms", "A hinged door in the wall between two rooms. Drag it onto a shared wall in the Interior tab's Cutaway or Top view; pick it to choose which room it opens into and which side its hinge is on, or to make it slide.", m =>
        {
            Frame(m);
            m.Box(-0.42, -0.02, -0.95, 0.42, 0.02, 0.95, PieceKinds.Gun);
            m.Box(0.26, 0.02, -0.08, 0.34, 0.05, 0.08, PieceKinds.Amber); // (its handle, away from the hinge)
            m.Box(-0.46, -0.035, 0.5, -0.42, 0.035, 0.7, PieceKinds.Black); // (two hinges)
            m.Box(-0.46, -0.035, -0.7, -0.42, 0.035, -0.5, PieceKinds.Black);
        }),
        new(SlidingDoor, "Doors", "room", "interior", "two rooms", "A sliding door in the wall between two rooms: its leaf runs into the wall beside it. Drag it onto a shared wall in the Interior tab's Cutaway or Top view; pick it for one leaf or two, or to hinge it.", m =>
        {
            Frame(m);
            m.Box(-0.42, -0.02, -0.95, -0.01, 0.02, 0.95, PieceKinds.Gun);
            m.Box(0.01, -0.02, -0.95, 0.42, 0.02, 0.95, PieceKinds.Gun);
            m.Box(-0.08, 0.02, -0.25, -0.03, 0.04, 0.25, PieceKinds.Amber); // (a pull strip on each leaf's meeting edge)
            m.Box(0.03, 0.02, -0.25, 0.08, 0.04, 0.25, PieceKinds.Amber);
            m.Box(-0.5, -0.06, 1.0, 0.5, 0.06, 1.06, PieceKinds.Black); // (its track over the head)
        }),
    ];

    /// <summary>A door's frame for the palette's pictures (across X, up Z, in the frame's units).</summary>
    private static void Frame(DesignMesh m)
    {
        m.Box(-0.5, -0.06, -1.0, -0.44, 0.06, 1.0, PieceKinds.Pale);
        m.Box(0.44, -0.06, -1.0, 0.5, 0.06, 1.0, PieceKinds.Pale);
        m.Box(-0.5, -0.06, 0.95, 0.5, 0.06, 1.0, PieceKinds.Pale);
    }

    /// <summary>The door a piece places (Sliding door: one sliding leaf; Door: hinged).</summary>
    public static RoomDoor New(ShipDesign d, string piece) =>
        new() { Id = d.NewId(), Kind = "Door", W = 0.9, H = 2.1, Style = piece == SlidingDoor ? Sliding : Hinged };

    /// <summary>
    /// How door k between rooms a and b moves, from where its middle is (<paramref name="at"/>) and the ends its middle may go to on the wall
    /// (<paramref name="s0"/> low, <paramref name="s1"/> high: DesignScene's Placed), all on the ship's frame. <c>Hinge</c> is the end of the
    /// wall its jamb is at (+1 the high end on the ship's frame, -1 the low): for a sliding door the side its one leaf runs into. <c>Into</c> is the way across the wall it
    /// swings (+1, -1 on the wall's normal axis, <paramref name="across"/>: 0 x, 2 z). The designer's plan and the game read the same answer.
    /// </summary>
    public static (int Hinge, int Into) Ways(ShipDesign d, RoomDoor k, Room a, Room b, double[] at, double[] s0, double[] s1, int across)
    {
        var ax = across == 0 ? 2 : 0;
        double room0 = Math.Abs(at[ax] - s0[ax]), room1 = Math.Abs(s1[ax] - at[ax]);
        var dir = s1[ax] >= s0[ax] ? 1 : -1;
        var hinge = k.Hinge != 0 && k.Style == Hinged ? Math.Sign(k.Hinge) : room1 >= room0 ? dir : -dir;
        var room = k.Into == a.Id ? a : k.Into == b.Id ? b : (a.X1 - a.X0) * (a.Z1 - a.Z0) >= (b.X1 - b.X0) * (b.Z1 - b.Z0) ? a : b;
        var middle = across == 0 ? (room.X0 + room.X1) / 2 : (room.Z0 + room.Z1) / 2;
        return (hinge, middle < at[across] ? -1 : 1);
    }

    /// <summary>The wall's normal axis for a door between a and b (0 x, 2 z), as <see cref="DesignScene.RoomDoorLeaf"/> takes it.</summary>
    public static int Across(Room a, Room b) => Math.Abs(a.X1 - b.X0) < 0.02 || Math.Abs(b.X1 - a.X0) < 0.02 ? 0 : 2;

    /// <summary>
    /// Room beside a sliding door for its leaves (Karl, 2026-12-06: "a boundary check for sliding doors so that they have space on either
    /// side for the doors"). A leaf slides along the middle of its wall by its own width and a little (DesignParts.Doors.cs), so the wall
    /// beside the doorway must run on clear that far: one leaf on the side with more wall (as the game picks it), two leaves half as far
    /// each side. What stops the run: another room past the shared wall's end (the leaf shows in it: Grafter2's Store door slid into
    /// the Hold) or the skin there, another doorway or a window cut in the wall, a module's bore or a fitting's well through it; past the
    /// wall's end behind a room's wall, in the space between it and the skin, the leaf runs on hidden. Placed hinged doors swing and are not held to it. Each short run is an
    /// error with its numbers and the run it needs shaded; a placed door's fix slides it to the nearest place it fits, or makes it hinged.
    /// </summary>
    public static void SlideRoom(ShipDesign d, DesignScene.Check c)
    {
        if (d.Stacked)
            return; // (a stacked plan's rooms get no door leaves in the game)
        List<Opening>? windows = null;
        List<DesignScene.Void>? voids = null;
        foreach (var way in c.Ways)
        {
            if (way.Kind != "door" || way.Q is not { } q || q.IsHole || d.RoomById(way.A) is not { } a || d.RoomById(way.B) is not { } b)
                continue;
            var k = way.Door != 0 ? d.Doors.Find(o => o.Id == way.Door) : null;
            if (k is { Style: Hinged })
                continue;
            int n = Across(a, b), al = 2 - n;
            double w0 = al == 2 ? Math.Max(a.Z0, b.Z0) : Math.Max(a.X0, b.X0), w1 = al == 2 ? Math.Min(a.Z1, b.Z1) : Math.Min(a.X1, b.X1);
            windows ??= DesignScene.WindowWays(d);
            voids ??= DesignScene.PieceVoids(d);
            double mid = q.At[al], half = DesignScene.DoorHalf(q), top = DesignScene.DoorTop(q);
            var blocks = Blocks(d, c, q, n, al, windows, voids);
            // Past each end of the shared wall the leaf may run on hidden (behind a room's wall, between it and the skin) until it comes
            // into another room or out through the skin.
            var (endHi, whyHi) = Beyond(d, a, q, n, al, w1, 1, 2 * half + 0.1);
            var (endLo, whyLo) = Beyond(d, a, q, n, al, w0, -1, 2 * half + 0.1);
            var two = k is { Leaves: 2 };
            var lack = Short(mid, two);
            if (lack is not { } s)
                continue;
            // The fix, for a placed door: the nearest place along its wall where its leaves fit; else one leaf if that fits; else hinged.
            var (fix, label) = ("", "");
            if (k is not null)
            {
                double lo = w0 + k.W / 2, hi = w1 - k.W / 2;
                var steps = Math.Max(0, (int)Math.Floor((hi - lo) / 0.05));
                var fits = Enumerable.Range(0, steps + 1).Select(i => lo + i * 0.05).Where(m => Short(m, two) is null).OrderBy(m => Math.Abs(m - mid)).Cast<double?>().FirstOrDefault();
                if (fits is { } m)
                    (fix, label) = (DesignFixes.Op("setDoor", ("id", k.Id), ("t", hi > lo ? Math.Clamp((m - lo) / (hi - lo), 0, 1) : 0.5)), "Slide it where its leaves fit");
                else if (two && Short(mid, false) is null)
                    (fix, label) = (DesignFixes.Op("setDoor", ("id", k.Id), ("leaves", 1)), "Give it one leaf");
                else
                    (fix, label) = (DesignFixes.Op("setDoor", ("id", k.Id), ("style", Hinged)), "Make it hinged");
            }
            double[] P(double along, double up)
            {
                var p = (double[])q.At.Clone();
                p[al] = along;
                p[1] += up;
                return p;
            }
            var edge = mid + s.Side * half;
            c.Issues.Add(new("error",
                $"The sliding door between {DesignScene.Name(a)} and {DesignScene.Name(b)} has {s.Free:0.00} m of wall {(two ? "on one side " : "")}for its leaf to slide into, and needs {s.Need:0.00} m: {s.Why} in the way",
                $"room:{a.Id}", fix, label,
                Fit: Fit.Over(s.Free, s.Need, "m of wall for the leaf", false, [P(edge, 0), P(edge + s.Side * s.Need, top)], 0.1)));

            // The worst side short of room for the leaves with the door's middle at m, or null when they fit.
            (double Free, double Need, int Side, string Why)? Short(double m, bool pair)
            {
                (double Free, double Need, int Side, string Why)? worst = null;
                var need = pair ? half - 0.005 : 2 * half - 0.02; // (a leaf's far end, open, past the doorway's edge: RoomDoorLeaf's run and Slide's travel)
                var sides = pair ? new[] { -1, 1 } : [w1 - m >= m - w0 ? 1 : -1];
                foreach (var side in sides)
                {
                    var e = m + side * half;
                    double free = side > 0 ? endHi - e : e - endLo;
                    var why = side > 0 ? whyHi : whyLo;
                    foreach (var (b0, b1, what) in blocks)
                    {
                        double near = side > 0 ? b0 - e : e - b1, far = side > 0 ? b1 - e : e - b0;
                        if (far > 1e-3 && near < free)
                            (free, why) = (Math.Max(0, near), what);
                    }
                    if (need - free > Tolerances.SlideLap && (worst is null || need - free > worst.Value.Need - worst.Value.Free))
                        worst = (Math.Max(0, free), need, side, why);
                }
                return worst;
            }
        }
    }

    /// <summary>
    /// How far past the shared wall's end <paramref name="end"/> (along axis al, the way <paramref name="side"/>) a leaf in door q's wall
    /// plane runs on hidden, up to <paramref name="reach"/> past it: to where its line comes into a room's box on that deck, or out through
    /// the skin (at its foot or its head); with what stops it there.
    /// </summary>
    private static (double End, string Why) Beyond(ShipDesign d, Room a, Opening q, int n, int al, double end, int side, double reach)
    {
        double plane = q.At[n], foot = q.At[1] + 0.1, head = q.At[1] + DesignScene.DoorTop(q) - 0.1;
        var spines = d.Joins.Select(j => (J: j, S: j.Spine(d))).ToList();
        for (var t = 0.0; t <= reach; t += 0.05)
        {
            var s = end + side * (t + 0.025); // (the middle of the next 5 cm of run)
            foreach (var r in d.Rooms)
            {
                if (r.Deck != a.Deck)
                    continue;
                double n0 = n == 0 ? r.X0 : r.Z0, n1 = n == 0 ? r.X1 : r.Z1, l0 = al == 0 ? r.X0 : r.Z0, l1 = al == 0 ? r.X1 : r.Z1;
                if (plane > n0 + 0.03 && plane < n1 - 0.03 && s > l0 && s < l1)
                    return (end + side * t, "the " + DesignScene.Name(r));
            }
            foreach (var y in new[] { foot, head })
            {
                var p = (double[])q.At.Clone();
                (p[al], p[1]) = (s, y);
                if (!d.Hulls.Any(h => h.Depth(p[0], p[1], p[2]) >= 0.02) && !spines.Any(o => o.J.Inside(o.S, p[0], p[1], p[2], 0.02)))
                    return (end + side * t, "the hull's skin");
            }
        }
        return (end + side * reach, "");
    }

    /// <summary>What stands in door q's wall (normal axis n, along al) between its floor and its head, as spans along the wall: the other
    /// doorways and windows cut in it, and each bore, well or bay through its plane; not q's own doorway.</summary>
    private static List<(double S0, double S1, string What)> Blocks(ShipDesign d, DesignScene.Check c, Opening q, int n, int al, List<Opening> windows, List<DesignScene.Void> voids)
    {
        var o = new List<(double, double, string)>();
        double floor = q.At[1], top = DesignScene.DoorTop(q), mid = q.At[al];
        // (the doorways in this wall: a door on a wall across it, near the corner, is within DoorwayCutter's reach of the plane too)
        var doors = c.Ways.Where(w => w.Kind == "door" && w.Q is { IsHole: false } && Math.Abs(w.Q.At[n] - q.At[n]) < 0.05 && d.RoomById(w.A) is { } ra && d.RoomById(w.B) is { } rb && Across(ra, rb) == n).Select(w => w.Q!);
        var wall = new WallSurface(d, n, q.At[n], al, floor, 1).By(new DoorwayCutter([.. doors, .. windows]));
        var own = false;
        foreach (var cut in wall.Cuts)
        {
            if (cut.H1 <= 0.05 || cut.H0 >= top - 0.05)
                continue;
            if (!own && cut.Kind == CutKind.Door && Math.Abs((cut.S0 + cut.S1) / 2 - mid) < 0.02)
            {
                own = true;
                continue;
            }
            o.Add((cut.S0, cut.S1, cut.Kind == CutKind.Window ? "a window" : "another doorway"));
        }
        foreach (var v in voids)
        {
            var (n0, n1) = DesignScene.Span(v, n);
            var (u0, u1) = DesignScene.Span(v, 1);
            if (n0 < q.At[n] + 0.05 && n1 > q.At[n] - 0.05 && u0 < floor + top && u1 > floor)
            {
                var (s0, s1) = DesignScene.Span(v, al);
                o.Add((s0, s1, v.Well ? "a fitting's well" : v.Bore ? "a module's bore" : "a bay"));
            }
        }
        return o;
    }
}

