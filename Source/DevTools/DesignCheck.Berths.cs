namespace CallOfSlop;

/// <summary>
/// <c>--design-check NAME|FILE --berths</c> (2026-11-30, the lap: a Ship Designer ship weighs 300-400 t): every station blueprint the
/// markets and station kinds build (Crew/Stations.json), and for each of its berths (its working docking ports) the box, the most it
/// holds and whether this design moors there, by the same rules a Dock order uses (<see cref="Game.BerthFits"/>, the port's mass).
/// </summary>
public static partial class DesignCheck
{
    private static void Berths(Run run)
    {
        var c = run.Body;
        var s = c.LocalMax - c.LocalMin;
        Console.WriteLine($"[design] --berths: {c.Mass / 1000:0.0} t, {s.X:0.0} x {s.Y:0.0} x {s.Z:0.0} m");
        var names = StationMarkets.All.Select(d => d.Blueprint.Length > 0 ? d.Blueprint : "Caledon Highport")
            .Concat(StationLife.Kinds.Select(k => k.Blueprint)).Where(n => n.Length > 0).Distinct().ToList();
        foreach (var name in names)
        {
            if (ConstructBuild.FindBlueprint(name) is not { } bp)
            {
                run.Fail($"--berths: no blueprint {name}");
                continue;
            }
            var w = new ConstructWorld();
            var job = new ConstructBuild.GroundJob(w, bp);
            while (!job.Step(VehicleSpawner.SliceMs))
            {
            }
            if (job.Body is not { } st)
            {
                run.Fail($"--berths: {name} refused: {job.Why}");
                continue;
            }
            int all = 0, fit = 0;
            for (var i = 0; i < st.PartCount; i++)
            {
                var d = st.DefOf(i);
                if (!d.IsDock)
                    continue;
                all++;
                ConstructCargo.Box(st, i, out _, out var half);
                var box = Game.BerthFits(st, i, c, out _);
                var heavy = c.Mass > d.DockMaxMass;
                if (box && !heavy)
                    fit++;
                Console.WriteLine($"[design]   {name} berth {all} ({d.Name}, part {i}): box {half.X * 2:0.0} x {half.Y * 2:0.0} x {half.Z * 2:0.0} m, holds {d.DockMaxMass / 1000:0} t: "
                    + (box && !heavy ? "moors" : $"no ({(box ? "" : "too big for the box")}{(box || !heavy ? "" : ", ")}{(heavy ? "too heavy" : "")})"));
            }
            Console.WriteLine($"[design] {name}: {fit} of {all} berths take it");
            if (all > 0 && fit == 0)
                run.Fail($"--berths: no berth of {name} takes it");
        }
    }
}
