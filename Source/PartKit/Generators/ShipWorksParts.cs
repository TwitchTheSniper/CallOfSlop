using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Ship works (docs/sandbox/design/ship-works.md; Source/Constructs/ConstructWorks.cs): the generic family any ship builds
/// its drives from, in section <c>Ship fittings</c> with names that name no ship, written to Constructs/Parts/ShipWorks.
///
/// A hull drive is a <b>Drive Nozzle</b> on the outer face of a <b>Hull Mount</b> (a piece of armoured hull a head goes
/// through), with its works inside: a <b>Drive Core</b>, a long cylinder bolted to the mount's inner face on the nozzle's axis
/// and running into the ship, then a <b>Fuel Pump</b> and a <b>Coolant Exchanger</b> as the drive grows, each a section of
/// the same cylinder bolted on behind it (Karl, 2026-11-16: the engine goes on inside as one large cylindrical piece). A <b>Drive Nacelle</b> is a hollow housing hung
/// outside on a pylon with the same engine inside, behind its tail plate, mended through its <b>Service Hatch</b> (ship-works.md 15:
/// one engine a bell, joined to its plate, nothing shared, in hulls and in nacelles alike). Each head's "needs" come from
/// Constructs/ShipWorks.json's "drives" table (<see cref="Works.NeedsFor"/>), never picked by hand, and none of these
/// parts gets an Assembling recipe (Karl, 2026-11-16: they are made with the new production system).
///
/// Frames: a head's origin is the mount face it bolts to, its exhaust along +z. A mount's outer face is z 0 (+z, the head's
/// side), its inner face z -0.3. A works piece's origin is the middle of its front face (+z, towards the mount or the section
/// before it), its cylinder along -z on that axis, its saddles' feet at y -(r + <see cref="Saddle"/>).
/// </summary>
public sealed partial class ShipWorksParts : IPartGenerator
{
    public string Name => "ship_works";

    public const string Out = "Constructs/Parts/ShipWorks", Section = "Ship fittings", Group = "Ship";

    private const string Clad = "#6c7378", Cable = "#262829", Steel = "#5a6065", Trim = "#7b8186", Dark = "#34373a", Hazard = "#d8a020", Copper = "#8a5a3a", Glow = "#ffb060", Gauge = "#40e070", Bed = "#5c6057", Chamber = "#98a1a9", RingPlate = "#4d5866", LeafSteel = "#d6dbdf"; // (RingPlate: a Turret Ring's turning plate, a blue-grey no fixed box uses)
    private const double Plate = 0.3; // a mount's thickness

    /// <summary>The three sizes: a letter, and per size the numbers below.</summary>
    private static readonly string[] SizeName = ["S", "M", "L", "XS"]; // (XS, index 3, is a Drive Core only: a small craft's engine, the Shuttle's two)

    // Hull Mount: half its width, mass, health.
    private static readonly double[] MountHalf = [0.75, 1.25, 2.0], MountMass = [500, 1200, 2500], MountHealth = [3000, 6000, 10000];

    // Drive Nozzle: thrust (N), collar radius, bell length, mouth radius, mass, health, spool.
    private static readonly double[] NozForce = [1.5e6, 5e6, 10e6], NozCollar = [0.45, 0.75, 1.05], NozLength = [1.3, 2.0, 2.8], NozMouth = [0.6, 1.0, 1.4], NozMass = [600, 1800, 4000], NozHealth = [3000, 6000, 9000], NozSpool = [1.2, 1.5, 2.0];

    // Drive Core: serves (N), width, height, depth, mass, health.
    public static readonly double[] CoreR = [0.6, 0.85, 1.1, 0.3], CoreD = [1.8, 2.6, 3.2, 1.1];
    private static readonly double[] CoreServes = [2e6, 6e6, 12e6, 3e5], CoreMass = [1500, 3500, 7000, 350], CoreHealth = [4000, 7000, 12000, 1500];
    public const int XS = 3; // the Drive Core XS's index in the Core arrays

    // Fuel Pump (M, L: index 1, 2): serves, width, height, depth, mass, health.
    public static readonly double[] PumpD = [0, 1.0, 1.3];
    private static readonly double[] PumpServes = [0, 6e6, 12e6], PumpMass = [0, 900, 1800], PumpHealth = [0, 2500, 4000];
    public const double ExchangerD = 1.1, Saddle = 0.05; // (a works section stands on saddles this far under its cylinder: its deck socket)

    /// <summary>Where a size's works stack stands: its axis this high over the deck its saddles stand on.</summary>
    public static double AxisOver(int s) => CoreR[s] + Saddle;

    public const double HullBurn = 2.0, NacelleBurn = 2.4; // l/s a MN: a hull drive with its works whole, and one in a nacelle (its smaller core)

    // Turret Ring: the race's radius and height over the deck, the trunk's radius and depth under it, torque (N m), speed (deg/s), mass, health, power (W).
    // TrunkR and TrunkD are the trunk's swept envelope (a barbette's well): TrunkD is also where the Ammo in sits, on the axis.
    public static readonly double[] RingR = [0.5, 0.8, 1.2], RingH = [0.25, 0.32, 0.4], TrunkR = [0.3, 0.5, 0.75], TrunkD = [0.6, 1.0, 1.5];
    // The ring's square bore (half its side), and the Turret Floor's and Turret Trunk's section (thin across the guns, long along
    // them) and segment depth, mass, health (weapon assemblies phase 3). Make checks the section turns inside the bore and the envelope.
    public static readonly double[] RingBore = [0.32, 0.47, 0.70], TrunkT = [0.30, 0.40, 0.60], TrunkL = [0.50, 0.80, 1.20], TrunkSeg = [0.25, 0.45, 0.60];
    public const double NeckOver = 0.05; // (how far over the ring's base a Turret Floor's neck ends)
    public const double Coupling = 0.06; // (the ring's rotary coupling's height over TrunkD: a trunk stack ends 2 cm over it)
    private static readonly double[] FloorMass = [80, 200, 500], FloorHealth = [1500, 3000, 6000], TrunkMass = [60, 150, 400], TrunkHealth = [1500, 3000, 6000];
    internal static readonly int[] RingTorque = [12000, 36000, 100000], RingSpeed = [60, 45, 30];
    private static readonly double[] RingMass = [400, 1200, 3000], RingHealth = [2500, 5000, 9000], RingPower = [20, 40, 80];

    // Autoloader: guns it serves, width, height, depth, mass, health (its height fits its ring's trunk).
    internal static readonly double[] LoaderServes = [1, 2, 4];
    internal static readonly double[] LoaderW = [0.5, 0.8, 1.1], LoaderH = [0.5, 0.8, 1.2], LoaderD = [0.6, 0.9, 1.3], LoaderMass = [300, 700, 1500], LoaderHealth = [1500, 3000, 5000];

    // Reload Hoist S and L: kg of one weapon it lifts, width, height, depth, mass, health, watts (ship-works.md 6).
    private static readonly double[] HoistServes = [400, 3000], HoistW = [0.8, 1.4], HoistH = [1.0, 1.8], HoistD = [1.2, 2.0], HoistMass = [500, 1800], HoistHealth = [2000, 5000], HoistPower = [1500, 4000];

    // Capacitor Bank S/M/L (ship-works.md 8, Karl 2026-11-17: energy guns fire from these only): kJ held, kW the circuit refills it at, width, height, depth, mass, health.
    private static readonly double[] CapKj = [5000, 40000, 150000], CapKw = [400, 1500, 4000], CapW = [0.8, 1.4, 2.0], CapH = [1.0, 1.6, 2.2], CapD = [0.6, 1.0, 1.4], CapMass = [900, 4000, 12000], CapHealth = [1500, 3500, 7000];

    // Laser Emitter S/M/L (ship-works.md 5.4): beam rating (kW), pulses a minute, range (m), its body's width, height, depth and barrel, mass, health.
    // A pulse's damage is the rating times BeamDamagePerKw over the pulses a second, its energy the rating over them (kJ).
    private static readonly double[] BeamKw = [400, 1500, 5000], BeamRange = [400, 600, 900], EmitW = [0.5, 0.75, 1.1], EmitH = [0.35, 0.5, 0.75], EmitD = [0.8, 1.2, 1.7], EmitBarrel = [0.9, 1.4, 2.0], EmitMass = [300, 900, 2500], EmitHealth = [900, 2000, 4500];
    public const double BeamRpm = 120, BeamDamagePerKw = 0.25, PodShare = 0.2; // (a Laser Pod: emitter and generator in one at a fifth of the S's beam)

    // Laser Generator S/M/L: kW of beam it serves (a little over its emitter's), width, height, depth (to its ring's trunk), mass, health.
    private static readonly double[] GenKw = [500, 1800, 6000], GenW = [0.5, 0.8, 1.1], GenH = [0.5, 0.8, 1.2], GenD = [0.6, 0.9, 1.3], GenMass = [400, 1100, 2800], GenHealth = [1500, 3000, 5500];

    private const string Lens = "#ff4030", Coil = "#3a6fa8"; // (a beam's lens; a laser's feed plate)

    private static double[] P(double x, double y, double z) => [x, y, z];

