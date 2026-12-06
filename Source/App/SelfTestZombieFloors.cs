using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--zombie-planet-check --floors [--blueprint NAME] [--place NAME]</c> (survival brief Q2, P2: woken walkers stood still on the
/// depot hall's floor): a building with <c>"sleepers"</c> (the Tangle Depot by default) built on a planetoid's named place as a site
/// start builds it, its sleepers laid prone, the host stood among them on the floor; then each woken at once. Every walker must close
/// on the host and swing within 10 s. A line a second per walker (state, speed, distance, height over the host) goes in the log.
/// Then the same with the host stepping about (a few metres a second, as a person backing off does). Not a self-test section.
/// </summary>
public static partial class SelfTest
{
    private static int FloorScenes(Map map, Planetoid pl, string[] args)
    {
        string? After(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var name = After("--blueprint") ?? "Tangle Depot";
        var place = After("--place") ?? "start.warehouse";
        if (ConstructBuild.FindBlueprint(name) is not { } bp || bp.Sleepers.Count == 0)
        {
            Line($"floors: no blueprint {name} with sleepers");
            return 1;
        }
        if (!pl.Place(place, out var dir))
        {
            Line($"floors: no place {place} on {map.Name}");
            return 1;
        }
        _floorSeconds = double.TryParse(After("--seconds"), System.Globalization.CultureInfo.InvariantCulture, out var fs) ? fs : 12;
        _floorNoTarget = args.Any(a => a.Equals("--no-target", StringComparison.OrdinalIgnoreCase));
        _floorSwitch = args.Any(a => a.Equals("--switch", StringComparison.OrdinalIgnoreCase));
        _floorAt = After("--host") is { } ha && ha.Split(',') is [var hx, var hz] ? new Vector2(float.Parse(hx, System.Globalization.CultureInfo.InvariantCulture), float.Parse(hz, System.Globalization.CultureInfo.InvariantCulture)) : null;
        _floorNear = float.TryParse(After("--near"), System.Globalization.CultureInfo.InvariantCulture, out var fn) ? fn : 0;
        var problems = 0;
        if (args.Any(a => a.Equals("--noise", StringComparison.OrdinalIgnoreCase)))
        {
            map.Sandbox!.Wilds = _floorWilds;
            return NoiseScene(map, pl, After("--minutes") is { } nm ? double.Parse(nm, System.Globalization.CultureInfo.InvariantCulture) : 10);
        }
        if (args.Any(a => a.Equals("--real", StringComparison.OrdinalIgnoreCase)))
        {
            map.Sandbox!.Wilds = _floorWilds;
            return RealStartScene(map, pl);
        }
        if (args.Any(a => a.Equals("--wilds", StringComparison.OrdinalIgnoreCase)))
            map.Sandbox!.Wilds = _floorWilds; // (the map's own wilds on, as in play)
        problems += FloorScene(map, pl, bp, dir, moving: false);
        problems += FloorScene(map, pl, bp, dir, moving: true);
        return problems;
    }

    internal static SandboxWilds? _floorWilds;
    internal static double _floorSeconds = 12;
    internal static bool _floorNoTarget, _floorSwitch;
    internal static Vector2? _floorAt;
    internal static float _floorNear;

    private static int FloorScene(Map map, Planetoid pl, ConstructBuild.Blueprint bp, Vector3 dir, bool moving)
    {
        var now = 0.0;
        var g0 = ConstructWorld.Ground(World.Query, pl.Center + Vector3.Normalize(dir) * (float)(pl.Radius + pl.MaxHeight + 50));
        if (PlanetGame(map, ref now, g0 + GravityFrames.UpAt(g0) * 200f) is not var (g, me))
            return 1;
        using (g)
        {
            var c = ConstructBuild.BuildOnGround(g.Constructs, bp, g0, 0, out var why, beside: false);
            if (c == null)
            {
                Line($"floors: {bp.Name} doesn't build: {why}");
                return 1;
            }
            if (c.Dirty)
                c.Rebuild();
            // As a site start stands it (GameSiteStart.cs): its floor on the highest ground under its footprint.
            var min = c.LocalMin;
            var max = c.LocalMax;
            var mid = new Vector3((min.X + max.X) * 0.5f, 0, (min.Z + max.Z) * 0.5f);
            var rot = c.Rot;
            var ex = Vector3.Transform(Vector3.UnitX, rot);
            var ez = Vector3.Transform(Vector3.UnitZ, rot);
            var up = Vector3.Transform(Vector3.UnitY, rot);
            g.Constructs.Remove(c, quiet: true);
            var top = 0f;
            for (var i = -1; i <= 1; i++)
                for (var j = -1; j <= 1; j++)
                    top = MathF.Max(top, (ConstructWorld.Ground(World.Query, g0 + ex * (i * (max.X - min.X) * 0.5f) + ez * (j * (max.Z - min.Z) * 0.5f)) - pl.Center).Length());
            c = ConstructBuild.BuildOnGround(g.Constructs, bp, g0, 0, out why, beside: false)!;
            c.Pos = g0 + up * (top - (g0 - pl.Center).Length()) - Vector3.Transform(new Vector3(mid.X, min.Y - 0.02f, mid.Z), rot);
            c.PrevPos = c.NetPos = c.NetFromPos = c.Pos;
            c.NetHistReset();
            c.Rebuild();
            var loose = ConstructBuild.SpawnBeside(g.Constructs, c, bp);
            var centre = Vector3.Zero;
            foreach (var (at, _) in bp.Sleepers)
                centre += at;
            centre /= bp.Sleepers.Count;
            if (_floorAt is { } fa)
                centre = new Vector3(fa.X, centre.Y, fa.Y);
            else if (_floorSwitch)
                for (var i = 0; i < c.PartCount; i++)
                    if (c.DefOf(i).Name == "Bakelite Switch")
                        centre = c.Parts[i].Pos with { Y = centre.Y };
            var hostAt = c.ToWorld(centre + new Vector3(0, 0.1f, 0));
            me.Teleport(hostAt);
            Step(g, ref now, 1, () => { });
            hostAt = me.Position;
            var zs = new List<Zombie>();
            foreach (var (at, type) in bp.Sleepers)
                if (g.CheckSpawnLurker(c.ToWorld(at), type, ZombieLurk.Prone, now) is { } z)
                    zs.Add(z);
            Line($"floors{(moving ? ", the host stepping about" : "")}: {bp.Name} at {(c.Pos - pl.Center).Length() - pl.Radius:F1} m, {loose.Count} loose bodies, the host on its floor at {centre.X:F1},{centre.Z:F1} {Vector3.Distance(me.Position, hostAt):F2} m from where stood; {zs.Count} of {bp.Sleepers.Count} sleepers laid, "
                 + string.Join(", ", zs.Select(z => $"{Vector3.Distance(z.Position, me.Position):F1} m")));
            foreach (var z in zs)
                g.CheckWakeLurker(z, _floorNoTarget ? null : me, now);
            var t0 = now;
            var swungAt = new double[zs.Count];
            Array.Fill(swungAt, -1);
            var nextLine = 1.0;
            Step(g, ref now, _floorSeconds, () =>
            {
                var t = now - t0;
                if (moving)
                    me.Teleport(hostAt + ex * (2.5f * MathF.Sin((float)t * 0.8f)) + ez * (1.5f * MathF.Cos((float)t * 0.5f)) + up * 0.02f); // (a person walking about a few metres)
                for (var i = 0; i < zs.Count; i++)
                    if (swungAt[i] < 0 && zs[i].State == ZState.Attack)
                        swungAt[i] = t;
                if (t >= nextLine)
                {
                    nextLine += 1.0;
                    var cs = g.ZFlow.ConstructStats(me.Id, zs[0].Position);
                    Line($"  field: {cs.Under} cells under bodies, {cs.Walls} walls, sleeper 0 {cs.DistAt:F1} m by the field");
                    Line($"  {t:F0} s: " + string.Join("; ", zs.Select(z =>
                    {
                        var to = me.Position - z.Position;
                        return $"{z.State} {z.Sim.Velocity.Length():F1} m/s {Vector3.Distance(z.Position, me.Position):F1} m up {HordeFrame.Vert(to):F1} st{z.StuckStage}";
                    })));
                }
            });
            Line($"  field lay: worst slice {g.ZFlow.WorstLay:F2} ms, {g.ZFlow.LayMs:F1} ms in all, worst building slice {g.ZFlow.WorstCons:F2} ms; worst field tick {g.ZFlow.WorstMs:F2} ms");
            var problems = 0;
            for (var i = 0; i < zs.Count; i++)
                if (swungAt[i] < 0 || swungAt[i] > 10)
                {
                    Line($"  PROBLEM: sleeper {i} {(swungAt[i] < 0 ? "never swung" : $"swung only after {swungAt[i]:F1} s")}, {Vector3.Distance(zs[i].Position, me.Position):F1} m off at the end ({zs[i].State})");
                    problems++;
                }
                else
                    Line($"  sleeper {i} swung after {swungAt[i]:F1} s");
            return problems;
        }
    }

    /// <summary>The Tangle crash start as a survival host starts it (the opening builds the depot), the host stood inside by the genset, the genset switched on: its noise wakes the sleepers, which must then close and swing.</summary>
    private static int RealStartScene(Map map, Planetoid pl)
    {
        var now = 0.0;
        World.SetMap(map);
        using var g = new Game(NetPeer.Offline(), new Audio(), "SelfTest", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: map.Id) { MapVoteEnabled = false };
        g.SetSandboxSurvival(true); // (before the mode: setting it starts the world, and its opening builds the depot: EconomySimCheck.cs)
        g.SetStoryStart("TangleCrash");
        g.Mode = GameMode.Sandbox;
        if (SpawnHost(g, ref now, Vector3.Zero) is not { } me)
        {
            Line("real: no host");
            return 1;
        }
        Construct? c = null;
        foreach (var b in g.Constructs.Bodies)
            for (var i = 0; i < b.PartCount; i++)
                if (b.DefOf(i).Name == "Small Genset" && b.Anchored)
                    c = b;
        if (c == null)
        {
            Line("real: no depot built by the opening");
            return 1;
        }
        var host = _floorAt ?? new Vector2(25, 12);
        me.Teleport(c.ToWorld(new Vector3(host.X, 1.0f, host.Y)));
        Step(g, ref now, 2, () => { });
        var zs = g.Horde.Where(z => z.State != ZState.Dead).ToList();
        Line($"real: the depot is construct {c.Id}; the host at {host.X},{host.Y} ({(me.Position - pl.Center).Length() - pl.Radius:F1} m), {zs.Count} zombies laid: " + string.Join(", ", zs.Select(z => $"{z.Lurk} {Vector3.Distance(z.Position, me.Position):F1} m")));
        if (_floorNear > 0 && zs.Count > 0)
        {
            // (as the round-1 probe's "zlist R go D" stood the player: D m from the nearest, on the way from where they were)
            var z0 = zs.Where(z => z.Lurk != ZombieLurk.None).DefaultIfEmpty(zs[0]).MinBy(z => Vector3.Distance(z.Position, me.Position))!;
            var up = GravityFrames.UpAt(z0.Position);
            var back = me.Position - z0.Position;
            back -= up * Vector3.Dot(back, up);
            me.Teleport(z0.Position + Vector3.Normalize(back) * _floorNear + up * 0.1f);
            Step(g, ref now, 0.5, () => { });
            Line($"  the host stood {Vector3.Distance(me.Position, z0.Position):F1} m from the nearest sleeper ({z0.Lurk}/{z0.State})");
        }
        var sw = -1;
        for (var i = 0; i < c.PartCount && sw < 0; i++)
            if (c.DefOf(i).Name == "Bakelite Switch")
                sw = i;
        if (sw >= 0)
            c.Parts[sw].State |= 1;
        var t0 = now;
        var hits0 = g.SandboxZombieSwipes;
        var hp0 = me.Health;
        var woke = new double[zs.Count];
        var swung = new double[zs.Count];
        Array.Fill(woke, -1);
        Array.Fill(swung, -1);
        var nextLine = 2.0;
        var hostAt = me.Position;
        Step(g, ref now, _floorSeconds, () =>
        {
            var t = now - t0;
            for (var i = 0; i < zs.Count; i++)
            {
                if (woke[i] < 0 && zs[i].Lurk == ZombieLurk.None)
                    woke[i] = t;
                if (swung[i] < 0 && zs[i].State == ZState.Attack)
                    swung[i] = t;
            }
            if (t >= nextLine)
            {
                nextLine += 1.0;
                Line($"  {t:F0} s: noise {g.NoiseAt[me.Id]:F1}, host moved {Vector3.Distance(me.Position, hostAt):F1} m: " + string.Join("; ", zs.Select(z => $"{z.Lurk}/{z.State} {z.Sim.Velocity.Length():F1} m/s {Vector3.Distance(z.Position, me.Position):F1} m t{z.Target}")));
            }
        });
        Line($"  {g.SandboxZombieSwipes - hits0} swipes at the depot's parts; the host (immune) at {me.Health}/{hp0}");
        var problems = 0;
        for (var i = 0; i < zs.Count; i++)
        {
            Line($"  sleeper {i}: woke {(woke[i] < 0 ? "never" : $"at {woke[i]:F0} s")}, swung {(swung[i] < 0 ? "never" : $"at {swung[i]:F0} s ({swung[i] - woke[i]:F1} s after waking)")}");
            if (woke[i] >= 0 && (swung[i] < 0 || swung[i] - woke[i] > 10))
                problems++;
        }
        return problems;
    }

    /// <summary>
    /// <c>--floors --noise [--minutes M]</c> (brief Q2, P5): the crash start's depot with its genset on and the sleepers left alive, the
    /// host (immune) standing in the hall, for M game minutes: the noise level, the waves and their zombies a minute, day and night
    /// (the sun at the depot), and every zombie that reaches 30 m of the host. What a sentry reserve must cover.
    /// </summary>
    private static int NoiseScene(Map map, Planetoid pl, double minutes)
    {
        var now = 0.0;
        World.SetMap(map);
        using var g = new Game(NetPeer.Offline(), new Audio(), "SelfTest", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: map.Id) { MapVoteEnabled = false };
        g.SetSandboxSurvival(true);
        g.SetStoryStart("TangleCrash");
        g.Mode = GameMode.Sandbox;
        if (SpawnHost(g, ref now, Vector3.Zero) is not { } me)
            return 1;
        Construct? c = null;
        foreach (var b in g.Constructs.Bodies)
            for (var i = 0; i < b.PartCount; i++)
                if (b.DefOf(i).Name == "Small Genset" && b.Anchored)
                    c = b;
        if (c == null)
        {
            Line("noise: no depot");
            return 1;
        }
        var host = _floorAt ?? new Vector2(25, 12);
        var stand = c.ToWorld(new Vector3(host.X, 1.0f, host.Y));
        me.Teleport(stand);
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i).Name == "Bakelite Switch")
            {
                c.Parts[i].State |= 1;
                break;
            }
        Line($"noise: the depot's genset on, the host in the hall, {minutes:F0} game minutes (the sleepers left alive)");
        int w0 = 0, z0 = 0, tries0 = 0;
        var near = new HashSet<ushort>();
        var arrived = 0;
        var nightWaves = 0;
        var nightZombies = 0;
        var nightMinutes = 0;
        var t0 = now;
        for (var m = 0; m < (int)minutes; m++)
        {
            Step(g, ref now, 60, () =>
            {
                if (Vector3.DistanceSquared(me.Position, stand) > 1f)
                    me.Teleport(stand); // (stays put)
                foreach (var z in g.Horde)
                    if (z.State != ZState.Dead && z.SbWild && Vector3.DistanceSquared(z.Position, me.Position) < 30f * 30f && near.Add(z.Id))
                        arrived++;
            });
            var sun = g.Space is { } sp ? sp.Bubble.SunElevation(sp.Now, me.Position) : double.NaN;
            var night = sun < -6;
            var waves = g.NoiseWaves - w0;
            var zs = g.NoiseWaveZombies - z0;
            if (night)
            {
                nightMinutes++;
                nightWaves += waves;
                nightZombies += zs;
            }
            Line($"  {m + 1,3} min: sun {sun:F0} deg, noise {g.NoiseAt[me.Id]:F2}, {waves} wave(s) of {zs} zombie(s) ({g.NoiseWaveTries - tries0} tried); {arrived} wild ones within 30 m so far, {g.Horde.Count(z => z.State != ZState.Dead)} live");
            (w0, z0, tries0) = (g.NoiseWaves, g.NoiseWaveZombies, g.NoiseWaveTries);
        }
        foreach (var z in g.Horde.Where(z => z.State != ZState.Dead).OrderBy(z => Vector3.Distance(z.Position, me.Position)).Take(30))
            Line($"    #{z.Id} {(z.SbWild ? "wild" : "site")} {z.Lurk}/{z.State} {z.Speed} {z.Sim.Velocity.Length():F1} m/s {Vector3.Distance(z.Position, me.Position):F0} m, up {Vector3.Dot(me.Position - z.Position, GravityFrames.UpAt(me.Position)):F0}, wade {z.Wade:F2} t{z.Target} st{z.StuckStage}");
        Line($"noise: {g.NoiseWaves} waves of {g.NoiseWaveZombies} zombies in {minutes:F0} min ({nightMinutes} min of night: {nightWaves} waves of {nightZombies}); {arrived} reached 30 m of the host; quiet refusals {string.Join(", ", Enumerable.Range(0, g.WildQuietCount.Length).Where(i => g.WildQuietCount[i] > 0).Select(i => $"{(WildQuiet)i} {g.WildQuietCount[i]}"))}");
        return 0;
    }
}
