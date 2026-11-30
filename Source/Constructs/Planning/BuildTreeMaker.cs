using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Makes a ship's <see cref="BuildTree"/> from its blueprint (subassembly flow redesign, step 1): each step is a node under the ship (or
/// under a proposed module), and each step's part is opened down to what makes it, by the same rules the station's orders follow today
/// (<see cref="ConstructStation.OrderFor"/>): a kit baked from extrusions and components, a pressed part and its blank and bay 2 kit, a
/// formed or cut panel and its blank, an extruded piece. Pure: reads part data and the bake kits, never a world.
/// </summary>
public static class BuildTreeMaker
{
    public const int MaxDepth = 8; // part levels under a step (a kit's component that is itself pressed from a blank...)
    public const int MinModuleSteps = 4; // a module pays for its big fit only from four parts (the second opinion's rule)
    public const int MaxModuleSteps = 64;

    private sealed class Tmp
    {
        public NodeKind Kind;
        public string Name = "";
        public int Count = 1, Rank, Step = -1;
        public MakerKind Maker;
        public float Seconds, Mass;
        public Vector3 Size;
        public WorkOrder Order;
        public ushort Def = ConstructParts.None;
        public readonly List<Tmp> Kids = new();
    }

    /// <summary>
    /// The tree for <paramref name="bp"/>. <paramref name="rank"/>: each step's fit rank at the main station (its build order, lower
    /// sooner); null ranks steps by their number. <paramref name="modules"/>: propose modules (single-join groups of steps).
    /// </summary>
    public static BuildTree Make(ConstructBuild.Blueprint bp, int[]? rank, bool modules)
    {
        var tree = new BuildTree { Name = bp.Name, Steps = bp.Steps.Count };
        var n = bp.Steps.Count;
        var root = new Tmp { Kind = NodeKind.Ship, Name = bp.Name, Maker = MakerKind.Station };
        var stepNode = new Tmp[n];
        for (var s = 0; s < n; s++)
        {
            var r = rank != null && s < rank.Length ? rank[s] : s;
            var d = ConstructParts.Find(bp.Steps[s].Part);
            Tmp t;
            if (d == null)
            {
                t = new Tmp { Kind = NodeKind.Part, Name = bp.Steps[s].Part, Maker = MakerKind.None };
                tree.Notes.Add($"step {s}: no part named \"{bp.Steps[s].Part}\"");
            }
            else
                t = Open(d, 1, r, 0, tree.Notes);
            t.Step = s;
            t.Rank = r;
            stepNode[s] = t;
        }
        var inModule = new int[n];
        Array.Fill(inModule, -1);
        var mods = modules ? ProposeModules(bp, rank) : [];
        for (var m = 0; m < mods.Count; m++)
        {
            var steps = mods[m];
            var head = ConstructParts.Find(bp.Steps[steps[0]].Part);
            var mod = new Tmp { Kind = NodeKind.Module, Name = $"{head?.Name ?? "Module"} module", Maker = MakerKind.Station, Rank = int.MaxValue };
            foreach (var s in steps)
            {
                inModule[s] = m;
                mod.Kids.Add(stepNode[s]);
                mod.Rank = Math.Min(mod.Rank, stepNode[s].Rank);
                mod.Mass += stepNode[s].Mass;
                mod.Seconds += PlanTimes.FitStep;
            }
            root.Kids.Add(mod);
        }
        for (var s = 0; s < n; s++)
            if (inModule[s] < 0)
            {
                root.Kids.Add(stepNode[s]);
                root.Mass += stepNode[s].Mass;
            }
        root.Rank = 0;
        root.Seconds = n * PlanTimes.FitStep;
        Flatten(tree, root);
        return tree;
    }

    /// <summary>The tree of one part (its node the root, opened down to what makes it): a kit's work, for the planner's oven choice.</summary>
    public static BuildTree ForPart(ConstructPartDef d)
    {
        var tree = new BuildTree { Name = d.Name, Steps = 0 };
        Flatten(tree, Open(d, 1, 0, 0, tree.Notes));
        return tree;
    }

