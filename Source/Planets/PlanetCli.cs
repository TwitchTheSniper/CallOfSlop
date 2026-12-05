using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// "--check-planetoid FILE [--png OUT.png [--zoom LAT,LON,KM]...] [--at LAT,LON]...": for world makers (docs/planets/PLANETS.md "Making a
/// world"). Loads a planetoid map and prints what its ground is: the features' own bounds, the heights and slopes a
/// sampling finds, how much of it each surface rule colours, the time a height takes, a digest of the sampled heights
/// (the same on every machine) and the ground at any points asked for (a landing ground, a site). The picture is the
/// whole world unrolled (longitude across, north up), coloured and shaded as the game colours it.
/// </summary>
public static class PlanetCli
{
    public static int Run(string[] args)
    {
        using var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true }; // (Console goes to the log file)
        Console.SetOut(stdout);
        string? file = null, png = null;
        var at = new List<(double Lat, double Lon)>();
        var lines = new List<double[]>();
        var zooms = new List<double[]>();
        for (var k = 0; k < args.Length; k++)
        {
            var v = k + 1 < args.Length ? args[k + 1] : null;
            if (args[k].Equals("--check-planetoid", StringComparison.OrdinalIgnoreCase))
                file = v;
            else if (args[k].Equals("--png", StringComparison.OrdinalIgnoreCase))
                png = v;
            else if (args[k].Equals("--at", StringComparison.OrdinalIgnoreCase) && v?.Split(',') is { Length: 2 } ll
                     && double.TryParse(ll[0], System.Globalization.CultureInfo.InvariantCulture, out var la)
                     && double.TryParse(ll[1], System.Globalization.CultureInfo.InvariantCulture, out var lonArg))
                at.Add((la, lonArg));
            else if (args[k].Equals("--zoom", StringComparison.OrdinalIgnoreCase) && v?.Split(',') is { Length: 3 } zi)
            {
                var nums = zi.Select(t => double.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
                if (!nums.Any(double.IsNaN))
                    zooms.Add(nums);
            }
            else if (args[k].Equals("--line", StringComparison.OrdinalIgnoreCase) && v?.Split(',') is { Length: 4 or 5 } li)
            {
                var nums = li.Select(t => double.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
                if (!nums.Any(double.IsNaN))
                    lines.Add(nums);
            }
        }
        if (file == null || !File.Exists(file))
        {
            Console.WriteLine($"ERROR: no file {file}");
            return 1;
        }
        Map m;
        try
        {
            var full = Path.GetFullPath(file);
            var dir = Path.GetDirectoryName(full)!;
            var inPack = Path.GetFileName(Path.GetDirectoryName(dir) ?? "").Equals("Maps", StringComparison.OrdinalIgnoreCase);
            m = MapFile.Load(File.ReadAllText(file), inPack ? Path.GetFileName(dir) + "/" + Path.GetFileName(file) : Path.GetFileName(file), inPack ? dir : "");
        }
        catch (Exception e) when (e is MapFileException or IOException or System.Text.Json.JsonException)
        {
            Console.WriteLine($"REFUSED: {e.Message}");
            return 1;
        }
        if (m.Planetoid is not { } p)
        {
            Console.WriteLine($"ERROR: '{m.Name}' has no \"planetoid\"");
            return 1;
        }
        var cell = p.Radius * Math.PI / 2 / p.N;
        Console.WriteLine($"OK: '{m.Name}': radius {p.Radius:0} m, {p.N} cells a face ({cell:0.00} m), gravity {p.Strength:0.#}, {p.Features.Count} features, "
                          + $"bounds {p.MinHeight:0} to {p.MaxHeight:0} m" + (p.Crust > 0 ? $", hollow (crust {p.Crust:0} m)" : "")
                          + $", sky edge {Math.Max(m.HalfX, m.HalfZ):0} m, {m.Spawns.Count} spawns"
                          + (p.LandingTonnes > 0 ? $", ships land up to {p.LandingTonnes:0} t ({p.LandingWhy})" : ""));

        // A sampling: W x W/2 points, evenly over the sphere's area down each column (sin of the latitude uniform).
        const int w = 720, hgt = 360;
        var hs = new double[w * hgt];
        var us = double.MaxValue;
        for (var pass = 0; pass < 3; pass++) // (the best of three: the first pass also pays for the JIT)
        {
            var sw = Stopwatch.StartNew();
            for (var j = 0; j < hgt; j++)
            {
                var lat = Math.Asin(1 - (j + 0.5) * 2.0 / hgt);
                for (var i = 0; i < w; i++)
                {
                    Dir(lat, (i + 0.5) * 2 * Math.PI / w - Math.PI, out var x, out var y, out var z);
                    hs[j * w + i] = p.HeightAt(x, y, z);
                }
            }
            us = Math.Min(us, sw.Elapsed.TotalMilliseconds * 1000 / hs.Length);
        }
        double lo = double.MaxValue, hi = double.MinValue, sum = 0;
        uint digest = 2166136261;
        foreach (var h in hs)
        {
            lo = Math.Min(lo, h);
            hi = Math.Max(hi, h);
            sum += h;
            digest = (digest ^ (uint)(long)Math.Round(h * 1024)) * 16777619;
        }
        Console.WriteLine($"heights: {lo:0.0} to {hi:0.0} m, mean {sum / hs.Length:0.0} m over {hs.Length} points; {us:0.00} us a height (a {Planetoid.Tile + 1} x {Planetoid.Tile + 1} tile about {us * (Planetoid.Tile + 1) * (Planetoid.Tile + 1) / 1000:0.00} ms); digest {digest:x8}");

        // The ground's marks (wet ground and scree, PlanetoidMarks.cs): their cost a point and how much ground they touch.
        {
            var musMarks = double.MaxValue;
            int wetN = 0, screeN = 0;
            for (var pass = 0; pass < 3; pass++)
            {
                wetN = screeN = 0;
                var sw = Stopwatch.StartNew();
                for (var j = 0; j < hgt; j++)
                {
                    var lat = Math.Asin(1 - (j + 0.5) * 2.0 / hgt);
                    for (var i = 0; i < w; i++)
                    {
                        Dir(lat, (i + 0.5) * 2 * Math.PI / w - Math.PI, out var x, out var y, out var z);
                        p.GroundMarks(x, y, z, hs[j * w + i], out var wt, out var sc);
                        wetN += wt > 0.3f ? 1 : 0;
                        screeN += sc > 0.3f ? 1 : 0;
                    }
                }
                musMarks = Math.Min(musMarks, sw.Elapsed.TotalMilliseconds * 1000 / hs.Length);
            }
            Console.WriteLine($"marks: {musMarks:0.000} us a point; {100.0 * wetN / hs.Length:0.0}% wet ground, {100.0 * screeN / hs.Length:0.0}% scree (before slope)");
        }

        // Slopes and surface rules at the game's own cell size, at every 16th sampled point.
        var surf = p.Surface;
        int n = 0, rock = 0, dirt = 0, sand = 0, snow = 0, walk = 0;
        for (var j = 0; j < hgt; j += 4)
        for (var i = 0; i < w; i += 4)
        {
            var lat = Math.Asin(1 - (j + 0.5) * 2.0 / hgt);
            var slope = Slope(p, lat, (i + 0.5) * 2 * Math.PI / w - Math.PI, cell, out var h);
            n++;
            if (slope >= surf.RockSlope) rock++;
            else if (slope >= surf.DirtSlope) dirt++;
            else if (surf.SandBelow is { } sb && h <= sb) sand++;
            if (surf.SnowAbove is { } sa && h >= sa && slope < surf.RockSlope) snow++;
            if (slope < 40) walk++;
        }
        Console.WriteLine($"ground: {rock * 100.0 / n:0}% cliff, {dirt * 100.0 / n:0}% slope, {sand * 100.0 / n:0}% low ground, {snow * 100.0 / n:0}% above the snow line; {walk * 100.0 / n:0}% under 40 degrees");

        // Seas (WORLDS.md "Seas"): each one's level, and how much of the world is water or dry sea bed.
        if (p.HasSeasCached)
        {
            int water = 0, all = 0;
            for (var j = 0; j < hgt; j += 2)
            for (var i = 0; i < w; i += 2)
            {
                Dir(Math.Asin(1 - (j + 0.5) * 2.0 / hgt), (i + 0.5) * 2 * Math.PI / w - Math.PI, out var x, out var y, out var z);
                all++;
                if (p.IsWater(x, y, z, hs[j * w + i]))
                    water++;
            }
            Console.WriteLine($"seas: {string.Join("; ", p.SeaSummary())}; {water * 100.0 / all:0.0}% of the ground is water");
            foreach (var line in p.RiverSummary()) // (rivers: PlanetoidRivers.cs)
                Console.WriteLine(line);
            // White water (PlanetoidWhiteWater.cs: spray and sound): how many spots, and the tallest fall's foot in world
            // coordinates for a window run (--at a few tens of metres off it, --look-at it).
            var ww = p.WhiteWater;
            if (ww.Length > 0)
            {
                var tall = 0;
                for (var i = 1; i < ww.Length; i++)
                    if (ww[i].Drop > ww[tall].Drop)
                        tall = i;
                var t = ww[tall];
                var foot = p.Center + t.Rel;
                var eye = foot + t.Flow * 160 + t.Up * 60;
                Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"white water: {ww.Count(s => s.Falls)} falls and {ww.Count(s => !s.Falls)} rapids spots; tallest fall {t.Drop:0} m, foot at {foot.X:0.0},{foot.Y:0.0},{foot.Z:0.0}, a view from {eye.X:0.0},{eye.Y:0.0},{eye.Z:0.0}"));
            }
        }

