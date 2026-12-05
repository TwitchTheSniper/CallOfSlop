using System.Diagnostics;
using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The design check's light bake (DesignCheck.cs): <c>--light-bake</c>. The body's room lamps baked whole as the renderer bakes them at
/// spawn (ShipLightBake.cs; the log line has the cells, rays and time), then up to three doors moved one after another, each followed by
/// the door's bake the renderer runs when a door settles (only what it changed), then up to two room light switches turned off (each with
/// its bake), and the grid that leaves compared cell by cell with a
/// whole bake of the doors as they are then. The doors go back as they were.
/// </summary>
public static partial class DesignCheck
{
    private static void LightBake(Run r)
    {
        var c = r.Body;
        var snap = new ShipLightBake.Snapshot();
        if (!ShipLightBake.Take(c, snap, true))
        {
            Console.WriteLine("[design] light bake: no steady lamp to bake");
            return;
        }
        // --gpu: the GPU's tracer (ShipLightGpu.cs) in a hidden window, pumped here, and its whole bake compared with the CPU's.
        var gpu = r.Has("--gpu");
        if (gpu)
        {
            if (!Program.OpenToolContext())
            {
                r.Fail("--gpu: no OpenGL 4.6 context");
                return;
            }
            ShipLightGpu.Pump(0);
            if (!ShipLightGpu.Usable)
            {
                r.Fail("--gpu: the GPU's tracer is off (see the [shiplight] or [gl] line above)");
                return;
            }
        }
        // (--bake-budget MS and --frame-ms MS: each frame's GPU share and the frames' pace, as the game's: the game's budget and 16.7 by default; --frame-ms 0 runs straight on)
        var budget = Arg(r, "--bake-budget", ShipLightGpu.BudgetMs);
        var frameMs = Arg(r, "--frame-ms", 1000f / 60f);
        ShipLightBake.Ship? Whole(ShipLightBake.Snapshot sn) => gpu ? ShipLightGpu.PumpUntil(Task.Run(() => ShipLightBake.Full(sn)), budget, frameMs) : ShipLightBake.Full(sn);
        ShipLightBake.Result Near(ShipLightBake.Ship sh, ShipLightBake.Snapshot sn) => gpu ? ShipLightGpu.PumpUntil(Task.Run(() => ShipLightBake.Local(sh, sn)), budget, frameMs) : ShipLightBake.Local(sh, sn);
        if (Whole(snap) is not { } ship)
        {
            r.Fail("the light bake made no grid");
            return;
        }
        if (gpu)
        {
            ShipLightGpu.Off = true;
            var cpu = ShipLightBake.Full(snap);
            ShipLightGpu.Off = false;
            if (cpu == null)
                r.Fail("the CPU's light bake made no grid");
            else
            {
                var (cells, differ, worst, far) = Compare(ship.Grid, cpu.Grid);
                Console.WriteLine($"[design] light bake: the GPU's whole bake against the CPU's: {differ:N0} of {cells:N0} lit cells differ, {far:N0} by more than 2% of their light, the most by {worst:0.###}");
                if (far * 100 > cells)
                    r.Fail("the GPU's light bake differs from the CPU's");
            }
        }
        if (r.Has("--leaks"))
        {
            Leaks(r, ship, snap);
            return;
        }
        c.EnsureDoors();
        var moved = new List<(int K, bool Open)>();
        for (var k = 0; k < c.DoorCount && moved.Count < 3; k++)
        {
            var part = c.Doors[k].Part;
            if (c.DefOf(part).Door is not { Gear: 0 } || !DesignParts.IsDesign(c.DefOf(part)))
                continue;
            var open = ConstructDoors.SettledOpen(c, part);
            ConstructDoors.Settle(c, k, !open);
            moved.Add((k, open));
            ShipLightBake.Take(c, snap, false);
            var sw = Stopwatch.StartNew();
            var res = Near(ship, snap);
            Console.WriteLine($"[design] light bake: door {k} {(open ? "shut" : "opened")}: {(res.NeedFull ? "needs a whole bake" : $"{res.Slots.Count} bricks to send, index {(res.Index ? "changed" : "kept")}")}, {sw.Elapsed.TotalMilliseconds:0} ms");
            if (res.NeedFull)
                r.Fail("a door's light bake asked for a whole bake");
        }
        // Then up to two room light switches turned off, each followed by its bake (the room's lamps taken out).
        var switches = new List<int>();
        DesignLightSwitches.List(c, switches);
        var flipped = new List<int>();
        foreach (var sw in switches)
        {
            if (flipped.Count >= 2)
                break;
            ref var p = ref c.Parts[sw];
            if (p.Out < 0.5f)
                continue;
            (p.Out, p.State) = (0f, (byte)(p.State & ~1));
            flipped.Add(sw);
            ShipLightBake.Take(c, snap, false);
            var t = Stopwatch.StartNew();
            var res = Near(ship, snap);
            Console.WriteLine($"[design] light bake: switch {c.DefOf(sw).Name} off: {(res.NeedFull ? "needs a whole bake" : $"{res.Slots.Count} bricks to send, index {(res.Index ? "changed" : "kept")}")}, {t.Elapsed.TotalMilliseconds:0} ms");
            if (res.NeedFull)
                r.Fail("a switch's light bake asked for a whole bake");
        }
        if (moved.Count + flipped.Count > 0)
        {
            ShipLightBake.Take(c, snap, true);
            if (Whole(snap) is not { } whole)
                r.Fail("the light bake after the doors made no grid");
            else if (whole.Grid.Origin != ship.Grid.Origin || whole.Grid.NX != ship.Grid.NX || whole.Grid.NY != ship.Grid.NY || whole.Grid.NZ != ship.Grid.NZ)
                Console.WriteLine("[design] light bake: the doors moved the grid's bounds (a door past the mesh): not compared");
            else
            {
                var (cells, differ, worst, _) = Compare(ship.Grid, whole.Grid);
                Console.WriteLine($"[design] light bake: after {moved.Count} door(s) and {flipped.Count} switch(es), the local bakes' grid against a whole bake: {differ:N0} of {cells:N0} lit cells differ, the most by {worst:0.###} (at ({_worstAt.X:0.00}, {_worstAt.Y:0.00}, {_worstAt.Z:0.00}): {_worstA:0.###} against {_worstB:0.###})");
                if (differ * 1000 > cells)
                    r.Fail("the local bakes' grid differs from a whole bake's");
                // (the sky: ShipLightBake.Sky.cs; a door's bake traces it again within SkyReach of the door, so past that a step or two may differ)
                long skyCells = 0, skyDiffer = 0, skyFar = 0;
                var skyWorst = 0;
                for (var z = 0; z < ship.Grid.NZ; z++)
                    for (var y = 0; y < ship.Grid.NY; y++)
                        for (var x = 0; x < ship.Grid.NX; x++)
                        {
                            int sa = ShipLightBake.CellSky(ship.Grid, x, y, z), sb = ShipLightBake.CellSky(whole.Grid, x, y, z);
                            if ((sa | sb) == 0)
                                continue;
                            skyCells++;
                            var d = Math.Abs(sa - sb);
                            if (d == 0)
                                continue;
                            skyDiffer++;
                            skyWorst = Math.Max(skyWorst, d);
                            if (d > 6)
                                skyFar++;
                        }
                Console.WriteLine($"[design] light bake: the sky after the local bakes against a whole bake: {skyDiffer:N0} of {skyCells:N0} cells with sky differ, {skyFar:N0} by more than 5%, the most by {skyWorst * 100 / 127}%");
                if (skyFar * 1000 > skyCells)
                    r.Fail("the local bakes' sky differs from a whole bake's");
            }
            foreach (var (k, open) in moved)
                ConstructDoors.Settle(c, k, open);
            foreach (var sw in flipped)
                (c.Parts[sw].Out, c.Parts[sw].State) = (1f, (byte)(c.Parts[sw].State | 1));
        }
    }

