using System.Diagnostics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>TEMPORARY probe (not for merge): --wrap-time FILE times a design's wraparound window edits, piece by piece.</summary>
public static class WrapTime
{
    public static int Cli(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--wrap-time", StringComparison.OrdinalIgnoreCase));
        var text = File.ReadAllText(args[i + 1]);
        var log = new List<string>();
        void P(string s) { Console.WriteLine(s); log.Add(s); }
        double T(Action a) { var t = Stopwatch.GetTimestamp(); a(); return Stopwatch.GetElapsedTime(t).TotalMilliseconds; }
        var s = new DesignSession();
        P($"load+scene {T(() => s.Apply(new System.Text.Json.Nodes.JsonObject { ["op"] = "load", ["json"] = text }.ToJsonString())):F0} ms");
        var d = s.Design;
        foreach (var w in d.WrapWindows)
        {
            P($"window {w.Id}: panels {w.Panels} span {w.Span} flat {w.Flat}");
            for (var k = 0; k < 4; k++)
            {
                var turn = w.Turn + (k % 2 == 0 ? 1 : -1);
                P($"  setWrapWindow turn {turn}: {T(() => s.Apply($"{{\"op\":\"setWrapWindow\",\"id\":{w.Id},\"turn\":{turn}}}")):F0} ms");
            }
            P($"  scene again (cached): {T(() => s.Scene()):F0} ms");
            DesignScene.WrapLay? l = null;
            P($"  LayWrap {T(() => l = DesignScene.LayWrap(d, w)):F1} ms (n {l!.N}, ok {l.Ok})");
            P($"  WrapMesh {T(() => DesignScene.WrapMesh(d, w)):F1} ms");
            if (d.Hull(w.Hull) is { } h)
            {
                var tris = 0;
                P($"  HullMeshes {T(() => { var m = DesignScene.HullMeshes(d, h, 0); tris = m.Skin.Tris; }):F0} ms, skin tris {tris}");
            }
            P($"  WindowWays {T(() => DesignScene.WindowWays(d)):F1} ms");
        }
        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "wrap-time.txt"), log);
        return 0;
    }
}
