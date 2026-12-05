using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Aisle Stacker (storage review brief B, 2026-12-05): a lifter whose mast runs along one run of Small Crane Rails laid on the floor
/// down a pallet rack aisle, whose carriage rises on the mast and whose telescopic forks reach sideways into the rack levels either side,
/// covered ones too (an arm or a crane reaches down from above, so they skip a level with another over it: ConstructRackLevels.Covered).
/// It is of the cranes' family (<see cref="LifterDef.Bridge"/> and <see cref="LifterDef.Stacker"/>): a copy of its def per part carries its
/// rail's reach (worked out on each peer at a rebuild, nothing saved or sent), the lift word and its clocks are a crane's. Its moves: the
/// forks draw in to the aisle, the mast travels and the carriage rises or falls together (each on its own ramped leg), the forks reach out.
/// Its part file is the drive cabinet at the rail's near end; the mast, carriage and forks are drawn from the hand (LifterRender.DrawStacker).
/// </summary>
public static partial class ConstructLifters
{
    public const int StackerPoints = 256; // a stacker's points: both sides of a 20-bay, 5-level aisle are 200 levels, with pads and machines at its ends
    public const float ForkSpeed = 0.8f, ForkRamp = 0.25f; // m/s and s: the forks reaching out and drawing in
    public const float ForkLift = 0.05f; // the forks raise a piece this much off its level before drawing it in, and set it down as much at the end

    /// <summary>How many points a lifter keeps (<see cref="MaxPoints"/>; a stacker's aisle holds far more racks).</summary>
    public static int PointCap(LifterDef ld) => ld.Stacker ? StackerPoints : MaxPoints;

    /// <summary>A stacker's reach from its rail's run [<paramref name="lo"/>, <paramref name="hi"/>] (along its +z from Base), into <paramref name="copy"/>.</summary>
    private static void StackerRun(LifterDef own, LifterDef copy, float lo, float hi)
    {
        (copy.Up, copy.ReachMin) = (own.Up, own.ReachMin);
        lo = MathF.Max(lo, 0); // (the mast runs from the cabinet's face along the rail, never back through the cabinet)
        hi = MathF.Min(hi, MaxRun);
        if (hi - lo < 2 * StackerFoot + 0.25f)
            return; // (RailWhy 1: not enough rail for the mast to stand on)
        copy.RailWhy = 0;
        (copy.RunLo, copy.RunHi) = (lo + StackerFoot, hi - StackerFoot);
        var zz = MathF.Max(MathF.Abs(copy.RunLo), MathF.Abs(copy.RunHi));
        copy.ReachMax = MathF.Sqrt(own.AcrossMax * own.AcrossMax + zz * zz); // (the box's horizontal radius: what the distance cuts read)
    }

    public const float StackerFoot = 0.6f; // the mast's travelling base: half its length along the rail (its middle stays this far inside the run's ends)

    /// <summary>A stacker's reach: across its rail either side between its reach's ends, along its run, from its forks' lowest to the mast's top.</summary>
    private static bool StackerReach(LifterDef ld, Vector3 d) =>
        ld.RailWhy == 0 && MathF.Abs(d.X) >= ld.AcrossMin - 0.01f && MathF.Abs(d.X) <= ld.AcrossMax + 0.01f
        && d.Z >= ld.RunLo - 0.01f && d.Z <= ld.RunHi + 0.01f && d.Y >= -ld.Down - 0.01f && d.Y <= ld.Up + 0.01f;

    /// <summary>
    /// A stacker's legs between two middles (part frame): the forks in (lifting the piece <see cref="ForkLift"/> off its level when they
    /// reach in), the travel and the hoist together, the forks out (setting it down as much). <paramref name="y0"/> and <paramref name="y1"/>:
    /// the hoist leg's ends.
    /// </summary>
    private static void StackerLegs(LifterDef ld, Vector3 from, Vector3 to, out float fin, out float run, out float lift, out float fout, out float y0, out float y1)
    {
        fin = MathF.Abs(from.X - ld.Base.X);
        fout = MathF.Abs(to.X - ld.Base.X);
        run = MathF.Abs(to.Z - from.Z);
        y0 = from.Y + (fin > 0.01f ? ForkLift : 0);
        y1 = to.Y + (fout > 0.01f ? ForkLift : 0);
        lift = MathF.Abs(y1 - y0);
    }

