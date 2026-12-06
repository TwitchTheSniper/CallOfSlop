using System.Numerics;
namespace CallOfSlop;

/// <summary>
/// A dent in a design body's hull skin (docs/sandbox/constructs/damage-look.md, brief 2): where a big round or a blast pushed the skin
/// along its way, inward where it went in and outward where it came out. In the body's rest frame (where its design mesh is merged), on
/// the wire's steps, so every PC draws the same. Looks only: no collider, room, air or light bake changes.
/// </summary>
public struct HullDent
{
    public Vector3 Pos; // its middle on the skin (body rest frame, on 2 cm steps)
    public Vector3 Dir; // the way the skin is pushed (the round's way: in at an entry, out at an exit; unit)
    public float Radius; // m, its width out from the middle (1 cm steps)
    public float Depth; // m, how far its middle is pushed (1 mm steps)
    public bool Out; // an exit's bulge (capped at HullDents.MaxOut); false: pushed in (HullDents.MaxIn)
    public byte Hits; // hits taken into it (a blast counts 3): how hard its plates were worked loose (ConstructRenderPlates.cs)
}

public sealed partial class Construct
{
    /// <summary>Its hull dents (HullDents.cs), <see cref="DentCount"/> of them; null until the first.</summary>
    public HullDent[]? Dents;
    public int DentCount;

    /// <summary>Bumped with each change to <see cref="Dents"/> (the renderer remakes the bands they touch).</summary>
    public int DentStamp;

    /// <summary>Server: its dents changed since the clients were last told.</summary>
    public bool DentStale;
}

public sealed partial class ConstructWorld
{
    /// <summary>Does this world make dents from its hits (the server's: a client takes them from the wire, CBodyKind.Dents)?</summary>
    public bool DentsMade;
}

public static class HullDents
{
    public const int MaxPerBody = 64;
    public const int Bytes = 11; // a dent on the wire and in a save: 3 x i16 place, u16 way, u8 radius, u8 depth and out, u8 hits

    /// <summary>How far a dent pushes the skin in (m) at most: less than the plate behind it (DesignParts.PlateM), so nothing reaches a room.</summary>
    public const float MaxIn = 0.045f;

    /// <summary>...and out (an exit's bulge), all dents on a spot together.</summary>
    public const float MaxOut = 0.06f;

    /// <summary>The struck spot's radius (ConstructWorld.HitSize) a round needs to dent the skin; a blast always does.</summary>
    public const float RoundFrom = 0.06f;

    /// <summary>Turned off for a check or by --no-dents.</summary>
    public static bool On = true;

    /// <summary>
    /// Server: a hit on part <paramref name="part"/> (ConstructWorld.AddHit's, the world point <paramref name="at"/> and the round's way
    /// <paramref name="dir"/>) dents the skin when it is big enough and the part is a still hull band. Merged into a dent close by.
    /// </summary>
    public static void FromHit(Construct c, int part, Vector3 at, Vector3 dir, float size, HitKind kind, bool exit)
    {
        if (!On || part < 0 || part >= c.PartCount)
            return;
        ref var p = ref c.Parts[part];
        if (!DesignParts.IsBand(p.D) || c.MoveSeg(p.Seg) != 0)
            return;
        if (kind == HitKind.Round && size < RoundFrom)
            return;
        // Its radius and depth from the hit: a round's dent a few times its hole, a blast's about its sooted spot.
        var radius = kind switch
        {
            HitKind.Blast => Math.Clamp(size * 0.9f, 0.15f, 2.5f),
            HitKind.Bore => Math.Clamp(size * 2.4f, 0.1f, 2.5f),
            _ => Math.Clamp(size * (exit ? 3.2f : 2.6f), 0.1f, 1.2f),
        };
        var depth = MathF.Min(radius * (kind == HitKind.Blast ? 0.1f : 0.16f), exit ? MaxOut : MaxIn);
        // To the body's rest frame (as ConstructRender.AddLook places the band's look).
        c.WorldFrame(p.Seg, out var wq, out var wt);
        var iq = Quaternion.Conjugate(wq);
        c.RestPose(p.Seg, out var sq, out var st);
        var pos = st + Vector3.Transform(Vector3.Transform(at - wt, iq), sq);
        var way = Vector3.Transform(Vector3.Transform(dir, iq), sq);
        if (way.LengthSquared() < 1e-8f)
            return;
        Add(c, pos, Vector3.Normalize(way), radius, depth, exit, kind == HitKind.Blast ? 3 : 1);
    }

