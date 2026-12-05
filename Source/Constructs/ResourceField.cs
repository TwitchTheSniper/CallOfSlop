using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>One kind of raw resource (<c>Constructs/Resources.json</c>): how its deposits scatter and what they give.</summary>
public sealed class ResourceKind
{
    public string Name = "", Material = "";
    public bool Surface; // surface: trees a Saw Module cuts; else underground: a Drill Module taps it
    public float Cell = 250, Chance = 0.5f, RadiusMin = 50, RadiusMax = 100, AspectMin = 0.5f, AspectMax = 1f;
    public int Units = 1000; // a tree's wood (surface kinds; an underground deposit's amount comes from its body)
    public OreBody? Body; // underground: the shape of its ore bodies and their ranges (ResourceBodies.cs)
    public int MinTier = 1; // the lowest tier of Saw or Drill Module that works it
    public bool Deep; // underground: under the rock, so a drill bores its whole hole before it strikes it (DrillShaft.Bored)
    public float RegrowSeconds = ResourceTable.DefaultRegrowSeconds; // a felled tree grows back after this long (0: never); surface kinds only
    public float OutcropSpacing, OutcropSizeMin, OutcropSizeMax; // underground: the rocks that show it on the surface (spacing 0: none; ResourceOutcrops.cs)
    public Vector3 OutcropTint;
    public Vector3 GroundTint; // underground: the colour a planetoid's ground takes over the deposit ("ground"; default: the outcrop's tint)
}

/// <summary>The table of resource kinds. A bad file gives no kinds with <see cref="Problem"/> (a world without deposits).</summary>
public sealed class ResourceTable
{
    public const string Format = "call-of-slop-resources/1";
    public const int MaxKinds = 16;
    public const float DefaultRegrowSeconds = 1800;

    public readonly List<ResourceKind> Kinds = new();
    public float MinWorldHalf = 150; // a smaller world generates nothing (the Construct Yard); its map may still place deposits
    public float PlanetCell = 1, PlanetRadius = 1; // a planetoid's deposits: cell and radius times these ("planet"; their bodies hold what their size holds)
    public float PlanetGround = 0.6f; // how much of a deposit's ground colour shows at its middle on a planetoid (0: none)
    public string Problem = "";

    private static ResourceTable? _current;

    public static string FilePath => Path.Combine(AppFolders.Data, "Constructs", "Resources.json");

    /// <summary>The table in use (loaded once).</summary>
    public static ResourceTable Current => _current ??= Load(FilePath);

    /// <summary>Sets the table in use (the self-test; null: load the file again).</summary>
    public static void Use(ResourceTable? t) => _current = t;

    public int IndexOf(string name) => Kinds.FindIndex(k => k.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static ResourceTable Load(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ResourceTable { Problem = $"{Path.GetFileName(path)}: {ex.Message}" };
        }
    }

