using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The ambush scenes of <c>--zombie-planet-check</c> (brief D of the Tangle wilds, Game/ZombiesAmbush.cs), each its own game
/// with the wilds off: a barkback laid as a snag, a walker flat in the crop, a mire under a river's shallows and a dropper
/// up a trunk, each with the host 40 m off for a few seconds (it must lie still, never think) and then stood near it (it
/// must wake and reach the host; the dropper must drop on them); a snag shot from afar wakes; and the cost of 100 snags
/// round the host against 100 hunting walkers. Not a self-test section: run by hand (<c>--ambush</c> runs only these).
/// </summary>
public static partial class SelfTest
{
    private static int AmbushScenes(Map map, Planetoid pl, double seconds)
    {
        var problems = 0;
        var jungle = GroundAt(pl, DirOf(30, 60) * (float)pl.Radius);
        problems += OneLurker(map, pl, jungle, "barkback", ZombieLurk.Snag, seconds);
        problems += OneLurker(map, pl, jungle, "walker", ZombieLurk.Prone, seconds);
        // The river of the wading scene (79.85, 30.42): a mire under its shallows.
        var river = GroundAt(pl, Vector3.Normalize(DirOf(79.85f, 30.42f) + DirOf(80.38f, 31.22f)) * (float)pl.Radius);
        problems += OneLurker(map, pl, river, "mire", ZombieLurk.Under, seconds);
        // A dropper: the first of a few jungle spots with a trunk tall enough near it.
        var perched = false;
        foreach (var (lat, lon) in new[] { (30f, 60f), (5f, 100f), (10f, 80f), (-20f, 40f), (20f, 120f) })
        {
            var r = OneLurker(map, pl, GroundAt(pl, DirOf(lat, lon) * (float)pl.Radius), "dropper", ZombieLurk.Perch, seconds, quietMiss: true);
            if (r < 0)
                continue;
            problems += r;
            perched = true;
            break;
        }
        if (!perched)
        {
            Line("dropper: no trunk tall enough near any of the spots tried");
            problems++;
        }
        problems += ShotSnag(map, pl, jungle);
        AmbushCost(map, pl, jungle);
        return problems;
    }

    /// <summary>One lurker laid near <paramref name="spot"/>, the host 40 m off for 4 s, then stood near it. -1 (with <paramref name="quietMiss"/>): it couldn't be laid.</summary>
    private static int OneLurker(Map map, Planetoid pl, Vector3 spot, string type, ZombieLurk lurk, double seconds, bool quietMiss = false)
    {
        GravityFrames.Frame(spot, out var east, out _, out var north);
        var farAt = GroundAt(pl, spot - pl.Center + east * 40f);
        var now = 0.0;
        if (PlanetGame(map, ref now, farAt) is not var (g, me))
            return 1;
        using (g)
        {
            var z = g.CheckSpawnLurker(spot, type, lurk, now);
            if (z == null)
            {
                if (quietMiss)
                    return -1;
                Line($"{type} as {lurk}: couldn't be laid near the spot");
                return 1;
            }
            var laid = z.Position;
            var over = pl.Altitude(laid) - pl.Altitude(GroundAt(pl, laid - pl.Center));
            var depth = pl.WaterDepth(laid);
            float moved = 0;
            Step(g, ref now, 4, () => moved = MathF.Max(moved, Vector3.Distance(z.Position, laid)));
            var stillLurking = z.Lurk == lurk;
            // Stand the host near it: under a perch a couple of metres out, else at 0.6 of its wake range.
            GravityFrames.Frame(laid, out var r2, out _, out _);
            var near = GroundAt(pl, laid - pl.Center + r2 * (lurk == ZombieLurk.Perch ? 2.5f : z.Kind.WakeRange * 0.6f));
            me.Teleport(near + GravityFrames.UpAt(near) * 0.05f);
            var t0 = now;
            double wokeAt = -1, reachedAt = -1;
            var nearest = float.MaxValue;
            Step(g, ref now, Math.Min(seconds, 15), () =>
            {
                if (z.State == ZState.Dead)
                    return;
                if (wokeAt < 0 && z.Lurk == ZombieLurk.None)
                    wokeAt = now - t0;
                var d = Vector3.Distance(z.Position, me.Position);
                nearest = MathF.Min(nearest, d);
                if (reachedAt < 0 && d < 2.5f)
                    reachedAt = now - t0;
            });
            Line($"{type} as {lurk}: laid {Vector3.Distance(laid, spot):F1} m from the spot, {over:F1} m over the ground{(depth >= 0 ? $", in {depth:F2} m of water" : "")}; moved {moved:F2} m in 4 s with the host 40 m off ({(stillLurking ? "still waiting" : "WOKE")}); "
                 + $"the host stood {Vector3.Distance(near, laid):F1} m off: {(wokeAt >= 0 ? $"woke after {wokeAt:F2} s" : "never woke")}, came within {nearest:F1} m{(reachedAt >= 0 ? $", reached the host after {reachedAt:F1} s" : "")}"
                 + (lurk == ZombieLurk.Perch ? $"; {g.WildDrops} drop(s)" : ""));
            var bad = !stillLurking || moved > 0.05f || wokeAt < 0 || wokeAt > 1.0 || reachedAt < 0
                      || (lurk == ZombieLurk.Under && depth < 0.3f) || (lurk == ZombieLurk.Perch && (over < 5f || g.WildDrops != 1));
            if (bad)
            {
                Line("  PROBLEM: it didn't lie still while the host was far, or didn't wake, or never reached the host (or a mire not in water, a dropper not up a trunk or not dropping)");
                return 1;
            }
        }
        return 0;
    }

