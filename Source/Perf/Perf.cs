using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace CallOfSlop;

/// <summary>
/// The areas the performance window (F9, Source/UI/UiPerf.cs) times on the CPU. Each has a fixed parent
/// (<see cref="Perf.Parent"/>): the tree the window shows. Order is display order only (nothing is saved or sent),
/// so new areas can go anywhere before <see cref="COUNT"/>.
/// </summary>
public enum PerfArea : byte
{
    Events, // the window's events (Glfw.PollEvents)
    Input, // the local player's input, or the lobby room
    Game, // Game.Update: the frame's game work and every fixed tick in it
    NetReceive, //   reading packets (Net.Poll and every handler)
    ServerTick, //   the host's 60 Hz ticks (the 8 ms budget applies to each one)
    Modes, //     match phases and the game mode (objectives, scores, the mode's own tick)
    Zombies, //       the Zombies run: rounds, spawns, the horde, boxes, drops
    Horde, //         the horde: thinking and moving every zombie
    Coop, //       the Co-op director and its soldiers
    Sandbox, //       the Sandbox's tick (GameSandbox.cs ServerTickSandbox): hands, seats and everything below
    Constructs, //         ConstructWorld.Step: every construct
    ConstructLogic, //           links, hoses, power, routes, guns, the logic blocks, doors, launchers
    CLinks, //             couplings, wires between bodies, hydraulics, no-collide pairs, ropes, world links and hoses, far marking
    CPower, //             ConstructPower.Step per body (and the per-body housekeeping beside it)
    CRoutes, //             ConstructRoutes.Step per body: routed links' leaks, sparks, chutes
    CWeapons, //             ConstructWeapons.Step: guns, turrets, ordnance aim
    CLogicBlocks, //             radio, then ConstructLogic.Step per body: the logic blocks
    CDoors, //             decouplers, racks' release, hoists, launchers, doors, riding before physics
    ConstructPhysics, //           ConstructPhysics.Step: bodies, contacts, joints, wheels
    CPhysList, //             the bodies to step, rebuilds of changed bodies, colliders made
    CPhysBodies, //             each body's own step: gravity, the physics gun, engines, joints' prep (and the three below)
    CPhysWheels, //               wheels, spring and gear feet, walkers' legs
    CPhysFlight, //               lift cells, wings, rotors, thrusters
    CPhysWorld, //               contacts with the world: the ground, map shapes, trees (WorldCompound, TrunkContacts)
    CPhysContacts, //             contacts between bodies, couplings, ropes, beams, pins
    CPhysSolve, //             the solver
    CPhysIntegrate, //             integrating, frames, sleeping
    CPhysRails, //             free bodies falling round a planet off the physics (ConstructRails)
    Production, //           machines: recyclers, gatherers, scoops, smelters, assemblers, extruders, conveyors, beacons, cargo
    PRaw, //             recyclers, gatherers, scoops, smelters, grow beds, bake ovens
    PAssembly, //             assemblers, crafting terminals, line consoles
    PExtruders, //             extruders, wheel formers, presses
    PExtruder, //               ConstructExtruder.Step: extruders, wheel and grow formers, panel formers, laser cutters
    PExtRebuild, //                 rebuilds of their bodies before the work (a cut or a hand-off last step left it changed)
    PPress, //               ConstructPress.Step: presses and die lathes
    PPressFeeds, //                 pieces delivered into presses' bays (the feeds queued this tick)
    PPressRebuild, //                 rebuilds of their bodies before the work
    PConveyors, //             conveyors
    PConvRebuild, //               rebuilds of bodies with riders before they move (a machine's cut or hand-off left the body changed)
    PConvRollers, //               Roller Tile runs synced after a rebuild (RollerRuns.Sync)
    PConvRiders, //               riders moved along their conveyors (StepBody)
    PConvLogistics, //               Routers' piles and refreshes after a rider arrived (ConstructLogistics)
    PStations, //             building stations, loader arms and cranes (lifters)
    PLogistics, //             linked logistics, inventory beacons
    PSeals, //             seals and lift cells
    PCargo, //             bin loads, modules, breaches, cargo, loose bodies in frames
    SandboxWorld, //         the world's own: spawns, vehicles made at spawn, AI pilots, shots, debris, the flush
    SwSpawns, //           the Spawn category: queued spawns, spawner parts (SandboxSpawnTick)
    SwDock, //           ships rebuilt at Ship Docking Stations (SandboxDockTick)
    SwVehicles, //           the vehicle spawner's build slice: faction vehicles, big blueprints (VehicleSpawner.Tick)
    SwHeld, //           held spawns of the dead and gone (SpawnHeldTick)
    SwPilots, //           AI aircraft pilots
    SwShots, //           shots fired this tick (SandboxFireFlush)
    SwDebris, //           debris
    SwFlush, //           the flush: what changed this tick goes to the clients (SandboxFlush)
    SwFlushBodies, //             changed bodies: rebuilt if dirty, written whole or as a patch, sent
    Colony, //         the colony and its duties: the opening, quarry, labourers, depot, objectives, lockdown, induction
    Story, //         StoryTick (GameStory.cs): the story's people, plays and factions
    Projectiles, //     grenades, rockets, grenade zones
    Destruction, //     props, mines, map logic, falling building pieces
    Space, //     the space bubble, landings and other planetoids' games (GameSpace*.cs, GameTravelPlace.cs)
    TerrainStream, //     streamed ground made ready round the players (GameTerrainStream.cs)
    Players, //     people's moves (World.Simulate for the host and each client's inputs)
    Bots, //     bots: thinking, nav (A* and the graph build), moving
    NetSend, //     snapshots and the per-tick sends
    ClientTick, //   a client's prediction ticks (and their input sends)
    Visuals, //   per-frame state: interpolation, render states, feedback, sounds
    Audio, // voice chat, music state
    Render, // the 3D scene (the CPU side of every pass; GPU time is in PerfGpu)
    Buildings, //   buildings and the map's boxes, movers
    City, //   a planetoid's city (CityRenderer.cs)
    Terrain, //   terrain
    Props, //   props and debris
    Meshes, //   mesh and model ops
    Foliage, //   foliage
    Decals, //   decals and bullet impacts
    Sky, //   the sky
    Bodies, //   players (and your own legs)
    Entities, //   grenades, streaks, launchers, zombies, map logic, co-op soldiers
    ConstructDraw, //   Sandbox: the constructs, the physics gun's beams, part ambience and engine sounds (Program.Sandbox.cs DrawSandbox)
    CDrawSun, //     the constructs' sun shadow map (SunShadows)
    CSunPick, //       the bodies in reach picked, still or moving
    CSunCasters, //       caster lists made again for bodies whose shape changed (SunShadows.CasterOf)
    CSunStill, //       the still bodies' map drawn again (its key changed: a still body moved or changed, the light's square moved)
    CSunMoving, //       the moving bodies drawn over the still map
    CDrawRooms, //     dark interiors' maps (RoomShade)
    CDrawLamps, //     lamp shadows (LampShadows)
    CDrawBodies, //     each body: cull, flames, merged chunks queued or parts box by box, panels gathered (ConstructRender.Draw's loop)
    CBFlames, //       flames, smoke, engine effects (EmitFlames, EngineFx)
    CBDesign, //       ship design meshes and far bodies' one-box detail (DrawDesignBody, DrawLod)
    CBPlan, //       merged plans made again (a body's structure or doors changed: ConstructRenderBatch.Plan)
    CBChunks, //       merged chunks: cull, far detail, occlusion answers, looks, queued
    CBChunkBuild, //         chunk meshes built (a changed chunk, under the frame's budget)
    CBChunkWait, //         chunks waiting their build, drawn part by part
    CBWalked, //       walked parts: moving, lit or burning parts drawn box by box
    CBExtra, //       machine work boxes, panes and stored parts of merged parts
    CBIdle, //       idle machine meshes made again (DormMap, DormBuild)
    CBParts, //       bodies not merged (small or merging off), part by part
    CBPanels, //       display panels gathered, cargo volumes, frost outlines, steering wheel
    CDrawFlush, //     the merged chunks' draws, the box batch, occlusion queries
    CDrawLinks, //     couplings, tracks, legs, routed links, ropes, shells, world links, display panels, flashes
    CLSweep, //       the batch sweep and couplings
    CLTracks, //       tracks round their wheels
    CLLegs, //       walker legs (IK)
    CLRoutes, //       routed links: cables, pipes, shafts, chutes, conveyors (RouteRender)
    CLRopes, //       ropes and springs, shells in the air, world links and hoses
    CLPanels, //       the display panels' draw (PanelRender.Flush) and muzzle flashes
    CDrawRigs, //     robot shells and crew stand-ins
    CDrawSounds, //     the physics gun's beams, horns, part ambience, engine and machine sounds
    Effects, //   tracers, blasts, smoke, objectives, sparks
    Particles, //   the particle pool's step and draw (Source/Render/Fx)
    FxStep, //     FxGpu.Step: births in, the update dispatch (or the CPU pool's step)
    FxBeams, //     spot lamps' cones of light in the air (LampBeams)
    FxDraw, //     FxGpu.Draw: the one indirect draw of everything alive
    FxSnow, //     a cold storm's driven snow
    PostFx, //   bloom, heat haze, ambient occlusion (Source/Render/Fx/PostFx.cs)
    ViewModel, //   your gun
    Hud, //   the 2D HUD (crosshair, ammo, prompts)
    Ragdolls, //   ragdoll physics steps (drawn with the props' debris)
    Ui, // the ImGui menus and HUD windows, built and drawn
    UiNewFrame, //   ImGui's new frame (input, the font atlas, the UI scale)
    UiHud, //   the match HUD windows (name tags, markers, the HUD, kill card, chat)
    UiMenus, //   menus over the match or the lobby (loadout, pause, bench, trader, lobby screens)
    UiDev, //   the audio mixer, weapon tweaks and dev tools windows (F8 / F6 / F10)
    UiPerf, //   this performance window or its overlay (F9)
    UiDraw, //   ImGui's render and the GL draw of its lists (texture uploads too), and the gun thumbnails
    Swap, // SwapBuffers: waiting for vsync or the GPU
    Loading, // map loads and switches, the collision world build (anywhere in the frame)
    Limiter, // the Max FPS frame limiter's wait after SwapBuffers (FrameLimiter.cs)
    COUNT,
}

