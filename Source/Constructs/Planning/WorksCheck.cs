using System.Text;

namespace CallOfSlop;

/// <summary>A way round a gap the player may pick at Send (Sean 2026-11-30: pick a choice per gap, then Start).</summary>
public readonly record struct GapChoice(string Label, bool Available, string WhyNot);

/// <summary>Something in the tree no machine on the works makes: the node, how many the ship needs, why each machine of its kind refused, the choices.</summary>
public sealed class Gap
{
    public int Node;
    public int Needed;
    public string Reason = "";
    public readonly List<GapChoice> Choices = new();
}

/// <summary>
/// The works check (subassembly flow redesign, step 1): every node of a <see cref="BuildTree"/> matched to the machines on a
/// <see cref="WorksModel"/> that take its order (the machines' own refusals, <see cref="WorkOrders.Refusal"/> and an Extruder's feed,
/// <see cref="ConstructExtruder.NoFeed"/>), the gaps with their choices, and a rough time: each maker kind's load over its machines.
/// Server or headless; it asks each distinct order once.
/// </summary>
public sealed class WorksCheck
{
    public int[][] MakersOf = []; // per node, the machine parts that take its order (empty: a gap, or a node no machine makes: ship, module)
    public readonly List<Gap> Gaps = new();
    public readonly Dictionary<MakerKind, float> Load = new(); // seconds of work of each kind, the whole ship
    public readonly Dictionary<MakerKind, int> MachinesOf = new();
    public float EstimateSeconds; // the busiest kind's load over its machines, plus the main station's fits
    public MakerKind Bottleneck;
    public int[] ModuleStations = []; // stations other than the main one with no oven: module lines

    public static WorksCheck Run(ConstructWorld world, Construct c, WorksModel works, BuildTree tree)
    {
        var chk = new WorksCheck { MakersOf = new int[tree.Nodes.Length][] };
        var cache = new Dictionary<string, (int[] Makers, string Why)>(StringComparer.Ordinal);
        var gapAt = new Dictionary<string, Gap>(StringComparer.Ordinal);
        foreach (var k in Enum.GetValues<MakerKind>())
            chk.MachinesOf[k] = works.CountOf(k);
        chk.ModuleStations = works.Stations.Where(s => !s.Main && s.Oven < 0).Select(s => s.Part).ToArray();
        for (var i = 0; i < tree.Nodes.Length; i++)
        {
            ref readonly var n = ref tree.Nodes[i];
            chk.MakersOf[i] = [];
            if (n.Kind is NodeKind.Ship or NodeKind.Module || n.Maker == MakerKind.Station)
                continue; // (the ship, a module and a laid dress part are a station's own work: the station check, not a machine's)
            var total = tree.Total(i);
            chk.Load[n.Maker] = chk.Load.GetValueOrDefault(n.Maker) + n.Seconds * total;
            var key = $"{(int)n.Maker}|{ConstructCrafting.NameOf(n.Order)}";
            if (!cache.TryGetValue(key, out var hit))
            {
                hit = Ask(world, c, works, n);
                cache[key] = hit;
            }
            chk.MakersOf[i] = hit.Makers;
            if (hit.Makers.Length > 0)
                continue;
            if (!gapAt.TryGetValue(key, out var gap))
            {
                gap = new Gap { Node = i, Reason = hit.Why };
                Choose(gap, works, n);
                gapAt[key] = gap;
                chk.Gaps.Add(gap);
            }
            gap.Needed += total;
        }
        var worst = 0f;
        foreach (var (kind, secs) in chk.Load)
        {
            var per = secs / Math.Max(1, chk.MachinesOf.GetValueOrDefault(kind));
            if (per > worst)
                (worst, chk.Bottleneck) = (per, kind);
        }
        chk.EstimateSeconds = worst + tree.Steps * PlanTimes.FitStep / 4f; // (a station's rovers fit about four at once while the lines run)
        return chk;
    }

    // The machines of the node's kind that take its order; else the first refusals, as the gap's reason.
    private static (int[] Makers, string Why) Ask(ConstructWorld world, Construct c, WorksModel works, in TreeNode n)
    {
        var makers = new List<int>();
        var why = new List<string>();
        var kindSeen = 0;
        foreach (var m in works.Machines)
        {
            if (!Serves(m.Kind, n.Maker))
                continue;
            kindSeen++;
            var o = n.Order with { Count = 1 };
            var refusal = WorkOrders.Refusal(world, c, m.Part, o);
            if (refusal != null && refusal.Contains("queue is full", StringComparison.Ordinal))
                refusal = null; // (busy is not unable)
            if (refusal == null && m.Kind == MakerKind.Extruder)
                refusal = ConstructExtruder.NoFeed(world, c, m.Part, o);
            if (refusal == null)
                makers.Add(m.Part);
            else if (!why.Contains(refusal))
                why.Add(refusal);
        }
        var text = kindSeen == 0 ? $"no {Label(n.Maker)} on the works" : string.Join("; ", why.Take(2)) + (why.Count > 2 ? $" (+{why.Count - 2} more reasons)" : "");
        return (makers.ToArray(), text);
    }

    // A Panel Former is also an Extruder, a Grow Former takes wheels: the kinds that may take a node's order.
    private static bool Serves(MakerKind machine, MakerKind node) => machine == node || node == MakerKind.Extruder && machine == MakerKind.GrowFormer;

    private static void Choose(Gap gap, WorksModel works, in TreeNode n)
    {
        var d = n.Def != ConstructParts.None ? ConstructParts.Def(n.Def) : null;
        switch (n.Maker)
        {
            case MakerKind.BakeOven:
                var split = d != null && BakeKits.Split(d) != null;
                gap.Choices.Add(new GapChoice("Split into sub-kits on smaller ovens", split, split ? "" : "it doesn't split"));
                gap.Choices.Add(new GapChoice("Fit its pieces loose at the station", true, ""));
                break;
            case MakerKind.Press:
                gap.Choices.Add(new GapChoice("Make its die first", true, ""));
                break;
            case MakerKind.Extruder:
            case MakerKind.GrowFormer:
                gap.Choices.Add(new GapChoice($"Feed an Extruder {RecyclingTable.Current.NameOf(n.Order.Key.Material)}", true, ""));
                break;
            case MakerKind.Assembler:
                gap.Choices.Add(new GapChoice("Hand build", true, ""));
                break;
        }
        gap.Choices.Add(new GapChoice("Another site", false, "remote jobbing isn't built yet"));
    }

    public static string Label(MakerKind k) => k switch
    {
        MakerKind.Extruder => "Extruder",
        MakerKind.GrowFormer => "Grow Former",
        MakerKind.PanelFormer => "Panel Former",
        MakerKind.LaserCutter => "Laser Cutter",
        MakerKind.Press => "Press",
        MakerKind.BakeOven => "Bake Oven",
        MakerKind.Assembler => "Assembler",
        MakerKind.Station => "Building Station",
        _ => "maker",
    };

    public static string Time(float s) => s >= 3600 ? $"{(int)(s / 3600)} h {(int)(s % 3600 / 60)} m" : $"{(int)(s / 60)} m {(int)(s % 60)} s";
}
