using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// What a Spider's stinger jab does to what it meets besides a person (four-concepts neon/05 section 5.5; the jab itself is the Spider's
/// melee, Melee.cs). Server only, from <see cref="Game.ServerMelee"/> when no person was in reach; the first that fits:
/// <list type="bullet">
/// <item>A routed link (a cable, a pipe, a conveyor): cut where the stinger met it, until mended by hand (ConstructRoutes.Damage).</item>
/// <item>A door (or a leaf of one): shorted. A shut door jumps open and an open one slams shut, and for <see cref="ConstructShorts.Ms"/> it
/// answers nothing: F, its wires, the bulkheads (ConstructDoors.Locked). Landing gear and docking hatches are left alone.</item>
/// <item>A machine or anything else that takes power: shorted, stopped for <see cref="ConstructShorts.Ms"/>, and <see cref="ShortDamage"/> HP.</item>
/// <item>A design's hull, wall or fitting with a service run under it: the run's power and data cables are cut (ShipNetworkState.Hit), until spliced.</item>
/// </list>
/// A suited person is holed instead of stung through (<see cref="SpiderHoleSuit"/>).
/// </summary>
public sealed partial class Game
{
    public const float ShortDamage = 10f; // a shorted machine's own hurt (a jab alone never wrecks a sound machine)
    public const float SuitStingDamage = 2f; // a suited person stung: the suit takes it, and leaks (Eva.Leak)

    /// <summary>Server: a Spider's jab from <paramref name="origin"/> along <paramref name="dir"/> on a construct part. True when it did something.</summary>
    private bool SpiderStingParts(Player attacker, Vector3 origin, Vector3 dir, float reach)
    {
        if (!Constructs.Raycast(origin, dir, reach, out var hit) || hit.Body is not { } c || hit.SlotPlus1 > 0)
            return false;
        if (hit.RoutePlus1 > 0)
        {
            var route = hit.RoutePlus1 - 1;
            if (route >= c.RouteCount || !ConstructRoutes.Damage(Constructs, c, route, hit.RouteSeg, 1e6f))
                return false;
            SandboxHands.Notices.Add((attacker.Id, $"Stung through a {ConstructRoutes.Name(c.Routes[route].Type)}: cut until it's mended"));
            return true;
        }
        var k = hit.Part;
        if ((uint)k >= (uint)c.PartCount || c.Parts[k].Broken)
            return false;
        if (ConstructDoor.EventDoor(c, k) is var door and >= 0 && c.Parts[door].D.Door is { Gear: 0, Dock: false })
            return ShortDoor(attacker, c, door);
        var d = c.Parts[k].D;
        if (d.Electric || d.Role is PartRole.Battery or PartRole.Generator)
        {
            ConstructShorts.Add(c, k);
            Constructs.DamagePart(c, k, ShortDamage, out _, raw: true);
            c.Wake();
            Constructs.Events.Add($"construct {c.Id}: {attacker.Name}'s Spider shorted the {StungName(c, k)} ({ConstructShorts.Ms / 1000} s)");
            SandboxHands.Notices.Add((attacker.Id, $"Shorted the {StungName(c, k)}: it's dead for {ConstructShorts.Ms / 1000} s"));
            return true;
        }
        if (c.NetState is { } S)
        {
            var cuts = S.Cuts;
            ShipNetworkState.Hit(c, hit.Point, ShipNetworkState.HitDamage, ShipNetworkState.CutPower | ShipNetworkState.CutData);
            if (S.Cuts != cuts)
            {
                SandboxHands.Notices.Add((attacker.Id, "Stung through the service cables behind it: cut until spliced"));
                return true;
            }
        }
        return false;
    }

    /// <summary>Server: door part <paramref name="door"/> (and the leaves linked to it) shorted: it jumps the other way and holds there.</summary>
    private bool ShortDoor(Player attacker, Construct c, int door)
    {
        if (c.DoorOf(door) is not (var k and >= 0))
            return false;
        if (ConstructShorts.Shorted(c, door))
        {
            ConstructShorts.Add(c, door); // (stung again: the short starts over)
            SandboxHands.Notices.Add((attacker.Id, "That door's panel is already shorted"));
            return true;
        }
        var open = !ConstructDoors.TargetOpen(c, door);
        ConstructDoors.Command(Constructs, c, k, open);
        ConstructShorts.Add(c, door);
        for (var l = 0; l < c.LinkCount; l++)
        {
            ref var ln = ref c.Links[l];
            var other = ln.A == door ? ln.B : ln.B == door ? ln.A : -1;
            if (other >= 0 && c.DoorOf(other) is var m and >= 0 && c.Doors[m].Part == other && !ConstructDoors.Locked(c, other))
            {
                ConstructDoors.Command(Constructs, c, m, open);
                ConstructShorts.Add(c, other);
            }
        }
        if (open)
            ShipRooms.Forced(c, door); // (a door shorted open stays open: the bulkheads leave a forced door alone a while)
        c.Wake();
        Constructs.Events.Add($"construct {c.Id}: {attacker.Name}'s Spider shorted the {StungName(c, door)} {(open ? "open" : "shut")}");
        SandboxHands.Notices.Add((attacker.Id, $"Shorted the {StungName(c, door)}: it {(open ? "jumped open" : "slammed shut")} and won't answer for {ConstructShorts.Ms / 1000} s"));
        return true;
    }

    /// <summary>What a player calls a stung part (a design's element by its shown name, not its key).</summary>
    private static string StungName(Construct c, int part) => DesignParts.ShownName(c.DefOf(part)) ?? LogicText.Name(c, part);

    /// <summary>Server: a Spider's jab holed <paramref name="victim"/>'s space suit: its air goes in <see cref="Eva.LeakSeconds"/> until a locker mends it.</summary>
    private void SpiderHoleSuit(Player victim)
    {
        if ((victim.Eva & Eva.Leak) != 0)
            return;
        victim.Eva |= Eva.Leak;
        BroadcastRoster();
        SandboxHands.Notices.Add((victim.Id, $"SUIT HOLED: its air goes in {Eva.LeakSeconds:0} s. Get to air, or hang it up at a Space Suit Locker to mend it"));
    }

    /// <summary>Does a Spider's jab hole this person's suit instead of stinging them: a person who breathes, suited.</summary>
    private static bool StingsSuit(Player victim) => Eva.Breathes(victim) && (victim.Eva & Eva.Suit) != 0;
}

public sealed partial class Game
{
    /// <summary>Checks only (<c>--design-check NAME --spider-cut --net --sting</c>): a jab's effect on parts, as the server's melee calls it.</summary>
    internal bool CheckSpiderSting(Player attacker, Vector3 origin, Vector3 dir) => SpiderStingParts(attacker, origin, dir, SpiderStingReach);

    /// <summary>Checks only: a jab holing <paramref name="victim"/>'s suit.</summary>
    internal void CheckHoleSuit(Player victim) => SpiderHoleSuit(victim);
}
