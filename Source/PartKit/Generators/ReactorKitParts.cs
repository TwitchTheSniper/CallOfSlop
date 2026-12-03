using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The modular reactor kit (Sean, 2026-12-02: the "Modular Ship Reactors" page, brief D): a ship's reactor built the way an engine train
/// is, round pieces welded bore to bore, each with one job (ConstructReactor.cs). Seven pieces and two safety add-ons (the Scram Valve and the Control Collar) in three bores, S (1.0 m across), M (1.5 m)
/// and L (2.4 m):
/// <list type="bullet">
/// <item>Core Segment: the burn, 1.5 MW for each metre of length times diameter squared; both its ends must be closed.</item>
/// <item>End Dome: closes a stack's hot end.</item>
/// <item>Reactor Injector: meters fuel into the cores through its Fuel in (a pipe), 0.025 L/s for each MW.</item>
/// <item>Turbine Section and Alternator Section: heat to a shaft to power, as one pair (the less of the two turns).</item>
/// <item>Direct Converter: heat straight to power at two thirds of a core's rating for its size, following the load at once.</item>
/// <item>Reactor Exchanger: carries the stack's heat into the ship's heat loop; with none the stack holds at a tenth. Two side mounts
/// take a Hull Radiator each.</item>
/// <item>Coolant Pump (a layout add-on, its rows after the Scram Valve's and Control Collar's): radiators past 20 m from every exchanger shed only with one aboard.</item>
/// </list>
/// A core's Steam out (on its top) piped to a turner's Steam in in another stack joins the two into one plant; an End Dome's "foot"
/// stands a stack upright. A Hot Tap (layout F) pipes core heat to a drive's chamber.
/// Frame (as an engine train's): a piece's origin is the middle of its front face (+z), its body along -z, sockets "front" (+z, at 0)
/// and "back" (-z, at its length), and "bottom" (-y) on its cradle's foot so a stack stands on a deck. A piece's front flange is 3 mm in
/// from its face and a little wider than its back flange, so two welded pieces' flanges never share a face. Writes Constructs/Parts/ReactorKit.
/// </summary>
public sealed class ReactorKitParts : IPartGenerator
{
    public string Name => "reactor_kit";

    public const string Out = "Constructs/Parts/ReactorKit", Section = "Ship reactors", Group = "Ship";

    private const string Clad = "#6c7378", Steel = "#5a6065", Trim = "#8a9096", Dark = "#2e3134", Hazard = "#d8a020", Copper = "#9a6038",
        Bolt = "#9a9c98", Lamp = "#2a5a7a", Pipe = "#4a5a52", Pale = "#b8bdc4";

    /// <summary>MW a core makes for each m of length times m2 of bore (ConstructReactor.CoreMwPerM3: the readouts' figure).</summary>
    public const double CoreMw = 1.5;

    /// <summary>The bores: a letter, the width across the joint flanges (m) and the part class.</summary>
    public static readonly (string Size, double D, Cls Cls)[] Sizes = [("S", 1.0, Small), ("M", 1.5, Medium), ("L", 2.4, Large)];

    /// <summary>A piece: its name, its kind, its length (of D), its rating (MW per D cubed; 0 none), its mass (kg per D cubed), steel and copper (units per D cubed), seconds to assemble.</summary>
    public static readonly (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc)[] Pieces =
    [
        ("Core Segment", "Core", 1.0, CoreMw, 2_200, 140, 20, 40,
            "A reactor stack's burn: it makes {0} MW of heat. Weld it between two pieces of its bore (an End Dome, a Reactor Injector, another core or a converter): an open end won't light."),
        ("End Dome", "Dome", 0.45, 0, 700, 60, 0, 15,
            "Closes a reactor stack's hot end: weld it to a Core Segment's open end."),
        ("Reactor Injector", "Injector", 0.5, 0, 900, 50, 15, 25,
            "Meters fuel into a reactor stack's cores: run a fuel pipe to its Fuel in (0.025 L/s for each MW). Every stack needs one."),
        ("Turbine Section", "Turbine", 1.1, CoreMw, 1_600, 110, 10, 35,
            "Turns {0} MW of a reactor stack's heat on a shaft: weld an Alternator Section to it. It spools up in about eight seconds."),
        ("Alternator Section", "Alternator", 1.0, CoreMw, 1_800, 70, 70, 35,
            "Makes {0} MW of power from a Turbine Section's shaft, welded on beside it."),
        ("Direct Converter", "Converter", 1.3, CoreMw * 0.65, 1_400, 60, 60, 40,
            "Turns {0} MW of a reactor stack's heat straight into power, with no shaft: less for its size than a turbine, but it follows the load at once."),
        ("Reactor Exchanger", "Exchanger", 0.8, CoreMw, 1_200, 70, 50, 30,
            "Carries {0} MW of a reactor stack's waste heat into the ship's heat loop, for its radiators to shed. A stack with none holds at a tenth of what its cores make. Its two side mounts take a Hull Radiator each (an outboard pod's wings)."),
    ];

