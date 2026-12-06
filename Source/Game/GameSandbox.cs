using System.Numerics;
using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>What a <see cref="Msg.CAct"/> asks for (its first byte).</summary>
public enum CActKind : byte
{
    Tool, // u8 tool
    Attach, // u16 body, u8 part, u8 socket, u8 variant
    PlaceNew, // vec surface point, vec normal, f32 yaw, u8 Rot24 turn, u8 flags (grid, anchor): free placement (protocol 84; before: vec ground, f32 yaw)
    Remove, // u16 body, u8 part
    Cancel,
    Use, // u16 body, u8 part
    Stand,
    Rack, // u16 pick (protocol 90; u8 since 79): 0 the rack's next kind (at the rack); n: part id n - 1 from the debug parts menu, anywhere
    Drop,
    PickUp, // u16 body
    Wire, // u16 body, u8 from part, u8 to part, u16 to body (the linking tool; milestone 2; protocol 83: the to body, 0 the same construct)
    Unwire, // u16 body, u8 part: cut every wire on it
    Setting, // u16 body, u8 part: a logic part's next setting
    SeatKeys, // u8: seated, the fire / aim / reload / roll left / roll right / hook / eject keys held (input readers)
    Blueprint, // u8 blueprint index: the debug parts menu builds it in front of the player (protocol 79)
    SeatLook, // i16: seated, the look's yaw relative to the seat's facing (x pi / 32767), unreliable, up to ~30 Hz (protocol 80)
    Join, // u16 body, u8 part: the welder joins the construct this part touches into this one (protocol 84)
    StoreIn, // u16 body, u8 part, u8 slot: the part in the hands into a storage slot (physical storage; protocol 85)
    TakeStored, // u16 body, u8 part, u8 slot: the stored part into empty hands (protocol 85)
    Bin, // u16 body, u8 part: tip scrap into a bin, or take a load out (protocol 85)
    Stow, // the part in the hands into the backpack (protocol 85)
    Draw, // the next part in the backpack into empty hands (protocol 85)
    Grab, // u16 body, 3 x i16 grab point (body frame, cm): the physics gun takes hold (protocol 88; GameSandboxPhysGun.cs)
    GrabSteer, // u16 distance (cm), 4 x i16 turn relative to the look's yaw: the held thing's distance and turn, unreliable, up to ~30 Hz (protocol 88)
    GrabRelease, // let go of what the physics gun holds (protocol 88)
    GrabFreeze, // freeze what the physics gun holds where it is, and let go (protocol 88)
    UnfreezeAll, // u8 everyone (the host only): unfreeze everything this player froze (protocol 88)
    Configure, // u16 body, u8 n, n x u8 part, u8 m, m x (u8 slot, f32 value): the configure tool sets settings (protocol 89)
    Route, // u16 body, u8 type (protocol 98: the high nibble, a pipe style, is gone), u8 from, u8 from port, u8 parent link (u16 since protocol 487), u8 parent segment, 3 x i16 junction (cm), u8 to, u8 to port, u8 nodes, then each: u8 host part, 3 x i16 (cm): a routed link (protocol 90)
    RouteEdit, // u16 body, u8 op, u8 link (u16 since protocol 487), u8 node, u8 its source, u8 its to, 3 x i16 (cm), u8 host: delete, move a node, repair (protocol 90)
    Spawn, // u8 SbSpawnKind, u8 difficulty, u8 SbLoadKind, u8 its value, u8 zombie mix, u32 count, vec aimed spot: a creative spawn (protocol 92; GameSandboxSpawns.cs)
    ClearSpawns, // every spawned bot and zombie goes (protocol 92)
    Snap, // u8 op (0 undo, 1 quick building off, 2 quick building on, 3 pick: then u16 body, u8 part; 4 take a kind: u16 part id): snappy building (protocol 94; GameSandboxSnap.cs)
    WorldRoute, // u8 type (protocol 98: the high nibble, a pipe style, is gone), u16 from body, u8 from part, u8 from port, u16 to body, u8 to part, u8 to port, u8 nodes, then each: u16 body (0: the world), u8 part, vec (world, or the part's segment rest frame): a world link (protocol 95; board item wl01)
    WorldRouteEdit, // u8 op (delete), u8 link, u16 from body, u8 from part, u16 to body, u8 to part (protocol 95)
    Bench, // u8 kind (0 put, 3 take apart, 6 open, 7 spawn a standard build), u8 slot, u16 length, the build's text: the Gun Workbench (protocol 96; GameSandboxBench.cs)
    FreeformWeld, // u16 body, u8 part, u16 second body, u8 its part: the welder welds the two where they are (protocol 97; board item fw01)
    FreeformCut, // u16 body, u8 part, u8 weld (its joint): the welder cuts a freeform weld's seam free (protocol 97)
    SocketWeld, // u16 piece, u8 part, u8 socket, u16 construct, u8 part, u8 socket (255: a face point), vec face point, u8 its facing, u16 angle (0.01 deg): the welder's three-step socket weld (protocol 99; board item sw01)
    Paint, // u16 body, u8 mode (PaintMode) | 4 for a link, u8 part or link, 3 x u8 colour (r, g, b): the paint tool paints, or resets with mode Reset (protocol 100; board item pp01)
    Resync, // u8 n, n x u16 body: the body digest found these wrong here: send them whole again (protocol 101; board item pd01)
    Remover, // u16 n, n x (u16 body, u8 is-a-link, u8 part or link): the remover tool deletes them outright (protocol 104; board item rt01)
    PointWeld, // u16 piece, u8 part, vec point (its body frame), u8 its facing, u16 construct, u8 part, vec point (that part's segment rest frame), u8 its facing, u16 angle (0.01 deg): the welder's point weld (protocol 107; board item pw01)
    Sculpt, // u8 DigKind (Scoop, or a fill), vec at: the ground drill digs or fills there (protocol 113; GameSandboxSculpt.cs)
    BeaconMaterial, // u8 material: take a load of it off a beacon's network (protocol 115; ConstructEditsBeacon.cs)
    BuildAid, // u8 BuildAidOp, then its fields: the build stations' aids (protocol 128; GameSandboxAids.cs)
    HandTake, // u16 body: hands out, the loose part into the hands; PickUp with the contested rule (protocol 131; ConstructEditsHands.cs)
    HandDrop, // vec look point: hands out, what they hold goes down there as a loose part (protocol 131)
    AnalogLever, // u16 body, u16 part, u16 value (0..65535 is 0..1), u8 1 on letting go, u16 a Joystick's Y: a hand on an Analog Lever, up to ~10 Hz (protocol 133, Y 211; AnalogLever.cs)
    Connector, // u8 op: 0 new (u8 kind, u8 size, 255 by the parts; two ends: u16 body, u16 part, vec point), 1 delete (u16 id), 2 set (u16 id, 4 x f32 length, rating, stiffness, damping) (protocol 134; GameSandboxConnectors.cs)
    Track, // u8 TrackOp, u16 body, then its fields: the track tool (protocol 136; ConstructEditsTracks.cs)
    FreezePiece, // u16 body, u8 segment (0: the base): the physics gun freezes or unfreezes one piece of a mechanism (protocol 139)
    TerminalPull, // u16 body, u16 part, u16 id, u8 flags (1: to the hands, 2: id is a material, 4: a made part, its PartRef follows; protocol 301): a Smart Terminal pulls an item off its network (protocol 142; ConstructTerminal.cs)
    Harpoon, // u8 op: 0 cut the line you hold, 1 reel in, 2 stop reeling, 3 tear out the head stuck in you (protocol 148; GameSandboxHarpoon.cs)
    KeyPress, // u16 body, u16 part, u8 key ('0'-'9', 'C', 'E'): a key of a Numpad or Code Lock (protocol 153; LogicInputs.cs)
    PartText, // u16 body, u16 part, u8 slot, text: a sign's message, a lamp bank's labels (protocol 153; LogicText.cs)
    Loom, // u16 body, u8 links, each u8 route (u16 since protocol 487), u16 source, u16 to; u8 points, each u16 host, vec; vec normal: the Loom lays links along one run (protocol 151)
    NoCollide, // u16 body, u16 part, u16 body, u16 part, u8 flags (1: the first is its whole piece, 2: the second): the no-collide tool (protocol 154)
    NudgeBegin, // u8 n, n x u16 body, vec pivot: the Nudge tool takes these bodies (protocol 156; GameSandboxNudge.cs)
    NudgeSteer, // vec move, 4 x i16 turn: what the drag asks for now, since it began (protocol 156, unreliable)
    NudgeEnd, // vec move, 4 x f32 turn: the drag let go there (protocol 156)
    Stability, // u16 body (the seat's): the seated player flips that ship's stability control (protocol 550; ConstructFlight.ToggleStability). Was RemovedTalk (the story's talks, removed at protocol 409), its slot taken: the enum is full
    Faction, // u8 FactionOp, then its fields: found, invite, accept, leave, give (protocol 161; GameSandboxFactions.cs)
    PanelTouch, // u16 body, u16 part, u8 panel, u8 button: a finger on a display panel's button (protocol 167; PanelTouch.cs)
    Media, // u16 body, u16 part, u8 MediaOp, u8 line, u32 seq (Seek: milliseconds), text: a Video Screen's or Music Player's list and transport (protocol 166; ConstructMedia.cs)
    WebState, // u16 body, u16 part, u16 scroll, u8 inner, f32 seconds: a Browser Screen's leading page (protocol 181; ConstructMedia.cs)
    Notice = 200, // server -> one client: why its action was refused (text)
    PatchCell, // u16 body, u16 part: the attach tool patches a lift cell (protocol 170; ConstructLift.cs)
    Ordnance, // u32 length, text: build this design at the Ordnance Bench in reach (protocol 180; GameSandboxOrdnance.cs)
    Vehicle, // text style, text shape, u32 seed (0: the server picks): a faction vehicle made at spawn time, in front of the player (protocol 186; GameSandboxVehicles.cs)
    FactionVehicle, // u8 (0 by role, 1 a convoy), text style, text role (empty: any), u8 tier, u8 count (a convoy's; 0: 5), u32 seed (0: the server picks) (protocol 191; GameSandboxVehicles.cs)
    Texture, // u16 body, u8 PaintMode, u16 part, u8 length and the material's name (ASCII): the texture paint tool (protocol 192; GameSandboxTexture.cs)
    Fuse, // u16 body, u8 FuseMode, u16 part, u16 count, then count u16 parts: the fuse tool (protocol 193; GameSandboxFuse.cs)
    Material, // u16 body, u8 PaintMode, u16 part, u8 length and the material's name (ASCII): the material painter (protocol 194; GameSandboxMaterial.cs)
    OpeningSkip, // nothing: skip the rest of the survival opening (protocol 199; GameSandboxOpening.cs)
    ShellLeave, // nothing: leave the robot shell worn and wake in the chair (protocol 213; GameRobotShell.cs)
    GrabThrow, // nothing: with the throw upgrade, what the physics gun holds is thrown along the look (protocol 215; ConstructEditsUpgrades.cs)
    Aircraft, // u8 AirAsk, text style, text shape (Flying) or air role (Faction; empty: any), u32 seed (0: the server picks): an aircraft already flying with a bot pilot over the player (protocol 230; GameSandboxAircraft.cs)
    QuarrySkip, // nothing: skip the first Ministry duty, the quarry (protocol 236; GameQuarry.cs)
    MakeEngine, // u16 kW, u8 tier, u8 EngineLayout, u8 EngineBoost, u8 size (255 any), 3 x u16 fit (cm; 0 any), u32 seed: creative, the Engine Kit makes an engine in front of the player (protocol 241; GameSandboxEngines.cs)
    RackDrop, // u16 body, u16 part: Shift+F on a Piece Rack, the kind looked at drops loose over it (protocol 249; ConstructEditsRack.cs)
    Rider, // u16 body, u8 conveyor (u16 since protocol 487), u16 front (cm), u8 1 the physics gun: a piece off a conveyor, into the hands or the beam (protocol 249; ConstructEditsRack.cs)
    LineRecipe, // u16 body, u16 console, u16 machine, u16 recipe value, u8 flags (1: every machine of its kind on the line): the recipe picker (protocol 250; ProductionLines.SetRecipe)
    CraftOrder, // u16 body, u16 terminal, the order (u8 shape, u64 mask, u16 w, h, l, wall, u8 material, u16 part, u16 count): a Crafting Terminal's order (protocol 254; ConstructCrafting.Place)
    CraftCancel, // u16 body, u16 terminal, u16 order id: cancels it (protocol 254; ConstructCrafting.Cancel)
    SpawnPrepare, // u8 inner kind (Blueprint, Vehicle, FactionVehicle, MakeEngine), then that act's fields: made ready as a pending spawn, placed with a ghost (protocol 255; GameSandboxBlueprintGhost.cs)
    SpawnPlace, // u16 token, vec point, f32 yaw: the pending spawn goes down there (protocol 255)
    SpawnCancel, // u16 token: the pending spawn is dropped (protocol 255)
    SpawnGhost, // server -> one client: u8 status (0 ready, 1 placed, 2 gone), u16 token, text name; ready: the ghost's shape and boxes (protocol 255)
    Station, // u16 body, u16 station, u8 StationOp, u16 n, text: a Building Station's Start (the blueprint's name, n repeats), Cancel, Release, Repeat or Give (protocol 256; ConstructStation.cs)
    CraftNamed, // u16 body, u16 terminal, u16 count, text name: an order for a formed panel by its key at a Crafting Terminal or a Panel Designer (protocol 260; ConstructCrafting.Place)
    PanelDesign, // u8 op (1 keep, 0 drop), text name, text key: a panel design saved to the world's shared list, or dropped from it (protocol 260; PanelDesigns.cs)
    Celebrate, // server -> one client: text title, text name, text line: a moment in the middle of their screen (protocol 274; GameCelebrate.cs)
    ExtruderSection, // u16 body, u16 machine, u8 profile, u16 width, height, wall (cm), u64 mask, u16 cut every (cm), u16 order count, u8 queue: the Extruder's picker sets its section at once (protocol 284, length/count/queue 490; ConstructExtruderPick.cs)
    TakeMade, // a part by PartRef (a made part's key): set down in front of the player from their Tab inventory (protocol 299; docs/sandbox/design/inventory-run-time-parts.md phase 2)
    Lifter, // u16 body, u16 part, u8 LiftOrderOp, u8 order id, the kind (PartRef), u8 count, from and to (u16 body, u16 part, u8 kind, u8 bay): a hand order at a lifter's panel (protocol 312; GameSandboxLifter.cs)
    ErrandDrop, // nothing: drop the errand under way (protocol 314; GameErrands.cs)
    RadarLock, // u16 body (the seat's), u16 target (0: none): the seated player's radar lock for that craft's missiles (protocol 320; ConstructRadar.cs)
    Breakdown, // server -> every client: u16 body, u16 part, u8 BreakdownStage, u8 seconds left, u8 1: say it to those aboard (protocol 321; GameSandboxBreakdowns.cs)
    Mend, // u16 body, u16 part: the attach tool sees to a groaning part or repairs a broken-down one (protocol 321; GameSandboxBreakdowns.cs)
    NavOrder, // u16 body, u8 NavKind (0 cancels), u8 the star system's body, 3 x f64 point, f64 radius: an order for a ship from the command view (protocol 323; GameNav.cs)
    Link, // u16 body, u16 part, u8 LinkOp, u32 a, u32 b, str text: a linked logistics part's panel, or a route from the command view (protocol 328; GameSandboxLinked.cs)
    Crew, // u16 body, u32 member uid, u8 CrewOrder: a crew order from the Crew window (protocol 332; GameCrewHire.cs)
    Dampeners, // u16 body (the seat's): the seated player flips that ship's inertia dampeners (protocol 340; ConstructFlight.ToggleDampeners)
    MouseSteer, // u16 body (the seat's): the seated player takes that ship's nose with the mouse, or lets it go (protocol 349; ConstructFlight.ToggleMouseSteer)
    MmuOff, // nothing: a worn MMU comes off the wearer's back where they are, a loose part holding its fuel (protocol 365; GameSandboxEva.cs)
    LandingGear, // u16 body (the seat's): the seated player lowers or raises that craft's landing leg pods (protocol 367; ConstructDoors.ToggleGear)
    Fleet, // u8 FleetOp, u8 group slot, u16 body, u32 uid, vec at, u8 arg, f32 value: a player's fleet group from the command view (protocol 368; GameCrewFleetPlayers.cs)
    Gantry, // u16 body, u16 part, u8 slot, u8 module index: a Shell Gantry fits that module to its shell (protocol 370; GameShellGantry.cs)
    SeamBreak, // u16 body, u16 part, u16 other part: the attach tool's RMB breaks the seam between the two (protocol 373; ConstructSeams.cs)
    ModControl, // u16 body, u16 part, u8 control (1 eject, 2 lock, 3 gun pull on, 4 off), vec point (body frame): a module socket's controls (protocol 394; ModuleGuide.cs)
    Reactor, // u16 body (the seat's): the seated player shuts that craft's power plants down or starts them (protocol 418; ConstructShutdown.ToggleReactor)
    Thrusters, // u16 body (the seat's): ...its thrusters (protocol 418; ConstructShutdown.ToggleThrusters)
    SpawnDesign, // u32 bytes, a ship design's JSON: Creative's Designs tab spawns it, inside SpawnPrepare (protocol 471; GameSandboxDesigns.cs)
    DockDesign, // u16 station body, u16 station part, u16 ship body, u32 bytes, the edited design's JSON: rebuild the docked ship as it (protocol 472; GameSandboxDock.cs)
    SlicePieces, // u16 body, u16 part (a Planner Console, 2026-11-30), u32 bytes, a sliced design's blueprint: kept and started at the nearest Building Station (protocol 496; GameSandboxSlice.cs)
    PlanBlueprint, // u16 body, u16 part (a Planner Console), u8 own, str name, [u32 bytes, the own blueprint's JSON]: built at the console's final assembly station (protocol 520; GameSandboxPlanBlueprint.cs)
    SpiderCut, // u8 op: 0 the trigger let go, 1 held (cut where the Spider stands), 2 crawl through the open hole in reach (protocol 525; GameSpiderCutter.cs)
    NetworkRounds, // u16 body, u8 on: a design's Service Shells go round its low-Tune machines, or don't (protocol 528; the Services map, GameNetworkShells.cs)
    NetworkLink, // u16 body, u16 part (an Engineer's panel), u8 shell (254: any, 255: let go): drive a Service Shell (protocol 531; GameNetworkDrive.cs)
    NetworkDrive, // u16 body, u8 shell, u8 node, u8 run, u8 next, u8 along (0..255), u8 op (1: splice): the driven shell's place (protocol 531; GameNetworkDrive.cs)
    Flashlight, // u8 on: the player's flashlight on or off (protocol 546; GameSandboxFlashlight.cs)
}

/// <summary>
/// The Sandbox mode in the game (SandboxModule's work; docs/sandbox/CONSTRUCTS.md): the constructs (simulated on the
/// server, mirrored on clients), every player's hands (tool, held part, seat, edit in progress), the actions clients ask
/// for (Msg.CAct) and the server's checks, drivers pinned to their seats, players kept out of constructs, bullets and
/// blasts on construct parts, and the construct messages (Msg.CBody structure and health, Msg.CPose poses at 20 Hz).
/// Other modes never touch any of it: every hook returns at once when the mode isn't Sandbox.
/// </summary>
public sealed partial class Game
{
    /// <summary>Which modular engines are heard (EngineSounds.cs).</summary>
    public readonly EngineSounds EngineAudio = new();

    /// <summary>The welder's socket-weld step on this PC, for the HUD (Program.SandboxSocketWeld.cs sets it; empty: none).</summary>
    public string SandboxWeldHint = "";

    /// <summary>Every construct of the match (server: simulated; client: as last heard).</summary>
    public readonly ConstructWorld Constructs = new();

    /// <summary>Every player's hands (server-owned; clients read them from the mode-state tail).</summary>
    public readonly ConstructEdits SandboxHands = new();

    /// <summary>The clock edits are timed on (the server's match clock; a client's own).</summary>
    public double SandboxNow;

    private int _sbSleepCursor;
    private readonly bool[] _sbAlive = new bool[256]; // (last tick: a death drops the backpack)
    private uint _sbPoseTick;
    private string _sbNotice = "";
    private double _sbNoticeUntil;
    private PacketWriter? _sbW;
    private Func<byte, Vector3?>? _sbEye;

    public bool SandboxOn => Mode == GameMode.Sandbox;

    /// <summary>How far the frame is between the last two ticks (drawing blends).</summary>
    public float TickAlpha => _alpha;

    private PacketWriter SbW => _sbW ??= new PacketWriter(16384);

    /// <summary>A refusal or a hint for the local player (shown on the HUD for a few seconds).</summary>
    public string SandboxNotice => SandboxNow < _sbNoticeUntil ? _sbNotice : "";

    public void SandboxSay(string text, float seconds = 3)
    {
        _sbNotice = text;
        _sbNoticeUntil = SandboxNow + seconds;
    }

    // ---- Lifecycle -----------------------------------------------------------------------------------------------

    /// <summary>Server, every new match (every mode's reset runs): constructs cleared, and on a sandbox map the map's set built.</summary>
    internal void ResetSandbox()
    {
        var had = Constructs.Bodies.Count > 0;
        if (WorldSession is { } ws)
        {
            WorldFinishWrite(ws); // (a saved world loads from its file, once the match has started: GameWorldSave.cs)
            ws.Applied = ws.Live = false;
        }
        Constructs.Clear();
        Constructs.Removed.Clear();
        Constructs.Events.Clear();
        SandboxHands.Reset();
        LocatorReset(); // (the locator's marks: GameLocator.cs)
        FirstsReset(); // (milestones for firsts: a world's records bring theirs back, GameMilestones.cs)
        SandboxHands.Notices.Clear(); // (nothing said about the last match)
        SandboxHands.ResetPacks(); // (backpacks empty with the match)
        SandboxInv.Reset(); // (salvage: inventories reset with the match, like the constructs)
        SandboxClearBuilds(); // (built weapons go with the match: GameSandboxBench.cs)
        ResetSandboxSpawns(); // (no spawns queued, no spawned zombies: GameSandboxSpawns.cs)
        _vehicleSpawn?.Reset(); // (no faction vehicles on the way: GameSandboxVehicles.cs)
        SandboxDockReset(); // (nor ships being rebuilt at a dock: GameSandboxDock.cs)
        _yardJobs.Clear(); // (nor ships a shipyard is building: GameShipyard.cs)
        Crew.Clear(this); // (no crews from the last world: GameCrew.cs)
        MineReset(); // (nor their miners: GameCrewMine.cs)
        CrewFactionsClear(); // (nor standings: GameCrewFactions.cs; a saved world's follow from its Crew section)
        CrewStandIns.Clear();
        CrewInfo.Clear();
        SpawnHeldReset();
        _pilots.Clear(); // (no bot pilots: GameSandboxAircraft.cs)
        _airPending = 0;
        _airEscortAt = 0;
        OpeningReset(); // (no beats, no colony yet: GameSandboxOpening.cs)
        ShellResetAll(); // (nobody wears a robot shell: GameRobotShell.cs)
        ServiceResetAll(); // (no service levels open: GameService.cs)
        if (SandboxOn)
            BakeKits.Warm(); // (once a process, either peer: the listed kits and every rule kit, here and not on the first bake's or Catalogue's tick)
        if (!IsServer)
            return;
        if (SandboxOn)
            VehicleKit.VehicleGenJob.Warm(); // (once a process: the first faction vehicle's compile cost here, at the match's start, not on its ticks: VehicleSpawn.cs)
        if (had || SandboxOn)
        {
            ConstructNet.WriteClear(SbW);
            Net.Broadcast(SbW.Span, PacketReliability.ReliableOrdered);
        }
        if (SandboxOn && World.Map.Sandbox is { } sandbox && WorldSession is not { HasSave: true })
        {
            if (IsServer)
                World.Map.ClearDugGround(); // (the last match's ground filled in: the match start keeps what is dug from here, Match.OnMatchStarted)
            SandboxCaves(); // (a planetoid's caves, dug into the fresh ground before anything stands on it: GameSandboxCaves.cs)
            SlumpForget(); // (a world's own caves keep their mouths: GameSandboxSlump.cs)
            Constructs.Populate(sandbox, World.Query); // (their structure goes out on the first playing tick)
            SandboxStartKit(sandbox); // (survival: what a fresh world can't make for itself; GameSandboxSurvival.cs)
        }
        // Decision 21: a physics-only part held, in a backpack or in storage (a part file that became physics-only, a
        // world load) drops into the world as a body.
        SandboxHands.DropPhysicsOnly(Constructs, id => Players.TryGetValue(id, out var pl) && pl.Alive ? pl.Eye : null);
    }

