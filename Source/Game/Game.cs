using System.Numerics;
using Brutal.RakNetApi;

using CallOfSlop.Platform.Steam;

namespace CallOfSlop;

/// <summary>Visual-only effect: a bullet tracer that fades out.</summary>
public struct Tracer
{
    public Vector3 From;
    public Vector3 To;
    public Vector3 Color;
    public float Width;
    public double Born;

    /// <summary>Metres per second the round is drawn travelling at (0: the usual instant streak; a slow round's slug, Game.TracerSpeed).</summary>
    public float Speed;

    /// <summary>Seconds it lasts (0: 0.25 s, the instant streak's fade).</summary>
    public float Life;

    /// <summary>A travelling round's arc: how far above the straight line it flies at the middle (metres; 0: straight).</summary>
    public float Bow;

    /// <summary>m/s the muzzle end moves at: the firing body's speed, so a ship's tracers leave its gun however fast it goes (default: none).</summary>
    public Vector3 Carry;

    /// <summary>The far end moves with <see cref="Carry"/> too (the round hit nothing: it flies on with its ship's speed).</summary>
    public bool CarryEnd;
}

/// <summary>Ammo / reload state of one weapon slot in the local player's loadout.</summary>
public sealed class WeaponState(WeaponDef def)
{
    public WeaponDef Def = def;
    public int Ammo = def.Mag;

    /// <summary>Rounds left outside the magazine (-1: endless, every mode but Zombies).</summary>
    public int Reserve = -1;
    public double ReloadUntil;
    public double ReloadStarted;

    /// <summary>Built weapons whose receivers fire at their own rates: each receiver's trigger and feed (GameFireGroups.cs).</summary>
    public FireGroupState? Groups;
}

public readonly record struct FeedEntry(double Time, string Text, bool Mine, System.Numerics.Vector3 Colour = default);

/// <summary>
/// Multiplayer game session with prediction-based netcode and weapon loadouts.
///
/// Both sides run the same fixed 60 Hz simulation (<see cref="World.Simulate"/>).
///   - Server (host): authoritative. Consumes each client's input commands from a small jitter
///     buffer, keeps 2 s of position history per player, and resolves shots with lag compensation
///     (rewinding targets to the tick the shooter was looking at). It validates weapon ownership,
///     fire rate, spread and movement speed against the weapon stats.
///   - Client: predicts its own movement instantly from local input, then reconciles: when a
///     snapshot acknowledges input N, it resets to the server state and replays inputs N+1..now.
///     Remote players are drawn slightly in the past, interpolated between buffered snapshots.
/// </summary>
public sealed partial class Game : IDisposable
{
    /// <summary>
    /// The player id space: every body with a player id (people, lobby bots, Sandbox spawned bots, story people) is under
    /// this. Ids 0 to <see cref="MaxPeople"/> - 1 are the lobby's seats (people and the arena modes' bots, each map's own
    /// limit up to that: GameLobby.cs); ids from <see cref="MaxPeople"/> up are for bodies the world spawns (Sandbox spawns,
    /// story people: <see cref="FreeNpcId"/>), so hundreds of them never take a seat a person joining needs. Owner bytes
    /// from here up are players away from a saved world (<see cref="WorldSession.OfflineBase"/>), and 255 is nobody.
    /// </summary>
    public const int MaxPlayers = 224;

    /// <summary>The lobby's seats: people and lobby bots (each map has its own limit up to this: GameLobby.cs).</summary>
    public const int MaxPeople = Map.HardMaxPlayers;
    private const int InputRedundancy = 4;
    private const int JitterBufferTarget = 2;
    private const int MaxStarvedTicks = 4;

    /// <summary>
    /// The world this game plays in (map, collision, gravity: <see cref="WorldContext"/>), entered before every tick and
    /// packet. Its own from the start, so several Games can run in one process on different maps (free travel).
    /// </summary>
    public readonly WorldContext Place;

    public readonly NetPeer Net;
    public Audio Audio; // (free travel swaps a link's for a silent one while its player is away: Program.Travel.cs)
    public bool IsServer => Net.IsServer;

    public readonly Dictionary<byte, Player> Players = new();
    public readonly List<Tracer> Tracers = new();

    /// <summary>Client: how many other players' shots (Msg.Shot) arrived, by shooter id.</summary>
    public readonly int[] ShotsSeen = new int[256];
    public readonly List<FeedEntry> Feed = new();

    // ---- Local player -----------------------------------------------------
    public byte LocalId = byte.MaxValue;
    public Player? Local => Players.GetValueOrDefault(LocalId);
    public bool HasLocalPlayer => Players.ContainsKey(LocalId);

    /// <summary>Set by the input code every frame. Look is applied immediately; buttons are sampled each tick.</summary>
    public float LookYaw;
    public float LookPitch;
    public Buttons HeldButtons;
    public bool AimHeld;

    // ---- Loadout / weapons ---------------------------------------------------
    public byte ChosenPrimary = Weapons.DefaultPrimary.Id; // what the player picked in the menu
    public byte ChosenSecondary = Weapons.DefaultSecondary.Id;
    public uint ChosenPrimaryKit, ChosenSecondaryKit; // attachments picked in the gunsmith
    public PerkSet ChosenPerks = PerkSet.Empty;
    public readonly WeaponState[] Slots = [new(Weapons.DefaultPrimary), new(Weapons.DefaultSecondary), new(Weapons.DefaultPrimary), new(Weapons.DefaultSecondary)]; // 3-4: the Zombies slot upgrade (GameCart.cs)
    public int ActiveSlot;
    public WeaponState Active => Slots[ActiveSlot];
    public double EquipUntil;
    public double NextFireTime;
    public double LastShotTime = -10;
    public bool Aiming;
    public float AimT; // 0..1 aim-down-sights blend
    public float Bloom; // extra spread from sustained fire (radians)

    /// <summary>The local player's recoil: spray pattern, recovery, and the visual shake/punch/kick (see Recoil.cs).</summary>
    public readonly RecoilState LocalRecoil = new();

    /// <summary>Viewmodel kick from recoil right now (decays to zero). For Program.DrawViewModel.</summary>
    public WeaponKick WeaponKick => LocalRecoil.Kick;

    /// <summary>Render-only camera offset from recoil (shake and punch). Never changes the actual aim.</summary>
    public CameraKick RecoilCamera => LocalRecoil.Camera;
    private int _burstLeft;
    public string LoadoutNotice = "";

    // ---- Feedback ----------------------------------------------------------
    public double MuzzleFlashUntil;
    public double HitMarkerUntil;
    public bool HitMarkerHead;
    /// <summary>The hit marker showing now is for a shot that hit only a build (a construct's part), drawn in its own colour (Program.cs).</summary>
    public bool HitMarkerBuild;
    public double DamageFlashUntil;
    public bool Disconnected;
    public string Status = "";

    // ---- Simulation clock ---------------------------------------------------
    public uint ServerTick;
    private double _accumulator;
    private float _alpha;

    // ---- Client prediction ------------------------------------------------
    private uint _nextSeq = 1;
    /// <summary>Most unacknowledged input commands a client keeps (the oldest goes past it).</summary>
    public const int MaxPendingInputs = 240;

    // At its full size from the start: growing it when acks fall behind (a hitch) allocated in a steady frame.
    private readonly List<InputCmd> _pendingInputs = new(MaxPendingInputs + 1);
    private Vector3 _correction;

    /// <summary>How far (m) a rider's correction is eased, not snapped: a fast deck's lag on landing (ConstructRide.cs).</summary>
    private const float RideEaseMax = 8f;
    public float LastCorrection;
    private bool _localInitialized;

    // ---- Client interpolation clock -----------------------------------------
    public double RenderTick;
    private bool _clockStarted;
    private double _lastSnapTime;
    private uint _lastSnapTick;
    private double _jitterTicks = 1;
    public double InterpDelayTicks => Math.Clamp(World.SnapshotEvery * 2 + _jitterTicks * 3, 3, 18);

    private int _lastHealth = World.MaxHealth;
    private bool _wasAlive; // false: you start each session waiting to deploy
    private double _nextInfoLog;
    private uint _shotSeed;

    // ---- Server bookkeeping -------------------------------------------------
    private readonly Dictionary<ulong, (RakNetGUID Guid, byte Id)> _clients = new();
    private readonly PacketWriter _w = new();
    private readonly PacketWriter _body = new();
    private readonly Random _rng = NextRng();

    /// <summary>
    /// Self-test: the seed the next <see cref="Game"/> created takes for its server randomness (spawn picks, bot choices),
    /// so a bot match can be replayed exactly. Used once, then cleared; null (the default): an unseeded generator.
    /// </summary>
    public static int? SeedNextGame;

    private static Random NextRng()
    {
        var seed = SeedNextGame;
        SeedNextGame = null;
        return seed is { } s ? new Random(s) : new Random();
    }

    public readonly string LocalName;

    public Game(NetPeer net, Audio audio, string playerName, byte primary, byte secondary, int bots = 0,
        BotDifficulty botSkill = BotDifficulty.Normal, byte mapId = 0,
        ThrowableKind grenade = ThrowableKind.None, ThrowableKind equipment = ThrowableKind.None, uint primaryKit = 0, uint secondaryKit = 0,
        PerkSet? perks = null)
    {
        Place = WorldContext.Fork(net.IsServer ? "server" : "client");
        World.Enter(Place);
        SandboxHands.LiftShare = ShellLiftShare; // (a worn shell frame's "lift", on both sides: a client's own pre-check agrees with the server, GameRobotShell.cs)
        SandboxHands.ReachShare = ShellReachShare; // (a big frame reaches further with the attach tool and the beam, on both sides: GameRobotShell.cs)
        SandboxHands.GripHolds = ShellGripHolds; // (a grip arm holds a piece while the welder arm works: GameRobotShell.cs)
        World.GravitySetting = 100; // a new session starts at the map's own gravity (the host sets GravityPercent; clients learn it)
        World.GravityScale = 1f;
        ChosenPerks = (perks ?? PerkSet.Empty).Sanitized();
        ChosenPrimaryKit = primaryKit;
        ChosenSecondaryKit = secondaryKit;
        ChosenGrenade = grenade;
        ChosenEquipment = equipment;
        if (net.IsServer)
        {
            World.SetMap(Maps.Get(mapId)); // clients get the map from the server's Welcome
            World.Map.OpenAllDoors(); // a Zombies map in another mode is one big map (the Zombies mode shuts them again)
            // Work these out now, not in a tick: generated objectives probe the map ~10 ms (first needed when match 2 starts).
            _ = World.Map.Objectives;
            _ = World.Physics;
            NavSearch.Prepare();
        }
        Net = net;
        Audio = audio;
        LocalName = Settings.Clean(playerName);
        ChosenPrimary = primary;
        ChosenSecondary = secondary;
        _shotSeed = (uint)Environment.TickCount;

        if (IsServer)
        {
            LocalId = 0;
            var host = new Player
            {
                Id = 0, Name = LocalName, WantPrimary = primary, WantSecondary = secondary, WantGrenade = grenade, WantEquipment = equipment,
                WantPrimaryKit = primaryKit, WantSecondaryKit = secondaryKit, WantPerks = ChosenPerks,
                MpPrimary = primary, MpSecondary = secondary, MpPrimaryKit = primaryKit, MpSecondaryKit = secondaryKit,
            };
            Players[0] = host;
            PlaceWaiting(host, 0); // you pick a loadout and click Respawn to drop in
            OnLocalSpawn(host);
            WantedBots = Math.Clamp(bots, 0, MaxPeople - 1);
            _botSkill = botSkill;
            for (var i = 0; i < bots && FreeId() != null; i++) // the map's limit caps it (GameLobby.cs)
                AddBot(botSkill);
            Status = net.IsOffline ? "Single player" : "Hosting";
        }
        else
        {
            Status = "Connecting...";
        }
    }

    /// <summary>
    /// Call once a session is set up, while the loadout screen opens (not in a tick): a full garbage collection now
    /// clears whatever the last game or the menus left and moves everything this game built out of the young
    /// generations, so the collections that happen during the match have little to do (the bot-match self-test saw
    /// 6-34 ms collection pauses inside ticks without this).
    /// </summary>
    public static void SettleMemory()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    // =====================================================================
    // Per-frame update
    // =====================================================================

    public void Update(double now, double frameDt)
    {
        World.Enter(Place); // (free when it is the only Game: WorldContext.cs)
        OpeningNow = now; // (the survival opening's beats are timed on this: GameSandboxOpening.cs)
        HullLoft.PumpPanels(); // formed panels seen for the first time: their facets, a slice a tick (HullLoft.Panels.cs)
        AllocProfile.Mark("poll");
        if (!Net.IsOffline)
        {
            using var _ = Perf.Measure(PerfArea.NetReceive); // the perf window (Source/Perf)
            _pollNow = now;
            Net.Poll(_onPacket ??= new NetPeer.PacketHandler((sender, data) => OnPacketSafe(sender, data, _pollNow))); // a bad packet is dropped, not fatal (GamePacketSafety.cs)
            TickSteamAuthClient(); // a client on Steam proves itself to a host on Steam, once (GameSteamAuth.cs)
        }

        AllocProfile.Mark("frame: weapon state");
        var visuals = Perf.Measure(PerfArea.Visuals);
        UpdateWeaponState(now, (float)frameDt);
        AllocProfile.Mark("frame: carts, throwables");
        UpdateCartControls(now); // a manned push cart: view inside its traverse, jump / sprint steps off (GameZombies.cs)
        UpdateThrowableEffects(now, (float)frameDt);
        UpdateWalkerFeel(); // walkers' footfalls: their thump and the riders' shake (GameWalkerFeel.cs)
        AllocProfile.Mark("frame: tactical, streaks, advert");
        UpdateTacticalEffects(now, (float)frameDt); // decoy shots, sensor beeps, flash deafness (GameTactical.cs)
        UpdateStreakEffects(now, (float)frameDt);
        TickServerAdvert(now);
        TickWeaponTweaks(now); // host: send the weapon tweak window's changes (GameWeaponTweaks.cs)
        visuals.Dispose();

        if (StressOn)
            StressNoteFrame(frameDt); // (ZombiesCrowdStress.cs)
        var timeScale = TimeScale; // creative Sandbox's game speed: more whole ticks, never a bigger one (GameTimeScale.cs)
        _accumulator += frameDt * timeScale;
        var steps = 0;
        while (_accumulator >= World.TickDt && steps++ < 8 * timeScale)
        {
            _accumulator -= World.TickDt;
            if (IsServer)
            {
                using var _ = Perf.Measure(PerfArea.ServerTick);
                var stressT0 = StressBeginTick(); // a horde stress round times its ticks for its summary (ZombiesCrowdStress.cs)
                AllocProfile.TickStart(); // (the benchmark's slow-tick trace: AllocProfile.cs; off, a bool test)
                ServerTickStep(now);
                AllocProfile.TickEnd(ServerTick);
                StressEndTick(stressT0);
            }
            else
            {
                using var _ = Perf.Measure(PerfArea.ClientTick);
                ClientTickStep();
            }
        }
        if (_accumulator > World.TickDt)
            _accumulator = 0;
        if (IsServer)
            TimeScaleCount(now, Math.Min(steps, 8 * timeScale));
        _alpha = (float)(_accumulator / World.TickDt);

        AllocProfile.Mark("frame after ticks");
        using var after = Perf.Measure(PerfArea.Visuals);
        if (!IsServer)
        {
            AdvanceInterpolationClock(now, frameDt);
            ClientTickMatch(frameDt);
        }

        FollowMoverYaw(); // before the render states: the view turns with a rotating platform under you
        AllocProfile.Mark("render states");
        UpdateRenderStates((float)frameDt);
        UpdateSandboxSeats(now, (float)frameDt);
        AllocProfile.Mark("frame visuals");
        UpdateLauncherVisuals(now, (float)frameDt); // rockets drawn between ticks, trails, motors, the lock-on (GameLaunchersNet.cs)
        UpdateZombiesFrame(now, (float)frameDt); // Zombies: where zombies are drawn, points popups (ZombiesNet.cs)
        UpdatePveFrame(now, (float)frameDt); // Co-op: where enemies are drawn (GamePveNet.cs)
        AllocProfile.Mark("feedback");
        UpdateFeedback(now);
        UpdatePerkFeedback(now);
        AllocProfile.Mark("sounds");
        UpdateSounds(now); // footsteps, reverb (GameSounds.cs)
        AllocProfile.Stop();
        if (IsServer && Host == null)
            UpdatePlaces(now, frameDt); // free travel: the planetoids running beside this game tick in their own worlds (GameTravel.cs)
    }

    /// <summary>The packet handler for <see cref="NetPeer.Poll"/>, made once (a lambda per frame would allocate), and its clock.</summary>
    private NetPeer.PacketHandler? _onPacket;

    private double _pollNow;

    /// <summary>
    /// Where <see cref="LookYaw"/> and <see cref="LookPitch"/> are measured: on a planet map they're relative to the tangent
    /// frame at this point (the local player's position, carried along every tick; GravityFrames.cs). Unused elsewhere.
    /// </summary>
    public Vector3 LookFrame;

    /// <summary>The world direction of a local look (yaw and pitch at <see cref="LookFrame"/>).</summary>
    public Vector3 LookDir(float yaw, float pitch) => GravityFrames.Curved ? GravityFrames.Forward(LookFrame, yaw, pitch) : World.Forward(yaw, pitch);

    /// <summary>A planet: carry the local look to the frame at the local player's position (no turn when walking round it).</summary>
    public void TransportLook()
    {
        if (!GravityFrames.Curved || Local is not { } me)
            return;
        GravityFrames.Transport(ref LookYaw, ref LookPitch, LookFrame, me.Position);
        LookFrame = me.Position;
    }

