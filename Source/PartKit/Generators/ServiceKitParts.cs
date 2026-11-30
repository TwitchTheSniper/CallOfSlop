using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Machine service hatches (docs/sandbox/design/service-hatches.md; Sean, 2026-11-29): the parts of the service levels a Service Shell
/// goes into through a machine's hatch, in Constructs/Parts/Service. A level is one part, the works inside a machine at the Service Shell's
/// scale (0.18 m standing), with the parts its tasks are done on stood in it (Constructs/Service.json says where, and where its draughts,
/// sump and hot pipe are: keep the numbers here and there together). The Filter Cassette is also the spare a Service Shell carries in.
/// </summary>
public sealed class ServiceKitParts : IPartGenerator
{
    public string Name => "service_kit";

    private const string Out = "Constructs/Parts/Service";
    private const string Casing = "#3a4047", Lining = "#4b535b", Ledge = "#8b959b", Hazard = "#d8a628", Water = "#4f86b8", Grille = "#22262b",
        Copper = "#b87333", Hot = "#e0602c", Lamp = "#f4ecd0", Frame = "#c8ccc4", Pleat = "#e6e2d6";

    private static PyDict F(string finish) => Kw(("finish", finish));

    private static PyDict? Look(double[] a, double[] b, string color, string finish) => Box(a, b, color, detail: true, shape: F(finish));

    /// <summary>
    /// The Scrubber Stack: the inside of a Life Support Unit at a Service Shell's scale, 3.6 m wide, 2.4 m tall, 0.6 m deep (x -1.8 to 1.8,
    /// y 0 to 2.4, z -0.3 to 0.3), closed all round. Entry on the right-hand ledge; a sump to hop across on pipes; a draught up the left
    /// shaft to the duct ledge; three slats to hop; a riser up through the catwalk past a hot pipe; three filter cassettes on the catwalk;
    /// a drop chute at the right down to the hatch. The service-hatches design's Plate 2.
    /// </summary>
    private static Part ScrubberStack()
    {
        var p = new Part("Scrubber Stack", Large, "Service levels",
            "The works inside a Life Support Unit, as a Service Shell sees them. Not built: it stands while a Service Shell is inside its machine.",
            role: "frame", tool: "welder", material: "steel", color: Casing, group: "Service");
        // The casing: floor, ceiling, the end walls, the back and front walls (4 cm, outside the level's box).
        p.Add(Box([-1.84, -0.04, -0.34], [1.84, 0, 0.34], Casing, shape: F("dirty steel")));
        p.Add(Box([-1.84, 2.4, -0.34], [1.84, 2.44, 0.34], Casing, shape: F("dirty steel")));
        foreach (var s in new[] { -1.0, 1.0 })
            p.Add(Box([Math.Min(s * 1.8, s * 1.84), 0, -0.3], [Math.Max(s * 1.8, s * 1.84), 2.4, 0.3], Casing, shape: F("dirty steel")));
        p.Add(Box([-1.8, 0, 0.3], [1.8, 2.4, 0.34], Lining, shape: F("painted steel")));
        p.Add(Box([-1.8, 0, -0.34], [1.8, 2.4, -0.3], Lining, shape: F("painted steel")));
        // The blower's floor (left) with its grille, the sump between, the entry ledge (right).
        p.Add(Box([-1.8, 0, -0.3], [-0.75, 0.13, 0.3], Ledge, shape: F("tread plate")));
        p.Add(Look([-1.53, 0.13, -0.27], [-0.92, 0.135, 0.27], Grille, "steel"));
        for (var i = 0; i < 5; i++)
            p.Add(Look([-1.5 + i * 0.12, 0.135, -0.25], [-1.47 + i * 0.12, 0.14, 0.25], Ledge, "steel"));
        p.Add(Box([-0.75, 0, -0.3], [1.05, 0.09, 0.3], Water, glass: true, shape: F("gloss paint")));
        p.Add(Box([1.05, 0, -0.3], [1.8, 0.13, 0.3], Ledge, shape: F("tread plate")));
        Lip(p, -0.75, 0.13, left: false);
        Lip(p, 1.05, 0.13, left: true);
        // Three pipes across the sump, front to back.
        foreach (var (x0, x1, y0) in new[] { (0.48, 0.79, 0.26), (-0.09, 0.22, 0.34), (-0.61, -0.35, 0.25) })
            p.Add(Box([x0, y0, -0.25], [x1, y0 + 0.06, 0.25], Copper, shape: F("copper")));
        // The baffle over the left shaft: the draught turns out onto the duct ledge under it.
        p.Add(Box([-1.8, 1.55, -0.3], [-0.75, 1.6, 0.3], Casing, shape: F("dirty steel")));
        // The duct ledge, two slats, the ledge to the riser (all their tops at 1.14).
        foreach (var (x0, x1) in new[] { (-0.92, -0.13), (0.07, 0.2), (0.4, 0.53), (0.73, 1.45) })
        {
            p.Add(Box([x0, 1.09, -0.3], [x1, 1.14, 0.3], Ledge, shape: F("tread plate")));
            Lip(p, x0, 1.14, left: true);
            Lip(p, x1, 1.14, left: false);
        }
        p.Add(Look([1.0, 1.14, -0.27], [1.2, 1.145, 0.27], Grille, "steel")); // (the riser's grille)
        // The hot pipe beside the riser, glowing.
        p.Add(Box([1.24, 1.14, -0.04], [1.3, 1.81, 0.04], Hot, shape: Kw(("glow", true), ("paintable", false))));
        // The catwalk, in two with the riser's gap between (its top at 1.9).
        foreach (var (x0, x1) in new[] { (-0.83, 0.98), (1.22, 1.54) })
        {
            p.Add(Box([x0, 1.85, -0.3], [x1, 1.9, 0.3], Ledge, shape: F("tread plate")));
            Lip(p, x0, 1.9, left: true);
            Lip(p, x1, 1.9, left: false);
        }
        // The filter bank's frame behind the cassettes (Service.json "slots" stand them at x -0.22, 0.13, 0.48 on the catwalk, z 0.15).
        p.Add(Look([-0.4, 1.9, 0.205], [0.66, 2.36, 0.22], Grille, "steel"));
        // Lamps along the ceiling.
        foreach (var x in new[] { -1.2, 0, 1.2 })
            p.Add(Box([x - 0.25, 2.37, -0.05], [x + 0.25, 2.4, 0.05], Lamp, detail: true, shape: Kw(("glow", true), ("paintable", false))));
        p.Sock("bottom", [0, -0.04, 0], "-y");
        return p.Stats(400, 5000, 10, 1.0);
    }

