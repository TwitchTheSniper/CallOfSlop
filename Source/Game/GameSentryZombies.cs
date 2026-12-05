using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Zombie sentries (survival start brief T; docs/sandbox/constructs/weapons.md, "A sentry"): a Proximity Sensor set to watch for
/// zombies finds the nearest living one, an individual (<see cref="Game.Horde"/>) or the crowd's (a particle or a mass zombie,
/// ZombiesCrowd.cs), and a gun wired to it lays on its chest. People are never its targets. Nothing here allocates: the few
/// nearest are kept in a stack buffer and only they are looked at through the map, nearest first.
/// </summary>
public sealed partial class Game
{
    /// <summary>How many of the nearest zombies a sentry looks at for a clear line, nearest first (a ray each).</summary>
    private const int SentryLooks = 3;

    /// <summary>Crowd particles read round a sentry, at most (the nearest among them count).</summary>
    private const int SentryCrowdRead = 48;

    /// <summary>Mass zombie slots read round a sentry a tick, at most (a mass horde at a base: bounded whatever its size).</summary>
    private const int SentryMassRead = 256;

    /// <summary>A map's zombie sentry credits its kills to the nearest living player within this (m), else to nobody (no damage).</summary>
    private const float SentryCreditReach = 300f;

    bool IConstructTargets.ZombieWithin(Vector3 at, float range)
    {
        var r2 = range * range;
        foreach (var z in Horde)
            if (z.State != ZState.Dead && Vector3.DistanceSquared(z.Position, at) <= r2)
                return true;
        if (!CrowdOn || Crowd.Total == 0)
            return false;
        var l = Crowd.Frame.ToLocal(at);
        Span<int> one = stackalloc int[1];
        if (Crowd.Count > 0 && Crowd.Within(l, range, one) > 0)
            return true;
        if (Crowd.MassTotal == 0)
            return false;
        Crowd.MassCellsNear(l, range, out var c0, out var c1, out var r0, out var r1);
        var cols = Crowd.MassCols;
        var read = 0;
        for (var cz = r0; cz <= r1; cz++)
            for (var cx = c0; cx <= c1; cx++)
            {
                var cell = cz * cols + cx;
                for (var s = 0; cell < Crowd.MassCount.Length && s < Crowd.MassCount[cell]; s++)
                {
                    Crowd.MassSpot(cell, s, out var x, out var zz);
                    if ((x - l.X) * (x - l.X) + (zz - l.Z) * (zz - l.Z) <= r2 || ++read >= SentryMassRead)
                        return true; // (a mass that big in its square is near enough to wake it)
                }
            }
        return false;
    }

