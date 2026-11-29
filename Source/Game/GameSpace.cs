using Brutal.RakNetApi;
using CallOfSlop.Space;

namespace CallOfSlop;

/// <summary>
/// The space bubble in play (phase 3 of the space plan, docs/space/SPACE.md "The bubble"). A map that a star system's body
/// names (<c>"map"</c> in <c>Systems/*.json</c>, e.g. the Dev system's Planetoid) is played as that body's ground: the host
/// runs the system's space clock and ships (<see cref="SpaceFlight"/>) once a tick, and every peer works out the sky from
/// the clock (<see cref="SpaceBubble"/>: the real sun and moon, day and night as the body turns). What goes over the wire
/// (<see cref="Msg.Space"/>, protocol 125) is only what a client can't work out: which system and body, the clock (time and
/// speed), and the ships' states.
/// </summary>
public sealed partial class Game
{
    /// <summary>This map's bubble (null: the map isn't in a star system, or a client hasn't heard it yet).</summary>
    public SpaceSession? Space { get; private set; }

    /// <summary>Host: how often the clock goes out with no change (ticks), how often a ships packet goes out, how many ships fit in one.</summary>
    public const int SpaceClockEvery = 60, SpaceShipsEvery = 6, SpaceShipsPerPacket = 18;

    /// <summary>The most ships a bubble's system holds (the host's <see cref="SpaceShips"/>).</summary>
    public const int SpaceShipCapacity = 256;

    /// <summary>Client: a ship not heard of for this many ticks is gone (every ship comes round at least every 3 s at the cursor's pace up to 540 ships).</summary>
    public const int SpaceShipTimeoutTicks = 180;

    private Map? _spaceMap;
    private int _spaceSentSpeed = -1, _spaceSentFuel = -1;
    private int _spaceShipCursor;

    // Client: the bubble the host announced, applied once this PC has that map loaded.
    private string? _spacePendingMap, _spacePendingFile;
    private uint _spacePendingHash, _spacePendingTick, _spacePendingGalaxy;
    private int _spacePendingBody, _spacePendingSpeed;
    private long _spacePendingNs;
    private bool _spaceWarned;

    private enum SpaceMsg : byte
    {
        Bubble, // reliable, on a join and when the map changes: map name, system file ("" for none), file hash, body, then a clock
        Clock, // unreliable once a second, reliable on a change: host tick, time (ns), speed, u8 the host's fuel use in space (percent, protocol 326)
        Ships, // unreliable, 10 Hz: host tick, count, then per ship its id and ShipState (a cursor takes turns past one packet)
    }

    /// <summary>The space time to draw with: the clock between ticks (the frame's share of the next tick at the current speed).</summary>
    public SpaceTime SpaceRenderTime => Space is { } s ? s.Now + (long)(s.Speed * (double)_alpha * SpaceTime.NsPerSecond / World.TickRate) : default;

    /// <summary>Host: asks for a speed (0 pauses, up to 100,000x). The provisional rule (<see cref="SpaceTimeRule"/>) decides what runs. False on a client or with no bubble.</summary>
    public bool RequestTimeSpeed(int speed) => IsServer && Space?.Flight is { } f && f.RequestSpeed(speed, fromHost: true);

    /// <summary>
    /// Any peer, when the bubble is made: past the bubble's edge a free player falls by the body's own GM, as the ships do,
    /// so one who steps off a ship in orbit stays beside it (PointGravity.FreeFall). Both peers set it, so prediction agrees.
    /// </summary>
    private void SpaceOrbitPull()
    {
        if (GravityFrames.Point is not { } pg)
            return;
        var edge = SpaceEdge;
        (pg.OrbitMu, pg.OrbitFrom) = Space != null && edge > 0 ? (Space.Bubble.BodyInfo.Mu, edge) : (0, 0);
        // The game's frame turns with the body's ground (the bubble is fixed to it), so a free fall in it also feels that
        // turn: its spin in game axes, the same at any time (the axis is fixed to the ground).
        pg.OrbitSpin = pg.OrbitMu > 0 && Space is { } sp && sp.Bubble.PoseAt(sp.Now) is var pose ? pose.Rot.InverseRotate(pose.Spin).ToVector3() : System.Numerics.Vector3.Zero;
    }

