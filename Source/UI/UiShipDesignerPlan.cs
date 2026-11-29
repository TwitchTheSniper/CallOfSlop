using System.Numerics;
using System.Text.Json;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Ship Designer's Plan tab (Karl, 2026-11-28): the ship seen straight down on one deck, with everything over that deck's ceilings cut
/// away, the hull too, and the deck's rooms drawn whole (their walls, floors and interiors, as Room view draws one room). An orthographic
/// camera with its own pan and zoom: no orbit. The page's Plan tab is the same (tools/ship-designer/wwwroot/index.html, planCtl).
/// The model says which rooms and where the cut is (<c>DesignScene.PlanOf</c>, the scene's "plan").
/// </summary>
public sealed partial class Ui
{
    private Vector3 _planTarget;
    private float _planHalf = 20; // half the view's height, metres
    private bool _planPan, _planGrid = true, _planLabels = true, _planHull = true;

    /// <summary>The Plan tab is open (and not left for a room's Room view).</summary>
    private bool Plan => _sdMode == "plan" && _roomView == null;

    /// <summary>The deck's up (a stacked design's floors face the bow: up is -z) and the screen's up (the bow; stacked, the dorsal side).</summary>
    private Vector3 PlanUp => Stacked ? -Vector3.UnitZ : Vector3.UnitY;
    private Vector3 PlanScreenUp => Stacked ? Vector3.UnitY : -Vector3.UnitZ;
    private Vector3 PlanEye => _planTarget + PlanUp * 400;

    private void PlanCamera(float aspect)
    {
        _sdView = Matrix4x4.CreateLookAt(PlanEye, _planTarget, PlanScreenUp);
        _sdProj = Matrix4x4.CreateOrthographic(2 * _planHalf * aspect, 2 * _planHalf, 0.5f, 1000f);
    }

    /// <summary>The cut as the renderer's plane (n.p + d below 0 is cut): what is over the deck's floor plus the scene's cut height goes.</summary>
    private Vector4? PlanCutPlane()
    {
        var p = Get(S, "plan");
        if (!Has(S, "plan"))
            return null;
        var fl = D(p, "floor");
        var cut = D(p, "cut");
        return Stacked ? new Vector4(0, 0, 1, (float)-(fl - cut)) : new Vector4(0, -1, 0, (float)(fl + cut));
    }

    /// <summary>--sd-do's deck: the deck shown in Interior or Plan.</summary>
    public void ShipDesignerTestDeck(int i) => SetPlanDeck(i);

    /// <summary>Plan view's deck: the model sends that deck's rooms whole; the camera keeps its place.</summary>
    private void SetPlanDeck(int i)
    {
        if (i < 0 || i >= Arr(S, "decks").Count())
            return;
        _sdDeck = i;
        if (Plan)
            ViewCmd();
        else
            Rebuild();
    }

    /// <summary>The next deck up (dir 1) or down from the one shown, by floor (on a stacked design, fore and aft).</summary>
    private int NextDeck(int dir)
    {
        var decks = Arr(S, "decks").ToList();
        var order = Enumerable.Range(0, decks.Count).OrderBy(j => D(decks[j], "floor") * (Stacked ? -1 : 1)).ToList();
        var at = order.IndexOf(_sdDeck);
        return order.Count == 0 ? 0 : order[Math.Clamp(at + dir, 0, order.Count - 1)];
    }

