using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// One Spider's cut in a body's skin (docs/sandbox/design/four-concepts/sections/04-spider-cutter-holes-crawl.md; Karl, 2026-11-30): where
/// it is (the body's frame: the hole's middle on the outer face, the face's outward normal and the square's up), how far it has gone and
/// what it leaks. A record lives on its body (<see cref="Construct.SpiderCuts"/>), on the wire (<see cref="CBodyKind.SpiderCuts"/>) and in a
/// save (the SPCT block); the server steps it (GameSpiderCutter.cs).
/// </summary>
public struct SpiderCut
{
    public const byte Punch = 1, Open = 2, Active = 4, Anchoring = 8, Paused = 16, Outward = 32;
    public byte Flags, Owner, Heat; // Heat: the cutting laser's, 0 to 255 (paused at 255, on again under half)
    public Vector3 At, N, Up;
    public float Depth; // m from the outer face to the far face of its last layer
    public float Rate; // mm of kerf a second through every layer at once (the punch: the same, a blow's 25 mm at a time)
    public float Anchor, Pierce; // 0 to 1: the feet's magnets set; the first hole through (the laser)
    public float Ring; // mm of the path cut, 0 to ShellCutter.PathMm
    public float Kerf; // m2 open through it now (the air: ShipRooms)
    public short CompIn, CompOut; // the compartment behind it and the one in front (-1: outside, or none)

    public readonly bool Has(byte f) => (Flags & f) != 0;

    /// <summary>How far the whole cut has gone, 0 to 1: the pierce a tenth (the laser's), the ring the rest.</summary>
    public readonly float Progress => Has(Open) ? 1f : Has(Punch) ? Ring / ShellCutter.PathMm : 0.1f * Pierce + 0.9f * Ring / ShellCutter.PathMm;
}

public sealed partial class Construct
{
    /// <summary>Spider cuts in this body (ShellCutter.cs): the first <see cref="SpiderCutCount"/>; null until the first.</summary>
    public SpiderCut[]? SpiderCuts;
    public int SpiderCutCount;
    public bool SpiderCutsDirty; // server: send them
    public long SpiderCutsSentAt; // ms
}

/// <summary>
/// The Spider's cutter (sections/04-spider-cutter-holes-crawl.md): the layers a cut goes through, its records on the wire and in a save, and
/// the crawl's path through a cut hole. The hole is a 0.3 m square tunnel through every layer of the skin and the room's lining behind it
/// (<see cref="DesignParts.WithCut"/> on a Ship Designer element, <see cref="HullHoles.WithHole"/> on a construct part), cut by
/// <see cref="ConstructBores.Step"/> once the ring closes. Nothing here allocates per tick.
/// </summary>
public static class ShellCutter
{
    public const float Half = 0.15f; // the hole's half side (m): a 0.3 m hole
    public const float PathMm = 1200f; // its kerf's path: the square's four sides
    public const float Ahead = 0.41f; // the laser's cut middle ahead of the drone's feet, along its face (on its telescoping boom; never under it)
    public const float Before = 0.12f; // the tunnel starts this far off the face
    public const float MaxDepth = 0.6f, LiningGap = 0.4f, LayerGap = 0.08f; // through at most this much; the gap to a room's lining; to the next plate
    public const float KerfWide = 0.003f, PierceArea = 2e-5f; // m: the laser's kerf; m2 the first hole through
    public const float HoleArea = 2 * Half * 2 * Half;
    public const float AnchorSeconds = 2f, PierceSeconds = 4f; // (the pierce at plain skin's rate; slower through harder)
    public const float PlainRate = 24f; // mm/s through plain skin: the ring in 50 s (Karl: "a 0.3 m hole in about 50 s")
    public const float BlowMm = 25f, BlowSeconds = 0.6f; // the punch: a stitch a blow (48 round the square)
    public const int MaxCuts = 32; // a body's records at most (an open hole's record is never dropped: it holds the hole's air)
    public const float CrawlReach = 0.75f; // F from this near an open hole's mouth crawls through it
    public const float CrawlSpeed = 0.35f; // m/s through the hole
    public const float CrawlFlow = 0.3f; // atm across the hole that blows a Spider back out (it waits)

