using CallOfSlop.PartKit.Generators;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer (weapon assemblies, sheet 11; Sean 2026-11-29: its own screen, on its own console): the use key at a Weapon Designer
/// Console opens it over the match (Program.SandboxWeaponDesigner.cs). Laid out as the Weapon Workbench (Sean, 2026-12-01: "drag pieces on
/// and fully explore the customization"): on the left the gun's pieces to drag onto it (UiWeaponDesignerPieces.cs), in the middle the
/// design in 3D with a ring on each place a piece goes, and the gun's bore, barrel and charge under it; on the right the mount's choices
/// (<see cref="WeaponDesign"/>: size, ring, trunk, autoloader, ready magazine, gunhouse) and its numbers and checks
/// (<see cref="WeaponDesignCheck"/>, run again only when a choice changes). Undo and Redo step back through every change; Start from takes
/// up a shipped turret or one of the player's kept designs. Keep puts it in the player's
/// WeaponDesigns; Send to works asks Program to send its blueprint up from the console with a count, to the nearest Building Station
/// that takes it (Game.SandboxPlanBlueprintSend).
/// </summary>
public sealed partial class Ui
{
    public bool WeaponDesignerOpen { get; private set; }

    /// <summary>The blueprint Send to works asked for (its name, text and how many): Program sends it and sets it back to null.</summary>
    public (string Name, string Text, int Count)? WeaponDesignerSendAsk;

    private WeaponDesign _wd = WeaponDesign.New(WeaponMount.Turret, "My Turret"); // (a new turret's gun is built from pieces)
    private WeaponDesignCheck.Result? _wdCheck;
    private ImInputString? _wdName;
    private int _wdCount = 1;
    private List<WeaponDesign>? _wdKept;
    private string _wdSaid = "";
    private string? _wdSendWhy, _wdSendWhyFor; // (the name's send refusal, asked again only when the name changes)

    private string? WdSendWhy()
    {
        _wdSendWhyFor = _wd.Name;
        return _wdSendWhy = _wd.SendRefusal();
    }

    /// <summary>How many of a design one send may ask for.</summary>
    public const int WeaponSendMost = 20;

    public void OpenWeaponDesigner()
    {
        _wdMissiles = null;
        _wdBase ??= _wd.Copy();
        WdDragCancel();
        WeaponDesignerOpen = true;
        WeaponDesignerSendAsk = null;
        _wdKept = null;
        _wdCheck = null;
        _wdSaid = "";
        _wdName ??= new ImInputString(WeaponDesign.MaxName + 1);
        ImGuiSafe.SetInput(_wdName, _wd.Name);
    }

    public void CloseWeaponDesigner()
    {
        WeaponDesignerOpen = false;
        _wdKept = null;
        WeaponPreview.Forget();
    }

    private void WdUse(WeaponDesign d)
    {
        _wd = d.Copy();
        _wdKitKept = null; // (pieces a whole gun set aside belong to the design left)
        WdChanged();
        if (_wdName != null)
            ImGuiSafe.SetInput(_wdName, _wd.Name);
    }

