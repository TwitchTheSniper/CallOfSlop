namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The service network's checks and stats (four-concepts/neon/06 section 6.6), worked out with each route: a single-path feed from the power
/// or the bridge, a hatch no nook reaches, a compartment with no way in for a shell, a riser with no rungs, a run past a reactor unshielded,
/// more shells than the nooks' pod spaces; and the network's length, the hatches reached, the longest trip from a nook and a round's time.
/// The paths are found over at most 128 nodes on the stack: nothing is allocated per path.
/// </summary>
public static partial class DesignNetwork
{
    /// <summary>Micro Shell Pods a nook holds.</summary>
    public const int PodsPerNook = 4;

    /// <summary>The shortest walk (metres) from any node marked in <paramref name="source"/> to every node, leaving out edge
    /// <paramref name="skip"/> (-1 none); <see cref="float.PositiveInfinity"/> where none reaches.</summary>
    public static void Paths(ShipNetwork net, ReadOnlySpan<bool> source, Span<float> dist, int skip = -1)
    {
        var n = net.Nodes.Count;
        Span<bool> done = stackalloc bool[ShipNetwork.MaxNodes];
        for (var i = 0; i < n; i++)
            dist[i] = source[i] ? 0 : float.PositiveInfinity;
        for (var round = 0; round < n; round++)
        {
            var u = -1;
            for (var i = 0; i < n; i++)
                if (!done[i] && !float.IsPositiveInfinity(dist[i]) && (u < 0 || dist[i] < dist[u]))
                    u = i;
            if (u < 0)
                break;
            done[u] = true;
            foreach (var e in net.Edges)
            {
                if (e.Id == skip)
                    continue;
                int a = e.A, b = e.B;
                if (a == u && dist[u] + e.Length < dist[b])
                    dist[b] = dist[u] + e.Length;
                else if (b == u && dist[u] + e.Length < dist[a])
                    dist[a] = dist[u] + e.Length;
            }
        }
    }

