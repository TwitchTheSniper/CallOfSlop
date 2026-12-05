using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer's view (Sean, 2026-12-01; brief 4, 2026-12-05): the design in 3D as the works would build it
/// (<see cref="WeaponPreview"/>, built again only when a choice changes). The view follows the step: on Gun the gunhouse is ghosted so
/// the gun shows, on Works what stands above the turret's floor is dimmed, Mount and Armour are solid; a rail at its top left frames
/// the design again and ghosts or solids it by hand. Each place on the gun a piece goes (<see cref="WeaponDesign.KitSlot"/>) is a pin
/// fanned out to the side on a leader line with its name, so no two labels overlap; a piece dragged from the list lights the pins it
/// fits and is shown on the gun while it hangs over the picture; let go on a pin (or its label) and it goes on. A double click (or a
/// right click) on a pin takes its piece off. Drag elsewhere turns the view, the wheel zooms. A refusal shows once, as a banner over
/// the last good picture dimmed.
/// </summary>
public sealed partial class Ui
{
    private float2 _wdViewMin, _wdViewMax;
    private readonly float2[] _wdSlotScreen = new float2[WeaponDesign.KitSlots];
    private readonly float2[] _wdSlotLabel = new float2[WeaponDesign.KitSlots];
    private readonly float[] _wdSlotLabelW = new float[WeaponDesign.KitSlots];
    private readonly bool[] _wdSlotLeft = new bool[WeaponDesign.KitSlots];
    private readonly bool[] _wdSlotShown = new bool[WeaponDesign.KitSlots];
    private readonly string[] _wdSlotText = new string[WeaponDesign.KitSlots];
    private readonly int[] _wdFanOrder = new int[WeaponDesign.KitSlots];
    private int _wdHoverSlot = -1;
    private int _wdLookHand = -1; // (-1: the view follows the step; else a WeaponPreview.Look set from the rail)

    private static readonly string[] WdSlotNames = ["Receiver", "Barrel", "Muzzle device", "Action", "Feed", "Optic", "Splitter", "Rounds", "Fitting"]; // (by WeaponDesign.KitSlot)
    private static readonly string[] WdSlotEmpty =
    [
        "drag a receiver here",
        "drag a barrel here to change its kind",
        "empty",
        "stock action",
        "fed straight",
        "empty",
        "one barrel",
        "FMJ",
        "empty",
    ];

    private static readonly string[] WdSwapText = [.. WdSlotNames.Select(n => n + ": let go to swap")];
    private static readonly string[] WdFitText = [.. WdSlotNames.Select(n => n + ": let go to fit")];

    private WeaponPreview.Look WdLookNow => _wdLookHand >= 0 ? (WeaponPreview.Look)_wdLookHand
        : _wd.Mount != WeaponMount.Turret ? WeaponPreview.Look.Solid
        : _wdStep switch { 1 => WeaponPreview.Look.GhostHouse, 2 => WeaponPreview.Look.DimAbove, _ => WeaponPreview.Look.Solid };

    /// <summary>The view, filling the space between the panels: the picture, the rail, the pins, the banner and the hint line.</summary>
    private void WdView(WeaponDesignCheck.Result key)
    {
        var size = ImGui.GetContentRegionAvail();
        var (w, h) = (size.X, size.Y);
        if (w < 40 || h < 40)
            return;
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##wdpreview"u8, new float2(w, h), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        var hot = ImGui.IsItemHovered();
        var active = ImGui.IsItemActive();
        var p1 = new float2(at.X + w, at.Y + h);
        (_wdViewMin, _wdViewMax) = (at, p1);
        var io = ImGui.GetIO();
        var mouse = ImGui.GetMousePos();
        var over = WdInView(mouse);
        WeaponPreview.SetLook(WdLookNow);
        if (_wd.Mount != _wdViewMount)
        {
            _wdViewMount = _wd.Mount;
            WdFrameView();
        }

        // The picture: the design, or (a piece dragged over it) the design with that piece on.
        uint tex;
        string? why;
        if (_wdDragging && over && WdTrial() is { } trial)
            tex = WeaponPreview.Show(trial, trial, out why, trial: true); // (keyed to the trial design: made once per piece and design)
        else
            tex = WeaponPreview.Show(_wd, key, out why);
        var dl = ImGui.GetWindowDrawList();
        var bg = WeaponPreview.Backdrop;
        dl.AddRectFilled(at, p1, new ImColor8((byte)(bg.X * 255), (byte)(bg.Y * 255), (byte)(bg.Z * 255), 255));
        // Keep the picture's aspect: crop the middle (GL rows start at the bottom, so v runs 1 -> 0).
        var texAspect = WeaponPreview.Width / (float)WeaponPreview.Height;
        float u = 1, v = 1;
        if (w / h > texAspect)
            v = texAspect / (w / h);
        else
            u = w / h / texAspect;
        if (tex != 0)
            dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, at, p1,
                new float2(0.5f - u * 0.5f, 0.5f + v * 0.5f), new float2(0.5f + u * 0.5f, 0.5f - v * 0.5f), why == null ? new ImColor8(255, 255, 255, 255) : new ImColor8(150, 110, 110, 120));

