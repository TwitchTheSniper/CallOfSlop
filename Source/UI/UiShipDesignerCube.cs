using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Ship Designer's view cube (Sean, 2026-12-02): a small cube in the yard's top right corner that turns with the camera, its faces
/// named for the ship's sides, so the side being worked on is plain at a glance. The design's axes (ShipDesign.cs): x across, +x
/// starboard; y up; z along the ship, the bow at the smallest z. Clicking a face swings the camera round to look at that side, keeping
/// its distance and target. Not drawn in Plan, whose deck view has its own frame.
/// </summary>
public sealed partial class Ui
{
    // The six faces: outward normal, label. (Order fixes nothing; only the faces turned to the camera are drawn.)
    private static readonly (Vector3 N, string Label)[] CubeFaces =
    [
        (new Vector3(0, 0, -1), "FORE"),
        (new Vector3(0, 0, 1), "AFT"),
        (new Vector3(1, 0, 0), "STARBOARD"),
        (new Vector3(-1, 0, 0), "PORT"),
        (new Vector3(0, 1, 0), "TOP"),
        (new Vector3(0, -1, 0), "BOTTOM"),
    ];

    private readonly float2[] _cubeQuad = new float2[4];
    private int _cubeHover = -1;

    private float CubeHalf => 24 * _scale;
    private float2 CubeCentre(float2 min, float2 max) => new(max.X - 14 * _scale - CubeHalf * 1.75f, min.Y + 14 * _scale + CubeHalf * 1.75f);

    /// <summary>A face's corners on screen for the camera <paramref name="view"/>, round <paramref name="c"/>, and how squarely it faces
    /// the camera (view-space z of its normal: above 0 turned towards it).</summary>
    private float CubeFace(in Matrix4x4 view, int f, float2 c)
    {
        var n = CubeFaces[f].N;
        // Two edge directions in the face's plane: any axis not along n, then their cross.
        var u = MathF.Abs(n.Y) > 0.5f ? Vector3.UnitX : Vector3.UnitY;
        var v = Vector3.Cross(n, u);
        var a = CubeHalf;
        for (var k = 0; k < 4; k++)
        {
            var su = k is 0 or 3 ? -1 : 1;
            var sv = k < 2 ? -1 : 1;
            var p = Vector3.TransformNormal(n + su * u + sv * v, view);
            _cubeQuad[k] = new float2(c.X + p.X * a, c.Y - p.Y * a);
        }
        return Vector3.TransformNormal(n, view).Z;
    }

    private static bool InQuad(float2[] q, float2 m)
    {
        // Convex: the point is on the same side of every edge.
        var sign = 0f;
        for (var k = 0; k < 4; k++)
        {
            var a = q[k];
            var b = q[(k + 1) & 3];
            var cr = (b.X - a.X) * (m.Y - a.Y) - (b.Y - a.Y) * (m.X - a.X);
            if (MathF.Abs(cr) < 1e-4f)
                continue;
            if (sign == 0)
                sign = MathF.Sign(cr);
            else if (MathF.Sign(cr) != sign)
                return false;
        }
        return true;
    }

    /// <summary>The cube's mouse: an invisible button over its corner (so the yard doesn't orbit or pick under it), the face under the
    /// mouse and a click's swing. Called before the yard reads the mouse.</summary>
    private void ViewCubeInput(float2 min, float2 max, float2 mouse)
    {
        _cubeHover = -1;
        if (Plan || !_sdLoaded)
            return;
        var c = CubeCentre(min, max);
        var r = CubeHalf * 1.75f;
        var back = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(c - new float2(r, r));
        var hit = ImGui.InvisibleButton("##sdcube"u8, new float2(2 * r, 2 * r));
        var hot = ImGui.IsItemHovered();
        ImGui.SetCursorScreenPos(back);
        if (!hot && !hit)
            return;
        var view = Matrix4x4.CreateLookAt(_camPos, _camTarget, Vector3.UnitY);
        for (var f = 0; f < CubeFaces.Length; f++)
            if (CubeFace(view, f, c) > 0.05f && InQuad(_cubeQuad, mouse))
            {
                _cubeHover = f;
                break;
            }
        if (_cubeHover < 0)
            return;
        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        ImGuiSafe.WrappedTooltip($"Look at the {CubeFaces[_cubeHover].Label.ToLowerInvariant()} side", 300 * _scale);
        if (hit)
            CubeSwing(CubeFaces[_cubeHover].N);
    }

