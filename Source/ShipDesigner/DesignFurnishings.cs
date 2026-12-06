namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A ship's interior equipment (Karl, 2026-11-27: "add all of the different parts relevant to ships"): reactors, batteries, life support,
/// tanks, cargo, bunks, lockers, the galley, the heads, the med bay, consoles, benches and racks, each drawn fresh for the designer after
/// the game part it stands for (named in its description), never converted from it. Like the seat (<see cref="DesignSeats"/>, whose
/// socket kind they share) one is dropped on the skin by a room, or linked to one, and stands on that room's floor: a free-standing one at
/// the room's point nearest where it was dropped, a wall one backed onto the room's wall nearest that point, facing in. In the game each is
/// a solid design element (DesignParts.Pieces.cs makes every piece with a mesh one); what they do there comes later.
/// Frame: X across, Y up off the floor, Z the way it faces (a wall one's back is at -<see cref="Fur.Hz"/>, against the wall).
/// </summary>
public static partial class DesignFurnishings
{
    private const string A = PieceKinds.Armour, G = PieceKinds.Gun, P = PieceKinds.Pale, Am = PieceKinds.Amber, Gl = PieceKinds.Glow, Bk = PieceKinds.Black, Bl = PieceKinds.Blue;
    private const string Red = "#c0392b", Green = "#4f9a5a", White = "#dfe5e8", Steel = "#6c737b", Olive = "#5d6448", Wood = "#7a5a3a", Cloth = "#3f4c5a", Water = "#3a7fb0";

    /// <summary>One interior piece: its kind's name and gallery group, half its width (X) and depth (Z), its height, whether it backs onto a
    /// wall, its description and its drawing.</summary>
    public sealed record Fur(string Name, string Group, double Hx, double Hz, double H, bool Wall, string Desc, Action<DesignMesh> Draw)
    {
        /// <summary>
        /// The game's storage part it is (Constructs/Parts/Shelves), or null: in a spawned ship it holds and lists as that part does, its slots
        /// and solid boxes the part's own, scaled by the piece's size (DesignParts.Storage.cs). Its drawing here is that part's boxes, the
        /// part's footprint centred on the piece's floor point.
        /// </summary>
        public string? Store { get; init; }

        /// <summary>Where the game part's origin stands in the piece's frame (at Size 1); null: the part's footprint centred on the floor point, its foot on the floor.</summary>
        public double[]? StoreAt { get; init; }

        /// <summary>A Storage Volume's box, inside its walls, in the piece's frame at Size 1 ([x0, y0, z0, x1, y1, z1]); null: not one.</summary>
        public double[]? StoreBox { get; init; }

        /// <summary>Solid boxes drawn here that the game part doesn't have (a bin's walls and floor), in the piece's frame at Size 1, each [x0, y0, z0, x1, y1, z1].</summary>
        public double[][]? StoreSolids { get; init; }
    }

    /// <summary>The gallery's inside groups, in the order they are shown.</summary>
    public static readonly string[] Groups = ["Crew", "Command", "Power", "Life support", "Tanks", "Cargo", "Storage", "Galley", "Hygiene", "Medical", "Workshop", "Armoury", "Drive room", GardenGroup];

