using System.Text;

namespace CallOfSlop;

/// <summary>
/// The Works Planner in shadow (subassembly flow redesign, step 2): beside today's ordering, it reads which steps the main station has
/// fitted and says what it would give each machine (the unfitted steps' nodes in need rank order, at most <see cref="MaxWaiting"/> a
/// machine, a press keeping its fitted die when the next job of the same rank uses it), then compares that with each machine's real head
/// order. A machine working a later rank than the planner would give it is a priority inversion: the stalls of 2026-11-27 to 11-30
/// (walls behind kits at the ovens, decks waiting on Lift Jets) were all of that kind. It changes nothing; it only reports.
/// </summary>
public sealed class PlannerShadow
{
    public const int MaxWaiting = 2; // jobs a machine holds beyond the one it works (Sean's design: at most 2 waiting)

    private readonly BuildTree _tree;
    private readonly WorksCheck _check;
    private readonly WorksModel _works;
    private readonly int[] _stepOf; // each node's blueprint step (the step it serves; -1 the ship or a module)
    private readonly Dictionary<string, int> _rankOfOrder = new(StringComparer.Ordinal); // scratch: the best rank of an order still wanted

    public int Looks, MachineLooks, Inversions, Idle;
    public int Behind, Elsewhere, Made, AtStation, Unasked; // of the inversions: the planner's job queued behind the head, on another machine, made (at a station or riding), asked at a station but of no machine, asked of none

    public PlannerShadow(BuildTree tree, WorksCheck check, WorksModel works)
    {
        (_tree, _check, _works) = (tree, check, works);
        _stepOf = new int[tree.Nodes.Length];
        for (var i = 0; i < tree.Nodes.Length; i++)
        {
            var s = -1;
            for (var k = i; k >= 0 && s < 0; k = tree.Nodes[k].Parent)
                s = tree.Nodes[k].Step;
            _stepOf[i] = s;
        }
    }

    /// <summary>One look: what the planner would release against what the machines work, as lines; <paramref name="fitted"/> per step.</summary>
    public string Look(Construct c, ReadOnlySpan<int> partOf, int maxLines = 12)
    {
        Looks++;
        // What is still wanted: every machine node under an unfitted step, in need rank order (ties: tree order, which is bow-first BFS).
        var wanted = new List<int>();
        _rankOfOrder.Clear();
        Asked(c);
        for (var i = 0; i < _tree.Nodes.Length; i++)
        {
            ref readonly var n = ref _tree.Nodes[i];
            if (n.Kind is NodeKind.Ship or NodeKind.Module || n.Maker == MakerKind.Station || _check.MakersOf[i].Length == 0)
                continue;
            var s = _stepOf[i];
            if (s >= 0 && s < partOf.Length && partOf[s] >= 0)
                continue;
            if (ParentAsked(i))
                continue; // (what it goes into is asked or made already: its own order is that one's input, asked with it or used)
            wanted.Add(i);
            var key = ConstructCrafting.NameOf(n.Order);
            if (!_rankOfOrder.TryGetValue(key, out var r) || n.NeedRank < r)
                _rankOfOrder[key] = n.NeedRank;
        }
        wanted.Sort((a, b) => _tree.Nodes[a].NeedRank != _tree.Nodes[b].NeedRank ? _tree.Nodes[a].NeedRank.CompareTo(_tree.Nodes[b].NeedRank) : a.CompareTo(b));
        // Deal them out: each to the capable machine with the fewest jobs so far, MaxWaiting + 1 a machine.
        var given = new Dictionary<int, List<int>>();
        foreach (var i in wanted)
        {
            int best = -1, bestN = int.MaxValue;
            foreach (var m in _check.MakersOf[i])
            {
                var cnt = given.TryGetValue(m, out var l) ? l.Count : 0;
                if (cnt <= MaxWaiting && cnt < bestN)
                    (best, bestN) = (m, cnt);
            }
            if (best < 0)
                continue;
            if (!given.TryGetValue(best, out var list))
                given[best] = list = new List<int>();
            list.Add(i);
        }
        var sb = new StringBuilder();
        var lines = 0;
        var inv = 0;
        foreach (var mm in _works.Machines)
        {
            MachineLooks++;
            var plan = given.TryGetValue(mm.Part, out var l) && l.Count > 0 ? l[0] : -1;
            var hasHead = WorkOrders.HeadOf(c.Parts[mm.Part], out var head);
            var headName = hasHead ? ConstructCrafting.NameOf(head) : "";
            var headRank = hasHead && _rankOfOrder.TryGetValue(headName, out var hr) ? hr : -1;
            if (plan >= 0 && !hasHead)
                Idle++;
            if (plan < 0 || !hasHead || headRank < 0 || headRank <= _tree.Nodes[plan].NeedRank)
                continue;
            inv++;
            Inversions++;
            var want = ConstructCrafting.NameOf(_tree.Nodes[plan].Order);
            var craft = CraftState(c, want);
            var where = QueuedOn(c, mm.Part, want) ? "behind its head" : QueuedAnywhere(c, want) ? "on another machine"
                : craft == 2 ? "made, at a station or riding" : craft == 1 ? "asked at a station, of no machine" : "asked of none";
            switch (where[0..2]) { case "be": Behind++; break; case "on": Elsewhere++; break; case "ma": Made++; break; case "as" when craft == 1: AtStation++; break; default: Unasked++; break; }
            if (lines++ < maxLines)
                sb.Append($"    {mm.Name} {mm.Part}: works {headName} (rank {headRank}); planner: {_tree.Nodes[plan].Name} (rank {_tree.Nodes[plan].NeedRank}), {where}\n");
        }
        var fittedN = 0;
        foreach (var p in partOf)
            if (p >= 0)
                fittedN++;
        return $"  planner shadow: {fittedN}/{partOf.Length} fitted, {wanted.Count} nodes wanted, {given.Count} machines given work, {inv} working a later rank than the planner would (all looks: {Behind} behind the head, {Elsewhere} on another machine, {Made} made, {AtStation} asked at a station only, {Unasked} asked of none)\n" + sb;
    }

