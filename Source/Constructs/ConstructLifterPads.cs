using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Lifters phase 5 (docs/sandbox/design/arms-and-cranes.md 3.5): a Lay-down Pad takes in a loose piece set down on its deck. A
/// one-part body at rest whose middle is over the pad's hold (put there by hand, the physics gun, or dropped there by a machine's
/// out) goes into the pad's hold as a conveyor's delivery would, about once a second. Server only. The world keeps only the bodies
/// that have a pad (<see cref="ConstructWorld.PadBodies"/>, noted when a body's parts change), never a record per body.
/// </summary>
public static partial class ConstructLifters
{
    public const int PadTakesAStep = 4; // pieces the world's pads take in one look

    /// <summary>A body whose parts changed: on the pads list while it has a Lay-down Pad (server).</summary>
    private static void NotePads(ConstructWorld world, Construct c)
    {
        c.PadStamp = c.StructStamp;
        c.PadPartCount = c.PartCount;
        var has = false;
        for (var i = 0; i < c.PartCount && !has; i++)
            has = c.DefOf(i).IsLayDownPad;
        var at = world.PadBodies.IndexOf(c.Id);
        if (has && at < 0)
            world.PadBodies.Add(c.Id);
        else if (!has && at >= 0)
            world.PadBodies.RemoveAt(at);
    }

