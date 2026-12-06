using CallOfSlop.PartKit.Generators;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer's screen (brief 4, 2026-12-05; the review thread's mockup): full screen in the Ship Designer's frame. A top bar
/// (Back, Designers, the name, Undo, Redo, File, the socket pill, Keep, Send to works), four steps as tabs (Mount, Gun, Works, Armour,
/// each with a line saying what is chosen there and red when one of its checks fails), a left panel that holds only what the step
/// chooses from (as picture cards), the view (UiWeaponDesignerPreview.cs) and one inspector on the right: the step's settings as rows
/// (label, slider, typed value), the stat bars in the same place on every step, then the checks folded to one line.
/// </summary>
public sealed partial class Ui
{
    private static readonly string[] WdStepNames = ["MOUNT", "GUN", "WORKS", "ARMOUR"];
    private int _wdStep;
    private bool _wdChecksOpen, _wdNotesOpen, _wdBack;
    private readonly string[] _wdSummary = ["", "", "", ""];
    private readonly bool[] _wdStepBad = new bool[4];
    private object? _wdSummaryFor;
    private string _wdPill = "", _wdPillTip = "", _wdChecksLine = "", _wdNotesLine = "", _wdPartsLine = "";
    private readonly string?[] _wdMountWhy = new string?[5];

