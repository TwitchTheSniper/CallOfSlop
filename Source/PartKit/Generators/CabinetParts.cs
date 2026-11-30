using CallOfSlop.ShipDesigner;
using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// Hull cabinet fills (B3, docs/sandbox/CABINETS.md): Constructs/Parts/Cabinets, one "Cabinet ..." part a fill of
/// <see cref="DesignCabinets.Fills"/>. Each is what a player carries to a design ship's cabinet and fits with F (ConstructEditsCabinets.cs):
/// a half-metre drawer unit, its front in the fill's colour with a handle and a label plate. It is made at an Assembler
/// (<see cref="Rows"/>, after every older row) and can stand on a deck as a crate would.
/// </summary>
public sealed class CabinetParts : IPartGenerator
{
    public string Name => "cabinet_parts";

    private const string Out = "Constructs/Parts/Cabinets";
    private const double CarryKg = 38; // (under ConstructParts.HandCarryLimit: the fill's own heavy stock, a battery's cells or a tank's water, is the ship's part's mass)

    /// <summary>Each fill's front colour, mass (kg), Assembler seconds and tier, materials and parts.</summary>
    private static (string Colour, double Kg, double Seconds, int Tier, (string, int)[] M, (string, int)[] P) Spec(string key) => key switch
    {
        "BAT" => ("#d8a020", 70, 40, 2, [("steel", 12), ("copper", 30)], [("Wiring Loom", 2)]),
        "PDB" => ("#c0392b", 15, 20, 2, [("steel", 6), ("copper", 10)], [("Circuit Board", 1), ("Wiring Loom", 1)]),
        "COL" => ("#2f7fa0", 35, 25, 2, [("steel", 16), ("copper", 4), ("rubber", 4)], [("Gear Set", 1)]),
        "FUL" => ("#a23a2a", 40, 20, 1, [("steel", 24), ("rubber", 6)], []),
        "H2O" => ("#3a78b8", 25, 15, 1, [("steel", 14), ("rubber", 4)], []),
        "H2F" => ("#5aa0c8", 25, 25, 2, [("steel", 8), ("glass", 2), ("rubber", 2)], [("Circuit Board", 1)]),
        "O2" => ("#2e8a4e", 55, 25, 2, [("steel", 30), ("rubber", 2)], []),
        "SCR" => ("#6a9a3a", 30, 30, 2, [("steel", 10), ("copper", 2), ("rubber", 4)], [("Circuit Board", 1)]),
        "FAN" => ("#8a96a0", 18, 20, 1, [("steel", 8), ("copper", 2)], [("Gear Set", 1)]),
        "AVX" => ("#30343a", 14, 40, 3, [("steel", 4), ("copper", 6)], [("Circuit Board", 3)]),
        "COM" => ("#4a5560", 16, 35, 3, [("steel", 6), ("copper", 8)], [("Circuit Board", 2)]),
        "STO" => ("#7c838c", 18, 10, 1, [("steel", 12)], []),
        "FOD" => ("#b07a3a", 22, 10, 1, [("steel", 8), ("rubber", 2)], []),
        "MED" => ("#e6e9ec", 10, 15, 1, [("steel", 4), ("rubber", 2), ("glass", 1)], []),
        "TLS" => ("#d07020", 24, 12, 1, [("steel", 14)], []),
        "SBY" => ("#e0b020", 45, 40, 2, [("steel", 20), ("copper", 6)], [("Circuit Board", 1), ("Wiring Loom", 1)]),
        _ => ("#9aa1a8", 4, 6, 1, [("steel", 3)], []), // TRM
    };

    /// <summary>The fills' part names, in the fills' order (Assembling's AfterCloche).</summary>
    public static IEnumerable<string> Names => DesignCabinets.Fills.Select(f => f.Part);

    /// <summary>The fills' recipe rows, in the fills' order (Assembling's Tail).</summary>
    public static IEnumerable<(string Name, double Seconds, int Tier, (string, int)[] M, (string, int)[] P)> Rows =>
        DesignCabinets.Fills.Select(f => Spec(f.Key) is var s ? (f.Part, s.Seconds, s.Tier, s.M, s.P) : default);

    private static Part Fill(DesignCabinets.Fill f)
    {
        var c = Small;
        var s = Spec(f.Key);
        var p = new Part(f.Part, c, "Ship fittings", $"A hull cabinet fill: {f.Desc} Hold it and press F on a design ship's cabinet tier ({Tiers(f.Tiers)}) to fit it; the fill that was there comes out.",
            tool: "wrench", color: "#3a3f46", group: "Ship"); // (a wrench part under the hand-carry limit: carried as an item, ConstructParts' decision 21)
        double lo = c.Lo(), hi = c.Hi(2); // (two cells a side: the half-metre column)
        p.Add(Box([lo, lo, lo], [hi, hi, hi - 0.02])); // the carcass, its front 2 cm back
        p.Add(Box([lo + 0.02, lo + 0.02, hi - 0.023], [hi - 0.02, hi - 0.02, hi - 0.005], s.Colour)); // the front
        p.Add(Box([lo + 0.18, hi - 0.1, hi - 0.008], [hi - 0.18, hi - 0.07, hi + 0.012], "#7c838c", detail: true)); // the handle
        p.Add(Box([lo + 0.06, hi - 0.16, hi - 0.008], [lo + 0.2, hi - 0.12, hi + 0.004], "#2a2e33", detail: true)); // the label plate
        p.Sock("-y", [(lo + hi) / 2, lo, (lo + hi) / 2], "-y");
        return p.Stats(Math.Min(s.Kg, CarryKg), 120, 2, seconds: 2.0);
    }

    private static string Tiers(int bits) => string.Join(" or ", Enumerable.Range(0, 3).Where(t => (bits & (1 << t)) != 0).Select(t => DesignCabinets.TierNames[t]));

    public void Make(PartOutput o) => WriteParts(o, Out, DesignCabinets.Fills.Select(f => ("", Fill(f))));
}
