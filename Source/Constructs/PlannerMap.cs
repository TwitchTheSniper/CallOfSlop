using System.Numerics;

namespace CallOfSlop;

/// <summary>A machine on the Planner Console's Map tab: its footprint from above, its floor and how it stands.</summary>
public struct PlannerMapNode
{
    public int Part; // the member (a machine's Core, a station, an oven)
    public PlannerRowKind Kind; // Station, Oven or Machine (a line machine, a Laser Cutter)
    public string Name, KindName;
    public Vector3 At; // its part's place in the body (what keeps its state's time over a rebuild)
    public Vector2 Min, Max; // its footprint in the body's rest frame, x and z (metres)
    public float Floor, Top; // its lowest and highest points (m): which floor it stands on
    public int FloorIx;
    public int Row, Job; // its Lines row (a station, a linked oven) and its Jobs row (a machine, an oven), or -1
    public int Line; // the Lines row of the Line Console that runs it, or -1
    public PlannerRowState State;
    public LineState Machine; // a machine's own line state (Running for a station)
    public double Since; // when its state last changed (this peer's clock)
    public string Word; // what it says it does or waits for (a station's note, a machine's state word)
}

/// <summary>A way pieces leave one map machine for another: a conveyor or a chute, through joins and tiles, onto a station's pick pad or into an oven's tunnel.</summary>
public struct PlannerMapEdge
{
    public short From, To; // node indices
}

/// <summary>
/// The Planner Console's Map tab (Sean, 2026-12-01: "a top-down overview in a simplified form factor of all the connected machines and their
/// statuses, so the player can debug which machine stalls when a large number of machines are running in concert"): the network's machines
/// (<see cref="PlannerNet.Members"/> less the consoles) as their footprints from above, the conveyors and chutes between them, each in its
/// state's colour. Machines stand on floors by height; most works have one. Laid out once a rebuild (part walks and link walks); the states
/// are copied from the console's rows (<see cref="PlannerConsoleRows"/>, read four times a second) and nothing here allocates once a body's
/// arrays are big enough. It reads what both peers hold and changes no order.
/// </summary>
public sealed class PlannerMap
{
    public const int MaxNodes = PlannerNet.MaxMembers, MaxEdges = 1024, MaxFloors = 8;
    private const float FloorGap = 3f; // m: machines whose floors differ by more than this stand on different floors
    private const int MaxHops = 24;
    private const float LineSpread = 6; // a line's box is drawn while it is at most this many times its machines' footprints // links followed from a machine's out through joins and tiles

    /// <summary>How long a machine may wait before the map rings it as stalled (seconds).</summary>
    public const double StallAfter = 60;

    public readonly PlannerMapNode[] Nodes = new PlannerMapNode[MaxNodes];
    public readonly PlannerMapEdge[] Edges = new PlannerMapEdge[MaxEdges];
    public readonly float[] Floors = new float[MaxFloors];
    public readonly string[] FloorNames = new string[MaxFloors];
    public int NodeN, EdgeN, FloorN;
    public int Running, Waiting, Stuck, Stalled;

    private Construct? _body;
    private int _console = -1, _stamp = -1, _parts = -1;
    private double _at = double.NegativeInfinity;
    private int[] _nodeOf = []; // part -> node + 1 (0: none): a machine's own blocks and a station's pick pads
    private int[] _out = [];
    private int[] _asmNode = []; // machine assembly -> node, or -1
    private readonly string[] _heldKind = new string[MaxNodes];
    private readonly Vector3[] _heldAt = new Vector3[MaxNodes];
    private readonly PlannerRowState[] _heldState = new PlannerRowState[MaxNodes];
    private readonly double[] _heldSince = new double[MaxNodes]; // part -> its one fed conveyor or chute out + 1 (0: none; -1: several)

    /// <summary>Is this body's map up to date for console <paramref name="console"/>? Lays it out again after a rebuild, copies the states when the rows were read again.</summary>
    public void Update(ConstructWorld world, Construct c, int console, PlannerConsoleRows.View v, double now)
    {
        if (!ReferenceEquals(_body, c) || _console != console || _stamp != c.RebuildStamp || _parts != c.PartCount)
        {
            if (!ReferenceEquals(_body, c) || _console != console)
                NodeN = 0; // (another console's machines: no state carries over)
            (_body, _console, _stamp, _parts) = (c, console, c.RebuildStamp, c.PartCount);
            Layout(c, v);
            _at = double.NegativeInfinity;
        }
        if (v.At != _at)
        {
            _at = v.At;
            Live(world, c, v, now);
        }
    }

