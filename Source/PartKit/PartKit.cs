using System.Text;

namespace CallOfSlop.PartKit;

/// <summary>
/// One part generator: the C# port of a script that was in tools/constructs/ (docs/sandbox/PARTKIT.md). It adds every file it
/// makes to the <see cref="PartOutput"/>, by its path from the repo root with '/' separators, and claims the folders it owns
/// whole (any .json in an owned folder that it didn't make is stale and is removed on a write).
/// </summary>
public interface IPartGenerator
{
    /// <summary>The name on the command line: the old script's, without ".py" (free_parts).</summary>
    string Name { get; }

    void Make(PartOutput o);
}

/// <summary>What a generator makes: the files' text by path, the folders it owns, and where it reads its inputs.</summary>
public sealed class PartOutput(string root)
{
    /// <summary>The repo root inputs are read from (Constructs/Parts/Storage/StorageVolume.json...).</summary>
    public readonly string Root = root;
    public readonly Dictionary<string, string> Files = new(StringComparer.Ordinal);
    public readonly List<string> Owned = [];

    /// <summary>Folders another generator owns inside an owned one (the arm kit's under Lifters): the outer generator's sweep for stale
    /// files leaves them alone, or a lone `--gen-parts lifter_parts` deleted the arm kit's 16 files and `all` lost them mid-run.</summary>
    public static readonly string[] Nested = [Generators.ArmKitParts.Out];

    public void Own(string folder)
    {
        if (!Owned.Contains(folder))
            Owned.Add(folder);
    }

    public void File(string path, string text)
    {
        if (!Files.TryAdd(path, text))
            throw new InvalidOperationException($"{path} made twice");
    }

    /// <summary>A file the generator reads, from the repo root.</summary>
    public string Read(string path) => System.IO.File.ReadAllText(Path.Combine(Root, path), Encoding.UTF8).Replace("\r\n", "\n");

    /// <summary>A committed JSON file, parsed the way Python's json.load does.</summary>
    public object? ReadJson(string path) => PyJson.Loads(Read(path));
}