    /// <summary>The local player's move speed: the gun's, or the Sandbox's tools' own (full, whatever gun is slung), times what slows anyone.</summary>
    internal float LocalMoveSpeed(WeaponDef def)
    {
        var tool = SandboxOn && Local is { } me && SandboxHands.Hand(me.Id).Tool != ConstructTool.None; // (the attach, link and paint tools, the physics gun: the gun's away)
        return Perks.MoveSpeed(Local?.Perks ?? PerkSet.Empty, tool ? 1f : def.Mobility, Aiming && !tool) * LocalStunMove() * LocalStreakMove() * ZombieMoveMult(Local) * ShellMoveMult(Local); // Lightweight, Stalker; a stun slows you (GameTactical.cs); Zombies' Fleetfoot Fizz
    }

    /// <summary>The fastest a client's input may ask for: its fastest gun, and full in the Sandbox, where a tool can be out (it isn't tied to the tool, so a switch on its way doesn't pull the player back).</summary>
    internal byte MaxMoveSpeed(Player p) => (byte)Math.Clamp((int)MathF.Round(Perks.MoveSpeed(p.Perks, MathF.Max(SandboxOn ? 1f : 0f, MathF.Max(p.DefFor(p.Primary).Mobility, p.DefFor(p.Secondary).Mobility)), false) * ZombieMoveMult(p) * ShellMoveMult(p) * 100), 1, 200);

    private InputCmd SampleLocalInput(uint seq)
    {
        RideLookSync(); // (before the planet's transport: a look change since the last frame counts in the construct's frame)
        SeatFrameSync(); // (the same for a seat's frame: GameSandbox.cs)
        TransportLook();
        RideLookRead();
        SeatFrameRead();
        var def = Active.Def;
        var speed = SpiderCutHolds ? 0.01f : LocalMoveSpeed(def); // (a Spider's cutter held: it stands still, GameSpiderCutter.cs)
        var ride = RideInput(); // contraption space: the look in the construct's frame (GameSandboxRide.cs)
        return ZombieInput(Local, new InputCmd // downed in Zombies: a slow crawl (ZombieBots.cs)
        {
            RideBody = ride.Body, RideYaw = ride.Yaw, RidePitch = ride.Pitch,
            Seq = seq,
            Buttons = CartInputButtons(HeldButtons), // no walking while you man a cart (GameZombies.cs)
            Yaw = LookYaw,
            Pitch = LookPitch,
            Weapon = def.Id,
            SpeedPct = (byte)Math.Clamp((int)MathF.Round(speed * 100), 1, 200),
            Noclip = Local is { NoclipWanted: true },
            Roll = MmuCmdRoll(), // a worn MMU's roll about the look (GameSandboxMmu.cs)
            MmuCoast = MmuCoasting, // a worn MMU's dampeners off (GameSandboxMmu.cs)
            MagBoots = MagBootsOn, // magnet boots (GameSandboxMagBoots.cs)
            NoclipBoard = NoclipBoardTake(out var boardAt), // the Board inside key, once (GameNoclip.cs)
            NoclipBoardAt = boardAt,
        });
    }

    private void UpdateRenderStates(float dt)
    {
        _correction *= MathF.Exp(-12f * dt);

        foreach (var p in Players.Values)
        {
            if (p.Id == LocalId)
            {
                p.RenderPosition = Vector3.Lerp(p.PrevPosition, p.Position, _alpha) + (IsServer ? Vector3.Zero : _correction);
                p.RenderYaw = p.Yaw = LookYaw;
                p.RenderPitch = p.Pitch = LookPitch;
                p.Weapon = Active.Def.Id;
            }
            else if (IsServer)
            {
                p.RenderPosition = Vector3.Lerp(p.PrevPosition, p.Position, _alpha);
                p.RenderYaw = p.Yaw;
                p.RenderPitch = p.Pitch;
            }
            else
            {
                SampleSnapshots(p, RenderTick);
                CarryRemoteRender(p); // standing on a moving platform: keep them on it as it's drawn
            }

            if (p.Id == LocalId || IsServer)
            {
                p.RenderStance = p.Sim.Stance;
                p.RenderVelocity = p.Sim.Noclip ? Vector3.Zero : p.Sim.Velocity; // (a noclip flyer floats, as in SampleSnapshots)
                p.RenderGrounded = p.Sim.Grounded;
                p.RenderMantling = p.Sim.MantleTicks > 0;
            }
            // Ease the eye height so stance changes glide instead of snapping the camera.
            p.RenderEyeHeight += (ShellFrames.EyeOf(p, p.RenderStance) - p.RenderEyeHeight) * (1f - MathF.Exp(-14f * dt)); // (a robot shell's frame: a Mining Shell's eye is higher)
        }
    }

    private void UpdateFeedback(double now)
    {
        if (Local is { } local)
        {
            if (local.Alive && local.Health < _lastHealth)
            {
                DamageFlashUntil = now + 0.25;
                Audio.Effect(Sfx.Hurt, 0.6f);
            }
            if (!local.Alive && _wasAlive)
            {
                DamageFlashUntil = now + 0.4;
                Audio.Effect(Sfx.Death, 0.6f);
                LocalDeathTime = now;
                RespawnRequested = false;
            }
            if (local.Alive && !_wasAlive)
            {
                Audio.Effect(Sfx.Respawn, 0.5f);
                RespawnRequested = false;
            }
            _lastHealth = local.Alive ? local.Health : 0;
            _wasAlive = local.Alive;
        }

        // (Plain loops, not RemoveAll with a lambda: that would allocate a closure every frame.)
        var kept = 0;
        for (var i = 0; i < Tracers.Count; i++)
        {
            var t = Tracers[i];
            if (now - t.Born > (t.Life > 0 ? t.Life : 0.25))
                continue;
            if (kept != i)
                Tracers[kept] = t; // (one pass: a long-lived crowd of rounds doesn't shift the list per removal)
            kept++;
        }
        if (kept < Tracers.Count)
            Tracers.RemoveRange(kept, Tracers.Count - kept);
        for (var i = Feed.Count - 1; i >= 0; i--)
            if (now - Feed[i].Time > 8)
                Feed.RemoveAt(i);
        while (Feed.Count > 6)
            Feed.RemoveAt(0);
    }

    // =====================================================================
    // Local weapons
    // =====================================================================

    private void UpdateWeaponState(double now, float dt)
    {
        LocalInfiniteAmmo(now); // Zombies' Infinite Ammo: every magazine full, no reloads (ZombiesPowerUps.cs)
        if (Constructs.PlayerEndCount > 0)
            HarpoonEndsFrame(now); // (lines on players, drawn from where this PC draws them: GameSandboxHarpoon.cs)
        var w = Active;
        if (w.ReloadUntil > 0 && now >= w.ReloadUntil)
        {
            if (w.Reserve < 0)
                w.Ammo = w.Def.Mag;
            else
            {
                var take = Math.Min(w.Def.Mag - w.Ammo, w.Reserve); // Zombies: the reload comes out of the reserve
                w.Ammo += take;
                w.Reserve -= take;
            }
            w.ReloadUntil = 0;
        }

        var alive = Local is { Alive: true };
        Aiming = AimHeld && alive && !IsReloading(now) && now >= EquipUntil && !w.Def.NoAds; // carts and briefcases are hip fire only
        AimT = Math.Clamp(AimT + (Aiming ? dt : -dt) / w.Def.AdsTime * TacticalAdsMult(now), 0f, 1f); // optics and grips change aim speed; a stun slows it
        Bloom = MathF.Max(0, Bloom - dt * 0.12f);
        if (alive)
        {
            LocalRecoil.Update(dt, now, ref LookPitch, ref LookYaw);
            LookPitch = Math.Clamp(LookPitch, -1.55f, 1.55f);
        }
    }

    /// <summary>Current cone half-angle (radians) for the next shot.</summary>
    public float CurrentSpread()
    {
        var def = Active.Def;
        var spread = float.Lerp(def.HipSpreadRad, def.HipSpreadRad * def.AdsSpreadMult, AimT);
        var sprintMult = 1f;
        if (Local is { } me)
        {
            spread *= Perks.SpreadMult(me.Perks, AimT); // Steady Aim
            sprintMult = SprintSpread.Mult(def, SprintSpread.Amount(me));
            spread *= sprintMult; // sprinting or just stopped (SprintSpread.cs)
            var v = me.Sim.Velocity;
            var moving = MathF.Min(new Vector2(v.X, v.Z).Length() / World.WalkSpeed, 1.5f);
            spread += moving * 0.014f * (Aiming ? 0.5f : 1f);
            if (!me.Sim.Grounded)
                spread += 0.035f;
            spread *= World.SpreadOf(me.Sim.Stance);
        }
        spread += Bloom;
        return Math.Clamp(spread, 0f, def.MaxSpreadRad * sprintMult);
    }

    /// <summary>Called every frame with the trigger state. Handles semi, auto and burst fire.</summary>
    public void UpdateTrigger(double now, bool held, bool pressed)
    {
        if (Local is not { Alive: true } || Phase != MatchPhase.Playing)
        {
            _burstLeft = 0;
            return;
        }
        if (HarpoonTrigger(held))
            return; // a line is out: the trigger reels it in (GameSandboxHarpoon.cs)
        if (SpiderCutTrigger(held))
            return; // a Spider's cutter, its hands empty: the trigger cuts (GameSpiderCutter.cs)
        if (StreakTrigger(now, held, pressed))
            return; // targeting a streak: fire calls it in
        if (CartHoldsFire(pressed))
            return; // a push cart only fires while you man it (GameZombies.cs)
        if (LauncherTrigger(now, pressed))
            return; // a sticky launcher: aim and pull the trigger to set off your charges (GameLaunchersNet.cs)
        var w = Active;
        var def = w.Def;
        if (now < EquipUntil || IsReloading(now))
            return;

        if (w.Ammo <= 0)
        {
            _burstLeft = 0;
            if (pressed)
            {
                Audio.Effect(Sfx.DryFire, 0.6f);
                StartReload(now);
            }
            return;
        }

        // Don't bank up shots while idle, but allow several per frame for very fast guns at low FPS.
        NextFireTime = Math.Max(NextFireTime, now - 0.02);
        if (def.FireGroups != null)
        {
            TriggerGroups(w, def, now, held, pressed); // receivers at their own rates (GameFireGroups.cs)
            if (w.Ammo == 0)
                StartReload(now);
            return;
        }
        UpdateSpool(def, held, now); // miniguns wind up (GameBuilder.cs); 1 for everything else

        switch (def.Mode)
        {
            case FireMode.Semi:
                if (pressed && now >= NextFireTime)
                    FireOnce(now);
                break;
            case FireMode.Auto:
                for (var i = 0; held && now >= NextFireTime && w.Ammo > 0 && i < 4; i++)
                    FireOnce(now);
                break;
            case FireMode.Burst:
                if (pressed && _burstLeft == 0 && now >= NextFireTime)
                    _burstLeft = def.BurstCount;
                for (var i = 0; _burstLeft > 0 && now >= NextFireTime && w.Ammo > 0 && i < 4; i++)
                {
                    FireOnce(now);
                    if (--_burstLeft == 0)
                        NextFireTime += def.BurstDelay;
                }
                if (w.Ammo == 0)
                    _burstLeft = 0;
                break;
        }

        if (w.Ammo == 0)
            StartReload(now);
    }

    /// <summary>One shot of the active weapon. <paramref name="groups"/>: the receivers that fire (FireGroups builds, which count their own rounds and rates; 0 for every other gun).</summary>
    private void FireOnce(double now, ushort groups = 0)
    {
        var me = Local!;
        var w = Active;
        var def = w.Def;

        if (groups == 0)
        {
            if (!InfiniteAmmoOn(now))
                w.Ammo--; // (Zombies' Infinite Ammo: the shot uses none)
            NextFireTime += SpooledInterval(def) * ZombieFireIntervalMult(me); // FireInterval unless the gun spools up; Zombies' Twinfire Punch
        }
        var recoilScale = (def.FireGroups is { } fireGroups && groups != 0 ? FireGroupState.RecoilScale(fireGroups, groups) : 1f) * def.ChargeV; // recoil adds up per receiver that fires; a powder charge's kick goes with the round's speed
        LastShotTime = now;
        MuzzleFlashUntil = now + 0.05;
        Audio.Shot(def, null);

        var origin = MannedEye ?? me.RenderEye; // manning a push cart: the view sits behind its gun (GameZombies.cs)
        var dir = AimDir(); // (the look; Sandbox third person: towards what the crosshair is on, GameThirdPerson.cs)
        var spread = CurrentSpread();
        var seed = _shotSeed++;

        // Recoil (the gun's pattern, see Recoil.cs) + bloom
        var (kickPitch, kickYaw) = LocalRecoil.Shot(def, me.Sim.Stance, AimT, now, LookPitch, LookYaw, Perks.RecoilMult(me.Perks, AimT) * recoilScale); // Tight Grip
        LookPitch = Math.Clamp(LookPitch + kickPitch, -1.5f, 1.5f);
        LookYaw = World.WrapAngle(LookYaw + kickYaw);
        var kick = def.RecoilDeg * recoilScale * MathF.PI / 180f * (Aiming ? 0.7f : 1f) * World.RecoilOf(me.Sim.Stance);
        Bloom = MathF.Min(Bloom + kick * 0.25f, 0.06f);

        if (def.IsLauncher)
        {
            LauncherFireLocal(me, def, origin, dir, spread, seed, now); // a real projectile, predicted (Source/Game/Launchers)
            return;
        }
        if (IsServer)
        {
            ServerResolveShot(me, def, origin, dir, spread, seed, Math.Max(0.0, (double)ServerTick - 1 + _alpha), now, groups);
            return;
        }

        // Predict every pellet against what we see; the server rewinds to the same tick.
        var predictedHit = false;
        _crowdPredictId = 0;
        foreach (var ray in ShotRays(def, origin, dir, spread, seed, _predictRays, groups)) // one per pellet (per barrel on built weapons, GameBuilder.cs)
        {
            var o = ray.Origin;
            var d = ray.Dir;
            var aimReach = def.Reach > 0 ? def.Reach : World.Range; // (flames and ropes end: WeaponDef.Reach)
            ArcShot(ArcSpeed(def), me, null, ref o, ref d, ref aimReach, out _, out _); // a Sandbox round falls: the piece of its arc that meets something (GameRoundArc.cs)
            var dist = World.Query.Raycast(o, d, aimReach, QueryFilter.Shots);
            dist = PenetrateAfterHit(def, o, d, dist, aimReach); // the same walls the server lets it through (GamePenetration.cs)
            var through = _pen.Surfaces > 0 ? o : (Vector3?)null;
            foreach (var other in Players.Values)
            {
                if (other.Id == LocalId || !other.Alive)
                    continue;
                using var ob = World.Body(ShellFrames.ScaleOf(other));
                if (World.RayHitsBody(other.RenderPosition, other.RenderStance, other.RenderYaw, o, d, dist, other.RenderHitUp) is { } t) // (along their up, as the server's resolve has it: a Spider on a wall or a ceiling)
                {
                    dist = t;
                    predictedHit |= AreEnemies(me, other); // a teammate waits for the server's friendly marker (FriendlyHits.cs)
                }
            }
            dist = TacticalRayDrawn(o, d, dist); // Deployable Cover and enemy devices stop it (GameTactical.cs)
            if (Horde.Count > 0)
            {
                dist = ZombieRayDrawn(o, d, dist, out var zHit, BulletRadius(ray.Size)); // Zombies, as you see them (ZombieAI.cs); a fat round clips them as on the server
                predictedHit |= zHit;
            }
            var crowdDist = CrowdShotFar(o, d, dist, aimReach, def, ArcSpeed(def)); // (past the gun's reach: the far crowd you can see, ZombiesCrowd.cs)
            if (CrowdRayDrawn(o, d, ref crowdDist))
            {
                dist = crowdDist;
                predictedHit = true; // the far crowd as you see it (ZombiesCrowdFx.cs)
            }
            if (Enemies.Count > 0)
            {
                dist = PveRayDrawn(o, d, dist, out var eHit, BulletRadius(ray.Size)); // Co-op enemies, as you see them (GamePve.cs)
                predictedHit |= eHit;
            }
            AddTracer(TracerStart(me, def, ray.Barrel, now), o + d * dist, def, now, shooter: me, through: through, size: ray.Size); // from the muzzle that fired (GameMuzzle.cs)
        }
        if (predictedHit)
        {
            HitMarkerUntil = now + 0.12;
            HitMarkerFriendly = false;
            HitMarkerBuild = false;
        }

        var tickBase = (uint)Math.Max(0, Math.Floor(RenderTick));
        _w.Begin(Msg.Fire).U8(def.Id).Vec(origin).Vec(dir).F32(spread).U32(seed).U32(tickBase).F32((float)(RenderTick - tickBase))
            .U8(byte.MaxValue).U16(groups); // protocol 64: no lock target, then the receivers that fired (GameFireGroups.cs; 0 = all)
        Net.SendToServer(_w.Span, PacketReliability.ReliableOrdered);
    }