    /// <summary>Forgets the body (the panel closed, or the world changed).</summary>
    public void Reset() => (_body, _console, _stamp, NodeN, EdgeN, FloorN, LineN) = (null, -1, -1, 0, 0, 0, 0);

    // ---- The layout, once a rebuild

    private void Layout(Construct c, PlannerConsoleRows.View v)
    {
        // How long each machine has held its state outlives a layout (an Extruder's growing piece rebuilds the body every few seconds):
        // kept by where the machine stands and its kind, which a rebuild leaves alone while part numbers (and the names counted from
        // them) move.
        var heldN = NodeN;
        for (var k = 0; k < heldN; k++)
            (_heldAt[k], _heldKind[k], _heldState[k], _heldSince[k]) = (Nodes[k].At, Nodes[k].KindName, Nodes[k].State, Nodes[k].Since);
        NodeN = EdgeN = FloorN = 0;
        if (_nodeOf.Length < c.PartCount)
            (_nodeOf, _out) = (new int[Math.Max(c.PartCount, _nodeOf.Length * 2)], new int[Math.Max(c.PartCount, _nodeOf.Length * 2)]);
        Array.Clear(_nodeOf, 0, c.PartCount);
        Array.Clear(_out, 0, c.PartCount);
        if (_asmNode.Length < c.MachineAsmCount)
            _asmNode = new int[Math.Max(c.MachineAsmCount, _asmNode.Length * 2)];
        var asmNode = _asmNode.AsSpan(0, c.MachineAsmCount);
        asmNode.Fill(-1);
        Span<int> line = stackalloc int[ProductionLines.MaxListed];
        for (var i = 0; i < v.MemberN && NodeN < MaxNodes; i++)
        {
            var m = v.Members[i];
            if (m >= c.PartCount || c.Parts[m].Broken)
                continue;
            var d = c.DefOf(m);
            if (ProductionLines.IsConsole(d) || d.Logic == CLogic.StationConsole || PlannerNet.IsPlanner(d))
                continue;
            ref var n = ref Nodes[NodeN];
            n = new PlannerMapNode { Part = m, Name = "", KindName = "", Word = "", Row = -1, Job = -1, Line = -1, Since = double.NegativeInfinity };
            n.Kind = d.IsBuildStation ? PlannerRowKind.Station : d.IsBakeOven ? PlannerRowKind.Oven : PlannerRowKind.Machine;
            for (var k = 0; k < v.LineN; k++)
                if (v.Lines[k].Part == m)
                    n.Row = k;
            for (var k = 0; k < v.JobN; k++)
                if (v.Jobs[k].Part == m)
                    n.Job = k;
            n.Name = n.Row >= 0 ? v.Lines[n.Row].Name : n.Job >= 0 ? v.Jobs[n.Job].Name : d.Name;
            n.KindName = KindName(d);
            n.At = c.Parts[m].Pos;
            c.RestBounds(m, out var lo, out var hi);
            (n.Min, n.Max, n.Floor, n.Top) = (new Vector2(lo.X, lo.Z), new Vector2(hi.X, hi.Z), lo.Y, hi.Y);
            _nodeOf[m] = NodeN + 1;
            if (MachineBlocks.AsmOf(c, m) is var a and >= 0 && a < asmNode.Length)
                asmNode[a] = NodeN;
            NodeN++;
        }
        // A block machine's footprint is all its cells (bed, masts, bay, Out Table), and a link off any of them is its own.
        if (c.MachineAsmCount > 0)
            for (var p = 0; p < c.PartCount; p++)
            {
                if (MachineBlocks.AsmOf(c, p) is not (var a and >= 0) || a >= asmNode.Length || asmNode[a] < 0 || c.Parts[p].Broken)
                    continue;
                var k = asmNode[a];
                ref var n = ref Nodes[k];
                c.RestBounds(p, out var lo, out var hi);
                n.Min = Vector2.Min(n.Min, new Vector2(lo.X, lo.Z));
                n.Max = Vector2.Max(n.Max, new Vector2(hi.X, hi.Z));
                n.Floor = MathF.Min(n.Floor, lo.Y);
                n.Top = MathF.Max(n.Top, hi.Y);
                _nodeOf[p] = k + 1;
            }
        // The line each machine is on (the first linked Line Console whose Run wires reach it).
        for (var r = 0; r < v.LineN; r++)
        {
            if (v.Lines[r].Kind != PlannerRowKind.Line || v.Lines[r].Part >= c.PartCount)
                continue;
            var ln = ProductionLines.Machines(c, v.Lines[r].Part, line);
            for (var k = 0; k < ln; k++)
                if (line[k] < c.PartCount && _nodeOf[line[k]] is var nn and > 0 && Nodes[nn - 1].Line < 0)
                    Nodes[nn - 1].Line = r;
        }
        for (var k = 0; k < NodeN; k++)
            for (var h = 0; h < heldN; h++)
                if (_heldKind[h] == Nodes[k].KindName && Vector3.DistanceSquared(_heldAt[h], Nodes[k].At) < 1e-4f)
                {
                    (Nodes[k].State, Nodes[k].Since) = (_heldState[h], _heldSince[h]);
                    break;
                }
        Floored();
        Linked(c);
        // Each line's box round its machines, on the floor most of them stand on (the map draws it faintly with the line's name).
        LineN = Math.Min(v.LineN, LineMin.Length);
        Span<int> perFloor = stackalloc int[MaxFloors];
        for (var r = 0; r < LineN; r++)
        {
            (LineMin[r], LineMax[r], LineFloor[r], LineName[r]) = (new Vector2(float.MaxValue), new Vector2(float.MinValue), -1, v.Lines[r].Name);
            if (v.Lines[r].Kind != PlannerRowKind.Line)
                continue;
            perFloor.Clear();
            for (var k = 0; k < NodeN; k++)
                if (Nodes[k].Line == r)
                    perFloor[Nodes[k].FloorIx]++;
            var best = 0;
            for (var f = 1; f < FloorN; f++)
                if (perFloor[f] > perFloor[best])
                    best = f;
            if (perFloor[best] < 2)
                continue; // (a line of one machine needs no box)
            var own = 0f;
            for (var k = 0; k < NodeN; k++)
                if (Nodes[k].Line == r && Nodes[k].FloorIx == best)
                {
                    (LineMin[r], LineMax[r]) = (Vector2.Min(LineMin[r], Nodes[k].Min), Vector2.Max(LineMax[r], Nodes[k].Max));
                    own += (Nodes[k].Max.X - Nodes[k].Min.X) * (Nodes[k].Max.Y - Nodes[k].Min.Y);
                }
            var box = LineMax[r] - LineMin[r];
            if (box.X * box.Y <= own * LineSpread)
                LineFloor[r] = best; // (a line spread over the works, as one console running every press and oven, gets no box: it would cover the map)
        }
        Version++;
    }

