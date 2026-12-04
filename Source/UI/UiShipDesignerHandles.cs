using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;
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

    // ---------- one look for every handle (Sean, 2026-12-04, UI review step 3 J): move = arrow, size = block on a stalk, turn = ring;
    // coloured by the ship's axis they act along (across red, up green, along blue), hover yellow, all sized by HandleScale.

    private const uint HandleHot = 0xffff40;

    /// <summary>The colour of a handle acting along (or, for a ring, about) <paramref name="dir"/>: the ship's axis nearest it.</summary>
    private Vector3 AxisTint(Vector3 dir) => Lin(HandleCols[ShipAxis(dir)]);

    /// <summary>The ship's axis nearest a scene direction: 0 across, 1 along, 2 up (a Stacked ship runs along y and up -z).</summary>
    private int ShipAxis(Vector3 dir)
    {
        float ax = MathF.Abs(dir.X), ay = MathF.Abs(dir.Y), az = MathF.Abs(dir.Z);
        if (ax >= ay && ax >= az)
            return 0;
        return (ay >= az) != Stacked ? 2 : 1;
    }

    /// <summary>The ship's axis nearest <paramref name="dir"/>, as a drag tag says it.</summary>
    private string AxisName(Vector3 dir) => ShipAxis(dir) switch { 0 => "across", 1 => "along", _ => "up" };

    /// <summary>An arrow in a handle's own frame (y along it, 1 = HandleScale): both ways about its middle, or one way out from 0.</summary>
    private static void HandleArrow(GB b, Matrix4x4 m, bool both)
    {
        var y0 = both ? 0f : 0.8f;
        b.M = Matrix4x4.CreateTranslation(0, y0, 0) * m;
        b.Cylinder(0.035f, 1.6f, 8);
        b.M = Matrix4x4.CreateTranslation(0, y0 + 0.95f, 0) * m;
        b.Cone(0.13f, 0.32f, 12);
        if (!both)
            return;
        b.M = Matrix4x4.CreateRotationX(MathF.PI) * Matrix4x4.CreateTranslation(0, -0.95f, 0) * m;
        b.Cone(0.13f, 0.32f, 12);
    }

    /// <summary>A size handle in its own frame: a block standing on a stalk out along y.</summary>
    private static void HandleBlock(GB b, Matrix4x4 m)
    {
        b.M = Matrix4x4.CreateTranslation(0, 0.09f, 0) * m;
        b.Box(0.18f, 0.18f, 0.18f, 0, 0, 0); // (Fable, step 3: 60% of the old block, so it reads with the arrows)
        b.M = Matrix4x4.CreateTranslation(0, -0.2f, 0) * m;
        b.Cylinder(0.035f, 0.6f, 8); // (as thick as an arrow's shaft)
    }

    private string _dragTag = "";

    /// <summary>A drag's value, shown in a small tag beside the pointer while the drag lasts (the bottom tip keeps its hint).</summary>
    private void DragTag(string text)
    {
        _dragTag = text;
    }

    /// <summary>The tag is up: set by a drag that is still going (a drag sets it only when its value changes, so it is kept till the release).</summary>
    private bool DragTagShown => _dragTag.Length > 0 && ImGui.IsMouseDown(ImGuiMouseButton.Left) && (_drag != null || _gizmoAxis >= 0 || _planDrag != null);

    private static string Signed(double v) => (v > 0 ? "+" : v < 0 ? "-" : "") + Fmt(Math.Abs(v));

    /// <summary>The drag tag, by the pointer.</summary>
    private void DragTagDraw(ImDrawListPtr dl, float2 mouse)
    {
        if (!DragTagShown)
        {
            _dragTag = "";
            return;
        }
        ImGui.PushFont(FontMono, 13);
        var sz = ImGui.CalcTextSize(_dragTag);
        var p0 = mouse + new float2(18 * _scale, 12 * _scale);
        var pad = new float2(6 * _scale, 3 * _scale);
        dl.AddRectFilled(p0 - pad, p0 + sz + pad, Sd8(ThGlass with { W = 0.94f }), 3 * _scale);
        dl.AddRect(p0 - pad, p0 + sz + pad, Sd8(ThAmber with { W = 0.7f }), 3 * _scale, ImDrawFlags.None, 1);
        dl.AddText(p0, Sd8(ThText), _dragTag);
        ImGui.PopFont();
    }

    private bool HandlesOn => _sdMode == "interior" && _selKind == "room" && _roomTool == "move" && _mergeFrom == 0 && _placingRiser == null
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
                if (ToScreen(p + V(h.Dir) * 0.09f * HandleScale(V(h.At))) is not { } c) // (the block's middle: HandleBlock)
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
            DragTag(eh.Part == "out" ? $"{Fmt(Math.Max(DesignHandles.ExtMinDepth, ed + s))} m out" : $"{Fmt(Math.Max(DesignHandles.ExtMinWidth, ew + s))} m wide");
            return;
        }
        DragCmd(cmd);
        DragTag(d.Kind switch
        {
            "top" => $"{Fmt(Math.Max(DesignHandles.MinHeight, d.H0 + s))} m high",
            "mx" => $"{Signed(s)} m across",
            "mz" => $"{Signed(s)} m along",
            "x0" or "x1" => $"{Fmt(Math.Max(DesignHandles.MinSide, d.Rx1 - d.Rx0 + s))} m across",
            _ => $"{Fmt(Math.Max(DesignHandles.MinSide, d.Rz1 - d.Rz0 + s))} m long",
        });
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
                HandleArrow(b, m, true);
            else
                HandleBlock(b, m);
            var g = b.Geo();
            _rhGeos.Add(g);
            var lit = i == _rhHover || (_drag is { What: "handle" } dd && dd.Kind == h.Kind);
            yield return new DesignObj
            {
                Geo = g, Tint = lit ? Lin(HandleHot) : AxisTint(V(h.Dir)), Unlit = true, DepthTest = false, Transparent = true, Alpha = 0.95f, Order = 10, NoCut = true,
            };
        }
    }
}