/// <summary>
/// A zero-allocation scoped CPU profiler for the performance window. <c>using var _ = Perf.Measure(PerfArea.Bots);</c>
/// times a block: off (the window closed) that is one static bool test and an empty struct; on, two
/// <see cref="Stopwatch.GetTimestamp"/> calls and a push/pop on a fixed stack. Main thread only (the music thread is
/// read from its own counter). <see cref="EndFrame"/> closes the frame: every area's time this frame goes into a ring of
/// <see cref="History"/> frames (about 10 s at 60 fps) along with the frame time and the counters
/// (<see cref="PerfCounters"/>). All buffers are made once; nothing allocates per frame, open or closed.
/// </summary>
public static class Perf
{
    /// <summary>Frames kept (about 10 s at 60 fps).</summary>
    public const int History = 600;

    public const int Count = (int)PerfArea.COUNT;

    /// <summary>Deepest nesting tracked; deeper scopes still count, they just aren't checked.</summary>
    public const int MaxDepth = 32;

    /// <summary>Timing scopes (the window or overlay is up, or a self-test). Off: scopes cost a bool test.</summary>
    public static bool On;

    /// <summary>Freeze the history (the window's Pause): frames still end, nothing new is written.</summary>
    public static bool Paused;

    public static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

    // ---- The area tree ----------------------------------------------------------------------------------------