    /// <summary>A layer's kerf rate (mm/s): a room's wall 36, plain skin 24, heavy plate 12, armour 6, glass 48 (it shatters at the end).</summary>
    public static float RateOf(ConstructPartDef d)
    {
        if (DesignParts.IsDesign(d))
        {
            if (DesignParts.IsArmour(d))
                return 6f;
            if (d.HasGlass)
                return 48f;
            return d.AirShell ? 36f : PlainRate;
        }
        if (d.HasGlass || d.Material == "glass")
            return 48f;
        return d.Armour >= 20 ? 6f : d.Armour >= 6 ? 12f : PlainRate;
    }

    private static readonly int[] _parts = new int[Construct.MaxParts];

    /// <summary>One layer a cut goes through: a part and its span down the tunnel (m from its start, <see cref="Before"/> off the face).</summary>
    public struct Layer
    {
        public int Part;
        public float Near, Far, Rate;
        public bool Glass;
    }

    /// <summary>The tunnel's own hole in part <paramref name="part"/>'s frame (the tunnel in the body's frame).</summary>
    public static HullHoles.Hole HoleIn(Construct c, int part, Vector3 at, Vector3 n, Vector3 up, float length)
    {
        Freeform.PartWorld(c, part, out var pos, out var rot);
        var iq = Quaternion.Conjugate(rot);
        var o = c.ToWorld(at + n * Before);
        var d = Vector3.Transform(-n, c.Rot);
        var u = Vector3.Transform(up, c.Rot);
        return HullHoles.Hole.Of(Vector3.Transform(o - pos, iq), Vector3.Transform(d, iq), Vector3.Transform(u, iq), Half, Half, length);
    }

    /// <summary>
    /// The layers a cut at <paramref name="at"/> (outer face, the body's frame; <paramref name="n"/> its outward normal, <paramref name="up"/>
    /// the square's up) goes through, nearest first, into <paramref name="into"/>: the plate it is on, every plate within
    /// <see cref="LayerGap"/> behind it, and a room's lining within <see cref="LiningGap"/> behind a ship's skin, where it stops (into the
    /// room). A part that can't be cut ends the stack there; the first one can't: none, and <paramref name="why"/> says so.
    /// </summary>
    /// <summary>How deep a band element's collider plate sits behind its skin (the Ship Designer's PlateM).</summary>
    const float BandPlate = DesignParts.PlateM;

    /// <summary>How far a tunnel runs past the last layer's back, so the hole is clear of every collider it cut.</summary>
    public const float Past = 0.03f;

