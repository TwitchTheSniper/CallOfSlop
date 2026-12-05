using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>
/// Snapshots (server -> each client, 30 Hz): every player's movement, aim and health, plus slow fields (score,
/// loadout, perks) when they change. Wire format and packing in Snapshot.cs; sized for 32 players in one datagram,
/// split into parts when it isn't.
/// </summary>
public sealed partial class Game
{
    /// <summary>Snapshots between full refreshes of everyone's slow fields.</summary>
    public const int SlowRefreshEvery = 8;

    /// <summary>Ticks a changed slow field keeps being resent (covers lost packets).</summary>
    private const uint SlowResendTicks = 30;

    /// <summary>
    /// Relevance: players further than this from the recipient (and dead players) go out in every other snapshot
    /// (15 Hz, alternating halves), the rest in every one. Interpolation covers the gap; lag compensation runs on the
    /// server's own history, so hits are unaffected. Cuts a 32-player lobby's traffic by roughly a third.
    /// </summary>
    public const float NearDistance = 40f;

    /// <summary>Self-test: false sends everyone in every snapshot (to compare).</summary>
    public static bool SnapshotRelevance = true;

    private readonly List<SnapPlayer> _snapFast = new(MaxPlayers);
    private readonly List<SnapPlayer> _snapMine = new(MaxPlayers);
    private readonly List<SnapSlow> _snapSlow = new(MaxPlayers);
    private readonly List<PacketWriter> _snapParts = new();
    private readonly SnapSlow[] _lastSlow = new SnapSlow[256];
    private readonly uint[] _slowChangedTick = new uint[256];
    private readonly bool[] _lastAlive = new bool[256];
    private readonly uint[] _aliveChangedTick = new uint[256];
    private PlayerMask _lastPresent;
    private uint _snapCounter;

    /// <summary>Snapshot statistics (server): packets and payload bytes built, and the most parts one snapshot needed. A client counts the packets and bytes it receives in the first two (the perf window).</summary>
    public long SnapPackets, SnapBytes;

    public int SnapMaxParts, SnapMaxBytes;

    private static SnapPlayer FastOf(Player p) => new()
    {
        Id = p.Id, Position = p.Position, Velocity = p.Sim.Velocity, Yaw = p.Yaw, Pitch = p.Pitch,
        Health = (byte)Math.Clamp(p.Health, 0, 255), Alive = p.Alive, Grounded = p.Sim.Grounded, Stance = p.Sim.Stance,
        Weapon = p.Weapon, Boost = p.Sim.BoostTicks, MantleTicks = p.Sim.MantleTicks, MantleTo = p.Sim.MantleTo,
        Shield = p.ShieldCharges, Regen = p.Regenerating, Blood = p.Blood, Lamp = p.Flashlight && p.Alive && (p.Sim.Gear & PilotGear.CapLamp) != 0, // (Survival: only with a Cap Lamp in the backpack, Sean 2026-12-02; Creative wears one always)
        RideBody = p.Alive ? p.Sim.RideBody : (ushort)0, RideSeg = p.Sim.RideSeg, RideLocal = p.Sim.RideLocal, RideUp = p.Sim.RideUp,
        RideLadder = p.Alive && p.Sim.RideBody != 0 && p.Sim.RideLadder != 0 ? (ushort)(p.Sim.RideLadderPart + 1) : (ushort)0,
        Noclip = p.Alive && p.Sim.Noclip,
        NoclipHold = p.Alive && p.Sim.Noclip && p.Sim.NoclipHold,
        Canopy = p.Alive ? p.Sim.Canopy : (byte)0,
    };

    private static SnapSlow SlowOf(Player p) => new()
    {
        Id = p.Id, Kills = p.Kills, Deaths = p.Deaths, Primary = p.Primary, Secondary = p.Secondary,
        PrimaryKit = p.PrimaryKit, SecondaryKit = p.SecondaryKit, Perks = p.Perks,
    };

    /// <summary>Server, each snapshot tick: works out the shared entries once, then builds and sends each client's packets.</summary>
    private void SendSnapshots()
    {
        PrepareSnapshot();
        foreach (var (guid, id) in _clients.Values)
        {
            if (!Players.TryGetValue(id, out var p))
                continue;
            var n = BuildSnapshotFor(p);
            for (var i = 0; i < n; i++)
                Net.SendTo(guid, _snapParts[i].Span, PacketReliability.UnreliableSequenced);
        }
    }

