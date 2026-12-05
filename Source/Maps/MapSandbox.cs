using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>A construct a sandbox map starts with: a blueprint (Constructs/Blueprints) standing at a point, facing a way.</summary>
public sealed class SandboxSpawn
{
    public string Blueprint = "";
    public float X, Z, Yaw; // yaw in degrees in the file, radians here
}

/// <summary>A loose part lying on a sandbox map at the start.</summary>
public sealed class SandboxLoose
{
    public string Part = "";
    public float X, Z, Yaw;
}

/// <summary>
/// A map's "sandbox" section (the Sandbox mode, docs/sandbox/CONSTRUCTS.md): the parts rack (where players take parts),
/// the parts it hands out, the constructs the map starts with and the loose parts lying about. Only the server reads it
/// (clients get every construct from the server), so it is not part of the map's fingerprint.
/// </summary>
/// <summary>A deposit a map places by hand (the sandbox section's "resources"): one of Constructs/Resources.json's kinds.</summary>
public sealed record SandboxDeposit(string Kind, float X, float Z, float Radius, float Aspect, float Yaw)
{
    /// <summary>On a planetoid: the middle by latitude and longitude (degrees) instead of x and z (survival start brief D).</summary>
    public bool OnSphere { get; init; }

    public double Lat { get; init; }
    public double Lon { get; init; }

    /// <summary>The body's cover (m), grade (0 to 1) and thickness (m) set by hand instead of drawn from the kind's ranges (below 0: drawn).</summary>
    public float Cover { get; init; } = -1;

    public float Grade { get; init; } = -1;
    public float Thickness { get; init; } = -1;
}

/// <summary>
/// A map's say over its raw resources (<c>"resources": {"generate": false, "seed": 7, "deposits": [{"kind": "forest", "x": 0,
/// "z": 0, "radius": 80, "aspect": 0.7, "yaw": 30}], "mix": {"gold vein": 2}}</c>): worlds generate their deposits unless told
/// not to, a map may add its own (flat maps), and "mix" makes a kind commoner or rarer here (docs/sandbox/CONSTRUCTS.md "Gathering").
/// </summary>
public sealed class SandboxResources
{
    public bool Generate = true;
    public int Seed; // 0: from the map's name
    public List<SandboxDeposit> Deposits = new();

    /// <summary>How common each kind is here, as a multiple of its own chance (<c>"mix": {"iron vein": 2, "gold vein": 0}</c>; a kind not named: 1).</summary>
    public Dictionary<string, float> Mix = new(StringComparer.OrdinalIgnoreCase);

    public static SandboxResources Read(JsonElement e, string source)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{source}: \"sandbox.resources\" must be an object");
        var r = new SandboxResources();
        foreach (var p in e.EnumerateObject())
            switch (p.Name.ToLowerInvariant())
            {
                case "generate":
                    r.Generate = p.Value.GetBoolean();
                    break;
                case "seed":
                    r.Seed = p.Value.GetInt32();
                    break;
                case "mix":
                    if (p.Value.ValueKind != JsonValueKind.Object)
                        throw new MapFileException($"{source}: sandbox.resources: \"mix\" must be an object like {{ \"iron vein\": 2 }}");
                    foreach (var m in p.Value.EnumerateObject())
                    {
                        if (ResourceTable.Current.IndexOf(m.Name) < 0)
                            throw new MapFileException($"{source}: sandbox.resources: \"{m.Name}\" isn't a resource kind");
                        if (m.Value.ValueKind != JsonValueKind.Number || m.Value.GetSingle() is < 0 or > 4)
                            throw new MapFileException($"{source}: sandbox.resources: mix \"{m.Name}\" is a number from 0 (none) to 4");
                        r.Mix[m.Name] = m.Value.GetSingle();
                    }
                    break;
                case "deposits":
                    foreach (var d in p.Value.EnumerateArray())
                    {
                        var kind = d.GetProperty("kind").GetString() ?? "";
                        if (ResourceTable.Current.IndexOf(kind) < 0)
                            throw new MapFileException($"{source}: sandbox.resources: \"{kind}\" isn't a resource kind");
                        var radius = d.GetProperty("radius").GetSingle();
                        var aspect = d.TryGetProperty("aspect", out var a) ? a.GetSingle() : 1f;
                        if (radius is < 4 or > 2000 || aspect is <= 0 or > 1)
                            throw new MapFileException($"{source}: sandbox.resources: a deposit's radius is 4 to 2000 and its aspect above 0 up to 1");
                        var onSphere = d.TryGetProperty("lat", out var dla) & d.TryGetProperty("lon", out var dlo);
                        float Opt(string key, float lo, float hi)
                        {
                            if (!d.TryGetProperty(key, out var v))
                                return -1;
                            var f = v.GetSingle();
                            return f >= lo && f <= hi ? f : throw new MapFileException($"{source}: sandbox.resources: a deposit's \"{key}\" is {lo} to {hi}");
                        }
                        r.Deposits.Add(new SandboxDeposit(kind, onSphere ? 0 : d.GetProperty("x").GetSingle(), onSphere ? 0 : d.GetProperty("z").GetSingle(), radius, aspect,
                            d.TryGetProperty("yaw", out var y) ? y.GetSingle() : 0f)
                        {
                            OnSphere = onSphere, Lat = onSphere ? dla.GetDouble() : 0, Lon = onSphere ? dlo.GetDouble() : 0,
                            Cover = Opt("cover", 0, 200), Grade = Opt("grade", 0.01f, 1), Thickness = Opt("thickness", 0.1f, 300),
                        });
                    }
                    break;
                default:
                    throw new MapFileException($"{source}: sandbox.resources: unknown key \"{p.Name}\"");
            }
        return r;
    }
}

