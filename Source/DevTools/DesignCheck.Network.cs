using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--design-check [NAME|FILE] --network</c>: the design's service network (ShipDesigner/DesignNetwork.Route.cs) routed as the designer
/// and a spawned ship route it, headless and with nothing built: its nodes and edges by kind, every run, the four stats, the checks'
/// findings and a hash of the graph (routed twice: the two must match, as every peer's must). Fails on an error finding, on a network past
/// 128 nodes or edges, on a second route that differs, and on a game-side layout whose network differs from the designer's.
/// </summary>
public static partial class DesignCheck
{
    private static void Network(Run run, ShipDesign d, string hash)
    {
        var net = DesignNetwork.Route(d);
        var again = DesignNetwork.Route(ShipDesign.FromJson(d.ToJson()));
        string Hash(ShipNetwork n)
        {
            var h = new System.Text.StringBuilder();
            foreach (var a in n.Nodes)
                h.Append(a.Id).Append((int)a.Kind).Append(Math.Round(a.X, 3)).Append(',').Append(Math.Round(a.Y, 3)).Append(',').Append(Math.Round(a.Z, 3)).Append(a.Label).Append(';');
            foreach (var e in n.Edges)
                h.Append(e.A).Append('-').Append(e.B).Append((int)e.Class).Append(e.HasRail ? 'r' : '.').Append(e.HasTube ? 't' : '.').Append(';');
            return DesignParts.HashOf(h.ToString());
        }
        var (h1, h2) = (Hash(net), Hash(again));
        Console.WriteLine($"[design] network: {net.Nodes.Count} nodes, {net.Edges.Count} edges, routed in {net.Ms:0.0} ms, hash {h1}");
        foreach (var k in Enum.GetValues<NetNodeKind>())
            if (net.Nodes.Count(a => a.Kind == k) is var c and > 0)
                Console.WriteLine($"[design]   nodes {k}: {c}{(k is NetNodeKind.Nook or NetNodeKind.FlapValve or NetNodeKind.Hatch or NetNodeKind.Port ? " (" + string.Join(", ", net.Nodes.Where(a => a.Kind == k).Select(a => $"{a.Label} z {a.Z:0.#}")) + ")" : "")}");
        foreach (var k in Enum.GetValues<NetEdgeClass>())
        {
            var es = net.Edges.Where(e => e.Class == k).ToList();
            if (es.Count == 0)
                continue;
            var zs = es.SelectMany(e => new[] { net.Nodes[e.A].Z, net.Nodes[e.B].Z }).ToList();
            var ys = es.SelectMany(e => new[] { net.Nodes[e.A].Y, net.Nodes[e.B].Y }).ToList();
            Console.WriteLine($"[design]   edges {k}: {es.Count}, {es.Sum(e => e.Length):0.0} m, z {zs.Min():0.##}..{zs.Max():0.##}, y {ys.Min():0.##}..{ys.Max():0.##}" +
                $"{(es.Any(e => e.HasRail) ? $", rail on {es.Count(e => e.HasRail)}" : "")}{(es.Any(e => e.Width >= 0.8f) ? $", crawlway {es.Count(e => e.Width >= 0.8f)}" : "")}");
        }
        if (run.Has("--network-list")) // (every edge: its ends, kind and section)
            foreach (var e in net.Edges)
            {
                var (a, b) = (net.Nodes[e.A], net.Nodes[e.B]);
                Console.WriteLine($"[design]     e{e.Id} {e.Class} {e.Width:0.##}x{e.Height:0.##}{(e.HasRail ? " rail" : "")}{(e.HasTube ? " tube" : "")}: n{a.Id} {a.Kind} ({a.X:0.##}, {a.Y:0.##}, {a.Z:0.##}) to n{b.Id} {b.Kind} ({b.X:0.##}, {b.Y:0.##}, {b.Z:0.##}), {e.Length:0.0} m");
            }
        Console.WriteLine($"[design] network stats: length {net.LengthM:0.0} m, hatches reached {net.HatchesReached}/{net.HatchesTotal}, longest trip from a nook {net.LongestTripS:0.0} s, round {net.RoundTimeS:0} s");
        foreach (var (level, text) in net.Issues)
            Console.WriteLine($"[design]   network {level}: {text}");
        // What of the network's mesh shows in a room or a doorway (past a room's lining, or in a doorway's box; corridors left out, whose
        // soffits are meant to show): none should.
        {
            var mesh = DesignService.Mesh(d, net);
            var open = DesignService.OpenSpace(d, net);
            for (var ri = d.Rooms.Count - 1; ri >= 0; ri--)
                if (d.Rooms[ri].Kind == "Corridor")
                    open.RemoveAt(ri); // (a corridor's soffit hangs under its ceiling on purpose)
            var shows = new List<(double X, double Y, double Z)>();
            for (var t = 0; t < mesh.Tris; t++)
            {
                double x = 0, y = 0, z = 0;
                for (var k = 0; k < 3; k++)
                    (x, y, z) = (x + mesh.P[t * 9 + k * 3] / 3, y + mesh.P[t * 9 + k * 3 + 1] / 3, z + mesh.P[t * 9 + k * 3 + 2] / 3);
                foreach (var b in open)
                    if (x > b[0] + 0.01 && x < b[1] - 0.01 && y > b[2] + 0.01 && y < b[3] - 0.01 && z > b[4] + 0.01 && z < b[5] - 0.01)
                    {
                        shows.Add((x, y, z));
                        break;
                    }
            }
            var places = new List<(double X, double Y, double Z, int N)>();
            foreach (var p in shows)
            {
                var i = places.FindIndex(q => Math.Abs(q.X - p.X) < 0.6 && Math.Abs(q.Y - p.Y) < 0.6 && Math.Abs(q.Z - p.Z) < 0.6);
                if (i < 0)
                    places.Add((p.X, p.Y, p.Z, 1));
                else
                    places[i] = places[i] with { N = places[i].N + 1 };
            }
            Console.WriteLine($"[design] network mesh: {mesh.Tris} triangles, {net.Doorways.Count} doorways, {shows.Count} triangles show in a room or doorway" +
                (places.Count > 0 ? ": " + string.Join("; ", places.OrderByDescending(q => q.N).Take(8).Select(q => $"{q.N} at ({q.X:0.##}, {q.Y:0.##}, {q.Z:0.##})")) : ""));
        }
        if (h1 != h2)
            run.Fail($"the network routed again from the saved design differs ({h1} against {h2})");
        if (net.Nodes.Count > ShipNetwork.MaxNodes || net.Edges.Count > ShipNetwork.MaxEdges)
            run.Fail("the network is past 128 nodes or edges");
        foreach (var (level, text) in net.Issues)
            if (level == "error")
                run.Fail("network: " + text);
        // The ship as the game makes it carries the same network (DesignParts.Air.cs).
        if (DesignParts.Elements(hash) is not null && DesignParts.AirOf(hash) is { Network: { } gn })
        {
            if (Hash(gn) != h1)
                run.Fail($"the spawned ship's network ({Hash(gn)}) differs from the designer's ({h1})");
            else
                Console.WriteLine("[design] network: the game's ship carries the same network");
        }
    }
}
