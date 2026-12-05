using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer's pieces (Sean, 2026-12-01: "behave similarly to the weapon workbench system, where you can drag pieces on and fully
/// explore the customization"): a searchable list of the gun's pieces in groups (receivers, barrels, actions, feeds, muzzle devices, the
/// scope and the whole catalogue guns), each with its picture, dragged onto the gun in the picture or double-clicked to fit
/// (<see cref="WeaponDesign.KitFit"/>). Pieces the receiver doesn't take are hidden unless asked for, and dimmed with why. Every change to
/// the design, here or in the columns beside it, goes on the Undo list (a slider's drag is one change).
/// </summary>
public sealed partial class Ui
{
    /// <summary>One piece in the list: the place it goes and its value there (a pattern, a barrel count, a part name), or a whole gun.</summary>
    private sealed class WdPieceRow
    {
        public WeaponDesign.KitSlot Slot;
        public string Value = "", Name = "", Sub = "";
        public int Group;
        public bool Gun;
        public ushort Def = ConstructParts.None;
        public List<string> Patterns = []; // (the receiver patterns that take it)
        public string? WhyFor, Why; // (why it doesn't fit a receiver of pattern WhyFor: made once per pattern, not every frame)
        public string SubShown = ""; // (Sub cut to the row's width with "...", made again only when the width changes)
        public float SubFor = -1;
    }

    private static readonly string[] WdGroups = ["Receivers", "Barrels", "Splitters", "Actions", "Feeds", "Muzzle devices", "Optics", "Ammo", "Fittings", "Whole guns"];
    private static readonly string[] WdGroupHeads = [.. WdGroups.Select(g => g.ToUpperInvariant())];
    private static List<WdPieceRow>? _wdRows;
    private int _wdGroup = -1;
    private bool _wdShowAll;
    private ImInputString? _wdSearchInput;
    private string _wdSearch = "";
    private readonly int[] _wdGroupCount = new int[WdGroups.Length];
    private readonly string[] _wdChip = new string[WdGroups.Length + 1];
    private readonly int[] _wdChipWas = new int[WdGroups.Length + 1];

    private static ushort WdDef(string? name) => name != null && ConstructParts.Find(name) is { } d ? d.Id : ConstructParts.None;

