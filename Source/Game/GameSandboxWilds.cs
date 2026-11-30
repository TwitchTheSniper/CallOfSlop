using System.Numerics;

namespace CallOfSlop;

public sealed partial class Zombie
{
    /// <summary>The Sandbox: one of the map's wild zombies (GameSandboxWilds.cs), which goes when nobody is near.</summary>
    public bool SbWild;
}

/// <summary>
/// The Sandbox's wild zombies (Karl, 2026-11-30: "populated with zombies", on Tangle's jungle): a map whose "sandbox"
/// section has a "wilds" object (<see cref="SandboxWilds"/>) raises zombies out of the ground round each person, Survival
/// and Creative alike. Up to its count round each person, one each "every" seconds while there are fewer (twice as fast
/// under half), between "near" and "far" metres away and not straight ahead of them; a wild zombie more than "gone" from
/// every person goes. They are ordinary zombies of the Sandbox's horde (the Zombies AI on the stand-in map, the clients'
/// zombie stream, the host's zombie cap), nobody's, and on a planetoid steer on CurvedFlow's fields. Server only; the tick
/// allocates nothing.
/// </summary>
public sealed partial class Game
{
    private readonly double[] _wildNext = new double[256];
    private double _wildSweep;

    /// <summary>Wild zombies raised and sent away in this match (the check, logs).</summary>
    public int WildRaised, WildGone;

    /// <summary>Is a player someone the wilds come for: a person standing (not a spawned bot).</summary>
    private bool WildPrey(Player p) => p.Bot == null && !p.SbSpawned && ZPrey(p);

    /// <summary>Server, each Sandbox tick (after the queued spawns): raise and send away the map's wild zombies.</summary>
    internal void SandboxWildsTick(double now)
    {
        if (World.Map.Sandbox?.Wilds is not { Zombies: > 0 } w || SandboxZMap is not { } zm)
            return;
        // Away: a wild one far from every person goes (once a second).
        if (now >= _wildSweep)
        {
            _wildSweep = now + 1.0;
            for (var i = Horde.Count - 1; i >= 0; i--)
            {
                var z = Horde[i];
                if (!z.SbWild || WildNear(z.Position, w.Gone))
                    continue;
                if (z.State != ZState.Dead && _zAlive > 0)
                    _zAlive--;
                Horde.RemoveAt(i);
                _zById.Remove(z.Id);
                FreeZombieSlot(z);
                WildGone++;
            }
        }
        // Up: round each person with fewer than the count within "gone", one at a time.
        foreach (var p in Players.Values)
        {
            if (!WildPrey(p) || now < _wildNext[p.Id])
                continue;
            var near = 0;
            var alive = 0;
            var g2 = w.Gone * w.Gone;
            for (var i = 0; i < Horde.Count; i++)
            {
                var z = Horde[i];
                if (z.State == ZState.Dead)
                    continue;
                alive++;
                if (z.SbWild && Vector3.DistanceSquared(z.Position, p.Position) < g2)
                    near++;
            }
            if (near >= w.Zombies)
            {
                _wildNext[p.Id] = now + w.Every;
                continue;
            }
            _wildNext[p.Id] = now + (near < w.Zombies / 2 ? w.Every * 0.5 : w.Every);
            if (alive >= Math.Min(CrowdIndividualCap, SandboxZombieCap))
                continue;
            if (!WildSpot(p, w, out var feet))
                continue;
            _zNow = now;
            HordeSetup(zm);
            var z0 = SpawnZombie(zm, 0, now, feet, 0);
            z0.SbWild = true;
            z0.Speed = SbRand() < w.Runners ? ZSpeed.Run : ZSpeed.Walk;
            z0.Yaw = z0.RenderYaw = GravityFrames.YawOf(feet, p.Position - feet); // (rising, facing the one it came for)
            _zAlive++;
            _sbZombieSpawns++;
            WildRaised++;
        }
    }

    /// <summary>Is any person within <paramref name="r"/> of <paramref name="at"/>?</summary>
    private bool WildNear(Vector3 at, float r)
    {
        foreach (var p in Players.Values)
            if (WildPrey(p) && Vector3.DistanceSquared(p.Position, at) < r * r)
                return true;
        return false;
    }

    /// <summary>
    /// A spot to raise a wild zombie for <paramref name="p"/>: open ground between near and far, not within 50 degrees of
    /// where they look unless past 60 m, not in a trunk, a rock or a construct, and not far above or below them. A few tries.
    /// </summary>
    private bool WildSpot(Player p, SandboxWilds w, out Vector3 feet)
    {
        feet = default;
        GravityFrames.Frame(p.Position, out var right, out var up, out var north);
        var look = GravityFrames.FlatForward(p.Position, p.Yaw);
        for (var tries = 0; tries < 4; tries++)
        {
            var a = SbRand() * MathF.Tau;
            var dist = w.Near + SbRand() * (w.Far - w.Near);
            var dir = right * MathF.Sin(a) + north * MathF.Cos(a);
            if (Vector3.Dot(dir, look) > 0.64f && dist < 60f)
                continue; // (not in their face: they come from the sides, behind and far ahead)
            var at = ConstructWorld.Ground(World.Query, p.Position + dir * dist);
            if (!float.IsFinite(at.X + at.Y + at.Z))
                continue;
            var u = GravityFrames.UpAt(at);
            if (MathF.Abs(Vector3.Dot(at - p.Position, up)) > 25f)
                continue; // (a cliff top or a gorge floor: it would never reach them)
            if (World.Blocked(at + u * 0.05f) || Constructs.Raycast(at + u * 3f, -u, 3.1f, out _))
                continue;
            feet = at + u * 0.02f;
            return true;
        }
        return false;
    }

    /// <summary>Every new match: the wilds' clocks start again.</summary>
    private void ResetSandboxWilds()
    {
        Array.Clear(_wildNext);
        _wildSweep = 0;
        WildRaised = WildGone = 0;
        ZFlow.Clear();
    }
}