    /// <summary>Server: a dent added to <paramref name="c"/>, merged into one close by that pushes the same way, or into the nearest when it has its fill.</summary>
    public static void Add(Construct c, Vector3 pos, Vector3 dir, float radius, float depth, bool exit, int hits = 1)
    {
        c.Dents ??= new HullDent[MaxPerBody];
        int best = -1;
        var bestD = float.MaxValue;
        for (var k = 0; k < c.DentCount; k++)
        {
            ref var d = ref c.Dents[k];
            var dd = Vector3.DistanceSquared(d.Pos, pos);
            var near = 0.5f * MathF.Max(d.Radius, radius);
            if (d.Out == exit && Vector3.Dot(d.Dir, dir) > 0.7f && dd < near * near && dd < bestD)
                (best, bestD) = (k, dd);
        }
        if (best < 0 && c.DentCount == MaxPerBody)
            for (var k = 0; k < c.DentCount; k++)
                if (c.Dents[k].Out == exit && Vector3.DistanceSquared(c.Dents[k].Pos, pos) is var dd && dd < bestD)
                    (best, bestD) = (k, dd); // (full: the nearest that pushes the same way takes it)
        if (best < 0 && c.DentCount == MaxPerBody)
            return;
        var dent = new HullDent { Pos = pos, Dir = dir, Radius = radius, Depth = depth, Out = exit, Hits = (byte)Math.Clamp(hits, 1, 255) };
        if (best >= 0)
        {
            // Deeper and a little wider with each, as far as its caps.
            ref var d = ref c.Dents[best];
            var cap = exit ? MaxOut : MaxIn;
            d.Radius = MathF.Min(MathF.Max(d.Radius, radius) * 1.08f, MathF.Max(d.Radius, radius) * 1.6f);
            d.Depth = MathF.Min(d.Depth + depth * 0.5f, MathF.Min(d.Radius * 0.2f, cap));
            d.Hits = (byte)Math.Min(255, d.Hits + hits);
            dent = d;
            Quantise(ref dent);
            d = dent;
        }
        else
        {
            Quantise(ref dent);
            c.Dents[c.DentCount++] = dent;
        }
        c.DentStamp++;
        c.DentStale = true;
    }

    /// <summary>
    /// Server: the dents in a box (the body's rest frame) taken away, and with them the loose plates they worked (ConstructRenderPlates.cs):
    /// the hook for a later repair (Sean, 2026-12-06: look first, repair later). Sent and saved as any change to the list. The count taken.
    /// </summary>
    public static int Clear(Construct c, Vector3 lo, Vector3 hi)
    {
        if (c.Dents == null)
            return 0;
        var kept = 0;
        for (var k = 0; k < c.DentCount; k++)
        {
            ref readonly var d = ref c.Dents[k];
            if (Vector3.Clamp(d.Pos, lo, hi) != d.Pos)
                c.Dents[kept++] = d;
        }
        var taken = c.DentCount - kept;
        if (taken == 0)
            return 0;
        c.DentCount = kept;
        c.DentStamp++;
        c.DentStale = true;
        return taken;
    }

    /// <summary>To the wire's steps (so the server draws what its clients do).</summary>
    private static void Quantise(ref HullDent d)
    {
        Span<byte> b = stackalloc byte[Bytes];
        Pack(d, b);
        d = Unpack(b);
    }

    private static short Step(float v, float step) => (short)Math.Clamp(MathF.Round(v / step), short.MinValue, short.MaxValue);

    public static void Pack(in HullDent d, Span<byte> b)
    {
        var x = Step(d.Pos.X, 0.02f);
        var y = Step(d.Pos.Y, 0.02f);
        var z = Step(d.Pos.Z, 0.02f);
        (b[0], b[1], b[2], b[3], b[4], b[5]) = ((byte)x, (byte)(x >> 8), (byte)y, (byte)(y >> 8), (byte)z, (byte)(z >> 8));
        var o = Oct(d.Dir);
        (b[6], b[7]) = ((byte)o, (byte)(o >> 8));
        b[8] = (byte)Math.Clamp(MathF.Round(d.Radius * 100f), 1, 255);
        b[9] = (byte)(Math.Clamp((int)MathF.Round(d.Depth * 1000f), 0, 127) | (d.Out ? 128 : 0)); // (mm, the top bit an exit's)
        b[10] = d.Hits;
    }

