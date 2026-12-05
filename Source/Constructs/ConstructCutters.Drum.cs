using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// The road header's Cutter Drum (underground mining, terrain brief K3, Sean 2026-12-02; design page "The tunnelling head";
/// docs/sandbox/constructs/gathering-and-salvage.md "Road headers"). The drum's cutting head is a capsule along its axis: from
/// <see cref="CutterDef.Root"/> to <see cref="CutterDef.Nose"/> (where the head starts and its tip), <see cref="CutterDef.Half"/> round.
/// Each tick (server) its head is felt at 15 points round its axis and at its tip against the ground as it is now: in the ground, it is
/// engaged, and how its middle moves gives the ground it goes through (swept across its axis, its length by its diameter; sumped along it,
/// its round), by the share of those points in the ground. It cuts at most <see cref="CutterDef.Rate"/> (0.25 D^3 m3/s in dirt, slower by
/// the ground's hardness); the rest is a backlog that holds the boom back, as a bucket wheel's does. Once its head has moved a share of its
/// radius since its last cut, it lays one flat-floored <see cref="DigKind.BoreFlat"/> through <see cref="Game.Dig"/>: its head's capsule as it
/// stands, the floor <see cref="GroundBore.FloorDrop"/> of its radius under its axis, level across. Swept over a face, those cuts make a
/// tunnel of any section its boom reaches; swept along the floor, a flat floor for the carrier's tracks. Never held: by Sean's roof rule a
/// roof thinner than 6 m over the cut falls in, and the head never stops for supports. What it cuts goes into its bin and on to the
/// nearest Gathering Apron (or Spoil Auger, Ring Chute) on its body.
/// </summary>
public static partial class ConstructCutters
{
    public const float DrumPickSpeed = 2.5f; // m/s at a drum's picks, any size: its look turns at this
    private const byte TouchTicks = 30; // a touched drum's grace (half a second): long enough to go the 2 cm in at a crawl
    private const int DrumRing = 5; // points round the head at each of its three stations (its axis and four at its radius)

    /// <summary>A Cutter Drum's <c>"trencher"</c> block (its <c>"throw"</c> read): its head from root to nose, its axis, its radius.</summary>
    private static void ParseDrum(ConstructPartDef d, JsonElement b, string file)
    {
        var cd = new CutterDef
        {
            IsDrum = true,
            Root = ConstructParts.Vec(ConstructParts.Need(b, "root", file + ": trencher"), file, "trencher.root"),
            Nose = ConstructParts.Vec(ConstructParts.Need(b, "nose", file + ": trencher"), file, "trencher.nose"),
            Axis = ConstructParts.Vec(ConstructParts.Need(b, "axis", file + ": trencher"), file, "trencher.axis"),
            Half = ConstructParts.Num(ConstructParts.Need(b, "half", file + ": trencher"), file, "trencher.half"),
            Width = ConstructParts.Num(ConstructParts.Need(b, "width", file + ": trencher"), file, "trencher.width"),
        };
        ConstructParts.Range(cd.Half, 0.05f, GroundBore.MaxRadius, file, "trencher.half");
        ConstructParts.Range(cd.Width, 0.05f, GroundBore.MaxLength, file, "trencher.width");
        if (MathF.Abs(cd.Axis.Length() - 1) > 0.01f || MathF.Abs(MathF.Abs(cd.Axis.X) + MathF.Abs(cd.Axis.Y) + MathF.Abs(cd.Axis.Z) - 1) > 0.01f)
            throw new ConstructPartException($"{file}: a cutter drum's axis is one of the part's axes");
        if (Vector3.Dot(cd.Nose - cd.Root, cd.Axis) < 0.05f)
            throw new ConstructPartException($"{file}: a cutter drum's nose lies along its axis from its root");
        if (d.PowerDraw <= 0)
            throw new ConstructPartException($"{file}: a cutter drum draws power (\"power\": watts)");
        cd.Rate = CutterDef.DrumRate(2 * cd.Half);
        d.PowerDraw = Pressed.Sig3(CutterDef.DrumWatts(cd.Rate)); // (Digging.json's law, whatever the file says)
        d.Cutter = cd;
        d.DataIn = [ConstructGatherer.RunPort];
    }

    /// <summary>A drum's cutting capsule in the world: its ends (each its radius in from the head's ends) and radius, clamped to a bore's limits.</summary>
    /// <summary>The least length of a drum's capsule along its axis, so its flat floor follows the axis (metres).</summary>
    private const float MinSpan = 0.2f;

