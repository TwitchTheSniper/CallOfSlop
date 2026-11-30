using System.Numerics;
using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>
/// Signing on and keeping crew (docs/sandbox/crew.md; Karl, 2026-11-29: upkeep plus shares). There is no money and no wage. A hand signs on
/// once, for a signing paid off your tab with their power or in goods from the hold, and after that is owed:
/// <list type="bullet">
/// <item>upkeep every crew day (<see cref="CrewPeople.DayTicks"/>): their food and water out of the ship's bins, and a berth (a bunk; air is
/// counted by the rooms already, ShipRooms.cs);</item>
/// <item>a share of the take: every sale, bounty, ransom and contract that puts value on your tab (<see cref="TabTake"/>) pays each hand
/// their share first, by their rank, kind and traits, up to <see cref="CrewPeople.Table.ShareCap"/>% of it for the whole crew.</item>
/// </list>
/// Morale rises when they are fed, bunked, paid and winning, and falls with hunger, crowding, dry spells, fights and shipmates lost. Loyalty
/// grows with every day served and holds a low-morale hand on longer. Nobody leaves in space: an unhappy hand quits at the next dock.
/// People to sign are found only where they would be: the station your ship is moored at has its hall of hands looking for a berth, made
/// fresh each crew day from its power's people (<see cref="HallOf"/>); prisoners aboard are signed from the Faction window as before
/// (GameCrewHire.cs). The crew console (a Ship Designer piece, DesignParts.Crew.cs) opens the panel for both.
/// </summary>
public sealed partial class Game
{
    /// <summary>One person in a station's hall (made from the station, the day and their place in it: the host and client agree by the wire).</summary>
    public readonly record struct HallHand(byte Slot, ushort Name, ushort Seed, byte Power, byte Skill, ushort Xp, int Signing, byte Share, bool Refuses);

    /// <summary>Client (and the host): the hall the host last sent this person, for the ship <see cref="HallShip"/> (Msg.CrewHall).</summary>
    public readonly List<HallHand> Hall = new(12);
    public ushort HallShip;
    public string HallWhy = "", HallStation = "";
    public int HallVersion;

    private readonly HashSet<ulong> _hallSigned = new();
    private long _musterDayAt, _musterQuitAt;
    private readonly Dictionary<ushort, byte> _musterLost = new();
    private readonly Dictionary<ushort, long> _musterSaid = new();

    // ---- The hall ------------------------------------------------------------------------------------------------------------------------

    private long MusterDay => ServerTick / CrewPeople.DayTicks;

    /// <summary>The people looking for a berth at station <paramref name="st"/> today (its power's; none signed yet), into <paramref name="into"/>.</summary>
    private void HallOf(Construct st, byte power, byte player, List<HallHand> into)
    {
        into.Clear();
        var kind = CrewPowers.KindOf(power);
        if (kind is not { CanHire: true })
            return;
        var t = CrewPeople.T;
        var day = MusterDay;
        var h0 = CrewPeople.Mix((uint)st.Id * 73856093u ^ (uint)day * 19349663u);
        var n = t.HallMin + (int)(h0 % (uint)(t.HallMax - t.HallMin + 1));
        var refuses = CrewStanding(power, player) < (CrewPeople.KindPeople(power)?.MinStanding ?? 0);
        HallMake(h0, n, kind, power, refuses, _hallSigned, HallKey(st.Id, day, 0), into);
    }

