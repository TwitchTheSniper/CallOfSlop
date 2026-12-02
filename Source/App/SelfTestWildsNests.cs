using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--wilds-check --nests [--map Tangle] [--seconds S]</c>: headless, a planetoid's nests (GameSandboxNests.cs). Lays the scatter
/// (count by kind, how long, the nearest to the landing and the closest pair); stands an immune host 200 m from the structure nest
/// nearest the landing for S seconds (90 unless named): the structure stood, the territory's climb, which side the risings came from,
/// what the nest sent into the crowd, the tick; then hurts the nest (its alarm), destroys it (cleared, risings refused as cleared
/// ground), takes the host away (the husk goes), reads the save's NEST bytes into a new game (still cleared there); then a
/// matriarch's nest: she rises when the host comes near, and killing her clears it. Writes <c>wildscheck.log</c>.
/// </summary>
public static partial class SelfTest
{
    private static int WildsNests(Map map, double seconds)
    {
        var problems = 0;
        void Bad(string why)
        {
            Line($"  PROBLEM: {why}");
            problems++;
        }
        var pl = map.Planetoid!;
        var w = map.Sandbox!.Wilds!;
        if (w.Nests is not { } n)
        {
            Line($"{map.Name} has no nests");
            return 1;
        }
        var now = 0.0;
        byte[]? saved = null;
        var clearedId = -1;
        using (var g = ModeGame(0, GameMode.Sandbox, map.Id))
        {
            var poleDir = Vector3.UnitY;
            var pole = pl.Center + poleDir * pl.SurfaceRadius(poleDir, out _);
            if (SpawnHost(g, ref now, pole + poleDir * 0.05f) is not { } me)
            {
                Line("nests: no local player");
                return 1;
            }
            for (var t = 0; t < 120 && g.NestSites == null; t++)
                Run(g, ref now, 0.25);
            if (g.NestSites is not { } sites)
            {
                Line("  PROBLEM: the nests weren't laid within 30 s");
                return 1;
            }
            var kinds = string.Join(", ", n.Kinds.Select((k, ki) => $"{k.Key} {sites.Count(s => s.Kind == ki && !s.Matriarch)}"));
            var fromLanding = sites.Count == 0 ? 0 : sites.Min(s => MathF.Acos(Math.Clamp(s.Dir.Y, -1f, 1f)) * (float)pl.Radius);
            var closest = float.MaxValue;
            for (var a = 0; a < sites.Count; a++)
                for (var b = a + 1; b < sites.Count; b++)
                    closest = MathF.Min(closest, MathF.Acos(Math.Clamp(Vector3.Dot(sites[a].Dir, sites[b].Dir), -1f, 1f)) * (float)pl.Radius);
            Line($"nests on {map.Name}: {sites.Count} ({kinds}; matriarchs {sites.Count(s => s.Matriarch)}), laid in {g.NestLayMs:F0} ms on a worker; nearest the landing {fromLanding:F0} m, closest pair {closest:F0} m");
            if (sites.Count == 0)
                Bad("no nests laid");
            if (fromLanding < n.Clear - 1)
                Bad($"a nest within {n.Clear:F0} m of the landing");
            if (closest < n.Spacing - 1)
                Bad($"two nests closer than {n.Spacing:F0} m");

            // A structure nest: the nearest to the landing.
            var si = Enumerable.Range(0, sites.Count).Where(i => !sites[i].Matriarch).OrderByDescending(i => sites[i].Dir.Y).FirstOrDefault(-1);
            if (si < 0)
            {
                Bad("no structure nest");
                return problems;
            }
            var site = sites[si];
            var at = HostNear(pl, site.Dir, 200);
            me.Teleport(at);
            var risen0 = g.WildRaised;
            var seen = new HashSet<ushort>();
            var nestSide = 0;
            var ticks = (int)(seconds * World.TickRate);
            var tickMs = new double[ticks];
            var jitMs = new double[ticks];
            var maxScale = 0f;
            for (var k = 0; k < ticks; k++)
            {
                if (k == 3 * World.TickRate)
                    g.NestSweepWorstMs = 0; // (warm: the first sweeps' JIT left out)
                var j0 = System.Runtime.JitInfo.GetCompilationTime(true);
                var t0 = Stopwatch.GetTimestamp();
                g.Update(now += 1 / 60.0, 1 / 60f);
                tickMs[k] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                jitMs[k] = (System.Runtime.JitInfo.GetCompilationTime(true) - j0).TotalMilliseconds;
                var st = g.NestState(si);
                foreach (var z in g.Horde)
                    if (z.SbWild && z.State != ZState.Dead && seen.Add(z.Id))
                    {
                        GravityFrames.Frame(me.Position, out var r, out var up, out var no);
                        var tz = z.Position - me.Position;
                        tz -= up * Vector3.Dot(tz, up);
                        var tn = st.At - me.Position;
                        tn -= up * Vector3.Dot(tn, up);
                        if (tz.LengthSquared() > 1 && Vector3.Dot(Vector3.Normalize(tz), Vector3.Normalize(tn)) > 0)
                            nestSide++;
                    }
                maxScale = MathF.Max(maxScale, st.Heat);
            }
            var state = g.NestState(si);
            var firstStand = g.NestStandLastMs;
            tickMs = tickMs[(3 * World.TickRate)..];
            jitMs = jitMs[(3 * World.TickRate)..]; // (warm: the first 3 s after the jump, the ground and fields laid round a new place, left out)
            var sorted = tickMs.OrderBy(x => x).ToArray();
            var kind = n.Kinds[site.Kind];
            Line($"  {kind.Key} nest {site.Id} ({map.Planetoid!.Biomes?.List[site.Biome].Name}), host 200 m off it for {seconds:F0} s: structure {(state.Body is { } bd ? $"stood ({bd.DefOf(0).Name}, {state.Health:F0} health)" : "NOT stood")}, climb {state.Heat:F2}; {g.WildRaised - risen0} risen, {nestSide} of {seen.Count} on the nest's side; {g.NestCrowdFed} sent into the crowd, it holds {g.Crowd.Total}");
            var worstAt = Array.IndexOf(tickMs, sorted[^1]);
            Line($"  tick after the first 3 s: mean {tickMs.Average():F2} ms, p95 {sorted[(int)(sorted.Length * 0.95)]:F2} ms, worst {sorted[^1]:F2} ms ({3 + worstAt / 60.0:F2} s in, {jitMs[worstAt]:F2} ms of it the JIT); the structure's stand {firstStand:F2} ms; the crowd {(g.Crowd.Ready ? "ready" : "not ready")}, {g.CrowdQueued} queued for it, {g.Horde.Count(z => z.State != ZState.Dead)} individuals awake; the nests' worst sweep after 3 s {g.NestSweepWorstMs:F2} ms less the JIT ({g.NestSweepJitMs:F1} ms of JIT in all)");
            if (state.Body == null)
                Bad("the nest's structure wasn't stood with the host 200 m off");
            if (g.NestSweepWorstMs > 2)
                Bad("a nests' sweep took over 2 ms (less the JIT)");
            if (state.Heat < 0.2f)
                Bad("the territory didn't climb");
            if (seen.Count >= 6 && nestSide * 3 < seen.Count * 2)
                Bad("fewer than two thirds of the risings came from the nest's side");
            if (g.NestCrowdFed == 0)
                Bad("the nest sent nobody into the crowd");
            if (state.Body is { } body)
            {
                // Signs: the people near were told (thread F). Then a pit dug under it: it stands again on the pit's floor, never in the air.
                Line($"  signs: {g.NestsTold} told of a nest near, {g.NestCalls} nest calls played");
                if (g.NestsTold == 0)
                    Bad("nobody was told of the nest 200 m off");
                var before = state.At;
                for (var dig = 0; dig < 4; dig++)
                    g.Dig(new DigOp(DigKind.Crater, before - site.Dir * (dig * 1.5f), 7f));
                Run(g, ref now, 2.5);
                var dug = g.NestState(si);
                var drop = Vector3.Dot(before - dug.At, site.Dir);
                var gap = dug.Body is { } db && map.Planetoid is { } dpl ? dpl.Altitude(db.Pos) : float.NaN;
                Line($"  a pit dug under it: {(dug.Body != null ? "stood again" : "NOT stood")} {drop:F1} m lower, its foot {gap:F2} m over the ground there");
                if (dug.Body == null || drop < 1 || !(gap < 0.5f))
                    Bad("a nest over a pit dug under it didn't stand again on the pit's floor");
                if (dug.Body is { } again)
                    body = again;

                // Hurt: its alarm. Then destroyed: cleared, and its ground quiet.
                g.Constructs.DamagePart(body, 0, 500, out _, raw: true);
                Run(g, ref now, 1.5);
                var hurt = g.NestState(si);
                Line($"  hurt by 500: health {hurt.Health:F0}, alarm {(hurt.Alarm ? "on" : "off")}");
                if (!hurt.Alarm)
                    Bad("hurting the nest didn't raise its alarm");
                g.Constructs.DamagePart(body, 0, 1e7f, out _, raw: true);
                foreach (var z in g.Horde)
                    if (z.SbWild && z.State != ZState.Dead)
                        g.DamageZombie(me, z, z.Health + 1000, head: false, melee: false, now); // (the risen ones killed, so the wilds try to raise more on the cleared ground)
                var quiet0 = g.WildQuietCount[(int)WildQuiet.Cleared];
                var cleared0 = g.NestsCleared;
                Run(g, ref now, 30);
                var gone = g.NestState(si);
                Line($"  destroyed: {(gone.Cleared ? "cleared" : "NOT cleared")} ({g.NestsCleared - cleared0} nest cleared), its husk {(gone.Body != null ? "standing" : "gone")}; {g.WildQuietCount[(int)WildQuiet.Cleared] - quiet0} risings refused as cleared ground in 30 s; the crowd holds {g.Crowd.Total}, {g.CrowdQueued} queued");
                Line($"  its loot: {g.NestLootDropped} loose parts spilled round it");
                if (g.NestLootDropped == 0)
                    Bad("a destroyed nest spilled no loot");
                if (!gone.Cleared)
                    Bad("a destroyed nest wasn't cleared");
                if (g.WildQuietCount[(int)WildQuiet.Cleared] == quiet0)
                    Bad("no rising was refused on the cleared nest's ground");
                clearedId = site.Id;
                me.Teleport(pole + poleDir * 0.05f);
                Run(g, ref now, 2.5);
                Line($"  host back at the landing: the husk {(g.NestState(si).Body != null ? "still stands" : "is taken away")}");
                if (g.NestState(si).Body != null)
                    Bad("a nest's husk stayed with nobody near");
                saved = g.NestsBytes();
                // A second structure stood warm (the first stand's JIT left out).
                var s2 = Enumerable.Range(0, sites.Count).Where(i => i != si && !sites[i].Matriarch).OrderByDescending(i => sites[i].Dir.Y).FirstOrDefault(-1);
                if (s2 >= 0)
                {
                    me.Teleport(HostNear(pl, sites[s2].Dir, 500));
                    Run(g, ref now, 2.5);
                    Line($"  another nest ({n.Kinds[sites[s2].Kind].Key}) stood warm in {g.NestStandLastMs:F2} ms: {(g.NestState(s2).Body != null ? "standing" : "NOT standing")}");
                    if (g.NestStandLastMs > 4)
                        Bad("standing a nest's structure took over 4 ms warm");
                }
            }

            // A matriarch's nest: she rises as the host comes near, and killing her clears it.
            var mi = Enumerable.Range(0, sites.Count).Where(i => sites[i].Matriarch).OrderByDescending(i => sites[i].Dir.Y).FirstOrDefault(-1);
            if (mi < 0)
                Line("  no matriarch's nest on this map");
            else
            {
                me.Teleport(HostNear(pl, sites[mi].Dir, 300));
                Run(g, ref now, 3);
                var ms = g.NestState(mi);
                var queen = ms.Queen != 0 ? g.Horde.FirstOrDefault(z => z.Id == ms.Queen) : null;
                Line($"  matriarch nest {sites[mi].Id}: {(queen != null ? $"she rose ({g.ZRules.TypeAt(queen.Type).Key}, {queen.Health} health)" : "she did NOT rise")}");
                if (queen == null)
                    Bad("a matriarch didn't rise with the host 300 m from her nest");
                else
                {
                    g.DamageZombie(me, queen, queen.Health + 1000, head: false, melee: false, now);
                    Run(g, ref now, 2.5);
                    Line($"  killed: her nest {(g.NestState(mi).Cleared ? "cleared" : "NOT cleared")}");
                    if (!g.NestState(mi).Cleared)
                        Bad("killing the matriarch didn't clear her nest");
                }
            }
        }
        if (saved != null)
        {
            // The save's NEST bytes into a new game: the destroyed nest is still cleared once laid.
            using var g2 = ModeGame(0, GameMode.Sandbox, map.Id);
            now = 0;
            g2.NestsLoad(saved);
            var poleDir = Vector3.UnitY;
            SpawnHost(g2, ref now, pl.Center + poleDir * (pl.SurfaceRadius(poleDir, out _) + 0.05f));
            for (var t = 0; t < 120 && g2.NestSites == null; t++)
                Run(g2, ref now, 0.25);
            var i2 = g2.NestSites?.ToList().FindIndex(s => s.Id == clearedId) ?? -1;
            var ok = i2 >= 0 && g2.NestState(i2).Cleared;
            Line($"  a save's NEST section ({saved.Length} B) read into a new game: nest {clearedId} {(ok ? "still cleared" : "NOT cleared")}");
            if (!ok)
                Bad("a cleared nest wasn't cleared after a save's round trip");
        }
        return problems;
    }

    /// <summary>A standing point <paramref name="metres"/> along the ground from a site (to its east), on the planetoid's surface.</summary>
    private static Vector3 HostNear(Planetoid pl, Vector3 dir, float metres)
    {
        var east = Vector3.Cross(Vector3.UnitY, dir);
        east = east.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(east);
        var a = metres / (float)pl.Radius;
        var d = Vector3.Normalize(dir * MathF.Cos(a) + east * MathF.Sin(a));
        return pl.Center + d * (pl.SurfaceRadius(d, out _) + 0.05f);
    }
}
