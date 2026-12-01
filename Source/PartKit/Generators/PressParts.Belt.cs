namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The bulk belt's pieces on the press (ore extraction kit, brief D, 2026-12-01; BulkBeltParts.cs): each a like body, its catalogue part
/// stretched to any blank its die takes (Sean: "pressed at any size"), with none of the die's own features. The Belt Idler Set on the
/// Shaft die, the Belt Pulley and the Bulk Belt Drive on the Drive die, the Surge Hopper on the Tank die (a pressed hopper holds by its volume:
/// Pressed.BuildLike) and the Belt Sorter on the Housing die. Their like parts are each pattern's first preset. Appended at the end of their
/// dies' lists (a Press saves its Pattern setting as 1 + the pattern's place: never insert); the other extraction briefs add theirs after.
/// </summary>
public sealed partial class PressParts
{
    /// <summary>Die, pattern id, like part, label, preset blank (the like part's bounds on the 5 cm lattice), the axis its length runs along.</summary>
    internal static readonly (string Die, string Id, string Like, string Label, string Blank, string Along)[] BeltPatterns =
    [
        ("shaft", "idler", "Belt Idler Set", "belt idler set", "round 50x50x100 steel", "x"),
        ("drive", "pulley", "Belt Pulley", "belt pulley", "solid 75x75x125 steel", "x"),
        ("drive", "beltdrive", "Bulk Belt Drive", "bulk belt drive", "solid 50x75x100 steel", "x"),
        ("tank", "surgehopper", "Surge Hopper", "surge hopper", "hollow 200x200x250 steel", "y"),
        ("housing", "beltsorter", "Belt Sorter", "belt sorter", "hollow 150x150x125 steel", "y"),
    ];

    /// <summary>A die's belt pieces, to append at the end of its list.</summary>
    private static IEnumerable<object?> Belt(string die) =>
        BeltPatterns.Where(b => b.Die == die).Select(b =>
        {
            var p = Pattern(b.Id, b.Like, b.Label, b.Blank, along: b.Along, auto: false);
            p["dieFeatures"] = false;
            return (object?)p;
        });

    /// <summary>The belt pieces' presets (their catalogue parts), after every other.</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> BeltPresets() =>
        BeltPatterns.Select(b => (b.Like, b.Die, b.Id, b.Blank));
}