    public void StartReload(double now)
    {
        var w = Active;
        if (IsReloading(now) || w.Ammo == w.Def.Mag || now < EquipUntil || Local is not { Alive: true })
            return;
        var topUp = SidearmTopUp(w); // (a Sandbox sidearm's counted reserve takes carried bulk ammo: GameSandboxSidearmAmmo.cs)
        if (w.Reserve == 0)
        {
            if (SandboxOn && w.Ammo == 0)
                SandboxSay("Out of rounds: carry bulk ammo (a Foundry makes it from steel)", 2f);
            return; // (Zombies: no reserve left, nothing to reload with)
        }
        w.ReloadStarted = now;
        w.ReloadUntil = now + w.Def.Reload * StreakReloadMult(Local, now) * Perks.ReloadMult(Local!.Perks); // Overdrive halves it, Sleight of Hand
        _burstLeft = 0;
        StopGroupBursts();
        Audio.Reload(w.Def, null);

        if (IsServer)
        {
            if (topUp > 0 && Local is { } me)
                SandboxAmmoTopUp(me, topUp);
            Net.Broadcast(ReloadFx(LocalId, w.Def.Id), PacketReliability.Unreliable);
        }
        else
        {
            _w.Begin(Msg.Reload).U8(w.Def.Id);
            if (topUp > 0)
                _w.U8((byte)topUp); // (protocol 576: the bulk ammo units the reload took; sent reliably so the backpack pays them)
            Net.SendToServer(_w.Span, topUp > 0 ? PacketReliability.ReliableOrdered : PacketReliability.Unreliable);
        }
    }

    private ReadOnlySpan<byte> ReloadFx(byte playerId, byte weapon) => _w.Begin(Msg.ReloadFx).U8(playerId).U8(weapon).Span;

    public bool IsReloading(double now) => Active.ReloadUntil > now;

    /// <summary>0..1 progress of the current reload, or -1 if not reloading.</summary>
    public float ReloadProgress(double now)
    {
        var w = Active;
        if (w.ReloadUntil <= now)
            return -1;
        return (float)Math.Clamp((now - w.ReloadStarted) / Math.Max(w.ReloadUntil - w.ReloadStarted, 0.01), 0, 1);
    }

    public void SwitchTo(int slot, double now)
    {
        if (slot == ActiveSlot || slot < 0 || slot >= WeaponSlots || Local is not { Alive: true } || CartRefusesSwitch(slot) || EmptySlotRefusesSwitch(slot))
            return;
        Active.ReloadUntil = 0; // switching cancels a reload
        StopGroupBursts();
        ActiveSlot = slot;
        _burstLeft = 0;
        EquipUntil = now + Active.Def.EquipTime;
        NextFireTime = Math.Max(NextFireTime, EquipUntil);
        Audio.Equip(Active.Def);
    }

    /// <summary>Called by the loadout menu with the loadout slot to play.</summary>
    public void ChooseLoadout(Loadout l, double now)
    {
        ChosenStreaks = l.Streaks.Sanitized();
        ChooseLoadout(l.Primary, l.Secondary, l.Grenade, l.Equipment, l.PrimaryKit, l.SecondaryKit, now, l.Perks);
    }

    public void ChooseLoadout(byte primary, byte secondary, ThrowableKind grenade, ThrowableKind equipment, uint primaryKit, uint secondaryKit, double now,
        PerkSet? perks = null)
    {
        ChosenPerks = (perks ?? ChosenPerks).Sanitized();
        ChosenPrimary = primary;
        ChosenSecondary = secondary;
        ChosenGrenade = grenade;
        ChosenEquipment = equipment;
        ChosenPrimaryKit = primaryKit;
        ChosenSecondaryKit = secondaryKit;
        if (Net.IsOffline)
            SetReady(true); // single player: Deploy during the warmup starts the countdown
        if (IsServer)
        {
            if (Local is { } me)
            {
                ServerRequestLoadout(me, primary, secondary, grenade, equipment, primaryKit, secondaryKit, ChosenPerks, now);
                StreakRequest(me, ChosenStreaks);
            }
        }
        else
        {
            SendLoadout();
            LoadoutNotice = "Loadout sent...";
            // The server swaps the loadout in place before play (ServerRequestLoadout's "instant"), and the snapshot only
            // refills the throwables when a gun changed: refill them here too, or a grenade-only change leaves the HUD
            // (and the key) on the old kind, which the server then refuses, so the throw spawns nothing.
            if (Local is { Alive: true } && Phase is MatchPhase.Countdown or MatchPhase.Warmup && !Module.ServerPicksWeapons)
                RefillThrowables();
        }
    }

