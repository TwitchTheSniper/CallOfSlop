namespace CallOfSlop;

/// <summary>One tidy move on a pad: the top piece of one stack onto another stack of its kind, or into a new column nearer the fill corner.</summary>
public struct RackTidy
{
    public int FromSlab, FromLane; // the stack whose top piece moves
    public int ToSlab, ToLane; // the stack it goes onto (ToSlab -1: a new column at X0, Z0)
    public int X0, Z0, Wid; // a new column's place and width, mm from the hold's -x side and -z end
}

/// <summary>
/// Tidying a pad (Sean, 2026-12-01: "idle arms ... should be allowed to move pieces around storage pads to better utilize the space
/// available"). A pad fills as pieces come and go: takes leave a kind spread over several part-empty columns, a column grown a stack at a
/// time keeps its width when its stacks run low, and an emptied column leaves a hole other columns stand round. One move at a time, each
/// the top piece of one stack, a station's idle rover carries (ConstructStationTidy.cs):
/// <list type="number">
/// <item>Merge: a kind's last stack (its last column's last stack with pieces) goes onto its earlier stacks with room, when they have
/// room for all of it, so that stack empties: a column's trailing stacks go (it narrows), and an emptied column frees its floor.</item>
/// <item>Close up (Pad Tile pads only): a kind's last column, one stack wide once merged, moves to the first free spot nearer the pad's
/// fill corner (<see cref="Spot"/>, as a new column would go) when that is at least <see cref="TidyGainMm"/> nearer, so the free floor
/// gathers at the pad's far side. A stack of several moves a piece at a time: the first opens the new column, the merge takes the rest.</item>
/// </list>
/// Pieces only ever move to an earlier place in the pad's order (an earlier column, or an earlier stack of one), so a pad settles and a
/// rover never moves pieces back and forth. Both peers work the same move out from the same store (the client hides the piece a rover
/// carries), so nothing more goes on the wire. Allocates nothing.
/// </summary>
public static partial class ConstructRackPack
{
    public const int TidyGainMm = 100; // how much nearer the fill corner a column's new spot must be (along, else across) to be worth a trip

    /// <summary>The next tidy move for kind <paramref name="d"/> on rack <paramref name="rd"/>'s store: false when that kind is tidy.</summary>
    public static bool TidyMove(ConstructPartDef rd, CStore st, ConstructPartDef d, out RackTidy m)
    {
        m = default;
        m.ToSlab = -1;
        if (st.SlabN == 0 || st.Slabs == null || st.SlabLanes == null || st.SlabSum != st.ItemCount)
            return false; // (not packed as the kinds say: Ensure packs it first)
        var def = (ushort)d.Id;
        int fs = -1, fl = -1;
        for (var s = st.SlabN - 1; s >= 0 && fs < 0; s--)
        {
            if (st.Slabs[s].Def != def)
                continue;
            for (var l = st.Slabs[s].Lanes - 1; l >= 0; l--)
                if (st.SlabLanes[s * MaxLanes + l] > 0)
                {
                    (fs, fl) = (s, l);
                    break;
                }
        }
        if (fs < 0)
            return false;
        int have = st.SlabLanes[fs * MaxLanes + fl];
        // 1. Merge: the earlier stacks of its kind have room for the whole last stack.
        int room = 0, ts = -1, tl = -1;
        for (var s = 0; s <= fs; s++)
        {
            ref readonly var sl = ref st.Slabs[s];
            if (sl.Def != def)
                continue;
            var lim = s == fs ? fl : sl.Lanes;
            var low = -1;
            for (var l = 0; l < lim; l++)
            {
                int n = st.SlabLanes[s * MaxLanes + l];
                if (n >= sl.Layers)
                    continue;
                room += sl.Layers - n;
                if (low < 0 || n < st.SlabLanes[s * MaxLanes + low])
                    low = l;
            }
            if (ts < 0 && low >= 0)
                (ts, tl) = (s, low); // (the first column with room, its lowest stack: where Place puts the kind's next piece)
        }
        if (ts >= 0 && room >= have)
        {
            (m.FromSlab, m.FromLane, m.ToSlab, m.ToLane) = (fs, fl, ts, tl);
            return true;
        }
        // 2. Close up: the last column, one stack, to a free spot nearer the fill corner.
        ref readonly var col = ref st.Slabs[fs];
        if (!TilePad(rd) || col.WidMm == 0 || st.SlabN > MaxRelay * 4)
            return false;
        for (var l = 0; l < fl; l++)
            if (st.SlabLanes[fs * MaxLanes + l] > 0)
                return false; // (several stacks the merge can't fold: it stays)
        Hold(rd, out var lo, out var hi);
        int holdW = (int)((hi.X - lo.X) * 1000 + 0.5f), holdL = (int)((hi.Z - lo.Z) * 1000 + 0.5f);
        var pw = (int)MathF.Ceiling((Hi(rd, d).X - Lo(rd, d).X) * 1000 - 0.01f);
        var feet = _feet ??= new Foot[MaxSlabs + 1];
        var nf = 0;
        for (var s = 0; s < st.SlabN; s++)
        {
            if (s == fs && have <= 1)
                continue; // (its one piece leaves it: its floor is free)
            ref readonly var sl = ref st.Slabs[s];
            feet[nf++] = new Foot { X0 = sl.X0Mm, Z0 = sl.Z0Mm, W = Math.Max(1, (int)sl.WidMm), L = sl.LenMm };
        }
        if (!Spot(feet.AsSpan(0, nf), holdW, holdL, pw, 1, col.LenMm, out var x0, out var z0, out _, out var wid))
            return false;
        if (!(z0 + TidyGainMm <= col.Z0Mm || z0 <= col.Z0Mm && x0 + TidyGainMm <= col.X0Mm))
            return false;
        (m.FromSlab, m.FromLane, m.X0, m.Z0, m.Wid) = (fs, fl, x0, z0, wid);
        return true;
    }