public sealed class SandboxMap
{
    /// <summary>The map's say over its raw resources, or null: generated as usual.</summary>
    public SandboxResources? Resources;

    public float RackX, RackZ, RackYaw;
    public List<string> RackParts = new();
    public List<SandboxSpawn> Constructs = new();
    public List<SandboxLoose> Loose = new();

    /// <summary>
    /// The debug parts menu (the inventory key in Sandbox: any part into your hands, any blueprint spawned in front of
    /// you; UiSandboxParts.cs) is allowed here. On by default; <c>"partsMenu": false</c> turns it off (a survival map).
    /// </summary>
    public bool PartsMenu = true;

    /// <summary>
    /// Milestone 3: <c>"power": "required"</c> makes every construct need a battery for its lamps, horns, motors and logic
    /// (and the starter); the default, <c>"optional"</c>, leaves a construct without a battery running as milestone 2 did.
    /// </summary>
    public bool PowerRequired;

    /// <summary>Couplings between the starting constructs: (construct, its blueprint step: a ball or hook) to (construct, step: an eye).</summary>
    public List<(int A, int PartA, int B, int PartB)> Couplings = new();

    /// <summary>Wires between the starting constructs: (construct, step: an output) into (construct, step: an input).</summary>
    public List<(int A, int PartA, int B, int PartB)> Wires = new();

    /// <summary>
    /// Endless parts (milestone 3): the rack and the debug parts menu hand out parts from nothing, as before. Off
    /// (<c>"infiniteParts": false</c>), they hand out only what the player's inventory holds, and taking a part off your own
    /// construct puts it back there. On by default (Construct Yard).
    /// </summary>
    public bool InfiniteParts = true;

    /// <summary>
    /// The remover tool in survival (board item rt01): on by default; <c>"removerInSurvival": false</c> turns it off for that
    /// map (the server refuses it with a reason). Creative worlds (infinite parts) always have it.
    /// </summary>
    public bool RemoverInSurvival = true;

    /// <summary>
    /// What a survival world starts with besides <see cref="Constructs"/> and <see cref="Loose"/>: blueprint or part names,
    /// placed near the rack (GameSandboxSurvival.cs). Null: the shipped default (Constructs/SurvivalStart.json) when the host
    /// picks Survival in the lobby, and nothing on a map that is survival by itself. Empty: nothing.
    /// </summary>
    public List<string>? SurvivalStart;

    /// <summary>Wrecks and broken-off parts are cleared away after this many seconds with nobody near or salvaging them (0: never).</summary>
    public float DebrisSeconds = DefaultDebrisSeconds;

    /// <summary>How near (metres) a player keeps a wreck from being cleared away.</summary>
    public float DebrisNear = DefaultDebrisNear;

    /// <summary>The map's wild zombies (Karl, 2026-11-30: Tangle's jungle), or null: none come by themselves.</summary>
    public SandboxWilds? Wilds;

    public const float DefaultDebrisSeconds = 180f;
    public const float DefaultDebrisNear = 12f;

    public Vector3 Rack => new(RackX, 0, RackZ);

