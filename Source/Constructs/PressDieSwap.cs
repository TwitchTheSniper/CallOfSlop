namespace CallOfSlop;

/// <summary>
/// A press swaps its die for its orders (the Zero Day works: four Presses, ten die families): when the head order of a press's queue
/// needs a die the press doesn't hold, a chute into the press from a store that holds that die (a Die Rack, a Block Rack) brings it, and
/// the old die goes back onto the rack the new one came from, as an Assembler Core's Tool Bay swaps tool blocks
/// (the retired Assembler Tool Bay's). So a press with a chute from a rack of dies takes an order for any die on that rack
/// (<see cref="WorkOrders.Refusal"/>). The take happens at the chute's move, the swap at the start of the next step (a chute moves inside
/// the routes' own loop, where parts can't come and go: <see cref="Feed"/>). A swap starts only while no stroke is running: the head
/// order's die isn't fitted, so no bay is ready. Server only; nothing allocates.
/// </summary>
public static partial class ConstructPress
{
    /// <summary>The die the head order of a press's queue needs when the press doesn't hold it; null when it holds it, or has no order.</summary>
    public static PressDie? DieWanted(Construct c, int part)
    {
        if ((uint)part >= (uint)c.PartCount || c.Parts[part].D is not { IsPress: true, IsLathe: false } || c.Parts[part].Orders is not { Bill: false, Count: > 0 } q
            || Pressed.SpecOf(q.Head) is not { } spec)
            return null;
        return ReferenceEquals(SizedDieOf(PressTable.Current, c, part), spec.Die) ? null : spec.Die;
    }

    /// <summary>Is <paramref name="def"/> a die of the family <paramref name="die"/> that fits this press's die slot?</summary>
    internal static bool IsDieFor(ConstructPartDef def, PressDie die, ConstructPartDef press) =>
        def.IsPressDie && def.DieFamily == die.Family && press.PressDieSocket >= 0 && DieClassOf(def) == press.Sockets[press.PressDieSocket].Class;

    /// <summary>A slot of a store holding a die of the family <paramref name="die"/> for this press, or -1.</summary>
    internal static int DieSlot(CStore st, PressDie die, ConstructPartDef press)
    {
        for (var k = 0; k < st.SlotCount; k++)
            if (st.Count[k] > 0 && ConstructParts.Get(st.Def[k]) is { } d && IsDieFor(d, die, press))
                return k;
        return -1;
    }

    /// <summary>
    /// The next press after cursor <paramref name="k"/> that a chute from store <paramref name="rack"/> of <paramref name="rackBody"/> feeds
    /// (its body's chutes first, then world links); false when there are no more. Start with k = 0.
    /// </summary>
    private static bool NextFed(ConstructWorld world, Construct rackBody, int rack, ref int k, out Construct? body, out int press)
    {
        for (; k < rackBody.RouteCount; k++)
        {
            ref readonly var r = ref rackBody.Routes[k];
            if (r.Type == RouteType.Chute && r.Source == rack && (uint)r.To < (uint)rackBody.PartCount && rackBody.Parts[r.To].D is { IsPress: true, IsLathe: false })
            {
                (body, press) = (rackBody, r.To);
                k++;
                return true;
            }
        }
        for (; k - rackBody.RouteCount < world.WorldLinkCount; k++)
        {
            ref readonly var l = ref world.WorldLinks[k - rackBody.RouteCount];
            if (l.Type == RouteType.Chute && l.BodyFrom == rackBody.Id && l.From == rack && world.Get(l.BodyTo) is { } to && l.To < to.PartCount && to.Parts[l.To].D is { IsPress: true, IsLathe: false })
            {
                (body, press) = (to, l.To);
                k++;
                return true;
            }
        }
        (body, press) = (null, -1);
        return false;
    }

    /// <summary>
    /// Another press a chute from the same store feeds (a rack shared by several presses) that holds a die of the family
    /// <paramref name="die"/> for <paramref name="press"/>'s slot: it gives the die back to the rack once its own head order doesn't need it
    /// (<see cref="ChuteSwap"/>). Its body and part; false when none does.
    /// </summary>
    private static bool SiblingHolding(ConstructWorld world, Construct rackBody, int rack, Construct c, int press, PressDie die, out Construct? holder, out int at)
    {
        (holder, at) = (null, -1);
        if (world.StoreOf(rackBody, rack) is not { SlotCount: > 0 })
            return false; // (a store with no slots never holds a die: a copper bin chuted into a Board and a Button press is no die rack between them, 2026-11-23)
        var d = c.DefOf(press);
        for (var k = 0; NextFed(world, rackBody, rack, ref k, out holder, out at);)
            if (!(ReferenceEquals(holder, c) && at == press) && DieIn(holder!, at) is var i and >= 0 && IsDieFor(holder!.Parts[i].D, die, d))
                return true;
        return false;
    }

