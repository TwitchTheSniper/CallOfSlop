using System.Numerics;
using System.Text.Json;
using CallOfSlop.VehicleKit;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The press lanes (Sean, 2026-11-29: "I want some layout moves. I think the current layout's bad", then "Yes, third press keeps a
/// lane"). Each side's press row was one line: both blank Extruders and the electronics Extruder fed one block of turntables, and every
/// piece rolled through the Housing press, the Plate press and the Ring press in turn to the main station's pad, so a board the Housing
/// press waited for queued behind the blanks it held up. Most of the frigate's pressed parts are one press of one blank
/// (/mnt/project-files/works2/press-stages.md), so each Extruder now has a lane of its own, and no blank passes through another press's bed:
/// <list type="bullet">
/// <item><b>Two lane presses</b> south of the pad's row: each blank Extruder (moved 9 m south, its bin and console with it) rolls into
/// its own press, the Plate press (3 columns) from the outer one and the Housing press (4 columns, 3.6 m daylight for a Drive Core M)
/// from the inner one, and each press's out run meets a Turntable Tile on one row to the 12 m pad by the main station. Each has a die
/// arm (a Line Arm and a Die Wall), so either makes any one-press part, its Buttons and Switches too (laminate blanks: both Extruders
/// are chuted from the laminate bin), and the bulk kits (copper, rubber, bronze, concrete) are chuted into both.</item>
/// <item><b>Two kit presses</b> north of it, on the electronics Extruder's row (made longer): the Board press (its arm swaps its die for
/// Circuit Boards, Bearings and Copper Coils) and the Servo press (an Actuator Die: Servo Motors, from Copper Coils). Each puts what it
/// makes into a Piece Rack beside it (its Piece out conveyor), and each rack is chuted into the lane presses, as Sean's Parts Shelf
/// would be: a lane press's Housing order takes its boards, its Motor Hinge its Servo and its Turret Ring its Bearing from the racks
/// (the Board press's rack into the Servo press too, for its coils). Nothing a kit press makes reaches the station's pad.</item>
/// </list>
/// Lane presses' Cores stand up the flow from their beds' inner corner, so a lid's swing strip lies over the next bed (a bed and a Core
/// stand under the strip's 2 m floor: ConstructPress.SwingCheck); the kit presses' Cores stand down the flow, their racks beside them.
/// </summary>
public sealed partial class ZeroDayWorks2
{
    // Layout |x| of the lanes; the lane presses' middle (layout z), the kit presses' (layout z), the rows (layout z).
    private const float LaneOuter = 61, LaneInner = 53;
    private const float LaneExtZ = 48, LaneBinZ = 53; // (the blank Extruders and their bins and consoles: 9 m south of where they stood)
    private const float LanePressZ = 39, LaneRowZ = 31; // (beds on layout z 37 to 41; in-tiles 43 and 45; out-tiles 33 and 35; the row 31, into the pad at |x| 23)
    private const float KitPressZ = 24, KitRowZ = ElecRowZ; // (beds on layout z 22 to 26; the electronics row, 18)

    /// <summary>The kit presses' lanes, layout |x| by side: the Board press's and the Servo press's (west the Board press inner, east outer, so its arm stands clear of the other's lid).</summary>
    private static float BoardLane(int s) => s < 0 ? 32 : 56;

    private static float ServoLane(int s) => s < 0 ? 48 : 40;

    // The kit station's south pick pad's corner tile nearest the kit presses (layout |x|, z), and how high the racks' runs to it go over the press row (m).
    private const float KitPadX = 73, KitPadZ = 25, KitRunHigh = 8f;

    /// <summary>Was this layout item one of the old press row's (its presses, turntables, tiles and Die Racks)? The lanes replace them.</summary>
    private static bool LaneRetired(JsonElement e)
    {
        float ax = MathF.Abs(Script.NumOf(e, "x")), z = Script.NumOf(e, "z");
        var name = Script.StrOf(e, "name");
        return Script.StrOf(e, "id") == "press" && z is > 29 and < 31 && ax is 39 or 47
               || name == "Roller Tile" && ax is >= 25 and <= 56 && z is >= 27 and <= 37
               || name == "Die Rack" && z is > 23 and < 25 && ax is 39 or 47;
    }

    /// <summary>The inner blank Extruder (Sean's, layout |x| 53, z 39), its Materials Bin and its Line Console: moved south with the lanes.</summary>
    private static JsonElement LaneMoved(JsonElement e)
    {
        float ax = MathF.Abs(Script.NumOf(e, "x")), z = Script.NumOf(e, "z");
        var name = Script.StrOf(e, "name");
        float? to = Script.StrOf(e, "id") == "extruder" && ax == LaneInner && z == 39 ? LaneExtZ
            : name == "Materials Bin" && ax == LaneInner && z == 44 ? LaneBinZ
            : name == "Line Console" && ax is 49 or 57 && z == 44 ? LaneBinZ : null;
        if (to is not { } nz)
            return e;
        var node = System.Text.Json.Nodes.JsonNode.Parse(e.GetRawText())!.AsObject();
        node["z"] = nz;
        return JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();
    }

    /// <summary>The lanes' presses, tiles and turntables, as layout items (lab x, z; rot 2 flows north on the site, 0 south, 1 -x, 3 +x).</summary>
    private static IEnumerable<string> PressLaneAdditions() => new[] { 1, -1 }.SelectMany(s =>
    {
        var inward = s > 0 ? 1 : 3; // (toward the main station)
        string Tile(float x, float z, int rot, bool swivel = false) => $$"""{"t": "part", "name": "Roller Tile", "x": {{s * x}}, "z": {{z}}, "rot": {{rot}}{{(swivel ? ", \"swivel\": true" : "")}}}""";
        var l = new List<string>
        {
            $$"""{"t": "lab", "id": "press", "w": 3, "l": 3, "x": {{s * LaneOuter}}, "z": {{LanePressZ}}, "rot": 2, "die": "Plate Die"}""",
            $$"""{"t": "lab", "id": "press", "w": 4, "l": 3, "x": {{s * LaneInner}}, "z": {{LanePressZ}}, "rot": 2, "die": "Housing Die"}""",
            $$"""{"t": "lab", "id": "press", "w": 3, "l": 3, "x": {{s * BoardLane(s)}}, "z": {{KitPressZ}}, "rot": 0, "coreDown": true, "die": "Board Die"}""",
            $$"""{"t": "lab", "id": "press", "w": 3, "l": 3, "x": {{s * ServoLane(s)}}, "z": {{KitPressZ}}, "rot": 0, "coreDown": true, "die": "Actuator Die"}""",
        };
        foreach (var x in new[] { LaneOuter, LaneInner })
        {
            l.Add(Tile(x, LanePressZ + 6, 2)); // (the run from the Extruder's Run-out Table into the bed: two tiles, the Core clear of the table's end)
            l.Add(Tile(x, LanePressZ + 4, 2));
            l.Add(Tile(x, LanePressZ - 4, 2)); // (the bed's out run, into the row's turntable: two tiles, so it holds a 5.65 m Leg Pod Housing XL whole)
            l.Add(Tile(x, LanePressZ - 6, 2));
        }
        l.Add(Tile(LaneOuter, LaneRowZ, inward, swivel: true));
        for (var x = LaneOuter - 2; x > LaneInner; x -= 2)
            l.Add(Tile(x, LaneRowZ, inward));
        l.Add(Tile(LaneInner, LaneRowZ, inward, swivel: true));
        for (var x = LaneInner - 2; x >= 25; x -= 2)
            l.Add(Tile(x, LaneRowZ, inward)); // (ends on the pad's Pad Tiles at |x| 23)
        // The electronics row on to the kit presses: it ran to |x| 58; a turntable over each kit lane, the inner one its end.
        var (far, near) = (MathF.Max(BoardLane(s), ServoLane(s)), MathF.Min(BoardLane(s), ServoLane(s)));
        for (var x = ElecX - 10; x > far; x -= 2)
            l.Add(Tile(x, KitRowZ, inward));
        l.Add(Tile(far, KitRowZ, inward, swivel: true));
        for (var x = far - 2; x > near; x -= 2)
            l.Add(Tile(x, KitRowZ, inward));
        l.Add(Tile(near, KitRowZ, inward, swivel: true));
        foreach (var x in new[] { far, near })
            l.Add(Tile(x, KitRowZ + 2, 0)); // (into the kit press's bed, south)
        return l;
    });

    private sealed partial class Script
    {
        public static string StrOf(JsonElement e, string k) => Str(e, k);
        public static float NumOf(JsonElement e, string k) => Num(e, k);

        private readonly Dictionary<(int Side, string Lane), (VPart Core, VPart? Rack)> _lanes = new();

        private VPart? LanePress(int s, float laneX, float z) => NearestLab("press", P(s, laneX, -z), 1);

        /// <summary>
        /// After the lab machines: each kit press's Piece Rack beside its Core (its Piece in by the Core's Piece out) and the die arms, a Line Arm
        /// and a Die Wall each, the arm within reach of its press's die slot and the wall, clear of the lids' swing strips.
        /// </summary>
        private void PressLaneParts()
        {
            foreach (var s in new[] { 1, -1 })
            {
                foreach (var (name, x) in new[] { ("board", BoardLane(s)), ("servo", ServoLane(s)) })
                {
                    if (LanePress(s, x, KitPressZ) is not { } core)
                    {
                        Note($"press lanes: no {name} press at ({s * x}, {-KitPressZ})");
                        continue;
                    }
                    // (the rack's own z toward the site's -x, as the Core's Piece out faces on both sides; its Piece in 0.9 m past the port)
                    var rack = Piece("Piece Rack", new Vector2(s * x, -KitPressZ - 5), Facing(new Vector2(-1, 0)), Stock, "-y.0.0");
                    if (rack == null)
                        Note($"press lanes: the {name} press's Piece Rack NOT placed");
                    _lanes[(s, name)] = (core, rack);
                }
                foreach (var (name, x) in new[] { ("plate", LaneOuter), ("housing", LaneInner) })
                    if (LanePress(s, x, LanePressZ) is { } core)
                        _lanes[(s, name)] = (core, null);
                // The die arms (layout |x|, z): west the gap arm serves the Plate press and the inner one the Housing press; east the Core
                // of each stands at its outer column, so the gap arm serves the Housing press and an outer one the Plate press.
                // The Servo press has one too, in the gap between the kit presses (Sean, 2026-12-01: each side's Servo press stood idle all run
                // with only its Actuator Die while the Board press beside it piled with Circuit Boards, Bearings and Coils; now either kit press
                // takes either's work, and the planner shares it by queue: ConstructCrafting.PressLoad).
                var arms = s < 0
                    ? new[] { (58f, 47f), (47.5f, 46f), (BoardLane(s) - 5.5f, 25.5f), (ServoLane(s) - 5.5f, 25.5f) }
                    : new[] { (58f, 47f), (66f, 46.5f), (BoardLane(s) + 5, 25.5f), (ServoLane(s) + 5, 25.5f) };
                foreach (var (ax, az) in arms)
                {
                    var at = P(s, ax, -az);
                    var wallAt = at + new Vector2(0, az < 30 ? 4 : -4); // (the wall beyond the arm, away from the press)
                    var d = Def("Die Wall");
                    var mid = (d.BoundsMin + d.BoundsMax) * 0.5f;
                    var w = Piece("Die Wall", wallAt, Facing(new Vector2(0, 1)), Steel, "-y.0.0", new Vector2(mid.X, mid.Z));
                    var arm = KitArm("Line Arm", at, az < 30 ? new Vector2(-1, 0) : new Vector2(0, 1)); // (facing its press's Core)
                    Note($"press lanes: a Line Arm at ({at.X:0.0}, {at.Y:0.0}){(arm == null ? " NOT placed" : "")}, a Die Wall at ({wallAt.X:0.0}, {wallAt.Y:0.0}){(w == null ? " NOT placed" : "")}");
                }
            }
        }

        /// <summary>
        /// The lanes' links on side <paramref name="s"/>: the electronics Extruder's stock (laminate, copper, bronze, steel from the back row's
        /// bins), laminate into the blank Extruders, the bulk kits into the lane presses and copper into the Board press, the kit presses'
        /// Piece out conveyors into their racks and the racks' chutes into the presses that draw on them.
        /// </summary>
        private void PressLaneLinks(float s, ref float high)
        {
            var side = (int)s;
            VPart? Bin(float x) => Find("Materials Bin", P(s, x, 114));
            var elec = NearestLab("extruder", P(s, ElecX, -ElecZ), 12);
            foreach (var from in new[] { LamBin, 26f, BronzeBin, 36f }) // (laminate, copper and bronze for boards, coils and bearings; steel, from the reserve bin, for the servos' blanks)
            {
                Chute(Bin(from), null, elec, "Chute in", high);
                high += 0.5f;
            }
            foreach (var x in new[] { LaneOuter, LaneInner })
                if (NearestLab("extruder", P(s, x + (x == LaneOuter ? 1 : 0), -LaneExtZ), 3) is { } ex)
                {
                    Chute(Bin(LamBin), null, ex, "Chute in", high); // (laminate plates for Buttons and Switches)
                    high += 0.5f;
                }
                else
                    Note($"press lanes: no blank Extruder at ({s * x}, {-LaneExtZ})");
            if (!_lanes.TryGetValue((side, "plate"), out var plate) || !_lanes.TryGetValue((side, "housing"), out var housing)
                || !_lanes.TryGetValue((side, "board"), out var board) || !_lanes.TryGetValue((side, "servo"), out var servo))
            {
                Note($"press lanes on side {s}: a press is missing, no kit links");
                _linkMissed++;
                return;
            }
            foreach (var press in new[] { plate.Core, housing.Core })
                foreach (var from in new[] { 26f, 46f, BronzeBin, 41f }) // (copper, rubber, bronze, concrete: the one-press parts' bay-2 kits)
                {
                    Chute(Bin(from), null, press, null, high);
                    high += 0.5f;
                }
            foreach (var kit in new[] { board.Core, servo.Core }) // (the Servo press's too, since its die arm lets it take the Board press's work, 2026-12-01)
                foreach (var from in new[] { 26f, 46f }) // (the Board press's copper for boards, and rubber for a Wiring Loom's sheath: with none chuted a Loom order headed its queue for good, 2026-12-01)
                {
                    Chute(Bin(from), null, kit, null, high);
                    high += 0.5f;
                }
            var low = 4f;
            foreach (var (k, r) in new[] { (board.Core, board.Rack), (servo.Core, servo.Rack) })
            {
                if (r == null)
                {
                    _linkMissed++;
                    continue;
                }
                try
                {
                    Link("conveyor", k, r, "Piece out", "Piece in", Line, false); // (straight: the rack's Piece in a metre past the port)
                    _links++;
                }
                catch (VehicleKitException e)
                {
                    Note($"press lanes: the conveyor into the {k.Name}'s rack not laid: {e.Message}");
                    _linkMissed++;
                }
            }
            KitStationRuns(side, board.Rack, servo.Rack);
            foreach (var (r, to) in new[] { (board.Rack, plate.Core), (board.Rack, housing.Core), (board.Rack, servo.Core), (servo.Rack, plate.Core), (servo.Rack, housing.Core) })
            {
                Chute(r, null, to, null, low);
                low += 0.5f;
            }
            Note($"press lanes on side {s}: the kit presses' racks chuted into the lane presses, the bulk kits into both, the electronics Extruder fed laminate, copper, bronze and steel");
        }

        /// <summary>
        /// The kit presses' racks to the side's kit station (Sean, 2026-11-29: "Kit-press racks run to side stations"): a conveyor from each
        /// rack, up over the press row and along it, down onto the near corner tile of the kit station's south pick pad (layout |x| 73, z -25),
        /// so the Bearings, Circuit Boards and Servo Motors the doors', hatches' and lockers' kits take reach the station that builds them
        /// (BakeKits' ComponentReaches: a maker on the station's network that leads to it).
        /// </summary>
        private void KitStationRuns(int s, VPart? boardRack, VPart? servoRack)
        {
            var tile = Find("Roller Tile", P(s, KitPadX, -KitPadZ), 0.6f) ?? Find("Pad Tile", P(s, KitPadX, -KitPadZ), 0.6f); // (a big station's lay-by tiles are laid as Pad Tiles)
            if (tile == null || !tile.Def.IsLayDownPad)
            {
                Note($"press lanes: no pick pad tile at ({s * KitPadX}, {-KitPadZ}) for the kit presses' runs");
                _linkMissed++;
                return;
            }
            // (the tile's side ports, the one facing the kit presses first: the pad is turned, so its own x isn't the site's; a port a run already
            // takes refuses, and the next is tried)
            var toward = new Vector3(-s, 0, 0);
            var ports = tile.Def.NamedPorts.Where(np => np.Type == RouteType.Conveyor && np.Name.StartsWith("Piece in", StringComparison.Ordinal))
                .OrderByDescending(np => Vector3.Dot(PortOf(tile, np.Name).Face, toward)).Select(np => np.Name).ToList();
            var h = KitRunHigh;
            foreach (var r in new[] { boardRack, servoRack })
            {
                if (r == null)
                {
                    _linkMissed++;
                    continue;
                }
                string? why = null;
                var laid = false;
                foreach (var port in ports)
                {
                    try
                    {
                        var (a, fa) = PortOf(r, "Piece out");
                        var a1 = a + fa * 1.0f; // (a metre on from the rack's end)
                        var (b, fb) = PortOf(tile, port);
                        var b1 = b + fb * 1.0f; // (a metre out from the tile's side, level with its port)
                        Link("conveyor", r, tile, "Piece out", port, Line, true, null,
                            Cut(a, a1, V(a1.X, h, a1.Z), V(a1.X, h, b1.Z), V(b1.X, h, b1.Z), b1));
                        _links++;
                        h += 0.75f;
                        ports.Remove(port);
                        laid = true;
                        break;
                    }
                    catch (VehicleKitException ex)
                    {
                        why = ex.Message;
                    }
                }
                if (!laid)
                {
                    Note($"press lanes: the run from the {r.Name} to the kit station's pad not laid: {why}");
                    _linkMissed++;
                }
            }
            Note($"press lanes on side {s}: the kit presses' racks run to the kit station's pick pad");
        }

        /// <summary>The electronics Extruders' Runs, from the main station's console (they feed the kit presses, which it runs).</summary>
        private void PressLaneRuns(VPart console)
        {
            foreach (var l in _labs.Where(l => l.Id == "extruder" && IsElectronics(l.At)))
                Cable(console, l.Core, "Run", 8.5f);
        }
    }
}
