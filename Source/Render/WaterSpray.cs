using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Spray, mist and sound where a planetoid's rivers run white (<see cref="Planetoid.WhiteWater"/>; Tangle terrain wave 3).
/// At a fall's foot a cloud of spray boils up and drifts downstream, thicker the further the water drops, with mist along
/// its face; rapids throw small puffs off the surface. Two sounds follow the camera: a falls' roar and the rapids' rush,
/// each as loud as the white water near it, from the side it is on. Looks and sound only, worked out on each PC from the
/// world file: nothing on the wire, nothing in the simulation.
///
/// Kept cheap: the spots within <see cref="HearRange"/> are picked out twice a second into a fixed list, the particles go
/// into the one pool at the Particles setting's share (<see cref="Fx.Share"/>) and only within <see cref="SprayRange"/>.
/// Nothing allocates in a steady frame.
/// </summary>
public static class WaterSpray
{
    /// <summary>White water further than this from the eye is not heard (m).</summary>
    public const float HearRange = 700f;

    /// <summary>White water further than this throws no spray (m); it thins from half of it.</summary>
    public const float SprayRange = 320f;

    /// <summary>Spots looked at in a frame at most (the nearest are kept when more lie in range).</summary>
    private const int MaxNear = 256;

    private static readonly int[] _near = new int[MaxNear];
    private static readonly float[] _nearDist = new float[MaxNear];
    private static int _nearCount;
    private static Planetoid? _planet;
    private static double _last = -1, _nextPick;
    private static uint _seed = 0x6C8E9CF5;

    /// <summary>The frame's loudness of falls and rapids (0 to 1), for a check by hand.</summary>
    public static float Roar, Rush;

    /// <summary>Puffs made so far.</summary>
    public static long Puffs;

    private static float Rand()
    {
        _seed ^= _seed << 13;
        _seed ^= _seed >> 17;
        _seed ^= _seed << 5;
        return (_seed >> 8) / 16777216f;
    }

    /// <summary>This frame's spray and sound round <paramref name="eye"/>.</summary>
    public static void Frame(Planetoid? planet, Vector3 eye, double now, Audio audio)
    {
        if (planet == null || planet.WhiteWater.Length == 0)
        {
            Stop(audio);
            return;
        }
        var dt = _last < 0 ? 0f : (float)Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        var spots = planet.WhiteWater;
        var centre = planet.Center;
        if (!ReferenceEquals(planet, _planet) || now >= _nextPick || dt <= 0f)
        {
            _planet = planet;
            _nextPick = now + 0.5;
            Pick(spots, eye - centre);
        }

        float roar = 0, rush = 0;
        var roarDir = Vector3.Zero;
        var rushDir = Vector3.Zero;
        for (var k = 0; k < _nearCount; k++)
        {
            ref readonly var s = ref spots[_near[k]];
            var at = centre + s.Rel;
            var to = at - eye;
            var d = MathF.Max(to.Length(), 1f);
            // Loudness: a fall by its drop (a 10 m fall heard clearly at 60 m), rapids by their steepness, falling off
            // with the square of the distance past a few metres.
            var near = 12f / MathF.Max(d, 12f);
            if (s.Falls)
            {
                var w = MathF.Min(s.Drop / 10f, 4f) * near * near * 25f;
                roar += w;
                roarDir += to / d * w;
            }
            else
            {
                var w = MathF.Min(s.Drop / 6f, 1f) * near * near * 4f;
                rush += w;
                rushDir += to / d * w;
            }
            if (dt > 0f && d < SprayRange)
                Spray(in s, at, d, dt);
        }
        Roar = roar / (1f + roar);
        Rush = rush / (1f + rush);
        audio.WhiteWater(Roar, Pan(eye, roarDir), Rush, Pan(eye, rushDir));
    }

    /// <summary>Where a loop sounds from: a few metres from the eye, on the side the water is.</summary>
    private static Vector3 Pan(Vector3 eye, Vector3 dir)
    {
        var l = dir.Length();
        return l > 1e-6f ? eye + dir / l * 3f : eye;
    }

