using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--zombie-planet-check --earthworks</c> (terrain brief J, docs/sandbox/WILDS.md "Earthworks"): single zombies of each
/// way of moving against ground dug round a still host (immune) on Tangle, every scene its own game. The ditches are bench
/// cuts (sheer sides: ground nobody dug holds a face, TERRAIN-DIGGING.md "Slumping"), dug while the zombie already hunts,
/// so the fields are patched as in play:
/// <list type="number">
/// <item>a walker outside a ring ditch 3 m wide and 6 m deep must stay outside it;</item>
/// <item>a wall climber outside the same ditch must get in (down and up its sides);</item>
/// <item>a pouncer outside a ring trench 3 m wide must leap it, and a walker must not cross it;</item>
/// <item>a walker with a pit dug under it must stay in the pit;</item>
/// <item>a fill a little over a walker's feet lifts it onto the fill, and one over its head kills it.</item>
/// </list>
/// </summary>
public static partial class SelfTest
{
    private static int EarthworksScenes(Map map, Planetoid pl, double seconds)
    {
        var problems = 0;
        var hostAt = FlatSpot(pl);
        Line($"earthworks: the host at {hostAt.X:F0}, {hostAt.Y:F0}, {hostAt.Z:F0}");
        problems += DitchScene(map, pl, hostAt, "walker", 10f, 3f, 6f, seconds, mustCross: false, slump: true);
        problems += DitchScene(map, pl, hostAt, "climber", 10f, 3f, 6f, seconds, mustCross: true, slump: true);
        var slump = DiggingTable.Current.SlumpOn;
        try
        {
            DiggingTable.Current.SlumpOn = false; // (sides that hold, as stone does: a narrow trench in dirt slumps into a wide shallow one a walker walks)
            problems += DitchScene(map, pl, hostAt, "pouncer", 9f, 3f, 4f, seconds, mustCross: true, slump: false);
            problems += DitchScene(map, pl, hostAt, "walker", 9f, 3f, 4f, seconds, mustCross: false, slump: false);
            problems += PitScene(map, pl, hostAt, seconds);
        }
        finally
        {
            DiggingTable.Current.SlumpOn = slump;
        }
        problems += BuryScene(map, pl, hostAt);
        return problems;
    }

    /// <summary>The flattest dry ground near 30, 60 (its heights within 30 m of it, sampled): the scenes need a walk round the ditch, not a hillside.</summary>
    private static Vector3 FlatSpot(Planetoid pl)
    {
        var best = GroundAt(pl, DirOf(30, 60) * (float)pl.Radius);
        var bestSpread = float.MaxValue;
        for (var la = 26f; la <= 34f; la += 0.25f)
            for (var lo = 56f; lo <= 64f; lo += 0.25f)
            {
                var c = GroundAt(pl, DirOf(la, lo) * (float)pl.Radius);
                if (pl.WaterDepth(c) >= 0)
                    continue;
                GravityFrames.Frame(c, out var right, out var up, out var north);
                float lowH = 0, highH = 0;
                for (var k = 0; k < 16 && highH - lowH < bestSpread; k++)
                {
                    var a = MathF.PI * k / 8;
                    for (var r = 10f; r <= 30f; r += 10f)
                    {
                        var g = GroundAt(pl, c - pl.Center + right * (MathF.Cos(a) * r) + north * (MathF.Sin(a) * r));
                        var h = Vector3.Dot(g - c, up);
                        lowH = MathF.Min(lowH, h);
                        highH = MathF.Max(highH, h);
                        if (pl.WaterDepth(g) >= 0)
                            highH = float.MaxValue;
                    }
                }
                if (highH - lowH < bestSpread)
                {
                    bestSpread = highH - lowH;
                    best = c;
                }
            }
        return best;
    }

