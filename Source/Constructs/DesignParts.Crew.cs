namespace CallOfSlop;

/// <summary>
/// A design's crew pieces (docs/sandbox/crew.md): the crew console, which opens the Crew panel (UiCrewMuster.cs) where you see your hands and
/// sign on new ones at a station, and the bunks, each a berth for <see cref="CrewPeople.Table.BerthsPerBunk"/> hands (GameCrewMuster.cs).
/// </summary>
public static partial class DesignParts
{
    /// <summary>The crew console and the crew hiring bench as parts (ShipFittingParts; a design's pieces of those kinds are built as them: DesignRealParts.Table).</summary>
    public const string CrewConsolePart = "Crew Console", CrewBenchPart = "Crew Hiring Bench";

    /// <summary>Whether a part is a crew console (the Crew Console, or an older design's element of that kind).</summary>
    public static bool IsCrewConsole(ConstructPartDef d) => d.Name == CrewConsolePart || ElementOf(d) is { Kind: "piece" } e && e.Name == ShipDesigner.DesignFurnishings.CrewConsole;

    /// <summary>Whether a design part is a crew hiring bench (the Crew panel with its Debug tab: UiCrewBench.cs, GameCrewBench.cs).</summary>
    public static bool IsCrewBench(ConstructPartDef d) => d.Name == CrewBenchPart || ElementOf(d) is { Kind: "piece" } e && e.Name == ShipDesigner.DesignFurnishings.CrewBench;

    /// <summary>Whether a part is a Ship Fuel Tank (ShipFittingParts): a design's tanks, plumbed to the game's own engines on it as its older tanks were (Construct.DesignTankWorking).</summary>
    public static bool IsShipTank(ConstructPartDef d) => d.Role == PartRole.FuelTank && d.Name.StartsWith("Ship Fuel Tank", StringComparison.Ordinal);

    /// <summary>Whether a design part is an Engineer's panel (F opens the Services map: UiServicesMap.cs). The designer's panel is the game's Engineer's Panel since
    /// brief B (DesignRealParts), which reads the circuit's charge as the loose part does; the Services map it opened is shelved (DesignNetwork.Shelved), so only a design
    /// spawned before is one.</summary>
    public static bool IsEngineersPanel(ConstructPartDef d) => ElementOf(d) is { Kind: "piece", Name: "Engineer's panel" };

    /// <summary>Whether a design part is a drawn bunk (a design spawned before brief B made its Bunk piece the game's Bunk).</summary>
    public static bool IsBunk(ConstructPartDef d) => ElementOf(d) is { Kind: "piece", Name: "Bunk" };

    /// <summary>Whether part <paramref name="i"/> of a design body is a bunk (a berth for its hands): the game's Bunk, as a design's Bunk piece is since brief B (DesignRealParts), or an older design's drawn one.</summary>
    public static bool IsBerth(Construct c, int i) => c.DefOf(i) is var d && (IsBunk(d) || d.Name == "Bunk" && !d.IsNamedRuntime && c.HasDesign);
}
