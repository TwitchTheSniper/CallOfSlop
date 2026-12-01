namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The trencher's pieces on the press (ore extraction kit, brief F, 2026-12-01; TrencherParts.cs): each a like body, its catalogue part
/// stretched to any blank its die takes (Sean: "pressed at any size"), with none of the die's own features. The Trencher Sprocket, the Nose
/// Idler and the Cutter Chain on the Drive die (a chain is one part, the loop: its blank's across is the cut's width, its length the loop's
/// run), the Trencher Boom on the Beam die, the Spoil Auger on the Shaft die, the Crumber Shoe on the Plate die (grown alike every way to the
/// plate's width, as a bucket is) and the Trencher Pick on the Bracket die (until a Bit die comes: its pattern moves there then). Their like
/// parts are each pattern's first preset. Appended at the end of their dies' lists (a Press saves its Pattern setting as 1 + the pattern's
/// place: never insert); the other extraction briefs add theirs after.
/// </summary>
public sealed partial class PressParts
{
    /// <summary>Die, pattern id, like part, label, preset blank (the like part's bounds on the 5 cm lattice), the axis its length runs along, grown alike by its across.</summary>
    internal static readonly (string Die, string Id, string Like, string Label, string Blank, string Along, bool Uniform)[] TrenchPatterns =
    [
        ("drive", "sprocket", "Trencher Sprocket", "trencher sprocket", "solid 50x50x40 steel", "x", false),
        ("drive", "noseidler", "Nose Idler", "nose idler", "solid 50x50x35 steel", "x", false),
        ("drive", "cutterchain", "Cutter Chain", "cutter chain", "solid 30x75x400 steel", "z", false),
        ("beam", "trencherboom", "Trencher Boom", "trencher boom", "hollow 25x50x300 steel", "z", false),
        ("shaft", "spoilauger", "Spoil Auger", "spoil auger", "round 50x50x165 steel", "x", false),
        ("plate", "crumber", "Crumber Shoe", "crumber shoe", "plate 45x10x60 steel", "z", true),
        ("bracket", "pick", "Trencher Pick", "trencher pick", "solid 10x10x25 steel", "z", false),
    ];

    /// <summary>A die's trencher pieces, to append at the end of its list.</summary>
    private static IEnumerable<object?> Trench(string die) =>
        TrenchPatterns.Where(b => b.Die == die).Select(b =>
        {
            var p = Pattern(b.Id, b.Like, b.Label, b.Blank, along: b.Along, auto: false);
            p["dieFeatures"] = false;
            if (b.Uniform)
                p["uniform"] = "x";
            return (object?)p;
        });

    /// <summary>The trencher pieces' presets (their catalogue parts), after every other.</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> TrenchPresets() =>
        TrenchPatterns.Select(b => (b.Like, b.Die, b.Id, b.Blank));
}