    private static void Pick(Planetoid.WhiteWaterSpot[] spots, Vector3 rel)
    {
        _nearCount = 0;
        const float range2 = HearRange * HearRange;
        for (var i = 0; i < spots.Length; i++)
        {
            var d2 = Vector3.DistanceSquared(spots[i].Rel, rel);
            if (d2 > range2)
                continue;
            if (_nearCount < MaxNear)
            {
                _near[_nearCount] = i;
                _nearDist[_nearCount++] = d2;
                continue;
            }
            var far = 0;
            for (var k = 1; k < MaxNear; k++)
                if (_nearDist[k] > _nearDist[far])
                    far = k;
            if (d2 < _nearDist[far])
            {
                _near[far] = i;
                _nearDist[far] = d2;
            }
        }
    }

    private static void Spray(in Planetoid.WhiteWaterSpot s, Vector3 at, float d, float dt)
    {
        var side = Vector3.Cross(s.Up, s.Flow);
        var thin = d < SprayRange * 0.5f ? 1f : 1f - (d - SprayRange * 0.5f) / (SprayRange * 0.5f);
        var grow = 1f + d / 120f; // (far off, fewer and bigger puffs: the same cloud for less)
        if (s.Falls)
        {
            var drop = MathF.Min(s.Drop, 120f);
            var width = MathF.Max(s.Half, 2f);
            // The cloud at the foot: boils up and drifts on downstream.
            for (var k = Fx.Share((6f + drop * 0.3f) * MathF.Sqrt(width / 4f) * thin / grow * dt); k > 0; k--)
            {
                var pos = at + side * ((Rand() * 2f - 1f) * width * 0.9f) + s.Flow * (Rand() * 4f - 1f) + s.Up * (Rand() * 1.5f);
                var vel = s.Up * (1.5f + Rand() * (1.5f + MathF.Min(drop * 0.08f, 6f))) + s.Flow * (1f + Rand() * 2.5f) + side * ((Rand() - 0.5f) * 2f);
                Fx.Emit(FxKind.Spray, pos, vel, (2f + Rand() * 2f + MathF.Min(drop * 0.05f, 4f)) * grow, 4f + Rand() * 3f, Fx.White);
                Puffs++;
            }
            // Mist down the face: a thin veil where the water falls.
            var top = _planet!.Center + s.Top;
            for (var k = Fx.Share(drop * 0.1f * MathF.Sqrt(width / 4f) * thin / grow * dt); k > 0; k--)
            {
                var t = MathF.Sqrt(Rand()); // (more of it low down, where the falling water has broken up)
                var pos = Vector3.Lerp(top, at, t) + side * ((Rand() * 2f - 1f) * width * 0.8f) + s.Up * 0.5f;
                var vel = s.Flow * (0.6f + Rand()) + s.Up * (Rand() * 0.6f);
                Fx.Emit(FxKind.Spray, pos, vel, (1.0f + Rand() * 1.2f) * grow, 2.5f + Rand() * 1.5f, Fx.Tint(Vector3.One, 0.7f));
                Puffs++;
            }
        }
        else
        {
            // Rapids: small puffs off the white water, carried along.
            var steep = MathF.Min(s.Drop / 6f, 1f);
            var width = MathF.Max(s.Half, 1.5f);
            for (var k = Fx.Share(1.5f * steep * width / 4f * thin / grow * dt); k > 0; k--)
            {
                var pos = at + side * ((Rand() * 2f - 1f) * width * 0.8f) + s.Flow * ((Rand() - 0.5f) * 24f) + s.Up * 0.3f;
                var vel = s.Up * (0.6f + Rand() * 0.9f) + s.Flow * (1.5f + Rand() * 2f);
                Fx.Emit(FxKind.Spray, pos, vel, (0.6f + Rand() * 0.6f) * grow, 1.4f + Rand() * 1f, Fx.Tint(Vector3.One, 0.6f));
                Puffs++;
            }
        }
    }

    /// <summary>No white water near (another world, the menus): the sounds off.</summary>
    public static void Stop(Audio? audio)
    {
        _last = -1;
        _nearCount = 0;
        _planet = null;
        Roar = Rush = 0f;
        audio?.WhiteWaterStop();
    }
}