    /// <summary>The camera swung round its target to look along -<paramref name="n"/> at the face, its distance kept. Straight up or
    /// down keeps the present heading (the orbit's own limit, a hair off the pole, so the view's up stays defined).</summary>
    private void CubeSwing(Vector3 n)
    {
        var off = _camPos - _camTarget;
        var dist = off.Length();
        if (MathF.Abs(n.Y) > 0.5f)
        {
            var theta = MathF.Atan2(off.X, off.Z);
            var phi = n.Y > 0 ? 0.0001f : MathF.PI - 0.0001f;
            _camPos = _camTarget + dist * new Vector3(MathF.Sin(phi) * MathF.Sin(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Cos(theta));
        }
        else
            _camPos = _camTarget + n * dist;
    }

    /// <summary>The cube drawn for this frame's camera: only the faces turned to it, each named, the hovered one in amber.</summary>
    private void ViewCubeDraw(ImDrawListPtr dl, float2 min, float2 max)
    {
        if (Plan || !_sdLoaded)
            return;
        var c = CubeCentre(min, max);
        ImGui.PushFont(FontHead, 12 * _scale);
        for (var f = 0; f < CubeFaces.Length; f++)
        {
            var facing = CubeFace(_sdView, f, c);
            if (facing <= 0.02f)
                continue;
            var hot = f == _cubeHover;
            var fill = hot ? new ImColor8(92, 64, 30, 215) : new ImColor8(37, 50, 62, (byte)(140 + 70 * facing));
            ImDrawListExtensions.AddQuadFilled(dl, in _cubeQuad[0], in _cubeQuad[1], in _cubeQuad[2], in _cubeQuad[3], fill);
            ImDrawListExtensions.AddQuad(dl, in _cubeQuad[0], in _cubeQuad[1], in _cubeQuad[2], in _cubeQuad[3],
                hot ? new ImColor8(242, 153, 46, 255) : new ImColor8(70, 90, 108, 230), 1f * _scale);
            if (facing < 0.25f)
                continue; // (a face seen edge on: no room for its name)
            // The name flat at the face's middle, sized to the face's width on screen (a face seen at a slant gets a smaller name).
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            foreach (var q in _cubeQuad)
            {
                x0 = MathF.Min(x0, q.X);
                x1 = MathF.Max(x1, q.X);
                y0 = MathF.Min(y0, q.Y);
                y1 = MathF.Max(y1, q.Y);
            }
            var label = CubeFaces[f].Label;
            var ts = ImGui.CalcTextSize(label);
            var fit = MathF.Min(1f, MathF.Min((x1 - x0) * 0.86f / MathF.Max(1, ts.X), (y1 - y0) * 0.8f / MathF.Max(1, ts.Y)));
            var size = ImGui.GetFontSize() * fit;
            if (size < 6.5f * _scale)
                continue;
            var tw = ts * fit;
            var at = new float2((x0 + x1 - tw.X) * 0.5f, (y0 + y1 - tw.Y) * 0.5f);
            var a = (byte)(110 + 145 * Math.Clamp((facing - 0.25f) / 0.6f, 0, 1));
            var col = hot ? new ImColor8(255, 236, 205, a) : new ImColor8(200, 212, 222, a);
            dl.AddText(ImGui.GetFont(), size, at, col, label);
        }
        ImGui.PopFont();
    }

    // ---------- the tool rail (Sean, 2026-12-04, UI review step 3 I)

    /// <summary>The Hull tab's tool for a picked body and the Interior tab's for a picked room: "" free, "move" (arrows, handles).</summary>
    private string _hullTool = "move", _roomTool = "move";

    /// <summary>What the rail acts on now: "piece", "hull", "room", or null (no rail).</summary>
    private string? RailKind =>
        !_sdLoaded || Plan || _sd == null ? null
        : _sdMode == "pieces" && _selKind == "piece" && PtPiece is { At: null } && _pickRoomFor == 0 ? "piece"
        : _sdMode == "hull" && _selKind == "hull" && _selStation < 0 ? "hull"
        : _sdMode == "interior" && _selKind == "room" && _mergeFrom == 0 && _placingRiser == null && _linking == null ? "room"
        : null;

    private string RailTool(string kind) => kind switch { "piece" => _ptTool, "hull" => _hullTool, _ => _roomTool };

    // The rail's tools: key, name, glyph (drawn), what it does for a piece, a body and a room ("" where it doesn't apply).
    private static readonly (string Tool, string Key, string Name)[] RailTools =
        [("", "G", "Free"), ("move", "W", "Move"), ("rotate", "E", "Rotate"), ("corners", "T", "Corners")];

    /// <summary>What a tool does for this kind, or why it can't (Ok false).</summary>
    private (bool Ok, string Text) RailUse(string kind, string tool) => (kind, tool) switch
    {
        ("piece", "") => (true, "Drag the piece anywhere on the skin."),
        ("piece", "move") => (true, "Arrows slide it up the hull or along it."),
        ("piece", "rotate") => (true, "A ring turns it on the skin."),
        ("piece", "corners") => PtWindow(PtPiece) ? (true, "Drag its corners and bend its edges.") : (false, "Only a hull window has corners."),
        ("hull", "") => (true, "No arrows: drag a blue ring to move a station."),
        ("hull", "move") => (true, "Arrows move the body across, up or along."),
        ("hull", "rotate") => (false, "A body doesn't turn: it always runs along the ship."),
        ("room", "") => (true, "Drag the room to move it, near an edge to size it."),
        ("room", "move") => (true, "Arrows move the room; blocks size it."),
        ("room", "rotate") => (false, "A room doesn't turn: it runs along the ship."),
        _ => (false, "Only a hull window has corners."),
    };

    /// <summary>A tool picked, from the rail or its key: a piece's own tools (W again: Free), a body's arrows, a room's handles.</summary>
    private void RailSet(string tool)
    {
        if (RailKind is not { } kind)
            return;
        var (ok, why) = RailUse(kind, tool);
        if (!ok)
        {
            Toast(why);
            return;
        }
        switch (kind)
        {
            case "piece":
                if (tool.Length == 0)
                {
                    if (_ptTool.Length > 0 && !_vLinks)
                        Rebuild(); // (its link shows again: DrawScene)
                    _ptTool = "";
                    _ptPicked = -1;
                    _sdTip = ModeTip;
                }
                else
                    SetPieceTool(tool);
                break;
            case "hull":
                _hullTool = tool.Length > 0 && _hullTool == tool ? "" : tool;
                PlaceGizmo();
                break;
            default:
                _roomTool = tool.Length > 0 && _roomTool == tool ? "" : tool;
                break;
        }
    }

    /// <summary>
    /// One rail of square tool buttons at the yard's left, top (under Interior's views): a glyph, its key in the corner, lit amber when on,
    /// dimmed (with why in its tooltip) where it doesn't apply. It replaces the text buttons under the cube and the Hull tab's always-on arrows.
    /// </summary>
    private void ToolRail(float2 min, float top)
    {
        if (RailKind is not { } kind)
            return;
        var on = RailTool(kind);
        var sz = 34 * _scale;
        var gap = 4 * _scale;
        var x = min.X + 10 * _scale;
        var y = top;
        var dl = ImGui.GetWindowDrawList();
        var back = ImGui.GetCursorScreenPos();
        foreach (var (tool, key, name) in RailTools)
        {
            if (tool == "corners" && kind != "piece")
                continue; // (bodies and rooms have no corners: not even dimmed)
            var (ok, text) = RailUse(kind, tool);
            var p0 = new float2(x, y);
            ImGui.SetCursorScreenPos(p0);
            var hit = ImGui.InvisibleButton($"##sdrail{tool}", new float2(sz, sz));
            var hot = ImGui.IsItemHovered();
            var lit = on == tool;
            var p1 = p0 + new float2(sz, sz);
            dl.AddRectFilled(p0, p1, Sd8(lit ? ThSurfaceOn : hot && ok ? ThSurfaceHot : ThSurface with { W = 0.92f }), 3 * _scale);
            dl.AddRect(p0, p1, Sd8(lit ? ThAmber : ThLine), 3 * _scale, ImDrawFlags.None, lit ? 1.5f * _scale : 1);
            var col = !ok ? ThDim with { W = 0.45f } : lit ? ThAmber : hot ? ThText : ThDim;
            RailGlyph(dl, tool, p0 + new float2(sz * 0.45f, sz * 0.45f), sz * 0.48f, Sd8(col)); // (a little up and left: the key sits bottom right)
            ImGui.PushFont(FontMono, 11);
            var ks = ImGui.CalcTextSize(key);
            dl.AddText(p1 - ks - new float2(3 * _scale, 2 * _scale), Sd8(ok ? ThDim : ThDim with { W = 0.45f }), key);
            ImGui.PopFont();
            if (hot)
                ImGuiSafe.WrappedTooltip($"{name} [{key}]: {text}", 320 * _scale);
            if (hit)
                RailSet(tool);
            y += sz + gap;
        }
        ImGui.SetCursorScreenPos(back);
    }

    /// <summary>A tool's glyph, drawn, about <paramref name="s"/> across round <paramref name="c"/>.</summary>
    private void RailGlyph(ImDrawListPtr dl, string tool, float2 c, float s, ImColor8 col)
    {
        var t = MathF.Max(1.2f, 1.6f * _scale);
        float2 P(float x, float y) => c + new float2(x * s, y * s);
        void Head(float2 tip, float2 dir)
        {
            var n = new float2(-dir.Y, dir.X);
            var h = s * 0.2f;
            dl.AddTriangleFilled(tip, tip - dir * h + n * h * 0.6f, tip - dir * h - n * h * 0.6f, col);
        }
        switch (tool)
        {
            case "":
            {
                // A pointer.
                float2[] q = [P(-0.3f, -0.5f), P(-0.3f, 0.32f), P(-0.08f, 0.13f), P(0.07f, 0.47f), P(0.19f, 0.42f), P(0.04f, 0.08f), P(0.32f, 0.08f)];
                for (var i = 0; i < q.Length; i++)
                    dl.AddLine(q[i], q[(i + 1) % q.Length], col, t);
                break;
            }
            case "move":
                dl.AddLine(P(-0.42f, 0), P(0.42f, 0), col, t);
                dl.AddLine(P(0, -0.42f), P(0, 0.42f), col, t);
                Head(P(0.5f, 0), new float2(1, 0));
                Head(P(-0.5f, 0), new float2(-1, 0));
                Head(P(0, 0.5f), new float2(0, 1));
                Head(P(0, -0.5f), new float2(0, -1));
                break;
            case "rotate":
            {
                const int n = 14;
                float a0 = -0.6f, a1 = MathF.PI * 1.35f, r = 0.4f;
                for (var i = 0; i < n; i++)
                {
                    float u = a0 + (a1 - a0) * i / n, v = a0 + (a1 - a0) * (i + 1) / n;
                    dl.AddLine(P(r * MathF.Cos(u), r * MathF.Sin(u)), P(r * MathF.Cos(v), r * MathF.Sin(v)), col, t);
                }
                Head(P(r * MathF.Cos(a1), r * MathF.Sin(a1)) + new float2(-MathF.Sin(a1), MathF.Cos(a1)) * (s * 0.12f), new float2(-MathF.Sin(a1), MathF.Cos(a1)));
                break;
            }
            default:
            {
                // An outline with a block on each corner.
                float2[] q = [P(-0.38f, -0.3f), P(0.38f, -0.3f), P(0.38f, 0.3f), P(-0.38f, 0.3f)];
                for (var i = 0; i < 4; i++)
                    dl.AddLine(q[i], q[(i + 1) % 4], col, t * 0.8f);
                var b = s * 0.09f;
                foreach (var k in q)
                    dl.AddRectFilled(k - new float2(b, b), k + new float2(b, b), col);
                break;
            }
        }
    }

    /// <summary>
    /// Frame and the View menu under the cube (Sean, 2026-12-04, UI review step 1 C), right-aligned to it: Frame does what F does; View
    /// is a popup of ticks for what the 3D view shows. With All socket links off (the default) only the picked piece's link is drawn.
    /// Not in Plan, which keeps its own Fit the deck. Returns the screen y under the row.
    /// </summary>
    private float ViewMenuInput(float2 min, float2 max)
    {
        var y = min.Y + 14 * _scale + CubeHalf * 3.5f + 8 * _scale;
        if (Plan || !_sdLoaded)
            return y;
        var st = ImGui.GetStyle();
        var frameW = ImGui.CalcTextSize("Frame [F]").X + 2 * st.FramePadding.X;
        var viewW = ImGui.CalcTextSize("View").X + 3 * st.FramePadding.X + 10 * _scale;
        var x1 = CubeCentre(min, max).X + CubeHalf * 1.75f;
        var back = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new float2(x1 - frameW - st.ItemSpacing.X - viewW, y));
        if (ImGui.Button("Frame [F]##sdvframe"u8))
        {
            if (_roomView != null)
                FrameRoom();
            else
                FrameShip();
        }
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("The camera onto the whole ship (F)");
        ImGui.SameLine();
        if (MenuButton("View##sdview", viewW))
            ImGui.OpenPopup("##sdviewmenu"u8);
        ImGui.SetNextWindowPos(new float2(x1, y + ImGui.GetFrameHeight() + 4 * _scale), ImGuiCond.Always, new float2(1, 0));
        if (ImGui.BeginPopup("##sdviewmenu"u8))
        {
            BarMenuOpen();
            void Tick(string label, ref bool v, string tip)
            {
                var x = v;
                if (ImGui.Checkbox(label, ref x))
                {
                    v = x;
                    Rebuild();
                }
                if (ImGui.IsItemHovered())
                    ImGuiSafe.WrappedTooltip(tip, 360 * _scale);
            }
            Tick("Hull##sdvh", ref _vHull, "The hull's skin, outside the Hull tab (off: the rooms and parts inside show).");
            Tick("Parts##sdvp", ref _vParts, "The pieces and connectors, outside the Exterior tab.");
            Tick("Rooms##sdvr", ref _vRooms, "The rooms as boxes when the hull is see-through.");
            Tick("X-ray##sdvx", ref _vXray, "The hull see-through, with the rooms, risers and passages in it.");
            Tick("Person##sdvpe", ref _vPerson, "A person standing by the ship, for scale.");
            Tick("All socket links##sdvl", ref _vLinks, "Every piece's line to the room it opens into. Off: only the picked piece's.");
            ImGui.EndPopup();
        }
        ImGui.SetCursorScreenPos(back);
        return y + ImGui.GetFrameHeight() + 6 * _scale;
    }
}