    public static ResourceTable Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out var f) || f.GetString() != Format)
                throw new FormatException($"\"format\" must be \"{Format}\"");
            var t = new ResourceTable();
            if (root.TryGetProperty("minWorldHalf", out var mh))
                t.MinWorldHalf = mh.GetSingle();
            if (root.TryGetProperty("planet", out var pe))
            {
                t.PlanetCell = pe.TryGetProperty("cell", out var v) ? v.GetSingle() : 1;
                t.PlanetRadius = pe.TryGetProperty("radius", out v) ? v.GetSingle() : 1;
                t.PlanetGround = pe.TryGetProperty("ground", out v) ? v.GetSingle() : t.PlanetGround;
                if (t.PlanetCell is < 0.25f or > 20 || t.PlanetRadius is < 0.25f or > 8 || t.PlanetGround is < 0 or > 1)
                    throw new FormatException("\"planet\": cell 0.25 to 20, radius 0.25 to 8, ground 0 to 1 (an underground deposit's amount comes from its body)");
            }
            if (!root.TryGetProperty("kinds", out var kinds) || kinds.ValueKind != JsonValueKind.Array || kinds.GetArrayLength() is 0 or > MaxKinds)
                throw new FormatException($"\"kinds\" lists 1 to {MaxKinds} resource kinds");
            foreach (var e in kinds.EnumerateArray())
                t.Kinds.Add(ReadKind(e));
            if (t.Kinds.Select(k => k.Name.ToLowerInvariant()).Distinct().Count() != t.Kinds.Count)
                throw new FormatException("a resource kind's name is used twice");
            return t;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new ResourceTable { Problem = ex.Message };
        }
    }

    private static void ReadOutcrop(JsonElement e, ResourceKind k)
    {
        if (!e.TryGetProperty("outcrop", out var o))
            return;
        var (t, s) = (o.GetProperty("tint"), o.GetProperty("size"));
        k.OutcropTint = new Vector3(t[0].GetSingle(), t[1].GetSingle(), t[2].GetSingle());
        k.OutcropSpacing = o.GetProperty("spacing").GetSingle();
        (k.OutcropSizeMin, k.OutcropSizeMax) = (s[0].GetSingle(), s[1].GetSingle());
        k.GroundTint = k.OutcropTint;
        if (o.TryGetProperty("ground", out var g))
            k.GroundTint = new Vector3(g[0].GetSingle(), g[1].GetSingle(), g[2].GetSingle());
        if (k.Surface || k.OutcropSpacing < 2 || k.OutcropSizeMin <= 0 || k.OutcropSizeMax < k.OutcropSizeMin || k.OutcropSizeMax > 5
            || k.OutcropTint.X is < 0 or > 1 || k.OutcropTint.Y is < 0 or > 1 || k.OutcropTint.Z is < 0 or > 1
            || k.GroundTint.X is < 0 or > 1 || k.GroundTint.Y is < 0 or > 1 || k.GroundTint.Z is < 0 or > 1)
            throw new FormatException($"resource kind \"{k.Name}\": an outcrop is for an underground kind: spacing at least 2, size above 0 up to 5 (low, high), tint and ground 0 to 1");
    }

    private static ResourceKind ReadKind(JsonElement e)
    {
        var k = new ResourceKind
        {
            Name = e.GetProperty("name").GetString() ?? "",
            Material = e.GetProperty("material").GetString() ?? "",
            Cell = e.GetProperty("cell").GetSingle(),
            Chance = e.GetProperty("chance").GetSingle(),
        };
        k.Surface = e.GetProperty("layer").GetString() switch
        {
            "surface" => true,
            "underground" => false,
            var l => throw new FormatException($"{k.Name}: \"layer\" is \"surface\" or \"underground\", not \"{l}\""),
        };
        var r = e.GetProperty("radius");
        var a = e.GetProperty("aspect");
        (k.RadiusMin, k.RadiusMax) = (r[0].GetSingle(), r[1].GetSingle());
        (k.AspectMin, k.AspectMax) = (a[0].GetSingle(), a[1].GetSingle());
        if (e.TryGetProperty("regrowSeconds", out var regrow))
            k.RegrowSeconds = regrow.GetSingle();
        if (e.TryGetProperty("minTier", out var tier))
            k.MinTier = tier.GetInt32();
        k.Deep = e.TryGetProperty("deep", out var deep) && deep.GetBoolean();
        if (k.Surface)
            k.Units = e.GetProperty("units").GetInt32();
        else if (e.TryGetProperty("units", out _))
            throw new FormatException($"resource kind \"{k.Name}\": an underground kind's amount comes from its \"body\" (ore by volume), not \"units\"");
        else if (e.TryGetProperty("body", out var body))
            k.Body = OreBody.Read(body, k.Name);
        else
            throw new FormatException($"resource kind \"{k.Name}\": an underground kind needs a \"body\" (family, cover, thickness, grade)");
        ReadOutcrop(e, k);
        if (k.Name.Length == 0 || RecyclingTable.Current.IdOf(k.Material) == 0)
            throw new FormatException($"resource kind \"{k.Name}\": \"{k.Material}\" isn't a bulk material");
        if (k.MinTier is < 1 or > ConstructParts.MaxTier)
            throw new FormatException($"resource kind \"{k.Name}\": minTier is 1 to {ConstructParts.MaxTier}");
        if (k.Cell < 32 || k.Chance is < 0 or > 1 || k.RadiusMin < 4 || k.RadiusMax < k.RadiusMin || k.AspectMin <= 0 || k.AspectMax > 1 || k.AspectMax < k.AspectMin || k.Units < 1 || k.RegrowSeconds < 0)
            throw new FormatException($"resource kind \"{k.Name}\": cell is at least 32, chance 0 to 1, radius at least 4 (low, high), aspect above 0 up to 1 (low, high), units at least 1, regrowSeconds not below 0");
        return k;
    }
}

/// <summary>
/// A world's raw resources (decision 14; docs/sandbox/CONSTRUCTS.md "Gathering"): plentiful but grouped by type. Deposits
/// are generated from the map's name (or its "resources" seed) and the table, so every peer holds the same field and
/// no map file has to change; a map's sandbox section may add deposits or turn generation off. A forest grows trees on
/// a fixed lattice, so a tree is known by its lattice cell (<see cref="TreeKey"/>) and only felled ones are stored or
/// sent. The server cuts, drills and regrows; a client hears felled and regrown trees (<see cref="Msg.ResourceFell"/>,
/// <see cref="Msg.ResourceGrew"/>). Trees are solid without being map data (ResourceTrunks.cs). Nothing here allocates
/// per tick except a part-cut tree's entry and a felled tree's.
/// </summary>
public sealed partial class ResourceField
{
    public const float TreeSpacing = 6f; // the forest lattice (metres)
    public const float TreeKeep = 0.8f; // the share of lattice cells in a forest that hold a tree
    public const float EdgeThin = 0.04f; // strength below which the edge of a deposit is bare
    public const float DrawRadius = 800f, DrawMove = 150f;
    public const int MaxDrawnTrees = 30000;
    private static readonly Vector3 Bark = new(0.33f, 0.25f, 0.17f);
    public const float SawHeight = 6f; // how far from the ground a saw's work box still reaches a trunk

