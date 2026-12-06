using System.Globalization;
using System.Text.Json.Nodes;

namespace CallOfSlop;

/// <summary>
/// A building as the Building Designer holds it (Sean, 2026-12-06: docs/sandbox/BUILDING-DESIGNER.md). Rooms are drawn first, on
/// storeys; the walls are not drawn but grow round the rooms as solid blocks (<see cref="BuildingSolids"/>), thick and of one material
/// each, as a concrete building is: there is no inner and outer skin as a ship has. Solids are blocks with no room (plinths, buttresses,
/// ramps). Plain data: x across, y up, z along, metres; the ground at y = 0 under the ground storey's floor.
/// </summary>
public sealed class BuildingDesign
{
    /// <summary>A building's <c>"kind"</c> in its file (a ship design has none, a ground vehicle "ground vehicle").</summary>
    public const string KindName = "building";
    public const int Version = 1;
    public const int MaxStoreys = 16, MaxRooms = 160, MaxSolids = 120, MaxDoors = 240, MaxRisers = 60, MaxRings = 40, MaxName = 48;

    /// <summary>A wall's thickness (Sean's decision: 0.2 to 3 m, in 5 cm steps).</summary>
    public const double MinThick = 0.2, MaxThick = 3.0, ThickStep = 0.05;

    /// <summary>The plan's snap: a quarter metre, or the building kit's 2 m module.</summary>
    public const double FineSnap = 0.25, ModuleSnap = 2.0;

    /// <summary>The lowest clear height a storey takes (a person stands in 1.8 m; the brief's 2.2 m) and the highest.</summary>
    public const double MinStoreyHeight = 2.2, MaxStoreyHeight = 12;

    public string Name = "New building";

    /// <summary>Rooms snap to the 2 m module (the building kit's) instead of a quarter metre.</summary>
    public bool Module;

    public double Snap => Module ? ModuleSnap : FineSnap;

    /// <summary>The storeys from the lowest up; storey <see cref="Ground"/> has its floor at the ground (those under it are below ground).</summary>
    public List<Storey> Storeys = [];

    /// <summary>Which storey stands on the ground: the ones under it are dug in (Sean's decision 6: storeys below ground in the first build).</summary>
    public int Ground;

    /// <summary>The footing under the lowest walls: its depth under the lowest slab, and how far it stands out each side of the wall.</summary>
    public double FootDepth = 0.6, FootOut = 0.15;

    /// <summary>The walls a new room takes (each room keeps its own copy; a wall picked on its own overrides it).</summary>
    public WallSpec Walls = new();

    public List<BdRoom> Rooms = [];
    public List<BdSolid> Solids = [];
    public List<BdDoor> Doors = [];
    public List<BdRiser> Risers = [];
    public List<BdRing> Rings = [];

    private int _next = 1;
    public int NewId() => _next++;

    public BdRoom? Room(int id) => Rooms.Find(r => r.Id == id);
    public BdSolid? Solid(int id) => Solids.Find(s => s.Id == id);
    public BdDoor? Door(int id) => Doors.Find(d => d.Id == id);
    public BdRiser? Riser(int id) => Risers.Find(r => r.Id == id);
    public BdRing? Ring(int id) => Rings.Find(r => r.Id == id);

    /// <summary>Storey k's floor top (y). The ground storey's is 0; each storey above stands on its own slab over the one below.</summary>
    public double Floor(int k)
    {
        if (Storeys.Count == 0)
            return 0;
        k = Math.Clamp(k, 0, Storeys.Count - 1);
        var g = Math.Clamp(Ground, 0, Storeys.Count - 1);
        var y = 0.0;
        for (var i = g; i < k; i++)
            y += Storeys[i].Height + Storeys[i + 1].Slab;
        for (var i = g; i > k; i--)
            y -= Storeys[i].Slab + Storeys[i - 1].Height;
        return y;
    }

    /// <summary>Storey k's ceiling (the underside of what is over it).</summary>
    public double Ceiling(int k) => Floor(k) + Storeys[Math.Clamp(k, 0, Storeys.Count - 1)].Height;

    /// <summary>The storey a y is in (its floor at or under y), for a point in a room.</summary>
    public int StoreyAt(double y)
    {
        var k = 0;
        for (var i = 0; i < Storeys.Count; i++)
            if (Floor(i) - Storeys[i].Slab <= y + 1e-6)
                k = i;
        return k;
    }

    /// <summary>The rooms that stand on storey k: drawn on it, or running up through it from one under it.</summary>
    public IEnumerable<BdRoom> RoomsOn(int k) => Rooms.Where(r => r.Storey <= k && r.Top >= k);