    /// <summary>Reads the section. Part and blueprint names must exist (a missing one is a refusal with the reason).</summary>
    public static SandboxMap Read(JsonElement e, string source)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{source}: \"sandbox\" must be an object");
        var s = new SandboxMap();
        foreach (var p in e.EnumerateObject())
            switch (p.Name.ToLowerInvariant())
            {
                case "resources":
                    s.Resources = SandboxResources.Read(p.Value, source);
                    break;
                case "rack":
                    (s.RackX, s.RackZ, s.RackYaw) = Point(p.Value, source, "sandbox.rack");
                    break;
                case "rackparts":
                    foreach (var n in p.Value.EnumerateArray())
                    {
                        var name = n.GetString() ?? "";
                        if (ConstructParts.Find(name) == null)
                            throw new MapFileException($"{source}: sandbox.rackParts: no construct part named \"{name}\" ({string.Join(", ", ConstructParts.All.Select(d => d.Name))})");
                        s.RackParts.Add(name);
                    }
                    break;
                case "constructs":
                    foreach (var c in p.Value.EnumerateArray())
                    {
                        var name = c.TryGetProperty("blueprint", out var bp) ? bp.GetString() ?? "" : "";
                        if (ConstructBuild.FindBlueprint(name) == null)
                            throw new MapFileException($"{source}: sandbox.constructs: no blueprint named \"{name}\" ({string.Join(", ", ConstructBuild.Blueprints.Select(b => b.Name))})");
                        var (x, z, yaw) = Point(c.GetProperty("at"), source, "sandbox.constructs.at", c);
                        s.Constructs.Add(new SandboxSpawn { Blueprint = name, X = x, Z = z, Yaw = yaw });
                    }
                    break;
                case "loose":
                    foreach (var c in p.Value.EnumerateArray())
                    {
                        var name = c.TryGetProperty("part", out var pt) ? pt.GetString() ?? "" : "";
                        if (ConstructParts.Find(name) == null)
                            throw new MapFileException($"{source}: sandbox.loose: no construct part named \"{name}\"");
                        var (x, z, yaw) = Point(c.GetProperty("at"), source, "sandbox.loose.at", c);
                        s.Loose.Add(new SandboxLoose { Part = name, X = x, Z = z, Yaw = yaw });
                    }
                    break;
                case "power":
                    s.PowerRequired = p.Value.GetString() switch
                    {
                        "required" => true,
                        "optional" => false,
                        _ => throw new MapFileException($"{source}: sandbox.power: \"optional\" or \"required\""),
                    };
                    break;
                case "couplings":
                case "wires":
                {
                    var couple = p.Name.Equals("couplings", StringComparison.OrdinalIgnoreCase);
                    var (ka, kb) = couple ? ("hitch", "eye") : ("from", "to");
                    foreach (var c in p.Value.EnumerateArray())
                    {
                        var (a, pa) = Ends(c, ka, source, p.Name);
                        var (b, pb) = Ends(c, kb, source, p.Name);
                        foreach (var (ci, step) in new[] { (a, pa), (b, pb) })
                            if (ci < 0 || ci >= s.Constructs.Count || step < 0 || step >= ConstructBuild.FindBlueprint(s.Constructs[ci].Blueprint)!.Steps.Count)
                                throw new MapFileException($"{source}: sandbox.{p.Name}: [{ci}, {step}] is not a step of one of the constructs listed before it");
                        if (a == b)
                            throw new MapFileException($"{source}: sandbox.{p.Name}: both ends are on construct {a} (wire a construct's own parts in its blueprint)");
                        (couple ? s.Couplings : s.Wires).Add((a, pa, b, pb));
                    }
                    break;
                }
                case "partsmenu":
                    if (p.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new MapFileException($"{source}: sandbox.partsMenu: expected true or false");
                    s.PartsMenu = p.Value.GetBoolean();
                    break;
                case "infiniteparts":
                    if (p.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new MapFileException($"{source}: sandbox.infiniteParts: expected true or false");
                    s.InfiniteParts = p.Value.GetBoolean();
                    break;
                case "survivalstart":
                    s.SurvivalStart = new List<string>();
                    foreach (var c in p.Value.EnumerateArray())
                    {
                        var name = c.GetString() ?? "";
                        if (ConstructBuild.FindBlueprint(name) == null && ConstructParts.Find(name) == null)
                            throw new MapFileException($"{source}: sandbox.survivalStart: no blueprint or construct part named \"{name}\"");
                        s.SurvivalStart.Add(name);
                    }
                    break;
                case "removerinsurvival":
                    if (p.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                        throw new MapFileException($"{source}: sandbox.removerInSurvival: expected true or false");
                    s.RemoverInSurvival = p.Value.GetBoolean();
                    break;
                case "debrisseconds":
                    s.DebrisSeconds = Number(p.Value, source, "sandbox.debrisSeconds", 0, 3600);
                    break;
                case "debrisnear":
                    s.DebrisNear = Number(p.Value, source, "sandbox.debrisNear", 0, 200);
                    break;
                case "wilds":
                    if (p.Value.ValueKind != JsonValueKind.Object)
                        throw new MapFileException($"{source}: sandbox.wilds must be an object");
                    var w = new SandboxWilds();
                    foreach (var q in p.Value.EnumerateObject())
                        switch (q.Name.ToLowerInvariant())
                        {
                            case "zombies": w.Zombies = (int)Number(q.Value, source, "sandbox.wilds.zombies", 0, SandboxWilds.MaxZombies); break;
                            case "near": w.Near = Number(q.Value, source, "sandbox.wilds.near", 10, 200); break;
                            case "far": w.Far = Number(q.Value, source, "sandbox.wilds.far", 15, 300); break;
                            case "gone": w.Gone = Number(q.Value, source, "sandbox.wilds.gone", 40, 600); break;
                            case "every": w.Every = Number(q.Value, source, "sandbox.wilds.every", 0.2f, 120); break;
                            case "runners": w.Runners = Number(q.Value, source, "sandbox.wilds.runners", 0, 1); break;
                            case "danger": w.Danger = Number(q.Value, source, "sandbox.wilds.danger", 0.1f, 20); break;
                            case "quiet": w.Quiet = Number(q.Value, source, "sandbox.wilds.quiet", 0, 0.95f); break;
                            case "quietscale": w.QuietScale = Number(q.Value, source, "sandbox.wilds.quietScale", 50, 20000); break;
                            case "slope": w.Slope = Number(q.Value, source, "sandbox.wilds.slope", 5, 90); break;
                            case "held": w.Held = Number(q.Value, source, "sandbox.wilds.held", 0, 400); break;
                            case "heldsight": w.HeldSight = Number(q.Value, source, "sandbox.wilds.heldSight", 20, 600); break;
                            case "safe":
                                if (q.Value.ValueKind != JsonValueKind.Array)
                                    throw new MapFileException($"{source}: sandbox.wilds.safe must be an array of circles");
                                foreach (var c in q.Value.EnumerateArray())
                                    w.Safe.Add(WildSafe.Read(c, source));
                                break;
                            case "biomes":
                                if (q.Value.ValueKind != JsonValueKind.Object)
                                    throw new MapFileException($"{source}: sandbox.wilds.biomes must be an object of rows by biome name");
                                foreach (var b in q.Value.EnumerateObject())
                                    w.Biomes.Add(WildBiome.Read(b.Name, b.Value, source));
                                break;
                            case "nests": w.Nests = WildNests.Read(q.Value, source); break;
                            default:
                                throw new MapFileException($"{source}: sandbox.wilds: unknown key \"{q.Name}\" (zombies, near, far, gone, every, runners, danger, quiet, quietScale, slope, held, heldSight, safe, biomes, nests)");
                        }
                    if (w.Far < w.Near + 5 || w.Gone < w.Far + 20)
                        throw new MapFileException($"{source}: sandbox.wilds: far must be at least near + 5 and gone at least far + 20");
                    w.Finish();
                    s.Wilds = w;
                    break;
                default:
                    throw new MapFileException($"{source}: sandbox: unknown key \"{p.Name}\" (rack, rackParts, constructs, loose, partsMenu, infiniteParts, removerInSurvival, debrisSeconds, debrisNear, wilds, power, couplings, wires)");
            }
        if (s.RackParts.Count == 0)
            s.RackParts.AddRange(ConstructParts.All.Where(d => !d.Generated).Select(d => d.Name)); // (the generated weapon builder parts are in the parts menu, not on the rack)
        return s;
    }

    private static (int Construct, int Step) Ends(JsonElement e, string key, string source, string what)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() != 2
            || !v[0].TryGetInt32(out var c) || !v[1].TryGetInt32(out var step))
            throw new MapFileException($"{source}: sandbox.{what}: each needs \"{key}\": [construct index, blueprint step]");
        return (c, step);
    }

    internal static float Num(JsonElement e, string source, string where, float lo, float hi) => Number(e, source, where, lo, hi);

    private static float Number(JsonElement e, string source, string where, float lo, float hi)
    {
        if (e.ValueKind != JsonValueKind.Number || !e.TryGetSingle(out var v) || !float.IsFinite(v) || v < lo || v > hi)
            throw new MapFileException($"{source}: {where}: expected a number from {lo} to {hi}");
        return v;
    }

    private static (float X, float Z, float Yaw) Point(JsonElement e, string source, string where, JsonElement? owner = null)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() < 2)
            throw new MapFileException($"{source}: {where}: expected [x, z] or [x, z, yaw]");
        var yaw = e.GetArrayLength() > 2 ? e[2].GetSingle() : owner is { } o && o.TryGetProperty("yaw", out var y) ? y.GetSingle() : 0f;
        return (e[0].GetSingle(), e[1].GetSingle(), yaw * MathF.PI / 180f);
    }
}

