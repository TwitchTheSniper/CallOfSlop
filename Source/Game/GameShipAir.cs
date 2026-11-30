using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A ship's air, the game's side (docs/sandbox/EVA.md "Ship air"; the rules are Source/Constructs/ShipAir.cs): once a second the
/// server counts who breathes each body's air (players aboard, its crew and prisoners) and takes their oxygen from its tanks;
/// a suit filling aboard is billed to the ship; a unit in a planet's air refills its tanks; creative keeps them full.
/// </summary>
public sealed partial class Game
{
    /// <summary>The body whose air <paramref name="p"/> breathes (its Life Support Unit works), or null: their own, or the carrier of the craft they're in.</summary>
    public Construct? ShipAirOf(Player p) =>
        ShipAir.Aboard(p, SandboxHands.Hand(p.Id)) is var b and not 0 ? ShipAir.AirBody(Constructs, Constructs.Get(b)) : null;

    /// <summary>
    /// The HUD's ship (UI/UiVitalsPanel.cs): the one whose air the local player breathes, its sums fresh. A joined client counts the
    /// people it sees aboard (the server's count also has crew records with no body near).
    /// </summary>
    public Construct? ShipAirForHud(Player me)
    {
        if (!Eva.Breathes(me) || ShipAirOf(me) is not { } ship)
            return null;
        ShipAir.Survey(ship);
        if (!IsServer)
        {
            var n = 0;
            foreach (var o in Players.Values)
                if (o.Alive && !o.InShell && ShipAirOf(o) == ship)
                    n++;
            ship.AirAboard = (byte)Math.Min(255, n);
        }
        return ship;
    }

    /// <summary>
    /// Is <paramref name="p"/> breathing a ship's air this tick: its air works, and aboard a design they are in one of its compartments
    /// with the pressure to breathe (ShipRooms.cs; a vented room is the air outside it).
    /// </summary>
    public bool OnShipAir(Player p)
    {
        if (ShipAirOf(p) is not { } air)
            return false;
        var aboard = Constructs.Get(ShipAir.Aboard(p, SandboxHands.Hand(p.Id)));
        return aboard?.RoomAir != null ? ShipRooms.Breathable(aboard, p.Eye) : ShipAir.Pressurised(air); // (a design's rooms keep the air they hold while its unit works, stock or none)
    }

