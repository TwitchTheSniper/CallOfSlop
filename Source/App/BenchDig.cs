using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// <c>--bench-dig [--map NAME]</c>: what changing the ground costs (docs/sandbox/TERRAIN-DIGGING.md, "What it costs"). A command-line
/// benchmark, not a self-test section: it fails nothing. On a planetoid and on a flat streamed map (or the one named), with no Game: a work
/// site is dug with the ground drill's own ops (scoops along a line, fills, flatten pads, a ramp, craters), each kind timed per op; then what
/// the site costs afterwards, which is what a player feels: a drawing chunk's mesh made again (it is after every op that touches it), the
/// collision shapes gathered for a player and for a vehicle standing on it, and height queries and rays over it. Runs twice (the first
/// warms the JIT); read the last.
/// </summary>
public static partial class SelfTest
{
    public static int BenchDig(string[] args)
    {
        string? Arg(string name) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        var names = Arg("--map") is { } one ? [one] : new[] { "Tangle", "Proving Ground" };
        foreach (var name in names)
        {
            if (Maps.Find(name) is not { } map || (map.Planetoid == null && map.Terrain == null))
            {
                Console.WriteLine($"[dig bench] no map \"{name}\" with ground to dig");
                return 1;
            }
            for (var run = 1; run <= 2; run++)
                BenchDigOn(map, run == 2, Arg("--at"));
        }
        return 0;
    }

    /// <summary>Counts what a mesh would hold, as the renderers' sinks do (a list of vertices and indices).</summary>
    private struct BenchDigSink : IDigFaceSink
    {
        public List<Vector4> Verts;
        public List<uint> Idx;

        public void Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd, Vector4 ca, Vector4 cb, Vector4 cc, Vector4 cd)
        {
            Tri(a, b, c, na, nb, nc, ca, cb, cc);
            Tri(a, c, d, na, nc, nd, ca, cc, cd);
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Vector4 ca, Vector4 cb, Vector4 cc)
        {
            var b0 = (uint)Verts.Count;
            Verts.Add(new Vector4(a, na.X + ca.X));
            Verts.Add(new Vector4(b, nb.Y + cb.Y));
            Verts.Add(new Vector4(c, nc.Z + cc.Z));
            Idx.Add(b0);
            Idx.Add(b0 + 1);
            Idx.Add(b0 + 2);
        }

