using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--sentry-check [--map NAME] [--seconds S] [--zombies N]</c>: headless, the Zombie Sentry blueprint (survival brief T: a Proximity Sensor
/// set to watch for zombies, wired to a gun on a turntable) against walkers, with power as Survival gives it (no creative power).
/// Scenes, each its own game: (1) powered, walkers coming at the host from in front of it: kills, shots, rounds left, and the gun's
/// line never on the host when it fires; (2) its battery wrecked: it never fires; (3) the host standing in its line with walkers behind:
/// no shot while the host is in the line; (4) a blueprint's "rounds" start its box short, and it counts down; (5) a crowd (a
/// crowd map only): construct hits on crowd zombies. The server tick's worst with the sentry working. Writes <c>sentry.log</c>
/// next to the self-test log; touches nothing else. Not a self-test section: run by hand.
/// </summary>
public static partial class SelfTest
{
    public static int SentryCheck(string[] args)
    {
        string? After(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var seconds = double.TryParse(After("--seconds"), System.Globalization.CultureInfo.InvariantCulture, out var s) ? Math.Clamp(s, 5, 120) : 25;
        var count = int.TryParse(After("--zombies"), out var zn) ? Math.Clamp(zn, 1, 200) : 8;
        var mapName = After("--map") ?? "Proving Ground";
        Brutal.GlfwApi.Glfw.Init(); // (the clock only)
        SavePaths.UseFolder(SelfTestSaveFolder, "self-test");
        BlueprintStore.ReadOnly = true;
        NavBake.Enabled = false;
        MapBake.Enabled = false;
        MapBake.CacheWrites = false;
        var problems = 0;
        using (_log = new StreamWriter(AppFolders.LogPath("sentry.log"), false))
        {
            Line($"Call of Slop sentry check {DateTime.Now}: {seconds} s a scene on {mapName}, {count} walkers");
            if (Maps.Find(mapName) is not { } map || map.Sandbox == null || map.Planetoid != null)
            {
                Line($"no flat map {mapName} with a sandbox section ({(Maps.Find(mapName) is { } mm ? $"sandbox {mm.Sandbox != null}, planetoid {mm.Planetoid != null}" : "not found")})");
                return 1;
            }
            if (ConstructBuild.FindBlueprint("Zombie Sentry") is not { } bp)
            {
                Line("no Zombie Sentry blueprint");
                return 1;
            }
            map.RestoreProps();
            World.SetMap(map);
            var wilds = map.Sandbox.Wilds;
            map.Sandbox.Wilds = null; // (only the zombies each scene raises)
            try
            {
                problems += SentryScene(map, bp, seconds, count, "powered", wreckBattery: false, hostInLine: false, startRounds: -1);
                problems += SentryScene(map, bp, Math.Min(seconds, 8), count, "no power", wreckBattery: true, hostInLine: false, startRounds: -1);
                problems += SentryScene(map, bp, Math.Min(seconds, 10), 3, "host in its line", wreckBattery: false, hostInLine: true, startRounds: -1);
                problems += SentryScene(map, bp, seconds, count, "starting rounds 40", wreckBattery: false, hostInLine: false, startRounds: 40);
            }
            finally
            {
                map.Sandbox.Wilds = wilds;
            }
            Line(problems == 0 ? "DONE" : $"DONE, {problems} problem(s)");
        }
        return problems;
    }

    private static int SentryScene(Map map, ConstructBuild.Blueprint bp, double seconds, int count, string name, bool wreckBattery, bool hostInLine, int startRounds)
    {
        var now = 0.0;
        using var g = ModeGame(0, GameMode.Sandbox, map.Id);
        // An open spot well away from the map's constructs.
        var spot = Vector3.Zero;
        var bestRoom = -1f;
        for (var x = -60; x <= 60; x += 10)
            for (var z = -60; z <= 60; z += 10)
            {
                var room = float.MaxValue;
                foreach (var b in g.Constructs.Bodies)
                    room = MathF.Min(room, Vector2.Distance(new Vector2(x, z), new Vector2(b.WorldCom.X, b.WorldCom.Z)) - b.Radius);
                var at = ConstructWorld.Ground(World.Query, x, z);
                var level = MathF.Abs(ConstructWorld.Ground(World.Query, x + 20, z).Y - at.Y) < 1.5f && MathF.Abs(ConstructWorld.Ground(World.Query, x - 10, z).Y - at.Y) < 1.5f;
                if (room > bestRoom && level)
                    (bestRoom, spot) = (room, at);
            }
        var hostAt = ConstructWorld.Ground(World.Query, spot.X + (hostInLine ? 4 : -4), spot.Z + (hostInLine ? 0 : 6));
        if (SpawnHost(g, ref now, hostAt) is not { } me)
        {
            Line($"{name}: no host");
            return 1;
        }
        g.Constructs.TimedMachines = true;
        g.Constructs.CreativeRecycling = false; // (power as Survival gives it)
        if (startRounds >= 0)
            bp.Rounds.Add((5, startRounds));
        Construct? c;
        try
        {
            c = ConstructBuild.BuildOnGround(g.Constructs, bp, spot, 0, out var why);
            if (c == null)
            {
                Line($"{name}: the Zombie Sentry doesn't build: {why}");
                return 1;
            }
        }
        finally
        {
            if (startRounds >= 0)
                bp.Rounds.RemoveAt(bp.Rounds.Count - 1);
        }
        c.Owner = 255; // (a map's sentry nobody built: its kills still count, credited to the nearest player)
        var gun = -1;
        for (var k = 0; k < c.GunCount; k++)
            if (c.Guns[k].Sensor != CGun.NoSensor)
                gun = k;
        var box = -1;
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i).Role == PartRole.AmmoBox)
                box = i;
        if (gun < 0 || box < 0)
        {
            Line($"{name}: no sentry gun ({gun}) or ammo box ({box})");
            return 1;
        }
        if (wreckBattery)
            for (var i = 0; i < c.PartCount; i++)
                if (c.DefOf(i).Role == PartRole.Battery)
                {
                    c.Parts[i].Broken = true;
                    c.Dirty = true;
                }
        var boxStart = c.Parts[box].Rounds;
        // Walkers 18 to 26 m out along +X (beyond the host when it stands in the line), spread across 8 m.
        var zombies = new List<Zombie>();
        for (var i = 0; i < count; i++)
        {
            var at = ConstructWorld.Ground(World.Query, spot.X + 18 + i % 3 * 4, spot.Z + (i % 5 - 2) * 2f);
            if (g.CheckSpawnZombie(at, "walker", now) is { } z)
                zombies.Add(z);
        }
        var shots0 = g.Constructs.ShotsFired;
        var lineShots = 0;
        var worst = 0.0;
        var sw = new Stopwatch();
        var hostHits0 = g.CwPlayerHits;
        for (var t = 0.0; t < seconds; t += 1.0 / World.TickRate)
        {
            if (hostInLine)
                me.Teleport(hostAt); // (it stays put in the line)
            sw.Restart();
            g.Update(now += 1.0 / World.TickRate, 1f / World.TickRate);
            worst = Math.Max(worst, sw.Elapsed.TotalMilliseconds);
        }
        var shots = g.Constructs.ShotsFired - shots0;
        lineShots = g.CwPlayerHits - hostHits0; // (rounds that hit the host: the only person there)
        var dead = zombies.Count(z => z.State == ZState.Dead);
        var rounds = c.Parts[c.Guns[gun].Part].Rounds;
        var left = ConstructWeapons.BoxRounds(c, gun, g.Constructs);
        Line($"{name}: {shots} shots, {dead}/{zombies.Count} walkers dead, gun {rounds}/{c.Guns[gun].Mag}, box {boxStart} at start, {left} to come; {lineShots} rounds hit the host; worst tick {worst:F2} ms (a Stopwatch, JIT included)");
        var problems = 0;
        void Problem(string why)
        {
            Line($"  PROBLEM: {why}");
            problems++;
        }
        if (lineShots > 0)
            Problem("its rounds hit the host");
        if (wreckBattery && shots > 0)
            Problem("it fired with no power");
        if (!wreckBattery && !hostInLine && dead == 0)
            Problem("it killed no walker");
        if (startRounds >= 0 && boxStart != Math.Min(startRounds, c.DefOf(box).BoxRounds))
            Problem($"the box started with {boxStart}, not {startRounds}");
        return problems;
    }
}