    public static readonly Fur[] All =
    [
        // ---- Power
        // (one Ship reactor takes any Reactor Designer design, sized by it, Sean 2026-12-03: DesignReactors; it replaces Reactor S, M and L,
        // read as it on load. Its sizes here are the stand-in's, drawn where there is no game.)
        new(DesignReactors.Kind, "Power", 1.1, 1.1, 2.4, false, "A modular reactor built from a Reactor Designer design: pick a ready design or one of your own in its panel. It is built as the design's own stacks, steam pipes and radiators, its size the design's. Give it a Reactor room.", StandIn),
        new("Battery bank", "Power", 0.8, 0.3, 1.8, true, "The game's Ship Battery Bank against the wall: 24 MJ for the ship's circuit, kept up by the reactor.", Real),
        new("Power board", "Power", 0.6, 0.18, 2.0, true, "A wall power board (the game's Power Board): breakers and bus bars for the ship's circuits.", Real),
        // ---- Life support
        new("Life support unit", "Life support", 0.7, 0.35, 2.0, true, "A life support unit (the game's Life Support Unit): air, heat and pressure for the rooms round it.", Real),
        new("Oxygen tanks", "Life support", 0.75, 0.25, 1.7, true, "An oxygen bottle (the game's Oxygen Tank): the ship's reserve of air.", Real),
        new("Air scrubber", "Life support", 0.5, 0.3, 1.6, true, "A CO2 scrubber: filter beds behind grilles and a fan on top.", Scrubber),
        new("Gravity generator", "Life support", 1.3, 1.3, 2.2, false, "A deck gravity generator (the game's Gravity Generator): a ring of coils over a lit core.", Real),
        // ---- Tanks
        new("Fuel tank S", "Tanks", 0.8, 0.8, 1.9, false, "A 1.4 m upright fuel tank in its frame (after the Small Fluid Tank).", m => UprightTank(m, 0.7, 1.9, Am)),
        new("Fuel tank L", "Tanks", 1.4, 1.4, 3.0, false, "A 2.6 m upright fuel bunker in its frame (after the Large Fluid Bunker).", m => UprightTank(m, 1.3, 3.0, Am)),
        new("Water tank", "Tanks", 0.7, 1.3, 1.5, false, "A water tank (the game's Fluid Tank).", Real),
        // ---- Cargo
        new("Container 1 m", "Cargo", 0.5, 0.5, 1.0, false, "A 1 m standard container (the game's Standard Container 1m).", Real),
        new("Container 2 m", "Cargo", 1.0, 1.0, 2.0, false, "A 2 m standard container (the game's Standard Container 2m).", Real),
        new("Container 3 m", "Cargo", 1.5, 1.5, 3.0, false, "A 3 m standard container (the game's Standard Container 3m).", Real),
        new("Container cradle", "Cargo", 1.3, 1.3, 0.35, false, "A deck cradle with corner clamps that a 2 m container locks into (the game's Container Cradle 2x2).", Real),
        new("Crate stack", "Cargo", 0.8, 0.6, 1.4, false, "Strapped crates stacked on a pallet (the game's Crate Stack).", Real),
        // ---- Storage (Karl, 2026-11-29: the game's own storage system as pieces): the modular Shelf Bays and the Smart Terminal, each the game part
        new("Shelf bay 0.5", "Storage", 0.25, 0.25, 0.5, true, "A small Shelf Bay: one shelf slot, parts stack in it as they fit (the game's Shelf Bay 0.5).", Real) { Store = "Shelf Bay 0.5" },
        new("Shelf bay 1", "Storage", 0.5, 0.25, 0.5, true, "A Shelf Bay: two shelf slots, parts stack in them as they fit (the game's Shelf Bay 1).", Real) { Store = "Shelf Bay 1" },
        new("Tall shelf bay 1", "Storage", 0.5, 0.25, 1.0, true, "A tall Shelf Bay: four shelf slots on two tiers (the game's Tall Shelf Bay 1).", Real) { Store = "Tall Shelf Bay 1" },
        new("Store rack 1", "Storage", 0.5, 0.5, 1.0, true, "A store-room rack, 1 m: one shelf slot (the game's Medium Shelf Bay 1).", Real) { Store = "Medium Shelf Bay 1" },
        new("Store rack 2", "Storage", 1.0, 0.5, 1.0, true, "A store-room rack, 2 m: two shelf slots (the game's Medium Shelf Bay 2).", Real) { Store = "Medium Shelf Bay 2" },
        new("Store rack 4", "Storage", 2.0, 0.5, 2.0, true, "A store-room rack, 4 m: eight shelf slots on two tiers (the game's Medium Shelf Bay 4).", Real) { Store = "Medium Shelf Bay 4" },
        new("Storage bin", "Storage", BinHx, BinHz, BinH + 0.4, false, "A walled Storage Volume: one bulk material, or loose parts by kind, up to its brim; its hopper's chutes on the back wall (the game's Storage Volume, walled). Its size scales the bin.", StorageBin)
        {
            Store = "Storage Volume",
            StoreAt = [0, BinH + 0.2, -BinHz + 0.2],
            StoreBox = [-BinHx + BinWall, BinWall, -BinHz + BinWall, BinHx - BinWall, BinH, BinHz - BinWall],
            StoreSolids = [.. BinWalls()],
        },
        new("Smart terminal", "Storage", 0.49, 0.39, 1.38, true, "A Smart Terminal: its screen lists every shelf and rack on the ship, and pulls an item to its tray or your hands (the game's Smart Terminal; in a spawned ship it is chuted to every store aboard).", Real) { Store = "Smart Terminal" },
        // ---- Crew
        new("Bunk", "Crew", 1.05, 0.45, 1.9, true, "A crew bunk against the wall (the game's Bunk): a berth for the crew, and where you wake.", Real),
        new("Crash couch", "Crew", 0.45, 1.05, 1.0, false, "An acceleration couch, padded and harnessed (the game's Crash Couch).", Real),
        new("Locker", "Crew", 0.3, 0.25, 1.9, true, "A crew locker (the game's Locker).", Real),
        new("Suit locker", "Crew", 0.5, 0.35, 2.1, true, "A space suit locker with a glass front (the game's Space Suit Locker).", Real),
        new("MMU dock", "Crew", 0.6, 0.4, 1.8, true, "A wall dock for a manoeuvring pack (the game's MMU Dock).", Real),
        new(CrewConsole, "Crew", 0.55, 0.22, 1.8, true, "The crew console: the ship's roster and its articles. Use it to see your hands, and, docked at a station, to sign on people looking for a berth (docs/sandbox/crew.md). Each hand wants a bunk, food and water from the hold, and a share of the take.", CrewConsoleDraw),
        new(CrewBench, "Crew", 0.6, 0.4, 1.4, true, "The crew hiring bench, for debugging crew (docs/sandbox/crew.md \"The crew hiring bench\"): the crew console's panel and a Debug tab. Hire anyone from any power, free and anywhere, fire, kill and heal hands, set their skill, experience, morale and loyalty, put them at any station, turn their bodies off and on, and run a crew day. Works for the host or in Creative.", CrewBenchDraw),
        // ---- Command
        new(DesignArmour.Console, "Command", 0.6, 0.15, 1.6, true, "A utilities console in the wall: eight numbered buttons (1 to 4 on the top row, 5 to 8 below). Each armour plate set to a button is worked by it: a press has their rams push them out, another lets them go. Each button is also an output, on or off, to wire to anything (the game's Utilities Console).", Real),
        new("Chart table", "Command", 0.8, 0.5, 1.0, false, "A lit chart table for plotting (the game's Chart Table).", Real),
        new("Engineer's panel", "Command", 0.8, 0.2, 1.9, true, "A wall panel of gauges for the ship's systems (the game's Engineer's Panel): it reads the circuit's charge.", Real),
        new(SensorConsole, "Command", 0.6, 0.4, 1.4, true, "A sensor operator's console: a sweep screen and a track board, and a stool. Sit at it for the radar scope; its own 10 km set locks a contact for the missiles with no Fire Director (the game's Sensor Console).", Real),
        new("Gunnery console", "Command", 0.6, 0.4, 1.4, true, "A gunnery console with a sight screen and arming switches (the game's Gunnery Console).", Real),
        new(CommsConsole, "Command", 0.6, 0.4, 1.4, true, "A comms desk: a handset, a set of dials and a screen. A long-range radio sender: what is wired into it goes out on its channel to 50 km (the game's Comms Console).", Real),
        // ---- Galley
        new("Mess table", "Galley", 1.2, 0.95, 0.9, false, "A mess table with a bench either side (the game's Ship Mess Table).", Real),
        new("Galley range", "Galley", 0.9, 0.35, 1.9, true, "A galley counter with its hob and a hood (the game's Ship Galley Range).", Real),
        new("Coffee station", "Galley", 0.4, 0.3, 1.2, true, "A coffee machine on its counter (the game's Galley Coffee Station).", Real),
        // ---- Hygiene
        new("Toilet", "Hygiene", 0.25, 0.35, 0.9, true, "A vacuum toilet (the game's Ship Toilet).", Real),
        new("Shower", "Hygiene", 0.45, 0.45, 2.1, true, "A shower stall with a screen (the game's Shower Stall).", Real),
        new("Basin", "Hygiene", 0.3, 0.25, 1.4, true, "A wash basin with a mirror over it (the game's Ship Basin).", Real),
        // ---- Medical
        new("Med bed", "Medical", 0.5, 1.1, 1.5, false, "A treatment bed (the game's Medical Station): it heals whoever lies in it.", Real),
        new("Medicine cabinet", "Medical", 0.4, 0.18, 1.8, true, "A wall cabinet of medicine (the game's Medicine Cabinet).", Real),
        // ---- Workshop
        new("Repair bench", "Workshop", 1.0, 0.4, 1.8, true, "A work bench (the game's Repair Station).", Real),
        new("Tool rack", "Workshop", 0.8, 0.1, 1.8, true, "A wall tool board (the game's Tool Rack).", Real),
        // ---- Armoury
        new("Gun rack", "Armoury", 0.7, 0.2, 1.8, true, "A locked rack of long guns (the game's Gun Rack).", Real),
        new("Ammo crates", "Armoury", 0.7, 0.45, 1.0, false, "An ammunition crate (the game's Ammo Crate).", Real),
        // ---- Drive room
        new("Jump drive", "Drive room", 1.8, 1.8, 3.2, false, "A jump drive (the game's Jump Drive): it jumps the ship between systems.", Real),
        // ---- Hydroponics (Karl, 2026-11-29: DesignFurnishings.Hydroponics.cs)
        .. Gardens,
    ];

