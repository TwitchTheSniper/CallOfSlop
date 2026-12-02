using System.Numerics;

namespace CallOfSlop;

public sealed partial class Game
{
    /// <summary>
    /// Server: one zombie of type <paramref name="type"/> (an index into <c>ZRules.Types</c>) rising at <paramref name="feet"/>,
    /// facing <paramref name="face"/>: the window tool's <c>ztype</c> verb, to see a type's size, colours and dress
    /// (Source/Render/ZombieDress.cs). Null with no Sandbox horde map or the individual tier full.
    /// </summary>
    public Zombie? SandboxSpawnTypeAt(Vector3 feet, int type, Vector3 face, double now)
    {
        if (SandboxZMap is not { } zm || type < 0 || type >= ZRules.Types.Count)
            return null;
        var alive = 0;
        for (var i = 0; i < Horde.Count; i++)
            if (Horde[i].State != ZState.Dead)
                alive++;
        if (alive >= CrowdIndividualCap)
            return null;
        _zNow = now;
        HordeSetup(zm);
        var z = SpawnZombie(zm, 0, now, feet, type);
        z.Yaw = z.RenderYaw = GravityFrames.YawOf(feet, face - feet);
        _zAlive++;
        _sbZombieSpawns++;
        return z;
    }
}
