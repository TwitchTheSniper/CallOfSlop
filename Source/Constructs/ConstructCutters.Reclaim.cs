using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A bucket wheel reclaiming a stockpile (ore extraction kit, brief I; design page: "reclaimed by a bucket wheel: the same pieces"): a turning
/// wheel whose rim reaches into a Stockpile Pad's heap (ConstructStockpiles.cs) takes from the pile at its own rate, in place of the ground,
/// into its bin and on as it hands what it cuts (a Ring Chute, a belt). Loose ore slumps into the buckets, so it needs no slew or crowd: a
/// running wheel in the heap fills. Reclaiming lays no bench cut and the pile doesn't hold the wheel back. Server only, nothing allocates.
/// </summary>
public static partial class ConstructCutters
{
    private const float ReachPad = 40f; // how far round a wheel's centre a pad's body is looked for (m), past its own radius
    private static readonly List<Construct> _pileNear = new(16);

    /// <summary>Is the wheel's rim in a heap, and if so take its tick's worth from that pile. True: it reclaimed (or is in a heap and waits on its bin).</summary>
    private static bool Reclaim(ConstructWorld world, Construct c, ref CCutter s, CutterDef cd, CStore st, Vector3 centre, Vector3 axis, float dt)
    {
        var near = world.Near(centre, cd.Half + ReachPad, _pileNear);
        var any = false;
        for (var k = 0; k < near.Count; k++)
            any |= near[k].StockpileCount > 0;
        if (!any)
            return false;
        // The rim's lower half, at 8 points: the first point inside some pad's heap names the pile.
        var up = GravityFrames.UpAt(centre);
        var down = up - axis * Vector3.Dot(up, axis);
        if (down.LengthSquared() < 0.01f)
            return false;
        var u1 = -Vector3.Normalize(down);
        var u2 = Vector3.Cross(axis, u1);
        Construct? pile = null;
        var pad = -1;
        CStore? ps = null;
        for (var i = 0; i < 8 && pile == null; i++)
        {
            var a = MathF.PI * (i + 0.5f) / 8 - MathF.PI / 2; // (-90 to 90 degrees about the bottom of the rim)
            var pt = centre + cd.Half * (MathF.Cos(a) * u1 + MathF.Sin(a) * u2);
            for (var k = 0; k < near.Count && pile == null; k++)
            {
                var b = near[k];
                if (b.StockpileCount == 0)
                    continue;
                for (var e = 0; e < b.StockpileCount; e++)
                    if (b.StockpileParts[e] is var j && j < b.PartCount && b.Parts[j].D.Stockpile == StockpilePiece.Pad && !b.Parts[j].Broken && world.StoreOf(b, j) is { Amount: > 0 } bs && ConstructStockpiles.InHeap(b, j, bs, pt))
                    {
                        (pile, pad, ps) = (b, j, bs);
                        break;
                    }
            }
        }
        if (pile == null)
            return false;
        // Its buckets' rate, loose bulk at the wheel's dirt rate (by its arcs' share), while what it owes has room to go.
        if (s.Owed < ConstructStorage.Capacity(c, s.Part) * RecyclingTable.Current.BinShare(ps!.Material) * 0.5f && (st.Amount == 0 || st.Material == ps!.Material) && (s.Owed < 0.5f || s.OwedMat == ps!.Material))
        {
            var m3 = cd.Rate / cd.Share * MathF.Min(1, s.Share) * dt;
            s.Reclaimed += m3 * BulkBelts.UnitsPerM3(ps!.Material);
            var whole = Math.Min((int)s.Reclaimed, ps.Amount);
            if (whole > 0)
            {
                var mat = ps.Material;
                var took = world.Withdraw(pile, pad, whole);
                s.Reclaimed -= whole;
                if (took > 0)
                {
                    s.OwedMat = mat;
                    s.Owed += took;
                    CutOre += took;
                    Pay(world, c, ref s, st);
                }
            }
        }
        return true;
    }
}
