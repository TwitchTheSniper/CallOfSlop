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

    /// <summary>A picked piece's tool buttons (Free, Move, Rotate and a window's Corners) in a column under the cube, right-aligned to
    /// it (Sean, 2026-12-03: in the side panel the row was cut off). Real buttons, so the yard doesn't orbit or pick under them; W, E and
    /// T still pick a tool (UiShipDesignerInput.cs). Called before the yard reads the mouse.</summary>
    private void ViewToolsInput(float2 min, float2 max, float top)
    {
        if (Plan || !_sdLoaded || _selKind != "piece" || PtPiece is not { At: null } p)
            return;
        var window = PtWindow(p);
        var w = 0f;
        foreach (var (k, t, _) in PieceTools)
            if (k != "corners" || window)
                w = MathF.Max(w, ImGui.CalcTextSize(t).X);
        w += 2 * ImGui.GetStyle().FramePadding.X;
        var h = ImGui.GetFrameHeight();
        var gap = 4 * _scale;
        var x = CubeCentre(min, max).X + CubeHalf * 1.75f - w;
        var y = top;
        var back = ImGui.GetCursorScreenPos();
        foreach (var (k, t, tip) in PieceTools)
        {
            if (k == "corners" && !window)
                continue;
            ImGui.SetCursorScreenPos(new float2(x, y));
            var lit = _ptTool == k;
            if (lit)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, ThAmber);
                ImGui.PushStyleColor(ImGuiCol.Border, ThAmber);
            }
            var hit = ImGui.Button($"{t}##sdpt{k}", new float2(w, h));
            if (lit)
                ImGui.PopStyleColor(2);
            if (ImGui.IsItemHovered())
                ImGuiSafe.WrappedTooltip(tip, 360 * _scale);
            if (hit)
                SetPieceTool(k.Length == 0 ? _ptTool : k);
            y += h + gap;
        }
        ImGui.SetCursorScreenPos(back);
    }

    /// <summary>
    /// Frame and the View menu under the cube (Sean, 2026-12-04, UI review step 1 C), right-aligned to it: Frame does what F does; View
    /// is a popup of ticks for what the 3D view shows. With All socket links off (the default) only the picked piece's link is drawn.
    /// Not in Plan, which keeps its own Fit the deck. Returns the screen y under the row (where the piece tools go).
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
            var stats = _vStats;
            if (ImGui.Checkbox("Stats##sdvs", ref stats))
                _vStats = stats; // (the ship's numbers in the corner: UiShipDesignerStats.cs)
            if (ImGui.IsItemHovered())
                ImGuiSafe.WrappedTooltip("The ship's numbers in the view's corner: mass, lift, thrust, crew, air, cargo.", 360 * _scale);
            ImGui.EndPopup();
        }
        ImGui.SetCursorScreenPos(back);
        return y + ImGui.GetFrameHeight() + 6 * _scale;
    }
}
