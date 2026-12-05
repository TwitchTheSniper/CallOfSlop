using System.Numerics;

namespace CallOfSlop;

/// <summary>A row's state on the Planner Console's screens (the contract's Running, Waiting, Stuck, Idle).</summary>
public enum PlannerRowState : byte { Idle, Running, Waiting, Stuck }

/// <summary>What one network member is to the console's Lines tab.</summary>
public enum PlannerRowKind : byte { Line, Station, Oven, Machine }

/// <summary>A row of the Lines tab: a linked Line Console's line, a Building Station or a Bake Oven.</summary>
public struct PlannerLineRow
{
    public int Part;
    public PlannerRowKind Kind;
    public string Name;
    public LineRole Role, Suggested; // (a line's; a station's suggestion is Final assembly or Module, an oven's none)
    public OvenRole Oven;
    public PlannerRowState State;
    public float Busy01;
    public int Machines, Running;
    public string Text; // a short word: what it does or waits for
    public int Rigs; // an Extraction line's rigs on its Run wires (PlannerExtraction.cs)
    public float Ore; // ...the ore a second they dig, nominal (0: none over an ore body)
    public byte OreMaterial; // ...of what (the most of)
}

/// <summary>A row of the Build tree tab: a build on the network and how far it is (the core planner's tree replaces these).</summary>
public struct PlannerTreeRow
{
    public string Name;
    public int Depth, Done, Total;
    public PlannerRowState State;
    public string Text;
}

/// <summary>A row of the Jobs tab: a member machine, what it is doing and its head order.</summary>
public struct PlannerJobRow
{
    public int Part;
    public string Name;
    public LineState State;
    public string Word;
    public int Made, Count; // its head order (Count 0: none)
}

/// <summary>A row of the Network tab: a member, or a planned part on the body that no planner has.</summary>
public struct PlannerNetRow
{
    public int Part;
    public string Name, Kind;
    public bool Linked, Through; // linked straight to the console; joined through a Line Console or a Station Console
}

/// <summary>A gap the works check found, with its choices (the core planner fills these; none until it runs).</summary>
public struct PlannerGapRow
{
    public string Node, Reason, Choices;
}

/// <summary>
/// What the Planner Console's screens read (contract: the project's subassembly-flow/CONTRACT.md): the in-world screen (PlannerScreen.cs)
/// and the planner's panel (UiPlanner.cs). Until the core planner's PlannerView is on main this works the rows out from what both peers
/// already hold: the network (PlannerNet), each line machine's line state, each station's job and each oven's state. The build tree is the
/// network's station builds, and there are no gaps yet (the works check comes with the core planner). The structure (members and their
/// names) is kept per console and rebuild; the live states are read again at most four times a second. A view is kept for the few
/// consoles last asked; nothing allocates once a console's view is made.
/// </summary>
public static class PlannerConsoleRows
{
    public sealed class View
    {
        public Construct? Body;
        public int Console = -1, Stamp = -1, Parts = -1;
        public double At = double.NegativeInfinity;
        public readonly PlannerLineRow[] Lines = new PlannerLineRow[64];
        public readonly PlannerTreeRow[] Tree = new PlannerTreeRow[32];
        public readonly PlannerJobRow[] Jobs = new PlannerJobRow[PlannerNet.MaxMembers];
        public readonly PlannerNetRow[] Net = new PlannerNetRow[PlannerNet.MaxMembers];
        public readonly PlannerGapRow[] Gaps = new PlannerGapRow[16];
        public int LineN, TreeN, JobN, NetN, GapN, LinkedN, UnlinkedN;
        public int Fitted, Steps; // over the network's builds
        public string Title = "";
        internal readonly int[] Members = new int[PlannerNet.MaxMembers];
        internal int MemberN;
        internal readonly int[] TextKey = new int[64]; // an Extraction line's text, made again only when its numbers change
        internal readonly byte[] OreMat = new byte[8]; // the network's ores: what its rigs dig and its smelters take
        internal readonly float[] OreIn = new float[8], OreTake = new float[8], OreGrade = new float[8];
        internal readonly int[] GapKey = new int[8];
        internal readonly bool[] OreAsked = new bool[8]; // ...a smelter's set recipe names it
        internal int GapKeyN = -1;
        internal int OreNow; // ores in the table this read
        public readonly string[] PlanText = new string[MaxPlansListed]; // pit plans near the console, on a network with an Extraction line (PitPlans.cs)
        public int PlanN;
        internal readonly long[] PlanKey = new long[MaxPlansListed];
    }

