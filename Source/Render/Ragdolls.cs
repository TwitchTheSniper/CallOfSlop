using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>How a ragdoll is drawn.</summary>
public enum RagdollLook : byte
{
    /// <summary>A player or bot: the blocky soldier (torso, head, legs, arms, plate carrier, hat).</summary>
    Soldier,

    /// <summary>A zombie: torn shirt, green skin.</summary>
    Zombie,
}

/// <summary>
/// Everything a ragdoll starts from: where the body was and how it moved (the drawn pose every PC already has), and the
/// kill (killer, kill id, headshot, where the damage came from; all in the <see cref="KillPacket"/> every client gets).
/// The same death gives the same fall (<see cref="Ragdolls.Seed"/>).
/// </summary>
public struct RagdollDeath
{
    public Vector3 Feet;
    public float Yaw;
    public Stance Stance;
    public Vector3 Velocity;
    public byte Victim, Killer, KillId;
    public bool Headshot;

    /// <summary>Where the damage came from (the killer's eye, the swing), if known.</summary>
    public Vector3 Source;
    public bool HasSource;

    /// <summary>A shot's push (m/s, <see cref="Ragdolls.GunPower"/>); 0 = a default.</summary>
    public float GunPower;

    /// <summary>A blast kill: where, how hard (m/s at the centre) and how far it pushes (0 strength = not a blast).</summary>
    public Vector3 BlastAt;
    public float BlastStrength, BlastRadius;

    /// <summary>
    /// The death reaction's inputs (<see cref="RagdollActive"/>; from the kill packet, or a zombie's death info): the hit
    /// part, the cause, the overkill (HP and share of the hit; -1 unknown: limp) and a legless zombie (crawler or slug).
    /// </summary>
    public BloodPart HitPart;
    public DeathCause Cause;
    public int OverkillHp;
    public float OverkillFraction;
    public bool Legless;

    /// <summary>Died in a construct's seat (Sandbox): the body starts seated and goes limp in place, with the construct's velocity.</summary>
    public bool Seated;

    public RagdollDeath()
    {
        Cause = DeathCause.Unknown;
        OverkillHp = -1;
        OverkillFraction = -1;
    }
}

/// <summary>One body in the <see cref="Ragdolls"/> pool: the simulation, its look, the hat and the cached boxes of a sleeping body.</summary>
public sealed class RagdollBody
{
    /// <summary>Most boxes one body draws (soldier: torso, head, pelvis, legs, arms, hands and a hat).</summary>
    public const int MaxBoxes = 80;

    public readonly Ragdoll Sim = new();
    public bool Live;
    public RagdollLook Look;

    /// <summary>A zombie body's lost limbs (<see cref="Zombie.Limbs"/>): not drawn (Source/Game/ZombieLimbs.cs).</summary>
    public byte ZLimbs;

    /// <summary>The body was blown apart (<see cref="Gibs"/>): this slot only carries its hat, flying off as one more gib.</summary>
    public bool Gibbed;

    /// <summary>The player whose body it is (255 for zombies), and when it appeared and goes.</summary>
    public byte Owner = 255;
    public double Born, Until;
    public long Order;

    /// <summary>The blast that killed it, if one did (the same blast arriving again just after is not applied twice).</summary>
    public Vector3 BlastAt;
    public bool HasBlast;

    // Look
    public readonly BodyParts Torso = new(), Head = new();
    public LegColors Legs;
    public ArmColors Arms;
    public Vector3 ZShirt, ZSkin, ZPants;

    /// <summary>A zombie's dress (its type's moss, bark, reeds, fungus or vines: Source/Render/ZombieDress.cs), carried on the torso.</summary>
    public ZombieDress ZDress;

    /// <summary>The body's final blood marks: an amount per <see cref="BloodPart"/> (0-1; BodyBloodRender.RagdollAmounts) and a pattern seed.</summary>
    public readonly float[] Blood = new float[8];
    public float BloodSeed;

    // The hat (a uniform's cap): on the head, or knocked off (flying, then lying on its side).
    public HatDef? Hat;
    public bool HatOff, HatResting;
    public Vector3 HatPos, HatVel, HatAxis, HatRestPos;
    public Quaternion HatRot, HatRestRot;
    public float HatSpin, HatLand;

    /// <summary>A sleeping body's boxes, written once (<see cref="PropDebris.FloatsPerPiece"/> floats each), or -1 to rebuild.</summary>
    public readonly float[] Cache = new float[MaxBoxes * PropDebris.FloatsPerPiece];
    public int CacheCount = -1;

    /// <summary>The death reaction's active phase (<see cref="RagdollActive"/>), if it has one.</summary>
    public RagdollActive.State Act;

    /// <summary>
    /// Corpses that stay and pile up (GameCorpses.cs): the host's number for this body (0: none yet, a client's own body
    /// the host hasn't named), whether a client's pose is the host's settled one (then players stand on it), whether the
    /// host still owes the clients its settled pose, its life (seconds, for a switch of the "Bodies and gore" setting) and,
    /// for a zombie, its id (the host's settled pose finds the client's body by it).
    /// </summary>
    public ushort Serial, ZId;
    public bool Confirmed, SendSettled;
    public float Life;

    /// <summary>Is everything about this body still (nothing to recompute per frame)?</summary>
    public bool Still => Sim.Asleep && (Hat == null || !HatOff || HatResting && HatLand >= 1f);
}

/// <summary>
/// Ragdolls on death: when a player, bot or zombie dies its blocky body becomes a <see cref="Ragdoll"/> that falls the
/// way the kill pushed it (the bullet's direction scaled by the gun's damage and calibre, a headshot snapping the head
/// back, a melee shove, a blast throwing it from the explosion), on top of how it was moving. Bodies collide with the
/// map, settle, fall asleep (then they cost nothing but a copy of their cached boxes), and fade out (dithered, no
/// sorting) after <see cref="PlayerLife"/> / <see cref="ZombieLife"/> seconds. At most <see cref="Capacity"/> bodies
/// (the oldest goes first; zombies at most <see cref="MaxZombieBodies"/>) and <see cref="MaxAwake"/> awake at once
/// (the oldest awake one freezes). Later blasts fling bodies again (<see cref="Blast"/>).
///
/// Cosmetic and client-side: each PC builds its bodies from the kill message and the drawn pose it already has, so
/// everyone sees roughly the same fall; nothing is sent per tick, and bodies never block bullets or movement.
/// Drawn in one instanced call with the prop debris (<see cref="PropRenderer"/>), or immediately when that's unavailable.
/// Turn them off with CALLOFSLOP_RAGDOLLS=0 (the old flat corpse box).
/// </summary>
public static class Ragdolls
{
    public const int Capacity = 48, MaxAwake = 16, MaxZombieBodies = 10;

    /// <summary>With <see cref="Stay"/> on, the most bodies kept: past it the oldest fades out (room for new ones while it does).</summary>
    public const int StayKeep = Capacity - 8;
    public const float PlayerLife = 14f, ZombieLife = 7f, FadeTime = 1.2f;

    /// <summary>Most boxes all bodies draw together (the instance buffer's share).</summary>
    public const int MaxInstances = Capacity * RagdollBody.MaxBoxes;

    /// <summary>Seconds after a kill message within which a body that's dead becomes a ragdoll (later: it was already dead, e.g. on the loadout screen).</summary>
    public const double KillWindow = 3.0;

    public static bool Enabled = Environment.GetEnvironmentVariable("CALLOFSLOP_RAGDOLLS") != "0";

    /// <summary>
    /// Settings > Video "Bodies and gore": Stay keeps bodies (and gibs, <see cref="Gibs.Stay"/>) until <see cref="StayKeep"/>
    /// are lying about, Fade lets them go after <see cref="PlayerLife"/>. On a client the host's choice wins for the bodies
    /// it has settled (its <see cref="Msg.Corpse"/> "gone" fades them). Set through <see cref="SetStay"/>.
    /// </summary>
    public static bool Stay { get; private set; }

    /// <summary>The pool's clock (the last frame's time).</summary>
    public static double Now => _now;

    /// <summary>Is this PC the host of the bodies (the server, or offline): it settles them for everyone (GameCorpses.cs)? Set every frame.</summary>
    public static bool Authority = true;

    /// <summary>The game and map the bodies lie in (players only stand on them there: another planetoid's game on the host doesn't).</summary>
    public static Game? OwnerGame;

    /// <inheritdoc cref="OwnerGame"/>
    public static Map? OwnerMap;

    private static ushort _serial;
    private static readonly ushort[] Gone = new ushort[64];
    private static int _goneCount;

    /// <summary>Self-test: the world bodies collide with instead of the current map's.</summary>
    public static PhysicsWorld? WorldOverride;

    private static PhysicsWorld Physics => WorldOverride ?? World.Physics;

    private static readonly RagdollBody[] Bodies = MakeBodies();
    private static readonly bool[] Owns = new bool[256];
    private static readonly KillPacket[] Kills = new KillPacket[256];
    private static readonly double[] KillTimes = MakeTimes();
    private static long _order;
    private static double _acc, _now;
    private static float _alpha = 1f;