        // Ore: what the world's ground holds (WORLDS.md "Ore"), and how much of the sampled ground lies over a deposit.
        if (m.Resources is { } ore)
        {
            var over = 0;
            for (var j = 0; j < hgt; j += 4)
            for (var i = 0; i < w; i += 4)
            {
                Dir(Math.Asin(1 - (j + 0.5) * 2.0 / hgt), (i + 0.5) * 2 * Math.PI / w - Math.PI, out var x, out var y, out var z);
                if (ore.KindAt(p.Center + new Vector3((float)x, (float)y, (float)z) * (float)p.Radius, false) != null)
                    over++;
            }
            Console.WriteLine($"ore: {ore.DepositCount} deposits ({ore.Summary()}); {over * 100.0 / n:0}% of the ground lies over one");
        }
        else
            Console.WriteLine("ore: none (the map has no \"sandbox\" section)");

        // Biomes (docs/planets/BIOMES.md): each one's share of the sampled ground, and what a drawing cell of each layer costs.
        if (p.Biomes is { } bio)
        {
            var share = new double[bio.List.Count + 1];
            Span<float> bw = stackalloc float[PlanetBiomes.MaxBiomes];
            for (var j = 0; j < hgt; j += 4)
            for (var i = 0; i < w; i += 4)
            {
                var lat = Math.Asin(1 - (j + 0.5) * 2.0 / hgt);
                var lon = (i + 0.5) * 2 * Math.PI / w - Math.PI;
                var slope = Slope(p, lat, lon, cell, out var h);
                Dir(lat, lon, out var x, out var y, out var z);
                var t = bio.Weights(x, y, z, p.Radius, (float)h, (float)slope, bw);
                share[0] += 1 - t;
                for (var b = 0; b < bio.List.Count; b++)
                    share[b + 1] += bw[b];
            }
            var line = new System.Text.StringBuilder($"biomes: bare {share[0] * 100 / n:0.#}%");
            for (var b = 0; b < bio.List.Count; b++)
                line.Append($", {bio.List[b].Name} {share[b + 1] * 100 / n:0.#}%");
            Console.WriteLine(line.ToString());
            var flora = p.Flora!;
            for (var layer = 0; layer < PlanetFlora.Layers; layer++)
            {
                if (!flora.Grows(layer))
                    continue;
                // The four cells round the first --at place, or round the +Y pole (where the starts land).
                var (pla, plo) = at.Count > 0 ? at[0] : (90.0, 0.0);
                Dir(pla * Math.PI / 180, plo * Math.PI / 180, out var cx, out var cy, out var cz);
                p.Locate(cx, cy, cz, out var cf, out var cfi, out var cfj);
                var sw = Stopwatch.StartNew();
                var counts = new int[FoliageMeshes.TypeCount];
                int mi = (int)Math.Round(cfi / flora.CellGrid[layer]), mj = (int)Math.Round(cfj / flora.CellGrid[layer]);
                var cells = 0;
                PlanetFlora.Plant? mono = null;
                for (var cj = mj - 1; cj <= mj; cj++)
                for (var ci = mi - 1; ci <= mi; ci++)
                {
                    var (a0, a1) = flora.PointsInCell(layer, ci);
                    var (b0, b1) = flora.PointsInCell(layer, cj);
                    for (var b = b0; b < b1; b++)
                    for (var a = a0; a < a1; a++)
                        if (flora.At(layer, cf, a, b, out var pt))
                        {
                            counts[(int)pt.Type]++;
                            if (layer == PlanetFlora.MonolithLayer && mono == null)
                                mono = pt;
                        }
                    cells++;
                }
                var ms = sw.Elapsed.TotalMilliseconds / cells;
                var what = string.Join(", ", Enumerable.Range(0, counts.Length).Where(k => counts[k] > 0).Select(k => $"{(FoliageType)k} {counts[k] / cells}"));
                Console.WriteLine($"plants, layer {layer} ({flora.CellGrid[layer] * cell:0} m cells, a point each {PlanetFlora.Spacing[layer]} m): {ms:0.0} ms a cell; a cell at {pla:0.##}, {plo:0.##} holds {(what.Length > 0 ? what : "nothing")}");
                if (mono is { } r)
                {
                    // Is it solid where it's drawn? A ray down onto it, and a small box at the side of its foot.
                    var top = r.Pos + r.Up * 200;
                    var t = flora.RayRocks(top, -r.Up, 400, out _);
                    var shapes = new List<ContactShape>();
                    var side = PlanetFlora.RockObb(r, PlanetFlora.MonolithBoxes(r.Type)[0]);
                    var probe = side.Center + side.AxisX * side.Half.X;
                    flora.GatherRocks(probe - Vector3.One, probe + Vector3.One, shapes);
                    Console.WriteLine($"  a {r.Type} at scale {r.Scale:0.00}: a ray down meets it {200 - t:0.0} m over its foot; a box at its foot's side meets {shapes.Count} of its blocks");
                }
            }
        }

