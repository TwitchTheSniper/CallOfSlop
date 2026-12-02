using System.Numerics;
using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>
/// Pit plans on the server and the wire (docs/sandbox/TERRAIN-DIGGING.md "Pit plans"; the plans themselves are PitPlans.cs): the ground
/// drill's Survey and Bench modes ask through <see cref="CActKind.Sculpt"/> with kind bytes past every dig kind (protocol 553), the server
/// stakes, removes and guards plans, cuts the hand bench's strips, measures each plan a box a tick (what is left over its design and the ore
/// in it) and sends the list to everyone when it changes (<see cref="Msg.PitPlans"/>, at most twice a second) and to each joiner. The plans
/// are saved with the world (the PITS section). Nothing allocates in a steady tick.
/// </summary>
public sealed partial class Game
{
    /// <summary>The Sculpt act's kind bytes for plans (past every <see cref="DigKind"/>): stake, remove, guard on or off, a bench strip.</summary>
    public const byte PlanAdd = 0xF0, PlanRemove = 0xF1, PlanGuard = 0xF2, PlanBench = 0xF3;

    private readonly DigOp[] _pitBoxes = new DigOp[PitPlanSet.MaxBoxes];
    private int _pitBoxN, _pitBox, _pitPlanAt = -1, _pitVersionSent = -1;
    private ushort _pitPlanId;
    private float _pitSum, _pitOre;
    private byte _pitOreMat;
    private bool _pitNumbersDirty;
    private double _pitSentAt = double.NegativeInfinity;
    private readonly double[] _benchAt = new double[256];
    private readonly float[] _benchHard = [.. Enumerable.Repeat(1f, 256)]; // (how hard each player's last strip was: the next waits as many times the rate)

    /// <summary>
    /// Both sides: how hard the Bench mode's strip <paramref name="op"/> is against dirt, ore included, at least 1 (hard rock, GroundHardness.cs):
    /// the server waits this many times the rate after it, and the client paces itself the same.
    /// </summary>
    public float BenchHardness(in DigOp op)
    {
        if (DigGround is not { } e)
            return 1;
        var table = DiggingTable.Current;
        Span<float> volume = stackalloc float[(int)GroundKind.COUNT];
        if (GroundHardness.Measure(e, in op, table, volume, 0, out var hard) <= 0.01f)
            return 1;
        var floor = PitPlan.HeightOf(op.At);
        if (World.Map.Resources is { } field && field.OreCutBox(op.At, PitPlan.AtHeight(op.To, floor), op.Radius, PitPlan.HeightOf(op.To) - floor, out var ore))
            hard = GroundHardness.Of(table, volume, e.Loose, ore.Share, op.At);
        return Math.Clamp(hard, 1, 1 + MaxSculptDebt);
    }

    // ---- Client (or the host itself): the asks

