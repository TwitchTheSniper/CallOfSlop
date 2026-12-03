using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The road header's pieces (underground mining, terrain brief K3, Sean 2026-12-02; design page "The tunnelling head";
/// docs/sandbox/constructs/gathering-and-salvage.md "Road headers"): Constructs/Parts/RoadHeader. Each is a loose part a player welds
/// anywhere, pressed at any size (PressParts.Drill.cs: the Cutter Drum on the Bit die; PressParts.Buckets.cs: the Gathering Apron on the
/// Bucket die), and placeable in the Ship Designer as a catalogue part piece. No rig generator: a road header is these pieces on any carrier,
/// the drum on a boom the driver sweeps (a turntable slews it, a hinge luffs it), the apron at the carrier's front on the floor, a bulk belt
/// from the apron's Out back over the carrier.
///   Cutter Drum      the cutting head: a conical drum set with carbide picks on its own gearbox. It is the cutter (ConstructCutters.Drum.cs):
///                    turning, with power, swept through the face it lays flat-floored bore cuts its own size as it goes, at 0.25 D^3
///                    cubic metres a second in dirt (Digging.json "tunnelling"), slower in harder rock; what it cuts falls to the apron.
///   Gathering Apron  the loading shovel on the floor under the face: two gathering arms sweep what the drum cuts onto a chain conveyor up its
///                    middle, which hands it to a bulk belt or chute linked from its Out, or drops it off its lip.
/// While the drum runs its head turns about its axis, the apron's arms spin and its chain's flights climb to the Out.
/// </summary>
public sealed class RoadHeaderParts : IPartGenerator
{
    public string Name => "road_header_parts";

    /// <summary>Every piece: pressed only, no Assembling rows (Assembling.PressedNow; rows are append-only).</summary>
    internal static readonly HashSet<string> Pieces = new(["Cutter Drum", "Gathering Apron"], StringComparer.Ordinal);

    internal const string DrumName = "Cutter Drum", ApronName = "Gathering Apron";
    private const string Out = "Constructs/Parts/RoadHeader";
    private const string Section = "Road headers";
    private const string Group = "Gathering";
    private const string Body = "#7a6236"; // (the extraction kit's body tone: dusty ochre, it takes paint)
    private const string Carbide = "#1c1d20";
    private const string Lamp = "#3a3328";
    private const string Spoil = "#8c7a5c";

    // The drum's measures (m): a 1 m head, its gearbox neck from y 0 to NeckL, the cutting head from NeckL to DrumL; the axis is y.
    internal const double DrumR = 0.5, NeckL = 0.25, DrumL = 1.2;
    // The apron's: 3 m across (x), its lip at +z, its back at z 0.
    internal const double ApronHalfW = 1.5, ApronL = 2.4, ApronH = 0.5;

    private static PyDict Cyl(string front, int segments = 16) => Kw(("shape", "cylinder"), ("segments", segments), ("front", front));

    private static PyDict? L(double[] mn, double[] mx, string color, string? finish = null, bool paintable = false, PyDict? shape = null) =>
        MachineLook.D(mn, mx, color, finish, paintable, shape);

    private static PyDict? Spin(PyDict? b, string axis) => MachineLook.Work(b, "spin", axis);

    private static PyDict Kind(string kind, params (string Key, object? Value)[] more)
    {
        var d = Kw(("kind", kind));
        d.Update(more);
        return d;
    }

    // ---- Cutter Drum: 1 x 1.2 x 1 m, the axis along +y, its gearbox's base face at y 0 -------------------------------------------------

