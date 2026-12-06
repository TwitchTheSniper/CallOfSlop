using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--design-hash [FILE|DIR ...] [--out FILE]</c>: a hash of everything a Ship Designer design comes to, for a refactor of the designer
/// to show it changed no ship (the wall-mounted fittings plan, phases 1, 3 and 4). For each design (the shipped ones, every designer
/// start, and any file or folder named) it hashes the design saved again, the designer page's scene, its checks, and each element the
/// game makes of it (its mesh, colours, colliders and boxes), one line each. Run it before and after a change and diff the two files:
/// a line that differs names the design and the element that moved.
/// </summary>
public static class DesignHash
{
    public static int Cli(string[] args)
    {
        var at = Array.FindIndex(args, a => a.Equals("--design-hash", StringComparison.OrdinalIgnoreCase));
        var oi = Array.FindIndex(args, a => a.Equals("--out", StringComparison.OrdinalIgnoreCase));
        var outFile = oi >= 0 && oi + 1 < args.Length ? args[oi + 1] : "design-hash.txt";
        var sources = new List<(string Name, string Json)>();
        foreach (var a in args.Skip(at + 1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)))
        {
            if (Directory.Exists(a))
                foreach (var f in Directory.GetFiles(a, "*.json").Order(StringComparer.Ordinal))
                    sources.Add(("file " + Path.GetFileName(f), File.ReadAllText(f)));
            else if (File.Exists(a))
                sources.Add(("file " + Path.GetFileName(a), File.ReadAllText(a)));
            else
                Console.WriteLine($"[design-hash] REFUSED {a}: no such file or folder");
        }
        var shipped = Path.Combine(AppContext.BaseDirectory, "Constructs", "Designs");
        if (Directory.Exists(shipped))
            foreach (var f in Directory.GetFiles(shipped, "*.json").Order(StringComparer.Ordinal))
                sources.Add(("shipped " + Path.GetFileName(f), File.ReadAllText(f)));
        foreach (var s in DesignTemplates.Starts)
            sources.Add(("start " + s, DesignTemplates.Start(s).ToJson()));
        foreach (var s in DesignVehicles.Starts)
            sources.Add(("start " + s, DesignTemplates.Start(s).ToJson()));
        // Variants that reach the mirror and pair code on every kind (few shipped pieces are on a mirrored pair of bodies): every piece
        // mirrored on its body; every body moved off the middle and made a mirrored pair.
        if (args.Any(a => a.Equals("--variants", StringComparison.OrdinalIgnoreCase)))
            foreach (var (name, json) in sources.ToList())
            {
                var m = ShipDesign.FromJson(json);
                foreach (var p in m.Pieces)
                    p.Mirror = true;
                sources.Add((name + " (mirrored)", m.ToJson()));
                var q = ShipDesign.FromJson(json);
                foreach (var h in q.Hulls)
                    (h.X, h.Mirror) = (Math.Abs(h.X) > 0.01 ? h.X : 6, true);
                sources.Add((name + " (paired)", q.ToJson()));
            }
        // --dump DIR: each design's scene and checks written out as text too, to diff where a hash differs.
        var di = Array.FindIndex(args, a => a.Equals("--dump", StringComparison.OrdinalIgnoreCase));
        var dump = di >= 0 && di + 1 < args.Length ? args[di + 1] : null;
        if (dump is not null)
            Directory.CreateDirectory(dump);
        var lines = new List<string>
        {
            // (the page's catalogue and its defaults, as the designer sends them, for a ship and a ground vehicle)
            $"page\tcatalogue\t{H(DesignSession.Catalogue())}",
            $"page\tcatalogue ground\t{H(DesignSession.Catalogue(true))}",
        };
        var fails = 0;
        foreach (var (name, json) in sources)
        {
            try
            {
                var d = ShipDesign.FromJson(json);
                lines.Add($"{name}\tsaved\t{H(d.ToJson())}");
                lines.Add($"{name}\tscene\t{H(DesignScene.Json(ShipDesign.FromJson(json)))}");
                var issues = DesignScene.Run(ShipDesign.FromJson(json)).Issues;
                lines.Add($"{name}\tchecks\t{H(string.Join("\n", issues.Select(i => i.Level + " " + i.Text)))}");
                if (dump is not null)
                {
                    var stem = Path.Combine(dump, string.Concat(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')));
                    File.WriteAllText(stem + ".scene.json", DesignScene.Json(ShipDesign.FromJson(json)));
                    File.WriteAllLines(stem + ".checks.txt", issues.Select(i => i.Level + " " + i.Text));
                }
                if (DesignParts.Canon(json) is not { } text || DesignParts.Register(text) is not { } hash)
                {
                    lines.Add($"{name}\telements\trefused: {DesignParts.LastRefusal}");
                    continue;
                }
                if (DesignParts.Elements(hash) is not { } els)
                {
                    lines.Add($"{name}\telements\tnone");
                    continue;
                }
                lines.Add($"{name}\telements\t{els.Count}");
                if (dump is not null) // (and the game's build of it: each element's look, its points in the ship's frame, for a picture of a spot)
                {
                    var stem = Path.Combine(dump, string.Concat(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')));
                    using var w = new StreamWriter(stem + ".looks.txt");
                    foreach (var e in els)
                        w.WriteLine($"{e.Id}\t{e.Rot}\t{F(e.Origin.X)},{F(e.Origin.Y)},{F(e.Origin.Z)}\t{string.Join(",", e.Look.Pos.Select(F))}\t{string.Join(",", e.Look.Colour)}");
                }
                foreach (var e in els)
                    lines.Add($"{name}\t{e.Id}\t{H(Element(e))}");
            }
            catch (Exception ex)
            {
                fails++;
                lines.Add($"{name}\tthrew\t{ex.GetType().Name}: {ex.Message}");
            }
        }
        File.WriteAllLines(outFile, lines);
        Console.WriteLine($"[design-hash] {sources.Count} designs, {lines.Count} lines to {outFile}, {fails} threw");
        return fails;
    }

    private static string Element(DesignParts.Element e)
    {
        var b = new StringBuilder();
        b.Append(e.Kind).Append('|').Append(e.Name).Append('|').Append(e.Fn).Append('|').Append(e.Role).Append('|').Append(F(e.Origin.X)).Append(',').Append(F(e.Origin.Y)).Append(',').Append(F(e.Origin.Z));
        b.Append('|').Append(F(e.Kg)).Append('|').Append(F(e.Area)).Append('|').Append(e.Rot).Append('|').Append(e.Seg).Append('|').Append(e.Glass).Append('|').Append(e.LightRoom).Append(',').Append(e.LightGroup);
        foreach (var v in e.Look.Pos)
            b.Append(F(v)).Append(',');
        b.Append('|');
        foreach (var c in e.Look.Colour)
            b.Append(c).Append(',');
        b.Append('|').Append(e.Look.GlassVertices);
        foreach (var h in e.Hulls)
        {
            b.Append("|h");
            foreach (var v in h.V)
                b.Append(F(v.X)).Append(',').Append(F(v.Y)).Append(',').Append(F(v.Z)).Append(';');
        }
        foreach (var x in e.Boxes ?? [])
            b.Append("|b").Append(F(x.Min.X)).Append(',').Append(F(x.Min.Y)).Append(',').Append(F(x.Min.Z)).Append(',').Append(F(x.Max.X)).Append(',').Append(F(x.Max.Y)).Append(',').Append(F(x.Max.Z));
        b.Append("|l").Append(string.Join(",", e.Links)).Append("|w").Append(string.Join(",", e.Wires));
        if (e.Door is { } dr)
            b.Append("|door").Append(F(dr.Pivot.X)).Append(',').Append(F(dr.Pivot.Y)).Append(',').Append(F(dr.Pivot.Z));
        if (e.Door is { } dm)
            b.Append(dm.Slide ? "|slide" : "|swing").Append(dm.Axis).Append(',').Append(F(dm.Travel));
        return b.ToString();
    }

    // (to 0.1 mm: a sum taken in a different order moves the last bits, not the ship)
    private static string F(float v) => MathF.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture);

    private static string H(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..16];
}
