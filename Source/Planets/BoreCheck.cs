using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// "--bore-check [--map Tangle] [--at LAT,LON] [--flat NAME]": bores (<see cref="DigKind.Bore"/>, docs/sandbox/TERRAIN-DIGGING.md "Bores"),
/// headless. First every planetoid of every system: its bedrock against the deepest ore body's foot (a levite pipe reaches 100 to 190 m under
/// its ground). Then on the planetoid: a 6 m shaft 100 m down (four bores end to end), a 1 in 7 decline held and one beside it not held
/// (the held one's roof stands over its first metres, the other falls in), a level tunnel across a cube face's seam, each op timed; the
/// ground given back as pit blocks after a clear must be the same ground, and a bore must go over the wire and come back as it went. Then
/// a shaft and a tunnel on a flat map (default the Proving Ground). Nothing is saved; dug ground is cleared after. Prints to the console and
/// borecheck.log next to callofslop.log; the exit code is the failures.
/// </summary>
public static class BoreCheck
{
    private static StreamWriter? _log;
    private static int _fails;

    private static void Line(string s)
    {
        Console.WriteLine(s);
        _log?.WriteLine(s);
    }

    private static void Check(bool ok, string what)
    {
        Line((ok ? "  ok   " : "  FAIL ") + what);
        if (!ok)
            _fails++;
    }