    /// <summary>The interior kinds as piece kinds, appended to <see cref="PieceKinds.All"/> (the seat's socket: they stand in a room).</summary>
    public static PieceKind[] Kinds => [.. All.Select(f => new PieceKind(f.Name, f.Group, "skin", "seat", "any room",
        f.Desc + (f.Wall ? " Drop it by a room: it stands against the room's nearest wall." : " Drop it by a room: it stands on the room's floor."), f.Draw))];

    /// <summary>A piece built as the game's own part (DesignRealParts): the designer draws the part's own shape, never a drawing of its own.</summary>
    private static void Real(DesignMesh m)
    {
    }

    public static Fur? Of(string kind) => Array.Find(All, f => f.Name == kind);

    public static bool Is(string kind) => Of(kind) is not null;

    /// <summary>A seat with its console as a footprint for <see cref="InDoorway"/>: the chair behind its frame's origin, the desk 0.78 m ahead (DesignSeats.Draw).</summary>
    private static readonly Fur SeatFoot = new(DesignSeats.Kind, "Crew", 0.45, 0.6, 1.3, false, "", _ => { });

    /// <summary>The doorway (a door's foot, or a hatch or shaft through the floor or ceiling) whose clearance an interior piece's footprint
    /// takes, or null: a person needs the door's width and 0.9 m in from its wall (2026-11-27: furniture blocked doors in a walk).</summary>
    private static Opening? InDoorway(ShipDesign d, DesignScene.Check c, Piece p, Fur f, Room r, double height)
    {
        if (DesignSeats.PlaceOf(d, p) is not { } w)
            return null;
        int a = 0, l = d.Stacked ? 1 : 2, u = d.Stacked ? 2 : 1;
        var s = Math.Max(0.25, p.Size);
        // Its footprint's box on the plan: the four corners of its frame's X by Z.
        double a0 = double.MaxValue, a1 = double.MinValue, l0 = double.MaxValue, l1 = double.MinValue;
        foreach (var (cx, cz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            double x = cx * f.Hx * s, z = cz * f.Hz * s;
            double pa = w.O[a] + w.X[a] * x + w.Z[a] * z, pl = w.O[l] + w.X[l] * x + w.Z[l] * z;
            (a0, a1, l0, l1) = (Math.Min(a0, pa), Math.Max(a1, pa), Math.Min(l0, pl), Math.Max(l1, pl));
        }
        var floor = w.O[u];
        foreach (var q in c.Doors)
        {
            if (q.IsWindow)
                continue; // (a window's opening)
            var dy = d.Stacked ? floor - q.At[u] : q.At[u] - floor;
            if (DesignScene.IsHole(q) ? dy < -0.5 || dy > height + 0.5 : Math.Abs(dy) > DesignScene.HoleLevel)
                continue; // (a door in this room's walls is at its floor; a hatch or shaft opens in its floor or ceiling)
            // Along its wall, the door's own half; into the room, 0.9 m from the wall (a hole: its half every way).
            double ra = DesignScene.DoorHalf(q), rl = ra;
            if (!DesignScene.IsHole(q))
            {
                var b = d.Box(r);
                var acrossWall = Math.Min(Math.Abs(q.At[a] - b[2 * a]), Math.Abs(q.At[a] - b[2 * a + 1])) < Math.Min(Math.Abs(q.At[l] - b[2 * l]), Math.Abs(q.At[l] - b[2 * l + 1]));
                if (acrossWall) ra = 0.9; else rl = 0.9;
            }
            if (q.At[a] + ra > a0 && q.At[a] - ra < a1 && q.At[l] + rl > l0 && q.At[l] - rl < l1)
                return q;
        }
        return null;
    }

    // ================================================================ drawings
    // (Every box that meets another runs into it by 4 mm or more, so no two faces share a plane; feet stand 4 mm off the floor.)

    /// <summary>A plain body from the floor up, hx by hz, h tall.</summary>
    private static void Body(DesignMesh m, double hx, double hz, double h, string c) => m.Box(-hx, 0.004, -hz, hx, h, hz, c);

    /// <summary>A plate proud of a front face at z (6 mm out, its back 6 mm in).</summary>
    private static void Front(DesignMesh m, double x0, double y0, double x1, double y1, double z, string c) => m.Box(x0, y0, z - 0.006, x1, y1, z + 0.006, c);

    /// <summary>A ship reactor drawn where its design isn't built (the web page has no reactor kit): the old Reactor S's drawing.</summary>
    public static void StandIn(DesignMesh m) => Reactor(m, 0.9, 2.4);

    private static void Reactor(DesignMesh m, double r, double h)
    {
        var plinth = 0.3 * h / 2.4;
        m.Box(-r - 0.2, 0.004, -r - 0.2, r + 0.2, plinth, r + 0.2, A);
        m.Frustum(plinth - 0.01, r, h - 0.35 * r, r, 20, G);
        m.Frustum(h - 0.35 * r - 0.01, r, h, r * 0.55, 20, A);
        for (var y = plinth + 0.25 * h; y < h - 0.5 * r; y += 0.22 * h)
            m.Frustum(y, r + 0.08, y + 0.08 * h, r + 0.08, 20, Am);
        m.Frustum(plinth + 0.12 * h, r + 0.03, plinth + 0.18 * h, r + 0.03, 20, Gl, cap0: false, cap1: false); // its lit window band
        foreach (var sx in new[] { -1, 1 }) // coolant pipes down to the plinth
            m.Box(sx * (r + 0.02) - 0.08, plinth - 0.01, -0.08, sx * (r + 0.02) + 0.08, h - 0.6 * r, 0.08, Steel);
    }

    /// <summary>The crew console's kind (DesignParts.Crew.cs opens the Crew panel from it).</summary>
    public const string CrewConsole = "Crew console";

    /// <summary>The crew hiring bench's kind (DesignParts.Crew.cs: the Crew panel with its Debug tab, UiCrewBench.cs).</summary>
    public const string CrewBench = "Crew hiring bench";

    /// <summary>The sensor and comms desks' kinds (built as the Sensor and Comms Consoles: DesignRealParts.Table).</summary>
    public const string SensorConsole = "Sensor console", CommsConsole = "Comms console";

    private static void CrewBenchDraw(DesignMesh m)
    {
        Desk(m, Gl, 0);
        for (var row = 0; row < 3; row++) // the roster's faces on its screen
            for (var col = 0; col < 4; col++)
            {
                double x = -0.4 + col * 0.22, y = 1.2 - row * 0.1;
                m.Box(x, y - 0.03, -0.288, x + 0.06, y + 0.03, -0.283, White);
                m.Box(x + 0.08, y - 0.01, -0.288, x + 0.17, y + 0.01, -0.283, P);
            }
        for (var k = 0; k < 6; k++) // its debug stripes along the desk's front edge
            m.Box(-0.6 + k * 0.2, 0.782, 0.396, -0.4 + k * 0.2, 0.834, 0.405, k % 2 == 0 ? Am : Bk);
        m.Box(0.2, 0.836, 0.05, 0.5, 0.86, 0.3, Bk); // the card reader's pad
        m.Box(0.3, 0.856, 0.12, 0.4, 0.866, 0.2, Am);
    }

    private static void CrewConsoleDraw(DesignMesh m)
    {
        Body(m, 0.55, 0.12, 1.8, G);
        Front(m, -0.5, 0.95, 0.5, 1.72, 0.12, Bk); // its screen's bezel
        Front(m, -0.46, 0.99, 0.46, 1.68, 0.13, Gl); // the roster on the screen
        for (var row = 0; row < 6; row++)
        {
            var y = 1.6 - row * 0.1;
            m.Box(-0.42, y - 0.02, 0.138, -0.3, y + 0.02, 0.143, White); // a face's tile
            m.Box(-0.26, y - 0.012, 0.138, row % 2 == 0 ? 0.3 : 0.18, y + 0.012, 0.143, P); // a name's line
        }
        m.Box(-0.53, 0.86, -0.1, 0.53, 0.9, 0.22, A); // the writing ledge
        m.Box(0.3, 0.896, 0.06, 0.44, 0.93, 0.16, Bk); // the card reader on it
        m.Box(0.33, 0.926, 0.1, 0.41, 0.936, 0.12, Green);
        Front(m, -0.5, 0.15, 0.5, 0.8, 0.12, A); // the articles' drawer front
        m.Box(-0.1, 0.62, 0.122, 0.1, 0.66, 0.15, Steel); // its pull
    }

    private static void Scrubber(DesignMesh m)
    {
        Body(m, 0.5, 0.3, 1.45, G);
        for (var y = 0.15; y < 1.35; y += 0.4)
        {
            Front(m, -0.44, y, 0.44, y + 0.34, 0.3, A);
            for (var x = -0.38; x < 0.4; x += 0.1)
                m.Box(x, y + 0.04, 0.3, x + 0.04, y + 0.3, 0.32, Bk);
        }
        m.Frustum(1.446, 0.3, 1.6, 0.3, 14, Steel); // its fan housing
        m.Frustum(1.596, 0.24, 1.61, 0.24, 14, Bk);
    }

    private static void UprightTank(DesignMesh m, double r, double h, string band)
    {
        var f = r + 0.1;
        m.Box(-f, 0.004, -f, f, 0.12, f, A);
        m.Frustum(0.116, r, h - 0.3 * r, r, 18, P);
        m.Frustum(h - 0.3 * r - 0.004, r, h - 0.08, r * 0.4, 18, P);
        m.Frustum(h - 0.084, 0.12, h, 0.12, 8, Steel); // its valve
        m.Frustum(0.4 * h, r + 0.02, 0.4 * h + 0.12, r + 0.02, 18, band, cap0: false, cap1: false);
        foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            m.Box(sx * (f - 0.05) - 0.04, 0.116, sz * (f - 0.05) - 0.04, sx * (f - 0.05) + 0.04, 0.6 * h, sz * (f - 0.05) + 0.04, G);
    }

    private const string ShelfPost = "#46525e", ShelfBoard = "#8a6b45", ShelfBrace = "#5a6672", ShelfLip = "#c9a21c";

    // A storage bin at Size 1: 2 x 2 m, 1.2 m to its brim, walls and floor as thick as a walled Storage Volume's (ConstructStoreVolume.WallT)
    private const double BinHx = 1.0, BinHz = 1.0, BinH = 1.2, BinWall = 0.15;

    /// <summary>A storage bin's floor and four walls (the floor 4 mm in from the walls, the walls 4 mm in from each other's faces where they meet).</summary>
    private static IEnumerable<double[]> BinWalls()
    {
        double x = BinHx, z = BinHz, t = BinWall, g = 0.004;
        yield return [-x + t + g, 0, -z + t + g, x - t - g, t, z - t - g]; // the floor
        yield return [-x, 0, -z, -x + t, BinH, z]; // the sides, the length of the bin
        yield return [x - t, 0, -z, x, BinH, z];
        yield return [-x + t + g, 0, -z, x - t - g, BinH - g, -z + t]; // the ends, between them
        yield return [-x + t + g, 0, z - t, x - t - g, BinH - g, z];
    }

    /// <summary>A walled Storage Volume: its floor and walls, and the game part's hopper (a 0.4 m box with its chute plates) on the back wall.</summary>
    private static void StorageBin(DesignMesh m)
    {
        const string Wall = "#5d6660", Floor = "#4a524d", Hop = "#46524a";
        var k = 0;
        foreach (var b in BinWalls())
            m.Box(b[0], b[1], b[2], b[3], b[4], b[5], k++ == 0 ? Floor : Wall);
        m.Box(-BinHx + 0.004, BinH, -BinHz + 0.004, BinHx - 0.004, BinH + 0.03, -BinHz + BinWall - 0.004, ShelfLip); // the back wall's cap
        double y = BinH + 0.2, z = -BinHz + 0.2;
        m.Box(-0.2, y - 0.2 + 0.03, z - 0.2, 0.2, y + 0.2, z + 0.2, Hop); // the hopper (its foot on the cap)
        m.Box(-0.19, y + 0.195, z - 0.07, -0.05, y + 0.215, z + 0.07, "#4f9f5a"); // Chute in
        m.Box(0.05, y + 0.195, z - 0.07, 0.19, y + 0.215, z + 0.07, "#c8863a"); // Chute out
    }

    private static void Desk(DesignMesh m, string screen, int style)
    {
        m.Box(-0.6, 0.004, -0.4, 0.6, 0.78, 0.1, G); // its desk body
        m.Box(-0.6, 0.776, -0.4, 0.6, 0.84, 0.4, A); // the desk top, over the knees
        m.Box(-0.6, 0.836, -0.4, 0.6, 1.4, -0.3, G); // its upright
        Front(m, -0.5, 0.92, 0.5, 1.33, -0.3, Bk);
        Front(m, -0.46, 0.95, style == 3 ? 0.1 : 0.46, 1.3, -0.29, screen);
        if (style == 1)
            m.Frustum(0.836, 0.12, 0.85, 0.12, 12, Gl, cx: 0.3, cz: 0.15); // a track ball
        if (style == 2)
            for (var x = -0.45; x < 0.45; x += 0.15)
                m.Box(x, 0.836, 0.1, x + 0.08, 0.87, 0.18, Red); // arming switches
        if (style == 3)
        {
            m.Box(0.2, 0.95, -0.29, 0.46, 1.3, -0.282, P); // dials
            m.Box(-0.4, 0.836, 0.05, -0.15, 0.9, 0.2, Bk); // the handset
        }
    }

    /// <summary>What this module does in every piece's life: saving, reading, drawing, the page's fields, keys and checks (<see cref="PieceFamily"/>).</summary>
    internal sealed class Family : PieceFamily
    {
        /// <summary>A room's interior pieces: too big for their room (warnings, with the room's size).</summary>
        public override void Check(ShipDesign d, DesignScene.Check c)
        {
            foreach (var p in d.Pieces)
            {
                if (DesignSeats.IsSeat(p.Kind) && DesignSeats.RoomOf(d, p) is { } sr)
                {
                    // A seat and its console in a doorway (2026-12-02: the Horizon Freighter's captain's seat stood in the bridge's door, so
                    // nobody could walk through it): the same warning as an interior piece's.
                    var sb = d.Box(sr);
                    if (InDoorway(d, c, p, SeatFoot, sr, d.Stacked ? sb[5] - sb[4] : sb[3] - sb[2]) is { } sq)
                        c.Issues.Add(new("warn", $"The {p.Role} seat stands in {(DesignScene.IsHole(sq) ? "the way of a hatch or ladder" : "a doorway")} of {DesignScene.Name(sr)}: move or turn it, nobody gets past", $"piece:{p.Id}",
                            Fit: Fit.Region(sq.At, DesignScene.DoorHalf(sq))));
                    continue;
                }
                if (Of(p.Kind) is not { } f || DesignSeats.RoomOf(d, p) is not { } r)
                    continue;
                if ((DesignRealParts.Half(p) ?? DesignReactors.Half(p)) is { } rh)
                    f = f with { Hx = rh.Hx, Hz = rh.Hz, H = rh.H }; // (built as a game part: its own size, DesignRealParts)
                var b = d.Box(r);
                var sd = DesignScene.ShellDepth(r);
                var up = d.Stacked ? b[5] - b[4] : b[3] - b[2];
                var clearUp = Math.Max(0, up - DesignScene.FloorTop(r) - sd);
                double w = Math.Max(0, b[1] - b[0] - (r.ToHull ? 0 : 2 * sd)), l = Math.Max(0, (d.Stacked ? b[3] - b[2] : b[5] - b[4]) - 2 * sd);
                var s = Math.Max(0.25, p.Size);
                var at = PieceFamilies.PlaceOf(d, d.Hull(p.Hull)!, p).O;
                if (f.H * s > clearUp - Tolerances.FitGap)
                    c.Issues.Add(new("warn", $"{p.Kind} is {f.H * s:0.0} m tall and {DesignScene.Name(r)} is {clearUp:0.0} m clear: make it {(DesignRealParts.Is(p.Kind) ? "a smaller size" : "smaller")} or the room taller", $"piece:{p.Id}",
                        Fit: Fit.Near(f.H * s, clearUp - Tolerances.FitGap, "m tall", true, at, Math.Max(f.Hx, f.Hz) * s)));
                else if (2 * Math.Min(f.Hx, f.Hz) * s > Math.Min(w, l) || 2 * Math.Max(f.Hx, f.Hz) * s > Math.Max(w, l))
                    c.Issues.Add(new("warn", $"{p.Kind} doesn't fit on {DesignScene.Name(r)}'s floor ({w:0.0} x {l:0.0} m clear): make it smaller or the room bigger", $"piece:{p.Id}",
                        Fit: Fit.Near(2 * Math.Max(f.Hx, f.Hz) * s, Math.Max(w, l), "m long", true, at, Math.Max(f.Hx, f.Hz) * s)));
                else if (InDoorway(d, c, p, f, r, up) is { } q)
                    c.Issues.Add(new("warn", $"{p.Kind} stands in {(DesignScene.IsHole(q) ? "the way of a hatch or ladder" : "a doorway")} of {DesignScene.Name(r)}: move or turn it, nobody gets past", $"piece:{p.Id}",
                        Fit: Fit.Region(q.At, DesignScene.DoorHalf(q))));
            }
        }
    }
}
