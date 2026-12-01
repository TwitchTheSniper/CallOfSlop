using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Missiles made inside the works, and a wide press (Sean, 2026-11-30: "Change the layout to make missiles inside the works. Also, add one
/// new press cell with larger pieces so it can make the larger bits for it"). Both stand on the free floor south of the main station's bay
/// (layout z 36 to 80, |x| 14 to 28), flowing north onto the main station's two press pads (layout |x| 12 to 24, z 24 to 36), which the
/// press lanes' rows already end on. Added beside Sean's pieces; none of his move.
/// <list type="bullet">
/// <item><b>The missile cell</b> (east). A missile is a baked ordnance design (AssembledParts): its kit is its sections, each pressed on the
/// Shell die (seekers, fuses, warheads, jets, fins) or the Bell die (motors), and no Die Wall on the works held either, so every oven refused
/// the kit ("nothing on the line ... makes the kit's Solid Motor"). Giving every wall every die (2026-11-30) let the lane presses swap to
/// them and cost the frigate 12 parts at 1800 s, so the cell has presses of its own that never swap: a Shell press and a Bell press (3 x 3
/// beds, as the lanes' Plate press), each fed by its own one-block Extruder, each out run one tile straight onto the cell's pick pad (5 x 4
/// Pad Tiles); a small Building Station (5 x 4 bay, two small rover docks, its own Line Console into its Orders, running the two Extruders);
/// its small Bake Oven (3 x 4, the smallest size class, as the small-parts cell's); and a run from the oven onto the east press pad, where
/// the main station's rovers take the baked missiles for a battery. Steel from the front refinery's last steel silo; copper, concrete,
/// rubber and bronze from the back row's bins, and the east Board press's rack chuted into the Shell press for the seekers' and jets'
/// Circuit Boards. The kit is built and baked there only: no other kit station has a maker of the sections leading to it.</item>
/// <item><b>The wide press cell</b> (west). The Missile Cell Well (2.8 x 4.06 x 2.8 m) is pressed from a 2.8 x 4 m hollow blank, which no
/// Extruder on the works could make (every die bank is one block, 2 m, high) and which no run could carry off a press (one tile, 2.3 m).
/// Here an Extruder's die bank is two blocks across and two high (4 x 4 m), its blank rolls two tiles wide into a press whose bed is 4 x 3
/// blocks (8 m across the line: 3.6 m of daylight), on a Housing Die, and its out run is three tiles wide (6.3 m) onto the west press pad.
/// Its Housing Die makes any of the works' big housings too (the station's Line split shares them over the presses holding that die).</item>
/// </list>
/// </summary>
public sealed partial class ZeroDayWorks2
{
    // The missile cell (layout, east side: x > 0; flow north, toward smaller layout z). The middle x of its bay, pad and oven; each piece's middle z.
    private const int MisMidX = 21, MisPadOnZ = 37, MisOvenZ = 42, MisIntoOvenZ = 47, MisBayZ = 52, MisPressZ = 69, MisPressOutZ = 65, MisExtZ = 78;
    private const int MisOvenW = 3, MisOvenL = 4, MisBayW = 5, MisBayL = 4;

    private static readonly int[] MisPadZ = [57, 59, 61, 63];

    /// <summary>The missile cell's presses: layout x and die, west to east.</summary>
    private static readonly (int X, string Die)[] MisPresses = [(17, "Shell Die"), (25, "Bell Die")];

    /// <summary>The missile cell's rover docks (layout x, z, rot: mouths on the bay's sides) and its Line Console's spot (moved to the control row).</summary>
    private static readonly (int X, int Z, int Rot)[] MisDocks = [(MisMidX - 7, MisBayZ - 3, 3), (MisMidX + 7, MisBayZ - 1, 1)];

    private const int MisConsoleX = 31, MisConsoleZ = 60;

    // The wide press cell (layout, west side: x < 0; flow north). The press's middle (its bed 8 m across, 6 m along), its runs and its Extruder.
    private const int WideX = -20, WidePressZ = 43, WideExtZ = 52;

    private static readonly int[] WideOutX = [-23, -21, -19]; // (the out run: three tiles across, rows z 37 and 39, onto the west press pad)

    private static readonly int[] WideInX = [-21, -19]; // (the run in: two tiles across, under the Extruder's two die columns, rows z 47 and 49)

    private static Vector2 MisStationAt => new(MisMidX, -MisBayZ);

    /// <summary>
    /// The cells' Roller Tiles (site, by whole metre): kept as laid, rolling north, though the out runs pass within a lane press's half width of
    /// its row (the rule that turns a press row's tiles toward the main station would turn them, ZeroDayWorks2.Lay).
    /// </summary>
    private static readonly HashSet<(int, int)> MissileWorksTiles = MissileWorksAdditions().Select(a => System.Text.Json.JsonDocument.Parse(a).RootElement)
        .Where(e => e.TryGetProperty("name", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String && n.GetString() == "Roller Tile")
        .Select(e => ((int)MathF.Round(e.GetProperty("x").GetSingle()), (int)MathF.Round(-e.GetProperty("z").GetSingle()))).ToHashSet();

    private static IEnumerable<string> MissileWorksAdditions()
    {
        string Tile(int x, int z) => $$"""{"t": "part", "name": "Roller Tile", "x": {{x}}, "z": {{z}}, "rot": 2}""";
        // The missile cell.
        foreach (var (x, die) in MisPresses)
        {
            yield return $$"""{"t": "lab", "id": "press", "w": 3, "l": 3, "x": {{x}}, "z": {{MisPressZ}}, "rot": 2, "die": "{{die}}"}""";
            yield return $$"""{"t": "lab", "id": "extruder", "w": 1, "l": 2, "x": {{x}}, "z": {{MisExtZ}}, "rot": 2, "mirror": false}""";
            yield return Tile(x, MisPressZ + 6); // (the run from the Extruder's Run-out Table into the bed)
            yield return Tile(x, MisPressZ + 4);
            yield return Tile(x, MisPressOutZ); // (the bed's out run: one tile, onto the pick pad)
        }
        for (var x = MisMidX - 4; x <= MisMidX + 4; x += 2)
            foreach (var z in MisPadZ)
                yield return $$"""{"t": "part", "name": "Pad Tile", "x": {{x}}, "z": {{z}}, "rot": 0}""";
        yield return $$"""{"t": "lab", "id": "building-station", "w": {{MisBayW}}, "l": {{MisBayL}}, "x": {{MisMidX}}, "z": {{MisBayZ}}, "rot": 2, "mirror": false}""";
        foreach (var (x, z, rot) in MisDocks)
            yield return $$"""{"t": "rover", "kind": "small", "w": 1, "l": 2, "x": {{x}}, "z": {{z}}, "rot": {{rot}}}""";
        yield return $$"""{"t": "lab", "id": "bake-oven", "w": {{MisOvenW}}, "l": {{MisOvenL}}, "x": {{MisMidX}}, "z": {{MisOvenZ}}, "rot": 2, "mirror": false, "coreFar": true}"""; // (its Core at the down-flow end, by the run out, as the small-parts cell's)
        for (var x = MisMidX - MisOvenW + 1; x <= MisMidX + MisOvenW - 1; x += 2)
        {
            yield return Tile(x, MisIntoOvenZ);
            yield return Tile(x, MisPadOnZ); // (onto the east press pad's south edge)
        }
        yield return $$"""{"t": "part", "name": "Line Console", "x": {{MisConsoleX}}, "z": {{MisConsoleZ}}, "rot": 0}""";
        // The wide press cell.
        yield return $$"""{"t": "lab", "id": "press", "w": 4, "l": 3, "x": {{WideX}}, "z": {{WidePressZ}}, "rot": 2, "die": "Housing Die"}""";
        yield return $$"""{"t": "lab", "id": "extruder", "w": 2, "l": 2, "x": {{WideX}}, "z": {{WideExtZ}}, "rot": 2, "mirror": false, "dieHigh": 2}""";
        foreach (var x in WideInX)
        {
            yield return Tile(x, WidePressZ + 6);
            yield return Tile(x, WidePressZ + 4);
        }
        foreach (var x in WideOutX)
        {
            yield return Tile(x, WidePressZ - 4);
            yield return Tile(x, WidePressZ - 6);
        }
    }

    private sealed partial class Script
    {
        /// <summary>Is the Extruder at site <paramref name="at"/> one of the missile cell's or the wide press cell's?</summary>
        private static bool IsMissileWorks(Vector2 at) =>
            MathF.Abs(at.Y + MisExtZ) < 0.5f && MisPresses.Any(p => MathF.Abs(at.X - p.X) < 0.5f) || Vector2.Distance(at, new Vector2(WideX, -WideExtZ)) < 0.5f;

        /// <summary>Is <paramref name="at"/> (site) the missile cell's Building Station?</summary>
        private static bool IsMissileStation(Vector2 at) => Vector2.Distance(at, MisStationAt) < 0.5f;

        /// <summary>The first of the missile cell Extruders' concrete and rubber chutes' height (each next 0.25 m up): over the small-parts cell's (26 m up and on).</summary>
        private const float MisBinHigh = 28f;

        private VPart? MisConsole() => Find("Line Console", new Vector2(MisConsoleX, -MisConsoleZ), 0.5f);

        /// <summary>
        /// The cells' stock: steel by chute from the front refinery's last steel silo (the east cell's) and its third (the wide one's, whose
        /// hollow blanks eat the most); the presses' kits from the back row's bins (copper, concrete, rubber and bronze, as the lane
        /// presses take them), concrete and rubber into the missile cell's Extruders too, and the east Board press's rack into the Shell press (Circuit Boards for seekers, jets and fuses).
        /// </summary>
        private void MissileWorksLinks()
        {
            var high = 19f; // (over the silos' 11.5 m rims and the other works' chutes)
            var misBinHigh = MisBinHigh;
            VPart? Bin(float x) => Find("Materials Bin", P(1, x, 114));
            foreach (var (x, _) in MisPresses)
            {
                if (NearestLab("extruder", new Vector2(x, -MisExtZ), 1.5f) is { } ex)
                {
                    Chute(StockSilos(1)[3], "Chute out", ex, "Chute in", high);
                    high += 0.25f;
                    foreach (var bx in CellBins) // (concrete and rubber from the back row's bins, as the small-parts cell: the frigate's lockers, couches, showers and barbettes carry their pieces, 2026-12-01)
                    {
                        Chute(Bin(bx), null, ex, "Chute in", misBinHigh);
                        misBinHigh += 0.25f;
                    }
                }
                else
                    Note($"missile cell: no Extruder at ({x}, {-MisExtZ})");
            }
            if (NearestLab("extruder", new Vector2(WideX, -WideExtZ), 1.5f) is { } wide)
            {
                Chute(StockSilos(-1)[2], "Chute out", wide, "Chute in", high);
                Chute(StockSilos(-1)[3], "Chute out", wide, "Chute in", high + 0.25f);
                high += 0.5f;
            }
            else
                Note($"wide press cell: no Extruder at ({WideX}, {-WideExtZ})");
            var shell = NearestLab("press", new Vector2(MisPresses[0].X, -MisPressZ), 1.5f);
            var bell = NearestLab("press", new Vector2(MisPresses[1].X, -MisPressZ), 1.5f);
            var low = 18f;
            foreach (var (press, bins) in new[] { (shell, new[] { 26f, 41f, 46f }), (bell, new[] { 41f, 46f, BronzeBin }) })
            {
                if (press == null)
                {
                    Note("missile cell: a press is missing, no kit chutes");
                    _linkMissed++;
                    continue;
                }
                foreach (var b in bins)
                {
                    Chute(Bin(b), null, press, null, low);
                    low += 0.25f;
                }
            }
            if (_lanes.TryGetValue((1, "board"), out var board) && board.Rack is { } rack)
                Chute(rack, null, shell, null, 9f);
            else
            {
                Note("missile cell: no Board press rack on the east side for the Shell press's boards");
                _linkMissed++;
            }
            Note("missile cell: Shell and Bell presses fed steel, copper, concrete, rubber, bronze and the east Board press's boards; wide press cell fed steel from two silos");
        }

        /// <summary>The missile cell's station orders through its own console, which runs the cell's two Extruders (the main station's console runs its presses and oven, as every press and oven).</summary>
        private void MissileOrders(VPart station)
        {
            if (MisConsole() is not { } console)
            {
                Note("missile cell: no Line Console for its station");
                _linkMissed++;
                return;
            }
            Cable(console, station, "Orders", 7.5f);
            var h = 7.75f;
            foreach (var (x, _) in MisPresses)
            {
                Cable(console, NearestLab("extruder", new Vector2(x, -MisExtZ), 1.5f), "Run", h);
                h += 0.1f;
            }
            Note("missile cell: its station orders through its own console, its two Extruders on its line");
        }

        /// <summary>The wide press cell's Extruder's Run, from the main station's console (it feeds a press that console runs).</summary>
        private void WideRuns(VPart console) => Cable(console, NearestLab("extruder", new Vector2(WideX, -WideExtZ), 1.5f), "Run", 8.25f);

        /// <summary>A Die Block stacked on <paramref name="under"/>'s top, turned as it is (a die bank two blocks high: the wide press cell's).</summary>
        private VPart? StackDie(VPart under, Vector2 at)
        {
            for (var sp = 0; sp < 4; sp++)
            {
                if (TurnOf(under, "top", "Die Block", "bottom", sp) != Live.Parts[under.Index].Rot)
                    continue;
                try
                {
                    var p = Onto(under, "top", "Die Block", "bottom", sp);
                    Keep(p, at, Line);
                    return p;
                }
                catch (VehicleKitException ex)
                {
                    Note($"a stacked Die Block at ({at.X}, {at.Y}) not placed: {ex.Message}");
                    _missed++;
                    return null;
                }
            }
            Note($"a stacked Die Block at ({at.X}, {at.Y}): no turn matches the block under it");
            _missed++;
            return null;
        }
    }
}