    public static int Run(string[] args)
    {
        string? After(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var mapName = After("--map") ?? "Tangle";
        var flatName = After("--flat") ?? "Proving Ground";
        float lat = 12, lon = 25;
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
        _fails = 0;
        using (_log = new StreamWriter(AppFolders.LogPath("borecheck.log"), false))
        {
            Line($"Call of Slop bore check {DateTime.Now}: {mapName} at {lat}, {lon}; flat {flatName}");
            Bedrocks();
            if (Maps.Find(mapName) is { Planetoid: { } pl } map)
                Planet(map, pl, lat, lon);
            else
                Check(false, $"no planetoid map {mapName}");
            if (Maps.Find(flatName) is { Terrain: { } t } flat)
                Flat(flat, t);
            else
                Check(false, $"no flat map with terrain {flatName}");
            Line(_fails == 0 ? "DONE: all passed" : $"DONE: {_fails} FAILED");
        }
        _log = null;
        return _fails;
    }

    /// <summary>Every planetoid of every system: its bedrock (the lowest a dig reaches) against each ore body's foot under its own ground.</summary>
    private static void Bedrocks()
    {
        Line("== bedrock against the deepest ore ==");
        foreach (var map in Maps.All)
        {
            if (map.Planetoid is not { } pl)
                continue;
            map.RestoreProps();
            World.SetMap(map);
            var e = pl.Edits;
            var line = $"{map.Name}: radius {pl.Radius:0} m, ground {pl.MinHeight:0} to {pl.MaxHeight:0} m, bedrock at {e.Bedrock:0} m{(pl.Hollow ? " (hollow: the cavity's roof)" : "")}";
            if (map.Resources is not { } field)
            {
                Line(line + "; no ore field");
                continue;
            }
            int pipes = 0, out_ = 0;
            float worst = float.MaxValue;
            string worstName = "";
            for (var i = 0; i < field.DepositCount; i++)
            {
                var kind = field.KindOf(i);
                if (kind.Surface)
                    continue;
                var top = field.MiddleOf(i);
                var foot = (top - pl.Center).Length() - (float)pl.Radius - field.DeepestOf(i);
                var spare = foot - e.Bedrock;
                if (kind.Body?.Family == OreFamily.Pipe)
                    pipes++;
                if (spare < 0)
                    out_++;
                if (spare < worst)
                    (worst, worstName) = (spare, $"{kind.Name} {field.DeepestOf(i):0} m down from {(top - pl.Center).Length() - (float)pl.Radius:0} m");
            }
            Line($"{line}; {field.DepositCount} deposits ({pipes} pipes), {out_} reach under bedrock; least room under a foot {worst:0} m ({worstName})");
            Check(out_ == 0, $"{map.Name}: every ore body's foot is over bedrock");
        }
    }

    // ---- The planetoid ------------------------------------------------------------------------------------------------

    private static void Planet(Map map, Planetoid pl, float lat, float lon)
    {
        Line($"== {map.Name}: planetoid ==");
        map.RestoreProps();
        World.SetMap(map);
        var e = pl.Edits;
        var c = pl.Center;
        Vector3 Up(Vector3 p) => Vector3.Normalize(p - c);
        float Alt(Vector3 p) => (p - c).Length() - (float)pl.Radius;
        Vector3 Ground(Vector3 dir) => pl.GroundUnder(c + Vector3.Normalize(dir) * (float)(pl.Radius + pl.MaxHeight + 50));
        bool Spans(Vector3 p, out ReadOnlySpan<float> s)
        {
            var d = Up(p);
            return e.TryColumn(d.X, d.Y, d.Z, out s);
        }
        var worst = 0.0;
        int Apply(DigOp op)
        {
            var clock = Stopwatch.StartNew();
            var n = e.Apply(op.Quantised);
            worst = Math.Max(worst, clock.Elapsed.TotalMilliseconds);
            return n;
        }
        var dir = DirOf(lat, lon);
        var top = Ground(dir);
        var up = Up(top);
        var east = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, up));
        var north = Vector3.Cross(up, east);

        // A 6 m shaft 100 m down: four bores end to end, flat at its foot.
        var surface = Alt(top);
        var depth = 100f;
        for (var k = 0f; k < depth; k += GroundBore.MaxLength)
        {
            var n = Apply(new DigOp(DigKind.BoreFlat, top + up * (2 - k), 3f, To: top - up * MathF.Min(k + GroundBore.MaxLength - 2, depth)));
            Line($"  shaft bore from {k:0} m: {n} columns");
        }
        var foot = MathF.Max(surface - depth - GroundBore.FloorDrop * 3f, e.Bedrock);
        var ray = pl.Raycast(top + up * 1f, -up, 200f, out _);
        Check(MathF.Abs(ray - 1f - (surface - foot)) < 0.6f, $"shaft: a ray down its middle meets its foot {ray - 1:0.0} m down (cut {surface - foot:0.0} m, ground at {surface:0.0} m)");
        var side = top + east * 2f;
        Check(Spans(side, out var ss) && TopUnder(ss, surface + 5) is var st && MathF.Abs(st - foot) < 0.6f, $"shaft: 2 m off its middle the floor is level at {TopUnder(ss, surface + 5):0.0} m (foot {foot:0.0} m)");
        Check(Spans(top + east * 4f, out var so) && TopUnder(so, surface + 5) > surface - 3f, "shaft: 4 m off its middle (outside its 3 m round) the ground stands");

        // A 1 in 7 decline, held, and one beside it not held: 6 m round, flat floored, 3 bores of 30 m.
        var slope = Vector3.Normalize(east * 7f - up);
        foreach (var held in new[] { true, false })
        {
            var start = Ground(top + north * (held ? 30f : 60f) - c);
            var startUp = Up(start);
            var d = Vector3.Normalize(Vector3.Normalize(east - startUp * Vector3.Dot(east, startUp)) * 7f - startUp);
            var p = start;
            for (var k = 0; k < 3; k++)
            {
                var q = p + d * 30f;
                Apply(new DigOp(GroundBore.Kind(true, held), p, 3f, To: q));
                p = q;
            }
            // 45 m along (about 6.4 m down), the bore's top is about 3.4 m under the ground: a held roof stands, an unheld one falls in.
            var along = start + d * 45f;
            var builtTop = (float)pl.HeightAt(Up(along).X, Up(along).Y, Up(along).Z);
            var ok = Spans(along, out var ds);
            var nowTop = ok ? ds[^1] : builtTop;
            if (held)
                Check(ok && MathF.Abs(nowTop - builtTop) < 0.05f && !Solid(ds, Alt(along)), $"decline held: 45 m in, its roof stands ({nowTop:0.0} m, built {builtTop:0.0} m) over the open bore at {Alt(along):0.0} m");
            else
                Check(ok && nowTop < Alt(along) + 3.1f, $"decline not held: 45 m in, its thin roof fell in (top now {nowTop:0.0} m, built {builtTop:0.0} m)");
            var floorAt = start + d * 60f;
            var floorWant = Alt(floorAt) - GroundBore.FloorDrop * 3f / MathF.Sqrt(1 - Vector3.Dot(d, Up(floorAt)) * Vector3.Dot(d, Up(floorAt)));
            if (held && Spans(floorAt, out var fs))
                Check(MathF.Abs(TopUnder(fs, Alt(floorAt)) - floorWant) < 0.3f, $"decline: 60 m in, its flat floor is at {TopUnder(fs, Alt(floorAt)):0.00} m (the line {Alt(floorAt):0.00} m, want {floorWant:0.00} m)");
        }

        // A level tunnel 20 m down across a cube face's seam (+X and +Y meet where x = y).
        var seamDir = Vector3.Normalize(new Vector3(1, 1, 0.3f));
        var seamTop = Ground(seamDir);
        var sUp = Up(seamTop);
        var across = Vector3.Normalize(new Vector3(1, -1, 0) - sUp * Vector3.Dot(new Vector3(1, -1, 0), sUp));
        var mid = seamTop - sUp * 20f;
        Apply(new DigOp(DigKind.BoreFlat, mid - across * 14f, 2.5f, To: mid + across * 14f));
        var air = 0;
        var faces = new HashSet<int>();
        for (var k = -12; k <= 12; k++)
        {
            var p = mid + across * k;
            var pd = Up(p);
            e.ColumnAt(pd.X, pd.Y, pd.Z, out var f, out _, out _);
            faces.Add(f);
            if (Spans(p, out var ts) && !Solid(ts, Alt(p)))
                air++;
        }
        Check(air == 25 && faces.Count == 2, $"seam tunnel: open along its line at {air} of 25 points, over {faces.Count} faces");
        Line($"  slowest op {worst:0.00} ms (first ops take the JIT)");
        var timed = Stopwatch.StartNew();
        var n2 = e.Apply(new DigOp(DigKind.Bore, mid + north * 30f - across * 16f, 4f, To: mid + north * 30f + across * 16f).Quantised);
        Line($"  a 32 m bore 8 m round, warm: {timed.Elapsed.TotalMilliseconds:0.00} ms, {n2} columns");
        timed.Restart();
        n2 = e.Apply(new DigOp(DigKind.Bore, mid + north * 50f - across * 11.3f - sUp * 11.3f, GroundBore.MaxRadius, To: mid + north * 50f + across * 11.3f + sUp * 11.3f).Quantised);
        Line($"  the biggest bore (32 m on a slant, 12 m round), warm: {timed.Elapsed.TotalMilliseconds:0.00} ms, {n2} columns");
        timed.Restart();
        n2 = e.Apply(new DigOp(DigKind.BoreFlat, mid + across * 14f, 3f, To: mid + across * 15f).Quantised);
        Line($"  a machine's 1 m advance, 6 m round: {timed.Elapsed.TotalMilliseconds:0.000} ms, {n2} columns");

        Sky(e, pl, top, up, east, north, mid, sUp);
        StateAndWire(e, top);
        map.RestoreProps();
    }

