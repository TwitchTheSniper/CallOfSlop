using System.Globalization;
using System.Text;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--room-fill [START|FILE,...] [--crew N] [--role R] [--keep] [--out DIR]</c>: the room fill's layouts (DesignRoomFill.cs) for each
/// start or design file, as one HTML page of plans to scale (each deck's skin at the floor, rooms by kind, the walls rooms out to the
/// hull follow, doors and shafts), each layout also saved as a design, and the designer's checks before and after printed (Karl, 2026-12-02).
/// With no starts: the Courier skiff, the Salvage tug, the Frigate and the Destroyer.
/// </summary>
public static class RoomFillPictures
{
    public static int Cli(string[] args)
    {
        string? Arg(string k)
        {
            var i = Array.FindIndex(args, a => a.Equals(k, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[i + 1] : null;
        }
        var names = Arg("--room-fill")?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? ["Courier skiff", "Salvage tug", "Frigate", "Destroyer"];
        var crew = int.TryParse(Arg("--crew"), out var c) ? c : 0;
        var role = Arg("--role") ?? "";
        var keep = args.Any(a => a.Equals("--keep", StringComparison.OrdinalIgnoreCase));
        var dir = Arg("--out") ?? "room-fill";
        Directory.CreateDirectory(dir);
        var html = new StringBuilder();
        html.Append("<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>Room fill layouts</title><style>")
            .Append("body{background:#1b2028;color:#dde3ea;font:14px system-ui,sans-serif;margin:16px}h2{margin:28px 0 4px}h3{margin:14px 0 2px;font-size:15px}")
            .Append(".lay{display:inline-block;vertical-align:top;margin:0 18px 18px 0;background:#232a34;border-radius:8px;padding:10px;max-width:100%}")
            .Append(".m{color:#f0a070;font-size:12px}.n{color:#9fb0c0;font-size:12px}svg{display:block;max-width:100%;height:auto}</style></head><body><h1>Room fill layouts</h1>");
        var failed = 0;
        foreach (var name in names)
        {
            var d = File.Exists(name) ? ShipDesign.FromJson(File.ReadAllText(name)) : DesignTemplates.Start(name);
            if (d.Hulls.Count == 0)
            {
                Console.WriteLine($"{name}: no such start or file");
                failed++;
                continue;
            }
            var before = DesignScene.Run(d).Issues.Where(q => q.Level == "error").Select(q => q.Text).ToHashSet();
            var r = role.Length > 0 ? role : DesignRoomFill.RoleOf(d);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var plans = DesignRoomFill.Propose(d, new DesignRoomFill.Brief(0, crew, r, keep));
            Console.WriteLine($"{name} ({r}): {plans.Count} layouts in {sw.Elapsed.TotalMilliseconds:0} ms");
            html.Append($"<section><h2>{Esc(name)}</h2><div class=n>{Esc(r)}, crew {plans[0].Crew}, {d.Decks.Count} deck(s); usable floor {plans[0].UsableM2:0} m2</div>");
            for (var k = 0; k < plans.Count; k++)
            {
                var p = plans[k];
                var copy = ShipDesign.FromJson(d.ToJson(false));
                DesignRoomFill.Apply(copy, p, keep);
                var chk = DesignScene.Run(copy);
                var errs = chk.Issues.Where(q => q.Level == "error" && !before.Contains(q.Text) && !q.Text.StartsWith("No way aboard", StringComparison.Ordinal)).ToList(); // (a blank hull has no hatch: that one is the hull's, not the fill's)
                var warns = chk.Issues.Count(q => q.Level == "warn");
                var skin = copy.Rooms.Sum(q => DesignScene.Area(copy, q));
                var file = Path.Combine(dir, $"{Slug(name)}-{k + 1}-{Slug(p.Layout)}.json");
                copy.Name = $"{d.Name.Replace(" (blank)", "")} ({p.Layout})";
                File.WriteAllText(file, copy.ToJson());
                Console.WriteLine($"  [{k + 1}] {p.Layout,-14} {copy.Rooms.Count,3} rooms  boxes {p.Cover * 100,3:0}% of the grid, {skin:0} m2 to the skin  {errs.Count} new errors {warns} warnings -> {file}");
                foreach (var e in errs.Take(6)) Console.WriteLine($"      error: {e.Text}");
                foreach (var m in p.Missing) Console.WriteLine($"      missing: {m}");
                foreach (var m in p.Remarks) Console.WriteLine($"      note: {m}");
                failed += errs.Count;
                html.Append($"<div class=lay><h3>{k + 1}. {Esc(p.Layout)}</h3><div class=n>{Esc(p.Note)}<br>{copy.Rooms.Count} rooms, {skin:0} m2 of floor to the skin; {errs.Count} new errors, {warns} warnings</div>");
                foreach (var m in p.Missing) html.Append($"<div class=m>Missing: {Esc(m)}</div>");
                foreach (var e in errs.Take(4)) html.Append($"<div class=m>Error: {Esc(e.Text)}</div>");
                html.Append(Svg(copy, chk));
                html.Append("</div>");
            }
            html.Append("</section>");
        }
        html.Append("</body></html>");
        var page = Path.Combine(dir, "room-fill.html");
        File.WriteAllText(page, html.ToString());
        Console.WriteLine($"Plans written to {page}");
        return failed;
    }

    private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    private static string Slug(string s) => new([.. s.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')]);
    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Each deck as a plan: the bow up the page, x across, 18 px a metre (smaller on a long ship).</summary>
    private static string Svg(ShipDesign d, DesignScene.Check chk)
    {
        double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
        foreach (var hb0 in d.Hulls)
        {
            var b = hb0.Bounds();
            (x0, x1, z0, z1) = (Math.Min(x0, b.Item1), Math.Max(x1, b.Item2), Math.Min(z0, b.Item5), Math.Max(z1, b.Item6));
        }
        var px = Math.Min(18, 560 / Math.Max(1, z1 - z0));
        double w = (x1 - x0) * px + 20, h = (z1 - z0) * px + 36;
        var order = Enumerable.Range(0, d.Decks.Count).OrderByDescending(k => d.Decks[k].Floor).ToList(); // top deck first
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(w * order.Count)}\" height=\"{F(h)}\" viewBox=\"0 0 {F(w * order.Count)} {F(h)}\">");
        for (var n = 0; n < order.Count; n++)
        {
            var di = order[n];
            var dk = d.Decks[di];
            double ox = n * w + 10;
            string P(double x, double z) => $"{F(ox + (x - x0) * px)},{F(26 + (z - z0) * px)}";
            sb.Append($"<text x=\"{F(ox)}\" y=\"14\" fill=\"#9fb0c0\" font-size=\"12\">Deck {di + 1} (floor {F(dk.Floor)} m)</text>");
            // The skin at the floor (each body, each copy): where the deck's rooms can reach.
            foreach (var hb in d.Hulls)
                for (var c = 0; c < hb.Copies; c++)
                {
                    var l = new List<string>();
                    var r = new List<string>();
                    for (var z = hb.Front; z <= hb.Back + 1e-6; z += 0.25)
                    {
                        var half = hb.SkinHalf(z, dk.Floor + 0.05 - hb.Y);
                        if (half <= 0)
                        {
                            Close();
                            continue;
                        }
                        l.Add(P(hb.CopyX(c) - half, z + hb.Z));
                        r.Insert(0, P(hb.CopyX(c) + half, z + hb.Z));
                    }
                    Close();
                    void Close()
                    {
                        if (l.Count > 1)
                            sb.Append($"<polygon points=\"{string.Join(' ', l.Concat(r))}\" fill=\"#2e3846\" stroke=\"#7d8ea3\" stroke-width=\"1\"/>");
                        l.Clear();
                        r.Clear();
                    }
                }
            foreach (var rm in d.Rooms.Where(q => q.Deck == di))
            {
                var col = RoomKinds.Find(rm.Kind)?.Colour ?? "#888";
                // The floor it covers (out to the skin where it follows the hull), then its drawn box dashed.
                var (s0, s1) = DesignScene.Span(d, rm);
                var left = new List<string>();
                var right = new List<string>();
                var steps = Math.Max(2, (int)Math.Ceiling((s1 - s0) / 0.25));
                for (var i = 0; i <= steps; i++)
                {
                    var v = s0 + (s1 - s0) * i / steps;
                    var (a, b) = DesignScene.Edges(d, rm, v, 0.05);
                    left.Add(P(a, v));
                    right.Insert(0, P(b, v));
                }
                sb.Append($"<polygon points=\"{string.Join(' ', left.Concat(right))}\" fill=\"{col}\" fill-opacity=\"0.75\" stroke=\"#10141a\" stroke-width=\"1.2\"/>");
                if (rm.ToHull)
                    sb.Append($"<rect x=\"{F(ox + (rm.X0 - x0) * px)}\" y=\"{F(26 + (rm.Z0 - z0) * px)}\" width=\"{F((rm.X1 - rm.X0) * px)}\" height=\"{F((rm.Z1 - rm.Z0) * px)}\" fill=\"none\" stroke=\"#10141a\" stroke-opacity=\"0.5\" stroke-dasharray=\"3 3\"/>");
                var name = rm.Label.Length > 0 ? rm.Label : rm.Kind;
                var fs = Math.Clamp(Math.Min(rm.X1 - rm.X0, rm.Z1 - rm.Z0) * px / 3.2, 6, 11);
                var cx = ox + ((rm.X0 + rm.X1) / 2 - x0) * px;
                var cy = 26 + ((rm.Z0 + rm.Z1) / 2 - z0) * px;
                sb.Append($"<text x=\"{F(cx)}\" y=\"{F(cy)}\" fill=\"#0b0e12\" font-size=\"{F(fs)}\" text-anchor=\"middle\">{Esc(name)}</text>");
                sb.Append($"<text x=\"{F(cx)}\" y=\"{F(cy + fs)}\" fill=\"#0b0e12\" font-size=\"{F(fs * 0.85)}\" text-anchor=\"middle\">{F(Math.Round(DesignScene.Area(d, rm)))} m2</text>");
            }
            // Doors on this deck (a shaft's hole: a ring).
            foreach (var dp in chk.Doors)
                if (Math.Abs(dp.At[1] - dk.Floor) < 0.3)
                    sb.Append($"<circle cx=\"{P(dp.At[0], dp.At[2]).Split(',')[0]}\" cy=\"{P(dp.At[0], dp.At[2]).Split(',')[1]}\" r=\"3\" fill=\"#ffe08a\" stroke=\"#3a2c00\"/>");
        }
        sb.Append("</svg>");
        return sb.ToString();
    }
}