    /// <summary>Client: a match starts: nothing until the server sends it.</summary>
    internal void ResetSandboxClient()
    {
        if (IsServer)
            return;
        SandboxClearBuilds();
        Constructs.Clear();
        Constructs.Removed.Clear();
        SandboxHands.Reset();
        SandboxHands.ResetPacks();
        SandboxInv.Reset();
        SandboxShareRules(); // (a new map's rules; the option itself comes with the lobby state)
        ResetSandboxSpawns();
        OpeningReset();
        ShellResetAll();
        SandboxDeathResetAll(); // (checkpoints and fates: a world's records bring theirs, GameSandboxDeath.cs)
        SpawnPlacing = false;
        _sbPoseTick = 0;
    }

    /// <summary>Both sides, every match start and mode switch (<see cref="GameModeModule.OnPlayerReset"/>): one player's hands, backpack and salvage.</summary>
    internal void SandboxResetPlayer(Player p)
    {
        SandboxHands.ResetPlayer(p.Id);
        FirstsResetPlayer(p.Id);
        LocatorResetPlayer(p.Id);
        SandboxInv.Clear(p.Id);
        SandboxBeaconReset(p.Id);
        SandboxTerminalReset(p.Id);
        SandboxAidsReset(p.Id);
    }

    internal void SandboxOnSpawn(Player p)
    {
        KeepBuiltGuns(p); // (a built gun stays through a death: the respawn button sends the saved loadout, which isn't it; ZombiesMode.cs)
        if (IsServer)
        {
            SandboxRules();
            SandboxHands.ReturnHeld(p.Id); // (counted parts aren't lost on death)
            SandboxTellKit(p);
        }
        ref var h = ref SandboxHands.Hand(p.Id);
        var tool = h.Tool;
        h = SandboxHand.Empty;
        h.Tool = p.Bot == null ? tool : ConstructTool.None;
        if (IsServer)
        {
            WorldOnSpawn(p); // (back where they were, in a saved world)
            SandboxRespawnAt(p); // (after a death: at their checkpoint, GameSandboxDeath.cs)
            OpeningArm(p); // (a crash start: the sidearm alone, GameCrashStart.cs)
            OpeningGearDue(p);
            SandboxFateSend(p); // (the rule's spare magazines with it)
        }
    }

    /// <summary>The motion of the frame a player rides (its surface's velocity at their feet; zero when they ride nothing): a player's own <see cref="MoveState.Velocity"/> is relative to it.</summary>
    internal Vector3 SandboxRideCarry(Player p) =>
        SandboxOn && p.Sim.RideBody != 0 && Constructs.Get(p.Sim.RideBody) is { } ride ? ConstructRide.RiderSurfaceVel(ride, p.Sim, p.Position) : Vector3.Zero;

    /// <summary>Server: how fast the player is moving in the world: their own speed plus, on a construct, that part of it (what a part they drop leaves with).</summary>
    private Vector3 SandboxCarry(Player p, Vector3 eye) =>
        p.Sim.RideBody != 0 && Constructs.Get(p.Sim.RideBody) is { } ride ? ConstructRide.RiderSurfaceVel(ride, p.Sim, eye) + p.Sim.Velocity : p.Sim.Velocity;

    /// <summary>
    /// Server: the player gets out of their seat (when <paramref name="teleport"/>). On a moving construct, or where there is
    /// nothing to stand on beside the seat, they stand on the construct if it has a spot for them, riding its frame from
    /// this tick. Otherwise beside the seat, with the seat's velocity, so nobody stops dead in the air.
    /// </summary>
    internal void SandboxStand(Player p, bool teleport)
    {
        ref var h = ref SandboxHands.Hand(p.Id);
        var c = Constructs.Get(h.SeatBody);
        if (SandboxHands.Stand(Constructs, p.Id) is not { } feet || !teleport)
            return;
        p.Sim.Frame = p.ShellFrame;
        using var body = World.Body(p.Sim); // (a robot shell's frame: the deck it stands on and the spot beside the seat fit its size)
        int seat = h.SeatPart; // (Stand brought it up to date)
        var vel = Vector3.Zero;
        if (c != null && seat < c.PartCount)
        {
            vel = ConstructRide.SurfaceVel(c, c.Parts[seat].Seg, ConstructEdits.SeatFeet(c, seat));
            if ((vel.LengthSquared() > 1f || !ConstructRide.GroundUnder(feet))
                && ConstructRide.ExitDeck(Constructs, c, seat, World.BodyHeight, vel, out var deck, out var seg, out var spot))
            {
                p.Teleport(spot);
                p.Sim.Velocity = vel;
                ConstructRide.End(ref p.Sim, null, deck, seg, Vector3.Zero, frame: p.FramedRider); // (as landing on it: the same frame)
                return;
            }
        }
        if (c != null && vel.LengthSquared() > 1f)
            feet = ConstructRide.OffTheLine(c, feet, vel); // (never out in front of it, or into its path behind)
        // Beside the seat, or the other side, or above it: the first spot that's clear.
        Span<Vector3> tries = [feet, feet + new Vector3(0, 1.5f, 0), feet + new Vector3(0, 2.5f, 0)];
        foreach (var t in tries)
        {
            var at = World.ClampToArena(t);
            if (World.Blocked(at, World.BodyHeight) && t != tries[^1])
                continue;
            p.Teleport(at);
            if (vel.LengthSquared() > 1f)
            {
                p.Sim.Velocity = vel;
                p.Sim.Grounded = false;
                p.Sim.RideFree = ConstructRide.FreeFor(vel); // (the seat's speed carries them: a fast one until they land)
            }
            return;
        }
    }

    // ---- Server tick ------------------------------------------------------------------------------------------------

    private Func<Construct, bool>? _cpHoldsFire;
    private Func<Construct, byte, bool, string?>? _cpOrderFire;

    private bool CrewHoldsFireOn(Construct c) => Crew.ShipOf(c.Id) is { Own: true } s && s.HoldFire;

    private string? CrewOrderFireOn(Construct c, byte player, bool hold) =>
        Players.TryGetValue(player, out var who) ? CrewOrderAct(who, c.Id, 0, hold ? CrewOrder.HoldFire : CrewOrder.FireAtWill) : "nobody there";

    private static readonly string[] _stationLines = [.. CockpitStations.Labels.Select(l => l + " station")];

    /// <summary>The status line at a station seat ("Command station"; cockpits phase 4).</summary>
    private static string StationLine(SeatStation s) => _stationLines[(int)s];

    internal void ServerTickSandbox(double now)
    {
        using var perfAll = Perf.Measure(PerfArea.Sandbox); // the perf window's areas (Source/Perf): off, a bool test each
        if (ServerTick % World.TickRate == 0)
        {
            ConstructMedia.Tick(Constructs, ServerTick); // (the game's own tracks end by the clock)
        }
        SandboxNow = now;
        if (!SandboxOn)
            return;
        SandboxRules();
        ShipAirTick(); // (once a second: who breathes each ship's air, and what it costs: GameShipAir.cs)
        Constructs.PlayerSpotCount = 0;
        foreach (var p in Players.Values)
        {
            ref var h = ref SandboxHands.Hand(p.Id);
            SandboxRiderHands(p, ref h); // (the frame they stand in, for the tools: GameSandboxRide.cs)
            if (_sbAlive[p.Id] && !p.Alive)
                SandboxDied(p); // (the backpack, permadeath, where they will wake: GameSandboxDeath.cs)
            _sbAlive[p.Id] = p.Alive;
            if (!p.Alive)
            {
                h.Edit = EditKind.None;
                SandboxHands.Release(Constructs, p.Id); // (the physics gun lets go on death)
            }
            else if (h.GrabBody != 0)
                SandboxRiderGrab(p); // (the held thing follows the look)
            else if (Constructs.PlayerSpotCount < Constructs.PlayerSpots.Length)
                Constructs.PlayerSpots[Constructs.PlayerSpotCount++] = p.Position; // (proximity sensors)
            if (p.Alive && h.Tool == ConstructTool.PhysicsGun)
                ModuleGuide.PlayerTick(Constructs, SandboxHands, p.Id, p.Eye, GravityFrames.Forward(p.Position, p.Yaw, p.Pitch), p.Yaw); // (a pull on a fitted module, a held one's pull-in: ModuleGuide.cs)
            else if (h.PullShip != 0)
                h.PullShip = h.PullBody = 0; // (no gun out, or dead: no pull to show)
            if ((p.Eva & Eva.Mmu) != 0 && (p.Sim.Gear & PilotGear.Mmu) == 0)
                p.Sim.JetFuel = p.MmuFuel; // (a teleport made a new MoveState: the pack's tank is still the pack's)
            p.Sim.Gear = SandboxWorn(p);
            p.MmuFuel = p.Sim.JetFuel;
            SandboxEvaTick(p, now); // (breath in vacuum, a suit's air: GameSandboxEva.cs)
            ShipGravityTick(p, h, now); // (felt g: watched for cargo, hurt past the limit; GameShipGravity.cs)
            if (!h.Seated)
            {
                if (h.RemoteBody != 0)
                    SandboxRemoteRelease(ref h, p.Id);
                ShellNotSeated(p.Id); // (a shell chair links again next time: GameRobotShell.cs)
                continue;
            }
            var c = Constructs.Get(h.SeatBody);
            var seat = c?.SeatOf(p.Id) ?? -1;
            if (!p.Alive || c == null || seat < 0 || c.Parts[seat].Broken || c.Parts[seat].D.Role != PartRole.Seat)
            {
                SandboxStand(p, teleport: p.Alive);
                continue;
            }
            h.SeatPart = (ushort)seat; // (parts are renumbered when others come off)
            if (Crew.IsBody[p.Id])
                continue; // (a crew body: its crew works the seat, GameCrew.cs)
            if (c.Parts[seat].D.Bunk)
                SandboxBunkSeen(p, c, seat); // (their checkpoint: GameSandboxDeath.cs)
            if (c.Parts[seat].D.SeatHeal > 0)
                SandboxSeatHeal(p, c.Parts[seat].D.SeatHeal); // (a medical station: GameSandboxDeath.cs)
            var b = p.Id == LocalId ? HeldButtons : p.LastInput.Buttons;
            var keysWere = c.Parts[seat].Keys;
            c.Parts[seat].Keys = (ushort)((ushort)b | (h.SeatKeys & 0x7F00) | CPart.Occupied); // (input readers; ConstructLogic.cs)
            if ((c.Parts[seat].Keys & ~keysWere & ConstructParts.KeyHook) != 0)
                ConstructCarrier.PilotKey(Constructs, c); // (the rail, the clamp, the bay)
            if (c.Parts[seat].D.Eva == EvaPart.Dock && SandboxEvaSeated(p, c, seat, c.Parts[seat].Keys, keysWere))
                continue; // (an MMU dock: refuelling, or they flew off on the pack: GameSandboxEva.cs)
            if (c.Parts[seat].D.SeatEject && ((c.Parts[seat].Keys & ~keysWere & ConstructParts.KeyEject) != 0 || c.Parts[seat].InCount > 0 && c.Parts[seat].In >= 0.5f))
            {
                SandboxEject(p, c, seat);
                continue;
            }
            // A gunner points the guns with their look (ConstructWeapons.cs). The look is the player's, at their own place; the seat's is read at
            // the construct's centre (GunnerPoint, the modules, mouse aim), so on a planet's curved frames it is carried there: at a frigate's
            // gun station 30 m off its centre the frames differ enough to put rounds metres off at 200 m.
            if (GravityFrames.Curved)
                (c.Parts[seat].AimYaw, c.Parts[seat].AimPitch) = GravityFrames.Angles(c.WorldCom, GravityFrames.Forward(p.Position, p.Yaw, p.Pitch));
            else
            {
                c.Parts[seat].AimYaw = p.Yaw;
                c.Parts[seat].AimPitch = p.Pitch;
            }
            if (c.Parts[seat].D.LifterCab)
                ConstructLifters.CabInput(Constructs, c, seat, b, p.Yaw); // (a Lifter Cab's keys for its lifter's step, before the logic tick clears them: ConstructLifterCab.cs)
            if (seat == c.DriveSeat && !c.Parts[seat].D.LifterCab) // (a Lifter Cab never drives: its keys move the hook, even linked to a Driving Module)
            {
                c.Driver = p.Id;
                c.DriverSeat = seat;
                ConstructEdits.DriveInput(c, b, World.TickDt);
                c.RollInput = ConstructEdits.RollOf(h.SeatKeys);
                if (c.RollInput != 0)
                    c.Wake(); // (a walker strafes on the roll keys, ConstructWalk.cs; a Driving Module's Roll out reaches its wire only on an awake body's logic tick: Q and E on a parked excavator slewed nothing)
            }
            else if (c.Driver == p.Id)
                SandboxHands.StopDriving(c); // (the link from their seat to the drivetrain went)
            SandboxRemote(p, ref h, c!, seat, b); // (a seat that sends: GameSandboxRemote.cs)
            if (c!.Parts[seat].D.ShellRange > 0)
                SandboxShellChair(p, ref h, c, seat, now); // (a shell chair: GameRobotShell.cs)
        }
        ModuleGuide.Step(Constructs, SandboxHands); // (sockets eject, reseat and draw in their modules; their plates' wires: ModuleGuide.cs)
        _sbEye ??= id => Players.TryGetValue(id, out var pl) && pl.Alive ? pl.Eye : null;
        SandboxHands.Tick(Constructs, now, _sbEye);
        SandboxHands.BeaconOf ??= SandboxBeacon;
        SandboxHands.SelectTick(Constructs, _sbEye); // (the selector's and desk's jobs: ConstructEditsSelect.cs)
        Constructs.Resources = World.Map.Resources; // (gathering modules: ResourceField.cs)
        Constructs.DrillDig ??= DrillScoop; // (a working drill digs: ConstructDrillShaft.cs)
        Constructs.ScoopGround ??= this; // (scoops dig and pour: ConstructScoops.cs)
        Constructs.Targets = this; // (the guns hit players, bots and zombies: GameConstructWeapons.cs)
        Constructs.CrewBytes ??= Crew.SaveBytes; // (a body's crew in its save: GameCrew.cs)
        Constructs.CrewBodies = Crew.IsBody; // (crew at the controls aren't a person taking over)
        Constructs.CrewWorks ??= Crew.Works; // (an NPC crew's machines work only manned: CrewGate)
        SandboxHands.CrewYield ??= CrewYield; // (a crew body stands up for a player who sits)
        CockpitFns.CrewHoldsFire = _cpHoldsFire ??= CrewHoldsFireOn; // (a dash's "Crew hold fire" switch: CockpitFns.cs; this game's, cached so a tick makes no delegate)
        CockpitFns.CrewOrderFire = _cpOrderFire ??= CrewOrderFireOn;
        SandboxHands.SeatRefusal ??= ShipSeatRefusal; // (an NPC power's helm and gun seats are its crew's: GameShipControl.cs; a Half Shell sits in none)
        Constructs.Hands ??= SandboxHandOf; // (a held hose follows its holder's hands)
        if (Constructs.PlayerEndCount > 0)
            SandboxHarpoonTick(); // (lines on players: their ends and who still holds them, GameSandboxHarpoon.cs)
        SandboxCrewTick(); // (crews man and work their ships' seats: GameCrew.cs, Source/Crew/CrewWorld.cs)
        AllocProfile.Mark("sandbox: constructs");
        Constructs.PeopleCount = InterestPoints(Constructs.People); // (far NPC bodies step on a coarser rate: ConstructFar.cs)
        using (Perf.Measure(PerfArea.Constructs))
            Constructs.Step(World.Query, World.TickDt);
        AllocProfile.Mark("sandbox: after constructs");
        MegaDigTick(); // (a big crater's next band: GameSandboxMegaBlast.cs)
        CraterWaitTick(); // (a crater whose ground a worker was making: GameSandboxBlasting.cs)
        SlumpTick(); // (loose ground near recent digs slumps to its angle of repose: GameSandboxSlump.cs)
        World.Map.Planetoid?.EditsIfMade?.FloodStep(); // (water in dug ground near a sea, for the zombies: PlanetEditsWater.cs)
        PitPlansTick(now); // (pit plans: their measure and their list to every peer, GameSandboxPitPlans.cs)
        CoreLogsTick(now); // (core logs that grew, to every peer: GameSandboxCoreLogs.cs)
        DigGroundIfMade?.Upkeep(); // (dug blocks' state kept ready for a save or a join, under half a millisecond: PitBlocks.cs)
        if (Constructs.ShellCount > 0)
            ShellTrails(); // (artillery in the air, as drawn here: GameSandboxShells.cs)
        SandboxRidersFollow(); // (riders are where their constructs now put them: GameSandboxRide.cs)
        SendFelledTrees(); // (felled trees: GameResources.cs)
        SandboxBeaconTick(); // (Inventory Beacons: what each player's reach, GameSandboxBeacon.cs)
        SandboxTerminalTick(); // (Smart Terminals: pulls under way and what each player stands at, GameSandboxTerminal.cs)
        SandboxOfficeTick(now); // (the IT Department's fax line: GameSandboxOffice.cs)
        SandboxPressCrush(now); // (the clamshell Press's swing and slam: GameSandboxPress.cs)
        SandboxAidsTick(); // (build stations: GameSandboxAids.cs)
        AllocProfile.Mark("sandbox: spawns, pilots, debris");
        var perf = Perf.Measure(PerfArea.SandboxWorld);
        var part = Perf.Measure(PerfArea.SwSpawns); // (the F9 window's rows under "Spawns, pilots, debris")
        SandboxSpawnTick(now); // the Spawn category: queued spawns, the spawner parts, spawned zombies (GameSandboxSpawns.cs)
        part.Dispose();
        // One build slice a tick (VehicleSpawner.SliceMs), shared: a ship rebuilt at a Ship Docking Station takes its share first
        // (half while the spawner is busy too: GameSandboxDock.cs), the faction vehicles and big blueprints the rest (GameSandboxVehicles.cs).
        var dockMs = 0.0;
        if (_dockJobs.Count > 0)
            using (Perf.Measure(PerfArea.SwDock))
                dockMs = SandboxDockTick(_vehicleSpawn is { Pending: > 0 } ? VehicleSpawner.SliceMs / 2 : VehicleSpawner.SliceMs);
        if (_yardJobs.Count > 0)
            using (Perf.Measure(PerfArea.SwDock))
                dockMs += ShipyardTick(VehicleSpawner.SliceMs / 2); // (a station's shipyard: GameShipyard.cs)
        if (_vehicleSpawn != null)
        {
            using var vs = Perf.Measure(PerfArea.SwVehicles);
            _vehicleSpawn.Budget = Math.Max(VehicleSpawner.SliceMs - dockMs, VehicleSpawner.MinSliceMs);
            _vehicleSpawn.Tick();
        }
        part = Perf.Measure(PerfArea.SwHeld);
        SpawnHeldTick(); // pending spawns of the dead, the gone and the forgotten go (GameSandboxBlueprintGhost.cs)
        part.Dispose();
        part = Perf.Measure(PerfArea.SwPilots);
        SandboxPilotsTick(); // bot pilots of AI aircraft (GameSandboxAircraft.cs)
        part.Dispose();
        part = Perf.Measure(PerfArea.SwShots);
        SandboxFireFlush(now); // (before the structure: the shots name the gun parts as they were when they fired)
        part.Dispose();
        part = Perf.Measure(PerfArea.SwDebris);
        SandboxDebris(now);
        part.Dispose();
        part = Perf.Measure(PerfArea.SwFlush);
        SandboxFlush();
        part.Dispose();
        perf.Dispose();
        perf = Perf.Measure(PerfArea.Colony);
        AllocProfile.Mark("sandbox: colony");
        OpeningTick(now); // (the survival opening's beats: GameSandboxOpening.cs)
        BreakdownTick(); // (the rust bucket's breakdowns: GameSandboxBreakdowns.cs)
        ShellTick(); // (worn robot shells keep their link: GameRobotShell.cs)
        ServiceTick(); // (shells in machines' service levels: GameService.cs)
        GantryTick(); // (Shell Gantries' swaps: GameShellGantry.cs)
        PodTick(); // (shell pods' folds, and their docked shells' charge: GameShellPod.cs)
        ShellWearTick(); // (...and wear a little: GameShellWear.cs)
        SpiderCutTick(); // (Spiders' cutters at work: GameSpiderCutter.cs)
        LocatorTick(); // (the start's locator marks: GameLocator.cs)
        FirstsTick(); // (a first flight in a craft of your own: GameMilestones.cs)
        perf.Dispose();
        WorldTickPlaying(now); // (the autosave, on a finished tick: GameWorldSave.cs)
    }

    /// <summary>Server: what changed this tick goes out (structure and health reliably, poses at 20 Hz).</summary>
    private readonly List<ushort> _sbLater = new(8);
    private PacketWriter? _sbPatchW;

    /// <summary>Server: a changed construct to every client: whole, or for a big one a patch on its last Full.</summary>
    private void SandboxBroadcastBody(Construct c)
    {
        var w = SbW;
        if (Net.IsOffline)
        {
            // Nobody to send it to (single player): no write, no patch base (F9 2026-11-29: 8.7 ms of a tick for the bodies
            // a world starts with). A base never kept is never patched against: a game opened later sends it whole.
            c.StructSentTick = ServerTick;
            Constructs.PatchBase.Remove(c.Id);
            return;
        }
        ConstructNet.WriteFull(w, c, ServerTick);
        c.StructSentTick = ServerTick;
        if (!ConstructPatch.Big(c))
        {
            Constructs.PatchBase.Remove(c.Id);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
            return;
        }
        var full = w.Span[2..]; // (past the message id and CBodyKind: the bytes both sides keep)
        if (Constructs.PatchBase.TryGetValue(c.Id, out var old))
        {
            var pw = _sbPatchW ??= new PacketWriter(16384);
            ConstructPatch.Write(pw, c.Id, old, full);
            if (pw.Length < full.Length * 3 / 4)
            {
                Constructs.PatchBase[c.Id] = full.ToArray();
                Net.Broadcast(pw.Span, PacketReliability.ReliableOrdered);
                return;
            }
        }
        Constructs.PatchBase[c.Id] = full.ToArray();
        Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>
    /// Server: a construct to one client, whole. A big one's is the base everyone else has (ConstructPatch.cs), and the body
    /// goes dirty so a patch brings the base up to date for all of them.
    /// </summary>
    private void SandboxSendBody(RakNetGUID to, Construct c)
    {
        var w = SbW;
        if (c.Dirty)
            c.Rebuild();
        if (ConstructPatch.Big(c) && Constructs.PatchBase.TryGetValue(c.Id, out var kept))
        {
            w.Reserve(kept.Length + 8);
            w.Begin(Msg.CBody).U8((byte)CBodyKind.Full).Bytes(kept);
            Constructs.StructureDirty.Add(c.Id);
        }
        else
        {
            ConstructNet.WriteFull(w, c, ServerTick);
            if (ConstructPatch.Big(c))
                Constructs.PatchBase[c.Id] = w.Span[2..].ToArray();
        }
        Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        if (ReentryHeat.WriteOne(w, c))
            Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered); // (its worn cladding, after its structure)
        if (c.ConveyedCount > 0)
        {
            ConstructConveyor.Write(w, c); // (after its structure: the riders name its links)
            Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        }
        if (c.BulkBeltCount > 0)
        {
            BulkBelts.Write(w, c); // (after its structure: the runs name its links)
            Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        }
        if (WorkOrders.Any(c))
        {
            WorkOrders.Write(w, c); // (after its structure: a Full leaves the parts without them)
            Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        }
        if (ConstructCrafting.Any(Constructs, c))
        {
            ConstructCrafting.Write(w, Constructs, c);
            Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        }
        if (ConstructStation.Any(c))
        {
            ConstructStation.Write(w, c);
            Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        }
        if (LinkedLogistics.Any(c))
        {
            LinkedLogistics.Write(w, c); // (after its structure: its link parts' panels)
            Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        }
        ConstructLifters.WriteAll(Constructs, c.Id, w, out var lifts);
        if (lifts)
            Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
    }