    /// <summary>Mining brief K2: how much sky reaches the dug ground (PlanetEdits.SkyAt), and what working it out costs.</summary>
    private static void Sky(PlanetEdits e, Planetoid pl, Vector3 top, Vector3 up, Vector3 east, Vector3 north, Vector3 mid, Vector3 sUp)
    {
        e.SkyForget();
        var open = e.SkyAt(top + north * 15f + east * 15f, up);
        Check(open > 0.99f, $"sky: open ground beside the digs sees it all ({open:0.00})");
        var shaft30 = e.SkyAt(top - up * 29f + east * 0.5f, up);
        var shaft95 = e.SkyAt(top - up * 99f + east * 0.5f, up);
        Check(shaft30 > 0.02f && shaft30 < 0.4f && shaft95 < 0.01f, $"sky: in the shaft, 29 m down {shaft30:0.00}, at its foot {shaft95:0.00}");
        var tunnel = e.SkyAt(mid - sUp * 2.2f, sUp);
        Check(tunnel < 0.01f, $"sky: the shut tunnel 20 m down is dark ({tunnel:0.00})");
        // The held decline's portal and on along it.
        var c = pl.Center;
        var start = pl.GroundUnder(c + Vector3.Normalize(top + north * 30f - c) * (float)(pl.Radius + pl.MaxHeight + 50));
        var su = Vector3.Normalize(start - c);
        var d = Vector3.Normalize(Vector3.Normalize(east - su * Vector3.Dot(east, su)) * 7f - su);
        var line = "sky: down the decline,";
        var first = -1f;
        var last = 2f;
        foreach (var m in new[] { 4f, 20f, 26f, 30f, 34f, 40f, 50f })
        {
            var p = start + d * m;
            var pu = Vector3.Normalize(p - c);
            // On its floor: the top of the column's highest span under the line.
            var alt = (p - c).Length() - (float)pl.Radius;
            var v = e.TryColumn(pu.X, pu.Y, pu.Z, out var cs) ? e.SkyAt(c + pu * ((float)pl.Radius + TopUnder(cs, alt) + 0.1f), pu) : -1f;
            line += $" {m:0} m {v:0.00}";
            if (first < 0)
                first = v;
            last = v;
        }
        Check(first > 0.5f && last < 0.01f, line + " (open cut, the portal, then dark under its roof)");
        // The cost, as a block's mesh pays it: points over the seam tunnel's wall, one answer per metre kept.
        var across = Vector3.Normalize(Vector3.Cross(sUp, north));
        var side = Vector3.Normalize(Vector3.Cross(sUp, across));
        var clock = Stopwatch.StartNew();
        var n = 0;
        for (var round = 0; round < 4; round++)
        {
            e.SkyForget();
            for (var k = -12f; k <= 12f; k += 0.25f)
            for (var a = 0; a < 16; a++)
            {
                var ang = a * MathF.PI / 8;
                var off = (MathF.Cos(ang) * sUp + MathF.Sin(ang) * side) * 2.4f;
                e.SkyAt(mid + across * k + off, -Vector3.Normalize(off));
                n++;
            }
        }
        Line($"  sky: {n} wall vertices of the tunnel in {clock.Elapsed.TotalMilliseconds:0.0} ms ({clock.Elapsed.TotalMilliseconds * 1000 / n:0.0} us each, a block's answers kept)");
    }

