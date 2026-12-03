using System.Numerics;

namespace CallOfSlop;

/// <summary>What a piece of a modular reactor stack does (a part file's "reactorPiece": {"kind"}).</summary>
public enum ReactorPiece : byte
{
    None,
    Core, // the burn: makes heat by its size
    Dome, // closes a hot end
    Injector, // meters fuel into the cores; its Fuel in takes a pipe
    Turbine, // heat to a shaft: turns with an Alternator, spools
    Alternator, // shaft to power, on a turbine's shaft
    Converter, // heat straight to power, half the rating for its size, follows the load at once
    Exchanger, // carries the stack's heat into the ship's heat loop
    ScramValve, // on a hurt core, dumps the burn safely: relight in 30 s, not a cold start; stops a critical core by itself
    Collar, // the Control Collar: its Force relight setting (CfgKey.Latched) runs a hurt core anyway
    Pump, // a Coolant Pump: radiators further than ConstructShipHeat.PumpReach from every exchanger count only with a working one aboard
    Tap, // a Hot Tap: its Steam out piped to a drive's chamber takes its rating of the plant's heat (no power) and saves that drive fuel
    // The run add-ons (brief D, 2026-12-03: the page's "Add-ons that change how it runs"; ConstructReactor's Step and StepDamage).
    Governor, // a dial (CfgKey.Strength, or a wire): Economy 80% output at 70% fuel to Power 110% at 130%
    Surge, // a Surge Ring: on its wire, +25% output at twice the fuel for 20 s, then 40 s held to 90% while it recovers
    Sleeve, // a Confinement Sleeve: its rating more heat in the cores, for a share of the plant's output
    CapTap, // a Capacitor Tap: the plant's spare output goes straight into the ship's Capacitor Banks, up to its rating
    StartCell, // a Start Cell: a cold start with no ship charge, once in StartCellRecharge
    HeatSink, // a Heat Sink: its rating for HeatSinkSeconds more in the heat loop's store
    Buffer, // a Core Fuel Buffer: a lit plant runs on for BufferSeconds after its fuel is cut
    Armour, // a Core Armour band: CoreArmour off every hit on its plant's cores, and its burst halved
    Sensor, // a Reactor Sensor Ring: level, heat, health and state on four data outputs (SensorPort)
    // The last two of the page's add-ons (2026-12-03):
    TakeOff, // a Shaft Take-off: on a stack with a Turbine Section, its Drive out turns drills, pumps and shaft rails on a body with no engine, up to its rating, out of what the Alternator gets
    Baffle, // a Baffle: quiet running, other craft's radar sees the ship at BaffleMark of its range while every plant aboard has one, for BaffleOutput of its plant's output
}

/// <summary>Where a stack stands in the damage rule (ConstructReactor.StepDamage). Its byte goes on the wire (protocol 564).</summary>
public enum ReactorState : byte
{
    Run, // lit or ready to light
    Scrammed, // shut down: relights when its timer runs out and its cores are mended (or it is forced)
    Critical, // lit under a quarter of its health with no valve: an alarm, then a burst
    COUNT,
}

/// <summary>A reactor stack: its pieces' sums (MW) and how it runs. Built at a rebuild from the parts alone (both peers).</summary>
public struct CStack
{
    public ushort First; // its first piece
    public Vector3 FirstAt; // its first piece's place in the rest frame: the key a rebuild keeps its level and damage state by (a part index moves when a part leaves)
    public short Head; // its plant's head stack (itself, or the first stack steam pipes join it to): only a head runs, its sums the plant's
    public byte Pieces; // pieces in it (ConstructReactor.Pieces reads them by this)
    public byte PlantPieces; // a head: pieces in its whole plant (the heat loop's store counts them)
    public float Make, Turn, Carry; // MW its cores make, its converters turn and its exchangers carry (a head: its plant's)
    public float Rated; // MW it gives at full: the plant's power less the steam's loss, capped by what it carries; 0 when it can't light (and on every stack but a head)
    public float Spool; // s to full: a turbine's spool, a converter's moment
    public bool Fed; // an injector fed with fuel
    public bool OnLoop; // an exchanger carries its heat into the ship's loop (else it sheds a tenth by itself, and runs at that)
    public byte Why; // why it can't light (ConstructReactor.Whys), 0 when it can
    public float Tapped; // a head: MW its plant's Hot Taps take to drives' chambers (out of what it could give)
    public bool TapDrawn; // a head, server: a drive drew on its taps this tick (TapBurn), so this step burns fuel for that heat too
    public float Level; // 0..1 of Rated it runs at (the server's)
    public ReactorState State; // the damage rule's (the server's; a joined client reads it from the pose)
    public float Timer; // s: a scram's relight, a critical core's alarm (the server's; whole seconds on a client)
    public float Health; // 0..1: its worst working core's (the server's, each step)
    public bool BurstDue; // a burst waits for the power step (ConstructReactor.After)
    // The run add-ons' (a head: its plant's; a rebuild's from the parts, save the server's run state, which a rebuild keeps):
    public short Governor, SurgeRing; // its first working Governor and Surge Ring (-1: none)
    public byte Sleeves, Cells, Armours; // working Confinement Sleeves, Start Cells and Core Armour bands
    public float CapTap; // MW its Capacitor Taps put into the ship's banks at most
    public float Sink; // MW of Heat Sinks (each holds HeatSinkSeconds of its rating in the loop's store)
    public float BufferCap; // s a lit plant runs on with its fuel cut (its Core Fuel Buffers)
    public float Buffer; // s of that left (the server's; -1 at a rebuild until the plant's is known)
    public float SurgeUsed; // s a Surge Ring has boosted (the server's): spent at SurgeSeconds, then it recovers
    public bool SurgeSpent, SurgeOn; // spent and recovering; boosting this step
    public bool Cold; // a scram with no valve, or a burst: its relight is a cold start, which takes charge (or a Start Cell)
    public bool NoCharge; // a cold start waits for charge: the ship's batteries hold too little and no Start Cell is ready
    public float CellWait; // s until its Start Cells are ready again (the server's)
    public short TakeOff; // its first working Shaft Take-off on a stack with a Turbine Section (-1: none)
    public float ShaftCap; // MW its Shaft Take-offs give a shaft at most
    public bool Baffled; // a working Baffle in it: its plant runs at BaffleOutput, and quiet
}

public sealed partial class Construct
{
    /// <summary>Reactor stacks a body holds at most.</summary>
    public const int MaxStacks = 8;

