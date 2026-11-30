using System.Runtime.CompilerServices;

namespace CallOfSlop;

/// <summary>
/// A design body's room light switches as they stand (DesignParts.Switches.cs): which switch part works each lamp part, whether each is on
/// (its output, which reaches the clients as any logic part's does), and each switch's light level as the frame shows it, eased so a room
/// fades out and in (the lamps, ConstructLamps; the strips' glow, the design shader's uGlowLevel). Made again when the body's structure
/// changes; nothing allocated a frame.
/// </summary>
public static class DesignLightSwitches
{
    /// <summary>How fast a room's light fades to its switch (per second: out in a quarter second).</summary>
    private const float FadeRate = 4f;

    private sealed class Map
    {
        public int Stamp = int.MinValue, Parts = -1; // (the body's StructStamp and part count it was built at: a part gone before the rebuild renumbers the rest)
        public int[] SwitchOf = []; // (per part: the switch part that works its lamps, -1: none)
        public readonly int[] GroupPart = new int[DesignParts.MaxLightGroups + 1]; // (per glow group: its switch part, -1 none)
        public readonly float[] Level = new float[DesignParts.MaxLightGroups + 1]; // (per glow group: 0 dark, 1 lit; group 0 always 1)
        public readonly System.Numerics.Vector3[] Glow = new System.Numerics.Vector3[DesignParts.MaxLightGroups + 1]; // (per glow group: its tint times its level, for the shader)
        public double At = double.NaN;
        public ulong Mask; // (a bit per group: its switch on)
        public int Switches;
    }

    private static readonly ConditionalWeakTable<Construct, Map> Maps = new();

    private static Map? Of(Construct c)
    {
        if (!c.HasDesign)
            return null;
        if (!Maps.TryGetValue(c, out var m))
        {
            m = new Map();
            Maps.AddOrUpdate(c, m);
        }
        if (m.Stamp != c.StructStamp || m.Parts != c.PartCount)
            Build(c, m);
        return m;
    }

    private static void Build(Construct c, Map m)
    {
        (m.Stamp, m.Parts) = (c.StructStamp, c.PartCount);
        if (m.SwitchOf.Length < c.PartCount)
            m.SwitchOf = new int[c.PartCount];
        Array.Fill(m.GroupPart, -1);
        Span<int> roomSwitch = stackalloc int[256];
        roomSwitch.Fill(-1);
        m.Switches = 0;
        for (var i = 0; i < c.PartCount; i++)
        {
            var d = c.DefOf(i);
            if (!DesignParts.IsDesign(d))
                continue;
            var (room, group, isSwitch) = DesignParts.LightOf(d);
            if (!isSwitch || room < 0 || room >= roomSwitch.Length || c.Parts[i].Broken)
                continue;
            roomSwitch[room] = i;
            if (group > 0 && group <= DesignParts.MaxLightGroups)
                m.GroupPart[group] = i;
            m.Switches++;
        }
        for (var i = 0; i < c.PartCount; i++)
        {
            m.SwitchOf[i] = -1;
            var d = c.DefOf(i);
            if (d.Lamps.Length == 0 || !DesignParts.IsDesign(d))
                continue;
            var (room, _, isSwitch) = DesignParts.LightOf(d);
            if (!isSwitch && room >= 0 && room < roomSwitch.Length)
                m.SwitchOf[i] = roomSwitch[room];
        }
        m.Level[0] = 1f;
        m.Glow[0] = System.Numerics.Vector3.One;
        for (var g = 1; g < m.Level.Length; g++)
        {
            m.Level[g] = m.GroupPart[g] < 0 || On(c, m.GroupPart[g]) ? 1f : 0f; // (no fade on the first look)
            m.Glow[g] = m.GroupPart[g] < 0 ? System.Numerics.Vector3.One : Tint(c, m.GroupPart[g]) * m.Level[g]; // (a switch shot off: its room's strips lit, as its lamps are)
        }
        m.At = double.NaN;
    }

    private static bool On(Construct c, int sw) => sw < 0 || sw >= c.PartCount || c.Parts[sw].Out >= 0.5f && !c.Parts[sw].NetCut; // (a room whose power cable is cut is dark whatever its switch: ShipNetworkState.cs)

    /// <summary>Eases body <paramref name="c"/>'s room levels to their switches (once a frame: <paramref name="now"/> in seconds; again in the same frame does nothing).</summary>
    public static void Step(Construct c, double now)
    {
        if (Of(c) is not { Switches: > 0 } m)
            return;
        var dt = double.IsNaN(m.At) ? 1f : (float)Math.Clamp(now - m.At, 0, 1);
        if (dt <= 0f)
            return;
        m.At = now;
        ulong mask = 0;
        for (var g = 1; g < m.Level.Length; g++)
        {
            if (m.GroupPart[g] < 0)
                continue;
            var on = On(c, m.GroupPart[g]);
            if (on)
                mask |= 1UL << g;
            var to = on ? 1f : 0f;
            m.Level[g] = m.Level[g] < to ? MathF.Min(to, m.Level[g] + FadeRate * dt) : MathF.Max(to, m.Level[g] - FadeRate * dt);
            m.Glow[g] = Tint(c, m.GroupPart[g]) * m.Level[g];
        }
        m.Mask = mask;
    }