    /// <summary>A hall's <paramref name="n"/> people of <paramref name="power"/> from hash <paramref name="h0"/>, less those whose key (<paramref name="keyBase"/> + slot) is in <paramref name="signed"/> (also the crew hiring bench's: GameCrewBench.cs).</summary>
    private static void HallMake(uint h0, int n, NpcFactionDef kind, byte power, bool refuses, HashSet<ulong> signed, ulong keyBase, List<HallHand> into)
    {
        var pool = CrewPeople.PoolOf(kind.Name);
        for (var k = 0; k < n; k++)
        {
            if (signed.Contains(keyBase + (ulong)k))
                continue;
            var h = CrewPeople.Mix(h0 + (uint)k * 83492791u);
            var roll = (int)((h >> 4) % 100);
            var spread = (int)((h >> 12) % 1000);
            var xp = roll < 60 ? spread * 300 / 1000 : roll < 85 ? 300 + spread * 700 / 1000 : roll < 97 ? 1000 + spread * 3 / 2 : 2500 + spread * 3 / 2;
            var skill = (byte)(kind.SkillMin + (int)((h >> 9) % (uint)(kind.SkillMax - kind.SkillMin + 1)));
            var seed = (ushort)(h >> 16);
            into.Add(new HallHand((byte)k, CrewPeople.NameFor(pool, h * 7919u), seed, power, skill, (ushort)xp, CrewPeople.SigningOf(power, xp),
                (byte)CrewPeople.ShareOf(seed, power, xp), refuses));
        }
    }

    private static ulong HallKey(ushort station, long day, int slot) => ((ulong)station << 40) | ((ulong)(day & 0xFFFFFFFF) << 8) | (byte)slot;

    /// <summary>Server: the hall for <paramref name="p"/> aboard <paramref name="shipId"/> (or why there is none) to them.</summary>
    private string? CrewHallSend(Player p, ushort shipId)
    {
        var why = StationTradeCheck(p, shipId, out _, out var st, out var m);
        var power = why == null ? StationPower(m) : (byte)0;
        var list = new List<HallHand>(12);
        if (why == null)
            HallOf(st, power, p.Id, list);
        var station = why == null && m.Def >= 0 && m.Def < StationMarkets.All.Length ? StationMarkets.All[m.Def].Name : "";
        if (why == null && list.Count == 0)
            why = CrewPowers.KindOf(power) is { CanHire: true } ? "nobody here is looking for a berth today: come back tomorrow" : $"the {TabPowerName(power)} don't sign on with outsiders";
        HallSend(p, shipId, why ?? "", station, list);
        return null;
    }

