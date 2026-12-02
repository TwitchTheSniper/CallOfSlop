using System.Numerics;

namespace CallOfSlop;

/// <summary>What a snapshot carries for one player every time ("fast" fields: movement, aim, health, weapon in hand).</summary>
public struct SnapPlayer
{
    public byte Id;
    public Vector3 Position, Velocity;
    public float Yaw, Pitch;
    public byte Health;
    public bool Alive, Grounded;
    public Stance Stance;
    public byte Weapon, Boost, MantleTicks;
    public Vector3 MantleTo;
    public byte Shield; // Last Stand shield charges left (0-3)
    public bool Regen; // health regenerating
    public bool Lamp; // Sandbox: the flashlight is on (protocol 546; GameSandboxFlashlight.cs)
    public uint Blood; // blood marks: hit parts, generation, last hit direction (BloodMarks; protocol 33)
    public ushort SeatBody; // Sandbox: sitting in this construct (0: not); Yaw is then the look relative to the seat (protocol 80)
    public ushort SeatPart;
    public ushort RideBody; // Sandbox: riding this construct, feet at RideLocal in its segment RideSeg's frame (protocol 102; ConstructRide.cs)
    public byte RideSeg;
    public Vector3 RideLocal;
    public Vector3 RideUp; // contraption space: their up in its rest frame (protocol 130; zero: not; ConstructRideMove.cs)
    public ushort RideLadder; // climbing this ladder (a part of RideBody) + 1 (protocol 345; 0: not on one; ConstructRideLadder.cs)
    public bool Noclip; // Sandbox: flying with no collision (protocol 126; NoclipMove.cs)
    public bool NoclipHold; // creative: out of noclip in a construct's frame, held still while the server finds a floor inside (ConstructRideInterior.cs; ride kind 246)
    public byte Canopy; // Sandbox: open or burning (protocol 176; PilotGear.cs)
}

/// <summary>Fields that rarely change ("slow"): score, loadout, attachments and perks. Sent when they change, and on a slow rotation.</summary>
public struct SnapSlow : IEquatable<SnapSlow>
{
    public byte Id;
    public ushort Kills, Deaths;
    public byte Primary, Secondary;
    public uint PrimaryKit, SecondaryKit;
    public PerkSet Perks;

    // The server compares every player's slow fields with the last ones sent, each snapshot. Without this, Equals is
    // ValueType.Equals(object): it boxes both sides and reads the fields through reflection (about 300 bytes of garbage
    // per player per snapshot, most of a server tick's allocations).
    public readonly bool Equals(SnapSlow o) =>
        Id == o.Id && Kills == o.Kills && Deaths == o.Deaths && Primary == o.Primary && Secondary == o.Secondary
        && PrimaryKit == o.PrimaryKit && SecondaryKit == o.SecondaryKit && Perks == o.Perks;

    public override readonly bool Equals(object? obj) => obj is SnapSlow o && Equals(o);

    public override readonly int GetHashCode() =>
        HashCode.Combine(HashCode.Combine(Id, Kills, Deaths, Primary, Secondary), PrimaryKit, SecondaryKit, Perks);
}

/// <summary>The recipient's own movement at full precision (prediction reconciles against it exactly), plus its slow fields.</summary>
public struct SnapOwn
{
    public Vector3 Position, Velocity, MantleTo;
    public bool Mantling;
    public SnapSlow Slow;
    public bool Ride; // the ride state follows (protocol 102): riding a construct, or just off one (its momentum)
    public ushort RideBody;
    public byte RideSeg, RideAir, RideClimb, RideFree, RideGrip; // RideGrip: a grip face's up axis (0: none; else 1 + axis * 2 + (negative ? 1 : 0))
    public byte RideOn; // contraption space: the moving segment carrying them in the body's frame (protocol 325; ConstructRideMove.cs)
    public Vector3 RideLocal, RideClimbTo;
    public byte RideLadder; // a ladder's climb (protocol 345; ConstructRideLadder.cs): its flags, the ladder, and the later legs' ends
    public ushort RideLadderPart;
    public Vector3 RideClimbNext, RideClimbLast;
    public Vector3 RideUp, RideVel; // contraption space (protocol 130): their up and own velocity in the frame (ConstructRideMove.cs)
    public Vector3 Felt; // the pull they feel, world axes (protocol 449: the felt-g readout, UiVitalsPanel.cs)
    public bool RideFeltOn; // ship gravity (protocol 444): the pull they feel in the frame, the server's, for the replay (ShipGravity.cs)
    public byte Cling; // a clinging frame's grip state (protocol 522: ConstructRideCling.cs)
    public Vector3 RideFelt;
    public bool Worn; // what they wear follows (PilotGear.cs)
    public byte Gear, Canopy, GearDelay;
    public ushort JetFuel;
    public bool GearJump;
}