    // A part opened down to what makes it: count of it, at rank r.
    private static Tmp Open(ConstructPartDef d, int count, int r, int depth, List<string> notes)
    {
        var t = new Tmp
        {
            Name = d.Name, Count = count, Rank = r, Def = (ushort)d.Id, Mass = d.Mass, Size = d.BoundsMax - d.BoundsMin,
            Order = ConstructStation.OrderFor(d, 1),
        };
        if (depth > MaxDepth)
        {
            t.Kind = NodeKind.Part;
            notes.Add($"{d.Name}: deeper than {MaxDepth} levels, not opened");
            return t;
        }
        var o = t.Order;
        if (ConstructStation.IsLaid(d))
        {
            // (a dress subpart: the station lays it from its linked stock as it goes on, ConstructStation.Dress.cs; no machine makes it)
            t.Kind = NodeKind.Part;
            t.Maker = MakerKind.Station;
            t.Seconds = PlanTimes.FitStep;
            return t;
        }
        if (o.IsPiece)
        {
            t.Kind = NodeKind.Piece;
            t.Maker = o.Key.Shape is ExShape.Wheel or ExShape.Fan or ExShape.Blade or ExShape.Wing ? MakerKind.GrowFormer : MakerKind.Extruder;
            t.Seconds = PlanTimes.PieceSetup + o.Key.L / 100f / PlanTimes.ExtrudeMps;
            return t;
        }
        t.Kind = NodeKind.Part;
        if (o.Name != null && HullLoft.IsCutName(o.Name))
        {
            t.Maker = MakerKind.LaserCutter;
            t.Seconds = PlanTimes.Cut;
            if (ConstructLaserCutter.JobOf(o.Name) is { BlankDef: { } blank })
                Add(t, blank, 1, r, depth, notes);
            else
                notes.Add($"{d.Name}: its cut's blank isn't known");
            return t;
        }
        if (o.Name != null && HullLoft.IsFormedName(o.Name))
        {
            t.Maker = MakerKind.PanelFormer;
            t.Seconds = PlanTimes.Form;
            if (ConstructPanelFormer.BlankFor(d) is { W: > 0 } key && Extrusion.Def(key) is { } blank)
                Add(t, blank, 1, r, depth, notes);
            return t;
        }
        if (o.IsSub || o.IsSkin || BakeKits.Has(d) && BakeKits.OffAssembler(d) && !o.IsPressed)
        {
            t.Kind = NodeKind.Kit;
            t.Maker = MakerKind.BakeOven;
            if (BakeKits.KitOf(d) is not { } kit)
            {
                t.Seconds = PlanTimes.Bake;
                notes.Add($"{d.Name}: an oven's part with no kit");
                return t;
            }
            // Pieces of one kind are one node with their count (a kit's six identical angles).
            var kinds = new Dictionary<string, (ConstructPartDef Def, int N)>(StringComparer.Ordinal);
            foreach (var p in kit)
                if (p.Def is { } pd)
                    kinds[p.PartName] = kinds.TryGetValue(p.PartName, out var k) ? (pd, k.N + 1) : (pd, 1);
                else
                    notes.Add($"{d.Name}: kit piece \"{p.PartName}\" isn't a part");
            foreach (var (_, (pd, k)) in kinds)
                Add(t, pd, k, r, depth, notes);
            t.Seconds = PlanTimes.Bake + kit.Length * PlanTimes.LayPiece;
            return t;
        }
        var key2 = Pressed.IsName(d.Name) ? d.Name : PressTable.Current.PresetKeyOf(d);
        if (key2 != null && Pressed.SpecOf(key2) is { } spec)
        {
            t.Maker = MakerKind.Press;
            t.Seconds = PlanTimes.PressStroke;
            if (Extrusion.Def(spec.Blank) is { } blank)
                Add(t, blank, 1, r, depth, notes);
            if (spec.Pattern.Bay2 is { Part: { } kitPart } && Pressed.Bay2For(spec.Pattern, spec.Blank) is var each and > 0)
                Add(t, kitPart, each, r, depth, notes);
            return t;
        }
        // An Assembler's part (hand items, giant parts, production machines: BakeKits.Bootstrap), or one nothing makes.
        t.Maker = MakerKind.Assembler;
        t.Seconds = PlanTimes.Assemble;
        return t;
    }