        // The places on the gun, on the picture as drawn (the same crop), fanned out to labels at the sides.
        _wdHoverSlot = -1;
        var n = 0;
        for (var s = 0; s < WeaponDesign.KitSlots; s++)
        {
            _wdSlotShown[s] = false;
            if (why != null || (_wdStep != 1 && !_wdDragging) || !WeaponPreview.SlotOn[s] || tex == 0 || !WeaponPreview.Project(WeaponPreview.SlotAt[s], out var uv))
                continue;
            var sp = new float2(at.X + (uv.X - (0.5f - u * 0.5f)) / u * w, at.Y + (uv.Y - (0.5f - v * 0.5f)) / v * h);
            if (sp.X < at.X || sp.Y < at.Y || sp.X > p1.X || sp.Y > p1.Y)
                continue;
            _wdSlotScreen[s] = sp;
            _wdSlotShown[s] = true;
            _wdFanOrder[n++] = s;
        }
        WdFan(at, p1, n);
        var best = (14 * _scale) * (14 * _scale) * (_wdDragging ? 4 : 1);
        var lineH = ImGui.GetFontSize() + 6 * _scale;
        for (var i = 0; i < n; i++)
        {
            var s = _wdFanOrder[i];
            if (!over || (_wdDragging && !WdDragFits(s)))
                continue;
            var l = _wdSlotLabel[s];
            var lx0 = _wdSlotLeft[s] ? l.X - _wdSlotLabelW[s] : l.X;
            if (mouse.X >= lx0 - 4 * _scale && mouse.X <= lx0 + _wdSlotLabelW[s] + 4 * _scale && MathF.Abs(mouse.Y - l.Y) < lineH * 0.5f)
            {
                _wdHoverSlot = s;
                best = 0;
                continue;
            }
            var d = _wdSlotScreen[s] - mouse;
            var d2 = d.X * d.X + d.Y * d.Y;
            if (d2 < best)
            {
                best = d2;
                _wdHoverSlot = s;
            }
        }
        WdDrawSlots(dl, n);

        // The rail: Frame (the whole design in view again) and Ghost (the gunhouse see-through, or solid, by hand).
        var railHot = WdRail(at);

        // The refusal, once: a banner along the top of the view, over the dimmed picture, with the way out.
        if (why != null)
        {
            var b0 = new float2(at.X + 80 * _scale, at.Y + 10 * _scale);
            var bw = MathF.Min(w - 100 * _scale, 720 * _scale);
            var wrap = bw - 28 * _scale;
            var head = "Can't be built: " + why;
            var way = WdWayOut(why);
            var th = ImGui.CalcTextSize(head, false, wrap).Y;
            var wh = ImGui.CalcTextSize(way, false, wrap).Y;
            var b1 = b0 + new float2(bw, th + wh + 30 * _scale);
            dl.AddRectFilled(b0, b1, new ImColor8(58, 26, 26, 240), 6 * _scale);
            dl.AddRect(b0, b1, Sd8(ThBad), 6 * _scale, ImDrawFlags.None, 1.4f * _scale);
            dl.AddText(ImGui.GetFont(), ImGui.GetFontSize(), b0 + new float2(14 * _scale, 10 * _scale), new ImColor8(240, 180, 170, 255), head, wrap);
            dl.AddText(ImGui.GetFont(), ImGui.GetFontSize(), b0 + new float2(14 * _scale, 18 * _scale + th), new ImColor8(236, 238, 242, 255), way, wrap);
        }