    /// <summary>Every piece the designer offers (once a session: the parts and dies don't change while the game runs).</summary>
    private static List<WdPieceRow> WdRowsAll()
    {
        if (_wdRows != null)
            return _wdRows;
        var rows = new List<WdPieceRow>();
        foreach (var pat in GunKit.Patterns)
        {
            var like = WeaponDesign.PatternReceiver(pat);
            rows.Add(new WdPieceRow
            {
                Slot = WeaponDesign.KitSlot.Receiver, Value = pat, Group = 0, Def = WdDef(like?.Name), Patterns = [.. GunKit.Patterns],
                Name = like?.Name ?? pat,
                Sub = pat switch
                {
                    "rifle" => "rifle rounds: quick and light",
                    "heavy" => "heavy rounds: hard hitting, long reach",
                    "shell" => "shells of eight pellets: a wide spray",
                    _ => like != null && Parts.Find(like.GunReceiver) is { } rp ? $"{rp.Receiver?.Bore} rounds. {WeaponDesign.Flavor(rp)}" : "",
                },
            });
        }
        // (brief 3: every Workbench piece a kit's receivers take, by place; a piece's patterns are the receivers that take it)
        (WeaponDesign.KitSlot Slot, int Group)[] kinds =
        [
            (WeaponDesign.KitSlot.Barrel, 1), (WeaponDesign.KitSlot.Splitter, 2), (WeaponDesign.KitSlot.Action, 3), (WeaponDesign.KitSlot.Feed, 4),
            (WeaponDesign.KitSlot.Muzzle, 5), (WeaponDesign.KitSlot.Optic, 6), (WeaponDesign.KitSlot.Ammo, 7), (WeaponDesign.KitSlot.Fitting, 8),
        ];
        var all = GunKit.Patterns;
        foreach (var (slot, group) in kinds)
        {
            var seen = new Dictionary<string, (WdPieceRow Row, string About)>(StringComparer.Ordinal);
            foreach (var pat in all)
                foreach (var kp in WeaponDesign.SlotPieces(pat, slot))
                {
                    if (!seen.TryGetValue(kp.Part, out var have))
                    {
                        var name = slot == WeaponDesign.KitSlot.Barrel ? WeaponDesign.BarrelKindName(kp.Part) : kp.Part;
                        var row = new WdPieceRow
                        {
                            Slot = slot, Value = kp.Part, Name = name, Group = group,
                            Def = slot == WeaponDesign.KitSlot.Ammo ? WdDef("Ammo Box") : WdDef(name),
                        };
                        have = (row, kp.About);
                        seen[kp.Part] = have;
                        rows.Add(row);
                    }
                    have.Row.Patterns.Add(pat);
                }
            foreach (var (row, about) in seen.Values)
            {
                var fits = row.Patterns.Count == all.Length ? "any receiver" : row.Patterns.Count > 3 ? $"{row.Patterns.Count} receivers" : $"a {string.Join(" or ", row.Patterns)} receiver";
                row.Sub = slot is WeaponDesign.KitSlot.Action or WeaponDesign.KitSlot.Splitter || about.StartsWith("Creative", StringComparison.Ordinal) ? $"{about}; fits {fits}"
                    : about.Length > 0 ? about : $"fits {fits}";
            }
        }
        foreach (var g in WeaponDesign.Guns)
            rows.Add(new WdPieceRow { Slot = WeaponDesign.KitSlot.Receiver, Value = g, Group = WdGroups.Length - 1, Name = g, Gun = true, Sub = "a catalogue ship gun, its numbers fixed", Def = WdDef(g), Patterns = [.. GunKit.Patterns] });
        return _wdRows = rows;
    }

    /// <summary>Why a piece can't go on the design as it is (null: it can). Read every frame for every row: no allocation on the way to null.</summary>
    private string? WdRowWhy(WdPieceRow p)
    {
        if (_wd.Mount == WeaponMount.Launcher)
            return "a launcher fires missiles, not a gun";
        if (p.Gun)
            return null;
        if (!WeaponDesign.KitMount(_wd.Mount))
            return "a casemate and a spinal mount take a whole gun";
        var pattern = (_wd.Kit ?? _wdKitKept)?.Pattern ?? "heavy"; // (a new kit's receiver: GunKit's own)
        if (p.Patterns.Contains(pattern))
            return null;
        if (p.WhyFor != pattern)
            (p.WhyFor, p.Why) = (pattern, $"fits a {string.Join(" or ", p.Patterns)} receiver, not this {pattern} one");
        return p.Why;
    }