    private static void Add(Tmp t, ConstructPartDef d, int count, int r, int depth, List<string> notes)
    {
        var k = Open(d, count, r, depth + 1, notes);
        t.Kids.Add(k);
    }

    /// <summary>
    /// Proposed modules: the steps under one step of the blueprint's tree (its "on" links) that join the rest only through that step's
    /// own link, from <see cref="MinModuleSteps"/> to <see cref="MaxModuleSteps"/> steps, headed by a fitting (not a frame or panel: those are
    /// the hull and decks, built at the main station), never holding a keel piece (rank 0). Highest such group wins; each as step lists.
    /// </summary>
    public static List<int[]> ProposeModules(ConstructBuild.Blueprint bp, int[]? rank)
    {
        var n = bp.Steps.Count;
        var kids = new List<int>[n];
        for (var s = 0; s < n; s++)
            kids[s] = new List<int>();
        for (var s = 1; s < n; s++)
            if (bp.Steps[s].On is var on and >= 0 && on < s)
                kids[on].Add(s);
        var size = new int[n];
        for (var s = n - 1; s >= 0; s--) // (every descendant is later than its head: one walk from the end)
        {
            size[s] = 1;
            foreach (var k in kids[s])
                size[s] += size[k];
        }
        var inSub = new bool[n];
        var taken = new bool[n];
        var result = new List<int[]>();
        for (var s = 1; s < n; s++)
        {
            if (taken[s] || size[s] < MinModuleSteps || size[s] > MaxModuleSteps)
                continue;
            if (ConstructParts.Find(bp.Steps[s].Part) is not { } d || d.Role is PartRole.Frame or PartRole.Panel)
                continue;
            var members = new List<int>();
            Collect(s, kids, members);
            if (rank != null && members.Any(m => m < rank.Length && rank[m] == 0))
                continue;
            foreach (var m in members)
                inSub[m] = true;
            var joins = 0;
            foreach (var m in members)
            {
                if (m < bp.StepAlso.Count && bp.StepAlso[m] is { } also)
                    foreach (var a in also)
                        if (a.On >= 0 && !inSub[a.On])
                            joins++;
            }
            // Another step outside naming one inside as its "also" ties it too.
            for (var o = 0; o < n && joins == 0; o++)
                if (!inSub[o] && o < bp.StepAlso.Count && bp.StepAlso[o] is { } also2)
                    foreach (var a in also2)
                        if (a.On >= 0 && inSub[a.On])
                            joins++;
            foreach (var m in members)
                inSub[m] = false;
            if (joins > 0)
                continue;
            members.Sort();
            foreach (var m in members)
                taken[m] = true;
            result.Add(members.ToArray());
        }
        return result;
    }

    private static void Collect(int s, List<int>[] kids, List<int> into)
    {
        into.Add(s);
        foreach (var k in kids[s])
            Collect(k, kids, into);
    }

    // Lays the tree out breadth first, so each node's children are contiguous.
    private static void Flatten(BuildTree tree, Tmp root)
    {
        var order = new List<(Tmp T, int Parent)> { (root, -1) };
        var nodes = new List<TreeNode>();
        for (var i = 0; i < order.Count; i++)
        {
            var (t, parent) = order[i];
            nodes.Add(new TreeNode
            {
                Kind = t.Kind, Name = t.Name, Parent = parent, Count = t.Count, NeedRank = t.Rank, Maker = t.Maker, Seconds = t.Seconds,
                MassKg = t.Mass, Size = t.Size, Step = t.Step, Order = t.Order, Def = t.Def,
                FirstChild = order.Count, ChildCount = t.Kids.Count,
            });
            foreach (var k in t.Kids)
                order.Add((k, i));
        }
        tree.Nodes = nodes.ToArray();
        tree.Root = 0;
    }
}
