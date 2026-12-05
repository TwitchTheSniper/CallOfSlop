namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The Bucket die (ore extraction kit, brief B, Sean 2026-12-01; design page "Big scoops"): every bucket pressed from a steel or metal plate
/// at any width from 0.25 to 28.8 m. The plate's across is the bucket's width; the bucket is its nearest knot (a catalogue scoop) grown
/// alike every way to that width (<c>"uniform": "x"</c>, Pressed.SizeScoop), so its capacity goes as width cubed (0.36 b^3 cubic metres
/// through the Digging Bucket), its cut force as width to the power 1.5, and its mass, health and armour are the plate's own. The scoop
/// kit's four styles are its first patterns, today's parts their knots (a Capital Digging, Grading or Rock Bucket is wider than a press
/// takes and stays the Assembler's); the five rig buckets (ScoopParts.Rigs.cs) follow, one knot each. Each knot's blank is a plate as wide
/// as the bucket, as thick as its wall (10 cm at least; thicker where it would be more than four times as long as across) and as long as makes the catalogue part's mass, so a bucket pressed beside a knot
/// weighs about what it does. New patterns are appended (a Press saves its Pattern as 1 + its place); threads adding other dies keep to
/// their own files.
/// </summary>
public sealed partial class PressParts
{
    private const string BucketDieId = "bucket";
    private const int BucketAcrossMin = 25, BucketAcrossMax = 2880, BucketLengthMax = 19200;
    private static readonly double[] BucketAspect = [0.5, 32];

    /// <summary>Pattern id, label, its knots (catalogue parts), each knot's wall thickness as a share of its width (the scoop kit's style wall).</summary>
    private static readonly (string Id, string Label, string[] Knots, double Wall)[] BucketPatterns =
    [
        ("digging", "digging bucket", ["Digging Bucket", "Digging Bucket Medium", "Digging Bucket Large"], 0.05),
        ("grading", "grading bucket", ["Grading Bucket", "Grading Bucket Medium", "Grading Bucket Large"], 0.03),
        ("trenching", "trenching bucket", ["Trenching Bucket", "Trenching Bucket Medium", "Trenching Bucket Large", "Trenching Bucket Capital"], 0.08),
        ("rock", "rock bucket", ["Rock Bucket", "Rock Bucket Medium", "Rock Bucket Large"], 0.07),
        ("dragline", "dragline bucket", ["Dragline Bucket"], 0.04),
        ("dipper", "dipper", ["Dipper"], 0.06),
        ("clamshell", "clamshell half", ["Clamshell Half"], 0.05),
        ("wheel", "wheel bucket", ["Wheel Bucket"], 0.05),
        ("ladder", "ladder bucket", ["Ladder Bucket"], 0.05),
        ("skip", "skip", ["Skip"], 0.04), // (a mine shaft's Skip, terrain brief K5: ShaftParts)
    ];

    /// <summary>The die (after every older one).</summary>
    private static PyDict BucketDie() =>
        SizedDie("Bucket", ["plate"], ["steel", "metal"], [BucketAcrossMin, BucketAcrossMax], [BucketAcrossMin, BucketLengthMax], BucketAspect, 3, 0.005, Py.L(),
            BucketPatterns.Select(b =>
            {
                var p = Pattern(b.Id, b.Knots[0], b.Label, BucketBlank(b.Knots[0], b.Wall), along: "z", nearest: true);
                p["uniform"] = "x";
                p["dieFeatures"] = false;
                return (object?)p;
            }).Append(ApronPattern()).ToList());

    /// <summary>The road header's Gathering Apron (terrain brief K3; RoadHeaderParts.cs), appended: a like body grown alike by the plate's across (its width), never Auto's.</summary>
    private const string ApronBlank = "plate 300x10x240 steel";

    private static object? ApronPattern()
    {
        var p = Pattern("apron", RoadHeaderParts.ApronName, "gathering apron", ApronBlank, along: "z", auto: false);
        p["uniform"] = "x";
        p["dieFeatures"] = false;
        return p;
    }

    /// <summary>The die's presets: every knot from its own plate.</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> BucketPresets() =>
        BucketPatterns.SelectMany(b => b.Knots.Select(k => (k, BucketDieId, b.Id, BucketBlank(k, b.Wall))));

    /// <summary>The road header's presets (terrain brief K3): the drum from its Bit die pattern, the apron from its Bucket die one. Appended after every other preset.</summary>
    private static IEnumerable<(string Part, string Die, string Pattern, string Blank)> RoadHeaderPresets() =>
    [
        (RoadHeaderParts.DrumName, BitDieId, "drum", "round 100x100x120 steel"),
        (RoadHeaderParts.ApronName, BucketDieId, "apron", ApronBlank),
    ];

    /// <summary>A knot's plate: as wide as the bucket, its wall thick (at least 10 cm, on the 5 cm lattice), as long as makes the part's mass.</summary>
    private static string BucketBlank(string part, double wall)
    {
        var d = CallOfSlop.ConstructParts.Find(part) ?? throw new InvalidOperationException($"press_parts: the Bucket die names {part}, which isn't a part (run --gen-parts scoop_parts first)");
        if (d.Scoop == null)
            throw new InvalidOperationException($"press_parts: {part} isn't a scoop");
        static int Lattice(double cm) => (int)Math.Round(cm / 5, MidpointRounding.AwayFromZero) * 5;
        var w = Lattice(d.Scoop.Width * 100); // (its edge's width: the Bucket die's across, Pressed.BuildLike)
        if (w < BucketAcrossMin || w > BucketAcrossMax)
            throw new InvalidOperationException($"press_parts: {part} is {w} cm across, past the Bucket die's {BucketAcrossMin} to {BucketAcrossMax}");
        // Thick enough for its wall, and thicker where the wall alone would want a plate more than four times as long as across.
        var perM3 = CallOfSlop.Pressed.VolumeMass(CallOfSlop.Pressed.ParseBlank("plate 100x100x100 steel")!.Value).Mass;
        var h = Math.Max(Math.Max(10, Lattice(w * wall)), (int)Math.Ceiling(d.Mass / (perM3 * w / 100.0 * 4 * w / 100.0) * 100 / 5) * 5);
        var l = Math.Clamp((int)Math.Ceiling(d.Mass / (perM3 * w / 100.0 * h / 100.0) * 100 / 5 - 1e-9) * 5, BucketAcrossMin, BucketLengthMax); // (never lighter than the part: the recycler gives back what it cost)
        var aspect = l / (double)w;
        if (aspect < BucketAspect[0] || aspect > BucketAspect[1])
            throw new InvalidOperationException($"press_parts: {part}'s plate {w}x{h}x{l} is {aspect:0.##} times as long as across, past the Bucket die's {BucketAspect[0]} to {BucketAspect[1]}");
        return $"plate {w}x{h}x{l} steel";
    }
}
