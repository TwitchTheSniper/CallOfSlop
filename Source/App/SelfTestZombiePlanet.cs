using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--zombie-planet-check [--map Tangle] [--seconds S] [--probe LAT,LON] [--ambush] [--earthworks]</c>: headless, single zombies on a planetoid's round ground against a
/// still host (immune), with the map's wilds off (brief B of the Tangle wilds: Sean 2026-12-02). Five scenes, each its own
/// game: a walker on a lake's shore with the host out on deep water (it must stop at the edge); a walker raised on deep
/// water with the host ashore (it must walk out); a walker across a river from the host (wades, or stops if deep); a
/// pouncer on the equator's side of the world (its leap must arc over the local ground, not along the world's +Y); a wall
/// climber at a rock's foot with the host on top. Writes <c>zombieplanet.log</c> next to the self-test log; touches nothing else.
/// Then the ambushes (SelfTestZombieAmbush.cs; <c>--ambush</c> runs only those).
/// <c>--probe LAT,LON</c> instead prints a 60 m square of the water round that spot (. dry, ~ shallows, # deep).
/// Not a self-test section: run by hand.
/// </summary>
public static partial class SelfTest
{
    public static int ZombiePlanetCheck(string[] args)
    {
        string? After(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var seconds = double.TryParse(After("--seconds"), System.Globalization.CultureInfo.InvariantCulture, out var s) ? Math.Clamp(s, 5, 120) : 30;
        var mapName = After("--map") ?? "Tangle";
        Brutal.GlfwApi.Glfw.Init(); // (the clock only)
        SavePaths.UseFolder(SelfTestSaveFolder, "self-test");
        BlueprintStore.ReadOnly = true;
        NavBake.Enabled = false;
        MapBake.Enabled = false;
        MapBake.CacheWrites = false;
        var problems = 0;
        using (_log = new StreamWriter(AppFolders.LogPath("zombieplanet.log"), false))
        {
            Line($"Call of Slop zombie planet check {DateTime.Now}: {seconds} s a scene on {mapName}");
            if (Maps.Find(mapName) is not { Planetoid: { } pl } map || map.Sandbox == null)
            {
                Line($"no planetoid map {mapName} with a sandbox section");
                return 1;
            }
            map.RestoreProps();
            World.SetMap(map);
            if (After("--probe") is { } pr && pr.Split(',') is [var pa, var pb])
            {
                var c = GroundAt(pl, DirOf(float.Parse(pa, System.Globalization.CultureInfo.InvariantCulture), float.Parse(pb, System.Globalization.CultureInfo.InvariantCulture)) * (float)pl.Radius);
                GravityFrames.Frame(c, out var pe, out _, out var pn);
                for (var j = -15; j <= 15; j++)
                {
                    var row = new System.Text.StringBuilder();
                    for (var i = -15; i <= 15; i++)
                    {
                        var d = pl.WaterDepth(GroundAt(pl, c - pl.Center + pe * (i * 2f) + pn * (j * 2f)));
                        row.Append(d < 0 ? '.' : d > CurvedFlow.DeepWater ? '#' : '~');
                    }
                    Line(row.ToString());
                }
                return 0;
            }
            var wilds = map.Sandbox.Wilds;
            _floorWilds = wilds;
            map.Sandbox.Wilds = null; // (only the zombies each scene raises)
            try
            {
                if (args.Any(x => x.Equals("--floors", StringComparison.OrdinalIgnoreCase)))
                {
                    problems += FloorScenes(map, pl, args); // (SelfTestZombieFloors.cs: only these)
                    Line(problems == 0 ? "DONE" : $"DONE, {problems} problem(s)");
                    return problems;
                }
                if (args.Any(x => x.Equals("--earthworks", StringComparison.OrdinalIgnoreCase)))
                    problems += EarthworksScenes(map, pl, seconds); // (SelfTestZombieEarthworks.cs: only these)
                else if (!args.Any(x => x.Equals("--ambush", StringComparison.OrdinalIgnoreCase)))
                {
                    problems += LakeScenes(map, pl, seconds);
                    problems += RiverScene(map, pl, seconds);
                    problems += PounceScene(map, pl, seconds);
                    problems += ClimbScene(map, pl, seconds);
                }
                if (!args.Any(x => x.Equals("--earthworks", StringComparison.OrdinalIgnoreCase)))
                    problems += AmbushScenes(map, pl, seconds); // (SelfTestZombieAmbush.cs; --ambush: only these)
            }
            finally
            {
                map.Sandbox.Wilds = wilds;
            }
            Line(problems == 0 ? "DONE" : $"DONE, {problems} problem(s)");
        }
        return problems;
    }

    private static Vector3 DirOf(float lat, float lon)
    {
        float la = lat * MathF.PI / 180, lo = lon * MathF.PI / 180;
        return new Vector3(MathF.Cos(la) * MathF.Sin(lo), MathF.Sin(la), MathF.Cos(la) * MathF.Cos(lo));
    }

    private static Vector3 GroundAt(Planetoid pl, Vector3 dir) => pl.GroundUnder(pl.Center + Vector3.Normalize(dir) * (float)pl.Radius);

    /// <summary>A game with the host standing at <paramref name="at"/> (immune), or null.</summary>
    private static (Game G, Player Me)? PlanetGame(Map map, ref double now, Vector3 at)
    {
        var g = ModeGame(0, GameMode.Sandbox, map.Id);
        if (SpawnHost(g, ref now, at + GravityFrames.UpAt(at) * 0.05f) is not { } me)
        {
            g.Dispose();
            return null;
        }
        return (g, me);
    }

    /// <summary>Steps <paramref name="seconds"/>, calling <paramref name="each"/> after every tick.</summary>
    private static void Step(Game g, ref double now, double seconds, Action each)
    {
        for (var t = 0.0; t < seconds; t += 1.0 / World.TickRate)
        {
            g.Update(now += 1.0 / World.TickRate, 1f / World.TickRate);
            each();
        }
    }

    private static int LakeScenes(Map map, Planetoid pl, double seconds)
    {
        var problems = 0;
        // The crater lake at 40, 60: out east from its middle to its shore, the first dry ground and the deep water inside it.
        var mid = DirOf(40, 60);
        GravityFrames.Frame(pl.Center + mid * (float)pl.Radius, out var east, out _, out _);
        Vector3? shore = null, deep = null, dry = null;
        for (var d = 100f; d < 900f; d += 2f)
        {
            var at = GroundAt(pl, mid * (float)pl.Radius + east * d);
            var depth = pl.WaterDepth(at);
            if (depth > 3f)
                deep = at;
            if (depth < 0 && deep != null)
            {
                shore = at;
                break;
            }
        }
        if (shore is not { } sh || deep is not { } dp)
        {
            Line("lake: no shore found east of 40, 60");
            return 1;
        }
        var inWater = GroundAt(pl, dp - pl.Center - east * 20f); // (20 m out from the last deep spot)
        dry = GroundAt(pl, sh - pl.Center + east * 25f);
        Line($"lake 40, 60: shore {Vector3.Distance(sh, pl.Center + mid * (float)pl.Radius):F0} m from its middle; deep water {pl.WaterDepth(inWater):F1} m 20 m in, dry ground {pl.WaterDepth(dry.Value):F1} 25 m out");

        // 1. The host on deep water, a walker ashore: it stops at the edge.
        var now = 0.0;
        if (PlanetGame(map, ref now, inWater) is var (g, me))
            using (g)
            {
                var z = g.CheckSpawnZombie(dry.Value, "walker", now);
                var deepest = -1f;
                var nearest = float.MaxValue;
                var deepTicks = 0;
                Step(g, ref now, seconds, () =>
                {
                    if (z == null || z.State == ZState.Dead)
                        return;
                    var dd = pl.WaterDepth(z.Position);
                    if (dd > CurvedFlow.DeepWater)
                        deepTicks++;
                    deepest = MathF.Max(deepest, dd);
                    nearest = MathF.Min(nearest, Vector3.Distance(z.Position, me.Position));
                });
                var endDepth = z == null ? -1 : pl.WaterDepth(z.Position);
                Line($"  host on deep water: the walker came within {nearest:F1} m, deepest water it was in {deepest:F2} m ({deepTicks / (float)World.TickRate:F1} s on deep water: a steep bank it slid or fell down), {endDepth:F2} m at the end; {g.ZWaterStops} steps refused at deep water");
                if (deepTicks > 5 * World.TickRate || endDepth > CurvedFlow.DeepWater)
                {
                    Line("  PROBLEM: a walker stayed on deep water");
                    problems++;
                }
            }
        // 1b. Forty along the shore with the host on deep water: the water's cost to the tick, every one of them at the edge.
        now = 0.0;
        if (PlanetGame(map, ref now, inWater) is var (gh, _))
            using (gh)
            {
                GravityFrames.Frame(sh, out var se, out _, out var sn);
                for (var i = 0; i < 40; i++)
                    gh.CheckSpawnZombie(GroundAt(pl, dry.Value - pl.Center + sn * ((i % 20 - 10) * 2.5f) + se * (i / 20 * 3f)), "walker", now);
                var ticks = new List<double>();
                for (var t = 0.0; t < seconds; t += 1.0 / World.TickRate)
                {
                    var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    gh.Update(now += 1.0 / World.TickRate, 1f / World.TickRate);
                    if (t > 3)
                        ticks.Add(System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                }
                ticks.Sort();
                var atEdge = gh.Horde.Count(z => z.State != ZState.Dead && pl.WaterDepth(z.Position) >= 0);
                Line($"  40 walkers on the shore, the host on deep water: tick mean {ticks.Average():F2} ms, p95 {ticks[(int)(ticks.Count * 0.95)]:F2}, worst {ticks[^1]:F2} after the first 3 s; {atEdge} stand in the water's edge at the end; {gh.ZWaterStops} stops");
            }
        // 2. A walker raised on deep water, the host ashore: it walks out.
        now = 0.0;
        if (PlanetGame(map, ref now, dry.Value) is var (g2, me2))
            using (g2)
            {
                var z = g2.CheckSpawnZombie(inWater, "walker", now);
                var outAt = -1.0;
                var nearest = float.MaxValue;
                var t0 = now;
                Step(g2, ref now, seconds, () =>
                {
                    if (z == null || z.State == ZState.Dead)
                        return;
                    if (outAt < 0 && pl.WaterDepth(z.Position) <= CurvedFlow.DeepWater)
                        outAt = now - t0;
                    nearest = MathF.Min(nearest, Vector3.Distance(z.Position, me2.Position));
                });
                Line($"  raised on deep water: out of it after {(outAt < 0 ? "never" : $"{outAt:F1} s")}, came within {nearest:F1} m of the host ashore; {g2.ZWaterEscapes} shore searches");
                if (outAt < 0)
                {
                    Line("  PROBLEM: a walker stayed on deep water");
                    problems++;
                }
            }
        return problems;
    }

    private static int RiverScene(Map map, Planetoid pl, double seconds)
    {
        // A river laid by path from 79.85, 30.42: across it half-way to its first point.
        var a = DirOf(79.85f, 30.42f);
        var b = DirOf(80.38f, 31.22f);
        var midDir = Vector3.Normalize(a + b);
        var at = pl.Center + midDir * (float)pl.Radius;
        var along = Vector3.Normalize((b - a) - midDir * Vector3.Dot(b - a, midDir));
        var across = Vector3.Cross(midDir, along);
        float first = float.NaN, last = float.NaN, deepest = -1;
        for (var d = -80f; d <= 80f; d += 1f)
        {
            var depth = pl.WaterDepth(GroundAt(pl, at - pl.Center + across * d));
            if (depth < 0)
                continue;
            if (float.IsNaN(first))
                first = d;
            last = d;
            deepest = MathF.Max(deepest, depth);
        }
        if (float.IsNaN(first))
        {
            Line("river 79.85, 30.42: no water across it");
            return 1;
        }
        var centre = (first + last) / 2;
        var half = (last - first) / 2;
        var hostAt = GroundAt(pl, at - pl.Center + across * (centre + half + 20));
        var zAt = GroundAt(pl, at - pl.Center + across * (centre - half - 20));
        Line($"river 79.85, 30.42: {last - first + 1:F0} m of water across, deepest {deepest:F2} m; the host and a walker {half * 2 + 40:F0} m apart either side");
        var now = 0.0;
        if (PlanetGame(map, ref now, hostAt) is not var (g, me))
            return 1;
        using (g)
        {
            var z = g.CheckSpawnZombie(zAt, "walker", now);
            var inWater = 0;
            var stood = -1f;
            var nearest = float.MaxValue;
            double reachedAt = -1, t0 = now;
            Step(g, ref now, seconds, () =>
            {
                if (z == null || z.State == ZState.Dead)
                    return;
                var dz = pl.WaterDepth(z.Position);
                if (dz >= 0)
                    inWater++;
                stood = MathF.Max(stood, dz);
                var d = Vector3.Distance(z.Position, me.Position);
                nearest = MathF.Min(nearest, d);
                if (reachedAt < 0 && d < 2.5f)
                    reachedAt = now - t0;
            });
            Line($"  the walker: {inWater / (float)World.TickRate:F1} s in water (deepest {stood:F2} m), came within {nearest:F1} m{(reachedAt >= 0 ? $", reached the host after {reachedAt:F1} s" : "")}; {g.ZWaterStops} steps refused");
            if (stood > CurvedFlow.DeepWater + 0.2f)
            {
                Line("  PROBLEM: a walker went onto deep water");
                return 1;
            }
            if (deepest <= CurvedFlow.DeepWater && reachedAt < 0)
            {
                Line("  PROBLEM: a wadeable river stopped the walker");
                return 1;
            }
        }
        return 0;
    }

    private static int PounceScene(Map map, Planetoid pl, double seconds)
    {
        // On the equator at 0, 90 the local up is the world's +X: a leap along +Y would go sideways along the ground.
        var problems = 0;
        foreach (var (lat, lon) in new[] { (0f, 90f), (0f, 270f), (-45f, 200f) })
        {
            var hostAt = GroundAt(pl, DirOf(lat, lon) * (float)pl.Radius);
            var now = 0.0;
            if (PlanetGame(map, ref now, hostAt) is not var (g, me))
                return problems + 1;
            using (g)
            {
                GravityFrames.Frame(hostAt, out var right, out var up, out _);
                var z = g.CheckSpawnZombie(GroundAt(pl, hostAt - pl.Center + right * 9f), "pouncer", now);
                float highest = 0, nearest = float.MaxValue;
                var inAir = 0;
                Step(g, ref now, Math.Min(seconds, 12), () =>
                {
                    if (z == null || z.State == ZState.Dead)
                        return;
                    if (z.PounceUntil > now)
                    {
                        inAir++;
                        highest = MathF.Max(highest, pl.Altitude(z.Position));
                    }
                    nearest = MathF.Min(nearest, Vector3.Distance(z.Position, me.Position));
                });
                Line($"pouncer at {lat}, {lon} (up {up.X:F2},{up.Y:F2},{up.Z:F2}): {g.ZPounces} leaps, {inAir / (float)World.TickRate:F2} s in the air, {highest:F2} m over the ground at most, came within {nearest:F1} m");
                if (g.ZPounces == 0 || highest < 0.2f || highest > 3.5f || nearest > 2.5f)
                {
                    Line("  PROBLEM: no leap, or not an arc over the local ground, or it never reached the host");
                    problems++;
                }
            }
        }
        return problems;
    }

    private static int ClimbScene(Map map, Planetoid pl, double seconds)
    {
        // A wall of ground 3 to 12 m high (an outcrop's or a karst tower's side, round 40, 60 and 30, 80) with a top flat
        // enough to stand on: the host on top, the climber at its foot.
        Vector3? top = null, foot = null;
        foreach (var (lat, lon) in new[] { (40.3f, 60.4f), (30f, 80f), (-20f, 150f), (10f, 260f), (60f, 200f), (82f, 35f), (-5f, 200f), (41f, 59f) })
        {
            var c = GroundAt(pl, DirOf(lat, lon) * (float)pl.Radius);
            GravityFrames.Frame(c, out var east, out var up, out var north);
            for (var j = -100; j <= 100 && top == null; j++)
                for (var i = -100; i <= 100 && top == null; i++)
                {
                    var lo = GroundAt(pl, c - pl.Center + east * (i * 3f) + north * (j * 3f));
                    if (pl.WaterDepth(lo) >= 0)
                        continue;
                    var hi = GroundAt(pl, lo - pl.Center + east * 2.5f);
                    var rise = Vector3.Dot(hi - lo, up); // (along the one up: a few metres apart)
                    if (rise is < 3.5f or > 13f)
                        continue;
                    var on = GroundAt(pl, lo - pl.Center + east * 5f);
                    var back = GroundAt(pl, lo - pl.Center - east * 0.6f); // (at the wall's foot, facing it)
                    if (MathF.Abs(Vector3.Dot(on - hi, up)) > 1f || MathF.Abs(Vector3.Dot(back - lo, up)) > 1f || World.Blocked(on + up * 0.05f) || World.Blocked(back + up * 0.05f))
                        continue;
                    var flat = true; // (a top to stand on: level within half a metre two metres round)
                    foreach (var o in new[] { east * 2f, north * 2f, -north * 2f })
                        flat &= MathF.Abs(Vector3.Dot(GroundAt(pl, on - pl.Center + o) - on, up)) < 0.8f;
                    foreach (var o in new[] { -east * 1.5f }) // (and a foot to stand at)
                        flat &= MathF.Abs(Vector3.Dot(GroundAt(pl, back - pl.Center + o) - back, up)) < 0.8f;
                    if (!flat)
                        continue;
                    top = on;
                    foot = back;
                }
            if (top != null)
                break;
        }
        if (top is not { } tp || foot is not { } ft)
        {
            Line("climber: no wall of ground 3-12 m high with a standing top round the spots tried");
            return 0;
        }
        var now = 0.0;
        if (PlanetGame(map, ref now, tp) is not var (g, me))
            return 1;
        using (g)
        {
            var z = g.CheckSpawnZombie(ft, "climber", now);
            var cu = GravityFrames.UpAt(ft);
            var cw = Vector3.Normalize((tp - ft) - cu * Vector3.Dot(tp - ft, cu));
            Line($"  climber {z?.Kind.Key} climb {z?.Kind.ClimbHeight}; a ray at 1 m to the wall meets it at {World.Query.Raycast(ft + cu, cw, 5f, QueryFilter.Navigation):F2} m (terrain only {World.Query.Raycast(ft + cu, cw, 5f, new QueryFilter(QueryLayers.Terrain)):F2})");
            var nearest = float.MaxValue;
            var hostDrop = 0f;
            Step(g, ref now, seconds, () =>
            {
                hostDrop = MathF.Max(hostDrop, Vector3.Dot(tp - me.Position, cu));
                if (z == null || z.State == ZState.Dead)
                    return;
                nearest = MathF.Min(nearest, Vector3.Distance(z.Position, me.Position));
            });
            Line($"  the host went down from the top by {hostDrop:F2} m at most");
            Line($"climber: the host on a rock {Vector3.Dot(tp - ft, GravityFrames.UpAt(tp)):F1} m over the climber's feet; {g.ZFreeClimbs} climbs started, {g.ZFreeClimbOver} over the top, came within {nearest:F1} m");
            if (g.ZFreeClimbs == 0 || nearest > 2.5f)
            {
                Line("  PROBLEM: the climber never got up to the host");
                return 1;
            }
        }
        return 0;
    }
}
