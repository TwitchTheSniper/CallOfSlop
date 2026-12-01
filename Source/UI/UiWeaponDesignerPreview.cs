using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer's 3D picture (Sean, 2026-12-01), above its NUMBERS: the design built as the works would build it
/// (<see cref="WeaponPreview"/>, built again only when a choice changes). Drag to turn it, the wheel zooms, a double click puts the
/// view back.
/// </summary>
public sealed partial class Ui
{
    private void WdPreview(WeaponDesignCheck.Result key)
    {
        var w = ImGui.GetContentRegionAvail().X;
        if (w < 40)
            return;
        var h = MathF.Min(w * WeaponPreview.Height / WeaponPreview.Width, 300 * _scale);
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##wdpreview"u8, new float2(w, h));
        var hot = ImGui.IsItemHovered();
        var io = ImGui.GetIO();
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
            WeaponPreview.Turn(io.MouseDelta.X * 0.01f, io.MouseDelta.Y * 0.01f, 0);
        if (hot && io.MouseWheel != 0)
        {
            ImGui.SetItemKeyOwner(ImGuiKey.MouseWheelY);
            WeaponPreview.Turn(0, 0, io.MouseWheel);
        }
        if (hot && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            WeaponPreview.Turn(0, 0, 0, reset: true);
        var tex = WeaponPreview.Show(_wd, key, out var why);
        var dl = ImGui.GetWindowDrawList();
        var p1 = new float2(at.X + w, at.Y + h);
        var bg = WeaponPreview.Backdrop;
        dl.AddRectFilled(at, p1, new ImColor8((byte)(bg.X * 255), (byte)(bg.Y * 255), (byte)(bg.Z * 255), 255), 3 * _scale);
        if (tex != 0)
        {
            // Keep the picture's aspect: crop the middle (GL rows start at the bottom, so v runs 1 -> 0).
            var texAspect = WeaponPreview.Width / (float)WeaponPreview.Height;
            float u = 1, v = 1;
            if (w / h > texAspect)
                v = texAspect / (w / h);
            else
                u = w / h / texAspect;
            dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, at, p1,
                new float2(0.5f - u * 0.5f, 0.5f + v * 0.5f), new float2(0.5f + u * 0.5f, 0.5f - v * 0.5f), new ImColor8(255, 255, 255, 255));
        }
        else if (why != null)
        {
            dl.PushClipRect(at, p1, true);
            dl.AddText(new float2(at.X + 8 * _scale, at.Y + 8 * _scale), new ImColor8(150, 160, 170, 255), why);
            dl.PopClipRect();
        }
        if (hot)
        {
            dl.AddRect(at, p1, new ImColor8(90, 110, 125, 255), 3 * _scale);
            if (!ImGui.IsItemActive())
                ImGui.SetTooltip("Drag to turn it, the wheel zooms, double-click puts the view back."u8);
        }
        ImGui.Spacing();
    }
}
