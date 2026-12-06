using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--building-body-check [NAME|all]</c>: a building design as a body in the world, headless (Building Designer brief 3, BuildingBody.cs).
/// Each start (or a saved building by name) is built as the held spawn builds it and set down on the Proving Ground: its parts, footings,
/// mass and whether it is anchored; the world stepped with it standing, the worst tick timed against the 8 ms budget; a joined client's copy
/// (its Full) read part by part; every part's name read back as a save reads it; then placed again as a plot: the ghosts on a client and through
/// a save's PLAN bytes, a few blocks fitted at their ghosts (each takes its ghost off); then a block shot to nothing on the whole building
/// (a ghost where it was) and a new one fitted there. Exit code: failures.
/// </summary>
public static class BuildingBodyCheck
{
    public static int Cli(string[] args)
    {
        var fails = 0;
        void Fail(string why)
        {
            fails++;
            Console.WriteLine($"[buildingbody] FAIL: {why}");
        }
        var at = Array.FindIndex(args, a => a.Equals("--building-body-check", StringComparison.OrdinalIgnoreCase));
        var name = at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1] : "all";
        var designs = new List<(string Name, string Json)>();
        foreach (var n in DesignBuildings.StartNames)
            if (name == "all" || n.Equals(name, StringComparison.OrdinalIgnoreCase))
                designs.Add((n, DesignBuildings.Start(n).ToJson(false)));
        if (designs.Count == 0)
            designs.AddRange(BuildingDesignStore.List().Where(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)));
        if (designs.Count == 0)
        {
            Fail($"no building start or saved building \"{name}\"");
            return fails;
        }
        if (Maps.Find("Proving Ground") is { } yard)
        {
            yard.RestoreProps();
            World.SetMap(yard);
        }
        _ = ConstructParts.All.Count;
        foreach (var (n, json) in designs)
        {
            if (n == "Blank plot")
                continue;
            var refusedBefore = 0;
            var world = new ConstructWorld();
            var bp = BuildingBody.BlueprintOf(json, n);
            var sw = Stopwatch.StartNew();
            var job = new ConstructBuild.GroundJob(world, bp);
            var slices = 0;
            while (!job.Step(VehicleSpawner.SliceMs))
                slices++;
            var buildMs = sw.Elapsed.TotalMilliseconds;
            var ground = ConstructWorld.Ground(World.Query, 0, 0);
            var c = job.Body is null ? null : job.Join(ground, 0, out _);
            if (c == null || c.PartCount == 0)
            {
                Fail($"\"{n}\" wasn't built: {job.Why}");
                continue;
            }
            var parts = c.PartCount;
            c.EnsureDoors();
            var foundations = Enumerable.Range(0, parts).Count(i => c.DefOf(i).Role == PartRole.Foundation);
            Console.WriteLine($"[buildingbody] \"{n}\": {parts} parts ({foundations} footings, {Enumerable.Range(0, parts).Select(i => c.DefOf(i).Name).Distinct().Count()} kinds, {c.DoorCount} doors), {c.Mass / 1000:0} t, built in {buildMs:0} ms over {slices + 1} slices, anchored {c.Anchored}, bounds {c.LocalMin} .. {c.LocalMax}");
            if (!c.Anchored)
                Fail($"\"{n}\" isn't anchored");
            var pos = c.Pos;
            // The world stepped with it standing: the worst tick (after a few to warm up).
            double worst = 0, sum = 0;
            for (var k = 0; k < 240; k++)
            {
                var t0 = Stopwatch.GetTimestamp();
                world.Step(World.Query, World.TickDt);
                var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                if (k >= 30)
                {
                    worst = Math.Max(worst, ms);
                    sum += ms;
                }
            }
            Console.WriteLine($"[buildingbody] \"{n}\": a tick {sum / 210:0.000} ms on average, {worst:0.00} ms at worst; moved {Vector3.Distance(pos, c.Pos):0.000} m");
            if (worst > 8)
                Fail($"\"{n}\": a tick took {worst:0.0} ms (8 ms budget)");
            if (Vector3.Distance(pos, c.Pos) > 0.05f || world.Bodies.Count != 1)
                Fail($"\"{n}\" moved {Vector3.Distance(pos, c.Pos):0.00} m or split ({world.Bodies.Count} bodies)");
            // A joined client: the body's Full, part by part.
            Construct? Copy(Construct of, out int bytes)
            {
                var w = new PacketWriter(1 << 20);
                ConstructNet.WriteFull(w, of, 1);
                bytes = w.Length;
                var r = new PacketReader(w.Span[1..]);
                var client = new ConstructWorld();
                ConstructNet.Read(ref r, client, 0);
                return client.Get(of.Id);
            }
            var copy = Copy(c, out var size);
            var same = copy != null && copy.PartCount == c.PartCount && Enumerable.Range(0, c.PartCount).All(i => copy.DefOf(i).Name == c.DefOf(i).Name && Vector3.Distance(copy.Parts[i].Pos, c.Parts[i].Pos) < 0.006f);
            Console.WriteLine($"[buildingbody] \"{n}\": a joined client's copy {(same ? "matches" : "DIFFERS")} ({size / 1024.0:0.0} KB)");
            if (!same)
                Fail($"\"{n}\": the client's copy differs");
            // A save names each part: every name read back to its part.
            var unread = Enumerable.Range(0, c.PartCount).Select(i => c.DefOf(i)).Distinct().Count(d => !ReferenceEquals(ConstructParts.Find(d.Name), d));
            if (unread > 0)
                Fail($"\"{n}\": {unread} part names don't read back as their parts");
            // A block shot to nothing: a ghost where it was, and a new one fitted there.
            var hit = Enumerable.Range(0, c.PartCount).FirstOrDefault(i => c.DefOf(i).Role == PartRole.Frame && c.DefOf(i).Name.Contains("(box ") && c.DefOf(i).Name.Contains(" wall "), -1);
            if (hit >= 0)
            {
                var def = c.DefOf(hit);
                var spot = c.Parts[hit].Pos;
                world.DamagePart(c, hit, def.Health * 10 + 1000, out _, raw: true);
                if (c.Dirty)
                    c.Rebuild();
                var ghost = c.Plans?.Find(p => p.Def == def && p.Pos == spot);
                Console.WriteLine($"[buildingbody] \"{n}\": a wall block shot to nothing: {(ghost != null ? "a ghost where it was" : "NO GHOST")}, {c.PartCount} parts, {world.Bodies.Count} bodies");
                if (ghost == null)
                    Fail($"\"{n}\": a breached block left no ghost");
                else if (!Fit(world, c, def, spot))
                    Fail($"\"{n}\": a new block fitted at the breach didn't take its ghost off");
            }
            world.Clear();
            // As a plot: every block a ghost, a peg at its corner.
            var w2 = new ConstructWorld();
            var job2 = new ConstructBuild.GroundJob(w2, bp);
            while (!job2.Step(VehicleSpawner.SliceMs))
            {
            }
            if (job2.Join(ground, 0, out _) is not { } plot)
            {
                Fail($"\"{n}\": the plot wasn't built");
                continue;
            }
            var ghosts = BuildingBody.ToPlot(w2, plot);
            for (var k = 0; k < 60; k++)
                w2.Step(World.Query, World.TickDt);
            Console.WriteLine($"[buildingbody] \"{n}\" as a plot: {ghosts} ghosts, {plot.PartCount} part(s) ({plot.DefOf(0).Name}), anchored {plot.Anchored}; {ConstructPlans.Note(plot)}");
            if (ghosts != parts || plot.PartCount != 1 || !plot.Anchored)
                Fail($"\"{n}\": the plot has {ghosts} ghosts of {parts} and {plot.PartCount} parts, anchored {plot.Anchored}");
            var pc = Copy(plot, out var psize);
            if (pc?.Plans?.Count != plot.Plans?.Count)
                Fail($"\"{n}\": the client's plot has {pc?.Plans?.Count ?? 0} ghosts of {plot.Plans?.Count ?? 0}");
            else
                Console.WriteLine($"[buildingbody] \"{n}\": a joined client's plot has its {pc!.Plans!.Count} ghosts ({psize / 1024.0:0.0} KB)");
            if (ConstructPlans.SaveBytes(plot) is { } bytes)
            {
                var back = new ConstructWorld().Create(Vector3.Zero, Quaternion.Identity, 1)!;
                ConstructPlans.LoadBytes(back, bytes);
                if (back.Plans?.Count != plot.Plans?.Count)
                    Fail($"\"{n}\": the save's PLAN block read back {back.Plans?.Count ?? 0} of {plot.Plans?.Count} ghosts");
                else
                    Console.WriteLine($"[buildingbody] \"{n}\": the save's PLAN block, {bytes.Length / 1024.0:0.0} KB, reads back its {back.Plans!.Count} ghosts");
            }
            // A few blocks fitted at their ghosts, foundations first, as the attach tool lands them.
            var fitted = 0;
            for (var k = 0; k < 3 && plot.Plans is { Count: > 0 } pl; k++)
                if (Fit(w2, plot, pl[0].Def, pl[0].Pos))
                    fitted++;
            Console.WriteLine($"[buildingbody] \"{n}\": {fitted} block(s) fitted at their ghosts, {plot.Plans?.Count ?? 0} left");
            if (fitted < 3)
                Fail($"\"{n}\": only {fitted} of 3 blocks fitted took their ghosts off");
            w2.Clear();
            _ = refusedBefore;
        }
        Console.WriteLine($"[buildingbody] DONE: {fails} failure(s)");
        return fails;
    }

    /// <summary>A loose block made beside the body and merged in exactly at its ghost (as a socket attach lands a part): true when the ghost came off.</summary>
    private static bool Fit(ConstructWorld world, Construct c, ConstructPartDef def, Vector3 spot)
    {
        var loose = world.Create(c.Pos + new Vector3(0, 20, 0), Quaternion.Identity);
        if (loose == null || world.AddPart(loose, def, Vector3.Zero, 0) < 0)
            return false;
        loose.Rebuild();
        var held = c.Plans?.Count ?? 0;
        var plan = new JoinPlan { Other = loose, Turn = 0, Offset = spot, Seg = 0 };
        var before = c.PartCount;
        if (!world.MergeAt(c, plan))
        {
            Console.WriteLine($"[buildingbody] couldn't merge {def.Name}: {world.CanMerge(c, loose)}");
            return false;
        }
        ConstructBuild.AutoLink(world, c, before);
        c.Rebuild();
        ConstructPlans.Settle(c);
        return (c.Plans?.Count ?? 0) == held - 1;
    }
}
