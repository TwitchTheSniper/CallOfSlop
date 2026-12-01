namespace CallOfSlop;

/// <summary>
/// What a picture on the Planner Console's panel shows (Sean, 2026-12-01: "a graphic showing which part the lines are trying to make"): a
/// part by its def (an atlas tile, or a made part's pooled tile: SandboxTiles.TryGetPart), or a blueprint by its atlas slot. Worked out only
/// when what it shows changes (a station's job name, a machine's head order), never every frame.
/// </summary>
public struct PlannerPic
{
    public ushort Def; // the part shown (ConstructParts.None: none)
    public int Slot; // a blueprint's atlas slot instead (-1: none)
    public string Name; // as the panel says it (a formed panel's or a long name's label)
    public string Full; // the part's own name (what a station's note and a kit's job name say)
    internal string? KeyName; // (the job name it was worked out from)
    internal WorkOrder KeyOrder; // (...or the head order)
    internal bool KeyIsOrder;

    public readonly bool Any => Slot >= 0 || Def != ConstructParts.None;

    /// <summary>A station's job, by its blueprint's name: a shipped blueprint's tile, else a kit's part ("X kit", "X split kit"), else a part by that name.</summary>
    public void OfName(string name)
    {
        if (!KeyIsOrder && KeyName != null && KeyName == name)
            return;
        (KeyName, KeyIsOrder, Name, Full, Def, Slot) = (name, false, HullLoft.PanelLabel(name), name, ConstructParts.None, -1);
        if (name.Length == 0)
            return;
        var bps = ConstructBuild.Blueprints;
        for (var k = 0; k < bps.Count; k++)
            if (bps[k].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                Slot = SandboxTiles.SlotOf(SandboxTiles.Kind.Blueprint, k);
                return;
            }
        if (ConstructParts.Find(PlannerPartView.PartOfJob(name)) is { } d)
            Def = d.Id;
    }

    /// <summary>A machine's order: the part it makes.</summary>
    public void OfOrder(in WorkOrder o)
    {
        if (KeyIsOrder && KeyOrder.Part == o.Part && KeyOrder.Key == o.Key && KeyOrder.Name == o.Name)
            return;
        (KeyOrder, KeyIsOrder, KeyName, Slot) = (o, true, null, -1);
        var d = ConstructCrafting.DefOf(o);
        Def = d?.Id ?? ConstructParts.None;
        Full = d?.Name ?? ConstructCrafting.NameOf(o);
        Name = HullLoft.PanelLabel(Full);
    }

    /// <summary>A part by its def.</summary>
    public void OfDef(ushort def)
    {
        Clear();
        Def = def;
        Full = ConstructParts.Get(def)?.Name ?? "a part this build doesn't have";
        Name = HullLoft.PanelLabel(Full);
    }

    public void Clear() => (KeyName, KeyIsOrder, Name, Full, Def, Slot) = (null, false, "", "", ConstructParts.None, -1);
}

/// <summary>How a piece of the part a line makes stands, worst first as the panel sorts them.</summary>
public enum PieceState : byte
{
    Named, // the station's note names it: what it waits for now
    Waiting, // asked, and nothing makes it yet (held, or no machine has it)
    Queued, // in a machine's queue behind other orders
    Making, // a machine's head order, and that machine running
    Coming, // made, riding to the hold or its pick pad
    Ready, // in the hold
    Later, // not asked yet (its parent isn't in place)
    Fitted, // all of them fitted
}

/// <summary>A row of the drill-in: a piece of the part (a station's kind of part, an oven's order, a line machine's head order) and who makes it.</summary>
public struct PlannerPieceRow
{
    public PlannerPic Pic;
    public int Need, Fitted, Have, Coming; // needed; fitted (made, for a machine's order); in the hold; riding
    public PieceState State;
    public int Maker; // the part making it (-1: none known)
    public string MakerName, Text;
    public bool Drill; // Maker is a station, oven or line on the network: the panel can open it
}