    public static int Layers(Construct c, Vector3 at, Vector3 n, Vector3 up, Span<Layer> into, out float depth, out string? why)
    {
        depth = 0;
        why = null;
        if (c.Dirty)
            c.Rebuild();
        var len = Before + MaxDepth;
        var o = at + n * Before;
        var right = Vector3.Normalize(Vector3.Cross(up, n));
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        for (var k = 0; k < 8; k++)
        {
            var p = o - n * ((k & 1) * len) + right * ((k & 2) != 0 ? Half : -Half) + up * ((k & 4) != 0 ? Half : -Half);
            (lo, hi) = (Vector3.Min(lo, p), Vector3.Max(hi, p));
        }
        var m = c.PartsInBox(lo, hi, _parts);
        var count = 0;
        Span<Layer> found = stackalloc Layer[24];
        for (var j = 0; j < m; j++)
        {
            var i = _parts[j];
            ref readonly var p = ref c.Parts[i];
            if (p.Broken || p.Seg != 0 || c.Rides(i))
                continue;
            var d = c.DefOf(i);
            float near, far;
            if (DesignParts.IsDesign(d))
            {
                if (!DesignParts.CutSpan(d, HoleIn(c, i, at, n, up, len), out near, out far))
                    continue;
                // A band's skin is a thin face, but its collider is a plate PlateM deep behind it: the cut goes through that too.
                if (DesignParts.ElementOfDef(d) is { Kind: "band" })
                    far = MathF.Min(MathF.Max(far, near + BandPlate), len);
            }
            else
            {
                c.PartBounds(i, out var bmin, out var bmax);
                if (!Span(bmin, bmax, o, -n, right, up, out near, out far) || far <= 0 || near >= len)
                    continue;
                (near, far) = (MathF.Max(near, 0), MathF.Min(far, len));
            }
            var l = new Layer { Part = i, Near = near, Far = far, Rate = RateOf(d), Glass = d.HasGlass || d.Material == "glass" };
            // Nearest first (a few dozen at most: an insertion).
            var at2 = Math.Min(count, found.Length - 1);
            if (count == found.Length && found[^1].Near <= near)
                continue;
            while (at2 > 0 && found[at2 - 1].Near > near)
            {
                found[at2] = found[at2 - 1];
                at2--;
            }
            found[at2] = l;
            count = Math.Min(count + 1, found.Length);
        }
        if (count == 0 || found[0].Near > Before + 0.05f)
        {
            why = "nothing to cut there";
            return 0;
        }
        var made = 0;
        var end = 0f;
        var lining = false;
        for (var k = 0; k < count && made < into.Length; k++)
        {
            var l = found[k];
            if (made > 0)
            {
                var gap = l.Near - end;
                if (l.Near <= end || l.Far <= end + 0.005f)
                    gap = 0; // (overlapping the last: the same stack)
                if (lining || gap > (DesignParts.IsDesign(c.DefOf(l.Part)) && c.DefOf(l.Part).AirShell ? LiningGap : LayerGap))
                    break;
            }
            var d = c.DefOf(l.Part);
            var refused = l.Glass ? null : DesignParts.IsDesign(d) ? DesignParts.CutRefusal(d) : HullHoles.Refusal(HullHoles.BaseOf(d)) ?? (HullHoles.HolesOf(d).Length >= HullHoles.MaxHoles ? "cut to pieces already" : null);
            if (refused != null)
            {
                if (made == 0)
                    why = $"can't cut the {DesignParts.ShownName(d) ?? d.Name}: {refused}";
                break;
            }
            if (l.Far - Before > MaxDepth)
            {
                if (made == 0)
                    why = "too thick to cut through";
                break;
            }
            into[made++] = l;
            end = MathF.Max(end, l.Far);
            lining |= DesignParts.IsDesign(d) && d.AirShell; // (into the room: stop)
        }
        depth = MathF.Max(0.01f, end - Before);
        return made;
    }

    /// <summary>A box's span down a tunnel from <paramref name="o"/> along <paramref name="d"/>, when it meets its square at all.</summary>
    private static bool Span(Vector3 min, Vector3 max, Vector3 o, Vector3 d, Vector3 right, Vector3 up, out float near, out float far)
    {
        (near, far) = (float.MaxValue, float.MinValue);
        float r0 = float.MaxValue, r1 = float.MinValue, u0 = float.MaxValue, u1 = float.MinValue;
        for (var k = 0; k < 8; k++)
        {
            var p = new Vector3((k & 1) != 0 ? max.X : min.X, (k & 2) != 0 ? max.Y : min.Y, (k & 4) != 0 ? max.Z : min.Z) - o;
            var a = Vector3.Dot(p, d);
            var r = Vector3.Dot(p, right);
            var u = Vector3.Dot(p, up);
            (near, far) = (MathF.Min(near, a), MathF.Max(far, a));
            (r0, r1, u0, u1) = (MathF.Min(r0, r), MathF.Max(r1, r), MathF.Min(u0, u), MathF.Max(u1, u));
        }
        return r1 > -Half && r0 < Half && u1 > -Half && u0 < Half;
    }

    /// <summary>A point of the kerf's path <paramref name="mm"/> along it (the body's frame): from the top side's middle, round clockwise as the drone sees it.</summary>
    public static Vector3 PathPoint(in SpiderCut k, float mm)
    {
        var right = Vector3.Normalize(Vector3.Cross(k.Up, k.N));
        var s = Math.Clamp(mm, 0, PathMm) / 1000f; // m along
        const float side = 2 * Half;
        float x, y;
        if (s < Half) (x, y) = (s, Half);
        else if (s < Half + side) (x, y) = (Half, Half - (s - Half));
        else if (s < Half + 2 * side) (x, y) = (Half - (s - Half - side), -Half);
        else if (s < Half + 3 * side) (x, y) = (-Half, -Half + (s - Half - 2 * side));
        else (x, y) = (-Half + (s - Half - 3 * side), Half);
        return k.At + right * x + k.Up * y;
    }

