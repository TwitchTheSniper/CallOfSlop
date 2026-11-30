using System.Numerics;
using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>What a player's crew order (<see cref="CActKind.Crew"/>) does.</summary>
public enum CrewOrder : byte
{
    Release, // a prisoner goes free
    Drop, // a prisoner is put off (the ship landed or still)
    Hire, // a prisoner joins your crew, paid off your tab with their power (uid 0, body 0: the nearest friendly NPC crew member within reach)
    Dismiss, // one of your crew leaves
    HoldFire, // the whole crew of that body: hold fire
    FireAtWill, // ... fire at will
    Interrogate, // faction-controllers.md phase 2: question a prisoner officer (an admiral or a captain) for intelligence (GameCrewFleet.cs)
    Ransom, // ... send a prisoner officer back to its power, for a tab with it
    Interrogator, // ... one of your hands becomes your Interrogator (or back to a spare)
    Hall, // docs/sandbox/crew.md: the hall of the station the ship (body) is moored at, to this player (Msg.CrewHall: GameCrewMuster.cs)
    Sign, // ... sign on that hall's person in slot uid
    Bench, // the crew hiring bench (debug, GameCrewBench.cs): followed by u8 CrewBenchOp and i32 value (protocol 513)
}

/// <summary>
/// Your own crew (docs/sandbox/design/bot-brain.md section 9, phase 6; the user's answers 4 and 6), server side with the client's roster.
/// There are no credits (Karl, 2026-11-20): a hire's signing is paid off your tab with the hand's own power (GameTabs.cs), and taking a ship
/// puts a bounty on your tab with a power hostile to it. Hired NPC crew are paid off that tab: a prisoner on a ship you took (its faction's <c>hire.cost</c>), or a hand from a friendly crew
/// (their kind's standing with you 20 or more) within <see cref="HireReach"/> m, who joins the ship you are aboard or your nearest own ship.
/// A hired hand works under the Player Crew rules: they take the guns, the engine room and the magazine of your ship, never its helm, and
/// never stand in your way (you, your logic, remote and autopilot drive it as ever); they fight who hits the ship or whose faction is at
/// war with yours. After that they are kept by upkeep and shares of the take, not wages (GameCrewMuster.cs).
/// </summary>
public sealed partial class Game
{
    public const int CaptureBounty = 100, PrisonerBounty = 25;
    public const float HireReach = 15, OwnShipReach = 60;

    /// <summary>Server, each tick: tabs to their owners (GameTabs.cs); crews' upkeep, morale and shares (GameCrewMuster.cs: no wages).</summary>
    private void CrewHireTick()
    {
        TabTick();
        CrewMusterTick();
    }

    /// <summary>
    /// The bounty for a ship of <paramref name="victim"/> taken (GameCrewBoard.cs's capture), on the taker's tab with the power most hostile to the
    /// victim among those that trade with them (standing 0 or more). Nobody: no bounty.
    /// </summary>
    private void CrewBounty(byte by, int prisoners, byte victim)
    {
        if (by == 255)
            return;
        byte payer = 0;
        var worst = int.MaxValue;
        for (var f = 1; f < TabPowers && victim != 0; f++)
        {
            var power = (byte)f;
            if (power == victim || CrewPowers.Of(power) == null || CrewStanding(power, by) < 0)
                continue;
            var band = (int)Relations.BandOf(power, victim);
            if (band <= (int)RelBand.Hostile && band < worst)
                (worst, payer) = (band, power);
        }
        if (payer == 0)
        {
            SandboxHands.Notices.Add((by, "Nobody you trade with pays a bounty for that ship: it is yours to keep."));
            return;
        }
        var pay = CaptureBounty + PrisonerBounty * prisoners;
        TabTake(by, payer, pay); // (a take: the crew's shares first, GameCrewMuster.cs)
        SandboxHands.Notices.Add((by, $"Bounty: the {TabPowerName(payer)} owe you {pay} more for the ship"));
    }

