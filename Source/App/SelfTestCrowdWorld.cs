using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--crowd-world-check [--map Tangle] [--crowd 5000,20000] [--seconds S] [--at LAT,LON]</c>: headless, the crowd tier on a
/// round world (HordeCrowd.Window.cs, docs/sandbox/MASS-HORDE.md "On round worlds"). Per size: a host (immune) stands on
/// the planet, a group of that size is asked for through the Spawn tab 90 m off, and the check reports the window's
/// build (ticks, ms, worst slice, the put-in), how long the group waited, then S game seconds (20 unless named) of the
/// crowd hunting the host: the server tick (mean, 95th percentile, worst), the crowd's own tick, bytes allocated a tick,
/// zombies woken and put back, how near the crowd came. Then the host walks 260 m off and the window is laid again round
/// them with the crowd carried across (counts kept), and a client reads a keyframe (the window's origin, the cells'
/// total). Writes <c>crowdworld.log</c> next to the self-test log; nothing else is touched.
/// </summary>
public static partial class SelfTest
{
    public static int CrowdWorldCheck(string[] args)
    {
        string? After(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var seconds = double.TryParse(After("--seconds"), inv, out var s) ? Math.Clamp(s, 3, 300) : 20;
        var mapName = After("--map") ?? "Tangle";
        _cwCap = int.TryParse(After("--cap"), out var cap) ? cap : 0;
        var sizes = (After("--crowd") ?? "5000,20000").Split(',').Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 64).ToArray();
        float lat = 30, lon = 60;
        if (After("--at") is { } at && at.Split(',') is [var la, var lo])
        {
            float.TryParse(la, inv, out lat);
            float.TryParse(lo, inv, out lon);
        }
        Brutal.GlfwApi.Glfw.Init(); // (the clock only)
        SavePaths.UseFolder(SelfTestSaveFolder, "self-test");
        BlueprintStore.ReadOnly = true;
        NavBake.Enabled = false;
        MapBake.Enabled = false;
        MapBake.CacheWrites = false;
        var failed = 0;
        using (_log = new StreamWriter(AppFolders.LogPath("crowdworld.log"), false))
        {
            Line($"Call of Slop crowd world check {DateTime.Now}: {string.Join(", ", sizes)} on {mapName} at {lat}, {lon}, {seconds} s each");
            if (Maps.Find(mapName) is not { } map || map.Planetoid == null || map.Sandbox == null)
            {
                Line($"no Sandbox planetoid map {mapName}");
                return 1;
            }
            map.RestoreProps();
            World.SetMap(map);
            foreach (var n in sizes)
                failed += CrowdWorldRun(map, n, lat, lon, seconds);
            Line(failed == 0 ? "DONE" : $"DONE, {failed} problem(s)");
        }
        return failed;
    }

