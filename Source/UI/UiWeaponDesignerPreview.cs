using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer's middle column (Sean, 2026-12-01): the design in 3D as the works would build it (<see cref="WeaponPreview"/>,
/// built again only when a choice changes), with a ring on each place on the gun a piece goes (<see cref="WeaponDesign.KitSlot"/>), as
/// the Weapon Workbench shows its sockets. A piece dragged from the list lights the places it fits and is shown on the gun while it
/// hangs over the picture; let go and it goes on. A double click (or a right click) on a ring takes its piece off. Drag elsewhere turns
/// the view, the wheel zooms, a double click off the rings puts the view back. Under the picture: the gun's bore, barrel and charge.
/// </summary>
public sealed partial class Ui
{
    private float2 _wdViewMin, _wdViewMax;
    private readonly float2[] _wdSlotScreen = new float2[WeaponDesign.KitSlots];
    private readonly bool[] _wdSlotShown = new bool[WeaponDesign.KitSlots];
    private int _wdHoverSlot = -1;

    private static readonly string[] WdSlotNames = ["Receiver", "Barrel", "Muzzle device", "Action", "Feed", "Optic", "Splitter", "Rounds", "Fitting"]; // (by WeaponDesign.KitSlot)
    private static readonly string[] WdSlotEmpty =
    [
        "drag a receiver here",
        "drag a barrel here to change its kind",
        "empty: drag a muzzle device here",
        "stock action: drag an action here",
        "fed straight: drag a feed here",
        "empty: drag an optic here",
        "one barrel: drag a splitter here",
        "FMJ: drag an ammo piece on the gun",
        "empty: drag a fitting here",
    ];

    private void WdCentre(WeaponDesignCheck.Result r)
    {
        var gunLines = _wd.Mount == WeaponMount.Launcher ? 0 : _wd.Kit != null ? 190 : 90;
        var h = MathF.Max(180 * _scale, ImGui.GetContentRegionAvail().Y - gunLines * _scale);
        WdPreview(r, h);
        if (_wd.Mount == WeaponMount.Launcher)
            return;
        if (WdGun())
            WdChanged();
    }

