using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Spider shell's look and leg geometry (docs/sandbox/design/four-concepts/spider.md; the mock-up's v23 animatronic drone, Karl
/// 2026-11-30): one place both the part kit (ShellParts.cs writes the Spider Shell, its modules and the leg bank from these pieces) and the
/// rig (SpiderRender.cs, which draws a worn, standing or docking spider from those parts' boxes) read, so the two can't drift.
/// <para>
/// Metres at the Spider's own size (frame scale 0.2). The body frame: its origin at the middle of the chassis, +y up, -z its nose, +x its
/// right. The feet frame (a shell part's origin, where a worn shell's feet are) has the body <see cref="BodyHeight"/> over it. A leg is laid
/// flat in its own frame: its hip pin at the origin, +x out along it, the knee at <see cref="Thigh"/> and the ankle at
/// <see cref="Thigh"/> + <see cref="Shin"/>; its pieces belong to the bone whose band of x their middle is in (<see cref="BoneOf"/>).
/// </para>
/// </summary>
public static class SpiderLook
{
    /// <summary>The frame scale the pieces are drawn at (a frame at another scale draws them times its scale over this).</summary>
    public const float Scale = 0.2f;

    /// <summary>The chassis middle over the feet standing, and lying folded on its belly in a pod.</summary>
    public const float BodyHeight = 0.085f, FoldedBody = 0.037f;

    /// <summary>The leg's bones: hip pin to knee, knee to ankle, and how far the ankle stands over the foot's sole.</summary>
    public const float Thigh = 0.16f, Shin = 0.2f, AnkleUp = 0.02f;

    /// <summary>The leg bank part: its legs' middle line over its foot, the legs' spacing across it, and the middle leg's band (the one the rig draws).</summary>
    public const float LegY = 0.025f, LegPitch = 0.09f, LegBand = 0.045f;

    /// <summary>The hips: their distance out from the middle line, their height in the body frame, and their places along it (front, middle, rear).</summary>
    public const float HipX = 0.121f, HipY = 0.004f;
    public static readonly float[] HipZ = [-0.068f, 0.005f, 0.078f];

    /// <summary>Legs 0 to 2 are the right side's (front, middle, rear), 3 to 5 the left's. The side: +1 right, -1 left.</summary>
    public static float Side(int leg) => leg < 3 ? 1f : -1f;

    /// <summary>The two tripods that step together (the mock-up's alternating gait): right front, left middle, right rear; and the others.</summary>
    public static int Group(int leg) => (leg % 3 + (leg < 3 ? 0 : 1)) % 2;

    /// <summary>A leg's hip pin, in the body frame.</summary>
    public static Vector3 Hip(int leg) => new(Side(leg) * HipX, HipY, HipZ[leg % 3]);

    /// <summary>Where a leg's foot rests standing (the feet frame: on the floor), knees high and feet wide.</summary>
    public static Vector3 RestFoot(int leg) => new(Side(leg) * 0.29f, 0, HipZ[leg % 3] * 2.4f + (leg % 3 == 0 ? -0.07f : leg % 3 == 2 ? 0.05f : 0f));

    /// <summary>Where it rests folded: pulled in towards the puck by <paramref name="tuck"/> (0 to 1, the frame's fold "tuck").</summary>
    public static Vector3 TuckedFoot(int leg, float tuck) => new(Side(leg) * (0.29f - 0.12f * tuck), 0.004f, HipZ[leg % 3] * 1.25f);

    /// <summary>Which bone a leg piece belongs to by its middle's x in the laid leg: 0 the hip servo, 1 the thigh, 2 the shin (the knee drum turns with it), 3 the foot; -1 not the leg's (the bank's mount rail).</summary>
    public static int BoneOf(float x) => x < -0.018f ? -1 : x < 0.022f ? 0 : x < Thigh - 0.012f ? 1 : x < Thigh + Shin - 0.012f ? 2 : 3;

    /// <summary>The start of a bone in the laid leg (its pieces are drawn from there).</summary>
    public static float BoneStart(int bone) => bone switch { 2 => Thigh, 3 => Thigh + Shin, _ => 0f };