/// <summary>The per-recipient header of every snapshot packet.</summary>
public struct SnapHeader
{
    public uint Tick, AckSeq;
    public MatchPhase Phase;
    public float TimeLeft;
    public byte Winner;
    public byte Part, Parts; // this packet is part Part (0-based) of Parts for the tick
    public PlayerMask Present; // bit per player id: who is in the game (anyone else is gone)
}

/// <summary>A bit per player id (0 to 255): who is in the game. On the wire as a word count and that many 64-bit words (protocol 210).</summary>
public struct PlayerMask : IEquatable<PlayerMask>
{
    public ulong W0, W1, W2, W3;

    public readonly bool Has(int id) => id is >= 0 and < 256 && ((id >> 6) switch { 0 => W0, 1 => W1, 2 => W2, _ => W3 } & (1UL << (id & 63))) != 0;

    public void Set(int id)
    {
        var bit = 1UL << (id & 63);
        switch (id >> 6)
        {
            case 0: W0 |= bit; break;
            case 1: W1 |= bit; break;
            case 2: W2 |= bit; break;
            case 3: W3 |= bit; break;
        }
    }

    /// <summary>Words the wire needs (the highest one with a bit, at least one).</summary>
    public readonly int Words => W3 != 0 ? 4 : W2 != 0 ? 3 : W1 != 0 ? 2 : 1;

    public readonly ulong Word(int k) => k switch { 0 => W0, 1 => W1, 2 => W2, _ => W3 };

    public readonly bool Equals(PlayerMask o) => W0 == o.W0 && W1 == o.W1 && W2 == o.W2 && W3 == o.W3;

    public override readonly bool Equals(object? obj) => obj is PlayerMask o && Equals(o);

    public override readonly int GetHashCode() => HashCode.Combine(W0, W1, W2, W3);
}

