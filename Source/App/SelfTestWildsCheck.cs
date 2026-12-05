using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--wilds-check [--map Tangle] [--at LAT,LON] [--seconds S]</c> (<c>--nests</c>: the nests instead, SelfTestWildsNests.cs): headless, a map's wild zombies (GameSandboxWilds.cs)
/// round a host standing still (immune) on a planetoid, at the pole, 700 m off it and at a jungle spot (or the one named), a shot at
/// three quarters of the run (a noise surge). Per spot:
/// the trunks (a shot meets one, a body inside one is blocked, a walk into one stops at it), then S game seconds (60
/// unless named) of the wilds: zombies raised and sent away, how many reached the host, how many stood stuck, the
/// fields (laid, solved, blocked and reachable cells), the server tick (mean, 95th percentile, worst) and the fields'
/// share of it, bytes allocated a tick. Writes <c>wildscheck.log</c> next to the self-test log; nothing else is touched.
/// </summary>
public static partial class SelfTest
{
    public static int WildsCheck(string[] args)
    {
        string? After(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var seconds = double.TryParse(After("--seconds"), System.Globalization.CultureInfo.InvariantCulture, out var s) ? Math.Clamp(s, 5, 300) : 60;
        var mapName = After("--map") ?? "Tangle";
        _wcCap = int.TryParse(After("--cap"), out var cap) ? cap : 0;
        _wcBase = After("--base");
        _wcBaseOff = float.TryParse(After("--base-off"), System.Globalization.CultureInfo.InvariantCulture, out var bo) ? bo : 40f;
        var spots = new List<(float Lat, float Lon)> { (89.9f, 0), (87.5f, 0), (30, 60) }; // (the pole is in the landing's safe ring; 87.5 is 700 m out)
        if (After("--at") is { } at && at.Split(',') is [var la, var lo]
            && float.TryParse(la, System.Globalization.CultureInfo.InvariantCulture, out var lat) && float.TryParse(lo, System.Globalization.CultureInfo.InvariantCulture, out var lon))
            spots = [(lat, lon)];
        Brutal.GlfwApi.Glfw.Init(); // (the clock only)
        SavePaths.UseFolder(SelfTestSaveFolder, "self-test");
        BlueprintStore.ReadOnly = true;
        NavBake.Enabled = false;
        MapBake.Enabled = false;
        MapBake.CacheWrites = false;
        var failed = 0;
        using (_log = new StreamWriter(AppFolders.LogPath("wildscheck.log"), false))
        {
            Line($"Call of Slop wilds check {DateTime.Now}: {seconds} s a spot on {mapName}");
            if (Maps.Find(mapName) is not { } map || map.Planetoid == null || map.Sandbox?.Wilds == null)
            {
                Line($"no planetoid map {mapName} with wilds");
                return 1;
            }
            map.RestoreProps();
            World.SetMap(map);
            if (args.Any(a => a.Equals("--nests", StringComparison.OrdinalIgnoreCase)))
                failed += WildsNests(map, After("--seconds") != null ? seconds : 90); // (the nests instead: SelfTestWildsNests.cs)
            else
                foreach (var (la2, lo2) in spots)
                    failed += WildsSpot(map, la2, lo2, seconds);
            Line(failed == 0 ? "DONE" : $"DONE, {failed} problem(s)");
        }
        return failed;
    }

    private static int _wcCap;
    private static string? _wcBase; // (--base NAME [--base-off M]: a blueprint standing M m (40) beside the host: held ground, GameSandboxHeld.cs)
    private static float _wcBaseOff;

    private static int WildsSpot(Map map, float lat, float lon, double seconds)
    {
        var problems = 0;
        void Bad(string why)
        {
            Line($"  PROBLEM: {why}");
            problems++;
        }
        var now = 0.0;
        using var g = ModeGame(0, GameMode.Sandbox, map.Id);
        var pl = map.Planetoid!;
        float la = lat * MathF.PI / 180, lo = lon * MathF.PI / 180;
        var dir = new Vector3(MathF.Cos(la) * MathF.Sin(lo), MathF.Sin(la), MathF.Cos(la) * MathF.Cos(lo));
        var feet = ConstructWorld.Ground(World.Query, pl.Center + dir * (float)pl.Radius);
        if (SpawnHost(g, ref now, feet + GravityFrames.UpAt(feet) * 0.05f) is not { } me)
        {
            Line($"{lat},{lon}: no local player");
            return 1;
        }
        if (_wcCap > 0)
            g.ZRules.Crowd.IndividualCap = _wcCap; // (--cap: a small individual cap, so a surge passes it and its rest goes to the crowd)
        Line($"{lat},{lon}: host at {me.Position.X:F0},{me.Position.Y:F0},{me.Position.Z:F0}, {pl.Altitude(me.Position):F2} m over the ground");
        Construct? baseBody = null;
        if (_wcBase != null)
        {
            // A base beside the host (held ground): built on the ground 40 m to their right, anchored as set down.
            GravityFrames.Frame(feet, out var br, out _, out _);
            var bg = ConstructWorld.Ground(World.Query, feet + br * _wcBaseOff);
            var bp = ConstructBuild.FindBlueprint(_wcBase);
            var t0b = Stopwatch.GetTimestamp();
            baseBody = bp == null ? null : ConstructBuild.BuildOnGround(g.Constructs, bp, bg, 0, out var why);
            if (baseBody == null)
            {
                Line($"  no base: the blueprint \"{_wcBase}\" {(bp == null ? "isn't there" : "doesn't build")}");
                return 1;
            }
            baseBody.Anchored = baseBody.Pinned = true;
            Line($"  base {_wcBase}: {g.Constructs.Bodies.Count} bodies, {baseBody.PartCount} parts in its main one, {(baseBody.LocalMax - baseBody.LocalMin).Length():F0} m across, built in {Stopwatch.GetElapsedTime(t0b).TotalSeconds:F1} s");
        }
        // The trunks: the nearest one round the host.
        var shapes = new List<ContactShape>();
        for (var ring = 8f; ring <= 40f && shapes.Count == 0; ring += 8f)
            pl.Flora?.GatherTrunks(feet - new Vector3(ring), feet + new Vector3(ring), shapes);
        var trunk = shapes.OrderBy(t => Vector3.DistanceSquared(t.Box.Center, feet)).Select(t => (Obb?)t.Box).FirstOrDefault();
        if (trunk is { } tb)
        {
            var up = tb.AxisY;
            var foot = tb.Center - up * tb.Half.Y;
            var r = MathF.Max(tb.Half.X, tb.Half.Z);
            GravityFrames.Frame(foot, out var right, out _, out _);
            var eye = foot + up * 1.5f + right * 6f;
            var hitOk = World.Query.Raycast(eye, -right, 8f, QueryFilter.Shots, out var hit);
            var blocked = World.Blocked(foot + up * 0.1f);
            // A walk into it from 4 m: the body stops on its side.
            var start = ConstructWorld.Ground(World.Query, foot + right * 4f);
            var ms = new MoveState { Position = start + GravityFrames.UpAt(start) * 0.02f, Grounded = true };
            var yaw = GravityFrames.YawOf(ms.Position, foot - ms.Position);
            var cmd = new InputCmd { Buttons = Buttons.Forward, Yaw = yaw, SpeedPct = 100 };
            var closest = float.MaxValue;
            for (var t = 0; t < 120; t++)
            {
                World.Simulate(ref ms, cmd);
                var v = ms.Position - foot;
                v -= up * Vector3.Dot(v, up);
                closest = MathF.Min(closest, v.Length());
            }
            Line($"  trunk {r * 2:F2} m thick, {tb.Half.Y * 2:F0} m tall, {Vector3.Distance(foot, feet):F0} m from the host: shot {(hitOk ? $"{hit.Kind} at {hit.Distance:F2} m" : "missed")}, body inside blocked {blocked}, a walk into it came within {closest:F2} m of its axis");
            if (!hitOk || hit.Kind != ShapeKind.Trunk)
                Bad("a shot at a trunk didn't meet it");
            if (!blocked)
                Bad("a body inside a trunk isn't blocked");
            if (closest < r + World.PlayerRadius * 0.8f)
                Bad("a walk went into a trunk");
        }
        else
            Line("  no trunk within 40 m");
        // The wilds.
        Perf.SetOn(true);
        var ticks = (int)(seconds * World.TickRate);
        var tickMs = new double[ticks];
        double flowMs = 0;
        var reached = new HashSet<ushort>();
        var lastPos = new Dictionary<ushort, (Vector3 P, double T)>();
        var stuck = new HashSet<ushort>();
        var minNear = float.MaxValue;
        var seenIds = new HashSet<ushort>();
        var noiseMost = 0f;
        var risenHeld = 0;
        var alloc0 = 0L;
        for (var k = 0; k < ticks; k++)
        {
            if (k == World.TickRate * 3)
            {
                alloc0 = GC.GetAllocatedBytesForCurrentThread();
                AllocProfile.Reset();
                AllocProfile.On = true;
                g.ZFlow.WorstMs = g.ZFlow.WorstLay = g.ZFlow.WorstTile = g.ZFlow.WorstSolve = 0; // (warm: the first field's JIT and cold caches left out)
            }
            if (k == ticks * 3 / 4)
                g.WildNoise(me, now); // (a shot: a row with a noise surge surges round the host)
            if (k == ticks / 2)
            {
                // Half-way the host steps 30 m on (as if walking), so a field is laid again round them, warm.
                GravityFrames.Frame(me.Position, out var mr, out _, out _);
                var to = ConstructWorld.Ground(World.Query, me.Position + mr * 30f);
                me.Teleport(to + GravityFrames.UpAt(to) * 0.05f);
            }
            var t0 = Stopwatch.GetTimestamp();
            g.Update(now += 1 / 60.0, 1 / 60f);
            tickMs[k] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            flowMs += g.ZFlow.LastMs;
            if (k % 60 == 0)
                noiseMost = MathF.Max(noiseMost, g.NoiseAt[me.Id]);
            if (baseBody != null && k % 600 == 0)
                Line($"  t {k / 60} s: base noise now {MachineNoise.Now(g.Constructs, baseBody, now):F1}, level {baseBody.NoiseLevel:F1}, host {g.NoiseAt[me.Id]:F1}, waves {g.NoiseWaves}");
            g.ZFlow.LastMs = 0;
            foreach (var z in g.Horde)
            {
                if (z.State == ZState.Dead)
                    continue;
                var d = Vector3.Distance(z.Position, me.Position);
                minNear = MathF.Min(minNear, d);
                if (seenIds.Add(z.Id) && z.SbWild && g.HeldAt(z.Position))
                {
                    risenHeld++; // (a new wild zombie standing on held ground: it rose there)
                    Line($"  rose on held ground: {g.ZRules.TypeAt(z.Type).Key} {z.Id}, lurk {z.Lurk}, {d:F0} m from the host, state {z.State}, held structures taken now {g.HeldTakenCount} of {g.HeldStructures}, tick {k}");
                }
                if (d < 2.2f)
                    reached.Add(z.Id);
                if (!lastPos.TryGetValue(z.Id, out var lp))
                    lastPos[z.Id] = (z.Position, now);
                else if (now - lp.T >= 5)
                {
                    if (Vector3.Distance(lp.P, z.Position) < 1f && d > 6f && z.State == ZState.Chase && z.Lurk == ZombieLurk.None) // (one lying in wait stands still on purpose: ZombiesAmbush.cs)
                        stuck.Add(z.Id);
                    lastPos[z.Id] = (z.Position, now);
                }
            }
        }
        var alloc = (GC.GetAllocatedBytesForCurrentThread() - alloc0) / Math.Max(1, ticks - World.TickRate * 3);
        AllocProfile.Stop();
        AllocProfile.On = false;
        Line($"  B a tick by mark: {AllocProfile.Top(8, ticks - World.TickRate * 3)}");
        Perf.SetOn(false);
        var sorted = tickMs.OrderBy(x => x).ToArray();
        var alive = g.Horde.Count(z => z.State != ZState.Dead);
        var (blockedCells, reachedCells, ready) = g.ZFlow.Stats(me.Id);
        Line($"  wilds: {g.WildRaised} raised, {g.WildGone} sent away, {alive} alive at the end; {reached.Count} reached the host (nearest {minNear:F1} m), {stuck.Count} stood stuck 5 s or more");
        Line($"  fields: {g.ZFlow.LaidCount} laid, {g.ZFlow.Solves} solves; the host's {(ready ? $"{blockedCells} of {CurvedFlow.N * CurvedFlow.N} cells blocked, {reachedCells} reachable" : "not in use")}; {flowMs / ticks:F3} ms a tick, worst {g.ZFlow.WorstMs:F2} ms (laying {g.ZFlow.WorstLay:F2}, a tile {g.ZFlow.WorstTile:F2}, a solve {g.ZFlow.WorstSolve:F2})");
        Line($"  tick mean {tickMs.Average():F2} ms, p95 {sorted[(int)(ticks * 0.95)]:F2} ms, worst {sorted[^1]:F2} ms; {alloc} B a tick after the first 3 s");
        var w = map.Sandbox!.Wilds!;
        var names = pl.Biomes?.List.Select(b => b.Name).ToList() ?? [];
        var byBiome = string.Join(", ", g.WildByBiome.Select((n, i) => (n, i)).Where(t => t.n > 0)
            .Select(t => $"{(t.i == 0 ? "no biome" : names.ElementAtOrDefault(t.i - 1) ?? $"#{t.i}")} {t.n}"));
        var byType = string.Join(", ", g.WildByType.Select((n, i) => (n, i)).Where(t => t.n > 0).Select(t => $"{g.ZRules.TypeAt(t.i).Key} {t.n}"));
        var quiet = string.Join(", ", g.WildQuietCount.Select((n, i) => (n, i)).Where(t => t.n > 0).Select(t => $"{(WildQuiet)t.i} {t.n}"));
        Line($"  a shot at 3/4 of the run: {(g.WildSurgeWanted > 0 ? $"a surge wanted {g.WildSurgeWanted} past the individual cap, {g.WildCrowdRaised} queued into the crowd; the crowd holds {g.Crowd.Total} ({CrowdKindsLine(g)})" : "no surge past the individual cap")}");
        Line($"  risings by biome: {(byBiome == "" ? "none" : byBiome)}; by type: {(byType == "" ? "none" : byType)}; tries refused: {(quiet == "" ? "none" : quiet)}");
        if (baseBody != null)
        {
            Line($"  held ground: {g.HeldStructures} structures in {g.HeldPasses} passes (cells laid {g.HeldLaid} times), {g.HeldTakenCount} taken; {g.HeldMoved} tries moved out, {g.HeldSeenCount} refused as seen; {risenHeld} rose on held ground; held tick mean {g.HeldMsSum / ticks:F4} ms, worst {g.HeldMsWorst:F3} ms");
            var running = 0;
            var runningNames = new List<string>();
            for (var i = 0; i < baseBody.PartCount; i++)
                if (MachineNoise.PartNoise(baseBody, i) > 0 && MachineNoise.Running(g.Constructs, baseBody, i, now))
                {
                    running++;
                    runningNames.Add(baseBody.DefOf(i).Name);
                }
            Line($"  running: {string.Join(", ", runningNames.GroupBy(n => n).Select(x => $"{x.Key} x{x.Count()}"))}");
            Line($"  machine noise: the base {MachineNoise.Now(g.Constructs, baseBody, now):F1} now ({running} noisy parts running of {baseBody.NoiseN}), level {baseBody.NoiseLevel:F1}; the host's noise at most {noiseMost:F1}; {g.NoiseWaves} wave(s) of {g.NoiseWaveTries} due, {g.NoiseWaveZombies} zombies in them");
            if (g.HeldTakenCount == 0)
                Bad("the base held no ground");
            if (risenHeld > 0)
                Bad("a wild zombie rose on held ground");
        }
        var lurked = string.Join(", ", g.WildLurked.Select((n, i) => (n, i)).Where(t => t.n > 0).Select(t => $"{(ZombieLurk)t.i} {t.n} (woke {g.WildWoke[t.i]})"));
        Line($"  lying in wait (ZombiesAmbush.cs): {(lurked == "" ? "none" : lurked)}; {g.WildDrops} drop(s) from a perch");
        var safe = WildsGround.InSafe(w, pl, dir.X, dir.Y, dir.Z);
        if (safe)
        {
            Line("  the host stands in a safe circle: nothing may rise round them");
            if (g.WildRaised > 0)
                Bad("a wild zombie rose round a host inside a safe circle");
        }
        else
        {
            if (g.WildRaised == 0 && g.WildQuietCount[(int)WildQuiet.Mask] + g.WildQuietCount[(int)WildQuiet.Biome] < 10)
                Bad("no wild zombie rose");
            if (g.WildRaised > 0 && reached.Count == 0)
                Bad("no zombie reached the host");
        }
        if (alive > 0 && stuck.Count * 3 > Math.Max(alive, 3))
            Bad("a third or more of the zombies stood stuck");
        return problems;
    }
}