    /// <summary>A plan value snapped to the design's snap.</summary>
    public double SnapTo(double v) => Math.Round(v / Snap) * Snap;

    // ---- JSON (System.Text.Json.Nodes, by hand)

    private static readonly System.Text.Json.JsonSerializerOptions Indented = new() { WriteIndented = true };

    public string ToJson(bool indented = true)
    {
        var o = new JsonObject
        {
            ["format"] = "CallOfSlop building design",
            ["kind"] = KindName,
            ["version"] = Version,
            ["name"] = Name,
            ["module"] = Module,
            ["ground"] = Ground,
            ["footDepth"] = R(FootDepth),
            ["footOut"] = R(FootOut),
            ["walls"] = Walls.ToJson(),
            ["storeys"] = new JsonArray([.. Storeys.Select(s => (JsonNode)new JsonObject { ["height"] = R(s.Height), ["slab"] = R(s.Slab) })]),
            ["rooms"] = new JsonArray([.. Rooms.Select(r => (JsonNode)r.ToJson())]),
            ["solids"] = new JsonArray([.. Solids.Select(s => (JsonNode)s.ToJson())]),
            ["doors"] = new JsonArray([.. Doors.Select(d => (JsonNode)d.ToJson())]),
            ["risers"] = new JsonArray([.. Risers.Select(r => (JsonNode)r.ToJson())]),
            ["rings"] = new JsonArray([.. Rings.Select(r => (JsonNode)r.ToJson())]),
        };
        return indented ? o.ToJsonString(Indented) : o.ToJsonString();
    }

    /// <summary>Whether a design file is a building (its kind), without reading the rest.</summary>
    public static bool IsBuilding(string json)
    {
        try { return JsonNode.Parse(json) is JsonObject o && (string?)o["kind"] == KindName; }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>Reads a design; throws <see cref="FormatException"/> with the reason when it can't. Values out of range are brought in.</summary>
    public static BuildingDesign FromJson(string text)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(text); }
        catch (System.Text.Json.JsonException e) { throw new FormatException("not JSON: " + e.Message); }
        if (root is not JsonObject o)
            throw new FormatException("not a building design (no object)");
        if ((string?)o["kind"] != KindName)
            throw new FormatException("not a building design (its kind isn't \"building\")");
        var d = new BuildingDesign
        {
            Name = Clip((string?)o["name"] ?? "Building"),
            Module = (bool?)o["module"] ?? false,
            FootDepth = Math.Clamp(F(o["footDepth"], 0.6), 0.2, 3),
            FootOut = Math.Clamp(F(o["footOut"], 0.15), 0, 1),
            Walls = WallSpec.FromJson(o["walls"] as JsonObject),
        };
        foreach (var s in o["storeys"]?.AsArray() ?? [])
            if (s is JsonObject so && d.Storeys.Count < MaxStoreys)
                d.Storeys.Add(new Storey { Height = Math.Clamp(F(so["height"], 3), MinStoreyHeight, MaxStoreyHeight), Slab = Math.Clamp(F(so["slab"], 0.3), Storey.MinSlab, Storey.MaxSlab) });
        if (d.Storeys.Count == 0)
            throw new FormatException("a building design needs a storey");
        d.Ground = Math.Clamp((int?)o["ground"] ?? 0, 0, d.Storeys.Count - 1);
        foreach (var r in o["rooms"]?.AsArray() ?? [])
            if (r is JsonObject ro && d.Rooms.Count < MaxRooms)
                d.Rooms.Add(BdRoom.FromJson(ro, d.Take(ro), d));
        foreach (var s in o["solids"]?.AsArray() ?? [])
            if (s is JsonObject so && d.Solids.Count < MaxSolids)
                d.Solids.Add(BdSolid.FromJson(so, d.Take(so), d));
        foreach (var x in o["doors"]?.AsArray() ?? [])
            if (x is JsonObject xo && d.Doors.Count < MaxDoors && BdDoor.FromJson(xo, d.Take(xo), d) is { } door)
                d.Doors.Add(door);
        foreach (var x in o["risers"]?.AsArray() ?? [])
            if (x is JsonObject xo && d.Risers.Count < MaxRisers)
                d.Risers.Add(BdRiser.FromJson(xo, d.Take(xo), d));
        foreach (var x in o["rings"]?.AsArray() ?? [])
            if (x is JsonObject xo && d.Rings.Count < MaxRings)
                d.Rings.Add(BdRing.FromJson(xo, d.Take(xo)));
        var dropped = d.Rooms.RemoveAll(r => r.Storey < 0 || r.Storey >= d.Storeys.Count);
        dropped += d.Solids.RemoveAll(s => s.Storey < 0 || s.Storey >= d.Storeys.Count);
        dropped += d.Risers.RemoveAll(s => s.Storey < 0 || s.Storey + 1 >= d.Storeys.Count);
        dropped += d.Doors.RemoveAll(x => d.Room(x.Room) is null);
        dropped += d.Rings.RemoveAll(x => d.Room(x.Room) is null);
        if (dropped > 0)
            Console.WriteLine($"[building designer] {dropped} thing(s) dropped from \"{d.Name}\": on a storey the design hasn't, or a door with no room");
        return d;
    }

    /// <summary>The id a saved thing had (kept, so a pick outlives an undo), or a new one.</summary>
    private int Take(JsonObject o)
    {
        var id = (int?)o["id"] ?? 0;
        if (id <= 0 || Rooms.Any(r => r.Id == id) || Solids.Any(s => s.Id == id) || Doors.Any(x => x.Id == id) || Risers.Any(x => x.Id == id) || Rings.Any(x => x.Id == id))
            return NewId();
        _next = Math.Max(_next, id + 1);
        return id;
    }

    internal static double F(JsonNode? n, double or)
    {
        if (n is not JsonValue v)
            return or;
        return v.TryGetValue<double>(out var x) && double.IsFinite(x) ? x : or;
    }

    internal static double R(double v) => Math.Round(v, 3);

    internal static string Clip(string s) => s.Length > MaxName ? s[..MaxName] : s;

    internal static string S(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}