public sealed partial class Map
{
    /// <summary>The "sandbox" section (Sandbox mode), or null.</summary>
    public SandboxMap? Sandbox;

    [NotBaked]
    private ResourceField? _resources;

    /// <summary>This Sandbox world's raw resources (made on first use), or null on other maps.</summary>
    public ResourceField? Resources => Sandbox == null ? null : _resources ?? MakeResources();

    private ResourceField MakeResources()
    {
        var f = _resources = new ResourceField(this, ResourceTable.Current, Sandbox!.Resources);
        if (Terrain is { } t)
            t.OreShade = f; // (dug faces through an ore body draw in its colour: ResourceBodies.cs)
        if (Planetoid is { } p)
            p.OreShade = f;
        return f;
    }

    /// <summary>Forgets the field (the self-test, after changing the rules).</summary>
    public void DropResources()
    {
        _resources = null;
        if (Terrain is { } t)
            t.OreShade = null;
        if (Planetoid is { } p)
            p.OreShade = null;
    }

    /// <summary>The field if it has been made (nothing to reset otherwise).</summary>
    public ResourceField? ResourcesIfMade => _resources;
}

/// <summary>
/// A map's wild zombies (the "wilds" object of its "sandbox" section; GameSandboxWilds.cs): round each person, up to
/// <see cref="Zombies"/> of them, risen out of the ground between <see cref="Near"/> and <see cref="Far"/> m away, one each
/// <see cref="Every"/> seconds per person while there are fewer, and gone again once more than <see cref="Gone"/> m from
/// everyone. Survival and Creative alike, under the host's zombie cap.
/// </summary>
public sealed class SandboxWilds
{
    public const int MaxZombies = 64;

    public int Zombies = 12;
    public float Near = 35, Far = 80, Gone = 160, Every = 3;

    /// <summary>The share that run rather than walk.</summary>
    public float Runners = 0.25f;

    /// <summary>Health scale of the zombies risen here (1: the Sandbox's own; Tangle wilds, Sean 2026-12-02).</summary>
    public float Danger = 1f;

    /// <summary>
    /// On a planetoid: the share of the ground a slow noise mask keeps quiet (no risings), and the mask's size in metres,
    /// so stretches of every biome are empty. Flat maps have no mask.
    /// </summary>
    public float Quiet = 0.3f, QuietScale = 600;

    /// <summary>Nothing rises on ground steeper than this (degrees; a planetoid's ground).</summary>
    public float Slope = 42;

    /// <summary>
    /// Held ground (survival start brief B, Sean 2026-12-05: the player never sees a zombie rise): nothing rises within this many
    /// metres of a standing structure once a person has taken it (GameSandboxHeld.cs); 0 turns held ground off. Sean has not
    /// fixed the number: 60 is the design doc's.
    /// </summary>
    public float Held = 60;

    /// <summary>A rising moved out of held ground goes where no person within this many metres sees it (past it, the jungle hides it).</summary>
    public float HeldSight = 120;

