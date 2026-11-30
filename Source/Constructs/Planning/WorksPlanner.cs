namespace CallOfSlop;

/// <summary>
/// The Works Planner's live rules (subassembly flow redesign, step 3; opt-in, Sean 2026-11-30): a works whose ovens are members of a
/// Planner Console's network (<see cref="PlannerNet"/>), or every works when <see cref="Forced"/> (a headless run's --planner), plans
/// by these rules; any other works keeps today's.
///
/// First rule, the oven a kit goes to: Zero Day Works II's ovens baked 5-12% of the time while their kit stations waited about 80% on
/// their lines' Extruders, two of which were never idle (9 orders queued each) while the press lines' Extruders idled 40-65%, because a
/// kit went to the smallest oven that fits it (`ConstructBakeOven.Rank`). With the planner a kit goes to the oven whose kit line would
/// finish it soonest: the work queued on that oven's kit stations' line machines and the work of the kits queued at the oven, over the
/// line's Extruders and Presses (<see cref="OvenSeconds"/>), the smaller bed breaking a tie. Server; allocates nothing past its caches.
/// </summary>
public static class WorksPlanner
{
    /// <summary>Plan every works (--planner): set by a headless check, never in play.</summary>
    public static bool Forced;

    private const int OnEvery = 40; // SealTicks an answer of On stands (10 s)
    private const int StationsEvery = 240; // ...and an oven's kit stations (a minute)

    /// <summary>Does a planner plan oven (or machine) <paramref name="part"/> of <paramref name="c"/>?</summary>
    public static bool On(ConstructWorld world, Construct c, int part)
    {
        if (Forced)
            return true;
        return ConsoleFor(world, c, part) >= 0;
    }

    /// <summary>The Planner Console whose network part <paramref name="part"/> is in (-1: none), kept a while per part (PlannerNet.ConsoleOf walks the body).</summary>
    private static int ConsoleFor(ConstructWorld world, Construct c, int part)
    {
        var key = (long)c.Id << 32 | (uint)part;
        if (world.PlannerOn.TryGetValue(key, out var got) && world.SealTick < got.Until)
            return got.Console;
        var console = PlannerNet.ConsoleOf(c, part);
        world.PlannerOn[key] = (world.SealTick + OnEvery, console);
        return console;
    }

    /// <summary>The Keep big lines seconds for oven <paramref name="oven"/>: its Planner Console's setting, else the default.</summary>
    private static float KeepBig(ConstructWorld world, Construct c, int oven) =>
        ConsoleFor(world, c, oven) is var k and >= 0 && k < c.PartCount ? PlannerSettings.Of(c, k).KeepBigSeconds : PlannerSettings.DefaultKeepBig;

    /// <summary>
    /// Seconds until a kit asked of oven <paramref name="oven"/> now would be laid: the work its kit stations' line machines have queued,
    /// plus the work of every kit queued at the oven (its extruded pieces over the line's Extruders, its pressed and other parts over its
    /// Presses: the slower of the two), plus its baking. A kit's pieces are ordered only a few kits ahead, so the kits still queued count
    /// by what they hold, not by the line's queues.
    /// </summary>
    public static float OvenSeconds(ConstructWorld world, Construct c, int oven)
    {
        float exWork = 0f, prWork = 0f;
        int exN = 0, prN = 0;
        Span<int> mine = stackalloc int[64];
        foreach (var s in KitStations(world, c, oven))
        {
            var mn = ConstructBakeOven.LineMachines(c, s, mine);
            for (var i = 0; i < mn; i++)
            {
                var m = mine[i];
                if (m >= c.PartCount)
                    continue;
                var d = c.DefOf(m);
                var press = !(d.IsExtruder && !d.IsPanelFormer);
                if (press)
                    prN++;
                else
                    exN++;
                if (c.Parts[m].Orders is not { Bill: false } q)
                    continue;
                var each = d switch
                {
                    { IsPress: true } => PlanTimes.PressStroke,
                    { IsLaserCutter: true } => PlanTimes.Cut,
                    { IsPanelFormer: true } => PlanTimes.Form,
                    { IsAssembler: true } => PlanTimes.Assemble,
                    _ => PieceSeconds,
                };
                for (var k = 0; k < q.Count; k++)
                    if (press)
                        prWork += q.Items[k].Left * each;
                    else
                        exWork += q.Items[k].Left * each;
            }
        }
        var bake = 0f;
        if (c.Parts[oven].Orders is { Bill: false } oq)
            for (var k = 0; k < oq.Count; k++)
                if (BakeKits.OvenDef(oq.Items[k]) is { } kd)
                {
                    var (ex, other) = KitWork(world, kd);
                    exWork += ex * oq.Items[k].Left;
                    prWork += other * oq.Items[k].Left;
                    bake += PlanTimes.Bake * oq.Items[k].Left;
                }
        return MathF.Max(exWork / Math.Max(1, exN), prWork / Math.Max(1, prN)) + bake;
    }

