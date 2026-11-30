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
    public readonly record struct Handle(string Kind, double[] At, double[] Dir, int Axis, double[]? Ext = null);

    /// <summary>An extension's handle kind (Karl, 2026-11-30: "make it easier to change the shape of rooms"): <c>ext:I:out</c> its far
    /// face (a wall one's depth, an up one's rise), <c>ext:I:a</c> and <c>ext:I:b</c> its two ends along the wall (its width, the other end
    /// staying put). Its handle carries the extension as grabbed, <c>[depth, width, t]</c>.</summary>
    public static string ExtKind(int i, string part) => $"ext:{i}:{part}";

    /// <summary>An extension handle's index and part, or null for a room's own handle.</summary>
    public static (int I, string Part)? ExtOf(string kind)
    {
        var w = kind.Split(':');
        return w.Length == 3 && w[0] == "ext" && int.TryParse(w[1], out var i) ? (i, w[2]) : null;
    }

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
        // Its extensions (a room out to the hull draws none): a block on each one's far face and at either end of a wall one's base.
        if (!r.ToHull)
            for (var i = 0; i < r.Exts.Count; i++)
            {
                var e = r.Exts[i];
                if (DesignScene.ExtAt(d, r, e) is not { } x)
                    continue;
                double[] ext = [e.Depth, e.Width, e.T];
                if (x.Up)
                {
                    list.Add(new(ExtKind(i, "out"), x.P(0, e.Depth, (x.L0 + x.L1) / 2), Up(), 2, ext));
                    continue;
                }
                var alongZ = e.Side is "x0" or "x1";
                double[] outDir = e.Side switch { "x0" => [-1, 0, 0], "x1" => [1, 0, 0], "z0" => Along(-1), _ => Along(1) };
                double[] Side(double sg) => alongZ ? Along(sg) : [sg, 0, 0];
                var h = (x.S1 - x.S0) / 2;
                list.Add(new(ExtKind(i, "out"), x.P(0, e.Depth, x.Hgt / 2), outDir, alongZ ? 0 : 1, ext));
                list.Add(new(ExtKind(i, "a"), x.P(-h, e.Depth / 2, x.Hgt / 2), Side(-1), alongZ ? 1 : 0, ext));
                list.Add(new(ExtKind(i, "b"), x.P(h, e.Depth / 2, x.Hgt / 2), Side(1), alongZ ? 1 : 0, ext));
            }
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
            if (h.Ext is { } ext)
                sb.Append(",\"ext\":[").Append(string.Join(',', ext.Select(ShipDesign.S))).Append(']');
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

    /// <summary>The smallest an extension is sized to by a handle (setExt's own limits).</summary>
    public const double ExtMinDepth = 0.25, ExtMinWidth = 0.5, ExtMaxDepth = 12;

    /// <summary>
    /// The <c>setExt</c> fields for a drag of an extension's handle (<see cref="ExtKind"/>) <paramref name="delta"/> metres along it, from the
    /// extension as grabbed (<paramref name="depth"/>, <paramref name="width"/>, <paramref name="t"/>) on a wall <paramref name="len"/> long:
    /// its far face moves its depth; an end moves that end of its base along the wall, the other end staying where it was. Snapped to 25 cm.
    /// </summary>
    public static JsonObject DragExt(string part, double delta, double depth, double width, double t, double len)
    {
        var s = Math.Round(delta * 4) / 4;
        var o = new JsonObject();
        if (part == "out")
        {
            o["depth"] = Math.Clamp(depth + s, ExtMinDepth, ExtMaxDepth);
            return o;
        }
        // Its base along the wall, from the wall's low end (as ExtSpan lays it).
        var w = Math.Min(width, len);
        var s0 = (len - w) * t;
        var s1 = s0 + w;
        if (part == "a")
            s0 = Math.Clamp(s0 - s, 0, Math.Max(0, s1 - ExtMinWidth)); // (its direction is the wall's low way: dragging out lowers its start)
        else if (part == "b")
            s1 = Math.Clamp(s1 + s, Math.Min(len, s0 + ExtMinWidth), len);
        else
            throw new InvalidOperationException("no such handle");
        var nw = s1 - s0;
        o["width"] = nw;
        o["t"] = len - nw > 1e-6 ? Math.Clamp(s0 / (len - nw), 0, 1) : 0.5;
        return o;
    }
}