    private struct Deposit
    {
        public int Kind, Left;
        public byte Face; // (a planetoid's cube face; 0 on a flat map)
        public float X, Z, Rx, Rz, Cos, Sin, Phase;
        // Its ore body (underground kinds; ResourceBodies.cs): drawn from Seed and its kind's "body" ranges.
        public uint Seed;
        public float Cover, Thick, Tan, Grade, Depth;
        public byte Branches;
        public int Total; // what the body holds when full (ore units)
    }

    private readonly Map _map;
    private readonly Planetoid? _planet; // a round world: deposits lie on its six cube faces (ResourceSphere.cs)
    private readonly int _faces; // 1 on a flat map, 6 on a planetoid
    private readonly float _halfX, _halfZ; // half the field's size (m): the map's, or a planetoid face's
    private readonly ResourceTable _table;
    private readonly uint _seed;
    private readonly List<Deposit> _deposits = new();
    private readonly int[][] _grid; // per kind: a cell's deposit index, or -1
    private readonly int[] _nx, _nz;
    private readonly float[] _cell, _rmax; // per kind: the cell and largest radius in use (a planetoid's are the table's times its "planet" scales)
    private readonly List<int> _placed = new(); // deposits the map placed (found by a plain scan: there are few)
    private readonly HashSet<uint> _blocked = new(); // lattice cells under the map's solid boxes
    private readonly ConcurrentDictionary<uint, byte> _felled = new(); // (read by collision queries, also a background vantage build)
    private readonly Dictionary<uint, int> _cut = new(); // a tree part cut: the wood taken so far (server)
    private readonly Dictionary<uint, int> _spots = new(); // a drill spot's units taken so far (server; SpotKey)
    private readonly PriorityQueue<uint, long> _regrow = new(); // felled trees by the tick they grow back (server)
    private long _clock; // ticks gathered so far this match (server)
    private List<FoliageInstance> _drawn = new();
    private Vector3 _drawnAt = new(float.MaxValue);
    private int _drawGen; // goes up when a felled or regrown tree changes what is drawn: a list built before it is thrown away

    /// <summary>Goes up whenever the drawn trees change (the renderer rebuilds only then).</summary>
    public int DrawVersion { get; private set; }

    public IReadOnlyList<FoliageInstance> Drawn => _drawn;
    public ICollection<uint> Felled => _felled.Keys; // (a copy: for a joiner and the self-test; a tick asks IsFelled)
    public int FelledCount => _felled.Count;
    public bool IsFelled(uint key) => _felled.ContainsKey(key);
    public int DepositCount => _deposits.Count;
    public ResourceTable Table => _table;

    /// <summary>The ground under a point.</summary>
    public float Ground(float x, float z) => _map.GroundHeight(x, z);

    /// <summary>The world's terrain, if it has one (a drill's hole: ConstructDrillShaft.cs).</summary>
    public TerrainData? Terrain => _map.Terrain;

    /// <summary>What trees give (the first surface kind's material).</summary>
    public string WoodMaterial => _table.Kinds.Find(k => k.Surface)?.Material ?? "";

    /// <summary>The lowest tier of Saw Module that cuts trees (the first surface kind's, as <see cref="WoodMaterial"/>).</summary>
    public int WoodMinTier => _table.Kinds.Find(k => k.Surface)?.MinTier ?? 1;

