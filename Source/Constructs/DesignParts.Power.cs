namespace CallOfSlop;

/// <summary>
/// Design parts, fuel and power (Karl, 2026-11-30: milestone 1, "The lap", step 2: a design ship burns fuel and draws power). The Ship
/// Designer's Fuel tank S and L, Reactor S, M and L and Battery bank (DesignFurnishings, groups Tanks and Power) are working parts in game:
/// <list type="bullet">
/// <item>A fuel tank holds <see cref="TankLitres"/> by its size cubed (its volume), and comes full on a spawn (Construct.FinishRebuild).</item>
/// <item>A design's drives, lift drives, retros and RCS burn fuel (<see cref="BurnPerMn"/> litres a second for each MN at full), and a reactor
/// burns a little all the time it runs (<see cref="Reactors"/>). A ship's plumbing is taken as laid: every working tank aboard feeds every one of
/// them, with no pipes (<see cref="ConstructPartDef.ShipPlumbed"/>, Construct.FuelReaches). With every tank dry or shot away, nothing pushes.</item>
/// <item>A reactor or a battery bank makes the ship electrical (ConstructPower): its lamps, light switches, terminals and life support then
/// work only while there is charge (its Life Support Unit draws <see cref="UnitWatts"/>; without charge it stops and the rooms' air is no longer made good). A reactor keeps the batteries up while it has fuel; a ship with neither runs as before, unpowered.</item>
/// </list>
/// Refuelling: moored at a station that sells hydrogen (GameStationMarket.cs, "Refuel").
/// </summary>
public static partial class DesignParts
{
    /// <summary>Litres of fuel a second, per MN of a design thruster's force at full (the Zero Day's 2.25 MN bell burns 4.5).</summary>
    public const float BurnPerMn = 2f;

    /// <summary>Litres a fuel tank piece holds at size 1, by kind (its frame's volume, about; the Zero Day's tanks hold 2,800).</summary>
    private static readonly Dictionary<string, float> TankLitres = new(StringComparer.Ordinal) { ["Fuel tank S"] = 2_000f, ["Fuel tank L"] = 12_000f };

    /// <summary>A reactor piece at size 1: kW it makes, litres of fuel a second at full (a share of a drive's: an hour at full is about a drive's minute).</summary>
    private static readonly Dictionary<string, (float Kw, float Burn)> Reactors = new(StringComparer.Ordinal)
    {
        ["Reactor S"] = (1_500f, 0.04f),
        ["Reactor M"] = (5_000f, 0.12f),
        ["Reactor L"] = (20_000f, 0.4f),
    };

    /// <summary>W a design's Life Support Unit draws on a ship that has power (fans, heaters, scrubbers): a full Battery bank runs it about 4 hours.</summary>
    public const float UnitWatts = 4_000f;

    /// <summary>kJ a Battery bank holds at size 1 (the Ship Battery Bank's).</summary>
    private const float BankKJ = 60_000f;

    private static ConstructPartDef? _tankTemplate, _plantTemplate, _batteryTemplate;

    private static void RegisterPower(KindTable k)
    {
        foreach (var (kind, litres) in TankLitres)
            k.Piece(kind, (in PieceAt a) => (a.E.Fn, a.E.Litres) = ("fuel", litres * a.S * a.S * a.S));
        foreach (var (kind, r) in Reactors)
            k.Piece(kind, (in PieceAt a) => (a.E.Fn, a.E.PlantKw, a.E.PlantBurn) = ("plant", r.Kw * a.S * a.S * a.S, r.Burn * a.S * a.S * a.S));
        k.Piece("Battery bank", (in PieceAt a) => (a.E.Fn, a.E.BatteryKJ) = ("battery", BankKJ * a.S * a.S * a.S));
        k.Fn("fuel", e =>
        {
            var d = (_tankTemplate ??= ConstructParts.Parse(TankJson, "a design fuel tank's template")).ShallowCopy();
            d.FuelCapacity = Math.Clamp(e.Litres, 1f, 1_000_000f);
            return d;
        });
        k.Fn("plant", e =>
        {
            var d = (_plantTemplate ??= ConstructParts.Parse(PlantJson, "a design reactor's template")).ShallowCopy();
            d.PlantRate = Math.Clamp(e.PlantKw, 1f, 10_000_000f);
            d.PlantBurn = Math.Clamp(e.PlantBurn, 0.001f, 100f);
            d.PlantBuffer = d.PlantRate * 2;
            d.ShipPlumbed = true;
            return d;
        });
        k.Fn("battery", e =>
        {
            var d = (_batteryTemplate ??= ConstructParts.Parse(BatteryJson, "a design battery's template")).ShallowCopy();
            d.BatteryCapacity = Math.Clamp(e.BatteryKJ, 1f, 1_000_000_000f);
            return d;
        });
    }

    private const string TankJson = """
        {"format":"call-of-slop-construct-part/1","name":"Design fuel tank","description":"A fuel tank of a ship from the Ship Designer.","group":"Production","section":"Designs",
         "role":"fueltank","tool":"welder","mass":10,"health":100,"material":"steel","color":"#8a8f96","attachSeconds":4,"stage":true,"centreSockets":false,
         "fuelTank":{"capacity":1000},
         "boxes":[{"min":[-0.5,-0.01,-0.5],"max":[0.5,0.01,0.5]}],
         "sockets":[{"name":"back","at":[0,-0.01,0],"dir":"-y"}]}
        """;

    private const string PlantJson = """
        {"format":"call-of-slop-construct-part/1","name":"Design reactor","description":"A reactor of a ship from the Ship Designer.","group":"Production","section":"Designs",
         "role":"generator","tool":"welder","mass":10,"health":100,"material":"steel","color":"#8a8f96","attachSeconds":4,"stage":true,"centreSockets":false,
         "generator":{"rate":1000,"spool":8,"burnRate":0.05},
         "boxes":[{"min":[-0.5,-0.01,-0.5],"max":[0.5,0.01,0.5]}],
         "sockets":[{"name":"back","at":[0,-0.01,0],"dir":"-y"}]}
        """;

    private const string BatteryJson = """
        {"format":"call-of-slop-construct-part/1","name":"Design battery","description":"A battery bank of a ship from the Ship Designer.","group":"Production","section":"Designs",
         "role":"battery","tool":"welder","mass":10,"health":100,"material":"steel","color":"#8a8f96","attachSeconds":4,"stage":true,"centreSockets":false,
         "battery":{"capacity":1000},
         "boxes":[{"min":[-0.5,-0.01,-0.5],"max":[0.5,0.01,0.5]}],
         "sockets":[{"name":"back","at":[0,-0.01,0],"dir":"-y"}]}
        """;
}
