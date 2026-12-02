using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The zombie types a crowd carries (docs/sandbox/MASS-HORDE.md, "Kinds"): at most <see cref="Max"/> a crowd, slot 0
/// always the walker (type 0). A particle holds its slot (<see cref="HordeCrowd.Kind"/>), a mass cell a count per slot
/// (<see cref="HordeCrowd.MassKind"/>), so a biome's cast stays itself in a horde of thousands and a promoted zombie
/// wakes as the type it was. The drawing reads each slot's colours and size; a drawn agent (the mass, and everything a
/// joined client draws) takes a slot from its look by the crowd's shares (<see cref="Pick"/>). The host keeps one in the
/// crowd; a joined client has the copy each crowd message carries (ZombiesCrowdNet.cs).
/// </summary>
public sealed class CrowdKinds
{
    /// <summary>The most types one crowd carries (the drawing's uniforms, the instance's kind bits).</summary>
    public const int Max = 8;

    /// <summary>Each slot's zombie type (an index into the rules' types).</summary>
    public readonly byte[] Type = new byte[Max];

    /// <summary>Slots in use (1: walkers only).</summary>
    public int N = 1;

    /// <summary>Each slot's share of the crowd (0-255), and the shares added up (for <see cref="Pick"/>).</summary>
    public readonly byte[] Share = new byte[Max];

    private readonly int[] _cum = new int[Max];

    /// <summary>Visual: each slot's skin, shirt and trousers, and its width and height against the walker's (ZombieTypeDef).</summary>
    public readonly Vector3[] Skin = new Vector3[Max], Shirt = new Vector3[Max], Pants = new Vector3[Max];

    public readonly float[] Width = new float[Max], Height = new float[Max];

    /// <summary>Each slot's health against the walker's (a particle let out of the mass, or added, gets the mass health times this).</summary>
    public readonly float[] HealthMult = new float[Max];

    /// <summary>Each slot's own gait (ZSpeed; -1: the round's mix), as ZombieTypeDef.Gait.</summary>
    public readonly int[] Gait = new int[Max];

    public CrowdKinds() => Reset();

    /// <summary>Walkers only.</summary>
    public void Reset()
    {
        N = 1;
        Type[0] = 0;
        Set(0, ZombieTypeDef.DefaultWalker);
        Share[0] = 255;
        Recount();
    }

    /// <summary>The slot holding <paramref name="type"/>, or -1.</summary>
    public int Find(int type)
    {
        for (var s = 0; s < N; s++)
            if (Type[s] == type)
                return s;
        return -1;
    }

    /// <summary>A new slot for <paramref name="type"/> (-1: all <see cref="Max"/> are taken).</summary>
    public int Add(int type, ZombieTypeDef def)
    {
        if (N >= Max || (uint)type > 255)
            return -1;
        var s = N++;
        Type[s] = (byte)type;
        Set(s, def);
        Share[s] = 0;
        Recount();
        return s;
    }

    private void Set(int s, ZombieTypeDef def)
    {
        Skin[s] = def.Skin;
        Shirt[s] = def.Shirt;
        Pants[s] = def.Pants;
        Width[s] = def.Width;
        Height[s] = def.Height;
        HealthMult[s] = def.HealthFixed > 0 ? 1f : MathF.Max(0.05f, def.HealthMult);
        Gait[s] = def.Gait;
    }

    /// <summary>Copies <paramref name="o"/>'s slots (a joined client's table into the drawing's).</summary>
    public void CopyFrom(CrowdKinds o)
    {
        N = o.N;
        for (var s = 0; s < Max; s++)
        {
            Type[s] = o.Type[s];
            Share[s] = o.Share[s];
            Skin[s] = o.Skin[s];
            Shirt[s] = o.Shirt[s];
            Pants[s] = o.Pants[s];
            Width[s] = o.Width[s];
            Height[s] = o.Height[s];
            HealthMult[s] = o.HealthMult[s];
            Gait[s] = o.Gait[s];
        }
        Recount();
    }

    /// <summary>Sets the shares from each slot's count (<paramref name="counts"/>, <see cref="N"/> of them).</summary>
    public void SetShares(ReadOnlySpan<int> counts)
    {
        long sum = 0;
        for (var s = 0; s < N; s++)
            sum += Math.Max(0, counts[s]);
        for (var s = 0; s < N; s++)
            Share[s] = sum <= 0 ? (byte)(s == 0 ? 255 : 0) : (byte)Math.Clamp((int)(Math.Max(0, counts[s]) * 255L / sum), counts[s] > 0 ? 1 : 0, 255);
        Recount();
    }

    /// <summary>After <see cref="Share"/> changed: the running sums.</summary>
    public void Recount()
    {
        var t = 0;
        for (var s = 0; s < Max; s++)
        {
            if (s < N)
                t += Share[s];
            _cum[s] = t;
        }
    }

    /// <summary>A drawn agent's slot from its look hash, by the shares (stable while they hold: an agent keeps its type).</summary>
    public int Pick(uint look)
    {
        if (N <= 1)
            return 0;
        var total = _cum[N - 1];
        if (total <= 0)
            return 0;
        var r = (int)((HordeCrowd.Hash(look ^ 0x6B1D5A3Bu) & 0xFFFF) * (uint)total >> 16);
        for (var s = 0; s < N; s++)
            if (r < _cum[s])
                return s;
        return 0;
    }
}