    /// <summary>Each Lines row's box round its machines (a line's; -1 floor: none drawn).</summary>
    public readonly Vector2[] LineMin = new Vector2[64], LineMax = new Vector2[64];
    public readonly int[] LineFloor = new int[64];
    public readonly string[] LineName = new string[64];
    public int LineN;

    /// <summary>Goes up with every layout (the panel keeps its view fitted to the floor until the player pans or zooms).</summary>
    public int Version;

    /// <summary>The floors: machines' lowest points sorted, a new floor past each gap of <see cref="FloorGap"/>.</summary>
    private void Floored()
    {
        Span<float> ys = stackalloc float[MaxNodes];
        for (var k = 0; k < NodeN; k++)
            ys[k] = Nodes[k].Floor;
        ys[..NodeN].Sort();
        for (var k = 0; k < NodeN; k++)
        {
            if (FloorN > 0 && ys[k] - Floors[FloorN - 1] <= FloorGap)
                continue;
            if (FloorN == MaxFloors)
                break;
            Floors[FloorN++] = ys[k];
        }
        for (var f = 0; f < FloorN; f++)
            FloorNames[f] = FloorN == 1 ? "Floor" : FloorLabels[f];
        for (var k = 0; k < NodeN; k++)
        {
            var f = 0;
            while (f + 1 < FloorN && Nodes[k].Floor >= Floors[f + 1] - 0.01f)
                f++;
            Nodes[k].FloorIx = f;
        }
    }

