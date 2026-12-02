using System.Numerics;

namespace CallOfSlop;

/// <summary>A zombie and the water it stands in (server; Source/Game/ZombiesWater.cs).</summary>
public sealed partial class Zombie
{
    /// <summary>The water's depth where it stood when last read (m; -1 dry), its pace there (1 dry) and the tick it is read again.</summary>
    public float WaterDepth = -1, Wade = 1;

    public long WaterNext;

    /// <summary>Dry, but water lies a step or so ahead (it is read every tick then, and its way checked).</summary>
    public bool WaterNear;

    /// <summary>Stood at deep water's edge by the last look ahead (<c>Game.ZWaterWay</c>), and the tick it looks again.</summary>
    public bool WaterStop;

    public long WaterWayNext;

    /// <summary>Stranded on deep water: the shore it walks to and when that is looked for again.</summary>
    public Vector3 WaterOut;

    public double WaterOutAt;

    /// <summary>Back to dry ground (the pool's reset).</summary>
    public void ResetWater()
    {
        WaterDepth = -1;
        Wade = 1;
        WaterNext = 0;
        WaterNear = false;
        WaterStop = false;
        WaterWayNext = 0;
        WaterOut = default;
        WaterOutAt = 0;
    }
}

/// <summary>
/// Zombies and a planetoid's water (Sean, 2026-12-02: zombies wade shallows and stop at deep water; brief B of the Tangle
/// wilds). A planetoid's water is ground at its flat top, so a body stands on it; how deep it is over its bed
/// (<see cref="Planetoid.WaterDepth(Vector3)"/>) decides the rest: in shallows a zombie walks slower
/// (<see cref="CurvedFlow.WadeMult"/>), it never steps from shallows onto water deeper than <see cref="CurvedFlow.DeepWater"/>
/// (the fields block those cells too, so the way round is taken), and one that ends up on deep water (pushed, scattered,
/// fallen, risen there) walks to the nearest shallows and on. Read every 15 ticks on dry ground (spread by id) and every
/// other tick in water or a stride from it, the way ahead every 3 or 4 ticks; a stranded zombie looks for its shore once a second. Allocation-free.
/// </summary>
public sealed partial class Game
{
    /// <summary>Counters (the wilds check): steps refused at deep water, and stranded zombies sent to a shore.</summary>
    public int ZWaterStops, ZWaterEscapes;

    /// <summary>
    /// Checks (<c>--zombie-planet-check</c>): one zombie of type <paramref name="typeKey"/> (a walker for an unknown key)
    /// raised at <paramref name="at"/> on the Sandbox's stand-in map at a run, as a Spawn tab group of one is. Null when none can be.
    /// </summary>
    internal Zombie? CheckSpawnZombie(Vector3 at, string typeKey, double now)
    {
        if (SandboxZMap is not { } zm)
            return null;
        _zNow = now;
        HordeSetup(zm);
        var z = SpawnZombie(zm, 0, now, at, Math.Max(0, ZRules.TypeIndex(typeKey)));
        z.Speed = ZSpeed.Run;
        _zAlive++;
        _sbZombieSpawns++;
        return z;
    }

    /// <summary>Server, each think on a planetoid: the water where the zombie stands, read again when due.</summary>
    private void ZWaterTick(Zombie z)
    {
        if (World.Map.Planetoid is not { HasSeasCached: true } pl)
        {
            z.WaterDepth = -1;
            z.Wade = 1;
            return;
        }
        if (ServerTick < z.WaterNext)
            return;
        z.WaterDepth = pl.WaterDepth(z.Position);
        z.Wade = CurvedFlow.WadeMult(z.WaterDepth);
        if (z.WaterDepth < 0)
        {
            // Dry: is there water within the next half second or so of its walk (a steep shore goes from dry to deep in a stride)?
            HordeFrame.At = z.Position;
            var v = HordeFrame.Level(z.Sim.Velocity);
            z.WaterNear = pl.WaterDepth(z.Position + v * 0.5f + HordeFrame.Forward(z.Yaw) * 1.5f) >= 0;
        }
        else
            z.WaterNear = false;
        z.WaterNext = ServerTick + (z.WaterNear || z.WaterDepth >= 0 ? 2 : 15 + (z.Id & 3)); // (in water or a step from it: every other tick)
    }

