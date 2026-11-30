using System.Text;

namespace CallOfSlop.ShipDesigner;

public static partial class DesignScene
{
    /// <summary>
    /// The service network of the design the scene is of (DesignNetwork.Route.cs), kept in the session's context under a key of all it
    /// reads: the bodies' shapes and decks, the rooms' plans and names (a port's label), the pieces, risers, joins, doors and the network's
    /// own overrides, written field by field (JSON is not for keys). While a room or a
    /// piece is dragged (<see cref="Light"/>) the last one is kept as it is, so a drag never waits on a route; it is routed again when let go.
    /// </summary>
    private static ShipNetwork NetworkOf(ShipDesign d, Check c, string shapes, string plans)
    {
        if (Light && Ctx.Network is { } held)
            return held.N;
        var k = new StringBuilder(shapes.Length + plans.Length + 4096).Append(shapes).Append('#').Append(plans).Append('#');
        static void N(StringBuilder k, double v) => k.Append(ShipDesign.S(v)).Append(',');
        foreach (var r in d.Rooms)
            k.Append(r.Id).Append('=').Append(Name(r)).Append(';'); // (Plans leaves labels out; a room's name is its port's label)
        k.Append('#');
        foreach (var p in d.Pieces)
        {
            k.Append(p.Id).Append(':').Append(p.Kind).Append(',').Append(p.Hull).Append(',').Append(p.Copy).Append(',').Append(p.Side).Append(',')
                .Append(p.Surface).Append(',').Append(p.Mirror ? 'm' : '-').Append(p.Pair ? 'p' : '-').Append(',').Append(p.Room).Append(',');
            N(k, p.Z); N(k, p.T); N(k, p.U); N(k, p.V); N(k, p.Size); N(k, p.Turn); N(k, p.Recess);
            k.Append('|');
        }
        foreach (var r in d.Risers)
        {
            k.Append(r.Id).Append(':').Append(r.Kind).Append(',').Append(r.From).Append(',').Append(r.To).Append(',').Append(r.W).Append(',').Append(r.L).Append(',');
            N(k, r.X); N(k, r.Z);
            k.Append('|');
        }
        k.Append('#');
        foreach (var j in d.Joins)
        {
            k.Append(j.Id).Append(':');
            foreach (var e in (ReadOnlySpan<HullJoin.End>)[j.A, j.B])
            {
                k.Append(e.Hull).Append(',').Append(e.Copy).Append(',').Append(e.Side).Append(',').Append(e.Face).Append(',');
                N(k, e.Z); N(k, e.T); N(k, e.U); N(k, e.V);
            }
            k.Append('|');
        }
        k.Append('#').Append(d.ManualDoors ? 'M' : 'A');
        foreach (var o in d.Doors)
            k.Append(o.A).Append(',').Append(o.B).Append(',').Append(ShipDesign.S(o.T)).Append(',').Append(o.Kind).Append(';');
        k.Append('#').Append(d.Network.Shells).Append(';');
        foreach (var o in d.Network.Overrides)
        {
            k.Append(o.Op).Append(',').Append(o.Side).Append(',').Append(o.Deck).Append(',').Append(o.FromDeck).Append(',').Append(o.ToDeck).Append(',')
                .Append(o.Label).Append(',').Append(o.EdgeHint).Append(',').Append(o.On ? '1' : '0').Append(',');
            N(k, o.X); N(k, o.Y); N(k, o.Z); N(k, o.Z0); N(k, o.Z1);
            k.Append('|');
        }
        foreach (var cb in d.Cabinets) // (hull cabinets: their chases, ledges and shell bays)
        {
            k.Append('c').Append(cb.Id).Append(',').Append(cb.Room).Append(',').Append(cb.Side).Append(',').Append(cb.Filler ? '1' : '0').Append(cb.CutToHull ? '1' : '0').Append(',');
            N(k, cb.Z);
            k.Append(cb.Fill[0]).Append(',').Append(cb.Fill[1]).Append(',').Append(cb.Fill[2]).Append('|');
        }
        var key = k.ToString();
        if (Ctx.Network is { } hit && hit.Key == key)
            return hit.N;
        var net = DesignNetwork.Route(d, c);
        Ctx.Network = (key, net);
        return net;
    }

    /// <summary>The scene's "service" block (Plan view with its Service layer on), or nothing.</summary>
    private static void ServiceJson(ShipDesign d, Check c, string shapes, string plans, int? deck, StringBuilder sb)
    {
        if (deck is not { } dk || !Ctx.Service)
            return;
        sb.Append(",\"service\":");
        DesignNetwork.Json(d, NetworkOf(d, c, shapes, plans), dk, sb);
    }

    /// <summary>
    /// The scene's "network" block: the service network's mesh (DesignService.cs), "mesh" solid and "glow" lit, as the game draws it. Sent
    /// with a room or plan view, or the Service layer, never with the plain hull (it is inside it); null otherwise. Kept under the network's
    /// own key, so an edit that leaves the network alone sends only its key.
    /// </summary>
    private static void NetworkMeshJson(ShipDesign d, Check c, string shapes, string plans, bool inside, StringBuilder sb)
    {
        sb.Append(",\"network\":");
        if (!inside && !Ctx.Service || d.Rooms.Count == 0)
        {
            sb.Append("null");
            return;
        }
        var net = NetworkOf(d, c, shapes, plans);
        var key = DesignService.Key(net) + "|" + shapes + "|" + plans;
        sb.Append(Part("net", key, () =>
        {
            var (solid, lit) = DesignService.Mesh(d, net).SplitGlow();
            var t = new StringBuilder("{\"mesh\":");
            solid.Write(t, Made("net"));
            t.Append(",\"glow\":");
            lit.Write(t, Made("netg"));
            return t.Append('}').ToString();
        }));
    }
}
