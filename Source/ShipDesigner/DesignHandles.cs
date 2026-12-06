using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// A room's drag handles in the Interior tab (Karl, 2026-11-28): one on each wall and its top to size it along that axis, and two arrows
/// on its top to move it across or along the ship. Where they sit and what a drag along one does are here, so the page
/// (<c>Api.Handles</c> and the <c>dragRoom</c> op) and the game's editor (UiShipDesignerHandles.cs) show and do the same, and another
/// view of the rooms (a plan) can take the same handles.
/// </summary>
public static class DesignHandles
{
    /// <summary>
    /// One handle: its kind (<c>x0</c>, <c>x1</c>, <c>z0</c>, <c>z1</c> a wall, <c>top</c> its ceiling, <c>mx</c> and <c>mz</c> the move
    /// arrows), where it sits in the world, the world direction a drag along it follows (a wall's outward normal, up, or the move axis)
    /// and its axis on the plan (0 across, 1 along, 2 up).
    /// </summary>
    public readonly record struct Handle(string Kind, double[] At, double[] Dir, int Axis);

    /// <summary>The smallest a room is sized to by a handle: a metre on the plan (as the edge drag), 2.2 m high (as setRoom).</summary>
    public const double MinSide = 1, MinHeight = 2.2;

    /// <summary>The handles of a room, in world space, at its walls as drawn (a room out to the hull reaches the skin).</summary>
    public static List<Handle> ForRoom(ShipDesign d, Room r)
    {
        var b = d.Box(r);
        var st = d.Stacked;
        // Across: out to the skin for a room out to the hull. Along: the run-on ends as drawn (Span; the plan on a stacked ship).
        var o = r.ToHull ? DesignScene.Outer(d, r) : b;
        double x0 = Math.Min(r.X0, o[0]), x1 = Math.Max(r.X1, o[1]);
        var (v0, v1) = st ? (r.Z0, r.Z1) : (Math.Min(r.Z0, o[4]), Math.Max(r.Z1, o[5]));
        // Up: from its floor to its ceiling (a stacked deck's floor faces the bow at b[5], rising towards b[4]).
        double f = st ? b[5] : b[2], c = st ? b[4] : b[3];
        double xm = (x0 + x1) / 2, vm = (v0 + v1) / 2, um = (f + c) / 2;
        double[] W(double x, double v, double u) => st ? [x, v, u] : [x, u, v];
        double[] Up() => st ? [0, 0, -1] : [0, 1, 0];
        double[] Along(double s) => st ? [0, s, 0] : [0, 0, s];
        var list = new List<Handle>(7)
        {
            new("x0", W(x0, vm, um), [-1, 0, 0], 0),
            new("x1", W(x1, vm, um), [1, 0, 0], 0),
        };
        // A run-on end follows the hull and can't be dragged (setRoom's checkboxes say so): no handle for it.
        if (!(r.RunOn && r.ToHull && !st))
            list.Add(new("z0", W(xm, v0, um), Along(-1), 1));
        if (!(r.RunAft && r.ToHull && !st))
            list.Add(new("z1", W(xm, v1, um), Along(1), 1));
        list.Add(new("top", W(xm, vm, c), Up(), 2));
        // The move arrows stand on its top, from its middle.
        list.Add(new("mx", W(xm, vm, c), [1, 0, 0], 0));
        if (!((r.RunOn || r.RunAft) && r.ToHull && !st))
            list.Add(new("mz", W(xm, vm, c), Along(1), 1));
        return list;
    }

    /// <summary>The page's form: <c>[{"kind":..,"at":[x,y,z],"dir":[x,y,z],"axis":n}, ...]</c>, or <c>[]</c> for no such room.</summary>
    public static string Json(ShipDesign d, int roomId)
    {
        var r = d.RoomById(roomId);
        if (r is null)
            return "[]";
        var sb = new StringBuilder("[");
        var first = true;
        foreach (var h in ForRoom(d, r))
        {
            sb.Append(first ? "" : ",").Append("{\"kind\":\"").Append(h.Kind).Append("\",\"at\":[").Append(string.Join(',', h.At.Select(ShipDesign.S)))
              .Append("],\"dir\":[").Append(string.Join(',', h.Dir.Select(ShipDesign.S))).Append("],\"axis\":").Append(h.Axis);
            sb.Append('}');
            first = false;
        }
        return sb.Append(']').ToString();
    }

    /// <summary>
    /// The <c>setRoom</c> fields for a drag of <paramref name="delta"/> metres along a handle's direction, from the room as it was when
    /// grabbed (<paramref name="x0"/> to <paramref name="height"/>: its plan and its clear height as the scene gives them). A wall moves
    /// and the far one stays put; the top sets its height; an arrow moves the whole room. Snapped to 25 cm, and never smaller than
    /// <see cref="MinSide"/> or <see cref="MinHeight"/>.
    /// </summary>
    public static JsonObject Drag(string kind, double delta, double x0, double x1, double z0, double z1, double height)
    {
        var s = Math.Round(delta * 4) / 4;
        var o = new JsonObject();
        switch (kind)
        {
            case "x0": o["x0"] = Math.Min(x0 - s, x1 - MinSide); break; // (its direction is outward: dragging out moves x0 down)
            case "x1": o["x1"] = Math.Max(x1 + s, x0 + MinSide); break;
            case "z0": o["z0"] = Math.Min(z0 - s, z1 - MinSide); break;
            case "z1": o["z1"] = Math.Max(z1 + s, z0 + MinSide); break;
            case "top": o["height"] = Math.Max(MinHeight, Math.Round((height + s) * 4) / 4); break;
            case "mx": o["x0"] = x0 + s; o["x1"] = x1 + s; break;
            case "mz": o["z0"] = z0 + s; o["z1"] = z1 + s; break;
            default: throw new InvalidOperationException("no such handle");
        }
        return o;
    }
}
