using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The ground plane the horde's sums use: on a flat map the world's (x, z, with y up), exactly as before; on a round world
/// (a planetoid, <see cref="GravityFrames.Curved"/>) the tangent plane at <see cref="At"/>, which the zombies' tick sets to
/// the zombie it is thinking for (Karl, 2026-11-30: zombies on Tangle, where up is the planet's, not +Y). Distances
/// "along the ground", heights, yaws and ring offsets all go through here, so a zombie at a planet's equator walks, reaches
/// and closes in as one at its pole. Server thread only (the zombies' tick); no allocation.
/// </summary>
public static class HordeFrame
{
    /// <summary>Where the frame is taken (the zombie being thought for). Ignored on flat maps.</summary>
    public static Vector3 At;

    /// <summary>Up at <see cref="At"/>.</summary>
    public static Vector3 Up => GravityFrames.Curved ? GravityFrames.UpAt(At) : Vector3.UnitY;

    /// <summary>The length of <paramref name="v"/> across up (along the ground).</summary>
    public static float Flat(Vector3 v)
    {
        if (!GravityFrames.Curved)
            return MathF.Sqrt(v.X * v.X + v.Z * v.Z);
        var h = Vector3.Dot(v, GravityFrames.UpAt(At));
        return MathF.Sqrt(MathF.Max(0, v.LengthSquared() - h * h));
    }

    /// <summary>The part of <paramref name="v"/> along up (a height difference).</summary>
    public static float Vert(Vector3 v) => GravityFrames.Curved ? Vector3.Dot(v, GravityFrames.UpAt(At)) : v.Y;

    /// <summary><paramref name="v"/> with its part along up taken out.</summary>
    public static Vector3 Level(Vector3 v)
    {
        if (!GravityFrames.Curved)
            return v with { Y = 0 };
        var up = GravityFrames.UpAt(At);
        return v - up * Vector3.Dot(v, up);
    }

    /// <summary>The yaw that faces along <paramref name="v"/> (the movement input's yaw: the local frame's on a planet).</summary>
    public static float Yaw(Vector3 v) => GravityFrames.Curved ? GravityFrames.YawOf(At, v) : MathF.Atan2(v.X, -v.Z);

    /// <summary>A direction on the ground given as the old world (x, 0, z) numbers: the local frame's on a planet.</summary>
    public static Vector3 Across(float x, float z) => GravityFrames.Curved ? GravityFrames.ToWorld(At, new Vector3(x, 0, z)) : new Vector3(x, 0, z);

    /// <summary>The ground-plane facing for a yaw.</summary>
    public static Vector3 Forward(float yaw) => GravityFrames.Curved ? GravityFrames.FlatForward(At, yaw) : World.FlatForward(yaw);

    /// <summary>A point <paramref name="h"/> metres above <paramref name="p"/>.</summary>
    public static Vector3 Above(Vector3 p, float h) => GravityFrames.Curved ? p + GravityFrames.UpAt(p) * h : p + new Vector3(0, h, 0);
}
