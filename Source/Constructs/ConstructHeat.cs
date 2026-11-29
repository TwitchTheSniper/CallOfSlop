using System.Numerics;

namespace CallOfSlop;

public sealed partial class Construct
{
    /// <summary>
    /// How hot each side of the body's skin is from the air it meets (K over the air's own), its six faces in the body's frame: +X, -X,
    /// +Y, -Y, +Z, -Z (<see cref="ReentryHeat"/>). Null until it first heats.
    /// </summary>
    public float[]? HeatFaces;

    /// <summary>The way the air meets the body (its frame, unit: the way it moves through the air), and when its heat was last stepped (s).</summary>
    public Vector3 HeatFlow;
    public double HeatAt = -1;

    /// <summary>
    /// How much of its cladding each side has lost to heat (0 to 1, the same six sides; <see cref="ReentryHeat"/>): its plates go one by one
    /// as it rises (DesignParts.CladTag's step), and past 1 the hull under that side burns. Null: none lost. Every peer holds the server's
    /// (CBodyKind.Clad), and a save keeps it.
    /// </summary>
    public float[]? CladWear;

    /// <summary>Server: its wear changed since the clients were last told (as bytes: <see cref="CladSent"/>).</summary>
    public bool CladStale;
    internal byte[]? CladSent;

    /// <summary>Its heat is stepped by the server's tick (the host draws it as it is, and doesn't step it again a frame).</summary>
    public bool HeatServer;

    // Which sides carry plates (a bit a side), as worked out at StructStamp CladStamp (ReentryHeat.Faces).
    internal byte CladFaces;
    internal int CladStamp = int.MinValue, CladBands;
}

/// <summary>
/// Reentry heat (landing and orbit atmosphere step 6, Karl 2026-11-29: SCALED for these small worlds). At their orbital speeds (350 to
/// 620 m/s) real air would warm a hull by under 200 K and never make it glow, so heat is worked out as if a body went
/// <see cref="SpeedScale"/> times as fast past <see cref="FloorSpeed"/> (so no plane or hovering ship ever glows, and an orbital entry
/// that isn't braked does): its stagnation rise v^2 / 2 cp, taken in by how thick the air is (thin air at the edge of space heats slowly),
/// on each face of the body by how squarely it meets the flow. Each face eases to that (fast up, slow down as it radiates). One step a
/// tick on the server (<see cref="ServerStep"/>, which wears the cladding and burns the hull) and a frame for a ship a joined client
/// draws, from its speed through the air (the glow: Renderer.Design.cs).
/// </summary>
public static class ReentryHeat
{
    /// <summary>Heat is worked out as if a body went this many times its speed past <see cref="FloorSpeed"/> (m/s).</summary>
    public const float SpeedScale = 4.5f, FloorSpeed = 240f;

    /// <summary>The air's heat capacity (J/kg K): a stagnation point warms by v^2 / 2 cp.</summary>
    public const float Cp = 1005f;

    /// <summary>How fast a face eases to its heat while heating (a second, at full air), and how fast it cools.</summary>
    public const float HeatIn = 0.5f, CoolOut = 0.07f;

    /// <summary>Air this thick (of sea level's) heats a face as fast as it gets; thinner air, by its square root.</summary>
    public const float FullAir = 0.2f;

    /// <summary>Over this heat (K) a face starts to glow dull red; at <see cref="GlowFull"/> it is at its brightest, orange-white.</summary>
    public const float GlowFrom = 550f, GlowFull = 1500f;

    /// <summary>A check's stand-in speed (m/s, the window tool's "reentry"): every body's heat worked out as if it fell belly first at it. 0: off.</summary>
    public static float TestSpeed;