    /// <summary>
    /// Host, every tick: the bubble follows the map, then the clock and the ships step and their news goes out.
    /// Allocation-free once the map's bubble is made.
    /// </summary>
    private void ServerTickSpace()
    {
        if (!ReferenceEquals(_spaceMap, World.Map))
        {
            MakeHostSpace();
            WriteSpaceBubble(_w);
            Net.Broadcast(_w.Span, PacketReliability.ReliableOrdered);
        }
        if (Space?.Flight is not { } f)
            return;
        ConstructPhysics.SpaceFuelScale = Math.Clamp(SpaceFuelPercent, SpaceFuelLeast, 100) / 100f; // (the host's: clients hear it with the clock)
        f.AnyoneBusy = SpaceAnyoneBusy();
        if (_opHolds.Count > 0)
            OpeningHoldsTick(Space); // (an opening's company held still: GameSpaceStart.cs)
        AllocProfile.Mark("space: nav");
        ServerTickNav(Space); // (ships under orders: where their drives point and how hard they push, GameNav.cs)
        AllocProfile.Mark("space: link routes");
        ServerTickLinkRoutes(Space); // (route ships' legs through space: GameSandboxLinked.cs)
        AllocProfile.Mark("space: launch before");
        SpaceLaunchBefore(f); // (ships that are constructs: their thrust and turn, GameSpaceLaunch.cs)
        AllocProfile.Mark("space: station hauls");
        if (ServerTick % World.TickRate == 13)
            StationHaulTick(Space, spread: true); // (stations a world builds and their routes' haulers: GameStationHaulers.cs)
        AllocProfile.Mark("space: hauler ships");
        StationHaulShips(Space, (int)(ServerTick % World.TickRate)); // (each hauler ship's leg and trade, once a second, spread over the second's ticks)
        AllocProfile.Mark("space: haul records");
        RecordsTick(); // (the haulers that are records: their due legs and trades, GameHaulRecords.cs)
        HaulTrafficTick(); // (and those on a leg, for the command view, every 2 s: GameHaulTraffic.cs)
        AllocProfile.Mark("space: haul builds");
        HaulBuildsTick(); // (the haulers and escorts being built, a slice a tick: GameStationHaulBuilds.cs)
        AllocProfile.Mark("space: haul templates");
        TemplatesTick(HaulBuildMs); // (a hauler blueprint's copy for its records' trades, a slice a tick)
        AllocProfile.Mark("space: moorings");
        StationMoorStep(f); // (ships moored at a station's berths go round with it; slow ships in an empty berth are moored: GameStations.cs)
        AllocProfile.Mark("space: other systems");
        SpaceAwayBefore(Space); // (and those in other systems: GameSpaceJump.cs)
        foreach (var af in Space.Away)
            if (af != null && af.Ships.AnyThrust())
                f.AnyoneBusy = true; // (a burn this tick is real time wherever it is: its own flight's test only sees its own)
        AllocProfile.Mark("space: skies");
        SpaceSkies(Space, f); // (where ships stop being ships, so time slows before one gets there: GameSpaceLanding.cs)
        var allowed = Math.Min(NavSpeedCap, Math.Max(1, TimeSpeedMost));
        AllocProfile.Mark("space: flight tick");
        f.Tick(Math.Min(Space.AwaySpeedLimit, allowed), allowed); // (ships under orders slow it before a burn: GameNavTrip.cs)
        foreach (var af in Space.Away)
            af?.Follow(f.Clock); // (the other systems' ships, on the same galaxy time)
        AllocProfile.Mark("space: launch after");
        SpaceLaunchAfter(f); // (constructs past the sky's edge become ships; ships pose their constructs or come back in)
        AllocProfile.Mark("space: jumps");
        SpaceJumpStep(Space); // (jump drives charge and jump; constructs in other systems are posed: GameSpaceJump.cs)
        AllocProfile.Mark("space: posed cargo");
        ConstructCargo.FollowPosed(Constructs); // (what the posed ships carry, where they now are)
        ConstructFrames.SpaceTimeSpeed = (float)f.Clock.Speed;
        AllocProfile.Mark("space: frames after");
        ConstructFrames.After(Constructs, posed: true, search: SpaceLaunched > 0); // (loose bodies aboard the posed ships: carried by their new poses, ConstructFrames.cs)
        AllocProfile.Mark("space: landings");
        SpaceLandingStep(Space, f); // (a ship within another planetoid's sky lands there, everyone aboard: GameSpaceLanding.cs)
        if (f.Clock.Speed != _spaceSentSpeed || SpaceFuelPercent != _spaceSentFuel)
        {
            _spaceSentSpeed = f.Clock.Speed;
            _spaceSentFuel = SpaceFuelPercent;
            WriteSpaceClock(_w, f);
            Net.Broadcast(_w.Span, PacketReliability.ReliableOrdered);
        }
        else if (ServerTick % SpaceClockEvery == 0)
        {
            WriteSpaceClock(_w, f);
            Net.Broadcast(_w.Span, PacketReliability.Unreliable);
        }
        if (ServerTick % SpaceShipsEvery == 0)
        {
            if (f.Ships.Count > 0)
            {
                WriteSpaceShips(_w, f.Ships, ref _spaceShipCursor, ServerTick, Space.GalaxyIndex, _spaceConstructOf);
                Net.Broadcast(_w.Span, PacketReliability.Unreliable);
            }
            for (var g = 0; g < Space.Away.Length; g++)
                if (Space.Away[g] is { Ships.Count: > 0 } af)
                {
                    WriteSpaceShips(_w, af.Ships, ref _spaceAwayCursor[g], ServerTick, g, _spaceConstructOf);
                    Net.Broadcast(_w.Span, PacketReliability.Unreliable);
                }
        }
    }