    /// <summary>Is the zombie on water deeper than it may stand in?</summary>
    private static bool ZInDeep(Zombie z) => z.WaterDepth > CurvedFlow.DeepWater;

    /// <summary>
    /// Server: a zombie on deep water walks for the nearest shallows (or dry ground): rings 2 to 64 m out, eight ways each,
    /// the first ring with any such spot, the one there nearest <paramref name="goal"/> (where it was going anyway). With
    /// none in reach it walks on for its goal. Looked for again once a second.
    /// </summary>
    private Vector3 ZWaterShore(Zombie z, Vector3 goal, double now)
    {
        if (now < z.WaterOutAt)
            return z.WaterOut;
        z.WaterOutAt = now + 1.0;
        z.WaterOut = goal;
        if (World.Map.Planetoid is not { } pl)
            return goal;
        HordeFrame.At = z.Position;
        var pos = z.Position;
        for (var r = 2f; r <= 64f; r *= 2)
        {
            var best = float.MaxValue;
            for (var a = 0; a < 8; a++)
            {
                var ang = a * (MathF.Tau / 8);
                var q = pos + HordeFrame.Across(MathF.Sin(ang), MathF.Cos(ang)) * r;
                if (pl.WaterDepth(q) > CurvedFlow.DeepWater * 0.75f)
                    continue;
                var d = Vector3.DistanceSquared(q, goal);
                if (d < best)
                {
                    best = d;
                    z.WaterOut = pl.GroundUnder(q);
                }
            }
            if (best < float.MaxValue)
                break;
        }
        ZWaterEscapes++;
        return z.WaterOut;
    }

    /// <summary>
    /// Server: the way a zombie walks on a planetoid with water, given where its steering sends it (<paramref name="to"/>).
    /// On deep water: to its shore. In shallows: false (it stands) when the next metre or so that way is deep. Else as given.
    /// </summary>
    private bool ZWaterWay(Zombie z, ref Vector3 to, double now)
    {
        if (z.WaterDepth < 0 && !z.WaterNear || World.Map.Planetoid is not { } pl)
            return true;
        if (ZInDeep(z))
        {
            to = ZWaterShore(z, to, now);
            return true;
        }
        if (ServerTick < z.WaterWayNext)
            return !z.WaterStop; // (the last look ahead holds for a few ticks: its reach allows for them)
        z.WaterWayNext = ServerTick + 3 + (z.Id & 1);
        HordeFrame.At = z.Position;
        var way = HordeFrame.Level(to - z.Position);
        var len = way.Length();
        z.WaterStop = false;
        if (len < 0.2f)
            return true;
        // Ahead the way it is sent, and the way it faces while that is roughly the same way (it turns towards the way over a
        // few ticks, walking as it turns). A facing well off the way is turning away: the way alone decides, so a zombie
        // at the edge sent along the bank to a ford goes.
        var dirWay = way / len;
        var face = HordeFrame.Forward(z.Yaw);
        var reach = 1.4f + HordeFrame.Flat(z.Sim.Velocity) * 0.6f; // (it stops in about that: the mover's friction, from a run, and the ticks between looks)
        if (pl.WaterDepth(z.Position + dirWay * MathF.Min(len, reach)) <= CurvedFlow.DeepWater
            && (Vector3.Dot(face, dirWay) < 0.5f || pl.WaterDepth(z.Position + face * reach) <= CurvedFlow.DeepWater))
            return true;
        z.WaterStop = true;
        ZWaterStops++;
        return false;
    }
}