        foreach (var cave in PlanetCaves.Of(p))
        {
            var plan = PlanetCaves.Dig(p, cave);
            var c = plan.Chamber - p.Center;
            var where = $"cave under {cave.Num("lat", 0)}, {cave.Num("lon", 0)}: chamber {c.Length() - p.Radius:0.0} m, tunnel {plan.Length:0} m, {plan.Ops.Count} scoops";
            if (plan.Mouth is { } mo)
            {
                var d = Vector3.Normalize(mo - p.Center);
                Console.WriteLine($"{where}; its mouth at {Math.Asin(d.Y) * 180 / Math.PI:0.000}, {Math.Atan2(d.X, d.Z) * 180 / Math.PI:0.000}, height {(mo - p.Center).Length() - p.Radius:0.0} m");
            }
            else
                Console.WriteLine($"{where}; SEALED (it never comes out within {PlanetCaves.MaxLength:0} m: dig to find it)");
        }
        foreach (var l in lines)
            Line(p, l);
        foreach (var (la, lon) in at)
        {
            double worst = 0, hMin = double.MaxValue, hMax = double.MinValue;
            for (var a = 0; a < 8; a++)
            for (var r = 0; r <= 2; r++)
            {
                // Points on rings 0, 20 and 40 m out: is there room to put something down here?
                var dl = r * 20 / p.Radius;
                var la2 = la * Math.PI / 180 + dl * Math.Cos(a * Math.PI / 4);
                var lo2 = lon * Math.PI / 180 + dl * Math.Sin(a * Math.PI / 4) / Math.Max(Math.Cos(la * Math.PI / 180), 0.05);
                worst = Math.Max(worst, Slope(p, Math.Clamp(la2, -Math.PI / 2, Math.PI / 2), lo2, cell, out var h));
                hMin = Math.Min(hMin, h);
                hMax = Math.Max(hMax, h);
            }
            double farMin = double.MaxValue, farMax = double.MinValue; // the country round it, 300 m out: does the place sit in it or stand off it?
            for (var a = 0; a < 16; a++)
            {
                var dl = 300 / p.Radius;
                Dir(Math.Clamp(la * Math.PI / 180 + dl * Math.Cos(a * Math.PI / 8), -Math.PI / 2, Math.PI / 2),
                    lon * Math.PI / 180 + dl * Math.Sin(a * Math.PI / 8) / Math.Max(Math.Cos(la * Math.PI / 180), 0.05), out var x, out var y, out var z);
                var h = p.HeightAt(x, y, z);
                farMin = Math.Min(farMin, h);
                farMax = Math.Max(farMax, h);
            }
            Console.WriteLine($"at {la:0.###}, {lon:0.###}: height {hMin:0.0} to {hMax:0.0} m within 40 m, steepest {worst:0.0} degrees; {farMin:0.0} to {farMax:0.0} m at 300 m");
            if (p.Biomes is { } bi)
            {
                Dir(la * Math.PI / 180, lon * Math.PI / 180, out var x, out var y, out var z);
                var hh = (float)p.HeightAt(x, y, z);
                var ww = new float[PlanetBiomes.MaxBiomes];
                bi.Weights(x, y, z, p.Radius, hh, (float)worst, ww, p, out var fh); // (a field's crop takes its share: PlanetFields.cs)
                if (fh.Share > 0)
                    Console.WriteLine($"  in a field ({fh.Share * 100:0}%): {fh.Along:0} m along it, {fh.Across:0} m across");
                var names = string.Join(", ", Enumerable.Range(0, bi.List.Count).Where(k => ww[k] > 0.01f).Select(k => $"{bi.List[k].Name} {ww[k] * 100:0}%"));
                Console.WriteLine($"  climate {bi.Temperature(x, y, z, p.Radius, hh):0.0} degrees, wetness {bi.Wetness(x, y, z, p.Radius, hh):0.00}; {(names.Length > 0 ? names : "no biome (bare)")}");
            }
        }

