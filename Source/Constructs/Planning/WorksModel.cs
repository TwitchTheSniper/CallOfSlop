using System.Numerics;

namespace CallOfSlop;

/// <summary>One machine the planner can give work: its part, what kind of maker it is, where it stands.</summary>
public readonly record struct WorksMachine(int Part, MakerKind Kind, string Name, Vector3 Pos);

/// <summary>A Building Station on the works: its part, its bay, the oven its bay rolls onto (-1: none), the biggest bay's.</summary>
public readonly record struct WorksStation(int Part, Vector3 Bay, int Oven, bool Main);

/// <summary>
/// A line (the design's sheet 1c, Sean 2026-11-30): what one Line Console runs, plus the station or oven its output ends at. Its role is
/// the console's Role setting, or <see cref="SuggestedRole"/> when that is Auto.
/// </summary>
public sealed class WorksLine
{
    public int Console;
    public int[] Machines = [];
    public int End = -1; // the Building Station it ends at (-1: none)
    public LineKind Role = LineKind.Auto;
    public LineKind SuggestedRole;
    public LineKind Effective => Role == LineKind.Auto ? SuggestedRole : Role;
}

/// <summary>
/// What a works can make, made from one construct (subassembly flow redesign, step 1): every machine that takes orders, every Building
/// Station and its bay, and the lines its Line Consoles run. Built when asked (a check, a planner's rebuild), never per tick.
/// Members: every part on the construct for now; the Planner Console's linked network (PlannerNet) narrows it once that exists.
/// </summary>
public sealed class WorksModel
{
    public readonly List<WorksMachine> Machines = new();
    public readonly List<WorksStation> Stations = new();
    public readonly List<WorksLine> Lines = new();
    public int MainStation = -1;

    public static WorksModel Of(Construct c)
    {
        var m = new WorksModel();
        var bestBay = 0f;
        for (var i = 0; i < c.PartCount; i++)
        {
            var d = c.DefOf(i);
            if (d.IsBuildStation)
            {
                var bay = ConstructStation.BaySize(c, i);
                var run = ConstructRollOut.RunOut(c, i);
                var oven = run >= 0 ? ConstructRollOut.OvenOf(c, run) : -1;
                m.Stations.Add(new WorksStation(i, bay, oven, false));
                if (oven < 0 && bay.X * bay.Z > bestBay)
                    (bestBay, m.MainStation) = (bay.X * bay.Z, i);
                continue;
            }
            if (!WorkOrders.TakesOrders(d))
                continue;
            var kind = d.IsBakeOven ? MakerKind.BakeOven
                : d.IsLaserCutter ? MakerKind.LaserCutter
                : d.IsPanelFormer ? MakerKind.PanelFormer
                : d.IsAssembler ? MakerKind.Assembler
                : d.IsPress ? MakerKind.Press
                : d.IsGrowFormer || d.IsWheelFormer ? MakerKind.GrowFormer
                : d.IsExtruder ? MakerKind.Extruder
                : MakerKind.None;
            if (kind != MakerKind.None)
                m.Machines.Add(new WorksMachine(i, kind, d.Name, c.Parts[i].Pos));
        }
        for (var k = 0; k < m.Stations.Count; k++)
            if (m.Stations[k].Part == m.MainStation)
                m.Stations[k] = m.Stations[k] with { Main = true };
        Span<int> into = stackalloc int[64];
        for (var i = 0; i < c.PartCount; i++)
        {
            if (!ProductionLines.IsConsole(c.DefOf(i)))
                continue;
            var n = ProductionLines.Machines(c, i, into);
            var line = new WorksLine { Console = i, Machines = into[..n].ToArray() };
            for (var r = 0; r < c.RouteCount; r++)
                if (c.Routes[r].Type == RouteType.Data && c.Routes[r].Source == i && c.Routes[r].To < c.PartCount && c.DefOf(c.Routes[r].To).IsBuildStation)
                    line.End = c.Routes[r].To;
            line.SuggestedRole = Suggest(m, c, line);
            m.Lines.Add(line);
        }
        return m;
    }

    // The role a line's ends and machines suggest (sheet 1c): the main station's line is final assembly, a station rolling onto an oven a
    // kit line, a line with a Panel Former a hull line, another station a module line, presses and no station a small parts cell.
    private static LineKind Suggest(WorksModel m, Construct c, WorksLine line)
    {
        if (line.End >= 0 && line.End == m.MainStation)
            return LineKind.FinalAssembly;
        foreach (var p in line.Machines)
            if (c.DefOf(p).IsPanelFormer)
                return LineKind.Hull;
        if (line.End >= 0)
            foreach (var s in m.Stations)
                if (s.Part == line.End)
                    return s.Oven >= 0 ? LineKind.Kit : LineKind.Module;
        return LineKind.SmallParts;
    }

    public int CountOf(MakerKind k)
    {
        var n = 0;
        foreach (var x in Machines)
            if (x.Kind == k)
                n++;
        return n;
    }
}
