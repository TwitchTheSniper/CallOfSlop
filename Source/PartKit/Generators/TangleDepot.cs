using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The Tangle Depot (Sean, 2026-12-05: the survival start, brief W; /mnt/project-files/survival-start/BRIEFS.md and the design doc): the
/// abandoned concrete depot 450 m from the crash on Tangle, at brief D's <c>start.warehouse</c>, which the "Crash on Tangle" start builds as
/// its site. It is a cache, not a working factory: a smelter, a Foundry and a Press stand ready, and the rest of a small line (Extruder,
/// Building Station, Bake Oven) waits in painted floor bays for the player to build, as the tutorial for how things are made.
/// <para>What it is for, and so its plan: a supply depot the miners left. Vehicles come in from the yard through three garage doors, one a
/// bay; people use the door beside the genset at the east end. The west bay is the refinery (ore tipped in at its door, the smelter and the
/// Foundry), the middle bay the press and the floor bays of the line along the roller run, the east bay the vehicle bay and the stores, with
/// the bunk room in its back corner (the one room with a ceiling: somewhere dry and dark to sleep). Nothing is warm: it has stood empty.
/// Brutalist (buildings.md): bare concrete, one tall mass with the lid round its roof, a long canopy over the vehicle doors (its one bold
/// move: the loading front), slot walls high up where things are kept, sodium lamps outside, cold strip lights inside.</para>
/// <para>Laid through the game's own rules (<see cref="BlueprintScript"/>) on Works Floor Slabs, which every machine stands on; the walls
/// stand on the slabs' metre sockets and on each other. Site frame: x east, z north (the blueprint's +z), y up; the front (low z, south) faces
/// the yard, where a site start's people would wake (GameSiteStart.cs).</para>
/// </summary>
public sealed partial class TangleDepot : IPartGenerator
{
    public string Name => "tangle_depot";

    public const string BlueprintName = "Tangle Depot";
    public const string File = "Constructs/Blueprints/TangleDepot.json";

    public void Make(PartOutput o)
    {
        Script.Root = o.Root;
        o.File(File, Script.Build().Text());
        o.File(LampFile, Small.Lamp().Text());
        o.File(StockFile, Small.StockCrate().Text());
    }

    public const string LampBlueprint = "Depot Battery Lamp", LampFile = "Constructs/Blueprints/DepotBatteryLamp.json";
    public const string StockBlueprint = "Depot Stock Crate", StockFile = "Constructs/Blueprints/DepotStockCrate.json";

    /// <summary>The kit a <see cref="StockBlueprint"/> crate is packed with (Constructs/Kits.json): parts Caledon Highport trades for.</summary>
    public const string StockKit = "Depot stock";

    /// <summary>The seed parts for the shuttle's Life Support Unit (Constructs/Kits.json): 2 Circuit Boards and a Wiring Loom.</summary>
    public const string SeedKit = "Life Support spares";

    /// <summary>Units of bulk ammo in the ammunition locker by the east door: 60 sidearm rounds (played proof P4).</summary>
    public const int LockerAmmo = 6;

    /// <summary>What the cache holds, for --depot-check (DepotCheck.cs): the blank kinds by the press, the floor bays, the most the drill rig may weigh.</summary>
    public static int BlankKinds => Script.Blanks.Length;

    public static int BayCount => Script.Bays.Length;

    /// <summary>The Fluid Hose Reels on the shuttle pad.</summary>
    public static int FuelReels => Script.FuelReelAt.Length;

    /// <summary>Rounds each roof sentry's crate starts with.</summary>
    public const int SentryRoundsEach = Script.SentryRounds;

    public static float RigMostKg => Script.RigMostKg;

    /// <summary>The depot's small loose bodies, each its own blueprint (the site start lays them with the depot: its "loose").</summary>
    private sealed class Small : BlueprintScript
    {
        private Small(string name) : base(name)
        {
        }

        /// <summary>
        /// A Bulkhead Light on a charged Battery: a body of its own, so it lights the genset in the dark before anything runs (on the depot
        /// it would light the whole circuit). Sean's design doc: "the fuelled genset with a small battery lamp on it".
        /// </summary>
        public static Small Lamp()
        {
            var s = new Small(LampBlueprint)
            {
                Description = "A Bulkhead Light on a Battery: a work lamp that lights wherever it is set down, until the battery runs flat (the Tangle Depot's, on its genset).",
                Group = "Factories",
            };
            var b = s.Root("Battery", Vector3.Zero, new Orient(Vector3.UnitY, Vector3.UnitY, Vector3.UnitX, Vector3.UnitX));
            var l = s.Onto(b, "+y", "Bulkhead Light", "back");
            s.Config(l, ("colour", "#ffd9a0"));
            return s;
        }

        /// <summary>A sealed crate of depot stock (survival brief X: a first trade cargo): a Kit Crate 1 m packed with <see cref="StockKit"/>.</summary>
        public static Small StockCrate()
        {
            var s = new Small(StockBlueprint)
            {
                Description = "A sealed crate of supply depot stock: batteries, lamps and fuel tanks a station buys. F with empty hands unpacks it.",
                Group = "Factories",
            };
            var c = s.Root("Kit Crate 1 m", Vector3.Zero, new Orient(Vector3.UnitY, Vector3.UnitY, Vector3.UnitX, Vector3.UnitX));
            s.Text(c, StockKit);
            return s;
        }
    }

    private sealed partial class Script : BlueprintScript
    {
        /// <summary>The repository's root (PartOutput.Root): the drill rig's blueprint is read from there.</summary>
        public static string Root = ".";

        private Script() : base(BlueprintName)
        {
        }

        // ---------------------------------------------------------------- the look (buildings.md "Brutalism")

        public const string Wall = "#a29e94", Cap = "#858179", Floor = "#7d796f", Green = "#2f5a3c", Navy = "#1f2b45", Slate = "#4b5157",
            Hazard = "#d8b02a", Steel = "#4a5058", Stock = "#c9a24a", Refining = "#d17a22", Power = "#b5452b";

        // ---------------------------------------------------------------- the plan (metres, site frame)

        public const float FloorY = 0.3f; // (a Works Floor Slab's top)
        public const float Course = 2.75f; // (a concrete wall's height)
        public const int Courses = 3; // (the hall: 8.25 m of wall, room for a Hearth Block's 5 m and a crane later)
        public const float WallTop = FloorY + Course * Courses;

        // The shell's wall lines: corner origins (a wall's origin is its first cell's centre) at X0, Z0 and 4 n + 3.75 m on, so whole 4 m walls
        // fill between the corners' 2 m legs (a room of 16 (n + 1) cells: buildings.md, RoomCorners). 60 by 36 m.
        public const float X0 = -30f, Z0 = 2f;
        public const int NX = 14, NZ = 8; // (whole walls along x and along z between the corners)
        public const float X1 = X0 + 4 * NX + 3.75f, Z1 = Z0 + 4 * NZ + 3.75f;