    /// <summary>
    /// <c>--leaks</c>: the still surfaces read from the grid as the shader reads them against the lamps traced straight to them
    /// (ShipLightBake.Leaks.cs). A leak: the grid lights a surface past a twentieth of a lit wall's light where no lamp's light gets
    /// to a few cm off it at all; dark: the traced light is past a fifth of a lit wall's and the grid gives under 40% of it. <c>--leaks-out FILE</c>
    /// writes every probe (x y z nx ny nz grid traced seen piece) for a look.
    /// </summary>
    private static void Leaks(Run r, ShipLightBake.Ship ship, ShipLightBake.Snapshot snap)
    {
        var sw = Stopwatch.StartNew();
        var probes = ShipLightBake.Probes(ship, snap).Where(p => p.Piece >= 0).ToList();
        var lit = probes.Where(p => p.Traced > 0f).Select(p => p.Traced).OrderBy(v => v).ToArray();
        var wall = lit.Length > 0 ? lit[lit.Length / 2] : 1f; // (a lit wall's light: the median of the lit probes)
        int leaks = 0, dark = 0, litCount = 0;
        var worst = new List<(float Score, ShipLightBake.Probe P, bool Leak)>();
        foreach (var p in probes)
        {
            if (p.Traced > 0.2f * wall)
                litCount++;
            if (p.Grid > 0.05f * wall && p.Seen <= 0f)
            {
                leaks++;
                worst.Add(((p.Grid - p.Traced) / wall, p, true));
            }
            else if (p.Traced > 0.2f * wall && p.Grid < 0.4f * p.Traced)
            {
                dark++;
                worst.Add(((p.Traced - p.Grid) / wall, p, false));
            }
        }
        Console.WriteLine($"[design] light leaks: {probes.Count:N0} surface probes ({litCount:N0} lit), cells of {ship.Grid.Cell * 100:0.#} cm: {leaks:N0} lit by the grid but not by the lamps, {dark:N0} lit by the lamps but dark in the grid, {sw.Elapsed.TotalMilliseconds:0} ms");
        foreach (var (score, p, leak) in worst.OrderByDescending(w => w.Score).Take(12))
            Console.WriteLine($"[design]   {(leak ? "leak" : "dark")} at ({p.At.X:0.00}, {p.At.Y:0.00}, {p.At.Z:0.00}) facing ({p.N.X:0.0}, {p.N.Y:0.0}, {p.N.Z:0.0}): grid {p.Grid / wall:0.00}, traced {p.Traced / wall:0.00} of a lit wall, piece {p.Piece}");
        foreach (var g in worst.GroupBy(w => w.P.Piece).OrderByDescending(g => g.Count()).Take(8))
        {
            var part = snap.Still[g.Key].Part;
            Console.WriteLine($"[design]   piece {g.Key} ({(part >= 0 && part < r.Body.PartCount ? r.Body.DefOf(part).Name : "?")}): {g.Count(w => w.Leak)} leaks, {g.Count(w => !w.Leak)} dark");
        }
        var outIx = Array.FindIndex(r.Args, a => a.Equals("--leaks-out", StringComparison.OrdinalIgnoreCase));
        if (outIx >= 0 && outIx + 1 < r.Args.Length)
        {
            using var f = new StreamWriter(r.Args[outIx + 1]);
            foreach (var p in probes)
                f.WriteLine(FormattableString.Invariant($"{p.At.X:0.###} {p.At.Y:0.###} {p.At.Z:0.###} {p.N.X:0.###} {p.N.Y:0.###} {p.N.Z:0.###} {p.Grid / wall:0.####} {p.Traced / wall:0.####} {p.Seen / wall:0.####} {p.Piece}"));
        }
    }