/// <summary>
/// Snapshot wire format (protocol 11; 15 adds shield charges and regen to the flags), built to fit 32 players in one ~1200-byte datagram:
///   header (25 bytes and up): tick, input ack, phase, time left, winner, part (low nibble) / parts (high nibble), presence mask
///   (a word count, then that many 64-bit words: a bit per player id; protocol 210, ids past 32 for Sandbox spawned bots);
///   own block: flags, then for part 0 the recipient's exact position, velocity (+ mantle target, + the exact ride state) and slow fields;
///   fast entries (24 bytes, +10 while mantling): id, position (3 x 24-bit at 1/128 m; 1/256 m before protocol 374), velocity (3 x 16-bit at
///   1/50 m/s; 1/100 before 374), yaw (16-bit), pitch (16-bit), health, flags (alive, grounded, stance, mantling, 2 bits of Last Stand
///   shield charges, regenerating), weapon, boost, blood marks (32-bit <see cref="BloodMarks"/> word; protocol 33);
///   the mantling flag says an extension follows: mantle ticks, then the mantle target (9 bytes), or ticks 0 and a seat
///   (+4 bytes: construct id, seat part; protocol 80: a seated player, whose yaw is then relative to the seat's facing), or
///   254 and a ride (+16 bytes: construct id, segment, the feet in its frame at 1/256 m; protocol 102, ConstructRide.cs; the rider's up, 3 x i8, protocol 130),
///   or 253 alone (+1 byte: noclip, protocol 126; NoclipMove.cs), or 248 and a ride's bytes (noclip in a moving construct's frame, protocol 341);
///   slow entries (18 bytes): id, kills, deaths, primary, secondary, kits, perks.
/// Slow entries go out for a player while their slow fields changed in the last half second (so a lost packet is
/// covered), and every 8th snapshot for everyone (late joiners catch up in ~0.25 s). If a snapshot still doesn't fit
/// <see cref="PacketWriter.Mtu"/>, it's split into parts, each a complete packet (header + whole entries); the
/// recipient's own entry is always in part 0.
/// </summary>
public static class Snapshot
{
    public const int HeaderBytes = 1 + 4 + 4 + 1 + 4 + 1 + 1 + 1 + 8; // (the shortest: one mask word)
    public const int FastBytes = 29; // 24 + the blood marks (protocol 33) + the flashlight byte (protocol 546)
    public const int MantleBytes = 10;
    public const int SeatBytes = 4; // (protocol 80)
    public const int RideBytes = 16; // (protocol 102: kind 254, construct, segment, the feet in its frame; protocol 130: the rider's up, 3 x i8)
    public const byte RideKind = 254;
    public const byte RideLadderKind = 247; // (protocol 345: as RideKind, then u16 the ladder climbed + 1; ConstructRideLadder.cs)
    public const int LadderBytes = 2;
    public const int NoclipBytes = 1; // (protocol 126: kind 253 alone: flying)
    public const byte NoclipKind = 253;
    public const byte RideNoclipHoldKind = 246; // (protocol 369: as RideNoclipKind, held still in the frame while the server finds a floor inside; ConstructRideInterior.cs)
    public const byte RideNoclipKind = 248; // (protocol 341: a ride's bytes, flying in noclip in a moving construct's frame; NoclipMove.cs)
    public const byte CanopyKind = 249; // (protocol 176: + the Canopy, 250..252, alone: PilotGear.cs)
    public const int SlowBytes = 18; // 16 + 2 (kits are 4 bytes each since protocol 46)
    public const int OwnBytes = 1 + 24 + SlowBytes; // +12 while mantling
    public const int MaxParts = 15; // (the part nibble: 0 to 15; about 200 players with their slow entries fit in 15)

    /// <summary>Position resolution in a construct's frame (a rider's feet): 1/256 m in 24 bits (+-32 km).</summary>
    public const float PosScale = 256f;

    /// <summary>
    /// World position resolution (a fast entry's position and mantle target): 1/128 m in 24 bits (+-65 km), so the 4x worlds'
    /// skies fit (Karl, 2026-11-19: Glacier's sky reaches 37 km from its centre, Caledon's Highport sits 64 km out; protocol 374).
    /// </summary>
    public const float WorldPosScale = 128f;

    /// <summary>Velocity resolution: 1/50 m/s in 16 bits (+-655 m/s: an orbit over the 4x worlds is 460 m/s; protocol 374).</summary>
    public const float VelScale = 50f;

    // ---- Quantisation ----------------------------------------------------------------------------

    private static uint Q24(float v, float scale = PosScale) => (uint)Math.Clamp((int)MathF.Round(v * scale), -8388608, 8388607) & 0xFFFFFF;

    private static float D24(uint v, float scale = PosScale) => ((int)(v << 8) >> 8) / scale;

    private static uint QW(float v) => Q24(v, WorldPosScale);

    private static float DW(uint v) => D24(v, WorldPosScale);

    private static ushort Q16(float v, float scale) => (ushort)(short)Math.Clamp((int)MathF.Round(v * scale), short.MinValue, short.MaxValue);

    private static float D16(ushort v, float scale) => (short)v / scale;

    private static ushort QYaw(float yaw) => (ushort)((int)MathF.Round((World.WrapAngle(yaw) + MathF.PI) / MathF.Tau * 65536f) & 0xFFFF);

    private static float DYaw(ushort v) => World.WrapAngle(v / 65536f * MathF.Tau - MathF.PI);