    private void SandboxFlush()
    {
        var w = SbW;
        if (Constructs.ShipDesignsNew.Count > 0)
        {
            foreach (var hash in Constructs.ShipDesignsNew)
                if (!Net.IsOffline && DesignParts.Find(hash) is { } sd)
                {
                    DesignParts.Write(w, sd); // (before the bodies that name its elements: DesignParts.cs)
                    Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
                }
            Constructs.ShipDesignsNew.Clear();
        }
        if (Constructs.BakedNew.Count > 0)
        {
            foreach (var hash in Constructs.BakedNew)
                if (!Net.IsOffline && BakedParts.Find(hash) is { } d)
                {
                    BakedParts.Write(w, d); // (before the bodies that name it: BakedParts.cs)
                    Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
                }
            Constructs.BakedNew.Clear();
        }
        foreach (var id in Constructs.Removed)
        {
            ConstructNet.WriteGone(w, id);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        Constructs.Removed.Clear();
        foreach (var id in Constructs.StructureDirty)
            if (Constructs.Get(id) is { } c)
            {
                if (ConstructPatch.Big(c) && ServerTick - c.StructSentTick < ConstructPatch.BroadcastEvery)
                {
                    _sbLater.Add(id); // (a big body's edits go together: ConstructPatch.cs)
                    continue;
                }
                using var sent = Perf.Measure(PerfArea.SwFlushBodies);
                if (c.Dirty)
                    c.Rebuild();
                ConstructPlans.Settle(c); // (a part-built body: a part fitted at its ghost takes that ghost off)
                SandboxBroadcastBody(c);
                if (c.ConveyedCount > 0)
                    Constructs.RidersChanged(c); // (its links may have been renumbered)
                if (c.BulkBeltCount > 0 && !Constructs.BeltsDirty.Contains(c.Id))
                    Constructs.BeltsDirty.Add(c.Id); // (the same: a Full leaves a client's belts empty)
                if (WorkOrders.Any(c))
                    Constructs.OrdersChanged(c); // (its parts may have been renumbered; a Full leaves a client's parts without them)
                if (ConstructCrafting.Any(Constructs, c))
                    Constructs.CraftChanged(c); // (the same: its terminals' parts may have been renumbered)
                if (ConstructStation.Any(c))
                    Constructs.StationChanged(c);
                if (LinkedLogistics.Any(c) && !Constructs.LinkDirty.Contains(c.Id))
                    Constructs.LinkDirty.Add(c.Id); // (the same: a Full leaves a client's link parts without their panels' state, "no state heard", until the next change)
            }
        Constructs.StructureDirty.Clear();
        foreach (var id in Constructs.RidersDirty)
            if (Constructs.Get(id) is { } c)
            {
                ConstructConveyor.Write(w, c);
                Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
            }
        Constructs.RidersDirty.Clear();
        foreach (var id in Constructs.BeltsDirty)
            if (Constructs.Get(id) is { } c)
            {
                BulkBelts.Write(w, c);
                Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
            }
        Constructs.BeltsDirty.Clear();
        foreach (var id in Constructs.OrdersDirty)
            if (Constructs.Get(id) is { } c)
            {
                WorkOrders.Write(w, c);
                Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
            }
        Constructs.OrdersDirty.Clear();
        foreach (var id in Constructs.CraftDirty)
            if (Constructs.Get(id) is { } c)
            {
                ConstructCrafting.Write(w, Constructs, c);
                Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
            }
        Constructs.CraftDirty.Clear();
        foreach (var id in Constructs.StationDirty)
            if (Constructs.Get(id) is { } c)
            {
                ConstructStation.Write(w, c);
                Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
            }
        Constructs.StationDirty.Clear();
        foreach (var id in Constructs.LinkDirty)
            if (Constructs.Get(id) is { } c)
            {
                LinkedLogistics.Write(w, c);
                Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
            }
        Constructs.LinkDirty.Clear();
        foreach (var id in Constructs.LiftDirty)
            if (Constructs.LiftSeen.TryGetValue(id, out var lb) && lb.N > 0)
            {
                ConstructLifters.Write(w, lb);
                Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
            }
        Constructs.LiftDirty.Clear();
        if (Constructs.DesignsDirty)
        {
            Constructs.DesignsDirty = false;
            PanelDesigns.Write(w, Constructs);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        foreach (var id in _sbLater)
            Constructs.StructureDirty.Add(id);
        _sbLater.Clear();
        for (var from = 0; from < Constructs.PaintDirty.Count;)
        {
            from = ConstructPaint.WriteChanges(w, Constructs, Constructs.PaintDirty, from);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        Constructs.PaintDirty.Clear();
        for (var from = 0; from < Constructs.FinishDirty.Count;)
        {
            from = ConstructFinish.WriteChanges(w, Constructs, Constructs.FinishDirty, from);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        Constructs.FinishDirty.Clear();
        foreach (var handle in Constructs.StoreDirty)
        {
            // (after the structures: a client finds the store by the handle its part came with)
            ConstructNet.WriteStore(w, Constructs.Stores[handle]);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        Constructs.StoreDirty.Clear();
        foreach (var who in SandboxHands.PackDirty)
        {
            ConstructNet.WritePack(w, who, SandboxHands.Pack(who));
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        SandboxHands.PackDirty.Clear();
        if (Constructs.LinksDirty)
        {
            // (after the structures: a client resolves the links against the parts as they are now)
            Constructs.LinksDirty = false;
            ConstructNet.WriteLinks(w, Constructs);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        SandboxWorldLinksFlush(); // (after the structures, like the links between constructs)
        for (var from = 0; from < Constructs.HealthDirty.Count;)
        {
            from = ConstructNet.WriteHealth(w, Constructs, Constructs.HealthDirty, from);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        Constructs.HealthDirty.Clear();
        for (var from = 0; from < Constructs.ExtrudeDirty.Count;)
        {
            from = ConstructNet.WriteExtrude(w, Constructs, Constructs.ExtrudeDirty, from);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        Constructs.ExtrudeDirty.Clear();
        for (var from = 0; from < Constructs.AnalogDirty.Count;)
        {
            from = ConstructNet.WriteAnalog(w, Constructs, Constructs.AnalogDirty, from);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        Constructs.AnalogDirty.Clear();
        for (var from = 0; from < Constructs.DoorEvents.Count;)
        {
            from = ConstructDoors.Write(w, Constructs.DoorEvents, from); // (before the digest: a client has settled a door before it compares)
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        Constructs.DoorEvents.Clear();
        if (ServerTick % LogicDisplays.ScanTicks == 0)
            LogicDisplays.Scan(Constructs);
        for (var from = 0; from < Constructs.ReadingDirty.Count;)
        {
            from = LogicDisplays.WriteChanges(w, Constructs, Constructs.ReadingDirty, from);
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        Constructs.ReadingDirty.Clear();
        if (ServerTick % ConstructFluid.SendEvery == 3)
            foreach (var c in Constructs.Bodies)
                if (c.StabCount > 0 && ConstructFlight.WriteDiagnostic(w, c))
                    Net.Broadcast(w.Span, PacketReliability.Unreliable);
        if (ServerTick % ConstructThrust.SendEvery == 1)
            foreach (var c in Constructs.Bodies)
                if (c.ThrusterCount > 0 && ConstructThrust.WriteShown(w, c))
                    Net.Broadcast(w.Span, PacketReliability.Unreliable); // (each jet's flame: a lost one is made good by the next that changes)
        if (ServerTick % ReentryHeat.SendEvery == 5)
            for (var from = 0; from < Constructs.Bodies.Count;)
            {
                from = ReentryHeat.Write(w, Constructs, from);
                if (from < 0)
                    break;
                Net.Broadcast(w.Span, PacketReliability.ReliableOrdered); // (worn cladding: ConstructHeat.cs)
            }
        if (ServerTick % ShipRooms.SendTicks == 5)
            foreach (var c in Constructs.Bodies)
                if (c.RoomAir != null && ShipRooms.Write(w, c))
                    Net.Broadcast(w.Span, PacketReliability.Unreliable); // (a lost one is made good within the refresh)
        if (ServerTick % ShipRooms.SendTicks == 9)
            foreach (var c in Constructs.Bodies)
                if (c.NetState != null && ShipNetworkState.Write(w, c))
                    Net.Broadcast(w.Span, PacketReliability.ReliableOrdered); // (a design's cut cables: on a change, and every few seconds while any is cut, for joiners)
        if (ServerTick % ShipRooms.SendTicks == 13)
            foreach (var c in Constructs.Bodies)
                if (c.NetState is { DotCount: > 0 } && NetShells.Write(w, c))
                    Net.Broadcast(w.Span, PacketReliability.ReliableOrdered); // (a design's autonomous Service Shells: on a change, every few seconds while one is out)
        if (ServerTick % ShipRooms.SendTicks == 11)
            foreach (var c in Constructs.Bodies)
                if (c.NetState is { Guns.Length: > 0 } && RailTotes.Write(w, c))
                    Net.Broadcast(w.Span, PacketReliability.ReliableOrdered); // (a design's rail totes and its guns' feed: on a change, every few seconds while one rides)
        if (ServerTick % ShipRooms.SendTicks == 13)
            foreach (var c in Constructs.Bodies)
                if (c.NetState is { } ns && (ns.Spares.Length > 0 || ns.TubeCount > 0) && ShipTubes.Write(w, c))
                    Net.Broadcast(w.Span, PacketReliability.ReliableOrdered); // (a design's tube carriers and its machines' spares: on a change, every few seconds while one rides)
        if (ServerTick % 3 == 1)
            foreach (var c in Constructs.Bodies)
                if (c.SpiderCuts != null && ShellCutter.Write(w, c))
                    Net.Broadcast(w.Span, PacketReliability.ReliableOrdered); // (Spider cuts: ten a second while one changes, every few seconds for joiners; GameSpiderCutter.cs)
        if (ServerTick % ConstructFluid.SendEvery == 0)
        {
            int body = 0, tank = 0;
            while (ConstructNet.WriteFluid(w, Constructs, ref body, ref tank))
                Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
        }
        if (ServerTick % ConstructNet.PoseEvery == 0)
            SandboxPoses(w);
        SandboxStreamTick(); // (joiners in a big world: the rest of the constructs, a slice a tick: GameSandboxStream.cs)
        if (ServerTick % ConstructNet.DigestEvery == 7 && !Net.IsOffline)
        {
            // The safety net (protocol 101): every body's id, structure and sleeping pose, in order after the structure
            // above; a client that differs asks for those bodies again (CActKind.Resync).
            var from = 0;
            do
            {
                from = ConstructNet.WriteDigest(w, Constructs, ServerTick, from);
                SendDigestChunk(w); // (GameSandboxStream.cs: not to a joiner still being streamed the world)
            }
            while (from < Constructs.Bodies.Count);
        }
        SandboxInventoryFlush();
        foreach (var e in Constructs.Events)
            Console.WriteLine($"[sandbox] {e}");
        Constructs.Events.Clear();
        foreach (var e in SandboxHands.Done)
            Console.WriteLine($"[sandbox] {e}");
        SandboxHands.Done.Clear();
        foreach (var (clamp, at) in SandboxHands.DockSounds)
            DockSound(clamp, at); // (Robot Shell Dock clamps and releases: GameMachineSounds.cs)
        SandboxHands.DockSounds.Clear();
        SandboxNoticesFlush();
        SandboxFactionsFlush(); // (the faction table, when it changed: GameSandboxFactions.cs)
    }

    /// <summary>Server: the HUD lines edits left for players (a part dropped because the hands were full...): the host's own at once, a client's as a notice.</summary>
    private void SandboxNoticesFlush()
    {
        foreach (var (who, text) in SandboxHands.Notices)
        {
            if (who == LocalId)
                SandboxSay(text);
            else if (!Net.IsOffline && Players.TryGetValue(who, out var p) && GuidOf(p) is { } g)
            {
                SbW.Begin(Msg.CAct).U8((byte)CActKind.Notice).Str(text);
                Net.SendTo(g, SbW.Span, PacketReliability.ReliableOrdered);
            }
        }
        SandboxHands.Notices.Clear();
    }

    /// <summary>Client: a body digest's last chunk was read: the bodies it found wrong here are asked for again (protocol 101).</summary>
    private void SandboxResyncAsk()
    {
        Constructs.ResyncReady = false;
        if (Constructs.ResyncCount == 0)
            return;
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Resync).U8((byte)Constructs.ResyncCount);
        for (var k = 0; k < Constructs.ResyncCount; k++)
            w.U16(Constructs.Resync[k]);
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
        ResyncAsked += Constructs.ResyncCount;
        Constructs.ResyncCount = 0;
    }

    /// <summary>Bodies this client asked for again after a digest (the self-test reads it).</summary>
    public int ResyncAsked;

    /// <summary>Server: a client's digest found these bodies wrong: each goes to it whole again (at most 64, at most twice a second per player).</summary>
    private string? SandboxResyncAct(Player p, ref PacketReader r)
    {
        int n = r.U8();
        if (n > Constructs.Resync.Length || SandboxNow < _sbResyncAt[p.Id] || GuidOf(p) is not { } to)
            return null;
        _sbResyncAt[p.Id] = SandboxNow + 0.5;
        var w = SbW;
        for (var k = 0; k < n; k++)
            if (Constructs.Get(r.U16()) is { } c)
                SandboxSendBody(to, c);
        return null;
    }

    private readonly double[] _sbResyncAt = new double[256];

    /// <summary>
    /// Server: a joining client gets every construct as it is now. In a big world the constructs are streamed over the
    /// next ticks (<see cref="SandboxStreamTick"/>) and what refers to them follows the last one (<see cref="SendSandboxTail"/>).
    /// </summary>
    internal void SendSandboxState(RakNetGUID to)
    {
        if (!SandboxOn)
            return;
        var w = SbW;
        ConstructNet.WriteClear(w);
        Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        SendFactions(to); // (before the constructs: who shares what, GameSandboxFactions.cs)
        SendPowerNewsTo(to); // (the NPC powers' news: GameCrewFactions.cs)
        SendContractsTo(to); // (the powers' contracts: GameCrewPolitics.cs)
        SendStationsTo(to); // (the stations' markets and moorings: GameStationMarket.cs)
        SendHaulTrafficTo(to); // (the haulers out on a leg: GameHaulTraffic.cs)
        if (Constructs.Designs.Count > 0)
        {
            PanelDesigns.Write(w, Constructs); // (the shared panel designs, before any order that names one)
            Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        }
        DesignParts.NoteInUse(Constructs);
        foreach (var hash in Constructs.ShipDesigns)
            if (DesignParts.Find(hash) is { } sd)
            {
                DesignParts.Write(w, sd); // (the ship designs, before any body that names one's elements: DesignParts.cs)
                Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
            }
        BakedParts.NoteInUse(Constructs); // (a baked part brought by a blueprint or another world, which no oven here made)
        foreach (var hash in Constructs.Baked)
            if (BakedParts.Find(hash) is { } bd)
            {
                BakedParts.Write(w, bd); // (the baked designs, before any body or store that names one: BakedParts.cs)
                Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
            }
        ShellSendAll(to); // (who wears a robot shell: GameRobotShell.cs)
        GantrySendAll(to); // (Shell Gantries at work: GameShellGantry.cs)
        PodSendAll(to); // (shell pods at work: GameShellPod.cs)
        if (Constructs.UseGrid)
        {
            SandboxStreamStart(to);
            return;
        }
        foreach (var c in Constructs.Bodies)
            SandboxSendBody(to, c);
        SendSandboxTail(to);
    }

    /// <summary>Server: what a joiner gets after every construct: the stores, the backpacks, the links, the builds and its inventory.</summary>
    private void SendSandboxTail(RakNetGUID to)
    {
        var w = SbW;
        for (var k = 1; k <= ConstructWorld.MaxStores; k++)
            if (Constructs.Stores[k].Live)
            {
                ConstructNet.WriteStore(w, Constructs.Stores[k]);
                Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
            }
        foreach (var p in Players.Values)
            if (SandboxHands.Pack(p.Id).Items > 0 || !SandboxHands.HasPack(p.Id)) // (no backpack yet, story mode: a newcomer's default has one)
            {
                ConstructNet.WritePack(w, p.Id, SandboxHands.Pack(p.Id));
                Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
            }
        ConstructNet.WriteLinks(w, Constructs);
        Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        ConstructNet.WriteWorldLinks(w, Constructs); // (world links and hoses: board item wl01)
        Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        ConstructNet.WriteConnectors(w, Constructs); // (ropes and springs)
        Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        ConstructNet.WriteNoCollides(w, Constructs); // (no-collide pairs)
        Net.SendTo(to, w.Span, PacketReliability.ReliableOrdered);
        SendSandboxBuildsTo(to);
        SendSandboxInventory(to);
        SendSandboxBeacon(to);
        SendSandboxTerminal(to);
        SendSandboxAids(to);
    }

    // ---- Packets ----------------------------------------------------------------------------------------------------

    internal void OnSandboxPacket(byte id, ref PacketReader r, RakNetGUID sender, double now)
    {
        if (!IsServer)
            SandboxNow = now;
        switch (id)
        {
            case (byte)Msg.CBody when !IsServer:
                ConstructNet.Read(ref r, Constructs, SandboxNow, SandboxInv.Of(LocalId), SandboxHands, LocalId != byte.MaxValue ? BeaconViewOf(LocalId) : null, LocalId != byte.MaxValue ? AidViewOf(LocalId) : null, LocalId != byte.MaxValue ? TerminalViewOf(LocalId) : null);
                if (Constructs.ResyncReady)
                    SandboxResyncAsk();
                break;
            case (byte)Msg.CPose when !IsServer:
                ConstructNet.ReadPoses(ref r, Constructs, SandboxNow, ref _sbPoseTick);
                break;
            case (byte)Msg.CFire when !IsServer:
                OnConstructFire(ref r, now);
                break;
            case (byte)Msg.CAct when IsServer:
                if (_clients.TryGetValue(sender.G, out var cl) && Players.TryGetValue(cl.Id, out var p))
                {
                    var why = SandboxAct(p, ref r, now);
                    if (why != null)
                    {
                        SbW.Begin(Msg.CAct).U8((byte)CActKind.Notice).Str(why);
                        Net.SendTo(sender, SbW.Span, PacketReliability.ReliableOrdered);
                    }
                }
                break;
            case (byte)Msg.CAct when !IsServer:
                var actKind = r.U8();
                if (actKind == (byte)CActKind.SpawnGhost)
                    SpawnGhostRead(ref r); // (GameSandboxBlueprintGhost.cs)
                else if (actKind == (byte)CActKind.Notice)
                {
                    SandboxSay(r.Text(120));
                    BuildSounds.Play(BuildSound.Refuse, default);
                }
                else if (actKind == (byte)CActKind.Celebrate)
                    CelebrateRead(ref r); // (GameCelebrate.cs)
                else if (actKind == (byte)CActKind.Breakdown)
                    BreakdownRead(ref r); // (GameSandboxBreakdowns.cs)
                break;
        }
    }

    /// <summary>Self-test: an exception in the host's own action reaches the test instead of being logged and refused.</summary>
    public static bool SandboxActRethrow;

    /// <summary>The host's own actions that threw and were refused (logged once); the self-test wants none.</summary>
    public static int SandboxActTrips;

    private static bool _sbActLogged;

    /// <summary>
    /// The host's own action (board cs01): a client's goes through the packet safety net, the host's went straight into
    /// <see cref="SandboxAct"/> from its input, so anything it threw (the grab-on's Math.Clamp) took the game down. Now it is
    /// logged once and the action refused.
    /// </summary>
    private string? SandboxActGuarded(Player me, ref PacketReader r)
    {
        // The host's input sees the bodies at the tick's pose (GameSandboxRide.cs, AimShift), so its actions are judged
        // there as a client's are. (The input once ran with the ridden ship at its drawn pose, and F on a door beside the
        // player said "too far away" in orbit, Karl 2026-11-24: PR 642 swapped the tick's poses back here.)
        var drawn = _rideDrawn != null;
        if (drawn)
            RideTickPose(); // (only if an action ever comes from inside the render's window)
        try
        {
            var why = SandboxAct(me, ref r, SandboxNow);
            if (why != null)
                BuildSounds.Play(BuildSound.Refuse, default); // (a client's comes with its notice)
            return why;
        }
        catch (Exception ex) when (!SandboxActRethrow)
        {
            SandboxActTrips++;
            if (!_sbActLogged)
            {
                _sbActLogged = true;
                CrashLog.Report("sandbox action exception on the host (recovered, the action was refused)", ex);
            }
            return "that didn't work (an error was logged)";
        }
        finally
        {
            if (drawn)
                RideDrawnPose();
        }
    }

    /// <summary>The self-test: one action's bytes (its kind and fields) as if the player sent it.</summary>
    internal string? SelfTestAct(Player me, ReadOnlySpan<byte> bytes)
    {
        var r = new PacketReader(bytes);
        return SandboxActGuarded(me, ref r);
    }

    /// <summary>Server: one action from a player (the local host's own go straight here). Returns why it was refused, or null.</summary>
    private string? SandboxAct(Player p, ref PacketReader r, double now)
    {
        return SandboxActDo(p, ref r, now);
    }

    private string? SandboxActDo(Player p, ref PacketReader r, double now)
    {
        if (!SandboxOn)
            return null;
        var kind = (CActKind)r.U8();
        if (kind == CActKind.Resync)
            return SandboxResyncAct(p, ref r); // (the dead see the constructs too)
        if (kind == CActKind.Faction)
            return SandboxFactionAct(p, ref r); // (dead or alive: GameSandboxFactions.cs)
        if (!p.Alive)
            return null;
        var eye = p.Eye;
        var hands = SandboxHands;
        SandboxRules();
        SandboxAidReach(p, eye); // (the Build Gantry: reach from the station)
        switch (kind)
        {
            case CActKind.Spawn:
            case CActKind.ClearSpawns:
                return SandboxSpawnAct(p, kind, ref r); // the Spawn tab (GameSandboxSpawns.cs)
            case CActKind.Snap:
                return SandboxSnapAct(p, ref r, eye);
            case CActKind.BuildAid:
                return SandboxAidAct(p, ref r, eye);
            case CActKind.Connector:
                return SandboxConnectorAct(p, ref r); // ropes and springs (GameSandboxConnectors.cs)
            case CActKind.NoCollide:
                return SandboxNoCollideAct(p, ref r);
            case CActKind.PatchCell:
            {
                var body = r.U16();
                var part = r.U16();
                return SandboxHands.PatchCell(Constructs, p.Id, p.Eye, body, part);
            }
            case CActKind.Harpoon:
                return SandboxHarpoonAct(p, r.U8()); // harpoon lines (GameSandboxHarpoon.cs)
            case CActKind.OpeningSkip:
                return OpeningSkipAct(p); // the survival opening (GameSandboxOpening.cs)
            case CActKind.QuarrySkip:
            case CActKind.ErrandDrop:
                return null; // (the penal colony's duty and errands, removed 2026-11-17: their kinds keep their bytes)
            case CActKind.Crew:
            {
                var body = r.U16();
                var uid = r.U32();
                var op = r.U8();
                if (op == (byte)CrewOrder.Bench)
                {
                    var bop = r.U8();
                    var value = (int)r.U32();
                    return CrewBenchAct(p, body, uid, bop, value); // (the crew hiring bench: GameCrewBench.cs)
                }
                return op <= (byte)CrewOrder.Sign ? CrewOrderAct(p, body, uid, (CrewOrder)op) : $"no crew order {op}"; // (GameCrewHire.cs)
            }
            case CActKind.Mend:
            {
                var body = r.U16();
                var part = r.U16();
                return BreakdownMendAct(p, body, part); // (the rust bucket's breakdowns: GameSandboxBreakdowns.cs)
            }
            case CActKind.ShellLeave:
                return ShellLeaveAct(p); // robot shells (GameRobotShell.cs)
            case CActKind.NavOrder:
                return NavOrderAct(p, ref r); // an order for a ship from the command view (GameNav.cs)
            case CActKind.Fleet:
                return FleetAct(p, ref r); // a player's fleet group (GameCrewFleetPlayers.cs)
            case CActKind.Track:
                return SandboxTrackAct(p, ref r, eye);
            case CActKind.WorldRoute:
            case CActKind.WorldRouteEdit:
                return SandboxWorldLinkAct(p, kind, ref r); // world links (GameSandboxWorldLinks.cs)
            case CActKind.Bench:
                return SandboxBenchAct(p, ref r);
            case CActKind.Ordnance:
                return SandboxOrdnanceBuild(p, ReadLong(ref r));
            case CActKind.Vehicle:
                return SandboxVehicleAct(p, ref r); // a faction vehicle made at spawn time (GameSandboxVehicles.cs)
            case CActKind.FactionVehicle:
                return SandboxFactionVehicleAct(p, ref r); // by role and tier, or a convoy (GameSandboxVehicles.cs)
            case CActKind.MakeEngine:
                return SandboxMakeEngineAct(p, ref r); // the Engine Kit's engine in front of the player (GameSandboxEngines.cs)
            case CActKind.Aircraft:
                return SandboxAircraftAct(p, ref r); // flying with a bot pilot, by shape or by air role (GameSandboxAircraft.cs)
            case CActKind.Sculpt:
                return SandboxSculptAct(p, ref r, eye, now);
            case CActKind.Tool:
            {
                var asked = ConstructToolWire.From(r.U8());
                if (ShellToolRefusal(p, asked) is { } only)
                    return only; // (a shell frame whose module is its only tool: the Mining Shell's drill arm, GameShellHopper.cs)
                return hands.SetTool(p.Id, asked, Constructs, eye, p.Yaw);
            }
            case CActKind.NudgeBegin:
            case CActKind.NudgeSteer:
            case CActKind.NudgeEnd:
                return SandboxNudgeAct(p, kind, ref r, eye);
            case CActKind.Grab:
            case CActKind.GrabSteer:
            case CActKind.GrabRelease:
            case CActKind.GrabThrow:
            case CActKind.GrabFreeze:
            case CActKind.FreezePiece:
            case CActKind.UnfreezeAll:
                return SandboxPhysGunAct(p, kind, ref r);
            case CActKind.Attach:
            {
                var body = r.U16();
                var part = r.U16();
                var socket = r.U8();
                var variant = r.U8();
                return hands.BeginAttach(Constructs, p.Id, eye, body, part, socket, variant, now);
            }
            case CActKind.PlaceNew:
            {
                if (ReadRiderPose(ref r, true, out var at, out var normal, out _) is { } bad) // (in the rider's frame: protocol 500)
                    return bad;
                var yaw = r.F32();
                var turn = r.U8();
                var flags = r.U8();
                if (!float.IsFinite(yaw))
                    return "bad place";
                // (ConstructPlace.Pose finds the surface again under the point the client chose)
                return hands.BeginPlaceNew(Constructs, p.Id, eye, at, normal, yaw, turn, flags, now);
            }
            case CActKind.Join:
            {
                var body = r.U16();
                return hands.Join(Constructs, p.Id, eye, body, r.U16());
            }
            case CActKind.Remove:
            {
                var body = r.U16();
                var part = r.U16();
                return hands.BeginRemove(Constructs, p.Id, eye, body, part, now);
            }
            case CActKind.FreeformWeld:
            {
                var body = r.U16();
                var part = r.U16();
                var body2 = r.U16();
                return hands.BeginFreeform(Constructs, p.Id, eye, body, part, body2, r.U16(), now);
            }
            case CActKind.FreeformCut:
            {
                var body = r.U16();
                var part = r.U16();
                return hands.FreeformCut(Constructs, p.Id, eye, body, part, r.U8());
            }
            case CActKind.SeamBreak:
            {
                var body = r.U16();
                var part = r.U16();
                return hands.BreakSeam(Constructs, p.Id, eye, body, part, r.U16());
            }
            case CActKind.ModControl:
            {
                var body = r.U16();
                var part = r.U16();
                var control = r.U8();
                return hands.ModuleControl(Constructs, p.Id, body, part, control, eye, r.Vec());
            }
            case CActKind.SocketWeld:
            {
                var body = r.U16();
                var part = r.U16();
                var socket = r.U8();
                var w = new WeldTarget { Body = r.U16(), Part = r.U16(), Socket = r.U8(), At = r.Vec(), Dir = r.U8() };
                var angle = SocketWeld.FromWire(r.U16());
                if (!float.IsFinite(w.At.X + w.At.Y + w.At.Z) || w.Dir > 5)
                    return "bad attachment";
                return hands.BeginSocketWeld(Constructs, p.Id, eye, body, part, socket, w, angle, now);
            }
            case CActKind.PointWeld:
            {
                var body = r.U16();
                var src = new WeldTarget { Body = body, Part = r.U16(), Socket = SocketWeld.FacePoint, At = r.Vec(), Dir = r.U8() };
                var w = new WeldTarget { Body = r.U16(), Part = r.U16(), Socket = SocketWeld.FacePoint, At = r.Vec(), Dir = r.U8() };
                var angle = SocketWeld.FromWire(r.U16());
                if (!float.IsFinite(w.At.X + w.At.Y + w.At.Z + src.At.X + src.At.Y + src.At.Z) || w.Dir > 5 || src.Dir > 5)
                    return "bad attachment";
                return hands.BeginPointWeld(Constructs, p.Id, eye, body, src, w, angle, now);
            }
            case CActKind.Paint:
            {
                var body = r.U16();
                var mode = r.U8();
                var index = r.U16();
                var rgb = (uint)(r.U8() << 16 | r.U8() << 8 | r.U8());
                return hands.Paint(Constructs, p.Id, eye, body, (PaintMode)(mode & 3), (mode & 4) != 0, index, ConstructPaint.SetBit | rgb);
            }
            case CActKind.Texture:
            {
                var body = r.U16();
                var mode = r.U8();
                var index = r.U16();
                var finish = ConstructFinish.ReadName(ref r);
                return hands.Finish(Constructs, p.Id, eye, body, (PaintMode)(mode & 3), index, finish);
            }
            case CActKind.Material:
            {
                var body = r.U16();
                var mode = r.U8();
                var index = r.U16();
                var material = PartMaterials.ReadName(ref r);
                return hands.Rematerial(Constructs, p.Id, eye, body, (PaintMode)(mode & 3), index, material);
            }
            case CActKind.Fuse:
            {
                var body = r.U16();
                var mode = (FuseMode)r.U8();
                var index = r.U16();
                int n = r.U16();
                if (n > ConstructEdits.MaxFuseParts)
                    return "too many parts selected";
                var list = new ushort[n];
                for (var k = 0; k < n; k++)
                    list[k] = r.U16();
                var why = hands.Fuse(Constructs, p.Id, eye, body, mode, index, list, out var done);
                if (why == null && done.Length > 0)
                    hands.Notices.Add((p.Id, done));
                return why;
            }
            case CActKind.Remover:
            {
                int n = r.U16();
                if (n > ConstructEdits.MaxRemoveTargets)
                    return "too many things selected";
                var targets = new RemoveTarget[n];
                for (var k = 0; k < n; k++)
                    targets[k] = new RemoveTarget(r.U16(), r.U8() != 0, r.U16());
                return hands.Remover(Constructs, p.Id, eye, targets, out _, out _);
            }
            case CActKind.Cancel:
                hands.Cancel(p.Id);
                return null;
            case CActKind.Use:
            {
                var body = r.U16();
                var part = r.U16();
                if (ServiceUse(p, eye, body, part, out var serviceWhy))
                    return serviceWhy; // (a Service Shell at a machine's hatch, or a task in its level: GameService.cs)
                if (SandboxEvaUse(p, body, part, out var evaHandled) is var evaWhy && evaHandled)
                    return evaWhy; // (a suit locker or an MMU dock: GameSandboxEva.cs)
                if (ConstructAmmo.FillInHand(Constructs, ref hands.Hand(p.Id), eye, body, part, hands.InfiniteParts) is { } filled)
                    return filled; // (a magazine in hand at a store: filled from it, or swapped for a fitted one, ConstructAmmo.cs)
                if (SandboxHoseUse(p, body, part, out var hoseWhy))
                    return hoseWhy; // (a hose part: take, plug, unplug or hang back its hose; GameSandboxWorldLinks.cs)
                if (Constructs.Get(body) is { Loose: true, PartCount: 1 } module && ToolUpgrades.Current.ModuleOf(module.Parts[0].Def) != null)
                    return hands.FitUpgrade(Constructs, p.Id, eye, module); // (a tool upgrade: fitted, ConstructEditsUpgrades.cs)
                if (Constructs.Get(body) is { } lf && part < lf.PartCount && ConstructRide.LadderOfFoot(lf, part) is var footOf and >= 0)
                    part = (ushort)footOf; // (a boarding hatch's lowered ladder: F there is F on the ladder it lowers, so it is climbed)
                if (Constructs.Get(body) is { } lh && part < lh.PartCount && lh.DefOf(part).LadderTop > 0 && !LadderOnShutDoor(lh, part) && ConstructRide.OpenWay(Constructs, lh, part))
                    return ""; // (a ladder in a shaft: its shut deck hatch, belly door or stowed sections open on F, and F again climbs it)
                if (Constructs.Get(body) is { } lc && part < lc.PartCount && lc.DefOf(part).LadderTop > 0 && !LadderOnShutDoor(lc, part))
                    return SandboxGrabOn(p, lc, part, ladder: true); // (a vertical ladder: climbed up or down, ConstructRide.ClimbLadder)
                if (Constructs.Get(body) is { } bc && part < bc.PartCount && bc.DefOf(part).Boarding)
                    return SandboxGrabOn(p, bc, part); // (a grab handle, a boarding ladder, a step plate: ba01)
                if (ShellPodUse(p, body, part, out var podded))
                    return podded; // (in a robot shell, F in an empty shell pod's frame: folded away, back to the body; GameShellPod.cs)
                if (ShellDockUse(p, eye, body, part, out var docked))
                    return docked; // (in a robot shell, F on a free Robot Shell Dock: clamped on, back to the body; GameRobotShell.cs)
                if (Constructs.Get(body) is { NetState.Cuts: > 0 } nc && part < nc.PartCount && DesignParts.PlainForSplice(nc.DefOf(part)) && NetSpliceUse(p, eye, body) is { } spliced)
                    return spliced; // (a cut service cable within reach of a design's floor or wall: spliced by hand through its hatch, GameServiceNetwork.cs)
                var used = hands.Use(Constructs, p.Id, eye, body, part);
                if (used == ConstructEdits.NothingToUse && Constructs.Get(body) is { Anchored: false, Loose: false } gc && OutsideOf(p, gc))
                    return SandboxGrabOn(p, gc, part) is { } nogrip ? used : null; // (a vehicle's side from outside it: grab on and climb aboard)
                return used;
            }
            case CActKind.KeyPress:
            {
                var body = r.U16();
                var part = r.U16();
                return hands.KeyPress(Constructs, eye, body, part, (char)r.U8());
            }
            case CActKind.PartText:
            {
                var body = r.U16();
                var part = r.U16();
                var slot = r.U8();
                var text = r.Text(LogicText.MaxChars);
                return hands.PartText(Constructs, p.Id, eye, body, part, slot, text, Constructs.Get(body) is { } tc ? SandboxConfigRefusal(tc, p.Id) : null);
            }
            case CActKind.PanelTouch:
            {
                var body = r.U16();
                var part = r.U16();
                var panel = r.U8();
                var region = r.U8();
                return hands.PanelTouched(Constructs, p.Id, eye, body, part, panel, region, ServerTick, Constructs.Get(body) is { } tc2 ? SandboxConfigRefusal(tc2, p.Id) : null);
            }
            case CActKind.LineRecipe:
            {
                var body = r.U16();
                var console = r.U16();
                var machine = r.U16();
                var value = r.U16();
                var flags = r.U8();
                return hands.LineRecipe(Constructs, p.Id, eye, body, console, machine, value, (flags & 1) != 0, Constructs.Get(body) is { } lc ? SandboxConfigRefusal(lc, p.Id) : null);
            }
            case CActKind.ExtruderSection:
            {
                var body = r.U16();
                var machine = r.U16();
                var profile = r.U8();
                var ew = r.U16();
                var eh = r.U16();
                var ewall = r.U16();
                var mask = (ulong)r.U32() | (ulong)r.U32() << 32;
                var elen = r.U16();
                var ecount = r.U16();
                var equeue = r.U8() != 0;
                return hands.ExtruderSection(Constructs, p.Id, eye, body, machine, new ExtruderPick(profile, ew, eh, ewall, mask, elen, ecount), equeue, Constructs.Get(body) is { } ec ? SandboxConfigRefusal(ec, p.Id) : null);
            }
            case CActKind.CraftOrder:
            {
                var body = r.U16();
                var term = r.U16();
                var shape = r.U8();
                var mask = (ulong)r.U32() | (ulong)r.U32() << 32;
                var kw = r.U16();
                var kh = r.U16();
                var kl = r.U16();
                var wall = r.U16();
                var mat = r.U8();
                var part = r.U16();
                var count = r.U16();
                if (shape > (byte)ExShape.Wing || mat > RecyclingTable.Current.Materials.Length)
                    return "a bad order";
                var what = new WorkOrder { Key = new ExtrusionKey(mask, kw, kh, kl, mat, false, (ExShape)shape, wall), Part = part, Count = count };
                return hands.CraftOrder(Constructs, p.Id, eye, body, term, what, 0, Constructs.Get(body) is { } cc ? SandboxConfigRefusal(cc, p.Id) : null);
            }
            case CActKind.CraftNamed:
            {
                var body = r.U16();
                var term = r.U16();
                var count = r.U16();
                var name = r.Text(ConstructParts.MaxRuntimeName);
                var pressed = Pressed.IsName(name) ? WorkOrders.PressedOrder(name, count) : AssembledParts.Order(name, count); // (a pressed part by its key, Press phase 4; a rack or a design an Assembler makes)
                if (!HullLoft.IsFormedName(name) && !HullLoft.IsCutName(name) && pressed == null) // (a cut part by its key: a Laser Cutter's, laser cutter phase 4)
                    return Pressed.IsName(name) ? "not a pressed part" : "a bad order";
                return hands.CraftOrder(Constructs, p.Id, eye, body, term, (pressed ?? ConstructPanelFormer.Order(name, count)) with { Count = count }, 0, Constructs.Get(body) is { } cn ? SandboxConfigRefusal(cn, p.Id) : null);
            }
            case CActKind.PanelDesign:
            {
                var op = r.U8();
                var name = r.Text(PlayerBlueprints.MaxName);
                var key = r.Text(ConstructParts.MaxRuntimeName);
                return op == 0 ? PanelDesigns.Remove(Constructs, name) : PanelDesigns.Set(Constructs, name, key);
            }
            case CActKind.CraftCancel:
            {
                var body = r.U16();
                var term = r.U16();
                var oid = r.U16();
                return hands.CraftOrder(Constructs, p.Id, eye, body, term, default, oid, Constructs.Get(body) is { } cc2 ? SandboxConfigRefusal(cc2, p.Id) : null);
            }
            case CActKind.Station:
                return SandboxStationAct(ref r, p, eye);
            case CActKind.Gantry:
                return SandboxGantryAct(ref r, p, eye); // (GameShellGantry.cs)
            case CActKind.Link:
                return SandboxLinkAct(ref r, p); // (GameSandboxLinked.cs)
            case CActKind.Lifter:
                return SandboxLifterAct(ref r, p, eye); // (GameSandboxLifter.cs)
            case CActKind.WebState:
            {
                var body = r.U16();
                var part = r.U16();
                var scroll = r.U16();
                var inner = r.U8();
                var at = r.F32();
                // (the configure tool's rule, without its reach: the leader may have walked off. Refused quietly: this comes four times a second)
                if (Constructs.Get(body) is { } wc && part < wc.PartCount && wc.DefOf(part).IsWeb && wc.Parts[part].Media is { } wm && hands.Contested(wc, p.Id) == null && SandboxConfigRefusal(wc, p.Id) == null
                    && ConstructMedia.WebState(wm, p.Id, scroll, inner, at, ServerTick))
                {
                    ConstructMedia.WriteWeb(_sbWeb, body, part, wm);
                    Net.Broadcast(_sbWeb.Span, PacketReliability.ReliableOrdered);
                }
                return null;
            }
            case CActKind.Media:
            {
                var body = r.U16();
                var part = r.U16();
                var op = r.U8();
                var line = r.U8();
                var seq = r.U32();
                var entry = r.Text(MediaEntry.MaxChars);
                if (op > (byte)MediaOp.Go)
                    return null;
                return hands.MediaAct(Constructs, p.Id, eye, body, part, (MediaOp)op, line, seq, entry, ServerTick, Constructs.Get(body) is { } mc ? SandboxConfigRefusal(mc, p.Id) : null);
            }
            case CActKind.AnalogLever:
            {
                var body = r.U16();
                var part = r.U16();
                var value = r.U16();
                var final = r.U8() != 0;
                var y = r.U16();
                return hands.AnalogSet(Constructs, p.Id, eye, body, part, AnalogLever.FromWire(value), AnalogLever.FromWire(y), final);
            }
            case CActKind.Stand:
                if (SpaceSeated(p) && !SpaceCanStand(p))
                    return "you can't get out in space: there's no deck to stand on"; // (onto a deck of the ship's own only: GameSpaceStart.cs)
                SandboxStand(p, teleport: true);
                return null;
            case CActKind.Rack:
            {
                var pick = r.U16(); // (protocol 90: part ids are two bytes)
                return pick == 0 ? hands.TakeFromRack(World.Map.Sandbox, p.Id, p.Position, Constructs, eye, p.Yaw) : hands.TakePart(SandboxPartsMenu ? World.Map.Sandbox : null, p.Id, (ushort)(pick - 1), Constructs, eye, p.Yaw);
            }
            case CActKind.TakeMade:
            {
                var made = PartRef.Read(ref r); // (protocol 299: a made part from the Tab inventory, by key)
                if (!Extrusion.IsRuntimeId(made) || SandboxInv.Of(p.Id).Count(made) == 0 && SandboxBeacon(p.Id).CountOf(made) == 0)
                    return "you hold none of that made part"; // (only a key the player's count holds, or their network lists: inventories phase 4)
                return hands.TakePart(SandboxPartsMenu ? World.Map.Sandbox : null, p.Id, made, Constructs, eye, p.Yaw);
            }
            case CActKind.Blueprint:
                return SandboxSpawnBlueprint(p, r.U16()); // (protocol 227: two bytes, past 255 blueprints)
            case CActKind.SpawnPrepare:
                return SandboxSpawnPrepareAct(p, ref r, now); // (GameSandboxBlueprintGhost.cs)
            case CActKind.SpawnDesign:
                return SandboxSpawnDesign(p, ref r); // (GameSandboxDesigns.cs)
            case CActKind.DockDesign:
                return SandboxDockAct(p, ref r); // (a ship rebuilt at a Ship Docking Station: GameSandboxDock.cs)
            case CActKind.SlicePieces:
                return SandboxSlicePiecesAct(p, ref r); // (a sliced design sent to the works: GameSandboxSlice.cs)
            case CActKind.PlanBlueprint:
                return SandboxPlanBlueprintAct(p, ref r); // (a blueprint sent to the works from a Planner Console: GameSandboxPlanBlueprint.cs)
            case CActKind.SpiderCut:
                return SpiderCutAct(p, r.U8()); // (the Spider's cutter and its crawl: GameSpiderCutter.cs)
            case CActKind.NetworkRounds:
                return NetworkRoundsAct(p, r.U16(), r.U8() != 0); // (the Services map's toggle: GameNetworkShells.cs)
            case CActKind.NetworkLink:
                return NetworkLinkAct(p, r.U16(), r.U16(), r.U8()); // (a Service Shell driven from the panel: GameNetworkDrive.cs)
            case CActKind.NetworkDrive:
                return NetworkDriveAct(p, r.U16(), r.U8(), r.U8(), r.U8(), r.U8(), r.U8(), r.U8());
            case CActKind.SpawnPlace:
            {
                var token = r.U16();
                if (ReadRiderPose(ref r, false, out var at, out _, out _) is { } bad) // (in the rider's frame: protocol 500)
                    return bad;
                return SandboxSpawnPlaceAct(p, token, at, r.F32());
            }
            case CActKind.SpawnCancel:
                return SandboxSpawnCancelAct(p, r.U16());
            case CActKind.Drop:
                if (Constructs.HoseLetGo(p.Id))
                    return null; // (the hose's receiver first: it reels back)
                return hands.Drop(Constructs, p.Id, p.Position, p.Yaw);
            case CActKind.PickUp:
                return hands.PickUp(Constructs, p.Id, eye, r.U16());
            case CActKind.HandTake:
                return hands.HandTake(Constructs, p.Id, eye, r.U16());
            case CActKind.HandDrop:
            {
                var frameBody = r.U16();
                var frameSeg = r.U8();
                var at = r.Vec();
                if (!float.IsFinite(at.X + at.Y + at.Z))
                    return "bad drop";
                if (frameBody != 0)
                {
                    if (Constructs.Get(frameBody) is not { } fb || frameSeg > fb.JointCount)
                        return "that isn't there any more";
                    at = ConstructRide.ToWorld(fb, frameSeg, at); // (the rider's frame at the tick's pose, where the server's eye is)
                }
                if (hands.Hand(p.Id).Tool == ConstructTool.Hands && Constructs.HoseLetGo(p.Id))
                    return null; // (the hose's receiver first: it reels back)
                return hands.DropAt(Constructs, p.Id, eye, at, p.Yaw, SandboxCarry(p, eye));
            }
            case CActKind.Wire:
            {
                var body = r.U16();
                var from = r.U16();
                var to = r.U16();
                var toBody = r.U16();
                return hands.Wire(Constructs, p.Id, eye, body, from, to, toBody);
            }
            case CActKind.Unwire:
            {
                var body = r.U16();
                return hands.Unwire(Constructs, p.Id, eye, body, r.U16());
            }
            case CActKind.Setting:
            {
                var body = r.U16();
                return hands.CycleSetting(Constructs, p.Id, eye, body, r.U16());
            }
            case CActKind.Configure:
                return SandboxConfigureAct(p, ref r, eye);
            case CActKind.SeatKeys:
                hands.Hand(p.Id).SeatKeys = (ushort)((r.U8() & 127) << 8);
                return null;
            case CActKind.RadarLock:
            {
                var body = r.U16();
                var target = r.U16();
                ref var sh = ref hands.Hand(p.Id);
                if (!sh.Seated || sh.SeatBody != body || Constructs.Get(body) is not { } craft)
                    return "not in a seat of that craft";
                return ConstructRadar.SetLock(Constructs, craft, target);
            }
            case CActKind.Dampeners:
            {
                var body = r.U16();
                ref var sh = ref hands.Hand(p.Id);
                if (!sh.Seated || sh.SeatBody != body || Constructs.Get(body) is not { } craft)
                    return "not in a seat of that craft";
                return ConstructFlight.ToggleDampeners(Constructs, craft);
            }
            case CActKind.Stability:
            {
                var body = r.U16();
                ref var sh = ref hands.Hand(p.Id);
                if (!sh.Seated || sh.SeatBody != body || Constructs.Get(body) is not { } craft)
                    return "not in a seat of that craft";
                return ConstructFlight.ToggleStability(Constructs, craft);
            }
            case CActKind.Flashlight:
                p.Flashlight = r.U8() != 0; // (replicated in the snapshot's fast entry: GameSandboxFlashlight.cs)
                return null;
            case CActKind.MmuOff:
                return SandboxMmuOff(p); // (GameSandboxEva.cs)
            case CActKind.MouseSteer:
            {
                var body = r.U16();
                ref var sh = ref hands.Hand(p.Id);
                if (!sh.Seated || sh.SeatBody != body || Constructs.Get(body) is not { } craft)
                    return "not in a seat of that craft";
                return ConstructFlight.ToggleMouseSteer(Constructs, craft);
            }
            case CActKind.LandingGear:
            {
                var body = r.U16();
                ref var sh = ref hands.Hand(p.Id);
                if (!sh.Seated || sh.SeatBody != body || Constructs.Get(body) is not { } craft)
                    return "not in a seat of that craft";
                return ConstructDoors.ToggleGear(Constructs, craft);
            }
            case CActKind.Reactor:
            case CActKind.Thrusters:
            {
                var body = r.U16();
                ref var sh = ref hands.Hand(p.Id);
                if (!sh.Seated || sh.SeatBody != body || Constructs.Get(body) is not { } craft)
                    return "not in a seat of that craft";
                if (sh.SeatPart != craft.DriveSeat)
                    return "only the pilot's seat shuts the ship down";
                return kind == CActKind.Reactor ? ConstructShutdown.ToggleReactor(Constructs, craft) : ConstructShutdown.ToggleThrusters(Constructs, craft);
            }
            case CActKind.StoreIn:
            case CActKind.TakeStored:
            {
                var body = r.U16();
                var part = r.U16();
                var slot = r.U8();
                return kind == CActKind.StoreIn ? hands.StoreHeld(Constructs, p.Id, eye, body, part, slot) : hands.TakeStored(Constructs, p.Id, eye, body, part, slot);
            }
            case CActKind.BeaconMaterial:
                return hands.TakeNetworkMaterial(Constructs, p.Id, eye, r.U8());
            case CActKind.TerminalPull:
            {
                var body = r.U16();
                var part = r.U16();
                var id = r.U16();
                var pullFlags = r.U8();
                if ((pullFlags & 4) != 0)
                {
                    id = PartRef.Read(ref r); // (protocol 301: a made part's row, by key)
                    if (!Extrusion.IsRuntimeId(id) || (pullFlags & 2) != 0)
                        return "no such item";
                }
                return hands.TerminalPull(Constructs, p.Id, eye, body, part, id, (byte)(pullFlags & 3));
            }
            case CActKind.Stow:
                return hands.Stow(p.Id);
            case CActKind.Draw:
                return hands.DrawFromPack(p.Id);
            case CActKind.Bin:
            {
                var body = r.U16();
                return hands.UseBin(Constructs, p.Id, eye, body, r.U16(), GravityFrames.Forward(p.Position, p.Yaw, p.Pitch));
            }
            case CActKind.RackDrop:
            {
                var body = r.U16();
                return hands.RackDrop(Constructs, p.Id, eye, GravityFrames.Forward(p.Position, p.Yaw, p.Pitch), body, r.U16());
            }
            case CActKind.Rider:
            {
                var body = r.U16();
                var route = r.U16();
                var at = r.U16();
                return hands.TakeRider(Constructs, p.Id, eye, p.Yaw, body, route, at, r.U8() != 0);
            }
            case CActKind.Route:
            {
                var body = r.U16();
                var ts = r.U8();
                var from = r.U16();
                var fromPort = r.U8();
                var parent = r.U16(); // (CRoute.NoParent: from a part)
                var parentSeg = r.U16();
                var junction = ReadCm(ref r);
                var to = r.U16();
                var toPort = r.U8();
                int count = r.U16();
                if (count > Construct.MaxNodesPerRoute)
                    return "too many nodes";
                Span<CRouteNode> nodes = count <= 64 ? stackalloc CRouteNode[64] : new CRouteNode[count];
                for (var i = 0; i < count; i++)
                {
                    var host = r.U16();
                    nodes[i] = new CRouteNode { Host = host, Pos = ReadCm(ref r) };
                }
                return hands.Route(Constructs, p.Id, eye, body, (RouteType)(ts & 15), from, fromPort, parent, parentSeg, junction, nodes[..count], to, toPort);
            }
            case CActKind.RouteEdit:
            {
                var body = r.U16();
                var op = r.U8();
                var route = r.U16();
                var node = r.U16();
                var source = r.U16();
                var to = r.U16();
                var pos = ReadCm(ref r);
                var host = r.U16();
                return op > (byte)RouteEditOp.Size ? "no such edit" : hands.RouteEdit(Constructs, p.Id, eye, body, (RouteEditOp)op, route, node, source, to, pos, host);
            }
            case CActKind.Loom:
            {
                var body = r.U16();
                int links = r.U8();
                if (links > ConstructRoutes.LoomMaxLinks)
                    return "too many links";
                Span<int> route = stackalloc int[ConstructRoutes.LoomMaxLinks];
                Span<ushort> source = stackalloc ushort[ConstructRoutes.LoomMaxLinks];
                Span<ushort> to = stackalloc ushort[ConstructRoutes.LoomMaxLinks];
                for (var i = 0; i < links; i++)
                {
                    route[i] = r.U16();
                    source[i] = r.U16();
                    to[i] = r.U16();
                }
                int count = r.U8();
                if (count > ConstructRoutes.LoomMaxGuide)
                    return "too many nodes";
                Span<CRouteNode> guide = stackalloc CRouteNode[ConstructRoutes.LoomMaxGuide];
                for (var i = 0; i < count; i++)
                {
                    var host = r.U16();
                    guide[i] = new CRouteNode { Host = host, Pos = ReadCm(ref r) };
                }
                var normal = ReadCm(ref r);
                return hands.Loom(Constructs, p.Id, eye, body, route[..links], source[..links], to[..links], guide[..count], normal);
            }
            case CActKind.SeatLook:
            {
                ref var sh = ref hands.Hand(p.Id);
                var look = (short)r.U16() / 32767f * MathF.PI;
                if (sh.Seated)
                {
                    sh.SeatLook = look;
                    sh.HasSeatLook = true;
                }
                return null;
            }
        }
        return null;
    }

    /// <summary>Client (or the host itself): ask the server for an action. The host's own action is handled at once.</summary>
    public void SandboxSend(CActKind kind, ushort body = 0, ushort part = 0, ushort socket = 0, byte variant = 0, Vector3 at = default, float yaw = 0, ushort body2 = 0, Vector3? normal = null, byte flags = 0)
    {
        if (kind == CActKind.Tool && SandboxToolGated(ref part))
            return;
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)kind);
        switch (kind)
        {
            case CActKind.SpiderCut:
                w.U8((byte)part); // (the cutter's order: GameSpiderCutter.cs)
                break;
            case CActKind.NetworkRounds:
                w.U16(body).U8((byte)part); // (the Services map's rounds toggle: GameNetworkShells.cs)
                break;
            case CActKind.Tool:
                w.U8((byte)part);
                break;
            case CActKind.Attach:
                w.U16(body).U16(part).U8((byte)socket).U8(variant);
                break;
            case CActKind.PlaceNew:
                WriteRiderPose(w, at, normal ?? Vector3.UnitY, out _, frame: false).F32(yaw).U8(variant).U8(flags); // (the point and normal as the rider's frame writes them, protocol 500, a world point: free placement is on the ground; variant: the part's Rot24 turn)
                break;
            case CActKind.Join:
            case CActKind.Remove:
            case CActKind.Use:
            case CActKind.Unwire:
            case CActKind.Setting:
            case CActKind.Bin:
                w.U16(body).U16(part);
                break;
            case CActKind.RackDrop:
            case CActKind.RadarLock:
                w.U16(body).U16(part);
                break;
            case CActKind.Rider:
                w.U16(body).U16(part).U16(socket).U8(flags); // (protocol 487: the conveyor is a u16)
                break;
            case CActKind.StoreIn:
            case CActKind.TakeStored:
                w.U16(body).U16(part).U8((byte)socket); // (the slot)
                break;
            case CActKind.TerminalPull:
                w.U16(body).U16(part).U16(body2).U8((byte)socket); // (body2: the id; socket: the flags)
                break;
            case CActKind.Wire:
                w.U16(body).U16(part).U16(socket).U16(body2); // (from, to, to's construct)
                break;
            case CActKind.FreeformWeld:
                w.U16(body).U16(part).U16(body2).U16(socket); // (socket: the second body's part)
                break;
            case CActKind.FreeformCut:
                w.U16(body).U16(part).U8((byte)socket); // (socket: the weld)
                break;
            case CActKind.SeamBreak:
                w.U16(body).U16(part).U16(socket); // (socket: the other part)
                break;
            case CActKind.ModControl:
                w.U16(body).U16(part).U8(variant).Vec(at); // (variant: the control; at: the beam's point, body frame)
                break;
            case CActKind.Dampeners:
            case CActKind.Stability:
            case CActKind.MouseSteer:
            case CActKind.LandingGear:
            case CActKind.Reactor:
            case CActKind.Thrusters:
                w.U16(body);
                break;
            case CActKind.SeatKeys:
            case CActKind.BeaconMaterial:
                w.U8((byte)part);
                break;
            case CActKind.Blueprint:
                w.U16(part);
                break;
            case CActKind.Rack:
                w.U16(body); // (the pick: 0 the rack's next kind, n part id n - 1)
                break;
            case CActKind.PickUp:
            case CActKind.HandTake:
                w.U16(body);
                break;
            case CActKind.HandDrop:
                w.U16(body).U8((byte)part).Vec(at); // (body 0: a world point; else a point in that body's segment's frame, the rider's: protocol 499)
                break;
            case CActKind.KeyPress:
                w.U16(body).U16(part).U8(flags);
                break;
            case CActKind.AnalogLever:
                w.U16(body).U16(part).U16(socket).U8(flags).U16(body2); // (socket: the value, AnalogLever.ToWire; flags: 1 on letting go; body2: a Joystick's Y)
                break;
        }
        if (kind == CActKind.Tool && !IsServer)
            SandboxToolAsked((ConstructTool)part); // (shown at once; the server follows. The host's own request goes straight to SetTool, which must see the change)
        if (IsServer)
        {
            if (Local is { } me)
            {
                var r = new PacketReader(w.Span[1..]);
                if (SandboxActGuarded(me, ref r) is { } why)
                    SandboxSay(why);
            }
            return;
        }
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>
    /// This PC's tool request: in a story world putting a tool away takes out bare hands (GameStoryArms.cs). True when
    /// nothing is to be sent (never, since the warden's induction that held tools back went, 2026-11-17).
    /// </summary>
    private bool SandboxToolGated(ref ushort part)
    {
        if (Local is { } wearer && ShellToolRefusal(wearer, (ConstructTool)part) is { } only)
        {
            SandboxSay(only); // (the server refuses it the same way: GameShellHopper.cs)
            return true;
        }
        return false;
    }

    /// <summary>Client: a tool change shows at once, the part it puts away with it (ConstructEdits.SetTool decides the same).</summary>
    private void SandboxToolAsked(ConstructTool tool)
    {
        ref var h = ref SandboxHands.Hand(LocalId);
        if (h.Held != ConstructParts.None && (h.Tool != tool || tool == ConstructTool.None) && !ConstructEdits.KeepsHeld(tool, ConstructParts.Get(h.Held)))
        {
            h.HeldGone = h.Held;
            h.HeldGoneUntil = SandboxNow + SandboxToolLag;
            h.Held = ConstructParts.None;
        }
        h.Tool = tool;
        h.ToolAskedAt = SandboxNow;
    }

    public const double SandboxToolLag = 1.0; // seconds: a client's own tool change stands this long before the server's word overrides it

    private static Vector3 ReadCm(ref PacketReader r) => r.CmVec();

    private static PacketWriter Cm(PacketWriter w, Vector3 v) => w.CmVec(v);

    /// <summary>Client (or the host itself): a sign's message or a lamp bank's labels. The server checks it as the configure tool's.</summary>
    public void SandboxPartText(ushort body, int part, int slot, string text)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.PartText).U16(body).U16((ushort)part).U8((byte)slot).Str(LogicText.Clean(text));
        if (IsServer)
        {
            if (Local is { } me)
            {
                var r = new PacketReader(w.Span[1..]);
                if (SandboxActGuarded(me, ref r) is { } why)
                    SandboxSay(why);
            }
            return;
        }
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
    }

    private readonly PacketWriter _sbWeb = new();

    /// <summary>Client (or the host itself): where this peer's page is, when it leads a Browser Screen.</summary>
    public void SandboxWebState(ushort body, int part, ushort scroll, byte inner, float at)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.WebState).U16(body).U16((ushort)part).U16(scroll).U8(inner).F32(at);
        if (IsServer)
        {
            if (Local is { } me)
            {
                var r = new PacketReader(w.Span[1..]);
                SandboxActGuarded(me, ref r);
            }
            return;
        }
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>Client (or the host itself): a finger on a panel's button. The server checks it as the configure tool's.</summary>
    public void SandboxPanelTouch(ushort body, int part, int panel, int region)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.PanelTouch).U16(body).U16((ushort)part).U8((byte)panel).U8((byte)region);
        if (IsServer)
        {
            if (Local is { } me)
            {
                var r = new PacketReader(w.Span[1..]);
                if (SandboxActGuarded(me, ref r) is { } why)
                    SandboxSay(why);
            }
            return;
        }
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>
    /// Client (or the host itself): the recipe picker sets machine <paramref name="machine"/>'s recipe from Line Console <paramref name="console"/>
    /// (<paramref name="all"/>: every machine of its kind on that line). The server checks it as a finger on the console's button.
    /// </summary>
    public void SandboxLineRecipe(ushort body, int console, int machine, int value, bool all)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.LineRecipe).U16(body).U16((ushort)console).U16((ushort)machine).U16((ushort)Math.Clamp(value, 0, ushort.MaxValue)).U8((byte)(all ? 1 : 0));
        if (IsServer)
        {
            if (Local is { } me)
            {
                var r = new PacketReader(w.Span[1..]);
                if (SandboxActGuarded(me, ref r) is { } why)
                    SandboxSay(why);
            }
            return;
        }
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>
    /// Client (or the host itself): the Extruder's picker sets machine <paramref name="machine"/>'s Profile, Width, Height, Pipe wall and (Custom)
    /// cells in one act. The server checks it as a finger on the machine's Recipe button, and the sizes against its die.
    /// </summary>
    public void SandboxExtruderSection(ushort body, int machine, in ExtruderPick pick, bool queue = false)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.ExtruderSection).U16(body).U16((ushort)machine).U8(pick.Profile).U16(pick.W).U16(pick.H).U16(pick.Wall)
            .U32((uint)pick.Mask).U32((uint)(pick.Mask >> 32)).U16(pick.L).U16(pick.Count).U8(queue ? (byte)1 : (byte)0);
        if (IsServer)
        {
            if (Local is { } me)
            {
                var r = new PacketReader(w.Span[1..]);
                if (SandboxActGuarded(me, ref r) is { } why)
                    SandboxSay(why);
            }
            return;
        }
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>Client (or the host itself): an order at a Crafting Terminal (ConstructCrafting.cs). The server checks reach, power and the network, and says why not.</summary>
    public void SandboxCraftOrder(ushort body, int terminal, in WorkOrder what)
    {
        var w = SbW;
        if (what.Name != null)
        {
            w.Begin(Msg.CAct).U8((byte)CActKind.CraftNamed).U16(body).U16((ushort)terminal).U16(what.Count).Str(what.Name); // (a formed panel by its key)
            SandboxCraftSend(w);
            return;
        }
        var k = what.Key;
        w.Begin(Msg.CAct).U8((byte)CActKind.CraftOrder).U16(body).U16((ushort)terminal);
        w.U8((byte)k.Shape).U32((uint)k.Mask).U32((uint)(k.Mask >> 32)).U16(k.W).U16(k.H).U16(k.L).U16(k.Wall).U8(k.Material).U16(what.Part).U16(what.Count);
        SandboxCraftSend(w);
    }

    /// <summary>Client (or the host itself): keeps a panel design in the world's shared list (PanelDesigns.cs), or drops it.</summary>
    public void SandboxPanelDesign(string name, string key, bool keep = true)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.PanelDesign).U8((byte)(keep ? 1 : 0)).Str(name).Str(key);
        SandboxCraftSend(w);
    }

    /// <summary>Client (or the host itself): cancels one of a Crafting Terminal's orders.</summary>
    public void SandboxCraftCancel(ushort body, int terminal, ushort id)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.CraftCancel).U16(body).U16((ushort)terminal).U16(id);
        SandboxCraftSend(w);
    }

