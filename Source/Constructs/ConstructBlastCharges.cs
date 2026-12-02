using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Drill and blast (terrain brief G; docs/sandbox/TERRAIN-DIGGING.md "Blasting"). A Blast Charge (CLogic.BlastCharge, an "explosive" part of
/// the drill kit) fires on a rising input, wired on its own body or across bodies. Fired, it is used up, and looks for a drill hole whose collar
/// is within <see cref="DiggingTable.HoleReach"/> of its foot: the holes a Rotary Head has bored (<see cref="ConstructWorld.NoteHole"/>, kept
/// on the world after the rig moves on). In one, it sits down the hole as far as <see cref="DiggingTable.ChargeBurden"/> of its crater (the hole
/// above it stemmed): the blast comes out at the collar, and its crater is dug at the charge with most of the broken rock left as rubble
/// (Game.ChargeBlast, <see cref="DiggingTable.HoleRubbleShare"/>). Away from a hole it blasts where it stands, as any blast in the open.
/// Shot or burnt, it cooks off where it lies like any warhead. Server only; a fire is queued in the logic and done after it (bodies change
/// out here), so nothing allocates in a steady tick.
/// </summary>
public static class ConstructBlastCharges
{
    /// <summary>Holes kept (the oldest goes first).</summary>
    public const int MaxHoles = 64;

    /// <summary>The logic's step: a rising input queues the charge (State bit 2 is the input last tick). Puts out nothing.</summary>
    public static void Step(ConstructWorld world, Construct c, int part, ref CPart p, bool on)
    {
        if (on && (p.State & 2) == 0 && p.Working && world.ChargesFired.Count < world.ChargesFired.Capacity)
            world.ChargesFired.Add((c.Id, (ushort)part));
        p.State = (byte)(on ? p.State | 2 : p.State & ~2);
    }

    /// <summary>After the logic: each queued charge goes off (highest part first, so a body's lower indices stay good as each goes).</summary>
    public static void Fire(ConstructWorld world)
    {
        if (world.ChargesFired.Count == 0)
            return;
        world.ChargesFired.Sort(ByPartDown);
        foreach (var (body, part) in world.ChargesFired)
        {
            if (world.Get(body) is not { } c)
                continue;
            if (c.Dirty)
                c.Rebuild();
            if (part >= c.PartCount || c.Parts[part].D.Logic != CLogic.BlastCharge || !c.Parts[part].Working || c.Parts[part].D.Explosive is not { } bomb)
                continue;
            var d = c.Parts[part].D;
            ref var p = ref c.Parts[part];
            c.WorldFrame(p.Seg, out var q, out var t);
            var mid = (d.BoundsMin + d.BoundsMax) * 0.5f;
            var foot = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, new Vector3(mid.X, d.BoundsMin.Y, mid.Z)), q);
            var table = DiggingTable.Current;
            Vector3 at, mouth;
            float share;
            if (world.TakeHole(foot, table.HoleReach, out var hole))
            {
                var down = MathF.Min(hole.Depth, table.ChargeBurden * MathF.Max(bomb.ExplodeCrater, 0.5f));
                mouth = hole.Collar;
                at = hole.Collar + hole.Down * down;
                share = table.HoleRubbleShare;
                Console.WriteLine($"[blast] construct {c.Id}'s {d.Name} fired {down:0.0} m down a {hole.Depth:0.0} m hole at {mouth.X:0.0},{mouth.Y:0.0},{mouth.Z:0.0}");
            }
            else
            {
                at = mouth = ConstructRender.PartCentre(c, part);
                share = table.RubbleShare;
                Console.WriteLine($"[blast] construct {c.Id}'s {d.Name} fired in the open at {at.X:0.0},{at.Y:0.0},{at.Z:0.0} (no drill hole within {table.HoleReach:0.0} m of its foot)");
            }
            if (c.PartCount == 1)
                world.Remove(c);
            else
                world.RemovePart(c, part);
            world.Targets?.ChargeBlast(at, mouth, bomb, share, c);
        }
        world.ChargesFired.Clear();
    }

    private static readonly Comparison<(ushort Body, ushort Part)> ByPartDown = static (a, b) => b.Part.CompareTo(a.Part);
}

/// <summary>A drill hole a Rotary Head bored: its collar, the way down and how deep (ConstructBlastCharges).</summary>
public struct BlastHole
{
    public Vector3 Collar, Down;
    public float Depth;
    public long Stamp; // when it was last bored (the oldest is dropped first)
}

/// <summary>The world's drill holes and the charges fired this tick (ConstructBlastCharges.cs).</summary>
public sealed partial class ConstructWorld
{
    public readonly List<(ushort Body, ushort Part)> ChargesFired = new(32);
    public readonly BlastHole[] Holes = new BlastHole[ConstructBlastCharges.MaxHoles];
    public int HoleCount;
    private long _holeStamp;

    /// <summary>A rig bored to <paramref name="depth"/> at <paramref name="collar"/>: the hole there deepens, or a new one is kept (the oldest dropped).</summary>
    public void NoteHole(Vector3 collar, Vector3 down, float depth)
    {
        var stamp = ++_holeStamp;
        var oldest = 0;
        for (var k = 0; k < HoleCount; k++)
        {
            ref var h = ref Holes[k];
            if (Vector3.DistanceSquared(h.Collar, collar) < 0.25f * 0.25f)
            {
                (h.Down, h.Depth, h.Stamp) = (down, MathF.Max(h.Depth, depth), stamp);
                return;
            }
            if (h.Stamp < Holes[oldest].Stamp)
                oldest = k;
        }
        var at = HoleCount < Holes.Length ? HoleCount++ : oldest;
        Holes[at] = new BlastHole { Collar = collar, Down = down, Depth = depth, Stamp = stamp };
    }

    /// <summary>Takes the hole whose collar is nearest <paramref name="foot"/> within <paramref name="reach"/> (a charge goes down it, and it is gone).</summary>
    public bool TakeHole(Vector3 foot, float reach, out BlastHole hole)
    {
        hole = default;
        var best = -1;
        var bestD = reach * reach;
        for (var k = 0; k < HoleCount; k++)
        {
            var d2 = Vector3.DistanceSquared(Holes[k].Collar, foot);
            if (d2 <= bestD)
                (best, bestD) = (k, d2);
        }
        if (best < 0)
            return false;
        hole = Holes[best];
        Holes[best] = Holes[--HoleCount];
        return true;
    }

    /// <summary>The hole whose collar is within <paramref name="reach"/> of a point, or -1 (a charge's look line).</summary>
    public int HoleNear(Vector3 at, float reach)
    {
        for (var k = 0; k < HoleCount; k++)
            if (Vector3.DistanceSquared(Holes[k].Collar, at) <= reach * reach)
                return k;
        return -1;
    }
}
