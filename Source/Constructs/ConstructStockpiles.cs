using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>Which stockpile piece a part is (its file's <c>"stockpile"</c> block; StockpileParts.cs).</summary>
public enum StockpilePiece : byte { None, Pad, Head }

/// <summary>
/// The heap on a Stockpile Pad, worked out from what it holds (both peers, from the store on the wire): a pyramid at its slope that grows
/// from the pad's middle until it meets the pad's short sides, then a ridge along the long way. In the pad's part frame.
/// </summary>
public readonly struct StockpileHeap
{
    public readonly Vector3 Base; // the middle of the heap's foot (the fill box's floor)
    public readonly float Height; // its peak over the foot
    public readonly float Ridge; // the ridge's length along the long way (0 while it is still a pyramid)
    public readonly float Slope; // rise a metre of run (its sides)
    public readonly bool AlongX; // the long way is x (else z)

    public StockpileHeap(Vector3 foot, float height, float ridge, float slope, bool alongX) =>
        (Base, Height, Ridge, Slope, AlongX) = (foot, height, ridge, slope, alongX);

    /// <summary>The heap's height over its foot at a point on the pad (part frame: only its x and z are read), 0 off the heap.</summary>
    public float TopAt(Vector3 local)
    {
        var dx = MathF.Abs(local.X - Base.X);
        var dz = MathF.Abs(local.Z - Base.Z);
        var (along, across) = AlongX ? (dx, dz) : (dz, dx);
        var run = MathF.Max(MathF.Max(along - Ridge * 0.5f, 0), across);
        return MathF.Max(0, Height - Slope * run);
    }
}

public sealed partial class ConstructPartDef
{
    public StockpilePiece Stockpile; // a stockpile piece (ConstructStockpiles.cs): None for every other part
    public float PileSlope = 0.7f; // a Stockpile Pad: its heap's sides, rise a metre of run (35 degrees, loose ore's angle of repose)
    public Vector3 PilePour; // a Stacker Head: where what it drops leaves it (part frame)
}

public sealed partial class Construct
{
    public int StockpileCount; // its stockpile pieces (ConstructStockpiles.Count, with the routes' caches): the step skips a body with none
    public int[] StockpileParts = []; // ...their part indices, the first StockpileCount (the step, a head's pad search and a wheel's reclaim walk these, never every part)
}

public sealed partial class CStore
{
    public int PileSeen; // server: a Stockpile Pad's amount at its last step (its lamps light while it changes)
    public float PileQuiet; // server: seconds since it last changed
}

/// <summary>
/// Stockpiles (ore extraction kit, brief I, Sean 2026-12-01; design page "Hoppers, stockpiles, sorters"; docs/sandbox/constructs/
/// gathering-and-salvage.md "Stockpiles"): the store between a pit and its smelters. Both pieces are loose parts pressed at any size and
/// placeable in the Ship Designer as catalogue part pieces.
/// <list type="bullet">
/// <item>A <b>Stockpile Pad</b> is a bulk bin of one material, drawn as a heap (<see cref="StockpileHeap"/>) at its slope: a pyramid from its
/// middle, then a ridge along its long way. It holds its heap's volume at the material's units a cubic metre (<see cref="BulkBelts.UnitsPerM3"/>:
/// a 12 m pad 17,300 iron ore), so a pressed pad holds by its footprint. Anything that drops bulk on it fills it (a Stacker Head, a
/// scoop, a chute over it, a belt into its Chute in), a belt or chute from its Chute out (the reclaim feeder under its edge) takes from it,
/// and a turning bucket wheel whose rim reaches into its heap reclaims at the wheel's rate (ConstructCutters.Reclaim.cs).</item>
/// <item>A <b>Stacker Head</b> is the tip of a stacker's boom: a belt (or chute) brings bulk into its Chute in and it drops it from its nose
/// onto whatever is under it, a pad first, else a bin, else the ground as a heap, else as bundles. On a slewed, luffed boom (a sized Turret
/// Ring, a Box Boom on a hinge, a belt along it) it spreads one heap after another. A head over a full pad waits ("the pile under it is
/// full"); it never spills past it.</item>
/// </list>
/// The step is 10 Hz, server only, over bodies that have a piece (<see cref="Construct.StockpileCount"/>); nothing allocates. Nothing new
/// is on the wire: the heap is drawn from the pad's store, the lamps and the head's pulley from its Busy.
/// </summary>
public static class ConstructStockpiles
{
    public const int Every = 6; // ticks a step (10 Hz)
    private const int HeadLump = 100; // units: the least a head drops at once (one op or one bundle): a cubic metre of loose ground
    private const float QuietSeconds = 1.2f; // a pad's lamps stay lit this long after it last changed
    private const float PourReach = 12f; // how far under its nose a head finds a pad
    private static readonly string[] Kinds = ["pad", "head"];
    private static readonly List<Construct> _near = new(16);

    // ---- The file ----------------------------------------------------------------------------------------------------

    /// <summary>A part's <c>"stockpile"</c> block: which piece it is, a pad's slope (degrees), a head's pour point.</summary>
    public static void ParseDef(ConstructPartDef d, JsonElement? block, string file)
    {
        if (block is not { } b)
            return;
        if (b.ValueKind != JsonValueKind.Object || !b.TryGetProperty("kind", out var k) || k.ValueKind != JsonValueKind.String || Array.IndexOf(Kinds, k.GetString()) is var at && at < 0)
            throw new ConstructPartException($"{file}: \"stockpile\" is {{\"kind\": one of {string.Join(", ", Kinds)}}}");
        d.Stockpile = (StockpilePiece)(at + 1);
        if (!d.IsBin || d.IsVolumeStore)
            throw new ConstructPartException($"{file}: a stockpile piece is a bin (\"storage\": {{\"bulk\": ...}})");
        if (d.Stockpile == StockpilePiece.Pad)
        {
            var deg = b.TryGetProperty("slope", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetSingle() : 35f;
            if (deg is < 15 or > 60)
                throw new ConstructPartException($"{file}: a pad's \"slope\" is 15 to 60 degrees");
            d.PileSlope = MathF.Tan(deg * MathF.PI / 180f);
            if (d.FillMax.X - d.FillMin.X < 1 || d.FillMax.Z - d.FillMin.Z < 1)
                throw new ConstructPartException($"{file}: a pad's fill box is at least 1 m each way across (its heap's footprint; the heap stands on its floor, up to its slope)");
        }
        else
        {
            if (!b.TryGetProperty("pour", out var p) || p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 3)
                throw new ConstructPartException($"{file}: a Stacker Head's \"stockpile\" names its \"pour\" point [x, y, z]");
            d.PilePour = new Vector3(p[0].GetSingle(), p[1].GetSingle(), p[2].GetSingle());
        }
    }

    /// <summary>A pressed piece's numbers (Pressed.BuildLike): a head's pour point goes with its body; a pad's fill box is the bin's, stretched already.</summary>
    internal static void Size(ConstructPartDef d, ConstructPartDef like, Func<Vector3, Vector3> map)
    {
        if (like.Stockpile == StockpilePiece.Head)
            d.PilePour = map(like.PilePour);
    }

    // ---- The heap ----------------------------------------------------------------------------------------------------

    /// <summary>A pad's heap's room (m3): its fill box's footprint up to its slope.</summary>
    public static float Volume(ConstructPartDef d)
    {
        Shape(d, out var shortSide, out var longSide, out var peak, out _);
        return shortSide * shortSide * peak / 3f + (longSide - shortSide) * shortSide * peak * 0.5f;
    }

    private static void Shape(ConstructPartDef d, out float shortSide, out float longSide, out float peak, out bool alongX)
    {
        var w = d.FillMax.X - d.FillMin.X;
        var l = d.FillMax.Z - d.FillMin.Z;
        alongX = w >= l;
        (shortSide, longSide) = alongX ? (l, w) : (w, l);
        peak = shortSide * 0.5f * d.PileSlope; // (the fill box gives the footprint and the floor: the heap stands over the part's solid, as high as its slope takes it)
    }

    /// <summary>What a pad holds of <paramref name="material"/> full: its heap's room at the material's units a cubic metre.</summary>
    public static int CapacityFor(ConstructPartDef d, byte material) =>
        (int)Math.Clamp(Volume(d) * BulkBelts.UnitsPerM3(material), 1, ConstructStoreVolume.MaxBulk);

    /// <summary>
    /// A pad's capacity to a reader that names no material and has no store in hand (an empty pad's room, a hauler's bulk room): at ore's units
    /// a cubic metre, what pads hold most. A reader with the store uses ConstructStorage.Capacity(c, part, st), which counts what it holds.
    /// </summary>
    public static int Capacity(ConstructPartDef d) => (int)Math.Clamp(Volume(d) * OreUnitsPerM3, 1, ConstructStoreVolume.MaxBulk);

    private const float OreUnitsPerM3 = 100f; // (BulkBelts.UnitsPerM3 of an ore: Recycling.json looseUnitsPerM3)

    /// <summary>The heap of <paramref name="amount"/> units of <paramref name="material"/> on a pad (part frame).</summary>
    public static StockpileHeap Heap(ConstructPartDef d, int amount, byte material)
    {
        Shape(d, out var s, out var l, out var peak, out var alongX);
        var foot = new Vector3((d.FillMin.X + d.FillMax.X) * 0.5f, d.FillMin.Y, (d.FillMin.Z + d.FillMax.Z) * 0.5f);
        var slope = peak / MathF.Max(s * 0.5f, 1e-3f);
        if (amount <= 0 || material == 0)
            return new StockpileHeap(foot, 0, 0, slope, alongX);
        var v = amount / BulkBelts.UnitsPerM3(material);
        var cone = s * s * peak / 3f;
        if (v <= cone)
            return new StockpileHeap(foot, MathF.Min(peak, MathF.Cbrt(3f * slope * slope * v / 4f)), 0, slope, alongX); // (v = 4 h^3 / (3 k^2))
        var ridge = Math.Clamp((v - cone) / MathF.Max(s * peak * 0.5f, 1e-3f), 0, l - s);
        return new StockpileHeap(foot, peak, ridge, slope, alongX);
    }

    /// <summary>
    /// The heap's layers for drawing (part frame): <paramref name="layers"/> boxes from the foot up, each as wide as the heap at its middle
    /// height. False when the pad is empty.
    /// </summary>
    public static bool Layer(in StockpileHeap h, int layer, int layers, out Vector3 centre, out Vector3 half)
    {
        centre = half = Vector3.Zero;
        if (h.Height <= 0.01f)
            return false;
        var dy = h.Height / layers;
        var mid = dy * (layer + 0.5f);
        var across = MathF.Max(0.05f, (h.Height - mid) / MathF.Max(h.Slope, 1e-3f));
        var along = across + h.Ridge * 0.5f;
        centre = h.Base + new Vector3(0, mid, 0);
        half = h.AlongX ? new Vector3(along, dy * 0.5f, across) : new Vector3(across, dy * 0.5f, along);
        return true;
    }

    /// <summary>Is the world point <paramref name="world"/> inside pad <paramref name="part"/>'s heap on <paramref name="c"/> (with its store)?</summary>
    public static bool InHeap(Construct c, int part, CStore st, Vector3 world)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        c.WorldFrame(p.Seg, out var q, out var t);
        var local = Rot24.Apply(Rot24.Inverse(p.Rot), Vector3.Transform(world - t, Quaternion.Conjugate(q)) - p.Pos);
        var h = Heap(d, st.Amount, st.Material);
        var over = local.Y - h.Base.Y;
        return over >= -0.3f && over <= h.TopAt(local);
    }

    // ---- The step (server) -------------------------------------------------------------------------------------------

    /// <summary>Counts a body's stockpile pieces (with its routes' caches): a body with none costs the step nothing.</summary>
    public static void Count(Construct c)
    {
        var n = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.Stockpile != StockpilePiece.None)
                n++;
        if (c.StockpileParts.Length < n)
            c.StockpileParts = new int[n]; // (only at a rebuild that adds pieces)
        n = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.Stockpile != StockpilePiece.None)
                c.StockpileParts[n++] = i;
        c.StockpileCount = n;
    }

    public static void Step(ConstructWorld world, IWorldQuery query)
    {
        if (++world.PileTicks < Every)
            return;
        world.PileTicks = 0;
        const float dt = Every / (float)World.TickRate;
        var bodies = world.Bodies;
        for (var ci = 0; ci < bodies.Count; ci++)
        {
            var c = bodies[ci];
            if (c.StockpileCount == 0)
                continue;
            for (var k = 0; k < c.StockpileCount; k++)
            {
                var i = c.StockpileParts[k];
                if (i >= c.PartCount)
                    continue;
                ref var p = ref c.Parts[i];
                if (p.D.Stockpile == StockpilePiece.None || world.StoreOf(c, i) is not { } st)
                    continue;
                if (p.D.Stockpile == StockpilePiece.Pad)
                {
                    // Its lamps light while it fills or is reclaimed.
                    if (st.Amount != st.PileSeen)
                        (st.PileSeen, st.PileQuiet) = (st.Amount, 0);
                    else
                        st.PileQuiet += dt;
                    ConstructGatherer.SetBusy(world, st, st.PileQuiet < QuietSeconds && !p.Broken);
                    continue;
                }
                var poured = !p.Broken && st.Amount > 0 && Drop(world, query, c, i, st);
                ConstructGatherer.SetBusy(world, st, poured);
            }
        }
    }

    /// <summary>A Stacker Head drops what it holds from its nose: onto a pad under it (waiting while that pad is full), else as a tipped scoop pours.</summary>
    private static bool Drop(ConstructWorld world, IWorldQuery query, Construct c, int part, CStore st)
    {
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        var from = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, p.D.PilePour), q);
        var gravity = ConstructGravity.GravityFor(c, from);
        var pull = gravity.Length();
        var down = pull > 0.01f ? gravity / pull : -GravityFrames.UpAt(from);
        var load = Math.Min(st.Amount, Math.Max(HeadLump, ConstructRoutes.ChuteLoad));
        if (PadUnder(world, c, part, from, down, out var pb, out var pp))
        {
            var room = CapacityFor(pb!.DefOf(pp), st.Material);
            var put = world.Deposit(pb, pp, load, st.Material);
            if (put > 0)
            {
                world.Withdraw(c, part, put);
                ConstructScoops.Mark(world, st, ConstructScoops.PourInto);
                return true;
            }
            ConstructScoops.Mark(world, st, world.StoreOf(pb, pp) is { Amount: > 0 } ps && (ps.Material != st.Material || ps.Amount >= room) ? PileFull : (byte)0);
            return false; // (the pile under it is full, or another material: the head waits, and so does the belt behind it)
        }
        if (st.Amount < HeadLump && st.Amount < ConstructStorage.Capacity(c, part, st) / 2)
            return false; // (it waits for a lump)
        var before = st.Amount;
        var pour = (float)load;
        ConstructScoops.Into(world, query, c, part, ref pour, load, load, true, st, from, down, load);
        return st.Amount < before;
    }

    /// <summary>The stockpile pad straight under a head's nose (any body, its own too), within reach.</summary>
    private static bool PadUnder(ConstructWorld world, Construct c, int self, Vector3 from, Vector3 down, out Construct? body, out int part)
    {
        body = null;
        part = -1;
        var near = world.Near(from + down * (PourReach * 0.5f), PourReach * 0.5f + 1, _near);
        var best = PourReach;
        for (var k = 0; k < near.Count; k++)
        {
            var b = near[k];
            if (b.StockpileCount == 0)
                continue;
            for (var j = 0; j < b.StockpileCount; j++)
            {
                var i = b.StockpileParts[j];
                if (i >= b.PartCount)
                    continue;
                ref var bp = ref b.Parts[i];
                if (bp.D.Stockpile != StockpilePiece.Pad || bp.Broken || b == c && i == self)
                    continue;
                b.WorldFrame(bp.Seg, out var q, out var t);
                var iq = Quaternion.Conjugate(q);
                var lo = Vector3.Min(Rot24.Apply(bp.Rot, bp.D.FillMin), Rot24.Apply(bp.Rot, bp.D.FillMax)) + bp.Pos;
                var hi = Vector3.Max(Rot24.Apply(bp.Rot, bp.D.FillMin), Rot24.Apply(bp.Rot, bp.D.FillMax)) + bp.Pos;
                if (Geometry.RayAabb(lo - new Vector3(0, 0.6f, 0), hi, Vector3.Transform(from - t, iq), Vector3.Transform(down, iq), best) is { } e && e <= best)
                    (best, body, part) = (e, b, i);
            }
        }
        return body != null;
    }

    /// <summary>A Stacker Head's pour state "the pile under it is full" (in the store's Blocked byte, past the scoops' own).</summary>
    public const byte PileFull = 40;

    // ---- The look line -----------------------------------------------------------------------------------------------

    /// <summary>"Stockpile Pad: 4,120/10,400 iron ore (a 3.1 m heap) - reclaim by its Chute out or a bucket wheel".</summary>
    public static string Look(Construct c, int part, ConstructPartDef d, CStore st, string? action)
    {
        var tbl = RecyclingTable.Current;
        if (d.Stockpile == StockpilePiece.Pad)
        {
            var mat = st.Amount > 0 ? st.Material : tbl.IdOf("iron ore");
            var full = CapacityFor(d, mat);
            var h = Heap(d, st.Amount, st.Material);
            var fill = st.Amount > 0 ? $"{st.Amount:N0}/{full:N0} {tbl.NameOf(st.Material)} (a {h.Height:0.0} m heap{(h.Ridge > 0.1f ? $", {h.Ridge:0} m of ridge" : "")})" : $"empty, holds {full:N0} ore ({Volume(d):0} m3)";
            return SandboxKeys.Line(d.Name, SandboxKeys.Join(fill, st.Busy ? "stacking or reclaiming" : null), st.Amount >= full ? "full: reclaim it by its Chute out or a bucket wheel" : null, action);
        }
        var held = st.Amount > 0 ? $"{st.Amount}/{ConstructStorage.Capacity(c, part, st)} {tbl.NameOf(st.Material)}" : "empty";
        var state = st.Blocked switch
        {
            ConstructScoops.PourInto => "stacking",
            ConstructScoops.PourGround => "dropping a heap",
            ConstructScoops.PourBundles => "spilling",
            _ => null,
        };
        return SandboxKeys.Line(d.Name, SandboxKeys.Join(held, state), st.Blocked == PileFull ? "the pile under it is full: slew or luff it on" : null, action);
    }
}

public sealed partial class ConstructWorld
{
    public int PileTicks; // server: ticks towards the next stockpile step
}
