using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The service network in Plan view (the Service layer, in the designer page and the game's editor alike: both draw the scene's "service"
/// block), and the player's edits to it (the editor's net* commands): a nook added or taken out, a riser moved, a gallery made a crawlway,
/// a rail laid or taken up. The edits are kept in the design's overrides (<see cref="NetworkSpec"/>) and the network routed again.
/// </summary>
public static partial class DesignNetwork
{
    /// <summary>The kind of run an edge is, as the rail override names it.</summary>
    public static string Hint(NetEdgeClass c) => c switch
    {
        NetEdgeClass.KeelCrawlway => "keel",
        NetEdgeClass.DoubleBottom => "underfloor",
        NetEdgeClass.SideGallery => "gallery",
        NetEdgeClass.SoffitDuct => "soffit",
        NetEdgeClass.DorsalDuct => "dorsal",
        NetEdgeClass.Riser => "riser",
        _ => "",
    };

    /// <summary>The up range (the deck's frame) whose network a deck's plan shows: from its floor to the next main deck's floor, the lowest
    /// deck from under the ship and the top deck to over it (so the keel shows on the lowest deck, a corridor's soffit on its own deck and the
    /// dorsal duct on the top one); a deck of another body, its own height and 1.5 m round it.</summary>
    public static (double U0, double U1) Band(ShipDesign d, int deck)
    {
        var f = new Frame(d);
        var decks = f.MainDecks();
        var i = decks.IndexOf(deck);
        var dk = d.Decks[deck];
        if (i < 0)
            return (f.FloorU(dk) - 1.5, f.FloorU(dk) + dk.Height + 1.5);
        return (i == 0 ? double.MinValue : f.FloorU(dk), i == decks.Count - 1 ? double.MaxValue : f.FloorU(d.Decks[decks[i + 1]]));
    }

    private static bool OnBand(ShipDesign d, (double U0, double U1) band, ShipNetwork net, NetEdge e)
    {
        var f = new Frame(d);
        double ua = f.Of([net.Nodes[e.A].X, net.Nodes[e.A].Y, net.Nodes[e.A].Z]).U, ub = f.Of([net.Nodes[e.B].X, net.Nodes[e.B].Y, net.Nodes[e.B].Z]).U;
        return Math.Max(ua, ub) >= band.U0 && Math.Min(ua, ub) < band.U1;
    }

    private static string KindName(NetNodeKind k) => k switch
    {
        NetNodeKind.Hatch => "hatch", NetNodeKind.Nook => "nook", NetNodeKind.FlapValve => "flap", NetNodeKind.TubeDiverter => "diverter",
        NetNodeKind.Port => "port", NetNodeKind.Hutch => "hutch", _ => "junction",
    };

    /// <summary>
    /// The scene's "service" block for deck <paramref name="deck"/>'s plan: the edges and nodes on it (points in the ship's frame; the views
    /// draw them at the plan's cut), the stats, and the network's findings. Both editors read only this.
    /// </summary>
    public static void Json(ShipDesign d, ShipNetwork net, int deck, StringBuilder sb)
    {
        static string P(NetNode a) => "[" + ShipDesign.S(a.X) + "," + ShipDesign.S(a.Y) + "," + ShipDesign.S(a.Z) + "]";
        var band = deck >= 0 && deck < d.Decks.Count ? Band(d, deck) : (double.MinValue, double.MaxValue);
        var shown = new HashSet<int>();
        sb.Append("{\"deck\":").Append(deck).Append(",\"edges\":[");
        var first = true;
        foreach (var e in net.Edges)
        {
            if (!OnBand(d, band, net, e))
                continue;
            shown.Add(e.A);
            shown.Add(e.B);
            sb.Append(first ? "" : ",").Append("{\"id\":").Append(e.Id).Append(",\"a\":").Append(P(net.Nodes[e.A])).Append(",\"b\":").Append(P(net.Nodes[e.B]))
              .Append(",\"cls\":").Append(DesignScene.Q(e.Class == NetEdgeClass.PortBranch ? "spur" : Hint(e.Class) is { Length: > 0 } h ? h : "duct"))
              .Append(",\"crawl\":").Append(e.Width >= 0.8f ? "true" : "false").Append(",\"rail\":").Append(e.HasRail ? "true" : "false")
              .Append(",\"tube\":").Append(e.HasTube ? "true" : "false").Append(",\"warn\":").Append(net.SinglePath.Contains(e.Id) ? "true" : "false").Append('}');
            first = false;
        }
        sb.Append("],\"nodes\":[");
        first = true;
        foreach (var a in net.Nodes)
        {
            if (!shown.Contains(a.Id) || a.Kind == NetNodeKind.Junction)
                continue;
            sb.Append(first ? "" : ",").Append("{\"id\":").Append(a.Id).Append(",\"at\":").Append(P(a)).Append(",\"kind\":").Append(DesignScene.Q(KindName(a.Kind)))
              .Append(",\"label\":").Append(DesignScene.Q(a.Label)).Append(",\"user\":").Append(a.UserPlaced ? "true" : "false").Append('}');
            first = false;
        }
        sb.Append("],\"stats\":{\"lengthM\":").Append(ShipDesign.S(net.LengthM)).Append(",\"hatchesReached\":").Append(net.HatchesReached).Append(",\"hatchesTotal\":").Append(net.HatchesTotal)
          .Append(",\"longestTripS\":").Append(ShipDesign.S(net.LongestTripS)).Append(",\"roundTimeS\":").Append(ShipDesign.S(net.RoundTimeS))
          .Append(",\"nodes\":").Append(net.Nodes.Count).Append(",\"edges\":").Append(net.Edges.Count).Append(",\"shells\":").Append(d.Network.Shells).Append("},\"issues\":[");
        for (var i = 0; i < net.Issues.Count; i++)
            sb.Append(i > 0 ? "," : "").Append("{\"level\":").Append(DesignScene.Q(net.Issues[i].Level)).Append(",\"text\":").Append(DesignScene.Q(net.Issues[i].Text)).Append('}');
        sb.Append("]}");
    }

    /// <summary>The edge drawn on deck <paramref name="deck"/>'s plan nearest plan point (x, along), within <paramref name="reach"/> m, or null.</summary>
    public static NetEdge? NearestOnDeck(ShipDesign d, ShipNetwork net, int deck, double x, double v, double reach = 1.5, Func<NetEdge, bool>? which = null)
    {
        var f = new Frame(d);
        var band = Band(d, deck);
        NetEdge? best = null;
        var bd = reach;
        foreach (var e in net.Edges)
        {
            if (!OnBand(d, band, net, e) || which != null && !which(e))
                continue;
            var (ax, av, _) = f.Of([net.Nodes[e.A].X, net.Nodes[e.A].Y, net.Nodes[e.A].Z]);
            var (bx, bv, _) = f.Of([net.Nodes[e.B].X, net.Nodes[e.B].Y, net.Nodes[e.B].Z]);
            var t = Closest([ax, av, 0], [bx, bv, 0], [x, v, 0]);
            var dd = Dist(Lerp([ax, av, 0], [bx, bv, 0], t), [x, v, 0]);
            if (dd < bd)
                (bd, best) = (dd, e);
        }
        return best;
    }

    /// <summary>
    /// The editor's network commands (DesignEditor's net* ops): <c>netNook {deck, x, z}</c> adds a nook on the run nearest the point (or
    /// takes out the player's nook there), <c>netRiser {deck, x, z, fromZ?}</c> puts a riser through every deck there (moved from fromZ:
    /// the riser there is the player's to move, or the designer's, which is then left out), <c>netCrawlway {deck, x, z}</c> makes the
    /// gallery nearest a crawlway or a duct again, <c>netRail {deck, x, z}</c> lays or takes up the rail on that kind of run, and
    /// <c>netShells {n}</c> sets the autonomous shells carried. "" when it worked, else why not.
    /// </summary>
    public static string Edit(ShipDesign d, JsonObject o)
    {
        var op = (string?)o["op"];
        var spec = d.Network;
        if (op == "netShells")
        {
            spec.Shells = Math.Clamp((int?)o["n"] ?? 0, 0, NetworkSpec.MaxShells);
            return "";
        }
        var deck = (int?)o["deck"] ?? 0;
        if (deck < 0 || deck >= d.Decks.Count)
            return "no such deck";
        double x = (double?)o["x"] ?? 0, z = (double?)o["z"] ?? 0;
        var f = new Frame(d);
        // (the point as the plan has it: x across and z along the deck; a stacked design's along is its y)
        var v = d.Stacked ? (double?)o["y"] ?? z : z;
        if (spec.Overrides.Count >= NetworkSpec.MaxOverrides && op is "netNook" or "netRiser" or "netCrawlway" or "netRail")
            return $"at most {NetworkSpec.MaxOverrides} network changes on one ship";
        switch (op)
        {
            case "netNook":
            {
                var near = spec.Overrides.FindIndex(k => k.Op == "nook" && Math.Abs(f.Of([k.X, k.Y, k.Z]).V - v) < 1 && Math.Abs(k.X - x) < 1);
                if (near >= 0)
                {
                    spec.Overrides.RemoveAt(near);
                    return "";
                }
                var net = Route(d);
                if (NearestOnDeck(d, net, deck, x, v, 4, e => e.Class != NetEdgeClass.PortBranch) is not { } e)
                    return "No service run within 4 m of there to put a nook on";
                var (a, b) = (net.Nodes[e.A], net.Nodes[e.B]);
                var pa = f.Of([a.X, a.Y, a.Z]);
                var pb = f.Of([b.X, b.Y, b.Z]);
                var t = Closest([pa.X, pa.V, 0], [pb.X, pb.V, 0], [x, v, 0]);
                var w = Lerp([a.X, a.Y, a.Z], [b.X, b.Y, b.Z], t);
                var n = spec.Overrides.Count(k => k.Op == "nook");
                spec.Overrides.Add(new NetOverride { Op = "nook", X = w[0], Y = w[1], Z = w[2], Label = n == 0 ? "Main nook" : $"Nook {n + 1}" });
                return "";
            }
            case "netRiser":
            {
                var decks = f.MainDecks();
                if (decks.Count < 2)
                    return "A riser joins decks: this ship has one";
                if (o["fromZ"] is not null)
                {
                    var from = (double)o["fromZ"]!;
                    var mine = spec.Overrides.FindIndex(k => k.Op == "riser" && Math.Abs(k.Z - from) < 1);
                    if (mine >= 0)
                        spec.Overrides.RemoveAt(mine);
                    else
                        spec.Overrides.Add(new NetOverride { Op = "noRiser", Z = from });
                }
                spec.Overrides.Add(new NetOverride { Op = "riser", X = x, Z = v, FromDeck = decks[0], ToDeck = decks[^1] });
                return "";
            }
            case "netCrawlway":
            {
                var net = Route(d);
                if (NearestOnDeck(d, net, deck, x, v, 2, e => e.Class == NetEdgeClass.SideGallery) is not { } e)
                    return "No side gallery near there: galleries run outboard of the rooms where they stop 0.35 m short of the skin";
                double va = f.Of([net.Nodes[e.A].X, net.Nodes[e.A].Y, net.Nodes[e.A].Z]).V, vb = f.Of([net.Nodes[e.B].X, net.Nodes[e.B].Y, net.Nodes[e.B].Z]).V;
                var side = Math.Sign(net.Nodes[e.A].X) is var s && s != 0 ? s : 1;
                var had = spec.Overrides.RemoveAll(k => k.Op == "crawlway" && k.Side == side && k.Deck == deck && Math.Min(k.Z1, Math.Max(va, vb)) - Math.Max(k.Z0, Math.Min(va, vb)) > 0);
                if (had == 0)
                    spec.Overrides.Add(new NetOverride { Op = "crawlway", Side = side, Deck = deck, Z0 = Math.Min(va, vb), Z1 = Math.Max(va, vb) });
                return "";
            }
            case "netRail":
            {
                var net = Route(d);
                if (NearestOnDeck(d, net, deck, x, v, 2, e => Hint(e.Class).Length > 0) is not { } e)
                    return "No service run near there";
                var hint = Hint(e.Class);
                spec.Overrides.RemoveAll(k => k.Op == "rail" && k.EdgeHint == hint);
                spec.Overrides.Add(new NetOverride { Op = "rail", EdgeHint = hint, On = !e.HasRail });
                return "";
            }
        }
        return "unknown network command";
    }
}