    /// <summary>Makes kind <paramref name="d"/>'s next tidy move (<see cref="TidyMove"/>) in the store; false when there is none. The caller marks the store changed.</summary>
    public static bool Tidy(ConstructPartDef rd, CStore st, ConstructPartDef d)
    {
        if (!TidyMove(rd, st, d, out var m))
            return false;
        var fs = m.FromSlab;
        if (m.ToSlab >= 0)
            st.SlabLanes![m.ToSlab * MaxLanes + m.ToLane]++;
        else
        {
            if (st.SlabN >= MaxSlabs)
                return false;
            ref readonly var src = ref st.Slabs![fs];
            var made = new RackSlab { Def = src.Def, X0Mm = (ushort)m.X0, Z0Mm = (ushort)m.Z0, WidMm = (ushort)m.Wid, LenMm = src.LenMm, Lanes = 1, Layers = src.Layers };
            var i = 0;
            while (i < st.SlabN && (st.Slabs[i].Z0Mm < m.Z0 || st.Slabs[i].Z0Mm == m.Z0 && st.Slabs[i].X0Mm < m.X0))
                i++;
            Array.Copy(st.Slabs, i, st.Slabs, i + 1, st.SlabN - i);
            Array.Copy(st.SlabLanes!, i * MaxLanes, st.SlabLanes!, (i + 1) * MaxLanes, (st.SlabN - i) * MaxLanes);
            st.Slabs[i] = made;
            Array.Clear(st.SlabLanes!, i * MaxLanes, MaxLanes);
            st.SlabLanes![i * MaxLanes] = 1;
            st.SlabN++;
            if (i <= fs)
                fs++;
        }
        st.SlabLanes![fs * MaxLanes + m.FromLane]--;
        ref var sl = ref st.Slabs![fs];
        if (TilePad(rd) && sl.WidMm > 0)
        {
            // (its trailing empty stacks go: the column narrows by a stack and a gap each)
            var pw = (int)MathF.Ceiling((Hi(rd, d).X - Lo(rd, d).X) * 1000 - 0.01f);
            var step = pw + (int)(GapX * 1000);
            while (sl.Lanes > 1 && st.SlabLanes[fs * MaxLanes + sl.Lanes - 1] == 0 && sl.WidMm > step)
            {
                sl.Lanes--;
                sl.WidMm = (ushort)(sl.WidMm - step);
            }
        }
        var any = false;
        for (var l = 0; l < sl.Lanes && !any; l++)
            any = st.SlabLanes[fs * MaxLanes + l] > 0;
        if (!any)
        {
            st.SlabN--;
            Array.Copy(st.Slabs, fs + 1, st.Slabs, fs, st.SlabN - fs);
            Array.Copy(st.SlabLanes, (fs + 1) * MaxLanes, st.SlabLanes, fs * MaxLanes, (st.SlabN - fs) * MaxLanes);
        }
        return true;
    }

    /// <summary>The stack whose top piece kind <paramref name="d"/>'s next tidy move carries off (the drawing hides it while a rover holds it).</summary>
    public static bool TidyFrom(ConstructPartDef rd, CStore st, ConstructPartDef d, out int slab, out int lane)
    {
        var ok = TidyMove(rd, st, d, out var m);
        (slab, lane) = ok ? (m.FromSlab, m.FromLane) : (-1, -1);
        return ok;
    }

    /// <summary>Where kind <paramref name="d"/>'s next tidy move puts its piece: its origin in the rack's frame (turned by <see cref="Turn"/>).</summary>
    public static bool TidyTo(ConstructPartDef rd, CStore st, ConstructPartDef d, out System.Numerics.Vector3 origin)
    {
        origin = default;
        if (!TidyMove(rd, st, d, out var m))
            return false;
        if (m.ToSlab >= 0)
        {
            int layer = st.SlabLanes![m.ToSlab * MaxLanes + m.ToLane];
            if (m.ToSlab == m.FromSlab && m.ToLane == m.FromLane)
                return false;
            origin = Origin(rd, st.Slabs![m.ToSlab], d, m.ToLane, layer);
            return true;
        }
        var made = new RackSlab { Def = (ushort)d.Id, X0Mm = (ushort)m.X0, Z0Mm = (ushort)m.Z0, WidMm = (ushort)m.Wid, LenMm = st.Slabs![m.FromSlab].LenMm, Lanes = 1, Layers = st.Slabs[m.FromSlab].Layers };
        origin = Origin(rd, made, d, 0, 0);
        return true;
    }
}