    /// <summary>The most pit plans a console's view lists, and how far from the console they count as its pit's.</summary>
    public const int MaxPlansListed = 8;
    public const float PlanReach = 400f;

    private const double Every = 0.25; // seconds between state reads
    private static readonly View[] Views = [new(), new(), new(), new(), new(), new(), new(), new()];
    private static int _next;

    /// <summary>The view of console <paramref name="console"/> on <paramref name="c"/>, its states no older than a quarter second.</summary>
    public static View Of(ConstructWorld world, Construct c, int console, double now)
    {
        View? v = null;
        foreach (var x in Views)
            if (ReferenceEquals(x.Body, c) && x.Console == console)
            {
                v = x;
                break;
            }
        if (v == null)
        {
            v = Views[_next];
            _next = (_next + 1) % Views.Length;
            v.Body = c;
            v.Console = console;
            v.Stamp = -1;
        }
        if (v.Stamp != c.RebuildStamp || v.Parts != c.PartCount)
        {
            Structure(c, console, v);
            v.At = double.NegativeInfinity;
        }
        if (now - v.At >= Every || now < v.At)
        {
            v.At = now;
            Live(world, c, v);
        }
        return v;
    }

    /// <summary>How many gaps the works check found on the console's network (its Gaps output). None until the core planner runs.</summary>
    public static float GapCount(Construct c, int console) => 0; // (the console's Gaps output: the ore gaps are a view's, read by its screens)

    // ---- The structure: members, their names and kinds, once a rebuild

