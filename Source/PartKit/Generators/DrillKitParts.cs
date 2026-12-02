using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The drill kit (ore extraction kit, brief E, Sean 2026-12-01; design page "Drills: reach ore under the cover"): the catalogue size of
/// every drill piece, each the preset of a press pattern (PressParts.Drill.cs) that presses it at any size, and each a loose part a player
/// welds into a rig, or places on a ship or vehicle design as a Catalogue part piece. No rig generator: a rig is the pieces.
///   Tricone Bit, Drag Bit, Auger Head, Core Crown   the Bit die's four bits, 0.25 m across: the string's foot, its pin up (+y).
///   Cutter Pick                                     the Bit die's fifth: a trencher chain's pick (brief F), a look only here.
///   Drill Rod                                       a Shaft die pattern: a threaded rod, 3 m, its box end up, its pin down.
///   Rotary Head                                     a Drive die pattern: the motor and gearbox that turns the string (the rig's machine:
///                                                   power or a shaft, Run, its look line). Its spindle socket under it takes a rod or a bit.
///   Drill Mast                                      a Beam die pattern: the tower a head is welded to, its crown sheave and feed cylinder.
///   Collar Hopper                                   a Tank die pattern: the bin at the collar the cuttings rise into, its Chute out.
/// Each piece's axis is the part's y, so a pressed piece's blank length runs along the string (its pattern's "along": "y"). What the rig
/// does is ConstructDrillRig.cs; docs/sandbox/constructs/gathering-and-salvage.md "The drill kit".
/// </summary>
public sealed class DrillKitParts : IPartGenerator
{
    public string Name => "drill_kit";

    private const string Out = "Constructs/Parts/DrillKit";
    private const string Section = "Drill kit";
    private const string Group = "Production";

    // The kit's paint (look.md "Machine look"): rig yellow on what is painted, dark frames, bare steel where it turns or wears,
    // carbide grey on the cutting faces, hazard on the moving carriage.
    private const string Rig = "#c9952e", Dark = "#2b2f33", Steel = MachineLook.Steel, Carbide = "#c4c8cc", Body = "#4c5157", Hazard = MachineLook.Accent;

    /// <summary>The bit names in the Bit die's pattern order (PressParts.Drill.cs).</summary>
    internal static readonly string[] BitNames = ["Tricone Bit", "Drag Bit", "Auger Head", "Core Crown", "Cutter Pick"];
    internal const string RodName = "Drill Rod", HeadName = "Rotary Head", MastName = "Drill Mast", HopperName = "Collar Hopper";

    /// <summary>Every piece: pressed, never assembled (Assembling.PressedNow: a hand starts from an extrusion and a press).</summary>
    internal static readonly HashSet<string> Pieces = new([.. BitNames, RodName, HeadName, MastName, HopperName], StringComparer.Ordinal);

    private static PyDict Cyl(string front = "+y", int seg = 16, double? inner = null, double[]? taper = null, string? ends = null)
    {
        var k = Kw(("shape", "cylinder"), ("segments", seg));
        if (inner != null)
            k["inner"] = inner;
        if (ends != null)
            k["ends"] = ends;
        if (taper != null)
            k["taper"] = Py.L(taper[0], taper[1]);
        k["front"] = front;
        return k;
    }

    /// <summary>A round detail box about the y axis: centre (x, z), radius r, from y0 to y1.</summary>
    private static PyDict? RoundY(double x, double z, double r, double y0, double y1, string colour, string? finish = null, PyDict? shape = null)
    {
        var b = Box([x - r, y0, z - r], [x + r, y1, z + r], colour, detail: true, shape: shape ?? Cyl());
        if (b != null && finish != null)
            b["finish"] = finish;
        return b;
    }

    private static PyDict? Spin(PyDict? b) => MachineLook.Work(b, "spin", "+y");

    private static void Drill(Part p, string piece, string? bit = null)
    {
        var k = Kw(("piece", piece));
        if (bit != null)
            k["bit"] = bit;
        p.Set(("drill", k));
    }