/// <summary>A storey: its clear height and the slab it stands on (the ground storey's slab lies on the ground).</summary>
public sealed class Storey
{
    public const double MinSlab = 0.15, MaxSlab = 1.0;
    public double Height = 3.0, Slab = 0.3;
}

/// <summary>
/// How a wall is made (Sean's brief: thickness 0.2 to 3 m in 5 cm steps, its material, an optional batter, parapet and plinth band).
/// A room's walls take its <see cref="BdRoom.Walls"/>; a wall picked on its own keeps only what differs in <see cref="BdRoom.Sides"/>.
/// </summary>
public sealed class WallSpec
{
    public const double MaxBatter = 0.3, PlinthHeight = 0.6, PlinthOut = 0.1, ParapetMax = 1.5;
    public double Thick = 0.5;
    public string Material = "concrete";
    /// <summary>The outer face leans in going up: metres out at the foot per metre of the storey's height (0: plumb). Outside walls of the ground storey only.</summary>
    public double Batter;
    /// <summary>A band at the foot of an outside wall, <see cref="PlinthHeight"/> tall and <see cref="PlinthOut"/> proud (ground storey only).</summary>
    public bool Plinth;
    /// <summary>A parapet over an outside wall where it meets a flat roof: its height (0: none).</summary>
    public double Parapet = 0.9;

    public WallSpec Copy() => new() { Thick = Thick, Material = Material, Batter = Batter, Plinth = Plinth, Parapet = Parapet };

    public static double SnapThick(double t) => Math.Clamp(Math.Round(t / BuildingDesign.ThickStep) * BuildingDesign.ThickStep, BuildingDesign.MinThick, BuildingDesign.MaxThick);

    public JsonObject ToJson() => new()
    {
        ["thick"] = BuildingDesign.R(Thick), ["material"] = Material, ["batter"] = BuildingDesign.R(Batter), ["plinth"] = Plinth, ["parapet"] = BuildingDesign.R(Parapet),
    };

    public static WallSpec FromJson(JsonObject? o) => o is null ? new() : new()
    {
        Thick = SnapThick(BuildingDesign.F(o["thick"], 0.5)),
        Material = (string?)o["material"] is { Length: > 0 and < 32 } m ? m : "concrete",
        Batter = Math.Clamp(BuildingDesign.F(o["batter"], 0), 0, MaxBatter),
        Plinth = (bool?)o["plinth"] ?? false,
        Parapet = Math.Clamp(BuildingDesign.F(o["parapet"], 0.9), 0, ParapetMax),
    };
}

/// <summary>What one wall of a room overrides of the room's walls (null: the room's).</summary>
public sealed class WallOverride
{
    public double? Thick, Batter, Parapet;
    public string? Material;
    public bool? Plinth;

    public bool Empty => Thick is null && Batter is null && Parapet is null && Material is null && Plinth is null;

