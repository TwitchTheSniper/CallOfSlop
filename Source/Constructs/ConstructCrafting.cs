using System.Numerics;

namespace CallOfSlop;

/// <summary>Where a Crafting Terminal's order stands (on the wire: a byte; new ones at the end).</summary>
public enum CraftState : byte
{
    Waiting, // nothing claimed or asked yet
    Fetching, // claimed in a store, leaving it for the tray
    Queued, // asked of a machine
    Riding, // every part is on its way
    InTray, // all of it is in the tray
    Collect, // claimed in a store with no route to the tray: the player collects it there
    Held, // can't go on: the note says why
}

/// <summary>One request at a Crafting Terminal: what, how many, and how far it has come.</summary>
public struct CraftOrder
{
    public WorkOrder What; // a catalogue part or a piece's key, and the count asked (Made unused)
    public ushort Id; // its number at this terminal (never 0)
    public ushort Got; // in the tray (or collected by hand from a store with no route)
    public ushort Sent; // left a store, riding to the tray
    public ushort Asked; // asked of machines and not seen yet
    public CraftState State;
    public ushort Where; // the part it waits on (a store or a machine of this body; 0xFFFF: none)
    public string Note; // Held: why
    public ushort Age; // steps since it was done (server)
    public bool Cancelled; // server: cancelled with parts already riding: they arrive anyway, and it asks for nothing more
    public bool Split; // server: shared over its station's lines (SplitAsk): asked of every machine holding a share, not only Where (AskedAt); not saved
    public bool Loose; // server: a machine with no conveyor dropped its parts beside itself, and they counted there (MadeLoose)
    public ushort Def; // server: the kind's id here (a run-time piece's is this machine's own); None until worked out
    public byte Lost; // server: why a part for it last went to storage instead (a LogiReason; its row says so until it is done)
    public uint Stamp; // server: its age (ConstructWorld.OrderStamp when first stepped): roots compete by class, then age (not saved: stamped again in order)
    public ChainLine[]? Lines; // its chained inputs' lines (both peers: made on the server when they change, sent in CBodyKind.Craft)
    public byte LinesMore; // ...and how many more links than the lines show
    public uint StallKey; // server: what the order and its chain had made and had coming at the last stall look (ConstructCraftingStall); not saved
    public ushort StallSteps; // server: terminal steps since that changed while it waits queued at makers
    public byte Reasks; // server: how many times a stall took its asks back and asked again (since a part last came: ReaskGot)
    public ushort ReaskGot; // server: Got when its re-asks were last counted from
    public ushort Avoid; // server: a maker (part + 1; 0 none) its last re-ask passes over, the one it stalled at
    public bool GaveUp; // server: stalled after every re-ask: its station says it is stuck

    public readonly int Left => Math.Max(0, What.Count - Got);
    public readonly bool Done => Got >= What.Count;
}

/// <summary>A Crafting Terminal's open requests, on its part (<see cref="CPart.Craft"/>), so they move with it.</summary>
public sealed class CraftList
{
    public CraftOrder[] Items = new CraftOrder[ConstructCrafting.MaxOrders];
    public int Count;
    public ushort NextId = 1;

    public int Find(ushort id)
    {
        for (var k = 0; k < Count; k++)
            if (Items[k].Id == id)
                return k;
        return -1;
    }

    public void RemoveAt(int k)
    {
        Array.Copy(Items, k + 1, Items, k, Count - k - 1);
        Count--;
    }
}

/// <summary>What a Crafting Terminal is connected to, worked out when its body's links change (<see cref="ConstructCrafting.NetOf"/>).</summary>
public sealed class CraftNet
{
    public const int MaxMachines = 64, MaxStores = 128, MaxRefiners = 32, MaxSeen = 512; // (2026-11-28: Works II's main station reached 64 stores and 16 refiners and dropped the rest)

    public uint Key; // the body's links as they were (0: never worked out)
    public readonly int[] Machines = new int[MaxMachines]; // parts that take orders
    public readonly bool[] MachineWay = new bool[MaxMachines]; // ...whether its output has a way to the tray (RouteTo), worked out with the net
    public int MachineN;
    public readonly int[] Stores = new int[MaxStores]; // parts that hold stock (racks, shelves, chests, volumes, bins)
    public readonly short[] Via = new short[MaxStores]; // ...how a part leaves it for the tray: a conveyor's index, -2 a chute, -1 no route
    public int StoreN;
    public readonly int[] Refiners = new int[MaxRefiners];
    public int RefinerN;
    public int Consoles;
}

/// <summary>A Building Station's "Line split" (<see cref="CfgKey.LineSplit"/>): how its orders are shared over alike machines on its lines (ConstructCrafting.SplitAsk).</summary>
public enum LineSplit : byte { Share, Whole, First }

/// <summary>A row of a terminal's list: something its network holds or can make.</summary>
public sealed class CraftRow
{
    public WorkOrder What; // Count 1
    public ConstructPartDef? Def; // the part (a piece: its run-time def once one exists here)
    public string Name = "";
    public int Stock; // in linked stores, unreserved
    public byte Make; // 0: nobody makes it; 1: now; 2: through a chain; 3: later (inputs missing)
    public string Missing = ""; // 2, 3: what is missing
    public int Machine = -1; // the machine that would make it
    public AssembleRecipe? Recipe;
}

/// <summary>
/// The Crafting Terminal (docs/sandbox/constructs/production.md "Crafting terminal"): a desk whose list is everything its network
/// holds or can make, and whose orders fetch unreserved stock from linked stores first (<see cref="ConstructReserve"/>), then
/// ask the linked machines for the rest (<see cref="WorkOrders"/>); the parts come to its tray, which is a Piece Rack's hold.
/// The network: everything joined to the terminal by intact conveyors and chutes, either way round, and the machines of every
/// Line Console wired into its Orders port. The list is worked out on either peer from stores, links and queues; the server
/// alone places, steps and cancels orders. Nothing runs per tick: a 2 Hz step walks only bodies with open orders.
/// </summary>
public static class ConstructCrafting
{
    public const int MaxOrders = 96; // open requests a terminal (32 until 2026-11-23: a station ordering in batches keeps many open, one a kind)
    public const string HeldEarly = "held in a holding bay until the build nears its step";
    public const int StepEvery = 30; // ticks between steps (2 Hz)
    public const int DoneSteps = 120; // a finished order stays listed this long (60 s)
    private const ushort NoPart = ushort.MaxValue;

    // ---- The network -----------------------------------------------------------------------------------------------------

