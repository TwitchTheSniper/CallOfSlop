using System.Numerics;
using System.Text.Json;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The checks in the view (usability step 7, 2026-11-30): a pin over each thing a check names in the tab that fixes it (a click picks it, as
/// the Checks list does), a count on each tab of the problems it holds, and for a problem of the whole ship ("No bridge") a jump to where it
/// is fixed by hand (the model's Issue.Jump: DesignScene.cs). The web page does the same (index.html, "pins").
/// </summary>
public sealed partial class Ui
{
    private readonly List<(Vector3 At, string Text, string What, bool Err)> _pins = [];

    /// <summary>Problems per tab (Hull, Exterior, Interior): all of them and the errors.</summary>
    private readonly int[] _tabIssues = new int[3], _tabErrs = new int[3];

    private int _sdBuilds, _pinsBuilt = -1, _pinsTab = -2;
    private bool _vPins = true;

    private static readonly string[] SdCounts = [.. Enumerable.Range(0, 100).Select(i => i.ToString())];

    /// <summary>The tab shown: 0 Hull, 1 Exterior, 2 Interior, -1 Slice.</summary>
    private int SdTab => InsideTab ? 2 : _sdMode switch { "hull" => 0, "pieces" => 1, _ => -1 };

    private bool PieceInside(string socket) => socket is "seat" or "interior";

    /// <summary>The tab a problem is fixed in, from what it names (or, for the whole ship, where its jump goes); -1 for none.</summary>
    private int IssueTab(string type, int id, string jump)
    {
        switch (type)
        {
            case "room" or "passage" or "riser" or "door":
                return 2;
            case "piece":
                return PieceInside(Str(ById(Arr(S, "pieces"), id), "socket")) ? 2 : 1;
            case "hull" or "join":
                return 0;
        }
        if (jump.StartsWith("room:", StringComparison.Ordinal))
            return 2;
        if (jump.StartsWith("group:", StringComparison.Ordinal))
            return 1;
        if (jump.StartsWith("kind:", StringComparison.Ordinal))
            return PieceInside(Str(KindOf(jump[5..]), "socket")) ? 2 : 1;
        return -1;
    }

    private JsonElement KindOf(string kind)
    {
        foreach (var k in Arr(CAT, "pieces"))
            if (Str(k, "name") == kind)
                return k;
        return default;
    }

    private static bool SplitWhat(string what, out string type, out int id)
    {
        var c = what.IndexOf(':');
        type = c > 0 ? what[..c] : "";
        id = 0;
        return c > 0 && int.TryParse(what.AsSpan(c + 1), out id);
    }

    /// <summary>The pins and the tabs' counts, worked out again after a rebuild or a change of tab (not each frame).</summary>
    private void EnsurePins()
    {
        var tab = SdTab;
        if (_pinsBuilt == _sdBuilds && _pinsTab == tab)
            return;
        _pinsBuilt = _sdBuilds;
        _pinsTab = tab;
        _pins.Clear();
        Array.Clear(_tabIssues);
        Array.Clear(_tabErrs);
        if (!_sdLoaded)
            return;
        foreach (var i in Arr(S, "issues"))
        {
            var what = Str(i, "what");
            var err = Str(i, "level") == "error";
            var named = SplitWhat(what, out var type, out var id);
            var t = IssueTab(type, id, Str(i, "jump"));
            if (t < 0)
                continue;
            _tabIssues[t]++;
            if (err)
                _tabErrs[t]++;
            if (t != tab || !named)
                continue;
            // Where it is drawn: the bounds of everything drawn for it (a piece is drawn in parts; nothing drawn, no pin).
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            foreach (var o in _sdObjs)
                if (o.Visible && o.Pick is { } p && p.Type == type && (type == "hull" ? p.Hull == id && p.Copy == 0 : p.Id == id))
                {
                    lo = Vector3.Min(lo, o.Geo.Min + o.Pos);
                    hi = Vector3.Max(hi, o.Geo.Max + o.Pos);
                }
            if (lo.X > hi.X)
                continue;
            var at = (lo + hi) * 0.5f;
            var same = _pins.FindIndex(x => x.What == what);
            if (same >= 0)
                _pins[same] = (_pins[same].At, _pins[same].Text + "\n" + Str(i, "text"), what, _pins[same].Err || err);
            else
                _pins.Add((at, Str(i, "text"), what, err));
        }
    }

    /// <summary>The pins over the yard. A pin takes the mouse (so a click picks its thing, not what is behind) only while nothing else holds it.</summary>
    private void PinsDraw(ImDrawListPtr dl, bool held)
    {
        if (!_vPins)
            return;
        EnsurePins();
        var r = 8 * _scale;
        for (var i = 0; i < _pins.Count; i++)
        {
            var (at, text, what, err) = _pins[i];
            if (ToScreen(at) is not { } s || s.X < _yardMin.X + r || s.X > _yardMax.X - r || s.Y < _yardMin.Y + r || s.Y > _yardMax.Y - r)
                continue;
            var hover = false;
            var hit = false;
            if (!held)
            {
                ImGui.SetCursorScreenPos(new float2(s.X - r, s.Y - r));
                ImGui.PushID(i);
                hit = ImGui.InvisibleButton("##sdpin"u8, new float2(2 * r, 2 * r));
                hover = ImGui.IsItemHovered();
                ImGui.PopID();
            }
            var col = Sd8(err ? SdBad : SdAmber);
            ImDrawListExtensions.AddCircleFilled(dl, in s, r + 1.5f * _scale, new ImColor8(14, 19, 23, 220), 16);
            ImDrawListExtensions.AddCircleFilled(dl, in s, hover ? r + 1 * _scale : r, col, 16);
            var ts = ImGui.CalcTextSize("!"u8);
            var tp = new float2(s.X - ts.X * 0.5f, s.Y - ts.Y * 0.5f);
            ImDrawListExtensions.AddText(dl, in tp, new ImColor8(20, 24, 28, 255), "!");
            if (hover)
                ImGuiSafe.SetTooltip(text + "\nClick to pick it.");
            if (hit)
                PickWhat(what, "");
        }
        ImGui.SetCursorScreenPos(_yardMin);
    }

    /// <summary>A tab's count of problems, as a small badge on its button's corner (red with an error among them).</summary>
    private void TabBadge(int tab)
    {
        if (tab < 0)
            return;
        EnsurePins();
        var n = _tabIssues[tab];
        if (n == 0)
            return;
        var s = SdCounts[Math.Min(n, SdCounts.Length - 1)];
        var mx = ImGui.GetItemRectMax();
        var mn = ImGui.GetItemRectMin();
        var ts = ImGui.CalcTextSize(s);
        var rr = MathF.Max(ts.X, ts.Y) * 0.5f + 2 * _scale;
        var c = new float2(mx.X + rr * 0.6f, mn.Y + 2 * _scale); // (clear of the tab's last letter: PC look, UI review step 2)
        var dl = ImGui.GetWindowDrawList();
        ImDrawListExtensions.AddCircleFilled(dl, in c, rr, Sd8(_tabErrs[tab] > 0 ? SdBad : SdAmber), 16);
        var tp = new float2(c.X - ts.X * 0.5f, c.Y - ts.Y * 0.5f);
        ImDrawListExtensions.AddText(dl, in tp, new ImColor8(20, 24, 28, 255), s);
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip(_tabErrs[tab] > 0 ? $"{_tabErrs[tab]} to fix, {n - _tabErrs[tab]} to look at in this tab" : $"{n} to look at in this tab");
    }

    /// <summary>A problem of the whole ship: the place it is fixed by hand (Issue.Jump).</summary>
    private void JumpTo(string jump)
    {
        var c = jump.IndexOf(':');
        if (c <= 0)
            return;
        var (how, arg) = (jump[..c], jump[(c + 1)..]);
        if (how == "tab")
        {
            // (a first-run step: DesignHelp.FirstRun)
            if (arg == "inside")
            {
                if (!InsideTab)
                    SetInsideView(_insideLast);
            }
            else
                SetMode(arg);
            return;
        }
        if (how == "room")
        {
            if (!InsideTab || _roomView != null)
                SetInsideView("cutaway");
            _roomKind = arg;
            _drawing = true;
            _sdTip = $"Drag on the deck to draw a {arg}. Esc stops.";
            return;
        }
        var group = how == "group" ? arg : Str(KindOf(arg), "group");
        if (how == "kind" && PieceInside(Str(KindOf(arg), "socket")))
        {
            if (!Plan || _roomView != null)
                SetInsideView("cutaway"); // (Fit out is in Cutaway and Top)
            _sdTip = $"Drag a {arg} from Fit out onto a room's floor.";
        }
        else
        {
            if (_sdMode != "pieces" || _roomView != null)
                SetMode("pieces");
            _sdTip = how == "kind" ? $"Drag a {arg} onto the hull." : $"Drag one of the {GroupTitle(group).ToLowerInvariant()} onto the hull.";
        }
        if (group.Length > 0)
            _palCat = group;
    }
}
