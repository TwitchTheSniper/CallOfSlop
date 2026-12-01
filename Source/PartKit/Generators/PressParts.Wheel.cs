namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The bucket wheel's and bucket ladder's pieces on the press (ore extraction kit, brief H, 2026-12-01; BucketWheelParts.cs): each a like
/// body, its catalogue part grown to any blank its die takes (Sean: "pressed at any size"), with none of the die's own features. The Bucket
/// Wheel on the Plate die, grown alike every way to the blank's across (its diameter: up to 28.8 m, one pressing), a Rim Arc on the Beam die
/// grown alike by its across (its radius: up to 28.8 m, a 57.6 m wheel of four), the hub and the tumbler on the Drive die grown alike by their
/// across, the Ring Chute grown alike on the Plate die, the Box Boom and the Ladder Frame stretched on the Beam die, the Counterweight
/// stretched on the Plate die and the Bucket Ladder Chain stretched on the Drive die (its blank's across is the buckets' width, its length the
/// loop's run). Appended after the trencher's (a Press saves its Pattern setting as 1 + the pattern's place: never insert).
/// </summary>
public sealed partial class PressParts
{
    /// <summary>Die, pattern id, like part, label, preset blank, the axis its length runs along, uniform (the like's axis the blank's across measures; null: stretched).</summary>
    internal static readonly (string Die, string Id, string Like, string Label, string Blank, string Along, string? Uniform)[] WheelPatterns =
    [
        ("plate", "bucketwheel", "Bucket Wheel", "bucket wheel", "plate 600x50x600 steel", "z", "y"),
        ("beam", "rimarc", "Rim Arc", "rim arc", "hollow 600x600x1200 steel", "z", "y"),
        ("drive", "wheelhub", "Bucket Wheel Hub", "bucket wheel hub", "solid 120x120x170 steel", "x", "y"),
        ("plate", "ringchute", "Ring Chute", "ring chute", "plate 80x50x200 steel", "z", "x"),
        ("beam", "boxboom", "Box Boom", "box boom", "hollow 120x150x1200 steel", "z", null),
        ("plate", "counterweight", "Counterweight", "counterweight", "plate 200x50x200 steel", "z", null),
        ("drive", "tumbler", "Tumbler", "tumbler", "solid 100x100x60 steel", "x", "y"),
        ("beam", "ladderframe", "Ladder Frame", "ladder frame", "hollow 40x70x600 steel", "z", null),
        ("drive", "ladderchain", "Bucket Ladder Chain", "bucket ladder chain", "solid 100x220x740 steel", "z", null),
    ];

    /// <summary>A die's bucket wheel and ladder pieces, to append at the end of its list.</summary>
    private static IEnumerable<object?> WheelDie(string die) =>
        WheelPatterns.Where(b => b.Die == die).Select(b =>
        {
            var p = Pattern(b.Id, b.Like, b.Label, b.Blank, along: b.Along, auto: false);
            p["dieFeatures"] = false;
            if (b.Uniform != null)
                p["uniform"] = b.Uniform;
            return (object?)p;
        });

    /// <summary>The wheel and ladder pieces' presets (their catalogue parts), after the trencher's.</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> WheelPresets() =>
        WheelPatterns.Select(b => (b.Like, b.Die, b.Id, b.Blank));
}