    // ---- Flat ground --------------------------------------------------------------------------------------------------

    private static void Flat(Map map, TerrainData t)
    {
        Line($"== {map.Name}: flat ground ==");
        map.RestoreProps();
        World.SetMap(map);
        var e = t.Edits;
        float x = t.OriginX + t.Cell * (t.CountX - 1) * 0.5f, z = t.OriginZ + t.Cell * (t.CountZ - 1) * 0.5f;
        var top = new Vector3(x, t.BaseGroundTop(x, z), z);
        var clock = Stopwatch.StartNew();
        e.Apply(new DigOp(DigKind.BoreFlat, top + Vector3.UnitY * 2, 3f, To: top - Vector3.UnitY * 20f).Quantised);
        var ms = clock.Elapsed.TotalMilliseconds;
        var foot = MathF.Max(top.Y - 20f - GroundBore.FloorDrop * 3f, e.Bedrock);
        Check(e.TryColumn(x, z, out var s) && MathF.Abs(TopUnder(s, top.Y + 5) - foot) < 0.3f, $"shaft 20 m: its foot at {TopUnder(s, top.Y + 5):0.00} m (want {foot:0.00} m, bedrock {e.Bedrock:0} m), {ms:0.00} ms");
        // A level tunnel 12 m down, east 20 m from beside the shaft: open along its line, roof standing (12 m of cover is past MinRoof).
        var mid = new Vector3(x + 10f, t.BaseGroundTop(x + 10f, z) - 12f, z + 8f);
        e.Apply(new DigOp(DigKind.Bore, mid - Vector3.UnitX * 10f, 2f, To: mid + Vector3.UnitX * 10f).Quantised);
        Check(e.TryColumn(mid.X, mid.Z, out var ts) && !Solid(ts, mid.Y) && MathF.Abs(ts[^1] - t.BaseGroundTop(mid.X, mid.Z)) < 0.05f, "tunnel 12 m down: open on its line, the ground over it as built");
        StateAndWire(e, top);
        map.RestoreProps();
    }

    // ---- Shared -------------------------------------------------------------------------------------------------------

    /// <summary>The ground's state by block given back after a clear is the same ground; a bore goes over the wire and back as it went.</summary>
    private static void StateAndWire(IDigGround e, Vector3 near)
    {
        var digest = Digest(e);
        var blocks = new List<DigOp>();
        e.State(blocks, near);
        e.Clear();
        foreach (var b in blocks)
            e.Apply(b);
        Check(Digest(e) == digest, $"state: {blocks.Count} pit blocks given back after a clear make the same ground");
        var w = new PacketWriter();
        var op = new DigOp(DigKind.BoreHeldFlat, new Vector3(1.5f, -20.25f, 3f), 2.75f, To: new Vector3(20f, -24f, 3.5f)).Quantised;
        w.Begin(Msg.TerrainDig);
        Game.WriteDigOp(w, op);
        var r = new PacketReader(w.Span[1..]);
        Check(Game.ReadDigOp(ref r, out var back) && back.Kind == op.Kind && back.At == op.At && back.To == op.To && back.Radius == op.Radius, $"wire: a held flat bore comes back as {back.Kind} {back.Radius} m");
    }

    private static ulong Digest(IDigGround e) => e switch
    {
        PlanetEdits p => p.StateDigest(),
        TerrainEdits t => t.StateDigest(),
        _ => 0,
    };

    /// <summary>The highest solid top at or under <paramref name="alt"/> in a column's spans (-infinity: none).</summary>
    private static float TopUnder(ReadOnlySpan<float> s, float alt)
    {
        var best = float.NegativeInfinity;
        for (var k = 0; k + 1 < s.Length; k += 2)
            if (s[k + 1] <= alt + 1e-3f)
                best = MathF.Max(best, s[k + 1]);
        return best;
    }

    private static bool Solid(ReadOnlySpan<float> s, float alt)
    {
        for (var k = 0; k + 1 < s.Length; k += 2)
            if (s[k] < alt && s[k + 1] > alt)
                return true;
        return false;
    }

    private static Vector3 DirOf(float lat, float lon)
    {
        float la = lat * MathF.PI / 180, lo = lon * MathF.PI / 180;
        return new Vector3(MathF.Cos(la) * MathF.Sin(lo), MathF.Sin(la), MathF.Cos(la) * MathF.Cos(lo));
    }
}