        /// <summary>The bays' dividing lines (x) and the garage doors' walls (their origins on the front).</summary>
        public static readonly float[] BayLines = [-9f, 11f];

        public static readonly float[] GarageAt = [-20f, 0f, 20f];

        /// <summary>The people's door: a Door Wall 2 m at this origin (z) on the east end, then a 2 m wall; the genset stands inside it.</summary>
        public const float PeopleDoorAt = Z0 + 6;

        private static Vector3 V(float x, float y, float z) => new(x, y, z);

        private static readonly Orient Up = new(Vector3.UnitY, Vector3.UnitY, Vector3.UnitX, Vector3.UnitX);

        /// <summary>Upright with its own +x along <paramref name="d"/>.</summary>
        private static Orient Run(Vector3 d) => new(Vector3.UnitY, Vector3.UnitY, Vector3.UnitX, d);

        private readonly Dictionary<(int I, int J), VPart> _slabs = new();
        private readonly List<string> _notes = new();

        private void Note(string line)
        {
            _notes.Add(line);
            Console.WriteLine($"[tangle_depot] {line}");
        }

        public static Script Build()
        {
            var s = new Script
            {
                Description = "The Tangle Depot: an abandoned concrete supply depot on Tangle, the Crash on Tangle start's site (survival brief W). Three tall bays behind " +
                              "three vehicle doors: the refinery (a smelter and a Foundry), the press and the floor bays of a small line waiting to be built, the vehicle bay " +
                              "and the stores, with a bunk room at the back. A yard with a shuttle pad in front. Set it on flat ground on a planet.",
                Group = "Factories",
            };
            s.LayFloor();
            s.LayShell();
            s.LayRoof();
            s.LayRefinery();
            s.LayPressBay();
            s.LayEastBay();
            s.LayPower();
            s.LayLamps();
            s.LayFront();
            s.LayYard();
            s.LaySentries();
            s.LaySentryFeeds();
            s.LaySwitched();
            s.LaySleepers();
            s.LayButtresses();
            s.LayStack();
            s.LayCache();
            s.Note($"{s.Live.PartCount} parts, {s.Live.LinkCount} links");
            return s;
        }

        // ---------------------------------------------------------------- the floor

        /// <summary>A slab's centre: columns of 8 m from x -32, rows from z 0 (row -1 is the apron in front).</summary>
        private static Vector3 SlabAt(int i, int j) => V(-28 + 8 * i, FloorY * 0.5f, 4 + 8 * j);

        private VPart Slab(int i, int j, string paint)
        {
            if (_slabs.TryGetValue((i, j), out var t))
                return t;
            VPart? on = _slabs.TryGetValue((i - 1, j), out var w) ? w : _slabs.TryGetValue((i + 1, j), out var e) ? e : _slabs.TryGetValue((i, j - 1), out var n) ? n : _slabs.TryGetValue((i, j + 1), out var sn) ? sn : null;
            t = _slabs.Count == 0 ? Root("Works Floor Slab 8 m", SlabAt(i, j), Up) : Put("Works Floor Slab 8 m", SlabAt(i, j), Up, on: on);
            _slabs[(i, j)] = t;
            Paint(t, paint);
            Finish(t, "concrete");
            return t;
        }

        private void LayFloor()
        {
            for (var j = 0; j < 5; j++)
                for (var i = 0; i < 8; i++)
                    Slab(i, j, Floor);
            for (var i = 0; i < 8; i++)
                Slab(i, -1, Cap); // (the apron in front of the doors)
        }

        // ---------------------------------------------------------------- the shell

        /// <summary>A wall-module piece (a wall, a corner) with its origin at (<paramref name="x"/>, course, <paramref name="z"/>), its own +x along <paramref name="d"/>, stood by <paramref name="by"/> (at the origin's foot).</summary>
        private VPart Piece(string part, float x, float z, int course, Vector3 d, string? by = null, string paint = Wall)
        {
            var p = At(part, V(x, FloorY + 0.125f + Course * course, z), Run(d), by);
            Paint(p, paint);
            Finish(p, "concrete");
            return p;
        }

        /// <summary>A part with its origin at <paramref name="origin"/>, turned as <paramref name="o"/> says: on whichever free socket puts it there.</summary>
        private VPart At(string part, Vector3 origin, Orient o, string? by = null, VPart? on = null)
        {
            var def = Def(part);
            return Put(part, origin + Rot24.Apply(FirstTurn(o), (def.BoundsMin + def.BoundsMax) * 0.5f), o, 0.03f, on, by);
        }

        private static readonly Vector3 E = Vector3.UnitX, W = -Vector3.UnitX, N = Vector3.UnitZ, S = -Vector3.UnitZ;

        /// <summary>The front's garage walls, one a bay.</summary>
        private readonly List<VPart> _garages = new();

        private VPart? _peopleDoor, _doorSide;

        /// <summary>The front's ground-course walls (garage walls too), west to east, and the top course's walls all round (the hall lamps hang on them).</summary>
        private readonly List<(VPart Wall, float X)> _front = new();

        private readonly List<VPart> _upper = new();

        private readonly List<VPart> _blank = new(); // (the ground course's plain walls on the ends and the back: the buttresses go on them)

        private void LayShell()
        {
            for (var c = 0; c < Courses; c++)
            {
                // Counterclockwise from the south-west corner, each corner after the run before it (the far corners' origins are off the
                // floor's metre sockets: they go on the last wall's end). Each corner's legs run along its own +x and +z.
                var top = c == Courses - 1;
                Piece("Concrete Wall Corner", X0, Z0, c, E);
                // The front (south), running east: its outside is each piece's own -z.
                for (var k = 0; k < NX; k++)
                {
                    var x = X0 + 2 + 4 * k;
                    VPart w;
                    if (c == 0 && GarageAt.Contains(x))
                        _garages.Add(w = Piece("Concrete Garage Wall 4 m", x, Z0, c, E));
                    else
                        w = Piece(top ? "Concrete Slot Wall 4 m" : "Concrete Wall 4 m", x, Z0, c, E);
                    if (c == 0)
                        _front.Add((w, x));
                    if (c == 1 && k % 2 == 1)
                        _upper.Add(w);
                }
                // The east end, running north; the back (north), running west; the west end, running south. Slot walls in the top course.
                Piece("Concrete Wall Corner", X1, Z0, c, N);
                for (var k = 0; k < NZ; k++)
                {
                    var z = Z0 + 2 + 4 * k;
                    if (c == 0 && z == PeopleDoorAt)
                    {
                        _peopleDoor = Piece("Concrete Door Wall 2 m", X1, z, c, N);
                        _doorSide = Piece("Concrete Wall 2 m", X1, z + 2, c, N);
                    }
                    else if (Piece(top ? "Concrete Slot Wall 4 m" : "Concrete Wall 4 m", X1, z, c, N) is var e && c == 0)
                        _blank.Add(e);
                }
                Piece("Concrete Wall Corner", X1, Z1, c, W);
                for (var k = 0; k < NX; k++)
                {
                    var w = Piece(top ? "Concrete Ribbon Wall 4 m" : "Concrete Wall 4 m", X1 - 2 - 4 * k, Z1, c, W);
                    if (c == 0)
                        _blank.Add(w);
                    if (c == 1 && k % 2 == 1)
                        _upper.Add(w);
                }
                Piece("Concrete Wall Corner", X0, Z1, c, S);
                for (var k = 0; k < NZ; k++)
                    if (Piece(top ? "Concrete Slot Wall 4 m" : "Concrete Wall 4 m", X0, Z1 - 2 - 4 * k, c, S) is var e && c == 0)
                        _blank.Add(e);
            }
            // The doors: two leaves on each garage wall's hinges, a steel door in the people's door.
            foreach (var g in _garages)
                foreach (var hinge in new[] { "hinge", "hinge2" })
                {
                    var h = Onto(g, hinge, "Door Hinge", "base");
                    Paint(Onto(h, "leaf", "Garage Door Leaf", "hang"), Green);
                }
            if (_peopleDoor != null)
            {
                var h = Onto(_peopleDoor, "hinge", "Door Hinge", "base");
                Paint(Onto(h, "leaf", "Steel Door 1.25 m", "hang"), Green);
            }
            // The bays' columns, full height, on the dividing lines.
            foreach (var x in BayLines)
                for (var z = Z0 + 8; z < Z1 - 4; z += 8)
                    for (var c = 0; c < Courses; c++)
                        Piece("Concrete Column 2.75 m", x, z, c, E, null, Cap);
        }

