using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// The ground drill's numbers (Constructs/Digging.json; docs/sandbox/TERRAIN-DIGGING.md, "Sculpting"): reach, the scoop's
/// size and rate, what each terrain material gives, and the units of carried material a cubic metre of ground is worth, both
/// dug out and put back. A bad file is refused with a reason (<see cref="Problem"/>; <c>--check-construct-parts</c> prints it)
/// and the defaults are used.
/// </summary>
public sealed class DiggingTable
{
    public const string Format = "call-of-slop-digging/1";

    /// <summary>The material each <see cref="GroundKind"/> is carried as (RecyclingTable names).</summary>
    public static readonly string[] KindNames = ["dirt", "stone", "sand"];

    /// <summary>The drill's shaping modes (GroundShape): Flatten's pad and Fill slope's half width; Clean holes' disc (metres).</summary>
    public float ShapeRadius = 1.5f, CleanRadius = 2f;

    public float Reach = 5f, ScoopRadius = 0.8f, RepeatSeconds = 0.3f, StoneDepth = 3f, MaxAboveSurface = 16f;

    /// <summary>Units of carried material per cubic metre, by <see cref="GroundKind"/>.</summary>
    public readonly float[] Units = [10f, 10f, 10f];

    /// <summary>
    /// How hard each <see cref="GroundKind"/> is against dirt (TERRAIN-DIGGING.md "Hard rock"): the ground drill's rate, a scoop's push and
    /// bite, a cutter's energy and a drill rig's bore all go by it (<see cref="GroundHardness"/>). Native stone is also times its rock layer's
    /// factor (<see cref="Layers"/>); ground a fill laid (a blast's rubble, a tipped heap) is <see cref="LooseHardness"/> whatever it is made of.
    /// </summary>
    public readonly float[] Hardness = [1f, 3f, 0.7f];

    /// <summary>Ground a fill laid (loose: rubble, heaps), and an ore body's share of a cut.</summary>
    public float LooseHardness = 1f, OreHardness = 2f;

    /// <summary>The rock layers' factors on native stone, by the strata band's shade (TerrainData.StrataBand's hash): a hard band is the same colour everywhere on a world.</summary>
    public float[] Layers = [1f, 1.5f, 0.8f, 2f, 1.25f, 1.75f];

    /// <summary>
    /// Blasting (TERRAIN-DIGGING.md "Blasting"): the share of the stone a crater breaks that lies back in its floor as loose rubble, in the
    /// open and from a charge down a drill hole; craters under <see cref="RubbleMinCrater"/> m leave none; a Blast Charge finds a hole within
    /// <see cref="HoleReach"/> m of its foot, and sits at most <see cref="ChargeBurden"/> crater radii down it (the rest of the hole is stemmed).
    /// </summary>
    public float RubbleShare = 0.6f, HoleRubbleShare = 0.9f, RubbleMinCrater = 1f, HoleReach = 1.2f, ChargeBurden = 0.8f;

    /// <summary>
    /// Tunnelling heads (gathering-and-salvage.md "Road headers"): a Cutter Drum cuts <see cref="DrumRate"/> D^3 cubic metres a second in dirt
    /// (the bucket wheel's law), draws <see cref="DrumWatts"/> W a cubic metre a second, and lays its next bore cut once its head has moved
    /// <see cref="DrumStep"/> of its radius (at least <see cref="DrumStepMin"/> m) since the last.
    /// </summary>
    public float DrumRate = 0.25f, DrumWatts = 350_000f, DrumStep = 0.6f, DrumStepMin = 0.15f;

    /// <summary>
    /// Shafts (terrain brief K5; gathering-and-salvage.md "Shafts and hoists"): a drill rig whose bit it works at <see cref="ShaftMinBit"/> m or
    /// more digs a real hole as it bores, a bore op each <see cref="ShaftStep"/> m down its string, held (lined) through the top
    /// <see cref="ShaftHeldDepth"/> m, its spoil lifted into the Collar Hopper.
    /// </summary>
    public float ShaftMinBit = 1f, ShaftStep = 1f, ShaftHeldDepth = 6f;

    /// <summary>Scoops: how much harder the ground holds one that can't cut (full, or pushed any way but edge first); the shortest time between one scoop's bites; bites a step (10 Hz) in the whole world.</summary>
    public float ScoopFullForce = 8f, ScoopBiteSeconds = 0.25f;

