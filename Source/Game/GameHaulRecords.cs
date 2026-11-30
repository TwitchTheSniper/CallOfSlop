using System.Numerics;
using CallOfSlop.Space;

namespace CallOfSlop;

/// <summary>
/// Station haulers as records (Karl, 2026-11-22: far things as "a datapoint", so a world can run its economy for hundreds of years with
/// thousands of haulers; second-opinion trial 9's migration, 2026-11-29). A <see cref="HaulerRecord"/> is the hauler: its route and leg,
/// its fuel, its escorts as a count and what it carries as a manifest of its stores. It is saved with the markets (its own 32-bit id, never
/// a construct id) and lives on the economy clock (<see cref="EconTick"/>, 64-bit), so neither the server tick's wrap nor a world change
/// loses it. Out of everyone's sight it is nothing but the record: a leg is two times on <see cref="_recDue"/> (set out, come in), and its
/// trade at a station runs the real <c>HaulTrade</c> on a copy of its ship kept off the world (<see cref="HaulTemplate"/>: its bins and
/// holds take the manifest in and give it back), so the market rules are the same whether anyone sees it or not.
/// <para>
/// The boundary (<see cref="RecordMaterialise"/>, <see cref="RecordCollapse"/>): a record coming in to a station in this world with a person
/// within <see cref="HaulSeeRange"/> of it is built out of their sight behind the station (its manifest in its bins, its escorts with it) and
/// flies in and docks as a ship (GameStationHaulers.cs); a ship with nobody within <see cref="HaulCollapseRange"/> of it or its escorts for
/// the far layer's collapse time is taken off the world back into its record. It shares the far layer's (CrewTerritory.cs) people, its
/// collapse time and its cap on bodies out at once (<see cref="PowerControllers.OtherBodies"/>), and goes the same way (<see cref="FarRemove"/>).
/// </para>
/// </summary>
public sealed partial class Game
{
    /// <summary>
    /// The economy's clock: server ticks of play since the game began, 64-bit (the server tick is a uint and wraps after 2.27 years at 60 Hz;
    /// this one runs for billions). Every station, hauler and consignment time is on it; saved with the markets, so it goes on across worlds and loads.
    /// </summary>
    public long EconTick;

    private enum RecState : byte { Docked, Transit, Building, Live }

    /// <summary>A store's contents in a record's manifest: a bin's bulk, a container's slots, a Storage Volume's parts by kind.</summary>
    private sealed class HoldStore
    {
        public int Part;
        public string Name = ""; // its part's name (markets version 6): a hold finds its store again by it when the blueprint's steps have moved (a Zero Day's turrets gaining trunks)
        public byte Material;
        public int Amount;
        public ushort[]? Slot;
        public byte[]? SlotN, SlotRot;
        public ushort[]? Kind;
        public int[]? KindN;
    }

    /// <summary>A station hauler: the truth of it, whether a ship of it is in the world or not.</summary>
    private sealed class HaulerRecord
    {
        public uint Id;
        public int Route;
        public bool AtTo; // the station it is at or bound for: false, its route's first ("from"); true, its second ("to")
        public RecState State;
        public long Since, Depart, Arrive; // econ ticks: at a station since; on a leg, set out and comes in
        public uint Gen; // its due event's (a stale one in the heap is skipped)
        public float Fuel;
        public int Escorts; // escorts with it
        public long EscortNext; // when a lost escort may be replaced
        public readonly List<HoldStore> Hold = new(4);
        public readonly List<(ushort Part, int N)> Parts = new(0); // a parts route's pieces aboard, as a note (GameStationHaulers.HaulParts): by part, never in its holds
        public ushort Live; // its ship's construct while it is in the world (State Live or Building)
        public long UnseenSince; // its ship: nobody near it since (0: someone is)
        public string Last = "";
    }

    private readonly List<HaulerRecord> _recs = new(64);
    private readonly Dictionary<uint, HaulerRecord> _recById = new(64);
    private readonly PriorityQueue<(HaulerRecord Rec, uint Gen), long> _recDue = new();
    private uint _recNext = 1;
    private int[] _routeRecs = []; // by route: its records

    /// <summary>Legs set out on as records since the game began (a tool's count).</summary>
    public int RecordLegs;

    /// <summary>The fast clock (<see cref="EconomyFastSecond"/>): nobody looks, so nothing is built; every due record is taken at once.</summary>
    public bool HaulFast;

    /// <summary>A record coming in to a station with a person this near it (m) is built and flies in; within this of none of a ship or its escorts (m), it goes back to its record.</summary>
    private const float HaulSeeRange = 32000, HaulCollapseRange = 14000;

    /// <summary>Due records taken a tick in play (the rest wait a tick: arrivals don't add up in one).</summary>
    private const int RecordsPerTick = 16;

    /// <summary>A leg round one planet: the docking's minutes on top of the phasing, and the least and most it takes.</summary>
    private const double LedgerDockMinutes = 3, LedgerLeast = 5, LedgerMost = 60;

    /// <summary>The share of a full tank a leg round one planet of an hour or more burns (one between planets burns <c>HaulFarFuel</c>).</summary>
    private const float LedgerNearFuel = 0.1f;

    /// <summary>
    /// The share of a full tank a leg of <paramref name="minutes"/> burns: between planets <c>HaulFarFuel</c>; round one planet
    /// <see cref="LedgerNearFuel"/> for an hour's leg, less for a shorter one (a tenth of that at least). A 5-minute hop between two stations
    /// over one planet burned a tenth of a tank, and the haulers burned 85% of the system's hydrogen (2026-11-29).
    /// </summary>
    private static float LegFuelShare(bool far, double minutes) => far ? HaulFarFuel : LedgerNearFuel * (float)Math.Clamp(minutes / 60.0, 0.1, 1);

    /// <summary>How far behind its station (on the station's orbit) a record comes up as a ship (m): out of everyone's sight from there.</summary>
    private const float LedgerBehindSeen = 20000;

    // ---- People: one list a tick, shared with the far layer's boundary ----

    private readonly Vector3[] _farPeople = new Vector3[64];
    private int _farPeopleN;
    private long _farPeopleAt = -1;