    /// <summary>
    /// Server: why the tunnel can't be cut into layer part <paramref name="part"/> (its refusals and its key's length, before any work is done),
    /// or null. The cut checks every layer with this when it starts, so a fourth hole in one element isn't refused only after its ring.
    /// </summary>
    public static string? KeyRefusal(Construct c, int part, in SpiderCut k)
    {
        var d = c.DefOf(part);
        var hole = HoleIn(c, part, k.At, k.N, k.Up, Before + k.Depth + Past);
        if (DesignParts.IsDesign(d))
            return DesignParts.CutKeyRefusal(d, hole);
        var b = HullHoles.BaseOf(d);
        if (HullHoles.Refusal(b) is { } why)
            return why;
        var had = HullHoles.HolesOf(d);
        var sleeves = HullHoles.SleevesOf(d);
        if (had.Length + sleeves.Length >= HullHoles.MaxHoles)
            return "cut to pieces already";
        return HullHoles.KeyOf(b, [.. had, hole], sleeves).Length > ConstructParts.MaxRuntimeName ? "it has as many holes as its name can hold" : null;
    }

    /// <summary>
    /// Server: the ring closed on record <paramref name="k"/> of <paramref name="c"/>: the hole through every layer it goes through now, all of
    /// them or none. Every layer's cut part is made first; any refused, nothing is cut and the reason comes back. Then each part is swapped
    /// for its cut self at once (a pane among them shatters), the record's depth and compartments follow what was cut, and the service runs
    /// through it are cut (ShipNetworkState.Hit). Returns null when it went through, else why not.
    /// </summary>
    public static string? CutThrough(ConstructWorld world, Construct c, ref SpiderCut k, out int cut)
    {
        cut = 0;
        Span<Layer> layers = stackalloc Layer[8];
        var n = Layers(c, k.At, k.N, k.Up, layers, out var depth, out var why);
        if (n == 0)
            return why ?? "nothing to cut there";
        var length = Before + depth + Past;
        Span<ushort> made = stackalloc ushort[8];
        for (var i = 0; i < n; i++)
        {
            if (layers[i].Glass)
                continue;
            var part = layers[i].Part;
            var d = c.DefOf(part);
            var design = DesignParts.IsDesign(d);
            var hole = HoleIn(c, part, k.At, k.N, k.Up, length);
            if ((design ? DesignParts.WithCut(d, hole) : HullHoles.WithHole(d, hole)) is not { } holed)
                return $"the {DesignParts.ShownName(d) ?? d.Name} won't take the hole: {(design ? DesignParts.LastRefusal : HullHoles.LastRefusal) ?? "refused"}";
            made[i] = holed.Id;
        }
        for (var i = 0; i < n; i++)
        {
            var part = layers[i].Part;
            if (layers[i].Glass)
                world.DamagePart(c, part, 1e6f, out _, raw: true); // (a pane shatters: its air way opens, ShipRooms)
            else
                c.Parts[part].Def = made[i];
        }
        c.Dirty = true;
        world.StructureDirty.Add(c.Id);
        k.Depth = depth;
        (k.CompIn, k.CompOut) = Comps(c, k.At, k.N, depth);
        // (the cables, tube and rail behind the skin: at the hole's middle down its depth, and just past its far face)
        ShipNetworkState.Hit(c, c.ToWorld(k.At - k.N * (depth * 0.5f)), ShipNetworkState.HitDamage);
        ShipNetworkState.Hit(c, c.ToWorld(k.At - k.N * (depth + 0.1f)), ShipNetworkState.HitDamage);
        cut = n;
        return null;
    }

    /// <summary>Is an open record's hole clear all the way through (nothing of its body down the tunnel's middle)?</summary>
    public static bool Through(ConstructWorld world, Construct c, in SpiderCut k)
    {
        var n = Vector3.Normalize(Vector3.Transform(k.N, c.Rot));
        return !world.Raycast(c.ToWorld(k.At + k.N * 0.1f), -n, k.Depth + 0.2f, out _, only: c);
    }

