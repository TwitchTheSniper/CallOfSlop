using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Ship fittings the Ship Designer builds as real parts (Sean, 2026-12-02: "where not possible, create functional parts"; brief D of
/// /mnt/project-files/ship-designer-parts/BRIEFS.md). Each was a designer-only piece; each is now a loose part any ship can carry, with the
/// designer's drawing as its shape (drawn at ship scale, the one Sean has seen) and a row in DesignRealParts.Table:
/// <list type="bullet">
/// <item>Ship Fuel Tank S and L: 2,000 and 12,000 L upright tanks in their frames. On a design they feed its drives with no pipes, as the
/// designer's tanks did (Construct.DesignTankWorking); anywhere else a pipe from their Fuel out.</item>
/// <item>Air Scrubber: a small life support unit for one room or a small craft, a quarter of a Life Support Unit's reserve.</item>
/// <item>Sensor Mast: a short-range Long Range Sensor (20 km) on a mast, for the skin, with the sensor's proximity output.</item>
/// <item>Retro Pod: a skin housing whose front plate is a mount for a Drive Nozzle XS, facing along the skin, its train inside: a ship's brake.</item>
/// <item>Crew Console and Crew Hiring Bench: the wall console that opens the Crew panel, and its Creative-only debug desk (DesignParts.Crew.cs).</item>
/// <item>Sensor Console: an operator's seat at a radar desk, its own 10 km set, locking with no Fire Director (ConstructRadar.CanLock).</item>
/// <item>Comms Console: a long-range radio sender at a desk, out to 50 km (ConstructRadio.cs).</item>
/// <item>Hull Radiator: the designer's 4 m fin on the skin, which sheds a design ship's heat (ConstructShipHeat.cs).</item>
/// <item>Utilities Console: eight numbered buttons, eight latched outputs, and the design's armour plates set to each number (LogicInputs.cs).</item>
/// </list>
/// Frame: the foot at y 0, the front +z (the way a design piece faces), the back -z (its "wall" socket). Writes Constructs/Parts/ShipFittings.
/// </summary>
public sealed class ShipFittingParts : IPartGenerator
{
    public string Name => "ship_fittings";

    private const string Out = "Constructs/Parts/ShipFittings";
    private const string Section = "Ship fittings", Group = "Ship";
    // (the designer's colours: PieceKinds)
    private const string Armour = "#2f3237", Gun = "#4b5058", Pale = "#b8bdc4", Amber = "#d9a23d", Glow = "#a9dcff", Black = "#16181b", Steel = "#6c737b",
        Green = "#4f9a5a", White = "#dfe5e8", Hazard = "#d8a628";

    /// <summary>The tanks: name, radius, height, litres, mass and health.</summary>
    public static readonly (string Name, double R, double H, int Litres, double Mass, double Health)[] Tanks =
    [
        ("Ship Fuel Tank S", 0.7, 1.9, 2_000, 260, 900),
        ("Ship Fuel Tank L", 1.3, 3.0, 12_000, 1_100, 3_000),
    ];

    /// <summary>A Sensor Mast's radar range (m): a fifth of a Long Range Sensor's, for a small craft or a second set.</summary>
    public const int MastRange = 20_000;

    /// <summary>A Hull Radiator's fin area (m2, both sides of its 3.9 x 4 m fin): 7.75 MW shed in vacuum, twice in air.</summary>
    public const double RadiatorArea = 31;

    /// <summary>An Air Scrubber's reserve (units of 0.1 kg: a quarter of a Life Support Unit's 400) and its draw (W).</summary>
    public const int ScrubberHolds = 100, ScrubberWatts = 1_000;

    private static double[] P(double x, double y, double z) => [x, y, z];

    private static void Solid(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string color, string finish) =>
        p.Add(Box(P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)), color, shape: Kw(("finish", finish))));

    private static void Look(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string color, string finish, bool glow = false)
    {
        var shape = glow ? Kw(("glow", true), ("paintable", false)) : Kw(("finish", finish));
        p.Add(Box(P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)), color, detail: true, shape: shape));
    }

    private static void Hidden(Part p, double x0, double y0, double z0, double x1, double y1, double z1) =>
        p.Add(Box(P(x0, y0, z0), P(x1, y1, z1), hidden: true));

    /// <summary>A round piece standing up (y) at (x, z), from y0 to y1; taper: the top's share of r.</summary>
    private static void Up(Part p, double x, double z, double r, double y0, double y1, string color, string finish, double taper = 1, int segments = 18, bool glow = false, double inner = 0) =>
        WeaponLook.Cyl(p, 1, [x, 0, z], r, y0, y1, color, finish, inner: inner, taper: taper, segments: segments, glow: glow);

    private static Part Fitting(string name, string desc, string role = "frame", string color = Armour, string tool = "wrench") =>
        new(name, Small, Section, desc, role: role, tool: tool, material: "steel", color: color, group: Group);

    private static void FloorSockets(Part p, double hx, double hz, double h)
    {
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("top", [0, Math.Round(h, 2), 0], "+y");
        p.Sock("wall", [0, 0.125, -hz], "-z");
        p.Sock("+x", [hx, Math.Round(h / 2, 2), 0], "+x");
        p.Sock("-x", [-hx, Math.Round(h / 2, 2), 0], "-x");
    }

    // ---- tanks

    /// <summary>An upright fuel tank in its frame (the designer's UprightTank): a plinth, the shell and its dome, a band, four corner posts and a valve.</summary>
    private static Part Tank((string Name, double R, double H, int Litres, double Mass, double Health) t)
    {
        var (r, h) = (t.R, t.H);
        var f = r + 0.1;
        var p = Fitting(t.Name, $"An upright ship's fuel tank in its frame, {t.Litres:N0} L. On a ship from the Ship Designer it feeds every drive aboard with no pipes laid; elsewhere run a pipe from its Fuel out. A hit holes it.",
            role: "fueltank", color: Pale, tool: "welder");
        Solid(p, -f, 0, -f, f, 0.12, f, Armour, "dirty steel"); // the plinth
        var s = r * 0.7;
        Hidden(p, -s, 0.12, -s, s, h - 0.08, s); // (the shell's solid, inside its round)
        Up(p, 0, 0, r, 0.116, h - 0.3 * r, Pale, "painted steel");
        Up(p, 0, 0, r, h - 0.3 * r - 0.004, h - 0.08, Pale, "painted steel", taper: 0.4);
        Up(p, 0, 0, 0.12, h - 0.084, h, Steel, "steel", segments: 8); // its valve
        Up(p, 0, 0, r + 0.02, 0.4 * h, 0.4 * h + 0.12, Amber, "hazard paint", inner: 0.96); // its fuel band
        foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            var (x, z) = (sx * (f - 0.05), sz * (f - 0.05));
            Solid(p, x - 0.04, 0.12, z - 0.04, x + 0.04, 0.6 * h, z + 0.04, Gun, "dirty steel"); // a corner post
        }
        for (var k = 0; k < 4; k++) // hazard chevrons round the plinth's front edge
            Look(p, -f + 0.1 + k * (2 * f - 0.2) / 4, 0.03, f, -f + 0.1 + (k + 0.5) * (2 * f - 0.2) / 4, 0.09, f + 0.012, Hazard, "hazard paint");
        FloorSockets(p, f, f, 0.12);
        p.Set(("fuelTank", Kw(("capacity", t.Litres))), ("ports", Py.L(BigDriveParts.PipePort("Fuel out", "out", [f, 0.06, 0], "+x", "fuel"))));
        return p.Stats(t.Mass, t.Health, 10, 4.0);
    }

    // ---- life support

    /// <summary>The Air Scrubber (the designer's Scrubber): a cabinet of three filter beds behind grilles and a fan on its top.</summary>
    private static Part Scrubber()
    {
        var p = Fitting("Air Scrubber", "A small life support unit for one room or a small craft: CO2 filter beds behind grilles and a fan on its top. Works as a Life Support Unit with a quarter of its reserve (10 kg of air). On a ship with power it runs on the circuit's charge. F reads it.",
            color: Gun);
        const double Hx = 0.5, Hz = 0.3, H = 1.45;
        Solid(p, -Hx, 0, -Hz, Hx, H, Hz, Gun, "painted steel");
        for (var y = 0.15; y < 1.35; y += 0.4)
        {
            Look(p, -0.44, y, Hz, 0.44, y + 0.34, Hz + 0.012, Armour, "dirty steel"); // a filter bed's door
            for (var x = -0.38; x < 0.4; x += 0.1)
                Look(p, x, y + 0.04, Hz + 0.012, x + 0.04, y + 0.3, Hz + 0.03, Black, "steel"); // its grille
        }
        Look(p, 0.3, 1.36, Hz, 0.44, 1.42, Hz + 0.016, Green, "", glow: true); // its running lamp
        Up(p, 0, 0, 0.3, H - 0.004, H + 0.15, Steel, "steel", segments: 14); // its fan housing
        Up(p, 0, 0, 0.24, H + 0.146, H + 0.16, Black, "steel", segments: 14);
        Hidden(p, -0.21, H, -0.21, 0.21, H + 0.15, 0.21);
        FloorSockets(p, Hx, Hz, H);
        p.Set(("air", Kw(("kind", "unit"), ("holds", ScrubberHolds))), ("power", ScrubberWatts));
        return p.Stats(70, 250, 4, 3.0);
    }

    // ---- the skin

    /// <summary>The Sensor Mast (the designer's): a footing, a mast and a dish with a lamp over it.</summary>
    private static Part Mast()
    {
        var p = Fitting("Sensor Mast", $"A short-range ship's radar on a 3 m mast: its craft's seats get a scope of ships out to {MastRange / 1000} km (a Long Range Sensor reaches 100). Wire it into a Fire Director to lock one for the missiles. Its output is on while a player is in its range, as the sensor's is.",
            role: "logic", color: Armour);
        Solid(p, -0.21, 0, -0.21, 0.21, 0.3, 0.21, Armour, "dirty steel"); // the footing's solid
        Up(p, 0, 0, 0.3, 0, 0.3, Armour, "dirty steel", taper: 0.67, segments: 8);
        Solid(p, -0.06, 0.3, -0.06, 0.06, 2.6, 0.06, Gun, "painted steel"); // the mast's solid
        Up(p, 0, 0, 0.09, 0.3, 2.6, Gun, "painted steel", taper: 0.8, segments: 8);
        Up(p, 0, 0, 0.9, 2.6, 3.0, Pale, "painted steel", taper: 0.11, segments: 16); // the dish, opening up
        Hidden(p, -0.6, 2.7, -0.6, 0.6, 3.0, 0.6);
        Up(p, 0, 0, 0.08, 2.996, 3.2, Amber, "", segments: 8, glow: true); // its lamp
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Set(("logic", Kw(("kind", "proximity"), ("settings", Py.L(60)), ("labels", Py.L("60 m")))),
            ("config", Py.L(Kw(("key", "radius"), ("label", "Range"), ("group", "Sensor"), ("unit", "m"), ("min", 5), ("max", 300), ("step", 5), ("tooltip", "How far its player sensing reaches."), ("default", 120)))),
            ("radar", Kw(("range", MastRange))), ("power", 300));
        return p.Stats(120, 300, 6, 3.0);
    }

    /// <summary>
    /// The Retro Pod (the designer's Retro drive's housing): an armoured box on the skin, 1 m across, its front plate (+z) a mount with a hole
    /// for a Drive Nozzle XS facing along the skin (its "mount" socket), the nozzle's train (a Reaction Chamber XS and a Fuel Injector XS) welded
    /// on behind it inside, through the hole. A rounded tail closes its back.
    /// </summary>
    private static Part RetroPod()
    {
        var p = Fitting("Retro Pod", "A housing on the skin for a small brake drive: weld a Drive Nozzle XS to its front plate's mount, facing ahead, and the nozzle's Reaction Chamber XS and Fuel Injector XS on behind it, inside, through the plate's hole. What a ship stops on.",
            color: Armour, tool: "welder");
        const double Hx = 0.5, H = 0.9, Z0 = -1.0, Z1 = 1.0, W = 0.06, Hole = 0.36, Cy = 0.45;
        Solid(p, -Hx, 0, Z0, Hx, W, Z1 - W, Armour, "painted plating"); // the floor
        Solid(p, -Hx, H - W, Z0, Hx, H, Z1 - W, Armour, "painted plating"); // the roof
        foreach (var sx in new[] { -1.0, 1.0 })
            Solid(p, sx * (Hx - W), W, Z0, sx * Hx, H - W, Z1 - W, Armour, "painted plating"); // a side
        Solid(p, -Hx + W, W, Z0, Hx - W, H - W, Z0 + W, Armour, "painted plating"); // the back
        // The front plate, round its hole.
        Solid(p, -Hx, 0, Z1 - W, Hx, Cy - Hole, Z1, Gun, "dirty steel");
        Solid(p, -Hx, Cy + Hole, Z1 - W, Hx, H, Z1, Gun, "dirty steel");
        foreach (var sx in new[] { -1.0, 1.0 })
            Solid(p, sx * Hole, Cy - Hole, Z1 - W, sx * Hx, Cy + Hole, Z1, Gun, "dirty steel");
        WeaponLook.Cyl(p, 2, [0, Cy, 0], Hole + 0.08, Z1 + 0.003, Z1 + 0.04, Steel, "dirty steel", inner: Math.Round(Hole / (Hole + 0.08), 3), segments: 20); // the mount ring
        foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
            Look(p, sx * (Hx - 0.1), Cy + sy * (Hole + 0.01), Z1, sx * (Hx - 0.02), Cy + sy * (Hole + 0.07), Z1 + 0.012, Hazard, "hazard paint");
        // The tail fairing and its seams.
        WeaponLook.Cyl(p, 2, [0, Cy, 0], 0.42, Z0 - 0.4, Z0 + 0.004, Gun, "painted plating", taper: 0.5, segments: 16, sign: -1);
        for (var z = Z0 + 0.5; z < Z1 - 0.2; z += 0.5)
            Look(p, -Hx - 0.012, H - 0.004, z - 0.02, Hx + 0.012, H + 0.012, z + 0.02, Black, "steel"); // a strap over the roof
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("mount", [0, Cy, Z1], "+z");
        // A works mount (brief E, 2026-12-03): the nozzle on its front plate finds its train through it as a bell on a Hull Mount does
        // (ConstructWorks.FindMount), so the brake drive's chamber and injector serve it; serviced from outside, as a nacelle's.
        p.Set(("worksPiece", Kw(("kind", "mount"), ("service", "outside"))));
        return p.Stats(260, 900, 30, 4.0);
    }

    // ---- crew

    /// <summary>The Crew Console (the designer's): a slim wall cabinet with the roster on its screen.</summary>
    private static Part CrewConsole()
    {
        var p = Fitting("Crew Console", "The ship's roster and its articles: F opens the Crew panel. See your hands and, docked at a station, sign on people looking for a berth. Each hand wants a bunk, food and water from the hold, and a share of the take.",
            color: Gun);
        const double Hx = 0.55, Hz = 0.12, H = 1.8;
        Solid(p, -Hx, 0, -Hz, Hx, H, Hz, Gun, "painted steel");
        Look(p, -0.5, 0.95, Hz, 0.5, 1.72, Hz + 0.012, Black, "steel"); // its screen's bezel
        Look(p, -0.46, 0.99, Hz + 0.012, 0.46, 1.68, Hz + 0.02, Glow, "", glow: true); // the roster
        for (var row = 0; row < 6; row++)
        {
            var y = 1.6 - row * 0.1;
            Look(p, -0.42, y - 0.02, Hz + 0.02, -0.3, y + 0.02, Hz + 0.026, White, "", glow: true); // a face's tile
            Look(p, -0.26, y - 0.012, Hz + 0.02, row % 2 == 0 ? 0.3 : 0.18, y + 0.012, Hz + 0.026, Pale, "", glow: true); // a name's line
        }
        Look(p, -0.5, 0.5, Hz, 0.5, 0.86, Hz + 0.012, Armour, "dirty steel"); // the articles' drawer
        Look(p, -0.1, 0.66, Hz + 0.012, 0.1, 0.7, Hz + 0.03, Steel, "steel"); // its pull
        FloorSockets(p, Hx, Hz, H);
        return p.Stats(60, 200, 3, 2.0);
    }

    /// <summary>The Crew Hiring Bench (the designer's): a desk with the roster's faces on its screen, debug stripes and a card reader.</summary>
    private static Part CrewBench()
    {
        var p = Fitting("Crew Hiring Bench", "For debugging crew (Creative only): F opens the Crew panel with a Debug tab. Hire anyone from any power, free and anywhere; fire, kill and heal hands; set their skill, morale and loyalty; put them at any station; run a crew day. Works for the host or in Creative.",
            color: Gun);
        Solid(p, -0.6, 0, -0.4, 0.6, 0.78, 0.1, Gun, "painted steel"); // its desk body
        Solid(p, -0.6, 0.78, -0.4, 0.6, 0.84, 0.4, Armour, "dirty steel"); // the desk top
        Solid(p, -0.6, 0.84, -0.4, 0.6, 1.4, -0.3, Gun, "painted steel"); // its upright
        Look(p, -0.5, 0.92, -0.3, 0.5, 1.33, -0.288, Black, "steel");
        Look(p, -0.46, 0.95, -0.288, 0.46, 1.3, -0.28, Glow, "", glow: true);
        for (var row = 0; row < 3; row++) // the roster's faces on its screen
            for (var col = 0; col < 4; col++)
            {
                double x = -0.4 + col * 0.22, y = 1.2 - row * 0.1;
                Look(p, x, y - 0.03, -0.28, x + 0.06, y + 0.03, -0.274, White, "", glow: true);
                Look(p, x + 0.08, y - 0.01, -0.28, x + 0.17, y + 0.01, -0.274, Pale, "", glow: true);
            }
        for (var k = 0; k < 6; k++) // its debug stripes along the desk's front edge
            Look(p, -0.6 + k * 0.2, 0.79, 0.4, -0.4 + k * 0.2, 0.83, 0.412, k % 2 == 0 ? Amber : Black, "hazard paint");
        Look(p, 0.2, 0.84, 0.05, 0.5, 0.864, 0.3, Black, "steel"); // the card reader's pad
        Look(p, 0.3, 0.864, 0.12, 0.4, 0.88, 0.2, Amber, "", glow: true);
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("wall", [0, 0.125, -0.4], "-z");
        p.Set(("creativeOnly", true));
        return p.Stats(80, 200, 2, 2.0);
    }

    // ---- command

    /// <summary>A Sensor Console's own radar (m): half a Sensor Mast's, so a mast or a Long Range Sensor still pays.</summary>
    public const int ConsoleRadar = 10_000;

    /// <summary>A Comms Console's longest send (m) and its default: far past a Wireless Sender's 100 m.</summary>
    public const int CommsReach = 50_000, CommsDefault = 20_000;

    /// <summary>The designer's Desk (DesignFurnishings.Desk) with an operator's stool in front: the body, its top, its upright and its screen.</summary>
    private static void Desk(Part p, string screen)
    {
        Solid(p, -0.6, 0, -0.4, 0.6, 0.78, 0.1, Gun, "painted steel"); // its desk body
        Solid(p, -0.6, 0.776, -0.4, 0.6, 0.84, 0.4, Armour, "dirty steel"); // the desk top, over the knees
        Solid(p, -0.6, 0.836, -0.4, 0.6, 1.4, -0.3, Gun, "painted steel"); // its upright
        Look(p, -0.5, 0.92, -0.3, 0.5, 1.33, -0.288, Black, "steel"); // the screen's bezel
        Look(p, -0.46, 0.95, -0.288, 0.46, 1.3, -0.28, screen, "", glow: true);
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("wall", [0, 0.125, -0.4], "-z");
    }

    /// <summary>An operator's stool in front of a desk (the sitter faces the screen, -z).</summary>
    private static void Stool(Part p)
    {
        Solid(p, -0.04, 0, 0.71, 0.04, 0.44, 0.79, Steel, "steel"); // its post
        Solid(p, -0.2, 0.42, 0.55, 0.2, 0.48, 0.95, Black, "rubber"); // its seat
        Look(p, -0.22, 0.004, 0.53, 0.22, 0.03, 0.97, Armour, "dirty steel"); // its foot plate
    }

    /// <summary>The Sensor Console (the designer's sensor desk): a seat at a sweep screen with a radar of its own that locks without a Fire Director.</summary>
    private static Part SensorConsole()
    {
        var p = Fitting("Sensor Console", $"A sensor operator's desk and stool. Sit at it for the craft's radar scope; its own set reaches {ConsoleRadar / 1000} km, and further with a Sensor Mast or a Long Range Sensor aboard. Its operator can lock a contact for the missiles with no Fire Director.",
            role: "seat", color: Gun);
        Desk(p, Green);
        for (var k = 0; k < 3; k++) // the sweep's rings on its screen
        {
            var r = 0.06 + k * 0.05;
            Look(p, -r, 1.125 - 0.004, -0.28, r, 1.125 + 0.004, -0.274, White, "", glow: true);
        }
        Look(p, -0.004, 0.98, -0.28, 0.004, 1.27, -0.274, White, "", glow: true); // its sweep line
        WeaponLook.Cyl(p, 1, [0.3, 0, 0.15], 0.12, 0.84, 0.86, Glow, "", segments: 12, glow: true); // a track ball
        Stool(p);
        p.Set(("seat", Kw(("at", Py.L(0, -0.07, 0.75)))), ("radar", Kw(("range", ConsoleRadar))), ("power", 400));
        return p.Stats(90, 220, 3, 2.0);
    }

    /// <summary>The Comms Console (the designer's comms desk): a long-range radio sender, its input sent on a channel out to 50 km.</summary>
    private static Part CommsConsole()
    {
        var p = Fitting("Comms Console", $"A comms desk with a handset and its dials: a long-range radio sender. Wire a signal into it and it sends it on its channel out to {CommsReach / 1000} km; a Wireless Receiver on that channel, on any craft or base, hears it.",
            role: "logic", color: Gun);
        Desk(p, Green);
        Look(p, 0.12, 0.95, -0.284, 0.46, 1.3, -0.272, Pale, "painted steel"); // its dial panel
        for (var k = 0; k < 3; k++)
            WeaponLook.Cyl(p, 2, [0.2 + k * 0.1, 1.15, 0], 0.035, -0.272, -0.25, Black, "rubber", segments: 10); // a dial's knob
        Solid(p, -0.45, 0.84, 0.05, -0.2, 0.9, 0.18, Black, "rubber"); // the handset's cradle
        Look(p, -0.44, 0.9, 0.07, -0.21, 0.95, 0.16, Black, "rubber"); // the handset
        var channel = Kw(("key", "channel"), ("label", "Channel"), ("group", "General"), ("min", 1), ("max", 99), ("step", 1), ("default", 1), ("tooltip", "A sender and a receiver on the same channel talk."));
        var reach = Kw(("key", "radius"), ("label", "Range"), ("group", "General"), ("unit", "m"), ("min", 5), ("max", CommsReach), ("step", 100), ("default", CommsDefault), ("tooltip", "How far it carries."));
        p.Set(("logic", Kw(("kind", "radiotx"))), ("config", Py.L(channel, reach)), ("power", 250));
        return p.Stats(80, 200, 2, 2.0);
    }

    /// <summary>
    /// The Utilities Console (the designer's): a slim wall cabinet with two rows of four guarded buttons, 1 to 4 over 5 to 8. Each button
    /// flips its own output (Data out 1 to 8) and works the design's stand-off armour plates set to its number (LogicInputs.cs).
    /// </summary>
    private static Part UtilitiesConsole()
    {
        var p = Fitting("Utilities Console", "A wall console of eight numbered buttons, 1 to 4 over 5 to 8. Each press flips its button's own output, on or off; wire them to whatever a ship should switch. On a ship from the Ship Designer each also works the armour plates set to its number: a press pushes them out, the next lets them go.",
            role: "logic", color: Gun);
        const double Hx = 0.6, Hz = 0.15, H = 1.6;
        Solid(p, -Hx, 0, -Hz, Hx, H, Hz, Gun, "painted steel");
        Look(p, -0.52, 0.85, Hz, 0.52, 1.5, Hz + 0.006, Armour, "dirty steel"); // the button panel
        Look(p, -0.52, 0.2, Hz, 0.52, 0.75, Hz + 0.006, Steel, "steel"); // its service hatch
        Look(p, -Hx - 0.004, H - 0.04, -Hz - 0.004, Hx + 0.004, H + 0.004, Hz + 0.02, Amber, "hazard paint"); // the hazard band on top
        for (var k = 0; k < 8; k++)
        {
            double x = -0.39 + (k % 4) * 0.26, y = k < 4 ? 1.25 : 0.98;
            Look(p, x - 0.1, y - 0.1, Hz + 0.006, x + 0.1, y + 0.1, Hz + 0.02, Black, "rubber"); // its guard ring
            p.Add(Box(P(x - 0.065, y - 0.065, Hz + 0.02), P(x + 0.065, y + 0.065, Hz + 0.06), k < 4 ? "#c0392b" : Amber, detail: true,
                shape: Kw(("use", true), ("key", ((char)('1' + k)).ToString())))); // the button, its number its key
        }
        FloorSockets(p, Hx, Hz, H);
        var bits = Kw(("key", "value"), ("label", "Buttons on"), ("group", "General"), ("min", 0), ("max", 255), ("step", 1), ("default", 0), ("hidden", true), ("tooltip", "Which buttons are on, a bit each."));
        p.Set(("logic", Kw(("kind", "utilities"))), ("config", Py.L(bits)));
        return p.Stats(50, 200, 3, 2.0);
    }

    /// <summary>The Hull Radiator (the designer's Radiator): a footing on the skin, a fin standing 4 m out and its ribs, shedding the ship's heat.</summary>
    private static Part Radiator()
    {
        var p = Fitting("Hull Radiator", $"A heat radiator fin for a ship's skin, 4 m out: it sheds {RadiatorArea * 0.25:0.##} MW of a Ship Designer ship's heat in space, twice that in air. A ship with too few cuts its reactors and big drive bells back once its heat store fills.",
            color: Armour, tool: "welder");
        Solid(p, -0.3, 0, -2.2, 0.3, 0.3, 2.2, Armour, "dirty steel"); // the footing
        Solid(p, -0.05, 0.28, -2.0, 0.05, 4.2, 2.0, Pale, "painted steel"); // the fin
        for (var z = -1.6; z < 2; z += 0.8)
            Look(p, -0.09, 0.28, z, 0.09, 4.17, z + 0.08, Gun, "dirty steel"); // a rib
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Set(("radiator", Kw(("area", RadiatorArea))));
        return p.Stats(400, 600, 20, 4.0);
    }

    public void Make(PartOutput o)
    {
        var parts = new List<(string, Part)>();
        foreach (var t in Tanks)
            parts.Add(("", Tank(t)));
        parts.Add(("", Scrubber()));
        parts.Add(("", Mast()));
        parts.Add(("", RetroPod()));
        parts.Add(("", CrewConsole()));
        parts.Add(("", CrewBench()));
        parts.Add(("", SensorConsole()));
        parts.Add(("", CommsConsole()));
        parts.Add(("", UtilitiesConsole()));
        parts.Add(("", Radiator()));
        WriteParts(o, Out, parts);
    }
}