    // ---- Hiring --------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Server: <paramref name="me"/> hires prisoner <paramref name="uid"/> on <paramref name="body"/>, or (body 0) the nearest member of a friendly
    /// NPC crew within <see cref="HireReach"/>. Null: hired; else why not.
    /// </summary>
    public string? CrewHire(Player me, ushort body, uint uid)
    {
        int m;
        CrewShip? from;
        if (body != 0)
        {
            if (Constructs.Get(body) is not { } pc || Crew.ShipOf(body) is not { } ps)
                return "no crew aboard that";
            if (pc.Owner != me.Id && !Factions.Shares(pc.Owner, me.Id))
                return "not your ship";
            m = CrewByUid(ps, uid);
            if (m < 0 || Crew.State[m] != CrewState.Surrendered)
                return "no such prisoner";
            from = ps;
        }
        else
        {
            (m, from) = CrewHireable(me);
            if (m < 0 || from == null)
                return $"no friendly crew within {HireReach:0} m to hire from (their kind must think well of you: standing 20 or more)";
        }
        var def = CrewPowers.KindOf(Crew.Fac[m]);
        var power = Crew.Fac[m];
        if (def is { CanHire: false } || from.Prize == false && def == null)
            return "they won't be hired";
        var ship = CrewOwnShip(me, from);
        if (ship == null)
            return $"be aboard your own ship, or within {OwnShipReach:0} m of one, to hire crew for it";
        // Every refusal before anything changes: a refused hire leaves no empty roster (and no ShipAi driver slot) behind.
        var cost = def?.HireCost ?? 0;
        var to = Crew.ShipOf(ship.Id);
        if (to != null && !to.Own && !to.Prize)
            return "that ship has a crew that isn't yours";
        if (to != null && to.MemberCount >= CrewWorld.MaxCrewPerBody)
            return "your ship's crew is full";
        if (!SandboxInfiniteParts && cost > 0 && TabOf(me.Id, power) < cost && GoodsValue(ship) < cost)
            return $"that costs {cost}: the {TabPowerName(power)} owe you {TabOf(me.Id, power)}, and your ship's bins don't hold that much in goods";
        to = CrewOwnRoster(ship, to);
        if (to == null)
            return "that ship can't take a crew";
        if (TabOrGoods(me.Id, power, cost, ship, out var paid) is { } why)
            return why;
        var (uidKeep, name, skill, health, fac, seed, xp, prisoner) = (Crew.Uid[m], Crew.Name[m], Crew.Skill[m], Crew.Health[m], Crew.Fac[m], Crew.Seed[m], Crew.Xp[m], Crew.State[m] == CrewState.Surrendered);
        Crew.Release(m, this);
        var hand = Crew.Add(to, CrewJob.Spare, -1, uidKeep, health, skill, name);
        if (hand >= 0)
            (Crew.Fac[hand], Crew.Seed[hand], Crew.Xp[hand], Crew.Mood[hand], Crew.Loyal[hand]) = (fac, seed, xp, (byte)(prisoner ? 120 : 180), 10); // (who they are, and their kind's standing; a prisoner starts unhappy)
        if (def != null)
            PowerDeed(RelEvent.Hire, power, me.Id, ship.WorldCom);
        CrewLog();
        Console.WriteLine($"[crew] player {me.Id} hired {CrewNames.Of(name)} ({def?.Name ?? "no kind"}) for {def?.HireCost ?? 0} off their tab onto construct {ship.Id}");
        SandboxHands.Notices.Add((me.Id, $"{CrewNames.Of(name)} joined your crew ({(paid.Length > 0 ? paid : "free")}; a {CrewPeople.ShareOf(seed, fac, xp)}% share of the take)"));
        to.SeatsDirty = true;
        return null;
    }

    /// <summary>The nearest member of a friendly NPC crew within reach, not a pilot at work if another will do.</summary>
    private (int, CrewShip?) CrewHireable(Player me)
    {
        var best = -1;
        CrewShip? bestShip = null;
        var bestD = HireReach;
        for (var i = 0; i < Crew.ShipHigh; i++)
        {
            if (Crew.Ships[i] is not { Faction: not 0, Own: false, Prize: false, Tier: CrewTier.Bodied } s || CrewPowers.KindOf(s.Faction) is not { CanHire: true } def
                || CrewStanding(s.Faction, me.Id) < 20 || s.Foe(me.Id) || Constructs.Get(s.Body) is not { IsStation: false } c) // (a station's staff and shoppers aren't for hire)
                continue;
            var d = Vector3.Distance(c.WorldCom, me.Position) - c.Radius;
            if (d > bestD)
                continue;
            for (var k = 0; k < s.MemberCount; k++)
            {
                var m = s.Members[k];
                if (Crew.State[m] is CrewState.Dead or CrewState.Scuttling || Crew.Job[m] == CrewJob.Pilot && s.MemberCount > 1)
                    continue;
                (best, bestShip, bestD) = (m, s, d);
                break;
            }
        }
        return (best, bestShip);
    }