    /// <summary>Fills the shared fast list and picks which slow entries go out this time.</summary>
    private void PrepareSnapshot()
    {
        _snapCounter++;
        _snapFast.Clear();
        _snapSlow.Clear();
        var present = default(PlayerMask);
        foreach (var p in Players.Values)
        {
            var fast = FastOf(p);
            SandboxSnapSeat(p, ref fast); // seated: the seat and the look relative to it (GameSandbox.cs)
            _snapFast.Add(fast);
            if (_lastAlive[p.Id] != p.Alive)
            {
                _lastAlive[p.Id] = p.Alive;
                _aliveChangedTick[p.Id] = ServerTick; // a death or a respawn (teleport) goes to everyone at once
            }
            present.Set(p.Id);
            var slow = SlowOf(p);
            var isNew = !_lastPresent.Has(p.Id);
            if (isNew || !slow.Equals(_lastSlow[p.Id]))
            {
                _lastSlow[p.Id] = slow;
                _slowChangedTick[p.Id] = ServerTick;
            }
            if (ServerTick - _slowChangedTick[p.Id] <= SlowResendTicks || _snapCounter % SlowRefreshEvery == p.Id % SlowRefreshEvery)
                _snapSlow.Add(slow);
        }
        _lastPresent = present;
    }

    /// <summary>Self-test (--bot-bench): the snapshot <paramref name="p"/> would get now, its bytes and parts.</summary>
    internal (int Bytes, int Parts) SelfTestSnapshotFor(Player p)
    {
        PrepareSnapshot();
        var n = BuildSnapshotFor(p);
        var bytes = 0;
        for (var i = 0; i < n; i++)
            bytes += _snapParts[i].Length;
        return (bytes, n);
    }

    /// <summary>Builds one recipient's packets into <see cref="_snapParts"/>; returns how many.</summary>
    private int BuildSnapshotFor(Player p)
    {
        var header = new SnapHeader
        {
            Tick = ServerTick, AckSeq = p.LastProcessedSeq, Phase = Phase, TimeLeft = (float)TimeLeft, Winner = Winner, Present = _lastPresent,
        };
        var own = new SnapOwn
        {
            Position = p.Position, Velocity = p.Sim.Velocity, Felt = p.FeltPull, MantleTo = p.Sim.MantleTo, Mantling = p.Sim.MantleTicks > 0, Slow = SlowOf(p),
            Ride = p.Sim.RideBody != 0 || p.Sim.RideFree > 0, RideBody = p.Sim.RideBody, RideSeg = p.Sim.RideSeg, RideAir = p.Sim.RideAir,
            RideClimb = p.Sim.RideClimb, RideFree = p.Sim.RideFree, RideGrip = ConstructRide.GripByte(p.Sim.RideGripUp), RideOn = p.Sim.RideOn,
            RideLocal = p.Sim.RideLocal, RideClimbTo = p.Sim.RideClimbTo, RideUp = p.Sim.RideUp, RideVel = p.Sim.RideVel, RideFeltOn = p.Sim.RideFeltOn, RideFelt = p.Sim.RideFelt, Cling = p.Sim.Cling,
            RideLadder = p.Sim.RideClimb > 0 ? p.Sim.RideLadder : (byte)0, RideLadderPart = p.Sim.RideLadderPart, RideClimbNext = p.Sim.RideClimbNext, RideClimbLast = p.Sim.RideClimbLast,
            Worn = (p.Sim.Gear | p.Sim.Canopy | p.Sim.GearDelay) != 0, Gear = p.Sim.Gear, Canopy = p.Sim.Canopy, GearDelay = p.Sim.GearDelay, JetFuel = p.Sim.JetFuel, GearJump = p.Sim.GearJump,
        };
        // This recipient's selection: near and alive every time, the rest on alternate snapshots.
        _snapMine.Clear();
        foreach (var f in _snapFast)
            if (!SnapshotRelevance || f.Id == p.Id || (f.Alive && System.Numerics.Vector3.DistanceSquared(f.Position, p.Position) < NearDistance * NearDistance)
                || (_snapCounter + f.Id) % 2 == 0 || ServerTick - _aliveChangedTick[f.Id] <= World.SnapshotEvery * 2)
                _snapMine.Add(f);
        var ownIndex = -1; // (a loop, not FindIndex with a lambda: that made a closure and a delegate per recipient per snapshot)
        for (var i = 0; i < _snapMine.Count; i++)
            if (_snapMine[i].Id == p.Id)
            {
                ownIndex = i;
                break;
            }
        var n = Snapshot.Build(header, own, _snapMine, ownIndex, _snapSlow, _snapParts);
        SnapPackets += n;
        SnapMaxParts = Math.Max(SnapMaxParts, n);
        for (var i = 0; i < n; i++)
        {
            SnapBytes += _snapParts[i].Length;
            SnapMaxBytes = Math.Max(SnapMaxBytes, _snapParts[i].Length);
        }
        return n;
    }

