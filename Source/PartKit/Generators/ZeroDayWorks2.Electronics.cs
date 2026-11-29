using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The materials and lines Works II lacked for the frigate's fittings (Sean, 2026-11-28: "add them on the free floor"): nothing made
/// bronze (Bearings), cloth (Tyre Carcasses), glass or laminate (every Circuit Board, Button, Bakelite Switch, OR Gate and Input Reader is
/// pressed from a laminate blank), and every Extruder was fed steel, so no copper rod (Wiring Loom, Copper Coil) or laminate plate was made.
/// All of it is added beside Sean's pieces on free floor; none of his move.
/// <list type="bullet">
/// <item>Each back row grows outward past its Sawmill (layout |x| 64 to 88): an Ore Silo of sand into a Smelter (glass), a Foundry on
/// planks and glass (laminate), a Foundry on copper and metal (bronze) and a Sawmill on planks (cloth), each into a Materials Bin in the
/// bins' row (|x| 61 to 76). Every kit line's Extruder is chuted from the cloth bin too (ZeroDayWorks2.NoAssembler.cs).</item>
/// <item>Each small press line gets a one-die Extruder east (west) of its turntables (|x| 66, flowing north), chuted straight from the back
/// row's laminate and copper bins: it makes either in turn, handing what it holds back to its bin when the next order wants the other
/// (<see cref="ConstructExtruder.HandBack"/>). Its Run-out Table ends on a tile into a Turntable Tile at the head of a row along z 18, and a conveyor
/// from that row's end goes into the line's entry turntable from the north, as the second blank Extruder's comes in from the east
/// (the old JoinSecondRun, gone with the press lanes). Its Run comes from the press line's console.</item>
/// </list>
/// </summary>
public sealed partial class ZeroDayWorks2
{
    /// <summary>
    /// The electronics Extruder's die cell's layout |x|: even, on the slabs' 2 m lattice, so nothing is welded freeform. Its Core stands
    /// 2 m to the site's -x of its die on both sides (its dies weld on its own +x): east between the second blank Extruder's tiles and the
    /// die, west between the die and the laser beds. Two Extruders don't fit there beside the second blank Extruder's tables, so one makes
    /// both materials in turn (<see cref="ConstructExtruder.HandBack"/>).
    /// </summary>
    private const float ElecX = 66;

    // (the Extruder's layout z, and the row its pieces leave by: the die cell stands 6.75 m up the flow, on the slabs' lattice, its table
    // meets a tile 9.75 m down it, and a Turntable Tile past that turns them onto the row; it ends short of the Medium Dock Expansion at |x| 70)
    private const float ElecZ = 23, ElecRowZ = 18;

    /// <summary>The new back-row refiners (layout |x|, recipe) and their bins (|x|, material): glass, laminate, bronze, cloth.</summary>
    private const float GlassSmelter = 64, LamFoundry = 72, BronzeFoundry = 80, ClothSawmill = 88;

    private const float GlassBin = 61, LamBin = 66, BronzeBin = 71, ClothBin = 76;

    private static IEnumerable<string> ElectronicsAdditions() => new[] { 1, -1 }.SelectMany(s =>
    {
        int west = s > 0 ? 1 : 3; // (a lab rot toward the turntables: 1 -x, 3 +x)
        const float ex = ElecX;
        string[] all =
        [
            // The back row's outer end.
            $$"""{"t": "part", "name": "Ore Silo 4 m", "x": {{s * GlassSmelter}}, "z": -133, "rot": 0}""",
            $$"""{"t": "part", "name": "Smelter", "x": {{s * GlassSmelter}}, "z": -122, "rot": 2}""",
            $$"""{"t": "part", "name": "Foundry", "x": {{s * LamFoundry}}, "z": -122, "rot": 2}""",
            $$"""{"t": "part", "name": "Foundry", "x": {{s * BronzeFoundry}}, "z": -122, "rot": 2}""",
            $$"""{"t": "part", "name": "Sawmill", "x": {{s * ClothSawmill}}, "z": -122, "rot": 2}""",
            $$"""{"t": "part", "name": "Materials Bin", "x": {{s * GlassBin}}, "z": -114, "rot": 2}""",
            $$"""{"t": "part", "name": "Materials Bin", "x": {{s * LamBin}}, "z": -114, "rot": 2}""",
            $$"""{"t": "part", "name": "Materials Bin", "x": {{s * BronzeBin}}, "z": -114, "rot": 2}""",
            $$"""{"t": "part", "name": "Materials Bin", "x": {{s * ClothBin}}, "z": -114, "rot": 2}""",
            // The small press line's electronics Extruder and the row its tables end on (the tiles first, so a table welds onto its tile).
            $$"""{"t": "part", "name": "Roller Tile", "x": {{s * ex}}, "z": {{ElecRowZ + 2}}, "rot": 2}""", // (a table welds onto a plain tile, not a turntable)
            $$"""{"t": "part", "name": "Roller Tile", "x": {{s * ex}}, "z": {{ElecRowZ}}, "rot": {{west}}, "swivel": true}""",
            .. Enumerable.Range(1, 4).Select(k => $$"""{"t": "part", "name": "Roller Tile", "x": {{s * (ex - 2 * k)}}, "z": {{ElecRowZ}}, "rot": {{west}}}"""),
            $$"""{"t": "lab", "id": "extruder", "w": 1, "l": 2, "x": {{s * ex}}, "z": {{ElecZ}}, "rot": 2, "mirror": false}""",
        ];
        return all;
    });

    private sealed partial class Script
    {
        /// <summary>Is the Extruder at site <paramref name="at"/> one of the electronics Extruder (<see cref="ElecX"/>)?</summary>
        private static bool IsElectronics(Vector2 at) => MathF.Abs(at.Y + ElecZ) < 0.5f && MathF.Abs(MathF.Abs(at.X) - ElecX) < 0.5f;

        /// <summary>The back row's new refiners: their feeds and their bins (after <see cref="BackRow"/>, whose bins they draw on).</summary>
        private void BackRowElectronics(float s)
        {
            VPart? R(string name, float x) => Find(name, P(s, x, 122), 3);
            VPart? B(float x) => Find("Materials Bin", P(s, x, 114));
            var (glass, lam, bronze, cloth) = (R("Smelter", GlassSmelter), R("Foundry", LamFoundry), R("Foundry", BronzeFoundry), R("Sawmill", ClothSawmill));
            Config(lam, ("recipe", 4)); // (planks + glass: laminate)
            Config(bronze, ("recipe", 6)); // (copper + metal: bronze)
            var silo = Find("Ore Silo 4 m", P(s, GlassSmelter, 133));
            Fill(silo, "sand");
            var h = 9f;
            Chute(silo, "Chute out", glass, "Chute in", 14f); // (over the silo's top)
            foreach (var (from, to) in new[] { (glass, B(GlassBin)), (lam, B(LamBin)), (bronze, B(BronzeBin)), (cloth, B(ClothBin)) })
                Chute(from, "Chute out", to, null, h += 0.5f);
            Chute(B(GlassBin), null, lam, "Chute in", h += 0.5f); // (the laminate Foundry's glass)
            Chute(B(51), null, lam, "Chute in", h += 0.5f); // (its planks, from the Sawmill's bin)
            Chute(B(26), null, bronze, "Chute in", h += 0.5f); // (the bronze Foundry's copper)
            Chute(B(16), null, bronze, "Chute in", h += 0.5f); // (its metal, from the Smelter's bin: the reserve bin beside it is drained by the steel Foundry)
            Chute(B(51), null, cloth, "Chute in", h += 0.5f); // (the cloth Sawmill's planks)
        }
    }
}