    public readonly CStack[] Stacks = new CStack[MaxStacks];
    public int StackCount;
    public short[]? StackOf; // each part's stack, -1 for none (null: no reactor piece on the body)
    public readonly ushort[] StackPieces = new ushort[MaxStacks * ConstructReactor.MaxPieces]; // stack k's pieces from k * MaxPieces (a rebuild's)
    public byte[]? StackSaid; // what ConstructReactor.After last said of each stack (the server's)
    public bool ReactorNews; // a stack scrammed, went critical, relit or is due to burst: ConstructReactor.After says so and sets it off
    public float Mark = 1; // the share of a radar's range it shows on at: ConstructReactor.BaffleMark while every plant aboard is baffled (a rebuild's, from the parts: both peers)
}

/// <summary>
/// Modular reactor stacks (Sean, 2026-12-02, the "Modular Ship Reactors" page; brief D): a reactor built the way an engine train is,
/// pieces welded bore to bore, each with one job. Its Core Segments make heat, its converters (a Turbine Section on an Alternator
/// Section, or a Direct Converter) turn it into power, and its Coolant Exchangers carry the waste into the ship's heat loop
/// (ConstructShipHeat.cs). It gives the least of the three sums. It needs a Reactor Injector fed with fuel (0.025 L/s for each MW
/// made) and both ends of every core closed; with no exchanger it holds at a tenth of what its cores make. A stack is a power plant on
/// the body's circuit (ConstructPlant.Step); its pieces break to "disabled" and drop out of their sum. Nothing allocates per tick.
/// </summary>
public static class ConstructReactor
{
    /// <summary>MW a Core Segment makes for each metre of length times diameter squared (the page's one figure: 1, 1.5 and 2.4 m land on 1.5, 5 and 20 MW).</summary>
    public const float CoreMwPerM3 = 1.5f;

    /// <summary>Litres of fuel a second for each MW a stack makes.</summary>
    public const float FuelPerMw = 0.025f;

    /// <summary>The share of its cores' heat a stack with no exchanger runs at (what it sheds by itself).</summary>
    public const float BareShare = 0.1f;

    /// <summary>Pieces in one stack at most (as an engine train).</summary>
    public const int MaxPieces = 16;

    /// <summary>A turbine's spool to full (s); a stack of converters only follows the load at once (this).</summary>
    public const float TurbineSpool = 8f, ConverterSpool = 0.5f;

    /// <summary>The share of a stack's spare heat a steam pipe brings to another stack's turners (the page: a twin loop loses a tenth).</summary>
    public const float SteamCarry = 0.9f;

    public static readonly string[] Whys =
    [
        "",
        "needs a Reactor Injector",
        "needs a Core Segment",
        "a core's end is open: close it with an End Dome",
        "nothing turns its heat: a Turbine Section on an Alternator Section, or a Direct Converter",
        "more than 16 pieces",
    ];

    /// <summary>At a rebuild: the body's stacks, flooded through welds between reactor pieces of one bore.</summary>
    public static void Build(Construct c)
    {
        Span<CStack> old = stackalloc CStack[Construct.MaxStacks];
        var oldN = c.StackCount;
        c.Stacks.AsSpan(0, oldN).CopyTo(old);
        c.StackCount = 0;
        var any = false;
        for (var i = 0; i < c.PartCount && !any; i++)
            any = c.Parts[i].D.ReactorKind != ReactorPiece.None;
        if (!any)
        {
            c.StackOf = null;
            c.Mark = 1;
            return;
        }
        if (c.StackOf == null || c.StackOf.Length < c.PartCount)
            c.StackOf = new short[Math.Max(c.PartCount, 16)];
        var of = c.StackOf;
        Array.Fill(of, (short)-1, 0, c.PartCount);
        Span<ushort> queue = stackalloc ushort[MaxPieces + 1];
        Span<Local> local = stackalloc Local[Construct.MaxStacks];
        for (var i = 0; i < c.PartCount; i++)
        {
            if (of[i] >= 0 || c.Parts[i].D.ReactorKind == ReactorPiece.None)
                continue;
            if (c.StackCount >= Construct.MaxStacks)
            {
                Caps.Hit("reactor stacks on one body", Construct.MaxStacks);
                break;
            }
            var id = (short)c.StackCount++;
            int n = 0, at = 0;
            var over = false;
            of[i] = id;
            queue[n++] = (ushort)i;
            while (at < n)
            {
                var k = queue[at++];
                var bore = c.Parts[k].D.ReactorBore;
                for (var e = c.FirstLink(k); e >= 0; e = c.NextLink(e))
                {
                    var o = c.OtherEnd(e);
                    var od = c.Parts[o].D;
                    if (of[o] >= 0 || od.ReactorKind == ReactorPiece.None || !ConstructWorks.BoresMeet(bore, od.ReactorBore))
                        continue;
                    if (n >= MaxPieces)
                    {
                        over = true;
                        continue;
                    }
                    of[o] = id;
                    queue[n++] = (ushort)o;
                }
            }
            c.Stacks[id] = Sum(c, id, queue[..n], over, out local[id]);
            queue[..n].CopyTo(c.StackPieces.AsSpan(id * MaxPieces, MaxPieces));
            for (var k = 0; k < oldN; k++)
                if (old[k].FirstAt == c.Stacks[id].FirstAt)
                {
                    // (the level, and where the damage rule stood: a rebuild after a hit keeps a scram's timer or a critical core's alarm)
                    c.Stacks[id].Level = old[k].Level;
                    c.Stacks[id].State = old[k].State;
                    c.Stacks[id].Timer = old[k].Timer;
                    c.Stacks[id].BurstDue = old[k].BurstDue;
                    (c.Stacks[id].Buffer, c.Stacks[id].SurgeUsed, c.Stacks[id].SurgeSpent) = (old[k].Buffer, old[k].SurgeUsed, old[k].SurgeSpent);
                    (c.Stacks[id].Cold, c.Stacks[id].NoCharge, c.Stacks[id].CellWait) = (old[k].Cold, old[k].NoCharge, old[k].CellWait);
                }
        }
        Plants(c, local[..c.StackCount]); // (after the levels: a stack steam pipes join to another's plant gives nothing of its own, its level 0)
    }

    /// <summary>What one stack holds by itself, before steam pipes join stacks into plants.</summary>
    private struct Local
    {
        public float Exchanger, Tap;
        public bool Injector, Core, Open, Over;
    }