    /// <summary>Each area's parent (-1: a root; <see cref="PerfArea.Loading"/> is a root that can open anywhere).</summary>
    public static readonly short[] Parent = BuildParents();

    public static readonly string[] Names =
    [
        "Events", "Input", "Game update", "Net receive", "Server ticks", "Match and mode", "Zombies", "Horde", "Co-op",
        "Sandbox tick", "Constructs", "Links, power, logic", "Links, ropes, hoses", "Power", "Routed links", "Weapons", "Logic blocks", "Doors, launchers, release", "Construct physics",
        "List, rebuilds, colliders", "Bodies: forces, drive", "Wheels, feet, legs", "Lift, wings, rotors, thrust", "World contacts (ground, trees)",
        "Contacts between bodies", "Solver", "Integrate, frames, sleep", "Rails (falling round a planet)",
        "Machines, production", "Recyclers, gatherers, smelters, ovens", "Assemblers, crafting, lines", "Extruders, presses", "Extruders, formers, cutters", "Extruder body rebuilds", "Presses, die lathes", "Feeds into bays", "Press body rebuilds", "Conveyors", "Conveyor body rebuilds", "Roller runs synced", "Riders moved", "Routers, piles, refresh",
        "Stations, arms, cranes", "Logistics, beacons", "Seals, lift cells", "Bin loads, modules, cargo, frames", "Spawns, pilots, debris", "Spawn queue, spawners", "Dock rebuilds", "Vehicle, blueprint builds", "Held spawns", "AI pilots", "Shots fired", "Debris", "Flush to clients", "Changed bodies sent", "Colony, duties", "Story",
        "Projectiles", "Props, logic, destruction", "Space, travel", "Terrain streaming", "Player moves", "Bots + nav", "Net send (snapshots)", "Client prediction",
        "Frame state, sounds", "Audio, voice", "Render (CPU)", "Buildings", "City", "Terrain", "Props", "Meshes", "Foliage",
        "Decals", "Sky", "Players", "Entities, zombies", "Constructs (draw)",
        "Sun shadows", "Pick, still or moving", "Caster lists made", "Still map redrawn", "Moving bodies", "Dark interiors", "Lamp shadows", "Bodies: cull, chunks, parts", "Flames, engine effects", "Designs, far detail", "Merged plans made", "Merged chunks: cull, queue", "Chunk meshes built", "Waiting chunks, part by part", "Walked parts (moving, lit)", "Machine work, panes, stored", "Idle machine meshes made", "Unmerged bodies, part by part", "Panels, volumes, frost", "Flush: merged draws, batch", "Links, tracks, legs, ropes, panels", "Sweep, couplings", "Tracks", "Walker legs", "Routed links drawn", "Ropes, shells, world links", "Display panels, flashes",
        "Shells, crew stand-ins", "Beams, sounds, ambience", "Effects", "Particles", "Particle step", "Lamp beams", "Particle draw", "Snow", "Post effects", "View model", "HUD (2D)", "Ragdolls", "UI (ImGui)",
        "ImGui new frame", "HUD windows", "Menus", "Dev windows", "Perf window (F9)", "ImGui draw (GL)",
        "Swap (vsync/GPU wait)", "Loading", "Frame limiter (Max FPS wait)",
    ];