    /// <summary>The own ship a hand joins: the prize they are on, the body you are aboard, else your nearest within <see cref="OwnShipReach"/>.</summary>
    private Construct? CrewOwnShip(Player me, CrewShip from)
    {
        if (from.Prize && Constructs.Get(from.Body) is { } prize && prize.Owner == me.Id)
            return prize;
        ref var h = ref SandboxHands.Hand(me.Id);
        var aboard = h.SeatBody != 0 ? h.SeatBody : me.Sim.RideBody;
        if (aboard != 0 && Constructs.Get(aboard) is { } a && a.Owner == me.Id && !a.Wreck)
            return a;
        Construct? best = null;
        var bestD = OwnShipReach;
        foreach (var c in Constructs.Bodies)
        {
            if (c.Owner != me.Id || c.Wreck || c.Loose || c.PartCount < 4)
                continue;
            var d = Vector3.Distance(c.WorldCom, me.Position) - c.Radius;
            if (d < bestD)
                (best, bestD) = (c, d);
        }
        return best;
    }

    // ---- Orders --------------------------------------------------------------------------------------------------------------------------

    /// <summary>Client (or host): a crew order (u16 body, u32 uid, u8 CrewOrder).</summary>
    public void SandboxSendCrewOrder(ushort body, uint uid, CrewOrder op)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Crew).U16(body).U32(uid).U8((byte)op);
        SandboxSendBuilt(w);
    }

    /// <summary>Server: a <see cref="CActKind.Crew"/>. Null: done; else why not.</summary>
    private string? CrewOrderAct(Player p, ushort body, uint uid, CrewOrder op)
    {
        switch (op)
        {
            case CrewOrder.Release:
                return CrewPrisoner(p, body, uid, "release");
            case CrewOrder.Drop:
                return CrewPrisoner(p, body, uid, "drop");
            case CrewOrder.Hire:
                return CrewHire(p, body, uid);
            case CrewOrder.Interrogate:
                return CrewInterrogate(p, body, uid);
            case CrewOrder.Ransom:
                return CrewRansom(p, body, uid);
            case CrewOrder.Hall:
                return CrewHallSend(p, body);
            case CrewOrder.Sign:
                return CrewSign(p, body, (int)Math.Min(uid, 255));
        }
        if (Constructs.Get(body) is not { } c || Crew.ShipOf(body) is not { Own: true } s)
            return "no crew of yours aboard that";
        if (c.Owner != p.Id && !Factions.Shares(c.Owner, p.Id))
            return "not your ship";
        switch (op)
        {
            case CrewOrder.Dismiss:
                var m = CrewByUid(s, uid);
                if (m < 0)
                    return "no such hand";
                Crew.Release(m, this);
                s.SeatsDirty = true;
                return null;
            case CrewOrder.Interrogator:
                return CrewMakeInterrogator(s, uid);
            case CrewOrder.HoldFire:
            case CrewOrder.FireAtWill:
                s.HoldFire = op == CrewOrder.HoldFire;
                s.SeatsDirty = true;
                return null;
        }
        return "no such crew order";
    }

    // ---- The roster to clients (the Crew window) ------------------------------------------------------------------------------------------

    /// <summary>One crewed body as a client knows it (an own crew, or prisoners on a prize).</summary>
    public sealed class CrewRosterView
    {
        public ushort Body;
        public byte Owner, Berths;
        public int Version; // bumped on each read (the Crew panel's cards follow it)
        public bool Own, Prize, HoldFire;
        public readonly List<RosterHand> Members = new(CrewWorld.MaxCrewPerBody);
    }

    /// <summary>One member on a roster as a client knows them; who they are (stats, traits, rank) comes from NameNo, Seed, Fac, Skill and Xp (CrewPeople).</summary>
    public readonly record struct RosterHand(uint Uid, string Name, CrewJob Job, CrewState State, byte Hp, byte Fac, bool Officer)
    {
        public ushort NameNo { get; init; }
        public ushort Seed { get; init; }
        public byte Skill { get; init; }
        public ushort Xp { get; init; }
        public byte Mood { get; init; }
        public byte Loyal { get; init; }
        public byte Unfed { get; init; }
        public byte Dry { get; init; }
    }

    /// <summary>Client (and the host): the rosters of own crews and prizes (<see cref="Msg.CrewRoster"/>).</summary>
    public readonly Dictionary<ushort, CrewRosterView> CrewRosters = new();

    private int _rosterAt;

    /// <summary>Host: own crews' and prizes' rosters when they change (a few a tick; rare).</summary>
    private void CrewRosterSend()
    {
        var sent = 0;
        for (var n = 0; n < Crew.ShipHigh && sent < 4; n++)
        {
            if (_rosterAt >= Crew.ShipHigh)
                _rosterAt = 0;
            var i = _rosterAt++;
            if (Crew.Ships[i] is not { } s || !(s.Own || s.Prize) || !s.RosterDirty || Constructs.Get(s.Body) is not { } c)
                continue;
            s.RosterDirty = false;
            WriteRoster(s, c);
            if (!Net.IsOffline)
                Net.Broadcast(_w.Span, PacketReliability.ReliableOrdered);
            var r = new PacketReader(_w.Span[1..]);
            ReadCrewRoster(ref r); // (the host's own window)
            sent++;
        }
    }

    /// <summary>The last crew job (a roster's job byte is capped by it, so a new job is never read as another).</summary>
    private static readonly CrewJob LastJob = Enum.GetValues<CrewJob>().Max();

    private void WriteRoster(CrewShip s, Construct c)
    {
        var n = 0;
        for (var k = 0; k < s.MemberCount; k++)
            if (Crew.State[s.Members[k]] != CrewState.Dead)
                n++;
        _w.Begin(Msg.CrewRoster).U16(s.Body).U8(c.Owner).U8((byte)((s.Own ? 1 : 0) | (s.Prize ? 2 : 0) | (s.HoldFire ? 4 : 0))).U8((byte)Math.Clamp(!s.Own ? 0 : s.Berths >= 0 ? s.Berths : CrewBerths(c, s), 0, 255)).U8((byte)n);
        for (var k = 0; k < s.MemberCount; k++)
        {
            var m = s.Members[k];
            if (Crew.State[m] == CrewState.Dead)
                continue;
            _w.U32(Crew.Uid[m]).U16(Crew.Name[m]).U8((byte)((byte)Crew.Job[m] | (_officers.ContainsKey(Crew.Uid[m]) ? 0x80 : 0))).U8((byte)Crew.State[m]).U8((byte)Math.Clamp(Crew.Health[m] / CrewWorld.MemberHealth * 255, 0, 255)).U8(Crew.Fac[m])
                .U16(Crew.Seed[m]).U8(Crew.Skill[m]).U16(Crew.Xp[m]).U8(Crew.Mood[m]).U8(Crew.Loyal[m]).U8(Crew.Unfed[m]).U8(Crew.Dry[m]); // (504: who they are and how they serve)
        }
    }

    /// <summary>A joiner hears every own crew's and prize's roster.</summary>
    private void SendCrewRosters(RakNetGUID to)
    {
        for (var i = 0; i < Crew.ShipHigh; i++)
            if (Crew.Ships[i] is { } s && (s.Own || s.Prize) && Constructs.Get(s.Body) is { } c)
            {
                WriteRoster(s, c);
                Net.SendTo(to, _w.Span, PacketReliability.ReliableOrdered);
            }
    }

    /// <summary>Client: Msg.CrewRoster (u16 body, u8 owner, u8 flags: 1 own, 2 prize, 4 hold fire; u8 berths, u8 n, n x (u32 uid, u16 name, u8 job, u8 state, u8 health, u8 kind, u16 seed, u8 skill, u16 xp, u8 morale, u8 loyalty, u8 unfed, u8 dry); n 0 and flags 0: gone).</summary>
    private void ReadCrewRoster(ref PacketReader r)
    {
        var body = r.U16();
        var owner = r.U8();
        var flags = r.U8();
        var berths = r.U8();
        int n = r.U8();
        if (n > CrewWorld.MaxCrewPerBody || !r.Has(n * 19))
        {
            Console.WriteLine($"[crew] a roster of {n} for construct {body} didn't read: dropped");
            return;
        }
        if (n == 0 && flags == 0)
        {
            CrewRosters.Remove(body);
            return;
        }
        if (!CrewRosters.TryGetValue(body, out var v))
            CrewRosters[body] = v = new CrewRosterView { Body = body };
        (v.Owner, v.Own, v.Prize, v.HoldFire, v.Berths) = (owner, (flags & 1) != 0, (flags & 2) != 0, (flags & 4) != 0, berths);
        v.Members.Clear();
        v.Version++;
        for (var k = 0; k < n; k++)
        {
            var uid = r.U32();
            var no = r.U16();
            var jb = r.U8();
            var hand = new RosterHand(uid, CrewNames.Of(no), (CrewJob)Math.Min(jb & 0x7F, (int)LastJob), (CrewState)Math.Min((int)r.U8(), (int)CrewState.Scuttling), r.U8(), r.U8(), (jb & 0x80) != 0); // (job byte bit 7: an officer prisoner, protocol 346)
            v.Members.Add(hand with { NameNo = no, Seed = r.U16(), Skill = r.U8(), Xp = r.U16(), Mood = r.U8(), Loyal = r.U8(), Unfed = r.U8(), Dry = r.U8() });
        }
    }

    /// <summary>Host: a roster that went (the crew disbanded): clients drop it.</summary>
    private void CrewRosterGone(ushort body)
    {
        if (!CrewRosters.Remove(body))
            return; // (never sent: not an own crew or a prize)
        _w.Begin(Msg.CrewRoster).U16(body).U8(255).U8(0).U8(0).U8(0);
        if (!Net.IsOffline)
            Net.Broadcast(_w.Span, PacketReliability.ReliableOrdered);
    }
}
