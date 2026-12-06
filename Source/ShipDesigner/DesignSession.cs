using System.Text;
using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The designer's one door: every edit goes through the <see cref="DesignEditor"/>, and every answer carries the scene to draw
/// (<see cref="DesignScene.Json(ShipDesign)"/>). The web page (tools/ship-designer, through its JS exports) and the game's own
/// editor screen (UI/UiShipDesigner*.cs) both talk to it, so the two run the same commands and get the same answers.
/// </summary>
public sealed class DesignSession
{
    private DesignEditor _ed;

    /// <summary>This session's build modes and caches (BuildContext.cs): every build it asks for runs under it.</summary>
    private readonly BuildContext _ctx = new();

    public DesignSession(string start = "New Horizon") => _ed = new DesignEditor(DesignTemplates.Start(start));

    public ShipDesign Design => _ed.Design;

    private string Answer(string error, int id = 0)
    {
        using var _ = _ctx.Use();
        var scene = DesignScene.Json(_ed.Design);
        return new StringBuilder("{\"error\":").Append(DesignScene.Q(error)).Append(",\"id\":").Append(id)
            .Append(",\"undo\":").Append(_ed.CanUndo ? "true" : "false").Append(",\"redo\":").Append(_ed.CanRedo ? "true" : "false")
            .Append(",\"scene\":").Append(_ctx.Deltas ? Trim(scene) : scene).Append('}').ToString();
    }

    /// <summary>
    /// The web page's answers (<see cref="BuildContext.Deltas"/>): keyed meshes as base64 buffers, and a mesh the last answer carried as its
    /// key alone, which the page fills from what it kept (index.html's take; a key it lacks asks <see cref="Full"/>). Off: the plain form.
    /// </summary>
    public bool Deltas
    {
        get => _ctx.Deltas;
        set => (_ctx.Deltas, _ctx.Sent) = (value, []);
    }

    /// <summary>A room's drag handles as JSON (DesignHandles.cs); the page draws and grabs them, the game reads them from <see cref="Design"/>.</summary>
    /// <summary>A start's picture for the "New from..." drop-down (DesignThumb.cs): RGBA rows, top first, as base64; "" for no such start.</summary>
    public static string StartPicture(string name) => DesignThumb.ForStart(name) is { } px ? Convert.ToBase64String(px) : "";

    public string Handles(int room) => DesignHandles.Json(_ed.Design, room);

    /// <summary>Whether a plan point (x, along) is on one of a room's wall extensions' floors (the Plan tab's drop: <see cref="DesignScene.OnExt"/>).</summary>
    public bool OnExt(int room, double x, double along) => _ed.Design.RoomById(room) is { } r && DesignScene.OnExt(r, x, along);

    /// <summary>The right-click menu for what is under the pointer (DesignMenu.cs): <c>{kind, id, x, y, z, deck}</c> in, its entries out.</summary>
    public string Menu(string request)
    {
        using var _ = _ctx.Use();
        return DesignMenu.Json(_ed.Design, request);
    }

    /// <summary>The scene with every mesh whole (the page lacked a key it was sent as a key alone).</summary>
    public string Full()
    {
        _ctx.Sent = [];
        return Answer("");
    }

    /// <summary>Each <c>{"k":"KEY","pb":...,"cb":...}</c> whose key the last answer carried cut to <c>{"k":"KEY"}</c>; the keys this one carries kept for the next.</summary>
    private string Trim(string scene)
    {
        const string Open = "{\"k\":\"";
        var now = new HashSet<string>();
        var sb = new StringBuilder(scene.Length);
        var at = 0;
        while (true)
        {
            var i = scene.IndexOf(Open, at, StringComparison.Ordinal);
            if (i < 0)
                break;
            var ke = scene.IndexOf('"', i + Open.Length);
            var end = ke < 0 ? -1 : scene.IndexOf("\"}", ke + 1, StringComparison.Ordinal);
            if (end < 0 || string.CompareOrdinal(scene, ke, "\",\"pb\":\"", 0, 8) != 0)
            {
                sb.Append(scene, at, i + Open.Length - at);
                at = i + Open.Length;
                continue;
            }
            var key = scene.Substring(i + Open.Length, ke - i - Open.Length);
            sb.Append(scene, at, i - at);
            if (_ctx.Sent.Contains(key))
                sb.Append(Open).Append(key).Append("\"}");
            else
                sb.Append(scene, i, end + 2 - i);
            now.Add(key);
            at = end + 2;
        }
        sb.Append(scene, at, scene.Length - at);
        _ctx.Sent = now;
        return sb.ToString();
    }

    public string Scene() => Answer("");