    // Stats (since the last read of Stats)
    private static long _simTicks, _worstSimTicks;
    private static int _frames, _steps, _spawned;

    private static RagdollBody[] MakeBodies()
    {
        var b = new RagdollBody[Capacity];
        for (var i = 0; i < b.Length; i++)
            b[i] = new RagdollBody();
        return b;
    }

    private static double[] MakeTimes()
    {
        var t = new double[256];
        Array.Fill(t, double.NegativeInfinity);
        return t;
    }

    /// <summary>Removes every body (a new map, a new match).</summary>
    public static void Clear()
    {
        foreach (var b in Bodies)
            b.Live = false;
        _goneCount = 0;
        Array.Clear(Owns);
        Array.Fill(KillTimes, double.NegativeInfinity);
        _acc = 0;
    }

    /// <summary>A kill message (server and clients): the victim's next death pose becomes a ragdoll pushed by it.</summary>
    public static void NoteKill(in KillPacket kill, double now)
    {
        Kills[kill.Victim] = kill;
        KillTimes[kill.Victim] = now;
    }

    /// <summary>Is a ragdoll (or one that already faded) showing <paramref name="id"/>'s body for this death? Then the player rig draws nothing.</summary>
    public static bool OwnsBody(byte id) => Enabled && Owns[id];

    /// <summary>Bodies in the pool right now, and how many are awake.</summary>
    public static int LiveCount
    {
        get
        {
            var n = 0;
            foreach (var b in Bodies)
                if (b.Live)
                    n++;
            return n;
        }
    }

    public static int AwakeCount
    {
        get
        {
            var n = 0;
            foreach (var b in Bodies)
                if (b.Live && !b.Sim.Asleep)
                    n++;
            return n;
        }
    }

    /// <summary>Is anything to draw?</summary>
    public static bool HasInstances => Enabled && LiveCount > 0;

    /// <summary>Where player <paramref name="id"/>'s newest ragdoll lies (its hips), if one is showing (the death camera looks at it).</summary>
    public static Vector3? BodyPoint(byte id)
    {
        RagdollBody? best = null, newest = null;
        foreach (var b in Bodies)
        {
            if (!b.Live || b.Owner != id || b.Look != RagdollLook.Soldier)
                continue;
            if (newest == null || b.Order > newest.Order)
                newest = b;
            if (!b.Gibbed && (best == null || b.Order > best.Order))
                best = b;
        }
        if (newest is { Gibbed: true } && Gibs.BodyPoint(id) is { } torso)
            return torso; // blown apart (only the hat is a body slot): the torso chunk
        return best?.Sim.Pelvis ?? Gibs.BodyPoint(id);
    }

    /// <summary>The pool's slots (self-test).</summary>
    public static RagdollBody Body(int i) => Bodies[i];

    // ---- Per frame -------------------------------------------------------------------------------------------

    /// <summary>
    /// Every rendered frame, before the world is drawn: new bodies for players and zombies that just died, fixed 60 Hz
    /// steps for the awake ones, hats, and bodies whose time is up removed.
    /// </summary>
    public static void Frame(Game game, double now, float dt)
    {
        _now = now;
        if (!Enabled)
            return;
        Authority = game.IsServer;
        OwnerGame = game;
        OwnerMap = World.Map;
        foreach (var p in game.Players.Values)
        {
            if (p.Alive)
            {
                Owns[p.Id] = false;
                continue;
            }
            if (Owns[p.Id] || now - KillTimes[p.Id] > KillWindow)
                continue; // already a ragdoll, or dead without a fresh kill (waiting on the loadout screen: the old corpse)
            Owns[p.Id] = true;
            SpawnPlayer(game, p, Kills[p.Id], now);
        }
        foreach (var z in game.Horde)
            if (z.State == ZState.Dead && !z.Ragdolled && ZombieFits(z))
            {
                z.Ragdolled = true;
                SpawnZombie(game, z, now);
            }
        Advance(now, dt);
    }

    /// <summary>Runs the fixed steps owed for <paramref name="dt"/> seconds (at most 4 per frame) and expires bodies.</summary>
    public static void Advance(double now, float dt)
    {
        _now = now;
        var live = 0;
        foreach (var b in Bodies)
            if (b.Live && now >= b.Until)
                Retire(b);
            else if (b.Live && !b.Gibbed)
                live++;
        if (Stay && live > StayKeep)
            FadeOldest();
        _acc += Math.Clamp(dt, 0f, 0.1f);
        var steps = (int)(_acc / Ragdoll.Step);
        if (steps > 4)
        {
            steps = 4;
            _acc = 0;
        }
        else
            _acc -= steps * Ragdoll.Step;
        var t0 = Stopwatch.GetTimestamp();
        for (var s = 0; s < steps; s++)
            StepAll();
        var ticks = Stopwatch.GetTimestamp() - t0;
        _simTicks += ticks;
        _worstSimTicks = Math.Max(_worstSimTicks, ticks);
        _frames++;
        _steps += steps;
        _alpha = (float)Math.Clamp(_acc / Ragdoll.Step, 0, 1);
    }

    /// <summary>One 60 Hz step of every awake body and flying hat (the oldest awake bodies beyond <see cref="MaxAwake"/> freeze first).</summary>
    public static void StepAll()
    {
        var awake = AwakeCount;
        while (awake > MaxAwake)
        {
            RagdollBody? oldest = null;
            foreach (var b in Bodies)
                if (b.Live && !b.Sim.Asleep && (oldest == null || b.Order < oldest.Order))
                    oldest = b;
            RagdollActive.Stop(oldest!.Sim, ref oldest.Act);
            oldest.Sim.Sleep();
            Settled(oldest);
            awake--;
        }
        var world = Physics;
        foreach (var b in Bodies)
            if (b.Live && !b.Gibbed)
                b.Sim.UpdateBounds();
        foreach (var b in Bodies)
        {
            if (!b.Live)
                continue;
            if (b.Act.Active)
                RagdollActive.Drive(b.Sim, ref b.Act); // the death reaction's muscles (RagdollActive.cs)
            if (!b.Sim.Asleep)
            {
                b.Confirmed = false; // (woken here, by a blast or a body landing on it: its pose is this PC's own until the host settles it again)
                GatherOthers(b);
                b.Sim.Advance(world);
                Ragdoll.OtherCount = 0;
                if (b.Sim.Broken)
                {
                    Retire(b);
                    continue;
                }
                b.Sim.UpdateBounds();
                if (b.Sim.Asleep)
                    Settled(b); // just fell asleep: cache its final pose
            }
            StepHat(b, world);
        }
    }

    /// <summary>The other bodies whose boxes reach <paramref name="b"/>'s (with a margin for this step's move): what it collides with.</summary>
    private static void GatherOthers(RagdollBody b)
    {
        var n = 0;
        var lo = b.Sim.BoundsMin - new Vector3(0.3f);
        var hi = b.Sim.BoundsMax + new Vector3(0.3f);
        foreach (var o in Bodies)
        {
            if (ReferenceEquals(o, b) || !o.Live || o.Gibbed || o.Sim.Broken)
                continue;
            if (o.Sim.BoundsMin.X > hi.X || o.Sim.BoundsMax.X < lo.X || o.Sim.BoundsMin.Y > hi.Y || o.Sim.BoundsMax.Y < lo.Y || o.Sim.BoundsMin.Z > hi.Z || o.Sim.BoundsMax.Z < lo.Z)
                continue;
            Ragdoll.Others[n++] = o.Sim;
            if (n == Ragdoll.Others.Length)
                break;
        }
        Ragdoll.OtherCount = n;
    }

    /// <summary>A body that just fell asleep: its cache rebuilt, and on the host its pose rounded as the wire carries it and owed to the clients.</summary>
    private static void Settled(RagdollBody b)
    {
        b.CacheCount = -1;
        b.Sim.UpdateBounds();
        if (!Authority || b.Gibbed || b.Serial == 0)
            return;
        Quantize(b.Sim.Pos);
        b.Sim.Sleep(); // (the rounded pose is where it rests: Prev and Last too)
        b.Sim.UpdateBounds();
        b.SendSettled = true;
    }

    /// <summary>A body leaves the pool (its time is up, it broke or its slot is taken): the host tells the clients.</summary>
    private static void Retire(RagdollBody b)
    {
        if (b.Live && Authority && b.Serial != 0 && !b.Gibbed && _goneCount < Gone.Length)
            Gone[_goneCount++] = b.Serial;
        b.Live = false;
        b.SendSettled = false;
        b.Confirmed = false;
    }

    /// <summary>The oldest body still kept by <see cref="Stay"/> starts fading (a client fades only its own, unsettled ones: the host fades the rest).</summary>
    private static void FadeOldest()
    {
        RagdollBody? oldest = null;
        foreach (var b in Bodies)
            if (b.Live && !b.Gibbed && double.IsPositiveInfinity(b.Until) && (Authority || !b.Confirmed) && (oldest == null || b.Order < oldest.Order))
                oldest = b;
        if (oldest != null)
            oldest.Until = _now + FadeTime;
    }

