using System.Numerics;

namespace CallOfSlop;

/// <summary>What the linking tool's edit modes do to a routed link (CAct.RouteEdit).</summary>
public enum RouteEditOp : byte
{
    Delete, // the link and every branch off it
    MoveNode, // one node to a new place (the link re-checked)
    Repair, // every segment back to full health (the wrench or the welder)
    Size, // a conveyor's width and height (the position's x and y, metres; protocol 244: ConstructConveyor.cs)
}

/// <summary>
/// The linking tool's routed links on the server (decision 20; docs/sandbox/CONSTRUCTS.md, "Routed links"): a whole link
/// as the client routed it (CAct.Route), re-checked with the same rules (ConstructRoutes.Check) from where the player
/// stands; deleting, moving a node and repairing (CAct.RouteEdit).
/// </summary>
public sealed partial class ConstructEdits
{
    /// <summary>The linking tool: a routed link. The player stands at its input, the end they clicked last (or the Build Gantry's camera does): a long link is laid walking along it, so its output may be far behind. Null, or why not.</summary>
    public string? Route(ConstructWorld world, byte player, Vector3 eye, ushort body, RouteType type, int from, byte fromPort, int parent, int parentSeg,
        Vector3 junction, ReadOnlySpan<CRouteNode> nodes, int to, byte toPort)
    {
        if (Linking(world, player, eye, body, to, out var c) is { } why)
            return why;
        if (parent == CRoute.NoParent && Linking(world, player, eye, body, from, out _, inReach: false) is { } why2)
            return why2;
        if (ConstructRoutes.Check(world, c!, type, from, fromPort, parent, parentSeg, junction, nodes, to, toPort, tidy: true) is { } bad) // (the tool's: nodes fixed to structure only, ConstructRoutesWalls.cs)
            return bad;
        if (ConstructRoutes.Add(world, c!, type, from, fromPort, parent, parentSeg, junction, nodes, to, toPort) < 0)
            return "no room for another link";
        c!.Rebuild();
        Done.Add($"player {player}: {ConstructRoutes.Name(type)} {(parent == CRoute.NoParent ? c.DefOf(from).Name : "branch")} -> {c.DefOf(to).Name} on construct {c.Id} ({nodes.Length} nodes)");
        return null;
    }

    /// <summary>How far point <paramref name="p"/> of a link is for an edit: from the eye; through the Build Gantry's camera, anywhere in its range is in reach.</summary>
    private float LinkReachDistance(Vector3 eye, Vector3 p) =>
        _gantryReach && Vector3.Distance(_gantrySpot, p) <= _gantryRange ? 0f : Vector3.Distance(eye, p);

    private readonly LoomPlan _loom = new();

    /// <summary>The linking tool's Loom: links laid side by side along one run, all of them or none. The client's copy may be a moment old, so each link must still match.</summary>
    public string? Loom(ConstructWorld world, byte player, Vector3 eye, ushort body, ReadOnlySpan<int> routes, ReadOnlySpan<ushort> sources, ReadOnlySpan<ushort> tos,
        ReadOnlySpan<CRouteNode> guide, Vector3 normal)
    {
        ref var h = ref Hands[player];
        if (h.Seated)
            return "get out of the seat first";
        if (h.Tool != ConstructTool.Linker)
            return "take out the linking tool to edit links";
        if (world.Get(body) is not { } c)
            return "that link is gone";
        for (var i = 0; i < routes.Length; i++)
            if (routes[i] >= c.RouteCount || c.Routes[routes[i]].Source != sources[i] || c.Routes[routes[i]].To != tos[i])
                return "that link has changed";
        for (var i = 0; i < guide.Length; i++)
        {
            if (guide[i].Host >= c.PartCount)
                return "a node must sit on this construct";
            var seg = c.Parts[guide[i].Host].Seg;
            c.WorldFrame(seg, out var q, out var t);
            if (LinkReachDistance(eye, t + Vector3.Transform(guide[i].Pos, q)) > ConstructBuild.Reach + 1f && i == guide.Length - 1)
                return "too far away";
        }
        if (Contested(c, player) is { } defended)
            return defended;
        if (ConstructRoutes.LoomPlanFor(c, routes, guide, normal, _loom) is { } why)
            return why;
        var extra = 0;
        for (var i = 0; i < _loom.Count; i++)
            extra += _loom.Counts[i] - c.Routes[_loom.Links[i]].Count;
        if (c.RouteNodeCount + extra > Construct.MaxRouteNodes)
            return "no room for more nodes on this construct";
        for (var i = 0; i < _loom.Count; i++)
            ConstructRoutes.Replace(world, c, _loom.Links[i], _loom.Nodes[i].AsSpan(0, _loom.Counts[i]));
        c.Rebuild();
        Done.Add($"player {player}: loomed {_loom.Count} links on construct {c.Id}");
        return null;
    }

