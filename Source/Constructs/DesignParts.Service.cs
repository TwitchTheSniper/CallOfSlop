using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Design parts, the service network's runs (phase B2, docs/sandbox/SERVICE-NETWORK.md): one element, <c>service</c>, whose look is the
/// designer's own network mesh (DesignService.Mesh: crawlways, ducts, risers, flap valves, nooks, cables on their brackets), built from the
/// network the air stage routed (<see cref="AirLayout.Network"/>), so the game and the designer page draw the same. It collides with
/// nothing and nobody can stand in it (Karl: no person enters the network; the runs are under the floors, behind the walls and over the
/// ceilings, a corridor's soffit 30 cm under its ceiling). What the cables feed and a cut's effects are the run time's: ShipNetworkState.cs.
/// </summary>
public static partial class DesignParts
{
    public const float ServiceKgPerM = 12f; // the runs' mass a metre (ducts, brackets, cables)
    private const int ServiceEdgesPerStep = 8; // the runs made in one step of a spawn

    /// <summary>A design part F does nothing else on (a floor, a wall, the skin, a plain piece): F there near a cut cable splices it
    /// (Game/GameServiceNetwork.cs), never in place of a door, seat, switch, lift or store.</summary>
    public static bool PlainForSplice(ConstructPartDef d) =>
        IsDesign(d) && d.Role is PartRole.Frame or PartRole.Panel && d.Logic == CLogic.None && !KeepsUse(d)
        && ElementOf(d) is { Fn.Length: 0, Kind: "floor" or "band" or "join" or "piece" or "service" };

    private static IEnumerable<int> AddService(Steps st)
    {
        var (d, els) = (st.D, st.Els);
        if (d.Rooms.Count == 0)
            yield break;
        var net = st.Air?.Network ?? DesignNetwork.Route(d, st.Check ??= DesignScene.Run(d));
        if (net.Edges.Count == 0)
            yield break;
        // (a slice of runs a step, so a spawn's tick stays in its budget: the whole mesh is 25-55 ms on a big ship)
        var e = new Element { Id = "service", Kind = "service", Name = "Service network", Mesh = new LookBuilder(), NoCollider = true };
        double ms = 0;
        var tris = 0;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        foreach (var m in DesignService.Pieces(d, net, ServiceEdgesPerStep))
        {
            for (var t = 0; t < m.Tris; t++)
                e.Mesh.AddTri(m, t, Vector3.One, new Vector3(float.NaN), m.IsGlow(t), zup: d.Stacked);
            tris += m.Tris;
            ms += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            yield return els.Count;
            t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        }
        if (tris == 0)
            yield break;
        e.Area = e.Mesh.Area;
        e.Kg = MathF.Max(1f, (float)net.LengthM * ServiceKgPerM);
        // (its mass at the network's middle: a 1 cm box, as a lamp element's is)
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var n in net.Nodes)
            (lo, hi) = (Vector3.Min(lo, new Vector3((float)n.X, (float)n.Y, (float)n.Z)), Vector3.Max(hi, new Vector3((float)n.X, (float)n.Y, (float)n.Z)));
        var mid = (lo + hi) * 0.5f;
        (e.BoxMin, e.BoxMax) = (mid - new Vector3(0.005f), mid + new Vector3(0.005f));
        els.Add(e);
        var at = els.Count - 1;
        // (welded to the main hull's band at every node along it, so a band shot away never takes the whole network off as a wreck)
        foreach (var n in net.Nodes)
            if (st.BandAt(d.Hulls[0].Id, 0, d.Stacked ? n.Y : n.Z) is var b and >= 0)
                Weld(els, b, at);
        Console.WriteLine($"[design] \"{d.Name}\"'s service network: {net.Nodes.Count} nodes, {net.Edges.Count} runs, {net.LengthM:0} m, {tris} triangles, made in {ms:0} ms ({DesignService.LastClipMs:0} ms pulling it inside the skin)");
        yield return els.Count;
    }
}
