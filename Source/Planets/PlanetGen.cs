using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CallOfSlop;

/// <summary>
/// The planet generator in C# (Sean, 2026-11-30: "rebuild the Python script in C# for making planets ... only for new
/// planets or planet overhauls"). Writes <c>Maps/Planetoids/NAME.json</c> for each world defined in
/// <c>Source/Planets/Worlds/</c>; the worlds still made by <c>tools/planets/make_worlds.py</c> stay there until they are
/// overhauled. Unlike the Python tool, a world here is written at its real size: every metre is the ground's own (no
/// GROW). <c>--gen-planet NAME|all [--check]</c> (--check: compare with the committed file, write nothing).
/// The feature keys are PLANETS.md's, the biome keys BIOMES.md's.
/// </summary>
public static class PlanetGen
{
    /// <summary>One world: everything its map file says, as the generator's helpers build it.</summary>
    public sealed class PlanetDef
    {
        public string Name = "", Description = "";
        public int Order, Radius, Strength = 10, MaxPlayers = 8;

        /// <summary>The landing ground's height (m) round the north pole, its flat radius and edge (m).</summary>
        public double Landing, PoleFlat = 70, PoleEdge = 150;

        /// <summary>How far past the radius the sky reaches (m): the map's half size is the radius plus this.</summary>
        public double Sky = 5200;

        public JsonObject Surface = new(), Skybox = new();
        public JsonObject? Rain, Biomes, Wilds;
        public JsonObject Ore = new();
        public List<JsonObject> Features = new();

        /// <summary>Flattened last, in this order: (kind "home" or "data", lat, lon, radius, height, edge).</summary>
        public List<(string Kind, double Lat, double Lon, double Radius, double Height, double Edge)> Sites = new();

        /// <summary>Named places (<c>"planetoid": {"places"}</c>, PlanetPlaces.cs): each a list of (lat, lon), one for a spot, more for a line.</summary>
        public readonly List<(string Name, List<(double Lat, double Lon)> Points)> Places = new();

        /// <summary>Deposits set by hand (<c>"sandbox": {"resources": {"deposits"}}</c>, by lat and lon), beside the seeded ones.</summary>
        public readonly List<JsonObject> Deposits = new();

        /// <summary>A concrete post at the pole (where the creative starts land).</summary>
        public bool PolePost = true;
    }

