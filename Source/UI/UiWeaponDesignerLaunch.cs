using Brutal.ImGuiApi;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer's launcher steps (fixed mounts brief L1, 2026-12-06): the kind cards with their pictures, the grid rows (across and
/// up, or stations), Works (the Reload Hoist, magazine racks in missiles, the salvo, reloads and reload time) and Armour (the box's front or
/// the well's hatches, the plate, blast vents). Kept apart from the gun mounts' steps in UiWeaponDesignerFrame.cs.
/// </summary>
public sealed partial class Ui
{
    private static readonly string[] WdLaunchSubs = ["missiles in an armoured box, doors in front", "cells nose up in a well, flush", "an open rack under the hull", "a box that rises from a flush well", "a box on a turret's ring and pivot"];
    private static readonly string[] WdLaunchWords = ["Box", "Cells", "Pylon", "Pop-out", "Turreted"]; // (the cards' names; the kinds' own are the file's)
    private static string WdLaunchWord(string kind) => Array.IndexOf(WeaponDesign.Launchers, kind) is var i and >= 0 ? WdLaunchWords[i] : kind;
    private static readonly string[] WdLaunchTiles = ["Missile Box Shell", "Missile Cell Well", "Reload Hoist S", "Piston 3x3 Long", "Turret Ring M"];
    private static readonly string[] WdBoxDoorSubs = ["each cell its own hinged flap", "a row behind two side-hinged leaves", "a row behind one door that rolls up", "nothing in front: lightest, no cover"];
    private static readonly string[] WdHatchSubs = ["a hinged lid over each cell", "one cover that slides off them all"];

    /// <summary>The Mount step's launcher kinds, with the kind's picture.</summary>
    private bool WdLeftLaunchKinds()
    {
        var changed = false;
        WdHeadS("LAUNCHER");
        SandboxTiles.WantFew();
        var col = 0;
        for (var k = 0; k < WeaponDesign.Launchers.Length; k++)
        {
            var l = WeaponDesign.Launchers[k];
            if (WdCard(420 + k, WdPartTile(WdLaunchTiles[k]), WdLaunchWords[k], WdLaunchSubs[k], _wd.Launcher == l, null, ref col) && _wd.Launcher != l)
            {
                _wd.SetLauncher(l);
                changed = true;
            }
        }
        if (col == 1)
            ImGui.NewLine();
        ImGui.TextColored(ThDim, "The racks, the box or well, its doors and the plug follow the missile and the grid on the right."u8);
        return changed;
    }

    /// <summary>The Mount step's rows: a box's cells across and rows up, a well's columns and cells along, a pylon's stations.</summary>
    private bool WdInspectLaunchMount()
    {
        var changed = false;
        if (_wd.Launcher == "Pylon")
        {
            var n = Math.Clamp(_wd.Count, 1, WeaponDesign.PylonStationsMost);
            if (WdRowInt(30, "Stations", ref n, 1, WeaponDesign.PylonStationsMost, "%.0f", "Missiles on the open rack, side by side: the plug widens to take them.") && n != _wd.Count)
            {
                _wd.Count = n;
                changed = true;
            }
        }
        else
        {
            var cells = _wd.Launcher == "Cells";
            var (aMost, uMost) = WeaponDesign.LauncherGridMost(_wd.Launcher);
            var a = Math.Clamp(_wd.Across, 1, aMost);
            if (WdRowInt(31, cells ? "Columns" : "Across", ref a, 1, aMost, "%.0f", cells ? "Columns of cells across the well, a spine and a rack each." : "Cells side by side in each row.") && a != _wd.Across)
            {
                _wd.Across = a;
                changed = true;
            }
            var u = Math.Clamp(_wd.Up, 1, uMost);
            if (WdRowInt(32, cells ? "Cells along" : "Rows up", ref u, 1, uMost, "%.0f", cells ? "Cells along each column." : "Rows stacked in the box, a rack under each shelf.") && u != _wd.Up)
            {
                _wd.Up = u;
                changed = true;
            }
        }
        if (_wd.Launcher == "Popout")
            changed |= WdInspectPopout();
        else if (_wd.Launcher == "Turret")
            changed |= WdInspectLaunchTurret();
        var (w, l) = _wd.LaunchPlug();
        ImGuiSafe.TextColoredWrapped(ThDim, _wd.Round ? $"A salvo of {_wd.Salvo}, on a {w} m round plug ({_wd.Style}): {_wd.FitWords()}" : $"A salvo of {_wd.Salvo}, on a {w}x{l} plug ({_wd.Style}){WdPlugSetBy(w, l)}.");
        return changed;
    }