    // ---- Client ------------------------------------------------------------------------------------

    private readonly Snapshot.Packet _snapIn = new();
    private int _snapPartsSeen;

    private void ReadState(ref PacketReader r, double now)
    {
        if (!Snapshot.Read(ref r, _snapIn))
            return;
        var h = _snapIn.Header;
        var tick = h.Tick;
        if (_clockStarted && (tick < ServerTick || (tick == ServerTick && (_snapPartsSeen & (1 << h.Part)) != 0)))
            return; // old, or a part we already have
        if (!_clockStarted || tick > ServerTick)
        {
            _snapPartsSeen = 0;
            var wasCountdown = Phase == MatchPhase.Countdown;
            if (Phase == MatchPhase.Warmup && h.Phase == MatchPhase.Countdown)
                _countdownStartedFlag = true; // everyone's ready: the countdown opens the loadout screen
            Phase = h.Phase;
            TimeLeft = h.TimeLeft;
            if (wasCountdown && h.Phase == MatchPhase.Playing)
                OnPlayStarted();
            Winner = h.Winner;
            ServerTick = tick;
            OnSnapshotTiming(tick, now);
            // Whoever isn't in the presence mask has left.
            List<byte>? gone = null;
            foreach (var id in Players.Keys)
                if (!h.Present.Has(id))
                    (gone ??= new List<byte>()).Add(id);
            if (gone != null)
                foreach (var id in gone)
                    Players.Remove(id);
        }
        _snapPartsSeen |= 1 << h.Part;

        foreach (var f in _snapIn.Fast)
            GetOrAddRemote(f.Id, f); // new players first, so their slow fields have somewhere to go
        // Slow fields next (the local player's loadout decides what a respawn equips).
        if (_snapIn.Own is { } own)
            ApplySlow(own.Slow with { Id = LocalId });
        foreach (var s in _snapIn.Slow)
            if (s.Id != LocalId || _snapIn.Own == null)
                ApplySlow(s);

        foreach (var f in _snapIn.Fast)
        {
            var e = f;
            var p = GetOrAddRemote(e.Id, e);
            var wasAlive = p.Alive;
            p.Health = e.Health;
            p.Alive = e.Alive;
            p.ShieldCharges = e.Shield;
            p.Regenerating = e.Regen;
            p.Blood = e.Blood; // blood marks (BodyBlood.cs)
            if (e.Id != LocalId)
                p.Flashlight = e.Lamp; // (the local player's own is FlashlightOn: GameSandboxFlashlight.cs)
            if (e.Id == LocalId)
            {
                if (_snapIn.Own is { } o)
                {
                    e.Position = o.Position; // exact, so prediction doesn't chase rounding errors
                    e.Velocity = o.Velocity;
                    p.FeltPull = o.Felt; // (the felt-g readout, UiVitalsPanel.cs)
                    if (o.Mantling)
                        e.MantleTo = o.MantleTo;
                }
                var ownMove = MoveOf(e, p.Perks);
                if (_snapIn.Own is { Ride: true } ro)
                {
                    // The exact ride state (protocol 102): the replay starts in the construct's frame (ConstructRide.cs).
                    ownMove.RideBody = ro.RideBody;
                    ownMove.RideSeg = ro.RideSeg;
                    ownMove.RideOn = ro.RideOn;
                    ownMove.RideAir = ro.RideAir;
                    ownMove.RideClimb = ro.RideClimb;
                    ownMove.RideFree = ro.RideFree;
                    ownMove.RideGripUp = ConstructRide.GripVec(ro.RideGrip);
                    ownMove.RideLocal = ro.RideLocal;
                    ownMove.RideClimbTo = ro.RideClimbTo;
                    ownMove.RideLadder = ro.RideLadder;
                    ownMove.RideLadderPart = ro.RideLadderPart;
                    ownMove.RideClimbNext = ro.RideClimbNext;
                    ownMove.RideClimbLast = ro.RideClimbLast;
                    ownMove.RideUp = ro.RideUp;
                    ownMove.RideVel = ro.RideVel;
                    ownMove.RideFeltOn = ro.RideFeltOn; // (ship gravity: the server's pull for the replay, ShipGravity.cs)
                    ownMove.RideFelt = ro.RideFelt;
                    ownMove.Cling = ro.Cling; // (a clinging shell's grip state: the replay tears off where the server did)
                }
                else
                {
                    ownMove.RideBody = 0;
                    ownMove.RideUp = default;
                    ownMove.RideFeltOn = false;
                }
                if (_snapIn.Own is { } worn)
                {
                    ownMove.Gear = worn.Gear;
                    ownMove.Canopy = worn.Canopy;
                    ownMove.GearDelay = worn.GearDelay;
                    ownMove.JetFuel = worn.JetFuel;
                    ownMove.GearJump = worn.GearJump;
                }
                if (SandboxOn)
                {
                    // The seat comes with the move it goes with, so a replay never runs a rider's frame from inside a seat (or the reverse).
                    ref var seatHand = ref SandboxHands.Hand(LocalId);
                    (seatHand.SeatBody, seatHand.SeatPart) = (e.SeatBody, e.SeatPart);
                }
                var respawned = !_localInitialized || (e.Alive && !wasAlive);
                _localInitialized = true;
                if (respawned)
                {
                    p.Yaw = e.Yaw;
                    p.Pitch = e.Pitch;
                    OnLocalSpawn(p);
                }
                else
                {
                    SyncLocalSlots(p, refill: false); // loadout applied mid-life (out of combat)
                }
                SteerMoverClock(tick, h.AckSeq);
                SepNoteLag(tick, h.AckSeq); // how late the server runs our input (PlayerSeparation.cs)
                Reconcile(p, h.AckSeq, ownMove, e.Alive, respawned);
            }
            else
            {
                p.Weapon = e.Weapon;
                p.Sim = MoveOf(e, p.Perks);
                p.Yaw = SandboxWorldYaw(e.Yaw, e.SeatBody, e.SeatPart); // (seated: the yaw came relative to the seat)
                p.Pitch = e.Pitch;
                if (e.Alive && !wasAlive)
                    p.Snaps.Clear();
                p.Snaps.Add(new Snap
                {
                    Tick = tick, Position = e.Position, Velocity = e.Velocity, Yaw = e.Yaw, Pitch = e.Pitch, Stance = e.Stance, Grounded = e.Grounded, Mantling = e.MantleTicks > 0,
                    SeatBody = e.SeatBody, SeatPart = e.SeatPart, RideBody = e.RideBody, RideSeg = e.RideSeg, RideLocal = e.RideLocal, RideUp = e.RideUp, RideLadder = e.RideLadder, Noclip = e.Noclip,
                });
                if (p.Snaps.Count > Player.MaxSnaps)
                    p.Snaps.RemoveAt(0);
            }
        }
    }

