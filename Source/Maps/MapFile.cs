using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>Marks a <see cref="Map"/> builder method that map files may call (see Maps/README.md).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class MapOpAttribute : Attribute;

public sealed class MapFileException(string message) : Exception(message);

/// <summary>
/// Map files. A map is a self-contained JSON file in the Maps folder: a few properties (name, size,
/// sky colour...) and a list of "ops", each one a call to a builder like Building, Container, Hill
/// or Block with named arguments. The game loads every *.json in Maps at startup, so new maps
/// (including third-party ones) are added by dropping a file in; no code changes.
///
/// Builder calls record themselves (only the top-level ones; a Building's internal walls aren't
/// recorded), which is how a map built in code can be written back out as a file.
/// </summary>
public sealed partial class Map
{
    /// <summary>One recorded builder call: the method name, its arguments in parameter order, and its terrain anchor.</summary>
    public readonly record struct RecordedOp(string Name, object?[] Args, OpAnchor Anchor = OpAnchor.Auto);

    /// <summary>The terrain anchor for the next top-level op (the map file loader sets it from an op's "anchor" key).</summary>
    public OpAnchor NextAnchor;

    private readonly List<RecordedOp> _ops = new();
    private int _opDepth;

    public IReadOnlyList<RecordedOp> Ops => _ops;

    /// <summary>Who made the map (shown in the lobby for third-party maps).</summary>
    public string Author = "";

    /// <summary>Sort order in the map list (built-in maps use 1-99; anything else defaults to 1000, then by name).</summary>
    public int Order = 1000;

    /// <summary>Draw every surface with the plain prototype grid instead of picking textures.</summary>
    public bool PrototypeGrid;

    /// <summary>The file the map was loaded from (null for maps built in code).</summary>
    public string? SourceFile;

    public readonly struct OpScope(Map map, bool top, string name, int firstBox, OpAnchor anchor) : IDisposable
    {
        public void Dispose()
        {
            map._opDepth--;
            if (top)
                map.PlaceOnTerrain(name, firstBox, anchor); // terrain maps: lift what the op built onto the ground
        }
    }

    private OpScope Op(object?[] args, [CallerMemberName] string name = "")
    {
        var top = _opDepth == 0;
        var anchor = OpAnchor.Auto;
        if (top)
        {
            anchor = NextAnchor;
            NextAnchor = OpAnchor.Auto;
            _topAnchor = anchor;
            _topName = name;
            _ops.Add(new RecordedOp(name, args, anchor));
        }
        _opDepth++;
        return new OpScope(this, top, name, Solid.Count, anchor);
    }