    private readonly HashSet<string> _asked = new(StringComparer.Ordinal); // scratch: every order name asked of a machine or a station now

    private void Asked(Construct c)
    {
        _asked.Clear();
        for (var part = 0; part < c.PartCount; part++)
        {
            if (c.Parts[part].Orders is { Bill: false } q)
                for (var k = 0; k < q.Count; k++)
                    _asked.Add(ConstructCrafting.NameOf(q.Items[k]));
            if (c.Parts[part].Craft is { } cq)
                for (var k = 0; k < cq.Count; k++)
                    if (!cq.Items[k].Cancelled)
                        _asked.Add(ConstructCrafting.NameOf(cq.Items[k].What));
        }
    }

    // Is an order above this node (up to its step's part) asked or made already?
    private bool ParentAsked(int i)
    {
        for (var k = _tree.Nodes[i].Parent; k >= 0; k = _tree.Nodes[k].Parent)
        {
            ref readonly var n = ref _tree.Nodes[k];
            if (n.Kind is NodeKind.Ship or NodeKind.Module)
                return false;
            if (_asked.Contains(ConstructCrafting.NameOf(n.Order)))
                return true;
        }
        return false;
    }

    private static bool QueuedOn(Construct c, int part, string name)
    {
        if (c.Parts[part].Orders is not { Bill: false } q)
            return false;
        for (var k = 1; k < q.Count; k++)
            if (ConstructCrafting.NameOf(q.Items[k]) == name)
                return true;
        return false;
    }

    // 2: some is made for a station's (or an oven's) order of that name (in its tray or riding); 1: a station asks for it, none made; 0: no station asks.
    private int CraftState(Construct c, string name)
    {
        var best = 0;
        for (var part = 0; part < c.PartCount; part++) // (stations and the ovens that ask for their kits' pieces)
            if (c.Parts[part].Craft is { } q)
                for (var k = 0; k < q.Count; k++)
                    if (!q.Items[k].Cancelled && ConstructCrafting.NameOf(q.Items[k].What) == name)
                        best = Math.Max(best, q.Items[k].Got + q.Items[k].Sent > 0 ? 2 : 1);
        return best;
    }

    private bool QueuedAnywhere(Construct c, string name)
    {
        foreach (var m in _works.Machines)
            if (c.Parts[m.Part].Orders is { Bill: false, Count: > 0 } q)
                for (var k = 0; k < q.Count; k++)
                    if (ConstructCrafting.NameOf(q.Items[k]) == name)
                        return true;
        return false;
    }
}
