namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The drill kit's press patterns (ore extraction kit, brief E, Sean 2026-12-01; design page "Drills"; the pieces: DrillKitParts.cs).
/// A new Bit die presses a steel or metal round (or pipe) into a bit at any diameter from 0.1 to 3 m: Tricone, Drag Bit, Auger Head,
/// Core Crown, and the Cutter Pick the trencher (brief F) fits on its chain. The other pieces are patterns appended to older dies: the
/// Drill Rod on the Shaft die, the Rotary Head on the Drive die (its rate as across squared, its power and shaft torque as across to the
/// 1.8, ConstructDrillRig.PowerFor's law), the Drill Mast on the Beam die and the Collar Hopper on the Tank die (its bin with its volume, as any pressed bin).
/// Every pattern is a like body along the part's y (the string's axis), its catalogue piece the preset; an appended pattern is never
/// Auto's, so a press on Auto makes what it made before. New patterns are appended (a Press saves its Pattern as 1 + its place).
/// </summary>
public sealed partial class PressParts
{
    private const string BitDieId = "bit";

    /// <summary>The Bit die's patterns: id, catalogue piece, label, preset blank, blanks.</summary>
    private static readonly (string Id, string Like, string Label, string Blank)[] BitPatterns =
    [
        ("tricone", "Tricone Bit", "tricone bit", "round 25x25x30 steel"),
        ("drag", "Drag Bit", "drag bit", "round 25x25x25 steel"),
        ("auger", "Auger Head", "auger head", "round 25x25x60 steel"),
        ("core", "Core Crown", "core crown", "round 25x25x30 steel"),
        ("pick", "Cutter Pick", "cutter pick", "round 10x10x15 steel"),
        ("drum", RoadHeaderParts.DrumName, "cutter drum", "round 100x100x120 steel"), // (the road header's head, terrain brief K3: appended)
    ];

    /// <summary>The die (after every older one).</summary>
    private static PyDict BitDie() =>
        SizedDie("Bit", ["round", "pipe"], ["steel", "metal"], [10, 300], [10, 1200], [0.5, 4], 3, 0.01, Py.L(),
            BitPatterns.Select(b =>
            {
                var p = Pattern(b.Id, b.Like, b.Label, b.Blank, bay2: b.Id is "pick" or "drum" ? null : Kit("bronze", false, 1, 0.02, "mass", 99), along: "y", auto: b.Id != "drum"); // (the drum is never Auto's: appended after the die shipped) // (bronze for the carbide and the cones' bearings)
                p["dieFeatures"] = false;
                return (object?)p;
            }).ToList());

    /// <summary>The drill patterns appended to an older die (none for the others).</summary>
    private static IEnumerable<object?> DrillPatterns(string die)
    {
        PyDict P(string id, string like, string label, string blank, PyDict? bay2 = null, List<object?>? scale = null)
        {
            var p = Pattern(id, like, label, blank, blanks: [blank.Split(' ')[0]], bay2: bay2, scale: scale, along: "y", auto: false);
            p["dieFeatures"] = false; // (the piece's own look: no flanges or caps on it)
            return p;
        }
        switch (die)
        {
            case "shaft":
                yield return P("drillrod", DrillKitParts.RodName, "drill rod", "round 10x10x300 steel");
                break;
            case "drive":
                yield return P("rotaryhead", DrillKitParts.HeadName, "rotary head", "solid 50x50x70 steel", Kit("Gear Set", true, 1, 0.02, "mass", 20),
                    Py.L(Scale("gatherRate", "across", 2, false), Scale("power", "across", 1.8, false), Scale("gatherTorque", "across", 1.8, false)));
                break;
            case "beam":
                yield return P("drillmast", DrillKitParts.MastName, "drill mast", "hollow 40x40x400 steel");
                break;
            case "tank":
                yield return P("collarhopper", DrillKitParts.HopperName, "collar hopper", "hollow 60x60x60 steel"); // (its bin goes with its volume, as any pressed bin: Pressed.BuildLike)
                break;
        }
    }

    /// <summary>The kit's presets: each piece from its own pattern's blank.</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> DrillPresets()
    {
        foreach (var b in BitPatterns)
            if (b.Id != "drum") // (the road header's drum is a preset of its own, after every other: RoadHeaderPresets)
                yield return (b.Like, BitDieId, b.Id, b.Blank);
        yield return (DrillKitParts.RodName, "shaft", "drillrod", "round 10x10x300 steel");
        yield return (DrillKitParts.HeadName, "drive", "rotaryhead", "solid 50x50x70 steel");
        yield return (DrillKitParts.MastName, "beam", "drillmast", "hollow 40x40x400 steel");
        yield return (DrillKitParts.HopperName, "tank", "collarhopper", "hollow 60x60x60 steel");
    }
}
