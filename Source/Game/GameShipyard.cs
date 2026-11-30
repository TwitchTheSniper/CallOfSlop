using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>A ship a station's shipyard sells (Crew/Stations.json "shipyard"): a shipped Ship Designer design, for value off your tab with the
/// station's power plus goods out of the moored ship's bins.</summary>
public readonly record struct ShipyardOffer(string Design, long Tab, (byte Material, int Units)[] Goods);

/// <summary>
/// A station's shipyard (Karl, 2026-11-30: milestone 1, "The lap", step 6: "buy or build a bigger ship"; Twitch's factories will build ships
/// later, so this is a sale, not a production line). A station's <c>"shipyard"</c> lists shipped designs (Constructs/Designs) with a price: tab
/// with the station's power plus goods. Aboard a ship moored there, the station card's shipyard rows say what each costs and BUY orders one
/// (<see cref="FactionOp.StationBuyShip"/>): the server checks the tab and the moored ship's bins, takes both, and builds the design in a
/// scratch world a slice a tick (<see cref="ConstructBuild.GroundJob"/>, as a dock's rebuild: GameSandboxDock.cs); once built it joins the
/// world <see cref="YardGap"/> m ahead of the station on its orbit, moving with it, yours. A build that fails gives the tab and the goods' value
/// back on your tab. Only designs with a fuel tank are sold (a tankless design flies unfed: DesignParts.Power.cs).
/// </summary>
public sealed partial class Game
{
    /// <summary>Most offers a station's shipyard lists, and most builds under way at once on the server.</summary>
    public const int MaxYardOffers = 6, YardJobsMax = 2;

    /// <summary>How far ahead of the station (m, past both bodies' radii) a bought ship comes out.</summary>
    public const float YardGap = 60f;

    private sealed class YardJob
    {
        public required ConstructBuild.GroundJob Job;
        public byte Player;
        public ushort Station;
        public string Name = "";
        public long Paid; // tab and goods' value, given back on the tab if the build fails
        public byte Power;
    }

    private readonly List<YardJob> _yardJobs = new(YardJobsMax);

    /// <summary>Reads a station's <c>"shipyard"</c> list: <c>[{"design": NAME, "tab": N, "goods": {MATERIAL: UNITS}}]</c>. An offer whose design isn't shipped, or has no fuel tank, is left out with a log line.</summary>
    internal static ShipyardOffer[] ShipyardRead(JsonElement yard, string station)
    {
        var list = new List<ShipyardOffer>();
        foreach (var o in yard.EnumerateArray())
        {
            var name = o.GetProperty("design").GetString() ?? "";
            if (ShipDesignStore.Shipped(name) is not { } json)
            {
                Console.WriteLine($"[stations] REFUSED {station}'s shipyard offer: no shipped design named \"{name}\" (Constructs/Designs)");
                continue;
            }
            if (!json.Contains("\"Fuel tank", StringComparison.Ordinal))
            {
                Console.WriteLine($"[stations] REFUSED {station}'s shipyard offer of the {name}: it has no fuel tank, so it would fly unfed");
                continue;
            }
            var goods = new List<(byte, int)>();
            if (o.TryGetProperty("goods", out var g))
                foreach (var kv in g.EnumerateObject())
                {
                    var mat = RecyclingTable.Current.IdOf(kv.Name);
                    if (mat == 0)
                        throw new FormatException($"{station}: shipyard: no material \"{kv.Name}\"");
                    goods.Add((mat, Math.Clamp(kv.Value.GetInt32(), 1, 1_000_000)));
                }
            if (list.Count >= MaxYardOffers)
                throw new FormatException($"{station}: at most {MaxYardOffers} shipyard offers");
            list.Add(new ShipyardOffer(name, Math.Clamp(o.TryGetProperty("tab", out var t) ? t.GetInt64() : 0, 0, 100_000_000), [.. goods]));
        }
        return [.. list];
    }