    /// <summary>Server, each tick: once a second, who breathes what, and the oxygen it costs.</summary>
    private void ShipAirTick()
    {
        if (ServerTick % World.TickRate != 0)
            return;
        var bodies = Constructs.Bodies;
        for (var k = 0; k < bodies.Count; k++)
            if (bodies[k].AirIdx.Length > 0)
                bodies[k].AirCount = 0;
        foreach (var p in Players.Values)
            if (p.Bot == null && Eva.Breathes(p) && ShipAirOf(p) is { } b)
                b.AirCount++;
        for (var k = 0; k < Crew.ShipHigh; k++)
        {
            if (Crew.Ships[k] is not { } s || ShipAir.AirBody(Constructs, Constructs.Get(s.Body)) is not { } b)
                continue;
            for (var i = 0; i < s.MemberCount; i++)
                if (Crew.State[s.Members[i]] != CrewState.Dead)
                    b.AirCount++; // (its crew, and its prisoners: surrendered members held aboard)
        }
        ShipRoomsTick();
        NetCablesTick(); // (the service cables' alarms and splices: GameServiceNetwork.cs)
        var creative = SandboxInfiniteParts;
        for (var k = 0; k < bodies.Count; k++)
        {
            var c = bodies[k];
            if (creative && c.HasDesign && c.Fuel < c.FuelCapacity())
                c.Fuel = c.FuelCapacity(); // (Creative keeps a design's tanks full, as its air: DesignParts.Power.cs)
            if (c.AirIdx.Length == 0)
                continue;
            ShipAir.Survey(c, now: true);
            c.AirAboard = (byte)Math.Min(255, c.AirCount);
            ServiceGrimeStep(c); // (a serviced unit's filters clog as it is breathed through: GameService.cs)
            if (creative)
            {
                c.AirOwed = 0;
                if (c.AirUnits < c.AirMax)
                    ShipAir.Fill(Constructs, c, c.AirMax);
                continue;
            }
            if (!c.AirWorks)
            {
                c.AirOwed = 0;
                continue;
            }
            if (!Eva.Vacuum(c.WorldCom))
            {
                c.AirOwed = 0; // (in a planet's air the unit breathes it in: nothing used, the tanks refill)
                if (c.AirUnits < c.AirMax)
                    ShipAir.Fill(Constructs, c, (int)(ShipAir.RefillPerSecond * ServiceTable.Boost(c, ServiceStat.AirTankRefill)));
                continue;
            }
            c.AirOwed += (c.AirCount * ShipAir.PerPersonMinute * ServiceTable.Boost(c, ServiceStat.AirPerPerson) - c.AirMade) / 60f; // (less what its gardens make: AirPart.Garden; a serviced unit's filters: GameService.cs)
            if (c.AirOwed <= -1)
            {
                var made = (int)-c.AirOwed;
                var put = ShipAir.Fill(Constructs, c, made);
                c.AirOwed = put < made ? 0 : c.AirOwed + made; // (the stock full: what the plants make beyond it is lost, not banked)
                continue;
            }
            if (c.AirOwed < 1)
                continue;
            var take = (int)c.AirOwed;
            c.AirOwed -= take;
            var had = c.AirUnits;
            ShipAir.Take(Constructs, c, take);
            if (had > 0 && c.AirUnits <= 0)
            {
                Constructs.Events.Add($"construct {c.Id}: its air ran out ({c.AirCount} aboard)");
                foreach (var p in Players.Values)
                    if (p.Bot == null && ShipAirOf(p) == c)
                        SandboxHands.Notices.Add((p.Id, c.RoomAir != null ? "The ship's air stock is empty: vented rooms won't be refilled" : "The ship's air has run out: suit up or get to air"));
            }
            else if (had * 10 > c.AirMax && c.AirUnits * 10 <= c.AirMax)
                foreach (var p in Players.Values)
                    if (p.Bot == null && ShipAirOf(p) == c)
                        SandboxHands.Notices.Add((p.Id, $"Ship air low: {ShipAir.Line(c)}"));
        }
    }

    /// <summary>Server: suit air taken aboard is billed to the ship that gave it.</summary>
    private void ShipAirBillSuit(Player p, float suitSeconds)
    {
        if (suitSeconds > 0 && ShipAirOf(p) is { } c && !SandboxInfiniteParts)
            c.AirOwed += suitSeconds * ShipAir.SuitFillCost * ServiceTable.Boost(c, ServiceStat.AirSuitCost);
    }

    /// <summary>Server, F on a Life Support Unit or an Oxygen Tank: what the ship's air is doing.</summary>
    private string? ShipAirUse(Player p, Construct c, int part)
    {
        var d = c.DefOf(part);
        if (c.Parts[part].Broken)
            return $"the {d.Name} is wrecked";
        ShipAir.Survey(c, now: true);
        var own = d.Air == AirPart.Garden
            ? $"{d.Name}: its plants make {d.AirMakes / ShipAir.PerPersonMinute:0.0#} of a person's air{(c.AirWorks ? "" : ", but there is no working Life Support Unit to carry it")}"
            : $"{d.Name}: {Math.Min(c.Parts[part].Rounds, d.AirHolds) * 100 / Math.Max(1, (int)d.AirHolds)}% ({c.Parts[part].Rounds * ShipAir.Kg:0.#} of {d.AirHolds * ShipAir.Kg:0} kg)";
        SandboxHands.Notices.Add((p.Id, $"{own}. {ShipAir.Line(c)}{ServiceReading(p, c, part)}")); // (a unit with a service hatch: its Tune, GameService.cs)
        return null;
    }
}

public sealed partial class Game
{
    private float[] _crewBreath = new float[64]; // server: seconds of breath each crew member has held (ShipRoomsTick)