    /// <summary>A pop-out's rows (brief L2): how far the box rises clear of the hull, and whether it stows when the fire signal ends.</summary>
    private bool WdInspectPopout()
    {
        var changed = false;
        var r = _wd.RiseCm;
        if (WdRowInt(33, "Rise", ref r, WeaponDesign.RiseLeastCm, WeaponDesign.RiseMostCm, "%.0f cm", "How far the box's floor clears the hull when raised: its piston pushes it up through the plug's hole first, then the salvo goes.") && r != _wd.RiseCm)
        {
            _wd.RiseCm = r;
            changed = true;
        }
        var stow = _wd.Stow;
        if (WdRowCheck(34, "Stow after", ref stow, "On: the box goes down into its well again when the fire signal ends. Off: a latch holds it up once raised.") && stow != _wd.Stow)
        {
            _wd.Stow = stow;
            changed = true;
        }
        return changed;
    }

    /// <summary>A turreted launcher's rows (brief L2): its pivot (a trunnion cradle or a fixed-elevation mount) and its angles.</summary>
    private bool WdInspectLaunchTurret()
    {
        var changed = false;
        var fixedMount = _wd.Pivot == PivotKind.Fixed;
        if (WdRowCheck(35, "Fixed angle", ref fixedMount, "Off: a trunnion cradle the gunner elevates. On: a fixed-elevation mount, lighter, held at one angle; the ring still trains it.") && fixedMount != (_wd.Pivot == PivotKind.Fixed))
        {
            _wd.Pivot = fixedMount ? PivotKind.Fixed : PivotKind.Cradle;
            (_wd.ElevMin, _wd.ElevMax) = fixedMount ? (30, 30) : (WeaponDesign.TurretElevMin, WeaponDesign.TurretElevMax);
            changed = true;
        }
        var band = WeaponDesign.PivotBand(_wd.Pivot);
        if (_wd.Pivot == PivotKind.Fixed)
        {
            var a = _wd.ElevMin;
            if (WdRowInt(36, "Angle", ref a, band.MinLo, band.MinHi, "%.0f deg", "The angle the box is held at.") && a != _wd.ElevMin)
            {
                (_wd.ElevMin, _wd.ElevMax) = (a, a);
                changed = true;
            }
            return changed;
        }
        var lo = _wd.ElevMin;
        if (WdRowInt(36, "Lowest", ref lo, band.MinLo, band.MinHi, "%.0f deg", "How far the gunner can depress the box.") && lo != _wd.ElevMin)
        {
            _wd.ElevMin = lo;
            changed = true;
        }
        var hi = _wd.ElevMax;
        if (WdRowInt(37, "Highest", ref hi, band.MaxLo, band.MaxHi, "%.0f deg", "How far the gunner can raise the box: higher lifts its pivot, so the box's back clears the floor.") && hi != _wd.ElevMax)
        {
            _wd.ElevMax = hi;
            changed = true;
        }
        return changed;
    }

    /// <summary>The Works step's left panel for a launcher: the Reload Hoist on or off.</summary>
    private bool WdLeftLaunchWorks(ref int col)
    {
        if (_wd.Launcher is "Pylon" or "Popout" or "Turret")
        {
            ImGuiSafe.TextColoredWrapped(ThDim, _wd.Launcher switch
            {
                "Popout" => "A pop-out box rides its piston up out of the well: no hoist can follow it, so it is reloaded by hand.",
                "Turret" => "A turreted box is reloaded by hand: the Turret Ring's well has no room round the trunk for a hoist's magazine racks.",
                _ => "An open rack is reloaded by hand: no works under it.",
            });
            return false;
        }
        SandboxTiles.WantFew();
        var changed = false;
        if (WdCard(703, WdPartTile(_wd.MissileMeasure() is { } hm ? WeaponDesign.HoistFor(hm) : "Reload Hoist S"), "Reload Hoist", _wd.Hoist ? "on: reloads after a salvo" : "off: one salvo", _wd.Hoist, null, ref col,
                _wd.Launcher == "Cells" ? "A Reload Hoist on the well's floor with two magazine racks: it loads the cells again after a salvo. Without it the well is shallow." : "A Reload Hoist under the plate with two magazine racks: it loads the box again after a salvo. Without it the box stands on a Proud socket."))
        {
            _wd.Hoist = !_wd.Hoist;
            changed = true;
        }
        return changed;
    }

    /// <summary>The Works step's rows for a launcher: the magazine racks in missiles, then the salvo, the reloads and the time to load a salvo again.</summary>
    private bool WdInspectLaunchWorks()
    {
        var changed = false;
        WdHeadS("WORKS");
        if (_wd.Launcher != "Pylon" && _wd.Hoist)
        {
            var most = _wd.MissileMeasure() is { } ms ? _wd.MagazineFor(ms) : WeaponDesign.MagazineRackMost;
            var m = Math.Clamp(_wd.Magazine, 0, most);
            if (WdRowInt(40, "On each rack", ref m, 0, most, "%.0f", "Missiles on each of the hoist's two magazine racks, sized to the missile: they stack up the hoist's side, so a bigger missile takes fewer.") && m != _wd.Magazine)
            {
                _wd.Magazine = m;
                changed = true;
            }
        }
        var (salvo, reloads, secs) = _wd.LaunchNumbers();
        ImGuiSafe.TextColoredWrapped(ThText, reloads > 0
            ? $"Salvo {salvo}, {reloads} reloads: the hoist loads a salvo again in about {secs:0} s."
            : $"Salvo {salvo}, no reloads{(_wd.Launcher is "Pylon" or "Popout" or "Turret" ? ": reload it by hand" : "")}.");
        return changed;
    }

