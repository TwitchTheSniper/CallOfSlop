using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>What a service boost changes (Constructs/Service.json "boosts"; a new stat needs its reader).</summary>
public enum ServiceStat : byte
{
    AirPerPerson, // "air.perPerson": the ship's air a person aboard breathes a minute (GameShipAir.ShipAirTick)
    AirTankRefill, // "air.tankRefill": how fast a working unit refills the tanks from a planet's air
    AirSuitCost, // "air.suitCost": the ship's air a suit takes to fill aboard (lockers, breathing aboard)
}

/// <summary>A box in a service level's part frame, with its zone's number (an updraft's push, a hot pipe's wear a second).</summary>
public readonly record struct ServiceZone(Vector3 Min, Vector3 Max, float Value)
{
    public bool Holds(Vector3 at) => at.X >= Min.X && at.X <= Max.X && at.Y >= Min.Y && at.Y <= Max.Y && at.Z >= Min.Z && at.Z <= Max.Z;
}

/// <summary>A service level: its part, where a shell comes in, its zones and its slots (Constructs/Service.json "levels").</summary>
public sealed class ServiceLevel
{
    public string Name = "", Part = "", SlotPart = "";
    public Vector3 Entry;
    public float Facing; // degrees, 0 towards -z
    public ServiceZone[] Exit = [], Updraft = [], Wash = [], Hot = [];
    public Vector3[] Slots = [];
}

/// <summary>A task on a slot: how long it takes, the Tune it leaves, and what it uses from the shell's pack ("": nothing).</summary>
public sealed class ServiceTask
{
    public float Seconds = 1;
    public int To = 100;
    public string Uses = "";
}

/// <summary>A machine with a service hatch (Constructs/Service.json "machines").</summary>
public sealed class ServiceMachine
{
    public string Part = "";
    public Vector3 Hatch;
    public float Reach = 0.45f;
    public ServiceLevel Level = new();
    public float GrimeHours = 40; // person-hours of breathing from 100 Tune to 0
    public ServiceTask Clean = new(), Replace = new();
    public (ServiceStat Stat, float AtFull)[] Boosts = [];
}

/// <summary>
/// Machine service hatches as data (Constructs/Service.json; docs/sandbox/design/service-hatches.md; Sean, 2026-11-29). A machine
/// with a hatch takes a Service Shell into a level (Game/GameService.cs), and its tasks there raise the machine's Tune: a byte a slot,
/// 0 to 100, kept in two of the hidden ShellWear settings (two slots a setting), which a machine never otherwise has, so it rides saves,
/// blueprints and CBody. Tune only ever adds: <see cref="Boost"/> is exactly 1 at 0 Tune and goes towards the file's "atFull" in line.
/// Nothing may read Tune to make a machine worse than it always was.
/// </summary>
public sealed class ServiceTable
{
    /// <summary>
    /// Can a shell worn by a player go in through this part's hatch? Not a design element's (a design's Life Support Unit: its hatch
    /// point and level are the catalogue part's shape, not the element's), which keeps its Tune and is serviced by the network's shells.
    /// </summary>
    public static bool HatchEnters(ConstructPartDef d) => d.ServiceAs == null;

    public const string Format = "call-of-slop-service/1";
    public const int MaxSlots = 4; // two settings of two bytes
    public const int MaxLevels = 16, MaxMachines = 32;

    public ServiceLevel[] Levels = [];
    public ServiceMachine[] Machines = [];
    public string Problem = "";

    public static string FilePath => Path.Combine(AppFolders.Data, "Constructs", "Service.json");

    private static ServiceTable? _current;

    /// <summary>The table in use (loaded once; it names parts only, so the part loader may ask it).</summary>
    public static ServiceTable Current => _current ??= Load(FilePath);

    public static ServiceTable Load(string path)
    {
        try
        {
            var t = Parse(File.ReadAllText(path));
            t.Problem = "";
            return t;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            var t = new ServiceTable { Problem = $"{Path.GetFileName(path)}: {ex.Message}" };
            Console.WriteLine($"[service] REFUSED {t.Problem}: no machine has a service hatch");
            return t;
        }
    }