/// <summary>
/// The Planner Console's drill-in (Sean, 2026-12-01): for one row of the Lines tab, the part it is trying to make and its pieces, each with
/// the station or machine making it and whether it is waited for. A station's pieces are its blueprint's kinds, counted fitted on its build,
/// joined with its craft orders (what is asked, of which machine, how far it has come); an oven's are its queue; a line's are its machines'
/// head orders. It reads what both peers hold (the station job, its craft orders' state, Got and Where, order queues, the build's parts),
/// so a joined client sees what the host sees (a craft order's riding count and its cancelled mark stay on the server: a client reads its
/// state alone). Worked out at most twice a second while the panel shows it; it never changes the planner's orders. Its part index is
/// stamped with the body's rebuild: after a rebuild (parts may be renumbered) it finds its row again by name and kind, or closes.
/// </summary>
public sealed class PlannerPartView
{
    public const int MaxRows = 160;
    private const double Every = 0.5;

    public Construct? Body;
    public int Part = -1;
    public PlannerRowKind Kind;
    public double At = double.NegativeInfinity;
    public PlannerPic Pic;
    public string Title = "", Sub = "", Waits = "";
    public int Done, Total;
    public readonly PlannerPieceRow[] Rows = new PlannerPieceRow[MaxRows];
    public int RowN, WaitN;
    private int _stamp;
    private string? _name; // (its row's name when opened: how it is found again after a rebuild)
    private PlannerPieceRow _spill; // (a kind past MaxRows: counted here, not shown)
    private string? _spilledFor;

    // A station's blueprint's kinds, worked out once per job name.
    private string? _bpName;
    private readonly ushort[] _bpDef = new ushort[MaxRows];
    private readonly int[] _bpNeed = new int[MaxRows];
    private int _bpN;
    private readonly int[] _order = new int[MaxRows];
    private readonly PlannerPieceRow[] _sorted = new PlannerPieceRow[MaxRows];

    /// <summary>The part a kit job makes: "X kit" and "X split kit" are X's; any other name is itself.</summary>
    public static string PartOfJob(string name) =>
        name.EndsWith(BakeKits.SplitSuffix, StringComparison.OrdinalIgnoreCase) ? name[..^BakeKits.SplitSuffix.Length]
        : name.EndsWith(BakeKits.KitSuffix, StringComparison.OrdinalIgnoreCase) ? name[..^BakeKits.KitSuffix.Length] : name;

    public void Open(Construct c, int part, PlannerRowKind kind)
    {
        (Body, Part, Kind, At, _stamp, _name) = (c, part, kind, double.NegativeInfinity, c.RebuildStamp, null);
        Pic.Clear();
        RowN = WaitN = 0;
    }

    /// <summary>Works the view out again when it is half a second old (or the body changed). False: the row is gone.</summary>
    public bool Refresh(ConstructWorld world, Construct c, PlannerConsoleRows.View v, double now)
    {
        if (!ReferenceEquals(Body, c) || Part < 0 || Part >= c.PartCount)
            return false;
        _name ??= NameOf(c, v, Part);
        if (c.RebuildStamp != _stamp && !FindAgain(c, v))
            return false; // (a rebuild renumbered the parts and its row is gone: the drill-in closes rather than show another part)
        if (now - At < Every && now >= At)
            return true;
        At = now;
        RowN = WaitN = 0;
        Done = Total = 0;
        Sub = Waits = "";
        switch (Kind)
        {
            case PlannerRowKind.Station:
                Station(world, c, v);
                break;
            case PlannerRowKind.Oven:
                Oven(world, c, v);
                break;
            default:
                Line(world, c, v);
                break;
        }
        Sort();
        WaitText();
        return true;
    }

    /// <summary>After a rebuild: the row by its name and kind (the view's rows are already the new body's), else the same part if it is still that.</summary>
    private bool FindAgain(Construct c, PlannerConsoleRows.View v)
    {
        _stamp = c.RebuildStamp;
        At = double.NegativeInfinity;
        for (var k = 0; k < v.LineN; k++)
            if (v.Lines[k].Kind == Kind && v.Lines[k].Name == _name)
            {
                Part = v.Lines[k].Part;
                return Part < c.PartCount;
            }
        return KindOf(c, v, Part) == Kind && NameOf(c, v, Part) == _name;
    }

    // ---- A Building Station: its blueprint's kinds, fitted on its build, joined with its craft orders