    /// <summary>Switches Settings > Video "Bodies and gore" (every frame; only a change does anything): live bodies keep or lose their end.</summary>
    public static void SetStay(bool stay, double now)
    {
        if (stay == Stay)
            return;
        Stay = stay;
        foreach (var b in Bodies)
        {
            if (!b.Live || !Authority && b.Confirmed)
                continue; // (the host decides when a settled body goes)
            if (stay)
                b.Until = double.PositiveInfinity;
            else if (double.IsPositiveInfinity(b.Until))
                b.Until = Math.Max(b.Born + b.Life, now + FadeTime);
        }
    }

    // ---- Corpses everyone stands on (GameCorpses.cs) --------------------------------------------------------------

    /// <summary>Rounds a pose to what <see cref="Msg.Corpse"/> carries (the first particle exact, the rest in millimetres from it), so host and clients hold the same floats.</summary>
    public static void Quantize(Span<Vector3> pos)
    {
        var o = pos[0];
        for (var i = 1; i < pos.Length; i++)
            pos[i] = o + Round(pos[i] - o) / 1000f;
        static Vector3 Round(Vector3 d) => new(Clamp16(d.X * 1000f), Clamp16(d.Y * 1000f), Clamp16(d.Z * 1000f));
    }

    /// <summary>A millimetre count as the wire's i16 holds it.</summary>
    public static short Clamp16(float mm) => (short)Math.Clamp(MathF.Round(mm), short.MinValue, short.MaxValue);

    /// <summary>Host: a body's settled pose the clients are still owed (cleared as it's taken), or null.</summary>
    public static RagdollBody? TakeSettled(ref int cursor)
    {
        for (; cursor < Bodies.Length; cursor++)
        {
            var b = Bodies[cursor];
            if (b.Live && b.SendSettled)
            {
                b.SendSettled = false;
                cursor++;
                return b;
            }
        }
        return null;
    }

    /// <summary>Host: the numbers of bodies that went since the last call (copied into <paramref name="into"/>; returns how many).</summary>
    public static int TakeGone(Span<ushort> into)
    {
        var n = Math.Min(_goneCount, into.Length);
        Gone.AsSpan(0, n).CopyTo(into);
        _goneCount = 0;
        return n;
    }

    /// <summary>Host: every settled body (a joiner is sent them all).</summary>
    public static RagdollBody? NextSettled(ref int cursor)
    {
        for (; cursor < Bodies.Length; cursor++)
        {
            var b = Bodies[cursor];
            if (b.Live && !b.Gibbed && b.Serial != 0 && b.Sim.Asleep && !b.SendSettled)
            {
                cursor++;
                return b;
            }
        }
        return null;
    }

    /// <summary>
    /// Client: the host's settled pose for its body <paramref name="serial"/>: the body with that number, else this PC's
    /// own newest unnamed body of the same player (or zombie), else a new one (a joiner, or a death this PC didn't see).
    /// The pose replaces this PC's own, the body sleeps, and players stand on it.
    /// </summary>
    public static void HostSettled(Game game, ushort serial, byte owner, ushort zid, RagdollLook look, ReadOnlySpan<Vector3> pose, double now)
    {
        if (!Enabled || serial == 0)
            return;
        _now = now;
        RagdollBody? body = null, own = null;
        foreach (var b in Bodies)
        {
            if (!b.Live || b.Gibbed || b.Look != look)
                continue;
            if (b.Serial == serial)
            {
                body = b;
                break;
            }
            if (b.Serial == 0 && b.Owner == owner && (owner != 255 || b.ZId == zid) && (own == null || b.Order > own.Order))
                own = b;
        }
        body ??= own;
        if (body == null)
        {
            body = Alloc(look == RagdollLook.Zombie);
            if (body.Live)
                Retire(body);
            NewHostBody(game, body, owner, zid, look, now);
        }
        body.Serial = serial;
        RagdollActive.Stop(body.Sim, ref body.Act);
        pose.CopyTo(body.Sim.Pos);
        body.Sim.Sleep();
        body.Sim.UpdateBounds();
        body.CacheCount = -1;
        body.Confirmed = true;
        body.Until = double.PositiveInfinity; // (the host says when it goes)
    }

    /// <summary>Client: a body the host had settled is gone there: it fades here too.</summary>
    public static void HostGone(ushort serial, double now)
    {
        foreach (var b in Bodies)
            if (b.Live && b.Serial == serial)
            {
                b.Confirmed = false;
                b.Until = Math.Min(b.Until, now + FadeTime);
            }
    }

    /// <summary>A body made from the host's word alone: its owner's look if they are here (a soldier), else the plain one.</summary>
    private static void NewHostBody(Game game, RagdollBody body, byte owner, ushort zid, RagdollLook look, double now)
    {
        body.Live = true;
        body.Born = now;
        body.Life = look == RagdollLook.Zombie ? ZombieLife : PlayerLife;
        body.Order = ++_order;
        body.Look = look;
        body.Owner = owner;
        body.ZId = zid;
        body.ZLimbs = 0;
        body.Gibbed = body.HasBlast = false;
        body.HatOff = body.HatResting = false;
        body.Act = default;
        Array.Clear(body.Blood);
        body.BloodSeed = 0;
        if (look == RagdollLook.Zombie)
        {
            body.Hat = null;
            (body.ZShirt, body.ZSkin, body.ZPants) = (ZombieShirt, ZombieSkin, ZombiePants);
            body.ZDress = ZombieDress.None;
            return;
        }
        var p = game.Players.GetValueOrDefault(owner);
        body.Hat = p != null ? HatRender.HatFor(p) : null;
        if (p != null)
            BuildSoldierLook(body, p.Name, p.Id, p.Color, p.Look, p.InShell ? (byte)0 : p.DrawnUniform);
        else
            BuildSoldierLook(body, "Body", owner, new Vector3(0.45f, 0.45f, 0.42f));
    }

    /// <summary>
    /// Is <paramref name="b"/> a body players stand on? Asleep, whole, and settled by the host (on the host: not fading;
    /// on a client: the host's pose), so client prediction and the server agree on the ground.
    /// </summary>
    public static bool Walkable(RagdollBody b) =>
        b.Live && !b.Gibbed && b.Sim.Asleep && (Authority ? b.Serial != 0 && _now < b.Until - FadeTime : b.Confirmed);

    /// <summary>Any body players stand on, in <paramref name="game"/>'s world now?</summary>
    public static bool AnyWalkable(Game game)
    {
        if (!Enabled || !ReferenceEquals(game, OwnerGame) || !ReferenceEquals(World.Map, OwnerMap))
            return false;
        foreach (var b in Bodies)
            if (Walkable(b))
                return true;
        return false;
    }

    // ---- Spawning ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A shot's push on a body (m/s): bigger for hard-hitting, big-calibre guns (shotguns and snipers throw bodies, pistols
    /// nudge them): damage x (0.6 + calibre) / 18 x GunScale, between GunMin and GunCap (<see cref="RagdollTuning"/>).
    /// </summary>
    public static float GunPower(WeaponDef def) => GunPower(def.ShotDamage, def.Caliber);

    public static float GunPower(float shotDamage, float caliber)
    {
        var t = RagdollTuning.Values;
        var min = t[(int)RT.GunMin];
        return Math.Clamp(shotDamage * (0.6f + caliber) / 18f * t[(int)RT.GunScale], min, MathF.Max(min, t[(int)RT.GunCap]));
    }

    private static void SpawnPlayer(Game game, Player p, in KillPacket kill, double now)
    {
        var killer = game.Players.GetValueOrDefault(kill.Killer);
        var d = new RagdollDeath
        {
            Feet = p.RenderPosition, Yaw = p.RenderSeatWas != SeatKind.None ? Game.SeatYaw(p.RenderSeatRot) : p.RenderYaw, Stance = p.RenderStance, Velocity = p.RenderVelocity,
            Seated = p.RenderSeatWas != SeatKind.None,
            Victim = p.Id, Killer = kill.Killer, KillId = kill.KillId, Headshot = kill.Headshot,
            HitPart = kill.HitPart, Cause = kill.Cause, OverkillHp = kill.OverkillHp, OverkillFraction = kill.OverkillFraction,
        };
        if (kill.Source is { } src)
        {
            d.Source = src;
            d.HasSource = true;
        }
        if (KillInfo.IsGunId(kill.KillId))
            d.GunPower = GunPower(killer?.DefFor(kill.KillId) ?? Weapons.Get(kill.KillId));
        var (strength, radius) = Knockback.ForKill(kill.KillId);
        if (strength > 0)
        {
            // The blast itself (its drawn flash has the exact spot and radius, Demolitions included), else the packet's source.
            if (RecentBlast(game, d.Feet, now, 1.0) is { } b)
                (d.BlastAt, d.BlastRadius) = (b.Pos, b.Radius);
            else if (d.HasSource && kill.KillId >= Throwables.KillIdBase)
                (d.BlastAt, d.BlastRadius) = (d.Source, radius);
            else
                strength = 0;
            d.BlastStrength = strength;
        }
        if (kill.Gibbed && TryGibPlayer(p, d, kill, now))
            return; // blown apart: gibs instead of a ragdoll
        var body = Alloc(false);
        body.Look = RagdollLook.Soldier;
        body.Owner = p.Id;
        body.Hat = HatRender.HatFor(p);
        BuildSoldierLook(body, p.Name, p.Id, p.Color, p.Look, p.InShell ? (byte)0 : p.DrawnUniform);
        SetBlood(body, p.Id, p.Blood); // the body keeps its final blood marks (Source/Render/BodyBloodRender.cs)
        Spawn(body, d, now, PlayerLife);
    }