    public WallSpec Over(WallSpec w) => new()
    {
        Thick = Thick ?? w.Thick, Material = Material ?? w.Material, Batter = Batter ?? w.Batter, Plinth = Plinth ?? w.Plinth, Parapet = Parapet ?? w.Parapet,
    };

    public JsonObject ToJson()
    {
        var o = new JsonObject();
        if (Thick is { } t) o["thick"] = BuildingDesign.R(t);
        if (Material is { } m) o["material"] = m;
        if (Batter is { } b) o["batter"] = BuildingDesign.R(b);
        if (Plinth is { } p) o["plinth"] = p;
        if (Parapet is { } q) o["parapet"] = BuildingDesign.R(q);
        return o;
    }

    public static WallOverride FromJson(JsonObject o) => new()
    {
        Thick = o["thick"] is null ? null : WallSpec.SnapThick(BuildingDesign.F(o["thick"], 0.5)),
        Material = (string?)o["material"] is { Length: > 0 and < 32 } m ? m : null,
        Batter = o["batter"] is null ? null : Math.Clamp(BuildingDesign.F(o["batter"], 0), 0, WallSpec.MaxBatter),
        Plinth = (bool?)o["plinth"],
        Parapet = o["parapet"] is null ? null : Math.Clamp(BuildingDesign.F(o["parapet"], 0.9), 0, WallSpec.ParapetMax),
    };
}

/// <summary>
/// A room: a box on a storey (x and z on plan), running up through <see cref="Span"/> storeys as a hall or a shaft does. Its walls
/// grow outward from its box, so the room keeps its drawn size; two rooms whose faces are within a wall's thickness share one wall.
/// </summary>
public sealed class BdRoom
{
    public static readonly string[] Kinds = ["Room", "Hall", "Store", "Corridor", "Office", "Barracks", "Garage", "Guard post", "Plant room", "Stair hall"];
    public static readonly string[] Roofs = ["Flat", "Mono-pitch", "Gable", "Thrown slab"];
    public static readonly string[] SideNames = ["x0", "x1", "z0", "z1"];
    public const double MinSize = 1.0, MaxPitch = 45, MinPitch = 5, MaxOverhang = 3;

    public int Id;
    public int Storey;
    public int Span = 1; // storeys it runs up through
    public double X0, X1, Z0, Z1;
    public string Kind = "Room";
    public string Label = "";
    public WallSpec Walls = new();
    public Dictionary<string, WallOverride> Sides = [];
    /// <summary>Its roof where nothing stands over it: Flat (with a parapet), Mono-pitch, Gable, or a Thrown slab out past the walls.</summary>
    public string Roof = "Flat";
    public double Pitch = 20, Overhang = 0.6, RoofThick = 0.3;

    public int Top => Storey + Span - 1;
    public double W => X1 - X0;
    public double L => Z1 - Z0;

    /// <summary>The wall on one side (0 x0, 1 x1, 2 z0, 3 z1) as it is made.</summary>
    public WallSpec Wall(int side) => Sides.TryGetValue(SideNames[side], out var o) ? o.Over(Walls) : Walls;

    public void Normalise()
    {
        if (X1 < X0) (X0, X1) = (X1, X0);
        if (Z1 < Z0) (Z0, Z1) = (Z1, Z0);
        if (X1 - X0 < MinSize) X1 = X0 + MinSize;
        if (Z1 - Z0 < MinSize) Z1 = Z0 + MinSize;
    }

    public bool Contains(double x, double z, double margin = 0) => x >= X0 - margin && x <= X1 + margin && z >= Z0 - margin && z <= Z1 + margin;

