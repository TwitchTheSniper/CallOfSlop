using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--design-check NAME|FILE --stores</c> (DesignParts.Storage.cs): each storage piece's part as built (its slots, whether a Lamp fits each,
/// a bin's capacity and sealed faces), the chutes from its Smart Terminals, and what each terminal's network counts after a second.
/// </summary>
public static partial class DesignCheck
{
    private static void Stores(Run run)
    {
        var (w, c) = (run.World, run.Body);
        var lamp = ConstructParts.Need("Lamp");
        int stores = 0, terminals = 0;
        for (var i = 0; i < c.PartCount; i++)
        {
            var d = c.DefOf(i);
            if (d.Role != PartRole.Storage || !DesignParts.IsDesign(d))
                continue;
            stores++;
            if (w.StoreOf(c, i) is not { } st)
            {
                run.Fail($"part {i} ({d.Description}) has no store");
                continue;
            }
            var fit = 0;
            for (var k = 0; k < d.Slots.Length; k++)
                if (ConstructStorage.Check(d, st, k, lamp, out _) == SlotCheck.Ok)
                    fit++;
            var what = d.IsVolumeStore ? $"a box holding {ConstructStorage.Capacity(c, i)} units, sealed faces {ConstructSeal.Faces(c, i):x2}" : $"{d.Slots.Length} slots, a Lamp fits {fit}";
            Console.WriteLine($"[design] store {i}: {d.Description} {what}, {d.NamedPorts.Length} ports");
            if (d.Slots.Length > 0 && fit == 0 && !d.IsTerminal) // (nothing can be set on a terminal's tray)
                run.Fail($"part {i}: a Lamp fits none of its slots");
            if (d.IsTerminal)
                terminals++;
        }
        var chutes = 0;
        for (var r = 0; r < c.RouteCount; r++)
            if (c.Routes[r].Type == RouteType.Chute)
                chutes++;
        for (var k = 0; k < World.TickRate; k++)
            w.Step(World.Query, World.TickDt);
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i).IsTerminal && w.StoreOf(c, i) is { } st)
            {
                Console.WriteLine($"[design] terminal {i}: {st.BeaconStores} stores on its network, {(st.Busy ? "on" : "off")}");
                if (st.BeaconStores != stores - terminals)
                    run.Fail($"terminal {i} reads {st.BeaconStores} stores of {stores - terminals}");
            }
        Console.WriteLine($"[design] {stores} stores, {terminals} terminals, {chutes} chutes");
    }
}