    /// <summary>
    /// Host: the bubble for the map now loaded. The galaxy's time and every system's ships carry on: in the same system
    /// the flight is kept; in another one (the group landed on a world of a system it jumped to: GameSpaceLanding.cs) that
    /// system's flight becomes the bubble's and the one left behind flies on beside it. A saved world's clock and ships
    /// replace them all (GameWorldSave.cs).
    /// </summary>
    private void MakeHostSpace()
    {
        _spaceMap = World.Map;
        _spaceShipCursor = 0;
        _spaceSentSpeed = _spaceSentFuel = -1;
        NavReset(); // (another map: no order outlives it, GameNav.cs)
        var old = Space;
        Space = null;
        if (!StarSystems.ForMap(World.Map.Name, out var e, out var body))
            return;
        var g = Galaxy.IndexOf(e.System);
        var saved = WorldSpaceFlight(e.System);
        var was = saved == null ? old?.Flight : null; // (the flights to carry on, when no save says otherwise)
        var sameSystem = was != null && ReferenceEquals(was.System, e.System);
        var kept = sameSystem ? was : was != null && g >= 0 && old!.GalaxyIndex >= 0 ? old.Away[g] : null;
        var start = was != null && (sameSystem || g >= 0 && old!.GalaxyIndex >= 0) ? old!.Now : e.System.Start;
        var flight = saved ?? kept ?? new SpaceFlight(e.System, SpaceShipCapacity, start);
        Space = new SpaceSession(new SpaceBubble(e.System, body), e.Hash, World.Map.Name, flight);
        SpaceOrbitPull();
        if (was != null && (sameSystem || g >= 0 && old!.GalaxyIndex >= 0))
        {
            for (var k = 0; k < old!.Away.Length; k++)
                if (k != g && old.Away[k] is { } af)
                    Space.Adopt(k, af); // (ships in other systems carry on too)
            if (!sameSystem)
            {
                Space.Adopt(old.GalaxyIndex, was);
                flight.RequestSpeed(was.RequestedSpeed, fromHost: true);
            }
        }
        WorldSpaceShips();
        Console.WriteLine($"[space] {World.Map.Name} is {e.System.Bodies[body].Name} in {e.System.Name} ({e.System.File}), space time {flight.Clock.Now}");
    }

