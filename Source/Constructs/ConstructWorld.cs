using System.Numerics;

namespace CallOfSlop;

/// <summary>What a ray hit on a construct.</summary>
public struct ConstructHit
{
    public Construct Body;
    public int Part;
    public float Distance;
    public Vector3 Point, Normal;
    public byte SlotPlus1; // physical storage: the stored part hit is in this slot of the part (plus one; 0: the part itself)
    public ushort RoutePlus1; // routed links: the link hit (plus one; 0: a part), its segment in RouteSeg (Part: the part at that segment's end)
    public ushort RouteSeg;
    public byte TrackPlus1; // a freeform track: the track hit (plus one; 0: none); Part is its first wheel
    public bool Glass; // the box hit is a glass pane: rounds go on through it (and break it)
    public byte RackPlus1, RackLane; // a Piece Rack (a look): the column of the stack hit, plus one (0: none), and its stack (ConstructRackPack.cs)
    public ushort RiderPlus1; // a piece riding a conveyor (a look): its index in the body's riders, plus one (0: none); Part is the conveyor's host
}

/// <summary>
/// Every construct in a match (server: simulated; client: a mirror of what the server sends). Owns the bodies, splitting
/// cut-off pieces into wrecks, per-part damage, ray tests, keeping players out of constructs. There is no design cap on
/// how many bodies a world holds (board item cl01): sleeping bodies cost nothing a tick, and the queries go through a
/// broadphase grid (ConstructBroadphase.cs). Only a safety cap stays, the host's <see cref="BodyCap"/> and
/// <see cref="PartCap"/>, against runaway spam.
/// Changes the network must carry are queued (<see cref="StructureDirty"/>, <see cref="Removed"/>, <see cref="HealthDirty"/>).
/// </summary>
public sealed partial class ConstructWorld
{
    // Safety caps (the host's "Max constructs"), not design caps: defaults, and the most a host may set (ids are ushort).
    public const int DefaultBodyCap = 10000;
    public const int DefaultPartCap = 250000;
    public const int MostBodies = 60000;
    public const int MostParts = 2000000;
    public const float FallOutY = -30f;

    /// <summary>
    /// Has a body at <paramref name="pos"/> gone out of the world? Below <see cref="FallOutY"/> on an ordinary map; on a
    /// planetoid, that far under its lowest ground (things there sit kilometres below Y 0); on another planet with point
    /// gravity (Pocket Planet), at its core.
    /// </summary>
    public static bool FellOut(Vector3 pos, IWorldQuery query)
    {
        if (query is PhysicsWorld { Planet: not null } planet)
            return planet.Underworld(pos, -FallOutY);
        if (GravityFrames.Point is { } point)
            return Vector3.DistanceSquared(pos, point.Center) < 4f;
        return pos.Y < FallOutY;
    }

    /// <summary>The most bodies (constructs, wrecks and loose parts) the world holds: the host's safety cap.</summary>
    public int BodyCap = DefaultBodyCap;

    /// <summary>The most parts in all: the host's safety cap.</summary>
    public int PartCap = DefaultPartCap;

    /// <summary>Constructs a player may own (wrecks and loose parts don't count; 0: no limit): the host's per-player cap.</summary>
    public int PerPlayerCap = ConstructPlace.MaxPerPlayer;

    /// <summary>The host's caps: <paramref name="bodies"/> bodies (parts: 25 a body on average), <paramref name="perPlayer"/> constructs a player.</summary>
    public void SetCaps(int bodies, int perPlayer)
    {
        BodyCap = Math.Clamp(bodies, 1, MostBodies);
        PartCap = Math.Clamp(BodyCap * 25, 1000, MostParts);
        PerPlayerCap = Math.Max(0, perPlayer);
    }

    /// <summary>Joints in all (each construct: Construct.MaxJoints): scales with the body cap, only awake ones are simulated.</summary>
    public int JointCap => Math.Max(128, BodyCap * 4);

    /// <summary>Routed links and world links in all (each construct: Construct.MaxRoutes): scales with the body cap.</summary>
    public int WireCap => Math.Max(512, BodyCap * 8);

    /// <summary>Why the host's caps refuse one more body (or <paramref name="parts"/> more parts), or null.</summary>
    public string? CapRefusal(int parts = 1)
    {
        if (Bodies.Count >= BodyCap)
            return $"the world is full: the host's limit is {BodyCap} constructs and loose parts";
        if (PartTally + parts > PartCap)
            return $"the world is full: the host's limit is {PartCap} parts";
        return null;
    }

    /// <summary>Is there room for one more body (and <paramref name="parts"/> parts) under the host's caps?</summary>
    public bool HasRoom(int parts = 1) => Bodies.Count < BodyCap && PartTally + parts <= PartCap;

    public readonly List<Construct> Bodies = new(256);

    /// <summary>On a planetoid: where its plants give way to this world's anchored bases (PlanetClearings.cs).</summary>
    public readonly PlanetClearings FloraClear = new();

    /// <summary>Server: player ids that are crew bodies (Game.Crew.IsBody), whose seat at the controls isn't a person taking over.</summary>
    public bool[]? CrewBodies;

    /// <summary>Player <paramref name="who"/> is a crew member's body (its weight and landings don't push or wake the body it stands on).</summary>
    public bool IsCrewBody(byte who) => who != 255 && CrewBodies is { } cb && cb[who];

    /// <summary>The crews' word on a machine of a crewed NPC body (bot-brain.md phase 7: CrewGate); null: every machine works.</summary>
    public Func<Construct, int, bool>? CrewWorks;

    /// <summary>A person (not a crew body) is at <paramref name="c"/>'s controls.</summary>
    public bool HumanDriver(Construct c) => c.Driver != 255 && (CrewBodies == null || !CrewBodies[c.Driver]);

    public ConstructWorld() => RuntimeParts.Track(this); // (what its bodies and stores hold keeps a run-time part: RuntimeParts.cs)
    private readonly Dictionary<ushort, Construct> _byId = new(256);
    private ushort _nextId = 1;

    // Network queues (server): bodies whose parts changed, bodies gone, part health changes.
    public readonly HashSet<ushort> StructureDirty = new(256);
    public readonly List<ushort> Removed = new(256);
    public readonly ushort[] Resync = new ushort[64]; // client: the bodies the last body digest found wrong here (protocol 101), asked for again
    public int ResyncCount;
    public bool ResyncReady; // client: a digest's last chunk was read: the request goes (the game clears it)
    public uint DigestRound; // client: digests read (each body notes the last that listed it)
    public int PoseCursor; // server: where the next pose packet starts among the moving bodies (ConstructNet.WritePoses: each gets its turn)

    /// <summary>
    /// Client (cj01): the server tick the bodies are drawn at this frame (fractional, a steady delay behind the server: the
    /// game's interpolation clock less <see cref="ConstructNet.BodyExtraDelayTicks"/>). NaN: no clock (an offline world or a
    /// test), and bodies blend over one pose interval from when each pose arrived, as before.
    /// </summary>
    public double NetRenderTick = double.NaN;
    public readonly List<(ushort Body, ushort Part)> HealthDirty = new(256);

    /// <summary>Where the living players are this tick (the server fills it; proximity sensors read it).</summary>
    public readonly Vector3[] PlayerSpots = new Vector3[Game.MaxPlayers];
    public int PlayerSpotCount;

    /// <summary>
    /// Glass parts that broke since the game last sent them (server): where (the part's world bounds' centre and half
    /// size). The game sends each as a <see cref="CFireKind.Shatter"/> event and every PC bursts it into small shards.
    /// </summary>
    public readonly List<(Vector3 Centre, Vector3 Half)> Shattered = new(32);

    /// <summary>
    /// What the last <see cref="BlockPlayer"/> call found: the hardest push by a moving part (run-over damage), and who
    /// pushed. The speed is the construct's own: its contact point's velocity (the body's motion, linear and turning, and
    /// any joint's under it) along the contact normal towards the player. The player's own velocity plays no part, so
    /// running into a parked car is not an impact.
    /// </summary>
    public float LastHitSpeed, LastHitMass;
    public Vector3 LastHitVel, LastHitNormal;
    public Construct? LastHitBody;

    // ---- Weapons (milestone 3; ConstructWeapons.cs) ----------------------------------------------------------------

    /// <summary>Who the guns can hit besides parts and the map (the game sets it on the server; null: parts and the map only).</summary>
    public IConstructTargets? Targets;

    /// <summary>What the guns did this tick (shots, blasts, cook-offs): the server sends them, the host draws them. Cleared at the start of each step.</summary>
    public readonly CFireEvent[] Fires = new CFireEvent[256];
    public int FireCount;

    /// <summary>A game sends the events itself, then clears them (<see cref="Game"/>'s SandboxFireFlush), so what is added between ticks (a hand gun's round flying on) isn't lost to the next step.</summary>
    public bool FlushedFires;
    public int ShotsFired; // shots in all (the self-test)
    public int RoundsOut, RoundsOnParts; // rounds of the ray guns, and those that met a part (the crew check's hit rate: docs/sandbox/crew.md)
    public ushort LastShotBody; // the last round's gun's construct and where it ended (the self-test)
    public Vector3 LastShotEnd;

    /// <summary>Ammo and fire changes the network must carry (a box's rounds, a gun's load, a part catching fire or going out).</summary>
    public readonly List<(ushort Body, ushort Part)> AmmoDirty = new(256);

    /// <summary>Blasts waiting to go off (ammo boxes cooking off).</summary>
    public readonly CCookOff[] CookOffs = new CCookOff[32];
    public int CookOffCount;

    public void AddFire(in CFireEvent e)
    {
        if (e.Kind == CFireKind.Shot)
        {
            LastShotBody = e.Body;
            LastShotEnd = e.At;
        }
        if (FireCount < Fires.Length)
            Fires[FireCount++] = e;
        else
            Caps.Hit("gun events a tick", Fires.Length); // (shots, blasts and shatters the clients are told of; the shots still hit)
    }

    public void NoteAmmo(Construct c, int part)
    {
        var key = (c.Id, (ushort)part);
        var n = AmmoDirty.Count;
        if (n > 0 && AmmoDirty[n - 1] == key)
            return;
        if (n < 1024)
            AmmoDirty.Add(key);
    }

    /// <summary>Sets a flammable part alight (incendiary rounds, a neighbour burning): it burns for <see cref="ConstructWeapons.BurnSeconds"/>.</summary>
    public bool Ignite(Construct c, int part)
    {
        if (part < 0 || part >= c.PartCount || !CanBurn(c, part))
            return false;
        ref var p = ref c.Parts[part];
        if (p.Burn == 0)
            c.Burning++;
        p.Burn = (ushort)(ConstructWeapons.BurnSeconds * World.TickRate);
        NoteAmmo(c, part);
        return true;
    }

    /// <summary>A flammable part, or an open volume with something in it that burns (ConstructSeal.cs).</summary>
    public bool CanBurn(Construct c, int part) => c.Parts[part].D.Flammable || c.SealCount > 0 && ConstructSeal.Exposed(this, c, part) || c.CellCount > 0 && c.Parts[part].D.IsEnvelope && ConstructFluid.Held(c.Parts[part], c.Parts[part].D) == Fluid.Hydrogen;

    /// <summary>A part whose breaking may set something off (<see cref="CookOff"/>): an ammo box or store, or a tank that may hold fuel.</summary>
    internal static bool MayCookOff(ConstructPartDef d) =>
        d.Role is PartRole.AmmoBox or PartRole.FuelTank or PartRole.FluidTank || d.IsTankVolume || d.AmmoStore || d.Burns && !d.Warhead && d.OrdStats != null;