    /// <summary>Switch part <paramref name="sw"/>'s light: its colour (brightest channel 1) times its brightness (1: as built).</summary>
    public static System.Numerics.Vector3 Tint(Construct c, int sw)
    {
        if (sw < 0 || sw >= c.PartCount)
            return System.Numerics.Vector3.One;
        ref var p = ref c.Parts[sw];
        var d = p.D;
        var col = ConstructConfig.Rgb(ConstructConfig.Get(p, d, CfgKey.Colour, 0xFFFFFF));
        var hi = MathF.Max(col.X, MathF.Max(col.Y, col.Z));
        return (hi < 0.05f ? System.Numerics.Vector3.One : col / hi) * (ConstructConfig.Get(p, d, CfgKey.Brightness, 100) / 100f);
    }

    /// <summary>What lamp part <paramref name="part"/>'s colour is multiplied by now: its switch's tint, eased in and out (one: no switch works it).</summary>
    public static System.Numerics.Vector3 Light(Construct c, int part)
    {
        if ((uint)part < (uint)c.PartCount && c.Parts[part].NetCut)
            return System.Numerics.Vector3.Zero; // (its room's power cable cut: ShipNetworkState.cs)
        if (Of(c) is not { Switches: > 0 } m || (uint)part >= (uint)c.PartCount || m.SwitchOf[part] < 0)
            return System.Numerics.Vector3.One;
        var sw = m.SwitchOf[part];
        var g = DesignParts.LightOf(c.DefOf(sw)).Group;
        var level = g > 0 && g < m.Level.Length ? m.Level[g] : On(c, sw) ? 1f : 0f;
        return level <= 0f ? System.Numerics.Vector3.Zero : Tint(c, sw) * level;
    }

    /// <summary>What the baked light takes for lamp part <paramref name="part"/>: its switch's tint while on, zero while off (no fade).</summary>
    public static System.Numerics.Vector3 Baked(Construct c, int part)
    {
        if ((uint)part < (uint)c.PartCount && c.Parts[part].NetCut)
            return System.Numerics.Vector3.Zero;
        if (Of(c) is not { Switches: > 0 } m || (uint)part >= (uint)c.PartCount || m.SwitchOf[part] < 0)
            return System.Numerics.Vector3.One;
        var sw = m.SwitchOf[part];
        return On(c, sw) ? Tint(c, sw) : System.Numerics.Vector3.Zero;
    }

    /// <summary>The body's glow by group (group 0 always one), its tint times its level, for the design shader; null: no switch on it.</summary>
    public static System.Numerics.Vector3[]? Glows(Construct c) => Of(c) is { Switches: > 0 } m ? m.Glow : null;

    /// <summary>A hash of every switch's on state, colour and brightness (the bake starts again when it changes).</summary>
    public static ulong Key(Construct c)
    {
        var cut = (ulong)(c.NetState?.Stamp ?? 0); // (a lamp whose room's cable was cut or spliced: ShipNetworkState.cs)
        if (Of(c) is not { Switches: > 0 } m)
            return cut;
        var h = 14695981039346656037UL ^ cut * 1099511628211UL;
        for (var g = 1; g < m.GroupPart.Length; g++)
        {
            if (m.GroupPart[g] < 0)
                continue;
            var t = On(c, m.GroupPart[g]) ? Tint(c, m.GroupPart[g]) : System.Numerics.Vector3.Zero;
            h = (h ^ (ulong)BitConverter.SingleToInt32Bits(t.X)) * 1099511628211UL;
            h = (h ^ (ulong)BitConverter.SingleToInt32Bits(t.Y)) * 1099511628211UL;
            h = (h ^ (ulong)BitConverter.SingleToInt32Bits(t.Z) ^ (ulong)g << 40) * 1099511628211UL;
        }
        return h;
    }

    /// <summary>A bit per switch that is on (the bake starts again when it changes).</summary>
    public static ulong Mask(Construct c) => Of(c) is { Switches: > 0 } m ? m.Mask : 0;

    /// <summary>How many room switches body <paramref name="c"/> has (0: none, or not a design).</summary>
    public static int Count(Construct c) => Of(c) is { } m ? m.Switches : 0;

    /// <summary>Is seat part <paramref name="seat"/> one the room lights list is worked from: the design's helm or its command seat?</summary>
    public static bool AtHelm(Construct c, int seat) =>
        c.HasDesign && (uint)seat < (uint)c.PartCount && (seat == c.DriveSeat || CockpitStations.Of(c, seat) == SeatStation.Command);

    /// <summary>The body's room switches, for the helm's list: each switch part, in room order (none: empty).</summary>
    public static void List(Construct c, List<int> into)
    {
        into.Clear();
        if (Of(c) is not { Switches: > 0 } m)
            return;
        for (var g = 1; g < m.GroupPart.Length; g++)
            if (m.GroupPart[g] >= 0)
                into.Add(m.GroupPart[g]);
    }
}