    /// <summary>A ring of bench cuts <paramref name="width"/> m wide and <paramref name="depth"/> deep, <paramref name="r"/> m round <paramref name="centre"/>. Returns the ops that changed the ground.</summary>
    private static int DigRingDitch(Game g, Planetoid pl, Vector3 centre, float r, float width, float depth)
    {
        GravityFrames.Frame(centre, out var right, out var up, out var north);
        var n = Math.Max(8, (int)MathF.Ceiling(MathF.PI * 2 * r / 4f));
        var ops = 0;
        var ground = new Vector3[n];
        for (var k = 0; k < n; k++)
        {
            var a = MathF.PI * 2 * k / n;
            ground[k] = pl.GroundUnder(centre + right * (MathF.Cos(a) * r) + north * (MathF.Sin(a) * r) + up * 20f);
        }
        for (var k = 0; k < n; k++)
        {
            float a0 = MathF.PI * 2 * (k - 0.2f) / n, a1 = MathF.PI * 2 * (k + 1.2f) / n; // (overlapping: no step left at a join)
            Vector3 g0 = ground[k], g1 = ground[(k + 1) % n]; // (the ground as it was: a cut's ends overlap its neighbours')
            g0 = centre + right * (MathF.Cos(a0) * r) + north * (MathF.Sin(a0) * r) + up * Vector3.Dot(g0 - centre, up);
            g1 = centre + right * (MathF.Cos(a1) * r) + north * (MathF.Sin(a1) * r) + up * Vector3.Dot(g1 - centre, up);
            var floor = MathF.Min(Vector3.Dot(g0 - centre, up), Vector3.Dot(g1 - centre, up)) - depth;
            var at = g0 + up * (floor - Vector3.Dot(g0 - centre, up));
            var to = g1 + up * (MathF.Max(Vector3.Dot(g0 - centre, up), Vector3.Dot(g1 - centre, up)) + 3f - Vector3.Dot(g1 - centre, up));
            var got = g.Dig(new DigOp(DigKind.BenchCut, at, width * 0.5f, To: to));
            if (got > 0)
                ops++;
        }
        return ops;
    }

    private static float FlatFrom(Vector3 centre, Vector3 p)
    {
        GravityFrames.Frame(centre, out var right, out _, out var north);
        var d = p - centre;
        var x = Vector3.Dot(d, right);
        var y = Vector3.Dot(d, north);
        return MathF.Sqrt(x * x + y * y);
    }

    private static int DitchScene(Map map, Planetoid pl, Vector3 hostAt, string type, float r, float width, float depth, double seconds, bool mustCross, bool slump)
    {
        var now = 0.0;
        if (PlanetGame(map, ref now, hostAt) is not var (g, me))
            return 1;
        using (g)
        {
            GravityFrames.Frame(hostAt, out var right, out var up, out var north);
            var z = g.CheckSpawnZombie(GroundAt(pl, hostAt - pl.Center + north * (r + 9f)), type, now);
            if (z == null)
            {
                Line($"{type} vs ditch: no zombie");
                return 1;
            }
            Step(g, ref now, 1.0, () => { }); // (its field laid on the ground as built)
            var ops = DigRingDitch(g, pl, hostAt, r, width, depth);
            var inside = r - width * 0.5f - 0.6f;
            float nearest = float.MaxValue, lowest = 0;
            var inAt = -1.0;
            var t0 = now;
            Step(g, ref now, seconds, () =>
            {
                if (z.State == ZState.Dead)
                    return;
                var d = FlatFrom(hostAt, z.Position);
                nearest = MathF.Min(nearest, d);
                lowest = MathF.Min(lowest, Vector3.Dot(z.Position - hostAt, up));
                if (d < inside && inAt < 0)
                    inAt = now - t0;
            });
            Line($"{type} vs a ditch {width:F0} m wide, {depth:F0} m deep, {r:F0} m round the host ({ops} cuts, {(slump ? $"its dirt slumping: {g.SlumpMoves} moves" : "sides held")}): came within {nearest:F1} m (inside is under {inside:F1}), lowest {lowest:F1} m; "
                + $"{(inAt >= 0 ? $"inside after {inAt:F1} s" : "never inside")}; holds {g.ZEdgeHolds}, leaps over a gap {g.ZGapLeaps}, climbs asked {g.ZFieldClimbs}, climbs {g.ZFreeClimbs}, fields patched {g.ZFlow.DugPatches}");
            if (mustCross && inAt < 0)
            {
                Line($"  PROBLEM: the {type} never got over the ditch");
                return 1;
            }
            if (!mustCross && inAt >= 0)
            {
                Line($"  PROBLEM: the {type} got over the ditch");
                return 1;
            }
            if (!mustCross && nearest > r + width + 3f)
            {
                Line($"  PROBLEM: the {type} never came to the ditch");
                return 1;
            }
        }
        return 0;
    }

