using System.Text;

namespace CallOfSlop.ShipDesigner;

public static partial class DesignScene
{
    /// <summary>
    /// The service network of the design the scene is of (DesignNetwork.Route.cs), kept in the session's context under a key of all it
    /// reads: the bodies' shapes and decks, the rooms' plans, the pieces, risers, doors and the network's own overrides. While a room or a
    /// piece is dragged (<see cref="Light"/>) the last one is kept as it is, so a drag never waits on a route; it is routed again when let go.
    /// </summary>
    private static ShipNetwork NetworkOf(ShipDesign d, Check c, string shapes, string plans)
    {
        if (Light && Ctx.Network is { } held)
            return held.N;
        var k = new StringBuilder(shapes.Length + plans.Length + 4096).Append(shapes).Append('#').Append(plans).Append('#');
        foreach (var p in d.Pieces)
            k.Append(p.Hull).Append(':').Append(p.ToJson().ToJsonString()).Append('|');
        foreach (var r in d.Risers)
            k.Append(r.ToJson().ToJsonString());
        k.Append('#').Append(d.ManualDoors ? 'M' : 'A');
        foreach (var o in d.Doors)
            k.Append(o.A).Append(',').Append(o.B).Append(',').Append(ShipDesign.S(o.T)).Append(',').Append(o.Kind).Append(';');
        k.Append('#').Append(d.Network.ToJson().ToJsonString());
        foreach (var cb in d.Cabinets)
            k.Append('#').Append(cb.ToJson(d).ToJsonString()); // (hull cabinets: their chases, ledges and shell bays)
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
}
