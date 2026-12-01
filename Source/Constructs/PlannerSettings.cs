namespace CallOfSlop;

/// <summary>What a line is for, to the planner (the subassembly flow design's sheet 1c): a Line Console's Role setting. Auto: the planner suggests one.</summary>
public enum LineRole : byte { Auto, FinalAssembly, Module, Kit, Hull, SmallParts, Extraction } // (Extraction: a pit's rigs, belts and stockpiles, ore extraction brief I; append only, the setting saves the number)

/// <summary>What a Bake Oven is sent by the planner (sheet 7, Sean 2026-11-30: need order, with an optional Role): both, hull skins only, kits only.</summary>
public enum OvenRole : byte { Both, Skins, Kits }

/// <summary>
/// The planner's settings (the subassembly flow design, sheets 6 and 7; contract: the project's subassembly-flow/CONTRACT.md), all part
/// settings, so they save and reach clients with the part as every setting does:
/// <list type="bullet">
/// <item>a Planner Console's Run ahead (0: lean, make only what has a booked place; 1 to 16: ahead into that many rack places, working up the
/// tree from parts in process or placed), its Die grouping (0 to 120 s, default 20: how long a job may wait for another on the same die,
/// never past one needed sooner) and its Keep big lines (<see cref="KeepBigSeconds"/>, in <see cref="CfgKey.Threshold"/>);</item>
/// <item>a Line Console's Role (<see cref="LineRole"/>);</item>
/// <item>a Bake Oven's Role (<see cref="OvenRole"/>).</item>
/// </list>
/// The CfgKey enum is full (255), so they are kept in keys other kinds use, each with its own label in the part file: the Line Console's
/// Role in <see cref="CfgKey.Mode"/>, the oven's in <see cref="CfgKey.Operator"/> (after its own Mode, Bake or Un-bake), Run ahead in
/// <see cref="CfgKey.Limit"/> and Die grouping in <see cref="CfgKey.Seconds"/>. Read them here, never by those keys, so the planner never
/// mistakes another kind's setting for one of these. Nothing here allocates.
/// </summary>
public readonly struct PlannerSettings
{
    public const int MaxRunAhead = 16;
    public const float MaxDieGroup = 120, DefaultDieGroup = 20, MaxKeepBig = 600, DefaultKeepBig = 240;

    public const CfgKey LineRoleKey = CfgKey.Mode, OvenRoleKey = CfgKey.Operator, RunAheadKey = CfgKey.Limit, DieGroupKey = CfgKey.Seconds, KeepBigKey = CfgKey.Threshold;

    /// <summary>
    /// Seconds a smaller oven's line may be busier than a bigger one's before a kit both take goes to the bigger (0 to 600, default 240:
    /// Sean, 2026-11-30, small pieces on the small lines and the big lines kept for big parts; 0 is soonest finish on any line). A Planner
    /// Console's; the default on anything else (and under --planner with no console).
    /// </summary>
    public float KeepBigSeconds { get; init; }

    /// <summary>0: lean (the default); 1 to 16: run ahead into that many rack places. A Planner Console's; 0 on anything else.</summary>
    public int RunAhead { get; init; }

    /// <summary>Seconds a job may wait for another on the same die or material (0 to 120). A Planner Console's; 20 on anything else.</summary>
    public float DieGroupSeconds { get; init; }

    /// <summary>A Line Console's Role (Auto on anything else).</summary>
    public LineRole LineRole { get; init; }

    /// <summary>A Bake Oven's Role (Both on anything else).</summary>
    public OvenRole OvenRole { get; init; }

    public bool Lean => RunAhead <= 0;

    /// <summary>The planner settings of part <paramref name="part"/> on <paramref name="c"/>: each field the part's own where it has that setting, else its default.</summary>
    public static PlannerSettings Of(Construct c, int part)
    {
        if (part < 0 || part >= c.PartCount)
            return new PlannerSettings { DieGroupSeconds = DefaultDieGroup, KeepBigSeconds = DefaultKeepBig };
        ref readonly var p = ref c.Parts[part];
        var d = c.DefOf(part);
        var planner = d.Logic == CLogic.PlannerConsole;
        return new PlannerSettings
        {
            RunAhead = planner ? Math.Clamp((int)MathF.Round(ConstructConfig.Get(p, d, RunAheadKey, 0)), 0, MaxRunAhead) : 0,
            DieGroupSeconds = planner ? Math.Clamp(ConstructConfig.Get(p, d, DieGroupKey, DefaultDieGroup), 0, MaxDieGroup) : DefaultDieGroup,
            KeepBigSeconds = planner ? Math.Clamp(ConstructConfig.Get(p, d, KeepBigKey, DefaultKeepBig), 0, MaxKeepBig) : DefaultKeepBig,
            LineRole = ProductionLines.IsConsole(d) ? (LineRole)Math.Clamp((int)ConstructConfig.Get(p, d, LineRoleKey, 0), 0, (int)LineRole.Extraction) : LineRole.Auto,
            OvenRole = d.IsBakeOven ? (OvenRole)Math.Clamp((int)ConstructConfig.Get(p, d, OvenRoleKey, 0), 0, (int)OvenRole.Kits) : OvenRole.Both,
        };
    }

    public static string Name(LineRole r) => r switch
    {
        LineRole.FinalAssembly => "Final assembly",
        LineRole.Module => "Module line",
        LineRole.Kit => "Kit line",
        LineRole.Hull => "Hull line",
        LineRole.SmallParts => "Small parts cell",
        LineRole.Extraction => "Extraction",
        _ => "Auto",
    };

    public static string Name(OvenRole r) => r switch
    {
        OvenRole.Skins => "Skins",
        OvenRole.Kits => "Kits",
        _ => "Both",
    };
}