    /// <summary>
    /// Steam pipes join stacks into one plant (the page's twin loop and cluster): a pipe from a working Core Segment's Steam out to a
    /// Turbine Section's or a Direct Converter's Steam in in another stack. A plant gives what each stack turns of its own heat, plus
    /// nine tenths of the heat its stacks can't turn themselves on the turners that have room (<see cref="SteamCarry"/>), capped by what
    /// its exchangers carry. It lights as one: an injector anywhere in it, a core, every core's ends closed, something that turns. Its
    /// first stack is its head, which holds the plant's sums and runs it; the others give nothing of their own.
    /// </summary>
    private static void Plants(Construct c, ReadOnlySpan<Local> local)
    {
        var n = c.StackCount;
        Span<short> head = stackalloc short[Construct.MaxStacks];
        for (var k = 0; k < n; k++)
            head[k] = (short)k;
        if (n > 1)
            for (var r = 0; r < c.RouteCount; r++)
            {
                ref var route = ref c.Routes[r];
                if (!SteamPipe(c, ref route))
                    continue;
                int a = Root(head, c.StackOf![route.Source]), b = Root(head, c.StackOf![route.To]);
                if (a != b)
                    head[Math.Max(a, b)] = (short)Math.Min(a, b);
            }
        for (var k = 0; k < n; k++)
            c.Stacks[k].Head = (short)Root(head, k);
        for (var h = 0; h < n; h++)
        {
            if (c.Stacks[h].Head != h)
                continue;
            float used = 0, spareHeat = 0, spareTurn = 0, make = 0, turn = 0, exchanger = 0, tap = 0, spool = ConverterSpool;
            float sleeves = 0, cells = 0, armours = 0, capTap = 0, sink = 0, bufferCap = 0, shaftCap = 0;
            short governor = -1, surge = -1, takeOff = -1;
            var baffled = false;
            int pieces = 0;
            var l = new Local();
            var fed = false;
            for (var k = 0; k < n; k++)
            {
                ref var s = ref c.Stacks[k];
                if (s.Head != h)
                    continue;
                used += MathF.Min(s.Make, s.Turn);
                spareHeat += MathF.Max(0, s.Make - s.Turn);
                spareTurn += MathF.Max(0, s.Turn - s.Make);
                make += s.Make;
                turn += s.Turn;
                exchanger += local[k].Exchanger;
                tap += local[k].Tap;
                pieces += s.Pieces;
                fed |= s.Fed;
                spool = MathF.Max(spool, s.Spool);
                l.Injector |= local[k].Injector;
                l.Core |= local[k].Core;
                l.Open |= local[k].Open;
                l.Over |= local[k].Over;
                (sleeves, cells, armours) = (sleeves + s.Sleeves, cells + s.Cells, armours + s.Armours);
                (capTap, sink, bufferCap) = (capTap + s.CapTap, sink + s.Sink, bufferCap + s.BufferCap);
                governor = governor >= 0 ? governor : s.Governor;
                surge = surge >= 0 ? surge : s.SurgeRing;
                takeOff = takeOff >= 0 ? takeOff : s.TakeOff;
                shaftCap += s.ShaftCap;
                baffled |= s.Baffled;
            }
            ref var p = ref c.Stacks[h];
            p.Make = make;
            p.Turn = turn;
            p.PlantPieces = (byte)Math.Min(255, pieces);
            p.Fed = fed;
            p.Spool = spool;
            p.OnLoop = exchanger > 0;
            p.Carry = p.OnLoop ? exchanger : BareShare * make;
            p.Why = (byte)(l.Over ? 5 : !l.Injector ? 1 : !l.Core ? 2 : l.Open ? 3 : turn <= 0 ? 4 : 0);
            p.Tapped = p.Why != 0 ? 0 : MathF.Min(tap, make);
            p.Rated = p.Why != 0 ? 0 : MathF.Max(0, MathF.Min(MathF.Min(used + MathF.Min(SteamCarry * spareHeat, spareTurn), make - p.Tapped), p.Carry)); // (a Hot Tap's heat goes to its drive, not the turners)
            p.Sleeves = (byte)Math.Min(255, sleeves);
            p.Rated *= MathF.Max(0, 1 - SleeveDraw * p.Sleeves) * (baffled ? BaffleOutput : 1); // (a Confinement Sleeve's field takes its share of what the plant gives; a Baffle holds it down)
            (p.TakeOff, p.ShaftCap, p.Baffled) = (takeOff, shaftCap, baffled);
            (p.Cells, p.Armours) = ((byte)Math.Min(255, cells), (byte)Math.Min(255, armours));
            (p.CapTap, p.Sink, p.BufferCap, p.Governor, p.SurgeRing) = (capTap, sink, bufferCap, governor, surge);
            p.Buffer = p.Buffer < 0 ? p.BufferCap : MathF.Min(p.Buffer, p.BufferCap); // (a new plant's buffers come full)
        }
        for (var k = 0; k < n; k++)
            if (c.Stacks[k].Head != k)
            {
                ref var s = ref c.Stacks[k];
                (s.Rated, s.OnLoop, s.Level, s.TakeOff, s.ShaftCap) = (0, false, 0, -1, 0);
            }
        // Quiet running: the body shows small on radar while every plant that can light is baffled (and it has one).
        var plants = 0;
        var quiet = true;
        for (var k = 0; k < n; k++)
            if (c.Stacks[k].Head == k && c.Stacks[k].Why == 0)
            {
                plants++;
                quiet &= c.Stacks[k].Baffled;
            }
        c.Mark = plants > 0 && quiet ? BaffleMark : 1;
    }

    private static int Root(Span<short> head, int k)
    {
        while (head[k] != k)
            k = head[k];
        return k;
    }

    /// <summary>Is a link a steam pipe between two stacks' pieces: intact, from a working Core Segment to a Steam in?</summary>
    private static bool SteamPipe(Construct c, ref CRoute r)
    {
        if (r.Type != RouteType.Pipe || !r.FedEnd || r.Source >= c.PartCount || r.To >= c.PartCount || c.StackOf is not { } of)
            return false;
        if (of[r.Source] < 0 || of[r.To] < 0 || of[r.Source] == of[r.To] || !c.Parts[r.Source].Working || c.Parts[r.Source].D.ReactorKind != ReactorPiece.Core)
            return false;
        return ConstructRoutes.PortOf(c.DefOf(r.To), RouteType.Pipe, r.ToPort) is { Fluid: "steam", In: true };
    }