    /// <summary>Depth in the tree (0 for roots).</summary>
    public static readonly byte[] Depth = BuildDepths();

    private static short[] BuildParents()
    {
        var p = new short[Count];
        Array.Fill(p, (short)-1);
        void Under(PerfArea parent, params PerfArea[] kids)
        {
            foreach (var k in kids)
                p[(int)k] = (short)parent;
        }
        Under(PerfArea.Game, PerfArea.NetReceive, PerfArea.ServerTick, PerfArea.ClientTick, PerfArea.Visuals);
        Under(PerfArea.ServerTick, PerfArea.Modes, PerfArea.Projectiles, PerfArea.Destruction, PerfArea.Space, PerfArea.TerrainStream, PerfArea.Players, PerfArea.Bots, PerfArea.NetSend);
        Under(PerfArea.Modes, PerfArea.Zombies, PerfArea.Coop, PerfArea.Sandbox);
        Under(PerfArea.Sandbox, PerfArea.Constructs, PerfArea.SandboxWorld, PerfArea.Colony, PerfArea.Story);
        Under(PerfArea.Constructs, PerfArea.ConstructLogic, PerfArea.ConstructPhysics, PerfArea.Production);
        Under(PerfArea.ConstructPhysics, PerfArea.CPhysList, PerfArea.CPhysBodies, PerfArea.CPhysContacts, PerfArea.CPhysSolve, PerfArea.CPhysIntegrate, PerfArea.CPhysRails);
        Under(PerfArea.CPhysBodies, PerfArea.CPhysWheels, PerfArea.CPhysFlight, PerfArea.CPhysWorld);
        Under(PerfArea.Production, PerfArea.PRaw, PerfArea.PAssembly, PerfArea.PExtruders, PerfArea.PConveyors, PerfArea.PStations, PerfArea.PLogistics, PerfArea.PSeals, PerfArea.PCargo);
        Under(PerfArea.PExtruders, PerfArea.PExtruder, PerfArea.PPress);
        Under(PerfArea.PExtruder, PerfArea.PExtRebuild);
        Under(PerfArea.PPress, PerfArea.PPressFeeds, PerfArea.PPressRebuild);
        Under(PerfArea.PConveyors, PerfArea.PConvRebuild, PerfArea.PConvRollers, PerfArea.PConvRiders, PerfArea.PConvLogistics);
        Under(PerfArea.SandboxWorld, PerfArea.SwSpawns, PerfArea.SwDock, PerfArea.SwVehicles, PerfArea.SwHeld, PerfArea.SwPilots, PerfArea.SwShots, PerfArea.SwDebris, PerfArea.SwFlush);
        Under(PerfArea.SwFlush, PerfArea.SwFlushBodies);
        Under(PerfArea.CDrawSun, PerfArea.CSunPick, PerfArea.CSunCasters, PerfArea.CSunStill, PerfArea.CSunMoving);
        Under(PerfArea.CDrawBodies, PerfArea.CBFlames, PerfArea.CBDesign, PerfArea.CBPlan, PerfArea.CBChunks, PerfArea.CBWalked, PerfArea.CBExtra, PerfArea.CBIdle, PerfArea.CBParts, PerfArea.CBPanels);
        Under(PerfArea.CBChunks, PerfArea.CBChunkBuild, PerfArea.CBChunkWait);
        Under(PerfArea.CDrawLinks, PerfArea.CLSweep, PerfArea.CLTracks, PerfArea.CLLegs, PerfArea.CLRoutes, PerfArea.CLRopes, PerfArea.CLPanels);
        Under(PerfArea.ConstructDraw, PerfArea.CDrawSun, PerfArea.CDrawRooms, PerfArea.CDrawLamps, PerfArea.CDrawBodies, PerfArea.CDrawFlush, PerfArea.CDrawLinks, PerfArea.CDrawRigs, PerfArea.CDrawSounds);
        Under(PerfArea.ConstructLogic, PerfArea.CLinks, PerfArea.CPower, PerfArea.CRoutes, PerfArea.CWeapons, PerfArea.CLogicBlocks, PerfArea.CDoors);
        Under(PerfArea.Zombies, PerfArea.Horde);
        Under(PerfArea.Particles, PerfArea.FxStep, PerfArea.FxBeams, PerfArea.FxDraw, PerfArea.FxSnow);
        Under(PerfArea.Render, PerfArea.Buildings, PerfArea.City, PerfArea.Terrain, PerfArea.Props, PerfArea.Meshes, PerfArea.Foliage, PerfArea.Decals, PerfArea.Sky,
            PerfArea.Bodies, PerfArea.Entities, PerfArea.ConstructDraw, PerfArea.Effects, PerfArea.Particles, PerfArea.PostFx, PerfArea.ViewModel, PerfArea.Hud, PerfArea.Ragdolls);
        Under(PerfArea.Ui, PerfArea.UiNewFrame, PerfArea.UiHud, PerfArea.UiMenus, PerfArea.UiDev, PerfArea.UiPerf, PerfArea.UiDraw);
        return p;
    }

