using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Ship Designer's right-click menu (Karl, 2026-11-30): a right click with no drag on a room, piece, door, ladder, window, hull body
/// or empty space picks it and opens the actions that fit it; a right drag still pans as before. What the menu holds comes from the
/// shared library (ShipDesigner/DesignMenu.cs), as the web page's does; this file picks what is under the pointer, draws the popup and
/// runs the editor-side actions (the clipboard, undo, Room view, picking a room, placing a door or a ladder).
/// </summary>
public sealed partial class Ui
{
    private float2 _rcFrom;
    private bool _rcArmed, _sdMenuOpen, _sdMenuShown, _sdMenuClose;
    private string _sdMenuKind = "";
    private int _sdMenuId;
    private JsonElement[] _sdMenu = [];

    /// <summary>A right press in the yard arms the menu; moving past a few pixels (a pan) disarms it; letting go armed opens it.</summary>
    private void MenuMouse(float2 mouse, bool free)
    {
        if (free && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
        {
            _rcFrom = mouse;
            _rcArmed = true;
        }
        if (!_rcArmed)
            return;
        if (float2.Distance(mouse, _rcFrom) > 5 * _scale)
            _rcArmed = false;
        else if (!ImGui.IsMouseDown(ImGuiMouseButton.Right))
        {
            _rcArmed = false;
            OpenMenu(_rcFrom);
        }
    }

    /// <summary>What a right click at m is on, by the tab (as a left click picks), and the world point it is at.</summary>
    private (string Kind, int Id, Vector3? At) MenuPick(float2 m)
    {
        if (_sdMode == "slice")
            return ("", 0, null);
        var hits = CastAt(m);
        Hit? By(params string[] t) => hits.Cast<Hit?>().FirstOrDefault(x => t.Contains(x!.Value.O.Pick?.Type));
        (string, int, Vector3?) Of(Hit h) => h.O.Pick!.Type == "hull" ? ("hull", h.O.Pick.Hull, h.Point) : (h.O.Pick.Type, h.O.Pick.Id, h.Point);
        Vector3? Floor()
        {
            if (DeckPoint(m) is not { } dp)
                return null;
            var f = (float)D(Arr(S, "decks").ElementAtOrDefault(_sdDeck), "floor");
            return Stacked ? new Vector3((float)dp.X, (float)dp.Z, f) : new Vector3((float)dp.X, f, (float)dp.Z);
        }
        if (_sdMode == "hull")
        {
            var hh = By("hull");
            if (By("join") is { } j && (hh == null || j.T <= hh.Value.T))
                return Of(j);
            if (By("wrapwin") is { } w && (hh == null || w.T <= hh.Value.T + 0.05f))
                return Of(w);
            return hh is { } h ? Of(h) : ("", 0, null);
        }
        if (_sdMode == "pieces")
        {
            var top = hits.Count > 0 ? hits[0] : (Hit?)null;
            if (By("piece") is { } p && (top == null || top.Value.O == p.O || top.Value.T + 0.01f >= p.T))
                return Of(p);
            return By("hull") is { } h ? Of(h) : ("", 0, null);
        }
        // Interior and Plan: doors, ladders and pieces win over the rooms round them (a room's walls are in front of them from most angles).
        if ((By("door") ?? By("riser") ?? By("piece") ?? By("passage")) is { } s)
            return Of(s);
        if (By("room") is { } r)
            return (r.O.Pick!.Type, r.O.Pick.Id, Plan ? Floor() ?? r.Point : r.Point);
        return ("", 0, Floor());
    }

    private void OpenMenu(float2 m)
    {
        var (kind, id, at) = MenuPick(m);
        if (kind.Length > 0 && (kind != _selKind || id != _selId))
            Select(kind, id);
        var q = new JsonObject { ["kind"] = kind, ["id"] = id, ["deck"] = _sdDeck };
        if (at is { } a)
            (q["x"], q["y"], q["z"]) = (a.X, a.Y, a.Z);
        (_sdMenuKind, _sdMenuId) = (kind, id);
        using var doc = JsonDocument.Parse(_sd!.Menu(q.ToJsonString()));
        _sdMenu = doc.RootElement.EnumerateArray().Select(e => e.Clone()).Where(MenuCan).ToArray();
        _sdMenuOpen = _sdMenu.Any(e => Has(e, "label"));
    }

    /// <summary>An editor-side action this editor can do now (Paste with nothing copied, Undo with nothing to undo, are left out).</summary>
    private bool MenuCan(JsonElement e) => Str(e, "act") switch
    {
        "paste" => _clip != null,
        "undo" => _canUndo,
        "redo" => _canRedo,
        "pasteStyle" => _styleFrom != 0 && _styleFrom != _sdMenuId && Found(ById(Arr(S, "hulls"), _styleFrom)),
        _ => true,
    };

    /// <summary>The popup, drawn in the designer's window each frame (it closes on a click outside it, Esc, or a pick).</summary>
    private void DrawSdMenu()
    {
        if (_sdMenuOpen)
        {
            ImGui.OpenPopup("##sdmenu"u8);
            _sdMenuOpen = false;
        }
        _sdMenuShown = ImGui.BeginPopup("##sdmenu"u8);
        if (!_sdMenuShown)
        {
            _sdMenuClose = false;
            return;
        }
        if (_sdMenuClose)
        {
            _sdMenuClose = false;
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            _sdMenuShown = false;
            return;
        }
        JsonElement? run = null;
        var lastSep = true;
        for (var n = 0; n < _sdMenu.Length; n++)
        {
            var e = _sdMenu[n];
            if (Has(e, "title"))
            {
                ImGuiSafe.TextColored(SdAmber, Str(e, "title"));
                ImGui.Separator();
                lastSep = true;
                continue;
            }
            if (Has(e, "sep"))
            {
                if (!lastSep)
                    ImGui.Separator();
                lastSep = true;
                continue;
            }
            lastSep = false;
            if (ImGui.Selectable($"{Str(e, "label").Replace("#", "")}##sdm{n}"))
                run = e;
            if (Has(e, "tip") && ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip(Str(e, "tip"));
        }
        if (run != null)
        {
            ImGui.CloseCurrentPopup();
            _sdMenuShown = false;
        }
        ImGui.EndPopup();
        if (run is { } go)
            RunMenu(go);
    }

    private void RunMenu(JsonElement e)
    {
        var kind = _sdMenuKind;
        var id = _sdMenuId;
        if (Has(e, "op"))
        {
            var op = JsonNode.Parse(Get(e, "op").GetRawText())!.AsObject();
            var a = Cmd(op);
            if (Str(a, "error") is { Length: > 0 } err)
            {
                Toast(err);
                return;
            }
            if (Str(e, "after") == "deselect")
                Select(null, 0);
            else if (Str(e, "select") is { Length: > 0 } sk && I(a, "id") is var nid and > 0)
                Select(sk, nid);
            return;
        }
        switch (Str(e, "act"))
        {
            case "copy":
                _clip = (kind, id, false);
                Toast("Copied. Ctrl+V or right-click > Paste puts a copy beside it.", true);
                break;
            case "cut":
                Select(kind, id, false);
                ClipSel(true);
                break;
            case "paste":
                Paste();
                break;
            case "duplicate":
                _clip = (kind, id, false);
                Paste();
                break;
            case "undo":
                if (_canUndo)
                    Take(_sd!.Undo());
                break;
            case "redo":
                if (_canRedo)
                    Take(_sd!.Redo());
                break;
            case "frame":
                if (Plan)
                    FramePlan();
                else
                    FrameShip();
                break;
            case "roomView":
                EnterRoomView(id);
                break;
            case "pickRoom":
                if (_sdMode != "pieces")
                    SetMode("pieces");
                Select("piece", id, false);
                _pickRoomFor = id;
                Rebuild();
                _sdTip = "Click the room it opens into (the rooms show through the hull).";
                break;
            case "door":
            {
                var r = ById(Arr(S, "rooms"), id);
                if (!Plan)
                    SetInsideView("cutaway"); // (a door is placed on the deck's plan)
                if (Found(r) && I(r, "deck") != _sdDeck)
                    SetPlanDeck(I(r, "deck"));
                Select("room", id);
                _placingRiser = null;
                _doorKind = "Door";
                _doorFrom = id;
                _sdTip = $"Click the room the door from {(Found(r) ? RoomName(r) : "this room")} opens into.";
                break;
            }
            case "riser":
            {
                var r = ById(Arr(S, "rooms"), id);
                if (!Found(r))
                    break;
                if (!InsideTab || _roomView != null)
                    SetInsideView(_insideLast);
                var k = Str(e, "kind");
                var dir = I(e, "dir");
                _doorFrom = 0;
                _placingRiser = (k, dir, id);
                _sdDeck = I(r, "deck");
                Select("room", id);
                _sdTip = $"Click where in {RoomName(r)} the {k.ToLowerInvariant()} goes (it reaches the room {(dir < 0 ? "below" : "above")}).";
                break;
            }
            case "copyStyle":
                _styleFrom = id;
                Toast("Its settings are copied: right-click another body > Paste settings.", true);
                break;
            case "pasteStyle":
                if (_styleFrom != 0 && Str(Cmd(C("pasteHullStyle", ("hull", id), ("from", _styleFrom))), "error") is { Length: > 0 } serr)
                    Toast(serr);
                break;
        }
    }
}
