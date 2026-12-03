namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The boring machine's pieces on the press (terrain brief K4, 2026-12-02; BoringMachineParts.cs): each a like body, its catalogue part
/// grown to any blank its die takes, with none of the die's own features. The Face Wheel on the Ring die grown alike by its across (its
/// bore: the Ring die takes rounds up to 12 m for it, a 6 m radius being a bore's most), the Shield on the Tank die stretched (its across,
/// its length), the Segment Erector on the Bracket die grown alike by its across. Appended at their dies' ends (a Press saves its
/// Pattern setting as 1 + the pattern's place: never insert).
/// </summary>
public sealed partial class PressParts
{
    /// <summary>Die, pattern id, like part, label, preset blank, the axis its length runs along, uniform (the like's axis the blank's across measures; null: stretched).</summary>
    internal static readonly (string Die, string Id, string Like, string Label, string Blank, string Along, string? Uniform)[] BoringPatterns =
    [
        ("ring", "facewheel", "Face Wheel", "face wheel", "round 300x300x60 steel", "z", "x"),
        ("tank", "shield", "Shield", "shield", "hollow 290x290x400 steel", "z", null),
        ("bracket", "erector", "Segment Erector", "segment erector", "solid 200x200x100 steel", "z", "x"),
    ];

    /// <summary>A die's boring machine pieces, to append at the end of its list.</summary>
    private static IEnumerable<object?> BoringDie(string die) =>
        BoringPatterns.Where(b => b.Die == die).Select(b =>
        {
            var p = Pattern(b.Id, b.Like, b.Label, b.Blank, blanks: [b.Blank.Split(' ')[0]], along: b.Along, auto: false);
            p["dieFeatures"] = false;
            if (b.Uniform != null)
                p["uniform"] = b.Uniform;
            return (object?)p;
        });

    /// <summary>The boring machine's presets (their catalogue parts), after the stockpile's.</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> BoringPresets() =>
        BoringPatterns.Select(b => (b.Like, b.Die, b.Id, b.Blank));
}
