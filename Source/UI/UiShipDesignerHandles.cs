using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// A picked room's drag handles in the Interior tab (Karl, 2026-11-28), as the page draws them: a block on each wall and its top sizes
/// it along that axis, two arrows on its top move it. Where they sit and what a drag does are the designer's own
/// (<see cref="DesignHandles"/>, the <c>dragRoom</c> op); this file draws them, picks them by their place on screen and drags them.
/// </summary>
public sealed partial class Ui
{
    private List<DesignHandles.Handle> _rh = [];
    private object? _rhDoc; // the scene the handles were laid from
    private int _rhRoom, _rhHover = -1;
    private double[]? _rhExt; // an extension's handle: the extension as grabbed (depth, width, t)
    private readonly List<DesignGeo> _rhGeos = [];

    // Across, along, up: the move arrows' colours (GizmoObjs).
    private static readonly uint[] HandleCols = [0xff3653, 0x2c8fff, 0x8adb00];

    private bool HandlesOn => _sdMode == "interior" && _selKind == "room" && _mounting == null && _mergeFrom == 0 && _placingRiser == null
                              && _linking == null && _sd != null;

    /// <summary>The handles of the picked room, laid again only when the scene or the pick changes.</summary>
    private void LayHandles()
    {
        if (!HandlesOn)
        {
            _rh.Clear();
            _rhRoom = 0;
            return;
        }
        if (_rhDoc == _sdDoc && _rhRoom == _selId)
            return;
        _rhDoc = _sdDoc;
        _rhRoom = _selId;
        var r = _sd!.Design.RoomById(_selId);
        _rh = r == null ? [] : DesignHandles.ForRoom(_sd.Design, r);
    }

    private static Vector3 V(double[] a) => new((float)a[0], (float)a[1], (float)a[2]);

    private float HandleScale(Vector3 at) => MathF.Max(0.6f, Vector3.Distance(_camPos, at) * 0.045f);

    /// <summary>Where a handle is drawn: a wall's block just off its wall, the arrows a little over the top.</summary>
    private Vector3 HandleDrawn(DesignHandles.Handle h)
    {
        var at = V(h.At);
        var s = HandleScale(at);
        if (h.Kind[0] == 'm')
            return at + (Stacked ? -Vector3.UnitZ : Vector3.UnitY) * 0.2f * s;
        return at + V(h.Dir) * 0.45f * s;
    }

    /// <summary>The handle under the mouse (within 12 px of a block, or of an arrow's shaft), or -1.</summary>
    private void HandlesHover(float2 mouse, bool free)
    {
        _rhHover = -1;
        LayHandles();
        if (!free || _drag != null || _rh.Count == 0)
            return;
        var best = 12 * _scale;
        for (var i = 0; i < _rh.Count; i++)
        {
            var h = _rh[i];
            var p = HandleDrawn(h);
            float dd;
            if (h.Kind[0] == 'm')
            {
                var half = V(h.Dir) * 1.13f * HandleScale(V(h.At));
                if (ToScreen(p - half) is not { } a || ToScreen(p + half) is not { } b)
                    continue;
                dd = SegDist(mouse, a, b);
            }
            else
            {
                if (ToScreen(p + V(h.Dir) * 0.05f * HandleScale(V(h.At))) is not { } c)
                    continue;
                dd = MathF.Sqrt((mouse.X - c.X) * (mouse.X - c.X) + (mouse.Y - c.Y) * (mouse.Y - c.Y)) - 4 * _scale;
            }
            if (dd < best)
            {
                best = dd;
                _rhHover = i;
            }
        }
    }

    private static string HandleTip(string kind) => DesignHandles.ExtOf(kind) is { } e ? e.Part switch
    {
        "out" => "Drag to size this extension: further out, or in.",
        _ => "Drag to move this end of the extension along the wall: it grows or shrinks that way.",
    } : kind switch
    {
        "x0" or "x1" => "Drag to move this wall: the room grows or shrinks across the ship.",
        "z0" or "z1" => "Drag to move this wall: the room grows or shrinks along the ship.",
        "top" => "Drag up or down to set the room's height.",
        "mx" => "Drag to move the room across the ship.",
        _ => "Drag to move the room along the ship.",
    };