    /// <summary>
    /// A leg's four bones (hip servo, thigh, shin, foot) in the frame <paramref name="hip"/> and <paramref name="ankle"/> are in: the servo turns
    /// to face the ankle, the thigh rises to a knee above the line from hip to ankle and the shin comes down to the ankle; the foot's pad
    /// lies flat on a face of up <paramref name="sole"/> under the ankle (default: level, the frame's up). A bone's matrix takes its pieces
    /// from the laid leg (less <see cref="BoneStart"/> and <see cref="LegY"/>). Returns how far the leg is stretched (1: straight).
    /// </summary>
    public static float Bones(Vector3 hip, Vector3 ankle, Span<Matrix4x4> bones, Vector3 sole = default)
    {
        var to = ankle - hip;
        var flat = new Vector2(to.X, to.Z);
        var across = flat.Length();
        var yaw = across > 1e-5f ? MathF.Atan2(-to.Z, to.X) : 0f; // (RotationY(yaw) takes +x to (cos, 0, -sin): towards the ankle)
        var turn = Matrix4x4.CreateRotationY(yaw);
        var d = MathF.Sqrt(across * across + to.Y * to.Y);
        var reach = d / (Thigh + Shin);
        d = Math.Clamp(d, Shin - Thigh + 1e-3f, Thigh + Shin - 1e-4f);
        var line = MathF.Atan2(to.Y, across); // (the hip-to-ankle line's pitch in the leg's plane)
        var a = (Thigh * Thigh - Shin * Shin + d * d) / (2 * d);
        var b = MathF.Sqrt(MathF.Max(0, Thigh * Thigh - a * a));
        var knee = new Vector2(MathF.Cos(line) * a - MathF.Sin(line) * b, MathF.Sin(line) * a + MathF.Cos(line) * b); // (above the line: knees high)
        var end = new Vector2(MathF.Cos(line) * d, MathF.Sin(line) * d);
        var thighPitch = MathF.Atan2(knee.Y, knee.X);
        var shinPitch = MathF.Atan2(end.Y - knee.Y, end.X - knee.X);
        var kneeAt = hip + Vector3.Transform(new Vector3(knee.X, knee.Y, 0), turn);
        var ankleAt = hip + Vector3.Transform(new Vector3(end.X, end.Y, 0), turn);
        bones[0] = turn * Matrix4x4.CreateTranslation(hip);
        bones[1] = Matrix4x4.CreateRotationZ(thighPitch) * turn * Matrix4x4.CreateTranslation(hip);
        bones[2] = Matrix4x4.CreateRotationZ(shinPitch) * turn * Matrix4x4.CreateTranslation(kneeAt);
        bones[3] = sole.LengthSquared() > 1e-6f && sole.Y < 0.9999f
            ? turn * Matrix4x4.CreateFromQuaternion(ConstructRide.TurnBetween(Vector3.UnitY, Vector3.Normalize(sole))) * Matrix4x4.CreateTranslation(ankleAt)
            : turn * Matrix4x4.CreateTranslation(ankleAt);
        return reach;
    }

    // ---- The pieces --------------------------------------------------------------------------------------------------
    // Each look piece is a box ('b'), a cylinder along an axis ('x', 'y', 'z'; 't': along z, tapered to a point at its -z end), a sphere ('s')
    // or a hull ('h', its Points). Every piece is at least a centimetre each way (the part kit grows a thinner detail to 16 mm). Pieces that meet
    // overlap by 2 mm or more, never on one plane (z-fighting.md).

    public const string Paint = "#80868c", Dark = "#30353b", Orange = "#d9731a", Chrome = "#d5d9de", Rubber = "#15171a", Copper = "#c27a45",
        Lens = "#0d1620", Glow = "#56e0ff", Tank = "#b8a238", Hazard = "#e0b21c", Case = "#9aa1a8", HeadRed = "#b5371f", Foam = "#c9a227",
        Fuel = "#d9d4b4", Cell = "#2f6f9a", Lamp = "#3cff6a";

    /// <summary>The knee lamp's colour while its leg is in the air (green while planted).</summary>
    public static readonly Vector3 LampAir = new(1f, 0.69f, 0.13f);