        // ---------------------------------------------------------------- the roof and its lid

        private readonly Dictionary<(int I, int J), VPart> _roof = new();

        private void LayRoof()
        {
            var y = WallTop; // (a roof slab's foot on the walls' tops)
            for (var j = 0; j <= NZ; j++)
                for (var i = 0; i <= NX; i++)
                {
                    var r = At("Concrete Floor 4x4 m", V(X0 + 4 * i, y + 0.125f, Z0 + 4 * j), Up);
                    Paint(r, Cap);
                    Finish(r, "concrete");
                    _roof[(i, j)] = r;
                }
            // The lid: a fascia on every edge slab's outer edge, from the slab's underside up (its back toward the slab), and the corners.
            var ly = y + 0.125f; // (a slab's edge sockets at its middle)
            VPart? south = null, north = null, west = null, east = null;
            for (var i = 0; i <= NX; i++)
            {
                south = Lid(_roof[(i, 0)], V(X0 + 4 * i, ly, Z0 - 0.125f), E);
                if (i == 0)
                    north = Lid(_roof[(i, NZ)], V(X0 + 4 * i + 3.75f, ly, Z1 + 0.125f), W); // (the west end of the north run, running west: its last)
                else
                    Lid(_roof[(i, NZ)], V(X0 + 4 * i + 3.75f, ly, Z1 + 0.125f), W);
            }
            for (var j = 0; j <= NZ; j++)
            {
                var w = Lid(_roof[(0, j)], V(X0 - 0.125f, ly, Z0 + 4 * j + 3.75f), S);
                if (j == 0)
                    west = w; // (the south end of the west run, running south: its last)
                east = Lid(_roof[(NX, j)], V(X1 + 0.125f, ly, Z0 + 4 * j), N);
            }
            // The corners, each on the end of the run that arrives there going round counterclockwise.
            foreach (var f in new[] { south!, east!, north!, west! })
            {
                var k = Paint(Onto(f, "r", "Concrete Fascia Corner", "+z"), Cap);
                Finish(k, "concrete");
            }
        }

        private VPart Lid(VPart slab, Vector3 at, Vector3 d)
        {
            var p = Stand("Concrete Fascia 4 m", at, Run(d), slab, "back0");
            Paint(p, Cap);
            Finish(p, "concrete");
            return p;
        }


        // ---------------------------------------------------------------- the machines and stores

        private static readonly Orient Front = new(Vector3.UnitY, Vector3.UnitY, Vector3.UnitZ, Vector3.UnitZ);

        /// <summary>A part stood on the floor by its socket <paramref name="by"/> at (<paramref name="x"/>, <paramref name="z"/>), turned <paramref name="o"/>.</summary>
        private VPart On(string part, float x, float z, Orient o, string by = "bottom", string? paint = null)
        {
            var p = Stand(part, V(x, FloorY, z), o, null, by);
            if (paint != null)
                Paint(p, paint);
            return p;
        }

        /// <summary>
        /// <see cref="On"/>, or as near it as the floor's sockets allow (a small part's foot off the slab's lattice): spots out to half a
        /// metre, nearest first, the move noted.
        /// </summary>
        private VPart OnNear(string part, float x, float z, Orient o, string by, string? paint = null)
        {
            VehicleKitException? first = null;
            foreach (var (dx, dz) in Nearby)
                try
                {
                    var p = On(part, x + dx, z + dz, o, by, paint);
                    if (dx != 0 || dz != 0)
                        Note($"a {part} at ({x + dx:0.00}, {z + dz:0.00}), {MathF.Sqrt(dx * dx + dz * dz):0.00} m off ({x:0.00}, {z:0.00}): the floor's sockets");
                    return p;
                }
                catch (VehicleKitException e)
                {
                    first ??= e;
                }
            throw first!;
        }

        private static readonly (float X, float Z)[] Nearby = Enumerable.Range(-2, 5).SelectMany(i => Enumerable.Range(-2, 5).Select(j => (i * 0.25f, j * 0.25f)))
            .OrderBy(d => d.Item1 * d.Item1 + d.Item2 * d.Item2).ThenBy(d => d.Item1).ThenBy(d => d.Item2).ToArray();

        /// <summary>A named port's place on a part (site frame) and the way it faces.</summary>
        private (Vector3 At, Vector3 Face) PortOf(VPart p, string? name)
        {
            ref var cp = ref Live.Parts[p.Index];
            if (name == null) // (a bin's chute leaves its top)
                return (FromRest(cp.Pos + Rot24.Apply(cp.Rot, new Vector3((p.Def.BoundsMin.X + p.Def.BoundsMax.X) * 0.5f, p.Def.BoundsMax.Y + 0.05f, (p.Def.BoundsMin.Z + p.Def.BoundsMax.Z) * 0.5f))), Vector3.UnitY);
            var np = p.Def.NamedPorts.FirstOrDefault(x => x.Name == name) ?? throw new VehicleKitException($"a {p.Name} has no port \"{name}\"");
            return (FromRest(cp.Pos + Rot24.Apply(cp.Rot, np.At)), Rot24.Apply(cp.Rot, ConstructParts.DirVector(np.Face)));
        }

        private const float SegmentMax = 7.5f; // (a chute's segment reaches at most 8 m)

