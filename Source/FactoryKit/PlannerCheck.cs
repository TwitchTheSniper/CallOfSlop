using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop.FactoryKit;

/// <summary>
/// <c>--planner-check SITE [--link lines|all]</c>: a site blueprint built headless, a Planner Console stood beside its first Building
/// Station and its watch output linked to every Line Console, Building Station and Bake Oven of the site (<c>--link lines</c>: the Line
/// Consoles only). Prints the console's network (PlannerNet), the rows its screens read (PlannerConsoleRows: lines, jobs, the parts no
/// planner has), each member's planner settings (PlannerSettings), and its big screen as text. Lays out nothing in a shipped file: the
/// console and its links are only in this run's copy. The core planner's WorksModel reads the same network.
/// </summary>
public static class PlannerCheck
{
    public static int Cli(string site, string[] args)
    {
        string? Arg(string name) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var only = (Arg("--link") ?? "all").Equals("lines", StringComparison.OrdinalIgnoreCase);
        if (ConstructBuild.FindBlueprint(site) is not { } bp)
        {
            Console.WriteLine($"--planner-check: no blueprint named \"{site}\"");
            return 1;
        }
        if (ConstructParts.Find("Planner Console") is not { } pd)
        {
            Console.WriteLine("--planner-check: no Planner Console part (see the REFUSED lines in callofslop.log)");
            return 1;
        }
        var place = VehicleDriveCheck.Place(1);
        var w = new ConstructWorld { CreativeRecycling = true };
        var job = new ConstructBuild.GroundJob(w, bp, null);
        while (!job.Step(2))
        {
        }
        Construct c;
        using (place.In())
            c = job.Join(Vector3.Zero, 0, out var why) ?? throw new FactoryKitException($"{bp.Name} doesn't build: {why}");
        Console.WriteLine($"{bp.Name}: {c.PartCount} parts, {c.RouteCount} links");
        var targets = Enumerable.Range(0, c.PartCount).Where(i => ProductionLines.IsConsole(c.DefOf(i)) || !only && (c.DefOf(i).IsBuildStation || c.DefOf(i).IsBakeOven)).ToList();
        var first = Enumerable.Range(0, c.PartCount).FirstOrDefault(i => c.DefOf(i).IsBuildStation, 0);
        var at = c.Parts[first].Pos + new Vector3(0, 0, -6);
        var console = w.AddPart(c, pd, at, 0);
        if (console < 0)
        {
            Console.WriteLine("--planner-check: the console couldn't be added (the part cap)");
            return 1;
        }
        var laid = 0;
        foreach (var t in targets)
            if (ConstructRoutes.Add(w, c, RouteType.Data, console, ConstructRoutes.DataPortByte(1), CRoute.NoParent, 0, Vector3.Zero, [], t, ConstructRoutes.WatchPort) >= 0)
                laid++;
        c.Rebuild();
        Console.WriteLine($"Planner Console {console} at ({at.X:0.#}, {at.Z:0.#}): {laid} of {targets.Count} watch links laid, {c.RouteCount} links on the body");
        Span<int> members = stackalloc int[PlannerNet.MaxMembers];
        var n = PlannerNet.Members(c, console, members);
        Console.WriteLine($"network: {PlannerNet.Linked(c, console, stackalloc int[PlannerNet.MaxMembers])} linked, {n} members");
        var v = PlannerConsoleRows.Of(w, c, console, 0);
        Console.WriteLine($"Lines tab ({v.LineN}):");
        for (var k = 0; k < v.LineN; k++)
        {
            ref readonly var r = ref v.Lines[k];
            Console.WriteLine($"  {r.Name,-20} {r.Kind,-8} {PlannerConsoleRows.RoleText(r),-24} {PlannerConsoleRows.Word(r.State),-8} {r.Running}/{r.Machines} {r.Text}");
        }
        Console.WriteLine($"Jobs tab ({v.JobN}):");
        for (var k = 0; k < v.JobN; k++)
            Console.WriteLine($"  {v.Jobs[k].Name,-24} {v.Jobs[k].Word}{(v.Jobs[k].Count > 0 ? $" order {v.Jobs[k].Made}/{v.Jobs[k].Count}" : "")}");
        Console.WriteLine($"Network tab: {v.NetN} rows, {v.UnlinkedN} planned parts no planner has");
        for (var k = 0; k < v.NetN; k++)
            if (!v.Net[k].Linked && !v.Net[k].Through)
                Console.WriteLine($"  not linked: {v.Net[k].Name} ({v.Net[k].Kind}) part {v.Net[k].Part}");
        var set = PlannerSettings.Of(c, console);
        Console.WriteLine($"console settings: run ahead {(set.Lean ? "lean" : set.RunAhead.ToString())}, die grouping {set.DieGroupSeconds:0} s");
        foreach (var t in targets.Where(t => c.DefOf(t).IsBakeOven).Take(3))
            Console.WriteLine($"  {c.DefOf(t).Name} {t}: role {PlannerSettings.Name(PlannerSettings.Of(c, t).OvenRole)}");
        Console.WriteLine($"ConsoleOf(first member) = {(n > 0 ? PlannerNet.ConsoleOf(c, members[0]) : -1)} (the console is {console})");
        if (c.DefOf(console).Panels is [{ Fill: { } fill } panel, ..])
        {
            var card = new PanelCard { Rows = 16, Cols = 56, TextRows = 15 };
            for (var tab = 0; tab < PlannerScreen.Tabs; tab++)
            {
                PlannerScreen.Tab(c, console, tab);
                card.Clear();
                card.Rows = 16;
                card.Cols = 56;
                card.TextRows = 15;
                fill(w, c, console, panel, card);
                Console.WriteLine($"screen, tab {tab}:");
                for (var l = 0; l < card.TextRows; l++)
                    if (card.Length(l) > 0)
                        Console.WriteLine("  |" + card.Line(l).ToString());
            }
        }
        return 0;
    }
}