    /// <summary>Where people are this tick (players and what they ride or look from: InterestPoints), read once a tick whatever asks.</summary>
    private ReadOnlySpan<Vector3> FarPeople()
    {
        if (_farPeopleAt != EconTick)
        {
            _farPeopleN = InterestPoints(_farPeople);
            if (_standInStation >= 0 && EconTick < _standInUntil && _farPeopleN < _farPeople.Length && Constructs.Get(StationBodyOf(_standInStation)) is { } st)
                _farPeople[_farPeopleN++] = st.WorldCom + new Vector3(0, 300, 0); // (a tool's person by a station: EconomySimCheck --person-at)
            _farPeopleAt = EconTick;
        }
        return _farPeople.AsSpan(0, _farPeopleN);
    }

    private int _standInStation = -1;
    private long _standInUntil;

    /// <summary>The economy sim's <c>--person-at STATION[:MINUTES]</c>: a person stands 300 m off that station for that many minutes of play (to see haulers come in as ships and go back to records).</summary>
    internal string EconomySimPerson(string what)
    {
        var bits = what.Split(':');
        var d = StationMarkets.Find(bits[0]);
        if (d < 0)
            return $"--person-at {what}: no such station";
        var minutes = bits.Length > 1 && double.TryParse(bits[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 1e9;
        (_standInStation, _standInUntil) = (d, EconTick + (long)(minutes * 60 * World.TickRate));
        return FormattableString.Invariant($"--person-at: a person by {StationMarkets.All[d].Name} for {minutes:0} minutes of play");
    }

    /// <summary>
    /// The economy sim's <c>--save-check</c>: the markets section written, read back over a cleared economy and written again; the records' bytes
    /// must come back the same (the clock, every record's leg, fuel, escorts and hold).
    /// </summary>
    internal string EconomySimSaveCheck()
    {
        var before = new SaveWriter(1024);
        RecordsWrite(before);
        var a = before.Span.ToArray();
        var bytes = MarketsBytes(true) ?? [];
        var (recs, held, clock) = (_recs.Count, _recs.Sum(r => HoldBulk(r.Hold) + r.Parts.Sum(p => p.N)), EconTick);
        RecordsClear();
        var wrap = new SaveWriter(bytes.Length + 8);
        wrap.I32(bytes.Length).Bytes(bytes);
        WorldReadMarkets(new SaveReader(wrap.Span.ToArray()), stock: true);
        var after = new SaveWriter(1024);
        RecordsWrite(after);
        var same = a.AsSpan().SequenceEqual(after.Span);
        return $"--save-check: {recs} records ({held} units aboard, clock {clock}) wrote {a.Length} bytes; read back {_recs.Count} records ({_recs.Sum(r => HoldBulk(r.Hold) + r.Parts.Sum(p => p.N))} units, clock {EconTick}): {(same ? "the same" : "DIFFERENT")}";
    }

    /// <summary>The economy sim: hauler ships out now, and records.</summary>
    internal string EconomySimShips() => $"{_hauls.Count} hauler ships and {_escorts.Count} escorts out, {_recs.Count} records";

    /// <summary>Is a person within <paramref name="range"/> of <paramref name="at"/>?</summary>
    private bool LedgerSeesAt(Vector3 at, float range)
    {
        foreach (var p in FarPeople())
            if (Vector3.DistanceSquared(p, at) < range * range)
                return true;
        return false;
    }

    /// <summary>A far ship's body goes, its crew and what it carries with it, out of everyone's sight (a far group's collapse and a hauler's).</summary>
    private void FarRemove(Construct c, string why)
    {
        for (var i = Constructs.Bodies.Count - 1; i >= 0; i--)
            if (Constructs.Bodies[i] is { } b && b.CarriedBy == c.Id && b.Owner == c.Owner)
                FarRemove(b, why); // (its own craft: another's gripping it is let go)
            else if (Constructs.Bodies[i] is { } other && other.CarriedBy == c.Id)
                other.CarriedBy = 0;
        if (Crew.ShipOf(c.Id) is { } s)
            Crew.Disband(s, Constructs, this, why);
        if (NavOf(c.Id) is { } o)
            NavEnd(o, c, why);
        if (c.MooredTo != 0)
            c.MooredTo = 0;
        Constructs.Remove(c, quiet: true);
    }

    // ---- The template: a copy of a route's ship off the world, for a record's trades ----

    /// <summary>A hauler blueprint built once a game on a world of its own (nothing steps, saves or sends it): its fuel's capacity, and stores that hold a record's manifest for a trade.</summary>
    private sealed class HaulTemplate
    {
        public required ConstructBuild.GroundJob Job;
        public Construct? Body;
        public bool Failed;
        public float FuelCap;
        public int[] Stores = [];
        public int BulkRoom; // its bins' room, all told (the fluid pass)
        public ConstructWorld W => Job.Scratch;
    }

    private readonly Dictionary<string, HaulTemplate> _haulTemplates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The template of blueprint <paramref name="ship"/>, ready (null: being built, a slice a tick: <see cref="TemplatesTick"/>; or it can't be).</summary>
    private HaulTemplate? TemplateOf(string ship)
    {
        if (_haulTemplates.TryGetValue(ship, out var t))
            return t.Body != null ? t : null;
        if (ConstructBuild.FindBlueprint(ship) is not { } bp)
        {
            _haulTemplates[ship] = new HaulTemplate { Job = null!, Failed = true };
            Log($"[haul] no blueprint {ship}: its routes have no haulers");
            return null;
        }
        _haulTemplates[ship] = new HaulTemplate { Job = new ConstructBuild.GroundJob(Constructs, bp) };
        return null;
    }

    /// <summary>Host, each tick: a template being built steps for <paramref name="budgetMs"/> (headless fast runs: at once).</summary>
    private void TemplatesTick(double budgetMs)
    {
        foreach (var (name, t) in _haulTemplates)
        {
            if (t.Body != null || t.Failed)
                continue;
            if (budgetMs < double.MaxValue ? !t.Job.Step(budgetMs) : !StepAll(t.Job))
                return;
            if (t.Job.Body is not { } body)
            {
                t.Failed = true;
                Log($"[haul] the {name} for station records didn't build: {t.Job.Why}");
                return;
            }
            if (body.Dirty)
                body.Rebuild();
            var stores = new List<int>();
            for (var i = 0; i < body.PartCount; i++)
                if (t.W.StoreOf(body, i) != null)
                {
                    stores.Add(i);
                    if (body.DefOf(i).IsBin)
                        t.BulkRoom += ConstructStorage.Capacity(body, i);
                }
            (t.Stores, t.FuelCap, t.Body) = (stores.ToArray(), body.FuelCapacity(), body);
            Log($"[haul] the {name} is ready for station records: {body.PartCount} parts, {stores.Count} stores ({t.BulkRoom} units of bins), {t.FuelCap:0} L of fuel");
            return;
        }

        static bool StepAll(ConstructBuild.GroundJob j)
        {
            while (!j.Step(1000))
            {
            }
            return true;
        }
    }

    // ---- The manifest: a ship's stores into a record and back ----

    /// <summary>What <paramref name="c"/>'s stores hold (bins, containers' slots, volumes' parts) into <paramref name="into"/>, the empty ones left out.</summary>
    private static void HoldRead(ConstructWorld w, Construct c, List<HoldStore> into)
    {
        into.Clear();
        for (var i = 0; i < c.PartCount; i++)
        {
            if (w.StoreOf(c, i) is not { } st)
                continue;
            var slots = 0;
            for (var k = 0; k < st.SlotCount; k++)
                if (st.Def[k] != ConstructParts.None && st.Count[k] > 0)
                    slots++;
            if (st.Amount <= 0 && st.KindN == 0 && slots == 0)
                continue;
            var h = new HoldStore { Part = i, Name = c.DefOf(i).Name, Material = st.Amount > 0 ? st.Material : (byte)0, Amount = Math.Max(0, st.Amount) };
            if (slots > 0)
            {
                (h.Slot, h.SlotN, h.SlotRot) = (new ushort[st.SlotCount], new byte[st.SlotCount], new byte[st.SlotCount]);
                for (var k = 0; k < st.SlotCount; k++)
                    (h.Slot[k], h.SlotN[k], h.SlotRot[k]) = (st.Def[k], st.Count[k], st.Rot[k]);
            }
            if (st.KindN > 0)
            {
                (h.Kind, h.KindN) = (new ushort[st.KindN], new int[st.KindN]);
                for (var k = 0; k < st.KindN; k++)
                    (h.Kind[k], h.KindN[k]) = (st.KindDef![k], st.KindCount![k]);
            }
            into.Add(h);
        }
    }

    /// <summary>
    /// A record's manifest into <paramref name="c"/>'s stores (each by its part: the same blueprint), every other bulk, slot and part kind they held
    /// emptied first. A store the ship doesn't have at that part, or that won't take what was there, is skipped with a log line.
    /// </summary>
    private void HoldWrite(ConstructWorld w, Construct c, List<HoldStore> from)
    {
        // Each hold's store: its part, or (its blueprint's steps moved since it was saved) the nearest unused part of its name. A hold
        // saved before names (version 5) is trusted only while every one of them still lands on a store: else the ship keeps its
        // blueprint's own stores, with a log line, rather than pour ammo into the wrong one.
        Span<int> at = from.Count <= 64 ? stackalloc int[from.Count] : new int[from.Count];
        for (var k = 0; k < from.Count; k++)
            at[k] = HoldPart(c, from[k], at[..k]);
        for (var k = 0; k < from.Count; k++)
            if (from[k].Name.Length == 0 && (at[k] < 0 || w.StoreOf(c, at[k]) == null))
            {
                Log($"[haul] {c.Id}: its record's holds (saved before they named their parts) don't fit its blueprint now: it keeps its own stores");
                return;
            }
        for (var i = 0; i < c.PartCount; i++)
            if (w.StoreOf(c, i) is { } st && (st.Amount > 0 || st.KindN > 0 || HasSlots(st)))
            {
                ClearStore(st);
                w.ChangedForTool(st);
            }
        for (var hk = 0; hk < from.Count; hk++)
        {
            var h = from[hk];
            if (at[hk] < 0 || w.StoreOf(c, at[hk]) is not { } st)
            {
                Log($"[haul] {c.Id}: its record's hold at part {h.Part}{(h.Name.Length > 0 ? $" ({h.Name})" : "")} has no store there: what it held is lost");
                continue;
            }
            if (h.Amount > 0 && h.Material != 0)
                (st.Material, st.Amount) = (h.Material, h.Amount);
            if (h.Slot != null)
                for (var k = 0; k < h.Slot.Length && k < st.SlotCount; k++)
                    (st.Def[k], st.Count[k], st.Rot[k], st.Health[k]) = (h.Slot[k], h.SlotN![k], h.SlotRot![k], 1f);
            if (h.Kind != null)
                for (var k = 0; k < h.Kind.Length; k++)
                    st.AddKind(h.Kind[k], h.KindN![k]);
            w.ChangedForTool(st);
        }
        w.LoadChanged = true;

        static bool HasSlots(CStore st)
        {
            for (var k = 0; k < st.SlotCount; k++)
                if (st.Def[k] != ConstructParts.None)
                    return true;
            return false;
        }

        static void ClearStore(CStore st)
        {
            for (var k = 0; k < st.SlotCount; k++)
                (st.Def[k], st.Count[k], st.Rot[k], st.Health[k]) = (ConstructParts.None, 0, 0, 1f);
            for (var k = st.KindN - 1; k >= 0; k--)
                st.AddKind(st.KindDef![k], -st.KindCount![k]);
            (st.Material, st.Amount) = (0, 0);
        }
    }

    /// <summary>The part a hold goes back into: its own part when that has its name (or it names none), else the unused part of that name nearest it; -1: none.</summary>
    private static int HoldPart(Construct c, HoldStore h, ReadOnlySpan<int> used)
    {
        if (h.Name.Length == 0 || (uint)h.Part < (uint)c.PartCount && c.DefOf(h.Part).Name == h.Name && used.IndexOf(h.Part) < 0)
            return (uint)h.Part < (uint)c.PartCount || h.Name.Length > 0 ? h.Part : -1;
        int best = -1, far = int.MaxValue;
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i).Name == h.Name && used.IndexOf(i) < 0 && Math.Abs(i - h.Part) < far)
                (best, far) = (i, Math.Abs(i - h.Part));
        return best;
    }

    /// <summary>Units of bulk in a manifest.</summary>
    private static int HoldBulk(List<HoldStore> hold)
    {
        var n = 0;
        foreach (var h in hold)
            n += h.Amount;
        return n;
    }

    // ---- Records ----

    private void RecSay(HaulerRecord rec, string line)
    {
        if (line == rec.Last)
            return;
        rec.Last = line;
        Log($"[haul] hauler #{rec.Id} {line}");
    }

    /// <summary>Its next event at <paramref name="at"/> (an earlier one it had is dropped).</summary>
    private void RecDue(HaulerRecord rec, long at)
    {
        rec.Gen++;
        _recDue.Enqueue((rec, rec.Gen), at);
    }

    /// <summary>A record's station by its leg (StationMarkets.All).</summary>
    private static int RecStation(HaulerRecord rec) => rec.AtTo ? StationMarkets.Haulers[rec.Route].To : StationMarkets.Haulers[rec.Route].From;

    /// <summary>Host: a new hauler on route <paramref name="ri"/>, at its first station, its tanks full and its escorts with it. It trades there and waits its time.</summary>
    private HaulerRecord RecordNew(int ri, HaulTemplate t)
    {
        var h = StationMarkets.Haulers[ri];
        var atTo = StationMarkets.All[h.From].State is MarketState.Closing or MarketState.Closed; // (its first station shut: it starts at the other)
        var rec = new HaulerRecord { Id = _recNext++, Route = ri, AtTo = atTo, Fuel = t.FuelCap, Escorts = h.Escorts };
        RecAdd(rec);
        RecSay(rec, $"joins the {h.Power} run between {StationMarkets.All[h.From].Name} and {StationMarkets.All[h.To].Name} at {StationMarkets.All[RecStation(rec)].Name} ({h.Ship}{(h.Escorts > 0 ? $", {h.Escorts} {h.Escort} with it" : "")})");
        RouteSeen(ri);
        RecordAtStation(rec, t);
        return rec;
    }

    private void RecAdd(HaulerRecord rec)
    {
        _recs.Add(rec);
        _recById[rec.Id] = rec;
        if (rec.Route >= _routeRecs.Length)
            Array.Resize(ref _routeRecs, StationMarkets.Haulers.Length);
        _routeRecs[rec.Route]++;
        StationsVersion++;
    }

    /// <summary>Host: a record goes (lost with its ship, or off a stopped route): what it carried for others is lost (ConsignTick hears it).</summary>
    private void RecRemove(HaulerRecord rec, string why)
    {
        _recs.Remove(rec);
        _recById.Remove(rec.Id);
        if (rec.Route < _routeRecs.Length)
            _routeRecs[rec.Route]--;
        rec.Gen++;
        StationsVersion++; // (a supply line may be cut: the cards hear it, GameSupplyLines.cs)
        RecSay(rec, why);
    }

    /// <summary>Host: a record at its station: it trades there (on its template) and waits its time.</summary>
    private void RecordAtStation(HaulerRecord rec, HaulTemplate? t = null)
    {
        var h = StationMarkets.Haulers[rec.Route];
        rec.State = RecState.Docked;
        rec.Since = EconTick;
        rec.Live = 0;
        RouteArrived(rec.Route); // (its supply line runs: GameSupplyLines.cs)
        t ??= TemplateOf(h.Ship);
        if (t?.Body is { } body)
        {
            var def = RecStation(rec);
            HoldWrite(t.W, body, rec.Hold);
            body.Fuel = rec.Fuel;
            HaulTrade(rec, t.W, body, false, h, def, MarketOfDef(def));
            rec.Fuel = body.Fuel;
            HoldRead(t.W, body, rec.Hold);
        }
        RecDue(rec, EconTick + Math.Max(World.TickRate, (long)(h.Wait * World.TickRate)));
    }

    /// <summary>Minutes of play a leg from station <paramref name="from"/> to <paramref name="to"/> takes (-1: a planet isn't known).</summary>
    private double RecordLegMinutes(int from, int to)
    {
        if (Space is not { } s)
            return -1;
        var (fd, td) = (StationMarkets.All[from], StationMarkets.All[to]);
        var (fp, tp) = (StationPlanet(s, fd), StationPlanet(s, td));
        if (tp < 0 || td.Orbit <= 0)
            return -1;
        return HaulLedgerMinutes(s, fp >= 0 ? fp : tp, fd.Orbit, tp, td.Orbit);
    }

    /// <summary>Host: a record's wait at a station is over: it fills its tanks if it must, its escorts are made up, and it sets out on the next leg.</summary>
    private void RecordDepart(HaulerRecord rec)
    {
        var h = StationMarkets.Haulers[rec.Route];
        var at = RecStation(rec);
        var d = StationMarkets.All[at];
        if (h.Count == 0)
        {
            RecordRetire(rec, at);
            return;
        }
        var t = TemplateOf(h.Ship);
        var cap = t?.FuelCap ?? 0;
        if (cap > 0 && rec.Fuel < cap * HaulFuelLeast && t?.Body is { } body)
        {
            body.Fuel = rec.Fuel;
            HaulFuel(body, MarketOfDef(at), Controllers.Powers[CrewPowers.Find(h.Power)], h.Power, d.Name, $"hauler #{rec.Id}", quiet: true);
            rec.Fuel = body.Fuel;
            if (rec.Fuel < cap * HaulFuelLeast)
            {
                RecSay(rec, $"waits for fuel at {d.Name}: it has no hydrogen to spare");
                RecDue(rec, EconTick + 30 * World.TickRate);
                return;
            }
        }
        if (rec.Escorts < h.Escorts && EconTick >= rec.EscortNext)
        {
            RecSay(rec, $"takes on {h.Escorts - rec.Escorts} escorts at {d.Name}");
            rec.Escorts = h.Escorts;
        }
        var to = rec.AtTo ? h.From : h.To;
        var minutes = RecordLegMinutes(at, to);
        if (minutes < 0)
        {
            RecSay(rec, $"{StationMarkets.All[to].Name}'s planet or orbit isn't known: it waits");
            RecDue(rec, EconTick + 60 * World.TickRate);
            return;
        }
        var far = Space is { } s && StationPlanet(s, d) is var fp and >= 0 && fp != StationPlanet(s, StationMarkets.All[to]);
        rec.Fuel = MathF.Max(0, rec.Fuel - cap * LegFuelShare(far, minutes));
        rec.AtTo = !rec.AtTo;
        rec.State = RecState.Transit;
        rec.Depart = EconTick;
        rec.Arrive = EconTick + (long)(minutes * 60 * World.TickRate);
        RecDue(rec, rec.Arrive);
        RecordLegs++;
        RouteArrived(rec.Route); // (set out: its supply line runs)
        RecSay(rec, FormattableString.Invariant($"sets out for {StationMarkets.All[to].Name}: {minutes:0} minutes of play"));
    }

    /// <summary>Host: a record's leg is over. With a person by its station here it is built and flies in; else it trades there as a record.</summary>
    private void RecordArrive(HaulerRecord rec)
    {
        var def = RecStation(rec);
        if (!HaulFast && RecordSeen(def) is { } st && RecordMaterialise(rec, st))
            return;
        RecordAtStation(rec);
    }

    /// <summary>The body of station <paramref name="def"/> in this world's space with a person within <see cref="HaulSeeRange"/> of it (null: none).</summary>
    private Construct? RecordSeen(int def)
    {
        var st = StationBodyOf(def);
        return st != 0 && StationMarkets.All[def].State != MarketState.Building && Constructs.Get(st) is { SpaceAway: 0, SpaceShip: not 0 } sb
            && LedgerSeesAt(sb.WorldCom, HaulSeeRange) ? sb : null;
    }

    /// <summary>Bodies of the records' ships out or being built now (the far layer's cap counts them).</summary>
    private int HaulBodies() => _hauls.Count + _escorts.Count + _haulBuilds.Count;

    /// <summary>
    /// Host: record <paramref name="rec"/>, coming in to station <paramref name="st"/> with a person near, is put in hand as a ship: its blueprint's
    /// steps run a slice a tick and it joins out of their sight behind the station (<c>HaulerJoin</c>). False: not now (its template isn't ready,
    /// or the world has its cap of far bodies out): it stays a record.
    /// </summary>
    private bool RecordMaterialise(HaulerRecord rec, Construct st)
    {
        var h = StationMarkets.Haulers[rec.Route];
        if (CrewPowers.Find(h.Power) == 0 || ConstructBuild.FindBlueprint(h.Ship) is not { } bp || GravityFrames.Point == null)
            return false;
        var bodies = Controllers.Bodies() - Controllers.OtherBodies + HaulBodies(); // (the cap is shared with the far groups: theirs and ours, counted now)
        if (bodies + 1 + rec.Escorts > Controllers.Rules.MaxBodies)
        {
            RecSay(rec, $"stays a record at {StationMarkets.All[RecStation(rec)].Name}: {bodies} ships are out (the cap is {Controllers.Rules.MaxBodies})");
            return false;
        }
        rec.State = RecState.Building;
        rec.Gen++; // (no event while it is a ship)
        _haulBuilds.Add(new HaulBuild { Job = new ConstructBuild.GroundJob(Constructs, bp), Route = rec.Route, AtTo = rec.AtTo, Near = st.Id, Rec = rec });
        RecSay(rec, $"comes in to {StationMarkets.All[RecStation(rec)].Name} as a ship: someone is near it");
        return true;
    }

    /// <summary>
    /// Host: a hauler ship back to its record (nobody near it for the far layer's collapse time; a world left; a save): its fuel, escorts and hold
    /// into the record, and on its leg the rest of the leg's time and fuel; moored or on its circle, the rest of its wait. <paramref name="remove"/>:
    /// its ship and escorts go from the world.
    /// </summary>
    private void RecordCollapse(HaulRun run, bool remove, string why)
    {
        var rec = run.Rec;
        var h = StationMarkets.Haulers[rec.Route];
        if (Constructs.Get(run.Ship) is { Wreck: false, PartCount: > 0 } c && c.HaulRec == rec.Id)
        {
            rec.Fuel = c.Fuel;
            HoldRead(Constructs, c, rec.Hold);
            if (run.Stage == HaulStage.Going && run.LegAt != 0)
            {
                // (the leg's fuel: what flying it so far didn't burn of its share)
                var far = Space is { } s && run.FarUntil != 0;
                var burned = MathF.Max(0, run.LegFuel - c.Fuel);
                rec.Fuel = MathF.Max(0, rec.Fuel - MathF.Max(0, c.FuelCapacity() * LegFuelShare(far, (rec.Arrive - rec.Depart) / (60.0 * World.TickRate)) - burned));
            }
        }
        var escorts = 0;
        for (var i = _escorts.Count - 1; i >= 0; i--)
            if (_escorts[i].Hauler == run.Ship)
            {
                escorts++;
                if (remove && Constructs.Get(_escorts[i].Ship) is { } ec)
                    FarRemove(ec, "went with its ship: its convoy is a record again");
                _escorts.RemoveAt(i);
            }
        for (var i = _haulBuilds.Count - 1; i >= 0; i--)
            if (_haulBuilds[i].Escort && _haulBuilds[i].Near == run.Ship)
            {
                escorts++; // (one being built counts: it would have been made for nothing)
                _haulBuilds.RemoveAt(i);
            }
        rec.Escorts = Math.Min(escorts, h.Escorts);
        if (remove && Constructs.Get(run.Ship) is { } hc && hc.HaulRec == rec.Id)
            FarRemove(hc, "went with its ship: a record again");
        _hauls.Remove(run);
        rec.Live = 0;
        rec.UnseenSince = 0;
        if (run.Stage == HaulStage.Going)
        {
            rec.State = RecState.Transit;
            var left = run.FarUntil != 0 ? run.FarUntil : rec.Arrive;
            rec.Arrive = Math.Max(left, EconTick + 60 * World.TickRate);
            RecDue(rec, rec.Arrive);
        }
        else
        {
            rec.State = RecState.Docked;
            rec.Since = run.Since;
            RecDue(rec, Math.Max(EconTick + World.TickRate, run.Since + (long)(h.Wait * World.TickRate)));
        }
        RecSay(rec, why);
    }

    /// <summary>Host, once a second for a hauler ship: nobody within <see cref="HaulCollapseRange"/> of it or its escorts for the far layer's collapse time, and nothing riding in them: it goes back to its record.</summary>
    private bool RecordCollapseCheck(HaulRun run, Construct c)
    {
        if (HaulFast)
            return false;
        var seen = c.SpaceAway == 0 && LedgerSeesAt(c.WorldCom, HaulCollapseRange);
        foreach (var e in _escorts)
            if (!seen && e.Hauler == run.Ship && Constructs.Get(e.Ship) is { SpaceAway: 0 } ec)
                seen = LedgerSeesAt(ec.WorldCom, HaulCollapseRange);
        if (seen || c.SpaceShip == 0 && c.SpaceAway == 0 && Space?.Flight != null || RecordSeen(RecStation(run.Rec)) != null)
        {
            run.Rec.UnseenSince = 0; // (someone is near it, or by the station it is at or bound for, or it is in the bubble without a ship of the flight yet: just built)
            return false;
        }
        if (run.Rec.UnseenSince == 0)
        {
            run.Rec.UnseenSince = EconTick;
            return false;
        }
        if (EconTick - run.Rec.UnseenSince < (long)(Controllers.Territory.CollapseSeconds * World.TickRate) || HasRiders(run, c))
            return false;
        RecordCollapse(run, true, $"goes back to its record: nobody within {HaulCollapseRange / 1000:0} km");
        return true;
    }

    /// <summary>Does a body of the bubble ride in the hauler's or one of its escorts' frame (a player's pour, a person's craft)? It isn't taken off the world then.</summary>
    private bool HasRiders(HaulRun run, Construct c)
    {
        foreach (var b in Constructs.Bodies)
            if (b.Frame != 0 && (b.Frame == c.Id || EscortOf(run, b.Frame)) || b.CarriedBy != 0 && b.Owner != c.Owner && (b.CarriedBy == c.Id || EscortOf(run, b.CarriedBy)))
                return true;
        return false;
    }

    private bool EscortOf(HaulRun run, ushort ship)
    {
        foreach (var e in _escorts)
            if (e.Hauler == run.Ship && e.Ship == ship)
                return true;
        return false;
    }

    /// <summary>Host: a record whose route stopped leaves it at the station it is at: what it carried for others gets off there, and it goes.</summary>
    private void RecordRetire(HaulerRecord rec, int at)
    {
        var h = StationMarkets.Haulers[rec.Route];
        for (var k = 0; k < _consigns.Count; k++)
            if (_consigns[k] is { } cn && cn.Carrier == rec.Id)
            {
                (cn.Carrier, cn.At, cn.Waits) = (0, at, EconTick); // (it waits there for another hop, GameConsignments.cs)
                _consigns[k] = cn;
            }
        RecRemove(rec, $"goes off its stopped route {StationMarkets.All[h.From].Name} - {StationMarkets.All[h.To].Name}{(h.Builder && StationMarkets.All[h.To].State == MarketState.Open ? ": its builders' work is done" : "")}");
    }

    /// <summary>Host, every tick while space is up: due records (up to <see cref="RecordsPerTick"/> in play, every one on the fast clock).</summary>
    private void RecordsTick()
    {
        for (var n = 0; (HaulFast || n < RecordsPerTick) && _recDue.TryPeek(out var e, out var due) && due <= EconTick;)
        {
            _recDue.Dequeue();
            var rec = e.Rec;
            if (e.Gen != rec.Gen || !_recById.ContainsKey(rec.Id))
                continue; // (stale: a cheap skip)
            n++;
            if (rec.State == RecState.Transit)
                RecordArrive(rec);
            else if (rec.State == RecState.Docked)
                RecordDepart(rec);
        }
    }

    /// <summary>Host, once a second: each route's records made up to its count (one a route each few seconds once its ship's template is ready).</summary>
    private void RecordsSpawn(SpaceSession s)
    {
        var routes = StationMarkets.Haulers;
        if (_routeRecs.Length != routes.Length)
            Array.Resize(ref _routeRecs, routes.Length);
        if (_haulNext.Length != routes.Length)
        {
            var was = _haulNext.Length;
            Array.Resize(ref _haulNext, routes.Length); // (a route made in play goes on the end, as StationHaulTick does: the fluid pass spawns too)
            for (var i = was; i < routes.Length; i++)
                _haulNext[i] = EconTick + 10 * World.TickRate;
        }
        for (var ri = 0; ri < routes.Length; ri++)
        {
            if (EconTick < _haulNext[ri])
                continue;
            _haulNext[ri] = EconTick + 60 * World.TickRate; // (full or not: counted again in a minute; a lost one sets the time itself)
            if (_routeRecs[ri] >= routes[ri].Count)
                continue;
            var h = routes[ri];
            if (CrewPowers.Find(h.Power) == 0)
            {
                Log($"[haul] route {ri} ({h.Power}): no such power");
                continue;
            }
            if (StationPlanet(s, StationMarkets.All[h.From]) < 0 && StationPlanet(s, StationMarkets.All[h.To]) < 0)
                continue; // (neither end in this system)
            if (TemplateOf(h.Ship) is not { } t)
            {
                if (!_haulTemplates.TryGetValue(h.Ship, out var tt) || !tt.Failed)
                    _haulNext[ri] = EconTick + 5 * World.TickRate; // (its template is being built)
                continue;
            }
            RecordNew(ri, t);
            if (_routeRecs[ri] < routes[ri].Count)
                _haulNext[ri] = EconTick + 10 * World.TickRate; // (the next soon: a route's haulers are spaced a little)
        }
    }

    /// <summary>Host: a world left (a landing, a new world): its hauler ships went with it; each goes back to its record as it was.</summary>
    private void RecordsWorldLeft()
    {
        for (var i = _hauls.Count - 1; i >= 0; i--)
            RecordCollapse(_hauls[i], false, "goes back to its record: its world was left");
        foreach (var r in _recs)
            if (r.State == RecState.Building)
                RecordAtStation(r); // (its ship was being built: it trades as a record instead)
        _escorts.Clear();
    }

    /// <summary>The records a route has (supply lines).</summary>
    private int RouteRecords(int ri) => ri < _routeRecs.Length ? _routeRecs[ri] : 0;

    // ---- Saving ----

    /// <summary>Host, saving (after the camps in the markets section): the economy clock and every record, its ship's state taken as it is now.</summary>
    private void RecordsWrite(SaveWriter w)
    {
        w.I64(EconTick).U32(_recNext).I32(_recs.Count);
        foreach (var r in _recs)
        {
            // A record with its ship out: written as its ship would go back to it now (the ship isn't saved: WorldSaveBodies skips it).
            HaulRun? run = null;
            foreach (var x in _hauls)
                if (x.Rec == r)
                    run = x;
            var (state, since, due) = (r.State, r.Since, r.State == RecState.Transit ? r.Arrive : r.Since + (long)(StationMarkets.Haulers[r.Route].Wait * World.TickRate));
            var (fuel, escorts) = (r.Fuel, r.Escorts);
            var hold = r.Hold;
            if (run != null && Constructs.Get(run.Ship) is { } c && c.HaulRec == r.Id)
            {
                fuel = c.Fuel;
                hold = [];
                HoldRead(Constructs, c, hold);
                escorts = Math.Min(EscortsOf(run), StationMarkets.Haulers[r.Route].Escorts);
                (state, since, due) = run.Stage == HaulStage.Going ? (RecState.Transit, since, Math.Max(run.FarUntil != 0 ? run.FarUntil : r.Arrive, EconTick + 60 * World.TickRate))
                    : (RecState.Docked, run.Since, run.Since + (long)(StationMarkets.Haulers[r.Route].Wait * World.TickRate));
            }
            else if (state == RecState.Building)
                (state, since, due) = (RecState.Docked, EconTick, EconTick);
            var h = StationMarkets.Haulers[r.Route];
            w.U32(r.Id).Str(StationMarkets.All[h.From].Name).Str(StationMarkets.All[h.To].Name).Str(h.Power).U8((byte)((r.AtTo ? 1 : 0) | (state == RecState.Transit ? 2 : 0)))
                .I64(since).I64(r.Depart).I64(due).F32(fuel).I32(escorts).I64(r.EscortNext).I32(hold.Count);
            foreach (var s in hold)
            {
                w.I32(s.Part).Str(s.Name).Str(s.Amount > 0 ? RecyclingTable.Current.NameOf(s.Material) : "").I32(s.Amount);
                var slots = s.Slot?.Length ?? 0;
                w.U8((byte)slots);
                for (var k = 0; k < slots; k++)
                    w.Str(s.Slot![k] != ConstructParts.None && ConstructParts.Get(s.Slot[k]) is { } d ? d.Name : "").U8(s.SlotN![k]).U8(s.SlotRot![k]);
                var kinds = s.Kind?.Length ?? 0;
                w.I32(kinds);
                for (var k = 0; k < kinds; k++)
                    w.Str(ConstructParts.Get(s.Kind![k])?.Name ?? "").I32(s.KindN![k]);
            }
            w.I32(r.Parts.Count); // (version 5: a parts route's pieces aboard, by name)
            foreach (var (part, n) in r.Parts)
                w.Str(ConstructParts.Get(part)?.Name ?? "").I32(n);
        }
    }

    /// <summary>Host, loading: the economy clock and the records, by their stations' and power's names (a route the data no longer has: dropped with a log line). Every record loads as a record.</summary>
    private void RecordsRead(SaveReader s, byte v)
    {
        RecordsClear();
        if (!s.Has(16))
            return;
        EconTick = Math.Max(0, s.I64());
        _recNext = Math.Max(1, s.U32());
        var n = s.Count(20);
        int kept = 0, dropped = 0;
        for (var i = 0; i < n; i++)
        {
            var id = s.U32();
            string from = s.Str(), to = s.Str(), power = s.Str();
            var flags = s.U8();
            long since = s.I64(), depart = s.I64(), due = s.I64();
            var fuel = s.F32();
            var escorts = s.I32();
            var escortNext = s.I64();
            var holds = s.Count(8);
            var hold = new List<HoldStore>(holds);
            for (var k = 0; k < holds; k++)
            {
                var hs = new HoldStore { Part = s.I32() };
                if (v >= 6)
                    hs.Name = s.Str(); // (version 6: its part's name)
                var mat = s.Str();
                var amount = s.I32();
                if (amount > 0 && RecyclingTable.Current.IdOf(mat) is var m and not 0)
                    (hs.Material, hs.Amount) = (m, amount);
                int slots = s.U8();
                if (slots > 0)
                    (hs.Slot, hs.SlotN, hs.SlotRot) = (new ushort[slots], new byte[slots], new byte[slots]);
                for (var j = 0; j < slots; j++)
                {
                    var name = s.Str();
                    var cnt = s.U8();
                    var rot = s.U8();
                    hs.Slot![j] = name.Length > 0 && ConstructParts.Find(name) is { } d ? (ushort)d.Id : ConstructParts.None;
                    if (name.Length > 0 && hs.Slot[j] == ConstructParts.None)
                        Log($"[haul] a saved record's slot of {cnt} {name} is dropped: no such part here");
                    (hs.SlotN![j], hs.SlotRot![j]) = (hs.Slot[j] == ConstructParts.None ? (byte)0 : cnt, rot);
                }
                var kinds = s.Count(8);
                var kl = new List<(ushort, int)>();
                for (var j = 0; j < kinds; j++)
                {
                    var name = s.Str();
                    var cnt = s.I32();
                    if (cnt > 0 && ConstructParts.Find(name) is { } d)
                        kl.Add(((ushort)d.Id, cnt));
                    else if (cnt > 0)
                        Log($"[haul] a saved record's {cnt} {name} are dropped: no such part here");
                }
                if (kl.Count > 0)
                    (hs.Kind, hs.KindN) = (kl.Select(x => x.Item1).ToArray(), kl.Select(x => x.Item2).ToArray());
                if (hs.Part >= 0)
                    hold.Add(hs);
            }
            var parts = new List<(ushort, int)>();
            var np = v >= 5 ? s.Count(8) : 0;
            for (var k = 0; k < np; k++)
            {
                var name = s.Str();
                var cnt = s.I32();
                if (cnt > 0 && ConstructParts.Find(name) is { } d)
                    parts.Add(((ushort)d.Id, cnt));
                else if (cnt > 0)
                    Log($"[haul] a saved record's {cnt} {name} aboard are dropped: no such part here");
            }
            var route = RouteOf(from, to, power);
            if (route < 0 || _recById.ContainsKey(id))
            {
                dropped++;
                Log($"[haul] saved hauler #{id} ({power}, {from} - {to}) is dropped: no such route now");
                continue;
            }
            var rec = new HaulerRecord
            {
                Id = id, Route = route, AtTo = (flags & 1) != 0, State = (flags & 2) != 0 ? RecState.Transit : RecState.Docked, Since = since, Depart = depart,
                Arrive = due, Fuel = float.IsFinite(fuel) ? Math.Max(0, fuel) : 0, Escorts = Math.Clamp(escorts, 0, StationMarkets.Haulers[route].Escorts), EscortNext = escortNext,
            };
            rec.Hold.AddRange(hold);
            rec.Parts.AddRange(parts);
            _recNext = Math.Max(_recNext, id + 1);
            RecAdd(rec);
            RecDue(rec, Math.Max(due, EconTick));
            kept++;
        }
        Log($"[haul] economy clock at {EconTick / (3600.0 * World.TickRate):0.0} h of play; {kept} station haulers loaded as records, {dropped} dropped");
    }

    /// <summary>The route between two stations of a power, by their names (-1: none).</summary>
    private static int RouteOf(string from, string to, string power)
    {
        var hs = StationMarkets.Haulers;
        for (var i = 0; i < hs.Length; i++)
            if (hs[i].Power.Equals(power, StringComparison.OrdinalIgnoreCase) && StationMarkets.All[hs[i].From].Name.Equals(from, StringComparison.OrdinalIgnoreCase)
                && StationMarkets.All[hs[i].To].Name.Equals(to, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>A new game: no records, the clock at nought.</summary>
    private void RecordsClear()
    {
        _recs.Clear();
        _recById.Clear();
        _recDue.Clear();
        Array.Clear(_routeRecs);
        _recNext = 1;
        _needsAt = 0;
        EconTick = 0;
        (HaulTraffic.Count, _trafficAt) = (0, long.MinValue / 2); // (the command view's legs: taken again at the next market tick)
        _farPeopleAt = -1;
    }

    // ---- Legs' times and where a ship comes up ----

    /// <summary>
    /// Minutes of play a leg takes: between planets as <c>HaulFarMinutes</c> has it; round one planet, the time a circle a phasing
    /// step under or over the station's takes to come round half a turn on it (half the synodic period of the two circles), and the docking.
    /// </summary>
    private static double HaulLedgerMinutes(SpaceSession s, int from, float fromOrbit, int to, float toOrbit)
    {
        if (from != to && s.Flight is { } f)
            return HaulFarMinutes(s.System, from, to, f.Ships.Time);
        var body = s.System.Bodies[to];
        var r1 = body.Radius + Math.Max(0, fromOrbit);
        var r2 = body.Radius + toOrbit;
        if (Math.Abs(r1 - r2) < HaulPhaseBy)
            r1 = r2 + HaulPhaseBy; // (one circle: it phases on a circle a step over the station's, as a flown leg does)
        double W(double r) => Math.Sqrt(body.Mu / (r * r * r));
        var gap = Math.Abs(W(r1) - W(r2));
        var phasing = gap > 0 ? Math.PI / gap / 60 : LedgerMost; // (half a turn on average: Pi over the rate the two circles part)
        return Math.Clamp(phasing + LedgerDockMinutes, LedgerLeast, LedgerMost);
    }

    /// <summary>
    /// How far behind the station along its orbit (m) a ship comes up when a person is by it: the least of 20 km, 30 km, ... (to a quarter turn)
    /// that every person is at least <see cref="HaulCollapseRange"/> nearer or farther from the station than the place is (so, by the triangle, that far from it).
    /// </summary>
    private float LedgerOutOfSight(Vector3 station, double orbitRadius)
    {
        var people = FarPeople();
        var most = (float)Math.Max(LedgerBehindSeen, orbitRadius * Math.PI / 2);
        for (var at = LedgerBehindSeen; at < most; at += 10000)
        {
            var chord = (float)(2 * orbitRadius * Math.Sin(at / (2 * orbitRadius))); // (the straight line from the station to a place that far round its orbit)
            var clear = true;
            foreach (var p in people)
                clear &= MathF.Abs(Vector3.Distance(p, station) - chord) >= HaulCollapseRange;
            if (clear)
                return at;
        }
        return most;
    }

    // ---- The fast clock ----

    /// <summary>
    /// The long check's fast clock (<c>--economy-sim --fast</c>): <paramref name="seconds"/> of play for the economy alone in one step, the
    /// world not stepped (no physics, crews, flights or space clock): the stations' needs and markets, every hauler as a record, consignments
    /// and camps, and the powers' relations and controllers in turns as short as a power's turn to think in play. Records due inside the step
    /// are taken at its end. Headless only.
    /// </summary>
    public void EconomyFastSecond(int seconds = 1)
    {
        HaulFast = true;
        var think = Math.Max(1, (int)(Controllers.Rules.ThinkSeconds * World.TickRate) / Math.Max(1, CrewPowers.Count)); // (the powers' turn: each thinks as often as in play)
        for (var sec = 0; sec < Math.Max(1, seconds); sec++)
        {
            for (var t = 0; t < World.TickRate; t += think)
            {
                var ticks = Math.Min(think, World.TickRate - t);
                ServerTick += (uint)ticks; // (the world's own tick: the economy keeps its own clock)
                EconTick += ticks;
                Relations.Tick += ticks - 1; // (each Step counts the last tick: the chunk's time for their thinks and far groups)
                CrewFactionsTick();
                Controllers.Tick += ticks - 1;
                CrewPowersTick();
            }
            StationMarketTick(); // (needs once a minute, consignments, camps, hardship: GameStationMarket.cs)
            if (Space != null)
            {
                StationHaulTick(Space); // (the routes' records made up)
                RecordsTick(); // (every due record's leg and trade)
                HaulTrafficTick();
                TemplatesTick(double.MaxValue);
            }
        }
    }
}
