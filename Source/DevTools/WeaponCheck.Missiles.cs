using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop;

/// <summary>
/// <c>--weapon-check "Module Missile ..."</c> (weapon assemblies, phase 4): a missile battery tried as a player has it. A stand by the
/// vehicle kit's rules: a Steel Floor 4x4 m with a Module Socket of the battery's size in Opening style (deep enough for its
/// works), a NOT Gate (always on) wired into the plate's Data 1, and beside the socket's room, under the deck, a hand-off Reload
/// Hoist whose Chute out is linked into the plate's Chute A, with a rack of four missiles bolted under it. Then: the battery fitted
/// by the socket's own rules; its primary, room and bridging read; its salvo on Data 1 (every loaded launcher station goes, each
/// door or hatch opening for it); its own hoist loading the launchers again from its magazine; the hand-off hoist filling the
/// magazine from the ship's rack through the plate; cut off whole and fitted again. <c>--parts</c> lists the loose battery's parts.
/// </summary>
public static partial class WeaponCheck
{
    private static int Missiles(string name, float seconds)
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
            var file = string.Concat(name.Split(' ').SkipLast(1)); // (its file: "Module Missile Box 2x3" is ModuleMissileBox.json)
            var refused = ConstructBuild.RefusedBlueprints.FirstOrDefault(r => r.Contains(name, StringComparison.OrdinalIgnoreCase) || r.Contains(file + ".json", StringComparison.OrdinalIgnoreCase));
            Say(false, $"no such module blueprint{(refused != null ? $": refused, {refused}" : "")}");
            return fails;
        }
        var world = new ConstructWorld { CreativeRecycling = true };
        var loose = ConstructBuild.BuildOnGround(world, bp, ConstructWorld.Ground(World.Query, 14, 0), 0, out var whyLoose);
        if (loose == null)
        {
            Say(false, $"it doesn't build: {whyLoose}");
            return fails;
        }
        loose.Dirty = true;
        loose.Rebuild();
        var plug = ConstructEdits.RootPlug(loose);
        if (_dump)
            Dump(loose, plug);
        Say(plug >= 0, $"built loose: {loose.PartCount} parts, {loose.RackCount} rack(s), {loose.HoistCount} hoist(s), root plug {plug}");
        if (plug < 0)
            return fails;
        var m = loose.Modules[ModuleSockets.ModuleOfPart(loose, plug)];
        var depth = MathF.Ceiling((-m.Min.Y + 0.1f) / ModuleSocketTable.Current.DepthStep) * ModuleSocketTable.Current.DepthStep;
        Say(m.Primary == ModTag.Missile, $"loose, it reads as a {ModuleSocketTable.TagNames[(int)m.Primary]} module ({ModuleSockets.TagsText(m.Tags)}), {m.Mass:0} kg, reaching {-m.Min.Y:0.00} m behind its plug and {m.Max.Y:0.00} m over it");
        for (var k = 0; k < loose.HoistCount; k++)
            Console.WriteLine($"[weapon]      loose hoist {k}: loads {loose.Hoists[k].TargetCount} rack(s), {ConstructHoists.InMagazine(loose, loose.Hoists[k])} in its magazine");

        // The stand: the socket in Opening style on a deck, Data 1 always on, and the ship's hand-off hoist beside the socket's room.
        var s = new BlueprintScript("Missile Check Stand");
        // (the ship's store holds the battery's own missile: a design's made to its missile, on a rack made to it)
        var shipMissile = _designs.TryGetValue(name, out var dz) ? dz.Design.Missile : PartKit.Generators.MissileModuleParts.Missile;
        var shipRackName = _designs.TryGetValue(name, out var dz2) && dz2.Design.MissileMeasure() is { } ms && (ms.DiaMm > 250 || ms.HalfMm > 1200)
            ? PartKit.Generators.MissileModuleParts.RackName(4, ms.PitchMm, ms.RackMm) : "Ord Rack (1x4 grid 280x2400)";
        // (the shipped batteries' stand: a 4 m deck; a bigger socket or missile: an 8 m deck, the hand-off hoist at its far corner)
        var small = mb.W <= 3 && mb.L <= 3 && shipRackName.EndsWith("280x2400)", StringComparison.Ordinal);
        var deck = s.Root(small ? "Steel Floor 4x4 m" : "Steel Floor Panel 8x8 m", new Vector3(0, 6, 0), Orient.Upright);
        var (style, standDepth) = StandSocket(name, Math.Min(depth, ModuleSocketTable.Current.MostDepth(mb.W)));
        var cornered = mb.W <= 3 && mb.L <= 3; // (a big pressed socket has no small corner sockets: its middle on the deck's, 3.75 m in)
        var plate = s.Socket(deck, cornered ? "t0_0" : "t15_15", mb.W, mb.L, ModKind.Generic, style, standDepth, by: cornered ? "b00.00" : "bc");
        var reloads = loose.HoistCount > 0; // (a pylon, or a battery designed without its hoist, has no reload of its own: its salvo and the lift-out are checked)
        var gate = s.Onto(deck, small ? "t15_15" : "t31_0", "NOT Gate"); // (its wire to the plate's corner port clear of the hole: a launch ray meets a wire)
        s.Wire(gate, plate);
        var hoistName = _designs.TryGetValue(name, out var dz3) && dz3.Design.MissileMeasure() is { } mh ? WeaponDesign.HoistFor(mh) : "Reload Hoist S";
        var hoist = s.Onto(deck, small ? "b15_0" : "b31_31", hoistName, "back"); // (beside the socket's room, under the floor)
        var rack = s.Onto(hoist, "front", shipRackName, "top");
        for (var k = 0; k < 4; k++)
            s.Onto(rack, $"lug{k}", shipMissile, "lug");
        if (reloads) // (a Proud socket has no Chute A, and nothing aboard takes a hand-off)
            s.Link("chute", hoist, plate, ConstructHoists.HandPort, "Chute A");
        Construct? stand;
        string? whyStand;
        try
        {
            stand = ConstructBuild.Build(world, ConstructBuild.ParseBlueprint(s.Text(), "missile-check-stand.json"), ConstructWorld.Ground(World.Query, 0, 0) + new Vector3(0, 6, 0), Quaternion.Identity, out whyStand);
        }
        catch (Exception e)
        {
            (stand, whyStand) = (null, e.Message);
        }
        if (stand == null)
        {
            Say(false, $"the test stand doesn't build: {whyStand}");
            return fails;
        }
        stand.Pinned = true;
        stand.Dirty = true;
        stand.Rebuild();
        for (var t = 0; t < 2 * World.TickRate && stand.ModSockets.Length > 0 && ModuleCut.Wants(stand.ModSockets[0]); t++)
            world.Step(World.Query, World.TickDt);
        const int si = 0;
        Say(stand.ModSockets.Length == 1 && stand.ModSockets[si].InTheWay < 0 && (!reloads || stand.HoistCount == 1),
            $"the stand: a Module Socket {mb.W}x{mb.L}, {style}, {stand.ModSockets[si].Depth:0.00} m deep (the battery needs {depth:0.00}), its room {(stand.ModSockets[si].InTheWay < 0 ? "clear" : $"blocked by the {stand.DefOf(stand.ModSockets[si].InTheWay).Name}")}, {stand.HoistCount} hand-off hoist");

        var strict = ConstructEdits.SeatPose(stand, stand.ModSockets[si], loose, plug, out _, out _, out var seatRot, out var seatPos)
            ?? ModuleSockets.FitRefusal(stand, si, loose, ModuleSockets.ModuleOfPart(loose, plug), seatRot, seatPos, byHand: false, creative: false);
        Say(strict == null, $"it fits as Survival fits it: {strict ?? "yes"}");
        var edits = new ConstructEdits();
        var shotsBefore = 0;
        if (edits.FitBody(world, 255, stand, si, loose, plug) is { } why)
        {
            Say(false, $"won't fit: {why}");
            return fails;
        }
        stand.Rebuild();
        ref var sock = ref stand.ModSockets[si];
        var fitted = sock.Module >= 0 ? stand.Modules[sock.Module] : default;
        Say(sock.Module >= 0 && !fitted.Bridged && !sock.WrongKind && sock.InTheWay < 0, $"fitted clean: module {sock.Module}, bridged {fitted.Bridged}, wrong kind {sock.WrongKind}, in the way {sock.InTheWay}");

        // What the hoists load, and the missiles where they stand.
        // (found again after every run: a launch or a move renumbers the parts)
        (List<int> Launchers, List<int> Magazines, int Ship) Racks()
        {
            // (a launcher is a rack the battery's own hoist loads, or any rack of a battery with no hoist; a magazine is the rest)
            var loaded = new HashSet<int>();
            for (var k = 0; k < stand.HoistCount; k++)
                if (stand.Hoists[k].Plate == CHoist.NoPlate)
                    for (var t = 0; t < stand.Hoists[k].TargetCount; t++)
                        loaded.Add(stand.Hoists[k].Targets[t]);
            var (l, g, ship) = (new List<int>(), new List<int>(), -1);
            for (var i = 0; i < stand.PartCount; i++)
                if (stand.DefOf(i).Logic == CLogic.BombRack)
                {
                    if (ModuleSockets.ModuleOfPart(stand, i) < 0)
                        ship = i;
                    else if (loaded.Count > 0 && !loaded.Contains(i))
                        g.Add(i);
                    else
                        l.Add(i);
                }
            return (l, g, ship);
        }
        var (launchers, magazines, shipRack) = Racks();
        int Held(int r)
        {
            Span<ushort> held = stackalloc ushort[ConstructOrdnance.MaxHeld];
            return r < 0 ? 0 : ConstructOrdnance.Held(stand, r, held);
        }
        int Sum(List<int> rs) => rs.Sum(Held);
        string Hoists()
        {
            var parts = new List<string>();
            for (var k = 0; k < stand.HoistCount; k++)
            {
                var h = stand.Hoists[k];
                parts.Add($"{(h.Plate != CHoist.NoPlate ? "hand-off" : "battery")} hoist loads {h.TargetCount} rack(s) ({string.Join(", ", Enumerable.Range(0, h.TargetCount).Select(t => stand.DefOf(h.Targets[t]).Name))}), {ConstructHoists.InMagazine(stand, h)} in its magazine");
            }
            return string.Join("; ", parts);
        }
        Console.WriteLine($"[weapon]      {Hoists()}");
        var handoff = Enumerable.Range(0, stand.HoistCount).Any(k => stand.Hoists[k].Plate != CHoist.NoPlate && stand.Hoists[k].TargetCount > 0);
        var own = Enumerable.Range(0, stand.HoistCount).Any(k => stand.Hoists[k].Plate == CHoist.NoPlate && stand.Hoists[k].TargetCount == launchers.Count);
        Say(launchers.Count > 0 && (!reloads || handoff && own), $"{launchers.Count} launcher rack(s) and {magazines.Count} magazine rack(s): the battery's hoist loads every launcher {own}, the ship's hoist hands off to it {handoff}");
        var loaded0 = Sum(launchers);
        var mag0 = Sum(magazines);
        var ship0 = Held(shipRack);

        // The salvo (Data 1 always on: one press), the reload from the magazine and the hand-off, over the run.
        var launched = 0;
        var firstSalvo = 0;
        var maxShut = 0;
        for (var t = 0; t < (int)(seconds * World.TickRate); t++)
        {
            world.Step(World.Query, World.TickDt);
            for (var k = 0; k < world.FireCount; k++)
                if (world.Fires[k].Kind == CFireKind.ShellOut && world.Fires[k].Body == stand.Id && world.Fires[k].Muzzle == (byte)ShellKind.Missile)
                {
                    launched++;
                    if (t < 3 * World.TickRate)
                        firstSalvo++;
                }
            if (t == 3 * World.TickRate)
            {
                stand.Rebuild();
                maxShut = Sum(Racks().Launchers);
            }
        }
        stand.Rebuild();
        (launchers, magazines, shipRack) = Racks();
        var loaded1 = Sum(launchers);
        var mag1 = Sum(magazines);
        var ship1 = Held(shipRack);
        foreach (var r in launchers)
            if (ConstructOrdnance.Problem(world, stand, r) is { } trouble)
                Console.WriteLine($"[weapon]      {stand.DefOf(r).Name} (part {r}): {trouble}");
        Say(firstSalvo == loaded0 && maxShut == 0, $"the plate's Data 1 lets the salvo go: {firstSalvo} of {loaded0} missiles in 3 s, {maxShut} left on the launchers (each door or hatch opened for its own)");
        if (reloads)
            Say(loaded1 > 0, $"its own hoist loads the launchers again from its magazine: {loaded1} loaded after {seconds:0} s");
        if (reloads)
            Say(ship1 < ship0 && launched == firstSalvo, $"the ship's hoist hands missiles up through the plate: the ship's rack {ship0} -> {ship1}, the battery's magazine {mag0} -> {mag1}, its launchers {loaded0} -> 0 -> {loaded1}, {launched - firstSalvo} launched after the salvo (none: a held input fires once)");
        Console.WriteLine($"[weapon]      {Hoists()}");
        Say(loaded1 + mag1 + launched == loaded0 + mag0 + (ship0 - ship1), $"every missile is somewhere: {loaded1} + {mag1} on the battery and {launched} launched = {loaded0} + {mag0} it had and {ship0 - ship1} handed up");

        // Lifted out whole, and fitted again.
        var count0 = stand.PartCount;
        if (edits.CutModule(world, 255, stand, si, out var piece, out var count) is { } cut || piece == null)
        {
            Say(false, "won't come off");
            return fails;
        }
        stand.Rebuild();
        piece.Rebuild();
        Say(piece.RackCount == launchers.Count + magazines.Count && stand.RackCount == 1 && stand.ModSockets[si].Module < 0, $"cut off whole: {count} parts and {piece.RackCount} rack(s) in one body, the stand left with {stand.RackCount} rack(s) ({count0} parts before)");
        var plug2 = ConstructEdits.RootPlug(piece);
        piece.Pos += new Vector3(0, 0.5f, 0);
        var again = plug2 < 0 ? "no root plug" : edits.FitBody(world, 255, stand, si, piece, plug2);
        stand.Rebuild();
        Say(again == null && stand.ModSockets[si].Module >= 0 && stand.RackCount == launchers.Count + magazines.Count + 1, $"fitted again: {again ?? "seated"}, {stand.RackCount} rack(s), {Hoists()}");
        _ = shotsBefore;
        return fails;
    }

    /// <summary>--parts: each part of a loose module in its plug's frame, and which ways its -z and +y face.</summary>
    private static void Dump(Construct c, int plug)
    {
        static string Dir(Vector3 v) => MathF.Abs(v.X) > 0.5f ? (v.X > 0 ? "+x" : "-x") : MathF.Abs(v.Y) > 0.5f ? (v.Y > 0 ? "+y" : "-y") : v.Z > 0 ? "+z" : "-z";
        var o = c.Parts[plug].Pos;
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            c.PartBounds(i, out var mn, out var mx);
            Console.WriteLine($"[weapon]      part {i,3} {c.DefOf(i).Name,-40} at {p.Pos - o:0.00} fwd(-z) {Dir(Rot24.Apply(p.Rot, -Vector3.UnitZ))} up(+y) {Dir(Rot24.Apply(p.Rot, Vector3.UnitY))} +x {Dir(Rot24.Apply(p.Rot, Vector3.UnitX))} bounds {mn - o:0.00}..{mx - o:0.00}");
        }
    }
}