        /// <summary>A chute laid square through the air: out of the first port along its face, up to <paramref name="height"/>, along x, then z, and down into the second port.</summary>
        private void Chute(VPart from, string? fromPort, VPart to, string? toPort, float height) => Route("chute", from, fromPort, to, toPort, height, Stock);

        /// <summary>A link of <paramref name="type"/> laid as <see cref="Chute"/> lays one.</summary>
        private void Route(string type, VPart from, string? fromPort, VPart to, string? toPort, float height, string paint, bool laid = false)
        {
            var (a, fa) = PortOf(from, fromPort);
            var (b, fb) = PortOf(to, toPort);
            Vector3 a1 = a + fa * 0.6f, b1 = b + fb * 0.6f;
            var pts = new[] { a1, V(a1.X, height, a1.Z), V(b1.X, height, a1.Z), V(b1.X, height, b1.Z), b1 };
            var nodes = new List<Vector3>();
            var last = a;
            foreach (var q in pts)
            {
                if (Vector3.Distance(q, last) < 0.05f)
                    continue;
                var n = (int)MathF.Ceiling(Vector3.Distance(q, last) / SegmentMax);
                for (var k = 1; k <= n; k++)
                    nodes.Add(Vector3.Lerp(last, q, k / (float)n));
                last = q;
            }
            Link(type, from, to, fromPort, toPort, paint, laid, null, nodes.ToArray());
        }

        /// <summary>A 2 x 2 square of blocks on a Core's +x side (a Smelter's Hearth Blocks, a Foundry's Crucible Blocks), its second row toward own +z.</summary>
        private void Square(VPart core, string block)
        {
            var a = Paint(Onto(core, "+x", block, "-x"), Refining);
            var b = Paint(Onto(a, "+x", block, "-x"), Refining);
            Paint(Onto(a, "+z", block, "-z"), Refining);
            Paint(Onto(b, "+z", block, "-z"), Refining);
        }

        private VPart Paint(VPart p, string colour)
        {
            base.Paint(p, colour);
            return p;
        }

        /// <summary>
        /// The west bay, the refinery: ore is tipped into a bunker inside the west door, chuted into a Smelter (four Hearth Blocks) whose
        /// metal goes to a bunker of its own; that and a stone bunker feed a Foundry (four Crucible Blocks), which fills the steel bunker
        /// at the back. A Materials Bin beside it is the ammunition bin the turrets' feeds come from (brief F: the Foundry makes rounds from
        /// steel alone once it is fed steel). All empty: the depot was stripped of stock, not of plant.
        /// </summary>
        private void LayRefinery()
        {
            var ore = On("Ore Bunker 4 m", -25, 7, Front, "bottom", Stock);
            var smelter = On("Smelter", -25, 15, Run(E), "bottom", Refining);
            Square(smelter, "Hearth Block");
            var metal = On("Ore Bunker 3 m", -14, 13, Front, "bottom", Stock);
            var stone = On("Ore Bunker 3 m", -14, 19, Front, "bottom", Stock);
            var foundry = On("Foundry", -25, 27, Run(E), "bottom", Refining);
            Square(foundry, "Crucible Block");
            var steel = On("Ore Bunker 3 m", -14, 27, Front, "bottom", Stock);
            // Fuel (brief X 2): the Smelter's hydrogen (dirt, 4 to 1) parted off by a Belt Sorter into a Gas Compressor set to Fuel,
            // piped into two Large Fuel Tanks on the depot's fuel (the genset burns from every tank on it), so tipped dirt keeps the
            // lights on. Along the front wall east of the ore door's lane, out of the flatbed's way.
            var hSort = OnNear("Belt Sorter", -17f, 4f, Front, "-y", Stock);
            SetSetting(hSort, SorterIndex(hSort, "hydrogen"));
            var gas = OnNear("Gas Compressor", -14f, 4f, Front, "-y", Refining);
            Config(gas, ("mode", 1)); // (Makes: Fuel)
            var tank = OnNear("Large Fuel Tank", -12f, 3f, Front, "-y", Power);
            OnNear("Large Fuel Tank", -12f, 4f, Front, "-y", Power);
            Route("pipe", gas, "Gas out", tank, "Fill", 1.6f, Power);
            Chute(smelter, "Chute out", hSort, "Chute in", 7.25f);
            Chute(hSort, "Rest out", metal, "Chute in", 7.25f);
            Chute(hSort, "Match out", gas, null, 6.75f);
            // (and into a hydrogen bunker beside it, which tops the compressor up later: with the tanks full and the compressor's bin full,
            // hydrogen held in the sorter would stop the Smelter's metal behind it; the bunker also keeps hydrogen a station buys)
            var hStore = OnNear("Ore Bunker 3 m", -12f, 7f, Front, "bottom", Stock);
            Chute(hSort, "Match out", hStore, "Chute in", 6.5f);
            Chute(hStore, "Chute out", gas, null, 6.25f);
            // Rounds (brief X 3): the Foundry's ammunition parted off the same way into an Ammo Container, which feeds the sentries on the
            // roof (LaySentryFeeds); its steel goes on to the steel bunker.
            var aSort = OnNear("Belt Sorter", -12f, 33f, Front, "-y", Stock);
            SetSetting(aSort, SorterIndex(aSort, "ammo"));
            Ammo = OnNear("Ammo Container", -14f, 33f, Front, "-y", Stock);
            Config(Ammo, ("sizeX", 1.6), ("sizeY", 1.2), ("sizeZ", 1.6), ("atY", 0.85));
            Chute(ore, "Chute out", smelter, "Chute in", 7f);
            Chute(metal, "Chute out", foundry, "Chute in", 7.5f);
            Chute(stone, "Chute out", foundry, "Chute in", 7.75f);
            Chute(foundry, "Chute out", aSort, "Chute in", 7f);
            Chute(aSort, "Rest out", steel, "Chute in", 6.75f);
            Chute(aSort, "Match out", Ammo, "Chute in", 6.5f);
        }

        /// <summary>The index of <paramref name="material"/> in a Belt Sorter's choices (its setting).</summary>
        private static int SorterIndex(VPart sorter, string material) =>
            Array.IndexOf(sorter.Def.SettingLabels, material) is var k and >= 0 ? k : throw new VehicleKitException($"a {sorter.Name} has no choice \"{material}\" (--gen-parts bulk_belt)");

        /// <summary>The refinery's Ammo Container: the Foundry's rounds, fed to the sentries (briefs T and X).</summary>
        private VPart? Ammo;

        /// <summary>The ammunition locker by the east door: an Ammo Container of bulk ammo for the sidearms (played proof P4).</summary>
        private VPart? Locker;