    /// <summary>Server, once a second after the scan: each pad takes in the loose pieces resting on it. Allocates nothing.</summary>
    private static void PadsTakeIn(ConstructWorld world)
    {
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var taken = 0;
        for (var k = world.PadBodies.Count - 1; k >= 0 && taken < PadTakesAStep; k--)
        {
            if (world.Get(world.PadBodies[k]) is not { } c)
            {
                world.PadBodies.RemoveAt(k);
                continue;
            }
            var near = NearRest(world, c); // (the bodies at rest round this one, once for all its pads: a warehouse of rack levels is hundreds of pads)
            for (var i = 0; i < c.PartCount && taken < PadTakesAStep; i++)
                if (c.DefOf(i).IsLayDownPad && !c.Parts[i].Broken)
                {
                    if (c.DefOf(i).IsRackLevel && world.StoreOf(c, i) is { ItemCount: > 0 } ls)
                        ConstructRackLevels.SpillUnplaced(world, c, i, ls); // (a level welded over it left pieces with no room: set down loose, said)
                    if (!ConstructPads.IsMember(c, i)) // (a pad of tiles: its owner's hold spans them all)
                    {
                        if (near.Length > 0)
                            taken += PadTakeIn(world, c, i, PadTakesAStep - taken, near);
                    }
                    else if (world.StoreOf(c, i) is { ItemCount: > 0 } own)
                        JoinOwner(world, c, i, own);
                }
        }
        LifterProbe.Cost(ref LifterProbe.TakeIn, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
    }

    /// <summary>
    /// A tile that held pieces of its own (a pad of its own until another was welded beside it, or its owner mended) gives them to
    /// the pad's owner: its store is no longer read. What the owner's hold has no room for stays counted, unplaced, as in a rack made smaller.
    /// </summary>
    private static void JoinOwner(ConstructWorld world, Construct c, int part, CStore own)
    {
        if (world.StoreOf(c, ConstructPads.Owner(c, part)) is not { } to || to == own)
            return;
        for (var k = own.KindN - 1; k >= 0; k--)
        {
            var def = own.KindDef![k];
            var at = to.KindIndex(def);
            if (at < 0 && to.KindN >= CStore.MaxKinds)
                continue; // (no kind left in the owner: it stays where it was)
            var n = Math.Min(own.KindCount![k], CStore.MaxPerKind - (at < 0 ? 0 : to.KindCount![at]));
            if (n <= 0)
                continue;
            own.AddKind(def, -n);
            to.AddKind(def, n);
        }
        own.SlabN = own.SlabSum = 0;
        to.SlabN = 0; // (packed again from the kinds: ConstructRackPack.Ensure)
        world.ChangedForTool(own);
        world.ChangedForTool(to);
        world.LoadChanged = true;
        c.Wake();
    }

    public const string LoadedWhy = "holds something: empty it first (a pad keeps kinds and counts, not what is in them)";
    private static ushort _loadedSaid;

    /// <summary>Why pad <paramref name="part"/> doesn't take body <paramref name="lo"/> in now (a fixed text), or null when it does. Allocates nothing.</summary>
    public static string? TakeInWhy(ConstructWorld world, Construct c, int part, CStore st, Vector3 pp, Quaternion inv, float reach, Construct lo)
    {
        var d = ConstructPads.RackDef(c, part); // (a Pad Tile: the whole pad's hold, seen from it)
        // The hands' rule for a loose part (Construct.Loose: one whole part, not a seat, a foundation or a core, not anchored; an empty lone seat too, LoneSeat), and
        // nobody has it: not held by a station, grabbed, carried, nudged (the Nudge tool placing it), frozen by the physics gun or driven.
        var group = lo.PartCount > 1; // (a welded group goes in packed as one kind: PackedGroups.cs)
        if (lo == c || !group && !lo.Loose && !LoneSeat(lo) || group && lo.Anchored)
            return "not loose";
        if (lo.HeldBy != 0 || lo.GrabbedBy != 255 || lo.CarriedBy != 0 || lo.NudgeBy != 255 || lo.Frozen || lo.Driver != 255)
            return "someone has it";
        if (Vector3.DistanceSquared(lo.Pos, c.Pos) > reach * reach || lo.Vel.LengthSquared() > 0.25f)
            return "far or moving";
        var local = Vector3.Transform(lo.WorldCom - pp, inv);
        // (a Pad Tile pad with no masts holds one piece of any height alone (ConstructRackPack.Fit): a tall one's middle stands over its
        // hold's 1 m top, a baked 3.25 m deck rolled onto the Works II main station's pad, Sean 2026-11-27; OnDeck still asks that it rests on it)
        var top = d.RackHoldMax.Y + (d.BlockSeed && d.BlockCell > 0 ? lo.Radius : 0f);
        // (any piece set down partly over the hold goes in, Sean 2026-11-30: "dropped parts should join the pad's inventory". A baked
        // Flight Couch at a small oven run's end stood with its middle just short of the pad's edge and held the oven for good: the middle
        // may lie off the hold by up to half the piece's footprint, OverHoldSlack)
        var slack = OverHoldSlack(lo);
        if (local.X < d.RackHoldMin.X - slack || local.X > d.RackHoldMax.X + slack || local.Z < d.RackHoldMin.Z - slack || local.Z > d.RackHoldMax.Z + slack
            || local.Y < d.RackHoldMin.Y - 0.25f || local.Y > top)
            return "not over the hold";
        if (group)
            return GroupTakeInWhy(world, c, part, st, inv, d.RackHoldMin.Y, pp, lo);
        var pd = lo.DefOf(0);
        // Not a part that holds anything (its contents would be lost: a rack holds kinds only), nor one that isn't as new (a rack
        // keeps a kind and a count, so it would come out whole, unpainted, empty and at its default settings), nor what the pad or
        // its stock target refuses.
        if (pd.IsPieceRack || pd.Lifter != null)
            return "a rack or a lifter";
        if (lo.Parts[0].Store != 0 && world.StoreOf(lo, 0) is { } held && (held.Amount > 0 || held.ItemCount > 0 || held.InAmount > 0))
            return LoadedWhy; // (lifters phase 7: an empty store part goes in as the station's hold takes one; a loaded one would lose what it holds)
        if (!AsNew(lo.Parts[0], pd))
            return "not as new";
        if (!OnDeck(lo, pd, pp, inv, d.RackHoldMin.Y))
            return "not on the deck"; // (standing beside the pad on the ground, as a placed machine does: not set down on it)
        if (ConstructConveyor.RackCheck(c, part, st, pd) is var rc and not 0)
            return rc == 3 ? TooBig(c, part, pd) : rc == 4 ? "pad full" : "the pad refuses it";
        return StockTargets.Accepts(world, c, part, st, pd) ? null : "its stock target refuses it";
    }

    private static string TooBig(Construct c, int part, ConstructPartDef pd) =>
        ConstructPads.RackDef(c, part).IsToastRack && !ConstructRackPack.Flat(pd) ? ConstructConveyor.ToastOnly : "too big for the pad";

    /// <summary>A welded group over the hold: it rests on the deck and packs into one kind the pad and its stock target take (allocates only when the group is new).</summary>
    private static string? GroupTakeInWhy(ConstructWorld world, Construct c, int part, CStore st, Quaternion inv, float floor, Vector3 pp, Construct lo)
    {
        if (!OnDeckGroup(lo, pp, inv, floor))
            return "not on the deck";
        if (BakedParts.PackOf(world, lo, Quaternion.Conjugate(inv), out var why) is not { } pd)
            return why ?? "it can't be packed";
        if (ConstructConveyor.RackCheck(c, part, st, pd) is var rc and not 0)
            return rc == 3 ? TooBig(c, part, pd) : rc == 4 ? "pad full" : "the pad refuses it";
        return StockTargets.Accepts(world, c, part, st, pd) ? null : "its stock target refuses it";
    }

    /// <summary>
    /// The lifter panel (any peer, 2 Hz): a loose piece resting over pad <paramref name="part"/>'s hold that the pad won't take, and why
    /// ("a Drill Module on it: holds something: empty it first ..."), or null. A piece only passing, far or held says nothing.
    /// </summary>
    public static string? PadRefusedNote(ConstructWorld world, Construct c, int part)
    {
        if (part >= c.PartCount || !c.DefOf(part).IsLayDownPad || world.StoreOf(c, part) is not { } st)
            return null;
        part = ConstructPads.Owner(c, part);
        Freeform.PartWorld(c, part, out var pp, out var pr);
        var inv = Quaternion.Conjugate(pr);
        var reach = c.Radius + Vector3.Distance(c.Pos, pp) + 2f;
        foreach (var lo in world.Bodies)
            if (lo != c && TakeInWhy(world, c, part, st, pp, inv, reach, lo) is { } why
                && why is not ("not loose" or "someone has it" or "far or moving" or "not over the hold" or "not on the deck"))
                return lo.PartCount > 1 ? $"a welded group of {lo.PartCount} parts on it: {why}" : $"a {lo.DefOf(0).Name} on it: {why}";
        return null;
    }

    private const int NearMost = 256; // bodies at rest round a pad body looked at in one take-in (the rest wait for the next second)
    private static readonly ushort[] _near = new ushort[NearMost];

    /// <summary>
    /// The ids of the bodies other than <paramref name="c"/> that may rest on one of its pads: slow, and within its sphere's reach of
    /// any of its parts (a superset of each pad's own cut in <see cref="TakeInWhy"/>). Allocates nothing.
    /// </summary>
    private static ReadOnlySpan<ushort> NearRest(ConstructWorld world, Construct c)
    {
        var reach = 2 * c.Radius + 2f;
        var n = 0;
        var bodies = world.Bodies;
        for (var bi = bodies.Count - 1; bi >= 0 && n < NearMost; bi--)
        {
            var lo = bodies[bi];
            if (lo != c && lo.Vel.LengthSquared() <= 0.25f && Vector3.DistanceSquared(lo.Pos, c.Pos) <= reach * reach)
                _near[n++] = lo.Id;
        }
        return _near.AsSpan(0, n);
    }

    /// <summary>One pad: up to <paramref name="most"/> loose pieces over its hold go in. How many did.</summary>
    private static int PadTakeIn(ConstructWorld world, Construct c, int part, int most) => PadTakeIn(world, c, part, most, NearRest(world, c));

    private static int PadTakeIn(ConstructWorld world, Construct c, int part, int most, ReadOnlySpan<ushort> near)
    {
        if (world.StoreOf(c, part) is not { } st)
            return 0;
        var d = c.DefOf(part);
        Freeform.PartWorld(c, part, out var pp, out var pr);
        var inv = Quaternion.Conjugate(pr);
        var reach = c.Radius + Vector3.Distance(c.Pos, pp) + 2f; // (a cheap first cut: the pad's body's sphere)
        var n = 0;
        for (var bi = 0; bi < near.Length && n < most; bi++)
        {
            if (world.Get(near[bi]) is not { } lo)
                continue; // (taken in by another pad of this body this second)
            if (TakeInWhy(world, c, part, st, pp, inv, reach, lo) is { } why)
            {
                if (ReferenceEquals(why, LoadedWhy) && _loadedSaid != lo.Id)
                {
                    _loadedSaid = lo.Id; // (said once a body: the look runs every second)
                    Console.WriteLine($"[lifter] pad body {c.Id} part {part}: the loose {lo.DefOf(0).Name} on it {why}");
                }
                else if (why is not ("far or moving" or "someone has it") && lo != c && lo.PartCount > 0 && !(lo.PartCount > 1 && why == "not loose") && NearHold(c, part, pp, inv, lo))
                    SayRefused(c, part, lo, why); // (a piece left by a pad that won't take it says why once: Sean's couches at a small oven run's end, 2026-11-30)
                continue;
            }
            var group = lo.PartCount > 1;
            var pd = group ? lo.PackDef! : lo.DefOf(0); // (a group: what TakeInWhy packed it into, PackedGroups.cs)
            var parts = lo.PartCount;
            if (group)
                NotePackedMaker(world, lo, pd); // (a station's build: a stock target of its kind can have it built again, StockTargetsPacked.cs)
            world.Remove(lo);
            if (!world.RackPut(c, part, pd))
                continue; // (checked above: not reached)
            if (group)
                BakedParts.NoteInUse(world, pd); // (its design is kept with the world and sent to everyone before the store's count)
            if (world.StockTargetN > 0)
                ConstructLogisticsPlan.Arrived(world, c, part, 0, pd); // (a stock target's refill counts it, as a conveyor's delivery does)
            PadArrived(world, c, part, 0, pd); // (phase 5b: a station's large part set down on its pick pad counts for its order)
            world.CraftChanged(c);
            Console.WriteLine(group ? $"[lifter] pad body {c.Id} part {part}: took in a welded group of {parts} parts as {pd.Name}" : $"[lifter] pad body {c.Id} part {part}: took in a loose {pd.Name}");
            n++;
        }
        return n;
    }

    // ---- Pick pads (the user, 2026-11-13: "pick pads for larger building areas") --------------------------------------------
    // A Lay-down Pad among an arm's points is a pick pad for the stations the arm serves: a step whose part the pad holds is
    // claimed from the pad (the hold first when the arm reaches it and it has the part), and the station counts what its arms'
    // pick pads hold as held, so it doesn't order it again.

    private static bool IsPickPad(ConstructWorld world, in LiftPoint pt, out Construct b) =>
        (b = world.Get(pt.Body)!) != null && pt.Kind == LiftPointKind.Rack && pt.Part < b.PartCount && b.DefOf(pt.Part).IsLayDownPad && !b.Parts[pt.Part].Broken;

    /// <summary>Has this arm a pick pad among its points?</summary>
    private static bool HasPickPad(ConstructWorld world, CLift l)
    {
        for (var k = 0; k < l.PointN; k++)
            if (IsPickPad(world, l.Points![k], out _))
                return true;
        return false;
    }

    /// <summary>The point of this arm's first pick pad that holds a part of this kind, or -1.</summary>
    public static int PickPadHolding(ConstructWorld world, CLift l, ushort def)
    {
        for (var k = 0; k < l.PointN; k++)
            if (IsPickPad(world, l.Points![k], out var b) && world.StoreOf(b, l.Points[k].Part) is { } st && ConstructCrafting.Holds(st, def) > 0)
                return k;
        return -1;
    }

    /// <summary>Server: a station step's part taken off a pick pad: the piece's middle and turn where the hand takes it. False: it can't.</summary>
    private static bool TakeFromPad(ConstructWorld world, CLift l, LifterDef ld, Vector3 shoulder, Quaternion lr, int pad, ConstructPartDef d, out Vector3 at, out Quaternion rot)
    {
        at = default;
        rot = Quaternion.Identity;
        var pt = l.Points![pad];
        if (!IsPickPad(world, pt, out var b) || world.StoreOf(b, pt.Part) is not { } st)
            return false;
        var slot = TopSlot(b, pt.Part, st, d, ld, shoulder, lr, out at); // (Sean 2026-11-23: off the piece where it lies, not the pad's corner)
        if (!slot && !RackSpot(b, pt.Part, ld, shoulder, lr, SafeLift, WristLift(d), out at))
            return false;
        if (!world.StationTake(b, pt.Part, st, d))
            return false;
        world.CraftChanged(b);
        if (!slot)
            at.Y += RackHalf(b, pt.Part, d) + 0.05f;
        Freeform.PartWorld(b, pt.Part, out _, out rot);
        rot *= RackTurn(b, pt.Part, d); // (as it lies or stands there: ConstructRackPack.Turn)
        Console.WriteLine($"[lifter] body {l.Body} part {l.Part}: took a {d.Name} off the pick pad (body {b.Id} part {pt.Part}) for a station step");
        return true;
    }

    private const int MaxServing = 8, ReachLooks = 512;
    private static readonly LifterDef[] ServeDef = new LifterDef[MaxServing];
    private static readonly Vector3[] ServeShoulder = new Vector3[MaxServing];
    private static readonly Quaternion[] ServeRot = new Quaternion[MaxServing];
    private static int[] _padHeld = new int[16], _padReach = new int[16], _ownHeld = new int[16];
    private static StationJob? _padJob;
    private static int _padTick = int.MinValue;

    /// <summary>
    /// Server, for a station's orders: pieces of a kind on the pick pads of the arms that serve this station (within reach of its bay,
    /// Works Auto or Station only), each pad counted once, and never more than the unfitted steps of that kind that one of those arms
    /// reaches (a pad piece whose step no arm reaches is ordered as before, so the build never waits on it). Worked out once a look
    /// for all kinds (the station asks kind by kind in one call); allocates only when a job has more kinds than any before.
    /// </summary>
    public static int PickPadHolds(ConstructWorld world, Construct sc, int t, ushort def)
    {
        if (sc.Parts[t].Station is not { } j)
            return 0;
        if (world.PadScanTick != world.LiftTick)
        {
            world.PadScanTick = world.LiftTick;
            Scan(world, server: true); // (bodies whose parts changed only: the stations step before the lifters, and a loaded world's first orders would see no arm and no pad)
        }
        if ((world.PadBodies.Count == 0 || world.LiftBodies.Count == 0) && !ConstructStation.HasOwnPad(sc, t))
            return 0; // (no arm and no pad, nor a pick pad under the station's own crane: ConstructStationPads.cs)
        var kind = Array.IndexOf(j.KindDef, def, 0, j.KindN);
        if (kind < 0)
            return 0;
        if (!ReferenceEquals(_padJob, j) || _padTick != world.LiftTick)
        {
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            PadCounts(world, sc, t, j);
            LifterProbe.Cost(ref LifterProbe.PadCount, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
        }
        return Math.Min(_padHeld[kind], _padReach[kind]) + _ownHeld[kind];
    }

    private static void PadCounts(ConstructWorld world, Construct sc, int t, StationJob j)
    {
        (_padJob, _padTick) = (j, world.LiftTick);
        if (_padHeld.Length < j.KindN)
            (_padHeld, _padReach, _ownHeld) = (new int[j.KindN * 2], new int[j.KindN * 2], new int[j.KindN * 2]);
        Array.Clear(_padHeld, 0, j.KindN);
        Array.Clear(_padReach, 0, j.KindN);
        Array.Clear(_ownHeld, 0, j.KindN);
        ConstructStation.Bay(sc, t, out var floor, out var bayRot, out var bay);
        var seen = 0;
        // The station's own pick pads first (ConstructStationPads.cs): its crane reaches every step, so all a pad holds of a kind it
        // lifts counts as held; a pad an arm also serves is counted once, here.
        Span<ushort> own = stackalloc ushort[ConstructStation.MaxOwnPads];
        var ownN = ConstructStation.OwnPads(sc, t, own);
        var liftKg = ConstructStation.LiftKg(sc, t);
        for (var p = 0; p < ownN; p++)
        {
            if (world.StoreOf(sc, own[p]) is not { } st)
                continue;
            // (not marked seen yet: a Loader Arm serving it too counts what the crane can't lift, below; marked after for the claims)
            for (var q = 0; q < j.KindN; q++)
                if (ConstructParts.Get(j.KindDef[q]) is { } kd && kd.Mass <= liftKg)
                    _ownHeld[q] += ConstructCrafting.Holds(st, j.KindDef[q]);
        }
        var serving = 0;
        for (var bi = 0; bi < world.LiftBodies.Count; bi++)
        {
            var lb = world.LiftBodies[bi];
            Construct? c = null;
            for (var i = 0; i < lb.N; i++)
            {
                var l = lb.Lifts[i];
                if ((c ??= world.Get(lb.Body)) == null || l.Part >= c.PartCount || ConstructLifters.DefOf(c, l.Part) is not { } ld)
                    continue;
                if (l.Points == null)
                    FindPoints(world, c, l, ld); // (just loaded or placed: its points now, or the station's first orders miss its pads' pieces)
                if (l.PointN == 0)
                    continue;
                var mode = (int)ConstructConfig.Get(c.Parts[l.Part], c.DefOf(l.Part), CfgKey.LiftMode, 0);
                if (mode is 2 or 3)
                    continue; // (Carry only, Off: it fits nothing)
                if (!CanWorkNow(world, c, l))
                    continue; // (no power, broken, its Run held off or stuck: its pads' pieces are ordered as if it weren't there)
                Frame(c, l.Part, ld, out _, out var lr, out var shoulder);
                if (!NearBay(ld, shoulder, lr, floor, bayRot, bay))
                    continue; // (a crane only over the bay: the same test as ServesPad's, or a pad it can't bring here counts as held)
                var any = false;
                for (var k = 0; k < l.PointN; k++)
                {
                    var pt = l.Points![k];
                    if (!IsPickPad(world, pt, out var b) || world.StoreOf(b, pt.Part) is not { } st)
                        continue;
                    any = true;
                    var key = (uint)pt.Body << 16 | pt.Part;
                    if (Array.IndexOf(world.PadSeen, key, 0, seen) >= 0)
                        continue;
                    if (seen < world.PadSeen.Length)
                        world.PadSeen[seen++] = key;
                    var ownPad = pt.Body == sc.Id && own[..ownN].Contains((ushort)pt.Part); // (the station's crane counted what it lifts there)
                    for (var q = 0; q < j.KindN; q++)
                        if (!ownPad || ConstructParts.Get(j.KindDef[q]) is not { } hd || hd.Mass > liftKg)
                            _padHeld[q] += ConstructCrafting.Holds(st, j.KindDef[q]);
                }
                if (any && serving < MaxServing)
                    (ServeDef[serving], ServeShoulder[serving], ServeRot[serving], serving) = (ld, shoulder, lr, serving + 1);
            }
        }
        for (var p = 0; p < ownN; p++)
        {
            var key = (uint)sc.Id << 16 | own[p];
            if (Array.IndexOf(world.PadSeen, key, 0, seen) < 0 && seen < world.PadSeen.Length)
                world.PadSeen[seen++] = key; // (the station's own pick pads: their pieces are claimed for the build too)
        }
        world.PadSeenN = seen;
        if (serving == 0 || j.Plan is not { } plan || plan.At.Length != j.PartOf.Length)
            return;
        var looked = 0;
        for (var k = j.Cursor; k < j.PartOf.Length && looked < ReachLooks; k++)
        {
            if (j.PartOf[k] != -1 || j.StepKind[k] < 0)
                continue;
            looked++;
            var q = j.StepKind[k];
            if (_padHeld[q] == 0 || _padReach[q] >= _padHeld[q] || ConstructParts.Get(j.KindDef[q]) is not { } d)
                continue;
            var place = j.Pos + Vector3.Transform(plan.Centre[k], j.Rot); // (the middle: WristLift is over it, and a hull skin's origin lies metres under its plate)
            for (var a = 0; a < serving; a++)
                if (Carries(ServeDef[a], d) && InReach(ServeDef[a], ServeShoulder[a], ServeRot[a], place, WristLift(d), out _))
                {
                    _padReach[q]++;
                    break;
                }
        }
    }

    /// <summary>Can this arm fit from its pick pads now: powered, whole, its Run not held off, not stuck with a piece?</summary>
    private static bool CanWorkNow(ConstructWorld world, Construct c, CLift l) =>
        DefOf(c, l.Part) is not { Fitter: true } && !c.Parts[l.Part].Broken && ConstructRecycler.Powered(world, c, l.Part) && !ConstructExtruder.RunHeld(c, l.Part) && (l.State != LiftState.Stuck || l.Why == LiftWhy.Holding); // (a hand loaded from a save holds its piece only until its first look: phase 5b)

    /// <summary>
    /// Is the part as a new one is: whole, no rounds (a gun is empty) or an ammo box's full load (what a new one comes with), no paint, no
    /// text, its settings at their defaults, no fluid, no queue. Only such a part goes into a pad's hold, which keeps kinds and counts and nothing else.
    /// </summary>
    /// <summary>
    /// A lone whole seat, not anchored, that nobody sits in: a pad or a lifter takes it in as it does any loose part.
    /// <see cref="Construct.Loose"/> leaves seats out (the hands don't pick one up), so a baked Flight Couch rolled out of its Bake Oven
    /// stayed on the run at the pick pad and held the Works II small lines' ovens for good (2026-11-30).
    /// </summary>
    private static readonly HashSet<long> _refusedSaid = new();

    /// <summary>Is the body's middle within 2 m of the pad's hold, from its floor to 3 m over it?</summary>
    private static bool NearHold(Construct c, int part, Vector3 pp, Quaternion inv, Construct lo)
    {
        var d = ConstructPads.RackDef(c, part);
        var local = Vector3.Transform(lo.WorldCom - pp, inv);
        return local.X > d.RackHoldMin.X - 2f && local.X < d.RackHoldMax.X + 2f && local.Z > d.RackHoldMin.Z - 2f && local.Z < d.RackHoldMax.Z + 2f
            && local.Y > d.RackHoldMin.Y - 1f && local.Y < d.RackHoldMin.Y + 3f;
    }

    private static void SayRefused(Construct c, int part, Construct lo, string why)
    {
        if (_refusedSaid.Count > 4096)
            _refusedSaid.Clear();
        if (_refusedSaid.Add((long)lo.Id << 32 | (long)c.Id << 16 | (uint)part))
            Console.WriteLine($"[lifter] pad body {c.Id} part {part}: won't take the {(lo.PartCount > 1 ? $"welded group of {lo.PartCount} parts" : lo.DefOf(0).Name)} beside it: {why}");
    }

    /// <summary>How far a piece's middle may lie off a pad's hold and still be on it: just under half its smallest footprint side, at most 1 m.</summary>
    private static float OverHoldSlack(Construct lo)
    {
        var e = lo.LocalMax - lo.LocalMin;
        return Math.Clamp(MathF.Min(MathF.Min(e.X, e.Y), e.Z) * 0.45f, 0f, 1f);
    }

    private static bool LoneSeat(Construct lo) =>
        lo.PartCount == 1 && !lo.Parts[0].Broken && lo.Parts[0].D.Role == PartRole.Seat && !lo.Parts[0].D.Core && !lo.Anchored && lo.Driver == 255;

    // (an ammo box or crate as new holds what a new one comes with, ConstructWorld.AddPart's BoxRounds: a baked Ammo Crate came out of
    // its Bake Oven full, the pick pad at the run's end refused it as "not as new", and it lay on the run and held the Works II small
    // lines' ovens for good, 2026-11-30)
    private static bool AsNew(in CPart p, ConstructPartDef d) =>
        p.Health >= d.Health * 0.999f && NewRounds(p, d) && p.Paint == 0 && p.Text == null && p.Text2 == null && p.Orders == null && p.Craft == null
        && ConstructConfig.AllDefault(p, d) && (d.Role != PartRole.FluidTank || ConstructFluid.Held(p, d) == null); // (Held reads a tank's own settings: only a tank has them)

    /// <summary>
    /// No rounds, or an ammo box's full load: what a new one comes with (<c>ConstructWorld.AddPart</c>'s BoxRounds). An air bottle's
    /// air (kept in Rounds) never keeps it out: Creative fills every body's tanks each second, a loose Oxygen Tank's too, so baked ones lay
    /// on Works II's pick pads for good (Sean, 2026-11-30); the pad keeps the kind and the air goes, as a station's build comes empty (ShipAir.cs).
    /// </summary>
    private static bool NewRounds(in CPart p, ConstructPartDef d) =>
        p.Rounds == 0 || d.Role == PartRole.AmmoBox && p.Rounds == Math.Min(d.BoxRounds, ushort.MaxValue) || d.AirHolds > 0 && d.Role != PartRole.AmmoBox;

    /// <summary>Does a welded group rest on the pad: <see cref="OnDeck"/> over every part's solid boxes (at most 4096 boxes looked at).</summary>
    private static bool OnDeckGroup(Construct lo, Vector3 padAt, Quaternion padInv, float floor)
    {
        var low = float.MaxValue;
        var looked = 0;
        for (var i = 0; i < lo.PartCount && looked < 4096; i++)
        {
            Freeform.PartWorld(lo, i, out var at, out var rot);
            var pd = lo.DefOf(i);
            var n = Math.Min(pd.SolidBoxes, 64);
            looked += n;
            for (var b = 0; b < n; b++)
            {
                var bx = pd.Boxes[b];
                for (var k = 0; k < 8; k++)
                {
                    var corner = bx.Center + new Vector3((k & 1) != 0 ? bx.Half.X : -bx.Half.X, (k & 2) != 0 ? bx.Half.Y : -bx.Half.Y, (k & 4) != 0 ? bx.Half.Z : -bx.Half.Z);
                    low = MathF.Min(low, Vector3.Transform(at + Vector3.Transform(corner, rot) - padAt, padInv).Y);
                }
            }
        }
        return low > floor - 0.15f && low < floor + 0.5f;
    }

    /// <summary>Does the piece rest on the pad: its lowest corner from 15 cm under the hold's floor to 50 cm over it (on its rails or on another piece; never below: on the ground beside)?</summary>
    private static bool OnDeck(Construct lo, ConstructPartDef pd, Vector3 padAt, Quaternion padInv, float floor)
    {
        Freeform.PartWorld(lo, 0, out var at, out var rot);
        // (each solid box's corners, not the bounds': an odd part lying on its side, a Drill Module on its bit, had a bounds corner
        // through the deck and was never taken in: lifters phase 7)
        var low = float.MaxValue;
        var n = Math.Min(pd.SolidBoxes, 64);
        for (var b = 0; b < n; b++)
        {
            var bx = pd.Boxes[b];
            for (var k = 0; k < 8; k++)
            {
                var corner = bx.Center + new Vector3((k & 1) != 0 ? bx.Half.X : -bx.Half.X, (k & 2) != 0 ? bx.Half.Y : -bx.Half.Y, (k & 4) != 0 ? bx.Half.Z : -bx.Half.Z);
                low = MathF.Min(low, Vector3.Transform(at + Vector3.Transform(corner, rot) - padAt, padInv).Y);
            }
        }
        return low > floor - 0.15f && low < floor + 0.5f;
    }
}

public sealed partial class ConstructWorld
{
    public readonly List<ushort> PadBodies = new(8); // server: the bodies that have a Lay-down Pad (ConstructLifterPads.cs)
    public readonly uint[] PadSeen = new uint[64]; // server: the last pick pad count's pads (body << 16 | part), for the build's claims (ConstructLifterNet.cs)
    public int PadSeenN, PadScanTick = int.MinValue; // ...how many; the tick a pick pad count last ran the lifter scan
}

public static partial class ConstructLifters
{
    /// <summary>
    /// Why a lifter may not pick up loose body <paramref name="lo"/> (a fixed text), or null: the one rule for every way a lifter picks
    /// something up (a carry from a machine's out, a hand order, a cab's F). A lifter's hand keeps a kind, its health and its paint, so
    /// a piece must be a loose single part (<see cref="Construct.Loose"/>) that holds nothing that would be lost: no store contents, no
    /// rounds, no fluid, no text, no queue, its settings at their defaults. Its health and paint go with it, and only a piece as new
    /// becomes a count in a rack, a pad or a tray (<see cref="AsNewInHand"/>).
    /// </summary>
    public static string? PickWhy(ConstructWorld world, Construct lo)
    {
        if (!lo.Loose && !LoneSeat(lo))
            return lo.PartCount != 1 ? "only a single piece: that is a construct" : "it is fixed in place";
        ref readonly var p = ref lo.Parts[0];
        var d = lo.DefOf(0);
        if (d.IsPieceRack || d.Lifter != null)
            return "a rack or a lifter is never carried";
        if (p.Store != 0 && world.StoreOf(lo, 0) is { } st && (st.Amount > 0 || st.ItemCount > 0 || st.InAmount > 0 || st.KindN > 0))
            return LoadedWhy;
        if (!NewRounds(p, d) || p.Text != null || p.Text2 != null || p.Orders != null || p.Craft != null || !ConstructConfig.AllDefault(p, d)
            || d.Role == PartRole.FluidTank && ConstructFluid.Held(p, d) != null)
            return "it holds rounds, fluid, text or settings: empty or reset it first";
        return null;
    }

    /// <summary>Is the piece in the hand as new (whole, unpainted)? Only then does a rack, a pad or a tray take it as a count.</summary>
    public static bool AsNewInHand(CLift l) => l.Health >= 255 && l.Paint == 0;
}
