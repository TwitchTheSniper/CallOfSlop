using System.Diagnostics;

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
        if (ShipLightBake.Full(snap) is not { } ship)
        {
            r.Fail("the light bake made no grid");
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
            var res = ShipLightBake.Local(ship, snap);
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
            var res = ShipLightBake.Local(ship, snap);
            Console.WriteLine($"[design] light bake: switch {c.DefOf(sw).Name} off: {(res.NeedFull ? "needs a whole bake" : $"{res.Slots.Count} bricks to send, index {(res.Index ? "changed" : "kept")}")}, {t.Elapsed.TotalMilliseconds:0} ms");
            if (res.NeedFull)
                r.Fail("a switch's light bake asked for a whole bake");
        }
        if (moved.Count + flipped.Count > 0)
        {
            ShipLightBake.Take(c, snap, true);
            if (ShipLightBake.Full(snap) is not { } whole)
                r.Fail("the light bake after the doors made no grid");
            else if (whole.Grid.Origin != ship.Grid.Origin || whole.Grid.NX != ship.Grid.NX || whole.Grid.NY != ship.Grid.NY || whole.Grid.NZ != ship.Grid.NZ)
                Console.WriteLine("[design] light bake: the doors moved the grid's bounds (a door past the mesh): not compared");
            else
            {
                var (a, b) = (ship.Grid, whole.Grid);
                long cells = 0, differ = 0;
                var worst = 0f;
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
                            worst = MathF.Max(worst, MathF.Abs(Lum(la) - Lum(lb)));
                        }
                Console.WriteLine($"[design] light bake: after {moved.Count} door(s) and {flipped.Count} switch(es), the local bakes' grid against a whole bake: {differ:N0} of {cells:N0} lit cells differ, the most by {worst:0.###}");
                if (differ * 1000 > cells)
                    r.Fail("the local bakes' grid differs from a whole bake's");
            }
            foreach (var (k, open) in moved)
                ConstructDoors.Settle(c, k, open);
            foreach (var sw in flipped)
                (c.Parts[sw].Out, c.Parts[sw].State) = (1f, (byte)(c.Parts[sw].State | 1));
        }
    }

    private static float Lum(uint v)
    {
        var scale = MathF.Pow(2f, (int)(v >> 27) - 15 - 9);
        return ((v & 511) + (v >> 9 & 511) + (v >> 18 & 511)) * scale;
    }
}