    private void SandboxCraftSend(PacketWriter w)
    {
        if (IsServer)
        {
            if (Local is { } me)
            {
                var r = new PacketReader(w.Span[1..]);
                if (SandboxActGuarded(me, ref r) is { } why)
                    SandboxSay(why);
            }
            return;
        }
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>Client (or the host itself): a Video Screen's or Music Player's list or transport. The server checks it as the configure tool's.</summary>
    public void SandboxMedia(ushort body, int part, MediaOp op, int line = 0, uint seq = 0, string entry = "")
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Media).U16(body).U16((ushort)part).U8((byte)op).U8((byte)line).U32(seq).Str(entry);
        if (IsServer)
        {
            if (Local is { } me)
            {
                var r = new PacketReader(w.Span[1..]);
                if (SandboxActGuarded(me, ref r) is { } why)
                    SandboxSay(why);
            }
            return;
        }
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>Client (or host): ask for a routed link the linking tool laid out (the server checks it all again).</summary>
    public void SandboxSendRoute(ushort body, RouteType type, int from, byte fromPort, int parent, int parentSeg, Vector3 junction, ReadOnlySpan<CRouteNode> nodes, int to, byte toPort)
    {
        var w = SbW;
        w.Reserve(64 + nodes.Length * 8); // (a long link outgrows the usual buffer)
        w.Begin(Msg.CAct).U8((byte)CActKind.Route).U16(body).U8((byte)type).U16((ushort)from).U8(fromPort).U16((ushort)parent).U16((ushort)parentSeg);
        Cm(w, junction).U16((ushort)to).U8(toPort).U16((ushort)nodes.Length);
        foreach (var n in nodes)
            Cm(w.U16(n.Host), n.Pos);
        SandboxSendBuilt(w);
    }