    /// <summary>The pin on a bit's top (API thread): a short tapered stub and a shoulder, the "top" socket on it.</summary>
    private static void Pin(Part p, double r, double y0, double y1)
    {
        p.Add(Spin(RoundY(0, 0, r * 1.25, y0, y0 + (y1 - y0) * 0.3, Steel, "steel")));
        p.Add(Spin(RoundY(0, 0, r, y0 + (y1 - y0) * 0.3, y1, Steel, "steel", Cyl("+y", 12, taper: [0.8, 0.8]))));
        for (var i = 0; i < 3; i++) // (thread rings)
        {
            var y = y0 + (y1 - y0) * (0.45 + i * 0.17);
            p.Add(RoundY(0, 0, r * 1.04, y, y + 0.016, Dark));
        }
        p.Sock("top", [0, y1, 0], "+y");
    }

    /// <summary>A Tricone Bit: three toothed cones under a forged body, each turning on its own leg; nozzles between them.</summary>
    private static Part Tricone()
    {
        var p = new Part("Tricone Bit", Small, Section, "A drill string's bit for rock: three toothed cones roll on the hole's floor as the string turns. Weld it under the bottom Drill Rod. Its diameter sets the rig's rate and its draw cone (Rotary Head).",
            role: "frame", material: "steel", color: Body, group: Group);
        const double r = 0.125, h = 0.3;
        p.Add(Box([-r, 0.0, -r], [r, 0.22, r], hidden: true)); // (its solid: as wide as it cuts, so its size across is its bit's)
        p.Add(Box([-0.05, 0.22, -0.05], [0.05, h, 0.05], hidden: true));
        p.Add(Spin(RoundY(0, 0, r * 0.86, 0.1, 0.22, Body, "dirty steel")));
        for (var i = 0; i < 3; i++)
        {
            var a = i * 2 * Math.PI / 3;
            double cx = Math.Cos(a) * 0.055, cz = Math.Sin(a) * 0.055;
            p.Add(Spin(Box([cx - 0.035, 0.06, cz - 0.035], [cx + 0.035, 0.2, cz + 0.035], Body, detail: true))); // (the leg)
            p.Add(Spin(RoundY(cx, cz, 0.065, 0.0, 0.1, Steel, "steel", Cyl("-y", 12, taper: [0.35, 0.35])))); // (the cone, its point down)
            for (var t = 0; t < 4; t++) // (its rows of carbide teeth)
            {
                var ta = a + t * Math.PI / 2;
                double tx = cx + Math.Cos(ta) * 0.05, tz = cz + Math.Sin(ta) * 0.05;
                p.Add(Box([tx - 0.012, 0.035, tz - 0.012], [tx + 0.012, 0.06, tz + 0.012], Carbide, detail: true));
            }
            var na = a + Math.PI / 3; // (a nozzle between two legs)
            p.Add(RoundY(Math.Cos(na) * 0.085, Math.Sin(na) * 0.085, 0.016, 0.07, 0.11, Dark));
        }
        Pin(p, 0.045, 0.22, h);
        Drill(p, "bit", "tricone");
        return p.Stats(28, 300, 30, 3.0);
    }

    /// <summary>A Drag Bit: three hard-faced blades fixed on the body, for dirt and sand.</summary>
    private static Part DragBit()
    {
        var p = new Part("Drag Bit", Small, Section, "A drill string's bit for soft ground: three fixed blades scrape dirt and sand fast, and wear in rock. Weld it under the bottom Drill Rod.",
            role: "frame", material: "steel", color: Body, group: Group);
        const double h = 0.25;
        p.Add(Box([-0.125, 0.0, -0.125], [0.125, 0.17, 0.125], hidden: true));
        p.Add(Box([-0.05, 0.17, -0.05], [0.05, h, 0.05], hidden: true));
        p.Add(Spin(RoundY(0, 0, 0.085, 0.06, 0.17, Body, "dirty steel")));
        p.Add(Spin(RoundY(0, 0, 0.06, 0.0, 0.07, Body, "dirty steel", Cyl("-y", 12, taper: [0.5, 0.5]))));
        for (var i = 0; i < 3; i++)
        {
            var a = i * 2 * Math.PI / 3;
            double ca = Math.Cos(a), sa = Math.Sin(a);
            for (var s = 0; s < 4; s++) // (a blade stepped up its flank, carbide on its leading edge)
            {
                var rr = 0.03 + s * 0.028;
                double bx = ca * rr, bz = sa * rr, y0 = 0.0 + s * 0.02;
                p.Add(Spin(Box([bx - 0.016, y0, bz - 0.016], [bx + 0.016, 0.16, bz + 0.016], Rig, detail: true)));
                p.Add(Box([bx - 0.017, y0, bz - 0.017], [bx + 0.017, y0 + 0.03, bz + 0.017], Carbide, detail: true));
            }
        }
        Pin(p, 0.045, 0.17, h);
        Drill(p, "bit", "drag");
        return p.Stats(22, 260, 24, 3.0);
    }

