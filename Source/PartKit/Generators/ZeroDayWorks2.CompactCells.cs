using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The compact extruder cells (Sean, 2026-11-28: "a new set of assembly cells with a bunch of small extruders"), made a small-parts cell
/// of their own (Sean, 2026-11-29: "its own small part assembler and a bake oven, so small little decorative parts don't have to go through
/// the bigger chains and can instead be made quickly"): Extruders onto a pick pad, a small Building Station with two rovers, its own small
/// Bake Oven, and a run from the oven onto the main station's north pick pad. It stands on the free floor north of the main station's bay
/// (layout |x| up to 8, between the front refinery's silo rows), flowing south. Added beside Sean's pieces; none of his move.
/// <list type="bullet">
/// <item>Three Extruders (the smallest the works lays, a Core and one Die Block) at layout x -5, -1 and 3, z -76, flowing south: each
/// die's Run-out Table ends on one Roller Tile at z -73, and that run ends straight on the cell's pick pad (5 x 4 Pad Tiles, x -6 to 4,
/// z -72 to -64: at least three rows, as two filled with the next kit's pieces ordered ahead and the kit's first piece waited at its run's end;
/// a fourth so it butts the bay, Sean 2026-11-30), wholly past the bay's north end within its width, so it is the cell station's pad (ConstructStationPads).</item>
/// <item>The cell's Building Station: a bay of 5 x 4 Bay Blocks (10 x 8 m, z -64 to -56), its Core on the west side, a small Dock
/// Expansion each side, its mouth on the bay's edge (two rovers: Sean's picture has two arms). Its own Line Console, wired into its Orders and to the three Extruders'
/// Runs, so it orders a kit's pieces from them alone (a station's line is the machines its consoles run).</item>
/// <item>A run of three Roller Tiles at z -55 from the bay into the cell's Bake Oven, a 3 x 4 bed (6 x 8 m, z -54 to -46): the smallest
/// oven on the works, and the smallest oven size class (MakerRoutes.Ovens), so a kit that fits it ranks it first among the ovens
/// alike (ConstructBakeOven.Rank: queue, then bed cells) and the small lines' 10 x 3 ovens keep their bigger kits. A kit whose pieces the
/// cell's Extruders can't make, or that doesn't fit its bay or oven, is refused there (ConstructBakeOven.OrderRefusal) and goes to
/// the other ovens as before.</item>
/// <item>A run of three Roller Tiles at z -45 from the oven's bed onto the main station's north pick pad (9 x 2 Pad Tiles, x -10 to 8,
/// z -44 to -40, where the old cells' runs ended): the baked part rolls onto it (ConstructRollOut.OntoPad) and the main station's
/// rovers fit it.</item>
/// <item>Steel by one chute a cell straight from the front refinery's first steel silo on its side; concrete and rubber by a chute each from the back row's bins on its side (Sean, 2026-11-30: couches, consoles, lockers, crates and RCS kits carry their pieces, and the cell refused them on steel alone). The main station's console runs
/// the oven, as it runs every oven (its baked parts are the main station's orders).</item>
/// </list>
/// The five cells of 2026-11-28 ran onto the main station's pad direct and stood idle for the frigate: the main station fits baked and
/// pressed parts, not bare extrusions.
/// </summary>
public sealed partial class ZeroDayWorks2
{
    /// <summary>The cell's Extruders' die cells' layout x (odd metres, clear of the slabs' edges: nothing is welded freeform), west to east.</summary>
    private static readonly int[] CellX = [-5, -1, 3];

    /// <summary>The cell Extruders' layout z (each die stands 6.75 m up the flow) and their Roller Tiles' (the run's end, butting the cell's pick pad).</summary>
    private const float CellZ = -76, CellTileZ = -73;

    /// <summary>The cell's pick pad: Pad Tiles' layout x (from, to: odd metres) and z.</summary>
    private const int CellPadX0 = -5, CellPadX1 = 3;

