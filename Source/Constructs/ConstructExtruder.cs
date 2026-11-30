using System.Numerics;
using System.Text;

namespace CallOfSlop;

/// <summary>Why an Extruder isn't running (a store's <see cref="CStore.Refused"/> byte: on the wire, so a client's look line says the same). Keep these under the material count's limit.</summary>
public enum ExtrudeStall : byte
{
    None,
    NoPower,
    NoMaterial,
    BadMaterial, // what it holds can't be extruded
    Mixed, // it holds another material than the piece on its die
    BadShape, // its Custom section can't be made
    AtCap, // the piece is as long as it can be
    Blocked, // the ground, a wall or something fixed is in the path
    TooHeavy, // something loose it can't push is in the path
    ChuteWaits, // the piece is done and waits for the chute to a press
    ConveyorSmall, // the piece is wider or taller than its conveyor is set to (ConstructConveyor.cs)
    ConveyorFull, // its conveyor has no room at its start: the pieces on it are backed up
    ConveyorCut, // its conveyor is cut: mend it
    NoOrders, // its queue of work orders is empty (WorkOrders.cs): it waits for the next
    OrderMaterial, // its bin holds another material than its head order asks for
    OffcutFull, // a Laser Cutter: its offcut bin is full, or holds another material (ConstructLaserCutter.cs)
    OrderTooLong, // its head order is longer than the machine makes now (a Run-out Table gone): add tables, or Cancel it (ConstructExtruderGrowth.cs)
}

/// <summary>
/// The Extruder and the Grow Former (docs/sandbox/CONSTRUCTS.md, "Extrusion", "The Grow Former"). An Extruder is a bin with
/// a die: while it runs, the piece on its die grows out of the die's face at the part's speed, using material by volume. The
/// piece is a part of the machine's own construct, linked to its die socket, so it rides with the machine, counts in its mass
/// and is solid, and everything about it is found from that link (nothing to keep in step when parts are renumbered, split or
/// sent). A step of growth (<see cref="Extrusion.StepCm"/>) swaps the part's def for the longer one and refreshes only the
/// body's shape (<see cref="Construct.RefreshShape"/>), a small delta on the wire. A rising signal into the machine's Cut
/// input, or an Extruder's Cut every length, parts the piece off at the die: it becomes a body of its own, and the next one
/// starts from the settings as they stand. A Wheel Former is the same machine with a hub for a die: its piece is a wheel,
/// which takes Width or Depth by its run mode. Server, at 10 Hz, looking only at constructs that have one; a shape once
/// made is kept, so a line in steady work allocates only the bodies it cuts off.
/// </summary>
public static partial class ConstructExtruder
{
    public const int Every = 6; // ticks between steps (10 Hz)
    private const int StepMm = Extrusion.StepCm * 10;
    private const int PushTries = 15; // steps of pushing something that doesn't move before it says so
    private const int Milli = 1000; // a store's JobAmount counts thousandths of a unit of material owed here
    public const byte CutPending = 2; // a machine's State: a rising signal into Cut waits for its next step (ConstructLogic)
    public const int CutPort = 1, ModePort = 2; // their places in DataIn (Run first)
    public const string CutName = "Cut", ModeName = "Mode";
    public const int OrderFill = 2000; // units: what a chute tops an Extruder on orders up to (its own settings: its whole bin)

    /// <summary>
    /// How much of <paramref name="material"/> a chute may bring an Extruder now. One on orders (a queue, even an empty one) takes only
    /// its head order's material, up to <see cref="OrderFill"/> (or eight steps of the order's section, a big die's; a Wheel, Fan or
    /// Airframe Former's order its whole bin) and nothing while no order waits; one on its own settings takes what its bin holds. The Zero Day works' idle line Extruders filled their 32,000-unit
    /// bins from the steel bin they share with both Assemblers, so the yard Assembler never had steel for its Keel (Sean, 2026-11-22).
    /// </summary>
    public static int ChuteRoom(ConstructWorld world, Construct c, int part, CStore st, byte material)
    {
        if (c.Parts[part].Orders is not { Bill: false } q)
            return int.MaxValue;
        if (q.Count == 0)
            return 0;
        var want = q.Head.Key.Material;
        if (want != 0 && want != material)
            return 0;
        if (q.Head.Key.Shape is ExShape.Wheel or ExShape.Fan or ExShape.Wing)
            return int.MaxValue; // (a former pays a whole growth step at once, which a big wheel's or fan's can pass any cap: its whole bin)
        if (OtherMaterialQueued(q, want) || ChutedFromSeveral(world, c, part))
            return RunNeed(c, part, q, want) - st.Amount; // (another material comes next, or may: only what this one's run takes, so little is left to hand back)
        var steps = ExtrusionTable.Current.Find(material) is { } row ? Extrusion.AreaM2(q.Head.Key) * Extrusion.StepCm / 100f * row.UnitsPerM3 * 8 : 0;
        return (int)Math.Max(OrderFill, MathF.Min(ConstructStorage.MaxBulk, steps)) - st.Amount;
    }

