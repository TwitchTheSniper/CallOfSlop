using System.Numerics;
using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>
/// The ground drill on the server (docs/sandbox/TERRAIN-DIGGING.md, "Sculpting"): a client asks for one scoop or one fill at a
/// point (<see cref="CActKind.Sculpt"/>, at most one a repeat time) and the server checks the tool, the reach and the rules,
/// measures it (<see cref="TerrainEdits.Measure"/>), applies it through <see cref="Dig"/> (so it is logged, sent and wakes
/// what rests nearby) and adds or takes the carried material. A refusal goes back as a notice. Nothing allocates unless it refuses.
/// </summary>
public sealed partial class Game
{
    /// <summary>How many actions may arrive bunched up in a row (a client keeps the repeat time, the network may not).</summary>
    public const int SculptBurst = 3;

    /// <summary>The ground drill's HUD line (what is carried, what RMB places, the keys). The tool's frame sets it.</summary>
    public string SandboxSculptHint = "";

    private readonly float[] _sculptTokens = new float[256];
    private readonly double[] _sculptAt = new double[256];

    /// <summary>Client (or the host itself): dig or fill at a point. The server checks everything again.</summary>
    public void SandboxSculpt(DigKind kind, Vector3 at) => SandboxSculpt(kind, at, at);

    /// <summary>The same with a far end: a grade (Flatten: the same point; Fill slope: the ramp's other end). Protocol 215.</summary>
    public void SandboxSculpt(DigKind kind, Vector3 at, Vector3 to) => SandboxSculpt(kind, at, to, 0);

