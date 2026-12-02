namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The service network's routing (docs/sandbox/SERVICE-NETWORK.md; design: four-concepts/neon/06-network-data-routing.md): like the
/// designer's automatic doors, the network is laid in the space the rooms leave, from the design alone, so the designer page, the game's
/// editor and a spawned ship all have the same graph with nothing sent. The runs first (keel crawlway or an underfloor duct, side galleries,
/// corridor soffits, the dorsal duct), then risers and cross-runs joining them, the nooks, a hatch for each piece to be serviced and a port
/// for each room, and a flap valve wherever a run crosses from one compartment to another (the game's air model's compartments:
/// <see cref="DesignAirBounds"/>). Deterministic, and only on an edit or a load: nothing of it runs per tick.
/// </summary>
public static partial class DesignNetwork
{
    /// <summary>
    /// The in-wall service network is shelved (Sean, 2026-12-02: "smaller ships definitely don't handle it well"; it may come back for
    /// bigger ships). While true, <see cref="Route"/> routes nothing, so no design carries runs, cables, cuts, Service Shells, rail totes or
    /// tubes (every reader already takes an empty network as none: ShipNetworkState.Build sets no state); the designer hides its Service
    /// layer and the Service pieces' group (designs that hold them still load), and --design-check's --network, --cuts, --tubes, --totes and
    /// --shells say it is shelved and pass. The code is kept whole: set this to false to bring it all back.
    /// </summary>
    public static readonly bool Shelved = true;

    /// <summary>The pieces a shell services (drives, legs, hatches, guns, masts) and the room machines that have a service hatch.</summary>
    public static bool Serviced(string kind) => kind is "Main drive" or "Small drive" or "Lift drive" or "Retro drive" or "RCS quad" or "Heavy RCS"
        or "Landing leg" or "Cargo hatch" or "Boarding hatch" or "Sensor mast" or "Radiator" or "PDC socket" or "Torpedo sponson"
        or "Life support unit" or "Smart terminal" || kind.StartsWith("Turret ring", StringComparison.Ordinal);

    /// <summary>A weapon mount: its spur is a hoist where the run it leaves has a rail.</summary>
    private static bool Gun(string kind) => kind is "PDC socket" or "Torpedo sponson" || kind.StartsWith("Turret ring", StringComparison.Ordinal);

    /// <summary>Rooms with no port of their own (the network runs through them, or they are only a way between decks).</summary>
    private static bool NoPort(string kind) => kind is "Corridor" or "Shaft";

    private const double Reach = 4.0, PortReach = 3.0, StitchReach = 3.0, Reuse = 1.0, RoomReach = 10.0;

    /// <summary>A straight run along the deck's along axis at a fixed place across and up (the deck's frame: x, along v, up u).</summary>
    private sealed class Run(NetEdgeClass cls, double x, double u, double v0, double v1, float w, float h, bool rail, bool tube, string hint)
    {
        public NetEdgeClass Cls = cls;
        public double X = x, U = u, V0 = v0, V1 = v1;
        public float W = w, H = h;
        public bool Rail = rail, Tube = tube, User;
        public readonly string Hint = hint;
        public readonly List<double> Stops = [];
        public readonly List<int> Nodes = [];
        public readonly List<double> NodeV = [];
    }

    /// <summary>The graph being built: nodes and edges in lists, split and joined as the passes go.</summary>
    private sealed class G(ShipDesign d)
    {
        public readonly ShipDesign D = d;
        public readonly List<NetNode> N = [];
        public readonly List<NetEdge> E = [];

        public int Node(double[] w, NetNodeKind k, string label = "")
        {
            N.Add(new NetNode { X = w[0], Y = w[1], Z = w[2], Kind = k, Label = label, CompA = 0xFF, CompB = 0xFF });
            return N.Count - 1;
        }

        public int Edge(int a, int b, NetEdgeClass c, float w, float h, bool rail, bool tube, bool user = false)
        {
            E.Add(new NetEdge { A = (byte)0, B = (byte)0, Class = c, Width = w, Height = h, HasRail = rail, HasTube = tube, UserOverride = user });
            Ends.Add((a, b));
            return E.Count - 1;
        }

        /// <summary>Each edge's two node indices (ints while building: the byte ids are given at the end).</summary>
        public readonly List<(int A, int B)> Ends = [];

        public double[] P(int n) => [N[n].X, N[n].Y, N[n].Z];

        /// <summary>Splits edge <paramref name="e"/> at <paramref name="t"/> (0 its A, 1 its B), or takes an end node within
        /// <paramref name="reuse"/> metres (a junction only, unless <paramref name="anyEnd"/>): the node at the split.</summary>
        public int Split(int e, double t, double reuse, bool anyEnd = false)
        {
            var (a, b) = Ends[e];
            var (pa, pb) = (P(a), P(b));
            var len = Dist(pa, pb);
            if (t * len <= reuse && (anyEnd || N[a].Kind == NetNodeKind.Junction))
                return a;
            if ((1 - t) * len <= reuse && (anyEnd || N[b].Kind == NetNodeKind.Junction))
                return b;
            var m = Node(Lerp(pa, pb, t), NetNodeKind.Junction);
            var o = E[e];
            Ends[e] = (a, m);
            E.Add(new NetEdge { Class = o.Class, Width = o.Width, Height = o.Height, HasRail = o.HasRail, HasTube = o.HasTube, UserOverride = o.UserOverride });
            Ends.Add((m, b));
            return m;
        }

        /// <summary>The point on any edge (not a spur) nearest <paramref name="p"/>: the edge, where along it, and how far.</summary>
        public (int E, double T, double Dist) Nearest(double[] p, bool spurs = false)
        {
            var best = (-1, 0.0, double.MaxValue);
            for (var i = 0; i < E.Count; i++)
            {
                if (!spurs && E[i].Class == NetEdgeClass.PortBranch)
                    continue;
                var (a, b) = Ends[i];
                var t = Closest(P(a), P(b), p);
                var dd = Dist(Lerp(P(a), P(b), t), p);
                if (dd < best.Item3)
                    best = (i, t, dd);
            }
            return best;
        }
    }