    /// <summary>A snag 40 m off, hurt (as a shot would): it must wake and come.</summary>
    private static int ShotSnag(Map map, Planetoid pl, Vector3 spot)
    {
        GravityFrames.Frame(spot, out var east, out _, out _);
        var now = 0.0;
        if (PlanetGame(map, ref now, GroundAt(pl, spot - pl.Center + east * 40f)) is not var (g, me))
            return 1;
        using (g)
        {
            if (g.CheckSpawnLurker(spot, "barkback", ZombieLurk.Snag, now) is not { } z)
            {
                Line("snag shot: couldn't be laid");
                return 1;
            }
            Step(g, ref now, 2, () => { });
            z.Health -= 5; // (what a hit does to its health: LurkTick reads it)
            var t0 = now;
            double wokeAt = -1;
            var start = Vector3.Distance(z.Position, me.Position);
            Step(g, ref now, 6, () =>
            {
                if (wokeAt < 0 && z.Lurk == ZombieLurk.None)
                    wokeAt = now - t0;
            });
            var closed = start - Vector3.Distance(z.Position, me.Position);
            Line($"snag shot from {start:F0} m: {(wokeAt >= 0 ? $"woke after {wokeAt:F2} s" : "never woke")}, closed {closed:F1} m in 6 s");
            if (wokeAt < 0 || wokeAt > 0.1 || closed < 3f)
            {
                Line("  PROBLEM: a hurt snag didn't wake at once and come");
                return 1;
            }
        }
        return 0;
    }

    /// <summary>The zombie tick with 100 snags laid round the host 40-70 m off, against 100 walkers hunting from there (reported, not judged).</summary>
    private static void AmbushCost(Map map, Planetoid pl, Vector3 spot)
    {
        var ms = new double[2];
        for (var pass = 0; pass < 2; pass++)
        {
            var now = 0.0;
            if (PlanetGame(map, ref now, spot) is not var (g, _))
                return;
            using (g)
            {
                GravityFrames.Frame(spot, out var east, out _, out var north);
                var laid = 0;
                for (var i = 0; i < 100; i++)
                {
                    var a = i * 2.39996f;
                    var at = GroundAt(pl, spot - pl.Center + (east * MathF.Cos(a) + north * MathF.Sin(a)) * (40f + 30f * (i % 7) / 6f));
                    var z = pass == 0 ? g.CheckSpawnLurker(at, "barkback", ZombieLurk.Snag, now) : g.CheckSpawnZombie(at, "barkback", now);
                    if (z != null)
                        laid++;
                }
                Step(g, ref now, 2, () => { });
                g.ZAiMs = g.ZAiTicks = 0;
                Step(g, ref now, 5, () => { });
                ms[pass] = g.ZAiTicks > 0 ? g.ZAiMs / g.ZAiTicks : 0;
                Line($"cost: {laid} barkbacks {(pass == 0 ? "laid as snags" : "hunting")} round the host: the zombie tick {ms[pass]:F3} ms");
            }
        }
    }
}
