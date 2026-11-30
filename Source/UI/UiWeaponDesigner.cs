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

    private WeaponDesign _wd = new() { Name = "My Turret" };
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
            ImGui.TextColored(ThDim, "a turret module for a round socket"u8);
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
        ImGui.TextColored(ThDim, "Size"u8);
        ImGui.SameLine();
        if (ImGui.RadioButton("S: 2 m, one gun##wds"u8, _wd.Size == 'S') && _wd.Size != 'S')
        {
            _wd.Size = 'S';
            _wd.Ready = false;
            changed = true;
        }
        ImGui.SameLine();
        if (ImGui.RadioButton("M: 3 m, twin guns##wdm"u8, _wd.Size == 'M') && _wd.Size != 'M')
        {
            _wd.Size = 'M';
            changed = true;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Ring, trunnion, gunhouse, trunk and autoloader all come in the turret's size; M carries a pair of guns side by side."u8);
        ImGui.TextColored(ThDim, "Gun"u8);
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
        var most = WeaponDesign.MostSegments(_wd.Size);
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
        if (_wd.Size == 'M')
        {
            changed |= ImGui.Checkbox("Ready magazine##wdready"u8, ref _wd.Ready);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("An Ammo Container on the trunk: the guns' burst, refilled from the ship's feed."u8);
        }
        changed |= ImGui.Checkbox("Gunhouse##wdhouse"u8, ref _wd.Gunhouse);
        if (changed)
        {
            _wdCheck = null;
            _wdSaid = "";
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

    private void WdNumbers()
    {
        var r = _wdCheck ??= WeaponDesignCheck.Run(_wd);
        ImGui.TextColored(ThAmber, "NUMBERS"u8);
        if (r.Refused != null)
        {
            ImGuiSafe.TextColoredWrapped(ThBad, $"It can't be built: {r.Refused}.");
            if (r.Refused.Contains("Gunhouse", StringComparison.Ordinal))
                ImGui.TextColored(ThDim, "A bigger gun may fit without the gunhouse."u8);
        }
        else
        {
            ImGuiSafe.TextColored(ThText, $"{r.Parts} parts, {r.Mass / 1000:0.0} t.  Socket: Round Module Socket {_wd.D} m, Opening, {r.Depth:0.00} m deep.");
            foreach (var g in r.Guns)
                ImGuiSafe.TextColored(ThText, $"{g.Name}: {g.Damage:0} a shot, {g.Rpm:0} rpm, {g.Mag} a load{(g.Reload > 0 ? $", reload {g.Reload:0.0} s" : ", fed as it fires")}{(g.Ready ? " (ready magazine)" : "")}");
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