    public JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["id"] = Id, ["storey"] = Storey, ["span"] = Span,
            ["x0"] = BuildingDesign.R(X0), ["x1"] = BuildingDesign.R(X1), ["z0"] = BuildingDesign.R(Z0), ["z1"] = BuildingDesign.R(Z1),
            ["kind"] = Kind, ["label"] = Label, ["walls"] = Walls.ToJson(),
            ["roof"] = Roof, ["pitch"] = BuildingDesign.R(Pitch), ["overhang"] = BuildingDesign.R(Overhang), ["roofThick"] = BuildingDesign.R(RoofThick),
        };
        var sides = new JsonObject();
        foreach (var (k, v) in Sides)
            if (!v.Empty)
                sides[k] = v.ToJson();
        if (sides.Count > 0)
            o["sides"] = sides;
        return o;
    }

    public static BdRoom FromJson(JsonObject o, int id, BuildingDesign d)
    {
        var r = new BdRoom
        {
            Id = id, Storey = (int?)o["storey"] ?? 0, Span = Math.Clamp((int?)o["span"] ?? 1, 1, BuildingDesign.MaxStoreys),
            X0 = BuildingDesign.F(o["x0"], 0), X1 = BuildingDesign.F(o["x1"], 4), Z0 = BuildingDesign.F(o["z0"], 0), Z1 = BuildingDesign.F(o["z1"], 4),
            Kind = Kinds.Contains((string?)o["kind"]) ? (string)o["kind"]! : "Room",
            Label = BuildingDesign.Clip((string?)o["label"] ?? ""),
            Walls = o["walls"] is JsonObject w ? WallSpec.FromJson(w) : d.Walls.Copy(),
            Roof = Roofs.Contains((string?)o["roof"]) ? (string)o["roof"]! : "Flat",
            Pitch = Math.Clamp(BuildingDesign.F(o["pitch"], 20), MinPitch, MaxPitch),
            Overhang = Math.Clamp(BuildingDesign.F(o["overhang"], 0.6), 0, MaxOverhang),
            RoofThick = Math.Clamp(BuildingDesign.F(o["roofThick"], 0.3), CallOfSlop.Storey.MinSlab, CallOfSlop.Storey.MaxSlab),
        };
        if (o["sides"] is JsonObject so)
            foreach (var (k, v) in so)
                if (SideNames.Contains(k) && v is JsonObject vo && WallOverride.FromJson(vo) is { Empty: false } wo)
                    r.Sides[k] = wo;
        r.Span = Math.Clamp(r.Span, 1, Math.Max(1, d.Storeys.Count - r.Storey));
        r.Normalise();
        return r;
    }
}

/// <summary>A Solid (Sean's decision 1): a block with no room, standing on a storey's floor: a plinth, a buttress, a pier, or a ramp.</summary>
public sealed class BdSolid
{
    public static readonly string[] Kinds = ["Block", "Ramp"];
    public int Id;
    public int Storey;
    public double X0, X1, Z0, Z1;
    /// <summary>How tall it stands over its storey's floor (a ramp: how high its top end is).</summary>
    public double Height = 1;
    public string Kind = "Block";
    public string Material = "concrete";
    /// <summary>A ramp's way up: 0 towards +x, 1 +z, 2 -x, 3 -z.</summary>
    public int Dir;
    /// <summary>How far down under its storey's floor it starts (a plinth or a buttress goes down to the footings).</summary>
    public double Down;

    public JsonObject ToJson() => new()
    {
        ["id"] = Id, ["storey"] = Storey, ["x0"] = BuildingDesign.R(X0), ["x1"] = BuildingDesign.R(X1), ["z0"] = BuildingDesign.R(Z0), ["z1"] = BuildingDesign.R(Z1),
        ["height"] = BuildingDesign.R(Height), ["kind"] = Kind, ["material"] = Material, ["dir"] = Dir, ["down"] = BuildingDesign.R(Down),
    };

    public static BdSolid FromJson(JsonObject o, int id, BuildingDesign d)
    {
        var s = new BdSolid
        {
            Id = id, Storey = (int?)o["storey"] ?? 0,
            X0 = BuildingDesign.F(o["x0"], 0), X1 = BuildingDesign.F(o["x1"], 1), Z0 = BuildingDesign.F(o["z0"], 0), Z1 = BuildingDesign.F(o["z1"], 1),
            Height = Math.Clamp(BuildingDesign.F(o["height"], 1), 0.1, 40), Kind = Kinds.Contains((string?)o["kind"]) ? (string)o["kind"]! : "Block",
            Material = (string?)o["material"] is { Length: > 0 and < 32 } m ? m : "concrete", Dir = Math.Clamp((int?)o["dir"] ?? 0, 0, 3),
            Down = Math.Clamp(BuildingDesign.F(o["down"], 0), 0, 10),
        };
        if (s.X1 < s.X0) (s.X0, s.X1) = (s.X1, s.X0);
        if (s.Z1 < s.Z0) (s.Z0, s.Z1) = (s.Z1, s.Z0);
        if (s.X1 - s.X0 < 0.2) s.X1 = s.X0 + 0.2;
        if (s.Z1 - s.Z0 < 0.2) s.Z1 = s.Z0 + 0.2;
        return s;
    }
}