    private void CookOff(Construct c, int part, Vector3 at)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        float radius, damage;
        if (d.Role == PartRole.AmmoBox && p.Rounds > 0 && d.CookRadius > 0)
        {
            var fill = Math.Clamp(p.Rounds / (float)Math.Max(1, d.BoxRounds), 0, 1);
            radius = d.CookRadius * (0.5f + 0.5f * fill);
            damage = d.CookDamage * (0.4f + 0.6f * fill);
            p.Rounds = 0;
        }
        else if (d.AmmoStore && StoreOf(c, part) is { } am && am.Material == RecyclingTable.Current.IdOf(ConstructAmmo.Material) && am.Amount > 0)
        {
            // An Ammo Container holed to nothing: by what is in it.
            radius = MathF.Min(12f, 3.5f + 0.25f * MathF.Sqrt(am.Amount));
            damage = MathF.Min(1500f, 260f + 20f * MathF.Sqrt(am.Amount));
        }
        else if (d.IsEnvelope)
        {
            if (p.Burn == 0 || ConstructFluid.Held(p, d) != Fluid.Hydrogen)
                return;
            ConstructCargo.Settings(p, d, out var box, out _);
            ConstructLift.Blast(p, d, box.X * box.Y * box.Z, out radius, out damage);
        }
        else
        {
            // A tank with fuel in it (a fuel tank, drum or tanker barrel, a Fluid Tank, a Tank Volume, a designed weapon's motor), burning or
            // not, goes up with what it held: Constructs/FuelBlasts.json (ConstructFuelBlasts.cs).
            if (FuelBlast(c, part, at))
                Events.Add($"construct {c.Id}: the {d.Name} goes up");
            return;
        }
        if (CookOffCount < CookOffs.Length)
            CookOffs[CookOffCount++] = new CCookOff { At = at, Radius = radius, Damage = damage, Ticks = (int)(ConstructWeapons.CookOffDelay * World.TickRate), Body = c.Id };
        Events.Add($"construct {c.Id}: the {d.Name} cooks off");
    }

    /// <summary>
    /// An explosive part (a bomb: "explosive" in its file, a designed bomb or missile) broke: if it has a warhead it goes off where it is, its fuse
    /// or not (docs/sandbox/CONSTRUCTS.md, "Cook-offs of ordnance"), so it can set off the next one. No warhead (a penetrator alone, a spent stage): it only breaks.
    /// </summary>
    private void Arm(Construct c, int part, PropBreakable bomb)
    {
        var d = c.Parts[part].D;
        if (!d.Warhead)
            return;
        var at = ConstructRender.PartCentre(c, part);
        var ticks = d.OrdStats != null ? (int)(ConstructWeapons.CookOffDelay * World.TickRate) : Math.Max(1, (int)MathF.Round(bomb.ExplodeFuse * World.TickRate));
        SetOff(d, bomb, at, c, ticks + (part & 3)); // (a few ticks apart: a rack's chain goes off in a ripple, not all in one tick)
        Events.Add($"construct {c.Id}: the {d.Name} is armed");
    }

    /// <summary>
    /// Server: ordnance <paramref name="d"/> goes off at <paramref name="at"/> in <paramref name="ticks"/>: a landed shell of its own charges, so a
    /// cook-off is the weapon's own blast (its yield, its sub-payloads, a massive one's shock front, its look), walked and queued with every other
    /// blast (<see cref="StepShells"/>: a few a tick within the parts budget, so a full rack's chain spreads over ticks). It rides <paramref name="on"/>
    /// until then. With the shell pool full it waits in <see cref="CookOffs"/> as before.
    /// </summary>
    internal void SetOff(ConstructPartDef d, PropBreakable bomb, Vector3 at, Construct? on, int ticks)
    {
        var s = new CShell
        {
            Kind = ShellKind.Bomb, By = on?.Owner ?? 255, Gun = on?.Id ?? 0, GunPart = ushort.MaxValue, Pos = at, Prev = at, Tested = at,
            Landed = true, Delay = Math.Max(1, ticks), Size = d.BoundsMax - d.BoundsMin,
            Blast = bomb.ExplodeRadius, Damage = bomb.ExplodeDamage, Crater = bomb.ExplodeCrater,
        };
        if (d.OrdStats is { Flight.Charges.Count: > 0 } st)
        {
            var ch = st.Flight.Charges[0];
            s.Design = d;
            s.Flags = ShellFlags.Designed;
            (s.Blast, s.Damage, s.Crater) = (ch.Blast, ch.Damage, ch.Crater);
            s.Mass = d.Mass;
        }
        if (on != null && IsLive(on))
        {
            s.Stuck = on.Id;
            s.StuckAt = on.ToLocal(at);
        }
        if (AddShell(s) != 0)
        {
            ShellBlastsWaiting++;
            CookOffsSet++;
            return;
        }
        if (CookOffCount < CookOffs.Length)
            CookOffs[CookOffCount++] = new CCookOff { At = at, Radius = bomb.ExplodeRadius, Damage = bomb.ExplodeDamage, Ticks = Math.Max(1, ticks), Body = on?.Id ?? 0, Bomb = bomb, Look = d.OrdStats?.Look ?? MegaBlasts.Plain };
        else
            Caps.Hit("cook-offs waiting", CookOffs.Length);
    }

    /// <summary>
    /// A rack broke while ordnance with a warhead on it had already taken damage (a cook-off chain's blasts on it): everything with a warhead it holds
    /// goes off with it (sympathetic detonation, a few ticks apart) rather than fall as a heap of loose bombs: a rack's stations sit closer than its
    /// bombs' fins, so a heap of them overlaps, and a hundred overlapping bodies cost the physics up to 100 ms a tick (--bench-cookoff). A rack shot
    /// off with nothing on it hurt drops what it holds as before. One structure rebuild. False: nothing went with it.
    /// </summary>
    private bool RackGoes(Construct c, int rack)
    {
        var n = c.PartCount;
        if (_rackDoomed.Length < n)
            _rackDoomed = new bool[Math.Max(n, 256)]; // (once per size)
        Array.Clear(_rackDoomed, 0, n);
        var any = false;
        for (var e = c.FirstLink(rack); e >= 0 && !any; e = c.NextLink(e))
        {
            ref var op = ref c.Parts[c.OtherEnd(e)];
            any = !op.Broken && op.D.Warhead && op.D.Explosive != null && op.Health < op.D.Health;
        }
        if (!any)
            return false;
        for (var e = c.FirstLink(rack); e >= 0; e = c.NextLink(e))
        {
            var o = c.OtherEnd(e);
            ref var op = ref c.Parts[o];
            if (_rackDoomed[o] || op.Broken || !op.D.Warhead || op.D.Explosive is not { } bomb)
                continue;
            Arm(c, o, bomb);
            _rackDoomed[o] = true;
        }
        _rackDoomed[rack] = true;
        Events.Add($"construct {c.Id}: {c.Parts[rack].D.Name} blown apart with what it held");
        Disable(c);
        RemoveParts(c, new ReadOnlySpan<bool>(_rackDoomed, 0, n));
        return true;
    }

    private bool[] _rackDoomed = [];

    /// <summary>While a blast walks a body (<see cref="WalkBlast"/>): the warheads its damage set off, taken out together by <see cref="WarheadsGone"/>.</summary>
    private Construct? _warheadsOf;
    private readonly HashSet<int> _warheadIds = new(256);
    private bool[] _warheadsGone = [];

    /// <summary>A blast's walk starts on a body: the warheads it sets off there are noted, not taken out one by one.</summary>
    private void WarheadsBegin(Construct c)
    {
        _warheadsOf = c;
        _warheadIds.Clear();
    }

    /// <summary>...and leaves it: those it set off go, in one structure rebuild (a rack of 240 bombs: about 1 ms, where one by one took 5 to 16).</summary>
    private void WarheadsGone()
    {
        var c = _warheadsOf;
        _warheadsOf = null;
        if (c == null || _warheadIds.Count == 0 || !IsLive(c))
            return;
        var n = c.PartCount;
        if (_warheadsGone.Length < n)
            _warheadsGone = new bool[Math.Max(n, 256)]; // (once per size)
        var any = false;
        for (var i = 0; i < n; i++)
            any |= _warheadsGone[i] = c.Parts[i].Broken && c.Parts[i].D.Warhead && _warheadIds.Contains(Ident(c, i));
        _warheadIds.Clear();
        if (!any)
            return;
        Disable(c);
        RemoveParts(c, new ReadOnlySpan<bool>(_warheadsGone, 0, n));
    }

    /// <summary>Ordnance set off by damage (the bench and the perf window).</summary>
    public int CookOffsSet;

    /// <summary>A line per notable event (a part broke, a piece fell off): the game shows some, the self-test reads them.</summary>
    public readonly List<string> Events = new(32);

    public int TotalJoints
    {
        get
        {
            var n = 0;
            foreach (var c in Bodies)
                n += c.JointCount;
            return n;
        }
    }

    public int TotalWires
    {
        get
        {
            var n = 0;
            foreach (var c in Bodies)
                n += c.WireCount;
            return n;
        }
    }

    /// <summary>Routed links in all (the world's cap is the old wire cap).</summary>
    public int TotalRoutes
    {
        get
        {
            var n = 0;
            foreach (var c in Bodies)
                n += c.RouteCount;
            return n;
        }
    }

    public int TotalParts
    {
        get
        {
            var n = 0;
            foreach (var c in Bodies)
                n += c.PartCount;
            return n;
        }
    }

    // The parts in all for the safety cap: counted once a step (and on a body going), counted up as parts are added
    // (parts taken off lower it only at the next count: the cap errs on the safe side), so adding a part stays O(1).
    private int _partTally = -1;

    /// <summary>The parts in all as the safety cap counts them (exact after each step; see <see cref="TotalParts"/>).</summary>
    public int PartTally
    {
        get
        {
            if (_partTally < 0)
                _partTally = TotalParts;
            return _partTally;
        }
    }

    public Construct? Get(ushort id) => _byId.GetValueOrDefault(id);

    /// <summary>Server: where a player's hands are (the game sets it; null for a bare world): a held hose's receiver follows them.</summary>
    public Func<byte, Vector3?>? Hands;

    /// <summary>
    /// Server: may an Assembler of this owner build this part? (the game sets it: a story faction's technology is built only for
    /// those it has taught, GameStoryTech.cs; null, or creative, builds everything.)
    /// </summary>
    public Func<byte, ConstructPartDef, bool>? Taught;

    /// <summary>A big body's last Full, on the server and every client alike: what the next patch starts from (ConstructPatch.cs).</summary>
    public readonly Dictionary<ushort, byte[]> PatchBase = new();
    public int PatchesRead, PatchMisses; // client (the self-test)

    public void Clear()
    {
        LiftClear(); // (the lifters' states go with the bodies: ConstructLifters.cs)
        GantryJobCount = 0; // (and the Shell Gantries' swaps: ConstructGantry.cs)
        GantryLockCount = 0; // (and their clamps: a stale held one would hold a shell of the next world)
        PodJobCount = 0; // (and the shell pods' folds: ConstructShellPod.cs)
        PodReleaseCount = 0;
        HoleCount = 0; // (and the drill holes and fired charges: ConstructBlastCharges.cs)
        ChargesFired.Clear();
        PodAuthority = false; // (the pods' first tick in the next world gives any untagged docked shell its tag)
        Designs.Clear(); // (a world's shared panel designs go with it: PanelDesigns.cs)
        ClearShipDesigns(); // (the ship designs' list too: DesignParts.cs)
        ClearBaked(); // (and its baked designs' list; the shared table keeps them by hash: BakedParts.cs)
        OvenServed.Clear(); // (and which rule kits its ovens take: the next world's bodies reuse the ids, BakeKits.OvenServes)
        OvenServeTold.Clear();
        DrillBores.Clear(); // (the drill kit's bores in the cone: the next world's bodies reuse the ids, ConstructDrillRig)
        DrillPieces.Clear();
        PlannerOn.Clear(); // (the Works Planner's caches: WorksPlanner)
        PitPlans.Clear(); // (the world's pit plans go with it: PitPlans.cs)
        CoreLogs.Clear(); // (and its core logs: CoreLogs.cs)
        PlannerKitStations.Clear();
        PlannerKitWork.Clear();
        OvenSplit.Clear(); // (and which ovens build their kits split: ConstructBakeOven.PrintFor)
        OvenSplitTold.Clear();
        OvenSplitLook = int.MinValue;
        DesignStamp++;
        foreach (var c in Bodies)
            Removed.Add(c.Id);
        PatchBase.Clear();
        Bodies.Clear();
        _partTally = -1;
        GridStale();
        _byId.Clear();
        StructureDirty.Clear();
        HealthDirty.Clear();
        ExtrudeDirty.Clear();
        AnalogDirty.Clear();
        ReadingDirty.Clear();
        ClearLinks();
        ClearWorldLinks();
        ClearConnectors();
        ClearNoCollides();
        ClearShells();
        ClearFeedBurns();
        AmmoDirty.Clear();
        PaintDirty.Clear();
        FinishDirty.Clear();
        Shattered.Clear();
        FireCount = 0;
        CookOffCount = 0;
        Fresh.Clear();
        FreshOverflow = false;
        ClearStores();
    }

    /// <summary>
    /// Bodies made since the physics last stepped, up to <see cref="FreshCap"/> (past it <see cref="FreshOverflow"/>: the step
    /// looks at every body). The server's step empties it (ConstructRide.SpawnIntoMotion); a client's only ever reaches the cap.
    /// </summary>
    public readonly List<Construct> Fresh = new(FreshCap);

    public const int FreshCap = 256;
    public bool FreshOverflow;

    /// <summary>A new empty body at a pose (null when the host's cap is reached or no id is free). Add parts, then it rebuilds on the next tick.</summary>
    public Construct? Create(Vector3 pos, Quaternion rot, ushort id = 0)
    {
        if (Bodies.Count >= BodyCap || Bodies.Count >= ushort.MaxValue - 1)
            return null;
        if (id == 0)
            id = FreeId();
        else if (_byId.ContainsKey(id))
            return null;
        var c = new Construct { Id = id, Pos = pos, Rot = rot, PrevPos = pos, PrevRot = rot, NetPos = pos, NetFromPos = pos, NetRot = rot, NetFromRot = rot, StorePool = Stores };
        Bodies.Add(c);
        _byId[id] = c;
        c.Fresh = true; // (into the motion of the frame it is made in, before the physics next steps: ConstructRideSpawn.cs)
        if (Fresh.Count < FreshCap)
            Fresh.Add(c);
        else
            FreshOverflow = true;
        StructureDirty.Add(id);
        GridAdded(c);
        _blasting?.Add(c); // (a piece split off by a blast going off: it is in the blast too)
        return c;
    }

    /// <summary>
    /// Takes a body out of the world. Server: pieces riding its conveyors drop as loose bodies where they are
    /// (ConstructConveyor.cs), unless <paramref name="keepRiders"/> (it goes elsewhere whole: travel, where they went with its
    /// copy). A client's removals are the server's word and clear its riders first (ConstructNet.cs).
    /// </summary>
    /// <param name="quiet">a body no peer ever heard of, gone in the tick it came (a world save's stand-in for a worn shell): no
    /// gone message, no building sound, no story note.</param>
    /// <summary>A body about to go (either peer, render only: a pad's piece slides in from where it rested, Render/PadLanding.cs).</summary>
    public static Action<ConstructWorld, Construct>? BodyGone;

    public void Remove(Construct c, bool keepRiders = false, bool quiet = false, bool leaving = false)
    {
        BodyGone?.Invoke(this, c);
        if (PodAuthority && !leaving && (c.PodCount > 0 || c.Dirty)) // (leaving: packed and going on elsewhere, a travel's: its pods keep their shells)
            for (var i = 0; i < c.PartCount; i++)
                if (c.DefOf(i).ShellPod != null)
                    ConstructShellPod.Release(this, c, i); // (a body that goes lets its pods' shells out, unless a join copied them: ConstructShellPod.cs)
        if (c.ConveyedCount > 0)
        {
            if (!keepRiders)
                ConstructConveyor.DropAll(this, c);
            c.ConveyedCount = 0;
        }
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].Store != 0)
                FreeStore(ref c.Parts[i]); // (what a construct that goes holds goes with it; one being taken apart spills first)
        if (_byId.TryGetValue(c.Id, out var had) && ReferenceEquals(had, c) && _partTally >= 0)
            _partTally = Math.Max(0, _partTally - c.PartCount);
        if (!quiet)
            GoneRing[GoneTotal++ % GoneRing.Length] = new GoneBody(c.ToWorld(c.Com), c.Radius, c.PartCount);
        Bodies.Remove(c);
        GridStale();
        _byId.Remove(c.Id);
        PatchBase.Remove(c.Id);
        StructureDirty.Remove(c.Id);
        if (quiet)
            return;
        Removed.Add(c.Id);
        Note(CNoteKind.Gone, c.Id); // (the story: ConstructWorldNotes.cs)
    }

    /// <summary>Where a body that went was, for building sounds (GameSandboxBuildSounds.cs).</summary>
    public readonly record struct GoneBody(Vector3 At, float Radius, int Parts);

    /// <summary>The last bodies that went on this peer; <see cref="GoneTotal"/> counts them all.</summary>
    public readonly GoneBody[] GoneRing = new GoneBody[64];

    public int GoneTotal;

    /// <summary>Adds a part (no checks: the builder checks placements). Returns its index, or -1 when the caps are full.</summary>
    public int AddPart(Construct c, ConstructPartDef def, Vector3 pos, byte rot, byte seg = 0)
    {
        if (c.PartCount >= Construct.MaxParts || PartTally >= PartCap)
            return -1;
        _partTally++;
        GridGrew(c);
        c.ReserveParts(c.PartCount + 1);
        var i = c.PartCount++;
        c.Parts[i] = new CPart { Def = def.Id, Pos = Quantise(pos), Rot = rot, Seg = seg, Health = def.Health, Setting = def.DefaultSetting, Tag = NextTag(), Rounds = (ushort)Math.Min(def.BoxRounds, ushort.MaxValue) };
        ConstructConfig.Init(ref c.Parts[i], def);
        AllocStore(ref c.Parts[i], def);
        if (!c.JournalAdd(i))
            c.Dirty = true; // (plain structure on a big body goes by the journal: ConstructRebuild.cs)
        c.Wake();
        StructureDirty.Add(c.Id);
        if (def.Role == PartRole.FuelTank && c.PartCount > 1)
            c.AddFuel(def.FuelCapacity);
        if (def.Role == PartRole.Battery && c.PartCount > 1)
            c.Charge += def.BatteryCapacity; // (a new battery comes charged)
        if (def.IsNamedRuntime && BakedParts.IsName(def.Name))
            BakedParts.NoteInUse(this, def); // (a baked part from a blueprint or a hand: its design goes to everyone before the body)
        else if (def.IsNamedRuntime && DesignParts.IsName(def.Name))
            DesignParts.NoteInUse(this, def); // (a ship design's element: its design goes to everyone before the body)
        return i;
    }

    /// <summary>Positions sit on a 1 cm grid, so what the server builds and what the wire carries are the same numbers.</summary>
    private uint _lootSeed = (uint)Environment.TickCount | 1;

    /// <summary>A different seed for each spawn's loot. Set it to repeat a run's rolls.</summary>
    public uint NextLootSeed(uint? set = null)
    {
        _lootSeed = (set ?? _lootSeed) * 2654435761u + 12345u | 1;
        return _lootSeed;
    }

    public static Vector3 Quantise(Vector3 v) => new(MathF.Round(v.X * 100) / 100, MathF.Round(v.Y * 100) / 100, MathF.Round(v.Z * 100) / 100);

    private readonly int[] _partHits = new int[Construct.MaxParts]; // (one query at a time: what the part tree hands back)

    public bool AddLink(Construct c, int a, int sa, int b, int sb)
    {
        if (c.LinkCount >= Construct.MaxLinks)
            return false;
        c.ReserveLinks(c.LinkCount + 1);
        c.Links[c.LinkCount++] = new CLink { A = (ushort)a, B = (ushort)b, SA = (byte)sa, SB = (byte)sb };
        c.LinkAdded(c.LinkCount - 1);
        if (!c.JournalLink(a, b))
            c.Dirty = true;
        return true;
    }

    /// <summary>A joint on a joint part (a hinge, or a moving joint): the parts of a new segment turn (or slide) on it (returns the new segment, or 0 when full).</summary>
    public byte AddJoint(Construct c, int hinge)
    {
        ref var h = ref c.Parts[hinge];
        var d = h.D;
        if (d.JointType == JointType.Flex && d.Role == PartRole.Joint)
            return AddFlexJoint(c, hinge);
        if (c.JointCount >= Construct.MaxJoints || TotalJoints >= JointCap)
            return 0;
        c.ReserveJoints(c.JointCount + 1);
        c.Joints[c.JointCount] = new CJoint
        {
            Hinge = (ushort)hinge,
            ParentSeg = h.Seg,
            Pivot = h.Pos + Rot24.Apply(h.Rot, d.JointPivot),
            Axis = ConstructParts.DirVector(Rot24.ApplyDir(h.Rot, d.JointAxis)),
            Min = d.JointMin,
            Max = d.JointMax,
            Type = d.JointType,
            Speed = d.MotorSpeed,
            Strength = d.MotorStrength,
        };
        c.JointCount++;
        return (byte)c.JointCount;
    }

    /// <summary>
    /// A wire from part <paramref name="from"/>'s output into part <paramref name="to"/> (call <see cref="ConstructBuild.CanWire"/>
    /// first): since the routed links, a data link routed straight between the two (the logic's wires are rebuilt from the
    /// data links). False when full. <paramref name="rebuild"/> false: the caller rebuilds once after a batch (a blueprint's wires).
    /// </summary>
    public bool AddWire(Construct c, int from, int to, bool rebuild = true)
    {
        if (c.RouteCount >= Construct.MaxRoutes || TotalRoutes >= WireCap)
            return false;
        if (ConstructRoutes.Add(this, c, RouteType.Data, from, 255, CRoute.NoParent, 0, default, default, to, WirePort(c, from, to)) < 0)
            return false;
        if (rebuild)
            c.Rebuild(); // (the wire is there at once, as it always was)
        return true;
    }

    /// <summary>The input port a wire goes into: a drive link into the drive port, else the part itself (255).</summary>
    public static byte WirePort(Construct c, int from, int to) =>
        ConstructModules.IsBus(c.DefOf(from), 255) ? ConstructRoutes.DataPortByte(ConstructModules.BusPort(c.DefOf(to))) : (byte)255;

    /// <summary>Cuts every data link (wire) into or out of part <paramref name="part"/>. Returns how many went.</summary>
    public int RemoveWires(Construct c, int part)
    {
        var cut = ConstructRoutes.RemoveAt(this, c, part, RouteType.Data);
        if (cut > 0)
            c.Rebuild();
        return cut;
    }

    /// <summary>
    /// Takes part <paramref name="index"/> out of <paramref name="c"/> (broken off, or removed with a tool) and splits off
    /// every piece no longer joined to the root as a wreck of its own. Returns the removed part's type.
    /// </summary>
    public ConstructPartDef RemovePart(Construct c, int index)
    {
        if (c.DefOf(index).IsReceiverGun && c.Dirty)
            c.Rebuild(); // (the merges as they stand)
        if (c.DefOf(index).IsReceiverGun && c.MergeOf[index] != 0)
            index = ConstructMerge.Settle(this, c, index, index); // (a merged receiver's cell: the rest re-merge, its centre parts move or pop off)
        var def = c.DefOf(index);
        if (def.ShellPod != null)
            ConstructShellPod.Release(this, c, index); // (a shell pod that goes stands its shell first)
        if (c.Parts[index].Store != 0)
            Spill(c, index); // (a container that goes spills what it holds: physical storage)
        c.FuseNoteRemoval(index); // (a fused part: does its unit still hold together without it? ConstructFuse.cs)
        var keepDriver = c.Driver;
        // Every part, by component: what still reaches the root (or part 0 when the root is the one going) stays.
        using var scratch = Scratch.Begin();
        Span<int> comp = scratch.Take<int>(c.PartCount);
        var plain = c.PlainRemoval(index); // (plain structure on a big body: by the journal, ConstructRebuild.cs)
        if (plain && index != c.Root && c.Root < c.PartCount && c.StructureMeetsRound(index))
        {
            // Its neighbours meet round it a few parts away: nothing is cut off, no flood over the whole body.
            comp.Clear();
            comp[index] = -2;
            c.JournalRemove(index);
            c.DirtyPlain();
            Compact(c, comp, 0);
            c.Wake();
            StructureDirty.Add(c.Id);
            return def;
        }
        for (var i = 0; i < c.PartCount; i++)
            comp[i] = -1;
        comp[index] = -2;
        var root = c.Root == index || c.Root >= c.PartCount ? -1 : c.Root;
        if (root < 0)
        {
            // The root is going: the new root is picked from what's left (a seat, a foundation, the first part).
            for (var i = 0; i < c.PartCount && root < 0; i++)
                if (i != index && c.Parts[i].D.Role is PartRole.Seat or PartRole.Foundation)
                    root = i;
            for (var i = 0; i < c.PartCount && root < 0; i++)
                if (i != index)
                    root = i;
        }
        var comps = 0;
        if (root >= 0)
            Flood(c, root, comps++, comp);
        for (var i = 0; i < c.PartCount; i++)
            if (comp[i] == -1)
                Flood(c, i, comps++, comp);
        if (plain && comps > 1)
            for (var i = 0; i < c.PartCount && plain; i++)
                if (comp[i] > 0 && !c.IsPlainPart(i))
                    plain = false; // (a piece that falls away with a special part in it: the systems change)
        if (plain)
        {
            // Nothing cut off, or only plain pieces (they become wrecks of their own): still by the journal.
            c.JournalRemove(index);
            for (var i = 0; i < c.PartCount; i++)
                if (comp[i] > 0)
                    c.JournalRemove(i, quiet: true);
            c.DirtyPlain();
        }
        else
            c.Dirty = true;
        // Pieces cut off become wrecks (a body each), in part order, so every run splits the same way.
        for (var k = 1; k < comps; k++)
            SplitOff(c, comp, k);
        // What's left: compact the arrays (parts of the removed part and the split pieces go).
        Compact(c, comp, 0);
        c.Wake();
        StructureDirty.Add(c.Id);
        if (c.PartCount == 0)
            Remove(c);
        else if (keepDriver != 255 && c.Driver == 255)
            Events.Add($"driver {keepDriver} thrown out");
        return def;
    }

    private static void Flood(Construct c, int start, int id, Span<int> comp)
    {
        using var scratch = Scratch.Begin();
        Span<ushort> queue = scratch.Take<ushort>(c.PartCount);
        int head = 0, tail = 0;
        comp[start] = id;
        queue[tail++] = (ushort)start;
        while (head < tail)
        {
            int at = queue[head++];
            for (var e = c.FirstLink(at); e >= 0; e = c.NextLink(e))
            {
                var other = c.OtherEnd(e);
                if (comp[other] != -1)
                    continue;
                comp[other] = id;
                queue[tail++] = (ushort)other;
            }
            for (var j = 0; j < c.JointCount; j++)
            {
                // A freeform weld joins its anchor and its welded-on part (no socket link: board item fw01).
                ref var jt = ref c.Joints[j];
                if (!jt.Freeform || jt.Cut)
                    continue;
                var other = jt.Hinge == at ? jt.Child : jt.Child == at ? jt.Hinge : -1;
                if (other < 0 || other >= c.PartCount || comp[other] != -1)
                    continue;
                comp[other] = id;
                queue[tail++] = (ushort)other;
            }
        }
    }

    /// <summary>Component <paramref name="k"/> of <paramref name="c"/> becomes a body of its own, moving as that part of the body moved.</summary>
    private Construct? SplitOff(Construct c, Span<int> comp, int k, bool live = false)
    {
        // Its frame: the segment none of its joints hang it from (its own hinge isn't in the piece), so its parts keep their turns.
        var baseSeg = -1;
        for (var i = 0; i < c.PartCount && baseSeg < 0; i++)
        {
            if (comp[i] != k)
                continue;
            baseSeg = BaseSeg(c, comp, k, c.Parts[i].Seg);
        }
        c.WorldFrame(baseSeg, out var q, out var t);
        if (_scrapCutOff && ScrapPiece(c, comp, k))
            return null; // (a few small parts left hanging off a capital-sized body when one was shot away: scrap drawn only, ConstructBreakUp.cs)
        var wreck = MegaDebrisLeft == 0 ? null : Create(t, q); // (a massive blast past its debris: the piece is gone, ConstructMegaBlast.cs)
        if (wreck != null)
            SubBlueprints.CopyTable(c, wreck); // (its parts keep their sub-blueprint uses)
        if (wreck != null && MegaDebrisLeft > 0)
            MegaDebrisLeft--;
        if (wreck == null)
        {
            for (var i = 0; i < c.PartCount; i++)
                if (comp[i] == k && c.Parts[i].Store != 0)
                    FreeStore(ref c.Parts[i]);
            return null; // the caps are full: the piece is simply lost
        }
        // Copy the parts; segments other than the base keep their joints (when their hinge came along).
        using var scratch = Scratch.Begin();
        Span<int> map = scratch.Take<int>(c.PartCount);
        Span<int> segMap = stackalloc int[Construct.MaxJoints + 1];
        for (var s = 0; s <= Construct.MaxJoints; s++)
            segMap[s] = -1;
        segMap[baseSeg] = 0;
        for (var j = 0; j < c.JointCount; j++)
            if (comp[c.Joints[j].Hinge] == k && wreck.JointCount < Construct.MaxJoints && !(c.Joints[j].Freeform && (c.Joints[j].Cut || comp[c.Joints[j].Child] != k)))
            {
                wreck.ReserveJoints(wreck.JointCount + 1);
                wreck.Joints[wreck.JointCount] = c.Joints[j];
                segMap[j + 1] = ++wreck.JointCount;
            }
        for (var i = 0; i < c.PartCount; i++)
        {
            map[i] = -1;
            if (comp[i] != k)
                continue;
            var seg = segMap[c.Parts[i].Seg];
            if (seg < 0)
                seg = 0;
            map[i] = wreck.PartCount;
            wreck.ReserveParts(wreck.PartCount + 1);
            wreck.Parts[wreck.PartCount++] = c.Parts[i] with { Seg = (byte)seg };
        }
        for (var j = 0; j < wreck.JointCount; j++)
        {
            ref var jt = ref wreck.Joints[j];
            jt.Hinge = (ushort)map[jt.Hinge];
            if (jt.Freeform)
                jt.Child = (ushort)map[jt.Child];
            jt.ParentSeg = (byte)Math.Max(0, segMap[jt.ParentSeg]);
        }
        for (var l = 0; l < c.LinkCount; l++)
        {
            ref var link = ref c.Links[l];
            if (map[link.A] >= 0 && map[link.B] >= 0)
                AddLink(wreck, map[link.A], link.SA, map[link.B], link.SB);
        }
        ConstructRoutes.Remap(c, map[..c.PartCount], wreck); // (the routed links wholly on the piece go with it; the logic's wires follow from them)
        ConstructTracks.Remap(c, map[..c.PartCount], wreck); // (and the tracks)
        for (var i = 0; i < wreck.PartCount; i++)
            wreck.Parts[i].SitterPlus1 = 0; // (a seat that falls away throws its sitter out)
        wreck.Wreck = !live;
        wreck.Owner = c.Owner;
        wreck.Damaged = !live;
        wreck.Rebuild();
        // Moving as that bit of the old body moved.
        wreck.Vel = c.PointVel(wreck.WorldCom);
        wreck.AngVel = c.AngVel;
        ReentryHeat.Inherit(c, wreck); // (hot and worn as it was)
        if (live)
            ConstructBoost.ShareFuel(c, wreck, comp, k); // (a stage comes away working, with what its tanks hold)
        else
            wreck.Empty();
        Events.Add($"construct {c.Id}: a piece of {wreck.PartCount} part(s) fell away as wreck {wreck.Id}");
        Note(CNoteKind.Piece, wreck.Id, other: c.Id); // (the story: its construct's remains)
        return wreck;
    }

    /// <summary>A piece's frame: up from segment <paramref name="s"/> while the joint (or freeform weld) it hangs on came along with piece <paramref name="k"/>.</summary>
    private static int BaseSeg(Construct c, Span<int> comp, int k, int s)
    {
        for (var guard = 0; s > 0 && s <= c.JointCount && guard <= Construct.MaxJoints; guard++)
        {
            ref var jt = ref c.Joints[s - 1];
            if (comp[jt.Hinge] != k || jt.Freeform && (jt.Cut || jt.Child >= c.PartCount || comp[jt.Child] != k))
                break;
            s = jt.ParentSeg;
        }
        return s;
    }

    /// <summary>Keeps only the parts of component <paramref name="keep"/>, renumbering links, joints, the seat and the root.</summary>
    private static void Compact(Construct c, Span<int> comp, int keep)
    {
        // What stays may hang beyond a freeform weld that went (its anchor or the root came off that side): the body then
        // takes that segment's frame where it is, so its parts don't jump (board item fw01). Plain joints keep milestone 1's way.
        var rebase = false;
        var rebaseQ = Quaternion.Identity;
        var rebaseT = Vector3.Zero;
        for (var i = 0; i < c.PartCount; i++)
            if (comp[i] == keep)
            {
                var bs = BaseSeg(c, comp, keep, c.Parts[i].Seg);
                if (bs != 0 && c.FrameOf(bs) != 0)
                {
                    rebase = true;
                    c.WorldFrame(bs, out rebaseQ, out rebaseT);
                }
                break;
            }
        using var scratch = Scratch.Begin();
        Span<int> map = scratch.Take<int>(c.PartCount);
        var n = 0;
        for (var i = 0; i < c.PartCount; i++)
            map[i] = comp[i] == keep ? n++ : -1;
        for (int i = 0, to = 0; i < c.PartCount;)
        {
            // Each run of kept parts moves down at once (a big hull losing one part moves the rest in one copy, not part by part).
            if (map[i] < 0)
            {
                i++;
                continue;
            }
            var from = i;
            while (i < c.PartCount && map[i] >= 0)
                i++;
            if (to != from)
                Array.Copy(c.Parts, from, c.Parts, to, i - from);
            to += i - from;
        }
        var oldCount = c.PartCount;
        c.PartCount = n;
        var ln = 0;
        for (var l = 0; l < c.LinkCount; l++)
        {
            var link = c.Links[l];
            if (link.A >= oldCount || link.B >= oldCount || map[link.A] < 0 || map[link.B] < 0)
                continue;
            link.A = (ushort)map[link.A];
            link.B = (ushort)map[link.B];
            c.Links[ln++] = link;
        }
        c.LinkCount = ln;
        c.LinksChanged();
        if (c.JournalOpen)
            c.JournalCompact(map[..oldCount], oldCount); // (a plain removal: the journal maps the tree, not a new one)
        else
            c.TreeStale();
        ConstructRoutes.Remap(c, map[..oldCount], c); // (routed links: renumbered, or gone with an end; the wires are rebuilt from them)
        ConstructTracks.Remap(c, map[..oldCount], c); // (tracks: renumbered, each wheel that went out of its loop)
        var legs = 0;
        for (var k = 0; k < c.LegCount; k++)
        {
            // (walker legs: renumbered, so the next BuildLegs gives each its own foot back; a gone leg goes from the list)
            var was = c.Legs[k].Part;
            if (was >= oldCount || map[was] < 0)
                continue;
            c.Legs[legs] = c.Legs[k];
            c.Legs[legs++].Part = (ushort)map[was];
        }
        if (legs != c.LegCount)
        {
            c.LegCount = legs;
            c.WalkLive = -1;
            c.WalkStepping = false;
        }
        // Joints whose hinge is gone: their segment's parts went with their own piece (or are gone too).
        Span<int> segMap = stackalloc int[Construct.MaxJoints + 1];
        segMap[0] = 0;
        var jn = 0;
        for (var j = 0; j < c.JointCount; j++)
        {
            var jt = c.Joints[j];
            if (jt.Freeform && !jt.Cut && (jt.Child >= oldCount || map[jt.Child] < 0))
            {
                // Its welded-on part went: another part still on that segment holds the weld (else it goes).
                for (var i = 0; i < oldCount; i++)
                    if (map[i] >= 0 && c.Parts[map[i]].Seg == j + 1)
                    {
                        jt.Child = (ushort)i;
                        break;
                    }
            }
            if (jt.Freeform && jt.Cut)
                for (var i = 0; i < oldCount && jt.Cut; i++)
                    if (map[i] >= 0 && c.Parts[map[i]].Seg == j + 1 && map[jt.Hinge] >= 0)
                        jt.Cut = false; // (still joined another way: the weld stays)
            if (map[jt.Hinge] < 0 || jt.Freeform && (jt.Cut || jt.Child >= oldCount || map[jt.Child] < 0))
            {
                segMap[j + 1] = 0;
                continue;
            }
            jt.Hinge = (ushort)map[jt.Hinge];
            if (jt.Freeform)
                jt.Child = (ushort)map[jt.Child];
            jt.ParentSeg = (byte)segMap[jt.ParentSeg];
            c.Joints[jn] = jt;
            segMap[j + 1] = ++jn;
        }
        c.JointCount = jn;
        for (var i = 0; i < c.PartCount; i++)
            c.Parts[i].Seg = (byte)segMap[c.Parts[i].Seg];
        if (rebase)
        {
            c.Pos = c.PrevPos = c.NetPos = c.NetFromPos = rebaseT;
            c.Rot = c.PrevRot = c.NetRot = c.NetFromRot = rebaseQ;
            c.NetHistReset(); // (the body frame moved: the poses heard are of the old one)
        }
        if (c.DriverSeat >= 0)
        {
            c.DriverSeat = c.DriverSeat < oldCount ? map[c.DriverSeat] : -1;
            if (c.DriverSeat < 0)
                c.Driver = 255;
        }
    }

    // ---- Damage (decision 6: every part on its own) ------------------------------------------------------------

    /// <summary>
    /// Damage to one part: its armour takes a flat amount off first. At zero health it breaks off (and anything cut off
    /// from the root falls away as a wreck) or, for engines, tanks and seats, stops working. Returns true if it broke.
    /// </summary>
    public bool DamagePart(Construct c, int part, float damage, out float dealt, bool raw = false)
    {
        dealt = 0;
        if (part < 0 || part >= c.PartCount)
            return false;
        ref var p = ref c.Parts[part];
        var d = p.D;
        dealt = raw ? MathF.Max(0, damage) : MathF.Max(0, damage - ConstructWorks.ArmourOf(c, part)); // (raw: burning, which armour doesn't stop; an engine train's Armour Collars)
        if (dealt > 0 && DamageBy != 255 && DamageBy != c.Owner)
            c.LastHitBy = DamageBy; // (a crew's captain reads it: a deed against its faction, Source/Crew/CrewWorld.cs)
        if (dealt > 0 && DamageBody != 0 && DamageBody != c.Id)
            c.LastHitBody = DamageBody;
        if (dealt > 0)
            c.CruiseHit = true; // (off its cruise rail, and kept off a while: ConstructCruise.cs)
        if (dealt <= 0 || p.Broken && !p.BrokeDown) // (a broken-down thruster can still be shot to pieces)
            return false;
        var taken = d.IsEnvelope && !raw ? dealt * ConstructLift.Holed(this, c, part, dealt) : dealt; // (a round goes through a cell's skin)
        if (d.Rotor != null && !raw)
        {
            // Its blades are hit, each with its own health; the hub only when a ray says so (ConstructRotor.cs).
            taken = dealt * ConstructRotor.Hit(this, c, part, dealt, _rayRotor == (c.Id, part) ? _rayBlade : -2);
            _rayRotor = (0, -1);
        }
        if (ConstructBreakUp.BreaksUp(c))
            ConstructBreakUp.Hit(this, c, part, taken, DamageAt); // (a big body: where it was hurt weakens its structure there, ConstructBreakUp.cs)
        ConstructEngine.HealthChanging(c, part, p.Health - taken); // (a modular engine's cylinder starting to misfire)
        p.Health -= taken;
        if (c.RoomAir != null)
            ShipRooms.Hit(c, part, taken); // (a room's shell holed: ShipRooms.cs)
        if (!raw || p.Health <= 0)
            c.Wake(); // (a fire's damage moves nothing until the part goes: a wreck burning for minutes still sleeps, and costs no physics)
        if (p.Health > 0)
        {
            HealthDirty.Add((c.Id, (ushort)part));
            if (d.DamagedTo >= 0 && p.Health < d.DamagedBelow * d.Health)
            {
                c.Wake(); // (its shape changes)
                LoseChunk(c, part);
            }
            return false;
        }
        p.Health = 0;
        if (d.Logic == CLogic.BombRack && d.OnBreak != PartBreak.Disable && RackGoes(c, part))
            return true; // (a rack blown off with damaged ordnance on it: they go with it)
        Disable(c); // (disabled: anyone may salvage it now; ConstructEdits.BeginRemove)
        if (d.ReactorKind == ReactorPiece.Core)
            ConstructReactor.CoreBroke(c, part); // (a lit reactor core destroyed outright bursts: ConstructReactor.cs)
        if (MayCookOff(d))
            CookOff(c, part, ConstructRender.PartCentre(c, part)); // (a holed box, a tank with fuel in it: a beat later)
        if (d.Explosive is { } bomb)
        {
            Arm(c, part, bomb);
            if (d.Warhead && d.OnBreak != PartBreak.Disable)
            {
                Events.Add($"construct {c.Id}: {d.Name} went off");
                if (_warheadsOf == c)
                {
                    p.Broken = true; // (a blast's walk takes them out together when it leaves the body: one rebuild, not one a bomb; ConstructShells.WalkBlast)
                    _warheadIds.Add(Ident(c, part)); // (by what it is, not its index: another part breaking off meanwhile renumbers them)
                    return true;
                }
                RemovePart(c, part); // (it goes in its own blast: no wreck of it falls, so a rack's chain leaves no pile of bombs to collide)
                return true;
            }
        }
        if (c.DefOf(part).ShellPod != null)
            ConstructShellPod.Release(this, c, part); // (a wrecked shell pod lets its shell out)
        if (p.Store != 0)
            if (!c.DefOf(part).IsBeacon && !c.DefOf(part).IsTerminal) // (a beacon holds nothing; a terminal's tray stays with the wreck: its store stays with the wreck, which says so on the look line and the HUD)
                Spill(c, part); // (a destroyed container spills what it holds)
        if (d.OnBreak == PartBreak.Disable)
        {
            p.Broken = true;
            c.Dirty = true;
            StructureDirty.Add(c.Id);
            Events.Add($"construct {c.Id}: {d.Name} wrecked (stops working)");
            if (d.Role == PartRole.FuelTank)
                c.Fuel = MathF.Min(c.Fuel, c.FuelCapacity() - 0); // (its fuel is lost)
            if (d.Role == PartRole.FluidTank)
                ConstructFluid.Lost(c, part);
            return true;
        }
        // The broken part itself falls away too, as wrecked debris (scrap to salvage later), moving as it was.
        c.WorldFrame(p.Seg, out var q, out var t);
        if (BuildingBody.Breached(c, part))
        {
            // A building's block shot through (Building Designer brief 3): rubble, and a ghost where it was for a new block to fill.
            Events.Add($"construct {c.Id}: {d.Name} breached");
            c.PartBounds(part, out var bmn, out var bmx);
            var bc = t + Vector3.Transform((bmn + bmx) * 0.5f, q);
            AddFire(new CFireEvent { Kind = CFireKind.Scrap, At = bc, Half = Vector3.Min((bmx - bmn) * 0.5f, new Vector3(2.5f)), To = Vector3.Zero });
            RemovePart(c, part);
            return true;
        }
        if (d.HasGlass)
        {
            // Glass shatters instead: nothing big falls, small shards burst out where it was (on every PC: Shattered).
            Events.Add($"construct {c.Id}: {d.Name} shattered");
            c.PartBounds(part, out var gmn, out var gmx);
            var gc = t + Vector3.Transform((gmn + gmx) * 0.5f, q);
            var gm = Matrix4x4.CreateFromQuaternion(q);
            var gh = (gmx - gmn) * 0.5f;
            var wh = new Vector3(
                MathF.Abs(gm.M11) * gh.X + MathF.Abs(gm.M21) * gh.Y + MathF.Abs(gm.M31) * gh.Z,
                MathF.Abs(gm.M12) * gh.X + MathF.Abs(gm.M22) * gh.Y + MathF.Abs(gm.M32) * gh.Z,
                MathF.Abs(gm.M13) * gh.X + MathF.Abs(gm.M23) * gh.Y + MathF.Abs(gm.M33) * gh.Z);
            if (Shattered.Count < 64)
                Shattered.Add((gc, wh));
            RemovePart(c, part);
            return true;
        }
        if (ConstructBreakUp.Sheds(c) && ConstructBreakUp.Scrappable(c, part))
        {
            // Off a capital-sized body, or a medium one, a small part goes as scrap drawn only (a body each would be hundreds in a battle): ConstructBreakUp.cs.
            Events.Add($"construct {c.Id}: {d.Name} shot to scrap");
            c.PartBounds(part, out var smn, out var smx);
            var sc = t + Vector3.Transform((smn + smx) * 0.5f, q);
            AddFire(new CFireEvent { Kind = CFireKind.Scrap, At = sc, Half = Vector3.Min((smx - smn) * 0.5f, new Vector3(2.5f)), To = c.PointVel(sc) });
            _scrapCutOff = true; // (what that leaves hanging goes the same way, SplitOff)
            RemovePart(c, part);
            _scrapCutOff = false;
            return true;
        }
        Events.Add($"construct {c.Id}: {d.Name} broke off");
        var debris = p with { Seg = 0, Broken = true, Health = 0, SitterPlus1 = 0, Store = 0 };
        c.PartBounds(part, out var mn, out var mx);
        var at = t + Vector3.Transform((mn + mx) * 0.5f, q);
        var vel = c.PointVel(at);
        var outward = at - c.WorldCom;
        outward.Y = 0;
        outward = outward.LengthSquared() > 1e-4f ? Vector3.Normalize(outward) * 2.5f : Vector3.Zero;
        var spin = c.AngVel;
        _scrapCutOff = ConstructBreakUp.Big(c);
        RemovePart(c, part);
        _scrapCutOff = false;
        if (MegaDebrisLeft != 0 && HasRoom() && Create(t, q) is { } piece) // (a blast past its wrecks: the part is gone)
        {
            if (MegaDebrisLeft > 0)
                MegaDebrisLeft--;
            piece.Parts[0] = debris;
            piece.PartCount = 1;
            piece.Wreck = true;
            piece.Owner = c.Owner;
            piece.Damaged = true;
            piece.Rebuild();
            piece.Vel = c.SpaceShip != 0 ? vel : vel + outward + new Vector3(0, 2.5f, 0); // knocked off: out and up (in space, where nothing pulls it back down, it floats where it broke, with the ship: it becomes a ship of its own beside it, GameSpaceLaunch.cs)
            piece.AngVel = spin + new Vector3(1.3f, 0.4f, -0.9f);
        }
        return true;
    }

    /// <summary>A blast: every part within the radius takes damage falling off with distance (to its nearest point).</summary>
    public int Blast(Vector3 centre, float radius, float maxDamage)
    {
        var ownDebris = MegaDebrisLeft < 0; // (a blast inside another's walk shares its count)
        if (ownDebris)
            MegaDebrisLeft = BlastDebris(radius);
        var at = DamageAt;
        DamageAt = centre; // (break-up: a blast hurts the structure where it went off)
        try
        {
            return BlastOnce(centre, radius, maxDamage);
        }
        finally
        {
            DamageAt = at;
            if (ownDebris)
                MegaDebrisLeft = -1;
        }
    }

    private int BlastOnce(Vector3 centre, float radius, float maxDamage)
    {
        var hits = 0;
        BlastShells(centre, radius, maxDamage); // (ordnance in the air near it: ConstructCookOffs.cs)
        // Bodies can split while we go: walk by index, re-finding parts by distance each time. The pieces that split off
        // join the walk (Create adds them while a blast is going off), as they did when the walk was over every body.
        var near = Near(centre, radius + 1f, _blastNear);
        if (_blastDepth == 0)
            ConstructTorn.Blast(this, near, centre, radius); // (torn holes in design skin it reaches: cut later by ConstructBores.Step)
        _blasting = near;
        for (var bi = 0; bi < near.Count; bi++)
        {
            var c = near[bi];
            if (Vector3.Distance(c.WorldCom, centre) > radius + c.Radius)
                continue;
            if (_blastDepth == 0)
            {
                _blastDepth++;
                try
                {
                    hits += BlastBody(c, centre, radius, maxDamage);
                }
                finally
                {
                    _blastDepth--;
                }
                continue;
            }
            for (var guard = 0; guard < Construct.MaxParts; guard++)
            {
                // The next part not yet hit by this blast, nearest first (parts are removed as they break).
                var best = -1;
                var bestD = float.MaxValue;
                for (var i = 0; i < c.PartCount; i++)
                {
                    if (_blasted.Contains(((ulong)c.Id << 32) | (uint)Ident(c, i)))
                        continue;
                    var dist = PartDistance(c, i, centre);
                    if (dist < radius && dist < bestD)
                    {
                        bestD = dist;
                        best = i;
                    }
                }
                if (best < 0)
                    break;
                _blasted.Add(((ulong)c.Id << 32) | (uint)Ident(c, best));
                var k = 1f - bestD / radius;
                BlastStored(c, best, maxDamage * k * k); // (what is stored in it first: it may spill)
                DamagePart(c, best, maxDamage * k * k, out _);
                hits++;
                if (!IsLive(c))
                    break;
            }
        }
        _blasted.Clear();
        _blasting = null;
        // Routed links in range: each segment on its own (a blast through a fuel line lights it).
        for (var bi = 0; bi < near.Count; bi++)
        {
            var c = near[bi];
            if (IsLive(c) && c.RouteCount > 0 && Vector3.Distance(c.WorldCom, centre) <= radius + c.Radius)
                ConstructRoutes.Blast(this, c, centre, radius, maxDamage);
            if (IsLive(c) && c.TrackCount > 0 && Vector3.Distance(c.WorldCom, centre) <= radius + c.Radius)
                ConstructTracks.Blast(this, c, centre, radius, maxDamage);
        }
        // The push: every body nearby gets an impulse away from the blast.
        for (var bi = 0; bi < near.Count; bi++)
        {
            var c = near[bi];
            if (c.Anchored || !IsLive(c))
                continue;
            var d = c.WorldCom - centre;
            var dist = d.Length();
            if (dist > radius + c.Radius * 0.5f || dist < 1e-3f)
                continue;
            var k = 1f - MathF.Min(1, dist / (radius + c.Radius * 0.5f));
            c.Wake();
            Shove(c, d / dist + new Vector3(0, 0.5f, 0), k * maxDamage * 0.4f / MathF.Max(c.Mass, 20f) * 6f);
        }
        return hits;
    }

    private readonly HashSet<ulong> _blasted = new(256);

    // One body's parts in a blast's reach, nearest first (BlastBody): gathered once, so a big blast over a big body costs a sort, not a scan of the body per part it hits.
    private float[] _blastDist = new float[256];
    private int[] _blastIdent = new int[256];
    private int[] _blastIndex = new int[256];
    private int _blastDepth;

    /// <summary>
    /// A blast on one body: every part within <paramref name="radius"/> (to its nearest point) takes <paramref name="maxDamage"/> x k squared, k = 1 - distance / radius,
    /// nearest first, each once. The parts in reach are found and sorted once; a part's index is checked by its identity before it is hit (parts are removed as they break,
    /// and a body may split) and looked up again only when it moved. A part split off to another body is that body's to take (the walk reaches the piece next).
    /// </summary>
    private int BlastBody(Construct c, Vector3 centre, float radius, float maxDamage)
    {
        var n = 0;
        for (var i = 0; i < c.PartCount; i++)
        {
            var dist = PartDistance(c, i, centre);
            if (dist >= radius)
                continue;
            if (n == _blastDist.Length)
            {
                Array.Resize(ref _blastDist, n * 2); // (grows to the biggest body a blast has reached, then stays)
                Array.Resize(ref _blastIdent, n * 2);
                Array.Resize(ref _blastIndex, n * 2);
            }
            _blastDist[n] = dist;
            _blastIdent[n] = Ident(c, i);
            _blastIndex[n] = i;
            n++;
        }
        if (n == 0)
            return 0;
        Array.Sort(_blastDist, _blastIndex, 0, n);
        for (var k = 0; k < n; k++)
            _blastIdent[k] = Ident(c, _blastIndex[k]); // (the identities in the sorted order: the index array was sorted with the distances)
        var hits = 0;
        for (var k = 0; k < n; k++)
        {
            if (!IsLive(c))
                break;
            var i = _blastIndex[k];
            if (i >= c.PartCount || Ident(c, i) != _blastIdent[k])
            {
                // It moved: parts before it broke off. Compact keeps the order, so it is a little below where it was: look down from there first, then up.
                var from = Math.Min(i, c.PartCount - 1);
                i = -1;
                for (var j = from; j >= 0; j--)
                    if (Ident(c, j) == _blastIdent[k])
                    {
                        i = j;
                        break;
                    }
                for (var j = from + 1; i < 0 && j < c.PartCount; j++)
                    if (Ident(c, j) == _blastIdent[k])
                        i = j;
                if (i < 0)
                    continue; // (gone with a piece that split off, or broken)
            }
            if (!_blasted.Add(((ulong)c.Id << 32) | (uint)_blastIdent[k]))
                continue;
            var f = 1f - _blastDist[k] / radius;
            BlastStored(c, i, maxDamage * f * f); // (what is stored in it first: it may spill)
            DamagePart(c, i, maxDamage * f * f, out _);
            hits++;
        }
        return hits;
    }

    // The broadphase's answers, one list per kind of query (they never nest), and the blast going off now (its walk).
    private readonly List<Construct> _rayNear = new(256), _blockNear = new(256), _blastNear = new(256);
    private List<Construct>? _blasting;

    /// <summary>Does any part of <paramref name="c"/> lie in a box of its rest frame (the part tree's answer)?</summary>
    public bool AnyPartIn(Construct c, Vector3 min, Vector3 max) => c.PartsInBox(min, max, _partHits) > 0;

    /// <summary>Is the body still in the world (not removed since it was found)?</summary>
    public bool IsLive(Construct c) => _byId.TryGetValue(c.Id, out var live) && ReferenceEquals(live, c);

    // A part's identity during one blast (index plus its exact position: stable while other parts are removed).
    private static int Ident(Construct c, int i) => HashCode.Combine(c.Parts[i].Def, c.Parts[i].Pos, c.Parts[i].Rot);

    private static float PartDistance(Construct c, int i, Vector3 world)
    {
        c.WorldFrame(c.Parts[i].Seg, out var q, out var t);
        var local = Vector3.Transform(world - t, Quaternion.Conjugate(q));
        c.PartBounds(i, out var mn, out var mx);
        var closest = Vector3.Clamp(local, mn, mx);
        return Vector3.Distance(closest, local);
    }

    // ---- Ray tests -------------------------------------------------------------------------------------------------

    /// <summary>The nearest construct part along a ray (before <paramref name="maxDist"/>). Uses the drawn pose on a client when <paramref name="drawn"/>.</summary>
    /// <summary>
    /// Is solid box <paramref name="bi"/> glass to a round: a glass box, or a hidden box of a part whose every drawn box is glass (a pane with
    /// cut corners is a glass hull drawn over a hidden box: it behaves as a square pane does, rounds pass and break it; leftovers 3). A part
    /// with any drawn box that isn't glass (a frame, a cab) keeps its hidden boxes solid. Allocates nothing.
    /// </summary>
    private static bool GlassBox(ConstructPartDef d, int bi)
    {
        ref readonly var b = ref d.Boxes[bi];
        if (b.IsGlass)
            return true;
        if (!b.Hidden || !d.HasGlass)
            return false;
        for (var k = 0; k < d.Boxes.Length; k++)
            if (!d.Boxes[k].Hidden && !d.Boxes[k].IsGlass)
                return false;
        return true;
    }

    public bool Raycast(Vector3 origin, Vector3 dir, float maxDist, out ConstructHit hit, Construct? ignore = null, bool look = false, bool noTracks = false, Construct? only = null, bool ignoreCargo = false)
    {
        hit = default;
        var best = maxDist;
        var found = false;
        float markRack = -1, markRider = -1; // (where a rack's stack or a riding piece was hit: a nearer hit after it clears the mark)
        var blade = -1;
        var near = NearRay(origin, dir, maxDist, _rayNear); // (the broadphase: the bodies along the ray)
        for (var ni = 0; ni < near.Count; ni++)
        {
            var c = near[ni];
            if (c == ignore || only != null && c != only || ignoreCargo && ignore != null && ignore.Id != 0 && c.CarriedBy == ignore.Id)
                continue; // (ignoreCargo: what the ignored body carries in its frozen volumes, too: a gunner doesn't aim at their own load)
            // Sphere round the body first.
            var oc = origin - c.WorldCom;
            var b = Vector3.Dot(oc, dir);
            var cc = oc.LengthSquared() - c.Radius * c.Radius;
            if (cc > 0 && b > 0)
                continue;
            if (b * b - cc < 0)
                continue;
            var candidates = c.PartsOnRay(c.ToLocal(origin), Vector3.Transform(dir, Quaternion.Conjugate(c.Rot)), best, _partHits); // (a big body: only the parts near the ray)
            for (var ci = 0; ci < candidates; ci++)
            {
                var i = _partHits[ci];
                var partBest = best; // (before this part: a Piece Rack's own bars never hide what it holds from a look)
                if (c.Rides(i))
                    continue; // (on a leg segment: LegRay below)
                ref var p = ref c.Parts[i];
                c.WorldFrame(p.Seg, out var q, out var t);
                var iq = Quaternion.Conjugate(q);
                var lo = Vector3.Transform(origin - t, iq);
                var ld = Vector3.Transform(dir, iq);
                var boxes = c.SolidCount(i);
                for (var bi = 0; bi < boxes; bi++)
                {
                    if (c.MergeOf[i] == 0 && ConstructHulls.Covered(p.D, bi) || bi > 0 && p.D.Rotor != null)
                        continue; // (a shape's hidden boxes: its hull stands for them, below; a rotor's arms are what it collides with, and rays meet its blades)
                    c.SolidBox(i, bi, out var centre, out var half);
                    if (Geometry.RayAabb(centre - half, centre + half, lo, ld, best) is { } d && d < best)
                    {
                        best = d;
                        found = true;
                        hit.Body = c;
                        hit.Part = c.MergeCell(i, lo + ld * d); // (a merged receiver's one box: the cell under the hit takes the damage)
                        hit.Distance = d;
                        hit.Point = origin + dir * d;
                        hit.Normal = Vector3.Transform(Geometry.BoxEntryNormal(centre - half, centre + half, lo, ld, d), q);
                        hit.SlotPlus1 = 0;
                        hit.RoutePlus1 = hit.TrackPlus1 = 0;
                        hit.Glass = bi < p.D.SolidBoxes && GlassBox(p.D, bi); // (solid boxes come first: the same index; a lift cell's envelope is after them)
                        blade = -1;
                    }
                }
                if (c.MergeOf[i] == 0)
                {
                    var hulls = ConstructHulls.Of(p.D);
                    for (var h = 0; h < hulls.Length; h++)
                    {
                        // A wedge or a rod: its real shape (the part's frame). A ray that starts inside it counts from where it starts.
                        var back = Quaternion.Conjugate(Rot24.Quat(p.Rot));
                        var pl = Vector3.Transform(lo - p.Pos, back);
                        var pd = Vector3.Transform(ld, back);
                        if (hulls[h].Ray(pl, pd, best, out var d, out var pn) && d < best)
                        {
                            best = d;
                            found = true;
                            hit.Body = c;
                            hit.Part = i;
                            hit.Distance = d;
                            hit.Point = origin + dir * d;
                            hit.Normal = Vector3.Transform(Vector3.Transform(pn, Rot24.Quat(p.Rot)), q);
                            hit.SlotPlus1 = 0;
                            hit.RoutePlus1 = hit.TrackPlus1 = 0;
                            hit.Glass = false;
                        }
                    }
                }
                if (p.D.Rotor != null && ConstructRotor.Ray(c, i, lo, ld, ref best, out var bladeHit))
                {
                    found = true;
                    blade = bladeHit;
                    hit.Body = c;
                    hit.Part = i;
                    hit.Distance = best;
                    hit.Point = origin + dir * best;
                    hit.Normal = -dir;
                    hit.SlotPlus1 = 0;
                    hit.RoutePlus1 = hit.TrackPlus1 = 0;
                    hit.Glass = false;
                }
                if (look && p.D.IsTankVolume && ConstructFluid.Fill(c, i, out var tankAt, out var tankHalf) && Geometry.RayAabb(tankAt - tankHalf, tankAt + tankHalf, lo, ld, best) is { } tankHit && tankHit < best)
                {
                    // Only the look meets a Tank Volume's fluid: bodies and rounds pass through it (a Storage Volume's fill too).
                    best = tankHit;
                    found = true;
                    hit.Body = c;
                    hit.Part = i;
                    hit.Distance = best;
                    hit.Point = origin + dir * best;
                    hit.Normal = -dir;
                    hit.SlotPlus1 = 0;
                    hit.RoutePlus1 = hit.TrackPlus1 = 0;
                    hit.Glass = false;
                }
                if (p.Store != 0)
                {
                    // Physical storage: what is stored in it (and a bin's fill) is hit like a part of it.
                    var was = best;
                    var slot = RayStored(c, i, lo, ld, ref best, look);
                    if (slot >= -1 && best < was)
                    {
                        found = true;
                        hit.Body = c;
                        hit.Part = i;
                        hit.Distance = best;
                        hit.Point = origin + dir * best;
                        hit.Normal = -dir;
                        hit.SlotPlus1 = (byte)(slot + 1);
                        hit.RoutePlus1 = hit.TrackPlus1 = 0;
                        hit.Glass = false;
                    }
                }
                if (look && p.D.IsPieceRack && p.Store != 0 && StoreOf(c, ConstructPads.Owner(c, i)) is { ItemCount: > 0 } rst) // (a Pad Tile: its pad's store, the owner tile's)
                {
                    // A Piece Rack (a look only): its stacks where they are packed, else its hold's box (its frame is open: a ray meets the pieces, not the bars).
                    var prd = ConstructPads.RackDef(c, i); // (a Pad Tile: its pad's hold seen from this tile)
                    ConstructRackPack.Ensure(prd, rst);
                    var back = Quaternion.Conjugate(Rot24.Quat(p.Rot));
                    var pl = Vector3.Transform(lo - p.Pos, back);
                    var pd = Vector3.Transform(ld, back);
                    var was = best;
                    if (hit.Body == c && hit.Part == i && found)
                        best = partBest; // (its bars were hit first: look past them)
                    if (ConstructRackPack.Ray(prd, rst, pl, pd, ref best, out var rs, out var rl) || ConstructRackPack.HoldRay(prd, pl, pd, ref best))
                    {
                        found = true;
                        hit.Body = c;
                        hit.Part = i;
                        hit.Distance = best;
                        hit.Point = origin + dir * best;
                        hit.Normal = -dir;
                        hit.SlotPlus1 = 0;
                        hit.RoutePlus1 = hit.TrackPlus1 = 0;
                        hit.Glass = false;
                        hit.RackPlus1 = (byte)(rs + 1);
                        hit.RackLane = (byte)Math.Max(rl, 0);
                        markRack = best;
                    }
                    else
                        best = was;
                }
            }
            // Routed links (cables, pipes, shafts, chutes on the outside): hit like parts, each segment on its own.
            if (c.RouteCount > 0 && ConstructRoutes.Ray(c, origin, dir, ref best, out var route, out var rseg, out var rp, look, maxDist))
            {
                found = true;
                hit.Body = c;
                hit.Part = ConstructRoutes.HostOf(c, route, rseg);
                hit.Distance = best;
                hit.Point = rp;
                hit.Normal = -dir;
                hit.SlotPlus1 = 0;
                hit.RoutePlus1 = (ushort)(route + 1);
                hit.RouteSeg = (ushort)rseg;
                hit.TrackPlus1 = 0;
            }
            // Pieces riding its conveyors (a look only): each as drawn, near enough (ConstructConveyor.RiderRay).
            if (look && c.ConveyedCount > 0 && ConstructConveyor.RiderRay(c, origin, dir, ref best) is var rider and >= 0)
            {
                found = true;
                hit.Body = c;
                hit.Part = c.Routes[c.Conveyed[rider].Route].To < c.PartCount ? c.Routes[c.Conveyed[rider].Route].To : 0;
                hit.Distance = best;
                hit.Point = origin + dir * best;
                hit.Normal = -dir;
                hit.SlotPlus1 = 0;
                hit.RoutePlus1 = (ushort)(c.Conveyed[rider].Route + 1);
                hit.RouteSeg = 0;
                hit.TrackPlus1 = 0;
                hit.Glass = false;
                hit.RiderPlus1 = (ushort)(rider + 1);
                markRider = best;
            }
            // Walker legs: each segment and foot pad as it is posed now (ConstructWalkLegs.cs); the leg part takes the hit.
            if (c.LegCount > 0 && ConstructPhysics.LegRay(c, origin, dir, ref best, out _, out var legNormal) is var legPart and >= 0)
            {
                found = true;
                hit.Body = c;
                hit.Part = legPart;
                hit.Distance = best;
                hit.Point = origin + dir * best;
                hit.Normal = legNormal;
                hit.SlotPlus1 = 0;
                hit.RoutePlus1 = hit.TrackPlus1 = 0;
                hit.Glass = false;
                blade = -1;
            }
            // Tracks: hit like parts, the band as one.
            if (c.TrackCount > 0 && !noTracks && ConstructTracks.Ray(c, origin, dir, ref best, out var tp) is var track and >= 0)
            {
                found = true;
                hit.Body = c;
                hit.Part = c.TrackParts[c.Tracks[track].Start];
                hit.Distance = best;
                hit.Point = tp;
                hit.Normal = -dir;
                hit.SlotPlus1 = 0;
                hit.RoutePlus1 = 0;
                hit.TrackPlus1 = (byte)(track + 1);
            }
        }
        if (hit.Distance != markRack)
            hit.RackPlus1 = hit.RackLane = 0;
        if (hit.Distance != markRider)
            hit.RiderPlus1 = 0;
        if (found && !look && hit.RoutePlus1 == 0 && hit.TrackPlus1 == 0 && hit.Body.DefOf(hit.Part).Rotor != null)
        {
            _rayRotor = (hit.Body.Id, hit.Part); // (which blade: the hit's damage comes in a moment, by part)
            _rayBlade = blade;
        }
        return found;
    }
    private (ushort Body, int Part) _rayRotor = (0, -1);
    private int _rayBlade;

    // ---- Players ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Is a body's capsule (world ends <paramref name="a"/> and <paramref name="b"/>, radius <paramref name="r"/>) clear of this
    /// construct's solid boxes, as they lie in its turned frames? (<see cref="BodyIn"/> tests world boxes, which swell on a tilted deck.)
    /// </summary>
    public bool CapsuleClear(Construct c, Vector3 a, Vector3 b, float r)
    {
        var mid = c.ToLocal((a + b) * 0.5f);
        var pad = new Vector3(Vector3.Distance(a, b) * 0.5f + r + 3f); // (as BlockPlayer: the tree is in the rest frame)
        var candidates = c.PartsInBox(mid - pad, mid + pad, _partHits);
        var steps = (int)MathF.Ceiling(Vector3.Distance(a, b) / r);
        for (var ci = 0; ci < candidates; ci++)
        {
            var i = _partHits[ci];
            c.WorldFrame(c.Parts[i].Seg, out var q, out var t);
            var iq = Quaternion.Conjugate(q);
            for (var k = c.PlayerSolids(i) - 1; k >= 0; k--)
            {
                c.SolidBox(i, k, out var centre, out var half);
                for (var s = 0; s <= steps; s++)
                {
                    var at = Vector3.Transform(Vector3.Lerp(a, b, (float)s / steps) - t, iq);
                    if (Vector3.DistanceSquared(at, Vector3.Clamp(at, centre - half, centre + half)) < r * r)
                        return false;
                }
            }
        }
        return true;
    }

    /// <summary>Would a player's body with its feet here overlap a construct's solid part? (Leaving noclip: <see cref="NoclipMove.ExitSpot"/>.)</summary>
    public bool BodyIn(Vector3 feet, float height)
    {
        var r = World.BodyRadius;
        var lo = feet - new Vector3(r, 0, r);
        var hi = feet + new Vector3(r, height, r);
        var near = Near(lo, hi, _blockNear);
        for (var bi = 0; bi < near.Count; bi++)
        {
            var c = near[bi];
            var reach = c.Radius + r + height;
            if (Vector3.DistanceSquared(feet, c.WorldCom) > reach * reach)
                continue;
            var at = c.ToLocal(feet);
            var pad = new Vector3(r + height + 3f); // (as BlockPlayer: the tree is in the rest frame)
            var candidates = c.PartsInBox(at - pad, at + pad, _partHits);
            for (var ci = 0; ci < candidates; ci++)
            {
                var i = _partHits[ci];
                c.WorldFrame(c.Parts[i].Seg, out var q, out var t);
                var m = Matrix4x4.CreateFromQuaternion(q);
                for (var k = c.PlayerSolids(i) - 1; k >= 0; k--)
                {
                    c.SolidBox(i, k, out var centre, out var half);
                    var wc = t + Vector3.Transform(centre, q);
                    var wh = new Vector3(
                        MathF.Abs(m.M11) * half.X + MathF.Abs(m.M21) * half.Y + MathF.Abs(m.M31) * half.Z,
                        MathF.Abs(m.M12) * half.X + MathF.Abs(m.M22) * half.Y + MathF.Abs(m.M32) * half.Z,
                        MathF.Abs(m.M13) * half.X + MathF.Abs(m.M23) * half.Y + MathF.Abs(m.M33) * half.Z);
                    if (lo.X < wc.X + wh.X && hi.X > wc.X - wh.X && lo.Y < wc.Y + wh.Y && hi.Y > wc.Y - wh.Y && lo.Z < wc.Z + wh.Z && hi.Z > wc.Z - wh.Z)
                        return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Keeps a player out of every construct: pushed out sideways, or stood on top when the feet are near a part's top
    /// (then carried along with it: the body's motion and any joint's under it, a lift, a turntable). Returns the body
    /// stood on, or null. Players never move constructs, except doors: a player walking into a door leaf swings it. On
    /// the server (<paramref name="server"/>) it also notes who stands where (pressure plates, the load on a joint) and
    /// the hardest push a moving part gave (<see cref="LastHitSpeed"/>: run-over damage, GameSandbox.cs). <paramref name="doors"/>
    /// false: this body doesn't swing door leaves (people on a site's paths open doors as F does and rub past an open leaf: PATHS.md).
    /// </summary>
    public Construct? BlockPlayer(ref MoveState s, float height, bool server, byte who = 255, bool frame = true, bool doors = true)
    {
        ConstructRide.Bodies = this;
        var pushDoors = server && doors;
        Construct? standing = null;
        var standSeg = 0;
        var gripUp = Vector3.Zero;
        var faceUp = Vector3.Zero;
        LastHitSpeed = 0;
        LastHitBody = null;
        LastHitNormal = Vector3.Zero;
        // The ride frame first (ConstructRide.cs): a rider's feet follow their segment's pose exactly, and their velocity is
        // their own, relative to it. A climb in the frame (a vault, a grab-on) moves them on its own.
        var ride = ConstructRide.Begin(this, ref s, height, server, out var rideVel, out var climbing);
        if (server && (ride == null || climbing || s.RideUp == Vector3.Zero))
            s.RideFeltOn = false; // (ship gravity: not standing in a frame, nothing felt from one)
        if (climbing)
            return ride;
        if (ride != null && s.RideUp != Vector3.Zero)
        {
            // Contraption space: the frame step already met everything near (ConstructRideMove.cs).
            ConstructRide.AfterFrame(this, ref s, ride, rideVel, height, server, who);
            if (server)
                ShipGravity.SetRider(ref s, ride); // (what they feel next step: ShipGravity.cs)
            return s.Grounded ? ride : null;
        }
        var feetUp = GravityFrames.UpAt(s.Position); // (a planet's up: tilted from +Y away from the pole, and pointing down on its far side)
        // The boxes below are met in a levelled frame round the feet, where the planet's up is +Y (Karl, 2026-12-01: on Caledon's far
        // side, world +Y points into the ground, so the top of a deck was its underside and a person jumping onto the Gleaner joined it
        // standing on a ceiling, upside down). On a flat map, and wherever up is +Y, nothing turns.
        var lev = new Levelled(s.Position, feetUp);
        lev.In(ref s);
        rideVel = lev.Vec(rideVel);
        var feet0 = s.Position.Y; // (a step up is measured from where the feet were: one step's rise a tick at most)
        var near = Near(lev.Back(s.Position), World.BodyRadius + height + 1f, _blockNear); // (the broadphase: the bodies round the player)
        for (var bi = 0; bi < near.Count; bi++)
        {
            var c = near[bi];
            var reach = c.Radius + World.BodyRadius + height;
            if (Vector3.DistanceSquared(lev.Back(s.Position), c.WorldCom) > reach * reach)
                continue;
            if (c.LegCount > 0)
            {
                lev.Out(ref s);
                ConstructPhysics.FeetBlockPlayer(c, ref s, height); // (a walker's foot pads, stood on as ground, not ridden: a planted foot stays put; ConstructWalkLegs.cs)
                lev.In(ref s);
            }
            var boardable = !c.Anchored && c != ride; // (boarding assists: a construct that isn't already carrying them)
            var lookedAt = c.ToLocal(lev.Back(s.Position));
            var pad = new Vector3(World.BodyRadius + height + 3f); // (the tree is in the rest frame; a turned body's up may not be the world's: a generous box round the player)
            var candidates = c.PartsInBox(lookedAt - pad, lookedAt + pad, _partHits);
            for (var ci = 0; ci < candidates; ci++)
            {
                var i = _partHits[ci];
                ref var p = ref c.Parts[i];
                c.WorldFrame(p.Seg, out var qW, out var tW);
                var q = lev.Turn(qW);
                var t = lev.Point(tW);
                var iq = Quaternion.Conjugate(q);
                var upLocal = Vector3.Transform(Vector3.UnitY, iq); // (the planet's up in the part's frame)
                var boxes = c.PlayerSolids(i);
                var grip = p.D.CfgSlot[(int)CfgKey.Grip] >= 0 && ConstructConfig.Get(p, p.D, CfgKey.Grip, 0) >= 0.5f;
                // Anchored builds and walkable parts (stairs, ramps, floors) are stepped up onto when the player's disc
                // reaches them, as the map's steps are; anything else only when the feet's centre is over it.
                var stepper = c.Anchored || p.D.Walk != WalkKind.None;
                for (var bi2 = 0; bi2 < boxes; bi2++)
                {
                    c.SolidBox(i, bi2, out var centre, out var half);
                    // World bounds of the turned box.
                    var wc = t + Vector3.Transform(centre, q);
                    var m = Matrix4x4.CreateFromQuaternion(q);
                    var wh = new Vector3(
                        MathF.Abs(m.M11) * half.X + MathF.Abs(m.M21) * half.Y + MathF.Abs(m.M31) * half.Z,
                        MathF.Abs(m.M12) * half.X + MathF.Abs(m.M22) * half.Y + MathF.Abs(m.M32) * half.Z,
                        MathF.Abs(m.M13) * half.X + MathF.Abs(m.M23) * half.Y + MathF.Abs(m.M33) * half.Z);
                    var feet = s.Position;
                    var above = boardable && !s.Grounded ? ConstructRide.MatchAbove : 0.06f; // (assist 1: a deck met from above matches at once)
                    if (feet.Y > wc.Y + wh.Y + above || feet.Y + height < wc.Y - wh.Y)
                        continue;
                    if (MathF.Abs(feet.X - wc.X) > wh.X + World.BodyRadius || MathF.Abs(feet.Z - wc.Z) > wh.Z + World.BodyRadius)
                        continue;
                    // Assist 2: walking into a construct's part steps up onto it from the disc's edge, up to a deck's height.
                    var toX = wc.X - feet.X;
                    var toZ = wc.Z - feet.Z;
                    var into = boardable && s.Velocity.X * toX + s.Velocity.Z * toZ > 0.5f * MathF.Sqrt(toX * toX + toZ * toZ);
                    var margin = stepper || into ? World.BodyRadius + 0.02f : 0.05f; // (just past where the disc is pushed off: it steps up first)
                    var rise = into ? ConstructRide.DeckStep : World.StepHeight;
                    // In the box's frame: the closest point of the box to the player's axis, at feet and at a few heights.
                    var lf = Vector3.Transform(feet - t, iq);
                    var top = TopAt(lf, centre, half, upLocal, t, q, feet, margin);
                    // Coming down: a tick's fall (relative to the part) reaches the top from above, however fast; and a body lands on an
                    // edge as the frame's capsule stands on one, the centre a little past it (a beam, a deck's rim), not pushed off.
                    if (!s.Grounded && s.Velocity.Y <= 0.5f)
                    {
                        var drop = MathF.Max(0, lev.Vec(c.MoveVel).Y - s.Velocity.Y) * World.TickDt + 0.06f;
                        rise = MathF.Max(rise, drop);
                        if (top == null && TopAt(lf, centre, half, upLocal, t, q, feet, ConstructRide.EdgeHold) is { } edge)
                        {
                            top = edge;
                            rise = drop;
                        }
                    }
                    if (top is { } topY && MathF.Min(feet.Y, stepper || into ? feet0 : feet.Y) >= topY - rise && feet.Y <= topY + above && s.Velocity.Y <= 0.5f)
                    {
                        s.Position.Y = topY; // (along the planet's up: straight up in the world would keep the mover's snap sideways, a drift on every floor)
                        var cvy = lev.Vec(c.Vel).Y;
                        var landing = MathF.Max(0, -s.Velocity.Y - (cvy < 0 ? -cvy : 0)); // (m/s coming down onto it)
                        if (s.Velocity.Y < 0)
                            s.Velocity.Y = 0;
                        if (server && c.SpringCount > 0 && !c.Anchored && c.CarriedBy == 0 && p.Seg == 0 && standing != c && !IsCrewBody(who))
                        {
                            // A body on spring feet (board item cs03) gives under who stands on it: their weight, and a landing's knock.
                            c.SpringRiders++;
                            c.SpringRiderSum += feet;
                            if (landing > 1f)
                                c.SpringLanding += MathF.Min(landing, 12f) * Construct.RiderMass * 0.5f; // (standing still, a tick's fall is its weight: counted above)
                            c.Wake();
                        }
                        s.Grounded = true;
                        standing = c;
                        standSeg = p.Seg;
                        faceUp = ConstructRide.TopFace(upLocal, out var gax, out var gsign) ? GripAxis(gax, gsign) : Vector3.Zero;
                        gripUp = grip ? faceUp : Vector3.Zero;
                        if (server)
                        {
                            if (p.D.Logic == CLogic.Plate)
                                p.Stood = true;
                            if (p.Seg > 0 && p.Seg <= Construct.MaxJoints)
                                c.RiderBits[p.Seg] |= 1UL << (who & 63);
                        }
                        continue;
                    }
                    if (grip && ConstructRide.GripAt(lf, centre, half, upLocal, above, out var gp, out var gn))
                    {
                        // A grip face too steep to stand on (rf01's phase 2): held on it, along its up.
                        var wn = Vector3.Transform(gn, q);
                        var into2 = Vector3.Dot(s.Velocity, wn);
                        if (into2 <= 0.5f)
                        {
                            s.Position = t + Vector3.Transform(gp, q); // (on the face along its up; the walk into it climbs it: ConstructRide.Begin)
                            if (s.Velocity.Y < 0)
                                s.Velocity.Y = 0;
                            s.Grounded = true;
                            standing = c;
                            standSeg = p.Seg;
                            gripUp = gn;
                            continue;
                        }
                    }
                    lev.Out(ref s); // (the steep board works in the world: its feet go onto the face in the part's own frame)
                    var steep = frame && ride == null && s.RideAir == 0 && ConstructRide.SteepBoard(c, ref s, centre, half, lf, qW, tW, upLocal);
                    lev.In(ref s);
                    if (steep)
                    {
                        // Onto a face that leans too far to walk on in the world but is the construct's own up: its frame makes it level.
                        standing = c;
                        standSeg = p.Seg;
                        faceUp = ConstructRide.LastFace;
                        gripUp = grip ? faceUp : Vector3.Zero;
                        continue;
                    }
                    if (wc.Y + wh.Y <= s.Position.Y + 0.06f)
                        continue; // (below the feet: walking over it, onto the next step or the next slab of a floor, never pushes)
                    var pushed = false;
                    for (var h = 0; h < 3 && !pushed; h++)
                    {
                        var probe = feet + new Vector3(0, 0.3f + h * (height - 0.5f) * 0.5f, 0);
                        var lp = Vector3.Transform(probe - t, iq);
                        var closest = Vector3.Clamp(lp, centre - half, centre + half);
                        var wclosest = t + Vector3.Transform(closest, q);
                        var dx = probe.X - wclosest.X;
                        var dz = probe.Z - wclosest.Z;
                        var d2 = dx * dx + dz * dz;
                        if (d2 >= World.BodyRadius * World.BodyRadius)
                            continue;
                        // A tilted top still under the feet where the disc meets it (it comes up out of the ground further on) doesn't push.
                        if (upLocal.Y < 0.9995f && TopAt(Vector3.Transform(wclosest - t, iq), centre, half, upLocal, t, q, feet) is { } under && under <= feet.Y + 0.06f)
                            continue;
                        var inside = Vector3.DistanceSquared(closest, lp) < 1e-8f;
                        // Straight under it (a ceiling, a roof, a lintel): it stops the head. Never out sideways through the walls of a hull.
                        if (!inside && wclosest.Y > probe.Y + 0.01f && (c == ride || c.Anchored || c.Asleep || c.Vel.LengthSquared() < 1f))
                        {
                            if (!s.Grounded)
                                s.Position.Y = MathF.Min(s.Position.Y, wclosest.Y - height);
                            if (s.Velocity.Y > 0)
                                s.Velocity.Y = 0;
                            pushed = true;
                            continue;
                        }
                        float nx, nz, depth;
                        if (inside || d2 < 1e-8f)
                        {
                            // Inside: out the nearest side, horizontally.
                            var rel = lp - centre;
                            var o = half - Vector3.Abs(rel);
                            var ln = o.X < o.Z ? new Vector3(MathF.Sign(rel.X) is var sx && sx == 0 ? 1 : sx, 0, 0) : new Vector3(0, 0, MathF.Sign(rel.Z) is var sz && sz == 0 ? 1 : sz);
                            var wn = Vector3.Transform(ln, q);
                            var len = MathF.Sqrt(wn.X * wn.X + wn.Z * wn.Z);
                            if (len < 1e-3f)
                                continue;
                            nx = wn.X / len;
                            nz = wn.Z / len;
                            depth = MathF.Min(o.X < o.Z ? o.X : o.Z, 0.5f) + World.BodyRadius;
                        }
                        else
                        {
                            var d = MathF.Sqrt(d2);
                            nx = dx / d;
                            nz = dz / d;
                            depth = World.BodyRadius - d;
                        }
                        var vn = s.Velocity.X * nx + s.Velocity.Z * nz;
                        // A moving part (a car, a swinging arm) shoves the player along with it, and hits them as hard as it
                        // closes on them (in the frame they ride, if any: the walls of the truck bed they stand in don't
                        // move for them). The player's own speed into it never counts (running into a parked car is no
                        // impact); moving away with it takes the speed off (ba01's gentle sides: jogging alongside is safe).
                        var wcW = lev.Back(wclosest);
                        var pv = c == ride ? lev.Vec(c.SegPointVel(p.Seg, wcW) - c.SegPointVel(s.RideSeg, wcW))
                            : lev.Vec(c.MovePointVel(wcW) + c.SegPointVel(p.Seg, wcW)) - rideVel;
                        var pn = pv.X * nx + pv.Z * nz;
                        // Assist 2: jumping into a construct's ledge (up to a vault's reach) climbs onto it, in its frame.
                        if (s.Velocity.Y > 1f && pn - vn > 0.5f && Vault(c, i, upLocal, centre, half, t, q, wclosest, nx, nz, ref s, height, lev, frame))
                        {
                            LastHitSpeed = 0;
                            LastHitBody = null;
                            return c;
                        }
                        s.Position.X += nx * depth;
                        s.Position.Z += nz * depth;
                        var hit = pn - MathF.Max(0, vn);
                        if (hit > LastHitSpeed)
                        {
                            LastHitSpeed = hit;
                            LastHitMass = c.Mass;
                            LastHitVel = lev.BackVec(pv);
                            LastHitNormal = lev.BackVec(new Vector3(nx, 0, nz));
                            LastHitBody = c;
                        }
                        if (vn < pn && pn > 0)
                        {
                            s.Velocity.X += (pn - vn) * nx;
                            s.Velocity.Z += (pn - vn) * nz;
                        }
                        else if (vn < 0)
                        {
                            s.Velocity.X -= vn * nx;
                            s.Velocity.Z -= vn * nz;
                        }
                        pushed = true;
                        if (pushDoors && p.Seg > 0)
                            PushJoint(c, p.Seg, wcW, lev.BackVec(new Vector3(-nx, 0, -nz)) * MathF.Max(1.5f, -vn));
                    }
                }
            }
            lev.Out(ref s);
            SkinBlock(c, candidates, ref s, height, feetUp, ref standing, ref standSeg); // (the skin's own contacts measure along the planet's up in the world)
            lev.In(ref s);
        }
        lev.Out(ref s);
        // Into (or out of) the ride frame: standing on a part rides its segment; off every surface, a jump stays in the
        // frame inside the construct's bounds, else they leave it with its momentum (ConstructRide.cs).
        ConstructRide.End(ref s, ride, standing, standSeg, gripUp, faceUp, frame);
        return standing;
    }

    private readonly List<ContactShape> _skinShapes = new(256);
    private byte[] _skinSegs = new byte[256]; // (each skin triangle's segment: what a player landing on it stands on)

    /// <summary>
    /// A ship's skin (its parts' "hull" shapes: ConstructHulls) against a player outside its frame: they land on its plates (and
    /// stand on them: then <see cref="ConstructRide.End"/> takes them into its frame, where ConstructRideMove.Gather meets the
    /// plates as triangles) and are pushed out of its sides, where the boxes above meet only the rooms metres inside it.
    /// <paramref name="candidates"/>: the body's parts near the player, in <see cref="_partHits"/>.
    /// </summary>
    private void SkinBlock(Construct c, int candidates, ref MoveState s, float height, Vector3 up, ref Construct? standing, ref int standSeg)
    {
        var any = false;
        for (var ci = 0; ci < candidates && !any; ci++)
            any = c.Parts[_partHits[ci]].D.HasSkin;
        if (!any)
            return; // (no skin near: every body but a ship's)
        var r = World.BodyRadius;
        var step = s.Velocity * World.TickDt;
        var from = s.Position - step; // (where this tick's move started: a fall faster than a plate is thick still meets it)
        var lo = Vector3.Min(from, s.Position) - new Vector3(r + height + 0.2f);
        var hi = Vector3.Max(from, s.Position) + new Vector3(r + height + 0.2f);
        var shapes = _skinShapes;
        shapes.Clear();
        for (var ci = 0; ci < candidates; ci++)
        {
            var i = _partHits[ci];
            ref var p = ref c.Parts[i];
            if (!p.D.HasSkin || p.Broken)
                continue;
            c.WorldFrame(p.Seg, out var q, out var t);
            var first = shapes.Count;
            ConstructRide.AddSkin(shapes, c, i, q, t, lo, hi, c.Id, p.Seg);
            if (_skinSegs.Length < shapes.Count)
                Array.Resize(ref _skinSegs, Math.Max(shapes.Count, _skinSegs.Length * 2));
            for (var k = first; k < shapes.Count; k++)
                _skinSegs[k] = p.Seg;
        }
        if (shapes.Count == 0)
            return;
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(shapes);
        var core = up * (height - 2 * r);
        // Coming down onto it: the move cast along its way, stopped where it first meets a plate it can stand on.
        if (Vector3.Dot(step, up) < 0 && step.LengthSquared() > 1e-8f)
        {
            var len = step.Length();
            var dir = step / len;
            var a = from + up * r;
            if (CapsuleContact.Cast(span, a, a + core, r, dir, len, out var toi, out var n, out _, out var hit) && Vector3.Dot(n, up) >= World.MinWalkNormalY)
            {
                s.Position = from + dir * toi;
                Stand(c, _skinSegs[hit], ref s, up, ref standing, ref standSeg);
                return;
            }
        }
        var push = CapsuleContact.Depenetrate(span, s.Position + up * r, s.Position + up * r + core, r, 4, out _);
        if (push == Vector3.Zero)
        {
            // Stood on it last tick: still on it if a plate is just under the feet.
            if (s.Grounded || Vector3.Dot(s.Velocity, up) > 0.5f)
                return;
            var a = s.Position + up * r;
            if (CapsuleContact.Cast(span, a, a + core, r, -up, 0.06f, out var toi, out var n, out _, out var hit) && Vector3.Dot(n, up) >= World.MinWalkNormalY)
            {
                s.Position -= up * toi;
                Stand(c, _skinSegs[hit], ref s, up, ref standing, ref standSeg);
            }
            return;
        }
        var lift = Vector3.Dot(push, up);
        if (lift >= World.MinWalkNormalY * push.Length())
        {
            s.Position += push; // (on top of a plate)
            Stand(c, StoodSeg(span, s.Position, up), ref s, up, ref standing, ref standSeg);
            return;
        }
        // Into its side: out sideways (never down through the floor they stand on), the speed into it gone.
        if (s.Grounded && lift < 0)
            push -= up * lift;
        s.Position += push;
        var pl = push.Length();
        if (pl > 1e-6f)
        {
            var pn = push / pl;
            var vn = Vector3.Dot(s.Velocity, pn);
            if (vn < 0)
                s.Velocity -= pn * vn;
        }
    }

    /// <summary>The segment of the skin triangle nearest under the feet (just pushed up onto it).</summary>
    private int StoodSeg(ReadOnlySpan<ContactShape> span, Vector3 feet, Vector3 up)
    {
        var best = 0;
        var bd = float.MaxValue;
        var r = World.BodyRadius;
        for (var k = 0; k < span.Length; k++)
        {
            var d = CapsuleContact.Separation(span[k], feet + up * r, feet + up * r, r, out _, out _);
            if (d < bd)
            {
                bd = d;
                best = _skinSegs[k];
            }
        }
        return best;
    }

    private static void Stand(Construct c, int seg, ref MoveState s, Vector3 up, ref Construct? standing, ref int standSeg)
    {
        var vu = Vector3.Dot(s.Velocity, up);
        if (vu < 0)
            s.Velocity -= up * vu;
        s.Grounded = true;
        if (standing == null)
        {
            standing = c;
            standSeg = seg;
        }
    }

    private static Vector3 GripAxis(int ax, int sign)
    {
        var v = Vector3.Zero;
        v[ax] = sign;
        return v;
    }

    /// <summary>
    /// Boarding assist 2's vault: the top of the box just hit (a ledge up to <see cref="ConstructRide.VaultReach"/> above the
    /// feet, room to stand on it) becomes a short climb in the construct's frame. False when there is no such ledge.
    /// </summary>
    private static bool Vault(Construct c, int part, Vector3 upLocal, Vector3 centre, Vector3 half, Vector3 t, Quaternion q, Vector3 wclosest, float nx, float nz, ref MoveState s, float height, in Levelled lev, bool frame = false)
    {
        if (s.RideClimb > 0 || !ConstructRide.TopFace(upLocal, out var ax, out var sign))
            return false;
        // A body's radius in from the edge it was pushed off, on the top face.
        var target = wclosest - new Vector3(nx, 0, nz) * (World.BodyRadius + 0.1f);
        var iq = Quaternion.Conjugate(q);
        var lt = Vector3.Transform(target - t, iq);
        for (var a = 0; a < 3; a++)
            if (a != ax && MathF.Abs(lt[a] - centre[a]) > half[a] + 0.02f)
                return false; // (too narrow a ledge to stand on)
        lt[ax] = centre[ax] + sign * half[ax];
        var at = t + Vector3.Transform(lt, q);
        var rise = at.Y - s.Position.Y;
        if (rise < 0.15f || rise > ConstructRide.VaultReach || ConstructRide.BlockedOn(c, part, lev.Back(at), height))
            return false;
        lev.Out(ref s); // (the climb is in the world: BlockPlayer returns straight after)
        ConstructRide.StartClimb(ref s, c, c.Parts[part].Seg, lev.Back(at + new Vector3(0, 0.02f, 0)), ConstructRide.ClimbTicks(rise), frame);
        return true;
    }

    /// <summary>The box's top surface height over the feet (world y), when the box is upright and the feet are over it.</summary>
    private static float? TopAt(Vector3 lf, Vector3 centre, Vector3 half, Vector3 upLocal, Vector3 t, Quaternion q, Vector3 feet, float margin = 0.05f)
    {
        // Upright enough boxes only: the box's local axis nearest world up.
        var ax = MathF.Abs(upLocal.X) > MathF.Abs(upLocal.Y) ? (MathF.Abs(upLocal.X) > MathF.Abs(upLocal.Z) ? 0 : 2) : (MathF.Abs(upLocal.Y) > MathF.Abs(upLocal.Z) ? 1 : 2);
        var sign = upLocal[ax] > 0 ? 1 : -1;
        if (MathF.Abs(upLocal[ax]) < 0.7f)
            return null;
        // Over the box (the feet's centre within the top face, a little inside the edge).
        for (var a = 0; a < 3; a++)
            if (a != ax && MathF.Abs(lf[a] - centre[a]) > half[a] + margin)
                return null;
        var topLocal = lf;
        topLocal[ax] = centre[ax] + sign * half[ax];
        return (t + Vector3.Transform(topLocal, q)).Y;
    }

    /// <summary>Wall chunks lost (the self-test reads it).</summary>
    public int ChunksLost;

    /// <summary>
    /// A part with damage stages ("damaged" in its file: a wall) dropped below a stage's share of its health: it turns
    /// into that stage in place (the same sockets, so every link stays; fewer boxes: a chunk is gone), and on through any
    /// later stage it is already below. The structure goes out again (the part's id is in it): no wire change.
    /// </summary>
    private void LoseChunk(Construct c, int part)
    {
        ref var p = ref c.Parts[part];
        for (var guard = 0; guard < 8; guard++)
        {
            var d = p.D;
            if (d.DamagedTo < 0 || p.Health >= d.DamagedBelow * d.Health)
                break;
            p.Def = (ushort)d.DamagedTo;
            ChunksLost++;
            Events.Add($"construct {c.Id}: {d.Name} lost a chunk");
        }
        c.Dirty = true;
        StructureDirty.Add(c.Id);
    }

    /// <summary>A push on a hinged segment at a world point: the joint picks up some swing.</summary>
    public static void PushJoint(Construct c, int seg, Vector3 at, Vector3 push)
    {
        if (seg <= 0 || seg > c.JointCount)
            return;
        ref var j = ref c.Joints[seg - 1];
        if (j.Motorised || j.Locked || j.Freeform)
            return; // a motor holds its joint, and a lock its hinge (a freeform weld has none)
        if (!ConstructDoor.PushOpens(c, in j))
            return; // (the hinge is set not to swing, or a wire says so)
        if (j.Type == JointType.Flex)
        {
            PushFlex(c, seg, at, push);
            return;
        }
        c.WorldFrame(j.ParentSeg, out var q, out var t);
        var axis = Vector3.Transform(j.Axis, q);
        if (j.Slides)
        {
            j.Vel = Math.Clamp(j.Vel + Vector3.Dot(push, axis) * 0.15f, -4f, 4f); // (a free slider rolls along with it)
            c.Wake();
            return;
        }
        var pivot = t + Vector3.Transform(j.Pivot, q);
        var r = at - pivot;
        var torque = Vector3.Dot(Vector3.Cross(r, push), axis);
        var lever = MathF.Max(0.3f, (r - axis * Vector3.Dot(r, axis)).Length());
        j.Vel = Math.Clamp(j.Vel + torque / (lever * lever) * 0.15f, -4f, 4f);
        j.Open = j.Angle + j.Vel * 0.3f is var guess && MathF.Abs(guess) > 0.4f; // a pushed door stays where it was pushed to
        c.Wake();
    }

    /// <summary>
    /// The ground under (x, z): the first thing a ray from high above hits. On a planetoid map (its centre at the origin,
    /// so its ground is kilometres up) it is the ground under (x, its top, z): use the overload with a point near the
    /// spot anywhere else on the sphere.
    /// </summary>
    public static Vector3 Ground(IWorldQuery q, float x, float z)
    {
        if (World.Map.Planetoid is { } pl)
            return Ground(q, new Vector3(x, pl.Center.Y + (float)pl.Radius, z));
        const float top = 60f;
        var d = q.Raycast(new Vector3(x, top, z), -Vector3.UnitY, top + 20f, QueryFilter.All);
        return new Vector3(x, top - d, z);
    }

    /// <summary>
    /// The ground under a point near it: on a planetoid, the first thing a ray from high above hits along the local up
    /// (towards the centre); elsewhere the ground under its (x, z).
    /// </summary>
    public static Vector3 Ground(IWorldQuery q, Vector3 near)
    {
        if (World.Map.Planetoid is not { } pl)
            return Ground(q, near.X, near.Z);
        const float top = 60f;
        var reach = top + 20f;
        var g = pl.GroundUnder(near);
        var rel = g - pl.Center;
        var up = rel.LengthSquared() > 1e-6f ? Vector3.Normalize(rel) : Vector3.UnitY;
        var from = g + up * top;
        // Under a roof in dug ground (a cave, a tunnel, under the world's top there): the ray starts under the roof over the point, not
        // 60 m over the floor, which lands on the top over the cave (run 7: a blueprint asked for in a cave came down 26 m over the player).
        var nd = (near - pl.Center).Length();
        var lifted = near + up * 1f; // (a probe a little into a slope or a floor)
        if (nd > 1e-3f && nd < pl.SurfaceRadius(up, out _) - 1.5f && pl.Altitude(lifted) > 0f)
        {
            var roof = q.Raycast(lifted, up, top, QueryFilter.All);
            from = lifted + up * MathF.Max(0f, MathF.Min(roof, top) - 0.05f);
            reach = Vector3.Distance(from, g) + 20f;
        }
        var d = q.Raycast(from, -up, reach, QueryFilter.All);
        return d < reach - 0.01f ? from - up * d : g; // (nothing hit: the ground itself)
    }

    /// <summary>A sandbox map's starting constructs and loose parts (server, at the start of a match).</summary>
    public void Populate(SandboxMap s, IWorldQuery q)
    {
        PowerRequired = s.PowerRequired;
        var spawned = new List<Construct?>(s.Constructs.Count);
        foreach (var sp in s.Constructs)
            spawned.Add(ConstructBuild.FindBlueprint(sp.Blueprint) is { } bp ? ConstructBuild.BuildOnGround(this, bp, Ground(q, sp.X, sp.Z), sp.Yaw, out _) : null);
        LinkSpawned(s, spawned); // (the map's couplings and wires between its constructs)
        foreach (var l in s.Loose)
            if (ConstructParts.Find(l.Part) is { } def)
                ConstructBuild.PlaceNew(this, def, Ground(q, l.X, l.Z), l.Yaw);
    }

    /// <summary>
    /// Debris expiry (server, every half second or so): a wreck (a piece cut off, or a part broken off) goes once no player
    /// has been within <paramref name="near"/> metres of it and nobody has been salvaging it for <paramref name="seconds"/>
    /// (0: never). Built constructs and loose parts set down by players never expire. Returns how many went.
    /// </summary>
    public int ExpireDebris(double now, float seconds, float near, ConstructEdits edits)
    {
        if (seconds <= 0)
            return 0;
        // Being salvaged (or anything else being taken off it): kept.
        var hands = edits.Hands;
        for (var pid = 0; pid < hands.Length; pid++)
            if (hands[pid].Edit == EditKind.Remove && Get(hands[pid].Body) is { } busy)
                busy.IdleSince = now;
        var gone = 0;
        var near2 = near * near;
        for (var i = Bodies.Count - 1; i >= 0; i--)
        {
            var c = Bodies[i];
            if (!c.Wreck || c.Plans != null)
                continue; // (a part-built wreck was placed on purpose: ConstructPlans.cs)
            if (c.IdleSince < 0)
                c.IdleSince = now;
            var com = c.WorldCom;
            var reach = near + c.Radius;
            for (var k = 0; k < PlayerSpotCount; k++)
                if (Vector3.DistanceSquared(PlayerSpots[k], com) <= MathF.Max(near2, reach * reach))
                {
                    c.IdleSince = now;
                    break;
                }
            if (now - c.IdleSince < seconds)
                continue;
            if (ConstructShellPod.HoldsAny(c))
            {
                c.IdleSince = now; // (a wreck with a robot shell docked in it stays: ConstructShellPod.cs)
                continue;
            }
            Events.Add($"wreck {c.Id} ({c.PartCount} part(s)) cleared away after {seconds:0} s alone");
            Remove(c);
            gone++;
        }
        return gone;
    }

    /// <summary>One tick: the links between constructs, power, the logic (every construct in list order, every part in index order), physics, then anything that fell out of the world goes.</summary>
    /// <summary>
    /// The strength model's optional overload damage (a joint part's "overloadDamage", 0 on every shipped part: the
    /// developer's open question): what a joint owes from being held past its rating is taken off its part, a whole hp at a
    /// time, raw (armour doesn't stop strain). One part a construct a tick, since a part that breaks changes its joints.
    /// </summary>
    private void OverloadDamage()
    {
        for (var i = Bodies.Count - 1; i >= 0; i--)
        {
            var c = Bodies[i];
            for (var j = 0; j < c.JointCount; j++)
            {
                ref var jt = ref c.Joints[j];
                if (jt.Strain < 1)
                    continue;
                var hp = MathF.Floor(jt.Strain);
                jt.Strain -= hp;
                DamagePart(c, jt.Hinge, hp, out _, raw: true);
                break;
            }
        }
    }

    /// <summary>Creative (infinite parts): Recyclers work instantly and need no power. The game sets it from the map's rules.</summary>
    public bool CreativeRecycling;
    internal int _sealTicks;
    private int _liftTicks, _roomTicks;
    internal int SealTick;
    private int _spillFxAt;

    /// <summary>A splash where an open volume pours (a world link's spill effect, at most twice a second).</summary>
    internal void SpillFx(Construct c, Vector3 at)
    {
        if (_snapCount >= _snaps.Length || SealTick - _spillFxAt < 2)
            return;
        _spillFxAt = SealTick;
        _snaps[_snapCount++] = new CFireEvent { Kind = CFireKind.LinkSnap, Body = c.Id, Part = (ushort)RouteType.Pipe, At = at };
    }

    /// <summary>A creative world: endless parts (Game.SandboxShareRules sets it for every system that asks).</summary>
    public bool Creative => CreativeRecycling;
    public bool StockAll; // a site start's works (an opening's "siteStocked"): its silos and bunkers come full in survival too (ConstructBuild.SetConfig)
    public bool PlayerBuild; // a Building Station fits a step: a player's build, whose stores come empty in survival (ConstructBuild.SetConfig)

    public int RecyclerTicks;
    public int HoistTicks; // (ConstructHoists.cs: ticks to the hoists' next look)

    /// <summary>The world's raw resources (the game sets it from the map; null: gathering modules idle).</summary>
    public ResourceField? Resources;

    public int GatherTicks;

    /// <summary>Ticks since the refining step (ConstructRefining.cs).</summary>
    public int RefineTicks;
    public int GrowTicks; // ConstructGrowing's step count

    /// <summary>Takes a scoop out of the ground for a working drill and returns the columns it changed (the game's hook; null: drills dig no hole).</summary>
    public Func<DigOp, int>? DrillDig;

    /// <summary>The drill kit's bores under way, by head (server only; ConstructDrillRig.cs).</summary>
    public readonly Dictionary<long, ConstructDrillRig.Bore> DrillBores = new();
    public readonly Dictionary<long, ConstructDrillRig.Pieces> DrillPieces = new(); // (each head's own pieces: ConstructDrillRig.PiecesOf)
    public int DrillPrune; // gather steps, for ConstructDrillRig.Prune

    /// <summary>Scoops drills took in this gather step (<see cref="DrillShaft.MaxScoopsPerStep"/>).</summary>
    public int ScoopsThisStep;

    /// <summary>Trees felled since the game last sent them (ConstructGatherer.cs).</summary>
    public readonly List<uint> FelledTrees = new(16);

    /// <summary>Server: trees grown back since the clients were last told (GameResources.cs).</summary>
    public readonly List<uint> GrownTrees = new(16);

    /// <summary>The physics' time in all (ms; a tool reads and clears it).</summary>
    public double PhysicsMs;

    /// <summary>Server: where the people are this tick (the game sets them; a tool too): far NPC bodies step on a coarser rate (ConstructFar.cs). 0: off.</summary>
    public readonly Vector3[] People = new Vector3[64];
    public int PeopleCount;

    /// <summary>Seconds of world steps so far (reentry heat's clock: ConstructHeat.cs).</summary>
    public double HeatClock;

    public void Step(IWorldQuery query, float dt)
    {
        _stepAt = System.Diagnostics.Stopwatch.GetTimestamp();
        _partTally = -1; // (counted again when next asked)
        var perf = Perf.Measure(PerfArea.ConstructLogic); // the perf window's areas (Source/Perf): off, a bool test each
        var part = Perf.Measure(PerfArea.CLinks);
        StepLinks(); // couplings and wires between constructs (ConstructLinks.cs): resolved, broken when apart, their values
        StepHydraulics(); // (the circuits, a few times a second: ConstructHydraulics.cs)
        StepNoCollide(); // no-collide pairs (ConstructNoCollide.cs): each finds its parts, or goes
        StepConnectors(query); // ropes and springs (ConstructConnectors.cs): resolved, snapped when overloaded, what they hold woken
        StepWorldLinks(query, dt, Hands); // world links and hoses (WorldLinks.cs, ConstructHoses.cs): resolved, snapped when a free construct moves, their flow
        StepPart(0);
        ConstructFar.Mark(this); // (far NPC bodies and grounded bases: their logic, power and physics on a coarser rate)
        ConstructBaseSleep.Step(this); // (far grounded bases with nothing changing: their logic, power and Loader Arms asleep)
        part.Dispose();
        AllocProfile.Mark("c: power");
        foreach (var c in Bodies)
        {
            part = Perf.Measure(PerfArea.CPower);
            if (ConstructFar.LogicDue(c))
                ConstructPower.Step(this, c, c.FarLogic > 1 ? dt * c.FarLogic : dt);
            part.Dispose();
            part = Perf.Measure(PerfArea.CRoutes);
            ConstructRoutes.Step(this, c, dt); // (routed links: leaks, sparks, chutes)
            part.Dispose();
            part = Perf.Measure(PerfArea.CPower);
            if (c.FluidLoadChanged)
            {
                c.FluidLoadChanged = false;
                LoadChanged = true; // (a Tank Volume's contents weigh)
            }
            if (c.StoreNetKey != c.StoreNetSeen)
            {
                c.StoreNetSeen = c.StoreNetKey; // (its stores or chutes changed: the beacons' networks are worked out again, at most at their step's rate)
                Beacons.Dirty = true;
            }
            ConstructDrive.ShiftKeys(c); // (the driver's R and sprint, before the logic step clears the seats' keys)
            part.Dispose();
        }
        StepPart(1);
        part = Perf.Measure(PerfArea.CWeapons);
        AllocProfile.Mark("c: weapons");
        ConstructWeapons.Step(this, query, dt); // (before the logic: a gun's wires carry last tick's values, its gunner's keys this tick's)
        AllocProfile.Mark("c: break-up");
        ConstructBreakUp.Step(this, ++BreakTicks); // (big bodies hurt this tick: does one snap where its structure was shot away? ConstructBreakUp.cs)
        AllocProfile.Mark("c: bores");
        ConstructBores.Step(this, BreakTicks); // (the holes this fifth of a second's bores cut: ConstructBores.Cut)
        part.Dispose();
        StepPart(2);
        part = Perf.Measure(PerfArea.CLinks);
        FlushSnaps(); // (world links that tore off this tick: WorldLinks.cs)
        part.Dispose();
        part = Perf.Measure(PerfArea.CLogicBlocks);
        RadioGather(); // (the wireless senders this tick: ConstructRadio.cs)
        AllocProfile.Mark("c: logic");
        foreach (var c in Bodies)
            if (ConstructFar.LogicDue(c))
                ConstructLogic.Step(this, c, c.FarLogic > 1 ? dt * c.FarLogic : dt);
        part.Dispose();
        StepPart(3);
        part = Perf.Measure(PerfArea.CDoors);
        AllocProfile.Mark("c: doors");
        ConstructBoost.Separate(this); // (decouplers that fired: bodies change only out here)
        ConstructOrdnance.Release(this, query); // (bomb racks that let go: the same)
        ConstructBlastCharges.Fire(this); // (Blast Charges whose input rose: the same; down their drill holes)
        ConstructHoists.Step(this); // (reload hoists move a weapon from their magazines onto their launchers, a few times a second)
        ConstructLauncher.Step(this, dt); // (catapults and arrestor gear, on the logic's signals: ConstructLauncher.cs)
        ConstructDoors.Step(this); // (event doors: the wired ones' edges and the moving ones, nothing for an idle door)
        ConstructRide.SpawnIntoMotion(this); // (bodies made since the last step: into the motion of the frame they were made in)
        ConstructRide.BeforePhysics(this); // (each body's acceleration: riders thrown off by a crash)
        part.Dispose();
        perf.Dispose();
        StepPart(4);
        perf = Perf.Measure(PerfArea.ConstructPhysics);
        var p0 = System.Diagnostics.Stopwatch.GetTimestamp();
        ConstructSlowTick.Begin();
        AllocProfile.Mark("c: physics");
        ConstructFrames.LocalMark(this); // (the riders of ships out of the bubble whose islands are solved in their ships' coordinates: ConstructFramesLocal.cs)
        ConstructFar.Physics(this, query, dt); // (every body, or the near ones then the far ones whose turn it is: ConstructFar.cs)
        ConstructFrames.LocalStep(this, query, dt); // (then those islands, each in its ship's coordinates)
        var r0 = System.Diagnostics.Stopwatch.GetTimestamp();
        AllocProfile.Mark("c: rails");
        using (Perf.Measure(PerfArea.CPhysRails))
            ConstructRails.Step(this, query, dt); // (free bodies falling alone round a planet, out of the physics: ConstructRails.cs)
        if (Perf.On)
            PerfBodies.Ticks++; // (the F9 window's costliest bodies: their physics per tick)
        var p1 = System.Diagnostics.Stopwatch.GetTimestamp();
        PhysicsMs += (p1 - p0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        ConstructSlowTick.End(this, p0, r0, p1);
        AllocProfile.Mark("c: overload damage");
        OverloadDamage();
        AllocProfile.Mark("c: reentry heat");
        HeatClock += dt;
        ReentryHeat.ServerStep(this, HeatClock, dt, BreakTicks); // (design bodies' heat, worn cladding and burnt hulls: ConstructHeat.cs)
        AllocProfile.Mark("c: after physics");
        StepPart(5);
        perf.Dispose();
        perf = Perf.Measure(PerfArea.Production);
        part = Perf.Measure(PerfArea.PRaw);
        AllocProfile.Mark("machines: ConstructRecycler");
        ConstructRecycler.Step(this); // (Recyclers take in wrecked parts left in their intakes and give back materials)
        AllocProfile.Mark("machines: ConstructGatherer");
        ConstructGatherer.Step(this); // (Saw and Drill Modules gather into their bins)
        AllocProfile.Mark("machines: ConstructScoops");
        ConstructScoops.Step(this, query, dt); // (scoops dig where they are really pushed in, and pour when tipped)
        StepFells(query); // (trees heavy bodies drove into this tick: ConstructFelling.cs)
        AllocProfile.Mark("machines: ConstructRefining");
        ConstructRefining.Step(this); // (Smelters and Sawmills turn their inputs into their outputs)
        AllocProfile.Mark("machines: ConstructGrowing");
        ConstructGrowing.Step(this); // (grow beds grow produce on the water aboard)
        part.Dispose();
        part = Perf.Measure(PerfArea.PAssembly);
        AllocProfile.Mark("machines: ConstructAssembling");
        ConstructAssembling.Step(this, query); // (Assemblers build parts from what they were fed)
        part.Dispose();
        part = Perf.Measure(PerfArea.PExtruders);
        AllocProfile.Mark("machines: ConstructExtruder");
        using (Perf.Measure(PerfArea.PExtruder))
            ConstructExtruder.Step(this, query); // (Extruders and Wheel Formers grow their pieces and cut them off)
        part.Dispose();
        part = Perf.Measure(PerfArea.PConveyors);
        AllocProfile.Mark("machines: ConstructConveyor");
        ConstructConveyor.Step(this, query); // (pieces ride their conveyors to the racks: only bodies with riders)
        AllocProfile.Mark("machines: BulkBelts");
        BulkBelts.Step(this); // (bulk rides its belts in runs: only bodies with belts)
        AllocProfile.Mark("machines: ConstructStockpiles");
        ConstructStockpiles.Step(this, query); // (Stacker Heads drop onto Stockpile Pads, and a pad's lamps light while it changes: only bodies with pieces)
        part.Dispose();
        part = Perf.Measure(PerfArea.PAssembly);
        AllocProfile.Mark("machines: ConstructCrafting");
        ConstructCrafting.Step(this); // (Crafting Terminals fetch and order: 2 Hz, only bodies with open orders)
        part.Dispose();
        part = Perf.Measure(PerfArea.PStations);
        AllocProfile.Mark("machines: ConstructStation");
        ConstructStation.Step(this); // (Building Stations cost, order and fit: only bodies whose stations have a job)
        part.Dispose();
        part = Perf.Measure(PerfArea.PLogistics);
        AllocProfile.Mark("machines: LinkedLogistics");
        LinkedLogistics.Step(this); // (link ends, remote lines, Cargo Docks, routes and Dispatchers: linked-logistics.md; once a second)
        part.Dispose();
        part = Perf.Measure(PerfArea.PStations);
        AllocProfile.Mark("machines: ConstructLifters");
        ConstructLifters.Step(this, query); // (Loader Arms fit parts at the stations they reach and carry between points: lifters phase 4)
        part.Dispose();
        part = Perf.Measure(PerfArea.PExtruders);
        AllocProfile.Mark("machines: ConstructPress");
        using (Perf.Measure(PerfArea.PPress))
            ConstructPress.Step(this, query); // (Presses and Die Lathes take pieces in and stamp)
        part.Dispose();
        part = Perf.Measure(PerfArea.PRaw);
        AllocProfile.Mark("machines: ConstructBakeOven");
        ConstructBakeOven.Step(this); // (Bake Ovens: the group on the bed, the hood's cycle, the crush and burn boxes)
        part.Dispose();
        part = Perf.Measure(PerfArea.PAssembly);
        AllocProfile.Mark("machines: ProductionLines");
        ProductionLines.Step(this); // (Line Consoles: their Alarm and Running outputs, a new Start, Stop after; 10 Hz)
        part.Dispose();
        part = Perf.Measure(PerfArea.PLogistics);
        AllocProfile.Mark("machines: Beacons");
        Beacons.Step(this); // (Inventory Beacons: their networks, when something changed, and whether they are on)
        part.Dispose();
        part = Perf.Measure(PerfArea.PSeals);
        AllocProfile.Mark("machines: ConstructSeal");
        ConstructSeal.Step(this, query, ref _sealTicks, server: true);
        AllocProfile.Mark("machines: ConstructLift");
        ConstructLift.Step(this, query, ref _liftTicks); // (the gas in lift cells, burners, what wakes a craft asleep)
        AllocProfile.Mark("machines: ShipRooms");
        ShipRooms.Step(this, ref _roomTicks); // (a design's compartments: venting, life support, cycling doors)
        part.Dispose();
        part = Perf.Measure(PerfArea.PCargo);
        AllocProfile.Mark("after: LoadStep");
        LoadStep(server: true); // (what the bins hold counts in their bodies' mass: before the cargo step, which reads a carried body's)
        AllocProfile.Mark("after: ModuleCut");
        ModuleCut.Step(this); // (module sockets' cutting rings burn their wells: ModuleCut.cs)
        AllocProfile.Mark("after: ModuleFitters");
        ModuleFitters.Step(this); // (Module Fitters weld modules on and cut them off: ConstructModuleFitters.cs)
        AllocProfile.Mark("after: Breach");
        ConstructBreach.Step(this); // (boarding craft's hull grapples take hold or let go, their cutters burn: before the cargo step, which carries what they hold)
        AllocProfile.Mark("after: Cargo");
        ConstructCargo.Step(this); // (what frozen cargo volumes carry follows them; what entered is caught, what left is let go)
        AllocProfile.Mark("after: Frames.After");
        ConstructFrames.After(this, posed: false); // (loose bodies aboard moving constructs: their move through the frame taken, placed by its new pose: ConstructFrames.cs)
        part.Dispose();
        StepPart(6);
        perf.Dispose();
        AllocProfile.Mark("after: Gravity.Refresh");
        ConstructGravity.Refresh(this); // (gravity wells and generators as they are now: ConstructGravity.cs)
        for (var i = Bodies.Count - 1; i >= 0; i--)
        {
            Bodies[i].RecoilCount = 0; // (recoil on a body the step didn't simulate is dropped, never kept for later)
            if (FellOut(Bodies[i].Pos, query))
            {
                Events.Add($"construct {Bodies[i].Id} fell out of the world");
                Remove(Bodies[i]);
            }
        }
        GridMoved(); // (the awake bodies moved: the broadphase is rebuilt at its next query)
        StepPart(7);
    }

    /// <summary>Where the step's time goes (ms in all; a tool reads and clears it): links, power and routes, weapons, logic, doors and launchers,
    /// physics, machines, the rest.</summary>
    public readonly double[] StepMs = new double[8];
    private long _stepAt;

    private void StepPart(int k)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (k > 0)
            StepMs[k] += (now - _stepAt) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _stepAt = now;
    }
}

/// <summary>
/// The frame <see cref="ConstructWorld.BlockPlayer"/> meets construct boxes in: turned round the feet so the planet's up there is +Y, so
/// its tops, steps and ceilings (world y in that frame) are the planet's. Off (nothing turns, one compare) where up is +Y: every flat map.
/// </summary>
public readonly struct Levelled
{
    public readonly bool On;
    private readonly Quaternion _q, _back;
    private readonly Vector3 _pivot;

    public Levelled(Vector3 pivot, Vector3 up)
    {
        On = up != Vector3.UnitY && up.LengthSquared() > 0.5f;
        _pivot = pivot;
        _q = On ? ConstructRide.TurnBetween(Vector3.Normalize(up), Vector3.UnitY) : Quaternion.Identity;
        _back = Quaternion.Conjugate(_q);
    }

    /// <summary>A world point in the levelled frame.</summary>
    public Vector3 Point(Vector3 world) => On ? _pivot + Vector3.Transform(world - _pivot, _q) : world;

    /// <summary>A levelled point back in the world.</summary>
    public Vector3 Back(Vector3 levelled) => On ? _pivot + Vector3.Transform(levelled - _pivot, _back) : levelled;

    public Vector3 Vec(Vector3 world) => On ? Vector3.Transform(world, _q) : world;

    public Vector3 BackVec(Vector3 levelled) => On ? Vector3.Transform(levelled, _back) : levelled;

    public Quaternion Turn(Quaternion world) => On ? _q * world : world;

    /// <summary>A mover's feet and velocity into the levelled frame.</summary>
    public void In(ref MoveState s)
    {
        if (!On)
            return;
        s.Position = Point(s.Position);
        s.Velocity = Vec(s.Velocity);
    }

    /// <summary>And back to the world.</summary>
    public void Out(ref MoveState s)
    {
        if (!On)
            return;
        s.Position = Back(s.Position);
        s.Velocity = BackVec(s.Velocity);
    }
}
