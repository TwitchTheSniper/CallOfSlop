using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Lightning for the tropical rain (<see cref="RainStorm"/>), ported from the planet engine (Game-Engine's
/// src/Planet.Weather/Lightning.cs): a flash's light over time and the shape of a ground flash's channel. A negative
/// ground flash is a stepped leader (a tortuous channel kinking every couple of hundred metres, with branches that point
/// down and end in the air, sometimes a second ground contact) then one to six return strokes tens of milliseconds
/// apart, the later ones lighting only the main channel, some held by a continuing current; a flash inside the cloud
/// glows for a few tenths of a second with recoil pulses. Everything comes from the flash's seed, so every PC draws the
/// same bolt. The channels are built in the flash's own frame (up from the ground under it) and laid on the planetoid's
/// curve, into a small store the renderer uploads when <see cref="Version"/> changes. Allocation-free.
/// </summary>
public static class LightningBolt
{
    public const int MaxSegments = 128, MaxStrokes = 6;

    /// <summary>A flash is dark from this age on (s).</summary>
    public const float MaxDuration = 1.5f;

    /// <summary>How far a flash's light spreads over the ground (m): the half-light distance from the point under it.</summary>
    public const float GroundReach = 3000;

    /// <summary>The ground's light from a flash at its brightest, as a share of the noon sun.</summary>
    public const float GroundPeak = 0.35f;

    /// <summary>The main channel's weight (branches are lighter).</summary>
    public const float Main = 1f;

    /// <summary>Segment ends (world), two a segment, <see cref="MaxSegments"/> a flash.</summary>
    public static readonly Vector3[] Points = new Vector3[RainStorm.MaxFlashes * MaxSegments * 2];

    /// <summary>Each segment's weight (1 the main channel) and how far along the leader's path it is (0..1).</summary>
    public static readonly float[] Weight = new float[RainStorm.MaxFlashes * MaxSegments], Order = new float[RainStorm.MaxFlashes * MaxSegments];

    /// <summary>Each flash's segment count, and where its channel leaves the cloud base (world).</summary>
    public static readonly int[] Segments = new int[RainStorm.MaxFlashes];

    /// <summary>Changes whenever a channel is built: the renderer re-uploads then.</summary>
    public static int Version { get; private set; }

    private static readonly Vector3[] Nodes = new Vector3[MaxSegments + 1];
    private static readonly float[] NodeLen = new float[MaxSegments + 1];
    private static uint _rng;
    private static Vector3 _up, _east, _north, _centre;
    private static float _ground;
    private static Planetoid? _pl;

    /// <summary>The ground's distance from the centre under unit <paramref name="dir"/>, from the features' smooth height (no tiles: a strike kilometres off has none loaded).</summary>
    public static float GroundRadius(Planetoid pl, Vector3 dir) => (float)(pl.Radius + pl.HeightAt(dir.X, dir.Y, dir.Z));

    private static float Smooth(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static uint Hash(uint x)
    {
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return x;
    }

    /// <summary>The n-th random number (0..1) of a flash's seed: its strokes' timing, the same in every viewer.</summary>
    private static float Rand(float seed, int n) => Hash((uint)(seed * 16_777_216f) * 0x9E3779B1u + (uint)n * 0x85EBCA77u) / 4_294_967_296f;

    private static float Random01()
    {
        _rng = Hash(_rng + 0x9E3779B9u);
        return _rng / 4_294_967_296f;
    }

    /// <summary>The share of flashes that go to ground for a cold cloud depth (km from the freezing level to the top):
    /// Price and Rind's intra-cloud to ground ratio, 0.021 H^4 - 0.648 H^3 + 7.49 H^2 - 36.54 H + 63.09, held to 2..20.</summary>
    public static float GroundShare(float coldDepthKm)
    {
        var h = Math.Clamp(coldDepthKm, 5.5f, 14);
        var z = (((0.021f * h - 0.648f) * h + 7.49f) * h - 36.54f) * h + 63.09f;
        return 1 / (1 + Math.Clamp(z, 2, 20));
    }

    /// <summary>
    /// How much a flash of brightness b lights the ground d m from it, as a share of the noon sun: an inverse square
    /// softened over <see cref="GroundReach"/> (the glowing cloud base is kilometres across), times a cosine towards it.
    /// </summary>
    public static float GroundLight(float b, float d, float cosine)
    {
        var fall = GroundReach * GroundReach / (d * d + GroundReach * GroundReach);
        return GroundPeak * MathF.Max(b, 0) * fall * (0.6f + 0.4f * Math.Clamp(cosine, -1, 1));
    }

    /// <summary>A flash's brightness at an age (s): see the planet engine's Lightning.Light.</summary>
    public static float Light(float age, bool ground, int strokes, bool positive, float seed) => Light(age, ground, strokes, positive, seed, out _, out _);

    /// <summary>
    /// A flash's brightness at an age (s), the newest return stroke so far (-1 while the leader is still stepping down)
    /// and how far the leader has come (0..1). A ground flash: a faint stepped leader for 15-35 ms, then its return
    /// strokes about 60 ms apart (20-160 ms), each a bright peak fading in a few hundredths of a second (the later ones
    /// dimmer), the last one sometimes held by a flickering continuing current. Inside the cloud: a dim glow lasting
    /// 0.2-0.7 s with recoil pulses. Dark from <see cref="MaxDuration"/> on.
    /// </summary>
    public static float Light(float age, bool ground, int strokes, bool positive, float seed, out int stroke, out float leader)
    {
        stroke = -1;
        leader = 0;
        if (age < 0 || age >= MaxDuration)
            return 0;
        float b = 0;
        if (!ground)
        {
            leader = 1;
            stroke = 0;
            var dur = 0.2f + 0.5f * Rand(seed, 1);
            b = 0.3f * Smooth(0, 0.03f, age) * (1 - Smooth(dur * 0.6f, dur, age));
            var pulses = 3 + (int)(Rand(seed, 2) * 6);
            for (var k = 0; k < pulses; k++)
            {
                var t = dur * Rand(seed, 10 + k);
                if (age > t)
                    b += (0.25f + 0.35f * Rand(seed, 30 + k)) * MathF.Exp(-(age - t) / 0.02f);
            }
        }
        else
        {
            var lead = 0.015f + 0.02f * Rand(seed, 1);
            if (age < lead)
            {
                leader = age / lead;
                return 0.05f * leader;
            }
            leader = 1;
            var n = Math.Clamp(strokes, 1, MaxStrokes);
            var cc = positive ? 0.1f + 0.3f * Rand(seed, 3) : Rand(seed, 2) < 0.4f ? 0.04f + 0.25f * Rand(seed, 3) : 0;
            var ts = lead;
            for (var s = 0; s < n && age >= ts; s++)
            {
                stroke = s;
                var a = age - ts;
                b += (s == 0 ? 1 : 0.35f + 0.45f * Rand(seed, 40 + s)) * MathF.Exp(-a / 0.03f);
                if (s == n - 1 && cc > 0)
                    b += 0.3f * Smooth(0, 0.01f, a) * (1 - Smooth(cc * 0.7f, cc, a)) * (0.75f + 0.25f * MathF.Sin(a * 90 + seed * 20));
                ts += 0.06f * MathF.Exp(2 * Rand(seed, 50 + s) - 1);
            }
        }
        return b * (1 - Smooth(MaxDuration - 0.3f, MaxDuration, age));
    }

    /// <summary>No channel for flash slot <paramref name="slot"/> (a flash inside the cloud shows only as light).</summary>
    public static void Clear(int slot)
    {
        Segments[slot] = 0;
        Version++;
    }

    // The flash's frame: x east, y north, z up from the ground under its start; laid on the curve of the planetoid.
    private static Vector3 World(Vector3 p)
    {
        var d = Vector3.Normalize(_up * _ground + _east * p.X + _north * p.Y);
        return _centre + d * (_ground + p.Z);
    }

    private static float GroundAt(Vector3 p)
    {
        if (_pl == null)
            return 0f;
        var d = Vector3.Normalize(_up * _ground + _east * p.X + _north * p.Y);
        return GroundRadius(_pl, d) - _ground;
    }

    private static Vector3 Jitter(float h, float v) => new((Random01() - 0.5f) * 2 * h, (Random01() - 0.5f) * 2 * h, (Random01() - 0.5f) * 2 * v);

    /// <summary>
    /// Builds a ground flash's channel into slot <paramref name="slot"/>: from the lower negative charge
    /// <paramref name="cloudBase"/> + 1.5 km over the ground at <paramref name="dir"/>, a short way sideways through the
    /// charge, then down, kinking, towards a ground point offset by up to a third of the drop, with branches.
    /// </summary>
    public static void Build(int slot, Planetoid pl, Vector3 dir, float cloudBase, float seed)
    {
        _pl = pl;
        _rng = (uint)(seed * 16_777_216f) ^ 0xA5A5A5A5u;
        _up = dir;
        _east = Vector3.Normalize(Vector3.Cross(MathF.Abs(dir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX, dir));
        _north = Vector3.Cross(dir, _east);
        _centre = pl.Center;
        _ground = GroundRadius(pl, dir);
        var n = 0;
        var nodes = 0;
        var p = new Vector3(0, 0, cloudBase + 1200f + 600f * Random01());
        Nodes[nodes] = p;
        NodeLen[nodes++] = 0;
        float len = 0;
        // The leader first runs sideways through the charge for a few hundred metres.
        var ang = Random01() * MathF.Tau;
        var side = 1 + (int)(Random01() * 3);
        for (var m = 0; m < side; m++)
        {
            ang += (Random01() - 0.5f) * 1.0f;
            var l = 350 + 400 * Random01();
            var q = p + new Vector3(MathF.Cos(ang) * l, MathF.Sin(ang) * l, (Random01() - 0.6f) * 300);
            len += Vector3.Distance(p, q);
            Add(slot, ref n, p, q, Main, len);
            p = q;
            Nodes[nodes] = p;
            NodeLen[nodes++] = len;
        }
        // Then down, kinking every couple of hundred metres, towards a ground point offset by up to a third of the drop.
        var drop = p.Z - GroundAt(p);
        var target = new Vector3(p.X, p.Y, 0) + Jitter(drop * 0.33f, 0);
        const int mainCap = 70;
        while (n < mainCap)
        {
            var gp = GroundAt(p);
            var to = new Vector3(target.X - p.X, target.Y - p.Y, gp - p.Z);
            var l = 40 + 75 * Random01(); // (the planet engine's 160-380 m kinks are for a 64 km grid; seen from a kilometre a bolt kinks every few tens of metres)
            Vector3 q;
            var last = to.Z > -l * 1.2f || n == mainCap - 1;
            if (last)
                q = new Vector3(p.X + Math.Clamp(to.X, -l, l) * 0.5f, p.Y + Math.Clamp(to.Y, -l, l) * 0.5f, 0);
            else
            {
                var d = Vector3.Normalize(to) + Jitter(0.7f, 0.3f);
                d.Z = MathF.Min(d.Z, -0.35f);
                q = p + Vector3.Normalize(d) * l;
            }
            var gq = GroundAt(q);
            if (last || q.Z <= gq)
            {
                q.Z = gq;
                last = true;
            }
            len += Vector3.Distance(p, q);
            Add(slot, ref n, p, q, Main, len);
            p = q;
            Nodes[nodes] = p;
            NodeLen[nodes++] = len;
            if (last)
                break;
        }
        var total = len;
        // Sometimes a fork reaches the ground too, from half-way down.
        var firstDown = side;
        if (Random01() < 0.25f && nodes > firstDown + 6)
        {
            var from = firstDown + (int)((nodes - firstDown) * (0.35f + 0.3f * Random01()));
            Branch(slot, ref n, from, 0.7f, Math.Min(24, MaxSegments - n), toGround: true);
        }
        // Branches all the way down, each pointing down and away, fading towards a tip in the air.
        for (var m = firstDown + 1; m < nodes - 2 && n < MaxSegments - 2; m++)
        {
            var down = (float)(m - firstDown) / (nodes - firstDown);
            if (Random01() > 0.3f)
                continue;
            Branch(slot, ref n, m, 0.55f - 0.15f * down, Math.Min(8, MaxSegments - n), toGround: false);
        }
        // The leader's progress: path length as a fraction of the main channel's; then onto the planetoid's curve.
        for (var m = 0; m < n; m++)
        {
            var i = slot * MaxSegments + m;
            Order[i] = MathF.Min(Order[i] / MathF.Max(total, 1f), 1f);
            Points[2 * i] = World(Points[2 * i]);
            Points[2 * i + 1] = World(Points[2 * i + 1]);
        }
        Segments[slot] = n;
        Version++;
    }

    /// <summary>A branch off main-channel node <paramref name="from"/>: down and to one side, with a twig or two.</summary>
    private static void Branch(int slot, ref int n, int from, float weight, int budget, bool toGround)
    {
        var p = Nodes[from];
        var len = NodeLen[from];
        var main = Nodes[Math.Min(from + 1, Nodes.Length - 1)] - p;
        var sideAng = Random01() * MathF.Tau;
        var dir = new Vector3(MathF.Cos(sideAng), MathF.Sin(sideAng), 0) * (0.5f + 0.5f * Random01()) + new Vector3(0, 0, -0.6f - 0.6f * Random01());
        if (main.LengthSquared() > 1)
            dir += Vector3.Normalize(main) * 0.3f;
        var steps = toGround ? budget : 3 + (int)(Random01() * Math.Max(1, budget - 3));
        var end = n + Math.Min(steps, budget);
        for (var m = 0; n < end; m++)
        {
            var l = toGround ? 45 + 70 * Random01() : (90 - 8 * m) * (0.6f + 0.6f * Random01());
            var d = Vector3.Normalize(dir + Jitter(0.6f, 0.25f));
            d.Z = MathF.Min(d.Z, toGround ? -0.5f : -0.2f);
            var q = p + Vector3.Normalize(d) * MathF.Max(l, 20);
            var gq = GroundAt(q);
            var last = false;
            if (toGround && (q.Z <= gq || n == end - 1))
            {
                q.Z = gq;
                last = true;
            }
            if (!toGround && q.Z <= gq + 30)
                break; // a branch ends in the air
            len += Vector3.Distance(p, q);
            var w = toGround ? weight : weight * (1 - 0.6f * m / MathF.Max(1, steps));
            Add(slot, ref n, p, q, w, len);
            // A twig now and then off an ordinary branch.
            if (!toGround && n < end - 1 && Random01() < 0.25f)
            {
                var t = q + Vector3.Normalize(Jitter(1, 0) + new Vector3(0, 0, -0.7f)) * (30 + 50 * Random01());
                if (t.Z > GroundAt(t) + 30)
                    Add(slot, ref n, q, t, w * 0.5f, len + Vector3.Distance(q, t));
            }
            p = q;
            if (last)
                break;
        }
    }

    private static void Add(int slot, ref int n, Vector3 a, Vector3 b, float weight, float pathLength)
    {
        if (n >= MaxSegments)
            return;
        var i = slot * MaxSegments + n;
        Points[2 * i] = a;
        Points[2 * i + 1] = b;
        Weight[i] = weight;
        Order[i] = pathLength;
        n++;
    }
}