    /// <summary>The camera onto the deck's rooms (else the whole ship), from straight above.</summary>
    private void FramePlan()
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        var shown = Has(S, "plan") ? Arr(Get(S, "plan"), "rooms").Select(x => x.GetInt32()).ToHashSet() : [];
        foreach (var r in Arr(S, "rooms"))
        {
            if (!shown.Contains(I(r, "id")))
                continue;
            var b = Nums(Get(r, "box"));
            if (b.Length < 6)
                continue;
            lo = Vector3.Min(lo, new Vector3((float)b[0], (float)b[2], (float)b[4]));
            hi = Vector3.Max(hi, new Vector3((float)b[1], (float)b[3], (float)b[5]));
        }
        if (lo.X > hi.X)
            foreach (var o in _sdObjs)
                if (o.Pick?.Type == "hull" && o.Geo.Count > 0)
                {
                    lo = Vector3.Min(lo, o.Geo.Min + o.Pos);
                    hi = Vector3.Max(hi, o.Geo.Max + o.Pos);
                }
        if (lo.X > hi.X)
            return;
        var c = (lo + hi) / 2;
        var sz = hi - lo;
        var fl = Has(S, "plan") ? (float)D(Get(S, "plan"), "floor") : c.Y;
        // (the room boxes' second axis is the plan's along axis: z, or y on a stacked design)
        _planTarget = Stacked ? new Vector3(c.X, c.Y, fl) : new Vector3(c.X, fl, c.Z);
        var aspect = MathF.Max(1, _yardMax.X - _yardMin.X) / MathF.Max(1, _yardMax.Y - _yardMin.Y);
        var along = Stacked ? sz.Y : sz.Z;
        _planHalf = Math.Clamp(MathF.Max(along / 2, sz.X / 2 / aspect) * 1.12f, 3, 150);
    }

    /// <summary>A screen move in pixels as a move of the view over the deck.</summary>
    private void PlanShift(float2 d)
    {
        var per = 2 * _planHalf / MathF.Max(1, _yardMax.Y - _yardMin.Y);
        var right = new Vector3(_sdView.M11, _sdView.M21, _sdView.M31);
        var up = new Vector3(_sdView.M12, _sdView.M22, _sdView.M32);
        _planTarget += (-d.X * right + d.Y * up) * per;
    }

    /// <summary>The mouse in the Plan tab: a click picks what is under it, a left drag on nothing or any right or middle drag pans, the wheel zooms on the pointer.</summary>
    private void PlanMouse(ImGuiIOPtr io, float2 mouse, bool free)
    {
        if (free)
        {
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !PlanPick(mouse))
                _planPan = true;
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Middle) || ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                _planPan = true;
            if (io.MouseWheel != 0)
            {
                // The deck point under the pointer stays under it.
                float w = MathF.Max(1, _yardMax.X - _yardMin.X), h = MathF.Max(1, _yardMax.Y - _yardMin.Y);
                var nx = (mouse.X - _yardMin.X) / w * 2 - 1;
                var ny = -((mouse.Y - _yardMin.Y) / h * 2 - 1);
                var h0 = _planHalf;
                var h1 = Math.Clamp(h0 * MathF.Exp(-io.MouseWheel * 0.12f), 2, 150);
                var right = new Vector3(_sdView.M11, _sdView.M21, _sdView.M31);
                var up = new Vector3(_sdView.M12, _sdView.M22, _sdView.M32);
                _planTarget += right * (nx * w / h * (h0 - h1)) + up * (ny * (h0 - h1));
                _planHalf = h1;
            }
        }
        if (_planPan)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseDown(ImGuiMouseButton.Middle) || ImGui.IsMouseDown(ImGuiMouseButton.Right))
                PlanShift(io.MouseDelta);
            else
                _planPan = false;
        }
    }

    /// <summary>A click in the plan: a piece over a riser over a room (what is cut away is not picked). False when it hit nothing.</summary>
    private bool PlanPick(float2 m)
    {
        foreach (var h in CastAt(m))
            if (h.O.Pick is { Type: "piece" or "riser" or "passage" or "room" } p)
            {
                Select(p.Type, p.Id);
                return true;
            }
        if (_selKind != null)
            Select(null, 0);
        return false;
    }

    /// <summary>Plan view's metre grid over the deck (faint, over everything, at the cut), every fifth line brighter.</summary>
    private void DrawPlanGrid()
    {
        if (!_planGrid || !Has(S, "plan"))
            return;
        var p = Get(S, "plan");
        var shown = Arr(p, "rooms").Select(x => x.GetInt32()).ToHashSet();
        double x0 = double.MaxValue, x1 = double.MinValue, l0 = double.MaxValue, l1 = double.MinValue;
        var al = Stacked ? 2 : 4;
        foreach (var r in Arr(S, "rooms"))
        {
            if (!shown.Contains(I(r, "id")))
                continue;
            var b = Nums(Get(r, "box"));
            if (b.Length < 6)
                continue;
            (x0, x1, l0, l1) = (Math.Min(x0, b[0]), Math.Max(x1, b[1]), Math.Min(l0, b[al]), Math.Max(l1, b[al + 1]));
        }
        if (x0 > x1)
            return;
        var fl = D(p, "floor");
        var cut = D(p, "cut");
        Vector3 P(int x, int l) => Stacked ? new Vector3(x, l, (float)(fl - cut + 0.01)) : new Vector3(x, (float)(fl + cut - 0.01), l);
        int ix0 = (int)Math.Floor(x0) - 2, ix1 = (int)Math.Ceiling(x1) + 2, il0 = (int)Math.Floor(l0) - 2, il1 = (int)Math.Ceiling(l1) + 2;
        var fine = new GB { Lines = true };
        var bold = new GB { Lines = true };
        for (var x = ix0; x <= ix1; x++)
            (x % 5 != 0 ? fine : bold).Seg(P(x, il0), P(x, il1));
        for (var l = il0; l <= il1; l++)
            (l % 5 != 0 ? fine : bold).Seg(P(ix0, l), P(ix1, l));
        Add(fine, new Mat(0xcfe3f2, Alpha: 0.1f, Transparent: true, DepthWrite: false, DepthTest: false, Unlit: true, Order: 8));
        Add(bold, new Mat(0xcfe3f2, Alpha: 0.22f, Transparent: true, DepthWrite: false, DepthTest: false, Unlit: true, Order: 8));
    }

    /// <summary>Plan view's room labels: each of the deck's own rooms' name and size at its middle.</summary>
    private void PlanLabels(ImDrawListPtr dl)
    {
        if (!_planLabels || !Plan || !Has(S, "plan"))
            return;
        var p = Get(S, "plan");
        var deck = I(p, "deck");
        var fl = (float)D(p, "floor");
        var shown = Arr(p, "rooms").Select(x => x.GetInt32()).ToHashSet();
        foreach (var r in Arr(S, "rooms"))
        {
            if (!shown.Contains(I(r, "id")) || I(r, "deck") != deck)
                continue;
            var b = Nums(Get(r, "box"));
            if (b.Length < 6)
                continue;
            var at = Stacked ? new Vector3((float)(b[0] + b[1]) / 2, (float)(b[2] + b[3]) / 2, fl) : new Vector3((float)(b[0] + b[1]) / 2, fl, (float)(b[4] + b[5]) / 2);
            if (ToScreen(at) is not { } s)
                continue;
            var name = RoomName(r);
            var size = $"{Fmt(b[1] - b[0])} x {Fmt(Stacked ? b[3] - b[2] : b[5] - b[4])} m";
            var ns = ImGui.CalcTextSize(name);
            var ss = ImGui.CalcTextSize(size);
            var w = MathF.Max(ns.X, ss.X);
            var t0 = s - new float2(w / 2 + 6 * _scale, ns.Y + 3 * _scale);
            var t1 = s + new float2(w / 2 + 6 * _scale, ss.Y + 3 * _scale);
            ImDrawListExtensions.AddRectFilled(dl, in t0, in t1, new ImColor8(20, 28, 34, 184), 3 * _scale, default);
            var np = new float2(s.X - ns.X / 2, s.Y - ns.Y - 1 * _scale);
            var sp = new float2(s.X - ss.X / 2, s.Y + 1 * _scale);
            ImDrawListExtensions.AddText(dl, in np, new ImColor8(242, 245, 247, 255), name);
            ImDrawListExtensions.AddText(dl, in sp, new ImColor8(180, 192, 200, 255), size);
        }
    }

    /// <summary>The Plan tab's left panel: the deck picker, what is drawn over it, and the deck's rooms to pick.</summary>
    private void PlanLeftPanel()
    {
        var decks = Arr(S, "decks").ToList();
        var hulls = Arr(S, "hulls").ToList();
        H2("Decks");
        EndRow();
        for (var i = 0; i < decks.Count; i++)
        {
            var dh = I(decks[i], "hull");
            if (WrapButton($"Deck {i + 1}{(dh != 0 ? $" ({Str(ById(hulls, dh), "name")})" : "")}##sdpdk{i}", i == _sdDeck))
                SetPlanDeck(i);
        }
        EndRow();
        if (decks.Count == 0)
            Hint("No decks yet: add one in Interior.");
        else
        {
            if (ImGui.Button(Stacked ? "Deck aft##sdpdn" : "Deck below##sdpdn"))
                SetPlanDeck(NextDeck(-1));
            Row();
            if (ImGui.Button(Stacked ? "Deck fore##sdpup" : "Deck above##sdpup"))
                SetPlanDeck(NextDeck(1));
        }
        Hint("Page Up and Page Down change deck. Everything over the deck's ceilings is cut away, the hull too.");
        ImGui.Separator();
        H2("Show");
        Checkbox("Metre grid##sdpgrid", _planGrid, v => { _planGrid = v; Rebuild(); });
        Checkbox("Room names and sizes##sdplab", _planLabels, v => _planLabels = v);
        Checkbox("Hull##sdphull", _planHull, v => { _planHull = v; Rebuild(); });
        Checkbox("Person for scale##sdppers", _vPerson, v => { _vPerson = v; Rebuild(); });
        if (ImGui.Button("Fit the deck##sdpfit"u8))
            FramePlan();
        ImGui.Separator();
        var shown = Has(S, "plan") ? Arr(Get(S, "plan"), "rooms").Select(x => x.GetInt32()).ToHashSet() : [];
        var mine = Arr(S, "rooms").Where(r => shown.Contains(I(r, "id"))).ToList();
        H2("Rooms on this deck", $"{mine.Count}");
        foreach (var r in mine)
            if (OnButton($"{RoomName(r)}{(I(r, "deck") != _sdDeck ? $" (from deck {I(r, "deck") + 1})" : "")}##sdpr{I(r, "id")}", _selKind == "room" && _selId == I(r, "id")))
                Select("room", I(r, "id"));
    }
}