    /// <summary>
    /// Runs one command (its "op" and fields, as JSON). "preview" leaves the holes uncut, "light" leaves the hull meshes out of the
    /// answer (the last ones are drawn moved); "merge" folds it into the last undo step.
    /// </summary>
    public string Apply(string command)
    {
        using var _ = _ctx.Use(); // (the edit's own checks and lays share the session's caches too)
        var o = JsonNode.Parse(command)!.AsObject();
        if ((string?)o["op"] == "view")
        {
            // Room view in or out (no edit, no undo step): {op:"view", roomView:{room, connected}} or roomView null.
            _ctx.RoomView = o["roomView"] is JsonObject rv ? ((int?)rv["room"] ?? 0, (bool?)rv["connected"] ?? false) : null;
            // Plan view (Karl, 2026-11-28): {op:"view", plan: deck} looks down on that deck; Room view and Plan view are one or the other.
            _ctx.Plan = _ctx.RoomView is null && o["plan"] is JsonValue pv && pv.TryGetValue<int>(out var pd) ? pd : null;
            // The Service layer (Plan view's service network, DesignNetwork.Service.cs): {op:"view", ..., service: true} shows it, false hides it.
            if (o["service"] is JsonValue sv && sv.TryGetValue<bool>(out var svOn))
                _ctx.Service = svOn;
            return Answer("");
        }
        var err = _ed.Apply(o.ToJsonString());
        _ctx.Holes = !((bool?)o["preview"] ?? false);
        if (!_ctx.Holes && (string?)o["op"] == "movePiece" && (int?)o["id"] is { } moved)
            (_ctx.Holes, _ctx.HoleSkip) = (true, moved); // (a piece dragged: its own hole waits for the release, the others stay cut)
        _ctx.Light = (bool?)o["light"] ?? false;
        // A new piece, room, door, window, riser, passage, or merged room's id, so the page can select it.
        var op = (string?)o["op"];
        var id = err.Length == 0 && op is "connect" or "placeWindow" or "placeInteriorWindow" or "placeInteriorDoor" or "addDoor" or "addPassage" or "addRiser"
            or "addPiece" or "placeInside" or "addRoom" or "pastePiece" or "pasteRoom" or "splitRoom" or "mount" or "mergeRoom" or "addCut" or "fillHull" ? _ed.LastId : 0;
        try { return Answer(err, id); }
        finally { _ctx.Holes = true; _ctx.HoleSkip = 0; _ctx.Light = false; }
    }

    public string Undo()
    {
        using (_ctx.Use())
            _ed.Undo();
        return Answer("");
    }

    public string Redo()
    {
        using (_ctx.Use())
            _ed.Redo();
        return Answer("");
    }

    /// <summary>The design as its file's JSON.</summary>
    public string Save() => _ed.Design.ToJson();