    private static CStack Sum(Construct c, short id, ReadOnlySpan<ushort> pieces, bool over, out Local l)
    {
        var s = new CStack { First = pieces[0], FirstAt = c.Parts[pieces[0]].Pos, Head = id, Pieces = (byte)pieces.Length, Governor = -1, SurgeRing = -1, Buffer = -1, TakeOff = -1 };
        float turbine = 0, alternator = 0, converter = 0, exchanger = 0, tap = 0, sleeve = 0, takeOff = 0;
        var takeOffPart = -1;
        int injectors = 0, cores = 0, turners = 0;
        var open = false;
        foreach (var i in pieces)
        {
            ref var p = ref c.Parts[i];
            var d = p.D;
            if (d.ReactorKind == ReactorPiece.Core)
            {
                cores++;
                // Both ends closed: a core is welded to two pieces of its stack (a dome, an injector, another core, a converter).
                var ends = 0;
                for (var e = c.FirstLink(i); e >= 0; e = c.NextLink(e))
                    if (c.StackOf![c.OtherEnd(e)] == id)
                        ends++;
                open |= ends < 2;
            }
            if (!p.Working)
                continue;
            switch (d.ReactorKind)
            {
                case ReactorPiece.Core: s.Make += d.ReactorRating; break;
                case ReactorPiece.Injector:
                    injectors++;
                    s.Fed |= c.ReachesFuel(i);
                    break;
                case ReactorPiece.Turbine: turbine += d.ReactorRating; turners++; break;
                case ReactorPiece.Alternator: alternator += d.ReactorRating; break;
                case ReactorPiece.Converter: converter += d.ReactorRating; turners++; break;
                case ReactorPiece.Exchanger: exchanger += d.ReactorRating; break;
                case ReactorPiece.Tap when TapsDrive(c, i) >= 0: tap += d.ReactorRating; break;
                case ReactorPiece.Governor when s.Governor < 0: s.Governor = (short)i; break;
                case ReactorPiece.Surge when s.SurgeRing < 0: s.SurgeRing = (short)i; break;
                case ReactorPiece.Sleeve: sleeve += d.ReactorRating; s.Sleeves++; break;
                case ReactorPiece.CapTap: s.CapTap += d.ReactorRating; break;
                case ReactorPiece.StartCell: s.Cells++; break;
                case ReactorPiece.HeatSink: s.Sink += d.ReactorRating; break;
                case ReactorPiece.Buffer: s.BufferCap += BufferSeconds; break;
                case ReactorPiece.Armour: s.Armours++; break;
                case ReactorPiece.TakeOff:
                    takeOffPart = takeOffPart < 0 ? i : takeOffPart;
                    takeOff += d.ReactorRating;
                    break;
                case ReactorPiece.Baffle: s.Baffled = true; break;
            }
        }
        if (turbine > 0 && takeOffPart >= 0)
            (s.TakeOff, s.ShaftCap) = ((short)takeOffPart, takeOff); // (the turbine's shaft: a Direct Converter turns no shaft)
        s.Make += s.Make > 0 ? sleeve : 0; // (a Confinement Sleeve drives its cores harder: more heat, with a core to drive)
        s.Turn = MathF.Min(turbine, alternator) + converter;
        s.OnLoop = exchanger > 0;
        s.Carry = s.OnLoop ? exchanger : BareShare * s.Make;
        s.Spool = turbine > 0 ? TurbineSpool : ConverterSpool;
        s.Why = (byte)(over ? 5 : injectors == 0 ? 1 : cores == 0 ? 2 : open ? 3 : turners == 0 || s.Turn <= 0 ? 4 : 0);
        s.Rated = s.Why != 0 ? 0 : MathF.Min(s.Make, MathF.Min(s.Turn, s.Carry)) * MathF.Max(0, 1 - SleeveDraw * s.Sleeves) * (s.Baffled ? BaffleOutput : 1);
        l = new Local { Exchanger = exchanger, Tap = tap, Injector = injectors > 0, Core = cores > 0, Open = open, Over = over };
        return s;
    }

    /// <summary>
    /// One power step (server, in ConstructPlant.Step): each plant follows what the circuit still wants (and its Capacitor Taps' banks),
    /// at its Governor's and Surge Ring's share, burns for it (or runs on its Core Fuel Buffers with the fuel cut), and heats the loop.
    /// </summary>
    public static void Step(Construct c, ref float need, ref float rated, float dt)
    {
        var shaftHead = ShaftHead(c);
        if (shaftHead >= 0 || c.ReactorShaftLive)
        {
            c.ReactorShaftLive = false; // (until its plant turns this step)
            c.Rpm = 0;
            c.ShaftShare = 1;
        }
        for (var k = 0; k < c.StackCount; k++)
        {
            ref var s = ref c.Stacks[k];
            if (s.Head != k)
                continue; // (a stack steam pipes join to another: its plant's head runs it)
            StepDamage(c, k, dt);
            var fuelOk = s.Fed && c.FuelLeft > 0;
            if (fuelOk)
                s.Buffer = MathF.Min(s.BufferCap, s.Buffer + dt); // (its buffers fill again while it is fed)
            var buffered = !fuelOk && s.Level > 0 && s.Buffer > 0; // (a lit plant runs on its buffers; a cold one never lights on them)
            if (buffered)
                s.Buffer = MathF.Max(0, s.Buffer - dt);
            var (gOut, gBurn) = GovernorOf(c, s.Governor);
            var (uOut, uBurn) = SurgeStep(c, ref s, dt);
            var share = gOut * uOut;
            var kw = s.Rated * 1000f * share;
            rated += kw;
            var on = kw > 0 && (fuelOk || buffered) && s.State != ReactorState.Scrammed && !s.BurstDue;
            // A Capacitor Tap: the banks' room this step, up to its rating, is asked of the plant as the circuit's need is.
            var tapKw = on && s.CapTap > 0 && c.CapCapacity > c.Cap ? MathF.Min(s.CapTap * 1000f, (c.CapCapacity - c.Cap) / dt) : 0f;
            // A Shaft Take-off: what the drills, pumps and rails on its Drive out take, up to its rating, is asked of the plant too.
            var shaftKw = on && k == shaftHead ? MathF.Min(s.ShaftCap * 1000f, ShaftKw(c)) : 0f;
            var want = on ? Math.Clamp((MathF.Max(0, need) + tapKw + shaftKw) / kw, 0, 1) : 0f;
            if (s.OnLoop)
                want = ConstructShipHeat.PlantWant(c, kw, want, dt);
            var rate = dt / s.Spool;
            s.Level = Math.Clamp(s.Level + Math.Clamp(want - s.Level, -2 * rate, rate), 0, 1);
            if (s.TapDrawn)
            {
                s.TapDrawn = false; // (the heat a drive drew through a Hot Tap is burnt for as power is: the tap saves the drive more than it costs)
                if (fuelOk && s.State != ReactorState.Scrammed && !s.BurstDue)
                    c.UseFuel(FuelPerMw * s.Tapped * dt); // (not `on`: a plant whose taps take all it makes gives no power but still heats)
            }
            if (s.Level <= 0)
                continue;
            var output = s.Level * kw;
            var fuelFor = output;
            if (k == shaftHead && on)
            {
                // The shaft first (it is the turbine's own), the Alternator the rest: a load past the rating or the plant lugs it.
                var load = ShaftKw(c);
                var got = MathF.Min(shaftKw, output);
                c.ReactorShaftLive = true;
                c.Rpm = TakeOffRpm;
                c.ShaftShare = load <= 0 ? 1 : MathF.Max(ConstructDrillDrive.MinCarry, MathF.Min(1, got / load));
                output -= got;
            }
            var toCap = Math.Clamp(output - MathF.Max(0, need - (c.ChargeCapacity - c.Charge) / dt), 0, tapKw); // (the banks before the batteries' recharge: the circuit's draw first)
            if (toCap > 0)
                c.Cap = MathF.Min(c.CapCapacity, c.Cap + toCap * dt); // (kW for a step: kJ)
            c.PlantOut += output - toCap;
            need -= output - toCap;
            if (fuelOk)
                c.UseFuel(FuelPerMw * fuelFor / 1000f / share * gBurn * uBurn * dt); // (its burn for the output it would give at 100%, at the dial's and the surge's burn)
            if (s.OnLoop)
                ConstructShipHeat.PlantMade(c, fuelFor, dt);
        }
    }