    private void SendLoadout()
    {
        _w.Begin(Msg.Loadout).U8(ChosenPrimary).U8(ChosenSecondary).U8((byte)ChosenGrenade).U8((byte)ChosenEquipment)
            .U32(ChosenPrimaryKit).U32(ChosenSecondaryKit)
            .U8((byte)ChosenPerks.Movement).U8((byte)ChosenPerks.Survival).U8((byte)ChosenPerks.Damage)
            .U8((byte)ChosenStreaks.A).U8((byte)ChosenStreaks.B).U8((byte)ChosenStreaks.C);
        ChosenLook.Pack(_w); // protocol 45: the APPEARANCE screen's look (Appearance.cs)
        Net.SendToServer(_w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>Loadouts can only be changed while dead (or in the pre-match countdown).</summary>
    public bool CanChangeLoadout => Local is not { Alive: true } || Phase is MatchPhase.Countdown or MatchPhase.Warmup or MatchPhase.Lobby;

    /// <summary>The Respawn button: spawn with the chosen loadout as soon as the respawn timer allows.</summary>
    public void RequestRespawn()
    {
        World.Enter(Place); // (driven from outside Update: the lobby room, a test; WorldContext.cs)
        if (Local is { Alive: true })
            return;
        if (Net.IsOffline || SoloMatch)
            SetReady(true); // single player (or hosting alone): Respawn during the warmup starts the countdown
        if (IsServer)
        {
            if (Local is { } me)
                me.WantsRespawn = true;
        }
        else
        {
            _w.Begin(Msg.Respawn);
            Net.SendToServer(_w.Span, PacketReliability.ReliableOrdered);
        }
        RespawnRequested = true;
    }

    /// <summary>Set once Respawn was clicked, until we're alive again (the button shows "Spawning...").</summary>
    public bool RespawnRequested;

    /// <summary>When the local player last died (client clock), for the respawn countdown on the death screen.</summary>
    public double LocalDeathTime = -100;

    /// <summary>Seconds until the Respawn button works.</summary>
    public double RespawnWait(double now) => Math.Max(0, LocalDeathTime + World.RespawnDelay - now);

    /// <summary>Makes the local weapon slots match the loadout the server says we have.</summary>
    internal void SyncLocalSlots(Player p, bool refill)
    {
        var primary = p.DefFor(p.Primary);
        var secondary = p.DefFor(p.Secondary);
        if (refill || Slots[0].Def != primary || Slots[1].Def != secondary)
        {
            var changed = Slots[0].Def != primary || Slots[1].Def != secondary;
            Slots[0] = new WeaponState(primary);
            Slots[1] = p.Primary == p.Secondary ? Slots[0] : new WeaponState(secondary); // (one gun in both slots, a crash start's sidearm: one magazine)
            Slots[2] = new WeaponState(p.BuiltExtra[0] ?? primary); // slots 3-4 (GameCart.cs): only reachable once unlocked
            Slots[3] = new WeaponState(p.BuiltExtra[1] ?? secondary);
            if (Mode == GameMode.Zombies)
                for (var i = 0; i < Slots.Length; i++)
                    Slots[i].Reserve = Slots[i].Def.Mag * ZRules.StartReserveMags; // Zombies: reserve ammo (wall ammo refills it)
            LauncherReserves(); // launchers carry a few spare rounds, not endless reloads (GameLaunchersNet.cs)
            CarriedReserves(); // a crash start's spare magazines (GameCrashStart.cs)
            ActiveSlot = 0;
            _burstLeft = 0;
            Bloom = 0;
            LocalRecoil.Reset();
            if (changed)
            {
                RefillThrowables();
                var now = Brutal.GlfwApi.Glfw.Time;
                EquipUntil = now + Active.Def.EquipTime;
                Audio.Equip(Active.Def);
                LoadoutNotice = $"Equipped {Slots[0].Def.Name} + {Slots[1].Def.Name}";
            }
        }
    }

    public static Vector3 MuzzleWorld(Player p)
    {
        var fwd = GravityFrames.Forward(p.RenderPosition, p.RenderYaw, p.RenderPitch);
        var right = World.FlatRight(p.RenderYaw);
        return p.RenderEye + fwd * (0.4f + p.WeaponDef.Length) + right * 0.25f - Vector3.UnitY * 0.2f;
    }

    private void AddTracer(Vector3 from, Vector3 to, WeaponDef def, double now, int hitFlags = -1, Player? shooter = null, Vector3? through = null, float size = -1f)
    {
        if (def.Flame)
        {
            // Fire: a fat, slow lick with no impact, hole or whizz (the same look as a mounted flame, GameConstructWeapons.cs).
            Tracers.Add(new Tracer { From = from, To = to, Color = new Vector3(1f, 0.5f, 0.12f), Width = 0.18f, Born = now, Speed = 22f, Life = MathF.Min(0.25f + Vector3.Distance(from, to) / 22f, 1.5f) });
            return;
        }
        if (size < 0)
            size = def.BulletSize; // other players' shots: the weapon's (mean) round size
        TracerSounds(from, to, def, hitFlags); // impacts, whizzes, hits heard in the world (GameSounds.cs)
        ShellOilFx(from, to, hitFlags); // a hit on a robot shell sprays oil, not blood (GameRobotShell.cs)
        ImpactDecals.OnTracer(World.Map, from, to, shooter?.Id ?? (byte)255, now, def.Pellets > 1, ImpactDecals.CalibreScale(def) * SizeLook(size)); // a bullet-impact decal where it ends on a surface (Source/Decals); bigger rounds leave bigger marks
        PenetrationMarks(through, to, def, shooter?.Id ?? (byte)255, now); // went through walls on the way: marks on both sides (GamePenetration.cs)
        var color = def.Sound switch
        {
            SoundStyle.Zap => new Vector3(0.4f, 0.95f, 1f),
            SoundStyle.Toy => new Vector3(1f, 0.45f, 0.85f),
            SoundStyle.Suppressed => new Vector3(0.45f, 0.45f, 0.45f),
            _ => new Vector3(1f, 0.85f, 0.5f),
        };
        var width = def.Sound == SoundStyle.Zap ? 0.06f : def.Pellets > 1 ? 0.015f : 0.02f + def.Caliber * 0.02f;
        if (def.Sound == SoundStyle.Suppressed)
            width *= 0.6f; // suppressed shots leave faint, thin tracers
        width *= SizeLook(size); // a Bloat Barrel's slug is a fat streak, a Needle's a hairline
        var speed = def.Harpoon ? 80f : TracerSpeed(def.BulletSpeed * def.ChargeV); // a slow round's slug visibly travels (GameBuilder.cs); a harpoon's head flies
        var life = speed > 0 ? 0.25f + Vector3.Distance(from, to) / speed : 0f;
        var bow = speed > 0 ? PowderCharge.Bow(ArcSpeed(def), Vector3.Distance(from, to)) : 0f; // (a Sandbox round's arc, as it fell: GameRoundArc.cs)
        Tracers.Add(new Tracer { From = from, To = to, Color = color, Width = width, Born = now, Speed = speed, Life = MathF.Min(life, bow > 0 ? 4f : 1.5f), Bow = bow });
        if (CallOfSlop.Fx.On && def.Sound != SoundStyle.Suppressed && Vector3.DistanceSquared(from, to) > 1e-4f)
            CallOfSlop.Fx.Muzzle(from, Vector3.Normalize(to - from), 0.12f + def.Caliber * 0.1f); // (sparks and a wisp at the muzzle; the flash itself is the gun's)
    }

    private void OnLocalSpawn(Player p)
    {
        _lastHealth = p.Health;
        LookYaw = p.Yaw;
        LookPitch = p.Pitch;
        LookFrame = p.Position;
        _correction = Vector3.Zero;
        SyncLocalSlots(p, refill: true);
        RefillThrowables();
        EquipUntil = 0;
    }

    private void Log(string line, bool mine = false)
    {
        // A tagged line ("[outpost] ...", "[tutorial] ...") is the log's, not the player's: it stays off the HUD's feed.
        if (!(line.Length > 2 && line[0] == '[' && char.IsAsciiLetterLower(line[1])))
            Feed.Add(new FeedEntry(Brutal.GlfwApi.Glfw.Time, line, mine));
        Console.WriteLine(line);
    }

    // =====================================================================
    // Client: prediction + reconciliation
    // =====================================================================

    private void ClientTickStep()
    {
        Throwables.Bodies = SandboxOn ? Constructs : null;
        BuildRules.BarrelsOpen = SandboxOn;
        ClientTickSpace(); // the space bubble's clock between the host's (GameSpace.cs)
        ClientTickProjectiles(Brutal.GlfwApi.Glfw.Time);
        ClientTickRockets(); // launcher projectiles (GameLaunchersNet.cs)
        if (Local is not { } me)
            return;

        if (Constructs.ShellCount + Constructs.RoundCount > 0)
            ClientShellsTick(); // (artillery in the air, this PC's copies: GameSandboxShells.cs)
        var cmd = OpeningFilter(me, NoclipFilter(me, FreezeFilter(SampleLocalInput(_nextSeq++)))); // (lying there in the survival opening: GameSandboxOpening.cs)
        cmd.Tick = NextMoverTick(cmd.Seq); // the tick the server will simulate it at (mover poses; GameMovers.cs)
        _pendingInputs.Add(cmd);
        if (_pendingInputs.Count > MaxPendingInputs)
            _pendingInputs.RemoveAt(0);

        me.PrevPosition = me.Position;
        (me.PrevRideBody, me.PrevRideSeg, me.PrevRideLocal) = (me.Sim.RideBody, me.Sim.RideSeg, me.Sim.RideLocal); // (drawn in the construct's frame: GameSandbox.cs)
        ConstructRide.Bodies = Constructs;
        World.OpenSky = SandboxOn;
        ZBlockBuild(client: true); // the zombie bodies as last heard (ZombieBlock.cs)
        _sepAtTick = cmd.Tick;
        SepBuild(); // the other players' and bots' bodies as last heard (PlayerSeparation.cs)
        ClientTickTerrainStream(); // streamed ground made ready round the local player (GameTerrainStream.cs)
        if (SandboxOn && !IsServer)
            Eva.Step(me, OnShipAir(me), out _); // (the HUD's air on a joined client; the host hurts and bills the ship: GameSandboxEva.cs)
        if (me.Alive)
        {
            me.Sim.Frame = me.ShellFrame; // (a robot shell's size: Msg.Shell, never a snapshot)
            World.Simulate(ref me.Sim, ShellCrawlFilter(me, me.Sim, cmd)); // (a legless shell crawls: GameShellWear.cs)
            ZBlockPlayer(me, ref me.Sim); // predicted like the server
            if (Constructs.PlayerEndCount > 0)
                TetherPlayer(me.Id, ref me.Sim); // on a harpoon line (GameSandboxHarpoon.cs), predicted like the server
            RideEntryDraw(me); // (the landing's tick is drawn from where the feet were: GameSandboxRide.cs)
        }
        SprintSpread.Tick(me, cmd.Buttons); // predicted sprint inaccuracy, the same rule as the server's (SprintSpread.cs)

        var count = Math.Min(InputRedundancy, _pendingInputs.Count);
        _w.Begin(Msg.Input).U8((byte)count);
        for (var i = _pendingInputs.Count - count; i < _pendingInputs.Count; i++)
        {
            var c = _pendingInputs[i];
            _w.U32(c.Seq).U8((byte)c.Buttons).F32(c.Yaw).F32(c.Pitch).U8(c.Weapon).U8(c.SpeedPct);
        }
        for (var i = _pendingInputs.Count - count; i < _pendingInputs.Count; i++)
            _w.U32(_pendingInputs[i].Tick); // trailer: mover ticks (older servers ignore it)
        var noclip = 0;
        for (var i = 0; i < count; i++)
            if (_pendingInputs[_pendingInputs.Count - count + i].Noclip)
                noclip |= 1 << i;
        _w.U8((byte)noclip); // trailer: the noclip wish, a bit per command (GameNoclip.cs)
        var rideBits = 0;
        for (var i = 0; i < count; i++)
            if (_pendingInputs[_pendingInputs.Count - count + i].RideBody != 0)
                rideBits |= 1 << i;
        _w.U8((byte)rideBits); // trailer: contraption space, the look in the construct's frame (GameSandboxRide.cs)
        for (var i = 0; i < count; i++)
            if ((rideBits & 1 << i) != 0)
            {
                var c = _pendingInputs[_pendingInputs.Count - count + i];
                _w.U16(c.RideBody).F32(c.RideYaw).F32(c.RidePitch);
            }
        for (var i = _pendingInputs.Count - count; i < _pendingInputs.Count; i++)
            _w.U16(unchecked((ushort)(short)MathF.Round(_pendingInputs[i].Roll / MathF.PI * 32767f))); // trailer: a worn MMU's roll (PilotGear.MmuAxes; protocol 358)
        var coast = 0;
        for (var i = 0; i < count; i++)
            if (_pendingInputs[_pendingInputs.Count - count + i].MmuCoast)
                coast |= 1 << i;
        _w.U8((byte)coast); // trailer: a worn MMU's dampeners off, a bit per command (PilotGear.MmuBrake; protocol 364)
        var board = 0;
        for (var i = 0; i < count; i++)
            if (_pendingInputs[_pendingInputs.Count - count + i].NoclipBoard != 0)
                board |= 1 << i;
        _w.U8((byte)board); // trailer: the Board inside key, a bit per command, then each one's construct and aim (ConstructRideInterior.cs; protocol 369)
        for (var i = 0; i < count; i++)
            if ((board & 1 << i) != 0)
            {
                var c = _pendingInputs[_pendingInputs.Count - count + i];
                _w.U16(c.NoclipBoard).F32(c.NoclipBoardAt.X).F32(c.NoclipBoardAt.Y).F32(c.NoclipBoardAt.Z);
            }
        var boots = 0;
        for (var i = 0; i < count; i++)
            if (_pendingInputs[_pendingInputs.Count - count + i].MagBoots)
                boots |= 1 << i;
        _w.U8((byte)boots); // trailer: magnet boots on, a bit per command (GameSandboxMagBoots.cs; protocol 449)
        Net.SendToServer(_w.Span, PacketReliability.UnreliableSequenced);
    }

    private void Reconcile(Player me, uint ackSeq, MoveState server, bool alive, bool respawned)
    {
        var keep = 0; // (in place, not RemoveAll with a lambda: that made a closure and a delegate every snapshot)
        for (var i = 0; i < _pendingInputs.Count; i++)
            if (_pendingInputs[i].Seq > ackSeq)
                _pendingInputs[keep++] = _pendingInputs[i];
        _pendingInputs.RemoveRange(keep, _pendingInputs.Count - keep);
        DropAckedKnocks(ackSeq); // blast pushes the server's state already includes (Knockback.cs)
        server = WithStagger(server, ackSeq, alive, respawned); // and the stagger they left in it (snapshots don't carry it)
        (_lastServerMove, _lastAckSeq, _haveServerMove) = (server, ackSeq, alive);

        var predicted = me.Position;
        var state = server;
        state.Frame = me.ShellFrame; // (snapshots don't carry a shell's frame: Msg.Shell does)
        ConstructRide.Bodies = Constructs;
        World.OpenSky = SandboxOn;
        SandboxRideAdopt(ref state); // a rider's replay starts where the construct as we have it puts them (GameSandbox.cs)
        if (alive)
        {
            _sepAtTick = _pendingInputs.Count > 0 ? _pendingInputs[0].Tick : 0;
            SepBuild(); // (the bodies as just heard)
        }
        if (alive)
            foreach (var cmd in _pendingInputs)
            {
                _sepAtTick = cmd.Tick; // (the other bodies carried on to it: PlayerSeparation.cs)
                World.Simulate(ref state, ShellCrawlFilter(me, state, cmd));
                ZBlockPlayer(me, ref state); // (the zombies as last heard)
                if (Constructs.PlayerEndCount > 0)
                    TetherPlayer(me.Id, ref state);
                if (_pendingKnocks.Count > 0)
                    ApplyPendingKnocks(cmd.Seq, ref state); // a push the server put in right after this input
            }

        var error = predicted - state.Position;
        // Riding the same construct before and after: the error is in its frame (its pose moved on since the last tick).
        if (SandboxRideError(me.Sim, state, out var rideError, out var localError))
        {
            error = rideError;
            me.PrevRideLocal -= localError;
        }
        LastCorrection = error.Length();
        me.Sim = state;

        if (respawned || LastCorrection > (state.RideBody != 0 ? RideEaseMax : state.Noclip ? MathF.Max(2f, state.Velocity.Length() * 0.2f) : 2f)) // (flying fast, one tick's turn is metres: eased like any other, not a jump; landing on a moving deck or caught into its frame in noclip, this client's copy is a round trip behind: eased too)
        {
            me.PrevPosition = state.Position;
            _correction = Vector3.Zero;
        }
        else
        {
            me.PrevPosition -= error;
            _correction += error;
        }
    }

    // =====================================================================
    // Client: interpolation of remote players
    // =====================================================================

    private void AdvanceInterpolationClock(double now, double frameDt)
    {
        if (!_clockStarted)
            return;
        var serverNow = _lastSnapTick + (now - _lastSnapTime) * World.TickRate;
        var target = serverNow - InterpDelayTicks;
        var drift = target - RenderTick;
        if (Math.Abs(drift) > 30)
            RenderTick = target;
        else
            RenderTick += frameDt * World.TickRate + drift * Math.Min(1.0, frameDt * 2.0);
    }

    private void OnSnapshotTiming(uint tick, double now)
    {
        if (!_clockStarted)
        {
            _clockStarted = true;
            _lastSnapTick = tick;
            _lastSnapTime = now;
            RenderTick = tick - InterpDelayTicks;
            return;
        }
        if (tick <= _lastSnapTick)
            return;
        var expected = (tick - _lastSnapTick) * World.TickDt;
        var actual = now - _lastSnapTime;
        var errTicks = Math.Abs(actual - expected) * World.TickRate;
        _jitterTicks += (errTicks - _jitterTicks) * 0.1;
        _lastSnapTick = tick;
        _lastSnapTime = now;
    }

    /// <summary>The most change of velocity (m/s2) a remote player is carried on with past their newest snapshot.</summary>
    private const float MaxAheadAccel = 30f;

    private static void SampleSnapshots(Player p, double renderTick)
    {
        var snaps = p.Snaps;
        if (snaps.Count == 0)
        {
            p.SnapSeatBody = 0;
            p.SnapRideBody = 0;
            p.RenderPosition = p.Position;
            p.RenderYaw = p.Yaw;
            p.RenderPitch = p.Pitch;
            SetMotion(p, p.Sim.Velocity, p.Sim.Grounded, p.Sim.MantleTicks > 0);
            return;
        }

        while (snaps.Count > 2 && snaps[1].Tick < renderTick)
            snaps.RemoveAt(0);

        var first = snaps[0];
        var last = snaps[^1];
        if (renderTick <= first.Tick)
        {
            Set(p, first.Position, first.Yaw, first.Pitch);
            Seat(p, first);
            p.RenderStance = first.Stance;
            SetMotion(p, first.Velocity, first.Grounded, first.Mantling);
        }
        else if (renderTick >= last.Tick)
        {
            var ahead = (float)Math.Min(renderTick - last.Tick, 8) * World.TickDt;
            var pos = last.Noclip ? last.Position + last.Velocity * ahead : World.ClampToArena(last.Position + AheadFlat(snaps, last, ahead)); // (a noclip flyer: up, down and through the ground)
            Set(p, pos, last.Yaw, last.Pitch);
            Seat(p, last);
            if (last.RideBody != 0 && snaps.Count > 1 && snaps[^2] is var was && was.RideBody == last.RideBody && was.RideSeg == last.RideSeg && last.Tick > was.Tick)
                p.SnapRideLocal += (last.RideLocal - was.RideLocal) / (last.Tick - was.Tick) * (float)Math.Min(renderTick - last.Tick, 8); // (a late snapshot: on along the deck, as for anyone)
            p.RenderStance = last.Stance;
            SetMotion(p, last.Velocity, last.Grounded, last.Mantling);
        }
        else
        {
            for (var i = 0; i < snaps.Count - 1; i++)
            {
                Snap a = snaps[i], b = snaps[i + 1];
                if (renderTick < a.Tick || renderTick > b.Tick)
                    continue;
                var t = (float)((renderTick - a.Tick) / Math.Max(1, b.Tick - a.Tick));
                // (getting in or out between the two: a seat-relative yaw doesn't blend with a world one)
                var sameSeat = a.SeatBody == b.SeatBody && a.SeatPart == b.SeatPart;
                var yaw = sameSeat ? World.LerpAngle(a.Yaw, b.Yaw, t) : t < 0.5f ? a.Yaw : b.Yaw;
                Set(p, Vector3.Lerp(a.Position, b.Position, t), yaw, float.Lerp(a.Pitch, b.Pitch, t));
                Seat(p, sameSeat || t < 0.5f ? a : b);
                if (a.RideBody == b.RideBody && a.RideSeg == b.RideSeg)
                    p.SnapRideLocal = Vector3.Lerp(a.RideLocal, b.RideLocal, t); // (riding: between the two in the construct's frame)
                p.RenderStance = t < 0.5f ? a.Stance : b.Stance;
                SetMotion(p, Vector3.Lerp(a.Velocity, b.Velocity, t), t < 0.5f ? a.Grounded : b.Grounded, t < 0.5f ? a.Mantling : b.Mantling);
                break;
            }
        }

        // Carried on past the newest snapshot along the ground plane: at its velocity, and at the change of velocity the last
        // two showed, never past a stop. At the last velocity alone, someone slowing (the air drag after stepping off a
        // moving seat, stopping a run) was drawn on too far and then jumped back when the late snapshot came: the
        // "Ride frame" watcher saw 5 cm back-steps on a loaded runner.
        static Vector3 AheadFlat(List<Snap> snaps, in Snap last, float ahead)
        {
            var v = new Vector2(last.Velocity.X, last.Velocity.Z);
            var step = v * ahead;
            if (snaps.Count > 1 && snaps[^2] is var was && last.Tick > was.Tick && !was.Noclip)
            {
                var span = (last.Tick - was.Tick) * World.TickDt;
                var acc = (v - new Vector2(was.Velocity.X, was.Velocity.Z)) / span;
                if (acc.LengthSquared() > MaxAheadAccel * MaxAheadAccel)
                    acc *= MaxAheadAccel / acc.Length();
                step = new Vector2(Axis(v.X, acc.X, ahead), Axis(v.Y, acc.Y, ahead));
            }
            return new Vector3(step.X, 0, step.Y);

            static float Axis(float v, float a, float t)
            {
                if (v * a < 0 && t > -v / a)
                    t = -v / a; // (slowing: it stops there, it doesn't turn back)
                return v * t + 0.5f * a * t * t;
            }
        }

        static void Seat(Player p, in Snap s)
        {
            p.SnapSeatBody = s.SeatBody;
            p.SnapSeatPart = s.SeatPart;
            p.SnapRideBody = s.RideBody;
            p.SnapRideSeg = s.RideSeg;
            p.SnapRideLocal = s.RideLocal;
            p.SnapRideUp = s.RideUp;
            p.SnapRideLadder = s.RideLadder;
        }

        static void SetMotion(Player p, Vector3 vel, bool grounded, bool mantling)
        {
            p.RenderVelocity = p.Sim.Noclip ? Vector3.Zero : vel; // (a noclip flyer floats: no running legs at 200 m/s)
            p.RenderGrounded = grounded;
            p.RenderMantling = mantling;
        }

        static void Set(Player p, Vector3 pos, float yaw, float pitch)
        {
            p.RenderPosition = pos;
            p.RenderYaw = yaw;
            p.RenderPitch = pitch;
        }
    }

    // =====================================================================
    // Server
    // =====================================================================

    private void ServerTickStep(double now)
    {
        ServerTick++;
        EconTick++; // (the economy's own clock, 64-bit: GameHaulRecords.cs)
        MoverPhysics.Clock = ServerTick; // movers (moving platforms) are posed from the server tick
        Throwables.Bodies = SandboxOn ? Constructs : null; // what thrown and launched things meet besides the map
        BuildRules.BarrelsOpen = SandboxOn; // (the Sandbox's workbench has no barrel limits)
        AllocProfile.Mark("match and mode");
        var perf = Perf.Measure(PerfArea.Modes); // the perf window's areas (Source/Perf)
        ServerTickMatch(now);
        perf.Dispose();
        AllocProfile.Mark("projectiles");
        perf = Perf.Measure(PerfArea.Projectiles);
        ServerTickProjectiles(now);
        ServerTickGrenadeZones(now); // built grenades' fires, clouds and lures (GameGrenades.cs)
        AllocProfile.Mark("rockets");
        ServerTickRockets(now); // launcher rockets and grenades (GameLaunchers.cs)
        perf.Dispose();
        AllocProfile.Mark("tactical");
        ServerTickTactical(now); // tactical devices, stim regen (GameTactical.cs)
        AllocProfile.Mark("streaks");
        ServerTickStreaks(now);
        AllocProfile.Mark("props, mines, destruction");
        perf = Perf.Measure(PerfArea.Destruction);
        ServerTickPropFuses(now); // explosive props burning down their fuses (GameProps.cs)
        ServerTickMines(now); // pressure plates and props coming back (GameMines.cs)
        AllocProfile.Mark("map logic");
        ServerTickLogic(now); // map events: zones, timers, wires (GameLogic.cs)
        ServerTickDestruction(now); // falling building pieces landing (GameDestruction.cs)
        perf.Dispose();
        AllocProfile.Mark("health, fall");
        ServerTickHealth(now); // health regen and Last Stand's shield running out (Health.cs)
        ServerTickBurns(now); // special ammo burns and bleeds on players (AmmoEffectsPlayers.cs)
        ServerTickFallKill(now); // fell off a void map into the clouds (GameFallKill.cs)
        ServerTickMachineHazards(now); // crushed or burned by a production machine (GameMachineHazards.cs)
        perf = Perf.Measure(PerfArea.TerrainStream);
        ServerTickTerrainStream(); // streamed ground made ready round the players (GameTerrainStream.cs)
        perf.Dispose();
        WorldTick(); // a saved world's load, when one is due (GameWorldSave.cs)
        perf = Perf.Measure(PerfArea.Space);
        ServerTickSpace(); // the space bubble: clock, ships, their news (GameSpace.cs)
        ServerTickLanding(now); // a landing on another planetoid, everyone aboard: the map changes (GameSpaceLanding.cs)
        KeepTick(); // free travel, a planetoid's game on the host: ships in, ships home, copies, closing (GameTravelPlace.cs)
        perf.Dispose();

        SepBuild(); // everyone's body before anyone moves: the soft push apart (PlayerSeparation.cs)
        ConstructRide.Bodies = Constructs;
        World.OpenSky = SandboxOn;
        foreach (var p in Players.Values)
        {
            p.PrevPosition = p.Position;
            (p.PrevRideBody, p.PrevRideSeg, p.PrevRideLocal) = (p.Sim.RideBody, p.Sim.RideSeg, p.Sim.RideLocal); // (a rider's drawn in the construct's frame: GameSandbox.cs)
            if (Phase == MatchPhase.Lobby)
            {
                // The lobby room: nobody is in the map, bots don't think; clients' inputs are only acknowledged.
                if (p.Bot == null && p.Id != LocalId)
                    ConsumeClientInput(p);
                continue;
            }

            if (p.Id == LocalId)
            {
                AllocProfile.Mark("local player");
                var cmd = OpeningFilter(p, NoclipFilter(p, FreezeFilter(SampleLocalInput(0))));
                p.LastInput = cmd; // (what the host's own player pressed this tick, as a client's is: the induction's cues read it, GameTutorial.cs)
                p.Yaw = cmd.Yaw;
                p.Pitch = cmd.Pitch;
                p.Weapon = cmd.Weapon;
                if (p.Alive)
                {
                    using var _ = Perf.Measure(PerfArea.Players);
                    p.Sim.Frame = p.ShellFrame;
                    World.Simulate(ref p.Sim, ShellCrawlFilter(p, p.Sim, cmd)); // (a legless shell crawls: GameShellWear.cs)
                    ZBlockPlayer(p, ref p.Sim); // out of zombie bodies (ZombieBlock.cs)
                    if (Constructs.PlayerEndCount > 0)
                        TetherPlayer(p.Id, ref p.Sim); // on a harpoon line (GameSandboxHarpoon.cs)
                    RideEntryDraw(p); // (the landing's tick is drawn from where the feet were: GameSandboxRide.cs)
                }
                SprintSpread.Tick(p, cmd.Buttons); // sprint inaccuracy (SprintSpread.cs)
            }
            else if (p.CrewSlot >= 0)
            {
                using var _ = Perf.Measure(PerfArea.Bots);
                if (CrewBodyFights(p))
                    CrewDefendTick(p); // (boarded: armed from the lockers, holding a post, shooting at boarders: GameCrewDefend.cs)
                else
                    CrewBodyTick(p); // (a crew member's body: its crew drives its seat, GameCrew.cs)
            }
            else if (p.Bot != null)
            {
                using var _ = Perf.Measure(PerfArea.Bots);
                BotTick(p, now);
            }
            else
            {
                AllocProfile.Mark("client input");
                using var _ = Perf.Measure(PerfArea.Players);
                ConsumeClientInput(p);
            }

            AllocProfile.Mark("respawn, history");
            // Bots respawn on their own; people respawn when they click Respawn (never forced).
            if (!p.Alive && p.AwayOn == null && (p.Bot != null && p.CrewSlot < 0 || p.WantsRespawn) && now >= p.RespawnAt && Module.CanRespawn(this, p, now)) // (Zombies: bled out = back next round, see ZombiesMode.cs)
            {
                Spawn(p, ServerTick, now);
                if (p.Id == LocalId)
                    OnLocalSpawn(p);
            }

            p.History[ServerTick % Player.HistorySize] = new HistoryEntry { Position = p.Position, Stance = p.Sim.Stance, Yaw = p.Yaw, Tick = ServerTick,
                Up = p.Sim.RideUp != Vector3.Zero ? p.Sim.RideUpW : Vector3.Zero, RideBody = p.Sim.RideUp != Vector3.Zero ? p.Sim.RideBody : (ushort)0, RideSeg = p.Sim.RideSeg, RideLocal = p.Sim.RideLocal };
        }

        if (SandboxOn)
            NoclipHoldTick(); // creative: a flyer held in a hull, set down inside once a floor is found (GameNoclip.cs)
        AllocProfile.Mark("carts, snapshots");
        if (Carts.Count > 0 || BuilderRange || Mode == GameMode.Zombies)
            ServerTickCarts(now); // push carts, parked and manned (GameZombies.cs): after the players move, so a stuck cart holds its owner
        if (ServerTick % World.SnapshotEvery == 0)
        {
            using var _ = Perf.Measure(PerfArea.NetSend);
            SendSnapshots();
        }

        if (now >= _nextInfoLog && _clients.Count > 0)
        {
            _nextInfoLog = now + 10;
            foreach (var (guid, id) in _clients.Values)
                if (Players.TryGetValue(id, out var p))
                    Console.WriteLine($"[net] player {id}: ping {Net.PingTo(guid)} ms, input buffer {p.InputQueue.Count}, weapon {p.WeaponDef.Name}");
        }
    }

    private void ApplyCmd(Player p, InputCmd cmd)
    {
        cmd = OpeningFilter(p, NoclipFilter(p, FreezeFilter(cmd))); // (the server's word: a client's wish counts only in creative Sandbox; lying still in the opening)
        cmd = TacticalFilter(p, cmd); // stunned: slower (GameTactical.cs)
        cmd = StreakMoveFilter(p, cmd); // the Juggernaut suit: slower (KillStreaksMore.cs)
        cmd.Tick = ServerMoverTick(cmd.Tick);
        p.LastInput = cmd;
        p.LastProcessedSeq = cmd.Seq;
        cmd = ZombieInput(p, cmd); // downed in Zombies: a slow crawl, no jump / sprint / stand (ZombieBots.cs)
        if (p.Sim.RideUp != Vector3.Zero)
            RideLookIn(p, ref cmd); // contraption space: the look as this machine has the construct (GameSandboxRide.cs)
        p.Yaw = cmd.Yaw;
        p.Pitch = cmd.Pitch;
        if (p.Owns(cmd.Weapon))
            p.Weapon = cmd.Weapon;
        if (p.Alive)
        {
            p.Sim.Frame = p.ShellFrame; // (a robot shell's size, GameRobotShell.cs)
            World.Simulate(ref p.Sim, ShellCrawlFilter(p, p.Sim, cmd)); // (a legless shell crawls on its arms: GameShellWear.cs)
            _sepAtTick = p.Bot == null ? cmd.Tick : 0; // a client's input meets the bodies at its stamped tick (PlayerSeparation.cs)
            ZBlockPlayer(p, ref p.Sim); // out of zombie bodies (ZombieBlock.cs)
            _sepAtTick = 0;
            if (Constructs.PlayerEndCount > 0)
                TetherPlayer(p.Id, ref p.Sim); // on a harpoon line (GameSandboxHarpoon.cs)
        }
        SprintSpread.Tick(p, cmd.Buttons); // sprint inaccuracy (SprintSpread.cs)
    }

    private void ConsumeClientInput(Player p)
    {
        var q = p.InputQueue;

        if (p.Buffering && q.Count >= JitterBufferTarget)
            p.Buffering = false;

        if (!p.Buffering && q.Count > 0)
        {
            var steps = q.Count > JitterBufferTarget + 4 ? 2 : 1;
            for (var i = 0; i < steps && q.Count > 0; i++)
            {
                var cmd = q[0];
                q.RemoveAt(0);
                if (cmd.Seq <= p.LastProcessedSeq)
                {
                    i--;
                    continue;
                }
                ApplyCmd(p, cmd);
            }
            p.StarvedTicks = 0;
            return;
        }

        // Starved: guess they're still holding the same keys, and count the guess as their next command.
        p.Buffering = true;
        if (p.StarvedTicks++ < MaxStarvedTicks && p.LastInput.Seq != 0)
        {
            var guess = p.LastInput;
            guess.Seq = p.LastProcessedSeq + 1;
            guess.NoclipBoard = 0; // (a press, not a held key: never guessed again)
            if (guess.Tick != 0)
                guess.Tick++; // the next command's stamp: what the client predicted it at (movers, player separation)
            ApplyCmd(p, guess);
        }
    }

    /// <summary>Puts a player at a spawn point but not alive yet: they're on the loadout screen until they click Respawn.</summary>
    private void PlaceWaiting(Player p, double now)
    {
        Spawn(p, ServerTick, now);
        p.Alive = false;
        p.Health = 0;
        p.RespawnAt = now;
        p.WantsRespawn = false;
    }

    private void Spawn(Player p, uint tick, double now)
    {
        var spawns = SpawnPointsFor(p); // the team's own spawns in team modes
        var best = spawns[_rng.Next(spawns.Count)];
        var bestScore = -1f;
        foreach (var sp in spawns)
        {
            var nearest = float.MaxValue;
            foreach (var o in Players.Values)
                if (o != p && o.Alive && AreEnemies(p, o))
                    nearest = MathF.Min(nearest, Vector3.Distance(o.Position, sp));
            var score = nearest + (float)_rng.NextDouble() * 2f;
            foreach (var o in Players.Values) // never on top of someone (anyone) already standing there
                if (o != p && o.Alive && Vector3.DistanceSquared(o.Position, sp) < 1.5f * 1.5f)
                {
                    score -= 1000f;
                    break;
                }
            if (score > bestScore)
            {
                bestScore = score;
                best = sp;
            }
        }

        best = TacticalSpawnPoint(p, best, now); // a Tactical Insertion waiting for them (GameTactical.cs)
        p.Teleport(best);
        p.Yaw = GravityFrames.Point is { } planet ? SpawnYawOnPlanet(best, planet) : MathF.Atan2(-best.X, best.Z);
        p.Pitch = 0;
        p.RenderYaw = p.Yaw;
        p.RenderPitch = 0;
        p.Health = World.MaxHealth;
        p.Alive = true;
        p.SpawnTick = tick;
        p.LastCombatTime = -100;
        if (p.Bot != null)
            PickBotLoadout(p);
        else if (SandboxOn && !SandboxInfiniteParts)
            SurvivalStockLoadout(p); // (a person's first spawn too, before any loadout packet: the host's comes from the menu's loadout)
        p.Primary = p.WantPrimary;
        p.Secondary = p.WantSecondary;
        p.PrimaryKit = p.WantPrimaryKit;
        p.SecondaryKit = p.WantSecondaryKit;
        ApplyPerks(p, p.WantPerks);
        StreakOnSpawn(p);
        p.WantsRespawn = false;
        p.Weapon = p.Primary;
        p.Grenade = p.WantGrenade;
        p.Equipment = p.WantEquipment;
        p.GrenadesLeft = Throwables.Get(p.Grenade).PerLife;
        p.EquipmentLeft = Throwables.Get(p.Equipment).PerLife;
        ApplyModeLoadout(p); // Gun Game: the server picks the gun
        if (p.Bot is { } brain)
        {
            brain.Ammo = p.DefFor(p.Primary).Mag;
            brain.ReloadUntil = 0;
            brain.Target = byte.MaxValue;
            brain.Waypoint = Vector3.Zero;
        }
        for (var i = 0; i < Player.HistorySize; i++)
            p.History[i] = new HistoryEntry { Position = best, Yaw = p.Yaw };
    }

    /// <summary>A planet: spawn facing round the planet, away from the nearer pole (over the horizon towards the action).</summary>
    private static float SpawnYawOnPlanet(Vector3 at, PointGravity planet)
    {
        var away = at.Y >= planet.Center.Y ? -Vector3.UnitY : Vector3.UnitY;
        return GravityFrames.YawOf(at, away);
    }

    /// <summary>A player asked for a new loadout: apply now if out of combat, otherwise on next spawn.</summary>
    /// <summary>
    /// Server, Survival: a person's stock loadout is the default guns, plain, with no grenade or gear (what a fresh player had
    /// while levels gated the loadout, until 2026-11-17), whatever their loadout.txt holds: what else they carry comes from
    /// the world (the start kit, a gun built at a Gun Workbench).
    /// </summary>
    private static void SurvivalStockLoadout(Player p)
    {
        p.WantPrimary = Weapons.DefaultPrimary.Id;
        p.WantSecondary = Weapons.DefaultSecondary.Id;
        p.WantPrimaryKit = Attachments.DefaultKit(Weapons.DefaultPrimary);
        p.WantSecondaryKit = Attachments.DefaultKit(Weapons.DefaultSecondary);
        p.WantGrenade = p.WantEquipment = ThrowableKind.None;
    }

    private void ServerRequestLoadout(Player p, byte primary, byte secondary, ThrowableKind grenade, ThrowableKind equipment, uint primaryKit, uint secondaryKit,
        PerkSet perks, double now)
    {
        p.WantPerks = perks.Sanitized();
        // The server checks the slots make sense (and Survival keeps the stock guns, below).
        p.WantGrenade = Throwables.Get(grenade) is { IsEquipment: false } g ? g.Kind : ThrowableKind.None;
        p.WantEquipment = Throwables.Get(equipment) is { IsEquipment: true } e ? e.Kind : ThrowableKind.None;
        var pw = Weapons.Get(primary);
        var sw = Weapons.Get(secondary);
        if (pw.Slot != Slot.Primary)
            pw = Weapons.DefaultPrimary;
        if (sw.Slot != Slot.Secondary)
            sw = Weapons.DefaultSecondary;
        if (SandboxOn && !SandboxInfiniteParts && p.Bot == null)
            (pw, sw, primaryKit, secondaryKit) = OpeningSidearmMags >= 0
                ? (Weapons.DefaultSecondary, Weapons.DefaultSecondary, Attachments.DefaultKit(Weapons.DefaultSecondary), Attachments.DefaultKit(Weapons.DefaultSecondary)) // (a crash start: the sidearm alone, GameCrashStart.cs)
                : (Weapons.DefaultPrimary, Weapons.DefaultSecondary, Attachments.DefaultKit(Weapons.DefaultPrimary), Attachments.DefaultKit(Weapons.DefaultSecondary)); // (Survival: SurvivalStockLoadout)
        p.WantPrimary = pw.Id;
        p.WantSecondary = sw.Id;
        p.WantPrimaryKit = Attachments.Sanitize(pw, primaryKit);
        p.WantSecondaryKit = Attachments.Sanitize(sw, secondaryKit);
        if (SandboxOn && !SandboxInfiniteParts && p.Bot == null)
            p.WantGrenade = p.WantEquipment = ThrowableKind.None;
        (p.MpPrimary, p.MpSecondary, p.MpPrimaryKit, p.MpSecondaryKit) = (p.WantPrimary, p.WantSecondary, p.WantPrimaryKit, p.WantSecondaryKit); // kept through a Zombies run

        // Loadouts change on (re)spawn. The only exception is the pre-match countdown, where you're
        // already standing in the map, frozen, and can still swap.
        var instant = !p.Alive || Phase is MatchPhase.Countdown or MatchPhase.Warmup;
        if (instant && p.Alive && !Module.ServerPicksWeapons) // (Gun Game: the server hands out the ladder's gun)
        {
            p.Primary = pw.Id;
            p.Secondary = sw.Id;
            p.PrimaryKit = p.WantPrimaryKit;
            p.SecondaryKit = p.WantSecondaryKit;
            p.Weapon = pw.Id;
            p.Grenade = p.WantGrenade;
            p.Equipment = p.WantEquipment;
            p.GrenadesLeft = Throwables.Get(p.Grenade).PerLife;
            p.EquipmentLeft = Throwables.Get(p.Equipment).PerLife;
            if (!ModeGivesThrowables)
            {
                p.Grenade = ThrowableKind.None; // (survival Sandbox: none mid-life either)
                p.GrenadesLeft = 0;
            }
            if (!Module.UsesEquipment)
            {
                p.Equipment = ThrowableKind.None;
                p.EquipmentLeft = 0;
            }
            ApplyPerks(p, Module.FixedPerks ?? p.WantPerks); // (the only fixed set that gets here is Sandbox's: Gun Game picks the weapons)
        }
        if (p.Id == LocalId)
        {
            if (instant && p.Alive)
            {
                SyncLocalSlots(p, refill: false);
                RefillThrowables();
            }
            LoadoutNotice = instant ? $"Equipped {pw.Name} + {sw.Name}" : "New loadout applies when you respawn";
        }
    }

    /// <summary>Where <paramref name="p"/> was, and how they stood, at a fractional past tick.</summary>
    private HistoryEntry HistoricState(Player p, double tick)
    {
        tick = Math.Clamp(tick, Math.Max(0.0, (double)ServerTick - World.MaxRewindTicks), ServerTick);
        var t0 = (uint)Math.Floor(tick);
        var t1 = Math.Min(t0 + 1, ServerTick);
        var frac = (float)(tick - t0);
        var a = RecordedState(p, t0);
        var b = RecordedState(p, t1);
        return new HistoryEntry
        {
            Position = Vector3.Lerp(a.Position, b.Position, frac),
            Stance = frac < 0.5f ? a.Stance : b.Stance,
            Yaw = World.LerpAngle(a.Yaw, b.Yaw, frac),
            Up = (frac < 0.5f ? a : b).Up,
            RideBody = a.RideBody == b.RideBody && a.RideSeg == b.RideSeg ? a.RideBody : (ushort)0,
            RideSeg = a.RideSeg,
            RideLocal = Vector3.Lerp(a.RideLocal, b.RideLocal, frac),
        };
    }

    /// <summary>
    /// The history slot for <paramref name="tick"/>, or the player's live state when that slot is stale. The current
    /// tick's slot is only written once the player has been simulated this tick, so a bot, turret or bot melee resolving
    /// at <see cref="ServerTick"/> mid-tick used to read, for anyone later in the update order, the entry from
    /// <see cref="Player.HistorySize"/> ticks ago (bots missed whoever joined after them). Those players haven't moved
    /// yet this tick, so their live state is where they are. Past ticks use their recorded entry, or a spawn/teleport
    /// fill (tick 0) as before; any other mismatch (a slot from an older lap of the ring) falls back to live too.
    /// </summary>
    private HistoryEntry RecordedState(Player p, uint tick)
    {
        var e = p.History[tick % Player.HistorySize];
        if (tick != 0 && e.Tick == tick || e.Tick == 0 && tick < ServerTick)
            return e;
        return new HistoryEntry { Position = p.Position, Stance = p.Sim.Stance, Yaw = p.Yaw, Tick = tick, Up = p.Sim.RideUp != Vector3.Zero ? p.Sim.RideUpW : Vector3.Zero, RideBody = p.Sim.RideUp != Vector3.Zero ? p.Sim.RideBody : (ushort)0, RideSeg = p.Sim.RideSeg, RideLocal = p.Sim.RideLocal };
    }

    /// <summary>
    /// Applies damage (server only), after the victim's survival perks. Returns true if it killed.
    /// <paramref name="killId"/> is a weapon id, 240+ for throwables, or <see cref="MeleeKillId"/>.
    /// </summary>
    internal bool DamagePlayer(Player attacker, Player victim, int amount, bool head, byte killId, double now, DamageKind kind = DamageKind.Bullet,
        Vector3? from = null)
    {
        if (!victim.Alive || amount <= 0 || !DamageEnabled || now < victim.ImmuneUntil)
            return false;
        if (!CanDamage(attacker, victim))
            return false; // no friendly fire in team modes (your own grenade still hurts you)
        if (victim.CrewSlot >= 0 && attacker != victim)
            CrewBodyHit(victim, attacker); // (a deed against the crew's power, by a person or another crew: GameCrewFactions.cs)
        victim.LastCombatTime = now;
        attacker.LastCombatTime = now;
        victim.LastHurtTime = now; // health regen waits (Health.cs)
        attacker.LastHurtTime = now;
        if (kind == DamageKind.Bullet && attacker != victim && ShieldBlocks(victim, now))
            return false; // Last Stand's shield took the hit (Health.cs)
        if (kind == DamageKind.Explosive && victim.Perks.Has(PerkId.FlakJacket))
            amount = Math.Max(1, (int)MathF.Round(amount * Perks.FlakMult));
        if (kind == DamageKind.Bullet && victim.Perks.Has(PerkId.Entrenched) && IsDugIn(victim))
            amount = Math.Max(1, (int)MathF.Round(amount * Perks.EntrenchedMult));
        amount = StreakArmorAbsorb(victim, amount, head, kind, now); // Ballistic Vests and the Juggernaut suit (KillStreaksMore.cs)
        if (amount <= 0)
            return false;
        var shellPart = victim.InShell ? (head ? BloodPart.Head : BloodOnHit(victim, attacker, kind, from)) : BloodPart.None; // (a shell's hit goes by where it lands)
        if (victim.InShell && head)
            victim.Blood = BloodMarks.AddHit(victim.Blood, BloodPart.Head, BloodMarks.SectorOfPart(BloodPart.Head));
        amount = ShellHit(victim, amount, shellPart); // (a robot shell: the part hit, its plating and the hit's wear: GameShellWear.cs)
        var healthBefore = victim.Health;
        victim.Health -= amount;
        var hitPart = victim.InShell ? shellPart : BloodOnHit(victim, attacker, kind, from); // the blood marks: body part and direction (BodyBlood.cs)
        if (victim.Health > 0)
            return false;
        if (victim.Perks.Has(PerkId.LastStand) && !victim.LastStandUsed && kind != DamageKind.Melee) // melee always kills (Melee.cs)
        {
            // Saved: 1 HP and a shield that blocks the next few bullet hits (Health.cs).
            StartLastStand(victim, now);
            return false;
        }
        if (ShellTakesDeath(victim))
            return false; // (a robot shell: only the shell is lost, GameRobotShell.cs)
        victim.Health = 0;
        victim.Alive = false;
        victim.Deaths++;
        victim.RespawnAt = now + World.RespawnDelay;
        StreakOnKill(attacker, victim, killId, now);
        if (attacker != victim)
        {
            attacker.Kills++;
            if (attacker.Alive && attacker.Perks.Has(PerkId.Bloodthirst))
                attacker.Health = World.MaxHealth;
            if (attacker.Alive && attacker.Perks.Has(PerkId.Afterburner) && attacker.Sim.BoostTicks == 0 && ServerTick >= attacker.AfterburnerReadyTick)
            {
                // One boost at a time: no refresh during it, then a cooldown (Perks.AfterburnerCooldownTicks).
                attacker.Sim.BoostTicks = Perks.BoostTicks;
                attacker.AfterburnerReadyTick = ServerTick + Perks.BoostTicks + Perks.AfterburnerCooldownTicks;
            }
            ScavengeOnKill(attacker); // Scavenger (PerksMore.cs)
        }
        var kill = new KillPacket(attacker.Id, victim.Id, head, killId, KitForKill(attacker, killId),
            attacker.Alive ? Math.Clamp(attacker.Health, 0, 255) : 0, from ?? attacker.Eye)
        {
            Gibbed = ShouldGib(kind, killId, amount, healthBefore), // blown apart (GameGibs.cs)
            // The death reaction (Source/Render/Ragdolls.cs): where the hit landed, what it was, and how much more than the
            // health left it did (a near thing gets a short stagger before going limp).
            HitPart = hitPart, Cause = DeathCauseFor(kind, killId),
            OverkillHp = Math.Max(0, amount - healthBefore), OverkillFraction = Math.Clamp((amount - healthBefore) / (float)amount, 0f, 1f),
        };
        LastKill = kill;
        kill.Write(_w);
        Net.Broadcast(_w.Span, PacketReliability.ReliableOrdered);
        LogKill(attacker.Id, victim.Id, head, killId);
        RecordKill(kill);
        OnModeKill(attacker, victim, killId, now);
        BotNoteKill(attacker, victim, head, killId, now);
        return true;
    }

    /// <summary>
    /// Server: the cause the next kill reports instead of its damage kind's (a burn tick is fire, falling out of the map a
    /// fall); set just before the <see cref="DamagePlayer"/> call and cleared just after.
    /// </summary>
    private DeathCause _deathCause = DeathCause.Unknown;

    private DeathCause DeathCauseFor(DamageKind kind, byte killId) => _deathCause != DeathCause.Unknown ? _deathCause
        : killId == SuicideKillId ? DeathCause.Fall
        : kind switch { DamageKind.Explosive => DeathCause.Explosive, DamageKind.Melee => DeathCause.Melee, _ => DeathCause.Bullet };

    /// <summary>Hitscan with lag compensation (targets rewound to <paramref name="viewTick"/>), one ray per pellet.</summary>
    /// <param name="groups">The receivers that fired, on a build that fires them at their own rates (<see cref="WeaponDef.FireGroups"/>; 0 = all). Ignored for every other gun.</param>
    private void ServerResolveShot(Player shooter, WeaponDef def, Vector3 origin, Vector3 dir, float spread, uint seed, double viewTick, double now, ushort groups = 0)
    {
        // Validation against the weapon's real stats.
        if (!shooter.Alive || !shooter.Owns(def.Id))
            return;
        if (def.IsLauncher)
        {
            ServerLauncherShot(shooter, def, origin, dir, spread, seed, now); // rockets and grenades fly for real (GameLaunchers.cs)
            return;
        }
        if (CartBlocksShot(shooter, def, ref dir))
            return; // a push cart only fires while you man it, within its traverse limits (GameZombies.cs)
        if (SandboxOn && SandboxSeated(shooter))
            return; // Sandbox: drivers don't shoot (milestone 1; GameSandbox.cs)
        // Fire-rate budget: each shot costs ~one fire interval. Up to 0.3 s can be banked so
        // packets that arrive bunched together aren't rejected, but the average rate can't exceed the gun's.
        if (def.FireGroups is { } fireGroups)
        {
            groups = ServerGroupBudget(shooter, fireGroups, groups, now); // each receiver at its own rate (GameFireGroups.cs)
            if (groups == 0)
                return;
        }
        else
        {
            groups = 0;
            shooter.ShotClock = Math.Max(shooter.ShotClock, now - 0.3);
            if (shooter.ShotClock > now + 0.05)
                return;
            shooter.ShotClock += def.FireInterval * 0.85 * ZombieFireIntervalMult(shooter); // Zombies' Twinfire Punch fires faster
        }
        shooter.LastShotTime = now;
        shooter.LastCombatTime = now;
        if (Vector3.Distance(origin, shooter.Eye) > 7.5f) // ~0.5 s of a boosted sprint of client/server drift
            origin = shooter.Eye;
        RideShot(shooter, ref origin, ref dir); // (fired from a moving construct: the shot is judged in its frame: GameSandboxRide.cs)
        if (dir.LengthSquared() < 0.5f)
            return;
        dir = Vector3.Normalize(dir);
        // Weapon limits plus the sprint penalty (SprintSpread.cs).
        spread = Math.Clamp(spread, SprintSpread.ServerFloor(shooter, def), SprintSpread.ServerMax(def));

        var rewindTo = Math.Max(viewTick, (double)ServerTick - World.MaxRewindTicks);
        // Reused per shot (every trigger pull of every bot: new lists here were most of a bot's garbage).
        var nested = _resolveBusy; // (never in practice: a shot resolving inside another gets its own lists)
        _resolveBusy = true;
        var targets = nested ? new List<(Player P, Box Hitbox, HistoryEntry At)>() : _resolveTargets;
        targets.Clear();
        AllocProfile.Mark("shot: targets");
        // Hundreds of Sandbox bots: only bodies that could be near the shot's line are rewound (a generous bound: where the
        // body is now against its line, its own speed over the rewind, the cone, the round's fall, a built gun's barrels).
        var cull = Players.Count > MaxPeople && World.Map.Movers.Count == 0 && shooter.Sim.RideBody == 0 && spread < 0.6f && def.MuzzlePoints is not { Length: > 0 };
        var rewindSec = (float)((ServerTick - rewindTo) / World.TickRate) + 0.1f;
        var fall = ArcSpeed(def) is > 1f and var v0 ? 12f / (v0 * v0) : 0f; // (half of a generous gravity over speed squared: the drop at a distance squared)
        var cone = spread * 1.5f + 0.05f; // (over tan(spread) below 0.6 rad)
        foreach (var p in Players.Values)
        {
            if (p == shooter || !p.Alive || p.SpawnTick > rewindTo)
                continue;
            if (cull && p.Sim.RideBody == 0)
            {
                var rel = p.Position - origin;
                var along = Vector3.Dot(rel, dir);
                var margin = 4f + p.Sim.Velocity.Length() * rewindSec;
                if (along < -margin)
                    continue; // behind the gun
                var a = MathF.Max(along, 0f);
                margin += a * cone + a * a * fall;
                if (rel.LengthSquared() - along * along > margin * margin)
                    continue; // nowhere near the line
            }
            var at = HistoricState(p, rewindTo);
            RideTarget(shooter, ref at); // (on the shooter's own deck: in its frame, GameSandboxRide.cs)
            at.Position = CarryRewound(at.Position, rewindTo, ref at.Yaw); // on a moving platform: where the shooter saw it
            using (World.Body(ShellFrames.ScaleOf(p))) // (a robot shell's frame: its size)
                targets.Add((p, World.Hitbox(at.Position, at.Stance, at.Yaw, at.Up), at)); // (along their up: a Spider on a wall or a ceiling)
        }

        var damage = nested ? new List<(Player Victim, float Damage)>() : _resolveDamage;
        damage.Clear();
        var headshotOn = nested ? new HashSet<Player>() : _resolveHeads;
        headshotOn.Clear();
        _bloodShotPart.Clear();
        byte flags = 0;
        var buildHit = false; // a construct's part took a round (its bit 1 goes on after everything else, for ShotKindBuildOnly)
        var rays = ShotRays(def, origin, dir, spread, seed, nested ? null : _resolveRays, groups); // one per pellet (per barrel on built weapons, GameBuilder.cs)
        if (rays.Count > 255)
            rays.RemoveRange(255, rays.Count - 255); // the Shot packet counts ends in a byte (BuildRules caps builds well below)
        var ends = nested ? new List<Vector3>() : _resolveEnds;
        ends.Clear();
        var barrels = nested ? new List<int>() : _resolveBarrels;
        barrels.Clear();
        var zHead = false;
        _shotPenetrated = false;
        var pfx = HasPlayerEffects(def.BuildFlags) && !nested; // special ammo on players (AmmoEffectsPlayers.cs)
        if (pfx)
            _pFxRays.Clear();

        var harpooned = false;
        var arcV = ArcSpeed(def);
        AllocProfile.Mark("shot: rays");
        foreach (var ray in rays)
        {
            var o = ray.Origin;
            var d = ray.Dir;
            var grow = BulletRadius(ray.Size); // a fat round (a Bloat Barrel's slug) clips targets off its line (GameBuilder.cs)
            var reach = def.Reach > 0 ? def.Reach : World.Range; // (flames and ropes end: WeaponDef.Reach)
            ArcShot(arcV, shooter, targets, ref o, ref d, ref reach, out var flown, out var endVel); // a Sandbox round falls: the piece of its arc that meets something (GameRoundArc.cs)
            var dist = World.Query.Raycast(o, d, reach, QueryFilter.Shots); // bullets pass Zombies window openings
            dist = PenetrateAfterHit(def, o, d, dist, reach); // on through thin walls the round is big enough for (GamePenetration.cs)
            var turret = StreakRaycast(o, d, ref dist, shooter); // enemy turrets and drones stop bullets too
            var construct = SandboxOn ? SandboxRay(o, d, ref dist) : null; // Sandbox: construct parts stop bullets, glass lets them through (GameSandbox.cs)
            (Player P, Box Hitbox, HistoryEntry At)? hit = null;
            foreach (var t in targets)
            {
                using var tb = World.Body(ShellFrames.ScaleOf(t.P));
                if ((GravityFrames.Curved || t.At.Up != Vector3.Zero ? World.RayHitsBody(t.At.Position, t.At.Stance, t.At.Yaw, o, d, dist, t.At.Up) : t.Hitbox.Grown(grow).Raycast(o, d, dist)) is { } td && td < dist)
                {
                    dist = td;
                    hit = t;
                    turret = null;
                }
            }
            var device = TacticalRaycast(o, d, ref dist, shooter); // Deployable Cover and enemy devices (GameTactical.cs)
            if (device != null)
            {
                hit = null;
                turret = null;
            }
            var zombie = Horde.Count > 0 ? ZombieRayHit(o, d, ref dist, rewindTo, out zHead, grow) : null; // Zombies (ZombieAI.cs)
            if (zombie != null)
            {
                hit = null;
                turret = null;
                ZombieShotAdd(zombie, ray.Damage * def.DamageMultAt(dist + flown) * (zHead ? def.HeadMult * ZPerkMult(shooter, static d => d.HeadshotDamage) : 1f) * PenFactor(dist), zHead); // (Marksman Malt: head pellets)
            }
            var crowdDist = zombie == null && Crowd.Total > 0 && hit == null ? CrowdShotFar(o, d, dist, reach, def, arcV) : dist; // (past the gun's reach: the far crowd, ZombiesCrowd.cs)
            if (zombie == null && Crowd.Total > 0 && CrowdRayHit(o, d, ref crowdDist, ray.Damage, def, def.HeadMult * ZPerkMult(shooter, static d => d.HeadshotDamage)))
            {
                dist = crowdDist;
                hit = null; // a crowd zombie past the front (ZombiesCrowd.cs)
                turret = null;
            }
            if (AliveEnemies > 0 && PveRayHit(o, d, ref dist, rewindTo, out var eHead, grow) is { } enemy) // Co-op enemies (GamePve.cs)
            {
                hit = null;
                turret = null;
                zombie = null;
                PveShotAdd(enemy, ray.Damage * def.DamageMultAt(dist + flown) * (eHead ? def.HeadMult : 1f) * PenFactor(dist), eHead);
            }
            if (SandboxOn && IsServer && Constructs.ShellCount > 0 && Constructs.RayShell(o, d, dist, out var shellDist, out var shellK))
            {
                // A bomb or missile in the air nearer than anything else: it takes the round (ConstructCookOffs.cs).
                dist = shellDist;
                hit = null;
                turret = null;
                zombie = null;
                device = null;
                construct = null;
                Constructs.HurtShell(shellK, ray.Damage * def.DamageMultAt(dist + flown) * PenFactor(dist));
            }
            var pen = PenFactor(dist); // damage left after the walls it went through (1: none)
            if (def.Harpoon && SandboxOn && !harpooned && turret == null && zombie == null && device == null)
            {
                harpooned = true;
                SandboxHarpoonShot(shooter, o, d, dist, reach, construct, hit?.P); // ties the rope, before the damage can break the part (GameSandboxHarpoon.cs)
            }
            if (construct is { } ch && hit == null && turret == null && zombie == null && device == null && ch.Distance <= dist + 1e-3f)
            {
                SandboxShotDamage(ch, ray.Damage * def.DamageMultAt(dist + flown) * pen, shooter.Id, def.BuildFlags.Length > 0 ? ConstructWeapons.EffectsOf(def.BuildFlags) : GunEffect.None); // the part it hit (armour first; GameSandbox.cs)
                buildHit = true;
            }
            if (SandboxOn)
                SandboxGlassShot(d, dist, ray.Damage * def.DamageMultAt(dist + flown) * pen, shooter.Id); // the glass it went through on the way breaks (GameSandbox.cs)
            if (pen < 1f && (hit != null || turret != null || zombie != null || device != null))
                flags |= ShotWallbang;
            PenetratedShotEffects(shooter, o, d, dist, ray.Damage * def.DamageMultAt(dist + flown), hit == null && turret == null && zombie == null, now); // breakable props, doors and glass (GamePenetration.cs)
            ShotStructures(shooter, o, d, dist, ray.Damage * def.DamageMultAt(dist + flown), def.Id, now); // destructible chunks: the first one hit chips if it's weak (GameDestruction.cs)
            var end = o + d * dist;
            ends.Add(end);
            if (endVel != default && dist >= reach - 0.01f && hit == null)
                Constructs.RoundFlies(end, endVel, ray.Damage * def.DamageMultAt(dist + flown), arcV, shooter.Id, def.Id, 0); // (nothing in its reach: it flies on, ConstructRounds.cs)
            barrels.Add(ray.Barrel);
            if (device != null)
                flags |= ShotTactical(device, shooter, ray.Damage * def.DamageMultAt(dist + flown) * pen, now);
            if (turret != null)
                flags |= ShotHitMachine;
            if (turret != null && DamageStreakEntity(turret, shooter, (int)MathF.Round(ray.Damage * def.DamageMultAt(dist + flown) * pen), now))
                flags |= 4;
            else if (turret != null)
                flags |= 1;
            if (hit is { } h)
            {
                var head = World.IsHeadshot(h.At.Position, h.At.Stance, h.At.Yaw, end, h.At.Up, ShellFrames.ScaleOf(h.P)); // (a robot shell's frame: its head is where its size puts it)
                var dmg = ray.Damage * def.DamageMultAt(dist + flown) * (head ? def.HeadMult : 1f) * pen
                          * Perks.AttackMult(shooter.Perks, dist, d, h.At.Yaw, h.P.Health, melee: false);
                AddShotDamage(damage, h.P, dmg);
                if (pfx)
                    NotePlayerFxRay(h.P, o, d, dist);
                _bloodShotPart.TryAdd(h.P, BloodMarks.Classify(h.At.Position, h.At.Stance, h.At.Yaw, GravityFrames.PointToLocal(h.At.Position, end), ShellFrames.ScaleOf(h.P))); // the first pellet's body part (BodyBlood.cs)
                if (head)
                    headshotOn.Add(h.P);
            }
        }

        if (pfx)
            _pFxHits.Clear();
        AllocProfile.Mark("shot: damage");
        for (var di = 0; di < damage.Count; di++)
        {
            var (victim, dmg) = damage[di];
            if (IsFriendlyHit(shooter, victim))
            {
                flags |= ShotHitFriendly; // a teammate: no damage, a friendly marker for the shooter (FriendlyHits.cs)
                continue;
            }
            flags |= 1 | ShotHitPlayer;
            var head = headshotOn.Contains(victim);
            if (head)
                flags |= 2;
            if (pfx)
                dmg = BayonetPlayer(def.BuildFlags, shooter, victim, dmg);
            _bloodPending = _bloodShotPart.GetValueOrDefault(victim);
            var healthBefore = victim.Health;
            var killed = DamagePlayer(shooter, victim, (int)MathF.Round(dmg), head, def.Id, now, DamageKind.Bullet);
            if (killed)
                flags |= 4;
            _bloodPending = BloodPart.None;
            if (pfx && (killed || victim.Health < healthBefore))
            {
                var ray = PlayerFxRay(shooter, victim);
                _pFxHits.Add(new PFxHit(victim, (int)MathF.Round(dmg), killed, ray.O, ray.D, ray.Dist));
            }
        }
        if (pfx && _pFxHits.Count > 0)
            ApplyPlayerEffects(shooter, def.BuildFlags, _pFxHits, def.Id, now); // the gun's special ammo on the players it hurt

        if (Horde.Count > 0)
            flags |= ZombieShotApply(shooter, def, now);
        flags |= CrowdShotApply(shooter, def, now); // crowd zombies hit (ZombiesCrowd.cs; nothing off crowd maps) // one damage event per zombie per trigger pull (then the gun's special ammo effects)
        if (_pveShotCount > 0)
            flags |= PveShotApply(shooter, def.Id, now); // the same for co-op enemies (GamePve.cs)

        AllocProfile.Mark("shot: fx, net");
        if (_shotPenetrated)
            flags |= ShotPenetrated; // the origin follows the ends: every client marks both sides of the walls
        // Only a build was hit (nothing living, no machine): the shooter's marker takes the build colour.
        var kinds = buildHit && (flags & 1) == 0 ? ShotKindBuildOnly : (byte)0;
        if (buildHit)
            flags |= 1;
        // Host-side feedback
        if (shooter.Id == LocalId)
            OnOwnShotConfirmed(flags, now, kinds);
        else
            Audio.Shot(def, shooter.RenderEye);
        for (var i = 0; i < ends.Count; i++)
            AddTracer(TracerStart(shooter, def, barrels[i], now), ends[i], def, now, flags, shooter, _shotPenetrated ? origin : null); // from the muzzle that fired (GameMuzzle.cs)
        if (buildHit)
            ShotCracks(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ends), origin, def, now); // a design's window where a round ended (DesignGlassCracks.cs)
        CrowdShotFx(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ends), origin, flags); // blood in the far crowd (ZombiesCrowdFx.cs)

        _w.Begin(Msg.Shot).U8(shooter.Id).U8(def.Id).U8(flags).U8((byte)ends.Count).U8(kinds); // protocol 234: what kind of thing was hit
        foreach (var end in ends)
            _w.Vec(end);
        if (_shotPenetrated)
            _w.Vec(origin); // after the ends: older clients stop reading before it
        WriteShotBarrels(_w, def, barrels); // which barrel fired each end (GameMuzzle.cs)
        Net.Broadcast(_w.Span, PacketReliability.ReliableOrdered);
        _resolveBusy = nested;
    }