    /// <summary>
    /// The "is anyone busy" test of the time speed rule (docs/space/SPACE.md "Time speed"): a ship in space burning its engines
    /// (its thrust needs real-time steps) keeps space at 1x. Life in the bubble doesn't: its physics runs at 60 Hz whatever
    /// the space clock does, so walking, driving and building no longer stop the orbits (Karl, 2026-11-04: "players moving
    /// stops the orbital mechanics" was a bug). The speed itself stays the host's (the provisional multiplayer rule).
    /// </summary>
    internal bool SpaceAnyoneBusy()
    {
        if (Phase != MatchPhase.Playing || SpaceLaunched == 0)
            return false;
        foreach (var c in Constructs.Bodies)
            if (c.SpaceShip != 0 && c.ThrustShow > 0)
                return true;
        return false;
    }

    /// <summary>Host: a joiner hears the bubble (and the clock in it) before anything else of space.</summary>
    private void SendSpaceState(RakNetGUID to)
    {
        if (Space == null)
            return; // no bubble: the joiner's Space stays null
        WriteSpaceBubble(_w);
        Net.SendTo(to, _w.Span, PacketReliability.ReliableOrdered);
    }

    private void WriteSpaceBubble(PacketWriter w)
    {
        w.Begin(Msg.Space).U8((byte)SpaceMsg.Bubble);
        if (Space?.Flight is not { } f)
        {
            w.Str(World.Map.Name).Str("").U32(0).U8(0).U32(ServerTick).U64(0).U32(1).U32(Galaxy.Hash);
            return;
        }
        w.Str(Space.MapName).Str(f.System.File).U32(Space.Hash).U8((byte)Space.Bubble.Body)
            .U32(ServerTick).U64((ulong)f.Clock.Now.Ns).U32((uint)f.Clock.Speed).U32(Galaxy.Hash);
    }

    private void WriteSpaceClock(PacketWriter w, SpaceFlight f) =>
        w.Begin(Msg.Space).U8((byte)SpaceMsg.Clock).U32(ServerTick).U64((ulong)f.Clock.Now.Ns).U32((uint)f.Clock.Speed).U8((byte)Math.Clamp(SpaceFuelPercent, SpaceFuelLeast, 100));

    /// <summary>
    /// One ships packet of one system (phase 6: its galaxy index): up to <see cref="SpaceShipsPerPacket"/> ships from the
    /// cursor on (so past one packet's worth every ship still takes its turn), each its id, the construct it pictures and
    /// whether that is parked (<paramref name="constructOf"/>, by ship id: the construct id, plus 1 << 16 when parked; 0:
    /// none) and <see cref="ShipState"/>. Returns how many it holds.
    /// </summary>
    public static int WriteSpaceShips(PacketWriter w, SpaceShips ships, ref int cursor, uint tick, int system = 0, int[]? constructOf = null)
    {
        var n = Math.Min(SpaceShipsPerPacket, ships.Count);
        w.Begin(Msg.Space).U8((byte)SpaceMsg.Ships).U32(tick).U8((byte)system).U8((byte)n);
        Span<byte> buf = stackalloc byte[ShipState.Size];
        for (var k = 0; k < n; k++)
        {
            if (cursor >= ships.Count)
                cursor = 0;
            ShipState.Of(ships, cursor).Write(buf);
            var id = ships.Ids[cursor];
            var construct = constructOf?[id] ?? 0;
            w.U16(id).U16((ushort)construct).U8((byte)(construct >> 16)).Bytes(buf);
            cursor++;
        }
        return n;
    }