    /// <summary>Client (or host): the Loom lays these links along one run (the server plans it again from the same picks).</summary>
    public void SandboxSendLoom(ushort body, ReadOnlySpan<int> routes, ReadOnlySpan<ushort> sources, ReadOnlySpan<ushort> tos, ReadOnlySpan<CRouteNode> guide, Vector3 normal)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Loom).U16(body).U8((byte)routes.Length);
        for (var i = 0; i < routes.Length; i++)
            w.U16((ushort)routes[i]).U16(sources[i]).U16(tos[i]);
        w.U8((byte)guide.Length);
        foreach (var n in guide)
            Cm(w.U16(n.Host), n.Pos);
        Cm(w, normal);
        SandboxSendBuilt(w);
    }

    /// <summary>Client (or host): an edit of a routed link (delete, move a node, repair).</summary>
    public void SandboxSendRouteEdit(ushort body, RouteEditOp op, int route, int node, ushort source, ushort to, Vector3 pos = default, ushort host = 0)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.RouteEdit).U16(body).U8((byte)op).U16((ushort)route).U16((ushort)node).U16(source).U16(to);
        Cm(w, pos).U16(host);
        SandboxSendBuilt(w);
    }

    /// <summary>Client (or host): the attach tool patches a lift cell (ConstructLift.cs).</summary>
    public bool SandboxSeatedHere => SandboxOn && LocalId != byte.MaxValue && SandboxHands.Hand(LocalId).Seated;

    public void SandboxSendPatchCell(ushort body, int part)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.PatchCell).U16(body).U16((ushort)part);
        SandboxSendBuilt(w);
    }

    /// <summary>Client (or host): the welder's socket weld of piece <paramref name="body"/> (its part's socket) onto <paramref name="target"/> at <paramref name="degrees"/> (SocketWeld.cs).</summary>
    public void SandboxSendSocketWeld(ushort body, int part, int socket, in WeldTarget target, float degrees)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.SocketWeld).U16(body).U16((ushort)part).U8((byte)socket)
            .U16(target.Body).U16(target.Part).U8(target.Socket).Vec(target.At).U8(target.Dir).U16(SocketWeld.WireAngle(degrees));
        SandboxSendBuilt(w);
    }

    /// <summary>Client (or host): the welder's point weld of piece <paramref name="src"/> (a face point on it) onto the face point <paramref name="target"/> at <paramref name="degrees"/> (PointWeld.cs, board item pw01).</summary>
    public void SandboxSendPointWeld(in WeldTarget src, in WeldTarget target, float degrees)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.PointWeld).U16(src.Body).U16(src.Part).Vec(src.At).U8(src.Dir)
            .U16(target.Body).U16(target.Part).Vec(target.At).U8(target.Dir).U16(SocketWeld.WireAngle(degrees));
        SandboxSendBuilt(w);
    }

    private void SandboxSendBuilt(PacketWriter w)
    {
        if (IsServer)
        {
            if (Local is { } me)
            {
                var r = new PacketReader(w.Span[1..]);
                if (SandboxActGuarded(me, ref r) is { } why) // (the server's checks see the tick's pose: SandboxActGuarded)
                    SandboxSay(why);
            }
            return;
        }
        Net.SendToServer(w.Span, PacketReliability.ReliableOrdered);
    }

    // ---- The debug parts menu (UiSandboxParts.cs) ------------------------------------------------------------------

    /// <summary>Client (or host): ask for a part by id from the debug parts menu (the rack's request with a part id).</summary>
    public void SandboxTakePart(ushort id)
    {
        if (!Extrusion.IsRuntimeId(id))
        {
            SandboxSend(CActKind.Rack, body: (ushort)(id + 1));
            return;
        }
        // A made part from the Tab inventory: by its key (its id is this machine's own; protocol 299).
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.TakeMade);
        PartRef.Write(w, id);
        SandboxSendBuilt(w);
    }

    /// <summary>
    /// Server: the debug parts menu's blueprint button: the blueprint is built standing on the ground in front of the
    /// player, facing the way they look, far enough out that it doesn't land on them. Returns why it was refused, or null.
    /// </summary>
    internal string? SandboxSpawnBlueprint(Player p, int index)
    {
        if (SandboxMenuSpawnRefusal(p) is { } no)
            return no;
        var all = ConstructBuild.Blueprints;
        if (index < 0 || index >= all.Count)
            return "no such blueprint";
        var bp = all[index];
        var held = VehicleSpawn.HoldFor == p.Id; // (a ghost's: made ready in slices and held, GameSandboxBlueprintGhost.cs)
        if (!VehicleSpawner.AtOnce(bp, null) || held)
        {
            // Too big for one tick (a faction vehicle's file, the RV): set down a slice a tick, in front of them when it is ready.
            var ground = ConstructWorld.Ground(World.Query, p.Position + GravityFrames.FlatForward(p.Position, p.Yaw) * 6f);
            if (VehicleSpawn.RequestBlueprint(bp, ground, p.Yaw, p.Id, p.Id, _blueprintSpawned ??= BlueprintSpawned) is { } busy)
                return busy;
            if (!held)
                SandboxHands.Notices.Add((p.Id, VehicleSpawn.Pending > 1 ? $"placing the {bp.Name} ({VehicleSpawn.Pending - 1} ahead of it)" : $"placing the {bp.Name}"));
            return null;
        }
        if (SandboxBuildInFront(p, bp, null, out var why) is not { } c)
            return why;
        Constructs.Events.Add($"player {p.Id} spawned the {bp.Name} blueprint as construct {c.Id} (parts menu)");
        return null;
    }

    private VehicleSpawner.Finished? _blueprintSpawned;

    /// <summary>A big parts-menu blueprint is down (or isn't): the player who asked is told, and the story hears of it.</summary>
    private void BlueprintSpawned(Construct? c, string name, string why, byte who)
    {
        if (c == null)
        {
            SandboxHands.Notices.Add((who, why.Length > 0 ? why : $"the {name} couldn't be set down"));
            return;
        }
        Constructs.Events.Add($"player {who} spawned the {name} blueprint as construct {c.Id} (parts menu)");
        if (Players.TryGetValue(who, out var p))
            SandboxHands.Notices.Add((who, $"the {name} is down"));
    }

    /// <summary>Why the parts menu can't spawn a blueprint or a faction vehicle for this player now, or null.</summary>
    private string? SandboxMenuSpawnRefusal(Player p)
    {
        if (!SandboxOn)
            return "blueprints spawn only in Sandbox";
        if (!SandboxPartsMenu)
            return SandboxSurvivalOption ? "the parts menu is off in survival" : "the parts menu is off on this map";
        if (!p.Alive)
            return "you are dead";
        if (SandboxHands.Hand(p.Id).Seated)
            return "get out of the seat first";
        return null;
    }

    /// <summary>
    /// Server: a blueprint built standing on the ground in front of the player, facing the way they look, far enough out
    /// that it doesn't land on them; theirs. Null and why when it can't be. <paramref name="job"/>: its steps done already
    /// (a big blueprint's, a slice a tick: GameSandboxVehicles.cs), joined to the world here.
    /// </summary>
    internal Construct? SandboxBuildInFront(Player p, ConstructBuild.Blueprint bp, ConstructBuild.Blueprint? tow, out string why, ConstructBuild.GroundJob? job = null)
    {
        var fwd = GravityFrames.FlatForward(p.Position, p.Yaw); // (a planetoid: along its ground there)
        var probe = p.Position + fwd * 6f;
        var ground = ConstructWorld.Ground(World.Query, probe);
        var before = Constructs.Bodies.Count; // (what is built from here on is this spawn's: it, a trailer, its cargo)
        var c = job != null ? job.Join(ground, p.Yaw, out why) : ConstructBuild.BuildOnGround(Constructs, bp, ground, p.Yaw, out why, tow);
        if (c == null)
        {
            if (why.Length == 0)
                why = "the world is full of constructs";
            return null;
        }
        c.Owner = p.Id; // (spawned from the menu: theirs)
        // Out past its own size (a buggy is longer than a gate): its widest reach from its origin, plus a metre and a half.
        var reach = MathF.Max(MathF.Max(MathF.Abs(c.LocalMin.X), MathF.Abs(c.LocalMax.X)), MathF.Max(MathF.Abs(c.LocalMin.Z), MathF.Abs(c.LocalMax.Z)));
        var dist = MathF.Max(3f, reach + 1.5f);
        var g0 = ground;
        for (var tries = 0; ; tries++)
        {
            if (tries > 0 || MathF.Abs(dist - 6f) > 0.05f)
            {
                var g1 = ConstructWorld.Ground(World.Query, p.Position + fwd * dist);
                SandboxSpawnMove(before, g1 - g0); // (a planetoid: moved along its ground, a few metres, so it stays all but upright)
                g0 = g1;
            }
            // Spawned back to back (the inventory stays open): the last one may stand on the spot, so the next goes on past it.
            if (!ConstructPhysics.SpawnOverlaps(Constructs, before))
            {
                SandboxSpawnInherit(p.Id, before); // (in a moving ship: it moves with it)
                return c;
            }
            if (tries == 7)
                break;
            dist += MathF.Max(2 * reach + 1f, 2 * c.Radius);
        }
        for (var i = Constructs.Bodies.Count - 1; i >= before; i--)
            Constructs.Remove(Constructs.Bodies[i]);
        why = $"no room in front of you for the {bp.Name}";
        return null;
    }

    /// <summary>
    /// Server: every body from <paramref name="from"/> on (a spawn: it, a trailer, its cargo) takes on the motion of the frame
    /// player <paramref name="who"/> stands in, so a spawn in a ship in orbit or under way moves with the ship and comes down on its
    /// floor, not left behind at the ship's speed (ConstructEdits.InheritRide).
    /// </summary>
    internal void SandboxSpawnInherit(byte who, int from)
    {
        for (var i = from; i < Constructs.Bodies.Count; i++)
            SandboxHands.InheritRide(Constructs, who, Constructs.Bodies[i]);
    }

    /// <summary>A spawn moved as one: every body from <paramref name="from"/> on (it, a trailer), what cargo volumes carry following.</summary>
    private void SandboxSpawnMove(int from, Vector3 by)
    {
        for (var i = from; i < Constructs.Bodies.Count; i++)
        {
            var b = Constructs.Bodies[i];
            b.Pos += by;
            b.PrevPos = b.NetPos = b.NetFromPos = b.Pos;
            b.NetHistReset();
        }
        ConstructCargo.FollowAll(Constructs); // (what its cargo volumes carry moves with it)
    }

    // ---- Players in and on constructs ------------------------------------------------------------------------------

    /// <summary>After each movement step (server and the local prediction): a driver stays in the seat; anyone else is kept out of constructs (or stands on them).</summary>
    private void SandboxPlayer(Player p, ref MoveState s)
    {
        if (!SandboxOn || Constructs.Bodies.Count == 0)
            return;
        ref var h = ref SandboxHands.Hand(p.Id);
        if (IsServer && (h.Seated || s.RideBody != 0))
            (_sbRodeBody[p.Id], _sbRodeAt[p.Id]) = (h.Seated ? h.SeatBody : s.RideBody, SandboxNow);
        if (h.Seated && Constructs.Get(h.SeatBody) is { } c)
        {
            s.Position = ConstructEdits.SeatFeet(c, h.SeatPart);
            s.Velocity = h.SeatPart < c.PartCount ? ConstructRide.SurfaceVel(c, c.Parts[h.SeatPart].Seg, s.Position) : c.Vel; // (the seat's motion, turning too: what they leave with)
            s.Grounded = true;
            s.MantleTicks = 0;
            s.Stance = Stance.Stand; // (the seat takes Ctrl: the body doesn't crouch)
            ConstructRide.Clear(ref s); // (a seat is its own frame)
            return;
        }
        using var body = World.Body(s); // (a robot shell's frame: its size against the constructs too)
        Constructs.BlockPlayer(ref s, World.HeightOf(s.Stance), IsServer, p.Id, frame: p.FramedRider, doors: p.Bot == null || NavGraph.Current.SiteOf(s.Position, 2f) < 0);
        if (Constructs.LiftBodies.Count > 0 && p.Bot == null)
            ConstructLifterPush.Block(Constructs, ref s, World.HeightOf(s.Stance), _sepAtTick != 0 ? _sepAtTick : MoverPhysics.Clock, IsServer); // (a Loader Arm's piece in the air pushes them aside, or waits for them: ConstructLifterPush.cs)
        if (IsServer && Constructs.LastHitSpeed > RunOverSpeed && Constructs.LastHitBody is { } car)
            SandboxRunOver(p, ref s, car);
    }

    /// <summary>
    /// Board item ba01's grab-on (server): Use at a construct's side or a boarding part latches the player on in its frame
    /// and pulls them up onto the nearest top (ConstructRide.GrabOn; the climb runs in the shared movement step).
    /// </summary>
    /// <summary>
    /// Whether Use on a construct part with no use of its own may grab on at its side: only from outside it. A player
    /// aboard (riding it) or inside its bounds (a ship's deck, under its hull) gets nothing, or F on a locker or a pipe
    /// pulled them up onto the nearest top: onto the thing, or out through the hull onto the roof (2026-11-15).
    /// </summary>
    private static bool OutsideOf(Player p, Construct c)
    {
        if (p.Sim.RideBody == c.Id)
            return false;
        var at = c.ToLocal(p.Sim.Position + new Vector3(0, 0.9f, 0)); // (the body's middle, not the feet: standing on a deck plate puts the feet at its top)
        return at.X < c.LocalMin.X || at.Y < c.LocalMin.Y || at.Z < c.LocalMin.Z || at.X > c.LocalMax.X || at.Y > c.LocalMax.Y || at.Z > c.LocalMax.Z;
    }

    /// <summary>A ladder riding a shut event door's leaf (the Dray's belly hatch): F on it works the door (hands.Use) instead of a climb.</summary>
    internal static bool LadderOnShutDoor(Construct c, int part) => ConstructDoor.EventDoor(c, part) is var d and >= 0 && d != part && !ConstructDoors.TargetOpen(c, d);

    internal string? SandboxGrabOn(Player p, Construct c, int part, bool ladder = false)
    {
        if (!p.Alive)
            return "you are dead";
        if (SandboxHands.Hand(p.Id).Seated)
            return "get out of the seat first";
        if (p.Sim.Noclip)
            return "not while noclipping";
        // (it moved on since the player aimed: a little more reach the faster it goes)
        var slack = !c.MovesNow ? 0 : MathF.Min((c.Vel - p.Sim.Velocity).Length(), 12f) * 0.15f;
        using var body = World.Body(p.Sim); // (a robot shell's size on the rungs)
        var why = ladder ? ConstructRide.ClimbLadder(ref p.Sim, c, part, World.HeightOf(Stance.Stand), frame: p.FramedRider, look: p.Pitch)
            : ConstructRide.GrabOn(ref p.Sim, c, part, World.HeightOf(p.Sim.Stance), slack, frame: p.FramedRider);
        if (why == null)
            Constructs.Events.Add($"player {p.Id} grabbed on to construct {c.Id}");
        return why;
    }

    /// <summary>
    /// A construct part moving towards a player faster than this (m/s: its own speed at the contact, along the normal,
    /// whatever the player is doing) hurts them (run over, or hit by a swinging arm or a wreck); slower, it only pushes.
    /// Tunable (the developer's proposal: 3 to 4).
    /// </summary>
    public static float RunOverSpeed = 4f;

    public const double RunOverCooldown = 0.6;

    /// <summary>Seconds after riding a construct (on it or in its seat) that it can't run its rider over: a roll or a crash drops them under it.</summary>
    public const double RunOverGrace = 1.5;

    private readonly double[] _sbHitAt = new double[256];
    private readonly ushort[] _sbRodeBody = new ushort[256]; // server: the construct each player last rode, and when
    private readonly double[] _sbRodeAt = new double[256];

    /// <summary>Run-over damage: by how fast the part moved towards them (its own speed) and how heavy its construct is; the driver (if any) gets the credit.</summary>
    public static int RunOverDamage(float speed, float mass) =>
        speed <= RunOverSpeed ? 0 : (int)MathF.Round((speed - RunOverSpeed) * 9f * RunOverMass(mass));

    /// <summary>How much a construct's mass scales run-over damage and knockback: 1 at 500 kg, 0.4 to 2.5.</summary>
    public static float RunOverMass(float mass) => Math.Clamp(MathF.Sqrt(mass / 500f), 0.4f, 2.5f);

    /// <summary>
    /// The knockback a run-over adds on top of the push (which already carries the player along at the part's speed):
    /// out along the contact normal and up, growing with the speed over <see cref="RunOverSpeed"/> and the mass.
    /// </summary>
    public static Vector3 RunOverKnock(float speed, float mass, Vector3 normal)
    {
        var over = MathF.Max(0, speed - RunOverSpeed) * RunOverMass(mass);
        return normal * MathF.Min(over * 0.45f, 14f) + new Vector3(0, MathF.Min(1.5f + over * 0.18f, 7f), 0);
    }

    private void SandboxRunOver(Player p, ref MoveState s, Construct car)
    {
        var now = SandboxNow;
        if (car.Id == _sbRodeBody[p.Id] && now < _sbRodeAt[p.Id] + RunOverGrace)
            return; // (just off this construct: it pushes them, as anything slow does, but it doesn't run them over)
        if (now < _sbHitAt[p.Id] + RunOverCooldown)
            return;
        _sbHitAt[p.Id] = now;
        ConstructRide.Leave(ref s, Constructs.Get(s.RideBody), momentum: true); // (knocked off whatever they rode)
        var dmg = RunOverDamage(Constructs.LastHitSpeed, Constructs.LastHitMass);
        // Knocked on with the car (out along the contact and up), harder the faster and heavier it is.
        s.Velocity += RunOverKnock(Constructs.LastHitSpeed, Constructs.LastHitMass, Constructs.LastHitNormal);
        s.Grounded = false;
        var by = car.Driver != 255 && car.Driver != p.Id && Players.TryGetValue(car.Driver, out var d) ? d : p;
        Constructs.Events.Add($"player {p.Id} hit by construct {car.Id} at {Constructs.LastHitSpeed:0.0} m/s: {dmg} damage");
        if (dmg > 0)
            DamagePlayer(by, p, dmg, false, MeleeKillId, now, DamageKind.Melee, car.WorldCom);
    }

    /// <summary>Is this player in a seat? (Drivers and passengers don't shoot: construct weapons are milestone 3.)</summary>
    public bool SandboxSeated(Player p) => SandboxOn && SandboxHands.Hand(p.Id).Seated;

    /// <summary>The glass panes the last <see cref="SandboxRay"/> went through (where it met each, and how far along).</summary>
    private readonly (Vector3 At, float Dist)[] _sbGlass = new (Vector3, float)[4];

    private int _sbGlassCount;

    /// <summary>
    /// A bullet's ray against the constructs: shortens <paramref name="dist"/> to the part it hits. Glass panes don't stop
    /// it: it goes on through them (up to four; noted for <see cref="SandboxGlassShot"/>, which breaks them), so a player
    /// behind a windscreen can be hit.
    /// </summary>
    private ConstructHit? SandboxRay(Vector3 o, Vector3 d, ref float dist)
    {
        _sbGlassCount = 0;
        if (!SandboxOn || Constructs.Bodies.Count == 0)
            return null;
        var from = 0f;
        while (from < dist && Constructs.Raycast(o + d * from, d, dist - from, out var hit))
        {
            hit.Distance += from;
            if (!hit.Glass || _sbGlassCount == _sbGlass.Length)
            {
                dist = hit.Distance;
                return hit;
            }
            _sbGlass[_sbGlassCount++] = (hit.Point, hit.Distance);
            from = hit.Distance + ConstructWeapons.ExitDistance(hit.Body, hit.Part, hit.Point, d) + 0.01f;
        }
        return null;
    }

    /// <summary>
    /// The glass the last <see cref="SandboxRay"/> went through before <paramref name="dist"/> (where the round ended)
    /// takes the round's damage (found again by where it was met: a pane that broke renumbers the parts after it).
    /// </summary>
    private void SandboxGlassShot(Vector3 d, float dist, float damage, byte by = 255)
    {
        for (var k = 0; k < _sbGlassCount; k++)
        {
            var (at, along) = _sbGlass[k];
            if (along > dist + 1e-3f)
                break;
            if (Constructs.Raycast(at - d * 0.05f, d, 0.1f, out var gh) && gh.Glass)
                SandboxShotDamage(gh, damage, by);
        }
        _sbGlassCount = 0;
    }

    /// <summary>A round hits a construct. <paramref name="by"/>: the shooter (255: nobody known), for the story (ConstructWorldNotes.cs).</summary>
    private void SandboxShotDamage(ConstructHit hit, float damage, byte by = 255, GunEffect fx = GunEffect.None)
    {
        if (Constructs.Get(hit.Body.Id) is not { } c || hit.Part >= c.PartCount)
            return;
        Constructs.DamageBy = by;
        var incendiary = (fx & GunEffect.Incendiary) != 0;
        if (incendiary && hit.TrackPlus1 == 0 && hit.RoutePlus1 == 0 && hit.SlotPlus1 == 0)
        {
            Constructs.Ignite(c, hit.Part); // (burning rounds and flames light fuel, wood and ammo, from the hand as from a mounted gun)
            ConstructSeal.IgniteAt(Constructs, c, hit.Point);
        }
        if (hit.TrackPlus1 > 0)
            ConstructTracks.Damage(Constructs, c, hit.TrackPlus1 - 1, damage); // (a track: at zero it comes off)
        else if (hit.RoutePlus1 > 0)
            ConstructRoutes.Damage(Constructs, c, hit.RoutePlus1 - 1, hit.RouteSeg, damage, blast: incendiary); // (a routed link's segment: cut, it stops what it carries; fire lights what a cut pipe leaks)
        else if (hit.SlotPlus1 > 0)
            Constructs.DamageStored(c, hit.Part, hit.SlotPlus1 - 1, damage); // (a part stored in a container: physical storage)
        else if ((fx & GunEffect.Flame) != 0)
            Constructs.DamagePart(c, hit.Part, ConstructHarpoon.HeatThrough(damage, c.DefOf(hit.Part).Armour), out _, raw: true); // (heat gets past armour)
        else
            Constructs.DamagePart(c, hit.Part, damage, out _);
        Constructs.DamageBy = 255;
    }

    /// <summary>A blast near constructs (grenades, kill streaks, explosive props): every part in range takes its share. <paramref name="by"/>: whose blast (255: nobody known).</summary>
    private void SandboxBlast(Vector3 center, float radius, float damage, float crater = 0, byte by = 255)
    {
        if (_blastKeepsGround)
        {
            // (a Blast Charge down a hole: its crater is dug at the charge, not where its blast comes out: GameSandboxBlasting.cs)
        }
        else if (crater > 0)
            BlastCraterSized(center, crater); // a bomb's own crater (GameTerrainDig.cs)
        else
            BlastCrater(center, radius); // the ground too (GameTerrainDig.cs)
        if (SandboxOn && Constructs.Bodies.Count > 0)
        {
            Constructs.DamageBy = by;
            Constructs.Blast(center, radius, damage);
            Constructs.DamageBy = 255;
        }
    }

    // ---- Seated players: part of the construct ---------------------------------------------------------------------

    /// <summary>How far a seated player's look turns from the seat's facing (radians either way): the driver a little less than a passenger; a gunner all the way round.</summary>
    public static float SeatLookLimit(SeatKind kind) => kind switch
    {
        SeatKind.Driver => 1.75f,
        SeatKind.Passenger => 2.1f,
        _ => MathF.PI,
    };

    /// <summary>The yaw a seat faces in the world (its -Z, flattened).</summary>
    public static float SeatYaw(in Quaternion seat)
    {
        var f = Vector3.Transform(-Vector3.UnitZ, seat);
        return MathF.Abs(f.X) + MathF.Abs(f.Z) < 1e-4f ? 0f : MathF.Atan2(f.X, -f.Z);
    }

    /// <summary>A player's look relative to a seat's facing, inside the seat type's limits.</summary>
    public static float SeatLocalYaw(float worldYaw, float seatYaw, SeatKind kind)
    {
        var lim = SeatLookLimit(kind);
        var local = World.WrapAngle(worldYaw - seatYaw);
        return lim >= MathF.PI ? local : Math.Clamp(local, -lim, lim);
    }

    private uint _stabSeat; // the seat whose look is held (body << 16 | part + 1; 0: none)
    private ushort _stabBody; // the body that point is on (0: the world)
    private Vector3 _stabAt;

    /// <summary>
    /// A Turret Module set to stabilised: with the mouse still, the local look stays on the point it was left on, on the ground or on a body, whatever the craft does.
    /// The look is the only thing that changes, so the guns follow it as they follow any gunner's and the server has nothing more to do.
    /// </summary>
    private void SandboxStabilise(Construct c, int seat, uint key, bool hold)
    {
        if (!ConstructModules.Stabilised(c, seat) || !c.SeatAims(seat))
        {
            _stabSeat = 0;
            return;
        }
        var eye = ConstructWeapons.SeatEye(c, seat);
        if (_stabSeat == key && hold)
        {
            var to = (_stabBody != 0 && Constructs.Get(_stabBody) is { } on ? on.ToWorld(_stabAt) : _stabAt) - eye;
            var len = to.Length();
            if (len > 1f)
                SetLookDir(to / len); // (the look's own frame: flat angles on a planet are off it)
            return;
        }
        var look = LookDir(LookYaw, LookPitch);
        var d = World.Query.Raycast(eye, look, ConstructOrdnance.LookReach, QueryFilter.Shots);
        _stabSeat = key;
        _stabBody = 0;
        _stabAt = eye + look * d;
        if (Constructs.Raycast(eye, look, d, out var hit, c))
        {
            _stabBody = hit.Body.Id;
            _stabAt = hit.Body.ToLocal(hit.Point);
        }
    }

    private uint _sbViewSeat; // the seat the local view last turned with (body << 16 | part + 1; 0: none)
    private bool _sbViewSteers; // that seat's look steered its ship's nose last frame (ConstructFlight.MouseSteers)
    private float _sbViewYaw;

    private float _sbLookSent = float.NaN;
    private double _sbLookSentAt;

    /// <summary>The local player's seat-relative look to the server (the host's straight into its hands): on a change, at most ~30 times a second, and every 0.25 s anyway (it goes unreliably).</summary>
    private void SandboxSeatLookOut(float look, double now)
    {
        if (IsServer)
        {
            ref var h = ref SandboxHands.Hand(LocalId);
            h.SeatLook = look;
            h.HasSeatLook = h.Seated;
            return;
        }
        var since = now - _sbLookSentAt;
        if (since < 1.0 / 30 || (MathF.Abs(look - _sbLookSent) < 0.003f && since < 0.25))
            return;
        _sbLookSent = look;
        _sbLookSentAt = now;
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.SeatLook).U16(unchecked((ushort)(short)Math.Clamp((int)MathF.Round(look / MathF.PI * 32767f), -32767, 32767)));
        Net.SendToServer(w.Span, PacketReliability.UnreliableSequenced);
    }

    /// <summary>Server, each snapshot: a seated player's entry carries the seat and the look relative to it (protocol 80), not a world look.</summary>
    private void SandboxSnapSeat(Player p, ref SnapPlayer f)
    {
        if (!SandboxOn || !p.Alive)
            return;
        ref var h = ref SandboxHands.Hand(p.Id);
        if (!h.Seated || Constructs.Get(h.SeatBody) is not { } c || h.SeatPart >= c.PartCount)
            return;
        ConstructRender.SeatPose(c, h.SeatPart, 1f, true, out var q, out _);
        f.SeatBody = h.SeatBody;
        f.SeatPart = h.SeatPart;
        f.Yaw = h.HasSeatLook ? h.SeatLook : World.WrapAngle(p.Yaw - SeatYaw(q));
        f.MantleTicks = 0;
    }

    /// <summary>Client: a snapshot's yaw in the world (a seated player's came relative to their seat; the seat as drawn now).</summary>
    private float SandboxWorldYaw(float yaw, ushort body, ushort part)
    {
        if (body == 0 || Constructs.Get(body) is not { } c || part >= c.PartCount)
            return yaw;
        ConstructRender.SeatPose(c, part, 1f, false, out var q, out _);
        return World.WrapAngle(SeatYaw(q) + yaw);
    }

    private bool AnyGravityParts()
    {
        foreach (var c in Constructs.Bodies)
            if (c.GravityCount > 0)
                return true;
        return false;
    }

    /// <summary>
    /// Every frame, after the render states (host and clients): the constructs are posed for this frame (a client blends
    /// its received poses here, before the camera is set), then every seated player is put in their seat as it is drawn:
    /// feet at the seat's "at" point, the body in the seat's frame (tilting and turning with it, on a moving joint too),
    /// the seated pose for the seat type, the look relative to the seat (the local view turns with the seat, inside the
    /// seat type's limits). A remote player's seat and seat-relative look come from their snapshots (protocol 80), so every
    /// machine composes the same seat-local pose with its own drawing of the construct: no lag, jitter or slide.
    /// </summary>
    /// <summary>A Shell Control Chair in use this frame: its helmet is drawn down (ConstructRender.HelmetDrop). At most twice a player (a seat and a shell).</summary>
    private static void HelmetDown(ushort body, ushort part)
    {
        if (ConstructRender.HelmetsDownCount < ConstructRender.HelmetsDown.Length)
            ConstructRender.HelmetsDown[ConstructRender.HelmetsDownCount++] = (body, part);
    }

    internal void UpdateSandboxSeats(double now, float dt)
    {
        _ladderDt = dt;
        if (!IsServer && Constructs.Bodies.Count == 0 && ConstructGravity.Wells + ConstructGravity.Generators > 0)
            ConstructGravity.Clear(); // (the last gravity part went)
        ConstructRender.HelmetsDownCount = 0; // (the shell chairs in use: filled below, drawn down by ConstructRender.HelmetDrop)
        if (Constructs.Bodies.Count == 0)
        {
            _sbViewSeat = 0;
            _seatFrameKey = 0;
            foreach (var p in Players.Values)
            {
                p.RenderSeat = SeatKind.None;
                if (p.Alive)
                    p.RenderSeatWas = SeatKind.None;
            }
            return;
        }
        if (!IsServer)
        {
            SandboxShareRules(); // (the rules' flags as this peer knows them: a client that joins a running match gets no match start, so a creative world's machines read as unpowered without it)
            Constructs.NetRenderTick = _clockStarted ? RenderTick - ConstructNet.BodyExtraDelayTicks : double.NaN; // (cj01: bodies drawn on the server's ticks)
            ConstructNet.Blend(Constructs, now, dt);
            ConstructSeal.Step(Constructs, null, ref Constructs._sealTicks, server: false);
            BakeKits.WarmOnce(); // (a client that joined a running match: its kits made once here, not in its first Catalogue)
            Constructs.LoadStep(server: false); // (the bins' loads as heard: this copy's mass and centre of mass follow the server's)
            ConstructConveyor.ClientStep(Constructs); // (pieces ride on between the server's word: ConstructConveyor.cs)
            SandboxPredictHeld(dt); // (the holder's own piece at the pose their aim asks for: pr01)
            ConstructRender.FitWheels(Constructs, World.Query, Local?.RenderPosition ?? Vector3.Zero, now);
            if (AnyGravityParts() || ConstructGravity.Wells + ConstructGravity.Generators > 0)
                ConstructGravity.Refresh(Constructs); // (gravity parts from the heard outputs and the blended poses: ConstructGravity.cs)
        }
        var localSeat = 0u;
        SpiderRender.Bodies = null; // (set again by a rider's SandboxFrameRender below: no old world kept alive)
        foreach (var p in Players.Values)
        {
            p.RenderSeat = SeatKind.None;
            p.RenderRide = false;
            p.RenderLadder = false;
            p.RenderHandsUp = HandsUp[p.Id] && p.Alive; // (surrendered crew: GameCrewHandsUp.cs)
            if (!p.Alive)
                continue; // (RenderSeatWas stays: a ragdoll of a seated death starts seated)
            p.RenderSeatWas = SeatKind.None;
            if (!SandboxOn)
                continue;
            if (p.InShell && p.ShellChair != 0)
                HelmetDown(p.ShellChair, p.ShellSeat); // (wearing a shell: their body sits in the chair, under its helmet)
            ushort body;
            ushort part;
            var remote = !IsServer && p.Id != LocalId;
            if (remote)
            {
                body = p.SnapSeatBody;
                part = p.SnapSeatPart;
            }
            else
            {
                ref var h = ref SandboxHands.Hand(p.Id);
                body = h.SeatBody;
                part = h.SeatPart;
            }
            if (body == 0)
            {
                SandboxRideRender(p, remote); // standing in or on a construct: drawn in its frame as it is drawn (ConstructRide.cs)
                SandboxLadderRender(p, remote); // on a ladder: facing it, hands and feet on its rungs (LadderAnim.cs)
                continue;
            }
            if (Constructs.Get(body) is not { } c || part >= c.PartCount || c.Parts[part].D.Role != PartRole.Seat)
                continue;
            if (c.Parts[part].D.ShellRange > 0)
                HelmetDown(body, part); // (sitting in a Shell Control Chair: its helmet comes down over their head)
            ConstructRender.SeatPose(c, part, _alpha, IsServer, out var q, out var feet);
            var kind = c.SeatKindOf(part);
            var lookKind = kind == SeatKind.Driver && c.SeatAims(part) ? SeatKind.Gunner : kind; // (a driver with a Turret Module looks all the way round, as a gunner does)
            var seatYaw = SeatYaw(q);
            p.RenderSeat = p.RenderSeatWas = kind;
            p.RenderSeatRot = q;
            p.RenderPosition = feet;
            p.RenderStance = Stance.Stand;
            p.RenderGrounded = true;
            p.RenderMantling = false;
            p.RenderVelocity = c.PointVel(feet) + c.SegPointVel(c.Parts[part].Seg, feet); // (not walked: the legs ignore it seated; a ragdoll keeps it)
            if (kind == SeatKind.Driver)
                ConstructRender.WheelGrips(c, q, feet, out p.RenderWheelR, out p.RenderWheelL, out p.RenderWheelRot);
            if (p.Id == LocalId)
            {
                // The view turns with the seat, then stays inside the seat type's limits.
                localSeat = ((uint)body << 16) | (uint)(part + 1); // (16 bits of part: << 8 mixed seats past part 255)
                var steers = ConstructFlight.MouseSteers(c, part); // (a ship's nose follows the look: the look stays put and the ship comes round to it)
                // The look is kept in the seat's frame and the camera takes the seat's up (GameSandbox.cs, SeatFrameLook): a ship in orbit is turned any
                // way against the planet's up, and a look measured against the planet's up showed it tilted. A seat whose look steers the nose keeps the
                // look's world direction (the ship comes round to it) but turns it about the seat's axes; in third person the orbit camera sets the look.
                var mode = ThirdPerson.Active && ThirdPerson.Seated ? SeatLookMode.Given : steers ? SeatLookMode.World : SeatLookMode.Kept;
                var frame = q;
                if (!steers && c.SeatAims(part))
                {
                    // A seat that aims: the look in the hull's frame, not the seat's (a gunner's seat on the turret it points turns with it, and its look would chase itself round).
                    DrawnFrame(c, 0, out var hull, out _);
                    frame = Quaternion.Normalize(hull * Rot24.Quat(c.Parts[part].Rot));
                }
                SeatFrameLook(c, part, frame, localSeat, steers ? SeatKind.Gunner : lookKind, mode, _sbViewSeat != localSeat);
                _sbViewSteers = steers;
                _sbViewYaw = seatYaw;
                p.RenderLookYaw = frame == q ? _seatFYaw : SeatLocalYaw(SeatYaw(frame) + _seatFYaw, seatYaw, lookKind); // (relative to the seat itself, for the body and the server)
                p.RenderYaw = World.WrapAngle(seatYaw + p.RenderLookYaw);
                SandboxSeatLookOut(p.RenderLookYaw, now);
            }
            else
            {
                // A client's remote player: the snapshot yaw is seat-relative. The host's: the look its client sent
                // (seat-relative: exact however the seat turns), else the world look it simulates.
                ref var h = ref SandboxHands.Hand(p.Id);
                p.RenderLookYaw = remote ? SeatLocalYaw(p.RenderYaw, 0, lookKind) : h.HasSeatLook ? SeatLocalYaw(h.SeatLook, 0, lookKind) : SeatLocalYaw(p.RenderYaw, seatYaw, lookKind);
                p.RenderYaw = World.WrapAngle(seatYaw + p.RenderLookYaw);
            }
        }
        _sbViewSeat = localSeat;
        if (localSeat != 0 || Local is not { Alive: true })
            _rideView = 0;
        if (_seatFrameKey != localSeat)
            _seatFrameKey = 0;
    }

    private enum SeatLookMode : byte { Kept, World, Given }

    private uint _seatFrameKey; // the seat whose look is kept in its frame (body << 16 | part + 1; 0: none)
    private SeatLookMode _seatFrameMode;
    private Quaternion _seatFrameRot = Quaternion.Identity; // that seat as drawn this frame
    private Vector3 _seatFDir = -Vector3.UnitZ; // the look's world direction
    private float _seatFYaw, _seatFPitch, _seatFWroteYaw, _seatFWrotePitch; // the look in the seat's frame; the world look as last written or read

    /// <summary>
    /// The camera's up, seated (zero: the planet's). First person: the seat's. Third person: the construct's, when its orbit camera turns with it
    /// (<see cref="SeatOrbitRot"/>), else the planet's, as the orbit is measured against it.
    /// </summary>
    internal Vector3 SeatFrameUp
    {
        get
        {
            if (_seatFrameKey == 0 || Local is not { Alive: true })
                return Vector3.Zero;
            if (ThirdPerson.Active && ThirdPerson.Seated)
                return SeatOrbitRot(out var r) ? Vector3.Transform(Vector3.UnitY, r) : Vector3.Zero;
            return Vector3.Transform(Vector3.UnitY, _seatFrameRot);
        }
    }

    /// <summary>
    /// Seated in a ship (Ship keys, or a ship in space), not flying a drone: the third-person orbit camera turns with the ship's drawn pose (its yaw and
    /// pitch are measured in the ship's frame, its up is the ship's), so in orbit it isn't levelled on the planet.
    /// </summary>
    internal bool SeatOrbitRot(out Quaternion rot)
    {
        rot = Quaternion.Identity;
        if (!SandboxOn || LocalDrone() != null)
            return false;
        ref var h = ref SandboxHands.Hand(LocalId);
        if (!h.Seated || Constructs.Get(h.SeatBody) is not { } c || !(ConstructFlight.ShipKeyed(c) || SpaceShipIdOf(c) != 0))
            return false;
        rot = IsServer ? Quaternion.Slerp(c.PrevRot, c.Rot, _alpha) : c.Rot;
        return true;
    }

    /// <summary>A direction as the world look (<see cref="LookYaw"/>, <see cref="LookPitch"/> at <see cref="LookFrame"/>).</summary>
    internal void SetLookDir(Vector3 dir)
    {
        (LookYaw, LookPitch) = GravityFrames.Curved ? GravityFrames.Angles(LookFrame, dir) : (MathF.Atan2(dir.X, -dir.Z), MathF.Asin(Math.Clamp(dir.Y, -1f, 1f)));
        LookPitch = Math.Clamp(LookPitch, -1.55f, 1.55f);
    }

    /// <summary>
    /// Takes a change to <see cref="LookYaw"/>/<see cref="LookPitch"/> since they were last written or read: the mouse, a turn in the seat's frame (about
    /// the seat's up and across it, never the planet's); in third person, the look the orbit camera set. Called before the planet's transport too, which
    /// turns them without the player's hand (<see cref="SeatFrameRead"/> after it).
    /// </summary>
    private void SeatFrameSync()
    {
        if (_seatFrameKey == 0)
            return;
        var dy = World.WrapAngle(LookYaw - _seatFWroteYaw);
        var dp = LookPitch - _seatFWrotePitch;
        switch (_seatFrameMode)
        {
            case SeatLookMode.Given:
                _seatFDir = LookDir(LookYaw, LookPitch);
                ConstructRide.LookIn(_seatFrameRot, _seatFDir, out _seatFYaw, out _seatFPitch);
                break;
            case SeatLookMode.World:
                ConstructRide.LookIn(_seatFrameRot, _seatFDir, out _seatFYaw, out _seatFPitch);
                (_seatFYaw, _seatFPitch) = (World.WrapAngle(_seatFYaw + dy), Math.Clamp(_seatFPitch + dp, -1.55f, 1.55f));
                _seatFDir = Vector3.Transform(World.Forward(_seatFYaw, _seatFPitch), _seatFrameRot);
                break;
            default:
                (_seatFYaw, _seatFPitch) = (World.WrapAngle(_seatFYaw + dy), Math.Clamp(_seatFPitch + dp, -1.55f, 1.55f));
                break;
        }
        SeatFrameRead();
    }

    private void SeatFrameRead() => (_seatFWroteYaw, _seatFWrotePitch) = (LookYaw, LookPitch);

    /// <summary>
    /// The local seated look, each frame with the seat as drawn now. <see cref="SeatLookMode.Kept"/>: kept in the seat's frame (it turns with the seat,
    /// inside the seat type's limits). <see cref="SeatLookMode.World"/> (the look steers the ship's nose): kept in the world, the ship coming round to it.
    /// <see cref="SeatLookMode.Given"/> (third person): the world look the orbit camera set. A stabilised Turret Module holds the look on its point while
    /// the mouse is still. Written back as the world look every aim, tool and gun reads.
    /// </summary>
    private void SeatFrameLook(Construct c, int part, in Quaternion seat, uint key, SeatKind kind, SeatLookMode mode, bool justSat)
    {
        if (_seatFrameKey != key || _seatFrameMode != mode)
        {
            var face = justSat && mode != SeatLookMode.Given || mode == SeatLookMode.World && _seatFrameMode == SeatLookMode.Kept && _seatFrameKey == key;
            _seatFrameRot = seat;
            if (face)
                (_seatFYaw, _seatFPitch) = (0f, 0f); // (just sat down, or just took the nose with the mouse: facing the way the seat does, so the ship doesn't swing round to wherever the look was)
            else
                ConstructRide.LookIn(seat, LookDir(LookYaw, LookPitch), out _seatFYaw, out _seatFPitch); // (the look stays where it was)
            _seatFDir = Vector3.Transform(World.Forward(_seatFYaw, _seatFPitch), seat);
            (_seatFrameKey, _seatFrameMode) = (key, mode);
            SeatFrameRead();
            _stabSeat = 0;
        }
        var still = LookYaw == _seatFWroteYaw && LookPitch == _seatFWrotePitch;
        SeatFrameSync();
        _seatFrameRot = seat;
        if (still && _stabSeat == key && ConstructModules.Stabilised(c, part) && c.SeatAims(part))
        {
            SandboxStabilise(c, part, key, hold: true); // (the mouse still: the look back on its point, whatever the craft did)
            _seatFDir = LookDir(LookYaw, LookPitch);
            ConstructRide.LookIn(seat, _seatFDir, out _seatFYaw, out _seatFPitch);
            SeatFrameRead();
            return;
        }
        if (mode == SeatLookMode.Kept)
        {
            var lim = SeatLookLimit(kind);
            if (lim < MathF.PI)
                _seatFYaw = Math.Clamp(_seatFYaw, -lim, lim);
            _seatFDir = Vector3.Transform(World.Forward(_seatFYaw, _seatFPitch), seat);
        }
        else
            ConstructRide.LookIn(seat, _seatFDir, out _seatFYaw, out _seatFPitch);
        if (mode != SeatLookMode.Given)
            SetLookDir(_seatFDir);
        SandboxStabilise(c, part, key, hold: false); // (the mouse moved: the stabilised point taken again)
        SeatFrameRead();
    }

    // ---- Riding in a construct's frame (ConstructRide.cs; board items rf01, ba01) ---------------------------------------

    private uint _rideView; // the construct frame the local view last turned with (body << 8 | segment + 1; 0: none)
    private float _rideViewYaw;

    /// <summary>A construct segment's frame as it is drawn this frame: the host blends its ticks, a client draws its blended poses.</summary>
    /// <summary>A world point in a segment's frame as this machine draws the construct now (the self-tests).</summary>
    public Vector3 SelfTestDrawnLocal(Construct c, int seg, Vector3 world)
    {
        DrawnFrame(c, seg, out var q, out var t);
        return Vector3.Transform(world - t, Quaternion.Conjugate(q));
    }

    private void DrawnFrame(Construct c, int seg, out Quaternion q, out Vector3 t) => DrawnFrame(c, seg, out q, out t, out _, out _);

    /// <summary>The frame as drawn, and its origin split into the body's drawn position and the segment's offset from it (small numbers, for a render origin).</summary>
    private void DrawnFrame(Construct c, int seg, out Quaternion q, out Vector3 t, out Vector3 bodyPos, out Vector3 segRel)
    {
        var blend = IsServer;
        var pos = blend ? Vector3.Lerp(c.PrevPos, c.Pos, _alpha) : c.Pos;
        var rot = blend ? Quaternion.Slerp(c.PrevRot, c.Rot, _alpha) : c.Rot;
        ConstructRender.SegPoseBlended(c, seg, blend ? _alpha : 1f, out var sq, out var st);
        q = rot * sq;
        segRel = Vector3.Transform(st, rot);
        t = pos + segRel;
        bodyPos = pos;
    }

    /// <summary>
    /// Every frame, a player standing in or on a construct (not seated): a client draws its own rider and remote riders at
    /// their feet in the construct's frame as the construct is drawn now, so a moving vehicle never slides under them (the
    /// host's ticks and drawing share one pose already). The local view turns with the frame (<see cref="ConstructRide.TurnView"/>).
    /// </summary>
    private void SandboxRideRender(Player p, bool remote)
    {
        if ((remote ? p.SnapRideUp : p.Sim.RideUp) != Vector3.Zero)
        {
            SandboxFrameRender(p, remote); // contraption space (GameSandboxRide.cs)
            return;
        }
        ushort body;
        int seg;
        Vector3 local;
        if (remote)
        {
            (body, seg, local) = (p.SnapRideBody, p.SnapRideSeg, p.SnapRideLocal);
        }
        else
        {
            (body, seg, local) = (p.Sim.RideBody, p.Sim.RideSeg, p.Sim.RideLocal);
            if (!IsServer && p.PrevRideBody == body && p.PrevRideSeg == seg)
                local = Vector3.Lerp(p.PrevRideLocal, local, _alpha);
        }
        var c = body == 0 ? null : Constructs.Get(body);
        if (c == null || seg > c.JointCount)
        {
            if (p.Id == LocalId)
                _rideView = 0;
            return;
        }
        DrawnFrame(c, seg, out var q, out var t);
        if (!IsServer && (remote || p.PrevRideBody == body))
            p.RenderPosition = t + Vector3.Transform(local, q) + (remote ? Vector3.Zero : _correction);
        if (p.Id != LocalId)
            return;
        var f = Vector3.Transform(-Vector3.UnitZ, q);
        var key = ((uint)body << 8) | (uint)(seg + 1);
        if (!ConstructRide.TurnView || f.X * f.X + f.Z * f.Z < 0.1f)
        {
            _rideView = 0;
            return;
        }
        var yaw = MathF.Atan2(f.X, -f.Z);
        if (_rideView == key)
        {
            LookYaw = World.WrapAngle(LookYaw + World.WrapAngle(yaw - _rideViewYaw));
            p.RenderYaw = p.Yaw = LookYaw;
        }
        _rideView = key;
        _rideViewYaw = yaw;
    }

    /// <summary>
    /// Every frame, a player climbing a ladder (ConstructRideLadder.cs): the ladder's frame as it is drawn now and the feet
    /// in it, for the climb's pose (LadderAnim.cs). A remote climber's ladder comes in their snapshots.
    /// </summary>
    private void SandboxLadderRender(Player p, bool remote)
    {
        var body = remote ? p.SnapRideBody : p.Sim.RideBody;
        var ladder = remote ? p.SnapRideLadder - 1 : p.Sim.RideLadder != 0 && p.Sim.RideClimb > 0 ? p.Sim.RideLadderPart : -1;
        if (p.Id == LocalId && ladder < 0)
            _ladderLook = 0;
        if (ladder < 0 || body == 0 || Constructs.Get(body) is not { } c || ladder >= c.PartCount || c.Parts[ladder].Broken)
            return;
        if (c.Parts[ladder].D.LadderTop <= 0)
            return;
        LadderFrameOf(p, c, ladder);
        // (a climb on through a dock, ConstructRide.Chained: past this ladder's end the limbs take the docked craft's ladder)
        var f0 = p.RenderLadderFeet;
        var g0 = p.RenderLadderGeom;
        if ((f0.Y > g0.Top + 0.3f || f0.Y < g0.Base - 0.3f) && ConstructRide.Chained(Constructs, c, ladder, f0.Y > g0.Top, out var oc, out var op) < 0 && oc != null)
            LadderFrameOf(p, oc, op);
        p.RenderLadder = true;
        if (p.Id != LocalId || GravityFrames.Curved)
            return;
        // Your view turns to the ladder as you grab it (a quarter of a second), then it is yours again.
        var key = ((uint)body << 16) | (uint)(ladder + 1);
        if (_ladderLook != key)
        {
            _ladderLook = key;
            _ladderLookLeft = 0.3f;
        }
        if (_ladderLookLeft <= 0)
            return;
        var f = Vector3.TransformNormal(Vector3.UnitZ, p.RenderLadderFrame);
        if (f.X * f.X + f.Z * f.Z < 0.1f)
            return;
        var k = MathF.Min(1f, _ladderDt / _ladderLookLeft);
        LookYaw = World.WrapAngle(LookYaw + World.WrapAngle(MathF.Atan2(f.X, -f.Z) - LookYaw) * k);
        p.RenderYaw = p.Yaw = LookYaw;
        _ladderLookLeft -= _ladderDt;
    }

    /// <summary>A ladder's frame as drawn now, the feet in it and its shape, onto the climber (SandboxLadderRender).</summary>
    private void LadderFrameOf(Player p, Construct c, int ladder)
    {
        ref var lp = ref c.Parts[ladder];
        DrawnFrame(c, lp.Seg, out var q, out var t);
        var lq = q * Rot24.Quat(lp.Rot);
        var origin = t + Vector3.Transform(lp.Pos, q);
        p.RenderLadderFrame = Matrix4x4.CreateFromQuaternion(lq) * Matrix4x4.CreateTranslation(origin);
        p.RenderLadderFeet = Vector3.Transform(p.RenderPosition - origin, Quaternion.Conjugate(lq));
        p.RenderLadderGeom = LadderGeom.Of(lp.D);
    }

    private uint _ladderLook; // the ladder your view last turned to (body << 16 | part + 1; 0: none)
    private float _ladderLookLeft, _ladderDt;

    /// <summary>Client: a ride state from the server starts where the construct as we have it puts its feet (the replay then runs in its frame).</summary>
    private void SandboxRideAdopt(ref MoveState s)
    {
        if (IsServer || s.RideBody == 0 || Constructs.Get(s.RideBody) is not { } c || s.RideSeg > c.JointCount)
            return;
        if (s.RideUp != Vector3.Zero)
        {
            ConstructRide.Place(ref s, c);
            return;
        }
        s.Position = ConstructRide.ToWorld(c, s.RideSeg, s.RideLocal);
        s.RideWorld = s.Position;
    }

    /// <summary>
    /// Client: a reconcile that rides the same construct before and after measures its error in the construct's frame
    /// (the frame's pose moved on since the prediction; only a different spot on the deck is a correction).
    /// </summary>
    private bool SandboxRideError(in MoveState before, in MoveState after, out Vector3 world, out Vector3 local)
    {
        world = local = Vector3.Zero;
        if (before.RideBody == 0 || before.RideBody != after.RideBody || before.RideSeg != after.RideSeg
            || Constructs.Get(after.RideBody) is not { } c || after.RideSeg > c.JointCount)
            return false;
        local = before.RideLocal - after.RideLocal;
        c.WorldFrame(after.RideSeg, out var q, out _);
        world = Vector3.Transform(local, q);
        return true;
    }

    /// <summary>Where a player's body is for this machine: a client puts a remote rider in the construct as it has it (their feet in its frame).</summary>
    private Vector3 SandboxRiderAt(in MoveState s)
    {
        if (IsServer || s.RideBody == 0 || !SandboxOn || Constructs.Get(s.RideBody) is not { } c || s.RideSeg > c.JointCount)
            return s.Position;
        return ConstructRide.ToWorld(c, s.RideSeg, s.RideLocal);
    }

    // ---- HUD ----------------------------------------------------------------------------------------------------------

    /// <summary>A line of text rebuilt only when what it shows changes (the HUD runs every frame: no allocation per frame).</summary>
    private struct SbText
    {
        public long Key;
        public string Text;

        public bool Stale(long key)
        {
            if (Text != null && key == Key)
                return false;
            Key = key;
            return true;
        }
    }

    private SbText _sbHeat, _sbFlight, _sbDrive, _sbWalk, _sbProblem, _sbHand, _sbEdit, _sbHint, _sbKeys, _sbInvLine;

    /// <summary>The objective panel: what is in your hands, what you look at, the drive.</summary>
    /// <summary>The tool or part in this player's hands ("Attach tool", "Attach tool + Steel Beam"), or "" with a gun or nothing. Cached: no string per frame.</summary>
    internal string SandboxHandText(Player me)
    {
        ref var h = ref SandboxHands.Hand(me.Id);
        if (_sbHand.Stale((long)h.Tool * 1000 + h.Held))
        {
            var held = ConstructParts.Get(h.Held);
            var tool = h.Tool switch { ConstructTool.Welder => "Attach tool", ConstructTool.Linker => "Linking tool", ConstructTool.PhysicsGun => "Physics gun", ConstructTool.Configure => "Configure tool", ConstructTool.Paint => "Paint tool", ConstructTool.Texture => "Texture paint tool", ConstructTool.Fuse => "Fuse tool", ConstructTool.Material => "Material painter", ConstructTool.Remover => "Remover", ConstructTool.GroundDrill => "Ground drill", ConstructTool.Selector => "Selector", ConstructTool.Hands => "Hands", ConstructTool.Nudge => "Nudge tool", ConstructTool.NoCollide => "No-collide tool", ConstructTool.Tracks => "Track tool", _ => "Gun" };
            _sbHand.Text = h.Tool == ConstructTool.None ? held?.Name ?? "" : held != null ? $"{tool} + {held.Name}" : tool;
        }
        return _sbHand.Text;
    }

    /// <summary>
    /// A gun is in their hand (Sandbox): no tool, no part held, a real gun, not seated. Hands and tools have no ammo, so the ammo bar,
    /// the grenade line and the trade line go with them (Sean, 2026-11-30).
    /// </summary>
    internal bool SandboxGunOut(Player me) => !SandboxSeatedHere && !IsEmptyGun(Active.Def) && SandboxHandText(me).Length == 0;

    internal void SandboxHud(Player me, List<HudLine> lines, Vector4 white, Vector4 dim, Vector4 orange, Vector4 green, Vector4 red)
    {
        ref var h = ref SandboxHands.Hand(me.Id);
        SeatStatus.Clear();
        ShellHud(me, lines, orange, dim); // (wearing a robot shell: GameRobotShell.cs)
        if (SandboxEvaHud(me, in h, lines, white, dim, orange, red))
            return; // (strapped into an MMU dock: GameSandboxEva.cs)
        if (h.Seated && SandboxRemoteHud(me, in h, lines, white, dim, red))
            return;
        var dst = h.Seated && SeatPanelShown ? SeatStatus : lines; // (seated: the craft's lines go into the seat controls panel, UI/UiSeatPanel.cs)
        if (h.Seated && Constructs.Get(h.SeatBody) is { } gunship && gunship.SeatKindOf(h.SeatPart) == SeatKind.Gunner && GunOfSeat(gunship, h.SeatPart) is var gk and >= 0)
        {
            dst.Add(new HudLine(GunLine(gunship, gk), gunship.Guns[gk].Problem.Length > 0 ? red : white));
            if (!SeatPanelShown) // (the seat controls panel lists the keys: UI/UiSeatPanel.cs)
                dst.Add(new HudLine(ConstructModules.TurretsOf(gunship, h.SeatPart) > 1 ? SandboxKeys.GunnerTurrets : SandboxKeys.Gunner, dim));
            return;
        }
        if (h.Seated && Constructs.Get(h.SeatBody) is { } ride && h.SeatPart != ride.DriveSeat && ride.SeatOf(me.Id) != ride.DriveSeat)
        {
            if (ConstructModules.Problem(ride, h.SeatPart) is { } seatWhy)
                dst.Add(new HudLine($"Won't go: {seatWhy}", red));
            else
                dst.Add(new HudLine(CockpitStations.Of(ride, h.SeatPart) is var station and not SeatStation.Auto ? StationLine(station) : "Passenger", white));
            if (!SeatPanelShown)
                dst.Add(new HudLine(SandboxKeys.GetOut, dim));
            return;
        }
        if (me.Sim.Canopy == PilotGear.OpenChute || me.Sim.Canopy == PilotGear.OpenGlider)
            dst.Add(new HudLine(me.Sim.Canopy == PilotGear.OpenGlider ? SandboxKeys.PilotGlide : SandboxKeys.PilotCut, dim));
        else if (me.Sim.Canopy == 0 && me.Sim.Gear != 0 && !me.Sim.Grounded && me.Sim.RideBody == 0 && me.Sim.Velocity.Y < -PilotGear.OpenFall && (me.Sim.Gear & 3) != 0 && !Eva.Vacuum(me.Position))
            dst.Add(new HudLine((me.Sim.Gear & PilotGear.Glider) != 0 ? SandboxKeys.PilotOpenGlider : SandboxKeys.PilotOpenChute, white));
        if (h.Seated && Constructs.Get(h.SeatBody) is { } car)
        {
            var kmh = (int)MathF.Round(MathF.Abs(Vector3.Dot(car.Vel, Vector3.Transform(car.DriveFwd, car.Rot))) * 3.6f);
            var fuel = (int)(car.FuelLeft * 10);
            var charge = car.Electrical ? (int)MathF.Round(ConstructPower.Share(car) * 100) : -1;
            var gears = car.Transmission >= 0 && car.Transmission < car.PartCount && car.DefOf(car.Transmission).HasGears ? car.DefOf(car.Transmission) : null;
            var rpm = (int)MathF.Round(car.Rpm / 100) * 100; // (the configure tool is still to come: the engine's rpm and torque show here and on the look line)
            var engine = car.Engine >= 0 && car.Engine < car.PartCount ? car.EngineDef : null;
            var torque = engine == null || !car.EngineRunning ? 0 : (int)MathF.Round(engine.EngineTorque * ConstructDrive.Curve(engine, car.Rpm) / 10) * 10;
            if (!car.CanDrive && !car.HasHubMotor && engine == null)
            {
                // A craft with no road drive (a ship, a walker): its speed and charge, not a car's rpm and torque.
                var ms = (int)MathF.Round(car.Vel.Length());
                if (_sbDrive.Stale(ms * 1000L + (charge + 1) + (car.PowerOn ? 1L << 40 : 0) + (1L << 59)))
                    _sbDrive.Text = $"{ms} m/s" + (charge >= 0 ? car.PowerOn ? $", charge {charge}%" : ", flat" : "");
            }
            else if (_sbDrive.Stale(kmh * 100000L + fuel + ((long)(charge + 1) << 40) + ((long)car.Gear << 50) + (car.PowerOn ? 1L << 56 : 0) + (car.EngineRunning ? 1L << 57 : 0) + (gears != null ? 1L << 58 : 0) ^ ((long)rpm << 20) ^ ((long)torque << 33)))
                _sbDrive.Text = $"{kmh} km/h, {rpm} rpm, {torque} N m{(engine?.FuelKind == EngineFuel.Fuel ? $", fuel {fuel / 10f:0.0} l" : "")}"
                                + (gears != null ? $", gear {gears.SettingLabels[Math.Min(car.Gear, gears.SettingLabels.Length - 1)]}" : "")
                                + (charge >= 0 ? car.PowerOn ? $", charge {charge}%" : ", flat" : "")
                                + (car.Electrical && car.CanDrive && !car.EngineRunning ? ", engine off" : "");
            dst.Add(new HudLine(_sbDrive.Text, white, charge < 0 ? -1f : car.PowerOn ? charge / 100f : 0f)); // (the charge's gauge after the line: UiModes.HudBar)
            if (car.HeatOn && car.HeatShare < 0.995f)
            {
                if (_sbHeat.Stale((long)MathF.Round(car.HeatShare * 100) + 1))
                    _sbHeat.Text = ConstructShipHeat.HotLine(car) ?? "";
                dst.Add(new HudLine(_sbHeat.Text, orange)); // (a design's heat loop full: its sources cut, ConstructShipHeat.cs)
            }
            if (car.ThrusterCount > 0 || car.PlantCount > 0 || car.SurfaceCount > 0 || car.RotorCount > 0)
            {
                if (_sbFlight.Stale(ConstructThrustHud.Key(car)))
                    _sbFlight.Text = ConstructThrustHud.Line(car);
                dst.Add(new HudLine(_sbFlight.Text, white));
                if ((car.SpaceAway != 0 ? SpaceAwayLine(car) : SpaceOrbitLine(car)) is { } orbit)
                    dst.Add(new HudLine(orbit, green)); // (on a planetoid in a star system: GameSpaceLaunch.cs; in another system: GameSpaceJump.cs)
            }
            if (SpaceJumpLine(car) is { } jump)
            {
                dst.Add(new HudLine(jump, jump.StartsWith("Jump drive: ") && !jump.Contains(" ly, ") ? orange : white)); // (GameSpaceJump.cs)
            }
            if (ConstructDoors.GearState(car) is var gear and > 0 && !SeatPanelShown)
                dst.Add(new HudLine(gear == 2 ? SandboxKeys.GearRaise : SandboxKeys.GearLower, dim)); // (the landing leg pods: ConstructDoors.ToggleGear)
            if (car.GunCount > 0)
            {
                var carGun = Math.Max(0, GunOfSeat(car, h.SeatPart));
                dst.Add(new HudLine(GunLine(car, carGun), car.Guns[carGun].Problem.Length > 0 ? red : white));
            }
            if (!SeatPanelShown && ConstructCarrier.Hint(Constructs, car) is { } pilotKey)
                dst.Add(new HudLine(pilotKey, white));
            if (h.SeatPart < car.PartCount && car.Parts[h.SeatPart].D.SeatEject && !SeatPanelShown)
                dst.Add(new HudLine(SandboxKeys.PilotEject, dim));
            if (ConstructFlight.DampenersOff(car) && !SeatPanelShown) // (the panel's lamp says it)
                dst.Add(ConstructFlight.AutopilotOn(car) || car.NavThrottle >= 0 || car.CrewAims ? new HudLine(SandboxKeys.DampenersHeld, dim) : new HudLine(SandboxKeys.DampenersOff, orange)); // (ConstructFlight.Coasts)
            if (ConstructFlight.StabilityOff(car) && !SeatPanelShown) // (the panel's lamp says it)
                dst.Add(ConstructFlight.AutopilotOn(car) || car.NavThrottle >= 0 || car.CrewAims ? new HudLine(SandboxKeys.StabilityHeld, dim) : new HudLine(SandboxKeys.StabilityOff, orange)); // (ConstructFlight Fly's freeTurn)
            if (ConstructShutdown.ThrustersOff(car))
                dst.Add(new HudLine(SandboxKeys.ThrustersOff, orange)); // (shut down from the pilot's seat: ConstructShutdown.cs)
            if (ConstructShutdown.ReactorOff(car))
                dst.Add(new HudLine(SandboxKeys.ReactorOff, orange));
            if (ConstructFlight.MouseSteerOff(car) && !SeatPanelShown)
                dst.Add(new HudLine(SandboxKeys.MouseSteerOff, orange)); // (the mouse looks round; the nose holds, A and D turn it)
            if (car.StabCount > 0 && !car.CanDrive)
            {
                if (!SeatPanelShown)
                    dst.Add(new HudLine(ConstructFlight.KeyHint(car), dim));
            }
            else if (car.CanDrive && car.StarterFailed)
                dst.Add(new HudLine(car.Electrical ? "Won't start: no charged battery reaches the engine" : ConstructDrive.NoteText(DriveNote.NeedsStarter), red));
            else if (car.CanDrive)
            {
                if (car.Note != DriveNote.None)
                    dst.Add(new HudLine(ConstructDrive.NoteText(car.Note), car.Note is DriveNote.Shifting or DriveNote.Spooling ? dim : orange));
                var shifts = gears is { Trans: TransKind.Manual or TransKind.Sequential } && gears.Settings.Length > 1 && car.Parts[car.Transmission].InCount == 0;
                if (!SeatPanelShown)
                    dst.Add(new HudLine(car.Electrical && !car.EngineRunning ? SandboxKeys.DriveStart : shifts ? SandboxKeys.DriveShift : SandboxKeys.Drive, dim));
            }
            else if (car.HasHubMotor)
            {
                if (!car.Electrical || !SeatPanelShown)
                    dst.Add(new HudLine(car.Electrical ? SandboxKeys.Drive : "Won't go: the hub motors need power on the circuit", car.Electrical ? dim : red));
            }
            else if (car.ThrusterCount > 0 || car.RotorCount > 0)
            {
                if (!SeatPanelShown)
                    dst.Add(new HudLine(SandboxKeys.Fly, dim));
            }
            else if (car.LegCount > 0)
            {
                // A walker (docs/sandbox/GIANTS.md): what stops it, else its keys.
                var why = ConstructPhysics.WalkerProblem(car);
                if (why.Length > 0 && _sbProblem.Stale(why.GetHashCode()))
                    _sbProblem.Text = $"Won't walk: {why}";
                if (why.Length > 0)
                    dst.Add(new HudLine(_sbProblem.Text, red));
                else
                {
                    // (the speed setting and what it walks at: ConstructWalkProfile.cs; held below it by the power, in orange)
                    var pct = (int)MathF.Round(ConstructPhysics.WalkSpeedOf(car) * 100);
                    var top = (int)MathF.Round(car.WalkTop * 10);
                    if (_sbWalk.Stale(pct * 10_000_000L + top * 2L + (car.WalkPowerHeld ? 1 : 0)))
                        _sbWalk.Text = $"Walk {pct}%: {top / 10f:0.0} m/s top{(car.WalkPowerHeld ? ", all the power can feed" : "")}. Move keys, turn; roll keys strafe; Sprint and Crouch raise and lower";
                    dst.Add(new HudLine(_sbWalk.Text, car.WalkPowerHeld ? orange : dim));
                }
            }
            else
            {
                if (_sbProblem.Stale(car.DriveProblem.GetHashCode()))
                    _sbProblem.Text = $"Won't go: {car.DriveProblem}";
                dst.Add(new HudLine(_sbProblem.Text, red));
            }
            return;
        }
        var onTool = SandboxToolCardShown; // (the tool's own screen shows its name, progress and keys: GameSandboxToolCard.cs)
        var hand = SandboxHandText(me);
        if (hand.Length > 0 && !onTool)
            lines.Add(new HudLine(hand, h.Tool == ConstructTool.None ? dim : orange));
        if (h.Edit != EditKind.None)
        {
            if (!onTool)
                lines.Add(new HudLine(SandboxEditText(h), green));
        }
        else if (SandboxLookText.Length > 0)
            lines.Add(new HudLine(SandboxLookText, white));
        if (SandboxNotice is { Length: > 0 } notice)
            lines.Add(new HudLine(notice, red));
        else if (!onTool && SandboxToolHint(me, in h) is { Length: > 0 } hint)
            lines.Add(new HudLine(hint, dim));
        SandboxBeaconLine(me, lines, dim);
        SandboxInventoryLine(me, lines, dim);
        SandboxPackLine(me, lines, dim);
    }

    /// <summary>The Sandbox inventory key's name for the HUD (Program sets it from the binds).</summary>
    public string SandboxMenuKey = "Tab";

    /// <summary>The ghost's rotate keys for the HUD (Program sets them from the binds; GhostTurn.cs).</summary>
    public string SandboxTurnKeys = "<- -> ^ v: turn, Shift + <- ->: roll, R: reset";

    /// <summary>The keys the backpack's line names (Program sets them from the binds).</summary>
    public string SandboxPackKeys = "H: stow, J: draw";

    private SbText _sbPackLine;

    /// <summary>The backpack on the HUD (when it holds anything): how full, what is in it, the keys.</summary>
    private void SandboxPackLine(Player me, List<HudLine> lines, Vector4 dim)
    {
        var pack = SandboxHands.Pack(me.Id);
        if (_sbPackLine.Stale(pack.Version * 64L + (SandboxPackKeys.GetHashCode() & 63)))
        {
            var used = pack.Items;
            var names = new List<string>(8);
            for (var k = 0; k < pack.SlotCount; k++)
                if (ConstructParts.Get(pack.Def[k]) is { } d)
                    names.Add(d.Name);
            _sbPackLine.Text = used == 0 ? "" : $"Backpack {used}/{pack.SlotCount}: {string.Join(", ", names)} ({SandboxPackKeys})";
        }
        if (_sbPackLine.Text.Length > 0)
            lines.Add(new HudLine(_sbPackLine.Text, dim));
    }

    /// <summary>The inventory's totals on the HUD (when it holds anything): parts and carried materials.</summary>
    private void SandboxInventoryLine(Player me, List<HudLine> lines, Vector4 dim)
    {
        var inv = SandboxInv.Of(me.Id);
        if (_sbInvLine.Stale(inv.Version * 2L + (inv.Infinite ? 1 : 0)))
        {
            var parts = inv.TotalParts;
            _sbInvLine.Text = parts == 0 && inv.TotalMaterials == 0 ? "" : $"Inventory: {parts} part{(parts == 1 ? "" : "s")}, {inv.TotalMaterials} material";
        }
        if (_sbInvLine.Text.Length > 0)
            lines.Add(new HudLine(_sbInvLine.Text, dim));
    }

    private SbText _sbGun;

    /// <summary>The gun a gunner's seat works (of the Turret Module in use, the first), or -1.</summary>
    private static int GunOfSeat(Construct c, int seat) => ConstructModules.ActiveGun(c, seat);

    /// <summary>A gun on the HUD: its rounds loaded and in the boxes, reloading, or why it won't fire (rebuilt only when that changes).</summary>
    private string GunLine(Construct c, int k)
    {
        ref var g = ref c.Guns[k];
        ref var p = ref c.Parts[g.Part];
        var boxes = ConstructWeapons.BoxRounds(c, k, Constructs);
        var shots = g.Energy > 0 ? (int)MathF.Min(999, c.Cap / g.Energy) : 0; // (an energy gun: the shots its capacitors hold, ship-works.md 8)
        var key = ((long)c.Id << 48) ^ ((long)g.Part << 40) ^ ((long)p.Rounds << 24) ^ ((long)boxes << 2) ^ (p.Reload > 0 ? 1 : 0) ^ (p.Broken ? 2 : 0) ^ ((long)g.Problem.GetHashCode() << 16) ^ ((long)shots << 30) ^ (c.CapCapacity > 0 ? 1L << 62 : 0);
        if (_sbGun.Stale(key))
            _sbGun.Text = p.Broken ? $"{p.D.Name}: wrecked"
                : g.Problem.Length > 0 ? $"{p.D.Name} - won't fire: {g.Problem}"
                : g.Energy > 0 && c.CapCapacity <= 0 ? $"{p.D.Name} - won't fire: no Capacitor Bank on its circuit"
                : g.NoAmmo ? (shots == 0 ? $"{p.D.Name}: capacitors charging" : $"{p.D.Name}: {shots} shot{(shots == 1 ? "" : "s")} in the capacitors")
                : g.Energy > 0 && shots == 0 && p.Rounds > 0 ? $"{p.D.Name}: {p.Rounds}/{g.Mag}, capacitors charging"
                : g.BoxCount == 0 && g.FeedRoute < 0 && g.FeedSocket < 0 && p.Rounds == 0 && boxes == 0 ? $"{p.D.Name} - {(g.MagPart >= 0 ? "magazine empty" : "no ammo box or feed")}"
                : p.Reload > 0 ? $"{p.D.Name}: reloading, {boxes} in boxes"
                : p.Rounds == 0 && boxes == 0 ? $"{p.D.Name}: out of ammo"
                : $"{p.D.Name}: {p.Rounds}/{g.Mag}, {boxes} in boxes";
        return _sbGun.Text;
    }

    /// <summary>What the crosshair is on (set by the client's look each frame; Program.Sandbox.cs).</summary>
    public string SandboxLookText = "";

    /// <summary>Free placement on this PC (the inventory window's toggles): snap new constructs to the world grid; anchor them to the ground (creative only).</summary>
    public bool SandboxPlaceGrid, SandboxPlaceAnchor;

    /// <summary>The tool wheel key's name (set by the client every frame; Program.SandboxWheel.cs), for the HUD's key line.</summary>
    public string SandboxWheelKey = "Mouse Middle";

    /// <summary>The linking tool's wire in progress (Program.Sandbox.cs), for the HUD.</summary>
    public string SandboxWireFrom = "";

    private readonly double[] _sbHornAt = new double[256]; // (the horns heard: the first 256)

    /// <summary>Every frame (host and clients): each horn that is on sounds, a beep every 0.3 s, where it is.</summary>
    internal void SandboxSounds(double now)
    {
        if (!SandboxOn)
            return;
        var slot = 0;
        foreach (var c in Constructs.Bodies)
            for (var i = 0; c.HasLogic && i < c.PartCount && slot < _sbHornAt.Length; i++) // (a horn is a logic part: thousands of bodies without logic cost a test each)
            {
                if (c.Parts[i].D.Logic != CLogic.Horn)
                    continue;
                if (c.Parts[i].Out >= 0.5f && now >= _sbHornAt[slot] + 0.3)
                {
                    _sbHornAt[slot] = now;
                    c.WorldFrame(c.Parts[i].Seg, out var q, out var t);
                    ref var hp = ref c.Parts[i];
                    var hd = hp.D; // (its pitch and volume settings: the configure tool)
                    Audio.Effect3DPitched(Sfx.LockTone, t + Vector3.Transform(hp.Pos, q), ConstructConfig.Get(hp, hd, CfgKey.Volume, 100) / 100f, ConstructConfig.Get(hp, hd, CfgKey.Pitch, 1));
                }
                slot++;
            }
    }
}