    private const float PieceSeconds = PlanTimes.PieceSetup + 1.5f / PlanTimes.ExtrudeMps; // (a piece of about 1.5 m)

    // A kit's work by its makers: its extruded pieces' seconds, and its pressed and other parts' (each opened one level, as BuildTreeMaker opens it).
    private static (float Extruded, float Other) KitWork(ConstructWorld world, ConstructPartDef d)
    {
        if (world.PlannerKitWork.TryGetValue(d, out var got))
            return got;
        var tree = BuildTreeMaker.ForPart(d);
        float ex = 0, other = 0;
        foreach (var n in tree.ChildrenOf(tree.Root))
            if (n.Maker is MakerKind.Extruder or MakerKind.GrowFormer)
                ex += n.Seconds * n.Count;
            else
                other += n.Seconds * n.Count;
        return world.PlannerKitWork[d] = (ex, other);
    }

    // The Building Stations whose builds roll out onto this oven's bed (its kit stations), kept a minute.
    private static int[] KitStations(ConstructWorld world, Construct c, int oven)
    {
        var key = (long)c.Id << 32 | (uint)oven;
        if (world.PlannerKitStations.TryGetValue(key, out var got) && world.SealTick < got.Until && StillStations(c, got.Stations))
            return got.Stations;
        var list = new List<int>();
        int near = -1;
        var nearDist = float.MaxValue;
        for (var s = 0; s < c.PartCount; s++)
        {
            if (!c.DefOf(s).IsBuildStation || c.Parts[s].Broken)
                continue;
            var rolls = ConstructRollOut.RunOut(c, s) is var run and >= 0 ? ConstructRollOut.OvenOf(c, run) : -1;
            if (rolls == oven)
                list.Add(s);
            else if (rolls < 0 && System.Numerics.Vector3.DistanceSquared(c.Parts[s].Pos, c.Parts[oven].Pos) is var dd && dd < nearDist)
                (near, nearDist) = (s, dd);
        }
        if (list.Count == 0 && near >= 0)
            list.Add(near); // (no station rolls onto its bed: the nearest crane-fed one builds its kits, as ConstructBakeOven.OrderRefusal finds it)
        var arr = list.ToArray();
        world.PlannerKitStations[key] = (world.SealTick + StationsEvery, arr);
        return arr;
    }

    // (a removed part renumbers the body: a kept answer stands only while each index is still a whole Building Station; no lambda, it runs per ask)
    private static bool StillStations(Construct c, int[] stations)
    {
        foreach (var s in stations)
            if (s >= c.PartCount || !c.DefOf(s).IsBuildStation || c.Parts[s].Broken)
                return false;
        return true;
    }

    /// <summary>Kits after an oven's first unstarted one that <see cref="ReadyFirst"/> may bring forward.</summary>
    public const int ReadyWindow = 4;

    /// <summary>
    /// Server, planned, after an oven's queue is sorted by need (ConstructBakeOven.ByNeed): of the first <see cref="ReadyWindow"/> orders
    /// not yet under way (from <paramref name="from"/>), the first whose kit's own made parts (catalogue parts and pressed keys: a Press's
    /// or an Assembler's, never an Extruder's or a Former's piece, never dress) all lie on its kit stations' pick pads goes first; when the
    /// first is ready, or none is, the order stands. Works II, 2026-11-30: the big ovens' kit stations stood 900-1,200 s of 1,800 on a
    /// Deck Hatch or Docking Hatch kit whose Bearings and Turret Rings queued at busy presses, while hull kits made of extrusions only
    /// waited behind it, and the ovens baked nothing after 15-20 minutes. The skipped kit's parts are still ordered ahead
    /// (ConstructStationAhead.cs), so it is ready in its turn. Allocates nothing.
    /// </summary>
    public static void ReadyFirst(ConstructWorld world, Construct c, int oven, OrderList q, int from, int n)
    {
        if (n - from < 2 || KitReady(world, c, oven, q.Items[from]))
            return;
        var end = Math.Min(n, from + ReadyWindow);
        for (var k = from + 1; k < end; k++)
        {
            if (Rank(q.Items[k]) != Rank(q.Items[from]) || !KitReady(world, c, oven, q.Items[k]))
                continue;
            var o = q.Items[k];
            for (var at = k; at > from; at--)
                q.Items[at] = q.Items[at - 1];
            q.Items[from] = o;
            return;
        }
    }

