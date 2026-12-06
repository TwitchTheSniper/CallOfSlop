using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A building design as a body in the world (Building Designer brief 3, docs/sandbox/BUILDING-DESIGNER.md "In the world"): its solid
/// (<see cref="BuildingSolids"/>) laid out as block parts (<see cref="BuildingBlocks"/>), each at its corner on the centimetre grid a part's place
/// travels on, welded to every block it touches; its footings are foundations, so it is anchored. A blueprint names the design's text
/// (<see cref="ConstructBuild.Blueprint.BuildingJson"/>) and the held spawn builds it a slice a tick, as a ship design's body is built. Placed as a
/// plot (<see cref="ToPlot"/>) every block is a ghost (ConstructPlans) and a peg anchors it; a block fitted where its ghost is takes the ghost off.
/// A block shot to nothing on a building is a ghost again (<see cref="Breached"/>), so fitting a new one repairs it.
/// </summary>
public static class BuildingBody
{
    /// <summary>One part of the body: its key, its place (the body's frame, on the cm grid) and its bounds in the body's frame.</summary>
    public readonly record struct Item(string Key, Vector3 At, Vector3 Lo, Vector3 Hi, bool Foundation);

    private const float Touch = 0.006f; // (blocks this near weld)
    public const int MostParts = 4000; // (a building's parts; a body holds Construct.MaxParts)

    private static Vector3 Cm(Vector3 v) => new(MathF.Round(v.X * 100) / 100, MathF.Round(v.Y * 100) / 100, MathF.Round(v.Z * 100) / 100);

    private static Vector3 V((double X, double Y, double Z) p) => new((float)p.X, (float)p.Y, (float)p.Z);

    /// <summary>The design's parts, foundations first (null: nothing to build, with the reason). What can't be a part is logged and left out.</summary>
    public static List<Item>? Items(BuildingDesign d, out string why)
    {
        why = "";
        var s = BuildingSolids.Build(d);
        var list = new List<Item>(s.Blocks.Count + s.Prisms.Count + s.Pieces.Count);
        var dropped = 0;
        foreach (var b in s.Blocks)
        {
            Vector3 lo = new((float)b.X0, (float)b.Y0, (float)b.Z0), hi = new((float)b.X1, (float)b.Y1, (float)b.Z1);
            var at = Cm(lo);
            list.Add(new Item(BuildingBlocks.BoxKey(s.Materials[b.Mat], b.Kind, 100, lo - at, hi - at), at, lo, hi, b.Kind == BlockKind.Foundation));
        }
        foreach (var p in s.Prisms)
        {
            var pts = p.P.Select(V).ToArray();
            if (pts.Length > BuildingBlocks.MostPoints)
            {
                Console.WriteLine($"[building] REFUSED a {p.Kind} prism of \"{d.Name}\" with {pts.Length} corners (at most {BuildingBlocks.MostPoints}): left out");
                dropped++;
                continue;
            }
            var (lo, hi) = Bounds(pts);
            var at = Cm(lo);
            list.Add(new Item(BuildingBlocks.PrismKey(s.Materials[p.Mat], p.Kind, (int)Math.Round(p.Shade * 100), pts.Select(q => q - at)), at, lo, hi, p.Kind == BlockKind.Foundation));
        }
        foreach (var p in s.Pieces)
        {
            var pts = p.P.Select(V).ToArray();
            if (pts.Length > BuildingBlocks.MostPoints)
            {
                Console.WriteLine($"[building] REFUSED a {p.What} piece of \"{d.Name}\" with {pts.Length} corners (at most {BuildingBlocks.MostPoints}): left out");
                dropped++;
                continue;
            }
            var (lo, hi) = Bounds(pts);
            var at = Cm(lo);
            var key = p.Opens != 0
                ? BuildingBlocks.DoorKey(p.Hex, p.Opens, p.Axis, p.Amount, V(p.Pivot) - at, lo - at, hi - at)
                : BuildingBlocks.PieceKey(p.Hex, p.Glass, pts.Select(q => q - at));
            list.Add(new Item(key, at, lo, hi, false));
        }
        if (list.Count == 0)
        {
            why = "the design has no blocks";
            return null;
        }
        if (list.Count > MostParts)
        {
            why = $"{list.Count} parts, past the {MostParts} a building holds";
            return null;
        }
        if (dropped > 0)
            Console.WriteLine($"[building] \"{d.Name}\": {dropped} block(s) left out");
        return [.. list.OrderByDescending(i => i.Foundation)];
    }