    private static void Checks(ShipDesign d, Frame f, ShipNetwork net)
    {
        var n = net.Nodes.Count;
        Span<bool> src = stackalloc bool[ShipNetwork.MaxNodes];
        Span<float> dist = stackalloc float[ShipNetwork.MaxNodes];
        Span<float> cut = stackalloc float[ShipNetwork.MaxNodes];
        double Frame(NetNode a) => f.Of([a.X, a.Y, a.Z]).V;
        double EdgeFrame(NetEdge e) => (Frame(net.Nodes[e.A]) + Frame(net.Nodes[e.B])) / 2;
        string RoomKind(int id) => d.RoomById(id)?.Kind ?? "";
        var hatch = (NetNode a) => a.Kind == NetNodeKind.Hatch;

        foreach (var e in net.Edges)
            net.LengthM += e.Length;

        // Hatches reached from the nooks, the longest trip and a round (nearest hatch next, back to the main nook at the end).
        var nooks = net.Nodes.Where(a => a.Kind == NetNodeKind.Nook).ToList();
        foreach (var a in net.Nodes)
            src[a.Id] = a.Kind == NetNodeKind.Nook;
        Paths(net, src, dist);
        var reached = new List<NetNode>();
        foreach (var a in net.Nodes)
        {
            if (!hatch(a))
                continue;
            net.HatchesTotal++;
            if (float.IsPositiveInfinity(dist[a.Id]))
                net.Issues.Add(("error", nooks.Count == 0 ? $"Hatch unreachable from any nook: {a.Label} (the ship has no nook)" : $"Hatch unreachable from any nook: {a.Label} at frame {Frame(a):0.#}"));
            else
            {
                reached.Add(a);
                net.LongestTripS = Math.Max(net.LongestTripS, dist[a.Id] / ShipNetwork.WalkSpeed);
            }
        }
        net.HatchesReached = reached.Count;
        if (nooks.Count > 0 && reached.Count > 0)
        {
            var home = nooks.FirstOrDefault(a => a.Label == "Main nook") ?? nooks[0];
            var left = new List<NetNode>(reached);
            var at = home;
            double walk = 0;
            while (left.Count > 0)
            {
                src.Clear();
                src[at.Id] = true;
                Paths(net, src, dist);
                var next = left[0];
                foreach (var a in left)
                    if (dist[a.Id] < dist[next.Id])
                        next = a;
                walk += dist[next.Id];
                left.Remove(next);
                at = next;
            }
            src.Clear();
            src[at.Id] = true;
            Paths(net, src, dist);
            walk += float.IsPositiveInfinity(dist[home.Id]) ? 0 : dist[home.Id];
            net.RoundTimeS = walk / ShipNetwork.WalkSpeed + ShipNetwork.ServiceSeconds * reached.Count;
        }

        // A single-path feed: an edge whose loss cuts a hatch or a room's port off from the power (the engine room or reactor's port) or
        // the bridge's data (the bridge's port).
        foreach (var (kinds, what) in new[] { (new[] { "Reactor", "Engineering" }, "power"), (new[] { "Bridge" }, "bridge data") })
        {
            src.Clear();
            var any = false;
            foreach (var a in net.Nodes)
                if (a.Kind == NetNodeKind.Port && kinds.Contains(RoomKind(a.RoomId)))
                    any = src[a.Id] = true;
            if (!any)
                continue;
            Paths(net, src, dist);
            var found = new List<NetEdge>();
            foreach (var e in net.Edges)
            {
                if (e.Class == NetEdgeClass.PortBranch)
                    continue;
                Paths(net, src, cut, e.Id);
                var lost = false;
                foreach (var a in net.Nodes)
                    lost |= a.Kind is NetNodeKind.Hatch or NetNodeKind.Port && !float.IsPositiveInfinity(dist[a.Id]) && float.IsPositiveInfinity(cut[a.Id]);
                if (lost)
                {
                    found.Add(e);
                    net.SinglePath.Add(e.Id);
                }
            }
            foreach (var e in found.Take(4))
                net.Issues.Add(("warn", $"Single-path feed: {what} through the {Name(e.Class)} at frame {EdgeFrame(e):0.#}"));
            if (found.Count > 4)
                net.Issues.Add(("warn", $"Single-path feed: {what} through {found.Count - 4} more runs (a second way round, such as a gallery on the other side, doubles it)"));
        }

        // A compartment with no way in for a shell: no port of its own and no run through it.
        var comp = DesignAirBounds.Compartments(d, out var comps);
        for (var c = 0; c < comps; c++)
        {
            var rooms = Enumerable.Range(0, d.Rooms.Count).Where(i => comp[i] == c).ToList();
            if (rooms.All(i => d.Rooms[i].WallThick < 0.005))
                continue; // (a room with no walls holds no air)
            var access = net.Nodes.Any(a => a.Kind == NetNodeKind.Port && rooms.Any(i => d.Rooms[i].Id == a.RoomId)
                || a.Kind != NetNodeKind.FlapValve && rooms.Any(i => Inside(f.BoxOf(i), f.Of([a.X, a.Y, a.Z]))));
            if (!access)
                net.Issues.Add(("warn", $"Compartment {DesignScene.Name(d.Rooms[rooms[0]])}{(d.Decks.Count > 1 ? $" (deck {d.Rooms[rooms[0]].Deck + 1})" : "")} has no service access"));
        }

        // A riser taller than a step with no rungs (they are every 0.25 m: only a bad override gets here).
        foreach (var e in net.Edges)
        {
            if (e.Class != NetEdgeClass.Riser)
                continue;
            var span = Math.Abs(f.Of([net.Nodes[e.A].X, net.Nodes[e.A].Y, net.Nodes[e.A].Z]).U - f.Of([net.Nodes[e.B].X, net.Nodes[e.B].Y, net.Nodes[e.B].Z]).U);
            if (span > 0.3 && (int)(span / 0.25) == 0)
                net.Issues.Add(("error", $"Riser at frame {EdgeFrame(e):0.#} has no rungs"));
        }

        // A bare run within 1.5 m of a reactor room's walls.
        for (var ri = 0; ri < d.Rooms.Count; ri++)
        {
            if (d.Rooms[ri].Kind != "Reactor")
                continue;
            var b = f.BoxOf(ri);
            var bare = new List<double>();
            foreach (var e in net.Edges)
            {
                if (e.Shielded)
                    continue;
                var near = false;
                for (var k = 0; k <= 8 && !near; k++)
                {
                    var w = Lerp([net.Nodes[e.A].X, net.Nodes[e.A].Y, net.Nodes[e.A].Z], [net.Nodes[e.B].X, net.Nodes[e.B].Y, net.Nodes[e.B].Z], k / 8.0);
                    near = BoxDist(b, f.Of(w)) <= 1.5;
                }
                if (near)
                    bare.Add(EdgeFrame(e));
            }
            if (bare.Count > 0)
                net.Issues.Add(("warn", $"Unshielded service route past Reactor at frame {bare.Min():0.#}{(bare.Count > 1 ? $" ({bare.Count} runs within 1.5 m of it, frames {bare.Min():0.#} to {bare.Max():0.#})" : "")}"));
        }

        // More autonomous shells than the nooks' pods hold.
        if (d.Network.Shells > nooks.Count * PodsPerNook)
            net.Issues.Add(("warn", $"More shells ({d.Network.Shells}) than nook pod spaces ({nooks.Count * PodsPerNook})"));
    }

    private static bool Inside(double[] b, (double X, double V, double U) p) =>
        p.X >= b[0] && p.X <= b[1] && p.V >= b[2] && p.V <= b[3] && p.U >= b[4] && p.U <= b[5];

    private static double BoxDist(double[] b, (double X, double V, double U) p)
    {
        double dx = Math.Max(0, Math.Max(b[0] - p.X, p.X - b[1])), dv = Math.Max(0, Math.Max(b[2] - p.V, p.V - b[3])), du = Math.Max(0, Math.Max(b[4] - p.U, p.U - b[5]));
        return Math.Sqrt(dx * dx + dv * dv + du * du);
    }

    /// <summary>An edge class's name for the player (ASCII).</summary>
    public static string Name(NetEdgeClass c) => c switch
    {
        NetEdgeClass.KeelCrawlway => "keel crawlway",
        NetEdgeClass.DoubleBottom => "double bottom",
        NetEdgeClass.SideGallery => "side gallery",
        NetEdgeClass.SoffitDuct => "corridor soffit",
        NetEdgeClass.DorsalDuct => "dorsal duct",
        NetEdgeClass.Riser => "riser",
        NetEdgeClass.Chase => "cabinet chase",
        NetEdgeClass.Ledge => "cabinet ledge",
        NetEdgeClass.SillDuct => "sill duct",
        _ => "spur",
    };
}