        /// <summary>
        /// The middle bay: a bare Press at the back with a Die Rack of the basic dies beside it, the roller run along the hall, and the floor
        /// bays the line is built in, in build order from the press (step 2 lays each one's ghost machine and its crated pieces): the Extruder
        /// that feeds the press, then the Building Station and the Bake Oven, then the Panel Former's (brief S's list). Each bay is its slab,
        /// painted, with a power terminal at its corner on the depot's circuit.
        /// </summary>
        private void LayPressBay()
        {
            var press = On("Press", -5f, 33f, Front, "-y.0.0", Steel);
            OrdersOnly(press);
            // (a Die Rack holds one kind: a rack a die along the back wall, each chuted into the press, so an order brings its own die)
            for (var k = 0; k < RackDies.Length; k++)
            {
                var r = On("Die Rack", -1f + 2 * k, 35f, Front, "-y.0.0", Steel);
                Store(r, 0, RackDies[k], 1);
                Chute(r, null, press, null, 3.5f + 0.3f * k);
            }
            // The blank stock (Sean, 2026-12-05: a bare Press and a stock of ready blanks; brief X 4): a Piece Rack along the back wall west
            // of the press, its pieces packed in as the site start builds it (the blueprint's "stored", slot -1), chuted into the press, so an
            // order on the press draws its blank from the rack until the Extruder bay is built.
            var rack = OnNear("Piece Rack", -15f, 36f, new Orient(Vector3.UnitY, Vector3.UnitY, Vector3.UnitZ, Vector3.UnitX), "-y.0.0", Steel);
            var stocked = 0;
            foreach (var (piece, count) in Blanks)
            {
                Store(rack, -1, piece, count);
                stocked += count;
            }
            Chute(rack, null, press, null, 3.2f);
            Note($"blank stock: {stocked} pieces of {Blanks.Length} kinds on the Piece Rack by the press");
            // (the run along the hall: Roller Tiles west to east down the bay's middle)
            for (var x = -7; x <= 9; x += 2)
                On("Roller Tile", x, 21, Run(E), "bottom", "#3d7ab8");
            foreach (var (i, j) in Bays)
            {
                base.Paint(_slabs[(i, j)], BayPaint);
                var c = SlabAt(i, j);
                On("Heavy Power Terminal", c.X - 3, c.Z - 3, Front, "bottom", Power);
            }
        }

        /// <summary>
        /// The blanks stocked by the press (brief X 4: a first fence, a gate and the flatbed's spares), steel extrusions as an Extruder cuts
        /// them, each the preset blank of a Pressing.json part: plates for fence and gate panels (Plate Steel 1x2 m), I-beams for posts
        /// (I-Beam 1 m), angles for brackets (L Bracket), rounds for hubs and stub axles (Wheel Hub, Stub Axle), hollows for housings and
        /// fuel tanks (Steel Housing 0.5 m, Fuel Tank).
        /// </summary>
        public static readonly (string Piece, int Count)[] Blanks =
        [
            ("Extrusion plate 100x10x200 steel", 12),
            ("Extrusion i-beam 25x25x100 steel", 10),
            ("Extrusion l-angle 15x15x15 steel", 24),
            ("Extrusion round 30x30x35 steel", 6),
            ("Extrusion hollow 45x45x50 steel", 4),
            ("Extrusion hollow 50x50x50 steel", 2),
        ];

        /// <summary>The basic dies on the rack, the shuttle line's (survival-start/shuttle-line.md): housings, brackets, beams, plates, boards, cables.</summary>
        public static readonly string[] RackDies = ["Housing Die", "Bracket Die", "Beam Die", "Plate Die", "Board Die", "Cable Die"];

        /// <summary>
        /// The floor bays, by slab, in build order: Extruder, Building Station, Bake Oven, Panel Former in the middle bay; the Laser Cutter
        /// in the east bay's middle and the Sawmill in the refinery's back corner (brief X 5: the rest of a shuttle-capable line).
        /// </summary>
        public static readonly (int I, int J)[] Bays = [(3, 3), (4, 3), (4, 1), (3, 1), (6, 2), (1, 4)];

        public const string BayPaint = "#9a8a4e"; // (faded yellow floor paint)


        /// <summary>The east bay: the vehicle bay (the flatbed on its stands, brief V; step 2) and the stores, with the bunk room at the back.</summary>
        private void LayEastBay()
        {
            BunkRoom(17, 29);
            EngineRack();
        }

        /// <summary>Spots for the Depot Shuttle wreck's lift engine modules (Sean's card: 2, 4 or 6; Constructs/PartBuilt.json says how many come off).</summary>
        public const int EngineSpots = 6;

        /// <summary>The bold move: the Smelter's stack, three lifts of concrete chimney out of the roof over the refinery bay, seen from the track.</summary>
        private void LayStack()
        {
            var c = Onto(_roof[(1, 3)], "t0_0", "Concrete Chimney 2.75 m", "b00"); // (the roof slab over the Smelter)
            Paint(c, Cap);
            Finish(c, "concrete");
            for (var k = 1; k < 3; k++)
            {
                c = Paint(Onto(c, "t00", "Concrete Chimney 2.75 m", "b00"), Cap);
                Finish(c, "concrete");
            }
        }

        /// <summary>The weight: a stepped buttress on every plain wall of the ends and the back, at 8 m centres (buildings.md: blank, long walls).</summary>
        private void LayButtresses()
        {
            for (var k = 0; k < _blank.Count; k += 2) // (every other wall: 8 m centres, so 60 m of wall has a rhythm and isn't ribbed)
            {
                var w = _blank[k];
                var b = Paint(Onto(w, "f8_0", "Concrete Buttress 2.75 m", "back0"), Cap);
                Finish(b, "concrete");
            }
        }

        /// <summary>
        /// Four walkers lying dormant in the dark bays (Sean, 2026-12-05: "a few dormant zombies to clear"): one in the refinery
        /// bay between the Smelter and the Foundry, two in the floor bays and one in the east bay's dark end. The site start lays
        /// them prone when a person first comes near; the genset's noise or a step close wakes them.
        /// </summary>
        public static readonly (float X, float Z)[] SleeperAt = [(-19.5f, 22.5f), (-3.5f, 13.5f), (5.5f, 28.5f), (15.5f, 19.5f)];

        private void LaySleepers()
        {
            foreach (var (x, z) in SleeperAt)
                Sleepers.Add((ToRest(V(x, FloorY + 0.05f, z)), "walker"));
        }

        /// <summary>
        /// The engine row (Sean, 2026-12-05: the shuttle wreck's missing lift engines "sitting on a rack back at the warehouse to get the
        /// player introduced to the socket mechanic"): spots along the east wall where the site start lays the Depot Shuttle wreck's own
        /// cut-out lift engine modules (its blueprint's "modules"; ConstructPlans.Apply's keep), each a loose body standing on its plug's
        /// face, train up. The player carries one out (well under the physics gun's 3,000 kg) and fits it in the wreck's empty socket with F.
        /// (A Round Module Stand won't hold one: its closed foot meets the train.) Six spots, the most Sean's card offers.
        /// </summary>
        private void EngineRack()
        {
            var down = FirstTurn(new Orient(Vector3.UnitY, -Vector3.UnitY, Vector3.UnitX, Vector3.UnitX)); // (upside down: the plug's face on the floor)
            for (var k = 0; k < EngineSpots; k++)
                ModuleSpots.Add((ToRest(V(27.5f, FloorY + 0.52f, 19 + 2.5f * k)), down));
        }


