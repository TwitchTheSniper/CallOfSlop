using System.Text.Json;

namespace CallOfSlop;

/// <summary>One of a crew member's six stats (Crew/People.json "stats", in this order).</summary>
public enum CrewStat : byte { Helm, Gunnery, Engineering, Ordnance, Medical, Boarding }

/// <summary>A trait a person can have (Crew/People.json "traits").</summary>
public sealed class CrewTrait
{
    public string Name = "", About = "";
    public string[] Kinds = []; // the faction kinds it comes with (empty: any)
    public readonly sbyte[] Stats = new sbyte[CrewPeople.StatCount];
    public float Food = 1, MoodDay, Loyalty = 1, FightMood = 1;
    public float UnderFire = 1, SuitUp = 1; // how much being shot at shakes their aim, and how long they take to get into a suit (times; 1: as anyone)
    public int Share;
}

/// <summary>What a faction kind's people are like (Crew/People.json "kinds", by kind name).</summary>
public sealed class CrewKindPeople
{
    public readonly sbyte[] Lean = new sbyte[CrewPeople.StatCount];
    public int MinStanding, Share;
    public float Loyalty = 1, QuitMood = 0.25f, Signing = 1;
    public bool SuitForBattle; // its crews put their suits on when they go into a fight in vacuum (drilled navies do)
    public string About = "";
}

public sealed record CrewRank(string Name, int Xp, int Bonus, int Share, float Signing);

/// <summary>
/// Who crew members are (docs/sandbox/crew.md; Crew/People.json, "call-of-slop-crew-people/1"): names by the kind they come from, their stats,
/// traits and rank, and the upkeep a hand costs (Karl, 2026-11-29: upkeep plus shares). Everything about a person but what changes with
/// service (experience, morale, loyalty) is made from their seed, kind and skill, so the host and every client make the same person from a
/// few bytes. A bad file is refused with a reason: members are then called "Crew" and every stat is their skill's.
/// </summary>
public static class CrewPeople
{
    public const string Format = "call-of-slop-crew-people/1";
    public const int StatCount = 6, MaxTraits = 2;
    public static readonly string[] StatNames = ["Helm", "Gunnery", "Engineering", "Ordnance", "Medical", "Boarding"];

    public sealed class Table
    {
        public (string[] Kinds, string[] First, string[] Last)[] Pools = [];
        public readonly Dictionary<string, CrewKindPeople> Kinds = new(StringComparer.OrdinalIgnoreCase);
        public CrewTrait[] Traits = [];
        public CrewRank[] Ranks = [new("Green", 0, 0, 1, 1)];
        public float DayMinutes = 20;
        public string FoodMat = "produce", WaterMat = "water";
        public int SuitsPerLocker = 4;
        public float DonSeconds = 15, SuitOffSeconds = 60;
        public int FoodUnits = 4, WaterUnits = 3, BerthsPerBunk = 2, ShareCap = 50, XpDay = 10, XpFight = 25, XpTake = 15, DryDays = 3, HallMin = 3, HallMax = 6;
        public float MoodFed = 0.03f, MoodHungry = -0.12f, MoodThirsty = -0.18f, MoodNoBerth = -0.06f, MoodDry = -0.04f, MoodPaid = 0.08f, MoodFight = -0.05f, MoodWin = 0.06f, MoodShipmateLost = -0.1f, LoyaltyDay = 0.01f;
    }

    private static Table? _t;
    public static Table T => _t ??= Load(Path.Combine(AppFolders.Data, "Crew", "People.json"));

    /// <summary>A day of crew upkeep, in ticks.</summary>
    public static long DayTicks => Math.Max(1, (long)(T.DayMinutes * 60 * World.TickRate));

    // ---- Names -------------------------------------------------------------------------------------------------------------------------

    /// <summary>The names list for a faction kind (0: the common one).</summary>
    public static int PoolOf(string? kindName)
    {
        if (kindName == null)
            return 0;
        var pools = T.Pools;
        for (var i = 1; i < pools.Length; i++)
            foreach (var k in pools[i].Kinds)
                if (string.Equals(k, kindName, StringComparison.OrdinalIgnoreCase))
                    return i;
        return 0;
    }

