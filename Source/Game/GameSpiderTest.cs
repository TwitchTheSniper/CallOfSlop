using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The window tool's "spider drive" and "spider burn" (Program.WindowShotSpider.cs; a test state, never set in play): one construct
/// driven along its nose and turned as a ship is, hovering, and a burn on top of that for a time, so a Spider aboard feels a moving
/// ship and a hard burn (ConstructRideCling.cs).
/// </summary>
public sealed partial class Game
{
    internal struct SpiderTestDrive
    {
        public ushort Body;
        public float Speed, Turn;
        public Vector3 Burn, BurnVel; // (the burn's acceleration, mover units, world axes; the speed it has given so far)
        public int BurnTicks;
    }

    internal static SpiderTestDrive SpiderTest;

    private static void SpiderTestStep(ConstructWorld world)
    {
        ref var t = ref SpiderTest;
        if (t.Body == 0 || world.Get(t.Body) is not { Anchored: false } c)
            return;
        if (t.BurnTicks > 0)
        {
            t.BurnVel += t.Burn * World.TickDt;
            t.BurnTicks--;
        }
        var vel = Vector3.Transform(-Vector3.UnitZ, c.Rot) * t.Speed + t.BurnVel;
        c.Vel = vel / 0.999f - ConstructGravity.GravityFor(c, c.WorldCom) * World.TickDt; // (as GantryTestDrive: the step's damping and fall made up)
        c.AngVel = new Vector3(0, t.Turn / 0.985f, 0);
        c.SpeedKept = c.Vel.Length() + 1f;
        c.Wake();
    }
}