    private static int Rank(in WorkOrder o) => o.Rank == 0 ? 3 : o.Rank; // (a queue's ranks keep their places: ConstructLogisticsPlan.Ranked)

    // Are a kit order's made parts all on the pick pads of the oven's kit stations? (counted by kind; a kit has a few dozen steps)
    private static bool KitReady(ConstructWorld world, Construct c, int oven, in WorkOrder o)
    {
        if (BakeKits.OvenDef(o) is not { } kd || BakeKits.PrintOfOrder(kd) is not { } bp)
            return false;
        var stations = KitStations(world, c, oven);
        var steps = bp.Steps;
        for (var i = 0; i < steps.Count; i++)
        {
            var name = steps[i].Part;
            if (name.StartsWith(Extrusion.Prefix, StringComparison.OrdinalIgnoreCase))
                continue; // (a piece: and Find would parse its key)
            var pressed = Pressed.IsName(name);
            var d = ConstructParts.Find(name);
            if (!pressed && (d == null || d.Id >= ConstructParts.All.Count || ConstructStation.IsLaid(d)))
                continue; // (a piece, a formed panel, dress: made on the line or laid at the station)
            if (d == null)
                return false; // (a pressed key no press has made yet)
            var first = true; // (count a kind once, at its first step)
            var need = 0;
            for (var k = 0; k < steps.Count && first; k++)
                if (string.Equals(steps[k].Part, name, StringComparison.OrdinalIgnoreCase))
                {
                    if (k < i)
                        first = false;
                    need++;
                }
            if (!first)
                continue;
            var have = 0;
            foreach (var s in stations)
                have += ConstructStation.PadSpare(world, c, s, (ushort)d.Id);
            if (have < need)
                return false;
        }
        return true;
    }

    /// <summary>A queue order's identity for a before-and-after compare (its part, name, count and made).</summary>
    public static int OrderSign(in WorkOrder o) => HashCode.Combine(o.Part, o.Name == null ? 0 : string.GetHashCode(o.Name), o.Count, o.Made, o.Key);


    /// <summary>
    /// An oven's score for a kit order (lower first): its <see cref="OvenSeconds"/> plus the console's Keep big lines seconds (<see cref="PlannerSettings.KeepBigSeconds"/>) for each size tier it is
    /// over the smallest (<see cref="ConstructBakeOven.SizeTier"/>), in quarter seconds, the bed's cells breaking a tie. Only ovens that take
    /// the kit are scored, so the smallest that holds it wins unless it is that much busier (Sean, 2026-11-30: small pieces on the small lines, big lines kept for big parts; within one size the line that finishes soonest, so alike lines share the work). Allocates nothing.
    /// </summary>
    public static int OvenScore(ConstructWorld world, Construct c, int oven)
    {
        var bed = MachineBlocks.TryOf(c, oven, out var a) && a.W > 0 ? Math.Min(255, a.W * a.L) : 255;
        var tier = Math.Min(16, ConstructBakeOven.SizeTier(c, oven));
        return (int)Math.Min(int.MaxValue / 512, (OvenSeconds(world, c, oven) + tier * KeepBig(world, c, oven)) * 4f) * 256 + bed;
    }
}

public sealed partial class ConstructWorld
{
    internal readonly Dictionary<long, (int Until, int Console)> PlannerOn = new(16); // WorksPlanner.On: each part's Planner Console (-1: none)
    internal readonly Dictionary<long, (int Until, int[] Stations)> PlannerKitStations = new(8);
    internal readonly Dictionary<ConstructPartDef, (float Extruded, float Other)> PlannerKitWork = new(64); // a kit's work by its def (a sub-kit's or baked part's def is made at run time: never by id)
}
