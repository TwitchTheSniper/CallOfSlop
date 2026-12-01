using System.Numerics;

namespace CallOfSlop;

public static partial class DesignCheck
{
    /// <summary>
    /// <c>--design-check NAME --spider-cut --net --sting</c>: a Spider's stinger on a real host with a joined client (GameSpiderSting.cs). The
    /// client's Spider stands on the ship; the host's jab is aimed at one of its doors, a powered part and a wall over a service run in turn,
    /// and the host's own player, suited, is holed. Each effect is read on the host and on the client.
    /// </summary>
    private static void SpiderStingNet(Run run, Game server, Game a, Player sp, Construct ship, Action<Game, Game, double> pump)
    {
        var w = server.Constructs;
        var cs = a.Constructs.Get(ship.Id);
        // A jab at part k: from 0.5 m off its middle, along whichever of the six ways the ray meets it first.
        bool Jab(int k, Func<ConstructHit, bool> meets, out string how)
        {
            var mid = ConstructRender.PartCentre(ship, k);
            foreach (var d in (ReadOnlySpan<Vector3>)[Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ])
            {
                var dW = Vector3.Transform(d, ship.Rot);
                var from = mid - dW * 0.5f;
                if (!w.Raycast(from, dW, Game.SpiderStingReach, out var hit, only: ship) || !meets(hit))
                    continue;
                how = $"from {d}";
                return server.CheckSpiderSting(sp, from, dW);
            }
            how = "no way in reach meets it";
            return false;
        }
        // A door.
        ship.EnsureDoors();
        var door = -1;
        for (var i = 0; i < ship.PartCount && door < 0; i++)
            if (ConstructDoor.EventDoor(ship, i) == i && ship.Parts[i].D.Door is { Gear: 0, Dock: false } && !ConstructDoors.IsMoving(ship, i) && !ConstructDoors.Locked(ship, i))
                door = i;
        if (door < 0)
            run.Fail("--sting: no door on the ship");
        else
        {
            var was = ConstructDoors.TargetOpen(ship, door);
            var jabbed = Jab(door, h => h.RoutePlus1 == 0 && ConstructDoor.EventDoor(ship, h.Part) == door, out var how);
            var now = ConstructDoors.TargetOpen(ship, door);
            var f = ConstructDoors.Use(w, ship, door);
            pump(server, a, 2.5);
            var client = cs != null && cs.DoorOf(door) >= 0 ? ConstructDoors.TargetOpen(cs, door).ToString() : "no copy";
            Console.WriteLine($"[sting] door {ship.Parts[door].D.Name} (part {door}, {how}): stung {jabbed}, {(was ? "open" : "shut")} -> {(now ? "open" : "shut")}; F then: \"{f}\"; the client's copy heads {(client == "True" ? "open" : client == "False" ? "shut" : client)}");
            if (!jabbed || now == was)
                run.Fail("--sting: the door didn't jump");
            if (f == null || !f.Contains("shorted"))
                run.Fail("--sting: F still worked the shorted door");
            if (client != now.ToString())
                run.Fail("--sting: the client's door isn't the host's");
        }
        // A powered part (not a door).
        var machine = -1;
        for (var i = 0; i < ship.PartCount && machine < 0; i++)
            if (ship.Parts[i].D.Electric && !ship.Parts[i].Broken && ConstructDoor.EventDoor(ship, i) < 0)
                machine = i;
        if (machine < 0)
            Console.WriteLine("[sting] no powered part on the ship (skipped)");
        else
        {
            var hp = ship.Parts[machine].Health;
            var jabbed = Jab(machine, h => h.RoutePlus1 == 0 && h.Part == machine, out var how);
            Console.WriteLine($"[sting] powered part {ship.Parts[machine].D.Name} (part {machine}, {how}): stung {jabbed}, shorted {ConstructShorts.Shorted(ship, machine)} ({ConstructShorts.SecondsLeft(ship, machine):0} s), on {ConstructPower.On(ship, machine)}, health {hp:0} -> {ship.Parts[machine].Health:0}");
            if (jabbed && (!ConstructShorts.Shorted(ship, machine) || ConstructPower.On(ship, machine)))
                run.Fail("--sting: the stung part isn't shorted");
        }
        // A wall over a service run.
        if (ship.NetState is { } S)
        {
            var cutsWas = S.Cuts;
            var stung = false;
            for (var e = 0; e < S.N.Edges.Count && !stung; e++)
            {
                var ed = S.N.Edges[e];
                if (!ed.Power || S.EdgeCut[e] != 0)
                    continue;
                var (na, nb) = (S.N.Nodes[ed.A], S.N.Nodes[ed.B]);
                var midL = new Vector3((float)(na.X + nb.X) * 0.5f, (float)(na.Y + nb.Y) * 0.5f, (float)(na.Z + nb.Z) * 0.5f);
                var mid = ship.ToWorld(midL);
                foreach (var d in (ReadOnlySpan<Vector3>)[Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ])
                {
                    var dW = Vector3.Transform(d, ship.Rot);
                    var from = mid - dW * 0.6f;
                    if (!w.Raycast(from, dW, Game.SpiderStingReach, out var hit, only: ship) || hit.RoutePlus1 > 0 || ConstructDoor.EventDoor(ship, hit.Part) >= 0 || ship.Parts[hit.Part].D.Electric)
                        continue;
                    if (server.CheckSpiderSting(sp, from, dW))
                    {
                        Console.WriteLine($"[sting] a wall ({ship.Parts[hit.Part].D.Name}) over run {e} ({ShipNetworkState.FrameOf(S, e):0} frame): cut bits {S.EdgeCut[e]}, cuts {cutsWas} -> {S.Cuts}; the alarm \"{S.Alarm}\"");
                        stung = true;
                        break;
                    }
                }
            }
            pump(server, a, 2.5);
            Console.WriteLine($"[sting] the client's network: {cs?.NetState?.Cuts ?? -1} cut run(s), the host's {S.Cuts}");
            if (!stung)
                run.Fail("--sting: no wall over a service run took a jab");
            else if (cs?.NetState?.Cuts != S.Cuts)
                run.Fail("--sting: the client's cut runs aren't the host's");
        }
        // The host's own player, suited, holed.
        if (server.Local is { } host)
        {
            if (!host.Alive)
                server.SelfTestRespawn(host, 0);
            host.Eva |= Eva.Suit;
            host.SuitAir = Eva.SuitSeconds;
            server.CheckHoleSuit(host);
            pump(server, a, 3);
            var seen = a.Players.TryGetValue(host.Id, out var hc) ? hc.Eva : (byte)255;
            Console.WriteLine($"[sting] the host's suit holed (alive {host.Alive}, breathes {Eva.Breathes(host)}): Eva {host.Eva} (client's copy {seen}), air {host.SuitAir:0} of {Eva.SuitSeconds:0} s after 3 s; HUD \"{Eva.AirLine(host, false)}\"");
            if ((seen & Eva.Leak) == 0 || seen == 255)
                run.Fail("--sting: the client doesn't see the holed suit");
            if (host.SuitAir > Eva.SuitSeconds - Eva.SuitSeconds / Eva.LeakSeconds * 2)
                run.Fail("--sting: the holed suit isn't losing its air");
        }
        try
        {
            Directory.Delete(Path.Combine(Path.GetTempPath(), $"CallOfSlop-spider-cut-{Environment.ProcessId}"), true);
        }
        catch (IOException)
        {
        }
    }
}