    /// <summary>Boring machines (ConstructCutters.Bore.cs): a Face Wheel's advance in dirt (m/s; harder ground slower), the length of each bore it lays (m), the most its Shield's rams push it at (m/s).</summary>
    public float BoreAdvance = 0.1f, BoreStep = 1f, BoreRamSpeed = 0.5f;
    public int ScoopOpsPerStep = 4;

    /// <summary>Loose ground slumps (GameSandboxSlump.cs; docs/sandbox/TERRAIN-DIGGING.md "Slumping"): the angles of repose in degrees (dug dirt,
    /// sand, dirt laid as fill; stone and ground as built hold any face), the spacing of the columns compared, the least overhang that moves, a
    /// move's scoop radius, its moves a scoop step (10 Hz, out of <see cref="ScoopOpsPerStep"/>: two ops a move), the columns looked at a tick,
    /// the passes a spot gets while it still moves, the spot a move looks round after, and how far what comes off runs on down a slope still too steep to rest on.</summary>
    public bool SlumpOn = true;
    public float SlumpDirt = 40f, SlumpSand = 33f, SlumpFill = 35f, SlumpStep = 1f, SlumpMinExcess = 0.2f, SlumpMinRadius = 0.4f, SlumpMaxRadius = 0.8f;
    public float SlumpFollow = 3f, SlumpRunout = 24f;
    public int SlumpMovesPerStep = 1, SlumpScanPerTick = 48, SlumpPasses = 8;

    /// <summary>Pit plans (docs/sandbox/TERRAIN-DIGGING.md "Pit plans"): the survey's reach and first depths, the hand bench's strip, layer and rate.</summary>
    public float SurveyReach = 60f, PadDepth = 3f, PitDepth = 8f, BenchHeight = 2f, BenchWidth = 2f, RampWidth = 4f, BenchStrip = 1f, BenchLayer = 2f, BenchSeconds = 1.5f;

    /// <summary>What each <see cref="TerrainMaterial"/> gives (grass, dirt, rock, sand).</summary>
    public readonly GroundKind[] Ground = [GroundKind.Dirt, GroundKind.Dirt, GroundKind.Stone, GroundKind.Sand];

    public string Problem = "";

    public static string FilePath => Path.Combine(AppFolders.Data, "Constructs", "Digging.json");

    private static DiggingTable? _current;

    /// <summary>The table in use (loaded once; the defaults when the file is missing or refused).</summary>
    public static DiggingTable Current => _current ??= Load(FilePath);

    /// <summary>Sets the table in use (the self-test; null: load the file again).</summary>
    public static void Use(DiggingTable? t) => _current = t;