    /// <summary>Circles where nothing rises (the landing: Sean 2026-12-02, 300 m). Zombies may still follow a person in.</summary>
    public readonly List<WildSafe> Safe = new();

    /// <summary>
    /// Rows by biome name (a planetoid's biomes, fields included): each biome's count, cadence, runners, danger and cast.
    /// Ground in no row's biome (or no biome) takes <see cref="Default"/>, the section's own values.
    /// </summary>
    public readonly List<WildBiome> Biomes = new();

    /// <summary>The nests (thread E: sources of hordes by biome, GameSandboxNests.cs); null: none.</summary>
    public WildNests? Nests;

    /// <summary>The section's own values as a row (walkers only): ground no row names.</summary>
    public WildBiome Default = new() { Name = "" };

    /// <summary>Each planetoid biome's row in <see cref="Biomes"/> (-1: the default), set by <see cref="Check"/>.</summary>
    public int[] RowOf = [];

    /// <summary>The quiet mask's cut (noise under it is quiet), found from a sampling of the sphere on first use.</summary>
    [NotBaked]
    public float QuietCut = float.NaN;

    /// <summary>Fills the rows' unset values from the section's (after reading).</summary>
    public void Finish()
    {
        Default = new WildBiome { Name = "", Zombies = Zombies, Every = Every, Runners = Runners, Danger = Danger };
        Default.CastKeys.Add("walker");
        Default.CastWeights.Add(1);
        foreach (var b in Biomes)
        {
            b.Every = b.Every > 0 ? b.Every : Every;
            b.Runners = b.Runners >= 0 ? b.Runners : Runners;
            b.Danger = b.Danger > 0 ? b.Danger : Danger;
            if (b.CastKeys.Count == 0)
            {
                b.CastKeys.Add("walker");
                b.CastWeights.Add(1);
            }
        }
    }

    /// <summary>Against the map's planetoid (after both are read): every row names one of its biomes; safe circles placed by latitude need one.</summary>
    public void Check(Planetoid? p, string source)
    {
        var names = p?.Biomes?.List.Select(b => b.Name).ToList() ?? [];
        RowOf = new int[names.Count];
        Array.Fill(RowOf, -1);
        foreach (var (b, i) in Biomes.Select((b, i) => (b, i)))
        {
            var k = names.FindIndex(n => n.Equals(b.Name, StringComparison.OrdinalIgnoreCase));
            if (k < 0)
                throw new MapFileException($"{source}: sandbox.wilds.biomes: no biome \"{b.Name}\" on this map ({(names.Count == 0 ? "it has none" : string.Join(", ", names))})");
            if (RowOf[k] >= 0)
                throw new MapFileException($"{source}: sandbox.wilds.biomes: \"{b.Name}\" twice");
            RowOf[k] = i;
        }
        Nests?.Check(p, names, source);
        if (p == null && Safe.Any(c => c.OnSphere))
            throw new MapFileException($"{source}: sandbox.wilds.safe: lat and lon need a planetoid (use x and z on a flat map)");
    }

    /// <summary>The row for planetoid biome <paramref name="biome"/> (-1 or one with no row: the default).</summary>
    public WildBiome Row(int biome) => biome >= 0 && biome < RowOf.Length && RowOf[biome] >= 0 ? Biomes[RowOf[biome]] : Default;
}

/// <summary>A row of <see cref="SandboxWilds.Biomes"/>: what rises on one biome's ground.</summary>
public sealed class WildBiome
{
    public string Name = "";

    /// <summary>How many round a person standing wholly in this biome (0: none rise here).</summary>
    public int Zombies;

    /// <summary>Seconds between risings, the runners' share and the health scale (unset: the section's).</summary>
    public float Every, Runners = -1, Danger;

    /// <summary>The share of the walkers risen here that lie in wait flat in the crop instead (maize, rice: the ambush, Game/ZombiesAmbush.cs); 0: none.</summary>
    public float Crawlers;

    /// <summary>The cast: zombie type keys (ZombiesRules.json) and their weights. A key with no type yet rises as the walker, with a log line.</summary>
    public readonly List<string> CastKeys = new();

    public readonly List<float> CastWeights = new();

    /// <summary>A bigger count for a while on a trigger (null: none).</summary>
    public WildSurge? Surge;

    /// <summary>The cast as type indices and running weights, for the rules they were found in (the game's: GameSandboxWilds.cs).</summary>
    [NotBaked]
    public object? CastRules;

    [NotBaked]
    public int[] CastTypes = [];

    [NotBaked]
    public float[] CastCum = [];

