using CallOfSlop.PartKit.Generators;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer (weapon assemblies, sheet 11; Sean 2026-11-29: its own screen, on its own console): the use key at a Weapon Designer
/// Console opens it over the match (Program.SandboxWeaponDesigner.cs). On the left the design (<see cref="WeaponDesign"/>): its name, size,
/// gun, trunk segments, autoloader, ready magazine and gunhouse, and the player's kept designs and the shipped turrets to start from; on the
/// right its numbers and checks (<see cref="WeaponDesignCheck"/>, run again only when a choice changes). Keep puts it in the player's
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
        _wdCheck = null;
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
        ImGui.SetNextWindowSize(new float2(MathF.Min(860 * _scale, vp.WorkSize.X * 0.95f), MathF.Min(600 * _scale, vp.WorkSize.Y * 0.9f)), ImGuiCond.Appearing);
        ImGui.SetNextWindowBgAlpha(0.97f);
        if (ImGui.Begin("Weapon Designer###weapondesigner"u8, ref open, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse))
        {
            ImGui.PushFont(FontHead, 22);
            ImGui.TextColored(ThText, "WEAPON DESIGNER"u8);
            ImGui.PopFont();
            ImGui.SameLine();
            ImGui.TextColored(ThDim, "a weapon module for a socket"u8);
            ImGui.Separator();
            var half = ImGui.GetContentRegionAvail().X * 0.5f;
            if (ImGui.BeginChild("##wdleft"u8, new float2(half - 6 * _scale, 0), ImGuiChildFlags.None))
                WdChoices();
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("##wdright"u8, default, ImGuiChildFlags.None))
                WdNumbers();
            ImGui.EndChild();
        }
        ImGui.End();
        if (!open)
            CloseWeaponDesigner();
        return WeaponDesignerOpen;
    }

    private void WdChoices()
    {
        var changed = false;
        _wdName ??= new ImInputString(WeaponDesign.MaxName + 1);
        ImGui.SetNextItemWidth(260 * _scale);
        if (ImGui.InputText("Name##wdname"u8, _wdName))
        {
            _wd.Name = ImGuiSafe.Text(_wdName).Trim();
            changed = true;
        }
        ImGui.TextColored(ThDim, "Mount"u8);
        for (var k = 0; k < WdMounts.Length; k++)
        {
            ImGui.SameLine();
            ImGui.PushID(100 + k);
            if (ImGui.RadioButton(WdMounts[k].Label, _wd.Mount == (WeaponMount)k) && _wd.Mount != (WeaponMount)k)
            {
                var name = _wd.Name;
                _wd = WeaponDesign.New((WeaponMount)k, name);
                changed = true;
            }
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip(WdMounts[k].Tip);
            ImGui.PopID();
        }
        changed |= _wd.Mount switch
        {
            WeaponMount.Hardpoint => WdHardpoint(),
            WeaponMount.Casemate => WdCasemate(),
            WeaponMount.Spinal => WdGun(),
            WeaponMount.Launcher => WdLauncher(),
            _ => WdTurret(),
        };
        if (changed)
        {
            _wdCheck = null;
            _wdSaid = "";
            _wdKitSeen = null;
        }

        ImGui.Separator();
        ImGui.TextColored(ThDim, "Start from"u8);
        _wdKept ??= WeaponDesignStore.List();
        if (ImGui.BeginChild("##wdlist"u8, new float2(0, 0), ImGuiChildFlags.None))
        {
            var n = 0;
            foreach (var s in WeaponDesign.Shipped)
            {
                ImGui.PushID(n++);
                if (ImGui.Button("Use"u8))
                {
                    var d = s.Design.Copy();
                    d.Name = s.Design.Name.Replace("Module ", "My ", StringComparison.Ordinal);
                    WdUse(d);
                }
                ImGui.PopID();
                ImGui.SameLine();
                ImGuiSafe.TextColored(ThText, s.Design.Name);
                ImGui.SameLine();
                ImGui.TextColored(ThDim, "shipped"u8);
            }
            foreach (var s in WeaponDesign.Starts)
            {
                ImGui.PushID(n++);
                if (ImGui.Button("Use"u8))
                {
                    var d = s.Copy();
                    d.Name = s.Name.Replace("Module ", "My ", StringComparison.Ordinal);
                    WdUse(d);
                }
                ImGui.PopID();
                ImGui.SameLine();
                ImGuiSafe.TextColored(ThText, s.Name);
                ImGui.SameLine();
                ImGui.TextColored(ThDim, "shipped"u8);
            }
            foreach (var d in _wdKept)
            {
                ImGui.PushID(n++);
                if (ImGui.Button("Use"u8))
                    WdUse(d);
                ImGui.PopID();
                ImGui.SameLine();
                ImGuiSafe.TextColored(ThText, d.Name);
                ImGui.SameLine();
                ImGui.TextColored(ThDim, "my designs"u8);
            }
        }
        ImGui.EndChild();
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
            ImGuiSafe.SetTooltip(tip);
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
                ImGui.SetTooltip("A receiver with a barrel (or a Twin Splitter and two), a feed, an action, a muzzle device and a scope bolted on: the weapon builder's own gun parts, scored as any gun built at a Gun Bench."u8);
            ImGui.SameLine();
            if (ImGui.RadioButton("Whole gun##wdwhole"u8, _wd.Kit == null) && _wd.Kit != null)
            {
                _wdKitKept = _wd.Kit;
                _wd.Kit = null;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("One of the catalogue ship guns, its numbers fixed."u8);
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
        var key = (k.Pattern, _wd.KitBore, k.Barrels, k.Feed, k.Charge);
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
    private List<int> _wdBores = [];
    private (int Least, int Most) _wdLengths;
    private string _wdActionNow = "", _wdBuiltOf = "", _wdBarrelM = "";
    private GunKit? _wdKitSeen;

    private void WdKitLines(GunKit k)
    {
        if (ReferenceEquals(_wdKitSeen, k))
            return;
        _wdKitSeen = k;
        _wdBores = WeaponDesign.KitBores(_wd.Mount, k.Pattern);
        _wdLengths = _wd.KitLengths();
        _wdActionNow = $"{(k.Action.Length > 0 ? k.Action : "Stock action")}: {WdRpm(k.Action)} rpm";
        _wdBarrelM = $"{_wd.KitBarrelM:0.00} m";
        _wdBuiltOf = $"Built of{(_wd.GunCount > 1 ? $" (each of {_wd.GunCount} guns)" : "")}: {string.Join(", ", _wd.KitPartNames().Select(WeaponDesign.PieceWords))}.";
    }

    /// <summary>The gun built from pieces: its receiver's pattern and bore, the barrel's length and count, the action (its fire rate), feed, muzzle device, charge and scope, and the parts it is built of.</summary>
    private bool WdKit(GunKit k)
    {
        var changed = false;
        WdKitLines(k);
        ImGui.TextColored(ThDim, "Receiver"u8);
        for (var p = 0; p < GunKit.Patterns.Length; p++)
        {
            ImGui.SameLine();
            ImGui.PushID(300 + p);
            var pat = GunKit.Patterns[p];
            if (ImGui.RadioButton(pat switch { "rifle" => "Rifle", "heavy" => "Heavy", _ => "Shell" }, k.Pattern == pat) && k.Pattern != pat)
            {
                k.Pattern = pat;
                k.BoreCm = 0;
                if (!WeaponDesign.KitPieces(pat, PartCategory.Action).Exists(x => x.Part == k.Action))
                    k.Action = "";
                if (!WeaponDesign.KitPieces(pat, PartCategory.Feed).Exists(x => x.Part == k.Feed))
                    k.Feed = "";
                if (!WeaponDesign.KitPieces(pat, PartCategory.Muzzle).Exists(x => x.Part == k.Muzzle))
                    k.Muzzle = "";
                changed = true;
            }
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip(pat switch
                {
                    "rifle" => "A rifle receiver: rifle rounds, quick and light.",
                    "heavy" => "A heavy receiver: heavy rounds (the chain guns'), hard hitting and long reaching.",
                    _ => "A shell receiver: shells of eight pellets, a short wide spray.",
                });
            ImGui.PopID();
        }
        // The bore: the receiver pressed wider or narrower (5 cm steps), within what its seat takes.
        var bores = _wdBores;
        if (bores.Count > 0)
        {
            var bore = Math.Clamp(_wd.KitBore, bores[0], bores[^1]);
            ImGui.SetNextItemWidth(160 * _scale);
            if (ImGui.SliderInt("Bore##wdbore"u8, ref bore, bores[0], bores[^1], "%d cm"u8))
            {
                bore = bores.OrderBy(b => Math.Abs(b - bore)).First();
                var own = WeaponDesign.PresetBore(k.Pattern);
                if (bore != _wd.KitBore)
                {
                    k.BoreCm = bore == own ? 0 : bore;
                    changed = true;
                }
            }
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip($"The receiver's width: {bores[0]} to {bores[^1]} cm here ({WeaponDesign.PresetBore(k.Pattern)} cm is the catalogue receiver; any other is pressed to order). Its scale s = bore / {WeaponDesign.PresetBore(k.Pattern)} cm: damage x s squared, fire rate / s, magazine x s squared. Now s = {_wd.KitScale:0.00}.");
        }
        var (least, most) = _wdLengths;
        if (most >= least)
        {
            var cal = Math.Clamp(k.Calibres, least, most);
            ImGui.SetNextItemWidth(160 * _scale);
            if (ImGui.SliderInt("Barrel##wdcal"u8, ref cal, least, most, "%d calibres"u8) && cal != k.Calibres)
            {
                k.Calibres = cal;
                changed = true;
            }
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip($"The barrel's length in calibres (its length over its bore): longer reaches further, spreads less and burns a big powder charge. Here {least} to {most}: the muzzle stays inside the socket's room.");
        }
        else
            ImGui.TextColored(ThBad, "No barrel fits ahead of this receiver inside the socket's room."u8);
        ImGui.SameLine();
        ImGuiSafe.TextColored(ThDim, _wdBarrelM);
        ImGui.TextColored(ThDim, "Barrels"u8);
        ImGui.SameLine();
        if (ImGui.RadioButton("One##wdb1"u8, k.Barrels == 1) && k.Barrels != 1)
        {
            k.Barrels = 1;
            changed = true;
        }
        ImGui.SameLine();
        if (ImGui.RadioButton("Two on a Twin Splitter##wdb2"u8, k.Barrels == 2) && k.Barrels != 2)
        {
            k.Barrels = 2;
            changed = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A Twin Splitter on the receiver's front with a barrel on each output: one shot in, two half-shots out. Its outputs are 14 cm apart, so it takes thin barrels only."u8);
        // The action: what sets the fire rate. Each shows the rate it gives at this bore.
        var actions = WeaponDesign.KitPieces(k.Pattern, PartCategory.Action);
        ImGui.SetNextItemWidth(260 * _scale);
        if (ImGui.BeginCombo("Action##wdaction"u8, _wdActionNow))
        {
            if (ImGui.Selectable($"Stock action: {WdRpm("")} rpm", k.Action.Length == 0) && k.Action.Length > 0)
            {
                k.Action = "";
                changed = true;
            }
            foreach (var a in actions)
                if (ImGui.Selectable($"{a.Part}: {WdRpm(a.Part)} rpm ({a.About.Split(',')[0]})", a.Part == k.Action) && a.Part != k.Action)
                {
                    k.Action = a.Part;
                    changed = true;
                }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The action bolted on the receiver's back sets the fire rate (shown at this bore: a wider receiver fires slower). The stock one is the receiver's own."u8);
        var feeds = WeaponDesign.KitPieces(k.Pattern, PartCategory.Feed);
        ImGui.SetNextItemWidth(260 * _scale);
        if (ImGui.BeginCombo("Feed##wdfeed"u8, k.Feed.Length > 0 ? k.Feed : "None: fed straight"))
        {
            if (ImGui.Selectable("None: fed straight from the ship"u8, k.Feed.Length == 0) && k.Feed.Length > 0)
            {
                k.Feed = "";
                changed = true;
            }
            foreach (var f in feeds)
                if (ImGui.Selectable(f.Part, f.Part == k.Feed) && f.Part != k.Feed)
                {
                    k.Feed = f.Part;
                    changed = true;
                }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A magazine on the receiver's side: its rounds are a load, refilled from the ship's feed (an Autoloader speeds that). With none the gun is fed straight: a few seconds of fire held ready. Only feeds made for the receiver's rounds are listed."u8);
        var muzzles = WeaponDesign.KitPieces(k.Pattern, PartCategory.Muzzle);
        ImGui.SetNextItemWidth(260 * _scale);
        if (ImGui.BeginCombo("Muzzle##wdmuzzle"u8, k.Muzzle.Length > 0 ? k.Muzzle : "None"))
        {
            if (ImGui.Selectable("None"u8, k.Muzzle.Length == 0) && k.Muzzle.Length > 0)
            {
                k.Muzzle = "";
                changed = true;
            }
            foreach (var m in muzzles)
                if (ImGui.Selectable(m.Part, m.Part == k.Muzzle) && m.Part != k.Muzzle)
                {
                    k.Muzzle = m.Part;
                    changed = true;
                }
            ImGui.EndCombo();
        }
        var charge = k.Charge;
        ImGui.SetNextItemWidth(160 * _scale);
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
            ImGui.SetTooltip("How hard the round leaves: low is a slow round on a long arc, high a fast flat one with more recoil. A short barrel wastes the top of it and shoots wide."u8);
        changed |= ImGui.Checkbox("Gun Scope##wdscope"u8, ref k.Scope);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A scope on the receiver's top: its shots spread less."u8);
        if (changed && _wd.KitLengths() is var (lo2, hi2) && hi2 >= lo2)
            k.Calibres = Math.Clamp(k.Calibres, lo2, hi2); // (a wider bore, a splitter or a muzzle device may leave less room for the barrel)
        // What it is built of: the pieces a works (or a player at a Gun Bench) puts together.
        ImGuiSafe.TextColoredWrapped(ThDim, _wdBuiltOf);
        return changed;
    }

    private bool WdTurret()
    {
        var changed = WdSize("S: 2 m, one gun", "M: 3 m, twin guns", "Ring, trunnion, gunhouse, trunk and autoloader all come in the turret's size; M carries a pair of guns side by side.");
        changed |= WdGun();
        // The ring's size (sized pieces, Sean's answer Q5): from the turret's own to four fifths of its plug, in 10 cm steps; off S, M and L
        // the works' press makes it to order.
        var (least, mostCm) = (WeaponDesign.RingLeastCm(_wd.Size), WeaponDesign.RingMostCm(_wd.Size));
        var ring = Math.Clamp(_wd.RingAcross, least, mostCm) / WeaponDesign.RingStepCm;
        ImGui.SetNextItemWidth(160 * _scale);
        if (ImGui.SliderInt("Ring across##wdring"u8, ref ring, least / WeaponDesign.RingStepCm, mostCm / WeaponDesign.RingStepCm, "%d0 cm"u8) && ring * WeaponDesign.RingStepCm != _wd.RingAcross)
        {
            _wd.RingCm = ring * WeaponDesign.RingStepCm == least ? 0 : ring * WeaponDesign.RingStepCm;
            _wd.Segments = Math.Min(_wd.Segments, Math.Max(1, _wd.MostSegmentsNow()));
            changed = true;
        }
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip($"The Turret Ring's diameter: {least / 100f:0.0#} m (the size's own) to {mostCm / 100f:0.0#} m. A wider ring holds more torque and turns slower; 1, 1.6 and 2.4 m are the catalogue rings S, M and L, any other is pressed to order.");
        var most = _wd.MostSegmentsNow();
        var seg = Math.Clamp(_wd.Segments, 1, most);
        ImGui.SetNextItemWidth(160 * _scale);
        if (ImGui.SliderInt("Trunk segments##wdseg"u8, ref seg, 1, most) && seg != _wd.Segments)
        {
            _wd.Segments = seg;
            changed = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Turret Trunk segments under the floor, down the ring's bore: the works bolt to the last one."u8);
        changed |= ImGui.Checkbox("Autoloader##wdload"u8, ref _wd.Loader);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Reloads the guns from the ring's feed while the turret turns."u8);
        if (_wd.Loader)
        {
            ImGui.SameLine();
            var serves = _wd.LoaderServes;
            ImGui.SetNextItemWidth(120 * _scale);
            if (ImGui.SliderFloat("guns served##wdserves"u8, ref serves, WeaponDesign.LoaderLeast, WeaponDesign.LoaderMostFor(_wd.Size), "%.1f"u8))
            {
                serves = Math.Clamp(MathF.Round(serves * 2) / 2, WeaponDesign.LoaderLeast, WeaponDesign.LoaderMostFor(_wd.Size));
                var own = _wd.Size == 'M' ? 2 : 1;
                if (serves != _wd.LoaderServes)
                {
                    _wd.Serves = serves == own ? 0 : serves;
                    changed = true;
                }
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("How many guns the Autoloader keeps loaded, up to what fits inside the plug's hole: 1, 2 and 4 are the catalogue Autoloaders S, M and L, any other a loader pressed to its size. Short of the guns, each gun loads that share faster."u8);
        }
        if (_wd.Size == 'M')
        {
            changed |= ImGui.Checkbox("Ready magazine##wdready"u8, ref _wd.Ready);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("An Ammo Container on the trunk: the guns' burst, refilled from the ship's feed."u8);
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
                    ImGui.SetTooltip("How far the ready magazine stands off the trunk: deeper holds more rounds, up to the plug's hole."u8);
                if (_wdCheck is { Refused: null } rc && rc.Guns.Count > 0 && rc.Guns[0].Ready)
                {
                    ImGui.SameLine();
                    ImGuiSafe.TextColored(ThDim, $"{rc.Guns[0].Mag} rounds a gun");
                }
            }
        }
        changed |= ImGui.Checkbox("Gunhouse##wdhouse"u8, ref _wd.Gunhouse);
        return changed;
    }

    private bool WdHardpoint()
    {
        var changed = WdSize("S: 1x3, one gun", "M: 2x3, twin guns", "The plug the guns stand on, 3 m long so it holds a whole gun: a 2x3 takes a pair side by side.");
        changed |= WdGun();
        changed |= ImGui.Checkbox("Ammo Box on each gun##wdbox"u8, ref _wd.Box);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A reserve the gun fires when the ship's feed is cut or runs dry: hardpoints keep their magazines."u8);
        return changed;
    }

    private bool WdCasemate()
    {
        var changed = WdSize("S: 2x2", "M: 3x3, for a Cannon", "The collar and ball: S on a 2x2 plug in a well 1 m deep, M on a 3x3 in a well 1.25 m deep.");
        changed |= WdGun();
        changed |= ImGui.Checkbox("Ammo Box on the gun##wdbox"u8, ref _wd.Box);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A reserve on the gun, swinging with it: fired when the ship's feed is cut or runs dry."u8);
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
                ImGuiSafe.SetTooltip(l switch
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
            ImGui.SetTooltip("Missiles designed at an Ordnance Bench, 25 cm across or less, are listed too."u8);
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
            ImGui.SetTooltip("A Reload Hoist under the plate with two magazine racks: it loads the launcher again after a salvo. Without it the socket can be shallow."u8);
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

    private void WdNumbers()
    {
        var r = _wdCheck ??= WeaponDesignCheck.Run(_wd);
        WdPreview(r); // (the design in 3D, built again only when the check is: UiWeaponDesignerPreview.cs)
        ImGui.TextColored(ThAmber, "NUMBERS"u8);
        if (r.Refused != null)
        {
            ImGuiSafe.TextColoredWrapped(ThBad, $"It can't be built: {r.Refused}.");
            if (r.Refused.Contains("Gunhouse", StringComparison.Ordinal))
                ImGui.TextColored(ThDim, "A bigger gun may fit without the gunhouse."u8);
        }
        else
        {
            ImGuiSafe.TextColored(ThText, $"{r.Parts} parts, {r.Mass / 1000:0.0} t.  Socket: {_wd.SocketName}, {_wd.Style}{(r.Depth > 0 ? $", {r.Depth:0.00} m deep" : "")}.");
            if (r.Missiles > 0)
                ImGuiSafe.TextColored(ThText, $"{r.Missiles} missiles aboard: a salvo of {r.Missiles - (_wd.Hoist && _wd.Launcher != "Pylon" ? 2 * _wd.Magazine : 0)}{(_wd.Hoist && _wd.Launcher != "Pylon" ? $", {2 * _wd.Magazine} in the magazine for the hoist" : ", no reloads")}.");
            foreach (var g in r.Guns)
                ImGuiSafe.TextColoredWrapped(ThText, $"{g.Name}: {g.Damage:0} a shot, {g.Rpm:0} rpm, {g.Mag} a load{(g.Reload > 0 ? $", reload {g.Reload:0.0} s" : ", fed as it fires")}{(g.Ready ? " (ready magazine)" : "")}, reach {g.Range:0} m, spread {g.SpreadDeg:0.0} deg");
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
            ImGui.SetTooltip("Its blueprint goes to the nearest free, powered Building Station that takes it, which builds it as many times as asked; the blueprint is kept among yours on the host."u8);
        if (sendWhy != null)
            ImGuiSafe.TextColoredWrapped(ThWarn, $"Not sent: {sendWhy}.");
        if (_wdSaid.Length > 0)
            ImGuiSafe.TextColoredWrapped(ThDim, _wdSaid);
    }
}