    /// <summary>The Armour step's left panel for a launcher: the box's front or the well's hatches.</summary>
    private bool WdLeftLaunchArmour()
    {
        var changed = false;
        if (_wd.Launcher == "Pylon")
        {
            WdHeadS("ARMOUR");
            ImGui.TextColored(ThDim, "An open rack has no armour: its missiles hang in the open."u8);
            return false;
        }
        var cells = _wd.Launcher == "Cells";
        WdHeadS(cells ? "HATCHES" : "FRONT");
        if (_wd.Launcher is "Popout" or "Turret")
        {
            ImGuiSafe.TextColoredWrapped(ThDim, _wd.Launcher == "Popout"
                ? "An open front: stowed, the box sits in its well under the hull, and a door can't swing on a piston."
                : "An open front: a door can't swing on a turret's pivot.");
            ImGui.Spacing();
            var c2 = 0;
            if (WdCard(870, -1, "Blast vents", _wd.Vents ? "on: louvres on the back" : "off: a plain back", _wd.Vents, null, ref c2, "Louvres on the box's back that let a cooking-off missile's blast out."))
            {
                _wd.Vents = !_wd.Vents;
                return true;
            }
            if (c2 == 1)
                ImGui.NewLine();
            return false;
        }
        var words = cells ? WeaponDesign.HatchWords : WeaponDesign.BoxDoorWords;
        var subs = cells ? WdHatchSubs : WdBoxDoorSubs;
        var col = 0;
        for (var i = 0; i < words.Length; i++)
            if (WdCard(860 + i, -1, words[i], subs[i], _wd.Doors == i, null, ref col) && _wd.Doors != i)
            {
                _wd.Doors = i;
                changed = true;
            }
        if (col == 1)
            ImGui.NewLine();
        if (!cells)
        {
            ImGui.Spacing();
            col = 0;
            if (WdCard(870, -1, "Blast vents", _wd.Vents ? "on: louvres on the back" : "off: a plain back", _wd.Vents, null, ref col, "Louvres on the box's back that let a cooking-off missile's blast out."))
            {
                _wd.Vents = !_wd.Vents;
                changed = true;
            }
            if (col == 1)
                ImGui.NewLine();
        }
        return changed;
    }

    /// <summary>The Armour step's rows for a launcher: the plate.</summary>
    private bool WdInspectLaunchArmour()
    {
        var changed = false;
        WdHeadS("ARMOUR");
        if (_wd.Launcher == "Pylon")
        {
            ImGui.TextColored(ThDim, "Nothing to set on an open rack."u8);
            return false;
        }
        var t = _wd.PlateMm;
        if (WdRowInt(80, "Plate", ref t, WeaponDesign.PlateLeastMm, WeaponDesign.PlateMostMm, "%.0f mm", "The box's or the well's plate (and its doors'): thicker is heavier and takes more.") && t != _wd.PlateMm)
        {
            _wd.PlateMm = t;
            changed = true;
        }
        return changed;
    }

    /// <summary>Why the launcher can't take a missile (null: it can), for the missile cards.</summary>
    private string? WdMissileWhy(string key)
    {
        var d = _wd.Copy();
        d.Missile = key;
        return d.Refusal();
    }

    /// <summary>A scripted run's view (--sd-do "wview top|cut|uncut|frame"): the rail's Top, Cut on or off, or Frame.</summary>
    public void WeaponDesignerTestView(string view)
    {
        switch (view)
        {
            case "top":
                WeaponPreview.TopView();
                break;
            case "cut":
                WeaponPreview.Cut = true;
                break;
            case "uncut":
                WeaponPreview.Cut = false;
                break;
            default:
                WdFrameView();
                break;
        }
    }

    /// <summary>The Armour step's line under its tab for a launcher: its doors or hatches and plate.</summary>
    private static string WdLaunchArmourSummary(WeaponDesign d) => d.Launcher switch
    {
        "Pylon" => "an open rack",
        "Cells" => $"{WeaponDesign.HatchWords[Math.Clamp(d.Doors, 0, WeaponDesign.HatchWords.Length - 1)]}, {d.PlateMm} mm",
        _ => $"{WeaponDesign.BoxDoorWords[Math.Clamp(d.Doors, 0, WeaponDesign.BoxDoorWords.Length - 1)]}, {d.PlateMm} mm",
    };

    /// <summary>When the hoist and its magazine racks, not the cells, set the plug's size: says so, with the plug without them (look check, L1).</summary>
    private string WdPlugSetBy(int w, int l)
    {
        if (!_wd.Hoist || _wd.Launcher == "Pylon")
            return "";
        var bare = _wd.Copy();
        bare.Hoist = false;
        var (bw, bl) = bare.LaunchPlug();
        return bw * bl < w * l ? $": the plug is set by the hoist and its magazine racks (without them, {bw}x{bl})" : "";
    }
}