    private static void Structure(Construct c, int console, View v)
    {
        v.Stamp = c.RebuildStamp;
        v.Parts = c.PartCount;
        v.MemberN = PlannerNet.Members(c, console, v.Members);
        Span<int> linked = stackalloc int[PlannerNet.MaxMembers];
        v.LinkedN = PlannerNet.Linked(c, console, linked);
        v.LineN = v.JobN = v.NetN = 0;
        Span<int> line = stackalloc int[ProductionLines.MaxListed];
        var biggest = -1;
        var biggestVol = 0f;
        for (var i = 0; i < v.LinkedN && v.LineN < v.Lines.Length; i++)
        {
            var m = linked[i];
            var d = c.DefOf(m);
            ref var r = ref v.Lines[v.LineN];
            r = new PlannerLineRow { Part = m, Name = "", Text = "" };
            if (ProductionLines.IsConsole(d))
            {
                r.Kind = PlannerRowKind.Line;
                var ln = ProductionLines.Machines(c, m, line);
                r.Machines = ln;
                r.Role = PlannerSettings.Of(c, m).LineRole;
                r.Suggested = Suggest(c, line[..ln]);
                var pn = PlannerExtraction.Pieces(c, m, line);
                for (var k = 0; k < pn; k++)
                    if (PlannerExtraction.IsRig(c.DefOf(line[k])))
                        r.Rigs++;
                r.Machines += pn;
                if (r.Rigs > 0)
                    r.Suggested = LineRole.Extraction; // (rigs on its Run wires: a pit's line)
                v.TextKey[v.LineN] = int.MinValue;
                r.Name = LineName(c, m, linked[..v.LinkedN]);
            }
            else if (d.IsBuildStation || d.Logic == CLogic.StationConsole)
            {
                var s = d.IsBuildStation ? m : ConstructStationConsole.StationOf(c, c.Parts[m].Watch);
                if (s < 0)
                    continue;
                if (RowOf(v, s) >= 0)
                    continue; // (a station linked and watched by a linked Station Console: one row)
                r.Part = s;
                r.Kind = PlannerRowKind.Station;
                r.Name = StationName(c, s);
                var size = ConstructStation.BaySize(c, s);
                var vol = size.X * size.Y * size.Z;
                if (vol > biggestVol)
                    (biggest, biggestVol) = (v.LineN, vol);
                r.Suggested = LineRole.Module;
            }
            else if (d.IsBakeOven)
            {
                r.Kind = PlannerRowKind.Oven;
                r.Name = OvenName(c, m);
                r.Oven = PlannerSettings.Of(c, m).OvenRole;
            }
            else
                continue;
            v.LineN++;
        }
        if (biggest >= 0)
            v.Lines[biggest].Suggested = LineRole.FinalAssembly; // (the biggest bay on the network: sheet 1c)
        // The Jobs tab: every member that works (a line machine, an oven), by name among its kind on the network.
        Span<int> machines = stackalloc int[PlannerNet.MaxMembers];
        var mn = 0;
        for (var i = 0; i < v.MemberN; i++)
            if (IsMachine(c.DefOf(v.Members[i])))
                machines[mn++] = v.Members[i];
        for (var i = 0; i < mn && v.JobN < v.Jobs.Length; i++)
            v.Jobs[v.JobN++] = new PlannerJobRow { Part = machines[i], Name = ProductionLines.NameOf(c, machines[..mn], i), Word = "" };
        // The Network tab: the members, then what is planned for on the body and no planner has.
        for (var i = 0; i < v.MemberN && v.NetN < v.Net.Length; i++)
        {
            var m = v.Members[i];
            v.Net[v.NetN++] = new PlannerNetRow { Part = m, Name = MemberName(c, m, v), Kind = KindOf(c.DefOf(m)), Linked = linked[..v.LinkedN].Contains(m), Through = !linked[..v.LinkedN].Contains(m) };
        }
        Span<int> loose = stackalloc int[PlannerNet.MaxMembers];
        v.UnlinkedN = PlannerNet.Unlinked(c, loose);
        for (var i = 0; i < v.UnlinkedN && v.NetN < v.Net.Length; i++)
            v.Net[v.NetN++] = new PlannerNetRow { Part = loose[i], Name = c.DefOf(loose[i]).Name, Kind = KindOf(c.DefOf(loose[i])) };
        v.Title = v.MemberN == 0 ? "PLANNER" : $"PLANNER  {v.LineN} on the network";
    }

    private static bool IsMachine(ConstructPartDef d) => d.IsExtruder || d.IsPress || d.IsLathe || d.IsAssembler || d.IsBakeOven || d.IsRefiner || d.IsRecycler;

    private static int RowOf(View v, int part)
    {
        for (var k = 0; k < v.LineN; k++)
            if (v.Lines[k].Part == part)
                return k;
        return -1;
    }

    /// <summary>The role the planner suggests for a line by what it holds (sheet 1c): a Panel Former or a Laser Cutter, a hull line; an oven, a kit line; presses and nothing bigger, a small parts cell; else a module line.</summary>
    public static LineRole Suggest(Construct c, ReadOnlySpan<int> machines)
    {
        bool former = false, oven = false, press = false, other = false;
        foreach (var m in machines)
        {
            var d = c.DefOf(m);
            if (d.IsPanelFormer || d.IsLaserCutter)
                former = true;
            else if (d.IsBakeOven)
                oven = true;
            else if (d.IsPress || d.IsLathe)
                press = true;
            else
                other = true;
        }
        return former ? LineRole.Hull : oven ? LineRole.Kit : press && !other ? LineRole.SmallParts : machines.Length == 0 ? LineRole.Auto : press ? LineRole.SmallParts : LineRole.Module;
    }

    private static readonly string[] LineNames = Enumerable.Range(0, 65).Select(n => $"Line {n}").ToArray();
    private static readonly string[] StationNames = Enumerable.Range(0, 65).Select(n => $"Building Station {n}").ToArray();
    private static readonly string[] OvenNames = Enumerable.Range(0, 65).Select(n => $"Bake Oven {n}").ToArray();