    public void SandboxPitPlanAdd(PitShape shape, Vector3 a, Vector3 b, Vector3 c, float depth, float benchHeight, float benchWidth, float rampWidth)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Sculpt).U8(PlanAdd).U8((byte)shape).Vec(a).Vec(b).Vec(c).F32(depth).F32(benchHeight).F32(benchWidth).F32(rampWidth);
        SandboxSendBuilt(w);
    }

    public void SandboxPitPlanRemove(ushort id)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Sculpt).U8(PlanRemove).U16(id);
        SandboxSendBuilt(w);
    }

    public void SandboxPitPlanGuard(ushort id)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Sculpt).U8(PlanGuard).U16(id);
        SandboxSendBuilt(w);
    }

    public void SandboxPitBench(Vector3 at)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Sculpt).U8(PlanBench).Vec(at);
        SandboxSendBuilt(w);
    }

    // ---- Server: the acts

    /// <summary>A plan act (the Sculpt act's kind byte <paramref name="op"/> past every dig kind). A refusal goes back as a notice.</summary>
    private string? SandboxPitPlanAct(Player p, byte op, ref PacketReader r, Vector3 eye, double now)
    {
        ref var h = ref SandboxHands.Hand(p.Id);
        if (h.Seated)
            return "get out of the seat first";
        if (h.Tool != ConstructTool.GroundDrill)
            return "take out the ground drill (the tool wheel) to survey";
        var set = Constructs.PitPlans;
        var table = DiggingTable.Current;
        switch (op)
        {
            case PlanAdd:
            {
                if (!r.Has(1 + 36 + 16))
                    return null;
                var shape = (PitShape)r.U8();
                var (a, b, c) = (r.Vec(), r.Vec(), r.Vec());
                var (depth, benchH, benchW, rampW) = (r.F32(), r.F32(), r.F32(), r.F32());
                if (SculptRefusal() is { } off)
                    return off;
                if (!float.IsFinite(a.X + a.Y + a.Z) || Vector3.Distance(eye, a) > table.SurveyReach * ShellFrames.ScaleOf(p) + PitPlanSet.MaxSide + 10f)
                    return "too far away";
                if (PitPlanSet.Make(shape, a, b, c, depth, benchH, benchW, rampW, out var plan) is { } why)
                    return why;
                if (!set.Add(ref plan))
                    return $"a world holds at most {PitPlanSet.Max} pit plans: remove one first (Survey mode, {SandboxKeys.Aim} on it)";
                (_pitPlanAt, _pitPlanId, _pitBoxN) = (set.Count - 1, plan.Id, 0); // (measured next: its first measure is the ground it had)
                Console.WriteLine($"[pitplan] {p.Name} staked {plan.Name}: {plan.Describe()}");
                return null;
            }
            case PlanRemove:
            {
                if (!r.Has(2))
                    return null;
                var id = r.U16();
                var i = set.IndexOf(id);
                if (i < 0)
                    return "that plan is gone already";
                Console.WriteLine($"[pitplan] {p.Name} took {set.Plans[i].Name} up");
                set.Remove(id);
                return null;
            }
            case PlanGuard:
            {
                if (!r.Has(2))
                    return null;
                var i = set.IndexOf(r.U16());
                if (i < 0)
                    return "that plan is gone already";
                set.Plans[i].Guard = !set.Plans[i].Guard;
                set.Version++;
                return null;
            }
            case PlanBench:
                return r.Has(12) ? SculptBench(p, table, r.Vec(), eye, now) : null;
        }
        return null;
    }

    /// <summary>
    /// The hand bench (the drill's Bench mode): a strip cut across the plan at the aimed spot (<see cref="PitPlanSet.BenchStrip"/>), carried
    /// off as digging gives it (each kind of ground, and the ore of a body it passes through), one every <see cref="DiggingTable.BenchSeconds"/>.
    /// </summary>
    private string? SculptBench(Player p, DiggingTable table, Vector3 at, Vector3 eye, double now)
    {
        if (SculptRefusal() is { } off)
            return off;
        if (!float.IsFinite(at.X + at.Y + at.Z) || Vector3.Distance(at, eye) > table.Reach * ShellFrames.ScaleOf(p) + 0.75f)
            return "too far away";
        if (now - _benchAt[p.Id] < table.BenchSeconds * 0.7 * _benchHard[p.Id] && now >= _benchAt[p.Id])
            return null; // (faster than the rate: a client keeps it, and bunched packets are let through at 70%; a strip in hard rock waits longer)
        _benchAt[p.Id] = now;
        var e = DigGround!;
        if (e.Ops.Count >= table.LogCap)
            return $"the ground has taken all the changes it can this match ({e.Ops.Count:N0}): nothing more can be dug or filled";
        var set = Constructs.PitPlans;
        var i = set.At(at);
        if (i < 0)
            return "aim inside a pit plan (the drill's Survey mode stakes one)";
        if (PitPlanSet.BenchStrip(in set.Plans[i], at, table.BenchStrip, table.BenchLayer, out var op) is { } why)
            return why;
        Span<float> volume = stackalloc float[(int)GroundKind.COUNT];
        var total = GroundHardness.Measure(e, in op, table, volume, 0, out _);
        if (total <= 0.01f)
            return "nothing left to cut in this strip";
        var ore = default(OreTake);
        var field = World.Map.Resources;
        var floor = PitPlan.HeightOf(op.At);
        var hasOre = field != null && field.OreCutBox(op.At, PitPlan.AtHeight(op.To, floor), op.Radius, PitPlan.HeightOf(op.To) - floor, out ore);
        var share = hasOre ? ore.Share : 0f;
        _benchHard[p.Id] = Math.Clamp(GroundHardness.Of(table, volume, e.Loose, share, op.At), 1, 1 + MaxSculptDebt); // (the next strip waits as long: hard rock, BenchHardness)
        var inv = SandboxInv.Of(p.Id);
        if (!inv.Infinite)
        {
            for (var k = 0; k < volume.Length; k++)
                if (volume[k] * (1 - share) > 0 && inv.Materials[MaterialOf((GroundKind)k)] >= CallOfSlop.SandboxInventory.MaxCount)
                    return $"you can't carry any more {DiggingTable.KindNames[k]} ({CallOfSlop.SandboxInventory.MaxCount})";
            if (hasOre && inv.Materials[ore.Material] >= CallOfSlop.SandboxInventory.MaxCount)
                return $"you can't carry any more {RecyclingTable.Current.NameOf(ore.Material)} ({CallOfSlop.SandboxInventory.MaxCount})";
        }
        if (Dig(op) == 0)
            return "the ground there can't be cut any finer";
        for (var k = 0; k < volume.Length; k++)
        {
            var whole = inv.AddBulk(MaterialOf((GroundKind)k), volume[k] * (1 - share) * table.Units[k]);
            SandboxHands.MaterialToNetwork(Constructs, p.Id, p.Eye, MaterialOf((GroundKind)k), whole, SandboxNow);
        }
        if (hasOre)
        {
            var whole = inv.AddBulk(ore.Material, ore.UnitsIn(total));
            field!.TakeOre(ore.Deposit, whole);
            SandboxHands.MaterialToNetwork(Constructs, p.Id, p.Eye, ore.Material, whole, SandboxNow);
        }
        return null;
    }

    // ---- Server: the measure and the list's sends

    /// <summary>
    /// Server, every Sandbox tick: one box of one plan measured (what is left over its design, and the ore in it), a plan's numbers set
    /// when its last box is done, and the list sent to everyone when it changed (at most twice a second).
    /// </summary>
    private void PitPlansTick(double now)
    {
        if (!IsServer)
            return;
        var set = Constructs.PitPlans;
        if (set.Count > 0 && DigGround is { } g)
            PitMeasureStep(set, g);
        if ((set.Version != _pitVersionSent || _pitNumbersDirty) && (now - _pitSentAt >= 0.5 || now < _pitSentAt))
        {
            _pitVersionSent = set.Version;
            _pitNumbersDirty = false;
            _pitSentAt = now;
            WritePitPlans(_w, set);
            Net.Broadcast(_w.Span, PacketReliability.ReliableOrdered);
        }
    }

    private void PitMeasureStep(PitPlanSet set, IDigGround g)
    {
        if (_pitPlanAt < 0 || _pitPlanAt >= set.Count || set.Plans[_pitPlanAt].Id != _pitPlanId)
        {
            _pitPlanAt = _pitPlanAt < 0 || _pitPlanAt >= set.Count ? 0 : _pitPlanAt; // (a removed plan: the one now in its place)
            _pitPlanId = set.Plans[_pitPlanAt].Id;
            _pitBoxN = 0;
        }
        ref var p = ref set.Plans[_pitPlanAt];
        if (_pitBoxN == 0)
        {
            _pitBoxN = Math.Max(1, PitPlanSet.Boxes(in p, _pitBoxes));
            (_pitBox, _pitSum, _pitOre, _pitOreMat) = (0, 0, 0, 0);
        }
        if (_pitBox < _pitBoxN && _pitBoxes[_pitBox].Kind == DigKind.BenchCut)
        {
            var table = DiggingTable.Current;
            ref readonly var box = ref _pitBoxes[_pitBox];
            Span<float> volume = stackalloc float[(int)GroundKind.COUNT];
            var total = g.Measure(in box, table.Ground, table.StoneDepth, volume);
            _pitSum += total;
            if (total > 0 && World.Map.Resources is { } field)
            {
                var floor = PitPlan.HeightOf(box.At);
                if (field.OreCutBox(box.At, PitPlan.AtHeight(box.To, floor), box.Radius, PitPlan.HeightOf(box.To) - floor, out var ore) && (_pitOreMat == 0 || _pitOreMat == ore.Material))
                    (_pitOreMat, _pitOre) = (ore.Material, _pitOre + ore.UnitsIn(total));
            }
        }
        if (++_pitBox < _pitBoxN)
            return;
        // The plan's numbers: sent when they move by a cubic metre or a unit.
        var first = p.Total <= 0 && p.Left <= 0;
        var changed = first || MathF.Abs(p.Left - _pitSum) >= 1 || MathF.Abs(p.OreLeft - _pitOre) >= 1 || p.OreMaterial != _pitOreMat;
        p.Total = MathF.Max(MathF.Max(p.Total, _pitSum), 0.001f);
        (p.Left, p.OreLeft, p.OreMaterial) = (_pitSum, _pitOre, _pitOreMat);
        _pitNumbersDirty |= changed;
        _pitPlanAt = (_pitPlanAt + 1) % set.Count;
        _pitPlanId = set.Plans[_pitPlanAt].Id;
        _pitBoxN = 0;
    }

    /// <summary><see cref="Msg.PitPlans"/>: u8 n, each <see cref="PitPlanSet.Write"/>.</summary>
    private static void WritePitPlans(PacketWriter w, PitPlanSet set)
    {
        w.Begin(Msg.PitPlans).U8((byte)set.Count);
        for (var k = 0; k < set.Count; k++)
            PitPlanSet.Write(w, in set.Plans[k]);
    }

    /// <summary>Server: a joiner gets the list.</summary>
    private void SendPitPlans(RakNetGUID to)
    {
        var set = Constructs.PitPlans;
        if (set.Count == 0)
            return;
        WritePitPlans(_w, set);
        Net.SendTo(to, _w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>Client: <see cref="Msg.PitPlans"/> (after the id): the list, whole.</summary>
    private void ReadPitPlans(ref PacketReader r)
    {
        if (!r.Has(1))
            return;
        int n = r.U8();
        var set = Constructs.PitPlans;
        if (n > PitPlanSet.Max)
        {
            Console.WriteLine($"[pitplan] REFUSED a list of {n} plans (at most {PitPlanSet.Max})");
            return;
        }
        var kept = 0;
        for (var k = 0; k < n; k++)
        {
            if (!PitPlanSet.Read(ref r, out var p))
            {
                Console.WriteLine($"[pitplan] REFUSED plan {k + 1} of {n}: it didn't read");
                break;
            }
            set.Plans[kept++] = p;
        }
        set.Count = kept;
        set.Version++;
    }

    // ---- World saves (the PITS section)

    /// <summary>The plans into a save's snapshot (copied: the writer runs off the tick).</summary>
    private void PitPlansToSnapshot(WorldSnapshot s)
    {
        var set = Constructs.PitPlans;
        if (s.PitPlans.Length < set.Count)
            s.PitPlans = new PitPlan[PitPlanSet.Max];
        Array.Copy(set.Plans, s.PitPlans, set.Count);
        s.PitPlanCount = set.Count;
        s.PitPlanNext = set.NextId;
    }

    /// <summary>A save's PITS section (u16 next id, u8 n, each <see cref="PitPlanSet.Save"/>).</summary>
    private void WorldReadPitPlans(SaveReader r)
    {
        var set = Constructs.PitPlans;
        set.Clear();
        var next = r.U16();
        int n = r.U8();
        for (var k = 0; k < n; k++)
        {
            if (!PitPlanSet.Load(r, out var p))
            {
                Console.WriteLine($"[worlds] REFUSED pit plan {k + 1} of {n}: it didn't read");
                continue;
            }
            if (set.Count < PitPlanSet.Max)
                set.Plans[set.Count++] = p;
        }
        set.NextId = next == 0 ? (ushort)1 : next;
        set.Version++;
    }
}
