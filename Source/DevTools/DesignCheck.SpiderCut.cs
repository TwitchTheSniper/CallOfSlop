using System.Diagnostics;
using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --spider-cut [--net [--sting|--shells]]</c>: a Spider's cut in the design (GameSpiderCutter.cs, ShellCutter.cs, DesignParts.Cuts.cs),
    /// headless: a spot on its skin over a room found, the layers the cut goes through, the hole cut through them (meshes, hulls and boxes; a
    /// ray down its middle passes, one beside it is stopped), the kerf's leak and the hole's venting in vacuum, the cables behind it, the
    /// records through a save, and the crawl's legs walked. <c>--net</c> then plays it on a real host with a joined client: the client's
    /// Spider on the hull holds Fire (the cut's work 20 times faster), the plug goes, it crawls in through the hole and out again, and both
    /// sides' records, parts and feet are compared (<c>--punch</c>: with the Punch Ram on its back). <c>--trace</c> names every spot tried.
    /// </summary>
    private static void SpiderCutCheck(Run run)
    {
        var c = run.Body;
        var world = run.World;
        _cutTrace = run.Has("--trace");
        if (c.RoomAir is not { } R)
        {
            run.Fail("the body has no compartments");
            return;
        }
        DesignAirLeaks.Wait(R.L);
        if (FindCutSpot(world, c, roof: false, out var at, out var n, out var up, out var room) is not { } layersText)
        {
            run.Fail("no spot on its skin with a room behind it that a cut goes through");
            return;
        }
        Console.WriteLine($"[cut] a cut in a room's wall from the space inside the hull, at {at:0.00} (normal {n:0.00}) into {R.L.Rooms[room].Name} ({R.L.Rooms[room].Volume:0.0} m3): {layersText}");
        Span<ShellCutter.Layer> layers = stackalloc ShellCutter.Layer[8];
        var count = ShellCutter.Layers(c, at, n, up, layers, out var depth, out _);
        var slow = 0f;
        for (var i = 0; i < count; i++)
            slow += 1f / layers[i].Rate;
        var rate = 1f / slow;
        Console.WriteLine($"[cut]   {count} layer(s), {depth * 100:0.0} cm deep, {rate:0.0} mm/s: anchor {ShellCutter.AnchorSeconds:0} s, pierce {ShellCutter.PierceSeconds * ShellCutter.PlainRate / rate:0.0} s, ring {ShellCutter.PathMm / rate:0} s (the punch: {ShellCutter.PathMm / ShellCutter.BlowMm * ShellCutter.BlowSeconds * (rate >= ShellCutter.PlainRate - 0.1f ? 1 : rate >= 11.9f ? 2 : 4):0} s)");
        var (ci, co) = ShellCutter.Comps(c, at, n, depth);
        if (ci != room || co >= 0)
            run.Fail($"the cut's compartments: behind {ci}, in front {co} (want {room} and outside)");
        // The kerf's leak, then the hole: in space, someone aboard (stepped as near).
        ShipRooms.TestOutside = 0;
        (world.PlayerSpots[0], world.PlayerSpotCount) = (c.WorldCom, 1);
        try
        {
            for (var s = 0; s < 3 * World.TickRate; s++)
                world.Step(World.Query, World.TickDt);
            var before = R.Pressure(room);
            var rec = new SpiderCut { At = at, N = n, Up = up, Depth = depth, Rate = rate, Pierce = 1, Ring = ShellCutter.PathMm, CompIn = ci, CompOut = co };
            rec.Kerf = ShellCutter.PierceArea + ShellCutter.PathMm / 1000f * ShellCutter.KerfWide;
            var idx = ShellCutter.Add(c, rec);
            ShipRooms.Wake(c);
            for (var s = 0; s < 5 * World.TickRate; s++)
                world.Step(World.Query, World.TickDt);
            var kerfed = R.Pressure(room);
            Console.WriteLine($"[cut] the full kerf ({rec.Kerf * 1e4:0} cm2) for 5 s: {R.L.Rooms[room].Name} {before:0.000} -> {kerfed:0.000} atm (its life support filling {R.Filling:0.000} kg/s)");
            if (kerfed >= before - 1e-4f && R.Filling <= 0)
                run.Fail("the kerf leaked nothing");
            // The ring closed: the hole through every layer.
            ref var k = ref c.SpiderCuts![idx];
            var netBefore = c.NetState?.Cuts ?? 0;
            var cutMs = DesignParts.CutMs;
            var made = DesignParts.CutsMade;
            var t0 = Stopwatch.GetTimestamp();
            if (ShellCutter.CutThrough(world, c, ref k, out var cut) is { } refused)
                run.Fail($"the hole was refused at the end: {refused}");
            var throughMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            k.Flags |= SpiderCut.Open;
            k.Kerf = ShellCutter.HoleArea;
            ShipRooms.Wake(c);
            var p0 = R.Pressure(room);
            var half = -1f;
            for (var s = 0; s < 20 * World.TickRate && half < 0; s++)
            {
                world.Step(World.Query, World.TickDt);
                if (R.Pressure(room) <= p0 * 0.5f)
                    half = (s + 1) * World.TickDt;
            }
            Console.WriteLine($"[cut] through: {cut} layer(s) cut at once in {throughMs:0.0} ms ({DesignParts.CutsMade - made} cut variant(s), {DesignParts.CutMs - cutMs:0.0} ms of it; the first pays the JIT); "
                + $"{R.L.Rooms[room].Name} {p0:0.00} atm -> half in {(half < 0 ? "more than 20" : half.ToString("0.0"))} s; cables cut {netBefore} -> {c.NetState?.Cuts ?? 0} runs");
            if (half < 0)
                run.Fail("the hole didn't vent its room to half in 20 s");
            if (c.Dirty)
                c.Rebuild();
            for (var i = 0; i < count; i++)
            {
                var d = c.DefOf(layers[i].Part);
                var cutOk = layers[i].Glass ? c.Parts[layers[i].Part].Broken : DesignParts.IsDesign(d) ? DesignParts.IsCut(d) : HullHoles.HolesOf(d).Length > 0;
                Console.WriteLine($"[cut]   layer {i}: part {layers[i].Part} {(DesignParts.IsDesign(d) ? DesignParts.CutShown(d) : d.Name)}, {layers[i].Near - ShellCutter.Before:0.000}..{layers[i].Far - ShellCutter.Before:0.000} m, {layers[i].Rate:0} mm/s: {(cutOk ? "cut" : "NOT CUT")}");
                if (!cutOk)
                    run.Fail($"layer {i} (part {layers[i].Part}) wasn't cut");
            }
            // A cut's cost warm (the first above paid the JIT): the same layer cut again beside the hole, three times.
            {
                var d0 = c.DefOf(layers[0].Part);
                var tw = Stopwatch.GetTimestamp();
                var tries = 0;
                for (var j = 1; j <= 3; j++)
                    if (DesignParts.IsDesign(d0) && DesignParts.WithCut(d0, ShellCutter.HoleIn(c, layers[0].Part, at + up * (0.5f * j), n, up, ShellCutter.Before + depth + ShellCutter.Past)) != null)
                        tries++;
                Console.WriteLine($"[cut] a cut variant made warm: {(tries > 0 ? Stopwatch.GetElapsedTime(tw).TotalMilliseconds / tries : 0):0.0} ms ({tries} made; ConstructBores.Step cuts one a fifth of a second within its 2 ms budget, the first always)");
            }
            // A ray down the hole's middle goes through; one beside it, past its edge, is stopped by the skin.
            var nW = Vector3.Normalize(Vector3.Transform(n, c.Rot));
            var reach = 0.3f + depth + 0.05f;
            var through = !world.Raycast(c.ToWorld(at + n * 0.3f), -nW, reach, out var h1, only: c);
            var beside = world.Raycast(c.ToWorld(at + n * 0.3f + up * (ShellCutter.Half + 0.06f)), -nW, reach, out var h2, only: c);
            Console.WriteLine($"[cut] a ray down its middle: {(through ? "through" : $"stopped at {h1.Distance - 0.3f:0.000} m by part {h1.Part}")}; one 6 cm past its edge: {(beside ? $"stopped at {h2.Distance - 0.3f:0.000} m" : "THROUGH")}");
            if (!through)
                run.Fail("the hole is still solid down its middle");
            if (!beside)
                run.Fail("the skin beside the hole lets a ray through");
            // More holes in the same wall, half a metre apart, each planned as the game plans it: a layer that can't take one more (an
            // element's MaxCuts, its key past MaxRuntimeName) must be refused before any work, never after the ring; each planned one goes through.
            var shell = layers[0].Part;
            var more = 0;
            for (var j = 1; j <= 5; j++)
            {
                var spot = at + up * (0.45f * j * (j % 2 == 0 ? -1 : 1) * ((j + 1) / 2) / j);
                var m = ShellCutter.Layers(c, spot, n, up, layers, out var dj, out var wj);
                if (m == 0)
                {
                    Console.WriteLine($"[cut]   cut {j + 1} at {spot:0.00}: {wj ?? "nothing there"}");
                    continue;
                }
                var plan = new SpiderCut { At = spot, N = n, Up = up, Depth = dj, Rate = rate, Ring = ShellCutter.PathMm, Pierce = 1 };
                string? no = null;
                for (var i = 0; i < m && no == null; i++)
                    if (!layers[i].Glass)
                        no = ShellCutter.KeyRefusal(c, layers[i].Part, plan);
                var holesNow = DesignParts.CutsOf(c.DefOf(shell)).Length;
                if (no != null)
                {
                    Console.WriteLine($"[cut]   cut {j + 1} in the same wall ({holesNow} holes in it): refused at the start: {no}");
                    if (holesNow < DesignParts.MaxCuts && !no.Contains("name"))
                        run.Fail($"cut {j + 1} refused with the wall at {holesNow} holes: {no}");
                    continue;
                }
                if (ShellCutter.CutThrough(world, c, ref plan, out _) is { } late)
                {
                    run.Fail($"cut {j + 1} passed its start but was refused at the end: {late}");
                    continue;
                }
                plan.Flags = SpiderCut.Open;
                plan.Kerf = ShellCutter.HoleArea;
                if (ShellCutter.Add(c, plan) < 0)
                    run.Fail("no room for a record");
                more++;
                Console.WriteLine($"[cut]   cut {j + 1} in the same wall: through ({DesignParts.CutsOf(c.DefOf(shell)).Length} holes in it now, its key {c.DefOf(shell).Name.Length} of {ConstructParts.MaxRuntimeName} characters), clear {ShellCutter.Through(world, c, plan)}");
            }
            if (c.Dirty)
                c.Rebuild();
            // The meshes with the holes in (--cut-gaps): the gaps check on the cut elements against the whole ones.
            if (run.Has("--cut-gaps"))
            {
                var cutEls = run.Els.ToList();
                var swapped = 0;
                for (var i = 0; i < c.PartCount; i++)
                    if (DesignParts.IsCut(c.DefOf(i)) && DesignParts.ElementOfDef(c.DefOf(i)) is { } ce && cutEls.FindIndex(e => e.Id == ce.Id) is var ei and >= 0)
                        (cutEls[ei], swapped) = (ce, swapped + 1);
                var whole = new Run(run.Args);
                var holed = new Run(run.Args);
                Console.WriteLine("[cut] --cut-gaps: the whole design");
                Gaps(whole, ShipDesign.FromJson(run.Text), run.Els);
                Console.WriteLine($"[cut] --cut-gaps: with the {swapped} cut element(s)");
                Gaps(holed, ShipDesign.FromJson(run.Text), cutEls);
                Console.WriteLine($"[cut] --cut-gaps: findings whole {whole.Fails}, cut {holed.Fails}");
            }
            // The records through a save.
            var bytes = ShellCutter.SaveBytes(c);
            var saved = c.SpiderCuts[idx];
            c.SpiderCutCount = 0;
            ShellCutter.Load(c, bytes!);
            var back = c.SpiderCutCount > idx ? c.SpiderCuts[idx] : default;
            var same = back.At == saved.At && back.N == saved.N && back.Flags == saved.Flags && back.Ring == saved.Ring && back.Kerf == saved.Kerf && back.CompIn == saved.CompIn;
            Console.WriteLine($"[cut] the records through a save: {bytes!.Length} bytes, {(same ? "the same" : "CHANGED")}");
            if (!same)
                run.Fail("a cut record changed through a save");
            // The crawl's legs, walked as every machine walks them (ConstructRide.NextLeg).
            var fwd = up;
            var s0 = new MoveState { RideBody = c.Id, RideUp = n, RideLocal = at + n * 0.02f - fwd * ShellCutter.Ahead };
            ShellCutter.CrawlPath(c.SpiderCuts[idx], s0.RideLocal, fwd, out var mouth, out var mid, out var landing);
            ConstructRide.StartCrawl(ref s0, mouth, mid, landing);
            var ticks = 0;
            while (s0.RideClimb > 0 && ticks++ < 2000)
            {
                s0.RideLocal += (s0.RideClimbTo - s0.RideLocal) / s0.RideClimb;
                s0.RideClimb--;
                ConstructRide.NextLeg(ref s0);
            }
            var inRoom = R.L.CompAt(s0.RideLocal + s0.RideUp * 0.1f);
            Console.WriteLine($"[cut] the crawl: {ticks / (float)World.TickRate:0.0} s, ends at {s0.RideLocal:0.00} up {s0.RideUp:0.00} (into the hole {-n:0.00}), in {(inRoom >= 0 ? R.L.Rooms[inRoom].Name : "no room")}; ladder bits {s0.RideLadder}");
            if (Vector3.Dot(s0.RideUp, -n) < 0.99f || inRoom != room || s0.RideLadder != 0)
                run.Fail("the crawl didn't end on the room's side of the skin, feet on it");
        }
        finally
        {
            ShipRooms.TestOutside = null;
            world.PlayerSpotCount = 0;
        }
        if (run.Has("--net"))
            SpiderCutNet(run);
    }

    private static bool _cutTrace; // --trace: every spot tried

    /// <summary>
    /// A spot on <paramref name="c"/>'s skin over a room, to outside: down onto the roof over each room's boxes (<paramref name="roof"/>), or in
    /// from each side, the biggest rooms first. Returns its layers in a line, or null.
    /// </summary>
    private static string? FindCutSpot(ConstructWorld w, Construct c, bool roof, out Vector3 at, out Vector3 n, out Vector3 up, out int room)
    {
        (at, n, up, room) = (default, default, default, -1);
        if (c.RoomAir is not { } R)
            return null;
        Span<ShellCutter.Layer> layers = stackalloc ShellCutter.Layer[8];
        var order = Enumerable.Range(0, R.L.Rooms.Length).Where(k => !R.L.Rooms[k].NoShell && R.L.Rooms[k].Volume >= 4).OrderByDescending(k => R.L.Rooms[k].Volume);
        var size = (c.LocalMax - c.LocalMin).Length() + 4;
        foreach (var k in order)
            foreach (var (bmin, bmax, _) in R.L.Rooms[k].Boxes)
            {
                var mid = (bmin + bmax) * 0.5f;
                ReadOnlySpan<Vector3> ways = roof ? [Vector3.UnitY] : [Vector3.UnitY, Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ];
                foreach (var dir in ways)
                {
                    // (the roof: from over the whole body; a room's wall: from half a metre off its box, in the space between the rooms and the hull)
                    var half = (bmax - bmin) * 0.5f;
                    var from = roof ? mid + dir * size : mid + dir * (MathF.Abs(Vector3.Dot(half, dir)) + 0.5f);
                    if (!roof && R.L.CompAt(from) >= 0)
                        continue;
                    if (!w.Raycast(c.ToWorld(from), -Vector3.Transform(dir, c.Rot), roof ? size * 2 : 0.6f, out var hit, only: c) || hit.Body != c)
                        continue;
                    var hn = Vector3.Normalize(Vector3.Transform(hit.Normal, Quaternion.Conjugate(c.Rot)));
                    if (Vector3.Dot(hn, dir) < 0.95f)
                        continue;
                    var p = c.ToLocal(hit.Point);
                    var u = MathF.Abs(hn.Y) < 0.9f ? Vector3.Normalize(Vector3.UnitY - hn * hn.Y) : Vector3.Normalize(Vector3.UnitX - hn * hn.X);
                    var m = ShellCutter.Layers(c, p, hn, u, layers, out var depth, out var why);
                    var (ci2, co2) = ShellCutter.Comps(c, p, hn, depth);
                    if (_cutTrace)
                    {
                        var dw = -Vector3.Transform(dir, c.Rot);
                        var next = w.Raycast(hit.Point + dw * 0.02f, dw, 3f, out var h2, only: c) ? $"then part {h2.Part} {DesignParts.ShownName(c.DefOf(h2.Part))}{(c.DefOf(h2.Part).AirShell ? " (shell)" : "")} at {h2.Distance + 0.02f:0.00} m" : "then nothing";
                        Console.WriteLine($"[cut]   try {R.L.Rooms[k].Name} from {dir}: part {hit.Part} {DesignParts.ShownName(c.DefOf(hit.Part))}, {m} layer(s) {depth:0.00} m, comps {ci2}/{co2} ({why}); {next}; room box {bmin:0.0}..{bmax:0.0}, hit {c.ToLocal(hit.Point):0.00}");
                    }
                    if (m == 0 || !roof && (co2 >= 0 || ci2 != k) || roof && depth > 0.15f)
                        continue;
                    (at, n, up, room) = (p, hn, u, k);
                    var text = "";
                    for (var i = 0; i < m; i++)
                        text += (i > 0 ? ", " : "") + DesignParts.ShownName(c.DefOf(layers[i].Part)) + (c.DefOf(layers[i].Part).AirShell ? " (room shell)" : "");
                    return text;
                }
            }
        return null;
    }

    /// <summary><c>--spider-cut --net</c>: the cut played on a real host with a joined client (see <see cref="SpiderCutCheck"/>).</summary>
    private static void SpiderCutNet(Run run)
    {
        const ushort port = 26617;
        var clock = Stopwatch.StartNew();
        var now = 0.0;
        void Pump(Game s, Game cl, double seconds, Func<bool>? until = null)
        {
            var end = clock.Elapsed.TotalSeconds + seconds;
            while (clock.Elapsed.TotalSeconds < end)
            {
                var t = clock.Elapsed.TotalSeconds;
                var dt = Math.Clamp(t - now, 0.001, 0.1);
                now = t;
                s.Update(now, dt);
                cl.Update(now, dt);
                if (until?.Invoke() == true)
                    return;
                Thread.Sleep(2);
            }
        }
        var saves = Path.Combine(Path.GetTempPath(), $"CallOfSlop-spider-cut-{Environment.ProcessId}");
        SavePaths.UseFolder(saves, "spider cut check");
        var yard = Maps.Find("Proving Ground") ?? World.Map;
        using var server = new Game(NetPeer.Host(port, 4), new Audio(), "Host", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id, bots: 0, mapId: (byte)Array.IndexOf(Maps.All, yard)) { MapVoteEnabled = false };
        server.Mode = GameMode.Sandbox;
        using var a = new Game(NetPeer.Join("127.0.0.1", port), new Audio(), "Client", Weapons.DefaultPrimary.Id, Weapons.DefaultSecondary.Id);
        Pump(server, a, 1.5);
        for (var wait = 0; wait < 40 && server.Phase != MatchPhase.Playing; wait++)
            Pump(server, a, 0.25);
        Pump(server, a, 0.5);
        if (a.LocalId == byte.MaxValue || !server.Players.TryGetValue(a.LocalId, out var sp))
        {
            run.Fail("--net: the client didn't join");
            return;
        }
        if (!sp.Alive)
            server.SelfTestRespawn(sp, now);
        var w = server.Constructs;
        var ship = ConstructBuild.BuildOnGround(w, DesignParts.BlueprintOf(run.Hash, "spider cut check"), ConstructWorld.Ground(World.Query, sp.Position.X + 40, sp.Position.Z), 0, out var bwhy);
        var shellDef = ConstructParts.Find("Spider Shell");
        var chairDef = ConstructParts.Find("Shell Control Chair");
        if (ship == null || shellDef == null || chairDef == null)
        {
            run.Fail($"--net: no ship ({bwhy}), Spider Shell or Shell Control Chair");
            return;
        }
        ship.Rebuild();
        Construct Put(ConstructPartDef d, Vector3 off)
        {
            var b = w.Create(ConstructWorld.Ground(World.Query, sp.Position.X + off.X, sp.Position.Z + off.Z), Quaternion.Identity)!;
            w.AddPart(b, d, Vector3.Zero, 0);
            b.Frozen = true;
            b.Rebuild();
            w.StructureDirty.Add(b.Id);
            return b;
        }
        Put(shellDef, new Vector3(-3, 0, 2));
        var chair = Put(chairDef, new Vector3(1.2f, 0, 0));
        Pump(server, a, 2.5);
        a.SandboxSend(CActKind.Use, body: chair.Id, part: 0);
        for (var wait = 0; wait < 20 && !(sp.InShell && a.Local is { InShell: true }); wait++)
            Pump(server, a, 0.25);
        if (run.Has("--punch") && sp.InShell && a.Local is { InShell: true } pm && Array.FindIndex(ShellFrames.Modules, m => m.Kind == ShellModuleKind.Punch) is var pi and >= 0)
        {
            // (--punch: the Punch Ram on its back in place of the laser, as a Shell Gantry fits it; set on both sides, this check's shortcut)
            (sp.ShellMods[1], pm.ShellMods[1]) = ((byte)(pi + 1), (byte)(pi + 1));
            ShellFrames.Refit(sp);
            ShellFrames.Refit(pm);
        }
        if (!sp.InShell || Game.CutterOf(sp) is not { } mod || a.Local is not { } me)
        {
            run.Fail($"--net: the client didn't wake in a Spider with a cutter (in shell {sp.InShell}, notice \"{a.SandboxNotice}\")");
            return;
        }
        DesignAirLeaks.Wait(ship.RoomAir!.L);
        if (FindCutSpot(w, ship, roof: true, out var at, out var n, out var up, out var room) is not { } layersText)
        {
            run.Fail("--net: no roof over a room to cut");
            return;
        }
        // The Spider set down on the roof 0.41 m short of the spot, facing it (along the square's up); the punch over it.
        var feet = at - up * (mod.Kind == ShellModuleKind.Punch ? 0 : ShellCutter.Ahead);
        sp.Teleport(ship.ToWorld(feet + n * 0.15f));
        var fW = Vector3.Transform(up, ship.Rot);
        a.LookYaw = MathF.Atan2(fW.X, -fW.Z);
        a.LookPitch = -0.3f;
        Pump(server, a, 2.5, () => sp.Sim.RideBody == ship.Id && sp.Sim.Grounded && me.Sim.RideBody == ship.Id);
        Pump(server, a, 0.5);
        Console.WriteLine($"[cut] --net: client {a.LocalId} in the Spider ({mod.Name}) on body {sp.Sim.RideBody} (the ship {ship.Id}) at {sp.Sim.RideLocal:0.00}, the spot {at:0.00} on the roof over {ship.RoomAir.L.Rooms[room].Name}: {layersText}");
        if (sp.Sim.RideBody != ship.Id)
        {
            run.Fail("--net: the Spider isn't on the ship's roof");
            return;
        }
        if (run.Has("--shells"))
        {
            NetShellsNet(run, server, a, ship, (x, y, sec, until) => Pump(x, y, sec, until));
            return;
        }
        if (run.Has("--sting"))
        {
            SpiderStingNet(run, server, a, sp, ship, (x, y, sec) => Pump(x, y, sec));
            return;
        }
        Game.SpiderCutPace = 20f;
        var cs = a.Constructs.Get(ship.Id);
        Console.WriteLine($"[cut] --net: the client's hands: {a.SandboxHands.Hand(me.Id).Tool}; the trigger is the cutter's: {a.SpiderCutReady}");
        if (!a.SpiderCutReady)
            run.Fail("--net: the client's trigger isn't the cutter's");
        try
        {
            var t0 = clock.Elapsed.TotalSeconds;
            var steps = 0;
            var lastShown = -1;
            Pump(server, a, 30, () =>
            {
                a.UpdateTrigger(now, true, false); // (Fire held, as Program hands it to the game)
                if (ship.SpiderCutCount > 0 && ship.SpiderCuts![0] is var hk && (int)(hk.Progress * 4) != lastShown)
                {
                    lastShown = (int)(hk.Progress * 4);
                    steps++;
                    Console.WriteLine($"[cut]   host {hk.Progress * 100:0}% (flags {hk.Flags}, heat {hk.Heat}); client {(cs is { SpiderCutCount: > 0 } ? $"{cs.SpiderCuts![0].Progress * 100:0}% flags {cs.SpiderCuts[0].Flags}" : "no record")}; client HUD notice \"{a.SandboxNotice}\"");
                }
                return ship.SpiderCutCount > 0 && ship.SpiderCuts![0].Has(SpiderCut.Open) && cs is { SpiderCutCount: > 0 } && cs.SpiderCuts![0].Has(SpiderCut.Open);
            });
            a.UpdateTrigger(now, false, false);
            Pump(server, a, 1.0);
            if (ship.SpiderCutCount == 0 || !ship.SpiderCuts![0].Has(SpiderCut.Open))
            {
                run.Fail($"--net: the cut didn't open in 30 s ({(ship.SpiderCutCount > 0 ? $"{ship.SpiderCuts![0].Progress * 100:0}%" : "no record")}; the client's notice \"{a.SandboxNotice}\")");
                return;
            }
            var hrec = ship.SpiderCuts[0];
            Console.WriteLine($"[cut] --net: open after {clock.Elapsed.TotalSeconds - t0:0.0} s at 20x ({(clock.Elapsed.TotalSeconds - t0) * 20:0} s in play); the client's copy: {(cs is { SpiderCutCount: > 0 } ? cs.SpiderCuts![0].Has(SpiderCut.Open) ? "open" : "NOT OPEN" : "NONE")}, {ShellCutter.Seen} messages read");
            if (cs is not { SpiderCutCount: > 0 } || !cs.SpiderCuts![0].Has(SpiderCut.Open) || Vector3.Distance(cs.SpiderCuts[0].At, hrec.At) > 0.01f)
                run.Fail("--net: the client's record isn't the host's");
            // The parts cut on both sides (the client's from the structure the host sent).
            Span<ShellCutter.Layer> layers = stackalloc ShellCutter.Layer[8];
            var cutParts = 0;
            var sameParts = 0;
            for (var i = 0; i < ship.PartCount; i++)
                if (DesignParts.IsCut(ship.DefOf(i)))
                {
                    cutParts++;
                    if (cs != null && i < cs.PartCount && cs.DefOf(i).Name == ship.DefOf(i).Name)
                        sameParts++;
                }
            Console.WriteLine($"[cut] --net: {cutParts} part(s) cut on the host, {sameParts} the same on the client");
            if (cutParts == 0 || sameParts != cutParts)
                run.Fail("--net: the hole's parts aren't cut on both sides");
            // In through it, and out again.
            foreach (var way in new[] { "in", "out" })
            {
                var pressed = a.SpiderCrawlPress();
                int crawlTicks = 0, off = 0;
                var worst = 0f;
                Pump(server, a, 6, () =>
                {
                    if ((sp.Sim.RideLadder & ConstructRide.LadderCrawl) != 0)
                    {
                        crawlTicks++;
                        if (me.Sim.RideBody == sp.Sim.RideBody)
                        {
                            var d = Vector3.Distance(me.Sim.RideLocal, sp.Sim.RideLocal);
                            worst = MathF.Max(worst, d);
                            if (d > 0.1f)
                                off++;
                        }
                    }
                    return crawlTicks > 0 && sp.Sim.RideClimb == 0 && (sp.Sim.RideLadder & ConstructRide.LadderCrawl) == 0;
                });
                Pump(server, a, 1.0);
                var inside = Vector3.Dot(sp.Sim.RideLocal - hrec.At, hrec.N) < 0;
                var comp = ship.RoomAir.L.CompAt(sp.Sim.RideLocal + Vector3.Normalize(sp.Sim.RideUp) * 0.1f);
                Console.WriteLine($"[cut] --net: crawl {way} (F sent: {pressed}): {crawlTicks} host frames crawling, the client over 10 cm off the host's feet {off} times (worst {worst:0.00} m); "
                    + $"host at {sp.Sim.RideLocal:0.00} up {sp.Sim.RideUp:0.00} {(inside ? "inside" : "outside")} ({(comp >= 0 ? ship.RoomAir.L.Rooms[comp].Name : "no room")}), client at {me.Sim.RideLocal:0.00}; notice \"{a.SandboxNotice}\"");
                if (!pressed || crawlTicks == 0 || inside != (way == "in") || Vector3.Distance(me.Sim.RideLocal, sp.Sim.RideLocal) > 0.15f)
                    run.Fail($"--net: the crawl {way} didn't take the Spider {way} on both sides");
            }
        }
        finally
        {
            Game.SpiderCutPace = 1f;
            try
            {
                Directory.Delete(saves, true);
            }
            catch (IOException)
            {
            }
        }
    }
}