    private static byte[] BuildDepths()
    {
        var d = new byte[Count];
        for (var i = 0; i < Count; i++)
            for (var a = Parent[i]; a >= 0; a = Parent[a])
                d[i]++;
        return d;
    }

    // ---- This frame ---------------------------------------------------------------------------------------------

    private static readonly long[] Acc = new long[Count]; // ticks this frame, inclusive of children
    private static readonly long[] Longest = new long[Count]; // the longest single scope this frame
    private static readonly int[] Calls = new int[Count];
    private static readonly PerfArea[] Stack = new PerfArea[MaxDepth];
    private static int _depth, _overflow;

    /// <summary>Scopes that ended out of order (a scope left open, or closed twice). Zero in a healthy build.</summary>
    public static int Misnested;

    /// <summary>The parent each area was last seen opening under (-1 a root, -2 never seen): the self-test checks it against <see cref="Parent"/>.</summary>
    public static readonly short[] SeenParent = NewSeen();

    private static short[] NewSeen()
    {
        var s = new short[Count];
        Array.Fill(s, (short)-2);
        return s;
    }

    /// <summary>Open scopes right now (0 between frames).</summary>
    public static int OpenScopes => _depth + _overflow;

    /// <summary>A timed block; dispose it (a <c>using</c>) to end it. Default (off) does nothing.</summary>
    public readonly ref struct Scope
    {
        private readonly long _t0;
        private readonly PerfArea _area;

        internal Scope(PerfArea area, long t0)
        {
            _area = area;
            _t0 = t0;
        }

        public void Dispose()
        {
            if (_t0 != 0)
                End(_area, _t0);
        }
    }