    private void WdPieces()
    {
        ImGui.TextColored(ThAmber, "PIECES"u8);
        _wdSearchInput ??= new ImInputString(48);
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##wdsearch"u8, "Search pieces..."u8, _wdSearchInput))
            _wdSearch = ImGuiSafe.Text(_wdSearchInput).Trim();
        ImGui.Checkbox("Show pieces that don't fit"u8, ref _wdShowAll);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Off: only pieces this gun takes. On: every piece, the rest dimmed (hover one for why)."u8);
        var rows = WdRowsAll();
        Array.Clear(_wdGroupCount);
        var hidden = 0;
        foreach (var p in rows)
        {
            if (_wdSearch.Length > 0 && !p.Name.Contains(_wdSearch, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!_wdShowAll && WdRowWhy(p) != null)
            {
                hidden++;
                continue;
            }
            _wdGroupCount[p.Group]++;
        }
        if (hidden > 0)
        {
            ImGui.SameLine();
            ImGuiSafe.TextColored(ThDim, WdHiddenText(hidden));
        }
        // Group chips with counts (a chosen group that empties falls back to all).
        if (_wdGroup >= 0 && _wdGroupCount[_wdGroup] == 0)
            _wdGroup = -1;
        var total = 0;
        foreach (var n in _wdGroupCount)
            total += n;
        var x = 0f;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowWidth() - 8 * _scale;
        for (var g = -1; g < WdGroups.Length; g++)
        {
            var n = g < 0 ? total : _wdGroupCount[g];
            if (g >= 0 && n == 0)
                continue;
            var label = WdChipLabel(g, n);
            var w = ImGui.CalcTextSize(label).X + 14 * _scale;
            if (g >= 0 && x + w < right)
                ImGui.SameLine();
            if (WbChip(label, _wdGroup == g))
                _wdGroup = _wdGroup == g && g >= 0 ? -1 : g;
            x = ImGui.GetItemRectMax().X;
        }
        ImGui.Separator();
        if (!ImGui.BeginChild("##wdpiecelist"u8, new float2(0, 0), ImGuiChildFlags.None))
        {
            ImGui.EndChild();
            return;
        }
        SandboxTiles.WantFew(); // (the pieces' pictures, made over a few frames if they aren't yet)
        var dl = ImGui.GetWindowDrawList();
        var rowH = 46 * _scale;
        var rowW = ImGui.GetContentRegionAvail().X;
        var group = -1;
        var any = false;
        for (var i = 0; i < rows.Count; i++)
        {
            var p = rows[i];
            if (_wdGroup >= 0 && p.Group != _wdGroup || _wdSearch.Length > 0 && !p.Name.Contains(_wdSearch, StringComparison.OrdinalIgnoreCase))
                continue;
            var why = WdRowWhy(p);
            if (why != null && !_wdShowAll)
                continue;
            any = true;
            if (p.Group != group)
            {
                group = p.Group;
                ImGui.Spacing();
                ImGuiSafe.TextColored(ThDim, WdGroupHeads[group]);
            }
            ImGui.PushID(i);
            var p0 = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton("##wdrow"u8, new float2(rowW, rowH));
            ImGui.PopID();
            var hot = ImGui.IsItemHovered();
            var p1 = p0 + new float2(rowW, rowH - 2 * _scale);
            var on = WdRowOn(p);
            var dragged = _wdDragging && _wdDrag == p;
            dl.AddRectFilled(p0, p1, dragged ? new ImColor8(40, 60, 44, 240) : hot ? Hover8 : Card8, 4 * _scale);
            if (on)
                dl.AddRect(p0, p1, new ImColor8(96, 225, 120, 160), 4 * _scale, ImDrawFlags.None, 1.5f * _scale);
            WdPieceIcon(dl, p.Def, p0 + new float2(3 * _scale, 3 * _scale), new float2(p0.X + 60 * _scale, p1.Y - 3 * _scale), why != null);
            DlText(dl, new float2(p0.X + 66 * _scale, p0.Y + 4 * _scale), why != null ? new ImColor8(120, 122, 130, 255) : on ? Green8 : White8, p.Name);
            var subW = rowW - 72 * _scale;
            if (p.SubFor != subW)
                (p.SubFor, p.SubShown) = (subW, WdCut(p.Sub, subW));
            DlText(dl, new float2(p0.X + 66 * _scale, p0.Y + 23 * _scale), why != null ? new ImColor8(105, 106, 114, 255) : Dim8, p.SubShown);
            if (!hot || _wdDragging)
                continue;
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            ImGuiSafe.SetTooltip(why != null ? $"{p.Name}: it {why}." : on ? $"{p.Name}: on the gun now." : $"{p.Name}: {p.Sub}.\nDrag it onto the gun, or double-click to fit it.");
            if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                _wdDragArmed = false;
                WdFit(p);
            }
            else if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                _wdDragArmed = true;
                _wdDrag = p;
                _wdDragStart = ImGui.GetMousePos();
            }
        }
        if (!any)
            ImGuiSafe.TextColoredWrapped(ThDim, _wd.Mount == WeaponMount.Launcher ? "A launcher fires missiles: choose them on the right."
                : hidden > 0 ? "None of these fit this gun. Tick \"Show pieces that don't fit\" to see them anyway." : "Nothing matches.");
        ImGui.EndChild();
    }

    /// <summary>A line cut to <paramref name="w"/> pixels, ending "..." when it was cut.</summary>
    private static string WdCut(string text, float w)
    {
        if (ImGui.CalcTextSize(text).X <= w)
            return text;
        var n = text.Length;
        while (n > 1 && ImGui.CalcTextSize(text.AsSpan(0, n).ToString() + "...").X > w)
            n--;
        return text[..n].TrimEnd() + "...";
    }

    private string WdChipLabel(int g, int n)
    {
        var k = g + 1;
        if (_wdChipWas[k] != n + 1 || _wdChip[k] == null)
        {
            _wdChipWas[k] = n + 1;
            _wdChip[k] = $"{(g < 0 ? "All" : WdGroups[g])} {n}";
        }
        return _wdChip[k];
    }

    private string? _wdHidden;
    private int _wdHiddenN;

    private string WdHiddenText(int n)
    {
        if (n != _wdHiddenN || _wdHidden == null)
            (_wdHiddenN, _wdHidden) = (n, $"({n} hidden)");
        return _wdHidden;
    }

    /// <summary>Is this piece on the gun now?</summary>
    private bool WdRowOn(WdPieceRow p)
    {
        if (p.Gun)
            return _wd.Kit == null && _wd.Mount != WeaponMount.Launcher && _wd.Gun == p.Value;
        if (_wd.Kit is not { } k)
            return false;
        return p.Slot switch
        {
            WeaponDesign.KitSlot.Receiver => k.Pattern == p.Value,
            WeaponDesign.KitSlot.Barrel => (k.Barrel.Length > 0 ? k.Barrel : "plain") == p.Value,
            _ => WeaponDesign.KitHeld(k, p.Slot) == p.Value,
        };
    }

    /// <summary>A piece's picture (the Sandbox inventory's tile of its construct part), or a plain tile while it isn't drawn yet.</summary>
    private void WdPieceIcon(ImDrawListPtr dl, ushort def, float2 min, float2 max, bool dim)
    {
        dl.AddRectFilled(min, max, new ImColor8(30, 34, 42, 255), 3 * _scale);
        if (def == ConstructParts.None)
            return;
        if (SandboxTiles.TryGetPart(def, out var tex, out var uv0, out var uv1))
        {
            // A square tile in a wider box: keep it square, in the middle.
            var side = MathF.Min(max.X - min.X, max.Y - min.Y);
            var c = (min + max) * 0.5f;
            dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, c - new float2(side * 0.5f, side * 0.5f), c + new float2(side * 0.5f, side * 0.5f),
                new float2(uv0.X, uv0.Y), new float2(uv1.X, uv1.Y), dim ? new ImColor8(120, 120, 128, 150) : new ImColor8(255, 255, 255, 255));
        }
        else if (!Extrusion.IsRuntimeId(def))
            SandboxTiles.Prefer(SandboxTiles.SlotOf(SandboxTiles.Kind.Part, def));
    }

    // ---- Putting pieces on and taking them off ------------------------------------------------------------------------------------

    /// <summary>Puts a piece on <paramref name="d"/> (the design, or a copy for the picture's trial). Returns why not (null: it went on).</summary>
    private string? WdApply(WeaponDesign d, WdPieceRow p)
    {
        if (d.Mount == WeaponMount.Launcher)
            return "a launcher fires missiles, not a gun";
        if (p.Gun)
        {
            if (d.Kit != null && ReferenceEquals(d, _wd))
                _wdKitKept = d.Kit;
            d.Kit = null;
            d.Gun = p.Value;
            return null;
        }
        if (d.Kit == null && WeaponDesign.KitMount(d.Mount) && _wdKitKept != null)
            d.Kit = _wdKitKept.Copy(); // (back to the pieces the whole gun set aside)
        return d.KitFit(p.Slot, p.Value);
    }

    private void WdFit(WdPieceRow p)
    {
        var d = _wd.Copy();
        var before = d.Kit?.Copy();
        if (WdApply(d, p) is { } why)
        {
            _wdSaid = $"The {p.Name} can't go on: {why}.";
            return;
        }
        if (p.Gun && _wd.Kit != null)
            _wdKitKept = _wd.Kit;
        _wd = d;
        WdChanged();
        var off = new List<string>();
        if (before != null && d.Kit is { } k && p.Slot == WeaponDesign.KitSlot.Receiver)
            for (var s = 1; s < WeaponDesign.KitSlots; s++)
                if (WeaponDesign.KitHeld(before, (WeaponDesign.KitSlot)s) is { Length: > 0 } was && WeaponDesign.KitHeld(k, (WeaponDesign.KitSlot)s).Length == 0)
                    off.Add((WeaponDesign.KitSlot)s == WeaponDesign.KitSlot.Barrel ? WeaponDesign.BarrelKindName(was) : was);
        _wdSaid = off.Count > 0 ? $"Fitted the {p.Name}; the {string.Join(" and the ", off)} came off (they don't fit it)." : $"Fitted the {p.Name}.";
    }

    private bool WdCanTakeOff(WeaponDesign.KitSlot s) => _wd.Kit is { } k && s switch
    {
        WeaponDesign.KitSlot.Receiver => false,
        _ => WeaponDesign.KitHeld(k, s).Length > 0,
    };

    private void WdTakeOff(WeaponDesign.KitSlot s)
    {
        if (_wd.Kit == null)
            return;
        var name = _wd.KitInSlot(s);
        if (!WdCanTakeOff(s))
        {
            _wdSaid = s == WeaponDesign.KitSlot.Receiver ? "A gun needs its receiver: drop another one on it to change it."
                : s == WeaponDesign.KitSlot.Barrel ? "A gun needs its barrel: drop another kind on it to change it, or a splitter for more."
                : "Nothing there to take off.";
            return;
        }
        var d = _wd.Copy();
        if (d.KitFit(s, "") is { } why)
        {
            _wdSaid = $"It can't come off: {why}.";
            return;
        }
        _wd = d;
        WdChanged();
        _wdSaid = $"Took off the {WeaponDesign.PieceWords(name)} (Undo puts it back).";
    }

    // ---- Dragging --------------------------------------------------------------------------------------------------------------------

    private WdPieceRow? _wdDrag;
    private bool _wdDragArmed, _wdDragging;
    private float2 _wdDragStart;
    private WeaponDesign? _wdTrialDesign;
    private WdPieceRow? _wdTrialFor;
    private WeaponDesign? _wdTrialOf;

    private void WdDragCancel()
    {
        _wdDragArmed = _wdDragging = false;
        _wdDrag = null;
        _wdTrialFor = null;
        _wdTrialDesign = null;
    }

    /// <summary>Does the dragged piece go in place <paramref name="s"/>? (A whole gun goes in the gun's place, which is the receiver's.)</summary>
    private bool WdDragFits(int s) => _wdDrag is { } p && (int)p.Slot == s && WdRowWhy(p) == null;

    /// <summary>The design with the dragged piece on (made once per piece and design), or null when it can't go on.</summary>
    private WeaponDesign? WdTrial()
    {
        if (_wdDrag is not { } p || WdRowWhy(p) != null)
            return null;
        if (_wdTrialFor != p || !ReferenceEquals(_wdTrialOf, _wd))
        {
            _wdTrialFor = p;
            _wdTrialOf = _wd;
            var d = _wd.Copy();
            _wdTrialDesign = WdApply(d, p) == null ? d : null;
        }
        return _wdTrialDesign;
    }

    /// <summary>The drag after the columns are drawn: start it past a few pixels, let go on the picture to fit, anywhere else to put it back.</summary>
    private void WdDragUpdate()
    {
        var mouse = ImGui.GetMousePos();
        if (_wdDragArmed && !_wdDragging)
        {
            var d = mouse - _wdDragStart;
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left) && d.X * d.X + d.Y * d.Y > 36 * _scale * _scale && _wdDrag != null)
            {
                _wdDragging = true;
                if (WdRowWhy(_wdDrag) is { } why)
                    _wdSaid = $"The {_wdDrag.Name} doesn't fit this gun: it {why}.";
            }
            else if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                WdDragCancel();
        }
        if (!_wdDragging || _wdDrag is not { } p)
            return;
        // The piece follows the mouse, over everything.
        var fg = ImGui.GetForegroundDrawList();
        var at = mouse + new float2(12 * _scale, 8 * _scale);
        fg.AddRectFilled(at, at + new float2(56 * _scale, 40 * _scale), new ImColor8(23, 26, 31, 235), 4 * _scale);
        WdPieceIcon(fg, p.Def, at + new float2(2 * _scale, 2 * _scale), at + new float2(54 * _scale, 38 * _scale), WdRowWhy(p) != null);
        DlText(fg, at + new float2(60 * _scale, 10 * _scale), WdRowWhy(p) != null ? Red8 : White8, p.Name);
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            return;
        var over = WdInView(mouse);
        WdDragCancel();
        if (over)
            WdFit(p);
    }

    // ---- Undo and Redo -----------------------------------------------------------------------------------------------------------------

    private const int WdUndoMost = 64;
    private readonly List<WeaponDesign> _wdUndo = [], _wdRedo = [];
    private WeaponDesign? _wdBase; // (the design as it was after the last change went on the list)
    private bool _wdPending; // (a change not on the list yet: a slider or the name still held)

    /// <summary>The design changed: check it again, and put the change on the Undo list once nothing is held.</summary>
    private void WdChanged()
    {
        _wdCheck = null;
        _wdKitSeen = null;
        _wdPending = true;
    }

    /// <summary>After the window: a finished change goes on the Undo list (a slider's whole drag, a name's whole typing, as one step).</summary>
    private void WdCommit(bool force = false)
    {
        if (!_wdPending || !force && ImGui.IsAnyItemActive())
            return;
        _wdPending = false;
        if (_wdBase != null)
        {
            _wdUndo.Add(_wdBase);
            if (_wdUndo.Count > WdUndoMost)
                _wdUndo.RemoveAt(0);
        }
        _wdRedo.Clear();
        _wdBase = _wd.Copy();
    }

    private void WdUndo(bool redo)
    {
        WdCommit(force: true);
        var from = redo ? _wdRedo : _wdUndo;
        if (from.Count == 0)
            return;
        (redo ? _wdUndo : _wdRedo).Add(_wd.Copy());
        _wd = from[^1];
        from.RemoveAt(from.Count - 1);
        _wdBase = _wd.Copy();
        _wdCheck = null;
        _wdKitSeen = null;
        _wdSaid = redo ? "Redone." : "Undone.";
        if (_wdName != null)
            ImGuiSafe.SetInput(_wdName, _wd.Name);
        WdDragCancel();
    }

    private void WdShortcuts()
    {
        var io = ImGui.GetIO();
        if (io.WantTextInput || !io.KeyCtrl || !ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            return;
        if (ImGui.IsKeyPressed(ImGuiKey.Z, false))
            WdUndo(io.KeyShift);
        else if (ImGui.IsKeyPressed(ImGuiKey.Y, false))
            WdUndo(true);
    }
}