    private static readonly Dictionary<string, Func<PlanetDef>> Worlds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tangle"] = TangleWorld.Make,
    };

    public static int Cli(string[] args)
    {
        var name = args.SkipWhile(a => !a.Equals("--gen-planet", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() ?? "all";
        var check = args.Any(a => a.Equals("--check", StringComparison.OrdinalIgnoreCase));
        var names = name.Equals("all", StringComparison.OrdinalIgnoreCase) ? Worlds.Keys.ToList() : [name];
        var dir = FindMapsDir();
        var bad = 0;
        foreach (var n in names)
        {
            if (!Worlds.TryGetValue(n, out var make))
            {
                Console.WriteLine($"--gen-planet: no world '{n}' (known: {string.Join(", ", Worlds.Keys)})");
                return 1;
            }
            var text = Write(make());
            var path = Path.Combine(dir, make().Name + ".json");
            var old = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : "";
            if (check)
            {
                var same = old == text;
                Console.WriteLine($"{(same ? "same" : "DIFFERS")}: {path}");
                if (!same)
                    bad++;
                continue;
            }
            File.WriteAllText(path, text);
            Console.WriteLine($"wrote {path}{(old == text ? " (unchanged)" : "")}");
        }
        return bad;
    }

    /// <summary>The repo's Maps/Planetoids (from the working directory up), else the one beside the game.</summary>
    private static string FindMapsDir()
    {
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "Maps", "Planetoids");
            if (Directory.Exists(p) && File.Exists(Path.Combine(d.FullName, "CallOfSlop.csproj")))
                return p;
        }
        return Path.Combine(AppContext.BaseDirectory, "Maps", "Planetoids");
    }

    // ---- The map file ----------------------------------------------------------------------------------------------

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(PlanetDef w) => Build(w).ToJsonString(Pretty).Replace("\r\n", "\n") + "\n";

    public static JsonObject Build(PlanetDef w)
    {
        var top = w.Radius + w.Landing;
        var features = new JsonArray();
        foreach (var f in w.Features)
            features.Add(f.DeepClone());
        foreach (var s in w.Sites)
            features.Add(Flatten(s.Lat, s.Lon, s.Radius, s.Height, s.Edge));
        features.Add(Flatten(90, 0, w.PoleFlat, w.Landing, w.PoleEdge)); // (the landing ground round the pole)
        var planetoid = new JsonObject
        {
            ["radius"] = w.Radius, ["cell"] = 2, ["strength"] = w.Strength, ["surface"] = w.Surface.DeepClone(),
        };
        if (w.Biomes != null)
            planetoid["biomes"] = w.Biomes.DeepClone();
        if (w.Places.Count > 0)
        {
            var places = new JsonObject();
            foreach (var (name, pts) in w.Places)
            {
                var list = new JsonArray();
                foreach (var (la, lo) in pts)
                    list.Add(Arr(la, lo));
                places[name] = list;
            }
            planetoid["places"] = places;
        }
        planetoid["features"] = features;

        double Y(double x, double z, double lift = 0) => Math.Round(Math.Sqrt(top * top - x * x - z * z) + lift, 3);

        var ops = new JsonArray();
        for (var k = 0; k < 8; k++)
            ops.Add(new JsonObject { ["op"] = "SurfaceSpawn", ["lat"] = Math.Round(90 - 14 / top * 180 / Math.PI, 5), ["lon"] = N(22.5 + 45 * k) });
        if (w.PolePost)
            ops.Add(Block(90, 0, 1.2, 6, "#8a8f99"));
        foreach (var s in w.Sites)
            ops.Add(Block(s.Lat, s.Lon, 0.8, 4, s.Kind == "home" ? "#d9c14a" : "#4ab0d9"));

        var map = new JsonObject
        {
            ["format"] = "call-of-slop-map/1", ["name"] = w.Name, ["description"] = w.Description, ["author"] = "Call of Slop",
            ["order"] = w.Order, ["halfX"] = N(Math.Min(w.Radius + w.Sky, 40000)), ["halfZ"] = N(Math.Min(w.Radius + w.Sky, 40000)),
            ["maxPlayers"] = w.MaxPlayers, ["skybox"] = w.Skybox.DeepClone(),
        };
        if (w.Rain != null)
            map["rain"] = w.Rain.DeepClone();
        map["planetoid"] = planetoid;
        var resources = new JsonObject { ["mix"] = w.Ore.DeepClone() };
        if (w.Deposits.Count > 0)
            resources["deposits"] = new JsonArray(w.Deposits.Select(d => (JsonNode)d.DeepClone()).ToArray());
        var sandbox = new JsonObject { ["resources"] = resources };
        if (w.Wilds != null)
            sandbox["wilds"] = w.Wilds.DeepClone();
        map["sandbox"] = sandbox;
        var teams = new JsonArray();
        foreach (var side in new[] { -1, 1 })
        {
            var t = new JsonArray();
            foreach (var (x, z) in new (double, double)[] { (-6, side * 40), (6, side * 40), (-12, side * 36), (12, side * 36) })
                t.Add(Arr(x, Y(x, z, 0.24), z));
            teams.Add(t);
        }
        map["teamSpawns"] = teams;
        map["hills"] = new JsonArray(
            new JsonObject { ["x"] = 30, ["y"] = Y(30, 30), ["z"] = 30, ["radius"] = 6 },
            new JsonObject { ["x"] = -30, ["y"] = Y(30, 30), ["z"] = -30, ["radius"] = 6 });
        map["flags"] = new JsonArray(Arr(0, Y(0, 45, 0.5), -45), Arr(0, Y(0, 45, 0.5), 45));
        map["ops"] = ops;
        return map;

        static JsonObject Block(double lat, double lon, double side, double h, string colour) => new()
        {
            ["op"] = "SurfaceBlock", ["lat"] = N(lat), ["lon"] = N(lon), ["w"] = N(side), ["h"] = N(h), ["d"] = N(side), ["color"] = colour, ["material"] = "Concrete",
        };
    }

    // ---- Helpers the worlds use (PLANETS.md feature keys; BIOMES.md plant keys) ---------------------------------------

    /// <summary>A number as JSON: a whole number written as one, else rounded to 5 places.</summary>
    public static JsonNode N(double x)
    {
        var r = Math.Round(x, 5);
        return r == Math.Floor(r) && Math.Abs(r) < 1e9 ? JsonValue.Create((long)r) : JsonValue.Create(r);
    }

    public static JsonArray Arr(params double[] xs)
    {
        var a = new JsonArray();
        foreach (var x in xs)
            a.Add(N(x));
        return a;
    }

    private static JsonObject With(JsonObject f, (string Key, object Value)[] more)
    {
        foreach (var (k, v) in more)
            f[k] = v switch { double d => N(d), int i => i, bool b => b, string s => s, JsonNode n => n, _ => throw new ArgumentException(k) };
        return f;
    }

    public static JsonObject Noise(double amplitude, double scale, int octaves, int seed, params (string, object)[] more) =>
        With(new JsonObject { ["type"] = "noise", ["amplitude"] = N(amplitude), ["scale"] = N(scale), ["octaves"] = octaves, ["seed"] = seed }, more);

    public static JsonObject Mountain(double lat, double lon, double radius, double height, int seed, double ridges = 0.6, double erosion = 0.7, double warp = 0.35) => new()
    {
        ["type"] = "mountain", ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["height"] = N(height), ["seed"] = seed,
        ["ridges"] = N(ridges), ["erosion"] = N(erosion), ["warp"] = N(warp),
    };

    public static JsonObject Crater(double lat, double lon, double radius, double depth, double rim) => new()
    {
        ["type"] = "crater", ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["depth"] = N(depth), ["rim"] = N(rim),
    };

    public static JsonObject Rift(double lat, double lon, double bearing, double length, double width, double depth, double floor, double wander, int seed) => new()
    {
        ["type"] = "rift", ["lat"] = N(lat), ["lon"] = N(lon), ["bearing"] = N(bearing), ["length"] = N(length), ["width"] = N(width),
        ["depth"] = N(depth), ["floor"] = N(floor), ["wander"] = N(wander), ["seed"] = seed,
    };

    public static JsonObject Terrace(double step, double sharp, double lat, double lon, double radius, double edge) => new()
    {
        ["type"] = "terrace", ["step"] = N(step), ["sharp"] = N(sharp), ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["edge"] = N(edge),
    };

    public static JsonObject Sea(double lat, double lon, double radius, double depth, double edge, double coast, bool water, int seed) => new()
    {
        ["type"] = "sea", ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["depth"] = N(depth), ["edge"] = N(edge),
        ["coast"] = N(coast), ["water"] = water, ["seed"] = seed,
    };

    /// <summary>A field of karst towers (PLANETS.md "karst"): towers of radius <paramref name="width"/> and about <paramref name="height"/> m in cells <paramref name="spacing"/> m across.</summary>
    public static JsonObject Karst(double lat, double lon, double radius, double edge, double spacing, double width, double height, double flat, double share, int seed) => new()
    {
        ["type"] = "karst", ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["edge"] = N(edge), ["spacing"] = N(spacing),
        ["width"] = N(width), ["height"] = N(height), ["flat"] = N(flat), ["share"] = N(share), ["seed"] = seed,
    };

    /// <summary>A table mountain (PLANETS.md "escarpment"): a flat top <paramref name="height"/> m over the ground at its foot, sheer walls and a talus apron.</summary>
    public static JsonObject Tepui(double lat, double lon, double radius, double height, int seed, params (string, object)[] more) =>
        With(new JsonObject { ["type"] = "escarpment", ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["height"] = N(height), ["seed"] = seed }, more);

    /// <summary>A fault scarp (an open escarpment): a wall <paramref name="length"/> m along <paramref name="bearing"/>, high ground <paramref name="radius"/> m deep on its left.</summary>
    public static JsonObject Scarp(double lat, double lon, double bearing, double length, double radius, double height, int seed, params (string, object)[] more) =>
        With(new JsonObject
        {
            ["type"] = "escarpment", ["lat"] = N(lat), ["lon"] = N(lon), ["open"] = true, ["bearing"] = N(bearing), ["length"] = N(length),
            ["radius"] = N(radius), ["height"] = N(height), ["seed"] = seed,
        }, more);

    /// <summary>A field of knolls (PLANETS.md "hummocks"); a stretch over 1 makes drumlins along the bearing.</summary>
    public static JsonObject Hummocks(double lat, double lon, double radius, double spacing, double width, double height, double share, int seed, params (string, object)[] more) =>
        With(new JsonObject
        {
            ["type"] = "hummocks", ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["spacing"] = N(spacing), ["width"] = N(width),
            ["height"] = N(height), ["share"] = N(share), ["seed"] = seed,
        }, more);

    /// <summary>A field of small rock outcrops (PLANETS.md "outcrops"): slabs about <paramref name="width"/> m in radius and <paramref name="height"/> m high in cells <paramref name="spacing"/> m across.</summary>
    public static JsonObject Outcrops(double lat, double lon, double radius, double spacing, double width, double height, double share, int seed, params (string, object)[] more) =>
        With(new JsonObject
        {
            ["type"] = "outcrops", ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["spacing"] = N(spacing), ["width"] = N(width),
            ["height"] = N(height), ["share"] = N(share), ["seed"] = seed,
        }, more);

    /// <summary>Gullies down a mountain's flanks round its centre (PLANETS.md "gullies").</summary>
    public static JsonObject Gullies(double lat, double lon, double radius, double inner, double depth, double spacing, int seed, params (string, object)[] more) =>
        With(new JsonObject
        {
            ["type"] = "gullies", ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["inner"] = N(inner), ["depth"] = N(depth),
            ["spacing"] = N(spacing), ["seed"] = seed,
        }, more);

    /// <summary>A river (PLANETS.md "river") traced down the ground from its source along <paramref name="bearing"/> until a sea or <paramref name="length"/> m.</summary>
    public static JsonObject River(double lat, double lon, double bearing, double length, double width, double mouth, int seed, params (string, object)[] more) =>
        With(new JsonObject
        {
            ["type"] = "river", ["lat"] = N(lat), ["lon"] = N(lon), ["bearing"] = N(bearing), ["length"] = N(length), ["width"] = N(width),
            ["mouth"] = N(mouth), ["seed"] = seed,
        }, more);

    /// <summary>
    /// A river along a rift's wandering centre line (the rift's own numbers, as <see cref="Rift"/> takes them), its ends
    /// <paramref name="trim"/> of the length in from the rift's: it runs whichever way the rift's level floor falls.
    /// </summary>
    public static JsonObject RiverAlongRift(double radius, double lat, double lon, double bearing, double length, double width, double wander, int riftSeed,
                                            double riverWidth, double mouth, int seed, double trim = 0.04, params (string, object)[] more)
    {
        double la = lat * Math.PI / 180, lo = lon * Math.PI / 180;
        double dx = Math.Cos(la) * Math.Sin(lo), dy = Math.Sin(la), dz = Math.Cos(la) * Math.Cos(lo);
        double ex = dz, ez = -dx;
        var el = Math.Sqrt(ex * ex + ez * ez);
        if (el < 1e-9) { ex = 1; ez = 0; el = 1; }
        ex /= el; ez /= el;
        double nx = dy * ez, ny = dz * ex - dx * ez, nz = -dy * ex; // (up x east, ey = 0)
        double sin = Math.Sin(bearing * Math.PI / 180), cos = Math.Cos(bearing * Math.PI / 180);
        double half = length * 0.5, g = Math.Max(width * 0.5 * 8, 1);
        var pts = new List<(double Lat, double Lon)>();
        var count = Math.Max((int)(length * (1 - 2 * trim) / 150), 2);
        for (var i = 0; i <= count; i++)
        {
            var along = -half * (1 - 2 * trim) + i * length * (1 - 2 * trim) / count;
            var across = wander > 0 ? -wander * Planetoid.Noise3(along / g, 0.5, 0.5, riftSeed) : 0;
            double east = along * sin + across * cos, north = along * cos - across * sin;
            var d = Math.Sqrt(east * east + north * north);
            double px = dx, py = dy, pz = dz;
            if (d > 1e-9)
            {
                double c = Math.Cos(d / radius), s = Math.Sin(d / radius);
                double tx = (ex * east + nx * north) / d, ty = (ny * north) / d, tz = (ez * east + nz * north) / d;
                px = dx * c + tx * s; py = dy * c + ty * s; pz = dz * c + tz * s;
            }
            pts.Add((Math.Asin(Math.Clamp(py, -1, 1)) * 180 / Math.PI, Math.Atan2(px, pz) * 180 / Math.PI));
        }
        var path = new JsonArray();
        for (var i = 1; i < pts.Count; i++)
            path.Add(Arr(Math.Round(pts[i].Lat, 5), Math.Round(pts[i].Lon, 5)));
        return With(new JsonObject
        {
            ["type"] = "river", ["lat"] = N(pts[0].Lat), ["lon"] = N(pts[0].Lon), ["path"] = path, ["width"] = N(riverWidth), ["mouth"] = N(mouth),
            ["seed"] = seed,
        }, more);
    }

    /// <summary>
    /// A field or clearing (PLANETS.md "field"): <paramref name="length"/> by <paramref name="width"/> m along
    /// <paramref name="bearing"/>, planted with field biome <paramref name="crop"/>; terraces, flattening, overgrowth and the
    /// outline's shape go in <paramref name="more"/> (step, sharp, flat, cut, overgrown, square, wander, edge).
    /// </summary>
    public static JsonObject Field(double lat, double lon, double length, double width, double bearing, int crop, int seed, params (string, object)[] more) =>
        With(new JsonObject
        {
            ["type"] = "field", ["lat"] = N(lat), ["lon"] = N(lon), ["length"] = N(length), ["width"] = N(width), ["bearing"] = N(bearing),
            ["crop"] = crop, ["seed"] = seed,
        }, more);

    /// <summary>A field biome: no climate of its own, only the fields whose crop is <paramref name="field"/>.</summary>
    public static JsonObject FieldBiome(string name, int field, string grass, string dirt, params JsonObject[] plants)
    {
        var list = new JsonArray();
        foreach (var p in plants)
            list.Add(p);
        return new JsonObject { ["name"] = name, ["field"] = field, ["grass"] = grass, ["dirt"] = dirt, ["plants"] = list };
    }

    /// <summary>More keys on a feature (a rift's steps, fall and sides, say).</summary>
    public static JsonObject More(JsonObject f, params (string, object)[] more) => With(f, more);

    public static JsonObject Flatten(double lat, double lon, double radius, double height, double edge) => new()
    {
        ["type"] = "flatten", ["lat"] = N(lat), ["lon"] = N(lon), ["radius"] = N(radius), ["height"] = N(height), ["edge"] = N(edge),
    };

    /// <summary>One plant of a biome: density per square metre at High quality, size [low, high].</summary>
    public static JsonObject Plant(string type, double density, double sizeLow, double sizeHigh, string colour, params (string, object)[] more) =>
        With(new JsonObject { ["type"] = type, ["density"] = N(density), ["size"] = Arr(sizeLow, sizeHigh), ["color"] = colour }, more);

    /// <summary>A monolith: a plant with rock-country defaults (wide patches, little colour stray).</summary>
    public static JsonObject Monolith(string type, double density, double sizeLow, double sizeHigh, string colour, params (string, object)[] more)
    {
        var p = Plant(type, density, sizeLow, sizeHigh, colour, ("slope", 24.0), ("patch", 0.8), ("patchScale", 1500.0), ("jitter", 0.08));
        return With(p, more);
    }

    public static JsonObject Biome(string name, double wetLow, double wetHigh, double heightLow, double heightHigh, double slope,
        string grass, string dirt, string rock, params JsonObject[] plants)
    {
        var list = new JsonArray();
        foreach (var p in plants)
            list.Add(p);
        return new JsonObject
        {
            ["name"] = name, ["wet"] = Arr(wetLow, wetHigh), ["height"] = Arr(heightLow, heightHigh), ["slope"] = N(slope),
            ["grass"] = grass, ["dirt"] = dirt, ["rock"] = rock, ["plants"] = list,
        };
    }
}