    public ResourceField(Map map, ResourceTable table, SandboxResources? rules)
    {
        _map = map;
        _table = table;
        _seed = rules is { Seed: not 0 } ? (uint)rules.Seed : Hash(map.Name);
        var n = table.Kinds.Count;
        _grid = new int[n][];
        _nx = new int[n];
        _nz = new int[n];
        _cell = new float[n];
        _rmax = new float[n];
        _planet = map.Planetoid;
        _faces = _planet != null ? 6 : 1;
        (_halfX, _halfZ) = _planet != null ? (FaceHalf(_planet), FaceHalf(_planet)) : (map.HalfX, map.HalfZ);
        var generate = (rules?.Generate ?? true) && Math.Min(_halfX, _halfZ) >= table.MinWorldHalf;
        for (var k = 0; k < n; k++)
        {
            var kind = table.Kinds[k];
            var chance = kind.Chance * (rules != null && rules.Mix.TryGetValue(kind.Name, out var mul) ? mul : 1f);
            var here = generate && chance > 0 && !(kind.Surface && _planet != null); // (no forests on a round world yet: trees stand along +Y)
            // A planetoid's deposits are fewer and bigger (Sean, 2026-11-22): rare to find, but one in sight stays in sight a long walk.
            _cell[k] = kind.Cell * (_planet != null ? table.PlanetCell : 1);
            _rmax[k] = kind.RadiusMax * (_planet != null ? table.PlanetRadius : 1);
            _nx[k] = here ? (int)MathF.Ceiling(_halfX * 2 / _cell[k]) : 0;
            _nz[k] = here ? (int)MathF.Ceiling(_halfZ * 2 / _cell[k]) : 0;
            _grid[k] = new int[_faces * _nx[k] * _nz[k]];
            Array.Fill(_grid[k], -1);
            for (var f = 0; f < _faces; f++)
                for (var z = 0; z < _nz[k]; z++)
                    for (var x = 0; x < _nx[k]; x++)
                        Generate(k, kind, chance, f, x, z);
        }
        if (rules != null)
            foreach (var p in rules.Deposits)
            {
                var kind = table.IndexOf(p.Kind);
                // A planetoid takes placed deposits by latitude and longitude only (survival start brief D: the start district's
                // ore), each on the cube face its middle lies on; a flat map by x and z.
                if (kind < 0 || p.OnSphere != (_planet != null) || _planet != null && table.Kinds[kind].Surface)
                {
                    if (kind >= 0)
                        Console.WriteLine($"[resources] REFUSED placed {p.Kind}: {(_planet != null ? "a planetoid's deposit needs lat and lon, and no forest" : "a flat map's deposit needs x and z")}");
                    continue;
                }
                var (face, x, z) = (0, p.X, p.Z);
                var (cos, sin) = (MathF.Cos(p.Yaw * MathF.PI / 180f), MathF.Sin(p.Yaw * MathF.PI / 180f));
                if (_planet != null)
                {
                    var dir = Planetoid.DirOfLatLon(p.Lat, p.Lon);
                    LocateDir(dir, out face, out x, out z);
                    (cos, sin) = FaceYaw(face, dir, p.Yaw);
                }
                _placed.Add(_deposits.Count);
                var dep = new Deposit { Face = (byte)face, Kind = kind, X = x, Z = z, Rx = p.Radius, Rz = p.Radius * p.Aspect, Cos = cos, Sin = sin };
                MakeBody(ref dep, table.Kinds[kind], Mix(Mix(_seed ^ 0x9AC3D000u, (uint)_placed.Count), (uint)kind), p.Cover, p.Grade, p.Thickness);
                _deposits.Add(dep);
            }
        if (_planet != null)
            SphereReady();
        foreach (var b in map.Solid)
            BlockLattice(b);
        BuildForestMask();
    }

    private void Generate(int k, ResourceKind kind, float chance, int face, int cx, int cz)
    {
        var h = Mix(Mix(Mix(face == 0 ? _seed : Mix(_seed, 0xFACE0000u + (uint)face), (uint)k), (uint)cx), (uint)cz);
        if (Unit(ref h) >= chance)
            return;
        var x = -_halfX + (cx + Unit(ref h)) * _cell[k];
        var z = -_halfZ + (cz + Unit(ref h)) * _cell[k];
        var r = (kind.RadiusMin + Unit(ref h) * (kind.RadiusMax - kind.RadiusMin)) * (_rmax[k] / kind.RadiusMax);
        var aspect = kind.AspectMin + Unit(ref h) * (kind.AspectMax - kind.AspectMin);
        var yaw = Unit(ref h) * MathF.PI;
        _grid[k][(face * _nz[k] + cz) * _nx[k] + cx] = _deposits.Count;
        var d = new Deposit { Face = (byte)face, Kind = k, X = x, Z = z, Rx = r, Rz = r * aspect, Cos = MathF.Cos(yaw), Sin = MathF.Sin(yaw), Phase = Unit(ref h) * 6.28f };
        if (!kind.Surface)
            MakeBody(ref d, kind, Mix(h, 0xB0D1E5u)); // (after the plan's draws: the plans stay where they were)
        _deposits.Add(d);
    }

    private void BlockLattice(Box b)
    {
        var lo = b.Min;
        var hi = b.Max;
        // (ground slabs and walls around a whole map don't stop a forest: only what stands on it does)
        if (hi.Y - lo.Y < 0.4f || hi.X - lo.X > 80 || hi.Z - lo.Z > 80)
            return;
        for (var iz = Lattice(lo.Z - 1); iz <= Lattice(hi.Z + 1); iz++)
            for (var ix = Lattice(lo.X - 1); ix <= Lattice(hi.X + 1); ix++)
                _blocked.Add(TreeKey(ix, iz));
    }

    /// <summary>What a deposit holds when full: its body's ore (underground), else nothing (a forest's trees are counted one by one).</summary>
    private int Full(in Deposit d) => d.Total;

    /// <summary>The lattice cell holding a coordinate.</summary>
    public static int Lattice(float v) => (int)MathF.Floor(v / TreeSpacing);

