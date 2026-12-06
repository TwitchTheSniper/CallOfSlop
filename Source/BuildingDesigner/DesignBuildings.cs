namespace CallOfSlop;

/// <summary>
/// The Building Designer's rules (docs/sandbox/BUILDING-DESIGNER.md): its starts, its materials (every Extruder material:
/// Constructs/Extrusion.json), its checks (the walk, a footing under every wall, doorways onto floor, spans as a warning only:
/// Sean's decision 5) and the bill of materials by volume.
/// </summary>
public static class DesignBuildings
{
    /// <summary>A clear span over which a roof or a floor wants a column or a beam under it (a warning only: nothing is refused).</summary>
    public const double SpanLimit = 9;

    /// <summary>The starts the "New from" list offers, in its order.</summary>
    public static readonly string[] StartNames = ["Bunker", "Watchtower", "Garage", "Warehouse hall", "Barracks", "Wall and gate", "Blank plot"];

    /// <summary>The materials a wall or a Solid may be: every material an Extruder makes (Constructs/Extrusion.json), concrete first.</summary>
    public static IReadOnlyList<string> Materials
    {
        get
        {
            if (_materials != null)
                return _materials;
            var list = new List<string> { "concrete" };
            try
            {
                foreach (var r in ExtrusionTable.Current.Rows)
                    if (!list.Contains(r.Material))
                        list.Add(r.Material);
            }
            catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[building designer] the Extruder's materials aren't read ({ex.Message}): concrete, stone, steel and wood offered");
                list.AddRange(["stone", "steel", "wood"]);
            }
            return _materials = list;
        }
    }
    private static List<string>? _materials;

    /// <summary>The Weapon Designer's casemate designs by name (a casemate opening's mount), read again at most every 3 s.</summary>
    public static IReadOnlyList<string> Mounts()
    {
        // (looked at every 3 s, read again only when the folder changed: a design kept, renamed or removed)
        var now = Environment.TickCount64;
        if (_mounts != null && now - _mountsAt < 3000)
            return _mounts;
        _mountsAt = now;
        DateTime stamp;
        try { stamp = Directory.Exists(WeaponDesignStore.Folder) ? Directory.GetLastWriteTimeUtc(WeaponDesignStore.Folder) : DateTime.MinValue; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { stamp = DateTime.MinValue; }
        if (_mounts == null || stamp != _mountsStamp)
        {
            _mountsStamp = stamp;
            _mounts = [.. WeaponDesignStore.List().Where(w => w.Mount == WeaponMount.Casemate).Select(w => w.Name)];
        }
        return _mounts;
    }
    private static List<string>? _mounts;
    private static long _mountsAt;
    private static DateTime _mountsStamp;

    /// <summary>A material's units of stock per cubic metre (Extrusion.json), or concrete's when it isn't there.</summary>
    public static double UnitsPerM3(string material)
    {
        try
        {
            return ExtrusionTable.Current.FindByName(material)?.UnitsPerM3 ?? 250;
        }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
        {
            return 250;
        }
    }

    /// <summary>
    /// <c>--building-design-check [NAME|FILE|all]</c>: each start (or a design file) made solid headless: its blocks, the time it takes,
    /// its numbers and what the checks find. The exit code is the number of designs with a fault.
    /// </summary>
    public static int Cli(string arg)
    {
        var list = new List<BuildingDesign>();
        if (arg.Equals("all", StringComparison.OrdinalIgnoreCase))
            list.AddRange(StartNames.Select(Start));
        else if (File.Exists(arg))
            list.Add(BuildingDesign.FromJson(File.ReadAllText(arg)));
        else
            list.Add(Start(arg));
        var bad = 0;
        foreach (var d in list)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var s = BuildingSolids.Build(d);
            var tBuild = sw.Elapsed.TotalMilliseconds;
            var geo = BuildingMesh.Solid(s);
            var tMesh = sw.Elapsed.TotalMilliseconds - tBuild;
            sw.Restart();
            var found = Check(d, s);
            var tCheck = sw.Elapsed.TotalMilliseconds;
            var st = Measure(d, s);
            // A JSON round trip reads back the same design.
            var again = BuildingDesign.FromJson(d.ToJson()).ToJson();
            Console.WriteLine($"[building] {d.Name}: {d.Storeys.Count} storeys, {d.Rooms.Count} rooms, {d.Solids.Count} solids, {d.Doors.Count} openings, {d.Rings.Count} rings, {d.Risers.Count} ways up; " +
                $"grid {s.Nx}x{s.Ny}x{s.Nz}, {s.Blocks.Count} blocks + {s.Prisms.Count} prisms, {geo.Count / 3} triangles; built {tBuild:0.0} ms, meshed {tMesh:0.0} ms, checked {tCheck:0.0} ms");
            Console.WriteLine($"[building]   footprint {st.Footprint:0.#} m2, rooms {st.FloorArea:0.#} m2, height {st.Height:0.0} m; " + string.Join(", ", st.Bill.Select(b => $"{b.Material} {b.M3:0.#} m3 = {b.Units:0} units")));
            if (again != d.ToJson())
                Console.WriteLine("[building]   FAIL its file doesn't read back the same");
            foreach (var f in found)
                Console.WriteLine($"[building]   {(f.Level == Bad ? "FAULT" : f.Level == Warn ? "warn" : "note")}: {f.Text}");
            if (found.Any(f => f.Level == Bad) || again != d.ToJson())
                bad++;
        }
        return bad;
    }

    // ---- starts

    public static BuildingDesign Start(string name)
    {
        var d = new BuildingDesign { Name = name };
        switch (name)
        {
            case "Bunker":
            {
                d.Storeys.Add(new Storey { Height = 2.75, Slab = 0.5 });
                d.Walls = new WallSpec { Thick = 1.2, Batter = 0.12, Plinth = true, Parapet = 0.3 };
                var main = Room(d, 0, -4, 0, 4, 6, "Room", "Fighting room");
                main.RoofThick = 0.8;
                var entry = Room(d, 0, -1.5, -4.2, 1.5, -1.2, "Guard post", "Entry");
                entry.RoofThick = 0.8;
                var store = Room(d, 0, 5.2, 1.5, 8.2, 4.5, "Store", "Magazine");
                store.RoofThick = 0.8;
                Open(d, entry, 2, 0, "Door", x => (x.W, x.Depth) = (1.2, 0));
                Door(d, entry, 3, 0, 1.2, 2.2);
                Door(d, main, 1, 3, 1.0, 2.1);
                // Slits out of the fighting room on three sides, a casemate in its far wall; the entry's two side slits cover its door.
                foreach (var at in (ReadOnlySpan<double>)[1.5, 4.5])
                    Open(d, main, 0, at, "Slit");
                foreach (var at in (ReadOnlySpan<double>)[-2.75, 2.75])
                    Open(d, main, 2, at, "Slit");
                Open(d, main, 3, 0, "Casemate");
                Open(d, entry, 0, -2.7, "Slit");
                Open(d, entry, 1, -2.7, "Slit");
                Open(d, store, 3, 6.7, "Pass-through", x => (x.Pass, x.W, x.H, x.Sill) = ("Cable", 0.2, 0.2, 2.2));
                break;
            }
            case "Watchtower":
            {
                for (var i = 0; i < 4; i++)
                    d.Storeys.Add(new Storey { Height = 3, Slab = 0.3 });
                d.Walls = new WallSpec { Thick = 0.4, Plinth = true };
                for (var i = 0; i < 4; i++)
                {
                    var r = Room(d, i, -2, -2, 2, 2, i == 0 ? "Guard post" : "Room", i == 3 ? "Lookout" : "");
                    if (i == 3)
                    {
                        (r.Roof, r.Overhang) = ("Thrown slab", 1.0);
                        for (var side = 0; side < 4; side++)
                            Open(d, r, side, 0, "Window", x => (x.W, x.H, x.Sill) = (2.4, 1.0, 1.1));
                        d.Rings.Add(new BdRing { Id = d.NewId(), Room = r.Id, X = 0, Z = 0, D = 2.4 });
                    }
                    else if (i > 0)
                        foreach (var side in (ReadOnlySpan<int>)[0, 1, 3])
                            Open(d, r, side, side == 3 ? -0.5 : -0.8, "Slit");
                    if (i == 0)
                        Door(d, r, 2, 0, 1.0, 2.2);
                    if (i < 3)
                        d.Risers.Add(new BdRiser { Id = d.NewId(), Kind = "Ladder", Storey = i, X = 1.1, Z = i % 2 == 0 ? 0.6 : -1.4, Dir = 1 });
                }
                break;
            }
            case "Garage":
            {
                d.Storeys.Add(new Storey { Height = 5, Slab = 0.3 });
                d.Walls = new WallSpec { Thick = 0.4, Plinth = true };
                var hall = Room(d, 0, -5, -6, 5, 6, "Garage", "Bay");
                (hall.Roof, hall.Pitch, hall.Overhang) = ("Mono-pitch", 8, 0.8);
                var office = Room(d, 0, 5.4, -6, 9.4, -1, "Office", "Office");
                (office.Roof, office.Overhang) = ("Thrown slab", 0.8);
                Open(d, hall, 2, 0, "Vehicle door", x => (x.W, x.H) = (4.5, 4.2));
                Open(d, hall, 1, -3.5, "Door");
                Open(d, office, 2, 7.4, "Door");
                Open(d, office, 1, -3.5, "Window");
                Open(d, office, 3, 7.4, "Window");
                foreach (var at in (ReadOnlySpan<double>)[-3, 3])
                    Open(d, hall, 0, at, "Window", x => (x.W, x.H, x.Sill) = (1.6, 1.0, 2.6));
                break;
            }
            case "Warehouse hall":
            {
                d.Storeys.Add(new Storey { Height = 3.2, Slab = 0.3 });
                d.Storeys.Add(new Storey { Height = 3.2, Slab = 0.3 });
                d.Walls = new WallSpec { Thick = 0.4, Plinth = true };
                var hall = Room(d, 0, -15, -10, 15, 10, "Hall", "Hall");
                hall.Span = 2;
                (hall.Roof, hall.Pitch, hall.Overhang) = ("Gable", 12, 0.6);
                Open(d, hall, 2, -6, "Vehicle door", x => (x.W, x.H, x.Style) = (5, 5, "Sliding"));
                Open(d, hall, 2, 4, "Door");
                Open(d, hall, 3, 8, "Pass-through", x => x.Pass = "Belt");
                foreach (var at in (ReadOnlySpan<double>)[-10, -4, 2, 8])
                    Open(d, hall, 3, at, "Window", x => (x.W, x.H, x.Sill) = (2.4, 1.2, 1.2), 1);
                Open(d, hall, 0, 0, "Socket", x => (x.W, x.H, x.Sill, x.Well) = (1.2, 1.2, 1.4, 0.3));
                var office = Room(d, 0, 15.4, -10, 21.4, 2, "Office", "Office");
                var stairs = Room(d, 0, 15.4, 2.4, 21.4, 10, "Stair hall", "Stairs");
                var up1 = Room(d, 1, 15.4, -10, 21.4, 2, "Office", "Planning");
                var up2 = Room(d, 1, 15.4, 2.4, 21.4, 10, "Stair hall", "Landing");
                foreach (var r in new[] { up1, up2 })
                    r.Walls.Parapet = 0.75;
                Door(d, office, 0, -4, 1.0, 2.2);
                Door(d, office, 3, 18.4, 1.2, 2.2);
                Door(d, stairs, 3, 19.5, 1.2, 2.2);
                Door(d, up2, 2, 18.4, 1.2, 2.2);
                d.Risers.Add(new BdRiser { Id = d.NewId(), Kind = "Stair", Storey = 0, X = 16.4, Z = 3.0, Dir = 1 });
                break;
            }
            case "Barracks":
            {
                d.Storeys.Add(new Storey { Height = 2.8, Slab = 0.3 });
                d.Storeys.Add(new Storey { Height = 2.8, Slab = 0.3 });
                d.Walls = new WallSpec { Thick = 0.35, Plinth = true };
                for (var s = 0; s < 2; s++)
                {
                    var hall = Room(d, s, -10, -1, 9.15, 1, "Corridor", s == 0 ? "Hall" : "Landing");
                    for (var i = 0; i < 3; i++)
                    {
                        var x0 = -10 + i * 6.5;
                        var north = Room(d, s, x0, 1.35, x0 + 6.15, 7.35, "Barracks", $"Dormitory {s * 6 + i * 2 + 1}");
                        var south = Room(d, s, x0, -7.35, x0 + 6.15, -1.35, i == 0 && s == 0 ? "Stair hall" : "Barracks", i == 0 && s == 0 ? "Stairs" : $"Dormitory {s * 6 + i * 2 + 2}");
                        Open(d, north, 2, x0 + 3, "Door", x => x.Depth = 0);
                        Open(d, south, 3, x0 + 3, "Door", x => x.Depth = 0);
                        foreach (var at in (ReadOnlySpan<double>)[x0 + 1.6, x0 + 4.55])
                        {
                            Open(d, north, 3, at, "Window");
                            Open(d, south, 2, at, "Window");
                        }
                    }
                    if (s == 0)
                    {
                        Open(d, hall, 1, 0, "Door", x => x.W = 1.2);
                        Open(d, hall, 0, 0, "Door", x => x.W = 1.2);
                    }
                    else
                        foreach (var side in (ReadOnlySpan<int>)[0, 1])
                            Open(d, hall, side, 0, "Window", x => x.W = 1.0);
                }
                d.Risers.Add(new BdRiser { Id = d.NewId(), Kind = "Stair", Storey = 0, X = -8.7, Z = -6.35, Dir = 1 });
                // (the stair rises out of the south room's floor, up to the landing's corner over it)
                d.Rooms.Find(r => r.Storey == 1 && r.Label == "Dormitory 8")!.Label = "Stair head";
                break;
            }
            case "Wall and gate":
            {
                d.Storeys.Add(new Storey { Height = 3, Slab = 0.3 });
                d.Storeys.Add(new Storey { Height = 3, Slab = 0.3 });
                d.Walls = new WallSpec { Thick = 0.6, Plinth = true, Batter = 0.05 };
                foreach (var sx in (ReadOnlySpan<int>)[-1, 1])
                {
                    var x0 = sx < 0 ? -6.6 : 3.6;
                    var low = Room(d, 0, x0, -1.5, x0 + 3, 1.5, "Guard post", sx < 0 ? "West gatehouse" : "East gatehouse");
                    var up = Room(d, 1, x0, -1.5, x0 + 3, 1.5, "Guard post", "Lookout");
                    (up.Roof, up.Overhang) = ("Thrown slab", 0.8);
                    Door(d, low, sx < 0 ? 1 : 0, 0, 1.0, 2.2);
                    Open(d, up, 2, x0 + 1.5, "Slit");
                    Open(d, up, 3, x0 + 1.5, "Slit");
                    Open(d, up, sx < 0 ? 0 : 1, 0, "Slit");
                    d.Risers.Add(new BdRiser { Id = d.NewId(), Kind = "Ladder", Storey = 0, X = x0 + 1.5, Z = 0.5, Dir = 1 });
                    // The wall's runs out from each gatehouse, 4 m high, with a walk on the inside.
                    double w0 = sx < 0 ? -26 : 4.2, w1 = sx < 0 ? -7.2 : 26;
                    d.Solids.Add(new BdSolid { Id = d.NewId(), Storey = 0, X0 = w0, X1 = w1, Z0 = -0.5, Z1 = 0.5, Height = 4, Down = 0.9 });
                    d.Solids.Add(new BdSolid { Id = d.NewId(), Storey = 0, X0 = w0, X1 = w1, Z0 = 0.5, Z1 = 1.5, Height = 2.6, Down = 0.9 });
                }
                // The gate's lintel over the way through.
                d.Solids.Add(new BdSolid { Id = d.NewId(), Storey = 1, X0 = -2.9, X1 = 2.9, Z0 = -1.5, Z1 = 1.5, Height = 1.0, Down = 0.3 });
                break;
            }
            default:
                d.Name = "Blank plot";
                d.Storeys.Add(new Storey { Height = 3, Slab = 0.3 });
                break;
        }
        return d;
    }

    private static BdRoom Room(BuildingDesign d, int storey, double x0, double z0, double x1, double z1, string kind, string label)
    {
        var r = new BdRoom { Id = d.NewId(), Storey = storey, X0 = x0, X1 = x1, Z0 = z0, Z1 = z1, Kind = kind, Label = label, Walls = d.Walls.Copy() };
        r.Normalise();
        d.Rooms.Add(r);
        return r;
    }

    private static void Door(BuildingDesign d, BdRoom r, int side, double at, double w, double h) =>
        d.Doors.Add(new BdDoor { Id = d.NewId(), Room = r.Id, Side = side, At = at, W = w, H = h, Storey = r.Storey });

    /// <summary>An opening of a kind, its preset sizes, then <paramref name="set"/>'s changes, on the room's first storey unless given.</summary>
    private static BdDoor Open(BuildingDesign d, BdRoom r, int side, double at, string kind, Action<BdDoor>? set = null, int storey = -1)
    {
        var x = new BdDoor { Id = d.NewId(), Room = r.Id, Side = side, At = at, Storey = storey < 0 ? r.Storey : storey };
        x.Preset(kind);
        set?.Invoke(x);
        x.Clamp(d);
        d.Doors.Add(x);
        return x;
    }

    /// <summary>A room's name for the checks and the inspector: its label, else its kind and number.</summary>
    public static string Name(BuildingDesign d, BdRoom r) => r.Label.Length > 0 ? r.Label : $"{r.Kind} {d.Rooms.IndexOf(r) + 1}";

    public static readonly string[] SideWords = ["west", "east", "south", "north"];

    // ---- numbers

    public sealed record Stats(double Footprint, double FloorArea, double Height, int Blocks, List<(string Material, double M3, double Units)> Bill);

    public static Stats Measure(BuildingDesign d, BuildingSolids s)
    {
        var vol = new Dictionary<string, double>();
        foreach (var b in s.Blocks)
            vol[s.Materials[b.Mat]] = vol.GetValueOrDefault(s.Materials[b.Mat]) + b.Volume;
        foreach (var p in s.Prisms)
            vol[s.Materials[p.Mat]] = vol.GetValueOrDefault(s.Materials[p.Mat]) + p.Volume;
        var bill = vol.OrderByDescending(kv => kv.Value).Select(kv => (kv.Key, kv.Value, kv.Value * UnitsPerM3(kv.Key))).ToList();
        // The footprint: the plan of the mass at the ground (cells across the ground storey's slab).
        var foot = 0.0;
        var top = double.MinValue;
        var yg = d.Floor(d.Ground) - 0.01;
        var iy = BuildingSolids.Find(s.Ys, yg);
        for (var ix = 0; ix < s.Nx; ix++)
            for (var iz = 0; iz < s.Nz; iz++)
                if (iy >= 0 && s.At(ix, iy, iz) != 0)
                    foot += (s.Xs[ix + 1] - s.Xs[ix]) * (s.Zs[iz + 1] - s.Zs[iz]);
        foreach (var b in s.Blocks)
            top = Math.Max(top, b.Y1);
        foreach (var p in s.Prisms)
            foreach (var v in p.P)
                top = Math.Max(top, v.Y);
        var area = d.Rooms.Sum(r => r.W * r.L);
        return new Stats(foot, area, top == double.MinValue ? 0 : top, s.Blocks.Count + s.Prisms.Count, bill);
    }

    // ---- checks

    /// <summary>One thing the checks found: its words, whether it is a fault (else a warning or a note), what it is about, and a fix.</summary>
    public sealed record Finding(string Text, int Level, string? Pick = null, int Id = 0, string? FixName = null, Func<BuildingDesign, bool>? Fix = null);

    public const int Bad = 2, Warn = 1, Note = 0;

    public static List<Finding> Check(BuildingDesign d, BuildingSolids s)
    {
        var list = new List<Finding>();
        if (d.Rooms.Count == 0)
            list.Add(new Finding("No rooms yet: pick Room and drag on the plot to draw one.", Note));
        // Rooms that overlap, or stand too close for a wall between.
        for (var i = 0; i < d.Rooms.Count; i++)
            for (var j = i + 1; j < d.Rooms.Count; j++)
            {
                var (a, b) = (d.Rooms[i], d.Rooms[j]);
                if (a.Storey > b.Top || b.Storey > a.Top)
                    continue;
                var ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
                var oz = Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0);
                if (ox > 1e-3 && oz > 1e-3)
                {
                    list.Add(new Finding($"{Name(d, a)} and {Name(d, b)} overlap: drag one off the other.", Bad, "room", b.Id));
                    continue;
                }
                var gap = Math.Max(-ox, -oz); // (the gap between them across the nearer axis)
                var facing = (ox > 1e-3 && oz <= 1e-3) || (oz > 1e-3 && ox <= 1e-3);
                if (facing && gap < BuildingDesign.MinThick - 1e-3)
                {
                    var need = BuildingDesign.MinThick - gap;
                    var acrossZ = ox > 1e-3;
                    var sign = acrossZ ? (b.Z0 >= a.Z1 - 1e-3 ? 1 : -1) : (b.X0 >= a.X1 - 1e-3 ? 1 : -1);
                    var bid = b.Id;
                    list.Add(new Finding(gap < 1e-3
                        ? $"{Name(d, a)} and {Name(d, b)} touch with no wall between: rooms stand a wall apart (0.2 m at least)."
                        : $"The wall between {Name(d, a)} and {Name(d, b)} is {gap:0.00} m: the least is {BuildingDesign.MinThick:0.0} m.", Warn, "room", b.Id,
                        $"Move {Name(d, b)} {need:0.00} m", dd =>
                        {
                            if (dd.Room(bid) is not { } bb)
                                return false;
                            if (acrossZ) { bb.Z0 += sign * need; bb.Z1 += sign * need; }
                            else { bb.X0 += sign * need; bb.X1 += sign * need; }
                            return true;
                        }));
                }
            }
        // A footing under every wall: a wall over the ground storey stands on a wall or a room's walls under it, not on a slab's edge.
        foreach (var r in d.Rooms)
        {
            if (r.Storey <= d.Ground)
                continue; // (the ground storey and those below it: their footings stand in the ground)
            var under = d.Rooms.Where(o => o.Storey <= r.Storey - 1 && o.Top >= r.Storey - 1).ToList();
            for (var side = 0; side < 4; side++)
            {
                var w = r.Wall(side);
                var (ax, sg) = BuildingSolids.Out(side);
                var face = ax == 0 ? (sg < 0 ? r.X0 : r.X1) : (sg < 0 ? r.Z0 : r.Z1);
                var mid = face + sg * w.Thick / 2;
                // (sampled along the wall: the share of its length with a wall or a room's walls under it)
                var n = 0;
                var held = 0;
                double a0 = ax == 0 ? r.Z0 : r.X0, a1 = ax == 0 ? r.Z1 : r.X1;
                for (var t = a0 + 0.25; t < a1; t += 0.5, n++)
                {
                    double x = ax == 0 ? mid : t, z = ax == 0 ? t : mid;
                    if (under.Any(u => x >= u.X0 - u.Wall(0).Thick - 1e-3 && x <= u.X1 + u.Wall(1).Thick + 1e-3 && z >= u.Z0 - u.Wall(2).Thick - 1e-3 && z <= u.Z1 + u.Wall(3).Thick + 1e-3 && !u.Contains(x, z, -0.05))
                        || d.Solids.Any(o => o.Storey < r.Storey && x >= o.X0 && x <= o.X1 && z >= o.Z0 && z <= o.Z1))
                        held++;
                }
                if (n > 0 && held < n * 0.6)
                {
                    var over = under.Any(u => u.Contains(mid, (a0 + a1) / 2));
                    list.Add(new Finding(over
                        ? $"The {SideWords[side]} wall of {Name(d, r)} stands on the floor slab, not on a wall under it: add a wall or a Solid (a column) under it, or move it over one."
                        : $"The {SideWords[side]} wall of {Name(d, r)} stands on nothing: its footing hangs in the air. Carry it on a room or a Solid under it.", Warn, "room", r.Id));
                }
            }
        }
        // Openings: on their wall, within their storey, apart; ways through onto floor; a socket's well within its wall; a lintel's room.
        foreach (var x in d.Doors)
        {
            if (d.Room(x.Room) is not { } r)
                continue;
            var (ax, sg) = BuildingSolids.Out(x.Side);
            double a0 = ax == 0 ? r.Z0 : r.X0, a1 = ax == 0 ? r.Z1 : r.X1;
            var did = x.Id;
            var what = $"A {x.Word} of {Name(d, r)}";
            if (x.At - x.CutW / 2 < a0 - 1e-3 || x.At + x.CutW / 2 > a1 + 1e-3)
                list.Add(new Finding($"{what} runs past the end of its wall: slide it along or make it narrower.", Bad, "door", x.Id,
                    "Fit it to the wall", dd =>
                    {
                        if (dd.Door(did) is not { } xx || dd.Room(xx.Room) is not { } rr)
                            return false;
                        var (lo, hi) = ax == 0 ? (rr.Z0, rr.Z1) : (rr.X0, rr.X1);
                        var extra = xx.CutW - xx.W;
                        xx.W = Math.Max(BdDoor.Limits(xx.Kind).W0, Math.Min(xx.W, hi - lo - extra));
                        if (xx.IsSplayed)
                            xx.Splay = Math.Min(xx.Splay, hi - lo);
                        xx.At = Math.Clamp(xx.At, lo + xx.CutW / 2, Math.Max(lo + xx.CutW / 2, hi - xx.CutW / 2));
                        return true;
                    }));
            if (x.Sill + x.H > x.Headroom(d) + 1e-3)
                list.Add(new Finding($"{what} is taller than its room ({x.Sill + x.H:0.0} m in {x.Headroom(d):0.0} m).", Warn, "door", x.Id));
            foreach (var o in d.Doors)
                if (o.Id > x.Id && o.Room == x.Room && o.Side == x.Side && o.Storey == x.Storey
                    && Math.Abs(o.At - x.At) < (o.CutW + x.CutW) / 2 - 1e-3 && o.Sill < x.Sill + x.H - 1e-3 && x.Sill < o.Sill + o.H - 1e-3)
                    list.Add(new Finding($"{what} and a {o.Word} overlap in one wall: slide one along.", Bad, "door", o.Id));
            var w = r.Wall(x.Side);
            if (x.Kind == "Socket" && x.Well > w.Thick + 1e-3)
            {
                var side = x.Side;
                var rid = r.Id;
                var need = Math.Min(BuildingDesign.MaxThick, Math.Ceiling((x.Well + 0.1) / BuildingDesign.ThickStep - 1e-6) * BuildingDesign.ThickStep);
                list.Add(new Finding($"{what}'s well ({x.Well:0.##} m) is deeper than its wall ({w.Thick:0.##} m): it goes right through.", Warn, "door", x.Id,
                    "Thicken this wall", dd =>
                    {
                        if (dd.Room(rid) is not { } rr)
                            return false;
                        var key = BdRoom.SideNames[side];
                        if (!rr.Sides.TryGetValue(key, out var ov))
                            rr.Sides[key] = ov = new WallOverride();
                        ov.Thick = need;
                        return true;
                    }));
            }
            if (x.CutW > BdDoor.LintelSpan)
            {
                var (ly0, ly1) = BuildingSolids.Lintel(d, x);
                if (ly1 - ly0 < 0.15)
                    list.Add(new Finding($"{what} is {x.CutW:0.##} m wide and reaches its ceiling: there is no room for the lintel over it. Make it lower.", Warn, "door", x.Id));
                else
                    list.Add(new Finding($"{what} is {x.CutW:0.##} m wide: a {ly1 - ly0:0.##} m lintel goes over it.", Note, "door", x.Id));
            }
            if (x.Kind == "Casemate" && x.Mount.Length == 0)
                list.Add(new Finding($"{what} has no mount chosen yet: pick a Weapon Designer casemate in Inspect.", Note, "door", x.Id));
            if (!x.IsWay)
                continue;
            var face = ax == 0 ? (sg < 0 ? r.X0 : r.X1) : (sg < 0 ? r.Z0 : r.Z1);
            var beyond = face + sg * (w.Thick + 0.3);
            double px = ax == 0 ? beyond : x.At, pz = ax == 0 ? x.At : beyond;
            var into = d.Rooms.Find(o => o != r && o.Storey <= x.Storey && o.Top >= x.Storey && o.Contains(px, pz));
            if (into == null && x.Storey > d.Ground)
                list.Add(new Finding($"{what} opens onto a drop ({d.Floor(x.Storey):0.0} m up): take it out, or add a room or a walk outside it.", Warn, "door", x.Id,
                    "Take it out", dd => dd.Doors.RemoveAll(xx => xx.Id == did) > 0));
            else if (into == null && x.Storey < d.Ground)
                list.Add(new Finding($"{what} opens into the ground: it is below ground.", Warn, "door", x.Id,
                    "Take it out", dd => dd.Doors.RemoveAll(xx => xx.Id == did) > 0));
            foreach (var k in d.Risers)
            {
                if (k.Storey != x.Storey && k.Storey + 1 != x.Storey)
                    continue;
                var (fx0, fx1, fz0, fz1) = k.Footprint(d);
                double ix = ax == 0 ? face - sg * 0.5 : x.At, iz = ax == 0 ? x.At : face - sg * 0.5;
                if ((ix > fx0 && ix < fx1 && iz > fz0 && iz < fz1) || (px > fx0 && px < fx1 && pz > fz0 && pz < fz1))
                    list.Add(new Finding($"{what} opens onto a {k.Kind.ToLowerInvariant()}'s flight or well: a doorway opens onto floor (buildings.md).", Warn, "door", x.Id));
            }
        }
        // Roof rings: in a flat roof nothing stands on, inside the room, apart.
        foreach (var g in d.Rings)
        {
            if (d.Room(g.Room) is not { } r)
                continue;
            var gid = g.Id;
            if (r.Roof is not ("Flat" or "Thrown slab"))
                list.Add(new Finding($"The roof ring on {Name(d, r)} is in a {r.Roof.ToLowerInvariant()} roof: a ring goes in a flat roof or a thrown slab.", Bad, "ring", g.Id,
                    "Make the roof flat", dd => dd.Room(dd.Ring(gid)?.Room ?? 0) is { } rr && (rr.Roof = "Flat") == "Flat"));
            else if (d.Rooms.Any(o => o.Storey == r.Top + 1 && o.X0 < g.X + g.D / 2 && o.X1 > g.X - g.D / 2 && o.Z0 < g.Z + g.D / 2 && o.Z1 > g.Z - g.D / 2))
                list.Add(new Finding($"The roof ring on {Name(d, r)} is under a room over it.", Bad, "ring", g.Id));
            if (g.X - g.D / 2 < r.X0 - r.Wall(0).Thick - 1e-3 || g.X + g.D / 2 > r.X1 + r.Wall(1).Thick + 1e-3
                || g.Z - g.D / 2 < r.Z0 - r.Wall(2).Thick - 1e-3 || g.Z + g.D / 2 > r.Z1 + r.Wall(3).Thick + 1e-3)
                list.Add(new Finding($"The roof ring on {Name(d, r)} hangs over the roof's edge: move it in or make it smaller.", Bad, "ring", g.Id));
            foreach (var o in d.Rings)
                if (o.Id > g.Id && Math.Sqrt((o.X - g.X) * (o.X - g.X) + (o.Z - g.Z) * (o.Z - g.Z)) < (o.D + g.D) / 2 - 1e-3)
                    list.Add(new Finding($"Two roof rings on {Name(d, r)} overlap.", Bad, "ring", o.Id));
        }
        // Spans (Sean's decision 5: a warning, nothing refused).
        foreach (var r in d.Rooms)
        {
            var span = Math.Min(r.W, r.L);
            var columns = d.Solids.Any(o => o.Storey >= r.Storey && o.Storey <= r.Top && o.X0 > r.X0 && o.X1 < r.X1 && o.Z0 > r.Z0 && o.Z1 < r.Z1 && d.Floor(o.Storey) + o.Height >= d.Ceiling(r.Top) - 0.05);
            if (span > SpanLimit && !columns)
                list.Add(new Finding($"The roof over {Name(d, r)} spans {span:0.#} m: past {SpanLimit:0} m a slab wants a column or a beam under it (a Solid up to the ceiling).", Warn, "room", r.Id));
        }
        // Ways up: in a room at the foot, landing in a room at the head.
        foreach (var k in d.Risers)
        {
            var (x0, x1, z0, z1) = k.Footprint(d);
            var foot = d.Rooms.Find(o => o.Storey <= k.Storey && o.Top >= k.Storey && o.Contains(x0, z0, 1e-3) && o.Contains(x1, z1, 1e-3));
            var head = d.Rooms.Find(o => o.Storey <= k.Storey + 1 && o.Top >= k.Storey + 1 && o.Contains((x0 + x1) / 2, (z0 + z1) / 2));
            if (foot == null)
                list.Add(new Finding($"A {k.Kind.ToLowerInvariant()} on storey {k.Storey + 1} isn't wholly inside a room: move it in.", Bad, "riser", k.Id));
            if (head == null)
                list.Add(new Finding($"A {k.Kind.ToLowerInvariant()} on storey {k.Storey + 1} comes up into no room on the storey over it.", Bad, "riser", k.Id));
        }
        if (d.Ground > 0 && d.Rooms.Any(r => r.Storey < d.Ground))
            list.Add(new Finding($"{d.Ground} storey(s) below ground: their ground is dug as a pit before the blocks go in.", Note));
        // The walk (buildings.md "Laying out a building"): can a standing person get into every room from outside?
        foreach (var f in Walk(d, s))
            list.Add(f);
        return list;
    }

    /// <summary>
    /// The walk check on the design's solids, by the rules of <c>--check-building</c> (BuildingWalkCheck.cs): columns 12.5 cm apart, a
    /// standing body (<see cref="World.PlayerRadius"/>, <see cref="World.PlayerHeight"/>) stepping up <see cref="World.StepHeight"/> at most
    /// and dropping any height, from the ground round the building; a ladder joins its foot and its head. It names each room nobody can reach.
    /// </summary>
    public static List<Finding> Walk(BuildingDesign d, BuildingSolids s)
    {
        var found = new List<Finding>();
        if (d.Rooms.Count == 0 || s.Nx == 0)
            return found;
        const double G = 0.125, Margin = 2.5;
        double r = World.PlayerRadius, head = World.PlayerHeight, step = World.StepHeight;
        double lx = s.Xs[0] - Margin, lz = s.Zs[0] - Margin;
        var nx = (int)Math.Ceiling((s.Xs[^1] - s.Xs[0] + 2 * Margin) / G);
        var nz = (int)Math.Ceiling((s.Zs[^1] - s.Zs[0] + 2 * Margin) / G);
        if ((long)nx * nz > 2_000_000)
        {
            found.Add(new Finding("The walk check is skipped: the plot is too big to sample.", Note));
            return found;
        }
        var ground = d.Floor(d.Ground) - d.Storeys[d.Ground].Slab; // (the ground's level: under the ground storey's slab)
        ground = Math.Min(ground, 0);
        // Each column's solid spans (merged), from the grid and the prisms.
        var spans = new List<(double Lo, double Hi)>[nx * nz];
        for (var ix = 0; ix < nx; ix++)
            for (var iz = 0; iz < nz; iz++)
            {
                double x = lx + (ix + 0.5) * G, z = lz + (iz + 0.5) * G;
                var list = new List<(double, double)>();
                int cx = BuildingSolids.Find(s.Xs, x), cz = BuildingSolids.Find(s.Zs, z);
                if (cx >= 0 && cz >= 0)
                    for (var iy = 0; iy < s.Ny; iy++)
                        if (s.At(cx, iy, cz) != 0)
                        {
                            if (list.Count > 0 && Math.Abs(list[^1].Item2 - s.Ys[iy]) < 1e-6)
                                list[^1] = (list[^1].Item1, s.Ys[iy + 1]);
                            else
                                list.Add((s.Ys[iy], s.Ys[iy + 1]));
                        }
                foreach (var p in s.Prisms)
                    if (Through(p, x, z) is { } span)
                        list.Add(span);
                list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
                for (var i = 1; i < list.Count; i++)
                    if (list[i].Item1 <= list[i - 1].Item2 + 1e-6)
                    {
                        list[i - 1] = (list[i - 1].Item1, Math.Max(list[i - 1].Item2, list[i].Item2));
                        list.RemoveAt(i--);
                    }
                spans[ix * nz + iz] = list;
            }
        // Surfaces: the top of each span, and the ground where nothing covers it.
        var reach = (int)Math.Ceiling(r / G);
        var disc = new List<(int, int)>();
        for (var a = -reach; a <= reach; a++)
            for (var b = -reach; b <= reach; b++)
                if ((Math.Max(0, Math.Abs(a) - 0.5) * G) * (Math.Max(0, Math.Abs(a) - 0.5) * G) + (Math.Max(0, Math.Abs(b) - 0.5) * G) * (Math.Max(0, Math.Abs(b) - 0.5) * G) < r * r)
                    disc.Add((a, b));
        var tops = new List<double>[nx * nz];
        var fit = new List<bool>[nx * nz];
        for (var ix = 0; ix < nx; ix++)
            for (var iz = 0; iz < nz; iz++)
            {
                var c = ix * nz + iz;
                var t = new List<double>();
                var sp = spans[c];
                if (!sp.Any(v => v.Lo <= ground + 0.1 && v.Hi >= ground - 0.1))
                    t.Add(ground);
                foreach (var v in sp)
                    if (v.Hi > ground - 0.05)
                        t.Add(v.Hi);
                t.Sort();
                var f = new List<bool>();
                foreach (var y0 in t)
                {
                    // (walking in, a body steps up onto any top its disc reaches a step over its feet, as a stair lifts it before the
                    // next riser is in the way: BuildingWalkCheck's Blocked)
                    var y = y0;
                    for (var pass = 0; pass < 4; pass++)
                    {
                        var lifted = y;
                        foreach (var (a, b) in disc)
                        {
                            int jx = ix + a, jz = iz + b;
                            if (jx < 0 || jz < 0 || jx >= nx || jz >= nz)
                                continue;
                            foreach (var v in spans[jx * nz + jz])
                                if (v.Hi > lifted + 1e-3 && v.Hi <= y + step + 1e-3)
                                    lifted = v.Hi;
                        }
                        if (lifted <= y + 1e-3)
                            break;
                        y = lifted;
                    }
                    var ok = true;
                    foreach (var (a, b) in disc)
                    {
                        int jx = ix + a, jz = iz + b;
                        if (jx < 0 || jz < 0 || jx >= nx || jz >= nz)
                            continue;
                        foreach (var v in spans[jx * nz + jz])
                            if (v.Hi > y + step + 1e-3 && v.Lo < y + head)
                            {
                                ok = false;
                                break;
                            }
                        if (!ok)
                            break;
                    }
                    f.Add(ok);
                }
                tops[c] = t;
                fit[c] = f;
            }
        // From the ground round the edge.
        var seen = new HashSet<(int, int)>();
        var q = new Queue<(int, int)>();
        for (var ix = 0; ix < nx; ix++)
            for (var iz = 0; iz < nz; iz++)
                if (ix == 0 || iz == 0 || ix == nx - 1 || iz == nz - 1)
                {
                    var c = ix * nz + iz;
                    for (var k = 0; k < tops[c].Count; k++)
                        if (fit[c][k] && Math.Abs(tops[c][k] - ground) < 1e-6 && seen.Add((c, k)))
                            q.Enqueue((c, k));
                }
        // Ladders: their foot (the floor beside the hatch's line) and their head (the floor over it) joined both ways.
        var ladders = new List<((double, double, double), (double, double, double), (double, double, double, double))>();
        foreach (var k in d.Risers)
            if (k.Kind == "Ladder")
            {
                var fp = k.Footprint(d);
                ladders.Add(((0, d.Floor(k.Storey), 0), (0, d.Floor(k.Storey + 1), 0), (fp.X0 - 0.9, fp.X1 + 0.9, fp.Z0 - 0.9, fp.Z1 + 0.9)));
            }
        IEnumerable<(int, int)> Near(double y, (double X0, double X1, double Z0, double Z1) box)
        {
            for (var ix = Math.Max(0, (int)((box.X0 - lx) / G)); ix <= Math.Min(nx - 1, (int)((box.X1 - lx) / G)); ix++)
                for (var iz = Math.Max(0, (int)((box.Z0 - lz) / G)); iz <= Math.Min(nz - 1, (int)((box.Z1 - lz) / G)); iz++)
                {
                    var c = ix * nz + iz;
                    for (var k = 0; k < tops[c].Count; k++)
                        if (fit[c][k] && Math.Abs(tops[c][k] - y) < 0.05)
                            yield return (c, k);
                }
        }
        var ladderEnds = ladders.Select(l => (Near(l.Item1.Item2, l.Item3).ToHashSet(), Near(l.Item2.Item2, l.Item3).ToHashSet())).ToList();
        while (q.Count > 0)
        {
            var (c, k) = q.Dequeue();
            var y = tops[c][k];
            int ix = c / nz, iz = c % nz;
            foreach (var (dx, dz) in (ReadOnlySpan<(int, int)>)[(1, 0), (-1, 0), (0, 1), (0, -1)])
            {
                int jx = ix + dx, jz = iz + dz;
                if (jx < 0 || jz < 0 || jx >= nx || jz >= nz)
                    continue;
                var cj = jx * nz + jz;
                var best = -1;
                for (var kk = 0; kk < tops[cj].Count; kk++)
                    if (tops[cj][kk] <= y + step + 1e-3)
                        best = kk;
                if (best >= 0 && fit[cj][best] && seen.Add((cj, best)))
                    q.Enqueue((cj, best));
            }
            foreach (var (foot, top) in ladderEnds)
            {
                var other = foot.Contains((c, k)) ? top : top.Contains((c, k)) ? foot : null;
                if (other == null)
                    continue;
                foreach (var n in other)
                    if (seen.Add(n))
                        q.Enqueue(n);
            }
        }
        // Each room: is any of its floor reached?
        foreach (var room in d.Rooms)
        {
            var y = d.Floor(room.Storey);
            var reached = false;
            var any = false;
            for (var ix = Math.Max(0, (int)((room.X0 - lx) / G)); ix <= Math.Min(nx - 1, (int)((room.X1 - lx) / G)) && !reached; ix++)
                for (var iz = Math.Max(0, (int)((room.Z0 - lz) / G)); iz <= Math.Min(nz - 1, (int)((room.Z1 - lz) / G)) && !reached; iz++)
                {
                    var c = ix * nz + iz;
                    for (var k = 0; k < tops[c].Count; k++)
                        if (tops[c][k] >= y - 0.05 && tops[c][k] <= y + 0.6)
                        {
                            any |= fit[c][k];
                            if (seen.Contains((c, k)))
                                reached = true;
                        }
                }
            if (!any)
                found.Add(new Finding($"Nobody can stand in {Name(d, room)}: it is lower than a person (1.8 m) or full.", Bad, "room", room.Id));
            else if (!reached)
                found.Add(new Finding($"Nobody can walk into {Name(d, room)} from outside: give it a doorway, a stair or a ladder.", Warn, "room", room.Id));
        }
        return found;
    }

    /// <summary>The span of a convex prism on a vertical line, or null when the line misses it.</summary>
    private static (double, double)? Through(BdPrism p, double x, double z)
    {
        double lo = double.MinValue, hi = double.MaxValue;
        double cx = 0, cy = 0, cz = 0;
        foreach (var v in p.P)
        {
            cx += v.X / p.P.Count;
            cy += v.Y / p.P.Count;
            cz += v.Z / p.P.Count;
        }
        foreach (var f in p.Faces)
        {
            // (the face's normal over all its corners, Newell's way: a face with two corners at one point, as a wedge's end where it
            // runs out to nothing, still has one)
            var a = p.P[f[0]];
            double nxv = 0, nyv = 0, nzv = 0;
            for (var i = 0; i < f.Length; i++)
            {
                var (u, w) = (p.P[f[i]], p.P[f[(i + 1) % f.Length]]);
                nxv += (u.Y - w.Y) * (u.Z + w.Z);
                nyv += (u.Z - w.Z) * (u.X + w.X);
                nzv += (u.X - w.X) * (u.Y + w.Y);
            }
            if (nxv * nxv + nyv * nyv + nzv * nzv < 1e-18)
                continue; // (a face of no area: an edge)
            if (nxv * (cx - a.X) + nyv * (cy - a.Y) + nzv * (cz - a.Z) > 0)
                (nxv, nyv, nzv) = (-nxv, -nyv, -nzv); // (outward)
            // Inside: n . (q - a) <= 0, with q = (x, y, z).
            var rest = nxv * (x - a.X) + nzv * (z - a.Z) - nyv * a.Y;
            if (Math.Abs(nyv) < 1e-9)
            {
                if (rest > 1e-9)
                    return null;
                continue;
            }
            var yb = -rest / nyv;
            if (nyv > 0)
                hi = Math.Min(hi, yb);
            else
                lo = Math.Max(lo, yb);
        }
        return hi > lo + 1e-6 && lo > double.MinValue && hi < double.MaxValue ? (lo, hi) : null;
    }
}