    /// <summary>Does another press this store feeds want a die of <paramref name="def"/>'s family for its head order? (It is kept for that one.)</summary>
    private static bool SiblingWants(ConstructWorld world, Construct rackBody, int rack, Construct c, int press, ConstructPartDef def)
    {
        for (var k = 0; NextFed(world, rackBody, rack, ref k, out var other, out var at);)
            if (!(ReferenceEquals(other, c) && at == press) && DieWanted(other!, at) is { } want && want.Family == def.DieFamily)
                return true;
        return false;
    }

    /// <summary>
    /// The store a chute into this press takes from that holds a die of the family <paramref name="die"/> (the rack a swap would take it
    /// from), or feeds another press holding one that gives it back when done: its body and part; false when none does. For order checks, not a tick.
    /// </summary>
    public static bool DieRackOf(ConstructWorld world, Construct c, int part, PressDie die, out Construct? rackBody, out int rack)
    {
        var d = c.DefOf(part);
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref readonly var r = ref c.Routes[k];
            if (r.Type == RouteType.Chute && r.To == part && (uint)r.Source < (uint)c.PartCount && world.StoreOf(c, r.Source) is { } st
                && (DieSlot(st, die, d) >= 0 || SiblingHolding(world, c, r.Source, c, part, die, out _, out _)))
            {
                (rackBody, rack) = (c, r.Source);
                return true;
            }
        }
        for (var k = 0; k < world.WorldLinkCount; k++)
        {
            ref readonly var l = ref world.WorldLinks[k];
            if (l.Type == RouteType.Chute && l.BodyTo == c.Id && l.To == part && world.Get(l.BodyFrom) is { } from && l.From < from.PartCount
                && world.StoreOf(from, l.From) is { } st && (DieSlot(st, die, d) >= 0 || SiblingHolding(world, from, l.From, c, part, die, out _, out _)))
            {
                (rackBody, rack) = (from, l.From);
                return true;
            }
        }
        return ConstructLifters.ArmDieRack(world, c, part, die, out rackBody, out rack); // (a Loader Arm reaching the press and a die rack: PressDieArm.cs)
    }

    /// <summary>Server: what the last die turned away says nothing now (a die changed in place by a Loader Arm, PressDieArm.cs).</summary>
    public static void ClearRefusal(ConstructWorld world, CStore st) => SetRefusal(world, st, 0, BayRefuse.None);

    /// <summary>
    /// Server: a press whose head order needs a die it doesn't hold presses first a later order its fitted die makes, whose blank is
    /// already in a bay (a swap costs two carries): that order moves to the head. True when one did.
    /// </summary>
    public static bool DieFirst(ConstructWorld world, Construct c, int part)
    {
        if (c.Parts[part].Orders is not { Bill: false, Count: > 1 } q || SizedDieOf(PressTable.Current, c, part) is not { } held || DieWanted(c, part) == null)
            return false;
        var bays = c.DefOf(part).PressBays.Length;
        for (var k = 1; k < q.Count; k++)
        {
            if (Pressed.SpecOf(q.Items[k]) is not { } spec || !ReferenceEquals(spec.Die, held))
                continue;
            var ready = false;
            for (var b = 0; b < bays && !ready; b++)
                ready = b != HopperBay && PieceIn(c, part, b) is var i and >= 0 && (c.Parts[i].D.ExKey with { Growing = false }) == spec.Blank;
            if (!ready)
                continue;
            var o = q.Items[k];
            Array.Copy(q.Items, 0, q.Items, 1, k);
            q.Items[0] = o;
            world.OrdersChanged(c);
            Console.WriteLine($"[press] the {c.DefOf(part).Name} presses its {o.Count} x {o.Name ?? ConstructParts.Def(o.Part).Name} on the {held.Family} Die it holds before it swaps");
            return true;
        }
        return false;
    }

    /// <summary>
    /// Server: a blank at a press's door (the lead piece of a conveyor into it) that a bay turned away as "not its order", while no bay holds
    /// a blank: a later order of the queue that takes that blank goes to the head, so the press works what has reached it. Without this, a
    /// small press pair on Zero Day Works II jammed for good (Sean, 2026-11-27): the Housing press swapped to its Gear Die for a Drive Bell's
    /// Gear Sets, the Drive Core M blanks already made for it reached its door first, and the Gear Set blanks queued behind them on the same
    /// run. The order taken must be one the press can run: its die fitted, or on a rack or Die Wall it swaps from. True when one moved.
    /// </summary>
    public static bool DoorFirst(ConstructWorld world, Construct c, int part, ConstructPartDef blank) => DoorFirst(world, c, part, blank, out _);

    /// <summary>As above; <paramref name="spare"/>: no order of any press of the body takes the blank (it is set down off the run, ConstructConveyor).</summary>
    public static bool DoorFirst(ConstructWorld world, Construct c, int part, ConstructPartDef blank, out bool spare)
    {
        spare = false;
        if (!blank.IsExtrusion || c.Parts[part].Broken || c.Parts[part].Orders is not { Bill: false } q || world.StoreOf(c, part) is not { } st)
            return false;
        if (st.DoorAt != 0 && MoverPhysics.Clock - st.DoorAt < DoorEvery)
            return false; // (at most once a second a press: a blocked door is asked every tick, and two orders' blanks never trade the head back and forth)
        st.DoorAt = Math.Max(1u, MoverPhysics.Clock);
        if (!ConstructPress.Keeps(world, c, part, blank))
        {
            var bk = blank.ExKey with { Growing = false };
            if (Adopt(world, c, part, q, st, bk))
            {
                st.WrongAt = 0;
                return true; // (no order here takes it: one of another press's comes here)
            }
            spare = !AnyOrderTakes(c, bk);
            if (spare || q.Count == 0 || HeadReady(c, part, q))
                return false; // (a spare is set down off the run at once; a press with nothing queued, or its head's blank in a bay or at another door, isn't held by it)
            if (!Waited(st))
                return false;
            if (ClearBlank(world, c, part, q, st, bk, "at its door"))
                return true;
            spare = true; // (nothing here can press it: it is set down off the run, so the blanks behind it go in)
            return false;
        }
        if (q.Count < 1)
            return false;
        var d = c.DefOf(part);
        for (var b = 0; b < d.PressBays.Length; b++)
            if (b != HopperBay && PieceIn(c, part, b) is var pi and >= 0)
            {
                // (a blank in: the press works it first; the door's piece waits its turn)
                var bayKey = c.DefOf(pi).ExKey with { Growing = false };
                if (BayFirst(world, c, part, q, st, bayKey))
                {
                    st.WrongAt = 0;
                    return true;
                }
                if (ConstructPress.Keeps(world, c, part, c.DefOf(pi)) || !Waited(st))
                    return false;
                return ClearBlank(world, c, part, q, st, bayKey, "in its bay"); // (no order of its queue takes the blank in its bay: it is pressed out of the way)
            }
        st.WrongAt = 0;
        if (q.Count < 2)
            return false;
        if (SizedDieOf(PressTable.Current, c, part) is not { } held)
            return false; // (no die fitted: a swap is under way for the head order, whose die must find it the head when it docks)
        var key = blank.ExKey with { Growing = false };
        if (Pressed.SpecOf(q.Head) is { } head && (key == head.Blank || HeadAtDoor(c, part, head.Blank)))
            return false; // (the head's own blank is at this door or another: refused for its size or room, or it goes in from there)
        for (var k = 1; k < q.Count; k++)
        {
            if (Pressed.SpecOf(q.Items[k]) is not { } spec || spec.Blank != key)
                continue;
            if (!ReferenceEquals(spec.Die, held) && !DieRackOf(world, c, part, spec.Die, out _, out _))
                continue; // (no die for it in reach: promoting it would stand the press still)
            var o = q.Items[k];
            Array.Copy(q.Items, 0, q.Items, 1, k);
            q.Items[0] = o;
            world.OrdersChanged(c);
            ClearRefusal(world, st);
            Console.WriteLine($"[press] the {d.Name} takes its {o.Count} x {o.Name ?? ConstructParts.Def(o.Part).Name} first: its blank is at the door, ahead of the head order's");
            return true;
        }
        return false;
    }

    /// <summary>
    /// Server: a blank at press <paramref name="part"/>'s door that no order of its queue takes (its order was shared out again to another
    /// press of the station's lines while it rode, or its press made one spare): one piece of a terminal's order for it on another press of
    /// the body, that press's blank not at its own door or in a bay, comes here as an order of one, at the head, so the press works the
    /// blank that reached it. Without this the spare stood at the door for good and every blank behind it on the run waited (Works II's
    /// lane presses, a laminate Button blank at the Ring press and a Bulkhead Light housing at the Button press, 2026-11-30). Only a
    /// terminal's order (Chain 0): a chained one counts its blanks by its link. The press must run it: its die fitted, or in reach. True when one came.
    /// </summary>
    private static bool Adopt(ConstructWorld world, Construct c, int part, OrderList q, CStore st, ExtrusionKey key)
    {
        if (q.Count >= WorkOrders.MaxOrders || AnyBlankIn(c, part))
            return false; // (a blank in: the press works it first)
        var d = c.DefOf(part);
        var held = SizedDieOf(PressTable.Current, c, part);
        for (var m = 0; m < c.PartCount; m++)
        {
            if (m == part || c.DefOf(m) is not { IsPress: true, IsLathe: false } || c.Parts[m].Orders is not { Bill: false, Count: > 0 } mq)
                continue;
            for (var k = 0; k < mq.Count; k++)
            {
                ref var o = ref mq.Items[k];
                if (o.Chain != 0 || o.Left <= 0 || Pressed.SpecOf(o) is not { } spec || spec.Blank != key)
                    continue;
                if (!ReferenceEquals(spec.Die, held) && !DieRackOf(world, c, part, spec.Die, out _, out _))
                    continue; // (no die for it in reach here)
                if (k == 0 && (HeadAtDoor(c, m, key) || AnyBlankIn(c, m)))
                    continue; // (its own blank is there: it works it)
                if (!SameStations(c, m, part))
                    continue; // (what it presses here would never reach the station that asked: Works II's east Board press took the west kit station's Circuit Board from the west Housing press, and the Space Suit Locker kit waited for good, 2026-12-01)
                var one = o with { Count = 1, Made = 0 };
                if (o.Left <= 1)
                    mq.RemoveAt(k);
                else
                {
                    o.Count--;
                    mq.Recount();
                }
                q.Add(one);
                Array.Copy(q.Items, 0, q.Items, 1, q.Count - 1);
                q.Items[0] = one;
                world.OrdersChanged(c);
                ClearRefusal(world, st);
                Console.WriteLine($"[press] the {d.Name} {part} takes 1 x {one.Name ?? ConstructParts.Def(one.Part)?.Name} from the {c.DefOf(m).Name} {m}: its blank is at this door, and no order here takes it");
                return true;
            }
        }
        return false;
    }

    /// <summary>Server ticks a press waits with a blank no order of its queue takes, at its door or in a bay, before it presses that blank out of the way (<see cref="ClearBlank"/>).</summary>
    private const uint WrongWait = 10 * World.TickRate;

    /// <summary>Has the press stood with a blank no order of its takes for <see cref="WrongWait"/>? The first look starts the clock.</summary>
    private static bool Waited(CStore st)
    {
        if (st.WrongAt == 0)
        {
            st.WrongAt = Math.Max(1u, MoverPhysics.Clock);
            return false;
        }
        return MoverPhysics.Clock - st.WrongAt >= WrongWait;
    }

    /// <summary>Is the head order's blank in a bay, or the lead piece at one of the press's doors? (Then a wrong blank at another door holds nothing up.)</summary>
    private static bool HeadReady(Construct c, int part, OrderList q)
    {
        if (Pressed.SpecOf(q.Head) is not { } head)
            return false;
        var d = c.DefOf(part);
        for (var b = 0; b < d.PressBays.Length; b++)
            if (b != HopperBay && PieceIn(c, part, b) is var i and >= 0 && (c.Parts[i].D.ExKey with { Growing = false }) == head.Blank)
                return true;
        return HeadAtDoor(c, part, head.Blank);
    }

    /// <summary>
    /// Server: press <paramref name="part"/> holds a blank of <paramref name="key"/> (in a bay, or the lead piece at its door) that no order of
    /// its queue takes, and nothing moved it on in <see cref="WrongWait"/>: an order of one to press it into whatever a die makes of it goes to
    /// the head, the die it holds first, else one it swaps from a rack or Die Wall in reach, a pattern that needs no part in bay 2. The part
    /// it makes is surplus, but the press is clear again: a press standing for good with the wrong stock in front of it froze its line
    /// (Sean, 2026-12-01: Works II's Gear press held Bearing blanks under its Gear Die, its Gear Set blank queued behind them). True when one was queued.
    /// </summary>
    private static bool ClearBlank(ConstructWorld world, Construct c, int part, OrderList q, CStore st, ExtrusionKey key, string where)
    {
        st.WrongAt = 0; // (looked at once a wait: a press that can't clear it says so again after the next wait, not every second)
        var held = SizedDieOf(PressTable.Current, c, part);
        WorkOrder? found = held != null ? ClearOrder(world, c, part, held, key) : null;
        if (found == null)
            foreach (var die in PressTable.Current.Dies)
                if (!ReferenceEquals(die, held) && ClearOrder(world, c, part, die, key) is { } o && DieRackOf(world, c, part, die, out _, out _))
                {
                    found = o;
                    break;
                }
        var d = c.DefOf(part);
        var label = $"{Extrusion.Label(key)}";
        if (found is not { } one)
        {
            Console.WriteLine($"[press] the {d.Name} {part} holds a {label} {where} that no order of its takes, and no die in reach presses it");
            return false;
        }
        q.Add(one);
        Array.Copy(q.Items, 0, q.Items, 1, q.Count - 1);
        q.Items[0] = one;
        world.OrdersChanged(c);
        ClearRefusal(world, st);
        Console.WriteLine($"[press] the {d.Name} {part} presses the {label} {where}, which no order of its takes, into a spare {ConstructCrafting.NameOf(one)} to clear itself");
        return true;
    }

    /// <summary>An order of one that die <paramref name="die"/> presses from a blank of <paramref name="key"/> on this press with no part kit, or null. For a rare look, not a tick.</summary>
    private static WorkOrder? ClearOrder(ConstructWorld world, Construct c, int part, PressDie die, in ExtrusionKey key)
    {
        if (Pressed.SectionOf(key) is not (var section and >= 0) || Array.IndexOf(die.Blanks, section) < 0 || Array.IndexOf(die.Materials, key.Material) < 0)
            return null;
        if (die.PatternFor(key, out var preset) is not { } pattern || !Pressed.Fits(die, pattern, key))
            return null;
        if (pattern.Bay2 is { } kit && Pressed.Bay2For(pattern, key) > 0 && (kit.Part != null || !KitMaterialReaches(world, c, part, kit.Material)))
            return null; // (a part kit would stand it still again; a bulk kit only when a chute brings that material)
        WorkOrder? o = preset != null ? new WorkOrder { Part = (ushort)preset.Id, Count = 1 } : WorkOrders.PressedOrder(Pressed.KeyOf(die, pattern, key), 1);
        if (o is not { } w || Pressed.SpecOf(w) is not { } spec || !ReferenceEquals(spec.Die, die) || spec.Blank != key)
            return null;
        return WorkOrders.Refusal(world, c, part, w) == null ? w : null;
    }

    /// <summary>Do presses <paramref name="a"/> and <paramref name="b"/> lead to the same build stations? (An order's line carries no owner: it may move only where its part still reaches whoever asked.)</summary>
    private static bool SameStations(Construct c, int a, int b)
    {
        for (var s = 0; s < c.PartCount; s++)
            if (c.DefOf(s).IsBuildStation && ConstructLogisticsPlan.Leads(c, a, s) && !ConstructLogisticsPlan.Leads(c, b, s))
                return false;
        return true;
    }

    /// <summary>
    /// A blank in a bay that the head order doesn't take (a later order's, gone in while the head waited for its own): the first order of
    /// the queue that takes it goes to the head, its die fitted or in reach, so the press works what it holds. Works II's Button press held a
    /// Bakelite Switch blank in its bay under its Housing Die for a Bulkhead Light whose blank stood behind its door (2026-11-30). True when one moved.
    /// </summary>
    private static bool BayFirst(ConstructWorld world, Construct c, int part, OrderList q, CStore st, ExtrusionKey key)
    {
        if (q.Count < 2 || Pressed.SpecOf(q.Head) is not { } head || head.Blank == key)
            return false;
        var held = SizedDieOf(PressTable.Current, c, part);
        for (var k = 1; k < q.Count; k++)
        {
            if (Pressed.SpecOf(q.Items[k]) is not { } spec || spec.Blank != key)
                continue;
            if (!ReferenceEquals(spec.Die, held) && !DieRackOf(world, c, part, spec.Die, out _, out _))
                continue;
            var o = q.Items[k];
            Array.Copy(q.Items, 0, q.Items, 1, k);
            q.Items[0] = o;
            world.OrdersChanged(c);
            ClearRefusal(world, st);
            Console.WriteLine($"[press] the {c.DefOf(part).Name} {part} takes its {o.Count} x {o.Name ?? ConstructParts.Def(o.Part)?.Name} first: its blank is in a bay, the head order's isn't");
            return true;
        }
        return false;
    }

    /// <summary>Does an order of any press of the body take a blank of <paramref name="key"/>? (Once a second at most a blocked door.)</summary>
    private static bool AnyOrderTakes(Construct c, in ExtrusionKey key)
    {
        for (var m = 0; m < c.PartCount; m++)
            if (c.DefOf(m) is { IsPress: true, IsLathe: false } && c.Parts[m].Orders is { Bill: false, Count: > 0 } mq)
                for (var k = 0; k < mq.Count; k++)
                    if (mq.Items[k].Left > 0 && Pressed.SpecOf(mq.Items[k]) is { } spec && spec.Blank == key)
                        return true;
        return false;
    }

    /// <summary>Does any bay of press <paramref name="part"/> but the kit hopper hold a piece?</summary>
    private static bool AnyBlankIn(Construct c, int part)
    {
        var d = c.DefOf(part);
        for (var b = 0; b < d.PressBays.Length; b++)
            if (b != HopperBay && PieceIn(c, part, b) >= 0)
                return true;
        return false;
    }

    /// <summary>
    /// Is the head order's blank riding a conveyor into the press (anywhere on it, not only at the door), or on any link on its way here (sent
    /// to its store: an Extruder's run, a turntable)? Counting only the last link, a blank still on the Extruder's run was asked again and
    /// the spare, its order done when it came, stood at the door of Works II's Ring and Button presses for good (2026-11-30).
    /// </summary>
    internal static bool HeadBlankComing(Construct c, int part)
    {
        if (c.Parts[part].Orders is not { Bill: false, Count: > 0 } q || Pressed.SpecOf(q.Head) is not { } spec)
            return false;
        var store = c.Parts[part].Store;
        for (var i = 0; i < c.ConveyedCount; i++)
            if (c.Conveyed[i].Route is var k && k < c.RouteCount && c.Routes[k].Type == RouteType.Conveyor
                && (store != 0 && c.Conveyed[i].Dest == store || (MachineBlocks.Owner(c, c.Routes[k].To) is var o && o >= 0 ? o : c.Routes[k].To) == part)
                && ConstructParts.Def(c.Conveyed[i].Def) is { IsExtrusion: true } rd && (rd.ExKey with { Growing = false }) == spec.Blank)
                return true;
        return false;
    }

    /// <summary>Server ticks between two looks of <see cref="DoorFirst"/> at one press.</summary>
    private const uint DoorEvery = World.TickRate;

    /// <summary>Is a blank of key <paramref name="want"/> the lead piece on any conveyor into press <paramref name="part"/>? (Riders are kept grouped by link, the lead first.)</summary>
    private static bool HeadAtDoor(Construct c, int part, in ExtrusionKey want)
    {
        var prev = -1;
        for (var i = 0; i < c.ConveyedCount; i++)
        {
            int k = c.Conveyed[i].Route;
            if (k == prev)
                continue;
            prev = k;
            if (k < c.RouteCount && c.Routes[k].Type == RouteType.Conveyor && c.Routes[k].To == part
                && ConstructParts.Def(c.Conveyed[i].Def) is { IsExtrusion: true } rd && (rd.ExKey with { Growing = false }) == want)
                return true;
        }
        return false;
    }

    /// <summary>
    /// A chute's move from a store into a press whose head order needs another die: that die, if the store holds one and the old die has a
    /// slot to go back to. True when one is on its way (it docks at the start of the next step).
    /// </summary>
    private static bool ChuteSwap(ConstructWorld world, Construct cf, int from, CStore src, Construct ct, int to)
    {
        if (DieWanted(ct, to) is not { } want || ct.Dirty)
            return false;
        foreach (var f in world.PressFeeds)
            if (f.ToBody == ct.Id && f.ToPart == to && f.Die != ConstructParts.None)
                return false; // (one is on its way already)
        var d = ct.DefOf(to);
        var slot = DieSlot(src, want, d);
        if (world.PressFeeds.Count >= world.PressFeeds.Capacity)
            return false;
        if (slot < 0)
        {
            // Not on the rack: another press this rack feeds may hold it. It gives it back once its own head order doesn't need it.
            if (SiblingHolding(world, cf, from, ct, to, want, out var holder, out var press) && !ReferenceEquals(DieOfHead(holder!, press), want)
                && FreeDieSlot(world, cf, from, holder!.Parts[DieIn(holder, press)].D) >= 0)
            {
                foreach (var f in world.PressFeeds)
                    if (f.Return && f.FromBody == holder.Id && f.FromPart == press)
                        return false;
                world.PressFeeds.Add(new Feed(holder.Id, (ushort)press, cf.Id, (ushort)from, (ushort)holder.Parts[DieIn(holder, press)].D.Id, Return: true));
            }
            return false; // (the next move takes it off the rack)
        }
        var old = DieIn(ct, to);
        if (old >= 0)
        {
            // The old die needs a slot on this store: the new one's, once emptied, or another that takes it.
            var oldDef = ct.Parts[old].D;
            var cd = cf.DefOf(from);
            var room = src.Count[slot] == 1 && ConstructStorage.Fits(cd.Slots[slot], oldDef, out _) && (!oldDef.PhysicsOnly || ConstructStorage.RackHolds(cd.Slots[slot], oldDef));
            for (var t = 0; t < src.SlotCount && !room; t++)
                room = ConstructStorage.Check(cd, src, t, oldDef, out _) == SlotCheck.Ok;
            if (!room)
                return false;
        }
        if (world.TakeOut(cf, from, slot) is not { } moved)
            return false;
        world.PressFeeds.Add(new Feed(cf.Id, (ushort)from, ct.Id, (ushort)to, (ushort)moved.Id, Swap: true));
        return true;
    }

    /// <summary>
    /// A swap's delivery: the old die (if any) goes back onto the store the new one came from, and the new one goes into the slot. What
    /// can't go where it should goes back to its store, else onto the press's tray; never lost silently. The part index it removed from
    /// the press's body (the old die), or -1.
    /// </summary>
    private static int DeliverSwap(ConstructWorld world, Construct to, in Feed f, ConstructPartDef die)
    {
        var from = world.Get(f.FromBody);
        if (from is { Dirty: true })
            from.Rebuild();
        int fromPart = from != null && f.FromPart < from.PartCount && world.StoreOf(from, f.FromPart) != null ? f.FromPart : -1;
        int press = f.ToPart, removed = -1;
        if (DieIn(to, press) is var old and >= 0)
        {
            var oldDef = to.Parts[old].D;
            if (ReferenceEquals(oldDef, die) || from == null || fromPart < 0 || FreeDieSlot(world, from, fromPart, oldDef) is not (>= 0 and var slot))
            {
                DieBack(world, from, fromPart, to, press, die);
                if (!ReferenceEquals(oldDef, die))
                    Console.WriteLine($"[press] the {to.Parts[press].D.Name} keeps its {oldDef.Name}: no room for it on the rack the {die.Name} came from");
                return -1;
            }
            world.SetIn(from, fromPart, slot, oldDef);
            var sameBody = ReferenceEquals(from, to);
            world.RemovePart(to, old);
            removed = old;
            if (old < press)
                press--;
            if (sameBody && old < fromPart)
                fromPart--;
            if (to.Dirty)
                to.Rebuild();
            if (press >= to.PartCount || !to.Parts[press].D.IsPress)
            {
                DieBack(world, from, fromPart, null, -1, die); // (the press came off with it: a part that held them together went)
                return removed;
            }
        }
        if (!FitDie(world, to, press, die))
        {
            DieBack(world, from, fromPart, to, press, die);
            Console.WriteLine($"[press] the {die.Name} can't go into the {to.Parts[press].D.Name}'s die slot");
        }
        return removed;
    }

    /// <summary>The die a press's head order needs, or null (no order).</summary>
    internal static PressDie? DieOfHead(Construct c, int part) =>
        c.Parts[part].Orders is { Bill: false, Count: > 0 } q && Pressed.SpecOf(q.Head) is { } spec ? spec.Die : null;

    /// <summary>
    /// A give-back's delivery: the die leaves press <see cref="Feed.FromPart"/> for the rack <see cref="Feed.ToPart"/>, unless the press's
    /// head order needs it now. The part index it removed from the press's body, or -1.
    /// </summary>
    private static int DeliverReturn(ConstructWorld world, in Feed f)
    {
        if (world.Get(f.FromBody) is not { } c || world.Get(f.ToBody) is not { } rb)
            return -1;
        if (c.Dirty)
            c.Rebuild();
        if (rb.Dirty)
            rb.Rebuild();
        if (f.FromPart >= c.PartCount || !c.Parts[f.FromPart].D.IsPress || DieIn(c, f.FromPart) is not (>= 0 and var die) || c.Parts[die].D.Id != f.Die
            || f.ToPart >= rb.PartCount || world.StoreOf(rb, f.ToPart) == null)
            return -1;
        var def = c.Parts[die].D;
        if (DieOfHead(c, f.FromPart) is { } head && head.Family == def.DieFamily)
            return -1; // (it got an order for this die meanwhile)
        if (FreeDieSlot(world, rb, f.ToPart, def) is not (>= 0 and var slot) || world.SetIn(rb, f.ToPart, slot, def) != null)
            return -1;
        world.RemovePart(c, die);
        return die;
    }

    private static void SwapBack(ConstructWorld world, in Feed f, ConstructPartDef die)
    {
        var from = world.Get(f.FromBody);
        if (from is { Dirty: true })
            from.Rebuild();
        DieBack(world, from, from != null && f.FromPart < from.PartCount && world.StoreOf(from, f.FromPart) != null ? f.FromPart : -1, null, -1, die);
    }

    /// <summary>A chute's plain die move into an empty slot (a press with no order): false for a die another press on the same rack waits for.</summary>
    public static bool FreeToTake(ConstructWorld world, Construct cf, int from, Construct ct, int to, ConstructPartDef def) => !SiblingWants(world, cf, from, ct, to, def);

    internal static int FreeDieSlot(ConstructWorld world, Construct c, int part, ConstructPartDef d)
    {
        if (world.StoreOf(c, part) is not { } st)
            return -1;
        var cd = c.DefOf(part);
        for (var t = 0; t < st.SlotCount; t++)
            if (ConstructStorage.Check(cd, st, t, d, out _) == SlotCheck.Ok)
                return t;
        return -1;
    }

    private static void DieBack(ConstructWorld world, Construct? from, int fromPart, Construct? c, int press, ConstructPartDef die)
    {
        if (from != null && fromPart >= 0 && FreeDieSlot(world, from, fromPart, die) is >= 0 and var slot && world.SetIn(from, fromPart, slot, die) == null)
            return;
        if (c != null && press >= 0 && world.StoreOf(c, press) is { } st)
        {
            world.TrayAdd(st, c.Parts[press].D, die);
            return;
        }
        Console.WriteLine($"[press] a {die.Name} on its way to a press was lost: neither its rack nor its press is there");
    }
}