    /// <summary>What can be placed: pieces, room kinds, section shapes, bodies and starts.</summary>
    /// <param name="ground">The Vehicle Designer's (Sean, 2026-12-04): its palette (DesignVehicles.Offered) and its starts.</param>
    public static string Catalogue(bool ground = false)
    {
        // The catalogue plus each kind's defaults, read off fresh objects, so the page's reset buttons follow the model's initialisers.
        var c = JsonNode.Parse(Basic(ground))!.AsObject();
        var j = new HullJoin();
        var h = new HullBody();
        var r = new Room();
        // The pieces that feed a weapon's socket (Karl, 2026-11-26; DesignWeaponMounts.cs).
        c["roles"] = new JsonArray([.. DesignSeats.Roles.Select(r => (JsonNode)r)]); // a seat's roles (DesignSeats)
        c["feeders"] = new JsonArray([.. PieceWeapons.Feeders.Select(f => (JsonNode)f)]);
        c["legacy"] = new JsonArray([.. PieceWeapons.Legacy.Select(f => (JsonNode)f)]);
        c["shrouds"] = DesignShrouds.CatalogueJson(); // an engine's shroud's choices (DesignShrouds, Sean 2026-12-06)
        c["engineAddOns"] = DesignEngines.CatalogueJson(); // an engine's add-ons (DesignEngines, Karl 2026-12-01)
        c["engineKit"] = DesignEngines.KitJson(); // a Dynamic Engine's stack pieces (Sean, 2026-12-06)
        c["defaults"] = new JsonObject
        {
            ["join"] = new JsonObject
            {
                ["w"] = j.WA, ["h"] = j.HA, ["wb"] = j.WB, ["hb"] = j.HB, ["twist"] = j.Twist, ["rotA"] = j.RotA, ["rotB"] = j.RotB, ["sweepUp"] = j.SweepUp, ["sweepFore"] = j.SweepFore,
                ["bias"] = j.Bias, ["segments"] = j.Segments, ["flare"] = j.Flare, ["buttress"] = j.Buttress, ["openA"] = j.OpenA, ["openB"] = j.OpenB,
                ["leaveA"] = j.LeaveA, ["leaveB"] = j.LeaveB, ["leaveForeA"] = j.LeaveForeA, ["leaveForeB"] = j.LeaveForeB, ["tanA"] = j.TanA, ["tanB"] = j.TanB,
                ["collar"] = j.Collar, ["collarHeight"] = j.CollarHeight, ["collarMargin"] = j.CollarMargin, ["collarBevel"] = j.CollarBevel,
                ["cladSize"] = j.CladSize, ["cladDepth"] = j.CladDepth, ["buttressSize"] = j.ButtressSize, ["buttressDepth"] = j.ButtressDepth, ["matchClad"] = j.MatchClad, ["matchButtress"] = j.MatchButtress, ["matchColour"] = j.MatchColour,
            },
            ["hull"] = new JsonObject
            {
                ["cladSize"] = h.CladSize, ["cladDepth"] = h.CladDepth, ["roundFore"] = h.RoundFore, ["roundAft"] = h.RoundAft, ["cladFore"] = h.CladFore, ["cladAft"] = h.CladAft, ["cladSmooth"] = h.CladSmooth,
                ["accentAmount"] = h.AccentAmount, ["stripe"] = h.Stripe, ["wear"] = h.Wear,
                ["material"] = h.Material, ["cladMaterial"] = h.CladMaterial, ["damage"] = h.Damage, ["damageSeed"] = h.DamageSeed, ["cladFrom"] = null,
            },
            ["room"] = new JsonObject { ["wallThick"] = r.WallThick, ["ribSpacing"] = r.RibSpacing, ["wallStyle"] = r.WallStyle, ["wallColour"] = r.WallColour, ["seed"] = r.Seed, ["floor"] = r.Floor },
            ["piece"] = new JsonObject { ["gap"] = -1, ["hole"] = 1.0, ["depth"] = 0.2, ["double"] = true },
            // A corridor's own defaults (Room.KindDefaults), over the room's.
            ["corridor"] = new JsonObject { ["wallStyle"] = "Corridor", ["floor"] = "Grating" },
            // Each hangar piece's sizes (DesignHangar.Init), by kind.
            ["hangar"] = DesignHangar.Defaults(),
            // A floodlight's aim and beam (DesignFittings).
            ["fitting"] = DesignFittings.Defaults(),
            // A seat's role (DesignSeats).
            ["seat"] = DesignSeats.Defaults(),
            // A boarding ramp's extension (DesignRamp).
            ["ramp"] = DesignRamp.Defaults(),
            // A light bar's length, brightness, height and colour (DesignLightBars).
            ["bar"] = DesignLightBars.Defaults(),
            // A stand-off armour plate's sizes and cladding (DesignArmour).
            ["armour"] = DesignArmour.Defaults(),
        };
        return c.ToJsonString();
    }

    private static string Basic(bool ground)
    {
        var sb = new StringBuilder("{\"pieces\":[");
        var starts = ground ? DesignVehicles.Starts : DesignTemplates.Starts;
        sb.AppendJoin(',', PieceKinds.All.Where(k => (!DesignNetwork.Shelved || k.Group != DesignService.Group) && (ground ? DesignVehicles.Offered(k.Name, k.Group) : !DesignVehicles.GroundOnly(k.Group))).Select(k => $"{{\"name\":{DesignScene.Q(k.Name)},\"group\":{DesignScene.Q(k.Group)},\"where\":{DesignScene.Q(k.Where)},\"socket\":{(k.Socket is null ? "null" : DesignScene.Q(k.Socket))},\"needs\":{DesignScene.Q(k.Needs)},\"desc\":{DesignScene.Q(k.Desc)},\"service\":{(k.Service ? "true" : "false")}}}"));
        sb.Append("],\"rooms\":[");
        sb.AppendJoin(',', RoomKinds.All.Select(k => $"{{\"name\":{DesignScene.Q(k.Name)},\"colour\":{DesignScene.Q(k.Colour)},\"desc\":{DesignScene.Q(k.Desc)}}}"));
        sb.Append("],\"sections\":[");
        sb.AppendJoin(',', DesignTemplates.Sections.Select(s => $"{{\"name\":{DesignScene.Q(s.Name)},\"p\":[{string.Join(',', s.P.Select(q => $"[{ShipDesign.S(q.H)},{ShipDesign.S(q.Y)}]"))}]}}"));
        sb.Append("],\"bodies\":[").AppendJoin(',', DesignTemplates.Bodies.Select(DesignScene.Q));
        sb.Append("],\"starts\":[").AppendJoin(',', starts.Select(DesignScene.Q));
        sb.Append("],\"startRoles\":[").AppendJoin(',', starts.Select(n => DesignScene.Q(ground ? DesignVehicles.StartRole(n) : DesignTemplates.StartRole(n))));
        sb.Append("],\"thumb\":[").Append(DesignThumb.W).Append(',').Append(DesignThumb.H).Append(']');
        sb.Append(",\"serviceNetwork\":").Append(DesignNetwork.Shelved ? "false" : "true"); // (the Service layer offered: DesignNetwork.Shelved)
        DesignHelp.Json(sb); // (the key sheet and the colours: usability step 8)
        return sb.Append('}').ToString();
    }
}
