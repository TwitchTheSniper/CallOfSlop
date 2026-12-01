using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Bulk belts (BulkBelts.cs, ore extraction brief D): a troughed rubber belt on idler sets between two stringers, its return run under them,
/// splice marks moving with it, and each run of bulk drawn as a heap in its material's colour where it lies. Both peers draw the runs moved on
/// from their last state at the belt's speed. Allocates nothing.
/// </summary>
public static partial class RouteRender
{
    private static readonly Vector3 BeltRubber = new(0.075f, 0.075f, 0.08f), BeltSplice = new(0.36f, 0.37f, 0.38f), BeltStringer = new(0.42f, 0.33f, 0.16f),
        BeltIdler = new(0.6f, 0.62f, 0.64f), BeltDrum = new(0.3f, 0.31f, 0.33f);
    private const float IdlerPitch = 1.2f, SplicePitch = 2.4f, TroughTilt = 0.35f; // (20 degrees: a troughed belt's wings)

    /// <summary>How far a body's belts have run on since their state was last set (the step sets it on the server, a message on a client).</summary>
    private static float BeltLead(Construct c, in CRoute r) =>
        !r.BeltMoving ? 0f : BulkBelts.Speed(Math.Clamp((int)r.ConvW, BulkBelts.MinWidthCm, BulkBelts.MaxWidthCm)) * (float)Math.Clamp(ConstructConveyor.Clock - c.BeltStamp, 0, 0.6);

