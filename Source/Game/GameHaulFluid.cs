namespace CallOfSlop;

/// <summary>
/// The fluid pass (second-opinion trial 9's step 6, 2026-11-29: "skip a year in about the time of a minute"): a long skip of the economy with
/// nobody looking, its haulers as flows instead of legs. Each hour of the skip, every route moves what its records would carry in that time
/// (records times the hour over a round trip's minutes, legs at its ship's bins' room, most needed first, at the stations' own prices and
/// margins, fuel taken as hydrogen at each end), consignments waiting at a station hop one station on along a running route, and the
/// stations' needs and making, their life, hardship and the consignments' asks step minute by minute (no bodies: a few microseconds a minute).
/// The held key sites send their goods as their holders' thinks would. Every record keeps its place in its cycle: its times move on by the
/// skip. A parts route moves its parts room of pieces a leg the same way (<c>FluidParts</c>); a route made in the skip gets its records and a
/// stopped one's go. Not in the pass: the powers' thinking otherwise and their far groups (they wait out the skip), and the fees on another
/// power's hauler. Headless (<c>--economy-sim --fluid</c>): a ship in the world
/// would be left behind by its record, so a skip with any out is refused.
/// </summary>
public sealed partial class Game
{
    /// <summary>The fluid pass's step (minutes of play): routes' flows are worked out once a step.</summary>
    private const int FluidStepMinutes = 60;

    private double[] _fluidLegs = []; // by route: the legs owed a step, the share of one carried to the next

    /// <summary>Legs the fluid pass has moved, all told (a tool's count).</summary>
    public long FluidLegs;

    /// <summary>Host, headless: <paramref name="hours"/> of play skipped by the fluid pass. False (and why): ships are out, or no space here.</summary>
    public bool EconomySkip(double hours, out string why)
    {
        if (_hauls.Count > 0 || _haulBuilds.Count > 0)
        {
            why = $"{_hauls.Count} hauler ships are out: a skip would leave them behind their records";
            return false;
        }
        if (Space == null)
        {
            why = "no space here: the routes' legs have no times";
            return false;
        }
        why = "";
        var steps = Math.Max(1, (int)Math.Round(hours * 60 / FluidStepMinutes));
        var start = EconTick;
        for (var i = 0; i < steps; i++)
        {
            RecordsSpawn(Space); // (a route made in the skip, a builder's or a new station's supply, gets its records as in play)
            for (var r = _recs.Count - 1; r >= 0; r--)
                if (StationMarkets.Haulers[_recs[r].Route].Count == 0)
                    RecordRetire(_recs[r], RecStation(_recs[r])); // (a stopped route's records go off it, as at their next station in play)
            FluidRoutes(FluidStepMinutes);
            FluidConsignments();
            if (PowersActive)
                Controllers.SitesSend(this, FluidStepMinutes); // (the held sites' goods into their holders' stations, as their thinks would send them)
            for (var m = 0; m < FluidStepMinutes; m++)
            {
                EconTick += 60 * World.TickRate;
                _needsAt = EconTick + NeedsEvery;
                StationNeedsMinute();
            }
            ConsignGraph();
        }
        // Every record on by the skip, each at the same place in its cycle.
        var by = EconTick - start;
        _recDue.Clear();
        foreach (var r in _recs)
        {
            (r.Since, r.Depart, r.Arrive, r.EscortNext) = (r.Since + by, r.Depart + by, r.Arrive + by, Math.Max(0, r.EscortNext + by));
            RecDue(r, r.State == RecState.Transit ? r.Arrive : r.Since + (long)(StationMarkets.Haulers[r.Route].Wait * World.TickRate));
        }
        for (var i = 0; i < _consigns.Count; i++)
            if (_consigns[i] is { } cn)
            {
                (cn.Since, cn.Waits) = (cn.Since + by, cn.Carrier == 0 ? cn.Waits : cn.Waits + by);
                _consigns[i] = cn;
            }
        StationsVersion++;
        return true;
    }

