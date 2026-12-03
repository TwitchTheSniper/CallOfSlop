using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The window tool's verb for core logs (underground brief K6): <c>coresection [N] [DEPTH]</c> (host) stands a small works by the player (a
/// Planner Console watching a Line Console whose Run wire holds a Rotary Head: an Extraction line), logs N core holes (3 by default) DEPTH m
/// deep (40) in a line across the nearest ore body within 300 m of it (or by the works when none), and opens the planner on that line's
/// Section view, to see the slice drawn. <c>coresection list</c> lists the world's core logs (after <c>loadworld</c>).
/// </summary>
public static unsafe partial class Program
{
    private static bool WsCoreKnown(string action) => action.Split(' ', 2)[0].ToLowerInvariant() is "coresection";

    private static bool WsCoreVerb(Game g, Player me, string verb, string arg)
    {
        if (verb != "coresection")
            return false;
        if (!g.IsServer || g.Constructs.Resources is not { } field)
        {
            WsFail("coresection: host only, on a world with ore");
            return true;
        }
        if (arg == "list") // ("coresection list": the world's core logs, as after a load)
        {
            WsSay($"coresection: {g.Constructs.CoreLogs.Logs.Count} core logs");
            foreach (var l in g.Constructs.CoreLogs.Logs)
                WsSay($"  {l.Describe()}");
            return true;
        }
        var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var n = words.Length > 0 && int.TryParse(words[0], out var nn) ? Math.Clamp(nn, 2, 12) : 3;
        var depth = words.Length > 1 && float.TryParse(words[1], System.Globalization.CultureInfo.InvariantCulture, out var dd) ? Math.Clamp(dd, 2, 250) : 40f;
        var w = g.Constructs;
        var up = GravityFrames.UpAt(me.Position);
        var fwd = new Vector3(MathF.Sin(me.Yaw), 0, -MathF.Cos(me.Yaw));
        fwd = Vector3.Normalize(fwd - up * Vector3.Dot(fwd, up) + new Vector3(1e-4f, 0, 0));
        var at = me.Position + fwd * 3 + up * 0.6f;
        var works = w.Create(at, Quaternion.Identity)!;
        var planner = w.AddPart(works, ConstructParts.Need("Planner Console"), Vector3.Zero, 0);
        var line = w.AddPart(works, ConstructParts.Need("Line Console"), new Vector3(3, 0, 0), 0);
        var head = w.AddPart(works, ConstructParts.Need("Rotary Head"), new Vector3(6, 0, 0), 0);
        ConstructRoutes.Add(w, works, RouteType.Data, planner, ConstructRoutes.DataPortByte(1), CRoute.NoParent, 0, Vector3.Zero, [], line, ConstructRoutes.WatchPort);
        ConstructRoutes.Add(w, works, RouteType.Data, line, ConstructRoutes.DataPortByte(0), CRoute.NoParent, 0, Vector3.Zero, [], head, ConstructRoutes.DataPortByte(0));
        works.Anchored = works.Pinned = true;
        works.Rebuild();
        // The holes: across the nearest ore body's middle, 15 m apart, or by the works.
        var mid = at;
        var best = 300f * 300f;
        for (var i = 0; i < field.DepositCount; i++)
            if (field.KindOf(i).Body is { DrillOnly: false } && Vector3.DistanceSquared(field.MiddleOf(i), at) is var d2 && d2 < best)
                (best, mid) = (d2, field.PointIn(i, 0, 0, 0));
        var across = Vector3.Normalize(Vector3.Cross(up, fwd));
        for (var k = 0; k < n; k++)
        {
            var p = mid + across * ((k - (n - 1) * 0.5f) * 15f);
            var u = GravityFrames.UpAt(p);
            var top = p + u * (field.DepthUnder(p));
            w.CoreLogs.Note(field, top, -u, depth);
        }
        OpenPlanner(g, works.Id, planner);
        Ui.PlannerShowSection(w, works, line);
        WsSay($"coresection: works {works.Id}, {w.CoreLogs.Logs.Count} core logs, the first {w.CoreLogs.Logs[0].Describe()}");
        _wsWait = 5;
        return true;
    }
}