    private void Station(ConstructWorld world, Construct c, PlannerConsoleRows.View v)
    {
        Title = NameOf(c, v, Part);
        var job = c.Parts[Part].Station;
        if (job == null || job.State == StationState.Idle || job.Name.Length == 0)
        {
            Pic.Clear();
            Sub = "idle: no build in its bay";
            return;
        }
        Pic.OfName(job.Name);
        (Done, Total) = (job.Fitted, job.Steps);
        Sub = job.Note.Length > 0 ? job.Note : job.State == StationState.Done ? "done" : "fitting";
        Kinds(job.Name);
        for (var k = 0; k < _bpN; k++)
            Add(_bpDef[k]).Need += _bpNeed[k];
        if (job.Body != 0 && world.Get(job.Body) is { } b)
            for (var i = 0; i < b.PartCount; i++)
                Add(b.DefOf(i).Id).Fitted++;
        if (c.Parts[Part].Craft is { } q)
            for (var k = 0; k < q.Count; k++)
            {
                ref readonly var o = ref q.Items[k];
                if (o.Done || o.Cancelled || ConstructCrafting.DefOf(o.What) is not { } d)
                    continue;
                ref var r = ref Add(d.Id);
                r.Have += o.Got;
                if (o.State == CraftState.Riding)
                    r.Coming += Math.Max(0, o.What.Count - o.Got); // (Sent stays on the server: a riding order's rest is on its way)
                var s = o.State switch
                {
                    CraftState.InTray => PieceState.Ready,
                    CraftState.Riding or CraftState.Fetching => PieceState.Coming,
                    CraftState.Queued => Running(world, c, o.Where, d) ? PieceState.Making : PieceState.Queued,
                    _ => PieceState.Waiting,
                };
                if (s < r.State || r.State == PieceState.Later)
                {
                    r.State = s;
                    if (o.Where < c.PartCount)
                        r.Maker = o.Where;
                    r.Text = o.State is CraftState.Held or CraftState.Collect || o.State == CraftState.Queued && !string.IsNullOrEmpty(o.Note) ? ConstructCrafting.StateText(c, o) : "";
                }
                if (r.Need < r.Fitted + o.What.Count)
                    r.Need = r.Fitted + o.What.Count; // (a kind the blueprint's steps don't name here: a design's or a dress part)
            }
        for (var k = 0; k < RowN; k++)
        {
            ref var r = ref Rows[k];
            if (r.Need > 0 && r.Fitted >= r.Need)
                r.State = PieceState.Fitted;
            else if (r.State is not PieceState.Fitted and not PieceState.Ready && r.Pic.Full.Length > 0 && job.Note.Contains(r.Pic.Full, StringComparison.Ordinal))
                r.State = PieceState.Named;
            Maker(c, v, ref r);
        }
    }

    /// <summary>The blueprint's steps as kinds and counts (once per job name; a blueprint this peer can't find has none: its craft orders and build still show).</summary>
    private void Kinds(string name)
    {
        if (_bpName == name)
            return;
        _bpName = name;
        _bpN = 0;
        if (ConstructStation.Find(name) is not { } bp)
            return;
        foreach (var s in bp.Steps)
        {
            if (ConstructParts.Find(s.Part) is not { } d)
                continue;
            var k = 0;
            while (k < _bpN && _bpDef[k] != d.Id)
                k++;
            if (k == _bpN)
            {
                if (_bpN == MaxRows)
                    continue;
                (_bpDef[k], _bpNeed[k]) = (d.Id, 0);
                _bpN++;
            }
            _bpNeed[k]++;
        }
    }

    /// <summary>The row of a kind (made when new; the last row stands in once the list is full).</summary>
    private ref PlannerPieceRow Add(ushort def)
    {
        for (var k = 0; k < RowN; k++)
            if (Rows[k].Pic.Def == def)
                return ref Rows[k];
        if (RowN == MaxRows)
        {
            if (_spilledFor != Title)
            {
                _spilledFor = Title;
                Console.WriteLine($"[planner] {Title}: more than {MaxRows} kinds of piece; the rest aren't listed in its drill-in");
            }
            _spill = new PlannerPieceRow { MakerName = "", Text = "", Maker = -1 };
            _spill.Pic.Clear();
            return ref _spill;
        }
        ref var r = ref Rows[RowN++];
        r = new PlannerPieceRow { State = PieceState.Later, Maker = -1, MakerName = "", Text = "" };
        r.Pic.OfDef(def);
        return ref r;
    }