    /// <summary>A hazard-yellow lip along a ledge's edge at <paramref name="x"/> (its top at <paramref name="top"/>; left: the edge faces -x), 4 mm proud.</summary>
    private static void Lip(Part p, double x, double top, bool left)
    {
        var (x0, x1) = left ? (x, x + 0.03) : (x - 0.03, x);
        p.Add(Look([x0, top, -0.28], [x1, top + 0.004, 0.28], Hazard, "hazard paint"));
    }

    /// <summary>
    /// The Filter Cassette: a pleated filter in a frame, 0.18 x 0.44 x 0.1 m, its origin at its foot. Pressed on the Plate die from a steel
    /// plate with cloth in bay 2 (PressParts.Phase2). It stands in a service level's filter slots, and a Service Shell carries one in to
    /// replace a clogged one.
    /// </summary>
    private static Part FilterCassette()
    {
        var p = new Part("Filter Cassette", Small, "Pilot gear",
            "A spare air filter for a Life Support Unit. Carry one into its service hatch in a Service Shell and press F on a clogged cassette to swap it: the unit runs as new.",
            role: "frame", tool: "wrench", material: "steel", color: Frame, group: "Flight");
        p.Add(Box([-0.09, 0, -0.05], [0.09, 0.44, 0.05], Frame, hidden: true));
        foreach (var s in new[] { -1.0, 1.0 })
        {
            p.Add(Look([Math.Min(s * 0.09, s * 0.075), 0, -0.05], [Math.Max(s * 0.09, s * 0.075), 0.44, 0.05], Frame, "painted steel")); // (the frame's sides)
            p.Add(Look([-0.075, s > 0 ? 0.425 : 0, -0.05], [0.075, s > 0 ? 0.44 : 0.015, 0.05], Frame, "painted steel")); // (top and foot)
        }
        for (var i = 0; i < 10; i++)
            p.Add(Look([-0.072, 0.02 + i * 0.04, -0.04], [0.072, 0.04 + i * 0.04, 0.04], Pleat, "fabric")); // (the pleats)
        p.Add(Look([-0.03, 0.44, -0.012], [0.03, 0.46, 0.012], Grille, "steel")); // (its pull tab)
        p.Sock("bottom", [0, 0, 0], "-y");
        return p.Stats(3, 40, 1, 1.0);
    }

    public void Make(PartOutput o)
    {
        o.Own(Out);
        foreach (var p in new[] { ScrubberStack(), FilterCassette() })
        {
            var d = p.Json();
            o.File($"{Out}/{FileName((string)d["name"]!)}", PyJson.Dumps(d, 2) + "\n");
        }
    }
}
