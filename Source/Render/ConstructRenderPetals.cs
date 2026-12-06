using System.Numerics;
using System.Runtime.CompilerServices;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// A Ship Designer engine's Petals shroud (engine shrouds brief 2, DesignShrouds): its base ring is hull skin, drawn with the ship; its twelve
/// petals are drawn here each frame, from the socket plate's <see cref="PartPetals"/>. Shut on the bell at idle, they swing out up to
/// <see cref="DesignShrouds.PetalThrottleDeg"/> with the bell's thrust, eased; while the socket is empty (an eject, a physics-gun pull, nothing
/// fitted) they stand fully open, so the engine comes out between them (the server holds the module still for
/// <see cref="ModuleGuide.PetalSeconds"/> first), and they close again after a fit. Draw only: a client reads the thrust it is told and the
/// socket it rebuilt, so it sees what the host sees, with nothing new on the wire. Opaque pass, after the constructs; allocates nothing once a
/// body's sockets are listed.
/// </summary>
public static partial class ConstructRender
{
    public const float PetalRange = 250f; // m: petals drawn this near the eye
    public const float PetalOpenSeconds = 0.4f; // s from shut to fully open (or back)
    private const float PetalEase = 0.15f; // s: the throttle's swing eased over about this

    private sealed class PetalCache
    {
        public int Stamp = int.MinValue;
        public int[] Sockets = []; // indices into ModSockets whose plate has petals
        public int[] Thruster = []; // the thruster index of the bell fitted on each (-1: none), at the last list
        public float[] Theta = []; // radians swung out, per socket
    }

    private static readonly ConditionalWeakTable<Construct, PetalCache> Petals = new();
    private static ushort _petalShape;
    private static double _petalLast = double.NaN;

    /// <summary>Once a frame in the opaque pass, after the constructs (Program.DrawSandbox).</summary>
    public static void DrawPetals(Renderer gfx, ConstructWorld world)
    {
        var dt = double.IsNaN(_petalLast) ? 0f : (float)Math.Clamp(Now - _petalLast, 0, 0.25);
        _petalLast = Now;
        var eye = gfx.CameraPosition;
        foreach (var c in world.Bodies)
        {
            if (c.ModSockets.Length == 0 || !c.HasDesign || Vector3.Distance(c.WorldCom, eye) - c.Radius > PetalRange)
                continue;
            var pc = Petals.GetValue(c, _ => new PetalCache());
            if (pc.Stamp != c.StructStamp)
                List(c, pc);
            for (var k = 0; k < pc.Sockets.Length; k++)
            {
                var si = pc.Sockets[k];
                if (si >= c.ModSockets.Length)
                    continue;
                var s = c.ModSockets[si];
                if (s.Plate >= c.PartCount || c.Parts[s.Plate].Broken || c.DefOf(s.Plate).Petals is not { } pe)
                    continue;
                var l = pe.L / MathF.Max(0.01f, pe.D);
                var full = (float)DesignShrouds.PetalOpenFull(l);
                var want = 0f;
                if (s.Module < 0)
                    want = full;
                else if (pc.Thruster[k] is var t and >= 0 && t < c.ThrusterCount)
                {
                    ref var th = ref c.Thrusters[t];
                    var level = _fxHost ? th.Level * th.Cap : c.ThrustHeard ? th.Shown : c.ThrustShow;
                    want = Math.Clamp(level, 0, 1) * (float)(DesignShrouds.PetalThrottleDeg * Math.PI / 180);
                }
                ref var theta = ref pc.Theta[k];
                var eased = theta + (want - theta) * (1 - MathF.Exp(-dt / PetalEase));
                var most = full / PetalOpenSeconds * dt; // (never faster than shut to open in PetalOpenSeconds)
                theta = Math.Clamp(eased, theta - most, theta + most);
                if (s.Module < 0 && want - theta < most)
                    theta = MathF.Max(theta, MathF.Min(want, theta + most)); // (opening for an eject: straight on to fully open, not eased in)
                PartDrawn(c, s.Plate, out var pp, out var pq);
                if (Vector3.DistanceSquared(pp, eye) > PetalRange * PetalRange)
                    continue;
                DrawPetalSet(gfx, pe, l, theta, pp, pq);
            }
        }
    }