    /// <summary>A machine whose head order makes this kind and which runs now.</summary>
    private static bool Running(ConstructWorld world, Construct c, ushort where, ConstructPartDef d)
    {
        if (where >= c.PartCount || !WorkOrders.HeadOf(c.Parts[where], out var head) || !ReferenceEquals(ConstructCrafting.DefOf(head), d))
            return false;
        return world.StoreOf(c, where) is { } st && ProductionLines.Of(world, c, where, st, ConstructRender.Now) == LineState.Running;
    }

    /// <summary>Who makes a kind: the machine its order waits on, and the station building its kit or its sub-assembly when one on the network does.</summary>
    private static void Maker(Construct c, PlannerConsoleRows.View v, ref PlannerPieceRow r)
    {
        var station = -1;
        for (var k = 0; k < v.LineN; k++)
            if (v.Lines[k].Kind == PlannerRowKind.Station && v.Lines[k].Part < c.PartCount && c.Parts[v.Lines[k].Part].Station is { State: StationState.Building or StationState.Costing } j
                && j.Name.Length > 0 && r.Pic.Full.Length > 0 && PartOfJob(j.Name).Equals(r.Pic.Full, StringComparison.OrdinalIgnoreCase))
            {
                station = v.Lines[k].Part;
                break;
            }
        if (r.Maker >= 0)
        {
            r.MakerName = NameOf(c, v, r.Maker);
            r.Drill = KindOf(c, v, r.Maker) != PlannerRowKind.Machine;
            if (station >= 0)
                r.MakerName = $"{r.MakerName}, kit at {NameOf(c, v, station)}";
        }
        else if (station >= 0)
        {
            (r.Maker, r.MakerName, r.Drill) = (station, NameOf(c, v, station), true);
            if (r.State == PieceState.Later)
                r.State = PieceState.Making;
        }
    }

    // ---- A Bake Oven: its queue, each with the station building its kit

    private void Oven(ConstructWorld world, Construct c, PlannerConsoleRows.View v)
    {
        Title = NameOf(c, v, Part);
        var state = world.StoreOf(c, Part) is { } st ? ProductionLines.Of(world, c, Part, st, ConstructRender.Now) : LineState.Idle;
        Sub = ProductionLines.WordOf(world, c, Part, state);
        if (c.Parts[Part].Orders is not { Count: > 0, Bill: false } q)
        {
            Pic.Clear();
            Sub = "no orders: " + Sub;
            return;
        }
        Pic.OfOrder(q.Head);
        for (var k = 0; k < q.Count && RowN < MaxRows; k++)
        {
            ref var r = ref Rows[RowN++];
            r = new PlannerPieceRow { Maker = -1, MakerName = "", Text = "", Need = q.Items[k].Count, Fitted = q.Items[k].Made };
            r.Pic.Clear();
            r.Pic.OfOrder(q.Items[k]);
            r.State = k == 0 ? state == LineState.Running ? PieceState.Making : PieceState.Waiting : PieceState.Queued;
            Maker(c, v, ref r);
            if (r.Maker >= 0)
                r.MakerName = "kit at " + r.MakerName;
            else if (k == 0 && state != LineState.Running)
                r.Text = "no station on the network is building its kit";
            Done += r.Fitted;
            Total += r.Need;
        }
        if (q.Total > q.Count)
            Sub = $"{Sub} ({q.Total - q.Count} more orders past these)";
    }

    // ---- A Line Console's line: each machine and its head order, and the station it works for

