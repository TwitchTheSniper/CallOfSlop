using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The gun press cell (2026-12-01; Sean: the Weapon Designer's guns "built out of pieces", and the factory layout open to change): the
/// Weapon Designer's modular guns (WeaponDesignKit.cs) are a receiver pressed on the Receiver die at a bore, a barrel pressed on the Barrel
/// die at a length, and a turret ring pressed on the Actuator die at a size, and no Works II press held any of those three dies where its
/// out run reached a pick pad (the Servo kit presses' Actuator Die feeds their racks, and the lane presses can't swap to them). The cell
/// stands on the free floor south of the main station's bay (layout x -14 to 10, z 41 to 64, between the wide press cell to the west and
/// the missile cell to the east), flowing north onto a new pick pad at the bay's south end, which the main station's rovers pick from (a
/// pad past a bay's end within its width is that station's, as the north pad is). None of the other pieces move.
/// <list type="bullet">
/// <item><b>The Receiver press</b> (west, 3 x 3 bed, 1.6 m of daylight: the die's whole 15 to 120 cm across) and <b>the Barrel press</b>
/// (middle, 3 x 3: 10 to 120 cm across), each fed by a one-block Extruder (2 m die) with a two-tile run in, each out run two tiles onto
/// the pad (a 16-calibre 20 cm barrel is 3.2 m). The Receiver die also presses the designer's default kit pieces (the Autocannon Drive,
/// Box Magazine, Twin Splitter, Gun Muzzle Brake and Gun Scope, PressParts.ToPress.cs GunKitPatterns), so an assembled gun needs no Assembler.</item>
/// <item><b>The Ring press</b> (east, a 4 x 3 bed, 3.6 m of daylight, as the wide press cell's): an Actuator Die, so a sized Turret Ring up
/// to 2.4 m (four fifths of a 3 m plug) and the S, M and L rings, its Bearings (bay 2) chuted from the west Board press's rack. Its
/// Extruder's die bank is two blocks across and two high (a 2.4 m solid blank), its run in two tiles wide and its out run three.</item>
/// </list>
/// The presses never swap their dies (no die arm stands by them), so they hold the frigate's lane presses to nothing. The main station's
/// console runs the three presses (it runs every press and oven) and their Extruders (<see cref="Script.GunRuns"/>). Steel by chute from
/// the front refinery's steel silos, 30 m up (over the missile cell's and small-parts cell's bin runs, 26 to 28 m).
/// </summary>
public sealed partial class ZeroDayWorks2
{
    /// <summary>The cell's presses (layout x, bed blocks across, die), west to east; their beds' middle z, the Extruders' z.</summary>
    private static readonly (int X, int W, string Die)[] GunPresses = [(-11, 3, "Receiver Die"), (-3, 3, "Barrel Die"), (6, 4, "Actuator Die")];

    private const int GunPressZ = 51, GunExtZ = 60;

    /// <summary>The main station's south pick pad: Pad Tiles' layout x (odd metres, within the bay's 24 m width) and z (past the bay's end at 40).</summary>
    private const int GunPadX0 = -11, GunPadX1 = 11;

    private static readonly int[] GunPadZ = [41, 43];

    /// <summary>A press's run in and out, layout x: one tile under a one-block die, two under a wide one; the out run three tiles across on a wide bed (as the wide press cell's).</summary>
    private static int[] GunInX((int X, int W, string Die) p) => p.W > 3 ? [p.X - 1, p.X + 1] : [p.X];

    private static int[] GunOutX((int X, int W, string Die) p) => p.W > 3 ? [p.X - 3, p.X - 1, p.X + 1] : [p.X];

    /// <summary>The cell's Roller and Pad Tiles (site, by whole metre): laid as they are, never turned by the press-row rule (ZeroDayWorks2.Lay).</summary>
    private static readonly HashSet<(int, int)> GunPressTiles = GunPressAdditions().Select(a => System.Text.Json.JsonDocument.Parse(a).RootElement)
        .Where(e => e.TryGetProperty("name", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String && n.GetString() is "Roller Tile" or "Pad Tile")
        .Select(e => ((int)MathF.Round(e.GetProperty("x").GetSingle()), (int)MathF.Round(-e.GetProperty("z").GetSingle()))).ToHashSet();

    private static IEnumerable<string> GunPressAdditions()
    {
        string Tile(int x, int z) => $$"""{"t": "part", "name": "Roller Tile", "x": {{x}}, "z": {{z}}, "rot": 2}""";
        foreach (var p in GunPresses)
        {
            var wide = p.W > 3;
            yield return $$"""{"t": "lab", "id": "press", "w": {{p.W}}, "l": 3, "x": {{p.X}}, "z": {{GunPressZ}}, "rot": 2, "die": "{{p.Die}}"}""";
            yield return wide
                ? $$"""{"t": "lab", "id": "extruder", "w": 2, "l": 2, "x": {{p.X}}, "z": {{GunExtZ}}, "rot": 2, "mirror": false, "dieHigh": 2}"""
                : $$"""{"t": "lab", "id": "extruder", "w": 1, "l": 2, "x": {{p.X}}, "z": {{GunExtZ}}, "rot": 2, "mirror": false}""";
            foreach (var x in GunInX(p))
            {
                yield return Tile(x, GunPressZ + 6); // (the run from the Extruder's Run-out Table into the bed)
                yield return Tile(x, GunPressZ + 4);
            }
            foreach (var x in GunOutX(p))
            {
                yield return Tile(x, GunPressZ - 4); // (the bed's out run, onto the pad's south edge)
                yield return Tile(x, GunPressZ - 6);
            }
        }
        for (var x = GunPadX0; x <= GunPadX1; x += 2)
            foreach (var z in GunPadZ)
                yield return $$"""{"t": "part", "name": "Pad Tile", "x": {{x}}, "z": {{z}}, "rot": 0}""";
    }

    private sealed partial class Script
    {
        /// <summary>Is the Extruder at site <paramref name="at"/> one of the gun press cell's?</summary>
        private static bool IsGunPress(Vector2 at) => MathF.Abs(at.Y + GunExtZ) < 0.5f && GunPresses.Any(p => MathF.Abs(at.X - p.X) < 0.5f);

        /// <summary>Is this layout item one of the gun press cell's (its tiles, pad, presses and Extruders)?</summary>
        private static bool IsGunCellItem(System.Text.Json.JsonElement e) =>
            Str(e, "t") == "part" && Str(e, "name") is "Roller Tile" or "Pad Tile" && GunPressTiles.Contains(Round(new Vector2(Num(e, "x"), -Num(e, "z"))))
            || Str(e, "t") == "lab" && Str(e, "id") is "press" or "extruder" && Num(e, "z") is GunPressZ or GunExtZ && GunPresses.Any(p => p.X == Num(e, "x"));

        /// <summary>
        /// The cell's pieces, laid after every other piece of the works (its tiles, then its presses and Extruders), so every part laid
        /// before it keeps the index it had without the cell (the works' machines, lifters and stations take turns in part order).
        /// </summary>
        private void LayGunCell(List<System.Text.Json.JsonElement> items)
        {
            foreach (var it in items.Where(i => Str(i, "t") == "part" && IsGunCellItem(i)))
                PartItem(it, items);
            foreach (var it in items.Where(i => Str(i, "t") == "lab" && IsGunCellItem(i)))
                LabItem(it);
        }

        /// <summary>The cell's stock: steel to each Extruder from a steel silo (30 m up), and the west Board press's rack into the Ring press (its rings' Bearings).</summary>
        private void GunPressLinks()
        {
            var high = 30f;
            var silos = new[] { StockSilos(-1)[1], StockSilos(1)[2], StockSilos(1)[1] }; // (one silo each; the ring's big solid blanks from a silo the lines share least)
            for (var k = 0; k < GunPresses.Length; k++)
            {
                var p = GunPresses[k];
                if (NearestLab("extruder", new Vector2(p.X, -GunExtZ), 1.5f) is not { } ex)
                {
                    Note($"gun press cell: no Extruder at ({p.X}, {-GunExtZ})");
                    _linkMissed++;
                    continue;
                }
                Chute(silos[k], "Chute out", ex, "Chute in", high);
                high += 0.25f;
            }
            var ring = NearestLab("press", new Vector2(GunPresses[^1].X, -GunPressZ), 1.5f);
            if (_lanes.TryGetValue((-1, "board"), out var board) && board.Rack is { } rack && ring != null)
                Chute(rack, null, ring, null, 9.5f);
            else
            {
                Note("gun press cell: no Board press rack on the west side (or no Ring press) for the rings' Bearings");
                _linkMissed++;
            }
            Note($"gun press cell: {string.Join(", ", GunPresses.Select(p => $"a {p.Die} press at layout x {p.X}"))}, z {GunPressZ}, each fed steel by its own Extruder, out onto the main station's south pick pad (x {GunPadX0 - 1} to {GunPadX1 + 1}, z {GunPadZ[0] - 1} to {GunPadZ[^1] + 1})");
        }

        /// <summary>The cell's Extruders' Runs, from the main station's console (it runs the presses they feed).</summary>
        private void GunRuns(VPart console)
        {
            var h = 8.35f;
            foreach (var p in GunPresses)
            {
                Cable(console, NearestLab("extruder", new Vector2(p.X, -GunExtZ), 1.5f), "Run", h);
                h += 0.1f;
            }
        }
    }
}