    /// <summary>A ragdoll is a plain-sized body: a type much bigger or smaller (Source/Game/ZombieTypes.cs) tips over as drawn instead.</summary>
    public static bool ZombieFits(Zombie z) => z.Kind.Height is >= 0.8f and <= 1.25f && z.Kind.Width is >= 0.8f and <= 1.25f;

    private static void SpawnZombie(Game game, Zombie z, double now)
    {
        var vel = z.Sim.Velocity;
        if (z.Snaps.Count >= 2)
        {
            var (t1, p1, _) = z.Snaps[^1];
            var (t0, p0, _) = z.Snaps[^2];
            if (t1 > t0)
                vel = (p1 - p0) / (float)((t1 - t0) * World.TickDt);
        }
        var d = new RagdollDeath
        {
            Feet = z.RenderPos, Yaw = z.RenderYaw, Stance = Game.ZombieStance(z), Velocity = vel, Victim = 255, Killer = 255, Headshot = z.KilledByHead,
            KillId = (byte)(z.Id & 0x7F), // only seeds the jitter (and the death reaction's pick: the id is the same on every PC)
            Legless = z.Crawler, // (a crawler or slug lies down already: prone, and only a legless reaction)
        };
        if (Game.ZDeathInfoRead(z.DeathInfo, out var overShare, out var zHead, out var zMelee, out var zBlast))
        {
            // How it died (the server's death info, protocol 75): the death reaction's inputs.
            d.OverkillFraction = overShare;
            d.Headshot |= zHead;
            d.HitPart = zHead ? BloodPart.Head : BloodPart.None;
            d.Cause = zBlast ? DeathCause.Explosive : zMelee ? DeathCause.Melee : z.FxBurning ? DeathCause.Fire : z.FxZapped ? DeathCause.Shock : DeathCause.Bullet;
            d.Killer = (byte)(z.Id >> 7);
        }
        if (RecentBlast(game, d.Feet, now, 0.5) is { } b)
        {
            (d.BlastAt, d.BlastRadius) = (b.Pos, b.Radius);
            d.BlastStrength = MathF.Max(Throwables.Get(b.Kind).Knockback, 6f);
            if (ZombieGibbed(b.Pos, b.Radius, d.Feet))
            {
                GibZombie(d);
                return; // blown apart (clients don't get the server's damage, so it's how close the blast was)
            }
        }
        else
        {
            // Shot (clients don't know by whom): pushed away from the nearest living player.
            Player? near = null;
            foreach (var p in game.Players.Values)
                if (p.Alive && (near == null || Vector3.DistanceSquared(p.RenderPosition, d.Feet) < Vector3.DistanceSquared(near.RenderPosition, d.Feet)))
                    near = p;
            if (near != null)
            {
                d.Source = near.RenderEye;
                d.HasSource = true;
                d.GunPower = 2.5f;
            }
        }
        var body = Alloc(true);
        body.Look = RagdollLook.Zombie;
        body.ZLimbs = z.Limbs;
        body.Owner = 255;
        body.Hat = null;
        (body.ZShirt, body.ZSkin, body.ZPants) = z.Type == 0 ? (ZombieShirt, ZombieSkin, ZombiePants) : (z.Kind.Shirt, z.Kind.Skin, z.Kind.Pants); // (its type's colours)
        body.ZDress = z.Kind.Dress;
        SetBlood(body, 0x10000u + z.Id, 0);
        Spawn(body, d, now, ZombieLife);
        body.ZId = z.Id;
    }

    /// <summary>A dead body's blood: every mark shows (health 0), by the owner's recorded hits; Off: none.</summary>
    public static void SetBlood(RagdollBody body, uint owner, uint blood)
    {
        BodyBloodRender.RagdollAmounts(owner, blood, 0f, BodyBloodRender.Mode, body.Blood);
        body.BloodSeed = (BloodMarks.Hash(owner, blood, 7) & 0xFFFF) / 65535f;
    }

    // ---- Gibs (blast kills that blow the body apart) -----------------------------------------------------------

    /// <summary>Bodies blown apart into gibs since start-up (players, bots and zombies).</summary>
    public static int GibbedBodies;

    /// <summary>A zombie killed by a blast within this fraction of its radius (from its chest) is blown apart.</summary>
    public const float ZombieGibFraction = 0.45f;

    /// <summary>Is a zombie at <paramref name="feet"/> close enough to the blast that killed it to be blown apart (and gore on)?</summary>
    public static bool ZombieGibbed(Vector3 blast, float radius, Vector3 feet) =>
        Gibs.Mode != GoreMode.Off && Vector3.Distance(blast, GravityFrames.Above(feet, 1.1f)) <= radius * ZombieGibFraction; // (a planet: its chest along the local up)

    /// <summary>
    /// A player's body blown apart (the kill's "gibbed" flag): gibs in their colours, flung from the blast, and their
    /// hat flying off on its own. False on Off gore (the caller makes a normal ragdoll).
    /// </summary>
    private static bool TryGibPlayer(Player p, in RagdollDeath d, in KillPacket kill, double now)
    {
        if (Gibs.Mode == GoreMode.Off)
            return false;
        var v = BodyModel.VariantFor(p);
        var bc = BodyModel.ColorsFor(p, v);
        var lc = BodyModel.LegsFor(p);
        var ac = BodyModel.ArmsFor(p);
        var strength = d.BlastStrength > 0 ? d.BlastStrength : MathF.Max(Knockback.ForKill(kill.KillId).Strength, 9f);
        Gibs.SpawnBody(new GibBody
        {
            Feet = d.Feet, Yaw = d.Yaw, Stance = d.Stance, Velocity = d.Velocity, Owner = p.Id, Seed = Seed(d),
            BlastAt = d.BlastStrength > 0 ? d.BlastAt : d.HasSource ? d.Source : d.Feet, Strength = strength,
            Vest = bc.Shirt, Sleeve = ac.Sleeve, Skin = bc.Skin, Hair = bc.Hair, Trousers = lc.Trousers, Boot = lc.Boot, Glove = ac.Glove,
        });
        GibbedBodies++;
        if (HatRender.HatFor(p) is { } hat)
            SpawnHatGib(hat, d, now, p.Id, p.Name, p.Color, p.Look, p.DrawnUniform);
        return true;
    }

    /// <summary>A gibbed player's hat: a body slot that only draws the hat, knocked off by the blast (the ragdoll's hat physics).</summary>
    public static RagdollBody SpawnHatGib(HatDef hat, in RagdollDeath d, double now, byte owner, string name, Vector3 color, PlayerLook look = default, byte uniform = 0)
    {
        _now = now;
        var body = Alloc(false);
        body.Look = RagdollLook.Soldier;
        body.Owner = owner;
        body.Hat = hat;
        BuildSoldierLook(body, name, owner, color, look, uniform);
        Spawn(body, d, now, PlayerLife);
        body.Gibbed = true;
        if (!body.HatOff)
        {
            var rng = new Foliage.Rng(Seed(d) ^ 0x4a7u);
            PopHat(body, ref rng);
        }
        body.Sim.Sleep(); // no body left to simulate
        body.CacheCount = -1;
        return body;
    }

    /// <summary>A zombie blown apart: gibs in zombie colours (torn shirt, green skin), no ragdoll.</summary>
    private static void GibZombie(in RagdollDeath d)
    {
        Gibs.SpawnBody(new GibBody
        {
            Feet = d.Feet, Yaw = d.Yaw, Stance = Stance.Stand, Velocity = d.Velocity, Owner = 255, Seed = Seed(d), BlastAt = d.BlastAt, Strength = d.BlastStrength,
            Vest = ZombieShirt, Sleeve = ZombieSkin * 0.92f, Skin = ZombieSkin, Hair = ZombieSkin * 0.5f, Trousers = ZombiePants, Boot = ZombiePants * 0.6f, Glove = ZombieSkin,
        });
        GibbedBodies++;
    }

    /// <summary>Zombie colours (set once by the game, the same as the living zombies).</summary>
    public static Vector3 ZombieShirt = new(0.33f, 0.3f, 0.26f), ZombieSkin = new(0.36f, 0.52f, 0.3f), ZombiePants = new(0.18f, 0.2f, 0.27f);

    /// <summary>The blast nearest a body that went off in the last <paramref name="within"/> seconds and reaches it, if any.</summary>
    private static Blast? RecentBlast(Game game, Vector3 feet, double now, double within)
    {
        Blast? best = null;
        var bestD = float.MaxValue;
        foreach (var b in game.Blasts)
        {
            if (now - b.Born > within)
                continue;
            var dist = Vector3.Distance(b.Pos, GravityFrames.Above(feet, 1f));
            if (dist < b.Radius + 1.5f && dist < bestD)
                (best, bestD) = (b, dist);
        }
        return best;
    }

