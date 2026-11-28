namespace CallOfSlop;

/// <summary>
/// A station's order for a kind (BakeKits.Skins.cs): a plain hull skin goes to a Panel Former of the station's network that has a way to the
/// station (a conveyor, a bed rolled through, its own pick pad), else, at a works whose formers all stand on lines that end at other stations
/// (Zero Day Works II's main station: the ship slicer's pieces, Sean 2026-11-28), to an oven as a skin bake, which the oven's own kit station
/// orders of its line's former and rolls out to this station's pads. Everything else is ordered as <see cref="OrderFor"/> has it.
/// </summary>
public static partial class ConstructStation
{
    /// <summary>Server: <see cref="ConstructCrafting.Place"/> of <paramref name="n"/> of kind <paramref name="d"/> at station <paramref name="t"/>. Null, or why not.</summary>
    internal static string? PlaceKind(ConstructWorld world, Construct c, int t, ConstructPartDef d, int n)
    {
        var o = OrderFor(d, n);
        if (!o.IsPanel || !BakeKits.IsSkin(d) || FormerBrings(world, c, t, o) || BakeKits.SkinOrder(d.Name, n) is not { } skin)
            return ConstructCrafting.Place(world, c, t, o);
        if (ConstructCrafting.Place(world, c, t, skin) is not { } no)
            return null;
        return ConstructCrafting.Place(world, c, t, o) is { } no2 ? $"{no2} (and no Bake Oven hands it on: {no})" : null; // (no oven takes it: the former's order, as before)
    }

    /// <summary>
    /// Is there a Panel Former on station <paramref name="t"/>'s network that would take order <paramref name="o"/> and whose pieces can reach the
    /// station (<see cref="ConstructLogisticsPlan.Leads"/> to it or to one of its own pick pads)? A station with no oven on its network keeps
    /// the former's order whatever the answer (nothing else could make the skin).
    /// </summary>
    private static bool FormerBrings(ConstructWorld world, Construct c, int t, in WorkOrder o)
    {
        var net = ConstructCrafting.NetOf(world, c, t);
        var oven = false;
        for (var i = 0; i < net.MachineN && !oven; i++)
            oven = c.DefOf(net.Machines[i]).IsBakeOven;
        if (!oven)
            return true;
        Span<ushort> pads = stackalloc ushort[MaxOwnPads];
        var np = OwnPads(c, t, pads);
        for (var i = 0; i < net.MachineN; i++)
        {
            var m = net.Machines[i];
            if (!c.DefOf(m).IsPanelFormer || WorkOrders.Refusal(world, c, m, o) != null) // (a former's skin or a Laser Cutter's cut plate: its refusal says which)
                continue;
            if (ConstructLogisticsPlan.Leads(c, m, t))
                return true;
            for (var k = 0; k < np; k++)
                if (ConstructLogisticsPlan.Leads(c, m, pads[k]))
                    return true;
        }
        return false;
    }
}