    private const float PitchScale = 32767f / (MathF.PI / 2);

    /// <summary>What a position looks like after a trip through the snapshot (for tests and error bounds).</summary>
    public static Vector3 RoundPosition(Vector3 p) => new(DW(QW(p.X)), DW(QW(p.Y)), DW(QW(p.Z)));

    // ---- Entries ---------------------------------------------------------------------------------

    private static byte UpByte(float v) => (byte)(sbyte)Math.Clamp((int)MathF.Round(v * 127f), -127, 127);

    private static float UpOf(byte b) => (sbyte)b / 127f;

    public static int FastSize(in SnapPlayer p) => FastBytes + (p.SeatBody != 0 ? SeatBytes : p.RideBody != 0 ? RideBytes + (p.RideLadder != 0 && !p.Noclip ? LadderBytes : 0) : p.Noclip || p.Canopy != 0 ? NoclipBytes : p.MantleTicks > 0 ? MantleBytes : 0);

    public static void WriteFast(PacketWriter w, in SnapPlayer p)
    {
        var seated = p.SeatBody != 0;
        var riding = !seated && p.RideBody != 0;
        var flying = !seated && !riding && p.Noclip;
        var worn = !seated && !riding && !flying && p.Canopy != 0;
        var mantling = p.MantleTicks > 0 || seated || riding || flying || worn;
        w.U8(p.Id)
            .U24(QW(p.Position.X)).U24(QW(p.Position.Y)).U24(QW(p.Position.Z))
            .U16(Q16(p.Velocity.X, VelScale)).U16(Q16(p.Velocity.Y, VelScale)).U16(Q16(p.Velocity.Z, VelScale))
            .U16(QYaw(p.Yaw)).U16(Q16(p.Pitch, PitchScale))
            .U8(p.Health)
            .U8((byte)((p.Alive ? 1 : 0) | (p.Grounded ? 2 : 0) | ((int)p.Stance << 2) | (mantling ? 16 : 0) | (Math.Min((int)p.Shield, 3) << 5)
                       | (p.Regen ? 128 : 0)))
            .U8(p.Weapon).U8(p.Boost).U32(p.Blood).U8((byte)(p.Lamp ? 1 : 0));
        if (seated)
            w.U8(0).U16(p.SeatBody).U16(p.SeatPart);
        else if (riding)
        {
            var climbing = !p.Noclip && p.RideLadder != 0;
            w.U8(p.Noclip ? (p.NoclipHold ? RideNoclipHoldKind : RideNoclipKind) : climbing ? RideLadderKind : RideKind).U16(p.RideBody).U8(p.RideSeg).U24(Q24(p.RideLocal.X)).U24(Q24(p.RideLocal.Y)).U24(Q24(p.RideLocal.Z))
                .U8(UpByte(p.RideUp.X)).U8(UpByte(p.RideUp.Y)).U8(UpByte(p.RideUp.Z));
            if (climbing)
                w.U16(p.RideLadder);
        }
        else if (flying)
            w.U8(NoclipKind);
        else if (worn)
            w.U8((byte)(CanopyKind + p.Canopy));
        else if (mantling)
            w.U8(p.MantleTicks).U24(QW(p.MantleTo.X)).U24(QW(p.MantleTo.Y)).U24(QW(p.MantleTo.Z));
    }