    /// <summary>
    /// Do chutes from bins holding two materials (or one still empty) feed this Extruder? Then it takes only a run's need even with one material queued: Works II's
    /// electronics Extruder (copper, laminate and bronze bins) filled its 600-unit chamber with bronze for one 15 x 15 x 5 cm order, the
    /// bronze bin filled again behind it, so nothing could be handed back and its laminate orders waited the whole run (2026-11-29).
    /// Allocates nothing.
    /// </summary>
    private static bool ChutedFromSeveral(ConstructWorld world, Construct c, int part)
    {
        byte first = 0;
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type != RouteType.Chute || r.To != part || r.Source >= c.PartCount || r.Source == part || c.DefOf(r.Source) is not { IsBin: true, Role: PartRole.Storage }
                || world.StoreOf(c, r.Source) is not { } src)
                continue;
            if (src.Amount <= 0)
                return true; // (an empty bin may fill with another material: Works II's lane Extruders, chuted from a steel bin and a laminate bin still empty, filled to OrderFill with steel and could hand none of it back to their 600-unit bin when a laminate Button came, 2026-11-29)
            if (first != 0 && src.Material != first)
                return true; // (bins of two materials: two bins of one, a line's steel, still fill it to OrderFill)
            first = src.Material;
        }
        return false;
    }

    /// <summary>Does a piece order in another material than <paramref name="want"/> wait in the queue?</summary>
    private static bool OtherMaterialQueued(OrderList q, byte want)
    {
        for (var k = 1; k < q.Count; k++)
            if (q.Items[k].IsPiece && q.Items[k].Key.Material != want)
                return true;
        return false;
    }

    /// <summary>
    /// The units the head's run of orders in <paramref name="want"/> still takes: each piece's section by its length, less what the piece on
    /// the die already holds, and one over for the steps' rounding.
    /// </summary>
    private static int RunNeed(Construct c, int part, OrderList q, byte want)
    {
        if (ExtrusionTable.Current.Find(want) is not { } row)
            return 0;
        var need = 1f;
        for (var k = 0; k < q.Count && q.Items[k].IsPiece && q.Items[k].Key.Material == want; k++)
            need += q.Items[k].Left * Extrusion.AreaM2(q.Items[k].Key) * q.Items[k].Key.L / 100f * row.UnitsPerM3;
        var sock = c.Parts[part].D.ExtDieSocket;
        for (var e = c.FirstLink(part); e >= 0; e = c.NextLink(e))
        {
            ref var l = ref c.Links[e >> 1];
            if (((e & 1) == 0 ? l.SA : l.SB) == sock && c.OtherEnd(e) is var on && on < c.PartCount && c.DefOf(on) is { IsExtrusion: true } pd
                && pd.ExKey.Material == want)
                need -= Extrusion.AreaM2(pd.ExKey) * pd.ExKey.L / 100f * row.UnitsPerM3; // (the piece growing on the die, paid for so far)
        }
        return (int)MathF.Ceiling(MathF.Max(0, need));
    }

    private const int PurgeUnits = 10; // what an Extruder may purge from its chamber when it changes material and no bin takes it (its last steps' rounding)

    /// <summary>
    /// An Extruder on orders whose head order is in another material than it holds puts what it holds back into a bin its chutes come from
    /// that holds the same (never an empty one: that may be another material's bin, which would then be blocked), so a chute brings the
    /// order's material next (<see cref="ChuteRoom"/>): one Extruder fed copper and laminate by two chutes makes both in turn (Zero Day Works
    /// II's electronics Extruders, 2026-11-28). Its chutes bring only a run's need while another material waits (<see cref="RunNeed"/>), so
    /// what is left is a few units of the steps' rounding: purged, with a log line, when no bin has room (<see cref="PurgeUnits"/>), and only
    /// on an Extruder chuted from bins. A bin with no room passes it on up the chute that fills it (a silo: Works II's lane bins hold 600
    /// units, topped up from the steel silos, under an Extruder holding 1,300 after a run, 2026-11-29). False: it still holds the old material.
    /// </summary>
    private static bool HandBack(ConstructWorld world, Construct c, int part, CStore st)
    {
        var chuted = false;
        for (var k = 0; k < c.RouteCount && st.Amount > 0; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type != RouteType.Chute || r.To != part || r.Source >= c.PartCount || r.Source == part || c.DefOf(r.Source) is not { IsBin: true, Role: PartRole.Storage }
                || world.StoreOf(c, r.Source) is not { } src)
                continue;
            chuted = true;
            if (src.Amount <= 0 ? !FedWith(world, c, r.Source, st.Material) : src.Material != st.Material)
                continue;
            var put = world.Deposit(c, r.Source, st.Amount, st.Material);
            if (put > 0)
                world.Withdraw(c, part, put);
            for (var f = 0; f < c.RouteCount && st.Amount > 0; f++) // (a full bin: on up the chute that fills it, to the store it comes from)
            {
                ref var up = ref c.Routes[f];
                if (up.Type != RouteType.Chute || up.To != r.Source || up.Source >= c.PartCount || up.Source == r.Source || up.Source == part
                    || c.DefOf(up.Source).Role != PartRole.Storage || world.StoreOf(c, up.Source) is not { Amount: > 0 } feed || feed.Material != st.Material)
                    continue;
                var back = world.Deposit(c, up.Source, st.Amount, st.Material);
                if (back > 0)
                    world.Withdraw(c, part, back);
            }
        }
        if (st.Amount > 0 && (!chuted || st.Amount > PurgeUnits))
            return false;
        if (st.Amount > 0)
            Purge(world, c, part, st);
        st.JobAmount = 0;
        return true;
    }

    /// <summary>
    /// Is empty bin <paramref name="bin"/> one of <paramref name="material"/>: a chute into it comes from a store holding it? An empty bin
    /// an Extruder drew dry is its own material's bin when its feed says so (Zero Day Works II's lane Extruders, 2026-11-29, drew their
    /// steel bins dry and could never hand their steel back for a laminate order). Allocates nothing.
    /// </summary>
    private static bool FedWith(ConstructWorld world, Construct c, int bin, byte material)
    {
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type == RouteType.Chute && r.To == bin && r.Source < c.PartCount && r.Source != bin
                && world.StoreOf(c, r.Source) is { Amount: > 0 } src && src.Material == material)
                return true;
        }
        return false;
    }

    /// <summary>
    /// An Extruder whose head order wants another material than it holds, and whose chuted bins of what it holds have no room for it back
    /// (<see cref="HandBack"/>), works first a later queued piece order in the material it holds: true when one moved to the head. Zero Day
    /// Works II's lane Extruders (2026-11-29) held 2,000 steel under a laminate Button blank with their steel bin full, and stood for good.
    /// </summary>
    private static bool HeldFirst(ConstructWorld world, Construct c, int part, CStore st)
    {
        if (c.Parts[part].Orders is not { Bill: false, Count: > 1 } q)
            return false;
        var most = MaxLengthCm(c, part);
        for (var k = 1; k < q.Count; k++)
        {
            if (!q.Items[k].IsPiece || q.Items[k].Key.Material != st.Material || q.Items[k].Key.L > most)
                continue;
            var o = q.Items[k];
            Array.Copy(q.Items, 0, q.Items, 1, k);
            q.Items[0] = o;
            world.OrdersChanged(c);
            Console.WriteLine($"[extruder] body {c.Id} part {part}: takes a {RecyclingTable.Current.NameOf(st.Material)} order first: its head order's material can't go back to a full bin");
            return true;
        }
        return false;
    }

    /// <summary>Server ticks an Extruder waits, holding a material no queued order takes and no chuted bin has room for, before it dumps it (<see cref="Dumped"/>).</summary>
    private const uint DumpWait = 30 * World.TickRate;

    /// <summary>
    /// An Extruder on orders and chuted from bins that holds a material no queued order takes, when no bin it is chuted from (nor the store
    /// that fills that bin) has room for it back, dumps it after <see cref="DumpWait"/>, with a log line: else it stood for good (Zero Day
    /// Works II's lane Extruders, 2026-11-29: 800 to 2,000 steel left over a run of blanks when the chains moved orders elsewhere, under a
    /// laminate Button order, their 600-unit steel bins and the silos behind them full). True when it went.
    /// </summary>
    private static bool Dumped(ConstructWorld world, Construct c, int part, CStore st)
    {
        var now = Math.Max(1u, MoverPhysics.Clock);
        if (st.ShortAt == 0 || now - st.ShortAt > DumpWait * 2) // (a stale mark from a wait long ago starts the wait again)
        {
            st.ShortAt = now;
            return false;
        }
        if (now - st.ShortAt < DumpWait)
            return false;
        st.ShortAt = 0;
        if (!ChutedWith(world, c, part, c.Parts[part].Orders!.Head.Key.Material))
            return false; // (its head's material never comes: keep what it holds, the order's refusal says why)
        Console.WriteLine($"[extruder] body {c.Id} part {part}: dumped {st.Amount} {RecyclingTable.Current.NameOf(st.Material)} that no order takes and no chuted bin has room for, to change material");
        world.Withdraw(c, part, st.Amount);
        st.JobAmount = 0;
        return true;
    }

    /// <summary>The few units left over a run, purged from the chamber as a real press purges between materials (logged: never silent).</summary>
    private static void Purge(ConstructWorld world, Construct c, int part, CStore st)
    {
        Console.WriteLine($"[extruder] body {c.Id} part {part}: purged {st.Amount} {RecyclingTable.Current.NameOf(st.Material)} to change material (no chuted bin of it had room)");
        world.Withdraw(c, part, st.Amount);
    }

    /// <summary>
    /// Can this Extruder get <paramref name="material"/> now: its hopper holds it, or a chute into it comes from a bin that does? What a
    /// maker refusal that moves work off the Assembler asks (BakeKits.OvenServes through the oven's line and one-piece checks, retiring the
    /// Assembler phase 4 review): an Extruder takes an order in any material its table lists, so an idle empty one would "serve" a cloth or
    /// rubber sheet nothing ever brings it, and the Assembler that could build the part would refuse it for good. Allocates nothing.
    /// </summary>
    public static bool Feeds(ConstructWorld world, Construct c, int part, byte material)
    {
        if (world.StoreOf(c, part) is { Amount: > 0 } st && st.Material == material)
            return true;
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type == RouteType.Chute && r.To == part && r.Source < c.PartCount && r.Source != part && c.DefOf(r.Source) is { IsBin: true, Role: PartRole.Storage }
                && world.StoreOf(c, r.Source) is { Amount: > 0 } src && src.Material == material)
                return true;
        }
        return false;
    }

    /// <summary>
    /// A chain's or a station's ask (<c>ConstructLogisticsPlan.FindMaker</c>, <c>ConstructCrafting.SplitAsk</c>): why plain Extruder
    /// <paramref name="part"/> can't be given piece order <paramref name="o"/>, or null. It can when <see cref="Feeds"/> says so, or when
    /// nothing it holds or is chuted from has a material yet (a works whose bins have not filled: not known, so not refused). One whose own
    /// stock or chuted bins hold only other materials never gets it: its head order would wait for good, as <see cref="RunNeed"/> brings
    /// only the head's material (Works II's electronics Extruders, chuted from copper and laminate, were given steel press blanks and stood
    /// for the whole run, 2026-11-29). Only a section, round or pipe of a plain Extruder is asked, as <c>BakeKits</c>' line check does.
    /// Allocates nothing but the refusal's text.
    /// </summary>
    public static string? NoFeed(ConstructWorld world, Construct c, int part, in WorkOrder o)
    {
        var d = c.DefOf(part);
        if (!d.IsExtruder || d.IsPanelFormer || !o.IsPiece || o.Key.Shape is not (ExShape.Section or ExShape.Round or ExShape.Pipe) || o.Key.Material == 0)
            return null;
        if (Feeds(world, c, part, o.Key.Material))
            return null;
        var known = world.StoreOf(c, part) is { Amount: > PurgeUnits }; // (a few units left over a run are purged when an order in another material comes: HandBack)
        for (var k = 0; k < c.RouteCount && !known; k++)
        {
            ref var r = ref c.Routes[k];
            known = r.Type == RouteType.Chute && r.To == part && r.Source < c.PartCount && r.Source != part && c.DefOf(r.Source) is { IsBin: true, Role: PartRole.Storage }
                && world.StoreOf(c, r.Source) is { Amount: > 0 };
        }
        return known ? $"the {d.Name} gets no {RecyclingTable.Current.NameOf(o.Key.Material)}: chute a bin of it in" : null;
    }

    /// <summary>Does a chute into this Extruder on orders come from a store that holds <paramref name="material"/> (<see cref="HandBack"/>)?</summary>
    public static bool ChutedWith(ConstructWorld world, Construct c, int part, byte material)
    {
        if (c.Parts[part].Orders is not { Bill: false })
            return false;
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref var r = ref c.Routes[k];
            if (r.Type == RouteType.Chute && r.To == part && r.Source < c.PartCount && r.Source != part && c.DefOf(r.Source) is { IsBin: true, Role: PartRole.Storage }
                && world.StoreOf(c, r.Source) is { Amount: > 0 } src && src.Material == material)
                return true;
        }
        return false;
    }

    private static readonly List<Construct> _near = new(32);
    private static readonly byte AxleTurn = MakeAxleTurn(); // a wheel's axle (its x) along the machine's z

    private static byte MakeAxleTurn()
    {
        for (byte r = 0; r < Rot24.Count; r++)
            if (Rot24.ApplyDir(r, 0) == 4 && Rot24.ApplyDir(r, 2) == 2)
                return r;
        throw new InvalidOperationException("no turn takes x to z");
    }

    public static void Step(ConstructWorld world, IWorldQuery query)
    {
        if (++world.ExtrudeTicks < Every)
            return;
        world.ExtrudeTicks = 0;
        var bodies = world.Bodies;
        for (var ci = 0; ci < bodies.Count; ci++)
        {
            var c = bodies[ci];
            if (!c.HasExtruder)
                continue;
            if (c.Dirty)
                using (Perf.Measure(PerfArea.PExtRebuild)) // (the F9 window: a cut or hand-off last step left the body to rebuild)
                    c.Rebuild();
            for (var i = 0; i < c.PartCount; i++)
                if (c.Parts[i].D.IsExtruder && world.StoreOf(c, i) is { } st && Work(world, query, c, i, st))
                    break; // (a cut took a part off: the indices moved, and the rest wait for the next step)
        }
    }

    /// <summary>The part on the machine's die, or -1.</summary>
    public static int ProductOf(Construct c, int part)
    {
        var sock = c.Parts[part].D.ExtDieSocket;
        for (var k = 0; k < c.LinkCount; k++)
        {
            ref var l = ref c.Links[k];
            if (l.A == part && l.SA == sock && l.B < c.PartCount)
                return l.B;
            if (l.B == part && l.SB == sock && l.A < c.PartCount)
                return l.A;
        }
        return -1;
    }

    /// <summary>Is part <paramref name="i"/> on a machine's die (linked to its die socket)?</summary>
    public static bool OnDie(Construct c, int i)
    {
        for (var k = 0; k < c.LinkCount; k++)
        {
            ref var l = ref c.Links[k];
            if (l.A == i && l.B < c.PartCount && c.DefOf(l.B) is { IsExtruder: true } a && l.SB == a.ExtDieSocket)
                return true;
            if (l.B == i && l.A < c.PartCount && c.DefOf(l.A) is { IsExtruder: true } b && l.SA == b.ExtDieSocket)
                return true;
            if (l.A == i && l.B < c.PartCount && ConstructPress.IsBay(c.DefOf(l.B), l.SB) || l.B == i && l.A < c.PartCount && ConstructPress.IsBay(c.DefOf(l.A), l.SA))
                return true; // (a piece in a press's bay stays unfinished: ConstructPress.cs)
        }
        return false;
    }

    /// <summary>
    /// The machine's die in its own frame: its centre and size across the face. A Core's own, or the rectangle of Die Blocks beside it
    /// (MachineBlocks.cs, ConstructExtruderGrowth.cs).
    /// </summary>
    public static void Die(Construct c, int part, out Vector2 centre, out Vector2 size) => Reach(c, part, out centre, out size, out _);

    /// <summary>
    /// How far over a block die's foot its piece runs (m): it slides onto the Run-out Tables, whose top is level with the machine's foot, and
    /// clears a Foundation's top and the centimetre a piece's origin rounds to (Sean 2026-11-21: the piece comes out at the bottom).
    /// </summary>
    public const float FootLift = 0.02f;

    /// <summary>
    /// Where a block die's piece runs (its middle's height in the Core's frame, m) for a section <paramref name="tall"/> high: 2 cm over
    /// the die's foot when Run-out Tables take it (their top is the machine's foot); with none, at the Core's own die's foot, where its
    /// conveyor takes a piece, as the Core alone makes it. Held inside the die.
    /// </summary>
    public static float PieceY(Construct c, int part, float centreY, float dieY, float tall)
    {
        var d = c.Parts[part].D;
        var foot = TablesReach(c, part) > 0 ? centreY - dieY * 0.5f + FootLift : d.ExtDieAt.Y - d.ExtDie.Y * 0.5f;
        return MathF.Min(foot, centreY + dieY * 0.5f - tall) + tall * 0.5f;
    }

    /// <summary>The section the machine's settings ask for, held inside its die (centimetres, on the settings' 5 cm step).</summary>
    public static void Section(Construct c, int part, out ulong mask, out int w, out int h, out Vector2 centre)
    {
        Section(c, part, out mask, out w, out h, out centre, out _, out _);
    }

    /// <summary>The same with its shape: a Round or a Pipe takes Width for its diameter, held inside the die both ways; a Pipe's wall leaves a bore.</summary>
    public static void Section(Construct c, int part, out ulong mask, out int w, out int h, out Vector2 centre, out ExShape shape, out ushort wall)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        Die(c, part, out centre, out var size);
        var wide = MathF.Min(ConstructConfig.Get(p, d, CfgKey.Width, 0.25f), size.X);
        var tall = MathF.Min(ConstructConfig.Get(p, d, CfgKey.Height, 0.25f), size.Y);
        w = Math.Clamp((int)MathF.Floor(wide * 20 + 0.001f) * 5, Extrusion.MinSectionCm, Extrusion.MaxSectionCm);
        h = Math.Clamp((int)MathF.Floor(tall * 20 + 0.001f) * 5, Extrusion.MinSectionCm, Extrusion.MaxSectionCm);
        mask = MaskOf(p, d);
        shape = Extrusion.ShapeOf((int)ConstructConfig.Get(p, d, CfgKey.Profile, 0));
        wall = 0;
        var block = Blocks(c, part) > 0; // (a block die's piece comes out along its foot: PieceY)
        var dieY = centre.Y;
        if (shape == ExShape.Section && (int)ConstructConfig.Get(p, d, CfgKey.Profile, 0) == Extrusion.SheetProfile)
            h = SheetCm(p, d, size.Y); // (a Sheet: its Wall setting is the thickness, whole cm; Height isn't read)
        if (shape == ExShape.Section)
        {
            if (block)
                centre.Y = PieceY(c, part, dieY, size.Y, h * 0.01f);
            return;
        }
        mask = 0;
        var across = Math.Clamp((int)MathF.Floor(MathF.Min(MathF.Min(wide, size.X), size.Y) * 20 + 0.001f) * 5, Extrusion.MinSectionCm, Extrusion.MaxSectionCm);
        w = h = across;
        if (block)
            centre.Y = PieceY(c, part, dieY, size.Y, h * 0.01f);
        if (shape == ExShape.Pipe)
            wall = (ushort)Math.Clamp((int)MathF.Round(ConstructConfig.Get(p, d, CfgKey.Wall, 0.03f) * 100), 1, Math.Min(Extrusion.MaxWallCm, (across - Extrusion.MinBoreCm) / 2));
    }

    /// <summary>A Sheet's thickness in cm from a machine's Wall setting: 1 to 10, held inside a die <paramref name="dieH"/> m tall.</summary>
    public static int SheetCm(in CPart p, ConstructPartDef d, float dieH) =>
        Math.Clamp((int)MathF.Round(ConstructConfig.Get(p, d, CfgKey.Wall, 0.03f) * 100), Extrusion.MinSheetCm, Math.Max(Extrusion.MinSheetCm, Math.Min(Extrusion.SheetMaxCm, (int)MathF.Floor(dieH * 100 + 0.001f))));

    /// <summary>A round section's look on the grid (the panel and the die's preview).</summary>
    public static ulong RoundMaskOf(int profile, float across, float wall) =>
        Extrusion.RoundMask(profile == Extrusion.PipeProfile ? MathF.Max(0, 1 - 2 * wall / MathF.Max(0.1f, across)) : 0);

    /// <summary>The section a machine's Profile and cell settings give (a round one as it shows on the grid).</summary>
    public static ulong MaskOf(in CPart p, ConstructPartDef d)
    {
        var profile = (int)ConstructConfig.Get(p, d, CfgKey.Profile, 0);
        if (Extrusion.ShapeOf(profile) != ExShape.Section)
            return RoundMaskOf(profile, ConstructConfig.Get(p, d, CfgKey.Width, 0.25f), ConstructConfig.Get(p, d, CfgKey.Wall, 0.03f));
        if (profile < Extrusion.Presets.Length)
            return Extrusion.Presets[profile].Mask;
        if (profile == Extrusion.SheetProfile)
            return ulong.MaxValue;
        if (profile >= Extrusion.AirfoilProfile(0) && profile - Extrusion.AirfoilProfile(0) < ExtrusionTable.Current.Airfoils.Length)
            return ExtrusionTable.Current.Airfoils[profile - Extrusion.AirfoilProfile(0)].Mask;
        return (ulong)(ushort)ConstructConfig.Get(p, d, CfgKey.MaskA, 0) | (ulong)(ushort)ConstructConfig.Get(p, d, CfgKey.MaskB, 0) << 16
            | (ulong)(ushort)ConstructConfig.Get(p, d, CfgKey.MaskC, 0) << 32 | (ulong)(ushort)ConstructConfig.Get(p, d, CfgKey.MaskD, 0) << 48;
    }

    internal static void SetStall(ConstructWorld world, CStore st, ExtrudeStall s)
    {
        if (st.Refused == (byte)s)
            return;
        st.Refused = (byte)s;
        st.Version++;
        world.StoreDirty.Add(st.Handle);
    }

    /// <summary>A step of one machine. True when a cut took a part off the construct.</summary>
    private static bool Work(ConstructWorld world, IWorldQuery query, Construct c, int part, CStore st)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        if (d.IsLaserCutter)
        {
            ConstructLaserCutter.Work(world, c, part, st); // (a cut part, by order: ConstructLaserCutter.cs)
            return false;
        }
        if (d.IsPanelFormer)
        {
            ConstructPanelFormer.Work(world, c, part, st); // (a panel is made whole, by order: ConstructPanelFormer.cs)
            return false;
        }
        var product = ProductOf(c, part);
        if (product >= 0 && !c.Parts[product].D.IsExtrusion)
            product = -1; // (a bad link: nothing it can grow)
        var press = d.ExtPress != null && IsPress(c, part);
        var asked = (p.State & CutPending) != 0;
        p.State &= unchecked((byte)~CutPending); // (one that met no piece goes unused)
        var len = product >= 0 ? c.Parts[product].D.ExKey.L : 0;
        bool fan = d.IsFanFormer, air = d.IsAirframeFormer;
        if (d.IsGrowFormer)
            (fan, air) = GrowShape(c, part) switch { ExShape.Fan => (true, false), ExShape.Wing => (false, true), _ => (false, false) }; // (a Grow Former: the piece on its hub, its head order, or its Makes)
        var whole = fan || air; // (makes a piece to its settings)
        var depth = d.IsWheelFormer && (whole || ByDepth(p, d));
        // Work orders (WorkOrders.cs): a queue's head order replaces the settings; a piece on the die that isn't the head's is cut off as it is.
        var queue = p.Orders is { Bill: false } ql ? ql : null;
        var hasHead = WorkOrders.HeadOf(p, out var head);
        var headKey = default(ExtrusionKey);
        var keyed = hasHead && FormerPresets.KeyFor(head, out headKey); // (a piece's key, or a former's preset's: FormerPresets.cs)
        var forOrder = false;
        if (queue != null && product >= 0)
        {
            ref readonly var pk = ref c.Parts[product].D.ExKey;
            if (!keyed || !WorkOrders.ForHead(headKey, pk))
                asked = true;
            else if (whole)
            {
                forOrder = (air ? pk.L >= headKey.L : pk.H >= headKey.H); // (a prop parts off at its order's diameter, a wing at its span)
                asked |= forOrder;
            }
            else if (d.IsWheelFormer)
            {
                depth = pk.W >= head.Key.W;
                forOrder = pk.W >= head.Key.W && pk.H >= head.Key.H;
                asked |= forOrder;
            }
            else
                forOrder = pk.L >= head.Key.L;
        }
        var size = product < 0 ? 0 : air ? len : c.Parts[product].D.ExKey.H;
        p.Out = p.OutNext = product < 0 ? 0 : (d.IsWheelFormer ? depth ? size : c.Parts[product].D.ExKey.W : len) / 100f; // (its output: the length so far, a wheel's size in this mode)
        if (whole && queue == null && product >= 0 && size >= TargetCm(c, part, air))
            asked = true; // (a Fan or an Airframe Former parts a piece off when it reaches the size asked; with a queue, its order's size)
        if (product >= 0 && !p.Broken && (asked || CutDueCm(c, part, p, d) is var every and > 0 && len >= every) && ConstructRecycler.Powered(world, c, part))
        {
            if (press && Sawing(world, c, part, st, asked))
                return false; // (a billet press: its hot saw runs across before the piece comes off: ConstructExtruderPress.cs)
            if (press)
            {
                (asked, st.PressAsked) = (asked || st.PressAsked, false);
                if (forOrder && !whole && !d.IsWheelFormer)
                    RunKeys[st.Handle] = c.Parts[product].D.ExKey; // (the piece off the saw: the next of its run grows on from the same charge, RunsOn)
            }
            if (forOrder && FormerPresets.PartOf(head) is { } made)
            {
                // A former's preset (FormerPresets.cs): the catalogue part it names comes off in the piece's place, paid as the piece was.
                if (CutAs(world, c, part, product, made, out var stall))
                {
                    WorkOrders.Made(world, c, queue);
                    ProductionLines.Made(world, c, part, 1);
                    return true;
                }
                p.State |= CutPending;
                ConstructGatherer.SetBusy(world, st, false);
                SetStall(world, st, stall);
                return false;
            }
            if (ConstructConveyor.Out(c, part) is var conveyor and >= 0)
            {
                // A conveyor out of its Piece out takes the piece whole (ConstructConveyor.cs): it waits on the die, the machine blocked, until it fits and there is room.
                if (ConstructConveyor.HandOff(world, c, conveyor, product, out var stall))
                {
                    if (forOrder)
                        WorkOrders.Made(world, c, queue);
                    ProductionLines.Made(world, c, part, 1); // (its console's Made count)
                    return true;
                }
                if (asked)
                    p.State |= CutPending;
                ConstructGatherer.SetBusy(world, st, false);
                SetStall(world, st, stall);
                return false;
            }
            if (!d.IsWheelFormer && ConstructPress.ChutesToPress(world, c, part))
            {
                // A chute into a press takes the piece whole (ConstructPress.Chute): it waits on the die until a bay will have it.
                p.State |= CutPending;
                ConstructGatherer.SetBusy(world, st, false);
                SetStall(world, st, ExtrudeStall.ChuteWaits);
                return false;
            }
            if (Cut(world, c, product) != null)
            {
                if (forOrder)
                    WorkOrders.Made(world, c, queue);
                ProductionLines.Made(world, c, part, 1);
                return true;
            }
        }
        var held = RunHeld(c, part);
        ConstructGatherer.SetHeld(world, st, held);
        if (held || p.Broken)
        {
            ConstructGatherer.SetBusy(world, st, false);
            SetStall(world, st, ExtrudeStall.None);
            return false;
        }
        if (queue != null && !hasHead)
        {
            ConstructGatherer.SetBusy(world, st, false);
            SetStall(world, st, ExtrudeStall.NoOrders);
            return false;
        }
        if (press && Charging(world, c, part, st, product))
            return false; // (a billet press: ram back, the charge filled, loaded and upset before a piece grows)
        var why = whole ? GrowWhole(world, query, c, part, st, product, keyed, headKey, air) : d.IsWheelFormer ? GrowWheel(world, query, c, part, st, product, depth, hasHead, head) : Grow(world, query, c, part, st, product, len, hasHead, head);
        SetStall(world, st, why);
        ConstructGatherer.SetBusy(world, st, why == ExtrudeStall.None);
        return false;
    }

    /// <summary>An Extruder's Cut every, in cm (0: none).</summary>
    private static int CutLengthCm(in CPart p, ConstructPartDef d) => d.IsWheelFormer ? 0 : (int)MathF.Round(ConstructConfig.Get(p, d, CfgKey.CutLength, 0) * 100);

    /// <summary>Where a piece is cut by length, in cm (0: none): a queue's head order's length, else Cut every.</summary>
    private static int CutAtCm(in CPart p, ConstructPartDef d) =>
        p.Orders is { Bill: false } q ? (q.Count > 0 && !d.IsWheelFormer ? q.Head.Key.L : 0) : CutLengthCm(p, d);

    /// <summary>Where Cut every parts a piece now: past what the machine reaches (a Run-out Table shot off, or set for tables it hasn't got) it cuts at
    /// its cap; an order's length is never cut short (<see cref="ExtrudeStall.OrderTooLong"/>).</summary>
    private static int CutDueCm(Construct c, int part, in CPart p, ConstructPartDef d)
    {
        var every = CutAtCm(p, d);
        if (every <= 0 || p.Orders is { Bill: false } || d.IsWheelFormer || d.ExtGrowLength <= d.ExtMaxLength || every <= (int)MathF.Round(d.ExtMaxLength * 100))
            return every;
        return Math.Min(every, MaxLengthCm(c, part));
    }

    /// <summary>Does the Run wire hold the machine off? Its other inputs don't count.</summary>
    internal static bool RunHeld(Construct c, int part)
    {
        ref var p = ref c.Parts[part];
        return p.InCount > 0 ? p.In < 0.5f : c.RoutesInto(part, RouteType.Data, 255) > 0;
    }

    /// <summary>Is a Wheel Former building Depth (the diameter)? A wire into Mode decides, else its Run mode setting.</summary>
    public static bool ByDepth(in CPart p, ConstructPartDef d) => p.InCount2 > 0 ? p.In2 >= 0.5f : ConstructConfig.Get(p, d, CfgKey.RunMode, 0) >= 0.5f;

    /// <summary>A step's growth, or why not.</summary>
    private static ExtrudeStall Grow(ConstructWorld world, IWorldQuery query, Construct c, int part, CStore st, int product, int len, bool order, in WorkOrder head)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        if (!ConstructRecycler.Powered(world, c, part))
            return ExtrudeStall.NoPower;
        ExtrusionKey key;
        Vector3 origin; // the piece's origin in the machine's segment frame
        byte rot;
        var fresh = product < 0;
        if (fresh)
        {
            if (st.Amount <= 0)
                return ExtrudeStall.NoMaterial;
            if (order && st.Material != head.Key.Material)
                return HandBack(world, c, part, st) || HeldFirst(world, c, part, st) || Dumped(world, c, part, st) ? ExtrudeStall.NoMaterial : ExtrudeStall.OrderMaterial;
            st.ShortAt = 0; // (no wait for a material it can't hand back: Dumped's clock starts again at the next one)
            if (order && head.Key.L > MaxLengthCm(c, part))
                return ExtrudeStall.OrderTooLong; // (longer than it makes now: its Run-out Tables gone since it was queued)
            if (ExtrusionTable.Current.Find(st.Material) == null)
                return ExtrudeStall.BadMaterial;
            Section(c, part, out var mask, out var w, out var h, out var centre, out var shape, out var wall);
            if (order)
            {
                if (Blocks(c, part) > 0)
                {
                    Die(c, part, out var dc, out var ds);
                    centre.Y = PieceY(c, part, dc.Y, ds.Y, head.Key.H * 0.01f); // (on a block die the order's piece runs along the die's foot too)
                }
                (mask, w, h, shape, wall) = (head.Key.Mask, head.Key.W, head.Key.H, head.Key.Shape, head.Key.Wall); // (across, the die's centre stays the settings')
            }
            if (shape == ExShape.Section && Extrusion.Refusal(mask) != null)
                return ExtrudeStall.BadShape;
            key = new ExtrusionKey(mask, (ushort)w, (ushort)h, 0, st.Material, true, shape, wall);
            origin = ConstructWorld.Quantise(p.Pos + Rot24.Apply(p.Rot, new Vector3(centre.X, centre.Y, d.ExtDieAt.Z)));
            rot = p.Rot;
        }
        else
        {
            ref var pp = ref c.Parts[product];
            key = pp.D.ExKey;
            origin = pp.Pos;
            rot = pp.Rot;
            if (st.Amount > 0 && st.Material != key.Material)
                return ExtrudeStall.Mixed;
        }
        var limit = Math.Min(Extrusion.MaxLengthCm, (int)MathF.Round(d.ExtMaxLength * 100));
        if (d.ExtGrowLength > d.ExtMaxLength && len + 100 >= limit)
            limit = MaxLengthCm(c, part); // (its Run-out Tables: walked only near the plain cap, a step grows at most 16 cm)
        if (CutDueCm(c, part, p, d) is var every and >= Extrusion.StepCm && every < limit)
            limit = every; // (a piece stops at its length, whatever the speed)
        if (len >= limit)
            return order && head.Key.L > limit ? ExtrudeStall.OrderTooLong : ExtrudeStall.AtCap; // (a table gone under a longer order: say so, never cut it short)
        var row = ExtrusionTable.Current.Find(key.Material);
        if (row == null)
            return ExtrudeStall.BadMaterial;
        var areaM2 = Extrusion.AreaM2(key);
        st.JobTicks += (int)(d.ExtSpeed * Every / World.TickRate * 1000); // (millimetres grown and not yet a step)
        var steps = st.JobTicks / StepMm;
        if (steps == 0)
            return st.Amount > 0 ? ExtrudeStall.None : ExtrudeStall.NoMaterial;
        steps = Math.Min(steps, (limit - len) / Extrusion.StepCm);
        if (steps == 0)
            return ExtrudeStall.AtCap;
        // Material first: a step that can't be paid for waits.
        var stepCost = areaM2 * Extrusion.StepCm / 100f * row.UnitsPerM3 * Milli;
        var owed = (long)(stepCost * steps) + st.JobAmount;
        if (owed / Milli > st.Amount && steps > 1)
        {
            // What the bin can pay for now: a huge section's steps at speed can come to more than a bin holds.
            steps = Math.Max(1, (int)((st.Amount * (long)Milli - st.JobAmount) / MathF.Max(1, stepCost)));
            owed = (long)(stepCost * steps) + st.JobAmount;
        }
        var units = (int)(owed / Milli);
        if (units > st.Amount)
        {
            st.JobTicks = StepMm - 1;
            return ExtrudeStall.NoMaterial;
        }
        if (Extrusion.Def(key with { L = (ushort)(len + steps * Extrusion.StepCm) }) is not { } next)
            return ExtrudeStall.BadShape;
        if (fresh && c.PartCount >= Construct.MaxParts)
            return ExtrudeStall.Blocked;
        var path = PathClear(query, world, c, product, next, origin, rot, p.Seg, len, steps, PushOf(c, part));
        if (path == Path.Blocked)
            (LastBlockBody, LastBlockPart) = (c.Id, part); // (the window tool's note is this machine's)
        else if (LastBlockBody == c.Id && LastBlockPart == part)
            (LastBlockBody, LastBlockPart, LastBlock) = (0, -1, ""); // (its way is clear again)
        switch (path)
        {
            case Path.Blocked:
                st.JobTicks = StepMm - 1;
                return ExtrudeStall.Blocked;
            case Path.Pushing:
                st.JobTicks = StepMm - 1;
                if (st.JobMaterial < PushTries)
                {
                    st.JobMaterial++;
                    return ExtrudeStall.None;
                }
                return ExtrudeStall.TooHeavy;
        }
        st.JobMaterial = 0;
        st.JobTicks -= steps * StepMm;
        st.JobAmount = (int)(owed - units * (long)Milli);
        if (units > 0)
            world.Withdraw(c, part, units);
        if (fresh)
        {
            var i = world.AddPart(c, next, origin, rot, p.Seg);
            if (i < 0)
                return ExtrudeStall.Blocked;
            world.AddLink(c, part, d.ExtDieSocket, i, 0);
            return ExtrudeStall.None;
        }
        Resize(world, c, product, next);
        return ExtrudeStall.None;
    }

    /// <summary>
    /// A step of a Wheel Former: the first wheel at its starting size, then wider or bigger by the steps this one has earned, with
    /// the material the added volume takes. Its origin stays on the hub's plate, so a size is only a def swap.
    /// </summary>
    private static ExtrudeStall GrowWheel(ConstructWorld world, IWorldQuery query, Construct c, int part, CStore st, int product, bool depth, bool order, in WorkOrder head)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        if (!ConstructRecycler.Powered(world, c, part))
            return ExtrudeStall.NoPower;
        var fresh = product < 0;
        ExtrusionKey key, next;
        Vector3 origin;
        byte rot;
        if (fresh)
        {
            if (st.Amount <= 0)
                return ExtrudeStall.NoMaterial;
            if (order && st.Material != head.Key.Material)
                return ExtrudeStall.OrderMaterial;
            if (ExtrusionTable.Current.FindWheel(st.Material) == null)
                return ExtrudeStall.BadMaterial;
            key = default;
            Sizes(c, part, d, ExShape.Wheel, out var w0, out var wMost);
            next = new ExtrusionKey(0, (ushort)MathF.Round(w0.X * 100), (ushort)MathF.Round(w0.Y * 100), 0, st.Material, true, ExShape.Wheel);
            origin = ConstructWorld.Quantise(p.Pos + Rot24.Apply(p.Rot, HubAt(d, ExShape.Wheel, order ? head.Key.H : (int)MathF.Round(wMost.Y * 100)))); // (a Grow Former's hub rides up to clear the bed at the size it will reach)
            rot = Rot24.Compose(p.Rot, AxleTurn);
        }
        else
        {
            ref var pp = ref c.Parts[product];
            key = next = pp.D.ExKey;
            origin = pp.Pos;
            rot = pp.Rot;
            if (st.Amount > 0 && st.Material != key.Material)
                return ExtrudeStall.Mixed;
        }
        var row = ExtrusionTable.Current.FindWheel(next.Material);
        if (row == null)
            return ExtrudeStall.BadMaterial;
        var have = depth ? key.H : key.W;
        Sizes(c, part, d, ExShape.Wheel, out _, out var most);
        var limit = Math.Min(depth ? Extrusion.MaxWheelCm : Extrusion.MaxWheelWidthCm, (int)MathF.Round((depth ? most.Y : most.X) * 100));
        if (order)
            limit = Math.Min(limit, depth ? head.Key.H : head.Key.W); // (an order's size: width first, then the diameter)
        if (!fresh && have >= limit)
            return ExtrudeStall.AtCap;
        st.JobTicks += (int)(GrowSpeed(c, part, ExShape.Wheel) * Every / World.TickRate * 1000);
        var steps = st.JobTicks / StepMm;
        if (steps == 0)
            return st.Amount > 0 ? ExtrudeStall.None : ExtrudeStall.NoMaterial;
        if (!fresh)
        {
            steps = Math.Min(steps, (limit - have) / Extrusion.StepCm);
            if (steps == 0)
                return ExtrudeStall.AtCap;
            next = depth ? next with { H = (ushort)(have + steps * Extrusion.StepCm) } : next with { W = (ushort)(have + steps * Extrusion.StepCm) };
        }
        var owed = (long)((Extrusion.WheelVolume(next) - (fresh ? 0 : Extrusion.WheelVolume(key))) * row.UnitsPerM3 * Milli) + st.JobAmount;
        var units = (int)(owed / Milli);
        if (units > st.Amount)
        {
            st.JobTicks = StepMm - 1;
            return ExtrudeStall.NoMaterial;
        }
        if (Extrusion.Def(next) is not { } grown)
            return ExtrudeStall.BadShape;
        if (fresh && c.PartCount >= Construct.MaxParts)
            return ExtrudeStall.Blocked;
        switch (WheelClear(query, world, c, product, grown, origin, rot, p.Seg, PushOf(c, part)))
        {
            case Path.Blocked:
                st.JobTicks = StepMm - 1;
                return ExtrudeStall.Blocked;
            case Path.Pushing:
                st.JobTicks = StepMm - 1;
                if (st.JobMaterial < PushTries)
                {
                    st.JobMaterial++;
                    return ExtrudeStall.None;
                }
                return ExtrudeStall.TooHeavy;
        }
        st.JobMaterial = 0;
        st.JobTicks -= steps * StepMm;
        st.JobAmount = (int)(owed - units * (long)Milli);
        if (units > 0)
            world.Withdraw(c, part, units);
        if (fresh)
        {
            var i = world.AddPart(c, grown, origin, rot, p.Seg);
            if (i < 0)
                return ExtrudeStall.Blocked;
            world.AddLink(c, part, d.ExtDieSocket, i, 0);
            return ExtrudeStall.None;
        }
        Resize(world, c, product, grown);
        return ExtrudeStall.None;
    }

    /// <summary>The size a Fan or an Airframe Former's settings ask for (across, or the span), on the 5 cm step, inside the machine (a Grow Former's, as its blocks make it now).</summary>
    private static int TargetCm(Construct c, int part, bool air)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        Sizes(c, part, d, air ? ExShape.Wing : ExShape.Fan, out var first, out var size);
        var asked = (int)MathF.Round(ConstructConfig.Get(p, d, air ? CfgKey.WingSpan : CfgKey.FanDiameter, size.Y) * 20) * Extrusion.StepCm;
        return Math.Clamp(asked, (int)MathF.Round(first.Y * 100), (int)MathF.Round(size.Y * 100));
    }

    /// <summary>An Airframe Former's chord, in cm on the 5 cm step, inside the machine.</summary>
    private static int ChordCm(Construct c, int part)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        Sizes(c, part, d, ExShape.Wing, out var first, out var size);
        var asked = (int)MathF.Round(ConstructConfig.Get(p, d, CfgKey.WingChord, first.X) * 20) * Extrusion.StepCm;
        return Math.Clamp(asked, (int)MathF.Round(first.X * 100), (int)MathF.Round(size.X * 100));
    }

    /// <summary>
    /// A step of a Fan or an Airframe Former: the whole prop at its machine's first size, then bigger across with the material the added
    /// blade takes, until it reaches the size asked (<see cref="Work"/> parts it off then); a wing, the same along its span at the chord
    /// set. Its kind and blades or its chord are set when it starts.
    /// </summary>
    private static ExtrudeStall GrowWhole(ConstructWorld world, IWorldQuery query, Construct c, int part, CStore st, int product, bool order, in ExtrusionKey want, bool air)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        if (!ConstructRecycler.Powered(world, c, part))
            return ExtrudeStall.NoPower;
        var fresh = product < 0;
        ExtrusionKey key, next;
        Vector3 origin;
        byte rot;
        if (fresh)
        {
            if (st.Amount <= 0)
                return ExtrudeStall.NoMaterial;
            if (order && st.Material != want.Material)
                return ExtrudeStall.OrderMaterial;
            if ((air ? ExtrusionTable.Current.FindWing(st.Material) : ExtrusionTable.Current.FindFan(st.Material)) == null)
                return ExtrudeStall.BadMaterial;
            key = default;
            Sizes(c, part, d, air ? ExShape.Wing : ExShape.Fan, out var first, out _);
            var start = (ushort)MathF.Round(first.Y * 100);
            if (order)
                next = air ? want with { L = start, Growing = true } : want with { H = start, Growing = true }; // (its order's kind, chord or blades: Work parts it off at the order's size)
            else if (air)
                next = new ExtrusionKey(0, (ushort)ChordCm(c, part), 0, start, st.Material, true, ExShape.Wing, (ushort)ConstructConfig.Get(p, d, CfgKey.WingKind, 0));
            else
                next = new ExtrusionKey(0, 0, start, 0, st.Material, true, ExShape.Fan, Extrusion.FanWall((int)ConstructConfig.Get(p, d, CfgKey.FanKind, 0), (int)ConstructConfig.Get(p, d, CfgKey.BladeStyle, 0), (int)ConstructConfig.Get(p, d, CfgKey.FanBlades, 3)));
            origin = ConstructWorld.Quantise(p.Pos + Rot24.Apply(p.Rot, HubAt(d, air ? ExShape.Wing : ExShape.Fan, order ? want.H : TargetCm(c, part, false)))); // (a prop's hub rides up to clear the bed at its full size)
            rot = p.Rot;
        }
        else
        {
            ref var pp = ref c.Parts[product];
            key = next = pp.D.ExKey;
            origin = pp.Pos;
            rot = pp.Rot;
            if (st.Amount > 0 && st.Material != key.Material)
                return ExtrudeStall.Mixed;
        }
        var row = air ? ExtrusionTable.Current.FindWing(next.Material) : ExtrusionTable.Current.FindFan(next.Material);
        if (row == null)
            return ExtrudeStall.BadMaterial;
        var limit = Math.Min(air ? Extrusion.MaxLengthCm : Extrusion.MaxFanCm, order ? (air ? want.L : want.H) : TargetCm(c, part, air));
        st.JobTicks += (int)(GrowSpeed(c, part, air ? ExShape.Wing : ExShape.Fan) * Every / World.TickRate * 1000);
        var steps = st.JobTicks / StepMm;
        if (steps == 0)
            return st.Amount > 0 ? ExtrudeStall.None : ExtrudeStall.NoMaterial;
        if (!fresh)
        {
            steps = Math.Min(steps, (limit - (air ? key.L : key.H)) / Extrusion.StepCm);
            if (steps <= 0)
                return ExtrudeStall.AtCap;
            next = air ? next with { L = (ushort)(key.L + steps * Extrusion.StepCm) } : next with { H = (ushort)(key.H + steps * Extrusion.StepCm) };
        }
        var volume = air ? Extrusion.WingVolume(next) - (fresh ? 0 : Extrusion.WingVolume(key)) : Extrusion.FanVolume(next) - (fresh ? 0 : Extrusion.FanVolume(key));
        var owed = (long)(volume * row.UnitsPerM3 * Milli) + st.JobAmount;
        var units = (int)(owed / Milli);
        if (units > st.Amount)
        {
            st.JobTicks = StepMm - 1;
            return ExtrudeStall.NoMaterial;
        }
        if (Extrusion.Def(next) is not { } grown)
            return ExtrudeStall.BadShape;
        if (fresh && c.PartCount >= Construct.MaxParts)
            return ExtrudeStall.Blocked;
        switch (WheelClear(query, world, c, product, grown, origin, rot, p.Seg, PushOf(c, part)))
        {
            case Path.Blocked:
                st.JobTicks = StepMm - 1;
                return ExtrudeStall.Blocked;
            case Path.Pushing:
                st.JobTicks = StepMm - 1;
                if (st.JobMaterial < PushTries)
                {
                    st.JobMaterial++;
                    return ExtrudeStall.None;
                }
                return ExtrudeStall.TooHeavy;
        }
        st.JobMaterial = 0;
        st.JobTicks -= steps * StepMm;
        st.JobAmount = (int)(owed - units * (long)Milli);
        if (units > 0)
            world.Withdraw(c, part, units);
        if (fresh)
        {
            var i = world.AddPart(c, grown, origin, rot, p.Seg);
            if (i < 0)
                return ExtrudeStall.Blocked;
            world.AddLink(c, part, d.ExtDieSocket, i, 0);
            return ExtrudeStall.None;
        }
        Resize(world, c, product, grown);
        return ExtrudeStall.None;
    }

    private enum Path : byte { Clear, Blocked, Pushing }

    /// <summary>Is the room a wheel's new size takes free? As <see cref="PathClear"/>, over its whole boxes: a free body is pushed out from the hub.</summary>
    private static Path WheelClear(IWorldQuery query, ConstructWorld world, Construct c, int product, ConstructPartDef next, Vector3 origin, byte rot, byte seg, float pushForce)
    {
        c.WorldFrame(seg, out var q, out var t);
        var turn = q * Rot24.Quat(rot);
        var hub = t + Vector3.Transform(origin, q);
        var result = Path.Clear;
        for (var b = 0; b < next.SolidBoxes; b++)
        {
            var box = next.Boxes[b];
            var centre = hub + Vector3.Transform(box.Center, turn);
            var half = Vector3.Max(box.Half - new Vector3(0.01f), new Vector3(0.004f));
            var obb = new Obb(centre, half, turn);
            if (query.OverlapBox(obb, QueryFilter.Placing(query)))
            {
                LastBlock = "the map (ground or a wall)";
                return Path.Blocked;
            }
            var near = world.Near(centre, half.Length() + 0.5f, _near);
            for (var k = 0; k < near.Count; k++)
            {
                var other = near[k];
                if (other.Dirty)
                    other.Rebuild();
                if (!Hits(other, other == c ? product : -1, obb))
                    continue;
                if (other == c || other.Anchored || other.CarriedBy != 0)
                {
                    LastBlock = other == c ? "its own construct" : other.Anchored ? "an anchored construct" : "a carried construct";
                    return Path.Blocked;
                }
                var away = other.WorldCom - hub;
                Push(other, away.LengthSquared() > 1e-4f ? Vector3.Normalize(away) : Vector3.UnitY, pushForce);
                result = Path.Pushing;
            }
        }
        return result;
    }

    /// <summary>
    /// Is the room the new length takes free? The ground and fixed things stop it; a free body in the way is pushed along the
    /// path (<paramref name="pushForce"/>, newtons) and growth waits for it to go, so nothing is ever grown into.
    /// </summary>
    /// <summary>For the window tool: what the last blocked step met (no allocation: fixed strings).</summary>
    public static string LastBlock = "";

    /// <summary>For the window tool: the machine <see cref="LastBlock"/> is about (body, part); cleared when its way is clear again.</summary>
    public static ushort LastBlockBody;
    public static int LastBlockPart = -1;

    private static Path PathClear(IWorldQuery query, ConstructWorld world, Construct c, int product, ConstructPartDef next, Vector3 origin, byte rot, byte seg, int len, int steps, float pushForce)
    {
        c.WorldFrame(seg, out var q, out var t);
        var turn = q * Rot24.Quat(rot);
        var axis = Vector3.Transform(Vector3.UnitZ, turn);
        var world0 = t + Vector3.Transform(origin, q);
        var z = len / 100f;
        var depth = steps * Extrusion.StepCm / 100f;
        var result = Path.Clear;
        for (var b = 0; b < next.SolidBoxes; b++)
        {
            var box = next.Boxes[b];
            var centre = world0 + Vector3.Transform(box.Center with { Z = z + depth * 0.5f }, turn);
            var half = Vector3.Max(box.Half with { Z = depth * 0.5f } - new Vector3(0.01f), new Vector3(0.004f));
            var obb = new Obb(centre, half, turn);
            if (query.OverlapBox(obb, QueryFilter.Placing(query)))
            {
                LastBlock = "the map (ground or a wall)";
                return Path.Blocked;
            }
            var near = world.Near(centre, half.Length() + 0.5f, _near);
            for (var k = 0; k < near.Count; k++)
            {
                var other = near[k];
                if (other.Dirty)
                    other.Rebuild();
                if (!Hits(other, other == c ? product : -1, obb, own: other == c))
                    continue;
                if (other == c || other.Anchored || other.CarriedBy != 0)
                {
                    LastBlock = other == c ? "its own construct" : other.Anchored ? "an anchored construct" : "a carried construct";
                    return Path.Blocked;
                }
                Push(other, axis, pushForce);
                result = Path.Pushing;
            }
        }
        return result;
    }

    /// <summary>Is a finished piece waiting on this machine's die for a chute (a Cut asked for, or its Cut every length reached)?</summary>
    public static bool DueOff(Construct c, int part, int product, CStore? st = null)
    {
        ref var p = ref c.Parts[part];
        if (!OffTheSaw(c, part, st))
            return false; // (a billet press: not until its saw is through)
        return (p.State & CutPending) != 0 || CutDueCm(c, part, p, p.D) is var every and > 0 && c.Parts[product].D.ExKey.L >= every;
    }

    private static bool OwnBlock(ConstructPartDef d) => d.BlockRole == BlockRole.Block && d.BlockFamily < MachineBlocks.Families.Count && MachineBlocks.Families[d.BlockFamily] == "extruder";

    internal static bool Hits(Construct b, int skip, in Obb obb, bool own = false)
    {
        var reach = obb.Half.Length();
        for (var i = 0; i < b.PartCount; i++)
        {
            if (i == skip || own && (b.Parts[i].D is { ExtRunOut: > 0 } || OwnBlock(b.Parts[i].D))) // (an Extruder's own Run-out Tables and Die Blocks never block its piece; another machine's blocks, a Press's, do)
                continue;
            b.WorldFrame(b.Parts[i].Seg, out var q, out var t);
            b.PartBounds(i, out var mn, out var mx);
            if (Vector3.Distance(t + Vector3.Transform((mn + mx) * 0.5f, q), obb.Center) > reach + (mx - mn).Length() * 0.5f + 0.1f)
                continue;
            var boxes = b.SolidCount(i);
            for (var k = 0; k < boxes; k++)
            {
                b.SolidBox(i, k, out var oc, out var oh);
                if (Geometry.ObbOverlap(obb, new Obb(t + Vector3.Transform(oc, q), oh, q)))
                    return true;
            }
        }
        return false;
    }

    private static void Push(Construct b, Vector3 axis, float force)
    {
        var dv = force * (Every / (float)World.TickRate) / MathF.Max(1, b.Mass);
        var along = Vector3.Dot(b.Vel, axis);
        const float most = 0.6f; // m/s: a shove, not a launch
        if (along >= most)
            return;
        b.Vel += axis * MathF.Min(dv, most - along);
        b.Wake();
    }

    /// <summary>The piece takes a new length in place: its def, its health by how much it grew, and the body's shape without a full rebuild.</summary>
    internal static void Resize(ConstructWorld world, Construct c, int product, ConstructPartDef next)
    {
        ref var pp = ref c.Parts[product];
        var was = pp.D;
        c.PartBounds(product, out var oldMin, out var oldMax); // (where its leaves are in the collider: GrowPart)
        var taken = c.GrowBegin(product);
        pp.Def = next.Id;
        pp.Health = MathF.Max(1, pp.Health + next.Health - was.Health);
        c.Wake();
        world.ShapeChanged(c, product, oldMin, oldMax, taken);
        world.ExtrudeDirty.Add((c.Id, (ushort)product));
    }

    /// <summary>The piece comes off at the die as a body of its own, moving as the machine moved, with its health and paint. The part goes from the machine's construct.</summary>
    internal static Construct? Cut(ConstructWorld world, Construct c, int product)
    {
        ref var pp = ref c.Parts[product];
        var was = pp.D;
        if (Extrusion.Def(was.ExKey with { Growing = false }) is not { } piece)
            return null;
        c.WorldFrame(pp.Seg, out var q, out var t);
        var turn = q * Rot24.Quat(pp.Rot);
        var centre = t + Vector3.Transform(pp.Pos, q) + Vector3.Transform((piece.BoundsMin + piece.BoundsMax) * 0.5f, turn);
        var share = pp.Health / MathF.Max(1, was.Health);
        var paint = pp.Paint;
        if (ConstructEdits.DropLoose(world, piece, centre, turn) is not { } body)
            return null;
        body.Owner = c.Owner;
        body.Vel = c.PointVel(centre);
        body.AngVel = c.AngVel;
        ref var np = ref body.Parts[0];
        np.Health = MathF.Max(1, piece.Health * share);
        np.Paint = paint;
        world.RemovePart(c, product);
        c.Wake();
        return body;
    }

    /// <summary>
    /// A former's preset (FormerPresets.cs): the finished piece goes and the catalogue part <paramref name="made"/> comes off in its place, with
    /// the piece's share of health and its paint. With a Piece out conveyor it rides that as a made part (ConstructConveyor.PutMade), else it
    /// drops at the die as a body of its own, laid where the piece lay (a wing's span along the piece's, its leading edge the piece's).
    /// True when it went (the piece left the construct: indices moved); else <paramref name="why"/> says why it waits on the die.
    /// </summary>
    internal static bool CutAs(ConstructWorld world, Construct c, int machine, int product, ConstructPartDef made, out ExtrudeStall why)
    {
        why = ExtrudeStall.None;
        ref var pp = ref c.Parts[product];
        var was = pp.D;
        var share = pp.Health / MathF.Max(1, was.Health);
        var paint = pp.Paint;
        if (ConstructConveyor.Out(c, machine) is var conveyor and >= 0)
        {
            if (!ConstructConveyor.PutMade(world, c, conveyor, made, 1, out why))
                return false;
            world.RemovePart(c, product);
            c.Wake();
            return true;
        }
        if (Extrusion.Def(was.ExKey with { Growing = false }) is not { } piece)
        {
            why = ExtrudeStall.BadShape;
            return false;
        }
        c.WorldFrame(pp.Seg, out var q, out var t);
        var turn = q * Rot24.Quat(pp.Rot);
        var centre = t + Vector3.Transform(pp.Pos, q) + Vector3.Transform((piece.BoundsMin + piece.BoundsMax) * 0.5f, turn);
        if (made.Surface != null && was.ExKey.Shape == ExShape.Wing)
            turn *= Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2); // (a catalogue wing's span is its x, its leading edge -z: the piece's are z and -x)
        if (ConstructEdits.DropLoose(world, made, centre, turn) is not { } body)
        {
            why = ExtrudeStall.Blocked;
            return false;
        }
        body.Owner = c.Owner;
        body.Vel = c.PointVel(centre);
        body.AngVel = c.AngVel;
        ref var np = ref body.Parts[0];
        np.Health = MathF.Max(1, made.Health * share);
        np.Paint = paint;
        world.RemovePart(c, product);
        c.Wake();
        return true;
    }

    /// <summary>Why nothing can be welded to this part just now (a piece still on its die), or null.</summary>
    public static string? GrowingRefusal(Construct c, int part) =>
        (uint)part < (uint)c.PartCount && c.DefOf(part) is { IsExtrusion: true, ExKey.Growing: true } ? "that piece is still on its machine's die: cut it off first" : null;

    /// <summary>The length of the piece on the die, in cm.</summary>
    public static int LengthOf(Construct c, int part) => ProductOf(c, part) is var k and >= 0 && c.Parts[k].D.IsExtrusion ? c.Parts[k].D.ExKey.L : 0;

    /// <summary>The look line's key for the piece's size: changes when it grows (the store's version doesn't).</summary>
    public static int SizeKey(Construct c, int part) => ProductOf(c, part) is var k and >= 0 && c.Parts[k].D is { IsExtrusion: true } d ? d.ExKey.L + (d.ExKey.W * 257 ^ d.ExKey.H * 65537) : 0;

    /// <summary>": 0.10 m, piece needs 0.30 m" (a conveyor has one size, its width: ConstructConveyor.Needs).</summary>
    private static string ConveyorSize(Construct c, int part)
    {
        if (ConstructConveyor.Out(c, part) is not (var k and >= 0))
            return "";
        var piece = ProductOf(c, part) is var p and >= 0 ? c.Parts[p].D : null;
        var needs = 0f;
        if (piece != null)
        {
            ConstructConveyor.Size(piece, out var across, out var up, out _);
            needs = ConstructConveyor.Needs(across, up);
        }
        return $": {c.Routes[k].ConvW / 100f:0.00} m{(needs > 0 ? $", piece needs {needs:0.00} m" : "")}";
    }

    /// <summary>Why a piece can't be made (<see cref="ExtrudeStall.BadShape"/>): the head order's key as <see cref="Extrusion.KeyRefusal"/>
    /// reads it (an order saved or queued before the order check refused such keys), else the die's own section; null when neither says.</summary>
    private static string? StallShape(Construct c, int part, ConstructPartDef d, bool roundOrWheel)
    {
        if (WorkOrders.HeadOf(c.Parts[part], out var head) && head.IsPiece && Extrusion.KeyRefusal(head.Key) is { } bad)
            return bad;
        return roundOrWheel ? null : Extrusion.Refusal(MaskOf(c.Parts[part], d));
    }

    /// <summary>A Panel Former's "conveyor full": a conveyor out shorter than the panel never takes it, which says so (the length to lay).</summary>
    static string FormerOutFull(Construct c, int part)
    {
        if (ConstructConveyor.Out(c, part) is var route and >= 0 && WorkOrders.HeadOf(c.Parts[part], out var h) && h.Name != null
            && ConstructParts.Find(h.Name) is { } panel)
        {
            ConstructConveyor.Size(panel, out _, out _, out var along);
            var len = ConstructConveyor.Length(c, route);
            if (along > len + 0.01f)
                return $" - its conveyor out is {len:0.0#} m, shorter than the {along:0.0#} m panel: lay a longer one";
        }
        return " - blocked: its conveyor is full";
    }

    /// <summary>What it is doing, or why not. Read by the look line on either side.</summary>
    public static string Status(Construct c, int part, CStore st)
    {
        if (c.Parts[part].Broken)
            return " - wrecked";
        if (st.Held)
            return Program.HeldLook;
        var d = c.Parts[part].D;
        if (d.IsLaserCutter)
            return ConstructLaserCutter.Status(c, part, st);
        if (d.IsPanelFormer)
            return (ExtrudeStall)st.Refused switch
            {
                ExtrudeStall.NoPower => " - no power: needs a charged battery",
                ExtrudeStall.NoMaterial => " - " + ConstructPanelFormer.Lacks(c, part, st),
                ExtrudeStall.OffcutFull => $" - offcut bin full{(st.Amount > 0 ? $" of {RecyclingTable.Current.NameOf(st.Material)}" : "")}: empty it by chute from its Offcut port",
                ExtrudeStall.BadShape => " - not a panel: nothing makes its order (Cancel it)",
                ExtrudeStall.Blocked => " - blocked: no room on its out bed",
                ExtrudeStall.ConveyorSmall => $" - conveyor too narrow for the panel - aim the linking tool at it: wheel or {SandboxKeys.Reload} to widen",
                ExtrudeStall.ConveyorFull => FormerOutFull(c, part),
                ExtrudeStall.ConveyorCut => " - blocked: its conveyor is cut: mend it",
                ExtrudeStall.OrderTooLong => " - " + (WorkOrders.HeadOf(c.Parts[part], out var bh) && bh.Name != null && ConstructParts.Find(bh.Name) is { } bp ? ConstructPanelFormer.BedRefusal(c, part, bp) ?? "its bed changed" : "its bed changed") + ", or Cancel it",
                ExtrudeStall.NoOrders => ", waiting for orders",
                _ => st.Busy ? ", forming" : ", waiting",
            };
        var wheel = d.IsWheelFormer;
        var shape = d.IsGrowFormer ? GrowShape(c, part) : d.IsAirframeFormer ? ExShape.Wing : d.IsFanFormer ? ExShape.Fan : ExShape.Wheel;
        var takes = !wheel ? ExtrusionTable.Current.Takes() : shape == ExShape.Wing ? ExtrusionTable.Current.TakesWings() : shape == ExShape.Fan ? ExtrusionTable.Current.TakesFans() : ExtrusionTable.Current.TakesWheels();
        var round = Extrusion.ShapeOf((int)ConstructConfig.Get(c.Parts[part], d, CfgKey.Profile, 0)) != ExShape.Section;
        return (ExtrudeStall)st.Refused switch
        {
            ExtrudeStall.NoPower => " - no power: needs a charged battery",
            ExtrudeStall.NoMaterial => $" - needs material: takes {takes}",
            ExtrudeStall.BadMaterial => $" - can't {(wheel ? "form" : "extrude")} {RecyclingTable.Current.NameOf(st.Material)}: takes {takes}",
            ExtrudeStall.Mixed => $" - holds {RecyclingTable.Current.NameOf(st.Material)}, the piece on its {(wheel ? "hub" : "die")} is another material: cut it or take it off",
            ExtrudeStall.BadShape => " - " + (StallShape(c, part, d, wheel || round) ?? "too many different pieces in this game"),
            ExtrudeStall.AtCap => wheel ? (d.IsGrowFormer ? " - the wheel is as big as this mode and its blocks go: change mode, send Cut, or weld on Former Blocks and Mast Blocks" : " - the wheel is as big as this mode goes: change mode or send Cut") : " - the piece is as long as it can be: cut it or take it off",
            ExtrudeStall.Blocked => wheel ? (shape == ExShape.Wheel ? " - blocked: the wheel has no room to grow" : " - blocked: the piece has no room to grow") : " - blocked: something fixed in the piece's path (a wall, the ground)",
            ExtrudeStall.TooHeavy => " - what is in the piece's path is too heavy to push",
            ExtrudeStall.ChuteWaits => " - the piece waits for its chute: the press's bay is full or won't take it",
            ExtrudeStall.ConveyorSmall => $" - conveyor too narrow{ConveyorSize(c, part)} - aim the linking tool at it: wheel or {SandboxKeys.Reload} to widen",
            ExtrudeStall.ConveyorFull => " - blocked: its conveyor is full",
            ExtrudeStall.ConveyorCut => " - blocked: its conveyor is cut: mend it",
            ExtrudeStall.NoOrders => ", waiting for orders",
            ExtrudeStall.OrderMaterial => $" - needs {(c.Parts[part].Orders is { Count: > 0 } q ? RecyclingTable.Current.NameOf(q.Head.Key.Material) : "another material")} for its order, holds {RecyclingTable.Current.NameOf(st.Material)}",
            ExtrudeStall.OrderTooLong => c.Parts[part].Orders is { Count: > 0 } lq ? $" - its order is {lq.Head.Key.L / 100f:0.##} m long, it makes {MaxLengthCm(c, part) / 100f:0.##} m now: {LongFix(d, lq.Head.Key.L, lq.Head.Key.W, lq.Head.Key.H)}, or Cancel it" : " - its order is longer than it makes now",
            _ => st.Busy ? (wheel ? ", forming" : IsPress(c, part) ? ", " + PhaseName(PhaseOf(st)) : ", extruding") : ", waiting",
        };
    }

    /// <summary>The whole look line: its bin, its die, the section, the length so far, the material use, what it is doing, what F would do.</summary>
    public static string Look(Construct c, int part, CStore st, bool near, SandboxInventory inv)
    {
        ref var p = ref c.Parts[part];
        var d = p.D;
        var names = RecyclingTable.Current;
        var product = ProductOf(c, part);
        var sb = new StringBuilder(d.Name).Append(": ").Append(st.Amount).Append('/').Append(ConstructStorage.Capacity(c, part));
        if (st.Amount > 0)
            sb.Append(' ').Append(names.NameOf(st.Material));
        if (d.IsPanelFormer)
        {
            if (d.IsLaserCutter)
                ConstructLaserCutter.Look(c, part, st, sb);
            else
            {
                sb.Append(" offcut");
                if (WorkOrders.HeadOf(p, out var ph) && ph.Name != null)
                    sb.Append(", ").Append(ph.Name);
                sb.Append(st.OnBed ? ", blank on the bed" : ", bed empty");
            }
            if (!d.IsLaserCutter && d.BlockRole == BlockRole.Core && MachineBlocks.TryOf(c, part, out var pasm))
                sb.Append(", ").Append(MachineBlocks.Describe(c, pasm)); // (its bed: "bed 3 x 2 (6.0 x 4.0 m), 1 idle")
            sb.Append(Status(c, part, st));
        }
        else if (d.IsWheelFormer)
        {
            if (d.IsGrowFormer)
            {
                GrowBed(c, part, out var gw, out var gl, out var gm, out _);
                sb.Append($", bed {gw:0.#} x {gl:0.#} m, masts {gm:0.#} m");
                if (MachineBlocks.TryOf(c, part, out var gasm) && gasm.Idle > 0)
                    sb.Append($" ({gasm.Idle} blocks idle: not in its rectangle)");
                if (MachineBlocks.TryOf(c, part, out var tasm))
                    sb.Append(", ").Append(MachineBlocks.TierText(tasm)); // (its tier pieces, drawing 21: "tier 3 Industrial (bolt a Servo Rack on for tier 4)")
            }
            var gs = d.IsGrowFormer ? GrowShape(c, part) : d.IsAirframeFormer ? ExShape.Wing : d.IsFanFormer ? ExShape.Fan : ExShape.Wheel;
            if (gs == ExShape.Fan)
                sb.Append($", prop to {TargetCm(c, part, false) / 100f:0.##} m");
            else if (gs == ExShape.Wing)
                sb.Append($", {Extrusion.AirframeOf((ushort)ConstructConfig.Get(p, d, CfgKey.WingKind, 0))?.Label}: {ChordCm(c, part) / 100f:0.##} by {TargetCm(c, part, true) / 100f:0.##} m");
            else
            {
                sb.Append(ByDepth(p, d) ? ", wheel, Depth mode" : ", wheel, Width mode");
                if (d.IsGrowFormer)
                {
                    Sizes(c, part, d, ExShape.Wheel, out _, out var wm);
                    sb.Append($" (to {wm.X:0.##} m wide, {wm.Y:0.##} m across)");
                }
            }
            if (product >= 0 && c.Parts[product].D is { IsExtrusion: true } on)
                sb.Append(", ").Append(Extrusion.Label(on.ExKey));
            sb.Append(Status(c, part, st));
        }
        else
        {
            Section(c, part, out var mask, out var w, out var h, out _, out var shape, out var wall);
            Die(c, part, out _, out var die);
            if (product >= 0 && c.Parts[product].D.IsExtrusion)
            {
                var k = c.Parts[product].D.ExKey;
                sb.Append($", {Extrusion.Label(k)}, {k.L / 100f:0.##}/{MaxLength(c, part):0.#} m");
            }
            else
                sb.Append(", ").Append(Extrusion.Label(new ExtrusionKey(mask, (ushort)w, (ushort)h, 0, 0, true, shape, wall)));
            sb.Append(Status(c, part, st));
            var setH = (int)ConstructConfig.Get(p, d, CfgKey.Profile, 0) == Extrusion.SheetProfile ? h / 100f : ConstructConfig.Get(p, d, CfgKey.Height, 0); // (a Sheet doesn't read Height)
            if (ConstructConfig.Get(p, d, CfgKey.Width, 0) > die.X + 0.001f || setH > die.Y + 0.001f)
                sb.Append($" - held to the {die.X:0.##} x {die.Y:0.##} m die{(die.X < MostSection(d).X - 0.001f || die.Y < MostSection(d).Y - 0.001f ? ": " + WideFix(d, (int)MathF.Round(ConstructConfig.Get(p, d, CfgKey.Width, 0) * 100), (int)MathF.Round(setH * 100)) : "")}");
        }
        if (near)
        {
            var tip = ConstructEdits.TipMaterial(inv, d, st);
            if (tip != 0)
                sb.Append($" - {SandboxKeys.Use}: tip in {Math.Max(0, Math.Min(inv.Materials[tip], ConstructStorage.Capacity(c, part) - st.Amount))} {names.NameOf(tip)}");
            else if (st.Amount > 0)
                sb.Append($" - {SandboxKeys.Use}: take {Math.Min(ConstructStorage.TakeLoad, st.Amount)} {names.NameOf(st.Material)}");
        }
        return sb.ToString();
    }
}