    private static readonly string[] FloorLabels = ["Ground floor", "Floor 2", "Floor 3", "Floor 4", "Floor 5", "Floor 6", "Floor 7", "Floor 8"];

    /// <summary>
    /// The edges: from every fed conveyor or chute leaving a machine, on through parts with one way out (joins, roller tiles: as
    /// <see cref="ConstructCrafting.RouteTo"/> follows them) to the next machine, a station's pick pad or an oven's tunnel; a roller run also
    /// starts at the bed or bay its first tile butts and ends at the one past its last. A Router or a Splitter ends the walk (where it sends a
    /// piece is its own choice), so the map shows the ways a machine always feeds; cranes and rovers carry what it doesn't show.
    /// </summary>
    private void Linked(Construct c)
    {
        // Stations' pick pads count as the station.
        Span<ushort> pads = stackalloc ushort[ConstructStation.MaxOwnPads];
        Span<int> padOwner = stackalloc int[64];
        Span<int> padNode = stackalloc int[64];
        var padN = 0;
        for (var k = 0; k < NodeN; k++)
        {
            if (Nodes[k].Kind != PlannerRowKind.Station)
                continue;
            var pn = ConstructStation.OwnPads(c, Nodes[k].Part, pads);
            for (var i = 0; i < pn && padN < padOwner.Length; i++)
                (padOwner[padN], padNode[padN++]) = (pads[i], k);
        }
        if (padN > 0)
            for (var p = 0; p < c.PartCount; p++)
            {
                if (_nodeOf[p] != 0)
                    continue;
                var o = ConstructPads.Owner(c, p);
                for (var i = 0; i < padN; i++)
                    if (padOwner[i] == o)
                    {
                        _nodeOf[p] = -(padNode[i] + 1); // (negative: a pad, a destination only)
                        break;
                    }
            }
        for (var r = 0; r < c.RouteCount; r++)
        {
            ref readonly var rt = ref c.Routes[r];
            if (rt.Type is not (RouteType.Conveyor or RouteType.Chute) || !rt.FedEnd || rt.Source >= c.PartCount)
                continue;
            var s = rt.Source;
            _out[s] = _out[s] == 0 ? r + 1 : -1;
        }
        for (var r = 0; r < c.RouteCount; r++)
        {
            ref readonly var rt = ref c.Routes[r];
            if (rt.Type is not (RouteType.Conveyor or RouteType.Chute) || !rt.FedEnd || rt.Source >= c.PartCount)
                continue;
            // Where it starts: off a machine's own part (its Piece out, its Out Table), or a roller run whose first tile butts a machine's bed
            // (a Laser Cutter's, an oven's, a station's bay: pieces roll off a bed onto the run).
            var from = MachineBlocks.Owner(c, rt.Source);
            var a = _nodeOf[rt.Source] > 0 ? _nodeOf[rt.Source] - 1 : from < c.PartCount && _nodeOf[from] > 0 ? _nodeOf[from] - 1 : -1;
            if (a < 0 && ConstructRollOut.Line(c, r, out var n0, out _, out var dir0))
                a = NodeAt(n0 - dir0 * RunReach, -1);
            if (a < 0)
                continue;
            var k = r;
            for (var hop = 0; hop < MaxHops; hop++)
            {
                ref readonly var at = ref c.Routes[k];
                int to = at.To;
                if (to >= c.PartCount)
                    break;
                var b = _nodeOf[to] != 0 ? Math.Abs(_nodeOf[to]) - 1 : -1;
                if (b < 0 && at.Type == RouteType.Conveyor && ConstructRollOut.OvenOf(c, k) is var oven and >= 0 && oven < c.PartCount && _nodeOf[oven] > 0)
                    b = _nodeOf[oven] - 1;
                if (b < 0 && _out[to] <= 0 && at.Type == RouteType.Conveyor && ConstructRollOut.Line(c, k, out _, out var n1, out var dir1))
                    b = NodeAt(n1 + dir1 * RunReach, a); // (a run that ends against a bed or a bay: the piece rolls on onto it)
                if (b >= 0)
                {
                    if (b != a)
                        AddEdge(a, b);
                    break;
                }
                if (_out[to] <= 0)
                    break;
                k = _out[to] - 1;
            }
        }
    }

