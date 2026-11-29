using System.Numerics;

namespace CallOfSlop;

public sealed partial class Construct
{
    /// <summary>
    /// How hot each side of the body's skin is from the air it meets (K over the air's own), its six faces in the body's frame: +X, -X,
    /// +Y, -Y, +Z, -Z (<see cref="ReentryHeat"/>). Null until it first heats.
    /// </summary>
    public float[]? HeatFaces;

    /// <summary>The way the air meets the body (its frame, unit: the way it moves through the air), and when its heat was last stepped (s).</summary>
    public Vector3 HeatFlow;
    public double HeatAt = -1;
}

/// <summary>
/// Reentry heat (landing and orbit atmosphere step 6, Karl 2026-11-29: SCALED for these small worlds). At their orbital speeds (350 to
/// 620 m/s) real air would warm a hull by under 200 K and never make it glow, so heat is worked out as if a body went
/// <see cref="SpeedScale"/> times as fast past <see cref="FloorSpeed"/> (so no plane or hovering ship ever glows, and an orbital entry
/// that isn't braked does): its stagnation rise v^2 / 2 cp, taken in by how thick the air is (thin air at the edge of space heats slowly),
/// on each face of the body by how squarely it meets the flow. Each face eases to that (fast up, slow down as it radiates). One step a
/// frame for a drawn ship, from its speed through the air, on every peer alike: it is only the look so far (the glow,
/// Renderer.Design.cs); what it does to the cladding and the hull comes after.
/// </summary>
public static class ReentryHeat
{
    /// <summary>Heat is worked out as if a body went this many times its speed past <see cref="FloorSpeed"/> (m/s).</summary>
    public const float SpeedScale = 4.5f, FloorSpeed = 240f;

    /// <summary>The air's heat capacity (J/kg K): a stagnation point warms by v^2 / 2 cp.</summary>
    public const float Cp = 1005f;

    /// <summary>How fast a face eases to its heat while heating (a second, at full air), and how fast it cools.</summary>
    public const float HeatIn = 0.5f, CoolOut = 0.07f;

    /// <summary>Air this thick (of sea level's) heats a face as fast as it gets; thinner air, by its square root.</summary>
    public const float FullAir = 0.2f;

    /// <summary>Over this heat (K) a face starts to glow dull red; at <see cref="GlowFull"/> it is at its brightest, orange-white.</summary>
    public const float GlowFrom = 550f, GlowFull = 1500f;

    /// <summary>A check's stand-in speed (m/s, the window tool's "reentry"): every body's heat worked out as if it fell belly first at it. 0: off.</summary>
    public static float TestSpeed;

    private static readonly Vector3[] Normals = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];

    /// <summary>The heat a face that meets the flow head on settles to at this speed through air this thick (K).</summary>
    public static float StagnationRise(float speed, float air)
    {
        var v = MathF.Max(speed - FloorSpeed, 0f) * SpeedScale;
        return v * v / (2f * Cp) * Intake(air);
    }

    private static float Intake(float air) => air <= 0f ? 0f : MathF.Min(1f, MathF.Sqrt(air / FullAir));

    /// <summary>
    /// Steps <paramref name="c"/>'s face heats to <paramref name="now"/> (s), from <paramref name="vel"/> (its speed through the air, world)
    /// and its turn <paramref name="rot"/>. Nothing (and no allocation) while it is cold and slow, or off a world with air.
    /// </summary>
    public static void Step(Construct c, Vector3 vel, Quaternion rot, double now)
    {
        var dt = c.HeatAt < 0 ? 0f : (float)Math.Clamp(now - c.HeatAt, 0, 0.25);
        c.HeatAt = now;
        if (TestSpeed > 0f)
            vel = -ConstructPhysics.HoldUp(c.WorldCom) * TestSpeed;
        var speed = vel.Length();
        var air = speed > FloorSpeed && World.Map.Planetoid != null ? ConstructAir.DragShare(c.WorldCom) : 0f;
        var rise = StagnationRise(speed, air);
        if (c.HeatFaces == null)
        {
            if (rise <= 1f)
                return;
            c.HeatFaces = new float[6]; // (once, the first time it heats)
        }
        if (dt <= 0f)
            return;
        var flow = speed > 1f ? Vector3.Transform(vel / speed, Quaternion.Conjugate(rot)) : c.HeatFlow;
        if (speed > 1f)
            c.HeatFlow = flow;
        var take = 1f - MathF.Exp(-dt * HeatIn * MathF.Max(Intake(air), 0.15f));
        var lose = 1f - MathF.Exp(-dt * CoolOut);
        for (var k = 0; k < 6; k++)
        {
            var meet = MathF.Max(Vector3.Dot(Normals[k], flow), 0f);
            var target = rise * meet * MathF.Sqrt(meet); // (a face square on takes it all; one the flow runs along, little)
            ref var h = ref c.HeatFaces[k];
            h += (target - h) * (target > h ? take : lose);
            if (h < 0.5f)
                h = 0f;
        }
    }

    /// <summary>The hottest face of <paramref name="c"/> (K over the air), 0 when it has never heated.</summary>
    public static float Hottest(Construct c)
    {
        if (c.HeatFaces is not { } f)
            return 0f;
        var m = 0f;
        for (var k = 0; k < 6; k++)
            m = MathF.Max(m, f[k]);
        return m;
    }
}