    /// <summary>An offer's price in words ("1,200 ON TAB + 300 STEEL"), for the card and notices.</summary>
    public static string ShipyardPrice(in ShipyardOffer o)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var s = string.Create(inv, $"{o.Tab:N0} ON TAB");
        foreach (var (mat, units) in o.Goods)
            s += string.Create(inv, $" + {units:N0} {RecyclingTable.Current.NameOf(mat).ToUpperInvariant()}");
        return s;
    }

    /// <summary>Any peer: how many units of <paramref name="material"/> the bins of <paramref name="ship"/> hold (as heard).</summary>
    public int ShipBinUnits(Construct ship, byte material)
    {
        var n = 0;
        for (var i = 0; i < ship.PartCount; i++)
            if (ship.DefOf(i).IsBin && Constructs.StoreOf(ship, i) is { Amount: > 0 } st && st.Material == material)
                n += st.Amount;
        return n;
    }

    /// <summary>Server: <paramref name="p"/> buys offer <paramref name="k"/> of the shipyard at moored ship <paramref name="shipId"/>'s station. Null: ordered; else why not.</summary>
    private string? StationBuyShipAct(Player p, ushort shipId, int k)
    {
        if (StationTradeCheck(p, shipId, out var ship, out var st, out var m) is { } why)
            return why;
        var def = StationMarkets.All[m.Def];
        var name = StationName(st);
        if (k < 0 || k >= def.Shipyard.Length)
            return $"{name} has no shipyard offer like that";
        var o = def.Shipyard[k];
        if (_yardJobs.Count >= YardJobsMax)
            return "the shipyard is busy: try again in a moment";
        if (_yardJobs.Any(j => j.Player == p.Id))
            return "the shipyard is building a ship for you already";
        var power = StationPower(m);
        var free = SandboxInfiniteParts || StationMember(m, p);
        var tab = free ? 0 : (long)Math.Ceiling(o.Tab / StandingRate(power, p.Id));
        if (!free && TabOf(p.Id, power) < tab)
            return $"the {o.Design} costs {ShipyardPrice(o)}: the {TabPowerName(power)} owe you {TabOf(p.Id, power):N0} (trade them goods first)";
        if (!free)
            foreach (var (mat, units) in o.Goods)
                if (ShipBinUnits(ship, mat) < units)
                    return $"the {o.Design} costs {ShipyardPrice(o)}: this ship's bins hold {ShipBinUnits(ship, mat):N0} {RecyclingTable.Current.NameOf(mat)}";
        if (ShipDesignStore.Shipped(o.Design) is not { } json || DesignParts.Canon(json) is not { } text || DesignParts.Register(text) is not { } hash)
            return $"the shipyard can't build the {o.Design} ({DesignParts.LastRefusal})";
        double paid = tab;
        if (!free)
        {
            if (TabPay(p.Id, power, tab) is { } cant)
                return cant;
            foreach (var (mat, units) in o.Goods)
            {
                var left = units;
                for (var i = 0; i < ship.PartCount && left > 0; i++)
                    if (ship.DefOf(i).IsBin && Constructs.StoreOf(ship, i) is { Amount: > 0 } bin && bin.Material == mat)
                        left -= Constructs.Withdraw(ship, i, Math.Min(bin.Amount, left));
                paid += (units - left) * (double)TradeValues.Of(mat);
            }
        }
        Constructs.KeepShipDesign(hash); // (to everyone with the next flush, before the body)
        _yardJobs.Add(new YardJob { Job = new ConstructBuild.GroundJob(Constructs, DesignParts.BlueprintOf(hash, o.Design)), Player = p.Id, Station = st.Id, Name = o.Design, Paid = (long)paid, Power = power });
        StationsVersion++;
        SandboxHands.Notices.Add((p.Id, $"{name}'s shipyard is building your {o.Design} ({ShipyardPrice(o).ToLowerInvariant()}): it comes out ahead of the station."));
        Log($"[shipyard] {p.Name} bought a {o.Design} at {name} for {ShipyardPrice(o)}");
        return null;
    }

    /// <summary>Server, each tick while one is under way: the oldest shipyard build steps for <paramref name="budgetMs"/>; a finished one joins. Returns the ms it used.</summary>
    private double ShipyardTick(double budgetMs)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        var j = _yardJobs[0];
        if (j.Job.Step(budgetMs))
        {
            _yardJobs.RemoveAt(0);
            var why = ShipyardJoin(j);
            if (why != null)
            {
                TabGive(j.Player, j.Power, j.Paid); // (nothing lost: what was paid goes back on the tab)
                Log($"[shipyard] the {j.Name} for player {j.Player} didn't come out: {why}");
            }
            SandboxHands.Notices.Add((j.Player, why == null ? $"Your {j.Name} is ready, just ahead of the station. Spacewalk or fly over to board it." : $"The shipyard couldn't deliver the {j.Name} ({why}): what you paid is back on your tab."));
        }
        return System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private string? ShipyardJoin(YardJob j)
    {
        if (j.Job.Body is not { } fresh)
            return $"it couldn't be built: {j.Job.Why}";
        if (Constructs.Get(j.Station) is not { Wreck: false } st)
            return "the station went while it was built";
        if (st.Dirty)
            st.Rebuild();
        var centre = GravityFrames.Point is { } planet ? planet.Center : st.WorldCom - Vector3.UnitY * 1e6f;
        var up = Vector3.Normalize(st.WorldCom - centre);
        var fwd = st.Vel - up * Vector3.Dot(st.Vel, up);
        fwd = fwd.LengthSquared() > 1 ? Vector3.Normalize(fwd) : Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        var at = st.WorldCom + fwd * (st.Radius + fresh.Radius + YardGap);
        if (j.Job.JoinAt(at, OrbitRot(up, fwd), 0, out var why) is not { } c)
            return why.Length > 0 ? why : "the world is full";
        if (c.Dirty)
            c.Rebuild();
        c.Owner = j.Player;
        c.Vel = st.Vel;
        c.PrevPos = c.Pos;
        c.Wake();
        Constructs.Events.Add($"shipyard: the {j.Name} as construct {c.Id} for player {j.Player}");
        Log($"[shipyard] the {j.Name} is construct {c.Id}, player {j.Player}'s, {Vector3.Distance(c.WorldCom, st.WorldCom):0} m from {StationName(st)}, fuel {c.Fuel:0} L ({j.Job.CpuMs:0} ms in {j.Job.Slices} slices)");
        return null;
    }
}

