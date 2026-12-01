using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop;

/// <summary>
/// <c>--weapon-check [NAME,...] [--seconds S]</c> (weapon assemblies, phase 1; design https://claude.ai/artifact/REAYNt3ZJtZa9WxEH5uPfq):
/// each turret module (default every shipped "Module Turret ..." and "Module Spinal ...") tried as a player has it, headless on the Proving Ground. A test
/// stand is laid by the vehicle kit's own rules: a Round Module Socket of the module's size in Opening style (kind turret, deep
/// enough for its trunk), an Ammo Container under it linked into the plate's Ammo A, and a NOT Gate (always on) wired into the
/// plate's Data 1. The module is built loose beside it, then:
/// fitted onto the socket (the guide's fit, by the socket's own rules); its tags, primary, room and bridging read; its guns fed
/// from the stand's container through plate and plug; fired for S seconds through the plate's Data 1; cut off whole as the hand's
/// lift does (one body, every gun with it, the stand left with none); fitted again. Not <c>--check-weapon</c>, which checks a
/// weapon builder file. A dev tool: it allocates freely. The exit code is the failure count.
/// </summary>
public static partial class WeaponCheck
{
    private const string MissilePrefix = "Module Missile ";
    private static bool _dump; // (--parts: every part of a loose module, where it is and which way it faces)

