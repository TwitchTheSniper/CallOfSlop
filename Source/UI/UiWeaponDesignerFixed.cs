using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>The Weapon Designer's rows for a fixed mount made to its gun (brief G1): a hardpoint's or a casemate's guns and spacing, and what the mount came to.</summary>
public sealed partial class Ui
{
    /// <summary>The most guns a fitted fixed mount carries (1: a spinal mount).</summary>
    private static int WdFixedMost(WeaponMount m) => m switch
    {
        WeaponMount.Hardpoint => WeaponDesign.GunsMost,
        WeaponMount.Casemate => WeaponDesign.CasemateMost,
        _ => 1,
    };

    /// <summary>The Mount step's left rows for a fitted fixed mount: its guns, and the plug it came to.</summary>
    private bool WdFixedMountRows()
    {
        var changed = false;
        var most = WdFixedMost(_wd.Mount);
        if (most > 1)
        {
            WdHeadS("GUNS");
            var bw = (ImGui.GetContentRegionAvail().X - (most - 1) * ImGui.GetStyle().ItemSpacing.X) / most;
            for (var n = 1; n <= most; n++)
            {
                if (n > 1)
                    ImGui.SameLine();
                var on = _wd.GunCount == n;
                ImGui.PushID(430 + n);
                if ((on ? PrimaryButton(WdDigits[n - 1], new float2(bw, 0)) : ImGui.Button(WdDigits[n - 1], new float2(bw, 0))) && !on)
                {
                    _wd.TurretGuns = n;
                    changed = true;
                }
                ImGui.PopID();
            }
        }
        ImGuiSafe.TextColoredWrapped(ThDim, _wd.Mount switch
        {
            WeaponMount.Hardpoint => "Guns side by side, fixed forward, each on a recoil saddle made to it. The plug follows the row and the guns' length: there is no size to pick.",
            WeaponMount.Casemate => "One or two guns in one ball, swinging inside an armoured collar made to them. The plug and the well's depth follow: there is no size to pick.",
            _ => "One gun along the ship's axis in a cradle made to it, its breech behind the plate. The round plug and the socket's depth follow: there is no size to pick.",
        });
        return changed;
    }

    /// <summary>The Mount step's inspector for a fitted fixed mount: the guns' spacing, and what its gun made of it.</summary>
    private bool WdInspectFixed()
    {
        var changed = false;
        if (_wd.GunCount > 1)
        {
            var gap = _wd.SpacingCm;
            if (WdRowInt(33, "Guns apart", ref gap, 0, WeaponDesign.SpacingMostCm, "%.0f cm", "A gap between the guns: feeds, ammo boxes and splitters have room, and the plug grows with the row.") && gap != _wd.SpacingCm)
            {
                _wd.SpacingCm = gap;
                changed = true;
            }
        }
        WdRowLabel("Fit to socket");
        var pins = WeaponDesign.FixedPins(_wd.Mount);
        if (ImGui.BeginCombo("##wdfixpin"u8, _wd.FitPin == 0 ? "Smallest it fits" : WeaponDesign.FixedPinWords(_wd.Mount, _wd.FitPin)))
        {
            for (var i = 0; i <= pins; i++)
                if (ImGui.Selectable(i == 0 ? "Smallest it fits" : WeaponDesign.FixedPinWords(_wd.Mount, i), i == _wd.FitPin) && i != _wd.FitPin)
                {
                    _wd.FitPin = i;
                    changed = true;
                }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            WdTip("Pin the plug the mount must fit (a ship already cut for one, as the Ship Designer's hardpoint and spinal sockets): the gun is centred on it, and what outgrows it is named. Off, the smallest it fits is picked."u8);
        var f = _wd.FixedFit();
        if (f.Why != null)
            return changed;
        ImGuiSafe.TextColoredWrapped(ThDim, _wd.Mount switch
        {
            WeaponMount.Hardpoint => $"Made to the gun: a {f.W}x{f.L} plug, the row {f.Span:0.00} m across and {f.Length:0.00} m long with its recoil buffers. {char.ToUpperInvariant(f.Limit[0])}{f.Limit[1..]} sets its size.",
            WeaponMount.Casemate => $"Made to the gun: a {f.W}x{f.W} plug, a collar {f.CollarH:0.00} m tall (the well's depth), its ball {2 * f.Case.BallRMm / 1000f:0.00} m across at the hull's face, swinging {f.Case.Swing} deg either way.",
            _ => $"Made to the gun: a {f.D} m round plug, the breech {f.Spinal.DMm / 1000f:0.00} m behind the plate, the muzzle {f.Clear:0.00} m out past it. A socket {f.Depth:0.00} m deep takes it. {char.ToUpperInvariant(f.Limit[0])}{f.Limit[1..]} sets its size.",
        });
        return changed;
    }

    /// <summary>A scripted run's view (--sd-do "wview YAW PITCH", degrees; "wview frame" puts it back): the picture turned from the usual side, as a drag turns it.</summary>
    public void WeaponDesignerTestView(float yawDeg, float pitchDeg)
    {
        if (float.IsNaN(yawDeg))
        {
            WdFrameView(); // ("wview frame": the view the designer starts from)
            return;
        }
        WeaponPreview.Turn(0, 0, 0, reset: true);
        WeaponPreview.Turn(yawDeg * MathF.PI / 180, pitchDeg * MathF.PI / 180, 0);
    }
}