    /// <summary>
    /// Server, once a second: the rooms' alarms to everyone aboard, and crew in a room that can't be breathed hold their breath and
    /// then choke, unless their body wears a suit (Karl, 2026-11-29). A member with no body near is at its station's seat.
    /// </summary>
    private void ShipRoomsTick()
    {
        foreach (var c in Constructs.Bodies)
            if (c.RoomAir is { Alarm: { } alarm } R)
            {
                R.Alarm = null;
                foreach (var p in Players.Values)
                    if (p.Bot == null && ShipAir.Aboard(p, SandboxHands.Hand(p.Id)) == c.Id)
                        SandboxHands.Notices.Add((p.Id, alarm));
            }
        if (_crewBreath.Length < Crew.High)
            Array.Resize(ref _crewBreath, Math.Max(Crew.High, _crewBreath.Length * 2));
        for (var k = 0; k < Crew.ShipHigh; k++)
        {
            if (Crew.Ships[k] is not { } s || Constructs.Get(s.Body) is not { RoomAir: not null } c)
                continue;
            var air = ShipAir.AirBody(Constructs, c);
            if (air == null && !ShipAir.UnitFitted(c))
                continue; // (a ship with no Life Support Unit fitted at all: its crew come for it, suited; one whose unit is wrecked chokes)
            var works = air != null; // (AirBody: its unit works; the rooms keep their air with the stock gone)
            var lockers = CrewLockers(c, s);
            var battle = s.Goal == CrewGoal.Engage && CrewPeople.KindPeople(s.Faction) is { SuitForBattle: true } && Eva.Vacuum(c.WorldCom); // (a drilled crew suits up at battle stations)
            var inUse = 0;
            for (var i = 0; i < s.MemberCount; i++)
                if (Crew.State[s.Members[i]] != CrewState.Dead && (Crew.Suited[s.Members[i]] || Crew.SuitAt[s.Members[i]] > 0))
                    inUse++;
            var suits = lockers * CrewPeople.T.SuitsPerLocker;
            for (var i = 0; i < s.MemberCount; i++)
            {
                var m = s.Members[i];
                if (Crew.State[m] == CrewState.Dead)
                    continue;
                Vector3 at;
                Player? bp = null;
                if (Crew.Player[m] > 0 && Players.TryGetValue((byte)(Crew.Player[m] - 1), out var body0))
                    (at, bp) = (RiderEyeNow(body0), body0); // (through its frame: a ship posed in orbit moves metres a tick after its riders' step)
                else if (Crew.Station[m] is var st and >= 0 && st < s.StCount && s.StPart[st] is var sp and >= 0 && sp < c.PartCount)
                    at = ConstructEdits.SeatFeet(c, sp) + Vector3.Transform(Vector3.UnitY * 1.5f, c.Rot);
                else
                    continue; // (nowhere known: a walk's record)
                var breathable = works && (bp != null ? ShipRooms.Breathable(c, at) : ShipRooms.BreathableNear(c, at)) || !Eva.Vacuum(at); // (as a person's rule: Eva.Step; a record at a station part out in the hull works it from the room beside it)
                if (CrewSuitStep(c, s, m, bp, at, breathable, battle, lockers > 0 && inUse < suits, air))
                    inUse++;
                var suited = Crew.Suited[m] && Crew.SuitAir[m] > 0 || bp != null && (bp.Eva & Eva.Suit) != 0 && !Crew.Suited[m];
                if (suited || breathable)
                {
                    _crewBreath[m] = 0;
                    continue;
                }
                _crewBreath[m] += 1;
                if (_crewBreath[m] > Eva.BreathSeconds)
                {
                    if (bp != null)
                    {
                        if (DamagePlayer(bp, bp, Eva.ChokeDamage, false, SuicideKillId, SandboxNow, DamageKind.Melee))
                            Constructs.Events.Add($"construct {c.Id}: a crew member suffocated");
                    }
                    else
                        Crew.Hurt(m, Eva.ChokeDamage, this);
                }
            }
        }
        if (_crewSuitRoster)
        {
            _crewSuitRoster = false;
            BroadcastRoster(); // (who wears a suit: a body's Eva bits)
        }
    }