    /// <summary>The soldier's torso, head, leg and arm colours for a player (the same look as the living body).</summary>
    public static void BuildSoldierLook(RagdollBody body, string name, byte id, Vector3 color, PlayerLook look = default, byte uniform = 0)
    {
        var v = BodyModel.VariantFor(name, id, look); // the player's APPEARANCE picks (Auto: the name's look)
        var u = Uniforms.Get(uniform); // their uniform (Source/Cosmetics/Uniforms.cs)
        BodyModel.Build(body.Torso, body.Head, 0, v, u?.Colors(v) ?? BodyColors.For(color, v), body.Hat != null, u);
        body.Torso.ShowDetail = body.Head.ShowDetail = true;
        body.Legs = u?.Legs ?? LegColors.For(color);
        body.Arms = u?.Arms ?? ArmColors.For(color * 0.75f);
    }

    /// <summary>A free slot, or the oldest body (for a zombie past <see cref="MaxZombieBodies"/>: the oldest zombie).</summary>
    private static RagdollBody Alloc(bool zombie)
    {
        RagdollBody? oldest = null, oldestZombie = null;
        var zombies = 0;
        foreach (var b in Bodies)
        {
            if (!b.Live)
            {
                oldest ??= b;
                continue;
            }
            if (b.Look == RagdollLook.Zombie)
            {
                zombies++;
                if (oldestZombie == null || b.Order < oldestZombie.Order)
                    oldestZombie = b;
            }
        }
        if (zombie && zombies >= MaxZombieBodies && oldestZombie != null)
        {
            Retire(oldestZombie);
            return oldestZombie;
        }
        if (oldest != null)
            return oldest;
        foreach (var b in Bodies)
            if (oldest == null || b.Order < oldest.Order)
                oldest = b;
        Retire(oldest!);
        return oldest!;
    }

    /// <summary>A deterministic seed for a death (the same death data gives the same seed on every PC; positions to 25 cm).</summary>
    public static uint Seed(in RagdollDeath d)
    {
        var h = 2166136261u;
        void Mix(int v) => h = (h ^ (uint)v) * 16777619u;
        Mix(d.Victim);
        Mix(d.Killer);
        Mix(d.KillId);
        Mix(d.Headshot ? 1 : 0);
        Mix((int)MathF.Round(d.Feet.X * 4));
        Mix((int)MathF.Round(d.Feet.Z * 4));
        Mix((int)MathF.Round(d.Yaw * 8));
        return h;
    }

    /// <summary>Places a body for a death and gives it the kill's push. Also used by the self-test.</summary>
    public static void Spawn(RagdollBody body, in RagdollDeath d, double now, float life)
    {
        body.Live = true;
        body.Born = now;
        body.Life = life;
        body.Until = Stay ? double.PositiveInfinity : now + life;
        body.Order = ++_order;
        body.Serial = Authority ? ++_serial == 0 ? ++_serial : _serial : (ushort)0; // (0 is "none")
        body.Confirmed = body.SendSettled = false;
        body.ZId = 0;
        body.CacheCount = -1;
        body.HasBlast = false;
        body.Gibbed = false;
        body.HatOff = body.HatResting = false;
        _spawned++;
        RagdollTuning.EnsureLoaded();
        var pose = d.Seated ? RagdollRig.Seated : d.Stance switch { Stance.Prone => RagdollRig.Prone, Stance.Crouch => RagdollRig.Crouch, _ => RagdollRig.Stand };
        var toWorld = GravityFrames.Curved // a planet: the body falls from standing on its curve
            ? Matrix4x4.CreateRotationY(-d.Yaw) * GravityFrames.Basis(d.Feet) * Matrix4x4.CreateTranslation(d.Feet)
            : Matrix4x4.CreateRotationY(-d.Yaw) * Matrix4x4.CreateTranslation(d.Feet);
        var vel = d.Velocity;
        if (!float.IsFinite(vel.X + vel.Y + vel.Z))
            vel = Vector3.Zero;
        if (vel.LengthSquared() > 144f)
            vel = Vector3.Normalize(vel) * 12f;
        body.Sim.Init(pose, toWorld, vel);
        body.Act = default;
        // A near thing: a short active phase (the death reaction), if there's room among the powered bodies.
        var choice = RagdollActive.Choose(d);
        if (choice.Reaction >= 0 && !d.Seated && ActiveRoom(body.Look == RagdollLook.Zombie)) // (seated: limp, no reaction)
            RagdollActive.Start(body.Sim, ref body.Act, choice, d);
        var rng = new Foliage.Rng(Seed(d));
        ApplyDeath(body, d, ref rng);
    }

    /// <summary>Bodies in their active phase now (all, and zombies).</summary>
    public static (int All, int Zombies) ActiveCount()
    {
        int all = 0, zombies = 0;
        foreach (var b in Bodies)
            if (b.Live && b.Act.Active)
            {
                all++;
                if (b.Look == RagdollLook.Zombie)
                    zombies++;
            }
        return (all, zombies);
    }

    /// <summary>Is there room for one more powered body (MaxActive, and for a zombie MaxActiveZombies)?</summary>
    private static bool ActiveRoom(bool zombie)
    {
        var (all, zombies) = ActiveCount();
        var t = RagdollTuning.Values;
        return all < (int)t[(int)RT.MaxActive] && (!zombie || zombies < (int)t[(int)RT.MaxActiveZombies]);
    }

    /// <summary>Self-test: what a PC does for a player's fresh death (a ragdoll, or gibs for a "gibbed" kill).</summary>
    public static void SpawnPlayerForTest(Game game, Player p, in KillPacket kill, double now)
    {
        _now = now;
        SpawnPlayer(game, p, kill, now);
    }

    /// <summary>Self-test: a body for a death without a game (soldier look in <paramref name="color"/>).</summary>
    public static RagdollBody SpawnForTest(in RagdollDeath d, RagdollLook look, double now, Vector3 color, HatDef? hat = null)
    {
        _now = now;
        var body = Alloc(look == RagdollLook.Zombie);
        body.Look = look;
        body.ZLimbs = 0;
        body.Owner = d.Victim;
        body.Hat = hat;
        if (look == RagdollLook.Soldier)
            BuildSoldierLook(body, "Test", d.Victim, color);
        else
        {
            (body.ZShirt, body.ZSkin, body.ZPants) = (ZombieShirt, ZombieSkin, ZombiePants);
            body.ZDress = ZombieDress.None;
        }
        Array.Clear(body.Blood); // clean unless the test sets some (SetBlood)
        body.BloodSeed = 0;
        Spawn(body, d, now, look == RagdollLook.Zombie ? ZombieLife : PlayerLife);
        return body;
    }

    private static Vector3 Jitter(ref Foliage.Rng rng, float amount) =>
        new Vector3(rng.Next() - 0.5f, rng.Next() - 0.5f, rng.Next() - 0.5f) * (2f * amount);

    private static readonly float[] BodyShot = [0.6f, 0.6f, 1f, 1f, 1f, 1f, 0.8f, 0.6f, 0.6f, 0.6f, 0.6f, 0.3f, 0.15f, 0.3f, 0.15f];
    private static readonly float[] HeadShot = [0.35f, 0.35f, 0.7f, 0.7f, 0.5f, 0.5f, 2.4f, 0.4f, 0.4f, 0.4f, 0.4f, 0.2f, 0.1f, 0.2f, 0.1f];

    /// <summary>The kill's push: knees give way and a little seeded tumble for every death, then the shot, the swing or the blast.</summary>
    private static void ApplyDeath(RagdollBody body, in RagdollDeath d, ref Foliage.Rng rng)
    {
        var sim = body.Sim;
        var fwd = sim.Forward();
        var active = body.Act.Active;
        var share = active ? RagdollTuning.Values[(int)RT.ActivePush] : 1f; // a powered body staggers instead of flying
        for (var i = 0; i < RagdollRig.Count; i++)
            sim.Push(i, Jitter(ref rng, 0.35f * share));
        sim.Push(RagdollRig.KneeR, fwd * ((0.8f + rng.Next() * 0.6f) * share));
        sim.Push(RagdollRig.KneeL, fwd * ((0.8f + rng.Next() * 0.6f) * share));
        var hatOff = d.Headshot || rng.Next() < 0.3f;

        if (d.BlastStrength > 0)
        {
            body.HasBlast = true;
            body.BlastAt = d.BlastAt;
            BlastBody(body, d.BlastAt, d.BlastRadius, d.BlastStrength, true);
            hatOff = true;
        }
        else if (d.HasSource)
        {
            var chest = (sim.Pos[RagdollRig.ShoulderR] + sim.Pos[RagdollRig.ShoulderL] + sim.Pos[RagdollRig.Belly] + sim.Pos[RagdollRig.Back]) * 0.25f;
            if (d.KillId == Game.MeleeKillId && d.Killer != 255)
            {
                // A shove: flat away from the swing, a little up; the upper body takes it.
                var up = GravityFrames.UpAt(chest); // (a planet: flat and up in its local frame, not the world's)
                var away = chest - d.Source;
                away -= up * Vector3.Dot(away, up);
                away = away.LengthSquared() > 1e-4f ? Vector3.Normalize(away) : -fwd;
                away = Vector3.Normalize(away + up * 0.3f);
                for (var i = 0; i < RagdollRig.Count; i++)
                    sim.Push(i, away * ((i <= RagdollRig.Head ? 3.2f : 1.2f) * share));
            }
            else if (d.KillId != Game.SuicideKillId)
            {
                var target = d.Headshot ? sim.Pos[RagdollRig.Head] : chest;
                var dir = target - d.Source;
                dir = dir.LengthSquared() > 1e-4f ? Vector3.Normalize(dir) : -fwd;
                var power = (d.GunPower > 0 ? d.GunPower : 2f) * share;
                var hit = d.Headshot ? RagdollRig.Head : d.HitPart is not (BloodPart.None or BloodPart.Front or BloodPart.Back)
                    ? RagdollActive.WoundParticle(d.HitPart, 1) // (the kill says where: the limb or the head)
                    : HitParticle(sim, d.Source, dir, ref rng);
                ShotPush(sim, hit, dir, power, d.Headshot);
            }
        }
        if (hatOff && body.Hat != null && body.Look == RagdollLook.Soldier)
            PopHat(body, ref rng);
    }