/// <summary>
/// A plain doorway through one wall of a room (brief 1: between two rooms, or out of the building): on side <see cref="Side"/> of
/// <see cref="Room"/>, its middle at <see cref="At"/> along that wall (x on a z wall, z on an x wall), cut through the whole wall.
/// </summary>
public sealed class BdDoor
{
    /// <summary>
    /// What an opening is (brief 2, BUILDING-DESIGNER.md "Openings"): each a hole through the wall's one block, its reveal the block's own
    /// faces. The first three reach the floor and are ways through; the rest stand on a sill.
    /// </summary>
    public static readonly string[] Kinds = ["Doorway", "Door", "Vehicle door", "Window", "Slit", "Socket", "Casemate", "Pass-through"];
    public static readonly string[] VehicleStyles = ["Roller", "Sliding"];
    public static readonly string[] PassKinds = ["Chute", "Roller run", "Belt", "Pipe", "Cable"];

    /// <summary>The widest any opening may be and the tallest (each kind has its own range: <see cref="Limits"/>).</summary>
    public const double MinW = 0.08, MaxW = 12, MinH = 0.1, MaxH = 8;

    /// <summary>Past this width a hole gets a lintel over it (Sean's decision 5: the designer adds one and says so).</summary>
    public const double LintelSpan = 2.0;

    public int Id;
    public int Room;
    public int Side; // 0 x0, 1 x1, 2 z0, 3 z1
    public double At;
    public double W = 1.2, H = 2.2;
    /// <summary>The storey of its room it is on (a room running through several storeys has a door on any of them).</summary>
    public int Storey;
    public string Kind = "Doorway";
    /// <summary>Its foot over the storey's floor (0 for the kinds that are ways through).</summary>
    public double Sill;
    /// <summary>Where a door's leaf or a window's glass stands in the wall: 0 the inner face, 1 the outer face.</summary>
    public double Depth = 0.5;
    /// <summary>A window's frame width (the Ship Designer's frame width slider).</summary>
    public double Frame = 0.06;
    public bool SlopedSill = true;
    /// <summary>A slit's width at the inner face (it splays in from <see cref="W"/> outside); a casemate's width at the outer face.</summary>
    public double Splay = 0.9;
    /// <summary>A socket's well: how deep it is cut in from the outer face.</summary>
    public double Well = 0.6;
    /// <summary>A socket's blanking cover is on.</summary>
    public bool Cover = true;
    public string Style = "Roller";
    public string Pass = "Pipe";
    /// <summary>A casemate's mount: a Weapon Designer design's name ("" none chosen yet).</summary>
    public string Mount = "";

    public bool IsWay => Kind is "Doorway" or "Door" or "Vehicle door";
    public bool IsSplayed => Kind is "Slit" or "Casemate";

    /// <summary>Its width at the outer face (what a batter and a plinth are opened for).</summary>
    public double OuterW => Kind == "Casemate" ? Math.Max(W, Splay) : W;

    /// <summary>Its widest (a slit's inner splay, a casemate's mouth): the hole cut through the wall.</summary>
    public double CutW => IsSplayed ? Math.Max(W, Splay) : W;

    public string Word => Kind == "Doorway" ? "doorway" : Kind.ToLowerInvariant();

    /// <summary>A kind's sizes: width, height, sill and splay ranges.</summary>
    public static (double W0, double W1, double H0, double H1, double S0, double S1, double P0, double P1) Limits(string kind) => kind switch
    {
        "Door" => (0.8, 3, 2, 4, 0, 0, 0, 0),
        "Vehicle door" => (2.5, 12, 2.5, 8, 0, 0, 0, 0),
        "Window" => (0.3, 4, 0.3, 3, 0.6, 3, 0, 0),
        "Slit" => (0.08, 0.3, 0.3, 1.5, 0.9, 2, 0.4, 1.6),
        "Socket" => (0.3, 6, 0.3, 6, 0, 5, 0, 0),
        "Casemate" => (0.4, 2, 0.4, 2, 0.6, 2, 1, 5),
        "Pass-through" => (0.1, 2, 0.1, 2, 0, 5, 0, 0),
        _ => (0.8, 6, 2, 6, 0, 0, 0, 0),
    };

    /// <summary>The sizes a new opening of a kind takes.</summary>
    public void Preset(string kind)
    {
        Kind = kind;
        (W, H, Sill, Depth) = kind switch
        {
            "Door" => (1.0, 2.1, 0.0, 0.0),
            "Vehicle door" => (4.0, 4.0, 0.0, 0.0),
            "Window" => (1.2, 1.2, 1.0, 0.7),
            "Slit" => (0.15, 0.9, 1.2, 0.5),
            "Socket" => (1.0, 1.0, 1.0, 0.5),
            "Casemate" => (0.8, 0.6, 1.0, 0.5),
            "Pass-through" => (PassSize(Pass).W, PassSize(Pass).H, 1.0, 0.5),
            _ => (1.2, 2.2, 0.0, 0.5),
        };
        Splay = kind == "Casemate" ? 2.4 : 0.9;
        Clamp(null);
    }