    /// <summary>One step of every route's flows: the legs its records fly in <paramref name="minutes"/>, each way, each a hold of goods.</summary>
    private void FluidRoutes(int minutes)
    {
        var routes = StationMarkets.Haulers;
        if (_fluidLegs.Length != routes.Length)
            Array.Resize(ref _fluidLegs, routes.Length);
        for (var ri = 0; ri < routes.Length; ri++)
        {
            var h = routes[ri];
            var n = RouteRecords(ri);
            if (n == 0 || h.Count == 0 || TemplateOf(h.Ship) is not { BulkRoom: > 0 } t)
                continue;
            var there = RecordLegMinutes(h.From, h.To);
            var back = RecordLegMinutes(h.To, h.From);
            if (there < 0 || back < 0)
                continue;
            var round = there + back + 2 * h.Wait / 60.0;
            _fluidLegs[ri] += n * minutes / Math.Max(1, round); // (legs each way this step)
            var legs = (int)_fluidLegs[ri];
            if (legs <= 0)
                continue;
            _fluidLegs[ri] -= legs;
            FluidLeg(h, h.From, h.To, h.Goods, legs, t, there);
            FluidLeg(h, h.To, h.From, h.Back, legs, t, back);
            if (h.Parts)
            {
                FluidParts(h, h.From, h.To, legs);
                FluidParts(h, h.To, h.From, legs);
            }
            FluidLegs += 2L * legs;
        }
    }

    /// <summary>
    /// <paramref name="legs"/> legs of route <paramref name="h"/> from <paramref name="from"/> to <paramref name="to"/>: their holds' worth of the route's
    /// goods (and with "needs", what the far end is short of), most needed first, as <c>HaulTrade</c> picks them; bought at the near end (nothing at
    /// its power's own station), sold at the far end; the tanks' fuel for those legs out of the near end's hydrogen.
    /// </summary>
    private void FluidLeg(StationHaulerDef h, int from, int to, byte[] listed, int legs, HaulTemplate t, double minutes)
    {
        var (fd, td) = (StationMarkets.All[from], StationMarkets.All[to]);
        if (!StationLife.Trades(fd) || td.State is MarketState.Closing or MarketState.Closed)
            return;
        var (a, b) = (MarketOfDef(from), MarketOfDef(to));
        var power = CrewPowers.Find(h.Power);
        var pw = Controllers.Powers[power];
        var (ownA, ownB) = (pw != null && StationPower(a) == power, pw != null && StationPower(b) == power);
        var far = Space is { } s && StationPlanet(s, fd) is var fp and >= 0 && fp != StationPlanet(s, td);
        // Fuel: the legs' share of a tank each, as hydrogen from the near end (a station that trades none fills it for nothing, as HaulFuel does).
        var hk = Array.FindIndex(fd.Goods, g => g.Material == _hydrogenId);
        if (hk >= 0 && hk < a.Stock.Length)
        {
            var units = (int)Math.Min(a.Stock[hk], Math.Ceiling(legs * t.FuelCap * LegFuelShare(far, minutes) / FuelPerHydrogen));
            a.Stock[hk] -= units;
        }
        var (ag, bg) = (fd.Goods, td.Goods);
        var other = ReferenceEquals(listed, h.Goods) ? h.Back : h.Goods; // (the other way's goods: never taken back for a need, as HaulTrade)
        Span<int> pick = stackalloc int[ag.Length];
        Span<int> into = stackalloc int[ag.Length];
        Span<float> want = stackalloc float[ag.Length];
        var np = 0;
        for (var k = 0; k < ag.Length && k < a.Stock.Length; k++)
        {
            if (ag[k].Sell <= 0 || a.Stock[k] <= 0)
                continue;
            var fk = Array.FindIndex(bg, g => g.Material == ag[k].Material);
            if (fk < 0 || fk >= b.Stock.Length || bg[fk].Buy <= 0 && !ownB)
                continue;
            var need = 1f - b.Stock[fk] / (float)Math.Max(1, bg[fk].Target);
            var mine = Array.IndexOf(listed, ag[k].Material) >= 0;
            if (mine ? b.Stock[fk] >= bg[fk].Most : !h.Needs || need <= 0 || a.Stock[k] <= Keeps(ag[k]) || Array.IndexOf(other, ag[k].Material) >= 0)
                continue;
            (pick[np], into[np], want[np++]) = (k, fk, need + (mine ? 0.01f : 0));
        }
        for (var i = 1; i < np; i++) // (most needed first)
            for (var j = i; j > 0 && want[j] > want[j - 1]; j--)
            {
                (want[j], want[j - 1]) = (want[j - 1], want[j]);
                (pick[j], pick[j - 1]) = (pick[j - 1], pick[j]);
                (into[j], into[j - 1]) = (into[j - 1], into[j]);
            }
        var room = (long)legs * t.BulkRoom;
        for (var i = 0; i < np && room > 0; i++)
        {
            var (k, fk) = (pick[i], into[i]);
            var spare = Array.IndexOf(listed, ag[k].Material) >= 0 ? a.Stock[k] : Math.Max(0, a.Stock[k] - Keeps(ag[k]));
            var share = RecyclingTable.Current.BinShare(ag[k].Material); // (loose ore and stone take four of a bin's units each: terrain brief C)
            var units = (int)Math.Min((long)(room * share), Math.Min(spare, Math.Max(0, bg[fk].Most - b.Stock[fk])));
            if (!ownA && ownB)
                units = Math.Min(units, Math.Max(0, bg[fk].Target - b.Stock[fk])); // (bought for its own station: up to its want, as HaulTrade loads)
            if (!ownA)
                units = pw is { Fallen: false } ? Math.Min(units, a.Afford(k, Math.Max(0, pw.Stock))) : 0;
            if (units < HaulLeastLot && !(h.Builder && units > 0 && units >= bg[fk].Most - b.Stock[fk]))
                continue; // (a handful isn't worth a hold, but a builder brings its site's last lot, as HaulTrade does)
            var cost = ownA ? 0 : a.SellCost(k, units);
            a.Stock[k] -= units;
            if (cost > 0)
            {
                pw!.Stock -= cost;
                pw.Spent += cost;
                StationMargin(a, cost);
            }
            var value = ownB ? 0 : b.BuyValue(fk, units);
            b.Stock[fk] += units;
            if (value > 0)
            {
                StationMargin(b, value);
                if (pw is { Fallen: false })
                {
                    pw.Stock += value;
                    pw.Earned += value;
                }
            }
            else if (ownB)
                StationGain(b, units * (double)TradeValues.Of(ag[k].Material) * StationLife.HubShare);
            room -= (long)MathF.Ceiling(units / share);
        }
    }