    private static (Vector3 Lo, Vector3 Hi) Bounds(Vector3[] p)
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (var q in p)
        {
            lo = Vector3.Min(lo, q);
            hi = Vector3.Max(hi, q);
        }
        return (lo, hi);
    }

    private static bool Touching(in Item a, in Item b) =>
        a.Lo.X <= b.Hi.X + Touch && b.Lo.X <= a.Hi.X + Touch && a.Lo.Y <= b.Hi.Y + Touch && b.Lo.Y <= a.Hi.Y + Touch && a.Lo.Z <= b.Hi.Z + Touch && b.Lo.Z <= a.Hi.Z + Touch;

    /// <summary>A blueprint that builds the design's body (ConstructBuild.BuildSteps: <see cref="BuildSteps"/>), for the held spawn.</summary>
    public static ConstructBuild.Blueprint BlueprintOf(string json, string name) => new() { Name = name, File = "a building design", BuildingJson = json };

    /// <summary>
    /// The design's body built in <paramref name="c"/>: every part where the design has it, then the welds between parts that touch (a part
    /// touching nothing welded to the nearest, so nothing falls off when the body first splits), a step a slice of parts.
    /// </summary>
    public static IEnumerable<int> BuildSteps(ConstructWorld world, Construct c, string json, ConstructBuild.BuildRun run)
    {
        BuildingDesign d;
        try
        {
            d = BuildingDesign.FromJson(json);
        }
        catch (FormatException e)
        {
            run.Why = "it isn't a building design: " + e.Message;
            yield break;
        }
        if (Items(d, out var why) is not { } items)
        {
            run.Why = why;
            yield break;
        }
        yield return -1;
        var partOf = new int[items.Count];
        var missing = 0;
        for (var k = 0; k < items.Count; k++)
        {
            if (BuildingBlocks.Parse(items[k].Key) is not { } def)
            {
                partOf[k] = -1;
                missing++;
                continue;
            }
            partOf[k] = world.AddPart(c, def, items[k].At, 0, 0);
            if (partOf[k] < 0)
            {
                run.Why = "the world is full";
                yield break;
            }
            if (k % 64 == 63)
                yield return k;
        }
        if (c.PartCount == 0)
        {
            run.Why = "none of its blocks could be made (callofslop.log says why)";
            yield break;
        }
        if (missing > 0)
            Console.WriteLine($"[building] \"{d.Name}\": {missing} part(s) couldn't be made (logged above): left out");
        yield return items.Count;
        var linked = new bool[items.Count];
        var links = 0;
        for (var a = 0; a < items.Count; a++)
        {
            if (partOf[a] < 0)
                continue;
            for (var b = a + 1; b < items.Count; b++)
                if (partOf[b] >= 0 && Touching(items[a], items[b]))
                {
                    if (!world.AddLink(c, partOf[a], 0, partOf[b], 0))
                    {
                        run.Why = "too many welds";
                        yield break;
                    }
                    linked[a] = linked[b] = true;
                    links++;
                }
        }
        // (a part that touches nothing: welded to the nearest, so the body holds together)
        for (var a = 0; a < items.Count; a++)
        {
            if (linked[a] || partOf[a] < 0)
                continue;
            var mid = (items[a].Lo + items[a].Hi) * 0.5f;
            var best = -1;
            var near = float.MaxValue;
            for (var b = 0; b < items.Count; b++)
                if (b != a && partOf[b] >= 0 && Vector3.DistanceSquared(mid, (items[b].Lo + items[b].Hi) * 0.5f) is var dd && dd < near)
                    (best, near) = (b, dd);
            if (best >= 0 && world.AddLink(c, partOf[a], 0, partOf[best], 0))
            {
                links++;
                Console.WriteLine($"[building] \"{d.Name}\": {items[a].Key} touches nothing: welded to the nearest part");
            }
        }
        c.Rebuild();
        Console.WriteLine($"[building] \"{d.Name}\" built: {c.PartCount} parts ({items.Count(i => i.Foundation)} footings), {links} welds, {c.Mass:0} kg, anchored {c.Anchored}");
    }

    /// <summary>
    /// A placed building made a plot: a peg at its corner (a foundation: it holds the plot down) and every other part a ghost where it goes
    /// (<see cref="Construct.Plans"/>). Returns how many ghosts.
    /// </summary>
    public static int ToPlot(ConstructWorld world, Construct c)
    {
        if (c.Dirty)
            c.Rebuild();
        if (BuildingBlocks.Parse(BuildingBlocks.PegKey) is not { } peg)
            return 0;
        var plans = c.Plans ?? [];
        var room = ConstructPlans.Max - plans.Count;
        var n = c.PartCount;
        if (n > room)
        {
            Console.WriteLine($"[building] REFUSED a plot of construct {c.Id}: {n} blocks, past the {ConstructPlans.Max} ghosts a body keeps");
            return 0;
        }
        var corner = new Vector3(c.LocalMin.X - 0.4f, 0, c.LocalMin.Z - 0.4f);
        var p = world.AddPart(c, peg, ConstructWorld.Quantise(corner), 0, 0);
        if (p < 0)
            return 0;
        var doomed = new bool[c.PartCount];
        for (var i = 0; i < n; i++)
        {
            ref var part = ref c.Parts[i];
            plans.Add(new CPlan { Def = part.D, Pos = part.Pos, Rot = part.Rot, Seg = part.Seg });
            doomed[i] = true;
        }
        c.Root = p;
        world.RemoveParts(c, doomed);
        c.Plans = plans;
        c.PlanNote = null;
        world.StructureDirty.Add(c.Id);
        Console.WriteLine($"[building] construct {c.Id} placed as a plot: {n} ghosts, a peg at its corner");
        return n;
    }

    /// <summary>
    /// Server, as a block of a building is shot to nothing (ConstructWorld.DamagePart): it is a ghost where it was, so a new one fitted there
    /// repairs the wall. False: not a building's block, or the body keeps no more ghosts.
    /// </summary>
    public static bool Breached(Construct c, int part)
    {
        var d = c.DefOf(part);
        if (!BuildingBlocks.IsBlock(d) || d.Name == BuildingBlocks.PegKey || !c.Anchored)
            return false;
        var plans = c.Plans ??= [];
        if (plans.Count >= ConstructPlans.Max)
            return false;
        ref var p = ref c.Parts[part];
        plans.Add(new CPlan { Def = d, Pos = p.Pos, Rot = p.Rot, Seg = p.Seg });
        c.PlanNote = null;
        return true;
    }
}