        public bool Shaded => true;


        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n, Vector3 color, float rock)
        {
            var b0 = (uint)Verts.Count;
            Verts.Add(new Vector4(a, n.X));
            Verts.Add(new Vector4(b, n.Y));
            Verts.Add(new Vector4(c, n.Z));
            Verts.Add(new Vector4(d, rock + color.X));
            Idx.Add(b0);
            Idx.Add(b0 + 1);
            Idx.Add(b0 + 2);
            Idx.Add(b0);
            Idx.Add(b0 + 2);
            Idx.Add(b0 + 3);
        }
    }

    private static void BenchDigOn(Map map, bool print, string? at)
    {
        map.RestoreProps();
        World.SetMap(map);
        var pl = map.Planetoid;
        var t = map.Terrain;
        IDigGround ground = pl != null ? pl.Edits : t!.Edits;
        ground.Clear();
        var phys = World.Physics;
        var spawn = map.Spawns.Count > 0 ? map.Spawns[0] : Vector3.Zero;
        // --at LAT,LON (a planetoid): dig there instead of by the first spawn (rough ground costs more than the pole's flat)
        if (pl != null && at?.Split(',') is [var la, var lo] && double.TryParse(la, System.Globalization.CultureInfo.InvariantCulture, out var lat)
            && double.TryParse(lo, System.Globalization.CultureInfo.InvariantCulture, out var lon))
        {
            double fl = lat * Math.PI / 180, fo = lon * Math.PI / 180;
            var dir = new Vector3((float)(Math.Cos(fl) * Math.Sin(fo)), (float)Math.Sin(fl), (float)(Math.Cos(fl) * Math.Cos(fo)));
            spawn = pl.Center + dir * (float)(pl.Radius + pl.HeightAt(dir.X, dir.Y, dir.Z) + 1);
        }
        Vector3 UpAt(Vector3 p) => pl != null ? Vector3.Normalize(p - pl.Center) : Vector3.UnitY;
        var up = UpAt(spawn);
        var east = Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        var north = Vector3.Cross(east, up);
        Vector3 OnGround(Vector3 p)
        {
            var u = UpAt(p);
            var from = p + u * 60f;
            var d = phys.Raycast(from, -u, 400f, QueryFilter.All);
            return from - u * d;
        }
        var site = OnGround(spawn + east * 40f + north * 40f);
        void Line(string what, string numbers)
        {
            if (print)
                Console.WriteLine($"[dig bench] {map.Name,-16} {what,-34} {numbers}");
        }
        (double Mean, double Worst) Time(int n, Func<int, DigOp> op)
        {
            double sum = 0, worst = 0;
            for (var k = 0; k < n; k++)
            {
                var o = op(k).Quantised;
                var t0 = Stopwatch.GetTimestamp();
                ground.Apply(o);
                var us = Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
                sum += us;
                worst = Math.Max(worst, us);
            }
            return (sum / n, worst);
        }
        string Us((double Mean, double Worst) r) => $"{r.Mean,8:0.0} us an op, worst {r.Worst,8:0.0}";

        // The site: a drill held along a 30 m line and boring down, fills beside it, pads, a ramp, then craters.
        Line("scoops 0.8 m, new ground", Us(Time(120, k => new DigOp(DigKind.Scoop, OnGround(site + east * (k * 0.25f)) - up * 0.2f, 0.8f))));
        Line("scoops 0.8 m, boring down", Us(Time(120, k => new DigOp(DigKind.Scoop, site + east * (k % 8 * 0.3f) - up * (0.3f + k * 0.03f), 0.8f))));
        Line("fills 0.8 m", Us(Time(120, k => new DigOp(DigKind.FillDirt, OnGround(site + north * 6f + east * (k * 0.25f)) + up * 0.3f, 0.8f))));
        var pad = OnGround(site + north * 14f);
        Line("flatten pads 1.5 m", Us(Time(60, k => new DigOp(DigKind.GradeDirt, pad + east * k, 1.5f, To: pad + east * k))));
        var r0 = OnGround(site + north * 22f);
        Line("ramp 30 m", Us(Time(4, k => new DigOp(DigKind.GradeDirt, r0 + north * (k * 3.5f), 1.5f, To: r0 + north * (k * 3.5f) + east * 30f + up * 6f))));
        Line("clean holes 2 m", Us(Time(40, k => new DigOp(DigKind.SmoothDirt, OnGround(site + east * (k * 0.7f)), 2f))));
        Line("craters 6 m", Us(Time(12, k => new DigOp(DigKind.Crater, OnGround(site - north * 14f + east * (k * 5f)), 6f))));
        Line("crater 30 m", Us(Time(1, _ => new DigOp(DigKind.Crater, OnGround(site - north * 60f), 30f))));

        // What the site costs afterwards. A chunk's mesh, made as the renderers make it.
        var verts = new List<Vector4>(1 << 16);
        var idx = new List<uint>(1 << 16);
        var sink = new BenchDigSink { Verts = verts, Idx = idx };
        double meshWorst = 0, meshSum = 0;
        int chunks = 0, tris = 0, cells = 0;
        for (var pass = 0; pass < 3; pass++)
        {
            chunks = tris = 0;
            meshSum = meshWorst = 0;
            if (pl != null)
            {
                var e = pl.Edits;
                cells = e.TouchedCells;
                foreach (var key in e.Chunks)
                {
                    e.ChunkOf(key, out var face, out var i0, out var j0);
                    pl.DirOf(face, i0 + 16.0, j0 + 16.0, out var x, out var y, out var z);
                    verts.Clear();
                    idx.Clear();
                    var t0 = Stopwatch.GetTimestamp();
                    for (var j = j0; j < Math.Min(j0 + PlanetEdits.ChunkCells, pl.N); j++)
                    for (var i = i0; i < Math.Min(i0 + PlanetEdits.ChunkCells, pl.N); i++)
                        e.CellFaces(face, i, j, pl.Cx + x * pl.Radius, pl.Cy + y * pl.Radius, pl.Cz + z * pl.Radius, ref sink);
                    Count(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                }
            }
            else
            {
                var e = t!.Edits;
                cells = e.TouchedCells;
                for (var c = 0; c < e.ChunkVersion.Length; c++)
                {
                    if (e.ChunkVersion[c] == 0)
                        continue;
                    int cx = c % e.ChunksX, cz = c / e.ChunksX;
                    int i0 = cx * TerrainEdits.ChunkCells, i1 = Math.Min(i0 + TerrainEdits.ChunkCells, t.CountX - 1), j0 = cz * TerrainEdits.ChunkCells, j1 = Math.Min(j0 + TerrainEdits.ChunkCells, t.CountZ - 1);
                    verts.Clear();
                    idx.Clear();
                    var t0 = Stopwatch.GetTimestamp();
                    for (var j = j0; j < j1; j++)
                    for (var i = i0; i < i1; i++)
                        e.CellFaces(i, j, ref sink, smooth: true);
                    Count(Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                }
            }
        }
        void Count(double ms)
        {
            if (idx.Count == 0)
                return;
            chunks++;
            tris += idx.Count / 3;
            meshSum += ms;
            meshWorst = Math.Max(meshWorst, ms);
        }
        Line("chunk mesh made again", $"{meshSum / Math.Max(chunks, 1),8:0.00} ms a chunk, worst {meshWorst,8:0.00}; {chunks} chunks, {tris} triangles, {cells} dug cells");
        // The same in the blocks the renderers now keep (DigBlocks): what one scoop's change costs to draw again.
        {
            double sum = 0, worst = 0;
            var blocks = 0;
            for (var pass = 0; pass < 3; pass++)
            {
                sum = worst = 0;
                blocks = 0;
                var keys = pl != null ? pl.Edits.Blocks.Keys : t!.Edits.Blocks.Keys;
                foreach (var key in keys)
                {
                    verts.Clear();
                    idx.Clear();
                    var t0 = Stopwatch.GetTimestamp();
                    if (pl != null)
                    {
                        var e = pl.Edits;
                        e.BlockOf(key, out var face, out var i0, out var j0);
                        pl.DirOf(face, i0 + 4.0, j0 + 4.0, out var x, out var y, out var z);
                        for (var j = j0; j < Math.Min(j0 + DigBlocks.Cells, pl.N); j++)
                        for (var i = i0; i < Math.Min(i0 + DigBlocks.Cells, pl.N); i++)
                            e.CellFaces(face, i, j, pl.Cx + x * pl.Radius, pl.Cy + y * pl.Radius, pl.Cz + z * pl.Radius, ref sink);
                    }
                    else
                    {
                        var e = t!.Edits;
                        int i0 = key % e.BlocksX * DigBlocks.Cells, j0 = key / e.BlocksX * DigBlocks.Cells;
                        for (var j = j0; j < Math.Min(j0 + DigBlocks.Cells, t.CountZ - 1); j++)
                        for (var i = i0; i < Math.Min(i0 + DigBlocks.Cells, t.CountX - 1); i++)
                            e.CellFaces(i, j, ref sink, smooth: true);
                    }
                    var ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                    if (idx.Count == 0)
                        continue;
                    blocks++;
                    sum += ms;
                    worst = Math.Max(worst, ms);
                }
            }
            Line("block mesh made again", $"{sum / Math.Max(blocks, 1),8:0.00} ms a block, worst {worst,8:0.00}; {blocks} blocks");
        }

        // Collision shapes for a player and for a vehicle on the site, heights and rays over it.
        var shapes = new List<ContactShape>(4096);
        (double Us, int Shapes) Gather(Vector3 half)
        {
            const int n = 400;
            var found = 0;
            var t0 = Stopwatch.GetTimestamp();
            for (var k = 0; k < n; k++)
            {
                var p = site + east * (k % 40 * 0.7f) + north * (k / 40 * 0.9f - 2f) + up * 0.5f;
                shapes.Clear();
                phys.Gather(p - half, p + half, QueryFilter.All, shapes);
                found += shapes.Count;
            }
            return (Stopwatch.GetElapsedTime(t0).TotalMicroseconds / n, found / n);
        }
        Gather(new Vector3(1f));
        var g = Gather(new Vector3(0.6f, 1.2f, 0.6f));
        Line("gather, a player's box", $"{g.Us,8:0.0} us, {g.Shapes} shapes");
        g = Gather(new Vector3(3.5f, 2f, 3.5f));
        Line("gather, a vehicle's box", $"{g.Us,8:0.0} us, {g.Shapes} shapes");
        {
            const int n = 20000;
            var sum = 0f;
            var t0 = Stopwatch.GetTimestamp();
            for (var k = 0; k < n; k++)
            {
                var p = site + east * (k % 200 * 0.14f) + north * (k / 200 * 0.05f - 2f) + up * 2f;
                sum += pl != null ? pl.Altitude(p) : p.Y - t!.GroundBelow(p.X, p.Z, p.Y);
            }
            Line("height under a point", $"{Stopwatch.GetElapsedTime(t0).TotalNanoseconds / n,8:0} ns   ({sum / n:0.000} m mean)");
            sum = 0;
            t0 = Stopwatch.GetTimestamp();
            const int rays = 4000;
            for (var k = 0; k < rays; k++)
            {
                var p = site + east * (k % 100 * 0.28f) + north * (k / 100 * 0.1f - 2f) + up * 3f;
                sum += phys.Raycast(p, Vector3.Normalize(-up + east * 0.8f), 30f, QueryFilter.All);
            }
            Line("ray down onto the site", $"{Stopwatch.GetElapsedTime(t0).TotalMicroseconds / rays,8:0.00} us   ({sum / rays:0.000} m mean)");
        }
        Line("log", $"{ground.Ops.Count} ops");
        BenchPit(ground, OnGround(site + east * 90f), up, east, north, OnGround, Line);
        ground.Clear();
        map.RestoreProps();
    }

    /// <summary>
    /// A big pit (docs/sandbox/TERRAIN-DIGGING.md "Pit blocks"): six levels of bench cuts stepped down a 24 m square, then 4,000 scoops worked
    /// over its floor, beside 60,000 scoops of a worked world. Prints what the ops cost, the log against the ops applied, the ground as state by
    /// block (all written, then kept ready), the server tick's upkeep, what a joiner is sent and a save holds, and replays both into cleared
    /// ground to show it comes back the same, bit for bit.
    /// </summary>
    private static void BenchPit(IDigGround ground, Vector3 pit, Vector3 up, Vector3 east, Vector3 north, Func<Vector3, Vector3> onGround, Action<string, string> line)
    {
        ulong Digest() => ground is PlanetEdits p ? p.StateDigest() : ((TerrainEdits)ground).StateDigest();
        // A long log first (a worked world): 60,000 small scoops 2 m apart over a 490 m square beside the pit.
        for (var k = 0; k < 60000; k++)
            ground.Apply(new DigOp(DigKind.Scoop, onGround(pit - east * 500f + east * (k % 245 * 2f) + north * (k / 245 * 2f - 245f)) - up * 0.1f, 0.4f).Quantised);
        var before = ground.Ops.Count;
        var applied = 0;
        double sum = 0, worst = 0;
        void Apply(DigOp op)
        {
            var t0 = Stopwatch.GetTimestamp();
            var changed = ground.Apply(op.Quantised);
            var us = Stopwatch.GetElapsedTime(t0).TotalMicroseconds;
            sum += us;
            worst = Math.Max(worst, us);
            if (changed > 0)
                applied++;
        }
        // Benches: each level a 2 m cut, six 24 m strips 4 m wide (radius 2), a level 2 m inside the one above.
        var benches = 0;
        for (var level = 0; level < 6; level++)
        {
            var inset = level * 2f;
            for (var strip = 0; strip < 6 - level; strip++)
            {
                var a = pit + east * inset + north * (inset + 2f + strip * 4f) - up * (2f * (level + 1));
                Apply(new DigOp(DigKind.BenchCut, a, 2f, To: a + east * (24f - 2 * inset) + up * 2.5f));
                benches++;
            }
        }
        var benchApplied = applied;
        line("bench cuts 24 m x 4 m x 2 m", $"{sum / benches,8:0.0} us an op, worst {worst,8:0.0}; {benchApplied} of {benches} cut");
        sum = worst = 0;
        const int scoops = 4000;
        for (var k = 0; k < scoops; k++)
        {
            var p = pit + east * (6f + k * 7 % 24 * 0.5f) + north * (6f + k * 13 % 24 * 0.5f);
            Apply(new DigOp(DigKind.Scoop, onGround(p) - up * 0.3f, 0.8f));
        }
        line("pit scoops 0.8 m", $"{sum / scoops,8:0.0} us an op, worst {worst,8:0.0}");
        line("pit log", $"{applied} ops changed the ground, log {before} -> {ground.Ops.Count} (keeps the last {PitBlocks.LogWindow}), {ground.Applied} applied since cleared");
        // The ground as state by block: every block written (as after a load of an old save), then again with every blob kept.
        var state = new List<DigOp>();
        var t2 = Stopwatch.GetTimestamp();
        ground.State(state, pit);
        var cold = Stopwatch.GetElapsedTime(t2).TotalMilliseconds;
        long stateBytes = 0;
        foreach (var op in state)
            stateBytes += op.Blob!.Length;
        t2 = Stopwatch.GetTimestamp();
        ground.State(state, pit);
        var warm = Stopwatch.GetElapsedTime(t2).TotalMilliseconds;
        line("state by block", $"{state.Count} blocks, {stateBytes / 1024.0:0.0} KB; all written {cold:0.0} ms ({cold * 1000 / Math.Max(state.Count, 1):0} us a block), kept {warm:0.00} ms");
        // The server's upkeep: 40 scoops in the pit, then ticks until their blocks are written again (they wait PitBlocks.SettleTicks first).
        for (var k = 0; k < 40; k++)
            ground.Apply(new DigOp(DigKind.Scoop, onGround(pit + east * (8f + k % 8) + north * (8f + k / 8)) - up * 0.3f, 0.8f).Quantised);
        double upWorst = 0, upSum = 0;
        int upTicks = 0, upWrote = 0;
        for (var k = 0; k < PitBlocks.SettleTicks + 400; k++)
        {
            var t3 = Stopwatch.GetTimestamp();
            var wrote = ground.Upkeep();
            var us = Stopwatch.GetElapsedTime(t3).TotalMicroseconds;
            upWorst = Math.Max(upWorst, us);
            upSum += us;
            upTicks++;
            upWrote += wrote;
        }
        line("upkeep a server tick", $"{upSum / upTicks,8:0.0} us, worst {upWorst,8:0.0}; {upWrote} blocks written again after 40 scoops (budget {PitBlocks.UpkeepMs} ms)");
        // A joiner: the log as the wire sends it, applied to cleared ground.
        var digest = Digest();
        var w = new PacketWriter();
        var packets = new List<byte[]>();
        long bytes = 0;
        Game.WriteTerrainDigState(w, ground, pw =>
        {
            packets.Add(pw.Span[1..].ToArray());
            bytes += pw.Length;
        });
        ground.Clear();
        var t1 = Stopwatch.GetTimestamp();
        foreach (var packet in packets)
        {
            var r = new PacketReader(packet);
            Game.ApplyTerrainDig(ground, ref r);
        }
        var replay = Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
        var same = Digest() == digest;
        line("joiner's replay", $"{bytes / 1024.0,8:0.0} KB in {packets.Count} packets, {replay:0.0} ms; ground {(same ? "the same" : "DIFFERS")}");
        if (!same)
            Console.WriteLine($"[dig bench] FAILED: a joiner's replay of the ground's state differs from the ground that made it");
        // A world save: the ground section (its state by block) written and read back into cleared ground.
        var sw = new SaveWriter();
        ground.State(state, default);
        foreach (var op in state)
            WorldSaveWriter.WriteGroundOp(sw, in op);
        var n = state.Count;
        ground.Clear();
        var sr = new SaveReader(sw.Span.ToArray());
        for (var k = 0; k < n; k++)
            if (WorldSaveWriter.ReadGroundOp(sr, out var op))
                ground.Apply(op);
        same = Digest() == digest;
        var t4 = Stopwatch.GetTimestamp();
        ground.State(state, default); // (after a load every block's blob is the one it was given: nothing to write)
        var afterLoad = Stopwatch.GetElapsedTime(t4).TotalMilliseconds;
        line("world save's ground", $"{sw.Length / 1024.0,8:0.0} KB, {n} entries; ground {(same ? "the same" : "DIFFERS")}; saved again after the load in {afterLoad:0.0} ms");
        if (!same)
            Console.WriteLine($"[dig bench] FAILED: a world save's ground differs from the ground that made it");
    }
}