    /// <summary>
    /// The safety add-ons (Sean, 2026-12-02: "scram and relight, and if it's damaged sufficiently it can explode"; ConstructReactor's
    /// damage rule). Written after <see cref="Pieces"/> in every size, and their Assembling rows after all of the pieces' rows.
    /// </summary>
    public static readonly (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc)[] AddOns =
    [
        ("Scram Valve", "ScramValve", 0.4, 0, 800, 45, 10, 25,
            "Weld it into a reactor stack: when a core is hurt it dumps the burn safely, so the stack relights in 30 s and not from cold, and it stops a critical core by itself."),
        ("Control Collar", "Collar", 0.4, 0, 600, 35, 15, 20,
            "Weld it into a reactor stack. Its Force relight setting runs a hurt core anyway: power over safety, and a core under a quarter of its health goes critical. Turn it off to shut a forced core down."),
    ];

    /// <summary>The layouts' add-ons (brief D, 2026-12-03: the page's outboard pod). Written after <see cref="AddOns"/> in every size, their rows after all of those.</summary>
    public static readonly (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc)[] LayoutAddOns =
    [
        ("Coolant Pump", "Pump", 0.6, 0, 800, 50, 20, 25,
            "Drives a ship's heat loop past its exchangers' reach: with a working one in any stack aboard, Hull Radiators further than 20 m from every Reactor Exchanger shed too (an outboard pod, wings on a far pylon)."),
    ];

    /// <summary>The drive-coupled add-on (brief D, 2026-12-03: the page's layout F). Written after <see cref="LayoutAddOns"/> in every size, its rows after all of those.</summary>
    public static readonly (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc)[] DriveAddOns =
    [
        ("Hot Tap", "Tap", 0.6, CoreMw * 0.5, 900, 60, 10, 25,
            "Pipes {0} MW of a reactor stack's core heat to a torch drive: run a pipe from its Steam out to the Steam in of a Drive Core or Reaction Chamber. While the reactor runs, that drive burns 30% less fuel above half throttle. The heat it takes makes no power."),
    ];

    /// <summary>
    /// The run add-ons (brief D, 2026-12-03: the page's "Add-ons that change how it runs", each one welded piece that gives the engineer a
    /// lever at a cost; ConstructReactor's Step). Written after <see cref="DriveAddOns"/> in every size, their rows after all of those.
    /// </summary>
    public static readonly (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc)[] RunAddOns =
    [
        ("Governor", "Governor", 0.4, 0, 600, 35, 20, 25,
            "Weld it into a reactor stack: its dial (or a wire into it, -1 to 1) runs the plant from Economy, 80% of its output at 70% of the fuel, to Power, 110% at 130%."),
        ("Surge Ring", "Surge", 0.4, 0, 700, 45, 15, 25,
            "Weld it into a reactor stack and wire a button or a lever into it. While its wire is on the plant gives 25% more at twice the fuel, for up to 20 s; then it is held to 90% for 40 s while it recovers."),
        ("Confinement Sleeve", "Sleeve", 0.5, CoreMw * 0.3, 1_000, 50, 40, 30,
            "Weld it into a reactor stack: its field drives the cores harder, {0} MW more heat for the turners to use, and takes 5% of what the plant gives to run."),
        ("Capacitor Tap", "CapTap", 0.4, CoreMw * 0.5, 700, 35, 40, 25,
            "Weld it into a reactor stack: the plant puts up to {0} MW of its spare output straight into the ship's Capacitor Banks, past their refill rate, so energy guns fill faster in a fight."),
        ("Start Cell", "StartCell", 0.4, 0, 500, 30, 25, 20,
            "Weld it into a reactor stack: a cold start (after a scram with no Scram Valve, or a burst) then needs no ship charge, where with flat batteries it would take 2 minutes more. One start, then it recharges over 5 minutes."),
        ("Heat Sink", "HeatSink", 0.6, CoreMw, 1_600, 90, 10, 30,
            "Weld it into a reactor stack with a Reactor Exchanger: it holds 90 s of {0} MW in the ship's heat loop, so the loop takes a long burn or folded radiators before anything is cut."),
        ("Core Fuel Buffer", "Buffer", 0.5, 0, 800, 45, 5, 20,
            "Weld it into a reactor stack: a lit plant runs on for 15 s after its fuel is cut (a shot-through line, an empty tank), and it fills again while fed. Each one adds."),
        ("Core Armour", "Armour", 0.3, 0, 900, 70, 0, 20,
            "Weld it into a reactor stack: each one takes 15 off every hit on the stack's cores, and with any fitted a burst's blast is halved."),
        ("Reactor Sensor Ring", "Sensor", 0.3, 0, 400, 20, 15, 20,
            "Weld it into a reactor stack. Its four data outputs give the plant's level (%), the ship's heat store (%), its worst core's health (%) and its state (0 runs, 1 scrammed, 2 critical), for gauges, displays and logic."),
    ];