    public readonly record struct Piece(Vector3 Lo, Vector3 Hi, string Colour, char Shape = 'b', bool Glow = false, Vector3[]? Points = null);

    /// <summary>The least a piece is each way: a part's box under a centimetre is refused, and a box of exactly one can round under it.</summary>
    public const float Least = 0.012f;

    private static Piece P(float x0, float y0, float z0, float x1, float y1, float z1, string c, char shape = 'b', bool glow = false)
    {
        var lo = new Vector3(MathF.Min(x0, x1), MathF.Min(y0, y1), MathF.Min(z0, z1));
        var hi = new Vector3(MathF.Max(x0, x1), MathF.Max(y0, y1), MathF.Max(z0, z1));
        for (var a = 0; a < 3; a++)
            if (hi[a] - lo[a] < Least)
            {
                var mid = (lo[a] + hi[a]) * 0.5f;
                (lo[a], hi[a]) = (mid - Least * 0.5f, mid + Least * 0.5f); // (grown about its middle)
            }
        return new(lo, hi, c, shape, glow);
    }

    /// <summary>A cylinder along <paramref name="axis"/> of radius <paramref name="r"/> round (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>), from <paramref name="a0"/> to <paramref name="a1"/> along it.</summary>
    private static Piece Cyl(char axis, float x, float y, float z, float r, float a0, float a1, string c, bool glow = false) => axis switch
    {
        'x' => P(a0, y - r, z - r, a1, y + r, z + r, c, 'x', glow),
        'y' => P(x - r, a0, z - r, x + r, a1, z + r, c, 'y', glow),
        _ => P(x - r, y - r, a0, x + r, y + r, a1, c, axis, glow),
    };

    private static Piece Ball(float x, float y, float z, float r, string c) => P(x - r, y - r, z - r, x + r, y + r, z + r, c, 's');

    /// <summary>The chassis, in the body frame: a hexagonal puck, an open frame of rails over its power bay, six hip mounts, the rear bay and the optics head. The Spider Shell part's first boxes, in this order (the rig draws these as its body).</summary>
    public static List<Piece> Chassis()
    {
        var list = new List<Piece>();
        // The puck: a hexagon long nose to tail, a little wider at its foot.
        var pts = new Vector3[12];
        (float X, float Z)[] ring = [(0, -0.155f), (0.1f, -0.078f), (0.1f, 0.078f), (0, 0.155f), (-0.1f, 0.078f), (-0.1f, -0.078f)];
        for (var k = 0; k < 6; k++)
        {
            pts[k] = new Vector3(ring[k].X, 0.02f, ring[k].Z);
            pts[k + 6] = new Vector3(ring[k].X * 1.08f, -0.025f, ring[k].Z * 1.08f);
        }
        list.Add(new Piece(new Vector3(-0.108f, -0.025f, -0.1674f), new Vector3(0.108f, 0.02f, 0.1674f), Dark, 'h', Points: pts));
        // The open frame over the power bay: side rails (the right one in safety orange, as the mock-up's), a bar at each end.
        list.Add(P(0.068f, 0.018f, -0.1f, 0.08f, 0.03f, 0.1f, Orange));
        list.Add(P(-0.08f, 0.018f, -0.1f, -0.068f, 0.03f, 0.1f, Paint));
        list.Add(P(-0.066f, 0.019f, -0.112f, 0.066f, 0.029f, -0.1f, Paint));
        list.Add(P(-0.066f, 0.019f, 0.1f, 0.066f, 0.029f, 0.112f, Paint));
        // The hip mounts: a shelf the servo sits in, out of the puck's side.
        for (var leg = 0; leg < 6; leg++)
        {
            var h = Hip(leg);
            list.Add(P(Side(leg) * 0.092f, -0.016f, h.Z - 0.022f, Side(leg) * 0.13f, 0.012f, h.Z + 0.022f, Paint));
        }
        // The rear bay: walls, a back and slats over it, where the laser's capacitor or the punch's air bottle sits.
        list.Add(P(-0.042f, 0.021f, 0.045f, -0.031f, 0.056f, 0.101f, Paint));
        list.Add(P(0.031f, 0.021f, 0.045f, 0.042f, 0.056f, 0.101f, Paint));
        list.Add(P(-0.04f, 0.021f, 0.103f, 0.04f, 0.056f, 0.114f, Paint));
        foreach (var z in (ReadOnlySpan<float>)[0.054f, 0.07f, 0.086f])
            list.Add(P(-0.045f, 0.056f, z - 0.006f, 0.045f, 0.068f, z + 0.006f, Paint));
        // The optics head, low and forward: a block, a dark brow, one main lens with its glow and two small ones.
        list.Add(P(-0.0375f, -0.018f, -0.19f, 0.0375f, 0.027f, -0.13f, Paint));
        list.Add(P(-0.04f, 0.021f, -0.18f, 0.04f, 0.033f, -0.158f, Dark));
        list.Add(Cyl('z', 0, 0.004f, 0, 0.017f, -0.205f, -0.186f, Lens));
        list.Add(Cyl('z', 0, 0.004f, 0, 0.006f, -0.212f, -0.202f, Glow, glow: true));
        foreach (var sx in (ReadOnlySpan<float>)[-1f, 1f])
            list.Add(Cyl('z', sx * 0.026f, 0.016f, 0, 0.006f, -0.2f, -0.188f, Lens));
        return list;
    }