    /// <summary>A tree's id: its lattice cell.</summary>
    public static uint TreeKey(int ix, int iz) => (uint)(ix + 32768) << 16 | (uint)(iz + 32768) & 0xFFFF;

    private float Strength(in Deposit d, float x, float z)
    {
        float dx = x - d.X, dz = z - d.Z;
        var u = (dx * d.Cos + dz * d.Sin) / d.Rx;
        var v = (dz * d.Cos - dx * d.Sin) / d.Rz;
        var edge = 1f + 0.22f * MathF.Sin(u * 3.1f + d.Phase) * MathF.Cos(v * 2.7f + d.Phase);
        return edge - MathF.Sqrt(u * u + v * v);
    }

    /// <summary>The strongest deposit of the wanted layer here, or -1. Strength above 0 is inside it.</summary>
    private int At(float x, float z, bool surface, bool withLeft, out float best, int face = 0)
    {
        best = 0;
        var found = -1;
        for (var k = 0; k < _grid.Length; k++)
        {
            var kind = _table.Kinds[k];
            if (kind.Surface != surface || _nx[k] == 0)
                continue;
            var cx = (int)MathF.Floor((x + _halfX) / _cell[k]);
            var cz = (int)MathF.Floor((z + _halfZ) / _cell[k]);
            var reach = (int)MathF.Ceiling(_rmax[k] * 1.25f / _cell[k]);
            for (var j = Math.Max(cz - reach, 0); j <= Math.Min(cz + reach, _nz[k] - 1); j++)
                for (var i = Math.Max(cx - reach, 0); i <= Math.Min(cx + reach, _nx[k] - 1); i++)
                {
                    var di = _grid[k][(face * _nz[k] + j) * _nx[k] + i];
                    if (di >= 0)
                        Consider(di, x, z, withLeft, ref best, ref found);
                }
        }
        foreach (var di in _placed)
            if (_deposits[di].Face == face && _table.Kinds[_deposits[di].Kind].Surface == surface)
                Consider(di, x, z, withLeft, ref best, ref found);
        return found;
    }

    private void Consider(int di, float x, float z, bool withLeft, ref float best, ref int found)
    {
        var d = _deposits[di];
        if (withLeft && d.Left <= 0)
            return;
        var s = Strength(d, x, z);
        if (s > best)
            (best, found) = (s, di);
    }

    /// <summary>The name of the resource layer under a point, or null (the look text and the self-test).</summary>
    public ResourceKind? KindAt(float x, float z, bool surface)
    {
        if (_planet != null)
            return null; // (a round world is asked by a point: ResourceSphere.cs)
        var i = At(x, z, surface, false, out _);
        return i < 0 ? null : _table.Kinds[_deposits[i].Kind];
    }

    /// <summary>Server: the underground kind a drill here would tap: the strongest deposit with anything left, or null.</summary>
    public ResourceKind? TappableAt(float x, float z)
    {
        if (_planet != null)
            return null;
        var i = At(x, z, false, true, out _);
        return i < 0 ? null : _table.Kinds[_deposits[i].Kind];
    }

    /// <summary>Does the lattice cell hold a tree, felled or not? Same answer on every peer.</summary>
    public bool TreeAt(int ix, int iz, out float x, out float z, out uint hash)
    {
        hash = Mix(Mix(_seed ^ 0x51ed27u, (uint)ix), (uint)iz);
        var keep = Unit(ref hash);
        x = (ix + 0.2f + 0.6f * Unit(ref hash)) * TreeSpacing;
        z = (iz + 0.2f + 0.6f * Unit(ref hash)) * TreeSpacing;
        if (keep >= TreeKeep || MathF.Abs(x) > _map.HalfX - 2 || MathF.Abs(z) > _map.HalfZ - 2 || !InForestMask(ix, iz))
            return false;
        return InForest(TreeKey(ix, iz), x, z);
    }

    /// <summary>The nearest standing tree within <paramref name="reach"/> metres (flat distance) of a point, or false.</summary>
    public bool NearestTree(Vector3 at, float reach, out uint key)
    {
        key = 0;
        var best = reach * reach;
        var found = false;
        for (var iz = Lattice(at.Z - reach); iz <= Lattice(at.Z + reach); iz++)
            for (var ix = Lattice(at.X - reach); ix <= Lattice(at.X + reach); ix++)
            {
                var k = TreeKey(ix, iz);
                if (_felled.ContainsKey(k) || !TreeAt(ix, iz, out var x, out var z, out _))
                    continue;
                var d = (x - at.X) * (x - at.X) + (z - at.Z) * (z - at.Z);
                if (d <= best)
                    (best, key, found) = (d, k, true);
            }
        return found;
    }