    /// <summary>The body's sockets with petals, and the bell fitted on each: the thruster nearest its axis, out from its face.</summary>
    private static void List(Construct c, PetalCache pc)
    {
        var n = 0;
        for (var si = 0; si < c.ModSockets.Length; si++)
            if (c.ModSockets[si].Plate < c.PartCount && c.DefOf(c.ModSockets[si].Plate).Petals != null)
                n++;
        if (pc.Sockets.Length != n)
            (pc.Sockets, pc.Thruster, pc.Theta) = (new int[n], new int[n], new float[n]);
        n = 0;
        for (var si = 0; si < c.ModSockets.Length && n < pc.Sockets.Length; si++)
        {
            var s = c.ModSockets[si];
            if (s.Plate >= c.PartCount || c.DefOf(s.Plate).Petals is not { } pe)
                continue;
            pc.Sockets[n] = si;
            pc.Thruster[n] = -1;
            if (s.Module >= 0)
            {
                Freeform.PartWorld(c, s.Plate, out var pp, out var pq);
                var o = pp + Vector3.Transform(pe.At, pq);
                var a = Vector3.Normalize(Vector3.Transform(pe.Axis, pq));
                var best = float.MaxValue;
                for (var t = 0; t < c.ThrusterCount; t++)
                {
                    var tp = c.Thrusters[t].Part;
                    if (tp >= c.PartCount)
                        continue;
                    Freeform.PartWorld(c, tp, out var bp, out _);
                    var rel = bp - o;
                    var along = Vector3.Dot(rel, a);
                    var off = (rel - a * along).Length();
                    if (along > -2 * pe.D && along < 3 * pe.D && off < 0.5f * pe.D && off < best)
                        (best, pc.Thruster[n]) = (off, t);
                }
            }
            n++;
        }
        pc.Stamp = c.StructStamp;
    }

    /// <summary>Twelve petals swung out <paramref name="theta"/> radians, on a plate drawn at <paramref name="pp"/>, <paramref name="pq"/>.</summary>
    private static void DrawPetalSet(Renderer gfx, PartPetals pe, float l, float theta, Vector3 pp, Quaternion pq)
    {
        if (_petalShape == 0)
            _petalShape = PartShapes.For(new PartBox { Shape = "wedge", Size = Vector3.One, Taper = new Vector2((float)(DesignShrouds.PetalTipW / DesignShrouds.PetalHingeW), 1f) });
        var o = pp + Vector3.Transform(pe.At, pq);
        var a = Vector3.Normalize(Vector3.Transform(pe.Axis, pq));
        var up = Vector3.Normalize(Vector3.Transform(pe.Up, pq));
        var side = Vector3.Normalize(Vector3.Cross(a, up));
        var (tx, tr) = DesignShrouds.PetalTip(l, theta);
        var d = pe.D;
        float hx = (float)DesignShrouds.PetalHingeX, hr = (float)DesignShrouds.PetalHingeR;
        var w = (float)DesignShrouds.PetalHingeW * d;
        var thick = (float)DesignShrouds.PetalThick * d;
        for (var k = 0; k < DesignShrouds.PetalCount; k++)
        {
            var ang = 2 * MathF.PI * k / DesignShrouds.PetalCount;
            var r = up * MathF.Cos(ang) + side * MathF.Sin(ang);
            var hinge = o + a * (hx * d) + r * (hr * d);
            var tip = o + a * ((float)tx * d) + r * ((float)tr * d);
            var run = hinge - tip; // (the wedge's -z end, its narrow one, is the tip)
            var len = run.Length();
            if (len < 1e-4f)
                continue;
            var tan = Vector3.Cross(a, r);
            var nrm = Vector3.Normalize(Vector3.Cross(run / len, tan)) * thick;
            var across = tan * w;
            if (Vector3.Dot(Vector3.Cross(across, nrm), run) < 0)
                across = -across; // (kept right-handed, or the shape is drawn inside out: DrawBlank)
            gfx.Draw(Along((hinge + tip) * 0.5f, across, nrm, run), pe.Colour, shape: _petalShape);
        }
    }
}