    /// <summary>A pass-through's hole for what runs through it.</summary>
    public static (double W, double H) PassSize(string pass) => pass switch
    {
        "Chute" => (0.8, 0.8),
        "Roller run" => (1.0, 0.6),
        "Belt" => (1.4, 0.5),
        "Cable" => (0.2, 0.2),
        _ => (0.4, 0.4),
    };

    /// <summary>Brings its sizes into its kind's ranges (a socket's in 0.1 m steps, as sized sockets are) and under the storey's height.</summary>
    public void Clamp(BuildingDesign? d)
    {
        if (Array.IndexOf(Kinds, Kind) < 0)
            Kind = "Doorway";
        var (w0, w1, h0, h1, s0, s1, p0, p1) = Limits(Kind);
        W = Math.Clamp(W, w0, w1);
        H = Math.Clamp(H, h0, h1);
        Sill = Math.Clamp(Sill, s0, s1);
        if (p1 > 0)
            Splay = Math.Clamp(Splay, p0, p1);
        if (Kind == "Socket")
        {
            W = Math.Round(W * 10) / 10;
            H = Math.Round(H * 10) / 10;
        }
        Depth = Math.Clamp(Depth, 0, 1);
        Frame = Math.Clamp(Frame, 0.03, 0.2);
        Well = Math.Clamp(Well, 0.1, 3);
        if (Array.IndexOf(VehicleStyles, Style) < 0)
            Style = "Roller";
        if (Array.IndexOf(PassKinds, Pass) < 0)
            Pass = "Pipe";
        Mount = BuildingDesign.Clip(Mount);
        if (d != null && Storey >= 0 && Storey < d.Storeys.Count)
            H = Math.Max(h0, Math.Min(H, Headroom(d) - Sill));
    }

    /// <summary>From its storey's floor to its room's ceiling (a room up through several storeys has no floor between).</summary>
    public double Headroom(BuildingDesign d) =>
        d.Room(Room) is { } r ? d.Ceiling(Math.Max(r.Top, Storey)) - d.Floor(Storey) : d.Storeys[Storey].Height;

    public JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["id"] = Id, ["room"] = Room, ["side"] = Side, ["at"] = BuildingDesign.R(At), ["w"] = BuildingDesign.R(W), ["h"] = BuildingDesign.R(H), ["storey"] = Storey,
        };
        if (Kind == "Doorway")
            return o;
        o["kind"] = Kind;
        if (!IsWay)
            o["sill"] = BuildingDesign.R(Sill);
        switch (Kind)
        {
            case "Door": o["depth"] = BuildingDesign.R(Depth); break;
            case "Vehicle door": o["depth"] = BuildingDesign.R(Depth); o["style"] = Style; break;
            case "Window": o["depth"] = BuildingDesign.R(Depth); o["frame"] = BuildingDesign.R(Frame); o["slopedSill"] = SlopedSill; break;
            case "Slit": o["splay"] = BuildingDesign.R(Splay); break;
            case "Socket": o["well"] = BuildingDesign.R(Well); o["cover"] = Cover; break;
            case "Casemate": o["splay"] = BuildingDesign.R(Splay); o["mount"] = Mount; break;
            case "Pass-through": o["pass"] = Pass; break;
        }
        return o;
    }

    public static BdDoor? FromJson(JsonObject o, int id, BuildingDesign d)
    {
        var x = new BdDoor
        {
            Id = id, Room = (int?)o["room"] ?? 0, Side = Math.Clamp((int?)o["side"] ?? 0, 0, 3), At = BuildingDesign.F(o["at"], 0),
            W = BuildingDesign.F(o["w"], 1.2), H = BuildingDesign.F(o["h"], 2.2), Storey = (int?)o["storey"] ?? -1,
            Kind = (string?)o["kind"] ?? "Doorway", Sill = BuildingDesign.F(o["sill"], 0), Depth = BuildingDesign.F(o["depth"], 0.5),
            Frame = BuildingDesign.F(o["frame"], 0.06), SlopedSill = (bool?)o["slopedSill"] ?? true, Splay = BuildingDesign.F(o["splay"], 0.9),
            Well = BuildingDesign.F(o["well"], 0.6), Cover = (bool?)o["cover"] ?? true, Style = (string?)o["style"] ?? "Roller",
            Pass = (string?)o["pass"] ?? "Pipe", Mount = (string?)o["mount"] ?? "",
        };
        if (Array.IndexOf(Kinds, x.Kind) < 0)
        {
            Console.WriteLine($"[building designer] an opening of an unknown kind \"{x.Kind}\" read as a doorway");
            x.Kind = "Doorway";
        }
        if (d.Room(x.Room) is not { } r)
            return null;
        if (x.Storey < r.Storey || x.Storey > r.Top)
            x.Storey = r.Storey;
        x.Clamp(null);
        return x;
    }
}