    /// <summary>The plant whose Shaft Take-off turns the body's drive line (<see cref="Construct.ShaftReactor"/>), or -1.</summary>
    public static int ShaftHead(Construct c)
    {
        if (c.ShaftReactor < 0 || c.ShaftReactor >= c.PartCount)
            return -1;
        var k = StackOfPart(c, c.ShaftReactor);
        if (k < 0)
            return -1;
        var h = c.Stacks[k].Head;
        return c.Stacks[h].TakeOff >= 0 ? h : -1;
    }

    /// <summary>kW the drive line on a Shaft Take-off asks this tick: its loads at the take-off's shaft, at its speed.</summary>
    private static float ShaftKw(Construct c) =>
        (c.ShaftLoad + c.RailLoad + c.HydLoad + c.RotorLoad + c.LegLoad) * TakeOffRpm * MathF.PI / 30f / 1000f;

    /// <summary>A Shaft Take-off's speed (rpm): a turbine's, governed; a drill or pump rated slower takes a reduction gearbox on the line.</summary>
    public const float TakeOffRpm = 3000f;

    /// <summary>A Baffle: the share of a radar's range a quiet ship shows on at, and the share of its plant's output it leaves.</summary>
    public const float BaffleMark = 0.5f, BaffleOutput = 0.7f;

    // The run add-ons' figures (brief D, 2026-12-03; first figures, as the page's). A Governor's dial runs from Economy (-100%) to Power
    // (+100%), as a Mixture Controller's; a Surge Ring as a Reheat Ring.

    /// <summary>A Governor at Economy gives this share less, at Power this share more; its burn moves by GovernorBurn either way.</summary>
    public const float GovernorEconomy = 0.2f, GovernorPower = 0.1f, GovernorBurn = 0.3f;

    /// <summary>A Surge Ring: its share more, its burn's multiple, how long it boosts, how long it takes to recover, and its share while it does.</summary>
    public const float SurgeBoost = 0.25f, SurgeBurn = 2f, SurgeSeconds = 20f, SurgeRecover = 40f, SurgeSulk = 0.9f;

    /// <summary>A Confinement Sleeve's draw: this share of what its plant gives, for each one.</summary>
    public const float SleeveDraw = 0.05f;

    /// <summary>Seconds of its rating a Heat Sink holds in the loop's store.</summary>
    public const float HeatSinkSeconds = 90f;

    /// <summary>Seconds a Core Fuel Buffer keeps a lit plant running with its fuel cut.</summary>
    public const float BufferSeconds = 15f;

    /// <summary>Flat damage a Core Armour band takes off every hit on its plant's cores (as an engine's Armour Collar).</summary>
    public const float CoreArmourEach = 15f;

    /// <summary>A cold start's charge from the ship's batteries, kJ for each MW its cores make; a Start Cell's recharge (s).</summary>
    public const float ColdStartKjPerMw = 200f, StartCellRecharge = 300f;

    /// <summary>Seconds more a cold start takes with too little charge and no ready Start Cell (it starts slowly on its own heat).</summary>
    public const float FlatStart = 120f;

    /// <summary>A Governor's (output, burn) shares: its wire's value when wired, else its dial (-1 Economy .. 1 Power); (1, 1) with none.</summary>
    public static (float Out, float Burn) GovernorOf(Construct c, int part)
    {
        if (part < 0 || part >= c.PartCount || !c.Parts[part].Working)
            return (1, 1);
        ref var g = ref c.Parts[part];
        var x = Math.Clamp(g.InCount > 0 ? g.In : ConstructConfig.Get(g, g.D, CfgKey.Strength, 0) / 100f, -1, 1);
        return (1 + (x < 0 ? GovernorEconomy : GovernorPower) * x, 1 + GovernorBurn * x);
    }

    /// <summary>
    /// A Surge Ring's step (server): while its wire is on and the plant is lit it boosts, for up to <see cref="SurgeSeconds"/>; spent, it
    /// holds the plant to <see cref="SurgeSulk"/> until it has all recovered over <see cref="SurgeRecover"/>; off, what it used comes back
    /// at that pace. Its (output, burn) shares this step.
    /// </summary>
    private static (float Out, float Burn) SurgeStep(Construct c, ref CStack s, float dt)
    {
        s.SurgeOn = false;
        if (s.SurgeRing < 0 && s.SurgeUsed <= 0)
            return (1, 1);
        var on = s.SurgeRing >= 0 && s.SurgeRing < c.PartCount && c.Parts[s.SurgeRing] is { Working: true, InCount: > 0, In: >= 0.5f } && s.Level > 0 && !s.SurgeSpent;
        if (on)
        {
            s.SurgeOn = true;
            s.SurgeUsed += dt;
            if (s.SurgeUsed >= SurgeSeconds)
                s.SurgeSpent = true;
            return (1 + SurgeBoost, SurgeBurn);
        }
        s.SurgeUsed = MathF.Max(0, s.SurgeUsed - dt * SurgeSeconds / SurgeRecover);
        if (s.SurgeUsed <= 0)
            s.SurgeSpent = false;
        return s.SurgeSpent ? (SurgeSulk, 1) : (1, 1);
    }

    /// <summary>Flat damage a plant's Core Armour bands take off a hit on part <paramref name="part"/> (0 unless it is a Core Segment in a stack with them).</summary>
    public static float CoreArmour(Construct c, int part)
    {
        if (c.StackOf == null || c.Parts[part].D.ReactorKind != ReactorPiece.Core || StackOfPart(c, part) is not (var k and >= 0) || k >= c.StackCount)
            return 0;
        return c.Stacks[c.Stacks[k].Head].Armours * CoreArmourEach;
    }

    public static readonly string[] SensorPorts = ["level", "heat", "health", "state"]; // (a Reactor Sensor Ring's data outputs, by index: add at the end)