    /// <summary>The Cutter Laser (body frame): its capacitor in the rear bay, and under the belly the boom, retracted, its swing arm folded back and the emitter at its end.</summary>
    public static List<Piece> Laser() =>
    [
        Cyl('z', 0, 0.038f, 0, 0.016f, 0.05f, 0.1f, Orange),
        Cyl('z', 0, 0.038f, 0, 0.0175f, 0.07f, 0.08f, Hazard),
        Cyl('z', 0, 0.038f, 0, 0.006f, 0.042f, 0.054f, Chrome),
        P(-0.025f, -0.035f, -0.03f, 0.025f, -0.024f, 0.07f, Dark), // the boom's rail plate on the belly
        P(-0.008f, -0.046f, -0.15f, 0.008f, -0.033f, 0.1f, Chrome), // the boom's slide, in
        P(-0.011f, -0.058f, -0.15f, 0.011f, -0.044f, 0f, Orange), // the swing arm, folded back along it
        Cyl('y', 0, 0, -0.15f, 0.013f, -0.054f, -0.04f, Dark), // its pivot hub
        Cyl('y', 0, 0, 0, 0.01f, -0.07f, -0.05f, Dark), // the emitter
        Cyl('y', 0, 0, 0, 0.005f, -0.076f, -0.066f, "#ff3b2f", glow: true), // its lens
    ];

    /// <summary>The Punch Ram (body frame): a dented air bottle in the rear bay with its gauge, a compressor beside the power bay and the ram under the nose with its chisel.</summary>
    public static List<Piece> Punch() =>
    [
        Cyl('z', 0, 0.038f, 0, 0.016f, 0.05f, 0.1f, Tank),
        Ball(0, 0.038f, 0.05f, 0.016f, Tank) with { Lo = new Vector3(-0.016f, 0.022f, 0.044f), Hi = new Vector3(0.016f, 0.054f, 0.056f) },
        Cyl('y', 0, 0, 0.085f, 0.006f, 0.052f, 0.064f, Chrome), // the gauge
        P(0.038f, 0.02f, 0f, 0.062f, 0.045f, 0.035f, Dark), // the compressor, on the right of the power bay
        P(0.036f, 0.043f, 0.004f, 0.064f, 0.053f, 0.014f, Paint), // its fins
        P(0.036f, 0.043f, 0.021f, 0.064f, 0.053f, 0.031f, Paint),
        P(-0.015f, -0.03f, -0.17f, 0.015f, -0.018f, -0.13f, Dark), // the ram's mount under the nose
        Cyl('y', 0, 0, -0.15f, 0.016f, -0.066f, -0.028f, Orange), // the ram
        Cyl('y', 0, 0, -0.15f, 0.005f, -0.078f, -0.062f, Chrome), // its rod
        Cyl('y', 0, 0, -0.15f, 0.007f, -0.083f, -0.073f, Dark), // the hardened chisel
    ];