/// <summary>
/// A turret ring on a room's roof slab (brief 2): a round ring of diameter <see cref="D"/> (0.1 m steps, as sized round sockets) at
/// (X, Z), over a square hole the ring covers (never a hole wider than what fills it).
/// </summary>
public sealed class BdRing
{
    public const double MinD = 1, MaxD = 8;
    public int Id;
    public int Room;
    public double X, Z, D = 2;

    /// <summary>Half the side of the square hole under it: its corners stay under the ring.</summary>
    public double HoleHalf => D / 2 / Math.Sqrt(2) - 0.02;

    public JsonObject ToJson() => new() { ["id"] = Id, ["room"] = Room, ["x"] = BuildingDesign.R(X), ["z"] = BuildingDesign.R(Z), ["d"] = BuildingDesign.R(D) };

    public static BdRing FromJson(JsonObject o, int id) => new()
    {
        Id = id, Room = (int?)o["room"] ?? 0, X = BuildingDesign.F(o["x"], 0), Z = BuildingDesign.F(o["z"], 0),
        D = Math.Round(Math.Clamp(BuildingDesign.F(o["d"], 2), MinD, MaxD) * 10) / 10,
    };
}

/// <summary>
/// A way up from storey <see cref="Storey"/> to the one over it: a Stair (buildings.md "Laying out a building": 1.75 m wide, steps of
/// 25 cm or less, a tread of 29 cm, as the kit's Wide Stair) or a Ladder through a hatch. (X, Z) is the foot's middle; it rises
/// towards <see cref="Dir"/> (0 +x, 1 +z, 2 -x, 3 -z). The slab over it is opened over its whole flight.
/// </summary>
public sealed class BdRiser
{
    public static readonly string[] Kinds = ["Stair", "Ladder"];
    public const double StairWidth = 1.75, Tread = 3.5 / 12, MaxRise = 0.25, LadderW = 0.9, LadderL = 0.8;
    public int Id;
    public string Kind = "Stair";
    public int Storey;
    public double X, Z;
    public int Dir = 1;

    /// <summary>Its steps' count and rise, for the floor-to-floor height it climbs.</summary>
    public static (int N, double Rise) Steps(double climb)
    {
        var n = Math.Max(1, (int)Math.Ceiling(climb / MaxRise - 1e-6));
        return (n, climb / n);
    }

    /// <summary>Its plan footprint (x0, x1, z0, z1): a stair's flight from its foot's line, a ladder's hatch.</summary>
    public (double X0, double X1, double Z0, double Z1) Footprint(BuildingDesign d)
    {
        double hw, run;
        if (Kind == "Ladder")
            (hw, run) = (LadderW / 2, LadderL);
        else
        {
            var climb = d.Floor(Storey + 1) - d.Floor(Storey);
            var (n, _) = Steps(climb);
            (hw, run) = (StairWidth / 2, n * Tread);
        }
        return Dir switch
        {
            0 => (X, X + run, Z - hw, Z + hw),
            2 => (X - run, X, Z - hw, Z + hw),
            3 => (X - hw, X + hw, Z - run, Z),
            _ => (X - hw, X + hw, Z, Z + run),
        };
    }

    public JsonObject ToJson() => new()
    {
        ["id"] = Id, ["kind"] = Kind, ["storey"] = Storey, ["x"] = BuildingDesign.R(X), ["z"] = BuildingDesign.R(Z), ["dir"] = Dir,
    };

    public static BdRiser FromJson(JsonObject o, int id, BuildingDesign d) => new()
    {
        Id = id, Kind = Kinds.Contains((string?)o["kind"]) ? (string)o["kind"]! : "Stair", Storey = (int?)o["storey"] ?? 0,
        X = BuildingDesign.F(o["x"], 0), Z = BuildingDesign.F(o["z"], 0), Dir = Math.Clamp((int?)o["dir"] ?? 1, 0, 3),
    };
}
