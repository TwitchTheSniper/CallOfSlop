using System.Numerics;
using System.Text;

namespace CallOfSlop;

/// <summary>What a store is to the Planner Console's Stock tab.</summary>
public enum StockKind : byte { None, Pad, Rack, Shelf, Bin, Silo, Volume, Stockpile, Hold }

/// <summary>A row of the Stock tab: one store on the console's body.</summary>
public struct PlannerStockRow
{
    public int Part; // the store part (a pad's owner tile)
    public StockKind Kind;
    public string Name; // "Pad 3 x 2", "Piece Rack", "Ore Silo 4 m"
    public string Holds; // "12 x Hull Plate, 4 x Beam +3 kinds", "1,200 iron ore", "" when empty
    public string Search; // its name, kind and every kind it holds, lower case (the search box)
    public int Count; // pieces or parts held, or units of bulk
    public bool Bulk;
    public int Kinds;
    public float Fill; // 0 to 1; -1: not known
    public string Role; // "storage", "production output (auto)", "keeps 6", "-"
    public Vector3 Lo, Hi; // its box in the body's rest frame, a pad's every tile (the map's mark)
    internal long Key; // what its text was made from
}

/// <summary>
/// The Planner Console's Stock tab (storage review brief H, Sean 2026-12-05): every store on the console's body (pads, rack levels,
/// Piece Racks, shelves, bins, silos, Storage Volumes and stockpiles) with what it holds, how full it is and its role. Worked out on
/// either peer from the stores it already holds (CBodyKind.Store and the racks' columns), so nothing new goes on the wire. The list of
/// stores is made once a rebuild; the counts are read again at most once a second, and a row's text is made again only when what its
/// store holds changes. Machines' own bins (a Smelter's, an Extruder's) and a station's hold are not stock: the Lines and Jobs tabs show those.
/// </summary>
public static class PlannerStock
{
    public const int MaxRows = 512;
    private const double Every = 1.0;

    public sealed class View
    {
        public Construct? Body;
        public int Console = -1, Stamp = -1, Parts = -1;
        public double At = double.NegativeInfinity;
        public readonly PlannerStockRow[] Rows = new PlannerStockRow[MaxRows];
        public int RowN, Capped; // rows, and stores past MaxRows left out
        public int Pieces, Units, Full; // the totals: pieces and parts held, units of bulk, stores over 90% full
        public int Version; // up by one each read that changed a row (the panel's sort and filter keep their answer between)
    }

    private static readonly View[] Views = [new(), new(), new(), new()];
    private static int _next;
    private static int[] _rowOf = [];
    private static readonly CHolding[] Hold = new CHolding[CStore.MaxKinds + CStore.MaxSlots + 1];