        /// <summary>
        /// The bunk room: a free-standing 4 by 8 m concrete room in the east bay's back, door to the front, its own ceiling: an Iron Bed (the
        /// Bunk a body wakes at), a Locker, a strip light on a Bakelite Switch by the door.
        /// </summary>
        private void BunkRoom(float x0, float z0)
        {
            const float x1 = 3.75f, z1 = 7.75f;
            Piece("Concrete Door Corner", x0, z0, 0, E);
            Piece("Concrete Wall Corner", x0 + x1, z0, 0, N);
            Piece("Concrete Wall 4 m", x0 + x1, z0 + 2, 0, N);
            Piece("Concrete Wall Corner", x0 + x1, z0 + z1, 0, W);
            Piece("Concrete Wall Corner", x0, z0 + z1, 0, S);
            Piece("Concrete Wall 4 m", x0, z0 + z1 - 2, 0, S);
            for (var k = 0; k < 2; k++)
            {
                var r = At("Concrete Floor 4x4 m", V(x0, FloorY + Course + 0.125f, z0 + 4 * k), Up);
                base.Paint(r, Cap);
                Finish(r, "concrete");
            }
            Paint(On("Iron Bed", x0 + 3, z0 + 4, Run(N)), Slate); // (along the east wall; a wall-socket bed would sit a centimetre into the slab)
            Paint(On("Locker", x0 + 3, z0 + 7, Run(W)), Green);
        }

        /// <summary>
        /// Power: a Small Genset inside the people's door at the east end, on its fuel tank (full), started by a Key Switch by the door (built
        /// off: the depot is dark until someone starts it). The same switch lights the lamps and wakes the sentries (_genSwitch).
        /// </summary>
        private void LayPower()
        {
            var genset = On("Small Genset", 27f, 14f, Front, "-y", Power);
            var tank = Paint(Onto(genset, "-z", "Fuel Tank", "+z"), Power);
            Paint(Onto(tank, "-z", "Fuel Tank", "+z"), Power);
            Genset = genset;
            // A work lamp on its own battery standing on the genset (brief X 9; the design doc: "the fuelled genset with a small battery
            // lamp on it"): a body of its own, so it is lit before anything runs and lights nothing else.
            ref var gp = ref Live.Parts[genset.Index];
            var top = FromRest(gp.Pos + Rot24.Apply(gp.Rot, new Vector3(0, genset.Def.BoundsMax.Y, 0))).Y;
            var bat = Def("Battery");
            Loose.Add((LampBlueprint, ToRest(V(27f, top + 0.02f - bat.BoundsMin.Y, 14f)), 0));
            // (its run wired to a switch by the door, built off: the genset runs only once someone throws it)
            if (_doorSide != null)
            {
                var sw = Paint(Onto(_doorSide, "k0_5", "Bakelite Switch", "back"), Slate);
                Config(sw, ("startOn", 0));
                Wire(sw, genset);
                _genSwitch = sw;
            }
        }

        private VPart? Genset;

        /// <summary>
        /// The genset's switch by the door. It also lights the hall and the canopy (each mains lamp wired from it) and wakes the roof
        /// sentries (an AND Gate before each gun): played proof P1, the terminals are full batteries, so without it the lamps and guns ran
        /// before anyone started the genset and starting it changed nothing a player sees.
        /// </summary>
        private VPart? _genSwitch;

        /// <summary>A mains lamp lit by the genset's switch (<see cref="_genSwitch"/>): wired after the rest are laid (<see cref="LaySwitched"/>).</summary>
        private VPart SwitchedLamp(VPart lamp)
        {
            _switched.Add(lamp);
            return lamp;
        }

        private readonly List<VPart> _switched = new();

        /// <summary>The upper walls holding a floodlight (a Wireless Receiver goes beside each).</summary>
        private readonly List<VPart> _lampWalls = new();

        /// <summary>The genset switch's wireless channel (none else on the depot).</summary>
        public const int SwitchChannel = 93; // (channels are world-wide: a rare one, so players' radios and fuses on the usual low channels are untouched)

        /// <summary>
        /// The switched parts wired from the genset's switch: a wire reaches 8 m, so each from the nearest part already on it (the switch,
        /// a receiver, a lamp on it: a lamp's output is its light), nearest first.
        /// </summary>
        private void LaySwitched()
        {
            if (_genSwitch == null || _switched.Count == 0)
                return;
            var on = new List<VPart> { _genSwitch };
            // (the floodlights are 8 m apart along the walls and 36 m from row to row, the switch at the east door: a Wireless Sender by the
            // switch and a Wireless Receiver beside each floodlight, the canopy lamps and the sentries' gates wired on from the nearest)
            var tx = Paint(Onto(_doorSide!, "k0_10", "Wireless Sender", "-y"), Slate);
            Config(tx, ("channel", SwitchChannel), ("radius", 70)); // (the hall is 60 m long)
            Wire(_genSwitch, tx);
            foreach (var w in _lampWalls)
            {
                var rx = Paint(Onto(w, "k15_10", "Wireless Receiver", "-y"), Slate);
                Config(rx, ("channel", SwitchChannel));
                on.Add(rx);
            }
            var left = new List<VPart>(_switched);
            Vector3 At(VPart p) => Live.Parts[p.Index].Pos;
            while (left.Count > 0)
            {
                VPart? from = null, to = null;
                var best = float.MaxValue;
                foreach (var t in left)
                    foreach (var f in on)
                        if (Vector3.DistanceSquared(At(f), At(t)) is var d && d < best && ConstructBuild.CanWire(World, C, f.Index, t.Index) == null)
                        {
                            best = d;
                            from = f;
                            to = t;
                        }
                if (from == null || to == null)
                    throw new VehicleKitException($"{left.Count} switched part(s) out of a wire's reach of the genset's circuit, the first a {left[0].Name} at {At(left[0])}");
                Wire(from, to);
                on.Add(to);
                left.Remove(to);
            }
            Note($"genset switch: {_switched.Count} lamps and gates wired lamp to lamp");
        }


        // ---------------------------------------------------------------- lamps, the front and the yard

        /// <summary>
        /// Light: Hall Floodlights high on the middle course's inner faces (every other wall of the front and the back), on the depot's
        /// circuit, so they come on when the genset starts; amber Bulkhead Lights under the canopy outside (the same circuit: the yard is
        /// dark until then too).
        /// </summary>
        private void LayLamps()
        {
            foreach (var w in _upper)
            {
                var lamp = SwitchedLamp(Onto(w, "k8_10", "Hall Floodlight", "back"));
                Config(lamp, ("colour", "#e4f2dc")); // (cold inside, amber outside: buildings.md Brutalism "Light")
                _lampWalls.Add(w); // (a Wireless Receiver beside it: LaySwitched)
            }
        }

