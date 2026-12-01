namespace CallOfSlop;

/// <summary>
/// A design's crew pieces (docs/sandbox/crew.md): the crew console, which opens the Crew panel (UiCrewMuster.cs) where you see your hands and
/// sign on new ones at a station, and the bunks, each a berth for <see cref="CrewPeople.Table.BerthsPerBunk"/> hands (GameCrewMuster.cs).
/// </summary>
public static partial class DesignParts
{
    /// <summary>Whether a design part is a crew console.</summary>
    public static bool IsCrewConsole(ConstructPartDef d) => ElementOf(d) is { Kind: "piece" } e && e.Name == ShipDesigner.DesignFurnishings.CrewConsole;

    /// <summary>Whether a design part is a crew hiring bench (the Crew panel with its Debug tab: UiCrewBench.cs, GameCrewBench.cs).</summary>
    public static bool IsCrewBench(ConstructPartDef d) => ElementOf(d) is { Kind: "piece" } e && e.Name == ShipDesigner.DesignFurnishings.CrewBench;

    /// <summary>Whether a design part is an Engineer's panel (F opens the Services map: UiServicesMap.cs).</summary>
    public static bool IsEngineersPanel(ConstructPartDef d) => ElementOf(d) is { Kind: "piece", Name: "Engineer's panel" };

    /// <summary>Whether a design part is a bunk (a berth for its hands).</summary>
    public static bool IsBunk(ConstructPartDef d) => ElementOf(d) is { Kind: "piece", Name: "Bunk" };
}
