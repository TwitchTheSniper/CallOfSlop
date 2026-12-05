using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// Machine noise (survival start brief C, Sean 2026-12-05: "a base is attacked because it is loud; a silent base is left
/// alone"): each kind of running machine makes a number of noise (Constructs/Noise.json). A body's noise now is the sum of its
/// running machines'; the wilds (GameSandboxNoise.cs) keep a level per standing body that follows it and fades over the
/// table's seconds once they stop, and send zombies at loud sites. Both peers read a body's noise now the same way (a machine's
/// working state is on the wire), so the look line and the Planner Console's bar need nothing more sent.
/// </summary>
public sealed class NoiseTable
{
    public const int MaxKinds = 32;

    public readonly Dictionary<string, float> Kinds = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, float> Parts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Seconds a level takes to fade once the machines stop; how far (m) it carries; its scale after dark.</summary>
    public float Fade = 60, Carry = 250, Night = 1.5f;

    /// <summary>The level a site must reach to send waves and count as noise for people in it.</summary>
    public float Threshold = 0.5f;

    /// <summary>The level at which people in it also count as making noise (their biome row's "noise" surge): above a lone genset's.</summary>
    public float SurgeAt = 3;

    /// <summary>Seconds between waves at level 1 (shorter as it rises), bounded; zombies a wave per level, at most.</summary>
    public float WaveEvery = 240, MinEvery = 30, MaxEvery = 300, WaveSize = 2;

    public int MaxWave = 120;

    public string Problem = "";

    public static string FilePath => Path.Combine(AppFolders.Data, "Constructs", "Noise.json");

    private static NoiseTable? _current;

    /// <summary>The table in use (loaded once; the built-in one when the file is missing or refused).</summary>
    public static NoiseTable Current => _current ??= Load(FilePath);

    /// <summary>Sets the table in use (a check; null: load the file again).</summary>
    public static void Use(NoiseTable? t) => _current = t;

    /// <summary>The built-in numbers (the file's own, should it go missing).</summary>
    public static NoiseTable Builtin()
    {
        var t = new NoiseTable();
        foreach (var (k, v) in new[] { ("genset", 1f), ("generator", 2f), ("press", 2f), ("extruder", 2f), ("panelFormer", 2f), ("laserCutter", 2f), ("bakeOven", 2f), ("assembler", 1f), ("recycler", 3f), ("refiner", 3f), ("smelter", 4f), ("foundry", 4f), ("drill", 4f), ("gatherer", 3f), ("digger", 4f) })
            t.Kinds[k] = v;
        return t;
    }

    /// <summary>Reads the file (a missing or bad one: the built-in table, with why, logged).</summary>
    public static NoiseTable Load(string path)
    {
        if (!File.Exists(path))
            return Builtin();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var t = new NoiseTable();
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                float Num(float lo, float hi)
                {
                    if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetSingle(out var v) || !float.IsFinite(v) || v < lo || v > hi)
                        throw new InvalidDataException($"\"{p.Name}\" must be a number from {lo} to {hi}");
                    return v;
                }
                switch (p.Name)
                {
                    case "_comment":
                        break;
                    case "kinds":
                    case "parts":
                        if (p.Value.ValueKind != JsonValueKind.Object)
                            throw new InvalidDataException($"\"{p.Name}\" must be an object of numbers");
                        var into = p.Name == "kinds" ? t.Kinds : t.Parts;
                        foreach (var k in p.Value.EnumerateObject())
                        {
                            if (k.Value.ValueKind != JsonValueKind.Number || !k.Value.TryGetSingle(out var v) || v < 0 || v > 100)
                                throw new InvalidDataException($"\"{p.Name}\".\"{k.Name}\" must be a number from 0 to 100");
                            if (into.Count >= MaxKinds * 8)
                                throw new InvalidDataException($"\"{p.Name}\" holds too many entries");
                            into[k.Name] = v;
                        }
                        if (p.Name == "kinds" && into.Count > MaxKinds)
                            throw new InvalidDataException($"\"kinds\" holds more than {MaxKinds} kinds");
                        break;
                    case "fade": t.Fade = Num(1, 3600); break;
                    case "carry": t.Carry = Num(10, 5000); break;
                    case "night": t.Night = Num(0, 10); break;
                    case "threshold": t.Threshold = Num(0, 100); break;
                    case "surgeAt": t.SurgeAt = Num(0, 1000); break;
                    case "waveEvery": t.WaveEvery = Num(1, 36000); break;
                    case "minEvery": t.MinEvery = Num(1, 3600); break;
                    case "maxEvery": t.MaxEvery = Num(1, 36000); break;
                    case "waveSize": t.WaveSize = Num(0, 100); break;
                    case "maxWave": t.MaxWave = (int)Num(0, 2000); break;
                    default:
                        throw new InvalidDataException($"unknown key \"{p.Name}\" (kinds, parts, fade, carry, night, threshold, surgeAt, waveEvery, minEvery, maxEvery, waveSize, maxWave)");
                }
            }
            if (t.MinEvery > t.MaxEvery)
                throw new InvalidDataException("minEvery is over maxEvery");
            return t;
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or IOException)
        {
            var b = Builtin();
            b.Problem = $"{Path.GetFileName(path)}: {e.Message}";
            Console.WriteLine($"[noise] REFUSED {b.Problem}: the built-in numbers are used");
            return b;
        }
    }

    /// <summary>The noise a part makes while it runs (0: none): its own name's entry, else its kind's.</summary>
    public float Of(ConstructPartDef d)
    {
        if (Parts.Count > 0 && Parts.TryGetValue(d.Name, out var own))
            return own;
        return KindOf(d) is { } k ? Kinds.GetValueOrDefault(k) : 0f;
    }

    /// <summary>A machine part's noise kind (null: it makes none).</summary>
    public static string? KindOf(ConstructPartDef d)
    {
        if (d.Drill == DrillPiece.Head || d.GatherRotary)
            return "drill";
        if (d.IsGatherer)
            return "gatherer";
        if (ConstructCutters.HasBin(d.Trench))
            return "digger";
        if (d.IsRefiner)
            return d.Name.Contains("Foundry", StringComparison.OrdinalIgnoreCase) ? "foundry"
                : d.Name.Contains("Smelter", StringComparison.OrdinalIgnoreCase) ? "smelter" : "refiner";
        if (d.IsPress || d.IsLathe)
            return "press";
        if (d.IsLaserCutter)
            return "laserCutter";
        if (d.IsPanelFormer)
            return "panelFormer";
        if (d.IsExtruder)
            return "extruder";
        if (d.IsBakeOven)
            return "bakeOven";
        if (d.IsAssembler)
            return "assembler";
        if (d.IsRecycler)
            return "recycler";
        if (d.PlantCylinders > 0 && d.PlantShaft <= 0)
            return "generator"; // (a fuel plant heard as an engine; an engine genset's head counts by its engine: "genset")
        return null;
    }
}