    /// <summary>The designer (between NewFrame and Render). True while it stays open.</summary>
    public bool DrawWeaponDesigner()
    {
        if (!WeaponDesignerOpen)
            return false;
        _wdBack = false;
        var r = _wdCheck ??= WeaponDesignCheck.Run(_wd);
        WdSummaries(r);
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.WorkPos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(vp.WorkSize, ImGuiCond.Always);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoScrollbar
                    | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBringToFrontOnFocus;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(0, 0));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, SdBg);
        ImGui.PushStyleColor(ImGuiCol.Button, ThSurface);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThSurfaceHot);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThSurfaceOn);
        if (ImGui.Begin("WEAPON DESIGNER###weapondesigner"u8, flags))
        {
            var p0 = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            var barH = 44 * _scale;
            var tabH = 54 * _scale;
            var sideW = MathF.Min(330 * _scale, size.X * 0.25f);
            var rightW = MathF.Min(360 * _scale, size.X * 0.27f);
            var dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(p0, p0 + new float2(size.X, barH), Sd8(SdPanel));
            ImGui.SetCursorScreenPos(p0 + new float2(10 * _scale, 9 * _scale));
            WdTopBar(r, size.X - 20 * _scale);
            WdTabs(dl, new float2(p0.X, p0.Y + barH), size.X, tabH);
            var top = p0.Y + barH + tabH;
            var h = size.Y - barH - tabH;
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(10 * _scale, 10 * _scale));
            ImGui.PushStyleColor(ImGuiCol.ChildBg, SdPanel);
            ImGui.SetCursorScreenPos(new float2(p0.X, top));
            if (ImGui.BeginChild("##wdleft"u8, new float2(sideW, h), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.None))
            {
                ImGui.PushTextWrapPos(0);
                if (WdLeft())
                    WdChanged();
                ImGui.PopTextWrapPos();
            }
            ImGui.EndChild();
            ImGui.SetCursorScreenPos(new float2(p0.X + size.X - rightW, top));
            if (ImGui.BeginChild("##wdright"u8, new float2(rightW, h), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.None))
            {
                ImGui.PushTextWrapPos(0);
                if (WdInspector())
                    WdChanged();
                WdNumbersPanel(_wdCheck ??= WeaponDesignCheck.Run(_wd));
                ImGui.PopTextWrapPos();
            }
            ImGui.EndChild();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();
            ImGui.SetCursorScreenPos(new float2(p0.X + sideW, top));
            if (ImGui.BeginChild("##wdview"u8, new float2(size.X - sideW - rightW, h), ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
                WdView(_wdCheck ??= WeaponDesignCheck.Run(_wd));
            ImGui.EndChild();
            WdDragUpdate();
            WdShortcuts();
            WdCommit();
        }
        ImGui.End();
        ImGui.PopStyleColor(4);
        ImGui.PopStyleVar();
        if (_wdBack)
            CloseWeaponDesigner();
        return WeaponDesignerOpen;
    }

    /// <summary>A tool run's step (--weapon-designer with --sd-do "wstep N"): shows step N (0 Mount ... 3 Armour).</summary>
    public void WeaponDesignerTestStep(int step) => _wdStep = Math.Clamp(step, 0, 3);

    /// <summary>A scripted run's pose (--sd-do "wpose ELEV [SWING]"): the elevation preview's angle, and Swing on at that turn (deg) or off.</summary>
    public void WeaponDesignerTestPose(float elev, float swing)
    {
        _wdElevDeg = elev;
        _wdSwing = !float.IsNaN(swing);
        _wdSwingAt = _wdSwing ? swing * MathF.PI / 180 : 0;
    }

    /// <summary>A tool run's design (--weapon-designer FILE, or the step "wdesign FILE"): opened as File > Start from does; refused ones are logged.</summary>
    public void WeaponDesignerTestLoad(string file)
    {
        try
        {
            if (WeaponDesign.FromJson(File.ReadAllText(file), out var why, false) is { } d)
                WdUse(d);
            else
                Console.WriteLine($"[weapon designer] tool run: {file} REFUSED: {why}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[weapon designer] tool run: {file} unreadable: {e.Message}");
        }
    }

    // ---- The top bar --------------------------------------------------------------------------------------------------------------

    private void WdTopBar(WeaponDesignCheck.Result r, float w)
    {
        var x0 = ImGui.GetCursorScreenPos().X;
        if (BackButton(null)) // (the one Back button, top left as on every page: UiBack.cs)
            _wdBack = true;
        if (ImGui.IsItemHovered())
            WdTip("Close the Weapon Designer. Your design stays here until you open another (Keep it to find it again later). Key: Esc"u8);
        if (MainMenu)
        {
            ImGui.SameLine();
            DesignerSwitcher("weapon");
        }
        ImGui.SameLine();
        _wdName ??= new ImInputString(WeaponDesign.MaxName + 1);
        ImGui.SetNextItemWidth(220 * _scale);
        if (ImGui.InputTextWithHint("##wdname"u8, "Design name"u8, _wdName))
        {
            _wd.Name = ImGuiSafe.Text(_wdName).Trim();
            WdChanged();
        }
        ImGui.SameLine();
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
        if (ImGui.Button("File v"u8))
        {
            _wdKept = null;
            ImGui.OpenPopup("##wdfile"u8);
        }
        if (ImGui.BeginPopup("##wdfile"u8))
        {
            if (ImGui.BeginMenu("Start from"u8))
            {
                WdStartList();
                ImGui.EndMenu();
            }
            if (ImGui.MenuItem("Keep in my designs"u8))
                WdKeep();
            ImGui.EndPopup();
        }

        // The right-hand group: the socket pill, Keep, and Send to works (with how many at a console; dimmed away from one), clear of the fps counter.
        var st = ImGui.GetStyle();
        var keepW = ImGui.CalcTextSize("Keep"u8).X + 2 * st.FramePadding.X;
        var sendW = ImGui.CalcTextSize("Send to works"u8).X + 2 * st.FramePadding.X + (MainMenu ? 0 : 80 * _scale + st.ItemSpacing.X);
        var pillW = ImGui.CalcTextSize(_wdPill).X + 34 * _scale;
        var sp = st.ItemSpacing.X;
        var right = x0 + w - FpsCounter.Width;
        ImGui.SameLine();
        var y = ImGui.GetCursorScreenPos().Y;
        var px = MathF.Max(ImGui.GetCursorScreenPos().X, right - sendW - keepW - pillW - 2 * sp);
        ImGui.SetCursorScreenPos(new float2(px, y));
        WdPillDraw(r, pillW);
        ImGui.SameLine();
        if (ImGui.Button("Keep"u8))
            WdKeep();
        if (ImGui.IsItemHovered())
            WdTip("Keep it in your designs (File > Start from finds it)."u8);
        ImGui.SameLine();
        if (MainMenu)
        {
            ImGui.BeginDisabled();
            PrimaryButton("Send to works"u8);
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                WdTip("Send from a Weapon Designer Console: at one in a game, the design's blueprint goes to the nearest free, powered Building Station that takes it."u8);
            return;
        }
        ImGui.SetNextItemWidth(80 * _scale);
        ImGui.InputInt("##wdcount"u8, ref _wdCount, 1, 5);
        _wdCount = Math.Clamp(_wdCount, 1, WeaponSendMost);
        if (ImGui.IsItemHovered())
            WdTip("How many the works builds."u8);
        ImGui.SameLine();
        var sendWhy = !r.Ok ? null : _wdSendWhyFor == _wd.Name ? _wdSendWhy : WdSendWhy();
        var canSend = r.Ok && sendWhy == null;
        ImGui.BeginDisabled(!canSend);
        if (PrimaryButton("Send to works"u8))
        {
            WeaponDesignerSendAsk = (_wd.Name, _wd.Text(r.Depth), _wdCount);
            _wdSaid = "";
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            WdTip(sendWhy != null ? $"Not sent: {sendWhy}." : !r.Ok ? "It can't be sent until every check passes." :
                "Its blueprint goes to the nearest free, powered Building Station that takes it, which builds it as many times as asked; the blueprint is kept among yours on the host.");
    }

    private void WdKeep()
    {
        if (_wd.SendRefusal() is { } why)
            _wdSaid = $"Not kept: {why}.";
        else
        {
            _wdSaid = WeaponDesignStore.Keep(_wd) ? $"Kept as {_wd.Name}." : "It couldn't be written (see the log).";
            _wdKept = null;
        }
    }

    /// <summary>The socket pill: which socket the design needs (red when it can't be built); its hover says why that one.</summary>
    private void WdPillDraw(WeaponDesignCheck.Result r, float w)
    {
        var at = ImGui.GetCursorScreenPos();
        var h = ImGui.GetFrameHeight();
        ImGui.InvisibleButton("##wdpill"u8, new float2(w, h));
        var bad = r.Refused != null || !r.Ok;
        var dl = ImGui.GetWindowDrawList();
        var col = bad ? Sd8(ThBad) : Sd8(ThGood);
        dl.AddRectFilled(at, at + new float2(w, h), new ImColor8(20, 26, 30, 255), h * 0.5f);
        dl.AddRect(at, at + new float2(w, h), col, h * 0.5f, ImDrawFlags.None, 1.2f * _scale);
        dl.AddCircleFilled(at + new float2(12 * _scale, h * 0.5f), 3.5f * _scale, col, 10);
        DlText(dl, at + new float2(22 * _scale, (h - ImGui.GetFontSize()) * 0.5f), col, _wdPill);
        if (ImGui.IsItemHovered() && _wdPillTip.Length > 0)
            WdTip(_wdPillTip);
    }

    /// <summary>The way out of a refusal, said in the banner with it.</summary>
    private string WdWayOut(string why)
    {
        if (_wd.Mount == WeaponMount.Turret && _wd.FitPin != 0 && (why.Contains("socket", StringComparison.Ordinal) || why.Contains("outgrows", StringComparison.Ordinal)))
            return _wd.TurretGuns > 1 ? "Set Fit to socket to Smallest it fits (Mount), or fewer guns." : "Set Fit to socket to Smallest it fits (Mount), or a smaller bore (Gun).";
        if (why.Contains("calibres", StringComparison.Ordinal) || why.Contains("barrel", StringComparison.Ordinal))
            return "Shorten the barrel or take a smaller bore (Gun).";
        if (why.Contains("swing", StringComparison.OrdinalIgnoreCase) || why.Contains("in the way", StringComparison.Ordinal))
            return "Narrow the elevation, or pick another pivot or gunhouse (Armour).";
        return "Undo (Ctrl+Z) takes the last change back.";
    }

    // ---- The steps ---------------------------------------------------------------------------------------------------------------

    /// <summary>What each step's tab says, the pill and the folded checks' lines: made again only when the design is checked again.</summary>
    private void WdSummaries(WeaponDesignCheck.Result r)
    {
        if (ReferenceEquals(_wdSummaryFor, r))
            return;
        _wdSummaryFor = r;
        var d = _wd;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        _wdSummary[0] = d.Mount switch
        {
            WeaponMount.Turret => $"Turret, {d.TurretGuns} gun{(d.TurretGuns == 1 ? "" : "s")}",
            WeaponMount.Launcher => $"Launcher, {d.Launcher}",
            WeaponMount.Spinal => "Spinal",
            WeaponMount.Hardpoint => $"Hardpoint, {d.GunCount} gun{(d.GunCount == 1 ? "" : "s")}",
            _ => WdMounts[(int)d.Mount].Label,
        };
        if (d.Mount == WeaponMount.Launcher)
            _wdSummary[1] = WdMissileName(d.Missile);
        else if (d.Kit is { } k)
            _wdSummary[1] = string.Create(inv, $"{WeaponDesign.PatternReceiver(k.Pattern)?.Name ?? k.Pattern}, {WeaponDesign.BarrelBoreWords(WeaponDesign.BarrelBoreMm(k.Pattern, d.KitBoreMm))}{(r.Guns.Count > 0 ? $", {r.Guns[0].Rpm:0} rpm" : "")}");
        else
            _wdSummary[1] = d.Gun;
        _wdSummary[2] = d.Mount switch
        {
            WeaponMount.Turret => $"Trunk {d.Segments}{(d.Loader ? ", autoloader" : "")}{(d.Ready ? ", ready magazine" : "")}",
            WeaponMount.Hardpoint or WeaponMount.Casemate => d.Box ? "Ammo Box" : "fed by the ship",
            WeaponMount.Launcher => d.Launcher == "Pylon" ? "reloaded by hand" : d.Hoist ? $"Reload Hoist, {2 * d.Magazine} in racks" : "no reloads",
            _ => "fed by the ship",
        };
        _wdSummary[3] = d.Mount == WeaponMount.Turret ? $"{WeaponDesign.HouseWords[(int)d.House]}, {WeaponDesign.PivotWords[(int)d.Pivot].ToLowerInvariant()}" : d.Mount == WeaponMount.Casemate ? "its own collar" : d.Mount == WeaponMount.Hardpoint ? "open bed" : "none";
        Array.Clear(_wdStepBad);
        if (r.Refused != null)
            _wdStepBad[WdStepOf(r.Refused)] = true;
        var fails = 0;
        foreach (var (ok, text) in r.Checks)
            if (!ok)
            {
                fails++;
                _wdStepBad[WdStepOf(text)] = true;
            }
        _wdChecksLine = r.Refused != null ? "" : fails == 0 ? $"{r.Checks.Count} checks pass" : $"{fails} of {r.Checks.Count} checks fail";
        _wdNotesLine = r.Warnings.Count == 0 ? "" : r.Warnings.Count == 1 ? $"1 note: {r.Warnings[0]}" : $"{r.Warnings.Count} notes";
        _wdPartsLine = r.Refused != null ? "" : string.Create(inv, $"{r.Parts} parts, {r.Mass / 1000:0.0} t{(r.Depth > 0 ? $", {r.Depth:0.00} m deep" : "")}");
        _wdPill = r.Refused != null ? "Can't be built" : $"Fits a {d.SocketName}";
        _wdPillTip = d.Mount == WeaponMount.Turret ? d.FitWords() : $"A {d.SocketName} in {d.Style} style{(r.Depth > 0 ? string.Create(inv, $", {r.Depth:0.00} m deep") : "")}.";
        // (the mount cards: which can't take this gun, and why)
        for (var m = 0; m < _wdMountWhy.Length; m++)
            _wdMountWhy[m] = (WeaponMount)m == d.Mount ? null : WdSwitchLoss((WeaponMount)m);
    }

    /// <summary>Which step a refusal or a failed check is about (by what it names).</summary>
    private static int WdStepOf(string text)
    {
        if (text.Contains("gunhouse", StringComparison.OrdinalIgnoreCase) || text.Contains("pivot", StringComparison.OrdinalIgnoreCase))
            return 3;
        if (text.Contains("Autoloader", StringComparison.OrdinalIgnoreCase) || text.Contains("ready magazine", StringComparison.OrdinalIgnoreCase)
            || text.Contains("trunk", StringComparison.OrdinalIgnoreCase) || text.Contains("hoist", StringComparison.OrdinalIgnoreCase))
            return 2;
        if (text.Contains("socket", StringComparison.OrdinalIgnoreCase) || text.Contains("ring", StringComparison.OrdinalIgnoreCase) || text.Contains("plug", StringComparison.OrdinalIgnoreCase))
            return 0;
        return 1;
    }

    private void WdTabs(ImDrawListPtr dl, float2 at, float w, float h)
    {
        dl.AddRectFilled(at, at + new float2(w, h), Sd8(ThSurface));
        dl.AddLine(new float2(at.X, at.Y + h - 1), new float2(at.X + w, at.Y + h - 1), Sd8(ThLine), 1);
        var tabW = MathF.Min(240 * _scale, w / 4);
        var mouse = ImGui.GetMousePos();
        for (var i = 0; i < 4; i++)
        {
            var t0 = new float2(at.X + 10 * _scale + i * tabW, at.Y);
            var t1 = new float2(t0.X + tabW - 10 * _scale, at.Y + h);
            ImGui.SetCursorScreenPos(t0);
            ImGui.PushID(900 + i);
            if (ImGui.InvisibleButton("##wdtab"u8, t1 - t0))
            {
                _wdStep = i;
                WdDragCancel();
            }
            ImGui.PopID();
            var on = _wdStep == i;
            var hot = mouse.X >= t0.X && mouse.X < t1.X && mouse.Y >= t0.Y && mouse.Y < t1.Y;
            var bad = _wdStepBad[i];
            var col = bad ? Sd8(ThBad) : on ? Sd8(ThAmber) : hot ? Sd8(ThText) : Sd8(ThDim);
            var c = new float2(t0.X + 14 * _scale, t0.Y + h * 0.5f);
            if (on)
                dl.AddCircleFilled(c, 10 * _scale, col, 20);
            else
                dl.AddCircle(c, 10 * _scale, col, 20, 1.2f * _scale);
            DlText(dl, c - new float2(3.5f * _scale, 7.5f * _scale), on ? new ImColor8(20, 22, 26, 255) : col, WdDigits[i]);
            dl.AddText(FontHead, 18 * _scale, new float2(t0.X + 32 * _scale, t0.Y + 7 * _scale), col, i == 1 && _wd.Mount == WeaponMount.Launcher ? "MISSILES" : WdStepNames[i]);
            dl.PushClipRect(t0, t1, true);
            DlText(dl, new float2(t0.X + 32 * _scale, t0.Y + 30 * _scale), bad ? Sd8(ThBad) : Dim8, _wdSummary[i]);
            dl.PopClipRect();
            if (on)
                dl.AddRectFilled(new float2(t0.X, t1.Y - 3 * _scale), new float2(t1.X, t1.Y), Sd8(ThAmber));
            if (hot && !_wdDragging)
                WdTip(WdStepTips[i]);
        }
    }

    private static readonly string[] WdDigits = ["1", "2", "3", "4"];

    private static readonly string[] WdStepTips =
    [
        "Mount: what the weapon stands on (a turret, a hardpoint, a casemate, a spinal mount or a launcher) and how many guns.",
        "Gun: its pieces, dragged onto the gun, and its bore, barrel and charge. A launcher's missiles.",
        "Works: what feeds it under the plate: the trunk, the Autoloader and the ready magazine.",
        "Armour: the gunhouse's style and plate, and the pivot that lifts the guns.",
    ];

    // ---- The left panel: what the step chooses from --------------------------------------------------------------------------------

    private bool WdLeft()
    {
        switch (_wdStep)
        {
            case 0:
                return WdLeftMount();
            case 1:
                if (_wd.Mount == WeaponMount.Launcher)
                    return WdLeftMissiles();
                if (WeaponDesign.KitMount(_wd.Mount))
                {
                    WdPieces();
                    return false;
                }
                return WdLeftWholeGuns();
            case 2:
                return WdLeftWorks();
            default:
                return WdLeftArmour();
        }
    }

    private static readonly string[] WdPivotHeads = [.. WeaponDesign.PivotWords.Select(w => w.ToUpperInvariant())];
    private static readonly string[] WdHouseHeads = [.. WeaponDesign.HouseWords.Select(w => (w + " gunhouse").ToUpperInvariant())];

    private void WdHeadS(string text)
    {
        ImGui.PushFont(FontHead, 16 * _scale);
        ImGuiSafe.TextColored(ThAmber, text);
        ImGui.PopFont();
    }

    /// <summary>
    /// A small side-on drawing on a style or pivot card (brief 4's mockup): 0-5 the gunhouse styles (by <see cref="HouseStyle"/>), 10-13
    /// the pivot kinds (by <see cref="PivotKind"/>). <paramref name="c"/> is its middle, <paramref name="s"/> its half width.
    /// </summary>
    private void WdGlyph(ImDrawListPtr dl, int g, float2 c, float s, ImColor8 col)
    {
        var amber = Sd8(ThAmber);
        float2 P(float x, float y) => c + new float2(x * s, y * s);
        void Box(float x0, float y0, float x1, float y1) => dl.AddRectFilled(P(x0, y0), P(x1, y1), col);
        if (g < 10)
        {
            Box(-1f, 0.5f, 1f, 0.62f); // (the ring's deck)
            switch ((HouseStyle)g)
            {
                case HouseStyle.Slab:
                    Box(-0.45f, -0.25f, 0.55f, 0.5f);
                    Box(-1f, -0.05f, -0.45f, 0.08f);
                    break;
                case HouseStyle.Wedge:
                    dl.AddQuadFilled(P(-0.6f, 0.5f), P(-0.15f, -0.25f), P(0.6f, -0.25f), P(0.6f, 0.5f), col);
                    Box(-1f, -0.02f, -0.5f, 0.1f);
                    break;
                case HouseStyle.Faceted:
                    Box(-0.45f, -0.05f, 0.55f, 0.5f);
                    dl.AddQuadFilled(P(-0.45f, -0.04f), P(-0.25f, -0.25f), P(0.35f, -0.25f), P(0.55f, -0.04f), col);
                    Box(-1f, 0.02f, -0.45f, 0.14f);
                    break;
                case HouseStyle.Shield:
                    Box(-0.3f, -0.3f, -0.18f, 0.5f);
                    Box(-1f, 0.05f, 0.4f, 0.17f);
                    Box(-0.1f, 0.17f, 0.15f, 0.5f);
                    break;
                case HouseStyle.Low:
                    dl.AddQuadFilled(P(-0.75f, 0.5f), P(-0.45f, 0.22f), P(0.65f, 0.22f), P(0.85f, 0.5f), col);
                    Box(-0.25f, -0.05f, 0.45f, 0.18f);
                    Box(-1f, 0.0f, -0.25f, 0.1f);
                    break;
                default:
                    Box(-0.1f, 0.15f, 0.15f, 0.5f);
                    Box(-1f, 0.03f, 0.45f, 0.15f);
                    break;
            }
            return;
        }
        switch ((PivotKind)(g - 10))
        {
            case PivotKind.Cradle:
                Box(-0.6f, -0.2f, 0.6f, -0.05f);
                Box(-0.5f, -0.05f, -0.35f, 0.5f);
                Box(0.35f, -0.05f, 0.5f, 0.5f);
                dl.AddCircleFilled(P(0, -0.12f), 0.13f * s, amber, 12);
                break;
            case PivotKind.Fork:
                Box(-0.45f, -0.45f, -0.3f, 0.5f);
                Box(0.3f, -0.45f, 0.45f, 0.5f);
                Box(-0.55f, -0.55f, 0.55f, -0.42f);
                dl.AddCircleFilled(P(0, -0.48f), 0.12f * s, amber, 12);
                break;
            case PivotKind.Ball:
                Box(-0.9f, -0.06f, 0.1f, 0.06f);
                dl.AddCircleFilled(P(0.25f, 0), 0.32f * s, col, 20);
                Box(0.6f, -0.45f, 0.7f, 0.5f);
                break;
            default:
                dl.AddQuadFilled(P(-0.9f, 0.05f), P(0.6f, -0.4f), P(0.64f, -0.28f), P(-0.86f, 0.17f), col);
                Box(-0.15f, -0.05f, 0.05f, 0.5f);
                break;
        }
    }

    /// <summary>
    /// A picture card in a two-column grid: a tile picture (a part or a blueprint slot, -1: none), its name and a line under it. Green
    /// edge and name when picked; dimmed with <paramref name="dimWhy"/> on hover when it can't be taken as things are (still clickable).
    /// </summary>
    private bool WdCard(int id, int tile, string name, string sub, bool on, string? dimWhy, ref int col, string? tip = null, float tall = 0, int glyph = -1)
    {
        var avail = ImGui.GetContentRegionAvail().X;
        var gap = 8 * _scale;
        var w = (avail - gap) / 2;
        var h = tall > 0 ? tall : tile >= 0 || glyph >= 0 ? 96 * _scale : 58 * _scale;
        if (col == 1)
            ImGui.SameLine(0, gap);
        ImGui.PushID(id);
        var p0 = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##wdcard"u8, new float2(w, h));
        ImGui.PopID();
        var hot = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var p1 = p0 + new float2(w, h);
        var dim = dimWhy != null;
        dl.AddRectFilled(p0, p1, hot ? new ImColor8(48, 58, 70, 255) : new ImColor8(36, 44, 54, 255), 4 * _scale);
        if (on)
            dl.AddRect(p0, p1, Green8, 4 * _scale, ImDrawFlags.None, 1.6f * _scale);
        var textY = p0.Y + 8 * _scale;
        if (tile >= 0)
        {
            var side = 46 * _scale;
            var c = new float2((p0.X + p1.X) * 0.5f, p0.Y + 6 * _scale + side * 0.5f);
            if (SandboxTiles.TryGet(tile, out var tex, out var uv0, out var uv1))
                dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, c - new float2(side * 0.5f, side * 0.5f), c + new float2(side * 0.5f, side * 0.5f),
                    new float2(uv0.X, uv0.Y), new float2(uv1.X, uv1.Y), dim ? new ImColor8(120, 120, 128, 150) : new ImColor8(255, 255, 255, 255));
            else
                SandboxTiles.Prefer(tile);
            textY = p0.Y + 12 * _scale + side;
        }
        else if (glyph >= 0)
        {
            WdGlyph(dl, glyph, new float2((p0.X + p1.X) * 0.5f, p0.Y + 32 * _scale), 30 * _scale, dim ? new ImColor8(110, 114, 122, 255) : new ImColor8(178, 186, 198, 255));
            textY = p0.Y + 58 * _scale;
        }
        dl.PushClipRect(p0, p1, true);
        DlText(dl, new float2(p0.X + 8 * _scale, textY), dim ? new ImColor8(120, 122, 130, 255) : on ? Green8 : White8, name);
        DlText(dl, new float2(p0.X + 8 * _scale, textY + 17 * _scale), dim ? new ImColor8(105, 106, 114, 255) : Dim8, WdCut(dim ? dimWhy! : sub, w - 14 * _scale));
        dl.PopClipRect();
        if (hot && !_wdDragging)
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            WdTip(dim ? $"{name}: {dimWhy}." : tip ?? $"{name}: {sub}.");
        }
        col = 1 - col;
        return clicked;
    }

    private static int WdPartTile(string name) => ConstructParts.Find(name) is { } d ? SandboxTiles.SlotOf(SandboxTiles.Kind.Part, d.Id) : -1;

    private static int WdBlueprintTile(string name)
    {
        var all = ConstructBuild.Blueprints;
        for (var i = 0; i < all.Count; i++)
            if (all[i].Name == name)
                return SandboxTiles.SlotOf(SandboxTiles.Kind.Blueprint, i);
        return -1;
    }

    private int[]? _wdMountTiles;
    private string?[]? _wdTrunkSub;
    private int _wdTrunkSegs;

    private bool WdLeftMount()
    {
        var changed = false;
        SandboxTiles.WantFew();
        WdHeadS("MOUNT");
        _wdMountTiles ??= [WdBlueprintTile("Module Turret S"), WdBlueprintTile("Module Gun 1x1"), WdPartTile("Casemate Cradle S"), WdBlueprintTile("Module Spinal S"), WdBlueprintTile("Module Missile Box 2x3")];
        var col = 0;
        for (var m = 0; m < WdMounts.Length; m++)
        {
            var on = _wd.Mount == (WeaponMount)m;
            if (WdCard(300 + m, _wdMountTiles[m], WdMounts[m].Label, WdMountSubs[m], on, null, ref col, WdMounts[m].Tip + (_wdMountWhy[m] is { } loss ? $" Switching leaves {loss} behind." : "")) && !on)
                changed |= WdSwitchMount((WeaponMount)m);
            if (_wdMountWhy[m] != null && ImGui.IsItemHovered())
                ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), Sd8(ThWarn), 4 * _scale);
        }
        if (col == 1)
            ImGui.NewLine();
        ImGui.Spacing();
        switch (_wd.Mount)
        {
            case WeaponMount.Turret:
                WdHeadS("GUNS");
                var bw = (ImGui.GetContentRegionAvail().X - 3 * ImGui.GetStyle().ItemSpacing.X) / WeaponDesign.GunsMost;
                for (var n = 1; n <= WeaponDesign.GunsMost; n++)
                {
                    if (n > 1)
                        ImGui.SameLine();
                    var on = _wd.TurretGuns == n;
                    ImGui.PushID(400 + n);
                    if (on ? PrimaryButton(WdDigits[n - 1], new float2(bw, 0)) : ImGui.Button(WdDigits[n - 1], new float2(bw, 0)))
                        if (!on)
                        {
                            _wd.TurretGuns = n;
                            _wd.Serves = 0; // (the loader serves every gun again)
                            changed = true;
                        }
                    ImGui.PopID();
                }
                ImGui.TextColored(ThDim, "Guns side by side on one pivot. The gunhouse, floor, pivot and ring are made to fit whatever you build: there is no size to pick."u8);
                break;
            case WeaponMount.Hardpoint or WeaponMount.Casemate or WeaponMount.Spinal when _wd.Fitted:
                changed |= WdFixedMountRows(); // (made to its gun: UiWeaponDesignerFixed.cs)
                break;
            case WeaponMount.Hardpoint:
                // (no size to pick, Sean's rule: one gun or two, and the plug follows: 1x3 for one, 2x3 for a pair)
                WdHeadS("GUNS");
                var hw = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2;
                for (var n = 1; n <= 2; n++)
                {
                    if (n > 1)
                        ImGui.SameLine();
                    var on = (_wd.Size == 'M' ? 2 : 1) == n;
                    ImGui.PushID(410 + n);
                    if ((on ? PrimaryButton(WdDigits[n - 1], new float2(hw, 0)) : ImGui.Button(WdDigits[n - 1], new float2(hw, 0))) && !on)
                    {
                        _wd.Size = n == 2 ? 'M' : 'S';
                        changed = true;
                    }
                    ImGui.PopID();
                }
                ImGui.TextColored(ThDim, "Guns side by side, fixed forward. The plug follows: a 1x3 for one gun, a 2x3 for a pair."u8);
                break;
            case WeaponMount.Casemate:
                ImGui.TextColored(ThDim, "The cradle follows the gun: a 2x2 plug and a well 1 m deep for an Autocannon, a 3x3 for a Cannon."u8);
                break;
            case WeaponMount.Launcher:
                WdHeadS("LAUNCHER");
                var c3 = 0;
                for (var k = 0; k < WeaponDesign.Launchers.Length; k++)
                {
                    var l = WeaponDesign.Launchers[k];
                    var (name, sub) = l switch
                    {
                        "Box" => ("Box 2x3", "six missiles behind doors"),
                        "Cells" => ("Cells 3x3", "four cells nose up, flush"),
                        _ => ("Pylon 1x3", "an open rack, one to three"),
                    };
                    if (WdCard(420 + k, -1, name, sub, _wd.Launcher == l, null, ref c3) && _wd.Launcher != l)
                    {
                        _wd.Launcher = l;
                        changed = true;
                    }
                }
                if (c3 == 1)
                    ImGui.NewLine();
                break;
        }
        return changed;
    }

    private static readonly string[] WdMountSubs =
    [
        "turns and elevates on a round socket",
        "fixed forward, its plug made to it",
        "a ball in the hull side, 15 deg",
        "along the ship's axis, at the bow",
        "missiles: box, cells or a rack",
    ];

    /// <summary>What switching to <paramref name="m"/> would leave behind of this design's gun (null: it goes across whole).</summary>
    private string? WdSwitchLoss(WeaponMount m)
    {
        if (m == WeaponMount.Launcher)
            return _wd.Mount == WeaponMount.Launcher ? null : "the gun (a launcher fires missiles)";
        if (_wd.Mount == WeaponMount.Launcher)
            return null;
        var d = WdCarried(m);
        if (_wd.Kit != null && d.Kit != null && d.Kit.ToJson().ToJsonString() != _wd.Kit.ToJson().ToJsonString())
            return "the gun built from pieces (it doesn't fit there as built)";
        if (_wd.Kit != null && d.Kit == null)
            return "the gun built from pieces (it takes a whole gun)";
        if (_wd.Kit == null && d.Gun != _wd.Gun)
            return $"the {_wd.Gun} (it takes a {d.Gun})";
        return null;
    }

    /// <summary>A new design on mount <paramref name="m"/> with as much of this one's gun as it takes.</summary>
    private WeaponDesign WdCarried(WeaponMount m)
    {
        var d = WeaponDesign.New(m, _wd.Name);
        if (m == WeaponMount.Launcher || _wd.Mount == WeaponMount.Launcher)
            return d;
        if (_wd.Kit != null && WeaponDesign.KitMount(m))
        {
            d.Kit = _wd.Kit.Copy();
            d.KitClampBarrel();
            if (d.Refusal() != null)
                d.Kit = WeaponDesign.New(m, _wd.Name).Kit; // (the pieces don't go on this mount as set: its own gun)
        }
        else if (_wd.Kit == null)
        {
            var keep = d.Gun;
            d.Kit = null;
            d.Gun = _wd.Gun;
            if (d.Refusal() != null)
            {
                d = WeaponDesign.New(m, _wd.Name);
                d.Gun = keep;
            }
        }
        if (_wd.Box)
            d.Box = true;
        if (d.Kit != null && m != WeaponMount.Launcher)
        {
            // (the guns go across as far as the mount carries them: brief G1)
            (d.TurretGuns, d.SpacingCm) = (Math.Clamp(_wd.GunCount, 1, m == WeaponMount.Turret ? WeaponDesign.GunsMost : WdFixedMost(m)), _wd.SpacingCm);
            if (d.Refusal() != null)
                (d.TurretGuns, d.SpacingCm) = (1, 0);
        }
        if (m == WeaponMount.Casemate)
            WdCasemateFit(d);
        // (kept only when it passes there too: a spinal mount's Autocannon builds but its muzzle stays inside the hull)
        if (WeaponDesignCheck.Run(d) is not { Ok: true })
        {
            var own = WeaponDesign.New(m, _wd.Name);
            own.Box = d.Box;
            return own;
        }
        return d;
    }

    /// <summary>A casemate's cradle follows its gun (no size to pick): S when the gun fits it, else M.</summary>
    private static void WdCasemateFit(WeaponDesign d)
    {
        d.Size = 'S';
        if (d.Refusal() == null)
            return;
        d.Size = 'M';
        if (d.Refusal() != null)
            d.Size = 'S';
    }

    private bool WdSwitchMount(WeaponMount m)
    {
        var loss = WdSwitchLoss(m);
        var d = WdCarried(m);
        _wd = d;
        _wdKitKept = null;
        _wdSaid = loss != null ? $"Now a {WeaponDesign.MountNames[(int)m]}: it left {loss} behind (Undo brings it back)." : $"Now a {WeaponDesign.MountNames[(int)m]}, the gun kept.";
        return true;
    }

    private bool WdLeftWholeGuns()
    {
        var changed = false;
        WdHeadS("GUN");
        ImGui.TextColored(ThDim, "A casemate and a spinal mount take a whole gun: their breech holds the gun by its back."u8);
        SandboxTiles.WantFew();
        var col = 0;
        for (var k = 0; k < WeaponDesign.Guns.Length; k++)
        {
            var g = WeaponDesign.Guns[k];
            var t = _wd.Copy();
            t.Gun = g;
            var why = g == _wd.Gun ? null : t.Refusal();
            if (_wd.Mount == WeaponMount.Casemate && why != null)
            {
                WdCasemateFit(t);
                why = t.Refusal();
            }
            if (WdCard(500 + k, WdPartTile(g), g, "a catalogue ship gun", _wd.Gun == g, why, ref col) && _wd.Gun != g && why == null)
            {
                _wd.Gun = g;
                if (_wd.Mount == WeaponMount.Casemate)
                    WdCasemateFit(_wd);
                changed = true;
            }
        }
        return changed;
    }

    private string WdMissileName(string key)
    {
        WdMissileList();
        return _wdMissiles!.Find(m => m.Key == key).Name ?? "a missile this PC doesn't keep";
    }

    private void WdMissileList()
    {
        if (_wdMissiles != null)
            return;
        OrdnanceStore.EnsureLoaded();
        _wdMissiles = [("M25 radar-guided (shipped)", WeaponDesign.ShippedMissile)];
        foreach (var (name, key) in OrdnanceStore.Designs)
            if (OrdnanceDesign.Parse(key, out _) is { Kind: OrdKind.Missile, DiameterCm: <= WeaponDesign.MissileMostCm } && key != WeaponDesign.ShippedMissile)
                _wdMissiles.Add((name, key));
    }

    private bool WdLeftMissiles()
    {
        var changed = false;
        WdHeadS("MISSILES");
        ImGui.TextColored(ThDim, "Missiles designed at an Ordnance Bench, 25 cm across or less, are listed beside the shipped one."u8);
        WdMissileList();
        var col = 0;
        for (var i = 0; i < _wdMissiles!.Count; i++)
        {
            var (name, key) = _wdMissiles[i];
            if (WdCard(600 + i, -1, name, i == 0 ? "the shipped batteries' missile" : "from your Ordnance Bench", key == _wd.Missile, null, ref col) && key != _wd.Missile)
            {
                _wd.Missile = key;
                changed = true;
            }
        }
        return changed;
    }

    private bool WdLeftWorks()
    {
        var changed = false;
        WdHeadS("WORKS");
        var col = 0;
        switch (_wd.Mount)
        {
            case WeaponMount.Turret:
                SandboxTiles.WantFew();
                _wdTrunkSub ??= new string[4];
                var tk = Math.Clamp(_wd.Trunk, 0, 2);
                var trunkSub = _wdTrunkSub[tk] is { } ts0 && _wdTrunkSegs == _wd.Segments ? ts0 : _wdTrunkSub[tk] = $"{_wd.Segments} segment{(_wd.Segments == 1 ? "" : "s")}, size {"SML"[tk]} for its guns";
                _wdTrunkSegs = _wd.Segments;
                WdCard(699, WdPartTile(tk switch { 0 => "Turret Trunk S", 1 => "Turret Trunk M", _ => "Turret Trunk L" }), "Trunk", trunkSub, true, null, ref col,
                    "The Turret Trunk down the ring's bore: it turns with the guns, and the works bolt to its last segment. Its size follows the guns; set its segments on the right.");
                if (WdCard(700, WdPartTile("Autoloader S"), "Autoloader", _wd.Loader ? "on: reloads as it turns" : "off", _wd.Loader, null, ref col,
                        "Reloads the guns from the ring's feed while the turret turns. Click to put it on or take it off."))
                {
                    _wd.Loader = !_wd.Loader;
                    changed = true;
                }
                var trunkM = _wd.Trunk >= 1;
                if (WdCard(701, WdPartTile("Ammo Container"), "Ready magazine", _wd.Ready ? "on: a burst past its load" : "off", _wd.Ready,
                        trunkM ? null : "needs a trunk M: two guns or a bigger gun", ref col,
                        "An Ammo Container on the trunk: the guns' burst, refilled from the ship's feed. Click to put it on or take it off.") && trunkM)
                {
                    _wd.Ready = !_wd.Ready;
                    changed = true;
                }
                if (!trunkM)
                    _wd.Ready = false;
                ImGui.TextColored(ThDim, "The trunk hangs down the ring's bore; the works bolt to its last segment and turn with the guns. Tune them on the right."u8);
                break;
            case WeaponMount.Hardpoint:
            case WeaponMount.Casemate:
                SandboxTiles.WantFew();
                if (WdCard(702, WdPartTile("Ammo Box"), "Ammo Box", _wd.Box ? "on: a reserve on the gun" : "off: fed by the ship", _wd.Box, null, ref col,
                        "A reserve the gun fires when the ship's feed is cut or runs dry."))
                {
                    _wd.Box = !_wd.Box;
                    changed = true;
                }
                break;
            case WeaponMount.Launcher when _wd.Launcher != "Pylon":
                if (WdCard(703, WdPartTile("Reload Hoist S"), "Reload Hoist", _wd.Hoist ? "on: reloads after a salvo" : "off: one salvo", _wd.Hoist, null, ref col,
                        "A Reload Hoist under the plate with two magazine racks: it loads the launcher again after a salvo. Without it the socket can be shallow."))
                {
                    _wd.Hoist = !_wd.Hoist;
                    changed = true;
                }
                break;
            case WeaponMount.Launcher:
                ImGui.TextColored(ThDim, "An open rack is reloaded by hand: no works under it."u8);
                break;
            default:
                ImGui.TextColored(ThDim, "A spinal gun is fed from the ship through its plug: nothing to add."u8);
                break;
        }
        return changed;
    }

    private bool WdLeftArmour()
    {
        var changed = false;
        if (_wd.Mount != WeaponMount.Turret)
        {
            WdHeadS("ARMOUR");
            ImGui.TextColored(ThDim, "Only a turret has a gunhouse and a pivot to choose: the other mounts wear their own collar or cradle."u8);
            return false;
        }
        WdHeadS("GUNHOUSE");
        var col = 0;
        for (var i = 0; i < WeaponDesign.HouseWords.Length; i++)
            if (WdCard(800 + i, -1, WeaponDesign.HouseWords[i], WdHouseSubs[i], (int)_wd.House == i, null, ref col, WdHouseTips[i], glyph: i) && (int)_wd.House != i)
            {
                _wd.House = (HouseStyle)i;
                changed = true;
            }
        if (col == 1)
            ImGui.NewLine();
        ImGui.Spacing();
        WdHeadS("PIVOT");
        col = 0;
        for (var i = 0; i < WeaponDesign.PivotWords.Length; i++)
        {
            var sub = (PivotKind)i == PivotKind.Ball && _wd.House == HouseStyle.Low ? "exposed plate over a low mount" : WdPivotSubs[i];
            if (WdCard(810 + i, -1, WeaponDesign.PivotWords[i], sub, (int)_wd.Pivot == i, null, ref col, WdPivotTips[i], glyph: 10 + i) && (int)_wd.Pivot != i)
            {
                _wd.Pivot = (PivotKind)i;
                var b = WeaponDesign.PivotBand(_wd.Pivot);
                (_wd.ElevMin, _wd.ElevMax) = (b.Min, b.Max);
                changed = true;
            }
        }
        return changed;
    }

    private static readonly string[] WdHouseSubs = ["upright walls, flat roof", "a long sloped glacis", "cut edges, cheeks in", "front plate only", "a sloped skirt, guns open", "bare, lightest"];
    private static readonly string[] WdPivotSubs = ["-10 to 70 deg", "to 90 deg, anti-air", "-10 to 20 deg, short", "held at one angle"];

    // ---- The inspector: the step's settings as rows ---------------------------------------------------------------------------------

    private float WdLabelW => 112 * _scale;
    private float WdBoxW => 86 * _scale;

    /// <summary>One row: its label, a slider and a box to type the value in (Enter sets it), the value never under the slider's knob.</summary>
    private bool WdRow(int id, string label, ref float v, float lo, float hi, string boxFmt, string? tip = null, float step = 1)
    {
        var changed = false;
        ImGui.PushID(id);
        ImGui.AlignTextToFramePadding();
        ImGuiSafe.TextColored(ThDim, label);
        ImGui.SameLine(WdLabelW);
        ImGui.SetNextItemWidth(MathF.Max(40 * _scale, ImGui.GetContentRegionAvail().X - WdBoxW - ImGui.GetStyle().ItemSpacing.X));
        var s = v;
        var sliding = ImGui.SliderFloat("##s"u8, ref s, lo, hi, ""u8, ImGuiSliderFlags.NoInput);
        WdSliderFill(hi > lo ? (s - lo) / (hi - lo) : 1);
        if (sliding)
        {
            s = Math.Clamp(MathF.Round(s / step) * step, lo, hi);
            if (MathF.Abs(s - v) > 1e-4f)
            {
                v = s;
                changed = true;
            }
        }
        if (tip is { } t1 && ImGui.IsItemHovered())
            WdTip(t1);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(WdBoxW);
        var typed = v;
        if (ImGui.InputFloat("##t"u8, ref typed, 0, 0, boxFmt, ImGuiInputTextFlags.EnterReturnsTrue))
        {
            typed = Math.Clamp(MathF.Round(typed / step) * step, lo, hi);
            if (MathF.Abs(typed - v) > 1e-4f)
            {
                v = typed;
                changed = true;
            }
        }
        if (tip is { } t2 && ImGui.IsItemHovered())
            WdTip(t2);
        ImGui.PopID();
        return changed;
    }

    /// <summary>The slider just drawn filled in amber up to its knob (<paramref name="frac"/> of the way), so its value reads at a glance.</summary>
    private void WdSliderFill(float frac)
    {
        var mn = ImGui.GetItemRectMin();
        var mx = ImGui.GetItemRectMax();
        var st = ImGui.GetStyle();
        var grab = MathF.Max(st.GrabMinSize, 4 * _scale);
        var pad = 2 * _scale;
        var x = mn.X + pad + Math.Clamp(frac, 0, 1) * (mx.X - mn.X - 2 * pad - grab);
        var dl = ImGui.GetWindowDrawList();
        if (x > mn.X + pad)
            dl.AddRectFilled(new float2(mn.X + pad, mn.Y + pad), new float2(x, mx.Y - pad), Sd8(ThAmber with { W = 0.45f }), st.GrabRounding);
        // The knob over it, lighter than the fill (the review's look check: a slider at its top value read as one solid button).
        var k0 = new float2(x, mn.Y + pad);
        var k1 = new float2(x + grab, mx.Y - pad);
        dl.AddRectFilled(k0, k1, new ImColor8(246, 236, 214, 255), st.GrabRounding);
        dl.AddRect(k0, k1, new ImColor8(20, 22, 28, 200), st.GrabRounding, ImDrawFlags.None, 1.2f * _scale);
    }

    private bool WdRowInt(int id, string label, ref int v, int lo, int hi, string boxFmt, string? tip = null)
    {
        float f = v;
        if (!WdRow(id, label, ref f, lo, hi, boxFmt, tip))
            return false;
        v = (int)MathF.Round(f);
        return true;
    }

    private bool WdRowCheck(int id, string label, ref bool v, string? tip = null)
    {
        ImGui.PushID(id);
        ImGui.AlignTextToFramePadding();
        ImGuiSafe.TextColored(ThDim, label);
        ImGui.SameLine(WdLabelW);
        var changed = ImGui.Checkbox("##c"u8, ref v);
        if (tip is { } t && ImGui.IsItemHovered())
            WdTip(t);
        ImGui.PopID();
        return changed;
    }

    private void WdRowLabel(string label)
    {
        ImGui.AlignTextToFramePadding();
        ImGuiSafe.TextColored(ThDim, label);
        ImGui.SameLine(WdLabelW);
        ImGui.SetNextItemWidth(-1);
    }

    private bool WdInspector()
    {
        var changed = false;
        switch (_wdStep)
        {
            case 0:
                changed = WdInspectMount();
                break;
            case 1:
                if (_wd.Mount == WeaponMount.Launcher)
                    changed = WdInspectLauncher();
                else if (_wd.Kit is { } k)
                    changed = WdInspectKit(k);
                else
                {
                    WdHeadS("GUN");
                    ImGuiSafe.TextColored(ThText, _wd.Gun);
                    ImGui.TextColored(ThDim, "A catalogue ship gun: its numbers are its own. On a turret or a hardpoint, drop a receiver on it to build one from pieces."u8);
                }
                break;
            case 2:
                changed = WdInspectWorks();
                break;
            default:
                changed = WdInspectArmour();
                break;
        }
        ImGui.Spacing();
        ImGui.Separator();
        return changed;
    }

    private bool WdInspectMount()
    {
        var changed = false;
        WdHeadS(_wd.Mount switch
        {
            WeaponMount.Turret => "TURRET",
            WeaponMount.Hardpoint => "HARDPOINT",
            WeaponMount.Casemate => "CASEMATE",
            WeaponMount.Spinal => "SPINAL",
            _ => "LAUNCHER",
        });
        if (_wd.Fitted)
            return WdInspectFixed();
        if (_wd.Mount != WeaponMount.Turret)
        {
            if (_wd.Mount == WeaponMount.Launcher && _wd.Launcher == "Pylon")
            {
                var n = Math.Clamp(_wd.Count, 1, WeaponDesign.PylonMost);
                if (WdRowInt(30, "Stations", ref n, 1, WeaponDesign.PylonMost, "%.0f", "Missiles on the open rack, side by side.") && n != _wd.Count)
                {
                    _wd.Count = n;
                    changed = true;
                }
            }
            else
                ImGuiSafe.TextColoredWrapped(ThDim, WdMounts[(int)_wd.Mount].Tip);
            return changed;
        }
        WdRowLabel("Fit to socket");
        if (ImGui.BeginCombo("##wdpin"u8, _wd.FitPin == 0 ? "Smallest it fits" : WdPinWords[_wd.FitPin]))
        {
            for (var i = 0; i <= 4; i++)
                if (ImGui.Selectable(i == 0 ? "Smallest it fits" : WdPinWords[i], i == _wd.FitPin) && i != _wd.FitPin)
                {
                    _wd.FitPin = i;
                    _wd.RingCm = 0;
                    changed = true;
                }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            WdTip("Pin the round socket the turret must fit (a ship already cut for one): what outgrows it is named. Off, the smallest it fits is picked."u8);
        var (least, mostCm) = (_wd.RingLeast(), _wd.RingMost);
        if (mostCm > least)
        {
            var ring = Math.Clamp(_wd.RingAcross, least, mostCm);
            float rf = ring;
            if (WdRow(31, "Ring across", ref rf, least, mostCm, "%.0f cm", "The Turret Ring's diameter: the least that carries this gunhouse and turns it, up to four fifths of the socket. A wider ring holds more torque and turns slower; 1, 1.6 and 2.4 m are the catalogue rings, any other is pressed to order.", WeaponDesign.RingStepCm))
            {
                var cm = (int)MathF.Round(rf);
                _wd.RingCm = cm == least ? 0 : cm;
                _wd.Segments = Math.Min(_wd.Segments, Math.Max(1, _wd.MostSegmentsNow()));
                changed = true;
            }
        }
        if (_wd.TurretGuns > 1)
        {
            var gap = _wd.SpacingCm;
            if (WdRowInt(32, "Guns apart", ref gap, 0, WeaponDesign.SpacingMostCm, "%.0f cm", "A gap between the guns, filled by a spacer block: wider guns sweep wider, but feeds and splitters have room.") && gap != _wd.SpacingCm)
            {
                _wd.SpacingCm = gap;
                changed = true;
            }
        }
        return changed;
    }

    private static readonly string[] WdPinWords = ["", "1 m", "2 m", "3 m", "4 m"];

    private bool WdInspectLauncher()
    {
        var changed = false;
        WdHeadS("MISSILE");
        ImGuiSafe.TextColored(ThText, WdMissileName(_wd.Missile));
        if (_wd.Launcher != "Pylon" && _wd.Hoist)
        {
            var m = Math.Clamp(_wd.Magazine, 0, MissileModuleParts.MagazineMost);
            if (WdRowInt(40, "On each rack", ref m, 0, MissileModuleParts.MagazineMost, "%.0f", "Missiles on each of the hoist's two magazine racks.") && m != _wd.Magazine)
            {
                _wd.Magazine = m;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>The gun built from pieces: its receiver, then bore, barrel, charge and rounds as rows (the pieces go on from the left panel or by dragging).</summary>
    private bool WdInspectKit(GunKit k)
    {
        var changed = false;
        WdKitLines(k);
        // The picked piece: the receiver (its picture, name and what it shoots).
        var like = WeaponDesign.PatternReceiver(k.Pattern);
        var p0 = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        WdPieceIcon(dl, WdDef(like?.Name), p0, p0 + new float2(52 * _scale, 40 * _scale), false);
        ImGui.Dummy(new float2(52 * _scale, 40 * _scale));
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGuiSafe.TextColored(ThText, like?.Name ?? k.Pattern);
        ImGuiSafe.TextColored(ThDim, _wdActionNow);
        ImGui.EndGroup();
        ImGui.Spacing();
        // The bore (brief 2): the barrel's inside; the receiver pressed to carry it follows. A log slider over what this mount takes, the box in cm.
        var bores = _wdSeatBores;
        if (bores.Count > 0)
        {
            float lo = MathF.Log10(bores[0]), hi = MathF.Log10(Math.Max(bores[^1], bores[0] + 1));
            var at = Math.Clamp(MathF.Log10(Math.Max(1, _wd.KitBoreMm)), lo, hi);
            ImGui.PushID(50);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(ThDim, "Bore"u8);
            ImGui.SameLine(WdLabelW);
            ImGui.SetNextItemWidth(MathF.Max(40 * _scale, ImGui.GetContentRegionAvail().X - WdBoxW - ImGui.GetStyle().ItemSpacing.X));
            var sliding = ImGui.SliderFloat("##s"u8, ref at, lo, hi, ""u8, ImGuiSliderFlags.NoInput);
            WdSliderFill(hi > lo ? (at - lo) / (hi - lo) : 1);
            if (sliding)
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
                WdTip($"The gun's bore: its barrel's inside, {WeaponDesign.BarrelBoreWords(WeaponDesign.BarrelBoreMm(k.Pattern, bores[0]))} to {WeaponDesign.BarrelBoreWords(WeaponDesign.BarrelBoreMm(k.Pattern, bores[^1]))} on this mount; now {_wdBoreText}. The receiver is pressed to carry it ({WeaponDesign.PresetBore(k.Pattern)} cm is the catalogue {k.Pattern} receiver). Against that receiver: damage x s squared, fire rate / s, reach x the square root of s. Now s = {_wd.KitScale:0.###}.{(_wdBoreMore.Length > 0 ? " " + _wdBoreMore : "")}");
            ImGui.SameLine();
            var typed = _wdBoreTyped >= 0 ? _wdBoreTyped : WeaponDesign.BarrelBoreMm(k.Pattern, _wd.KitBoreMm) / 10f;
            ImGui.SetNextItemWidth(WdBoxW);
            if (ImGui.InputFloat("##t"u8, ref typed, 0, 0, "%.2f cm"u8, ImGuiInputTextFlags.EnterReturnsTrue) && typed > 0)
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
                WdTip("Type a bore in centimetres and press Enter: the nearest one this mount takes is used."u8);
            ImGui.PopID();
        }
        else
            ImGuiSafe.TextColoredWrapped(ThBad, $"No {k.Pattern} receiver fits this mount.");
        var (least, most) = _wdLengths;
        if (most >= least)
        {
            var cal = Math.Clamp(k.Calibres, least, most);
            if (WdRowInt(51, "Barrel", ref cal, least, most, "%.0f cal", "The barrel's length in calibres (its length over its bore): longer reaches further, spreads less and burns a big powder charge.") && cal != k.Calibres)
            {
                k.Calibres = cal;
                changed = true;
            }
        }
        else
            ImGui.TextColored(ThBad, "No barrel fits ahead of this receiver."u8);
        var charge = k.Charge;
        if (WdRowInt(52, "Powder charge", ref charge, PowderCharge.Min, PowderCharge.Max, "%.0f %%", "How hard the round leaves: low is a slow round on a long arc, high a fast flat one with more recoil. A short barrel wastes the top of it and shoots wide."))
        {
            charge = Math.Clamp((int)MathF.Round(charge / 5f) * 5, PowderCharge.Min, PowderCharge.Max);
            if (charge != k.Charge)
            {
                k.Charge = charge;
                changed = true;
            }
        }
        // The rounds: any ammo the receiver takes, picked here as well as dropped on the gun.
        WdRowLabel("Rounds");
        if (ImGui.BeginCombo("##wdammo"u8, k.Ammo.Length > 0 ? k.Ammo : "FMJ"))
        {
            if (ImGui.Selectable("FMJ"u8, k.Ammo.Length == 0) && k.Ammo.Length > 0)
                changed |= WdSetPiece(WeaponDesign.KitSlot.Ammo, "");
            foreach (var p in WeaponDesign.SlotPieces(k.Pattern, WeaponDesign.KitSlot.Ammo))
                if (ImGui.Selectable(p.Part, p.Part == k.Ammo) && p.Part != k.Ammo)
                    changed |= WdSetPiece(WeaponDesign.KitSlot.Ammo, p.Part);
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            WdTip("What the gun is loaded with. Its ready magazine and a Ship Designer socket's store are filled with this type."u8);
        if (changed)
            _wd.KitClampBarrel(); // (a wider bore may leave less room for the barrel)
        ImGui.Spacing();
        // (brief 3: the Workbench's auto-complete, its rule: the rarest piece that fits each empty place)
        if (ImGui.Button("Auto-complete"u8))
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
            WdTip("Fills the gun's empty places with the rarest piece that fits each, as the Workbench's A key does: a muzzle device and an optic."u8);
        if (_wd.GunCount > 1)
        {
            ImGui.SameLine();
            ImGui.TextColored(ThDim, "Every gun is built alike."u8);
        }
        ImGuiSafe.TextColoredWrapped(ThDim, _wdBuiltOf);
        return changed;
    }

    /// <summary>Puts a piece in a place (or empties it) through the same rule a drop uses; says why not.</summary>
    private bool WdSetPiece(WeaponDesign.KitSlot slot, string value)
    {
        var d = _wd.Copy();
        if (d.KitFit(slot, value) is { } why)
        {
            _wdSaid = $"It can't go on: {why}.";
            return false;
        }
        _wd = d;
        WdChanged();
        return false; // (the design is a new copy: WdChanged has seen it)
    }

    private bool WdInspectWorks()
    {
        var changed = false;
        if (_wd.Mount != WeaponMount.Turret)
        {
            if (_wd.Mount == WeaponMount.Launcher)
                return WdInspectLauncher();
            WdHeadS("WORKS");
            ImGui.TextColored(ThDim, "Nothing to tune: a fixed mount's gun is fed straight from the ship's feed through its plug."u8);
            return false;
        }
        WdHeadS("TRUNK AND WORKS");
        var most = Math.Max(1, _wd.MostSegmentsNow());
        var seg = Math.Clamp(_wd.Segments, 1, most);
        if (most > 1 && WdRowInt(60, "Trunk segments", ref seg, 1, most, "%.0f", "Turret Trunk segments under the floor, down the ring's bore: the works bolt to the last one. The trunk's size follows the guns.") && seg != _wd.Segments)
        {
            _wd.Segments = seg;
            changed = true;
        }
        else if (most <= 1)
            ImGui.TextColored(ThDim, "Trunk: one segment (the ring's bore takes no more)."u8);
        if (_wd.Loader)
        {
            var serves = _wd.LoaderServes;
            var loaderMost = WeaponDesign.LoaderMostFor(_wd.Trunk, _wd.D);
            if (loaderMost > WeaponDesign.LoaderLeast && WdRow(61, "Guns served", ref serves, WeaponDesign.LoaderLeast, loaderMost, "%.1f", "How many guns the Autoloader keeps loaded, up to what fits inside the plug's hole: 1, 2 and 4 are the catalogue Autoloaders, any other pressed to its size. Short of the guns, each gun loads that share faster.", 0.5f))
            {
                _wd.Serves = MathF.Abs(serves - _wd.TurretGuns) < 1e-3f ? 0 : serves;
                changed = true;
            }
        }
        if (_wd.Ready)
        {
            var depth = MathF.Round(_wd.ReadyDepth * 100);
            if (WdRow(62, "Ready mag depth", ref depth, MathF.Round(WeaponDesign.ReadyLeast * 100), MathF.Round(WeaponDesign.ReadyMost * 100), "%.0f cm", "How far the ready magazine stands off the trunk: deeper holds more rounds, up to the plug's hole.", 10))
            {
                var x = depth / 100f;
                var v = MathF.Abs(x - WeaponDesign.ReadyOwn) < 1e-3f ? 0 : x;
                if (MathF.Abs(v - _wd.ReadyX) > 1e-3f)
                {
                    _wd.ReadyX = v;
                    changed = true;
                }
            }
        }
        if (!_wd.Loader && !_wd.Ready)
            ImGui.TextColored(ThDim, "No Autoloader or ready magazine: pick them on the left."u8);
        return changed;
    }

    private bool WdInspectArmour()
    {
        var changed = false;
        if (_wd.Mount != WeaponMount.Turret)
        {
            WdHeadS("ARMOUR");
            ImGui.TextColored(ThDim, "Nothing to set on this mount."u8);
            return false;
        }
        WdHeadS(WdPivotHeads[(int)_wd.Pivot]);
        var band = WeaponDesign.PivotBand(_wd.Pivot);
        if (_wd.Pivot == PivotKind.Fixed)
        {
            var a = _wd.ElevMin;
            if (WdRowInt(70, "Held at", ref a, band.MinLo, band.MinHi, "%.0f deg", "The angle the guns are held at: the turret still turns, the guns never lift.") && a != _wd.ElevMin)
            {
                (_wd.ElevMin, _wd.ElevMax) = (a, a);
                changed = true;
            }
        }
        else
        {
            var lo = _wd.ElevMin;
            if (WdRowInt(71, "Lowest", ref lo, band.MinLo, band.MinHi, "%.0f deg", "How far the guns dip: a wider swing needs a taller pivot and a deeper gunhouse.") && lo != _wd.ElevMin)
            {
                _wd.ElevMin = lo;
                changed = true;
            }
            var hi = _wd.ElevMax;
            if (WdRowInt(72, "Highest", ref hi, band.MaxLo, band.MaxHi, "%.0f deg", "How far the guns lift: a wider swing needs a taller pivot and a deeper gunhouse.") && hi != _wd.ElevMax)
            {
                _wd.ElevMax = hi;
                changed = true;
            }
        }
        if (_wd.House == HouseStyle.None)
            return changed;
        ImGui.Spacing();
        WdHeadS(WdHouseHeads[(int)_wd.House]);
        var bustle = _wd.BustleCm;
        if (WdRowInt(73, "Bustle", ref bustle, 0, 150, "%.0f cm", "Room behind the guns past what they need: a longer house, swinging wider.") && bustle != _wd.BustleCm)
        {
            _wd.BustleCm = bustle;
            changed = true;
        }
        var armour = _wd.ArmourMm;
        if (WdRowInt(74, "Plate", ref armour, 0, 300, armour == 0 ? "to gun" : "%.0f mm", "The gunhouse's plate: 0 makes it to the gun (40 mm on the shipped Autocannon's), thicker is heavier and slower to turn.") && armour != _wd.ArmourMm)
        {
            _wd.ArmourMm = armour;
            changed = true;
        }
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(ThDim, "Fittings"u8);
        ImGui.SameLine(WdLabelW);
        changed |= ImGui.Checkbox("Sight"u8, ref _wd.Sight);
        if (ImGui.IsItemHovered())
            WdTip("A sight head on the roof: the gunner's eye, scaled to the house."u8);
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Hatch"u8, ref _wd.Hatch);
        if (ImGui.IsItemHovered())
            WdTip("A hatch in the roof."u8);
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Vents"u8, ref _wd.Vents);
        if (ImGui.IsItemHovered())
            WdTip("A louvred vent bank on the back."u8);
        return changed;
    }

    // ---- Numbers and checks (the same place on every step) -------------------------------------------------------------------------

    private void WdNumbersPanel(WeaponDesignCheck.Result r)
    {
        WdHeadS("NUMBERS");
        if (r.Refused != null)
        {
            ImGui.TextColored(ThDim, "The numbers come back once it builds (the reason is over the picture)."u8);
            WdSaidLine();
            return;
        }
        ImGuiSafe.TextColored(ThDim, _wdPartsLine);
        if (r.Missiles > 0)
            ImGuiSafe.TextColoredWrapped(ThText, $"{r.Missiles} missiles aboard: a salvo of {r.Missiles - (_wd.Hoist && _wd.Launcher != "Pylon" ? 2 * _wd.Magazine : 0)}{(_wd.Hoist && _wd.Launcher != "Pylon" ? $", {2 * _wd.Magazine} in the racks for the hoist" : ", no reloads")}.");
        if (r.Guns.Count > 0)
            WdStatBars(r, WdTrialCheck());
        ImGui.Spacing();
        // The checks, folded to one line (a failure always open, red); the notes the same.
        var fails = false;
        foreach (var (ok, _) in r.Checks)
            fails |= !ok;
        if (_wdChecksLine.Length > 0 && WdFold(90, _wdChecksLine, fails ? ThBad : ThGood, fails || _wdChecksOpen))
            _wdChecksOpen = !_wdChecksOpen;
        if (fails || _wdChecksOpen)
            foreach (var (ok, text) in r.Checks)
                if (!ok || _wdChecksOpen)
                    ImGuiSafe.TextColoredWrapped(ok ? ThGood : ThBad, (ok ? "ok  " : "no  ") + text);
        if (_wdNotesLine.Length > 0)
        {
            if (WdFold(91, _wdNotesLine, ThWarn, _wdNotesOpen))
                _wdNotesOpen = !_wdNotesOpen;
            if (_wdNotesOpen)
                foreach (var w in r.Warnings)
                    ImGuiSafe.TextColoredWrapped(ThWarn, "note  " + w);
        }
        WdSaidLine();
    }

    private void WdSaidLine()
    {
        if (_wdSaid.Length == 0)
            return;
        ImGui.Spacing();
        ImGuiSafe.TextColoredWrapped(ThDim, _wdSaid);
    }

    private readonly string?[] _wdFoldOf = new string?[8];
    private readonly string[] _wdFoldCut = ["", "", "", "", "", "", "", ""];
    private readonly float[] _wdFoldW = new float[8];

    /// <summary>A folded line as a full-width bar with its arrow; true when clicked.</summary>
    private bool WdFold(int id, string text, float4 col, bool open)
    {
        ImGui.PushID(id);
        var w = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetFrameHeight() + 4 * _scale;
        var p0 = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##fold"u8, new float2(w, h));
        var hot = ImGui.IsItemHovered();
        ImGui.PopID();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(p0, p0 + new float2(w, h), hot ? Sd8(ThSurfaceHot) : Sd8(ThSurface), 4 * _scale);
        dl.PushClipRect(p0, p0 + new float2(w - 24 * _scale, h), true);
        // (cut with "..." to the bar, made again only when the text or the width changes; opened, the lines under it wrap)
        var k = Math.Clamp(id - 90, 0, _wdFoldCut.Length - 1);
        var tw = w - 34 * _scale;
        if (!ReferenceEquals(_wdFoldOf[k], text) || _wdFoldW[k] != tw)
            (_wdFoldOf[k], _wdFoldW[k], _wdFoldCut[k]) = (text, tw, WdCut(text, tw));
        DlText(dl, p0 + new float2(8 * _scale, (h - ImGui.GetFontSize()) * 0.5f), Sd8(col), _wdFoldCut[k]);
        dl.PopClipRect();
        DlText(dl, p0 + new float2(w - 18 * _scale, (h - ImGui.GetFontSize()) * 0.5f), Dim8, open ? "^" : "v");
        if (hot)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        return clicked;
    }
}