    internal static double Dist(double[] a, double[] b) => Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2]));
    internal static double[] Lerp(double[] a, double[] b, double t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t];

    /// <summary>A clamp that never throws: a range with its ends crossed (a room or a bay narrower than its margins) gives its middle.</summary>
    internal static double SafeClamp(double v, double lo, double hi) => lo > hi ? (lo + hi) * 0.5 : Math.Clamp(v, lo, hi);

    /// <summary>Where on segment a..b (0 to 1) is nearest p.</summary>
    internal static double Closest(double[] a, double[] b, double[] p)
    {
        double dx = b[0] - a[0], dy = b[1] - a[1], dz = b[2] - a[2];
        var l2 = dx * dx + dy * dy + dz * dz;
        return l2 < 1e-12 ? 0 : Math.Clamp(((p[0] - a[0]) * dx + (p[1] - a[1]) * dy + (p[2] - a[2]) * dz) / l2, 0, 1);
    }

    /// <summary>
    /// The network of design <paramref name="d"/>, with its checks and stats. <paramref name="check"/> is the designer's checks of the same
    /// design when the caller has them (their ways say which rooms are always open to each other); null runs them.
    /// </summary>
    public static ShipNetwork Route(ShipDesign d, DesignScene.Check? check = null)
    {
        if (Shelved)
            return new ShipNetwork(); // (no runs: no mesh, cables, cuts, shells, totes or tubes; the Service layer and its pieces are hidden)
        check ??= d.Rooms.Count > 0 ? DesignScene.Run(d) : null;
        var net = Route(d, check, false);
        // (past the caps: again leaner, with no gallery on the decks above and cross-runs at most every 9 m, before anything is cut)
        return net.Overflow ? Route(d, check, true) : net;
    }

    private static ShipNetwork Route(ShipDesign d, DesignScene.Check? check, bool lean)
    {
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var net = new ShipNetwork();
        if (d.Hulls.Count == 0 || d.Decks.Count == 0 || d.Rooms.Count == 0)
            return net;
        check ??= DesignScene.Run(d);
        foreach (var q in check.Doors)
            if (!DesignScene.IsHole(q))
                net.Doorways.Add(DoorwayBox(d, q));
        var g = new G(d);
        var f = new Frame(d);
        var runs = new List<Run>();
        var links = new List<(Run A, double VA, Run B, double VB, NetEdgeClass C, float W, float H, bool Rail)>();
        if (!d.Stacked)
            AlongRuns(d, f, runs, links, net, lean);
        Soffits(d, f, runs);
        Rails(d, runs);
        Risers(d, f, runs, links);
        CabinetRuns(d, f, runs, links); // (hull cabinets' chases, ledges and sill ducts: DesignNetwork.Cabinets.cs)
        // The runs into nodes (each stop a node) and edges; then the links between them.
        foreach (var r in runs)
        {
            r.Stops.Add(r.V0);
            r.Stops.Add(r.V1);
            r.Stops.Sort();
            var last = double.NaN;
            foreach (var v in r.Stops)
            {
                if (!double.IsNaN(last) && v - last < 0.05)
                    continue;
                r.Nodes.Add(g.Node(f.W(r.X, v, r.U), NetNodeKind.Junction));
                r.NodeV.Add(v);
                if (r.Nodes.Count > 1)
                    g.Edge(r.Nodes[^2], r.Nodes[^1], r.Cls, r.W, r.H, r.Rail, r.Tube, r.User);
                last = v;
            }
        }
        foreach (var (ra, va, rb, vb, c, w, h, rail) in links)
        {
            int na = NodeAt(ra, va), nb = NodeAt(rb, vb);
            if (na != nb)
                g.Edge(na, nb, c, w, h, rail, true); // (the double bottom's lightening holes take the 3 kg tube too: on a ship with no keel crawlway it is the only way fore and aft, B5 step 2)
        }
        Stitch(g);
        CabinetNooks(d, g); // (each Shell bay column: DesignNetwork.Cabinets.cs)
        Nooks(d, f, g, runs, net);
        Ports(d, f, g, net.Doorways);
        Hatches(d, g);
        Flaps(d, f, g, check);
        // Shielded: a riser runs inside its own shaft; every other run near a reactor is bare (the check below names them).
        foreach (var e in g.E)
            e.Shielded = e.Class == NetEdgeClass.Riser;
        Finish(g, net);
        Checks(d, f, net);
        Cables(d, net); // (the power and data cables along it: DesignNetwork.Cables.cs)
        net.Ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        return net;

        static int NodeAt(Run r, double v)
        {
            var best = 0;
            for (var i = 1; i < r.Nodes.Count; i++)
                if (Math.Abs(r.NodeV[i] - v) < Math.Abs(r.NodeV[best] - v))
                    best = i;
            return r.Nodes[best];
        }
    }

    /// <summary>The deck's frame (x across, v along the deck, u up) to the ship's and back, and the hull's shape.</summary>
    private sealed class Frame(ShipDesign d)
    {
        public readonly ShipDesign D = d;
        public double[] W(double x, double v, double u) => D.Stacked ? [x, v, -u] : [x, u, v];
        public (double X, double V, double U) Of(double[] w) => D.Stacked ? (w[0], w[1], -w[2]) : (w[0], w[2], w[1]);
        public double FloorU(Deck k) => D.Stacked ? -k.Floor : k.Floor;

        /// <summary>A room's outer box in the deck's frame: x0, x1, v0, v1, u0, u1.</summary>
        public double[] Box(Room r)
        {
            var b = DesignScene.Outer(D, r);
            return D.Stacked ? [b[0], b[1], b[2], b[3], -b[5], -b[4]] : [b[0], b[1], b[4], b[5], b[2], b[3]];
        }

        private double[]?[]? _boxes;
        public double[] BoxOf(int ri) => ((_boxes ??= new double[]?[D.Rooms.Count])[ri] ??= Box(D.Rooms[ri]));

        /// <summary>How far a ship-frame point is inside any body (metres in from the skin), negative outside.</summary>
        public double Depth(double[] w)
        {
            var best = double.NegativeInfinity;
            foreach (var h in D.Hulls)
                best = Math.Max(best, h.Depth(w[0], w[1], w[2]));
            return best;
        }

        public HullBody Main => D.Hulls[0];

        /// <summary>The main body's half width across at z and height y (its skin, not its ends; -1 outside).</summary>
        public double Half(double z, double y) => Main.SkinHalf(z - Main.Z, y - Main.Y);

        /// <summary>The main body's keel and spine heights at z (NaN outside it).</summary>
        public (double Bottom, double Top) Profile(double z)
        {
            Span<double> hs = stackalloc double[HullBody.MaxLoft];
            Span<double> ys = stackalloc double[HullBody.MaxLoft];
            var h = Main;
            var n = h.At(z - h.Z, hs, ys);
            return n == 0 ? (double.NaN, double.NaN) : (h.Y + ys[0], h.Y + ys[n - 1]);
        }

        /// <summary>The main body's decks (its own and those with no body named), lowest first.</summary>
        public List<int> MainDecks()
        {
            var l = new List<int>();
            for (var i = 0; i < D.Decks.Count; i++)
                if (D.Decks[i].Hull == 0 || D.Decks[i].Hull == Main.Id)
                    l.Add(i);
            l.Sort((a, b) => FloorU(D.Decks[a]).CompareTo(FloorU(D.Decks[b])));
            return l;
        }
    }

    /// <summary>Spans of <paramref name="vs"/> where <paramref name="ok"/> holds throughout, at least <paramref name="min"/> long.</summary>
    private static List<(double V0, double V1)> Spans(double v0, double v1, double step, double min, Func<double, bool> ok)
    {
        var o = new List<(double, double)>();
        double? start = null;
        var last = v0;
        for (var v = v0; v <= v1 + 1e-6; v += step)
        {
            if (ok(v))
            {
                start ??= v;
                last = v;
            }
            else if (start is { } s)
            {
                if (last - s >= min)
                    o.Add((s, last));
                start = null;
            }
        }
        if (start is { } s2 && last - s2 >= min)
            o.Add((s2, last));
        return o;
    }

    /// <summary>The runs a ship with decks along its length has: under the lowest deck, beside the decks' rooms, over the top deck.</summary>
    private static void AlongRuns(ShipDesign d, Frame f, List<Run> runs, List<(Run, double, Run, double, NetEdgeClass, float, float, bool)> links, ShipNetwork net, bool lean)
    {
        var decks = f.MainDecks();
        if (decks.Count == 0)
            return;
        var lo = d.Decks[decks[0]];
        double vmin = double.MaxValue, vmax = double.MinValue;
        for (var ri = 0; ri < d.Rooms.Count; ri++)
            if (d.Rooms[ri].Deck == decks[0])
                (vmin, vmax) = (Math.Min(vmin, f.BoxOf(ri)[2]), Math.Max(vmax, f.BoxOf(ri)[3]));
        // The keel crawlway, where the double bottom is 1.1 m deep or more over 4 m; else an underfloor duct through the floors' holes.
        // Each span is a run of its own (a keel broken by a shallow stretch, a duct fore and aft of the keel).
        var keels = new List<Run>();
        var unders = new List<Run>();
        if (vmin < vmax)
        {
            double Clear(double z) => lo.Floor - f.Profile(z).Bottom;
            foreach (var (a, b) in Spans(vmin, vmax, 0.25, 4, z => Clear(z) >= 1.095 && f.Half(z, lo.Floor - 0.75) >= 0.45))
                keels.Add(new Run(NetEdgeClass.KeelCrawlway, 0, lo.Floor - 0.75, a, b, 0.9f, 0.8f, true, true, "keel"));
            bool ByKeel(double z)
            {
                foreach (var k in keels)
                    if (z >= k.V0 - 0.5 && z <= k.V1 + 0.5)
                        return true;
                return false;
            }
            foreach (var (a, b) in Spans(vmin, vmax, 0.25, 2, z => !ByKeel(z) && Clear(z) >= 0.45 && f.Half(z, lo.Floor - 0.25) >= 0.2))
                unders.Add(new Run(NetEdgeClass.DoubleBottom, 0, lo.Floor - 0.25, a, b, 0.35f, 0.35f, false, true, "underfloor"));
            runs.AddRange(keels);
            runs.AddRange(unders);
        }
        // Side galleries: outboard of the lowest deck's rooms where they stop 0.35 m or more short of the skin (on 0.28 m once started);
        // on a deck above, only a wide wedge (0.9 m) makes one, as the hull flares there (so a frigate keeps under 128 nodes).
        var galleries = new List<(Run R, int Deck)>();
        foreach (var di in decks)
        {
            var dk = d.Decks[di];
            var u = dk.Floor + 0.2;
            double g0 = double.MaxValue, g1 = double.MinValue;
            foreach (var r in d.Rooms)
                if (r.Deck == di)
                    (g0, g1) = (Math.Min(g0, r.Z0), Math.Max(g1, r.Z1));
            if (g0 >= g1 || Math.Abs(f.Main.X) > 0.01)
                continue;
            foreach (var side in new[] { -1, 1 })
            {
                // Each sample: the outermost room edge on this side, and the skin's half width there.
                double Edge(double z)
                {
                    var e = double.NaN;
                    foreach (var r in d.Rooms)
                    {
                        if (r.Deck != di || z < r.Z0 || z > r.Z1)
                            continue;
                        var (l, rr) = DesignScene.Edges(d, r, z, 0.2);
                        var o = side < 0 ? -l : rr;
                        e = double.IsNaN(e) ? o : Math.Max(e, o);
                    }
                    return e;
                }
                double Gap(double z) => Edge(z) is var e && double.IsNaN(e) ? -1 : f.Main.SkinHalf(z - f.Main.Z, u - f.Main.Y) - e;
                double? start = null;
                double last = g0, maxE = 0, minGap = 9;
                void Close()
                {
                    if (start is { } s && last - s >= 1.5)
                    {
                        var wantCrawl = d.Network.Overrides.Any(o => o.Op == "crawlway" && o.Side == side && o.Deck == di && Math.Min(o.Z1, last) - Math.Max(o.Z0, s) > 0.5);
                        var crawl = wantCrawl && minGap >= 0.95;
                        if (wantCrawl && !crawl)
                            net.Issues.Add(("warn", $"The {(side < 0 ? "port" : "starboard")} gallery on deck {di + 1} at frame {s:0.#} is {minGap:0.00} m wide: a crawlway needs 0.95 m"));
                        var run = new Run(NetEdgeClass.SideGallery, side * (maxE + (crawl ? 0.47 : 0.17)), crawl ? dk.Floor + 0.4 : u, s, last, crawl ? 0.9f : 0.3f, crawl ? 0.8f : 0.3f, false, true, "gallery") { User = crawl };
                        runs.Add(run);
                        galleries.Add((run, di));
                    }
                    (start, maxE, minGap) = (null, 0, 9);
                }
                for (var z = g0; z <= g1 + 1e-6; z += 0.5)
                {
                    var gap = Gap(z);
                    var e = Edge(z);
                    if (start != null && (gap < 0.28 || Math.Abs(e - maxE) > 0.4))
                        Close();
                    if (start == null && gap >= (di == decks[0] ? 0.35 : lean ? 99 : 0.9))
                        (start, maxE) = (z, e);
                    if (start != null)
                        (last, maxE, minGap) = (z, Math.Max(maxE, e), Math.Min(minGap, gap));
                }
                Close();
            }
        }
        // Double bottom cross-runs: each keel and underfloor duct span to each lowest-deck gallery at the bulkhead frames, 6 m apart or more, 9 m at most.
        foreach (var spine in keels.Concat(unders)) // (every span: a duct fore or aft of the keel is reached from the galleries too)
            foreach (var (gr, gd) in galleries)
            {
                if (gd != decks[0])
                    continue;
                double a = Math.Max(spine.V0, gr.V0), b = Math.Min(spine.V1, gr.V1);
                if (b - a < 0.5)
                    continue;
                var frames = new List<double> { a, b };
                foreach (var r in d.Rooms)
                    if (r.Deck == decks[0])
                        foreach (var z in new[] { r.Z0, r.Z1 })
                            if (z > a + 0.5 && z < b - 0.5)
                                frames.Add(z);
                frames.Sort();
                var kept = new List<double>();
                foreach (var z in frames)
                    if (kept.Count == 0 || z - kept[^1] >= (lean ? 9 : 6))
                        kept.Add(z);
                for (var i = 0; i + 1 < kept.Count; i++)
                    if (kept[i + 1] - kept[i] > 9)
                        kept.Insert(i + 1, kept[i] + 6);
                foreach (var z in kept)
                    if (lo.Floor - f.Profile(z).Bottom >= 0.45)
                    {
                        spine.Stops.Add(z);
                        gr.Stops.Add(z);
                        links.Add((spine, z, gr, z, NetEdgeClass.DoubleBottom, 0.35f, 0.35f, false));
                    }
            }
        // The dorsal duct over the top deck where there is 0.45 m (a spine crawlway with a rail at 0.95 m, with a gun on the back to feed):
        // over the highest ceiling at each place along (a tall bridge or a two-deck hall reaches up into it).
        var top = d.Decks[decks[^1]];
        double CeilAt(double z)
        {
            var c = top.Floor + top.Height;
            for (var ri = 0; ri < d.Rooms.Count; ri++)
                if (decks.Contains(d.Rooms[ri].Deck) && f.BoxOf(ri) is var bx && z >= bx[2] && z <= bx[3])
                    c = Math.Max(c, bx[5]);
            return c;
        }
        var h = f.Main;
        // (each stretch at one ceiling height a run of its own: a duct steps up over a tall room by a riser-like jog the stitch makes)
        var level = new List<(double, double)>();
        foreach (var (a0, b0) in Spans(h.Front + h.Z, h.Back + h.Z, 0.25, 2, z => f.Profile(z).Top - CeilAt(z) >= 0.45 && f.Half(z, CeilAt(z) + 0.25) >= 0.15))
        {
            var s = a0;
            for (var z = a0 + 0.25; z <= b0 + 1e-6; z += 0.25)
                if (Math.Abs(CeilAt(z) - CeilAt(s)) > 0.1)
                {
                    if (z - 0.25 - s >= 2)
                        level.Add((s, z - 0.25));
                    s = z;
                }
            if (b0 - s >= 2)
                level.Add((s, b0));
        }
        foreach (var (a, b) in level)
        {
            double minClear = double.MaxValue, topU = double.MinValue;
            for (var z = a; z <= b + 1e-6; z += 0.25)
                topU = Math.Max(topU, CeilAt(z));
            for (var z = a; z <= b + 1e-6; z += 0.25)
                minClear = Math.Min(minClear, f.Profile(z).Top - topU);
            if (minClear < 0.3)
                continue; // (a run whose ceilings step up too near the skin somewhere)
            var gun = d.Pieces.Any(p => Gun(p.Kind) && DesignScene.Spots(d, p).Any(s => s.At[1] > topU - 0.3 && s.At[2] >= a - 1 && s.At[2] <= b + 1));
            var spineCrawl = minClear >= 0.95 && gun;
            runs.Add(new Run(NetEdgeClass.DorsalDuct, 0, topU + (spineCrawl ? 0.5 : 0.25), a, b, spineCrawl ? 0.9f : 0.3f, spineCrawl ? 0.8f : 0.3f, spineCrawl, true, "dorsal"));
        }
    }

    /// <summary>A duct over each corridor's dropped ceiling (the lowest deck's, and any deck's 2.8 m tall), joined along a deck where a short room breaks it.</summary>
    private static void Soffits(ShipDesign d, Frame f, List<Run> runs)
    {
        var decks = f.MainDecks();
        foreach (var di in decks)
        {
            var mine = new List<Run>();
            for (var ri = 0; ri < d.Rooms.Count; ri++)
            {
                var r = d.Rooms[ri];
                if (r.Deck != di || r.Kind != "Corridor")
                    continue;
                var dk = d.DeckOf(r);
                if (di != decks[0] && dk.Height < 2.8)
                    continue;
                var b = f.BoxOf(ri);
                mine.Add(new Run(NetEdgeClass.SoffitDuct, (r.X0 + r.X1) / 2, b[5] - 0.18, r.Z0 + 0.15, r.Z1 - 0.15, 0.3f, 0.3f, false, true, "soffit"));
            }
            mine.Sort((a, b) => a.V0.CompareTo(b.V0));
            for (var i = 0; i < mine.Count; i++)
            {
                var r = mine[i];
                while (i + 1 < mine.Count && Math.Abs(mine[i + 1].X - r.X) < 0.6 && mine[i + 1].V0 - r.V1 <= 3)
                {
                    r.V1 = Math.Max(r.V1, mine[i + 1].V1);
                    r.U = Math.Min(r.U, mine[i + 1].U);
                    i++;
                }
                runs.Add(r);
            }
        }
    }

    /// <summary>Risers: at each Shaft room, at the engineering and reactor bulkheads, and where the player put one; each joins every run
    /// over and under it (within 1.6 m across), and is a hoist where its lowest and highest runs both carry a rail.</summary>
    private static void Risers(ShipDesign d, Frame f, List<Run> runs, List<(Run, double, Run, double, NetEdgeClass, float, float, bool)> links)
    {
        var decks = f.MainDecks();
        var at = new List<(double X, double V, double U0, double U1)>();
        const double any0 = double.MinValue, any1 = double.MaxValue;
        for (var ri = 0; ri < d.Rooms.Count; ri++)
        {
            var r = d.Rooms[ri];
            if (!decks.Contains(r.Deck))
                continue;
            if (r.Kind == "Shaft")
                at.Add(((r.X0 + r.X1) / 2, (r.Z0 + r.Z1) / 2, any0, any1));
            else if (r.Kind is "Engineering" or "Reactor" && !d.Stacked)
            {
                var x = SafeClamp(0, r.X0 + 0.3, r.X1 - 0.3);
                at.Add((x, r.Z0 + 0.3, any0, any1));
                if (runs.Any(k => k.Cls == NetEdgeClass.DorsalDuct && k.V0 <= r.Z1 - 0.3 && k.V1 >= r.Z1 - 0.3))
                    at.Add((x, r.Z1 - 0.3, any0, any1));
            }
        }
        at.RemoveAll(a => d.Network.Overrides.Any(o => o.Op == "noRiser" && Math.Abs(o.Z - a.V) < 0.6));
        foreach (var o in d.Network.Overrides)
            if (o.Op == "riser" && o.FromDeck >= 0 && o.ToDeck >= 0 && o.FromDeck < d.Decks.Count && o.ToDeck < d.Decks.Count)
            {
                double ua = f.FloorU(d.Decks[o.FromDeck]), ub = f.FloorU(d.Decks[o.ToDeck]);
                double u0 = Math.Min(ua, ub) - 1.5, u1 = Math.Max(ua + d.Decks[o.FromDeck].Height, ub + d.Decks[o.ToDeck].Height) + 1.5;
                at.Add((o.X, o.Z, u0, u1));
            }
        // (two within a metre of each other are one)
        var kept = new List<(double X, double V, double U0, double U1)>();
        foreach (var a in at)
            if (!kept.Any(k => Math.Abs(k.V - a.V) < 1 && Math.Abs(k.X - a.X) < 1))
                kept.Add(a);
        foreach (var (x, v, u0, u1) in kept)
        {
            var on = runs.Where(r => r.V0 - 0.3 <= v && r.V1 + 0.3 >= v && r.U >= u0 && r.U <= u1)
                .Where(r => Math.Abs(r.X - x) <= (r.Cls == NetEdgeClass.SideGallery ? 0.6 : 1.6)).OrderBy(r => r.U).ToList();
            if (on.Count < 2)
                continue;
            var hoist = d.Network.Overrides.LastOrDefault(o => o.Op == "rail" && o.EdgeHint == "riser")?.On ?? (on[0].Rail && on[^1].Rail);
            for (var i = 0; i + 1 < on.Count; i++)
            {
                double va = SafeClamp(v, on[i].V0, on[i].V1), vb = SafeClamp(v, on[i + 1].V0, on[i + 1].V1);
                on[i].Stops.Add(va);
                on[i + 1].Stops.Add(vb);
                links.Add((on[i], va, on[i + 1], vb, NetEdgeClass.Riser, hoist ? 0.8f : 0.4f, hoist ? 0.8f : 0.4f, hoist));
            }
        }
    }

    /// <summary>The player's rails: the last word for each kind of run.</summary>
    private static void Rails(ShipDesign d, List<Run> runs)
    {
        foreach (var o in d.Network.Overrides)
            if (o.Op == "rail")
                foreach (var r in runs)
                    if (r.Hint == o.EdgeHint)
                        (r.Rail, r.User) = (o.On, true);
    }

    /// <summary>A part of the network left apart joins the rest by a short spur, where one comes within 3 m.</summary>
    private static void Stitch(G g)
    {
        for (var pass = 0; pass < 8; pass++)
        {
            var comp = Components(g);
            var big = Biggest(comp);
            var joined = false;
            var seen = new HashSet<int>();
            for (var n = 0; n < g.N.Count; n++)
            {
                var c = comp[n];
                if (c == big || !seen.Add(c))
                    continue;
                // The closest pair: a node of this part and a point on an edge of another.
                (int Node, int E, double T, double D) best = (-1, -1, 0, double.MaxValue);
                for (var m = 0; m < g.N.Count; m++)
                {
                    if (comp[m] != c)
                        continue;
                    var p = g.P(m);
                    for (var e = 0; e < g.E.Count; e++)
                    {
                        if (comp[g.Ends[e].A] == c)
                            continue;
                        var (a, b) = g.Ends[e];
                        var t = Closest(g.P(a), g.P(b), p);
                        var dd = Dist(Lerp(g.P(a), g.P(b), t), p);
                        if (dd < best.D)
                            best = (m, e, t, dd);
                    }
                }
                if (best.Node < 0 || best.D > StitchReach)
                    continue;
                var at = g.Split(best.E, best.T, Reuse);
                g.Edge(best.Node, at, NetEdgeClass.PortBranch, 0.3f, 0.3f, false, true);
                joined = true;
                break; // (the parts again: this one is joined now)
            }
            if (!joined)
                return;
        }
    }

    private static int[] Components(G g) => Components(g.N.Count, g.Ends);

    internal static int[] Components(int n, List<(int A, int B)> ends)
    {
        var root = new int[n];
        for (var i = 0; i < n; i++)
            root[i] = i;
        int Find(int i) => root[i] == i ? i : root[i] = Find(root[i]);
        foreach (var (a, b) in ends)
            root[Find(a)] = Find(b);
        var o = new int[n];
        for (var i = 0; i < n; i++)
            o[i] = Find(i);
        return o;
    }

    private static int Biggest(int[] comp)
    {
        var count = new Dictionary<int, int>();
        foreach (var c in comp)
            count[c] = count.GetValueOrDefault(c) + 1;
        var best = -1;
        foreach (var (c, k) in count)
            if (best < 0 || k > count[best] || k == count[best] && c < best)
                best = c;
        return best;
    }

    /// <summary>The nooks: the player's, else a Main nook (on the keel under Engineering, or the run nearest the engine room, the bridge or
    /// the ship's middle) and a Fwd nook at the fore end of a keel 20 m long or more.</summary>
    private static void Nooks(ShipDesign d, Frame f, G g, List<Run> runs, ShipNetwork net)
    {
        var user = d.Network.Overrides.Where(o => o.Op == "nook").ToList();
        foreach (var o in user)
        {
            var p = new[] { o.X, o.Y, o.Z };
            var n = g.Node(p, NetNodeKind.Nook, o.Label.Length > 0 ? o.Label : "Nook");
            g.N[n].UserPlaced = true;
            var (e, t, dist) = g.Nearest(p);
            if (e >= 0 && dist <= Reach)
                g.Edge(n, g.Split(e, t, Reuse), NetEdgeClass.PortBranch, 0.3f, 0.3f, false, true, true);
        }
        // A Shell nook piece (DesignService.cs) placed in a room is a nook too, on a spur from its skirting flap to the nearest run.
        var pieces = 0;
        foreach (var p in d.Pieces)
        {
            if (p.Kind != DesignService.NookKind || DesignSeats.PlaceOf(d, p) is not { } w)
                continue;
            var at = new[] { w.O[0], w.O[1], w.O[2] };
            var n = g.Node(at, NetNodeKind.Nook, "Shell nook");
            (g.N[n].UserPlaced, g.N[n].PieceId) = (true, p.Id);
            pieces++;
            var (e, t, dist) = g.Nearest(at);
            if (e >= 0 && dist <= RoomReach)
                g.Edge(n, g.Split(e, t, Reuse), NetEdgeClass.PortBranch, 0.3f, 0.3f, false, true, true);
        }
        if (user.Count > 0 || pieces > 0 || g.N.Any(n => n.Kind == NetNodeKind.Nook) || g.E.Count == 0)
            return;
        Room? Kind(params string[] kinds) => kinds.Select(k => d.Rooms.FirstOrDefault(r => r.Kind == k)).FirstOrDefault(r => r != null);
        var keel = runs.FirstOrDefault(r => r.Cls == NetEdgeClass.KeelCrawlway);
        var home = Kind("Engineering", "Reactor") ?? Kind("Bridge");
        double[] want;
        if (keel != null)
        {
            var v = home != null ? SafeClamp((home.Z0 + home.Z1) / 2, keel.V0, keel.V1) : keel.V1 - 1;
            want = f.W(keel.X, v, keel.U);
        }
        else if (home != null)
        {
            var b = f.BoxOf(d.Rooms.IndexOf(home));
            want = f.W((b[0] + b[1]) / 2, (b[2] + b[3]) / 2, b[4]);
        }
        else
            want = f.W(0, (f.Main.Front + f.Main.Back) / 2 + (d.Stacked ? 0 : f.Main.Z), 0);
        Mark(want, "Main nook");
        if (keel != null && keel.V1 - keel.V0 >= 20)
            Mark(f.W(keel.X, keel.V0 + 0.5, keel.U), "Fwd nook");

        void Mark(double[] p, string label)
        {
            var (e, t, _) = g.Nearest(p);
            if (e < 0)
                return;
            var n = g.Split(e, t, 0.3);
            if (g.N[n].Kind != NetNodeKind.Junction)
                n = g.Split(e, Math.Clamp(t + 0.02, 0, 1), 0);
            g.N[n].Kind = NetNodeKind.Nook;
            g.N[n].Label = label;
        }
    }

    /// <summary>A hatch for each serviced piece (each of its copies), on a spur to the nearest run within 4 m.</summary>
    private static void Hatches(ShipDesign d, G g)
    {
        foreach (var p in d.Pieces)
        {
            if (!Serviced(p.Kind))
                continue;
            foreach (var (at, n) in DesignScene.Spots(d, p))
            {
                // A hull piece's hatch is 35 cm in from its skin; a room machine's over its middle.
                var w = p.At != null ? (d.Stacked ? new[] { at[0], at[1], at[2] - 0.3 } : [at[0], at[1] + 0.3, at[2]]) : [at[0] - n[0] * 0.35, at[1] - n[1] * 0.35, at[2] - n[2] * 0.35];
                var h = g.Node(w, NetNodeKind.Hatch, p.Kind);
                g.N[h].PieceId = p.Id;
                var (e, t, dist) = g.Nearest(w);
                // A piece on a body joined to the main one by an arm 0.4 m clear or more: its spur runs in through the arm.
                var main = d.Hulls[0].Id;
                var armed = p.Hull != main && d.Joins.Any(j => (j.A.Hull == p.Hull && j.B.Hull == main || j.B.Hull == p.Hull && j.A.Hull == main)
                    && Math.Min(Math.Min(j.WA, j.HA), Math.Min(j.WB, j.HB)) >= 0.4);
                if (e >= 0 && dist > Reach && !armed)
                {
                    // No run within reach: in through the room it backs onto, from that room's port (a drive behind the engine room), else
                    // the nearest run within a room's reach.
                    var port = -1;
                    var pd = RoomReach;
                    for (var i = 0; i < g.N.Count; i++)
                        if (g.N[i].Kind == NetNodeKind.Port && Dist(g.P(i), w) is var dd && dd < pd)
                            (pd, port) = (dd, i);
                    if (port >= 0)
                        g.Edge(h, port, NetEdgeClass.PortBranch, 0.3f, 0.3f, false, true);
                    else if (dist <= RoomReach)
                        g.Edge(h, g.Split(e, t, Reuse), NetEdgeClass.PortBranch, 0.3f, 0.3f, false, true);
                    continue;
                }
                if (e < 0)
                    continue;
                var rail = Gun(p.Kind) && g.E[e].HasRail;
                g.Edge(h, g.Split(e, t, Reuse), NetEdgeClass.PortBranch, rail ? 0.8f : 0.3f, rail ? 0.8f : 0.3f, rail, true);
            }
        }
    }

    /// <summary>How far a room's port (its skirting flap and the spur to it) keeps from a doorway's box, m.</summary>
    internal const double PortDoorClear = 0.3;

    /// <summary>A doorway's box in the ship's frame (x0, x1, y0, y1, z0, z1) from its entry in the checks' doors (DesignClad.DoorAt: foot,
    /// half width, top): its half width each way across the plan (the wall's way is not kept, so both), from just under its foot to just
    /// over its top.</summary>
    internal static double[] DoorwayBox(ShipDesign d, double[] q)
    {
        double h = DesignScene.DoorHalf(q) + 0.05, top = DesignScene.DoorTop(q) + 0.05;
        return d.Stacked
            ? [q[0] - h, q[0] + h, q[1] - h, q[1] + h, q[2] - top, q[2] + 0.05]
            : [q[0] - h, q[0] + h, q[1] - 0.05, q[1] + top, q[2] - h, q[2] + h];
    }

    /// <summary>Whether ship-frame point p is within <paramref name="clear"/> of any doorway's box.</summary>
    internal static bool NearDoorway(List<double[]> doorways, double[] p, double clear)
    {
        foreach (var b in doorways)
            if (p[0] > b[0] - clear && p[0] < b[1] + clear && p[1] > b[2] - clear && p[1] < b[3] + clear && p[2] > b[4] - clear && p[2] < b[5] + clear)
                return true;
        return false;
    }

    /// <summary>A wall port for each room the network passes within 3 m (a corridor's soffit grilles are its own way in).</summary>
    private static void Ports(ShipDesign d, Frame f, G g, List<double[]> doorways)
    {
        for (var ri = 0; ri < d.Rooms.Count; ri++)
        {
            var r = d.Rooms[ri];
            if (NoPort(r.Kind))
                continue;
            var b = f.BoxOf(ri);
            // The nearest point of any run to the room's box, and the box's point nearest it (the port in its wall, at the floor).
            (int E, double T, double D, double[] Q) best = (-1, 0, double.MaxValue, []);
            var byDoor = best;
            for (var e = 0; e < g.E.Count; e++)
            {
                if (g.E[e].Class == NetEdgeClass.PortBranch)
                    continue;
                var (pa, pb) = (g.P(g.Ends[e].A), g.P(g.Ends[e].B));
                for (var k = 0; k <= 16; k++)
                {
                    var t = k / 16.0;
                    var w = Lerp(pa, pb, t);
                    var (x, v, u) = f.Of(w);
                    double cx = SafeClamp(x, b[0] + 0.1, b[1] - 0.1), cv = SafeClamp(v, b[2] + 0.1, b[3] - 0.1), cu = SafeClamp(u, b[4] + 0.05, b[4] + 0.3);
                    var dd = Math.Sqrt((x - cx) * (x - cx) + (v - cv) * (v - cv) + (u - cu) * (u - cu));
                    var q = f.W(cx, cv, cu);
                    // (not in a doorway or beside one where the room has wall elsewhere: on a small ship the run nearest a room is often
                    // the one through its door's wall, and the port's flap and spur stood in the doorway)
                    if (NearDoorway(doorways, q, PortDoorClear))
                    {
                        if (dd < byDoor.D)
                            byDoor = (e, t, dd, q);
                    }
                    else if (dd < best.D)
                        best = (e, t, dd, q);
                }
            }
            if (best.E < 0 || best.D > PortReach)
                best = byDoor; // (only by a door: there, rather than no port)
            if (best.E < 0 || best.D > PortReach)
                continue;
            var at = g.Split(best.E, best.T, Reuse);
            var port = g.Node(best.Q, NetNodeKind.Port, DesignScene.Name(r));
            g.N[port].RoomId = r.Id;
            g.Edge(at, port, NetEdgeClass.PortBranch, 0.3f, 0.3f, false, true);
        }
    }

    /// <summary>
    /// The zone each room is in: its compartment (<see cref="DesignAirBounds.Compartments"/>), with compartments always open to each other
    /// (a shaft's hole, a riser's well) as one, since no flap between them would hold anything.
    /// </summary>
    internal static int[] Zones(ShipDesign d, DesignScene.Check check, out int count)
    {
        var comp = DesignAirBounds.Compartments(d, out var n);
        var root = new int[n];
        for (var i = 0; i < n; i++)
            root[i] = i;
        int Find(int i) => root[i] == i ? i : root[i] = Find(root[i]);
        foreach (var w in check.Ways)
            if (w.Kind is "shaft" or "riser" && d.Rooms.FindIndex(r => r.Id == w.A) is var a and >= 0 && d.Rooms.FindIndex(r => r.Id == w.B) is var b and >= 0)
                root[Find(comp[a])] = Find(comp[b]);
        var zone = new int[d.Rooms.Count];
        var ids = new Dictionary<int, int>();
        for (var i = 0; i < zone.Length; i++)
        {
            var c = Find(comp[i]);
            if (!ids.TryGetValue(c, out var z))
                ids[c] = z = ids.Count;
            zone[i] = z;
        }
        count = ids.Count;
        return zone;
    }

    /// <summary>The room a network point belongs to: the room it is in, else the one over or under it along the ship (a bulkhead's plane
    /// carried down through the double bottom and up through the dorsal space), else -1 (no room within a metre along).</summary>
    private static int RoomOf(ShipDesign d, Frame f, double[] w)
    {
        var (x, v, u) = f.Of(w);
        var best = -1;
        var score = double.MaxValue;
        for (var ri = 0; ri < d.Rooms.Count; ri++)
        {
            var b = f.BoxOf(ri);
            double dv = v < b[2] ? b[2] - v : v > b[3] ? v - b[3] : 0, du = u < b[4] ? b[4] - u : u > b[5] ? u - b[5] : 0, dx = x < b[0] ? b[0] - x : x > b[1] ? x - b[1] : 0;
            if (dv > 1.0)
                continue;
            var s = dv * 10 + du + dx * 0.5;
            if (s < score)
                (score, best) = (s, ri);
        }
        return best;
    }

    /// <summary>A flap valve wherever a run passes from one zone to another (a compartment's to a void's, too): along the ship, through a
    /// bulkhead's plane (carried down through the double bottom and up over the top deck), and up a riser through a deck. A run across the
    /// ship under a floor crosses no bulkhead (the rooms' side walls stop at the floor), and the spurs into rooms are the rooms' own ports.</summary>
    private static void Flaps(ShipDesign d, Frame f, G g, DesignScene.Check check)
    {
        var zone = Zones(d, check, out _);
        byte ZoneAt(double[] w) => RoomOf(d, f, w) is var ri and >= 0 ? (byte)Math.Min(254, zone[ri]) : (byte)0xFF;
        for (var e = 0; e < g.E.Count && g.N.Count < 4 * ShipNetwork.MaxNodes; e++)
        {
            if (g.E[e].Class == NetEdgeClass.PortBranch)
                continue;
            if (g.E[e].Class != NetEdgeClass.Riser && f.Of(g.P(g.Ends[e].A)) is var fa && f.Of(g.P(g.Ends[e].B)) is var fb && Math.Abs(fa.V - fb.V) < Math.Abs(fa.X - fb.X))
                continue; // (across the ship)
            var (a, b) = g.Ends[e];
            var (pa, pb) = (g.P(a), g.P(b));
            var len = Dist(pa, pb);
            if (len < 0.3)
                continue;
            var steps = Math.Max(2, (int)Math.Ceiling(len / 0.25));
            // (from a flap just placed, the first 30 cm are its own)
            var first = g.N[a].Kind == NetNodeKind.FlapValve ? Math.Min(steps, (int)Math.Ceiling(0.3 / len * steps)) : 0;
            var prev = ZoneAt(Lerp(pa, pb, (double)first / steps));
            for (var k = first + 1; k <= steps; k++)
            {
                var z = ZoneAt(Lerp(pa, pb, (double)k / steps));
                if (z == prev)
                    continue;
                var n = g.Split(e, (k - 0.5) / steps, 0.05);
                if (g.N[n].Kind is NetNodeKind.Junction or NetNodeKind.FlapValve)
                {
                    g.N[n].Kind = NetNodeKind.FlapValve;
                    (g.N[n].CompA, g.N[n].CompB) = (prev, z);
                    g.N[n].Label = $"Flap, frame {f.Of(g.P(n)).V:0.#}";
                }
                break; // (the rest of the edge is a new edge, checked in its turn)
            }
        }
    }

    /// <summary>A junction with only two edges of one kind in a straight line is no junction: the two become one edge (a long corridor
    /// stays one edge, so a frigate keeps under the caps).</summary>
    private static void Merge(G g)
    {
        var dead = new bool[g.N.Count];
        var gone = new bool[g.E.Count];
        var inc = new List<int>[g.N.Count];
        for (var i = 0; i < inc.Length; i++)
            inc[i] = [];
        for (var e = 0; e < g.E.Count; e++)
        {
            inc[g.Ends[e].A].Add(e);
            inc[g.Ends[e].B].Add(e);
        }
        static bool Same(NetEdge x, NetEdge y) => x.Class == y.Class && x.HasRail == y.HasRail && x.HasTube == y.HasTube && x.Width == y.Width && x.Height == y.Height && x.UserOverride == y.UserOverride;
        for (var n = 0; n < g.N.Count; n++)
        {
            if (g.N[n].Kind != NetNodeKind.Junction || inc[n].Count != 2)
                continue;
            int e1 = inc[n][0], e2 = inc[n][1];
            if (e1 == e2 || !Same(g.E[e1], g.E[e2]))
                continue;
            var a = g.Ends[e1].A == n ? g.Ends[e1].B : g.Ends[e1].A;
            var b = g.Ends[e2].A == n ? g.Ends[e2].B : g.Ends[e2].A;
            if (a == b)
                continue;
            var (pa, pn, pb) = (g.P(a), g.P(n), g.P(b));
            double l1 = Dist(pa, pn), l2 = Dist(pn, pb), l = Dist(pa, pb);
            if (l1 + l2 - l > 0.002 * (l1 + l2))
                continue; // (not straight)
            g.Ends[e1] = (a, b);
            gone[e2] = true;
            dead[n] = true;
            inc[n].Clear();
            inc[b].Remove(e2);
            inc[b].Add(e1);
        }
        // Compact: the nodes left in order, their edges renumbered.
        var map = new int[g.N.Count];
        var nodes = new List<NetNode>();
        for (var n = 0; n < g.N.Count; n++)
        {
            map[n] = nodes.Count;
            if (!dead[n])
                nodes.Add(g.N[n]);
        }
        var edges = new List<NetEdge>();
        var ends = new List<(int, int)>();
        for (var e = 0; e < g.E.Count; e++)
            if (!gone[e])
            {
                edges.Add(g.E[e]);
                ends.Add((map[g.Ends[e].A], map[g.Ends[e].B]));
            }
        g.N.Clear();
        g.N.AddRange(nodes);
        g.E.Clear();
        g.E.AddRange(edges);
        g.Ends.Clear();
        g.Ends.AddRange(ends);
    }

    /// <summary>Byte ids and lengths; a network past the caps is cut to them, with an error saying so.</summary>
    private static void Finish(G g, ShipNetwork net)
    {
        Merge(g);
        net.Overflow = g.N.Count > ShipNetwork.MaxNodes || g.E.Count > ShipNetwork.MaxEdges;
        if (net.Overflow)
            net.Issues.Add(("error", $"The service network has {g.N.Count} nodes and {g.E.Count} edges: at most {ShipNetwork.MaxNodes} of each (some left out)"));
        var keep = Math.Min(g.N.Count, ShipNetwork.MaxNodes);
        for (var i = 0; i < keep; i++)
        {
            g.N[i].Id = (byte)i;
            net.Nodes.Add(g.N[i]);
        }
        for (var i = 0; i < g.E.Count && net.Edges.Count < ShipNetwork.MaxEdges; i++)
        {
            var (a, b) = g.Ends[i];
            if (a >= keep || b >= keep)
                continue;
            var e = g.E[i];
            (e.Id, e.A, e.B) = ((byte)net.Edges.Count, (byte)a, (byte)b);
            e.Length = (float)Dist(g.P(a), g.P(b));
            net.Edges.Add(e);
        }
    }
}
