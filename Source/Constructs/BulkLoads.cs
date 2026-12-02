namespace CallOfSlop;

/// <summary>
/// Loose bulk by volume, and mixed loads (terrain deformation brief C, 2026-12-02; docs/sandbox/constructs/gathering-and-salvage.md
/// "Weight and mixed loads").
/// <para>
/// A bin's capacity is counted in units of a material that packs <see cref="RecyclingTable.UnitsPerCubicMetre"/> (400) a cubic metre.
/// Dug ground and ore are loose: 100 units a cubic metre (<see cref="RecyclingTable.LooseOf"/>), so a bin holds a quarter as many of
/// them (<see cref="RecyclingTable.BinShare"/>) and a cubic metre of dirt weighs 1,600 kg.
/// </para>
/// <para>
/// A scoop's or a cutter's bin holds a mix (<see cref="Mixes"/>): its first material is <see cref="CStore.Material"/> and
/// <see cref="CStore.Amount"/>, every other kind is in its mix list (<see cref="CStore.MixMat"/>, at most <see cref="CStore.MaxMix"/> kinds).
/// Taking out takes the first material; when that runs out the largest of the rest takes its place (<see cref="Promote"/>), so a tip pours
/// each kind in turn and a belt carries each as a run of its own. Nothing new is on the wire or in a save: a store's mix list is sent and
/// saved already (a production machine's mixed input uses the same list; a machine's list is its input, a bin's is its load).
/// </para>
/// </summary>
public static class BulkLoads
{
    /// <summary>Does this bin hold a mix (a bucket's, a cutter chain's or a bucket wheel's)?</summary>
    public static bool Mixes(ConstructPartDef d) => d.Scoop != null || d.Cutter != null;

    /// <summary>Is a store's mix list part of its bin's load (false: a production machine's input)?</summary>
    public static bool BinMix(ConstructPartDef d) => !d.IsRefiner && !d.IsAssembler;

    /// <summary>Does a bin count what it holds by volume (false: a machine's own bin, sized by its own rule: an Extruder's stock goes by its die's units)?</summary>
    public static bool ByVolume(ConstructPartDef d) => d.IsBin && !d.IsRefiner && !d.IsAssembler && !d.IsRecycler && !d.IsExtruder && !d.IsLaserCutter && !d.IsGrowFormer && d.Stockpile != StockpilePiece.Pad;

    /// <summary>What a bin's load takes of its capacity, in units at <see cref="RecyclingTable.UnitsPerCubicMetre"/>.</summary>
    public static float Used(ConstructPartDef d, CStore st)
    {
        var tbl = RecyclingTable.Current;
        var u = st.Amount > 0 ? st.Amount / tbl.BinShare(st.Material) : 0f;
        if (BinMix(d))
            for (var k = 0; k < st.MixN; k++)
                u += st.MixAmount![k] / tbl.BinShare(st.MixMat![k]);
        return u;
    }

    /// <summary>Units of <paramref name="material"/> that still go into a bin of <paramref name="capacity"/> beside what it holds.</summary>
    public static int Room(int capacity, ConstructPartDef d, CStore st, byte material) =>
        (int)MathF.Floor(MathF.Max(0, capacity - Used(d, st)) * RecyclingTable.Current.BinShare(material) + 1e-3f);

    /// <summary>Units of <paramref name="material"/> that still go into a part's bin as it is now (empty or not): what a tip-in offers.</summary>
    public static int RoomFor(Construct c, int part, CStore st, byte material)
    {
        var d = c.DefOf(part);
        var cap = ConstructStorage.Capacity(c, part);
        if (d.Stockpile == StockpilePiece.Pad || !ByVolume(d))
            return Math.Max(0, ConstructStorage.Capacity(c, part, st) - st.Amount);
        return Room(cap, d, st, material);
    }

    /// <summary>What share of a bin's capacity its load takes, 0 to 1 (a screen's bar).</summary>
    public static float FullShare(ConstructPartDef d, CStore st, int capacity) =>
        Math.Clamp((ByVolume(d) ? Used(d, st) : st.Amount) / Math.Max(1f, capacity), 0, 1);

    /// <summary>Every unit a bin holds, its mix included.</summary>
    public static int Total(ConstructPartDef d, CStore st)
    {
        var n = st.Amount;
        if (BinMix(d))
            for (var k = 0; k < st.MixN; k++)
                n += st.MixAmount![k];
        return n;
    }

    /// <summary>What a bin's load weighs (kg), its mix included.</summary>
    public static float Kg(ConstructPartDef d, CStore st)
    {
        var tbl = RecyclingTable.Current;
        var kg = st.Amount * tbl.WeightOf(st.Material);
        if (BinMix(d))
            for (var k = 0; k < st.MixN; k++)
                kg += st.MixAmount![k] * tbl.WeightOf(st.MixMat![k]);
        return kg;
    }

    /// <summary>A mixed bin whose first material ran out: the largest of the rest becomes its first. No allocation.</summary>
    public static void Promote(CStore st)
    {
        if (st.Amount > 0 || st.MixN == 0)
            return;
        var best = 0;
        for (var k = 1; k < st.MixN; k++)
            if (st.MixAmount![k] > st.MixAmount[best])
                best = k;
        var (m, a) = (st.MixMat![best], st.MixAmount![best]);
        st.AddMix(m, -a);
        st.Material = m;
        st.Amount = a;
    }

    /// <summary>"12 dirt + 3 iron ore" (a mixed load), or "12 dirt".</summary>
    public static string Describe(ConstructPartDef d, CStore st)
    {
        var tbl = RecyclingTable.Current;
        var s = $"{st.Amount} {tbl.NameOf(st.Material)}";
        if (BinMix(d))
            for (var k = 0; k < st.MixN; k++)
                s += $" + {st.MixAmount![k]} {tbl.NameOf(st.MixMat![k])}";
        return s;
    }

    /// <summary>"12 dirt + 3 iron ore, 40% full (1.5 t)": a bucket's or a cutter's look line.</summary>
    public static string Line(Construct c, int part, ConstructPartDef d, CStore st)
    {
        if (st.Amount <= 0)
            return $"empty, holds {d.BulkCapacity * RecyclingTable.Current.BinShare(RecyclingTable.Current.IdOf("dirt")):0} dirt";
        var full = Used(d, st) / Math.Max(1, ConstructStorage.Capacity(c, part));
        var kg = Kg(d, st);
        return $"{Describe(d, st)}, {full * 100:0}% full ({(kg >= 1000 ? $"{kg / 1000:0.0} t" : $"{kg:0} kg")})";
    }
}
