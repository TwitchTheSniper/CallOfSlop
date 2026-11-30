using CallOfSlop.VehicleKit;
using System.Text;

namespace CallOfSlop;

/// <summary>
/// <c>--plan-check SITE --build NAME [--dies] [--no-modules] [--tree FILE]</c> (subassembly flow redesign, step 1): the site spawned
/// headless, its main Building Station costs the blueprint (for each step's fit rank), then the ship's build tree is made and checked
/// against the works: what each node is made by, the proposed modules, the lines and their suggested roles, the gaps with their choices
/// and a rough time with its bottleneck. Changes nothing in play. Prints a summary; <c>--tree FILE</c> writes the whole tree.
/// </summary>
public static class PlanCheck
{
    public static int Cli(string site, string[] args)
    {
        string? Arg(string name) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var build = Arg("--build") ?? "";
        if (ConstructBuild.FindBlueprint(site) is not { } sitePrint)
        {
            Console.WriteLine($"--plan-check: no blueprint named \"{site}\"");
            return 1;
        }
        if (ConstructStation.Find(build) is not { } target)
        {
            Console.WriteLine($"--plan-check: no blueprint named \"{build}\" (--build NAME)");
            return 1;
        }
        var place = VehicleDriveCheck.Place(1);
        BakeKits.Warm();
        var w = new ConstructWorld { CreativeRecycling = true };
        var q = new SelfTest.DriveWorld();
        var job = new ConstructBuild.GroundJob(w, sitePrint, null);
        while (!job.Step(2))
        {
        }
        Construct c;
        using (place.In())
            c = job.Join(System.Numerics.Vector3.Zero, 0, out var why) ?? throw new InvalidOperationException($"{sitePrint.Name} doesn't build: {why}");
        if (args.Contains("--dies"))
            Console.WriteLine($"  dies: {ConstructLifters.StockDieWalls(w, c)} set on the Die Walls");
        c.Rebuild();
        RollerRuns.Sync(w, c);
        var works = WorksModel.Of(c);
        Console.WriteLine($"{sitePrint.Name}: {c.PartCount} parts; {works.Machines.Count} machines, {works.Stations.Count} Building Stations, {works.Lines.Count} lines");
        if (works.MainStation < 0)
        {
            Console.WriteLine("  no Building Station with a bay of its own (one that doesn't roll onto an oven): nothing to build at");
            return 1;
        }
        // The main station costs it, as a Start does: each step's rank in its build order.
        int[]? rank = null;
        string? refused;
        using (place.In())
            refused = ConstructStation.Start(w, c, works.MainStation, target.Name, 1);
        if (refused != null)
            Console.WriteLine($"  the main station refused it ({refused}): steps ranked by number");
        else
            using (place.In())
                for (var k = 0; k < 120 * World.TickRate; k++)
                {
                    w.Step(q, World.TickDt);
                    if (c.Parts[works.MainStation].Station is { StepRank.Length: > 0 } sj && sj.StepRank.Length == target.Steps.Count)
                    {
                        rank = (int[])sj.StepRank.Clone();
                        Console.WriteLine($"  costed in {k / (float)World.TickRate:0.0} s of game time");
                        break;
                    }
                }
        // The works settles first (--settle S, default 20 s): its bins fill, as a works that has run a while has, so the machines' own
        // refusals judge what they are fed, not an empty start.
        var settle = int.TryParse(Arg("--settle"), out var st) ? st : 20;
        using (place.In())
            for (var k = 0; k < settle * World.TickRate; k++)
                w.Step(q, World.TickDt);
        var tree = BuildTreeMaker.Make(target, rank, !args.Contains("--no-modules"));
        var chk = WorksCheck.Run(w, c, works, tree);
        Print(tree, chk, works, c);
        if (Arg("--tree") is { } file)
        {
            File.WriteAllText(file, TreeText(tree, chk));
            Console.WriteLine($"  tree written to {file}");
        }
        return chk.Gaps.Count;
    }