/// <summary>A body's noisy parts, kept on the body per part count (both peers).</summary>
public sealed partial class Construct
{
    internal int NoisePartsAt = -1, NoiseStamp = -1;
    internal int[] NoiseIdx = [];
    internal float[] NoiseVal = [];
    internal int NoiseN;
    internal NoiseTable? NoiseOf;

    /// <summary>Server: the wilds' noise level at this body (it follows the noise now and fades: GameSandboxNoise.cs), and when its next wave comes.</summary>
    public float NoiseLevel;

    internal double NoiseWaveAt;

    /// <summary>Client: the level shown (eased the same way, for the Planner Console's bar).</summary>
    internal float NoiseShown;
}

public static class MachineNoise
{
    /// <summary>The noise a body's running machines make now (both peers; allocates only when its part count changed).</summary>
    public static float Now(ConstructWorld world, Construct c, double now)
    {
        var t = NoiseTable.Current;
        Ensure(c, t);
        var sum = 0f;
        for (var k = 0; k < c.NoiseN; k++)
        {
            var i = c.NoiseIdx[k];
            if (i < c.PartCount && Running(world, c, i, now))
                sum += c.NoiseVal[k];
        }
        if (c.GenHeads > 0 && c.EngineRunning && c.Gen is GenState.Running or GenState.Overloaded or GenState.Starting)
            sum += t.Kinds.GetValueOrDefault("genset"); // (an engine generator set: its engine runs)
        return sum;
    }

    /// <summary>Is a noisy part at work now (a production machine at work, a fuel plant giving power).</summary>
    public static bool Running(ConstructWorld world, Construct c, int i, double now)
    {
        ref var p = ref c.Parts[i];
        if (p.Broken)
            return false;
        var d = c.DefOf(i);
        if (d.PlantCylinders > 0)
            return ConstructRender.PlantGives(c, i);
        return world.StoreOf(c, i) is { } st && ProductionLines.Working(world, c, i, st, now);
    }

    /// <summary>The noise part <paramref name="i"/> makes while running (0: none).</summary>
    public static float PartNoise(Construct c, int i) => i >= 0 && i < c.PartCount ? NoiseTable.Current.Of(c.DefOf(i)) : 0f;

    /// <summary>A word for a level (the look line, the console).</summary>
    public static string Word(float level) => level <= 0.05f ? "silent" : level < 1.5f ? "quiet" : level < 4f ? "loud" : level < 10f ? "very loud" : "deafening";

    /// <summary>The body's noisy parts, listed again when its parts or the table changed (by rebuild stamp and part count, as the lifters' scan).</summary>
    public static void Ensure(Construct c, NoiseTable t)
    {
        if (c.NoisePartsAt != c.PartCount || c.NoiseStamp != c.RebuildStamp || !ReferenceEquals(c.NoiseOf, t))
            Index(c, t);
    }

    /// <summary>Has the body any part that makes noise (a vehicle's digging pieces, a loose machine)? Kept per part list.</summary>
    public static bool Noisy(Construct c)
    {
        Ensure(c, NoiseTable.Current);
        return c.NoiseN > 0;
    }

    private static void Index(Construct c, NoiseTable t)
    {
        c.NoisePartsAt = c.PartCount;
        c.NoiseStamp = c.RebuildStamp;
        c.NoiseOf = t;
        var n = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (t.Of(c.DefOf(i)) > 0)
                n++;
        if (c.NoiseIdx.Length < n)
        {
            c.NoiseIdx = new int[n];
            c.NoiseVal = new float[n];
        }
        c.NoiseN = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (t.Of(c.DefOf(i)) is var v && v > 0)
            {
                c.NoiseIdx[c.NoiseN] = i;
                c.NoiseVal[c.NoiseN++] = v;
            }
    }

    /// <summary>A level eased towards the noise now: up within a few seconds, down over the table's fade (dt seconds).</summary>
    public static float Ease(float level, float now, float dt, NoiseTable t)
    {
        if (now >= level)
            return level + (now - level) * MathF.Min(1f, dt / 3f);
        return MathF.Max(now, level - MathF.Max(level, 1f) * dt / t.Fade);
    }
}