/// <summary>The Extruder's side of the world (ConstructExtruder.cs).</summary>
public sealed partial class ConstructWorld
{
    public int ExtrudeTicks; // server: ticks towards the next Extruder step

    /// <summary>Pieces whose length changed since the last network step: (body, part).</summary>
    public readonly List<(ushort Body, ushort Part)> ExtrudeDirty = new(32);
    public readonly List<(ushort Body, ushort Part)> ReadingDirty = new(64); // (displays and keypads that changed: LogicDisplays.cs)
    public readonly List<(ushort Body, ushort Part)> AnalogDirty = new(32); // (Analog Levers that moved: AnalogLever.cs)

    /// <summary>A part's def changed size in place: the body's shape, without a rebuild, and the broadphase's sphere.</summary>
    public void ShapeChanged(Construct c, int part = -1, Vector3 oldMin = default, Vector3 oldMax = default, bool sumsTaken = false)
    {
        c.RefreshShape(part, oldMin, oldMax, sumsTaken);
        GridGrew(c);
    }
}

/// <summary>A part file's <c>storage.extrude</c> block (an Extruder).</summary>
public static class ConstructExtruderParts
{
    public static void Parse(ConstructPartDef d, System.Text.Json.JsonElement b, string file, string bw)
    {
        const System.Text.Json.JsonValueKind Obj = System.Text.Json.JsonValueKind.Object;
        if (b.ValueKind != Obj || d.BulkCapacity == 0 || d.IsRecycler || d.IsGatherer || d.IsRefiner)
            throw new ConstructPartException($"{file}: storage \"extrude\" is an object (speed, die, at, maxSection, maxLength, pushForce) on a bin: what feeds it");
        ConstructParts.Known(b, ["speed", "die", "at", "maxSection", "maxLength", "pushForce", "growLength", "blockPush", "blockPower", "press"], $"{bw}.extrude");
        if (d.BulkMaterial != ConstructStorage.Any)
            throw new ConstructPartException($"{file}: an Extruder's bin takes \"{ConstructStorage.Any}\" material (Constructs/Extrusion.json says which it can use)");
        d.ExtSpeed = ConstructParts.Num(ConstructParts.Need(b, "speed", $"{bw}.extrude"), file, "storage.extrude.speed");
        ConstructParts.Range(d.ExtSpeed, 0.02f, 4, file, "storage.extrude.speed");
        d.ExtDie = Pair(ConstructParts.Need(b, "die", $"{bw}.extrude"), file, "storage.extrude.die");
        d.ExtDieAt = ConstructParts.Vec(ConstructParts.Need(b, "at", $"{bw}.extrude"), file, "storage.extrude.at");
        d.ExtMaxSection = Pair(ConstructParts.Need(b, "maxSection", $"{bw}.extrude"), file, "storage.extrude.maxSection");
        d.ExtMaxLength = ConstructParts.Num(ConstructParts.Need(b, "maxLength", $"{bw}.extrude"), file, "storage.extrude.maxLength");
        ConstructParts.Range(d.ExtMaxLength, 0.5f, Extrusion.MaxLengthCm / 100f, file, "storage.extrude.maxLength");
        d.ExtPush = ConstructParts.Num(ConstructParts.Need(b, "pushForce", $"{bw}.extrude"), file, "storage.extrude.pushForce");
        ConstructParts.Range(d.ExtPush, 0, 1000000, file, "storage.extrude.pushForce");
        if (d.ExtDie.X > d.ExtMaxSection.X || d.ExtDie.Y > d.ExtMaxSection.Y || d.ExtMaxSection.X * 100 > Extrusion.MaxSectionCm || d.ExtMaxSection.Y * 100 > Extrusion.MaxSectionCm)
            throw new ConstructPartException($"{file}: storage.extrude: \"die\" fits inside \"maxSection\", at most {Extrusion.MaxSectionCm / 100} m a side");
        d.ExtGrowLength = d.ExtMaxLength;
        if (ConstructParts.Opt(b, "growLength") is { } gl)
        {
            d.ExtGrowLength = ConstructParts.Num(gl, file, "storage.extrude.growLength");
            ConstructParts.Range(d.ExtGrowLength, d.ExtMaxLength, Extrusion.MaxLengthCm / 100f, file, "storage.extrude.growLength");
        }
        if (ConstructParts.Opt(b, "blockPush") is { } bp)
        {
            d.ExtBlockPush = ConstructParts.Num(bp, file, "storage.extrude.blockPush");
            ConstructParts.Range(d.ExtBlockPush, 0, 1000000, file, "storage.extrude.blockPush");
        }
        if (ConstructParts.Opt(b, "blockPower") is { } bpw)
        {
            d.ExtBlockPower = ConstructParts.Num(bpw, file, "storage.extrude.blockPower");
            ConstructParts.Range(d.ExtBlockPower, 0, 1000000, file, "storage.extrude.blockPower");
        }
        if (ConstructParts.Opt(b, "press") is { } pr)
        {
            // A billet press's step seconds (fill, load, upset, saw, back) when Die Blocks are in its die (ConstructExtruderPress.cs).
            if (pr.ValueKind != System.Text.Json.JsonValueKind.Array || pr.GetArrayLength() != 5)
                throw new ConstructPartException($"{file}: storage.extrude.press is five seconds: fill, load, upset, saw, back");
            var t = new float[5];
            for (var k = 0; k < 5; k++)
            {
                t[k] = ConstructParts.Num(pr[k], file, "storage.extrude.press");
                ConstructParts.Range(t[k], 0.1f, 60, file, "storage.extrude.press");
            }
            d.ExtPress = t;
        }
        Socket(d, file);
        d.IsExtruder = true;
        d.DataIn = [ConstructGatherer.RunPort, ConstructExtruder.CutName];
    }