    public static WildBiome Read(string name, JsonElement e, string source)
    {
        var where = $"sandbox.wilds.biomes.{name}";
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{source}: {where} must be an object");
        var b = new WildBiome { Name = name, Zombies = -1 };
        foreach (var q in e.EnumerateObject())
            switch (q.Name.ToLowerInvariant())
            {
                case "zombies": b.Zombies = (int)SandboxMap.Num(q.Value, source, where + ".zombies", 0, SandboxWilds.MaxZombies); break;
                case "every": b.Every = SandboxMap.Num(q.Value, source, where + ".every", 0.2f, 120); break;
                case "runners": b.Runners = SandboxMap.Num(q.Value, source, where + ".runners", 0, 1); break;
                case "danger": b.Danger = SandboxMap.Num(q.Value, source, where + ".danger", 0.1f, 20); break;
                case "cast":
                    if (q.Value.ValueKind != JsonValueKind.Object)
                        throw new MapFileException($"{source}: {where}.cast must be an object of type key to weight");
                    foreach (var c in q.Value.EnumerateObject())
                    {
                        b.CastKeys.Add(c.Name);
                        b.CastWeights.Add(SandboxMap.Num(c.Value, source, $"{where}.cast.{c.Name}", 0, 1000));
                    }
                    if (b.CastWeights.Sum() <= 0)
                        throw new MapFileException($"{source}: {where}.cast: the weights add to 0");
                    break;
                case "surge": b.Surge = WildSurge.Read(q.Value, source, where + ".surge"); break;
                case "crawlers": b.Crawlers = SandboxMap.Num(q.Value, source, where + ".crawlers", 0, 1); break;
                default:
                    throw new MapFileException($"{source}: {where}: unknown key \"{q.Name}\" (zombies, every, runners, danger, cast, surge, crawlers)");
            }
        if (b.Zombies < 0)
            throw new MapFileException($"{source}: {where}: needs \"zombies\" (0: none rise here)");
        return b;
    }
}

/// <summary>
/// A row's surge (Sean 2026-12-02: "large quantities of zombies when the situation demands it"): on its trigger, the count
/// round a person standing in that biome becomes <see cref="Zombies"/> for <see cref="Seconds"/>, rising four times as
/// fast. Past the individual cap the rest is handed to the crowd tier.
/// </summary>
public sealed class WildSurge
{
    public const int MaxZombies = 20000;
    public const byte Noise = 1, Night = 2, Alarm = 4;

    public int Zombies;
    public float Seconds = 60;

    /// <summary>Its triggers: <see cref="Noise"/> (the person's shots and blasts), <see cref="Night"/> (sun 6 degrees under their horizon), <see cref="Alarm"/> (a nest's).</summary>
    public byte On;

    public static WildSurge Read(JsonElement e, string source, string where)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{source}: {where} must be an object (zombies, seconds, on)");
        var s = new WildSurge { Zombies = -1 };
        foreach (var q in e.EnumerateObject())
            switch (q.Name.ToLowerInvariant())
            {
                case "zombies": s.Zombies = (int)SandboxMap.Num(q.Value, source, where + ".zombies", 1, MaxZombies); break;
                case "seconds": s.Seconds = SandboxMap.Num(q.Value, source, where + ".seconds", 1, 3600); break;
                case "on":
                    var names = q.Value.ValueKind == JsonValueKind.Array ? q.Value.EnumerateArray().Select(v => v.GetString() ?? "").ToList() : [q.Value.GetString() ?? ""];
                    foreach (var n in names)
                        s.On |= n.ToLowerInvariant() switch
                        {
                            "noise" => Noise,
                            "night" => Night,
                            "alarm" => Alarm,
                            _ => throw new MapFileException($"{source}: {where}.on: \"{n}\" is not a trigger (noise, night, alarm)"),
                        };
                    break;
                default:
                    throw new MapFileException($"{source}: {where}: unknown key \"{q.Name}\" (zombies, seconds, on)");
            }
        if (s.Zombies < 0 || s.On == 0)
            throw new MapFileException($"{source}: {where}: needs \"zombies\" and \"on\"");
        return s;
    }
}

/// <summary>A circle of <see cref="SandboxWilds.Safe"/>: by latitude and longitude on a planetoid, or x and z on a flat map.</summary>
public sealed class WildSafe
{
    public bool OnSphere;
    public float Lat, Lon, X, Z, Radius;

    /// <summary>The centre's unit direction (on a sphere).</summary>
    public Vector3 Dir => new(MathF.Cos(Lat * MathF.PI / 180) * MathF.Sin(Lon * MathF.PI / 180), MathF.Sin(Lat * MathF.PI / 180), MathF.Cos(Lat * MathF.PI / 180) * MathF.Cos(Lon * MathF.PI / 180));

    public static WildSafe Read(JsonElement e, string source)
    {
        const string where = "sandbox.wilds.safe";
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("radius", out var r))
            throw new MapFileException($"{source}: {where}: each circle is {{\"lat\", \"lon\", \"radius\"}} or {{\"x\", \"z\", \"radius\"}}");
        var c = new WildSafe { Radius = SandboxMap.Num(r, source, where + ".radius", 1, 20000) };
        if (e.TryGetProperty("lat", out var la) && e.TryGetProperty("lon", out var lo))
        {
            c.OnSphere = true;
            c.Lat = SandboxMap.Num(la, source, where + ".lat", -90, 90);
            c.Lon = SandboxMap.Num(lo, source, where + ".lon", -360, 360);
        }
        else if (e.TryGetProperty("x", out var x) && e.TryGetProperty("z", out var z))
        {
            c.X = SandboxMap.Num(x, source, where + ".x", -1e6f, 1e6f);
            c.Z = SandboxMap.Num(z, source, where + ".z", -1e6f, 1e6f);
        }
        else
            throw new MapFileException($"{source}: {where}: a circle needs lat and lon, or x and z");
        return c;
    }
}