    /// <summary>A press on the hovered handle: a drag along its line, from the room as it is now.</summary>
    private void HandleGrab(float2 mouse)
    {
        var h = _rh[_rhHover];
        var room = ById(Arr(S, "rooms"), _selId);
        if (!Found(room))
            return;
        var (o, d) = RayAt(mouse);
        var at = V(h.At);
        var dir = V(h.Dir);
        _drag = new SdDrag
        {
            What = "handle", Id = _selId, Kind = h.Kind, At = at, Dir = dir, T0 = AxisParam(at, dir, o, d) ?? 0, Last = double.NaN,
            Rx0 = D(room, "x0"), Rx1 = D(room, "x1"), Rz0 = D(room, "z0"), Rz1 = D(room, "z1"), H0 = D(room, "height"), X0 = mouse.X, Y0 = mouse.Y,
        };
        _rhExt = h.Ext;
        _dragFirst = true;
    }

    /// <summary>The drag's step: how far along the handle's line the mouse is, sent as one <c>dragRoom</c> a change.</summary>
    private void HandleDragMove(SdDrag d, float2 m)
    {
        var (o, dir) = RayAt(m);
        if (AxisParam(d.At, d.Dir, o, dir) is not { } t)
            return;
        var s = Math.Round((t - d.T0) * 4) / 4;
        if (s == d.Last)
            return;
        d.Last = s;
        var cmd = new JsonObject
        {
            ["op"] = "dragRoom", ["light"] = true, ["id"] = d.Id, ["handle"] = d.Kind, ["d"] = s,
            ["x0"] = d.Rx0, ["x1"] = d.Rx1, ["z0"] = d.Rz0, ["z1"] = d.Rz1, ["height"] = d.H0,
        };
        if (DesignHandles.ExtOf(d.Kind) is { } eh && _rhExt is [var ed, var ew, var et])
        {
            cmd["ed"] = ed;
            cmd["ew"] = ew;
            cmd["et"] = et;
            DragCmd(cmd);
            _sdTip = eh.Part == "out" ? $"{Fmt(Math.Max(DesignHandles.ExtMinDepth, ed + s))} m out" : $"{Fmt(Math.Max(DesignHandles.ExtMinWidth, ew + s))} m wide";
            return;
        }
        DragCmd(cmd);
        _sdTip = d.Kind switch
        {
            "top" => $"{Fmt(Math.Max(DesignHandles.MinHeight, d.H0 + s))} m high",
            "mx" or "mz" => $"moved {Fmt(s)} m",
            "x0" or "x1" => $"{Fmt(Math.Max(DesignHandles.MinSide, d.Rx1 - d.Rx0 + s))} m across",
            _ => $"{Fmt(Math.Max(DesignHandles.MinSide, d.Rz1 - d.Rz0 + s))} m long",
        };
    }

    private IEnumerable<DesignObj> HandleObjs()
    {
        foreach (var g in _rhGeos)
            ShipDesignerRenderer.Free(g);
        _rhGeos.Clear();
        for (var i = 0; i < _rh.Count; i++)
        {
            var h = _rh[i];
            var s = HandleScale(V(h.At));
            var m = Matrix4x4.CreateScale(s) * FromTo(Vector3.UnitY, V(h.Dir)) * Matrix4x4.CreateTranslation(HandleDrawn(h));
            var b = new GB();
            if (h.Kind[0] == 'm')
            {
                // An arrow both ways: a shaft and a head at each end.
                b.M = m;
                b.Cylinder(0.035f, 1.6f, 8);
                foreach (var e in new[] { 0.95f, -0.95f })
                {
                    b.M = Matrix4x4.CreateTranslation(0, e, 0) * m;
                    b.Box(0.24f, 0.3f, 0.24f, 0, 0, 0);
                }
            }
            else
            {
                b.M = Matrix4x4.CreateTranslation(0, 0.05f, 0) * m;
                b.Box(0.3f, 0.3f, 0.3f, 0, 0, 0);
                b.M = Matrix4x4.CreateTranslation(0, -0.25f, 0) * m;
                b.Cylinder(0.03f, 0.5f, 6);
            }
            var g = b.Geo();
            _rhGeos.Add(g);
            var lit = i == _rhHover || (_drag is { What: "handle" } dd && dd.Kind == h.Kind);
            yield return new DesignObj
            {
                Geo = g, Tint = Lin(lit ? 0xffff40u : HandleCols[h.Axis]), Unlit = true, DepthTest = false, Transparent = true, Alpha = 0.95f, Order = 10, NoCut = true,
            };
        }
    }
}