    // ServerResolveShot's scratch lists (the game thread only; a shot never fires another shot while it resolves).
    private readonly List<(Player P, Box Hitbox, HistoryEntry At)> _resolveTargets = new(MaxPlayers);
    private readonly List<(Player Victim, float Damage)> _resolveDamage = new(MaxPlayers);
    private readonly HashSet<Player> _resolveHeads = new();
    private readonly List<ShotRay> _resolveRays = new(16);
    private readonly List<Vector3> _resolveEnds = new(16);
    private readonly List<int> _resolveBarrels = new(16);
    private bool _resolveBusy;

    /// <summary>Adds a pellet's damage to a victim's total for this shot (victims in the order first hit, like the dictionary was).</summary>
    private static void AddShotDamage(List<(Player Victim, float Damage)> damage, Player victim, float dmg)
    {
        for (var i = 0; i < damage.Count; i++)
            if (damage[i].Victim == victim)
            {
                damage[i] = (victim, damage[i].Damage + dmg);
                return;
            }
        damage.Add((victim, dmg));
    }

    /// <summary>Msg.Shot's kinds byte (protocol 234), bit 0: the shot hit a build's part and nothing else (no player, zombie or machine).</summary>
    public const byte ShotKindBuildOnly = 1;

    private void OnOwnShotConfirmed(byte flags, double now, byte kinds = 0)
    {
        LastHitFlags = flags;
        if ((flags & 1) == 0)
        {
            if ((flags & ShotHitFriendly) != 0)
                OnOwnFriendlyHit(now); // only teammates were hit (FriendlyHits.cs)
            return;
        }
        HitMarkerFriendly = false;
        HitMarkerUntil = now + 0.15;
        HitMarkerHead = (flags & 2) != 0;
        HitMarkerBuild = (kinds & ShotKindBuildOnly) != 0; // a build, not a body: its own colour (Program.cs)
        HitMarkerWallbang = (flags & ShotWallbang) != 0; // through a wall (GamePenetration.cs)
        PlayHitConfirm(flags); // GameSounds.cs
    }