    private static string LineName(Construct c, int console, ReadOnlySpan<int> linked)
    {
        var n = 0;
        foreach (var k in linked)
        {
            if (ProductionLines.IsConsole(c.DefOf(k)))
                n++;
            if (k == console)
                break;
        }
        return n < LineNames.Length ? LineNames[n] : "Line";
    }

    private static string StationName(Construct c, int station)
    {
        var n = ConstructStationConsole.Number(c, station);
        return n > 0 && n < StationNames.Length ? StationNames[n] : "Building Station";
    }

    private static string OvenName(Construct c, int oven)
    {
        var n = 0;
        for (var k = 0; k <= oven && k < c.PartCount; k++)
            if (c.DefOf(k).IsBakeOven)
                n++;
        return n < OvenNames.Length ? OvenNames[n] : "Bake Oven";
    }

    private static string MemberName(Construct c, int m, View v)
    {
        var d = c.DefOf(m);
        var r = RowOf(v, m);
        if (r >= 0)
            return v.Lines[r].Name;
        for (var k = 0; k < v.JobN; k++)
            if (v.Jobs[k].Part == m)
                return v.Jobs[k].Name;
        return d.IsBuildStation ? StationName(c, m) : d.Name;
    }

    private static string KindOf(ConstructPartDef d) =>
        ProductionLines.IsConsole(d) ? "Line Console" : d.IsBuildStation ? "Building Station" : d.Logic == CLogic.StationConsole ? "Station Console"
        : d.IsBakeOven ? "Bake Oven" : d.IsLaserCutter ? "Laser Cutter" : d.IsPanelFormer ? "Panel Former" : d.IsExtruder ? "Extruder" : d.IsPress ? "Press"
        : d.IsLathe ? "Die Lathe" : d.IsAssembler ? "Assembler" : "Machine";

    // ---- The live states, four times a second