    public static SnapPlayer ReadFast(ref PacketReader r)
    {
        var p = new SnapPlayer { Id = r.U8() };
        p.Position = new Vector3(DW(r.U24()), DW(r.U24()), DW(r.U24()));
        p.Velocity = new Vector3(D16(r.U16(), VelScale), D16(r.U16(), VelScale), D16(r.U16(), VelScale));
        p.Yaw = DYaw(r.U16());
        p.Pitch = D16(r.U16(), PitchScale);
        p.Health = r.U8();
        var flags = r.U8();
        p.Alive = (flags & 1) != 0;
        p.Grounded = (flags & 2) != 0;
        p.Stance = (Stance)((flags >> 2) & 3);
        p.Shield = (byte)((flags >> 5) & 3);
        p.Regen = (flags & 128) != 0;
        p.Weapon = r.U8();
        p.Boost = r.U8();
        p.Blood = r.U32();
        p.Lamp = (r.U8() & 1) != 0;
        if ((flags & 16) != 0 && r.Has(NoclipBytes))
        {
            p.MantleTicks = r.U8();
            if (p.MantleTicks == NoclipKind)
            {
                p.MantleTicks = 0;
                p.Noclip = true;
            }
            else if (p.MantleTicks > CanopyKind && p.MantleTicks < NoclipKind)
            {
                p.Canopy = (byte)(p.MantleTicks - CanopyKind);
                p.MantleTicks = 0;
            }
            else if (p.MantleTicks == 0)
            {
                if (r.Has(SeatBytes))
                {
                    p.SeatBody = r.U16();
                    p.SeatPart = r.U16();
                }
            }
            else if (p.MantleTicks is RideKind or RideNoclipKind or RideNoclipHoldKind or RideLadderKind && r.Has(RideBytes - 1))
            {
                p.Noclip = p.MantleTicks is RideNoclipKind or RideNoclipHoldKind;
                p.NoclipHold = p.MantleTicks == RideNoclipHoldKind;
                var ladder = p.MantleTicks == RideLadderKind;
                p.MantleTicks = 0;
                p.RideBody = r.U16();
                p.RideSeg = r.U8();
                p.RideLocal = new Vector3(D24(r.U24()), D24(r.U24()), D24(r.U24()));
                p.RideUp = new Vector3(UpOf(r.U8()), UpOf(r.U8()), UpOf(r.U8()));
                if (ladder && r.Has(LadderBytes))
                    p.RideLadder = r.U16();
            }
            else if (r.Has(MantleBytes - 1))
                p.MantleTo = new Vector3(DW(r.U24()), DW(r.U24()), DW(r.U24()));
        }
        return p;
    }

    public static void WriteSlow(PacketWriter w, in SnapSlow s) =>
        w.U8(s.Id).U16(s.Kills).U16(s.Deaths).U8(s.Primary).U8(s.Secondary).U32(s.PrimaryKit).U32(s.SecondaryKit)
            .U8((byte)s.Perks.Movement).U8((byte)s.Perks.Survival).U8((byte)s.Perks.Damage);

    public static SnapSlow ReadSlow(ref PacketReader r) => new()
    {
        Id = r.U8(), Kills = r.U16(), Deaths = r.U16(), Primary = r.U8(), Secondary = r.U8(), PrimaryKit = r.U32(), SecondaryKit = r.U32(),
        Perks = new PerkSet((PerkId)r.U8(), (PerkId)r.U8(), (PerkId)r.U8()),
    };

    public static void WriteHeader(PacketWriter w, in SnapHeader h)
    {
        w.Begin(Msg.State).U32(h.Tick).U32(h.AckSeq).U8((byte)h.Phase).F32(h.TimeLeft).U8(h.Winner)
            .U8((byte)((h.Part & 15) | ((h.Parts & 15) << 4)));
        WriteMask(w, h.Present);
    }

    private static void WriteMask(PacketWriter w, in PlayerMask m)
    {
        var n = m.Words;
        w.U8((byte)n);
        for (var k = 0; k < n; k++)
            w.U64(m.Word(k));
    }

    /// <summary>Reads the header (after the message id).</summary>
    public static SnapHeader ReadHeader(ref PacketReader r)
    {
        var h = new SnapHeader { Tick = r.U32(), AckSeq = r.U32(), Phase = (MatchPhase)r.U8(), TimeLeft = r.F32(), Winner = r.U8() };
        var parts = r.U8();
        h.Part = (byte)(parts & 15);
        h.Parts = (byte)Math.Max(1, parts >> 4);
        var words = Math.Min((int)r.U8(), 4);
        for (var k = 0; k < words && r.Has(8); k++)
        {
            var v = r.U64();
            switch (k)
            {
                case 0: h.Present.W0 = v; break;
                case 1: h.Present.W1 = v; break;
                case 2: h.Present.W2 = v; break;
                default: h.Present.W3 = v; break;
            }
        }
        return h;
    }

