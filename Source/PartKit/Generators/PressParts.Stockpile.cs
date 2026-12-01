namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The stockpile's pieces on the press (ore extraction kit, brief I, 2026-12-01; StockpileParts.cs): each a like body, its catalogue part
/// stretched to any blank its die takes (Sean: "pressed at any size"), with none of the die's own features. The Stockpile Pad on the Plate die
/// (its blank's width and length its footprint: a pressed pad holds by its heap, ConstructStockpiles.Volume) and the Stacker Head on the
/// Housing die. Appended after the bucket wheel's (a Press saves its Pattern setting as 1 + the pattern's place: never insert).
/// </summary>
public sealed partial class PressParts
{
    /// <summary>Die, pattern id, like part, label, preset blank (the like part's bounds on the 5 cm lattice), the axis its length runs along.</summary>
    internal static readonly (string Die, string Id, string Like, string Label, string Blank, string Along)[] StockpilePatterns =
    [
        ("plate", "stockpilepad", "Stockpile Pad", "stockpile pad", "plate 1200x75x1200 steel", "z"),
        ("housing", "stackerhead", "Stacker Head", "stacker head", "hollow 150x150x200 steel", "z"),
    ];

    /// <summary>A die's stockpile pieces, to append at the end of its list.</summary>
    private static IEnumerable<object?> StockpileDie(string die) =>
        StockpilePatterns.Where(b => b.Die == die).Select(b =>
        {
            var p = Pattern(b.Id, b.Like, b.Label, b.Blank, along: b.Along, auto: false);
            p["dieFeatures"] = false;
            return (object?)p;
        });

    /// <summary>The stockpile pieces' presets (their catalogue parts), after the bucket wheel's.</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> StockpilePresets() =>
        StockpilePatterns.Select(b => (b.Like, b.Die, b.Id, b.Blank));
}
