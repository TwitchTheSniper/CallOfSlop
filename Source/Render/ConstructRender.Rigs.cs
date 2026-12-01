using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The dragline, shovel and grab rigs' looks (ore extraction kit, brief G; ConstructRigs.cs): a drum's rope drawn from the drum to the
/// Sheave or Fairlead it runs over and on to the eye it holds, paying out and winding in; the drum and the sheave turning by the rope that
/// runs (each peer eases the rope's length it shows towards the coupling's, so a client's drum turns smoothly between messages); a fairlead
/// swung to face the rope; a walking shoe stepping by its output. Drawn only: nothing here goes on the wire.
/// </summary>
public static partial class ConstructRender
{
    private static float _rigTurn, _rigSwing;
    private static Vector3 _rigShoe;

    /// <summary>
    /// A rig part's pose this frame, kept for its "work" boxes (<see cref="RigMove"/>). A drum keeps the rope run it shows in its part's
    /// <see cref="CPart.LeverShown"/> and the length it shows in <see cref="CPart.LeverShownY"/> (a drum is never an Analog Lever).
    /// True: its work boxes move.
    /// </summary>
    private static bool RigLook(Renderer gfx, ConstructWorld world, Construct c, int i, in Matrix4x4 segBody)
    {
        ref var p = ref c.Parts[i];
        var r = p.D.Rig!;
        _rigTurn = _rigSwing = 0;
        _rigShoe = Vector3.Zero;
        switch (r.Kind)
        {
            case RigKind.Shoe:
                _rigShoe = ConstructRigs.ShoeOffset(p.D, p.Out);
                return true;
            case RigKind.Drum or RigKind.Rope:
                _rigTurn = RopeRun(world, c, i) / MathF.Max(0.02f, r.Radius);
                return true;
            case RigKind.Lead:
            {
                var hitch = c.RopeOver(i);
                if (hitch < 0)
                    return true;
                _rigTurn = c.Parts[hitch].LeverShown / MathF.Max(0.02f, r.Radius);
                // The far end of its rope (the eye it holds), in the part's frame: the frame swings about its up to face it.
                if (world.CouplingOf(c, hitch) is var k and >= 0 && world.Get(world.Couplings[k].BodyB) is { } b && world.Couplings[k].PartB < b.PartCount)
                {
                    var eye = ConstructWorld.HitchPoint(b, world.Couplings[k].PartB);
                    if (Matrix4x4.Invert(segBody, out var inv))
                    {
                        var local = Rot24.Apply(Rot24.Inverse(p.Rot), Vector3.Transform(eye - (gfx.Relative ? gfx.Origin : Vector3.Zero), inv) - p.Pos);
                        if (local.X * local.X + local.Z * local.Z > 0.01f)
                            _rigSwing = MathF.Atan2(local.X, local.Z);
                    }
                }
                return true;
            }
        }
        return false;
    }

    /// <summary>A drum's rope run so far (m) on this peer, eased towards its coupling's length at up to twice its winch speed.</summary>
    private static float RopeRun(ConstructWorld world, Construct c, int i)
    {
        ref var p = ref c.Parts[i];
        if (world.CouplingOf(c, i) is not (var k and >= 0))
        {
            p.LeverShownY = -1;
            return p.LeverShown;
        }
        var len = world.Couplings[k].Length;
        if (p.LeverShownY < 0)
            p.LeverShownY = len;
        var most = MathF.Max(0.05f, p.D.WinchSpeed * 2) * MathF.Max(_fxDt, 1f / 120);
        var to = p.LeverShownY + Math.Clamp(len - p.LeverShownY, -most, most);
        p.LeverShown = (p.LeverShown + to - p.LeverShownY) % 10000f;
        p.LeverShownY = to;
        return p.LeverShown;
    }

    /// <summary>A rig part's work box moved by its pose (<see cref="RigLook"/>). False: not a rig box.</summary>
    private static bool RigMove(in CPartBox box, in CPart p, Vector3 axis, Vector3 centre, ref Matrix4x4 model)
    {
        if (p.D.Rig is not { } r)
            return false;
        switch (box.Work)
        {
            case BoxWork.Spin when box.WorkAxis == r.Axle || box.WorkAxis == (r.Axle ^ 1):
                model = model * Matrix4x4.CreateTranslation(-centre) * Matrix4x4.CreateFromAxisAngle(axis, _rigTurn) * Matrix4x4.CreateTranslation(centre); // (a drum, a sheave: by the rope that runs)
                return true;
            case BoxWork.Spin:
            {
                var pivot = p.Pos + Rot24.Apply(p.Rot, new Vector3(r.At.X, 0, r.At.Z)); // (a fairlead's frame: about its up, through its rope point)
                model = model * Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateFromAxisAngle(axis, _rigSwing) * Matrix4x4.CreateTranslation(pivot);
                return true;
            }
            case BoxWork.Stroke when r.Kind == RigKind.Shoe:
                model *= Matrix4x4.CreateTranslation(Rot24.Apply(p.Rot, _rigShoe)); // (a walking shoe's pad and leg)
                return true;
        }
        return false;
    }

    /// <summary>
    /// A rig rope (a Hoist Drum's or a Wire Rope's coupling): from the drum to its lead, straight, then on to the eye, sagging when slack
    /// (the coupling's length is from the lead: ConstructWorld.HitchPoint).
    /// Returns the boxes drawn.
    /// </summary>
    private static int DrawRope(Renderer gfx, Construct a, int part, Vector3 drum, Vector3 eye, float length, float alpha, bool blendTicks)
    {
        var d = a.DefOf(part);
        var thick = Math.Clamp(d.Rig!.Radius * 0.12f, 0.02f, 0.25f);
        var rope = new Vector3(0.22f, 0.21f, 0.2f);
        var n = 0;
        var from = drum;
        if (a.LeadOf(part) is var lead and >= 0)
        {
            var at = DrawnPoint(a, lead, a.DefOf(lead).Rig!.At, alpha, blendTicks);
            Cable(gfx, from, at, thick, rope);
            n++;
            from = at;
        }
        var span = Vector3.Distance(from, eye);
        var sag = span < length ? MathF.Sqrt(MathF.Max(0, length * length - span * span)) * 0.5f : 0f;
        var mid = (from + eye) * 0.5f - new Vector3(0, sag, 0);
        var bits = sag > 0.05f ? Math.Clamp((int)(length / 1.5f), 4, 24) : 1;
        var prev = from;
        for (var s = 1; s <= bits; s++)
        {
            var t = s / (float)bits;
            var u = 1 - t;
            var pt = u * u * from + 2 * u * t * mid + t * t * eye;
            Cable(gfx, prev, pt, thick, rope);
            prev = pt;
            n++;
        }
        return n;
    }

    /// <summary>A straight run of rope from <paramref name="a"/> to <paramref name="b"/>.</summary>
    private static void Cable(Renderer gfx, Vector3 a, Vector3 b, float thick, Vector3 colour)
    {
        var dir = b - a;
        var len = dir.Length();
        if (len < 1e-3f)
            return;
        var z = dir / len;
        var x = MathF.Abs(z.Y) < 0.95f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, z)) : Vector3.UnitX;
        var y = Vector3.Cross(z, x);
        var basis = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        gfx.Draw(Matrix4x4.CreateScale(thick, thick, len + thick * 0.5f) * basis * Matrix4x4.CreateTranslation((a + b) * 0.5f), colour, 1f, mode: 0);
    }
}