    private static void Print(BuildTree tree, WorksCheck chk, WorksModel works, Construct c)
    {
        var byKind = new int[Enum.GetValues<NodeKind>().Length];
        for (var i = 0; i < tree.Nodes.Length; i++)
            byKind[(int)tree.Nodes[i].Kind] += tree.Total(i);
        Console.WriteLine($"Build tree: {tree.Name}, {tree.Steps} steps; {byKind[1]} modules, {byKind[2]} kits, {byKind[3]} parts, {byKind[4]} pieces (counts for the whole ship)");
        foreach (var note in tree.Notes.Distinct().Take(10))
            Console.WriteLine($"  note: {note}");
        // Modules proposed (Sean 2026-11-30: the console proposes, the player edits).
        foreach (var k in tree.ChildrenOf(tree.Root).ToArray().Select((n, i) => (n, i: tree.Nodes[tree.Root].FirstChild + i)).Where(x => x.n.Kind == NodeKind.Module))
            Console.WriteLine($"  module: {k.n.Name}, {k.n.ChildCount} steps, {k.n.MassKg / 1000f:0.0} t, need rank {k.n.NeedRank}");
        Console.WriteLine($"  module lines (stations off the main one, no oven): {chk.ModuleStations.Length}");
        // The lines and their suggested roles (sheet 1c).
        foreach (var l in works.Lines)
            Console.WriteLine($"  line: console {l.Console}, {l.Machines.Length} machines{(l.End >= 0 ? $", ends at station {l.End}" : "")}: {l.SuggestedRole}");
        // Load per maker kind.
        Console.WriteLine("Load (rough, PlanTimes):");
        foreach (var (kind, secs) in chk.Load.OrderByDescending(x => x.Value / Math.Max(1, chk.MachinesOf.GetValueOrDefault(x.Key))))
        {
            var m = chk.MachinesOf.GetValueOrDefault(kind);
            Console.WriteLine($"  {WorksCheck.Label(kind),-16} {WorksCheck.Time(secs),10} of work on {m} machine(s): {(m > 0 ? WorksCheck.Time(secs / m) : "none")}");
        }
        Console.WriteLine($"  estimate {WorksCheck.Time(chk.EstimateSeconds)}, bottleneck {WorksCheck.Label(chk.Bottleneck)}");
        // The ship's kits by the ovens that take them (which kits only the small lines can bake), with their total bake work.
        var byOvens = new Dictionary<string, (int Kinds, int Count, float Secs)>();
        var seenKit = new HashSet<string>();
        for (var i = 0; i < tree.Nodes.Length; i++)
            if (tree.Nodes[i].Maker == MakerKind.BakeOven && seenKit.Add(tree.Nodes[i].Name))
            {
                var key = string.Join(",", chk.MakersOf[i].OrderBy(x => x));
                var total = 0;
                var secs = 0f;
                for (var k = 0; k < tree.Nodes.Length; k++)
                    if (tree.Nodes[k].Maker == MakerKind.BakeOven && tree.Nodes[k].Name == tree.Nodes[i].Name)
                    {
                        total += tree.Total(k);
                        secs += tree.Nodes[k].Seconds * tree.Total(k);
                    }
                var g = byOvens.GetValueOrDefault(key);
                byOvens[key] = (g.Kinds + 1, g.Count + total, g.Secs + secs);
            }
        foreach (var (key, g) in byOvens.OrderByDescending(e => e.Value.Secs))
            Console.WriteLine($"  kits taken by ovens [{key}]: {g.Kinds} kinds, {g.Count} kits, {WorksCheck.Time(g.Secs)}");
        // Each machine: the kinds of node it takes and their work (seconds, the whole ship), and how many of those only it takes.
        foreach (var m in works.Machines)
        {
            int kinds = 0, only = 0;
            var secs = 0f;
            var seen = new HashSet<string>();
            for (var i = 0; i < tree.Nodes.Length; i++)
                if (chk.MakersOf[i].Contains(m.Part))
                {
                    secs += tree.Nodes[i].Seconds * tree.Total(i);
                    if (seen.Add(ConstructCrafting.NameOf(tree.Nodes[i].Order)))
                    {
                        kinds++;
                        if (chk.MakersOf[i].Length == 1)
                            only++;
                    }
                }
            Console.WriteLine($"  machine {m.Name} {m.Part} at {m.Pos.X:0},{m.Pos.Z:0}: takes {kinds} kinds ({only} only it), {WorksCheck.Time(secs)} of the ship's work if it took all");
        }
        Console.WriteLine($"Gaps: {chk.Gaps.Count}");
        foreach (var g in chk.Gaps.OrderBy(g => tree.Nodes[g.Node].NeedRank))
        {
            ref readonly var n = ref tree.Nodes[g.Node];
            var parent = n.Parent >= 0 ? tree.Nodes[n.Parent].Name : "";
            Console.WriteLine($"  GAP {n.Name} x{g.Needed} ({WorksCheck.Label(n.Maker)}, rank {n.NeedRank}{(parent != "" ? $", for {parent}" : "")}): {g.Reason}");
            Console.WriteLine($"      choices: {string.Join(" | ", g.Choices.Select(x => x.Available ? x.Label : $"({x.Label}: {x.WhyNot})"))}");
        }
    }

    private static string TreeText(BuildTree tree, WorksCheck chk)
    {
        var sb = new StringBuilder();
        void Walk(int i, int depth)
        {
            ref readonly var n = ref tree.Nodes[i];
            sb.Append(' ', depth * 2).Append($"{n.Kind} {n.Name} x{n.Count} rank {n.NeedRank} [{WorksCheck.Label(n.Maker)}: {chk.MakersOf[i].Length} machine(s)]");
            if (n.Kind != NodeKind.Ship && n.Kind != NodeKind.Module && chk.MakersOf[i].Length == 0)
                sb.Append(" GAP");
            sb.Append('\n');
            for (var k = 0; k < n.ChildCount; k++)
                Walk(n.FirstChild + k, depth + 1);
        }
        Walk(tree.Root, 0);
        return sb.ToString();
    }
}