        /// <summary>
        /// The front, the depot's one bold move: a concrete canopy 2 m deep the whole length of the vehicle doors (a loading front), on the
        /// ground course's top face sockets, amber lamps under it over each door, the depot's name on a board at the middle door and its
        /// ammunition locker on the wall by the east door.
        /// </summary>
        private void LayFront()
        {
            foreach (var (w, x) in _front)
            {
                foreach (var (sock, dx) in new[] { ("f0_10", 0f), ("f8_10", 2f) })
                {
                    var c = Stand("Concrete Canopy 2 m", V(x + dx, FloorY + 0.125f + 2.5f, Z0 - 0.125f), Up, w, "back0");
                    base.Paint(c, Cap);
                    Finish(c, "concrete");
                    if (GarageAt.Contains(x) && sock == "f8_10")
                        Config(SwitchedLamp(Onto(c, "lamp", "Bulkhead Light", "back")), ("colour", "#ffb347"));
                    if (x == 0 && sock == "f0_10")
                        Text(Paint(Onto(c, "sign", "Sign Board 3 m", "back"), Navy), "SUPPLY DEPOT 7");
                }
                if (x == 24)
                {
                    var crate = Onto(w, "f8_5", "Ammo Crate", "back"); // (hung on the wall at chest height: the apron is under its foot)
                    // Its locker of sidearm rounds beside it (played proof P4: four sleepers take 32 or more of the 45 rounds a person wakes
                    // with): bulk ammo a person takes with F and a reload turns into rounds, 10 a unit (Game.RoundsPerAmmoUnit). A 0.5 x 0.3
                    // x 0.4 m box holds 24 units (Recycling.json binUnitsPerCubicMetre 400): a quarter full is LockerAmmo.
                    Locker = Onto(crate, "right", "Ammo Container", "-x");
                    Config(Locker, ("sizeX", 0.5), ("sizeY", 0.3), ("sizeZ", 0.4), ("atY", 0.4), ("material", "ammo"), ("fill", 100 * LockerAmmo / 24));
                }
            }
            // The people's door on the east end: its own canopy, an amber lamp under it and a name on its front.
            if (_peopleDoor != null)
            {
                var c = Paint(Onto(_peopleDoor, "f0_10", "Concrete Canopy 2 m", "back0"), Cap);
                Finish(c, "concrete");
                Config(SwitchedLamp(Onto(c, "lamp", "Bulkhead Light", "back")), ("colour", "#ffb347"));
                Text(Paint(Onto(c, "sign", "Sign Board 3 m", "back"), Navy), "STAFF ONLY");
            }
        }

        public const string PadPaint = "#6f6b62", PadMark = "#8c7a3e"; // (the pad's slabs a darker concrete, its middle faded yellow paint)

        /// <summary>The yard in front: the apron's row of slabs, and the shuttle pad (3 x 3 slabs, its ring painted, its middle dark) off the middle door.</summary>
        private void LayYard()
        {
            for (var j = -2; j >= -4; j--)
                for (var i = 3; i <= 5; i++)
                    Slab(i, j, i == 4 && j == -3 ? PadMark : PadPaint);
            // Fuel for the shuttle (play finding P10: the wreck hops in with about 500 l and orbit needs 741): a Fluid Hose Reel at two
            // opposite corners of the painted middle, on the depot's fuel pool (the Gas Compressor fills it; a hose leaves the genset 40 l,
            // WorldLinks.HoseFuelReserve). Its 12 m hose
            // reaches the Fluid Hose Inlet on either side of a Depot Shuttle set down on the middle (Constructs/Designs/Depot Shuttle.json).
            foreach (var (x, z) in FuelReelAt)
                OnNear("Fluid Hose Reel", x, z, Front, "-y", Hazard);
            Note($"shuttle pad: {FuelReelAt.Length} Fluid Hose Reels on the depot's fuel");
        }

        /// <summary>The shuttle pad's fuel reels: opposite corners of its painted middle slab (x 0 to 8, z -24 to -16).</summary>
        public static readonly (float X, float Z)[] FuelReelAt = [(1f, -17f), (7f, -23f)];


        // ---------------------------------------------------------------- the cache (brief W step 2)

        /// <summary>The kits crated in each floor bay, in <see cref="Bays"/>' order (Constructs/Kits.json): the machine the bay's paint is for, and its blocks.</summary>
        public static readonly string[] BayKits = ["Extruder kit", "Building Station kit", "Bake Oven kit", "Panel Former kit", "Laser Cutter kit", "Sawmill kit"];

        /// <summary>
        /// The cache (Sean, 2026-12-05: the warehouse is a cache of materials and parts, the pieces to build a line that makes a whole
        /// shuttle): a Kit Crate of each floor bay's machine in its bay (F unpacks it beside the crate; the player builds the machine on
        /// the paint), a Pallet Rack Row along the east bay, the Depot Wall Map on the east wall by the staff door, the Stockpile Pad on its
        /// own slabs in the west yard (Sean's pick, 12-05), and the half-finished Depot Flatbed in the east bay (brief V), its missing parts
        /// beside it.
        /// </summary>
        private void LayCache()
        {
            for (var k = 0; k < Bays.Length; k++)
            {
                var c = SlabAt(Bays[k].I, Bays[k].J);
                var crate = On("Kit Crate 2 m", c.X + 2, c.Z - 3, Front, "-y.0.0");
                Text(crate, BayKits[k]);
            }
            Loose.Add(("Pallet Rack Row", ToRest(V(12.5f, FloorY, 25.5f)), 0));
            if (_blank.Count > 0)
                Onto(_blank[0], "k8_5", "Depot Wall Map", "back"); // (the east end's first plain wall, inside, by the staff door)
            // The stockpile's slabs, two by two off the apron's west end, and the pad on them.
            for (var j = -2; j >= -3; j--)
                for (var i = 0; i <= 1; i++)
                    Slab(i, j, PadPaint);
            Weld("Stockpile Pad", _slabs[(0, -3)], V(-26f, FloorY + 0.204f, -17f), Front, 0, 0, 0); // (medium on the slabs' small sockets: welded, its foot 4 mm over the slab's top)
            PartBuilt.Add(("Depot Flatbed (half-finished)", ToRest(V(18f, FloorY + 0.02f, 12f)), 0)); // (the spot is where its wheels stand: the site start sets its lowest point there)
            // Its charge (brief X 9): a Power Lead Reel on the depot's circuit by the flatbed's spot (10 m of lead to its Power Lead Socket).
            // (on the front wall's inside, the wall west of the east vehicle door, at chest height)
            if (_front.FirstOrDefault(f => f.X == 16) is { Wall: { } reelWall })
                Paint(Onto(reelWall, "k8_5", "Power Lead Reel", "-z"), Power);
            else
                Note("no front wall at x 16 for the Power Lead Reel");
            // The seed parts for the shuttle's Life Support Unit (brief X 6), crated by the engine row, so the repair doesn't wait on a
            // Sawmill and copper (a whole new shuttle still does).
            Text(OnNear("Kit Crate 1 m", 25f, 17f, Front, "-y.0.0"), SeedKit);
            // A Planner Console in the hall by the run (brief X 8): its noise bar shows what the depot's machines draw (#1186).
            OnNear("Planner Console", -5f, 17f, Front, "bottom", Slate);
            // The small drill rig, whole (brief X 1): the drill kit's Rotary Drill Rig standing in the east bay's back, a body of its own
            // that the flatbed's Tow Hitch or the physics gun takes out to the ore.
            LooseOnFloor(RigBlueprint, 24.5f, 33.5f, 0, RigMostKg);
            // First cargo (brief X 7): three sealed crates of depot stock by the east vehicle door, for the shuttle's hold.
            for (var k = 0; k < 3; k++)
                LooseOnFloor(StockBlueprint, 23.5f + 1.2f * k, 4.2f, 0, 0);
        }