    /// <summary>Two grids of the same bounds cell by cell: the cells lit in either, those that differ, the most a cell's light differs, and those that differ by more than 2% of their light.</summary>
    private static Vector3 _worstAt;
    private static float _worstA, _worstB;

    private static (long Cells, long Differ, float Worst, long Far) Compare(ShipLightBake.Grid a, ShipLightBake.Grid b)
    {
        long cells = 0, differ = 0, far = 0;
        var worst = 0f;
        if (a.NX != b.NX || a.NY != b.NY || a.NZ != b.NZ)
            return (1, 1, float.MaxValue, 1);
        for (var z = 0; z < a.NZ; z++)
            for (var y = 0; y < a.NY; y++)
                for (var x = 0; x < a.NX; x++)
                {
                    uint la = ShipLightBake.CellLight(a, x, y, z), lb = ShipLightBake.CellLight(b, x, y, z);
                    if ((la | lb) == 0)
                        continue;
                    cells++;
                    if (la == lb)
                        continue;
                    differ++;
                    float ua = Lum(la), ub = Lum(lb), d = MathF.Abs(ua - ub);
                    if (d > worst)
                        (worst, _worstAt, _worstA, _worstB) = (d, a.Origin + new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) * a.Cell, ua, ub);
                    if (d > 0.02f * MathF.Max(ua, ub))
                        far++;
                }
        return (cells, differ, worst, far);
    }

    private static float Arg(Run r, string name, float fallback)
    {
        var i = Array.FindIndex(r.Args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < r.Args.Length && float.TryParse(r.Args[i + 1], System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : fallback;
    }

    private static float Lum(uint v)
    {
        var scale = MathF.Pow(2f, (int)(v >> 27) - 15 - 9);
        return ((v & 511) + (v >> 9 & 511) + (v >> 18 & 511)) * scale;
    }
}