    /// <summary>Any peer: a <see cref="Msg.Space"/> (after the id). The host ignores them (it sends them).</summary>
    private void ReadSpace(ref PacketReader r)
    {
        if (IsServer || !r.Has(1))
            return;
        switch ((SpaceMsg)r.U8())
        {
            case SpaceMsg.Bubble when r.Has(2):
            {
                _spacePendingMap = r.Str();
                _spacePendingFile = r.Has(1) ? r.Str() : "";
                if (!r.Has(4 + 1 + 4 + 8 + 4))
                {
                    _spacePendingMap = null;
                    return;
                }
                _spacePendingHash = r.U32();
                _spacePendingBody = r.U8();
                _spacePendingTick = r.U32();
                _spacePendingNs = (long)r.U64();
                _spacePendingSpeed = (int)r.U32();
                _spacePendingGalaxy = r.Has(4) ? r.U32() : 0;
                _spaceWarned = false;
                ApplySpacePending();
                break;
            }
            case SpaceMsg.Clock when r.Has(4 + 8 + 4):
            {
                var tick = r.U32();
                var ns = (long)r.U64();
                var speed = (int)r.U32();
                if (r.Has(1))
                    ConstructPhysics.SpaceFuelScale = Math.Clamp((int)r.U8(), SpaceFuelLeast, 100) / 100f; // (the host's Fuel use in space)
                if (_spacePendingMap != null && tick >= _spacePendingTick)
                    (_spacePendingTick, _spacePendingNs, _spacePendingSpeed) = (tick, ns, speed); // not applied yet: keep the newest
                Space?.HostClock(tick, new SpaceTime(ns), speed);
                break;
            }
            case SpaceMsg.Ships when r.Has(6) && Space is { } s:
            {
                r.U32();
                var system = r.U8();
                var n = r.U8();
                for (var k = 0; k < n && r.Has(5 + ShipState.Size); k++)
                {
                    var id = r.U16();
                    var construct = r.U16();
                    var parked = r.U8();
                    if (s.HostShip(id, system, construct, ShipState.Read(r.Take(ShipState.Size))) && construct != 0 && Constructs.Get(construct) is { } c)
                        c.SpaceAway = parked != 0 ? (byte)(system + 1) : (byte)0; // (parked, and in which system: GameSpaceJump.cs)
                }
                break;
            }
        }
    }

    /// <summary>Client: the announced bubble, once this PC has the host's map (a map change can land after the message).</summary>
    private void ApplySpacePending()
    {
        if (_spacePendingMap is not { } map || !string.Equals(World.Map.Name, map, StringComparison.OrdinalIgnoreCase))
            return;
        var file = _spacePendingFile ?? "";
        _spacePendingMap = null;
        Space = null;
        _spaceMap = World.Map;
        if (file.Length == 0)
            return;
        if (!StarSystems.ByFile(file, out var e) || e.Hash != _spacePendingHash || (uint)_spacePendingBody >= (uint)e.System.Count)
        {
            if (!_spaceWarned)
                Console.WriteLine($"[space] the host's star system {file} isn't the same as this PC's (missing or a different file): no sky from it");
            _spaceWarned = true;
            return;
        }
        Space = new SpaceSession(new SpaceBubble(e.System, _spacePendingBody), e.Hash, map, null);
        SpaceOrbitPull();
        Space.GalaxyOk = _spacePendingGalaxy == Galaxy.Hash;
        if (!Space.GalaxyOk)
            Console.WriteLine("[space] the host's star systems aren't the same as this PC's: its ships in other systems won't show");
        Space.HostClock(_spacePendingTick, new SpaceTime(_spacePendingNs), _spacePendingSpeed);
    }