    private static void Live(ConstructWorld world, Construct c, View v)
    {
        var now = ConstructRender.Now;
        Span<int> line = stackalloc int[ProductionLines.MaxListed];
        v.TreeN = 0;
        v.Fitted = v.Steps = 0;
        for (var i = 0; i < v.LineN; i++)
        {
            ref var r = ref v.Lines[i];
            if (r.Part >= c.PartCount)
                continue;
            switch (r.Kind)
            {
                case PlannerRowKind.Line:
                {
                    var ln = ProductionLines.Machines(c, r.Part, line);
                    int running = 0, waiting = 0, stuck = 0;
                    for (var k = 0; k < ln; k++)
                    {
                        var s = world.StoreOf(c, line[k]) is { } st ? ProductionLines.Of(world, c, line[k], st, now) : LineState.Idle;
                        if (s == LineState.Running)
                            running++;
                        else if (s is LineState.Fault or LineState.Blocked or LineState.NoPower)
                            stuck++;
                        else if (s == LineState.Starved || ProductionLines.WaitsForOrders(world, c, line[k], s))
                            waiting++;
                    }
                    var all = ln;
                    if (r.Rigs > 0 || r.Role == LineRole.Extraction)
                        all += Pit(world, c, v, i, ref r, ref running, ref waiting, ref stuck, line);
                    r.Machines = all;
                    r.Running = running;
                    r.Busy01 = all == 0 ? 0 : (float)running / all;
                    r.State = stuck > 0 ? PlannerRowState.Stuck : running > 0 ? PlannerRowState.Running : waiting > 0 ? PlannerRowState.Waiting : PlannerRowState.Idle;
                    if (r.Rigs == 0 || all == 0)
                        r.Text = all == 0 ? "no machines on its Run wires" : stuck > 0 ? "a machine is stuck" : running > 0 ? "making" : waiting > 0 ? "waits for pieces or orders" : "idle";
                    break;
                }
                case PlannerRowKind.Station:
                {
                    var job = c.Parts[r.Part].Station;
                    r.State = job?.State switch
                    {
                        StationState.Building or StationState.Costing => job.Note.StartsWith(ConstructCraftingStall.StuckWord, StringComparison.Ordinal) ? PlannerRowState.Stuck // (asked again and nothing came: ConstructCraftingStall)
                            : job.Note.Length > 0 ? PlannerRowState.Waiting : PlannerRowState.Running,
                        StationState.Failed => PlannerRowState.Stuck,
                        _ => PlannerRowState.Idle,
                    };
                    r.Busy01 = job is { Steps: > 0 } ? (float)job.Fitted / job.Steps : 0;
                    r.Text = job?.State switch
                    {
                        StationState.Costing => "costing",
                        StationState.Building => job.Note.Length > 0 ? job.Note : "fitting",
                        StationState.Done => "done",
                        StationState.Failed => job.Note.Length > 0 ? job.Note : "failed",
                        _ => "idle",
                    };
                    if (job is { State: not StationState.Idle } && job.Name.Length > 0 && v.TreeN < v.Tree.Length)
                    {
                        v.Tree[v.TreeN++] = new PlannerTreeRow { Name = job.Name, Depth = 0, Done = job.Fitted, Total = job.Steps, State = r.State, Text = r.Name };
                        v.Fitted += job.Fitted;
                        v.Steps += job.Steps;
                    }
                    break;
                }
                case PlannerRowKind.Oven:
                {
                    var s = world.StoreOf(c, r.Part) is { } st ? ProductionLines.Of(world, c, r.Part, st, now) : LineState.Idle;
                    r.Oven = PlannerSettings.Of(c, r.Part).OvenRole;
                    r.State = s == LineState.Running ? PlannerRowState.Running : s is LineState.Fault or LineState.Blocked or LineState.NoPower ? PlannerRowState.Stuck : s == LineState.Starved ? PlannerRowState.Waiting : PlannerRowState.Idle;
                    r.Busy01 = s == LineState.Running ? 1 : 0;
                    r.Text = ProductionLines.Word(s);
                    break;
                }
            }
            if (r.Kind == PlannerRowKind.Line)
                r.Role = PlannerSettings.Of(c, r.Part).LineRole;
        }
        for (var i = 0; i < v.JobN; i++)
        {
            ref var j = ref v.Jobs[i];
            if (j.Part >= c.PartCount)
                continue;
            j.State = world.StoreOf(c, j.Part) is { } st ? ProductionLines.Of(world, c, j.Part, st, now) : LineState.Idle;
            j.Word = ProductionLines.WordOf(world, c, j.Part, j.State);
            (j.Made, j.Count) = WorkOrders.HeadOf(c.Parts[j.Part], out var head) ? (head.Made, head.Count) : (0, 0);
        }
        OreGaps(c, v);
        Plans(world, c, v);
    }

    /// <summary>
    /// The pit plans the console's Lines tab lists (pit plans brief, Sean 2026-12-02): on a network with an Extraction line, each plan within
    /// <see cref="PlanReach"/> of the console, "Pit 3: stepped pit 40 x 30 m, ...: 40% dug, 2,300 m3 left, 1,200 iron ore left". Every peer
    /// holds the plans and the server's measure (Msg.PitPlans), so the text is the same on each; it is made again only when its numbers move.
    /// </summary>
    private static void Plans(ConstructWorld world, Construct c, View v)
    {
        v.PlanN = 0;
        var pit = false;
        for (var i = 0; i < v.LineN; i++)
            pit |= v.Lines[i].Kind == PlannerRowKind.Line && (v.Lines[i].Rigs > 0 || v.Lines[i].Role == LineRole.Extraction);
        var set = world.PitPlans;
        if (!pit || set.Count == 0 || v.Console >= c.PartCount)
            return;
        var at = ConstructRender.PartCentre(c, v.Console);
        for (var k = 0; k < set.Count && v.PlanN < MaxPlansListed; k++)
        {
            ref readonly var p = ref set.Plans[k];
            if (Vector3.DistanceSquared(p.Middle, at) > (PlanReach + p.Reach) * (PlanReach + p.Reach))
                continue;
            var key = HashCode.Combine(p.Id, p.Guard, (int)MathF.Round(p.Left), (int)MathF.Round(p.Total), (int)MathF.Round(p.OreLeft), p.OreMaterial);
            var n = v.PlanN++;
            if (key != v.PlanKey[n] || v.PlanText[n] == null)
            {
                v.PlanKey[n] = key;
                v.PlanText[n] = $"{p.Name}: {p.Describe()}: {p.Progress()}{(p.Guard ? "" : " (guard off)")}";
            }
        }
    }