        // The mouse on the picture (no piece in hand): take a piece off, turn, zoom, put the view back.
        if (!_wdDragging && !_wdDragArmed && !railHot)
        {
            if (hot && _wdHoverSlot >= 0 && (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right)))
                WdTakeOff((WeaponDesign.KitSlot)_wdHoverSlot);
            else if (hot && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                WdFrameView();
            if (active && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
                WeaponPreview.Turn(io.MouseDelta.X * 0.01f, io.MouseDelta.Y * 0.01f, 0);
        }
        if (hot && io.MouseWheel != 0)
        {
            ImGui.SetItemKeyOwner(ImGuiKey.MouseWheelY);
            WeaponPreview.Turn(0, 0, io.MouseWheel);
        }
        var hint = _wdDragging ? "let go on a green pin to fit it - anywhere else: it stays off"
            : _wd.Kit != null && _wdStep == 1 ? "drag a piece onto a pin - double-click a pin: take it off - drag: turn - wheel: zoom"
            : "drag: turn - wheel: zoom - double-click: frame it again";
        DlText(dl, new float2(at.X + 12 * _scale, p1.Y - 24 * _scale), new ImColor8(120, 122, 132, 255), hint);
    }

    private WeaponMount _wdViewMount = (WeaponMount)255;

    /// <summary>The view put back: from the usual side, and a hardpoint from above, so its guns read on the plug rather than the plug's side.</summary>
    private void WdFrameView()
    {
        WeaponPreview.Turn(0, 0, 0, reset: true);
        if (_wd.Mount == WeaponMount.Hardpoint)
            WeaponPreview.Turn(0, -0.9f, 0);
    }

    private bool WdInView(float2 m) => m.X >= _wdViewMin.X && m.Y >= _wdViewMin.Y && m.X <= _wdViewMax.X && m.Y <= _wdViewMax.Y;