    /// <summary>An Auger Head: a pilot point and a flight wound round a core, lifting cuttings as it turns.</summary>
    private static Part Auger()
    {
        var p = new Part("Auger Head", Small, Section, "A drill string's auger: a pilot point and a spiral flight that lifts what it cuts, for dirt and sand, quick to the collar. Weld it under the bottom Drill Rod.",
            role: "frame", material: "steel", color: Body, group: Group);
        const double h = 0.6;
        p.Add(Box([-0.04, 0.0, -0.04], [0.04, h, 0.04], hidden: true));
        p.Add(Box([-0.125, 0.08, -0.125], [0.125, 0.48, 0.125], hidden: true));
        p.Add(Spin(RoundY(0, 0, 0.04, 0.06, 0.52, Steel, "steel")));
        p.Add(Spin(RoundY(0, 0, 0.03, 0.0, 0.07, Carbide, "steel", Cyl("-y", 8, taper: [0.15, 0.15]))));
        const int steps = 20;
        for (var i = 0; i < steps; i++) // (the flight: plates stepped round and up the core, two turns)
        {
            var a = i * 4 * Math.PI / steps;
            double ca = Math.Cos(a), sa = Math.Sin(a), y = 0.08 + i * 0.4 / steps;
            double x0 = ca * 0.03, z0 = sa * 0.03, x1 = ca * 0.11, z1 = sa * 0.11;
            p.Add(Spin(Box([Math.Min(x0, x1) - 0.012, y, Math.Min(z0, z1) - 0.012], [Math.Max(x0, x1) + 0.012, y + 0.02, Math.Max(z0, z1) + 0.012], Rig, detail: true)));
        }
        foreach (var a in new[] { 0.0, Math.PI }) // (two cutting teeth at the flight's foot)
            p.Add(Box([Math.Cos(a) * 0.1 - 0.015, 0.05, Math.Sin(a) * 0.1 - 0.015], [Math.Cos(a) * 0.1 + 0.015, 0.09, Math.Sin(a) * 0.1 + 0.015], Carbide, detail: true));
        Pin(p, 0.04, 0.52, h);
        Drill(p, "bit", "auger");
        return p.Stats(30, 280, 20, 3.0);
    }

    /// <summary>A Core Crown: a thin-walled barrel with diamond segments round its rim; it cuts a ring and brings the core up, so a rig reads the grade.</summary>
    private static Part CoreCrown()
    {
        var p = new Part("Core Crown", Small, Section, "A drill string's core bit: diamond segments round a thin barrel cut a ring and bring a core up, so the Rotary Head reads the grade of what it passes through. Slow, and it draws little.",
            role: "frame", material: "steel", color: Body, group: Group);
        const double h = 0.3;
        p.Add(Box([-0.125, 0.0, -0.125], [0.125, 0.22, 0.125], hidden: true));
        p.Add(Box([-0.05, 0.22, -0.05], [0.05, h, 0.05], hidden: true));
        p.Add(Spin(RoundY(0, 0, 0.12, 0.03, 0.22, Body, "dirty steel", Cyl("+y", 20, inner: 0.82, ends: "open"))));
        p.Add(RoundY(0, 0, 0.1, 0.04, 0.2, "#7b6a55")); // (the core inside, the ground's colour)
        for (var i = 0; i < 10; i++) // (diamond segments round the rim)
        {
            var a = i * 2 * Math.PI / 10;
            double x = Math.Cos(a) * 0.112, z = Math.Sin(a) * 0.112;
            p.Add(Spin(Box([x - 0.018, 0.0, z - 0.018], [x + 0.018, 0.035, z + 0.018], Carbide, detail: true)));
        }
        p.Add(RoundY(0, 0, 0.122, 0.2, 0.22, Rig)); // (a painted band at the top)
        Pin(p, 0.045, 0.22, h);
        Drill(p, "bit", "core");
        return p.Stats(18, 240, 16, 3.0);
    }