    private void WdPreview(WeaponDesignCheck.Result key, float h)
    {
        var w = ImGui.GetContentRegionAvail().X;
        if (w < 40)
            return;
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##wdpreview"u8, new float2(w, h), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        var hot = ImGui.IsItemHovered();
        var p1 = new float2(at.X + w, at.Y + h);
        (_wdViewMin, _wdViewMax) = (at, p1);
        var io = ImGui.GetIO();
        var mouse = ImGui.GetMousePos();
        var over = WdInView(mouse);

        // The picture: the design, or (a piece dragged over it) the design with that piece on.
        uint tex;
        string? why;
        if (_wdDragging && over && WdTrial() is { } trial)
            tex = WeaponPreview.Show(trial, trial, out why, trial: true); // (keyed to the trial design: made once per piece and design)
        else
            tex = WeaponPreview.Show(_wd, key, out why);
        var dl = ImGui.GetWindowDrawList();
        var bg = WeaponPreview.Backdrop;
        dl.AddRectFilled(at, p1, new ImColor8((byte)(bg.X * 255), (byte)(bg.Y * 255), (byte)(bg.Z * 255), 255), 3 * _scale);
        // Keep the picture's aspect: crop the middle (GL rows start at the bottom, so v runs 1 -> 0).
        var texAspect = WeaponPreview.Width / (float)WeaponPreview.Height;
        float u = 1, v = 1;
        if (w / h > texAspect)
            v = texAspect / (w / h);
        else
            u = w / h / texAspect;
        if (tex != 0) // (a refused design shows the last good picture dimmed and tinted red, the reason over it)
            dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, at, p1,
                new float2(0.5f - u * 0.5f, 0.5f + v * 0.5f), new float2(0.5f + u * 0.5f, 0.5f - v * 0.5f), why == null ? new ImColor8(255, 255, 255, 255) : new ImColor8(200, 120, 120, 150));
        if (why != null)
        {
            dl.PushClipRect(at, p1, true);
            dl.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new float2(at.X + 8 * _scale, at.Y + 8 * _scale), new ImColor8(235, 150, 140, 255), "Can't be built: " + why, w - 16 * _scale);
            dl.PopClipRect();
        }

        // The places on the gun, on the picture as drawn (the same crop).
        _wdHoverSlot = -1;
        var best = (14 * _scale) * (14 * _scale) * (_wdDragging ? 4 : 1);
        for (var s = 0; s < WeaponDesign.KitSlots; s++)
        {
            _wdSlotShown[s] = false;
            if (!WeaponPreview.SlotOn[s] || tex == 0 || !WeaponPreview.Project(WeaponPreview.SlotAt[s], out var uv))
                continue;
            var sp = new float2(at.X + (uv.X - (0.5f - u * 0.5f)) / u * w, at.Y + (uv.Y - (0.5f - v * 0.5f)) / v * h);
            if (sp.X < at.X || sp.Y < at.Y || sp.X > p1.X || sp.Y > p1.Y)
                continue;
            _wdSlotScreen[s] = sp;
            _wdSlotShown[s] = true;
            var d = sp - mouse;
            var d2 = d.X * d.X + d.Y * d.Y;
            if (over && d2 < best && (!_wdDragging || WdDragFits(s)))
            {
                best = d2;
                _wdHoverSlot = s;
            }
        }
        WdDrawSlots(dl, mouse);

        // The mouse on the picture (no piece in hand): take a piece off, turn, zoom, put the view back.
        if (!_wdDragging && !_wdDragArmed)
        {
            if (hot && _wdHoverSlot >= 0 && (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right)))
                WdTakeOff((WeaponDesign.KitSlot)_wdHoverSlot);
            else if (hot && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                WeaponPreview.Turn(0, 0, 0, reset: true);
            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
                WeaponPreview.Turn(io.MouseDelta.X * 0.01f, io.MouseDelta.Y * 0.01f, 0);
        }
        if (hot && io.MouseWheel != 0)
        {
            ImGui.SetItemKeyOwner(ImGuiKey.MouseWheelY);
            WeaponPreview.Turn(0, 0, io.MouseWheel);
        }
        if (hot)
            dl.AddRect(at, p1, new ImColor8(90, 110, 125, 255), 3 * _scale);
        DlText(dl, new float2(at.X + 10 * _scale, p1.Y - 22 * _scale), new ImColor8(120, 122, 132, 255),
            _wd.Kit != null ? "drag a piece onto the gun - double-click a ring: take it off - drag: turn - wheel: zoom"
            : "drag: turn - wheel: zoom - double-click: reset the view");
        ImGui.Spacing();
    }

    private bool WdInView(float2 m) => m.X >= _wdViewMin.X && m.Y >= _wdViewMin.Y && m.X <= _wdViewMax.X && m.Y <= _wdViewMax.Y;

    /// <summary>The rings: where the dragged piece fits (green), what is on the gun (white) and what is empty (grey); the one under the mouse is named.</summary>
    private void WdDrawSlots(ImDrawListPtr dl, float2 mouse)
    {
        var pulse = 0.5f + 0.5f * MathF.Sin(Environment.TickCount64 % 100_000 / 1000f * 6f);
        var green = new ImColor8(96, 225, 120, 255);
        var white = new ImColor8(236, 238, 242, 255);
        var grey = new ImColor8(150, 155, 165, 200);
        for (var s = 0; s < WeaponDesign.KitSlots; s++)
        {
            if (!_wdSlotShown[s])
                continue;
            var c = _wdSlotScreen[s];
            var hot = s == _wdHoverSlot;
            var filled = _wd.Kit == null || _wd.KitInSlot((WeaponDesign.KitSlot)s).Length > 0;
            if (_wdDragging)
            {
                if (!WdDragFits(s))
                    continue;
                var r = (hot ? 12f : 7f + pulse * 2f) * _scale;
                dl.AddCircleFilled(c, r * 0.55f, hot ? green : new ImColor8(96, 225, 120, 140), 16);
                dl.AddCircle(c, r, green, 20, (hot ? 3f : 2f) * _scale);
                if (hot)
                    DlText(dl, c + new float2(15 * _scale, -9 * _scale), green, $"{WdSlotNames[s]}: {(filled ? "swap for" : "fit")} the {_wdDrag!.Name}");
                continue;
            }
            if (filled)
                dl.AddCircleFilled(c, (hot ? 5f : 3.5f) * _scale, white, 12);
            dl.AddCircle(c, (hot ? 10f : 7f) * _scale, filled ? white : grey, 20, (hot ? 2f : 1.5f) * _scale);
            if (hot)
            {
                var label = _wd.Kit == null ? $"{_wd.Gun} (a whole gun): drop a receiver on it to build one from pieces"
                    : _wd.KitInSlot((WeaponDesign.KitSlot)s) is { Length: > 0 } now
                        ? $"{WdSlotNames[s]}: {WeaponDesign.PieceWords(now)}{(WdCanTakeOff((WeaponDesign.KitSlot)s) ? " - double-click: take it off" : "")}"
                        : $"{WdSlotNames[s]}: {WdSlotEmpty[s]}";
                DlText(dl, c + new float2(14 * _scale, -8 * _scale), white, label);
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }
        }
    }
}
