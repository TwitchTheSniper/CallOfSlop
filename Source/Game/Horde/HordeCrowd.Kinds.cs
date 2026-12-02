namespace CallOfSlop;

/// <summary>
/// The crowd's zombie types (docs/sandbox/MASS-HORDE.md, "Kinds"; the table is <see cref="CrowdKinds"/>): each particle's
/// slot, and per mass cell a count per slot (cell * <see cref="CrowdKinds.Max"/> + slot) beside its total, moved at the
/// places a mass count moves (merge, flux, release, a kill, seeding, a window's move). While the crowd holds walkers only
/// the per-slot counts aren't kept at all (<see cref="MassKind"/> is empty), so a crowd of walkers costs what it did.
/// </summary>
public sealed partial class HordeCrowd
{
    /// <summary>The types this crowd carries.</summary>
    public readonly CrowdKinds Kinds = new();

    /// <summary>Each particle's slot in <see cref="Kinds"/>.</summary>
    public byte[] Kind = [];

    /// <summary>Per mass cell, the count in each slot (empty while the crowd holds walkers only).</summary>
    public int[] MassKind = [];

    /// <summary>The mass's count in each slot (with <see cref="MassKind"/>).</summary>
    public readonly int[] MassKindTotal = new int[CrowdKinds.Max];

    private readonly int[] _kindCount = new int[CrowdKinds.Max];
    private uint _kRng = 0x4B1D5u;

    /// <summary>
    /// The slot a zombie of <paramref name="type"/> goes into (-1: the crowd carries <see cref="CrowdKinds.Max"/> types
    /// already). An empty crowd starts its table again.
    /// </summary>
    public int KindSlot(int type, ZombieTypeDef def)
    {
        if (type <= 0)
            return 0;
        var s = Kinds.Find(type);
        if (s >= 0)
            return s;
        if (Total == 0 && Kinds.N > 1)
            ResetKinds();
        if (Kinds.N >= CrowdKinds.Max)
            return -1;
        if (MassKind.Length == 0 && MassCount.Length > 0)
        {
            // The first type past the walker: the mass starts counting by slot (all it holds so far are walkers).
            MassKind = new int[MassCount.Length * CrowdKinds.Max];
            for (var c = 0; c < MassCount.Length; c++)
                MassKind[c * CrowdKinds.Max] = MassCount[c];
            Array.Clear(MassKindTotal);
            MassKindTotal[0] = MassTotal;
        }
        return Kinds.Add(type, def);
    }

    /// <summary>Walkers only again (an empty crowd).</summary>
    private void ResetKinds()
    {
        Kinds.Reset();
        MassKind = [];
        Array.Clear(MassKindTotal);
    }

    /// <summary><paramref name="n"/> zombies of slot <paramref name="slot"/> into mass cell <paramref name="c"/>.</summary>
    private void MassPut(int c, int slot, int n)
    {
        MassCount[c] += n;
        MassTotal += n;
        if (MassKind.Length > 0)
        {
            MassKind[c * CrowdKinds.Max + slot] += n;
            MassKindTotal[slot] += n;
        }
    }

    /// <summary>
    /// One zombie's slot out of mass cell <paramref name="c"/>, which holds <paramref name="have"/> (picked by the cell's
    /// counts); the slot's count drops by one. The caller drops the cell's own count. Walkers only: 0.
    /// </summary>
    private int MassTakeKind(int c, int have)
    {
        if (MassKind.Length == 0 || have <= 0)
            return 0;
        var b = c * CrowdKinds.Max;
        _kRng = Hash(_kRng + 0x9E3779B9u);
        var r = (int)((_kRng & 0xFFFFFF) * (long)have >> 24);
        var n = Kinds.N;
        for (var s = 0; s < n; s++)
        {
            var k = MassKind[b + s];
            if (r < k)
            {
                MassKind[b + s] = k - 1;
                MassKindTotal[s]--;
                return s;
            }
            r -= k;
        }
        // (Out of step: the cell's slots hold fewer than its count. Take any slot that has one.)
        for (var s = 0; s < n; s++)
            if (MassKind[b + s] > 0)
            {
                MassKind[b + s]--;
                MassKindTotal[s]--;
                return s;
            }
        return 0;
    }

    /// <summary>The mass flux: <paramref name="move"/> of cell <paramref name="c"/>'s (which holds <paramref name="have"/>) go to cell <paramref name="u"/>, by slot.</summary>
    private void MassMoveKinds(int c, int u, int move, int have)
    {
        if (MassKind.Length == 0)
            return;
        for (var j = 0; j < move; j++)
        {
            var s = MassTakeKind(c, have - j);
            MassKind[u * CrowdKinds.Max + s]++;
            MassKindTotal[s]++;
        }
    }

    /// <summary>
    /// The drawing's shares: each slot's count, particles and mass (every <see cref="CrowdTuning.NetEvery"/> ticks with the
    /// network's counts, Game.CrowdCount).
    /// </summary>
    public void CountKinds()
    {
        if (Kinds.N <= 1)
            return;
        Array.Clear(_kindCount);
        for (var i = 0; i < Count; i++)
            _kindCount[Kind[i]]++;
        for (var s = 0; s < Kinds.N; s++)
            _kindCount[s] += MassKindTotal[s];
        Kinds.SetShares(_kindCount);
    }

    /// <summary>Crowd zombies (particles and mass) in each slot (check, log).</summary>
    public int KindTotal(int slot)
    {
        var n = MassKind.Length > 0 ? MassKindTotal[slot] : slot == 0 ? MassTotal : 0;
        for (var i = 0; i < Count; i++)
            if (Kind[i] == slot)
                n++;
        return n;
    }
}