    /// <summary>
    /// The last two of the page's add-ons (2026-12-03: the Shaft Take-off and the Baffle). Written after <see cref="RunAddOns"/> in every
    /// size, their rows after all of those.
    /// </summary>
    public static readonly (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc)[] ShaftAddOns =
    [
        ("Shaft Take-off", "TakeOff", 0.5, CoreMw * 0.5, 1_200, 70, 10, 30,
            "Weld it into a reactor stack with a Turbine Section: its Drive out (on its side) turns drills, hydraulic pumps and shaft rails on a ship with no engine, run a shaft link to their Drive in. It gives the shaft up to {0} MW at 3000 rpm, and what the shaft takes the Alternator doesn't get."),
        ("Baffle", "Baffle", 0.8, 0, 2_000, 110, 0, 30,
            "Weld it into a reactor stack: quiet running. While every reactor plant aboard has one, other craft's radar sees the ship at half its range; its plant gives 70% of its output."),
    ];

    private static double[] P(double x, double y, double z) => [x, y, z];

    /// <summary>Where along a turner its Steam in stands (clear of its casing bolts and fins).</summary>
    private static double SteamZ(string kind, double len) => kind == "Turbine" ? -len * 0.27 : -len * 0.5;

    private static void Look(Part p, double x0, double y0, double z0, double x1, double y1, double z1, string color, string finish, bool glow = false)
    {
        var shape = glow ? Kw(("glow", true), ("paintable", false)) : Kw(("finish", finish));
        p.Add(Box(P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)), color, detail: true, shape: shape));
    }

    private static void Hidden(Part p, double x0, double y0, double z0, double x1, double y1, double z1) =>
        p.Add(Box(P(Math.Min(x0, x1), Math.Min(y0, y1), Math.Min(z0, z1)), P(Math.Max(x0, x1), Math.Max(y0, y1), Math.Max(z0, z1)), hidden: true));

    /// <summary>A cylinder along z on the axis: taper the -z end's share of r, inner a tube's bore.</summary>
    private static void Cyl(Part p, double r, double z0, double z1, string color, string finish, double taper = 1, double inner = 0, int segments = 24, double x = 0, double y = 0)
    {
        var shape = Kw(("shape", inner > 0 ? "tube" : "cylinder"), ("segments", segments));
        if (finish.Length > 0)
            shape["finish"] = finish;
        if (inner > 0)
            shape["inner"] = Py.Round(inner, 4);
        if (taper < 1)
            shape["taper"] = Py.L(Py.Round(taper, 4), Py.Round(taper, 4));
        p.Add(Box(P(R(x - r), R(y - r), R(Math.Min(z0, z1))), P(R(x + r), R(y + r), R(Math.Max(z0, z1))), color, detail: true, shape: shape));
    }

    /// <summary>Bolt heads round a flange: n of them at radius rr, from z0 to z1 (s the head's half width).</summary>
    private static void Bolts(Part p, double rr, double z0, double z1, int n, double s)
    {
        for (var k = 0; k < n; k++)
        {
            var a = Math.PI / n + k * 2 * Math.PI / n;
            var (x, y) = (rr * Math.Cos(a), rr * Math.Sin(a));
            Look(p, R(x - s), R(y - s), R(z0), R(x + s), R(y + s), R(z1), Bolt, "steel");
        }
    }

    /// <summary>A piece's frame: its two joint flanges, its cradle and foot, its solid and sockets (a dome has no back).</summary>
    private static void Frame(Part p, double d, double len, bool back)
    {
        var f = 0.06 * d;
        Cyl(p, R(0.5 * d), -0.003, R(-f), Trim, "dirty steel", segments: 28); // (the front flange: the wider, 3 mm in)
        Bolts(p, R(0.46 * d), R(-f - 0.002), R(-f - 0.03 * d), 12, R(0.018 * d));
        if (back)
        {
            Cyl(p, R(0.49 * d), R(-len + f), R(-len + 0.003), Trim, "dirty steel", segments: 28); // (the back flange: 1% narrower)
            Bolts(p, R(0.45 * d), R(-len + f + 0.002), R(-len + f + 0.03 * d), 12, R(0.018 * d));
        }
        // The cradle: two saddles under the body down to a foot plate on the deck.
        var foot = -0.5 * d;
        foreach (var zc in back ? new[] { 0.25, 0.75 } : new[] { 0.5 })
        {
            var z = -len * zc;
            var w = 0.05 * d;
            Look(p, R(-0.36 * d), R(foot + 0.04 * d), R(z - w), R(0.36 * d), R(-0.3 * d), R(z + w), Steel, "dirty steel");
        }
        Look(p, R(-0.4 * d), R(foot), R(-len + 0.06 * d), R(0.4 * d), R(foot + 0.04 * d), R(-0.06 * d), Dark, "dirty steel"); // (the foot plate)
        Hidden(p, R(-0.34 * d), R(foot), R(-len), R(0.34 * d), R(0.34 * d), 0);
        p.Sock("front", P(0, 0, 0), "+z");
        if (back)
            p.Sock("back", P(0, 0, R(-len)), "-z");
        p.Sock("bottom", P(0, R(foot), R(-len / 2)), "-y", Small); // (a small socket at any bore: it stands on a deck's grid)
        p.Set(("collider", "boxes"), ("onBreak", "disable"));
    }

    private static Part Piece((string Size, double D, Cls Cls) s, (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc) k)
    {
        var d = s.D;
        var len = k.Len * d;
        var d3 = d * d * d;
        var rating = Py.Round(k.Rating * d3, 2);
        var desc = string.Format(k.Desc, rating.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)) + $" Bore {s.Size}: welds only to {s.Size} reactor pieces.";
        var p = new Part($"{k.Name} {s.Size}", s.Cls, Section, desc, role: "frame", tool: "welder", material: "steel", color: Clad, group: Group);
        var dome = k.Kind == "Dome";
        Frame(p, d, len, !dome);
        var f = 0.06 * d;
        var (z0, z1) = (-f + 0.002, -len + f - 0.002); // (the body between the flanges)
        var body = 0.44 * d;
        switch (k.Kind)
        {
            case "Core":
                Cyl(p, R(body), R(z0), R(z1), Clad, "painted steel");
                foreach (var zb in new[] { 0.3, 0.7 }) // (cooling ribs)
                    Cyl(p, R(body + 0.02 * d), R(-len * zb + 0.02 * d), R(-len * zb - 0.02 * d), Steel, "dirty steel", inner: 0.95);
                Cyl(p, R(body + 0.006), R(-len * 0.12), R(-len * 0.18), Hazard, "hazard paint", inner: 0.97);
                Cyl(p, R(body + 0.006), R(-len * 0.82), R(-len * 0.88), Hazard, "hazard paint", inner: 0.97);
                for (var a = 0; a < 4; a++) // (sight ports, lit from within)
                {
                    var ang = Math.PI / 4 + a * Math.PI / 2;
                    var (x, y) = (body * Math.Cos(ang), body * Math.Sin(ang));
                    if (y < -0.2 * d)
                        continue;
                    var q = 0.05 * d;
                    Look(p, R(x - q), R(y - q), R(-len * 0.42), R(x + q), R(y + q), R(-len * 0.58), Lamp, "", glow: true);
                }
                p.Add(Box(P(R(-0.07 * d), R(0.3 * d), R(-len * 0.5 - 0.07 * d)), P(R(0.07 * d), R(body + 0.08 * d), R(-len * 0.5 + 0.07 * d)), Pipe, shape: Kw(("finish", "painted steel")))); // (the steam take-off: solid, its Steam out on top)
                break;
            case "Dome":
                Cyl(p, R(body), R(z0), R(-len * 0.4), Clad, "painted steel");
                Cyl(p, R(body), R(-len * 0.4 - 0.002), R(-len + 0.004), Clad, "painted steel", taper: 0.35);
                Cyl(p, R(0.08 * d), R(-len + 0.006), R(-len - 0.03 * d), Steel, "steel", segments: 12); // (its vent boss)
                // Its foot (the page's tower): a solid pad round the boss, so the stack stands upright on a deck by its dome.
                p.Add(Box(P(R(-0.14 * d), R(-0.14 * d), R(-len - 0.04 * d)), P(R(0.14 * d), R(0.14 * d), R(-len + 0.002)), Dark, shape: Kw(("finish", "dirty steel"))));
                p.Sock("foot", P(0, 0, R(-len - 0.04 * d)), "-z", Small);
                break;
            case "Injector":
                Cyl(p, R(body), R(z0), R(z1), Steel, "dirty steel");
                Cyl(p, R(body + 0.015 * d), R(-len * 0.35), R(-len * 0.65), Pale, "painted steel", inner: 0.93);
                p.Add(Box(P(R(-0.08 * d), R(0.3 * d), R(-len * 0.6)), P(R(0.08 * d), R(body + 0.08 * d), R(-len * 0.4)), Hazard, shape: Kw(("finish", "hazard paint")))); // (the fuel valve body: solid, its Fuel in on top)
                break;
            case "Turbine":
                Cyl(p, R(body), R(z0), R(-len * 0.3), Clad, "painted steel");
                Cyl(p, R(body), R(-len * 0.3 - 0.002), R(z1), Clad, "painted steel", taper: 0.85);
                Cyl(p, R(body + 0.03 * d), R(-len * 0.12), R(-len * 0.24), Steel, "dirty steel", inner: 0.9); // (the casing's split ring)
                for (var a = 0; a < 6; a++) // (casing bolts along the top)
                    Look(p, R(-0.02 * d), R(body - 0.01 * d), R(-len * (0.35 + a * 0.08)), R(0.02 * d), R(body + 0.025 * d), R(-len * (0.35 + a * 0.08) - 0.03 * d), Bolt, "steel");
                p.Add(Box(P(R(-0.07 * d), R(0.3 * d), R(SteamZ(k.Kind, len) - 0.04 * d)), P(R(0.07 * d), R(body + 0.08 * d), R(SteamZ(k.Kind, len) + 0.04 * d)), Pipe, shape: Kw(("finish", "painted steel")))); // (the steam inlet: solid, its Steam in on top)
                break;
            case "Alternator":
                Cyl(p, R(body), R(z0), R(z1), Dark, "painted steel");
                for (var b = 0; b < 4; b++) // (copper windings showing between the frame's bands)
                    Cyl(p, R(body + 0.012 * d), R(-len * (0.16 + b * 0.2)), R(-len * (0.24 + b * 0.2)), Copper, "copper", inner: 0.95);
                Look(p, R(0.3 * d), R(0.1 * d), R(-len * 0.4), R(body + 0.08 * d), R(0.25 * d), R(-len * 0.6), Steel, "dirty steel"); // (the terminal box)
                break;
            case "Converter":
                Cyl(p, R(body * 0.9), R(z0), R(z1), Dark, "dirty steel");
                for (var a = 0; a < 8; a++) // (thermionic fins round the core, lit)
                {
                    var ang = a * Math.PI / 4;
                    var (x, y) = (body * 0.96 * Math.Cos(ang), body * 0.96 * Math.Sin(ang));
                    if (y < -0.3 * d)
                        continue;
                    var q = 0.025 * d;
                    Look(p, R(x - q), R(y - q), R(-len * 0.12), R(x + q), R(y + q), R(-len * 0.88), Lamp, "", glow: true);
                }
                p.Add(Box(P(R(0.13 * d), R(0.25 * d), R(SteamZ(k.Kind, len) - 0.04 * d)), P(R(0.27 * d), R(body + 0.08 * d), R(SteamZ(k.Kind, len) + 0.04 * d)), Pipe, shape: Kw(("finish", "painted steel")))); // (the steam inlet, beside the top fin)
                break;
            case "Tap":
                Cyl(p, R(body), R(z0), R(z1), Clad, "painted steel");
                Cyl(p, R(body + 0.02 * d), R(-len * 0.2), R(-len * 0.32), Hazard, "hazard paint", inner: 0.95);
                Cyl(p, R(body + 0.02 * d), R(-len * 0.68), R(-len * 0.8), Hazard, "hazard paint", inner: 0.95);
                p.Add(Box(P(R(-0.09 * d), R(0.3 * d), R(-len * 0.5 - 0.09 * d)), P(R(0.09 * d), R(body + 0.1 * d), R(-len * 0.5 + 0.09 * d)), Pipe, shape: Kw(("finish", "painted steel")))); // (the tap's valve: solid, its Steam out on top)
                break;
            case "Pump":
                Cyl(p, R(body), R(z0), R(z1), Steel, "dirty steel");
                Cyl(p, R(body + 0.015 * d), R(-len * 0.3), R(-len * 0.7), Pipe, "painted steel", inner: 0.93); // (the impeller casing)
                p.Add(Box(P(R(-0.12 * d), R(0.3 * d), R(-len * 0.75)), P(R(0.12 * d), R(body + 0.1 * d), R(-len * 0.25)), Pipe, shape: Kw(("finish", "painted steel")))); // (the drive motor on top)
                Look(p, R(-0.13 * d), R(body + 0.1 * d + 0.003), R(-len * 0.45), R(0.13 * d), R(body + 0.13 * d), R(-len * 0.55), Hazard, "hazard paint");
                break;
            case "Exchanger":
                Cyl(p, R(body * 0.92), R(z0), R(z1), Steel, "dirty steel");
                for (var a = 0; a < 6; a++) // (coolant tubes along its length)
                {
                    var ang = Math.PI / 6 + a * Math.PI / 3;
                    var (x, y) = (body * Math.Cos(ang), body * Math.Sin(ang));
                    if (y < -0.25 * d)
                        continue;
                    Cyl(p, R(0.05 * d), R(z0 - 0.004), R(z1 + 0.004), Pipe, "painted steel", segments: 10, x: x, y: y);
                }
                foreach (var sx in new[] { -1.0, 1.0 }) // (the radiator mounts, one each side: an outboard pod's wings)
                {
                    p.Add(Box(P(R(Math.Min(sx * 0.33, sx * 0.43) * d), R(-0.1 * d), R(-len * 0.5 - 0.1 * d)), P(R(Math.Max(sx * 0.33, sx * 0.43) * d), R(0.1 * d), R(-len * 0.5 + 0.1 * d)), Dark, shape: Kw(("finish", "dirty steel"))));
                    p.Sock(sx < 0 ? "left" : "right", P(R(sx * 0.43 * d), 0, R(-len * 0.5)), sx < 0 ? "-x" : "+x", Small);
                }
                break;
            case "ScramValve":
                Cyl(p, R(body), R(z0), R(z1), Steel, "dirty steel");
                Cyl(p, R(body + 0.012 * d), R(-len * 0.3), R(-len * 0.7), Hazard, "hazard paint", inner: 0.94);
                p.Add(Box(P(R(-0.1 * d), R(0.3 * d), R(-len * 0.75)), P(R(0.1 * d), R(body + 0.1 * d), R(-len * 0.25)), Hazard, shape: Kw(("finish", "hazard paint")))); // (the dump valve's body)
                Cyl(p, R(0.04 * d), R(-len * 0.45), R(-len * 0.55), Pale, "painted steel", segments: 10, y: R(body + 0.13 * d)); // (its vent nozzle, a short stub)
                break;
            case "Governor":
                Cyl(p, R(body), R(z0), R(z1), Dark, "painted steel");
                Cyl(p, R(body + 0.012 * d), R(-len * 0.3), R(-len * 0.7), Copper, "copper", inner: 0.95); // (its governor windings)
                Look(p, R(-0.1 * d), R(0.28 * d), R(-len * 0.72), R(0.1 * d), R(body + 0.06 * d), R(-len * 0.28), Steel, "dirty steel"); // (the dial box)
                Cyl(p, R(0.05 * d), R(-len * 0.45), R(-len * 0.55), Hazard, "hazard paint", segments: 12, y: R(body + 0.084 * d)); // (its dial, on top)
                break;
            case "Surge":
                Cyl(p, R(body), R(z0), R(z1), Steel, "dirty steel");
                for (var b = 0; b < 3; b++) // (spray rings, glowing with the boost)
                    Cyl(p, R(body + 0.015 * d + b * 0.003), R(-len * (0.2 + b * 0.25)), R(-len * (0.3 + b * 0.25)), Lamp, "", inner: 0.94);
                Look(p, R(-0.08 * d), R(0.3 * d), R(-len * 0.65), R(0.08 * d), R(body + 0.07 * d), R(-len * 0.35), Hazard, "hazard paint"); // (the boost valve)
                break;
            case "Sleeve":
                Cyl(p, R(body * 0.96), R(z0), R(z1), Dark, "dirty steel");
                for (var b = 0; b < 4; b++) // (field coils)
                    Cyl(p, R(body + 0.02 * d + (b % 2) * 0.003), R(-len * (0.14 + b * 0.2)), R(-len * (0.24 + b * 0.2)), Copper, "copper", inner: 0.9);
                Look(p, R(0.3 * d), R(0.08 * d), R(-len * 0.42), R(body + 0.08 * d), R(0.24 * d), R(-len * 0.58), Lamp, "", glow: true); // (its field lamp box)
                break;
            case "CapTap":
                Cyl(p, R(body), R(z0), R(z1), Clad, "painted steel");
                Cyl(p, R(body + 0.012 * d), R(-len * 0.35), R(-len * 0.65), Pale, "painted steel", inner: 0.95);
                foreach (var sx in new[] { -1.0, 1.0 }) // (two bus bar boxes, one each side)
                    Look(p, R(sx * 0.3 * d), R(0.05 * d), R(-len * 0.7), R(sx * (body + 0.07 * d)), R(0.22 * d), R(-len * 0.3), Copper, "copper");
                break;
            case "StartCell":
                Cyl(p, R(body), R(z0), R(z1), Steel, "dirty steel");
                Look(p, R(-0.15 * d), R(0.26 * d), R(-len * 0.78), R(0.15 * d), R(body + 0.09 * d), R(-len * 0.22), Dark, "painted steel"); // (the cell's case)
                Look(p, R(-0.05 * d), R(body + 0.093 * d), R(-len * 0.6), R(0.05 * d), R(body + 0.11 * d), R(-len * 0.4), Lamp, "", glow: true); // (its charge lamp)
                break;
            case "HeatSink":
                Cyl(p, R(body * 0.9), R(z0), R(z1), Steel, "dirty steel");
                for (var b = 0; b < 6; b++) // (thick fins: the sink's mass)
                    Cyl(p, R(body + 0.03 * d + (b % 2) * 0.004), R(-len * (0.12 + b * 0.13)), R(-len * (0.18 + b * 0.13)), Trim, "dirty steel", inner: 0.85);
                break;
            case "Buffer":
                Cyl(p, R(body), R(z0), R(z1), Pale, "painted steel");
                Cyl(p, R(body + 0.015 * d), R(-len * 0.15), R(-len * 0.25), Hazard, "hazard paint", inner: 0.94);
                Cyl(p, R(body + 0.015 * d), R(-len * 0.75), R(-len * 0.85), Hazard, "hazard paint", inner: 0.94);
                Look(p, R(-0.06 * d), R(0.3 * d), R(-len * 0.58), R(0.06 * d), R(body + 0.06 * d), R(-len * 0.42), Steel, "dirty steel"); // (its fill valve)
                break;
            case "Armour":
                Cyl(p, R(body + 0.035 * d), R(z0), R(z1), Steel, "dirty steel", segments: 12); // (a thick plated band, faceted)
                break;
            case "Sensor":
                Cyl(p, R(body), R(z0), R(z1), Dark, "painted steel");
                for (var a = 0; a < 3; a++) // (gauges round the top half)
                {
                    var ang = Math.PI / 4 + a * Math.PI / 4;
                    var (x, y) = ((body + 0.01 * d) * Math.Cos(ang), (body + 0.01 * d) * Math.Sin(ang));
                    var q = 0.045 * d;
                    Look(p, R(x - q), R(y - q), R(-len * 0.3), R(x + q), R(y + q), R(-len * 0.7), Pale, "painted steel");
                }
                Look(p, R(-0.05 * d), R(-0.36 * d), R(-len * 0.65), R(0.05 * d), R(-0.3 * d + 0.005), R(-len * 0.35), Dark, "painted steel"); // (the junction box, under it)
                break;
            case "TakeOff":
            {
                Cyl(p, R(body), R(z0), R(z1), Clad, "painted steel");
                Cyl(p, R(body + 0.015 * d), R(-len * 0.15), R(-len * 0.25), Steel, "dirty steel", inner: 0.94);
                Cyl(p, R(body + 0.015 * d), R(-len * 0.75), R(-len * 0.85), Steel, "dirty steel", inner: 0.94);
                var xs = R(body + 0.14 * d); // (the gearbox on its side: solid, its Drive out on its face)
                p.Add(Box(P(R(0.3 * d), R(-0.14 * d), R(-len * 0.5 - 0.16 * d)), P(xs, R(0.14 * d), R(-len * 0.5 + 0.16 * d)), Dark, shape: Kw(("finish", "dirty steel"))));
                Look(p, R(xs - 0.01 * d), R(-0.06 * d), R(-len * 0.5 - 0.06 * d), R(xs + 0.03 * d), R(0.06 * d), R(-len * 0.5 + 0.06 * d), Steel, "steel"); // (the output flange)
                Look(p, R(0.3 * d), R(0.143 * d), R(-len * 0.5 - 0.1 * d), R(xs - 0.03 * d), R(0.16 * d), R(-len * 0.5 + 0.1 * d), Hazard, "hazard paint"); // (its guard strip)
                p.Sock("drive", P(xs, 0, R(-len * 0.5)), "+x", kind: "port");
                break;
            }
            case "Baffle":
                Cyl(p, R(body + 0.04 * d), R(z0), R(z1), Dark, "painted steel", segments: 16); // (a bulky lagged jacket)
                for (var b = 0; b < 5; b++) // (its baffle rings)
                    Cyl(p, R(body + 0.055 * d + (b % 2) * 0.003), R(-len * (0.12 + b * 0.17)), R(-len * (0.18 + b * 0.17)), Trim, "dirty steel", inner: 0.92, segments: 16);
                break;
            case "Collar":
                Cyl(p, R(body), R(z0), R(z1), Dark, "painted steel");
                Cyl(p, R(body + 0.01 * d), R(-len * 0.4), R(-len * 0.6), Pale, "painted steel", inner: 0.95);
                Look(p, R(-0.12 * d), R(0.28 * d), R(-len * 0.7), R(0.12 * d), R(body + 0.06 * d), R(-len * 0.3), Steel, "dirty steel"); // (the control box)
                Look(p, R(-0.06 * d), R(body + 0.064 * d), R(-len * 0.6), R(0.06 * d), R(body + 0.078 * d), R(-len * 0.4), Lamp, "", glow: true); // (its status lamp)
                break;
        }
        if (k.Kind == "Collar")
            p.Set(("config", Py.L(Kw(("key", "latched"), ("type", "toggle"), ("default", false), ("label", "Force relight"), ("group", "Reactor"),
                ("tooltip", "Runs a hurt core anyway, past the scram. A core under a quarter of its health then goes critical: a 20 s alarm, then it bursts. Turn it off to shut the stack down.")))));
        if (k.Kind == "Governor")
            p.Set(("config", Py.L(Kw(("key", "strength"), ("label", "Economy - Power"), ("group", "Reactor"), ("unit", "%"), ("min", -100), ("max", 100), ("step", 5), ("default", 0),
                ("tooltip", "-100%: 80% of the output at 70% of the fuel. +100%: 110% at 130%. A wire into it (-1 to 1) sets it instead.")))));
        if (k.Kind == "Injector")
            p.Set(("ports", Py.L(BigDriveParts.PipePort("Fuel in", "in", [0, R(body + 0.08 * d), R(-len / 2)], "+y", "fuel"))));
        else if (k.Kind == "Core") // (steam pipes join stacks into one plant: a core's spare heat to another stack's turners)
            p.Set(("ports", Py.L(BigDriveParts.PipePort("Steam out", "out", [0, R(body + 0.08 * d), R(-len / 2)], "+y", "steam"))));
        else if (k.Kind == "Tap") // (to a drive's chamber: ConstructReactor.TapBurn)
            p.Set(("ports", Py.L(BigDriveParts.PipePort("Steam out", "out", [0, R(body + 0.1 * d), R(-len / 2)], "+y", "steam"))));
        else if (k.Kind == "TakeOff") // (to drills', pumps' and rails' Drive in: ConstructDrillDrive.BuildReactorShaft)
            p.Set(("ports", Py.L(BigDriveParts.ShaftPort("Drive out", "out", "drive"))));
        else if (k.Kind is "Turbine" or "Converter")
            p.Set(("ports", Py.L(BigDriveParts.PipePort("Steam in", "in", [k.Kind == "Converter" ? R(0.2 * d) : 0, R(body + 0.08 * d), R(SteamZ(k.Kind, len))], "+y", "steam"))));
        var rx = Kw(("kind", k.Kind), ("bore", d));
        if (k.Rating > 0)
            rx["rating"] = rating;
        p.Set(("reactorPiece", rx));
        return p.Stats(Math.Round(k.Mass * d3 * k.Len), Math.Round(1500 * d * d), 30, k.Seconds);
    }

    /// <summary>
    /// The kit's Assembling rows, S then M then L, piece by piece (amounts by D cubed, capped at the table's limit). <paramref name="late"/>:
    /// only the rows added after the Reactor Designer Console's (the Hot Tap on), which go after that row; otherwise only those before it.
    /// </summary>
    public static IEnumerable<(string Name, int Seconds, int Tier, (string, int)[] M)> Recipes(bool late = false)
    {
        foreach (var (s, k) in All())
            if ((DriveAddOns.Any(a => a.Name == k.Name) || RunAddOns.Any(a => a.Name == k.Name) || ShaftAddOns.Any(a => a.Name == k.Name)) == late)
            {
                var d3 = s.D * s.D * s.D;
                var m = new List<(string, int)> { ("steel", Math.Min(2000, (int)Math.Round(k.Steel * d3))) };
                if (k.Copper > 0)
                    m.Add(("copper", Math.Min(2000, (int)Math.Round(k.Copper * d3))));
                yield return ($"{k.Name} {s.Size}", (int)Math.Round(k.Seconds * Math.Max(1, s.D)), s.D > 2 ? 3 : 2, m.ToArray());
            }
    }

    /// <summary>Every part the kit writes, in its rows' order: the pieces size by size, then the add-ons size by size (new rows only ever go at the end).</summary>
    private static IEnumerable<((string Size, double D, Cls Cls) S, (string Name, string Kind, double Len, double Rating, double Mass, int Steel, int Copper, int Seconds, string Desc) K)> All()
    {
        foreach (var s in Sizes)
            foreach (var k in Pieces)
                yield return (s, k);
        foreach (var s in Sizes)
            foreach (var k in AddOns)
                yield return (s, k);
        foreach (var s in Sizes)
            foreach (var k in LayoutAddOns)
                yield return (s, k);
        foreach (var s in Sizes)
            foreach (var k in DriveAddOns)
                yield return (s, k);
        foreach (var s in Sizes)
            foreach (var k in RunAddOns)
                yield return (s, k);
        foreach (var s in Sizes)
            foreach (var k in ShaftAddOns)
                yield return (s, k);
    }

    /// <summary>The kit's part names in its recipes' order (Assembling's AfterCloche: its rows go at the table's end), before or after the console's.</summary>
    public static string[] Names => Recipes().Select(r => r.Name).ToArray();

    public static string[] LateNames => Recipes(late: true).Select(r => r.Name).ToArray();

    public void Make(PartOutput o)
    {
        var parts = new List<(string, Part)>();
        foreach (var (s, k) in All())
            parts.Add(("", Piece(s, k)));
        WriteParts(o, Out, parts);
    }
}
