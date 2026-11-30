using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--start-pictures OUT.png</c>: every "New from..." start's drop-down picture (DesignThumb.cs) on one sheet, four across, with each
/// start's bodies, decks and the designer's own check counts printed, so a new blank hull is looked at before it ships (Karl, 2026-11-29).
/// </summary>
public static class StartPictures
{
    public static int Cli(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--start-pictures", StringComparison.OrdinalIgnoreCase));
        var path = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : "start-pictures.png";
        const int Cols = 4, Pad = 6;
        var starts = DesignTemplates.Starts;
        int cw = DesignThumb.W + Pad, ch = DesignThumb.H + Pad;
        int rows = (starts.Length + Cols - 1) / Cols, w = Cols * cw, h = rows * ch;
        var rgb = new byte[w * h * 3];
        Array.Fill(rgb, (byte)40);
        var bad = 0;
        for (var k = 0; k < starts.Length; k++)
        {
            var d = DesignTemplates.Start(starts[k]);
            var c = DesignScene.Run(d);
            var errors = c.Issues.Count(q => q.Level == "error");
            bad += errors;
            var (x0, x1, y0, y1, z0, z1) = d.Hulls.Select(b => b.Bounds()).Aggregate((a, b) => (Math.Min(a.Item1, b.Item1), Math.Max(a.Item2, b.Item2), Math.Min(a.Item3, b.Item3), Math.Max(a.Item4, b.Item4), Math.Min(a.Item5, b.Item5), Math.Max(a.Item6, b.Item6)));
            Console.WriteLine($"{starts[k],-18} {d.Hulls.Count,2} bodies {d.Decks.Count} decks  {z1 - z0,5:0.0} x {x1 - x0,4:0.0} x {y1 - y0,4:0.0} m  {errors} errors {c.Issues.Count - errors} notes  {DesignTemplates.StartRole(starts[k])}");
            foreach (var line in Joins(d))
                Console.WriteLine("    " + line);
            foreach (var q in c.Issues.Take(4))
                Console.WriteLine($"    {q.Level}: {q.Text}");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var px = DesignThumb.ForStart(starts[k])!;
            Console.WriteLine($"    picture in {sw.Elapsed.TotalMilliseconds:0.0} ms");
            int ox = k % Cols * cw + Pad / 2, oy = k / Cols * ch + Pad / 2;
            for (var y = 0; y < DesignThumb.H; y++)
                for (var x = 0; x < DesignThumb.W; x++)
                {
                    var s = (y * DesignThumb.W + x) * 4;
                    var a = px[s + 3] / 255f;
                    var o = ((oy + y) * w + ox + x) * 3;
                    for (var j = 0; j < 3; j++)
                        rgb[o + j] = (byte)(px[s + j] * a + 52 * (1 - a));
                }
        }
        MapKit.PngWriter.Write(path, w, h, rgb);
        Console.WriteLine($"{starts.Length} starts drawn to {path}; {bad} errors");
        return 0;
    }

    /// <summary>
    /// Which bodies hold together (Neon's trial 19 found tanks and rails floating free): body A touches body B when a vertex of A's skin lies inside
    /// B's skin (1 cm grace), either way round. Each body's deepest reach across into a neighbour is printed, and a ship in more than one group says FLOATS.
    /// </summary>
    private static IEnumerable<string> Joins(ShipDesign d)
    {
        var n = d.Hulls.Count;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        var lines = new List<string>();
        for (var a = 0; a < n; a++)
        {
            var A = d.Hulls[a];
            var best = (B: -1, Depth: double.NegativeInfinity);
            var pts = new List<(double X, double Y, double Z)>();
            for (var ca = 0; ca < A.Copies; ca++)
            {
                var (sk, f, af) = DesignScene.HullMesh(d, A, ca);
                foreach (var m in new[] { sk, f, af })
                    for (var v = 0; v + 2 < m.P.Count; v += 3)
                        pts.Add((m.P[v], m.P[v + 1], m.P[v + 2]));
            }
            for (var b = 0; b < n; b++)
            {
                if (b == a)
                    continue;
                var B = d.Hulls[b];
                var deep = double.NegativeInfinity;
                foreach (var (x, y, z) in pts)
                    for (var cb = 0; cb < B.Copies; cb++)
                    {
                        var half = B.SkinHalf(z - B.Z, y - B.Y);
                        if (half < 0)
                            continue;
                        var depth = half - Math.Abs(x - B.CopyX(cb));
                        deep = Math.Max(deep, depth);
                        if (depth > best.Depth)
                            best = (b, depth);
                    }
                if (deep > -0.01)
                    parent[Find(a)] = Find(b); // (any of A's skin in B's joins them)
            }
            if (n > 1)
                lines.Add($"{A.Name}: {(best.B < 0 ? "nothing beside it" : $"{(best.Depth > -0.01 ? "in" : "short of")} {d.Hulls[best.B].Name} by {Math.Abs(best.Depth):0.00} m")}");
        }
        var groups = Enumerable.Range(0, n).Select(Find).Distinct().Count();
        if (groups > 1)
            lines.Add($"FLOATS: {groups} separate groups of bodies");
        return lines;
    }
}
