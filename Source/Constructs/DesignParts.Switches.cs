using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// Room light switches (Karl, 2026-11-28: "room lights can be turned on and off", by a wall switch, the helm and logic wires alike).
/// Each lit room of a design (its ceiling strips, <c>room{n}.lights</c>, and its room light bars) gets a light switch on the wall inside its
/// first door: a Toggle (<c>room{n}.switch</c>, on at the spawn), which F flips and whose input takes wires like any toggle's (a pulse in
/// flips it). Beside each of the room's other doors a button (<c>room{n}.button{k}</c>) is wired into it, so the lights can be worked from
/// either end. A room with no door has its switch on its first wall. The room's lamps light while its switch is on
/// (<see cref="DesignLightSwitches"/>); its strips' glow follows it in the design shader (each switch a glow group: the glow vertices'
/// alpha, <see cref="LookBuilder.Regroup"/>), and the baked light takes the room's lamps out or puts them back (ShipLightBake.Local).
/// The helm's room lights list flips them from the seat (UiRoomLights.cs).
/// </summary>
public static partial class DesignParts
{
    private const float SwitchUp = 1.25f; // its middle over the floor (m)
    private const float SwitchBeside = 0.3f; // from the door's edge to the switch's middle (m)
    private const int MaxSwitchJoins = 3; // hidden joins a switch's buttons may go through (four buttons each), one input kept free

    private static IEnumerable<int> AddSwitches(Steps st)
    {
        var (d, els) = (st.D, st.Els);
        if (d.Rooms.Count == 0)
            yield break;
        // The rooms whose lamps a switch can work: the lit rooms and the rooms with a room light bar.
        var lit = new SortedSet<int>();
        foreach (var e in els)
            if (e.LightRoom >= 0)
                lit.Add(e.LightRoom);
        if (lit.Count == 0)
            yield break;
        if (d.Stacked)
        {
            Console.WriteLine($"[design] \"{d.Name}\" is stacked: its rooms' lights have no switches yet (always on)");
            yield break;
        }
        var group = 0;
        var made = 0;
        DesignScene.Check? check = null;
        foreach (var ri in lit)
        {
            if (++group > MaxLightGroups)
            {
                Console.WriteLine($"[design] \"{d.Name}\": past {MaxLightGroups} switched rooms, {DesignScene.Name(d.Rooms[ri])} and the rest stay lit (no switch)");
                break;
            }
            var r = d.Rooms[ri];
            check ??= st.Check ??= DesignScene.Run(d);
            var shell = els.FindIndex(e => e.Kind == "floor" && (e.Id == $"room{ri}" || e.Id == $"room{ri}.h0" || e.Id.StartsWith($"room{ri}.", StringComparison.Ordinal)));
            var box = d.Box(r); // [x0, x1, floor, ceiling, z0, z1]
            var spots = new List<(Vector3 At, Vector3 Into)>();
            foreach (var q in DesignScene.DoorsOf(d, r, check.Doors))
            {
                if (DesignScene.IsHole(q) || DesignScene.IsWindow(q))
                    continue; // (a shaft's or a hatch's hole, a window: no wall beside it to take a switch)
                var leaf = LeafAt(els, q);
                if (SwitchBy(q, box, leaf) is { } spot)
                    spots.Add(spot);
            }
            if (spots.Count == 0)
            {
                // (no door of its own: its first wall's middle, at the x0 end)
                spots.Add((new Vector3((float)box[0] + 0.012f, (float)box[2] + SwitchUp, (float)(box[4] + box[5]) * 0.5f), Vector3.UnitX));
            }
            var sw = Plate(els, $"room{ri}.switch", $"{DesignScene.Name(r)} light switch", "roomswitch", spots[0], true);
            els[sw].LightRoom = ri;
            els[sw].LightGroup = group;
            if (shell >= 0)
                Weld(els, shell, sw);
            // A switch takes four inputs and keeps one for the player's own wires: past three buttons they go into hidden joins (OR gates, as
            // the relays are) beside it, four a join, the joins into the switch.
            var buttons = spots.Count - 1;
            if (buttons > MaxSwitchJoins * 4)
            {
                Console.WriteLine($"[design] \"{d.Name}\": {DesignScene.Name(r)} has {spots.Count} doorways: past {MaxSwitchJoins * 4} buttons, the rest get none");
                buttons = MaxSwitchJoins * 4;
            }
            var joins = new List<int>();
            for (var k = 1; k <= buttons; k++)
            {
                var b = Plate(els, $"room{ri}.button{k}", $"{DesignScene.Name(r)} light button", "roombutton", spots[k], false);
                els[b].LightRoom = ri;
                if (shell >= 0)
                    Weld(els, shell, b);
                var to = sw;
                if (buttons > 3)
                {
                    if ((k - 1) % 4 == 0)
                    {
                        var at = Mid(els[sw]) - spots[0].Into * 0.05f + Vector3.UnitY * (0.08f * (joins.Count + 1)); // (in the wall behind it)
                        els.Add(new Element { Id = $"room{ri}.join{joins.Count}", Kind = "logic", Name = "relay", Fn = "relay", Kg = LogicKg * 0.2f, BoxMin = at - new Vector3(0.03f), BoxMax = at + new Vector3(0.03f), NoCollider = true });
                        joins.Add(els.Count - 1);
                        Weld(els, sw, els.Count - 1);
                        els[^1].Wires.Add(sw);
                    }
                    to = joins[^1];
                }
                SwitchWire(els, b, to, ri, k);
            }
            // Its lamps and glow follow it: the lights element, its room light bars, and the room's own shells (its strips).
            foreach (var e in els)
            {
                if (e.LightRoom == ri && e.Fn == "roomlights")
                    e.LightGroup = group;
                if (e.Mesh != null && (e.LightRoom == ri && e.Fn == "roomlights" || e.Kind == "floor" && (e.Id == $"room{ri}" || e.Id.StartsWith($"room{ri}.", StringComparison.Ordinal))))
                    e.Mesh.Regroup(group);
            }
            made++;
            yield return els.Count;
        }
        Console.WriteLine($"[design] \"{d.Name}\": {made} room light switches");
    }

