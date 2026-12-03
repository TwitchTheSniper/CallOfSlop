namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The mine's supports and lights on the press (mining brief K2, Sean 2026-12-02; MineParts.cs): each a like body, its catalogue part pressed at
/// any size. The Arch Set on the Beam die grown alike by its width (the blank's across: a 3 m drift's or a 12 m hall's), the Mine Prop stretched
/// on the Shaft die (the blank's length is its height), the Mine Lamp and the Cap Lamp on the Housing die. Appended after the stockpile's (a
/// Press saves its Pattern setting as 1 + the pattern's place: never insert).
/// </summary>
public sealed partial class PressParts
{
    /// <summary>Die, pattern id, like part, label, preset blank (the like part's bounds on the 5 cm lattice), the axis its length runs along, uniform (the like's axis the blank's across measures; null: stretched).</summary>
    internal static readonly (string Die, string Id, string Like, string Label, string Blank, string Along, string? Uniform)[] MinePatterns =
    [
        ("beam", "archset", "Arch Set", "arch set", "i-beam 560x560x1200 steel", "y", "z"),
        ("shaft", "mineprop", "Mine Prop", "mine prop", "round 30x30x300 steel", "y", null),
        ("housing", "minelamp", "Mine Lamp", "mine lamp", "hollow 30x20x30 metal", "z", null),
        ("housing", "caplamp", "Cap Lamp", "cap lamp", "hollow 20x15x20 metal", "z", null),
    ];

    /// <summary>A die's mine pieces, to append at the end of its list.</summary>
    private static IEnumerable<object?> MineDie(string die) =>
        MinePatterns.Where(b => b.Die == die).Select(b =>
        {
            var p = Pattern(b.Id, b.Like, b.Label, b.Blank, along: b.Along, auto: false);
            p["dieFeatures"] = false;
            if (b.Uniform != null)
                p["uniform"] = b.Uniform;
            return (object?)p;
        });

    /// <summary>The mine pieces' presets (their catalogue parts), after the stockpile's.</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> MinePresets() =>
        MinePatterns.Select(b => (b.Like, b.Die, b.Id, b.Blank));
}