    /// <summary>
    /// A Reactor Sensor Ring's output <paramref name="port"/> (<see cref="SensorPorts"/>), read by the logic tick (server): its plant's level
    /// (% of what it could give), the ship's heat store (%), its worst core's health (%) and its state (0 runs, 1 scrammed, 2 critical),
    /// each a whole number so a wire's value changes only as the plant does. 0 in no stack.
    /// </summary>
    public static float SensorPort(Construct c, int part, int port)
    {
        if (StackOfPart(c, part) is not (var k and >= 0) || k >= c.StackCount)
            return 0;
        ref var s = ref c.Stacks[c.Stacks[k].Head];
        return port switch
        {
            0 => MathF.Round(s.Level * 100),
            1 => MathF.Round(ConstructShipHeat.Fill(c) * 100),
            2 => MathF.Round(s.Health * 100),
            3 => (float)s.State,
            _ => 0,
        };
    }

    // The damage rule (Sean, 2026-12-02: "a combination of scramming and relighting the reactor, and if it's damaged sufficiently, it
    // can explode"; the page's three bands, first figures): a lit stack whose worst working core is under ScramBelow of its health shuts
    // itself down and relights once mended, in RelightValve with a Scram Valve or ColdStart without. A Control Collar's Force relight runs
    // it hurt; lit under CriticalBelow it goes critical, and unless the valve trips it, the Force goes off or its fuel is cut, it bursts
    // after AlarmSeconds. A core destroyed outright while lit bursts at once. A cold stack never bursts.

    /// <summary>A lit stack whose worst core is under this share of its health scrams (unless forced).</summary>
    public const float ScramBelow = 0.6f;

    /// <summary>Lit and forced under this share: critical.</summary>
    public const float CriticalBelow = 0.25f;

    /// <summary>Seconds to relight after a scram with a Scram Valve, and from cold without one.</summary>
    public const float RelightValve = 30f, ColdStart = 60f;

    /// <summary>Seconds a critical core's alarm runs before it bursts.</summary>
    public const float AlarmSeconds = 20f;

    /// <summary>A burst's strength: energy-litres of fuel (Constructs/FuelBlasts.json) for each MW of its cores' rating (S 60, M 200, L 830).</summary>
    public const float BurstLitresPerMw = 40f;

    /// <summary>The stack's pieces (a rebuild's, at most <see cref="MaxPieces"/>).</summary>
    public static ReadOnlySpan<ushort> Pieces(Construct c, int k) => c.StackPieces.AsSpan(k * MaxPieces, c.Stacks[k].Pieces);

    /// <summary>A stack's plant's worst working core's share of its health (1: none), whether a working Scram Valve is in it, and a Control Collar set to Force relight.</summary>
    public static void Read(Construct c, int k, out float health, out bool valve, out bool force)
    {
        health = 1;
        valve = force = false;
        var h = c.Stacks[k].Head;
        for (var j = 0; j < c.StackCount; j++)
        {
            if (c.Stacks[j].Head == h) // (a plant reads as one: its worst core, a valve or a Force anywhere in its stacks)
                ReadStack(c, j, ref health, ref valve, ref force);
        }
    }

    private static void ReadStack(Construct c, int k, ref float health, ref bool valve, ref bool force)
    {
        foreach (var i in Pieces(c, k))
        {
            if (i >= c.PartCount)
                continue;
            ref var p = ref c.Parts[i];
            var d = p.D;
            if (!p.Working)
                continue;
            switch (d.ReactorKind)
            {
                case ReactorPiece.Core:
                    if (d.Health > 0)
                        health = MathF.Min(health, Math.Clamp(p.Health / d.Health, 0, 1));
                    break;
                case ReactorPiece.ScramValve: valve = true; break;
                case ReactorPiece.Collar: force |= ConstructConfig.Get(p, d, CfgKey.Latched, 0) >= 0.5f; break;
            }
        }
    }

    /// <summary>Server, each power step before the stack follows the load: scram, relight, critical and the burst's due.</summary>
    private static void StepDamage(Construct c, int k, float dt)
    {
        ref var s = ref c.Stacks[k];
        if (s.BurstDue)
            return;
        Read(c, k, out var health, out var valve, out var force);
        s.Health = health;
        s.CellWait = MathF.Max(0, s.CellWait - dt);
        var lit = s.Level > 0;
        switch (s.State)
        {
            case ReactorState.Run:
                if (!lit || health >= ScramBelow)
                    break;
                if (!force)
                    Scram(c, k, valve);
                else if (health < CriticalBelow)
                {
                    if (valve)
                        Scram(c, k, true); // (the valve trips by itself)
                    else
                    {
                        s.State = ReactorState.Critical;
                        s.Timer = AlarmSeconds;
                        c.ReactorNews = true;
                    }
                }
                break;
            case ReactorState.Scrammed:
                if (health >= ScramBelow || force)
                    s.Timer = MathF.Max(0, s.Timer - dt);
                if ((s.Timer <= 0 || s.NoCharge) && Starts(c, ref s))
                {
                    s.State = ReactorState.Run; // (relit: it spools up from nothing as the load asks)
                    c.ReactorNews = true;
                }
                break;
            case ReactorState.Critical:
                if (!lit || health >= CriticalBelow)
                {
                    s.State = ReactorState.Run; // (its fuel was cut and it went out, or it was mended in time)
                    s.Timer = 0;
                    c.ReactorNews = true;
                }
                else if (valve || !force)
                    Scram(c, k, valve); // (a valve fitted, or the engineer took the Force off: shut down; without a valve, a cold start)
                else
                {
                    s.Timer -= dt;
                    if (s.Timer <= 0)
                    {
                        s.Timer = 0;
                        s.BurstDue = true;
                        c.ReactorNews = true;
                    }
                }
                break;
        }
    }

    /// <summary>The stack shuts down at once: its burn dumped (level 0), relit after <see cref="RelightValve"/> with a valve or <see cref="ColdStart"/>.</summary>
    private static void Scram(Construct c, int k, bool valve)
    {
        ref var s = ref c.Stacks[k];
        s.State = ReactorState.Scrammed;
        s.Cold = !valve;
        s.Timer = valve ? RelightValve : ColdStart;
        s.Level = 0;
        c.ReactorNews = true;
    }

