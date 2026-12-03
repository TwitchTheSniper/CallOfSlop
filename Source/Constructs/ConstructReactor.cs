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
    Pump, // a Coolant Pump: radiators further than ConstructShipHeat.PumpReach from every exchanger count only with a working one aboard
}

/// <summary>A reactor stack: its pieces' sums (MW) and how it runs. Built at a rebuild from the parts alone (both peers).</summary>
public struct CStack
{
    public ushort First; // its first piece (the key a rebuild keeps its level by)
    public short Head; // its plant's head stack (itself, or the first stack steam pipes join it to): only a head runs, its sums the plant's
    public byte Pieces; // pieces in it (a head: in its whole plant)
    public float Make, Turn, Carry; // MW its cores make, its converters turn and its exchangers carry (a head: its plant's)
    public float Rated; // MW it gives at full: the plant's power less the steam's loss, capped by what it carries; 0 when it can't light (and on every stack but a head)
    public float Spool; // s to full: a turbine's spool, a converter's moment
    public bool Fed; // an injector fed with fuel
    public bool OnLoop; // an exchanger carries its heat into the ship's loop (else it sheds a tenth by itself, and runs at that)
    public byte Why; // why it can't light (ConstructReactor.Whys), 0 when it can
    public float Level; // 0..1 of Rated it runs at (the server's)
}

public sealed partial class Construct
{
    /// <summary>Reactor stacks a body holds at most.</summary>
    public const int MaxStacks = 8;

    public readonly CStack[] Stacks = new CStack[MaxStacks];
    public int StackCount;
    public short[]? StackOf; // each part's stack, -1 for none (null: no reactor piece on the body)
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
        }
        Plants(c, local[..c.StackCount]);
        for (var id = 0; id < c.StackCount; id++)
            for (var k = 0; k < oldN; k++)
                if (c.Stacks[id].Head == id && old[k].First == c.Stacks[id].First)
                    c.Stacks[id].Level = old[k].Level;
    }

    /// <summary>What one stack holds by itself, before steam pipes join stacks into plants.</summary>
    private struct Local
    {
        public float Exchanger;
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
            float used = 0, spareHeat = 0, spareTurn = 0, make = 0, turn = 0, exchanger = 0, spool = ConverterSpool;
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
                pieces += s.Pieces;
                fed |= s.Fed;
                spool = MathF.Max(spool, s.Spool);
                l.Injector |= local[k].Injector;
                l.Core |= local[k].Core;
                l.Open |= local[k].Open;
                l.Over |= local[k].Over;
            }
            ref var p = ref c.Stacks[h];
            p.Make = make;
            p.Turn = turn;
            p.Pieces = (byte)Math.Min(255, pieces);
            p.Fed = fed;
            p.Spool = spool;
            p.OnLoop = exchanger > 0;
            p.Carry = p.OnLoop ? exchanger : BareShare * make;
            p.Why = (byte)(l.Over ? 5 : !l.Injector ? 1 : !l.Core ? 2 : l.Open ? 3 : turn <= 0 ? 4 : 0);
            p.Rated = p.Why != 0 ? 0 : MathF.Min(used + MathF.Min(SteamCarry * spareHeat, spareTurn), p.Carry);
        }
        for (var k = 0; k < n; k++)
            if (c.Stacks[k].Head != k)
            {
                ref var s = ref c.Stacks[k];
                (s.Rated, s.OnLoop, s.Level) = (0, false, 0);
            }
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
        var s = new CStack { First = pieces[0], Head = id, Pieces = (byte)pieces.Length };
        float turbine = 0, alternator = 0, converter = 0, exchanger = 0;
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
            }
        }
        s.Turn = MathF.Min(turbine, alternator) + converter;
        s.OnLoop = exchanger > 0;
        s.Carry = s.OnLoop ? exchanger : BareShare * s.Make;
        s.Spool = turbine > 0 ? TurbineSpool : ConverterSpool;
        s.Why = (byte)(over ? 5 : injectors == 0 ? 1 : cores == 0 ? 2 : open ? 3 : turners == 0 || s.Turn <= 0 ? 4 : 0);
        s.Rated = s.Why != 0 ? 0 : MathF.Min(s.Make, MathF.Min(s.Turn, s.Carry));
        l = new Local { Exchanger = exchanger, Injector = injectors > 0, Core = cores > 0, Open = open, Over = over };
        return s;
    }

    /// <summary>One power step (server, in ConstructPlant.Step): each stack follows what the circuit still wants, burns for it, and heats the loop.</summary>
    public static void Step(Construct c, ref float need, ref float rated, float dt)
    {
        for (var k = 0; k < c.StackCount; k++)
        {
            ref var s = ref c.Stacks[k];
            if (s.Head != k)
                continue; // (a stack steam pipes join to another: its plant's head runs it)
            var kw = s.Rated * 1000f;
            rated += kw;
            var on = kw > 0 && s.Fed && c.FuelLeft > 0;
            var want = on ? Math.Clamp(need / kw, 0, 1) : 0f;
            if (s.OnLoop)
                want = ConstructShipHeat.PlantWant(c, kw, want, dt);
            var rate = dt / s.Spool;
            s.Level = Math.Clamp(s.Level + Math.Clamp(want - s.Level, -2 * rate, rate), 0, 1);
            if (s.Level <= 0)
                continue;
            var output = s.Level * kw;
            c.PlantOut += output;
            need -= output;
            c.UseFuel(FuelPerMw * output / 1000f * dt);
            if (s.OnLoop)
                ConstructShipHeat.PlantMade(c, output, dt);
        }
    }

    /// <summary>The stack a part is in, or -1.</summary>
    public static int StackOfPart(Construct c, int part) => c.StackOf is { } of && part < c.PartCount && part < of.Length ? of[part] : -1;

    /// <summary>A reactor piece's look line: its stack's three sums and what it gives, or why it can't light.</summary>
    public static string Look(Construct c, int part)
    {
        var d = c.DefOf(part);
        var k = StackOfPart(c, part);
        if (k < 0)
            return SandboxKeys.Line(d.Name, "not in a stack");
        ref var s = ref c.Stacks[c.Stacks[k].Head];
        var state = c.Parts[part].Broken ? "disabled" : null;
        if (s.Why != 0)
            return SandboxKeys.Line(d.Name, SandboxKeys.Join(state, Whys[s.Why]));
        var sums = $"{(PlantOf(c, k) is var plant and > 1 ? $"{plant} stacks on steam pipes: " : "")}makes {s.Make:0.##}, turns {s.Turn:0.##}, {(s.OnLoop ? "carries" : "no exchanger: holds at")} {s.Carry:0.##} MW";
        var run = !s.Fed ? "no fuel reaches its injector" : $"gives up to {s.Rated:0.##} MW, {c.PlantShow * 100:0}% of the ship's plants";
        return SandboxKeys.Line(d.Name, SandboxKeys.Join(state, sums), run);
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
        StackOfPart(c, part) is var k and >= 0 && c.Stacks[k].Head is var h ? (long)(c.Stacks[h].Rated * 10) * 31 + c.Stacks[h].Why * 7 + (c.Stacks[h].Fed ? 1 : 0) + (long)(c.PlantShow * 100) * 1009 + PlantOf(c, k) * 100_003L : 0;
}
