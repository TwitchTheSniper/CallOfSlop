using System.Numerics;
using Brutal.GlfwApi;
using Brutal.Numerics;
using Brutal.OpenGlApi;

using CallOfSlop.Platform.Steam;

namespace CallOfSlop;

/// <summary>
/// Call of Slop: a multiplayer survival sandbox (it began as an arena shooter) built directly on the BRUTAL framework
/// (Brutal.Glfw for the window/input, Brutal.OpenGl for rendering, Brutal.RakNet for networking,
/// Brutal.ImGui for the menus and HUD text, Brutal.OpenAl for 3D sound).
///
/// The game opens straight into the lobby: Single player (you vs bots), Multiplayer (host/join)
/// and Settings. Command-line shortcuts for testing:
///   CallOfSlop host [port]        start hosting immediately
///   CallOfSlop join &lt;ip&gt; [port]   join immediately
///   --lag=ms --loss=%              simulate a bad connection (testing)
///   --no-upnp                      don't touch the router when hosting
///   --no-merge                     draw constructs box by box, not as merged meshes (docs/render/MERGED-MESHES.md)
///   --zombies-round N              hosting Zombies: runs start at round N (the lobby's Start round, not saved)
///   --test-kit                     hosting Zombies: the test kit on maps that allow it (Horde Test; not saved)
///   --save-dir &lt;path&gt;              keep the saves in that folder (see SavePaths.cs)
/// Release: --bake DIR (baked nav graphs for every shipped map, BotNavBake.cs).
/// Modding helpers: --check-map FILE, --check-maps DIR, --gen-map NAME, --gen-maps, --gen-plan FILE PNG, --gen-vehicle NAME, --gen-vehicles, --check-vehicle FILE, --crew-check [SHIP] [--crew-scale N], --sweep-vehicle NAME, --diversity NAME, --diversity-style STYLE, --kit-report [--roles], --role "STYLE ROLE" --tier N, --family "STYLE ROLE", --convoy STYLE, --grade-vehicle, --grade-report, --map-ops, --export-maps DIR, --check-weapon FILE, --export-weapons DIR,
/// --check-part FILE, --check-parts [DIR], --export-parts DIR [--resolved], --watch-parts (hot reload while playing).
/// </summary>
public static unsafe partial class Program
{
    public const ushort DefaultPort = 60000;
    public static double FrameDt;

    private const float BaseSensitivity = 0.0022f;

    // Keep the GL loader delegate rooted for the lifetime of the process.
    private static readonly GlGetProcAddressFunc GlLoader = GetGlProc;

    private static GlfwWindow _window = null!;
    private static readonly Renderer Gfx = new();
    private static readonly SparkRenderer _sparks = new(); // Source/Render/Sparks
    private static readonly FoliageRenderer FoliageGfx = new();
    private static readonly PropRenderer PropGfx = new();
    private static readonly MeshRenderer MeshGfx = new();
    private static readonly BuildingRenderer BuildingGfx = new();
    private static readonly DecalRenderer DecalGfx = new();
    private static readonly TerrainRenderer TerrainGfx = new();
    private static readonly Ui Ui = new();
    private static readonly Audio AudioSystem = new();
    private static Settings _settings = new();

    // ---- The current match (null while in the lobby) ----------------------------
    private static Game? _session;
    private static Game _game => _session!; // rendering/input code only runs during a match
    private static UpnpMapping? _upnp;
    private static Task? _upnpTask;
    private static string _joinAddress = "";
    private static string _lobbyMessage = "";

    private static bool _mouseCaptured;
    private static bool _joinMenuPending; // joined: the loadout screen waits for the server's first word on the mode
    private static bool _skipNextMouseDelta = true;
    private static double2 _lastCursor;
    private static bool _wasDeadUi, _wasResults;
    private static readonly bool[] _voteKeyDown = new bool[3];
    private static double _deathMenuAt;
    private static readonly DeathCam _deathCam = new(); // the camera after you die (DeathCam.cs)
    private const string LoadoutLockedText = "You can only change your loadout when you're dead";
    private const string GunGameLoadoutText = "Gun Game: everyone gets the same gun and perks, so there's no loadout this match.";
    private static bool _quit;
    private static bool _vsync;

    // Command-line test options
    private static int _lagMs, _lossPct;
    private static bool _forceNoUpnp;

    private static float BaseFov => _settings.Fov * MathF.PI / 180f;