    /// <summary>The Spider Battery (body frame): a case on the puck in the power bay and four cells across it, seen through the open frame, and two charge lamps.</summary>
    public static List<Piece> Battery()
    {
        var list = new List<Piece> { P(-0.05f, 0.019f, -0.072f, 0.05f, 0.034f, 0.024f, Dark) };
        foreach (var z in (ReadOnlySpan<float>)[-0.0575f, -0.0345f, -0.0115f, 0.0115f])
            list.Add(Cyl('x', 0, 0.044f, z, 0.011f, -0.0425f, 0.0425f, Cell));
        list.Add(P(0.046f, 0.022f, -0.05f, 0.056f, 0.032f, -0.04f, Lamp, glow: true));
        list.Add(P(0.046f, 0.022f, -0.03f, 0.056f, 0.032f, -0.02f, Lamp, glow: true));
        return list;
    }

    /// <summary>The Spider RC Engine (body frame): an upright air-cooled single on two bearer rails, its finned barrel and red head, glow plug, flywheel, carburettor and filter, fuel tank and a tuned pipe out the back (+z).</summary>
    public static List<Piece> Engine() =>
    [
        P(-0.022f, 0.019f, -0.085f, -0.012f, 0.029f, 0.04f, Paint), // the bearer rails
        P(0.012f, 0.019f, -0.085f, 0.022f, 0.029f, 0.04f, Paint),
        Cyl('z', 0, 0.045f, 0, 0.017f, -0.036f, 0f, Case), // the crankcase
        Cyl('y', 0, 0, -0.02f, 0.012f, 0.058f, 0.09f, Case), // the barrel
        P(-0.017f, 0.064f, -0.037f, 0.017f, 0.074f, -0.003f, Dark), // its cooling fins
        P(-0.017f, 0.077f, -0.037f, 0.017f, 0.087f, -0.003f, Dark),
        P(-0.016f, 0.085f, -0.036f, 0.016f, 0.096f, -0.004f, HeadRed), // the anodised head
        Cyl('y', 0, 0, -0.02f, 0.005f, 0.094f, 0.106f, Copper), // the glow plug
        Cyl('z', 0, 0.045f, 0, 0.02f, -0.002f, 0.009f, Dark), // the flywheel
        P(0.016f, 0.055f, -0.026f, 0.03f, 0.067f, -0.014f, Case), // the carburettor
        Cyl('x', 0, 0.061f, -0.02f, 0.008f, 0.028f, 0.044f, Foam), // its foam filter
        P(0.024f, 0.028f, -0.072f, 0.046f, 0.05f, -0.044f, Fuel), // the fuel tank
        Cyl('z', -0.05f, 0.045f, 0, 0.009f, -0.012f, 0.05f, Case), // the tuned pipe
        Cyl('z', -0.05f, 0.045f, 0, 0.005f, 0.048f, 0.088f, Dark), // its stinger, out the back
    ];

    /// <summary>A Stinger Limb, the right one (body frame; the left is mirrored): folded like a mantis under the head, its spike forward.</summary>
    public static List<Piece> Stinger() =>
    [
        Ball(0.042f, -0.018f, -0.15f, 0.01f, Orange), // the shoulder
        P(0.036f, -0.013f, -0.24f, 0.048f, -0.001f, -0.153f, Paint), // the upper limb, forward
        Ball(0.042f, -0.007f, -0.245f, 0.01f, Orange), // the elbow
        P(0.037f, -0.06f, -0.25f, 0.047f, -0.012f, -0.24f, Orange), // the forearm, folded down
        P(0.037f, -0.063f, -0.29f, 0.047f, -0.053f, -0.242f, Dark, 't'), // the spike, forward
        Ball(0.042f, -0.058f, -0.29f, 0.006f, Copper), // its electrode tip
    ];

