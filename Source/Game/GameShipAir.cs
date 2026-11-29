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
        var creative = SandboxInfiniteParts;
        for (var k = 0; k < bodies.Count; k++)
        {
            var c = bodies[k];
            if (c.AirIdx.Length == 0)
                continue;
            ShipAir.Survey(c, now: true);
            c.AirAboard = (byte)Math.Min(255, c.AirCount);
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
                    ShipAir.Fill(Constructs, c, (int)ShipAir.RefillPerSecond);
                continue;
            }
            c.AirOwed += c.AirCount * ShipAir.PerPersonMinute / 60f;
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
            c.AirOwed += suitSeconds * ShipAir.SuitFillCost;
    }

    /// <summary>Server, F on a Life Support Unit or an Oxygen Tank: what the ship's air is doing.</summary>
    private string? ShipAirUse(Player p, Construct c, int part)
    {
        var d = c.DefOf(part);
        if (c.Parts[part].Broken)
            return $"the {d.Name} is wrecked";
        ShipAir.Survey(c, now: true);
        var own = $"{d.Name}: {Math.Min(c.Parts[part].Rounds, d.AirHolds) * 100 / Math.Max(1, (int)d.AirHolds)}% ({c.Parts[part].Rounds * ShipAir.Kg:0.#} of {d.AirHolds * ShipAir.Kg:0} kg)";
        SandboxHands.Notices.Add((p.Id, $"{own}. {ShipAir.Line(c)}"));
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
            if (air == null && c.AirIdx.Length == 0)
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
                    (at, bp) = (body0.Eye, body0);
                else if (Crew.Station[m] is var st and >= 0 && st < s.StCount && s.StPart[st] is var sp and >= 0 && sp < c.PartCount)
                    at = ConstructEdits.SeatFeet(c, sp) + Vector3.Transform(Vector3.UnitY * 1.5f, c.Rot);
                else
                    continue; // (nowhere known: a walk's record)
                var breathable = works && ShipRooms.Breathable(c, at) || !Eva.Vacuum(at); // (as a person's rule: Eva.Step)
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
    /// Server, once a second, member <paramref name="m"/> of <paramref name="s"/> and their suit (Karl, 2026-11-29: crew suit up when their room
    /// vents; docs/sandbox/crew.md "Suits"). Where they are can't be breathed (or a drilled crew goes into a fight in vacuum: <paramref name="battle"/>)
    /// and a suit is free in one of the ship's suit lockers: they go for it, away from their station for the walk there and back and
    /// <c>suits.donSeconds</c> (their traits' <c>suitUp</c> times it), holding their breath meanwhile. Worn, its air lasts
    /// <see cref="Eva.SuitSeconds"/> out of the air and fills again in it (billed to the ship as a person's is); after <c>suits.offAfter</c> s calm it
    /// goes back in the locker. True: they set off for a suit (one fewer free). Allocates nothing.
    /// </summary>
    private bool CrewSuitStep(Construct c, CrewShip s, int m, Player? bp, Vector3 at, bool breathable, bool battle, bool free, Construct? air)
    {
        var t = CrewPeople.T;
        if (Crew.SuitAt[m] > 0 && Crew.Tick >= Crew.SuitAt[m])
        {
            Crew.SuitAt[m] = 0;
            Crew.Suited[m] = true;
            Crew.SuitAir[m] = Eva.SuitSeconds;
            Crew.SuitCalm[m] = 0;
            if (air != null && Eva.Vacuum(c.WorldCom) && !SandboxInfiniteParts)
                air.AirOwed += Eva.SuitSeconds * ShipAir.SuitFillCost; // (filled from the ship's air, as a person's at a locker)
            if (bp != null)
            {
                bp.Eva |= Eva.Suit;
                bp.SuitAir = Eva.SuitSeconds;
                _crewSuitRoster = true;
            }
            Constructs.Events.Add($"construct {c.Id}: crew member {Crew.Uid[m]} is in a suit");
            return false;
        }
        if (Crew.Suited[m])
        {
            if (!breathable)
                Crew.SuitAir[m] = MathF.Max(0, Crew.SuitAir[m] - 1);
            else
                Crew.SuitAir[m] = MathF.Min(Eva.SuitSeconds, Crew.SuitAir[m] + Eva.SuitRefill);
            if (!breathable || battle)
            {
                Crew.SuitCalm[m] = 0;
                return false;
            }
            if (Crew.SuitCalm[m] == 0)
                Crew.SuitCalm[m] = Crew.Tick;
            else if (Crew.Tick - Crew.SuitCalm[m] >= (long)(t.SuitOffSeconds * World.TickRate))
            {
                Crew.Suited[m] = false;
                Crew.SuitCalm[m] = 0;
                if (bp != null && (bp.Eva & Eva.Mmu) == 0)
                {
                    bp.Eva &= unchecked((byte)~Eva.Suit);
                    _crewSuitRoster = true;
                }
                Constructs.Events.Add($"construct {c.Id}: crew member {Crew.Uid[m]} puts their suit back");
            }
            return false;
        }
        if (Crew.SuitAt[m] > 0 || breathable && !battle || !free || bp != null && (bp.Eva & Eva.Suit) != 0)
            return false;
        // The nearest suit locker: there and back at a walk, and the suit on.
        var here = c.ToLocal(at);
        var near = float.MaxValue;
        for (var k = 0; k < s.LockerCount; k++)
            if (s.Lockers[k] < c.PartCount)
                near = MathF.Min(near, Vector3.Distance(here, ConstructRender.PartCentre(c, s.Lockers[k])));
        if (near == float.MaxValue)
            near = 10;
        var secs = t.DonSeconds * CrewPeople.TraitTimes(Crew.Seed[m], Crew.Fac[m], underFire: false) + 2 * near * 1.4f / CrewWorld.WalkSpeed;
        Crew.SuitAt[m] = Crew.Tick + Math.Max(1, (long)(secs * World.TickRate));
        Constructs.Events.Add($"construct {c.Id}: crew member {Crew.Uid[m]} goes for a suit ({(breathable ? "battle stations" : "no air")}, {secs:0} s)");
        return true;
    }

    /// <summary>The suit lockers aboard (unbroken), counted again after a rebuild; up to <see cref="CrewShip.Lockers"/>' length kept for the walk.</summary>
    private int CrewLockers(Construct c, CrewShip s)
    {
        if (s.LockerStamp == c.RebuildStamp && s.LockerParts == c.PartCount && Crew.Tick < s.LockerNext)
            return s.LockersAll;
        s.LockerNext = Crew.Tick + 10 * World.TickRate; // (a locker shot out doesn't rebuild the body: looked again every 10 s)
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