    /// <summary>A part file's <c>storage.wheel</c> block (a Wheel Former): an Extruder whose die is a hub.</summary>
    public static void ParseWheel(ConstructPartDef d, System.Text.Json.JsonElement b, string file, string bw)
    {
        const System.Text.Json.JsonValueKind Obj = System.Text.Json.JsonValueKind.Object;
        if (b.ValueKind != Obj || d.BulkCapacity == 0 || d.IsRecycler || d.IsGatherer || d.IsRefiner || d.IsExtruder)
            throw new ConstructPartException($"{file}: storage \"wheel\" is an object (speed, at, maxWidth, maxDiameter, startWidth, startDiameter, pushForce) on a bin: what feeds it");
        ConstructParts.Known(b, ["speed", "at", "maxWidth", "maxDiameter", "startWidth", "startDiameter", "pushForce", "fan", "airframe", "grow", "fanMax", "fanStart", "wingMax", "wingStart", "bedTop", "blockPush", "blockPower", "bin", "binBlock"], $"{bw}.wheel");
        if (d.BulkMaterial != ConstructStorage.Any)
            throw new ConstructPartException($"{file}: a Grow Former's bin takes \"{ConstructStorage.Any}\" material (Constructs/Extrusion.json says which it can use)");
        var fan = ConstructParts.Opt(b, "fan") is { ValueKind: System.Text.Json.JsonValueKind.True };
        var air = ConstructParts.Opt(b, "airframe") is { ValueKind: System.Text.Json.JsonValueKind.True }; // (its widest is a chord and its first and biggest across a span)
        float Size(string key, float min, float max)
        {
            var v = ConstructParts.Num(ConstructParts.Need(b, key, $"{bw}.wheel"), file, "storage.wheel." + key);
            ConstructParts.Range(v, min, max, file, "storage.wheel." + key);
            if (MathF.Abs(v * 20 - MathF.Round(v * 20)) > 0.001f)
                throw new ConstructPartException($"{file}: storage.wheel.{key} is on the {Extrusion.StepCm} cm step");
            return v;
        }
        d.ExtSpeed = ConstructParts.Num(ConstructParts.Need(b, "speed", $"{bw}.wheel"), file, "storage.wheel.speed");
        ConstructParts.Range(d.ExtSpeed, 0.02f, 4, file, "storage.wheel.speed");
        d.ExtDieAt = ConstructParts.Vec(ConstructParts.Need(b, "at", $"{bw}.wheel"), file, "storage.wheel.at");
        d.ExtWheelMax = new Vector2(Size("maxWidth", Extrusion.MinWheelWidthCm / 100f, (air ? Extrusion.MaxChordCm : Extrusion.MaxWheelWidthCm) / 100f), Size("maxDiameter", Extrusion.MinWheelCm / 100f, (air ? Extrusion.MaxLengthCm : fan ? Extrusion.MaxFanCm : Extrusion.MaxWheelCm) / 100f));
        d.ExtWheelStart = new Vector2(Size("startWidth", Extrusion.MinWheelWidthCm / 100f, d.ExtWheelMax.X), Size("startDiameter", Extrusion.MinWheelCm / 100f, d.ExtWheelMax.Y));
        d.ExtPush = ConstructParts.Num(ConstructParts.Need(b, "pushForce", $"{bw}.wheel"), file, "storage.wheel.pushForce");
        ConstructParts.Range(d.ExtPush, 0, 1000000, file, "storage.wheel.pushForce");
        Socket(d, file);
        d.IsExtruder = d.IsWheelFormer = true;
        d.IsFanFormer = fan;
        d.IsAirframeFormer = air;
        if (ConstructParts.Opt(b, "grow") is { ValueKind: System.Text.Json.JsonValueKind.True })
        {
            // The Grow Former Core (ConstructGrowFormer.cs): one machine for wheels, props and wings, its sizes the most its blocks can make.
            if (fan || air)
                throw new ConstructPartException($"{file}: storage.wheel.grow makes all three: it names no \"fan\" or \"airframe\"");
            d.IsGrowFormer = d.IsFanFormer = d.IsAirframeFormer = true;
            d.ExtFanMax = Size("fanMax", Extrusion.MinFanCm / 100f, Extrusion.MaxFanCm / 100f);
            d.ExtFanStart = Size("fanStart", Extrusion.MinFanCm / 100f, d.ExtFanMax);
            Vector2 Pair2(string key, Vector2 lo, Vector2 hi)
            {
                var e = ConstructParts.Need(b, key, $"{bw}.wheel");
                if (e.ValueKind != System.Text.Json.JsonValueKind.Array || e.GetArrayLength() != 2)
                    throw new ConstructPartException($"{file}: storage.wheel.{key} is [chord, span]");
                var v = new Vector2(ConstructParts.Num(e[0], file, $"storage.wheel.{key}"), ConstructParts.Num(e[1], file, $"storage.wheel.{key}"));
                ConstructParts.Range(v.X, lo.X, hi.X, file, $"storage.wheel.{key}");
                ConstructParts.Range(v.Y, lo.Y, hi.Y, file, $"storage.wheel.{key}");
                return v;
            }
            d.ExtWingMax = Pair2("wingMax", new Vector2(Extrusion.MinChordCm, Extrusion.StepCm) / 100f, new Vector2(Extrusion.MaxChordCm, Extrusion.MaxLengthCm) / 100f);
            d.ExtWingStart = Pair2("wingStart", new Vector2(Extrusion.MinChordCm, Extrusion.StepCm) / 100f, d.ExtWingMax);
            d.GrowBedTop = ConstructParts.Num(ConstructParts.Need(b, "bedTop", $"{bw}.wheel"), file, "storage.wheel.bedTop");
            ConstructParts.Range(d.GrowBedTop, 0, 2, file, "storage.wheel.bedTop");
            if (ConstructParts.Opt(b, "blockPush") is { } gp)
                d.ExtBlockPush = ConstructParts.Num(gp, file, "storage.wheel.blockPush");
            if (ConstructParts.Opt(b, "blockPower") is { } gw)
                d.ExtBlockPower = ConstructParts.Num(gw, file, "storage.wheel.blockPower");
            if (d.BlockRole != BlockRole.Core)
                throw new ConstructPartException($"{file}: a Grow Former is a block machine's Core (\"machineBlock\": role core)");
            // Its bin: its own share and each bed block's, times its tier's capacity (drawing 22), up to its bulk's capacity (a bin's most).
            d.GrowBin = ConstructParts.Opt(b, "bin") is { } gb ? (int)ConstructParts.Num(gb, file, "storage.wheel.bin") : d.BulkCapacity;
            d.GrowBinBlock = ConstructParts.Opt(b, "binBlock") is { } gbb ? (int)ConstructParts.Num(gbb, file, "storage.wheel.binBlock") : 0;
            if (d.GrowBin < 1 || d.GrowBinBlock < 0 || d.GrowBin > d.BulkCapacity)
                throw new ConstructPartException($"{file}: storage.wheel's bin ({d.GrowBin}) is 1 to its bulk's capacity ({d.BulkCapacity}), and its binBlock ({d.GrowBinBlock}) 0 or more");
        }
        d.DataIn = fan || air ? [ConstructGatherer.RunPort, ConstructExtruder.CutName] : [ConstructGatherer.RunPort, ConstructExtruder.CutName, ConstructExtruder.ModeName];
    }

    private static void Socket(ConstructPartDef d, string file)
    {
        d.ExtDieSocket = Array.FindIndex(d.Sockets, s => s.Kind == SocketKind.Die);
        if (d.ExtDieSocket < 0)
            throw new ConstructPartException($"{file}: this machine needs a socket of kind \"die\" (its output, facing +z)");
    }

    private static Vector2 Pair(System.Text.Json.JsonElement e, string file, string what)
    {
        if (e.ValueKind != System.Text.Json.JsonValueKind.Array || e.GetArrayLength() != 2)
            throw new ConstructPartException($"{file}: \"{what}\" is [width, height]");
        var v = new Vector2(ConstructParts.Num(e[0], file, what), ConstructParts.Num(e[1], file, what));
        ConstructParts.Range(v.X, 0.1f, Extrusion.MaxSectionCm / 100f, file, what);
        ConstructParts.Range(v.Y, 0.1f, Extrusion.MaxSectionCm / 100f, file, what);
        return v;
    }
}