    /// <summary>A render pass: its CPU time, and on dispose a GPU timestamp marking the pass's end (<see cref="PerfGpu"/>).</summary>
    public readonly ref struct PassScope
    {
        private readonly long _t0;
        private readonly PerfArea _area;
        private readonly PerfGpuPass _pass;

        internal PassScope(PerfArea area, PerfGpuPass pass, long t0)
        {
            _area = area;
            _pass = pass;
            _t0 = t0;
        }

        public void Dispose()
        {
            if (_t0 == 0)
                return;
            End(_area, _t0);
            Gpu?.Mark(_pass);
        }
    }

    /// <summary>Times the block until the returned scope is disposed (nothing when <see cref="On"/> is off).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Scope Measure(PerfArea area) => On ? new Scope(area, Begin(area)) : default;

    /// <summary>Turns timing on or off from the main thread (the one whose scopes count).</summary>
    public static void SetOn(bool on)
    {
        MainThread = Environment.CurrentManagedThreadId;
        On = on;
    }

    /// <summary>Times a render pass on the CPU and marks its start and end on the GPU timer (nothing when <see cref="On"/> is off).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static PassScope Pass(PerfArea area, PerfGpuPass pass) => On ? BeginPass(area, pass) : default;

    private static PassScope BeginPass(PerfArea area, PerfGpuPass pass)
    {
        var t0 = Begin(area);
        if (t0 != 0)
            Gpu?.Begin(pass); // the pass's GPU start stamp (PerfGpu): a wait before it isn't billed to it
        return new PassScope(area, pass, t0);
    }

    /// <summary>The frame's GPU pass timer (made by the game once GL is up; null headless).</summary>
    public static PerfGpu? Gpu;

    /// <summary>The thread scopes count on (the main loop's; set when timing is turned on). Scopes on other threads do nothing.</summary>
    public static int MainThread = -1;