    /// <summary>The door leaf element hung in doorway <paramref name="q"/> (its look's middle within the doorway's half of its foot), or null: an open doorway.</summary>
    private static Element? LeafAt(List<Element> els, double[] q)
    {
        var foot = new Vector3((float)q[0], (float)q[1], (float)q[2]);
        var half = (float)DesignScene.DoorHalf(q);
        foreach (var e in els)
        {
            if (e.Kind != "door" || e.Door == null || e.Mesh is not { Pos.Count: > 0 } look)
                continue;
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            for (var i = 0; i + 2 < look.Pos.Count; i += 3)
            {
                var p = new Vector3(look.Pos[i], look.Pos[i + 1], look.Pos[i + 2]);
                (lo, hi) = (Vector3.Min(lo, p), Vector3.Max(hi, p));
            }
            var mid = (lo + hi) * 0.5f;
            if (MathF.Abs(mid.X - foot.X) < half && MathF.Abs(mid.Z - foot.Z) < half && mid.Y > foot.Y && lo.Y < foot.Y + 0.5f)
                return e;
        }
        return null;
    }

    /// <summary>
    /// Where a switch goes by doorway <paramref name="q"/> (Check.Doors: its foot's middle and its clearance either side) of the room of
    /// <paramref name="box"/>: on the wall the doorway is in, past its clearance by <see cref="SwitchBeside"/>, on the latch side of the
    /// leaf <paramref name="door"/> hung in it (away from where a slide door goes or a swing door hangs; an open doorway: either),
    /// <see cref="SwitchUp"/> over the floor. Null: no wall either side within the room.
    /// </summary>
    private static (Vector3 At, Vector3 Into)? SwitchBy(double[] q, double[] box, Element? door)
    {
        var foot = new Vector3((float)q[0], (float)q[1], (float)q[2]);
        // Its wall: the room's side its foot is nearest (x0 or x1: a wall along z; z0 or z1: along x).
        double dx = Math.Min(Math.Abs(foot.X - box[0]), Math.Abs(foot.X - box[1])), dz = Math.Min(Math.Abs(foot.Z - box[4]), Math.Abs(foot.Z - box[5]));
        var acrossX = dx <= dz; // (the wall stands at an x)
        var along = acrossX ? Vector3.UnitZ : Vector3.UnitX;
        var wall = acrossX ? (Math.Abs(foot.X - box[0]) <= Math.Abs(foot.X - box[1]) ? box[0] : box[1]) : (Math.Abs(foot.Z - box[4]) <= Math.Abs(foot.Z - box[5]) ? box[4] : box[5]);
        var into = acrossX ? (wall == box[0] ? Vector3.UnitX : -Vector3.UnitX) : (wall == box[4] ? Vector3.UnitZ : -Vector3.UnitZ);
        var half = (float)DesignScene.DoorHalf(q);
        // The latch side: away from the slide's way, or from the swing's hinge.
        var prefer = 1f;
        if (door?.Door is { } dd)
        {
            prefer = dd.Slide ? -MathF.Sign(Vector3.Dot(ConstructParts.DirVector(dd.Axis), along)) : -MathF.Sign(Vector3.Dot(dd.Pivot - foot, along));
            if (prefer == 0)
                prefer = 1;
        }
        double a0 = acrossX ? box[4] : box[0], a1 = acrossX ? box[5] : box[1];
        foreach (var side in new[] { prefer, -prefer })
        {
            var at = foot + along * side * (half + SwitchBeside - 0.1f); // (its clearance is 10 cm past the leaf's edge)
            var u = Vector3.Dot(at, along);
            if (u < a0 + 0.1 || u > a1 - 0.1)
                continue;
            at = acrossX ? at with { X = (float)wall } : at with { Z = (float)wall };
            at += into * (0.06f + 0.012f); // (in from the room's box past its shell's lining, a plate's half depth proud of it)
            at.Y = (float)box[2] + SwitchUp;
            return (at, into);
        }
        return null;
    }

