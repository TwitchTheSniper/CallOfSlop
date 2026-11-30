namespace CallOfSlop;

/// <summary>
/// Refuelling at a station (Karl, 2026-11-30: milestone 1, "The lap", step 5): aboard a ship moored at a station that sells hydrogen, the station
/// card's REFUEL fills its fuel tanks from the station's hydrogen (<see cref="FuelPerHydrogen"/> litres a unit, as its haulers take it,
/// GameStationHaulers.cs), priced as a BUY of that good across the stock it moves, off your tab with the station's power. As much as the tanks
/// take, the station has and your tab pays for. Server side (<see cref="FactionOp.StationRefuel"/>).
/// </summary>
public sealed partial class Game
{
    /// <summary>Server: <paramref name="p"/> refuels moored ship <paramref name="shipId"/> at its station. Null: refuelled; else why not.</summary>
    private string? StationRefuelAct(Player p, ushort shipId)
    {
        if (StationTradeCheck(p, shipId, out var ship, out var st, out var m) is { } why)
            return why;
        var name = StationName(st);
        var cap = ship.FuelCapacity();
        if (cap <= 0)
            return "this ship has no fuel tanks";
        if (ship.Fuel >= cap - 0.5f)
            return "its tanks are full";
        var goods = StationMarkets.All[m.Def].Goods;
        var k = -1;
        for (var i = 0; i < goods.Length && k < 0; i++)
            if (goods[i].Material == _hydrogenId && goods[i].Sell > 0)
                k = i;
        if (k < 0)
            return $"{name} sells no fuel";
        if (m.Stock[k] <= 0)
            return $"{name} is out of hydrogen";
        var power = StationPower(m);
        var rate = StandingRate(power, p.Id);
        var member = StationMember(m, p);
        var want = (int)MathF.Ceiling((cap - ship.Fuel) / FuelPerHydrogen);
        var units = Math.Min(want, m.Stock[k]);
        if (!SandboxInfiniteParts && !member)
            units = Math.Min(units, m.Afford(k, TabOf(p.Id, power) * rate));
        if (units <= 0)
            return $"a tank's worth takes {m.SellAt(k) / rate * want:0} off your tab with the {TabPowerName(power)}, who owe you {TabOf(p.Id, power)}: trade them goods first";
        var cost = member ? 0 : (long)Math.Ceiling(m.SellCost(k, units) / rate);
        if (!member && TabPay(p.Id, power, Math.Min(cost, TabOf(p.Id, power))) is { } cant)
            return cant;
        m.Stock[k] -= units;
        StationMargin(m, m.SellAt(k) * units);
        StationsVersion++;
        var was = ship.Fuel;
        ship.Fuel = Math.Min(cap, ship.Fuel + units * FuelPerHydrogen);
        ship.Wake();
        SandboxHands.Notices.Add((p.Id, $"Took on {ship.Fuel - was:0} L of fuel at {name} for {cost} off your tab{(units < want ? " (all you could)" : "")}: {ship.Fuel:0} of {cap:0} L."));
        Log($"[station] {p.Name} refuelled construct {ship.Id} at {name}: {ship.Fuel - was:0} L for {units} hydrogen, {cost} off their tab");
        return null;
    }
}
