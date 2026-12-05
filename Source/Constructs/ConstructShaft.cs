using System.Numerics;

namespace CallOfSlop;

/// <summary>The guide a Skip or a Cage rides (server; <see cref="Construct.GuideHold"/>): the guide body and part, and where on its line the rider's eye keeps.</summary>
public struct ShaftGuideHold
{
    public ushort Body; // the guide's body id
    public ushort Part; // the Shaft Guide part it is on now
    public Vector2 Off; // where its eye keeps across the guide's line, along the guide's x and z: under the lead its rope hangs from, as it took the guide
    public Quaternion Turn; // its turn in the guide body's frame, as it took the guide (the rails keep it square)
    public byte Look; // ticks to the next look for a guide, while it rides none
    public bool On;
}

/// <summary>
/// A mine shaft's hoist (terrain brief K5, Sean 2026-12-02; design https://claude.ai/artifact/8kEhhhcDpwAbVZcjocLtVK "Shaft";
/// docs/sandbox/constructs/gathering-and-salvage.md "Shafts and hoists"). A headframe is player-built: a Drill Mast or beams with a Sheave
/// on top and a Hoist Drum at its foot (ConstructRigs). Three pieces ride and line the shaft:
/// <list type="bullet">
/// <item><b>Skip</b> (Bucket die): a door scoop with an eye for the drum's rope. Wound up until its eye is within <see cref="TipNear"/> of
/// the sheave it hangs from (the headframe's scroll), still, it tips: its door opens and its load goes into the nearest bin or hopper of
/// another body within <see cref="TipReach"/> of its door. Filled at the bottom as any bin is (a chute, a scoop, a hopper over it).</item>
/// <item><b>Cage</b> (Tank die): a car with an eye on its roof, a person rides it as a deck.</item>
/// <item><b>Shaft Guide</b> (Beam die): rails along its length, ladder rungs (F climbs it, guide to guide), a lamp socket. A Skip or a Cage
/// whose eye comes within <see cref="GuideReach"/> of a guide's line takes it: from then on its eye keeps its place across that line, under
/// the sheave its rope hangs from, and it keeps the turn it had (the guide's velocity, no swing, no twist) as it goes up and down, guide to
/// guide on the same body, until it passes the guides' ends.</item>
/// </list>
/// The guides are the shaft wall's: an anchored body (a guide hung off the headframe's body also works). They take no load back: a rider
/// meets them as a rail does. Nothing here goes on the wire: the clients see the poses.
/// </summary>
public static class ConstructShaft
{
    /// <summary>How far across from a guide's line a rider's eye takes it (m).</summary>
    public const float GuideReach = 4f;

    /// <summary>How far past a guide's ends along its line a rider still rides it (m): guides end to end hand over.</summary>
    public const float GuideOverrun = 0.35f;

    /// <summary>How fast a rider is put back on its place across the line and its turn (per second of error), and the most it is moved so (m/s, rad/s).</summary>
    public const float GuideStiff = 8f, GuideMaxFix = 2f, GuideMaxTurn = 1f;

    /// <summary>The most a rider is put back across the line at once (m): pushed further off, it takes where it is as its place.</summary>
    public const float GuideGive = 0.05f;

    /// <summary>The share of the way to the guide's turn a rider's spin is brought each tick: forced whole, with its place held too, a rider meeting a rough wall wedges.</summary>
    public const float GuideTurnShare = 0.2f;

    /// <summary>A Skip tips when its eye is this near the sheave its rope runs over (m), and goes into a store this near its door (m).</summary>
    public const float TipNear = 2.5f, TipReach = 4f;

    /// <summary>How slow a Skip must be to tip (m/s).</summary>
    public const float TipStill = 0.5f;

    private const int LookEvery = 15; // ticks between looks for a guide while a rider has none

    private static readonly List<Construct> _near = new(32);

