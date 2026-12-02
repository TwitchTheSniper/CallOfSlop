using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// "--flood-check [--map Tangle] [--at LAT,LON]": water in dug ground, headless (PlanetEditsWater.cs, docs/sandbox/TERRAIN-DIGGING.md
/// "Water in dug ground"). Out east from a lake's middle (Tangle's crater lake at 40, 60 by default) to its shore: a trench
/// dug from the water 30 m inland below the lake's level, a pit beside it that nothing joins, then a dam filled across the
/// trench. Prints the water's depth along each (the zombies' <see cref="Planetoid.WaterDepth(Vector3)"/> and the fields'
/// overload), the flood's columns and the slowest <see cref="PlanetEdits.FloodStep"/>. To callofslop.log's folder as floodcheck.log.
/// </summary>
public static class FloodCheck
{
    private static StreamWriter? _log;

    private static void Line(string s)
    {
        Console.WriteLine(s);
        _log?.WriteLine(s);
    }

    public static int Run(string[] args)
    {
        string? After(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var mapName = After("--map") ?? "Tangle";
        float lat = 40, lon = 60;
        if (After("--at") is { } at && at.Split(',') is [var a, var b])
        {
            lat = float.Parse(a, System.Globalization.CultureInfo.InvariantCulture);
            lon = float.Parse(b, System.Globalization.CultureInfo.InvariantCulture);
        }
        Brutal.GlfwApi.Glfw.Init(); // (the clock only)
        BlueprintStore.ReadOnly = true;
        NavBake.Enabled = false;
        MapBake.Enabled = false;
        MapBake.CacheWrites = false;
        var problems = 0;
        using (_log = new StreamWriter(AppFolders.LogPath("floodcheck.log"), false))
        {
            Line($"Call of Slop flood check {DateTime.Now}: {mapName} at {lat}, {lon}");
            if (Maps.Find(mapName) is not { Planetoid: { } pl } map)
            {
                Line($"no planetoid map {mapName}");
                return 1;
            }
            map.RestoreProps();
            World.SetMap(map);
            if (Shore(pl, lat, lon, out var east, out var north) is not { } sh)
            {
                Line("no shore found east of there");
                return 1;
            }
            var mid = DirOf(lat, lon);
            var lakeDir = Vector3.Normalize(sh - pl.Center - east * 3f);
            var level = pl.SeaLevelAt(lakeDir.X, lakeDir.Y, lakeDir.Z, Alt(pl, GroundAt(pl, lakeDir)));
            Line($"shore {Vector3.Distance(sh, pl.Center + mid * (float)pl.Radius):F0} m from the middle, at {sh.X:F1},{sh.Y:F1},{sh.Z:F1}; the water's level {level:F2} m");
            if (double.IsNaN(level))
                return 1;
            var e = pl.Edits;
            var lv = (float)level;
            // The trench: 6 m into the water to 30 m inland, open from the ground down to 2.5 m under the level.
            var hash0 = HordeCrowd.FloodHash(pl, sh);
            Trench(pl, e.Apply, sh, east, -6f, 30f, lv - 2.5f);
            // A pit beside it, 20 m north, that nothing joins: as deep.
            Trench(pl, e.Apply, sh + north * 20f, east, 8f, 18f, lv - 2.5f);
            var slowest = Settle(e);
            Line($"dug: {e.TouchedCells} cells, {e.Log.Count} ops; flooded {e.Flooded.Count} columns; slowest flood step {slowest:F3} ms");
            problems += Along(pl, "trench", sh, east, -4f, 28f, wantWet: true);
            problems += Along(pl, "pit (not joined)", sh + north * 20f, east, 10f, 16f, wantWet: false);
            problems += Crowd(pl, "crowd walls, trench", sh, east, 0f, 28f, wantDeep: true);
            problems += Crowd(pl, "crowd walls, pit", sh + north * 20f, east, 10f, 16f, wantDeep: false);
            var hash1 = HordeCrowd.FloodHash(pl, sh);
            problems += Along(pl, "lake past the trench (untouched)", sh + north * -12f, east, -14f, -8f, wantWet: true);
            problems += Along(pl, "land past the trench (untouched)", sh + north * -12f, east, 12f, 20f, wantWet: false);
            // A dam across the trench 12 m inland, up over the level: the trench inland of it is dry.
            for (var s = -3f; s <= 3f; s += 1f)
            for (var h = lv - 3f; h <= lv + 1.5f; h += 1f)
                e.Apply(new DigOp(DigKind.FillDirt, At(pl, sh + east * 12f + north * s, h), 1.6f).Quantised);
            slowest = Settle(e);
            Line($"dammed: flooded {e.Flooded.Count} columns; slowest flood step {slowest:F3} ms (the first pass's includes the JIT)");
            problems += Along(pl, "trench, the lake's side of the dam", sh, east, -4f, 8f, wantWet: true);
            problems += Along(pl, "trench past the dam", sh, east, 16f, 28f, wantWet: false);
            problems += Crowd(pl, "crowd walls, trench past the dam", sh, east, 16f, 28f, wantDeep: false);
            var hash2 = HordeCrowd.FloodHash(pl, sh);
            var far = HordeCrowd.FloodHash(pl, pl.Center + Vector3.Normalize(sh - pl.Center + north * 3000f) * (float)pl.Radius);
            Line($"the crowd window's flood hash: {hash0:X} before, {hash1:X} dug, {hash2:X} dammed; 3 km away {far:X} (a window there isn't laid again)");
            if (hash0 != 0 || hash1 == 0 || hash1 == hash2 || far != 0)
            {
                Line("  <- wrong: a window must be laid again when the flood under it changes, and only then");
                problems++;
            }
            // The fields' overload, as CurvedFlow asks it: a height on the trench's floor against one on the dam.
            var floor = GroundAt(pl, sh - pl.Center + east * 4f);
            var fd = Vector3.Normalize(floor - pl.Center);
            Line($"fields: trench floor {pl.WaterDepth(fd.X, fd.Y, fd.Z, Alt(pl, floor)):F2} m (point {pl.WaterDepth(floor):F2} m)");
            // A big blast's crater on the shore 60 m south (as a massive blast digs it, in bands): the flood's cost spread over ticks.
            var bang = sh - north * 60f;
            var crater = new DigOp(DigKind.Crater, At(pl, bang, Alt(pl, GroundAt(pl, bang)) + 2f), 40f).Quantised;
            for (var k = 0; k < 16; k++)
                e.Apply(crater with { Slice = (byte)k, Slices = 16 });
            var steps = 0;
            var gcs = GC.CollectionCount(0);
            slowest = 0;
            while (!e.FloodSettled && steps < 10_000)
            {
                var t = Stopwatch.GetTimestamp();
                e.FloodStep();
                slowest = Math.Max(slowest, Stopwatch.GetElapsedTime(t).TotalMilliseconds);
                steps++;
            }
            Line($"a 40 m crater on the shore: {e.TouchedCells} cells; flooded {e.Flooded.Count} columns after {steps} steps; slowest {slowest:F3} ms; {GC.CollectionCount(0) - gcs} collections meanwhile");
            problems += Along(pl, "the crater, out from the lake", bang, east, -10f, 30f, wantWet: true);
            HordeCrowd.FloodHash(pl, bang);
            var th = Stopwatch.GetTimestamp();
            var ch = HordeCrowd.FloodHash(pl, bang);
            Line($"the crowd window's flood hash over the crater: {ch:X} in {Stopwatch.GetElapsedTime(th).TotalMilliseconds:F2} ms ({e.Flooded.Count} flooded columns walked)");
            Line(problems == 0 ? "DONE" : $"DONE, {problems} problem(s)");
        }
        return problems;
    }

    /// <summary>The first dry ground out east from a lake's or a sea's middle at (lat, lon), with east and north there.</summary>
    internal static Vector3? Shore(Planetoid pl, float lat, float lon, out Vector3 east, out Vector3 north)
    {
        var mid = DirOf(lat, lon);
        GravityFrames.Frame(pl.Center + mid * (float)pl.Radius, out east, out _, out north);
        var wet = false;
        for (var d = 0f; d < 3000f; d += 1f)
        {
            var g = GroundAt(pl, mid * (float)pl.Radius + east * d);
            if (pl.WaterDepth(g) >= 0)
                wet = true;
            else if (wet)
                return g;
        }
        return null;
    }

    /// <summary>
    /// The window tool's "flood LAT,LON" (host, a server shortcut through <paramref name="dig"/>, so every peer gets the ops):
    /// the check's trench, the pit beside it and the 40 m shore crater. The shore point, or null with no shore there.
    /// </summary>
    internal static Vector3? DigScene(Planetoid pl, float lat, float lon, Func<DigOp, int> dig)
    {
        if (Shore(pl, lat, lon, out var east, out var north) is not { } sh)
            return null;
        var lakeDir = Vector3.Normalize(sh - pl.Center - east * 3f);
        var level = pl.SeaLevelAt(lakeDir.X, lakeDir.Y, lakeDir.Z, Alt(pl, GroundAt(pl, lakeDir)));
        if (double.IsNaN(level))
            return null;
        Trench(pl, dig, sh, east, -6f, 30f, (float)level - 2.5f);
        Trench(pl, dig, sh + north * 20f, east, 8f, 18f, (float)level - 2.5f);
        var bang = sh - north * 60f;
        var crater = new DigOp(DigKind.Crater, At(pl, bang, Alt(pl, GroundAt(pl, bang)) + 2f), 40f).Quantised;
        for (var k = 0; k < 16; k++)
            dig(crater with { Slice = (byte)k, Slices = 16 });
        return sh;
    }

    /// <summary>Open ground along east from <paramref name="from"/> to <paramref name="to"/> m past the shore, 3 m wide, from its top down to <paramref name="floor"/>.</summary>
    private static void Trench(Planetoid pl, Func<DigOp, int> dig, Vector3 shore, Vector3 east, float from, float to, float floor)
    {
        for (var d = from; d <= to; d += 1f)
        {
            var top = Alt(pl, GroundAt(pl, shore - pl.Center + east * d));
            for (var h = MathF.Max(top, floor + 1.5f) + 1f; h >= floor + 1.5f; h -= 1f)
                dig(new DigOp(DigKind.Scoop, At(pl, shore + east * d, h), 1.5f).Quantised);
        }
    }

    private static double Settle(PlanetEdits e)
    {
        var slowest = 0.0;
        for (var k = 0; k < 10_000 && !e.FloodSettled; k++)
        {
            var t = Stopwatch.GetTimestamp();
            e.FloodStep();
            slowest = Math.Max(slowest, Stopwatch.GetElapsedTime(t).TotalMilliseconds);
        }
        return slowest;
    }

    private static int Along(Planetoid pl, string what, Vector3 shore, Vector3 east, float from, float to, bool wantWet)
    {
        var row = new System.Text.StringBuilder();
        var wrong = 0;
        for (var d = from; d <= to; d += 2f)
        {
            var w = pl.WaterDepth(GroundAt(pl, shore - pl.Center + east * d));
            row.Append(w < 0 ? " dry" : $" {w:F1}");
            if (w >= 0 != wantWet)
                wrong++;
        }
        Line($"{what}:{row}{(wrong > 0 ? $"  <- {wrong} wrong (want {(wantWet ? "water" : "dry")})" : "")}");
        return wrong > 0 ? 1 : 0;
    }

    private static int Crowd(Planetoid pl, string what, Vector3 shore, Vector3 east, float from, float to, bool wantDeep)
    {
        var row = new System.Text.StringBuilder();
        var wrong = 0;
        for (var d = from; d <= to; d += 2f)
        {
            var g = GroundAt(pl, shore - pl.Center + east * d);
            var rel = g - pl.Center;
            var deep = pl.CrowdDeepWater(Vector3.Normalize(rel), rel.Length() - (float)pl.Radius, CrowdWindowGround.WadeDepth);
            row.Append(deep ? " deep" : " -");
            if (deep != wantDeep)
                wrong++;
        }
        Line($"{what}:{row}{(wrong > 0 ? $"  <- {wrong} wrong (want {(wantDeep ? "deep" : "walkable")})" : "")}");
        return wrong > 0 ? 1 : 0;
    }

    private static Vector3 DirOf(float lat, float lon)
    {
        float la = lat * MathF.PI / 180, lo = lon * MathF.PI / 180;
        return new Vector3(MathF.Cos(la) * MathF.Sin(lo), MathF.Sin(la), MathF.Cos(la) * MathF.Cos(lo));
    }

    private static Vector3 GroundAt(Planetoid pl, Vector3 dir) => pl.GroundUnder(pl.Center + Vector3.Normalize(dir) * (float)(pl.Radius + pl.MaxHeight + 50));

    private static float Alt(Planetoid pl, Vector3 p) => (p - pl.Center).Length() - (float)pl.Radius;

    private static Vector3 At(Planetoid pl, Vector3 p, float alt) => pl.Center + Vector3.Normalize(p - pl.Center) * (float)(pl.Radius + alt);
}
