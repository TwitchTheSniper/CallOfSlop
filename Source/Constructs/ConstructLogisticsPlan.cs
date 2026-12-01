namespace CallOfSlop;

/// <summary>
/// One link of a chained order (docs/sandbox/constructs/production.md "Smart logistics", phase 2): machine <see cref="Maker"/> was asked
/// for <see cref="Asked"/> of <see cref="Kind"/> for machine <see cref="Dest"/>, because terminal <see cref="Root"/>'s order
/// <see cref="RootId"/> (at depth 1) or link <see cref="Parent"/> (deeper) asked <see cref="Dest"/> for a part whose recipe needs it.
/// Part of it may come from stock instead (claims owned by <see cref="Dest"/>'s store, id <see cref="Id"/>). Server only; saved in a
/// body's LOGI block.
/// </summary>
public struct ChainEntry
{
    public ushort Id; // never 0: a rider's Tag when it rides to Dest, and a claim's OwnerId
    public ushort Body;
    public ushort Maker; // the part asked to make it (NoPart: nobody, or stock covers it: Reason says which)
    public ushort Kind; // the part's id
    public ushort Asked, Made; // wanted at Dest (from stock and made); arrived at Dest
    public ushort Dest; // the machine that needs it (an Assembler)
    public ushort Root, RootId; // the terminal (or Building Station) and its order
    public ushort Parent; // the link whose maker is Dest (0: the root's own machine)
    public byte Depth; // 1: an input of the root's machine; 2: an input of that input's maker; ... at most MaxDepth
    public byte Class; // the root's priority class (Normal today; stock targets will be below Low, phase 3)
    public uint Stamp; // the root's age stamp (smaller: older)
    public byte Flags; // ChainFlags
    public ushort Born; // the plan step it was made in (its own inputs are asked from the next step: one level a step)
    public string Reason; // why nobody makes it ("" while a maker or stock is on it)
    public uint Seen; // server: its network's look when nobody would make it (ConstructLogisticsPlan.Seen); not saved
    public ushort Tried; // server: the plan step of that last try
    public string? NoteText; // server: its order note while it is the first link (ConstructLogisticsPlan.Note), and what it was made from
    public uint NoteKey;
    public bool Shared; // server: a maker has taken it once, so it never splits again (FindMaker: a press's blanks over its Extruders); not saved
}

[Flags]
public enum ChainFlags : byte
{
    None = 0,
    Loop = 1, // its kind is one an ancestor (or the root) is made of: never asked
    Deep = 2, // deeper than MaxDepth: never asked
    Expanded = 4, // its own inputs were asked of others (cleared when its maker changes)
    Stock = 8, // its root is a stock target (StockTargets.cs): Root is the store, RootId the kind it keeps; it ranks below every order
    Blocked = Loop | Deep,
}

/// <summary>
/// Orders pull their inputs (phase 2): when a terminal's order is queued at an Assembler whose recipe needs parts, each part the
/// Assembler doesn't hold or have coming becomes a <see cref="ChainEntry"/>. An entry takes free stock on the network first (claimed for
/// the Assembler and sent by conveyor, one piece a step), and the rest is asked of another machine (a <see cref="WorkOrder"/> marked with
/// its <see cref="WorkOrder.Chain"/>). The next step, that maker's own recipe inputs are asked the same way, one level a step, at most
/// <see cref="MaxDepth"/> levels below the root, never a kind an ancestor is made of (a recipe loop). Entries are kept in rank order
/// (priority class, then the root's age), so the oldest root's chain claims stock and takes made pieces first. The made part rides to
/// its destination's Piece in (<see cref="ConstructLogistics.AtSource"/>); a link nobody makes waits and names why in the order's row.
/// Loose material is not ordered (the user, Q3: kept by levels); a chained machine's material comes by its chutes as today.
/// </summary>
public static class ConstructLogisticsPlan
{
    public const int MaxEntries = 256, MaxDepth = 6, MaxLines = 6;
    private const int MaxInputs = 24; // (inputs a machine asks for: more than any recipe lists)
    public const ushort NoPart = ushort.MaxValue;
    public const byte ClassLow = 0, ClassNormal = 1, ClassHigh = 2; // (stock targets, phase 3, rank below Low)

    // ---- Asking ----------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Server: terminal <paramref name="t"/>'s order <paramref name="o"/> was just queued for <paramref name="ask"/> at machine
    /// <paramref name="m"/>: the parts its recipe needs that <paramref name="m"/> doesn't hold or already has coming are asked for.
    /// </summary>
    public static void Asked(ConstructWorld world, Construct c, CraftNet net, int t, in CraftOrder o, int m, int ask)
    {
        var panel = o.What.Name != null && (HullLoft.IsFormedName(o.What.Name) || HullLoft.IsCutName(o.What.Name)); // (a cut part: a Laser Cutter's, its blank asked by chain)
        if (o.What.IsPiece || o.What.Name != null && !o.What.IsPressed && !o.What.IsMade && !panel)
            return;
        var kind = o.What.IsPressed ? o.Def : panel ? (ushort)(ConstructParts.Find(o.What.Name!)?.Id ?? 0) : o.What.Part; // (a pressed part's kind is its run-time def here: Place set it)
        if (kind == 0 || kind == ConstructParts.None)
            return;
        var root = new ChainEntry { Root = (ushort)t, RootId = o.Id, Class = StockTargets.FeedClass(c, t), Stamp = o.Stamp, Depth = 0, Kind = kind };
        Need(world, c, net, m, kind, ask, root);
    }

    /// <summary>
    /// What a press needs to press <paramref name="ask"/> of <paramref name="product"/> (Press phase 4): its blank, one a part (a piece kind,
    /// an Extruder's), and its bay 2 kit when the kit is a part. Bulk kits are not ordered (the user, Q3): they come by chute. 0 inputs: not a press's.
    /// </summary>
    private static int PressInputs(Construct c, int m, CStore st, ushort product, int ask, Span<ushort> kinds, Span<int> counts, Span<int> held)
    {
        // (the order's die, fitted or not: a press with a chute from a rack holding it swaps to it for the order, PressDieSwap.cs, and
        // the queue took the order only if it holds that die or can swap to it, so the blank is asked now, not once the die is in)
        if (ConstructParts.Get(product) is not { } pd)
            return 0;
        var key = Pressed.IsName(pd.Name) ? pd.Name : PressTable.Current.PresetKeyOf(pd);
        if (key == null || Pressed.SpecOf(key) is not { } spec || Extrusion.Def(spec.Blank) is not { } blank)
            return 0;
        var n = 0;
        var inBays = 0;
        var md = c.DefOf(m);
        for (var b = 0; b < md.PressBays.Length; b++)
            if (b != ConstructPress.HopperBay && ConstructPress.PieceIn(c, m, b) is var i and >= 0 && (c.Parts[i].D.ExKey with { Growing = false }) == spec.Blank)
                inBays++;
        (kinds[n], counts[n], held[n]) = ((ushort)blank.Id, ask, inBays);
        n++;
        if (spec.Pattern.Bay2 is { Part: { } kit } amount && Pressed.Bay2For(spec.Pattern, spec.Blank) is var each and > 0)
        {
            (kinds[n], counts[n], held[n]) = ((ushort)kit.Id, each * ask, ConstructPress.KitHeld(st, amount));
            n++;
        }
        return n;
    }

    /// <summary>
    /// What a Panel Former needs to form <paramref name="ask"/> of panel <paramref name="product"/>: one blank a panel (Sean, 2026-11-21), a
    /// solid sheet of its material and thickness sized to its flat size (<see cref="ConstructPanelFormer.BlankFor"/>). Held: the blank on its
    /// bed, while its head order is this panel. 0 inputs: nothing to ask.
    /// </summary>
    private static int FormerInputs(Construct c, int m, CStore st, ushort product, int ask, Span<ushort> kinds, Span<int> counts, Span<int> held)
    {
        if (ConstructParts.Get(product) is not { } pd || ConstructPanelFormer.BlankFor(pd) is not { W: > 0 } key || Extrusion.Def(key) is not { } blank)
            return 0;
        var onBed = st.JobAmount > 0 && WorkOrders.HeadOf(c.Parts[m], out var head) && string.Equals(head.Name, pd.Name, StringComparison.Ordinal) ? 1 : 0;
        (kinds[0], counts[0], held[0]) = ((ushort)blank.Id, ask, onBed);
        return 1;
    }

    /// <summary>
    /// What a Laser Cutter needs to cut <paramref name="ask"/> of cut part <paramref name="product"/> (laser cutter phase 4): its blank, one a
    /// cut, a formed panel (a Panel Former's order) or an extruded plate or flat bar (an Extruder's). Held: the blank on its bed, when it is this one.
    /// </summary>
    private static int CutterInputs(ConstructWorld world, Construct c, int m, CStore st, ushort product, int ask, Span<ushort> kinds, Span<int> counts, Span<int> held)
    {
        if (ConstructParts.Get(product) is not { } pd || ConstructLaserCutter.JobOf(pd.Name) is not { } j)
            return 0;
        var blank = j.Plate ? Extrusion.Def(j.Stock) : ConstructParts.Find(j.Blank);
        if (blank == null)
            return 0;
        var onBed = st.JobAmount > 0 && WorkOrders.HeadOf(c.Parts[m], out var head) && head.Name != null && ConstructLaserCutter.JobOf(head.Name) is { } hj && hj.Blank == j.Blank ? 1 : 0;
        (kinds[0], counts[0], held[0]) = ((ushort)blank.Id, ask, onBed);
        return 1;
    }

    /// <summary>
    /// A Crafting Terminal's list row for a formed panel, before the player orders (fix-ups 2, phase 5 Q2): the too-wide text when no
    /// Extruder on the network makes the sheet the order would ask for (its strips setting as now); null when one does. The list only (it allocates).
    /// </summary>
    public static string? TooWideRow(Construct c, CraftNet net, ConstructPartDef panel, byte material, int former)
    {
        var key = ConstructPanelFormer.BlankFor(panel);
        return key.W == 0 || LongestTaken(c, net, key.W, key.H) >= key.L || TooWideAdvice(c, net, key.W, key.H, key.L) is not { } advice ? null : $"blank {key.W / 100f:0.##} x {key.L / 100f:0.##} m: {advice}"; // (built from its parts, as the chain line is)
    }