    /// <summary>Server: takes wood from a tree. Returns the units, and says when that felled it.</summary>
    public int Cut(uint key, int want, out bool felled)
    {
        var whole = _table.Kinds.Find(k => k.Surface)?.Units ?? 1;
        _cut.TryGetValue(key, out var done);
        var take = Math.Min(want, whole - done);
        felled = done + take >= whole;
        if (felled)
        {
            _cut.Remove(key);
            Fell(key);
            ScheduleRegrow(key);
        }
        else
            _cut[key] = done + take;
        return take;
    }

    /// <summary>Marks a tree felled (the server's cut, or a client hearing of it). What's left is a stump, and a stump isn't solid.</summary>
    public void Fell(uint key)
    {
        if (_felled.TryAdd(key, 0))
            Redraw();
    }

    /// <summary>A felled tree stands again (the server's regrowth, or a client hearing of it).</summary>
    public void Grow(uint key)
    {
        if (_felled.TryRemove(key, out _))
            Redraw();
    }

    private void Redraw()
    {
        _drawnAt = new Vector3(float.MaxValue); // (the next DrawAround, or the renderer's next build, draws it again)
        _drawGen++;
    }

    /// <summary>Server: the regrowth's clock. Regrown trees come out of <see cref="NextRegrown"/>.</summary>
    public void RegrowTick(int ticks) => _clock += ticks;

    /// <summary>Server: the next tree due to grow back, if any. The caller grows it, or puts it off with <see cref="PutOff"/>.</summary>
    public bool NextRegrown(out uint key) => _regrow.TryPeek(out key, out var due) && due <= _clock && _regrow.TryDequeue(out key, out _);

    /// <summary>Server: asks again in <paramref name="seconds"/> (something stands on the spot).</summary>
    public void PutOff(uint key, float seconds) => _regrow.Enqueue(key, _clock + (long)(seconds * World.TickRate));

    /// <summary>Server: when a just felled tree of this kind grows back.</summary>
    private void ScheduleRegrow(uint key)
    {
        var seconds = RegrowSecondsOf(key);
        if (seconds > 0)
            PutOff(key, seconds);
    }

    /// <summary>How long the tree of a cell takes to grow back: its forest's kind, the one <see cref="Cut"/> reads being the first surface kind.</summary>
    private float RegrowSecondsOf(uint key)
    {
        UnpackKey(key, out var ix, out var iz);
        return TreeAt(ix, iz, out var x, out var z, out _) && KindAt(x, z, true) is { } kind ? kind.RegrowSeconds : 0;
    }

    public static void UnpackKey(uint key, out int ix, out int iz)
    {
        ix = (int)(key >> 16) - 32768;
        iz = (int)(key & 0xFFFF) - 32768;
    }

    /// <summary>Server: takes up to <paramref name="want"/> units from the underground deposit under a point (and from its spot: <see cref="SpotLeft"/>).</summary>
    public int Tap(float x, float z, int want, out byte material)
    {
        material = 0;
        var i = _planet != null ? -1 : At(x, z, false, true, out _);
        var key = SpotKey(new Vector3(x, 0, z));
        return Spend(key, TapDeposit(i, Math.Min(want, SpotLeft(key)), ref material));
    }

    // ---- Spots: the ground under a drill works out (the user, 2026-11-17: "extraction must follow the ore") ---------------------

    public const float SpotSize = 3f; // metres: a drill spot (a hole's width, DrillShaft.Radius x 2, and a little)
    public const int SpotUnits = 1200; // what one spot gives before it is worked out (a minute of a Workshop drill)

    /// <summary>The spot a point lies in: a 3 m cell (3D on a round world, so a key is the same from any face).</summary>
    public static uint SpotKey(Vector3 p)
    {
        int ix = (int)MathF.Floor(p.X / SpotSize), iy = (int)MathF.Floor(p.Y / SpotSize), iz = (int)MathF.Floor(p.Z / SpotSize);
        return Mix(Mix(Mix(0x5b0711u, (uint)ix), (uint)iy), (uint)iz);
    }

    /// <summary>What the spot <paramref name="key"/> still gives (a flat world asks with y 0).</summary>
    public int SpotLeft(uint key) => _spots.TryGetValue(key, out var taken) ? Math.Max(0, SpotUnits - taken) : SpotUnits;

    /// <summary>What a spot has given so far, and a draw from it (a drill kit rig's cone: ConstructDrillRig; server, saved with the spots).</summary>
    public int SpotTaken(uint key) => _spots.GetValueOrDefault(key);

    public void SpotSpend(uint key, int n) => Spend(key, n);

    /// <summary>Is the spot under a point worked out?</summary>
    public bool WorkedOut(Vector3 p) => SpotLeft(SpotKey(_planet != null ? p : p with { Y = 0 })) <= 0;

    private int Spend(uint key, int took)
    {
        if (took > 0)
            _spots[key] = _spots.GetValueOrDefault(key) + took;
        return took;
    }