    private static readonly Vector3[] Normals = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];

    /// <summary>The heat a face that meets the flow head on settles to at this speed through air this thick (K).</summary>
    public static float StagnationRise(float speed, float air)
    {
        var v = MathF.Max(speed - FloorSpeed, 0f) * SpeedScale;
        return v * v / (2f * Cp) * Intake(air);
    }

    private static float Intake(float air) => air <= 0f ? 0f : MathF.Min(1f, MathF.Sqrt(air / FullAir));

    /// <summary>
    /// Steps <paramref name="c"/>'s face heats to <paramref name="now"/> (s), from <paramref name="vel"/> (its speed through the air, world)
    /// and its turn <paramref name="rot"/>. Nothing (and no allocation) while it is cold and slow, or off a world with air.
    /// </summary>
    public static void Step(Construct c, Vector3 vel, Quaternion rot, double now)
    {
        var dt = c.HeatAt < 0 ? 0f : (float)Math.Clamp(now - c.HeatAt, 0, 0.25);
        c.HeatAt = now;
        if (TestSpeed > 0f)
            vel = -ConstructPhysics.HoldUp(c.WorldCom) * TestSpeed;
        var speed = vel.Length();
        var air = speed > FloorSpeed && World.Map.Planetoid != null ? ConstructAir.AirShare(c.WorldCom) : 0f;
        var rise = StagnationRise(speed, air);
        if (c.HeatFaces == null)
        {
            if (rise <= 1f)
                return;
            c.HeatFaces = new float[6]; // (once, the first time it heats)
        }
        if (dt <= 0f)
            return;
        var flow = speed > 1f ? Vector3.Transform(vel / speed, Quaternion.Conjugate(rot)) : c.HeatFlow;
        if (speed > 1f)
            c.HeatFlow = flow;
        var take = 1f - MathF.Exp(-dt * HeatIn * MathF.Max(Intake(air), 0.15f));
        var lose = 1f - MathF.Exp(-dt * CoolOut);
        for (var k = 0; k < 6; k++)
        {
            var meet = MathF.Max(Vector3.Dot(Normals[k], flow), 0f);
            var target = rise * meet * MathF.Sqrt(meet); // (a face square on takes it all; one the flow runs along, little)
            ref var h = ref c.HeatFaces[k];
            h += (target - h) * (target > h ? take : lose);
            if (h < 0.5f)
                h = 0f;
        }
    }

    /// <summary>A face over this heat (K) wears its cladding, and a bare one burns its hull; at <see cref="WearFrom"/> + <see cref="WearSpan"/> at full rate.</summary>
    public const float WearFrom = 800f, WearSpan = 700f;

    /// <summary>Seconds at full rate to strip a side's cladding; and the share of a hull band's health a second a bare side facing it square loses at full rate.</summary>
    public const float CladLife = 25f, HullBurn = 0.03f;

    /// <summary>Server ticks between burns of the hull (the bands' damage is dealt this often, its whole interval's worth).</summary>
    public const int BurnEvery = 12;

    /// <summary>Server ticks between sends of the bodies whose wear changed (CBodyKind.Clad).</summary>
    public const int SendEvery = 15;

    /// <summary>
    /// Server, each tick: every design body's heat stepped on the world's clock (<paramref name="clock"/>, s), then its cladding worn and its
    /// bare hull burnt where a side is over <see cref="WearFrom"/>. Nothing allocates for a body that never heats.
    /// </summary>
    public static void ServerStep(ConstructWorld world, double clock, float dt, long tick)
    {
        var bodies = world.Bodies;
        for (var b = 0; b < bodies.Count; b++)
        {
            var c = bodies[b];
            if (!c.HasDesign || c.PartCount == 0 || c.HaulRec != 0 || c.HaulEscort)
                continue; // (a station's haulers and escorts: posed at their route's pace, never flown through air by anyone)
            c.HeatServer = true;
            if (c.CladWear != null && c.CladStamp != c.StructStamp)
                Faces(c); // (new hull bands fitted: fresh cladding, Faces)
            Step(c, c.Vel, c.Rot, clock);
            if (c.HeatFaces is not { } heat || Hottest(c) <= WearFrom)
                continue;
            var faces = Faces(c);
            var burnNow = (tick + c.Id) % BurnEvery == 0;
            for (var k = 0; k < 6; k++)
            {
                var over = Math.Clamp((heat[k] - WearFrom) / WearSpan, 0f, 1.5f);
                if (over <= 0f)
                    continue;
                if ((faces & 1 << k) != 0 && (c.CladWear == null || c.CladWear[k] < 1f))
                {
                    c.CladWear ??= new float[6]; // (once, the first time its cladding wears)
                    c.CladWear[k] = MathF.Min(1f, c.CladWear[k] + over * dt / CladLife);
                    c.CladSent ??= new byte[6];
                    c.CladStale |= Byte(c.CladWear[k]) != c.CladSent[k];
                    continue; // (the plates take it: the hull under them burns once they are gone)
                }
                if (burnNow)
                    Burn(world, c, k, over * dt * BurnEvery);
            }
        }
    }

    /// <summary>A side's wear as the wire and the save hold it.</summary>
    public static byte Byte(float wear) => (byte)Math.Clamp(MathF.Round(wear * 255f), 0, 255);

    /// <summary>
    /// Which sides of <paramref name="c"/> carry cladding plates: a bit a side (its parts' looks, turned to the body), kept to its structure.
    /// A structure change that adds hull bands while it is cool (bands fitted again after a burn) gives it fresh cladding: its wear is
    /// cleared (a merge review, 2026-11-29: wear only rose, so a rebuilt side came back already stripped). A piece broken off keeps its own.
    /// </summary>
    public static byte Faces(Construct c)
    {
        if (c.CladStamp == c.StructStamp)
            return c.CladFaces;
        byte f = 0;
        var bands = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (!c.Parts[i].Broken && DesignParts.IsBand(c.Parts[i].D))
                bands++;
        if (c.CladStamp != int.MinValue && bands > c.CladBands && Hottest(c) <= WearFrom && c.CladWear is { } worn)
        {
            Array.Clear(worn);
            c.CladSent ??= new byte[6];
            c.CladStale = true;
        }
        c.CladBands = bands;
        for (var i = 0; i < c.PartCount; i++)
            if (DesignParts.LookOf(c.Parts[i].D) is { CladFaces: not 0 } l)
            {
                var q = Rot24.Quat(c.Parts[i].Rot);
                for (var k = 0; k < 6; k++)
                    if ((l.CladFaces & 1 << k) != 0)
                        f |= (byte)(1 << DesignParts.FaceOf(Vector3.Transform(DesignParts.FaceNormal(k), q)));
            }
        (c.CladFaces, c.CladStamp) = (f, c.StructStamp);
        return f;
    }

    /// <summary>
    /// The hull bands' skin facing side <paramref name="k"/> burns (raw damage: no armour stops heat), each by how much of it faces that
    /// side, <paramref name="share"/> of a full second's <see cref="HullBurn"/> at full rate.
    /// </summary>
    private static void Burn(ConstructWorld world, Construct c, int k, float share)
    {
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            if (p.Broken || p.Health <= 0 || !DesignParts.IsBand(p.D) || DesignParts.LookOf(p.D) is not { SkinFaces: { } sides })
                continue;
            var inPart = Vector3.Transform(DesignParts.FaceNormal(k), Quaternion.Conjugate(Rot24.Quat(p.Rot)));
            var facing = 0f;
            for (var j = 0; j < 6; j++)
                facing += sides[j] * MathF.Max(0f, Vector3.Dot(DesignParts.FaceNormal(j), inPart));
            if (facing > 0.02f)
                world.DamagePart(c, i, p.D.Health * HullBurn * share * facing, out _, raw: true);
        }
    }

    /// <summary>A piece broken off <paramref name="from"/> keeps its heat and its worn cladding (the same frame: a piece keeps its body's turn).</summary>
    public static void Inherit(Construct from, Construct piece)
    {
        if (from.HeatFaces is { } h)
        {
            piece.HeatFaces = (float[])h.Clone();
            (piece.HeatFlow, piece.HeatAt) = (from.HeatFlow, from.HeatAt);
        }
        if (from.CladWear is { } w)
        {
            piece.CladWear = (float[])w.Clone();
            piece.CladSent = new byte[6];
            piece.CladStale = true;
        }
    }

    /// <summary>Server: the bodies whose wear changed (CBodyKind.Clad): u8 count, then u16 body and six bytes each, from body <paramref name="from"/>; returns where the next packet starts.</summary>
    public static int Write(PacketWriter w, ConstructWorld world, int from)
    {
        w.Begin(Msg.CBody).U8((byte)CBodyKind.Clad);
        var countAt = w.Length;
        w.U8(0);
        var n = 0;
        var i = from;
        for (; i < world.Bodies.Count && n < 200; i++)
        {
            var c = world.Bodies[i];
            if (!c.CladStale || c.CladWear is not { } wear)
                continue;
            c.CladStale = false;
            c.CladSent ??= new byte[6];
            w.U16(c.Id);
            for (var k = 0; k < 6; k++)
                w.U8(c.CladSent[k] = Byte(wear[k]));
            n++;
        }
        w.PatchU8(countAt, (byte)n);
        return n > 0 || i < world.Bodies.Count ? i : -1;
    }

    /// <summary>Server: one body's wear to a joiner (after its Full). False: it has none.</summary>
    public static bool WriteOne(PacketWriter w, Construct c)
    {
        if (c.CladWear is not { } wear)
            return false;
        w.Begin(Msg.CBody).U8((byte)CBodyKind.Clad).U8(1).U16(c.Id);
        for (var k = 0; k < 6; k++)
            w.U8(Byte(wear[k]));
        return true;
    }

    /// <summary>Client: the server's wear for the bodies named.</summary>
    public static void Read(ref PacketReader r, ConstructWorld world)
    {
        int n = r.U8();
        for (var j = 0; j < n; j++)
        {
            var id = r.U16();
            var c = world.Get(id);
            if (c != null)
                c.CladWear ??= new float[6];
            for (var k = 0; k < 6; k++)
            {
                var b = r.U8();
                if (c != null)
                    c.CladWear![k] = b / 255f;
            }
        }
    }

    /// <summary>The hottest face of <paramref name="c"/> (K over the air), 0 when it has never heated.</summary>
    public static float Hottest(Construct c)
    {
        if (c.HeatFaces is not { } f)
            return 0f;
        var m = 0f;
        for (var k = 0; k < 6; k++)
            m = MathF.Max(m, f[k]);
        return m;
    }
}