    /// <summary>One leg laid flat (its own frame: the hip pin at the origin, out along +x): hip servo, open twin-rail thigh with its lift cylinder, the knee drum with its lamp, the shin blade and spring strut, the ankle ball and the magnet foot with its spines.</summary>
    public static List<Piece> Leg() =>
    [
        Cyl('y', 0, 0, 0, 0.016f, -0.015f, 0.015f, Dark), // the hip servo
        Cyl('y', 0, 0, 0, 0.012f, 0.013f, 0.023f, Chrome), // its cap
        Cyl('z', 0, 0, 0, 0.005f, -0.02f, 0.02f, Chrome), // the hip pin
        P(0.012f, -0.011f, 0.002f, 0.15f, 0.011f, 0.014f, Paint), // the thigh's two rails
        P(0.012f, -0.011f, -0.014f, 0.15f, 0.011f, -0.002f, Paint),
        Cyl('z', 0.045f, 0, 0, 0.005f, -0.016f, 0.016f, Dark), // cross pins between them
        Cyl('z', 0.08f, 0, 0, 0.005f, -0.016f, 0.016f, Dark),
        Cyl('z', 0.115f, 0, 0, 0.005f, -0.016f, 0.016f, Dark),
        Cyl('x', 0, 0.018f, 0, 0.006f, 0.03f, 0.08f, Dark), // the lift cylinder
        Cyl('x', 0, 0.018f, 0, 0.005f, 0.078f, 0.13f, Chrome), // its rod
        Cyl('z', Thigh, 0, 0, 0.014f, -0.015f, 0.015f, Orange), // the knee drum
        Cyl('z', Thigh, 0, 0, 0.009f, -0.018f, 0.018f, Dark), // its axle
        P(Thigh - 0.005f, 0.012f, -0.005f, Thigh + 0.005f, 0.022f, 0.005f, Lamp, glow: true), // its lamp: amber while the leg is in the air
        P(0.17f, -0.007f, -0.006f, 0.345f, 0.007f, 0.006f, Dark), // the shin blade
        P(0.18f, -0.0095f, -0.0075f, 0.28f, 0.0095f, 0.0075f, Paint), // its guard
        Cyl('x', 0, -0.014f, 0, 0.005f, 0.2f, 0.3f, Chrome), // the spring strut down its back
        Ball(Thigh + Shin, 0, 0, 0.009f, Chrome), // the ankle ball
        Cyl('y', Thigh + Shin, 0, 0, 0.022f, -AnkleUp, -AnkleUp + 0.014f, Dark), // the magnet foot
        Cyl('y', Thigh + Shin, 0, 0, 0.025f, -AnkleUp + 0.001f, -AnkleUp + 0.013f, Hazard), // its ring
        P(Thigh + Shin + 0.022f, -AnkleUp + 0.0015f, -0.005f, Thigh + Shin + 0.038f, -AnkleUp + 0.0135f, 0.005f, Chrome), // three spines round it
        P(Thigh + Shin - 0.005f, -AnkleUp + 0.0015f, 0.022f, Thigh + Shin + 0.005f, -AnkleUp + 0.0135f, 0.038f, Chrome),
        P(Thigh + Shin - 0.005f, -AnkleUp + 0.0015f, -0.038f, Thigh + Shin + 0.005f, -AnkleUp + 0.0135f, -0.022f, Chrome),
    ];

    /// <summary>A module's pieces (body frame) as its part has them: its origin, where its part's origin (its bottom, middle across) sits on the body.</summary>
    public static Vector3 Origin(List<Piece> pieces)
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var p in pieces)
            (lo, hi) = (Vector3.Min(lo, p.Lo), Vector3.Max(hi, p.Hi));
        return new Vector3(MathF.Round((lo.X + hi.X) * 0.5f, 3), lo.Y, MathF.Round((lo.Z + hi.Z) * 0.5f, 3));
    }

    /// <summary>The pieces of a spider module of <paramref name="kind"/> (body frame), or null: drawn as nothing of its own (a head and a tool arm are drawn as the chassis's head and a stinger).</summary>
    public static List<Piece>? Of(ShellModuleKind kind) => kind switch
    {
        ShellModuleKind.Laser => Laser(),
        ShellModuleKind.Punch => Punch(),
        ShellModuleKind.Battery => Battery(),
        ShellModuleKind.Engine => Engine(),
        ShellModuleKind.Stinger => Stinger(),
        _ => null,
    };
}
