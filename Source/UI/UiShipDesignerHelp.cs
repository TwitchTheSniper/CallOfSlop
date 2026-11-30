using System.Text.Json;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// Finding things in the Ship Designer (usability step 8, 2026-11-30): Ctrl+K opens a command palette over the tabs, the views, the room
/// kinds and the pieces; ? (or F1) opens the key sheet (the model's DesignHelp.Keys, which the page shows too); and the Checks dock leads
/// with the first-run steps (DesignHelp.FirstRun) until a design has done them all. The page does the same (index.html, "palette").
/// </summary>
public sealed partial class Ui
{
    private sealed record SdCommand(string Label, string Hint, Action Run);

    private bool _sdPalOpen, _sdPalFocus, _sdKeysOpen, _firstRunHidden;
    private ImInputString? _sdPalFind;
    private List<SdCommand> _sdPalAll = [];
    private readonly List<SdCommand> _sdPalShown = [];
    private string _sdPalLast = "\0";
    private int _sdPalAt;

    /// <summary>Any of these windows open: the yard leaves the mouse alone.</summary>
    private bool SdHelpOpen => _sdPalOpen || _sdKeysOpen;

    private void SdPaletteOpen()
    {
        _sdPalFind ??= new ImInputString(64);
        ImGuiSafe.SetInput(_sdPalFind, "");
        _sdPalAll = SdCommands(); // (made each time it opens: the catalogue and the tab decide what is there)
        _sdPalLast = "\0";
        _sdPalAt = 0;
        _sdPalOpen = _sdPalFocus = true;
        _sdKeysOpen = false;
        if (SdWheelOpen)
            _sdWheelMenu!.Close();
    }

    private List<SdCommand> SdCommands()
    {
        var l = new List<SdCommand>
        {
            new("Hull", "tab: bodies and stations", () => SetMode("hull")),
            new("Exterior", "tab: pieces on the outside", () => SetMode("pieces")),
            new("Interior: Cutaway", "view: the deck at an angle", () => SetInsideView("cutaway")),
            new("Interior: Top", "view: the deck straight down", () => SetInsideView("top")),
            new("Interior: Whole", "view: the whole ship in 3D", () => SetInsideView("whole")),
            new("Slice", "tab: cut the ship to build it", () => SetMode("slice")),
            new("Frame the ship", "F", () => { if (Plan) FramePlan(); else if (_roomView != null) FrameRoom(); else FrameShip(); }),
            new("Undo", "Ctrl+Z", () => { if (_canUndo) Take(_sd!.Undo()); }),
            new("Redo", "Ctrl+Y", () => { if (_canRedo) Take(_sd!.Redo()); }),
            new("Fix all", "the checks' safe fixes", () => Cmd(C("fixAll"))),
            new("Keys", "the key sheet (?)", () => _sdKeysOpen = true),
        };
        for (var i = 4; i < SdWheelSlots.Length; i++)
            if (SdWheelSlots[i].Label is "Door" or "Ladder")
            {
                var n = i;
                l.Add(new($"{SdWheelSlots[i].Label}", SdWheelSlots[i].Hint, () => SdWheelPick(n)));
            }
        var hull = Arr(S, "hulls").Any();
        foreach (var k in Arr(CAT, "rooms"))
        {
            var name = Str(k, "name");
            l.Add(new($"Draw a room: {name}", "Interior", () => JumpTo("room:" + name)));
        }
        foreach (var k in Arr(CAT, "pieces"))
        {
            var name = Str(k, "name");
            if (Arr(CAT, "legacy").Any(x => x.GetString() == name))
                continue;
            if (PieceInside(Str(k, "socket")))
                l.Add(new($"Fit out: {name}", Str(k, "group"), () => JumpTo("kind:" + name)));
            else if (hull)
                l.Add(new($"Place: {name}", Str(k, "group") + ", carried: click the hull", () => SdCarryPiece(name)));
        }
        return l;
    }