    private static MoveState MoveOf(in SnapPlayer e, PerkSet perks) => new()
    {
        Position = e.Position, Velocity = e.Velocity, Grounded = e.Grounded, Stance = e.Stance, MantleTicks = e.MantleTicks, MantleTo = e.MantleTo,
        MovePerk = perks.Movement, BoostTicks = e.Boost, Noclip = e.Noclip, NoclipHold = e.NoclipHold, Canopy = e.Canopy,
        RideBody = e.RideBody, RideSeg = e.RideSeg, RideLocal = e.RideLocal, RideWorld = e.Position, RideUp = e.RideUp, RideUpW = e.RideUp, // (RideUpW: the frame's turn is put in by SandboxRideRender and the adopt)
    };

    private Player GetOrAddRemote(byte id, in SnapPlayer e)
    {
        if (Players.TryGetValue(id, out var p))
            return p;
        p = new Player { Id = id, Yaw = e.Yaw, Pitch = e.Pitch, Name = _names.GetValueOrDefault(id) ?? "" };
        if (_cosmetics.TryGetValue(id, out var cosmetics))
            ApplyCosmetics(p, cosmetics); // the roster came first (GameCosmetics.cs)
        p.SteamId = _steamIds.GetValueOrDefault(id); // and the Steam ids with it (GameSteam.cs)
        p.Teleport(e.Position);
        Players[id] = p;
        ApplyHeardShell(p); // (wearing a robot shell when we joined: GameRobotShell.cs)
        return p;
    }

    private void ApplySlow(in SnapSlow s)
    {
        if (!Players.TryGetValue(s.Id, out var p))
            return; // their movement is in another part of this snapshot; the slow fields come round again soon
        p.Kills = s.Kills;
        p.Deaths = s.Deaths;
        p.Primary = s.Primary;
        p.Secondary = s.Secondary;
        p.PrimaryKit = s.PrimaryKit;
        p.SecondaryKit = s.SecondaryKit;
        p.Perks = s.Perks;
    }
}