/// <summary>
/// A map's zombie nests (thread E, Sean 2026-12-02: "sources by biome: mostly structures you destroy, rarely a matriarch you kill";
/// GameSandboxNests.cs, docs/sandbox/WILDS.md "Nests"): sites scattered by a seed over a planetoid's land at least
/// <see cref="Spacing"/> apart, none within <see cref="Clear"/> of a safe circle's centre (the landing), each of the kind its biome
/// names. Only what changed (destroyed, hurt) is saved: the scatter is a function of the map.
/// </summary>
public sealed class WildNests
{
    public float Spacing = 1500, Clear = 1500, Territory = 320, Chance = 0.6f, Show = 650, Hide = 850;
    public int Seed = 1;

    /// <summary>The share of nests that are a matriarch (a zombie, the juggernaut retuned: <see cref="MatriarchType"/>, health times <see cref="MatriarchDanger"/>) instead of a structure.</summary>
    public float Matriarch = 0.08f, MatriarchDanger = 4f;

    public string MatriarchType = "juggernaut";

    /// <summary>The kinds of nest (a structure part, how the territory climbs).</summary>
    public readonly List<WildNestKind> Kinds = new();

    /// <summary>Biome names and the kind (index into <see cref="Kinds"/>) a nest on that biome is; a biome not named has none.</summary>
    public readonly List<string> BiomeNames = new();

    public readonly List<int> BiomeKinds = new();

    /// <summary>
    /// Nests set by hand (survival start brief D: the one guarding the start district's rich copper), laid before the scatter,
    /// which keeps its spacing from them; a structure of the kind named, never a matriarch, never refused for the clear
    /// distance. <c>"placed": [{"lat": 44.5, "lon": 126.3, "kind": "hive"}]</c>.
    /// </summary>
    public readonly List<(float Lat, float Lon, int Kind)> Placed = new();

    /// <summary>
    /// Circles the scatter lays no nest in (<c>"keep": [{"lat", "lon", "radius"}]</c>; the start district's iron bed and tracks),
    /// unlike a safe circle quiet only of nests: zombies still rise there.
    /// </summary>
    public readonly List<(float Lat, float Lon, float Radius)> Keep = new();

    /// <summary>Each planetoid biome's kind (-1: no nests there), set by <see cref="Check"/>.</summary>
    public int[] KindOf = [];

    public static WildNests Read(JsonElement e, string source)
    {
        const string where = "sandbox.wilds.nests";
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{source}: {where} must be an object");
        var n = new WildNests();
        var biomes = new List<(string Biome, string Kind)>();
        var placed = new List<(float Lat, float Lon, string Kind)>();
        foreach (var q in e.EnumerateObject())
            switch (q.Name.ToLowerInvariant())
            {
                case "spacing": n.Spacing = SandboxMap.Num(q.Value, source, where + ".spacing", 300, 20000); break;
                case "clear": n.Clear = SandboxMap.Num(q.Value, source, where + ".clear", 0, 20000); break;
                case "territory": n.Territory = SandboxMap.Num(q.Value, source, where + ".territory", 50, 2000); break;
                case "chance": n.Chance = SandboxMap.Num(q.Value, source, where + ".chance", 0, 1); break;
                case "show": n.Show = SandboxMap.Num(q.Value, source, where + ".show", 100, 3000); break;
                case "hide": n.Hide = SandboxMap.Num(q.Value, source, where + ".hide", 120, 4000); break;
                case "seed": n.Seed = (int)SandboxMap.Num(q.Value, source, where + ".seed", 0, 1_000_000); break;
                case "matriarch":
                    if (q.Value.ValueKind != JsonValueKind.Object)
                        throw new MapFileException($"{source}: {where}.matriarch is {{\"share\", \"type\", \"danger\"}}");
                    foreach (var m in q.Value.EnumerateObject())
                        switch (m.Name.ToLowerInvariant())
                        {
                            case "share": n.Matriarch = SandboxMap.Num(m.Value, source, where + ".matriarch.share", 0, 1); break;
                            case "type": n.MatriarchType = m.Value.GetString() ?? ""; break;
                            case "danger": n.MatriarchDanger = SandboxMap.Num(m.Value, source, where + ".matriarch.danger", 0.1f, 50); break;
                            default: throw new MapFileException($"{source}: {where}.matriarch: unknown key \"{m.Name}\" (share, type, danger)");
                        }
                    break;
                case "kinds":
                    if (q.Value.ValueKind != JsonValueKind.Object)
                        throw new MapFileException($"{source}: {where}.kinds must be an object of kinds by key");
                    foreach (var k in q.Value.EnumerateObject())
                        n.Kinds.Add(WildNestKind.Read(k.Name, k.Value, source, $"{where}.kinds.{k.Name}"));
                    break;
                case "placed":
                    if (q.Value.ValueKind != JsonValueKind.Array)
                        throw new MapFileException($"{source}: {where}.placed is a list of {{\"lat\", \"lon\", \"kind\"}}");
                    foreach (var pe in q.Value.EnumerateArray())
                    {
                        if (!pe.TryGetProperty("lat", out var la) || !pe.TryGetProperty("lon", out var lo) || !pe.TryGetProperty("kind", out var kk))
                            throw new MapFileException($"{source}: {where}.placed: each nest is {{\"lat\", \"lon\", \"kind\"}}");
                        placed.Add((SandboxMap.Num(la, source, where + ".placed.lat", -90, 90), SandboxMap.Num(lo, source, where + ".placed.lon", -360, 360), kk.GetString() ?? ""));
                    }
                    break;
                case "keep":
                    if (q.Value.ValueKind != JsonValueKind.Array)
                        throw new MapFileException($"{source}: {where}.keep is a list of {{\"lat\", \"lon\", \"radius\"}}");
                    foreach (var ke in q.Value.EnumerateArray())
                    {
                        if (!ke.TryGetProperty("lat", out var la) || !ke.TryGetProperty("lon", out var lo) || !ke.TryGetProperty("radius", out var kr))
                            throw new MapFileException($"{source}: {where}.keep: each circle is {{\"lat\", \"lon\", \"radius\"}}");
                        n.Keep.Add((SandboxMap.Num(la, source, where + ".keep.lat", -90, 90), SandboxMap.Num(lo, source, where + ".keep.lon", -360, 360),
                            SandboxMap.Num(kr, source, where + ".keep.radius", 1, 20000)));
                    }
                    break;
                case "biomes":
                    if (q.Value.ValueKind != JsonValueKind.Object)
                        throw new MapFileException($"{source}: {where}.biomes must be an object of biome name to kind key");
                    foreach (var b in q.Value.EnumerateObject())
                        biomes.Add((b.Name, b.Value.GetString() ?? ""));
                    break;
                default:
                    throw new MapFileException($"{source}: {where}: unknown key \"{q.Name}\" (spacing, clear, territory, chance, show, hide, seed, matriarch, kinds, biomes, placed, keep)");
            }
        if (n.Hide < n.Show + 50)
            throw new MapFileException($"{source}: {where}: hide must be at least show + 50");
        if (n.Kinds.Count is 0 or > 32)
            throw new MapFileException($"{source}: {where}: 1 to 32 kinds");
        foreach (var (b, k) in biomes)
        {
            var ki = n.Kinds.FindIndex(x => x.Key.Equals(k, StringComparison.OrdinalIgnoreCase));
            if (ki < 0)
                throw new MapFileException($"{source}: {where}.biomes.{b}: no kind \"{k}\" ({string.Join(", ", n.Kinds.Select(x => x.Key))})");
            n.BiomeNames.Add(b);
            n.BiomeKinds.Add(ki);
        }
        foreach (var (la, lo, k) in placed)
        {
            var ki = n.Kinds.FindIndex(x => x.Key.Equals(k, StringComparison.OrdinalIgnoreCase));
            if (ki < 0)
                throw new MapFileException($"{source}: {where}.placed: no kind \"{k}\" ({string.Join(", ", n.Kinds.Select(x => x.Key))})");
            n.Placed.Add((la, lo, ki));
        }
        return n;
    }