    /// <summary>A Cutter Pick: a conical carbide tip on a square shank (a trencher chain's, brief F: a look here).</summary>
    private static Part Pick()
    {
        var p = new Part("Cutter Pick", Small, Section, "A conical carbide pick on a square shank, for a cutter chain or a cutting drum: rows of them bite the ground. A trencher's piece.",
            role: "frame", material: "steel", color: Body, group: Group);
        p.Add(Box([-0.04, 0.0, -0.04], [0.04, 0.12, 0.04], Body));
        p.Add(Box([-0.05, 0.12, -0.05], [0.05, 0.15, 0.05], Dark)); // (the retaining collar)
        p.Add(RoundY(0, 0, 0.035, 0.15, 0.23, Steel, "steel", Cyl("+y", 12, taper: [0.25, 0.25])));
        p.Add(RoundY(0, 0, 0.012, 0.22, 0.245, Carbide, "steel"));
        p.Sock("shank", [0, 0, 0], "-y");
        Drill(p, "pick");
        return p.Stats(3, 60, 20, 2.0);
    }

    /// <summary>A Drill Rod: a threaded pipe 3 m long, its box end (wide tool joint) up, its pin down, wrench flats on the joints.</summary>
    private static Part Rod()
    {
        var p = new Part(RodName, Small, Section, "A length of drill string: weld it under a Rotary Head's spindle, more rods under it, a bit at the foot. The rods a rig carries (in its string, welded on by their sides as spares, or in a Piece Rack on it) are how deep it can bore.",
            role: "frame", material: "steel", color: Steel, group: Group);
        const double L = 3.0, r = 0.05;
        p.Add(Box([-r, 0.0, -r], [r, L, r], hidden: true));
        p.Add(Spin(RoundY(0, 0, r * 0.8, 0.14, L - 0.24, Steel, "steel", Cyl("+y", 12, inner: 0.5))));
        p.Add(Spin(RoundY(0, 0, r * 1.01, L - 0.24, L - 0.003, Body, "dirty steel"))); // (the box end's tool joint)
        p.Add(Spin(RoundY(0, 0, r * 0.95, 0.003, 0.14, Body, "dirty steel"))); // (the pin end's)
        foreach (var y in new[] { L - 0.2, 0.04 }) // (wrench flats, either side)
        {
            p.Add(Box([-r * 1.03, y, -0.025], [-r * 0.85, y + 0.08, 0.025], Dark, detail: true));
            p.Add(Box([r * 0.85, y, -0.025], [r * 1.03, y + 0.08, 0.025], Dark, detail: true));
        }
        for (var i = 1; i < 6; i++) // (hard-banding rings down its length)
        {
            var y = i * L / 6;
            p.Add(RoundY(0, 0, r * 0.84, y, y + 0.03, Rig));
        }
        p.Sock("top", [0, L, 0], "+y");
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("+x", [r, L / 2, 0], "+x"); // (by its side: spares stood in a row up a mast)
        p.Sock("-x", [-r, L / 2, 0], "-x");
        Drill(p, "rod");
        return p.Stats(70, 500, 20, 4.0);
    }