    public static int Cli(string[] args)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string Arg(string name, string def) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() ?? def;
        var names = Arg("--weapon-check", "");
        var seconds = float.Parse(Arg("--seconds", "6"), inv);
        var list = names.Length > 0 && !names.StartsWith("--")
            ? names.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList()
            : ConstructBuild.Blueprints.Where(b => b.Name.StartsWith("Module Turret ", StringComparison.Ordinal) || b.Name.StartsWith("Module Spinal ", StringComparison.Ordinal) || b.Name.StartsWith(MissilePrefix, StringComparison.Ordinal)).Select(b => b.Name).ToList();
        _dump = args.Any(a => a.Equals("--parts", StringComparison.OrdinalIgnoreCase));
        if (Maps.Find("Proving Ground") is not { } yard)
        {
            Console.WriteLine("weapon-check: no Proving Ground map");
            return 1;
        }
        yard.RestoreProps();
        World.SetMap(yard);
        var fails = 0;
        if (list.Count == 0)
        {
            Console.WriteLine("weapon-check: no weapon modules (blueprints named \"Module Turret ...\", \"Module Spinal ...\" or \"Module Missile ...\")");
            return 1;
        }
        // Weapon Designer designs (a design file, or "designs": one of each fixed mount and launcher), checked on a stand of their own socket's kind and style.
        _designs.Clear();
        for (var k = 0; k < list.Count; k++)
        {
            var designs = list[k].Equals("designs", StringComparison.OrdinalIgnoreCase) ? Samples()
                : list[k].EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? [WeaponDesign.FromJson(File.ReadAllText(list[k]), out _) ?? throw new InvalidOperationException($"{list[k]}: not a weapon design")]
                : null;
            if (designs == null)
                continue;
            list.RemoveAt(k);
            foreach (var d in designs)
            {
                var r = WeaponDesignCheck.Run(d);
                if (r.Refused != null)
                {
                    Console.WriteLine($"[weapon] FAIL {d.Name}: the design is refused, {r.Refused}");
                    fails++;
                    continue;
                }
                _designs[d.Name] = (ConstructBuild.ParseBlueprint(d.Text(r.Depth), $"{d.Name}.json"), d, (float)r.Depth);
                list.Insert(k++, d.Name);
            }
            k--;
        }
        foreach (var name in list)
            fails += name.StartsWith(MissilePrefix, StringComparison.Ordinal) || _designs.TryGetValue(name, out var dd) && dd.Design.Mount == WeaponMount.Launcher ? Missiles(name, Math.Max(seconds, 60)) : One(name, seconds);
        Console.WriteLine($"weapon-check: {fails} failure(s) over {list.Count} module(s)");
        return fails;
    }

    /// <summary>The designs this run checks, by name: the blueprint each writes, the design and its socket's depth.</summary>
    private static readonly Dictionary<string, (ConstructBuild.Blueprint Bp, WeaponDesign Design, float Depth)> _designs = [];

    /// <summary>One of each fixed mount and launcher (the "designs" argument).</summary>
    private static List<WeaponDesign> Samples() =>
    [
        new() { Name = "Check Hardpoint S", Mount = WeaponMount.Hardpoint, Size = 'S', Gun = "AA Gun", Box = true },
        new() { Name = "Check Hardpoint M", Mount = WeaponMount.Hardpoint, Size = 'M', Gun = "Cannon" },
        new() { Name = "Check Casemate S", Mount = WeaponMount.Casemate, Size = 'S', Gun = "Autocannon" },
        new() { Name = "Check Casemate M", Mount = WeaponMount.Casemate, Size = 'M', Gun = "Cannon" },
        new() { Name = "Check Spinal AA", Mount = WeaponMount.Spinal, Gun = "AA Gun" },
        new() { Name = "Check Pylon", Mount = WeaponMount.Launcher, Launcher = "Pylon", Count = WeaponDesign.PylonMost },
        new() { Name = "Check Box No Hoist", Mount = WeaponMount.Launcher, Launcher = "Box", Hoist = false },
        // Guns built from pieces (Sean, 2026-12-01): a pressed receiver and barrel, a turret M's small ready magazine (emptied and refilled in a long run), a twin hardpoint's splitters.
        new() { Name = "Check Kit Turret S", Size = 'S', Kit = new GunKit { Pattern = "heavy", BoreCm = 30, Calibres = 5, Action = "Autocannon Drive", Muzzle = "Gun Muzzle Brake", Scope = true } },
        new() { Name = "Check Kit Turret M", Size = 'M', Ready = true, ReadyX = WeaponDesign.ReadyLeast, Kit = new GunKit { Pattern = "rifle", BoreCm = 25, Calibres = 8, Charge = 150 } },
        new() { Name = "Check Kit Hardpoint M", Mount = WeaponMount.Hardpoint, Size = 'M', Box = true, Kit = new GunKit { Pattern = "rifle", Calibres = 12, Barrels = 2, Feed = "Box Magazine" } },
        // A fine bore (2026-12-01: 1 mm to 1.2 m): a 3 mm heavy receiver on its die's least body, many shots to a round from the store.
        new() { Name = "Check Kit Fine Bore", Mount = WeaponMount.Hardpoint, Size = 'S', Kit = new GunKit { Pattern = "heavy", BoreMm = 3, Calibres = 6 } },
        // A giant bore (big guns, 2026-12-01): a 1.2 m heavy receiver on a turret XL's 6 m plug, its 4 m pressed ring, Autoloader L and ready magazine.
        new() { Name = "Check Kit Turret XL", Size = 'X', Ready = true, Kit = new GunKit { Pattern = "heavy", BoreCm = 120, Calibres = 3 } },
    ];

    /// <summary>A module blueprint by name: a design of this run's, else a shipped one.</summary>
    private static ConstructBuild.Blueprint? Find(string name) => _designs.TryGetValue(name, out var d) ? d.Bp : ConstructBuild.FindBlueprint(name);

    /// <summary>The stand's socket for a module: its style and depth (a design's own; a shipped turret's an Opening as deep as its works reach).</summary>
    private static (ModStyle Style, float Depth) StandSocket(string name, float depth) => !_designs.TryGetValue(name, out var d) ? (ModStyle.Through, depth) : d.Design.Style switch
    {
        "Proud" => (ModStyle.Proud, 0f),
        "Well" => (ModStyle.Opening, d.Depth),
        _ => (ModStyle.Through, depth),
    };

    private static int One(string name, float seconds)
    {
        var fails = 0;
        void Say(bool ok, string what)
        {
            Console.WriteLine($"[weapon] {(ok ? "OK  " : "FAIL")} {name}: {what}");
            if (!ok)
                fails++;
        }
        if (Find(name) is not { Module: { } mb } bp)
        {
            var refused = ConstructBuild.RefusedBlueprints.FirstOrDefault(r => r.Contains(name, StringComparison.OrdinalIgnoreCase) || r.Contains(name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
            Say(false, $"no such module blueprint (a blueprint with a \"module\" block){(refused != null ? $": refused, {refused}" : "")}");
            return fails;
        }
        // The module's reach back behind its plug: how deep the stand's Opening must punch.
        var world = new ConstructWorld { CreativeRecycling = true }; // (creative: the Opening's cut through the deck is made at once)
        var loose = ConstructBuild.BuildOnGround(world, bp, ConstructWorld.Ground(World.Query, 12, 0), 0, out var whyLoose);
        if (loose == null)
        {
            Say(false, $"it doesn't build: {whyLoose}");
            return fails;
        }
        loose.Dirty = true;
        loose.Rebuild();
        var plug = ConstructEdits.RootPlug(loose);
        Say(plug >= 0, $"built loose: {loose.PartCount} parts, {loose.GunCount} gun(s), root plug {plug}");
        if (plug < 0)
            return fails;
        var mi = ModuleSockets.ModuleOfPart(loose, plug);
        var m = loose.Modules[mi];
        var depth = MathF.Ceiling((-m.Min.Y + 0.1f) / ModuleSocketTable.Current.DepthStep) * ModuleSocketTable.Current.DepthStep; // (the plug's rest frame: its face at y 0, the works below)
        Say(m.Primary == ModTag.Turret, $"loose, it reads as a {ModuleSocketTable.TagNames[(int)m.Primary]} module ({ModuleSockets.TagsText(m.Tags)}), {m.Mass:0} kg, reaching {-m.Min.Y:0.00} m behind its plug");

        // The stand: the round socket in Opening style, a store under it fed into Ammo A, an always-on NOT Gate into Data 1.
        var s = new BlueprintScript("Weapon Check Stand");
        var (style, standDepth) = StandSocket(name, Math.Min(depth, ModuleSocketTable.Current.MostDepth(mb.W)));
        VPart deck, plate, box;
        if (mb.Round && mb.W > 3) // (a 4 or 6 m socket's room would take a whole 2 m plate, and the socket welded to it with it: a 4x4 floor, the socket on its corner, so three quarters stay round it)
        {
            deck = s.Root("Steel Floor 4x4 m", new Vector3(0, 4, 0), Orient.Upright);
            plate = s.Socket(deck, "t0_0", mb.W, mb.L, ModKind.Turret, style, standDepth, by: "bc", round: true);
            box = s.Onto(deck, "b15_15", "Ammo Container", "-y"); // (under the floor's far corner, clear of the socket's room)
        }
        else if (mb.Round)
        {
            deck = s.Root("Plate Steel 2 m", new Vector3(0, 4, 0), Orient.Upright); // (the hull: the Opening cuts its hole through it)
            plate = s.Socket(deck, "front00", mb.W, mb.L, ModKind.Turret, style, standDepth, by: "bc", round: true);
            box = s.Onto(deck, "+x7", "Ammo Container", "-x"); // (beside the socket's room, under the deck's edge)
        }
        else // (a square socket, a design's hardpoint or casemate: on a floor wide enough for a 3x3, as the batteries' stand)
        {
            deck = s.Root("Steel Floor 4x4 m", new Vector3(0, 4, 0), Orient.Upright);
            plate = s.Socket(deck, "t0_0", mb.W, mb.L, ModKind.Turret, style, standDepth, by: "b00.00");
            box = s.Onto(deck, "b15_15", "Ammo Container", "-y"); // (under the floor, clear of the socket's room)
        }
        var gate = s.Onto(box, "+x", "NOT Gate", "-x");
        s.Link("feed", box, plate, "Ammo out", "Ammo A");
        s.Wire(gate, plate);
        var stand = ConstructBuild.Build(world, ConstructBuild.ParseBlueprint(s.Text(), "weapon-check-stand.json"), ConstructWorld.Ground(World.Query, 0, 0) + new Vector3(0, 4, 0), Quaternion.Identity, out var whyStand);
        if (stand == null)
        {
            Say(false, $"the test stand doesn't build: {whyStand}");
            return fails;
        }
        stand.Pinned = true; // (held up off the ground, as a ship's hull is round its socket: the works hang under the deck)
        stand.Dirty = true;
        stand.Rebuild();
        for (var t = 0; t < 2 * World.TickRate && stand.ModSockets.Length > 0 && ModuleCut.Wants(stand.ModSockets[0]); t++)
            world.Step(World.Query, World.TickDt); // (the Opening's cut through the deck: ModuleCut)
        var si = 0;
        if (stand.ModSockets.Length == 0)
        {
            Say(false, $"the stand lost its socket: {stand.PartCount} parts left ({string.Join(", ", Enumerable.Range(0, stand.PartCount).Select(i => stand.DefOf(i).Name))})");
            return fails;
        }
        var store = -1;
        for (var i = 0; i < stand.PartCount; i++)
            if (stand.DefOf(i).Name == "Ammo Container")
                store = i;
        Say(stand.ModSockets.Length == 1 && store >= 0 && stand.ModSockets[si].InTheWay < 0, $"the stand: a {(mb.Round ? $"Round Module Socket {mb.W} m" : $"Module Socket {mb.W}x{mb.L}")}, {style}, {stand.ModSockets[si].Depth:0.00} m deep (the module needs {depth:0.00}), its room {(stand.ModSockets[si].InTheWay < 0 ? "clear" : $"blocked by the {stand.DefOf(stand.ModSockets[si].InTheWay).Name}")}");

        // The fit as Survival has it (FitBody's is Creative's, which only warns of a sweep's clash): the room held by the swept trunk too.
        var strict = ConstructEdits.SeatPose(stand, stand.ModSockets[si], loose, plug, out _, out _, out var seatRot, out var seatPos)
            ?? ModuleSockets.FitRefusal(stand, si, loose, mi, seatRot, seatPos, byHand: false, creative: false);
        Say(strict == null, $"it fits as Survival fits it (room, swept trunk and joints): {strict ?? "yes"}");
        var edits = new ConstructEdits();
        if (edits.FitBody(world, 255, stand, si, loose, plug) is { } why)
        {
            Say(false, $"won't fit: {why}");
            return fails;
        }
        stand.Rebuild();
        ref var sock = ref stand.ModSockets[si];
        Say(sock.Module >= 0, $"fitted: the socket holds module {sock.Module}");
        if (sock.Module < 0)
            return fails;
        var fitted = stand.Modules[sock.Module];
        Say(!fitted.Bridged && !sock.WrongKind && sock.InTheWay < 0, $"fitted clean: bridged {fitted.Bridged}, wrong kind {sock.WrongKind}, in the way {sock.InTheWay}");
        Say(stand.GunCount == loose.GunCount || loose.GunCount > 0 && stand.GunCount > 0, $"its {stand.GunCount} gun(s) are the ship's now");

        // Fed through plate and plug, fired through the plate's Data 1.
        var material = RecyclingTable.Current.IdOf(ConstructAmmo.Material);
        world.Deposit(stand, store, 200, (byte)material);
        var before = ConstructAmmo.RoundsIn(world, stand, store);
        var fedAll = true;
        for (var k = 0; k < stand.GunCount; k++)
        {
            var fed = ConstructAmmo.FedFrom(world, stand, k, out var from, out var part);
            fedAll &= fed && from == stand && part == store;
            Console.WriteLine($"[weapon]      gun {k}: fed {fed}, from {(from == null ? "nothing" : from == stand ? "the stand" : "another body")} part {part} ({(part >= 0 && from != null ? from.DefOf(part).Name : "-")}), feed route {stand.Guns[k].FeedRoute}, feed socket {stand.Guns[k].FeedSocket}");
        }
        Say(fedAll && before > 0, $"every gun draws on the stand's Ammo Container through the plate's Ammo A ({before} rounds in it)");
        var shots = 0;
        for (var t = 0; t < (int)(seconds * World.TickRate); t++)
        {
            world.Step(World.Query, World.TickDt);
            for (var k = 0; k < world.FireCount; k++)
                if (world.Fires[k].Kind is CFireKind.Shot or CFireKind.ShellOut && world.Fires[k].Body == stand.Id)
                    shots++;
        }
        var after = ConstructAmmo.RoundsIn(world, stand, store);
        Say(shots > 0 && after < before, $"the plate's Data 1 fires it: {shots} shot(s) in {seconds:0.#} s, the store {before} -> {after} rounds");
        for (var k = 0; k < stand.GunCount; k++)
        {
            ConstructWeapons.MuzzleWorld(stand, k, out var muzzle, out var fwd);
            var outward = Vector3.Dot(fwd, Vector3.Transform(Vector3.UnitY, stand.Rot)); // (the plate faces up: 1 is straight out of the socket)
            var past = Vector3.Dot(muzzle - stand.Pos, Vector3.Transform(Vector3.UnitY, stand.Rot)); // (the muzzle's height over the stand's origin)
            Console.WriteLine($"[weapon]      gun {k} {stand.DefOf(stand.Guns[k].Part).Name}: mag {stand.Guns[k].Mag}, reload {stand.Guns[k].ReloadTicks} ticks, aims {outward:0.00} out of the socket, muzzle {past:0.00} m over the stand, {(string.IsNullOrEmpty(stand.Guns[k].Problem) ? "no problem" : stand.Guns[k].Problem)}");
        }

        // Turned (phase 3): the trunk and its works turn with the head, stay its ring's, fed and firing, at 90 and 180 degrees.
        var ringPart = RingOf(stand);
        if (ringPart >= 0)
            Turned(world, stand, ringPart, Say, [90, 180]);

        // Lifted out whole (turned, when it has a ring), and fitted again.
        var guns = stand.GunCount;
        if (edits.CutModule(world, 255, stand, si, out var piece, out var count) is { } cut || piece == null)
        {
            Say(false, "won't come off");
            return fails;
        }
        stand.Rebuild();
        piece.Rebuild();
        Say(piece.GunCount == guns && stand.GunCount == 0 && stand.ModSockets[si].Module < 0, $"cut off whole: {count} parts and {piece.GunCount} gun(s) in one body, the stand left with {stand.GunCount}");
        var plug2 = ConstructEdits.RootPlug(piece);
        piece.Pos += new Vector3(0, 0.5f, 0);
        var again = plug2 < 0 ? "no root plug" : edits.FitBody(world, 255, stand, si, piece, plug2);
        stand.Rebuild();
        Say(again == null && stand.ModSockets[si].Module >= 0 && stand.GunCount == guns, $"fitted again: {again ?? "seated"}, {stand.GunCount} gun(s)");
        if (again == null && RingOf(stand) is var ring2 and >= 0)
            Turned(world, stand, ring2, Say, [270]);
        return fails;
    }

    private static int RingOf(Construct c)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (ConstructWorks.IsRing(c.DefOf(i)))
                return i;
        return -1;
    }

    /// <summary>
    /// Turns a fitted turret's ring to each angle and checks its floor, trunk and the works on them ride its leaf (posed by its turn
    /// about the pivot), stay in its works assembly (the guns' ring, the loaders), and that its guns still draw and fire.
    /// </summary>
    private static void Turned(ConstructWorld world, Construct c, int ring, Action<bool, string> say, int[] angles)
    {
        var ji = c.JointOf(ring);
        if (ji < 0)
        {
            say(false, "its Turret Ring has no joint");
            return;
        }
        var leaf = ji + 1;
        var riders = new List<int>();
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i).WorksKind is WorksKind.Trunk or WorksKind.Loader || c.DefOf(i).Name == "Ammo Container" && c.MoveSeg(c.Parts[i].Seg) != 0)
                riders.Add(i);
        var off = riders.Where(i => c.MoveSeg(c.Parts[i].Seg) != leaf).Select(i => c.DefOf(i).Name).ToList();
        say(riders.Count > 0 && off.Count == 0, $"its floor, trunk and works ride the ring's leaf: {riders.Count} part(s){(off.Count > 0 ? $", NOT: {string.Join(", ", off)}" : "")}");
        Vector3 Mid(int i)
        {
            c.SegPose(c.Parts[i].Seg, out var q, out var t);
            return t + Vector3.Transform(c.Parts[i].Pos, q);
        }
        ref var j = ref c.Joints[ji];
        j.Angle = 0;
        var rest = riders.Select(Mid).ToArray();
        foreach (var deg in angles)
        {
            var a = deg * MathF.PI / 180f;
            j = ref c.Joints[ji];
            j.Angle = j.PrevAngle = j.Ref = a; // (its reference too: a free turntable holds where its reference is)
            j.RefSet = true;
            j.Vel = 0;
            var turn = Quaternion.CreateFromAxisAngle(j.Axis, a);
            var worst = 0f;
            for (var k = 0; k < riders.Count; k++)
                worst = MathF.Max(worst, Vector3.Distance(Mid(riders[k]), j.Pivot + Vector3.Transform(rest[k] - j.Pivot, turn)));
            var shots = 0;
            for (var t = 0; t < 2 * World.TickRate; t++)
            {
                world.Step(World.Query, World.TickDt);
                for (var f = 0; f < world.FireCount; f++)
                    if (world.Fires[f].Kind is CFireKind.Shot or CFireKind.ShellOut && world.Fires[f].Body == c.Id)
                        shots++;
            }
            j = ref c.Joints[ji];
            var held = MathF.Abs(MathF.IEEERemainder(j.Angle - a, 2 * MathF.PI)) * 180 / MathF.PI;
            var rings = Enumerable.Range(0, c.GunCount).All(g => ConstructWorks.RingUnder(c, c.Guns[g].Part) == ring);
            var fed = Enumerable.Range(0, c.GunCount).All(g => ConstructAmmo.FedFrom(world, c, g, out _, out _));
            var loaders = ConstructWorks.LoadersAt(c, ring);
            var hasLoader = riders.Any(i => c.DefOf(i).WorksKind == WorksKind.Loader);
            var ready = riders.Any(i => c.DefOf(i).Name == "Ammo Container");
            var readyOk = !ready || Enumerable.Range(0, c.GunCount).All(g => c.Guns[g].Ready);
            say(worst < 0.01f && held < 2 && rings && fed && (!hasLoader || loaders > 0) && readyOk && shots > 0,
                $"turned to {deg} degrees (held to {held:0.0}): its works sit at their turned places (worst {worst * 1000:0} mm off), every gun on the ring {rings}, fed {fed}, loaders serve {loaders:0.##} gun(s){(ready ? $", ready magazine {readyOk}" : "")}, {shots} shot(s) in 2 s");
        }
        // Driven (sized pieces, 2026-12-01): a signal of 1 into the ring for a second turns it by its own motor at the speed its setting gives,
        // which for a sized ring is its own rated speed (ConstructConfig.Rescaled), not its like part's.
        var gate = -1; // (the stand's always-on NOT Gate, wired into the ring for the second)
        for (var i = 0; i < c.PartCount && gate < 0; i++)
            if (c.DefOf(i).Name == "NOT Gate")
                gate = i;
        if (gate < 0 || !world.AddWire(c, gate, ring))
        {
            say(false, "driven: no NOT Gate on the stand to wire into the ring");
            return;
        }
        for (var t = 0; t < 2; t++)
            world.Step(World.Query, World.TickDt); // (the wire reaches the joint's input)
        var from = c.Joints[c.JointOf(ring)].Angle;
        var rated = c.DefOf(ring).MotorSpeed;
        for (var t = 0; t < World.TickRate; t++)
            world.Step(World.Query, World.TickDt);
        var turned = MathF.Abs(c.Joints[c.JointOf(ring)].Angle - from) * 180 / MathF.PI;
        var want = rated * 180 / MathF.PI;
        world.RemoveWires(c, ring);
        ji = c.JointOf(ring);
        say(turned > 0.8f * want && turned < 1.2f * want, $"driven by a signal of 1 for 1 s: it turned {turned:0} degrees by its motor, rated {want:0} deg/s and {c.Joints[ji].Strength:0} N m ({c.DefOf(ring).Name})");
    }
}