    /// <summary>Client, every tick: the clock runs on between the host's, ships not heard of go, a waiting bubble is applied.</summary>
    private void ClientTickSpace()
    {
        if (_spacePendingMap != null)
            ApplySpacePending();
        if (Space is not { } s)
            return;
        if (!ReferenceEquals(_spaceMap, World.Map))
        {
            NavReset();
            Space = null; // a new map: the host's next bubble says what it is
            return;
        }
        s.ClientTick();
    }
}

/// <summary>A client's copy of one host ship: its last states and when the last one came (the client's ticks).</summary>
public sealed class ShipView
{
    public readonly ShipTrack Track = new();
    public long HeardTick;

    /// <summary>The galaxy system it is in (phase 6), and the construct it pictures (0: none).</summary>
    public int System;
    public ushort Construct;
}

/// <summary>
/// The bubble on one peer: the system and body (<see cref="SpaceBubble"/>), and the clock. On the host the clock and the
/// ships are <see cref="Flight"/>'s; a client runs its own clock between the host's (set from each one it hears) and keeps
/// a <see cref="ShipTrack"/> per host ship.
/// </summary>
public sealed class SpaceSession
{
    public readonly SpaceBubble Bubble;
    public readonly uint Hash;
    public readonly string MapName;

    /// <summary>Host only: the system's clock and ships.</summary>
    public readonly SpaceFlight? Flight;

    private readonly SpaceClock _clock = new();
    private uint _hostTick;
    private bool _heardClock;
    private long _ticks;

    /// <summary>Client: the host's ships by id (in every system: <see cref="ShipView.System"/>).</summary>
    public readonly Dictionary<ushort, ShipView> Ships = new(64);

    /// <summary>The bubble's system's index in the galaxy (Galaxy.cs; -1 if it isn't one of this PC's).</summary>
    public readonly int GalaxyIndex;

    /// <summary>
    /// Client: the host's galaxy is this PC's (the same system files in the same order: <see cref="Galaxy.Hash"/>), so its
    /// ships in other systems can be followed. Without it only the bubble's own system's ships are.
    /// </summary>
    public bool GalaxyOk = true;

    /// <summary>
    /// Host only: the other systems' flights (phase 6, Game/GameSpaceJump.cs), by galaxy index, made when a ship first
    /// jumps there and stepped to the bubble's clock (<see cref="SpaceFlight.Follow"/>).
    /// </summary>
    public readonly SpaceFlight?[] Away = new SpaceFlight?[Galaxy.MaxSystems];

    public SpaceSession(SpaceBubble bubble, uint hash, string mapName, SpaceFlight? flight)
    {
        Bubble = bubble;
        Hash = hash;
        MapName = mapName;
        Flight = flight;
        GalaxyIndex = Galaxy.IndexOf(bubble.System);
        if (flight != null)
            flight.Ships.IdTaken = AwayHas;
    }

    /// <summary>Host: a system's flight by galaxy index (the bubble's, or one a ship jumped to; null when none yet).</summary>
    public SpaceFlight? FlightOf(int galaxy) => galaxy == GalaxyIndex ? Flight : (uint)galaxy < (uint)Away.Length ? Away[galaxy] : null;

    /// <summary>Host: another system's flight, made on first use at the bubble's time.</summary>
    public SpaceFlight AwayFlight(int galaxy)
    {
        if (galaxy == GalaxyIndex)
            return Flight!;
        if (Away[galaxy] is { } f)
            return f;
        f = new SpaceFlight(Space.Galaxy.System(galaxy), Game.SpaceShipCapacity, Flight!.Clock.Now);
        f.Ships.IdTaken = id => Taken(id, galaxy);
        Away[galaxy] = f;
        return f;
    }