    /// <summary>
    /// A shot's push: every particle a share (BodyShare, weighted towards the torso, or the head for a headshot), and the
    /// hit particle (HitShare) and its neighbours (NeighbourShare) more, with a little lift (HitLift): off-centre hits
    /// twist the body. All in <see cref="RagdollTuning"/>.
    /// </summary>
    public static void ShotPush(Ragdoll sim, int hit, Vector3 dir, float power, bool headshot)
    {
        var t = RagdollTuning.Values;
        var w = headshot ? HeadShot : BodyShot;
        var body = power * t[(int)RT.BodyShare];
        for (var i = 0; i < RagdollRig.Count; i++)
            sim.Push(i, dir * (body * w[i]));
        var up = GravityFrames.Curved ? GravityFrames.UpAt(sim.Pos[hit]) : Vector3.UnitY;
        var lift = power * t[(int)RT.HitLift];
        sim.Push(hit, dir * (power * t[(int)RT.HitShare]) + up * lift);
        var near = power * t[(int)RT.NeighbourShare];
        for (int k = RagdollRig.NeighbourStart[hit], end = RagdollRig.NeighbourStart[hit + 1]; k < end; k++)
            sim.Push(RagdollRig.NeighbourList[k], dir * near + up * (lift * 0.5f));
        if (headshot)
            sim.Push(RagdollRig.Head, up * (power * 0.4f)); // the head snaps back and up
    }

    private static readonly byte[] TorsoTargets = [RagdollRig.Belly, RagdollRig.Back, RagdollRig.ShoulderR, RagdollRig.ShoulderL, RagdollRig.HipR, RagdollRig.HipL];

    /// <summary>
    /// The particle a body shot hit when the kill doesn't say where: aim a seeded few centimetres off the chest, then the
    /// torso particle nearest that line, the near side first.
    /// </summary>
    private static int HitParticle(Ragdoll sim, Vector3 source, Vector3 dir, ref Foliage.Rng rng)
    {
        var side = Vector3.Cross(dir, GravityFrames.UpAt(source)); // (a planet: across its local up)
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Vector3.UnitX;
        var off = side * ((rng.Next() - 0.5f) * 0.4f) + Vector3.Cross(side, dir) * ((rng.Next() - 0.5f) * 0.4f);
        var best = (int)RagdollRig.Belly;
        var bestScore = float.MaxValue;
        foreach (var i in TorsoTargets)
        {
            var rel = sim.Pos[i] - source - off;
            var along = Vector3.Dot(rel, dir);
            var perp = (rel - dir * along).Length();
            var score = perp + along * 0.25f;
            if (score < bestScore)
                (best, bestScore) = (i, score);
        }
        return best;
    }

    // ---- Blasts -------------------------------------------------------------------------------------------------

    /// <summary>
    /// A blast on every PC (grenade, exploding prop, strike): flings the bodies around it outwards, waking sleeping ones.
    /// Walls shield bodies too. A body just killed by this very blast already got it.
    /// </summary>
    public static void Blast(Vector3 center, float radius, float strength, double now)
    {
        if (!Enabled || !(strength > 0) || !(radius > 0))
            return;
        foreach (var b in Bodies)
        {
            if (!b.Live || b.HasBlast && now - b.Born < 0.35 && Vector3.DistanceSquared(b.BlastAt, center) < 1f)
                continue;
            BlastBody(b, center, radius, strength, false);
        }
    }

    /// <summary>Pushes one body's particles away from the blast (more near it). <paramref name="killed"/>: the kill's own blast (no line-of-sight test, always some push).</summary>
    private static bool BlastBody(RagdollBody body, Vector3 center, float radius, float strength, bool killed)
    {
        var sim = body.Sim;
        if (body.Gibbed)
        {
            // Only a hat left: a resting one flies again.
            if (!body.HatOff || !body.HatResting || Vector3.Distance(body.HatPos, center) > radius)
                return false;
            body.HatResting = false;
            body.HatVel = Vector3.Normalize(body.HatPos - center + GravityFrames.UpAt(body.HatPos)) * (strength * 0.6f);
            body.CacheCount = -1;
            return true;
        }
        strength *= RagdollTuning.Values[(int)RT.BlastScale];
        var pelvis = sim.Pelvis;
        if (Vector3.Distance(pelvis, center) > radius + 1.5f)
            return false;
        if (!killed && !Knockback.InSight(Physics, center, GravityFrames.Above(pelvis, 0.3f)))
            return false;
        for (var i = 0; i < RagdollRig.Count; i++)
        {
            var to = sim.Pos[i] - center;
            var dist = to.Length();
            var f = Math.Clamp(1f - dist / (radius + 0.5f), 0f, 1f);
            if (killed)
                f = MathF.Max(f, 0.2f);
            if (f <= 0)
                continue;
            var dir = dist > 0.05f ? to / dist : Vector3.UnitY;
            sim.Push(i, Vector3.Normalize(dir + (GravityFrames.Curved ? GravityFrames.UpAt(sim.Pos[i]) * 0.5f : new Vector3(0, 0.5f, 0))) * (strength * (0.3f + 0.7f * f)));
        }
        body.CacheCount = -1;
        if (body.Hat != null && !body.HatOff)
        {
            var rng = new Foliage.Rng((uint)body.Order * 2654435761u);
            PopHat(body, ref rng);
        }
        else if (body.HatOff && body.HatResting)
        {
            body.HatResting = false; // the hat flies again
            body.HatVel = Vector3.Normalize(body.HatPos - center + GravityFrames.UpAt(body.HatPos)) * (strength * 0.6f);
        }
        return true;
    }

    // ---- Hats ---------------------------------------------------------------------------------------------------

    private static Vector3 HeadSize => BodyModel.Stances[0].HeadSize;