    /// <summary>Server: a hall (or why there is none) to <paramref name="p"/>: Msg.CrewHall.</summary>
    private void HallSend(Player p, ushort shipId, string why, string station, List<HallHand> list)
    {
        _w.Begin(Msg.CrewHall).U16(shipId).Str(why).Str(station).U8((byte)Math.Min(list.Count, 12));
        for (var k = 0; k < list.Count && k < 12; k++)
        {
            var x = list[k];
            _w.U8(x.Slot).U16(x.Name).U16(x.Seed).U8(x.Power).U8(x.Skill).U16(x.Xp).U16((ushort)Math.Min(x.Signing, 65535)).U8(x.Share).U8((byte)(x.Refuses ? 1 : 0));
        }
        if (p.Id == LocalId || p.Bot == null && Net.IsOffline)
        {
            var r = new PacketReader(_w.Span[1..]);
            ReadCrewHall(ref r);
        }
        else if (GuidOf(p) is { } guid)
            Net.SendTo(guid, _w.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary>Client: Msg.CrewHall (u16 ship, text why not ("": none), text station, u8 n, n x (u8 slot, u16 name, u16 seed, u8 power, u8 skill, u16 xp, u16 signing, u8 share, u8 1 refuses)).</summary>
    private void ReadCrewHall(ref PacketReader r)
    {
        HallShip = r.U16();
        HallWhy = r.Str();
        HallStation = r.Str();
        int n = r.U8();
        Hall.Clear();
        if (n > 12 || !r.Has(n * 13))
        {
            Console.WriteLine($"[crew] a hall of {n} didn't read: dropped");
            return;
        }
        for (var k = 0; k < n; k++)
            Hall.Add(new HallHand(r.U8(), r.U16(), r.U16(), r.U8(), r.U8(), r.U16(), r.U16(), r.U8(), r.U8() != 0));
        HallVersion++;
    }

    /// <summary>Server: <paramref name="p"/> signs on hall slot <paramref name="slot"/> of the station their ship <paramref name="shipId"/> is moored at. Null: signed.</summary>
    private string? CrewSign(Player p, ushort shipId, int slot)
    {
        if (StationTradeCheck(p, shipId, out var ship, out var st, out var m) is { } why)
            return why;
        if (ship.Owner != p.Id && !Factions.Shares(ship.Owner, p.Id))
            return "not your ship";
        var power = StationPower(m);
        var list = new List<HallHand>(12);
        HallOf(st, power, p.Id, list);
        var at = list.FindIndex(x => x.Slot == slot);
        if (at < 0)
            return "they have signed on elsewhere";
        var x = list[at];
        if (x.Refuses)
            return $"{CrewNames.Of(x.Name)} won't sign with you: the {TabPowerName(power)} don't think well enough of you";
        var to = Crew.ShipOf(ship.Id);
        if (to != null && !to.Own && !to.Prize)
            return "that ship has a crew that isn't yours";
        if (to != null && to.MemberCount >= CrewWorld.MaxCrewPerBody)
            return "your ship's crew is full";
        var hands = to != null ? CrewHands(to) : 0;
        if (hands >= CrewBerths(ship, to))
            return $"no free berth aboard: {hands} hands for {CrewBerths(ship, to)} berths (fit another bunk in the Ship Designer)";
        if (!SandboxInfiniteParts && x.Signing > 0 && TabOf(p.Id, power) < x.Signing && GoodsValue(ship) < x.Signing)
            return $"signing {CrewNames.Of(x.Name)} costs {x.Signing}: the {TabPowerName(power)} owe you {TabOf(p.Id, power)}, and your ship's bins don't hold that much in goods";
        if (CrewOwnRoster(ship, to) is not { } roster)
            return "that ship can't take a crew";
        if (TabOrGoods(p.Id, power, x.Signing, ship, out var paid) is { } short_)
            return short_;
        var hand = Crew.Add(roster, CrewJob.Spare, -1, 0, CrewWorld.MemberHealth, x.Skill, x.Name);
        if (hand < 0)
            return "your ship's crew is full";
        (Crew.Fac[hand], Crew.Seed[hand], Crew.Xp[hand], Crew.Mood[hand], Crew.Loyal[hand]) = (power, x.Seed, x.Xp, 200, 30);
        _hallSigned.Add(HallKey(st.Id, MusterDay, slot));
        PowerDeed(RelEvent.Hire, power, p.Id, ship.WorldCom);
        roster.SeatsDirty = roster.RosterDirty = true;
        CrewLog();
        var rank = CrewPeople.T.Ranks[CrewPeople.RankOf(x.Xp)].Name;
        Console.WriteLine($"[crew] player {p.Id} signed {CrewNames.Of(x.Name)} ({rank}, {TabPowerName(power)}) at {st.Id} onto construct {ship.Id} for {x.Signing}, share {x.Share}%");
        SandboxHands.Notices.Add((p.Id, $"{CrewNames.Of(x.Name)} ({rank}) signed on ({(paid.Length > 0 ? paid : "no signing")}; a {x.Share}% share of the take)"));
        CrewHallSend(p, ship.Id);
        return null;
    }

    /// <summary>Server: the roster a new hand of <paramref name="ship"/> joins (its own crew, made empty for the first; a prize's becomes yours). Null: it can't take one.</summary>
    private CrewShip? CrewOwnRoster(Construct ship, CrewShip? to)
    {
        to ??= Crew.Crew(ship, ShipAiMode.Strangers, faction: CrewPowers.ForKindName("Player Crew"), empty: true);
        if (to is { Prize: true, Own: false })
        {
            // A prize's first hand: its roster becomes your crew (the rest stay prisoners aboard it).
            to.Prize = false;
            CrewWorld.SetFaction(ship, to, CrewPowers.ForKindName("Player Crew"));
            to.Act = BoardAct.Hold;
            CrewTeamsFollow(to);
        }
        return to is { Own: true } ? to : null;
    }

    // ---- Berths and hands ----------------------------------------------------------------------------------------------------------------

    /// <summary>A ship's berths: its design bunks' and its crew stations to rest at (O(parts): on a sign and once a crew day), kept on the roster for its sends.</summary>
    private static int CrewBerths(Construct c, CrewShip? s)
    {
        var n = CountBerths(c, s);
        if (s != null)
            s.Berths = n;
        return n;
    }

    private static int CountBerths(Construct c, CrewShip? s)
    {
        var n = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (DesignParts.IsBunk(c.DefOf(i)))
                n += CrewPeople.T.BerthsPerBunk;
        if (s != null)
            for (var k = 0; k < s.StCount; k++)
                if (s.StKind[k] == CrewStationKind.Rest)
                    n++;
        return n;
    }

    /// <summary>Its hands: members alive and not prisoners.</summary>
    private int CrewHands(CrewShip s)
    {
        var n = 0;
        for (var k = 0; k < s.MemberCount; k++)
            if (Crew.State[s.Members[k]] is not (CrewState.Dead or CrewState.Surrendered))
                n++;
        return n;
    }

    private bool IsHand(int m) => Crew.State[m] is not (CrewState.Dead or CrewState.Surrendered);

    // ---- Shares of the take --------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Server: value <paramref name="power"/> owes <paramref name="player"/> for a take (a sale, a bounty, a ransom, a contract), less the
    /// crew's shares: every hand of the player's own crews is paid theirs first, the whole crew at most the cap. Creative: no shares.
    /// </summary>
    public void TabTake(byte player, byte power, long amount, bool shares = false)
    {
        if (amount <= 0 || SandboxInfiniteParts && !shares) // (shares: the crew hiring bench's take, which pays them in Creative too)
        {
            TabGive(player, power, amount);
            return;
        }
        var t = CrewPeople.T;
        var share = 0;
        for (var i = 0; i < Crew.ShipHigh; i++)
        {
            if (Crew.Ships[i] is not { Own: true } s || Constructs.Get(s.Body) is not { } c || c.Owner != player)
                continue;
            for (var k = 0; k < s.MemberCount; k++)
                if (s.Members[k] is var m && IsHand(m))
                    share += CrewPeople.ShareOf(Crew.Seed[m], Crew.Fac[m], Crew.Xp[m]);
        }
        if (share == 0)
        {
            TabGive(player, power, amount);
            return;
        }
        var pct = Math.Min(share, t.ShareCap);
        var cut = amount * pct / 100;
        TabGive(player, power, amount - cut);
        for (var i = 0; i < Crew.ShipHigh; i++)
        {
            if (Crew.Ships[i] is not { Own: true } s || Constructs.Get(s.Body) is not { } c || c.Owner != player)
                continue;
            for (var k = 0; k < s.MemberCount; k++)
                if (s.Members[k] is var m && IsHand(m))
                {
                    Crew.Dry[m] = 0;
                    Crew.Mood[m] = (byte)Math.Clamp(Crew.Mood[m] + (int)(t.MoodPaid * 255 * Math.Min(1, (double)cut / Math.Max(1, share * 10))), 0, 255);
                    CrewGainXp(c, s, m, t.XpTake);
                }
            s.RosterDirty = true;
        }
        if (cut > 0)
            SandboxHands.Notices.Add((player, $"The crew's shares: {cut} of {amount} ({pct}%){(share > t.ShareCap ? $", capped at {t.ShareCap}%" : "")}"));
    }

    private void CrewGainXp(Construct c, CrewShip s, int m, int xp)
    {
        var was = CrewPeople.RankOf(Crew.Xp[m]);
        Crew.Xp[m] = (ushort)Math.Min(60000, Crew.Xp[m] + xp);
        var now = CrewPeople.RankOf(Crew.Xp[m]);
        if (now > was)
        {
            SandboxHands.Notices.Add((c.Owner, $"{CrewNames.Of(Crew.Name[m])} is now {CrewPeople.T.Ranks[now].Name}: better at the work, and asks a {CrewPeople.ShareOf(Crew.Seed[m], Crew.Fac[m], Crew.Xp[m])}% share"));
            s.RosterDirty = true;
        }
    }

    // ---- Upkeep and morale ---------------------------------------------------------------------------------------------------------------

    /// <summary>Server, each tick: once a crew day, every own crew's upkeep, morale and experience; every 5 s, hands who want off leave a moored ship.</summary>
    private void CrewMusterTick()
    {
        if (ServerTick >= _musterQuitAt)
        {
            _musterQuitAt = ServerTick + 5L * World.TickRate;
            CrewQuitAtDock();
        }
        if (ServerTick < _musterDayAt)
            return;
        var first = _musterDayAt == 0;
        _musterDayAt = ServerTick + CrewPeople.DayTicks;
        if (first || _hallSigned.Count > 4096)
            _hallSigned.Clear();
        if (first || SandboxInfiniteParts)
            return; // (the first: no day has passed; Creative: they keep themselves)
        for (var i = 0; i < Crew.ShipHigh; i++)
            if (Crew.Ships[i] is { Own: true } s && Constructs.Get(s.Body) is { } c && Players.ContainsKey(c.Owner))
                CrewDay(c, s);
    }

    private void CrewDay(Construct c, CrewShip s)
    {
        var t = CrewPeople.T;
        var food = RecyclingTable.Current.IdOf(t.FoodMat);
        var water = RecyclingTable.Current.IdOf(t.WaterMat);
        var berths = CrewBerths(c, s);
        var lostWas = _musterLost.TryGetValue(c.Id, out var lw) ? lw : s.Lost;
        var lost = Math.Max(0, s.Lost - lostWas);
        _musterLost[c.Id] = s.Lost;
        var fought = s.DoerAt > 0 && Crew.Tick - s.DoerAt < CrewPeople.DayTicks;
        var medic = 0;
        for (var k = 0; k < s.MemberCount; k++)
            if (s.Members[k] is var m && IsHand(m))
                medic = Math.Max(medic, CrewPeople.Stat(CrewStat.Medical, Crew.Seed[m], Crew.Fac[m], Crew.Skill[m], Crew.Xp[m]));
        var hungry = 0;
        var thirsty = 0;
        var bunked = 0;
        for (var k = s.MemberCount - 1; k >= 0; k--) // (backwards: a hand who dies of thirst leaves the roster, moving the later ones down)
        {
            var m = s.Members[k];
            if (!IsHand(m))
                continue;
            var (loyalRate, fightRate, drift) = CrewPeople.TempersOf(Crew.Seed[m], Crew.Fac[m]);
            var fed = food != 0 && TakeMaterial(c, food, CrewPeople.FoodOf(Crew.Seed[m], Crew.Fac[m]));
            var watered = water != 0 && TakeMaterial(c, water, t.WaterUnits);
            var mood = Crew.Mood[m] / 255f + drift;
            if (fed && watered)
            {
                mood += t.MoodFed;
                Crew.Unfed[m] = 0;
            }
            else
            {
                mood += (fed ? 0 : t.MoodHungry) + (watered ? 0 : t.MoodThirsty);
                Crew.Unfed[m] = (byte)Math.Min(255, Crew.Unfed[m] + 1);
                hungry += fed ? 0 : 1;
                thirsty += watered ? 0 : 1;
                if (!watered && Crew.Unfed[m] >= 3)
                {
                    Crew.Hurt(m, CrewWorld.MemberHealth * 0.25f, this); // (three days without water: they weaken)
                    if (Crew.Ship[m] < 0 || Crew.State[m] == CrewState.Dead)
                        continue; // (they died of it)
                }
            }
            if (++bunked > berths)
                mood += t.MoodNoBerth;
            Crew.Dry[m] = (byte)Math.Min(255, Crew.Dry[m] + 1);
            if (Crew.Dry[m] > t.DryDays)
                mood += t.MoodDry;
            if (fought)
                mood += t.MoodFight * fightRate;
            mood += t.MoodShipmateLost * lost;
            Crew.Mood[m] = (byte)Math.Clamp(mood * 255, 0, 255);
            Crew.Loyal[m] = (byte)Math.Clamp(Crew.Loyal[m] + t.LoyaltyDay * loyalRate * 255, 0, 255);
            if (Crew.State[m] != CrewState.Dead && Crew.Health[m] < CrewWorld.MemberHealth)
                Crew.Health[m] = MathF.Min(CrewWorld.MemberHealth, Crew.Health[m] + 5 + medic * 0.3f); // (rest, and the ship's best medic)
            CrewGainXp(c, s, m, t.XpDay + (fought ? t.XpFight : 0));
            if (WantsOff(m))
                SandboxHands.Notices.Add((c.Owner, $"{CrewNames.Of(Crew.Name[m])} wants off at the next dock ({Unhappy(m, bunked > berths)})"));
        }
        if (hungry > 0 || thirsty > 0)
            SandboxHands.Notices.Add((c.Owner, $"Your crew went short today: {(hungry > 0 ? $"{hungry} without {t.FoodMat}" : "")}{(hungry > 0 && thirsty > 0 ? ", " : "")}{(thirsty > 0 ? $"{thirsty} without {t.WaterMat}" : "")} (keep it in the ship's bins)"));
        s.RosterDirty = true;
        Console.WriteLine($"[crew] construct {c.Id}: crew day, {CrewHands(s)} hands, {berths} berths, {hungry} hungry, {thirsty} thirsty{(fought ? ", fought" : "")}");
    }

    /// <summary>Server: <paramref name="units"/> of material <paramref name="mat"/> out of <paramref name="c"/>'s bins, all or none.</summary>
    private bool TakeMaterial(Construct c, byte mat, int units)
    {
        if (units <= 0)
            return true;
        var have = 0;
        for (var i = 0; i < c.PartCount && have < units; i++)
            if (c.DefOf(i).IsBin && Constructs.StoreOf(c, i) is { Amount: > 0 } st && st.Material == mat)
                have += st.Amount;
        if (have < units)
            return false;
        for (var i = 0; i < c.PartCount && units > 0; i++)
            if (c.DefOf(i).IsBin && Constructs.StoreOf(c, i) is { Amount: > 0 } st && st.Material == mat)
                units -= Constructs.Withdraw(c, i, Math.Min(units, st.Amount));
        return true;
    }

    /// <summary>Whether a hand's morale is under their line: their kind's, lowered by loyalty (a loyal hand puts up with more).</summary>
    private bool WantsOff(int m)
    {
        var line = (CrewPeople.KindPeople(Crew.Fac[m])?.QuitMood ?? 0.25f) * (1 - 0.7f * Crew.Loyal[m] / 255f);
        return Crew.Mood[m] / 255f < line;
    }

    private string Unhappy(int m, bool noBerth)
    {
        var t = CrewPeople.T;
        return Crew.Unfed[m] > 0 ? "hungry" : Crew.Dry[m] > t.DryDays ? $"no share of the take for {Crew.Dry[m]} days" : noBerth ? "no berth" : "low morale";
    }

    /// <summary>Hands who want off leave a ship moored at a station (never in space).</summary>
    private void CrewQuitAtDock()
    {
        for (var i = 0; i < Crew.ShipHigh; i++)
        {
            if (Crew.Ships[i] is not { Own: true } s || Constructs.Get(s.Body) is not { MooredTo: not 0 } c)
                continue;
            for (var k = s.MemberCount - 1; k >= 0; k--)
            {
                var m = s.Members[k];
                if (!IsHand(m) || !WantsOff(m))
                    continue;
                SandboxHands.Notices.Add((c.Owner, $"{CrewNames.Of(Crew.Name[m])} signed off at the dock ({Unhappy(m, false)})"));
                Console.WriteLine($"[crew] construct {c.Id}: hand {Crew.Uid[m]} signed off at the dock (morale {Crew.Mood[m] * 100 / 255}%)");
                Crew.Release(m, this);
                s.SeatsDirty = s.RosterDirty = true;
            }
        }
    }

    /// <summary>A member's stat (for the work they do: an engineer's job time).</summary>
    public int CrewStatOf(int m, CrewStat stat) => Crew.StatOf(m, stat);

    // ---- Window tool test states (Program.WindowShotPlay.cs "crewmuster") ------------------------------------------------------------------

    /// <summary>Host, a test state: the ship <paramref name="me"/> rides (or their nearest own body) with a hall of <paramref name="powerName"/>'s
    /// people as if moored at one of its stations, to this player; "sign N" signs slot N onto it (no mooring, no cost); "day" runs a crew day now.</summary>
    internal string CrewMusterTest(Player me, string verb, string arg)
    {
        var ship = Constructs.Get(me.Sim.RideBody) ?? Constructs.Bodies.Where(c => c.Owner == me.Id && !c.Wreck && c.PartCount > 4).OrderBy(c => Vector3.Distance(c.WorldCom, me.Position)).FirstOrDefault();
        if (ship == null)
            return "no ship of yours here";
        var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var power = words.Length > 0 && !int.TryParse(words[0], out _) ? CrewPowers.Find(words[0]) : (byte)0;
        if (power == 0)
            for (var f = 1; f < TabPowers && power == 0; f++)
                if (CrewPowers.KindOf((byte)f) is { CanHire: true, Name: not "Player Crew" })
                    power = (byte)f;
        var list = new List<HallHand>(12);
        HallOf(ship, power, me.Id, list);
        switch (verb)
        {
            case "hall":
                _w.Begin(Msg.CrewHall).U16(ship.Id).Str("").Str($"{TabPowerName(power)} test hall").U8((byte)list.Count);
                foreach (var x in list)
                    _w.U8(x.Slot).U16(x.Name).U16(x.Seed).U8(x.Power).U8(x.Skill).U16(x.Xp).U16((ushort)Math.Min(x.Signing, 65535)).U8(x.Share).U8((byte)(x.Refuses ? 1 : 0));
                var r = new PacketReader(_w.Span[1..]);
                ReadCrewHall(ref r);
                return $"construct {ship.Id}: {list.Count} at the {TabPowerName(power)}'s hall: {string.Join(", ", list.Select(x => $"{CrewNames.Of(x.Name)} {CrewPeople.T.Ranks[CrewPeople.RankOf(x.Xp)].Name} share {x.Share}% signing {x.Signing}"))}";
            case "station": // ("station N": hall slot N of the station the ship is moored at, through the server's own Sign on: CrewSign)
                return CrewSign(me, ship.Id, int.TryParse(arg.Split(' ')[^1], out var sn) ? sn : 0) is { } no ? $"refused: {no}" : $"signed slot {sn} onto construct {ship.Id} at its station";
            case "sign":
                var at = list.FindIndex(x => x.Slot == (int.TryParse(arg.Split(' ')[^1], out var n) ? n : 0));
                if (at < 0 || CrewOwnRoster(ship, Crew.ShipOf(ship.Id)) is not { } roster)
                    return "no such slot, or the ship can't take a crew";
                var h = list[at];
                var m = Crew.Add(roster, CrewJob.Spare, -1, 0, CrewWorld.MemberHealth, h.Skill, h.Name);
                if (m < 0)
                    return "the crew is full";
                (Crew.Fac[m], Crew.Seed[m], Crew.Xp[m], Crew.Mood[m], Crew.Loyal[m]) = (h.Power, h.Seed, h.Xp, 200, 30);
                _hallSigned.Add(HallKey(ship.Id, MusterDay, h.Slot));
                roster.SeatsDirty = roster.RosterDirty = true;
                return $"signed {CrewNames.Of(h.Name)} onto construct {ship.Id} ({CrewHands(roster)} hands, {CrewBerths(ship, roster)} berths)";
            case "day":
                if (Crew.ShipOf(ship.Id) is not { Own: true } own)
                    return "no own crew aboard";
                CrewDay(ship, own);
                return $"a crew day on construct {ship.Id}: {string.Join(", ", Enumerable.Range(0, own.MemberCount).Select(k => own.Members[k]).Where(IsHand).Select(k => $"{CrewNames.Of(Crew.Name[k])} morale {Crew.Mood[k] * 100 / 255}% unfed {Crew.Unfed[k]} xp {Crew.Xp[k]}"))}";
            case "take":
                TabTake(me.Id, power, int.TryParse(arg.Split(' ')[^1], out var v) ? v : 1000);
                return $"took on the tab with the {TabPowerName(power)}: it is {TabOf(me.Id, power)}";
        }
        return "crewmuster hall [POWER] | sign [POWER] N | day | take [POWER] N";
    }
}