        // In a star system: where its sun stands over this ground (the point with the sun overhead), through one turn.
        if (Space.StarSystems.ForMap(m.Name, out var entry, out var body))
        {
            var sys = entry.System;
            var bubble = new Space.SpaceBubble(sys, body);
            var b = sys.Bodies[body];
            var turn = b.RotationPeriod > 0 ? b.RotationPeriod : 86400;
            var line = $"in {sys.Name}: a turn takes {turn / 3600:0.#} h; the sun is overhead at";
            for (var q = 0; q < 4; q++)
            {
                var d = bubble.SunDirection(Space.SpaceTime.FromSeconds(sys.Start.Seconds + turn * q / 4));
                line += $" {Math.Asin(Math.Clamp(d.Y, -1, 1)) * 180 / Math.PI:0}, {Math.Atan2(d.X, d.Z) * 180 / Math.PI:0}" + (q < 3 ? ";" : " (lat, lon at each quarter turn from the start)");
            }
            Console.WriteLine(line);
        }
        else
            Console.WriteLine("in no star system (no body in Systems/*.json names this map)");

        var wilds = m.Sandbox?.Wilds;
        if (p.Places.Count > 0)
            Places(m, p, cell, wilds);
        if (png != null)
        {
            var rgb = new byte[w * hgt * 3];
            var threat = wilds != null ? new byte[w * hgt * 3] : null;
            var shares = new float[PlanetBiomes.MaxBiomes];
            var sun = Vector3.Normalize(new Vector3(-0.6f, 0.7f, 0.2f)); // in the picture's own frame: lit from the upper left
            for (var j = 0; j < hgt; j++)
            for (var i = 0; i < w; i++)
            {
                var h = (float)hs[j * w + i];
                // The picture's slope from its neighbours (in metres: a column is cos(lat) narrower on the ground).
                var lat = Math.Asin(1 - (j + 0.5) * 2.0 / hgt);
                var dx = 2 * Math.PI / w * p.Radius * Math.Cos(lat) * 2;
                var dy = p.Radius * Math.PI / hgt * 2;
                var gx = (float)((hs[j * w + (i + 1) % w] - hs[j * w + (i + w - 1) % w]) / Math.Max(dx, 1));
                var gy = (float)((hs[Math.Max(j - 1, 0) * w + i] - hs[Math.Min(j + 1, hgt - 1) * w + i]) / dy);
                var nrm = Vector3.Normalize(new Vector3(-gx, 1, -gy));
                var slope = MathF.Acos(nrm.Y) * (180f / MathF.PI);
                var rule = slope >= surf.RockSlope ? TerrainMaterial.Rock
                    : slope >= surf.DirtSlope ? TerrainMaterial.Dirt
                    : surf.SandBelow is { } sb && h <= sb ? TerrainMaterial.Sand
                    : TerrainMaterial.Grass;
                var here = surf;
                Dir(lat, (i + 0.5) * 2 * Math.PI / w - Math.PI, out var bx, out var by, out var bz);
                if (p.Biomes is { } pb)
                    here = pb.SurfaceAt(surf, bx, by, bz, p.Radius, h, slope, p); // (the biomes' ground: PlanetBiomes.cs)
                p.GroundMarks(bx, by, bz, h, out var wet, out var scree); // (wet ground and scree: PlanetoidMarks.cs)
                var (col, _) = TerrainData.ColourOf(here, new Vector3(MathF.Sqrt(MathF.Max(0, 1 - nrm.Y * nrm.Y)), nrm.Y, 0), h, (byte)rule, i * 7f, j * 7f, wet, scree,
                    here.Strata != null ? TerrainData.StrataWarp(here, new Vector3((float)(bx * (p.Radius + h)), (float)(by * (p.Radius + h)), (float)(bz * (p.Radius + h)))) : 0);
                if (p.HasSeasCached)
                {
                    Dir(lat, (i + 0.5) * 2 * Math.PI / w - Math.PI, out var sx, out var sy, out var sz);
                    col = p.SeaTint(sx, sy, sz, h, col);
                }
                var light = 0.35f + 0.75f * MathF.Max(Vector3.Dot(nrm, sun), 0);
                var o = (j * w + i) * 3;
                rgb[o] = (byte)Math.Clamp(col.X * light * 255, 0, 255);
                rgb[o + 1] = (byte)Math.Clamp(col.Y * light * 255, 0, 255);
                rgb[o + 2] = (byte)Math.Clamp(col.Z * light * 255, 0, 255);
                if (threat != null)
                    Put(threat, o, Threat(wilds!, p, bx, by, bz, h, slope, shares, col) * light);
            }
            MapKit.PngWriter.Write(png, w, hgt, rgb);
            Console.WriteLine($"picture: {png} ({w} x {hgt}: longitude -180 to 180 across, north up, rows even in area)");
            if (threat != null)
            {
                var tp = Path.ChangeExtension(png, null) + "-threat.png";
                MapKit.PngWriter.Write(tp, w, hgt, threat);
                Console.WriteLine($"threat: {tp} (the wilds: grey quiet ground, yellow to red the zombies round a person standing there, up to {MaxCount(wilds!)})");
            }
            foreach (var z in zooms)
                Zoom(p, z, Path.ChangeExtension(png, null) + $"-zoom{z[0]:0.##}_{z[1]:0.##}.png", wilds);
        }
        return 0;
    }

    /// <summary>
    /// <c>--zoom LAT,LON,KM</c> (with --png): a 600 x 600 picture of the ground KM km square round a place, north up, coloured
    /// as the drawing colours it (biomes, marks, seas and rivers) and lit from the upper left: rivers, banks and falls.
    /// </summary>
    private static void Zoom(Planetoid p, double[] z, string png, SandboxWilds? wilds)
    {
        var threat = wilds != null ? new byte[600 * 600 * 3] : null;
        var shares = new float[PlanetBiomes.MaxBiomes];
        const int Px = 600;
        double lat0 = z[0] * Math.PI / 180, lon0 = z[1] * Math.PI / 180, size = z[2] * 1000, cellM = size / Px;
        Dir(lat0, lon0, out var cx, out var cy, out var cz);
        double ex = cz, ez = -cx;
        var el = Math.Sqrt(ex * ex + ez * ez);
        if (el < 1e-9) { ex = 1; ez = 0; el = 1; }
        ex /= el; ez /= el;
        double nx = cy * ez, ny = cz * ex - cx * ez, nz = -cy * ex;
        var dirs = new double[(Px + 2) * (Px + 2) * 3];
        var hs = new double[(Px + 2) * (Px + 2)];
        for (var j = 0; j < Px + 2; j++)
        for (var i = 0; i < Px + 2; i++)
        {
            double east = (i - 1 - Px / 2.0) * cellM, north = (Px / 2.0 - (j - 1)) * cellM;
            double qx = cx + (ex * east + nx * north) / p.Radius, qy = cy + ny * north / p.Radius, qz = cz + (ez * east + nz * north) / p.Radius;
            var l = Math.Sqrt(qx * qx + qy * qy + qz * qz);
            var k = j * (Px + 2) + i;
            dirs[k * 3] = qx / l; dirs[k * 3 + 1] = qy / l; dirs[k * 3 + 2] = qz / l;
            hs[k] = p.HeightAt(qx / l, qy / l, qz / l);
        }
        var surf = p.Surface;
        var sun = Vector3.Normalize(new Vector3(-0.6f, 0.7f, 0.2f));
        var rgb = new byte[Px * Px * 3];
        for (var j = 0; j < Px; j++)
        for (var i = 0; i < Px; i++)
        {
            var k = (j + 1) * (Px + 2) + i + 1;
            var h = hs[k];
            var gx = (float)((hs[k + 1] - hs[k - 1]) / (2 * cellM));
            var gy = (float)((hs[k - Px - 2] - hs[k + Px + 2]) / (2 * cellM));
            var nrm = Vector3.Normalize(new Vector3(-gx, 1, -gy));
            var slope = MathF.Acos(nrm.Y) * (180f / MathF.PI);
            var rule = slope >= surf.RockSlope ? TerrainMaterial.Rock : slope >= surf.DirtSlope ? TerrainMaterial.Dirt
                : surf.SandBelow is { } sb && h <= sb ? TerrainMaterial.Sand : TerrainMaterial.Grass;
            double bx = dirs[k * 3], by = dirs[k * 3 + 1], bz = dirs[k * 3 + 2];
            var here = p.Biomes is { } pb ? pb.SurfaceAt(surf, bx, by, bz, p.Radius, (float)h, slope) : surf;
            p.GroundMarks(bx, by, bz, h, out var wet, out var scree);
            var (col, _) = TerrainData.ColourOf(here, new Vector3(MathF.Sqrt(MathF.Max(0, 1 - nrm.Y * nrm.Y)), nrm.Y, 0), (float)h, (byte)rule, i * 7f, j * 7f, wet, scree,
                here.Strata != null ? TerrainData.StrataWarp(here, new Vector3((float)(bx * (p.Radius + h)), (float)(by * (p.Radius + h)), (float)(bz * (p.Radius + h)))) : 0);
            var water = -1f;
            if (p.HasSeasCached)
                col = p.SeaTint(bx, by, bz, h, col, out water);
            var light = 0.35f + 0.75f * MathF.Max(Vector3.Dot(nrm, sun), 0);
            if (water >= 0 && slope > 8) // (fast water: foam, as the shader whitens rapids and falls)
                col = Vector3.Lerp(col, new Vector3(0.85f), Math.Clamp((slope - 8) / 25f, 0, 0.85f));
            var o = (j * Px + i) * 3;
            rgb[o] = (byte)Math.Clamp(col.X * light * 255, 0, 255);
            rgb[o + 1] = (byte)Math.Clamp(col.Y * light * 255, 0, 255);
            rgb[o + 2] = (byte)Math.Clamp(col.Z * light * 255, 0, 255);
            if (threat != null)
                Put(threat, o, Threat(wilds!, p, bx, by, bz, h, slope, shares, col) * light);
        }
        MapKit.PngWriter.Write(png, Px, Px, rgb);
        Console.WriteLine($"zoom: {png} ({z[2]} km square round {z[0]}, {z[1]}, north up)");
        if (threat != null)
        {
            var tp = Path.ChangeExtension(png, null) + "-threat.png";
            MapKit.PngWriter.Write(tp, Px, Px, threat);
            Console.WriteLine($"threat: {tp}");
        }
    }

    /// <summary>The most zombies any row (or the default) puts round a person: the threat picture's red.</summary>
    private static int MaxCount(SandboxWilds w) => Math.Max(w.Default.Zombies, w.Biomes.Count == 0 ? 0 : w.Biomes.Max(b => b.Zombies));

    /// <summary>
    /// A threat picture's colour at a place (the wilds' rules, WildsGround.cs): quiet ground grey (water a blue grey), else
    /// yellow to red by the count round a person standing there, over the ground's own colour.
    /// </summary>
    private static Vector3 Threat(SandboxWilds w, Planetoid p, double x, double y, double z, double h, float slope, float[] shares, Vector3 ground)
    {
        var q = WildsGround.Quiet(w, p, x, y, z, h, slope);
        var grey = ground.X * 0.2f + ground.Y * 0.6f + ground.Z * 0.2f;
        if (q == WildQuiet.Water)
            return Vector3.Lerp(new Vector3(grey), new Vector3(0.45f, 0.55f, 0.65f), 0.6f);
        if (q != WildQuiet.None)
            return Vector3.Lerp(new Vector3(grey), new Vector3(0.75f), 0.55f);
        var sum = WildsGround.Shares(p, x, y, z, h, slope, shares);
        var n = w.Biomes.Count > 0 ? WildsGround.Count(w, shares, sum) : w.Zombies;
        if (n < 0.5f)
            return Vector3.Lerp(new Vector3(grey), new Vector3(0.75f), 0.55f);
        var t = Math.Clamp(n / Math.Max(MaxCount(w), 1), 0f, 1f);
        var c = Vector3.Lerp(new Vector3(1f, 0.9f, 0.3f), new Vector3(0.8f, 0.08f, 0.08f), t);
        return Vector3.Lerp(new Vector3(grey), c, 0.75f);
    }

    private static void Put(byte[] rgb, int o, Vector3 c)
    {
        rgb[o] = (byte)Math.Clamp(c.X * 255, 0, 255);
        rgb[o + 1] = (byte)Math.Clamp(c.Y * 255, 0, 255);
        rgb[o + 2] = (byte)Math.Clamp(c.Z * 255, 0, 255);
    }

    /// <summary>
    /// <c>--line LAT,LON,LAT,LON[,N]</c>: the ground's height at N points (60 if not said) along the great circle between two
    /// places, as metres along and the height: a crevasse's walls, a ridge's pass, a cut through a site.
    /// </summary>
    private static void Line(Planetoid p, double[] l)
    {
        var n = l.Length > 4 ? Math.Clamp((int)l[4], 2, 2000) : 60;
        Dir(l[0] * Math.PI / 180, l[1] * Math.PI / 180, out var ax, out var ay, out var az);
        Dir(l[2] * Math.PI / 180, l[3] * Math.PI / 180, out var bx, out var by, out var bz);
        var ang = Math.Acos(Math.Clamp(ax * bx + ay * by + az * bz, -1, 1));
        var sb = new System.Text.StringBuilder($"line {l[0]}, {l[1]} to {l[2]}, {l[3]} ({ang * p.Radius:0} m):");
        for (var k = 0; k < n; k++)
        {
            var t = k / (double)(n - 1);
            double wa = ang < 1e-9 ? 1 - t : Math.Sin((1 - t) * ang) / Math.Sin(ang), wb = ang < 1e-9 ? t : Math.Sin(t * ang) / Math.Sin(ang);
            sb.Append($" {t * ang * p.Radius:0}:{p.HeightAt(ax * wa + bx * wb, ay * wa + by * wb, az * wa + bz * wb):0.0}");
        }
        Console.WriteLine(sb.ToString());
    }

    /// <summary>
    /// The map's named places (PlanetPlaces.cs; survival start brief D): each spot's ground (room to build, its biome, the ore
    /// under it, the nearest nest) and each line's length and steepest grade a vehicle meets along it; then how long the
    /// sun's light takes to fail at the first spot (a dusk: SkySettings.Light's band, times the sky's twilight).
    /// </summary>
    private static void Places(Map m, Planetoid p, double cell, SandboxWilds? wilds)
    {
        var nests = wilds?.Nests != null ? WildNestSites.Lay(wilds, p) : null;
        var ww = new float[PlanetBiomes.MaxBiomes];
        foreach (var (name, ll) in p.Places)
        {
            if (ll.Length == 2)
            {
                double la = ll[0], lo = ll[1];
                double worst = 0, hMin = double.MaxValue, hMax = double.MinValue;
                for (var a = 0; a < 8; a++)
                for (var r = 0; r <= 2; r++)
                {
                    var dl = r * 20 / p.Radius;
                    var la2 = la * Math.PI / 180 + dl * Math.Cos(a * Math.PI / 4);
                    var lo2 = lo * Math.PI / 180 + dl * Math.Sin(a * Math.PI / 4) / Math.Max(Math.Cos(la * Math.PI / 180), 0.05);
                    worst = Math.Max(worst, Slope(p, Math.Clamp(la2, -Math.PI / 2, Math.PI / 2), lo2, cell, out var h));
                    hMin = Math.Min(hMin, h);
                    hMax = Math.Max(hMax, h);
                }
                var d = Planetoid.DirOfLatLon(la, lo);
                var hh = (float)p.HeightAt(d.X, d.Y, d.Z);
                var biome = "";
                if (p.Biomes is { } bi)
                {
                    bi.Weights(d.X, d.Y, d.Z, p.Radius, hh, (float)worst, ww, p, out _);
                    var k = 0;
                    for (var i = 1; i < bi.List.Count; i++)
                        if (ww[i] > ww[k])
                            k = i;
                    biome = bi.List[k].Name;
                }
                var ore = m.Resources?.KindAt(p.Center + d * (float)(p.Radius + hh), false)?.Name ?? "none";
                var nest = "";
                if (nests is { Count: > 0 })
                {
                    var best = nests.MaxBy(s => Vector3.Dot(s.Dir, d));
                    var km = Math.Acos(Math.Clamp(Vector3.Dot(best.Dir, d), -1f, 1f)) * p.Radius;
                    nest = $"; nearest nest {km:0} m ({(best.Id >= WildNestSites.PlacedIds ? "placed" : "scattered")} {wilds!.Nests!.Kinds[best.Kind].Key})";
                }
                Console.WriteLine($"place {name} at {la:0.#####}, {lo:0.#####}: height {hMin:0.0} to {hMax:0.0} m within 40 m, steepest {worst:0.0} degrees; {biome}; ore under it: {ore}{nest}");
                continue;
            }
            // A line: its length and the steepest grade over 5 m along it, and the biggest step between 1 m samples.
            double len = 0, steep = 0, step = 0;
            for (var i = 2; i < ll.Length; i += 2)
            {
                var a = Planetoid.DirOfLatLon(ll[i - 2], ll[i - 1]);
                var b = Planetoid.DirOfLatLon(ll[i], ll[i + 1]);
                var leg = Math.Acos(Math.Clamp(Vector3.Dot(a, b), -1f, 1f)) * p.Radius;
                var n = Math.Max((int)(leg / 1), 1);
                double prev = p.HeightAt(a.X, a.Y, a.Z), back5 = prev;
                for (var j = 1; j <= n; j++)
                {
                    var q = Vector3.Normalize(Vector3.Lerp(a, b, j / (float)n));
                    var h = p.HeightAt(q.X, q.Y, q.Z);
                    step = Math.Max(step, Math.Abs(h - prev));
                    if (j % 5 == 0)
                    {
                        steep = Math.Max(steep, Math.Atan(Math.Abs(h - back5) / (5 * leg / n)) * 180 / Math.PI);
                        back5 = h;
                    }
                    prev = h;
                }
                len += leg;
            }
            Console.WriteLine($"place {name}: a line of {ll.Length / 2} points, {len:0} m; steepest {steep:0.0} degrees over 5 m, biggest step {step:0.00} m a metre");
        }
        if (nests != null)
        {
            var placed = nests.Count(s => s.Id >= WildNestSites.PlacedIds);
            Console.WriteLine($"places: {placed} placed nest(s) among {nests.Count}");
        }
        if (Space.StarSystems.ForMap(m.Name, out var entry, out var body))
        {
            var sys = entry.System;
            var bubble = new Space.SpaceBubble(sys, body);
            var turn = sys.Bodies[body].RotationPeriod > 0 ? sys.Bodies[body].RotationPeriod : 86400;
            var first = p.Places.First();
            var up = Planetoid.DirOfLatLon(first.Value[0], first.Value[1]);
            // The sun's height over the place's level through a turn, a second at a time: the minutes over which its light fails
            // (SkySettings.Light: from sin 0.10 to -0.04 times the sky's twilight).
            var tw = m.Skybox?.Twilight ?? 1f;
            double hiDeg = Math.Asin(0.10 * tw) * 180 / Math.PI, loDeg = Math.Asin(-0.04 * tw) * 180 / Math.PI;
            double Elev(double t)
            {
                var sd = bubble.SunDirection(Space.SpaceTime.FromSeconds(sys.Start.Seconds + t));
                return Math.Asin(Math.Clamp(Vector3.Dot(Vector3.Normalize(sd), up), -1, 1)) * 180 / Math.PI;
            }
            double? down6 = null, up6 = null;
            var day = 0.0;
            var was = Elev(0);
            for (var t = 1.0; t <= turn * 2; t += 1)
            {
                var e = Elev(t);
                if (e > 0)
                    day += t <= turn ? 1 : 0;
                if (was >= hiDeg && e < hiDeg && up6 == null)
                    up6 = t;
                if (up6 != null && was >= loDeg && e < loDeg && down6 == null)
                    down6 = t;
                was = e;
            }
            Console.WriteLine(up6 != null && down6 != null
                ? $"places: at {first.Key} a turn is {turn / 60:0} min, the sun up {day / 60:0} min of it; its light fails from {hiDeg:0} degrees up to {-loDeg:0} under over {(down6.Value - up6.Value) / 60:0.0} min"
                : $"places: at {first.Key} the sun never crosses {hiDeg:0} degrees up and {-loDeg:0} under in a turn");
        }
    }

    private static void Dir(double lat, double lon, out double x, out double y, out double z)
    {
        x = Math.Cos(lat) * Math.Sin(lon);
        y = Math.Sin(lat);
        z = Math.Cos(lat) * Math.Cos(lon);
    }

    /// <summary>The ground's slope (degrees) at a point, measured over one cell north-south and east-west.</summary>
    private static double Slope(Planetoid p, double lat, double lon, double cell, out double h)
    {
        var d = cell / p.Radius;
        Dir(lat, lon, out var x, out var y, out var z);
        h = p.HeightAt(x, y, z);
        Dir(Math.Min(lat + d, Math.PI / 2), lon, out x, out y, out z);
        var hn = p.HeightAt(x, y, z);
        Dir(lat, lon + d / Math.Max(Math.Cos(lat), 0.05), out x, out y, out z);
        var he = p.HeightAt(x, y, z);
        var g = Math.Sqrt((hn - h) * (hn - h) + (he - h) * (he - h)) / cell;
        return Math.Atan(g) * 180 / Math.PI;
    }
}