    /// <summary>A guide part's line in the world: its foot (the part's y minimum, middle of x and z), its way up its y, its length, its x and z.</summary>
    private static void Line(Construct g, int part, out Vector3 foot, out Vector3 up, out float len, out Vector3 x, out Vector3 z)
    {
        ref var p = ref g.Parts[part];
        var d = p.D;
        g.WorldFrame(p.Seg, out var q, out var t);
        var mid = (d.BoundsMin + d.BoundsMax) * 0.5f;
        foot = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, new Vector3(mid.X, d.BoundsMin.Y, mid.Z)), q);
        up = Vector3.Transform(Rot24.Apply(p.Rot, Vector3.UnitY), q);
        x = Vector3.Transform(Rot24.Apply(p.Rot, Vector3.UnitX), q);
        z = Vector3.Transform(Rot24.Apply(p.Rot, Vector3.UnitZ), q);
        len = d.BoundsMax.Y - d.BoundsMin.Y;
    }

    /// <summary>The first Skip or Cage on a body, or -1.</summary>
    public static int RiderPart(Construct c)
    {
        if (!c.ShaftRider)
            return -1;
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.Rig is { Kind: RigKind.Skip or RigKind.Cage } && !c.Parts[i].Broken)
                return i;
        return -1;
    }

    /// <summary>The best guide on <paramref name="g"/> for an eye at <paramref name="eye"/>: along its span, nearest across within the reach; or -1.</summary>
    private static int Best(Construct g, Vector3 eye, out float across)
    {
        var best = -1;
        across = GuideReach;
        for (var k = 0; k < g.GuideCount; k++)
        {
            int i = g.Guides![k];
            if (i >= g.PartCount || g.Parts[i].Broken)
                continue;
            Line(g, i, out var foot, out var up, out var len, out _, out _);
            var rel = eye - foot;
            var t = Vector3.Dot(rel, up);
            if (t < -GuideOverrun || t > len + GuideOverrun)
                continue;
            var off = (rel - up * t).Length();
            if (off < across)
                (best, across) = (i, off);
        }
        return best;
    }

    /// <summary>
    /// The physics tick, a free awake body with a Skip or a Cage (ConstructPhysics): looks for a guide now and then, and while it rides
    /// one keeps its eye's place across the guide's line and its turn with the guide's body.
    /// </summary>
    internal static void Step(ConstructWorld world, Construct c)
    {
        ref var h = ref c.GuideHold;
        var rider = RiderPart(c);
        if (rider < 0)
        {
            h.On = false;
            return;
        }
        var eye = ConstructWorld.HitchPoint(c, rider);
        if (!h.On)
        {
            if (h.Look > 0)
            {
                h.Look--;
                return;
            }
            h.Look = LookEvery;
            Take(world, c, eye, ref h);
            if (!h.On)
                return;
        }
        if (world.Get(h.Body) is not { } g || g == c || g.GuideCount == 0 || h.Part >= g.PartCount || g.Parts[h.Part].D.Rig is not { Kind: RigKind.Guide } || g.Parts[h.Part].Broken)
        {
            h.On = false;
            return;
        }
        Line(g, h.Part, out var foot, out var up, out var len, out var x, out var z);
        var t = Vector3.Dot(eye - foot, up);
        if (t < -GuideOverrun || t > len + GuideOverrun)
        {
            // On to the next guide of the same line, its place across carried over; none: it has left the guides (the top or the foot).
            var world0 = x * h.Off.X + z * h.Off.Y;
            var next = Best(g, eye, out _);
            if (next < 0)
            {
                h.On = false;
                h.Look = LookEvery;
                return;
            }
            h.Part = (ushort)next;
            Line(g, next, out foot, out up, out len, out x, out z);
            h.Off = new Vector2(Vector3.Dot(world0, x), Vector3.Dot(world0, z));
            t = Vector3.Dot(eye - foot, up);
        }
        var want = foot + up * t + x * h.Off.X + z * h.Off.Y;
        var err = want - eye;
        err -= up * Vector3.Dot(err, up);
        if (err.LengthSquared() > GuideGive * GuideGive)
        {
            // Held off its place (a rough wall, another rider): it rides where it was pushed, so the rails never wedge it against what holds it.
            var give = err * (1 - GuideGive / err.Length());
            h.Off -= new Vector2(Vector3.Dot(give, x), Vector3.Dot(give, z));
            err -= give;
        }
        var gv = g.PointVel(eye);
        var rel = c.Vel - gv;
        var across = rel - up * Vector3.Dot(rel, up);
        var fix = err * GuideStiff;
        if (fix.LengthSquared() > GuideMaxFix * GuideMaxFix)
            fix *= GuideMaxFix / fix.Length();
        c.Vel += fix - across; // (along the line it goes as its rope and weight say; across, it rides the rails)
        var turn = g.Rot * h.Turn * Quaternion.Inverse(c.Rot); // (what turns it back to its turn on the rails)
        if (turn.W < 0)
            turn = -turn;
        var back = new Vector3(turn.X, turn.Y, turn.Z) * (2 * GuideStiff); // (small angles: twice the vector part is the axis times the angle)
        if (back.LengthSquared() > GuideMaxTurn * GuideMaxTurn)
            back *= GuideMaxTurn / back.Length();
        c.AngVel += (g.AngVel + back - c.AngVel) * GuideTurnShare; // (no swing and no twist: the rails bring it square, a share a tick, so what it meets can still turn it off a rough wall)
    }

    /// <summary>Takes the nearest guide in reach of the eye on another body, keeping where across its line the eye is now.</summary>
    private static void Take(ConstructWorld world, Construct c, Vector3 eye, ref ShaftGuideHold h)
    {
        var near = world.Near(eye, GuideReach + 1, _near);
        var bestAcross = float.MaxValue;
        for (var n = 0; n < near.Count; n++)
        {
            var g = near[n];
            if (g == c || g.GuideCount == 0)
                continue;
            var i = Best(g, eye, out var across);
            if (i < 0 || across >= bestAcross)
                continue;
            bestAcross = across;
            Line(g, i, out var foot, out var up, out _, out var x, out var z);
            var rel = (Hung(world, c, out var lead) ? lead : eye) - foot;
            rel -= up * Vector3.Dot(rel, up);
            h.Body = g.Id;
            h.Part = (ushort)i;
            h.Off = new Vector2(Vector3.Dot(rel, x), Vector3.Dot(rel, z));
            h.Turn = Quaternion.Normalize(Quaternion.Inverse(g.Rot) * c.Rot);
            h.On = true;
        }
    }

    /// <summary>The lead (sheave) or hook the rider's rope hangs from, when it hangs from one.</summary>
    private static bool Hung(ConstructWorld world, Construct c, out Vector3 at)
    {
        at = default;
        var part = RiderPart(c);
        var k = part < 0 ? -1 : world.CouplingOf(c, part);
        if (k < 0)
            return false;
        ref var cp = ref world.Couplings[k];
        var (body, hook) = cp.BodyA == c.Id && cp.PartA == part ? (cp.BodyB, cp.PartB) : (cp.BodyA, cp.PartA);
        if (world.Get(body) is not { } a || hook >= a.PartCount)
            return false;
        at = ConstructWorld.HitchPoint(a, hook);
        return true;
    }

    // ---- The Skip -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// Is this Skip at the top of its wind: its eye within <see cref="TipNear"/> of the sheave (or drum) its rope hangs from, and still?
    /// </summary>
    internal static bool AtTip(ConstructWorld world, Construct c, int part)
    {
        if (c.Vel.LengthSquared() > TipStill * TipStill)
            return false;
        var k = world.CouplingOf(c, part);
        if (k < 0)
            return false;
        ref var cp = ref world.Couplings[k];
        var (hookBody, hookPart) = cp.BodyA == c.Id && cp.PartA == part ? (cp.BodyB, cp.PartB) : (cp.BodyA, cp.PartA);
        if (world.Get(hookBody) is not { } a || hookPart >= a.PartCount)
            return false;
        return Vector3.DistanceSquared(ConstructWorld.HitchPoint(a, hookPart), ConstructWorld.HitchPoint(c, part)) <= TipNear * TipNear;
    }

    /// <summary>The nearest bin or hopper of another body within <see cref="TipReach"/> of a tipping Skip's door (not a scoop), or false.</summary>
    internal static bool TipInto(ConstructWorld world, Construct c, Vector3 door, out Construct? body, out int store)
    {
        body = null;
        store = -1;
        var best = float.MaxValue;
        var near = world.Near(door, TipReach + 8, _near);
        for (var n = 0; n < near.Count; n++)
        {
            var b = near[n];
            if (b == c || !b.HasBin)
                continue;
            for (var i = 0; i < b.PartCount; i++)
            {
                var d = b.Parts[i].D;
                if (!d.IsBin || d.Scoop != null || b.Parts[i].Broken || d.IsRecycler || d.IsGatherer || d.IsGrower || d.IsExtruder)
                    continue;
                var half = (d.BoundsMax - d.BoundsMin).Length() * 0.5f;
                var dist = Vector3.Distance(ConstructRender.PartCentre(b, i), door) - half;
                if (dist > TipReach || dist >= best)
                    continue;
                (best, body, store) = (dist, b, i);
            }
        }
        return body != null;
    }
}