    private static readonly int[] CellPadZ = [-71, -69, -67, -65]; // (the last row butts the station's bay, Sean 2026-11-30)

    /// <summary>The cell's station bay, oven bed and the runs between (layout: the middle's x, each one's middle z, cells across and along).</summary>
    private const int CellMidX = -1, BayZ = -60, BayW = 5, BayL = 4, OvenZ = -50, OvenW = 3, OvenL = 4, IntoOvenZ = -55, OntoPadZ = -45;

    /// <summary>The main station's north pick pad (the old cells' pad, past its bay's north end): Pad Tiles' layout x and z.</summary>
    private const int MainPadX0 = -9, MainPadX1 = 7;

    private static readonly int[] MainPadZ = [-41, -43];

    /// <summary>The cell's rover docks (layout x, z, rot: mouth toward the bay) and its Line Console's spot (moved to the control row; links are worked out from here).</summary>
    private static readonly (int X, int Z, int Rot)[] CellDocks = [(-8, -57, 3), (6, -59, 1)]; // (mouths on the bay's sides, x -6 and 4: Sean 2026-11-30)

    private const int CellConsoleX = 9, CellConsoleZ = -64;

    /// <summary>The cell station's middle in site coordinates (x, -z).</summary>
    private static Vector2 CellStationAt => new(CellMidX, -BayZ);

    private static IEnumerable<string> CompactCellAdditions()
    {
        foreach (var x in CellX)
        {
            yield return $$"""{"t": "part", "name": "Roller Tile", "x": {{x}}, "z": {{CellTileZ}}, "rot": 0}""";
            yield return $$"""{"t": "lab", "id": "extruder", "w": 1, "l": 2, "x": {{x}}, "z": {{CellZ}}, "rot": 0, "mirror": false}""";
        }
        for (var x = CellPadX0; x <= CellPadX1; x += 2)
            foreach (var z in CellPadZ)
                yield return $$"""{"t": "part", "name": "Pad Tile", "x": {{x}}, "z": {{z}}, "rot": 0}""";
        yield return $$"""{"t": "lab", "id": "building-station", "w": {{BayW}}, "l": {{BayL}}, "x": {{CellMidX}}, "z": {{BayZ}}, "rot": 0, "mirror": false}""";
        foreach (var (x, z, rot) in CellDocks)
            yield return $$"""{"t": "rover", "kind": "small", "w": 1, "l": 2, "x": {{x}}, "z": {{z}}, "rot": {{rot}}}""";
        yield return $$"""{"t": "lab", "id": "bake-oven", "w": {{OvenW}}, "l": {{OvenL}}, "x": {{CellMidX}}, "z": {{OvenZ}}, "rot": 0, "mirror": false}""";
        for (var x = CellMidX - OvenW + 1; x <= CellMidX + OvenW - 1; x += 2)
        {
            yield return $$"""{"t": "part", "name": "Roller Tile", "x": {{x}}, "z": {{IntoOvenZ}}, "rot": 0}""";
            yield return $$"""{"t": "part", "name": "Roller Tile", "x": {{x}}, "z": {{OntoPadZ}}, "rot": 0}""";
        }
        for (var x = MainPadX0; x <= MainPadX1; x += 2)
            foreach (var z in MainPadZ)
                yield return $$"""{"t": "part", "name": "Pad Tile", "x": {{x}}, "z": {{z}}, "rot": 0}""";
        yield return $$"""{"t": "part", "name": "Line Console", "x": {{CellConsoleX}}, "z": {{CellConsoleZ}}, "rot": 0}""";
    }

    private sealed partial class Script
    {
        /// <summary>Is the Extruder at site <paramref name="at"/> one of the cell's (<see cref="CellX"/>)?</summary>
        private static bool IsCompactCell(Vector2 at) => MathF.Abs(at.Y + CellZ) < 0.5f && CellX.Any(x => MathF.Abs(at.X - x) < 0.5f);