    private int TapDeposit(int i, int want, ref byte material)
    {
        if (i < 0)
            return 0;
        var d = _deposits[i];
        material = RecyclingTable.Current.IdOf(_table.Kinds[d.Kind].Material);
        var take = Math.Min(want, d.Left);
        d.Left -= take;
        _deposits[i] = d;
        return take;
    }

    /// <summary>Server: how much the underground deposit a drill here would tap holds.</summary>
    public int LeftAt(float x, float z)
    {
        var i = _planet != null ? -1 : At(x, z, false, true, out _);
        return i < 0 ? 0 : _deposits[i].Left;
    }

    /// <summary>The nearest underground deposit's edge-side centre a drill of <paramref name="tier"/> can work: for "the nearest iron vein is 84 m north east".</summary>
    public string NearestUnderground(float x, float z, int tier = ConstructParts.MaxTier)
    {
        if (_planet != null)
            return "no deposits known here";
        var bestD = float.MaxValue;
        var name = "";
        var (bx, bz) = (0f, 0f);
        foreach (var d in _deposits)
        {
            var kind = _table.Kinds[d.Kind];
            if (kind.Surface || d.Left <= 0 || kind.MinTier > tier)
                continue;
            var dist = (d.X - x) * (d.X - x) + (d.Z - z) * (d.Z - z);
            if (dist < bestD)
                (bestD, name, bx, bz) = (dist, kind.Name, d.X, d.Z);
        }
        if (name.Length == 0)
            return "no deposits known here";
        var ns = bz < z - 10 ? "north" : bz > z + 10 ? "south" : "";
        var ew = bx < x - 10 ? "west" : bx > x + 10 ? "east" : "";
        return $"nearest deposit: {name}, {MathF.Sqrt(bestD):0} m {(ns + " " + ew).Trim()}";
    }

    /// <summary>Everything back as the map starts (a new match).</summary>
    public void Reset()
    {
        for (var i = 0; i < _deposits.Count; i++)
        {
            var d = _deposits[i];
            d.Left = Full(d);
            _deposits[i] = d;
        }
        _cut.Clear();
        _spots.Clear();
        _regrow.Clear();
        _clock = 0;
        if (!_felled.IsEmpty)
        {
            _felled.Clear();
            Redraw();
        }
    }

    /// <summary>Keeps the drawn list around the camera. Rebuilds only after a real move or a felled tree (here, at once: checks and tools).</summary>
    public void DrawAround(Vector3 cam)
    {
        if (!WantsDraw(cam))
            return;
        FillDrawn(cam, _drawn);
        _drawnAt = cam;
        DrawVersion++;
    }

    /// <summary>Whether the drawn list is due again for a camera here (it moved <see cref="DrawMove"/>, or a tree fell or grew).</summary>
    public bool WantsDraw(Vector3 cam) => Vector3.DistanceSquared(cam, _drawnAt) >= DrawMove * DrawMove;

    /// <summary>The felled trees' count of changes, taken when a build off the main thread starts (<see cref="TakeDrawn"/>).</summary>
    public int DrawGen => _drawGen;

    /// <summary>
    /// The trees and outcrops round <paramref name="cam"/> into <paramref name="into"/>, changing nothing here: safe off the main
    /// thread (the renderer's foliage build, FoliageRenderer.cs; Karl's F9, 2026-11-21: 9-11 ms on the main thread three times a
    /// second in a Zero Day's orbit over Caledon, each 150 m the camera went).
    /// </summary>
    public void FillDrawn(Vector3 cam, List<FoliageInstance> into)
    {
        into.Clear();
        if (_planet != null)
        {
            AddSphereOutcrops(cam, into);
            return;
        }
        for (var di = 0; di < _deposits.Count; di++) // (by index: a server tick may write a deposit's Left meanwhile)
        {
            var d = _deposits[di];
            if (!_table.Kinds[d.Kind].Surface)
                continue;
            var r = d.Rx * 1.25f;
            if (MathF.Abs(d.X - cam.X) > DrawRadius + r || MathF.Abs(d.Z - cam.Z) > DrawRadius + r)
                continue;
            for (var iz = Lattice(d.Z - r); iz <= Lattice(d.Z + r); iz++)
                for (var ix = Lattice(d.X - r); ix <= Lattice(d.X + r); ix++)
                    AddDrawn(ix, iz, d, into);
        }
        AddOutcrops(cam, into);
    }

    /// <summary>
    /// A list <see cref="FillDrawn"/> made for <paramref name="cam"/> becomes the drawn one, unless a tree fell or grew since
    /// <paramref name="gen"/> was read (null then: build again). Gives back the list it replaces, to fill next time.
    /// </summary>
    public List<FoliageInstance>? TakeDrawn(Vector3 cam, int gen, List<FoliageInstance> built)
    {
        if (gen != _drawGen)
            return null;
        var old = _drawn;
        _drawn = built;
        _drawnAt = cam;
        DrawVersion++;
        return old;
    }