    /// <summary>
    /// A fingerprint of the map's geometry and spawns. Host and clients compare it to make sure
    /// they're playing the same version of a map (collisions must match for prediction to work).
    /// </summary>
    public uint ContentHash
    {
        get
        {
            var h = 2166136261u;
            void Mix(float f)
            {
                var bits = BitConverter.SingleToUInt32Bits(MathF.Round(f * 1000f) / 1000f);
                for (var i = 0; i < 4; i++)
                {
                    h ^= (bits >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            Mix(HalfX);
            Mix(HalfZ);
            for (var i = 0; i < Solid.Count; i++)
            {
                var b = HashBox(i); // a broken prop's collider counts as it was: breaking never changes the fingerprint
                Mix(b.Center.X); Mix(b.Center.Y); Mix(b.Center.Z);
                Mix(b.Half.X); Mix(b.Half.Y); Mix(b.Half.Z);
            }
            for (var i = 0; i < (AuthoredSpawns >= 0 ? AuthoredSpawns : Spawns.Count); i++) // generated spawns follow from these (MapPlayers.cs)
            {
                var s = Spawns[i];
                Mix(s.X); Mix(s.Y); Mix(s.Z);
            }
            MixObjectiveData(Mix); // waypoints and hand-placed objectives (game-mode objectives are built from them)
            if (FoliageHash != 0) // maps without a "foliage" section keep their old fingerprint
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (FoliageHash >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            if (MoverHash is var movers and not 0) // maps without a "movers" section keep their old fingerprint
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (movers >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            if (Logic is { Hash: var logicHash }) // the map logic (MapLogic.cs); maps without it keep their old fingerprint
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (logicHash >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            if (PropHash != 0) // maps without props keep their old fingerprint
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (PropHash >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            if (PackAssetHash is var packAssets and not 0) // pack-local props and models (MapPackAssets.cs); maps without any keep their old fingerprint
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (packAssets >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            if (BuildingHash != 0) // buildings (MapBuildings.cs); maps without any keep their old fingerprint
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (BuildingHash >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            if (BoundaryHash != 0) // maps without a "boundary" section keep their old fingerprint
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (BoundaryHash >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            if (Terrain != null) // terrain maps only, so flat maps keep the fingerprint they always had
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (Terrain.Hash >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            if (PlanetHash is var planet and not 0) // point gravity and solid meshes (MapPlanet.cs); ordinary maps keep their old fingerprint
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (planet >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            if (DestructionHash is var destruction and not 0) // destructible maps only (MapDestruction.Map.cs): host and clients must cut and break the same
            {
                for (var i = 0; i < 4; i++)
                {
                    h ^= (destruction >> (i * 8)) & 0xFF;
                    h *= 16777619u;
                }
            }
            return h;
        }
    }
}

public static partial class MapFile
{
    public const string Format = "call-of-slop-map/1";

    private static readonly Dictionary<string, MethodInfo> Builders = typeof(Map)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .Where(m => m.GetCustomAttribute<MapOpAttribute>() != null)
        .ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every builder a map file can use, with its parameters (for the docs and error messages).</summary>
    public static IEnumerable<string> BuilderSignatures() =>
        Builders.Values.OrderBy(m => m.Name).Select(m =>
            $"{m.Name}({string.Join(", ", m.GetParameters().Select(p => $"{TypeName(p.ParameterType)} {p.Name}{(p.HasDefaultValue ? $" = {Fmt(p.DefaultValue)}" : p.IsDefined(typeof(ParamArrayAttribute)) ? " = []" : "")}"))})");

    private static string TypeName(Type t) => t == typeof(float) ? "number" : t == typeof(int) ? "integer" : t == typeof(bool) ? "true/false"
        : t == typeof(string) ? "text" : t == typeof(string[]) ? "list of text" : t == typeof(Vector3) ? "colour" : t == typeof(Map.Hole[]) ? "holes" : t == typeof(float[]) ? "list of numbers" : t == typeof(MapJson?) ? "object" : t == typeof(bool?) ? "true/false (or leave out)" : Nullable.GetUnderlyingType(t) != null ? "rect or null" : t.Name;

    // ---- Writing --------------------------------------------------------------------------

    public static string ToJson(Map m)
    {
        var sb = new StringBuilder();
        sb.Append("{\n");
        sb.Append($"  \"format\": {Str(Format)},\n");
        sb.Append($"  \"name\": {Str(m.Name)},\n");
        sb.Append($"  \"description\": {Str(m.Description)},\n");
        if (m.Author.Length > 0)
            sb.Append($"  \"author\": {Str(m.Author)},\n");
        sb.Append($"  \"order\": {m.Order},\n");
        if (m.PrototypeGrid)
            sb.Append("  \"prototypeGrid\": true,\n");
        if (!m.Penetration)
            sb.Append("  \"penetration\": false,\n");
        if (m.FallKillY is { } fallKill)
            sb.Append($"  \"fallKill\": {Num(fallKill)},\n");
        if (m.DestructibleSetting is { } destructible)
            sb.Append($"  \"destructible\": {(destructible ? "true" : "false")},\n");
        if (m.FlagPoolJson is { } flagPool)
            sb.Append("  \"flagPool\": ").Append(flagPool).Append(",\n");
        sb.Append($"  \"halfX\": {Num(m.HalfX)},\n");
        sb.Append($"  \"halfZ\": {Num(m.HalfZ)},\n");
        if (m.MaxPlayersSetting > 0)
            sb.Append($"  \"maxPlayers\": {m.MaxPlayersSetting},\n");
        if (m.Skybox is { } skybox)
            sb.Append("  \"skybox\": ").Append(SkyFile.ToJson(skybox)).Append(",\n"); // the horizon colour is the map's sky colour
        else
            sb.Append($"  \"sky\": {Col(m.Sky)},\n");
        if (m.Weather is { } weather)
            sb.Append("  \"weather\": ").Append(weather.ToJson()).Append(",\n");
        if (m.Storm is { } storm)
            sb.Append("  \"storm\": ").Append(storm.ToJson()).Append(",\n");
        if (m.Rain is { } rain)
            sb.Append("  \"rain\": ").Append(rain.ToJson()).Append(",\n");
        if (m.Boundary != null)
            sb.Append("  \"boundary\": ").Append(BoundaryToJson(m.Boundary.Spec)).Append(",\n");
        if (m.Gravity is { } gravity)
            sb.Append("  \"gravity\": ").Append(GravityToJson(gravity)).Append(",\n");
        if (m.Planetoid is { } planetoid)
            sb.Append("  \"planetoid\": ").Append(planetoid.ToJson("  ")).Append(",\n");
        if (m.TerrainSpec != null)
            sb.Append("  \"terrain\": ").Append(m.TerrainSpec.ToJson("  ")).Append(",\n");
        MapObjectiveJson.Write(sb, m);
        sb.Append("  \"ops\": [\n");
        for (var i = 0; i < m.Ops.Count; i++)
        {
            var op = m.Ops[i];
            var method = Builders[op.Name];
            var parts = new List<string> { $"\"op\": {Str(op.Name)}" };
            var ps = method.GetParameters();
            for (var k = 0; k < ps.Length && k < op.Args.Length; k++)
            {
                var p = ps[k];
                var v = op.Args[k];
                if (p.HasDefaultValue && Equals(v, p.DefaultValue))
                    continue; // leave defaults out to keep files short
                if (v is Map.Hole[] { Length: 0 })
                    continue;
                parts.Add($"{Str(p.Name!)}: {Fmt(v)}");
            }
            if (op.Anchor != OpAnchor.Auto)
                parts.Add($"\"anchor\": {Str(op.Anchor.ToString().ToLowerInvariant())}");
            sb.Append("    { ").Append(string.Join(", ", parts)).Append(" }").Append(i < m.Ops.Count - 1 ? ",\n" : "\n");
        }
        sb.Append("  ]");
        if (m.FoliageSection is { } foliage)
            sb.Append(",\n  \"foliage\": ").Append(FoliageToJson(foliage));
        if (m.Movers.Count > 0)
            sb.Append(",\n  \"movers\": ").Append(MoversToJson(m.Movers));
        if (m.Zombies is { } zombies)
            sb.Append(",\n  \"zombies\": ").Append(zombies.Raw); // written back as it was read (MapZombies.cs)
        if (m.Logic is { } logic)
            sb.Append(",\n  \"logic\": ").Append(logic.Raw); // written back as it was read (MapLogic.cs)
        if (m.TestSpec is { } test)
            sb.Append(",\n  \"test\": ").Append(test.Raw); // written back as it was read (MapFile.Test.cs)
        sb.Append("\n}\n");
        return sb.ToString();
    }

    private static string Str(string s) => JsonSerializer.Serialize(s);

    private static string Num(float f) => f.ToString("R", CultureInfo.InvariantCulture);

    private static string Col(Vector3 c) => $"[{Num(c.X)}, {Num(c.Y)}, {Num(c.Z)}]";

    private static string Fmt(object? v) => v switch
    {
        null => "null",
        float f => Num(f),
        int i => i.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        string s => Str(s),
        string[] list => "[" + string.Join(", ", list.Select(Str)) + "]",
        Vector3 c => Col(c),
        float[] nums => "[" + string.Join(", ", nums.Select(Num)) + "]",
        MapJson j => j.Text,
        Map.Hole[] holes => "[" + string.Join(", ", holes.Select(h => $"{{ \"center\": {Num(h.Center)}, \"width\": {Num(h.Width)}, \"bottom\": {Num(h.Bottom)}, \"top\": {Num(h.Top)} }}")) + "]",
        ValueTuple<float, float, float, float> r => $"{{ \"x0\": {Num(r.Item1)}, \"z0\": {Num(r.Item2)}, \"x1\": {Num(r.Item3)}, \"z1\": {Num(r.Item4)} }}",
        _ => throw new MapFileException($"can't write a {v.GetType().Name}"),
    };

    // ---- Reading --------------------------------------------------------------------------

    /// <summary>
    /// Builds a map from a map file. Throws <see cref="MapFileException"/> with a readable message if the file is wrong.
    /// <paramref name="source"/> is the file's path relative to the Maps folder; <paramref name="packDir"/> is the pack
    /// folder its props and models are looked up in first (null: worked out from <paramref name="source"/>; "": none).
    /// </summary>
    public static Map Load(string json, string source, string? packDir = null)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException ex)
        {
            throw new MapFileException($"{source}: not valid JSON ({ex.Message})");
        }
        using (doc)
        {
            var root = doc.RootElement;
            string ReqStr(string name) => Prop(root, name) is { ValueKind: JsonValueKind.String } e ? e.GetString()! : throw new MapFileException($"{source}: missing \"{name}\"");
            var boundaryEl = Prop(root, "boundary") is { ValueKind: not JsonValueKind.Null } be ? be : (JsonElement?)null;
            // With a boundary, halfX / halfZ are worked out from its outline (they're only needed for a rect boundary's size).
            float ReqNum(string name) => Prop(root, name) is { ValueKind: JsonValueKind.Number } e ? e.GetSingle()
                : boundaryEl != null ? 5f : throw new MapFileException($"{source}: missing number \"{name}\"");

            var map = new Map
            {
                SourceTextHash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)), // baked nav graphs are keyed on it (NavBake)
                Name = ReqStr("name"),
                Description = Prop(root, "description") is { ValueKind: JsonValueKind.String } d ? d.GetString()! : "",
                HalfX = Math.Clamp(ReqNum("halfX"), 5f, 40000f), // (on a planetoid the sky's edge from its centre: 37.2 km on Glacier, 32 km in radius since Karl's 4x worlds of 2026-11-19; flat maps stay far under it, most under 1 km)
                HalfZ = Math.Clamp(ReqNum("halfZ"), 5f, 40000f),
                SourceFile = source,
                PackDir = packDir == null ? Map.PackDirFor(source) : packDir.Length > 0 ? packDir : null,
            };
            if (Prop(root, "author") is { ValueKind: JsonValueKind.String } a)
                map.Author = a.GetString()!;
            if (Prop(root, "order") is { ValueKind: JsonValueKind.Number } o)
                map.Order = o.GetInt32();
            if (Prop(root, "maxPlayers") is { ValueKind: JsonValueKind.Number } mp)
                map.MaxPlayersSetting = mp.TryGetInt32(out var mpi) && mpi is >= 2 and <= Map.HardMaxPlayers
                    ? mpi : throw new MapFileException($"{source}: \"maxPlayers\" is a whole number from 2 to {Map.HardMaxPlayers}");
            if (Prop(root, "prototypeGrid") is { ValueKind: JsonValueKind.True })
                map.PrototypeGrid = true;
            if (Prop(root, "penetration") is { ValueKind: JsonValueKind.False })
                map.Penetration = false; // bullets never go through walls here (GamePenetration.cs)
            if (Prop(root, "fallKill") is { ValueKind: not JsonValueKind.Null } fallKillEl) // a void map: falling below this height kills (GameFallKill.cs)
                map.FallKillY = fallKillEl.ValueKind == JsonValueKind.Number && fallKillEl.GetSingle() is >= -4f and <= 55f
                    ? fallKillEl.GetSingle() : throw new MapFileException($"{source}: \"fallKill\" is a height from -4 to 55 (metres)");
            if (Prop(root, "destructible") is { } destructibleEl) // destructible buildings (MapDestruction.Map.cs); without it, the pack's default
                map.DestructibleSetting = destructibleEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? destructibleEl.GetBoolean() : throw new MapFileException($"{source}: \"destructible\" is true or false");
            map.Destructible = map.DestructibleSetting ?? MapPack.DestructibleDefault(map.PackDir);
            if (Prop(root, "flagPool") is { ValueKind: not JsonValueKind.Null } flagPool)
                map.FlagPoolIds = Map.ReadFlagPool(flagPool, source); // the designs random flag props pick from (MapFlags.cs)
            if (Prop(root, "sky") is { } sky)
                map.Sky = ToColour(sky, "sky", source);
            // Sky images are found next to the map file; a map read from text (a round trip) looks in its pack folder.
            var skySource = (Path.GetDirectoryName(source) ?? "").Length > 0 || map.PackDir == null ? source : Path.GetFileName(map.PackDir) + "/" + source;
            if (Prop(root, "skybox") is { } skybox && SkyFile.Parse(skybox, skySource) is { } parsedSky)
            {
                map.Skybox = parsedSky;
                map.Sky = parsedSky.Horizon; // background, fog and UI colour follow the sky's horizon (Source/Render/Sky)
            }
            if (Prop(root, "weather") is { } weatherEl)
                map.Weather = WeatherSettings.Parse(weatherEl, source); // a regional weather simulation (Source/Weather)
            if (Prop(root, "storm") is { } stormEl)
                map.Storm = StormSettings.Parse(stormEl, source); // a cold storm at ground level (Source/Weather/ColdStorm.cs)
            if (Prop(root, "rain") is { } rainEl)
                map.Rain = RainSettings.Parse(rainEl, source); // tropical rain at ground level (Source/Weather/RainStorm.cs)
            if (boundaryEl is { } boundary)
            {
                var spec = ReadBoundary(boundary, source);
                if (spec.Shape == BoundaryShape.Rect && (spec.HalfX <= 0 && Prop(root, "halfX") == null || spec.HalfZ <= 0 && Prop(root, "halfZ") == null))
                    throw new MapFileException($"{source}: boundary: a rect needs \"halfX\" and \"halfZ\" (in the boundary or at the top level)");
                try
                {
                    map.SetBoundary(spec); // before the terrain: halfX / halfZ become the outline's bounding box
                }
                catch (InvalidOperationException ex)
                {
                    throw new MapFileException($"{source}: boundary: {ex.Message}");
                }
            }
            if (Prop(root, "gravity") is { ValueKind: not JsonValueKind.Null } gravity)
                map.Gravity = ReadGravity(gravity, source); // a planet, or gravity zones (MapFile.Gravity.cs)
            if (Prop(root, "planetoid") is { ValueKind: not JsonValueKind.Null } planetoid)
                map.SetPlanetoid(Planetoid.Parse(planetoid, source)); // a whole world with ground all round (Source/Planets/Planetoid.cs)
            if (Prop(root, "city") is { ValueKind: not JsonValueKind.Null } city)
                map.CitySpec = map.Planetoid != null ? CitySpec.Parse(city, source) : throw new MapFileException($"{source}: a city stands on a planetoid"); // docs/planets/CITY.md
            if (Prop(root, "terrain") is { ValueKind: not JsonValueKind.Null } terrain)
                map.SetTerrain(TerrainSpec.Parse(terrain, source)); // before the ops: they're placed on the ground as they run
            try
            {
                map.FinishBoundary(); // the barrier and the edge, on the terrain (no-op without a boundary)
            }
            catch (InvalidOperationException ex)
            {
                throw new MapFileException($"{source}: boundary: {ex.Message}");
            }
            if (Prop(root, "ops") is not { ValueKind: JsonValueKind.Array } ops)
                throw new MapFileException($"{source}: missing \"ops\" list");

            var index = 0;
            foreach (var op in ops.EnumerateArray())
            {
                index++;
                var where = $"{source}, op #{index}";
                if (Prop(op, "op") is not { ValueKind: JsonValueKind.String } nameEl || !Builders.TryGetValue(nameEl.GetString()!, out var method))
                    throw new MapFileException($"{where}: unknown \"op\" {(Prop(op, "op") is { } n ? n.ToString() : "(missing)")}. Known: {string.Join(", ", Builders.Keys.OrderBy(k => k))}");
                if (method.Name == nameof(Map.Prop) && Prop(op, "name") != null)
                    method = Builders[nameof(Map.PlaceProp)]; // { "op": "Prop", "name": "Trash Can", ... } is a prop from the Props folder
                else if (method.Name == nameof(Map.Building) && Prop(op, "name") != null)
                    method = Builders[nameof(Map.PlaceBuilding)]; // { "op": "Building", "name": "Small House", "at": [...] } is a building from the Buildings folder
                var ps = method.GetParameters();
                var args = new object?[ps.Length];
                for (var k = 0; k < ps.Length; k++)
                {
                    var p = ps[k];
                    if (Prop(op, p.Name!) is { } value)
                        args[k] = Convert(value, p.ParameterType, $"{where} ({method.Name}.{p.Name})");
                    else if (p.HasDefaultValue)
                        args[k] = p.DefaultValue;
                    else if (p.ParameterType == typeof(Map.Hole[]))
                        args[k] = Array.Empty<Map.Hole>();
                    else
                        throw new MapFileException($"{where}: {method.Name} needs \"{p.Name}\"");
                }
                map.NextAnchor = Prop(op, "anchor") switch
                {
                    null => OpAnchor.Auto,
                    { ValueKind: JsonValueKind.String } an when Enum.TryParse<OpAnchor>(an.GetString(), true, out var parsed) && Enum.IsDefined(parsed) => parsed,
                    var an => throw new MapFileException($"{where}: \"anchor\" is \"ground\", \"drape\", \"world\" or \"auto\", got {an}"),
                };
                foreach (var prop in op.EnumerateObject())
                    if (prop.Name != "op" && !prop.Name.Equals("anchor", StringComparison.OrdinalIgnoreCase) && !ps.Any(p => string.Equals(p.Name, prop.Name, StringComparison.OrdinalIgnoreCase)))
                        throw new MapFileException($"{where}: {method.Name} has no parameter \"{prop.Name}\" (it takes: {string.Join(", ", ps.Select(p => p.Name))})");
                map.MarkFileOp(index, method.Name); // which op built which boxes and props (MapFileOps.cs, the dev look-at inspector)
                try
                {
                    method.Invoke(map, args);
                }
                catch (TargetInvocationException ex)
                {
                    throw new MapFileException($"{where}: {method.Name} failed: {ex.InnerException?.Message}");
                }
            }
            map.MarkFileOp(0, ""); // closes the list: anything added from here on belongs to no op
            if (Prop(root, "foliage") is { ValueKind: not JsonValueKind.Null } foliage)
            {
                map.FoliageSection = ReadFoliage(foliage, source);
                map.PlantFoliage(); // after the ops, so plants can keep out of what they built
            }
            if (map.Spawns.Count == 0)
                throw new MapFileException($"{source}: no spawn points (add Spawn or RingSpawns ops)");
            if (Prop(root, "movers") is { ValueKind: not JsonValueKind.Null } movers)
            {
                map.Movers.AddRange(ReadMovers(movers, source));
                CheckMoverSweeps(map, source); // before the objectives: automatic hills are picked from the waypoints
            }
            if (Prop(root, "zombies") is { ValueKind: not JsonValueKind.Null } zombies)
                map.Zombies = ZombiesMap.Read(zombies, map, source); // the Zombies mode: areas, doors, windows, buyables (MapZombies.cs)
            if (Prop(root, "sandbox") is { ValueKind: not JsonValueKind.Null } sandbox)
                map.Sandbox = SandboxMap.Read(sandbox, source); // the Sandbox mode: the parts rack, starting constructs, loose parts (MapSandbox.cs)
            map.Sandbox?.Wilds?.Check(map.Planetoid, source); // (its biome rows against the planetoid's biomes)
            if (Prop(root, "logic") is { ValueKind: not JsonValueKind.Null } logic)
                map.ReadLogic(logic, source); // map events: entities wired together (MapLogic.cs); after the movers and the zombies section it refers to
            if (Prop(root, MapTestSpec.Key) is { ValueKind: not JsonValueKind.Null } test)
                map.TestSpec = MapTestSpec.Parse(test, source); // what the "Map contract" self-test checks here (MapFile.Test.cs); not fingerprinted
            MapObjectiveJson.Read(root, map, source);
            map.CheckInsideBoundary(source);
            map.FinishDestruction(); // the destructible chunks' support graph (MapDestruction.Map.cs; no-op without)
            map.FinishProps(); // last: Clutter keeps clear of the spawns, waypoints, objectives and movers above
            return map;
        }
    }

    private static JsonElement? Prop(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var p in obj.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                return p.Value;
        return null;
    }

    private static float Num(JsonElement e, string where) =>
        e.ValueKind == JsonValueKind.Number ? e.GetSingle() : throw new MapFileException($"{where}: expected a number, got {e}");

    private static object? Convert(JsonElement e, Type t, string where)
    {
        if (t == typeof(float))
            return Num(e, where);
        if (t == typeof(int))
            return e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var i) ? i : throw new MapFileException($"{where}: expected a whole number, got {e}");
        if (t == typeof(bool))
            return e.ValueKind is JsonValueKind.True or JsonValueKind.False ? e.GetBoolean() : throw new MapFileException($"{where}: expected true or false, got {e}");
        if (t == typeof(bool?))
            return e.ValueKind is JsonValueKind.True or JsonValueKind.False ? (object?)e.GetBoolean() : e.ValueKind == JsonValueKind.Null ? (object?)null : throw new MapFileException($"{where}: expected true or false, got {e}");
        if (t == typeof(string))
            return e.ValueKind == JsonValueKind.String ? e.GetString() : throw new MapFileException($"{where}: expected text, got {e}");
        if (t == typeof(string[]))
            return e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString()! : throw new MapFileException($"{where}: expected a list of names, got {x}")).ToArray()
                : e.ValueKind == JsonValueKind.String ? new[] { e.GetString()! } : throw new MapFileException($"{where}: expected a list of names, got {e}");
        if (t == typeof(Vector3))
            return ToColour(e, where, "");
        if (t == typeof(Map.Hole[]))
        {
            if (e.ValueKind != JsonValueKind.Array)
                throw new MapFileException($"{where}: expected a list of holes");
            return e.EnumerateArray().Select(h => h.ValueKind == JsonValueKind.Array
                ? new Map.Hole(Num(h[0], where), Num(h[1], where), Num(h[2], where), Num(h[3], where))
                : new Map.Hole(Need(h, "center", where), Need(h, "width", where), Need(h, "bottom", where), Need(h, "top", where))).ToArray();
        }
        if (t == typeof(float[]))
            return e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Select(x => Num(x, where)).ToArray() : throw new MapFileException($"{where}: expected a list of numbers, got {e}");
        if (t == typeof(MapJson?) || t == typeof(MapJson))
            return e.ValueKind == JsonValueKind.Null ? null : e.ValueKind == JsonValueKind.Object ? new MapJson(JsonSerializer.Serialize(e)) : throw new MapFileException($"{where}: expected an object {{ ... }}, got {e}");
        if (Nullable.GetUnderlyingType(t) == typeof(ValueTuple<float, float, float, float>))
        {
            if (e.ValueKind == JsonValueKind.Null)
                return null;
            return e.ValueKind == JsonValueKind.Array
                ? (Num(e[0], where), Num(e[1], where), Num(e[2], where), Num(e[3], where))
                : (Need(e, "x0", where), Need(e, "z0", where), Need(e, "x1", where), Need(e, "z1", where));
        }
        throw new MapFileException($"{where}: unsupported parameter type {t.Name}");
    }

    private static float Need(JsonElement obj, string name, string where) =>
        Prop(obj, name) is { } v ? Num(v, where) : throw new MapFileException($"{where}: missing \"{name}\"");

    /// <summary>Colours are [r, g, b] (0-1) or "#rrggbb".</summary>
    internal static Vector3 ToColour(JsonElement e, string where, string source)
    {
        if (e.ValueKind == JsonValueKind.Array && e.GetArrayLength() == 3)
            return new Vector3(Num(e[0], where), Num(e[1], where), Num(e[2], where));
        if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: 7 } hex && hex[0] == '#'
            && int.TryParse(hex[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return new Vector3(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
        throw new MapFileException($"{source}{where}: colours are [r, g, b] with values 0-1, or \"#rrggbb\"");
    }
}
