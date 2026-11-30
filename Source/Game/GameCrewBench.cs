namespace CallOfSlop;

/// <summary>What the crew hiring bench asks of the host (CrewOrder.Bench's u8, with a u32 uid and an i32 value: GameCrewBench.cs).</summary>
public enum CrewBenchOp : byte
{
    Hall, // the bench's hall to this player (Msg.CrewHall)
    Reroll, // a new hall
    Power, // the hall's people come from power `value` (a new hall)
    HireSlot, // sign the hall's slot `uid` on, free
    HireRandom, // `value` random people of the hall's power, free
    Fill, // a hand for every station aboard that has none (not the couches)
    Fire, // hand `uid` leaves
    FireAll,
    Kill, // hand `uid` dies (shipmates lost, as in a fight)
    Heal, // hand `uid` to full health, fed, with a share just paid
    Hurt, // hand `uid` loses a quarter of their health
    Skill, // hand `uid`'s skill to `value` (0-255)
    Xp, // ... experience to `value` (0-60000: the rank)
    Mood, // ... morale to `value` (0-255)
    Loyal, // ... loyalty to `value` (0-255)
    Reseed, // ... a new seed: new stat spread and traits
    Home, // ... their home power to `value` (their kind's leanings, names list stays)
    Station, // ... straight to a station of kind `value` (CrewStationKind; 255: stand down)
    Bodies, // the ship's crew bodies: `value` 0 off (records only), 1 on
    Day, // a crew day now (upkeep, morale, experience; Creative too)
    Take, // a take of `value` on your tab with the hall's power: the crew's shares first
    StatOverride, // every member in the world: every stat `value` (-1: their own), CrewWorld.StatOverride
}

/// <summary>
/// The crew hiring bench (Karl, 2026-11-30: "add crew hiring to a part such as crew hiring bench ... for debugging"; docs/sandbox/crew.md):
/// a Ship Designer piece that opens the crew console's panel with a Debug tab (UiCrewBench.cs). It works the same crew records as play does
/// (GameCrewMuster.cs, CrewWorld), with every gate off: anyone from any power, hired free, anywhere, with no berth, standing or tab; any
/// hand's numbers set; hands put at any station; bodies off and on; a crew day or a take on demand. Only the host, or anyone in Creative.
/// Nothing here runs per tick.
/// </summary>
public sealed partial class Game
{
    /// <summary>A bench hall's size.</summary>
    public const int BenchHall = 8;

    /// <summary>A bench hall's station name begins so (the client tells the bench's hall from a station's by it: UiCrewMuster.cs).</summary>
    public const string BenchHallName = "the crew hiring bench";

    private readonly Dictionary<ushort, (uint Seed, byte Power)> _bench = new();
    private readonly HashSet<ulong> _benchSigned = new();
    private uint _benchRandom = 1;

