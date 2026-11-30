namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The ship's power and data cables along the service network (docs/sandbox/SERVICE-NETWORK.md "Cables"; design: four-concepts/neon/07
/// section 7.3). Karl's rule (v8, v14): cables run on wall-edge brackets every 0.5 m, never in trays, so a shell (and a player reaching
/// through a duct's hatch) can see and splice them. Power comes from the reactor's or engine room's port, data from the bridge's; every
/// room's port and every serviced piece's hatch is a load of both, fed by the shortest way. The reactor's power to the bridge and the guns
/// and the bridge's data to the engine room and the guns are critical trunks: each is laid a second time, the first way's runs weighted
/// ten times, so it goes out the other gallery where there is one. Deterministic from the network alone, so every peer lays the same
/// cables with nothing sent; run with the route, never per tick.
/// </summary>
public static partial class DesignNetwork
{
    /// <summary>How much a run the first way of a critical trunk took weighs for its second (so the second goes round it where it can).</summary>
    private const float TrunkAvoid = 10f;

    private static void Cables(ShipDesign d, ShipNetwork net)
    {
        var n = net.Nodes.Count;
        if (n == 0 || net.Edges.Count == 0)
            return;
        string RoomKind(int id) => d.RoomById(id)?.Kind ?? "";
        foreach (var a in net.Nodes)
            if (a.Kind == NetNodeKind.Port && RoomKind(a.RoomId) is "Reactor" or "Engineering")
                net.PowerSources.Add(a.Id);
        foreach (var a in net.Nodes)
            if (a.Kind == NetNodeKind.Port && RoomKind(a.RoomId) == "Bridge")
                net.DataSources.Add(a.Id);
        // (no reactor or engine room: the bridge's port is the ship's power too; no bridge: the power's port carries the data; neither: the
        // main nook, so a skiff still has cables to cut)
        if (net.PowerSources.Count == 0)
            net.PowerSources.AddRange(net.DataSources);
        if (net.DataSources.Count == 0)
            net.DataSources.AddRange(net.PowerSources);
        if (net.PowerSources.Count == 0 && net.Nodes.FirstOrDefault(a => a.Kind == NetNodeKind.Nook) is { } nook)
        {
            net.PowerSources.Add(nook.Id);
            net.DataSources.Add(nook.Id);
        }
        if (net.PowerSources.Count == 0)
            return;
        Span<float> dist = stackalloc float[ShipNetwork.MaxNodes];
        Span<short> via = stackalloc short[ShipNetwork.MaxNodes];
        Span<float> weight = stackalloc float[ShipNetwork.MaxEdges];
        for (var power = 0; power < 2; power++)
        {
            var src = power == 0 ? net.PowerSources : net.DataSources;
            weight.Fill(1f);
            Ways(net, src, weight, dist, via);
            foreach (var a in net.Nodes)
            {
                if (a.Kind is not (NetNodeKind.Port or NetNodeKind.Hatch) || float.IsPositiveInfinity(dist[a.Id]))
                    continue;
                Lay(net, via, a.Id, power == 0, false);
            }
            // The critical trunks, a second time round the first way.
            foreach (var a in net.Nodes)
            {
                var critical = power == 0
                    ? a.Kind == NetNodeKind.Port && RoomKind(a.RoomId) == "Bridge" || a.Kind == NetNodeKind.Hatch && Gun(a.Label)
                    : a.Kind == NetNodeKind.Port && RoomKind(a.RoomId) is "Engineering" or "Reactor" || a.Kind == NetNodeKind.Hatch && Gun(a.Label);
                if (!critical || src.Contains(a.Id))
                    continue;
                weight.Fill(1f);
                Ways(net, src, weight, dist, via);
                if (float.IsPositiveInfinity(dist[a.Id]))
                    continue;
                // (the first way's runs, but the spurs at either end, which have no second way)
                for (var at = a.Id; via[at] >= 0;)
                {
                    var e = net.Edges[via[at]];
                    if (e.Class != NetEdgeClass.PortBranch)
                        weight[e.Id] = TrunkAvoid;
                    e.Trunk = true;
                    at = e.A == at ? e.B : e.A;
                }
                Ways(net, src, weight, dist, via);
                Lay(net, via, a.Id, power == 0, true);
            }
        }
    }

    /// <summary>Lays a cable (power or data) along the way <paramref name="via"/> found back from node <paramref name="to"/>.</summary>
    private static void Lay(ShipNetwork net, ReadOnlySpan<short> via, int to, bool power, bool trunk)
    {
        for (var at = to; via[at] >= 0;)
        {
            var e = net.Edges[via[at]];
            if (power)
                e.Power = true;
            else
                e.Data = true;
            e.Trunk |= trunk;
            at = e.A == at ? e.B : e.A;
        }
    }

    /// <summary>The shortest ways (by length times <paramref name="weight"/>) from the nodes in <paramref name="src"/>: each node's distance
    /// and the edge it is reached by (-1: a source, or none reaches it). On the stack: nothing allocated.</summary>
    private static void Ways(ShipNetwork net, List<byte> src, ReadOnlySpan<float> weight, Span<float> dist, Span<short> via)
    {
        var n = net.Nodes.Count;
        Span<bool> done = stackalloc bool[ShipNetwork.MaxNodes];
        for (var i = 0; i < n; i++)
            (dist[i], via[i]) = (float.PositiveInfinity, -1);
        foreach (var s in src)
            dist[s] = 0;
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
                var w = e.Length * weight[e.Id] + 0.01f; // (a hair for each edge: of two equal ways, the one of fewer runs, so every peer picks the same)
                if (e.A == u && dist[u] + w < dist[e.B])
                    (dist[e.B], via[e.B]) = (dist[u] + w, (short)e.Id);
                else if (e.B == u && dist[u] + w < dist[e.A])
                    (dist[e.A], via[e.A]) = (dist[u] + w, (short)e.Id);
            }
        }
    }
}