    /// <summary>The air's pressure (atm) behind and in front of a cut: its compartments', or outside's.</summary>
    public static (float In, float Out) Pressures(Construct c, in SpiderCut k)
    {
        var outside = ShipRooms.Outside(c) / ShipRooms.Rho0;
        if (c.RoomAir is not { } R)
            return (outside, outside);
        return (k.CompIn >= 0 ? R.Pressure(k.CompIn) : outside, k.CompOut >= 0 ? R.Pressure(k.CompOut) : outside);
    }

    /// <summary>A cut's compartments: behind its far face and in front of its outer face (-1: outside, or a body with no rooms).</summary>
    public static (short In, short Out) Comps(Construct c, Vector3 at, Vector3 n, float depth)
    {
        if (c.RoomAir is not { } R)
            return (-1, -1);
        return ((short)R.L.CompAt(at - n * (depth + 0.08f)), (short)R.L.CompAt(at + n * 0.08f));
    }

    // ---- Records ------------------------------------------------------------------------------------------------------------------

    /// <summary>The record nearest <paramref name="at"/> (the body's frame) within <paramref name="reach"/>, or -1.</summary>
    public static int Near(Construct c, Vector3 at, float reach, bool open)
    {
        var best = -1;
        var bd = reach * reach;
        for (var i = 0; i < c.SpiderCutCount; i++)
        {
            ref readonly var k = ref c.SpiderCuts![i];
            if (k.Has(SpiderCut.Open) != open)
                continue;
            var dd = Vector3.DistanceSquared(k.At, at);
            if (dd < bd)
                (best, bd) = (i, dd);
        }
        return best;
    }

    /// <summary>A new record on <paramref name="c"/>, or -1 when it has <see cref="MaxCuts"/> already (the cut is refused).</summary>
    public static int Add(Construct c, in SpiderCut k)
    {
        c.SpiderCuts ??= new SpiderCut[MaxCuts];
        if (c.SpiderCutCount >= MaxCuts)
            return -1;
        c.SpiderCuts[c.SpiderCutCount] = k;
        c.SpiderCutsDirty = true;
        return c.SpiderCutCount++;
    }

    public static void Remove(Construct c, int i)
    {
        if (c.SpiderCuts == null || (uint)i >= (uint)c.SpiderCutCount)
            return;
        Array.Copy(c.SpiderCuts, i + 1, c.SpiderCuts, i, c.SpiderCutCount - i - 1);
        c.SpiderCutCount--;
        c.SpiderCutsDirty = true;
        ShipRooms.Wake(c);
    }

    // ---- The wire and the save -----------------------------------------------------------------------------------------------------

    public const int SendMs = 100, RefreshMs = 4000;

    private const int RecordBytes = 3 + 36 + 4 * 6 + 4;

    /// <summary>Server: a body's records as a <see cref="CBodyKind.SpiderCuts"/> message, when they changed (ten a second at most) or every few seconds for joiners. False: nothing to send.</summary>
    public static bool Write(PacketWriter w, Construct c, bool force = false)
    {
        var ms = Environment.TickCount64;
        if (!force && (c.SpiderCuts == null || ms - c.SpiderCutsSentAt < (c.SpiderCutsDirty ? SendMs : RefreshMs)))
            return false;
        if (!force && !c.SpiderCutsDirty && c.SpiderCutCount == 0)
            return false;
        (c.SpiderCutsDirty, c.SpiderCutsSentAt) = (false, ms);
        w.Begin(Msg.CBody).U8((byte)CBodyKind.SpiderCuts).U16(c.Id);
        WriteRecords(w, c, 0xFF);
        return true;
    }

    private static void WriteRecords(PacketWriter w, Construct c, byte mask)
    {
        w.U8((byte)c.SpiderCutCount);
        for (var i = 0; i < c.SpiderCutCount; i++)
        {
            ref readonly var k = ref c.SpiderCuts![i];
            w.U8((byte)(k.Flags & mask)).U8(k.Owner).U8(k.Heat).Vec(k.At).Vec(k.N).Vec(k.Up);
            w.F32(k.Depth).F32(k.Rate).F32(k.Anchor).F32(k.Pierce).F32(k.Ring).F32(k.Kerf);
            w.U16((ushort)k.CompIn).U16((ushort)k.CompOut);
        }
    }