    private static Part Drum()
    {
        var c = Small; // (small sockets: it welds to square beams and rails)
        var p = new Part(DrumName, c, Section, "A road header's cutting head: a conical drum set with carbide picks, on its own gearbox. Weld its base to a boom's tip. With power it turns, and swept through a face it cuts its way, a bore its own size at a time with a flat floor, 0.25 D^3 cubic metres a second in dirt (slower in rock); what it cuts falls to a Gathering Apron on its body. Pressed at any size on the Bit die.",
            role: "storage", color: Body, group: Group);
        // What it collides as: the neck, and the head (solid, hidden).
        p.Add(Box([-0.3, 0, -0.3], [0.3, NeckL, 0.3], hidden: true));
        p.Add(Box([-0.5, NeckL, -0.5], [0.5, DrumL, 0.5], hidden: true)); // (to the picks' tips: a pressed drum scales by these bounds, so a blank 300 across makes a 3 m head)
        // The gearbox neck: a housing that stands, ribs, a flange at the head.
        p.Add(L([-0.3, 0, -0.3], [0.3, NeckL - 0.02, 0.3], Body, paintable: true, shape: Cyl("+y", 16)));
        foreach (var y in new[] { 0.06, 0.13 })
            p.Add(L([-0.315, y, -0.315], [0.315, y + 0.03, 0.315], MachineLook.Base, shape: Cyl("+y", 16)));
        p.Add(L([0.2, 0.04, 0.29], [0.26, 0.09, 0.316], Lamp)); // (an oil sight glass)
        // The head: three stepped rings to its rounded tip, turning about y; its flange; spiral picks round it.
        p.Add(Spin(L([-0.4, NeckL - 0.02, -0.4], [0.4, NeckL + 0.04, 0.4], MachineLook.Steel, "steel", shape: Cyl("+y", 24)), "+y"));
        double[][] rings = [[NeckL + 0.04, 0.6, 0.42], [0.6, 0.88, 0.37], [0.88, 1.06, 0.3], [1.06, DrumL - 0.02, 0.2]];
        foreach (var r in rings)
            p.Add(Spin(L([-r[2], r[0], -r[2]], [r[2], r[1], r[2]], Body, paintable: true, shape: Cyl("+y", 24)), "+y"));
        // Picks: a spiral of carbide teeth, each a small block standing off its ring's face (out to the drum's radius).
        var n = 0;
        foreach (var r in rings)
        {
            var count = r[2] > 0.35 ? 8 : r[2] > 0.25 ? 6 : 4;
            for (var k = 0; k < count; k++, n++)
            {
                var a = Math.Tau * k / count + n * 0.37; // (a spiral: each ring's picks a little round from the last's)
                double rr = r[2], y = (r[0] + r[1]) / 2 + 0.05 * Math.Sin(a * 2);
                double reach = Math.Min(DrumR, rr + 0.08), mid = (rr + reach) / 2 - 0.006;
                double x = mid * Math.Cos(a), z = mid * Math.Sin(a), hx = Math.Abs(Math.Cos(a)) * (reach - rr) / 2 + 0.025, hz = Math.Abs(Math.Sin(a)) * (reach - rr) / 2 + 0.025;
                p.Add(Spin(L([x - hx, y - 0.03, z - hz], [x + hx, y + 0.03, z + hz], Carbide), "+y"));
            }
        }
        p.Add(Spin(L([-0.06, DrumL - 0.02, -0.06], [0.06, DrumL, 0.06], Carbide), "+y")); // (the centre pick at its tip)
        // The water spray ring behind the head (dust down), lit while it cuts.
        p.Add(MachineLook.Work(L([0.28, NeckL - 0.08, -0.05], [0.33, NeckL - 0.03, 0.05], Lamp), "glow"));
        p.Sock("base", [0, 0, 0], "-y");
        p.Sock("+x", [0.3, NeckL / 2, 0], "+x");
        p.Sock("-x", [-0.3, NeckL / 2, 0], "-x");
        p.Sock("+z", [0, NeckL / 2, 0.3], "+z");
        p.Sock("-z", [0, NeckL / 2, -0.3], "-z");
        p.Stats(1400, 6000, 14, 6.0);
        p.Set(("power", 87500),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 800), ("chuteLoad", 400),
                ("min", Vec(-0.2, 0.02, -0.2)), ("max", Vec(0.2, NeckL - 0.04, 0.2)))))),
            ("trencher", Kind("drum", ("root", Vec(0, NeckL, 0)), ("nose", Vec(0, DrumL, 0)), ("axis", Vec(0, 1, 0)), ("half", R(DrumR)), ("width", R(DrumL - NeckL)), ("throw", Vec(0, NeckL / 2, 0.45)))),
            ("collider", "boxes"));
        return p;
    }

    // ---- Gathering Apron: 3 x 0.5 x 2.4 m, its lip at z 0 on the floor, its back at +z -----------------------------------------------

    private static Part Apron()
    {
        var c = Small; // (small sockets: it welds to square beams and rails)
        var p = new Part(ApronName, c, Section, "A road header's loading apron: weld its back (+z) to the carrier's front so its lip lies on the floor under the face. Two gathering arms sweep what the Cutter Drum cuts onto the chain conveyor up its middle, which hands it to a bulk belt or chute linked from its Out, or drops it off its lip. Pressed at any width on the Bucket die.",
            role: "storage", color: Body, group: Group);
        const double hw = ApronHalfW, back = ApronL - 0.6;
        // The deck: a wedge from its lip (z 0, y 0) rising to its back, solid; side plates; the head box the conveyor climbs into.
        p.Add(Box([-hw, 0, 0.6], [hw, 0.15, back], hidden: true)); // (what it collides as: a low slab under the slope's back two thirds)
        p.Add(Box([-hw, 0, back - 0.6], [hw, 0.3, back], hidden: true));
        p.Add(L([-hw, 0, 0], [hw, 0.3, back], Body, paintable: true, shape: Kw(("shape", "wedge"), ("taper", Py.L(1, 0)), ("shift", Py.L(0, -0.5)))));
        p.Add(Box([-hw, 0, back], [hw, 0.3, ApronL], Body));
        foreach (var s in new[] { -1, 1 })
            p.Add(Box([s < 0 ? -hw : hw - 0.06, 0.3, ApronL - 1.4], [s < 0 ? -hw + 0.06 : hw, 0.45, ApronL], Body)); // its side plates
        p.Add(Box([-0.4, 0.3, ApronL - 0.5], [0.4, ApronH, ApronL], MachineLook.Base)); // the conveyor's head box at the back, its Out on top
        // The lip's wear bar, hazard bands on the side plates.
        p.Add(L([-hw + 0.02, 0.004, 0.01], [hw - 0.02, 0.03, 0.08], MachineLook.Steel, "steel"));
        foreach (var s in new[] { -1, 1 })
            p.Add(L([s < 0 ? -hw - 0.016 : hw, 0.33, ApronL - 1.35], [s < 0 ? -hw : hw + 0.016, 0.43, ApronL - 1.0], MachineLook.Accent, "hazard paint"));
        // The chain conveyor up the middle: a trough on the deck, its flights climbing to the back while it works.
        p.Add(L([-0.35, 0.3, ApronL - 1.6], [0.35, 0.33, ApronL - 0.5], MachineLook.Base));
        for (var k = 0; k < 4; k++)
            p.Add(MachineLook.Work(L([-0.32, 0.33, ApronL - 0.66 - 0.25 * k], [0.32, 0.37, ApronL - 0.6 - 0.25 * k], MachineLook.Steel, "steel"), "slide", "+z", 0.25));
        // The gathering arms: a five-armed star each side of the conveyor, turning while it works, and the spoil they sweep.
        foreach (var s in new[] { -1, 1 })
        {
            double x = s * 0.85;
            p.Add(L([x - 0.12, 0.3, ApronL - 1.37], [x + 0.12, 0.36, ApronL - 1.13], MachineLook.Base, shape: Cyl("+y", 12))); // the arm's drive hub (stands)
            p.Add(Spin(L([x - 0.45, 0.37, ApronL - 1.7], [x + 0.45, 0.43, ApronL - 0.8], MachineLook.Steel, "steel", shape: Cyl("+y", 5)), "+y")); // the star
        }
        for (var k = 0; k < 3; k++) // (spoil on the conveyor, riding to the back)
            p.Add(MachineLook.Work(L([-0.2 + 0.1 * (k % 2), 0.37, ApronL - 1.5 + 0.3 * k], [0.0 + 0.1 * (k % 2), 0.45, ApronL - 1.34 + 0.3 * k], Spoil), "slide", "+z", 0.4));
        p.Add(MachineLook.Work(L([-0.04, ApronH, ApronL - 0.46], [0.04, ApronH + 0.04, ApronL - 0.38], Lamp), "glow"));
        p.Sock("+z", [0, 0.15, ApronL], "+z");
        p.Sock("-y", [0, 0, ApronL - 0.3], "-y");
        p.Sock("+x", [hw, 0.15, ApronL - 0.3], "+x");
        p.Sock("-x", [-hw, 0.15, ApronL - 0.3], "-x");
        p.Stats(2400, 7000, 14, 6.0);
        p.Set(("ports", Py.L(Kw(("name", "Out"), ("type", "chute"), ("dir", "out"), ("at", Vec(0, ApronH, ApronL - 0.2)), ("face", "+y")))),
            ("storage", Kw(("bulk", Kw(("material", "any"), ("capacity", 1600), ("chuteLoad", 800),
                ("min", Vec(-0.3, 0.32, ApronL - 0.45)), ("max", Vec(0.3, 0.46, ApronL - 0.05)))))),
            ("trencher", Kind("apron", ("throw", Vec(0, 0.1, -0.3)))),
            ("collider", "boxes"));
        return p;
    }

    public void Make(PartOutput o) =>
        WriteParts(o, Out, [("", Drum()), ("", Apron())]);
}