    /// <summary>
    /// Why a Panel Former's blank <paramref name="w"/> x <paramref name="l"/> cm, <paramref name="h"/> cm thick waits, and what would make it:
    /// an Extruder on the network whose most section takes it but whose die is narrower wants Die Blocks; else the smallest Extruder in the
    /// catalogue that takes it; a wide enough one that makes it too short wants Run-out Tables. Null when one here makes it after all (the
    /// usual refusal stands). Made only when the entry's reason changes (the caller compares).
    /// </summary>
    private static string? TooWideText(Construct c, CraftNet net, int w, int h, int l) => TooWideAdvice(c, net, w, h, l) is { } advice ? $"waiting on a blank {w / 100f:0.##} x {l / 100f:0.##} m, {h} cm: {advice}" : null;

    /// <summary>What a blank needs ("the widest Extruder here makes 0.5 m. Weld Die Blocks ..."), or null: the chain line's and the list row's shared part.</summary>
    private static string? TooWideAdvice(Construct c, CraftNet net, int w, int h, int l)
    {
        var widest = WidestTaken(c, net, h);
        if (widest >= w)
        {
            var longest = LongestTaken(c, net, w, h);
            return longest >= l ? null : $"the longest Extruder here makes {longest / 100f:0.##} m of it: weld Run-out Tables on its die's way out";
        }
        string? frames = null;
        for (var i = 0; i < net.MachineN && frames == null; i++)
        {
            var d = c.DefOf(net.Machines[i]);
            if (IsSheetExtruder(d) && w <= MathF.Round(ConstructExtruder.MostSection(d).X * 100) && h <= MathF.Round(ConstructExtruder.MostSection(d).Y * 100) && ConstructExtruder.WidenWith(d) is { } with)
                frames = $"weld {with} on the {d.Name} (its die reaches {ConstructExtruder.MostSection(d).X:0.##} m with them)";
        }
        if (frames == null)
            frames = ConstructExtruder.Bigger(w, h, 0) is { } best ? ConstructExtruder.BuildText(best, false) : "no Extruder makes it that wide";
        var here = widest > 0 ? $"the widest Extruder here makes {widest / 100f:0.##} m" : "no Extruder here makes it";
        return $"{here}. {char.ToUpperInvariant(frames[0])}{frames[1..]}";
    }

    /// <summary>The widest section (cm, 5 cm steps) <paramref name="h"/> cm high an Extruder on the network makes, by its most section and its die as welded; 0 when none.</summary>
    private static int WidestTaken(Construct c, CraftNet net, int h)
    {
        var best = 0;
        for (var i = 0; i < net.MachineN; i++)
        {
            var m = net.Machines[i];
            var d = c.DefOf(m);
            if (!IsSheetExtruder(d) || h > MathF.Round(ConstructExtruder.MostSection(d).Y * 100))
                continue;
            ConstructExtruder.Die(c, m, out _, out var die);
            if (h > MathF.Round(die.Y * 100) + 0.5f)
                continue;
            best = Math.Max(best, (int)MathF.Min(MathF.Round(ConstructExtruder.MostSection(d).X * 100), MathF.Round(die.X * 100) + 0.5f) / Extrusion.StepCm * Extrusion.StepCm);
        }
        return best;
    }

    internal static bool IsSheetExtruder(ConstructPartDef d) => d.IsExtruder && !d.IsWheelFormer && !d.IsPanelFormer && !WorkOrders.IsWholeFormer(d);

    /// <summary>The longest piece (cm) an Extruder on the network makes of a <paramref name="w"/> x <paramref name="h"/> cm section, by its
    /// most section, its die as welded and its most length (<see cref="WorkOrders.Refusal"/>'s size rules); 0 when none takes it.</summary>
    private static int LongestTaken(Construct c, CraftNet net, int w, int h)
    {
        var best = 0;
        for (var i = 0; i < net.MachineN; i++)
        {
            var m = net.Machines[i];
            var d = c.DefOf(m);
            if (!IsSheetExtruder(d))
                continue;
            if (w > MathF.Round(ConstructExtruder.MostSection(d).X * 100) || h > MathF.Round(ConstructExtruder.MostSection(d).Y * 100))
                continue;
            ConstructExtruder.Reach(c, m, out _, out var die, out var longest);
            if (w > MathF.Round(die.X * 100) + 0.5f || h > MathF.Round(die.Y * 100) + 0.5f)
                continue;
            best = Math.Max(best, Math.Min(Extrusion.MaxLengthCm, (int)MathF.Round(longest * 100)));
        }
        return best;
    }

    /// <summary>
    /// Whether machine <paramref name="m"/>'s queue holds another order before the one this ask is for, compared order by order, never by
    /// kind (code review 2: a second Differential queued behind the first counted the first's Bearings as its own): a chained order is the
    /// first queued for its link (<see cref="WorkOrder.Chain"/>), a terminal's own the last one of its part with no link (just queued).
    /// </summary>
    private static bool QueuedAhead(Construct c, int m, ushort product, in ChainEntry parent)
    {
        if (c.Parts[m].Orders is not { Bill: false, Count: > 0 } q)
            return false;
        var at = -1;
        for (var k = 0; k < q.Count; k++)
        {
            ref readonly var o = ref q.Items[k];
            if (parent.Depth > 0 ? o.Chain == parent.Id : o.Chain == 0 && !o.IsPiece && o.Part == product)
            {
                at = k;
                if (parent.Depth > 0)
                    break; // (a link's first)
            }
        }
        return at != 0; // (not found: asked before it was queued, so whatever is queued is ahead of it)
    }

    /// <summary>
    /// Machine <paramref name="m"/> makes <paramref name="ask"/> of <paramref name="product"/> for <paramref name="parent"/> (the root itself
    /// at depth 0): each recipe part it lacks becomes an entry under it. False when the table was full (asked again next step).
    /// </summary>
    private static bool Need(ConstructWorld world, Construct c, CraftNet net, int m, ushort product, int ask, in ChainEntry parent)
    {
        if (m >= c.PartCount || world.StoreOf(c, m) is not { } st)
            return true;
        // The inputs: an Assembler's recipe parts (whole batches), or a press's blank and part kit (Press phase 4).
        Span<ushort> kinds = stackalloc ushort[MaxInputs];
        Span<int> wants = stackalloc int[MaxInputs], inside = stackalloc int[MaxInputs];
        var inputs = 0;
        var md = c.DefOf(m);
        if (md.IsPress && !md.IsLathe)
            inputs = PressInputs(c, m, st, product, ask, kinds, wants, inside);
        else if (md.IsLaserCutter)
            inputs = CutterInputs(world, c, m, st, product, ask, kinds, wants, inside);
        else if (md.IsPanelFormer)
            inputs = FormerInputs(c, m, st, product, ask, kinds, wants, inside);
        else if (md.IsAssembler && AssemblingTable.Current.Of(product) is { Parts.Length: > 0 } r)
        {
            var batches = (ask + r.Count - 1) / r.Count;
            // What its input holds counts only when no other order is queued ahead of this one: else that order uses it first. (A station
            // orders every lacking part at once, so a Swing Arm queued behind a Differential counted the Differential's Bearings as its
            // own, was asked short, and waited for one Bearing for good: the Factory Showcase, 2026-11-14.)
            var ahead = QueuedAhead(c, m, product, parent) // (another order is before this one: what the hopper holds is that one's)
                || parent.Depth > 0 && parent.Dest == m; // (made in place for an order on this machine, which counted the hopper when it was asked: a Control Unit for a Computer shares its Circuit Boards)
            foreach (var (rp, rn) in r.Parts)
                if (inputs < kinds.Length)
                {
                    (kinds[inputs], wants[inputs], inside[inputs]) = ((ushort)rp.Id, rn * batches, ahead ? 0 : ConstructCrafting.Holds(st, rp.Id));
                    inputs++;
                }
        }
        for (var j = 0; j < inputs; j++)
        {
            var part = ConstructParts.Get(kinds[j]);
            if (part == null)
                continue;
            var coming = 0;
            var parentId = parent.Depth == 0 ? (ushort)0 : parent.Id;
            for (var i = 0; i < world.ChainCount; i++)
                if (world.Chains[i].Body == c.Id && world.Chains[i].Dest == m && world.Chains[i].Kind == part.Id
                    && world.Chains[i].Root == parent.Root && world.Chains[i].RootId == parent.RootId && world.Chains[i].Parent == parentId)
                    coming += world.Chains[i].Asked - world.Chains[i].Made; // (this order's own inputs on their way: another order's are its own)
            var shortBy = wants[j] - inside[j] - coming; // (one root a machine at a time: its head order uses what it holds)
            if (shortBy <= 0)
                continue;
            if (world.ChainCount >= MaxEntries)
                return false;
            var e = new ChainEntry
            {
                Id = NextId(world), Body = c.Id, Maker = NoPart, Kind = (ushort)part.Id, Asked = (ushort)Math.Min(shortBy, WorkOrders.MaxCount),
                Dest = (ushort)m, Root = parent.Root, RootId = parent.RootId, Parent = parent.Depth == 0 ? (ushort)0 : parent.Id,
                Depth = (byte)(parent.Depth + 1), Class = parent.Class, Stamp = parent.Stamp, Flags = (byte)(parent.Flags & (byte)ChainFlags.Stock), Born = world.ChainStepNo, Reason = "",
            };
            var name = part.Name;
            if (e.Depth > MaxDepth)
            {
                e.Flags |= (byte)ChainFlags.Deep;
                e.Reason = BlockedText(e.Flags, name);
            }
            else if (Loops(world, c, parent, e.Kind))
            {
                e.Flags |= (byte)ChainFlags.Loop;
                e.Reason = BlockedText(e.Flags, name);
            }
            var at = Insert(world, e);
            ref var ne = ref world.Chains[at];
            if (((ChainFlags)ne.Flags & ChainFlags.Blocked) != 0)
                continue;
            var left = ne.Asked - FromStock(world, c, net, ref ne, ne.Asked);
            if (left > 0)
                FindMaker(world, c, net, ref ne, left);
        }
        return true;
    }

    private static string BlockedText(byte flags, string name) =>
        ((ChainFlags)flags & ChainFlags.Loop) != 0 ? $"recipe loop: the {name} needs itself" : $"waiting on {name}: chain too deep ({MaxDepth} levels)";

    /// <summary>Is <paramref name="kind"/> the root's product or the kind of <paramref name="parent"/> or any of its ancestors?</summary>
    private static bool Loops(ConstructWorld world, Construct c, in ChainEntry parent, ushort kind)
    {
        if (parent.Depth == 0)
            return parent.Kind == kind;
        var at = Find(world, parent.Id);
        for (var hop = 0; hop <= MaxDepth && at >= 0; hop++)
        {
            ref readonly var a = ref world.Chains[at];
            if (a.Kind == kind)
                return true;
            if (a.Parent == 0)
                return RootKind(c, a.Root, a.RootId) == kind;
            at = Find(world, a.Parent);
        }
        return false;
    }