    /// <summary>Reads <see cref="WriteRecords"/>'s bytes into <paramref name="c"/> (null: read past). Bad values are refused.</summary>
    private static void ReadRecords(ref PacketReader r, Construct? c)
    {
        int n = r.U8();
        if (n > MaxCuts || !r.Has(n * RecordBytes))
            throw new MalformedPacketException($"{n} spider cuts");
        if (c != null)
        {
            c.SpiderCuts ??= new SpiderCut[MaxCuts];
            c.SpiderCutCount = 0;
        }
        for (var i = 0; i < n; i++)
        {
            var k = new SpiderCut { Flags = r.U8(), Owner = r.U8(), Heat = r.U8(), At = r.Vec(), N = r.Vec(), Up = r.Vec() };
            (k.Depth, k.Rate, k.Anchor, k.Pierce, k.Ring, k.Kerf) = (r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32());
            (k.CompIn, k.CompOut) = ((short)r.U16(), (short)r.U16());
            if (!float.IsFinite(k.At.X + k.At.Y + k.At.Z + k.Depth + k.Rate + k.Ring + k.Kerf) || k.N.LengthSquared() is < 0.8f or > 1.2f || k.Up.LengthSquared() is < 0.8f or > 1.2f)
                continue; // (a bad record: left out)
            (k.Depth, k.Rate, k.Ring, k.Kerf) = (Math.Clamp(k.Depth, 0, MaxDepth), Math.Clamp(k.Rate, 0.1f, 100f), Math.Clamp(k.Ring, 0, PathMm), Math.Clamp(k.Kerf, 0, HoleArea));
            (k.Anchor, k.Pierce) = (Math.Clamp(k.Anchor, 0, 1), Math.Clamp(k.Pierce, 0, 1));
            if (c != null)
                c.SpiderCuts![c.SpiderCutCount++] = k;
        }
    }

    /// <summary>Client: a <see cref="CBodyKind.SpiderCuts"/> message after its kind byte.</summary>
    public static void Read(ref PacketReader r, ConstructWorld world)
    {
        var c = world.Get(r.U16());
        ReadRecords(ref r, c);
        if (c != null)
            Seen++;
    }

    /// <summary>Client: messages read (the check's count).</summary>
    public static int Seen;

    /// <summary>The bytes a save keeps (the SPCT block: a version byte, then the wire's records), or null when the body has none.</summary>
    public static byte[]? SaveBytes(Construct c)
    {
        if (c.SpiderCutCount == 0)
            return null;
        var w = new PacketWriter(8 + c.SpiderCutCount * RecordBytes);
        w.U8(1);
        WriteRecords(w, c, unchecked((byte)~(SpiderCut.Active | SpiderCut.Anchoring | SpiderCut.Paused))); // (a save is never mid-cut: nobody holds the trigger in it; the cut waits where it was)
        return w.Span.ToArray();
    }

    /// <summary>A saved body's records back (<see cref="SaveBytes"/>); bytes that don't read leave none, with a log line.</summary>
    public static void Load(Construct c, byte[] bytes)
    {
        try
        {
            var r = new PacketReader(bytes);
            if (r.U8() != 1)
                throw new MalformedPacketException("an unknown version");
            ReadRecords(ref r, c);
            ShipRooms.Wake(c);
        }
        catch (MalformedPacketException ex)
        {
            c.SpiderCutCount = 0;
            Console.WriteLine($"[save] spider cuts on body {c.Id} left out: {ex.Message}");
        }
    }

    // ---- The crawl ------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The crawl's three legs through open hole <paramref name="k"/> (the body's frame) for a drone with its feet at <paramref name="feet"/>
    /// facing <paramref name="fwd"/>: to the mouth, through to past the far face, and back along the inner face onto it, feet first.
    /// ConstructRide.StartCrawl walks them.
    /// </summary>
    public static void CrawlPath(in SpiderCut k, Vector3 feet, Vector3 fwd, out Vector3 mouth, out Vector3 through, out Vector3 landing)
    {
        var f = fwd - k.N * Vector3.Dot(fwd, k.N);
        if (f.LengthSquared() < 1e-4f)
            f = k.Up;
        f = Vector3.Normalize(f);
        mouth = k.At + k.N * 0.02f;
        through = k.At - k.N * (k.Depth + 0.1f);
        landing = k.At - k.N * (k.Depth + 0.02f) - f * 0.32f; // (curled under: it comes out walking back the way it came, on the inside)
    }
}
