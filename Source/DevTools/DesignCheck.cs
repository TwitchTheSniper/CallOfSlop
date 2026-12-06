using System.Diagnostics;
using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--design-check [NAME|FILE] [--seconds S] [--write-shipped]</c>: a ship design as a body, headless (DesignParts.cs). The design (a shipped
/// one by name, a file, or the New Horizon template) is made into its elements and built as the held spawn builds it, set down on the ground and
/// stepped for S seconds (default 6): what it came to, how long each stage took, where it settled and what a world step of it costs; then its
/// design through the wire and a save. <c>--eject</c>: every fitted module ejected after the drop (the checks after it see the body without them). <c>--write-shipped</c> writes the designer's templates into Constructs/Designs (the shipped designs).
/// Exit code: the failures.
/// <para>
/// One partial class, a file a part of the check: this one reads the design, builds, drops and round-trips it; DesignCheck.Walk.cs
/// (<c>--walk</c>: a player through its rooms and doorways), DesignCheck.Doors.cs (<c>--doors</c>), DesignCheck.Systems.cs (<c>--systems</c>)
/// and DesignCheck.Flight.cs (the flight check and the sortie from the helm, unless <c>--no-fly</c>) each take the built body in a
/// <see cref="Run"/> and add their failures to it. <c>--fingerprint</c> prints only what the elements and the body came to (the hashes below), for a before and after.
/// </para>
/// </summary>
public static partial class DesignCheck
{
    /// <summary>One check's run: its arguments, the built body and what it came to, and the failures so far.</summary>
    private sealed class Run(string[] args)
    {
        public readonly string[] Args = args;
        public int Fails;
        public string Hash = "", Text = "";
        public ConstructWorld World = null!;
        public Construct Body = null!;
        public IReadOnlyList<DesignParts.Element> Els = [];
        public string? Blueprint; // (a player blueprint of the body, or null when it couldn't be made)
        public Vector3 Ground;

        public void Fail(string why)
        {
            Fails++;
            Console.WriteLine("[design] FAIL " + why);
        }

        public bool Has(string flag) => Args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Where a module socket's room is and what is in it (its bounds, in the body's rest frame), for moving the one or the other.</summary>
    /// <summary>
    /// Each fitted module drawn straight out of its socket (Sean, 2026-12-04: thrusters caught on the inner skin): its bounds swept out along
    /// the socket's face from where it sits to a metre past its length, a little in from its sides, against every other part's boxes and a
    /// design element's hulls. Logs what it would catch on.
    /// </summary>
    private static void PullOut(Construct c)
    {
        var of = c.ModuleOf;
        if (of == null)
            return;
        foreach (var s in c.ModSockets)
        {
            if (s.Module < 0)
                continue;
            ModuleSockets.PlateRest(c, s.Plate, out var pr, out _, out _);
            var m = c.Modules[s.Module];
            var n = Rot24.Apply(pr, Vector3.UnitY);
            var len = Vector3.Dot(m.Max - m.Min, Vector3.Abs(n)) + 1f;
            var shrink = new Vector3(0.03f);
            Vector3 lo = m.Min + shrink, hi = m.Max - shrink;
            var go = n * len;
            lo = Vector3.Min(lo, lo + go);
            hi = Vector3.Max(hi, hi + go);
            var hits = new List<string>();
            for (var j = 0; j < c.PartCount && hits.Count < 6; j++)
            {
                if (j == s.Plate || of[j] == s.Module)
                    continue;
                var d = c.DefOf(j);
                if (d.IsNamedRuntime && d.MassOnly && DesignParts.IsDesign(d))
                    continue;
                ref var p = ref c.Parts[j];
                if (d.IsNamedRuntime && d.Hulls is { Length: > 0 } && d.HullCovers is { Length: > 0 } && DesignParts.IsDesign(d))
                {
                    foreach (var hl in d.Hulls)
                    {
                        hl.Bounds(out var mn, out var mx);
                        var oc = p.Pos + Rot24.Apply(p.Rot, (mn + mx) * 0.5f);
                        var oh = Rot24.ApplyHalf(p.Rot, (mx - mn) * 0.5f);
                        ModuleSockets.SegToFrame(c, s.Tilt, p.Seg, ref oc, ref oh); // (the socket's frame: a plate turned onto the skin is in its own)
                        if (oc.X - oh.X < hi.X && oc.X + oh.X > lo.X && oc.Y - oh.Y < hi.Y && oc.Y + oh.Y > lo.Y && oc.Z - oh.Z < hi.Z && oc.Z + oh.Z > lo.Z
                            && (c.Parts[j].Seg != 0 || HullMeetsBox(hl, p.Pos, p.Rot, lo, hi))
                            && (!s.Round || ModuleSockets.HullInCylinder(c, j, hl, lo, hi, n, s.Tilt))) // (a round module's path is its cylinder, not its square box: a shroud round it stands in the corners)
                        {
                            hits.Add($"{d.Name} hull {oc - oh:0.00} .. {oc + oh:0.00}");
                            break;
                        }
                    }
                    continue;
                }
                for (var k = 0; k < d.SolidBoxes; k++)
                {
                    c.BoxOf(j, k, out var oc, out var oh);
                    ModuleSockets.SegToFrame(c, s.Tilt, p.Seg, ref oc, ref oh); // (the socket's frame: a plate turned onto the skin is in its own)
                    if (oc.X - oh.X < hi.X && oc.X + oh.X > lo.X && oc.Y - oh.Y < hi.Y && oc.Y + oh.Y > lo.Y && oc.Z - oh.Z < hi.Z && oc.Z + oh.Z > lo.Z)
                    {
                        hits.Add($"{d.Name} box {oc - oh:0.00} .. {oc + oh:0.00}");
                        break;
                    }
                }
            }
            Console.WriteLine($"[design] pull-out: module {s.Module} ({m.Min:0.00} .. {m.Max:0.00}) out along {n:0}: " + (hits.Count == 0 ? "clear" : "catches on " + string.Join("; ", hits)));
        }
    }

    /// <summary>
    /// <c>--eject</c>: every fitted module ejected by its socket at once (as its eject button does: ModuleGuide), the world stepped until
    /// their guides hold them out, and how far each came out along its face against how far it had to (ModuleGuide.ClearOut).
    /// </summary>
    private static void Eject(ConstructWorld world, Construct c, Run? refit = null)
    {
        var edits = new ConstructEdits();
        if (refit != null)
        {
            // --refit: one module at a time, as a player does it: ejected, taken in the gun where it hovers, and put back.
            for (var si = 0; si < c.ModSockets.Length; si++)
            {
                if (c.Dirty)
                    c.Rebuild();
                if (c.ModSockets[si].Module < 0)
                    continue;
                var name = c.DefOf(c.ModSockets[si].Plate).Name;
                if (edits.ModuleEject(world, 255, c, si) is { } why)
                {
                    Console.WriteLine($"[design] eject: {name}: {why}");
                    continue;
                }
                var body = world.Get(ushort.Parse(edits.Done[^1][(edits.Done[^1].LastIndexOf("-> ") + 3)..]))!;
                for (var t = 0; t < 12 * World.TickRate && body.GrabbedBy == ModuleGuide.Holder && !ModuleGuide.Takeable(world, body); t++)
                {
                    ModuleGuide.Step(world, edits);
                    world.Step(World.Query, World.TickDt);
                }
                Refit(world, c, edits, si, body, body.ToWorld(body.Com), name, refit);
            }
            return;
        }
        var outs = new List<(Construct Body, Vector3 From, Vector3 N, float Need, string Name)>();
        var sockets = new List<int>();
        for (var si = 0; si < c.ModSockets.Length; si++)
        {
            if (c.Dirty)
                c.Rebuild();
            var s = c.ModSockets[si];
            if (s.Module < 0)
                continue;
            ModuleSockets.PlateRest(c, s.Plate, out var pr, out _, out _);
            var nl = c.DirToRest(s.Tilt, Rot24.Apply(pr, Vector3.UnitY)); // (the ship's frame: a tilted plate's normal turned out of its own)
            var n = Vector3.Normalize(Vector3.Transform(nl, c.Rot));
            var name = c.DefOf(s.Plate).Name;
            if (edits.ModuleEject(world, 255, c, si) is { } why)
            {
                Console.WriteLine($"[design] eject: {name}: {why}");
                continue;
            }
            var body = world.Get(ushort.Parse(edits.Done[^1][(edits.Done[^1].LastIndexOf("-> ") + 3)..]))!;
            var plug = ConstructEdits.RootPlug(body);
            var need = 0f;
            if (ConstructEdits.SeatPose(c, s, body, plug, out _, out _, out var rot, out var pos) == null)
                need = ModuleGuide.ClearOut(c, s, body, rot, pos, n);
            outs.Add((body, c.ToLocal(body.ToWorld(body.Com)), nl, need, name));
            sockets.Add(si);
        }
        var most = outs.Count == 0 ? 0 : outs.Max(o => o.Need);
        for (var t = 0; t < (int)((most + ModuleGuide.EjectClear) / ModuleGuide.EjectSpeed * World.TickRate) + World.TickRate; t++)
        {
            ModuleGuide.Step(world, edits);
            world.Step(World.Query, World.TickDt);
        }
        foreach (var (body, from, n, need, name) in outs)
        {
            var moved = Vector3.Dot(c.ToLocal(body.ToWorld(body.Com)) - from, n); // (in the ship's frame: it may move while it steps)
            Console.WriteLine($"[design] eject: {name}: out {moved:0.00} m along its face, {need:0.00} m to clear it: {(moved >= need ? "clear" : "STILL IN")}");
        }
    }

    /// <summary>
    /// <c>--refit</c> (after <c>--eject</c>; Sean, 2026-12-06: engine modules caught on the socket's plate and wouldn't go back in): a
    /// player takes the ejected module in the physics gun where it hovers, out of its socket, and holds it still beside its mouth; the
    /// socket's pull should catch it and draw it back onto its seat (ModuleGuide.PullIn) within a few seconds.
    /// </summary>
    private static void Refit(ConstructWorld world, Construct c, ConstructEdits hands, int si, Construct body, Vector3 held, string name, Run run)
    {
        const byte player = 0;
        hands.Hand(player).Tool = ConstructTool.PhysicsGun;
        var n = Vector3.Normalize(held - c.WorldCom);
        var side = Vector3.Cross(n, Vector3.UnitY);
        side = side.LengthSquared() < 1e-4f ? Vector3.UnitX : Vector3.Normalize(side);
        var eye = held + side * 4f;
        var d = Vector3.Normalize(held - eye);
        var yaw = MathF.Atan2(d.X, -d.Z);
        if (hands.Grab(world, player, eye, yaw, body.Id, body.Com) is { } why)
        {
            run.Fail($"refit: {name}: the gun can't take the ejected module: {why}");
            return;
        }
        hands.SteerGrab(player, 4f, hands.Hand(player).GrabRel); // (held where it hovered after its eject, 4 m from the eye)
        var t = 0;
        for (; t < 10 * World.TickRate && c.ModSockets[si].Module < 0; t++)
        {
            hands.GrabTick(world, player, eye, d, yaw);
            ModuleGuide.PlayerTick(world, hands, player, eye, d, yaw);
            ModuleGuide.Step(world, hands);
            world.Step(World.Query, World.TickDt);
            if (c.Dirty)
                c.Rebuild();
        }
        var back = c.ModSockets[si].Module >= 0;
        foreach (var (who, said) in hands.Notices)
            if (who == player)
                Console.WriteLine($"[design] refit:   the player was told \"{said}\"");
        hands.Notices.Clear();
        Console.WriteLine($"[design] refit: {name}: held beside its mouth, {(back ? $"drawn back onto its seat in {t / (float)World.TickRate:0.0} s" : $"NOT CAUGHT in 10 s (caught {body.ModCatch:0.00})")}");
        if (!back)
        {
            if (c.Dirty)
                c.Rebuild();
            var s = c.ModSockets[si];
            var plug = ConstructEdits.RootPlug(body);
            body.SocketAt(plug, body.DefOf(plug).ModSocket, out var pat, out _);
            ModuleSockets.PlateRest(c, s.Plate, out var pr, out var faceAt, out _);
            var face = ModuleSockets.FrameToWorld(c, s.Plate, faceAt);
            var fn = Vector3.Normalize(ModuleSockets.FrameDirToWorld(c, s.Plate, Rot24.Apply(pr, Vector3.UnitY)));
            var seatWhy = ConstructEdits.SeatPose(c, s, body, plug, out _, out _, out var rot, out var pos);
            var clear = seatWhy == null ? ModuleGuide.ClearOut(c, s, body, rot, pos, fn) : 0;
            var fit = seatWhy ?? ModuleSockets.FitRefusal(c, si, body, ModuleSockets.ModuleOfPart(body, plug), rot, pos, byHand: true, world.Creative, lift: hands.LiftOf(player, world.Creative)) ?? "fits";
            var plugAt = body.ToWorld(pat);
            Console.WriteLine($"[design] refit:   plug {Vector3.Distance(plugAt, face):0.00} m from the face ({Vector3.Dot(plugAt - face, fn):0.00} out), {Vector3.Distance(plugAt, face + fn * (clear - s.Seat + ModuleGuide.Approach)):0.00} m from the mouth (clear {clear:0.00}); grabbed by {body.GrabbedBy}, in use {s.InTheWay}; {fit}");
            run.Fail($"refit: {name}: the socket's pull didn't draw the module back in");
            hands.GrabLeave(world, player);
        }
    }

    /// <summary>Does hull <paramref name="hl"/>, placed at <paramref name="at"/> turned <paramref name="rot"/>, meet the box (separating axes: the box's and the hull's faces)?</summary>
    private static bool HullMeetsBox(ConvexHull hl, Vector3 at, byte rot, Vector3 lo, Vector3 hi)
    {
        Span<Vector3> axes = stackalloc Vector3[3 + Math.Min(hl.N.Length, ConvexHull.MaxFaces)];
        (axes[0], axes[1], axes[2]) = (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        for (var k = 3; k < axes.Length; k++)
            axes[k] = Rot24.Apply(rot, hl.N[k - 3]);
        var mid = (lo + hi) * 0.5f;
        var half = (hi - lo) * 0.5f;
        foreach (var ax in axes)
        {
            float a = float.MaxValue, b = float.MinValue;
            foreach (var v in hl.V)
            {
                var x = Vector3.Dot(at + Rot24.Apply(rot, v), ax);
                (a, b) = (MathF.Min(a, x), MathF.Max(b, x));
            }
            var m = Vector3.Dot(mid, ax);
            var r = MathF.Abs(ax.X) * half.X + MathF.Abs(ax.Y) * half.Y + MathF.Abs(ax.Z) * half.Z;
            if (b <= m - r + 0.005f || a >= m + r - 0.005f)
                return false;
        }
        return true;
    }

    /// <summary>How far a fitted module's parts' middles stand out of its plate's face and in behind it (m, along the face's normal).</summary>
    private static string ModuleReach(Construct c, in CModSocket ms)
    {
        ModuleSockets.PlateRest(c, ms.Plate, out var pr, out var at, out _);
        var face = ModuleSockets.FrameToWorld(c, ms.Plate, at);
        var n = Vector3.Normalize(ModuleSockets.FrameDirToWorld(c, ms.Plate, Rot24.Apply(pr, Vector3.UnitY)));
        float lo = float.MaxValue, hi = float.MinValue;
        for (var i = 0; i < c.PartCount; i++)
            if (ModuleSockets.ModuleOfPart(c, i) == ms.Module)
            {
                var d = Vector3.Dot(c.SegToWorld(c.Parts[i].Seg, c.Parts[i].Pos) - face, n);
                (lo, hi) = (MathF.Min(lo, d), MathF.Max(hi, d));
            }
        return lo > hi ? "no parts" : $"parts {hi:0.00} m out to {-lo:0.00} m in";
    }

    private static string InTheWayText(Construct c, in CModSocket s)
    {
        ModuleSockets.RestBounds(c, s.InTheWay, out var mn, out var mx);
        static string F(Vector3 v) => $"{v.X:0.00}, {v.Y:0.00}, {v.Z:0.00}";
        return $"room {F(s.RoomMin)} .. {F(s.RoomMax)}, it {F(mn)} .. {F(mx)}";
    }

    public static int Cli(string[] args)
    {
        if (args.Any(a => a.Equals("--write-shipped", StringComparison.OrdinalIgnoreCase)))
        {
            var dir = Path.Combine(Directory.GetCurrentDirectory(), "Constructs", "Designs");
            Directory.CreateDirectory(dir);
            var d = DesignTemplates.Start("New Horizon");
            d.Name = "New Horizon";
            File.WriteAllText(Path.Combine(dir, "New Horizon.json"), d.ToJson() + "\n");
            Console.WriteLine($"[design] wrote {Path.Combine(dir, "New Horizon.json")}");
            // The starter flatbed (brief V): the Vehicle Designer's Flatbed start, shipped as the Depot Flatbed (Constructs/PartBuilt.json places it half-finished).
            var flat = DesignVehicles.Start("Flatbed")!;
            flat.Name = "Depot Flatbed";
            File.WriteAllText(Path.Combine(dir, "Depot Flatbed.json"), flat.ToJson() + "\n");
            Console.WriteLine($"[design] wrote {Path.Combine(dir, "Depot Flatbed.json")}");
            // The other shipped designs read and written again, so a piece kind retired since (brief E's drives) is saved as what it loads as.
            foreach (var file in Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal))
            {
                if (Path.GetFileName(file) is "New Horizon.json" or "Depot Flatbed.json")
                    continue;
                var was = File.ReadAllText(file);
                var now = ShipDesign.FromJson(was).ToJson() + "\n";
                if (now.TrimEnd() != was.TrimEnd()) // (a file saved without its last line break is left as it is)
                {
                    File.WriteAllText(file, now);
                    Console.WriteLine($"[design] wrote {file} (read and saved again)");
                }
            }
            return 0;
        }
        var run = new Run(args);
        void Fail(string why) => run.Fail(why);
        var at = Array.FindIndex(args, a => a.Equals("--design-check", StringComparison.OrdinalIgnoreCase));
        var what = at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1] : "New Horizon";
        var si = Array.FindIndex(args, a => a.Equals("--seconds", StringComparison.OrdinalIgnoreCase));
        var seconds = si >= 0 && si + 1 < args.Length && float.TryParse(args[si + 1], System.Globalization.CultureInfo.InvariantCulture, out var sv) ? sv : 6f;
        string? json = File.Exists(what) ? File.ReadAllText(what) : ShipDesignStore.List().FirstOrDefault(x => x.Name.Equals(what, StringComparison.OrdinalIgnoreCase)).Json;
        json ??= DesignTemplates.Start(DesignTemplates.Starts.Concat(DesignVehicles.Starts).FirstOrDefault(n => n.Equals(what, StringComparison.OrdinalIgnoreCase)) ?? "New Horizon").ToJson(); // (a designer template by name: "Blank hull")
        // --ops FILE: designer commands (one JSON object a line, as the page sends them) run on it first, a variant to check.
        var oi = Array.FindIndex(args, a => a.Equals("--ops", StringComparison.OrdinalIgnoreCase));
        if (oi >= 0 && oi + 1 < args.Length && File.Exists(args[oi + 1]))
        {
            var ed = new DesignEditor(ShipDesign.FromJson(json));
            foreach (var line in File.ReadAllLines(args[oi + 1]).Where(l => l.TrimStart().StartsWith('{')))
                if (ed.Apply(line) is { Length: > 0 } opWhy)
                    Fail($"--ops: {line.Trim()}: {opWhy}");
                else
                    Console.WriteLine($"[design] --ops: {line.Trim()} (id {ed.LastId})");
            json = ed.Design.ToJson();
            // (--ops-save FILE: the variant written out, to open in the designer or spawn with --window-shot --design FILE)
            if (Array.FindIndex(args, x => x.Equals("--ops-save", StringComparison.OrdinalIgnoreCase)) is var os and >= 0 && os + 1 < args.Length)
                File.WriteAllText(args[os + 1], json);
        }
        // The in-wall service network is shelved (DesignNetwork.Shelved, Sean 2026-12-02): its checks say so and pass, with nothing run.
        if (DesignNetwork.Shelved && Array.Find(["--network", "--cuts", "--tubes", "--totes", "--shells"], run.Has) is { } shelvedFlag)
        {
            Console.WriteLine($"[design] {shelvedFlag}: the service network is shelved (DesignNetwork.Shelved): nothing to check");
            return run.Fails;
        }
        var t0 = Stopwatch.GetTimestamp();
        if (DesignParts.Canon(json) is not { } text || DesignParts.Register(text) is not { } hash)
        {
            Fail($"not a design: {DesignParts.LastRefusal}");
            return run.Fails;
        }
        Console.WriteLine($"[design] {what}: {text.Length} bytes, hash {hash}, read in {Ms(t0):0} ms");
        var issues = DesignScene.Run(ShipDesign.FromJson(text)).Issues;
        Console.WriteLine($"[design] the designer's checks: {issues.Count(i => i.Level == "error")} errors, {issues.Count(i => i.Level == "warn")} warnings");
        foreach (var i in issues)
            Console.WriteLine($"[design]   {i.Level}: {i.Text}");
        if (run.Has("--network"))
        {
            // (the service network alone, routed as the designer and the game route it: DesignCheck.Network.cs)
            Network(run, ShipDesign.FromJson(text), hash);
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        if (run.Has("--ascent"))
            return Ascent(run, what, hash); // (flown from a planetoid's ground into orbit by its helm, and the fuel to a station worked out: DesignCheck.Ascent.cs)
        if (run.Has("--gaps"))
        {
            // (the meshes alone, as the game draws them: no drop, no flight; DesignCheck.Gaps.cs)
            if (DesignParts.Elements(hash) is not { } gels)
                Fail("its elements couldn't be made");
            else
                Gaps(run, ShipDesign.FromJson(text), gels);
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        // Built as the held spawn builds it, then joined on the ground of the proving ground (flat and wide: the bare map's ground ends 20 m out).
        if (Maps.Find("Proving Ground") is { } yard)
        {
            yard.RestoreProps();
            World.SetMap(yard);
        }
        // The part table loaded first, as the game has it from its start (a check run that skips the blueprint check finds it unloaded, and
        // its 5-6 s first load fell in the flight computer's step: not the design's cost).
        _ = ConstructParts.All.Count;
        var world = new ConstructWorld { CreativeRecycling = run.Has("--creative") }; // (--creative: as Creative spawns it, its module sockets' turrets fitted)
        var bp = DesignParts.BlueprintOf(hash, what);
        var t2 = Stopwatch.GetTimestamp();
        var job = new ConstructBuild.GroundJob(world, bp);
        while (!job.Step(VehicleSpawner.SliceMs))
        {
        }
        Console.WriteLine($"[design] built in {Ms(t2):0} ms over {job.Slices} slices (longest {job.WorstSliceMs:0.0} ms)");
        if (job.Body is not { } scratch)
        {
            Fail($"refused: {job.Why}");
            return run.Fails;
        }
        if (DesignParts.Elements(hash) is not { } els)
        {
            Fail("its elements couldn't be made");
            return run.Fails;
        }
        foreach (var ms in scratch.ModSockets)
            Console.WriteLine($"[design] module socket: the {scratch.DefOf(ms.Plate).Name[^Math.Min(24, scratch.DefOf(ms.Plate).Name.Length)..]} ({ms.W} m{(ms.Round ? " round" : "")}, {ModuleSocketTable.KindNames[(int)ms.Kind]}, {ModuleSocketTable.StyleNames[(int)ms.Style]} {ms.Depth:0.00} m): " +
                (ms.InTheWay >= 0 ? $"blocked by the {scratch.DefOf(ms.InTheWay).Name} ({InTheWayText(scratch, ms)}), " : "clear, ") + (ms.Module >= 0 ? $"holds module {ms.Module} ({scratch.Modules[ms.Module].Parts} parts, {ModuleSocketTable.TagNames[(int)scratch.Modules[ms.Module].Primary]}, {ModuleReach(scratch, ms)})" : "empty"));
        foreach (var e in els)
            if (e.Id.EndsWith(".shroud", StringComparison.Ordinal))
                Console.WriteLine($"[design] shroud: {e.Name} {e.Id[..^7]}: {e.Hulls.Length} collider arcs, {e.Kg:0} kg, {e.BoxMin:0.00} .. {e.BoxMax:0.00} (DesignShrouds; its engine's pull-out below)");
        PullOut(scratch);
        if (scratch.ModSockets.Length > 0)
            Console.WriteLine($"[design] {scratch.ModSockets.Length} module socket(s), {scratch.Modules.Length} module(s), {scratch.GunCount} gun(s) on the body");
        // The game's own engines on it (engine pieces, DesignParts.Engines.cs): each bell's works as its look line says them (its cap, its fuel, a piece left out).
        for (var k = 0; k < scratch.WorksHeadCount; k++)
            if (scratch.DefOf(scratch.WorksHeads[k].Part) is { Role: PartRole.Thruster } hd && !DesignParts.IsDesign(hd))
                Console.WriteLine($"[design] engine: {ConstructWorks.Look(scratch, scratch.WorksHeads[k].Part)}, {(scratch.ReachesFuel(scratch.WorksHeads[k].Part) ? "fuel reaches it" : "no fuel reaches it")}, train fed {scratch.WorksHeads[k].Fed}");
        // The pieces built as the game's own parts (DesignRealParts, DesignParts.Real.cs): each with its power, on the ship's one circuit by its welds.
        foreach (var g in Enumerable.Range(0, scratch.PartCount).Where(i => !DesignParts.IsDesign(scratch.DefOf(i)) && DesignRealParts.Table.Any(r => r.Sizes.Any(z => z.Part == scratch.DefOf(i).Name))).GroupBy(i => scratch.DefOf(i).Name))
            Console.WriteLine($"[design] real part: {g.Count()} x {g.Key}, {(scratch.DefOf(g.First()).Electric ? $"electric, {g.Count(i => scratch.Parts[i].Powered)} on the circuit (the ship {(scratch.Electrical ? "is" : "isn't")} electrical)" : "needs no power")}");
        // Its Ship reactors' stacks (DesignParts.Reactor.cs): each as its look line says it, and whether the ship's fuel reaches it.
        for (var k = 0; k < scratch.StackCount; k++)
            Console.WriteLine($"[design] reactor stack {k}: {scratch.Stacks[k].Pieces} pieces, head {scratch.Stacks[k].Head}, fed {scratch.Stacks[k].Fed}, rated {scratch.Stacks[k].Rated:0.##} MW, why {scratch.Stacks[k].Why}; {ConstructReactor.Look(scratch, scratch.Stacks[k].First)}");
        if (LinkDocks.PortOf(scratch) is var port and >= 0)
            Console.WriteLine($"[design] cargo port: part {port} at its cargo hatch (a Cargo Dock within {LinkDocks.PortReach:0} m of it loads the ship while a clamp holds it)");
        Console.WriteLine($"[design] elements (made in {DesignParts.LastBuildMs:0} ms, its longest step {DesignParts.LastStepMs:0.0} ms): {DesignParts.LastSummary}");
        {
            // The designer's stats view weighs and pushes as these parts do (DesignStats.cs): its numbers beside the parts' sums, so a drift shows.
            var fig = DesignScene.Flight(ShipDesign.FromJson(text));
            var kg = els.Sum(e => (double)e.Kg);
            var up = els.Where(e => e.RealThrust).Select(e => (e.Force, X: System.Numerics.Vector3.Transform(e.Exhaust, Rot24.Quat(e.Rot)))).Sum(e => e.Force * Math.Max(0.0, -(e.X.Y / Math.Max(1e-6, e.X.Length())))); // (an engine's bell is turned: its exhaust back into the ship's frame)
            Console.WriteLine($"[design] stats view: {fig.Kg / 1000:0.0} t (the parts {kg / 1000:0.0} t, {(kg > 0 ? 100 * (fig.Kg - kg) / kg : 0):+0.0;-0.0}%), lift {fig.Up / 1e6:0.00} MN (the parts' up {up / 1e6:0.00} MN), ahead {fig.Ahead / 1e6:0.00} MN, astern {fig.Astern / 1e6:0.00} MN; {DesignStats.Takeoff(fig).Text}");
        }
        foreach (var g in els.GroupBy(e => e.Kind))
            Console.WriteLine($"[design]   {g.Key}: {g.Count()}, {g.Sum(e => e.Kg) / 1000:0.0} t, hulls {g.Sum(e => e.Hulls.Length)} (most corners {g.SelectMany(e => e.Hulls).Select(h => h.V.Length).DefaultIfEmpty(0).Max()}), triangles {g.Sum(e => e.Look.Vertices) / 3}");
        // What collides with no hull of its own (DesignParts.PartOf): its own boxes (door leaves, legs), or its bounds as one box (light
        // switches and buttons, light bars, lift cars); only an element left with nothing (NoCollider or a band with no hull) meets nothing,
        // which is meant for the hidden ones (relays, rams, lamps) and named when it isn't (colliders left out past MaxHulls). Every element
        // with no hull was listed as "no collider" until 2026-11-29, the switches among them, though they collide as their boxes.
        var hulless = els.Where(e => e.Kind is not ("floor" or "nozzle" or "flight") && e.Hulls.Length == 0).ToList();
        bool Nothing(DesignParts.Element e) => e.Boxes is not { Count: > 0 } && (e.NoCollider || e.Kind == "band");
        bool Hidden(DesignParts.Element e) => e.Fn is "relay" or "roomlights" or "cargoport" || e.Kind is "lift" or "turret" or "armour" or "service" || e.Name is "Turret trunnion" || e.Id.EndsWith(".lamps", StringComparison.Ordinal);
        Console.WriteLine($"[design] with no hull: {hulless.Count(e => e.Boxes is { Count: > 0 })} collide as their own boxes, {hulless.Count(e => e.Boxes is not { Count: > 0 } && !Nothing(e))} as their bounds' box, "
            + $"{hulless.Count(e => Nothing(e) && Hidden(e))} hidden ones meet nothing (relays, rams, lamps)");
        foreach (var e in hulless.Where(e => Nothing(e) && !Hidden(e)))
            Console.WriteLine($"[design]   no collider: {e.Id} ({e.Name}, {e.Kind}{(e.Fn is { Length: > 0 } fn ? ", " + fn : "")})");
        var low = ConstructBuild.LowOf(job.Scratch, scratch);
        var ground = ConstructWorld.Ground(World.Query, 0, 0);
        var t3 = Stopwatch.GetTimestamp();
        var c = job.Join(ground, 0, out var why);
        if (c == null)
        {
            Fail($"join refused: {why}");
            return run.Fails;
        }
        Console.WriteLine($"[design] fingerprint: {els.Count} elements, {els.Sum(e => (double)e.Kg) / 1000:0.000} t, elements {ElementsHash(els):x16}, body {BodyHash(c):x16}");
        if (run.Has("--fingerprint"))
            return run.Fails;
        Console.WriteLine($"[design] joined in {Ms(t3):0} ms: construct {c.Id}, {c.PartCount} parts, {c.LinkCount} welds, {c.Mass / 1000:0.0} t, bounds {c.LocalMin} .. {c.LocalMax}, low {low:0.00}, ground {ground.Y:0.00}");
        var steps = (int)(seconds * World.TickRate);
        double worst = 0, sum = 0, last = 0;
        var startY = c.WorldCom.Y;
        for (var k = 0; k < steps; k++)
        {
            var s = Stopwatch.GetTimestamp();
            world.Step(World.Query, World.TickDt);
            var ms = Ms(s);
            if (k > 10)
                (worst, sum) = (Math.Max(worst, ms), sum + ms);
            if (k >= steps - 60)
                last += ms;
        }
        var lowest = float.MaxValue;
        foreach (var b in world.Bodies)
            lowest = MathF.Min(lowest, b.Pos.Y + Vector3.Transform(b.LocalMin, b.Rot).Y);
        Console.WriteLine($"[design] {seconds:0} s stepped: {world.Bodies.Count} bodies; centre of mass {startY:0.00} -> {c.WorldCom.Y:0.00} m, speed {c.Vel.Length():0.000} m/s, asleep {c.Asleep}; step mean {sum / Math.Max(1, steps - 11):0.000} ms, worst {worst:0.00} ms, last second's mean {last / 60:0.000} ms");
        if (world.Bodies.Count != 1)
            Fail($"{world.Bodies.Count} bodies after the drop (it came apart)");
        if (c.WorldCom.Y < ground.Y)
            Fail("it fell through the ground");
        if (run.Has("--eject"))
            Eject(world, c, run.Has("--refit") ? run : null); // (it changes the body: the checks after it see it without its modules)
        // The design through the wire and a save.
        var e0 = DesignParts.Find(hash)!;
        var pw = new PacketWriter(text.Length + 64);
        DesignParts.Write(pw, e0);
        var r = new PacketReader(pw.Span[2..]);
        var other = new ConstructWorld();
        DesignParts.Read(ref r, other);
        if (other.ShipDesigns.Count != 1 || other.ShipDesigns[0] != hash)
            Fail("the wire's copy doesn't match");
        DesignParts.NoteInUse(world);
        var sw = new SaveWriter(text.Length + 64);
        DesignParts.WriteSave(sw, DesignParts.TextsOf(world));
        var third = new ConstructWorld();
        DesignParts.ReadSave(new SaveReader(sw.Span.ToArray()), third);
        if (third.ShipDesigns.Count != 1 || third.ShipDesigns[0] != hash)
            Fail("the save's copy doesn't match");
        // A player's blueprint of it (the selector's Save): its designs go in the file, and it builds again from that.
        var bpText = ConstructClip.Of(c, "design check").ToBlueprint("design check", "", out var bpWhy);
        if (bpText == null)
            Fail($"no player blueprint of it: {bpWhy}");
        else
        {
            using var doc = System.Text.Json.JsonDocument.Parse(bpText);
            var embedded = doc.RootElement.TryGetProperty("shipDesigns", out var sd) && sd.GetArrayLength() == 1 && DesignParts.Canon(sd[0].GetRawText()) is { } back ? DesignParts.HashOf(back) : "";
            if (embedded != hash)
                Fail("the player blueprint doesn't carry its design");
            var again = ConstructBuild.BuildOnGround(new ConstructWorld(), ConstructBuild.ParseBlueprint(bpText, "design check.json"), ground + new Vector3(200, 0, 0), 0, out var bw);
            if (again?.PartCount != c.PartCount)
                Fail($"the player blueprint built {again?.PartCount ?? 0} parts, not {c.PartCount}: {bw}");
            else
            {
                Console.WriteLine($"[design] a player blueprint of it: {bpText.Length} bytes, its design in it, built again with {again.PartCount} parts");
                // --blueprint-out FILE: that blueprint written out, to drive it (--speed-test FILE: a Vehicle Designer design, Sean 2026-12-04).
                var bo = Array.FindIndex(args, x => x.Equals("--blueprint-out", StringComparison.OrdinalIgnoreCase));
                if (bo >= 0 && bo + 1 < args.Length)
                    File.WriteAllText(args[bo + 1], bpText);
            }
        }
        (run.Hash, run.Text, run.World, run.Body, run.Els, run.Blueprint, run.Ground) = (hash, text, world, c, els, bpText, ground);
        if (run.Has("--hollow"))
            Hollow(run); // DesignCheck.Hull.cs
        if (run.Has("--walk"))
            Walk(run); // DesignCheck.Walk.cs
        if (run.Has("--light-bake"))
        {
            // (its room lamps baked as the renderer bakes them at spawn: ShipLightBake.cs; the log line has the cells, rays and time)
            LightBake(run); // DesignCheck.LightBake.cs
        }
        if (run.Has("--doors"))
            Doors(run); // DesignCheck.Doors.cs
        if (run.Has("--systems"))
            Systems(run); // DesignCheck.Systems.cs
        if (run.Has("--lift-ride"))
        {
            LiftRide(run); // DesignCheck.Lifts.cs
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        if (run.Has("--stores"))
        {
            Stores(run); // DesignCheck.Stores.cs
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        if (run.Has("--cuts"))
        {
            Cuts(run); // DesignCheck.Cuts.cs (the service cables cut and spliced on the spawned body)
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        if (run.Has("--tubes"))
        {
            TubesCheck(run); // DesignCheck.Tubes.cs (ship logistics' tubes on a host and a joined client)
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        if (run.Has("--totes"))
        {
            TotesCheck(run); // DesignCheck.Totes.cs (ship logistics' rail totes on a host and a joined client)
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        if (run.Has("--spider-cut"))
        {
            SpiderCutCheck(run); // DesignCheck.SpiderCut.cs (a Spider's cut, the hole, the crawl; --net: on a host and a joined client)
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        if (run.Has("--berths"))
        {
            Berths(run); // DesignCheck.Berths.cs
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        if (run.Has("--windows"))
        {
            Windows(run); // DesignCheck.Windows.cs
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        if (run.Has("--air"))
        {
            Air(run); // DesignCheck.Air.cs
            Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
            return run.Fails;
        }
        Flight(run); // DesignCheck.Flight.cs
        Console.WriteLine(run.Fails == 0 ? "[design] check: passed" : $"[design] check: {run.Fails} failure(s)");
        return run.Fails;
    }

    /// <summary>A hash of everything a design's elements hold (ids, kinds, places, turns, mass, colliders, looks, welds, what they do): a change to how elements are made shows here.</summary>
    internal static ulong ElementsHash(IReadOnlyList<DesignParts.Element> els)
    {
        var h = new Fnv();
        foreach (var e in els)
        {
            h.S(e.Id).S(e.Kind).S(e.Name).S(e.Fn).S(e.Role).V(e.Origin).F(e.Area).F(e.Kg).V(e.BoxMin).V(e.BoxMax).U(e.Rot)
                .V(e.Exhaust).V(e.ThrustAt).S(e.Real).U((uint)(e.RealSetting + 1)).F(e.Force).F(e.Mouth).U((uint)e.Links.Count);
            foreach (var l in e.Links)
                h.U((uint)l);
            foreach (var hl in e.Hulls)
            {
                h.U((uint)hl.V.Length);
                foreach (var v in hl.V)
                    h.V(v);
            }
            foreach (var f in e.Look.Pos)
                h.F(f);
            foreach (var f in e.Look.Normal)
                h.F(f);
            foreach (var u in e.Look.Colour)
                h.U(u);
        }
        return h.H;
    }

    /// <summary>A hash of a built body's parts as the game sees them (each def's name, role, mass, health, bounds, thrust and seat), its places and welds.</summary>
    internal static ulong BodyHash(Construct c)
    {
        var h = new Fnv();
        h.U((uint)c.PartCount).U((uint)c.LinkCount).U((uint)c.JointCount).U((uint)c.RouteCount);
        for (var i = 0; i < c.PartCount; i++)
        {
            var d = c.DefOf(i);
            h.S(d.Name).U((uint)d.Role).F(d.Mass).F(d.Health).V(d.BoundsMin).V(d.BoundsMax).F(d.ThrustForce).V(d.ThrustAt).V(d.SeatAt).U(d.Helm ? 1u : 0u)
                .V(c.Parts[i].Pos).U(c.Parts[i].Rot).U(c.Parts[i].Seg).U((uint)(d.Hulls?.Length ?? 0)).U((uint)d.Boxes.Length); // (a fitted turret's catalogue parts have no hulls)
        }
        for (var k = 0; k < c.LinkCount; k++)
            h.U(c.Links[k].A).U(c.Links[k].B);
        return h.H;
    }

    private sealed class Fnv
    {
        public ulong H = 14695981039346656037ul;

        public Fnv U(uint v)
        {
            for (var k = 0; k < 4; k++, v >>= 8)
                H = (H ^ (v & 255)) * 1099511628211ul;
            return this;
        }

        public Fnv F(float f) => U(BitConverter.SingleToUInt32Bits(f));

        public Fnv V(Vector3 v) => F(v.X).F(v.Y).F(v.Z);

        public Fnv S(string s)
        {
            U((uint)s.Length);
            foreach (var ch in s)
                U(ch);
            return this;
        }
    }

    private static double Ms(long from) => (Stopwatch.GetTimestamp() - from) * 1000.0 / Stopwatch.Frequency;

    /// <summary>The JIT's compile time on this thread inside the steps <see cref="TimedStep"/> timed (ms), reported beside their worst.</summary>
    private static double _stepJitMs;

    /// <summary>
    /// One world step's CPU time on this thread (<see cref="SelfTest.ThreadCpu"/>, as GensetRun and FactoryCheck time a tick: another
    /// build on the box mustn't count), less what the JIT compiled on it while it ran (<see cref="System.Runtime.JitInfo"/>): the
    /// budget is for a tick's own work, one-off JIT excluded (CLAUDE.md). Found 2026-11-27: the sortie's 9.4-10.6 ms landing step
    /// was all JIT (10.6 of 10.6 ms, one method): the first ground contacts run ShapesAgainst's loops hot in its tier-0 code, and
    /// the runtime compiles an on-stack-replacement version of it there and then, on the stepping thread, once per loop entry.
    /// A headless check steps thousands of ticks in a second, so its code is still tier 0 where a game's has long gone to tier 1.
    /// </summary>
    private static double TimedStep(ConstructWorld w)
    {
        var j0 = System.Runtime.JitInfo.GetCompilationTime(currentThread: true);
        var c0 = SelfTest.ThreadCpu.NowMs();
        w.Step(World.Query, World.TickDt);
        var ms = SelfTest.ThreadCpu.NowMs() - c0;
        var jit = (System.Runtime.JitInfo.GetCompilationTime(currentThread: true) - j0).TotalMilliseconds;
        _stepJitMs += jit;
        return Math.Max(0, ms - jit);
    }
}