    public static ServiceTable Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var fm) || fm.GetString() != Format)
            throw new FormatException($"\"format\" must be \"{Format}\"");
        var t = new ServiceTable();
        var levels = new List<ServiceLevel>();
        foreach (var e in root.GetProperty("levels").EnumerateArray())
        {
            var l = new ServiceLevel
            {
                Name = Str(e, "name"),
                Part = Str(e, "part"),
                Entry = Vec(e.GetProperty("entry"), "entry"),
                Facing = Num(e, "facing", -360, 360),
                SlotPart = Str(e, "slotPart"),
            };
            l.Exit = Zones(e, "exit", l.Name);
            l.Updraft = Zones(e, "updraft", l.Name);
            l.Wash = Zones(e, "wash", l.Name);
            l.Hot = Zones(e, "hot", l.Name);
            if (l.Exit.Length == 0)
                throw new FormatException($"level \"{l.Name}\": no \"exit\": a shell could never leave");
            var slots = new List<Vector3>();
            foreach (var s in e.GetProperty("slots").EnumerateArray())
                slots.Add(Vec(s, $"level \"{l.Name}\" slot"));
            if (slots.Count is 0 or > MaxSlots)
                throw new FormatException($"level \"{l.Name}\": 1 to {MaxSlots} slots");
            l.Slots = [.. slots];
            if (levels.Exists(x => x.Name == l.Name))
                throw new FormatException($"two levels named \"{l.Name}\"");
            levels.Add(l);
        }
        if (levels.Count > MaxLevels)
            throw new FormatException($"at most {MaxLevels} levels");
        t.Levels = [.. levels];
        var machines = new List<ServiceMachine>();
        foreach (var e in root.GetProperty("machines").EnumerateArray())
        {
            var m = new ServiceMachine { Part = Str(e, "part") };
            var level = Str(e, "level");
            m.Level = levels.Find(x => x.Name == level) ?? throw new FormatException($"machine \"{m.Part}\": no level named \"{level}\"");
            m.Hatch = Vec(e.GetProperty("hatch"), $"machine \"{m.Part}\" hatch");
            m.Reach = Num(e, "reach", 0.05f, 3);
            m.GrimeHours = Num(e, "grime", 0.1f, 10000);
            m.Clean = Task(e.GetProperty("clean"), m.Part);
            m.Replace = Task(e.GetProperty("replace"), m.Part);
            var boosts = new List<(ServiceStat, float)>();
            foreach (var b in e.GetProperty("boosts").EnumerateArray())
            {
                var s = Str(b, "stat") switch
                {
                    "air.perPerson" => ServiceStat.AirPerPerson,
                    "air.tankRefill" => ServiceStat.AirTankRefill,
                    "air.suitCost" => ServiceStat.AirSuitCost,
                    var x => throw new FormatException($"machine \"{m.Part}\": unknown stat \"{x}\""),
                };
                var at = Num(b, "atFull", 0.1f, 10);
                // Tune only ever adds: a cost may only fall, a rate only rise.
                if (s is ServiceStat.AirPerPerson or ServiceStat.AirSuitCost ? at > 1 : at < 1)
                    throw new FormatException($"machine \"{m.Part}\": \"{Str(b, "stat")}\" at {at} would make the machine worse when serviced");
                boosts.Add((s, at));
            }
            m.Boosts = [.. boosts];
            if (machines.Exists(x => x.Part == m.Part))
                throw new FormatException($"two machines named \"{m.Part}\"");
            machines.Add(m);
        }
        if (machines.Count > MaxMachines)
            throw new FormatException($"at most {MaxMachines} machines");
        t.Machines = [.. machines];
        return t;
    }

    private static ServiceTask Task(JsonElement e, string machine)
    {
        var k = new ServiceTask { Seconds = Num(e, "seconds", 0.1f, 120), To = (int)Num(e, "to", 1, 100) };
        if (e.TryGetProperty("uses", out var u))
            k.Uses = u.GetString() ?? "";
        return k;
    }

    private static ServiceZone[] Zones(JsonElement e, string key, string level)
    {
        if (!e.TryGetProperty(key, out var a))
            return [];
        var list = new List<ServiceZone>();
        foreach (var z in a.EnumerateArray())
        {
            var min = Vec(z.GetProperty("min"), $"level \"{level}\" {key}");
            var max = Vec(z.GetProperty("max"), $"level \"{level}\" {key}");
            if (min.X >= max.X || min.Y >= max.Y || min.Z >= max.Z)
                throw new FormatException($"level \"{level}\": a \"{key}\" box's min isn't under its max");
            list.Add(new ServiceZone(min, max, z.TryGetProperty("value", out var v) ? v.GetSingle() : 0));
        }
        return [.. list];
    }

    private static string Str(JsonElement e, string key) =>
        e.GetProperty(key).GetString() is { Length: > 0 } s ? s : throw new FormatException($"\"{key}\" is empty");

    private static Vector3 Vec(JsonElement e, string what)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != 3)
            throw new FormatException($"{what}: three numbers");
        var v = new Vector3(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
        if (!float.IsFinite(v.X + v.Y + v.Z) || MathF.Abs(v.X) > 50 || MathF.Abs(v.Y) > 50 || MathF.Abs(v.Z) > 50)
            throw new FormatException($"{what}: within 50 m");
        return v;
    }

    private static float Num(JsonElement e, string key, float min, float max)
    {
        var v = e.GetProperty(key).GetSingle();
        if (!float.IsFinite(v) || v < min || v > max)
            throw new FormatException($"\"{key}\" is {v}, not between {min} and {max}");
        return v;
    }

    // ---- Machines and their Tune ---------------------------------------------------------------------------------------

    /// <summary>The machine a part is, by its name or the part a design element stands for (null: it has no hatch).</summary>
    public ServiceMachine? MachineOf(ConstructPartDef d)
    {
        foreach (var m in Machines)
            if (m.Part == d.Name || m.Part == d.ServiceAs)
                return m;
        return null;
    }

    /// <summary>The level a part is (its "part"), or null.</summary>
    public ServiceLevel? LevelOf(string part)
    {
        foreach (var l in Levels)
            if (l.Part == part)
                return l;
        return null;
    }

    /// <summary>
    /// The level a body is, when its first part is a service level's part (both peers: a pocket is an ordinary body on the wire, and the
    /// draughts and the deck's pull go by its part). No allocation: read by the ride mover every tick of a rider.
    /// </summary>
    public static ServiceLevel? LevelBody(Construct c)
    {
        if (c.PartCount == 0)
            return null;
        var d = c.Parts[0].D;
        if (!ReferenceEquals(d.Group, ServiceGroup) && d.Group != ServiceGroup)
            return null;
        return Current.LevelOf(d.Name);
    }

    public const string ServiceGroup = "Service"; // the service levels' parts' "group" (the part kit's service_kit)

    /// <summary>Is this part one of a service level's (the level, a slot's part standing in one)? F on it is a level's (SandboxAim).</summary>
    public static bool InLevel(Construct c) => LevelBody(c) != null || c.PartCount == 1 && c.Anchored && Current.IsSlotPart(c.Parts[0].D);

    private bool IsSlotPart(ConstructPartDef d)
    {
        foreach (var l in Levels)
            if (l.SlotPart == d.Name)
                return true;
        return false;
    }

    /// <summary>
    /// The draught at a rider's feet in a level (its frame: the level part stands at the body's first part, unturned): the speed it
    /// lifts at, or 0. Both peers step it the same (ConstructRide.Step).
    /// </summary>
    public static float Draught(Construct c, ServiceLevel l, Vector3 bodyLocal)
    {
        var at = bodyLocal - c.Parts[0].Pos;
        foreach (var z in l.Updraft)
            if (z.Holds(at))
                return z.Value;
        return 0;
    }

    /// <summary>Has this part a service hatch (it keeps a Tune)? Asked while parts load (ConstructConfig's gate).</summary>
    public static bool Serviced(ConstructPartDef d) => !d.ShellBody && d.ShellPod == null && Current.MachineOf(d) != null;

    private static readonly CfgKey[] TuneKeys = [CfgKey.ShellWear0, CfgKey.ShellWear1];

    /// <summary>A machine with a hatch has these (ConstructConfig.Parse): its slots' Tune, two a setting, hidden.</summary>
    public static void AddSettings(ConstructPartDef d, List<CConfigDef> list)
    {
        if (!Serviced(d))
            return;
        foreach (var k in TuneKeys)
            if (!list.Exists(e => e.Id == k))
                list.Add(new CConfigDef { Key = ConstructConfig.KeyName(k), Id = k, Type = CfgType.Mask, Hidden = true, Label = "Service tune", Group = "Service", Tooltip = "Not on the panel: a Service Shell's work inside the machine sets it." });
    }

    /// <summary>Slot <paramref name="slot"/>'s Tune on a machine part, 0 to 100 (0 for a part with none).</summary>
    public static int TuneAt(in CPart p, ConstructPartDef d, int slot)
    {
        if ((uint)slot >= MaxSlots)
            return 0;
        var v = (int)ConstructConfig.Get(p, d, TuneKeys[slot >> 1], 0);
        return Math.Min(100, (slot & 1) == 0 ? v & 0xFF : v >> 8 & 0xFF);
    }

    /// <summary>...and written.</summary>
    public static void PutTune(ref CPart p, ConstructPartDef d, int slot, int tune)
    {
        if ((uint)slot >= MaxSlots)
            return;
        var k = TuneKeys[slot >> 1];
        var v = (int)ConstructConfig.Get(p, d, k, 0);
        var b = Math.Clamp(tune, 0, 100);
        v = (slot & 1) == 0 ? (v & 0xFF00) | b : (v & 0xFF) | b << 8;
        ConstructConfig.Put(ref p, d, k, v);
    }

    /// <summary>The machine's Tune, 0 to 100: its slots' mean (0: as it always was).</summary>
    public static float Tune(in CPart p, ConstructPartDef d, ServiceMachine m)
    {
        var n = m.Level.Slots.Length;
        var sum = 0;
        for (var s = 0; s < n; s++)
            sum += TuneAt(p, d, s);
        return n > 0 ? sum / (float)n : 0;
    }

    /// <summary>Takes <paramref name="points"/> of Tune off a machine, from its most tuned slot each time (grime from use).</summary>
    public static void Grime(ref CPart p, ConstructPartDef d, ServiceMachine m, int points)
    {
        for (var k = 0; k < points; k++)
        {
            int best = -1, bestTune = 0;
            for (var s = 0; s < m.Level.Slots.Length; s++)
                if (TuneAt(p, d, s) is var t && t > bestTune)
                    (best, bestTune) = (s, t);
            if (best < 0)
                return;
            PutTune(ref p, d, best, bestTune - 1);
        }
    }

    /// <summary>What a machine's stat is times at Tune <paramref name="tune"/>: 1 at 0, its "atFull" at 100, in line between.</summary>
    public static float BoostAt(ServiceMachine m, ServiceStat stat, float tune)
    {
        foreach (var (s, at) in m.Boosts)
            if (s == stat)
                return 1 + (at - 1) * Math.Clamp(tune / 100f, 0, 1);
        return 1;
    }

    /// <summary>
    /// A body's stat from its serviced machines (its best-tuned working Life Support Unit for the air stats): exactly 1 when none is
    /// tuned. Walks the body's air parts only (a handful), so it may be asked once a second a body.
    /// </summary>
    public static float Boost(Construct c, ServiceStat stat)
    {
        var t = Current;
        if (t.Machines.Length == 0)
            return 1;
        var best = 1f;
        var lower = stat is ServiceStat.AirPerPerson or ServiceStat.AirSuitCost;
        foreach (var i in c.AirIdx)
        {
            if (i >= c.PartCount || c.Parts[i].Broken)
                continue;
            var d = c.Parts[i].D;
            if (d.Air != AirPart.Unit || t.MachineOf(d) is not { } m)
                continue;
            var b = BoostAt(m, stat, Tune(c.Parts[i], d, m));
            best = lower ? MathF.Min(best, b) : MathF.Max(best, b);
        }
        return best;
    }
}