    /// <summary>
    /// An Extraction line's pit pieces, four times a second: each rig's state and nominal ore a second into the row and the network's ore
    /// table, the line's text when its numbers change ("2 rigs: 38 iron ore/s, 1 stalled"). Returns how many pieces it has.
    /// </summary>
    private static int Pit(ConstructWorld world, Construct c, View v, int row, ref PlannerLineRow r, ref int running, ref int waiting, ref int stuck, Span<int> line)
    {
        var n = PlannerExtraction.Pieces(c, r.Part, line);
        int rigs = 0, stalled = 0, oreN = 0, plan = -1;
        float ore = 0;
        byte mat = 0;
        for (var k = 0; k < n; k++)
        {
            var m = line[k];
            if (!PlannerExtraction.IsRig(c.DefOf(m)))
                continue;
            rigs++;
            var s = PlannerExtraction.RigState(world, c, m);
            if (s == PlannerRowState.Running)
                running++;
            else if (s == PlannerRowState.Stuck)
                (stuck, stalled) = (stuck + 1, stalled + 1);
            else
                waiting++;
            if (plan < 0 && world.PitPlans.Count > 0)
                plan = world.PitPlans.Near(ConstructRender.PartCentre(c, m), 20f); // (the pit plan the rig works: PitPlans.cs)
            var rate = PlannerExtraction.RigRate(world, c, m, out var what, out var m3);
            if (rate <= 0 || what == 0)
                continue;
            oreN++;
            if (mat == 0 || what == mat)
                (mat, ore) = (what, ore + rate);
            var at = PlannerExtraction.Slot(v.OreMat, ref v.OreNow, what);
            if (at >= 0)
            {
                v.OreIn[at] += rate;
                v.OreGrade[at] = MathF.Max(v.OreGrade[at], rate / MathF.Max(m3, 1e-6f));
            }
        }
        r.Rigs = rigs;
        r.Ore = ore;
        r.OreMaterial = mat;
        ref readonly var pp = ref world.PitPlans.Plans[Math.Max(plan, 0)];
        var key = HashCode.Combine(rigs, stalled, (int)MathF.Round(ore), mat, oreN, plan < 0 ? 0 : HashCode.Combine(pp.Id, (int)MathF.Round(pp.Left), (int)MathF.Round(pp.OreLeft)));
        if (key != v.TextKey[row])
        {
            v.TextKey[row] = key;
            var tbl = RecyclingTable.Current;
            r.Text = rigs == 0 ? "no rigs on its Run wires"
                : (rigs == 1 ? "1 rig: " : $"{rigs} rigs: ") + (mat == 0 ? "no ore body under them" : $"{ore:0} {tbl.NameOf(mat)}/s") + (stalled > 0 ? $", {stalled} stalled" : "")
                + (plan >= 0 ? $"; {pp.Name}: {pp.Progress()}" : "");
        }
        return n;
    }