    /// <summary>
    /// A Rotary Head: a gearbox on a motor, a gooseneck swivel on top for the flushing hose, the spindle under it (the string's top
    /// welds to its "spindle" socket), saddle plates on its back for the mast's carriage. The rig's machine: power or a shaft, Run.
    /// </summary>
    private static Part Head()
    {
        var p = new Part(HeadName, Small, Section, "A drill rig's Rotary Head: turns the string (Drill Rods and a bit welded under its spindle) and bores. Needs power or a drive shaft, and a Collar Hopper on the rig for the cuttings. Rate 10 ore/s for a 0.25 m bit, rising with the bit's diameter squared.",
            role: "storage", material: "steel", color: Rig, group: Group);
        // The gearbox case: 0.5 across, 0.6 high, over its spindle; the motor stands on it.
        p.Add(Box([-0.25, 0.1, -0.25], [0.25, 0.45, 0.25]));
        p.Add(Box([-0.16, 0.45, -0.16], [0.16, 0.7, 0.16], hidden: true));
        p.Add(RoundY(0, 0, 0.16, 0.45, 0.7, Rig, "worn paint", Cyl("+y", 16)));
        p.Add(RoundY(0, 0, 0.165, 0.5, 0.52, Dark)); // (motor bands)
        p.Add(RoundY(0, 0, 0.165, 0.63, 0.65, Dark));
        for (var i = 0; i < 8; i++) // (cooling fins)
        {
            var a = i * Math.PI / 4;
            double x = Math.Cos(a) * 0.16, z = Math.Sin(a) * 0.16;
            p.Add(Box([x - 0.012, 0.53, z - 0.012], [x + 0.012, 0.62, z + 0.012], Dark, detail: true));
        }
        p.Add(MachineLook.Work(RoundY(0, 0, 0.08, 0.703, 0.74, Steel, "steel"), "spin", "+y")); // (the fan cap turns while it bores)
        // The gooseneck swivel and its hose stub on the motor's side.
        p.Add(Box([0.16, 0.52, -0.04], [0.24, 0.6, 0.04], Dark, detail: true));
        p.Add(Box([0.2, 0.6, -0.03], [0.24, 0.72, 0.03], Dark, detail: true));
        // The spindle: a collar and a sub that turn with the string.
        p.Add(Box([-0.07, 0.0, -0.07], [0.07, 0.1, 0.07], hidden: true));
        p.Add(Spin(RoundY(0, 0, 0.08, 0.04, 0.1, Steel, "steel")));
        p.Add(Spin(RoundY(0, 0, 0.055, 0.0, 0.05, Body, "dirty steel")));
        foreach (var x in new[] { -0.06, 0.06 }) // (the spindle's drive dogs)
            p.Add(Spin(Box([x - 0.012, 0.05, -0.012], [x + 0.012, 0.095, 0.012], Dark, detail: true)));
        // The case's look: dark seams, a hazard band at its foot, the saddle on its back with the carriage's rollers.
        p.Add(Box([-0.252, 0.1, -0.252], [0.252, 0.14, 0.252], Hazard, detail: true));
        p.Add(Box([-0.252, 0.27, -0.252], [0.252, 0.29, 0.252], Dark, detail: true));
        p.Add(Box([-0.2, 0.12, -0.3], [0.2, 0.43, -0.25], Dark, detail: true));
        foreach (var x in new[] { -0.15, 0.15 })
            foreach (var y in new[] { 0.16, 0.39 })
                p.Add(Box([x - 0.03, y - 0.03, -0.33], [x + 0.03, y + 0.03, -0.3], Steel, detail: true));
        p.Add(Box([0.1, 0.32, 0.25], [0.2, 0.4, 0.262], Dark, detail: true)); // (the gauge plate)
        p.Add(Box([0.12, 0.34, 0.262], [0.18, 0.38, 0.27], "#203020", detail: true, shape: Kw(("status", true))));
        p.Sock("spindle", [0, 0, 0], "-y");
        p.Sock("back", [0, 0.27, -0.25], "-z");
        p.Sock("+x", [0.25, 0.27, 0], "+x");
        p.Sock("-x", [-0.25, 0.27, 0], "-x");
        p.Sock("drive", [0, 0.7, 0], "+y");
        p.Set(("power", 900),
            ("ports", Py.L(Kw(("name", "Drive in"), ("type", "shaft"), ("dir", "in"), ("socket", "drive"), ("at", Vec(0, 0.7, 0)), ("face", "+y")))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 4), ("min", Vec(-0.15, 0.15, -0.15)), ("max", Vec(0.15, 0.25, 0.15)))),
                ("gather", Kw(("kind", "rotary"), ("rate", 10), ("min", Vec(-0.06, -0.1, -0.06)), ("max", Vec(0.06, 0.0, 0.06)), ("ratedRpm", 1800), ("shaftTorque", 40))))));
        Drill(p, "head");
        return p.Stats(160, 500, 10, 4.0);
    }

    /// <summary>A Drill Mast: a 4 m lattice tower, two guide rails up its front, a crown sheave on top and a feed cylinder that works while the rig bores.</summary>
    private static Part Mast()
    {
        var p = new Part(MastName, Small, Section, "A drill rig's mast: weld it upright on a base (a vehicle, a carriage or a pad) and a Rotary Head to its front, a feed cylinder working down its back while the rig bores.",
            role: "frame", material: "steel", color: Rig, group: Group);
        const double L = 4.0, w = 0.2;
        foreach (var x in new[] { -w, w - 0.06 }) // (the four chords)
            foreach (var z in new[] { -w, w - 0.06 })
                p.Add(Box([x, 0, z], [x + 0.06, L - 0.05, z + 0.06], Rig));
        for (var i = 0; i < 8; i++) // (lacing: a brace across each face every half metre)
        {
            var y = 0.25 + i * 0.5;
            p.Add(Box([-w + 0.06, y, -w + 0.01], [w - 0.06, y + 0.04, -w + 0.05], Rig, detail: true));
            p.Add(Box([-w + 0.06, y + 0.25, w - 0.05], [w - 0.06, y + 0.29, w - 0.01], Rig, detail: true));
            p.Add(Box([-w + 0.01, y + 0.12, -w + 0.06], [-w + 0.05, y + 0.16, w - 0.06], Rig, detail: true));
            p.Add(Box([w - 0.05, y + 0.37, -w + 0.06], [w - 0.01, y + 0.41, w - 0.06], Rig, detail: true));
        }
        foreach (var x in new[] { -0.12, 0.12 }) // (the guide rails up its front, bare steel)
            p.Add(Box([x - 0.02, 0.1, w], [x + 0.02, L - 0.3, w + 0.04], Steel, detail: true, shape: Kw(("finish", "steel"))));
        // The crown: a cap plate and the sheave in its cheeks.
        p.Add(Box([-w, L - 0.05, -w], [w, L, w], Dark));
        foreach (var x in new[] { -0.08, 0.06 })
            p.Add(Box([x, L, -0.12], [x + 0.02, L + 0.26, 0.12], Dark, detail: true));
        p.Add(MachineLook.Work(Box([-0.06, L + 0.02, -0.12], [0.06, L + 0.26, 0.12], Steel, detail: true, shape: Kw(("shape", "cylinder"), ("segments", 16), ("front", "+x"))), "spin", "+x"));
        // The feed: a hydraulic cylinder down its back, its rod working while the rig bores; a hazard-banded carriage on the rails.
        p.Add(RoundY(0, -w - 0.07, 0.06, 0.5, L - 1.2, Dark, "dirty steel"));
        p.Add(MachineLook.Work(RoundY(0, -w - 0.07, 0.035, L - 1.25, L - 0.4, Steel, "steel"), "stroke", "-y", 0.35));
        p.Add(MachineLook.Work(Box([-0.17, L - 1.0, w + 0.04], [0.17, L - 0.72, w + 0.1], Hazard, detail: true, shape: Kw(("finish", "hazard paint"))), "stroke", "-y", 0.35));
        p.Add(Box([-w - 0.03, 0.003, -w - 0.03], [w + 0.03, 0.04, w + 0.03], Dark, detail: true)); // (its foot plate)
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("top", [0, L, 0], "+y");
        p.Sock("front", [0, L - 0.43, w], "+z"); // (high: a Rotary Head on it hangs a 3 m rod and a bit down to the ground)
        p.Sock("back", [0, L / 2, -w], "-z");
        p.Sock("+x", [w, 0.4, 0], "+x"); // (low: a Collar Hopper, a genset or a base by its foot)
        p.Sock("-x", [-w, 0.4, 0], "-x");
        p.Sock("+x.hi", [w, L - 1.7, 0], "+x"); // (high: spare Drill Rods stood by their sides)
        p.Sock("-x.hi", [-w, L - 1.7, 0], "-x");
        Drill(p, "mast");
        return p.Stats(260, 1400, 12, 6.0);
    }

    /// <summary>A Collar Hopper: the casing at the hole's collar, a hopper over it the cuttings rise into (seen through its window), its Chute out.</summary>
    private static Part Hopper()
    {
        var p = new Part(HopperName, Small, Section, "A drill rig's Collar Hopper: set it where the string enters the ground. What the Rotary Head brings up lands in it; chute it on from its Chute out, as any bin's. A rig with no hopper stops when its head's swivel is full.",
            role: "storage", material: "steel", color: Rig, group: Group);
        // The casing collar it stands on, then the hopper drum, the window and its rim.
        p.Add(Box([-0.3, 0.0, -0.3], [0.3, 0.12, 0.3], hidden: true));
        p.Add(RoundY(0, 0, 0.3, 0.0, 0.12, Dark, "dirty steel", Cyl("+y", 20)));
        p.Add(MachineLook.Work(RoundY(0, 0, 0.12, 0.0, 0.08, "#8a7a62"), "smoke")); // (dust off the collar while it bores)
        p.Add(Box([-0.3, 0.12, -0.3], [0.3, 0.6, 0.3]));
        p.Add(Box([-0.302, 0.12, -0.302], [0.302, 0.16, 0.302], Hazard, detail: true));
        p.Add(Box([-0.302, 0.56, -0.302], [0.302, 0.6, 0.302], Dark, detail: true));
        p.Add(Box([-0.15, 0.2, 0.3], [0.15, 0.5, 0.312], "#88a0a8", detail: true, glass: true)); // (the window: the fill rises behind it)
        p.Add(Box([-0.17, 0.18, 0.3], [0.17, 0.2, 0.316], Dark, detail: true));
        p.Add(Box([-0.17, 0.5, 0.3], [0.17, 0.52, 0.316], Dark, detail: true));
        p.Add(RoundY(0, 0, 0.07, 0.6, 0.66, Steel, "steel")); // (the string's wiper ring on top)
        p.Add(Box([0.303, 0.2, -0.08], [0.33, 0.36, 0.08], Dark, detail: true)); // (the chute spout's flange round the port)
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("top", [0, 0.6, 0], "+y");
        p.Sock("-x", [-0.3, 0.36, 0], "-x");
        p.Sock("back", [0, 0.36, -0.3], "-z");
        p.Set(("ports", Py.L(Kw(("name", "Chute out"), ("type", "chute"), ("dir", "out"), ("at", Vec(0.3, 0.28, 0)), ("face", "+x")))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 120), ("min", Vec(-0.26, 0.16, -0.26)), ("max", Vec(0.26, 0.56, 0.26)))))));
        Drill(p, "hopper");
        return p.Stats(90, 600, 10, 4.0);
    }

    /// <summary>The Blast Charge (hard rock and blasting, terrain brief G): not pressed, made by hand (its Assembling row is at the end of Tail).</summary>
    internal const string ChargeName = "Blast Charge";

    /// <summary>
    /// A Blast Charge: a stick of explosive with a detonator on top and its firing lead. Set by a drill hole's collar, fired by a wire into
    /// it (ConstructBlastCharges.cs): it goes down the hole and breaks the rock round its foot into loose rubble a bucket loads as dirt.
    /// Shot or burnt, it goes off where it lies.
    /// </summary>
    private static Part Charge()
    {
        var p = new Part(ChargeName, Small, Section, "A stick of explosive for drill and blast. Stand it by the collar of a hole a drill rig bored and wire a button (or a radio) into it: fired, it goes down the hole and breaks the rock round it into loose rubble that buckets load as easily as dirt. Away from a hole it blasts where it stands. Stand well back.",
            role: "logic", material: "steel", color: "#b8402a", group: Group);
        const double r = 0.06, L = 0.5;
        p.Add(Box([-r, 0, -r], [r, L, r], hidden: true));
        p.Add(RoundY(0, 0, r * 0.97, 0.0, L * 0.8, "#b8402a", null, Cyl("+y", 12))); // (the stick, in its red paper)
        for (var i = 0; i < 2; i++) // (its bands)
            p.Add(RoundY(0, 0, r, 0.12 + i * 0.22, 0.15 + i * 0.22, Hazard));
        p.Add(RoundY(0, 0, r * 0.7, L * 0.8, L * 0.9, Dark, null, Cyl("+y", 12))); // (the detonator cap)
        p.Add(RoundY(0, 0, r * 0.35, L * 0.9, L, Steel, "steel", Cyl("+y", 8)));
        p.Add(Box([0.0, L * 0.92, -0.008], [0.12, L * 0.95, 0.008], "#d8c040", detail: true)); // (the firing lead's end)
        p.Sock("bottom", [0, 0, 0], "-y");
        p.Sock("top", [0, L, 0], "+y");
        p.Set(("logic", Kw(("kind", "blastcharge"))),
            ("explosive", Kw(("radius", 5), ("damage", 140), ("fuse", 0.3), ("knockback", 10), ("crater", 2.5))));
        return p.Stats(3, 20, 1, 1.0);
    }

    public void Make(PartOutput o) =>
        WriteParts(o, Out, new[] { Tricone(), DragBit(), Auger(), CoreCrown(), Pick(), Rod(), Head(), Mast(), Hopper(), Charge() }.Select(p => ("", p)));
}