        public const string RigBlueprint = "Rotary Drill Rig", RigFile = "Constructs/Blueprints/RotaryDrillRig.json";

        /// <summary>The most a loose body the player moves by hand may weigh: the Survival physics gun's limit (brief X 1).</summary>
        public const float RigMostKg = 3000;

        /// <summary>
        /// A loose body ("loose") standing on the floor at (<paramref name="x"/>, <paramref name="z"/>): its frame's origin set so its lowest
        /// point is 2 cm over the floor, measured by building it once (a blueprint the depot's generator writes is built from its parts' own
        /// bounds: one part). <paramref name="mostKg"/> &gt; 0: refused heavier.
        /// </summary>
        private void LooseOnFloor(string blueprint, float x, float z, int turn, float mostKg)
        {
            float low, kg;
            if (blueprint == StockBlueprint)
            {
                var d = Def("Kit Crate 1 m");
                (low, kg) = (d.BoundsMin.Y, d.Mass);
            }
            else
            {
                var bp = ConstructBuild.ParseBlueprint(System.IO.File.ReadAllText(System.IO.Path.Combine(Root, RigFile)), RigFile);
                var w = new ConstructWorld();
                var b = ConstructBuild.Build(w, bp, Vector3.Zero, Quaternion.Identity, out var why) ?? throw new VehicleKitException($"the {blueprint} doesn't build: {why}");
                (low, kg) = (float.MaxValue, 0f);
                for (var i = 0; i < b.PartCount; i++)
                {
                    var d = b.DefOf(i);
                    kg += d.Mass;
                    var (lo, hi) = TurnedBounds(d, b.Parts[i].Rot);
                    low = MathF.Min(low, b.ToWorld(b.Parts[i].Pos + lo).Y);
                }
                Note($"{blueprint}: {b.PartCount} parts, {kg:0} kg, its lowest point {low:0.00} m under its frame");
            }
            if (mostKg > 0 && kg > mostKg)
                throw new VehicleKitException($"the {blueprint} weighs {kg:0} kg, over the {mostKg:0} kg a person moves by hand");
            Loose.Add((blueprint, ToRest(V(x, FloorY + 0.02f - low, z)), turn));
        }

        // ---------------------------------------------------------------- the sentries (brief T)

        /// <summary>
        /// Rounds each roof sentry's Ammo Crate starts with: the depot's reserve (brief W: about night one alone, thin through night two, dry in
        /// night three). Brief Q2 measured the genset's noise waves: about 175 zombies a day and night, 12 rounds a kill, so 3,500 to 4,500
        /// rounds in all; three full crates (1,200 each, an Ammo Box held only 300) give 3,600.
        /// </summary>
        public const int SentryRounds = 1200;

        public const int SentryRange = 35; // m (the shipped Zombie Sentry's sensor is 25)

        private readonly List<VPart> _guns = new();

        /// <summary>
        /// The sentries' feed (brief X 3; Sean: "they run out and the player must make and load ammunition"): an ammo feed from the
        /// refinery's Ammo Container to each roof gun, up through the roof and along over it. A gun draws on its feed first and on its own
        /// box when the feed is dry (ConstructWeapons.Load), so the starting reserve lasts until the Foundry makes rounds.
        /// </summary>
        private void LaySentryFeeds()
        {
            if (Ammo == null)
                return;
            var over = WallTop + 1.2f; // (over the roof slabs and the lid: laid through the roof, so only its ends are checked)
            foreach (var g in _guns)
                Route("feed", Ammo, "Ammo out", g, null, over, Steel, laid: true);
            Note($"sentry feeds: {_guns.Count} from the Ammo Container");
        }

        /// <summary>
        /// Three zombie sentries on the roof (brief T's: a Mounted MG on a turntable, its Ammo Crate, a Proximity Sensor watching zombies
        /// wired into it through an AND Gate with the genset's switch), at the two front corners over the yard and the middle of the back, so
        /// they sleep until the genset is started; their boxes start with <see cref="SentryRounds"/>, the reserve a gun falls back on when its feed from the
        /// refinery's Ammo Container is dry (<see cref="LaySentryFeeds"/>).
        /// </summary>
        private void LaySentries()
        {
            foreach (var (i, j, gun, eye) in new[] { (0, 0, "t8_8", "t15_15"), (NX, 0, "t8_8", "t0_15"), (NX / 2, NZ, "t8_8", "t0_0") })
            {
                var slab = _roof[(i, j)];
                var fb = Paint(Onto(slab, gun, "Frame Block", "-y"), Steel);
                var tt = Onto(fb, "+y", "Turntable", "base");
                var fb2 = Paint(Onto(tt, "top", "Frame Block", "-y"), Steel);
                var mg = Onto(fb2, "+y", "Mounted MG", "bottom");
                _guns.Add(mg);
                var box = Onto(mg, "back", "Ammo Crate", "front"); // (an Ammo Crate, not a box: SentryRounds)
                Rounds(box, SentryRounds);
                var eyeP = Onto(slab, eye, "Proximity Sensor", "-y");
                Config(eyeP, ("radius", SentryRange), ("mode", 1));
                if (_genSwitch != null)
                {
                    // (asleep until the genset's switch is on: the sensor and a Wireless Receiver on the switch's channel into an AND Gate on the
                    // gun's foot, the gate into the gun)
                    var gate = Onto(fb, "+x", "AND Gate", "-x");
                    var rx = Paint(Onto(gate, "+x", "Wireless Receiver", "-x"), Slate);
                    Config(rx, ("channel", SwitchChannel));
                    Wire(eyeP, gate);
                    Wire(rx, gate);
                    Wire(gate, mg);
                }
                else
                    Wire(eyeP, mg);
            }
        }
    }
}