using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    private bool _planPan, _planGrid = true, _planLabels = true, _planHull = true, _planSnap = true;

    /// <summary>A seat or interior piece being dragged over the floor: its id, and where it was grabbed from its standing point.</summary>
    private (int Id, Vector3 Grab, float2 From, bool Moved)? _planDrag;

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
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !PlanPick(mouse, io.KeyShift))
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
        if (_planDrag is { } pd)
        {
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                if (!pd.Moved && float2.Distance(mouse, pd.From) > 4)
                    _planDrag = pd = pd with { Moved = true };
                if (pd.Moved && PlanFloorPoint(mouse) is { } at)
                {
                    // The piece follows the pointer over the floor, kept where it was grabbed; off every room it stays where it was.
                    var p = PlanSnap(at - pd.Grab);
                    var room = PlanRoomAt(p);
                    // (a Hull window goes on the outside wall nearest the pointer in the room under it, its glass on the hull: placeWindow)
                    var win = Str(ById(Arr(S, "pieces"), pd.Id), "socket") == "window";
                    if (Found(room))
                        DragCmd(new JsonObject { ["op"] = win ? "placeWindow" : "moveInside", ["preview"] = true, ["light"] = true, ["id"] = pd.Id, ["room"] = I(room, "id"), ["x"] = p.X, ["y"] = p.Y, ["z"] = p.Z });
                    _sdTip = !Found(room) ? "Not over a room on this deck." : win ? $"By {RoomName(room)}'s outside wall." : $"In {RoomName(room)}. R turns it 90 degrees (Shift+R 15).";
                }
            }
            else
            {
                _planDrag = null;
                Flush();
                if (pd.Moved)
                    Take(_sd!.Scene());
                _sdTip = SdTips[_sdMode];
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

    /// <summary>
    /// A click in the plan: placing a ladder or a door goes on as in Connectors, a door is dragged along its wall, a piece over a riser over a
    /// room is picked (what is cut away is not), a room is moved or sized as in Interior, and Shift on nothing draws a room. False when it hit
    /// nothing and the press pans.
    /// </summary>
    private bool PlanPick(float2 m, bool shift)
    {
        var hits = CastAt(m);
        var first = hits.FirstOrDefault(h => h.O.Pick?.Type is "piece" or "riser" or "passage" or "room" or "door");
        if (_placingRiser != null || _doorFrom != 0 || first.O?.Pick?.Type == "door")
        {
            PointerDown(m, shift);
            return true;
        }
        if (first.O?.Pick is { Type: "room" } && !shift)
        {
            RoomGrab(first, m);
            return true;
        }
        if (first.O is null && shift)
        {
            RoomDraw(m);
            return true;
        }
        foreach (var h in hits)
            if (h.O.Pick is { Type: "piece" or "riser" or "passage" } p)
            {
                Select(p.Type, p.Id);
                // A seat or an interior piece is dragged over the floor (its own point on it: Piece.At).
                var pc = p.Type == "piece" ? ById(Arr(S, "pieces"), p.Id) : default;
                if (Found(pc) && Str(pc, "socket") == "seat" && PlanFloorPoint(m) is { } at)
                {
                    var o = Nums(Get(pc, "at"));
                    _planDrag = (p.Id, at - new Vector3((float)o[0], (float)o[1], (float)o[2]), m, false);
                    _dragFirst = true;
                }
                else if (Found(pc) && Str(pc, "socket") == "window" && PlanFloorPoint(m) is not null)
                {
                    _planDrag = (p.Id, Vector3.Zero, m, false); // (a Hull window follows the pointer to the outside wall nearest it)
                    _dragFirst = true;
                }
                return true;
            }
        if (_selKind != null)
            Select(null, 0);
        return false;
    }

    /// <summary>Plan view's floor point under the pointer: on the shown deck's floor plane (world), or null.</summary>
    private Vector3? PlanFloorPoint(float2 m)
    {
        if (!Has(S, "plan"))
            return null;
        var fl = (float)D(Get(S, "plan"), "floor");
        var (o, d) = RayAt(m);
        var n = PlanUp;
        var dn = Vector3.Dot(d, n);
        if (MathF.Abs(dn) < 1e-5f)
            return null;
        var t = ((Stacked ? -fl : fl) - Vector3.Dot(o, n)) / dn; // (stacked: the plane z = fl, its normal -z)
        return o + d * t;
    }

    /// <summary>Snapped to 25 cm across and along (the panel's Snap box); the floor's own height kept.</summary>
    private Vector3 PlanSnap(Vector3 p)
    {
        if (!_planSnap)
            return p;
        static float Q(float v) => MathF.Round(v * 4) / 4;
        return Stacked ? new Vector3(Q(p.X), Q(p.Y), p.Z) : new Vector3(Q(p.X), p.Y, Q(p.Z));
    }

    /// <summary>The deck's shown room a floor point is in (its plan box), the smallest when they overlap; default when none.</summary>
    private JsonElement PlanRoomAt(Vector3 p)
    {
        var shown = Has(S, "plan") ? Arr(Get(S, "plan"), "rooms").Select(x => x.GetInt32()).ToHashSet() : [];
        JsonElement best = default;
        var area = double.MaxValue;
        var l = Stacked ? p.Y : p.Z;
        foreach (var r in Arr(S, "rooms"))
        {
            if (!shown.Contains(I(r, "id")))
                continue;
            var b = Nums(Get(r, "box"));
            if (b.Length < 6)
                continue;
            double l0 = Stacked ? b[2] : b[4], l1 = Stacked ? b[3] : b[5];
            if (p.X < b[0] || p.X > b[1] || l < l0 || l > l1)
                continue;
            var a = (b[1] - b[0]) * (l1 - l0);
            if (a < area)
                (best, area) = (r, a);
        }
        return best;
    }

    /// <summary>The palette's piece dragged over the plan: put on the floor of the room under the pointer, then moved with it; let go off every
    /// room and it is taken back (PaletteDrop).</summary>
    private void PlanPaletteMove(float2 m)
    {
        var pd = _paletteDrag!;
        if (pd.Kind is ShipDesigner.DesignWindowPieces.Kind or ShipDesigner.DesignWindowPieces.Interior)
        {
            PlanWindowMove(m, pd);
            return;
        }
        var at = PlanFloorPoint(m) is { } fp ? PlanSnap(fp) : (Vector3?)null;
        var room = at is { } a0 ? PlanRoomAt(a0) : default;
        if (at is not { } p || !Found(room))
        {
            pd.Off = true;
            _sdTip = pd.Id != 0 ? "Release here to leave it off." : $"Drag the {pd.Kind} onto a room's floor.";
            return;
        }
        pd.Off = false;
        _sdTip = $"In {RoomName(room)}. Release to put it here.";
        if (pd.Id == 0)
        {
            var a = Cmd(new JsonObject { ["op"] = "placeInside", ["preview"] = true, ["light"] = true, ["kind"] = pd.Kind, ["room"] = I(room, "id"), ["size"] = _pieceSize, ["x"] = p.X, ["y"] = p.Y, ["z"] = p.Z });
            if (Str(a, "error").Length > 0)
            {
                Toast(Str(a, "error"));
                _paletteDrag = null;
                return;
            }
            pd.Id = I(a, "id");
            _dragFirst = false;
            Select("piece", pd.Id, false);
        }
        else
            DragCmd(new JsonObject { ["op"] = "moveInside", ["preview"] = true, ["light"] = true, ["id"] = pd.Id, ["room"] = I(room, "id"), ["x"] = p.X, ["y"] = p.Y, ["z"] = p.Z });
    }

    /// <summary>
    /// A window from the palette dragged over the plan (Karl, 2026-11-29): a Hull window goes on the outside wall of the room under the
    /// pointer nearest it, its glass on the hull straight out (placeWindow); an Interior window in the wall two rooms share nearest the
    /// pointer (placeInteriorWindow). Each follows the pointer; where it can't go the tip says why, and let go there it is taken back.
    /// </summary>
    private void PlanWindowMove(float2 m, PaletteDrag pd)
    {
        if (PlanFloorPoint(m) is not { } p || !Has(S, "plan"))
        {
            pd.Off = true;
            _sdTip = pd.Id != 0 ? "Release here to leave it off." : $"Drag the {pd.Kind} onto the plan.";
            return;
        }
        var hull = pd.Kind == ShipDesigner.DesignWindowPieces.Kind;
        var room = PlanRoomAt(p);
        if (hull && !Found(room))
        {
            pd.Off = true;
            _sdTip = "Over a room, by the outside wall the window goes on.";
            return;
        }
        var op = new JsonObject
        {
            ["op"] = hull ? "placeWindow" : "placeInteriorWindow", ["preview"] = true, ["light"] = true, ["id"] = pd.Id,
            ["deck"] = I(Get(S, "plan"), "deck"), ["x"] = p.X, ["y"] = p.Y, ["z"] = p.Z,
        };
        if (hull)
            op["room"] = I(room, "id");
        pd.Off = false;
        pd.Door = !hull;
        _sdTip = hull ? $"By {RoomName(room)}'s outside wall. Release to put it there." : "By a wall two rooms share. Release to put it there.";
        if (pd.Id != 0)
        {
            DragCmd(op); // (a spot it can't go leaves it where it last went)
            return;
        }
        var a = Cmd(op);
        if (Str(a, "error").Length > 0)
        {
            _sdTip = Str(a, "error") + ".";
            return; // (tried again as the pointer moves)
        }
        pd.Id = I(a, "id");
        _dragFirst = false;
        Select(hull ? "piece" : "door", pd.Id, false);
    }

    /// <summary>R turns the picked seat or interior piece a quarter (Shift+R: 15 degrees) about the floor's normal.</summary>
    private void PlanTurn(double step)
    {
        var p = _selKind == "piece" ? ById(Arr(S, "pieces"), _selId) : default;
        if (!Found(p) || Str(p, "socket") != "seat")
            return;
        Cmd(new JsonObject { ["op"] = "setPiece", ["id"] = _selId, ["turn"] = ((D(p, "turn") + step) % 360 + 360) % 360 });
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
            // The checks on the plan: a room that fails them edged red, one not reached from a way aboard amber.
            if (!B(r, "ok", true) || !B(r, "reached", true))
                dl.AddRect(t0, t1, !B(r, "ok", true) ? Hex8(0xff6a50) : Hex8(0xffb02e), 3 * _scale, ImDrawFlags.None, 1.5f * _scale);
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
        // Rooms, ladders and lifts, as Interior and Connectors have them (Karl, 2026-11-28: "any features needed to make internal changes").
        ImGui.Separator();
        H2("Rooms");
        Hint("Shift+drag on the deck draws a room of the kind picked here. Drag a room to move it, or by an edge or a corner to size it. Pick a room for its walls, interior, doors and ladders on the right.");
        RoomKindButtons();
        H2("Ladders and lifts");
        foreach (var k in new[] { "Ladder", "Lift" })
        {
            var on = _placingRiser is { } pr && pr.Kind == k && pr.Room == 0;
            if (OnButton($"{k}##sdplr{k}", on))
            {
                _placingRiser = on ? null : (k, 1, 0);
                _sdTip = _placingRiser != null ? $"Click this deck where the {k.ToLowerInvariant()} goes: it runs to the deck above." : SdTips[_sdMode];
            }
            Row();
        }
        ImGui.NewLine();
        // The interior pieces (Karl, 2026-11-28): dragged onto a room's floor; a wall piece backs onto the wall nearest where it is let go.
        ImGui.Separator();
        H2("Interior pieces");
        Hint("Drag one onto a room's floor. Drag a placed one to move it, R turns it (Shift+R by 15 degrees), Delete takes it out, Ctrl+D copies it.");
        Checkbox("Snap to 25 cm##sdpsnap", _planSnap, v => _planSnap = v);
        Slider("Size to place", Math.Round(_pieceSize * 100), 25, 400, 5, "%", v => _pieceSize = v / 100, "pps");
        DesignThumbs.Want();
        PieceGallery(insideOnly: true);
    }
}