    private static void WriteOwn(PacketWriter w, in SnapOwn? own)
    {
        if (own is not { } o)
        {
            w.U8(0);
            return;
        }
        w.U8((byte)(1 | (o.Mantling ? 2 : 0) | (o.Ride ? 4 : 0) | (o.Worn ? 8 : 0) | (o.Felt != Vector3.Zero ? 16 : 0))).Vec(o.Position).Vec(o.Velocity);
        if (o.Felt != Vector3.Zero)
            w.Vec(o.Felt); // (protocol 449)
        if (o.Mantling)
            w.Vec(o.MantleTo);
        if (o.Ride)
        {
            w.U16(o.RideBody).U8(o.RideSeg).U8(o.RideAir).U8(o.RideClimb).U8(o.RideFree).U8(o.RideGrip).U8(o.RideOn).Vec(o.RideLocal).Vec(o.RideUp).Vec(o.RideVel);
            w.U8((byte)(o.RideFeltOn ? 1 : 0)); // (protocol 444: ship gravity, ShipGravity.cs)
            if (o.RideFeltOn)
                w.Vec(o.RideFelt);
            w.U8(o.Cling); // (protocol 522: a clinging shell's grip, ConstructRideCling.cs)
            if (o.RideClimb > 0)
            {
                w.Vec(o.RideClimbTo).U8(o.RideLadder);
                if (o.RideLadder != 0)
                    w.U16(o.RideLadderPart).Vec(o.RideClimbNext).Vec(o.RideClimbLast); // (protocol 345: a ladder's climb, ConstructRideLadder.cs)
            }
        }
        if (o.Worn)
            w.U8(o.Gear).U8(o.Canopy).U8(o.GearDelay).U16(o.JetFuel).U8((byte)(o.GearJump ? 1 : 0));
        WriteSlow(w, o.Slow);
    }

    private static SnapOwn? ReadOwn(ref PacketReader r)
    {
        if (!r.Has(1))
            return null;
        var flags = r.U8();
        if ((flags & 1) == 0 || !r.Has(24 + SlowBytes))
            return null;
        var o = new SnapOwn { Position = r.Vec(), Velocity = r.Vec(), Mantling = (flags & 2) != 0 };
        if (o.Mantling)
            o.MantleTo = r.Vec();
        if ((flags & 16) != 0)
        {
            if (!r.Has(12 + SlowBytes))
                return null;
            o.Felt = r.Vec();
        }
        if ((flags & 4) != 0)
        {
            if (!r.Has(19 + SlowBytes))
                return null;
            o.Ride = true;
            o.RideBody = r.U16();
            o.RideSeg = r.U8();
            o.RideAir = r.U8();
            o.RideClimb = r.U8();
            o.RideFree = r.U8();
            o.RideGrip = r.U8();
            o.RideOn = r.U8();
            o.RideLocal = r.Vec();
            if (!r.Has(24))
                return null;
            o.RideUp = r.Vec();
            o.RideVel = r.Vec();
            if (!r.Has(1))
                return null;
            o.RideFeltOn = r.U8() != 0;
            if (o.RideFeltOn)
            {
                if (!r.Has(12))
                    return null;
                o.RideFelt = r.Vec();
            }
            if (!r.Has(1))
                return null;
            o.Cling = r.U8();
            if (o.RideClimb > 0)
            {
                if (!r.Has(13 + SlowBytes))
                    return null;
                o.RideClimbTo = r.Vec();
                o.RideLadder = r.U8();
                if (o.RideLadder != 0)
                {
                    if (!r.Has(26 + SlowBytes))
                        return null;
                    o.RideLadderPart = r.U16();
                    o.RideClimbNext = r.Vec();
                    o.RideClimbLast = r.Vec();
                }
            }
        }
        if ((flags & 8) != 0)
        {
            if (!r.Has(6 + SlowBytes))
                return null;
            o.Worn = true;
            o.Gear = r.U8();
            o.Canopy = r.U8();
            o.GearDelay = r.U8();
            o.JetFuel = r.U16();
            o.GearJump = r.U8() != 0;
        }
        if (!r.Has(SlowBytes))
            return null;
        o.Slow = ReadSlow(ref r);
        return o;
    }