    /// <summary>Host: a flight from the bubble before this one (the map changed) flies on here as another system's.</summary>
    public void Adopt(int galaxy, SpaceFlight f)
    {
        if ((uint)galaxy >= (uint)Away.Length || galaxy == GalaxyIndex)
            return;
        f.Ships.IdTaken = id => Taken(id, galaxy);
        Away[galaxy] = f;
    }

    /// <summary>Is a ship id in use in any system but <paramref name="except"/>'s (ids are shared across the galaxy)?</summary>
    private bool Taken(ushort id, int except)
    {
        if (except != GalaxyIndex && Flight != null && Flight.Ships.IndexOfId(id) >= 0)
            return true;
        for (var g = 0; g < Away.Length; g++)
            if (g != except && Away[g] is { } f && f.Ships.IndexOfId(id) >= 0)
                return true;
        return false;
    }

    private bool AwayHas(ushort id) => Taken(id, GalaxyIndex);

    /// <summary>Host: the slowest speed the other systems' ships can follow (their own <see cref="SpaceShips.MaxSpeed"/>).</summary>
    public int AwaySpeedLimit
    {
        get
        {
            var w = int.MaxValue;
            foreach (var f in Away)
                if (f is { Ships.Count: > 0 })
                    w = Math.Min(w, f.Ships.MaxSpeed);
            return w;
        }
    }

    public bool IsHost => Flight != null;
    public StarSystem System => Bubble.System;
    public SpaceTime Now => Flight?.Clock.Now ?? _clock.Now;
    public int Speed => Flight?.Clock.Speed ?? _clock.Speed;

    /// <summary>Is this the bubble of that map?</summary>
    public bool IsFor(Map map) => string.Equals(MapName, map.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Client: a clock from the host (older ones, by host tick, are dropped).</summary>
    public void HostClock(uint tick, SpaceTime t, int speed)
    {
        if (_heardClock && tick < _hostTick)
            return;
        _heardClock = true;
        _hostTick = tick;
        _clock.Speed = speed;
        _clock.Set(t);
    }

    /// <summary>Client: a ship's state from the host, in a galaxy system (phase 6), and the construct it is the picture of (0: none). False when dropped.</summary>
    public bool HostShip(ushort id, int system, ushort construct, in ShipState s)
    {
        if (system != GalaxyIndex && (!GalaxyOk || (uint)system >= (uint)Space.Galaxy.Count))
            return false;
        var sys = system == GalaxyIndex ? System : Space.Galaxy.System(system);
        if (s.Primary >= sys.Count)
            return false;
        if (!Ships.TryGetValue(id, out var v))
            Ships[id] = v = new ShipView();
        if (v.System != system)
            v.Track.Clear(); // (it jumped: the old system's states mean nothing in the new one)
        v.System = system;
        v.Construct = construct;
        v.Track.Push(s);
        v.HeardTick = _ticks;
        return true;
    }

    /// <summary>The system a client's copy of a ship is in.</summary>
    public StarSystem SystemOf(ShipView v) => v.System == GalaxyIndex || (uint)v.System >= (uint)Space.Galaxy.Count ? System : Space.Galaxy.System(v.System);

    /// <summary>Client, once a tick.</summary>
    public void ClientTick()
    {
        _clock.Tick();
        _ticks++;
        if (_ticks % 60 != 0 || Ships.Count == 0)
            return;
        foreach (var (id, v) in Ships)
            if (_ticks - v.HeardTick > Game.SpaceShipTimeoutTicks)
                Ships.Remove(id);
    }

    /// <summary>Client: where a host ship is at a time (ecliptic). False when unknown.</summary>
    public bool SampleShip(ushort id, SpaceTime t, out SpacePos pos, out Vec3d vel)
    {
        pos = default;
        vel = default;
        return Ships.TryGetValue(id, out var v) && v.Track.Sample(SystemOf(v), t, out pos, out vel);
    }
}
