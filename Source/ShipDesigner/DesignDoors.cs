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
}