    private static int CrowdWorldRun(Map map, int size, float lat, float lon, double seconds)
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
            Line($"{size}: no local player");
            return 1;
        }
        g.SandboxZombieCap = Game.SpawnZombieMax;
        if (_cwCap > 0)
            g.ZRules.Crowd.IndividualCap = _cwCap; // (--cap: the individual tier's cap, measured)
        GravityFrames.Frame(me.Position, out var right, out _, out var north);
        var spot = ConstructWorld.Ground(World.Query, me.Position + north * 90f);
        me.Yaw = me.RenderYaw = GravityFrames.YawOf(me.Position, spot - me.Position); // (looking at the group: what is seen wakes first)
        var why = g.SandboxSpawnRequest(me, SbSpawnKind.Zombies, BotDifficulty.Normal, SbLoadKind.Class, 0, 0, size, spot);
        Line($"{size}: host at {me.Position.X:F0},{me.Position.Y:F0},{me.Position.Z:F0}; asked for {size} zombies 90 m north: {why ?? "queued"}");
        // The window laid and the group in.
        var waited = 0;
        var wall0 = Stopwatch.GetTimestamp();
        while (waited < 60 * 60 && g.Crowd.Total + g.Horde.Count < size * 9 / 10)
        {
            g.Update(now += 1 / 60.0, 1 / 60f);
            waited++;
        }
        Line($"  in after {waited} ticks, {Stopwatch.GetElapsedTime(wall0).TotalSeconds:F1} s of real time (the tiles' worker runs in real time): {g.Crowd.Count} particles, {g.Crowd.MassTotal} in the mass, {g.Horde.Count} individuals; window {(g.Crowd.Windowed ? "on" : "OFF")}: "
            + $"laid over {g.Crowd.WindowBuildTicks} ticks, {g.Crowd.WindowBuildMs:F0} ms, worst slice {g.Crowd.WindowWorstStepMs:F2} ms less JIT (phase {g.Crowd.WindowWorstPhase}), put in {g.Crowd.WindowInstallMs:F2} ms; {g.Crowd.FlowCells} flow cells, {g.Crowd.Bytes / 1024} KB");
        Line($"  tiles' worker: started after {g.Crowd.WindowGround?.WarmStartDelayMs:F0} ms, took {g.Crowd.WindowGround?.WarmMs:F0} ms");
        Line($"  phases (ms): heights {g.Crowd.WindowPhaseMs[0]:F0}, trunks {g.Crowd.WindowPhaseMs[1]:F0}, cells {g.Crowd.WindowPhaseMs[2]:F0}, neighbours {g.Crowd.WindowPhaseMs[3]:F0}, put in {g.Crowd.WindowPhaseMs[4]:F0}");
        if (!g.Crowd.Windowed)
        {
            Bad("no crowd window");
            return problems;
        }
        if (g.Crowd.Total < size * 9 / 10)
            Bad($"only {g.Crowd.Total} of {size} went into the crowd");
        if (g.Crowd.WindowWorstStepMs > 8)
            Bad($"a window slice took {g.Crowd.WindowWorstStepMs:F2} ms");
        var walls = 0;
        for (var z = -490f; z < 490f; z += 10f)
            for (var x = -490f; x < 490f; x += 10f)
                if (!g.Crowd.Walkable(x, z))
                    walls++;
        Line($"  walls: {walls} of {98 * 98} sampled cells (trunks, rocks, deep water)");

        // The crowd hunts the host.
        var ticks = (int)(seconds * World.TickRate);
        var tickMs = new double[ticks];
        double crowdMs = 0;
        var alloc0 = 0L;
        var warm = Math.Min(World.TickRate * 3, ticks / 3);
        var promoted0 = g.Crowd.Promoted;
        var nearest0 = CrowdNearest(g, me.Position);
        var slowN = 0;
        for (var k = 0; k < ticks; k++)
        {
            if (k == warm)
            {
                alloc0 = GC.GetAllocatedBytesForCurrentThread();
                AllocProfile.Reset();
                AllocProfile.On = true;
                crowdMs = 0;
            }
            var ms0 = g.Crowd.TickMs;
            var t0 = Stopwatch.GetTimestamp();
            g.Update(now += 1 / 60.0, 1 / 60f);
            tickMs[k] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            if (tickMs[k] > 8 && k >= warm && slowN++ < 5)
                Line($"  slow tick {k}: {tickMs[k]:F1} ms (crowd {g.Crowd.TickMs - ms0:F1} ms, flow builds {g.Crowd.FlowBuilds}, JIT {System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds:F0} ms so far)");
            if (k >= warm)
            {
                crowdMs += g.Crowd.TickMs - ms0;
            }
        }
        var alloc = (GC.GetAllocatedBytesForCurrentThread() - alloc0) / Math.Max(1, ticks - warm);
        AllocProfile.Stop();
        AllocProfile.On = false;
        Line($"  B a tick by mark: {AllocProfile.Top(6, ticks - warm)}");
        var sorted = tickMs.Skip(warm).OrderBy(x => x).ToArray();
        var nearest = CrowdNearest(g, me.Position);
        var alive = g.Horde.Count(z => z.State != ZState.Dead);
        Line($"  {seconds} s: tick mean {sorted.Average():F2} ms, p95 {sorted[(int)(sorted.Length * 0.95)]:F2} ms, worst {sorted[^1]:F2} ms; the crowd's own {crowdMs / Math.Max(1, ticks - warm):F2} ms a tick,; {g.CrowdIndividualCap} individuals at most; {alloc} B a tick after warm-up");
        Line($"  woken {g.Crowd.Promoted - promoted0}, put back {g.Crowd.Demoted}; {alive} individuals, {g.Crowd.Count} particles, {g.Crowd.MassTotal} in the mass; nearest particle {nearest0:F0} m at the start, {nearest:F0} m at the end");
        if (g.Crowd.Promoted == promoted0 && alive == 0)
            Bad("no crowd zombie woke near the host");
        if (nearest > nearest0 && alive == 0)
            Bad("the crowd didn't close in");

        // The host walks off: the window is laid again round them, the crowd carried across.
        var total0 = g.Crowd.Total + g.Horde.Count(z => z.State != ZState.Dead);
        var moves0 = g.Crowd.WindowMoves;
        var to = ConstructWorld.Ground(World.Query, me.Position + right * 260f);
        me.Teleport(to + GravityFrames.UpAt(to) * 0.05f);
        var wait = 0;
        g.Crowd.WindowWorstStepMs = 0;
        while (wait < 60 * 60 && g.Crowd.WindowMoves == moves0)
        {
            g.Update(now += 1 / 60.0, 1 / 60f);
            wait++;
        }
        var total1 = g.Crowd.Total + g.Horde.Count(z => z.State != ZState.Dead);
        var o = g.Crowd.Frame.ToLocal(me.Position);
        Line($"  walked 260 m: a new window after {wait} ticks ({g.Crowd.WindowBuildTicks} laying, worst slice {g.Crowd.WindowWorstStepMs:F2} ms in phase {g.Crowd.WindowWorstPhase}, put in {g.Crowd.WindowInstallMs:F2} ms); host {MathF.Sqrt(o.X * o.X + o.Z * o.Z):F0} m from its middle; "
            + $"zombies {total0} before, {total1} after, {g.Crowd.WindowHeld} held at an edge");
        if (g.Crowd.WindowMoves == moves0)
            Bad("the window didn't follow the host");
        if (Math.Abs(total1 - total0) > total0 / 50 + 5)
            Bad("zombies were lost or made moving the window");

        // A client's picture: the keyframe's window.
        g.CrowdCount();
        var view = new Game.CrowdNetView();
        var w = new PacketWriter(32 * 1024);
        g.WriteZCrowdFor(w, view, me.Position);
        g.SelfTestReadCrowd(w.Span);
        var pic = g.CrowdSeen;
        Line($"  client keyframe: {w.Length} B, window {(pic.Frame.On ? "on" : "OFF")} at {Vector3.Distance(pic.Frame.O, g.Crowd.Frame.O):F3} m from the host's, {pic.Total} zombies in its cells");
        if (!pic.Frame.On || Vector3.Distance(pic.Frame.O, g.Crowd.Frame.O) > 0.01f)
            Bad("the client's picture has no window, or another one");
        var steps = 0;
        while (pic.GroundForDrawing(out var waiting) == null || waiting)
        {
            if (++steps > 3000)
                break;
            if (pic.Ground is { Warmed: false })
                Thread.Sleep(10); // (real time for the worker making the planet's tiles)
        }
        Line($"  client's window ground laid in {steps} frames ({pic.Ground?.Ms ?? 0:F0} ms)");
        pic.Clear();
        return problems;
    }

    private static int _cwCap;

    private static float CrowdNearest(Game g, Vector3 at)
    {
        var l = g.Crowd.Frame.ToLocal(at);
        var best = float.MaxValue;
        for (var i = 0; i < g.Crowd.Count; i++)
            best = MathF.Min(best, MathF.Sqrt((g.Crowd.X[i] - l.X) * (g.Crowd.X[i] - l.X) + (g.Crowd.Z[i] - l.Z) * (g.Crowd.Z[i] - l.Z)));
        return best;
    }
}