    // ---- Whole packets ---------------------------------------------------------------------------

    /// <summary>A decoded snapshot packet.</summary>
    public sealed class Packet
    {
        public SnapHeader Header;
        public SnapOwn? Own;
        public readonly List<SnapPlayer> Fast = new();
        public readonly List<SnapSlow> Slow = new();
    }

    /// <summary>Decodes one snapshot packet (after the message id) into <paramref name="into"/>. False if it's too short.</summary>
    public static bool Read(ref PacketReader r, Packet into)
    {
        into.Fast.Clear();
        into.Slow.Clear();
        if (!r.Has(HeaderBytes - 1 + 1))
            return false;
        into.Header = ReadHeader(ref r);
        into.Own = ReadOwn(ref r);
        if (!r.Has(1))
            return true;
        int nf = r.U8();
        for (var i = 0; i < nf && r.Has(FastBytes); i++)
            into.Fast.Add(ReadFast(ref r));
        if (!r.Has(1))
            return true;
        int ns = r.U8();
        for (var i = 0; i < ns && r.Has(SlowBytes); i++)
            into.Slow.Add(ReadSlow(ref r));
        return true;
    }

    /// <summary>
    /// Builds the packets of one snapshot for one recipient: <paramref name="ownIndex"/> is the recipient's entry in
    /// <paramref name="fast"/> (-1 for none), written first in part 0 next to <paramref name="own"/>. Whole entries are
    /// packed into parts of at most <paramref name="budget"/> bytes. Returns the number of parts written into
    /// <paramref name="parts"/> (its writers are reused; it grows as needed).
    /// </summary>
    public static int Build(in SnapHeader header, in SnapOwn? own, IReadOnlyList<SnapPlayer> fast, int ownIndex, IReadOnlyList<SnapSlow> slow,
        List<PacketWriter> parts, int budget = PacketWriter.Mtu)
    {
        var count = 0;
        var fi = 0; // next fast entry (in order, skipping ownIndex) to place
        var si = 0;
        var ownDone = ownIndex < 0;
        while (count == 0 || fi < fast.Count || si < slow.Count || !ownDone)
        {
            if (count >= MaxParts)
                break; // (hundreds of Sandbox bots: drop the rest rather than loop; the relevance thinning keeps far ones out first)
            if (parts.Count <= count)
                parts.Add(new PacketWriter());
            var w = parts[count];
            var h = header;
            h.Part = (byte)count;
            WriteHeader(w, h);
            WriteOwn(w, count == 0 ? own : null);
            var fastCountAt = w.Length;
            w.U8(0);
            var nf = 0;
            if (!ownDone)
            {
                WriteFast(w, fast[ownIndex]);
                nf++;
                ownDone = true;
            }
            while (fi < fast.Count && nf < 255)
            {
                if (fi == ownIndex)
                {
                    fi++;
                    continue;
                }
                if (w.Length + FastSize(fast[fi]) + 1 > budget && nf > 0)
                    break;
                WriteFast(w, fast[fi++]);
                nf++;
            }
            if (fi == ownIndex)
                fi++;
            w.PatchU8(fastCountAt, (byte)nf);
            var slowCountAt = w.Length;
            w.U8(0);
            var ns = 0;
            while (si < slow.Count && ns < 255 && w.Length + SlowBytes <= budget)
            {
                WriteSlow(w, slow[si++]);
                ns++;
            }
            w.PatchU8(slowCountAt, (byte)ns);
            count++;
            if (nf == 0 && ns == 0 && count > 1)
                break; // nothing fits any more (a budget smaller than one entry)
        }
        for (var i = 0; i < count; i++)
            parts[i].PatchU8(1 + 4 + 4 + 1 + 4 + 1, (byte)(i | (count << 4)));
        return count;
    }
}