    private static long Begin(PerfArea area)
    {
        if (Environment.CurrentManagedThreadId != MainThread)
            return 0; // a worker (a nav bake, a map load task): not ours to time, and the stack is the main thread's
        var i = (int)area;
        if (TrackAllocs)
            ChargeAllocs(_depth > 0 && _overflow == 0 ? (int)Stack[_depth - 1] : _depth == 0 ? Count : -1);
        if (_depth < MaxDepth)
        {
            SeenParent[i] = _depth == 0 ? (short)-1 : (short)Stack[_depth - 1];
            Stack[_depth++] = area;
        }
        else
            _overflow++;
        var t = Stopwatch.GetTimestamp();
        return t == 0 ? 1 : t;
    }

    private static void End(PerfArea area, long t0)
    {
        var d = Stopwatch.GetTimestamp() - t0;
        var i = (int)area;
        if (TrackAllocs)
            ChargeAllocs(_overflow > 0 ? -1 : i);
        Acc[i] += d;
        Calls[i]++;
        if (d > Longest[i])
            Longest[i] = d;
        if (_overflow > 0)
        {
            _overflow--;
            return;
        }
        if (_depth > 0 && Stack[_depth - 1] == area)
        {
            _depth--;
            return;
        }
        // Out of order: unwind to this area if it's open (the ones above it were left open), else ignore the end.
        Misnested++;
        for (var k = _depth - 1; k >= 0; k--)
            if (Stack[k] == area)
            {
                _depth = k;
                return;
            }
    }

    // ---- Allocations by area (--alloc-frames, the "Frame allocations" self-test) ---------------------------------

    /// <summary>
    /// Charge the main thread's allocations to the areas (self bytes: what an area allocated outside its children).
    /// Off it costs one bool test per scope; on, one <see cref="GC.GetAllocatedBytesForCurrentThread"/> per scope edge.
    /// Only while <see cref="On"/> (the scopes must run). Slot <see cref="Count"/> is "outside every scope".
    /// </summary>
    public static bool TrackAllocs;

    /// <summary>Self bytes per area since <see cref="ResetAllocs"/> (index <see cref="Count"/>: outside every scope).</summary>
    public static readonly long[] AllocSelf = new long[Count + 1];

    private static long _allocMark;

    private static void ChargeAllocs(int slot)
    {
        var now = GC.GetAllocatedBytesForCurrentThread();
        if (slot >= 0)
            AllocSelf[slot] += now - _allocMark;
        _allocMark = now;
    }

    /// <summary>Charges what was allocated since the last scope edge to "outside" (call between frames, outside every scope).</summary>
    public static void FlushAllocs()
    {
        if (TrackAllocs && _depth == 0 && _overflow == 0)
            ChargeAllocs(Count);
    }

    /// <summary>Forgets the charged bytes and starts counting from here (anything allocated before this is not charged).</summary>
    public static void ResetAllocs()
    {
        Array.Clear(AllocSelf);
        _allocMark = GC.GetAllocatedBytesForCurrentThread();
    }

    // ---- History ------------------------------------------------------------------------------------------------

    private static readonly float[] FrameMsRing = new float[History];
    private static readonly float[] AreaMsRing = new float[History * Count];
    private static readonly float[] TickWorstRing = new float[History];
    private static readonly byte[] TicksRing = new byte[History];
    private static readonly float[] MusicMsRing = new float[History];
    private static int _head, _filled;
    private static long _lastFrame;
    private static long _lastMusicTicks = -1;

    /// <summary>The music thread's mixing ticks so far (<see cref="MusicPlayer.RenderTicks"/>), read once per frame while on.</summary>
    public static Func<long>? MusicTicks;

    /// <summary>Frames in the history (up to <see cref="History"/>).</summary>
    public static int Filled => _filled;

    /// <summary>Index of the frame <paramref name="back"/> frames ago in the rings (0: the newest).</summary>
    public static int Slot(int back) => ((_head - 1 - back) % History + History) % History;

    public static float FrameMs(int back) => FrameMsRing[Slot(back)];

    public static float AreaMs(int back, PerfArea area) => AreaMsRing[Slot(back) * Count + (int)area];