public static partial class ConstructPress
{
    /// <summary>A check's look at a press (--station-check --press-dump): its die, head order, bays, the lead pieces at its doors and its kit.</summary>
    internal static string Dump(ConstructWorld world, Construct c, int part)
    {
        var d = c.DefOf(part);
        var sb = new System.Text.StringBuilder();
        sb.Append($"die {SizedDieOf(PressTable.Current, c, part)?.Family ?? "none"}");
        if (c.Parts[part].Orders is { Bill: false, Count: > 0 } q)
            for (var k = 0; k < Math.Min(q.Count, 4); k++)
                sb.Append(Pressed.SpecOf(q.Items[k]) is { } s
                    ? $"; order {k} {q.Items[k].Name ?? ConstructParts.Def(q.Items[k].Part)?.Name} [part {q.Items[k].Part} chain {q.Items[k].Chain}] (die {s.Die.Family}, blank {s.Blank.Shape} {s.Blank.W}x{s.Blank.H}x{s.Blank.L} mat {s.Blank.Material}, kit {s.Pattern.Bay2?.Part?.Name ?? (s.Pattern.Bay2 != null ? "material" : "none")})"
                    : $"; order {k} {q.Items[k].Name} (no spec)");
        for (var b = 0; b < d.PressBays.Length; b++)
            sb.Append($"; bay {b} {(PieceIn(c, part, b) is var i and >= 0 ? c.Parts[i].D.Name : "-")}");
        if (world.StoreOf(c, part) is { } st)
            {
            sb.Append($"; look \"{Look(c, part, st, false, null, default)}\"");
            sb.Append($"; store in {st.InAmount} mat {st.InMaterial} blocked {st.Blocked}; head kit held {(c.Parts[part].Orders is { Bill: false, Count: > 0 } q2 && Pressed.SpecOf(q2.Head) is { } hs ? KitHeld(st, hs.Pattern.Bay2) : -1)}");
            for (var m = 0; m < st.MixN; m++)
                sb.Append($" mix {st.MixMat![m]}:{st.MixAmount![m]}");
        }
        var prev = -1;
        for (var i = 0; i < c.ConveyedCount; i++)
        {
            int k = c.Conveyed[i].Route;
            if (k == prev)
                continue;
            prev = k;
            if (k < c.RouteCount && c.Routes[k].To == part)
                sb.Append($"; door link {k}: {ConstructParts.Def(c.Conveyed[i].Def)?.Name} at {c.Conveyed[i].At:0.0}/{ConstructConveyor.Length(c, k):0.0}");
        }
        return sb.ToString();
    }
}
