namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The Vehicle Designer (Sean, 2026-12-04: "a general vehicle designer for ground vehicles ... cars, tanks, things like that", kept apart
/// from the Ship Designer "because they'll have different body styling rules"; drawn by hand, his choice on the thread's card). It is the
/// Ship Designer's model with <see cref="ShipDesign.Ground"/> set: the same lofted bodies, rooms, pieces, handles and undo, with
/// <list type="bullet">
/// <item>its own starts (<see cref="Starts"/>), each a body in a ground vehicle's shape, a cab with a driver's seat, a way in, wheels and power;</item>
/// <item>its own palette (<see cref="Offered"/>): the ship-only pieces (thrusters, RCS, docking, hangars, landing legs, life support) left out,
/// and the Wheels group in (<see cref="Kinds"/>): wheels and tracks, each the game's hub motor with the wheel picked on its axle
/// (DesignRealParts.Wheels.cs), a battery pack, a genset and a fuel tank under the skin;</item>
/// <item>its own rules (<see cref="Check"/>): wheels to stand on and each one's load against its hub's rating, ground clearance, the tip-over
/// margin across and along, a driver's seat, power and fuel, and the size classes the vehicle kit's body styles use (docs/vehiclekit/BODY-STYLES.md);</item>
/// <item>lower decks (<see cref="MinDeck"/>): a cab is a seat's height, not a person's;</item>
/// <item>the driver's seat a plain Seat (<see cref="DriverSeat"/>), which drives the vehicle through a hidden Driving Module wired into every
/// hub motor (DesignParts.Systems.cs).</item>
/// </list>
/// </summary>
public static class DesignVehicles
{
    /// <summary>A ground vehicle's <c>"kind"</c> in its file.</summary>
    public const string KindName = "ground vehicle";

    public const string Group = "Wheels";

    public const string Wheel = "Wheel", HeavyWheel = "Heavy wheel", Battery = "Battery pack", Genset = "Genset", Tank = "Fuel tank", CabDoor = "Cab door", Skip = "Tipping skip";

    /// <summary>
    /// The tipping skip (brief V, the starter flatbed: "a small electric flatbed whose bed is a tipping ore skip"): the game's Tipper Body on a
    /// hinge along one side of a bed frame, with a tip lever at its front end. Frame: X across, Y up out of the deck, Z along. Its half sizes
    /// (the Tipper Body's own, Constructs/Parts/Scoops/TipperBody.json), the bearers' height under it, the hinge's line (X) and its tip angle
    /// (past the body's 55 degree spill, so it pours over the hinge side).
    /// </summary>
    public const double SkipHx = 1.0, SkipHz = 1.25, SkipBearer = 0.08, SkipTip = 75;

    /// <summary>The part a tipping skip's bed is (the game's own, a bulk store with a scoop's pour).</summary>
    public const string SkipPart = "Tipper Body";

    /// <summary>The Tipper Body's mass (kg, its part file's), for the designer's stats (the web page has no part table).</summary>
    public const double SkipKg = 374.4;

    /// <summary>A cab door's socket and its opening's half sizes (m: up and along, on a side wall): a seated person's door, 1 m tall and 0.9 m wide.</summary>
    public const string CabDoorSocket = "cabdoor";
    public const double CabDoorHx = 0.5, CabDoorHz = 0.45;

    /// <summary>The seat part a ground vehicle's seats are (its file: Constructs/Parts/Seat.json): a plain seat, 0.95 m tall, that a cab fits.</summary>
    public const string DriverSeat = "Seat";

    /// <summary>The lowest deck a ground vehicle takes (m): a cab is a seated person's height.</summary>
    public const double MinDeck = 1.0;

    /// <summary>The wheels and tracks a Wheel piece may carry on its Small Hub Motor (the first the default), each with its file.</summary>
    public static readonly (string, string)[] Wheels =
    [
        ("Off-Road Wheel", "Drivetrain/WheelOffRoad.json"),
        ("Wheel", "Wheel.json"),
        ("Slick Wheel", "Drivetrain/WheelSlick.json"),
        ("Solid Wheel", "Drivetrain/WheelSolid.json"),
        ("Spiked Wheel", "Drivetrain/WheelSpiked.json"),
        ("Small Wheel", "Drivetrain/WheelSmall.json"),
        ("Monster Wheel", "Drivetrain/WheelMonster.json"),
        ("Tank Road Wheel", "Drivetrain/WheelRoad.json"),
        ("Short Track", "Drivetrain/TrackShort.json"),
        ("Track", "Drivetrain/Track.json"),
    ];

    /// <summary>The heavy kit's wheels and tracks on a Medium Hub Motor (60 t a wheel): a mining rig's or a giant hauler's.</summary>
    public static readonly (string, string)[] HeavyWheels =
    [
        ("Medium Tyre", "BigDrive/Wheels/MediumTyre.json"),
        ("Medium Drive Wheel", "BigDrive/Wheels/MediumDriveWheel.json"),
        ("Medium Bogie", "BigDrive/Tracks/MediumBogie.json"),
        ("Medium Track", "BigDrive/Tracks/MediumTrack.json"),
    ];

    public static readonly (string, string)[] Batteries = [("Battery Pack", "Drivetrain/BatteryPack.json"), ("Battery", "Battery.json")];

    public static readonly (string, string)[] Gensets = [("Small Genset", "BigDrive/Plants/SmallGenset.json"), ("Medium Genset", "BigDrive/Plants/MediumGenset.json")];

    public static readonly (string, string)[] Tanks = [("Fuel Tank", "FuelTank.json"), ("Small Fuel Tank", "Drivetrain/FuelTankSmall.json"), ("Medium Fuel Bunker", "BigDrive/Power/MediumFuelBunker.json")];

    /// <summary>The Wheels group's palette entries (drawn by DesignRealParts: each is a table kind).</summary>
    public static readonly PieceKind[] Kinds =
    [
        new(Wheel, Group, "skin", null, "", "A wheel or a track on the game's Small Hub Motor (1 t a wheel, 60 kW, sprung): drop it on the body's side. Pick the wheel; Mirror puts its twin on the other side. The driver's seat drives every hub.", _ => { }),
        new(HeavyWheel, Group, "skin", null, "", "A big wheel or track on the Medium Hub Motor (60 t a wheel, 1.5 MW): for mining rigs and giant haulers. Drop it on the body's side.", _ => { }),
        new(Battery, Group, "skin", null, "", "A battery under the skin (the Battery Pack, 20 MJ): the hub motors run on it. Drop it on the belly or a side.", _ => { }),
        new(Genset, Group, "skin", null, "", "A genset under the skin (Small 0.1 MW, Medium 1.5 MW): keeps the hubs and batteries going while there is fuel. The vehicle's fuel tanks feed it with no pipes.", _ => { }),
        new(Tank, Group, "skin", null, "", "A fuel tank under the skin for the genset.", _ => { }),
        // On a side wall a piece's X is up and Z along (as the Boarding ladder's): a frame round a 1 m by 0.9 m opening and a shallow well.
        new(CabDoor, Group, "skin", CabDoorSocket, "any room", "A side door into the cab, 1 m tall and 0.9 m wide: F slides it open.", m =>
        {
            const double hx = CabDoorHx, hz = CabDoorHz;
            m.Box(-hx - 0.1, 0, -hz - 0.1, -hx, 0.06, hz + 0.1, PieceKinds.Armour); m.Box(hx, 0, -hz - 0.1, hx + 0.1, 0.06, hz + 0.1, PieceKinds.Armour);
            m.Box(-hx, 0, -hz - 0.1, hx, 0.06, -hz, PieceKinds.Armour); m.Box(-hx, 0, hz, hx, 0.06, hz + 0.1, PieceKinds.Armour);
            PieceKinds.Well(m, hx, hz, 0.15);
        }),
        new(Skip, Group, "skin", null, "", "A tipping ore skip on the deck (the game's Tipper Body, 2.2 cubic metres): it rides a hinge along its -X side. F on its lever tips it to pour its load over that side, and F again sets it down. Drop it on the top of a flat bed.", DrawSkip),
    ];

    /// <summary>The skip's frame: two bearers and the hinge's knuckles (the piece); the skip itself (leaf 0, the game's Tipper Body in play) and its tip lever (leaf 1).</summary>
    private static void DrawSkip(DesignMesh m)
    {
        const double hx = SkipHx, hz = SkipHz, b = SkipBearer;
        m.Box(-hx + 0.15, 0, -hz + 0.05, -hx + 0.27, b, hz - 0.05, PieceKinds.Gun);
        m.Box(hx - 0.27, 0, -hz + 0.05, hx - 0.15, b, hz - 0.05, PieceKinds.Gun);
        foreach (var z in (ReadOnlySpan<double>)[-hz + 0.2, 0, hz - 0.2])
            m.Box(-hx - 0.04, 0, z - 0.1, -hx + 0.15, b + 0.03, z + 0.1, PieceKinds.Armour); // (the hinge's knuckles along its pour side)
        m.Leaf(0, () =>
        {
            const string bed = "#b8862a", rim = "#8a6420";
            m.Box(-hx, b + 0.005, -hz, hx, b + 0.055, hz, bed);
            m.Box(-hx, b + 0.055, -hz, -hx + 0.05, b + 0.6, hz, bed);
            m.Box(hx - 0.05, b + 0.055, -hz, hx, b + 0.6, hz, bed);
            m.Box(-hx + 0.05, b + 0.055, -hz, hx - 0.05, b + 0.6, -hz + 0.05, bed);
            m.Box(-hx + 0.05, b + 0.055, hz - 0.05, hx - 0.05, b + 0.75, hz, rim); // (its front, raised as a cab guard)
        });
        m.Leaf(1, () =>
        {
            m.Box(hx - 0.22, 0, hz + 0.04, hx - 0.12, 0.6, hz + 0.14, PieceKinds.Gun);
            m.Box(hx - 0.25, 0.6, hz + 0.01, hx - 0.09, 0.68, hz + 0.17, PieceKinds.Amber);
        });
    }


    /// <summary>The table rows for the Wheels group (DesignRealParts.Table).</summary>
    public static readonly DesignRealParts.Real[] Table =
    [
        new(Wheel, Wheels, true, Out: "+x", Kit: KitKind.Wheel),
        new(HeavyWheel, HeavyWheels, true, Out: "+x", Kit: KitKind.Wheel),
        new(Battery, Batteries, true, Inside: true),
        new(Genset, Gensets, true, Inside: true),
        new(Tank, Tanks, true, Inside: true),
    ];

    public static bool IsWheel(string kind) => kind is Wheel or HeavyWheel;

    // ---- the palette

    /// <summary>The groups a ground vehicle's palette leaves out: a ship's drives and engines, docking and boarding, hangars.</summary>
    private static readonly HashSet<string> ShipGroups = new(StringComparer.Ordinal) { "Drives", "Engines", "Docking", "Boarding", "Hangar" };

    /// <summary>The kinds it leaves out from the groups it keeps: what only a ship in space needs.</summary>
    private static readonly HashSet<string> ShipKinds = new(StringComparer.Ordinal)
    {
        "Docking collar", "Boarding hatch", "Gangway", "Landing leg", "Radiator", "Jump drive", "Gravity generator", "MMU dock", "Suit locker",
        "Air scrubber", "Life support unit", "Oxygen tanks", "Spinal socket", "Long-range sensor", "Sensor mast",
    };

    /// <summary>Whether a piece kind of <paramref name="group"/> is offered in the Vehicle Designer's palette (true for the Wheels group).</summary>
    public static bool Offered(string kind, string group) => group == Group || !ShipGroups.Contains(group) && !ShipKinds.Contains(kind);

    /// <summary>Whether a piece kind is only a ground vehicle's (left out of the Ship Designer's palette).</summary>
    public static bool GroundOnly(string group) => group == Group;

    // ---- the starts

    /// <summary>The Vehicle Designer's "New from..." list.</summary>
    public static readonly string[] Starts = ["Buggy", "Pickup", "Flatbed", "Light tank", "Mining hauler", "Blank chassis"];

    public static bool IsStart(string name) => Array.IndexOf(Starts, name) >= 0;

    /// <summary>A start's line under its picture.</summary>
    public static string StartRole(string name) => name switch
    {
        "Buggy" => "Two-seat runabout, 3.8 m, four off-road wheels",
        "Pickup" => "Cab and open bed, 5.2 m, four wheels",
        "Flatbed" => "Depot runabout, 5.4 m, six wheels, a tipping skip, a tow hitch, a power lead socket",
        "Light tank" => "Sloped armour hull, 6 m, six road wheels a side, a turret socket",
        "Mining hauler" => "Heavy rig, 11 m, four big tyres on the heavy hubs",
        _ => "One plain body with a cab, 4 m, four wheels",
    };

    private const string Militia = "#7f8a8f", Sand = "#b39a6b", Olive = "#6f7652", Rig = "#c7a23a", Depot = "#c47b35", Chassis = "#5f6467";

    // Unit half profiles, keel first: (half width, height) as shares of a station's half width and height.
    private static readonly (double, double)[] Slab = [(0.85, 0), (1, 0.15), (1, 0.6), (0.7, 1)];
    private static readonly (double, double)[] Cab = [(0.85, 0), (1, 0.12), (1, 0.55), (0.85, 0.85), (0.7, 1)];
    private static readonly (double, double)[] Armour = [(0.7, 0), (1, 0.3), (1, 0.55), (0.6, 1)];
    private static readonly (double, double)[] Box = [(0.92, 0), (1, 0.08), (1, 0.92), (0.92, 1)];

    private static Station St(double z, (double, double)[] unit, double hw, double y0, double h) =>
        new() { Z = z, P = [.. unit.Select(q => (Math.Round(q.Item1 * hw, 3), Math.Round(y0 + q.Item2 * h, 3)))] };

    private static HullBody Body(ShipDesign d, string name, string skin, params Station[] st)
    {
        var n = st.Max(s => s.P.Count);
        var h = new HullBody { Id = d.NewId(), Name = name, Skin = skin, Stations = [.. st] };
        foreach (var s in h.Stations)
            s.P = DesignTemplates.Resample(s.P, n);
        h.Tidy();
        d.Hulls.Add(h);
        return h;
    }

    private static Room Room(ShipDesign d, int deck, double x0, double x1, double z0, double z1, string kind, string label = "")
    {
        var r = new Room { Id = d.NewId(), Deck = deck, X0 = x0, X1 = x1, Z0 = z0, Z1 = z1, Kind = kind, Label = label };
        r.KindDefaults();
        d.Rooms.Add(r);
        return r;
    }

    /// <summary>A piece on a body's starboard side at (z, y), mirrored to port when asked.</summary>
    private static Piece Side(ShipDesign d, HullBody h, string kind, double z, double y, bool mirror = true, string part = "")
    {
        var p = new Piece { Id = d.NewId(), Kind = kind, Hull = h.Id, Z = z, Side = 1, T = h.NearestT(Math.Max(0.01, h.SkinHalf(z, y)), y, z), Mirror = mirror, Part = part };
        DesignRealParts.Init(p);
        p.Mirror = mirror;
        d.Pieces.Add(p);
        return p;
    }

    /// <summary>A piece under the belly at z (an inside part: a battery, a genset, a tank), across at x.</summary>
    private static void Belly(ShipDesign d, HullBody h, string kind, double z, string part = "")
    {
        var p = new Piece { Id = d.NewId(), Kind = kind, Hull = h.Id, Z = z, T = 0, Mirror = false, Pair = false, Part = part };
        DesignRealParts.Init(p);
        d.Pieces.Add(p);
    }

    /// <summary>
    /// The Flatbed's Battery Pack rows under the cab and the bed (z along each), three packs across a row: enough for the wreck run on
    /// Tangle's track flat out, out empty and back with a full skip, with a fifth of the charge left (survival brief Q3,
    /// <c>--part-built-check "Depot Flatbed (half-finished)" --range --cruise 20</c>).
    /// </summary>
    private static readonly double[] FlatbedCab = [1.4], FlatbedBed = [0.8, 1.6, 2.4];

    /// <summary>A row of three pieces under the belly at z: one on the keel's middle and a mirrored pair out to each side.</summary>
    private static void BellyRow(ShipDesign d, HullBody h, string kind, double z)
    {
        Belly(d, h, kind, z);
        var keel = h.OnSkin(z, 0, 1).Y;
        var p = new Piece { Id = d.NewId(), Kind = kind, Hull = h.Id, Z = z, Side = 1, T = h.NearestT(0.55, keel, z), Mirror = true, Pair = false };
        DesignRealParts.Init(p);
        p.Mirror = true;
        d.Pieces.Add(p);
    }

    /// <summary>The driver's seat in a room, and a second seat beside it when asked.</summary>
    private static void Seats(ShipDesign d, HullBody h, Room cab, double z, double x, bool passenger)
    {
        var deck = d.Decks[cab.Deck];
        d.Pieces.Add(new Piece { Id = d.NewId(), Kind = DesignSeats.Kind, Hull = h.Id, Z = z, T = 1, Room = cab.Id, Role = "Helm", Part = DriverSeat, At = [x, deck.Floor, z], Pair = false });
        if (passenger)
            d.Pieces.Add(new Piece { Id = d.NewId(), Kind = DesignSeats.Kind, Hull = h.Id, Z = z, T = 1, Room = cab.Id, Role = "Passenger", Part = DriverSeat, At = [-x, deck.Floor, z], Pair = false });
    }

    /// <summary>A ground vehicle start by name (null: not one of <see cref="Starts"/>).</summary>
    public static ShipDesign? Start(string name)
    {
        if (!IsStart(name))
            return null;
        var d = new ShipDesign { Name = name == "Blank chassis" ? "New vehicle" : $"{name} (copy)", Ground = true, ManualDoors = false };
        switch (name)
        {
            case "Buggy":
            {
                // A low slab on four off-road wheels (0.45 m), its keel 0.35 m up; a two-seat cab under a sloping roof.
                var h = Body(d, "Buggy body", Sand, St(0, Slab, 0.7, 0.45, 0.6), St(0.7, Slab, 0.85, 0.35, 0.95), St(1.3, Cab, 0.85, 0.35, 1.55), St(3.1, Cab, 0.85, 0.35, 1.55), St(3.8, Slab, 0.75, 0.4, 1.1));
                d.Decks.Add(new Deck { Floor = 0.5, Height = 1.3 });
                var cab = Room(d, 0, -0.65, 0.65, 1.35, 3.0, "Bridge", "Cab");
                Seats(d, h, cab, 2.3, 0.33, true);
                Side(d, h, CabDoor, 2.2, 1.0, mirror: false);
                Side(d, h, Wheel, 0.75, 0.45);
                Side(d, h, Wheel, 3.15, 0.45);
                Belly(d, h, Battery, 2.0);
                break;
            }
            case "Pickup":
            {
                var h = Body(d, "Cab", Militia, St(0, Slab, 0.85, 0.5, 0.6), St(0.9, Slab, 1.0, 0.35, 1.0), St(1.5, Cab, 1.0, 0.35, 1.75), St(2.6, Cab, 1.0, 0.35, 1.75), St(2.65, Box, 1.0, 0.35, 1.0));
                var bed = Body(d, "Bed", Militia, St(0, Box, 1.0, 0.35, 0.75), St(2.55, Box, 1.0, 0.35, 0.75));
                bed.Z = 2.6;
                bed.Tidy();
                d.Decks.Add(new Deck { Floor = 0.5, Height = 1.45 });
                var cab = Room(d, 0, -0.8, 0.8, 1.55, 2.5, "Bridge", "Cab");
                Seats(d, h, cab, 2.0, 0.4, true);
                Side(d, h, CabDoor, 2.0, 1.1, mirror: false);
                Side(d, h, Wheel, 0.75, 0.45);
                Side(d, bed, Wheel, 1.8, 0.45);
                Belly(d, h, Battery, 1.2);
                Belly(d, bed, Genset, 0.8);
                Belly(d, bed, Tank, 1.8);
                break;
            }
            case "Flatbed":
            {
                // The starter flatbed (brief V, the Tangle crash start: "a small electric flatbed whose bed is a tipping ore skip"): a depot
                // runabout, not a military truck. A two-seat cab forward on six Off-Road Wheels, a low bed behind it with a tipping skip on
                // top (DesignParts.Skips.cs) that tips over its starboard side, two work lights at the cab's front corners, a tow hitch on the
                // bed's end for the starter drill rig, a Power Lead Socket on the bed's side (a Power Lead Reel charges it) and twelve Battery
                // Packs under the floor, three across each row (240 MJ): the round trip to the shuttle wreck on Tangle's track flat out, back
                // with a full skip, ends with a fifth of the charge left (survival brief Q3).
                var h = Body(d, "Cab", Depot, St(0, Slab, 0.8, 0.5, 0.6), St(0.6, Slab, 0.85, 0.35, 1.0), St(1.0, Cab, 0.85, 0.35, 1.75), St(2.2, Cab, 0.85, 0.35, 1.75), St(2.25, Box, 0.85, 0.35, 1.0));
                var bed = Body(d, "Bed", Chassis, St(0, Box, 0.85, 0.35, 0.6), St(3.0, Box, 0.85, 0.35, 0.6));
                bed.Z = 2.15;
                bed.Tidy();
                d.Decks.Add(new Deck { Floor = 0.5, Height = 1.45 });
                var cab = Room(d, 0, -0.7, 0.7, 1.05, 2.15, "Bridge", "Cab");
                Seats(d, h, cab, 1.6, 0.35, true);
                Side(d, h, CabDoor, 1.6, 1.1, mirror: false);
                foreach (var light in (Piece[])[Side(d, h, "Floodlight S", 0.3, 0.75)])
                    (light.Pitch, light.Yaw) = (75, 0); // (work lights: off the cab's sides, swung round to shine ahead)
                Side(d, h, Wheel, 0.75, 0.45);
                Side(d, bed, Wheel, 1.55, 0.45); // (two axles under the skip: a full skip is about 3.6 t of ore on 1 t hubs)
                Side(d, bed, Wheel, 2.55, 0.45);
                d.Pieces.Add(new Piece { Id = d.NewId(), Kind = Skip, Hull = bed.Id, Z = 1.5, T = 1, Mirror = false, Pair = false });
                d.Pieces.Add(new Piece { Id = d.NewId(), Kind = "Tow hitch", Hull = bed.Id, Surface = "aft", U = 0, V = 0.5, Mirror = false, Pair = false });
                var socket = Side(d, bed, DesignCatalogue.Kind, 2.7, 0.65, mirror: false);
                socket.Part = "Power Lead Socket";
                foreach (var z in FlatbedCab)
                    BellyRow(d, h, Battery, z);
                foreach (var z in FlatbedBed)
                    BellyRow(d, bed, Battery, z);
                break;
            }
            case "Light tank":
            {
                // A sloped armour hull on six Tank Road Wheels a side (each on its own hub), a low cab and a turret socket on the roof.
                var h = Body(d, "Tank hull", Olive, St(0, Armour, 1.0, 0.4, 0.9), St(1.2, Armour, 1.25, 0.35, 1.5), St(5.2, Armour, 1.25, 0.35, 1.5), St(6.0, Armour, 1.1, 0.4, 1.1));
                d.Decks.Add(new Deck { Floor = 0.5, Height = 1.25 });
                var cab = Room(d, 0, -0.75, 0.75, 1.4, 3.6, "Bridge", "Fighting room");
                Seats(d, h, cab, 2.0, 0.35, false);
                d.Pieces.Add(new Piece { Id = d.NewId(), Kind = DesignSeats.Kind, Hull = h.Id, Z = 3.0, T = 1, Room = cab.Id, Role = "Gunner", Part = DriverSeat, At = [0.35, 0.5, 3.0], Pair = false });
                Side(d, h, CabDoor, 2.6, 1.0, mirror: false);
                foreach (var z in (ReadOnlySpan<double>)[0.8, 1.7, 2.6, 3.5, 4.4, 5.3])
                    Side(d, h, Wheel, z, 0.47, part: "Tank Road Wheel"); // (a third up the lower glacis: the hub stands on a side, the body 0.18 m clear)
                d.Pieces.Add(new Piece { Id = d.NewId(), Kind = "Module socket S", Hull = h.Id, Z = 2.5, T = 1 });
                Belly(d, h, Battery, 4.4);
                Belly(d, h, Genset, 4.9);
                Belly(d, h, Tank, 5.5);
                break;
            }
            case "Mining hauler":
            {
                // A heavy rig on four Medium Tyres (1.5 m) on the heavy hubs: a high deck and a cab forward, a Medium Genset under it.
                var h = Body(d, "Rig deck", Rig, St(0, Box, 1.6, 1.6, 1.4), St(0.6, Box, 1.8, 1.4, 1.8), St(10.4, Box, 1.8, 1.4, 1.8), St(11, Box, 1.6, 1.6, 1.4));
                var cabBody = Body(d, "Cab", Rig, St(0, Cab, 1.0, 0, 2.6), St(2.4, Cab, 1.0, 0, 2.6));
                (cabBody.Y, cabBody.Z) = (2.9, 0.4);
                cabBody.Tidy();
                d.Decks.Add(new Deck { Floor = 3.1, Height = 2.25 });
                var cab = Room(d, 0, -0.75, 0.75, 0.7, 2.4, "Bridge", "Cab");
                Seats(d, cabBody, cab, 1.6, 0.35, false);
                Side(d, cabBody, "Boarding ladder", 1.5, 4.2, mirror: false);
                Side(d, h, HeavyWheel, 2.2, 1.5);
                Side(d, h, HeavyWheel, 8.6, 1.5);
                Belly(d, h, Genset, 5.4, "Medium Genset");
                Belly(d, h, Tank, 6.6, "Medium Fuel Bunker");
                Belly(d, h, Battery, 4.2);
                break;
            }
            default:
            {
                var h = Body(d, "Chassis", Militia, St(0, Slab, 0.85, 0.4, 0.8), St(0.5, Box, 0.95, 0.35, 1.7), St(3.5, Box, 0.95, 0.35, 1.7), St(4.0, Slab, 0.85, 0.4, 1.2));
                d.Decks.Add(new Deck { Floor = 0.5, Height = 1.4 });
                var cab = Room(d, 0, -0.7, 0.7, 0.8, 3.0, "Bridge", "Cab");
                Seats(d, h, cab, 1.6, 0.35, false);
                Side(d, h, CabDoor, 1.6, 1.0, mirror: false);
                Side(d, h, Wheel, 0.8, 0.45, part: "Wheel");
                Side(d, h, Wheel, 3.2, 0.45, part: "Wheel");
                Belly(d, h, Battery, 2.0);
                break;
            }
        }
        foreach (var p in d.Pieces)
            if (DesignRealParts.Of(p.Kind) is { } r && p.Part.Length > 0 && p.Part == r.Sizes[0].Part)
                p.Part = ""; // (the kind's first is written as none, as a pick from the panel is)
        return d;
    }

    // ---- the checks

    /// <summary>A ground vehicle's size classes (BODY-STYLES.md's scale classes): its width, height and length limits, and the name.</summary>
    public static readonly (string Name, double Width, double Height, double Length)[] Scales =
    [
        ("compact", 2.0, 2.0, 4.5),
        ("standard", 2.6, 3.2, 8),
        ("heavy", 3.4, 4.5, 14),
        ("giant", 8, 9, 30),
    ];


    /// <summary>The vehicle's size class by its size (m across, up, along): compact, standard, heavy, giant, or "past giant".</summary>
    public static string ScaleOf(double w, double h, double l) => Array.Find(Scales, s => w <= s.Width && h <= s.Height && l <= s.Length).Name ?? "past giant";

    /// <summary>
    /// The vehicle's mass (the stats view's: DesignScene.Flight), its centre of mass and its size (m across, up, along). The centre is a
    /// close guess: each body's skin at its stations' middle, each real part (wheels, power, seats) at its place, the rest of the mass
    /// spread with the skin.
    /// </summary>
    private static (double Kg, double[] Com, double[] Size) Mass(ShipDesign d)
    {
        var kg = DesignScene.Flight(d).Kg;
        double[] sum = [0, 0, 0];
        double w = 0;
        double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
        double skin = 0;
        List<(double[] C, double A)> bodies = [];
        foreach (var h in d.Hulls)
        {
            if (h.Stations.Count == 0)
                continue;
            double hw = h.Stations.Max(s => s.P.Max(q => q.H)), ya = h.Stations.Min(s => s.P.Min(q => q.Y)), yb = h.Stations.Max(s => s.P.Max(q => q.Y));
            double za = h.Stations.Min(s => s.Z), zb = h.Stations.Max(s => s.Z);
            for (var c = 0; c < h.Copies; c++)
            {
                var cx = h.CopyX(c);
                (x0, x1) = (Math.Min(x0, cx - hw), Math.Max(x1, cx + hw));
                var a = DesignStats.SkinArea(h);
                bodies.Add(([cx, h.Y + (ya + yb) * 0.5, h.Z + (za + zb) * 0.5], a));
                skin += a;
            }
            (y0, y1, z0, z1) = (Math.Min(y0, h.Y + ya), Math.Max(y1, h.Y + yb), Math.Min(z0, h.Z + za), Math.Max(z1, h.Z + zb));
        }
        var parts = 0.0;
        foreach (var p in d.Pieces)
        {
            if (d.Hull(p.Hull) is not { } h || DesignRealParts.Of(p.Kind) is null || DesignRealParts.Kg(p) is not (var pk and > 0))
                continue;
            foreach (var at in Placement.Places(h, p))
            {
                for (var i = 0; i < 3; i++)
                    sum[i] += at.O[i] * pk;
                w += pk;
                parts += pk;
            }
        }
        var rest = Math.Max(0, kg - parts);
        if (skin > 0)
            foreach (var (c, a) in bodies)
                for (var i = 0; i < 3; i++)
                    sum[i] += c[i] * rest * a / skin;
        w += skin > 0 ? rest : 0;
        double[] com = w > 0 ? [sum[0] / w, sum[1] / w, sum[2] / w] : [0, 0, 0];
        double[] size = x1 > x0 ? [x1 - x0, y1 - y0, z1 - z0] : [0, 0, 0];
        return (Math.Max(kg, parts), com, size);
    }

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        /// <summary>
        /// The Vehicle Designer's rules, read from what the design draws: wheels to stand on, each hub's load against its rating, ground clearance
        /// under the body, tip-over across and along on the wheels' footprint, a driver's seat, power and fuel, and its size class. None for a ship.
        /// </summary>
        public override void Check(ShipDesign d, DesignScene.Check c)
        {
            if (!d.Ground)
                return;
            // The wheels' contacts: each copy's wheel's centre, radius and hub rating.
            List<(Piece P, double[] At, double R, double Load, double Kw)> wheels = [];
            foreach (var p in d.Pieces)
            {
                if (!IsWheel(p.Kind) || d.Hull(p.Hull) is not { } h || DesignRealParts.PartOf(p) is not { } part)
                    continue;
                var r = DesignRealParts.WheelRadius(part);
                var (load, kw) = DesignRealParts.HubRating(part);
                foreach (var w in Placement.Places(h, p))
                    if (DesignRealParts.WheelStand(p, w) is { } st)
                    {
                        wheels.Add((p, st.Wheel, r, load, kw));
                        if (!st.Side)
                            c.Issues.Add(new("warn", $"The {p.Kind} is on a roof or a belly: put it on a side, where its hub can stand upright", $"piece:{p.Id}"));
                    }
            }
            var (kg, com, size) = Mass(d);
            if (wheels.Count == 0)
            {
                c.Issues.Add(new("error", "It has no wheels: drop Wheels on its sides (Wheels group) so it stands and drives", "design"));
                return;
            }
            // The ground: the lowest wheel's bottom. Every wheel should touch it (within a few centimetres), or it rocks on three.
            var ground = wheels.Min(w => w.At[1] - w.R);
            foreach (var w in wheels.Where(w => w.At[1] - w.R > ground + Tolerances.WheelTouch).DistinctBy(w => w.P.Id))
                c.Issues.Add(new("warn", $"The {w.P.Kind} stands {w.At[1] - w.R - ground:0.00} m clear of the ground the lowest wheel sets: move it down, or it carries nothing", $"piece:{w.P.Id}",
                    Fit: Fit.Near(w.At[1] - w.R - ground, Tolerances.WheelTouch, "m off the ground", true, w.At, w.R)));
            // Load: the vehicle's mass shared over its wheels against each hub's rating.
            var share = kg / wheels.Count;
            foreach (var w in wheels.Where(w => w.Load > 0 && share > w.Load).DistinctBy(w => w.P.Id))
                c.Issues.Add(new("warn", $"Each wheel carries about {share / 1000:0.0} t, past its hub's {w.Load / 1000:0.#} t: its spring bottoms out. Add wheels, use Heavy wheels or lighten it", $"piece:{w.P.Id}",
                    Fit: Fit.Near(share / 1000, w.Load / 1000, "t", true, w.At, w.R)));
            // Ground clearance: the body's lowest point between its wheels.
            var (lo, hi) = (wheels.Min(w => w.At[2]), wheels.Max(w => w.At[2]));
            var keel = double.MaxValue;
            foreach (var h in d.Hulls)
                foreach (var s in h.Stations)
                    if (h.Z + s.Z >= lo - 0.01 && h.Z + s.Z <= hi + 0.01)
                        keel = Math.Min(keel, h.Y + s.P.Min(q => q.Y));
            if (keel < double.MaxValue && keel - ground < Tolerances.VehicleClearance)
                c.Issues.Add(new("warn", $"The body is {Math.Max(0, keel - ground):0.00} m off the ground between its wheels (at least {Tolerances.VehicleClearance:0.00}): raise the body or use bigger wheels", "design",
                    Fit: Fit.Over(Math.Max(0, keel - ground), Tolerances.VehicleClearance, "m", false, wheels.Select(w => new[] { w.At[0], ground, w.At[2] }), 0.2)));
            // Tip-over: the centre of mass over the wheels' footprint.
            var (x0, x1) = (wheels.Min(w => w.At[0]), wheels.Max(w => w.At[0]));
            var up = Math.Max(0.05, com[1] - ground);
            double across = Math.Atan2(Math.Min(com[0] - x0, x1 - com[0]), up) * 180 / Math.PI, along = Math.Atan2(Math.Min(com[2] - lo, hi - com[2]), up) * 180 / Math.PI;
            if (across < Tolerances.VehicleTip)
                c.Issues.Add(new("warn", $"It tips over sideways at {Math.Max(0, across):0} degrees (its centre of mass {up:0.0} m up, its wheels {x1 - x0:0.0} m apart): set them wider or keep it lower", "design",
                    Fit: Fit.Over(Math.Max(0, across), Tolerances.VehicleTip, "deg", false, wheels.Select(w => w.At), 0.3)));
            if (along < Tolerances.VehicleTip)
                c.Issues.Add(new("warn", $"It tips over end to end at {Math.Max(0, along):0} degrees: spread its wheels along it", "design",
                    Fit: Fit.Over(Math.Max(0, along), Tolerances.VehicleTip, "deg", false, wheels.Select(w => w.At), 0.3)));
            // Driving: a seat with the Helm role, and something that gives the hubs power.
            if (!d.Pieces.Any(p => DesignSeats.IsSeat(p.Kind) && p.Role == "Helm"))
                c.Issues.Add(new("error", "It has no driver's seat: put a Seat in a room and give it the Helm role", "design"));
            var power = d.Pieces.Count(p => p.Kind is Battery or Genset || p.Kind == "Battery bank");
            if (power == 0)
                c.Issues.Add(new("error", "Nothing gives its hub motors power: add a Battery pack or a Genset (Wheels group)", "design"));
            if (d.Pieces.Any(p => p.Kind == Genset) && !d.Pieces.Any(p => p.Kind == Tank || p.Kind.StartsWith("Fuel tank", StringComparison.Ordinal)))
                c.Issues.Add(new("warn", "Its genset has no fuel tank to burn from: add a Fuel tank", "design"));
            // Size class: what the body styles call it, and past the giant class a note.
            var (bw, bh, bl) = (size[0], size[1], size[2]);
            if (Array.Find(Scales, s => bw <= s.Width && bh <= s.Height && bl <= s.Length) is not { Name: not null })
                c.Issues.Add(new("warn", $"At {bw:0.0} x {bh:0.0} x {bl:0.0} m it is past the giant class ({Scales[^1].Width:0} m wide, {Scales[^1].Height:0} m tall, {Scales[^1].Length:0} m long): too big for the ground", "design"));
        }
    }
}