    private static ushort RootKind(Construct c, ushort t, ushort id) =>
        t < c.PartCount && c.Parts[t].Craft is { } q && q.Find(id) is var k and >= 0 ? q.Items[k].What.Part : ConstructParts.None;

    /// <summary>Puts an entry after every one of better or equal rank (class, then age): the table is in rank order. Its index.</summary>
    private static int Insert(ConstructWorld world, in ChainEntry e)
    {
        var at = world.ChainCount;
        while (at > 0 && Better(e, world.Chains[at - 1]))
            at--;
        if (at < world.ChainCount)
            Array.Copy(world.Chains, at, world.Chains, at + 1, world.ChainCount - at);
        world.Chains[at] = e;
        world.ChainCount++;
        return at;
    }

    /// <summary>Does <paramref name="a"/> outrank <paramref name="b"/>: a higher class, else an older root?</summary>
    public static bool Better(in ChainEntry a, in ChainEntry b) => IsStock(a) != IsStock(b) ? !IsStock(a) : a.Class != b.Class ? a.Class > b.Class : a.Stamp < b.Stamp;

    private static int Find(ConstructWorld world, ushort id)
    {
        for (var i = 0; i < world.ChainCount; i++)
            if (world.Chains[i].Id == id)
                return i;
        return -1;
    }

    private static ushort NextId(ConstructWorld world)
    {
        for (var tries = 0; tries < 65535; tries++)
        {
            var id = world.NextChainId++;
            if (world.NextChainId == 0)
                world.NextChainId = 1;
            if (id is 0 or ConstructLaserCutter.BedTag) // (a Laser Cutter's want rides with that tag: ConstructLogistics.WantAt)
                continue;
            if (Find(world, id) < 0)
                return id;
        }
        return 1;
    }

    /// <summary>
    /// Stock before making: free stock of the entry's kind in the network's stores with a conveyor way to its destination is claimed for
    /// it (up to <paramref name="want"/>); the step sends it one piece at a time. How many were claimed.
    /// </summary>
    private static int FromStock(ConstructWorld world, Construct c, CraftNet net, ref ChainEntry e, int want)
    {
        var got = 0;
        var owner = c.Parts[e.Dest].Store;
        for (var s = 0; s < net.StoreN && got < want; s++)
        {
            if (world.StoreOf(c, net.Stores[s]) is not { } st || ConstructCrafting.Available(world, st, e.Kind) is not (var free and > 0))
                continue;
            if (ConstructCrafting.RouteTo(c, net.Stores[s], e.Dest) < 0)
                continue; // (no conveyor way to it: a chute into it brings what it wants by itself, as before)
            var take = Math.Min(want - got, free);
            if (world.Reserve.Add(st, e.Kind, take, owner, e.Id))
                got += take;
        }
        if (got > 0)
        {
            e.Reason = "";
            world.CraftChanged(c);
        }
        return got;
    }

    private const string LyingTail = " a hand can't load it";

    /// <summary>"no conveyor or arm from the Long Piece Rack to the Laser Cutter: link one (a hand can't load it)": the text ends in <see cref="LyingTail"/>.</summary>
    private static string NoWayText(Construct c, int store, int dest) =>
        $"no conveyor or arm from the {c.DefOf(store).Name} to the {c.DefOf(dest).Name}: link one,{LyingTail}";

    /// <summary>
    /// Where a maker's line ends short of the machine its piece is for, said when it is asked (the order's row): the Piece Rack its only
    /// conveyor ends at, when that rack has no conveyor way and no lifter's edge on to <paramref name="dest"/>; else -1 (it gets there, or its
    /// line goes through a Splitter or a Router, which may send it on).
    /// </summary>
    private static int EndsShort(Construct c, int maker, int dest)
    {
        if (ConstructCrafting.RouteTo(c, maker, dest) != -1)
            return -1;
        var end = -1;
        for (var k = 0; k < c.RouteCount; k++)
            if (c.Routes[k].Type == RouteType.Conveyor && MachineBlocks.Owner(c, c.Routes[k].Source) == maker && c.Routes[k].FedEnd)
            {
                if (end >= 0)
                    return -1; // (two lines out: not judged)
                end = c.Routes[k].To;
            }
        return end >= 0 && end < c.PartCount && c.DefOf(end).IsPieceRack && end != dest && ConstructCrafting.RouteTo(c, end, dest) == -1 && !ConstructLifters.LiftsTo(c, end, dest) ? end : -1;
    }

    /// <summary>
    /// Free pieces of the entry's kind in stores on its network with no conveyor way to its destination and no lifter's edge to it (a
    /// chute's store brings its own, a lifter's pick rack counts as riding): the first such store in <paramref name="store"/>. Allocates nothing.
    /// </summary>
    private static int Lying(ConstructWorld world, Construct c, CraftNet net, in ChainEntry e, out int store)
    {
        store = -1;
        var n = 0;
        for (var s = 0; s < net.StoreN; s++)
        {
            var sp = net.Stores[s];
            if (sp == e.Dest || world.StoreOf(c, sp) is not { } st || ConstructCrafting.Available(world, st, e.Kind) is not (var free and > 0))
                continue;
            if (ConstructCrafting.RouteTo(c, sp, e.Dest) != -1 || ConstructLifters.LiftsTo(c, sp, e.Dest))
                continue;
            n += free;
            if (store < 0)
                store = sp;
        }
        return n;
    }

    /// <summary>One claimed piece leaves its store for the entry's destination (one a step an entry, as a terminal's fetch).</summary>
    private static void SendOne(ConstructWorld world, Construct c, CraftNet net, in ChainEntry e)
    {
        var res = world.Reserve;
        var owner = c.Parts[e.Dest].Store;
        for (var i = 0; i < res.Count; i++)
        {
            ref var r = ref res.Items[i];
            if (r.Owner != owner || r.OwnerId != e.Id)
                continue;
            var sp = -1;
            for (var j = 0; j < net.StoreN && sp < 0; j++)
                if (c.Parts[net.Stores[j]].Store == r.Store)
                    sp = net.Stores[j];
            var st = world.StoreByHandle(r.Store);
            if (sp < 0 || st == null || ConstructCrafting.Holds(st, r.Def) <= 0 || ConstructParts.Get(r.Def) is not { } d)
            {
                res.Shrink(i, r.Count, st); // (its store left the network, or the piece was taken by hand: claimed again next step)
                world.CraftChanged(c);
                return;
            }
            var via = ConstructCrafting.RouteTo(c, sp, e.Dest);
            if (via < 0 || !ConstructConveyor.PutMade(world, c, via, d, 1, out _, owner, e.Id))
                return; // (the conveyor is busy, or its way went: tried again next step)
            if (!ConstructCrafting.TakeOne(world, c, sp, st, d))
                return;
            res.Shrink(i, 1, st);
            world.CraftChanged(c);
            return;
        }
    }

    /// <summary>The work order for a chained kind: a piece by its key (a press's blank), a pressed part by its key, else a catalogue part.</summary>
    private static WorkOrder OrderOf(ushort kind, int count)
    {
        var n = (ushort)Math.Clamp(count, 1, WorkOrders.MaxCount);
        if (Extrusion.IsRuntimeId(kind) && ConstructParts.Get(kind) is { } d)
        {
            if (d.IsExtrusion && d.ExKey.W > 0)
                return new WorkOrder { Key = d.ExKey with { Growing = false }, Part = ConstructParts.None, Count = n };
            if (Pressed.IsName(d.Name) && WorkOrders.PressedOrder(d.Name, n) is { } pressed)
                return pressed;
            if (HullLoft.IsFormedName(d.Name))
                return ConstructPanelFormer.Order(d.Name, n); // (a Laser Cutter's blank: a Panel Former's order, laser cutter phase 4)
            if (AssembledParts.Order(d.Name, n) is { } made)
                return made; // (a rack or an ordnance design: an Assembler's, by its key)
        }
        return new WorkOrder { Part = kind, Count = n };
    }