/// <summary>The registry and the command line: <c>--gen-parts NAME|all [--out DIR] [--check]</c>.</summary>
public static class PartKit
{
    /// <summary>Every ported generator. A new port goes here (docs/sandbox/PARTKIT.md).</summary>
    public static readonly IPartGenerator[] All =
    [
        new Generators.FreeParts(),
        new Generators.LegacyGunParts(), // (the Autocannon and the Cannon, weapon looks step 4)
        new Generators.OutTableParts(), // (the Out Table: the bed machines' far end, MachineBlocks role "end")
        new Generators.FactoryShellParts(), // (the factory kit's parts: ore bunkers, later the shell)
        new Generators.LinkSupportParts(), // (trestles and link bridges: links up and over an aisle, conveyor-inclines.md)
        new Generators.ScrapParts(),
        new Generators.MediaParts(),
        new Generators.AmmoParts(),
        new Generators.ShellParts(),
        new Generators.PilotParts(),
        new Generators.SignalParts(),
        new Generators.OfficeParts(),
        new Generators.StreetParts(),
        new Generators.DoorParts(),
        new Generators.StationParts(),
        new Generators.ShelfParts(),
        new Generators.KitCrateParts(), // (Kit Crates, storage brief F: a packed machine's parts by count, ConstructKits.cs)
        new Generators.LinearParts(),
        new Generators.ScoopParts(),
        new Generators.RigParts(), // (the ore extraction kit's dragline, shovel and grab pieces: before the press, which presses them)
        new Generators.ShaftParts(), // (a mine shaft's Skip, Cage and Shaft Guide, terrain brief K5: after the scoops, before the press)
        new Generators.BigDriveParts(),
        new Generators.FluidTankParts(),
        new Generators.AirParts(),
        new Generators.BoostParts(),
        new Generators.SuspensionParts(),
        new Generators.FlightParts(),
        new Generators.DroneParts(),
        new Generators.AirCargo(),
        new Generators.AirWeaponsParts(),
        new Generators.OrdnanceParts(),
        new Generators.HullParts(),
        new Generators.BodyParts(),
        new Generators.WingParts(),
        new Generators.ActuatorParts(),
        new Generators.MakeJointSides(),
        new Generators.ControlParts(),
        new Generators.HydraulicsParts(),
        new Generators.BulkBeltParts(), // (the bulk belt's pieces: idler sets, pulleys, the drive, the Surge Hopper and the Belt Sorter; before the press, whose patterns name them)
        new Generators.TrencherParts(), // (the trencher's pieces: sprocket, boom, idler, cutter chain, spoil auger, crumber, pick; before the press, whose patterns name them)
        new Generators.BucketWheelParts(), // (the bucket wheel's and ladder's pieces; before the press, whose patterns name them)
        new Generators.BoringMachineParts(), // (the boring machine's pieces, terrain brief K4: before the press, whose patterns name them)
        new Generators.RoadHeaderParts(), // (the road header's Cutter Drum and Gathering Apron, terrain brief K3; before the press, whose Bit and Bucket dies name them)
        new Generators.StockpileParts(), // (the stockpile's pieces: the Stockpile Pad and the Stacker Head; before the press, whose patterns name them)
        new Generators.MineParts(), // (the mine's supports and lights: Arch Set, Mine Prop, Mine Lamp, Cap Lamp; before the press, whose patterns name them)
        new Generators.DrillKitParts(), // (the drill kit's pieces, ore extraction brief E: before PressParts, whose Bit die and drill patterns name them)
        new Generators.PressParts(),
        new Generators.ExtrusionParts(),
        new Generators.MachineMastParts(), // (the block machines' shared cells: the Mast Block)
        new Generators.MachineTierParts(), // (the block machines' tier pieces, drawing 21: the Power Coupling to the Plasma Conditioner)
        new Generators.PieceRackParts(),
        new Generators.RecyclerParts(),
        new Generators.BreakerParts(), // (the Scrap Breaker, the Recycler's block version beside it: Breaker Core, Shredder Block)
        new Generators.PanelFormerParts(),
        new Generators.LaserCutterParts(),
        new Generators.SmelterParts(), // (the Smelter on the block system: Core, Hearth Block, Casting Bed; beside the Foundry's and the Sawmill's in Refining/)
        new Generators.FoundryParts(), // (the Foundry on the block system: Core, Crucible Block, Mould Line)
        new Generators.SawmillParts(), // (the Sawmill on the block system: Core, Saw Block, Plank Stacker)
        new Generators.BakeOvenParts(),
        new Generators.AssemblerParts(), // (the Assembler on the block system: Core, Assembly Bed Block, Gantry Carriage, Overdrive Unit, Feed Buffer; before Assembling, which reads them)
        new Generators.ConveyorJunctionParts(),
        new Generators.CraftingTerminalParts(),
        new Generators.BuildStationParts(),
        new Generators.LifterParts(),
        new Generators.ArmKitParts(),
        new Generators.LinkedLogisticsParts(), // (linked logistics: link ends, the Cargo Dock and Port, the Route Computer, the Dispatcher)
        new Generators.PanelDesignerParts(),
        new Generators.ShipDockParts(), // (the Ship Docking Station: a design ship docked at it opens in the Ship Designer, GameSandboxDock.cs)
        new Generators.StructureParts(),
        new Generators.CapitalParts(),
        new Generators.LargeSystems(),
        new Generators.StabiliserParts(),
        new Generators.LegParts(),
        new Generators.UpgradeParts(),
        new Generators.EngineParts(),
        new Generators.GeneratorHeadParts(), // (engine generators: heads a modular engine's shaft turns, ConstructGenset.cs)
        new Generators.WorksGeneratorParts(), // (the Works Generator: one big slow plant for a works, Sean 2026-12-01)
        new Generators.BuildingParts(),
        new Generators.InteriorParts(),
        new Generators.ShipWorksParts(), // (ship works: the drives' nozzles, mounts, works and pods any ship builds from)
        new Generators.FixedMountParts(), // (fixed gun mounts: the casemate's collar and ball, the Weapon Designer's casemates)
        new Generators.EngineTrainParts(), // (engine trains: a bell with its engine welded on behind it, whole on one round plug)
        new Generators.TurretModuleParts(), // (turret modules: a ring, its gun and its works whole on one round plug; blueprints only)
        new Generators.MissileModuleParts(), // (missile batteries: a launcher box or a well of cells, its hoist and magazine whole on one plug)
        new Generators.CrewFittingsParts(), // (the couches, the gunnery console, the coffee station and the robot cradle the ships hang: before them)
        new Generators.NestParts(), // (the Tangle's zombie nests: one structure part each, group Nests, unlisted; GameSandboxNests.cs)
        new Generators.StyleSheetParts(), // (the style grading sheet's drafts: several looks of one item, group Style, unlisted)
        new Generators.CommonerFittingParts(), // (ship fittings in the commoners' worn camper look, kept from the Commoner Style Sheet)
        new Generators.FittingLookParts(), // (the style sheet's liked looks made real: Service and Pressure Lockers, Ship Battery Module)
        new Generators.EvaParts(), // (spacewalk gear: the suit locker, the MMU and its dock)
        new Generators.ServiceKitParts(), // (machine service hatches: the service levels and the Filter Cassette, docs/sandbox/design/service-hatches.md)
        new Generators.ShipBatteryParts(), // (ship batteries XS to Bank: a ship's circuit store)
        new Generators.ReactorKitParts(), // (the modular reactor kit: cores, domes, injectors, turbines, alternators, converters, exchangers S to L)
        new Generators.ShipFittingParts(), // (Ship Designer pieces made real parts: fuel tanks, air scrubber, sensor mast, retro pod, crew console and bench)
        new Generators.LegPodParts(), // (landing leg pods S to L: a housing, two canopy leaves and a gantry with its leg)
        new Generators.WallBayParts(), // (in-wall bays: a bay in the lining, an insert, its pull-outs; ship systems; the hull airlock)
        new Generators.ModuleSocketParts(), // (module sockets: plates, plugs and stands, docs/sandbox/design/module-sockets.md)
        new Generators.CockpitParts(), // (the modular cockpit: cell-class console bays, faceplates and panel instruments, docs/sandbox/constructs/cockpits.md)
        new Generators.ContainerParts(), // (standard cargo containers: a draft for the Animation gallery, unlisted, no recipe)
        new Generators.ShipParts(), // (ship fittings any ship uses: RCS jets, wash room, galley, couch, grow rack, engine block)
        new Generators.CatwalkParts(), // (steel catwalks in the Roamer Stair's style: its "head" socket meets their open ends)
        new Generators.RoamerParts(), // (the Roamer Stair, all that is left of the Roamer: the works and the catwalks use it)
        new Generators.MinerParts(), // (the Magpie Power Plant, all that is left of the Magpie)
        new Generators.TorpedoFrigateParts(), // (the Zero Day torpedo frigate, which the Zero Day works build)
        new Generators.SpaceStationParts(), // (space stations from the station kit: Caledon Highport; its blueprint hangs docking clamps and hatches)
        new Generators.CabinetParts(), // (hull cabinet fills: what a player fits into a design ship's cabinet with F, docs/sandbox/CABINETS.md)
        new Generators.MakeRv(),
        new Generators.MachineTiers(),
        new Generators.Assembling(),
        new Generators.ProductionShowcase(), // (a blueprint built through the game's rules from the part files: last)
        new Generators.SubmoduleShowcase(),
        new Generators.StarterWorks(), // (the Survival start's kit line: Extruder, station, oven; retiring the Assembler, phase 6)
        new Generators.HallShowcase(), // (the Hall Bay: the Hall Crane, pads and roller runs on the block rules)
        new Generators.ZeroDayWorks(), // (the Zero Day works: the factory that builds the frigate, Sean 2026-11-22; after the machines it lays)
        new Generators.ZeroDayWorks2(), // (Zero Day Works II: Sean's Factory Lab layout, 2026-11-25; after the machines it lays)
        new Generators.TangleDepot(), // (the Tangle Depot: the Crash on Tangle start's site, survival brief W; after the machines it lays)
        new Generators.LinkedLogisticsShowcase(), // (linked logistics: a works, a yard and a hauler) // (sub-blueprints: a pod, a skiff that uses it twice, a yard of two stations and an arm)
    ];