    /// <summary>What part <paramref name="part"/> is as stock (None: not a store the tab lists).</summary>
    public static StockKind KindOf(Construct c, int part)
    {
        var d = c.DefOf(part);
        if (c.Parts[part].Store == 0 || c.Parts[part].Broken || ConstructPads.IsMember(c, part))
            return StockKind.None;
        if (PlannerNet.Plans(d) || d.IsRefiner || d.IsRecycler || d.IsScoop || d.IsGatherer || d.IsCraftTerminal || d.IsGrower || d.IsTerminal || d.IsBeacon
            || d.IsGunBench || d.IsOrdnanceBench || d.IsLaserCutter || d.IsExtruder || d.AmmoStore || d.IsRequisition)
            return StockKind.None; // (a machine's bins and trays, a station's hold, a bench: not stock)
        if (d.Stockpile == StockpilePiece.Pad)
            return StockKind.Stockpile;
        if (d.Stockpile != StockpilePiece.None)
            return StockKind.None;
        if (d.IsPieceRack)
            return d.IsCargoHold ? StockKind.Hold : d.IsLayDownPad ? StockKind.Pad : StockKind.Rack;
        if (d.IsVolumeStore)
            return StockKind.Volume;
        if (d.Slots.Length > 0)
            return StockKind.Shelf;
        if (d.IsBin)
            return d.Name.Contains("Silo", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("Bunker", StringComparison.OrdinalIgnoreCase) ? StockKind.Silo : StockKind.Bin;
        return StockKind.None;
    }

    private static readonly string[] KindWords = ["", "Pad", "Rack", "Shelf", "Bin", "Silo", "Volume", "Stockpile", "Hold"];

    public static string Word(StockKind k) => KindWords[(int)k];

    /// <summary>The Stock tab of console <paramref name="console"/> on <paramref name="c"/>, its counts no older than a second.</summary>
    public static View Of(ConstructWorld world, Construct c, int console, double now)
    {
        View? v = null;
        foreach (var x in Views)
            if (ReferenceEquals(x.Body, c) && x.Console == console)
            {
                v = x;
                break;
            }
        if (v == null)
        {
            v = Views[_next];
            _next = (_next + 1) % Views.Length;
            (v.Body, v.Console, v.Stamp, v.Parts, v.At, v.RowN) = (c, console, -1, -1, double.NegativeInfinity, 0);
        }
        // (listed again at most once a second, keyed to StructStamp: an Extruder's growing piece, a few times a second on a works, leaves it)
        if (now - v.At >= Every || now < v.At)
        {
            v.At = now;
            if (v.Stamp != c.StructStamp || v.Parts != c.PartCount)
                List(c, v);
            Read(world, c, v);
        }
        return v;
    }

    /// <summary>The stores on the body, once a rebuild.</summary>
    private static void List(Construct c, View v)
    {
        (v.Stamp, v.Parts, v.RowN, v.Capped) = (c.StructStamp, c.PartCount, 0, 0);
        for (var p = 0; p < c.PartCount; p++)
        {
            var k = KindOf(c, p);
            if (k == StockKind.None)
                continue;
            if (v.RowN >= MaxRows)
            {
                v.Capped++;
                continue;
            }
            var d = c.DefOf(p);
            var name = d.Name;
            if (k == StockKind.Pad && MachineBlocks.TryOf(c, p, out var asm) && asm.W > 0 && (asm.W > 1 || asm.L > 1))
                name = $"Pad {asm.W} x {asm.L}";
            c.RestBounds(p, out var lo, out var hi);
            v.Rows[v.RowN++] = new PlannerStockRow { Part = p, Kind = k, Name = name, Holds = "", Search = "", Role = "", Fill = -1, Lo = lo, Hi = hi, Key = long.MinValue };
        }
        // A pad's other tiles widen its box (one walk over the tiles: a pad's row by its owner part).
        if (c.PadOwner.Length > 0 && v.RowN > 0)
        {
            if (_rowOf.Length < c.PartCount)
                _rowOf = new int[Math.Max(c.PartCount, _rowOf.Length * 2)];
            Array.Fill(_rowOf, -1, 0, c.PartCount);
            for (var i = 0; i < v.RowN; i++)
                if (v.Rows[i].Kind == StockKind.Pad)
                    _rowOf[v.Rows[i].Part] = i;
            for (var t = 0; t < c.PartCount && t < c.PadOwner.Length; t++)
                if (c.PadOwner[t] is var o && o != ushort.MaxValue && o != t && o < c.PartCount && _rowOf[o] is var ri and >= 0)
                {
                    c.RestBounds(t, out var tl, out var th);
                    ref var r = ref v.Rows[ri];
                    (r.Lo, r.Hi) = (Vector3.Min(r.Lo, tl), Vector3.Max(r.Hi, th));
                }
        }
        v.Version++;
    }

    /// <summary>Each row's counts, its text made again only when its store changed.</summary>
    private static void Read(ConstructWorld world, Construct c, View v)
    {
        (v.Pieces, v.Units, v.Full) = (0, 0, 0);
        var changed = false;
        for (var i = 0; i < v.RowN; i++)
        {
            ref var r = ref v.Rows[i];
            if (r.Part >= c.PartCount || KindOf(c, r.Part) != r.Kind || world.StoreOf(c, r.Part) is not { } st)
                continue; // (a part taken off since the list: listed again within the second)
            var n = world.Holdings(c, r.Part, Hold);
            long key = 17;
            var count = 0;
            var bulk = false;
            for (var k = 0; k < n; k++)
            {
                key = key * 31 + (Hold[k].IsPart ? 1 : 2) * 65537L + Hold[k].Id;
                key = key * 31 + Hold[k].Count;
                count += Hold[k].Count;
                bulk |= !Hold[k].IsPart;
            }
            var role = RoleKey(c, r);
            key = key * 31 + role;
            r.Fill = FillOf(c, r, st);
            key = key * 31 + (int)(r.Fill * 1000);
            if (bulk)
                v.Units += count;
            else
                v.Pieces += count;
            if (r.Fill >= 0.9f)
                v.Full++;
            if (key == r.Key)
                continue;
            (r.Key, r.Count, r.Bulk, r.Kinds) = (key, count, bulk, n);
            r.Holds = HoldsText(Hold.AsSpan(0, n));
            r.Role = RoleText(c, r);
            var sb = new StringBuilder(r.Name).Append(' ').Append(Word(r.Kind)).Append(' ').Append(r.Role);
            for (var k = 0; k < n; k++)
                sb.Append(' ').Append(NameOf(Hold[k]));
            r.Search = sb.ToString().ToLowerInvariant();
            changed = true;
        }
        if (changed)
            v.Version++;
    }

    private static string NameOf(in CHolding h) => h.IsPart ? ConstructParts.Get(h.Id)?.Name ?? "?" : RecyclingTable.Current.NameOf((byte)h.Id);

    /// <summary>"12 x Hull Plate, 4 x Beam +3 kinds", "1,200 iron ore", or "" when it holds nothing.</summary>
    public static string HoldsText(ReadOnlySpan<CHolding> held)
    {
        if (held.Length == 0)
            return "";
        Span<int> order = stackalloc int[held.Length];
        Span<int> counts = stackalloc int[held.Length];
        for (var k = 0; k < held.Length; k++)
            (order[k], counts[k]) = (k, -held[k].Count);
        counts.Sort(order); // (the most first)
        var sb = new StringBuilder();
        const int listed = 2;
        for (var k = 0; k < held.Length && k < listed; k++)
        {
            var h = held[order[k]];
            if (k > 0)
                sb.Append(", ");
            if (h.IsPart)
                sb.Append(h.Count.ToString("N0")).Append(" x ").Append(NameOf(h));
            else
                sb.Append(h.Count.ToString("N0")).Append(' ').Append(NameOf(h));
        }
        if (held.Length > listed)
            sb.Append(" +").Append(held.Length - listed).Append(held.Length - listed == 1 ? " kind" : " kinds");
        return sb.ToString();
    }

    /// <summary>How full a store is, 0 to 1 (-1: not known).</summary>
    public static float FillOf(Construct c, in PlannerStockRow r, CStore st)
    {
        var d = c.DefOf(r.Part);
        switch (r.Kind)
        {
            case StockKind.Pad:
            case StockKind.Rack:
            case StockKind.Hold:
                return ConstructRackPack.Fill(ConstructPads.RackDef(c, r.Part), st);
            case StockKind.Shelf:
            {
                if (st.SlotCount == 0)
                    return -1;
                var used = 0;
                for (var k = 0; k < st.SlotCount; k++)
                    if (st.Def[k] != ConstructParts.None)
                        used++;
                return used / (float)st.SlotCount;
            }
            case StockKind.Volume when st.KindN > 0:
            {
                ConstructStoreVolume.Usable(c, r.Part, out var min, out var max);
                return Math.Clamp(st.ItemSpace / MathF.Max(1e-4f, ConstructStoreVolume.ItemRoom(min, max)), 0, 1);
            }
            default:
            {
                if (st.Amount <= 0)
                    return 0;
                var cap = ConstructStorage.Capacity(c, r.Part, st);
                return cap > 0 ? Math.Clamp(st.Amount / (float)cap, 0, 1) : -1;
            }
        }
    }

    private static int RoleKey(Construct c, in PlannerStockRow r) =>
        r.Kind is StockKind.Pad or StockKind.Rack
            ? (r.Kind == StockKind.Pad ? ConstructPads.RoleSetting(c, r.Part) * 2 + (ConstructPads.IsOutput(c, r.Part) ? 1 : 0) : 0) * 4096 + StockTargets.Keep(c, r.Part) * 8 + StockTargets.Takes(c, r.Part)
            : 0;

    /// <summary>"storage", "production output (auto), keeps 6", "stockpile".</summary>
    public static string RoleText(Construct c, in PlannerStockRow r)
    {
        var s = r.Kind switch
        {
            StockKind.Pad => ConstructPads.RoleWord(c, r.Part),
            StockKind.Stockpile => "stockpile",
            StockKind.Hold => "cargo hold",
            _ => "storage",
        };
        if (r.Kind is StockKind.Pad or StockKind.Rack)
        {
            if (StockTargets.Keep(c, r.Part) is var keep and > 0)
                s += $", keeps {keep}";
            var takes = StockTargets.Takes(c, r.Part);
            if (takes == StockTargets.TakesHeld)
                s += ", takes what it holds";
            else if (takes == StockTargets.TakesNothing)
                s += ", takes nothing";
        }
        return s;
    }
}