    /// <summary>The same with a radius: a bore (Creative only; protocol 560), its radius in centimetres after its far end.</summary>
    public void SandboxSculpt(DigKind kind, Vector3 at, Vector3 to, float radius)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Sculpt).U8((byte)kind).Vec(at);
        if (GroundShape.ActHasTo(kind))
            w.Vec(to);
        if (GroundShape.IsBore(kind))
            w.U16((ushort)Math.Clamp(MathF.Round(radius * 100f), 0, ushort.MaxValue));
        SandboxSendBuilt(w);
    }

    /// <summary>Why the ground can't be dug on this map in this game (null: it can): the same line on the client's HUD and the server.</summary>
    private string? SculptRefusal() =>
        World.Map.Terrain == null && World.Map.Planetoid == null ? "there is no ground to dig on this map"
        : !DestructionEnabled ? "the ground can't be changed: Destruction is off in the lobby"
        : null;

    /// <summary>A player's scoop (m): the table's, times their drill bit (tool upgrades, ConstructEditsUpgrades.cs). Both sides.</summary>
    public float SculptRadius(DiggingTable table, byte player, bool creative) => table.ScoopRadius * SandboxHands.StatOf(player, ToolStat.DrillBit, creative);

    /// <summary>A player's seconds between scoops: the table's, over their drill motor. Both sides.</summary>
    public float SculptRepeat(DiggingTable table, byte player, bool creative) => table.RepeatSeconds / MathF.Max(0.1f, SandboxHands.StatOf(player, ToolStat.DrillMotor, creative));

    private string? SandboxSculptAct(Player p, ref PacketReader r, Vector3 eye, double now)
    {
        if (!r.Has(1))
            return null;
        var kind = (DigKind)r.U8();
        if ((byte)kind >= PlanAdd)
            return SandboxPitPlanAct(p, (byte)kind, ref r, eye, now); // (the Survey and Bench modes: GameSandboxPitPlans.cs, protocol 553; a remove or a guard is 2 bytes)
        if (!r.Has(12))
            return null;
        var at = r.Vec();
        var to = at;
        if (GroundShape.ActHasTo(kind))
        {
            if (!r.Has(DigOp.ToBytes))
                return null;
            to = r.Vec();
        }
        var boreRadius = 0f;
        if (GroundShape.IsBore(kind))
        {
            if (!r.Has(2))
                return null;
            boreRadius = r.U16() / 100f;
        }
        ref var h = ref SandboxHands.Hand(p.Id);
        if (h.Seated)
            return "get out of the seat first";
        if (h.Tool != ConstructTool.GroundDrill)
            return "take out the ground drill (the tool wheel) to dig";
        if (kind != DigKind.Scoop && !GroundShape.Adds(kind) && !GroundShape.IsBore(kind) || !float.IsFinite(at.X + at.Y + at.Z + to.X + to.Y + to.Z))
            return null;
        if (SculptRefusal() is { } off)
            return off;
        if (GroundShape.IsBore(kind) && !SandboxInfiniteParts)
            return "the Bore mode is for Creative worlds";
        var table = DiggingTable.Current;
        var bore = GroundShape.IsBore(kind);
        if ((bore ? Vector3.Distance(at, eye) - GroundBore.MaxLength : SegmentDistance(at, to, eye)) > table.Reach * ShellFrames.ScaleOf(p) + 0.75f) // (a robot shell's frame reaches as far as its size; a Creative bore starts within a bore's length of reach, so a shaft goes on from where the last ended)
            return "too far away";
        if (Vector3.Distance(at, to) > GroundShape.MaxLength)
            return $"too long: a slope is at most {GroundShape.MaxLength:0} m";
        // The rate: a bucket, so a bunch of packets a client spaced out still get through, and one that asks faster gets nothing.
        var tokens = MathF.Min(_sculptTokens[p.Id] + (float)((now - _sculptAt[p.Id]) / SculptRepeat(table, p.Id, SandboxHands.InfiniteParts)), SculptBurst);
        _sculptAt[p.Id] = now;
        if (tokens < 1)
        {
            _sculptTokens[p.Id] = tokens;
            return null;
        }
        _sculptTokens[p.Id] = tokens - 1;
        var e = DigGround!;
        var inv = SandboxInv.Of(p.Id);
        if (kind == DigKind.Scoop && ShellDrillBored(p, at))
        {
            ShellDrillTap(p, at, now); // (a drill arm's hole is as deep as a Drill Module's: below it, the arm only taps the ore, GameShellHopper.cs)
            return null;
        }
        if (GroundShape.IsBore(kind))
            return SculptBore(p, table, inv, new DigOp(kind, at, boreRadius, To: to).Quantised);
        if (GroundShape.IsShape(kind))
            return SculptShape(table, e, inv, new DigOp(kind, at, GroundShape.IsGrade(kind) ? table.ShapeRadius : table.CleanRadius, To: to).Quantised);
        var op = new DigOp(kind, at, SculptRadius(table, p.Id, SandboxHands.InfiniteParts)).Quantised;
        var asked = op;
        if (kind == DigKind.Scoop && !Constructs.PitPlans.KeepBall(ref op))
            return "the pit plan's wall: cut by it with the Bench mode (or guard it off in Survey mode)"; // (a guarded plan's walls and floor stop the dig: PitPlans.cs)
        Span<float> volume = stackalloc float[(int)GroundKind.COUNT];
        var total = GroundHardness.Measure(e, in op, table, volume, 0, out _);
        if (total <= 0 && op != asked)
            return "down to the pit plan's floor here (guard it off in Survey mode to dig on)";
        return kind == DigKind.Scoop ? SculptDig(p, table, inv, in op, total, volume) : SculptFill(table, e, inv, in op, total, volume);
    }

    /// <summary>The most extra repeats one scoop's hardness may cost (a scoop in the hardest layer of stone: 3 x 2 = 6 repeats).</summary>
    public const float MaxSculptDebt = 8;

    /// <summary>
    /// Both sides: how hard a ground drill scoop of <paramref name="radius"/> at <paramref name="at"/> is against dirt (hard rock,
    /// GroundHardness.cs). The server charges a scoop this many repeats; the client waits as long before its next, so none is refused.
    /// </summary>
    public float SculptHardness(Vector3 at, float radius)
    {
        if (DigGround is not { } e)
            return 1;
        var table = DiggingTable.Current;
        var op = new DigOp(DigKind.Scoop, at, radius).Quantised;
        Span<float> volume = stackalloc float[(int)GroundKind.COUNT];
        if (GroundHardness.Measure(e, in op, table, volume, 0, out var hard) <= 0)
            return 1;
        return World.Map.Resources is { } field && field.OreCut(op.At, op.Radius, out var ore) ? GroundHardness.Of(table, volume, e.Loose, ore.Share, op.At) : hard;
    }

    private string? SculptDig(Player p, DiggingTable table, CallOfSlop.SandboxInventory inv, in DigOp op, float total, ReadOnlySpan<float> volume)
    {
        if (total <= 0)
            return "nothing to dig there";
        // An ore body in the scoop (ResourceBodies.cs): its share is ore at its grade, the rest the ground's own material.
        var ore = default(OreTake);
        var field = World.Map.Resources;
        var hasOre = field != null && (GroundShape.IsBore(op.Kind) ? field.OreCutBore(op.At, op.To, op.Radius, out ore) : field.OreCut(op.At, op.Radius, out ore));
        var share = hasOre ? ore.Share : 0f;
        if (!inv.Infinite)
        {
            for (var k = 0; k < volume.Length; k++)
                if (volume[k] * (1 - share) > 0 && inv.Materials[MaterialOf((GroundKind)k)] >= CallOfSlop.SandboxInventory.MaxCount)
                    return $"you can't carry any more {DiggingTable.KindNames[k]} ({CallOfSlop.SandboxInventory.MaxCount})";
            if (hasOre && inv.Materials[ore.Material] >= CallOfSlop.SandboxInventory.MaxCount)
                return $"you can't carry any more {RecyclingTable.Current.NameOf(ore.Material)} ({CallOfSlop.SandboxInventory.MaxCount})";
        }
        var hard = GroundHardness.Of(table, volume, DigGround!.Loose, share, op.At); // (the Measure just before filled Loose: hard rock, GroundHardness.cs)
        if (Dig(op) == 0)
            return "the ground there can't be cut any finer";
        _sculptTokens[p.Id] -= MathF.Min(MathF.Max(hard - 1, 0), MaxSculptDebt); // (harder ground: the next scoop waits longer; the client paces itself by the same rule, SculptHardness)
        if (p.InShell && !hasOre)
            ShellDrillTap(p, op.At, SandboxNow); // (a shell's drill arm: the deposit under the accepted scoop into its ore hopper, GameShellHopper.cs; in a body the ore comes out by volume below, once)
        for (var k = 0; k < volume.Length; k++)
        {
            var whole = inv.AddBulk(MaterialOf((GroundKind)k), volume[k] * (1 - share) * table.Units[k]);
            SandboxHands.MaterialToNetwork(Constructs, p.Id, p.Eye, MaterialOf((GroundKind)k), whole, SandboxNow); // (a beacon in range: on to its bins, GameSandboxBeacon.cs)
        }
        if (hasOre)
        {
            var whole = inv.AddBulk(ore.Material, ore.UnitsIn(total));
            field!.TakeOre(ore.Deposit, whole);
            SandboxHands.MaterialToNetwork(Constructs, p.Id, p.Eye, ore.Material, whole, SandboxNow);
        }
        return null;
    }

    /// <summary>The Bore mode (Creative only, to try <see cref="DigKind.Bore"/> by hand): measured and carried off as a scoop is, ore included.</summary>
    private string? SculptBore(Player p, DiggingTable table, CallOfSlop.SandboxInventory inv, in DigOp op)
    {
        if (!GroundBore.Fits(in op))
            return $"a bore is {GroundBore.MinRadius:0.##} to {GroundBore.MaxRadius:0} m round and at most {GroundBore.MaxLength:0} m long";
        Span<float> volume = stackalloc float[(int)GroundKind.COUNT];
        var total = GroundHardness.Measure(DigGround!, in op, table, volume, 0, out _); // (fills Loose for SculptDig's hardness)
        return SculptDig(p, table, inv, in op, total, volume);
    }

    private string? SculptFill(DiggingTable table, IDigGround e, CallOfSlop.SandboxInventory inv, in DigOp op, float total, ReadOnlySpan<float> volume)
    {
        var kind = (GroundKind)(op.Kind - DigKind.FillDirt);
        var name = DiggingTable.KindNames[(int)kind];
        if (total <= 0)
            return "nothing to fill there";
        if (e.AboveBuilt(op.At) + op.Radius > table.MaxAboveSurface) // (straight up: on a planetoid, away from its centre)
            return $"too high: ground goes at most {table.MaxAboveSurface:0} m over the surface";
        var cost = volume[(int)kind] * table.Units[(int)kind];
        var id = MaterialOf(kind);
        if (!inv.Infinite && inv.BulkOf(id) < cost)
            return $"not enough {name}: that takes {MathF.Ceiling(cost):0}, you carry {inv.Materials[id]}";
        if (FillBuries(e, in op) is { } why)
            return why;
        if (Dig(op) == 0)
            return "the ground there can't take any more";
        if (!inv.Infinite)
            inv.PayBulk(id, cost);
        return null;
    }

    /// <summary>
    /// Flatten, Fill slope and Clean holes (<see cref="GroundShape"/>): what is cut away is carried off as digging would, what is filled
    /// in is paid in the picked material (what the same op cuts counts towards it, so levelling a bump into a dip pays for itself).
    /// Nothing to change is no refusal on a sweep (Flatten and Clean holes go over ground already done).
    /// </summary>
    private string? SculptShape(DiggingTable table, IDigGround e, CallOfSlop.SandboxInventory inv, in DigOp op)
    {
        Span<float> cut = stackalloc float[(int)GroundKind.COUNT];
        var cutTotal = e.MeasureShape(in op, table.Ground, table.StoneDepth, cut, out var fill);
        var kind = GroundShape.GroundOf(op.Kind);
        var name = DiggingTable.KindNames[(int)kind];
        var ramp = op.At != op.To;
        if (cutTotal <= 0 && fill <= 0)
            return ramp ? "the ground there is that shape already" : null;
        if (fill > 0 && (MathF.Max(e.AboveBuilt(op.At), ramp ? e.AboveBuilt(op.To) : float.MinValue) > table.MaxAboveSurface))
            return $"too high: ground goes at most {table.MaxAboveSurface:0} m over the surface";
        var id = MaterialOf(kind);
        var cost = fill * table.Units[(int)kind];
        if (!inv.Infinite)
        {
            for (var k = 0; k < cut.Length; k++)
                if (cut[k] > 0 && k != (int)kind && inv.Materials[MaterialOf((GroundKind)k)] >= CallOfSlop.SandboxInventory.MaxCount)
                    return $"you can't carry any more {DiggingTable.KindNames[k]} ({CallOfSlop.SandboxInventory.MaxCount})";
            var have = inv.BulkOf(id) + cut[(int)kind] * table.Units[(int)kind];
            if (have < cost)
                return $"not enough {name}: that takes {MathF.Ceiling(cost):0}, you carry {inv.Materials[id]}";
        }
        if (fill > 0 && FillBuries(e, in op) is { } why)
            return why;
        if (Dig(op) == 0)
            return ramp ? "the ground there can't take that slope" : null;
        if (inv.Infinite)
            return null;
        for (var k = 0; k < cut.Length; k++)
            if (cut[k] > 0)
                inv.AddBulk(MaterialOf((GroundKind)k), cut[k] * table.Units[k]);
        if (cost > 0)
            inv.PayBulk(id, MathF.Min(cost, inv.BulkOf(id)));
        return null;
    }

    /// <summary>The carried material of a kind of ground.</summary>
    public static byte MaterialOf(GroundKind k) => RecyclingTable.Current.IdOf(DiggingTable.KindNames[(int)k]);

    /// <summary>Who a fill would bury, as a refusal (null: nobody). Players (bots too) and every body's parts, column by column.</summary>
    internal string? FillBuries(IDigGround e, in DigOp op)
    {
        var r = World.PlayerRadius;
        foreach (var p in Players.Values)
        {
            if (!p.Alive)
                continue;
            var head = p.Position + GravityFrames.UpAt(p.Position) * World.HeightOf(p.Sim.Stance); // ("up" is the gravity's: a planetoid's anywhere)
            var min = Vector3.Min(p.Position, head) - new Vector3(r);
            var max = Vector3.Max(p.Position, head) + new Vector3(r);
            if (e.FillTouches(in op, min, max))
                return p.Id == LocalId || Players.Count == 1 ? "that would bury a player" : $"that would bury {p.Name}";
        }
        foreach (var c in Constructs.Bodies)
        {
            c.WorldBounds(out var bmin, out var bmax);
            var reach = 2 * op.Radius; // (the gap a fill closes under it reaches down another radius, whichever way down is)
            if (bmin.X > op.At.X + reach || bmax.X < op.At.X - reach || bmin.Z > op.At.Z + reach || bmax.Z < op.At.Z - reach || bmin.Y > op.At.Y + reach || bmax.Y < op.At.Y - reach)
                continue;
            for (var i = 0; i < c.PartCount; i++)
            {
                c.ShapeBounds(i, out var lo, out var hi);
                var min = new Vector3(float.MaxValue);
                var max = new Vector3(float.MinValue);
                for (var k = 0; k < 8; k++)
                {
                    var w = c.ToWorld(new Vector3((k & 1) == 0 ? lo.X : hi.X, (k & 2) == 0 ? lo.Y : hi.Y, (k & 4) == 0 ? lo.Z : hi.Z));
                    min = Vector3.Min(min, w);
                    max = Vector3.Max(max, w);
                }
                if (e.FillTouches(in op, min, max))
                    return "a construct is in the way";
            }
        }
        return null;
    }
}