        /// <summary>Is <paramref name="at"/> (site) the cell's Building Station?</summary>
        private static bool IsCellStation(Vector2 at) => Vector2.Distance(at, CellStationAt) < 0.5f;

        private readonly List<VPart> _cells = new(); // (the cells' Extruder Cores, west to east)

        /// <summary>The back row's bins each cell Extruder is chuted from besides its steel (layout |x|): concrete, rubber (couches, consoles, lockers, crates and RCS kits carry their pieces).</summary>
        private static readonly float[] CellBins = [41, 46];

        /// <summary>The first of those chutes' height (each next 0.25 m up): over the kit lines' chutes from the same bins (21 m up, ZeroDayWorks2.NoAssembler.cs).</summary>
        private const float CellBinHigh = 26f;

        /// <summary>The cells' steel (before <see cref="Orders"/>, which wires them to the cell's console).</summary>
        private void CompactCells()
        {
            var high = 14.75f;
            var binHigh = CellBinHigh;
            foreach (var x in CellX)
            {
                if (NearestLab("extruder", new Vector2(x, -CellZ), 1) is not { } core)
                {
                    Note($"small-parts cell: no Extruder at ({x}, {-CellZ:0})");
                    _linkMissed++;
                    continue;
                }
                _cells.Add(core);
                Chute(StockSilos(x < 0 ? -1 : 1)[1], "Chute out", core, "Chute in", high); // (over the silo's 11.5 m rim)
                high += 0.25f;
                foreach (var bx in CellBins) // (rubber and concrete from the back row's bins on its side: Sean, 2026-11-30)
                {
                    Chute(Find("Materials Bin", P(x < 0 ? -1 : 1, bx, 114)), null, core, "Chute in", binHigh);
                    binHigh += 0.25f;
                }
                if (Find("Roller Tile", new Vector2(x, -CellTileZ), 0.5f) is { } tile && !Butts(tile, "Pad Tile"))
                    Note($"small-parts cell: the Roller Tile at ({x}, {-CellTileZ:0}) is welded to no Pad Tile: its run won't end on the pad");
            }
            Note($"small-parts cell: {_cells.Count} Extruders at layout z {CellZ:0}, x {string.Join(", ", CellX)}, on steel, concrete and rubber, each run onto the cell's pick pad at x {CellPadX0 - 1} to {CellPadX1 + 1}, z {CellPadZ[0] - 1} to {CellPadZ[^1] + 1}");
        }

        /// <summary>Is <paramref name="p"/> welded to a part named <paramref name="name"/>?</summary>
        private bool Butts(VPart p, string name)
        {
            for (var e = Live.FirstLink(p.Index); e >= 0; e = Live.NextLink(e))
                if (Live.DefOf(Live.OtherEnd(e)).Name == name)
                    return true;
            return false;
        }

        /// <summary>The cell's own Line Console (the layout's at <see cref="CellConsoleX"/>, <see cref="CellConsoleZ"/>), or null.</summary>
        private VPart? CellConsole() => Find("Line Console", new Vector2(CellConsoleX, -CellConsoleZ), 0.5f);

        /// <summary>
        /// The cell station's orders: its own console into its Orders, run to the cell's Extruders only (its line), its jobs shared over
        /// them. The main station's console runs the cell's oven with every other oven (<see cref="Orders"/>).
        /// </summary>
        private void CellOrders(VPart station)
        {
            if (CellConsole() is not { } console)
            {
                Note("small-parts cell: no Line Console for its station");
                _linkMissed++;
                return;
            }
            Cable(console, station, "Orders", 7.5f);
            Config(station, ("lineSplit", "Share"));
            var h = 7.75f; // (a cable's drop onto its Run is one segment: at most 8 m)
            foreach (var core in _cells)
            {
                Cable(console, core, "Run", h);
                h += 0.1f;
            }
            Note($"small-parts cell: its station orders through its own console, {_cells.Count} Extruders on its line");
        }
    }
}