    private static int PitScene(Map map, Planetoid pl, Vector3 hostAt, double seconds)
    {
        var now = 0.0;
        if (PlanetGame(map, ref now, hostAt) is not var (g, me))
            return 1;
        using (g)
        {
            GravityFrames.Frame(hostAt, out var right, out var up, out var north);
            var spot = GroundAt(pl, hostAt - pl.Center + north * 16f);
            var z = g.CheckSpawnZombie(spot, "walker", now);
            if (z == null)
                return 1;
            // A square pit 6 m across and 5 m deep under it.
            var u = GravityFrames.UpAt(spot);
            var at = spot - north * 3f - u * 5f;
            var to = spot + north * 3f + u * 3f;
            var cut = g.Dig(new DigOp(DigKind.BenchCut, at, 3f, To: to));
            var floor = Vector3.Dot(spot - hostAt, up) - 5f;
            var highest = float.MinValue;
            Step(g, ref now, 1.5, () => { });
            var fell = Vector3.Dot(z.Position - hostAt, up);
            Step(g, ref now, seconds, () =>
            {
                if (z.State != ZState.Dead)
                    highest = MathF.Max(highest, Vector3.Dot(z.Position - hostAt, up));
            });
            Line($"walker in a pit dug under it ({cut} columns): fell to {fell:F1} m (the pit's floor {floor:F1}), at most {highest:F1} m after, {FlatFrom(hostAt, z.Position):F1} m from the host at the end; holds {g.ZEdgeHolds}");
            if (cut == 0 || fell > floor + 1f || highest > floor + 2f)
            {
                Line("  PROBLEM: the walker didn't stay in the pit");
                return 1;
            }
        }
        return 0;
    }

    private static int BuryScene(Map map, Planetoid pl, Vector3 hostAt)
    {
        var now = 0.0;
        if (PlanetGame(map, ref now, hostAt) is not var (g, me))
            return 1;
        using (g)
        {
            GravityFrames.Frame(hostAt, out var right, out var up, out var north);
            var a = g.CheckSpawnZombie(GroundAt(pl, hostAt - pl.Center + north * 30f), "walker", now);
            var b = g.CheckSpawnZombie(GroundAt(pl, hostAt - pl.Center + north * 30f + right * 12f), "walker", now);
            if (a == null || b == null)
                return 1;
            Step(g, ref now, 0.5, () => { });
            a.Sim.Velocity = b.Sim.Velocity = Vector3.Zero;
            var ua = GravityFrames.UpAt(a.Position);
            var feetA = a.Position;
            var shallow = g.Dig(new DigOp(DigKind.FillDirt, feetA - ua * 0.3f, 1.1f)); // (its top about 0.8 m over the feet)
            var liftedBy = Vector3.Dot(a.Position - feetA, ua);
            var ub = GravityFrames.UpAt(b.Position);
            var deep = g.Dig(new DigOp(DigKind.FillDirt, b.Position + ub * 1.2f, 2.5f)); // (over its head)
            Line($"fills on walkers: a shallow one ({shallow} columns) lifted the first {liftedBy:F2} m ({(a.State == ZState.Dead ? "dead" : "alive")}); a deep one ({deep} columns) left the second {(b.State == ZState.Dead ? "dead" : "alive")}; lifted {g.ZFillLifted}, killed {g.ZFillKilled}");
            if (shallow == 0 || a.State == ZState.Dead || liftedBy < 0.3f)
            {
                Line("  PROBLEM: the shallow fill didn't lift the walker onto it");
                return 1;
            }
            if (deep == 0 || b.State != ZState.Dead)
            {
                Line("  PROBLEM: the deep fill didn't kill the walker under it");
                return 1;
            }
        }
        return 0;
    }
}
