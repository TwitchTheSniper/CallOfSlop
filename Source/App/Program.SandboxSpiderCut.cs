using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Spider's cuts as every PC sees them (GameSpiderCutter.cs; their records: ShellCutter.cs): the kerf run round the square so far, a
/// scorched line 3 mm proud of the face (and of the inner face once the laser is through), its last few centimetres glowing; the laser's
/// telescoping boom out to 0.41 m ahead of the drone with the beam down to the kerf and its sparks; the punch's sparks at each blow; a cut
/// hole's scorched frame on both faces; and the plug, blown out or dropping in. Nothing allocates; boxes never share a face's plane.
/// </summary>
public static unsafe partial class Program
{
    private static readonly Vector3 CutScorch = new(0.06f, 0.05f, 0.045f);
    private static readonly Vector3 CutBoom = new(0.22f, 0.23f, 0.25f), CutBoomInner = new(0.55f, 0.56f, 0.58f);
    private static readonly Vector3 CutBeam = new(1f, 0.55f, 0.35f);
    private const float CutSeen = 120f; // metres a cut is drawn out to

    private struct Plug
    {
        public Vector3 At, Vel, N, Up, Spin;
        public float Age;
    }

    private static readonly Plug[] _plugs = new Plug[8];
    private static int _plugN;
    private static double _cutLast;

    /// <summary>The kerfs, the frames round cut holes, the booms and the plugs (opaque, after the constructs).</summary>
    private static void DrawSpiderCuts(double now) => DrawCuts(now, glow: false);

    /// <summary>The hot kerfs and the beams (in the glowing tracers' batch).</summary>
    private static void DrawSpiderCutGlow(double now) => DrawCuts(now, glow: true);

    private static void DrawCuts(double now, bool glow)
    {
        var g = _game;
        var dt = 0f;
        if (!glow)
        {
            dt = (float)Math.Clamp(now - _cutLast, 0, 0.1);
            _cutLast = now;
            foreach (var (body, at, n, outward) in g.SpiderPlugs)
                if (g.Constructs.Get(body) is { } pc && _plugN < _plugs.Length)
                    _plugs[_plugN++] = PlugOf(g, pc, at, n, outward);
            g.SpiderPlugs.Clear();
        }
        var eye = Gfx.CameraPosition;
        foreach (var c in g.Constructs.Bodies)
        {
            if (c.SpiderCutCount == 0)
                continue;
            CutPose(g, c, out var q, out var t);
            for (var i = 0; i < c.SpiderCutCount; i++)
            {
                ref readonly var k = ref c.SpiderCuts![i];
                var at = t + Vector3.Transform(k.At, q);
                if (Vector3.DistanceSquared(at, eye) > CutSeen * CutSeen)
                    continue;
                var n = Vector3.Normalize(Vector3.Transform(k.N, q));
                var up = Vector3.Normalize(Vector3.Transform(k.Up, q));
                var right = Vector3.Normalize(Vector3.Cross(up, n));
                var inner = at - n * k.Depth;
                if (k.Has(SpiderCut.Open))
                {
                    if (!glow)
                    {
                        CutFrame(at + n * 0.003f, n, up, right);
                        CutFrame(inner - n * 0.003f, -n, up, right);
                    }
                    continue;
                }
                var cutting = k.Has(SpiderCut.Active) && !k.Has(SpiderCut.Anchoring) && !k.Has(SpiderCut.Paused);
                if (glow)
                {
                    if (!cutting)
                        continue;
                    // The hot end of the kerf, and the beam onto it from the boom's tip.
                    var hot = MathF.Max(0, k.Ring - 40f);
                    Kerf(k, q, t, n * 0.0035f, n, hot, k.Ring, 0.0045f, new Vector3(1f, 0.7f, 0.3f), 1f, 2);
                    var spot = t + Vector3.Transform(ShellCutter.PathPoint(k, k.Ring), q);
                    if (!k.Has(SpiderCut.Punch))
                        Stick(spot + n * 0.09f, spot + n * 0.002f, 0.0025f, CutBeam, 0.9f, 2);
                    continue;
                }
                if (k.Pierce > 0 || k.Ring > 0)
                {
                    Kerf(k, q, t, n * 0.003f, n, 0, k.Ring, 0.004f, CutScorch, 1f, 0);
                    if (!k.Has(SpiderCut.Punch) && k.Pierce >= 1)
                        Kerf(k, q, t, -n * (k.Depth + 0.003f), -n, 0, k.Ring, 0.004f, CutScorch, 1f, 0); // (through: its line on the inner face too)
                }
                if (cutting && dt > 0 && Fx.On)
                    CutSparks(t + Vector3.Transform(ShellCutter.PathPoint(k, k.Ring), q), n, c.Vel, k.Has(SpiderCut.Punch) ? 6f : 50f, dt, k.Pierce >= 1);
                if (!k.Has(SpiderCut.Punch) && k.Has(SpiderCut.Active) && g.Players.TryGetValue(k.Owner, out var p) && SpiderRender.Draws(p))
                    Boom(p, k, q, t, n);
            }
        }
        if (!glow)
            DrawPlugs(dt, eye);
    }

