namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The hull cabinets on the service network (B3, DesignCabinets.cs): each run of columns (one room's side, end to end) has its chase, the
/// road on the plinth behind the base tier, and its ledge behind the mid tier where that tier is shallow enough to leave one; a gap of up to
/// 1.6 m between two runs on one side (a doorway) is crossed under the floor by a sill duct; and each Shell bay column is a nook. The
/// stitching pass joins a run's chase to the rest of the network.
/// </summary>
public static partial class DesignNetwork
{
    /// <summary>A shell's gauge (m): a chase or ledge narrower than this is no road.</summary>
    public const double ShellGauge = 0.22;

    private static void CabinetRuns(ShipDesign d, Frame f, List<Run> runs, List<(Run, double, Run, double, NetEdgeClass, float, float, bool)> links)
    {
        if (d.Cabinets.Count == 0 || d.Stacked)
            return;
        var lays = DesignCabinets.LayAll(d);
        Run? lastChase = null;
        DesignCabinets.Lay? lastEnd = null;
        foreach (var run in DesignCabinets.Runs(lays))
        {
            // The chase: along the plinth's top behind the base tier, where it is a shell's gauge or more (a cut-to-hull column closes it).
            var open = run.Where(l => l.Chase >= ShellGauge).ToList();
            Run? chase = null;
            if (open.Count > 0)
            {
                var x = open.Average(l => (l.T[0].Back0 + l.Side * l.Chase / 2));
                var y = open[0].Floor + DesignCabinets.PlinthH + 0.11;
                chase = new Run(NetEdgeClass.Chase, x, y, open[0].C.Z0 + 0.02, open[^1].C.Z1 - 0.02, (float)Math.Min(0.3, open.Min(l => l.Chase)), 0.22f, false, false, "chase");
                runs.Add(chase);
            }
            var ledge = run.Where(l => l.T[1].On && !l.T[1].Trim && l.Ledge >= 0.12).ToList();
            if (ledge.Count >= 2 && chase != null)
            {
                var x = ledge.Average(l => (l.T[1].Back0 + l.Side * l.Ledge / 2));
                var y = ledge[0].Floor + DesignCabinets.Tiers[1].Y0 + 0.11;
                var lr = new Run(NetEdgeClass.Ledge, x, y, ledge[0].C.Z0 + 0.02, ledge[^1].C.Z1 - 0.02, (float)Math.Min(0.3, ledge.Min(l => l.Ledge)), 0.22f, false, false, "ledge");
                runs.Add(lr);
                // up to it by the shell bay's riser, else at the run's fore end
                var up = run.FirstOrDefault(l => l.T[0].Fill == "SBY") ?? ledge[0];
                var v = Math.Clamp(up.C.Z, lr.V0, lr.V1);
                var vc = Math.Clamp(up.C.Z, chase.V0, chase.V1);
                chase.Stops.Add(vc);
                lr.Stops.Add(v);
                links.Add((chase, vc, lr, v, NetEdgeClass.Riser, 0.25f, 0.6f, false));
            }
            // A sill duct under a doorway between this run and the last on the same side of the same room.
            if (chase != null && lastChase != null && lastEnd != null && lastEnd.R == run[0].R && lastEnd.Side == run[0].Side
                && run[0].C.Z0 - lastEnd.C.Z1 is var gap && gap > 0.05 && gap <= 1.6)
                links.Add((lastChase, lastChase.V1, chase, chase.V0, NetEdgeClass.SillDuct, 0.3f, 0.22f, false));
            lastChase = chase ?? lastChase;
            lastEnd = run[^1];
        }
    }

    /// <summary>Each Shell bay column a nook, on a spur from its chase (or the nearest run).</summary>
    private static void CabinetNooks(ShipDesign d, G g)
    {
        if (d.Cabinets.Count == 0)
            return;
        foreach (var l in DesignCabinets.LayAll(d))
        {
            if (!l.Ok || l.T[0].Fill != "SBY")
                continue;
            var p = new[] { (l.Front + l.T[0].Back0) / 2, l.Floor + 0.3, l.C.Z };
            var n = g.Node(p, NetNodeKind.Nook, "Shell bay");
            g.N[n].RoomId = l.R.Id;
            // (a room's reach, as a Shell nook piece's: on a small ship whose rooms fill the hull the runs are few and short, and a bay
            // 4 m from the nearest was left with no way out, so no hatch could be reached: Karl's Grafter, 2026-12-01)
            var (e, t, dist) = g.Nearest(p);
            if (e >= 0 && dist <= RoomReach)
                g.Edge(n, g.Split(e, t, Reuse), NetEdgeClass.PortBranch, 0.3f, 0.3f, false, true);
        }
    }
}
