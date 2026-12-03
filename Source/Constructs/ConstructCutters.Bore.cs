using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Boring machines (terrain brief K4, Sean 2026-12-02; design page https://claude.ai/artifact/8kEhhhcDpwAbVZcjocLtVK "Tunnelling heads";
/// docs/sandbox/constructs/gathering-and-salvage.md "Boring machines"): a <b>Face Wheel</b> the full width of the tunnel, bolted to the
/// front of a <b>Shield</b>, with a <b>Segment Erector</b> inside it. Running (powered, a Shield on its body, its Run not held off) with
/// its face against the ground, the wheel cuts the ground in front of it at <see cref="DiggingTable.BoreAdvance"/> metres a second of
/// advance in dirt (slower in harder ground); each <see cref="DiggingTable.BoreStep"/> metres it has cut it lays one
/// <see cref="DigKind.Bore"/> of its radius along its drive line (a straight line fixed when it starts, so the tunnel never sags),
/// <b>held</b> while it has Lining Segments for a ring, and the Shield's rams push the machine on into the cut. Behind the shield's tail
/// the erector lays a ring of Lining Segments each segment's length (a pipe of the bore's size, anchored: the tunnel's lining), taking
/// as many segments from the machine's own stores as go round. Out of segments it bores on unlined where the roof stands by depth
/// (Sean's roof rule: only the top <see cref="TerrainEdits.MinRoof"/> metres need lining), and stops in the top 6 m. Spoil goes into
/// the wheel's bin, on to a bulk belt linked from its Out, or off its spout. No allocation per tick; nothing new on the wire: the ground
/// goes by <see cref="Msg.TerrainDig"/>, the rings as bodies, what it shows by its store (Busy, and Blocked for why it waits).
/// </summary>
public static partial class ConstructCutters
{
    /// <summary>What a Face Wheel's store's Blocked says (the look line; on the wire with the store).</summary>
    public const byte FaceGoing = 0, FaceNeedsLining = 20, FaceHard = 21, FaceUnlined = 22;

    private const float LineDrift = 0.35f; // a wheel this share of its radius off its drive line starts a new one
    private const float LineTurnCos = 0.9848f; // ...or turned more than 10 degrees from it (a step opening jolts it a few: the rams steer it back)
    private const float AtFace = 0.05f; // the wheel is at its face within this (m)

    private static readonly int[] _liningPart = new int[8];

    /// <summary>A Face Wheel's tick (from <see cref="One"/>, asleep too: it chews standing still and wakes the body to push it).</summary>
    private static void Face(ConstructWorld world, IWorldQuery query, Construct c, ref CCutter s, in CPart p, CutterDef cd, CStore st, bool slow, float dt)
    {
        var g = world.ScoopGround;
        if (g is not { Live: true } || p.Broken || c.PartCount < 2)
        {
            s.Engaged = false;
            s.Cap = 0;
            return;
        }
        c.WorldFrame(p.Seg, out var q, out var t);
        var centre = At(p, q, t, cd.Root);
        var axis = Dir(p, q, cd.Axis);
        var r = cd.Half;
        // The drive line: kept while the wheel stays on it, a new one where it was moved or turned.
        if (s.HasBench)
        {
            var off = centre - s.BenchA;
            var along = Vector3.Dot(off, s.BenchB);
            if ((off - s.BenchB * along).Length() > LineDrift * r || Vector3.Dot(axis, s.BenchB) < LineTurnCos)
                s.HasBench = false;
        }
        if (!s.HasBench)
        {
            (s.HasBench, s.BenchA, s.BenchB) = (true, centre, axis);
            (s.Front, s.RingAt, s.Chew, s.Need, s.Steps) = (cd.Width * 0.5f, float.NaN, 0, 0, 0);
        }
        var start = s.BenchA;
        var dir = s.BenchB;
        var face = Vector3.Dot(centre - start, dir) + cd.Width * 0.5f;
        var room = s.Front - face;
        var up = GravityFrames.UpAt(centre);
        if (slow)
        {
            Span<float> felt = stackalloc float[(int)GroundKind.COUNT];
            var next = StepOp(in s, cd, DiggingTable.Current, false);
            s.Ahead = g.Measure(in next, felt) > 0.01f; // (the next step has ground in it: the face is there, not open air)
        }
        s.Engaged = s.Ahead && room < r + 1;
        s.Row = start + dir * s.Front;
        s.Up = -dir;
        s.Drag = 0;
        var table = DiggingTable.Current;
        var energy = s.Energy > 0 ? s.Energy : DirtEnergy;
        var area = MathF.PI * r * r;
        if (!s.Running)
        {
            s.Cap = s.Engaged && room <= AtFace ? energy * area * table.ScoopFullForce : 0; // (a still wheel is a solid in its face)
            return;
        }
        // At its face: the wheel chews towards the next step; a step's worth cut, it lays it.
        if (s.Engaged && room <= AtFace)
        {
            if (s.Need <= 0 && slow)
                Plan(world, query, g, c, ref s, cd, st, up);
            if (s.Need > 0)
            {
                s.Chew += table.BoreAdvance * DirtEnergy / energy * dt; // (metres of advance: slower in harder ground)
                s.Linger = BusyLinger;
                if (s.Chew >= s.Need && slow)
                    Bore(world, query, g, c, ref s, cd, st);
            }
        }
        else if (!s.Ahead && room <= AtFace && slow)
            s.Front += BoreStepOf(table); // (nothing to cut ahead: out in the open the rams push it on, as far as the ground is felt)
        // The rams push it off the lining towards the face; at the face it holds.
        room = s.Front - face;
        if (room > AtFace * 0.5f && (s.Engaged || s.Steps > 0))
            Ram(world, c, dir, MathF.Min(table.BoreRamSpeed, room * 4 + 0.1f), dt, centre - start, axis);
        s.Cap = s.Engaged && room <= AtFace ? energy * area * table.ScoopFullForce : 0;
        if (slow)
            Rings(world, c, ref s, cd, st, up);
    }

    /// <summary>Where a boring machine with no belt out drops its spoil: a metre behind its Shield's tail, low in the bore (null: no shield).</summary>
    private static Vector3? FaceSpout(Construct c)
    {
        foreach (var i in c.Specials)
        {
            ref var sp = ref c.Parts[i];
            if (sp.D.Trench != TrenchPiece.Shield)
                continue;
            c.WorldFrame(sp.Seg, out var q, out var t);
            var d = sp.D;
            return At(sp, q, t, new Vector3(0, d.BoundsMin.Y * 0.5f, d.BoundsMin.Z - 1f));
        }
        return null;
    }

    private static float BoreStepOf(DiggingTable table) => MathF.Min(table.BoreStep, GroundBore.MaxLength - GroundBore.MaxRadius * 2);

    /// <summary>The next step's bore: from the face less the wheel's depth to a step past it, along the drive line.</summary>
    private static DigOp StepOp(in CCutter s, CutterDef cd, DiggingTable table, bool held) =>
        new DigOp(GroundBore.Kind(false, held), s.BenchA + s.BenchB * (s.Front - cd.Width), cd.Half, To: s.BenchA + s.BenchB * (s.Front + BoreStepOf(table))).Quantised;

    /// <summary>
    /// Measures the next step (once a step): held while the machine has a Segment Erector and a ring's Lining Segments; unheld only where
    /// the roof stands by depth (its crown at least <see cref="TerrainEdits.MinRoof"/> under the ground as built), else it waits for lining.
    /// </summary>
    private static void Plan(ConstructWorld world, IWorldQuery query, IScoopGround g, Construct c, ref CCutter s, CutterDef cd, CStore st, Vector3 up)
    {
        var table = DiggingTable.Current;
        var held = LiningOnBoard(world, c, cd, out _, out _) > 0;
        if (!held)
        {
            var reach = s.Front + BoreStepOf(table);
            var cover = MathF.Min(BuiltDepth(query, s.BenchA + s.BenchB * reach + up * cd.Half), BuiltDepth(query, s.BenchA + s.BenchB * s.Front + up * cd.Half));
            if (cover < TerrainEdits.MinRoof)
            {
                ConstructScoops.Mark(world, st, FaceNeedsLining); // (its roof would fall in: only lining holds the top 6 m)
                return;
            }
        }
        var op = StepOp(in s, cd, table, held);
        Span<float> vol = stackalloc float[(int)GroundKind.COUNT];
        var total = g.Measure(in op, vol);
        if (total <= 0.01f)
        {
            s.Front += BoreStepOf(table); // (an empty step, a cave or a gully: on without cutting)
            ConstructScoops.Mark(world, st, held ? FaceGoing : FaceUnlined);
            return;
        }
        var share = world.Resources is { } field && field.OreCutBore(op.At, op.To, op.Radius, out var ore) ? ore.Share : 0;
        s.Energy = DirtEnergy * g.Hardness(in op, vol, share);
        var step = BoreStepOf(table);
        (s.Need, s.NeedHeld, s.Chew) = (step * Math.Clamp(total / (MathF.PI * cd.Half * cd.Half * step), 0.05f, 1f), held, 0); // (metres of advance, less where part of the step is open)
        ConstructScoops.Mark(world, st, held ? FaceGoing : FaceUnlined);
    }

    /// <summary>The step cut: its bore laid through the game's dig (logged, sent, saved), what it cut owed to the wheel's bin.</summary>
    private static void Bore(ConstructWorld world, IWorldQuery query, IScoopGround g, Construct c, ref CCutter s, CutterDef cd, CStore st)
    {
        var table = DiggingTable.Current;
        if (!g.LogRoom)
        {
            ConstructScoops.Mark(world, st, ConstructScoops.BlockLogFull);
            return;
        }
        if (world.ScoopOps >= table.ScoopOpsPerStep)
            return; // (the world's bites this step are spent: next step)
        var op = StepOp(in s, cd, table, s.NeedHeld);
        Span<float> vol = stackalloc float[(int)GroundKind.COUNT];
        var total = g.Measure(in op, vol);
        world.ScoopOps++;
        var ore = default(OreTake);
        var hasOre = total > 0 && world.Resources is { } field && field.OreCutBore(op.At, op.To, op.Radius, out ore);
        var share = hasOre ? ore.Share : 0f;
        if (total > 0.001f && g.Dig(op) == 0)
        {
            s.Hard = HardSeconds; // (ground a bore can't take, bedrock or the map's edge: it waits, and tries again)
            ConstructScoops.Mark(world, st, FaceHard);
            return;
        }
        (s.Front, s.Need, s.Chew) = (s.Front + BoreStepOf(table), 0, 0);
        s.Steps++;
        if (total <= 0.001f)
            return;
        var groundUnits = 0f;
        for (var k = 0; k < vol.Length; k++)
            groundUnits += vol[k] * (1 - share) * table.Units[k];
        var oreUnits = hasOre ? ore.UnitsIn(total) : 0;
        CutOre += (long)oreUnits;
        CutGround += (long)groundUnits;
        if (oreUnits >= 1)
        {
            Owe(world, query, c, ref s, st, ore.Material, oreUnits);
            world.Resources?.TakeOre(ore.Deposit, (int)oreUnits);
        }
        OweKind(world, query, c, ref s, st, ref s.Bits0, GroundKind.Dirt, vol[(int)GroundKind.Dirt] * (1 - share) * table.Units[(int)GroundKind.Dirt]);
        OweKind(world, query, c, ref s, st, ref s.Bits1, GroundKind.Stone, vol[(int)GroundKind.Stone] * (1 - share) * table.Units[(int)GroundKind.Stone]);
        OweKind(world, query, c, ref s, st, ref s.Bits2, GroundKind.Sand, vol[(int)GroundKind.Sand] * (1 - share) * table.Units[(int)GroundKind.Sand]);
    }

    /// <summary>The Shields' rams: the body's speed along the drive line brought up towards <paramref name="speed"/> with what they push.</summary>
    private static void Ram(ConstructWorld world, Construct c, Vector3 dir, float speed, float dt, Vector3 off, Vector3 axis)
    {
        if (c.Anchored || c.CarriedBy != 0 || c.InvMass <= 0 || speed <= 0)
            return;
        var force = 0f;
        foreach (var i in c.Specials)
            if (c.Parts[i].D.Trench == TrenchPiece.Shield && !c.Parts[i].Broken)
                force += c.Parts[i].D.RamForce;
        var along = Vector3.Dot(c.Vel, dir);
        if (force <= 0 || along >= speed)
            return;
        c.Wake();
        c.Vel += dir * MathF.Min(force * dt * c.InvMass, speed - along);
        // ...and, braced on the lining, steer it back onto its drive line: across the line and turned to it (a jolt as a step opens tips it).
        var k = MathF.Min(1, SteerRate * dt);
        var across = off - dir * Vector3.Dot(off, dir);
        var drift = c.Vel - dir * Vector3.Dot(c.Vel, dir);
        var back = -across * SteerRate;
        if (back.LengthSquared() > SteerSpeed * SteerSpeed)
            back *= SteerSpeed / back.Length();
        c.Vel += (back - drift) * k;
        c.AngVel += (Vector3.Cross(axis, dir) * SteerRate - c.AngVel) * k;
    }

    private const float SteerRate = 2f, SteerSpeed = 0.2f; // the rams' steering: per second, and m/s at most across the line

    // ---- The lining --------------------------------------------------------------------------------------------------

    /// <summary>Is this a Lining Segment (a Panel Former's "lining" preset panel)?</summary>
    public static bool IsLining(ConstructPartDef d) => HullLoft.IsPanelName(d.Name) && d.Name.StartsWith(HullLoft.LiningPrefix, StringComparison.Ordinal);

    private sealed record SegShape(ConstructPartDef Def, HullLoft.PanelShape? Shape);
    private static SegShape? _segShape; // the last segment kind's shape (one reference: read whole on any thread)

    /// <summary>A Lining Segment's panel shape, its name read once per kind in a row (no allocation while it is the same kind).</summary>
    private static HullLoft.PanelShape? ShapeOf(ConstructPartDef seg)
    {
        if (_segShape is { } had && had.Def == seg)
            return had.Shape;
        var made = new SegShape(seg, HullLoft.PanelOf(seg.Name));
        _segShape = made;
        return made.Shape;
    }

    /// <summary>How many segments of one kind go round a ring of the wheel's bore: its circumference over a segment's width.</summary>
    public static int SegmentsPerRing(CutterDef cd, ConstructPartDef seg) =>
        ShapeOf(seg) is { } sh ? Math.Max(1, (int)MathF.Ceiling(MathF.Tau * cd.Half / MathF.Max(0.2f, sh.W / 100f) - 0.01f)) : int.MaxValue;

    /// <summary>
    /// Rings of Lining Segments the machine has to hand (a Segment Erector on its body; segments in any of its stores, or lying loose within
    /// <see cref="ErectorReach"/> of the erector, on a deck it drags or on the tunnel's floor behind it): how many whole rings of the first
    /// kind found, that kind, and how many go round. 0 with no erector. A scan of the world's bodies: once a step or a ring, and a look.
    /// </summary>
    public static int LiningOnBoard(ConstructWorld world, Construct c, CutterDef cd, out ConstructPartDef? seg, out int per)
    {
        seg = null;
        per = 0;
        if (Erector(world, c) is not { } at)
            return 0;
        var have = 0;
        foreach (var i in c.Specials)
        {
            if (world.StoreOf(c, i) is not { } st)
                continue;
            for (var k = 0; k < st.KindN; k++)
                if (st.KindCount![k] > 0)
                    Count(st.KindDef![k], st.KindCount[k], ref seg, ref have);
            for (var k = 0; k < st.SlotCount; k++)
                if (st.Count[k] > 0)
                    Count(st.Def[k], st.Count[k], ref seg, ref have);
        }
        var bodies = world.Bodies;
        var reach = ErectorReach + 2 * cd.Half;
        for (var b = 0; b < bodies.Count; b++)
            if (bodies[b] is var lb && LooseSegment(c, lb, at, reach))
                Count(lb.Parts[0].Def, 1, ref seg, ref have);
        if (seg == null)
            return 0;
        per = SegmentsPerRing(cd, seg);
        return have / per;
    }

    /// <summary>How far from a Segment Erector loose Lining Segments are within its reach, past the bore's width (m).</summary>
    public const float ErectorReach = 6f;

    /// <summary>The body's first whole Segment Erector's middle (world), or null.</summary>
    private static Vector3? Erector(ConstructWorld world, Construct c)
    {
        foreach (var i in c.Specials)
        {
            ref var p = ref c.Parts[i];
            if (p.D.Trench != TrenchPiece.Erector || p.Broken)
                continue;
            c.WorldFrame(p.Seg, out var q, out var t);
            return At(p, q, t, (p.D.BoundsMin + p.D.BoundsMax) * 0.5f);
        }
        return null;
    }

    /// <summary>A loose Lining Segment nobody holds, of the machine's side, within reach of its erector.</summary>
    private static bool LooseSegment(Construct c, Construct b, Vector3 at, float reach) =>
        b != c && b is { Loose: true, PartCount: 1, Driver: 255, CarriedBy: 0, GrabbedBy: 255 } && IsLining(b.Parts[0].D)
        && (Factions.Shares(b.Owner, c.Owner) || b.Owner == 255) && Vector3.DistanceSquared(b.Pos, at) <= reach * reach;

    private static void Count(ushort id, int n, ref ConstructPartDef? seg, ref int have)
    {
        if (seg != null)
        {
            if (seg.Id == id)
                have += n;
            return;
        }
        if (ConstructParts.Get(id) is { } d && IsLining(d))
            (seg, have) = (d, n);
    }

    /// <summary>
    /// 10 Hz: a ring laid behind the shield's tail for each segment's length the machine has gone, while it has the segments (a lined
    /// ring is a pipe the bore's size, its wall the segments' thickness, anchored); with none, that length is left bare.
    /// </summary>
    private static void Rings(ConstructWorld world, Construct c, ref CCutter s, CutterDef cd, CStore st, Vector3 up)
    {
        var shield = -1;
        foreach (var i in c.Specials)
            if (c.Parts[i].D.Trench == TrenchPiece.Shield && !c.Parts[i].Broken)
            {
                shield = i;
                break;
            }
        if (shield < 0)
            return;
        ref var sp = ref c.Parts[shield];
        var sd = sp.D;
        var mid = (sd.BoundsMin + sd.BoundsMax) * 0.5f;
        var half = (sd.BoundsMax - sd.BoundsMin) * 0.5f;
        var tailLocal = mid - sd.RamAxis * Vector3.Dot(Vector3.Abs(sd.RamAxis), half);
        c.WorldFrame(sp.Seg, out var q, out var t);
        var tail = Vector3.Dot(At(sp, q, t, tailLocal) - s.BenchA, s.BenchB);
        if (float.IsNaN(s.RingAt))
            s.RingAt = tail;
        if (tail < s.RingAt)
            return;
        var rings = LiningOnBoard(world, c, cd, out var seg, out var per);
        var shape = seg != null ? ShapeOf(seg) : null;
        var len = shape is { } sh0 ? sh0.L / 100f : BoreStepOf(DiggingTable.Current);
        if (tail < s.RingAt + len)
            return;
        if (rings <= 0 || shape is not { } sh)
        {
            s.RingAt += len; // (no segments: that length stays bare)
            return;
        }
        var mat = RecyclingTable.Current.IdOf(sh.Material);
        var dia = (ushort)Math.Clamp((int)(cd.Half * 200f / Extrusion.StepCm) * Extrusion.StepCm, Extrusion.MinSectionCm, Extrusion.MaxSectionCm);
        var wall = (ushort)Math.Clamp((sh.Mm + 9) / 10, 1, Math.Min(Extrusion.MaxWallCm, (dia - Extrusion.MinBoreCm) / 2));
        var length = (ushort)Math.Clamp((sh.L + Extrusion.StepCm / 2) / Extrusion.StepCm * Extrusion.StepCm, Extrusion.StepCm, Extrusion.MaxLengthCm);
        if (Extrusion.Def(new ExtrusionKey(0, dia, dia, length, mat, false, ExShape.Pipe, wall)) is not { } ring)
        {
            Console.WriteLine($"[bore] body {c.Id}: no lining ring {dia} cm across of {sh.Material}: the ring was left out");
            s.RingAt += len;
            return;
        }
        // The segments: loose ones by the erector first, then whichever stores hold them.
        var taken = 0;
        if (Erector(world, c) is { } eat)
        {
            var bodies = world.Bodies;
            var reach = ErectorReach + 2 * cd.Half;
            for (var k = bodies.Count - 1; k >= 0 && taken < per; k--)
                if (bodies[k] is var lb && LooseSegment(c, lb, eat, reach) && lb.Parts[0].Def == seg!.Id)
                {
                    world.Remove(lb);
                    taken++;
                }
        }
        foreach (var i in c.Specials)
        {
            if (taken >= per)
                break;
            if (world.StoreOf(c, i) is not { } bin || ConstructCrafting.Holds(bin, (ushort)seg!.Id) <= 0)
                continue;
            while (taken < per && ConstructCrafting.Holds(bin, (ushort)seg.Id) > 0 && ConstructCrafting.TakeOne(world, c, i, bin, seg))
                taken++;
        }
        if (taken < per)
        {
            Console.WriteLine($"[bore] body {c.Id}: took {taken} of the {per} Lining Segments a ring needs: those went, the ring was left out");
            s.RingAt += len;
            return;
        }
        // The ring: a pipe along the drive line from RingAt, its up the ground's.
        var z = s.BenchB;
        var x = Vector3.Cross(up, z);
        x = x.LengthSquared() > 1e-4f ? Vector3.Normalize(x) : Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, z) + new Vector3(1e-4f, 0, 0));
        var y = Vector3.Cross(z, x);
        var rot = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
        var body = world.Create(s.BenchA + z * s.RingAt, rot);
        s.RingAt += len;
        if (body == null)
        {
            Console.WriteLine($"[bore] body {c.Id}: no room in the world for a lining ring: its {per} segments went into nothing");
            return;
        }
        world.AddPart(body, ring, Vector3.Zero, 0);
        body.Owner = c.Owner;
        body.Anchored = true;
        body.Rebuild();
        RingsLaid++;
    }

    /// <summary>Lining rings every machine has laid since start-up (for --boring-check; never saved).</summary>
    public static long RingsLaid;

    // ---- The look line -----------------------------------------------------------------------------------------------

    /// <summary>"Face Wheel: 3.0 m bore, 0.71 m3/s (0.10 m/s) in dirt, 250 kW - boring - lining: 3 rings on board, 4 Lining Segments a ring - empty".</summary>
    private static string FaceLook(ConstructWorld? world, Construct c, int part, ConstructPartDef d, CutterDef cd, CStore st, bool shield, string held)
    {
        var table = DiggingTable.Current;
        var area = MathF.PI * cd.Half * cd.Half;
        var state = st.Held ? "held off: its Run wire is off" : !shield ? "no Shield on its body: its rams push it and turn it"
            : st.Blocked == FaceNeedsLining ? "waiting: out of Lining Segments in the top 6 m, where only lining holds the roof"
            : st.Blocked == FaceHard ? "stopped: ground a bore can't take" : st.Busy ? (st.Blocked == FaceUnlined ? "boring, unlined (the roof stands by depth)" : "boring") : "turning: push its face into the ground";
        var lining = "no Segment Erector on its body: it can't line";
        foreach (var i in c.Specials)
            if (c.Parts[i].D.Trench == TrenchPiece.Erector)
            {
                lining = "lining: no Lining Segments by its erector";
                if (world is { } w && LiningOnBoard(w, c, cd, out var seg, out var per) is var rings && seg != null)
                    lining = $"lining: {rings} ring{(rings == 1 ? "" : "s")} on board, {per} {seg.Name} a ring";
                break;
            }
        return $"{d.Name}: {2 * cd.Half:0.0} m bore, {area * table.BoreAdvance:0.00} m3/s ({table.BoreAdvance:0.00} m/s) in dirt, {d.PowerDraw / 1000f:0} kW - {state} - {lining} - {held}";
    }
}