    public static IPartGenerator? Find(string name) =>
        All.FirstOrDefault(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || (g.Name + ".py").Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The folder above the exe or the working directory that holds Constructs/Parts and tools/: the repo.</summary>
    public static string FindRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                if (Directory.Exists(Path.Combine(dir.FullName, "Constructs", "Parts")) && Directory.Exists(Path.Combine(dir.FullName, "tools")))
                    return dir.FullName;
        return Environment.CurrentDirectory;
    }

    private static StreamWriter? _tty;

    /// <summary>A line to the terminal as well as to callofslop.log (the game sends Console there).</summary>
    private static void Say(string line)
    {
        Console.WriteLine(line);
        _tty ??= new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        _tty.WriteLine(line);
    }

    public static int Cli(string[] args)
    {
        string? Arg(string name) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var check = args.Any(a => a.Equals("--check", StringComparison.OrdinalIgnoreCase));
        var root = FindRoot();
        if (Arg("--roundtrip") is { } rt)
            return RoundTrip(Path.Combine(root, rt));
        if (Arg("--settle-props") is { } propFile)
            return SettleProps(propFile);
        var name = Arg("--gen-parts");
        if (name is null || name.StartsWith("--"))
        {
            Say("--gen-parts NAME|all [--out DIR] [--check]; ported: " + string.Join(", ", All.Select(g => g.Name)));
            return 2;
        }
        var gens = name.Equals("all", StringComparison.OrdinalIgnoreCase) ? All : Find(name) is { } g ? [g] : [];
        if (gens.Length == 0)
        {
            Say($"--gen-parts: no generator {name}; ported: " + string.Join(", ", All.Select(x => x.Name)));
            return 2;
        }
        var outRoot = Arg("--out") is { } od ? Path.GetFullPath(od) : root;
        var bad = 0;
        var firstShown = false;
        foreach (var gen in gens)
        {
            var o = new PartOutput(root);
            PartChunky.On = PartChunky.Generators.Contains(gen.Name);
            try { gen.Make(o); }
            finally { PartChunky.On = false; }
            var have = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var folder in o.Owned)
            {
                var full = Path.Combine(outRoot, folder);
                if (!Directory.Exists(full))
                    continue;
                foreach (var f in Directory.EnumerateFiles(full, "*.json", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(outRoot, f).Replace('\\', '/');
                    if (PartOutput.Nested.Any(n => n != folder && !o.Owned.Contains(n) && rel.StartsWith(n + "/", StringComparison.Ordinal)))
                        continue;
                    have[rel] = System.IO.File.ReadAllText(f, Encoding.UTF8).Replace("\r\n", "\n"); // (a Windows checkout has CRLF files; the generators write LF)
                }
            }
            foreach (var path in o.Files.Keys)
                if (!have.ContainsKey(path) && System.IO.File.Exists(Path.Combine(outRoot, path)))
                    have[path] = System.IO.File.ReadAllText(Path.Combine(outRoot, path), Encoding.UTF8).Replace("\r\n", "\n");
            var stale = have.Keys.Where(p => !o.Files.ContainsKey(p)).Order(StringComparer.Ordinal).ToList();
            var changed = o.Files.Where(kv => !have.TryGetValue(kv.Key, out var t) || t != kv.Value).Select(kv => kv.Key).Order(StringComparer.Ordinal).ToList();
            if (check)
            {
                foreach (var p in stale)
                    Say($"stale: {p}");
                foreach (var p in changed)
                {
                    Say($"out of date: {p}");
                    if (!firstShown)
                    {
                        firstShown = true;
                        Say(FirstDifference(have.GetValueOrDefault(p), o.Files[p]));
                    }
                }
                Say($"{gen.Name}: {o.Files.Count} files; {changed.Count} out of date, {stale.Count} stale");
                bad += changed.Count + stale.Count;
                continue;
            }
            foreach (var p in stale)
                System.IO.File.Delete(Path.Combine(outRoot, p));
            foreach (var p in changed)
            {
                var full = Path.Combine(outRoot, p);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                System.IO.File.WriteAllBytes(full, new UTF8Encoding(false).GetBytes(o.Files[p]));
            }
            Say($"{gen.Name}: {o.Files.Count} files written ({changed.Count} changed, {stale.Count} removed) in {outRoot}");
            // The game reads its data from the build folder (bin/...), which a build fills from the repo: copy what changed there too,
            // so --preview-shot or --preview-construct straight after shows it without a rebuild.
            var data = Path.GetFullPath(AppFolders.Data);
            if (Arg("--out") is null && !Path.TrimEndingDirectorySeparator(data).Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(outRoot)), StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(data, "Constructs")))
            {
                foreach (var p in stale)
                    System.IO.File.Delete(Path.Combine(data, p));
                foreach (var (p, text) in o.Files) // (against the build's own copy: it can be behind the repo, after a pull)
                {
                    var full = Path.Combine(data, p);
                    if (System.IO.File.Exists(full) && System.IO.File.ReadAllText(full, Encoding.UTF8).Replace("\r\n", "\n") == text)
                        continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    System.IO.File.WriteAllBytes(full, new UTF8Encoding(false).GetBytes(text));
                }
            }
        }
        return bad;
    }

    /// <summary>"line N" with the committed line and the made one, for the first line that differs.</summary>
    public static string FirstDifference(string? have, string want)
    {
        if (have is null)
            return "  (no such file)";
        var a = have.Split('\n');
        var b = want.Split('\n');
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : "(end of file)";
            var y = i < b.Length ? b[i] : "(end of file)";
            if (x != y)
                return $"  line {i + 1}:\n    committed: {x}\n    made:      {y}";
        }
        return "  (same lines, different bytes)";
    }

    /// <summary>
    /// --gen-parts --settle-props FILE: a prop file's parts (or each prop's "parts" in a list) through <see cref="PartZFight.SettleProps"/>,
    /// printed as json.dumps(indent=2); the same as zfight.settle_props in Python, for a port of the prop generators to check against.
    /// </summary>
    private static int SettleProps(string file)
    {
        var v = PyJson.Loads(System.IO.File.ReadAllText(file, Encoding.UTF8));
        int changed = 0, left = 0;
        void One(PyDict d)
        {
            if (d.Get("parts") is List<object?> parts)
            {
                var (c, l) = PartZFight.SettleProps([.. parts.OfType<PyDict>()]);
                changed += c;
                left += l;
            }
        }
        if (v is PyDict o)
        {
            One(o);
            foreach (var kv in o)
                if (kv.Value is List<object?> list)
                    foreach (var item in list.OfType<PyDict>())
                        One(item);
        }
        Say(PyJson.Dumps(v, 2));
        Say($"settled: {changed} parts changed, {left} hits left");
        return left;
    }

    /// <summary>
    /// --gen-parts --roundtrip DIR: every .json under DIR parsed and written back with indent 2, 1 and none; the writer's own
    /// check (a Python-written file comes back byte for byte in one of them). Prints the files none matches.
    /// </summary>
    private static int RoundTrip(string dir)
    {
        int same = 0, other = 0;
        foreach (var f in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var text = System.IO.File.ReadAllText(f, Encoding.UTF8);
            object? v;
            try
            {
                v = PyJson.Loads(text);
            }
            catch (FormatException)
            {
                continue;
            }
            var body = text.EndsWith('\n') ? text[..^1] : text;
            if (PyJson.Dumps(v, 2) == body || PyJson.Dumps(v, 1) == body || PyJson.Dumps(v) == body || PyJson.Dumps(v, 2, ensureAscii: false) == body
                || v is PyDict pd && (Generators.MachineTiers.Layout(pd) == text
                    || (pd.Get("parts") ?? pd.Get("ops")) is List<object?> && (PropWriter.Lines(pd) == text || PropWriter.Head(pd) == text)))
                same++;
            else
            {
                other++;
                Say($"differs: {Path.GetRelativePath(dir, f)}");
                if (other <= 3)
                    Say(FirstDifference(body, PyJson.Dumps(v, 2)));
            }
        }
        Say($"{same} files written back byte for byte, {other} not (hand-written or another layout)");
        return 0;
    }
}