    private readonly List<(ushort Part, int N)> _fluidParts = new(16);

    /// <summary>
    /// <paramref name="legs"/> legs of parts route <paramref name="h"/> from <paramref name="from"/> to <paramref name="to"/>: up to their parts room
    /// of what the far end is short of, most needed first, bought at the near end and sold at the far end as a record's trade does (HaulParts).
    /// </summary>
    private void FluidParts(StationHaulerDef h, int from, int to, int legs)
    {
        var (fd, td) = (StationMarkets.All[from], StationMarkets.All[to]);
        if (!StationLife.Trades(fd) || td.State is MarketState.Closing or MarketState.Closed || fd.Parts.Length == 0)
            return;
        var (a, b) = (MarketOfDef(from), MarketOfDef(to));
        var power = CrewPowers.Find(h.Power);
        var pw = Controllers.Powers[power];
        var (ownA, ownB) = (pw != null && StationPower(a) == power, pw != null && StationPower(b) == power);
        _fluidParts.Clear();
        var (loaded, cost, _) = PartsLoad(from, a, to, (int)Math.Min(int.MaxValue / 2, (long)legs * h.PartsRoom), ownA, pw, 0, _fluidParts);
        if (loaded == 0)
            return;
        if (cost > 0 && pw != null)
        {
            pw.Stock -= cost;
            pw.Spent += cost;
        }
        PartsDeliver(to, b, _fluidParts, ownB, pw);
        var ng = fd.Goods.Length;
        foreach (var (part, n) in _fluidParts) // (what the far end had no room for after all goes back)
        {
            var j = Array.FindIndex(fd.Parts, x => x.Part == part);
            if (j >= 0 && ng + j < a.Stock.Length)
                a.Stock[ng + j] += n;
        }
    }

    /// <summary>One step of the consignments: each one waiting at a station goes one station on, along its route there, if a route that runs has records.</summary>
    private void FluidConsignments()
    {
        for (var i = _consigns.Count - 1; i >= 0; i--)
        {
            var cn = _consigns[i];
            if (cn.Carrier != 0)
            {
                // (aboard a record when the skip began: it gets off at the station it was bound for)
                cn.Carrier = 0;
                cn.At = cn.Next;
            }
            else
            {
                RouteFrom(cn.To, cn.Owner);
                var next = cn.At >= 0 && cn.At < _routeVia.Length ? _routeVia[cn.At] : -1;
                if (next < 0 || !RouteRuns(cn.At, next))
                {
                    _consigns[i] = cn;
                    continue;
                }
                cn.At = next;
            }
            cn.Waits = EconTick;
            if (cn.At == cn.To)
            {
                ConsignStock(cn.To, cn.Material, cn.Units);
                _consigns.RemoveAt(i);
                continue;
            }
            _consigns[i] = cn;
        }
    }

    /// <summary>Has a route between stations <paramref name="a"/> and <paramref name="b"/> (either way) records on it?</summary>
    private bool RouteRuns(int a, int b)
    {
        var hs = StationMarkets.Haulers;
        for (var r = 0; r < hs.Length; r++)
            if (hs[r].Count > 0 && RouteRecords(r) > 0 && (hs[r].From == a && hs[r].To == b || hs[r].From == b && hs[r].To == a))
                return true;
        return false;
    }
}