    private static float StackerSeconds(LifterDef ld, Vector3 from, Vector3 to)
    {
        StackerLegs(ld, from, to, out var fin, out var run, out var lift, out var fout, out _, out _);
        return LegTime(fin, ForkSpeed, ForkRamp) + MathF.Max(LegTime(run, ld.Speed, ld.Ramp), LegTime(lift, ld.Hoist, ld.Ramp)) + LegTime(fout, ForkSpeed, ForkRamp);
    }

    /// <summary>A stacker's middle <paramref name="sec"/> s into its legs (after the handling's first half).</summary>
    private static Vector3 StackerAt(LifterDef ld, CLift l, Vector3 from, Vector3 to, float sec, out Quaternion rot)
    {
        StackerLegs(ld, from, to, out var fin, out var run, out var lift, out var fout, out var y0, out var y1);
        var ax = ld.Base.X;
        rot = l.FromRot;
        var t0 = LegTime(fin, ForkSpeed, ForkRamp);
        if (sec < t0)
        {
            var f = LegAt(fin, ForkSpeed, ForkRamp, sec) / MathF.Max(fin, 1e-4f);
            return new Vector3(from.X + (ax - from.X) * f, from.Y + (y0 - from.Y) * MathF.Min(1, f * 4), from.Z); // (lifted off the level first)
        }
        sec -= t0;
        var t1 = MathF.Max(LegTime(run, ld.Speed, ld.Ramp), LegTime(lift, ld.Hoist, ld.Ramp));
        if (sec < t1)
        {
            var z = from.Z + MathF.Sign(to.Z - from.Z) * LegAt(run, ld.Speed, ld.Ramp, sec);
            var y = y0 + MathF.Sign(y1 - y0) * LegAt(lift, ld.Hoist, ld.Ramp, sec);
            rot = Quaternion.Slerp(l.FromRot, l.ToRot, t1 > 0 ? sec / t1 : 1);
            return new Vector3(ax, y, z);
        }
        sec -= t1;
        rot = l.ToRot;
        var o = LegAt(fout, ForkSpeed, ForkRamp, sec);
        if (o >= fout)
            return to;
        var g = o / MathF.Max(fout, 1e-4f);
        return new Vector3(ax + (to.X - ax) * g, to.Y + (y1 - to.Y) * MathF.Min(1, (1 - g) * 4), to.Z); // (set down on the level at the end)
    }

    /// <summary>A stacker at rest: its forks in, low, at its run's near end.</summary>
    private static Vector3 StackerRest(LifterDef ld) => new(ld.Base.X, ld.Base.Y + 0.4f, ld.Base.Z + Math.Clamp(0, ld.RunLo, MathF.Max(ld.RunLo, ld.RunHi)));

    /// <summary>
    /// Where a stacker's forks are under a piece of kind <paramref name="d"/> turned by
    /// <paramref name="rot"/>: the middle of the piece's underside as it lies (the forks lift from under; an arm's and a crane's hand is
    /// on its top, <see cref="TopOf"/>).
    /// </summary>
    public static Vector3 BottomOf(ConstructPartDef d, Quaternion rot)
    {
        var top = TopOf(d, rot);
        var mid = Vector3.Transform((d.BoundsMin + d.BoundsMax) * 0.5f, rot);
        return mid - (top - mid);
    }

    /// <summary>The hand's point on a carried piece: an arm's or a crane's on its top, a stacker's forks under it.</summary>
    public static Vector3 HandOn(LifterDef ld, ConstructPartDef d, Quaternion rot) => ld.Stacker ? BottomOf(d, rot) : TopOf(d, rot);
}
