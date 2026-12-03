namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The dragline, shovel and grab pieces on the dies there were (ore extraction kit, brief G, Sean 2026-12-01; design page "Big scoops"):
/// each pattern presses its catalogue piece (RigParts) from a blank at any size. Booms and sticks stretch to the blank (its length along
/// their z); the round and compact pieces (drum, rope reel, fairlead, sheave, grab head, shoe) grow alike every way by the blank's across,
/// the blank's length giving their mass, and a drum's and a rope's rope length. A Hoist Drum's pull goes as its across squared. Every
/// pattern is appended at its die's end (a Press saves its Pattern as 1 + its place); other threads' patterns keep to their own files.
/// </summary>
public sealed partial class PressParts
{
    /// <summary>Die, pattern id, catalogue piece, label, preset blank, uniform (the axis its across measures: grown alike by it; null, stretched), numbers scaled.</summary>
    private static readonly (string Die, string Id, string Like, string Label, string Blank, string? Uniform, string[] Scales)[] RigPatternList =
    [
        ("beam", "lattice", "Lattice Boom", "lattice boom", "hollow 50x50x400 steel", null, []),
        ("beam", "stick", "Dipper Stick", "dipper stick", "hollow 50x50x300 steel", null, []),
        ("cable", "hoistdrum", "Hoist Drum", "hoist drum", "round 100x100x200 steel", "x", ["winchRating", "hitchChain"]),
        ("cable", "wirerope", "Wire Rope", "wire rope", "round 50x50x1200 steel", "x", ["hitchChain"]),
        ("bracket", "fairlead", "Fairlead", "fairlead", "solid 75x75x50 steel", "x", []),
        ("ring", "sheave", "Sheave", "sheave", "round 75x75x25 steel", "z", []),
        ("actuator", "grabhead", "Grab Head", "grab head", "solid 75x75x75 steel", "x", []),
        ("plate", "tub", "Tub", "tub", "plate 200x25x200 steel", null, []),
        ("plate", "shoe", "Walking Shoe", "walking shoe", "plate 75x25x200 steel", "x", []),
    ];

    /// <summary>A die's rig patterns, to append at the very end of its list.</summary>
    private static IEnumerable<object?> RigPatterns(string die) =>
        RigPatternList.Where(r => r.Die == die).Select(r =>
        {
            var scale = r.Scales.Select(f => (object?)(f == "winchRating" ? Scale(f, "across", 2, true) : f == "hitchChain" && r.Id == "hoistdrum" ? Scale(f, "volume", 1, false) : Scale(f, "length", 1, false))).ToList(); // (a drum holds rope by its volume: 32 m at the preset, 200 m at most for a mine shaft, terrain brief K5)
            var p = Pattern(r.Id, r.Like, r.Label, r.Blank, blanks: [r.Blank.Split(' ')[0]], scale: scale.Count > 0 ? scale : null, along: "z", auto: false); // (never Auto's: the Pattern setting or an order reaches them)
            if (r.Uniform != null)
                p["uniform"] = r.Uniform; // (grown alike every way by the blank's across over the piece's size along this axis: a sheave's is its wheel)
            p["dieFeatures"] = false;
            return (object?)p;
        });

    /// <summary>Each rig piece's preset: its own pattern's blank (a mine shaft's Cage and Shaft Guide too).</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> RigPresets() =>
        RigPatternList.Select(r => (r.Like, r.Die, r.Id, r.Blank)).Concat(ShaftPatternList.Select(r => (r.Like, r.Die, r.Id, r.Blank)));

    /// <summary>
    /// A mine shaft's Cage (Tank die, grown alike by its across) and Shaft Guide (Beam die, stretched up its y: its ladder's), terrain brief
    /// K5 (ShaftParts). Appended at the very end of their dies' lists, after every older pattern (a Press saves its Pattern by place).
    /// </summary>
    private static readonly (string Die, string Id, string Like, string Label, string Blank, string? Uniform, string Along)[] ShaftPatternList =
    [
        ("tank", "cage", "Cage", "cage", "hollow 200x200x250 steel", "x", "y"),
        ("beam", "shaftguide", "Shaft Guide", "shaft guide", "hollow 50x50x400 steel", null, "y"),
    ];

    /// <summary>A die's shaft patterns, to append at the very end of its list.</summary>
    private static IEnumerable<object?> ShaftPatterns(string die) =>
        ShaftPatternList.Where(r => r.Die == die).Select(r =>
        {
            var p = Pattern(r.Id, r.Like, r.Label, r.Blank, blanks: [r.Blank.Split(' ')[0]], along: r.Along, auto: false);
            if (r.Uniform != null)
                p["uniform"] = r.Uniform;
            p["dieFeatures"] = false;
            return (object?)p;
        });
}