    /// <summary>A switch or button plate on a wall at <paramref name="spot"/> (its face towards the room), with a look and a small collider (F finds it).</summary>
    private static int Plate(List<Element> els, string id, string name, string fn, (Vector3 At, Vector3 Into) spot, bool isSwitch)
    {
        var (at, into) = spot;
        var side = Vector3.Abs(Vector3.Cross(into, Vector3.UnitY));
        var depth = Vector3.Abs(into);
        var half = side * (isSwitch ? 0.045f : 0.035f) + Vector3.UnitY * (isSwitch ? 0.065f : 0.035f) + depth * 0.012f;
        var m = new DesignMesh();
        var (b0, b1) = (at - half, at + half);
        m.Box(b0.X, b0.Y, b0.Z, b1.X, b1.Y, b1.Z, "#d9dcd6"); // (the plate)
        var rocker = side * 0.016f + Vector3.UnitY * (isSwitch ? 0.026f : 0.016f) + depth * 0.008f;
        var rc = at + into * 0.016f;
        m.Box(rc.X - rocker.X, rc.Y - rocker.Y, rc.Z - rocker.Z, rc.X + rocker.X, rc.Y + rocker.Y, rc.Z + rocker.Z, isSwitch ? "#f2f2ee" : "#4fa3d9"); // (its rocker, or the button)
        var e = new Element { Id = id, Kind = "logic", Name = name, Fn = fn, Kg = 0.2f, BoxMin = Vector3.Min(b0, rc - rocker), BoxMax = Vector3.Max(b1, rc + rocker), Mesh = new LookBuilder() };
        for (var t = 0; t < m.Tris; t++)
            e.Mesh.AddTri(m, t, Vector3.One, new Vector3(float.NaN));
        els.Add(e);
        return els.Count - 1;
    }

    /// <summary>A button's wire into its room's switch: straight when near, else through hidden relays as the systems' wires go (<see cref="RelayStep"/>).</summary>
    private static void SwitchWire(List<Element> els, int from, int to, int room, int k)
    {
        var (a, b) = (Mid(els[from]), Mid(els[to]));
        var n = Math.Max(0, (int)MathF.Ceiling(Vector3.Distance(a, b) / RelayStep) - 1);
        var prev = from;
        for (var j = 1; j <= n; j++)
        {
            var at = Vector3.Lerp(a, b, j / (float)(n + 1));
            els.Add(new Element { Id = $"room{room}.relay{k}.{j}", Kind = "logic", Name = "relay", Fn = "relay", Kg = LogicKg * 0.2f, BoxMin = at - new Vector3(0.03f), BoxMax = at + new Vector3(0.03f), NoCollider = true });
            Weld(els, prev, els.Count - 1);
            els[prev].Wires.Add(els.Count - 1);
            prev = els.Count - 1;
        }
        els[prev].Wires.Add(to);
    }

    private static void RegisterSwitches(KindTable k)
    {
        k.Fn("roomswitch", _ => ToggleStart());
        k.Fn("roombutton", _ => Bare("Button"));
    }

    private static ConstructPartDef ToggleStart()
    {
        var d = Bare("Toggle");
        d.Config = [.. d.Config.Select(x => x.Id == CfgKey.StartOn ? x.Copy(dflt: 1) : x)]; // (the room lit from the spawn)
        ConstructConfig.ForRoomSwitch(d); // (and the room's colour and brightness: its lighting panel, the configure tool)
        return d;
    }

    /// <summary>The room a light switch part works, as the helm's list names it ("" for a part that is no switch).</summary>
    public static string SwitchRoom(ConstructPartDef d) =>
        ElementOf(d) is { Fn: "roomswitch" } e ? e.Name.EndsWith(" light switch", StringComparison.Ordinal) ? e.Name[..^" light switch".Length] : e.Name : "";

    /// <summary>A design part's room light switch link: the room whose switch works it (-1 none), its glow group, and whether it is that switch.</summary>
    public static (int Room, int Group, bool IsSwitch) LightOf(ConstructPartDef d)
    {
        if (ElementOf(d) is not { } e)
            return (-1, 0, false);
        return (e.LightRoom, e.LightGroup, e.Fn == "roomswitch");
    }
}