    /// <summary>
    /// A relight's start: a warm one (a Scram Valve's) needs nothing; a cold one (no valve, or after a burst) takes
    /// <see cref="ColdStartKjPerMw"/> of its cores' MW from the ship's batteries (at most half of what they hold), or a ready Start Cell's
    /// charge. With neither it starts slowly on its own heat: <see cref="FlatStart"/> more, lit at its end unless charge or a ready cell
    /// comes first (a ship whose batteries went flat in a scram is never dark for good). False: not lit yet.
    /// </summary>
    private static bool Starts(Construct c, ref CStack s)
    {
        if (!s.Cold)
            return true;
        var kj = MathF.Min(ColdStartKjPerMw * s.Make, 0.5f * c.ChargeCapacity); // (a plant bigger than its batteries takes half of them)
        if (s.Cells > 0 && s.CellWait <= 0)
            s.CellWait = StartCellRecharge; // (the cell lights it, and recharges)
        else if (c.Electrical && c.ChargeCapacity > 0 && c.Charge >= kj)
            c.UseCharge(kj);
        else if (!c.Electrical || c.ChargeCapacity <= 0 || s.NoCharge && s.Timer <= 0)
        {
            // (a body with no circuit or no battery keeps no charge to ask; a flat start's time is up)
        }
        else
        {
            if (!s.NoCharge)
            {
                (s.NoCharge, s.Timer) = (true, FlatStart);
                c.ReactorNews = true;
            }
            return false;
        }
        (s.Cold, s.NoCharge, s.Timer) = (false, false, 0);
        return true;
    }

    /// <summary>Server (ConstructWorld.DamagePart): a Core Segment was destroyed. Lit, its stack bursts at once (on the next power step).</summary>
    public static void CoreBroke(Construct c, int part)
    {
        var k = StackOfPart(c, part);
        if (k < 0 || k >= c.StackCount)
            return;
        ref var s = ref c.Stacks[c.Stacks[k].Head]; // (its plant's head: a plant lights and bursts as one)
        if (s.Level <= 0 || s.State == ReactorState.Scrammed || s.BurstDue)
            return;
        s.BurstDue = true;
        c.ReactorNews = true;
    }

    /// <summary>Server, after the power step when <see cref="Construct.ReactorNews"/>: the world's events, and any burst due goes off.</summary>
    public static void After(ConstructWorld world, Construct c)
    {
        c.ReactorNews = false;
        for (var k = 0; k < c.StackCount; k++)
        {
            ref var s = ref c.Stacks[k];
            var said = (byte)((byte)s.State | (s.BurstDue ? 8 : 0) | (s.NoCharge ? 16 : 0));
            if (s.BurstDue)
            {
                Burst(world, c, k);
                continue;
            }
            if (said == Said(c, k))
                continue;
            Say(c, k, said);
            world.Events.Add(s.State switch
            {
                ReactorState.Scrammed when s.NoCharge => $"construct {c.Id}: reactor stack {k + 1} has no charge for a cold start: lights slowly in {s.Timer:0} s",
                ReactorState.Scrammed => $"construct {c.Id}: reactor stack {k + 1} scrams (relights in {s.Timer:0} s)",
                ReactorState.Critical => $"construct {c.Id}: reactor stack {k + 1} is CRITICAL (bursts in {s.Timer:0} s)",
                _ => $"construct {c.Id}: reactor stack {k + 1} may light again",
            });
        }
    }

    // What After last said of each stack, so a stack that stays where it was says nothing (the server's).
    private static byte Said(Construct c, int k) => c.StackSaid is { } a && k < a.Length ? a[k] : (byte)0;

    private static void Say(Construct c, int k, byte said)
    {
        c.StackSaid ??= new byte[Construct.MaxStacks];
        c.StackSaid[k] = said;
    }

    /// <summary>The stack bursts: a blast sized by its cores' rating at its cores' middle, every piece of it broken, and it stays scrammed from cold.</summary>
    private static void Burst(ConstructWorld world, Construct c, int k)
    {
        ref var s = ref c.Stacks[k];
        s.BurstDue = false;
        s.Level = 0;
        s.State = ReactorState.Scrammed;
        s.Timer = ColdStart;
        s.Cold = true;
        Say(c, k, (byte)ReactorState.Scrammed);
        float mw = 0;
        var at = Vector3.Zero;
        var cores = 0;
        for (var j = 0; j < c.StackCount; j++)
            if (c.Stacks[j].Head == k) // (a plant bursts as one: every stack steam pipes join to it)
                foreach (var i in Pieces(c, j))
                    if (i < c.PartCount && c.Parts[i].D.ReactorKind == ReactorPiece.Core)
                    {
                        mw += c.Parts[i].D.ReactorRating;
                        at += ConstructRender.PartCentre(c, i);
                        cores++;
                    }
        if (cores == 0)
            return;
        at /= cores;
        world.ReactorBurst(c, at, mw * BurstLitresPerMw * (s.Armours > 0 ? 0.5f : 1f)); // (Core Armour halves the blast)
        world.Events.Add($"construct {c.Id}: reactor stack {k + 1} BURSTS ({mw:0.#} MW)");
        // It breaks the stack: every piece disabled where it stands (no part leaves, so no index moves).
        Span<ushort> pieces = stackalloc ushort[MaxPieces * Construct.MaxStacks];
        var n = 0;
        for (var j = 0; j < c.StackCount; j++)
            if (c.Stacks[j].Head == k)
            {
                Pieces(c, j).CopyTo(pieces[n..]);
                n += Pieces(c, j).Length;
            }
        for (var j = 0; j < n; j++)
            if (pieces[j] < c.PartCount && !c.Parts[pieces[j]].Broken)
                world.DamagePart(c, pieces[j], c.Parts[pieces[j]].Health + 1, out _, raw: true);
    }

    /// <summary>A stack's state line: scrammed or critical with its timer, or null when it runs.</summary>
    public static string? StateLine(in CStack s, bool forced) => s.State switch
    {
        ReactorState.Scrammed when s.NoCharge => $"SCRAMMED: no charge for a cold start: lights slowly in {MathF.Ceiling(s.Timer):0} s - charge the batteries or fit a Start Cell",
        ReactorState.Scrammed when s.Timer > 0 => $"SCRAMMED: relights in {MathF.Ceiling(s.Timer):0} s once its cores are over {ScramBelow * 100:0}%{(forced ? " (forced)" : "")}",
        ReactorState.Scrammed => $"SCRAMMED: mend its cores over {ScramBelow * 100:0}% to relight, or force it at a Control Collar",
        ReactorState.Critical => $"CRITICAL: bursts in {MathF.Ceiling(s.Timer):0} s - cut its fuel, take the Force off or fit a Scram Valve",
        _ => null,
    };

    /// <summary>The stacks' states and timers in whole seconds, as the pose sends them (ConstructNet.StateDue: a still body sends a pose when it moves).</summary>
    public static int StatesKey(Construct c)
    {
        var h = 0;
        for (var k = 0; k < c.StackCount; k++)
            h = h * 31 + (int)c.Stacks[k].State * 257 + (int)MathF.Ceiling(c.Stacks[k].Timer) + (c.Stacks[k].NoCharge ? 100_003 : 0);
        return h;
    }