    /// <summary>A new name number from a kind's list: its pool in the top four bits.</summary>
    public static ushort NameFor(int pool, uint seed) => (ushort)(((pool & 15) << 12) | (int)(Mix(seed) & 0xFFF));

    /// <summary>"First Last" for a name number.</summary>
    public static string NameOf(ushort number)
    {
        var pools = T.Pools;
        if (pools.Length == 0)
            return "Crew";
        var p = number >> 12;
        if (p >= pools.Length)
            p %= pools.Length;
        var (_, first, last) = pools[p];
        if (first.Length == 0 || last.Length == 0)
            return "Crew";
        var low = (uint)(number & 0xFFF);
        return $"{first[low % first.Length]} {last[(low / (uint)first.Length + low * 7) % (uint)last.Length]}";
    }

    // ---- A person ----------------------------------------------------------------------------------------------------------------------

    public static CrewKindPeople? KindPeople(byte power) => CrewPowers.KindOf(power) is { } k && T.Kinds.TryGetValue(k.Name, out var kp) ? kp : null;

    public static int RankOf(int xp)
    {
        var r = 0;
        for (var i = 0; i < T.Ranks.Length; i++)
            if (xp >= T.Ranks[i].Xp)
                r = i;
        return r;
    }

    /// <summary>A person's traits (up to two, as indexes into the table's; -1: none), from their seed and the kind they come from.</summary>
    public static (int A, int B) TraitsOf(ushort seed, byte power)
    {
        var traits = T.Traits;
        if (traits.Length == 0)
            return (-1, -1);
        var kind = CrewPowers.KindOf(power)?.Name ?? "";
        var h = Mix(seed * 2654435761u + 17);
        var a = Pick(traits, kind, h);
        var b = (h >> 20) % 100 < 35 ? Pick(traits, kind, Mix(h)) : -1; // (about a third have a second)
        return (a, b == a ? -1 : b);
    }

    private static int Pick(CrewTrait[] traits, string kind, uint h)
    {
        for (var tries = 0; tries < 8; tries++, h = Mix(h))
        {
            var i = (int)(h % (uint)traits.Length);
            if (traits[i].Kinds.Length == 0 || HasKind(traits[i].Kinds, kind))
                return i;
        }
        return -1;
    }