    /// <summary>A body's frame as it is drawn (the host draws between its last two ticks).</summary>
    private static void CutPose(Game g, Construct c, out Quaternion q, out Vector3 t)
    {
        c.WorldFrame(0, out q, out t);
        if (g.IsServer && (c.PrevPos != c.Pos || c.PrevRot != c.Rot))
        {
            var alpha = g.TickAlpha;
            var turn = Quaternion.Slerp(c.PrevRot, c.Rot, alpha) * Quaternion.Conjugate(c.Rot);
            t = Vector3.Lerp(c.PrevPos, c.Pos, alpha) + Vector3.Transform(t - c.Pos, turn);
            q = turn * q;
        }
    }

    /// <summary>The kerf from <paramref name="from"/> to <paramref name="to"/> mm along its path, a line of boxes on the face, <paramref name="off"/> out of it.</summary>
    private static void Kerf(in SpiderCut k, Quaternion q, Vector3 t, Vector3 off, Vector3 n, float from, float to, float wide, Vector3 colour, float alpha, int mode)
    {
        if (to <= from + 0.5f)
            return;
        // The path's corners (mm): the top side's middle, then the four corners clockwise.
        const float s = ShellCutter.Half * 1000f;
        ReadOnlySpan<float> corners = [0, s, 3 * s, 5 * s, 7 * s, 8 * s];
        for (var j = 0; j < 5; j++)
        {
            var a = MathF.Max(from, corners[j]);
            var b = MathF.Min(to, corners[j + 1]);
            if (b <= a)
                continue;
            var pa = t + Vector3.Transform(ShellCutter.PathPoint(k, a), q) + off;
            var pb = t + Vector3.Transform(ShellCutter.PathPoint(k, b), q) + off;
            var along = pb - pa;
            var len = along.Length();
            if (len < 1e-4f)
                continue;
            along /= len;
            // (each side a hair further out than the last: the corners' overlaps never share a plane)
            var m = Basis(along, Vector3.Cross(n, along), n, len * 0.5f + wide * 0.5f, wide * 0.5f, 0.0006f, (pa + pb) * 0.5f + n * (j % 2 * 0.0004f));
            if (mode == 0)
                Gfx.Draw(m, colour, alpha, material: Material.Metal);
            else
                Gfx.Draw(m, colour, alpha, mode: mode);
        }
    }

    /// <summary>A cut hole's scorched frame on a face: four bars round the square, each side a hair further out than the last.</summary>
    private static void CutFrame(Vector3 at, Vector3 n, Vector3 up, Vector3 right)
    {
        const float h = ShellCutter.Half, w = 0.025f;
        for (var s = 0; s < 4; s++)
        {
            var (a, b) = s switch { 0 => (right, up), 1 => (-up, right), 2 => (-right, -up), _ => (up, -right) };
            Gfx.Draw(Basis(a, b, n, h + w, w * 0.5f, 0.0008f, at + b * (h + w * 0.5f) + n * (s % 2 * 0.0005f)), CutScorch, 1f, material: Material.Metal);
        }
    }