    public static DiggingTable Load(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new DiggingTable { Problem = $"{Path.GetFileName(path)}: {ex.Message}" };
        }
    }

    public static DiggingTable Parse(string json)
    {
        var t = new DiggingTable();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var f) || f.GetString() != Format)
                throw new FormatException($"\"format\" must be \"{Format}\"");
            foreach (var p in root.EnumerateObject())
                switch (p.Name)
                {
                    case "format" or "about": break;
                    case "reach": t.Reach = Num(p.Value, p.Name, 1, 16); break;
                    case "scoopRadius": t.ScoopRadius = Num(p.Value, p.Name, 0.3f, 3); break;
                    case "shapeRadius": t.ShapeRadius = Num(p.Value, p.Name, 0.5f, GroundShape.MaxRadius); break;
                    case "cleanRadius": t.CleanRadius = Num(p.Value, p.Name, 0.5f, GroundShape.MaxRadius); break;
                    case "repeatSeconds": t.RepeatSeconds = Num(p.Value, p.Name, 0.05f, 5); break;
                    case "stoneDepth": t.StoneDepth = Num(p.Value, p.Name, 0, 100); break;
                    case "maxAboveSurface": t.MaxAboveSurface = Num(p.Value, p.Name, 0, 200); break;
                    case "logShare": break; // (read and left: the log no longer stops anything, PitBlocks.cs)
                    case "scoops":
                        foreach (var q in p.Value.EnumerateObject())
                            switch (q.Name)
                            {
                                case "fullForce": t.ScoopFullForce = Num(q.Value, "scoops.fullForce", 1, 100); break;
                                case "biteSeconds": t.ScoopBiteSeconds = Num(q.Value, "scoops.biteSeconds", 0.05f, 10); break;
                                case "logShare": break; // (the same)
                                case "opsPerStep": t.ScoopOpsPerStep = (int)Num(q.Value, "scoops.opsPerStep", 1, 64); break;
                                case "hardness": // (the old place of the hardness table: still read)
                                    foreach (var h in q.Value.EnumerateObject())
                                        t.Hardness[Kind(h.Name, "scoops.hardness")] = Num(h.Value, $"scoops.hardness.{h.Name}", 0.1f, 100);
                                    break;
                                default: throw new FormatException($"unknown key \"scoops.{q.Name}\"");
                            }
                        break;
                    case "tunnelling":
                        foreach (var q in p.Value.EnumerateObject())
                            switch (q.Name)
                            {
                                case "about": break;
                                case "drumRate": t.DrumRate = Num(q.Value, "tunnelling.drumRate", 0.001f, 10); break;
                                case "drumWatts": t.DrumWatts = Num(q.Value, "tunnelling.drumWatts", 1000, 10_000_000); break;
                                case "drumStep": t.DrumStep = Num(q.Value, "tunnelling.drumStep", 0.1f, 2); break;
                                case "drumStepMin": t.DrumStepMin = Num(q.Value, "tunnelling.drumStepMin", 0.05f, 2); break;
                                default: throw new FormatException($"unknown key \"tunnelling.{q.Name}\"");
                            }
                        break;
                    case "slump":
                        foreach (var q in p.Value.EnumerateObject())
                            switch (q.Name)
                            {
                                case "about": break;
                                case "on": t.SlumpOn = q.Value.ValueKind == JsonValueKind.True ? true : q.Value.ValueKind == JsonValueKind.False ? false : throw new FormatException("\"slump.on\" is true or false"); break;
                                case "dirt": t.SlumpDirt = Num(q.Value, "slump.dirt", 10, 89); break;
                                case "sand": t.SlumpSand = Num(q.Value, "slump.sand", 10, 89); break;
                                case "fill": t.SlumpFill = Num(q.Value, "slump.fill", 10, 89); break;
                                case "step": t.SlumpStep = Num(q.Value, "slump.step", 0.25f, 4); break;
                                case "minExcess": t.SlumpMinExcess = Num(q.Value, "slump.minExcess", 0.05f, 4); break;
                                case "minRadius": t.SlumpMinRadius = Num(q.Value, "slump.minRadius", 0.1f, 2); break;
                                case "maxRadius": t.SlumpMaxRadius = Num(q.Value, "slump.maxRadius", 0.1f, 2); break;
                                case "runout": t.SlumpRunout = Num(q.Value, "slump.runout", 0, 64); break;
                                case "follow": t.SlumpFollow = Num(q.Value, "slump.follow", 1, 16); break;
                                case "movesPerStep": t.SlumpMovesPerStep = (int)Num(q.Value, "slump.movesPerStep", 0, 16); break;
                                case "scanPerTick": t.SlumpScanPerTick = (int)Num(q.Value, "slump.scanPerTick", 1, 1024); break;
                                case "passes": t.SlumpPasses = (int)Num(q.Value, "slump.passes", 1, 64); break;
                                default: throw new FormatException($"unknown key \"slump.{q.Name}\"");
                            }
                        if (t.SlumpMinRadius > t.SlumpMaxRadius)
                            throw new FormatException("\"slump.minRadius\" is more than \"slump.maxRadius\"");
                        break;
                    case "boring":
                        foreach (var q in p.Value.EnumerateObject())
                            switch (q.Name)
                            {
                                case "about": break;
                                case "advance": t.BoreAdvance = Num(q.Value, "boring.advance", 0.001f, 10); break;
                                case "step": t.BoreStep = Num(q.Value, "boring.step", 0.25f, 8); break;
                                case "ramSpeed": t.BoreRamSpeed = Num(q.Value, "boring.ramSpeed", 0.05f, 5); break;
                                default: throw new FormatException($"unknown key \"boring.{q.Name}\"");
                            }
                        break;
                    case "plans":
                        foreach (var q in p.Value.EnumerateObject())
                            switch (q.Name)
                            {
                                case "surveyReach": t.SurveyReach = Num(q.Value, "plans.surveyReach", 5, 200); break;
                                case "padDepth": t.PadDepth = Num(q.Value, "plans.padDepth", 0.5f, PitPlanSet.MaxDepth); break;
                                case "pitDepth": t.PitDepth = Num(q.Value, "plans.pitDepth", 0.5f, PitPlanSet.MaxDepth); break;
                                case "benchHeight": t.BenchHeight = Num(q.Value, "plans.benchHeight", 0.5f, 16); break;
                                case "benchWidth": t.BenchWidth = Num(q.Value, "plans.benchWidth", 0.5f, 16); break;
                                case "rampWidth": t.RampWidth = Num(q.Value, "plans.rampWidth", 1, GroundShape.BenchMaxRadius * 2); break;
                                case "benchStrip": t.BenchStrip = Num(q.Value, "plans.benchStrip", 0.5f, GroundShape.BenchMaxRadius * 2); break;
                                case "benchLayer": t.BenchLayer = Num(q.Value, "plans.benchLayer", 0.25f, GroundShape.BenchMaxHeight); break;
                                case "benchSeconds": t.BenchSeconds = Num(q.Value, "plans.benchSeconds", 0.1f, 30); break;
                                default: throw new FormatException($"unknown key \"plans.{q.Name}\"");
                            }
                        break;
                    case "hardness":
                        foreach (var q in p.Value.EnumerateObject())
                            switch (q.Name)
                            {
                                case "loose": t.LooseHardness = Num(q.Value, "hardness.loose", 0.1f, 100); break;
                                case "ore": t.OreHardness = Num(q.Value, "hardness.ore", 0.1f, 100); break;
                                case "layers":
                                    if (q.Value.ValueKind != JsonValueKind.Array || q.Value.GetArrayLength() is 0 or > 16)
                                        throw new FormatException("\"hardness.layers\" lists 1 to 16 factors");
                                    t.Layers = q.Value.EnumerateArray().Select(v => Num(v, "hardness.layers", 0.1f, 10)).ToArray();
                                    break;
                                default: t.Hardness[Kind(q.Name, "hardness")] = Num(q.Value, $"hardness.{q.Name}", 0.1f, 100); break;
                            }
                        break;
                    case "blasting":
                        foreach (var q in p.Value.EnumerateObject())
                            switch (q.Name)
                            {
                                case "rubble": t.RubbleShare = Num(q.Value, "blasting.rubble", 0, 1); break;
                                case "holeRubble": t.HoleRubbleShare = Num(q.Value, "blasting.holeRubble", 0, 1); break;
                                case "minCrater": t.RubbleMinCrater = Num(q.Value, "blasting.minCrater", 0, 60); break;
                                case "holeReach": t.HoleReach = Num(q.Value, "blasting.holeReach", 0.2f, 5); break;
                                case "burden": t.ChargeBurden = Num(q.Value, "blasting.burden", 0.1f, 2); break;
                                default: throw new FormatException($"unknown key \"blasting.{q.Name}\"");
                            }
                        break;
                    case "shaft":
                        foreach (var q in p.Value.EnumerateObject())
                            switch (q.Name)
                            {
                                case "about": break;
                                case "minBit": t.ShaftMinBit = Num(q.Value, "shaft.minBit", 0.5f, 12); break;
                                case "step": t.ShaftStep = Num(q.Value, "shaft.step", 0.25f, GroundBore.MaxLength); break;
                                case "heldDepth": t.ShaftHeldDepth = Num(q.Value, "shaft.heldDepth", 0, 40); break;
                                default: throw new FormatException($"unknown key \"shaft.{q.Name}\"");
                            }
                        break;
                    case "units":
                        foreach (var q in p.Value.EnumerateObject())
                            t.Units[Kind(q.Name, "units")] = Num(q.Value, $"units.{q.Name}", 0.1f, 1000);
                        break;
                    case "ground":
                        foreach (var q in p.Value.EnumerateObject())
                        {
                            if (!Enum.TryParse<TerrainMaterial>(q.Name, true, out var m) || !Enum.IsDefined(m))
                                throw new FormatException($"\"ground\" names \"{q.Name}\", not a terrain material (grass, dirt, rock, sand)");
                            t.Ground[(int)m] = (GroundKind)Kind(q.Value.GetString() ?? "", $"ground.{q.Name}");
                        }
                        break;
                    default: throw new FormatException($"unknown key \"{p.Name}\"");
                }
            return t;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            return new DiggingTable { Problem = ex.Message };
        }
    }

    private static int Kind(string name, string what)
    {
        var i = Array.IndexOf(KindNames, name);
        return i >= 0 ? i : throw new FormatException($"\"{what}\" must be dirt, stone or sand, not \"{name}\"");
    }

    private static float Num(JsonElement e, string what, float min, float max)
    {
        if (e.ValueKind != JsonValueKind.Number || e.GetSingle() < min || e.GetSingle() > max)
            throw new FormatException($"\"{what}\" is a number from {min} to {max}");
        return e.GetSingle();
    }
}