    /// <summary>A hash of what the network follows from: the body's links, their ends' kinds, its joined parts and the terminal's place.</summary>
    private static uint KeyOf(Construct c, int t)
    {
        // (Not the part count: a piece an Extruder makes or hands on comes or goes at the end of the parts, joined by no link, and the
        // Zero Day works' station built its network again for each, 4 ms a look, 2026-11-24. A part that goes from the middle moves the
        // links' indices, and a part swapped in place changes a link end's def, which are hashed.)
        var joined = c.JoinedKey(); // (a pad's tiles: which tile owns a link's end)
        var h = (2166136261u ^ (uint)t ^ (uint)joined ^ (uint)(joined >> 32)) * 16777619u;
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref readonly var r = ref c.Routes[k];
            if (r.Type is not (RouteType.Conveyor or RouteType.Chute or RouteType.Belt or RouteType.Data))
                continue;
            h = (h ^ (uint)r.Type) * 16777619u;
            h = (h ^ (r.Type == RouteType.Conveyor ? (uint)MachineBlocks.Owner(c, r.Source) : r.Source)) * 16777619u; // (an Out Table's machine: it changes as the table is welded on or off)
            h = (h ^ r.To) * 16777619u;
            h = (h ^ (r.FedEnd ? 1u : 0u)) * 16777619u;
            if (r.Source < c.PartCount && r.To < c.PartCount)
                h = (h ^ c.Parts[r.Source].Def ^ (uint)c.Parts[r.To].Def << 16) * 16777619u;
        }
        if (ConstructLifters.HasLifter(c))
            h = (h ^ (uint)ConstructLogistics.Map(c).LiftHash) * 16777619u; // (a lifter's edges join machines too: lifters phase 5)
        return h == 0 ? 1 : h;
    }

    /// <summary>The terminal's network, from its cache when the body's links are as they were. Either peer. Allocates the first time only.</summary>
    public static CraftNet NetOf(ConstructWorld world, Construct c, int t)
    {
        var handle = c.Parts[t].Store;
        if (!world.CraftNets.TryGetValue(handle, out var net))
            world.CraftNets[handle] = net = new CraftNet();
        var key = KeyOf(c, t);
        if (net.Key == key)
            return net;
        net.Key = key;
        Build(c, t, net);
        return net;
    }

    private static bool IsStore(ConstructPartDef d) =>
        d.Role == PartRole.Storage && (!d.IsCraftTerminal || d.LinkKind == LinkKind.Dock) && !d.IsAssembler && !d.IsRefiner && !d.IsExtruder && !d.IsPress && !d.IsBeacon && !d.IsTerminal && !d.IsGunBench
        && !d.IsRecycler && !d.IsGatherer; // (a Cargo Dock's hold is the network's stock: what ships bring is fetched from it)

    private static void Build(Construct c, int t, CraftNet net)
    {
        net.MachineN = net.StoreN = net.RefinerN = net.Consoles = 0;
        Span<int> seen = stackalloc int[CraftNet.MaxSeen];
        var n = 0;
        seen[n++] = t;
        // The Line Consoles wired into its Orders port bring their machines.
        Span<int> line = stackalloc int[32];
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref readonly var r = ref c.Routes[k];
            if (r.Type != RouteType.Data || r.To != t || !r.FedEnd || r.Source >= c.PartCount || !ProductionLines.IsConsole(c.DefOf(r.Source)))
                continue;
            net.Consoles++;
            var m = ProductionLines.Machines(c, r.Source, line);
            for (var j = 0; j < m; j++)
                if (n < seen.Length && !seen[..n].Contains(line[j]))
                    seen[n++] = line[j];
        }
        // Then everything joined by intact conveyors and chutes, either way round.
        for (var q = 0; q < n; q++)
        {
            var at = seen[q];
            for (var k = 0; k < c.RouteCount; k++)
            {
                ref readonly var r = ref c.Routes[k];
                if (r.Type is not (RouteType.Conveyor or RouteType.Chute or RouteType.Belt) || !r.FedEnd || r.Source >= c.PartCount || r.To >= c.PartCount)
                    continue;
                var from = r.Type == RouteType.Conveyor ? MachineBlocks.Owner(c, r.Source) : r.Source; // (off an Out Table: its machine's)
                var other = from == at ? r.To : r.To == at ? from : -1;
                if (other >= 0 && n < seen.Length && !seen[..n].Contains(other))
                    seen[n++] = other;
            }
            n = ConstructLifters.Joined(c, at, seen, n); // (and what a lifter carries between: lifters phase 5)
        }
        var full = false;
        for (var q = 1; q < n; q++)
        {
            var d = c.DefOf(seen[q]);
            if (WorkOrders.TakesOrders(d))
            {
                if (net.MachineN < CraftNet.MaxMachines)
                {
                    net.MachineWay[net.MachineN] = RouteTo(c, seen[q], t) != -1;
                    net.Machines[net.MachineN++] = seen[q];
                }
                else
                    full = true;
            }
            else if (d.IsRefiner)
            {
                if (net.RefinerN < CraftNet.MaxRefiners)
                    net.Refiners[net.RefinerN++] = seen[q];
                else
                    full = true;
            }
            else if (IsStore(d) && c.Parts[seen[q]].Store != 0 && net.StoreN < CraftNet.MaxStores && !ConstructLifters.LiftOnly(c, seen[q]))
            {
                var sq = ConstructPads.Owner(c, seen[q]); // (a Pad Tile: its pad, the owner tile's store; listed once)
                if (Array.IndexOf(net.Stores, sq, 0, net.StoreN) >= 0)
                    continue;
                net.Via[net.StoreN] = RouteTo(c, seen[q], t);
                net.Stores[net.StoreN++] = sq;
            }
            else if (IsStore(d) && c.Parts[seen[q]].Store != 0 && net.StoreN >= CraftNet.MaxStores)
                full = true;
        }
        if (full || n >= seen.Length)
            Console.WriteLine($"[crafting] body {c.Id} terminal {t}: its network is past a limit ({n}/{CraftNet.MaxSeen} parts walked, {net.MachineN}/{CraftNet.MaxMachines} machines, {net.StoreN}/{CraftNet.MaxStores} stores, {net.RefinerN}/{CraftNet.MaxRefiners} refiners): the rest are left out");
    }

    /// <summary>How a part leaves store <paramref name="s"/> for terminal <paramref name="t"/>: its conveyor (through joins), -2 a chute straight in, -1 none.</summary>
    internal static short RouteTo(Construct c, int s, int t)
    {
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref readonly var r = ref c.Routes[k];
            if (r.Source != s && (r.Type != RouteType.Conveyor || MachineBlocks.Owner(c, r.Source) != s) || !r.FedEnd)
                continue;
            if (r.Type == RouteType.Chute && r.To == t)
                return -2;
            if (r.Type != RouteType.Conveyor)
                continue;
            int to = r.To;
            for (var hop = 0; hop < 8 && to != t; hop++)
            {
                if (to < c.PartCount && c.DefOf(to).IsRouter && (ConstructLogistics.Reaches(c, to, t) || RouterToPad(c, to, t)))
                {
                    to = t; // (a Router sends a fetched piece on to its tray: ConstructLogistics)
                    break;
                }
                if (OnOwnPad(c, to, t))
                {
                    to = t; // (a station with no hold: its pieces ride to its pick pads, and its rovers take them there)
                    break;
                }
                // Through a join (one conveyor out); a splitter sends pieces in turn, so it is no route.
                var next = -1;
                var outs = 0;
                for (var j = 0; j < c.RouteCount; j++)
                    if (c.Routes[j].Type == RouteType.Conveyor && c.Routes[j].Source == to && c.Routes[j].FedEnd)
                    {
                        outs++;
                        next = c.Routes[j].To;
                    }
                if (outs != 1 || to >= c.PartCount || !c.DefOf(to).IsConveyorJunction)
                    break;
                to = next;
            }
            if (to == t)
                return (short)k;
        }
        return -1;
    }

    /// <summary>Is part <paramref name="to"/> a tile of station <paramref name="t"/>'s own pick pads, the station having no hold (StationNoHold)?</summary>
    private static bool OnOwnPad(Construct c, int to, int t) =>
        to < c.PartCount && t < c.PartCount && c.DefOf(t).StationNoHold && c.DefOf(to).IsLayDownPad && ConstructStation.IsOwnPad(c, t, ConstructPads.Owner(c, to));

    /// <summary>Has Router <paramref name="router"/> a way onto one of station <paramref name="t"/>'s own pick pads (a station with no hold)?</summary>
    private static bool RouterToPad(Construct c, int router, int t)
    {
        if (!c.DefOf(t).StationNoHold)
            return false;
        for (var j = 0; j < c.RouteCount; j++)
            if (c.Routes[j].Type == RouteType.Conveyor && c.Routes[j].To < c.PartCount && OnOwnPad(c, c.Routes[j].To, t) && ConstructLogistics.Reaches(c, router, c.Routes[j].To))
                return true;
        return false;
    }

    /// <summary>"3 machines, 5 stores" (and its consoles): what the terminal sees, for its look line.</summary>
    public static string Sees(CraftNet net)
    {
        var s = $"{net.MachineN} machine{(net.MachineN == 1 ? "" : "s")}, {net.StoreN} store{(net.StoreN == 1 ? "" : "s")}";
        return net.Consoles > 0 ? $"{s}, {net.Consoles} console{(net.Consoles == 1 ? "" : "s")}" : s;
    }

    /// <summary>The terminal's look line: what it sees, its tray and its open orders.</summary>
    public static string Look(ConstructWorld world, Construct c, int t, CStore st, bool near)
    {
        var d = c.DefOf(t);
        if (d.IsBuildStation)
            return ConstructStation.Look(world, c, t, st, near);
        var net = NetOf(world, c, t);
        var sb = new System.Text.StringBuilder(d.Name).Append(": ").Append(Sees(net));
        if (net.MachineN + net.StoreN == 0)
            sb.Append(" (link conveyors or chutes to it, or a Line Console's wire into Orders)");
        sb.Append(" - tray ").Append(st.ItemCount == 0 ? "empty" : $"{st.ItemCount} part{(st.ItemCount == 1 ? "" : "s")}");
        if (c.Parts[t].Craft is { Count: > 0 } q)
            sb.Append($", {q.Count} order{(q.Count == 1 ? "" : "s")}");
        if (near)
            sb.Append(st.ItemCount > 0 ? $" - {SandboxKeys.Use} on the tray: take a part - {SandboxKeys.Use} on the screen: order" : $" - {SandboxKeys.Use}: order a part");
        return sb.ToString();
    }

    // ---- Stock -----------------------------------------------------------------------------------------------------------

    /// <summary>How many of a kind a store holds (a rack's or a volume's kinds, a shelf's slots).</summary>
    public static int Holds(CStore st, ushort def)
    {
        var n = 0;
        for (var k = 0; k < st.KindN; k++)
            if (st.KindDef![k] == def)
                n += st.KindCount![k];
        for (var k = 0; k < st.SlotCount; k++)
            if (st.Def[k] == def)
                n += st.Count[k];
        return n;
    }

    /// <summary>A kind in a store that nobody has claimed.</summary>
    public static int Available(ConstructWorld world, CStore st, ushort def) => Math.Max(0, Holds(st, def) - world.Reserve.Reserved(st.Handle, def));

    /// <summary>Unreserved stock of a kind across the network.</summary>
    public static int Stock(ConstructWorld world, Construct c, CraftNet net, ushort def)
    {
        var n = 0;
        for (var i = 0; i < net.StoreN; i++)
            if (world.StoreOf(c, net.Stores[i]) is { } st)
                n += Available(world, st, def);
        return n;
    }

    /// <summary>A loose material across the network's bins, and in machine <paramref name="m"/>'s own input (-1: none).</summary>
    public static int Bulk(ConstructWorld world, Construct c, CraftNet net, byte material, int m)
    {
        var n = 0;
        for (var i = 0; i < net.StoreN; i++)
            if (world.StoreOf(c, net.Stores[i]) is { Amount: > 0 } st && st.Material == material)
                n += st.Amount;
        if (m >= 0 && world.StoreOf(c, m) is { } ms)
            n += c.DefOf(m).IsAssembler ? ms.MixOf(material) : ms.Material == material ? ms.Amount : 0;
        return n;
    }

    internal static bool TakeOne(ConstructWorld world, Construct c, int part, CStore st, ConstructPartDef d)
    {
        var sd = c.DefOf(part);
        if (sd.IsPieceRack)
        {
            ConstructRackPack.Ensure(ConstructPads.RackDef(c, part), st);
            return ConstructRackPack.LastOf(st, (ushort)d.Id, out var slab, out var lane) && world.RackTakeAt(c, part, slab, lane) != null;
        }
        if (sd.IsVolumeStore)
            return world.TakePart(c, part, (ushort)d.Id) != null;
        return SlotStore.Instance.TakePart(world, c, part, d);
    }

    /// <summary>An order's kind as a def here (a piece's def is made the first time its key is asked for), or null.</summary>
    public static ConstructPartDef? DefOf(in WorkOrder o) => o.Name != null ? (o.IsSkin ? BakeKits.SkinDef(o) : HullLoft.IsFormedName(o.Name) || HullLoft.IsCutName(o.Name) ? ConstructParts.Find(o.Name) : Pressed.IsName(o.Name) ? Pressed.Parse(o.Name) : o.IsMade ? ConstructParts.Get(o.Part) ?? AssembledParts.Def(o.Name) : o.IsSub ? BakedParts.Parse(o.Name) : null) : o.IsPiece ? Extrusion.Def(o.Key) : ConstructParts.Get(o.Part);

    /// <summary>"Gear Set", "L-angle 0.2 x 0.2 m, 1 m, metal".</summary>
    public static string NameOf(in WorkOrder o)
    {
        if (o.Name != null)
            return Pressed.IsName(o.Name) ? Pressed.Label(o.Name) : o.IsMade ? o.Name : o.IsSub ? "sub-assembly " + o.Name : o.IsSkin ? "baked " + HullLoft.PanelLabel(BakeKits.SkinKey(o.Name)!) : HullLoft.PanelLabel(o.Name);
        if (!o.IsPiece)
            return ConstructParts.Get(o.Part)?.Name ?? "part";
        var k = o.Key;
        var mat = RecyclingTable.Current.NameOf(k.Material);
        return k.Shape == ExShape.Wheel ? $"{Extrusion.Label(k)}, {mat}" : $"{Extrusion.Label(k)}, {k.L / 100f:0.##} m, {mat}";
    }

    // ---- The list (either peer) ------------------------------------------------------------------------------------------

    private static readonly int[] StdProfiles = [0, 3, 4, 6]; // solid bar, hollow box, I-beam, L-angle
    private static readonly ushort[] StdSizes = [10, 20], StdLengths = [100, 200, 400];

    /// <summary>
    /// The terminal's list: what its stores hold unreserved, every recipe its Assemblers' families make, a few standard sizes
    /// from each Extruder in the material it is fed and each Wheel Former's first wheel. Made when a panel asks (it allocates
    /// its rows and texts: never in a step).
    /// </summary>
    public static void Catalogue(ConstructWorld world, Construct c, int t, List<CraftRow> rows)
    {
        rows.Clear();
        var net = NetOf(world, c, t);
        var byKey = new Dictionary<(ushort, ExtrusionKey, string?), CraftRow>();
        CraftRow Row(in WorkOrder what, ConstructPartDef? d)
        {
            var key = (what.Part, what.IsPiece ? what.Key : default, what.Name);
            if (!byKey.TryGetValue(key, out var row))
            {
                byKey[key] = row = new CraftRow { What = what with { Count = 1, Made = 0 }, Def = d, Name = NameOf(what) };
                rows.Add(row);
            }
            return row;
        }
        // What is on the shelves.
        for (var i = 0; i < net.StoreN; i++)
        {
            if (world.StoreOf(c, net.Stores[i]) is not { } st)
                continue;
            void Kind(ushort def)
            {
                if (ConstructParts.Get(def) is not { } d)
                    return;
                var named = Extrusion.IsRuntimeId(def) && d.ExKey.W == 0;
                var pressed = named && Pressed.IsName(d.Name) ? WorkOrders.PressedOrder(d.Name, 1) : named && AssembledParts.IsName(d.Name) ? AssembledParts.Order(d.Name, 1) : null; // (a pressed part in stock: listed by its key, Press phase 4; a rack or a design too)
                if (named && !HullLoft.IsFormedName(d.Name) && !HullLoft.IsCutName(d.Name) && pressed == null)
                    return; // (another named run-time part: nothing here orders those)
                var what = pressed ?? (named ? ConstructPanelFormer.Order(d.Name, 1) : Extrusion.IsRuntimeId(def) ? new WorkOrder { Key = d.ExKey, Part = ConstructParts.None } : new WorkOrder { Part = def });
                var row = Row(what, d);
                row.Def ??= d;
                row.Stock = Stock(world, c, net, def); // (the whole network's, so a kind in two stores isn't added twice)
            }
            for (var k = 0; k < st.KindN; k++)
                Kind(st.KindDef![k]);
            for (var k = 0; k < st.SlotCount; k++)
                if (st.Def[k] != ConstructParts.None)
                    Kind(st.Def[k]);
        }
        // What the machines make.
        var names = RecyclingTable.Current;
        for (var i = 0; i < net.MachineN; i++)
        {
            var m = net.Machines[i];
            var md = c.DefOf(m);
            if (md.IsAssembler)
            {
                foreach (var r in AssemblingTable.Current.ByMachine[md.AsmMachine])
                {
                    if (r.Pressed || r.MinTier > md.Tier || BakeKits.AssemblerRefuses(world, c, r.Output) || !ConstructAssembling.Takes(c, m, r))
                        continue; // (a block Assembler lists only what its modules and bed build: WorkOrders refuses the rest)
                    var row = Row(new WorkOrder { Part = (ushort)r.Output.Id }, r.Output);
                    if (row.Make == 1)
                        continue;
                    var missing = Missing(world, c, net, m, r, out var chain);
                    var make = (byte)(missing.Length == 0 ? 1 : chain ? 2 : 3);
                    if (row.Make == 0 || make < row.Make)
                    {
                        row.Make = make;
                        row.Missing = missing;
                        row.Machine = m;
                        row.Recipe = r;
                    }
                }
                continue;
            }
            if (md.IsPress)
            {
                // A Press (Press phase 4): its fitted die's presets, by their catalogue parts, and those of every die it can swap to from a
                // Die Rack chuted into it (PressDieSwap.cs). Parts "to size" come by bills and blueprints.
                var fitted = ConstructPress.SizedDieOf(PressTable.Current, c, m);
                foreach (var die in PressTable.Current.Dies)
                {
                    if (!ReferenceEquals(die, fitted) && !ConstructPress.DieRackOf(world, c, m, die, out _, out _))
                        continue;
                    foreach (var pr in die.Presets)
                    {
                        var what = new WorkOrder { Part = (ushort)pr.Part.Id, Count = 1 };
                        if (WorkOrders.Refusal(world, c, m, what) != null)
                            continue;
                        var row = Row(what, pr.Part);
                        if (row.Make == 1)
                            continue;
                        var missing = PressMissing(world, c, net, m, pr.Pattern, pr.Blank, out var chain);
                        var make = (byte)(missing.Length == 0 ? 1 : chain ? 2 : 3);
                        if (row.Make == 0 || make < row.Make)
                        {
                            row.Make = make;
                            row.Missing = missing;
                            row.Machine = m;
                            row.Recipe = null;
                        }
                    }
                }
                continue;
            }
            var st = world.StoreOf(c, m);
            var fed = st is { Amount: > 0 };
            var mat = fed ? st!.Material : FirstMaterial(md);
            var loose = md.IsExtruder ? LooseRefusal(world, c, m) : null; // (a piece it drops loose never reaches a tray: the row says so and Place refuses it)
            if (md.IsLaserCutter)
            {
                // A Laser Cutter (laser cutter phase 4): the world's cut designs it takes; now when the blank is in linked stock or on its
                // bed, through a chain when a linked machine makes the blank.
                foreach (var dsg in world.Designs)
                {
                    if (!HullLoft.IsCutName(dsg.Key))
                        continue;
                    var what = ConstructPanelFormer.Order(dsg.Key, 1);
                    if (WorkOrders.Refusal(world, c, m, what) != null || ConstructLaserCutter.JobOf(dsg.Key) is not { } job || ConstructParts.Find(dsg.Key) is not { } cd)
                        continue;
                    var row = Row(what, cd);
                    row.Name = $"{dsg.Name} ({HullLoft.PanelLabel(dsg.Key)})";
                    if (row.Make == 1)
                        continue;
                    var make = CutterMissing(world, c, net, m, job, out var missing);
                    if (row.Make == 0 || make < row.Make)
                    {
                        row.Make = make;
                        row.Missing = missing;
                        row.Machine = m;
                        row.Recipe = null;
                    }
                }
                continue;
            }
            if (md.IsPanelFormer)
            {
                // A Panel Former: each preset at its own size and the world's shared designs, in steel (it has no stock: a blank a panel).
                var sheet = "steel";
                void Panel(string name, string label)
                {
                    var what = ConstructPanelFormer.Order(name, 1);
                    if (ConstructParts.Find(name) is not { } pd || WorkOrders.Refusal(world, c, m, what) != null)
                        return;
                    var row = Row(what, pd);
                    if (label.Length > 0)
                        row.Name = label;
                    if (row.Make == 1)
                        return;
                    row.Machine = m;
                    row.Make = (byte)(Bulk(world, c, net, what.Key.Material, -1) > 0 ? 2 : 3); // (its blank is made of that material by an Extruder)
                    row.Missing = $"needs a {ConstructPanelFormer.BlankText(pd)}";
                    if (ConstructLogisticsPlan.TooWideRow(c, net, pd, what.Key.Material, m) is { } wide)
                        row.Missing = row.Missing + " - " + wide; // (warned before the order, not only after)
                }
                for (var k = 0; k < HullLoft.PanelPresets.Length; k++)
                    Panel(HullLoft.PanelKey(HullLoft.PanelDefault(k, sheet)), "");
                foreach (var dsg in world.Designs)
                    Panel(dsg.Key, $"{dsg.Name} ({HullLoft.PanelLabel(dsg.Key)})");
                continue;
            }
            void Piece(in ExtrusionKey key)
            {
                var what = new WorkOrder { Key = key, Part = ConstructParts.None, Count = 1 };
                if (WorkOrders.Refusal(world, c, m, what) != null)
                    return;
                var row = Row(what, null);
                if (row.Make == 1)
                    return;
                row.Machine = m;
                row.Make = (byte)(loose != null ? 3 : fed ? 1 : Bulk(world, c, net, mat, -1) > 0 ? 2 : 3);
                row.Missing = loose ?? (fed ? "" : row.Make == 2 ? $"the {md.Name} needs {names.NameOf(mat)}: a linked bin holds some" : $"needs {names.NameOf(mat)} in the {md.Name}");
            }
            if (WorkOrders.IsWholeFormer(md))
            {
                // A Fan or an Airframe Former (formers' work orders): each catalogue part that is its preset and that it takes, as a press
                // lists its die's presets; its own run-time pieces come by bills and blueprints.
                foreach (var (pname, _) in ExtrusionTable.Current.Presets)
                {
                    if (ConstructParts.Find(pname) is not { } pp || FormerPresets.KeyOf(pp) is not { } pk)
                        continue;
                    var what = new WorkOrder { Part = (ushort)pp.Id, Count = 1 };
                    if (WorkOrders.Refusal(world, c, m, what) != null)
                        continue;
                    var row = Row(what, pp);
                    if (row.Make == 1)
                        continue;
                    var make = (byte)(loose != null ? 3 : fed ? 1 : Bulk(world, c, net, pk.Material, -1) > 0 ? 2 : 3);
                    if (row.Make == 0 || make < row.Make)
                    {
                        row.Make = make;
                        row.Machine = m;
                        row.Recipe = null;
                        row.Missing = loose != null ? loose : fed ? "" : make == 2 ? $"the {md.Name} needs {names.NameOf(pk.Material)}: a linked bin holds some" : $"needs {names.NameOf(pk.Material)} in the {md.Name}";
                    }
                }
            }
            if (ConstructExtruder.Can(md, ExShape.Wheel))
            {
                ConstructExtruder.Sizes(null, -1, md, ExShape.Wheel, out var w0, out _); // (a Grow Former makes wheels too)
                Piece(new ExtrusionKey(0, (ushort)MathF.Round(w0.X * 100), (ushort)MathF.Round(w0.Y * 100), 0, mat, false, ExShape.Wheel));
            }
            else if (!WorkOrders.IsWholeFormer(md))
                foreach (var p in StdProfiles)
                    foreach (var s in StdSizes)
                        foreach (var l in StdLengths)
                            Piece(new ExtrusionKey(Extrusion.Presets[p].Mask, s, s, l, mat, false));
        }
    }

    /// <summary>
    /// What cutter <paramref name="m"/> lacks for a cut (laser cutter phase 4): 1 with its blank on the bed or in linked stock, 2 when a linked
    /// machine makes the blank (a chain asks it), else 3; <paramref name="missing"/> says which.
    /// </summary>
    internal static byte CutterMissing(ConstructWorld world, Construct c, CraftNet net, int m, ConstructLaserCutter.Job j, out string missing)
    {
        missing = "";
        var blank = j.Plate ? Extrusion.Def(j.Stock) : ConstructParts.Find(j.Blank);
        if (blank == null)
        {
            missing = $"its blank is no part this build makes: {j.Blank}";
            return 3;
        }
        if (world.StoreOf(c, m) is { JobAmount: > 0 } bed && WorkOrders.HeadOf(c.Parts[m], out var head) && head.Name != null
            && ConstructLaserCutter.JobOf(head.Name) is { } hj && hj.Blank == j.Blank || Stock(world, c, net, (ushort)blank.Id) > 0)
            return 1;
        var order = j.Plate ? new WorkOrder { Key = j.Stock, Part = ConstructParts.None, Count = 1 } : ConstructPanelFormer.Order(j.Blank, 1);
        string? why = null;
        for (var i = 0; i < net.MachineN; i++)
        {
            var mk = net.Machines[i];
            if (mk == m || c.DefOf(mk).IsLaserCutter)
                continue;
            if (WorkOrders.Refusal(world, c, mk, order) is not { } no)
            {
                missing = $"its blank, {NameOf(order)}, from the {c.DefOf(mk).Name}";
                return 2;
            }
            why ??= no;
        }
        missing = $"needs {NameOf(order)}: {(why ?? (j.Plate ? "no Extruder linked makes it" : "no Panel Former linked forms it"))}";
        return 3;
    }

    private static byte FirstMaterial(ConstructPartDef d)
    {
        for (byte m = 1; m <= RecyclingTable.Current.Materials.Length; m++)
            if (d.IsFanFormer ? ExtrusionTable.Current.FindFan(m) != null : d.IsAirframeFormer ? ExtrusionTable.Current.FindWing(m) != null
                : d.IsWheelFormer ? ExtrusionTable.Current.FindWheel(m) != null : ExtrusionTable.Current.Find(m) != null)
                return m;
        return 1;
    }

    /// <summary>What a batch of a recipe on machine <paramref name="m"/> lacks ("4 steel, 1 Gear Set"), empty when nothing; <paramref name="chain"/>: every lack is itself made by a linked machine or refiner.</summary>
    private static string Missing(ConstructWorld world, Construct c, CraftNet net, int m, AssembleRecipe r, out bool chain)
    {
        // What it lacks, as a fingerprint first (no text): the same lack on the same machine and recipe as a recent call gives that call's
        // text again, so a queued order's note, looked at every fifth step, allocates only when what it lacks changes (fix-ups 2: ~125 B a step).
        chain = true;
        var fp = 14695981039346656037UL;
        var ms0 = world.StoreOf(c, m);
        foreach (var (mat, units) in r.Materials)
            if (Bulk(world, c, net, mat, m) < units)
            {
                var made = RefinerMakes(c, net, mat);
                chain &= made != null;
                fp = (fp ^ (ulong)(mat * 1000003 + units)) * 1099511628211UL ^ (ulong)(made?.GetHashCode() ?? 0);
            }
        foreach (var (part, count) in r.Parts)
            if (Stock(world, c, net, (ushort)part.Id) + (ms0 != null ? Holds(ms0, (ushort)part.Id) : 0) < count)
            {
                var made = MachineMakes(world, c, net, (ushort)part.Id);
                chain &= made != null;
                fp = (fp ^ (ulong)(part.Id * 1000003 + count + 7)) * 1099511628211UL ^ (ulong)(made?.GetHashCode() ?? 0);
            }
        if (fp == 14695981039346656037UL)
            return "";
        for (var i = 0; i < MissedN; i++)
            if (Missed[i].Fp == fp && Missed[i].M == m && Missed[i].Body == c.Id && ReferenceEquals(Missed[i].R, r))
                return Missed[i].Text;
        var text = MissingText(world, c, net, m, r);
        Missed[_missedNext] = (c.Id, m, r, fp, text);
        _missedNext = (_missedNext + 1) % Missed.Length;
        MissedN = Math.Max(MissedN, _missedNext == 0 ? Missed.Length : _missedNext);
        return text;
    }

    private static readonly (int Body, int M, AssembleRecipe? R, ulong Fp, string Text)[] Missed = new (int, int, AssembleRecipe?, ulong, string)[16];
    private static int MissedN, _missedNext;

    private static string MissingText(ConstructWorld world, Construct c, CraftNet net, int m, AssembleRecipe r)
    {
        System.Text.StringBuilder? sb = null;
        var names = RecyclingTable.Current;
        var ms = world.StoreOf(c, m);
        foreach (var (mat, units) in r.Materials)
        {
            if (Bulk(world, c, net, mat, m) >= units)
                continue;
            var made = RefinerMakes(c, net, mat);
            (sb ??= new()).Append(sb.Length > 0 ? ", " : "").Append(units).Append(' ').Append(names.NameOf(mat));
            if (made != null)
                sb.Append(" (the ").Append(made).Append(" can make it)");
        }
        foreach (var (part, count) in r.Parts)
        {
            var have = Stock(world, c, net, (ushort)part.Id) + (ms != null ? Holds(ms, (ushort)part.Id) : 0);
            if (have >= count)
                continue;
            var made = MachineMakes(world, c, net, (ushort)part.Id);
            (sb ??= new()).Append(sb.Length > 0 ? ", " : "").Append(count).Append(' ').Append(part.Name);
            if (made != null)
                sb.Append(" (the ").Append(made).Append(" can make it)");
        }
        return sb == null ? "" : "needs " + sb;
    }

    /// <summary>
    /// What press <paramref name="m"/> lacks to press one part of this pattern from this blank ("needs a solid 0.5 x 0.5 m, 0.75 m, steel
    /// blank (the Extruder can make it), 3 Gear Set"), empty when nothing; <paramref name="chain"/>: every lack is made by a linked machine.
    /// The one-level chain rule (design section 7): the blank from stock, a bay or a linked Extruder; the kit from the hopper, stock or a maker.
    /// </summary>
    private static string PressMissing(ConstructWorld world, Construct c, CraftNet net, int m, PressPattern pattern, in ExtrusionKey blank, out bool chain)
    {
        chain = true;
        System.Text.StringBuilder? sb = null;
        var names = RecyclingTable.Current;
        var have = Extrusion.Def(blank) is { } bd ? Stock(world, c, net, (ushort)bd.Id) : 0;
        var md = c.DefOf(m);
        for (var b = 0; b < md.PressBays.Length && have == 0; b++)
            if (b != ConstructPress.HopperBay && ConstructPress.PieceIn(c, m, b) is var i and >= 0 && (c.Parts[i].D.ExKey with { Growing = false }) == blank)
                have = 1;
        if (have == 0)
        {
            var piece = new WorkOrder { Key = blank, Part = ConstructParts.None, Count = 1 };
            string? maker = null;
            for (var i = 0; i < net.MachineN && maker == null; i++)
                if (c.DefOf(net.Machines[i]).IsExtruder && WorkOrders.Refusal(world, c, net.Machines[i], piece) == null)
                    maker = c.DefOf(net.Machines[i]).Name;
            chain &= maker != null;
            (sb ??= new()).Append("a ").Append(NameOf(piece)).Append(" blank");
            if (maker != null)
                sb.Append(" (the ").Append(maker).Append(" can make it)");
        }
        if (pattern.Bay2 is { } kit && Pressed.Bay2For(pattern, blank) is var need and > 0)
        {
            var ms = world.StoreOf(c, m);
            var held = ms != null ? ConstructPress.KitHeld(ms, kit) : 0;
            held += kit.Part != null ? Stock(world, c, net, (ushort)kit.Part.Id) : Bulk(world, c, net, kit.Material, -1);
            if (held < need)
            {
                var made = kit.Part != null ? MachineMakes(world, c, net, (ushort)kit.Part.Id) : RefinerMakes(c, net, kit.Material);
                chain &= made != null;
                (sb ??= new()).Append(sb.Length > 0 ? ", " : "").Append(need).Append(' ').Append(kit.What).Append(" in bay 2");
                if (made != null)
                    sb.Append(" (the ").Append(made).Append(" can make it)");
            }
        }
        return sb == null ? "" : "needs " + sb;
    }

    private static string? RefinerMakes(Construct c, CraftNet net, byte material)
    {
        for (var i = 0; i < net.RefinerN; i++)
        {
            var d = c.DefOf(net.Refiners[i]);
            foreach (var r in RefiningTable.Current.Recipes)
                if (r.Output == material && r.Machine == d.RefineMachine && r.MinTier <= d.Tier)
                    return d.Name;
        }
        return null;
    }

    private static string? MachineMakes(ConstructWorld world, Construct c, CraftNet net, ushort part)
    {
        if (ConstructParts.Get(part) is { } kd && (BakeKits.Has(kd) && (BakeKits.OffAssembler(kd) || BakeKits.Bootstrap(kd)) || BakeKits.IsSub(kd)))
        {
            // (a part made from a kit: an oven on the net bakes it, a station builds its kit: BakeKits.cs; since phase 6 a kit's part some
            // oven holds is never an Assembler's, and a pressed part goes on to its press below; a machine's own part, with no oven on the
            // net, goes on to its Assembler row: BakeKits.Bootstrap)
            for (var i = 0; i < net.MachineN; i++)
                if (c.DefOf(net.Machines[i]) is { IsBakeOven: true } od)
                    return od.Name;
            if (BakeKits.OffAssembler(kd) || BakeKits.IsSub(kd))
                return null;
        }
        // (Press phase 5: a part a die presses, the Gear Set, the Circuit Board: a linked press with that die fitted makes it; since phase 6
        // whether or not it keeps an Assembler row, which is then its bill only: the Differential, the receivers)
        var pressed = ConstructBill.PresetOf(ConstructParts.Get(part));
        if (pressed != null || AssemblingTable.Current.Of(part) is not { } r)
        {
            if (pressed is not { } spec)
            {
                // (formers' work orders: a catalogue wing or rotor that is a Fan or Airframe Former's preset, at a former it fits)
                if (FormerPresets.KeyOf(part) is { } fk)
                    for (var i = 0; i < net.MachineN; i++)
                        if (c.DefOf(net.Machines[i]) is var fd && WorkOrders.IsWholeFormer(fd) && ConstructExtruder.Can(fd, fk.Shape) && FormerPresets.Fits(c, net.Machines[i], fd, fk) == null)
                            return fd.Name;
                return null;
            }
            for (var i = 0; i < net.MachineN; i++)
                if (c.DefOf(net.Machines[i]) is { IsPress: true, IsLathe: false } pd && (ReferenceEquals(ConstructPress.SizedDieOf(PressTable.Current, c, net.Machines[i]), spec.Die) || ConstructPress.DieRackOf(world, c, net.Machines[i], spec.Die, out _, out _))
                    && ConstructPress.Fits(c, net.Machines[i], spec.Blank))
                    return pd.Name;
            return null;
        }
        for (var i = 0; i < net.MachineN; i++)
        {
            var d = c.DefOf(net.Machines[i]);
            if (d.IsAssembler && d.AsmMachine == r.Machine && r.MinTier <= d.Tier)
                return d.Name;
        }
        return null;
    }

    /// <summary>A stamp that changes when a list made by <see cref="Catalogue"/> may have: the links, the stores' and machines' versions, the claims.</summary>
    public static int Stamp(ConstructWorld world, Construct c, int t)
    {
        var net = NetOf(world, c, t);
        var h = (int)net.Key;
        for (var i = 0; i < net.StoreN; i++)
            h = h * 31 + (world.StoreOf(c, net.Stores[i])?.Version ?? 0);
        for (var i = 0; i < net.MachineN; i++)
            h = h * 31 + (world.StoreOf(c, net.Machines[i])?.Version ?? 0);
        return (h * 31 + world.Reserve.Count) * 31 + world.DesignStamp; // (and the shared designs: a former lists them)
    }

    /// <summary>An order's state in words, for the Orders tab (either peer).</summary>
    public static string StateText(Construct c, in CraftOrder o)
    {
        var where = o.Where < c.PartCount ? "the " + c.DefOf(o.Where).Name : "a linked machine";
        return o.State switch
        {
            CraftState.Fetching => $"fetching from {where}",
            CraftState.Queued => string.IsNullOrEmpty(o.Note) ? $"queued at {where}" : $"queued at {where}: {o.Note}",
            CraftState.Riding => string.IsNullOrEmpty(o.Note) ? "riding to the tray" : o.Note,
            CraftState.InTray => string.IsNullOrEmpty(o.Note) ? "in the tray" : o.Note,
            CraftState.Collect => string.IsNullOrEmpty(o.Note) ? $"no route from {where}: collect it there" : o.Note,
            CraftState.Held => string.IsNullOrEmpty(o.Note) ? "held" : o.Note,
            _ => "waiting",
        };
    }

    private const string RidingToHold = "riding to the hold", RidingToPad = "riding to its pick pad", NoPadRoom = "held: waits for room on a pick pad", OnItsPad = "on its pick pad: the build takes it from there";
    private const string LooseHeld = "held, cancel it: "; // (its own prefix: the step keeps this note without making it again)

    private static readonly string[] StateWords = ["waiting", "fetching", "queued", "riding", "in tray", "collect", "held"];

    /// <summary>The terminal's own screen (panel source <c>craft</c>): what it sees and its first orders. Either peer; allocates nothing.</summary>
    public static void FillPanel(ConstructWorld world, Construct c, int part, PanelDef panel, PanelCard card)
    {
        var d = c.DefOf(part);
        if (!d.IsCraftTerminal || world.StoreOf(c, part) is not { } st)
            return;
        if (!ConstructRecycler.Powered(world, c, part))
        {
            card.State = PanelState.Fault;
            card.Add(0, d.Name);
            card.Add(1, c.Parts[part].Broken ? "Wrecked" : "No power");
            return;
        }
        var net = NetOf(world, c, part);
        var q = c.Parts[part].Craft;
        card.State = q is { Count: > 0 } ? PanelState.Working : PanelState.Ok;
        card.Add(0, "CRAFTING");
        card.Add(1, net.MachineN).Add(1, net.MachineN == 1 ? " machine" : " machines");
        card.Add(2, net.StoreN).Add(2, net.StoreN == 1 ? " store" : " stores");
        card.Add(3, "Tray: ").Add(3, st.ItemCount).Add(3, st.ItemCount == 1 ? " part" : " parts");
        if (q is not { Count: > 0 })
        {
            card.Add(5, "Use the screen:");
            card.Add(6, "order a part");
            return;
        }
        // (short lines: the screen is 19 characters wide at its size)
        for (var k = 0; k < q.Count && k < 4; k++)
        {
            ref readonly var o = ref q.Items[k];
            card.Add(4 + k, o.Got).Add(4 + k, '/').Add(4 + k, o.What.Count).Add(4 + k, ' ').Add(4 + k, StateWords[(int)o.State]);
        }
    }

    // ---- Orders (server) -------------------------------------------------------------------------------------------------

    /// <summary>Server: a player's order at a terminal. Null, or why not (nothing is listed when refused).</summary>
    public static string? Place(ConstructWorld world, Construct c, int t, in WorkOrder what)
    {
        var d = c.DefOf(t);
        if (!d.IsCraftTerminal || world.StoreOf(c, t) is not { } tray)
            return "that isn't a Crafting Terminal";
        if (what.Count is < 1 or > WorkOrders.MaxCount)
            return $"an order is for 1 to {WorkOrders.MaxCount}";
        if (c.Parts[t].Craft is { Count: >= MaxOrders })
            return $"the {d.Name} has {MaxOrders} orders open: cancel one or wait";
        if (what.Name == null && !what.IsPiece && ConstructParts.Get(what.Part) == null)
            return "no such part";
        if (DefOf(what) is not { } kind)
            return "that piece can't be made";
        var net = NetOf(world, c, t);
        string? refusal = null;
        var ok = Stock(world, c, net, (ushort)kind.Id) > 0;
        for (var i = 0; i < net.MachineN && !ok; i++)
        {
            var why = WorkOrders.Refusal(world, c, net.Machines[i], what) ?? LooseRefusal(world, c, net.Machines[i]);
            ok = why == null;
            if (why != null && (refusal == null || Kin(c.DefOf(net.Machines[i]), what)))
                refusal = why;
        }
        if (!ok && d.LinkKind != LinkKind.Dock && LinkPlan.Offers(c, (ushort)kind.Id))
            ok = true; // (a linked network holds or makes it: linked-logistics.md 4.2)
        if (!ok)
            return refusal ?? $"nothing linked to the {d.Name} holds or makes the {NameOf(what)}";
        ref var p = ref c.Parts[t];
        p.Craft ??= new CraftList();
        var q = p.Craft;
        var id = q.NextId++;
        if (q.NextId == 0)
            q.NextId = 1;
        q.Items[q.Count++] = new CraftOrder { What = what with { Made = 0 }, Id = id, Where = NoPart, Note = "", Def = (ushort)kind.Id };
        world.CraftOpened(c);
        StepTerminal(world, c, t, tray, q);
        world.CraftChanged(c);
        return null;
    }

    /// <summary>
    /// Why a terminal can't ask machine <paramref name="m"/> for a piece, or null: an Extruder or a Former with no conveyor out of its Piece out
    /// (nor a chute into a press) parts its piece off loose at the die (ConstructExtruder.Cut, CutAs), which no tray ever sees, so an order
    /// placed there would wait for ever (leftovers 3: the showcase's Airframe Former's wing). The reason says where it would lie.
    /// </summary>
    internal static string? LooseRefusal(ConstructWorld world, Construct c, int m) =>
        DropsLoose(world, c, m) ? $"the {c.DefOf(m).Name} drops it loose, no conveyor to the tray: order it on its panel, collect it there" : null;

    /// <summary>The test of <see cref="LooseRefusal"/>, allocating nothing. A Panel Former or a Laser Cutter is no such machine: its out-bed drop completes a terminal's order (MadeLoose).</summary>
    private static bool DropsLoose(ConstructWorld world, Construct c, int m)
    {
        var md = c.DefOf(m);
        if (!md.IsExtruder || md.IsPanelFormer || md.IsLaserCutter || ConstructConveyor.Out(c, m) >= 0 || ConstructPress.ChutesToPress(world, c, m))
            return false;
        if (c.Logi is { LiftN: > 0 } lm)
            for (var e = 0; e < lm.LiftN; e++)
                if (lm.Lifts[e].From == m)
                    return false; // (an arm lifts it from the die's floor and puts it on: lifters phase 5b)
        return true;
    }

    /// <summary>
    /// A queued order's line at a machine that drops it loose (an order saved before leftovers 3, or a conveyor cut since), or -1: it would wait
    /// for ever, so it is held with the reason. Looks for its own unstarted line (as Cancel matches it); allocates nothing.
    /// </summary>
    private static int LooseMaker(ConstructWorld world, Construct c, CraftNet net, in CraftOrder o)
    {
        for (var i = 0; i < net.MachineN; i++)
        {
            var m = net.Machines[i];
            if (c.Parts[m].Orders is not { Bill: false, Count: > 0 } mq || !DropsLoose(world, c, m))
                continue;
            for (var j = 0; j < mq.Count; j++)
            {
                ref readonly var mo = ref mq.Items[j];
                if (mo.Chain == 0 && mo.Part == o.What.Part && mo.Name == o.What.Name && (!mo.IsPiece || mo.Key == o.What.Key))
                    return m;
            }
        }
        return -1;
    }

    /// <summary>Is a machine of the order's own kind, so its refusal is the one a player reads: a Press for a pressed part, an Assembler for a catalogue part, else an Extruder or a Former.</summary>
    internal static bool Kin(ConstructPartDef md, in WorkOrder what) =>
        what.IsPressed ? md.IsPress : md.IsPress ? Pressed.SpecOf(what) != null : FormerPresets.PartOf(what) != null ? WorkOrders.IsWholeFormer(md) : md.IsAssembler != what.IsPiece;

    /// <summary>Server: cancels an order: its claims go, and what it asked of a machine and wasn't begun comes off that queue.</summary>
    public static string? Cancel(ConstructWorld world, Construct c, int t, ushort id)
    {
        if (!c.DefOf(t).IsCraftTerminal || c.Parts[t].Craft is not { } q)
            return "that order is gone";
        var k = q.Find(id);
        if (k < 0)
            return "that order is gone";
        ref var o = ref q.Items[k];
        world.Reserve.Release(world, c.Parts[t].Store, id);
        LinkPlan.Cancelled(c, c.Parts[t].Store, id); // (its remote lines: linked-logistics.md 4.2)
        ConstructLogisticsPlan.Cancelled(world, c, t, id); // (its chained inputs: their entries go, their unstarted orders leave their makers)
        if (o.Asked > 0)
        {
            var net = NetOf(world, c, t);
            for (var i = 0; i < net.MachineN; i++)
                if (c.Parts[net.Machines[i]].Orders is { Bill: false } mq)
                    for (var j = mq.Count - 1; j >= 0; j--)
                    {
                        ref var mo = ref mq.Items[j];
                        if (mo.Made == 0 && mo.Count == o.Asked && mo.Part == o.What.Part && mo.Name == o.What.Name && (!mo.IsPiece || mo.Key == o.What.Key)
                            && !OthersNeed(c, net, t, id, o.What, mo.Count))
                        {
                            mq.RemoveAt(j);
                            world.OrdersChanged(c);
                            i = net.MachineN;
                            break;
                        }
                    }
        }
        if (o.Sent > 0)
        {
            // Parts already on a conveyor can't be called back: the order shrinks to them, says so, and ends when they land.
            o.What.Count = (ushort)(o.Got + o.Sent);
            o.Asked = 0;
            o.Cancelled = true;
            o.State = CraftState.Riding;
            o.Where = NoPart;
            o.Note = $"cancelled: {o.Sent} part{(o.Sent == 1 ? "" : "s")} on the way arrive{(o.Sent == 1 ? "s" : "")} anyway";
        }
        else
            q.RemoveAt(k);
        world.CraftChanged(c);
        return null;
    }

    /// <summary>
    /// Would taking <paramref name="lines"/> of a kind off the machines leave fewer queued than the other open orders on the body still
    /// asked of them? A machine's line names no order, so a cancelled order once took off another station's line of the same kind and count:
    /// Works II's kit station finished a kit and cancelled its spare Circuit Boards, the line it took was the big kit station's, and that
    /// station waited "queued at the Press" for boards no press would make again, with the decks and hulls queued behind it (2026-12-01).
    /// Allocates nothing.
    /// </summary>
    /// <summary>
    /// The press a build station's pressed part is asked of, or -1 (not a pressed part, or no press leads to the station): of the presses
    /// that take the order and lead to its hold or pick pads, one with a way to its tray first, then the least <see cref="PressLoad"/> whose bay-2 kit can reach it
    /// (<see cref="PressKitBlocked"/>; all blocked: the cheapest, as before).
    /// Without it the first in the net took every order: Works II's west kit station sent its Circuit Boards, Wiring Loom and Bearings to
    /// the west Housing press, busy with the main station's housings, while the Board press beside it stood idle (Sean, 2026-12-01).
    /// </summary>
    private static int StationPress(ConstructWorld world, Construct c, CraftNet net, int t, in WorkOrder what)
    {
        if (Pressed.SpecOf(what) is not { } spec)
            return -1;
        Span<int> ms = stackalloc int[32];
        Span<long> sc = stackalloc long[32];
        var n = 0;
        for (var i = 0; i < net.MachineN && n < ms.Length; i++)
        {
            var m = net.Machines[i];
            if (c.DefOf(m) is not { IsPress: true, IsLathe: false } || c.Parts[m].Broken)
                continue;
            if (WorkOrders.Refusal(world, c, m, what) != null || !ConstructLogisticsPlan.Leads(c, m, t))
                continue;
            (ms[n], sc[n]) = (m, (net.MachineWay[i] ? 0L : 1L << 32) + PressLoad(c, m, spec)); // (a way to the station's tray first, as the ask's two passes rank them)
            n++;
        }
        // Cheapest first; one nothing brings its bay-2 kit to goes past every other (the kit walk only for the few tried, cheapest first).
        var fallback = -1;
        for (var tries = 0; tries < n; tries++)
        {
            var best = -1;
            for (var j = 0; j < n; j++)
                if (sc[j] >= 0 && (best < 0 || sc[j] < sc[best]))
                    best = j;
            if (best < 0)
                break;
            if (!PressKitBlocked(world, c, net, ms[best], spec))
                return ms[best];
            if (fallback < 0)
                fallback = ms[best];
            sc[best] = -1;
        }
        return fallback;
    }

    /// <summary>A press's cost of a swap to another die, in pieces of queued work (a swap is a fetch by its Loader Arm, about a stroke or two).</summary>
    internal const int PressSwapPieces = 2;

    /// <summary>
    /// How much press <paramref name="m"/> would cost an order of <paramref name="spec"/>, in pieces of work: the pieces its queue still has
    /// to press, a die swap's worth more (twice when its queue holds orders on its present die, which it must swap back for). A press
    /// holding the die once came first whatever its queue: Works II's kit presses each had a twin that stood idle all run while the die
    /// holder had a dozen orders, and blanks piled at its door (Sean, 2026-12-01: "most of these presses are on the side that isn't
    /// stuck"). A press <see cref="PressKitBlocked"/> says can't get its kit goes after every other. Allocates nothing.
    /// </summary>
    internal static long PressLoad(Construct c, int m, Pressed.OrderSpec spec)
    {
        var die = ConstructPress.SizedDieOf(PressTable.Current, c, m);
        long cost = 0;
        var onDie = false;
        if (c.Parts[m].Orders is { Bill: false } q)
            for (var k = 0; k < q.Count; k++)
                if (q.Items[k].Left > 0)
                {
                    cost += q.Items[k].Left;
                    onDie |= Pressed.SpecOf(q.Items[k]) is { } qs && ReferenceEquals(qs.Die, die);
                }
        if (!ReferenceEquals(die, spec.Die))
            cost += onDie ? 2 * PressSwapPieces : PressSwapPieces;
        return cost;
    }

    /// <summary>
    /// Can nothing bring press <paramref name="m"/> the bay-2 kit an order of <paramref name="spec"/> takes: no other machine on the network
    /// makes its part and leads to it, or no chute brings its bulk? The middle Housing press on Works II was given Server Racks whose
    /// Circuit Boards no press could bring it, and the Servo presses boards whose copper only the Board press's chute brought (2026-12-01).
    /// Walks the network (Leads): call it for the few presses that could win, not every one. Allocates only a refusal's text.
    /// </summary>
    internal static bool PressKitBlocked(ConstructWorld world, Construct c, CraftNet net, int m, Pressed.OrderSpec spec) =>
        spec.Pattern.Bay2 is { } kit && (kit.Part != null ? !ConstructLogisticsPlan.KitReaches(world, c, net, m, kit.Part) : !ConstructPress.KitMaterialReaches(world, c, m, kit.Material));

    /// <summary>
    /// Do Extruder <paramref name="m"/>'s pieces roll on across bed machines (a Panel Former, a Laser Cutter: a few beds deep, as the
    /// planner's line walk goes) onto a pick pad that could never hold a piece of <paramref name="key"/>? Allocates nothing.
    /// </summary>
    private static bool BedPadRefuses(Construct c, int m, in ExtrusionKey key)
    {
        if (Extrusion.Def(key with { Growing = false }) is not { } pd)
            return false;
        var at = m;
        for (var hop = 0; hop < 8; hop++)
        {
            if (ConstructConveyor.Out(c, at) is not (>= 0 and var ro) || c.Routes[ro].To >= c.PartCount || MachineBlocks.Owner(c, c.Routes[ro].To) is not (>= 0 and var bed))
                return false;
            if (bed == at || !ConstructConveyor.RollsThrough(c, bed) && !c.DefOf(bed).IsLaserCutter)
                return false;
            if (ConstructConveyor.Out(c, bed) < 0)
                return ConstructConveyor.OutPad(c, bed) is >= 0 and var pad && !ConstructRackPack.Fit(ConstructPads.RackDef(c, pad), pd, out _, out _, out _);
            at = bed;
        }
        return false;
    }

    /// <summary>
    /// Does machine <paramref name="m"/>'s out conveyor bring its pieces to one of station <paramref name="t"/>'s own pick pads, straight or
    /// across the beds of machines its pieces roll through (a Panel Former, a Laser Cutter, a low-bed press)? Such a machine feeds the
    /// station whether or not a Line Console of the station's runs it, so a split shares the station's pieces over it too
    /// (<see cref="SplitAsk"/>). Allocates nothing.
    /// </summary>
    internal static bool EndsOnOwnPad(Construct c, int m, int t)
    {
        // (the walk ConstructBakeOven's pad finder takes from a console's machines: down the out runs a few beds deep, a run of tiles, a
        // turntable field's crossing, the next bed, to the first pad)
        var at = m;
        for (var hop = 0; hop < 8 && at >= 0 && at < c.PartCount; hop++)
        {
            if (ConstructConveyor.OutPad(c, at) is >= 0 and < ushort.MaxValue and var op)
                return ConstructStation.IsOwnPad(c, t, op);
            at = ConstructConveyor.Out(c, at) is >= 0 and var o && c.Routes[o].To < c.PartCount ? c.Routes[o].To : -1;
        }
        return false;
    }

    internal static bool OthersNeed(Construct c, CraftNet net, int t, ushort id, in WorkOrder what, int lines)
    {
        var asked = 0;
        for (var p = 0; p < c.PartCount; p++)
            if (c.Parts[p].Craft is { } oq)
                for (var k = 0; k < oq.Count; k++)
                {
                    ref readonly var oo = ref oq.Items[k];
                    if (!(p == t && oo.Id == id) && !oo.Done && oo.Asked > 0 && oo.What.Part == what.Part && oo.What.Name == what.Name && (!what.IsPiece || oo.What.Key == what.Key))
                        asked += oo.Asked;
                }
        if (asked == 0)
            return false;
        var queued = 0;
        for (var i = 0; i < net.MachineN; i++)
            if (c.Parts[net.Machines[i]].Orders is { Bill: false } mq)
                for (var j = 0; j < mq.Count; j++)
                {
                    ref readonly var mo = ref mq.Items[j];
                    if (mo.Chain == 0 && mo.Part == what.Part && mo.Name == what.Name && (!mo.IsPiece || mo.Key == what.Key))
                        queued += mo.Left;
                }
        return queued - lines < asked;
    }

    /// <summary>Server: a part landed in a terminal's tray: it counts for the oldest open order of its kind.</summary>
    public static void Arrived(ConstructWorld world, Construct c, int t, ConstructPartDef d)
    {
        if (c.Parts[t].Craft is not { } q)
            return;
        for (var k = 0; k < q.Count; k++)
        {
            ref var o = ref q.Items[k];
            if (o.Done || KindOf(ref o) != d.Id)
                continue;
            o.Got++;
            if (o.Sent > 0)
                o.Sent--;
            else if (o.Asked > 0)
                o.Asked--;
            if (o.Done)
            {
                o.State = CraftState.InTray;
                o.Where = NoPart;
                o.Note = "";
                o.Age = 0;
            }
            world.CraftChanged(c);
            return;
        }
    }

    /// <summary>
    /// Server: a machine with no Piece out conveyor dropped what it made beside itself (a Panel Former's out bed). The oldest order on its
    /// body that asked a machine for that kind counts it: nothing will carry it to a store or a tray. Its note says where it lies.
    /// </summary>
    public static void MadeLoose(ConstructWorld world, Construct c, int machine, ConstructPartDef d)
    {
        if (!world.CraftOpen.Contains(c.Id))
            return;
        for (var t = 0; t < c.PartCount; t++)
        {
            if (c.Parts[t].Craft is not { } q)
                continue;
            for (var k = 0; k < q.Count; k++)
            {
                ref var o = ref q.Items[k];
                if (o.Done || o.Asked == 0 || KindOf(ref o) != d.Id)
                    continue;
                o.Got++;
                o.Asked--;
                o.Loose = true;
                if (o.Done)
                {
                    o.State = CraftState.InTray;
                    o.Where = (ushort)machine;
                    o.Note = $"made: on the {c.DefOf(machine).Name}'s out bed";
                    o.Age = 0;
                }
                world.CraftChanged(c);
                return;
            }
        }
    }

    internal static ushort KindOf(ref CraftOrder o)
    {
        if (o.Def == 0 || o.Def == ConstructParts.None)
            o.Def = (ushort)(DefOf(o.What)?.Id ?? ConstructParts.None);
        return o.Def;
    }

    /// <summary>What machine <paramref name="m"/> lacks for an order ("needs 4 rubber, 2 cloth"), or empty.</summary>
    private static string Starved(ConstructWorld world, Construct c, CraftNet net, int m, in WorkOrder what)
    {
        var d = c.DefOf(m);
        if (d.IsAssembler)
            return !what.IsPiece && AssemblingTable.Current.Of(what.Part) is { } r ? Missing(world, c, net, m, r, out _) : "";
        if (d.IsPress)
            return Pressed.SpecOf(what) is { } spec ? PressMissing(world, c, net, m, spec.Pattern, spec.Blank, out _) : "";
        if (d.IsExtruder && ConstructExtruder.RunHeld(c, m))
            return "its line is stopped: press Start on its console";
        if (d.IsPanelFormer)
            return world.StoreOf(c, m) is { } fst && fst.Refused == (byte)ExtrudeStall.NoMaterial ? (d.IsLaserCutter ? ConstructLaserCutter.Lacks(c, m, fst) : ConstructPanelFormer.Lacks(c, m, fst)) : "";
        if (!d.IsExtruder || world.StoreOf(c, m) is not { } st || st.Amount > 0)
            return "";
        return "needs " + RecyclingTable.Current.NameOf(what.Key.Material);
    }

    /// <summary>
    /// Does a lifter carry from store <paramref name="store"/> (its pad's owner) straight to station <paramref name="t"/> or onto one of its
    /// own pick pads? A station's stock claim on a store with no conveyor on is good only then. Allocates nothing.
    /// </summary>
    private static bool LiftedTo(Construct c, int store, int t)
    {
        var from = ConstructPads.Owner(c, store);
        var map = ConstructLogistics.Map(c);
        for (var e = 0; e < map.LiftN; e++)
        {
            ref readonly var le = ref map.Lifts[e];
            if (ConstructPads.Owner(c, le.From) != from)
                continue;
            var to = ConstructPads.Owner(c, le.To);
            if (to == t || ConstructStation.IsOwnPad(c, t, to))
                return true;
        }
        return false;
    }

    /// <summary>Server: a chute's move into a terminal: one part its orders have claimed in the chute's source, into the tray. True when one moved.</summary>
    public static bool ChuteInto(ConstructWorld world, Construct cf, int from, Construct ct, int to)
    {
        if (world.StoreOf(cf, from) is not { } src || world.StoreOf(ct, to) is not { } tray || ct.Parts[to].Craft == null)
            return false;
        var res = world.Reserve;
        for (var i = 0; i < res.Count; i++)
        {
            ref var r = ref res.Items[i];
            if (r.Store != src.Handle || r.Owner != tray.Handle || ConstructParts.Get(r.Def) is not { } d)
                continue;
            if (ConstructConveyor.RackCheck(ct, to, tray, d) != 0 || !TakeOne(world, cf, from, src, d))
                continue;
            res.Shrink(i, 1, src);
            world.RackPut(ct, to, d);
            Arrived(world, ct, to, d);
            world.CraftChanged(ct);
            return true;
        }
        return false;
    }

    /// <summary>Server, 2 Hz: every terminal with open orders. A world with none does nothing.</summary>
    public static void Step(ConstructWorld world)
    {
        if (++world.StockScan >= StockTargets.ScanTicks)
        {
            world.StockScan = 0;
            StockTargets.Scan(world); // (racks whose keep setting changed: phase 3's stock targets)
        }
        if (world.CraftOpen.Count == 0 && world.ChainCount == 0 && world.StockTargetN == 0 || ++world.CraftTicks < StepEvery)
            return;
        world.CraftTicks = 0;
        ConstructLogisticsPlan.Step(world); // (chained orders' links kept honest, before the terminals count on them)
        // Roots compete by class, then age (the user, Q2): terminals are stepped best class first (their Order priority setting), then
        // oldest open order first, each followed by its chains, so the oldest claims free stock first; stock targets come last.
        Span<ulong> rank = stackalloc ulong[RankedMax];
        Span<int> rankBody = stackalloc int[RankedMax], rankPart = stackalloc int[RankedMax];
        var n = 0;
        for (var b = world.CraftOpen.Count - 1; b >= 0; b--)
        {
            var any = false;
            if (world.Get(world.CraftOpen[b]) is { } c)
                for (var t = 0; t < c.PartCount; t++)
                    if (c.Parts[t].Craft is { Count: > 0 } q && c.Parts[t].D.IsCraftTerminal && world.StoreOf(c, t) is { } tray)
                    {
                        any = true;
                        var oldest = uint.MaxValue;
                        for (var k = 0; k < q.Count; k++)
                        {
                            if (q.Items[k].Stamp == 0)
                                q.Items[k].Stamp = c.Parts[t].Station is { Role: 1, OrderAge: > 0 } sj ? sj.OrderAge : world.OrderStamp++; // (a sub-job's orders are as old as its main station's build: the oldest ship goes first)
                            if (!q.Items[k].Done && !q.Items[k].Cancelled)
                                oldest = Math.Min(oldest, q.Items[k].Stamp);
                        }
                        if (n < RankedMax)
                        {
                            var cls = StockTargets.FeedClass(c, t);
                            (rank[n], rankBody[n], rankPart[n]) = ((ulong)(ConstructLogisticsPlan.ClassHigh - cls) << 60 | (ulong)oldest << 16 | (uint)n, c.Id, t);
                            n++;
                        }
                        else
                        {
                            StepTerminal(world, c, t, tray, q); // (past the table: in body order)
                            ConstructLogisticsPlan.Serve(world, c, t);
                            ConstructLogisticsPlan.Reask(world, c, t, q);
                        }
                    }
            if (!any)
                world.CraftOpen.RemoveAt(b);
        }
        rank[..n].Sort();
        for (var i = 0; i < n; i++)
        {
            var at = (int)(rank[i] & 0xFFFF);
            var t = rankPart[at];
            if (world.Get((ushort)rankBody[at]) is { } c && t < c.PartCount && c.Parts[t].Craft is { Count: > 0 } q && world.StoreOf(c, t) is { } tray)
            {
                StepTerminal(world, c, t, tray, q);
                ConstructLogisticsPlan.Serve(world, c, t);
                ConstructLogisticsPlan.Reask(world, c, t, q);
            }
        }
        if (world.StockTargetN > 0)
            StockTargets.Step(world); // (after every order: a refill never starves a build)
    }

    private const int RankedMax = 64;

    private static readonly ChainLine[] LineBuf = new ChainLine[ConstructLogisticsPlan.MaxLines];

    /// <summary>Server: the order's chain lines made again; a new array only when they changed (a steady chain allocates nothing). True: changed.</summary>
    private static bool ChainLines(ConstructWorld world, Construct c, int t, ref CraftOrder o)
    {
        var more = 0;
        var n = o.Done || o.Cancelled ? 0 : ConstructLogisticsPlan.Lines(world, c, t, o.Id, LineBuf, out more);
        more = Math.Min(255, more);
        var old = o.Lines;
        var same = (old?.Length ?? 0) == n && o.LinesMore == more;
        for (var i = 0; i < n && same; i++)
            same = old![i].Same(LineBuf[i]);
        if (same)
            return false;
        o.Lines = n == 0 ? null : LineBuf.AsSpan(0, n).ToArray();
        o.LinesMore = (byte)more;
        return true;
    }

    /// <summary>
    /// Of the Bake Ovens on <paramref name="net"/> in the same pass (with a way to the tray or not) that take <paramref name="what"/>, the one
    /// with the shortest queue, the smaller bed on a tie (as chains rank them: ConstructLogisticsPlan.FindMaker), or -1. Allocates nothing.
    /// </summary>
    /// <summary>
    /// The rank a terminal's line takes at its maker (ConstructLogisticsPlan.Ranked: its feed class + 2). A component (an item, a Bearing or
    /// a Circuit Board) a Building Station asks for a bake kit it builds ranks Low (Assembler retirement phase 3: the fittings' kits asked
    /// for their Bearings at the presses that make the ship's own pressed parts, and the ship's waited behind them). Allocates nothing.
    /// </summary>
    private static byte AskRank(Construct c, int t, in WorkOrder what)
    {
        var rank = (byte)(StockTargets.FeedClass(c, t) + 2);
        if (rank > 2 && !what.IsPiece && what.Name == null && c.DefOf(t).IsBuildStation && c.Parts[t].Station is { } j
            && j.Name.EndsWith(BakeKits.KitSuffix, StringComparison.OrdinalIgnoreCase) && ConstructParts.Get(what.Part) is { PhysicsOnly: false })
            return 2;
        return rank;
    }

    private static int LeastOven(ConstructWorld world, Construct c, int t, CraftNet net, bool way, in WorkOrder what)
    {
        var best = -1;
        var bestScore = int.MaxValue;
        for (var i = 0; i < net.MachineN; i++)
        {
            var m = net.Machines[i];
            if (!c.DefOf(m).IsBakeOven || net.MachineWay[i] != way && !(way && WorksPlanner.On(world, c, m) && ConstructLogisticsPlan.Leads(c, m, t))
                || WorkOrders.Refusal(world, c, m, what) != null)
                continue; // (planned, the first pass weighs every oven: a kit oven with no conveyor to the station still sends its bake by crane (a lifter must reach: Leads), and the
                          // small lines' ovens with a way took every kit both sizes bake while the big lines' Extruders idled, Works II 2026-11-30)
            var score = WorksPlanner.On(world, c, m) ? WorksPlanner.OvenScore(world, c, m) // (planned: the oven whose kit line finishes it soonest)
                : ConstructBakeOven.Rank(c, m); // (the smallest bed that holds it, then the shortest queue: Sean, 2026-11-28)
            if (score < bestScore)
                (best, bestScore) = (m, score);
        }
        return best;
    }

    /// <summary>A Building Station's "Line split" setting (<see cref="CfgKey.LineSplit"/>); any other terminal: <see cref="LineSplit.First"/>, as before.</summary>
    public static LineSplit SplitOf(Construct c, int t) =>
        c.DefOf(t).IsBuildStation ? (LineSplit)Math.Clamp((int)ConstructConfig.Get(c.Parts[t], c.DefOf(t), CfgKey.LineSplit, 0), 0, (int)LineSplit.First) : LineSplit.First;

    /// <summary>
    /// Which machines count as alike for a split: the extrusion lines' machines, an Extruder or a Former with its kind, a Panel Former with a
    /// Panel Former (never with a Laser Cutter), a Press with a Press (Sean, 2026-11-27: Zero Day Works II sent every pressed part to the east
    /// line's first press, which swapped dies all run while the west line's presses stood idle; a press that would have to swap its die
    /// counts <see cref="DieSwapLoad"/> more, so a press already holding the die is picked first). 0: not split (an Assembler keeps its
    /// recipes, a Die Lathe its dies; ovens go by LeastOven).
    /// </summary>
    private static int SplitClass(ConstructPartDef d) =>
        d.IsBakeOven || d.IsAssembler || d.IsLathe ? 0 : d.IsPress ? 4 : d.IsLaserCutter ? 1 : d.IsPanelFormer ? 2 : d.IsExtruder ? 3 : 0;

    /// <summary>The extra work a press that holds another die counts in a split (<see cref="SplitLoad"/>'s units: a piece's worth, as a swap takes about one stroke and its blank's wait).</summary>
    private const int DieSwapLoad = 100;

    /// <summary>An order's work, per piece: an extrusion by its length (whole metres or less count as 1 m), anything else as 1 m.</summary>
    private static int SplitWeight(in WorkOrder o) => o.IsPiece ? Math.Max(100, (int)o.Key.L) : 100;

    /// <summary>The work machine <paramref name="m"/> has queued (its orders' pieces still to make, by <see cref="SplitWeight"/>). Allocates nothing.</summary>
    private static int SplitLoad(Construct c, int m)
    {
        if (c.Parts[m].Orders is not { Bill: false } q)
            return 0;
        var load = 0;
        for (var k = 0; k < q.Count; k++)
            load += q.Items[k].Left * SplitWeight(q.Items[k]);
        return load;
    }

    /// <summary>
    /// A station's order shared over its lines (Sean, 2026-11-27: a station with an Extruder line on each side of its pick pads sent every
    /// extrusion job to one side). The machines of this pass (with a way to its pads or not) alike to <paramref name="first"/> that take it
    /// share <paramref name="ask"/>: <see cref="LineSplit.Share"/> gives each piece to the one whose queued work would end soonest, so the
    /// lines finish together; <see cref="LineSplit.Whole"/> sends it whole to the least loaded one. Only a station whose Line Consoles feed its
    /// Orders splits, and only over the machines they run (its own lines); not at all when <paramref name="first"/> is none of them. Ties go by the order's id, so a station's
    /// orders alternate sides. Each share is queued and its inputs chained as a whole ask is. Returns how many were asked. Allocates only a refusal's text (a press's kit walk).
    /// </summary>
    private static int SplitAsk(ConstructWorld world, Construct c, CraftNet net, int t, ref CraftOrder o, bool way, int first, int ask, LineSplit split, out int maker)
    {
        Span<int> ms = stackalloc int[8];
        Span<int> load = stackalloc int[8];
        Span<int> share = stackalloc int[8];
        // (a station with Line Consoles wired into its Orders splits over the machines those run, its own lines: on Zero Day Works II every
        // line's runs meet, so the network holds other lines' Extruders, whose pieces go through their own formers to other stations)
        maker = first;
        Span<int> own = stackalloc int[64];
        var on = ConstructBakeOven.LineMachines(c, t, own);
        var cls = SplitClass(c.DefOf(first));
        if (c.DefOf(t).IsBuildStation)
            for (var i = 0; i < net.MachineN && on < own.Length; i++)
                if (net.Machines[i] is var lm && SplitClass(c.DefOf(lm)) == cls && own[..on].IndexOf(lm) < 0 && EndsOnOwnPad(c, lm, t))
                    own[on++] = lm; // (and every machine whose pieces end on the station's own pick pads, a console or none: any works, 2026-12-01)
        if (on == 0 || own[..on].IndexOf(first) < 0)
            return 0; // (no lines of its own: the first machine with a way, as before; never split over every line the conveyors join)
        var what = o.What with { Count = (ushort)ask, Made = 0 };
        var spec = cls == 4 ? Pressed.SpecOf(what) : null; // (a press's split: the die the order needs)
        var n = 0;
        for (var i = 0; i < net.MachineN && n < ms.Length; i++)
        {
            var m = net.Machines[i];
            if (m != first && (own[..on].IndexOf(m) < 0 || net.MachineWay[i] != way || SplitClass(c.DefOf(m)) != cls || LooseRefusal(world, c, m) != null || WorkOrders.Refusal(world, c, m, what) != null || ConstructExtruder.NoFeed(world, c, m, what) != null
                || c.DefOf(t).IsBuildStation && what.IsPiece && c.DefOf(m).IsExtruder && BedPadRefuses(c, m, what.Key)))
                continue; // (and never a line whose bed's pick pad can't hold the piece: the east kit station's Upper Deck Aft plate, shared to the north wide line, 2026-12-01)
            var swap = cls == 4 && spec != null && !ReferenceEquals(ConstructPress.SizedDieOf(PressTable.Current, c, m), spec.Die);
            if (swap && m != first && DieClaimed(world, c, net, m, spec!.Die, ms[..n]))
                continue; // (the rack's die is already another press's to fetch: this one would wait on it)
            if (m != first && spec != null && PressKitBlocked(world, c, net, m, spec))
                continue; // (nothing could bring it the second-bay part or material)
            (ms[n], load[n], share[n]) = (m, SplitLoad(c, m) + (swap ? DieSwapLoad : 0), 0);
            n++;
        }
        if (spec != null && n > 1)
            n = FedPresses(world, c, net, spec.Blank, ms, load, n);
        var w = SplitWeight(o.What);
        var turn = o.Id % Math.Max(1, n); // (where a tie starts: each order one on)
        int Least(Span<int> load, Span<int> share)
        {
            var best = -1;
            for (var j = 0; j < n; j++)
            {
                var at = (turn + j) % n;
                if (best < 0 || load[at] + share[at] * w < load[best] + share[best] * w)
                    best = at;
            }
            return best;
        }
        if (split == LineSplit.Whole || n == 1)
            share[Least(load, share)] = ask;
        else
            for (var k = 0; k < ask; k++)
                share[Least(load, share)]++;
        var asked = 0;
        var most = 0;
        for (var j = 0; j < n; j++)
        {
            var at = (turn + j) % n;
            if (share[at] == 0 || WorkOrders.Queue(world, c, ms[at], o.What with { Count = (ushort)share[at], Made = 0 }, blanks: false) != null)
                continue;
            if (share[at] > most)
                (most, maker) = (share[at], ms[at]); // (the order waits on its biggest share's machine; the others count by AskedAt)
            o.Split |= share[at] < ask;
            ConstructLogisticsPlan.Ranked(world, c, ms[at], AskRank(c, t, o.What));
            ConstructLogisticsPlan.Asked(world, c, net, t, o, ms[at], share[at]);
            o.Asked += (ushort)share[at];
            asked += share[at];
        }
        return asked;
    }

    /// <summary>
    /// A press split (<see cref="SplitAsk"/>): of presses <paramref name="ms"/>, only those an Extruder on the network that makes
    /// <paramref name="blank"/> feeds by conveyor (its run into the bed), when any is (Sean, 2026-11-30: Zero Day Works II's wide press cell
    /// alone makes the Missile Cell Well's 2.8 x 4 m blank; shared to a lane Housing press, whose 2 m high die can't, the order waited for
    /// good). Presses fed from stock alone, or none fed, are all kept, as before. Returns how many are left; allocates nothing.
    /// </summary>
    private static int FedPresses(ConstructWorld world, Construct c, CraftNet net, in ExtrusionKey blank, Span<int> ms, Span<int> load, int n)
    {
        var ask = new WorkOrder { Key = blank with { Growing = false }, Part = ConstructParts.None, Count = 1 };
        Span<bool> fed = stackalloc bool[8];
        var any = 0;
        for (var j = 0; j < n; j++)
        {
            fed[j] = false;
            for (var i = 0; i < net.MachineN && !fed[j]; i++)
            {
                var e = net.Machines[i];
                fed[j] = c.DefOf(e) is { IsExtruder: true, IsPanelFormer: false } && !c.Parts[e].Broken && RouteTo(c, e, ms[j]) >= 0 && WorkOrders.Refusal(world, c, e, ask) == null;
            }
            if (fed[j])
                any++;
        }
        if (any == 0 || any == n)
            return n;
        var k = 0;
        for (var j = 0; j < n; j++)
            if (fed[j])
            {
                (ms[k], load[k]) = (ms[j], load[j]);
                k++;
            }
        return k;
    }

    /// <summary>
    /// A press split (<see cref="SplitAsk"/>): would press <paramref name="m"/>, which holds another die, have to wait for <paramref name="die"/>
    /// because another press fetches it from the same rack? That press either has an order queued that needs it and doesn't hold it yet, or
    /// is in this split (<paramref name="taken"/>) needing it too. Zero Day Works II's west presses share a Die Wall's one Housing Die: both
    /// were given housings, one fetched the die and the other stood waiting on it all run (2026-11-27). Allocates nothing.
    /// </summary>
    private static bool DieClaimed(ConstructWorld world, Construct c, CraftNet net, int m, PressDie die, ReadOnlySpan<int> taken)
    {
        if (!ConstructPress.DieRackOf(world, c, m, die, out var body, out var rack))
            return false;
        for (var i = 0; i < net.MachineN; i++)
        {
            var p = net.Machines[i];
            if (p == m || !c.DefOf(p).IsPress || ReferenceEquals(ConstructPress.SizedDieOf(PressTable.Current, c, p), die))
                continue;
            var claims = taken.IndexOf(p) >= 0;
            if (!claims && c.Parts[p].Orders is { Bill: false } q)
                for (var k = 0; k < q.Count && !claims; k++)
                    claims = q.Items[k].Left > 0 && Pressed.SpecOf(q.Items[k]) is { } ps && ReferenceEquals(ps.Die, die);
            if (claims && ConstructPress.DieRackOf(world, c, p, die, out var pb, out var pr) && ReferenceEquals(pb, body) && pr == rack)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Server: was order <paramref name="o"/> asked of machine <paramref name="maker"/>? Its <see cref="CraftOrder.Where"/>, or, for an order
    /// shared over a station's lines (<see cref="SplitAsk"/>), any machine whose queue holds a terminal's order of its kind. Allocates nothing.
    /// </summary>
    public static bool AskedAt(Construct c, in CraftOrder o, int maker)
    {
        if (o.Where == maker)
            return true;
        if (!o.Split || (uint)maker >= (uint)c.PartCount || c.Parts[maker].Orders is not { Bill: false } mq)
            return false;
        for (var k = 0; k < mq.Count; k++)
            if (mq.Items[k].Chain == 0 && mq.Items[k].Left > 0 && mq.Items[k].Key == o.What.Key && mq.Items[k].Part == o.What.Part && mq.Items[k].Name == o.What.Name)
                return true;
        return false;
    }

    private static void StepTerminal(ConstructWorld world, Construct c, int t, CStore tray, CraftList q)
    {
        var net = NetOf(world, c, t);
        var res = world.Reserve;
        var owner = tray.Handle;
        var changed = false;
        // Claims are cut to what their stores still hold (a part taken by hand), and what was collected by hand at a store with no route counts.
        for (var i = res.Count - 1; i >= 0; i--)
        {
            if (res.Items[i].Owner != owner || res.Items[i].OwnerId == ConstructLifters.PadClaim)
                continue; // (a station's claims on its pick pads are its build's, kept by ConstructLifters.PadClaims)
            var st = world.StoreByHandle(res.Items[i].Store);
            var k = q.Find(res.Items[i].OwnerId);
            var held = st == null ? 0 : Holds(st, res.Items[i].Def);
            var over = st == null || k < 0 ? res.Items[i].Count : Math.Min((int)res.Items[i].Count, Math.Max(0, world.Reserve.Reserved(st.Handle, res.Items[i].Def) - held));
            if (over <= 0)
                continue;
            if (k >= 0 && q.Items[k].State == CraftState.Collect)
                q.Items[k].Got = (ushort)Math.Min(q.Items[k].What.Count, q.Items[k].Got + over);
            res.Shrink(i, over, st);
            changed = true;
        }
        for (var k = 0; k < q.Count; k++)
        {
            ref var o = ref q.Items[k];
            var before = (o.State, o.Where, o.Got, o.Sent, o.Asked);
            if (o.Done)
            {
                if (o.State != CraftState.InTray)
                {
                    o.State = CraftState.InTray;
                    o.Where = NoPart;
                    o.Note = "";
                    o.Age = 0;
                    changed = true;
                }
                if (++o.Age >= DoneSteps)
                {
                    res.Release(world, owner, o.Id);
                    q.RemoveAt(k--);
                    changed = true;
                }
                continue;
            }
            if (o.Cancelled)
                continue; // (it waits only for what is riding: Arrived ends it)
            var def = KindOf(ref o);
            if (ConstructParts.Get(def) is not { } d)
            {
                o.State = CraftState.Held;
                o.Note = "held: this build can't make it";
                continue;
            }
            // 1. Stock first: claim what is free in the linked stores.
            var pads = c.DefOf(t).IsBuildStation;
            var held = res.Held(owner, o.Id);
            var need = o.What.Count - o.Got - o.Sent - held;
            for (var i = 0; i < net.StoreN && need > 0; i++)
            {
                if (world.StoreOf(c, net.Stores[i]) is not { } st)
                    continue;
                if (pads && ConstructStation.IsOwnPad(c, t, ConstructPads.Owner(c, net.Stores[i])))
                    continue; // (its own pick pads' pieces counted for an order as they landed, PadArrived, and count as held, PickPadHolds: a second order claiming one counted it twice and the station ordered it again, Works II 2026-11-30)
                var take = Math.Min(need, Available(world, st, def));
                if (take <= 0)
                    continue;
                if (pads && net.Via[i] == -1 && !LiftedTo(c, net.Stores[i], t))
                    continue; // (no conveyor, lifter or rover from it to the station: a claim there waited for good, "collect it there", and its kit held its oven; Works II's west kit station and the main station's press pad, 2026-11-30)
                if (!res.Add(st, def, take, owner, o.Id))
                    continue;
                changed = true;
                need -= take;
                held += take;
                o.Asked = (ushort)Math.Max(0, o.Asked - take); // (what a machine made for it has come in)
            }
            // ...and send what is claimed: a rack's piece onto its conveyor, one a step; a chute brings its own (ChuteInto).
            var state = CraftState.Waiting;
            var where = NoPart;
            string note = "";
            for (var i = 0; i < res.Count; i++)
            {
                ref var r = ref res.Items[i];
                if (r.Owner != owner || r.OwnerId != o.Id)
                    continue;
                var s = -1;
                for (var j = 0; j < net.StoreN; j++)
                    if (c.Parts[net.Stores[j]].Store == r.Store)
                        s = j;
                if (s < 0)
                    continue;
                where = (ushort)net.Stores[s];
                var via = net.Via[s];
                if (via == -1)
                {
                    state = CraftState.Collect;
                    if (c.DefOf(t).IsBuildStation && ConstructStation.IsOwnPad(c, t, ConstructPads.Owner(c, where)))
                        note = OnItsPad; // (no conveyor on from its own pick pad: its fitting arms or rovers take it from there for the build)
                    continue;
                }
                state = CraftState.Fetching;
                var fits = ConstructConveyor.RackCheck(c, t, tray, d);
                var toPad = fits == 3 && via >= 0 && c.DefOf(t).IsBuildStation && net.Stores[s] is var sp && !c.DefOf(sp).IsLayDownPad ? ConstructLifters.PickPadFor(world, c, t, d, via) : -1; // (a pad that takes it, on its way: else as before)
                if (toPad >= 0)
                {
                    // (a station's large part: it rides to a pick pad its arms fit from, lifters phase 5; a Router on the way sends it there)
                    if (via >= 0 && via < c.RouteCount && world.StoreOf(c, net.Stores[s]) is { } pst && ConstructConveyor.PutMade(world, c, via, d, 1, out _, c.Parts[toPad].Store, o.Id))
                    {
                        if (TakeOne(world, c, net.Stores[s], pst, d))
                        {
                            o.Sent++;
                            held--;
                            res.Shrink(i, 1, pst);
                        }
                        break;
                    }
                    continue;
                }
                if (fits == 3 && c.DefOf(t).StationNoHold)
                {
                    state = CraftState.Held; // (a station with no hold: it waits at its store until a pick pad has room, as its rovers clear them)
                    note = NoPadRoom;
                    continue;
                }
                if (fits == 3)
                {
                    // (a panel folded taller than the tray: it stays claimed at its rack for the player, as with no route)
                    state = CraftState.Collect;
                    note = $"too big for the tray: collect it at the {c.DefOf(net.Stores[s]).Name}";
                    continue;
                }
                if (fits == 0 && !ConstructStation.Due(world, c, t, d, true))
                {
                    state = CraftState.Held;
                    note = HeldEarly; // (a batched station's part ordered ahead: it waits in its holding bay until the build nears its step)
                    continue;
                }
                if (fits != 0)
                {
                    state = CraftState.Held;
                    note = fits == 4 ? "held: the tray is full - take parts out" : "held: the tray can't hold it"; // (4 full; 3 is above; a store part fits a tray since fix-ups 2)
                    continue;
                }
                if (via < 0 || via >= c.RouteCount || world.StoreOf(c, net.Stores[s]) is not { } st)
                    continue;
                if (ConstructConveyor.PutMade(world, c, via, d, 1, out var why, owner, o.Id)) // (it rides for this order: a Router on the way sends it to the tray)
                {
                    if (TakeOne(world, c, net.Stores[s], st, d))
                    {
                        o.Sent++;
                        held--;
                        res.Shrink(i, 1, st);
                    }
                    break; // (the table moved: the rest next step)
                }
                if (why == ExtrudeStall.ConveyorSmall)
                {
                    state = CraftState.Held;
                    note = $"held: the conveyor from the {c.DefOf(net.Stores[s]).Name} is too narrow for it";
                }
            }
            // 2. The rest: asked of the first linked machine that takes it.
            var ask = o.What.Count - o.Got - o.Sent - held - o.Asked;
            if (ask > 0)
            {
                string? refusal = null;
                // Two passes: first the machines with a way to this tray (a conveyor through joins and Routers, or a chute), then any.
                // (A maker whose conveyor feeds another machine, a sheet Extruder's into a Panel Former, took a station's chassis bar it
                // could never deliver while the Extruder with a way waited: the Factory Showcase, 2026-11-14. Chains rank the same way.)
                var ovenPass = -1; // (the pass whose ovens were asked: each pass asks only its least queued oven, once)
                var split = SplitOf(c, t);
                var press = c.DefOf(t).IsBuildStation ? StationPress(world, c, net, t, o.What) : -1;
                if (press >= 0 && ConstructCraftingStall.Avoids(o, press))
                    press = -1; // (a stall's re-ask: any other press that leads to the station takes it first)
                for (var i = 0; i < net.MachineN * 2 && ask > 0; i++)
                {
                    var m = net.Machines[i % net.MachineN]; // (its way cached with the net: MachineWay)
                    if ((i < net.MachineN) != net.MachineWay[i % net.MachineN])
                        continue;
                    if (ConstructCraftingStall.Avoids(o, m))
                        continue; // (a stall's re-ask passes over the maker it stalled at, once: ConstructCraftingStall)
                    if (i >= net.MachineN && c.DefOf(t).IsBuildStation && c.DefOf(m) is { IsPress: true, IsLathe: false } && !ConstructLogisticsPlan.Leads(c, m, t))
                        continue; // (a station's part from a machine nothing at all leads from to its hold or pick pads never comes: Works II's east kit station asked the east Housing press for its Bearings, whose out run goes to the main station, and waited for good while the west station's pad filled with spare ones, 2026-12-01)
                    if (c.DefOf(t).IsBuildStation && o.What.IsPiece && c.DefOf(m).IsExtruder && BedPadRefuses(c, m, o.What.Key))
                        continue; // (its pieces roll across a bed onto a pick pad that could never hold this one, and wait on the bed for good: Works II's east kit station's 9.5 x 14.5 m Upper Deck Aft plate was asked of the north wide line, whose Laser Cutter rolls onto the station's smaller north pad, while the south line's rolls onto the pad that holds it, 2026-12-01)
                    if (press >= 0 && m != press && c.DefOf(m) is { IsPress: true, IsLathe: false })
                        continue; // (of the presses that lead to the station, the one StationPress chose: the west kit station's Circuit Boards went to the busy west Housing press, whose run also reaches it, while the Board press beside it stood idle, 2026-12-01)
                    if (c.DefOf(m).IsBakeOven)
                    {
                        var pass = i < net.MachineN ? 0 : 1;
                        if (ovenPass == pass)
                            continue;
                        ovenPass = pass;
                        if (LeastOven(world, c, t, net, pass == 0, o.What with { Count = (ushort)ask, Made = 0 }) is var lo and >= 0)
                            m = lo; // (of the ovens alike, the shortest queue: the yard's 31 frigate walls shared by lines A and B)
                    }
                    else if (split != LineSplit.First && o.Avoid == 0 && SplitClass(c.DefOf(m)) != 0 && (LooseRefusal(world, c, m) ?? WorkOrders.Refusal(world, c, m, o.What with { Count = (ushort)ask, Made = 0 }) ?? ConstructExtruder.NoFeed(world, c, m, o.What)) == null)
                    {
                        // (a station with a line each side of its bay: the order is shared over the alike machines of this pass, Sean 2026-11-27)
                        var got = SplitAsk(world, c, net, t, ref o, i < net.MachineN, m, ask, split, out var maker);
                        if (got > 0)
                        {
                            ask -= got;
                            if (state == CraftState.Waiting)
                                where = (ushort)maker;
                            continue;
                        }
                    }
                    var why = LooseRefusal(world, c, m) ?? ConstructExtruder.NoFeed(world, c, m, o.What) ?? WorkOrders.Queue(world, c, m, o.What with { Count = (ushort)ask, Made = 0 }, blanks: false); // (its inputs are chained just below: Asked; never asked of a machine that drops it loose)
                    if (why == null)
                    {
                        ConstructLogisticsPlan.Ranked(world, c, m, AskRank(c, t, o.What)); // (a High terminal's line goes ahead of Normal ones: phase 5)
                        ConstructLogisticsPlan.Asked(world, c, net, t, o, m, ask); // (the parts its recipe needs: asked of other machines)
                        o.Asked += (ushort)ask;
                        ask = 0;
                        if (state == CraftState.Waiting)
                            where = (ushort)m;
                    }
                    else if (refusal == null || Kin(c.DefOf(m), o.What))
                        refusal = why;
                }
                o.Avoid = 0; // (once: when nothing else took it, the next step asks every maker again)
                if (ask > 0 && c.DefOf(t).LinkKind != LinkKind.Dock && LinkPlan.AskRemote(world, c, owner, o.Id, false, def, ask) is var remote and > 0)
                {
                    o.Asked += (ushort)remote; // (a linked network makes or holds it: it comes by ship, linked-logistics.md 4.2)
                    ask -= remote;
                }
                if (ask > 0 && state == CraftState.Waiting)
                {
                    state = CraftState.Held;
                    note = "held: " + (refusal ?? "no linked machine makes it");
                }
            }
            if (state == CraftState.Waiting && o.Asked > 0)
            {
                state = CraftState.Queued;
                if (where == NoPart)
                    where = o.State == CraftState.Queued ? o.Where : NoPart;
                if (o.State == CraftState.Held && o.Note.StartsWith(LooseHeld, StringComparison.Ordinal))
                    (state, note) = (CraftState.Held, o.Note); // (said once below: kept, no text a step)
                else if ((o.State != CraftState.Queued || o.Age % 5 == 0) && LooseMaker(world, c, net, o) is var lm and >= 0)
                {
                    state = CraftState.Held;
                    where = (ushort)lm;
                    note = LooseHeld + LooseRefusal(world, c, lm);
                }
            }
            if (state == CraftState.Queued && o.Sent == 0 && held == 0 && ConstructLogistics.RidingFor(c, owner, o.Id) is var riders and > 0 && riders >= o.Asked)
            {
                // What its machine made for it is on the conveyors to this tray (leftovers 3: a station's note still read "queued at the
                // Assembler" while the container rode): said as riding, as a fetched piece is, until Arrived counts it in.
                state = CraftState.Riding;
                note = ConstructLogistics.HeldNote(c, t, o.Id) ?? (c.DefOf(t).IsBuildStation ? c.DefOf(t).StationNoHold ? RidingToPad : RidingToHold : "");
                if (note != (o.Note ?? ""))
                    changed = true;
            }
            if (state == CraftState.Waiting && o.Sent > 0)
            {
                state = CraftState.Riding;
                // A piece of it held at a Router says where, by the Router's name (phase 4c), looked at every fifth step as a queued note is.
                note = o.State == CraftState.Riding ? o.Note ?? "" : "";
                if (o.State != CraftState.Riding || o.Age++ % 5 == 0)
                    note = ConstructLogistics.HeldNote(c, t, o.Id) ?? (c.DefOf(t).IsBuildStation ? c.DefOf(t).StationNoHold ? RidingToPad : RidingToHold : "");
                if (note != (o.Note ?? ""))
                    changed = true;
            }
            if (state == CraftState.Queued)
            {
                // Why a queued order waits (its machine lacks an input), looked at every fifth step: the note is made only then.
                note = o.Note ?? "";
                if (o.State != CraftState.Queued || o.Age++ % 5 == 0)
                    note = ConstructLogistics.HeldNote(c, t, o.Id) // (a piece of it held at a Router, by its name: phase 4c)
                           ?? (where == NoPart ? LinkPlan.Note(c, owner, o.Id) : null) // (asked of a linked network: where it is, linked-logistics.md 4.2)
                           ?? ConstructLogisticsPlan.Note(world, c, t, o.Id) // (a chained input: the link nobody makes, or who makes it)
                           ?? (where < c.PartCount ? Starved(world, c, net, where, o.What) : "");
                if (o.Lost != 0 && note == "")
                    note = "a part went to storage: " + ConstructLogistics.ReasonText((LogiReason)o.Lost) + " - it is fetched from there";
                if (note != (o.Note ?? ""))
                    changed = true;
            }
            o.State = state;
            o.Where = where;
            o.Note = note;
            ConstructCraftingStall.Look(world, c, t, net, ref o, owner); // (queued for long with nothing coming: its asks taken back and asked again, Sean 2026-12-01)
            changed |= before != (o.State, o.Where, o.Got, o.Sent, o.Asked);
            if (world.ChainCount > 0 || o.Lines != null)
                changed |= ChainLines(world, c, t, ref o);
        }
        if (changed)
            world.CraftChanged(c);
    }

    // ---- The wire (CBodyKind.Craft) --------------------------------------------------------------------------------------

    /// <summary>Does a body hold a terminal with orders, or a store with claims?</summary>
    public static bool Any(ConstructWorld world, Construct c)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].Craft != null || world.StoreOf(c, i) is { Reserved: > 0 })
                return true;
        return false;
    }

    /// <summary>
    /// One body's terminals and claims: u16 body; u8 terminals, each u16 part, u8 n, n orders (the work order's 22 bytes, u16 id,
    /// u16 got, u8 state, u16 where, a note); then u8 stores, each u16 handle, u8 kinds, each a def (a piece by its key) and u16 count.
    /// </summary>
    public static void Write(PacketWriter w, ConstructWorld world, Construct c)
    {
        w.Begin(Msg.CBody).U8((byte)CBodyKind.Craft).U16(c.Id);
        var at = w.Length;
        w.U8(0);
        var n = 0;
        for (var i = 0; i < c.PartCount && n < 255; i++)
        {
            if (c.Parts[i].Craft is not { } q)
                continue;
            w.U16((ushort)i);
            var qat = w.Length;
            w.U8(0);
            var sent = 0;
            for (var k = 0; k < q.Count && w.Length < w.Capacity / 2; k++, sent++) // (96 chained orders could pass the writer's buffer: the oldest go, the rest show as their stock and orders arrive)
            {
                ref readonly var o = ref q.Items[k];
                var key = o.What.Key;
                if (o.What.Name != null)
                    w.U8(WorkOrders.NamedShape).U8(key.Material).U16(o.What.Count).Str(o.What.Name); // (protocol 260: a formed panel by its name, as a work order's)
                else
                    w.U8((byte)key.Shape).U32((uint)key.Mask).U32((uint)(key.Mask >> 32)).U16(key.W).U16(key.H).U16(key.L).U16(key.Wall).U8(key.Material).U16(o.What.Part).U16(o.What.Count);
                w.U16(o.Id).U16(o.Got).U8((byte)o.State).U16(o.Where).Str(o.Note ?? "");
                var lines = o.Lines ?? [];
                w.U8((byte)lines.Length).U8(o.LinesMore); // (protocol 268: the chain lines under its row)
                foreach (ref readonly var l in lines.AsSpan())
                {
                    w.U8(l.Depth);
                    ConstructStorage.WriteDef(w, l.Kind); // (by key, protocol 271: a press's blank is a run-time piece)
                    w.U16(l.Made).U16(l.Asked).U16(l.Maker).U16(l.Dest).U16(l.Stock).Str(l.Reason ?? "");
                }
            }
            w.PatchU8(qat, (byte)sent);
            n++;
        }
        w.PatchU8(at, (byte)n);
        at = w.Length;
        w.U8(0);
        n = 0;
        var res = world.Reserve;
        for (var i = 0; i < c.PartCount && n < 255; i++)
        {
            var h = c.Parts[i].Store;
            if (h == 0 || !IsStore(c.Parts[i].D))
                continue;
            w.U16(h);
            var kat = w.Length;
            w.U8(0);
            var kinds = 0;
            for (var j = 0; j < res.Count && kinds < 255; j++)
                if (res.Items[j].Store == h && res.Items[j].Count > 0)
                {
                    ConstructStorage.WriteDef(w, res.Items[j].Def);
                    w.U16(res.Items[j].Count);
                    kinds++;
                }
            w.PatchU8(kat, (byte)kinds);
            n++;
        }
        w.PatchU8(at, (byte)n);
    }

    private static readonly (ushort, ushort)[] ReadKinds = new (ushort, ushort)[255];

    public static void Read(ref PacketReader r, ConstructWorld world)
    {
        var id = r.U16();
        var c = world.Get(id);
        if (c != null)
            for (var i = 0; i < c.PartCount; i++)
                c.Parts[i].Craft = null; // (the server's word is the whole set)
        int terms = r.U8();
        for (var j = 0; j < terms; j++)
        {
            var part = r.U16();
            int n = r.U8();
            if (n > MaxOrders)
                throw new MalformedPacketException($"a terminal with {n} orders");
            var q = new CraftList();
            for (var k = 0; k < n; k++)
            {
                var shape = r.U8();
                CraftOrder o;
                byte mat;
                if (shape == WorkOrders.NamedShape)
                {
                    mat = r.U8();
                    var cnt = r.U16();
                    var nm = r.Text(ConstructParts.MaxRuntimeName);
                    var sub = nm.StartsWith(BakedParts.Prefix, StringComparison.Ordinal);
                    var skin = BakeKits.IsSkinName(nm);
                    if (!HullLoft.IsFormedName(nm) && !HullLoft.IsCutName(nm) && !Pressed.IsName(nm) && !AssembledParts.IsName(nm) && !sub && !skin)
                        throw new MalformedPacketException("a bad panel order");
                    o = new CraftOrder { What = new WorkOrder { Key = new ExtrusionKey(0, 0, 0, 0, mat, false, ExShape.Section), Part = AssembledParts.IsName(nm) ? (ushort)(AssembledParts.Def(nm)?.Id ?? ConstructParts.None) : sub ? (ushort)(BakeKits.SubOrder(nm, 1)?.Part ?? ConstructParts.None) : skin ? (ushort)(BakeKits.SkinOrder(BakeKits.SkinKey(nm)!, 1)?.Part ?? ConstructParts.None) : ConstructParts.None, Count = cnt, Name = nm } }; // (a skin bake by its skin's key, protocol 496) // (a sub-assembly by its baked key, protocol 489)
                    shape = 0;
                }
                else
                {
                    var mask = (ulong)r.U32() | (ulong)r.U32() << 32;
                    var kw = r.U16();
                    var kh = r.U16();
                    var kl = r.U16();
                    var wall = r.U16();
                    mat = r.U8();
                    o = new CraftOrder { What = new WorkOrder { Key = new ExtrusionKey(mask, kw, kh, kl, mat, false, (ExShape)shape, wall), Part = r.U16(), Count = r.U16() } };
                }
                o.Id = r.U16();
                o.Got = r.U16();
                var state = r.U8();
                o.Where = r.U16();
                o.Note = r.Text(255); // (the writer's Str cap: run 7, a row with two reasons lost its second on a client at 200)
                int ln = r.U8();
                o.LinesMore = r.U8();
                if (ln > ConstructLogisticsPlan.MaxLines)
                    throw new MalformedPacketException($"an order with {ln} chain lines");
                if (ln > 0)
                {
                    o.Lines = new ChainLine[ln];
                    for (var i = 0; i < ln; i++)
                    {
                        o.Lines[i] = new ChainLine { Depth = r.U8(), Kind = ConstructStorage.ReadDef(ref r), Made = r.U16(), Asked = r.U16(), Maker = r.U16(), Dest = r.U16(), Stock = r.U16(), Reason = r.Text(200) };
                        if (ConstructParts.Get(o.Lines[i].Kind) == null || o.Lines[i].Depth > ConstructLogisticsPlan.MaxDepth + 1)
                            throw new MalformedPacketException("a bad chain line");
                    }
                }
                if (shape > (byte)ExShape.Wing || state > (byte)CraftState.Held || mat > RecyclingTable.Current.Materials.Length || o.What.Part != ConstructParts.None && ConstructParts.Get(o.What.Part) == null)
                    throw new MalformedPacketException("a bad crafting order");
                o.State = (CraftState)state;
                q.Items[q.Count++] = o;
            }
            if (c != null && part < c.PartCount)
                c.Parts[part].Craft = q;
        }
        int stores = r.U8();
        for (var j = 0; j < stores; j++)
        {
            var h = r.U16();
            int kinds = r.U8();
            for (var k = 0; k < kinds; k++)
                ReadKinds[k] = (ConstructStorage.ReadDef(ref r), r.U16());
            if (world.StoreByHandle(h) is { } st)
                world.Reserve.ClientSet(st, ReadKinds.AsSpan(0, kinds));
        }
    }

    // ---- Saves (after a body's work orders: an older save ends before it) -------------------------------------------------

    public static (ushort Part, CraftList List)[]? Snapshot(Construct c)
    {
        List<(ushort, CraftList)>? o = null;
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].Craft is { Count: > 0 } q)
                (o ??= new()).Add(((ushort)i, new CraftList { Items = (CraftOrder[])q.Items.Clone(), Count = q.Count, NextId = q.NextId }));
        return o?.ToArray();
    }

    public static void WriteSave(SaveWriter w, (ushort Part, CraftList List)[] lists, WorldNames names)
    {
        w.U16((ushort)lists.Length);
        foreach (var (part, q) in lists)
        {
            w.U16(part).U16(q.NextId).U8((byte)q.Count);
            for (var k = 0; k < q.Count; k++)
            {
                ref readonly var o = ref q.Items[k];
                var key = o.What.Key;
                if (o.What.Name != null)
                    w.U8(WorkOrders.NamedShape).U16(o.What.Count).Str(o.What.Name); // (a formed panel: its name is its key and holds its material)
                else
                    w.U8((byte)key.Shape).U64(key.Mask).U16(key.W).U16(key.H).U16(key.L).U16(key.Wall).U8(key.Material).U16(names.Part(o.What.Part)).U16(o.What.Count);
                w.U16(o.Id).U16(o.Got).U16(o.Asked).U16(o.Sent); // (a part riding is saved with its conveyor and counts as it lands)
            }
        }
    }

    public static (ushort Part, CraftList List)[]? ReadSave(SaveReader r, int bodyEnd, WorldNamesRead names)
    {
        if (!r.Has(2) || r.Pos + 2 > bodyEnd)
            return null;
        int n = r.U16();
        var lists = new List<(ushort, CraftList)>(n);
        for (var j = 0; j < n; j++)
        {
            var part = r.U16();
            var q = new CraftList { NextId = Math.Max((ushort)1, r.U16()) };
            int count = r.U8();
            for (var k = 0; k < count; k++)
            {
                var shape = r.U8();
                if (shape == WorkOrders.NamedShape)
                {
                    var ncnt = r.U16();
                    var nm = r.Str();
                    var (nid, ngot, nasked, nsent) = (r.U16(), r.U16(), r.U16(), r.U16());
                    var pressedWhat = Pressed.IsName(nm) ? WorkOrders.PressedOrder(nm, ncnt) : AssembledParts.Order(nm, ncnt) ?? BakeKits.SubOrder(nm, ncnt) ?? (BakeKits.SkinKey(nm) is { } sk ? BakeKits.SkinOrder(sk, ncnt) : null); // (a skin bake by its skin's key: BakeKits.Skins.cs) // (a sub-assembly by its baked key too) // (a pressed part's order, Press phase 4; a rack or a design by its key)
                    if (ncnt is 0 or > WorkOrders.MaxCount || !HullLoft.IsFormedName(nm) && !HullLoft.IsCutName(nm) && pressedWhat == null || nm.Length > ConstructParts.MaxRuntimeName || q.Count >= MaxOrders)
                    {
                        if (pressedWhat == null && BakeKits.IsSkinName(nm))
                            Console.WriteLine($"[crafting] a saved line for {nm} is left out: its skin can't be made");
                        if (pressedWhat == null && nm.StartsWith(BakedParts.Prefix, StringComparison.Ordinal))
                            Console.WriteLine($"[crafting] a saved line for the sub-assembly {nm} is left out: this build splits no kit into it (BakeKits.Subs.cs)");
                        continue;
                    }
                    q.Items[q.Count++] = new CraftOrder { What = pressedWhat ?? ConstructPanelFormer.Order(nm, ncnt), Id = nid, Got = Math.Min(ncnt, ngot), Sent = nsent, Asked = nasked, Where = NoPart, Note = "", Def = ConstructParts.None };
                    continue;
                }
                var mask = r.U64();
                var kw = r.U16();
                var kh = r.U16();
                var kl = r.U16();
                var wall = r.U16();
                var mat = names.Material(r.U8());
                var pn = r.U16();
                var def = pn == ushort.MaxValue ? ConstructParts.None : names.Part(pn, "a crafting order");
                var cnt = r.U16();
                var oid = r.U16();
                var got = r.U16();
                var asked = r.U16();
                var sent = r.U16();
                if (shape > (byte)ExShape.Wing || cnt is 0 or > WorkOrders.MaxCount || pn != ushort.MaxValue && def == ConstructParts.None || pn == ushort.MaxValue && mat == 0 || q.Count >= MaxOrders)
                    continue; // (what this build can't make or name is left out)
                q.Items[q.Count++] = new CraftOrder
                {
                    What = new WorkOrder { Key = new ExtrusionKey(mask, kw, kh, kl, mat, false, (ExShape)shape, wall), Part = def, Count = cnt },
                    Id = oid, Got = Math.Min(cnt, got), Sent = sent, Asked = asked, Where = NoPart, Note = "", Def = ConstructParts.None,
                };
            }
            lists.Add((part, q));
        }
        return lists.ToArray();
    }

    /// <summary>Puts a save's lists on the body's terminals; their claims are made again at the next step.</summary>
    public static void Apply(ConstructWorld world, Construct c, (ushort Part, CraftList List)[] lists)
    {
        foreach (var (part, q) in lists)
            if (part < c.PartCount && c.DefOf(part).IsCraftTerminal && q.Count > 0)
            {
                c.Parts[part].Craft = q;
                world.CraftOpened(c);
            }
    }
}

/// <summary>The Crafting Terminal's side of the world (ConstructCrafting.cs, ConstructReserve.cs).</summary>
public sealed partial class ConstructWorld
{
    public readonly ConstructReserve Reserve = new(); // claims on stock (server: the truth; client: as heard)
    public readonly Dictionary<ushort, CraftNet> CraftNets = new(); // each terminal's network, by its store handle (a cache)
    public readonly List<ushort> CraftOpen = new(16); // server: bodies with open orders (the 2 Hz step walks only these)
    public readonly List<ushort> CraftDirty = new(16); // bodies whose orders or claims changed (CBodyKind.Craft)
    public int CraftTicks;

    public void CraftOpened(Construct c)
    {
        if (!CraftOpen.Contains(c.Id))
            CraftOpen.Add(c.Id);
    }

    public void CraftChanged(Construct c)
    {
        if (!CraftDirty.Contains(c.Id))
            CraftDirty.Add(c.Id);
    }

    /// <summary>A live store by its handle, or null.</summary>
    public CStore? StoreByHandle(ushort h) => h != 0 && h <= MaxStores && Stores[h].Live ? Stores[h] : null;
}