    /// <summary>The rail's two buttons at the view's top left. True while the mouse is on one.</summary>
    private bool WdRail(float2 at)
    {
        var dl = ImGui.GetWindowDrawList();
        var mouse = ImGui.GetMousePos();
        var bs = 34 * _scale;
        var bw = 58 * _scale;
        var any = false;
        for (var i = 0; i < 2; i++)
        {
            var b0 = at + new float2(10 * _scale, 10 * _scale + i * (bs + 6 * _scale));
            var b1 = b0 + new float2(bw, bs);
            var hot = mouse.X >= b0.X && mouse.Y >= b0.Y && mouse.X < b1.X && mouse.Y < b1.Y && !_wdDragging;
            var on = i == 1 && WdLookNow == WeaponPreview.Look.GhostHouse;
            dl.AddRectFilled(b0, b1, hot ? Sd8(ThSurfaceHot) : on ? Sd8(ThSurfaceOn) : new ImColor8(28, 34, 42, 230), 5 * _scale);
            dl.AddRect(b0, b1, on ? Sd8(ThAmber) : Sd8(ThLine), 5 * _scale);
            var ink = on ? Sd8(ThAmber) : hot ? White8 : Dim8;
            var label = i == 0 ? "FRAME" : "GHOST";
            var ts = ImGui.CalcTextSize(label);
            DlText(dl, (b0 + b1) * 0.5f - ts * 0.5f, ink, label);
            if (!hot)
                continue;
            any = true;
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            WdTip(i == 0 ? "Frame: the whole design in view again, from the usual side. (Or double-click the picture.)"
                : _wdLookHand < 0 ? "Ghost: the gunhouse see-through or solid by hand. Now it follows the step (ghosted on Gun, the top dimmed on Works)."
                : "Ghost: set by hand. Click again to go back to following the step.");
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                if (i == 0)
                    WdFrameView();
                else
                    _wdLookHand = _wdLookHand < 0 ? (int)(WdLookNow == WeaponPreview.Look.GhostHouse ? WeaponPreview.Look.Solid : WeaponPreview.Look.GhostHouse)
                        : _wdLookHand == (int)WeaponPreview.Look.GhostHouse ? (int)WeaponPreview.Look.Solid : -1;
            }
        }
        return any;
    }

    /// <summary>
    /// Lays each shown pin's label out at the side of the view nearer to it (left or right of the design's middle), in the pins' own
    /// order down the screen, no two closer than a line: the leader line runs from the pin to its label.
    /// </summary>
    private void WdFan(float2 at, float2 p1, int n)
    {
        if (n == 0)
            return;
        var mid = 0f;
        for (var i = 0; i < n; i++)
            mid += _wdSlotScreen[_wdFanOrder[i]].X;
        mid /= n;
        // Sort by height (insertion: nine at most).
        for (var i = 1; i < n; i++)
        {
            var s = _wdFanOrder[i];
            var j = i - 1;
            while (j >= 0 && _wdSlotScreen[_wdFanOrder[j]].Y > _wdSlotScreen[s].Y)
            {
                _wdFanOrder[j + 1] = _wdFanOrder[j];
                j--;
            }
            _wdFanOrder[j + 1] = s;
        }
        var lineH = ImGui.GetFontSize() + 8 * _scale;
        var top = at.Y + 100 * _scale; // (clear of the rail)
        var bottom = p1.Y - 40 * _scale; // (clear of the hint line)
        var w = p1.X - at.X;
        for (var side = 0; side < 2; side++)
        {
            var left = side == 0;
            var count = 0;
            for (var i = 0; i < n; i++)
            {
                var s = _wdFanOrder[i];
                if ((_wdSlotScreen[s].X < mid || (n == 1 && _wdSlotScreen[s].X < (at.X + p1.X) * 0.5f)) != left)
                    continue;
                _wdSlotLeft[s] = left;
                var text = _wdSlotText[s] = WdSlotLabel(s);
                _wdSlotLabelW[s] = MathF.Min(ImGui.CalcTextSize(text).X, w * 0.3f);
                // Down the screen in order, kept a line apart.
                var y = Math.Clamp(_wdSlotScreen[s].Y, top, bottom);
                var prev = count > 0 ? WdPrevLabelY(left, i) : float.MinValue;
                y = MathF.Max(y, prev + lineH);
                _wdSlotLabel[s] = new float2(left ? at.X + 18 * _scale + _wdSlotLabelW[s] : p1.X - 18 * _scale - _wdSlotLabelW[s], y);
                count++;
            }
            // Pushed past the bottom: lift the column back up, keeping the gaps.
            var over = 0f;
            for (var i = n - 1; i >= 0; i--)
            {
                var s = _wdFanOrder[i];
                if (_wdSlotLeft[s] != left || !(_wdSlotLabel[s].Y > bottom))
                    continue;
                over = MathF.Max(over, _wdSlotLabel[s].Y - bottom);
            }
            if (over > 0)
                for (var i = 0; i < n; i++)
                {
                    var s = _wdFanOrder[i];
                    if (_wdSlotLeft[s] == left)
                        _wdSlotLabel[s].Y = MathF.Max(top, _wdSlotLabel[s].Y - over);
                }
        }
    }

    private float WdPrevLabelY(bool left, int before)
    {
        for (var i = before - 1; i >= 0; i--)
        {
            var s = _wdFanOrder[i];
            if (_wdSlotLeft[s] == left)
                return _wdSlotLabel[s].Y;
        }
        return float.MinValue;
    }

    private string WdSlotLabel(int s)
    {
        if (_wd.Kit == null)
            return $"{_wd.Gun} (a whole gun)";
        var now = _wd.KitInSlot((WeaponDesign.KitSlot)s);
        return now.Length > 0 ? $"{WdSlotNames[s]}: {WeaponDesign.PieceWords(now)}" : $"{WdSlotNames[s]}: {WdSlotEmpty[s]}";
    }

    /// <summary>The pins and their labels: where the dragged piece fits (green), what is on the gun (white) and what is empty (grey).</summary>
    private void WdDrawSlots(ImDrawListPtr dl, int n)
    {
        var pulse = 0.5f + 0.5f * MathF.Sin(Environment.TickCount64 % 100_000 / 1000f * 6f);
        var green = new ImColor8(96, 225, 120, 255);
        var white = new ImColor8(236, 238, 242, 255);
        var grey = new ImColor8(150, 155, 165, 200);
        var lead = new ImColor8(150, 160, 175, 120);
        var fs = ImGui.GetFontSize();
        for (var i = 0; i < n; i++)
        {
            var s = _wdFanOrder[i];
            var c = _wdSlotScreen[s];
            var hot = s == _wdHoverSlot;
            var filled = _wd.Kit == null || _wd.KitInSlot((WeaponDesign.KitSlot)s).Length > 0;
            var fits = _wdDragging && WdDragFits(s);
            if (_wdDragging && !fits)
            {
                dl.AddCircle(c, 5 * _scale, new ImColor8(110, 112, 120, 90), 14, 1);
                continue;
            }
            var col = fits ? green : filled ? white : grey;
            var lbl = _wdSlotLabel[s];
            var left = _wdSlotLeft[s];
            var text = fits && hot ? (filled ? WdSwapText[s] : WdFitText[s]) : _wdSlotText[s];
            var tw = text == _wdSlotText[s] ? _wdSlotLabelW[s] : MathF.Max(_wdSlotLabelW[s], ImGui.CalcTextSize(text).X);
            var lx0 = left ? lbl.X - _wdSlotLabelW[s] : lbl.X + _wdSlotLabelW[s] - tw; // (a right label keeps its right edge)
            var near = new float2(left ? lbl.X + 6 * _scale : lx0 - 6 * _scale, lbl.Y);
            // Leader: from the pin out level to the label's side, a bend, then flat into the label.
            var bend = new float2(left ? MathF.Min(c.X - 18 * _scale, near.X + 24 * _scale) : MathF.Max(c.X + 18 * _scale, near.X - 24 * _scale), lbl.Y);
            dl.AddLine(c, bend, fits ? green : hot ? white : lead, (hot ? 1.6f : 1f) * _scale);
            dl.AddLine(bend, near, fits ? green : hot ? white : lead, (hot ? 1.6f : 1f) * _scale);
            if (fits)
            {
                var r = (hot ? 12f : 7f + pulse * 2f) * _scale;
                dl.AddCircleFilled(c, r * 0.55f, hot ? green : new ImColor8(96, 225, 120, 140), 16);
                dl.AddCircle(c, r, green, 20, (hot ? 3f : 2f) * _scale);
            }
            else
            {
                if (filled)
                    dl.AddCircleFilled(c, (hot ? 5f : 3.5f) * _scale, white, 12);
                dl.AddCircle(c, (hot ? 10f : 7f) * _scale, col, 20, (hot ? 2f : 1.5f) * _scale);
            }
            var l0 = new float2(lx0 - 5 * _scale, lbl.Y - fs * 0.5f - 3 * _scale);
            var l1 = new float2(lx0 + tw + 5 * _scale, lbl.Y + fs * 0.5f + 3 * _scale);
            dl.AddRectFilled(l0, l1, hot ? new ImColor8(40, 50, 62, 235) : new ImColor8(16, 20, 26, 200), 3 * _scale);
            dl.PushClipRect(l0, l1, true);
            DlText(dl, new float2(lx0, lbl.Y - fs * 0.5f), fits ? green : hot ? white : filled ? new ImColor8(210, 214, 222, 255) : grey,
                text);
            dl.PopClipRect();
            if (hot && !_wdDragging)
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (_wd.Kit == null)
                    WdTip($"{_wd.Gun} (a whole gun): drop a receiver on it to build one from pieces.");
                else if (WdCanTakeOff((WeaponDesign.KitSlot)s) && _wd.KitInSlot((WeaponDesign.KitSlot)s).Length > 0)
                    WdTip($"{_wdSlotText[s]}. Double-click or right-click: take it off.");
                else
                    WdTip($"{_wdSlotText[s]}. Drag a piece here from the list.");
            }
        }
    }
}