    /// <summary>
    /// The linking tool's edit modes, and repairs with the wrench or the welder: <paramref name="op"/> on link
    /// <paramref name="route"/> (<paramref name="source"/> and <paramref name="to"/> must still match it: the client's
    /// copy may be a moment old). Null, or why not.
    /// </summary>
    public string? RouteEdit(ConstructWorld world, byte player, Vector3 eye, ushort body, RouteEditOp op, int route, int node, ushort source, ushort to, Vector3 pos, ushort host)
    {
        ref var h = ref Hands[player];
        if (h.Seated)
            return "get out of the seat first";
        if (world.Get(body) is not { } c || route < 0 || route >= c.RouteCount)
            return "that link is gone";
        ref var r = ref c.Routes[route];
        if (r.Source != source || r.To != to)
            return "that link has changed";
        if (op == RouteEditOp.Repair ? h.Tool != ConstructTool.Welder : h.Tool != ConstructTool.Linker)
            return op == RouteEditOp.Repair ? "take out the attach tool to repair a link" : "take out the linking tool to edit links";
        // In reach: the nearest point of the link.
        var near = float.MaxValue;
        for (var i = -1; i <= r.Count; i++)
            near = MathF.Min(near, LinkReachDistance(eye, ConstructRoutes.WorldPoint(c, route, i)));
        if (near > ConstructBuild.Reach + 1f)
            return "too far away";
        if (Contested(c, player) is { } defended)
            return defended; // (decision 19: an enemy's construct while its owner is near)
        switch (op)
        {
            case RouteEditOp.Delete:
                var name = ConstructRoutes.Name(r.Type);
                ConstructRoutes.Remove(world, c, route);
                c.Rebuild();
                Done.Add($"player {player}: deleted a {name} on construct {c.Id}");
                return null;
            case RouteEditOp.MoveNode:
                if (host >= c.PartCount)
                    return "a node must sit on this construct";
                if (ConstructRoutes.MoveNode(world, c, route, node, pos, host) is { } why)
                    return why;
                c.Rebuild();
                return null;
            case RouteEditOp.Repair:
                if (!ConstructRoutes.Repair(world, c, route))
                    return $"that {ConstructRoutes.Name(r.Type)} isn't damaged";
                c.Rebuild();
                Done.Add($"player {player}: repaired a {ConstructRoutes.Name(r.Type)} on construct {c.Id}");
                return null;
            case RouteEditOp.Size:
            {
                if (r.Type == RouteType.Belt)
                {
                    // A bulk belt: its width alone, 0.3 to 3 m in 10 cm steps (its speed and load follow: BulkBelts.cs).
                    var bw = (int)MathF.Round(pos.X * 100 / BulkBelts.StepWidthCm) * BulkBelts.StepWidthCm;
                    if (bw < BulkBelts.MinWidthCm || bw > BulkBelts.MaxWidthCm)
                        return $"a bulk belt is {BulkBelts.MinWidthCm / 100f:0.0} to {BulkBelts.MaxWidthCm / 100f:0.0} m wide";
                    r.ConvW = (ushort)bw;
                    r.ConvH = 0;
                    world.StructureDirty.Add(c.Id);
                    Done.Add($"player {player}: bulk belt on construct {c.Id} set to {bw} cm wide");
                    return null;
                }
                if (r.Type != RouteType.Conveyor)
                    return "only a conveyor or a bulk belt is set to a size";
                var w = (int)MathF.Round(pos.X * 100 / ConstructConveyor.StepCm) * ConstructConveyor.StepCm;
                var hh = (int)MathF.Round(pos.Y * 100 / ConstructConveyor.StepCm) * ConstructConveyor.StepCm;
                if (ConstructConveyor.SizeRefusal(c, route, w, hh) is { } bad)
                    return bad;
                r.ConvW = (ushort)w;
                r.ConvH = (ushort)hh;
                c.Wake(); // (the machine at its start retries the piece waiting on its die at its next step: ConstructExtruder, ConstructPress)
                world.StructureDirty.Add(c.Id);
                Done.Add($"player {player}: conveyor on construct {c.Id} set to {w} x {hh} cm");
                return null;
            }
        }
        return "no such edit";
    }
}