    public static HullDent Unpack(ReadOnlySpan<byte> b) => new()
    {
        Pos = new Vector3((short)(b[0] | b[1] << 8), (short)(b[2] | b[3] << 8), (short)(b[4] | b[5] << 8)) * 0.02f,
        Dir = UnOct((ushort)(b[6] | b[7] << 8)),
        Radius = b[8] / 100f,
        Depth = (b[9] & 127) / 1000f,
        Out = b[9] >= 128,
        Hits = b.Length > 10 ? b[10] : (byte)1,
    };

    /// <summary>A unit vector in two bytes (octahedral).</summary>
    private static ushort Oct(Vector3 v)
    {
        v /= MathF.Abs(v.X) + MathF.Abs(v.Y) + MathF.Abs(v.Z);
        var p = new Vector2(v.X, v.Y);
        if (v.Z < 0)
            p = new Vector2((1 - MathF.Abs(p.Y)) * (p.X >= 0 ? 1 : -1), (1 - MathF.Abs(p.X)) * (p.Y >= 0 ? 1 : -1));
        var u = (int)Math.Clamp(MathF.Round((p.X * 0.5f + 0.5f) * 255f), 0, 255);
        var w = (int)Math.Clamp(MathF.Round((p.Y * 0.5f + 0.5f) * 255f), 0, 255);
        return (ushort)(u | w << 8);
    }

    private static Vector3 UnOct(ushort o)
    {
        var p = new Vector2((o & 255) / 255f * 2 - 1, (o >> 8) / 255f * 2 - 1);
        var v = new Vector3(p.X, p.Y, 1 - MathF.Abs(p.X) - MathF.Abs(p.Y));
        if (v.Z < 0)
            (v.X, v.Y) = ((1 - MathF.Abs(p.Y)) * (p.X >= 0 ? 1 : -1), (1 - MathF.Abs(p.X)) * (p.Y >= 0 ? 1 : -1));
        return Vector3.Normalize(v);
    }

    /// <summary>Server ticks between sends of the bodies whose dents changed.</summary>
    public const int SendEvery = 15;

    /// <summary>Server: one body's dents (the whole list): u16 body, u8 n, <see cref="Bytes"/> each. False: none, or nothing new when <paramref name="stale"/>.</summary>
    public static bool Write(PacketWriter w, Construct c, bool stale)
    {
        if (stale ? !c.DentStale : c.DentCount == 0)
            return false; // (a body cleared to none is still sent once, so its clients clear too)
        if (stale)
            c.DentStale = false;
        w.Begin(Msg.CBody).U8((byte)CBodyKind.Dents).U16(c.Id).U8((byte)c.DentCount);
        Span<byte> b = stackalloc byte[Bytes];
        for (var k = 0; k < c.DentCount; k++)
        {
            Pack(c.Dents![k], b);
            for (var j = 0; j < Bytes; j++)
                w.U8(b[j]);
        }
        return true;
    }

    /// <summary>Client: a body's dents from the server.</summary>
    public static void Read(ref PacketReader r, ConstructWorld world)
    {
        var c = world.Get(r.U16());
        int n = r.U8();
        Span<byte> b = stackalloc byte[Bytes];
        if (c != null)
            c.Dents ??= new HullDent[MaxPerBody];
        for (var k = 0; k < n; k++)
        {
            for (var j = 0; j < Bytes; j++)
                b[j] = r.U8();
            if (c != null && k < MaxPerBody)
                c.Dents![k] = Unpack(b);
        }
        if (c != null)
        {
            c.DentCount = Math.Min(n, MaxPerBody);
            c.DentStamp++;
        }
    }

    /// <summary>Its dents for a save (the DENT block): a version byte, u8 n, <see cref="Bytes"/> each; null when it has none.</summary>
    public static byte[]? SaveBytes(Construct c)
    {
        if (c.DentCount == 0 || c.Dents == null)
            return null;
        var o = new byte[2 + c.DentCount * Bytes];
        (o[0], o[1]) = (2, (byte)c.DentCount);
        for (var k = 0; k < c.DentCount; k++)
            Pack(c.Dents[k], o.AsSpan(2 + k * Bytes, Bytes));
        return o;
    }

    public static void LoadBytes(Construct c, byte[]? b)
    {
        if (b == null || b.Length < 2 || b[0] is not (1 or 2))
            return;
        var size = b[0] == 1 ? 10 : Bytes; // (version 1, 2026-12-06: no hits byte)
        var n = Math.Min(Math.Min((int)b[1], MaxPerBody), (b.Length - 2) / size);
        c.Dents = new HullDent[MaxPerBody];
        for (var k = 0; k < n; k++)
            c.Dents[k] = Unpack(b.AsSpan(2 + k * size, size));
        c.DentCount = n;
        c.DentStamp++;
        c.DentStale = true;
    }
}