    /// <summary>Client (or host): a crew hiring bench order (CActKind.Crew, CrewOrder.Bench).</summary>
    public void SandboxSendCrewBench(ushort body, uint uid, CrewBenchOp op, int value)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Crew).U16(body).U32(uid).U8((byte)CrewOrder.Bench).U8((byte)op).U32((uint)value);
        SandboxSendBuilt(w);
    }

    /// <summary>Server: a bench order. Null: done; else why not.</summary>
    private string? CrewBenchAct(Player p, ushort body, uint uid, byte op, int value)
    {
        if (!SandboxInfiniteParts && p.Id != LocalId)
            return "the crew hiring bench is for debugging: only the host can use it, or anyone in Creative";
        if (Constructs.Get(body) is not { } ship || ship.Wreck)
            return "no such ship";
        if (ship.Owner != p.Id && !Factions.Shares(ship.Owner, p.Id))
            return "not your ship";
        if (op > (byte)CrewBenchOp.StatOverride)
            return $"no bench order {op}";
        var bop = (CrewBenchOp)op;
        var s = Crew.ShipOf(body);
        var why = bop switch
        {
            CrewBenchOp.Hall => null,
            CrewBenchOp.Reroll => BenchReroll(body),
            CrewBenchOp.Power => BenchPower(body, value),
            CrewBenchOp.HireSlot => BenchHireSlot(ship, (int)Math.Min(uid, 255)),
            CrewBenchOp.HireRandom => BenchHireRandom(ship, Math.Clamp(value, 1, CrewWorld.MaxCrewPerBody)),
            CrewBenchOp.Fill => BenchFill(ship),
            CrewBenchOp.FireAll => BenchFireAll(s),
            CrewBenchOp.Bodies => BenchBodies(s, value != 0),
            CrewBenchOp.Day => s is { Own: true } ? BenchDay(ship, s) : "no crew of yours aboard",
            CrewBenchOp.Take => BenchTake(p, body, value),
            CrewBenchOp.StatOverride => BenchStats(value),
            _ => BenchHand(ship, s, uid, bop, value),
        };
        if (why == null)
        {
            if (s != null || (s = Crew.ShipOf(body)) != null)
                s.SeatsDirty = s.RosterDirty = true;
            CrewLog();
            Console.WriteLine($"[crew] bench: player {p.Id} on construct {body}: {bop} {uid} {value}");
        }
        if (bop is CrewBenchOp.Hall or CrewBenchOp.Reroll or CrewBenchOp.Power or CrewBenchOp.HireSlot)
            BenchHallSend(p, ship);
        return why;
    }

    private (uint Seed, byte Power) BenchOf(ushort body)
    {
        if (_bench.TryGetValue(body, out var b) && CrewPowers.KindOf(b.Power) != null)
            return b;
        byte power = 0;
        for (var f = 1; f < TabPowers && power == 0; f++)
            if (CrewPowers.KindOf((byte)f) is { CanHire: true, Name: not "Player Crew" })
                power = (byte)f;
        return _bench[body] = (CrewPeople.Mix(body * 2654435761u + 17), power);
    }

    private string? BenchReroll(ushort body)
    {
        var b = BenchOf(body);
        _bench[body] = (CrewPeople.Mix(b.Seed + 0x9E3779B9u), b.Power);
        return null;
    }

    private string? BenchPower(ushort body, int power)
    {
        if (power <= 0 || power >= TabPowers || CrewPowers.KindOf((byte)power) == null)
            return $"no power {power}";
        var b = BenchOf(body);
        _bench[body] = (b.Seed, (byte)power);
        return null;
    }

    /// <summary>The bench's hall for <paramref name="ship"/>: <see cref="BenchHall"/> people of its power, none signed yet.</summary>
    private void BenchHallOf(ushort ship, List<HallHand> into)
    {
        into.Clear();
        var (seed, power) = BenchOf(ship);
        if (CrewPowers.KindOf(power) is { } kind)
            HallMake(seed, BenchHall, kind, power, false, _benchSigned, BenchKey(ship, seed), into);
    }

    private static ulong BenchKey(ushort ship, uint seed) => ((ulong)ship << 40) | ((ulong)seed << 8);

    private void BenchHallSend(Player p, Construct ship)
    {
        var list = new List<HallHand>(BenchHall);
        BenchHallOf(ship.Id, list);
        var power = BenchOf(ship.Id).Power;
        HallSend(p, ship.Id, list.Count == 0 ? "the bench's hall is empty: reroll it" : "", $"{BenchHallName} ({TabPowerName(power)})", list);
    }

    private string? BenchHireSlot(Construct ship, int slot)
    {
        var list = new List<HallHand>(BenchHall);
        BenchHallOf(ship.Id, list);
        var at = list.FindIndex(x => x.Slot == slot);
        if (at < 0)
            return "they have signed on already";
        if (BenchSign(ship, list[at]) is { } why)
            return why;
        _benchSigned.Add(BenchKey(ship.Id, BenchOf(ship.Id).Seed) + (ulong)slot);
        if (_benchSigned.Count > 4096)
            _benchSigned.Clear();
        return null;
    }

    /// <summary>A person onto <paramref name="ship"/>'s own crew, free: no berth, standing or signing asked.</summary>
    private string? BenchSign(Construct ship, in HallHand x)
    {
        var to = Crew.ShipOf(ship.Id);
        if (to != null && !to.Own && !to.Prize)
            return "that ship has a crew that isn't yours";
        if (to is { MemberCount: >= CrewWorld.MaxCrewPerBody })
            return "the crew is full";
        if (CrewOwnRoster(ship, to) is not { } roster)
            return "that ship can't take a crew";
        var m = Crew.Add(roster, CrewJob.Spare, -1, 0, CrewWorld.MemberHealth, x.Skill, x.Name);
        if (m < 0)
            return "the crew is full";
        (Crew.Fac[m], Crew.Seed[m], Crew.Xp[m], Crew.Mood[m], Crew.Loyal[m]) = (x.Power, x.Seed, x.Xp, 200, 30);
        roster.SeatsDirty = roster.RosterDirty = true;
        return null;
    }

    private string? BenchHireRandom(Construct ship, int n)
    {
        var power = BenchOf(ship.Id).Power;
        if (CrewPowers.KindOf(power) is not { } kind)
            return "no power picked";
        var list = new List<HallHand>(n);
        HallMake(CrewPeople.Mix(_benchRandom++ * 2246822519u ^ ship.Id), n, kind, power, false, _benchSigned, ulong.MaxValue - 64, list);
        var hired = 0;
        foreach (var x in list)
        {
            if (BenchSign(ship, x) is { } why)
                return hired > 0 ? null : why;
            hired++;
        }
        return null;
    }

    /// <summary>A hand for every station aboard with nobody at or walking to it (not the couches); the next fill sends them there.</summary>
    private string? BenchFill(Construct ship)
    {
        var s = Crew.ShipOf(ship.Id) ?? CrewOwnRoster(ship, null);
        if (s is not { Own: true })
            return "that ship has a crew that isn't yours";
        var want = 0;
        for (var st = 0; st < s.StCount; st++)
            if (s.StKind[st] != CrewStationKind.Rest && s.StMember[st] < 0)
                want++;
        for (var k = 0; k < s.MemberCount; k++)
            if (Crew.State[s.Members[k]] is CrewState.Free or CrewState.Walking)
                want--; // (already on their way to one, or free to take one)
        if (want <= 0)
            return s.StCount == 0 ? "no stations aboard (seats, guns, works, magazines)" : "every station has a hand";
        return BenchHireRandom(ship, Math.Min(want, CrewWorld.MaxCrewPerBody - s.MemberCount));
    }

    private string? BenchFireAll(CrewShip? s)
    {
        if (s is not { Own: true })
            return "no crew of yours aboard";
        for (var k = s.MemberCount - 1; k >= 0; k--)
            if (IsHand(s.Members[k]))
                Crew.Release(s.Members[k], this);
        return null;
    }

    private string? BenchBodies(CrewShip? s, bool on)
    {
        if (s == null)
            return "no crew aboard";
        s.NoBodies = !on;
        if (!on)
            Crew.UnbodyShip(s, this);
        return null;
    }

    private string? BenchDay(Construct ship, CrewShip s)
    {
        CrewDay(ship, s);
        return null;
    }

    private string? BenchTake(Player p, ushort body, int amount)
    {
        if (amount <= 0)
            return "a take of nothing";
        var power = BenchOf(body).Power;
        TabTake(p.Id, power, amount, shares: true); // (Creative pays no shares: the bench's take does, to try them)
        return null;
    }

    private string? BenchStats(int value)
    {
        Crew.StatOverride = value < 0 ? -1 : Math.Clamp(value, 5, 99);
        return null;
    }

    /// <summary>One hand's order (fire, kill, heal, hurt, their numbers, a station).</summary>
    private string? BenchHand(Construct ship, CrewShip? s, uint uid, CrewBenchOp op, int value)
    {
        if (s == null || (s.Own || s.Prize) == false)
            return "no crew of yours aboard";
        var m = CrewByUid(s, uid);
        if (m < 0 || Crew.State[m] == CrewState.Dead)
            return "no such hand";
        switch (op)
        {
            case CrewBenchOp.Fire:
                Crew.Release(m, this);
                return null;
            case CrewBenchOp.Kill:
                Crew.Kill(m, this);
                return null;
            case CrewBenchOp.Heal:
                Crew.Health[m] = CrewWorld.MemberHealth;
                (Crew.Unfed[m], Crew.Dry[m]) = (0, 0);
                if (Crew.Player[m] != 0 && Players.TryGetValue((byte)(Crew.Player[m] - 1), out var body) && body.Alive)
                    body.Health = World.MaxHealth;
                return null;
            case CrewBenchOp.Hurt:
                if (Crew.Player[m] != 0 && Players.TryGetValue((byte)(Crew.Player[m] - 1), out var hurt) && hurt.Alive)
                    hurt.Health = Math.Max(1, hurt.Health - World.MaxHealth / 4); // (a body's wounds are its own: they go back to the record when it goes)
                else
                    Crew.Hurt(m, CrewWorld.MemberHealth * 0.25f, this);
                return null;
            case CrewBenchOp.Skill:
                Crew.Skill[m] = (byte)Math.Clamp(value, 0, 255);
                return null;
            case CrewBenchOp.Xp:
                Crew.Xp[m] = (ushort)Math.Clamp(value, 0, 60000);
                return null;
            case CrewBenchOp.Mood:
                Crew.Mood[m] = (byte)Math.Clamp(value, 0, 255);
                return null;
            case CrewBenchOp.Loyal:
                Crew.Loyal[m] = (byte)Math.Clamp(value, 0, 255);
                return null;
            case CrewBenchOp.Reseed:
                Crew.Seed[m] = (ushort)CrewPeople.Mix(Crew.Seed[m] * 2654435761u + _benchRandom++);
                return null;
            case CrewBenchOp.Home:
                if (value <= 0 || value >= TabPowers || CrewPowers.KindOf((byte)value) == null)
                    return $"no power {value}";
                Crew.Fac[m] = (byte)value;
                return null;
            case CrewBenchOp.Station:
                if (value == 255)
                {
                    Crew.StandDown(m, this);
                    return null;
                }
                if (value < 0 || value > (int)CrewStationKind.Comms)
                    return $"no station kind {value}";
                if (Crew.Assign(ship, s, m, (CrewStationKind)value, this) is { } why)
                    return why;
                if (s.Own && s.Group < 0 && (CrewStationKind)value == CrewStationKind.Helm)
                    SandboxHands.Notices.Add((ship.Owner, "An own crew's pilot gives the helm back unless the ship is in one of your fleet groups (the command view)"));
                return null;
        }
        return $"no bench order {op}";
    }
}
