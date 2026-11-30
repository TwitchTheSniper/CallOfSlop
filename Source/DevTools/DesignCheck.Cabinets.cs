using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--design-check NAME|FILE --cabinets</c> (DesignParts.Cabinets.cs, ConstructEditsCabinets.cs): the hull cabinets as built (the
/// designer's totals against the body's battery, fuel, oxygen and stores), then F with a fill in hand as a survival player does it: a
/// Fuel Cabinet into a stowage base, a Battery Drawer taken out by hand and fitted back, each read back from the body.
/// </summary>
public static partial class DesignCheck
{
    private static void Cabinets(Run run)
    {
        var (w, c) = (run.World, run.Body);
        var d = ShipDesign.FromJson(run.Text);
        var tot = DesignCabinets.Totals(d);
        Console.WriteLine($"[design] cabinets: the designer counts {tot.Columns} columns, {tot.Kwh:0} kWh, {tot.Fuel:0} L fuel, {tot.Water:0} L water, {tot.O2:0} oxygen, {tot.Air:0} m3/h air, {tot.Slots} store slots, life support {tot.LifeSupport}");
        void Read(string when)
        {
            float o2 = 0;
            var stores = 0;
            for (var i = 0; i < c.PartCount; i++)
                if (DesignParts.CabinetTierOf(c.DefOf(i), out _, out _, out var fill))
                {
                    if (c.DefOf(i).Air == AirPart.Tank)
                        o2 += c.DefOf(i).AirHolds;
                    if (c.DefOf(i).Role == PartRole.Storage && w.StoreOf(c, i) != null)
                        stores++;
                }
            Console.WriteLine($"[design] cabinets {when}: battery {c.ChargeCapacity / 3600:0.0} kWh (charge {c.Charge / 3600:0.0}), fuel {c.FuelCapacity():0} L (holds {c.Fuel:0}), oxygen tanks {o2:0}, cabinet stores {stores}");
        }
        if (c.Dirty)
            c.Rebuild();
        Read("as built");
        var hands = new ConstructEdits { InfiniteParts = false, Survival = true };
        const byte player = 0;
        int Find(string fill, int tier)
        {
            for (var i = 0; i < c.PartCount; i++)
                if (DesignParts.CabinetTierOf(c.DefOf(i), out _, out var t, out var f) && f == fill && t == tier)
                    return i;
            return -1;
        }
        string? F(int part, string? holding)
        {
            hands.Hands[player].Held = holding != null ? ConstructParts.Need(holding).Id : ConstructParts.None;
            var eye = ConstructEdits.ReachPoint(c, part, Vector3.Zero);
            return hands.Use(w, player, eye, c.Id, part);
        }
        var bodies = w.Bodies.Count;
        if (Find("STO", 0) is var sto and >= 0)
        {
            var why = F(sto, "Cabinet Fuel Cabinet");
            var now = DesignParts.CabinetTierOf(c.DefOf(sto), out _, out _, out var f) ? f : "?";
            Console.WriteLine($"[design] cabinets: a Fuel Cabinet into stowage base (part {sto}): {why ?? "done"}, it holds {now}; {w.Bodies.Count - bodies} part(s) given back as bodies");
            if (now != "FUL")
                run.Fail($"F with a Fuel Cabinet left part {sto} holding {now}");
            Read("after");
        }
        if (Find("BAT", 0) is var bat and >= 0)
        {
            var why = F(bat, null);
            var held = ConstructParts.Get(hands.Hands[player].Held)?.Name ?? "nothing";
            Console.WriteLine($"[design] cabinets: F with empty hands on a Battery Drawer (part {bat}): {why ?? "done"}, the hands hold {held}");
            if (held != "Cabinet Battery Drawer")
                run.Fail($"F on a battery drawer gave {held}");
            Read("after");
            why = F(bat, "Cabinet Battery Drawer");
            Console.WriteLine($"[design] cabinets: fitted back: {why ?? "done"}");
            Read("after");
            if (F(bat, "Cabinet Air Handler") is { } refused)
                Console.WriteLine($"[design] cabinets: an Air Handler into the base: refused, \"{refused}\"");
            else
                run.Fail("an Air Handler (mid or top only) went into a base tier");
        }
        foreach (var n in hands.Notices)
            Console.WriteLine($"[design] cabinets notice: {n.Item2}");
    }
}