    private void Line(ConstructWorld world, Construct c, PlannerConsoleRows.View v)
    {
        Title = NameOf(c, v, Part);
        Span<int> line = stackalloc int[ProductionLines.MaxListed];
        var n = ProductionLines.Machines(c, Part, line);
        Pic.Clear();
        var picked = 0; // (the line's picture: the first running machine's head order, else the first with one)
        for (var k = 0; k < n && RowN < MaxRows; k++)
        {
            var m = line[k];
            var state = world.StoreOf(c, m) is { } st ? ProductionLines.Of(world, c, m, st, ConstructRender.Now) : LineState.Idle;
            ref var r = ref Rows[RowN++];
            r = new PlannerPieceRow { Maker = m, MakerName = NameOf(c, v, m), Text = ProductionLines.WordOf(world, c, m, state), Drill = c.DefOf(m).IsBakeOven };
            r.Pic.Clear();
            if (WorkOrders.HeadOf(c.Parts[m], out var head))
            {
                r.Pic.OfOrder(head);
                (r.Need, r.Fitted) = (head.Count, head.Made);
                if (picked < 2 && (state == LineState.Running || picked == 0))
                {
                    Pic.OfOrder(head);
                    picked = state == LineState.Running ? 2 : 1;
                }
                if (For(c, v, m) is { } who)
                    r.Text = $"{r.Text}, for {who}";
            }
            else
                r.Pic.Name = "no order";
            r.State = state switch
            {
                LineState.Running => PieceState.Making,
                LineState.Starved => r.Need > 0 ? PieceState.Waiting : PieceState.Later,
                LineState.Blocked or LineState.Fault or LineState.NoPower => PieceState.Waiting,
                _ => r.Need > 0 ? PieceState.Queued : PieceState.Later,
            };
            Done += r.Fitted;
            Total += r.Need;
        }
        Sub = n == 0 ? "no machines on its Run wires" : $"{n} machines";
    }

    /// <summary>The station on the network whose craft orders wait on this machine (null: none).</summary>
    private static string? For(Construct c, PlannerConsoleRows.View v, int machine)
    {
        for (var k = 0; k < v.LineN; k++)
        {
            if (v.Lines[k].Kind != PlannerRowKind.Station || v.Lines[k].Part >= c.PartCount || c.Parts[v.Lines[k].Part].Craft is not { } q)
                continue;
            for (var i = 0; i < q.Count; i++)
                if (q.Items[i].Where == machine && !q.Items[i].Done)
                    return v.Lines[k].Name;
        }
        return null;
    }

    // ---- Naming, sorting, the waits line

    /// <summary>A member's name as the console's tabs say it (Line 3, Building Station 2, Bake Oven 4, Extruder 7), else its part's.</summary>
    public static string NameOf(Construct c, PlannerConsoleRows.View v, int part)
    {
        for (var k = 0; k < v.LineN; k++)
            if (v.Lines[k].Part == part)
                return v.Lines[k].Name;
        for (var k = 0; k < v.JobN; k++)
            if (v.Jobs[k].Part == part)
                return v.Jobs[k].Name;
        return part < c.PartCount ? c.DefOf(part).Name : "a machine";
    }

    /// <summary>What a drill-in of a part shows: its row's kind on the Lines tab, else a station's or an oven's by its part (Machine: none).</summary>
    public static PlannerRowKind KindOf(Construct c, PlannerConsoleRows.View v, int part)
    {
        for (var k = 0; k < v.LineN; k++)
            if (v.Lines[k].Part == part)
                return v.Lines[k].Kind;
        if (part < 0 || part >= c.PartCount)
            return PlannerRowKind.Machine;
        var d = c.DefOf(part);
        return d.IsBuildStation ? PlannerRowKind.Station : d.IsBakeOven ? PlannerRowKind.Oven : PlannerRowKind.Machine;
    }

    private void Sort()
    {
        // (a stable sort by state, worst first: at most MaxRows rows, twice a second)
        var n = 0;
        for (var s = PieceState.Named; s <= PieceState.Fitted; s++)
            for (var k = 0; k < RowN; k++)
                if (Rows[k].State == s)
                    _order[n++] = k;
        for (var k = 0; k < RowN; k++)
            _sorted[k] = Rows[_order[k]];
        Array.Copy(_sorted, Rows, RowN);
    }

    private void WaitText()
    {
        if (Kind == PlannerRowKind.Line)
            return;
        var names = new System.Text.StringBuilder();
        var shown = 0;
        for (var k = 0; k < RowN; k++)
        {
            if (Rows[k].State > PieceState.Queued)
                continue;
            WaitN++;
            if (shown == 6)
                continue;
            if (shown > 0)
                names.Append(", ");
            names.Append(Rows[k].Pic.Name);
            shown++;
        }
        if (WaitN > shown)
            names.Append($" and {WaitN - shown} more");
        Waits = names.ToString();
    }

    public static string Word(PieceState s) => s switch
    {
        PieceState.Named => "waited for now",
        PieceState.Waiting => "waiting",
        PieceState.Queued => "queued",
        PieceState.Making => "making",
        PieceState.Coming => "on its way",
        PieceState.Ready => "in the hold",
        PieceState.Later => "not asked yet",
        _ => "fitted",
    };
}