    bool IConstructTargets.NearestZombie(Vector3 at, float range, Vector3 eye, out Vector3 chest)
    {
        chest = default;
        Span<Vector3> feet = stackalloc Vector3[SentryLooks];
        Span<float> d2s = stackalloc float[SentryLooks];
        var n = 0;
        var r2 = range * range;
        foreach (var z in Horde)
        {
            if (z.State == ZState.Dead)
                continue;
            var d2 = Vector3.DistanceSquared(z.Position, at);
            if (d2 <= r2)
                SentryKeep(feet, d2s, ref n, z.Position, d2);
        }
        if (CrowdOn && Crowd.Total > 0)
        {
            var l = Crowd.Frame.ToLocal(at);
            if (Crowd.Count > 0)
            {
                Span<int> near = stackalloc int[SentryCrowdRead];
                var m = Crowd.Within(l, range, near);
                for (var k = 0; k < m; k++)
                {
                    var i = near[k];
                    var x = Crowd.X[i];
                    var zz = Crowd.Z[i];
                    var d2 = (x - l.X) * (x - l.X) + (zz - l.Z) * (zz - l.Z);
                    if (n < SentryLooks || d2 < d2s[n - 1])
                        SentryKeep(feet, d2s, ref n, Crowd.Frame.ToWorld(new Vector3(x, Crowd.GroundAt(x, zz), zz)), d2);
                }
            }
            if (Crowd.MassTotal > 0)
            {
                Crowd.MassCellsNear(l, range, out var c0, out var c1, out var r0, out var r1);
                var cols = Crowd.MassCols;
                var read = 0;
                for (var cz = r0; cz <= r1 && read < SentryMassRead; cz++)
                    for (var cx = c0; cx <= c1 && read < SentryMassRead; cx++)
                    {
                        var cell = cz * cols + cx;
                        for (var s = 0; cell < Crowd.MassCount.Length && s < Crowd.MassCount[cell] && read < SentryMassRead; s++, read++)
                        {
                            Crowd.MassSpot(cell, s, out var x, out var zz);
                            var d2 = (x - l.X) * (x - l.X) + (zz - l.Z) * (zz - l.Z);
                            if (d2 <= r2 && (n < SentryLooks || d2 < d2s[n - 1])) // (the ground only for one it keeps)
                                SentryKeep(feet, d2s, ref n, Crowd.Frame.ToWorld(new Vector3(x, Crowd.GroundAt(x, zz), zz)), d2);
                        }
                    }
            }
        }
        for (var k = 0; k < n; k++)
        {
            var c = feet[k] + GravityFrames.UpAt(feet[k]) * ConstructWeapons.SentryAimHeight; // (its chest: a round world's up, not +Y)
            var to = c - eye;
            var len = to.Length();
            if (len < 0.3f || World.Query.Raycast(eye, to / len, len, QueryFilter.Shots) >= len - 0.3f)
            {
                chest = c;
                return true;
            }
        }
        return false; // (none in range, or the map hides the nearest few: it waits)
    }

    bool IConstructTargets.PersonNearLine(Vector3 o, Vector3 d, float reach, float clear, float spread, ushort ignoreBody)
    {
        foreach (var p in Players.Values)
        {
            if (!p.Alive)
                continue;
            ref var h = ref SandboxHands.Hand(p.Id);
            if (h.Seated && h.SeatBody == ignoreBody)
                continue; // (its own riders)
            var up = GravityFrames.UpAt(p.Position);
            for (var k = 0; k < 3; k++)
            {
                var at = p.Position + up * (0.3f + 0.65f * k); // (shins, middle, head: the line against the body's height)
                var along = Vector3.Dot(at - o, d);
                if (along < -1f || along > reach)
                    continue;
                if ((at - o - d * MathF.Max(0, along)).Length() < clear + spread * MathF.Max(0, along))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Keeps the <see cref="SentryLooks"/> nearest (sorted, nearest first).</summary>
    private static void SentryKeep(Span<Vector3> feet, Span<float> d2s, ref int n, Vector3 at, float d2)
    {
        var k = n < feet.Length ? n++ : feet.Length;
        if (k == feet.Length)
        {
            if (d2 >= d2s[k - 1])
                return;
            k--;
        }
        for (; k > 0 && d2s[k - 1] > d2; k--)
        {
            feet[k] = feet[k - 1];
            d2s[k] = d2s[k - 1];
        }
        feet[k] = at;
        d2s[k] = d2;
    }

    /// <summary>
    /// Who a construct's rounds on a zombie are credited to: as <see cref="ConstructCredit"/>, else (a map's sentry nobody built, or its
    /// owner gone) the nearest living player, so a warehouse's turrets kill as well as a player's. Null only with nobody alive.
    /// </summary>
    private Player? ZombieCredit(Construct? by, int gunPart, Vector3 at)
    {
        if (ConstructCredit(by, gunPart) is { } credit)
            return credit;
        if (by == null || by.GunOf(gunPart) is not (var k and >= 0) || by.Guns[k].Sensor == CGun.NoSensor || !ConstructWeapons.WatchesZombies(by, by.Guns[k].Sensor))
            return null; // (only a zombie sentry: an NPC ship's rounds never hunt a player far off, HordeHurt and the wilds' noise follow the credit)
        Player? best = null;
        var bestD = SentryCreditReach * SentryCreditReach;
        foreach (var p in Players.Values)
            if (p.Alive && Vector3.DistanceSquared(p.Position, at) is var d2 && d2 < bestD)
                (best, bestD) = (p, d2);
        return best;
    }
}