    public static int Main(string[] args)
    {
        // Started from a clicked callofslop:// link (UrlProtocol.cs registers "exe" "%1"): the link is the only argument
        // honoured. A crafted link with quotes or spaces in it could otherwise smuggle in options of its own
        // (--save-dir, a tool that writes files), and a link never needs any.
        if (args.Length > 1 && UrlProtocol.FindLink(args.Take(1)) != null)
            args = [args[0]];
        // A release build's game restarts itself once with .NET crash dumps on, unless its launcher set them (CrashDumps.cs).
        if (CrashDumps.Relaunch(args) is { } exitCode)
            return exitCode;
        SetUpLogFile(args);
        CrashLog.Install(); // [crash] blocks in callofslop.log and crash.txt (CrashLog.cs)
        // No full blocking garbage collections mid-match (one took 34 ms in the self-test): gen 2 is collected in the
        // background instead, unless memory runs low. Server ticks and frames only see the short gen 0/1 pauses.
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        Console.WriteLine($"Call of Slop - built with the BRUTAL framework, Copyright (c) 2024 Ahwoo Limited. {DateTime.Now}");

        if (args.Any(a => a.Equals("--net-client", StringComparison.OrdinalIgnoreCase)))
            return NetClientProcess.Run(args); // a headless client in its own process (NetClientProcess.cs; the "Two-process lobby" self-test)
        if (args.Any(a => a.Equals("--selftest-list", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.List(); // the self-test's section names, for --selftest-only
        var selfTestOnly = args.SkipWhile(a => !a.Equals("--selftest-only", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        if (selfTestOnly?.StartsWith("--") == true || selfTestOnly == null && args.Any(a => a.Equals("--selftest-only", StringComparison.OrdinalIgnoreCase)))
            selfTestOnly = ""; // given without names: an error that lists the valid ones, never a silent full run
        var selfTestShard = args.SkipWhile(a => !a.Equals("--selftest-shard", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(); // "K/N": part K of the full suite cut in N (CI's side-by-side jobs)
        if (selfTestShard == null && args.Any(a => a.Equals("--selftest-shard", StringComparison.OrdinalIgnoreCase)))
            selfTestShard = ""; // given without K/N: an error, never a silent full run
        if (selfTestOnly != null || selfTestShard != null || args.Any(a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.Run(selfTestOnly, selfTestOnly == null ? selfTestShard : null); // headless checks (all, or only the named sections), see SelfTest.cs
        if (args.Any(a => a.Equals("--bot-bench", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BotBench(args); // headless: a Sandbox fight of hundreds of spawned bots, the server tick's cost (SelfTestBotBench.cs)
        if (args.Any(a => a.Equals("--crowd-world-check", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.CrowdWorldCheck(args); // headless: the crowd tier on a round world, its window laid, moved and sent (SelfTestCrowdWorld.cs)
        if (args.Any(a => a.Equals("--wilds-check", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.WildsCheck(args); // headless: a planetoid's wild zombies round a still host, its trunks and zombie fields (SelfTestWildsCheck.cs)
        if (args.Any(a => a.Equals("--sentry-check", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.SentryCheck(args); // headless: the Zombie Sentry against walkers, with and without power, a person in its line (SelfTestSentry.cs)
        if (args.Any(a => a.Equals("--zombie-planet-check", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.ZombiePlanetCheck(args); // headless: single zombies on a planetoid's round ground and water (SelfTestZombiePlanet.cs)
        if (args.Any(a => a.Equals("--zombie-probe", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.ZombieProbe(args); // headless: a host and a client over the real transport, a car through a zombie crowd and a turret firing into it (SelfTestZombieProbe.cs)
        if (args.Any(a => a.Equals("--crowd-bench", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.CrowdBench(args); // headless: the crowd's per-frame preparation on Horde Stress, host and client (SelfTestCrowdBench.cs)
        if (args.SkipWhile(a => !a.Equals("--export-maps", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } exportDir)
            return Maps.Export(exportDir); // writes the loaded maps back out as map files
        if (args.SkipWhile(a => !a.Equals("--check-map", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } checkFile)
            return Maps.Check(checkFile); // for map makers: does this file load, and does it pass the "Map contract" checks?
        if (args.SkipWhile(a => !a.Equals("--check-maps", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } checkDir)
            return Maps.CheckAll(checkDir); // the same for every map file in a folder (a pack)
        if (args.Any(a => a.Equals("--rain-sim", StringComparison.OrdinalIgnoreCase)))
            return RainCli.Run(args); // headless: a planetoid's tropical rain over hours of the space clock, at its spawn (Source/Weather/RainCli.cs)
        if (args.Any(a => a.Equals("--weather-sim", StringComparison.OrdinalIgnoreCase)))
            return WeatherCli.Run(args); // headless: run the weather simulation for some days and print its storms (Source/Weather)
        if (args.Any(a => a.Equals("--trip-check", StringComparison.OrdinalIgnoreCase)))
            return Space.SpaceCli.Trips(args); // headless: the trips an order would plan between a system's planets (Source/Space/NavTrip.cs)
        if (args.Any(a => a.Equals("--space-ships", StringComparison.OrdinalIgnoreCase)))
            return Space.SpaceCli.Ships(args); // headless: demo ships flying in a star system's gravity (Source/Space/SpaceShips.cs)
        if (args.Any(a => a.Equals("--travel-check", StringComparison.OrdinalIgnoreCase)))
            return GameTravelCheck.Run(args); // headless: free travel step 2, a ship handed to a client's own game and back (GameTravel.cs)
        if (args.Any(a => a.Equals("--two-planetoids", StringComparison.OrdinalIgnoreCase)))
            return WorldContextCheck.Run(args); // headless: two server Games on two planetoids in one process (WorldContext.cs)
        if (args.Any(a => a.Equals("--space-sim", StringComparison.OrdinalIgnoreCase)))
            return Space.SpaceCli.Run(args); // headless: a star system on rails, where every body is over some days (Source/Space)
        if (args.SkipWhile(a => !a.Equals("--check-system", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } systemFile)
            return Space.SpaceCli.Check(systemFile); // for system makers: does this star system file load?
        if (args.Any(a => a.Equals("--gen-planet", StringComparison.OrdinalIgnoreCase)))
            return PlanetGen.Cli(args); // the planet generator (Source/Planets/PlanetGen.cs, Worlds/): writes Maps/Planetoids/NAME.json; --check compares only
        if (args.Any(a => a.Equals("--rig-check", StringComparison.OrdinalIgnoreCase)))
            return RigCheck.Run(args); // headless: a drum's rope over a sheave to a grab, and walking shoes (Source/Constructs/RigCheck.cs)
        if (args.Any(a => a.Equals("--shaft-check", StringComparison.OrdinalIgnoreCase)))
            return ShaftCheck.Run(args); // headless: a shaft sunk beside a levite pipe, a Skip wound up and tipped, a Cage down and up (Source/Constructs/ShaftCheck.cs)
        if (args.Any(a => a.Equals("--ore-check", StringComparison.OrdinalIgnoreCase)))
            return OreCheck.Run(args); // headless: a Sandbox world's ore bodies, a section through each kind's and a column dug through it (Source/Constructs/OreCheck.cs)
        if (args.Any(a => a.Equals("--flood-check", StringComparison.OrdinalIgnoreCase)))
            return FloodCheck.Run(args); // headless: a trench dug from a lake floods, a pit beside it stays dry, a dam dries the trench (Source/Planets/FloodCheck.cs)
        if (args.Any(a => a.Equals("--bore-check", StringComparison.OrdinalIgnoreCase)))
            return BoreCheck.Run(args); // headless: bores (a shaft, declines held and not, a tunnel over a seam) and bedrock against ore (Source/Planets/BoreCheck.cs)
        if (args.Any(a => a.Equals("--check-planetoid", StringComparison.OrdinalIgnoreCase)))
            return PlanetCli.Run(args); // for world makers: a planetoid map's heights, slopes, timing and a picture of its ground (docs/planets/PLANETS.md)
        if (args.Any(a => a.Equals("--map-ops", StringComparison.OrdinalIgnoreCase)))
            return Maps.PrintOps(); // for map makers: every op and its parameters
        if (args.SkipWhile(a => !a.Equals("--gen-map", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } genName)
            return MapKit.MapKitCli.GenMap(genName, args); // the map kit (Source/MapKit): run one generator, write and check its map
        if (args.Any(a => a.Equals("--gen-maps", StringComparison.OrdinalIgnoreCase)))
            return MapKit.MapKitCli.GenMaps(args); // every generator: which outputs differ from the committed files
        if (args.SkipWhile(a => !a.Equals("--gen-plan", StringComparison.OrdinalIgnoreCase)).Skip(1).Take(2).ToArray() is [var planMap, var planPng])
            return MapKit.MapKitCli.GenPlan(planMap, planPng, args); // a top-down PNG plan of any map file (--level y0,y1: one floor)
        if (int.TryParse(args.SkipWhile(a => !a.Equals("--kit", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(), out var vehicleKit))
            VehicleKit.VehicleKitVersion.Force = vehicleKit; // --kit N: every vehicle seed by that kit (1: the shapes as whole generators, 2: the shape grammar), to measure one against the other
        if (args.Any(a => a.Equals("--no-sections", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.VehicleDiversity.SectionsOn = false; // the diversity distance without its front term and identity without its section, as before 2026-11-07 (to measure them)
        if (args.Any(a => a.Equals("--fixed-cabs", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.Vehicle.FixedCabs = true; // body styles phase 3: kit-5 bodies with phase 2's fixed cab shells and hoods (to measure against)
        if (args.Any(a => a.Equals("--no-trim", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.Vehicle.NoTrim = true; // body styles phase 4: kit-5 bodies without the factions' trim and fittings (to measure against)
        if (args.Any(a => a.Equals("--no-spaces", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.BodyLook.NoSpaces = true; // body styles phase 5: kit-5 bodies without the new spaces (upper storeys, cages, side pods), to measure against
        VehicleKit.BodyLook.NoPods = args.Any(a => a.Equals("--no-pods", StringComparison.OrdinalIgnoreCase)); // body styles phase 5: one kind of space left out, to measure each
        VehicleKit.BodyLook.NoBalconies = args.Any(a => a.Equals("--no-balconies", StringComparison.OrdinalIgnoreCase)); // body styles phase 6: without balconies, or without lopsided vehicles
        VehicleKit.BodyLook.NoInteriors = args.Any(a => a.Equals("--no-interiors", StringComparison.OrdinalIgnoreCase)); // body styles phase 7a: rooms without lining, lamps, props or role gear
        VehicleKit.BodyLook.NoAsym = args.Any(a => a.Equals("--no-asym", StringComparison.OrdinalIgnoreCase));
        VehicleKit.BodyLook.NoCages = args.Any(a => a.Equals("--no-cages", StringComparison.OrdinalIgnoreCase));
        VehicleKit.BodyLook.NoUppers = args.Any(a => a.Equals("--no-uppers", StringComparison.OrdinalIgnoreCase));
        if (args.SkipWhile(a => !a.Equals("--upper", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } upperKind)
            VehicleKit.BodyLook.ForceUpper = upperKind; // body styles phase 5: every long room with that upper storey (saloon, deck, none) where the plan allows
        if (args.Any(a => a.Equals("--cage", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.BodyLook.ForceCage = true; // body styles phase 5: every room caged, in its style's pattern (Raider's welded bars where the style has none)
        if (args.SkipWhile(a => !a.Equals("--cab", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } cabKind)
            VehicleKit.CabLook.Force = cabKind; // body styles phase 3: every lofted cab of one kind where the plan allows it (enclosed, crew, caged, armoured, cab-over, merged)
        if (args.SkipWhile(a => !a.Equals("--language", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } language)
            VehicleKit.BodyLook.Force = VehicleKit.BodyLanguage.All.Concat(VehicleKit.BodyArchetype.Languages).FirstOrDefault(l => l.Name.Equals(language, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"--language {language}: one of {string.Join(", ", VehicleKit.BodyLanguage.All.Select(l => l.Name))}"); // kit 5: every body in one language
        VehicleKit.CabStyle.None = args.Any(a => a.Equals("--no-cab-styles", StringComparison.OrdinalIgnoreCase)); // body styles phase 9a: no cab sub-styles (to measure against)
        VehicleKit.BodyArchetype.None = args.Any(a => a.Equals("--no-archetypes", StringComparison.OrdinalIgnoreCase)); // body styles phase 8a: the styles' own bodies, without archetypes (to measure against)
        if (args.SkipWhile(a => !a.Equals("--archetype", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } archetype)
            VehicleKit.BodyArchetype.Force = VehicleKit.BodyArchetype.Find(archetype) ?? throw new ArgumentException($"--archetype {archetype}: one of {string.Join(", ", VehicleKit.BodyArchetype.All.Select(a => a.Name))}"); // body styles phase 8a: every vehicle of a shape it takes in that archetype
        if (args.SkipWhile(a => !a.Equals("--roofline", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } roofline)
            VehicleKit.BodyLook.ForceLine = VehicleKit.Roofline.All.FirstOrDefault(l => l.Name.Equals(roofline, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"--roofline {roofline}: one of {string.Join(", ", VehicleKit.Roofline.All.Select(l => l.Name))}"); // body styles phase 2: every body with one line
        if (args.SkipWhile(a => !a.Equals("--scale", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } scale)
            VehicleKit.BodyLook.ForceScale = VehicleKit.BodyScale.All.FirstOrDefault(l => l.Name.Equals(scale, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException($"--scale {scale}: one of {string.Join(", ", VehicleKit.BodyScale.All.Select(l => l.Name))}"); // body styles phase 2: every body at one scale class
        if (args.SkipWhile(a => !a.Equals("--layers", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } layerText)
        {
            if (!VehicleKit.VehicleLayers.TryParse(layerText, out var layers, out var why))
            {
                Console.WriteLine($"--layers {layerText}: {why}");
                return 1;
            }
            VehicleKit.VehicleLayers.Force = layers; // --layers chassis=5,wear=9: kit 3's layer seeds on every vehicle made (docs/vehiclekit/VEHICLEKIT.md, "Layered variety")
        }
        if (args.SkipWhile(a => !a.Equals("--vary", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } varyText)
        {
            if (!VehicleKit.VehicleLayers.TryLayer(varyText, out var layer))
            {
                Console.WriteLine($"--vary {varyText}: chassis, body, kit or wear");
                return 1;
            }
            var varyBase = int.TryParse(args.SkipWhile(a => !a.Equals("--base", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(), out var b) ? b : 1;
            VehicleKit.VehicleLayers.Vary = (layer, varyBase); // --vary wear [--base S]: the seeds a tool loops over become that layer's, on seed S
        }
        if (args.Any(a => a.Equals("--no-armoury", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.VehicleArmoury.On = false; // the styles' own guns only, to measure what the vehicle armoury changes (VehicleArmoury.cs)
        if (args.Any(a => a.Equals("--no-gunsmith", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.VehicleGunsmith.On = false; // the style's guns only, without the gunsmith's big guns made for each vehicle (VehicleGunsmith.cs)
        if (args.Any(a => a.Equals("--gunsmith-report", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.VehicleGunsmith.Report(); // what the gunsmith offers vehicles of a range of masses at each tier
        if (args.Any(a => a.Equals("--check-armoury", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.VehicleArmouryCli.CheckArmoury(args); // every armoury recipe fitted on a test turret, round-tripped through a blueprint, with its numbers
        if (args.Any(a => a.Equals("--armoury-report", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.VehicleArmouryCli.Report(args); // distinct guns per style and shape over seeds, and the full check with --check
        if (args.Any(a => a.Equals("--no-identity-gate", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.VehicleIdentity.GateOn = false; // kit 2 without its identity re-plan, to measure what the check changes
        if (args.SkipWhile(a => !a.Equals("--gen-interior", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } interiorOf)
            return GenInterior(interiorOf, args); // the interior planner and builder (Source/Interiors, docs/sandbox/INTERIORS.md)
        if (args.Any(a => a.Equals("--interior-walk", StringComparison.OrdinalIgnoreCase)))
            return InteriorWalk(args); // a scripted player walk-through of a fitted construct (docs/sandbox/INTERIORS.md "Phase 6")
        if (args.Any(a => a.Equals("--gen-engine", StringComparison.OrdinalIgnoreCase)))
            return EngineKit.EngineKitCli.Cli(args); // the Engine Kit: a modular engine built for a request (docs/vehiclekit/ENGINEKIT.md)
        if (args.Any(a => a.Equals("--gen-engine-parts", StringComparison.OrdinalIgnoreCase)))
            return EngineKit.EngineKitParts.Cli(args); // the Engine Kit's own pieces (the tiers' cylinders), written by C# (--check: compare only)
        if (args.Any(a => a.Equals("--check-builder-parts", StringComparison.OrdinalIgnoreCase)))
            return BuilderPartsCheck.Cli(args); // weapon-builder parts form one connected piece, alone and assembled (was tools/parts/floaters.py)
        if (args.Any(a => a.Equals("--zfight-props", StringComparison.OrdinalIgnoreCase)))
            return PartKit.PropTools.ZFightProps(args); // coplanar faces in prop files corrected in place (was tools/props/zfight_props.py)
        if (args.Any(a => a.Equals("--zfight-moves", StringComparison.OrdinalIgnoreCase)))
            return PartKit.PropTools.ZFightMoves(args); // how far model boxes moved between two git versions (was tools/props/zfight_moves.py)
        if (args.Any(a => a.Equals("--gen-parts", StringComparison.OrdinalIgnoreCase)))
            return PartKit.PartKit.Cli(args); // the part kit: the construct part generators that were Python (docs/sandbox/PARTKIT.md; --check: compare only)
        if (args.SkipWhile(a => !a.Equals("--engine-check", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } engineCheck)
            return EngineTrainCheck.Cli(engineCheck, args); // an engine train run headless: its bell's level, feed and injector buffer, a pipe cut on the way (EngineTrainCheck.cs)
        if (args.Any(a => a.Equals("--speed-test", StringComparison.OrdinalIgnoreCase)))
            return EngineKit.EngineKitSpeed.Cli(args); // blueprints driven flat out on the flat: top speed, times, and what limits them (docs/vehiclekit/ENGINEKIT.md)
        if (args.SkipWhile(a => !a.Equals("--gen-factory", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } genFactory)
            return FactoryKit.FactoryCli.GenFactory(genFactory, args); // the factory kit (Source/FactoryKit, docs/sandbox/design/factory-generator.md): a factory building from a brief
        if (args.SkipWhile(a => !a.Equals("--factory-check", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } factoryCheck)
            return FactoryKit.FactoryCheck.Cli(factoryCheck, args); // a generated factory spawned headless, fed and run: every machine works, the tick stays in budget
        if (args.SkipWhile(a => !a.Equals("--planner-check", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } plannerCheck)
            return FactoryKit.PlannerCheck.Cli(plannerCheck, args); // a site with a Planner Console linked to its lines, stations and ovens: its network, rows and screen (PlannerNet, PlannerScreen)
        if (args.Any(a => a.Equals("--depot-check", StringComparison.OrdinalIgnoreCase)))
            return DepotCheck.Cli(args); // the Tangle Depot as a site start builds it, run headless: its fuel making, the sentries' feed and the cache (survival brief X)
        if (args.SkipWhile(a => !a.Equals("--station-check", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } stationCheck)
        {
            SavePaths.Init(args); // (a player's blueprint, such as a sliced design's, is read from the save folder: --save-dir counts)
            return FactoryKit.StationCheck.Cli(stationCheck, args); // a site's Building Station started on a blueprint headless: its bill, then what it waits on
        }
        if (args.SkipWhile(a => !a.Equals("--plan-check", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } planCheck)
        {
            SavePaths.Init(args);
            return PlanCheck.Cli(planCheck, args); // a ship's build tree checked against a works headless (subassembly flow redesign, step 1)
        }
        if (args.Any(a => a.Equals("--blast-check", StringComparison.OrdinalIgnoreCase)))
            return CallOfSlop.BlastCheck.Cli(args); // hard rock and drill and blast headless: hardness down a line, a blast's rubble, Blast Charges, a joined client (GameSandboxBlasting.cs)
        if (args.Any(a => a.Equals("--trench-check", StringComparison.OrdinalIgnoreCase)))
            return CallOfSlop.TrenchCheck.Cli(args); // a trencher rig dragged through the ground headless: bench cuts, ore, spoil, the hold, its cost (ConstructCutters.cs)
        if (args.Any(a => a.Equals("--wheel-check", StringComparison.OrdinalIgnoreCase)))
            return CallOfSlop.WheelCheck.Cli(args); // a bucket wheel, Rim Arcs or a bucket ladder slewed or dragged through the ground headless (ConstructCutters.cs)
        if (args.Any(a => a.Equals("--boring-check", StringComparison.OrdinalIgnoreCase)))
            return CallOfSlop.BoringCheck.Cli(args); // a boring machine bored into the ground headless: held bores, its rams, lining rings (ConstructCutters.Bore.cs)
        if (args.Any(a => a.Equals("--header-check", StringComparison.OrdinalIgnoreCase)))
            return CallOfSlop.HeaderCheck.Cli(args); // a road header's drum driving a decline, a bay and a drift on Tangle, the shipped Road Header and an Ore Hauler, a joined client (ConstructCutters.Drum.cs)
        if (args.Any(a => a.Equals("--stockpile-check", StringComparison.OrdinalIgnoreCase)))
            return CallOfSlop.StockpileCheck.Cli(args); // a Stockpile Pad stacked by a Stacker Head and reclaimed by a bucket wheel, and the Planner Console's Extraction line and ore gap (ConstructStockpiles.cs)
        if (args.Any(a => a.Equals("--dig-rig-check", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.DigRigCheck.Cli(args); // the shipped digging rigs (trencher, wheel excavator, dragline, stacker) driven and worked on a host with a joined client (terrain brief N)
        if (args.Any(a => a.Equals("--excavator-check", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.ExcavatorCheck.Cli(args); // the Militia Excavator on a host with terrain and a joined client: digs, slews, loads a hauler (docs/vehiclekit/EXCAVATOR-notes.md)
        if (args.Any(a => a.Equals("--economy-sim", StringComparison.OrdinalIgnoreCase)))
            return EconomySimCheck.Cli(args); // a headless Survival host left alone for hours of play: the stations' stock hour by hour (Source/Game/EconomySimCheck.cs)
        if (args.Any(a => a.Equals("--haul-check", StringComparison.OrdinalIgnoreCase)))
            return FactoryKit.FactoryHaul.Cli(args); // the ore loop headless: post, skip, Ore Hauler, tipping bay, refinery
        if (args.SkipWhile(a => !a.Equals("--gen-vehicle", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } genVehicle)
            return VehicleKit.VehicleKitCli.GenVehicle(genVehicle, args); // the vehicle kit (Source/VehicleKit): run a generator, write and check its blueprints
        if (args.SkipWhile(a => !a.Equals("--slice-vehicle", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } sliceVehicle)
            return VehicleKit.VehicleGenJob.SliceReport(sliceVehicle, args); // seeds made in slices as a dynamic spawn makes them: time, slices, the longest spans by their yields
        if (args.SkipWhile(a => !a.Equals("--sweep-vehicle", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } sweepVehicle)
            return VehicleKit.VehicleDriveCheck.Report(VehicleKit.VehicleKitCli.SweepVehicle(sweepVehicle, args)); // many seeds of a shape, built and checked, nothing written
        if (args.Any(a => a.Equals("--preview-construct", StringComparison.OrdinalIgnoreCase) || a.Equals("--preview-gallery", StringComparison.OrdinalIgnoreCase) || a.Equals("--preview-shot", StringComparison.OrdinalIgnoreCase) || a.Equals("--anim-gallery", StringComparison.OrdinalIgnoreCase)))
            return ConstructPreview.Cli(args); // a blueprint or part as a turnable web page for an agent to publish (Source/DevTools/ConstructPreview.cs, tools/preview/)
        if (args.Any(a => a.Equals("--crew-check", StringComparison.OrdinalIgnoreCase)))
            return CrewCheck.Cli(args); // a crewed ship flown by its seated crew against a target, its crew shot act by act; --crew-scale N (Source/Crew/CrewCheck.cs)
        if (args.Any(a => a.Equals("--linked-check", StringComparison.OrdinalIgnoreCase)))
            return LinkedCheck.Cli(args); // linked logistics tried headless on the showcase (Source/DevTools/LinkedCheck.cs)
        if (args.SkipWhile(a => !a.Equals("--sub-blueprint", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } subBlueprint)
        {
            // a blueprint's sub-blueprint tree, and the flat build against one that merges each use (SubBlueprints.cs)
            SavePaths.Init(args); // (the player's blueprints are read from the save folder: --save-dir counts)
            return SubBlueprints.Cli(subBlueprint, args);
        }
        if (args.Any(a => a.Equals("--gen-module", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.ModuleGen.Cli(args); // a module design of a tag and size, written as a module blueprint (VehicleKit/BlueprintScript.Modules.cs)
        if (args.Any(a => a.Equals("--module-choice", StringComparison.OrdinalIgnoreCase)))
            return ModuleChoice.Cli(args); // a faction's module choice for each free socket of a ship (module-sockets.md 9; ModuleChoice.cs)
        if (args.SkipWhile(a => !a.Equals("--check-vehicle", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } vehicleFile)
            return VehicleKit.VehicleKitCli.CheckVehicle(vehicleFile); // the vehicle check on any blueprint file
        if (args.Any(a => a.Equals("--no-drive-gate", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.VehicleDriveCheck.GateOn = false; // the spawn's drive check off, to measure what it catches and costs (VehicleDriveCheck.cs)
        if (args.Any(a => a.Equals("--stress-check", StringComparison.OrdinalIgnoreCase)))
            return StressCheck.Cli(args); // hundreds of wrecks and haulers in orbit, headless: what an idle, busy world costs (Source/DevTools/StressCheck.cs)
        if (args.Any(a => a.Equals("--battle-check", StringComparison.OrdinalIgnoreCase)))
        {
            if (args.Any(a => a.Equals("--old-pierce", StringComparison.OrdinalIgnoreCase)))
                ConstructBores.On = false;
            if (args.Any(a => a.Equals("--no-break-up", StringComparison.OrdinalIgnoreCase)))
                ConstructBreakUp.On = false;
            if (args.Any(a => a.Equals("--no-bore-holes", StringComparison.OrdinalIgnoreCase)))
                ConstructBores.Holes = false;
            return BattleCheck.Cli(args); // a capital ship under railgun fire headless: what each volley did and cost (Source/DevTools/BattleCheck.cs)
        }
        if (args.Any(a => a.Equals("--tunnel-check", StringComparison.OrdinalIgnoreCase)))
            return TunnelCheck.Cli(args); // a fast body fired at small ones headless: stopped or passed through, list and grid (Source/DevTools/TunnelCheck.cs)
        if (args.Any(a => a.Equals("--skin-check", StringComparison.OrdinalIgnoreCase)))
            return SkinCheck.Cli(args); // does each ship's drawn skin collide where it is drawn: rays, a standing player, a dropped plate (Source/DevTools/SkinCheck.cs)
        if (args.Any(a => a.Equals("--ship-keys-check", StringComparison.OrdinalIgnoreCase)))
            return ShipKeysCheck.Cli(args); // each ship on Ship keys held still and each key held in turn: which way its thrusters push (Source/DevTools/ShipKeysCheck.cs)
        if (args.Any(a => a.Equals("--ladder-check", StringComparison.OrdinalIgnoreCase)))
            return LadderCheck.Cli(args); // every ladder on the shipped blueprints climbed up and down headless (Source/DevTools/LadderCheck.cs)
        if (args.Any(a => a.Equals("--ride-check", StringComparison.OrdinalIgnoreCase)))
            return RideCheck.Cli(args); // a player walked round moving ships headless: every tick their frame changed or lapsed (Source/DevTools/RideCheck.cs)
        if (args.SkipWhile(a => !a.Equals("--flight-check", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } flightFile)
            return VehicleKit.VehicleFlightCheck.Cli(flightFile); // the aircraft's flight check on any blueprint: climb, hover level, go forward (a ship's too)
        if (args.SkipWhile(a => !a.Equals("--drive-check", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } driveFile)
            return VehicleKit.VehicleDriveCheck.Cli(driveFile, args); // the spawn's drive check on any blueprint: level, and a throttle pulse moves it
        if (args.SkipWhile(a => !a.Equals("--brief", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } briefOf)
            return VehicleKit.VehicleBriefCli.Run(briefOf, args); // phase 8: a vehicle's behaviour brief for an AI (VehicleBrief.cs)
        if (args.SkipWhile(a => !a.Equals("--context", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } contextOf)
            return VehicleKit.VehicleContextCli.Run(contextOf, args); // phase 7: what a spawn context changes against neutral (VehicleContext.cs)
        if (args.Any(a => a.Equals("--gen-vehicles", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.VehicleKitCli.GenVehicles(args); // every vehicle generator: which outputs differ from the committed files
        if (args.SkipWhile(a => !a.Equals("--identity", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } identityOf)
            return VehicleKit.VehicleIdentity.Cli(identityOf, args); // how much each seed reads as its faction, its weak points, and which read as another (VehicleIdentity.cs)
        if (args.SkipWhile(a => !a.Equals("--diversity", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } diversityOf)
            return VehicleKit.VehicleQualityCli.Diversity(diversityOf, args); // the vehicle kit's quality tools (VehicleQuality.cs): how alike a shape's seeds are, what never varies
        if (args.SkipWhile(a => !a.Equals("--body-report", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } bodyStyle)
            return VehicleKit.BodyReportCli.Run(bodyStyle, args); // what a style's rooms are made of, and how their cross-sections differ (docs/vehiclekit/BODY-STYLES.md)
        if (args.SkipWhile(a => !a.Equals("--diversity-style", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } diversityStyle)
            return VehicleKit.VehicleQualityCli.DiversityStyle(diversityStyle, args); // the same for every shape of a style
        if (args.Any(a => a.Equals("--press-sweep", StringComparison.OrdinalIgnoreCase)))
            return PressSweep.Cli(args); // which Assembler recipes a Press could make instead (PressSweep.cs; Assembler PR 3): a list to approve
        if (args.Any(a => a.Equals("--prepare-check", StringComparison.OrdinalIgnoreCase)))
            return PrepareCheck.Cli(args); // a held spawn's Preparing time, headless: steps by part kind, measure, join (Source/DevTools/PrepareCheck.cs)
        if (args.Any(a => a.Equals("--machine-blocks", StringComparison.OrdinalIgnoreCase)))
            return MachineBlocks.Cli(args); // a blueprint's block machines: each Core's cells, bed rectangle and idle cells (MachineBlocks.cs)
        if (args.Any(a => a.Equals("--conduit-check", StringComparison.OrdinalIgnoreCase)))
            return ConstructConduit.Cli(args); // how a pre-built's wires were laid as conduit along its walls (ConstructConduit.cs)
        if (args.Any(a => a.Equals("--route-ends", StringComparison.OrdinalIgnoreCase)))
            return RouteEndsProbe.Cli(args); // how auto-routed links leave and arrive at their ports: turns and short legs by the ends (RouteEndsProbe.cs)
        if (args.Any(a => a.Equals("--dress-skin", StringComparison.OrdinalIgnoreCase)))
            return HullLoft.DressCli([.. args.SkipWhile(a => !a.Equals("--dress-skin", StringComparison.OrdinalIgnoreCase)).Skip(1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal))]); // a plain skin's dress plan, its subparts and the built dress (HullLoft.Dress.cs)
        if (args.Any(a => a.Equals("--handoff-check", StringComparison.OrdinalIgnoreCase)))
            return HandOffCheck.Cli(args); // a station's parts handed on by lifters and Roller Tile runs to its pick pad, headless (ConstructLifterHandOff.cs)
        if (args.Any(a => a.Equals("--arm-kit", StringComparison.OrdinalIgnoreCase)))
            return ArmKitCheck.Cli(args); // the arm kit's blueprints built headless and each Arm Core's spec: chain, load chart, speed (ArmKit.cs)
        if (args.Any(a => a.Equals("--arm-swap-carry", StringComparison.OrdinalIgnoreCase)))
            return ArmKitMigrate.Carry(args);
        if (args.Any(a => a.Equals("--arm-swap-find", StringComparison.OrdinalIgnoreCase)))
            return ArmKitMigrate.Find(args); // the nearest place each blocked fixed arm's kit preset fits and keeps its jobs (ArmKit.cs)
        if (args.Any(a => a.Equals("--arm-swap-check", StringComparison.OrdinalIgnoreCase)))
            return ArmKitMigrate.Cli(args); // does each fixed arm's kit preset fit where the fixed arm stands (ArmKit.cs)
        if (args.Any(a => a.Equals("--reactor-design", StringComparison.OrdinalIgnoreCase)))
            return ReactorDesignCli.Cli(args); // the Reactor Designer's stacks headless: each start's numbers against the stack built from its blueprint, a blueprint's and a body's round trip (ReactorDesign.cs)
        if (args.Any(a => a.Equals("--reactor-check", StringComparison.OrdinalIgnoreCase)))
            return ReactorCheck.Cli(args); // modular reactor stacks headless: each kind of stack built, fuelled and run against its rating (ConstructReactor.cs)
        if (args.Any(a => a.Equals("--belt-check", StringComparison.OrdinalIgnoreCase)))
            return BeltCheck.Cli(args); // bulk belts headless: a hopper, a climbing belt, a sorter and two bins; the step's cost and the wire (BulkBelts.cs)
        if (args.Any(a => a.Equals("--pack-check", StringComparison.OrdinalIgnoreCase)))
            return PackCheck.Cli(args); // welded groups on a pad, packed as one kind and back out as the group (PackedGroups.cs)
        if (args.Any(a => a.Equals("--bake-kit", StringComparison.OrdinalIgnoreCase)))
            return BakeKitCheck.Cli(args); // each bake kit built from its blueprint and baked into its part, then laid at other turns (BakeKits.cs)
        if (args.Any(a => a.Equals("--room-fill", StringComparison.OrdinalIgnoreCase)))
            return RoomFillPictures.Cli(args); // the Ship Designer's room fill: every layout for a few hulls as plans on one page, with the checks (DesignRoomFill.cs)
        if (args.Any(a => a.Equals("--start-pictures", StringComparison.OrdinalIgnoreCase)))
            return StartPictures.Cli(args); // the Ship Designer's starts as their drop-down pictures on one sheet, with their check counts (DesignThumb.cs)
        if (args.Any(a => a.Equals("--weapon-design", StringComparison.OrdinalIgnoreCase)))
            return WeaponDesignCli.Cli(args); // weapon designs (the Weapon Designer) checked headless: the shipped turrets' blueprints, a save's round trip, numbers and checks (WeaponDesign.cs)
        if (args.Any(a => a.Equals("--weapon-check", StringComparison.OrdinalIgnoreCase)))
            return WeaponCheck.Cli(args); // (turret modules fitted, fed, fired, lifted out and refitted on a test stand: not --check-weapon)
        if (args.Any(a => a.Equals("--engine-socket-check", StringComparison.OrdinalIgnoreCase)))
            return EngineSocketCheck.Cli(args); // engine modules fitted on a round engine socket in each style, and their works found through plug and plate

        if (args.Any(a => a.Equals("--part-built-check", StringComparison.OrdinalIgnoreCase)))
            return PartBuiltCheck.Cli(args); // a part-built placing (Constructs/PartBuilt.json) headless: parts left off as ghosts, a client's copy, the save, fitted back whole (ConstructPlans.cs)
        if (args.Any(a => a.Equals("--design-check", StringComparison.OrdinalIgnoreCase)))
            return DesignCheck.Cli(args); // a ship design as a body, headless: its elements, the held spawn's build, a drop on the ground, its tick cost, wire and save (DesignParts.cs)
        if (args.Any(a => a.Equals("--bake-check", StringComparison.OrdinalIgnoreCase)))
            return BakeCheck.Cli(args); // bakes a group headless and checks the round trip: boxes, meshes, the design's wire and save copies, un-baking (BakedParts.cs)
        if (args.Any(a => a.Equals("--slice-check", StringComparison.OrdinalIgnoreCase)))
            return SliceCheck.Cli(args); // a ship design sliced into Hull Section pieces headless: counts, sizes, keys made into parts, the sliced blueprint (DesignSlice.cs)
        if (args.Any(a => a.Equals("--hull-section", StringComparison.OrdinalIgnoreCase)))
            return HullLoft.SectionCli([.. args.SkipWhile(a => !a.Equals("--hull-section", StringComparison.OrdinalIgnoreCase)).Skip(1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal))]); // a dressed hull section from its key: counts and checks (HullLoft.Section.cs)
        if (args.Any(a => a.Equals("--form-panel", StringComparison.OrdinalIgnoreCase)))
            return HullLoft.PanelCli([.. args.SkipWhile(a => !a.Equals("--form-panel", StringComparison.OrdinalIgnoreCase)).Skip(1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal))]); // a formed panel from a preset: its key, counts and checks (HullLoft.Panels.cs)
        if (args.Any(a => a.Equals("--press-part", StringComparison.OrdinalIgnoreCase)))
            return CallOfSlop.Pressed.Cli([.. args.SkipWhile(a => !a.Equals("--press-part", StringComparison.OrdinalIgnoreCase)).Skip(1)]); // a pressed part: its key, numbers and checks; list, presets, sweep (Pressed.cs)
        if (args.Any(a => a.Equals("--former-presets", StringComparison.OrdinalIgnoreCase)))
            return FormerPresets.Cli(); // every catalogue wing and rotor against the key a Fan or Airframe Former would cut for it (FormerPresets.cs)
        if (args.Any(a => a.Equals("--maker-report", StringComparison.OrdinalIgnoreCase)))
            return MakerRoutes.Cli(args); // each Assembler recipe's maker as the Assembler retires: press chain, one-piece bake, station kit, and the oven size (MakerRoutes.cs)
        if (args.SkipWhile(a => !a.Equals("--bill", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } billOf)
            return ConstructBill.Cli(billOf); // a blueprint's bill: the pieces it needs by key with counts (WorkOrders.cs)
        if (args.Any(a => a.Equals("--bench-compare", StringComparison.OrdinalIgnoreCase)))
            return BenchCompare(args); // two frame-rate benchmark runs side by side (Program.Bench.cs, docs/perf/BENCHMARK.md)
        if (args.Any(a => a.Equals("--bench-parts", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchParts(args); // run-time parts and part shapes over many generated vehicles, offline and host + client (Source/App/BenchParts.cs)
        if (args.Any(a => a.Equals("--bench-material", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchMaterial(args); // the material painter: parts of other materials, round trips, a client's requests over RakNet (Source/App/BenchMaterial.cs)
        if (args.Any(a => a.Equals("--bench-cookoff", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchCookOff(args); // an ordnance rack's cook-off chain and bombs set off in the air (Source/App/BenchCookOff.cs)
        if (args.Any(a => a.Equals("--bench-fuelblast", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchFuelBlast(args); // tanks with fuel in them going up: drums, a tanker, a chain, a fused hull (Source/App/BenchFuelBlast.cs)
        if (args.Any(a => a.Equals("--bench-dig", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchDig(args); // what changing the ground costs: ops, a chunk's mesh, collision and rays over a dug site (Source/App/BenchDig.cs)
        if (args.Any(a => a.Equals("--bench-mega", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchMega(args); // what a massive blast costs: tick time, allocation, bytes sent, over a busy scene (Source/App/BenchMegaBlast.cs)
        if (args.Any(a => a.Equals("--bench-vehicle-guns", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchVehicleGuns(args); // the gunsmith's guns by hand: fire each, land salvoes of each shell on the next vehicle, tick CPU (Source/App/BenchVehicleGuns.cs)
        if (args.Any(a => a.Equals("--bench-aircraft", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchAircraft(args); // AI aircraft: ground and air spawn through the dynamic spawn, bot pilots on patrol and landing (Source/App/BenchAircraft.cs)
        if (args.Any(a => a.Equals("--bench-fuse-net", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchFuseNet(args); // the fuse tool's requests and units between a host and a client over RakNet (Source/App/BenchFuse.cs)
        if (args.Any(a => a.Equals("--bench-fuse", StringComparison.OrdinalIgnoreCase)))
            return SelfTest.BenchFuse(args); // what fusing buys: plain against fused hulls (Source/App/BenchFuse.cs)
        if (args.Any(a => a.Equals("--kit-report", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.VehicleDriveCheck.Report(VehicleKit.VehicleQualityCli.KitReport(args)); // every style and shape: failures, their reasons, cost, parts, mass
        if (args.SkipWhile(a => !a.Equals("--family", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } familyOf)
            return VehicleKit.VehicleDriveCheck.Report(VehicleKit.VehicleFamiliesCli.Family(familyOf, args)); // a model line's marks and variants and how close they read (VehicleConvoys.cs)
        if (args.SkipWhile(a => !a.Equals("--convoy", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } convoyOf)
            return VehicleKit.VehicleDriveCheck.Report(VehicleKit.VehicleFamiliesCli.Convoy(convoyOf, args)); // a convoy's plan, each member made and checked (VehicleConvoys.cs)
        if (args.SkipWhile(a => !a.Equals("--cargo", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } cargoOf)
            return VehicleKit.VehicleDriveCheck.Report(VehicleKit.VehicleCargoCli.Run(cargoOf, args)); // phase 9: what kit-4 vehicles carry for themselves (VehicleCargo.cs)
        if (args.Any(a => a.Equals("--no-cargo", StringComparison.OrdinalIgnoreCase)))
            VehicleKit.Vehicle.CargoOn = false; // the cargo pass off, to measure what it changes
        if (args.SkipWhile(a => !a.Equals("--role", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } roleOf)
            return VehicleKit.VehicleDriveCheck.Report(VehicleKit.VehicleRolesCli.Role(roleOf, args)); // kit 4: a style's vehicles for a role and tier, what they measured against it (VehicleRoles.cs)
        if (args.Any(a => a.Equals("--grade-vehicle", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.VehicleQualityCli.GradeVehicle(args); // the user's grade of a seed, into docs/vehiclekit/grades.json
        if (args.Any(a => a.Equals("--grade-report", StringComparison.OrdinalIgnoreCase)))
            return VehicleKit.VehicleQualityCli.GradeReport(args); // grades turned into suggestions
        if (args.SkipWhile(a => !a.Equals("--check-devedit", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } devEditDir)
            return DevEditPackage.Cli(devEditDir); // a prop editor change package (or a folder of them): does it load? (DevEditPackage.cs)
        if (args.SkipWhile(a => !a.Equals("--check-weapon", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } weaponFile)
            return WeaponSet.Check(weaponFile); // for modders: does this weapon (or attachment) file load?
        if (args.SkipWhile(a => !a.Equals("--export-weapons", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } weaponDir)
            return WeaponSet.Export(weaponDir); // writes the loaded weapons and attachments back out as files
        if (args.SkipWhile(a => !a.Equals("--check-part", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } partFile)
            return PartTools.Check(partFile); // for part makers: does this part (fragment, base, registry) file load, and where does it fit?
        if (args.SkipWhile(a => !a.Equals("--surface-detail", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } detailDir)
            return SurfaceDetail.Cli(detailDir); // the materials' detail textures as pictures (SurfaceDetail.cs, docs/render/MATERIALS.md)
        if (args.Any(a => a.Equals("--look-report", StringComparison.OrdinalIgnoreCase)))
            return LookReport(args); // how finished blueprints look: paint, colours, finishes, lamps, likeness (Program.LookReport.cs, docs/sandbox/constructs/look.md)
        if (args.Any(a => a.Equals("--check-ports", StringComparison.OrdinalIgnoreCase)))
            return PortMounts.Cli(args); // does every link port sit on something drawn? (Source/Constructs/PortMounts.cs)
        if (args.Any(a => a.Equals("--check-starts", StringComparison.OrdinalIgnoreCase)))
            return StoryStarts.Check(); // the story's starts (Story/Starts): what each holds, what's refused and why (docs/story/STARTS.md)
        if (args.Any(a => a.Equals("--building-design-check", StringComparison.OrdinalIgnoreCase)))
            return DesignBuildings.Cli(args.SkipWhile(a => !a.Equals("--building-design-check", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--")) ?? "all"); // a Building Designer design's blocks, numbers and checks (DesignBuildings.cs)
        if (args.SkipWhile(a => !a.Equals("--check-building", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } buildingNames)
            return BuildingWalkCheck.Cli(buildingNames); // can a standing person use the building? (BuildingWalkCheck.cs)
        if (args.Any(a => a.Equals("--check-construct-parts", StringComparison.OrdinalIgnoreCase)))
            return ConstructParts.CheckCli(); // Sandbox construct parts and blueprints: what loads, what's refused and why (Source/Constructs)
        if (args.Any(a => a.Equals("--check-mods", StringComparison.OrdinalIgnoreCase)))
            return Mods.CheckCli(args.SkipWhile(a => !a.Equals("--check-mods", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--"))); // mods: what they change and whether it loads (docs/mods/MODS.md)
        if (args.Any(a => a.Equals("--check-parts", StringComparison.OrdinalIgnoreCase)))
            return PartTools.CheckAll(args.SkipWhile(a => !a.Equals("--check-parts", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault(a => !a.StartsWith("--")));
        if (args.SkipWhile(a => !a.Equals("--export-parts", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } partDir)
            return PartTools.Export(partDir, args.Any(a => a.Equals("--resolved", StringComparison.OrdinalIgnoreCase))); // part files normalised (or resolved)
        if (args.Any(a => a.Equals("--master", StringComparison.OrdinalIgnoreCase)))
            return MasterServerApp.Run(args); // public server list, see ServerBrowser.cs
        if (args.SkipWhile(a => !a.Equals("--bake", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } bakeDir)
            return NavBake.BakeAll(bakeDir); // Release workflow: every shipped map's nav graph, built once and shipped (BotNavBake.cs)
        if (args.SkipWhile(a => !a.Equals("--stuck-report", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } stuckDir)
            return StuckSpots.Cli(stuckDir, args); // merges stuck-spot reports and logs from testers and CI (StuckSpots.cs)
        if (args.SkipWhile(a => !a.Equals("--verify-update", StringComparison.OrdinalIgnoreCase)).Skip(1).Take(2).ToArray() is [var manifestFile, var zipFile])
            return UpdateVerifyCli.Run(manifestFile, zipFile, // Release workflow: the game's own updater checks the package (UpdateVerifyCli.cs)
                args.SkipWhile(a => !a.Equals("--platform", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() ?? UpdateManifest.CurrentPlatform);

        CrashLog.OpenBreadcrumb(AppFolders.Logs); // the windowed game: breadcrumb.txt, and the last run's if it crashed (CrashLog.cs)
        InstallCrashInfo(args); // the game state in a crash report, and the main menu's note after a hard crash (Program.CrashInfo.cs)

        // Saves live in %APPDATA%\CallOfSlop (or portable.txt / --save-dir) so they carry over between builds (SavePaths.cs).
        // The smoke test works on a throwaway copy and never touches the real save folder.
        args = BenchArgs(args); // --bench: the frame-rate benchmark is a window-tool run over a spots file (Program.Bench.cs)
        _shotTool = args.Any(a => a.Equals("--light-shots", StringComparison.OrdinalIgnoreCase)); // (Program.LightShots.cs)
        var perfShot = args.Any(a => a.Equals("--perf-shot", StringComparison.OrdinalIgnoreCase)); // (Program.Perf.cs)
        var megaWindow = args.Any(a => a.Equals("--mega-host", StringComparison.OrdinalIgnoreCase) || a.Equals("--mega-client", StringComparison.OrdinalIgnoreCase)
            || a.Equals("--zrange-host", StringComparison.OrdinalIgnoreCase) || a.Equals("--zrange-client", StringComparison.OrdinalIgnoreCase)); // (Program.MegaWindow.cs, Program.ZombieRange.cs)
        Ui.BackendDraw = args.Any(a => a.Equals("--imgui-backend-draw", StringComparison.OrdinalIgnoreCase)); // the package's ImGui GL renderer (ImGuiRenderer.cs)
        Ui.BackendNewFrame = args.Any(a => a.Equals("--imgui-backend-frame", StringComparison.OrdinalIgnoreCase)); // the GLFW backend's own NewFrame every frame (UiPlatformFrame.cs)
        var allocFrames = args.Any(a => a.Equals("--alloc-frames", StringComparison.OrdinalIgnoreCase)); // (Program.AllocFrames.cs)
        perfShot |= allocFrames; // (the same sandbox, no frame cap, settings never saved)
        _glBench = args.Any(a => a.Equals("--gl-bench", StringComparison.OrdinalIgnoreCase)); // render timings (Program.GlBench.cs)
        _stressShots = args.Any(a => a.Equals("--stress-shots", StringComparison.OrdinalIgnoreCase)); // (Program.StressShots.cs)
        _ragdollShots = args.Any(a => a.Equals("--ragdoll-shots", StringComparison.OrdinalIgnoreCase)); // (Program.RagdollShots.cs)
        _vehicleShots = args.Any(a => a.Equals("--vehicle-shots", StringComparison.OrdinalIgnoreCase)); // (Program.VehicleShots.cs)
        _vehicleSheet = args.Any(a => a.Equals("--vehicle-sheet", StringComparison.OrdinalIgnoreCase)); // (Program.VehicleSheet.cs)
        _shotTool |= _stressShots | _ragdollShots | _vehicleShots | _vehicleSheet;
        CrowdTiers = args.Any(a => a.Equals("--crowd-tiers", StringComparison.OrdinalIgnoreCase)); // the mass horde's tier colours (Program.Zombies.cs)
        var windowShot = WindowShotArgs(args); // --window-shot: pictures of the real window for an agent's own checking (Program.WindowShot.cs)
        if (_shotTool || perfShot || megaWindow || _glBench || windowShot)
        {
            SavePaths.UseSmokeSandbox(args);
            // A dev build's tool runs (window shots, the bench and the tour, perf and GL checks) skip the BRUTAL logo; a release still shows it.
            _noSplash = !BuildInfo.IsRelease;
        }
        else
            SavePaths.Init(args);
        // --no-splash: a dev build's test launch (host, join, a plain window) skips the logo too; a release always shows it (licence section 2.2).
        if (!BuildInfo.IsRelease && args.Any(a => a.Equals("--no-splash", StringComparison.OrdinalIgnoreCase)))
            _noSplash = true;
        _settings = Settings.Load();
        DesignParts.InstallCatalogue(); // (the Ship Designer draws any game part a Catalogue part piece names: DesignParts.Catalogue.cs)
        ShipDesignerArgs(args); // --ship-designer [MODE] [--sd-shot N]: open the Ship Designer at start (Program.ShipDesigner.cs)
        // A crash in the game a person plays shows its reason in a message box (CrashLog.cs); tool runs (the Ship Designer's
        // scripted ones too), an agent's --no-splash launch and --no-crash-box only log it (a modal box would hold the run until
        // someone closes it), and their breadcrumb says "tool run", so a killed one isn't reported as a crash at the next start.
        CrashLog.ShowDialog = !(_shotTool || perfShot || megaWindow || _glBench || windowShot || allocFrames || ShipDesignerToolRun)
                              && !args.Any(a => a.Equals("--no-splash", StringComparison.OrdinalIgnoreCase) || a.Equals("--no-crash-box", StringComparison.OrdinalIgnoreCase));
        if (!CrashLog.ShowDialog)
            CrashLog.MarkToolRun();
        if (_windowShot)
            WindowShotSettings(args);
        // Steam, when this run asks for it (a Steam build, steam_appid.txt, --steam; Program.Steam.cs). A Steam build
        // started outside Steam hands over to Steam here and quits.
        if (InitSteam(args))
            return 0;
        InitSteamNet(args); // lobbies, invites, +connect_lobby, Rich Presence (Program.SteamNet.cs)
        Ui.BenchSettings = _settings; // the workbench's "Show incompatible parts" checkbox
        AppearanceStore.Load(); // (Appearance.cs)
        LoadoutStore.Load();
        Console.WriteLine($"[update] this build: {BuildInfo.Label} (protocol {ServerInfo.ProtocolVersion})");
        {
            // Update check (Source/Updates): in the background, never blocking startup; release builds only, at most every 6 h.
            Updater.Shared = new Updater(null, SavePaths.PathOf("update_check.txt"), SavePaths.ExeFolder);
            if (_settings.UpdateCheck && BuildInfo.IsRelease && !SteamPlatform.IsSteamBuild) // Steam builds update through Steam
                Updater.Shared.Check(manual: false);
            // Old versions the updater installed are removed once this build reaches its menu (UpdateCleanup.cs).
            UpdateCleaner.Shared = new UpdateCleaner(SavePaths.ExeFolder, BuildInfo.ReleaseVersion, SavePaths.PathOf(UpdateCleanup.LogFileName), SavePaths.Folder);
        }
        _lagMs = FlagValue(args, "--lag");
        _lossPct = FlagValue(args, "--loss");
        _forceNoUpnp = args.Any(a => a.Equals("--no-upnp", StringComparison.OrdinalIgnoreCase));
        if (Array.FindIndex(args, a => a.Equals("--powers", StringComparison.OrdinalIgnoreCase)) is var pi and >= 0 && pi + 1 < args.Length)
            Game.PowersForce = args[pi + 1].Equals("on", StringComparison.OrdinalIgnoreCase); // (faction controllers: on in survival only, else as asked: GameCrewPowers.cs)
        _freeTravel = args.Any(a => a.Equals("--free-travel", StringComparison.OrdinalIgnoreCase)); // (dev, free travel step 2: GameTravel.cs)
        _frameCapOff = _windowShot || _shotTool || perfShot || megaWindow || _glBench; // these measure frame rates: never capped (Program.FrameCap.cs)
        RenderCaps.ReadArgs(args); // --gl-on=..., --gl-no=... (RenderCaps.cs)
        if (args.Any(a => a.Equals("--no-merge", StringComparison.OrdinalIgnoreCase)))
            ConstructRender.MergeOn = false; // constructs drawn box by box, as before merged meshes (docs/render/MERGED-MESHES.md)
        if (args.Any(a => a.Equals("--no-contrast", StringComparison.OrdinalIgnoreCase)))
            LightGrid.ContrastForcedOff = true; // each material's own roughness whatever the Video setting (a before picture of material contrast)
        if (args.Any(a => a.Equals("--no-sun-shadows", StringComparison.OrdinalIgnoreCase)))
            SunShadows.ForcedOff = true; // no ship shadows from the sun whatever the Video setting (a before picture)
        if (args.Any(a => a.Equals("--no-world-shadows", StringComparison.OrdinalIgnoreCase)))
            WorldShadows.ForcedOff = true; // no ground or tree shadows from the sun whatever the Video setting (a before picture)
        if (args.Any(a => a.Equals("--no-dark-interiors", StringComparison.OrdinalIgnoreCase)))
            RoomShade.ForcedOff = true; // ship rooms keep the sky's light whatever the Video setting (a before picture)
        if (args.Any(a => a.Equals("--cpu-light-bake", StringComparison.OrdinalIgnoreCase)))
            ShipLightGpu.Off = true; // ship designs' light baked by the CPU's tracer, not the GPU's (ShipLightGpu.cs; a before picture or timing)
        if (args.SkipWhile(a => !a.Equals("--light-bake-budget", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } lbb && float.TryParse(lbb, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lbbMs) && lbbMs > 0)
            ShipLightGpu.BudgetMs = lbbMs; // the GPU time a frame's ship light bake may take (ms, default 6: a software renderer's slow frames need more)
        if (args.Any(a => a.Equals("--no-lamp-shadows", StringComparison.OrdinalIgnoreCase)))
            LampShadows.ForcedOff = true; // lamps shine through walls whatever the Video setting (a before picture)
        if (args.Any(a => a.Equals("--no-lamp-beams", StringComparison.OrdinalIgnoreCase)))
            LampBeams.ForcedOff = true; // no cones of light in the air under spot lamps whatever the Video setting (a before picture)
        if (args.Any(a => a.Equals("--no-volume-clouds", StringComparison.OrdinalIgnoreCase)))
            CloudVolume.ForcedOff = true; // the sky's old flat cloud layer whatever the Sky quality (a before picture)
        if (args.Any(a => a.Equals("--no-cloud-shadow", StringComparison.OrdinalIgnoreCase)))
            CloudVolume.ShadeForcedOff = true; // the volume clouds cast no shadow (a before picture, a cost check)
        if (args.Any(a => a.Equals("--no-aerial-fog", StringComparison.OrdinalIgnoreCase)))
            AerialFog.ForcedOff = true; // the haze as step 1's flat lit fog, not the volume (a before picture, a cost check)
        if (args.Any(a => a.Equals("--no-far-dug", StringComparison.OrdinalIgnoreCase)))
            PlanetRenderer.FarDugOff = true; // coarse planet pages as built over dug ground, as before (a before picture, a cost check)
        if (args.Any(a => a.Equals("--no-dug-strata", StringComparison.OrdinalIgnoreCase)))
            PlanetRenderer.DugStrataOff = true; // dug walls on a planet take no rock layers or bedding, as before (a before picture)
        if (args.Any(a => a.Equals("--no-dug-dark", StringComparison.OrdinalIgnoreCase)))
            PlanetRenderer.DugSkyOff = true; // dug ground on a planet takes the open sky everywhere, as before mining brief K2 (a before picture, a bench)
        if (args.Any(a => a.Equals("--no-hit-marks", StringComparison.OrdinalIgnoreCase)))
            HitMarks.On = false; // (no marks where rounds struck constructs: Render/HitMarks.cs)
        if (args.Any(a => a.Equals("--no-under-dark", StringComparison.OrdinalIgnoreCase)))
            UnderSky.ForcedOff = true; // bodies, players, zombies, lamps and fog under dug ground as before lighting brief L2 (a before picture, a bench)
        if (args.Any(a => a.Equals("--no-volume-fog", StringComparison.OrdinalIgnoreCase)))
            VolumeFog.ForcedOff = true; // no volumetric fog over planetoids whatever the Video setting (a before picture)
        if (args.Any(a => a.Equals("--no-eye-adjust", StringComparison.OrdinalIgnoreCase)))
            PostFx.EyeForcedOff = true; // no eye adjustment whatever the Video setting (a before picture, a cost check: Fx/PostFx.Eye.cs)
        if (args.Any(a => a.Equals("--no-contact", StringComparison.OrdinalIgnoreCase)))
            PostFx.ContactForcedOff = true; // no contact shadows under bodies whatever the Video setting (a before picture)
        if (args.Any(a => a.Equals("--no-light-clusters", StringComparison.OrdinalIgnoreCase)))
            LightGrid.ClustersForcedOff = true; // (every pixel loops over the first 64 dynamic lights: the clusters' before)
        if (args.Any(a => a.Equals("--merged-repoint", StringComparison.OrdinalIgnoreCase)))
            Renderer.MergedBaseInstance = false; // (merged draws as before step 2 of the OpenGL 4.6 plan: --gl-bench's before)
        if (args.Any(a => a.Equals("--no-bevels", StringComparison.OrdinalIgnoreCase)))
            LightGrid.BevelsForcedOff = true; // box edges drawn sharp whatever the Video setting (a before picture of edge bevels)
        if (args.Any(a => a.Equals("--no-occlusion", StringComparison.OrdinalIgnoreCase)))
            ConstructRender.OcclusionOn = false; // merged chunks drawn whether or not something hides them (ConstructRenderOcclusion.cs)
        if (args.Any(a => a.Equals("--no-idle-merge", StringComparison.OrdinalIgnoreCase)))
            ConstructRender.DormOn = false; // idle machine blocks walked every frame, not drawn from their chunk's idle mesh (ConstructRenderBatch.cs)
        if (args.Any(a => a.Equals("--no-eye-steady", StringComparison.OrdinalIgnoreCase)))
            ConstructRender.OcclusionEyeMove = 0; // (throwaway: the branch's behaviour, for comparing)
        if (args.Any(a => a.Equals("--no-sheets", StringComparison.OrdinalIgnoreCase)))
            ConstructRender.SheetsOn = false; // floor tiles box by box, not as one textured box per rectangle (ConstructRenderSheets.cs)
        if (args.Any(a => a.Equals("--no-chunk-lod", StringComparison.OrdinalIgnoreCase)))
            ConstructRender.ChunkLodOn = false; // every merged box drawn however far (the far detail level, ConstructRenderBatch.cs)
        if (FlagAfter(args, "--lod-px", 0) is var lodPx and > 0)
            (ConstructRender.LodPixels, ConstructRender.LodPixelsForced) = (lodPx, true); // the far detail level drops boxes under this many pixels (the Video settings' Far detail: Low 3, Medium 1.5, High 0.5)
        (_cliStartRound, var roundValue) = ZombiesRoundFlag(args); // --zombies-round N (or =N): the next Zombies runs start at round N
        _cliTestKit = args.Any(a => a.Equals("--test-kit", StringComparison.OrdinalIgnoreCase));
        var plain = SavePaths.WithoutSaveDir(args).Where(a => !a.StartsWith("--") && !ReferenceEquals(a, roundValue)).ToArray();

        // Remove the router mapping even if the process is closed abruptly.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _upnp?.Dispose();

        try
        {
            AudioSystem.Init();
            AudioSystem.MasterVolume = _settings.Volume;
            AudioSystem.Music.Volume = _settings.MusicVolume;
            MediaDirector.Level = _settings.MediaVolume;
            MediaDirector.Others = _settings.MediaOthers;
            MediaDirector.OthersWeb = _settings.MediaOthersWeb;
            MediaDirector.BlockAds = _settings.MediaBlockAds;
            MediaDirector.BlockWebAds = _settings.MediaBlockWebAds;
            Ui.MediaAdsChanged = () =>
            {
                _settings.MediaBlockAds = MediaDirector.BlockAds;
                _settings.MediaBlockWebAds = MediaDirector.BlockWebAds;
                _settings.MediaOthersWeb = MediaDirector.OthersWeb;
                _settings.Save();
            };
            MediaBrowser.Allowed = !_shotTool && !_windowShot; // (a test run never starts a browser)
            (AudioSystem.EffectsVolume, AudioSystem.FootstepVolume) = (_settings.EffectsVolume, _settings.FootstepVolume);
            AudioSystem.OwnGunVolume = _settings.OwnGunVolume;
            LoadAudioMix(); // audio_mix.json from the Audio mixer window, if there is one (Program.AudioMixer.cs)
            CreateWindow();
            if (!_noSplash)
                RunSplash(); // the BRUTAL logo before anything else, even with a command-line shortcut (licence section 2.2); test runs skip it

            // Command-line shortcuts skip the lobby.
            if (UrlProtocol.FindLink(plain) is { } inviteLink)
                JoinFromInvite(inviteLink); // a clicked callofslop://join/... link (Program.Listing.cs)
            else if (plain.Length > 0 && plain[0].Equals("host", StringComparison.OrdinalIgnoreCase))
            {
                if (plain.Length > 1 && ushort.TryParse(plain[1], out var hp))
                    _settings.Port = hp;
                StartSession(LobbyAction.Host);
            }
            else if (plain.Length > 1 && plain[0].Equals("join", StringComparison.OrdinalIgnoreCase) && InviteCode.LooksLikeInvite(plain[1]))
                JoinFromInvite(plain[1]); // "join ABCD-EFGH-JKMN-PQRS"
            else if (plain.Length > 0 && plain[0].Equals("join", StringComparison.OrdinalIgnoreCase))
            {
                if (plain.Length > 1)
                    _settings.JoinAddress = Settings.CleanAddress(plain[1]);
                if (plain.Length > 2 && ushort.TryParse(plain[2], out var jp))
                    _settings.Port = jp;
                StartSession(LobbyAction.Join);
            }

            if (allocFrames)
                StartAllocFrames(args); // --alloc-frames: bytes allocated per frame by perf area, frame-counted, then quit (Program.AllocFrames.cs)
            else if (perfShot)
                StartPerfShot(args); // --perf-shot: the perf window and overlay over a short match, screenshotted, then quit (Program.Perf.cs)
            else if (megaWindow && args.Any(a => a.StartsWith("--zrange-", StringComparison.OrdinalIgnoreCase)))
                StartZombieRange(args); // --zrange-host / --zrange-client: the far zombie crowd drawn and hit on each peer (Program.ZombieRange.cs)
            else if (megaWindow)
                StartMegaWindow(args); // --mega-host / --mega-client: a massive blast's cost in the real window, frame by frame, then quit (Program.MegaWindow.cs)
            if (_glBench)
                RunGlBench(args); // --gl-bench: the OpenGL 4.6 experiments timed on heavy maps, then quit (Program.GlBench.cs)
            else if (_stressShots)
                RunStressShots(args); // --stress-shots: Horde Stress's hordes staging, descending, merged and advancing, then quit (Program.StressShots.cs)
            else if (_vehicleShots)
                RunVehicleShots(args); // --vehicle-shots: shaded pictures of generated vehicles, then quit (Program.VehicleShots.cs)
            else if (_vehicleSheet)
                RunVehicleSheet(args); // --vehicle-sheet: a contact sheet of a shape's seeds for grading, then quit (Program.VehicleSheet.cs)
            else if (_ragdollShots)
                RunRagdollShots(args); // --ragdoll-shots: picture strips of ragdoll deaths, then quit (Program.RagdollShots.cs)
            else if (_shotTool)
                RunLightShots(args); // --light-shots: baked lighting on/off pictures of one map, then quit (Program.LightShots.cs)
            else
            {
                RunLoop();
                if (CrashLog.QuitReason.Length == 0) // (every way out names itself: QuitBecause, the window's close callback)
                    CrashLog.Quitting(_window.ShouldClose ? "the window's close flag was set without a close request" : "the main loop ended without a reason");
            }
        }
        catch (Exception ex)
        {
            CrashLog.Report("main loop exception", ex, fatal: true);
            Console.WriteLine($"FATAL: {ex}");
            if (_windowShot)
                WsSay($"FAILED: {ex.Message} (the window or GL context could not start, or the run crashed: callofslop.log)");
            return 1;
        }
        finally
        {
            EndSession("");
            _manualList?.Dispose(); // "Run a server list for friends" (Program.Listing.cs)
            ShutdownSteamNet();
            ShutdownSteam(); // Program.Steam.cs
            Ui.Dispose();
            MediaDirector.Shutdown(AudioSystem);
            AudioSystem.Dispose();
            Glfw.Terminate();
            if (!_windowShot && !_shotTool && !_perfShot && !_allocFrames && !_glBench) // the tool runs borrow settings temporarily; never save them
            {
                _settings.Save();
            }
        }
        return _wsExit;
    }

    /// <summary>The game runs without a console window, so console output goes to callofslop.log (serverlist.log for --master, which can run beside the game).</summary>
    private static void SetUpLogFile(string[] args)
    {
        try
        {
            var name = args.Any(a => a.Equals("--master", StringComparison.OrdinalIgnoreCase)) ? "serverlist.log"
                : args.Any(a => a.Equals("--net-client", StringComparison.OrdinalIgnoreCase)) ? $"netclient-{Environment.ProcessId}.log" // beside a running game (NetClientProcess.cs)
                : args.Any(a => a.Equals("--alloc-join", StringComparison.OrdinalIgnoreCase)) ? "alloc-client.log" // --alloc-frames as a joiner, beside a host on the same machine (Program.AllocFrames.cs)
                : args.Any(a => a.StartsWith("join:", StringComparison.OrdinalIgnoreCase)) ? "callofslop-join.log" // the window tool's joined client (--net join:IP), beside its host: Windows locks the host's log
                : "callofslop.log";
            // (the tee keeps the last lines for a crash report: CrashLog.cs)
            var writer = new CrashLogTee(new StreamWriter(AppFolders.LogPath(name), append: false) { AutoFlush = true });
            Console.SetOut(writer);
            Console.SetError(writer);
        }
        catch
        {
            // No log; not fatal.
        }
    }

    private static int _cliStartRound;
    private static bool _cliTestKit;

    /// <summary>"--zombies-round 30" or "--zombies-round=30": the round, and the separate value argument (so it isn't read as a port).</summary>
    private static (int Round, string? Value) ZombiesRoundFlag(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith("--zombies-round=", StringComparison.OrdinalIgnoreCase) && int.TryParse(a["--zombies-round=".Length..], out var r))
                return (Math.Clamp(r, 1, Game.MaxStartRound), null);
            if (a.Equals("--zombies-round", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && int.TryParse(args[i + 1], out r))
                return (Math.Clamp(r, 1, Game.MaxStartRound), args[i + 1]);
        }
        return (0, null);
    }

    private static int FlagValue(string[] args, string name)
    {
        var arg = args.FirstOrDefault(a => a.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase));
        return arg != null && int.TryParse(arg[(name.Length + 1)..], out var v) ? Math.Max(0, v) : 0;
    }

    private static nint GetGlProc(byte* name) => Glfw.PInvoke.GetProcAddress(name);

    private static void ContextHints(int major, int minor, bool debug)
    {
        Glfw.DefaultWindowHints();
        Glfw.WindowHint(GlfwWindowHint.ClientApi, Glfw.Constants.GLFW_OPENGL_API);
        Glfw.WindowHint(GlfwWindowHint.ContextVersionMajor, major);
        Glfw.WindowHint(GlfwWindowHint.ContextVersionMinor, minor);
        Glfw.WindowHint(GlfwWindowHint.OpenGlProfile, Glfw.Constants.GLFW_OPENGL_CORE_PROFILE);
        Glfw.WindowHint(GlfwWindowHint.OpenGlForwardCompat, Glfw.Constants.GLFW_TRUE);
        Glfw.WindowHint(GlfwWindowHint.OpenGlDebugContext, debug ? Glfw.Constants.GLFW_TRUE : Glfw.Constants.GLFW_FALSE);
        Glfw.WindowHint(GlfwWindowHint.Samples, 4);
    }

    private static void CreateWindow()
    {
        Glfw.ErrorCallback += SafeClipboard.LogGlfwError; // rate-limited (an image on the clipboard raises one per paste)
        SurfaceDetail.Prepare(); // the materials' detail textures are drawn on the thread pool while the window opens
        if (!Glfw.Init())
            throw new Exception("Failed to initialize GLFW");

        // OpenGL 4.6 core, nothing older (RenderCaps.cs, docs/render/OPENGL46.md).
        ContextHints(4, 6, debug: !BuildInfo.IsRelease && !_glBench); // dev builds: a debug context for KHR_debug output
        try
        {
            _window = Glfw.CreateWindow(new GlfwWindow.CreateInfo { Title = "Call of Slop", Size = new int2(_settings.Width, _settings.Height) });
        }
        catch (InvalidOperationException ex)
        {
            throw new NotSupportedException($"Call of Slop needs OpenGL 4.6, and this graphics driver could not make a 4.6 core context ({ex.Message}). Update the graphics driver.", ex);
        }
        if (_window.IsNull())
            throw new NotSupportedException("Call of Slop needs OpenGL 4.6, and this graphics driver could not make a 4.6 core context. Update the graphics driver.");
        SetWindowIcon();
        _window.MakeContextCurrent();
        _vsync = _settings.VSync;
        Glfw.SwapInterval(_vsync ? 1 : 0);
        PerfLimit.VSync = _vsync; // (F9's "limited by" line: PerfLimit.cs)

        if (!Glad.Initialize(GlLoader))
            throw new Exception("Failed to load OpenGL functions (GLAD)");
        RenderCaps.Detect();
        if (!BuildInfo.IsRelease && !_glBench)
            GlDebug.Install(); // the driver reports GL errors as they happen

        Gfx.Init();
        InitPerf(); // the perf window's GPU timer and music counter (Program.Perf.cs)
        Ui.Init(_window);
        Ui.TextSize = _settings.TextSize;
        ApplyDisplay(); // windowed / borderless / fullscreen from settings.txt

        // Remember the windowed size and position the player drags to.
        _window.OnSize += (_, size) =>
        {
            if (_settings.Display == DisplayMode.Windowed && size.X > 0 && size.Y > 0)
            {
                _settings.Width = size.X;
                _settings.Height = size.Y;
            }
        };
        _window.OnPosition += (_, pos) =>
        {
            if (_settings.Display == DisplayMode.Windowed)
                _windowedPos = pos;
        };
        _window.OnContentScale += (_, _) => Ui.NoteMonitor(_window, Glfw.PrimaryMonitor); // the monitor's scaling changed: Text size Auto follows (UiTextSize.cs)

        _window.OnKey += OnKey;
        _window.OnClose += _ => CrashLog.Quitting("the window was asked to close (its X button, Alt+F4, the taskbar, or Windows closing it)");
        _window.OnChar += OnWebChar;
        _window.OnMouseButton += OnMouseButton;
        _window.OnScroll += OnScroll;
        _window.OnFocus += (_, focus) =>
        {
            if (focus != GlfwFocusEvent.GainFocus)
                SetMouseCaptured(false);
            else
                Keybinds.ForgetNames(); // key names follow the keyboard layout, which may have changed meanwhile (Keybinds.cs)
        };
    }

    // =====================================================================
    // Sessions (lobby <-> match)
    // =====================================================================

    private static void StartSession(LobbyAction kind, Invite? invite = null)
    {
        if (kind == LobbyAction.Join && _steamJoinHost == 0 && StartSteamJoin(_settings.JoinAddress))
            return; // a Steam lobby: the session starts once the lobby names the host (Program.SteamNet.cs)
        EndSession("");
        _lobbyMessage = "";
        _joinInvite = invite;
        var loadout = LoadoutStore.Active();
        try
        {
            NetPeer net;
            var bots = 0;
            switch (kind)
            {
                case LobbyAction.SinglePlayer:
                    net = NetPeer.Offline();
                    bots = _rangeLaunch != null ? 0 : _settings.Bots; // the Workbench Range is just you
                    break;
                case LobbyAction.Host:
                    net = HostNet(_settings.Port, Game.MaxPeople - 1); // RakNet, plus Steam sockets and a lobby with Steam (Program.SteamNet.cs)
                    bots = _settings.HostBots;
                    BeginHostAddressing(); // the address line, UPnP, STUN and the invite code (Program.Listing.cs)
                    break;
                default:
                    net = JoinNet(); // Steam sockets to a lobby's host, else RakNet to the address (Program.SteamNet.cs)
                    break;
            }

            if (_lagMs > 0 || _lossPct > 0)
                Console.WriteLine(net.SimulateBadNetwork(_lagMs, _lagMs / 5, _lossPct)
                    ? $"[test] simulating {_lagMs} ms latency and {_lossPct}% loss"
                    : "[test] network simulator not available in this RakNet build");

            var map = RangeMap ?? (kind == LobbyAction.Join ? Maps.All[0] : _settings.PickMap(bots + 1)); // joiners get the host's map; random picks a map that fits everyone
            var world = kind == LobbyAction.SinglePlayer && _rangeLaunch == null && _settings.Mode == GameMode.Sandbox ? Ui.TakeSinglePlayerWorld(map, _settings.SandboxSurvival, Game.DeathByte(_settings.SandboxDeath, _settings.SandboxKeepPack), _settings.SandboxShipGravity) : null; // (UiWorlds.cs)
            if (world != null && Maps.All.FirstOrDefault(m => m.Name == world.Meta.MapName) is { } worldMap)
                map = worldMap; // (a saved world's own map)
            if (_settings.WorldKey == 0)
            {
                _settings.WorldKey = (ulong)Random.Shared.NextInt64(1, long.MaxValue); // (who this PC is to a saved world: kept with the settings)
                _settings.Save();
            }
            _session = new Game(net, AudioSystem, DisplayName(), loadout.Primary, loadout.Secondary, bots, _settings.Difficulty, map.Id,
                loadout.Grenade, loadout.Equipment, loadout.PrimaryKit, loadout.SecondaryKit, loadout.Perks)
                {
                    // (the look: the APPEARANCE screen, GameCosmeticLoadout.cs)
                    ChosenLook = AppearanceStore.Look,
                    LocalWorldKey = _settings.WorldKey,
                    WorldAutosaveMinutes = _settings.WorldAutosaveMinutes,
                };
            _session.WarmupEnabled = true; // ready-up before every match (single player: Ready or Deploy starts it)
            _session.AutoStartSeconds = kind == LobbyAction.Host ? _settings.AutoStart : 0;
            _session.ScoreLimitMode = _settings.ScoreLimit; // Auto or Fixed (ScoreLimits.cs); clients get the limit itself in the mode state
            _session.TeamSelection = _settings.TeamSelect; // team rules (TeamPick.cs); clients learn the host's from the mode state
            _session.MaxTeamDiff = _settings.TeamMaxDiff;
            ConfigureLobbyRoom(_session, kind); // the pre-match lobby room and team balance (Program.LobbyRoom.cs)
            _session.BotGearMode = _settings.BotGear; // host setting: bots match the players' level (BotGear.cs)
            _session.HostHordeCap = _settings.ZombieHordeCap; // host setting (ZombieHorde.cs): the server's cap; clients don't need it
            if (kind != LobbyAction.Join)
            {
                _session.ZStartRound = _cliStartRound > 0 ? _cliStartRound : _settings.ZombieStartRound; // host settings (ZombiesStartRound.cs); clients learn them from the lobby state
                _session.ZTestKit = _cliTestKit || _settings.ZombieTestKit;
                _session.StressSize = _settings.ZombieStressSize; // host settings: a horde stress map's size and endless waves (ZombiesCrowdStress.cs; the server's own)
                _session.StressEndless = _settings.ZombieStressEndless;
            }
            if (kind != LobbyAction.Join)
                _session.GravityPercent = _settings.Gravity; // host setting (GameGravity.cs); clients learn it from the Welcome and the lobby state
            _session.FreeTravel = _freeTravel || !_settings.TravelTogether; // host setting: a ship with one client aboard lands on its own game (GameTravel.cs); "Travel together" keeps the group landing
            _session.DestructionEnabled = _settings.Destruction; // host setting (GameDestruction.cs): the server decides what breaks
            ApplyVoiceHostSettings(_session, kind == LobbyAction.Join); // "Allow voice chat", dead chat (Program.Voice.cs)
            _session.Mode = GameModes.Fits(_settings.Mode, map) ? _settings.Mode : GameMode.FreeForAll; // clients learn the host's mode from the server; Zombies needs a Zombies map
            if (world != null && _session.Mode == GameMode.Sandbox)
                _session.WorldAttach(world); // a saved world, single player (hosting: the lobby room picks it, UiWorlds.cs)
            if (kind != LobbyAction.Join)
                Console.WriteLine($"[session] {kind}: {GameModes.Name(_session.Mode)} on {map.Name} with {bots} bots{(_session.Mode != _settings.Mode ? $" ({GameModes.Name(_settings.Mode)} doesn't play on this map)" : "")}");
            _session.TrueRandom = kind != LobbyAction.Join && _settings.MapRandom && MapPack.IsTrueRandom(_settings.MapPack); // the map vote draws from every pack
            World.PhysicsMode = kind == LobbyAction.Join ? PhysicsMode.Classic : _settings.Physics; // joiners: the host's, from the Welcome
            if (kind == LobbyAction.Host)
            {
                _session.ServerName = _settings.ServerNameOrDefault;
                _session.GamePort = _settings.Port;
                _session.SteamBans = new HashSet<ulong>(_settings.SteamBans); // refused at the door (GameSteamAuth.cs)
                StartHostListing(_session); // register on a server list, or run one (Program.Listing.cs)
            }
            if (_rangeLaunch != null)
                ConfigureRange(_session); // Program.Workbench.cs: built weapons, no loadout screen
            Game.SettleMemory(); // a loading moment: clean up now rather than in a tick mid-match
            _joinMenuPending = kind == LobbyAction.Join; // (a client doesn't know the mode yet: it waits to hear it, so Sandbox drops straight in)
            if (!_joinMenuPending && !_session.SkipsLoadout && !_session.SkipsStartLoadout && !_session.LobbyEnabled)
                Ui.OpenMenu(_session); // pick a loadout before the first spawn (Gun Game: none, you spawn straight in)
            Ui.PauseOpen = false;
            SetMouseCaptured(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not start: {ex}");
            _lobbyMessage = kind == LobbyAction.Host && ex.Message.Contains("SocketPortAlreadyInUse")
                ? $"Port {_settings.Port} is already in use (is another copy hosting?). Pick another port."
                : ex.Message;
            EndSession(_lobbyMessage);
        }
    }

    private static void EndSession(string message)
    {
        CloseShipDock(); // (the Ship Designer over a docked ship goes with the session, its apply unsent: Program.SandboxDock.cs)
        CloseWeaponDesigner(); // (a console's designers go with the session too: the main menu draws them now, from its Designer hub)
        CloseReactorDesigner();
        if (message.Length > 0)
            _lobbyMessage = message;
        if (_session != null)
        {
            _session.Dispose();
            _session = null;
        }
        TravelEnd(); // (the link to the host behind a kept planetoid: Program.Travel.cs)
        StopHostListing(); // Program.Listing.cs
        EndSteamNet(); // the Steam lobby and presence (Program.SteamNet.cs)
        if (_upnpTask is { IsCompleted: false })
            _upnpTask.Wait(TimeSpan.FromSeconds(4));
        _upnpTask = null;
        _upnp?.Dispose();
        _upnp = null;
        Ui.MenuOpen = false;
        Ui.PauseOpen = false;
        _deathCam.Stop();
        Ui.ResetLobby();
        if (_window != null)
            SetMouseCaptured(false);
    }

    // =====================================================================
    // Main loop
    // =====================================================================

    /// <summary>Quits the game at the end of this frame and logs who asked ("[quit]" in callofslop.log: CrashLog.Quitting).</summary>
    private static void QuitBecause(string why)
    {
        CrashLog.Quitting(why);
        _quit = true;
    }

    private static void RunLoop()
    {
        var last = Glfw.Time;
        while (!_window.ShouldClose && !_quit)
        {
            CrashLog.NextFrame(); // the breadcrumb (CrashLog.cs): frame number and phase, readable after a native crash
            CrashLog.Phase = "events";
            CrashLog.Detail = "";
            if (CrashLog.Frame == _crashTestAt)
                CrashTest(); // --crash-test N: a crash on purpose, to try the crash message (Program.CrashInfo.cs)
            using (Perf.Measure(PerfArea.Events)) // the perf window's areas (Source/Perf, Program.Perf.cs)
                Glfw.PollEvents();
            SteamPlatform.RunCallbacks(); // overlay, persona and avatar callbacks (no-op without Steam)
            var now = Glfw.Time;
            if (_windowShot)
                WindowShotTick(now); // (Program.WindowShot.cs)
            FrameDt = Math.Min(now - last, 0.1);
            last = now;

            if (_settings.DisplayDirty)
                ApplyDisplay();
            Ui.TextSize = _settings.TextSize;
            Ui.Subtitles(_settings); // the story's words on screen: their size and colour (UiSubtitles.cs)

            if (_settings.VSync != _vsync)
            {
                _vsync = _settings.VSync;
                Glfw.SwapInterval(_vsync ? 1 : 0);
                PerfLimit.VSync = _vsync;
            }

            if (_session is { } game)
            {
                if (game.Disconnected && _link == null) // (a visit that ended goes back to the link: Program.Travel.cs)
                {
                    if (!WsRejoin(game.Status, now)) // (the window tool's joined client: its host may still be starting up)
                        EndSession(game.Status);
                }
                else
                {
                    CrashLog.Phase = "input";
                    using (Perf.Measure(PerfArea.Input))
                    {
                        if (TrackLobbyRoom(now)) // the lobby room: no player to steer (Program.LobbyRoom.cs)
                            UpdateLobbyRoom(now);
                        else
                            UpdateLocalPlayer(now);
                    }
                    var paused = game.Net.IsOffline && Ui.PauseOpen;
                    CrashLog.Phase = "game update";
                    if (game.IsServer)
                    {
                        game.TripShare = _settings.TripFuelPercent / 100.0; // (host settings, Settings > Gameplay: GameNavTrip.cs)
                        game.TimeSpeedMost = _settings.TimeSpeedMost;
                        game.SpaceFuelPercent = _settings.SpaceFuelPercent;
                    }
                    if (!paused)
                        using (Perf.Measure(PerfArea.Game))
                            game.Update(now, FrameDt);
                    AllocProfile.Stop(); // (the game's alloc sections end with its update: --alloc-frames; off it is one check)
                    TravelTick(now); // free travel: a planetoid kept on this PC beside the link to the host (Program.Travel.cs)
                }
            }
            CrashLog.Phase = "voice, lists, audio";
            using (Perf.Measure(PerfArea.Audio))
                UpdateVoice(now); // voice chat: the mic in, voices out (Program.Voice.cs)
            RuntimeParts.Tick(); // run-time parts nothing uses are freed when their tables fill, between ticks (RuntimeParts.cs)
            TickPartsWatch(now); // part hot reload: --watch-parts (Program.PartsReload.cs)
            UpdateListing(now); // server lists and the invite code (Program.Listing.cs)
            UpdateSteamNet(); // pending lobby joins, the lobby's data, Rich Presence (Program.SteamNet.cs)

            // Menu music outside a session, lobby music around matches, silence while one is live (Music.cs).
            var perf = Perf.Measure(PerfArea.Audio);
            AudioSystem.Music.Volume = _settings.MusicVolume;
            AudioSystem.Music.HardbassOnly = _settings.MusicChoice == MusicChoice.HardbassOnly;
            AudioSystem.Music.SetMood(MusicPlayer.MoodFor(_session != null, _session?.Phase ?? MatchPhase.Playing));
            AudioSystem.Music.JukeboxOpen = Ui.MusicPlayerOpen && _session == null; // the main menu's music player takes over (UiMusicPlayer.cs)
            UpdateModuleCutFx(); // module sockets' cutting rings at work (Program.SandboxModules.cs)
            perf.Dispose();

            Perf.Gpu?.BeginFrame(); // the perf window's GPU passes (Source/Perf/PerfGpu.cs): nothing while it's closed
            CrashLog.Phase = "render";
            perf = Perf.Measure(PerfArea.Render);
            if (_session == null)
                MapThumbs.Pump(Gfx, now); // map select pictures: at most one per frame, before the scene (Source/Render/MapThumbnails.cs)
            SurfaceThumbs.Pump(Gfx); // the texture paint tool's material swatches, while its list asks for them (Source/Render/SurfaceThumbnails.cs)
            if (Ui.WorkbenchOpen)
                PartThumbs.Pump(Gfx); // workbench part pictures: a few per frame, cached (Source/Render/PartThumbnails.cs)
            if (Ui.ShipDesignerOpen)
            {
                DesignThumbs.Pump(Gfx); // the Ship Designer palette's piece pictures: a few per frame once its Pieces panel wants them (Source/Render/DesignThumbs.cs)
                StartThumbs.Pump(Gfx); // the Ship Designer's "New from..." pictures: one a frame while its drop-down is open (Source/Render/StartThumbs.cs)
            }
            if (Ui.WeaponDesignerOpen || Ui.ReactorDesignerOpen)
                WeaponPreview.Pump(Gfx); // the Weapon Designer's 3D picture: drawn again only when the design or the view changes (Source/Render/WeaponPreview.cs)
            CrewPortraits.Pump(Gfx, now); // crew faces for the Crew panel, a few a frame while it asks (Source/Render/CrewPortraits.cs)
            SandboxTiles.Pump(Gfx); // the Sandbox inventory's tile atlas: made over a few frames once the window wants it, then kept (Source/Render/SandboxTiles.cs)
            if (_session != null && InLobbyRoom)
                RenderLobbyRoom(now); // the lobby's map behind the menu: its assets are drawn (loaded) before the match
            else if (_session != null)
                Render(now);
            else
                RenderLobbyBackground(now);
            if (Ui.Preview is { } showcase)
                DrawGunsmithPreview(showcase, now);
            if (Ui.ShipDesignerOpen && (_session == null || Ui.ShipDesignerInMatch) && Ui.ShipYardFrame is { } designerFrame)
                DrawShipDesignerYard(designerFrame); // the Ship Designer's 3D yard, behind its panels (UiShipDesigner.cs)
            if (Ui.BuildingDesignerOpen && _session == null && Ui.BuildingYardFrame is { } buildingFrame)
                DrawShipDesignerYard(buildingFrame); // the Building Designer's yard, on the same renderer (UiBuildingDesignerYard.cs)
            if (Ui.AppearanceOpen && _session == null && Ui.LookPreview is { } lookPreview)
                DrawAppearancePreview(lookPreview, now); // the APPEARANCE screen's turning model (Program.Appearance.cs)
            perf.Dispose();

            CrashLog.Phase = "ui";
            StormIdle(now); // (no world drawn lately: the storm's wind stops; Program.Storm.cs)
            perf = Perf.Measure(PerfArea.Ui);
            using (Perf.Measure(PerfArea.UiNewFrame)) // (the UI's sub-areas: which part of a slow UI frame was slow)
                Ui.BeginFrame();
            if (_settings.ShowFps)
                FpsCounter.Draw(now);
            var uiPart = Perf.Measure(PerfArea.UiMenus);
            Ui.MainMenu = _session == null; // (the Designer hub and its switchers: UiDesigners.cs)
            if (_session is { } lobbyGame && InLobbyRoom)
            {
                DrawLobbyRoomUi(lobbyGame, now); // Program.LobbyRoom.cs
            }
            else if (_session is { } g)
            {
                // While the weapon workbench is open over the match the player HUD is not drawn at all (the match keeps running).
                var benchCovers = Ui.WorkbenchOpen || Ui.CommandOpen || Ui.ShipDesignerInMatch; // (the command view and the Ship Designer over the match (a docked ship, a console) have the whole screen too: Program.Command.cs, Program.SandboxDock.cs)
                uiPart.Dispose();
                uiPart = Perf.Measure(PerfArea.UiHud);
                if (!benchCovers)
                    DrawStormFrost(); // frost at the edges while you are out in a cold storm (Program.Storm.cs)
                if (!benchCovers && g.OpeningActive)
                    DrawOpeningUi(g, now); // the survival opening has the screen: no HUD (Program.Opening.cs)
                else if (!benchCovers && !_wsNoHands) // (the window tool's --no-hands: a scene picture shows no HUD)
                {
                    DrawNameTags(g); // under the HUD windows (Program.NameTags.cs)
                    DrawIntelMarks(g); // what questioning gave up (GameCrewFleet.cs)
                    if (!Ui.MenuOpen)
                        LocatorHud.Draw(g, Ui.Scale); // the start's locator: a quiet bearing to the depot, later the wreck (LocatorHud.cs)
                    TacticalHud.DrawMarkers(g, now, Ui.Scale); // motion pings, decoy tags, your devices (TacticalHud.cs)
                    LauncherHud.DrawMarkers(g, now, Ui.Scale); // the lock-on brackets, the wire's guide dot, sticky charges (LauncherHud.cs)
                    RadarHud.Draw(g, Ui.Scale, _settings.Bind(GameAction.SeatRadar)); // a craft's radar scope, its contacts and lock (RadarHud.cs)
                    GunnerHud.Draw(g, Ui.Scale, _turretView && !ThirdPerson.Active, TurretZoomNow()); // at a turret's station: the gunsight's readouts (GunnerHud.cs)
                    DrawFriendlyHitText(g, now); // "FRIENDLY" under the friendly hit marker (Program.FriendlyHit.cs)
                    Ui.DrawHud(g, now, _joinAddress, _settings);
                }
                // What the player has just learnt, in the middle of the screen; it waits out the opening, a ride and the bench (UiTechnologies.cs).
                if (Ui.DrawCelebration(g, now, benchCovers || g.OpeningActive))
                    AudioSystem.Effect(Sfx.LevelUp, 0.6f);
                uiPart.Dispose();
                uiPart = Perf.Measure(PerfArea.UiMenus);
                DrawBenchInMatch(now); // a Zombies workbench, open over the match (Program.Zombies.cs)
                DrawCasinoInMatch(now); // a Zombies casino table's panel, over the match (Program.ZombiesCasino.cs)
                DrawTraderInMatch(now); // the Zombies trader's shelf, over the match (Program.ZombiesTrader.cs)
                DrawInventoryInMatch(); // the Zombies parts inventory, over the match (Program.Zombies.cs)
                // The Sandbox debug parts menu, the configure tool's settings panel, the paint tool's colour picker, the tool
                // wheel while held and the physics gun's frozen snowflake, behind a guard (Program.SandboxGuard.cs, board cs01).
                DrawSandboxUiGuarded(now);
                if (Ui.DrawLoadoutMenu(g, now))
                {
                    SetMouseCaptured(true);
                    _swallowClick = true; // the Deploy click mustn't also fire the gun
                }
                if (!benchCovers)
                {
                    uiPart.Dispose();
                    uiPart = Perf.Measure(PerfArea.UiHud);
                    Ui.DrawKillCard(g, _deathCam, now, _settings); // after the loadout screen, so it can sit beside it
                    DrawChatUi(g, now); // the HUD chat and the mic indicator (Program.Voice.cs); chat can't open with the bench up
                    uiPart.Dispose();
                    uiPart = Perf.Measure(PerfArea.UiMenus);
                }
                switch (Ui.DrawPauseMenu(g, _settings, _joinAddress))
                {
                    case PauseAction.Resume:
                        SetMouseCaptured(true);
                        _swallowClick = true;
                        break;
                    case PauseAction.Loadout:
                        if (g.SkipsLoadout)
                            g.LoadoutNotice = GunGameLoadoutText;
                        else
                            Ui.OpenMenu(g);
                        break;
                    case PauseAction.Suicide:
                        g.RequestSuicide(); // normal death flow follows (death cam, then loadout or Gun Game respawn)
                        SetMouseCaptured(true);
                        _swallowClick = true;
                        break;
                    case PauseAction.Leave:
                        g.CloseReason = "The host closed the server from the menu (CLOSE SERVER) and went to the main menu."; // what clients are told (GameHostBye.cs)
                        EndSession("");
                        break;
                    case PauseAction.BackToLobby:
                        g.ReturnToLobbyNow(); // the lobby room, everyone still connected (TrackLobbyRoom frees the mouse)
                        break;
                    case PauseAction.Quit:
                        g.CloseReason = "The host quit the game.";
                        QuitBecause("the pause menu's QUIT button");
                        break;
                }
            }
            else
            {
                if (Ui.LobbyLoadouts)
                {
                    Ui.DrawLobbyLoadouts(AudioSystem, now);
                }
                else if (Ui.ShipDesignerOpen)
                {
                    Ui.DrawShipDesigner(now); // main menu > Designer > Ship Designer (UiShipDesigner.cs)
                }
                else if (Ui.WeaponDesignerOpen)
                {
                    Ui.DrawWeaponDesigner(); // main menu > Designer > Weapon Designer (UiWeaponDesigner.cs; Send to works only at a console)
                }
                else if (Ui.ReactorDesignerOpen)
                {
                    Ui.DrawReactorDesigner(); // main menu > Designer > Reactor Designer (UiReactorDesigner.cs)
                }
                else if (Ui.BuildingDesignerOpen)
                {
                    Ui.DrawBuildingDesigner(now); // main menu > Designer > Building Designer (UiBuildingDesigner.cs)
                }
                else if (Ui.AppearanceOpen)
                {
                    Ui.DrawAppearance(AudioSystem, now, _settings.Name); // main menu > Appearance (UiAppearance.cs)
                }
                else if (DrawWorkbenchLobby(now))
                {
                    // the weapon workbench (Zombies preview) is up instead of the main menu (Program.Workbench.cs)
                }
                else
                {
                    if (SavePaths.TakeWarningOnce() is { } saveWarning)
                        _lobbyMessage = saveWarning; // a save from a newer build that this one won't overwrite (shown once)
                    var action = Ui.DrawLobby(_settings, _lobbyMessage, AudioSystem);
                    if (action == LobbyAction.Quit)
                        QuitBecause("the main menu's QUIT button");
                    else if (Updater.Shared?.QuitRequested == true) // the installed update has started (UiUpdates.cs)
                        QuitBecause("the updater: the installed update has started");
                    else if (action != LobbyAction.None)
                        StartSession(action);
                }
                Ui.ApplyDesignerSwitch(); // a hop the Designer hub or a designer's switcher asked for (UiDesigners.cs)
            }
            uiPart.Dispose();
            uiPart = Perf.Measure(PerfArea.UiDev);
            Ui.DrawAudioMixer(AudioSystem, now, _session?.Local?.WeaponDef ?? Weapons.All[0], _settings.Bind(GameAction.AudioMixer)); // over everything; closed it only turns the meters off (Program.AudioMixer.cs)
            Ui.DrawWeaponTweaks(_session, now, _session?.Local?.WeaponDef ?? Weapons.All[0], _settings.Bind(GameAction.WeaponTweaks)); // dev window over everything; closed one bool check (Program.WeaponTweaks.cs)
            DrawWeatherUi(); // the weather map (F11; Program.Weather.cs): closed one check
            DrawFactionUi(); // the Faction window (F2; Program.Factions.cs): closed one check
            DrawCommandUi(now); // the command view (Home; Program.Command.cs): closed one check
            DrawDevTools(now); // the look-at inspector and prop editor (F6 / F10; Program.DevTools.cs): closed two checks
            uiPart.Dispose();
            using (Perf.Measure(PerfArea.UiPerf))
                DrawPerfUi(now); // the performance window or overlay (F9; Program.Perf.cs): closed one check
            CrashLog.Phase = "ui draw";
            using (Perf.Measure(PerfArea.UiDraw))
            {
                Gfx.Present(); // the scene target (reversed float depth) to the window, under the UI
                Ui.EndFrame();
                Gfx.Rebind(); // (ImGui's renderer leaves its program unbound: ImGuiRenderer.cs)
                if (Ui.Thumbs.Count > 0)
                    DrawGunThumbs(now); // gun pictures on the loadout cards, over the UI
                if (Ui.DesignerOpen)
                    DrawDesignerPreview(now); // the Panel Designer's turning panel, over the UI in its own viewport (Program.SandboxPanelDesigner.cs)
            }
            perf.Dispose();
            Perf.Gpu?.Mark(PerfGpuPass.Ui);

            ShipDesignerShotFrame();
            if (_shotName != null)
            {
                SaveScreenshot(_shotName);
                _shotName = null;
            }
            if (_windowShot)
                WindowShotSave(); // (--window-shot: Program.WindowShot.cs)
            Perf.Gpu?.EndFrame();
            CrashLog.Phase = "swap";
            using (Perf.Measure(PerfArea.Swap))
                _window.SwapBuffers();
            LimitFrame(); // Max FPS: waits out the rest of the frame, input is read right after (Program.FrameCap.cs)
            Perf.EndFrame(); // the frame time always; the areas and counters while the perf window is up (Source/Perf)
            if (_mega != 0)
                MegaWindowFrame(Glfw.Time); // --mega-host / --mega-client (Program.MegaWindow.cs)
            if (_zr != 0)
                ZombieRangeFrame(Glfw.Time); // --zrange-host / --zrange-client (Program.ZombieRange.cs)
            if (_perfShot)
                PerfShotFrame(); // --perf-shot: slow frames logged with the area that spiked (Program.Perf.cs)
            if (_allocFrames)
                AllocFramesTick(); // --alloc-frames (Program.AllocFrames.cs)
        }
    }

    /// <summary>
    /// Shows the BRUTAL logo splash (see <see cref="Splash"/>) in its own little loop before the lobby or any session.
    /// </summary>
    /// <summary>A test run: no logo (window-tool runs, or --no-splash in a dev build). Players always see it.</summary>
    private static bool _noSplash;

    private static void RunSplash()
    {
        while (!_window.ShouldClose && !_quit)
        {
            Glfw.PollEvents();
            SteamPlatform.RunCallbacks();
            var now = Glfw.Time;
            if (!Splash.Active(now))
                break;
            var fb = _window.FramebufferSize;
            if (fb.X > 0 && fb.Y > 0)
                Gfx.BeginFrame(fb.X, fb.Y, new Vector3(0.04f, 0.04f, 0.05f));
            Ui.BeginFrame();
            Splash.Draw(now, allowSkip: true);
            Ui.EndFrame();
            _window.SwapBuffers();
        }
    }

    /// <summary>The lobby shows the arena from a slow orbiting camera.</summary>
    private static void RenderLobbyBackground(double now)
    {
        var fb = _window.FramebufferSize;
        if (fb.X <= 0 || fb.Y <= 0)
            return;
        // Preview the map currently picked in the lobby (or selected on the map select screen while it's up).
        // (with "random from pack" picked, the background tours the pack's maps, a different one every 12 seconds; True Random: every pack's)
        var pick = Ui.MapSelectPreview;
        var tour = MapPack.RandomPool(pick?.Pack ?? _settings.MapPack, Maps.Packs, Maps.All);
        var random = pick != null ? pick.Value.Map == null : _settings.MapRandom;
        var preview = random ? tour[(int)(now / 12) % tour.Count] : Maps.Find(pick?.Map ?? _settings.MapName);
        if (preview != null && preview != World.Map)
            World.SetMap(preview);
        var map = World.Map;
        Gfx.BeginFrame(fb.X, fb.Y, map.Sky);
        var a = (float)now * 0.08f;
        var r = map.ViewRadius;
        var eye = new Vector3(MathF.Sin(a) * r * map.HalfX / MathF.Max(map.HalfX, map.HalfZ), r * 0.4f + MathF.Sin((float)now * 0.2f) * 2f,
            MathF.Cos(a) * r * map.HalfZ / MathF.Max(map.HalfX, map.HalfZ));
        var fwd = Vector3.Normalize(new Vector3(0, 1.5f, 0) - eye);
        AudioSystem.SetListener(eye, fwd);
        Gfx.SetCamera(Matrix4x4.CreateLookAt(eye, eye + fwd, Vector3.UnitY), Matrix4x4.CreatePerspectiveFieldOfView(1.1f, fb.X / (float)fb.Y, 0.05f, map.FarPlane));
        Gfx.SetFog(map.Sky, map.FogStart * 1.5f, map.FogEnd * 1.5f);
        DrawArena();
        Gfx.SetFog(map.Sky, 0, 0);

        // Darken so the menu reads clearly.
        Gfx.SetCamera(Matrix4x4.Identity, Matrix4x4.CreateOrthographicOffCenter(0, fb.X, 0, fb.Y, -1, 1));
        Gfx.SetDepthTest(false);
        Gfx.SetBlend(true);
        Gfx.Rect(0, 0, fb.X, fb.Y, Vector3.Zero, 0.35f);
        Gfx.SetBlend(false);
        Gfx.SetDepthTest(true);
    }

    /// <summary>Draws the movers of the current map at this frame's pose (called from DrawArena).</summary>
    private static void DrawMovers(Map map)
    {
        if (map.Movers.Count == 0)
            return;
        var tick = _session?.MoverRenderTick ?? Glfw.Time * World.TickRate; // lobby background: free-running
        MoverRender.Draw(Gfx, map, tick);
    }

    private static void DrawSunShadows()
    {
        if (_game is not { } g || !Matrix4x4.Invert(Gfx.View, out var inv))
        {
            WorldShadows.EndWorld();
            SunShadows.EndWorld();
            RoomShade.EndWorld();
            LampShadows.EndWorld();
            UnderSky.Frame(World.Map, Gfx.CameraPosition);
            return;
        }
        using (Perf.Measure(PerfArea.ConstructDraw))
        {
            using (Perf.Measure(PerfArea.CDrawSun))
            {
                SunShadows.Render(Gfx, g.Constructs, Gfx.CameraPosition, -new Vector3(inv.M31, inv.M32, inv.M33), g.TickAlpha, g.IsServer);
                WorldShadows.Render(Gfx, World.Map, TerrainGfx, FoliageGfx, Gfx.CameraPosition, -new Vector3(inv.M31, inv.M32, inv.M33)); // a planet's ground and trees shade the sun too (Source/Render/WorldShadows.cs)
            }
            using (Perf.Measure(PerfArea.CDrawRooms))
            {
                RoomShade.Render(Gfx, g.Constructs, Gfx.CameraPosition, g.TickAlpha, g.IsServer);
                UnderSky.Frame(World.Map, Gfx.CameraPosition); // under dug ground bodies, players, zombies and the air lose the sky's light (Source/Render/UnderSky.cs)
            } // shut rooms in ships lose the sky's light (Source/Render/RoomShade.cs)
            using (Perf.Measure(PerfArea.CDrawLamps))
                LampShadows.Render(Gfx, g.Constructs, g.TickAlpha, g.IsServer, TerrainGfx.PlanetDrawing(World.Map.Planetoid)); // walls keep the frame's lamps' light in (Source/Render/LampShadows.cs)
        }
    }

    private static void DrawArena()
    {
        var map = World.Map;
        BenchPass(0); // (--gl-bench pass timings, Program.GlBench.cs; nothing otherwise)
        var spaceT = _session?.SpaceRenderTime ?? default;
        // Riding a ship in another star system (phase 6, Game/GameSpaceJump.cs): that system's sky, and none of the map.
        var away = _session is { Space: { } awaySpace } ag && ag.SpaceAwayView(spaceT, out var awaySys, out var awayPose, out var awayGalaxy, out var awayBody)
            ? (awaySpace, awaySys, awayPose, awayGalaxy, awayBody) : default;
        ConstructRender.AwayOnly = away.awayBody?.Id ?? 0;
        if (away.awayBody != null)
            SpaceSky.UpdateAway(map, away.awaySpace, away.awaySys, away.awayPose, away.awayGalaxy, away.awayBody, spaceT, Gfx.CameraPosition);
        else
            SpaceSky.Update(map, _session?.Space, spaceT, Gfx.CameraPosition); // a map in a star system: the real sun and moon (Source/Render/Sky/SpaceSky.cs)
        Lighting.Use(Lighting.LitFog(map, StormLight(map), StormFogK(map), Gfx.CameraPosition)); // this map's sun, ambient and sky-coloured fog in every scene shader, under its storm if it has one (no-op if unchanged; Program.Storm.cs)
        (LightGrid.Enabled, LightGrid.DynamicEnabled) = (_settings.Lighting != LightingQuality.Off, _settings.Lighting == LightingQuality.Full);
        DrawSunShadows(); // the ships' and vehicles' shadow map from the key light, before anything it falls on (Source/Render/SunShadows.cs)
        LightGrid.BeginWorld(map, Glfw.Time); // a lit map's baked light grid for this frame's world (Source/Render/LightGrid.cs; unlit maps: off)
        // Buildings (walls, floors, roofs, doors, glass) and the map's own boxes, instanced and culled by cell (BuildingRenderer.cs).
        // Props are drawn as models by the prop renderer, a shaped map's floor as a mesh.
        // (each pass timed for the perf window, CPU and GPU, while it's up: Source/Perf; BenchPass marks --gl-bench's split)
        CloudVolume.Clock = _session is { Space: { } cloudSpace } && cloudSpace.IsFor(map) && spaceT.Ns > 0 ? spaceT.Seconds : Glfw.Time; // (the clouds drift on the space clock: everyone sees the same)
        CloudVolume.Plan(map, CameraFeeds.InPass ? SkyQuality.Low : _settings.SkyQuality, away.awayBody != null); // volumetric cumulus this frame? The sky leaves its flat ones out then (Sky/CloudVolume.cs)
        CloudVolume.Shade(Gfx); // ...and their shadow on everything under them, before the world is drawn (Sky/CloudVolume.Shade.cs)
        AerialFog.Frame(Gfx); // the haze as lit air round the camera, in their shade, for every scene shader's fog (Sky/AerialFog.cs)
        if (away.awayBody != null)
        {
            // (only the sky: the ship itself and its riders are drawn with the constructs and players, the map isn't there)
            SkyRenderer.CollectTimer();
            using (Perf.Pass(PerfArea.Sky, PerfGpuPass.Sky))
                SkyRenderer.Draw(Gfx, map, _settings.SkyQuality, Glfw.Time);
            return;
        }
        using (Perf.Pass(PerfArea.Buildings, PerfGpuPass.Buildings))
        {
            if (!BuildingGfx.Draw(map, Gfx, Glfw.Time))
                for (var i = 0; i < map.Solid.Count; i++)
                    if (map.IsDrawnBox(i)) // (no instancing: the boxes one by one, as before)
                        Gfx.DrawBox(map.Solid[i], map.Colors[i], mode: 1, material: map.Materials[i]);
            BenchPass(1);
            DrawMovers(map); // moving platforms at this frame's pose
        }
        using (Perf.Pass(PerfArea.Terrain, PerfGpuPass.Terrain))
            TerrainGfx.Draw(Gfx, map); // terrain maps only (built once per map)
        BenchPass(2);
        using (Perf.Pass(PerfArea.Props, PerfGpuPass.Props))
            PropGfx.Draw(map, Gfx, Glfw.Time); // props and debris, instanced
        BenchPass(3);
        using (Perf.Pass(PerfArea.Meshes, PerfGpuPass.Meshes))
            MeshGfx.Draw(map, Gfx, Glfw.Time); // Mesh and Model ops: primitives and glTF models, instanced
        BenchPass(4);
        if (!CameraFeeds.InPass) // (a camera's small picture does without both)
        {
            using (Perf.Pass(PerfArea.Foliage, PerfGpuPass.Foliage))
                FoliageGfx.Draw(map, Gfx, _settings.FoliageQuality, Glfw.Time, _game?.Constructs); // after the opaque boxes
            BenchPass(5);
            using (Perf.Pass(PerfArea.Decals, PerfGpuPass.Decals))
                DecalGfx.Draw(map, Gfx, _settings.ImpactDecals, Glfw.Time); // map decals and bullet impacts over the opaque world
        }
        BenchPass(6);
        // The sky's own GPU timer is read back here, between passes: a query poll makes the driver submit what it has, and
        // in a CPU-bound frame the GPU then waits for the CPU, which must not land inside a timed pass (Source/Perf/PerfGpu.cs).
        SkyRenderer.CollectTimer();
        Perf.Gpu?.Begin(PerfGpuPass.Probe); // an empty timed pass: the F9 window's check that waits aren't billed to a pass (reads about 0)
        Perf.Gpu?.Mark(PerfGpuPass.Probe);
        if (!CameraFeeds.InPass)
            WeatherFrame(Glfw.Time, Gfx.CameraPosition); // maps with weather: its time, and the sky's clouds from it (Program.Weather.cs)
        using (Perf.Pass(PerfArea.Sky, PerfGpuPass.Sky))
            SkyRenderer.Draw(Gfx, map, _settings.SkyQuality, Glfw.Time); // last opaque pass: only where nothing was drawn (Source/Render/Sky)
        SnowRenderer.DrawVeil(Gfx); // a cold storm's whiteout over the sky (nothing without one; Source/Render/SnowRenderer.cs)
        RainRenderer.DrawVeil(Gfx); // tropical rain: the storm's grey over the sky, a flash lighting it (nothing without one; Source/Render/RainRenderer.cs)
        BenchPass(7);
    }

    // =====================================================================
    // Input
    // =====================================================================

    private static bool MenusOpen => DimmingMenusOpen || Ui.WeatherMapOpen || Ui.FactionsOpen || Ui.CommandOpen || Ui.SandboxPartsOpen || Ui.SandboxConfigOpen || Ui.ConnectorPanelOpen || Ui.ToolWheelEditorOpen || Ui.SandboxTrackOpen || Ui.SandboxPaintPickerOpen || Ui.SandboxTexturePickerOpen || Ui.SandboxMaterialPickerOpen || Ui.ReplacePickerOpen || Ui.BlueprintSaveOpen || Ui.OrdnanceBenchOpen || Ui.RecipePickerOpen || Ui.CraftingOpen || Ui.DesignerOpen || Ui.LifterOpen || Ui.LinkedOpen || Ui.RoomLightsOpen || Ui.CrewMusterOpen || Ui.ServicesMapOpen || Ui.PlannerOpen || Ui.WeaponDesignerOpen || Ui.ReactorDesignerOpen || Ui.ShellGantryOpen || Ui.ShipDesignerInMatch; // (and the Sandbox parts menu and settings panel, which free the mouse but don't dim the scene)

    /// <summary>The menus that dim the scene behind them (Ui.SceneDim): a Zombies workbench too; the lobby room; the Audio mixer, weapon tweak, perf and prop editor windows.</summary>
    private static bool DimmingMenusOpen => Ui.MenuOpen || Ui.PauseOpen || Ui.BenchRun != null || Ui.InventoryOpen || InLobbyRoom || Ui.AudioMixerOpen || Ui.WeaponTweaksOpen || Ui.PerfWindowOpen || Ui.PropEditorOpen;

    /// <summary>The results / map vote screen is up: the cursor stays free there (CursorPolicy).</summary>
    private static bool ResultsScreen => _session is { Phase: MatchPhase.Ended } && !InLobbyRoom;

    /// <summary>This frame's inputs to the one mouse capture rule (CursorPolicy.cs).</summary>
    private static CursorState CursorNow() => new(_session != null, MenusOpen, ResultsScreen, _window != null && _window.GetAttribute(GlfwWindowAttribute.Focused) != 0);

    private static void SetMouseCaptured(bool captured)
    {
        if (captured && !CursorPolicy.MayCapture(CursorNow()))
            captured = false; // a menu or the results screen is up: keep the cursor free
        _mouseCaptured = captured;
        if (_window == null)
            return; // (headless: the self-test's seam)
        _window.SetInputMode(GlfwInputMode.Cursor, (int)(captured ? GlfwCursorMode.Disabled : GlfwCursorMode.Normal));
        if (captured && Glfw.RawMotionSupported())
            _window.SetInputMode(GlfwInputMode.RawMouseMotion, Glfw.Constants.GLFW_TRUE);
        _skipNextMouseDelta = true;
    }

    private static void OnKey(GlfwWindow window, GlfwKey key, int scancode, GlfwKeyAction action, GlfwModifier mods)
    {
        if (WebTypingKey(key, action, mods))
            return; // (a page has the keyboard: Program.SandboxPointer.cs)
        if (action != GlfwKeyAction.Press)
            return;
        if ((int)key is < 32 or > 96 || !Ui.WantsTextInput) // (what is typed into a text box is never noted)
            CrashLog.NoteKey((int)key, (int)mods); // the last presses, for a crash report (CrashLog.cs)

        // Settings > Controls is waiting for a key: this press is the new binding.
        if (Ui.Rebinding is { } rebind)
        {
            if (key != GlfwKey.Escape && key != GlfwKey.Unknown)
            {
                // Shift held with another key: a Shift chord (Sandbox actions only take one; Keybinds.Assign drops it for the rest).
                var shift = key is not (GlfwKey.LeftShift or GlfwKey.RightShift)
                            && (window.GetKey(GlfwKey.LeftShift) == GlfwKeyAction.Press || window.GetKey(GlfwKey.RightShift) == GlfwKeyAction.Press);
                Keybinds.Assign(_settings.Binds, rebind, Ui.RebindSlot, shift ? Keybinds.Shift(key) : Keybinds.Key(key));
            }
            Ui.Rebinding = null;
            return;
        }

        // Main menu > Loadouts: Esc is the screen's Back (one page back, then out to the menu).
        if ((_session == null || InLobbyRoom) && key == GlfwKey.Escape && Ui.LobbyLoadouts)
        {
            Ui.LoadoutBack();
            return;
        }
        if (_session == null && key == GlfwKey.Escape && Ui.ShipDesignerOpen)
        {
            Ui.ShipDesignerEscape(); // main menu > Ship Designer: Esc drops the pick, then closes (UiShipDesignerInput.cs)
            return;
        }
        if (_session != null && key == GlfwKey.Escape && Ui.ShipDesignerInMatch)
        {
            Ui.ShipDesignerEscape(); // the Ship Designer over the match (a docked ship, a console): Esc drops the pick, then cancels (Program.SandboxDock.cs)
            if (!Ui.ShipDesignerInMatch)
                CloseShipDock();
            return;
        }
        if (_session == null && key == GlfwKey.Escape && Ui.BuildingDesignerOpen)
        {
            Ui.BuildingDesignerEscape(); // main menu > Building Designer: Esc puts down the drag, the tool, the pick, then closes (UiBuildingDesigner.cs)
            return;
        }
        if (_session == null && key == GlfwKey.Escape && Ui.AppearanceOpen)
        {
            Ui.CloseAppearance(); // main menu > Appearance: Esc is its Back (UiAppearance.cs)
            return;
        }

        if (key == GlfwKey.Escape && Ui.InventoryOpen)
        {
            Ui.CloseInventory(); // Esc closes the Zombies parts inventory (back to the fight), not the match (Program.Zombies.cs)
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.DesignerOpen)
        {
            Ui.CloseDesigner(); // Esc closes the Panel Designer's panel (back to the desk)
            if (!MenusOpen)
                SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.WeaponDesignerOpen)
        {
            CloseWeaponDesigner(); // Esc closes the Weapon Designer (Program.SandboxWeaponDesigner.cs)
            return;
        }
        if (key == GlfwKey.Escape && Ui.ReactorDesignerOpen)
        {
            CloseReactorDesigner(); // Esc closes the Reactor Designer (Program.SandboxReactorDesigner.cs)
            return;
        }
        if (key == GlfwKey.Escape && Ui.PlannerOpen)
        {
            ClosePlannerPanel(); // Esc closes the Planner Console's panel (Program.SandboxPlanner.cs)
            return;
        }
        if (key == GlfwKey.Escape && Ui.ServicesMapOpen)
        {
            Ui.CloseServicesMap(); // Esc closes the Engineer's panel's Services map
            if (!MenusOpen)
                SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.CrewMusterOpen)
        {
            Ui.CloseCrewMuster(); // Esc closes the crew console's panel
            if (!MenusOpen)
                SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.RoomLightsOpen)
        {
            Ui.CloseRoomLights(); // Esc closes the helm's room lights list
            if (!MenusOpen)
                SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.LinkedOpen)
        {
            Ui.CloseLinked(); // Esc closes a linked logistics part's panel
            if (!MenusOpen)
                SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && NetDriveOn)
        {
            NetDriveLeave(send: true); // Esc lets go of a driven Service Shell (Program.SandboxNetDrive.cs)
            return;
        }
        if (key == GlfwKey.Escape && Ui.ShellGantryOpen)
        {
            Ui.CloseShellGantry(); // Esc closes a Shell Gantry's panel
            if (!MenusOpen)
                SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.LifterOpen)
        {
            Ui.CloseLifter(); // Esc closes a lifter's panel (back to the arm or crane)
            if (!MenusOpen)
                SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.CraftingOpen)
        {
            Ui.CloseCrafting(); // Esc closes the Crafting Terminal's panel (back to the terminal)
            if (!MenusOpen)
                SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.RecipePickerOpen)
        {
            Ui.CloseRecipePicker(); // Esc closes the recipe picker, nothing set (back to the console, or to the configure panel it came from)
            if (!MenusOpen)
                SetMouseCaptured(true);
            return;
        }
        // The configure tool's key field is waiting for a key (Program.SandboxConfig.cs).
        if (_session != null && Ui.SandboxConfigOpen && SandboxConfigKey(Keybinds.Key(key)))
            return;
        if (key == GlfwKey.Escape && Ui.ToolWheelEditorOpen)
        {
            Ui.CloseToolWheelEditor();
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.ConnectorPanelOpen)
        {
            Ui.CloseConnectorPanel();
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.SandboxConfigOpen)
        {
            Ui.CloseSandboxConfig(); // Esc closes the configure tool's panel (back to building), not the match
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.ReplacePickerOpen)
        {
            Ui.CloseReplacePicker();
            SetMouseCaptured(true);
            _swallowClick = true;
            return;
        }
        if (key == GlfwKey.Escape && Ui.OrdnanceBenchOpen)
        {
            Ui.CloseOrdnanceBench(); // Esc closes the Ordnance Bench (back to the match), not the match
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.SandboxMaterialPickerOpen)
        {
            Ui.CloseSandboxMaterialPicker(); // Esc closes the material painter's list (back to painting)
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.SandboxTexturePickerOpen)
        {
            Ui.CloseSandboxTexturePicker(); // Esc closes the texture paint tool's list (back to painting)
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.SandboxPaintPickerOpen)
        {
            Ui.CloseSandboxPaintPicker(); // Esc closes the paint tool's colour picker (back to painting)
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.SandboxPartsOpen && Ui.ClearSandboxPartsSearch())
            return; // Esc with text in the inventory's search box clears it (back to the category), the next Esc closes
        if (key == GlfwKey.Tab && Ui.SandboxPartsOpen && Ui.WantsTextInput && _settings.HasBind(GameAction.SandboxInventory, Keybinds.Key(GlfwKey.Tab)))
        {
            Ui.CloseSandboxParts(); // (the search box has the keyboard, so the game's keys are off: the inventory key still closes it)
            _sbMenuKeyEaten = true; // (this press closed it: the poll must not read it as a new press and open it again)
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.SandboxPartsOpen)
        {
            Ui.CloseSandboxParts(); // Esc closes the Sandbox parts menu (back to building), not the match (Program.Sandbox.cs)
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.CasinoOpen)
        {
            Ui.CloseCasino(); // Esc leaves a casino table's panel (back to the fight), not the match (Program.ZombiesCasino.cs)
            SetMouseCaptured(true);
            return;
        }
        if (key == GlfwKey.Escape && Ui.TraderOpen)
        {
            Ui.CloseTrader(); // Esc leaves the trader's shelf (back to the fight), not the match (Program.ZombiesTrader.cs)
            SetMouseCaptured(true);
            return;
        }
        if (_session != null && key == GlfwKey.Escape && TypingEsc())
            return; // (Esc leaves a sign or a keypad's typing box: Program.SandboxControls.cs)
        if (_session != null && key == GlfwKey.Escape && !Ui.ChatOpen && SandboxLinkEsc())
            return; // (Esc cancels the link being routed, not the match: Program.SandboxLinks.cs)
        if (_session != null && key == GlfwKey.Escape && !Ui.ChatOpen && (RemoverEsc() || SelectEsc() || BlueprintGhostEsc()))
            return; // (Esc cancels the remover's delete question, not the match: Program.SandboxRemover.cs)
        if (_session != null && key == GlfwKey.Escape && !Ui.ChatOpen && SocketWeldEsc())
            return; // (Esc cancels the socket weld being set up, not the match: Program.SandboxSocketWeld.cs)
        if (_session != null && key == GlfwKey.Escape && !Ui.ChatOpen && NudgeEsc())
            return;
        if (_session != null && key == GlfwKey.Escape && !Ui.ChatOpen && PointWeldEsc())
            return; // (Esc cancels the point weld being set up: Program.SandboxPointWeld.cs)
        if (_session != null && key == GlfwKey.Backspace && !Ui.ChatOpen && SandboxLinkBack())
            return; // (Backspace takes the last node off)
        if (key == GlfwKey.Escape && Ui.ChatOpen)
        {
            Ui.CloseChat(); // Esc leaves the chat line, not the match
            return;
        }

        if (AudioMixerKey(key)) // F8 (rebindable) or Esc: the Audio mixer window (Program.AudioMixer.cs)
            return;
        if (WeatherMapKey(key)) // F11 (rebindable) or Esc: the weather map window (Program.Weather.cs)
            return;
        if (FactionKey(key)) // F2 (rebindable) or Esc: the Faction window (Program.Factions.cs)
            return;
        if (CommandKey(key)) // Home (rebindable) or Esc: the command view (Program.Command.cs)
            return;
        if (PerfKey(key)) // F9 (rebindable) cycles the perf window, overlay, off; Esc closes the window (Program.Perf.cs)
            return;
        if (WeaponTweaksKey(key)) // F7 (rebindable) or Esc: the weapon tweak window (Program.WeaponTweaks.cs)
            return;
        if (DevToolsKey(key)) // F6 / F5 / F10 (rebindable) or Esc: the look-at inspector and prop editor (Program.DevTools.cs)
            return;

        if (_session == null || key != GlfwKey.Escape)
            return; // everything else is polled through the keybinds in UpdateLocalPlayer

        if (_session.Local == null && !_session.IsServer && _session.LocalId == byte.MaxValue)
        {
            EndSession("Cancelled"); // still joining (no welcome yet): Esc gives up. Once in, Esc never leaves by itself.
            return;
        }
        if (_session.Local == null)
            return;
        if (InLobbyRoom)
            return; // the lobby room has its own LEAVE button
        if (Ui.MenuOpen)
        {
            // Same as the loadout screen's Back: one page back, and from the overview it closes.
            if (Ui.LoadoutBack())
                SetMouseCaptured(true);
        }
        else
        {
            Ui.PauseOpen = !Ui.PauseOpen;
            SetMouseCaptured(!Ui.PauseOpen);
        }
    }

    private static void OnScroll(GlfwWindow window, double2 offset)
    {
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1)
            ScrollInput(offset.Y);
    }

    /// <summary>The mouse wheel in a match, the mouse captured (also the self-test's seam: Program.SandboxGuard.cs).</summary>
    private static void ScrollInput(double y)
    {
        var offset = new double2(0, y);
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && SpectateScroll(offset.Y))
            return; // (creative Sandbox's spectate camera: the wheel sets its speed; Program.Spectate.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && BlueprintGhostScroll(offset.Y))
            return; // (a blueprint ghost out: the wheel turns it; Program.SandboxBlueprintGhost.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && TerminalScroll(offset.Y))
            return; // (a Smart Terminal under the crosshair: the wheel picks an item; Program.SandboxTerminal.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && LinkAdjustScroll(offset.Y))
            return; // (the linking tool adjusting a red node with LMB held: the wheel moves it along its normal; Program.SandboxLinks.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && NudgeScroll(offset.Y))
            return;
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && SocketWeldScroll(offset.Y))
            return; // (the welder's socket weld, step 3: the wheel spins the piece; Program.SandboxSocketWeld.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && PointWeldScroll(offset.Y))
            return; // (the welder's point weld, step 3: the wheel spins the piece; Program.SandboxPointWeld.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && SelectScroll(offset.Y))
            return;
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && PhysGunScroll(offset.Y))
            return; // (the physics gun holding something: the wheel pulls it in or pushes it out; Program.PhysicsGun.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && GantryScroll(offset.Y))
            return; // (the Build Gantry's camera: the wheel zooms it; Program.SandboxGantry.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && LeverScroll(offset.Y))
            return; // (aiming at an Analog Lever: the wheel nudges it; Program.SandboxLever.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && TurretScroll(offset.Y))
            return; // (looking through a turret's camera: the wheel steps the gunsight's zoom; Program.TurretCamera.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1 && ThirdPersonScroll(offset.Y))
            return; // (Sandbox third person: the wheel zooms the camera; Program.ThirdPerson.cs)
        if (_session != null && _mouseCaptured && Math.Abs(offset.Y) > 0.1)
            _game.SwitchTo(_game.NextSlot, Glfw.Time); // 2 slots, or up to 4 with the Zombies slot upgrade
    }

    private static void OnMouseButton(GlfwWindow window, GlfwMouseButton button, GlfwButtonAction action, GlfwModifier mods)
    {
        if (action != GlfwButtonAction.Press)
            return;
        CrashLog.NoteClick((int)button, (int)mods); // (CrashLog.cs)

        // A mouse button can be a binding too (ignore the click that opened the capture).
        if (Ui.Rebinding is { } rebind)
        {
            if (Glfw.Time - Ui.RebindStarted > 0.25)
            {
                Keybinds.Assign(_settings.Binds, rebind, Ui.RebindSlot, Keybinds.Mouse(button));
                Ui.Rebinding = null;
            }
            return;
        }

        if (_session != null && Ui.SandboxConfigOpen && Ui.SandboxConfigCapture >= 0 && !Ui.WantsMouse && SandboxConfigKey(Keybinds.Mouse(button)))
            return; // (a mouse button bound to a seat key, clicked away from the panel)

        if (CursorPolicy.ClickCaptures(CursorNow(), _mouseCaptured, Ui.WantsMouse))
        {
            SetMouseCaptured(true);
            _swallowClick = true; // the click that recaptures the mouse shouldn't fire
        }
    }

    private static bool _swallowClick;
    private static bool _crouchToggle, _proneToggle, _holdJumpUntilRelease;
    private static double _stanceKeyAt = -1;
    private static bool _stanceHoldDone, _stanceCrouchedOnPress;
    private const double StanceHoldSeconds = 0.3;

    // ---- Keybind polling: one down/previous state per action ------------------------
    private static readonly bool[] _down = new bool[(int)GameAction.COUNT];
    private static readonly bool[] _slotDown = new bool[Keybinds.Total]; // (each binding's: Keybinds.Resolve works on these, then any binding down puts its action down)
    private static readonly bool[] _slotPrev = new bool[Keybinds.Total];

    /// <summary>Did one of <paramref name="a"/>'s bindings that <paramref name="other"/> doesn't also have go down this frame?</summary>
    private static bool PressedNotOn(GameAction a, GameAction other)
    {
        var binds = _settings.Binds;
        for (var s = 0; s < Keybinds.Slots; s++)
        {
            var i = Keybinds.At(a, s);
            if (_slotDown[i] && !_slotPrev[i] && !Keybinds.Has(binds, other, binds[i]))
                return true;
        }
        return false;
    }
    private static readonly bool[] _prev = new bool[(int)GameAction.COUNT];

    private static bool Down(GameAction a) => _down[(int)a];

    private static bool Pressed(GameAction a) => _down[(int)a] && !_prev[(int)a];

    /// <summary>When the interact key went down at a cart where holding it means something else (-1: not waiting).</summary>
    private static double _interactDownAt = -1;

    private static void PollActions()
    {
        Array.Copy(_down, _prev, _down.Length);
        Array.Copy(_slotDown, _slotPrev, _slotDown.Length);
        var blocked = Ui.WantsTextInput || Ui.Rebinding != null || Ui.ChatOpen || _webTyping; // typing in the chat suspends the game controls
        var binds = _settings.Binds;
        for (var i = 0; i < _slotDown.Length; i++)
            _slotDown[i] = !blocked && binds[i] != Keybinds.Unbound && Keybinds.IsDown(_window, binds[i]);
        Keybinds.Resolve(binds, _session != null && _game is { SandboxOn: true }, _slotDown, _game is { SandboxSeatedHere: true } or { MmuSteering: true }); // (a worn MMU flies like a seat: Q and E roll; per-mode keys; a Shift chord hides its plain key; in a seat the roll keys hide theirs)
        Keybinds.Collapse(_slotDown, _down); // (an action is down while any of its bindings is: pressed with the first, released with the last)
        if (_windowShot)
            WindowShotKeys(_down); // (--window-shot's script: Program.WindowShot.cs)
    }

    private static void UpdateLocalPlayer(double now)
    {
        PollActions();
        ChatKeys(); // Chat (all) / Chat (team) open the HUD chat line (Program.Voice.cs)

        var cursor = _window.CursorPos;
        var delta = new double2(cursor.X - _lastCursor.X, cursor.Y - _lastCursor.Y);
        _lastCursor = cursor;
        if (_skipNextMouseDelta)
        {
            delta = new double2(0, 0);
            _skipNextMouseDelta = false;
        }

        if (_game.TakeMatchReset())
            ResetLocalUiForMatch();

        if (_joinMenuPending && _game.ModeHeard)
        {
            _joinMenuPending = false;
            if (_game is { SkipsLoadout: false, SkipsStartLoadout: false, Local: not { Alive: true } } && !Ui.MenuOpen && !Ui.PauseOpen)
            {
                Ui.OpenMenu(_game);
                SetMouseCaptured(false);
            }
            else if (_game.Module.StartsAtOnce && !MenusOpen)
                SetMouseCaptured(true); // (spawned by the host's START as it joined: already in the world)
        }

        // Match countdown: open the loadout menu while everyone loads in, deploy it at GO.
        if (_game.TakeCountdownStarted() && !Ui.MenuOpen && !Ui.PauseOpen && !_game.SkipsLoadout && !_game.SkipsStartLoadout)
        {
            Ui.OpenMenu(_game);
            SetMouseCaptured(false);
        }
        if (_game.TakePlayStarted() && Ui.MenuOpen && _game.Local is { Alive: true })
        {
            Ui.AutoDeploy(_game, now); // standing in the map already: apply what's picked and go
            if (!Ui.PauseOpen)
                SetMouseCaptured(true);
        }

        // Results screen: free the mouse so players can click a map in the vote; 1/2/3 also vote. The cursor stays
        // free until the next match starts (CursorPolicy refuses every capture meanwhile), then comes back by itself.
        var resultsNow = ResultsScreen;
        if (resultsNow && !_wasResults)
        {
            Ui.MenuOpen = false;
            SetMouseCaptured(false);
        }
        else if (CursorPolicy.RecaptureAfterResults(_wasResults, CursorNow(), _mouseCaptured))
        {
            SetMouseCaptured(true);
            _swallowClick = true;
        }
        _wasResults = resultsNow;
        var votingNow = _game.VoteOpen;
        if (votingNow && !Ui.PauseOpen)
        {
            GlfwKey[] voteKeys = [GlfwKey.Number1, GlfwKey.Number2, GlfwKey.Number3];
            for (var i = 0; i < voteKeys.Length; i++)
            {
                var keyDown = _window.GetKey(voteKeys[i]) == GlfwKeyAction.Press;
                if (keyDown && !_voteKeyDown[i])
                    _game.CastVote(i);
                _voteKeyDown[i] = keyDown;
            }
        }

        // Death screen: the death cam turns to your killer, then the loadout menu opens with a Respawn button.
        // Nobody is respawned automatically (and not over the results screen). A click skips the death cam.
        var deadNow = _game.Local is not { Alive: true };
        if (_game.SkipsStartLoadout && _game.Local is { Alive: false, Deaths: 0 } && !_game.RespawnRequested && !Ui.PauseOpen
            && _game.Phase is not (MatchPhase.Lobby or MatchPhase.Ended))
        {
            // Sandbox, first spawn: no loadout screen (a client learns the mode after joining, so one may already be open).
            Ui.DeploySaved(_game, now);
            SetMouseCaptured(true);
            _deathMenuAt = 0;
        }
        if (deadNow && !_wasDeadUi)
        {
            _deathMenuAt = now + (_game.Local != null ? DeathCam.Duration : 1.2);
            if (_game.SkipsLoadout && _game.Local is not { Deaths: > 0 })
                _deathMenuAt = now; // Gun Game, just joined: no death to show, straight in
            if (_game.Local is { } me && !GravityFrames.Curved) // (a planet: the plain view from above, below)
                _deathCam.Begin(me.RenderEye, _game.LookYaw, _game.LookPitch, now, (o, d, max) => World.Query.Raycast(o, d, max, QueryFilter.All));
        }
        if (!deadNow)
        {
            _deathMenuAt = 0;
            if (_deathCam.Active)
            {
                _deathCam.Stop();
                _game.LastDeath = null;
            }
        }
        _wasDeadUi = deadNow;
        if (_deathMenuAt > now && _deathCam.Running(now) && _mouseCaptured && !_swallowClick && Pressed(GameAction.Fire))
        {
            _deathMenuAt = now;
            _swallowClick = true;
        }
        if (_deathMenuAt > 0 && now >= _deathMenuAt)
        {
            _deathMenuAt = 0;
            if (_game.SkipsLoadout)
            {
                // Gun Game: no loadout screen, the death cam goes straight to a respawn.
            }
            else if (!_joinMenuPending && !Ui.MenuOpen && !Ui.PauseOpen && !_game.RespawnRequested && _game.Phase != MatchPhase.Ended)
            {
                Ui.OpenMenu(_game);
                SetMouseCaptured(false);
            }
        }
        if (_game.SkipsLoadout)
        {
            // Gun Game: never a loadout screen (a client learns the mode after joining, so close one already open),
            // and once the death cam is over you respawn on your own.
            if (Ui.MenuOpen)
            {
                Ui.MenuOpen = false;
                if (!Ui.PauseOpen)
                    SetMouseCaptured(true);
            }
            if (deadNow && _deathMenuAt == 0 && _game.Local != null && !_game.RespawnRequested && _game.Phase != MatchPhase.Ended)
                _game.RequestRespawn();
        }

        // Loadout menu toggle works with the mouse free too (but not over the pause menu).
        if (Pressed(GameAction.Loadout) && !Ui.PauseOpen)
        {
            if (Ui.MenuOpen)
            {
                Ui.MenuOpen = false;
                if (!deadNow)
                    SetMouseCaptured(true);
            }
            else if (_game.SkipsLoadout)
            {
                _game.LoadoutNotice = _game.LoadoutNotice == GunGameLoadoutText ? GunGameLoadoutText + " " : GunGameLoadoutText;
            }
            else if (_game.CanChangeLoadout)
            {
                Ui.OpenMenu(_game);
                SetMouseCaptured(false);
                _deathMenuAt = 0; // opened early over the death cam: don't reopen it later
            }
            else
            {
                // Loadouts only change between lives.
                _game.LoadoutNotice = _game.LoadoutNotice == LoadoutLockedText ? LoadoutLockedText + " " : LoadoutLockedText;
            }
        }
        Ui.ShowScoreboard = _mouseCaptured && Down(GameAction.Scoreboard);
        if (Pressed(GameAction.Ready) && !Ui.PauseOpen)
            _game.ToggleReady();

        SpectateInput(_game); // creative Sandbox: the spectate camera's key and flight (Program.Spectate.cs)
        // Sandbox: the tool wheel takes the mouse while it is held open (Program.SandboxWheel.cs).
        var wheelOpen = SpectateMouse(delta); // (the spectate camera has the mouse: nothing else looks round)
        wheelOpen |= ToolWheelInput(delta);
        if (!SpectateOn) // (the spectate camera has the mouse: no held piece turns, no weld spins, no lever moves)
        {
            wheelOpen |= PhysGunMouse(delta); // Sandbox: F held with the physics gun holding something: the mouse turns it (Program.PhysicsGun.cs)
            wheelOpen |= NudgeMouse(delta); // Sandbox: a Nudge tool drag: the view holds still (Program.SandboxNudge.cs)
            wheelOpen |= SocketWeldMouse(delta); // Sandbox: the welder's socket weld, step 3: mouse X spins the piece (Program.SandboxSocketWeld.cs)
            wheelOpen |= PointWeldMouse(delta); // ...and the point weld's (Program.SandboxPointWeld.cs)
            wheelOpen |= SelectMouse(delta); // ...and the selector's marquee (Program.SandboxSelect.cs)
            wheelOpen |= NetDriveMouse(delta); // Sandbox: a driven Service Shell's view has the mouse (Program.SandboxNetDrive.cs)
            wheelOpen |= GantryMouse(delta); // Sandbox: the Build Gantry's camera has the mouse (Program.SandboxGantry.cs)
            wheelOpen |= LeverMouse(delta); // Sandbox: a hand on an Analog Lever: the mouse moves it (Program.SandboxLever.cs)
        }

        if (_game.MmuSteering && !SpectateOn && Pressed(GameAction.SeatDampeners))
            _game.MmuToggleDampers(); // (a worn MMU's inertia dampeners, on the seat's key: GameSandboxMmu.cs)
        if (_game.SandboxOn && !SpectateOn && !_game.SandboxSeatedHere && !Ui.ChatOpen && Pressed(GameAction.MagBoots))
            _game.MagBootsToggle(); // (magnet boots: GameSandboxMagBoots.cs)
        if (_game.FlashlightOn && (!_game.SandboxOn || _game.SandboxSeatedHere || !(_game.Players.TryGetValue(_game.LocalId, out var flashMe) && flashMe.Alive)))
            _game.FlashlightToggle(); // (off, and told to the server, when you sit, die or leave Sandbox: others would still see the beam; a Cap Lamp put away just stops lighting, Program.Lighting.cs and the snapshot gate it)
        if (_game.SandboxOn && !SpectateOn && !_game.SandboxSeatedHere && !Ui.ChatOpen && Pressed(GameAction.Flashlight))
            _game.FlashlightToggle(); // (the character's flashlight: GameSandboxFlashlight.cs)
        var tpOrbit = ThirdPersonInput(); // Sandbox third person: the toggle, and whether the mouse orbits the seat camera (Program.ThirdPerson.cs)

        // Mouse look is applied every frame (never waits for a tick or the network). Not while typing in the chat (or with the tool wheel open).
        if (_mouseCaptured && !Ui.ChatOpen && !wheelOpen && tpOrbit)
            ThirdPersonOrbit(delta);
        else if (_mouseCaptured && !Ui.ChatOpen && !wheelOpen)
        {
            // Lower sensitivity while zoomed so aiming feels the same at any FOV.
            var zoom = float.Lerp(1f, _game.Active.Def.AdsZoom, _game.AimT) * TurretZoomNow(); // (and a turret camera's gunsight zoom: Program.TurretCamera.cs)
            var sens = BaseSensitivity * _settings.Sensitivity / zoom * _game.TacticalLookMult; // a stun slows turning (GameTactical.cs)
            var dy = (float)delta.Y * (_settings.InvertY ? -1 : 1);
            if (_game.MmuLookSync())
            {
                // A worn MMU: the mouse turns and pitches the spacewalker about their own axes, the roll keys roll them (GameSandboxMmu.cs).
                var roll = (Down(GameAction.SeatRollRight) ? 1f : 0f) - (Down(GameAction.SeatRollLeft) ? 1f : 0f);
                _game.MmuTurn((float)delta.X * sens, -dy * sens, roll * Game.MmuRollRate * (float)FrameDt);
            }
            else
            {
                _game.LookYaw = World.WrapAngle(_game.LookYaw + (float)delta.X * sens);
                _game.LookPitch = Math.Clamp(_game.LookPitch - dy * sens, -1.55f, 1.55f);
            }
        }

        if (_game.Local is { Alive: false })
            _crouchToggle = _proneToggle = false; // respawn standing

        if (OpeningInput(now))
            return; // the survival opening: lying there, only the skip key (Program.Opening.cs)
        ThirdPersonAim(); // Sandbox third person: shots and tools aim from the crosshair (Program.ThirdPerson.cs)
        ZombiesInput(now, _mouseCaptured && Pressed(GameAction.Interact)); // Zombies: the interact key's hold, workbenches (Program.Zombies.cs)
        SandboxMenuInput(); // Sandbox: the inventory key opens and closes the debug parts menu (Program.Sandbox.cs)
        var sandbox = SandboxInputGuarded(now); // Sandbox: tools, parts, seats and doors take these keys (Program.Sandbox.cs)
        var buttons = Buttons.None;
        if (_mouseCaptured && !SpectateOn && !_nsdOn) // (the spectate camera out, or driving a Service Shell: the body does nothing, Program.Spectate.cs, Program.SandboxNetDrive.cs)
        {
            // One-shot actions
            if (Pressed(GameAction.CrouchToggle))
            {
                _crouchToggle = !_crouchToggle;
                _proneToggle = false;
            }
            if (Pressed(GameAction.Prone))
            {
                _proneToggle = !_proneToggle;
                _crouchToggle = false;
            }

            // Crouch/prone key (Ctrl by default): tap = crouch / stand, hold = go prone (or get up from prone).
            // Standing players crouch the moment the key goes down, so a tap feels instant.
            if (Pressed(GameAction.CrouchHold))
            {
                _stanceKeyAt = now;
                _stanceHoldDone = false;
                _stanceCrouchedOnPress = !_crouchToggle && !_proneToggle;
                if (_stanceCrouchedOnPress)
                    _crouchToggle = true;
            }
            if (_stanceKeyAt >= 0 && Down(GameAction.CrouchHold) && !_stanceHoldDone && now - _stanceKeyAt >= StanceHoldSeconds)
            {
                _stanceHoldDone = true;
                var wasProne = _proneToggle && !_stanceCrouchedOnPress;
                _proneToggle = !wasProne;
                _crouchToggle = false;
            }
            if (_stanceKeyAt >= 0 && !Down(GameAction.CrouchHold))
            {
                if (!_stanceHoldDone && !_stanceCrouchedOnPress)
                {
                    if (_proneToggle)
                    {
                        _proneToggle = false; // tap while prone: up to a crouch
                        _crouchToggle = true;
                    }
                    else
                    {
                        _crouchToggle = !_crouchToggle; // tap while crouched: stand
                    }
                }
                _stanceKeyAt = -1;
            }
            if (Pressed(GameAction.Jump) && (_crouchToggle || _proneToggle))
            {
                _crouchToggle = _proneToggle = false; // Jump stands you up first
                _holdJumpUntilRelease = true;
            }
            if (Pressed(GameAction.Reload) && !SandboxHoldsTrigger && !SpiderCutFire && !_game.HarpoonCut()) // (a Spider's cutter: no gun to reload)
                _game.StartReload(now); // (Sandbox with a tool out: R turns the part instead; with a harpoon's line out: R cuts it)
            if (Pressed(GameAction.PrimaryWeapon))
                _game.SwitchTo(0, now);
            if (Pressed(GameAction.SecondaryWeapon))
                _game.SwitchTo(1, now);
            if (Pressed(GameAction.SwapWeapon))
                _game.SwitchTo(_game.NextSlot, now);
            if (Pressed(GameAction.Weapon3) && !sandbox)
                _game.SwitchTo(2, now); // Zombies slot upgrade (refused while you have 2 slots)
            if (Pressed(GameAction.Weapon4) && !sandbox)
                _game.SwitchTo(3, now);
            if (Pressed(GameAction.Interact) && !sandbox)
            {
                if (_game.InteractCanHold)
                    _interactDownAt = now; // at a parked or manned cart: tap = man it / step off, hold = push it
                else
                    _game.Interact(now); // push cart and slot station (GameZombies.cs); nothing in normal matches
            }
            if (_interactDownAt >= 0 && (!Down(GameAction.Interact) || now - _interactDownAt >= Game.CartHoldSeconds))
            {
                _game.Interact(now, hold: Down(GameAction.Interact));
                _interactDownAt = -1;
            }
            if (Pressed(GameAction.Grenade) && !_zGrenadeKeyTaken) // (Zombies: not at a slot machine or the box's offer, Program.Zombies.cs)
                _game.GrenadePress(now); // a throw; a built grenade may cook first or set off its remote ones (GameGrenades.cs)
            _game.GrenadeCookTick(Down(GameAction.Grenade), now); // a cooking grenade goes when the key comes up
            if (Pressed(GameAction.Equipment))
                _game.TryThrow(equipment: true, now);
            MeleeInput(_game, now); // (creative Sandbox: the key is noclip's when the two share it, Program.Noclip.cs)
            for (var i = 0; i < 3; i++)
                if (Pressed(GameAction.Streak1 + i))
                    _game.StreakKey(i, now); // kill streaks (cheapest first)

            // Held actions
            if (Down(GameAction.MoveForward)) buttons |= Buttons.Forward;
            if (Down(GameAction.MoveBack)) buttons |= Buttons.Back;
            if (Down(GameAction.MoveLeft)) buttons |= Buttons.Left;
            if (Down(GameAction.MoveRight)) buttons |= Buttons.Right;

            if (_holdJumpUntilRelease && !Down(GameAction.Jump))
                _holdJumpUntilRelease = false;
            if (Down(GameAction.Jump) && !_holdJumpUntilRelease) buttons |= Buttons.Jump;

            var moving = (buttons & (Buttons.Forward | Buttons.Back | Buttons.Left | Buttons.Right)) != 0;
            if (Down(GameAction.Sprint) && !_game.Aiming)
            {
                buttons |= Buttons.Sprint;
                if (moving)
                    _crouchToggle = _proneToggle = false; // sprinting stands you up
            }

            if (_proneToggle)
                buttons |= Buttons.Prone;
            else if (_crouchToggle)
                buttons |= Buttons.Crouch;
        }
        buttons = NoclipButtons(_game, buttons); // (flying: Crouch is held for down, Program.Noclip.cs)
        if (_game.SandboxSeatedHere)
        {
            _crouchToggle = _proneToggle = false; // (in a seat the keys are the seat's: Crouch is the seat's down key, held only; SandboxPlayer keeps the body standing)
            buttons &= ~(Buttons.Crouch | Buttons.Prone);
            if (_mouseCaptured && (Down(GameAction.CrouchHold) || Down(GameAction.CrouchToggle) || Down(GameAction.Prone)))
                buttons |= Buttons.Crouch;
        }
        buttons = NetDriveButtons(buttons); // (driving a Service Shell: the body stays at the panel, Program.SandboxNetDrive.cs)
        buttons = GantryButtons(buttons); // (the Build Gantry's camera: the body stays parked, Program.SandboxGantry.cs)
        buttons = SpectateButtons(buttons); // (...and the spectate camera's, Program.Spectate.cs)
        _game.HeldButtons = buttons;
        _game.AimHeld = (_mouseCaptured && Down(GameAction.Aim) && !SandboxHoldsTrigger && !SpiderCutFire && !SpectateOn && !_nsdOn) ; // (nor a Spider's cutter) // (Sandbox: aim takes parts off with a tool out)

        // Trigger: semi-auto weapons need the press edge, autos use the held state.
        var down = _mouseCaptured && Down(GameAction.Fire) && (!SandboxHoldsTrigger || SpiderCutFire) && !SpectateOn && !_nsdOn; // (Sandbox: fire fits parts with a tool out; drivers don't shoot; a Spider's cutter cuts)
        if (_swallowClick)
        {
            if (!down)
                _swallowClick = false;
            down = false;
        }
        var pressed = down && Pressed(GameAction.Fire);
        _game.UpdateTrigger(now, down, pressed);
    }

    // =====================================================================
    // Display (windowed / borderless / fullscreen)
    // =====================================================================

    private static int2 _windowedPos = new(100, 100);

    private static void ApplyDisplay()
    {
        _settings.DisplayDirty = false;
        var monitor = Glfw.PrimaryMonitor;
        if (monitor.IsNull())
            return;
        var desktop = monitor.VideoMode;
        var monitorPos = monitor.Position;

        switch (_settings.Display)
        {
            case DisplayMode.Fullscreen:
            {
                var rate = 0;
                foreach (var m in monitor.VideoModes)
                    if (m.Width == _settings.Width && m.Height == _settings.Height)
                        rate = Math.Max(rate, m.RefreshRate);
                if (rate == 0)
                {
                    // Not a mode this monitor has: use the desktop resolution instead.
                    _settings.Width = desktop.Width;
                    _settings.Height = desktop.Height;
                    rate = desktop.RefreshRate;
                }
                _window.SetFullscreen(monitor, new int2(_settings.Width, _settings.Height), rate);
                break;
            }
            case DisplayMode.Borderless:
                if (_window.IsFullscreen)
                    _window.SetWindowed(monitorPos, new int2(desktop.Width, desktop.Height));
                _window.SetAttribute(GlfwWindowAttribute.Decorated, Glfw.Constants.GLFW_FALSE);
                _window.SetWindowed(monitorPos, new int2(desktop.Width, desktop.Height));
                break;
            default:
            {
                _window.SetAttribute(GlfwWindowAttribute.Decorated, Glfw.Constants.GLFW_TRUE);
                var w = Math.Min(_settings.Width, desktop.Width);
                var h = Math.Min(_settings.Height, desktop.Height);
                // Centre on the monitor the first time; afterwards keep where the player put it.
                var pos = _windowedPos;
                if (pos.X < monitorPos.X || pos.Y < monitorPos.Y || pos.X + w > monitorPos.X + desktop.Width)
                    pos = new int2(monitorPos.X + (desktop.Width - w) / 2, monitorPos.Y + Math.Max(40, (desktop.Height - h) / 2));
                _window.SetWindowed(pos, new int2(w, h));
                break;
            }
        }
        Glfw.SwapInterval(_settings.VSync ? 1 : 0); // some drivers reset this on a mode change
        Ui.NoteMonitor(_window, monitor); // Text size Auto follows this monitor's scaling (UiTextSize.cs)
        _skipNextMouseDelta = true;
        Console.WriteLine($"Display: {_settings.Display} {_window.FramebufferSize.X}x{_window.FramebufferSize.Y}");
    }

    // =====================================================================
    // Rendering
    // =====================================================================


    /// <summary>
    /// A camera this far from the map's middle (m) draws boxes relative to a render origin. It was 4096 m (float rounding
    /// there about 0.5 mm), but a ship over Crumb (600 m radius, 2.4 km out) flickered all over (Karl, 2026-11-16): each
    /// part's world matrix rounds on its own, and the view-projection cancels two numbers of kilometres, so parts shook
    /// about a millimetre against each other and the camera, and the 2-5 mm offsets that keep faces apart z-fought.
    /// </summary>
    public const float FarFromMiddle = 256f;

    /// <summary>
    /// The render origin for this frame (Renderer.SetCameraAt; docs/space/SPACE.md, "Far from the middle"): none near the
    /// map's middle; far out, the seat's construct when the local player sits in one (so the ship and the camera on it
    /// agree to the bit: a ship 150 km up in space was shaking), else the eye.
    /// </summary>
    private static void RenderOrigin(Player? local, bool thirdPerson, Vector3 eye, Vector3 shake, out Vector3 origin, out Vector3 eyeFromOrigin)
    {
        origin = Vector3.Zero;
        eyeFromOrigin = eye;
        if (eye.LengthSquared() < FarFromMiddle * FarFromMiddle)
            return;
        if (!thirdPerson && local != null && _game.LocalSeatAnchor(out var o, out var e))
        {
            origin = o;
            eyeFromOrigin = e + shake;
            return;
        }
        if (!thirdPerson && local != null && _game.LocalRideAnchor(eye, out o, out e))
        {
            origin = o; // (standing in a ship: its drawn position, as for a seat, so the walls don't shimmer against the eye)
            eyeFromOrigin = e;
            return;
        }
        origin = eye;
        eyeFromOrigin = Vector3.Zero;
    }

    private static float CurrentFov() => BaseFov / float.Lerp(1f, _game.Active.Def.AdsZoom, _game.AimT);

    private static void Render(double now)
    {
        var fb = _window.FramebufferSize;
        if (fb.X <= 0 || fb.Y <= 0)
            return;
        float w = fb.X, h = fb.Y;

        MediaDirector.Frame(_session, AudioSystem, now); // screens and music players near this player (Source/Media)
        DrawCameraFeed(now); // a watched camera's picture, only if a screen near this player asked for one (Program.CameraFeeds.cs)
        Gfx.BeginScene(fb.X, fb.Y); // (reversed depth: the world into a float depth buffer; Present copies it out before the UI)
        Gfx.BeginFrame(fb.X, fb.Y, World.Map.Sky);

        // ---- Camera ---------------------------------------------------------
        var local = _game.Local;
        Vector3 eye, fwd;
        if (local != null)
        {
            if (local.Alive != _camUpAlive || !ReferenceEquals(World.Map, _camUpMap))
            {
                _camUp = Vector3.Zero; // a spawn or a new map: the camera takes the local up at once, no roll from the old spot
                _camUpAlive = local.Alive;
                _camUpMap = World.Map;
            }
            eye = local.Alive ? _game.MannedEye ?? local.RenderEye : GravityFrames.Above(local.RenderPosition, 4f); // (manning a cart: behind its gun)
            fwd = _game.LookDir(_game.LookYaw, local.Alive ? _game.LookPitch : -1.2f);
            if (!local.Alive && ZombiesSpectateCamera(out var spEye, out var spFwd))
            {
                eye = spEye; // Zombies, bled out: watching a living teammate (Program.Zombies.cs)
                fwd = spFwd;
            }
            else if (!local.Alive && _deathCam.Active)
            {
                _deathCam.Track(_game, now, (float)FrameDt); // eases round to face your killer (DeathCam.cs)
                eye = _deathCam.Eye;
                fwd = _deathCam.Forward;
            }
        }
        else
        {
            var a = (float)now * 0.15f;
            eye = new Vector3(MathF.Sin(a) * 26f, 14f, MathF.Cos(a) * 26f);
            fwd = Vector3.Normalize(-eye + new Vector3(0, 1, 0));
        }
        var tp = local != null && !_nsdOn && (SpectateCamera(local, ref eye, ref fwd) || GantryCamera(ref eye, ref fwd) || ThirdPersonCamera(local, ref eye, ref fwd)); // Sandbox: the Build Gantry's camera (Program.SandboxGantry.cs), third person (Program.ThirdPerson.cs)
        _game.Audio.SetListener(eye, fwd);
        var shake = Vector3.Zero;
        if (_game.Shake > 0.01f)
        {
            // Explosion shake: jitter the camera a few centimetres.
            var t = (float)now * 40f;
            shake = new Vector3(MathF.Sin(t * 1.3f), MathF.Sin(t * 1.7f + 1), MathF.Sin(t * 1.1f + 2)) * 0.08f * _game.Shake;
            eye += shake;
        }
        if (!tp && local is { Alive: true, RenderSeat: SeatKind.None }) // (seated in a construct: no bob, the camera rides with the seat)
        {
            // Head bob (Source/Render/HeadBob.cs): moves only the rendered eye; aim and bullets keep the unbobbed eye.
            _headBob.Update(new HeadBobInput
            {
                Dt = (float)FrameDt, Velocity = GravityFrames.ToLocal(local.RenderPosition, local.RenderVelocity), Grounded = local.RenderGrounded, Mantling = local.RenderMantling, Stance = local.RenderStance,
                Aim = _game.AimT, Strength = _settings.HeadBob / 100f, GaitPhase = LegAnimator.GaitPhase(local.Id, Glfw.Time), // last frame's first-person legs, if drawn
            });
            if (!local.RenderRide) // (the bob is along the world's axes; standing in a construct the camera is exactly its frame)
                eye = GravityFrames.Curved ? _headBob.Apply(eye, _game.LookFrame, _game.LookYaw) : _headBob.Apply(eye, _game.LookYaw);
            eye -= GravityFrames.UpAt(eye) * _game.KnockDrop; // stumbling from a blast push (Knockback.cs)
        }
        else
            _headBob.Reset();

        var fov = tp ? BaseFov : local is { Alive: true } ? CurrentFov() : BaseFov * (_deathCam.Active ? _deathCam.FovMul : 1f);
        var camUp = GravityFrames.SmoothUp(ref _camUp, eye, (float)FrameDt); // straight up, or on a planet away from its centre (the horizon rolls with the ground; eased across a gravity zone's edge)
        camUp = _game.RideCamUp(camUp, (float)FrameDt); // standing in a construct: its up (contraption space, GameSandboxRide.cs)
        camUp = SpiderCameraUp(local, camUp, fwd, (float)FrameDt); // a Spider on a wall or a ceiling: its view rolls with it, or keeps the horizon level (Program.SpiderCamera.cs)
        if (local is { Alive: true } && !tp)
        {
            // Recoil shake and view punch move only the rendered camera, never the aim.
            var rk = _game.RecoilCamera;
            var kk = _game.KnockCamera; // a blast push's view kick (Knockback.cs)
            fwd = _game.LookDir(_game.LookYaw + rk.Yaw + kk.Yaw, Math.Clamp(_game.LookPitch + rk.Pitch + kk.Pitch, -1.56f, 1.56f));
            camUp = Vector3.Transform(camUp, Quaternion.CreateFromAxisAngle(fwd, -(rk.Roll + kk.Roll + _headBob.Roll)));
            fov *= 1f + rk.Fov;
            if (_game.MmuCamera(out var mmuFwd, out var mmuUp))
            {
                fwd = mmuFwd; // (a worn MMU: the camera is the spacewalker's attitude, rolled and all: GameSandboxMmu.cs)
                camUp = mmuUp;
            }
        }
        var pilotView = false;
        _turretView = false;
        if (!tp)
        {
            pilotView = NetDriveCamera(ref eye, ref fwd, ref camUp); // (driving a Service Shell: its view in the ducts, Program.SandboxNetDrive.cs)
            if (!pilotView)
                pilotView = PilotCamera(ref eye, ref fwd, ref camUp); // (at a console with a drone on the link: the drone's view, Program.CameraFeeds.cs)
            if (!pilotView)
                pilotView = TurretCamera(ref eye, ref fov); // (at a gunner's station that works a turret: the turret's camera, Program.TurretCamera.cs)
            _game.Audio.SetListener(eye, fwd);
        }
        var openingView = local != null && OpeningCamera(local, now, ref eye, ref fwd, ref camUp); // (the survival opening: waking aboard or at the start; Program.Opening.cs)
        if (openingView)
            _game.Audio.SetListener(eye, fwd);
        // Third person: nothing comes nearer the camera than its sphere (ThirdPerson.CameraRadius), so the near plane can stand
        // back, which spreads the depth buffer's precision further out (z-fighting between faces 2 mm apart on a ship seen
        // from 40 m and more). The near plane's corners stay inside the sphere at wide views.
        var near = tp ? ThirdPerson.CameraRadius * 0.48f : 0.05f;
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, w / h, near, World.Map.FarPlane);
        RenderOrigin(local, tp || pilotView || openingView, eye, shake, out var origin, out var eyeFromOrigin);
        var viewFromOrigin = Matrix4x4.CreateLookAt(eyeFromOrigin, eyeFromOrigin + fwd, camUp);
        Gfx.SetCameraAt(origin, viewFromOrigin, proj);
        var view = Gfx.View; // (the world's view, for everything that isn't the box renderer)
        _worldEye = eye; // the first-person gun samples the baked light here (LightGrid.BeginViewModel)
        Gfx.SetFog(World.Map.Sky, World.Map.FogStart, World.Map.FogEnd);
        StormFrame(now, eye); // a cold storm: its whiteout fog, wind and frost (nothing without one; Program.Storm.cs)
        UpdateNameTags(now, eye, fwd, view, proj); // HUD world labels and name tags (Program.NameTags.cs)
        DevToolsFrame(eye, fwd, view * proj); // the look-at inspector's ray, while it's open (Program.DevTools.cs)

        // ---- Arena ----------------------------------------------------------
        SightLens.MarkWorldStart(); // the lens pass logs the world pass's cost next to its own
        ScenePresentation.BeginFrame(MeshGfx);
        using (Perf.Measure(PerfArea.Ragdolls))
            UpdateRagdolls(now); // new bodies for the newly dead, their 60 Hz steps (Program.Ragdolls.cs); drawn with the props' debris
        ConstructLifters.DrawTick = _game.MoverRenderTick; // (a Loader Arm's move is posed on the mover clock: ConstructLifters.AgeAt)
        AddFrameLights(now, eye, fwd, tp); // muzzle flash and blasts light a lit map this frame (Program.Lighting.cs)
        ApplyVideoLevels();
        CloudVolume.MainFrame = true; // (this frame applies the volumetric clouds after the opaque world)
        DrawArena();
        DrawRagdollsFallback();

        // ---- Players --------------------------------------------------------
        var pass = Perf.Pass(PerfArea.Bodies, PerfGpuPass.Bodies); // the perf window's passes (Source/Perf)
        Gfx.BeginBatch(); // (every person's opaque boxes in a few instanced draws, not a GL draw each: the same pixels, Renderer.BeginBatch)
        LegAnimator.Viewer = eye; // foot IK rays only for players near the camera (Source/Render/LegAnimator.cs)
        LegAnimator.MoverTick = _game.MoverRenderTick;
        ToolRender.Hands = _game.SandboxOn ? _game.SandboxHands : null; // Sandbox: tools in everyone's hands instead of guns (Source/Render/ToolRender.cs)
        foreach (var p in _game.Players.Values)
        {
            if (p.Id == _game.LocalId && p.Alive && !tp && !pilotView) // (third person, or looking through a drone: your whole body is drawn like anyone's)
            {
                if (ScenePresentation.Enabled && ScenePresentation.FirstPersonLegs && !_wsNoHands) // (--no-hands: a picture from the flying camera shows the scene, not your legs)
                    ScenePresentation.DrawLocalLegs(Gfx, p, Glfw.Time); // your own legs, seen when looking down
                continue;
            }
            AllocProfile.Mark("people: player bodies"); // (the benchmark's --trace-frame)
            DrawPlayer(p);
        }
        DrawShellBodies();
        AllocProfile.Stop();
        Gfx.EndBatch();

        pass.Dispose();

        // ---- Grenades in flight and recon sensors ------------------------------------
        pass = Perf.Pass(PerfArea.Entities, PerfGpuPass.Entities);
        foreach (var pr in _game.Projectiles.Values)
        {
            var c = Throwables.Get(pr.Kind).Color;
            var spin = pr.Stuck ? Matrix4x4.Identity : Matrix4x4.CreateRotationY((float)(now - pr.Born) * 9f) * Matrix4x4.CreateRotationX((float)(now - pr.Born) * 7f);
            if (pr.Grenade is { View.BuiltMesh: { } mesh } g)
            {
                // A built grenade: its own model from its parts (bomblets and aftershocks smaller), centred on the hand point.
                var scale = pr.Gen == 1 ? 0.9f : 1.8f;
                DrawGun(g.View, Matrix4x4.CreateTranslation(-mesh.Grip) * Matrix4x4.CreateScale(scale) * spin * Matrix4x4.CreateTranslation(pr.Pos), false);
                continue;
            }
            Gfx.Draw(Matrix4x4.CreateScale(0.16f, 0.2f, 0.16f) * spin * Matrix4x4.CreateTranslation(pr.Pos), c);
        }
        foreach (var s in _game.Sensors)
        {
            var blink = ((int)((now - s.Born) * 2) % 2) == 0;
            Gfx.Draw(Matrix4x4.CreateScale(0.18f, 0.12f, 0.18f) * Matrix4x4.CreateTranslation(s.Pos), Throwables.Get(ThrowableKind.Recon).Color * (blink ? 1.4f : 0.6f), 1f, mode: blink ? 2 : 0);
            Gfx.Draw(Matrix4x4.CreateScale(0.03f, 0.5f, 0.03f) * Matrix4x4.CreateTranslation(s.Pos + new Vector3(0, 0.3f, 0)), new Vector3(0.2f, 0.2f, 0.2f)); // antenna
        }

        StreakRender.Draw(Gfx, _game, now); // turrets, drones, strikes (StreakRender.cs)
        LauncherRender.Draw(Gfx, _game, now); // rockets, launcher grenades, sticky charges (LauncherRender.cs)
        TacticalRender.Draw(Gfx, _game, now); // tactical devices (TacticalRender.cs)
        DrawZombiesWorld(now); // push carts and the slot station (Program.Workbench.cs); nothing in normal matches
        DrawZombiesMode(now); // the Zombies mode: zombies, doors, windows, buyables (Program.Zombies.cs); nothing on other maps
        DrawLogic(now); // map logic: doors, lamps, buttons, levers, plates (Program.Logic.cs); nothing on maps without a "logic" section
        pass.Dispose();
        pass = Perf.Pass(PerfArea.ConstructDraw, PerfGpuPass.Constructs); // (the next two draw nothing in Sandbox)
        DrawSandbox(now); // Sandbox: the constructs (Program.Sandbox.cs); nothing in other modes
        DrawBoreScars(now); // the holes bores left in constructs (Program.SandboxBores.cs); nothing until a bore
        DrawSpiderCuts(now); // Spiders' cuts: kerfs, booms, cut holes' frames, plugs (Program.SandboxSpiderCut.cs); nothing until a cut
        DrawGlassCracks(now); // the cracks rounds left in design windows (Program.SandboxCracks.cs); nothing until one
        DrawAmmoFx(now); // special ammo flashes, in any mode (Program.Zombies.cs)
        DrawPveEnemies(now, eye, fwd); // co-op enemy soldiers, with level of detail (Program.Pve.cs); nothing outside Co-op
        _worldView = view;
        _worldFov = fov; // (for your tracers: Program.Muzzle.cs)

        pass.Dispose();
        pass = Perf.Pass(PerfArea.PostFx, PerfGpuPass.Occlusion);
        PostFx.ApplyAo(Gfx, fb.X, fb.Y, Gfx.Proj); // (the projection as the GPU took it: reversed depth reads back by it; High: over the opaque world, under the effects)
        PostFx.ApplyContact(Gfx, fb.X, fb.Y, Gfx.Proj); // (the shadows under bodies near the ground: PostFx.Contact.cs)
        HitMarks.Draw(Gfx, _game, fb.X, fb.Y, now); // (where rounds and blasts struck constructs, read off the depth: Render/HitMarks.cs); nothing until a hit
        CloudVolume.Apply(Gfx, fb.X, fb.Y); // (volumetric cumulus over the opaque world, under the near fog: Sky/CloudVolume.cs)
        CloudVolume.MainFrame = false;
        VolumeFog.Apply(Gfx, fb.X, fb.Y, now); // (a planet's lit fog over the opaque world, under the blended effects: Fx/VolumeFog.cs)
        pass.Dispose();

        // ---- Tracers --------------------------------------------------------
        pass = Perf.Pass(PerfArea.Effects, PerfGpuPass.Effects);
        Gfx.SetBlend(true);
        Renderer.BlendGlowing(); // (tracers glow: the bloom picks them up, PostFx.cs)
        Gfx.BeginBatch(blended: true); // (one draw however many rounds are in the air)
        Span<Vector4> tracerView = stackalloc Vector4[6];
        TerrainRenderer.FrustumPlanes(Gfx.ViewProj, tracerView);
        foreach (ref readonly var tr in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_game.Tracers))
        {
            var age = (float)(now - tr.Born);
            var t = tr;
            if (t.Carry != Vector3.Zero)
            {
                // A moving gun's round leaves its muzzle as the gun moves on (a ship in orbit: left where it was fired, its streak
                // reached the ship behind on the same orbit and looked like that ship firing).
                t.From += t.Carry * age;
                if (t.CarryEnd)
                    t.To += t.Carry * age;
            }
            var pad = new Vector3(t.Bow + 1f);
            if (!TerrainRenderer.Visible(tracerView, Vector3.Min(t.From, t.To) - pad, Vector3.Max(t.From, t.To) + pad))
                continue;
            var alpha = Math.Clamp(1f - age / 0.25f, 0f, 1f);
            var d = t.To - t.From;
            var len = d.Length();
            if (len < 0.01f)
                continue;
            d /= len;
            if (t.Speed > 0)
            {
                // A slow round (Game.TracerSpeed): a fat slug with a short streak behind it travels out to where it hit,
                // then fades like any tracer.
                var flown = age * t.Speed;
                var head = t.From + d * MathF.Min(len, flown);
                if (t.Bow > 0)
                {
                    var along = MathF.Min(1f, flown / len);
                    head += GravityFrames.UpAt(head) * (4f * t.Bow * along * (1f - along)); // (a round on an arc: PowderCharge.Bow)
                }
                var streak = MathF.Min(MathF.Min(len, flown), MathF.Max(0.6f, t.Speed * 0.012f));
                var slugAlpha = flown < len ? 1f : Math.Clamp(1f - (age - len / t.Speed) / 0.25f, 0f, 1f);
                if (slugAlpha <= 0f || streak < 0.01f)
                    continue;
                var sy = MathF.Atan2(d.X, -d.Z);
                var sp = MathF.Asin(Math.Clamp(d.Y, -1f, 1f));
                Gfx.Draw(Matrix4x4.CreateScale(t.Width * 1.6f, t.Width * 1.6f, streak) * Matrix4x4.CreateRotationX(sp) * Matrix4x4.CreateRotationY(-sy)
                         * Matrix4x4.CreateTranslation(head - d * (streak * 0.5f)), t.Color, slugAlpha, mode: 2);
                if (flown >= len)
                    Gfx.Draw(Matrix4x4.CreateScale(0.1f * (1 + (age - len / t.Speed) * 4)) * Matrix4x4.CreateTranslation(t.To), new Vector3(1f, 0.9f, 0.6f), slugAlpha, mode: 2);
                continue;
            }
            var yaw = MathF.Atan2(d.X, -d.Z);
            var pitch = MathF.Asin(Math.Clamp(d.Y, -1f, 1f));
            var model =
                Matrix4x4.CreateScale(t.Width, t.Width, len)
                * Matrix4x4.CreateRotationX(pitch)
                * Matrix4x4.CreateRotationY(-yaw)
                * Matrix4x4.CreateTranslation((t.From + t.To) * 0.5f);
            Gfx.Draw(model, t.Color, alpha, mode: 2);
            Gfx.Draw(Matrix4x4.CreateScale(0.1f * (1 + age * 4)) * Matrix4x4.CreateTranslation(t.To), new Vector3(1f, 0.9f, 0.6f), alpha, mode: 2);
        }
        DrawBoreGlow(now); // (the bores' hot rims, cooling: Program.SandboxBores.cs)
        DrawSpiderCutGlow(now); // (a Spider's laser: its hot kerf and beam, Program.SandboxSpiderCut.cs)
        Gfx.EndBatch();
        Renderer.BlendDefault();

        // ---- Explosions, smoke, recon reveal ---------------------------------------
        Gfx.SetDepthWrite(false);
        DrawShieldShimmer(now); // Last Stand shields on other players (Program.Health.cs)
        TacticalRender.DrawGlow(Gfx, _game, now); // cover walls, flash and stun bursts, device lights (TacticalRender.cs)
        LauncherRender.DrawGlow(Gfx, _game, now); // rocket flames and smoke trails (LauncherRender.cs)
        EmitBlasts(now); // new blasts: particles (Source/Render/Fx/Fx.cs)
        _game.MegaFxFrame(now, (float)FrameDt); // massive blasts: fireball, shock ring, plume, late bang (Source/Render/Fx/MegaBlastFx.cs)
        DrawGrenadeZones(now); // built grenades' fires, gas clouds and lures (Program.Grenades.cs)
        foreach (var cloud in _game.Smokes)
        {
            if (now < cloud.Born)
                continue; // a Smoke Screen canister still on its way down
            var age = (float)(now - cloud.Born);
            var grow = Math.Clamp(age / 1.2f, 0.15f, 1f);
            var fade = Math.Clamp((float)(cloud.Until - now) / 2.5f, 0f, 1f);
            var radius = Throwables.Get(ThrowableKind.Smoke).Radius;
            var rng = new Random(cloud.Born.GetHashCode());
            for (var i = 0; i < 14; i++)
            {
                var offset = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() * 0.6f, (float)rng.NextDouble() - 0.5f) * radius * 1.3f * grow;
                var puff = (2.2f + (float)rng.NextDouble() * 1.6f) * grow;
                var drift = new Vector3(MathF.Sin(age * 0.3f + i), 0.1f * age, MathF.Cos(age * 0.25f + i)) * 0.4f;
                var shade = 0.62f + (float)rng.NextDouble() * 0.12f;
                Gfx.Draw(Matrix4x4.CreateScale(puff) * Matrix4x4.CreateRotationY(i) * Matrix4x4.CreateTranslation(cloud.Pos + new Vector3(0, 1.2f, 0) + offset + drift),
                    new Vector3(shade, shade, shade + 0.02f), 0.55f * fade, mode: 2);
            }
        }
        ObjectiveRender.Draw(Gfx, _game, now); // hill zone, flags, carrier beacons (game modes)
        // Enemies revealed by a Recon Pulse / Recon Sweep show through walls, in their team colour (Source/Render/ReconOverlay.cs).
        Gfx.SetDepthTest(false);
        ReconOverlay.Draw(Gfx, _game, now);
        Gfx.SetDepthTest(true);
        Gfx.SetDepthWrite(true);
        Gfx.SetBlend(false);
        _sparks.DrawWorld(Gfx, (float)FrameDt); // welding, cutting and ricochet sparks: one instanced draw (Source/Render/Sparks)
        pass.Dispose();
        DrawParticlesAndPost(now, fb.X, fb.Y);

        Gfx.SetFog(World.Map.Sky, 0, 0); // no haze on the viewmodel and HUD

        // ---- First-person gun -----------------------------------------------
        pass = Perf.Pass(PerfArea.ViewModel, PerfGpuPass.ViewModel);
        if (local is { Alive: true } && !tp && !_nsdOn && !Ui.CommandOpen && !_game.OpeningActive && !_wsNoHands && !SpiderRender.Draws(local) && !DrawLadderHands(now, eye, fwd, camUp) && !DrawSandboxTool(now, eye, fwd)) // (a Spider has no hands to show: its stingers and legs are drawn round the view, SpiderRender) // (_wsNoHands: the window tool's --no-hands, for pictures) // (Sandbox: the wrench or welder instead, or nothing in a seat; nothing in hand in the opening or on a ride)
        {
            GunModel.AdsCutaway = SightLens.Cutaway(_game.Active.Def, _game.AimT); // reflex dots hand over to the lens pass as you aim
            DrawViewModel(now, proj);
            GunModel.AdsCutaway = 0;
        }
        pass.Dispose();
        using (Perf.Pass(PerfArea.PostFx, PerfGpuPass.Eye))
            PostFx.ApplyEye(Gfx, fb.X, fb.Y, now); // (the eye's exposure over the world and the gun, not the HUD: Fx/PostFx.Eye.cs)

        // ---- HUD ------------------------------------------------------------
        Gfx.MarkGlow = false;
        if (!Ui.WorkbenchOpen && !Ui.CommandOpen && !_wsNoHands) // (nor under the command view: Program.Command.cs; nor in a --no-hands picture)
            using (Perf.Pass(PerfArea.Hud, PerfGpuPass.Hud))
                DrawHud(now, w, h, local, fov); // hidden while the weapon workbench is open (the crosshair, ammo, prompts, weapon list)
    }

    /// <summary>Box gun model shared by the viewmodel and other players. Origin = grip, -Z = muzzle.</summary>
    /// <summary>
    /// The attachment showcase: paints the loadout window's backdrop, then the selected gun large and
    /// slowly turning in the middle (side-on, muzzle to the left). The UI cards are drawn over it.
    /// </summary>
    /// <summary>The Ship Designer's yard in its viewport (Source/Render/ShipDesignerRenderer.cs).</summary>
    private static void DrawShipDesignerYard(ShipDesignerFrame f)
    {
        var fb = _window.FramebufferSize;
        var ws = _window.Size;
        if (fb.X <= 0 || fb.Y <= 0 || ws.X <= 0 || ws.Y <= 0)
            return;
        float sx = fb.X / (float)ws.X, sy = fb.Y / (float)ws.Y;
        int vx = (int)(f.Min.X * sx), vy = (int)(fb.Y - f.Max.Y * sy), vw = (int)((f.Max.X - f.Min.X) * sx), vh = (int)((f.Max.Y - f.Min.Y) * sy);
        if (vw < 8 || vh < 8)
            return;
        ShipDesignerRenderer.Draw(Gfx, f.Objs, f.View, f.Proj, f.Eye, vx, vy, vw, vh, new System.Numerics.Vector3(0x1b / 255f, 0x23 / 255f, 0x29 / 255f));
        Gfx.SetViewport(0, 0, fb.X, fb.Y);
    }

    private static void DrawGunsmithPreview(GunsmithPreview pv, double now)
    {
        var fb = _window.FramebufferSize;
        var ws = _window.Size;
        if (fb.X <= 0 || fb.Y <= 0 || ws.X <= 0 || ws.Y <= 0)
            return;
        float sx = fb.X / (float)ws.X, sy = fb.Y / (float)ws.Y;
        SkyRenderer.UseDefaultLight(); // the showcase gun is lit the same whatever the map's sky

        // Backdrop over the whole window, with a soft "stage" behind the gun
        Gfx.SetCamera(Matrix4x4.Identity, Matrix4x4.CreateOrthographicOffCenter(0, fb.X, 0, fb.Y, -1, 1));
        Gfx.SetDepthTest(false);
        Gfx.SetBlend(true);
        float wx = pv.WinMin.X * sx, wy = fb.Y - pv.WinMax.Y * sy, ww = (pv.WinMax.X - pv.WinMin.X) * sx, wh = (pv.WinMax.Y - pv.WinMin.Y) * sy;
        Gfx.Rect(wx, wy, ww, wh, new Vector3(0.035f, 0.04f, 0.05f), 0.97f);
        float vx = pv.ViewMin.X * sx, vy = fb.Y - pv.ViewMax.Y * sy, vw = (pv.ViewMax.X - pv.ViewMin.X) * sx, vh = (pv.ViewMax.Y - pv.ViewMin.Y) * sy;
        for (var i = 0; i < 6; i++)
        {
            var inset = i * MathF.Min(vw, vh) * 0.06f;
            Gfx.Rect(vx + inset, vy + inset, vw - 2 * inset, vh - 2 * inset, new Vector3(0.09f, 0.1f, 0.13f), 0.18f);
        }
        Gfx.SetBlend(false);

        // The gun, in its own viewport
        Gfx.SetViewport((int)vx, (int)vy, (int)vw, (int)vh);
        Gfx.ClearDepthBuffer();
        Gfx.SetDepthTest(true);
        var def = pv.Def;
        if (pv.Camera is { } benchCam)
        {
            // The workbench: its own orbit camera, and a part sliding into its socket (Source/UI/UiWorkbench.cs).
            benchCam.Matrices(vw / MathF.Max(vh, 1), out var bpose, out var bview, out var bproj);
            Gfx.SetCamera(bview, bproj);
            if (pv.AnimRest != null && pv.AnimPart != null)
            {
                DrawGun(pv.AnimRest, bpose, false);
                DrawGun(pv.AnimPart, Matrix4x4.CreateTranslation(pv.AnimOffset) * bpose, false);
            }
            else
                DrawGun(def, bpose, false);
            Gfx.SetViewport(0, 0, fb.X, fb.Y);
            return;
        }
        var front = -def.Length * 1.25f - 0.2f; // roughly the muzzle (with a suppressor)
        var backEnd = 0.3f; // end of the stock
        var span = backEnd - front;
        var aspect = vw / MathF.Max(vh, 1);
        const float fov = 0.5f;
        var dist = MathF.Max(span * 0.34f / aspect, span * 0.24f) / MathF.Tan(fov / 2);
        var t = (float)now;
        var yaw = MathF.Sin(t * 0.5f) * 0.28f;
        var view = Matrix4x4.CreateLookAt(new Vector3(-dist, 0.04f, 0), Vector3.Zero, Vector3.UnitY);
        Gfx.SetCamera(view, Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.05f, 50f));
        var pose = Matrix4x4.CreateTranslation(0, 0, -(front + backEnd) / 2) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateRotationX(0.08f);
        DrawGun(def, pose, false);
        Gfx.SetViewport(0, 0, fb.X, fb.Y);
    }

    /// <summary>The gun pictures on the loadout screen's weapon cards (drawn after the UI, each in its own viewport).</summary>
    private static void DrawGunThumbs(double now)
    {
        var fb = _window.FramebufferSize;
        var ws = _window.Size;
        if (fb.X <= 0 || fb.Y <= 0 || ws.X <= 0 || ws.Y <= 0)
            return;
        float sx = fb.X / (float)ws.X, sy = fb.Y / (float)ws.Y;
        SkyRenderer.UseDefaultLight(); // gun pictures are lit the same whatever the map's sky
        var scissor = false;
        foreach (var th in Ui.Thumbs)
        {
            float vx = th.Min.X * sx, vy = fb.Y - th.Max.Y * sy, vw = (th.Max.X - th.Min.X) * sx, vh = (th.Max.Y - th.Min.Y) * sy;
            if (vw < 8 || vh < 8)
                continue;
            if (th.Clipped)
            {
                // Cut the picture to its scrolling list (ImGui's clipping doesn't reach these); skip it if it's scrolled out.
                var x0 = MathF.Max(vx, th.ClipMin.X * sx);
                var x1 = MathF.Min(vx + vw, th.ClipMax.X * sx);
                var y0 = MathF.Max(vy, fb.Y - th.ClipMax.Y * sy);
                var y1 = MathF.Min(vy + vh, fb.Y - th.ClipMin.Y * sy);
                if (x1 - x0 < 1 || y1 - y0 < 1)
                    continue;
                OpenGl.Scissor((int)x0, (int)y0, (int)MathF.Ceiling(x1 - x0), (int)MathF.Ceiling(y1 - y0));
                if (!scissor)
                {
                    OpenGl.Enable(GlCapability.ScissorTest);
                    scissor = true;
                }
            }
            else if (scissor)
            {
                OpenGl.Native.glDisable(GlCapability.ScissorTest);
                scissor = false;
            }
            Gfx.SetViewport((int)vx, (int)vy, (int)vw, (int)vh);
            Gfx.ClearDepthBuffer();
            Gfx.SetDepthTest(true);
            Gfx.SetBlend(false);
            var def = th.Def;
            var front = -def.Length * 1.25f - 0.2f;
            var backEnd = 0.3f;
            var span = backEnd - front;
            var aspect = vw / MathF.Max(vh, 1);
            const float fov = 0.5f;
            // Fit the gun's length to ~90% of the width, or its height (~a third of its length) to the height.
            var dist = MathF.Max(span * 0.5f / (MathF.Tan(fov / 2) * aspect * 0.9f), span * 0.2f / (MathF.Tan(fov / 2) * 0.9f));
            var view = Matrix4x4.CreateLookAt(new Vector3(-dist, 0.05f, 0), Vector3.Zero, Vector3.UnitY);
            Gfx.SetCamera(view, Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.05f, 50f));
            var pose = Matrix4x4.CreateTranslation(0, 0, -(front + backEnd) / 2) * Matrix4x4.CreateRotationY(0.12f) * Matrix4x4.CreateRotationX(0.05f);
            DrawGun(def, pose, false);
            if (th.Dim > 0)
            {
                // Locked: a dark veil over the picture
                Gfx.SetCamera(Matrix4x4.Identity, Matrix4x4.CreateOrthographicOffCenter(0, vw, 0, vh, -1, 1));
                Gfx.SetDepthTest(false);
                Gfx.SetBlend(true);
                Gfx.Rect(0, 0, vw, vh, new Vector3(0.045f, 0.047f, 0.06f), Math.Clamp(th.Dim, 0f, 1f));
                Gfx.SetBlend(false);
            }
        }
        if (scissor)
            OpenGl.Native.glDisable(GlCapability.ScissorTest);
        Gfx.SetViewport(0, 0, fb.X, fb.Y);
    }

    /// <summary>Box gun model shared by the viewmodel, other players and the gunsmith preview (see GunModel.cs).</summary>
    private static void DrawGun(WeaponDef def, in Matrix4x4 pose, bool flash) => GunModel.Draw(Gfx, def, pose, flash, (float)Glfw.Time);

    /// <summary>Another player's box body with its gun and arms: through the scene graph (Source/Scene/Rigs/PlayerRig.cs), or the old immediate path.</summary>
    private static void DrawPlayer(Player p)
    {
        ThirdPersonArms.ShotFlash = _game?.FlashBarrels(p.Id, Glfw.Time) ?? 0; // their gun flashes at the barrels that just fired (Program.Muzzle.cs); no game in the legs smoke
        if (SpiderRender.Draws(p))
            SpiderRender.DrawPlayer(Gfx, p, Glfw.Time, legsOnly: false); // (a Spider shell on its six legs: SpiderRender.cs)
        else if (ScenePresentation.Enabled)
            ScenePresentation.DrawPlayer(Gfx, p, Glfw.Time);
        else
            PlayerRender.DrawImmediate(Gfx, p, Glfw.Time);
        ThirdPersonArms.ShotFlash = 0;
    }

    /// <summary>Everyone wearing a robot shell, your own too: their body sits in the chair while the robot walks about (Karl, 2026-11-14).</summary>
    private static void DrawShellBodies()
    {
        if (_game == null || !_game.SandboxOn)
            return;
        var hands = ToolRender.Hands;
        ToolRender.Hands = null; // (the hands are the shell's now: the body in the chair holds nothing)
        foreach (var p in _game.Players.Values)
        {
            if (!p.InShell || _game.ShellBodyOf(p) is not { } body)
                continue;
            LegAnimator.SwapShellBody(p.Id);
            if (ScenePresentation.Enabled)
                ScenePresentation.DrawShellBody(Gfx, body, Glfw.Time);
            else
                PlayerRender.DrawImmediate(Gfx, body, Glfw.Time);
            LegAnimator.SwapShellBody(p.Id);
        }
        ToolRender.Hands = hands;
    }

    private static readonly ViewModelAnimator _vmAnim = new();
    private static readonly HeadBob _headBob = new();

    // The camera's eased up on gravity-zone maps (GravityFrames.SmoothUp), and what it was last reset for.
    private static Vector3 _camUp;
    private static bool _camUpAlive;
    private static Map? _camUpMap;

    private static Vector3 _worldEye;

    private static void DrawViewModel(double now, Matrix4x4 proj)
    {
        Gfx.ClearDepthBuffer();
        LightGrid.BeginViewModel(World.Map, _worldEye, _worldView, now); // the gun is drawn in camera space: lit by one sample at the eye
        // The viewmodel always uses the un-zoomed FOV so the gun doesn't balloon when aiming.
        var fb = _window.FramebufferSize;
        var vmProj = Sights.ViewModelProjection(fb.X / (float)fb.Y);
        Gfx.SetCamera(Matrix4x4.Identity, vmProj); // camera space: -Z forward, +X right, +Y up

        var def = _game.Active.Def;
        // Arms and gun animation (Source/Render/ViewModelAnimator.cs): hip/ADS, sway, bob, sprint, jump, equip, melee, reloads, mantle, kick.
        var me = _game.Local!;
        if (_game.MeleeProgress(now) >= 0 && me.MeleeBuild is { } mb)
            def = mb.View; // a built melee weapon is swung in place of the gun (Zombies melee slot)
        _vmAnim.Update(new ViewModelInput
        {
            PoseOverride = PushedCartPose(def), // a pushed cart sits on the ground in the world; the hands reach its bar (Program.Workbench.cs)
            Def = def, Now = now, Dt = (float)FrameDt, Aim = _game.AimT, Reload = _game.ReloadProgress(now), Melee = _game.MeleeProgress(now),
            Equip = now < _game.EquipUntil ? Math.Clamp((float)((_game.EquipUntil - now) / def.EquipTime), 0f, 1f) : 0f,
            Kick = _game.WeaponKick, Velocity = me.Sim.Velocity, Grounded = me.Sim.Grounded, MantleTicks = me.Sim.MantleTicks, MantleTo = me.Sim.MantleTo,
            Eye = _game.MannedEye ?? me.RenderEye, Yaw = _game.LookYaw, Pitch = _game.LookPitch, SprintHeld = (_game.HeldButtons & Buttons.Sprint) != 0,
            HeadBob = _headBob.Weight, HeadBobPhase = _headBob.DipPhase,
        });
        var pose = _vmAnim.GunPose;
        if (Game.IsEmptyGun(def))
            return; // an empty slot (taken apart at a workbench): nothing in your hands (the melee swing above still draws)
        // The view through the optic's lens: the world behind it is copied now, the lens is drawn over the gun below.
        var lens = SightLens.Begin(def, _game.AimT, pose, vmProj, fb.X, fb.Y);

        var armColors = ArmColors.For(_game.Local!.Color * 0.5f + new Vector3(0.06f));
        if (Game.IsCart(def) && _game.MannedCart != null)
        {
            _vmAnim.DrawArms(Gfx, armColors); // manning a cart: it's drawn in the world (its gun turns); only your hands on its bar here
            return;
        }
        RememberViewGun(def, pose, inWorld: false); // your tracers leave this gun's muzzle (Program.Muzzle.cs)
        if (ScenePresentation.Enabled) // camera -> gun -> parts/attachments, camera -> arms (Source/Scene/Rigs/ViewModelRig.cs)
        {
            GunModel.FlashBarrels = LocalFlashBarrels(now); // only the barrels that fired flash
            Gfx.BeginBatch();
            ScenePresentation.DrawViewModel(Gfx, _vmAnim, def, GunModel.AdsCutaway, now < _game.MuzzleFlashUntil, (float)Glfw.Time, armColors);
            Gfx.EndBatch();
            GunModel.FlashBarrels = GunModel.AllBarrels;
            if (lens)
                SightLens.Draw(Gfx);
            return;
        }
        (GunModel.MagOffset, GunModel.MagHidden) = (_vmAnim.MagOffset, _vmAnim.MagHidden); // the magazine comes out during a reload
        GunModel.FlashBarrels = LocalFlashBarrels(now);
        Gfx.BeginBatch();
        DrawGun(def, pose, now < _game.MuzzleFlashUntil);
        GunModel.FlashBarrels = GunModel.AllBarrels;
        (GunModel.MagOffset, GunModel.MagHidden) = (Vector3.Zero, false);
        _vmAnim.DrawArms(Gfx, armColors);
        Gfx.EndBatch();
        if (lens)
            SightLens.Draw(Gfx);
    }

    private static void DrawHud(double now, float w, float h, Player? local, float fov)
    {
        Gfx.SetCamera(Matrix4x4.Identity, Matrix4x4.CreateOrthographicOffCenter(0, w, 0, h, -1, 1));
        Gfx.SetDepthTest(false);
        Gfx.SetBlend(true);

        var white = Vector3.One;
        var black = Vector3.Zero;
        float cx = w / 2, cy = h / 2;
        var k = Ui.Scale / 1.2f; // HUD drawn here follows the UI scale setting (1.0 at 1080p)
        DrawBloodOverlay(now, w, h, local); // blood splatters by your health, under the HUD (Program.Blood.cs)
        if (_game.OpeningActive)
        {
            Gfx.SetBlend(false);
            Gfx.SetDepthTest(true);
            return; // (the survival opening and a story ride have the screen: no crosshair or bars, Program.Opening.cs, Program.Quarry.cs)
        }

        if (local is { Alive: true })
        {
            // Aimed through an optic, its lens has the reticle (Source/Render/SightLens.cs); otherwise the crosshair.
            if (!SightLens.HidesCrosshair(_game.Active.Def, _game.AimT) && !GantryOn && !SpectateOn && !(_turretView && !ThirdPerson.Active)) // (a turret's camera has the gunsight's reticle: GunnerHud.cs) // (the spectate camera has no crosshair; the gantry's camera draws its cursor: the build bar; the talk camera's shot has none)
            {
                // Dynamic crosshair: gap matches the real spread cone at this FOV.
                var spread = _game.CurrentSpread();
                var gap = MathF.Max(4, MathF.Tan(spread) / MathF.Tan(fov / 2) * (h / 2));
                var len = 10f * k;
                var th = MathF.Max(2, MathF.Round(2 * k));
                var alpha = 0.9f * (1 - _game.AimT * 0.6f);
                Gfx.Rect(cx - th / 2, cy + gap, th, len, white, alpha);
                Gfx.Rect(cx - th / 2, cy - gap - len, th, len, white, alpha);
                Gfx.Rect(cx + gap, cy - th / 2, len, th, white, alpha);
                Gfx.Rect(cx - gap - len, cy - th / 2, len, th, white, alpha);
                Gfx.Rect(cx - 1, cy - 1, 2, 2, white, 0.8f);
            }

            if (now < _game.HitMarkerUntil && _game.HitMarkerFriendly)
                DrawFriendlyHitMarker(cx, cy, k, now); // a teammate: no damage (Program.FriendlyHit.cs)
            else if (now < _game.HitMarkerUntil)
            {
                // A body is red (gold for the head); a build's part only is pale violet, a colour no build part,
                // muzzle flash or the friendly cyan uses, so a hit on a wall never reads as a hit on someone.
                var c = _game.HitMarkerBuild ? new Vector3(0.78f, 0.62f, 1f)
                    : _game.HitMarkerHead ? new Vector3(1f, 0.85f, 0.2f) : new Vector3(1f, 0.25f, 0.25f);
                var o = MathF.Max(1f, MathF.Round(k)); // a dark rim, so the ticks stand out on any wall behind them
                for (var i = 0; i < 4; i++)
                {
                    var sx = (i & 1) == 0 ? -1 : 1;
                    var sy = (i & 2) == 0 ? -1 : 1;
                    Gfx.Rect(cx + sx * 14 * k - 3 * k - o, cy + sy * 14 * k - 3 * k - o, 6 * k + 2 * o, 6 * k + 2 * o, black, 0.55f);
                    Gfx.Rect(cx + sx * 14 * k - 3 * k, cy + sy * 14 * k - 3 * k, 6 * k, 6 * k, c);
                    if (_game.HitMarkerWallbang) // through a wall: a second, inner set of ticks (GamePenetration.cs)
                        Gfx.Rect(cx + sx * 7 * k - 1.5f * k, cy + sy * 7 * k - 1.5f * k, 3 * k, 3 * k, c);
                }
            }

            // Health bar (bottom-left of the HUD safe area; the number is drawn by ImGui)
            var (safeLeft, safeWidth) = HudLayout.Span(w, h, _settings.HudWidth);
            var hp = Math.Clamp(local.Health / (float)World.MaxHealth, 0f, 1f);
            float m = 30 * k, bw = 300 * k, bh = 18 * k, inset = 3 * k;
            var left = safeLeft + m;
            if (!_game.SandboxOn) // (Sandbox: the vitals panel or the shell's says it, Ui/UiVitalsPanel.cs)
            {
                Gfx.Rect(left, m, bw, bh, black, 0.5f);
                Gfx.Rect(left + inset, m + inset, (bw - 2 * inset) * hp, bh - 2 * inset, HealthBarColor(local, hp, now), 0.95f);
                DrawHealthExtras(local, left, m, bw, bh, k, now); // regen glow and Last Stand shield pips (Program.Health.cs)
            }

            // Ammo bar (bottom-right) or reload progress; none seated in a Sandbox seat, where no hand gun fires (Game.ServerShot),
            // nor in Sandbox with hands, a tool or a part in hand, which have no ammo (Game.SandboxGunOut)
            if (!_game.SandboxSeatedHere && (!_game.SandboxOn || _game.SandboxGunOut(local)))
            {
                var def = _game.Active.Def;
                var right = safeLeft + safeWidth - m;
                var rp = _game.ReloadProgress(now);
                Gfx.Rect(right - bw, m, bw, bh, black, 0.5f);
                var fill = rp >= 0 ? rp : _game.Active.Ammo / (float)def.Mag;
                Gfx.Rect(right - bw + inset, m + inset, (bw - 2 * inset) * fill, bh - 2 * inset,
                    rp >= 0 ? new Vector3(0.95f, 0.5f, 0.15f) : new Vector3(1f, 0.85f, 0.3f), 0.95f);
            }
        }

        if (now < _game.DamageFlashUntil)
        {
            var a = (float)((_game.DamageFlashUntil - now) / 0.4) * 0.6f;
            Gfx.Rect(0, 0, w, h, new Vector3(0.9f, 0.05f, 0.05f), Math.Clamp(a, 0f, 0.6f));
        }
        if (now < _game.ShieldFlashUntil) // your Last Stand shield blocked a hit
            Gfx.Rect(0, 0, w, h, new Vector3(0.35f, 0.85f, 1f), Math.Clamp((float)((_game.ShieldFlashUntil - now) / 0.3) * 0.3f, 0f, 0.3f));
        TacticalHud.DrawOverlay(Gfx, _game, now, w, h); // flashbang white-out, stun edges (TacticalHud.cs)
        MegaBlastFx.DrawOverlay(Gfx, now, local?.RenderEye ?? Vector3.Zero, w, h); // a massive blast's flash (Source/Render/Fx/MegaBlastFx.cs)
        if (local is { Alive: false })
            Gfx.Rect(0, 0, w, h, new Vector3(0.5f, 0f, 0f), 0.35f);
        if (Ui.SceneDim(_mouseCaptured, DimmingMenusOpen) is > 0 and var dim)
            Gfx.Rect(0, 0, w, h, black, dim); // (not behind the Sandbox's panels: Ui.SceneDim)

        Gfx.SetBlend(false);
        Gfx.SetDepthTest(true);
    }

}