    /// <summary>A free lobby seat (a person joining, a lobby bot), or null when the map is full.</summary>
    private byte? FreeId()
    {
        if (SeatCount >= MapMaxPlayers)
            return null; // the map is full
        for (byte id = 1; id < MaxPeople; id++)
            if (!Players.ContainsKey(id))
                return id;
        return null;
    }

    /// <summary>
    /// A free id for a body the world spawns (a Sandbox spawned bot, a story person, a rescuer, riot officers): above the
    /// lobby's seats, so they never stop a person joining; 0 when every one is taken.
    /// </summary>
    internal byte FreeNpcId()
    {
        for (var id = MaxPeople; id < MaxPlayers; id++)
            if (!Players.ContainsKey((byte)id))
                return (byte)id;
        return 0;
    }

    /// <summary>Free ids for bodies the world spawns (<see cref="FreeNpcId"/>).</summary>
    private int FreeBotIds()
    {
        var n = MaxPlayers - MaxPeople;
        foreach (var id in Players.Keys)
            if (id >= MaxPeople)
                n--;
        return Math.Max(0, n);
    }

    // =====================================================================
    // Packets
    // =====================================================================

    private void OnPacket(RakNetGUID sender, ReadOnlySpan<byte> data, double now)
    {
        var id = data[0];
        var r = new PacketReader(data[1..]);

        switch (id)
        {
            // ---------------- RakNet system messages ----------------
            case (byte)DefaultMessageIDTypes.NewIncomingConnection when IsServer:
            {
                if (FreeId() == null)
                    KickOneBot(); // humans take priority over bots
                if (FreeId() is not { } newId)
                {
                    RefuseFull(sender); // only people left and the map is full
                    break;
                }
                var p = new Player { Id = newId, Name = $"Player {newId}" };
                Players[newId] = p;
                PlaceWaiting(p, now);
                _clients[sender.G] = (sender, newId);
                if (!AdmitSteamConnection(sender, p))
                    break; // banned Steam ID: refused and closed (GameSteamAuth.cs)
                _w.Begin(Msg.Welcome).U8(newId).Str(World.Map.Name).U32(World.Map.ContentHash)
                    .U32(WeaponSet.WeaponsHash).U8((byte)Weapons.All.Length).U32(WeaponSet.AttachmentsHash).U8((byte)Attachments.BySlot.Sum(x => x.Length))
                    .U8((byte)World.PhysicsMode) // protocol 13: which movement to predict with
                    .U32(PartSet.Hash).U16((ushort)Parts.All.Length) // Zombies weapon builder parts (PartReload.cs); older clients stop reading before it
                    .U8((byte)GravityPercent) // protocol 48: the host's gravity setting (GameGravity.cs), so prediction falls the same way
                    .U16(ServerInfo.ProtocolVersion) // protocol 74: a different build is refused at the door (GameHostBye.cs)
                    .U8((byte)(SandboxSurvivalOption ? 1 : 0)) // protocol 127: Sandbox survival, before anything a client predicts (GameSandboxSurvival.cs)
                    .U8(SandboxDeathByte) // protocol 207: survival's death rules (GameSandboxDeath.cs)
                    .U8((byte)ShipGravity.Mode); // protocol 444: the world's ship gravity, before anything a client predicts (GameShipGravity.cs)
                Net.SendTo(sender, _w.Span, PacketReliability.ReliableOrdered);
                SendPropState(sender); // props broken so far this match (GameProps.cs)
                SendBuildingState(sender); // building doors and windows (GameBuildings.cs)
                SendStructureState(sender); // broken destructible chunks (GameDestruction.cs)
                SendTerrainDigState(sender); // dug ground: every crater so far (GameTerrainDig.cs)
                SendResourceState(sender); // felled trees so far (GameResources.cs)
                SendSpaceState(sender); // the space bubble and its clock (GameSpace.cs)
                SendNavState(sender); // the ships under orders (GameNav.cs)
                SendCrewSeats(sender); // the crews' stand-ins (GameCrew.cs)
                SendHandsUp(sender); // surrendered crew, hands up (GameCrewHandsUp.cs)
                SendCrewRosters(sender); // own crews and prizes (GameCrewHire.cs)
                SendLogicState(sender); // map logic: doors, lamps, levers, controlled movers (GameLogic.cs)
                SendCorpseState(sender); // the bodies lying about (GameCorpses.cs)
                Module.OnClientJoined(this, sender); // the active mode's own state (Sandbox: every construct)
                SendPitPlans(sender); // the world's pit plans, after the constructs (their arrival clears the client's ConstructWorld): GameSandboxPitPlans.cs
                SendCoreLogs(sender); // and its core logs, likewise (GameSandboxCoreLogs.cs)
                if (VoteOpen)
                {
                    RefitBallot(); // an option too small for everyone now is replaced (MapVote.cs)
                    SendVoteState(sender); // joined during the results screen: show the ballot
                }
                SendLobbyState(sender); // the lobby room's settings and map (PreMatchLobby.cs)
                Log($"Player {newId} connected ({Net.ConnectionCount} connected)");
                BroadcastRoster();
                break;
            }
            case (byte)DefaultMessageIDTypes.DisconnectionNotification:
            case (byte)DefaultMessageIDTypes.ConnectionLost:
                if (IsServer)
                {
                    if (_clients.Remove(sender.G, out var gone))
                    {
                        if (Players.TryGetValue(gone.Id, out var goneP) && goneP.SteamId != 0)
                            SteamPlatform.Auth.End(goneP.SteamId); // the auth session ends with the connection (GameSteamAuth.cs)
                        var how = data[0] == (byte)DefaultMessageIDTypes.ConnectionLost ? "lost the connection (timed out)" : "left";
                        Log($"{NameOf(gone.Id)} {how}");
                        ServerSystemChat($"{NameOf(gone.Id)} {how}", now); // chat system line (LobbyChat.cs)
                        OnVoicePlayerLeft(gone.Id); // voice chat (GameVoice.cs)
                        if (Players.Remove(gone.Id, out var left))
                            OnModePlayerLeave(left);
                        StoreShopForget(gone.Id); // (a store basket doesn't pass to the id's next holder: GameStoreShop.cs)
                        TravelGone(gone.Id); // (free travel: the planetoid they were on hears it: GameTravel.cs)
                        BroadcastRoster();
                    }
                }
                else if (!Disconnected) // keep a reason we already have (e.g. "server full")
                {
                    Disconnected = true;
                    Status = DisconnectReason(data[0] == (byte)DefaultMessageIDTypes.ConnectionLost); // the host's own reason if it sent one (GameHostBye.cs)
                    Log(Status, true);
                }
                break;
            case (byte)DefaultMessageIDTypes.ConnectionRequestAccepted:
                Status = "Connected, waiting for welcome...";
                break;
            case (byte)DefaultMessageIDTypes.ConnectionAttemptFailed:
                Disconnected = true;
                Status = "Could not reach host (connection attempt failed)";
                Log(Status);
                break;
            case (byte)DefaultMessageIDTypes.NoFreeIncomingConnections:
                Disconnected = true;
                Status = "Host is full";
                Log(Status);
                break;

            // ---------------- Client -> server ----------------
            case (byte)Msg.Input when IsServer && r.Has(1):
            {
                if (!_clients.TryGetValue(sender.G, out var c) || !Players.TryGetValue(c.Id, out var p))
                    break;
                int count = Math.Min((int)r.U8(), 16);
                var maxSpeed = MaxMoveSpeed(p); // (Lightweight lifts a slow pair of guns)
                Span<InputCmd> cmds = stackalloc InputCmd[count];
                var read = 0;
                for (; read < count && r.Has(15); read++)
                {
                    cmds[read] = new InputCmd
                    {
                        Seq = r.U32(),
                        Buttons = (Buttons)r.U8(),
                        Yaw = r.F32(),
                        Pitch = r.F32(),
                        Weapon = r.U8(),
                        SpeedPct = r.U8(),
                    };
                }
                if (r.Has(4 * read)) // mover ticks trailer (GameMovers.cs); missing from older clients
                    for (var i = 0; i < read; i++)
                        cmds[i].Tick = r.U32();
                if (r.Has(1)) // the noclip wish, a bit per command (GameNoclip.cs: filtered in ApplyCmd)
                {
                    var noclip = r.U8();
                    for (var i = 0; i < Math.Min(read, 8); i++)
                        cmds[i].Noclip = (noclip & (1 << i)) != 0;
                }
                if (r.Has(1)) // contraption space: the look in the construct's frame (GameSandboxRide.cs)
                {
                    var rideBits = r.U8();
                    for (var i = 0; i < Math.Min(read, 8); i++)
                        if ((rideBits & (1 << i)) != 0 && r.Has(10))
                        {
                            cmds[i].RideBody = r.U16();
                            cmds[i].RideYaw = r.F32();
                            cmds[i].RidePitch = r.F32();
                            if (!float.IsFinite(cmds[i].RideYaw + cmds[i].RidePitch))
                                cmds[i].RideBody = 0;
                        }
                }
                if (r.Has(2 * read)) // a worn MMU's roll, a turn's half in an i16 per command (PilotGear.MmuAxes)
                    for (var i = 0; i < read; i++)
                        cmds[i].Roll = Math.Max((short)-32767, unchecked((short)r.U16())) * (MathF.PI / 32767f);
                if (r.Has(1)) // a worn MMU's dampeners off, a bit per command (PilotGear.MmuBrake)
                {
                    var coast = r.U8();
                    for (var i = 0; i < Math.Min(read, 8); i++)
                        cmds[i].MmuCoast = (coast & (1 << i)) != 0;
                }
                if (r.Has(1)) // the Board inside key, a bit per command (ConstructRideInterior.cs: filtered in ApplyCmd)
                {
                    var board = r.U8();
                    for (var i = 0; i < Math.Min(read, 8); i++)
                        if ((board & (1 << i)) != 0 && r.Has(14))
                        {
                            cmds[i].NoclipBoard = r.U16();
                            cmds[i].NoclipBoardAt = new Vector3(r.F32(), r.F32(), r.F32());
                            if (!float.IsFinite(cmds[i].NoclipBoardAt.X + cmds[i].NoclipBoardAt.Y + cmds[i].NoclipBoardAt.Z))
                                cmds[i].NoclipBoard = 0;
                        }
                }
                if (r.Has(1)) // magnet boots on, a bit per command (GameSandboxMagBoots.cs)
                {
                    var boots = r.U8();
                    for (var i = 0; i < Math.Min(read, 8); i++)
                        cmds[i].MagBoots = (boots & (1 << i)) != 0;
                }
                for (var i = 0; i < read; i++)
                {
                    var cmd = cmds[i];
                    if (cmd.Seq <= p.HighestQueuedSeq || cmd.Seq <= p.LastProcessedSeq || !float.IsFinite(cmd.Yaw + cmd.Pitch))
                        continue;
                    cmd.Yaw = World.WrapAngle(cmd.Yaw);
                    cmd.Pitch = Math.Clamp(cmd.Pitch, -1.55f, 1.55f);
                    if (cmd.SpeedPct == 0 || cmd.SpeedPct > maxSpeed)
                        cmd.SpeedPct = maxSpeed; // no speed hacks beyond your fastest weapon
                    p.HighestQueuedSeq = cmd.Seq;
                    if (p.InputQueue.Count >= Player.MaxQueuedInputs)
                        p.InputQueue.RemoveAt(0);
                    p.InputQueue.Add(cmd);
                }
                break;
            }
            case (byte)Msg.Fire when IsServer && r.Has(41):
            {
                if (!_clients.TryGetValue(sender.G, out var c) || !Players.TryGetValue(c.Id, out var p))
                    break;
                var weapon = p.DefFor(r.U8()); // with their attachments
                var origin = r.Vec();
                var dir = r.Vec();
                var spread = r.F32();
                var seed = r.U32();
                var viewTick = r.U32() + (double)Math.Clamp(r.F32(), 0f, 1f);
                _launcherLockClaim = r.Has(1) ? r.U8() : byte.MaxValue; // protocol 28: a launcher's lock-on target (GameLaunchers.cs)
                var groups = r.Has(2) ? r.U16() : (ushort)0; // protocol 64: the receivers that fired (GameFireGroups.cs)
                if (float.IsFinite(origin.X + origin.Y + origin.Z + dir.X + dir.Y + dir.Z + spread))
                    ServerResolveShot(p, weapon, origin, dir, spread, seed, viewTick, now, groups);
                break;
            }
            case (byte)Msg.Loadout when IsServer && r.Has(12):
            {
                if (_clients.TryGetValue(sender.G, out var c) && Players.TryGetValue(c.Id, out var p))
                {
                    var (lp, ls, lg, le, lpk, lsk) = (r.U8(), r.U8(), (ThrowableKind)r.U8(), (ThrowableKind)r.U8(), r.U32(), r.U32());
                    var perks = r.Has(3) ? new PerkSet((PerkId)r.U8(), (PerkId)r.U8(), (PerkId)r.U8()) : PerkSet.Empty;
                    ServerRequestLoadout(p, lp, ls, lg, le, lpk, lsk, perks, now);
                    ReadLoadoutStreaks(p, ref r);
                    ReadLoadoutLook(p, ref r); // GameCosmeticLoadout.cs
                }
                break;
            }
            case (byte)Msg.Full:
                OnFullPacket(ref r);
                break;
            case (byte)Msg.Suicide when IsServer:
                OnSuicidePacket(sender, now);
                break;
            case (byte)Msg.Respawn when IsServer:
            {
                if (_clients.TryGetValue(sender.G, out var c) && Players.TryGetValue(c.Id, out var p) && !p.Alive)
                    p.WantsRespawn = true;
                break;
            }
            case (byte)Msg.Melee:
            case (byte)Msg.MeleeFx:
                OnMeleePacket(id, ref r, sender, now);
                break;
            case (byte)Msg.Throw:
            case (byte)Msg.ProjSpawn:
            case (byte)Msg.Explode:
                OnThrowablePacket(id, ref r, sender, now);
                break;
            case (byte)Msg.ZGrenade:
                OnZGrenadePacket(ref r, sender, now); // built grenades: remote detonation, a lure's bang (GameGrenades.cs)
                break;
            case (byte)Msg.TacState:
            case (byte)Msg.TacEvent:
                OnTacticalPacket(id, ref r, now); // GameTactical.cs
                break;
            case (byte)Msg.RocketSpawn:
            case (byte)Msg.RocketSync:
            case (byte)Msg.RocketBoom:
            case (byte)Msg.RocketDetonate:
                OnLauncherPacket(id, ref r, sender, now); // launchers (GameLaunchersNet.cs)
                break;
            case (byte)Msg.StreakUse:
            case (byte)Msg.StreakEvent:
            case (byte)Msg.StreakState:
            case (byte)Msg.StreakEnts:
                OnStreakPacket(id, ref r, sender, now);
                break;
            case (byte)Msg.Reload when IsServer && r.Has(1):
            {
                if (!_clients.TryGetValue(sender.G, out var c) || !Players.TryGetValue(c.Id, out var p))
                    break;
                var weapon = r.U8();
                if (!p.Owns(weapon))
                    break;
                if (r.Has(1))
                    SandboxAmmoTopUp(p, r.U8()); // (protocol 576: bulk ammo into a counted sidearm reserve, GameSandboxSidearmAmmo.cs)
                Audio.Reload(Weapons.Get(weapon), p.RenderEye);
                ThirdPersonArms.OnReload(p.Id, p.DefFor(weapon).Reload * Perks.ReloadMult(p.Perks), now);
                Net.Broadcast(ReloadFx(p.Id, weapon), PacketReliability.Unreliable);
                break;
            }

            // ---------------- Server -> client ----------------
            case (byte)Msg.Welcome when !IsServer && r.Has(1):
                LocalId = r.U8();
                if (r.Has(1) && !UseHostMap(r.Str(), r.Has(4) ? r.U32() : 0, initial: true))
                    break;
                // Weapons and attachments are data files: both sides must have the same set (ids, stats and kits must agree).
                if (r.Has(10) && WeaponSet.Mismatch(r.U32(), r.U8(), r.U32(), r.U8()) is { } weaponProblem)
                {
                    Status = weaponProblem;
                    Log(Status, true);
                    Disconnected = true;
                    break;
                }
                World.PhysicsMode = r.Has(1) && r.U8() == (byte)PhysicsMode.Swept ? PhysicsMode.Swept : PhysicsMode.Classic; // predict with the host's movement
                // Parts are data files too (Zombies sends them by position): a different Parts folder can't join. Older hosts don't send it.
                if (r.Has(6) && PartSet.Mismatch(r.U32(), r.U16()) is { } partProblem)
                {
                    Status = partProblem;
                    Log(Status, true);
                    Disconnected = true;
                    break;
                }
                ApplyHostGravity(r.Has(1) ? r.U8() : 100); // the host's gravity setting (GameGravity.cs)
                if (VersionProblem(r.Has(2) ? r.U16() : 0, "host") is { } versionProblem) // (GameHostBye.cs)
                {
                    Status = versionProblem;
                    Log(Status, true);
                    Disconnected = true;
                    break;
                }
                HearSandboxSurvival(r.Has(1) && r.U8() != 0); // (GameSandboxSurvival.cs)
                HearSandboxDeath(r.Has(1) ? r.U8() : 0); // (GameSandboxDeath.cs)
                HearSandboxShipGravity(r.Has(1) ? r.U8() : 0); // (GameShipGravity.cs)
                Status = $"Connected as player {LocalId} - {World.Map.Name}";
                Log(Status);
                // Tell the server who we are and what we want to play with.
                var nameBytes = System.Text.Encoding.ASCII.GetBytes(LocalName);
                _w.Begin(Msg.Hello).U8((byte)nameBytes.Length);
                foreach (var c in nameBytes)
                    _w.U8(c);
                _w.U8(0).U8(0); // (two bytes that held prestige and level until protocol 348: kept, so the version below stays where every build reads it)
                _w.U16(ServerInfo.ProtocolVersion); // protocol 74: the host refuses a different build (GameHostBye.cs)
                _w.U64(LocalWorldKey); // protocol 128: who this PC is to a saved world (GameWorldSave.cs)
                Net.SendToServer(_w.Span, PacketReliability.ReliableOrdered);
                SendLocalSteamId(); // my Steam ID, when I am on Steam (GameSteam.cs)
                SendLoadout();
                break;
            case (byte)Msg.Roster when !IsServer && r.Has(1):
                ReadRoster(ref r);
                break;
            case (byte)Msg.Hello when IsServer && r.Has(1):
            {
                if (!_clients.TryGetValue(sender.G, out var c) || !Players.TryGetValue(c.Id, out var p))
                    break;
                int len = r.U8();
                var chars = new char[len];
                for (var k = 0; k < len && r.Has(1); k++)
                    chars[k] = (char)r.U8();
                var name = Settings.Clean(new string(chars));
                if (Players.Values.Any(o => o != p && o.Name == name))
                    name = Settings.Clean($"{name[..Math.Min(name.Length, 13)]} {p.Id}");
                p.Name = name;
                if (r.Has(2))
                    r.U16(); // (prestige and level until protocol 348: kept as padding, so an older build's version is read where it sends it)
                if (r.Has(2) && VersionProblem(r.U16(), "player") is { } helloProblem) // (builds before protocol 74 don't send it: let them in)
                {
                    RefuseVersion(sender, p, helloProblem); // GameHostBye.cs
                    break;
                }
                WorldHeard(p, r.Has(8) ? r.U64() : 0); // protocol 128: who they are to a saved world (GameWorldSave.cs)
                LogJoin(name);
                ServerSystemChat($"{name} joined", now); // chat system line (LobbyChat.cs)
                SendVoiceInfo(sender); // the host's "Allow voice chat" (GameVoice.cs)
                SendWeaponTweaks(sender); // the host's weapon tweaks, even none (GameWeaponTweaks.cs)
                BroadcastRoster();
                break;
            }
            case (byte)Msg.MatchEnd:
            case (byte)Msg.MatchStart:
                OnMatchPacket(id, ref r);
                break;
            case (byte)Msg.PropBreak:
            case (byte)Msg.PropState:
                OnPropPacket(id, ref r); // breakable props (GameProps.cs)
                break;
            case (byte)Msg.BuildingUse:
            case (byte)Msg.BuildingEvent:
            case (byte)Msg.BuildingState:
                OnBuildingPacket(id, ref r, sender, now); // building doors and windows (GameBuildings.cs)
                break;
            case (byte)Msg.Logic:
                OnLogicPacket(ref r, sender, now); // map logic (GameLogic.cs)
                break;
            case (byte)Msg.StructBreak:
            case (byte)Msg.StructState:
                OnStructurePacket(id, ref r); // destructible buildings (GameDestruction.cs)
                break;
            case (byte)Msg.TerrainDig:
                ReadTerrainDig(ref r); // dug ground: craters (GameTerrainDig.cs)
                break;
            case (byte)Msg.ResourceFell:
                ReadResourceFell(ref r); // felled trees (GameResources.cs)
                break;
            case (byte)Msg.ResourceGrew:
                ReadResourceGrew(ref r); // regrown trees (GameResources.cs)
                break;
            case (byte)Msg.Travel when r.Has(1):
                OnTravelPacket(sender, ref r); // free travel: join a planetoid the host runs, or back in its space (GameTravelVisit.cs)
                break;
            case (byte)Msg.Relay when r.Has(2):
                OnRelayPacket(sender, ref r); // free travel: a traveller's packets for a planetoid the host runs (GameTravelVisit.cs)
                break;
            case (byte)Msg.Shell when !IsServer && r.Has(2):
                ReadShell(ref r); // who wears a robot shell (GameRobotShell.cs)
                break;
            case (byte)Msg.Gantry when !IsServer && r.Has(5):
                ReadGantry(ref r); // a Shell Gantry's swap (GameShellGantry.cs)
                break;
            case (byte)Msg.ShellPod when !IsServer && r.Has(5):
                ReadShellPod(ref r); // a shell pod's fold or unfold (GameShellPod.cs)
                break;
            case (byte)Msg.Factions:
                ReadFactions(ref r); // Sandbox player factions (GameSandboxFactions.cs)
                break;
            case (byte)Msg.Opening when !IsServer:
                ReadOpening(ref r); // the survival opening's beat (GameSandboxOpening.cs)
                break;
            case (byte)Msg.Corpse when !IsServer:
                ReadCorpse(ref r); // a body the host settled, or one that went (GameCorpses.cs)
                break;
            case (byte)Msg.Fate when !IsServer:
                ReadFate(ref r); // where we wake after a death, and permadeath (GameSandboxDeath.cs)
                break;
            case (byte)Msg.Space:
                ReadSpace(ref r); // the space bubble: system, clock, ships (GameSpace.cs)
                break;
            case (byte)Msg.Nav when !IsServer:
                ReadNav(ref r); // a ship's order from the command view (GameNav.cs)
                break;
            case (byte)Msg.CrewSeats when !IsServer:
                ReadCrewSeats(ref r); // the crews' stand-ins (GameCrew.cs)
                break;
            case (byte)Msg.PitPlans when !IsServer:
                ReadPitPlans(ref r); // the world's pit plans (GameSandboxPitPlans.cs)
                break;
            case (byte)Msg.CoreLogs when !IsServer:
                ReadCoreLogs(ref r); // the world's core logs (GameSandboxCoreLogs.cs)
                break;
            case (byte)Msg.HandsUp when !IsServer:
                ReadHandsUp(ref r); // surrendered crew, hands up (GameCrewHandsUp.cs)
                break;
            case (byte)Msg.CrewRoster when !IsServer:
                ReadCrewRoster(ref r); // own crews and prizes (GameCrewHire.cs)
                break;
            case (byte)Msg.CrewHall when !IsServer:
                ReadCrewHall(ref r); // the people at the station to sign on (GameCrewMuster.cs)
                break;
            case (byte)Msg.Tabs when !IsServer:
                ReadTabs(ref r); // what each power owes this player (GameTabs.cs)
                break;
            case (byte)Msg.Intel when !IsServer:
                ReadIntel(ref r); // what a questioned officer gave up (GameCrewFleet.cs)
                break;
            case (byte)Msg.Locator when !IsServer:
                ReadLocator(ref r); // the locator's mark (GameLocator.cs)
                break;
            case (byte)Msg.Stations when !IsServer:
                ReadStations(ref r); // the stations' markets and moorings (GameStationMarket.cs)
                break;
            case (byte)Msg.FleetGroups when !IsServer:
                ReadFleetGroups(ref r); // the players' fleet groups this player may command (GameCrewFleetPlayers.cs)
                break;
            case (byte)Msg.Contracts when !IsServer:
                ReadContracts(ref r); // the powers' contracts for credits (GameCrewPolitics.cs)
                break;
            case (byte)Msg.HaulTraffic when !IsServer:
                ReadHaulTraffic(ref r); // the station haulers out on a leg (GameHaulTraffic.cs)
                break;
            case (byte)Msg.FactionMap when !IsServer:
                ReadFactionMap(ref r); // planets' holders and the groups this player knows of (GameCrewTerritory.cs)
                break;
            case (byte)Msg.PowerNews when !IsServer:
                ReadPowerNews(ref r); // the NPC powers' news lines (GameCrewFactions.cs)
                break;
            case (byte)Msg.MachineSound when !IsServer && r.Has(13):
                ReadMachineSound(ref r); // a dock's clamps and the like (GameMachineSounds.cs)
                break;
            case (byte)Msg.ShieldHit when !IsServer && r.Has(2):
                OnShieldHitPacket(ref r, now); // Last Stand's shield blocked a hit (Health.cs)
                break;
            case (byte)Msg.CartUse:
            case (byte)Msg.CartState:
            case (byte)Msg.RunState:
                OnCartPacket(id, ref r, sender, now); // push carts and the weapon-slot upgrade (GameCart.cs)
                break;
            case (byte)Msg.Ready:
            case (byte)Msg.ModeState:
            case (byte)Msg.ModeEvent:
                OnModePacket(id, ref r, sender);
                break;
            case (byte)Msg.MapVote:
            case (byte)Msg.VoteState:
                OnVotePacket(id, ref r, sender);
                break;
            case (byte)Msg.TeamPick:
            case (byte)Msg.TeamReply:
                OnTeamPacket(id, ref r, sender, now); // team selection (TeamPick.cs)
                break;
            case (byte)Msg.HostBye when !IsServer:
                ReadHostBye(ref r); // why the host is closing the connection (GameHostBye.cs)
                break;
            case (byte)Msg.LobbyState when !IsServer:
                ReadLobbyState(ref r); // the pre-match lobby room (PreMatchLobby.cs)
                break;
            case (byte)Msg.ChatSay:
            case (byte)Msg.ChatLine:
                OnChatPacket(id, ref r, sender, now); // lobby chat (LobbyChat.cs)
                break;
            case (byte)Msg.WeaponTweaks when !IsServer:
                ReadWeaponTweaks(ref r); // the host's weapon tweak window (GameWeaponTweaks.cs)
                break;
            case (byte)Msg.SteamIds:
                OnSteamIdsPacket(ref r, sender); // Steam identities, cosmetic (GameSteam.cs)
                break;
            case (byte)Msg.SteamAuth:
                OnSteamAuthPacket(ref r, sender); // a client's Steam auth ticket; the host's refusal (GameSteamAuth.cs)
                break;
            case (byte)Msg.VoiceUp:
            case (byte)Msg.VoiceDown:
            case (byte)Msg.VoiceCtl:
            case (byte)Msg.VoiceInfo:
                OnVoicePacket(id, ref r, sender, now); // voice chat (GameVoice.cs)
                break;
            case (byte)Msg.State when !IsServer && r.Has(Snapshot.HeaderBytes - 1):
                SnapBytes += r.Remaining + 1; // (the perf window: GameSnapshots.cs)
                SnapPackets++;
                ReadState(ref r, now);
                break;
            case (byte)Msg.Shot when !IsServer && r.Has(5):
            {
                var shooter = r.U8();
                var weaponId = r.U8();
                var def = Players.TryGetValue(shooter, out var who) ? who.DefFor(weaponId) : Weapons.Get(weaponId);
                var flags = r.U8();
                int n = r.U8();
                var kinds = r.U8(); // what was hit (ShotKindBuildOnly)
                if (shooter == LocalId)
                {
                    OnOwnShotConfirmed(flags, now, kinds);
                    CrowdOwnShotConfirmed(flags); // a kill in the far crowd sinks the zombie we saw hit (ZombiesCrowdFx.cs)
                    if ((flags & 1) != 0 && Local is { } self)
                        ShotCracks(ReadShotEnds(ref r, n, flags, out _), self.RenderEye, def, now); // (the cracks are where the host's rounds ended)
                    break; // we already drew and heard our own shot
                }
                if (!Players.TryGetValue(shooter, out var sp))
                    break;
                ShotsSeen[shooter]++;
                Audio.Shot(def, sp.RenderEye);
                var shotEnds = ReadShotEnds(ref r, n, flags, out var through); // and the origin if it went through walls (GamePenetration.cs)
                var shotBarrels = ReadShotBarrels(ref r, shotEnds.Length, _shotBarrelsIn ??= new byte[256]); // which barrel fired each (GameMuzzle.cs)
                for (var i = 0; i < shotEnds.Length; i++)
                    AddTracer(TracerStart(sp, def, shotBarrels[i], now), shotEnds[i], def, now, flags, sp, through);
                if ((flags & 1) != 0)
                    ShotCracks(shotEnds, sp.RenderEye, def, now);
                CrowdShotFx(shotEnds, sp.RenderEye, flags); // blood in the far crowd (ZombiesCrowdFx.cs)
                break;
            }
            case (byte)Msg.ReloadFx when !IsServer && r.Has(2):
            {
                var who = r.U8();
                var weapon = r.U8();
                if (who != LocalId && Players.TryGetValue(who, out var p))
                {
                    Audio.Reload(Weapons.Get(weapon), p.RenderEye);
                    ThirdPersonArms.OnReload(who, p.DefFor(weapon).Reload * Perks.ReloadMult(p.Perks), now);
                }
                break;
            }
            case (byte)Msg.Kill when !IsServer && r.Has(4):
            {
                var kill = KillPacket.Read(ref r); // the protocol 5 extras are read only if present
                LogKill(kill.Killer, kill.Victim, kill.Headshot, kill.KillId);
                RecordKill(kill);
                break;
            }
            case (byte)Msg.Knock when !IsServer && r.Has(KnockBytes):
                OnKnock(r.U32(), r.Vec()); // a blast pushed the local player (Knockback.cs)
                break;
            default:
            {
                var handled = false;
                foreach (var m in _modules.Values) // a mode's own messages (Zombies: ZUse, ZEnts...; GameModeModule.HandlePacket)
                    if (m.HandlePacket(this, id, ref r, sender, now))
                    {
                        handled = true;
                        break;
                    }
                if (!handled && id == (byte)Msg.ZEvent)
                    OnZombiesPacket(id, ref r, sender, now); // special ammo flashes in any mode (AmmoEffectsPlayers.cs)
                break;
            }
        }
    }