public sealed partial class Game
{
    /// <summary>Window tool test state ("moorhere"): craft <paramref name="shipId"/> moored at once at the first free berth it fits of the nearest station.</summary>
    internal string MoorHereTest(ushort shipId, ushort stationId = 0)
    {
        if (Space?.Flight is not { } f || Constructs.Get(shipId) is not { } ship)
            return "no space flight, or no such craft";
        var i = f.Ships.IndexOfId(ship.SpaceShip);
        if (i < 0)
            return $"construct {shipId} isn't a ship of the flight yet";
        Construct? best = null;
        foreach (var b in Constructs.Bodies)
            if (b.IsStation && !b.Wreck && (stationId == 0 ? best == null ||  Vector3.DistanceSquared(b.WorldCom, ship.WorldCom) < Vector3.DistanceSquared(best.WorldCom, ship.WorldCom) : b.Id == stationId))
                best = b;
        if (best == null)
            return "no station";
        for (var part = 0; part < best.PartCount; part++)
        {
            var d = best.DefOf(part);
            if (!d.IsDock || !StationMoorable(best, ship, d) || !BerthFits(best, part, ship, out _) || !NavDockFree(Constructs, best, part, ship))
                continue;
            ship.Vel = best.PointVel(best.WorldCom);
            StationMoor(f, i, ship, best, part);
            return $"construct {shipId} moored at {StationName(best)}, berth {part}";
        }
        // Why not, berth by berth (2026-11-30: a Gleaner already moored at the Highport read as "every Granary berth too small"):
        // the ship itself first (moored, carried, in another world), then each berth's mass, box and whether it is taken.
        if (ship.MooredTo != 0)
            return $"construct {shipId} is moored at construct {ship.MooredTo} already: cast it off first";
        int docks = 0, heavy = 0, small = 0, taken = 0;
        for (var part = 0; part < best.PartCount; part++)
            if (best.DefOf(part).IsDock && !best.Parts[part].Broken)
            {
                docks++;
                if (ship.Mass > best.DefOf(part).DockMaxMass)
                    heavy++;
                else if (!BerthFits(best, part, ship, out _))
                    small++;
                else if (!NavDockFree(Constructs, best, part, ship))
                    taken++;
            }
        var other = docks - heavy - small - taken;
        return $"no berth of {StationName(best)}'s {docks} takes construct {shipId} ({ship.Mass / 1000:0} t, {ship.LocalMax - ship.LocalMin} m): {heavy} hold less, {small} too small, {taken} taken"
            + (other > 0 ? $", {other} fit but the ship can't moor now (carried, held, frozen, away, or no thrusters)" : "");
    }

    /// <summary>Window tool test state ("tabgive N"): the nearest station's power owes the local player <paramref name="n"/> more.</summary>
    internal string TabGiveTest(long n)
    {
        if (Local is not { } me)
            return "no local player";
        foreach (var m in StationMarketsHere.Values)
        {
            var power = StationPower(m);
            TabGive(me.Id, power, n);
            return $"the {TabPowerName(power)} owe you {TabOf(me.Id, power)}";
        }
        return "no station market";
    }
}
