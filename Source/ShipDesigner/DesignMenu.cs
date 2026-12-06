using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The right-click menu (Karl, 2026-11-30: "Add right click options to Ship Designer"): what fits the thing under the pointer, as one
/// list both editors draw (the page's menu and the game's ImGui popup), so they offer the same and in the same order. A click with no
/// drag opens it (a right drag still pans). Each entry is a title, a line between groups, an editor command (<c>op</c>, sent as it is,
/// one undo step) or an editor-side action (<c>act</c>: the clipboard, undo, Room view, picking a room, placing a door or a ladder),
/// which the editor drops when it can't do it (Paste with nothing copied). An <c>op</c> entry may say what to do after it: <c>after</c>
/// "deselect" (it deleted the pick) or <c>select</c> a kind (it made one: the answer's id). The Checks' fixes for the thing come last,
/// each as the Checks list's own Fix command.
/// </summary>
public static class DesignMenu
{
    /// <summary>
    /// The menu for <c>{kind, id, x, y, z, deck}</c>: kind is the pick ("piece", "room", "door", "riser", "passage", "join",
    /// "hull"; "" or null for empty space), id its id (a hull's for "hull"), x y z the world point clicked when there is one, deck the deck shown.
    /// </summary>
    public static string Json(ShipDesign d, string request)
    {
        var q = JsonNode.Parse(request) as JsonObject ?? [];
        var kind = (string?)q["kind"] ?? "";
        var id = (int?)q["id"] ?? 0;
        double[]? at = q["x"] is null ? null : [(double)q["x"]!, (double)q["y"]!, (double)q["z"]!];
        var deck = (int?)q["deck"] ?? 0;
        var m = new JsonArray();
        void Title(string t) => m.Add((JsonNode)new JsonObject { ["title"] = t });
        void Sep()
        {
            if (m.Count > 0 && m[^1] is JsonObject l && l["sep"] is null && l["title"] is null)
                m.Add((JsonNode)new JsonObject { ["sep"] = true });
        }
        void Act(string label, string act, params (string K, JsonNode? V)[] f)
        {
            var o = new JsonObject { ["label"] = label, ["act"] = act };
            foreach (var (k, v) in f)
                o[k] = v;
            m.Add((JsonNode)o);
        }
        void Op(string label, JsonObject op, string after = "", string select = "")
        {
            var o = new JsonObject { ["label"] = label, ["op"] = op };
            if (after.Length > 0) o["after"] = after;
            if (select.Length > 0) o["select"] = select;
            m.Add((JsonNode)o);
        }
        static JsonObject C(string op, params (string K, JsonNode? V)[] f)
        {
            var o = new JsonObject { ["op"] = op };
            foreach (var (k, v) in f)
                o[k] = v;
            return o;
        }
        void Clip(bool cut = true)
        {
            Act("Copy", "copy");
            if (cut)
                Act("Cut", "cut");
            Act("Paste", "paste");
            Act("Duplicate", "duplicate");
        }

        var what = "";
        switch (kind)
        {
            case "piece" when d.Pieces.Find(p => p.Id == id) is { } p:
            {
                what = $"piece:{p.Id}";
                var pk = PieceKinds.Find(p.Kind);
                Title(p.Kind);
                Clip();
                Sep();
                Op("Turn left 15 deg", C("setPiece", ("id", p.Id), ("turn", p.Turn - 15)));
                Op("Turn right 15 deg", C("setPiece", ("id", p.Id), ("turn", p.Turn + 15)));
                Op("Turn 90 deg", C("setPiece", ("id", p.Id), ("turn", p.Turn + 90)));
                if (p.At is null)
                {
                    Op(p.Mirror ? "Mirror on its body: off" : "Mirror on its body", C("setPiece", ("id", p.Id), ("mirror", !p.Mirror)));
                    if (d.Hull(p.Hull) is { Mirror: true })
                        Op(p.Pair ? "On both bodies of the pair: off" : "On both bodies of the pair", C("setPiece", ("id", p.Id), ("pair", !p.Pair)));
                    Op("Centre on the centreline", C("centrePiece", ("id", p.Id)));
                }
                var drive = pk?.Group == "Drives";
                var sock = pk?.Socket is { Length: > 0 } s && s is not ("interior" or "seat" or "window") && p.At is null;
                if (drive || sock)
                {
                    Sep();
                    Act("Pick its room", "pickRoom");
                    if (p.Room != 0)
                        Op("Use the nearest room", C("setPiece", ("id", p.Id), ("room", 0)));
                    if (sock && !DesignHangar.IsBay(p.Kind))
                        Op("Add a room behind it", C("autoRoom", ("id", p.Id)));
                }
                Sep();
                Op("Delete", C("delPiece", ("id", p.Id)), "deselect");
                break;
            }
            case "room" when d.RoomById(id) is { } r:
            {
                what = $"room:{r.Id}";
                Title($"{DesignScene.Name(r)}, deck {r.Deck + 1}");
                Clip();
                Sep();
                Act("Solo this room", "roomView");
                Op(r.ToHull ? "Out to the hull: off" : "Set out to the hull", C("setRoom", ("id", r.Id), ("toHull", !r.ToHull)));
                Sep();
                if (at is not null)
                {
                    var fl = d.Decks.ElementAtOrDefault(r.Deck)?.Floor ?? 0;
                    double[] f = d.Stacked ? [at[0], at[1], fl] : [at[0], fl, at[2]];
                    // Doors are pieces (Karl, 2026-12-02): put in the wall this room shares with another nearest the point, wherever in the room it is.
                    Op("Add a door here", C("placeInteriorDoor", ("kind", DesignDoors.Door), ("deck", r.Deck), ("room", r.Id), ("x", f[0]), ("y", f[1]), ("z", f[2])), select: "door");
                    Op("Add a sliding door here", C("placeInteriorDoor", ("kind", DesignDoors.SlidingDoor), ("deck", r.Deck), ("room", r.Id), ("x", f[0]), ("y", f[1]), ("z", f[2])), select: "door");
                    Op("Add a hull window here", C("placeWindow", ("room", r.Id), ("x", f[0]), ("y", f[1]), ("z", f[2])), select: "piece");
                    Op("Add an interior window here", C("placeInteriorWindow", ("deck", r.Deck), ("room", r.Id), ("x", f[0]), ("y", f[1]), ("z", f[2])), select: "door");
                }
                if (NextDeck(d, r.Deck, -1) >= 0)
                {
                    Act("Ladder down from here", "riser", ("kind", "Ladder"), ("dir", -1));
                    Act("Lift down from here", "riser", ("kind", "Lift"), ("dir", -1));
                }
                if (NextDeck(d, r.Deck, 1) >= 0)
                {
                    Act("Ladder up from here", "riser", ("kind", "Ladder"), ("dir", 1));
                    Act("Lift up from here", "riser", ("kind", "Lift"), ("dir", 1));
                }
                Sep();
                Op("Delete", C("delRoom", ("id", r.Id)), "deselect");
                break;
            }
            case "door" when d.Doors.Find(k => k.Id == id && k.Kind != "Wall") is { } k:
            {
                Title(k.Kind == "Window" ? "Interior window" : k.Style == DesignDoors.Hinged ? "Door" : "Sliding door");
                if (k.Kind == "Door")
                {
                    Op(k.Style == DesignDoors.Hinged ? "Make it slide" : "Make it hinged", C("setDoor", ("id", k.Id), ("style", k.Style == DesignDoors.Hinged ? DesignDoors.Sliding : DesignDoors.Hinged)));
                    if (k.Style == DesignDoors.Sliding)
                        Op(k.Leaves == 2 ? "One leaf" : "Two leaves", C("setDoor", ("id", k.Id), ("leaves", k.Leaves == 2 ? 1 : 2)));
                    Sep();
                }
                Op(k.Kind == "Window" ? "Delete" : "Remove door", C(k.Kind == "Window" ? "delDoor" : "noDoor", ("id", k.Id)), "deselect");
                break;
            }
            case "riser" when d.Risers.Find(k => k.Id == id) is { } k:
            {
                what = $"riser:{k.Id}";
                Title(k.Kind);
                Op("Delete", C("delRiser", ("id", k.Id)), "deselect");
                break;
            }
            case "passage" when d.Passages.Find(k => k.Id == id) is { } k:
            {
                what = $"passage:{k.Id}";
                Title("Passage");
                Op("Delete", C("delPassage", ("id", k.Id)), "deselect");
                break;
            }
            case "join" when d.JoinById(id) is { } j:
            {
                Title("Connection");
                Op("Delete", C("delJoin", ("id", j.Id)), "deselect");
                break;
            }
            case "hull" when d.Hull(id) is { } h:
            {
                what = $"hull:{h.Id}";
                Title(h.Name);
                Act("Copy", "copy");
                if (d.Hulls.Count > 1)
                    Act("Cut", "cut"); // (a ship keeps one body: as Delete)
                Act("Paste", "paste");
                Act("Duplicate", "duplicate");
                Sep();
                Act("Copy its settings", "copyStyle");
                Act("Paste settings", "pasteStyle");
                Op(h.Mirror ? "Mirrored pair: off" : "Make a mirrored pair", C("setHull", ("hull", h.Id), ("mirror", !h.Mirror)));
                if (d.Hulls.Count > 1)
                {
                    Sep();
                    Op("Delete", C("delHull", ("hull", h.Id)), "deselect");
                }
                break;
            }
            default:
            {
                kind = "";
                Act("Paste", "paste");
                Act("Undo", "undo");
                Act("Redo", "redo");
                Sep();
                if (at is not null && deck >= 0 && deck < d.Decks.Count)
                {
                    // A room laid here (its plan axes: x and along, or x and up on a stacked ship): the free floor under the pointer, out to
                    // the hull and the rooms round it (DesignRoomFill.FreeBox); 3 m square where there is none to measure (a stacked ship, off the floor).
                    var (u, v) = d.Stacked ? (at[0], at[1]) : (at[0], at[2]);
                    // (a sliver under a metre across, between rooms or by the skin, is offered no room at all)
                    if (DesignRoomFill.FreeBox(d, deck, u, v) is { } f2)
                    {
                        if (f2.X1 - f2.X0 >= 1 && f2.Z1 - f2.Z0 >= 1)
                            Op("Add a room here", C("addRoom", ("deck", deck), ("kind", "Cabin"), ("x0", f2.X0), ("x1", f2.X1), ("z0", f2.Z0), ("z1", f2.Z1),
                                ("toHull", f2.ToHull), ("runOn", f2.RunOn), ("runAft", f2.RunAft)), select: "room");
                    }
                    else
                    {
                        u = Math.Round(u * 4) / 4;
                        v = Math.Round(v * 4) / 4;
                        Op("Add a room here", C("addRoom", ("deck", deck), ("kind", "Cabin"), ("x0", u - 1.5), ("x1", u + 1.5), ("z0", v - 1.5), ("z1", v + 1.5)), select: "room");
                    }
                }
                Act("Frame the ship", "frame");
                break;
            }
        }

        // The Checks' fixes for it (the Checks list's own commands), and Fix all on empty space.
        var c = DesignScene.Run(d);
        var seen = new Dictionary<(string, string), int>();
        var fixes = new List<JsonObject>();
        foreach (var i in c.Issues)
        {
            if (i.Fix.Length == 0)
                continue;
            var n = seen.GetValueOrDefault((i.What, i.Text));
            seen[(i.What, i.Text)] = n + 1;
            if (what.Length == 0 || i.What != what || fixes.Count >= 6)
                continue;
            fixes.Add(new JsonObject { ["label"] = "Fix: " + i.FixLabel, ["op"] = C("fix", ("text", i.Text), ("what", i.What), ("n", n)), ["tip"] = i.Text });
        }
        if (fixes.Count > 0)
        {
            Sep();
            foreach (var f in fixes)
                m.Add((JsonNode)f);
        }
        if (kind.Length == 0 && c.Issues.Any(i => i.Fix.Length > 0 && !i.Alone))
            Op("Fix all", C("fixAll"));
        if (m.Count > 0 && m[^1] is JsonObject last && last["sep"] is not null)
            m.RemoveAt(m.Count - 1);
        return m.ToJsonString();
    }

    /// <summary>The next deck up (dir 1) or down (-1) from deck i, by floor height, or -1 (as the editors' OtherDeck).</summary>
    private static int NextDeck(ShipDesign d, int i, int dir)
    {
        var order = d.Decks.Select((k, j) => (F: k.Floor, J: j)).OrderBy(p => p.F).Select(p => p.J).ToList();
        var at = order.IndexOf(i);
        if (at < 0)
            return -1;
        at += dir;
        return at >= 0 && at < order.Count ? order[at] : -1;
    }
}