    private void LogKill(byte killer, byte victim, bool headshot, byte killId)
    {
        string Name(byte id) => id == LocalId ? "You" : NameOf(id);
        if (killId == PveKillId && killer == victim)
        {
            Log($"{Name(victim)} {(victim == LocalId ? "were" : "was")} killed by the enemy", victim == LocalId); // co-op (GamePveAi.cs): no player gets the kill
            return;
        }
        Log($"{Name(killer)}  [{Throwables.KillName(killId)}{(headshot ? " - HEADSHOT" : "")}]  {Name(victim)}", killer == LocalId || victim == LocalId);

    }

    public void Dispose()
    {
        if (_hostOfStations)
        {
            _hostOfStations = false;
            StationMarkets.HostGames--; // (GameStationLife.cs)
        }
        World.OpenSky = false; // (the next thing to move anyone sets its own)
        ClosePlaces(); // free travel: the planetoids running beside it saved into the world first (GameTravel.cs)
        World.Enter(Place); // (its last save and goodbyes run in its own world)
        WorldOnExit(); // a saved world's last save, finished before anything closes (GameWorldSave.cs)
        _vehicleSpawn?.Reset(); // a faction vehicle being made is dropped, its thread ended (GameSandboxVehicles.cs)
        StressSummary("session over"); // a horde stress round's figures, if not written yet (ZombiesCrowdStress.cs)
        SayHostBye(); // the host tells everyone why before the connections close (GameHostBye.cs)
        UnhookSteamAuth(); // cancel my ticket / end every session (GameSteamAuth.cs)
        Net.Dispose();
        EndWeaponTweaks(); // a client drops the host's weapon tweaks (GameWeaponTweaks.cs)
        World.GravitySetting = 100; // the host's gravity setting ends with the session (GameGravity.cs)
        World.GravityScale = 1f;
        if (ReferenceEquals(WindowEntry.Boards, _zBoards))
            WindowEntry.Boards = []; // (the movers stop reading this game's windows)
        Place.Close();
    }
}