    /// <summary>The palette: a search box, the commands that hold every word typed, arrows and Enter or a click to run one.</summary>
    private void SdPaletteDraw()
    {
        if (!_sdPalOpen)
            return;
        var vp = ImGui.GetMainViewport();
        var w = MathF.Min(560 * _scale, vp.WorkSize.X - 40);
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + vp.WorkSize.X * 0.5f, vp.WorkPos.Y + 90 * _scale), ImGuiCond.Always, new float2(0.5f, 0));
        ImGui.SetNextWindowSize(new float2(w, 0));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(12 * _scale, 10 * _scale));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, SdPanel);
        if (ImGui.Begin("##sdpalette"u8, ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (_sdPalFocus)
            {
                ImGui.SetKeyboardFocusHere();
                _sdPalFocus = false;
            }
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##sdpalq"u8, "Find a command, a room kind or a piece"u8, _sdPalFind!, ImGuiInputTextFlags.None);
            var q = ImGuiSafe.Text(_sdPalFind!).Trim();
            if (q != _sdPalLast)
            {
                _sdPalLast = q;
                _sdPalAt = 0;
                _sdPalShown.Clear();
                var words = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                foreach (var c in _sdPalAll)
                    if (words.All(x => c.Label.Contains(x, StringComparison.OrdinalIgnoreCase) || c.Hint.Contains(x, StringComparison.OrdinalIgnoreCase)))
                        _sdPalShown.Add(c);
            }
            if (ImGui.IsKeyPressed(ImGuiKey.DownArrow))
                _sdPalAt = Math.Min(_sdPalAt + 1, _sdPalShown.Count - 1);
            if (ImGui.IsKeyPressed(ImGuiKey.UpArrow))
                _sdPalAt = Math.Max(_sdPalAt - 1, 0);
            SdCommand? run = null;
            if (ImGui.IsKeyPressed(ImGuiKey.Enter, false) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter, false))
                run = _sdPalAt < _sdPalShown.Count ? _sdPalShown[_sdPalAt] : null;
            var rows = Math.Min(_sdPalShown.Count, 12);
            if (ImGui.BeginChild("##sdpallist"u8, new float2(0, MathF.Max(1, rows) * ImGui.GetFrameHeightWithSpacing()), ImGuiChildFlags.None, ImGuiWindowFlags.None))
            {
                if (_sdPalShown.Count == 0)
                    ImGuiSafe.TextColored(SdDimText, "Nothing matches.");
                for (var i = 0; i < _sdPalShown.Count; i++)
                {
                    var c = _sdPalShown[i];
                    ImGui.PushID(i);
                    if (ImGui.Selectable(c.Label, i == _sdPalAt))
                        run = c;
                    if (i == _sdPalAt && (ImGui.IsKeyPressed(ImGuiKey.DownArrow) || ImGui.IsKeyPressed(ImGuiKey.UpArrow)))
                        ImGui.SetScrollHereY();
                    ImGui.SameLine(w * 0.5f);
                    ImGuiSafe.TextColored(SdDimText, c.Hint);
                    ImGui.PopID();
                }
            }
            ImGui.EndChild();
            ImGuiSafe.TextColored(SdDimText, "Up and Down pick, Enter runs, Esc shuts.");
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows))
                _sdPalOpen = false; // (a click off it shuts it, as on the page)
            if (run != null)
            {
                _sdPalOpen = false;
                run.Run();
            }
        }
        ImGui.End();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    /// <summary>The key sheet (the model's list, less what only the page has).</summary>
    private void SdKeysDraw()
    {
        if (!_sdKeysOpen)
            return;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.WorkPos + vp.WorkSize * 0.5f, ImGuiCond.Always, new float2(0.5f, 0.5f));
        var kw = 190 * _scale;
        var ww = MathF.Min(620 * _scale, vp.WorkSize.X - 40);
        ImGui.SetNextWindowSize(new float2(ww, 0));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(14 * _scale, 12 * _scale));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, SdPanel);
        var open = true;
        if (ImGui.Begin("Keys##sdkeys"u8, ref open, ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (ImGui.BeginTable("##sdkeyt"u8, 2, ImGuiTableFlags.None))
            {
                ImGui.TableSetupColumn("k"u8, ImGuiTableColumnFlags.WidthFixed, kw);
                ImGui.TableSetupColumn("w"u8, ImGuiTableColumnFlags.WidthFixed, ww - kw - 50 * _scale); // (fixed: an auto-sized window gives a stretched one no room)
                foreach (var (keys, what, where) in ShipDesigner.DesignHelp.Keys)
                {
                    if (where == "page")
                        continue;
                    ImGui.TableNextColumn();
                    ImGuiSafe.TextColored(SdAmber, keys);
                    ImGui.TableNextColumn();
                    ImGuiSafe.TextWrapped(what);
                }
                ImGui.EndTable();
            }
            ImGuiSafe.TextColored(SdDimText, "Esc or ? shuts this.");
        }
        ImGui.End();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
        if (!open)
            _sdKeysOpen = false;
    }

    /// <summary>The keys while the palette (its box not focused) or the key sheet is open: only ? or F1, which shuts the sheet.</summary>
    private void SdHelpKeys(ImGuiIOPtr io)
    {
        var ctrl = io.KeyCtrl || io.KeySuper;
        if (_sdKeysOpen && (ImGui.IsKeyPressed(ImGuiKey.F1, false) || (!ctrl && io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Slash, false))))
            _sdKeysOpen = false;
    }

    // The first-run list's words, made again only when the scene is (not each frame).
    private string[] _frLabels = [];
    private string[] _frJumps = [];
    private bool[] _frDone = [];
    private string _frHead = "";
    private int _frLeft, _frBuilt = -1;

    /// <summary>The first-run steps at the head of the Checks dock, while any is left and they aren't hidden; a click goes where it is done.</summary>
    private void FirstRunList()
    {
        if (_firstRunHidden)
            return;
        if (_frBuilt != _sdBuilds)
        {
            _frBuilt = _sdBuilds;
            var steps = Arr(S, "firstRun").ToArray();
            _frDone = [.. steps.Select(x => B(x, "done"))];
            _frLabels = [.. steps.Select(x => (B(x, "done") ? "[x] " : "[ ] ") + Str(x, "label"))];
            _frJumps = [.. steps.Select(x => Str(x, "jump"))];
            _frLeft = _frDone.Count(d => !d);
            _frHead = $"Getting started: {steps.Length - _frLeft} of {steps.Length}";
        }
        if (_frLeft == 0)
            return;
        ImGuiSafe.TextColored(SdAmber, _frHead);
        ImGui.SameLine();
        if (ImGui.SmallButton("Hide##sdfrhide"u8))
            _firstRunHidden = true;
        for (var n = 0; n < _frLabels.Length; n++)
        {
            var done = _frDone[n];
            ImGui.PushStyleColor(ImGuiCol.Text, done ? SdGood : new float4(0.93f, 0.95f, 0.96f, 1f));
            ImGui.PushID(n);
            var hit = ImGui.Selectable(_frLabels[n]);
            ImGui.PopID();
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered() && !done)
                ImGuiSafe.SetTooltip(_frJumps[n].Length > 0 ? "Click to go where it is done." : "The checks below say what is left.");
            if (hit && !done && _frJumps[n].Length > 0)
                JumpTo(_frJumps[n]);
        }
        ImGui.Separator();
    }

    /// <summary>A piece put on the pointer, as the quick wheel does: click the hull to place it, click off the ship or Esc to drop it.</summary>
    private void SdCarryPiece(string kind)
    {
        if (!_sdLoaded)
            return;
        SdCarryCancel();
        if (_sdMode != "pieces" || _roomView != null)
            SetMode("pieces");
        PaletteStart(kind);
        _paletteDrag!.Carry = true;
        _sdTip = $"Click the hull to place the {kind}. A click off the ship or Esc drops it.";
    }
}