    /// <summary>Would any machine on the network take the entry's order and has a way (a conveyor, or anything <see cref="Leads"/> walks) to its destination? Allocates only a refusal's text.</summary>
    private static bool AnyMaker(ConstructWorld world, Construct c, CraftNet net, in ChainEntry e, int count)
    {
        var what = OrderOf(e.Kind, count) with { Chain = e.Id };
        for (var i = 0; i < net.MachineN; i++)
        {
            var mk = net.Machines[i];
            if (mk == e.Dest || what.IsPiece != c.DefOf(mk).IsExtruder && !c.DefOf(mk).IsPress)
                continue;
            if (WorkOrders.Refusal(world, c, mk, what) != null || ConstructExtruder.NoFeed(world, c, mk, what) != null)
                continue;
            if (ConstructCrafting.RouteTo(c, mk, e.Dest) != -1 || Leads(c, mk, e.Dest))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Can press <paramref name="press"/> get the part its order's second bay takes (<paramref name="kit"/>: a Circuit Board for a Server
    /// Rack)? True when another machine on the network takes an order for it and leads to the press, as <see cref="AnyMaker"/> asks for a
    /// chain. Zero Day Works II's middle Housing press was given Server Racks, which no press could ever bring Circuit Boards to, while
    /// the west Housing press the kit presses lead to stood with room (Sean, 2026-12-01). Allocates only a refusal's text.
    /// </summary>
    public static bool KitReaches(ConstructWorld world, Construct c, CraftNet net, int press, ConstructPartDef kit)
    {
        var what = OrderOf(kit.Id, 1);
        for (var i = 0; i < net.MachineN; i++)
        {
            var mk = net.Machines[i];
            if (mk == press || c.Parts[mk].Broken || (what.IsPressed ? !c.DefOf(mk).IsPress : what.IsPiece != c.DefOf(mk).IsExtruder && !c.DefOf(mk).IsPress && !c.DefOf(mk).IsAssembler))
                continue; // (a pressed kit asks presses only: no Assembler's refusal text made for it)
            if (WorkOrders.Refusal(world, c, mk, what) != null)
                continue;
            if (ConstructCrafting.RouteTo(c, mk, press) != -1 || Leads(c, mk, press))
                return true;
        }
        return false;
    }

    /// <summary>
    /// A machine on the root's network (not the one that needs it, unless its own Piece out comes back round to its Piece in: leftovers 3,
    /// a Wheel and its Tyre Carcass on one Assembler, where AheadOfUsers puts the input's line first) takes <paramref name="count"/>: one already making the kind first, else
    /// the shortest queue; queued there, marked with the entry. Nobody: the entry's reason.
    /// </summary>
    private static void FindMaker(ConstructWorld world, Construct c, CraftNet net, ref ChainEntry e, int count, int ways = 0)
    {
        var what = OrderOf(e.Kind, count) with { Chain = e.Id };
        var refusalKin = false;
        string? refusal = null;
        var best = -1;
        var bestScore = int.MaxValue;
        string? noWay = null;
        var alike = 0; // (the Extruders that would take it and lead to Dest)
        for (var i = 0; i < net.MachineN; i++)
        {
            var mk = net.Machines[i];
            var self = mk == e.Dest && MakesInPlace(c, mk, what); // (an Assembler builds its own order's input into its hopper: no way out and back needed)
            if (mk == e.Dest && !self && ConstructCrafting.RouteTo(c, mk, mk) < 0 || what.IsPiece != c.DefOf(mk).IsExtruder && !c.DefOf(mk).IsPress && !(WorkOrders.IsWholeFormer(c.DefOf(mk)) && FormerPresets.PartOf(what) != null) && !(what.IsPanel && !what.IsPressed && c.DefOf(mk).IsPanelFormer))
                continue; // (a piece is an Extruder's or a Former's; a part an Assembler's, a Press's or, a preset wing or rotor, a Fan or Airframe Former's; a formed or cut panel a Panel Former's or a Laser Cutter's: Refusal says which)
            var why = WorkOrders.Refusal(world, c, mk, what) ?? ConstructExtruder.NoFeed(world, c, mk, what); // (an Extruder nothing brings the order's material to: never asked, 2026-11-29)
            if (why != null)
            {
                // (the reason of a machine of the order's own kind, else the first: never a former's "not a panel" for a press's part)
                var kin = what.IsPressed ? c.DefOf(mk).IsPress : what.IsPanel ? c.DefOf(mk).IsPanelFormer && c.DefOf(mk).IsLaserCutter == HullLoft.IsCutName(what.Name!)
                    : ConstructCrafting.Kin(c.DefOf(mk), what);
                if (refusal == null || kin && !refusalKin)
                    (refusal, refusalKin) = (why, kin);
                continue;
            }
            var score = (c.Parts[mk].Orders is { Bill: false } q ? q.Count * 2 + (Making(q, e.Kind) ? 0 : 1) : 1) * 256;
            // (a press by its work in pieces, a die swap's worth more and past every maker when nothing brings its second-bay part: a swap once
            // counted 50 queued orders (Works II's Housing presses swapped to Board Dies to make each other's boards while the Board press beside
            // them had them, 2026-11-30), and each kit press's twin then stood idle all run while the die holder's door piled with blanks, 2026-12-01)
            if (c.DefOf(mk) is { IsPress: true, IsLathe: false } && Pressed.SpecOf(what) is { } ps)
            {
                // (a piece weighs as an order did, so a press with over a hundred pieces queued ranks after one whose way rolls through another press: rare, and a big queue is worth avoiding; the kit walk only
                // when this press could still win, so a step walks it for one or two presses, not every one)
                score = (int)Math.Min(1 << 28, (ConstructCrafting.PressLoad(c, mk, ps) * 2 + (c.Parts[mk].Orders is { Bill: false } pq && Making(pq, e.Kind) ? 0 : 1)) * 256);
                if (score < bestScore && ConstructCrafting.PressKitBlocked(world, c, net, mk, ps))
                    score = 1 << 28;
            }
            if (!self && ConstructCrafting.RouteTo(c, mk, e.Dest) == -1)
            {
                // No plain conveyor way through joins and Routers: a Splitter's line, a bed it rolls through or an arm may still bring it
                // (last). A maker nothing at all leads from is never asked: its pieces could never arrive, the link asked it again each
                // time its order ended, and the works' line Extruders made Housing blanks for a Press without end (Sean, 2026-11-24).
                if (!Leads(c, mk, e.Dest))
                {
                    noWay ??= $"no conveyor or arm leads from the {c.DefOf(mk).Name} to the {c.DefOf(e.Dest).Name}: link one";
                    continue;
                }
                score += 1000 * 256;
                if (ThroughPress(c, mk, e.Dest))
                    score += 200 * 256; // (its pieces roll through another press's bed first: after a maker whose way doesn't, as Works II's electronics Extruder is for its kit presses' boards, 2026-11-29)
            }
            if (c.DefOf(mk) is { IsExtruder: true, IsPanelFormer: false })
            {
                alike++;
                if (what.IsPiece && what.Key.Material != 0 && !ConstructExtruder.Feeds(world, c, mk, what.Key.Material))
                    score += 500 * 256; // (one whose bins are still empty: after every Extruder that can get the material now, 2026-11-29)
            }
            if (c.DefOf(mk).IsBakeOven && WorksPlanner.On(world, c, mk))
                score += WorksPlanner.OvenScore(world, c, mk) / 64; // (planned: the oven whose kit line finishes it soonest; 16 s of it weigh as one queued order of the rule below)
            else if (c.DefOf(mk).IsBakeOven)
                score += ConstructBakeOven.Rank(c, mk) - (c.Parts[mk].Orders?.Count ?? 0) * 256; // (of ovens alike, the smallest bed that takes it: the works' walls on lines A and B, its decks on line C; a bigger size only past SpillAt, 2026-11-28)
            if (score < bestScore)
                (best, bestScore) = (mk, score);
        }
        // A press's blanks are shared over the Extruders that lead to it (Sean, 2026-11-26: a second blank Extruder on each small press
        // line, as a blank takes 15-17 s and a stroke 7 s): this entry keeps its share and a sibling entry asks the next maker for the rest,
        // which then has the shortest queue. Only an entry no maker has taken yet splits (Shared), so a re-ask after a maker drops its
        // order never splits again, and never into a press an arm feeds (what lies at its picks counts by kind for every entry: AtPicks).
        var share = count;
        ways = ways == 0 ? alike : Math.Min(ways, alike); // (a sibling shares what is left over the makers not yet asked: 6 over two is 3 and 3)
        if (best >= 0 && ways > 1 && count > 1 && !e.Shared && what.IsPiece && c.DefOf(e.Dest).IsPress && e.Made == 0 && count == e.Asked && world.ChainCount < MaxEntries
            && !ConstructLifters.FedByLifter(c, e.Dest))
            share = (count + ways - 1) / ways;
        if (best >= 0 && WorkOrders.Queue(world, c, best, what with { Count = (ushort)share }) is var no && no == null)
        {
            var at = Ranked(world, c, best, IsStock(e) ? (byte)1 : (byte)(e.Class + 2)); // (where the line went: AheadOfUsers moves that one, not the last)
            if (at >= 0)
                AheadOfUsers(world, c, c.Parts[best].Orders!, e, at);
            e.Maker = (ushort)best;
            e.Flags &= unchecked((byte)~ChainFlags.Expanded);
            e.Reason = "";
            e.Shared = true;
            if (share < count)
            {
                e.Asked = (ushort)share;
                var rest = e;
                rest.Id = NextId(world);
                rest.Asked = (ushort)(count - share);
                rest.Maker = NoPart;
                rest.Made = 0;
                rest.Born = world.ChainStepNo;
                rest.NoteText = null;
                rest.NoteKey = 0;
                rest.Shared = false;
                // (ranked as this entry, it goes in after it: this entry's ref stays good)
                var at2 = Insert(world, rest);
                FindMaker(world, c, net, ref world.Chains[at2], count - share, Math.Max(1, ways - 1));
            }
            return;
        }
        var name = ConstructParts.Get(e.Kind)?.Name ?? "part";
        var sheet = refusal != null && c.DefOf(e.Dest) is { IsPanelFormer: true, IsLaserCutter: false } && ConstructParts.Get(e.Kind) is { IsExtrusion: true } sd && Extrusion.IsSheet(sd.ExKey)
            ? TooWideText(c, net, sd.ExKey.W, sd.ExKey.H, sd.ExKey.L) : null;
        var remote = sheet == null && refusal == null ? LinkPlan.AskChain(world, c, e.Id, e.Kind, count) : null; // (a linked network: linked-logistics.md 4.2)
        var reason = sheet ?? remote ?? (noWay != null ? $"waiting on {name}: {noWay}" : refusal != null ? $"waiting on {name}: {refusal}" : $"waiting on {name}: nothing on the network or linked networks makes it");
        if (e.Reason != reason)
            e.Reason = reason; // (made only when it changes)
    }

    /// <summary>
    /// Does maker <paramref name="mk"/>'s out run end first in a press other than <paramref name="dest"/> (a few hops down its conveyors)?
    /// Then what it makes for <paramref name="dest"/> rolls through that press's bed and queues at its door behind the press's own blanks:
    /// Zero Day Works II's lane Extruders made the kit presses' Circuit Board blanks, which waited behind a Server Rack blank at the
    /// Housing press, whose bay held another waiting for those same boards (2026-11-29). Allocates nothing.
    /// </summary>
    private static bool ThroughPress(Construct c, int mk, int dest)
    {
        var at = mk;
        for (var hop = 0; hop < 8; hop++)
        {
            if (ConstructConveyor.Out(c, at) is not (>= 0 and var r) || c.Routes[r].To >= c.PartCount)
                return false;
            var to = c.Routes[r].To;
            var owner = MachineBlocks.Owner(c, to) is >= 0 and var o ? o : to;
            if (owner == dest)
                return false;
            if (c.DefOf(owner) is { IsPress: true, IsLathe: false })
                return true;
            if (owner == at)
                return false;
            at = to;
        }
        return false;
    }

    /// <summary>
    /// Does Assembler <paramref name="m"/> make <paramref name="what"/> for its own order in place (<see cref="ConstructAssembling.ToOwnHopper"/>)?
    /// A catalogue part only: Zero Day Works II's Assemblers each roll their beds out to the station's pick pads, so a Deck Hatch's Bearings,
    /// a locker's Control Unit and a couch's Tyre Carcass had no way from any Assembler to the one that needed them (Sean, 2026-11-28).
    /// </summary>
    internal static bool MakesInPlace(Construct c, int m, in WorkOrder what) =>
        c.DefOf(m).IsAssembler && !what.IsPiece && what.Name == null && what.Part != ConstructParts.None;

    private static int[] _reach = [];
    private static int _reachStamp;
    private static bool _reachFull; // (the walk ran out of room: nothing it missed is refused)
    private static (int Body, int Dest, int Struct, int Parts, int Routes, ulong Lifts) _reachKey = (-1, -1, 0, 0, 0, 0);

    /// <summary>
    /// Could a piece leaving machine <paramref name="from"/> ever reach <paramref name="dest"/> (<see cref="WaysTo"/>)? The walk is kept
    /// until the body's links or lifters change or another destination is asked.
    /// </summary>
    internal static bool Leads(Construct c, int from, int dest)
    {
        if (ConstructCrafting.RouteTo(c, from, dest) != -1)
            return true;
        var lifts = ConstructLogistics.Map(c).LiftHash;
        var key = ((int)c.Id, dest, c.StructStamp, c.PartCount, c.RouteCount, lifts);
        if (key != _reachKey || _reach.Length < c.PartCount)
        {
            WaysTo(c, dest);
            _reachKey = key;
        }
        return _reachFull || Node(c, from) is var n and >= 0 && _reach[n] == _reachStamp;
    }

    /// <summary>
    /// Marks (<see cref="_reach"/> equal to <see cref="_reachStamp"/>) every part a piece leaving it could reach part <paramref name="dest"/>
    /// from: backwards along fed conveyors, chutes and lifter edges, on through anything that passes a piece on (joins, Splitters, Routers, stores, run
    /// tables, a Panel Former's or a Laser Cutter's bed it rolls through), never through a machine that uses what comes in. Allocates only
    /// when a bigger body is seen first.
    /// </summary>
    private static void WaysTo(Construct c, int dest)
    {
        if (_reach.Length < c.PartCount)
            _reach = new int[Math.Max(c.PartCount, _reach.Length * 2)];
        if (++_reachStamp == int.MaxValue)
        {
            Array.Clear(_reach);
            _reachStamp = 1;
        }
        Span<ushort> queue = stackalloc ushort[2048];
        _reachFull = false;
        var head = 0;
        var tail = 0;
        dest = Node(c, dest);
        if (dest < 0)
            return;
        _reach[dest] = _reachStamp;
        queue[tail++] = (ushort)dest;
        if (c.DefOf(dest).IsBakeOven)
            for (var k = 0; k < c.RouteCount; k++)
                if (c.Routes[k].Type == RouteType.Conveyor && c.Routes[k].FedEnd && ConstructRollOut.OvenOf(c, k) == dest)
                    Mark(Node(c, c.Routes[k].To), queue, ref tail); // (a run the oven takes: a piece waiting at its end rolls onto the bed, ConstructRollOut.RiderOnto)
        if (c.DefOf(dest).IsBuildStation)
        {
            // (its own pick pads: its rovers or crane fit from them, so a piece landing there has reached it; Zero Day Works II's kit
            // stations' Bearings and Circuit Boards ride from the kit presses' racks onto their pads, Sean 2026-11-29)
            Span<ushort> pads = stackalloc ushort[ConstructStation.MaxOwnPads];
            var pn = ConstructStation.OwnPads(c, dest, pads);
            for (var p = 0; p < pn; p++)
                Mark(Node(c, pads[p]), queue, ref tail);
        }
        var lifts = ConstructLogistics.Map(c); // (its lifter edges: made with the map)
        while (head < tail)
        {
            int at = queue[head++];
            var plain = at == dest || c.DefOf(at) is var d && (d.Monitor != MonitorKind.Machine || d.IsPanelFormer || d.IsLaserCutter);
            var bedOnly = !plain && ConstructConveyor.RollsThrough(c, at); // (a low press bed or an Assembler's bed a piece rolls on across, 2026-11-26: only by a run onto its bed, never its Piece in or a chute)
            if (!plain && !bedOnly)
                continue; // (it uses what comes in: its own pieces leave it, not what reached it)
            for (var k = 0; k < c.RouteCount; k++)
            {
                ref readonly var r = ref c.Routes[k];
                if (r.Type is not (RouteType.Conveyor or RouteType.Chute) || !r.FedEnd || Node(c, r.To) != at)
                    continue;
                if (bedOnly && (r.Type != RouteType.Conveyor || ConstructRoutes.PortOf(c.DefOf(r.To), RouteType.Conveyor, r.ToPort) is not { OnBed: true }))
                    continue;
                Mark(Node(c, r.Source), queue, ref tail);
            }
            if (bedOnly)
                continue; // (an arm puts a piece into a press's bay, never across its bed: Works II's west Board press's die arm, reaching the main station's pad, made the west lane presses seem to lead to the west kit station, whose Looms and Bearings they took and never sent, 2026-12-01)
            for (var k = 0; k < lifts.LiftN; k++)
                if (Node(c, lifts.Lifts[k].To) == at)
                    Mark(Node(c, lifts.Lifts[k].From), queue, ref tail);
        }
    }

    /// <summary>A part as the walk sees it: a machine's block as its Core, a Pad Tile as its pad's owner tile.</summary>
    private static int Node(Construct c, int part) =>
        (uint)part >= (uint)c.PartCount ? -1 : MachineBlocks.AsmOf(c, part) is var a and >= 0 ? c.MachineAsms[a].Core : ConstructPads.Owner(c, part);

    private static void Mark(int part, Span<ushort> queue, ref int tail)
    {
        if (part < 0 || _reach[part] == _reachStamp)
            return;
        _reach[part] = _reachStamp;
        if (tail < queue.Length)
            queue[tail++] = (ushort)part;
        else
            _reachFull = true;
    }

    /// <summary>
    /// The line just queued (at <paramref name="at"/>, where Ranked put it) moves ahead of the first line before it that it is an input for (the root's own line, or an
    /// ancestor link's): else a machine asked for a part and for that part's input would wait on itself. That line waits for this
    /// input, so it has no batch under way (an Assembler's progress starts only with every input in), and nothing is lost.
    /// </summary>
    private static void AheadOfUsers(ConstructWorld world, Construct c, OrderList q, in ChainEntry e, int at)
    {
        var rootKind = RootKind(c, e.Root, e.RootId);
        for (var k = 0; k < at; k++)
        {
            ref readonly var l = ref q.Items[k];
            var uses = l.Chain == 0 ? l.Part == rootKind && !l.IsPiece : IsAncestor(world, e, l.Chain);
            if (!uses)
                continue;
            var mine = q.Items[at];
            Array.Copy(q.Items, k, q.Items, k + 1, at - k);
            q.Items[k] = mine;
            world.OrdersChanged(c);
            return;
        }
    }

    /// <summary>
    /// The line just queued at <paramref name="maker"/> (the last) takes <paramref name="rank"/> (1 a stock refill, 2 Low, 3 Normal,
    /// 4 High) and moves ahead of the first line after the head that ranks below it (phase 5, design 7.3: High orders take shared
    /// machines first). The head is never passed (it may be under way), and lines of equal rank keep their age.
    /// </summary>
    public static int Ranked(ConstructWorld world, Construct c, int maker, byte rank)
    {
        if (maker >= c.PartCount || c.Parts[maker].Orders is not { Bill: false, Count: > 0 } q)
            return -1;
        var last = q.Count - 1;
        q.Items[last].Rank = rank;
        for (var k = 1; k < last; k++)
        {
            if (RankOf(q.Items[k]) >= rank)
                continue;
            var mine = q.Items[last];
            Array.Copy(q.Items, k, q.Items, k + 1, last - k);
            q.Items[k] = mine;
            world.OrdersChanged(c);
            return k;
        }
        return last;
    }

    private static int RankOf(in WorkOrder o) => o.Rank == 0 ? 3 : o.Rank;

    private static bool IsAncestor(ConstructWorld world, in ChainEntry e, ushort id)
    {
        var p = e.Parent;
        for (var hop = 0; hop <= MaxDepth && p != 0; hop++)
        {
            if (p == id)
                return true;
            var at = Find(world, p);
            if (at < 0)
                return false;
            p = world.Chains[at].Parent;
        }
        return false;
    }

    private static bool Making(OrderList q, ushort kind)
    {
        for (var k = 0; k < q.Count; k++)
            if (q.Items[k].Part == kind && !q.Items[k].IsPiece)
                return true;
        return false;
    }

    // ---- The step (2 Hz, with the terminals) -----------------------------------------------------------------------------

    /// <summary>Server, before the terminals: every entry kept honest; entries whose root or parent went, or that are complete, leave.</summary>
    public static void Step(ConstructWorld world)
    {
        world.ChainStepNo++;
        for (var i = world.ChainCount - 1; i >= 0; i--)
        {
            if (i >= world.ChainCount)
                continue; // (a removal cascaded)
            ref var e = ref world.Chains[i];
            var c = world.Get(e.Body);
            var gone = c == null || e.Root >= c.PartCount || e.Dest >= c.PartCount || e.Made >= e.Asked || RootGone(world, c, e);
            if (!gone && e.Parent != 0)
                gone = Find(world, e.Parent) is var p && (p < 0 || world.Chains[p].Maker != e.Dest); // (its parent finished, went, or changed maker)
            if (!gone && PressDropped(world, c!, e))
            {
                gone = true;
                Console.WriteLine($"[chain] body {c!.Id}: the {ConstructParts.Get(e.Kind)?.Name} for the {c.DefOf(e.Dest).Name} (part {e.Dest}) is no longer asked: no order of its queue takes it");
            }
            if (gone)
            {
                if (c != null)
                    Drop(world, c, e);
                Remove(world, i);
                continue;
            }
            if (e.Maker != NoPart && e.Maker != e.Dest && e.Maker < c!.PartCount && (world.ChainStepNo + e.Id) % LeadsEvery == 0 && !Leads(c, e.Maker, e.Dest))
            {
                // (asked before nothing-leads was a refusal, or its way was cut since: a saved world's line Extruders kept making
                // Housing blanks for a Press they never reach. Its lines there stop; asked again of a maker with a way, or it says why)
                Unask(world, c, e);
                e.Maker = NoPart;
                e.Flags &= unchecked((byte)~ChainFlags.Expanded);
            }
            var riding = Riding(world, c!, e);
            var held = world.Reserve.Held(c!.Parts[e.Dest].Store, e.Id);
            if (e.Maker != NoPart && (e.Maker >= c.PartCount || !QueuedAt(c, e.Maker, e.Id)) && riding + held + e.Made < e.Asked)
            {
                if (IsStock(e) && e.Depth == 1 && riding == 0)
                {
                    Drop(world, c, e); // (a refill whose maker is done, or dropped it: closed; its target looks again in 5 s)
                    Remove(world, i);
                    continue;
                }
                e.Maker = NoPart; // (its maker went, or the order left its queue: the player pressed Clear; asked again when served)
                e.Flags &= unchecked((byte)~ChainFlags.Expanded);
            }
        }
    }

    /// <summary>
    /// Has link <paramref name="e"/>'s press dropped every order that takes what the link brings (a blank, or a part for its bay 2 kit)? Its
    /// order was done with blanks of another press, moved to another press (shared out again, adopted, re-asked) or cancelled there, while
    /// the link stayed open, so its Extruder kept making blanks for a press with no use for them: Works II's Gear press got a run of Bearing
    /// blanks after its Bearing orders had gone, took one into its bay, and stood for good with its Gear Set blank behind them (Sean,
    /// 2026-12-01: "the wrong stock should never be sent"). Such a link goes, and its maker's unstarted lines with it. Allocates nothing.
    /// </summary>
    private static bool PressDropped(ConstructWorld world, Construct c, in ChainEntry e) =>
        e.Dest < c.PartCount && c.DefOf(e.Dest) is { IsPress: true, IsLathe: false } && c.Parts[e.Dest].Orders is { Bill: false }
        && !IsStock(e) && ConstructParts.Def(e.Kind) is { } kd && !ConstructPress.Keeps(world, c, e.Dest, kd);

    /// <summary>
    /// Server, right after root <paramref name="t"/>'s terminal step (roots are stepped oldest first): its entries, best rank first, take
    /// stock, find a maker for what stock doesn't cover, send one claimed piece, and ask their own maker's inputs (from the step after
    /// they were made: one level a step).
    /// </summary>
    public static void Serve(ConstructWorld world, Construct c, int t)
    {
        if (world.ChainCount == 0)
            return;
        CraftNet? net = null;
        for (var i = 0; i < world.ChainCount; i++)
        {
            ref var e = ref world.Chains[i];
            if (e.Body != c.Id || e.Root != t || e.Born == world.ChainStepNo || ((ChainFlags)e.Flags & ChainFlags.Blocked) != 0)
                continue;
            net ??= ConstructCrafting.NetOf(world, c, t);
            var held = world.Reserve.Held(c.Parts[e.Dest].Store, e.Id);
            if (e.Maker == NoPart)
            {
                // A link nobody would make is asked again only when its network looks different (phase 5: each machine's refusal is
                // text, so asking every step allocated about 300 bytes a machine), or after RetrySteps as a fallback.
                var look = e.Reason != "" && (ushort)(world.ChainStepNo - e.Tried) < RetrySteps && e.Seen == Seen(world, c, net);
                var lies = -1;
                var lying = IsStock(e) && e.Depth == 1 ? 0 : Lying(world, c, net, e, out lies); // (a target never robs a store: it only makes)
                var left = e.Asked - e.Made - Riding(world, c, e) - held;
                if (left > 0)
                    left -= IsStock(e) && e.Depth == 1 ? 0 : FromStock(world, c, net, ref e, left);
                var waits = false;
                if (left > 0 && lying > 0 && !look && AnyMaker(world, c, net, e, left))
                    lying = 0; // (a maker leads to the machine: it makes them, never waiting on pieces nothing can carry on; Works II's Circuit Boards on a pick pad held every Housing press's kit, 2026-11-30)
                if (left > 0 && lying > 0)
                {
                    // Its kind lies in a store with no way on to the machine (the Production Showcase's Panel Former's line ends at a Long
                    // Piece Rack): counted as there, not made again (verification 2026-11-14b: a blank a minute into that rack, and the
                    // cutter never fed). Counted from what the store holds, so a load or a piece taken out by hand needs no claim kept.
                    left -= lying;
                    if (left <= 0 && !e.Reason.EndsWith(LyingTail, StringComparison.Ordinal)) // (made once, not every step)
                        e.Reason = $"the {ConstructParts.Get(e.Kind)?.Name} waits in the {c.DefOf(lies).Name}: {NoWayText(c, lies, e.Dest)}";
                    waits = left <= 0;
                }
                if (waits)
                {
                    // (its row keeps that reason; nothing is asked of a maker)
                }
                else if (left > 0 && !look)
                {
                    FindMaker(world, c, net, ref e, left);
                    if (e.Maker == NoPart)
                        (e.Seen, e.Tried) = (Seen(world, c, net), world.ChainStepNo);
                }
                else if (left <= 0)
                    e.Reason = ConstructLifters.PickBlocked(world, c, e.Dest, e.Kind) ?? ""; // (its pieces wait at a lifter's pick point: an arm that can't work now is named on its row, lifters phase 5)
            }
            if (held > 0 || e.Maker == NoPart)
                SendOne(world, c, net, e);
            if (e.Maker != NoPart && ((ChainFlags)e.Flags & ChainFlags.Expanded) != 0 && (world.ChainStepNo + e.Id) % LeadsEvery == 0 && Starved(world, c, e))
                e.Flags &= unchecked((byte)~ChainFlags.Expanded); // (asked again for what it still lacks: Need counts what is in and on its way)
            if (e.Maker != NoPart && ((ChainFlags)e.Flags & ChainFlags.Expanded) == 0)
            {
                var asked = QueuedCount(c, e.Maker, e.Id);
                if (asked <= 0 || Need(world, c, net, e.Maker, e.Kind, asked, world.Chains[i]))
                    world.Chains[i].Flags |= (byte)ChainFlags.Expanded; // (Need may have moved later entries, never this one: children rank after it)
            }
        }
    }

    /// <summary>
    /// Server, after root <paramref name="t"/>'s step, every <see cref="LeadsEvery"/> plan steps: a press whose head order is one of the
    /// root's own (not a link's) and that stands starved (its head's blank not riding to it, none of that order's inputs open) asks its inputs
    /// again; <see cref="Need"/> counts what it holds and has coming. They were asked once, when it was queued, and a piece another link
    /// counted as its own (<see cref="Arrived"/>) left Zero Day Works II's Housing presses holding a Server Rack blank with no boards asked
    /// for good (2026-11-29). Allocates nothing.
    /// </summary>
    public static void Reask(ConstructWorld world, Construct c, int t, CraftList q)
    {
        if ((world.ChainStepNo + t) % LeadsEvery != 0)
            return;
        CraftNet? net = null;
        for (var k = 0; k < q.Count; k++)
        {
            ref var o = ref q.Items[k];
            if (o.Done || o.Cancelled || o.What.IsPiece || !o.What.IsPressed && o.What.Name != null)
                continue; // (a pressed part by its key, or a catalogue part a press makes from a preset: Server Rack, Leg Pod Housing XL)
            net ??= ConstructCrafting.NetOf(world, c, t);
            for (var i = 0; i < net.MachineN; i++)
            {
                var m = net.Machines[i];
                if (c.DefOf(m) is not { IsPress: true, IsLathe: false } || !WorkOrders.HeadOf(c.Parts[m], out var head) || head.Chain != 0
                    || (o.What.IsPressed ? !string.Equals(head.Name, o.What.Name, StringComparison.Ordinal) : head.Name != null || head.Part != o.What.Part)
                    || ConstructPress.HeadBlankComing(c, m))
                    continue;
                var open = false;
                for (var e = 0; e < world.ChainCount && !open; e++)
                    open = world.Chains[e].Body == c.Id && world.Chains[e].Dest == m && world.Chains[e].Root == t && world.Chains[e].RootId == o.Id && world.Chains[e].Parent == 0
                        && MakerOn(c, world.Chains[e]) && IsHeadBlank(c, m, world.Chains[e].Kind); // (a link whose blank went to another press (its order with it, PressDieSwap.Adopt) or was set down as a spare stays open with nothing made for it: Works II's lane press stood 4000 s with a Bearing at its head and nothing asked, 2026-11-30)
                if (!open && head.Left > 0)
                    Asked(world, c, net, t, o, m, head.Left);
            }
        }
    }

    /// <summary>
    /// Is <paramref name="kind"/> the blank of press <paramref name="m"/>'s head order? Only the blank's link keeps <see cref="Reask"/> quiet: the
    /// missile cell's Shell press stood for good with Reaction Jets at its head, its blank's link spent on another order's blank and its Circuit
    /// Boards' link (still open at the Board press) read as the order's own way on (2026-11-30). Allocates nothing.
    /// </summary>
    private static bool IsHeadBlank(Construct c, int m, ushort kind) =>
        c.Parts[m].Orders is { Bill: false, Count: > 0 } q && Pressed.SpecOf(q.Head) is { } spec
        && ConstructParts.Def(kind) is { IsExtrusion: true } rd && (rd.ExKey with { Growing = false }) == spec.Blank;

    /// <summary>Is link <paramref name="e"/>'s maker still on it: an order of its queue serving the link with pieces left to make? Allocates nothing.</summary>
    private static bool MakerOn(Construct c, in ChainEntry e)
    {
        if (e.Maker >= c.PartCount || c.Parts[e.Maker].Orders is not { Bill: false } q)
            return false;
        for (var k = 0; k < q.Count; k++)
            if (q.Items[k].Chain == e.Id && q.Items[k].Left > 0)
                return true;
        return false;
    }

    /// <summary>
    /// Is entry <paramref name="e"/>'s maker a press whose head order is this entry's, with its head order's blank not riding to it and none of the
    /// entry's own inputs open (a blank in a bay counts in Need)? Its inputs were asked once, when it was queued, and a blank another order's link counted as its own
    /// (<see cref="Arrived"/> takes the best-ranked open link of the kind for a piece tagged for none) left it short for good: Zero Day
    /// Works II's Board press stood with 3 of 6 Circuit Boards made and nothing asked of its Extruder (2026-11-29).
    /// </summary>
    private static bool Starved(ConstructWorld world, Construct c, in ChainEntry e)
    {
        if (e.Maker >= c.PartCount || c.DefOf(e.Maker) is not { IsPress: true, IsLathe: false } || !WorkOrders.HeadOf(c.Parts[e.Maker], out var head) || head.Chain != e.Id)
            return false;
        if (ConstructPress.HeadBlankComing(c, e.Maker))
            return false;
        for (var i = 0; i < world.ChainCount; i++)
            if (world.Chains[i].Body == c.Id && world.Chains[i].Parent == e.Id && world.Chains[i].Dest == e.Maker && world.Chains[i].Made < world.Chains[i].Asked)
                return false;
        return true;
    }

    /// <summary>
    /// Has the chained order's link asked for its own inputs yet (<see cref="ChainFlags.Expanded"/>; a player's own order, 0, has none)? Until it
    /// has, <see cref="Need"/> still counts by the order's place in its queue, so the order must not move (<see cref="ConstructAssembling"/>'s ReadyFirst).
    /// </summary>
    internal static bool Settled(ConstructWorld world, Construct c, ushort chain)
    {
        if (chain == 0)
            return true;
        for (var i = 0; i < world.ChainCount; i++)
            if (world.Chains[i].Id == chain && world.Chains[i].Body == c.Id)
                return ((ChainFlags)world.Chains[i].Flags & ChainFlags.Expanded) != 0;
        return true;
    }

    /// <summary>Plan steps (0.5 s each: 10 s) between one link's looks at whether its maker still leads to it (<see cref="Leads"/>), spread by its id.</summary>
    private const int LeadsEvery = 20;

    /// <summary>Plan steps (0.5 s each: a minute) a link nobody would make waits at most before it is asked again with nothing seen changing.</summary>
    public const int RetrySteps = 120;

    /// <summary>
    /// What a maker's refusal depends on, folded into one number without allocating: the body's links and rebuilds (StructStamp: not a piece growing on a die, ten times a second; a Die Block, a
    /// die, a new machine), and each machine's queue, bin and settings. A blocked link is asked again when it changes.
    /// </summary>
    private static uint Seen(ConstructWorld world, Construct c, CraftNet net)
    {
        var h = (2166136261u ^ net.Key) * 16777619u;
        h = (h ^ (uint)c.StructStamp) * 16777619u;
        h = (h ^ (uint)c.PartCount) * 16777619u;
        for (var i = 0; i < net.MachineN; i++)
        {
            var m = net.Machines[i];
            ref readonly var p = ref c.Parts[m];
            h = (h ^ (uint)m ^ (uint)(p.Orders?.Count ?? 0) << 16) * 16777619u;
            if (world.StoreOf(c, m) is { } st)
                h = (h ^ st.Material ^ (st.Amount > 0 ? 256u : 0u)) * 16777619u;
            var slots = Math.Min(p.D.Config.Length, ConstructConfig.MaxSlots);
            for (var s = 0; s < slots; s++)
                h = (h ^ BitConverter.SingleToUInt32Bits(p.Cfg[s])) * 16777619u;
        }
        return h == 0 ? 1 : h;
    }

    public static bool IsStock(in ChainEntry e) => ((ChainFlags)e.Flags & ChainFlags.Stock) != 0;

    /// <summary>Has the entry's root gone: a terminal's order closed, or a stock target ended (its store no longer keeps that kind)?</summary>
    private static bool RootGone(ConstructWorld world, Construct c, in ChainEntry e) =>
        IsStock(e) ? !StockTargets.Keeps(world, c, c.Parts[e.Root].Store, e.RootId) : c.Parts[e.Root].Craft is not { } q || RootClosed(q, e.RootId);

    /// <summary>
    /// Server: stock target of store <paramref name="store"/> asks for <paramref name="count"/> of <paramref name="kind"/>: a link ranked
    /// below every order (its root the store, its destination the store), asked of one maker; its inputs chain as an order's do. Its id, 0: the table is full.
    /// </summary>
    public static ushort AskStock(ConstructWorld world, Construct c, int store, ushort kind, int count)
    {
        if (world.ChainCount >= MaxEntries || store >= c.PartCount)
            return 0;
        var e = new ChainEntry
        {
            Id = NextId(world), Body = c.Id, Maker = NoPart, Kind = kind, Asked = (ushort)Math.Clamp(count, 1, WorkOrders.MaxCount), Dest = (ushort)store,
            Root = (ushort)store, RootId = kind, Depth = 1, Class = ClassLow, Stamp = world.OrderStamp++, Flags = (byte)ChainFlags.Stock,
            Born = world.ChainStepNo, Reason = "",
        };
        var at = Insert(world, e);
        FindMaker(world, c, ConstructCrafting.NetOf(world, c, store), ref world.Chains[at], e.Asked);
        world.CraftChanged(c);
        return e.Id;
    }

    /// <summary>A store's open refill of <paramref name="kind"/>: arrived, asked, and its maker (or its reason), for its look line; false: none.</summary>
    public static bool Refill(ConstructWorld world, Construct c, int store, ushort kind, out ChainEntry e)
    {
        for (var i = 0; i < world.ChainCount; i++)
            if (world.Chains[i].Body == c.Id && world.Chains[i].Root == store && world.Chains[i].Depth == 1 && world.Chains[i].Kind == kind && IsStock(world.Chains[i]))
            {
                e = world.Chains[i];
                return true;
            }
        e = default;
        return false;
    }

    private static bool RootClosed(CraftList q, ushort id) => q.Find(id) is var k && (k < 0 || q.Items[k].Cancelled || q.Items[k].Done);

    private static bool QueuedAt(Construct c, int maker, ushort id) => QueuedCount(c, maker, id) > 0;

    /// <summary>Pieces still to make on the maker's lines marked with entry <paramref name="id"/>.</summary>
    private static int QueuedCount(Construct c, int maker, ushort id)
    {
        if (maker >= c.PartCount || c.Parts[maker].Orders is not { Bill: false } q)
            return 0;
        var n = 0;
        for (var k = 0; k < q.Count; k++)
            if (q.Items[k].Chain == id)
                n += Math.Max(1, q.Items[k].Count - q.Items[k].Made);
        return n;
    }

    private static int Riding(ConstructWorld world, Construct c, in ChainEntry e)
    {
        var h = c.Parts[e.Dest].Store;
        var n = 0;
        for (var i = 0; i < c.ConveyedCount; i++)
            if (c.Conveyed[i].Dest == h && c.Conveyed[i].Tag == e.Id)
                n++;
        return n + ConstructLifters.AtPicks(world, c, e.Dest, e.Kind); // (and what waits at a lifter's pick point for it: lifters phase 5)
    }

    /// <summary>
    /// Folds into <paramref name="h"/> what terminal <paramref name="t"/>'s order <paramref name="id"/>'s chain has: each link's made, riding,
    /// claimed and maker; its makers into <paramref name="makers"/> (ConstructCraftingStall's look). Allocates nothing.
    /// </summary>
    public static uint StallFold(ConstructWorld world, Construct c, int t, ushort id, uint h, Span<ushort> makers, ref int mn)
    {
        for (var i = 0; i < world.ChainCount; i++)
        {
            ref readonly var e = ref world.Chains[i];
            if (e.Body != c.Id || e.Root != t || e.RootId != id || e.Dest >= c.PartCount)
                continue;
            h = (h ^ e.Id ^ (uint)e.Made << 16) * 16777619u;
            h = (h ^ e.Maker ^ (uint)e.Asked << 16) * 16777619u;
            h = (h ^ (uint)Riding(world, c, e) ^ (uint)world.Reserve.Held(c.Parts[e.Dest].Store, e.Id) << 16) * 16777619u;
            h = (h ^ (uint)QueuedCount(c, e.Maker, e.Id)) * 16777619u; // (a maker working down its line for the link)
            if (e.Maker < c.PartCount && mn < makers.Length)
                makers[mn++] = e.Maker;
        }
        return h;
    }

    /// <summary>An entry leaving: its unstarted work order leaves its maker's queue (a started one finishes its piece), its claims go.</summary>
    private static void Drop(ConstructWorld world, Construct c, in ChainEntry e)
    {
        if (e.Dest < c.PartCount && world.Reserve.Held(c.Parts[e.Dest].Store, e.Id) > 0)
        {
            world.Reserve.Release(world, c.Parts[e.Dest].Store, e.Id);
            world.CraftChanged(c);
        }
        if (e.Maker >= c.PartCount || c.Parts[e.Maker].Orders is not { Bill: false } q)
            return;
        var idle = world.StoreOf(c, e.Maker) is not { JobTicks: > 0 }; // (an Assembler's batch under way: its head is started)
        for (var k = q.Count - 1; k >= 0; k--)
            if (q.Items[k].Chain == e.Id && q.Items[k].Made == 0 && (k > 0 || idle)) // (a started head finishes its batch, and its piece goes to storage)
            {
                q.RemoveAt(k);
                world.OrdersChanged(c);
            }
    }

    /// <summary>
    /// The entry's lines leave its maker's queue: an unstarted one goes, a started one stops at what it made (a head under way finishes
    /// the piece it is making). Its claims stay: they are the destination's.
    /// </summary>
    private static void Unask(ConstructWorld world, Construct c, in ChainEntry e)
    {
        if (e.Maker >= c.PartCount || c.Parts[e.Maker].Orders is not { Bill: false } q)
            return;
        var md = c.DefOf(e.Maker);
        var idle = md.IsExtruder && !md.IsPanelFormer ? ConstructExtruder.ProductOf(c, e.Maker) < 0 // (an Extruder's JobTicks are millimetres not yet a step, often 0 mid-piece: the piece on its die says)
            : world.StoreOf(c, e.Maker) is not { JobTicks: > 0 };
        var changed = false;
        for (var k = q.Count - 1; k >= 0; k--)
        {
            ref var o = ref q.Items[k];
            if (o.Chain != e.Id)
                continue;
            var keep = o.Made + (k == 0 && !idle ? 1 : 0);
            if (keep == o.Made)
                q.RemoveAt(k); // (nothing under way: it is done with what it made)
            else if (keep < o.Count)
                o.Count = (ushort)keep;
            else
                continue;
            changed = true;
        }
        if (changed)
        {
            Console.WriteLine($"[chain] body {c.Id}: the {c.DefOf(e.Maker).Name} (part {e.Maker}) stops making {ConstructParts.Get(e.Kind)?.Name} for the {c.DefOf(e.Dest).Name} (part {e.Dest}): nothing leads from it there");
            q.Recount();
            world.OrdersChanged(c);
        }
    }

    private static void Remove(ConstructWorld world, int i)
    {
        world.ChainCount--;
        if (i < world.ChainCount)
            Array.Copy(world.Chains, i + 1, world.Chains, i, world.ChainCount - i);
        world.Chains[world.ChainCount] = default;
    }

    /// <summary>Server: terminal <paramref name="t"/>'s order cancelled: its entries (every level) go, their unstarted orders leave their makers.</summary>
    public static void Cancelled(ConstructWorld world, Construct c, int t, ushort id)
    {
        for (var i = world.ChainCount - 1; i >= 0; i--)
            if (world.Chains[i].Body == c.Id && world.Chains[i].Root == t && world.Chains[i].RootId == id)
            {
                Drop(world, c, world.Chains[i]);
                Remove(world, i);
            }
    }

    // ---- Riding and arriving ---------------------------------------------------------------------------------------------

    /// <summary>Still wanted from makers: asked, less arrived, riding and claimed from stock.</summary>
    private static bool Wants(ConstructWorld world, Construct c, in ChainEntry e) =>
        e.Made + Riding(world, c, e) + world.Reserve.Held(c.Parts[e.Dest].Store, e.Id) < e.Asked;

    /// <summary>The entry a piece of kind <paramref name="d"/> could serve at machine <paramref name="dest"/> (from <paramref name="maker"/> first): its id, or 0. Best rank first.</summary>
    public static ushort WantAt(ConstructWorld world, Construct c, int dest, ConstructPartDef d, int maker)
    {
        ushort any = 0;
        for (var i = 0; i < world.ChainCount; i++)
        {
            ref readonly var e = ref world.Chains[i];
            if (e.Body != c.Id || e.Dest != dest || e.Kind != d.Id || e.Maker == dest && maker == dest || !Wants(world, c, e))
                continue; // (a link made in place takes no piece off its own machine's out: ConstructAssembling.ToOwnHopper)
            if (maker < 0 || e.Maker == maker)
                return e.Id;
            if (any == 0)
                any = e.Id;
        }
        return any;
    }

    /// <summary>
    /// A machine's piece leaving it: the best-ranked open entry whose maker it is, of that kind, else 0; where it goes; and its root's
    /// age stamp (a terminal's own older order for the same kind from the same machine goes first: <see cref="ConstructLogistics.AtSource"/>).
    /// </summary>
    public static ushort FromMaker(ConstructWorld world, Construct c, int maker, ConstructPartDef d, out int dest, out uint stamp)
    {
        dest = -1;
        stamp = 0;
        for (var i = 0; i < world.ChainCount; i++)
        {
            ref readonly var e = ref world.Chains[i];
            if (e.Body == c.Id && e.Maker == maker && e.Dest != maker && e.Kind == d.Id && e.Dest < c.PartCount && Wants(world, c, e)) // (a link made in place never leaves: ConstructAssembling.ToOwnHopper)
            {
                dest = e.Dest;
                stamp = e.Stamp;
                return e.Id;
            }
        }
        return 0;
    }

    /// <summary>Is entry <paramref name="id"/> still open for machine <paramref name="dest"/>?</summary>
    public static bool Open(ConstructWorld world, Construct c, int dest, ushort id)
    {
        var i = Find(world, id);
        return i >= 0 && world.Chains[i].Body == c.Id && world.Chains[i].Dest == dest;
    }

    /// <summary>Server: a part arrived in machine <paramref name="dest"/>: it counts for its entry (the rider's tag), else the best-ranked open one there.</summary>
    public static void Arrived(ConstructWorld world, Construct c, int dest, ushort tag, ConstructPartDef d)
    {
        var at = tag != 0 ? Find(world, tag) : -1;
        if (at >= 0 && (world.Chains[at].Dest != dest || world.Chains[at].Body != c.Id))
            at = -1; // (a piece tagged for another machine that a plain conveyor brought here)
        for (var i = 0; i < world.ChainCount && at < 0; i++)
            if (world.Chains[i].Body == c.Id && world.Chains[i].Dest == dest && world.Chains[i].Kind == d.Id && world.Chains[i].Made < world.Chains[i].Asked)
                at = i;
        if (at >= 0)
            world.Chains[at].Made++;
    }

    // ---- What the player reads -------------------------------------------------------------------------------------------

    /// <summary>The order's row: the first link nobody makes, else "Gear Set 2/4 from the Assembler" for the first open one; null without entries.</summary>
    public static string? Note(ConstructWorld world, Construct c, int t, ushort id)
    {
        var first = -1;
        for (var i = 0; i < world.ChainCount; i++)
        {
            ref readonly var e = ref world.Chains[i];
            if (e.Body != c.Id || e.Root != t || e.RootId != id)
                continue;
            if (e.Maker == NoPart && e.Reason != "")
                return e.Reason;
            if (first < 0 && e.Depth == 1)
                first = i;
        }
        if (first < 0)
            return null;
        ref var f = ref world.Chains[first];
        // (run 7: a maker or its machine held off by a wire into Run, a line console stopped, said nothing on the row: the player saw only "0/1")
        var held = f.Maker != NoPart && f.Maker < c.PartCount && ConstructExtruder.RunHeld(c, f.Maker) ? f.Maker : f.Dest < c.PartCount && ConstructExtruder.RunHeld(c, f.Dest) ? f.Dest : -1;
        var key = ((uint)f.Kind * 31 + f.Made) * 65599u ^ (uint)f.Asked << 16 ^ f.Maker ^ (uint)c.StructStamp * 2654435761u ^ (uint)(held + 1) << 24; // (the note is made again only when one of these changes: phase 5; the links too, for the short line's warning)
        if (f.NoteText == null || f.NoteKey != key)
        {
            var end = f.Maker == NoPart || f.Maker == f.Dest || f.Dest >= c.PartCount ? -1 : EndsShort(c, f.Maker, f.Dest); // (made in place: it never leaves)
            (f.NoteText, f.NoteKey) = ($"{ConstructParts.Get(f.Kind)?.Name} {f.Made}/{f.Asked} {(f.Maker == NoPart ? "from stock" : $"from the {c.DefOf(f.Maker).Name}")}{(held >= 0 ? $"; the {c.DefOf(held).Name} is held off: press Start on its line console" : "")}{(end >= 0 ? "; " + NoWayText(c, end, f.Dest) : "")}", key);
        }
        return f.NoteText;
    }

    /// <summary>
    /// The order's chain as lines for its Orders row (made on the server, sent in <see cref="CBodyKind.Craft"/>): its links in tree order,
    /// at most <see cref="MaxLines"/>; how many more there are.
    /// </summary>
    public static int Lines(ConstructWorld world, Construct c, int t, ushort id, Span<ChainLine> into, out int more)
    {
        more = 0;
        var n = 0;
        Walk(world, c, t, id, 0, into, ref n, ref more);
        return n;
    }

    private static void Walk(ConstructWorld world, Construct c, int t, ushort id, ushort parent, Span<ChainLine> into, ref int n, ref int more)
    {
        for (var i = 0; i < world.ChainCount; i++)
        {
            ref readonly var e = ref world.Chains[i];
            if (e.Body != c.Id || e.Root != t || e.RootId != id || e.Parent != parent || (parent == 0 && e.Depth != 1))
                continue;
            if (n >= into.Length)
            {
                more++;
                continue;
            }
            var held = world.Reserve.Held(c.Parts[e.Dest].Store, e.Id);
            into[n++] = new ChainLine
            {
                Depth = e.Depth, Kind = e.Kind, Made = e.Made, Asked = e.Asked, Maker = e.Maker, Dest = e.Dest, Stock = (ushort)Math.Min(held, ushort.MaxValue),
                Reason = e.Maker == NoPart ? e.Reason : "",
            };
            if (e.Depth < MaxDepth + 1)
                Walk(world, c, t, id, e.Id, into, ref n, ref more);
        }
    }

    /// <summary>A chain line's text, the same on both peers: "Gear Set 1/4 - Assembler making", "Gear Set 0/2 - from stock (2 claimed)".</summary>
    public static string LineText(Construct c, in ChainLine l)
    {
        var name = ConstructParts.Get(l.Kind)?.Name ?? "part";
        var pad = new string(' ', 2 * l.Depth);
        if (l.Maker == NoPart && l.Reason != "")
            return $"{pad}{name} x{l.Asked} - {l.Reason}";
        var by = l.Maker != NoPart && l.Maker < c.PartCount ? $"the {c.DefOf(l.Maker).Name} makes it" : "from stock";
        var stock = l.Stock > 0 && l.Maker != NoPart ? $", {l.Stock} from stock" : l.Stock > 0 ? $" ({l.Stock} claimed)" : "";
        return $"{pad}{name} {l.Made}/{l.Asked} - {by}{stock}";
    }

    // ---- Saves (the LOGI block's second and third parts) -----------------------------------------------------------------

    public static ChainEntry[]? Snapshot(ConstructWorld world, Construct c)
    {
        var n = 0;
        for (var i = 0; i < world.ChainCount; i++)
            if (world.Chains[i].Body == c.Id)
                n++;
        if (n == 0)
            return null;
        var list = new ChainEntry[n];
        n = 0;
        for (var i = 0; i < world.ChainCount; i++)
            if (world.Chains[i].Body == c.Id)
                list[n++] = world.Chains[i];
        return list;
    }

    /// <summary>A loaded body's entries into this world (their ids kept: riders carry them), and their makers' orders marked again.</summary>
    public static void Apply(ConstructWorld world, Construct c, ChainEntry[] list)
    {
        foreach (var e0 in list)
        {
            var e = e0 with { Body = c.Id, Reason = "", Born = 0, Depth = Math.Max((byte)1, e0.Depth), Class = e0.Class == 0 && e0.Stamp == 0 ? ClassNormal : e0.Class };
            if (world.ChainCount >= MaxEntries || e.Dest >= c.PartCount || e.Root >= c.PartCount)
                continue;
            if (((ChainFlags)e.Flags & ChainFlags.Blocked) != 0)
                e.Reason = BlockedText(e.Flags, ConstructParts.Get(e.Kind)?.Name ?? "part");
            if (e.Maker != NoPart && (e.Maker >= c.PartCount || c.Parts[e.Maker].Orders is not { Bill: false } q || !Mark(q, e)))
                e.Maker = NoPart; // (asked again at the next step)
            Insert(world, e);
            if (e.Id >= world.NextChainId)
                world.NextChainId = (ushort)(e.Id + 1 == 0 ? 1 : e.Id + 1);
            if (e.Stamp >= world.OrderStamp)
                world.OrderStamp = e.Stamp + 1;
        }
    }

    /// <summary>The maker's first unmarked order of the entry's kind takes its mark (a loaded queue is not asked for twice).</summary>
    private static bool Mark(OrderList q, in ChainEntry e)
    {
        for (var k = 0; k < q.Count; k++)
            if ((q.Items[k].Chain == 0 || q.Items[k].Chain == e.Id) && (q.Items[k].Part == e.Kind || q.Items[k].Part == ConstructParts.None && ConstructCrafting.DefOf(q.Items[k])?.Id == e.Kind)) // (a press's blank by its key, a pressed part by its name: Press phase 4)
            {
                q.Items[k].Chain = e.Id;
                q.Items[k].Rank = IsStock(e) ? (byte)1 : (byte)(e.Class + 2); // (its rank in the queue comes back with the link: phase 5)
                return true;
            }
        return false;
    }
}

/// <summary>One chain line under an order's row (both peers: the server makes them, <see cref="CBodyKind.Craft"/> carries them).</summary>
public struct ChainLine
{
    public byte Depth;
    public ushort Kind, Made, Asked, Maker, Dest, Stock;
    public string Reason;

    public readonly bool Same(in ChainLine o) =>
        Depth == o.Depth && Kind == o.Kind && Made == o.Made && Asked == o.Asked && Maker == o.Maker && Dest == o.Dest && Stock == o.Stock && Reason == o.Reason;
}

public sealed partial class ConstructWorld
{
    public readonly ChainEntry[] Chains = new ChainEntry[ConstructLogisticsPlan.MaxEntries]; // chained orders' links (server), in rank order
    public int ChainCount;
    public ushort NextChainId = 1;
    public ushort ChainStepNo = 1; // the plan's step count (an entry's Born)
    public uint OrderStamp = 1; // the next root's age stamp (server)
}