    /// <summary>A rod from <paramref name="a"/> to <paramref name="b"/>, <paramref name="r"/> its half thickness.</summary>
    private static void Stick(Vector3 a, Vector3 b, float r, Vector3 colour, float alpha, int mode)
    {
        var d = b - a;
        var len = d.Length();
        if (len < 1e-4f)
            return;
        d /= len;
        var x = Vector3.Normalize(Vector3.Cross(d, MathF.Abs(d.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var y = Vector3.Cross(d, x);
        var m = Basis(x, y, d, r, r, len * 0.5f, (a + b) * 0.5f);
        if (mode == 0)
            Gfx.Draw(m, colour, alpha, material: Material.Metal);
        else
            Gfx.Draw(m, colour, alpha, mode: mode);
    }

    /// <summary>
    /// The laser's telescoping boom from the drone's back out over the kerf (its tip 9 cm off the face), run out as its feet anchor: an outer
    /// tube and the thinner inner one sliding out of it.
    /// </summary>
    private static void Boom(Player p, in SpiderCut k, Quaternion q, Vector3 t, Vector3 n)
    {
        var upW = p.RenderRide ? Vector3.Transform(Vector3.UnitY, p.RenderRideRot) : GravityFrames.UpAt(p.RenderPosition);
        var root = p.RenderPosition + upW * 0.075f;
        var spot = t + Vector3.Transform(ShellCutter.PathPoint(k, k.Ring), q);
        var tip = root + (spot + n * 0.09f - root) * (k.Has(SpiderCut.Anchoring) ? 0.35f + 0.65f * k.Anchor : 1f);
        var mid = Vector3.Lerp(root, tip, 0.55f);
        Stick(root, mid, 0.009f, CutBoom, 1f, 0);
        Stick(Vector3.Lerp(root, tip, 0.45f), tip, 0.006f, CutBoomInner, 1f, 0);
        Stick(tip, tip - n * 0.025f, 0.008f, CutBoom, 1f, 0); // (its nozzle, pointing at the face)
    }

    private static void CutSparks(Vector3 at, Vector3 n, Vector3 vel, float rate, float dt, bool through)
    {
        var side = Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        var other = Vector3.Cross(n, side);
        for (var s = Fx.Share(rate * dt); s > 0; s--)
        {
            var a = Random.Shared.NextSingle() * MathF.Tau;
            var inside = through && Random.Shared.NextSingle() < 0.35f;
            var dir = n * ((inside ? -1f : 1f) * (0.4f + 0.6f * Random.Shared.NextSingle())) + (side * MathF.Cos(a) + other * MathF.Sin(a)) * (0.5f + Random.Shared.NextSingle());
            Fx.Emit(FxKind.Spark, at, vel + dir * (1.5f + 3.5f * Random.Shared.NextSingle()), 0.008f + 0.01f * Random.Shared.NextSingle(), 0.1f + 0.3f * Random.Shared.NextSingle());
        }
    }

    private static Plug PlugOf(Game g, Construct c, Vector3 at, Vector3 n, bool outward)
    {
        var nW = Vector3.Normalize(Vector3.Transform(n, c.Rot));
        var mid = c.ToWorld(at) - nW * 0.03f;
        var up = Vector3.Normalize(Vector3.Cross(nW, MathF.Abs(nW.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var spin = Vector3.Normalize(new Vector3(Random.Shared.NextSingle() - 0.5f, Random.Shared.NextSingle() - 0.5f, Random.Shared.NextSingle() - 0.5f) + up * 0.1f);
        return new Plug { At = mid, Vel = c.Vel + nW * (outward ? 12f : -1f), N = nW, Up = up, Spin = spin * (outward ? 9f : 2f) };
    }

    /// <summary>The plugs: a 0.3 m square of plate, tumbling, falling as the place's gravity has it (none in vacuum), gone after 4 s.</summary>
    private static void DrawPlugs(float dt, Vector3 eye)
    {
        for (var i = 0; i < _plugN; i++)
        {
            ref var p = ref _plugs[i];
            p.Age += dt;
            if (p.Age > 4f)
            {
                _plugs[i--] = _plugs[--_plugN];
                continue;
            }
            if (!Eva.Vacuum(p.At))
                p.Vel -= GravityFrames.UpAt(p.At) * (World.Gravity * World.GravityScale * dt);
            p.At += p.Vel * dt;
            var turn = Quaternion.CreateFromAxisAngle(Vector3.Normalize(p.Spin), p.Spin.Length() * dt);
            (p.N, p.Up) = (Vector3.Normalize(Vector3.Transform(p.N, turn)), Vector3.Normalize(Vector3.Transform(p.Up, turn)));
            if (Vector3.DistanceSquared(p.At, eye) > CutSeen * CutSeen)
                continue;
            Gfx.Draw(Basis(Vector3.Cross(p.Up, p.N), p.Up, p.N, ShellCutter.Half, ShellCutter.Half, 0.006f, p.At), CutScorch * 2f, 1f, material: Material.Metal);
        }
    }
}