    private const float RunReach = 0.6f; // m past a run's end looked at for the bed or bay it butts

    /// <summary>The machine whose footprint holds body-frame point <paramref name="p"/> (within a metre of its floor's height), the smallest; never <paramref name="not"/>; -1 none.</summary>
    private int NodeAt(Vector3 p, int not)
    {
        var best = -1;
        var bestArea = float.MaxValue;
        for (var k = 0; k < NodeN; k++)
        {
            ref readonly var n = ref Nodes[k];
            if (k == not || p.X < n.Min.X || p.X > n.Max.X || p.Z < n.Min.Y || p.Z > n.Max.Y || p.Y < n.Floor - 1 || p.Y > n.Top + 1)
                continue;
            var area = (n.Max.X - n.Min.X) * (n.Max.Y - n.Min.Y);
            if (area < bestArea)
                (best, bestArea) = (k, area);
        }
        return best;
    }

    private void AddEdge(int a, int b)
    {
        for (var e = 0; e < EdgeN; e++)
            if (Edges[e].From == a && Edges[e].To == b)
                return;
        if (EdgeN < MaxEdges)
            Edges[EdgeN++] = new PlannerMapEdge { From = (short)a, To = (short)b };
    }

    private static string KindName(ConstructPartDef d) =>
        d.IsBuildStation ? "Building Station" : d.IsBakeOven ? "Bake Oven" : d.IsLaserCutter ? "Laser Cutter" : d.IsPanelFormer ? "Panel Former"
        : d.IsExtruder ? "Extruder" : d.IsPress ? "Press" : d.IsLathe ? "Die Lathe" : d.IsAssembler ? "Assembler" : d.IsRefiner ? "Refiner" : d.Name;

    // ---- The states, from the console's rows

    private void Live(ConstructWorld world, Construct c, PlannerConsoleRows.View v, double now)
    {
        Running = Waiting = Stuck = Stalled = 0;
        for (var k = 0; k < NodeN; k++)
        {
            ref var n = ref Nodes[k];
            if (n.Part >= c.PartCount)
                continue;
            PlannerRowState s;
            if (n.Kind == PlannerRowKind.Station && n.Row >= 0)
            {
                ref readonly var r = ref v.Lines[n.Row];
                (s, n.Machine, n.Word) = (r.State, LineState.Running, r.Text);
            }
            else
            {
                var ls = n.Job >= 0 ? v.Jobs[n.Job].State : world.StoreOf(c, n.Part) is { } st ? ProductionLines.Of(world, c, n.Part, st, ConstructRender.Now) : LineState.Idle;
                n.Machine = ls;
                n.Word = n.Job >= 0 ? v.Jobs[n.Job].Word : ProductionLines.WordOf(world, c, n.Part, ls);
                s = ls switch
                {
                    LineState.Running => PlannerRowState.Running,
                    LineState.Blocked or LineState.Fault or LineState.NoPower => PlannerRowState.Stuck,
                    LineState.Starved => PlannerRowState.Waiting,
                    _ => PlannerRowState.Idle,
                };
            }
            if (s != n.State || n.Since == double.NegativeInfinity || now < n.Since)
                (n.State, n.Since) = (s, now);
            switch (n.State)
            {
                case PlannerRowState.Running: Running++; break;
                case PlannerRowState.Waiting: Waiting++; break;
                case PlannerRowState.Stuck: Stuck++; break;
            }
            if (IsStalled(n, now))
                Stalled++;
        }
    }

    /// <summary>Waiting or stuck for longer than <see cref="StallAfter"/>: what the map rings.</summary>
    public static bool IsStalled(in PlannerMapNode n, double now) => n.State is PlannerRowState.Waiting or PlannerRowState.Stuck && now - n.Since >= StallAfter;

    /// <summary>The Lines row a click on this machine opens: its own (a station, a linked oven), else its line's, or -1.</summary>
    public static int OpensRow(in PlannerMapNode n) => n.Row >= 0 ? n.Row : n.Line;
}
