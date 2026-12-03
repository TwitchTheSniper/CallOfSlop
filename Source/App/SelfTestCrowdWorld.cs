using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--crowd-world-check [--map Tangle] [--crowd 5000,20000] [--seconds S] [--at LAT,LON] [--cap N] [--fill]</c>: headless, the crowd tier on a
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
        _cwMix = args.Any(a => a.Equals("--mix", StringComparison.OrdinalIgnoreCase));
        _cwFill = args.Any(a => a.Equals("--fill", StringComparison.OrdinalIgnoreCase));
        _cwEarth = args.Any(a => a.Equals("--earthworks", StringComparison.OrdinalIgnoreCase));
        _cwDitch = float.TryParse(After("--ditch"), inv, out var dr) ? Math.Clamp(dr, 8f, 60f) : 18f;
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
        if (_cwFill)
        {
            // (--fill: a wider promote range, so the cap fills before the measure. At 22 m only about 100 fit round one
            // person, and the cap was never reached: 2026-12-02.)
            g.ZRules.Crowd.PromoteRange = 70f;
            g.ZRules.Crowd.DemoteRange = 90f;
        }
        GravityFrames.Frame(me.Position, out var right, out _, out var north);
        var spot = ConstructWorld.Ground(World.Query, me.Position + north * 90f);
        me.Yaw = me.RenderYaw = GravityFrames.YawOf(me.Position, spot - me.Position); // (looking at the group: what is seen wakes first)
        string? why;
        if (_cwMix && map.Sandbox?.Wilds is { Biomes.Count: > 0 } wilds)
        {
            // Every biome row's cast, a share each (as surges past the cap queue them: GameSandboxWilds.cs), so the crowd
            // carries as many types as it can and the rest rise as walkers.
            var rows = wilds.Biomes.Where(b => b.CastKeys.Count > 0).ToList();
            for (var k = 0; k < rows.Count; k++)
                g.SelfTestQueueCrowdCast(spot, size / rows.Count + (k == 0 ? size % rows.Count : 0), rows[k]);
            why = $"queued as the casts of {rows.Count} biome rows";
        }
        else
            why = g.SandboxSpawnRequest(me, SbSpawnKind.Zombies, BotDifficulty.Normal, SbLoadKind.Class, 0, 0, size, spot);
        Line($"{size}: host at {me.Position.X:F0},{me.Position.Y:F0},{me.Position.Z:F0}; asked for {size} zombies 90 m north: {why ?? "queued"}");
        // The window laid and the group in.
        var waited = 0;
        var wall0 = Stopwatch.GetTimestamp();
        // (Until 60 s of real time: the window waits for the tiles' worker, which runs in real time while the ticks here run
        // uncapped, so a tick count alone ran out before it on a busy box.)
        while (Stopwatch.GetElapsedTime(wall0).TotalSeconds < 60 && g.Crowd.Total + g.Horde.Count < size * 9 / 10)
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

        // --earthworks: the ring ditch and bank, dug now the window is in (it is patched, the fields laid again).
        if (_cwEarth)
        {
            var patches0 = g.Crowd.WindowDugPatches;
            var t0 = Stopwatch.GetTimestamp();
            var dug = CrowdDigRing(g, pl, me.Position, out var banks);
            var digMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            double worst = 0, worstJit = 0;
            for (var k = 0; k < 30; k++)
            {
                // (this thread's CPU less the JIT's: the first tick on dug ground compiles the code that reads it, 50 ms on the 2-core box, once a run)
                var j0 = System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds;
                var c0 = SelfTest.ThreadCpu.NowMs();
                g.Update(now += 1 / 60.0, 1 / 60f);
                var jit = System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds - j0;
                worst = Math.Max(worst, SelfTest.ThreadCpu.NowMs() - c0 - jit);
                worstJit += jit;
            }
            Line($"  earthworks: a ditch {_cwDitch:F0} m round the host ({dug} scoops) and a bank inside ({banks} fills) in {digMs:F0} ms; the window patched {g.Crowd.WindowDugPatches - patches0} digs ({g.Crowd.WindowDugCells} cells), worst tick after {worst:F1} ms of CPU less JIT ({worstJit:F0} ms of JIT in those ticks)");
            if (g.Crowd.WindowDugPatches == patches0)
                Bad("the crowd window wasn't patched for the ditch");
            var cutOff = 0;
            for (var k = 0; k < 64; k++)
            {
                var a = MathF.PI * 2 * k / 64;
                GravityFrames.Frame(me.Position, out var rr, out _, out var nn);
                var wr = me.Position + rr * (MathF.Cos(a) * _cwDitch) + nn * (MathF.Sin(a) * _cwDitch);
                var lw = g.Crowd.Frame.ToLocal(wr);
                if (!g.Crowd.Walkable(lw.X, lw.Z) || g.Crowd.Frame.ToLocal(pl.GroundUnder(wr)).Y < g.Crowd.Frame.ToLocal(me.Position).Y - 3f)
                    cutOff++;
            }
            Line($"  the ditch's floor under {cutOff} of 64 points round the ring is 3 m or more under the host's feet (or a wall)");
        }

        // --fill: the individuals reach the cap (or a minute of real time goes by) before the measure.
        if (_cwFill)
        {
            var want = g.CrowdIndividualCap * 9 / 10;
            var fill0 = Stopwatch.GetTimestamp();
            var fillTicks = 0;
            while (Stopwatch.GetElapsedTime(fill0).TotalSeconds < 60 && g.Horde.Count(z => z.State != ZState.Dead) < want)
            {
                g.Update(now += 1 / 60.0, 1 / 60f);
                fillTicks++;
            }
            var got = g.Horde.Count(z => z.State != ZState.Dead);
            Line($"  fill: {got} of {g.CrowdIndividualCap} individuals awake after {fillTicks} ticks ({Stopwatch.GetElapsedTime(fill0).TotalSeconds:F1} s real)");
            if (got < want)
                Bad($"the individuals didn't fill the cap ({got} of {want})");
        }

        // The crowd hunts the host.
        var ticks = (int)(seconds * World.TickRate);
        var tickMs = new double[ticks];
        double crowdMs = 0;
        var alloc0 = 0L;
        var warm = Math.Min(World.TickRate * 3, ticks / 3);
        var promoted0 = g.Crowd.Promoted;
        var nearest0 = CrowdNearest(g, me.Position);
        var slowN = 0;
        long awakeSum = 0;
        var samples = 0;
        var awakeMin = int.MaxValue;
        for (var k = 0; k < ticks; k++)
        {
            if (k == warm)
            {
                g.ZAiMs = 0;
                g.ZAiTicks = 0;
                alloc0 = GC.GetAllocatedBytesForCurrentThread();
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
                if ((k & 15) == 0)
                {
                    var a = 0;
                    foreach (var z in g.Horde)
                        if (z.State != ZState.Dead)
                            a++;
                    awakeSum += a;
                    samples++;
                    awakeMin = Math.Min(awakeMin, a);
                }
            }
        }
        var alloc = (GC.GetAllocatedBytesForCurrentThread() - alloc0) / Math.Max(1, ticks - warm);
        // Where it allocates, by mark: a second of ticks after the measure (the marks' own clocks cost the movers a share of a
        // tick, terrain brief P: they were on while the ticks above were timed).
        AllocProfile.Reset();
        AllocProfile.On = true;
        for (var k = 0; k < World.TickRate; k++)
            g.Update(now += 1 / 60.0, 1 / 60f);
        AllocProfile.Stop();
        AllocProfile.On = false;
        Line($"  B a tick by mark: {AllocProfile.Top(6, World.TickRate)}");
        var sorted = tickMs.Skip(warm).OrderBy(x => x).ToArray();
        var nearest = CrowdNearest(g, me.Position);
        var alive = g.Horde.Count(z => z.State != ZState.Dead);
        Line($"  {seconds} s: tick mean {sorted.Average():F2} ms, p95 {sorted[(int)(sorted.Length * 0.95)]:F2} ms, worst {sorted[^1]:F2} ms; the crowd's own {crowdMs / Math.Max(1, ticks - warm):F2} ms a tick,; {g.CrowdIndividualCap} individuals at most; {alloc} B a tick after warm-up");
        Line($"  awake while measured: mean {awakeSum / (double)Math.Max(1, samples):F0}, least {(awakeMin == int.MaxValue ? 0 : awakeMin)} individuals");
        if (_cwEarth)
        {
            var (ia, ip, im) = CrowdInside(g, me.Position, _cwDitch - 4f);
            int inDitch = 0, still = 0;
            var hu = GravityFrames.UpAt(me.Position);
            foreach (var z in g.Horde)
            {
                if (z.State == ZState.Dead)
                    continue;
                if (Vector3.Dot(z.Position - me.Position, hu) < -2.5f)
                    inDitch++;
                if (z.Sim.Velocity.LengthSquared() < 0.04f)
                    still++;
            }
            Line($"  awake at the end: {inDitch} down in the ditch (2.5 m or more under the host's feet), {still} standing still");
            if (ia > 0 || ip > 0 || im > 0)
                Bad("zombies got inside the ditch");
            Line($"  inside the ditch at the end: {ia} awake, {ip} particles, {im} in the mass; held at an edge {g.ZEdgeHolds} times, {g.ZGapLeaps} leaps over it, {g.ZHoldSkips} mover steps skipped standing, {g.ZFieldClimbs} climbs asked, {g.ZFreeClimbs} climbs; fields laid again for digs {g.ZFlow.DugRelays}");
        }
        Line($"  fields: {g.ZFlow.LaidCount} laid, {g.ZFlow.Solves} solves; worst tick {g.ZFlow.WorstMs:F2} ms (lay {g.ZFlow.WorstLay:F2}, tile {g.ZFlow.WorstTile:F2}, solve {g.ZFlow.WorstSolve:F2}); {g.ZFlow.DugPatches} patches; solving {g.ZFlow.SolveMs:F0} ms, laying {g.ZFlow.LayMs:F0} ms in all; dig notes {g.DugNotes.Seq}; the zombies' tick {g.ZAiMs / Math.Max(1, g.ZAiTicks):F2} ms on average while measured");
        Line($"  types: {CrowdKindsLine(g)}");
        if (KindsOutOfStep(g) is { } bad0)
            Bad(bad0);
        Line($"  woken {g.Crowd.Promoted - promoted0}, put back {g.Crowd.Demoted}; {alive} individuals, {g.Crowd.Count} particles, {g.Crowd.MassTotal} in the mass; nearest particle {nearest0:F0} m at the start, {nearest:F0} m at the end");
        if (g.Crowd.Promoted == promoted0 && alive == 0)
            Bad("no crowd zombie woke near the host");
        // The roar (thread F of the wilds: the Sandbox's crowds are heard): its voices in the window's frame, put back on the world.
        var roarAt = g.Roar.Sounding > 0 ? g.Crowd.Frame.ToWorld(g.Roar.At[0]) : default;
        Line($"  roar: {g.Roar.Picks} picks, {g.Roar.Sounding} voices sounding; the first {(g.Roar.Sounding > 0 ? $"{Vector3.Distance(roarAt, me.Position):F0} m from the host, {pl.Altitude(roarAt):F1} m over the ground" : "none")}");
        if (g.Roar.Sounding > 0 && MathF.Abs(pl.Altitude(roarAt)) > 15)
            Bad("the crowd's roar sounds far off the ground (its frame not applied)");
        if (nearest > nearest0 && alive == 0)
            Bad("the crowd didn't close in");

        // The host walks off: the window is laid again round them, the crowd carried across.
        var total0 = g.Crowd.Total + g.Horde.Count(z => z.State != ZState.Dead);
        var moves0 = g.Crowd.WindowMoves;
        var to = ConstructWorld.Ground(World.Query, me.Position + right * 260f);
        me.Teleport(to + GravityFrames.UpAt(to) * 0.05f);
        var wait = 0;
        g.Crowd.WindowWorstStepMs = 0;
        var wall1 = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(wall1).TotalSeconds < 60 && g.Crowd.WindowMoves == moves0)
        {
            g.Update(now += 1 / 60.0, 1 / 60f);
            wait++;
        }
        var total1 = g.Crowd.Total + g.Horde.Count(z => z.State != ZState.Dead);
        Line($"  types after the move: {CrowdKindsLine(g)}");
        if (KindsOutOfStep(g) is { } bad)
            Bad(bad);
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
        var same = pic.Kinds.N == g.Crowd.Kinds.N;
        for (var k = 0; k < pic.Kinds.N && same; k++)
            same = pic.Kinds.Type[k] == g.Crowd.Kinds.Type[k] && Math.Abs(pic.Kinds.Share[k] - g.Crowd.Kinds.Share[k]) <= 1;
        Line($"  client's types: {pic.Kinds.N} ({string.Join(", ", Enumerable.Range(0, pic.Kinds.N).Select(k => $"{g.ZRules.TypeAt(pic.Kinds.Type[k]).Key} {pic.Kinds.Share[k]}/255"))})");
        if (!same)
            Bad("the client's types aren't the host's");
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
    private static bool _cwFill, _cwEarth;
    private static float _cwDitch;

    /// <summary>
    /// --earthworks (terrain brief J): a ring ditch <see cref="_cwDitch"/> m round the host, about 6 m wide and 6 m deep
    /// (through the 3 m of dirt into stone, which holds a face), and a dirt bank 2 m high 6 m inside it, dug through
    /// <c>Game.Dig</c> once the crowd's window is in, so the window is patched and the fields laid again as in play.
    /// </summary>
    private static int CrowdDigRing(Game g, Planetoid pl, Vector3 host, out int fills)
    {
        GravityFrames.Frame(host, out var right, out var up, out var north);
        var ops = 0;
        fills = 0;
        var r = _cwDitch;
        var n = (int)MathF.Ceiling(MathF.PI * 2 * r / 1.5f);
        for (var k = 0; k < n; k++)
        {
            var a = MathF.PI * 2 * k / n;
            var p = host + right * (MathF.Cos(a) * r) + north * (MathF.Sin(a) * r);
            var gr = pl.GroundUnder(p + up * 20f);
            var u = GravityFrames.UpAt(gr);
            if (g.Dig(new DigOp(DigKind.Scoop, gr - u * 1f, 3f)) > 0)
                ops++;
            if (g.Dig(new DigOp(DigKind.Scoop, gr - u * 4.2f, 2.6f)) > 0)
                ops++;
        }
        var rb = r - 6f;
        var nb = (int)MathF.Ceiling(MathF.PI * 2 * rb / 1.2f);
        for (var k = 0; k < nb; k++)
        {
            var a = MathF.PI * 2 * k / nb;
            var p = host + right * (MathF.Cos(a) * rb) + north * (MathF.Sin(a) * rb);
            var gr = pl.GroundUnder(p + up * 20f);
            if (g.Dig(new DigOp(DigKind.FillDirt, gr + GravityFrames.UpAt(gr) * 0.4f, 1.5f)) > 0)
                fills++;
        }
        return ops;
    }

    /// <summary>Zombies inside a flat radius of the host: individuals awake, the crowd's particles, and the mass (by its cells' middles).</summary>
    private static (int Awake, int Particles, int Mass) CrowdInside(Game g, Vector3 host, float radius)
    {
        int a = 0, p = 0, m = 0;
        GravityFrames.Frame(host, out var right, out _, out var north);
        foreach (var z in g.Horde)
            if (z.State != ZState.Dead)
            {
                var d = z.Position - host;
                var x = Vector3.Dot(d, right);
                var y = Vector3.Dot(d, north);
                if (x * x + y * y < radius * radius)
                {
                    a++;
                    Line($"    inside: {z.Kind.Label} at {MathF.Sqrt(x * x + y * y):F1} m, {Vector3.Dot(d, GravityFrames.UpAt(host)):F1} up, state {z.State}, climb {z.Kind.ClimbHeight}, pounce {z.Kind.PounceRange}");
                }
            }
        var l = g.Crowd.Frame.ToLocal(host);
        for (var i = 0; i < g.Crowd.Count; i++)
            if ((g.Crowd.X[i] - l.X) * (g.Crowd.X[i] - l.X) + (g.Crowd.Z[i] - l.Z) * (g.Crowd.Z[i] - l.Z) < radius * radius)
                p++;
        for (var c = 0; c < g.Crowd.MassCount.Length; c++)
            if (g.Crowd.MassCount[c] > 0)
            {
                var w = g.Crowd.Frame.ToLocal(g.Crowd.Frame.ToWorld(g.Crowd.MassCentre(c)));
                if ((w.X - l.X) * (w.X - l.X) + (w.Z - l.Z) * (w.Z - l.Z) < radius * radius)
                    m += g.Crowd.MassCount[c];
            }
        return (a, p, m);
    }
    private static bool _cwMix;

    /// <summary>The crowd's types: each slot's count (particles and mass), and the individuals' types.</summary>
    internal static string CrowdKindsLine(Game g)
    {
        var k = g.Crowd.Kinds;
        var crowd = string.Join(", ", Enumerable.Range(0, k.N).Select(s => $"{g.ZRules.TypeAt(k.Type[s]).Key} {g.Crowd.KindTotal(s)}"));
        var ind = string.Join(", ", g.Horde.Where(z => z.State != ZState.Dead).GroupBy(z => z.Type).OrderBy(x => x.Key).Select(x => $"{g.ZRules.TypeAt(x.Key).Key} {x.Count()}"));
        return $"crowd {(crowd == "" ? "none" : crowd)}; awake {(ind == "" ? "none" : ind)}";
    }

    /// <summary>Do the mass's counts by type add up to its counts (each cell and in all)?</summary>
    private static string? KindsOutOfStep(Game g)
    {
        var c = g.Crowd;
        if (c.MassKind.Length == 0)
            return c.Kinds.N > 1 && c.MassTotal > 0 ? "the crowd carries types but the mass keeps no counts of them" : null;
        long sum = 0;
        for (var cell = 0; cell < c.MassCount.Length; cell++)
        {
            var n = 0;
            for (var s = 0; s < CrowdKinds.Max; s++)
                n += c.MassKind[cell * CrowdKinds.Max + s];
            if (n != c.MassCount[cell])
                return $"mass cell {cell}: {c.MassCount[cell]} zombies, {n} by type";
            sum += n;
        }
        var totals = 0;
        for (var s = 0; s < CrowdKinds.Max; s++)
            totals += c.MassKindTotal[s];
        return sum != c.MassTotal || totals != c.MassTotal ? $"the mass holds {c.MassTotal}, {sum} by cell type counts, {totals} by type totals" : null;
    }

    private static float CrowdNearest(Game g, Vector3 at)
    {
        var l = g.Crowd.Frame.ToLocal(at);
        var best = float.MaxValue;
        for (var i = 0; i < g.Crowd.Count; i++)
            best = MathF.Min(best, MathF.Sqrt((g.Crowd.X[i] - l.X) * (g.Crowd.X[i] - l.X) + (g.Crowd.Z[i] - l.Z) * (g.Crowd.Z[i] - l.Z)));
        return best;
    }
}
