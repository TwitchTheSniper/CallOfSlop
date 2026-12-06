using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>Launchers in the Weapon Designer (fixed mounts briefs L0-L3, 2026-12-06): what a launcher is, kept apart from the gun mounts.</summary>
public sealed partial class WeaponDesign
{
    /// <summary>What a launcher is, for <see cref="About"/>. A launcher has no gun, so this reads nothing of <see cref="Gun"/> (brief L0: a kept launcher's file writes none).</summary>
    private string LauncherAbout()
    {
        var what = OrdnanceDesign.Parse(Missile, out _) is { } od && Missile != ShippedMissile ? $"{od.DiameterCm} cm missiles of the player's design" : "radar-guided missiles";
        var mag = Hoist && Launcher != "Pylon" ? $", with a Reload Hoist and two magazine racks of {MissileModuleParts.MagazineMost} ({Magazine} on each) under the plate that load it again" : ", no reloads";
        return Launcher switch
        {
            "Cells" => $"A 3x3 vertical-launch missile battery designed at a Weapon Designer Console: four {what} standing nose up in a deep well behind a hatch each, fired as a salvo by the plug's Data 1{mag}",
            "Pylon" => $"A 1x3 pylon designed at a Weapon Designer Console: an open rack of {Count} {what} hanging off the plug's face, fired as a salvo by the plug's Data 1; reload it by hand",
            _ => $"A 2x3 missile battery designed at a Weapon Designer Console: six {what} in an armoured box proud of the hull, two racks of three behind a door each, fired as a salvo by the plug's Data 1{mag}",
        };
    }
}