    private static void Solid(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string color, string finish) =>
        p.Add(Box(P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)), color, shape: Kw(("finish", finish))));

    private static void Look(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string color, string finish, bool glow = false)
    {
        var shape = glow ? Kw(("glow", true), ("paintable", false)) : Kw(("finish", finish));
        p.Add(Box(P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)), color, detail: true, shape: shape));
    }

    private static void Hidden(Part p, double x0, double y0, double z0, double x1, double y1, double z1) =>
        p.Add(Box(P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)), hidden: true));

    /// <summary>A cylinder along z, its axis at (x, y): taper is the -z end's share of r (a bell's throat), inner a tube's bore.</summary>
    private static void Cyl(Part p, double x, double y, double r, double z0, double z1, string color, string finish, double taper = 1, double inner = 0, int segments = 16, bool glow = false)
    {
        var shape = Kw(("shape", inner > 0 ? "tube" : "cylinder"), ("segments", segments));
        if (inner > 0)
            shape["inner"] = inner;
        if (taper < 1)
            shape["taper"] = Py.L(Py.Round(taper, 4), Py.Round(taper, 4));
        if (glow)
        {
            shape["glow"] = true;
            shape["paintable"] = false;
        }
        else
            shape["finish"] = finish;
        p.Add(Box(P(x - r, y - r, Math.Min(z0, z1)), P(x + r, y + r, Math.Max(z0, z1)), color, detail: true, shape: shape));
    }

    private static string Desc(string s) => s + " A generic ship fitting: it fits any ship.";

    /// <summary>A cylinder standing along y (a cylinder shape turned up), its axis at (x, z): inner a tube's bore.</summary>
    private static void Up(Part p, double x, double z, double r, double y0, double y1, string color, string finish, double inner = 0, int segments = 16)
    {
        var shape = Kw(("shape", inner > 0 ? "tube" : "cylinder"), ("segments", segments), ("front", "+y"));
        if (inner > 0)
            shape["inner"] = inner;
        shape["finish"] = finish;
        p.Add(Box(P(x - r, Math.Min(y0, y1), z - r), P(x + r, Math.Max(y0, y1), z + r), color, detail: true, shape: shape));
    }

    // ---- the turret ring and its autoloader -------------------------------------------------------------------------

    /// <summary>
    /// A Turret Ring (ship-works.md 5.2; weapon assemblies phase 3): a turntable, an open race round a square bore. Its frame's
    /// origin is the deck's top at its middle: the race stands on the deck (y 0 to its height). A Turret Floor goes on its top and
    /// turns with it; the floor's neck goes down the bore, and the Turret Trunk segments hung under it carry the works, so the trunk
    /// and everything bolted to it turn with the head (Sean 2026-11-29). The Ammo in stays still on the turret's axis under the
    /// trunk, a rotary coupling: a feed into it feeds every gun standing on the ring, with no link across the joint. The ring is a
    /// mount, so works bolted to its trunk serve those guns.
    /// </summary>
    private static Part Ring(int s)
    {
        var (r, h, bore, td) = (RingR[s], RingH[s], RingBore[s], TrunkD[s]);
        var p = new Part($"Turret Ring {SizeName[s]}", Small, Section, Desc($"A turret's ring, {r * 2:0.#} m across and rated {RingTorque[s]} N m. Put a Turret Floor {SizeName[s]} on its top and hang Turret Trunk {SizeName[s]} segments under the floor, down its bore: the trunk turns with the turret, and Autoloaders and ready magazines bolt to its sides. An ammo feed into its Ammo in, on the turret's axis {td:0.#} m under the deck, feeds every gun on it. Signal 1 or -1 turns it, 0 holds."),
            role: "joint", tool: "wrench", material: "steel", color: Steel, group: Group);
        // (the race: four hidden bars round the bore, inside the footprint's square, as a round plug's frame: things pass down the middle)
        var q = 0.7 * r;
        Hidden(p, -q, 0, bore, q, h, r);
        Hidden(p, -q, 0, -r, q, h, -bore);
        Hidden(p, bore, 0, -bore, r, h, bore);
        Hidden(p, -r, 0, -bore, -bore, h, bore);
        Hidden(p, -bore, 0, -bore, bore, 0.02, bore); // (the base socket's face across the bore: a middle box, which placing passes, as a plug's; the floor's neck stops 3 cm over it)
        p.Boxes[^1]!["middle"] = true;
        var open = bore + 0.01; // (the drawn race's inner edge, a centimetre clear of the bore)
        // The look (Neon's styling, Sean 2026-11-30): a dark stepped flange on the deck, a warm brass race recessed between dark lips, a
        // tread-plate turning deck with an index bar (its leaf: it turns with the head, ConstructRender's turntable leaf), round bolt bosses
        // round the flange, the socket kit's thin hazard line and ticks on the fixed rim, and a motor junction box with an amber slew pip.
        // Each band's bore is 3 mm wider than the one under it, so the inner walls of bands that overlap in height never share a plane.
        double In(double rr, double k) => Math.Round((open + 0.003 * k) / rr, 4);
        Up(p, 0, 0, r, 0.003, 0.08, SocketLook.Flange, SocketLook.FlangeFinish, inner: In(r, 0), segments: 24); // (the flange on the deck: the socket kit's metal)
        Up(p, 0, 0, r * 0.92, 0.075, 0.11, WeaponLook.Frame, "dirty steel", inner: In(r * 0.92, 1), segments: 24); // (the race's lower lip)
        Up(p, 0, 0, r * 0.89, 0.105, h - 0.07, WeaponLook.Bronze, "brass", inner: In(r * 0.89, 2), segments: 24); // (the race, recessed between its lips)
        Up(p, 0, 0, r * 0.92, h - 0.075, h - 0.045, WeaponLook.Frame, "dirty steel", inner: In(r * 0.92, 3), segments: 24); // (its upper lip)
        Up(p, 0, 0, r * 0.84, h - 0.05, h - 0.003, RingPlate, "tread plate", inner: In(r * 0.84, 4), segments: 24); // (the turning deck: the joint's leaf, its own colour and not paintable, as every joint's moving side)
        p.Boxes[^1]!["side"] = "leaf";
        p.Boxes[^1]!["paintable"] = false;
        // (the index bar on the deck's rim, ahead (-z), and two tie-down lugs: they show which way the head points; clear of the Turret Floor's disc, 0.8 r)
        WeaponLook.Add(p, P(-0.02, h - 0.01, -r * 0.84), P(0.02, h + 0.012, -r * 0.805), LeafSteel, "steel", side: "leaf");
        WeaponLook.Add(p, P(r * 0.805, h - 0.01, -0.03), P(r * 0.835, h + 0.016, 0.03), LeafSteel, "steel", side: "leaf");
        WeaponLook.Add(p, P(-r * 0.835, h - 0.01, -0.03), P(-r * 0.805, h + 0.016, 0.03), LeafSteel, "steel", side: "leaf");
        // (the socket kit's thin hazard line round the flange's outer edge, and three index ticks across it at -z (ahead), +x and -x; the
        // junction box stands at +z, the fourth way: brief F's look check, 2026-12-03, in place of the striped bumper blocks)
        var flange = new SocketLook.Face((u, v, hh) => P(u, 0.08 + hh, v), "+y");
        var lineR = Math.Round(r - SocketLook.Line * 0.5 - 0.003, 4);
        SocketLook.LineRing(p, flange, 0, 0, lineR, 24);
        var angles = new List<double>();
        foreach (var a in new[] { -Math.PI / 2, 0, Math.PI })
        {
            angles.Add(a);
            SocketLook.Tick(p, flange, lineR * Math.Cos(a), lineR * Math.Sin(a), Math.Cos(a), Math.Sin(a), 0, 2 * r);
        }
        SocketLook.Blank(p, flange, 0, 0, -0.003, 0.012, "top", r: open + 0.01); // (the blanking cover across the bore of an empty ring, 3 mm under the flange's top, its edge 1 cm in under the flange: brief S2)
        var bw = SocketLook.TickSize(2 * r).W;
        // (the pips and bolts on a circle between the race's lip and the line)
        var bc = Math.Round((r * 0.92 + lineR - SocketLook.Line * 0.5) * 0.5, 4);
        // (the size pips on the flange from the keyed side (-x -z), one per size class, stepping back towards -x: the socket kit's, brief S1)
        var pipAngles = new List<double>();
        for (var k = 0; k <= s; k++)
        {
            var a = Math.PI * 1.25 - (k + 0.6) * SocketLook.PipPitch / bc;
            pipAngles.Add(a);
            SocketLook.Pips(p, flange, bc * Math.Cos(a) - SocketLook.PipW * 0.5, bc * Math.Sin(a), 1, 0, 0, 1);
        }
        // (round bolts round the flange, one about every 35 cm, none where a tick, a pip or the junction box stands)
        var bolts = Math.Clamp((int)Math.Round(2 * Math.PI * r / 0.35), 8, 24);
        var boltR = Math.Min(SocketLook.BoltR(r * 2), r * 0.03);
        for (var k = 0; k < bolts; k++)
        {
            var a = k * 2 * Math.PI / bolts;
            var near = angles.Any(b => Math.Abs(Math.IEEERemainder(a - b, 2 * Math.PI)) * bc < bw * 0.5 + boltR + 0.01) || Math.Abs(Math.IEEERemainder(a - Math.PI / 2, 2 * Math.PI)) * r < 0.12
                || pipAngles.Any(b => Math.Abs(Math.IEEERemainder(a - b, 2 * Math.PI)) * bc < 0.05);
            if (near)
                continue;
            SocketLook.BoltAt(p, flange, bc * Math.Cos(a), bc * Math.Sin(a), boltR, 0.018);
        }
        // (the training motor's junction box on the fixed rim at +z (behind the guns), the socket kit's lamp on its outer face)
        var jb = Math.Max(0.07, r * 0.09);
        WeaponLook.Add(p, P(-jb, 0.077, r * 0.93), P(jb, 0.077 + jb * 1.1, r * 0.995), WeaponLook.Frame, "dirty steel");
        SocketLook.Lamp(p, new SocketLook.Face((u, v, hh) => P(u, v, r * 0.995 - 0.004 + hh), "+z"), 0, 0.077 + jb * 0.55, glow: true);
        // (the Ammo in's feed pipe: a short stub straight down from the coupling on the turret's axis, where the ship's feed comes up to it,
        // with a collar at its end: drawn only. On the axis, under the trunk's foot, it is clear of everything that turns with the trunk;
        // a riser to the deck beside the trunk crossed the swept circle of an Autoloader bolted to it: brief F's look check, 2026-12-03)
        var stub = Math.Round(Math.Min(0.25, td * 0.4), 3);
        WeaponLook.Add(p, P(-0.03, -td - stub, -0.03), P(0.03, -td - 0.004, 0.03), WeaponLook.Frame, "dirty steel");
        WeaponLook.Add(p, P(-0.05, -td - stub - 0.004, -0.05), P(0.05, -td - stub + 0.03, 0.05), WeaponLook.Ordnance, "worn paint");
        Solid(p, -0.12, -td, -0.12, 0.12, -td + Coupling, 0.12, WeaponLook.Frame, "dirty steel"); // (the Ammo in's rotary coupling on the axis, under the trunk's foot: the still side, solid so the port leaves its face)
        foreach (var b in p.Boxes)
            if (!b.Has("side"))
                b["side"] = "base"; // (everything but the turning plate stands still with the deck, the hidden race too)
        p.Sock("base", P(0, 0, 0), "-y");
        p.Sock("top", P(0, h, 0), "+y");
        var mid = Math.Round(h / 2, 2);
        p.Sock("race+x", P(r, mid, 0), "+x"); // (the still race's skirt: a training drive's or a sight's, later)
        p.Sock("race-x", P(-r, mid, 0), "-x");
        p.Sock("race+z", P(0, mid, r), "+z");
        p.Sock("race-z", P(0, mid, -r), "-z");
        var speed = RingSpeed[s];
        var torque = RingTorque[s];
        p.Set(("power", RingPower[s]),
            ("joint", Kw(("type", "turntable"), ("axis", "+y"), ("pivot", Py.L(0, Py.Round(h, 4), 0)), ("leaf", "top"), ("speed", speed), ("strength", torque), ("give", 20), ("overloadDamage", 0))),
            ("config", Py.L(
                Kw(("key", "speed"), ("label", "Speed"), ("group", "Motor"), ("unit", "deg/s"), ("min", 0.0), ("max", (double)2 * speed), ("step", 1), ("tooltip", $"How fast it turns: rated {speed} deg/s (0%), from stopped (-100%) to {2 * speed} deg/s (+100%).")),
                Kw(("key", "strength"), ("label", "Torque"), ("group", "Motor"), ("unit", "N m"), ("min", torque / 10.0), ("max", (double)torque), ("step", 100), ("tooltip", $"What it holds, up to {torque} N m.")))),
            ("ports", Py.L(Kw(("name", "Ammo in"), ("type", "feed"), ("dir", "in"), ("at", Py.L(0, Py.Round(-td, 4), 0)), ("face", "-y")))),
            ("worksPiece", Kw(("kind", "mount"))),
            ("collider", "boxes")); // (the race is drawn as tubes: the hidden bars collide)
        return p.Stats(RingMass[s], RingHealth[s], 30);
    }

    /// <summary>
    /// A Turret Floor (weapon assemblies phase 3): the turret's turning floor on its ring's top, the head (a Gun Trunnion and its guns)
    /// on its own top, and a neck of the trunk's section down the ring's bore to its "under" socket, where the Turret Trunk segments
    /// hang. A works piece of kind trunk: everything on it turns with the ring's leaf and belongs to the ring's assembly.
    /// </summary>
    private static Part Floor(int s)
    {
        var (r, h, t, l) = (RingR[s], RingH[s], TrunkT[s], TrunkL[s]);
        const double plate = 0.05;
        var neck = h - NeckOver; // (the neck stops over the ring's base and the middle box across its bore, so its socket never sits on the plug's)
        var p = new Part($"Turret Floor {SizeName[s]}", Small, Section, Desc($"A turret's turning floor: it goes on a Turret Ring {SizeName[s]}'s top and turns with it. Put the turret's Gun Trunnion on its top, and hang Turret Trunk {SizeName[s]} segments under it, down the ring's bore: the trunk and the works on it turn with the guns."),
            role: "frame", tool: "welder", material: "steel", color: Trim, group: Group);
        Hidden(p, -0.55 * r, 0, -0.55 * r, 0.55 * r, plate, 0.55 * r); // (the floor plate: square inside the drawn disc, its corners 0.78 r out)
        Solid(p, -t / 2, -neck, -l / 2, t / 2, 0, l / 2, WeaponLook.Frame, "dirty steel"); // (the neck, down the bore)
        // The look (Neon's styling): a tread-plate deck with a dark rim band, a ring of bolts, an index bar pointing ahead (-z) and two tie-down lugs.
        Up(p, 0, 0, 0.8 * r, 0.003, plate, WeaponLook.Armour, "tread plate", segments: 24); // (the floor: armour green, it turns)
        Up(p, 0, 0, 0.8 * r + 0.004, 0.006, plate - 0.012, WeaponLook.Frame, "dirty steel", inner: Math.Round((0.8 * r - 0.03) / (0.8 * r + 0.004), 4), segments: 24); // (its rim band, under the deck's edge)
        var bolts = Math.Clamp((int)Math.Round(2 * Math.PI * 0.7 * r / 0.35), 8, 16);
        for (var k = 0; k < bolts; k++)
        {
            var a = (k + 0.5) * 2 * Math.PI / bolts;
            Up(p, 0.7 * r * Math.Cos(a), 0.7 * r * Math.Sin(a), 0.018, plate - 0.004, plate + 0.014, WeaponLook.Machined, "steel", segments: 8);
        }
        WeaponLook.Add(p, P(-0.025, plate - 0.004, -0.78 * r), P(0.025, plate + 0.02, -0.5 * r), WeaponLook.Machined, "steel"); // (the index bar)
        foreach (var sx in new[] { -1, 1 })
            WeaponLook.Add(p, P(sx * 0.62 * r - 0.035, plate - 0.004, -0.04), P(sx * 0.62 * r + 0.035, plate + 0.04, 0.04), WeaponLook.Frame, "dirty steel"); // (tie-down lugs)
        p.Sock("base", P(0, 0, 0), "-y");
        p.Sock("top", P(0, plate, 0), "+y");
        p.Sock("under", P(0, Py.Round(-neck, 4), 0), "-y");
        p.Sock("house", P(0, plate, HouseSocketZ(s)), "+y"); // (a Gunhouse's, behind the trunnion's base plate: after "under", so the floor's older socket numbers in saves and blueprints keep their places)
        p.Set(("worksPiece", Kw(("kind", "trunk"))), ("collider", "boxes"));
        return p.Stats(FloorMass[s], FloorHealth[s], 20);
    }

    /// <summary>
    /// A Turret Trunk segment (weapon assemblies phase 3, Sean 2026-11-29): a flat box section, thin across the guns (x), long along
    /// them (z), one segment deep; welded in a stack under a Turret Floor, it turns with the turret, and its flat sides take
    /// Autoloaders and ready magazines bolted flush. A works piece of kind trunk.
    /// </summary>
    private static Part Trunk(int s)
    {
        var (t, l, d) = (TrunkT[s], TrunkL[s], TrunkSeg[s]);
        var p = new Part($"Turret Trunk {SizeName[s]}", Small, Section, Desc($"A segment of a turret's trunk, {t:0.##} x {l:0.##} m and {d:0.##} m deep: hang it under a Turret Floor {SizeName[s]} (or under another segment) and it turns with the turret. Bolt Autoloaders and ready magazines to its sides. The stack ends at most {TrunkD[s] - Coupling - 0.02:0.##} m under the ring's base, over the Ammo in's coupling."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        Solid(p, -t / 2, -d, -l / 2, t / 2, 0, l / 2, WeaponLook.Frame, "dirty steel");
        // The look (Neon's styling, inside the bore's turn: nothing reaches past the ring's drawn race, checked below): painted panels on
        // the broad faces with mounting pads round the works' socket, a bolted seam flange top and bottom on the narrow ends, a grated
        // inspection window down each end showing the brass hoist channel, and corner angles.
        var lip = 0.012; // (how far the seam flanges and the window frame stand off the ends)
        foreach (var sx in new[] { -1, 1 })
        {
            var fx = sx * t / 2;
            WeaponLook.Add(p, P(fx - sx * 0.004, -d + 0.03, -l / 2 + 0.05), P(fx + sx * WeaponLook.ZOff, -0.03, l / 2 - 0.05), WeaponLook.Armour, "painted plating", paintable: true); // (the broad face's panel)
            foreach (var (pz, py) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
                WeaponLook.Add(p, P(fx, -d / 2 + py * d * 0.3 - 0.02, pz * l * 0.32 - 0.03), P(fx + sx * 0.008, -d / 2 + py * d * 0.3 + 0.02, pz * l * 0.32 + 0.03), WeaponLook.Machined, "steel"); // (mounting pads)
            foreach (var sz in new[] { -1, 1 })
                WeaponLook.Add(p, P(fx - sx * 0.03, -d + 0.003, sz * l / 2 - sz * 0.03), P(fx + sx * 0.004, -0.003, sz * l / 2 + sz * 0.004), WeaponLook.Frame, "dirty steel"); // (corner angles)
        }
        foreach (var sz in new[] { -1, 1 })
        {
            var fz = sz * l / 2;
            var hw = Math.Min(t / 2 - 0.05, 0.16);
            foreach (var y0 in new[] { -0.004 - 0.03, -d + 0.004 })
                WeaponLook.Add(p, P(-hw, y0, fz - sz * 0.004), P(hw, y0 + 0.03, fz + sz * lip), WeaponLook.Frame, "dirty steel"); // (the seam flanges)
            var ww = Math.Min(hw - 0.03, 0.07);
            foreach (var gx in new[] { -1, 1 })
                WeaponLook.Add(p, P(gx * ww, -d + 0.05, fz - sz * 0.004), P(gx * (ww * 0.5 + 0.003), -0.05, fz + sz * 0.008), WeaponLook.Grating, "grating"); // (the inspection window's grating, either side of...)
            WeaponLook.Add(p, P(-ww * 0.5, -d + 0.05, fz - sz * 0.004), P(ww * 0.5, -0.05, fz + sz * 0.010), WeaponLook.Bronze, "brass"); // (...the brass hoist channel down its middle)
            WeaponLook.Add(p, P(-ww - 0.02, -d + 0.037, fz - sz * 0.004), P(ww + 0.02, -0.037, fz + sz * 0.006), WeaponLook.Frame, "dirty steel"); // (its frame, set back)
        }
        // (every look box stays inside the circle the bore leaves, 5 mm short of the drawn race's inner edge)
        var reach = 0.0;
        foreach (var bx in p.Boxes)
        {
            var mn = (List<object?>)bx["min"]!;
            var mx = (List<object?>)bx["max"]!;
            var ax = Math.Max(Math.Abs(Py.D(mn[0])), Math.Abs(Py.D(mx[0])));
            var az = Math.Max(Math.Abs(Py.D(mn[2])), Math.Abs(Py.D(mx[2])));
            reach = Math.Max(reach, Math.Sqrt(ax * ax + az * az));
        }
        if (reach > RingBore[s] + 0.005)
            throw new InvalidOperationException($"Turret Trunk {SizeName[s]}: its look reaches {reach:0.000} m from the axis, past the bore's drawn edge ({RingBore[s] + 0.01:0.000} m) less 5 mm");
        var mid = Py.Round(-d / 2, 4);
        p.Sock("top", P(0, 0, 0), "+y");
        p.Sock("bottom", P(0, Py.Round(-d, 4), 0), "-y");
        p.Sock("+x", P(t / 2, mid, 0), "+x");
        p.Sock("-x", P(-t / 2, mid, 0), "-x");
        p.Sock("+z", P(0, mid, l / 2), "+z");
        p.Sock("-z", P(0, mid, -l / 2), "-z");
        p.Set(("worksPiece", Kw(("kind", "trunk"))));
        return p.Stats(TrunkMass[s], TrunkHealth[s], 20);
    }

    // Gun Trunnion S/M (weapon looks, Sean 2026-11-30: "make better versions" of the old hinges for these turrets): the guns it carries
    // side by side (a gun's body 0.32 m across, as the Autocannon's sockets), the trunnion axis's height over its base, the elevation
    // limits (deg), speed (deg/s), torque (N m), mass, health, power (W).
    public const double TrunnionH = 0.5, GunHalf = 0.16, GunUnder = 0.15; // (GunUnder: a gun's bottom socket under its middle, the Autocannon's)
    private static readonly int[] TrunnionGuns = [1, 2], TrunnionSpeed = [60, 45], TrunnionTorque = [5000, 10000];
    private static readonly double[] TrunnionMass = [120, 260], TrunnionHealth = [900, 1800], TrunnionPower = [10, 20];
    public const int TrunnionMin = -10, TrunnionMax = 70;
    private const string CradleTone = WeaponLook.Armour; // (the elevating yoke and tray: armour green, a colour no fixed box of the trunnion uses, so what tilts reads apart from the dark pedestals)

    /// <summary>
    /// A Gun Trunnion (weapon looks, Neon's styling): a turret's elevation hinge, replacing the plain Motor Hinge. Two fixed dark
    /// pedestals on a base plate, with brass bearing caps, carry a trunnion axis across the guns (x) at <see cref="TrunnionH"/>; the
    /// elevating yoke (a tray under the guns, an arm each side, the steel trunnion pins and a toothed elevation arc behind) is the
    /// joint's leaf and turns with the guns (ConstructRender's motor leaf). The first gun goes on its "leaf" socket by its bottom, a
    /// second on that gun's right side: the leaf socket sits off the middle so the pair is centred on the turret's axis.
    /// </summary>
    private static Part Trunnion(int s)
    {
        var n = TrunnionGuns[s];
        var hs = n * GunHalf; // (half the guns' span)
        var (armIn, armOut, pedIn, pedOut) = (hs + 0.01, hs + 0.05, hs + 0.085, hs + 0.165); // (the gap between an arm and its pedestal holds the right side's elevation arc)
        var (hp, seat) = (TrunnionH, TrunnionH - GunUnder);
        var name = $"Gun Trunnion {SizeName[s]}";
        var p = new Part(name, Small, Section, Desc($"A turret's elevation hinge for {(n == 1 ? "one gun" : "two guns side by side")}: stand it on a Turret Floor's top, put the gun on its leaf by the gun's bottom{(n == 2 ? " and the second gun on the first one's right side" : "")}. It lifts them from {TrunnionMin} to {TrunnionMax} deg, rated {TrunnionTorque[s]} N m. Signal 1: up, -1: down, 0: level."),
            role: "joint", tool: "wrench", material: "steel", color: WeaponLook.Frame, group: Group);
        // (the fixed side: a base plate and two pedestals, the only solids)
        Solid(p, -pedOut, 0, -0.2, pedOut, 0.04, 0.2, WeaponLook.Frame, "dirty steel");
        foreach (var sx in new[] { -1, 1 })
            Solid(p, sx * pedIn, 0.04, -0.16, sx * pedOut, hp + 0.08, 0.16, WeaponLook.Frame, "dirty steel");
        Hidden(p, -(n - 1) * GunHalf - 0.05, 0.04, -0.05, -(n - 1) * GunHalf + 0.05, seat, 0.05); // (a hidden post the leaf socket stands on: a socket sits on a solid face, and a joint's solids are all its fixed side)
        foreach (var sx in new[] { -1, 1 })
        {
            // (a brass bearing cap on each pedestal's outer face, its bolts round it, and a striped tab at the pinch gap ahead of it)
            WeaponLook.Cyl(p, 0, P(0, hp, 0), 0.07, sx * (pedOut - 0.004), sx * (pedOut + 0.03), WeaponLook.Bronze, "brass", segments: 16, sign: sx);
            WeaponLook.BoltRing(p, P(sx * (pedOut + 0.03), hp, 0), 0, sx, 0.05, boltRadius: 0.012, height: 0.016, count: 4);
            WeaponLook.HazardStripes(p, P(sx * pedIn, hp + 0.02, -0.176), P(sx * pedOut, hp + 0.074, -0.16), 1, 0.018);
            WeaponLook.BoltRow(p, P(sx * (pedOut - 0.03), 0.04, -0.16), P(sx * (pedOut - 0.03), 0.04, 0.16), 1, 1, pitch: 0.16, boltRadius: 0.014, height: 0.016);
        }
        WeaponLook.Add(p, P(hs - 0.13, 0.036, 0.12), P(hs - 0.004, 0.1, 0.2), WeaponLook.Frame, "dirty steel"); // (the elevation motor's box at the back)
        WeaponLook.StatusPip(p, P(-(pedIn + pedOut) / 2, hp - 0.12, 0.16), 2, 1, WeaponLook.PipReady, 0.026);
        // (the moving side: the yoke under and round the guns, the pins through the pedestals, the elevation arc behind)
        WeaponLook.Add(p, P(-armIn, seat - 0.034, MantletZ0 - 0.004), P(armIn, seat - 0.004, 0.3), CradleTone, "dirty steel", side: "leaf"); // (the tray, 4 mm under the guns, its chin running forward 4 mm into the mantlet so the shield sits on it)
        foreach (var sx in new[] { -1, 1 })
        {
            WeaponLook.Add(p, P(sx * armIn, seat - 0.034, -0.12), P(sx * armOut, hp + 0.12, 0.12), CradleTone, "dirty steel", side: "leaf"); // (an arm)
            WeaponLook.Cyl(p, 0, P(0, hp, 0), 0.04, sx * armOut - sx * 0.004, sx * (pedOut + 0.044), LeafSteel, "steel", segments: 12, sign: sx, side: "leaf"); // (the trunnion pin, round on the axis)
        }
        // (the toothed arc: a sector round the axis behind and under it, from straight back to straight down, outside the right arm)
        const double ArcR = 0.3, ArcIn = 0.75;
        var (lo, hi) = ((y: double.MaxValue, z: double.MaxValue), (y: double.MinValue, z: double.MinValue));
        for (var i = 0; i <= 100; i++)
        {
            var a = (265 + i) * Math.PI / 180;
            foreach (var k in new[] { 1.0, ArcIn })
            {
                var (y, z) = (-Math.Cos(a) * ArcR * k, -Math.Sin(a) * ArcR * k);
                lo = (Math.Min(lo.y, y), Math.Min(lo.z, z));
                hi = (Math.Max(hi.y, y), Math.Max(hi.z, z));
            }
        }
        WeaponLook.Add(p, P(armOut + 0.006, hp + lo.y, lo.z), P(pedIn - 0.007, hp + hi.y, hi.z), LeafSteel, "steel", shape: Kw(("shape", "arc"), ("segments", 10), ("inner", ArcIn), ("angle", 100), ("dir", 315)), side: "leaf");
        Mantlet(p, n, hp);
        foreach (var b in p.Boxes)
            if (!b.Has("side"))
                b["side"] = "base";
        p.Sock("base", P(0, 0, 0), "-y");
        p.Sock("leaf", P(-(n - 1) * GunHalf, seat, 0), "+y");
        var (speed, torque) = (TrunnionSpeed[s], TrunnionTorque[s]);
        p.Set(("power", TrunnionPower[s]),
            ("joint", Kw(("type", "motor"), ("axis", "+x"), ("pivot", Py.L(0, hp, 0)), ("min", TrunnionMin), ("max", TrunnionMax), ("leaf", "leaf"), ("speed", speed), ("strength", torque), ("give", 20), ("overloadDamage", 0))),
            ("config", Py.L(
                Kw(("key", "min"), ("label", "Lowest angle"), ("group", "Limits"), ("unit", "deg"), ("min", (double)TrunnionMin), ("max", (double)TrunnionMax), ("step", 1), ("tooltip", "The far end a signal of -1 turns it to.")),
                Kw(("key", "max"), ("label", "Highest angle"), ("group", "Limits"), ("unit", "deg"), ("min", (double)TrunnionMin), ("max", (double)TrunnionMax), ("step", 1), ("tooltip", "The far end a signal of 1 turns it to.")),
                Kw(("key", "speed"), ("label", "Speed"), ("group", "Motor"), ("unit", "deg/s"), ("min", 0.0), ("max", (double)2 * speed), ("step", 1), ("tooltip", $"How fast it turns: rated {speed} deg/s (0%), from stopped (-100%) to {2 * speed} deg/s (+100%).")),
                Kw(("key", "strength"), ("label", "Torque"), ("group", "Motor"), ("unit", "N m"), ("min", torque / 10.0), ("max", (double)torque), ("step", 50), ("tooltip", $"What it holds, up to {torque} N m.")))),
            ("collider", "boxes"));
        return p.Stats(TrunnionMass[s], TrunnionHealth[s], 25);
    }

    // The mantlet (weapon looks step 3, Neon's styling): an armoured shield across the guns' front, on the trunnion's leaf so it
    // elevates with them. Its back face sits 2 cm ahead of a gun's body (an Autocannon's 0.35 m), and it sweeps clear of the
    // pedestals (they stand within 0.16 m of the axis fore and aft). MantletZ: its back and front; MantletUp/Down: over and under the axis.
    public const double MantletZ0 = -0.5, MantletZ1 = -0.64, MantletUp = 0.19, MantletDown = 0.17; // (its face 2 cm ahead of the gunhouse cheeks' front edge)

    /// <summary>The mantlet's half width for a trunnion carrying <paramref name="n"/> guns.</summary>
    public static double MantletHalf(int n) => n * GunHalf; // (as wide as the guns, so the gunhouse's roof slot is no wider than the guns need)

    /// <summary>
    /// The mantlet's look boxes on a Gun Trunnion's leaf (they turn with it: ConstructRender's leafMoves): a slab with a sloped brow
    /// over it, an armoured sleeve round each barrel standing 1.5 cm proud of both faces, a dark optic slit, (no bolts: the kit's bolts are machined steel, a fixed-side colour). Leaf colours only (no fixed box of the trunnion uses armour green, gunmetal, soot, glass or LeafSteel).
    /// </summary>
    private static void Mantlet(Part p, int n, double hp)
    {
        var w = MantletHalf(n);
        var (y0, y1) = (hp - MantletDown, hp + MantletUp);
        WeaponLook.Add(p, P(-w, y0, MantletZ1), P(w, y1 - 0.05, MantletZ0), CradleTone, "painted plating", side: "leaf"); // (the slab)
        WeaponLook.Add(p, P(-w + 0.004, y1 - 0.05, MantletZ1 + 0.02), P(w - 0.004, y1, MantletZ0), CradleTone, "painted plating",
            shape: Kw(("shape", "wedge"), ("taper", Py.L(1, 0.3)), ("shift", Py.L(0, -0.35)), ("front", "-z")), side: "leaf"); // (the brow, sloping back over the slab)
        for (var k = 0; k < n; k++)
        {
            var gx = -(n - 1) * GunHalf + k * 2 * GunHalf;
            WeaponLook.Cyl(p, 2, P(gx, hp, 0), 0.13, MantletZ0 + 0.015, MantletZ1 - 0.05, WeaponLook.Gunmetal, "dirty steel", inner: 0.66, segments: 16, sign: -1, side: "leaf"); // (the barrel's armoured sleeve)
        }
        if (n < 2)
            return; // (a single gun's mantlet is all sleeve: its sight is the gunhouse's)
        var (sx, sy) = (0.0, hp + 0.1); // (the optic slit, between the pair's sleeves)
        WeaponLook.Add(p, P(sx - 0.05, sy - 0.02, MantletZ1 - 0.004), P(sx + 0.05, sy + 0.02, MantletZ1 + 0.01), WeaponLook.Soot, "soot", side: "leaf"); // (the optic slit's dark backing)
        var lens = Box(P(sx - 0.042, sy - 0.013, MantletZ1 - 0.016), P(sx + 0.042, sy + 0.013, MantletZ1 - 0.002), WeaponLook.Optic, detail: true, glass: true)!;
        lens["finish"] = "glass";
        lens["paintable"] = false;
        lens["side"] = "leaf";
        p.Add(lens);
    }

    // Gunhouse S/M (weapon looks step 3, Neon's styling): the armoured shell round a Gun Trunnion and its guns, on the Turret Floor's
    // "house" socket, so it turns with the ring. Open at the front between its cheeks and over the mantlet (a slot back to SlotBack),
    // so the guns and mantlet elevate through it from TrunnionMin to TrunnionMax. RoofOver: the roof's top over the trunnion axis.
    public const double HouseFront = -0.62, SlotBack = 0.14, HouseWall = 0.04, HouseWallGap = 0.035;
    private static readonly double[] HouseBack = [0.75, 0.95], RoofOver = [0.30, 0.34], HouseMass = [300, 520], HouseHealth = [1500, 2600];

    /// <summary>Where a Turret Floor's "house" socket sits behind its axis (on its hidden plate, behind the trunnion's base plate).</summary>
    public static double HouseSocketZ(int s) => Math.Round(0.5 * RingR[s], 2);

    /// <summary>
    /// A Gunhouse (Neon's sheet 10): side walls, a bustle with a vent grating and a roof hatch, sloped cheeks either side of the mantlet,
    /// a low front plate under it, and a sight head on the roof (Neon's 11: it turns with the turret). Every wall is solid armour,
    /// painted plating a player may paint. All its solids keep clear of the guns, the trunnion and the mantlet's sweep (worked out below).
    /// </summary>
    private static Part Gunhouse(int s)
    {
        var n = TrunnionGuns[s];
        var hp = TrunnionH;
        var pedOut = n * GunHalf + 0.165;
        var wi = pedOut + HouseWallGap; // (the inside of a side wall)
        var wo = wi + HouseWall;
        var slot = MantletHalf(n) + 0.03; // (the slot's half width: the mantlet's (the guns') and 3 cm, so the roof covers all but what lifts through it)
        var roof = hp + RoofOver[s];
        var back = HouseBack[s];
        var zs = HouseSocketZ(s);
        var name = $"Gunhouse {SizeName[s]}";
        var p = new Part(name, Small, Section, Desc($"A turret's armoured gunhouse for a Gun Trunnion {SizeName[s]}: put it on the Turret Floor's house socket (behind the trunnion) and it turns with the turret. Open at the front and over the mantlet, so the guns lift from {TrunnionMin} to {TrunnionMax} deg through it. Its plating takes paint."),
            role: "panel", tool: "welder", material: "steel", color: WeaponLook.Armour, group: Group);
        void Wall(double x0, double y0, double z0, double x1, double y1, double z1, PyDict? shape = null)
        {
            var b = Box(P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)), WeaponLook.Armour, shape: shape ?? Kw())!;
            b["finish"] = "painted plating";
            p.Add(b);
        }
        // (the solids: a floor plate behind the trunnion's base, two side walls, the back, the roof either side of the slot and behind it, the cheeks and the low front plate)
        Hidden(p, -wi, 0, zs - 0.035, wi, 0.03, back - HouseWall); // (the floor plate, hidden so it draws nothing on the Turret Floor's deck; its "base" socket on the underside)
        WeaponLook.Add(p, P(-wi + 0.004, 0.004, zs - 0.031), P(wi - 0.004, 0.026, back - HouseWall - 0.004), WeaponLook.Frame, "tread plate"); // (its drawn top)
        foreach (var sx in new[] { -1, 1 })
        {
            Wall(sx * wi, 0.004, HouseFront + 0.1, sx * wo, roof, back); // (4 mm off the floor's deck)
            Wall(sx * slot, roof - HouseWall, HouseFront + 0.1, sx * (wi - 0.003), roof, back - HouseWall);
            // (a cheek: a sloped glacis down to the front edge, drawn as a wedge, with a hidden box behind its slope for its armour)
            Hidden(p, sx * slot, 0.004, HouseFront + 0.06, sx * (wi - 0.003), roof - HouseWall - 0.003, HouseFront + 0.13);
            var cheek = Box(P(Math.Min(sx * slot, sx * (wi - 0.003)), 0.004, HouseFront), P(Math.Max(sx * slot, sx * (wi - 0.003)), roof - HouseWall - 0.003, HouseFront + 0.13),
                WeaponLook.Armour, detail: true, shape: Kw(("shape", "wedge"), ("taper", Py.L(1, 0.3)), ("shift", Py.L(0, -0.35)), ("front", "-z")))!;
            cheek["finish"] = "painted plating";
            p.Add(cheek);
        }
        Wall(-wo, 0.004, back - HouseWall, wo, roof, back);
        Wall(-slot + 0.003, roof - HouseWall, SlotBack, slot - 0.003, roof, back - HouseWall - 0.003);
        Wall(-slot + 0.003, 0.004, HouseFront + 0.02, slot - 0.003, 0.19, HouseFront + 0.06); // (the low front plate under the mantlet's lowest sweep, 0.22 m at -10 deg)
        // (the look: seam ribs along the roof's edges, lift lugs at its corners, a roof hatch, a vent grating in the bustle's back, a status pip)
        foreach (var sx in new[] { -1, 1 })
        {
            WeaponLook.Add(p, P(sx * (wo - 0.012), roof - 0.03, HouseFront + 0.104), P(sx * (wo + 0.006), roof + 0.006, back - 0.004), WeaponLook.ArmourTrim, "worn paint"); // (the seam rib)
            foreach (var z in new[] { HouseFront + 0.16, back - 0.08 })
                WeaponLook.Add(p, P(sx * (wo - 0.035), roof - 0.004, z - 0.02), P(sx * (wo - 0.005), roof + 0.04, z + 0.02), WeaponLook.Frame, "dirty steel"); // (a lift lug)
        }
        var (hatchX, hatchZ, hatchR) = (0.5 * wi, (SlotBack + back) / 2 + 0.03, 0.12 + 0.04 * s); // (on the roof behind the slot, right of the middle, clear of the sight head on the left)
        Up(p, hatchX, hatchZ, hatchR, roof - 0.004, roof + 0.03, WeaponLook.Frame, "dirty steel", segments: 16); // (the roof hatch)
        WeaponLook.Add(p, P(hatchX - 0.06, roof + 0.026, hatchZ - 0.01), P(hatchX + 0.06, roof + 0.05, hatchZ + 0.01), WeaponLook.Machined, "steel"); // (its handle)
        WeaponLook.LouverBank(p, P(0, roof * 0.55, back), 2, 1, Math.Min(0.5, wo), roof * 0.4, depth: 0.05, slats: 5);
        WeaponLook.StatusPip(p, P(wo, roof - 0.1, back - 0.12), 0, 1, WeaponLook.PipReady, 0.026);
        // (the sight head: a pedestal collar, an armoured box, a round optic with a sun hood, a cable conduit down to the roof)
        var (bw, bh, bd) = (0.11 + 0.03 * s, 0.09 + 0.02 * s, 0.14 + 0.03 * s);
        var (hx, hz) = (-0.5 * slot, SlotBack + bd + 0.04); // (on the roof behind the slot, left of the middle, clear of the mantlet's sweep)
        Up(p, hx, hz, bw * 0.8, roof - 0.004, roof + 0.04, WeaponLook.Frame, "dirty steel", segments: 12); // (the collar)
        WeaponLook.Add(p, P(hx - bw, roof + 0.036, hz - bd), P(hx + bw, roof + 0.036 + 2 * bh, hz + bd), WeaponLook.Armour, "painted plating",
            shape: Kw(("shape", "bevel"), ("radius", 0.02))); // (the armoured box)
        WeaponLook.OpticLens(p, P(hx, roof + 0.036 + bh, hz - bd), 2, -1, bh * 0.55, hoodDepth: 0.05);
        WeaponLook.Add(p, P(hx - bw - 0.004, roof + 0.036 + 2 * bh - 0.02, hz - bd - 0.06), P(hx + bw + 0.004, roof + 0.036 + 2 * bh + 0.004, hz - bd + 0.02), WeaponLook.Armour, "painted plating"); // (the sun brow over the lens)
        WeaponLook.Add(p, P(hx + bw - 0.004, roof - 0.004, hz + bd - 0.05), P(hx + bw + 0.03, roof + 0.036 + bh, hz + bd - 0.02), WeaponLook.Frame, "dirty steel"); // (the cable conduit)
        p.Sock("base", P(0, 0, zs), "-y");
        p.Set(("collider", "boxes"));
        return p.Stats(HouseMass[s], HouseHealth[s], 40);
    }

    // Spinal Cradle (weapon assemblies, phase 2: a short spinal mount): how deep its breech sits under its base, the gap between its
    // rails (a Cannon's 0.5 m body), the rails' thickness, mass and health.
    public const double CradleD = 1.85, CradleGap = 0.54, CradleRail = 0.08;

    /// <summary>A spinal cradle's geometry (m, kg): the breech's depth under the base, the gap between the rails, their thickness and depth along z, the blast collar's scale, mass and health.</summary>
    public readonly record struct SpinalGeom(double D, double Gap, double Rail, double Deep, double CollarK, double Kg, double Hp);

    /// <summary>
    /// A Spinal Cradle (weapon assemblies, phase 2): the fixed mount a spinal gun stands in, pointing out of a Round Module Plug's
    /// face along the ship's axis. Its base stands on the plug's middle like a Turret Ring's; under it two side rails hang back
    /// through the plug's hole to a breech block, and the gun goes on the block's "breech" socket by its back, its barrel up the
    /// gap between the rails and out past the plug's face. A works mount with no joint: the ship aims it.
    /// The look (weapon looks step 6, Neon's sheet 8): the rails are I-beams with flanges, tied by cross yokes round the barrel and
    /// bolted clamp plates, striped for alignment halfway down; recoil pods braced on the rails' outsides at the breech; a brass feed
    /// throat under the block; and a blast collar with brass key lugs round the barrel on the plug's face, so it reads as a bow gun.
    /// </summary>
    private static Part Cradle() => SpinalCradle("Spinal Cradle", new SpinalGeom(CradleD, CradleGap, CradleRail, 0.3, 1, 220, 3000), "a Cannon");

    /// <summary>A spinal cradle of any size (the catalogue one, or one made to its gun: the Weapon Designer, brief G1): <paramref name="what"/> names the gun it takes.</summary>
    public static Part SpinalCradle(string name, in SpinalGeom sg, string what)
    {
        var (d, g, t) = (sg.D, sg.Gap / 2, sg.Rail);
        var w = sg.Deep; // (the rails' depth, along z)
        var o = g + t; // (the rails' outer faces)
        var k = sg.CollarK; // (the blast collar's scale: the catalogue one's 0.25 m round a Cannon's brake)
        var p = new Part(name, Small, Section, Desc($"A spinal gun's cradle: it stands on a Round Module Plug's middle and hangs {d:0.##} m back through its hole. Put {what} on its breech by the {(what.StartsWith("a ", StringComparison.Ordinal) ? what[2..] : "gun")}'s back: the barrel runs out past the plug's face, along the ship's axis, and the ship aims it. Feed the gun through the plug's Ammo A."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        foreach (var x in new[] { -1, 1 })
        {
            Solid(p, x * g, -d, -w / 2, x * o, -0.01, w / 2, WeaponLook.Frame, "dirty steel"); // (a side rail: the I-beam's web)
            foreach (var sz in new[] { -1, 1 })
                WeaponLook.Add(p, P(x * (g + 0.003), -d + 0.004, sz * (w / 2 - 0.004)), P(x * (o + 0.03), -0.016, sz * (w / 2 + 0.016)), WeaponLook.Frame, "dirty steel"); // (its flanges)
            WeaponLook.HazardStripes(p, P(Math.Min(x * o, x * (o + 0.016)), -d * 0.5 - 0.14, -w / 2 + 0.03), P(Math.Max(x * o, x * (o + 0.016)), -d * 0.5 + 0.14, w / 2 - 0.03), 1, 0.07); // (alignment stripes halfway down)
            foreach (var y in new[] { -d + 0.55, -0.35 })
            {
                WeaponLook.Add(p, P(x * (o - 0.004), y - 0.08, -w / 2 + 0.025), P(x * (o + 0.02), y + 0.08, w / 2 - 0.025), WeaponLook.Machined, "steel"); // (a clamp plate...)
                foreach (var bz in new[] { -1, 1 })
                    foreach (var by in new[] { -1, 1 })
                        WeaponLook.Cyl(p, 0, P(0, y + by * 0.05, bz * (w / 2 - 0.06)), 0.016, x * (o + 0.02), x * (o + 0.036), WeaponLook.Machined, "steel", segments: 8, sign: x); // (...and its bolts)
            }
            // A recoil pod outside the rail at the breech, on a bracket, brass glands at its ends.
            var px = x * (o + 0.075);
            WeaponLook.Add(p, P(x * (o - 0.006), -d + 0.06, -0.05), P(x * (o + 0.06), -d + 0.32, 0.05), WeaponLook.Frame, "dirty steel");
            WeaponLook.Cyl(p, 1, P(px, 0, 0), 0.045, -d - 0.12, -d + 0.42, WeaponLook.Machined, "steel", segments: 12);
            WeaponLook.Cyl(p, 1, P(px, 0, 0), 0.056, -d - 0.13, -d - 0.09, WeaponLook.Bronze, "brass", segments: 12);
            WeaponLook.Cyl(p, 1, P(px, 0, 0), 0.056, -d + 0.39, -d + 0.43, WeaponLook.Bronze, "brass", segments: 12);
        }
        // Cross yokes round the barrel, outside the rails and clear of the gun's buffer (under the barrel's sleeve) and its body.
        foreach (var y in new[] { -0.45, -0.2 })
            foreach (var sz in new[] { -1, 1 })
                WeaponLook.Add(p, P(-o - 0.01, y - 0.03, sz * (w / 2 + 0.02)), P(o + 0.01, y + 0.03, sz * (w / 2 + 0.056)), WeaponLook.Frame, "dirty steel");
        Solid(p, -o, -d - 0.15, -w / 2 - 0.05, o, -d, w / 2 + 0.05, WeaponLook.Gunmetal, "steel"); // (the breech block)
        WeaponLook.Add(p, P(-o + 0.02, -d - 0.154, -w / 2 - 0.03), P(o - 0.02, -d - 0.138, w / 2 + 0.03), WeaponLook.Frame, "dirty steel", shape: Kw(("shape", "bevel"), ("radius", 0.012))); // (its bolted cap)
        WeaponLook.Cyl(p, 1, P(0, 0, 0), 0.13, -d - 0.22, -d - 0.152, WeaponLook.Bronze, "brass", inner: 0.6, segments: 16); // (the feed throat under it)
        WeaponLook.Cyl(p, 1, P(0, 0, 0), 0.136, -d - 0.2, -d - 0.17, WeaponLook.Ordnance, "worn paint", segments: 16); // (its ordnance band)
        Solid(p, -o - 0.06, 0.003, -w / 2 - 0.04, -g + 0.02, 0.05, w / 2 + 0.04, WeaponLook.Frame, "dirty steel"); // (the base's two feet on the plug's face, either side of the barrel)
        Solid(p, g - 0.02, 0.003, -w / 2 - 0.04, o + 0.06, 0.05, w / 2 + 0.04, WeaponLook.Frame, "dirty steel");
        foreach (var x in new[] { -1, 1 })
            WeaponLook.BoltRow(p, P(x * (o + 0.03), 0.05, -w / 2), P(x * (o + 0.03), 0.05, w / 2), 1, 1, pitch: 0.15); // (the feet's bolts)
        // The blast collar round the barrel on the plug's face, its four brass key lugs.
        WeaponLook.Cyl(p, 1, P(0, 0, 0), 0.235 * k, 0.035, 0.07, WeaponLook.Gunmetal, "steel", inner: 0.76, segments: 20); // (its foot ring)
        WeaponLook.Cyl(p, 1, P(0, 0, 0), 0.25 * k, 0.066, 0.066 + 0.174 * k, WeaponLook.Armour, "painted plating", inner: 0.86, taper: 0.78, segments: 20, paintable: true); // (the flared armour cone, its bore clear of the gun's brake)
        WeaponLook.Cyl(p, 1, P(0, 0, 0), 0.2 * k, 0.066 + 0.17 * k, 0.066 + 0.19 * k, WeaponLook.Soot, "soot", inner: 0.86, segments: 20); // (its scorched lip)
        foreach (var a in new[] { 45.0, 135.0, 225.0, 315.0 })
        {
            var (cx, cz) = (Math.Cos(a * Math.PI / 180) * 0.21 * k, Math.Sin(a * Math.PI / 180) * 0.21 * k);
            WeaponLook.Add(p, P(cx - 0.022, 0.03, cz - 0.022), P(cx + 0.022, 0.1, cz + 0.022), WeaponLook.Bronze, "brass"); // (a key lug, inside the collar's wall)
        }
        Hidden(p, -o - 0.06, 0, -w / 2 - 0.04, o + 0.06, 0.03, w / 2 + 0.04); // (the face that meets the plug, its base socket's: a middle box, which placing skips, so the gun's barrel passes up through it)
        p.Boxes[^1]!["middle"] = true;
        p.Sock("base", P(0, 0, 0), "-y");
        p.Sock("breech", P(0, -d, 0), "+y");
        p.Set(("worksPiece", Kw(("kind", "mount"))), ("collider", "boxes"));
        return p.Stats(sg.Kg, sg.Hp, 20);
    }

    /// <summary>
    /// An Autoloader, bolted by its front (+z) to a Turret Ring's trunk (weapon looks step 5, Neon's styling): a bolted mounting plate on
    /// the trunk, a roll cage of corner posts and rails on its bed, an enclosed gearbox at the back with a hatch and its ready pip, and
    /// one machined rammer per gun it serves (1, 2 side by side, 2 x 2) pushing a brass shell along its tray to the trunk, a hazard-striped
    /// entry lip, and a copper ram braced at both ends. The near side is panelled, the far side an open service bay.
    /// </summary>
    private static Part Loader(int s)
    {
        var (w, h, d) = (LoaderW[s], LoaderH[s], LoaderD[s]);
        var n = (int)LoaderServes[s];
        var p = new Part($"Autoloader {SizeName[s]}", Small, Section, Desc($"A turret's autoloader: bolt it to a Turret Ring's trunk. It serves {(n == 1 ? "1 gun" : $"{n} guns")} on the ring while the ring is fed: a gun of six rounds or fewer reloads in well under half its time, a belt-fed one doesn't stop between loads."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        var (y0, y1) = (-h / 2, h / 2);
        var bed = y0 + 0.08;
        Solid(p, -w / 2, y0, -d, w / 2, bed, -0.02, WeaponLook.Frame, "dirty steel"); // (its bed)
        // The mounting plate on the trunk, bolted along its top and over the bed.
        WeaponLook.Add(p, P(-w / 2 + 0.004, y0 + 0.004, -0.05), P(w / 2 - 0.004, y1 - 0.004, -0.022), WeaponLook.Frame, "dirty steel");
        foreach (var by in new[] { y1 - 0.035, bed + 0.045 })
            WeaponLook.BoltRow(p, P(-w / 2 + 0.045, by, -0.05), P(w / 2 - 0.045, by, -0.05), 2, -1, pitch: 0.22);
        // The cage: four corner posts sunk in the bed, a rail along each side, a cross bar over each end.
        var (px, zBack, zFront) = (w / 2 - 0.035, -d + 0.035, -0.105);
        foreach (var sx in new[] { -1, 1 })
            foreach (var z in new[] { zBack, zFront })
                WeaponLook.Add(p, P(sx * px - 0.025, bed - 0.02, z - 0.025), P(sx * px + 0.025, y1 - 0.003, z + 0.025), WeaponLook.Frame, "dirty steel");
        foreach (var sx in new[] { -1, 1 })
            WeaponLook.Add(p, P(sx * px - 0.021, y1 - 0.06, zBack), P(sx * px + 0.021, y1 - 0.006, zFront), WeaponLook.Frame, "dirty steel");
        foreach (var z in new[] { zBack, zFront })
            WeaponLook.Add(p, P(-px, y1 - 0.07, z - 0.022), P(px, y1 - 0.01, z + 0.022), WeaponLook.Frame, "dirty steel");
        // The gearbox at the back, enclosed, its hatch and pip on the back face.
        var g0 = -d + 0.065;
        var g1 = g0 + Math.Max(0.1, d * 0.18);
        var gTop = bed + (h - 0.08) * 0.8;
        var gx = w / 2 - 0.065;
        WeaponLook.Add(p, P(-gx, bed - 0.004, g0), P(gx, gTop, g1), WeaponLook.ArmourTrim, "worn paint", paintable: true, shape: Kw(("shape", "bevel"), ("radius", 0.015)));
        var hx = w / 2 - 0.1;
        WeaponLook.Add(p, P(-hx, bed + 0.03, g0 - 0.012), P(hx, gTop - 0.03, g0 + 0.004), WeaponLook.Armour, "painted plating", paintable: true); // (its hatch)
        WeaponLook.StatusPip(p, P(hx - 0.045, gTop - 0.075, g0 - 0.012), 2, -1, WeaponLook.PipReady, 0.026);
        // The rammers: one per gun served, each a gunmetal housing out of the gearbox, a brass collar, a machined rod and head, and a
        // brass shell on a dark tray with brass lips, the tray on a pedestal (the top row of four on a cross beam between mid posts).
        var tFront = -0.135; // (the trays' front: the shells go through the plate's slot from here)
        var span = tFront - g1;
        var rr = Math.Min(w, h) * (n == 1 ? 0.08 : n == 2 ? 0.07 : 0.06);
        var yc = bed + (h - 0.08) * 0.42;
        (double X, double Y, bool Upper)[] rams = n switch
        {
            1 => [(0.0, yc, false)],
            2 => [(-w * 0.22, yc, false), (w * 0.22, yc, false)],
            _ => [(-w * 0.2, yc - h * 0.17, false), (w * 0.2, yc - h * 0.17, false), (-w * 0.2, yc + h * 0.17, true), (w * 0.2, yc + h * 0.17, true)],
        };
        var trayMid = g1 + span * 0.67;
        foreach (var (x, y, upper) in rams)
        {
            var c = P(x, y, 0);
            WeaponLook.Cyl(p, 2, c, rr * 1.4, g1 - 0.01, g1 + span * 0.25, WeaponLook.Gunmetal, "steel", segments: 12); // (the housing)
            WeaponLook.Cyl(p, 2, c, rr * 1.4 + 0.006, g1 + span * 0.25 - 0.02, g1 + span * 0.25 + 0.012, WeaponLook.Bronze, "brass", segments: 12); // (its collar)
            WeaponLook.Cyl(p, 2, c, rr * 0.6, g1 + span * 0.25, g1 + span * 0.35, WeaponLook.Machined, "steel", segments: 10); // (the rod)
            WeaponLook.Cyl(p, 2, c, rr * 1.1, g1 + span * 0.35, g1 + span * 0.35 + 0.03, WeaponLook.Machined, "steel", segments: 12); // (its head)
            WeaponLook.Cyl(p, 2, c, rr, g1 + span * 0.35 + 0.04, tFront - 0.058, WeaponLook.Bronze, "brass", segments: 12); // (a shell...)
            WeaponLook.Cyl(p, 2, c, rr * 0.9, tFront - 0.062, tFront - 0.012, WeaponLook.Ordnance, "worn paint", taper: 0.45, segments: 12); // (...its nose)
            var tray0 = g1 + span * 0.35;
            WeaponLook.Add(p, P(x - rr * 1.5, y - rr * 1.6, tray0), P(x + rr * 1.5, y - rr - 0.004, tFront), WeaponLook.Frame, "dirty steel"); // (the tray)
            foreach (var sx in new[] { -1, 1 })
                WeaponLook.Add(p, P(x + sx * rr * 1.1, y - rr - 0.006, tray0 + 0.003), P(x + sx * (rr * 1.5 + 0.004), y - rr * 0.5, tFront - 0.003), WeaponLook.Bronze, "brass"); // (its lips)
            if (!upper)
                WeaponLook.Add(p, P(x - rr * 1.2, bed - 0.01, trayMid - 0.03), P(x + rr * 1.2, y - rr * 1.6 + 0.004, trayMid + 0.03), WeaponLook.Frame, "dirty steel"); // (its pedestal)
        }
        if (n == 4)
        {
            var beamTop = yc + h * 0.17 - rr * 1.6 + 0.004;
            foreach (var sx in new[] { -1, 1 })
                WeaponLook.Add(p, P(sx * px - 0.025, bed - 0.02, trayMid - 0.025), P(sx * px + 0.025, beamTop + 0.01, trayMid + 0.025), WeaponLook.Frame, "dirty steel"); // (a mid post, up to the beam)
            WeaponLook.Add(p, P(-px, beamTop - 0.034, trayMid - 0.02), P(px, beamTop, trayMid + 0.02), WeaponLook.Frame, "dirty steel"); // (the cross beam under the top trays)
        }
        // The entry lip, striped, between the trays' front and the plate.
        WeaponLook.HazardStripes(p, P(-w / 2 + 0.07, bed - 0.003, -0.078), P(w / 2 - 0.07, bed + 0.013, -0.056), 0, 0.07);
        // The hydraulic ram on the open side, braced into the gearbox and a yoke under the front cross bar.
        var rc = Math.Max(0.02, w * 0.04);
        var (rx, ry) = (w / 2 - 0.11, Math.Min(y1 - 0.11, gTop - rc - 0.01)); // (its back end sunk in the gearbox's top)
        WeaponLook.Cyl(p, 2, P(rx, ry, 0), rc, g1 - 0.01, zFront - 0.05, WeaponLook.Copper, "copper", segments: 10);
        WeaponLook.Cyl(p, 2, P(rx, ry, 0), rc * 0.55, zFront - 0.052, zFront - 0.01, WeaponLook.Machined, "steel", segments: 8);
        WeaponLook.Add(p, P(rx - 0.03, ry - 0.03, zFront - 0.015), P(rx + 0.03, y1 - 0.068, zFront + 0.015), WeaponLook.Frame, "dirty steel"); // (the yoke)
        // The near side's panel between the posts, set in from the side, bolted, with a handle (the far side is the open service bay).
        WeaponLook.Add(p, P(-w / 2 + 0.02, bed + 0.004, zBack), P(-w / 2 + 0.036, y1 - 0.075, zFront), WeaponLook.Armour, "painted plating", paintable: true);
        foreach (var by in new[] { bed + 0.035, y1 - 0.11 })
            WeaponLook.BoltRow(p, P(-w / 2 + 0.02, by, zBack + 0.06), P(-w / 2 + 0.02, by, zFront - 0.06), 0, -1, pitch: 0.2, height: 0.016); // (its bolts, inside the part's side)
        var hy = (bed + y1 - 0.075) / 2;
        WeaponLook.Add(p, P(-w / 2 + 0.006, hy - 0.08, zFront - 0.1), P(-w / 2 + 0.024, hy + 0.08, zFront - 0.076), WeaponLook.Machined, "steel"); // (its handle)
        Hidden(p, -w / 2, bed, -d, w / 2, y1, -0.02);
        Hidden(p, -0.2, -0.2, -0.02, 0.2, 0.2, 0); // (the face that meets the trunk)
        p.Sock("front", P(0, 0, 0), "+z");
        p.Sock("back", P(0, 0, -d), "-z");
        p.Sock("+x", P(w / 2, 0, Math.Round(-d / 2, 2)), "+x");
        p.Sock("-x", P(-w / 2, 0, Math.Round(-d / 2, 2)), "-x");
        p.Sock("deck", P(0, -h / 2, Math.Round(-d / 2, 2)), "-y");
        p.Set(("onBreak", "disable"), ("worksPiece", Kw(("kind", "loader"), ("serves", LoaderServes[s]))), ("collider", "boxes"));
        return p.Stats(LoaderMass[s], LoaderHealth[s], 20);
    }

    /// <summary>
    /// A Reload Hoist (ship-works.md 6): a frame with a rail, a winch and a hook block, bolted by its back to a Hull Mount's inner face
    /// (or to works on one) behind a launcher rack on that mount. Ordnance Racks bolted to it are its magazine; with power it moves one
    /// weapon at a time from them onto an empty station of the launcher (ConstructHoists.cs).
    /// </summary>
    private static Part Hoist(int s)
    {
        var (w, h, d) = (HoistW[s], HoistH[s], HoistD[s]);
        var p = new Part($"Reload Hoist {(s == 0 ? "S" : "L")}", Small, Section, Desc($"A launcher's reload hoist: bolt it behind the Hull Mount a launcher rack is on, or beside a Module Socket with its Chute out into the socket's Chute A to hand missiles up into the battery there, and bolt Ordnance Racks to it as its magazine (or chute a store of them into it). With power it moves one weapon at a time, up to {HoistServes[s]:0} kg, from the magazine onto an empty station: about 6 s for a 25 cm missile, longer for a heavier one."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        var (y0, y1) = (-h / 2, h / 2);
        Solid(p, -w / 2, y0, -0.1, w / 2, y1, -0.002, WeaponLook.Frame, "dirty steel"); // (the flange on the mount)
        Solid(p, -w / 2, y0, -d, w / 2, y0 + 0.06, -0.098, WeaponLook.Frame, "dirty steel"); // (the frame's floor)
        // The look (weapon looks step 7, Neon's sheet 8b): a gantry of four posts with cross beams over the back and middle posts, the
        // overhead rail (twin on L), the winch drum(s) in pillow blocks with brass bearing caps, a striped grapple on its cable, a ribbed
        // cradle bed with ordnance stops, a framed transfer hatch on the flange and a conduit box with the ready pip.
        foreach (var x in new[] { -w / 2 + 0.04, w / 2 - 0.04 })
            foreach (var z in new[] { -d + 0.04, -d * 0.5 })
                WeaponLook.Add(p, P(x - 0.035, y0 + 0.058, z - 0.035), P(x + 0.035, y1 - 0.003, z + 0.035), WeaponLook.Frame, "dirty steel"); // (a post)
        foreach (var z in new[] { -d + 0.04, -d * 0.5 })
            WeaponLook.Add(p, P(-w / 2 + 0.004, y1 - 0.06, z - 0.03), P(w / 2 - 0.004, y1 - 0.01, z + 0.03), WeaponLook.Frame, "dirty steel"); // (a cross beam)
        double[] beams = s == 0 ? [0.0] : [-0.22, 0.22];
        var r = h * 0.07; // (a winch drum's radius)
        var yd = y1 - 0.07 - r - 0.03;
        var (dz0, dz1) = (-d * 0.85, -d * 0.62);
        foreach (var bx in beams)
        {
            WeaponLook.Add(p, P(bx - 0.06, y1 - 0.07, -d + 0.004), P(bx + 0.06, y1 - 0.003, -0.098), WeaponLook.Machined, "steel"); // (the overhead rail, out to the mount)
            WeaponLook.Cyl(p, 2, P(bx, yd, 0), r, dz0 + 0.02, dz1 - 0.02, WeaponLook.Copper, "copper", segments: 14); // (the winch drum...)
            foreach (var (za, zb) in new[] { (dz0 + 0.003, dz0 + 0.023), (dz1 - 0.023, dz1 - 0.003) })
                WeaponLook.Cyl(p, 2, P(bx, yd, 0), r * 1.25, za, zb, WeaponLook.Machined, "steel", segments: 14); // (...its flanges)
            foreach (var (za, zb, ca, cb) in new[] { (dz0 - 0.024, dz0, dz0 - 0.04, dz0 - 0.02), (dz1, dz1 + 0.024, dz1 + 0.02, dz1 + 0.04) })
            {
                WeaponLook.Add(p, P(bx - r * 0.6, yd - 0.03, za), P(bx + r * 0.6, y1 - 0.066, zb), WeaponLook.Frame, "dirty steel"); // (a pillow block up to the rail)
                WeaponLook.Cyl(p, 2, P(bx, yd, 0), r * 0.35, ca, cb, WeaponLook.Bronze, "brass", segments: 10); // (its bearing cap)
            }
            WeaponLook.Add(p, P(bx - 0.012, y1 - 0.33, -d * 0.35), P(bx + 0.012, y1 - 0.068, -d * 0.33), WeaponLook.Frame, "dirty steel"); // (the cable up to the rail)
        }
        var gx = s == 0 ? 0.09 : 0.3;
        WeaponLook.HazardStripes(p, P(-gx, y1 - 0.5, -d * 0.4), P(gx, y1 - 0.34, -d * 0.28), 1, 0.05); // (the grapple)
        WeaponLook.Add(p, P(-gx - 0.01, y1 - 0.344, -d * 0.4 - 0.01), P(gx + 0.01, y1 - 0.31, -d * 0.28 + 0.01), WeaponLook.Frame, "dirty steel", shape: Kw(("shape", "bevel"), ("radius", 0.01))); // (its carriage)
        WeaponLook.Add(p, P(-w * 0.36, y0 + 0.056, -d * 0.9), P(w * 0.36, y0 + 0.11, -d * 0.6), WeaponLook.Frame, "tread plate"); // (the cradle bed)
        foreach (var sx in new[] { -1, 1 })
            WeaponLook.Add(p, P(sx * w * 0.1, y0 + 0.106, -d * 0.88), P(sx * w * 0.2, y0 + 0.16, -d * 0.62), WeaponLook.Machined, "steel"); // (a cleat)
        foreach (var z in new[] { -d * 0.9, -d * 0.6 })
            WeaponLook.Add(p, P(-0.06, y0 + 0.106, z - 0.012), P(0.06, y0 + 0.19, z + 0.012), WeaponLook.Ordnance, "worn paint"); // (an ordnance stop)
        var hy = y0 + 0.06 + h * 0.3;
        WeaponLook.MountingFlange(p, P(0, hy, -0.1), 2, -1, w * 0.55, h * 0.45, depth: 0.03); // (the transfer hatch)
        WeaponLook.Add(p, P(w / 2 - 0.12, y0 + h * 0.55, -0.16), P(w / 2 - 0.04, y0 + h * 0.72, -0.098), WeaponLook.Frame, "dirty steel"); // (the conduit box...)
        WeaponLook.StatusPip(p, P(w / 2 - 0.08, y0 + h * 0.635, -0.16), 2, -1, WeaponLook.PipReady, 0.026); // (...and its ready pip)
        Hidden(p, -w / 2, y0 + 0.06, -d, w / 2, y1, -0.1);
        p.Sock("back", P(0, 0, 0), "+z");
        p.Sock("front", P(0, 0, -d), "-z");
        p.Sock("+x", P(w / 2, 0, Math.Round(-d + 0.3, 2)), "+x");
        p.Sock("-x", P(-w / 2, 0, Math.Round(-d + 0.3, 2)), "-x");
        p.Sock("under", P(0, y0, Math.Round(-d * 0.65, 2)), "-y");
        p.Sock("top", P(0, y1, Math.Round(-d * 0.65, 2)), "+y");
        p.Set(("power", HoistPower[s]), ("onBreak", "disable"), ("worksPiece", Kw(("kind", "hoist"), ("serves", HoistServes[s]))), ("collider", "boxes"),
            ("ports", Py.L(Kw(("name", ConstructHoists.ChutePort), ("type", "chute"), ("dir", "in"), ("at", P(0, y1, Math.Round(-d * 0.3, 2))), ("face", "+y")),
                Kw(("name", ConstructHoists.HandPort), ("type", "chute"), ("dir", "out"), ("at", P(0, y1, Math.Round(-d * 0.8, 2))), ("face", "+y"))))); // (a store of the ship chuted in is part of its magazine; its out into a Module Socket's Chute A hands up to the battery there)
        return p.Stats(HoistMass[s], HoistHealth[s], 20);
    }

    // ---- energy: capacitors and lasers (ship-works.md 5.4, 8) ---------------------------------------------------------

    /// <summary>
    /// A Capacitor Bank: a cabinet of cells standing on a deck. The ship's circuit refills it at its rate; railguns and lasers fire from
    /// the banks only (Karl, 2026-11-17), never from batteries. Broken, it loses its share of the charge. Origin: the middle of its foot.
    /// The look (weapon looks step 5, Neon's styling): the grid of blue cells with steel caps and the copper bus bar on its front, ribs
    /// and louvred vents on its sides and back, bevelled corner bumpers, a terminal box on -x at its Power in, striped corner blocks on
    /// the plinth and a framed charge pip.
    /// </summary>
    private static Part Capacitor(int s)
    {
        var (w, h, d) = (CapW[s], CapH[s], CapD[s]);
        var p = new Part($"Capacitor Bank {SizeName[s]}", Small, Section, Desc($"Holds {CapKj[s] / 1000:0.#} MJ for the ship's energy guns, refilled from the circuit at {CapKw[s]:0} kW: railguns and lasers fire from capacitors only, never from batteries. Link it to the ship's circuit. Broken, it loses its charge."),
            role: "frame", tool: "welder", material: "steel", color: Dark, group: Group);
        var (hw, hd) = (w / 2, d / 2);
        var (cw, cd) = (hw - 0.03, hd - 0.03); // (the cabinet's half sides)
        var (cy0, cy1) = (0.083, h - 0.06); // (its foot and top)
        Solid(p, -hw, 0, -hd, hw, 0.08, hd, WeaponLook.Frame, "dirty steel"); // (its plinth)
        Solid(p, -cw, cy0, -cd, cw, cy1, cd, WeaponLook.ArmourTrim, "worn paint"); // (the cabinet)
        WeaponLook.Add(p, P(-hw + 0.01, h - 0.057, -hd + 0.01), P(hw - 0.01, h - 0.003, hd - 0.01), WeaponLook.Machined, "steel", shape: Kw(("shape", "bevel"), ("radius", 0.012))); // (its lid)
        // The cells: a grid of cylinders standing out of its front, each with a cap.
        var cols = s + 2;
        var rows = s + 3;
        var pitchX = (w - 0.16) / cols;
        var pitchY = (h - 0.3) / rows;
        var r = Math.Min(pitchX, pitchY) * 0.36;
        for (var i = 0; i < cols; i++)
            for (var j = 0; j < rows; j++)
            {
                var (x, y) = (-hw + 0.08 + pitchX * (i + 0.5), 0.14 + pitchY * (j + 0.5));
                WeaponLook.Cyl(p, 2, P(x, y, 0), r, hd - 0.05, hd + 0.05, WeaponLook.Energy, "painted steel", segments: 12);
                WeaponLook.Cyl(p, 2, P(x, y, 0), r * 0.55, hd + 0.045, hd + 0.065, WeaponLook.Machined, "steel", segments: 10);
            }
        WeaponLook.Add(p, P(-hw + 0.07, h - 0.2, hd - 0.026), P(hw - 0.07, h - 0.12, hd + 0.02), WeaponLook.Copper, "copper"); // (the bus bar over the cells)
        WeaponLook.StatusPip(p, P(hw - 0.1, h - 0.088, cd), 2, 1, WeaponLook.PipCharge, 0.03); // (its charge pip)
        foreach (var x in new[] { -hw * 0.5, hw * 0.5 })
            WeaponLook.Cyl(p, 1, P(x, 0, 0), 0.05, h - 0.01, h + 0.08, WeaponLook.Copper, "copper", segments: 10); // (its terminals)
        // The corner bumpers up the cabinet's four upright edges.
        foreach (var sx in new[] { -1, 1 })
            foreach (var sz in new[] { -1, 1 })
                WeaponLook.Add(p, P(sx * (cw - 0.03), cy0 + 0.02, sz * (cd - 0.03)), P(sx * (cw + 0.012), cy1 - 0.02, sz * (cd + 0.012)), WeaponLook.Frame, "dirty steel", shape: Kw(("shape", "bevel"), ("radius", 0.01)));
        // Ribs (sunk 5 mm in the wall, 15 mm short of the plinth and lid) and louvred vents on the sides and back.
        var (ry0, ry1) = (cy0 + 0.015, cy1 - 0.015);
        foreach (var sx in new[] { -1, 1 })
            foreach (var z in new[] { -cd * 0.45, cd * 0.45 })
                WeaponLook.Add(p, P(sx * (cw - 0.005), ry0, z - 0.012), P(sx * (cw + 0.02), ry1, z + 0.012), WeaponLook.Frame, "dirty steel");
        foreach (var x in new[] { -cw * 0.45, cw * 0.45 })
            WeaponLook.Add(p, P(x - 0.012, ry0, -cd - 0.02), P(x + 0.012, ry1, -cd + 0.005), WeaponLook.Frame, "dirty steel");
        var vz = cd * 0.45 - 0.04; // (a vent's half width between a side's ribs)
        var vTop = cy1 - 0.08;
        WeaponLook.LouverBank(p, P(cw, (cy0 + 0.1 + vTop) / 2, 0), 0, 1, vTop - cy0 - 0.1, 2 * vz, depth: 0.03, slats: 4 + s);
        var tY = Math.Round(h * 0.3, 2); // (the terminal box at the Power in port)
        var vLow = tY + 0.15;
        WeaponLook.LouverBank(p, P(-cw, (vLow + vTop) / 2, 0), 0, -1, vTop - vLow, 2 * vz, depth: 0.03, slats: 3 + s);
        WeaponLook.LouverBank(p, P(0, (cy0 + 0.1 + vTop) / 2, -cd), 2, -1, cw * 0.9 - 0.08, vTop - cy0 - 0.1, depth: 0.03, slats: 4 + s);
        WeaponLook.Add(p, P(-cw - 0.016, tY - 0.08, -0.1), P(-cw + 0.004, tY + 0.08, 0.1), WeaponLook.Frame, "dirty steel", shape: Kw(("shape", "bevel"), ("radius", 0.01))); // (the terminal box)
        WeaponLook.Cyl(p, 0, P(0, tY, 0), 0.03, -cw - 0.012, -cw - 0.028, WeaponLook.Copper, "copper", segments: 10, sign: -1); // (its lug)
        // Striped corner blocks on the plinth's front.
        foreach (var sx in new[] { -1, 1 })
        {
            var (xa, xb) = (sx * (hw - 0.012), sx * (hw - 0.012 - Math.Min(0.24, w * 0.2)));
            WeaponLook.HazardStripes(p, P(Math.Min(xa, xb), 0.012, hd - 0.004), P(Math.Max(xa, xb), 0.068, hd + 0.014), 0, 0.045);
        }
        Hidden(p, -hw, 0.08, -hd, hw, h, hd + 0.065);
        p.Sock("deck", P(0, 0, 0), "-y");
        p.Sock("top", P(0, h, 0), "+y");
        p.Sock("back", P(0, Math.Round(h / 2, 2), -hd), "-z");
        p.Sock("+x", P(hw, Math.Round(h / 2, 2), 0), "+x");
        p.Sock("-x", P(-hw, Math.Round(h / 2, 2), 0), "-x");
        p.Set(("capacitor", Kw(("capacity", CapKj[s]), ("rate", CapKw[s]))), ("onBreak", "disable"), ("collider", "boxes"),
            ("ports", Py.L(Kw(("name", "Power in"), ("type", "power"), ("dir", "in"), ("noEffect", true), ("at", P(-hw, tY, 0)), ("face", "-x")))));
        return p.Stats(CapMass[s], CapHealth[s], 20);
    }

    /// <summary>A beam's gun block: a pulse's damage and energy from its rating (kW), no rounds, its muzzle at the lens.</summary>
    private static PyDict BeamGun(double kw, double range, double muzzleZ) =>
        Kw(("damage", Math.Round(kw * BeamDamagePerKw * 60 / BeamRpm, 1)), ("rpm", BeamRpm), ("spread", 0.05), ("range", range), ("maxRange", range),
            ("energy", Math.Round(kw * 60 / BeamRpm, 1)), ("fx", "beam"), ("muzzle", P(0, 0, Math.Round(muzzleZ, 3))));

    /// <summary>A laser's body: a housing on a foot, a lens tube along -z with a lit lens at its end, cooling fins on the housing.</summary>
    private static void LaserBody(Part p, double w, double h, double d, double barrel)
    {
        var (hw, hh, hd) = (w / 2, h / 2, d / 2);
        Solid(p, -hw, -hh, -hd, hw, hh, hd, Dark, "painted plating"); // (the housing)
        Look(p, -hw * 0.7, hh + 0.003, -hd * 0.8, hw * 0.7, hh + 0.04, hd * 0.6, Trim, "steel"); // (its top plate)
        for (var k = 0; k < 4; k++)
        {
            var z = -hd * 0.6 + k * hd * 0.4;
            foreach (var sx in new[] { -1.0, 1.0 })
                Look(p, sx * (hw + 0.003), -hh * 0.7, z - 0.012, sx * (hw + 0.035), hh * 0.7, z + 0.012, Trim, "steel"); // (cooling fins on its sides)
        }
        var r = Math.Min(w, h) * 0.2;
        Cyl(p, 0, 0, r * 1.25, -hd - 0.08, -hd + 0.02, Trim, "steel", segments: 16); // (the tube's collar)
        Cyl(p, 0, 0, r, -hd - barrel, -hd - 0.05, Steel, "dirty steel", segments: 16); // (the lens tube)
        Cyl(p, 0, 0, r * 1.15, -hd - barrel - 0.06, -hd - barrel + 0.004, Dark, "steel", inner: 0.75, segments: 16); // (its hood)
        Cyl(p, 0, 0, r * 0.7, -hd - barrel - 0.02, -hd - barrel + 0.01, Lens, "", segments: 16, glow: true); // (the lens)
        Look(p, -hw * 0.5, -hh * 0.4, hd + 0.003, hw * 0.5, hh * 0.4, hd + 0.03, Coil, "painted plating"); // (the feed's plate at the back)
        Hidden(p, -r, -r, -hd - barrel - 0.06, r, r, -hd);
    }

    /// <summary>
    /// A Laser Emitter (ship-works.md 5.4): a beam gun for a turret, its beam what the Laser Generators bolted to its ring's trunk (or its
    /// mount's inner face) serve, up to its rating. Each pulse takes its energy from the ship's capacitors; no rounds.
    /// </summary>
    private static Part Emitter(int s)
    {
        var (w, h, d, b) = (EmitW[s], EmitH[s], EmitD[s], EmitBarrel[s]);
        var p = new Part($"Laser Emitter {SizeName[s]}", Small, Section, Desc($"A beam gun for a turret ring or a hull mount, {BeamKw[s]:0} kW of beam: Laser Generators bolted to the ring's trunk (or behind the mount) make the beam, and each pulse takes {BeamKw[s] * 60 / BeamRpm / 1000:0.##} MJ from the ship's capacitors. No ammunition."),
            role: "gun", tool: "welder", material: "steel", color: Dark, group: Group);
        LaserBody(p, w, h, d, b);
        p.Sock("bottom", P(0, -h / 2, 0), "-y");
        p.Sock("top", P(0, h / 2, 0), "+y");
        p.Sock("back", P(0, 0, d / 2), "+z");
        p.Set(("gun", BeamGun(BeamKw[s], BeamRange[s], -d / 2 - b - 0.06)), ("works", Kw(("needs", Py.L("lasergen")), ("rating", BeamKw[s]))), ("centreSockets", false));
        return p.Stats(EmitMass[s], EmitHealth[s], 16);
    }

    /// <summary>
    /// A Laser Generator, bolted by its front (+z) to a Turret Ring's trunk or a Hull Mount's inner face (weapon looks step 5, Neon's
    /// styling): the steel-blue coil drum with its copper bands (3, 4, 6 by size) and machined end bells, cradled on two saddles on its
    /// bed, a cage rail over it, a bolted face plate with a copper waveguide collar into the drum, twin copper coolant pipes from drum
    /// to face, and a red pip on its back bell.
    /// </summary>
    private static Part Generator(int s)
    {
        var (w, h, d) = (GenW[s], GenH[s], GenD[s]);
        var p = new Part($"Laser Generator {SizeName[s]}", Small, Section, Desc($"Makes a laser's beam, up to {GenKw[s]:0} kW: bolt it to the trunk of the Turret Ring a Laser Emitter stands on, or behind the Hull Mount it goes through."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        var (y0, y1) = (-h / 2, h / 2);
        var bed = y0 + 0.08;
        Solid(p, -w / 2, y0, -d, w / 2, bed, -0.02, WeaponLook.Frame, "dirty steel"); // (its bed)
        var r = Math.Min(w, h) * 0.32;
        var rb = r * 1.08; // (the bands' radius)
        var yd = bed + 0.03 + rb;
        var (z0, z1) = (-d + 0.06, -0.13); // (the drum's back and front)
        var c = P(0, yd, 0);
        WeaponLook.Cyl(p, 2, c, r, z0 + 0.03, z1 - 0.03, WeaponLook.Energy, "painted steel", segments: 16); // (the coil drum)
        WeaponLook.Cyl(p, 2, c, r * 0.94, z0, z0 + 0.034, WeaponLook.Machined, "steel", segments: 16); // (its back bell...)
        WeaponLook.Cyl(p, 2, c, r * 0.94, z1 - 0.034, z1, WeaponLook.Machined, "steel", segments: 16); // (...and front bell)
        var bands = s == 0 ? 3 : s == 1 ? 4 : 6;
        var bw = Math.Max(WeaponLook.MinThick, d * 0.035);
        for (var k = 0; k < bands; k++)
        {
            var z = z0 + 0.06 + (k + 0.5) * (z1 - z0 - 0.12) / bands;
            WeaponLook.Cyl(p, 2, c, rb, z - bw / 2, z + bw / 2, WeaponLook.Copper, "copper", segments: 16); // (a copper band)
        }
        // The saddles (narrower than the bands, between them and the bells), and the cage rail over the drum on four posts.
        var sw = r * 0.7;
        foreach (var z in new[] { z0 + 0.045, z1 - 0.045 })
            WeaponLook.Add(p, P(-sw, bed - 0.004, z - 0.012), P(sw, yd - r * 0.55, z + 0.012), WeaponLook.Frame, "dirty steel");
        var (cx, cy) = (Math.Min(w / 2 - 0.03, rb + 0.03), Math.Min(y1 - 0.012, yd + rb + 0.04));
        foreach (var sx in new[] { -1, 1 })
        {
            WeaponLook.Add(p, P(sx * cx - 0.011, cy - 0.022, z0 + 0.01), P(sx * cx + 0.011, cy, z1 + 0.02), WeaponLook.Machined, "steel"); // (a cage rail)
            foreach (var z in new[] { z0 + 0.018, z1 + 0.012 })
                WeaponLook.Add(p, P(sx * cx - 0.009, bed - 0.004, z - 0.009), P(sx * cx + 0.009, cy - 0.004, z + 0.009), WeaponLook.Machined, "steel"); // (its post)
        }
        // The face plate on the trunk, a bolted flange round its recessed middle, and the waveguide collar from it into the drum.
        var fy = (bed + y1) / 2;
        var (fw, fh) = (w - 0.04, y1 - bed - 0.02);
        WeaponLook.Add(p, P(-w / 2 + 0.02, bed - 0.02, -0.06), P(w / 2 - 0.02, y1 - 0.004, -0.022), WeaponLook.Frame, "dirty steel");
        WeaponLook.MountingFlange(p, P(0, fy, -0.06), 2, -1, fw - 0.02, fh - 0.02, depth: 0.03);
        var rim = Math.Max(WeaponLook.MinThick * 2, Math.Min(fw - 0.02, fh - 0.02) * 0.12); // (as MountingFlange sizes its frame)
        foreach (var (bx, by) in new[] { (0.0, 1.0), (0.0, -1.0), (1.0, 0.0), (-1.0, 0.0) })
            WeaponLook.Cyl(p, 2, P(bx * ((fw - 0.02) / 2 - rim / 2), fy + by * ((fh - 0.02) / 2 - rim / 2), 0), 0.016, -0.09, -0.106, WeaponLook.Machined, "steel", segments: 8, sign: -1); // (its mid-edge bolts)
        WeaponLook.Cyl(p, 2, c, r * 0.42, z1 - 0.01, -0.064, WeaponLook.Copper, "copper", inner: 0.55, segments: 16); // (the waveguide collar)
        WeaponLook.Cyl(p, 2, c, r * 0.5, -0.108, -0.092, WeaponLook.Bronze, "brass", segments: 16); // (its clamp ring)
        WeaponLook.Cyl(p, 2, c, r * 0.22, z1 - 0.004, -0.07, WeaponLook.Optic, "glass", segments: 12); // (the glass waveguide in it)
        // Twin coolant pipes from the drum's top to the face, and the pip on the back bell.
        foreach (var sx in new[] { -1, 1 })
        {
            var px = sx * r * 0.35;
            WeaponLook.Cyl(p, 1, P(px, 0, z1 - 0.06), 0.018, yd + r * 0.9, yd + rb + 0.012, WeaponLook.Copper, "copper", segments: 8); // (a riser out of the drum)
            WeaponLook.Cyl(p, 2, P(px, yd + rb + 0.003, 0), 0.018, z1 - 0.078, -0.064, WeaponLook.Copper, "copper", segments: 8); // (its run to the face)
        }
        WeaponLook.StatusPip(p, P(r * 0.5, yd, z0), 2, -1, WeaponLook.PipLaser, 0.028);
        Hidden(p, -w / 2, bed, -d, w / 2, y1, -0.02);
        Hidden(p, -0.2, -0.2, -0.02, 0.2, 0.2, 0); // (the face that meets the trunk)
        p.Sock("front", P(0, 0, 0), "+z");
        p.Sock("back", P(0, 0, -d), "-z");
        p.Sock("+x", P(w / 2, 0, Math.Round(-d / 2, 2)), "+x");
        p.Sock("-x", P(-w / 2, 0, Math.Round(-d / 2, 2)), "-x");
        p.Sock("deck", P(0, -h / 2, Math.Round(-d / 2, 2)), "-y");
        p.Set(("onBreak", "disable"), ("worksPiece", Kw(("kind", "lasergen"), ("serves", GenKw[s]))), ("collider", "boxes"));
        return p.Stats(GenMass[s], GenHealth[s], 20);
    }

    /// <summary>A Laser Pod: an emitter and its generator in one housing, for a surface mount (no works), at a fifth of the Laser Emitter S's beam.</summary>
    private static Part Pod()
    {
        var kw = BeamKw[0] * PodShare;
        var (w, h, d, b) = (0.4, 0.3, 0.6, 0.5);
        var p = new Part("Laser Pod", Small, Section, Desc($"A small beam gun with its generator inside, for a turntable or a deck: {kw:0} kW of beam, each pulse {kw * 60 / BeamRpm:0} kJ from the ship's capacitors. No ammunition."),
            role: "gun", tool: "welder", material: "steel", color: Dark, group: Group);
        LaserBody(p, w, h, d, b);
        Look(p, -w / 2 - 0.03, -h / 2 + 0.004, -d * 0.3, -w / 2 - 0.006, h * 0.3, d * 0.3, Coil, "painted plating"); // (its generator's pack on the side)
        p.Sock("bottom", P(0, -h / 2, 0), "-y");
        p.Sock("top", P(0, h / 2, 0), "+y");
        p.Sock("back", P(0, 0, d / 2), "+z");
        p.Set(("gun", BeamGun(kw, 300, -d / 2 - b - 0.06)), ("centreSockets", false));
        return p.Stats(180, 500, 12);
    }

    // ---- the mount -------------------------------------------------------------------------------------------------

    /// <summary>A Hull Mount: an armoured plate a head goes through, a ring on its outer face and ribs inside, sockets on both faces and its edges.</summary>
    private static Part Mount(int s)
    {
        var hw = MountHalf[s];
        var p = new Part($"Hull Mount {SizeName[s]}", Small, Section, Desc($"A piece of armoured hull, {hw * 2:0.#} m square and 30 cm thick, that a drive nozzle, a launcher or a turret ring goes through: its works bolt to its inner face, or to each other behind it."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        Solid(p, -hw, -hw, -Plate, hw, hw, 0, Steel, "painted plating");
        // The face (socket look kit, brief S1): a plate standing 5 mm proud of the hull it is let into, with a bevelled edge (a step at
        // 3.5 mm) and a 14 mm dark seam round it at 2 mm, so it reads as an armoured insert and never shares the skin's plane.
        const double seam = 0.014, bevel = 0.015, deep = 0.016;
        Look(p, -hw, -hw, 0.002 - deep, hw, -hw + seam, 0.002, SocketLook.Flange, SocketLook.FlangeFinish);
        Look(p, -hw, hw - seam, 0.002 - deep, hw, hw, 0.002, SocketLook.Flange, SocketLook.FlangeFinish);
        Look(p, -hw, -hw + seam, 0.002 - deep, -hw + seam, hw - seam, 0.002, SocketLook.Flange, SocketLook.FlangeFinish);
        Look(p, hw - seam, -hw + seam, 0.002 - deep, hw, hw - seam, 0.002, SocketLook.Flange, SocketLook.FlangeFinish);
        Look(p, -hw + seam, -hw + seam, 0.0035 - deep, hw - seam, hw - seam, 0.0035, Trim, "dirty steel"); // (the bevel's step)
        Look(p, -hw + seam + bevel, -hw + seam + bevel, 0.005 - deep, hw - seam - bevel, hw - seam - bevel, 0.005, Steel, "painted plating");
        const double face = 0.005;
        var fc = new SocketLook.Face((u, v, h) => P(u, v, face + h), "+z");
        var ring = NozCollar[Math.Min(s, 2)] + 0.08;
        Cyl(p, 0, 0, ring + 0.16, 0.003, 0.07, SocketLook.Flange, SocketLook.FlangeFinish, inner: Math.Round(ring / (ring + 0.16), 3), segments: 24); // (the ring round the hole, on the outer face)
        var br = SocketLook.BoltR(hw * 2 * 0.5);
        for (var k = 0; k < 8; k++)
        {
            var a = Math.PI / 8 + k * Math.PI / 4;
            SocketLook.BoltAt(p, new SocketLook.Face((u, v, h) => P(u, v, 0.07 + h), "+z"), (ring + 0.08) * Math.Cos(a), (ring + 0.08) * Math.Sin(a), br, 0.012); // (its bolts, on the ring)
        }
        // The hazard line round the face, four index ticks at its sides' middles (out over the ring's edge), the size pips (one per size
        // class) from the -x -y corner along x, and the lamp (a plain glow: a mount has no fitted state) at the +x -y corner.
        var li = hw - 0.03; // (over the bevel: clear of the S's ring, whose edge is 6 cm in from the plate's)
        SocketLook.LineRect(p, fc, -li, li, -li, li);
        SocketLook.Tick(p, fc, 0, -li, 0, -1, span: 2 * hw);
        SocketLook.Tick(p, fc, 0, li, 0, 1, span: 2 * hw);
        SocketLook.Tick(p, fc, -li, 0, -1, 0, span: 2 * hw);
        SocketLook.Tick(p, fc, li, 0, 1, 0, span: 2 * hw);
        var pin = li - 0.06;
        SocketLook.Pips(p, fc, -pin, -pin, 1, 0, 0, s + 1);
        SocketLook.Lamp(p, fc, pin - 0.01, -pin + 0.01, glow: true);
        SocketLook.Blank(p, fc, 0, 0, 0.003, 0.008, "out", r: ring + 0.01); // (the blanking cover inside the ring of a mount with nothing through it, 3 mm proud of the face, its edge 1 cm in under the ring: brief S2)
        p.Sock("out", P(0, 0, 0), "+z");
        // The inner face's grid (half a metre apart) for works side by side; the ribs stand clear of it.
        var n = (int)Math.Floor((hw - 0.25) / 0.5 + 1e-6);
        for (var i = -n; i <= n; i++)
            for (var j = -n; j <= n; j++)
                p.Sock(i == 0 && j == 0 ? "in" : $"in.{i}.{j}", P(i * 0.5, j * 0.5, -Plate), "-z");
        foreach (var (en, at) in new (string, double[])[] { ("edge+x", P(hw, 0, -0.15)), ("edge-x", P(-hw, 0, -0.15)), ("edge+y", P(0, hw, -0.15)), ("edge-y", P(0, -hw, -0.15)) })
            p.Sock(en, at, en[4..]);
        p.Set(("worksPiece", Kw(("kind", "mount"))), ("collider", "boxes")); // (the ring is a look: its 24-sided tube has no hull, and one would fill the hole; the plate collides)
        return p.Stats(MountMass[s], MountHealth[s], 40);
    }

    // ---- the heads -------------------------------------------------------------------------------------------------

    /// <summary>A Drive Nozzle: a flanged collar and a bell along +z, a copper cooling band, the glow deep in its throat.</summary>
    private static Part Nozzle(int s, ShipWorks t)
    {
        var (f, r0, len, mouth) = (NozForce[s], NozCollar[s], NozLength[s], NozMouth[s]);
        var needs = t.NeedsFor("torch", (float)f);
        var p = new Part($"Drive Nozzle {SizeName[s]}", Small, Section, Desc($"A torch drive's nozzle, {f / 1e6:0.#} MN: bolt it to a Hull Mount's outer face, and its works ({string.Join(", ", needs.Select(ConstructWorks.KindPiece))}) to the mount's inner face, inside. Short of them it pushes at a quarter."),
            role: "thruster", tool: "wrench", material: "steel", color: Dark, group: Group);
        Cyl(p, 0, 0, r0, 0, 0.12, Trim, "dirty steel", segments: 20); // (the flange)
        var throatR = r0 * 0.62;
        var z1 = len * 0.28;
        Cyl(p, 0, 0, throatR, 0.12, z1, "#2f3134", "dirty steel", segments: 16); // (the throat)
        Cyl(p, 0, 0, mouth, z1, len, "#2a2c2e", "soot", taper: Math.Round(throatR / mouth, 3), inner: 0.9, segments: 20); // (the bell)
        Cyl(p, 0, 0, throatR * 0.92, z1 - 0.03, z1 - 0.012, Glow, "", segments: 16, glow: true); // (the glow in its throat)
        foreach (var zb in new[] { 0.45, 0.7 })
        {
            var z = z1 + (len - z1) * zb;
            var rb = throatR + (mouth - throatR) * zb + 0.025;
            Cyl(p, 0, 0, rb, z - 0.04, z + 0.04, Copper, "copper", inner: Math.Round((rb - 0.06) / rb, 3), segments: 20); // (cooling bands)
        }
        Hidden(p, -r0, -r0, 0, r0, r0, len);
        p.Sock("mount", P(0, 0, 0), "-z");
        p.Sock("train", P(0, 0, 0), "-z"); // (its train welded straight to its back, through a Round Module Plug's hole: an engine module on a ship design's engine socket, Sean 2026-12-03)
        p.Set(("thruster", Kw(("force", f), ("spool", NozSpool[s]), ("exhaust", "+z"), ("at", Py.L(0, 0, len)), ("burnRate", Py.Round(f / 1e6 * HullBurn, 4)), ("gimbal", 3), ("gimbalRate", 10))),
            ("ports", Py.L(BigDriveParts.PipePort("Fuel in", "in", [Py.Round(r0, 3), 0, 0.06], "+x", "fuel"))));
        p.Set(("flame", Py.L(Kw(("at", Py.L(0, 0, len)), ("dir", "+z"), ("radius", Py.Round(mouth * 0.9, 3)), ("length", Py.Round(mouth * 4, 3)), ("kind", "Rocket")))));
        p.Set(("works", Kw(("needs", needs.Select(k => (object?)ConstructWorks.KindNames[(int)k]).ToList()))));
        return p.Stats(NozMass[s], NozHealth[s], 25);
    }

    // ---- the nacelles: a hollow clad housing round the same engine, mended through a hatch --------------------------

    // Drive Nacelle (S, M): the housing's flat distance and the flats' half length, its length (tail plate to nose), mass, health.
    private static readonly double[] NacF = [0.9, 1.15], NacLen = [3.0, 4.8], NacMass = [1400, 3200], NacHealth = [3000, 5000];

    /// <summary>
    /// A Drive Nacelle (ship-works.md 15, rule 5): a hollow, clad housing hung outside on a pylon (its top), its tail plate a mount.
    /// A Drive Nozzle bolts to the tail plate outside; inside, behind it, is the same engine a hull drive has: a Drive Core (S), or a
    /// Drive Core and a Fuel Pump (M), bolted to the plate's inner face on the nozzle's axis. Only the cowl's thin armour is round
    /// it, and it is mended from outside, through the service hatch on its starboard flank.
    /// </summary>
    private static Part Nacelle(int s)
    {
        var (f, len) = (NacF[s], NacLen[s]);
        var p = new Part($"Drive Nacelle {SizeName[s]}", Small, Section, Desc($"A drive nacelle: a hollow armoured housing hung outside a ship on a pylon (its top). Its tail plate is a Hull Mount: a Drive Nozzle {SizeName[s]} bolts to it outside, and its engine ({(s == 0 ? "a Drive Core S" : "a Drive Core M and a Fuel Pump M")}) to the plate's inner face, inside. It takes no room in the hull, but has only the cowl's armour, and is mended through its hatch from outside: on a space walk, or landed."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        var c = EngineHousing.HalfFlat(f);
        var z0 = -len + 0.6; // (the bulkhead behind the nose)
        EngineHousing.Draw(p, (x, y, z) => P(x, y, z), 0, 0, f, c, z0, 0, 1, Steel, Clad, Dark, Hazard, "worn paint", CoreR[s], CoreD[s], s == 0 ? CoreD[0] : CoreD[1] + PumpD[1]);
        // The nose: a short cone forward of the bulkhead.
        EngineHousing.Ring(p, (x, y, z) => P(x, y, z), 0, 0, f * 0.45, c * 0.45, -len, f, c, z0 - 0.004, Steel, "worn paint");
        // A grab rail along the top, a band of hazard paint round the tail.
        foreach (var z in new[] { -len * 0.7, -len * 0.3 })
            Look(p, -0.03, f + 0.02, z - 0.03, 0.03, f + 0.2, z + 0.03, "#9a9c98", "steel");
        Look(p, -0.025, f + 0.18, -len * 0.7 - 0.04, 0.025, f + 0.23, -len * 0.3 + 0.04, Hazard, "worn paint");
        p.Sock("pylon", P(0, f + 0.03, Math.Round(-len / 2, 2)), "+y");
        Solid(p, -0.3, f - 0.06, -len / 2 - 0.4, 0.3, f + 0.03, -len / 2 + 0.4, Dark, "dirty steel"); // (the pylon's pad, through the shell and 10 mm proud of it)
        p.Set(("worksPiece", Kw(("kind", "mount"), ("service", "outside"))), ("collider", "boxes"));
        return p.Stats(NacMass[s], NacHealth[s], 15);
    }

    /// <summary>The Service Hatch: a hinged armoured lid for a nacelle's service opening (1 by 0.8 m), opened with F from outside.</summary>
    private static Part Hatch()
    {
        var (w, h) = (EngineHousing.HatchW - 0.04, EngineHousing.HatchH - 0.04);
        var p = new Part(EngineHousing.HatchPart, Small, Section, Desc("A hinged armoured lid for a drive nacelle's service opening, 1 by 0.8 m: F opens it from outside, to reach the engine behind it."),
            role: "door", tool: "wrench", material: "steel", color: Clad, group: Group);
        p.Add(Box([-0.02, -h / 2, -0.02], [w, h / 2, 0.02], Clad, shape: Kw(("finish", "painted plating"))));
        p.Add(Box([0.06, -h / 2 + 0.06, -0.026], [w - 0.06, h / 2 - 0.06, 0.026], Trim, detail: true, shape: Kw(("finish", "painted plating"))));
        p.Add(Box([w - 0.16, -0.12, -0.06], [w - 0.1, 0.12, -0.026], "#9a9c98", detail: true, shape: Kw(("finish", "steel"), ("use", true), ("paintable", false)))); // (its handle, outside)
        foreach (var y in new[] { -h / 2 + 0.1, h / 2 - 0.1 })
            p.Add(Box([0.02, y - 0.04, -0.035], [0.1, y + 0.04, -0.02], Dark, detail: true, shape: Kw(("finish", "dirty steel")))); // (hinge straps)
        p.Sock("hang", [-0.02, 0, 0], "-x");
        p.Set(("door", Kw(("kind", "swing"), ("axis", "+y"), ("pivot", Py.L(0, 0, -0.02)), ("angle", 90), ("seconds", 0.8), ("hang", "hang"))));
        return p.Stats(90, 1500, 25, 2.0);
    }

    // ---- the works: sections of one cylinder behind the nozzle ------------------------------------------------------

    /// <summary>A works section's sockets: its front face (to the mount, or the section before it), its back (the next section)
    /// and its saddles' feet.</summary>
    private static void PieceSockets(Part p, double r, double d)
    {
        p.Sock("front", P(0, 0, 0), "+z");
        p.Sock("back", P(0, 0, -d), "-z");
        // (no side sockets: the gauge, a pump's motor and an exchanger's fins stand out of the sides, and the stack goes on along its line)
        p.Sock("deck", P(0, -Math.Round(r + Saddle, 3), Math.Round(-d / 2, 2)), "-y");
    }

    private const double Inside = 0.92; // a section's solid box's half width, a share of its round's radius

    /// <summary>A section's solid: the cylinder as a box a little inside its round, down to its saddles' feet, and the face that meets what is in front.</summary>
    private static void SectionHull(Part p, double r, double d)
    {
        var side = Math.Floor(r * Inside * 100) / 100;
        Hidden(p, -side, -r - Saddle, -d, side, side, -0.02);
        var face = Math.Min(0.4, side); // (the face that meets the mount: 0.8 m square, as wide as the section on an XS)
        Hidden(p, -face, -face, -0.02, face, face, 0);
        p.Set(("collider", "boxes")); // (its round is a look: the fins' and rings' 24-sided tubes have no hull; the solid box stands for it)
    }

    /// <summary>A saddle under a section's cylinder at <paramref name="z"/>: a cradle from its feet up into the round.</summary>
    private static void SaddleAt(Part p, double r, double z, double half = 0.1)
    {
        Look(p, -r * 0.72, -r - Saddle + 0.003, z - half, r * 0.72, -r * 0.45, z + half, Dark, "dirty steel");
        Look(p, -r * 0.8, -r - Saddle + 0.003, z - half - 0.02, r * 0.8, -r - Saddle + 0.05, z + half + 0.02, Bed, "dirty steel"); // (its foot plate)
    }

    /// <summary>The flange where a section meets the mount or the section before it: the mount ring's own size on a core, else the section's.</summary>
    private static double FlangeR(int s) => Math.Min(NozCollar[Math.Min(s, 2)] + 0.24, CoreR[s] + Saddle - 0.01); // (no lower than its saddles' feet)

    /// <summary>Bolt heads round a flange or ring: n of them at radius rr, on the band from z0 to z1 (a cylinder's joint).</summary>
    private static void Bolts(Part p, double rr, double z0, double z1, int n, double phase = 0)
    {
        for (var k = 0; k < n; k++)
        {
            var a = phase + Math.PI / n + k * 2 * Math.PI / n;
            var (x, y) = (rr * Math.Cos(a), rr * Math.Sin(a));
            Look(p, x - 0.022, y - 0.022, z0, x + 0.022, y + 0.022, z1, "#9a9c98", "steel");
        }
    }

    /// <summary>
    /// A band of cladding round a section from z0 to z1 (z0 nearer the front): two panels with a seam between them, a row of
    /// fasteners along each end (rule 2 of ship-works.md 15: a detailed, clad cylinder, never a bare tube).
    /// </summary>
    private static void Cladding(Part p, double r, double z0, double z1, string color = Clad)
    {
        var rc = Math.Round(Math.Max(r + 0.014, r / 0.975), 3); // (a tube's bore is at most 0.98 of it)
        var seam = (z0 + z1) / 2;
        Cyl(p, 0, 0, rc, z1, seam - 0.012, color, "painted plating", inner: Math.Round(r / rc, 3), segments: 24);
        Cyl(p, 0, 0, rc, seam + 0.012, z0, color, "painted plating", inner: Math.Round(r / rc, 3), segments: 24);
        foreach (var z in new[] { z0 - 0.05, z1 + 0.05 })
            Bolts(p, rc + 0.006, z - 0.02, z + 0.02, 6, Math.PI / 6); // (fasteners off the top and the sides, where the pipes and boards are)
    }

    /// <summary>A service panel on a section's side (sx -1 port, +1 starboard): a hatch plate a person opens to work on it, hazard edges, a handle.</summary>
    private static void ServicePanel(Part p, double r, double sx, double z0, double z1)
    {
        var (h, x0, x1) = (Math.Min(0.24, r * 0.4), r * 0.93, r + 0.04);
        Look(p, sx * x0, -h, z1, sx * x1, h, z0, Trim, "painted plating");
        Look(p, sx * x1, -h, z1, sx * (x1 + 0.012), h, z1 + 0.04, Hazard, "hazard paint");
        Look(p, sx * x1, -h, z0 - 0.04, sx * (x1 + 0.012), h, z0, Hazard, "hazard paint");
        Look(p, sx * x1, -0.04, (z0 + z1) / 2 - 0.08, sx * (x1 + 0.05), 0.04, (z0 + z1) / 2 + 0.08, "#9a9c98", "steel"); // (its handle)
    }

    /// <summary>A Drive Core: the reaction chamber, a long armoured cylinder bolted to the mount's inner face on the nozzle's
    /// axis, running into the ship: field coils round it, feed pipes along its top, a gauge on its side, saddles under it.</summary>
    private static Part Core(int s)
    {
        var (r, d) = (CoreR[s], CoreD[s]);
        var p = new Part($"Drive Core {SizeName[s]}", Small, Section, Desc($"A torch drive's reaction chamber: a cylinder {r * 2:0.#} m across and {d:0.#} m long that bolts to a Hull Mount's inner face right behind its nozzle and runs on into the ship. It serves {(CoreServes[s] < 1e6 ? $"{CoreServes[s] / 1e3:0} kN" : $"{CoreServes[s] / 1e6:0} MN")} of nozzles through that mount; a bigger drive's Fuel Pump and Coolant Exchanger bolt on behind it, the same cylinder going on. Leave a metre clear by its gauge to work on it."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        var fl = FlangeR(s);
        Cyl(p, 0, 0, fl, -0.12, -0.003, Trim, "dirty steel", segments: 24); // (the flange to the mount, the mount ring's size)
        Cyl(p, 0, 0, Math.Min(fl, r) * 0.82, -0.303, -0.117, Dark, "dirty steel", segments: 20); // (the neck through the flange)
        Cyl(p, 0, 0, r, -0.36, -d + 0.117, Chamber, "steel", segments: 24); // (the chamber, bare steel so it stands out from a painted deck: its ends inside its rings)
        Cyl(p, 0, 0, r * 1.04, -0.42, -0.3, Trim, "dirty steel", segments: 24); // (its front ring)
        Cyl(p, 0, 0, r * 1.04, -d + 0.12, -d + 0.003, Trim, "dirty steel", segments: 24); // (its back flange, for the section behind)
        foreach (var zf in new[] { 0.25, 0.55, 0.7 })
        {
            var z = -d * zf;
            Cyl(p, 0, 0, r + 0.03, z - 0.05, z + 0.05, Copper, "copper", inner: Math.Round(r / (r + 0.03), 3), segments: 24); // (field coils)
        }
        // Feed pipes along its top, on risers, and the gauge board on its starboard side.
        var pr = s == XS ? 0.035 : 0.05 + s * 0.015;
        var py = r + pr + 0.06;
        foreach (var x in new[] { -r * 0.3, r * 0.3 })
        {
            Cyl(p, x, py, pr, -d + 0.3, -0.5, Copper, "copper", segments: 8);
            foreach (var z in new[] { -d + 0.4, -0.6 })
                Look(p, x - pr * 0.7, r * 0.85, z - pr * 0.7, x + pr * 0.7, py - pr * 0.5, z + pr * 0.7, Copper, "copper");
        }
        var (gz, gh) = (-d * 0.825, d * 0.075); // (on the clad band behind the last coil: the service panels are forward)
        var gk = Math.Min(1, r / 0.6); // (the board's height: as drawn for an S and up, smaller on an XS)
        Look(p, r * 0.9, -0.25 * gk, gz - gh, r + 0.1, 0.25 * gk, gz + gh, Dark, "painted plating"); // (the gauge board)
        Look(p, r + 0.1, -0.05 * gk, gz - gh * 0.6, r + 0.115, 0.17 * gk, gz + gh * 0.6, Gauge, "", glow: true);
        Look(p, r + 0.1, -0.17 * gk, gz - gh * 0.6, r + 0.115, -0.1 * gk, gz + gh * 0.6, Glow, "", glow: true);
        foreach (var z in new[] { -d * 0.25, -d * 0.8 })
            SaddleAt(p, r, z);
        // The cladding (ship-works.md 15, rule 2): a band between the first two coils and one behind the last, each two panels
        // with a seam and their fasteners; bolts round the front ring and the back flange; a service panel to port, opposite the
        // gauge; a cable run along its port side under the panel.
        Cladding(p, r, -d * 0.25 - 0.07, -d * 0.55 + 0.07);
        Cladding(p, r, -d * 0.7 - 0.07, -d + 0.14);
        Bolts(p, r * 1.04 + 0.012, -0.4, -0.32, 10);
        Bolts(p, r * 1.04 + 0.012, -d + 0.03, -d + 0.1, 10);
        foreach (var sx in new[] { -1, 1 })
            ServicePanel(p, r, sx, -d * 0.31, -d * 0.49); // (one each side: whichever a person reaches, through a nacelle's hatch or from a walkway)
        var cy = -r * 0.62;
        var cx = -Math.Sqrt(r * r - cy * cy) - 0.02;
        Look(p, cx - 0.035, cy - 0.035, -d + 0.16, cx + 0.035, cy + 0.035, -0.44, Cable, "rubber");
        SectionHull(p, r, d);
        // The steam inlet (brief D's layout F): a solid boss on top between the feed pipes, its Steam in for a reactor's Hot Tap.
        var (bw, top) = (Math.Round(Math.Min(0.08, r * 0.3 - pr - 0.02), 3), Math.Round(r + 0.12, 3));
        p.Add(Box([-bw, Math.Floor(r * Inside * 100) / 100, Math.Round(-d * 0.4 - 0.06, 3)], [bw, top, Math.Round(-d * 0.4 + 0.06, 3)], Dark, shape: Kw(("finish", "dirty steel"))));
        PieceSockets(p, r, d);
        p.Set(("onBreak", "disable"), ("worksPiece", Kw(("kind", "core"), ("serves", CoreServes[s]))),
            ("ports", Py.L(BigDriveParts.PipePort("Steam in", "in", [0, top, Math.Round(-d * 0.4, 3)], "+y", "steam"))));
        return p.Stats(CoreMass[s], CoreHealth[s], 30);
    }

    /// <summary>A Fuel Pump: the next section of the drive's cylinder, the turbopump's volute round it, its motor on its side,
    /// pipes forward along its top and a pressure gauge. It is full of fuel, and burns when it is holed.</summary>
    private static Part Pump(int s)
    {
        var (r, d) = (CoreR[s], PumpD[s]);
        var p = new Part($"Fuel Pump {SizeName[s]}", Small, Section, Desc($"A torch drive's fuel pump: a section of the drive's cylinder that bolts on behind its Drive Core (or to the Hull Mount itself). It serves {PumpServes[s] / 1e6:0} MN of nozzles through that mount. It is full of fuel, and burns when it is holed."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        var rb = r * 0.94;
        Cyl(p, 0, 0, r * 1.02, -0.1, -0.003, Trim, "dirty steel", segments: 24); // (the front flange)
        Cyl(p, 0, 0, rb, -0.097, -d + 0.097, Hazard, "worn paint", segments: 24); // (the pump body: its ends inside its flanges)
        Cyl(p, 0, 0, r * 1.02, -d + 0.1, -d + 0.003, Trim, "dirty steel", segments: 24); // (the back flange)
        Cyl(p, 0, 0, r * 1.04, -d * 0.6, -d * 0.35, Dark, "dirty steel", inner: Math.Round(rb * 0.98 / (r * 1.04), 3), segments: 24); // (the volute, above its saddle's feet)
        // The motor on its starboard side, an outlet pipe forward along its top, the pressure gauge on the motor.
        var mr = r * 0.32;
        Cyl(p, rb + mr * 0.6, -r * 0.2, mr, -d * 0.85, -d * 0.2, Trim, "painted plating", segments: 12);
        Cyl(p, rb + mr * 0.6, -r * 0.2, mr * 1.08, -d * 0.85 - 0.003, -d * 0.78, Dark, "dirty steel", segments: 12); // (its end cap, a little past its end)
        var pr = 0.06 + s * 0.02;
        Cyl(p, 0, rb + pr + 0.04, pr, -d * 0.5, -0.12, Copper, "copper", segments: 8);
        Look(p, -pr * 0.7, rb * 0.9, -d * 0.5 - pr * 0.7, pr * 0.7, rb + 0.06, -d * 0.5 + pr * 0.7, Copper, "copper"); // (its riser)
        Look(p, rb + mr * 1.6 - 0.02, -r * 0.2 - 0.08, -d * 0.55 - 0.1, rb + mr * 1.6 + 0.01, -r * 0.2 + 0.12, -d * 0.55 + 0.1, Gauge, "", glow: true);
        SaddleAt(p, r, -d * 0.5);
        Bolts(p, r * 1.02 + 0.012, -0.09, -0.012, 10);
        Bolts(p, r * 1.02 + 0.012, -d + 0.012, -d + 0.09, 10);
        ServicePanel(p, r, -1, -d * 0.3, -d * 0.7);
        SectionHull(p, r, d);
        PieceSockets(p, r, d);
        p.Set(("onBreak", "disable"), ("worksPiece", Kw(("kind", "pump"), ("serves", PumpServes[s]))));
        return p.Stats(PumpMass[s], PumpHealth[s], 15);
    }

    /// <summary>A Coolant Exchanger L: the last section of a heavy drive's cylinder, its body ringed with radiator fins, manifolds at both ends.</summary>
    private static Part Exchanger()
    {
        var (r, d) = (CoreR[2], ExchangerD);
        var p = new Part("Coolant Exchanger L", Small, Section, Desc("A heavy torch drive's coolant exchanger: the last section of the drive's cylinder, ringed with radiator fins, bolted on behind its Fuel Pump (or its Drive Core, or the Hull Mount). It serves 20 MN of nozzles through that mount."),
            role: "frame", tool: "welder", material: "steel", color: Steel, group: Group);
        Cyl(p, 0, 0, r * 1.02, -0.1, -0.003, Copper, "copper", segments: 24); // (the front manifold)
        Cyl(p, 0, 0, r * 0.7, -0.097, -d + 0.097, Dark, "dirty steel", segments: 20); // (the body inside the fins: its ends inside the manifolds)
        Cyl(p, 0, 0, r * 1.02, -d + 0.1, -d + 0.003, Copper, "copper", inner: 0.8, segments: 24); // (the back manifold...)
        Cyl(p, 0, 0, r * 0.82, -d + 0.08, -d + 0.006, Trim, "dirty steel", segments: 24); // (...and its end plate)
        var n = 0;
        for (var z = -0.16; z > -d + 0.15; z -= 0.09, n++)
            Cyl(p, 0, 0, n % 2 == 0 ? r : r * 0.97, z - 0.02, z + 0.02, "#6a6f72", "steel", inner: 0.69, segments: 24); // (radiator fins, alternate ones a little smaller)
        foreach (var x in new[] { -r * 0.35, r * 0.35 })
            Look(p, x - 0.05, r * 0.9, -d + 0.12, x + 0.05, r + 0.06, -0.12, Copper, "copper"); // (coolant pipes along its top)
        Look(p, r * 0.9, 0.1, -d * 0.5 - 0.12, r + 0.06, 0.4, -d * 0.5 + 0.12, Dark, "painted plating"); // (its gauge board)
        Look(p, r + 0.06, 0.15, -d * 0.5 - 0.08, r + 0.075, 0.35, -d * 0.5 + 0.08, Gauge, "", glow: true);
        SaddleAt(p, r, -d * 0.5, 0.15);
        Bolts(p, r * 1.02 + 0.012, -0.09, -0.012, 10);
        SectionHull(p, r, d);
        PieceSockets(p, r, d);
        p.Set(("onBreak", "disable"), ("worksPiece", Kw(("kind", "exchanger"), ("serves", 20e6))));
        return p.Stats(2500, 5000, 20);
    }

    public void Make(PartOutput o)
    {
        var t = Works.Table();
        List<Part> parts = [];
        for (var s = 0; s < 3; s++)
            parts.Add(Mount(s));
        for (var s = 0; s < 3; s++)
            parts.Add(Nozzle(s, t));
        for (var s = 0; s < 3; s++)
            parts.Add(Core(s));
        parts.Add(Core(XS));
        parts.Add(Pump(1));
        parts.Add(Pump(2));
        parts.Add(Exchanger());
        parts.Add(Nacelle(0));
        parts.Add(Nacelle(1));
        parts.Add(Hatch());
        for (var s = 0; s < 3; s++)
        {
            // (the trunk's section turns inside the ring's bore, 2 cm clear, and inside its swept envelope; the bore inside the race)
            var half = Math.Sqrt(TrunkT[s] * TrunkT[s] + TrunkL[s] * TrunkL[s]) / 2;
            if (half > RingBore[s] - 0.02 || half > TrunkR[s] || RingBore[s] + 0.01 > 0.84 * RingR[s] - 0.03)
                throw new InvalidOperationException($"Turret Ring {SizeName[s]}: its trunk's half-diagonal {half:0.000} m must turn 2 cm clear inside the bore ({RingBore[s]} m) and inside TrunkR ({TrunkR[s]} m), the bore inside the race");
            parts.Add(Ring(s));
            parts.Add(Floor(s));
            parts.Add(Trunk(s));
        }
        parts.Add(Trunnion(0));
        parts.Add(Trunnion(1));
        parts.Add(Gunhouse(0));
        parts.Add(Gunhouse(1));
        for (var s = 0; s < 3; s++)
            parts.Add(Loader(s));
        parts.Add(Hoist(0));
        parts.Add(Hoist(1));
        parts.Add(Cradle());
        for (var s = 0; s < 3; s++)
            parts.Add(Capacitor(s));
        for (var s = 0; s < 3; s++)
            parts.Add(Emitter(s));
        for (var s = 0; s < 3; s++)
            parts.Add(Generator(s));
        parts.Add(Pod());
        WriteParts(o, Out, parts.Select(p => ("", p)));
    }
}

/// <summary>
/// What a ship's generator uses to give its drives works (docs/sandbox/design/ship-works.md 9): the needs from the table, a
/// ship's own piece flagged as a mount, and a head's block.
/// </summary>
public static class Works
{
    private static ShipWorks? _table;

    /// <summary>The table, read from the repo (the part kit runs from it).</summary>
    public static ShipWorks Table()
    {
        if (_table != null)
            return _table;
        var t = ShipWorks.Load(Path.Combine(PartKit.FindRoot(), "Constructs", "ShipWorks.json"));
        if (t.Problem.Length > 0)
            throw new InvalidOperationException(t.Problem);
        return _table = t;
    }

    /// <summary>The kinds a drive of this type and thrust needs, as the part file names them.</summary>
    public static List<object?> NeedsFor(ShipWorks t, string type, double force) => [.. t.NeedsFor(type, (float)force).Select(k => (object?)ConstructWorks.KindNames[(int)k])];

    /// <summary>A main drive's "works" block: the engine parts it needs behind its bell, and for a drive on a nacelle's tail
    /// (<paramref name="nacelle"/>) that they are serviced outside, through the nacelle's hatch. Lift jets and retros get none
    /// (ship-works.md 15, rule 6: only main drives have engines).</summary>
    public static void Head(Part p, ShipWorks t, string type, double force, bool nacelle = false)
    {
        if (nacelle)
            p.Set(("works", Kw(("needs", NeedsFor(t, type, force)), ("service", "outside"))));
        else
            p.Set(("works", Kw(("needs", NeedsFor(t, type, force)))));
    }

    /// <summary>Flags a ship's own piece (a stern, a collar, a nacelle) as a mount: each drive through it has its engine bolted to
    /// its inner face, on the drive's axis. <paramref name="outside"/>: a nacelle's, mended through its hatch from outside.</summary>
    public static void Mount(Part p, bool outside = false) =>
        p.Set(("worksPiece", outside ? Kw(("kind", "mount"), ("service", "outside")) : Kw(("kind", "mount"))));

    /// <summary>
    /// The Service Hatch on a nacelle's <c>"hatch"</c> socket (EngineHousing), turned so it is upright in the opening and swings
    /// outwards: its far edge goes aft, its inner face (its +z) faces the engine. <paramref name="side"/>: the flat it is in (+1: +x).
    /// </summary>
    public static int HangHatch(BuildingParts.Blueprint bp, int on, int side)
    {
        for (var r = 0; r < 24; r++)
            if (BuildingParts.Apply(r, [1, 0, 0]) is [0, 0, 1] && BuildingParts.Apply(r, [0, 0, 1]) is var z && z[0] == -side && z[1] == 0 && z[2] == 0)
                return bp.HangTurned(EngineHousing.HatchPart, on, "hatch", "hang", r);
        throw new InvalidOperationException("no turn hangs a Service Hatch that way");
    }
}

/// <summary>
/// An engine housing (ship-works.md 15, rule 5): the tail of a nacelle or a pod made hollow round the same engine a hull drive has.
/// An octagon of clad plates (flats <c>f</c> from its axis, each flat <c>2c</c> wide) from a bulkhead at <c>z0</c> back to its tail
/// at <c>z1</c>; the tail plate (0.3 m, the last of it) is what the drive bolts to outside and the engine's front flange inside; a
/// 1 by 0.8 m service opening in the flat on side <c>side</c> (+1: +x), beside the engine's service panel, with a hatch socket on
/// its forward jamb; rails under the engine's saddles. Every generator that makes a nacelle calls this, so they agree.
/// Coordinates go through <c>at</c> (a generator's own half-cell shift); +z is aft.
/// </summary>
public static class EngineHousing
{
    public const double HatchW = 1.0, HatchH = 0.8, Wall = 0.04, TailPlate = 0.3;
    public const string HatchPart = "Service Hatch 1x0.8 m";

    /// <summary>The flats' half width for flat distance f: a regular octagon's, or wider so the service opening fits in one.</summary>
    public static double HalfFlat(double f) => Math.Round(Math.Max(f * Math.Tan(Math.PI / 8), HatchH / 2 + 0.06), 3);

    /// <summary>The octagon's corners at z (flat f, half width c), round (cx, cy), starting on +x above the axis and going round.</summary>
    public static double[][] Octagon(Func<double, double, double, double[]> at, double cx, double cy, double f, double c, double z) =>
        [at(cx + f, cy + c, z), at(cx + c, cy + f, z), at(cx - c, cy + f, z), at(cx - f, cy + c, z), at(cx - f, cy - c, z), at(cx - c, cy - f, z), at(cx + c, cy - f, z), at(cx + f, cy - c, z)];

    /// <summary>A convex polygon as a drawn plate <paramref name="thick"/> thick about it (a "hull" shape).</summary>
    public static void Sheet(Part p, double[][] pts, string color, string finish, double thick = Wall)
    {
        double[]? n = null;
        for (var i = 2; i < pts.Length && n == null; i++)
        {
            var a = pts[1].Zip(pts[0], (u, v) => u - v).ToArray();
            var b = pts[i].Zip(pts[0], (u, v) => u - v).ToArray();
            double[] cr = [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
            var l = Math.Sqrt(cr[0] * cr[0] + cr[1] * cr[1] + cr[2] * cr[2]);
            if (l > 1e-4)
                n = [cr[0] / l, cr[1] / l, cr[2] / l];
        }
        if (n == null)
            return;
        var both = new List<double[]>();
        foreach (var q in pts)
            foreach (var sg in new[] { -1, 1 })
                both.Add([.. Enumerable.Range(0, 3).Select(k => Py.Round(q[k] + sg * n[k] * thick / 2, 4))]);
        double[] mn = [.. Enumerable.Range(0, 3).Select(k => both.Min(q => q[k]))];
        double[] mx = [.. Enumerable.Range(0, 3).Select(k => both.Max(q => q[k]))];
        p.Add(Box(mn, mx, color, detail: true, shape: Kw(("shape", "hull"), ("points", both.Select(q => (object?)q.Select(x => (object?)x).ToList()).ToList()), ("paintable", false), ("finish", finish))));
    }

    /// <summary>A solid between two octagons (a nose cone, a collar): drawn only.</summary>
    public static void Ring(Part p, Func<double, double, double, double[]> at, double cx, double cy, double fa, double ca, double za, double fb, double cb, double zb, string color, string finish)
    {
        var both = Octagon(at, cx, cy, fa, ca, za).Concat(Octagon(at, cx, cy, fb, cb, zb)).Select(q => q.Select(x => Py.Round(x, 4)).ToArray()).ToList();
        double[] mn = [.. Enumerable.Range(0, 3).Select(k => both.Min(q => q[k]))];
        double[] mx = [.. Enumerable.Range(0, 3).Select(k => both.Max(q => q[k]))];
        p.Add(Box(mn, mx, color, detail: true, shape: Kw(("shape", "hull"), ("points", both.Select(q => (object?)q.Select(x => (object?)x).ToList()).ToList()), ("paintable", false), ("finish", finish))));
    }

    private static void Hid(Part p, Func<double, double, double, double[]> at, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        if (Math.Abs(x1 - x0) < 0.05 || Math.Abs(y1 - y0) < 0.05 || Math.Abs(z1 - z0) < 0.05)
            return;
        var a = at(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1));
        var b = at(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1));
        p.Add(Box(a, b, hidden: true));
    }

    private static void Solid(Part p, Func<double, double, double, double[]> at, double x0, double y0, double z0, double x1, double y1, double z1, string color, string finish, bool detail = false)
    {
        var (a, b) = (at(x0, y0, z0), at(x1, y1, z1)); // (at may mirror: the corners are sorted after it)
        p.Add(Box([.. a.Zip(b, Math.Min)], [.. a.Zip(b, Math.Max)], color, detail: detail, shape: Kw(("finish", finish))));
    }

    /// <summary>Where the service opening's forward edge is: centred on the engine's service panels (its Drive Core's, coreD long, bolted at z1 less the tail plate).</summary>
    public static double HatchZ(double z1, double coreD) => Math.Round(z1 - TailPlate - coreD * 0.4 - HatchW / 2, 3);

    /// <summary>
    /// Draws the housing (see the class) and its sockets: <c>"core"</c> on the tail plate's inner face (a Drive Core's front, on the
    /// axis), <c>"drive"</c> on its outer face (the drive's front), <c>"hatch"</c> on the opening's forward jamb (the Service Hatch's
    /// hang). <paramref name="coreR"/> and <paramref name="stackLen"/>: the engine's radius and length, for the rails under its saddles.
    /// </summary>
    public static void Draw(Part p, Func<double, double, double, double[]> at, double cx, double cy, double f, double c, double z0, double z1, int side,
        string shell, string shell2, string frame, string hazard, string finish, double coreR, double coreD, double stackLen)
    {
        var zt = z1 - TailPlate;
        var hz0 = HatchZ(z1, coreD);
        var hz1 = hz0 + HatchW;
        var hy = HatchH / 2;
        if (hz0 < z0 + 0.1 || hz1 > zt - 0.05)
            throw new InvalidOperationException($"{p.D["name"]}: the service opening ({hz0:0.00} to {hz1:0.00}) doesn't fit between the bulkhead ({z0:0.00}) and the tail plate ({zt:0.00})");
        if (coreR + 0.12 > f - Wall)
            throw new InvalidOperationException($"{p.D["name"]}: an engine {coreR:0.00} m round doesn't fit in a housing {f:0.00} m to its flats");
        // The shell: eight clad plates, the one on the hatch's side cut round the opening (strips over and under it).
        double[] V(int i, double z) => Octagon(at, cx, cy, f, c, z)[i & 7];
        double[] Q(double x, double y, double z) => at(cx + side * x, cy + y, z);
        var flat = side > 0 ? 7 : 3; // (the facet from corner 7 to 0 is the +x flat; from 3 to 4 the -x flat)
        for (var i = 0; i < 8; i++)
        {
            var col = i % 2 == 0 ? shell : shell2;
            var e = i % 2 == 0 ? 0 : 0.0025; // (neighbouring plates meet at their edges: their ends are staggered, so no two end caps share a plane)
            var (za, zs) = (z0 + e, z1 - 0.003 - e);
            if (i != flat)
            {
                Sheet(p, [V(i, za), V(i + 1, za), V(i + 1, zs), V(i, zs)], col, finish);
                continue;
            }
            // (the cut plate stops 4 mm short of the jambs, which cover its ends)
            Sheet(p, [Q(f, -c, za), Q(f, c, za), Q(f, c, hz0 - 0.004), Q(f, -c, hz0 - 0.004)], col, finish);
            Sheet(p, [Q(f, -c, hz1 + 0.004), Q(f, c, hz1 + 0.004), Q(f, c, zs), Q(f, -c, zs)], col, finish);
            if (c - hy > 0.015)
                foreach (var sy in new[] { -1, 1 })
                    Sheet(p, [Q(f, sy * hy, hz0 + 0.004), Q(f, sy * c, hz0 + 0.004), Q(f, sy * c, hz1 - 0.004), Q(f, sy * hy, hz1 - 0.004)], col, finish);
        }
        // The opening's frame on the outside: dark jambs, hazard over and under it.
        var xo = f + Wall / 2;
        // (the forward jamb is solid: the hatch hangs on its aft face, through the shell's thickness)
        Solid(p, Q, f - 0.06, -hy - 0.05, hz0 - 0.05, xo + 0.02, hy + 0.05, hz0, frame, "painted steel");
        Solid(p, Q, xo - 0.003, -hy - 0.05, hz1, xo + 0.02, hy + 0.05, hz1 + 0.05, frame, "painted steel", detail: true);
        foreach (var sy in new[] { -1, 1 })
            Solid(p, Q, xo - 0.003, sy * (hy + 0.003), hz0, xo + 0.02, sy * (hy + 0.048), hz1, hazard, "hazard paint", detail: true);
        // The bulkhead, and a collar round the tail.
        Sheet(p, [.. Octagon(at, cx, cy, f - 0.01, c - 0.004, z0 + 0.026)], frame, "dirty steel"); // (its face 6 mm in from the plates' ends)
        Ring(p, at, cx, cy, f + 0.03, c + 0.012, zt + 0.06, f + 0.03, c + 0.012, z1 - 0.06, frame, "dirty steel");
        // The tail plate: the mount, as thick as the hull there, its inner face where the engine bolts on.
        Ring(p, at, cx, cy, f - Wall / 2 - 0.006, c - 0.003, zt, f - Wall / 2 - 0.006, c - 0.003, z1 - 0.008, frame, "plated steel");
        var a = Math.Round(Math.Min(f - Wall, (f + c) / 2) * 0.96, 3);
        Hid(p, at, cx - a, cy - a, zt, cx + a, cy + a, z1);
        // The walls a player stands against (the corners' gaps are too small to pass), the opening left clear; the bulkhead.
        var (wi, wo) = (f - 0.085, f - Wall / 2 - 0.005);
        Hid(p, at, cx - c, cy + wi, z0 + 0.06, cx + c, cy + wo, zt);
        Hid(p, at, cx - c, cy - wo, z0 + 0.06, cx + c, cy - wi, zt);
        Hid(p, at, cx - side * wo, cy - c, z0 + 0.06, cx - side * wi, cy + c, zt);
        Hid(p, at, cx + side * wi, cy - c, z0 + 0.06, cx + side * wo, cy + c, hz0);
        Hid(p, at, cx + side * wi, cy - c, hz1, cx + side * wo, cy + c, zt);
        var b = Math.Round((f + c) / 2 * 0.96, 3);
        Hid(p, at, cx - b, cy - b, z0, cx + b, cy + b, z0 + 0.06);
        // Rails under the engine's saddles, from the shell's floor up to its feet.
        var feet = coreR + ShipWorksParts.Saddle;
        if (wi - feet > 0.06)
            foreach (var sx in new[] { -1, 1 })
                Solid(p, at, cx + sx * coreR * 0.62 - 0.05, cy - wi, zt - stackLen + 0.1, cx + sx * coreR * 0.62 + 0.05, cy - feet - 0.003, zt - 0.1, frame, "dirty steel");
        p.Sock("core", at(cx, cy, zt), "-z");
        p.Sock("drive", at(cx, cy, z1), "+z");
        p.Sock("hatch", at(cx + side * f, cy, hz0), "+z");
    }
}