    /// <summary>The designer (between NewFrame and Render). True while it stays open.</summary>
    public bool DrawWeaponDesigner()
    {
        if (!WeaponDesignerOpen)
            return false;
        var open = true;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + vp.WorkSize.X * 0.5f, vp.WorkPos.Y + vp.WorkSize.Y * 0.5f), ImGuiCond.Appearing, new float2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new float2(MathF.Min(1320 * _scale, vp.WorkSize.X * 0.95f), MathF.Min(780 * _scale, vp.WorkSize.Y * 0.9f)), ImGuiCond.Appearing);
        ImGui.SetNextWindowBgAlpha(0.97f);
        if (ImGui.Begin("Weapon Designer###weapondesigner"u8, ref open, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse))
        {
            ImGui.PushFont(FontHead, 22);
            ImGui.TextColored(ThText, "WEAPON DESIGNER"u8);
            ImGui.PopFont();
            ImGui.SameLine();
            ImGui.TextColored(ThDim, "a weapon module for a socket"u8);
            ImGui.Separator();
            WdToolbar();
            var r = _wdCheck ??= WeaponDesignCheck.Run(_wd);
            var avail = ImGui.GetContentRegionAvail();
            var leftW = avail.X * 0.24f;
            var midW = avail.X * 0.42f;
            if (ImGui.BeginChild("##wdpieces"u8, new float2(leftW, 0), ImGuiChildFlags.Borders))
                WdPieces();
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("##wdmid"u8, new float2(midW, 0), ImGuiChildFlags.None))
                WdCentre(r);
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("##wdright"u8, default, ImGuiChildFlags.None))
            {
                WdChoices();
                ImGui.Separator();
                WdNumbers(_wdCheck ??= WeaponDesignCheck.Run(_wd));
            }
            ImGui.EndChild();
            WdDragUpdate();
            WdShortcuts();
            WdCommit();
        }
        ImGui.End();
        if (!open)
            CloseWeaponDesigner();
        return WeaponDesignerOpen;
    }

    private void WdChoices()
    {
        var changed = false;
        ImGui.TextColored(ThAmber, "MOUNT"u8);
        for (var k = 0; k < WdMounts.Length; k++)
        {
            if (k > 0)
                ImGui.SameLine();
            ImGui.PushID(100 + k);
            if (ImGui.RadioButton(WdMounts[k].Label, _wd.Mount == (WeaponMount)k) && _wd.Mount != (WeaponMount)k)
            {
                var name = _wd.Name;
                _wd = WeaponDesign.New((WeaponMount)k, name);
                _wdKitKept = null;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip(WdMounts[k].Tip);
            ImGui.PopID();
        }
        changed |= _wd.Mount switch
        {
            WeaponMount.Hardpoint => WdHardpoint(),
            WeaponMount.Casemate => WdCasemate(),
            WeaponMount.Spinal => false, // (its gun is chosen under the picture: WdCentre)
            WeaponMount.Launcher => WdLauncher(),
            _ => WdTurret(),
        };
        if (changed)
            WdChanged();
    }

    /// <summary>Undo, Redo, Start from (the shipped modules and the player's kept designs) and the design's name, over the three columns.</summary>
    private void WdToolbar()
    {
        ImGui.BeginDisabled(_wdUndo.Count == 0 && !_wdPending);
        if (ImGui.Button("Undo"u8))
            WdUndo(false);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            WdTip("Steps back one change. Key: Ctrl+Z"u8);
        ImGui.SameLine();
        ImGui.BeginDisabled(_wdRedo.Count == 0);
        if (ImGui.Button("Redo"u8))
            WdUndo(true);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            WdTip("Does again what Undo took back. Key: Ctrl+Y"u8);
        ImGui.SameLine();
        if (ImGui.Button("Start from..."u8))
        {
            _wdKept = null;
            ImGui.OpenPopup("##wdstart"u8);
        }
        if (ImGui.IsItemHovered())
            WdTip("Take up a shipped module or one of your kept designs (Undo goes back to this one)."u8);
        if (ImGui.BeginPopup("##wdstart"u8))
        {
            WdStartList();
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        _wdName ??= new ImInputString(WeaponDesign.MaxName + 1);
        var dzW = MainMenu ? DesignerSwitcherWidth + ImGui.GetStyle().ItemSpacing.X : 0; // (the Designers drop-down at its end, on the main menu: UiDesigners.cs)
        ImGui.SetNextItemWidth(MathF.Max(120 * _scale, ImGui.GetContentRegionAvail().X - dzW));
        if (ImGui.InputTextWithHint("##wdname"u8, "Design name"u8, _wdName))
        {
            _wd.Name = ImGuiSafe.Text(_wdName).Trim();
            WdChanged();
        }
        if (MainMenu)
        {
            ImGui.SameLine();
            DesignerSwitcher("weapon");
        }
    }

    private void WdStartList()
    {
        _wdKept ??= WeaponDesignStore.List();
        {
            var n = 0;
            foreach (var s in WeaponDesign.Shipped)
            {
                ImGui.PushID(n++);
                if (ImGui.Selectable(s.Design.Name))
                {
                    var d = s.Design.Copy();
                    d.Name = s.Design.Name.Replace("Module ", "My ", StringComparison.Ordinal);
                    WdUse(d);
                }
                ImGui.PopID();
                ImGui.SameLine();
                ImGui.TextColored(ThDim, "shipped"u8);
            }
            foreach (var s in WeaponDesign.Starts)
            {
                ImGui.PushID(n++);
                if (ImGui.Selectable(s.Name))
                {
                    var d = s.Copy();
                    d.Name = s.Name.Replace("Module ", "My ", StringComparison.Ordinal);
                    WdUse(d);
                }
                ImGui.PopID();
                ImGui.SameLine();
                ImGui.TextColored(ThDim, "shipped"u8);
            }
            foreach (var d in _wdKept)
            {
                ImGui.PushID(n++);
                if (ImGui.Selectable(d.Name))
                    WdUse(d);
                ImGui.PopID();
                ImGui.SameLine();
                ImGui.TextColored(ThDim, "my designs"u8);
            }
        }
    }

    private static readonly (string Label, string Tip)[] WdMounts =
    [
        ("Turret", "A ring on a round plug: the guns turn all the way round, their works hang through the socket's opening."),
        ("Hardpoint", "Guns bolted straight onto a square plug, proud of the hull: the ship aims them. Cheap and light."),
        ("Casemate", "A gun in an armoured collar sunk in a Well socket, its ball swinging it 15 deg either way: broadside guns."),
        ("Spinal", "A gun in a Spinal Cradle along the ship's axis, through a round socket at the bow: the ship aims it."),
        ("Launcher", "Missiles: an armoured box, a well of vertical cells, or an open pylon rack, with or without its reloads."),
    ];

    private bool WdSize(string s, string m, string tip)
    {
        var changed = false;
        ImGui.TextColored(ThDim, "Size"u8);
        ImGui.SameLine();
        if (ImGui.RadioButton(s + "##wds", _wd.Size == 'S') && _wd.Size != 'S')
        {
            _wd.Size = 'S';
            _wd.Ready = false;
            _wd.RingCm = 0; // (a size's own ring and loader: a sized one is set again for the new size)
            _wd.Serves = 0;
            changed = true;
        }
        ImGui.SameLine();
        if (ImGui.RadioButton(m + "##wdm", _wd.Size == 'M') && _wd.Size != 'M')
        {
            _wd.Size = 'M';
            _wd.RingCm = 0;
            _wd.Serves = 0;
            changed = true;
        }
        if (ImGui.IsItemHovered())
            WdTip(tip);
        return changed;
    }

    private GunKit? _wdKitKept; // (the pieces a Whole gun click set aside, so a click back finds them)

    private bool WdGun()
    {
        var changed = false;
        if (WeaponDesign.KitMount(_wd.Mount))
        {
            ImGui.TextColored(ThDim, "Gun"u8);
            ImGui.SameLine();
            if (ImGui.RadioButton("Built from pieces##wdkit"u8, _wd.Kit != null) && _wd.Kit == null)
            {
                _wd.Kit = _wdKitKept ?? new GunKit();
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip("A receiver with a barrel (or a Twin Splitter and two), a feed, an action, a muzzle device and a scope bolted on: the weapon builder's own gun parts, scored as any gun built at a Gun Bench."u8);
            ImGui.SameLine();
            if (ImGui.RadioButton("Whole gun##wdwhole"u8, _wd.Kit == null) && _wd.Kit != null)
            {
                _wdKitKept = _wd.Kit;
                _wd.Kit = null;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip("One of the catalogue ship guns, its numbers fixed."u8);
        }
        if (_wd.Kit != null)
            return changed | WdKit(_wd.Kit);
        ImGui.TextColored(ThDim, "Whole gun"u8);
        for (var k = 0; k < WeaponDesign.Guns.Length; k++)
        {
            ImGui.SameLine();
            ImGui.PushID(k);
            if (ImGui.RadioButton(WeaponDesign.Guns[k], _wd.Gun == WeaponDesign.Guns[k]) && _wd.Gun != WeaponDesign.Guns[k])
            {
                _wd.Gun = WeaponDesign.Guns[k];
                changed = true;
            }
            ImGui.PopID();
        }
        if (!WeaponDesign.KitMount(_wd.Mount))
            ImGui.TextColored(ThDim, "A casemate and a spinal mount take a whole gun: their breech holds the gun by its back."u8);
        return changed;
    }

    // The action list's fire rates at the kit's bore (the builder's numbers and the pressed receiver's law: WeaponDesign.KitRpm), kept until a choice that moves them changes.
    private (string, int, int, string, int) _wdRpmFor;
    private readonly Dictionary<string, int> _wdRpm = [];

    private int WdRpm(string action)
    {
        var k = _wd.Kit!;
        var key = (k.Pattern, _wd.KitBoreMm, k.Barrels, $"{k.Feed}|{k.Barrel}|{k.Splitter}|{k.Fitting}|{k.Ammo}|{k.Muzzle}", k.Charge);
        if (key != _wdRpmFor)
        {
            _wdRpmFor = key;
            _wdRpm.Clear();
        }
        if (!_wdRpm.TryGetValue(action, out var rpm))
            _wdRpm[action] = rpm = _wd.KitRpm(action);
        return rpm;
    }

    // What the kit's lines show, worked out again only after a choice changes (WdChoices clears _wdKitSeen) or another design is taken up, never each frame.
    private List<int> _wdBores = [], _wdSeatBores = []; // (mm: every bore the Receiver die presses for the pattern, and those the mount's seat takes)
    private string _wdBoreText = "", _wdBoreMore = "";
    private float _wdBoreTyped = -1;

    /// <summary>The smallest receiver bore the designer's slider offers (mm): under it a shot already does the least damage at the fastest rate (brief 2).</summary>
    private const int WdLeastBoreMm = 20;
    private (int Least, int Most) _wdLengths;
    private string _wdActionNow = "", _wdBuiltOf = "", _wdBarrelM = "";
    private GunKit? _wdKitSeen;

    /// <summary>The designer's tooltips, wrapped (brief 2: a long one ran off the screen).</summary>
    private void WdTip(ImString t) => ImGuiSafe.WrappedTooltip(t, 420 * _scale);

    private void WdKitLines(GunKit k)
    {
        if (ReferenceEquals(_wdKitSeen, k))
            return;
        _wdKitSeen = k;
        _wdBores = WeaponDesign.PressBoresMm(k.Pattern);
        _wdSeatBores = _wd.KitBoresTaken().Where(mm => mm >= WdLeastBoreMm || mm == _wd.KitBoreMm).ToList();
        _wdBoreText = ImGuiSafe.EscapeString($"{WeaponDesign.BarrelBoreWords(WeaponDesign.BarrelBoreMm(k.Pattern, _wd.KitBoreMm))} (receiver {WeaponDesign.BoreWords(_wd.KitBoreMm)})"
            + (_wdSeatBores.Contains(_wd.KitBoreMm) ? "" : " - too big here"));
        _wdBoreMore = _wdSeatBores.Count > 0 && _wdBores.Count > 0 && _wdBores[^1] > _wdSeatBores[^1]
            ? $"Bigger bores need a bigger mount: {(_wd.Mount == WeaponMount.Turret ? (_wd.FitPin > 0 ? $"the {_wd.FitPin} m socket pin stops it here" : "past this, the turret outgrows a 4 m socket") : $"a {WeaponDesign.MountNames[(int)_wd.Mount]} takes up to {WeaponDesign.BoreWords(_wdSeatBores[^1])}; a turret takes more")}." : "";
        _wdLengths = _wd.KitLengths();
        _wdActionNow = $"{(k.Action.Length > 0 ? k.Action : "Stock action")}: {WdRpm(k.Action)} rpm";
        _wdBarrelM = $"{_wd.KitBarrelM:0.00} m";
        _wdBuiltOf = $"Built of{(_wd.GunCount > 1 ? $" (each of {_wd.GunCount} guns)" : "")}: {string.Join(", ", _wd.KitPartNames().Select(WeaponDesign.PieceWords))}.";
    }

    /// <summary>The gun built from pieces, under its picture: its receiver's bore, the barrel's length and the powder charge, and the parts it is built of (the pieces themselves are dragged on: UiWeaponDesignerPieces.cs).</summary>
    private bool WdKit(GunKit k)
    {
        var changed = false;
        WdKitLines(k);
        // The bore (brief 2): the barrel's inside, what a player means by a gun's bore; the receiver pressed to carry it follows (a design file
        // keeps the receiver's). The slider runs on a log scale over what this mount takes; a bore typed in cm goes to the nearest step.
        var bores = _wdSeatBores;
        var full = ImGui.GetContentRegionAvail().X;
        var labelW = 110 * _scale;
        if (bores.Count > 0)
        {
            float lo = MathF.Log10(bores[0]), hi = MathF.Log10(Math.Max(bores[^1], bores[0] + 1));
            var at = Math.Clamp(MathF.Log10(Math.Max(1, _wd.KitBoreMm)), lo, hi);
            ImGui.SetNextItemWidth(MathF.Max(120 * _scale, full - labelW - 80 * _scale));
            if (ImGui.SliderFloat("##wdbore"u8, ref at, lo, hi, _wdBoreText, ImGuiSliderFlags.NoInput))
            {
                var want = at;
                var bore = bores.MinBy(b => MathF.Abs(MathF.Log10(b) - want));
                if (bore != _wd.KitBoreMm)
                {
                    _wd.SetKitBore(bore);
                    changed = true;
                }
            }
            if (ImGui.IsItemHovered())
                WdTip($"The gun's bore: its barrel's inside, {WeaponDesign.BarrelBoreWords(WeaponDesign.BarrelBoreMm(k.Pattern, bores[0]))} to {WeaponDesign.BarrelBoreWords(WeaponDesign.BarrelBoreMm(k.Pattern, bores[^1]))} on this mount. The receiver is pressed to carry it ({WeaponDesign.PresetBore(k.Pattern)} cm is the catalogue {k.Pattern} receiver; any other is pressed to order). Against that receiver: damage x s squared, fire rate / s, reach x the square root of s, and under the catalogue size each round from a box is 1 / s squared shots. Now s = {_wd.KitScale:0.###}. Drag, or type the bore in cm in the box.");
            ImGui.SameLine();
            var typed = _wdBoreTyped >= 0 ? _wdBoreTyped : WeaponDesign.BarrelBoreMm(k.Pattern, _wd.KitBoreMm) / 10f;
            ImGui.SetNextItemWidth(70 * _scale);
            if (ImGui.InputFloat("Bore (cm)##wdboretype"u8, ref typed, 0, 0, "%.2f"u8, ImGuiInputTextFlags.EnterReturnsTrue) && typed > 0)
            {
                var want = typed * 10;
                var bore = bores.MinBy(b => MathF.Abs(MathF.Log(WeaponDesign.BarrelBoreMm(k.Pattern, b)) - MathF.Log(want)));
                if (bore != _wd.KitBoreMm)
                {
                    _wd.SetKitBore(bore);
                    changed = true;
                }
            }
            _wdBoreTyped = ImGui.IsItemActive() ? typed : -1;
            if (ImGui.IsItemHovered())
                WdTip("Type a bore in centimetres and press Enter: the nearest one this mount takes is used.");
            if (_wdBoreMore.Length > 0)
                ImGuiSafe.TextColoredWrapped(ThDim, _wdBoreMore);
        }
        else
            ImGuiSafe.TextColoredWrapped(ThBad, $"No {k.Pattern} receiver fits this mount.");
        var (least, most) = _wdLengths;
        if (most >= least)
        {
            var cal = Math.Clamp(k.Calibres, least, most);
            ImGui.SetNextItemWidth(MathF.Max(120 * _scale, full - labelW - 60 * _scale));
            if (ImGui.SliderInt("Barrel##wdcal"u8, ref cal, least, most, "%d calibres"u8) && cal != k.Calibres)
            {
                k.Calibres = cal;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip($"The barrel's length in calibres (its length over its bore): longer reaches further, spreads less and burns a big powder charge. Here {least} to {most}: the muzzle stays inside the socket's room.");
        }
        else
            ImGui.TextColored(ThBad, "No barrel fits ahead of this receiver inside the socket's room."u8);
        ImGui.SameLine();
        ImGuiSafe.TextColored(ThDim, _wdBarrelM);
        var charge = k.Charge;
        ImGui.SetNextItemWidth(MathF.Max(120 * _scale, full - labelW));
        if (ImGui.SliderInt("Powder charge##wdcharge"u8, ref charge, PowderCharge.Min, PowderCharge.Max, "%d%%"u8))
        {
            charge = Math.Clamp((int)MathF.Round(charge / 5f) * 5, PowderCharge.Min, PowderCharge.Max);
            if (charge != k.Charge)
            {
                k.Charge = charge;
                changed = true;
            }
        }
        if (ImGui.IsItemHovered())
            WdTip("How hard the round leaves: low is a slow round on a long arc, high a fast flat one with more recoil. A short barrel wastes the top of it and shoots wide."u8);
        if (changed)
            _wd.KitClampBarrel(); // (a wider bore may leave less room for the barrel)
        ImGui.TextColored(ThDim, "Fire rate"u8);
        ImGui.SameLine();
        ImGuiSafe.TextColored(ThText, _wdActionNow);
        // What it is built of: the pieces a works (or a player at a Gun Bench) puts together.
        ImGuiSafe.TextColoredWrapped(ThDim, _wdBuiltOf);
        // (brief 3: the Workbench's auto-complete, its rule: the rarest piece that fits each empty place)
        if (ImGui.Button("Auto-complete##wdauto"u8))
        {
            var d = _wd.Copy();
            var put = d.KitAutoComplete();
            if (put.Count == 0)
                _wdSaid = "Nothing to fill: every place that takes a piece has one (or none that fits is left).";
            else
            {
                _wd = d;
                WdChanged();
                changed = false; // (the design is a new copy: WdChanged has seen it)
                _wdSaid = $"Auto-complete put on the {string.Join(" and the ", put)} (Undo takes them off).";
            }
        }
        if (ImGui.IsItemHovered())
            WdTip("Fills the gun's empty places with the rarest piece that fits each, as the Workbench's A key does: a muzzle device and an optic. A feed, a fitting and the rounds stay your choice."u8);
        if (_wd.GunCount > 1)
        {
            ImGui.SameLine();
            ImGui.TextColored(ThDim, "Every gun on the mount is built alike."u8);
        }
        ImGui.TextColored(ThDim, "Rounds"u8);
        ImGui.SameLine();
        ImGuiSafe.TextColored(ThText, k.Ammo.Length > 0 ? k.Ammo : "FMJ (drag an ammo piece on to change)");
        if (ImGui.IsItemHovered())
            WdTip("What the gun is loaded with. Its ready magazine and a Ship Designer socket's store are filled with this type; a store you build yourself takes any type: set its Ammo type to match."u8);
        return changed;
    }

    private bool WdTurret()
    {
        var changed = false;
        // Brief 1 (Sean 2026-12-05): no turret size to pick. The guns, the pivot and the gunhouse are chosen; the pivot, gunhouse, floor,
        // ring and socket are made round them (WeaponDesign.Fit).
        ImGui.TextColored(ThDim, "Guns"u8);
        for (var n = 1; n <= WeaponDesign.GunsMost; n++)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{n}##wdguns{n}", _wd.TurretGuns == n) && _wd.TurretGuns != n)
            {
                _wd.TurretGuns = n;
                _wd.Serves = 0; // (the loader serves every gun again)
                changed = true;
            }
        }
        if (ImGui.IsItemHovered())
            WdTip("Guns side by side on one pivot: the pivot, gunhouse, ring and socket grow round them."u8);
        if (_wd.TurretGuns > 1)
        {
            ImGui.SameLine();
            var gap = _wd.SpacingCm;
            ImGui.SetNextItemWidth(120 * _scale);
            if (ImGui.SliderInt("apart##wdgap"u8, ref gap, 0, WeaponDesign.SpacingMostCm, "%d cm"u8) && gap != _wd.SpacingCm)
            {
                _wd.SpacingCm = gap;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip("A gap between the guns, filled by a spacer block: wider guns sweep wider, but feeds and splitters have room."u8);
        }
        // The pivot: what lifts the guns, and its limits.
        ImGui.SetNextItemWidth(170 * _scale);
        var kind = (int)_wd.Pivot;
        if (ImGui.BeginCombo("Pivot##wdpivot"u8, WeaponDesign.PivotWords[kind]))
        {
            for (var i = 0; i < WeaponDesign.PivotWords.Length; i++)
            {
                if (ImGui.Selectable(WeaponDesign.PivotWords[i], i == kind) && i != kind)
                {
                    _wd.Pivot = (PivotKind)i;
                    var b = WeaponDesign.PivotBand(_wd.Pivot);
                    (_wd.ElevMin, _wd.ElevMax) = (b.Min, b.Max);
                    changed = true;
                }
                if (ImGui.IsItemHovered())
                    WdTip(WdPivotTips[i]);
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            WdTip(WdPivotTips[kind]);
        var band = WeaponDesign.PivotBand(_wd.Pivot);
        if (_wd.Pivot == PivotKind.Fixed)
        {
            ImGui.SameLine();
            var a = _wd.ElevMin;
            ImGui.SetNextItemWidth(120 * _scale);
            if (ImGui.SliderInt("held at##wdfixed"u8, ref a, band.MinLo, band.MinHi, "%d deg"u8) && a != _wd.ElevMin)
            {
                (_wd.ElevMin, _wd.ElevMax) = (a, a);
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip("The angle the guns are held at: the turret still turns, the guns never lift."u8);
        }
        else
        {
            var (lo, hi) = (_wd.ElevMin, _wd.ElevMax);
            ImGui.SetNextItemWidth(110 * _scale);
            if (ImGui.SliderInt("##wdmin"u8, ref lo, band.MinLo, band.MinHi, ""u8) && lo != _wd.ElevMin)
            {
                _wd.ElevMin = lo;
                changed = true;
            }
            ImGui.SameLine();
            ImGuiSafe.TextColored(ThText, $"{_wd.ElevMin} deg lowest"); // (the value beside its slider: in it, the knob covered it)
            ImGui.SameLine();
            ImGui.SetNextItemWidth(110 * _scale);
            if (ImGui.SliderInt("##wdmax"u8, ref hi, band.MaxLo, band.MaxHi, ""u8) && hi != _wd.ElevMax)
            {
                _wd.ElevMax = hi;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip("How far the guns dip and lift: a wider swing needs a taller pivot and a deeper gunhouse."u8);
            ImGui.SameLine();
            ImGuiSafe.TextColored(ThText, $"{_wd.ElevMax} deg highest");
        }
        // The gunhouse: its style and options.
        ImGui.SetNextItemWidth(170 * _scale);
        var style = (int)_wd.House;
        if (ImGui.BeginCombo("Gunhouse##wdstyle"u8, WeaponDesign.HouseWords[style]))
        {
            for (var i = 0; i < WeaponDesign.HouseWords.Length; i++)
            {
                if (i != style && (HouseStyle)i is HouseStyle.Faceted or HouseStyle.Low)
                    continue; // (held back until their looks pass the look check: a file that names one still reads and builds)
                if (ImGui.Selectable(WeaponDesign.HouseWords[i], i == style) && i != style)
                {
                    _wd.House = (HouseStyle)i;
                    changed = true;
                }
                if (ImGui.IsItemHovered())
                    WdTip(WdHouseTips[i]);
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            WdTip(WdHouseTips[style]);
        if (_wd.House != HouseStyle.None)
        {
            var bustle = _wd.BustleCm;
            ImGui.SetNextItemWidth(110 * _scale);
            if (ImGui.SliderInt("bustle##wdbustle"u8, ref bustle, 0, 150, "%d cm"u8) && bustle != _wd.BustleCm)
            {
                _wd.BustleCm = bustle;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip("Room behind the guns past what they need: a longer house, swinging wider."u8);
            ImGui.SameLine();
            var armour = _wd.ArmourMm;
            ImGui.SetNextItemWidth(110 * _scale);
            if (ImGui.SliderInt("plate##wdarmour"u8, ref armour, 0, 300, armour == 0 ? "to gun"u8 : "%d mm"u8) && armour != _wd.ArmourMm)
            {
                _wd.ArmourMm = armour;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip("The gunhouse's plate: 0 makes it to the gun (40 mm on the shipped Autocannon's), thicker is heavier and slower to turn."u8);
            changed |= ImGui.Checkbox("Sight##wdsight"u8, ref _wd.Sight);
            ImGui.SameLine();
            changed |= ImGui.Checkbox("Hatch##wdhatch"u8, ref _wd.Hatch);
            ImGui.SameLine();
            changed |= ImGui.Checkbox("Vents##wdvents"u8, ref _wd.Vents);
        }
        // The socket: the smallest that takes it, or a pinned one.
        ImGui.SetNextItemWidth(170 * _scale);
        if (ImGui.BeginCombo("Fit to socket##wdpin"u8, _wd.FitPin == 0 ? "Smallest it fits" : $"{_wd.FitPin} m"))
        {
            for (var i = 0; i <= 4; i++)
                if (ImGui.Selectable(i == 0 ? "Smallest it fits" : $"{i} m", i == _wd.FitPin) && i != _wd.FitPin)
                {
                    _wd.FitPin = i;
                    _wd.RingCm = 0;
                    changed = true;
                }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            WdTip("Pin the round socket the turret must fit (a ship already cut for one): what outgrows it is named. Off, the smallest it fits is picked."u8);
        // The ring: the least that carries the house and its torque, widened by hand up to four fifths of the biggest socket (or the pinned one).
        var (least, mostCm) = (_wd.RingLeast(), _wd.RingMost);
        if (mostCm > least)
        {
            var ring = Math.Clamp(_wd.RingAcross, least, mostCm) / WeaponDesign.RingStepCm;
            ImGui.SetNextItemWidth(160 * _scale);
            if (ImGui.SliderInt("Ring across##wdring"u8, ref ring, least / WeaponDesign.RingStepCm, mostCm / WeaponDesign.RingStepCm, "%d0 cm"u8) && ring * WeaponDesign.RingStepCm != _wd.RingAcross)
            {
                _wd.RingCm = ring * WeaponDesign.RingStepCm == least ? 0 : ring * WeaponDesign.RingStepCm;
                _wd.Segments = Math.Min(_wd.Segments, Math.Max(1, _wd.MostSegmentsNow()));
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip($"The Turret Ring's diameter: {least / 100f:0.0#} m (the least that carries this gunhouse and turns it) to {mostCm / 100f:0.0#} m. A wider ring holds more torque and turns slower, and may need a bigger socket; 1, 1.6 and 2.4 m are the catalogue rings S, M and L, any other is pressed to order.");
        }
        var most = _wd.MostSegmentsNow();
        var seg = Math.Clamp(_wd.Segments, 1, Math.Max(1, most));
        ImGui.SetNextItemWidth(160 * _scale);
        if (ImGui.SliderInt("Trunk segments##wdseg"u8, ref seg, 1, Math.Max(1, most)) && seg != _wd.Segments)
        {
            _wd.Segments = seg;
            changed = true;
        }
        if (ImGui.IsItemHovered())
            WdTip("Turret Trunk segments under the floor, down the ring's bore: the works bolt to the last one. The trunk's size follows the guns."u8);
        changed |= ImGui.Checkbox("Autoloader##wdload"u8, ref _wd.Loader);
        if (ImGui.IsItemHovered())
            WdTip("Reloads the guns from the ring's feed while the turret turns."u8);
        if (_wd.Loader)
        {
            ImGui.SameLine();
            var serves = _wd.LoaderServes;
            var loaderMost = WeaponDesign.LoaderMostFor(_wd.Trunk, _wd.D);
            ImGui.SetNextItemWidth(120 * _scale);
            if (ImGui.SliderFloat("guns served##wdserves"u8, ref serves, WeaponDesign.LoaderLeast, loaderMost, "%.1f"u8))
            {
                serves = Math.Clamp(MathF.Round(serves * 2) / 2, WeaponDesign.LoaderLeast, loaderMost);
                if (serves != _wd.LoaderServes)
                {
                    _wd.Serves = serves == _wd.TurretGuns ? 0 : serves;
                    changed = true;
                }
            }
            if (ImGui.IsItemHovered())
                WdTip("How many guns the Autoloader keeps loaded, up to what fits inside the plug's hole: 1, 2 and 4 are the catalogue Autoloaders S, M and L, any other a loader pressed to its size. Short of the guns, each gun loads that share faster."u8);
        }
        if (_wd.Trunk >= 1)
        {
            changed |= ImGui.Checkbox("Ready magazine##wdready"u8, ref _wd.Ready);
            if (ImGui.IsItemHovered())
                WdTip("An Ammo Container on the trunk: the guns' burst, refilled from the ship's feed. Two guns or more (a trunk M or L) have room for it."u8);
            if (_wd.Ready)
            {
                ImGui.SameLine();
                var depth = (int)MathF.Round(_wd.ReadyDepth * 10);
                ImGui.SetNextItemWidth(110 * _scale);
                if (ImGui.SliderInt("deep##wdreadyx"u8, ref depth, (int)MathF.Round(WeaponDesign.ReadyLeast * 10), (int)MathF.Round(WeaponDesign.ReadyMost * 10), "%d0 cm"u8))
                {
                    var x = depth / 10f;
                    var v = MathF.Abs(x - WeaponDesign.ReadyOwn) < 1e-3f ? 0 : x;
                    if (MathF.Abs(v - _wd.ReadyX) > 1e-3f)
                    {
                        _wd.ReadyX = v;
                        changed = true;
                    }
                }
                if (ImGui.IsItemHovered())
                    WdTip("How far the ready magazine stands off the trunk: deeper holds more rounds, up to the plug's hole."u8);
                if (_wdCheck is { Refused: null } rc && rc.Guns.Count > 0 && rc.Guns[0].Ready)
                {
                    ImGui.SameLine();
                    ImGuiSafe.TextColored(ThDim, $"{rc.Guns[0].Mag} rounds a gun");
                }
            }
        }
        else
            _wd.Ready = false;
        // What it came to: the socket and why, the swing, the ring and the pivot.
        ImGuiSafe.TextColoredWrapped(ThDim, _wd.FitWords());
        return changed;
    }

    private static readonly string[] WdPivotTips =
    [
        "Trunnion cradle: the guns lift on side pins in a cradle, -10 to 70 deg. The shipped turrets' pivot.",
        "High-angle fork: tall fork arms let the guns lift to 90 deg for anti-air, at more weight and torque.",
        "Ball mantlet: each gun swings in a ball in an armoured front plate, a narrow 20 deg either way, well protected.",
        "Fixed elevation: no pivot motor; the guns are held at one angle and the turret only turns.",
    ];

    private static readonly string[] WdHouseTips =
    [
        "Slab: upright walls and a flat roof, the shipped gunhouse's look.",
        "Wedge: a long sloped glacis at the front, the sides running under it.",
        "Faceted: every plate bevelled, a cut-edged look.",
        "Shield: a front plate and cheeks only, open behind.",
        "Low mount: a low armoured base under the guns' lowest swing, the guns open above.",
        "None: the guns and pivot bare on the floor, lightest.",
    ];

    private bool WdHardpoint()
    {
        var changed = WdSize("S: 1x3, one gun", "M: 2x3, twin guns", "The plug the guns stand on, 3 m long so it holds a whole gun: a 2x3 takes a pair side by side.");
        changed |= ImGui.Checkbox("Ammo Box on each gun##wdbox"u8, ref _wd.Box);
        if (ImGui.IsItemHovered())
            WdTip("A reserve the gun fires when the ship's feed is cut or runs dry: hardpoints keep their magazines."u8);
        return changed;
    }

    private bool WdCasemate()
    {
        var changed = WdSize("S: 2x2", "M: 3x3, for a Cannon", "The collar and ball: S on a 2x2 plug in a well 1 m deep, M on a 3x3 in a well 1.25 m deep.");
        changed |= ImGui.Checkbox("Ammo Box on the gun##wdbox"u8, ref _wd.Box);
        if (ImGui.IsItemHovered())
            WdTip("A reserve on the gun, swinging with it: fired when the ship's feed is cut or runs dry."u8);
        return changed;
    }

    private List<(string Name, string Key)>? _wdMissiles;

    private bool WdLauncher()
    {
        var changed = false;
        ImGui.TextColored(ThDim, "Launcher"u8);
        for (var k = 0; k < WeaponDesign.Launchers.Length; k++)
        {
            ImGui.SameLine();
            ImGui.PushID(200 + k);
            var l = WeaponDesign.Launchers[k];
            if (ImGui.RadioButton(l switch { "Box" => "Box 2x3", "Cells" => "Cells 3x3", _ => "Pylon 1x3" }, _wd.Launcher == l) && _wd.Launcher != l)
            {
                _wd.Launcher = l;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                WdTip(l switch
                {
                    "Box" => "An armoured box proud of the hull: six missiles behind doors, fired along the socket's -z.",
                    "Cells" => "A deep well of four cells standing nose up, flush under the hull behind hatches.",
                    _ => "An open rack under a wing or the hull, on a Proud socket: one to three missiles, reloaded by hand.",
                });
            ImGui.PopID();
        }
        // The missiles: the shipped batteries' one, and the player's own from the Ordnance Bench (25 cm or less).
        if (_wdMissiles == null)
        {
            OrdnanceStore.EnsureLoaded();
            _wdMissiles = [("M25 radar-guided (shipped)", WeaponDesign.ShippedMissile)];
            foreach (var (name, key) in OrdnanceStore.Designs)
                if (OrdnanceDesign.Parse(key, out _) is { Kind: OrdKind.Missile, DiameterCm: <= WeaponDesign.MissileMostCm } && key != WeaponDesign.ShippedMissile)
                    _wdMissiles.Add((name, key));
        }
        var now = _wdMissiles.Find(m => m.Key == _wd.Missile).Name ?? "a missile this PC doesn't keep";
        ImGui.SetNextItemWidth(260 * _scale);
        if (ImGui.BeginCombo("Missile##wdmissile"u8, now))
        {
            foreach (var (name, key) in _wdMissiles)
                if (ImGui.Selectable(name, key == _wd.Missile) && key != _wd.Missile)
                {
                    _wd.Missile = key;
                    changed = true;
                }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            WdTip("Missiles designed at an Ordnance Bench, 25 cm across or less, are listed too."u8);
        if (_wd.Launcher == "Pylon")
        {
            var n = Math.Clamp(_wd.Count, 1, WeaponDesign.PylonMost);
            ImGui.SetNextItemWidth(160 * _scale);
            if (ImGui.SliderInt("Stations##wdstations"u8, ref n, 1, WeaponDesign.PylonMost) && n != _wd.Count)
            {
                _wd.Count = n;
                changed = true;
            }
            return changed;
        }
        changed |= ImGui.Checkbox("Reload Hoist and magazine##wdhoist"u8, ref _wd.Hoist);
        if (ImGui.IsItemHovered())
            WdTip("A Reload Hoist under the plate with two magazine racks: it loads the launcher again after a salvo. Without it the socket can be shallow."u8);
        if (_wd.Hoist)
        {
            var m = Math.Clamp(_wd.Magazine, 0, MissileModuleParts.MagazineMost);
            ImGui.SetNextItemWidth(160 * _scale);
            if (ImGui.SliderInt("On each magazine rack##wdmag"u8, ref m, 0, MissileModuleParts.MagazineMost) && m != _wd.Magazine)
            {
                _wd.Magazine = m;
                changed = true;
            }
        }
        return changed;
    }

    // ---- Stat bars (brief 3: the Workbench's bars, with the trial's values while a piece is dragged over the gun) ----------------------

    private WeaponDesign? _wdTrialCheckOf;
    private WeaponDesignCheck.Result? _wdTrialCheck;

    /// <summary>The dragged piece's trial design built and read (once per piece and design), or null when nothing is dragged or it doesn't build.</summary>
    private WeaponDesignCheck.Result? WdTrialCheck()
    {
        if (!_wdDragging || WdTrial() is not { } t)
            return null;
        if (!ReferenceEquals(t, _wdTrialCheckOf))
        {
            _wdTrialCheckOf = t;
            _wdTrialCheck = WeaponDesignCheck.Run(t);
        }
        return _wdTrialCheck is { Refused: null, Guns.Count: > 0 } ? _wdTrialCheck : null;
    }

    /// <summary>
    /// A bar on a log scale from <paramref name="lo"/> to <paramref name="hi"/>, as the Workbench's (WbBar): grey now, and while a piece is
    /// dragged the change in green or red, with the trial's own number in its colour and the change after it ("255 a shot +236%").
    /// </summary>
    private void WdBar(string label, float now, float? then, float lo, float hi, string fmt, bool higherIsBetter)
    {
        float Fill(float v) => v <= lo ? 0.02f : Math.Clamp(MathF.Log(v / lo) / MathF.Log(hi / lo), 0.02f, 1f);
        var dl = ImGui.GetWindowDrawList();
        var p0 = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        ImGui.Dummy(new float2(w, 20 * _scale));
        var (labelW, valueW) = (78 * _scale, 150 * _scale);
        DlText(dl, new float2(p0.X, p0.Y + 2 * _scale), Dim8, label);
        var b0 = new float2(p0.X + labelW, p0.Y + 6 * _scale);
        var bw = MathF.Max(20 * _scale, w - labelW - valueW);
        var b1 = b0 + new float2(bw, 8 * _scale);
        dl.AddRectFilled(b0, b1, new ImColor8(40, 43, 52, 255), 3 * _scale);
        var a = Fill(now);
        var changed = then is { } tv && MathF.Abs(tv - now) > MathF.Max(1e-3f, MathF.Abs(now) * 0.005f);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (changed)
        {
            var t = then!.Value;
            var c = Fill(t);
            var better = higherIsBetter ? t > now : t < now;
            dl.AddRectFilled(b0, new float2(b0.X + bw * MathF.Min(a, c), b1.Y), new ImColor8(200, 202, 210, 255), 3 * _scale);
            if (MathF.Abs(c - a) > 1e-4f)
                dl.AddRectFilled(new float2(b0.X + bw * MathF.Min(a, c), b0.Y), new float2(b0.X + bw * MathF.Max(a, c), b1.Y), better ? Green8 : Red8, 0);
            var txt = t.ToString(fmt, inv);
            DlText(dl, new float2(b1.X + 8 * _scale, p0.Y + 2 * _scale), better ? Green8 : Red8, txt);
            var ch = StatBars.Change(MathF.Max(now, 1e-3f), t);
            if (ch.Length > 0)
                DlText(dl, new float2(b1.X + 8 * _scale + ImGui.CalcTextSize(txt).X + 6 * _scale, p0.Y + 2 * _scale), better ? Green8 : Red8, ch);
        }
        else
        {
            dl.AddRectFilled(b0, new float2(b0.X + bw * a, b1.Y), new ImColor8(200, 202, 210, 255), 3 * _scale);
            DlText(dl, new float2(b1.X + 8 * _scale, p0.Y + 2 * _scale), White8, now.ToString(fmt, inv));
        }
    }

    private void WdStatBars(WeaponDesignCheck.Result r, WeaponDesignCheck.Result? t)
    {
        var g = r.Guns[0];
        WeaponDesignCheck.GunLine? h = t != null ? t.Guns[0] : null;
        var n = Math.Max(1, r.Guns.Count);
        ImGuiSafe.TextColored(ThText, n > 1 ? $"{g.Name}, x{n}" : g.Name);
        float Dps(WeaponDesignCheck.GunLine x) => x.Damage * x.Rpm / 60f;
        WdBar("Damage", g.Damage, h?.Damage, 1, 3000, "0.# a shot", true);
        WdBar("Fire rate", g.Rpm, h?.Rpm, 10, 3600, "0 rpm", true);
        WdBar("DPS", Dps(g) * n, h is { } hd ? Dps(hd) * Math.Max(1, t!.Guns.Count) : null, 1, 20000, "0 a s", true);
        WdBar("Load", g.Mag, h?.Mag, 1, 5000, "0 rounds", true);
        WdBar("Reload", MathF.Max(0.05f, g.Reload), h is { } hr ? MathF.Max(0.05f, hr.Reload) : null, 0.05f, 60, "0.0 s", false);
        WdBar("Reach", g.Range, h?.Range, 50, 2000, "0 m", true);
        WdBar("Spread", MathF.Max(0.01f, g.SpreadDeg), h is { } hs ? MathF.Max(0.01f, hs.SpreadDeg) : null, 0.05f, 10, "0.00 deg", false);
        WdBar("Kick", MathF.Max(0.1f, g.Kick), h is { } hk ? MathF.Max(0.1f, hk.Kick) : null, 0.5f, 5000, "0 N s", false);
        WdBar("Gun mass", MathF.Max(0.1f, r.GunMass), t != null ? MathF.Max(0.1f, t.GunMass) : null, 1, 20000, "0 kg", false);
        // (brief 2's look check: a big gun's own load is a handful; with a ready magazine it fires its share of that first)
        if (g.Ready)
            ImGuiSafe.TextColoredWrapped(ThDim, $"Load: {g.Mag} a gun from the ready magazine; the gun's own load is {g.OwnMag}.");
        else if (_wd.Mount == WeaponMount.Turret)
            ImGui.TextColored(ThDim, _wd.Trunk >= 1 ? "No ready magazine: tick Ready magazine for a burst past the gun's own load."u8
                : "No ready magazine: a turret on a trunk M (two guns or a bigger gun) takes one."u8);
        if (g.Reload <= 0)
            ImGui.TextColored(ThDim, "Fed as it fires: no reload."u8);
        if (g.Problem.Length > 0)
            ImGuiSafe.TextColoredWrapped(ThBad, $"The gun: {g.Problem}.");
    }

    private void WdNumbers(WeaponDesignCheck.Result r)
    {
        ImGui.TextColored(ThAmber, "NUMBERS"u8);
        if (r.Refused != null)
        {
            ImGuiSafe.TextColoredWrapped(ThBad, $"It can't be built: {r.Refused}.");
            if (_wd.Mount == WeaponMount.Turret && r.Refused.Contains("outgrows", StringComparison.Ordinal))
                ImGui.TextColored(ThDim, "A smaller gun, fewer guns, a narrower swing or a slimmer gunhouse may fit."u8);
        }
        else
        {
            ImGuiSafe.TextColored(ThText, $"{r.Parts} parts, {r.Mass / 1000:0.0} t.  Socket: {_wd.SocketName}, {_wd.Style}{(r.Depth > 0 ? $", {r.Depth:0.00} m deep" : "")}.");
            if (r.Missiles > 0)
                ImGuiSafe.TextColored(ThText, $"{r.Missiles} missiles aboard: a salvo of {r.Missiles - (_wd.Hoist && _wd.Launcher != "Pylon" ? 2 * _wd.Magazine : 0)}{(_wd.Hoist && _wd.Launcher != "Pylon" ? $", {2 * _wd.Magazine} in the magazine for the hoist" : ", no reloads")}.");
            if (r.Guns.Count > 0)
                WdStatBars(r, WdTrialCheck());
            ImGui.Spacing();
            ImGui.TextColored(ThAmber, "CHECKS"u8);
            foreach (var (ok, text) in r.Checks)
                ImGuiSafe.TextColoredWrapped(ok ? ThGood : ThBad, (ok ? "ok  " : "no  ") + text);
            foreach (var w in r.Warnings)
                ImGuiSafe.TextColoredWrapped(ThWarn, "note  " + w);
        }
        ImGui.Spacing();
        ImGui.Separator();
        if (ImGui.Button("Keep in my designs"u8))
        {
            if (_wd.SendRefusal() is { } why)
                _wdSaid = $"Not kept: {why}.";
            else
            {
                _wdSaid = WeaponDesignStore.Keep(_wd) ? $"Kept as {_wd.Name}." : "It couldn't be written (see the log).";
                _wdKept = null;
            }
        }
        if (MainMenu)
        {
            ImGui.TextColored(ThDim, "Send to works from a Weapon Designer Console."u8); // (the main menu has no works: UiDesigners.cs)
            if (_wdSaid.Length > 0)
                ImGuiSafe.TextColoredWrapped(ThDim, _wdSaid);
            return;
        }
        ImGui.SetNextItemWidth(110 * _scale);
        ImGui.InputInt("How many##wdcount"u8, ref _wdCount, 1, 5);
        _wdCount = Math.Clamp(_wdCount, 1, WeaponSendMost);
        ImGui.SameLine();
        var sendWhy = !r.Ok ? null : _wdSendWhyFor == _wd.Name ? _wdSendWhy : WdSendWhy();
        var canSend = r.Ok && sendWhy == null;
        if (!canSend)
            ImGui.BeginDisabled();
        if (PrimaryButton("Send to works"u8))
        {
            WeaponDesignerSendAsk = (_wd.Name, _wd.Text(r.Depth), _wdCount);
            _wdSaid = "";
        }
        if (!canSend)
            ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            WdTip("Its blueprint goes to the nearest free, powered Building Station that takes it, which builds it as many times as asked; the blueprint is kept among yours on the host."u8);
        if (sendWhy != null)
            ImGuiSafe.TextColoredWrapped(ThWarn, $"Not sent: {sendWhy}.");
        if (_wdSaid.Length > 0)
            ImGuiSafe.TextColoredWrapped(ThDim, _wdSaid);
    }
}