    /// <summary>
    /// The Gaps tab's ore rows (the works check, design page "Gaps"): for each ore the network's rigs dig or its smelters take, when one side
    /// is short by more than a tenth, a row naming it: the mine short ("add a 6 m bucket wheel or a drill") or the smelters ("add a furnace
    /// square"). Only on a network with an Extraction line; an ore no rig digs only when a smelter's recipe is set to it. The text is made again only when the rounded numbers change.
    /// </summary>
    private static void OreGaps(Construct c, View v)
    {
        var pit = false;
        for (var i = 0; i < v.LineN; i++)
            pit |= v.Lines[i].Kind == PlannerRowKind.Line && (v.Lines[i].Rigs > 0 || v.Lines[i].Role == LineRole.Extraction);
        var n = v.OreNow;
        if (pit)
            PlannerExtraction.Takes(c, v.Members.AsSpan(0, v.MemberN), v.OreMat, v.OreTake, v.OreAsked, ref n);
        var same = n == v.GapKeyN;
        for (var k = 0; k < n; k++)
        {
            var key = HashCode.Combine(v.OreMat[k], (int)MathF.Round(v.OreIn[k]), (int)MathF.Round(v.OreTake[k]), v.OreAsked[k]);
            same &= v.GapKey[k] == key;
            v.GapKey[k] = key;
        }
        v.GapKeyN = n;
        if (!same)
        {
            v.GapN = 0;
            var tbl = RecyclingTable.Current;
            for (var k = 0; k < n && v.GapN < v.Gaps.Length; k++)
            {
                float into = v.OreIn[k], take = v.OreTake[k];
                if (MathF.Abs(into - take) <= 0.1f * MathF.Max(into, take) || into <= 0 && (take <= 0 || !v.OreAsked[k]))
                    continue; // (balanced, or an ore an Auto smelter could work that no rig digs: no gap)
                var name = tbl.NameOf(v.OreMat[k]);
                var head = $"{name} {into:0}/s in, smelters take {take:0}/s";
                v.Gaps[v.GapN++] = into < take
                    ? new PlannerGapRow { Node = name, Reason = head + (into <= 0 ? ": no rig on an Extraction line digs it" : ": the mine is short"), Choices = PlannerExtraction.Remedy(take - into, v.OreGrade[k] > 0 ? v.OreGrade[k] : BulkBelts.UnitsPerM3(v.OreMat[k])) }
                    : new PlannerGapRow { Node = name, Reason = head + (take <= 0 ? ": no smelter on the network works it" : ": the smelters are short, the stockpile fills"), Choices = take <= 0 ? "link a Smelter's line to this console" : "add a furnace square or another Smelter" };
            }
        }
        for (var k = 0; k < v.OreMat.Length; k++)
            (v.OreMat[k], v.OreIn[k], v.OreTake[k], v.OreGrade[k], v.OreAsked[k]) = (0, 0, 0, 0, false);
        v.OreNow = 0;
    }

    /// <summary>A row state's colour on the screens (the line lamps' greens and ambers).</summary>
    public static Vector3 Colour(PlannerRowState s) => s switch
    {
        PlannerRowState.Running => new Vector3(0.31f, 0.82f, 0.48f),
        PlannerRowState.Waiting => new Vector3(0.96f, 0.72f, 0.24f),
        PlannerRowState.Stuck => new Vector3(0.91f, 0.31f, 0.26f),
        _ => new Vector3(0.56f, 0.62f, 0.66f),
    };

    public static string Word(PlannerRowState s) => s switch
    {
        PlannerRowState.Running => "Running",
        PlannerRowState.Waiting => "Waiting",
        PlannerRowState.Stuck => "Stuck",
        _ => "Idle",
    };

    /// <summary>A line's role as the screens say it: its own, or the planner's suggestion after "Auto:".</summary>
    public static string RoleText(in PlannerLineRow r) => r.Kind switch
    {
        PlannerRowKind.Line => r.Role != LineRole.Auto ? PlannerSettings.Name(r.Role) : AutoText[(int)r.Suggested],
        PlannerRowKind.Station => r.Suggested == LineRole.FinalAssembly ? "Final assembly" : "Module station",
        PlannerRowKind.Oven => OvenText[(int)r.Oven],
        _ => "",
    };

    private static readonly string[] AutoText = Enumerable.Range(0, 7).Select(k => k == 0 ? "Auto" : "Auto: " + PlannerSettings.Name((LineRole)k)).ToArray();
    private static readonly string[] OvenText = Enumerable.Range(0, 3).Select(k => "Oven: " + PlannerSettings.Name((OvenRole)k)).ToArray();
}