    private void AddDrawn(int ix, int iz, in Deposit d, List<FoliageInstance> into)
    {
        if (into.Count >= MaxDrawnTrees * 2 || !TreeAt(ix, iz, out var x, out var z, out var h) || Strength(d, x, z) <= EdgeThin)
            return;
        var pine = Unit(ref h) < 0.45f;
        var height = TreeHeight(Unit(ref h));
        var tint = 0.85f + 0.3f * Unit(ref h);
        if (_felled.ContainsKey(TreeKey(ix, iz)))
        {
            into.Add(new FoliageInstance(FoliageType.Stump, new Vector3(x, _map.GroundHeight(x, z), z), height, Unit(ref h), Unit(ref h), Bark * tint));
            return;
        }
        var colour = (pine ? new Vector3(0.20f, 0.33f, 0.20f) : new Vector3(0.30f, 0.43f, 0.20f)) * tint;
        var at = new Vector3(x, _map.GroundHeight(x, z), z);
        into.Add(new FoliageInstance(pine ? FoliageType.Pine : FoliageType.Tree, at, height, Unit(ref h), Unit(ref h), colour));
        into.Add(new FoliageInstance(FoliageType.Trunk, at, height, Unit(ref h), Unit(ref h), Bark * tint));
    }

    private static uint Hash(string s)
    {
        var h = 2166136261u;
        foreach (var c in s)
            h = (h ^ c) * 16777619u;
        return h;
    }

    private static uint Mix(uint h, uint v)
    {
        h ^= v * 0x9E3779B1u;
        h = (h << 13 | h >> 19) * 5u + 0xE6546B64u;
        h ^= h >> 15;
        return h * 0x2C1B3C6Du;
    }

    /// <summary>The next value in [0, 1) from a running hash (integers only up to the division, so the same on every peer).</summary>
    private static float Unit(ref uint h)
    {
        h = Mix(h, 0x7F4A7C15u);
        return (h >> 8) / 16777216f;
    }
}

/// <summary>What a world keeps of its resources (docs/sandbox/WORLD-SAVES.md): everything that isn't worked out from the seed.</summary>
public sealed class ResourceFieldState
{
    public uint Seed;
    public int Deposits;
    public long Clock;
    public (int Index, int Left)[] Worked = [];
    public uint[] Felled = [];
    public (uint Key, long Due)[] Regrow = [];
    public (uint Key, int Done)[] Cut = [];
    public (uint Key, int Taken)[] Spots = []; // drill spots worked so far (ResourceField.SpotKey; after Cut in a save: older saves have none)
    public bool ByVolume = true; // Worked counts ore units of bodies by volume (2026-12-01 on); an older save's counted the old fixed deposits
}

public sealed partial class ResourceField
{
    /// <summary>A copy for a save, taken on the tick: only what has changed from a fresh field.</summary>
    public ResourceFieldState Capture()
    {
        var s = new ResourceFieldState { Seed = _seed, Deposits = _deposits.Count, Clock = _clock };
        var worked = new List<(int, int)>();
        for (var i = 0; i < _deposits.Count; i++)
            if (_deposits[i].Left != Full(_deposits[i]))
                worked.Add((i, _deposits[i].Left));
        s.Worked = worked.ToArray();
        s.Felled = _felled.Keys.ToArray();
        s.Regrow = _regrow.UnorderedItems.Select(e => (e.Element, e.Priority)).ToArray();
        s.Cut = _cut.Select(e => (e.Key, e.Value)).ToArray();
        s.Spots = _spots.Select(e => (e.Key, e.Value)).ToArray();
        return s;
    }

    /// <summary>
    /// A save's state on a fresh field. A deposit's amount needs the same seed and the same number of deposits (what a changed
    /// resource table gives is a different field): anything else keeps the fresh amounts. Trees are known by lattice cell and always apply.
    /// </summary>
    public string? Restore(ResourceFieldState s)
    {
        string? note = null;
        if (!s.ByVolume && s.Worked.Length > 0)
            note = "the save's deposits held fixed amounts: their ore is now in bodies by volume, and they start full";
        else if (s.Seed == _seed && s.Deposits == _deposits.Count)
            foreach (var (index, left) in s.Worked)
            {
                var d = _deposits[index];
                d.Left = Math.Clamp(left, 0, Full(d));
                _deposits[index] = d;
            }
        else if (s.Worked.Length > 0)
            note = $"the resource field changed ({s.Deposits} deposits saved, {_deposits.Count} now): deposits start full";
        _clock = s.Clock;
        foreach (var key in s.Felled)
            Fell(key);
        _regrow.Clear();
        foreach (var (key, due) in s.Regrow)
            _regrow.Enqueue(key, due);
        _cut.Clear();
        foreach (var (key, done) in s.Cut)
            _cut[key] = done;
        _spots.Clear();
        foreach (var (key, taken) in s.Spots)
            _spots[key] = taken;
        return note;
    }
}