    private static bool HasKind(string[] kinds, string kind)
    {
        foreach (var k in kinds) // (no lambda: a stat is read on a tick, CrewWorld.StatOf)
            if (string.Equals(k, kind, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>One stat (5-99): the skill's base, a spread of the seed's, the kind's lean, the rank's bonus and the traits'.</summary>
    public static int Stat(CrewStat stat, ushort seed, byte power, byte skill, int xp)
    {
        var i = (int)stat;
        var v = 20 + skill * 45 / 255 + (int)(Mix(seed * 31u + (uint)i * 977u) % 25) - 12;
        if (KindPeople(power) is { } kp)
            v += kp.Lean[i];
        v += T.Ranks[RankOf(xp)].Bonus;
        var (a, b) = TraitsOf(seed, power);
        if (a >= 0)
            v += T.Traits[a].Stats[i];
        if (b >= 0)
            v += T.Traits[b].Stats[i];
        return Math.Clamp(v, 5, 99);
    }

    /// <summary>A stat as a factor on a job's time: 50 is 1, 99 about 0.6, 5 about 1.4.</summary>
    public static float TimeFactor(int stat) => 1.4f - stat * 0.008f;

    // ---- What the stats do in a fight (docs/sandbox/crew.md "What the stats do") ------------------------------------------------------

    /// <summary>
    /// A gunner's (or for the helm's fixed guns, the pilot's) aim error, degrees (one sigma of a slow wander off the true lead): 50 is about
    /// 0.6 (6 m at 600 m), 99 a thirtieth of a degree, 5 over a degree.
    /// </summary>
    public static float AimErrorDeg(int stat) => 0.03f + (99 - Math.Clamp(stat, 5, 99)) * 0.012f;

    /// <summary>How far off a gunner judges a target's lead (a share of it, one sigma): 50 about 15%, 99 none.</summary>
    public static float LeadError(int stat) => (99 - Math.Clamp(stat, 5, 99)) * 0.003f;

    /// <summary>A pilot's reaction lag, seconds: how old the picture is that they fly by (70 and up: none; 50 about 0.12 s; 5 about 0.4 s).</summary>
    public static float HelmLag(int helm) => Math.Max(0, 70 - helm) * 0.006f;

    /// <summary>The stat a station's work goes by (Command, Comms, the work stations and the couches: none, -1).</summary>
    public static int StatFor(CrewStationKind k) => k switch
    {
        CrewStationKind.Helm or CrewStationKind.Nav => (int)CrewStat.Helm,
        CrewStationKind.Gun or CrewStationKind.Spot or CrewStationKind.Sensors => (int)CrewStat.Gunnery,
        CrewStationKind.Works or CrewStationKind.Damage => (int)CrewStat.Engineering,
        CrewStationKind.Magazine => (int)CrewStat.Ordnance,
        _ => -1,
    };

    /// <summary>Their traits' product of one of the "times" fields (<see cref="CrewTrait.UnderFire"/>, <see cref="CrewTrait.SuitUp"/>).</summary>
    public static float TraitTimes(ushort seed, byte power, bool underFire)
    {
        var f = 1f;
        var (a, b) = TraitsOf(seed, power);
        if (a >= 0)
            f *= underFire ? T.Traits[a].UnderFire : T.Traits[a].SuitUp;
        if (b >= 0)
            f *= underFire ? T.Traits[b].UnderFire : T.Traits[b].SuitUp;
        return f;
    }

    /// <summary>The share of the take (percent) a person asks: their rank's, their kind's and their traits'.</summary>
    public static int ShareOf(ushort seed, byte power, int xp)
    {
        var s = T.Ranks[RankOf(xp)].Share + (KindPeople(power)?.Share ?? 0);
        var (a, b) = TraitsOf(seed, power);
        if (a >= 0)
            s += T.Traits[a].Share;
        if (b >= 0)
            s += T.Traits[b].Share;
        return Math.Clamp(s, 0, 20);
    }

    /// <summary>What a person eats a day (units of the food material), by their traits.</summary>
    public static int FoodOf(ushort seed, byte power)
    {
        var f = 1f;
        var (a, b) = TraitsOf(seed, power);
        if (a >= 0)
            f *= T.Traits[a].Food;
        if (b >= 0)
            f *= T.Traits[b].Food;
        return Math.Max(1, (int)MathF.Round(T.FoodUnits * f));
    }

    /// <summary>How fast loyalty grows, how much a fight shakes them and their own daily drift: kind and traits together.</summary>
    public static (float Loyalty, float Fight, float Drift) TempersOf(ushort seed, byte power)
    {
        var kp = KindPeople(power);
        float loyal = kp?.Loyalty ?? 1, fight = 1, drift = 0;
        var (a, b) = TraitsOf(seed, power);
        foreach (var t in (ReadOnlySpan<int>)[a, b])
            if (t >= 0)
            {
                loyal *= T.Traits[t].Loyalty;
                fight *= T.Traits[t].FightMood;
                drift += T.Traits[t].MoodDay;
            }
        return (loyal, fight, drift);
    }

    /// <summary>The signing a person asks (tab or goods), from their kind's hire cost, rank and kind.</summary>
    public static int SigningOf(byte power, int xp)
    {
        var cost = CrewPowers.KindOf(power)?.HireCost ?? 0;
        return (int)MathF.Round(cost * T.Ranks[RankOf(xp)].Signing * (KindPeople(power)?.Signing ?? 1));
    }

    public static uint Mix(uint h)
    {
        h ^= h >> 16;
        h *= 0x85ebca6bu;
        h ^= h >> 13;
        h *= 0xc2b2ae35u;
        h ^= h >> 16;
        return h;
    }

    // ---- The file ----------------------------------------------------------------------------------------------------------------------

    public static Table Load(string path)
    {
        var t = new Table();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (!root.TryGetProperty("format", out var f) || f.GetString() != Format)
                throw new InvalidDataException($"its format isn't \"{Format}\"");
            var pools = new List<(string[], string[], string[])>();
            if (root.TryGetProperty("pools", out var pl) && pl.ValueKind == JsonValueKind.Array)
                foreach (var p in pl.EnumerateArray())
                {
                    if (pools.Count == 16)
                    {
                        Console.WriteLine($"[crew] REFUSED a names list in {path}: at most 16");
                        break;
                    }
                    pools.Add((Strings(p, "kinds", path, 24), Strings(p, "first", path, 12), Strings(p, "last", path, 14)));
                }
            if (pools.Count == 0)
                throw new InvalidDataException("it has no \"pools\" of names");
            t.Pools = [.. pools];
            if (root.TryGetProperty("kinds", out var ks) && ks.ValueKind == JsonValueKind.Object)
                foreach (var k in ks.EnumerateObject())
                {
                    var kp = new CrewKindPeople
                    {
                        MinStanding = (int)Num(k.Value, "minStanding", 0, -100, 100),
                        Share = (int)Num(k.Value, "share", 0, -10, 10),
                        Loyalty = Num(k.Value, "loyalty", 1, 0.1f, 5),
                        QuitMood = Num(k.Value, "quitMood", 0.25f, 0, 0.9f),
                        Signing = Num(k.Value, "signing", 1, 0, 10),
                        SuitForBattle = k.Value.TryGetProperty("suitForBattle", out var sb) && sb.ValueKind == JsonValueKind.True,
                        About = k.Value.TryGetProperty("about", out var ab) ? ab.GetString() ?? "" : "",
                    };
                    StatsOf(k.Value, "lean", kp.Lean, path);
                    t.Kinds[k.Name] = kp;
                }
            var traits = new List<CrewTrait>();
            if (root.TryGetProperty("traits", out var ts) && ts.ValueKind == JsonValueKind.Array)
                foreach (var e in ts.EnumerateArray())
                {
                    var name = e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (name.Length is 0 or > 24 || !name.All(ch => ch is >= ' ' and <= '~'))
                    {
                        Console.WriteLine($"[crew] REFUSED a trait in {path}: its name is empty, over 24 letters or not ASCII");
                        continue;
                    }
                    var tr = new CrewTrait
                    {
                        Name = name,
                        About = e.TryGetProperty("about", out var ab) ? ab.GetString() ?? "" : "",
                        Kinds = Strings(e, "kinds", path, 24),
                        Food = Num(e, "food", 1, 0.2f, 3),
                        MoodDay = Num(e, "moodDay", 0, -0.2f, 0.2f),
                        Loyalty = Num(e, "loyalty", 1, 0.1f, 5),
                        FightMood = Num(e, "fightMood", 1, 0, 5),
                        UnderFire = Num(e, "underFire", 1, 0, 3),
                        SuitUp = Num(e, "suitUp", 1, 0.2f, 3),
                        Share = (int)Num(e, "share", 0, -10, 10),
                    };
                    StatsOf(e, "stats", tr.Stats, path);
                    traits.Add(tr);
                }
            t.Traits = [.. traits];
            var ranks = new List<CrewRank>();
            if (root.TryGetProperty("ranks", out var rs) && rs.ValueKind == JsonValueKind.Array)
                foreach (var e in rs.EnumerateArray())
                {
                    var name = e.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    var xp = (int)Num(e, "xp", 0, 0, 60000);
                    if (name.Length is 0 or > 16 || ranks.Count > 0 && xp <= ranks[^1].Xp || ranks.Count == 0 && xp != 0)
                    {
                        Console.WriteLine($"[crew] REFUSED rank \"{name}\" in {path}: a name of 1-16 letters, the first at 0 xp and each above the last");
                        continue;
                    }
                    ranks.Add(new CrewRank(name, xp, (int)Num(e, "bonus", 0, 0, 50), (int)Num(e, "share", 1, 0, 20), Num(e, "signing", 1, 0, 20)));
                }
            if (ranks.Count > 0)
                t.Ranks = [.. ranks];
            if (root.TryGetProperty("upkeep", out var u) && u.ValueKind == JsonValueKind.Object)
            {
                t.DayMinutes = Num(u, "dayMinutes", 20, 1, 600);
                if (u.TryGetProperty("food", out var fo))
                    (t.FoodMat, t.FoodUnits) = (fo.TryGetProperty("material", out var m) ? m.GetString() ?? "produce" : "produce", (int)Num(fo, "units", 4, 0, 1000));
                if (u.TryGetProperty("water", out var wa))
                    (t.WaterMat, t.WaterUnits) = (wa.TryGetProperty("material", out var m) ? m.GetString() ?? "water" : "water", (int)Num(wa, "units", 3, 0, 1000));
                t.BerthsPerBunk = (int)Num(u, "berthsPerBunk", 2, 1, 8);
                t.ShareCap = (int)Num(u, "shareCap", 50, 0, 90);
                t.XpDay = (int)Num(u, "xpDay", 10, 0, 1000);
                t.XpFight = (int)Num(u, "xpFight", 25, 0, 1000);
                t.XpTake = (int)Num(u, "xpTake", 15, 0, 1000);
                t.DryDays = (int)Num(u, "dryDays", 3, 1, 100);
                t.MoodFed = Num(u, "moodFed", 0.03f, -1, 1);
                t.MoodHungry = Num(u, "moodHungry", -0.12f, -1, 1);
                t.MoodThirsty = Num(u, "moodThirsty", -0.18f, -1, 1);
                t.MoodNoBerth = Num(u, "moodNoBerth", -0.06f, -1, 1);
                t.MoodDry = Num(u, "moodDry", -0.04f, -1, 1);
                t.MoodPaid = Num(u, "moodPaid", 0.08f, -1, 1);
                t.MoodFight = Num(u, "moodFight", -0.05f, -1, 1);
                t.MoodWin = Num(u, "moodWin", 0.06f, -1, 1);
                t.MoodShipmateLost = Num(u, "moodShipmateLost", -0.1f, -1, 1);
                t.LoyaltyDay = Num(u, "loyaltyDay", 0.01f, 0, 1);
                if (u.TryGetProperty("suits", out var su))
                {
                    t.SuitsPerLocker = (int)Num(su, "perLocker", 4, 1, 16);
                    t.DonSeconds = Num(su, "donSeconds", 15, 1, 120);
                    t.SuitOffSeconds = Num(su, "offAfter", 60, 5, 600);
                }
                if (u.TryGetProperty("hall", out var ha))
                {
                    t.HallMin = (int)Num(ha, "min", 3, 0, 12);
                    t.HallMax = Math.Max(t.HallMin, (int)Num(ha, "max", 6, 0, 12));
                }
            }
            return t;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        {
            Console.WriteLine($"[crew] REFUSED {path}: {ex.Message}; crew are called \"Crew\" and have only their skill");
            return new Table();
        }
    }

    private static string[] Strings(JsonElement e, string key, string path, int max)
    {
        if (!e.TryGetProperty(key, out var list) || list.ValueKind != JsonValueKind.Array)
            return [];
        var outp = new List<string>();
        foreach (var s in list.EnumerateArray())
            if (s.GetString() is { Length: > 0 } v && v.Length <= max && v.All(ch => ch is >= ' ' and <= '~'))
                outp.Add(v);
            else
                Console.WriteLine($"[crew] REFUSED a \"{key}\" entry in {path}: empty, over {max} letters or not ASCII");
        return [.. outp];
    }

    private static void StatsOf(JsonElement e, string key, sbyte[] into, string path)
    {
        if (!e.TryGetProperty(key, out var o) || o.ValueKind != JsonValueKind.Object)
            return;
        foreach (var s in o.EnumerateObject())
        {
            var i = Array.FindIndex(StatNames, n => string.Equals(n, s.Name, StringComparison.OrdinalIgnoreCase));
            if (i < 0 || s.Value.ValueKind != JsonValueKind.Number)
            {
                Console.WriteLine($"[crew] REFUSED stat \"{s.Name}\" in {path}: not one of {string.Join(", ", StatNames)}, or not a number");
                continue;
            }
            into[i] = (sbyte)Math.Clamp(s.Value.GetInt32(), -40, 40);
        }
    }

    private static float Num(JsonElement e, string key, float def, float min, float max)
        => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? Math.Clamp(v.GetSingle(), min, max) : def;
}
