namespace CallOfSlop;

/// <summary>
/// A Planner Console's network (the subassembly flow design's sheet 1b; contract: the project's subassembly-flow/CONTRACT.md): what its watch
/// links name on the same body (a watch link as the Station Console's, <see cref="ConstructRoutes.WatchPort"/>, one a member) when it is a
/// Line Console, a Building Station, a Station Console or a Bake Oven, and the machines on each linked Line Console's Run wires
/// (<see cref="ProductionLines.Machines"/>), so a whole line joins with one link. A Station Console brings the station it watches. The
/// planner plans only over its network; the screen's Network tab lists the members and the line machines on the body that no planner has.
/// Walked from the body's links when asked (its routes are at most <see cref="Construct.MaxRoutes"/>); nothing here allocates.
/// </summary>
public static class PlannerNet
{
    /// <summary>The most members one network lists (a Works II has about 10 lines of 6 machines, 5 stations and 12 ovens).</summary>
    public const int MaxMembers = 256;

    /// <summary>
    /// Does a watch link from a Planner Console to this part add it to the network? Any machine the planner plans joins by its own link too
    /// (<see cref="Plans"/>): a Laser Cutter is on no Line Console's Run wire, as it takes work orders only (Sean, 2026-11-30: "Laser
    /// cutters should be included in the planner").
    /// </summary>
    public static bool Joins(ConstructPartDef d) => ProductionLines.IsConsole(d) || d.Logic == CLogic.StationConsole || Plans(d);

    /// <summary>Is this part a Planner Console?</summary>
    public static bool IsPlanner(ConstructPartDef d) => d.Logic == CLogic.PlannerConsole;

    /// <summary>
    /// The parts linked straight to console <paramref name="console"/> (its watch links, in the order they were laid, each once), into
    /// <paramref name="into"/>. Returns the count.
    /// </summary>
    public static int Linked(Construct c, int console, Span<int> into)
    {
        var n = 0;
        if (console < 0 || console >= c.PartCount || !IsPlanner(c.DefOf(console)))
            return 0;
        for (var k = 0; k < c.RouteCount && n < into.Length; k++)
        {
            ref readonly var r = ref c.Routes[k];
            if (r.Type != RouteType.Data || r.Source != console || r.ToPort != ConstructRoutes.WatchPort || !r.FedEnd || r.To >= c.PartCount || c.Parts[r.To].Broken || !Joins(c.DefOf(r.To)))
                continue;
            if (!into[..n].Contains(r.To))
                into[n++] = r.To;
        }
        return n;
    }

    /// <summary>
    /// Every member of console <paramref name="console"/>'s network into <paramref name="into"/>, each once: the linked parts, then each
    /// linked Line Console's machines and the station each linked Station Console watches. Returns the count (0 when the part is no
    /// Planner Console). The core planner's WorksModel reads this.
    /// </summary>
    public static int Members(Construct c, int console, Span<int> into)
    {
        var n = Linked(c, console, into);
        Span<int> line = stackalloc int[ProductionLines.MaxListed];
        var linked = n;
        for (var i = 0; i < linked && n < into.Length; i++)
        {
            var m = into[i];
            var d = c.DefOf(m);
            if (ProductionLines.IsConsole(d))
            {
                var ln = ProductionLines.Machines(c, m, line);
                for (var k = 0; k < ln && n < into.Length; k++)
                    if (!into[..n].Contains(line[k]))
                        into[n++] = line[k];
                ln = PlannerExtraction.Pieces(c, m, line); // (an Extraction line's rigs, hoppers and stockpiles on its Run wires: PlannerExtraction.cs)
                for (var k = 0; k < ln && n < into.Length; k++)
                    if (!into[..n].Contains(line[k]))
                        into[n++] = line[k];
            }
            else if (d.Logic == CLogic.StationConsole && ConstructStationConsole.StationOf(c, c.Parts[m].Watch) is var s and >= 0 && !into[..n].Contains(s))
                into[n++] = s;
        }
        return n;
    }

    /// <summary>Is <paramref name="part"/> a member of console <paramref name="console"/>'s network?</summary>
    public static bool IsMember(Construct c, int console, int part)
    {
        Span<int> m = stackalloc int[MaxMembers];
        var n = Members(c, console, m);
        return m[..n].Contains(part);
    }

    /// <summary>The first Planner Console on the body whose network holds <paramref name="part"/>, or -1 (a machine no planner has works on its own settings, as before).</summary>
    public static int ConsoleOf(Construct c, int part)
    {
        Span<int> m = stackalloc int[MaxMembers];
        for (var k = 0; k < c.PartCount; k++)
        {
            if (!IsPlanner(c.DefOf(k)) || c.Parts[k].Broken)
                continue;
            var n = Members(c, k, m);
            if (m[..n].Contains(part))
                return k;
        }
        return -1;
    }

    /// <summary>A part a works' planner plans for: a line machine, a Building Station or a Bake Oven (what the Network tab looks for unlinked).</summary>
    public static bool Plans(ConstructPartDef d) => d.IsBuildStation || d.IsBakeOven || d.IsExtruder || d.IsPress || d.IsLathe || d.IsAssembler;

    /// <summary>
    /// The planned parts on the body that no Planner Console's network holds (so a forgotten machine shows), into <paramref name="into"/>,
    /// in part order. Returns the count. A part walk: the screen keeps its answer per rebuild (PlannerConsoleRows).
    /// </summary>
    public static int Unlinked(Construct c, Span<int> into)
    {
        Span<int> all = stackalloc int[MaxMembers];
        var held = 0;
        for (var k = 0; k < c.PartCount && held < all.Length; k++)
            if (IsPlanner(c.DefOf(k)) && !c.Parts[k].Broken)
                held += Members(c, k, all[held..]);
        var n = 0;
        for (var k = 0; k < c.PartCount && n < into.Length; k++)
            if (Plans(c.DefOf(k)) && !c.Parts[k].Broken && !all[..held].Contains(k))
                into[n++] = k;
        return n;
    }
}
