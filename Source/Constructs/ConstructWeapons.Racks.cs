using System.Numerics;

namespace CallOfSlop;

/// <summary>A launcher rack a fire director trains and elevates (Weapon Designer brief L2, the turreted launcher): rebuilt with the guns.</summary>
public struct CAimRack
{
    public ushort Rack;
    public short Director; // the fire director wired into it (straight, or through OR relays)
}

public sealed partial class Construct
{
    public CAimRack[] AimRacks = [];
    public int AimRackCount;
}

/// <summary>
/// Launcher racks on a turret (Weapon Designer brief L2): a rack that launches, rides a turntable or motor hinge, and has a fire director
/// wired into it (a turreted launcher's racks, wired from the plug's Data 1, which the socket passes on to the ship's director) is pointed
/// where the director's gunner looks, as a gun on the same joints is. Rebuilt with the guns; a pass a tick over these racks alone.
/// </summary>
public static partial class ConstructWeapons
{
    private static void BuildAimRacks(Construct c)
    {
        c.AimRackCount = 0;
        for (var w = 0; w < c.WireCount; w++)
        {
            int to = c.Wires[w].To, from = c.Wires[w].From;
            if (to >= c.PartCount || from >= c.PartCount || !c.DefOf(to).IsModularRack)
                continue;
            var logic = c.Parts[from].D.Logic;
            if (logic == CLogic.Or && RelayedDirector(c, from) is var relayed and >= 0)
                (from, logic) = ((ushort)relayed, CLogic.Director);
            if (logic != CLogic.Director || !OnAimJoint(c, c.Parts[to].Seg))
                continue;
            var had = false;
            for (var k = 0; k < c.AimRackCount && !had; k++)
                had = c.AimRacks[k].Rack == to;
            if (had)
                continue;
            if (c.AimRackCount == c.AimRacks.Length)
                Array.Resize(ref c.AimRacks, Math.Max(4, c.AimRackCount * 2));
            c.AimRacks[c.AimRackCount++] = new CAimRack { Rack = (ushort)to, Director = (short)from };
        }
    }

    private static bool OnAimJoint(Construct c, int seg)
    {
        for (int s = seg, guard = 0; s > 0 && s <= c.JointCount && guard <= Construct.MaxJoints; guard++)
        {
            if (c.Joints[s - 1].Type is JointType.Turntable or JointType.Motor)
                return true;
            s = c.Joints[s - 1].ParentSeg;
        }
        return false;
    }

    /// <summary>Server, each tick after the guns: each director's racks turn towards where its gunner looks (one look a director a tick, shared with its guns).</summary>
    private static void StepAimRacks(ConstructWorld world, Construct c, IWorldQuery query, int lastDirector, Vector3 directed)
    {
        for (var k = 0; k < c.AimRackCount; k++)
        {
            var r = c.AimRacks[k];
            if (r.Rack >= c.PartCount || r.Director < 0 || r.Director >= c.PartCount || c.Parts[r.Rack].Broken)
                continue;
            if (c.Parts[r.Director].Count is not (var manned and > 0) || manned > c.PartCount)
                continue;
            if (r.Director != lastDirector)
            {
                lastDirector = r.Director;
                directed = GunnerPoint(world, c, manned - 1, query, DirectorReach);
            }
            var at = ConstructRender.PartCentre(c, r.Rack);
            AimSeg(c, c.Parts[r.Rack].Seg, ConstructOrdnance.LaunchDir(c, r.Rack, -1), directed - at, force: false); // (a missile flies at it under its own push: no drop)
        }
    }
}