    /// <summary>Against the map's planetoid biomes (<paramref name="names"/>): each named biome exists.</summary>
    public void Check(Planetoid? p, List<string> names, string source)
    {
        if (p == null)
            throw new MapFileException($"{source}: sandbox.wilds.nests needs a planetoid");
        KindOf = new int[names.Count];
        Array.Fill(KindOf, -1);
        for (var i = 0; i < BiomeNames.Count; i++)
        {
            var k = names.FindIndex(x => x.Equals(BiomeNames[i], StringComparison.OrdinalIgnoreCase));
            if (k < 0)
                throw new MapFileException($"{source}: sandbox.wilds.nests.biomes: no biome \"{BiomeNames[i]}\" on this map");
            KindOf[k] = BiomeKinds[i];
        }
    }
}

/// <summary>A kind of nest of <see cref="WildNests.Kinds"/>: its structure and how its territory wakes.</summary>
public sealed class WildNestKind
{
    public string Key = "", Part = "";

    /// <summary>The count round a person in its territory: times <see cref="Base"/> at once, climbing to times <see cref="Scale"/> over <see cref="Climb"/> seconds inside.</summary>
    public float Base = 1.5f, Scale = 3f, Climb = 180;

    /// <summary>How many the crowd tier masses behind the individuals at full climb (endless: refilled as they die, until the nest is destroyed).</summary>
    public int Horde = 600;

    /// <summary>Seconds its alarm (a surge's "alarm" trigger, a full climb) lasts after it is hurt or a person is at its door.</summary>
    public float Alarm = 60;

    public static WildNestKind Read(string key, JsonElement e, string source, string where)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{source}: {where} must be an object");
        var k = new WildNestKind { Key = key };
        foreach (var q in e.EnumerateObject())
            switch (q.Name.ToLowerInvariant())
            {
                case "part": k.Part = q.Value.GetString() ?? ""; break;
                case "base": k.Base = SandboxMap.Num(q.Value, source, where + ".base", 1, 20); break;
                case "scale": k.Scale = SandboxMap.Num(q.Value, source, where + ".scale", 1, 20); break;
                case "climb": k.Climb = SandboxMap.Num(q.Value, source, where + ".climb", 1, 3600); break;
                case "horde": k.Horde = (int)SandboxMap.Num(q.Value, source, where + ".horde", 0, WildSurge.MaxZombies); break;
                case "alarm": k.Alarm = SandboxMap.Num(q.Value, source, where + ".alarm", 1, 3600); break;
                default: throw new MapFileException($"{source}: {where}: unknown key \"{q.Name}\" (part, base, scale, climb, horde, alarm)");
            }
        if (k.Part == "")
            throw new MapFileException($"{source}: {where}: needs \"part\" (a structure part, Constructs/Parts/Nests)");
        if (k.Scale < k.Base)
            throw new MapFileException($"{source}: {where}: scale must be at least base");
        return k;
    }
}
