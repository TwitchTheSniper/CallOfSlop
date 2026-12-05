using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Sandbox's crowd on a round world (docs/sandbox/MASS-HORDE.md, "On round worlds"): the crowd tiers run in a window a
/// kilometre across in the tangent frame of a point on the ground (HordeCrowd.Window.cs). The first big group lays it round
/// its spot (the group waits the few seconds that takes); while the crowd has zombies the window follows the people it
/// hunts, laid again round them once they stand <see cref="CrowdWindowRecentre"/> m from its middle (the old one runs on
/// meanwhile; the crowd and the mass are carried across). A group spawned outside the window while the crowd has zombies
/// comes as individuals, as past a flat map's grid.
/// </summary>
public sealed partial class Game
{
    /// <summary>The people's middle this far (m) from the window's middle lays a new window round them.</summary>
    public const float CrowdWindowRecentre = 150f;

    /// <summary>A group's spot must be this far (m) inside the window to go into its crowd.</summary>
    public const float CrowdWindowMargin = 30f;

    /// <summary>Would a big zombie group at <paramref name="feet"/> go into the crowd tiers?</summary>
    private bool SandboxCrowdCovers(Vector3 feet)
    {
        if (World.Map.Planetoid is null)
            return HordeCrowd.Covers(World.Map, ZRules.Crowd, feet.X, feet.Z);
        if (!HordeCrowd.Covers(World.Map, ZRules.Crowd, feet.X, feet.Z))
            return false;
        // (an empty crowd's window goes wherever the group is; a crowd with zombies keeps its window round them)
        return Crowd.Total == 0 || Crowd.WindowHolds(feet, CrowdWindowMargin);
    }

    /// <summary>
    /// Server, a big group's job on a round world: is there a window round its spot? If not, one is begun there (an empty
    /// crowd) and the job waits. True: <paramref name="at"/> is now in the window's frame.
    /// </summary>
    private bool SandboxCrowdWindowFor(ref Vector3 at, float radius)
    {
        var margin = MathF.Min(CrowdWindowMargin, radius + 4f);
        if (Crowd.Windowed && !Crowd.WindowBuilding && Crowd.WindowHolds(at, margin))
        {
            at = Crowd.Frame.ToLocal(at);
            return true;
        }
        if (Crowd.WindowBuilding)
            return false; // (the one being laid: wait for it, wherever it is, so two groups never restart each other's)
        if (Crowd.Windowed && Crowd.Total > 0)
        {
            // (A group queued while the crowd was empty, far from the window another group then laid: at the window's edge.)
            var l = Crowd.Frame.ToLocal(at);
            var e = CrowdWindowGround.Half - margin;
            at = new Vector3(Math.Clamp(l.X, -e, e), l.Y, Math.Clamp(l.Z, -e, e));
            return true;
        }
        Crowd.BeginWindow(at);
        Console.WriteLine($"[sandbox] laying a crowd window round {at.X:0}, {at.Y:0}, {at.Z:0}");
        return false;
    }

    /// <summary>
    /// Server, each Sandbox tick: a window being laid gets its slice (put in: the clients get a keyframe with its origin);
    /// otherwise, with zombies in the crowd, the people it hunts too far from the middle begin a new one round them.
    /// </summary>
    private void SandboxCrowdWindowTick()
    {
        if (World.Map.Planetoid is null || !(Crowd.Windowed || Crowd.WindowBuilding))
            return;
        if (Crowd.WindowBuilding)
        {
            if (Crowd.StepWindow())
            {
                _crowdRound = (_crowdRound + 1) & 0xFFFF; // (clients get a keyframe: the window's origin, ZombiesCrowdNet.cs)
                var o = Crowd.Frame.O;
                Console.WriteLine($"[sandbox] crowd window {Crowd.WindowMoves} in at {o.X:0}, {o.Y:0}, {o.Z:0}: laid over {Crowd.WindowBuildTicks} ticks, {Crowd.WindowBuildMs:0} ms "
                    + $"(worst tick {Crowd.WindowWorstStepMs:0.0} ms, put in {Crowd.WindowInstallMs:0.0} ms); {Crowd.Count} particles and {Crowd.MassTotal} in the mass carried, {Crowd.WindowHeld} held at an edge so far");
            }
            return;
        }
        if (Crowd.PatchWindow())
        {
            Console.WriteLine("[sandbox] the ground under the crowd window changed more than its notes keep: laying it again");
            return;
        }
        if (ServerTick % 300 == 0 && Crowd.WindowFloodStale())
        {
            Console.WriteLine("[sandbox] a pit under the crowd window flooded or drained: laying it again");
            return; // (its deep-water walls are laid once: PlanetEditsWater.cs)
        }
        if (Crowd.Total == 0 || ServerTick % 30 != 0)
            return;
        // The people the crowd hunts inside (or near) the window: their middle.
        var f = Crowd.Frame;
        var reach = CrowdWindowGround.Half * 1.5f;
        float sx = 0, sz = 0;
        var n = 0;
        foreach (var p in Players.Values)
        {
            if (!ZPrey(p))
                continue;
            var l = f.ToLocal(p.Position);
            if (MathF.Abs(l.X) > reach || MathF.Abs(l.Z) > reach)
                continue;
            sx += l.X;
            sz += l.Z;
            n++;
        }
        if (n == 0)
            return;
        sx /= n;
        sz /= n;
        if (sx * sx + sz * sz < CrowdWindowRecentre * CrowdWindowRecentre)
            return;
        Crowd.BeginWindow(f.ToWorld(new Vector3(sx, Crowd.GroundAt(Math.Clamp(sx, -400, 400), Math.Clamp(sz, -400, 400)), sz)));
    }

    /// <summary>The frame the drawn crowd is in this frame (the host's window, or a client's picture's; off on a flat map). Set by CrowdView.</summary>
    public CrowdFrame CrowdDrawFrame;

    /// <summary>A yaw in a crowd frame at its point <paramref name="local"/>, as the yaw a body standing there in the world has.</summary>
    internal static float CrowdYawToWorld(in CrowdFrame f, Vector3 local, float yaw)
    {
        if (!f.On)
            return yaw;
        var w = f.ToWorld(local);
        return GravityFrames.YawOf(w, f.DirToWorld(World.FlatForward(yaw)));
    }

    private float CrowdYawToWorld(Vector3 local, float yaw) => CrowdYawToWorld(Crowd.Frame, local, yaw);
}