    public static float AreaMs(int back, int area) => AreaMsRing[Slot(back) * Count + area];

    /// <summary>The longest single server tick in that frame (the 8 ms budget is per tick).</summary>
    public static float TickWorstMs(int back) => TickWorstRing[Slot(back)];

    /// <summary>Server ticks run in that frame.</summary>
    public static int Ticks(int back) => TicksRing[Slot(back)];

    /// <summary>Music thread mixing time that landed in that frame.</summary>
    public static float MusicMs(int back) => MusicMsRing[Slot(back)];

    private static bool _wasOn;

    /// <summary>
    /// Ends a frame (once per main-loop pass, outside every scope): the frame time always (one timestamp), and while
    /// <see cref="On"/> every area's time, the server ticks, the music thread and the counters.
    /// </summary>
    /// <param name="testFrameMs">Self-test: record this frame time instead of the measured one.</param>
    public static void EndFrame(float testFrameMs = -1)
    {
        var now = Stopwatch.GetTimestamp();
        var frameMs = testFrameMs >= 0 ? testFrameMs : _lastFrame == 0 ? 0f : (float)((now - _lastFrame) * MsPerTick);
        _lastFrame = now;
        if (_depth != 0 || _overflow != 0)
        {
            Misnested++; // a scope was left open over the frame's end
            _depth = _overflow = 0;
        }
        if (On && !_wasOn)
        {
            Array.Clear(AreaMsRing); // the area history starts when the window opens (the frame times are kept)
            Array.Clear(TickWorstRing);
            Array.Clear(TicksRing);
            Array.Clear(MusicMsRing);
            _lastMusicTicks = -1;
            PerfCounters.Reset();
        }
        _wasOn = On;
        if (Paused)
        {
            ClearFrame();
            PerfCounters.EndFrame(-1);
            return;
        }
        FrameMsRing[_head] = frameMs;
        if (On)
        {
            var b = _head * Count;
            for (var i = 0; i < Count; i++)
                AreaMsRing[b + i] = (float)(Acc[i] * MsPerTick);
            TickWorstRing[_head] = (float)(Longest[(int)PerfArea.ServerTick] * MsPerTick);
            TicksRing[_head] = (byte)Math.Min(Calls[(int)PerfArea.ServerTick], 255);
            var music = MusicTicks?.Invoke() ?? 0;
            MusicMsRing[_head] = _lastMusicTicks < 0 ? 0f : (float)((music - _lastMusicTicks) * MsPerTick);
            _lastMusicTicks = music;
            PerfCounters.EndFrame(_head);
        }
        else
            PerfCounters.EndFrame(-1);
        ClearFrame();
        _head = (_head + 1) % History;
        if (_filled < History)
            _filled++;
        if (PerfBench.Recording)
            PerfBench.Sample(); // the benchmark keeps the frame (PerfBench.cs)
    }

    private static void ClearFrame()
    {
        Array.Clear(Acc);
        Array.Clear(Longest);
        Array.Clear(Calls);
    }

    /// <summary>Self-test: forget everything (history, nesting state, counters).</summary>
    public static void ResetForTest()
    {
        ClearFrame();
        Array.Clear(FrameMsRing);
        Array.Clear(AreaMsRing);
        Array.Clear(TickWorstRing);
        Array.Clear(TicksRing);
        Array.Clear(MusicMsRing);
        Array.Fill(SeenParent, (short)-2);
        _head = _filled = _depth = _overflow = Misnested = 0;
        _lastFrame = 0;
        _lastMusicTicks = -1;
        _wasOn = On;
        Paused = false;
        PerfCounters.Reset();
    }

    /// <summary>This frame so far (before <see cref="EndFrame"/>): an area's inclusive milliseconds (self-test).</summary>
    public static double OpenFrameMs(PerfArea area) => Acc[(int)area] * MsPerTick;

    /// <summary>This frame so far: how many scopes of an area ended (self-test).</summary>
    public static int OpenFrameCalls(PerfArea area) => Calls[(int)area];
}