    /// <summary>
    /// One straight belt piece from <paramref name="a"/> to <paramref name="b"/>, <paramref name="from"/> metres along the belt at
    /// <paramref name="a"/>: stringers, idler sets every 1.2 m, the troughed carrying belt, the return belt under, splice marks moving
    /// at the belt's travel, and the heaps of whatever runs lie over this piece.
    /// </summary>
    private static void Belt(Renderer gfx, Construct c, in CRoute r, Vector3 a, Vector3 b, Vector3 z, float len, float width, bool cut, uint paint, float from, bool head, bool tail)
    {
        var basis = Basis(z);
        var x = new Vector3(basis.M11, basis.M12, basis.M13);
        var y = new Vector3(basis.M21, basis.M22, basis.M23);
        var dim = cut ? 0.5f : 1f;
        var steel = (paint != 0 ? ConstructPaint.ToVector(paint) : BeltStringer) * dim;
        var mid = (a + b) * 0.5f;
        var flat = width * 0.42f; // the flat middle of the trough
        var wing = (width - flat) * 0.5f / MathF.Cos(TroughTilt);
        var side = width * 0.5f + 0.07f;
        // The stringers, under the wings' outer edges, and the return belt hanging flat under the idlers.
        gfx.Draw(Matrix4x4.CreateScale(0.07f, 0.16f, len) * basis * Matrix4x4.CreateTranslation(mid + x * side - y * 0.16f), steel);
        gfx.Draw(Matrix4x4.CreateScale(0.07f, 0.16f, len) * basis * Matrix4x4.CreateTranslation(mid - x * side - y * 0.16f), steel);
        gfx.Draw(Matrix4x4.CreateScale(width - 0.02f, 0.012f, len) * basis * Matrix4x4.CreateTranslation(mid - y * 0.27f), BeltRubber * dim);
        if (cut)
            return; // (a cut belt: its frame, no carrying belt and nothing on it)
        // The carrying belt: the flat middle and the two wings tilted up outwards.
        gfx.Draw(Matrix4x4.CreateScale(flat + 0.004f, 0.014f, len) * basis * Matrix4x4.CreateTranslation(mid), BeltRubber);
        var wingUp = MathF.Sin(TroughTilt) * wing * 0.5f;
        var wingOut = flat * 0.5f + MathF.Cos(TroughTilt) * wing * 0.5f;
        gfx.Draw(Matrix4x4.CreateScale(wing, 0.012f, len) * Matrix4x4.CreateRotationZ(TroughTilt) * basis * Matrix4x4.CreateTranslation(mid + x * wingOut + y * wingUp), BeltRubber);
        gfx.Draw(Matrix4x4.CreateScale(wing, 0.012f, len) * Matrix4x4.CreateRotationZ(-TroughTilt) * basis * Matrix4x4.CreateTranslation(mid - x * wingOut + y * wingUp), BeltRubber);
        // Idler sets: a channel across the stringers and three rolls under the belt (the wing rolls tilted with it).
        var travel = r.BeltTravel + BeltLead(c, r);
        for (var s = Mod(-from, IdlerPitch) + IdlerPitch * 0.5f; s < len; s += IdlerPitch)
        {
            var at = a + z * s;
            gfx.Draw(Matrix4x4.CreateScale(side * 2f + 0.07f, 0.05f, 0.08f) * basis * Matrix4x4.CreateTranslation(at - y * 0.19f), steel);
            gfx.Draw(Matrix4x4.CreateScale(flat, 0.06f, 0.06f) * basis * Matrix4x4.CreateTranslation(at - y * 0.038f), BeltIdler);
            gfx.Draw(Matrix4x4.CreateScale(wing * 0.95f, 0.06f, 0.06f) * Matrix4x4.CreateRotationZ(TroughTilt) * basis * Matrix4x4.CreateTranslation(at + x * wingOut + y * (wingUp - 0.038f)), BeltIdler);
            gfx.Draw(Matrix4x4.CreateScale(wing * 0.95f, 0.06f, 0.06f) * Matrix4x4.CreateRotationZ(-TroughTilt) * basis * Matrix4x4.CreateTranslation(at - x * wingOut + y * (wingUp - 0.038f)), BeltIdler);
        }
        // Splice marks across the flat, moving with the belt (so a running belt reads as running).
        for (var s = Mod(travel - from, SplicePitch); s < len; s += SplicePitch)
            gfx.Draw(Matrix4x4.CreateScale(flat * 0.9f, 0.016f, 0.05f) * basis * Matrix4x4.CreateTranslation(a + z * s), BeltSplice);
        // Drums at the belt's two ends, across under the turn of the belt.
        if (tail)
            gfx.Draw(Matrix4x4.CreateScale(width + 0.03f, 0.26f, 0.26f) * basis * Matrix4x4.CreateTranslation(a + z * 0.13f - y * 0.135f), BeltDrum);
        if (head)
            gfx.Draw(Matrix4x4.CreateScale(width + 0.03f, 0.26f, 0.26f) * basis * Matrix4x4.CreateTranslation(b - z * 0.13f - y * 0.135f), BeltDrum);
        // The runs over this piece: a heap in two steps (a wide low bed and a narrower crest) as high as the run's fill.
        if (r.RunCount == 0)
            return;
        var lead = BeltLead(c, r);
        var length = r.BeltLength > 0 ? r.BeltLength : from + len;
        var widthCm = Math.Clamp((int)r.ConvW, BulkBelts.MinWidthCm, BulkBelts.MaxWidthCm);
        var full = width * 0.22f; // a full run's crest over the flat
        for (var i = 0; i < r.RunCount; i++)
        {
            var run = r.Runs[i];
            var front = MathF.Min(run.Front + lead, length);
            var back = run.Open ? run.Back : MathF.Min(run.Back + lead, front);
            var s0 = MathF.Max(back, from) - from;
            var s1 = MathF.Min(front, from + len) - from;
            if (s1 - s0 < 0.01f || front - back < 0.01f)
                continue;
            var hold = (front - back) * BulkBelts.M3PerMetre(widthCm) * BulkBelts.UnitsPerM3(run.Material);
            var fill = Math.Clamp(run.Units / MathF.Max(hold, 1e-3f), 0.08f, 1f);
            var h = full * MathF.Sqrt(fill);
            var colour = RecyclingTable.Current.ColourOf(run.Material);
            var at = a + z * ((s0 + s1) * 0.5f);
            var l = s1 - s0;
            gfx.Draw(Matrix4x4.CreateScale(flat + wing * 0.9f, h * 0.55f, l) * basis * Matrix4x4.CreateTranslation(at + y * (0.012f + h * 0.275f)), colour * 0.85f);
            gfx.Draw(Matrix4x4.CreateScale(flat * 0.85f, h, l * 0.995f) * basis * Matrix4x4.CreateTranslation(at + y * (0.015f + h * 0.5f)), colour);
        }
    }

    private static float Mod(float v, float m)
    {
        var r = v % m;
        return r < 0 ? r + m : r;
    }
}