    /// <summary>Knocks the hat off: it leaves the head with the head's speed, a hop and a spin.</summary>
    private static void PopHat(RagdollBody body, ref Foliage.Rng rng)
    {
        var sim = body.Sim;
        HeadFrame(sim.Pos, out var head);
        var frame = Matrix4x4.CreateTranslation(0, HeadSize.Y / 2, 0) * head;
        body.HatOff = true;
        body.HatResting = false;
        body.HatLand = 0;
        body.HatPos = frame.Translation;
        body.HatRot = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(frame));
        body.HatVel = sim.Velocity(RagdollRig.Head) * 1.1f + new Vector3((rng.Next() - 0.5f) * 1.5f, 2.2f + rng.Next(), (rng.Next() - 0.5f) * 1.5f);
        var axis = new Vector3(rng.Next() - 0.5f, rng.Next() - 0.5f, rng.Next() - 0.5f);
        body.HatAxis = axis.LengthSquared() > 1e-4f ? Vector3.Normalize(axis) : Vector3.UnitX;
        body.HatSpin = 5f + rng.Next() * 6f;
        body.CacheCount = -1;
    }

    /// <summary>One step of a flying hat: gravity, spin, and a short ray along its path; on something walkable it lies down on its side.</summary>
    private static void StepHat(RagdollBody b, PhysicsWorld world)
    {
        if (b.Hat == null || !b.HatOff)
            return;
        if (b.HatResting)
        {
            if (b.HatLand < 1f)
            {
                b.HatLand = MathF.Min(1f, b.HatLand + Ragdoll.Step / 0.15f);
                b.CacheCount = -1;
            }
            return;
        }
        if (GravityFrames.Curved)
            b.HatVel += GravityFrames.GravityAt(b.HatPos) * Ragdoll.Step; // a planet: towards its centre
        else
            b.HatVel.Y -= World.Gravity * Ragdoll.Step * World.GravityScale;
        var move = b.HatVel * Ragdoll.Step;
        var len = move.Length();
        if (len > 1e-5f && world.Raycast(b.HatPos, move / len, len + 0.06f, QueryFilter.All, out var hit))
        {
            if (GravityFrames.Curved && Vector3.Dot(hit.Normal, GravityFrames.UpAt(hit.Point)) > 0.5f)
            {
                // A planet: rest on the curved ground, upright to it.
                var upH = GravityFrames.UpAt(hit.Point);
                b.HatResting = true;
                b.HatRestPos = hit.Point + upH * MathF.Max(-b.Hat.Min.X, b.Hat.Max.X);
                b.HatRestRot = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateRotationZ(-MathF.PI / 2) * GravityFrames.Basis(hit.Point)));
                b.HatPos = hit.Point + upH * 0.05f;
                b.HatLand = 0;
                return;
            }
            if (!GravityFrames.Curved && hit.Normal.Y > 0.5f)
            {
                var rest = MathF.Max(-b.Hat.Min.X, b.Hat.Max.X);
                var e = Vector3.Transform(Vector3.UnitZ, b.HatRot);
                var yaw = MathF.Atan2(e.X, e.Z);
                b.HatResting = true;
                b.HatRestPos = hit.Point + new Vector3(0, rest, 0);
                b.HatRestRot = Quaternion.CreateFromRotationMatrix(Matrix4x4.CreateRotationZ(-MathF.PI / 2) * Matrix4x4.CreateRotationY(yaw));
                b.HatPos = hit.Point + new Vector3(0, 0.05f, 0);
                b.HatLand = 0;
                return;
            }
            b.HatVel = Vector3.Reflect(b.HatVel, hit.Normal) * 0.3f; // off a wall
            return;
        }
        b.HatPos += move;
        b.HatRot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(b.HatAxis, b.HatSpin * Ragdoll.Step) * b.HatRot);
        if (world.Underworld(b.HatPos, 500f)) // (a planetoid: under its ground, not under Y 0)
            b.HatResting = true;
    }

    // ---- Drawing --------------------------------------------------------------------------------------------------

    /// <summary>Where boxes go: the instance buffer (16 floats each, like <see cref="PropDebris.Write"/>) or straight to the renderer.</summary>
    private struct Sink
    {
        public float[]? Out;
        public int Start, Max, Count;
        public Renderer? G;
        public float Fade;

        /// <summary>Blood amount for the next boxes (negative: zombie ichor) and the body's pattern seed (instance floats 15 and 11).</summary>
        public float Blood, Seed;

        public void Box(Vector3 size, Vector3 center, in Matrix4x4 frame, Vector3 color)
        {
            if (G != null)
            {
                G.Draw(Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(center) * frame, color);
                Count++;
                return;
            }
            if (Out == null || Count >= Max)
                return;
            var o = (Start + Count) * PropDebris.FloatsPerPiece;
            var c = Vector3.Transform(center, frame);
            var q = Quaternion.CreateFromRotationMatrix(frame);
            Write(o, c, q, size, color);
        }

        /// <summary>A box with a full local matrix (scale, rotation, translation; hat boxes) under a rigid frame.</summary>
        public void Box(in Matrix4x4 local, in Matrix4x4 frame, Vector3 color)
        {
            if (G != null)
            {
                G.Draw(local * frame, color);
                Count++;
                return;
            }
            if (Out == null || Count >= Max || !Matrix4x4.Decompose(local, out var scale, out var rot, out var at))
                return;
            var o = (Start + Count) * PropDebris.FloatsPerPiece;
            var keep = Blood;
            Blood = 0; // hats stay clean
            Write(o, Vector3.Transform(at, frame), Quaternion.Concatenate(rot, Quaternion.CreateFromRotationMatrix(frame)), scale, color);
            Blood = keep;
        }

        private void Write(int o, Vector3 c, Quaternion q, Vector3 size, Vector3 color)
        {
            var s = Out!.AsSpan(o, PropDebris.FloatsPerPiece);
            s[0] = c.X;
            s[1] = c.Y;
            s[2] = c.Z;
            s[3] = Fade;
            s[4] = q.X;
            s[5] = q.Y;
            s[6] = q.Z;
            s[7] = q.W;
            s[8] = size.X;
            s[9] = size.Y;
            s[10] = size.Z;
            s[11] = Seed;
            s[12] = color.X;
            s[13] = color.Y;
            s[14] = color.Z;
            s[15] = Blood;
            Count++;
        }
    }

    private static float FadeOf(RagdollBody b) => (float)Math.Clamp((b.Until - _now) / FadeTime, 0, 1);

    /// <summary>
    /// Appends every body's boxes to the instance data after the first <paramref name="at"/> pieces (debris); returns the new
    /// count. A body that is completely still copies its cached boxes; a moving one is posed between its last two steps.
    /// </summary>
    public static int WriteInstances(float[] into, int at)
    {
        if (!Enabled)
            return at;
        const int f = PropDebris.FloatsPerPiece;
        foreach (var b in Bodies)
        {
            if (!b.Live)
                continue;
            var room = into.Length / f - at;
            if (room <= 0)
                break;
            var fade = FadeOf(b);
            if (b.Still)
            {
                if (b.CacheCount < 0)
                {
                    var cache = new Sink { Out = b.Cache, Max = RagdollBody.MaxBoxes, Fade = 1f };
                    Emit(b, 1f, ref cache);
                    b.CacheCount = cache.Count;
                }
                var n = Math.Min(b.CacheCount, room);
                Array.Copy(b.Cache, 0, into, at * f, n * f);
                if (fade < 1f)
                    for (var k = 0; k < n; k++)
                        into[(at + k) * f + 3] = fade;
                at += n;
                continue;
            }
            var sink = new Sink { Out = into, Start = at, Max = room, Fade = fade };
            Emit(b, b.Sim.Asleep ? 1f : _alpha, ref sink);
            at += sink.Count;
        }
        return at;
    }

    /// <summary>Fallback when the instanced path is unavailable: draws every body box by box (no fade: gone at half-faded).</summary>
    public static int DrawImmediate(Renderer g)
    {
        if (!Enabled)
            return 0;
        var n = 0;
        foreach (var b in Bodies)
        {
            if (!b.Live || FadeOf(b) < 0.5f)
                continue;
            var sink = new Sink { G = g, Fade = 1f };
            Emit(b, b.Sim.Asleep ? 1f : _alpha, ref sink);
            n += sink.Count;
        }
        return n;
    }

    /// <summary>Self-test: how many boxes a body draws (written into a scratch buffer), and the first one's centre and fade.</summary>
    public static int CountBoxes(RagdollBody b, float[] scratch)
    {
        var sink = new Sink { Out = scratch, Max = scratch.Length / PropDebris.FloatsPerPiece, Fade = 1f };
        Emit(b, 1f, ref sink);
        return sink.Count;
    }

    /// <summary>A rigid frame from three orthonormal axes and an origin (row vectors, like <see cref="Arms.BoneFrame"/>).</summary>
    private static Matrix4x4 Frame(Vector3 x, Vector3 y, Vector3 z, Vector3 at) =>
        new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, at.X, at.Y, at.Z, 1);

    /// <summary>The head's frame: at the head particle, up from the shoulders' midpoint through it, right like the torso.</summary>
    private static void HeadFrame(ReadOnlySpan<Vector3> q, out Matrix4x4 head)
    {
        Ragdoll.TorsoAxes(q, out var right, out var up, out _);
        var neck = (q[RagdollRig.ShoulderR] + q[RagdollRig.ShoulderL]) * 0.5f;
        var hu = q[RagdollRig.Head] - neck;
        hu = hu.LengthSquared() > 1e-8f ? Vector3.Normalize(hu) : up;
        var hr = right - hu * Vector3.Dot(right, hu);
        hr = hr.LengthSquared() > 1e-8f ? Vector3.Normalize(hr) : right;
        head = Frame(hr, hu, Vector3.Cross(hr, hu), q[RagdollRig.Head]);
    }

    private static readonly Matrix4x4[] Bones = new Matrix4x4[3];

    /// <summary>All of a body's boxes, posed <paramref name="alpha"/> of the way from its last step to its current one.</summary>
    private static void Emit(RagdollBody b, float alpha, ref Sink sink)
    {
        if (b.Gibbed)
        {
            // Blown apart (the gibs draw themselves): only the hat, flying or lying on its side.
            if (b.Hat is { } gibHat && b.HatOff)
            {
                var land = b.HatResting ? b.HatLand : 0f;
                var gf = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(b.HatRot, b.HatRestRot, land));
                gf.Translation = b.HatResting ? Vector3.Lerp(b.HatPos, b.HatRestPos, land) : b.HatPos;
                foreach (var box in gibHat.Boxes)
                    if (!box.Glass) // (the sink draws solid boxes only: a visor is left out)
                        sink.Box(box.Local, gf, box.Color);
            }
            return;
        }
        var sim = b.Sim;
        Span<Vector3> q = stackalloc Vector3[RagdollRig.Count];
        for (var i = 0; i < RagdollRig.Count; i++)
            q[i] = alpha >= 1f ? sim.Pos[i] : Vector3.Lerp(sim.Last[i], sim.Pos[i], alpha);
        Ragdoll.TorsoAxes(q, out var right, out var up, out var back);
        var midHip = (q[RagdollRig.HipR] + q[RagdollRig.HipL]) * 0.5f;
        var midSh = (q[RagdollRig.ShoulderR] + q[RagdollRig.ShoulderL]) * 0.5f;
        var fwd = -back;
        var zombie = b.Look == RagdollLook.Zombie;
        var bl = b.Blood;
        float Bleed(BloodPart part) => zombie ? -bl[(int)part] : bl[(int)part];
        sink.Seed = b.BloodSeed;

        // Legs (both looks): thigh, shin and a foot pointing the way the body faces.
        var bones = Bones;
        for (var side = 0; side < 2; side++)
        {
            var hip = q[RagdollRig.HipR + side];
            var knee = q[RagdollRig.KneeR + side * 2];
            var foot = q[RagdollRig.FootR + side * 2];
            bones[0] = Arms.BoneFrame(hip, knee, fwd);
            bones[1] = Arms.BoneFrame(knee, foot, fwd);
            var shinUp = knee - foot;
            shinUp = shinUp.LengthSquared() > 1e-8f ? Vector3.Normalize(shinUp) : up;
            var toes = fwd - shinUp * Vector3.Dot(fwd, shinUp);
            toes = toes.LengthSquared() > 1e-6f ? Vector3.Normalize(toes) : -up;
            bones[2] = Arms.BoneFrame(foot, foot + toes, shinUp);
            sink.Blood = Bleed(side == 0 ? BloodPart.LegR : BloodPart.LegL);
            if (b.Look == RagdollLook.Zombie)
            {
                if ((b.ZLimbs & (4 << side)) != 0)
                    continue; // that leg came off (ZombieLimbs.cs)
                var thigh = Vector3.Distance(hip, knee);
                var shin = Vector3.Distance(knee, foot);
                sink.Box(new Vector3(0.22f, 0.24f, thigh + 0.08f), new Vector3(0, 0, -thigh / 2), bones[0], b.ZPants);
                sink.Box(new Vector3(0.2f, 0.22f, shin + 0.06f), new Vector3(0, 0, -shin / 2), bones[1], b.ZPants * 0.9f);
                continue;
            }
            foreach (var part in LegAnimator.LegParts)
                sink.Box(part.Size, part.Center, bones[part.Bone - 1], b.Legs.Of(part.Paint));
        }

        // Arms: upper arm and forearm from shoulder, elbow and hand, the elbow's pole outwards and down.
        for (var side = 0; side < 2; side++)
        {
            var sgn = side == 0 ? 1f : -1f;
            var sh = q[RagdollRig.ShoulderR + side];
            var el = q[RagdollRig.ElbowR + side * 2];
            var ha = q[RagdollRig.HandR + side * 2];
            var pole = right * sgn - up * 0.8f + back * 0.3f;
            var ua = Arms.BoneFrame(sh, el, pole);
            var fa = Arms.BoneFrame(el, ha, pole);
            float u = RagdollRig.UpperArm, fl = RagdollRig.Forearm;
            sink.Blood = Bleed(side == 0 ? BloodPart.ArmR : BloodPart.ArmL);
            if (b.Look == RagdollLook.Zombie)
            {
                if ((b.ZLimbs & (1 << side)) != 0)
                    continue; // that arm came off (ZombieLimbs.cs)
                var skin = b.ZSkin * 0.92f;
                sink.Box(new Vector3(0.13f, 0.13f, u + 0.04f), new Vector3(0, 0, -u / 2), ua, skin);
                sink.Box(new Vector3(0.12f, 0.12f, fl + 0.06f), new Vector3(0, 0, -fl / 2), fa, skin);
                continue;
            }
            const float t = 0.11f, k = 1.3f;
            var c = b.Arms;
            sink.Box(new Vector3(t, t, u + t * 0.3f), new Vector3(0, 0, -u * 0.5f), ua, c.Sleeve);
            sink.Box(new Vector3(t * 0.95f), Vector3.Zero, fa, c.Sleeve * 0.92f); // elbow
            sink.Box(new Vector3(t * 0.84f, t * 0.8f, fl * 0.8f), new Vector3(0, 0, -fl * 0.4f), fa, c.Sleeve);
            sink.Box(new Vector3(t * 0.9f, t * 0.86f, fl * 0.26f), new Vector3(0, 0, -fl * 0.87f), fa, c.Cuff);
            var wrist = Arms.Wrists[(int)HandShape.Flat];
            var hand = fa;
            hand.Translation = ha - Vector3.TransformNormal(new Vector3(wrist.X * sgn, wrist.Y, wrist.Z) * k, fa);
            foreach (var p in Arms.Shapes[(int)HandShape.Flat])
                sink.Box(p.Size * k, new Vector3(p.Center.X * sgn, p.Center.Y, p.Center.Z) * k, hand, p.Finger ? c.Fingers : c.Glove);
        }

        if (b.Look == RagdollLook.Zombie)
        {
            // Torn shirt, belly and head ride on the hips (Program.DrawZombie's upper-body frame).
            var upper = Frame(right, up, back, midHip);
            var zc = BodyColors.Zombie(b.ZShirt, b.ZSkin);
            foreach (var p in BodyModel.ZombieParts)
            {
                sink.Blood = Bleed(p.Center.Y > 0.6f ? BloodPart.Head : bl[(int)BloodPart.Front] >= bl[(int)BloodPart.Back] ? BloodPart.Front : BloodPart.Back);
                sink.Box(p.Size, p.Center, upper, zc.Of(p.Paint));
            }
            sink.Blood = 0;
            for (var k = ZombieDressLook.Count(b.ZDress) - 1; k >= 0; k--)
                if (ZombieDressLook.UpperPiece(b.ZDress, k, out var ds, out var dc, out var dcol))
                    sink.Box(ds, dc, upper, dcol);
            return;
        }

        // Pelvis, torso and head (the living body's parts, stance 0).
        var pp = LegAnimator.PelvisPart;
        sink.Blood = 0.5f * MathF.Max(bl[(int)BloodPart.LegR], bl[(int)BloodPart.LegL]);
        sink.Box(pp.Size, pp.Center, Frame(right, up, back, midHip + up * 0.04f), b.Legs.Of(pp.Paint));
        var torso = Frame(right, up, back, Vector3.Lerp(midHip, midSh, RagdollRig.TorsoAlong));
        EmitParts(b.Torso, torso, ref sink, bl, torsoParts: true);
        HeadFrame(q, out var head);
        EmitParts(b.Head, head, ref sink, bl, torsoParts: false);
        sink.Blood = 0;

        // The hat: on the head, flying, or lying on its side.
        if (b.Hat is not { } hat)
            return;
        Matrix4x4 hf;
        if (!b.HatOff)
            hf = Matrix4x4.CreateTranslation(0, HeadSize.Y / 2, 0) * head;
        else
        {
            var land = b.HatResting ? b.HatLand : 0f;
            hf = Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(b.HatRot, b.HatRestRot, land));
            hf.Translation = b.HatResting ? Vector3.Lerp(b.HatPos, b.HatRestPos, land) : b.HatPos;
        }
        foreach (var box in hat.Boxes)
            if (!box.Glass) // (the sink draws solid boxes only: a visor is left out)
                sink.Box(box.Local, hf, box.Color);
    }

    private static void EmitParts(BodyParts parts, in Matrix4x4 frame, ref Sink sink, float[] blood, bool torsoParts)
    {
        float front = blood[(int)BloodPart.Front], backB = blood[(int)BloodPart.Back];
        var sides = 0.6f * MathF.Max(blood[(int)BloodPart.ArmL], blood[(int)BloodPart.ArmR]);
        for (var i = 0; i < parts.Count; i++)
        {
            ref readonly var l = ref parts.Local[i];
            // Torso boxes: front plate and pouches take the front's blood, the back plate the back's, the rest the worse of both (and the arms');
            // head boxes the head's.
            var z = l.Translation.Z;
            sink.Blood = !torsoParts ? blood[(int)BloodPart.Head] : z < -0.12f ? front : z > 0.12f ? backB : MathF.Max(MathF.Max(front, backB), sides);
            sink.Box(new Vector3(l.M11, l.M22, l.M33), l.Translation, frame, parts.Draws[i].Color);
        }
    }

    // ---- Stats --------------------------------------------------------------------------------------------------

    /// <summary>One line for the smoke log: bodies, awake, steps and the simulation's CPU per frame since the last read.</summary>
    public static string Stats
    {
        get
        {
            var fr = Math.Max(_frames, 1);
            var s = $"{LiveCount} bodies ({AwakeCount} awake, {ActiveCount().All} powered), {_spawned} spawned, {_steps} steps in {_frames} frames, sim {_simTicks * 1000.0 / Stopwatch.Frequency / fr:0.000} ms/frame avg, "
                    + $"{_worstSimTicks * 1000.0 / Stopwatch.Frequency:0.000} ms worst, {Ragdoll.Gathers} gathers";
            _simTicks = _worstSimTicks = 0;
            _frames = _steps = _spawned = 0;
            return s;
        }
    }
}