    private bool _crewSuitRoster;

    /// <summary>
    /// Server, once a second, member <paramref name="m"/> and their suit (<see cref="CrewWorld.SuitLook"/>, the rules), and the game's side of it:
    /// a body's suit bit (on the roster), the suit's fill billed to the ship as a person's is. True: they set off for a suit (one fewer free).
    /// </summary>
    private bool CrewSuitStep(Construct c, CrewShip s, int m, Player? bp, Vector3 at, bool breathable, bool battle, bool free, Construct? air)
    {
        var bodySuit = bp != null && (bp.Eva & Eva.Suit) != 0;
        var near = CrewLockerWalk(c, s, at);
        switch (Crew.SuitLook(s, m, breathable, battle, free && !bodySuit, near))
        {
            case SuitChange.Going:
                Constructs.Events.Add($"construct {c.Id}: crew member {Crew.Uid[m]} goes for a suit ({(breathable ? "battle stations" : "no air")}, {(Crew.SuitAt[m] - Crew.Tick) / World.TickRate} s)");
                return true;
            case SuitChange.On:
                if (air != null && Eva.Vacuum(c.WorldCom) && !SandboxInfiniteParts)
                    air.AirOwed += Eva.SuitSeconds * ShipAir.SuitFillCost * ServiceTable.Boost(air, ServiceStat.AirSuitCost); // (filled from the ship's air, as a person's at a locker)
                if (bp != null)
                {
                    bp.Eva |= Eva.Suit;
                    bp.SuitAir = Eva.SuitSeconds;
                    _crewSuitRoster = true;
                }
                Constructs.Events.Add($"construct {c.Id}: crew member {Crew.Uid[m]} is in a suit");
                break;
            case SuitChange.Off:
                if (bp != null && (bp.Eva & Eva.Mmu) == 0)
                {
                    bp.Eva &= unchecked((byte)~Eva.Suit);
                    _crewSuitRoster = true;
                }
                Constructs.Events.Add($"construct {c.Id}: crew member {Crew.Uid[m]} puts their suit back");
                break;
        }
        return false;
    }

    /// <summary>Metres from <paramref name="at"/> (world) to the nearest suit locker aboard (10 when none is kept).</summary>
    private static float CrewLockerWalk(Construct c, CrewShip s, Vector3 at)
    {
        var near = float.MaxValue;
        for (var k = 0; k < s.LockerCount; k++)
            if (s.Lockers[k] < c.PartCount)
                near = MathF.Min(near, Vector3.Distance(at, ConstructRender.PartCentre(c, s.Lockers[k]))); // (both in the world: PartCentre is the part's world centre; measured in the body's frame against it, the walk was the ship's distance from the map's middle, 24 hours in orbit)
        return near == float.MaxValue ? 10 : near;
    }

    /// <summary>The suit lockers aboard (unbroken), counted again after a rebuild; up to <see cref="CrewShip.Lockers"/>' length kept for the walk.</summary>
    private int CrewLockers(Construct c, CrewShip s)
    {
        if (s.LockerStamp == c.RebuildStamp && s.LockerParts == c.PartCount && Crew.Tick < s.LockerNext)
            return s.LockersAll;
        s.LockerNext = Crew.Tick + (10 + s.Slot % 10) * World.TickRate; // (a locker shot out doesn't rebuild the body: looked again every 10-19 s, ships spread over the seconds)
        s.LockerStamp = c.RebuildStamp;
        s.LockerParts = c.PartCount;
        s.LockerCount = s.LockersAll = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i).Eva == EvaPart.Locker && !c.Parts[i].Broken)
            {
                s.LockersAll++;
                if (s.LockerCount < s.Lockers.Length)
                    s.Lockers[s.LockerCount++] = (short)i;
            }
        return s.LockersAll;
    }
}

public sealed partial class Construct
{
    public int AirCount; // server: who breathes its air, counted once a second (ShipAir.cs; then AirAboard)
}