    /// <summary>The stack a part is in, or -1.</summary>
    public static int StackOfPart(Construct c, int part) => c.StackOf is { } of && part < c.PartCount && part < of.Length ? of[part] : -1;

    /// <summary>
    /// A reactor piece's look line: its stack's three sums and what it gives, or why it can't light; with <paramref name="use"/> (the
    /// player near it), the use key that opens its stack in the Reactor Designer (Program.SandboxReactorDesigner.cs).
    /// </summary>
    public static string Look(Construct c, int part, string? use = null)
    {
        var open = use != null ? SandboxKeys.Do(use, "open in the Reactor Designer") : null;
        var d = c.DefOf(part);
        var k = StackOfPart(c, part);
        if (k < 0)
            return SandboxKeys.Line(d.Name, "not in a stack");
        ref var s = ref c.Stacks[c.Stacks[k].Head];
        var state = c.Parts[part].Broken ? "disabled" : null;
        if (s.Why != 0)
            return SandboxKeys.Line(d.Name, SandboxKeys.Join(state, Whys[s.Why]), null, open);
        var sums = $"{(PlantOf(c, k) is var plant and > 1 ? $"{plant} stacks on steam pipes: " : "")}makes {s.Make:0.##}, turns {s.Turn:0.##}, {(s.OnLoop ? "carries" : "no exchanger: holds at")} {s.Carry:0.##} MW{(s.Tapped > 0 ? $", taps {s.Tapped:0.##} MW to a drive" : "")}"
            + (s.TakeOff >= 0 ? $", a shaft of up to {s.ShaftCap:0.##} MW{(c.ShaftReactor >= 0 && ShaftHead(c) == c.Stacks[k].Head ? "" : " (nothing on it, or the ship has an engine)")}" : d.ReactorKind == ReactorPiece.TakeOff ? ", no shaft: it needs a Turbine Section" : "")
            + (s.Baffled ? ", baffled (quiet)" : "");
        Read(c, k, out var health, out _, out var forced);
        var run = StateLine(s, forced) ?? (!s.Fed ? "no fuel reaches its injector" : $"gives up to {s.Rated:0.##} MW, {c.PlantShow * 100:0}% of the ship's plants");
        if (health < 1)
            run = $"cores {health * 100:0}% - {run}";
        return SandboxKeys.Line(d.Name, SandboxKeys.Join(state, sums), run, open);
    }

    /// <summary>The share of a drive's burn a lit Hot Tap saves it above half load (the page's layout F: 30% less fuel).</summary>
    public const float TapSaving = 0.3f, TapFrom = 0.5f;

    /// <summary>The working drive chamber (a works "core" piece: a Drive Core or a Reaction Chamber) a Hot Tap's intact steam pipe reaches, or -1. At a rebuild.</summary>
    public static int TapsDrive(Construct c, int tap)
    {
        for (var r = 0; r < c.RouteCount; r++)
        {
            ref var route = ref c.Routes[r];
            if (route.Type != RouteType.Pipe || !route.FedEnd || route.Source != tap || route.To >= c.PartCount)
                continue;
            ref var p = ref c.Parts[route.To];
            if (p.Working && p.D.WorksKind == WorksKind.Core && ConstructRoutes.PortOf(p.D, RouteType.Pipe, route.ToPort) is { Fluid: "steam", In: true })
                return route.To;
        }
        return -1;
    }

    /// <summary>A working Hot Tap piped into a working chamber of works assembly <paramref name="asm"/> (-1: none). At a rebuild (ConstructWorks).</summary>
    public static int TapInto(Construct c, short asm)
    {
        if (asm < 0 || c.StackOf == null && !AnyTap(c))
            return -1; // (the works are built before the stacks at a rebuild: ask the parts)
        for (var r = 0; r < c.RouteCount; r++)
        {
            ref var route = ref c.Routes[r];
            if (route.Type != RouteType.Pipe || !route.FedEnd || route.Source >= c.PartCount || route.To >= c.PartCount
                || c.Parts[route.Source].D.ReactorKind != ReactorPiece.Tap || !c.Parts[route.Source].Working || TapsDrive(c, route.Source) != route.To)
                continue;
            for (var k = 0; k < c.WorksPieceCount; k++)
                if (c.WorksPieces[k] == route.To && c.WorksPieceAsm[k] == asm)
                    return route.Source;
        }
        return -1;
    }

    private static bool AnyTap(Construct c)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.ReactorKind == ReactorPiece.Tap)
                return true;
        return false;
    }

    /// <summary>
    /// Server, per tick: a drive's burn share for its Hot Tap (1 with none). A tap whose plant is fed and not shut down feeds the chamber its
    /// core heat, so above half load the drive burns <see cref="TapSaving"/> less, and the plant burns for the tapped heat as for power.
    /// </summary>
    public static float TapBurn(Construct c, int tap, float level)
    {
        if (tap < 0 || level <= TapFrom || tap >= c.PartCount || !c.Parts[tap].Working || StackOfPart(c, tap) is not (var k and >= 0))
            return 1;
        ref var s = ref c.Stacks[c.Stacks[k].Head];
        if (s.Tapped <= 0 || !s.Fed || c.FuelLeft <= 0 || s.BurstDue || s.State is not (ReactorState.Run or ReactorState.Critical))
            return 1; // (a plant ready to light feeds its taps whether or not the circuit asks it for power)
        s.TapDrawn = true; // (the plant's next step burns for the heat)
        return 1 - TapSaving;
    }

    /// <summary>Stacks in the plant stack <paramref name="k"/> is in.</summary>
    public static int PlantOf(Construct c, int k)
    {
        var n = 0;
        for (var i = 0; i < c.StackCount; i++)
            n += c.Stacks[i].Head == c.Stacks[k].Head ? 1 : 0;
        return n;
    }

    /// <summary>What a piece's look line reads, for its cache key.</summary>
    public static long LookKey(Construct c, int part) =>
        StackOfPart(c, part) is var k and >= 0 && c.Stacks[k].Head is var h ? (long)(c.Stacks[h].Rated * 10) * 31 + c.Stacks[h].Why * 7 + (c.Stacks[h].Fed ? 1 : 0) + (long)(c.PlantShow * 100) * 1009
            + ((long)c.Stacks[h].State * 1000 + (long)MathF.Ceiling(c.Stacks[h].Timer) + (c.Stacks[h].NoCharge ? 500 : 0)) * 1_000_003 + (long)(HealthOf(c, k) * 100) * 7_919 + PlantOf(c, k) * 100_003L : 0;

    private static float HealthOf(Construct c, int k)
    {
        Read(c, k, out var health, out _, out var forced);
        return health + (forced ? 2 : 0);
    }
}