    private static void DrumCapsule(CutterDef cd, Vector3 root, Vector3 nose, out Vector3 a, out Vector3 b, out float r)
    {
        r = Math.Clamp(cd.Half, GroundBore.MinRadius, GroundBore.MaxRadius);
        var axis = nose - root;
        var len = axis.Length();
        var dir = len > 1e-4f ? axis / len : Vector3.UnitY;
        // Its ends kept at least MinSpan apart along its axis: a head no longer than its diameter collapsed to a point, whose flat floor is
        // level (GroundBore's foot), so a drum sumped down a slope cut a level floor each slice and left a staircase a hauler stalls on.
        var inset = MathF.Min(r, MathF.Max(0, len * 0.5f - MinSpan * 0.5f));
        (a, b) = (root + dir * inset, nose - dir * inset);
        var span = Vector3.Distance(a, b);
        if (span > GroundBore.MaxLength - 0.05f) // (a drum pressed longer than a bore takes: its middle)
        {
            var m = (a + b) * 0.5f;
            var h = (GroundBore.MaxLength - 0.05f) * 0.5f;
            (a, b) = (m - dir * h, m + dir * h);
        }
    }

    /// <summary>
    /// A Cutter Drum's tick (from <see cref="One"/>): felt round its head; in the ground, engaged; what it sweeps against its rate is the hold
    /// on the boom; each <see cref="DiggingTable.DrumStep"/> of its radius it moves, one flat-floored bore cut of its head.
    /// </summary>
    private static void Drum(ConstructWorld world, IWorldQuery query, Construct c, ref CCutter s, in CPart p, CutterDef cd, CStore st, bool slow, float dt)
    {
        c.WorldFrame(p.Seg, out var q, out var t);
        var root = At(p, q, t, cd.Root);
        var nose = At(p, q, t, cd.Nose);
        var mid = (root + nose) * 0.5f;
        var move = s.HasLast ? mid - s.LastRoot : Vector3.Zero;
        (s.LastRoot, s.LastNose, s.HasLast) = (mid, nose, true);
        if (move.Length() > MaxSpeed * dt)
            move = Vector3.Zero;
        var g = world.ScoopGround;
        if (g is not { Live: true } || p.Broken || c.PartCount < 2)
        {
            s.Engaged = false;
            s.Swept = s.Backlog = 0;
            return;
        }
        var len = Vector3.Distance(root, nose);
        var ax = len > 1e-4f ? (nose - root) / len : Dir(p, q, cd.Axis);
        var u1 = Vector3.Normalize(Vector3.Cross(ax, MathF.Abs(ax.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var u2 = Vector3.Cross(ax, u1);
        var r = cd.Half;
        // Felt at three stations along its head (each its axis and four points at its radius) and at its tip.
        var inGround = 0;
        var deepest = float.NegativeInfinity;
        var low = mid;
        for (var i = 0; i < 3; i++)
        {
            var at = Vector3.Lerp(root, nose, i * 0.5f);
            for (var k = 0; k < DrumRing; k++)
            {
                var pt = k switch { 0 => at, 1 => at + u1 * r, 2 => at - u1 * r, 3 => at + u2 * r, _ => at - u2 * r };
                var dep = Depth(query, pt);
                if (dep > 0.02f)
                    inGround++;
                if (dep > deepest)
                    (deepest, low) = (dep, pt);
            }
        }
        var tipDep = Depth(query, nose + ax * (r * 0.3f));
        if (tipDep > 0.02f)
            inGround++;
        var felt = inGround;
        if (s.Touched)
            s.TouchHold = TouchTicks;
        s.Touched = false;
        if (inGround == 0 && s.TouchHold > 0 && s.Running)
        {
            // Pushed against a face its feel points don't reach (the drawn skin of a dug side lies off the columns' face): the ground's
            // contacts would hold it off for good and it would never bite (the header stalled at the face, 2026-12-03). Its picks take
            // what they touch: it counts as a sliver in the ground, so it cuts there like any other, and the cut takes that skin away.
            s.TouchHold--;
            inGround = 1;
        }
        if (inGround == 0)
        {
            if (s.Engaged && s.Swept > 0.02f && slow)
                DrumCut(world, query, g, c, ref s, cd, st, root, nose, mid); // (lifted out of the face: what it swept since its last cut goes in one more)
            s.Engaged = false;
            s.Swept = s.Backlog = 0;
            return;
        }
        var share = inGround / (3f * DrumRing + 1);
        // Ground it goes through (m3/s): swept across its axis its length by its diameter, sumped along it its round, by its share in the ground.
        var v = move / dt;
        var along = Vector3.Dot(v, ax);
        var across = (v - ax * along).Length();
        var rate = (across * 2 * r * MathF.Max(len, r) + MathF.Abs(along) * MathF.PI * r * r) * share;
        s.Engaged = true;
        if (felt > 0)
            s.TouchHold = 0; // (felt in the ground: the touch has done its work)
        var table = DiggingTable.Current;
        var energy = s.Energy > 0 ? s.Energy : DirtEnergy;
        var face = 2 * r * MathF.Max(len, r); // (m2: what a metre of sweep takes)
        var force = energy * face;
        var moving = rate > 0.002f;
        var way = moving ? Vector3.Normalize(v + new Vector3(1e-6f)) : Vector3.Zero;
        float hold;
        if (s.Running)
        {
            var chew = cd.Rate * DirtEnergy / energy * dt; // (m3 its picks take this tick: harder ground slower)
            s.Swept += rate * dt;
            s.Backlog = Math.Clamp(s.Backlog + rate * dt - chew, 0, face * 4);
            hold = Math.Clamp(s.Backlog / MathF.Max(face * 0.25f, 1e-3f), LightHold, table.ScoopFullForce);
            if (moving)
                s.Linger = BusyLinger;
            var step = MathF.Max(table.DrumStepMin, table.DrumStep * r);
            if (slow && s.Swept > 0.002f && (!s.HasBench || Vector3.DistanceSquared(mid, s.BenchA) >= step * step || Vector3.DistanceSquared(nose, s.BenchB) >= step * step))
                DrumCut(world, query, g, c, ref s, cd, st, root, nose, mid);
        }
        else
            hold = table.ScoopFullForce; // (a still drum is a solid in the face: the boom stalls against it)
        s.Row = low;
        s.Up = moving ? -way : GravityFrames.UpAt(mid);
        s.Drag = force * LightHold;
        s.Cap = force * hold;
    }

    /// <summary>One cut: the drum's head as it stands, a flat-floored bore through <see cref="IScoopGround.Dig"/>; what it measures is owed to its bin.</summary>
    private static void DrumCut(ConstructWorld world, IWorldQuery query, IScoopGround g, Construct c, ref CCutter s, CutterDef cd, CStore st, Vector3 root, Vector3 nose, Vector3 mid)
    {
        if (!g.LogRoom)
        {
            ConstructScoops.Mark(world, st, ConstructScoops.BlockLogFull);
            return;
        }
        if (world.ScoopOps >= DiggingTable.Current.ScoopOpsPerStep)
            return; // (the world's bites this step are spent: next step)
        DrumCapsule(cd, root, nose, out var a, out var b, out var r);
        var op = new DigOp(GroundBore.Kind(flat: true, held: false), a, r, To: b).Quantised;
        Span<float> vol = stackalloc float[(int)GroundKind.COUNT];
        var total = g.Measure(in op, vol);
        world.ScoopOps++;
        (s.HasBench, s.BenchA, s.BenchB) = (true, mid, nose);
        s.Swept = 0;
        if (total <= 0.001f)
            return; // (its head in ground it already cut, or under its own flat floor: nothing to take)
        var ore = default(OreTake);
        var hasOre = world.Resources is { } field && field.OreCutBore(op.At, op.To, op.Radius, out ore);
        var hard = g.Hardness(in op, vol, hasOre ? ore.Share : 0f);
        if (g.Dig(op) == 0)
            return;
        DrumCuts++;
        Yield(world, query, c, ref s, st, vol, total, hasOre, in ore, hard);
    }

    /// <summary>Bore cuts every Cutter Drum has laid since start-up (for --header-check; never saved).</summary>
    public static long DrumCuts;

    /// <summary>"Cutter Drum: 1.00 m head, 0.25 m3/s in dirt, 88 kW - cutting - 120/800 stone".</summary>
    private static string DrumLook(Construct c, int part, ConstructPartDef d, CutterDef cd, CStore st, string held)
    {
        var state = st.Held ? "held off: its Run wire is off" : st.Busy ? "cutting" : "turning: sweep it into a face";
        var apron = false;
        foreach (var i in c.Specials)
            apron |= Takes(c.Parts[i].D.Trench);
        return $"{d.Name}: {2 * cd.Half:0.00} m head, {cd.Rate:0.00} m3/s in dirt, {d.PowerDraw / 1000f:0} kW - {state} - {held}{(apron ? "" : " - no Gathering Apron on its body: it drops what it cuts")}";
    }
}
