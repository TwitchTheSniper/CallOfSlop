using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>Where the Ship Designer's yard goes this frame (ImGui pixels) and what it shows; Program draws it behind the UI.</summary>
public sealed record ShipDesignerFrame(float2 Min, float2 Max, IReadOnlyList<DesignObj> Objs, Matrix4x4 View, Matrix4x4 Proj, Vector3 Eye);

/// <summary>
/// Main menu > SHIP DESIGNER: the web designer (tools/ship-designer, Artifact "Ship designer") as a screen of the game, like for like.
/// The design, its commands and every mesh are the designer's own C# (Source/ShipDesigner, through <see cref="DesignSession"/>);
/// this is the page's script ported: the four modes, the panels, the yard (an orbit view; drag bodies, station rings, pieces, rooms
/// and doors; sliders that apply on release) and the checks. Partial files: Scene (what is drawn and picked), Input (the yard's
/// mouse and keys), Panels (left, inspector, checks).
/// </summary>
public sealed partial class Ui
{
    /// <summary>The Ship Designer is up (main menu only), or the Vehicle Designer, which is this screen in ground mode (<see cref="VehicleDesignerOpen"/>).</summary>
    public bool ShipDesignerOpen;

    /// <summary>
    /// The screen is the Vehicle Designer (Sean, 2026-12-04: ground vehicles, kept apart from the Ship Designer for their own body rules):
    /// the same designer on a <see cref="ShipDesigner.ShipDesign.Ground"/> design, with its own palette and starts (DesignVehicles), its own
    /// open design (vehicledesign.json) and its own session, parked while the other is up so a hop between the two keeps both.
    /// </summary>
    private bool _sdGround;
    private DesignSession? _sdParked;
    private JsonDocument? _sdParkedCat;

    /// <summary>The Vehicle Designer is up (the hub's entry: UiDesigners.cs).</summary>
    public bool VehicleDesignerOpen => ShipDesignerOpen && _sdGround;

    /// <summary>The Ship Designer itself is up (not the Vehicle Designer).</summary>
    public bool ShipOnlyDesignerOpen => ShipDesignerOpen && !_sdGround;

    /// <summary>Puts the screen in ship or ground mode: the other mode's session and catalogue are parked, this one's taken back (its scene drawn again).</summary>
    private void SdGround(bool ground)
    {
        if (_sdGround == ground)
            return;
        (_sd, _sdParked) = (_sdParked, _sd);
        (_sdCatDoc, _sdParkedCat) = (_sdParkedCat, _sdCatDoc);
        _sdGround = ground;
        ResetSdView();
        if (_sdCatDoc != null)
            CAT = _sdCatDoc.RootElement;
        if (_sd != null)
            Take(_sd.Scene());
    }

    /// <summary>The yard to draw this frame (null when the screen isn't up).</summary>
    public ShipDesignerFrame? ShipYardFrame;

    private DesignSession? _sd;
    private JsonDocument? _sdDoc, _sdCatDoc;
    private readonly List<JsonDocument> _sdOldDocs = [];
    private JsonElement S, CAT;
    private bool _sdLoaded;

    // The page's state (index.html: sel, mode, view, deck).
    private string? _selKind;
    private int _selId, _selStation = -1;
    private string _sdMode = "hull";
    private bool _vXray, _vRooms = true, _vLinks, _vPerson = true, _vHull = true, _vParts = true; // (_vLinks: every socket link; off, the picked piece's only)
    private int _sdDeck;
    private bool _canUndo, _canRedo;

    // A drag sends a command a frame at most; its first is an undo step, the rest merge into it.
    private JsonObject? _sdPending;
    private bool _dragFirst = true;

    private string _sdToast = "";
    private bool _sdToastInfo;
    private double _sdToastUntil, _sdNow;
    private string _sdTip = "";
    private bool _sdFileOpen;
    /// <summary>What the open dialog is (with <see cref="_sdFileOpen"/>): 0 the design file's text, 1 Load (a list of saved designs), 2 Save as (a name).</summary>
    private int _sdDlgKind;
    private ImInputString? _sdSaveName;
    private List<ShipDesignStore.Listed>? _sdSaved; // the Load list, read once when Load is pressed
    private ImInputString? _sdFileText;
    private string _sdFileMsg = "";

    // One line each, keys as key caps (Sean, 2026-12-04, UI review step 3 K); the rest is behind each section's "?" (UiShipDesignerHelp.cs).
    private static readonly Dictionary<string, string> SdTips = new()
    {
        ["hull"] = "Click a body to pick it; drag a blue ring to move a station. [F] frames the ship.",
        ["pieces"] = "Drag a piece onto the hull; drag it off the ship to take it off. Hold [Q] for the wheel.",
        ["slice"] = "Drag a cut to move it; click a piece to see its size.",
        ["plan"] = "Drag on the deck to draw a room; drag a room to move it, its edge to size it.",
        ["interior"] = "Drag on the deck to draw a room; click a room for its handles.",
    };

    private const string RoomViewTip = "This room alone: click a room beside it to show that one. [Esc] goes back.";

    /// <summary>The yard's tip for the tab and view shown (Solo has its own: Karl, 2026-11-30).</summary>
    private string ModeTip => _roomView != null ? RoomViewTip : SdTips.GetValueOrDefault(_sdMode, "");

    /// <summary>
    /// The ship docked at a Ship Docking Station that the designer is open on (Program.SandboxDock.cs, GameSandboxDock.cs): its station,
    /// the station's part and the ship's body. Null: the main menu's designer, which keeps its design in shipdesign.json.
    /// </summary>
    public (ushort Station, ushort Part, ushort Ship)? ShipDesignerDock;

    /// <summary>
    /// The Ship Designer Console the designer is open at, over the match (its body and part: Program.SandboxDock.cs): the player's own design,
    /// the main menu's, kept in shipdesign.json as there. Null: not at a console.
    /// </summary>
    public (ushort Body, ushort Part)? ShipDesignerConsole;

    /// <summary>
    /// The Planner Console the designer is open at as the planner's slicer (Sean, 2026-11-30: slicing moved from the Ship Designer to the
    /// Planner Console; UiPlanner.cs): its body and part, the world and works its slice is kept for (SliceStore) and the design's name.
    /// Only the Slice tab shows, the design's shape can't be changed, nothing goes to shipdesign.json, and Send sends the pieces to the
    /// console's works. Null: not slicing. Without it the designer keeps the shape only: no Slice tab and no Send.
    /// </summary>
    public (ushort Body, ushort Part, string World, string Works, string Design)? ShipDesignerPlanner;

    /// <summary>The designer is open as a Planner Console's slicer.</summary>
    public bool ShipDesignerSlicing => ShipDesignerOpen && ShipDesignerPlanner != null;

    /// <summary>The designer is open over the match: on a docked ship, at a Ship Designer Console or as a Planner Console's slicer.</summary>
    public bool ShipDesignerInMatch => ShipDesignerOpen && (ShipDesignerDock != null || ShipDesignerConsole != null || ShipDesignerPlanner != null);

    /// <summary>
    /// Opens the designer over the match as Planner Console <paramref name="part"/>'s slicer on <paramref name="designJson"/>, sliced as
    /// the works keeps it (<see cref="SliceStore"/>: none, the defaults). False when the design can't be read.
    /// </summary>
    public bool OpenShipDesignerSlicing(string designJson, ushort body, ushort part, string world, string works)
    {
        if (ShipDesignerOpen)
            return false;
        SdGround(false);
        var name = DesignNameOf(designJson);
        var json = SliceStore.WithSlice(designJson, SliceStore.Load(world, works, name));
        ResetSdView();
        _sd = new DesignSession();
        ShipDesignerPlanner = (body, part, world, works, name);
        ShipDesignerSendPieces = null;
        _sdCatDoc ??= JsonDocument.Parse(DesignSession.Catalogue());
        CAT = _sdCatDoc.RootElement;
        var a = Cmd(new JsonObject { ["op"] = "load", ["json"] = json });
        if (Str(a, "error").Length > 0)
        {
            Console.WriteLine($"[planner] the design to slice isn't read: {Str(a, "error")}");
            ShipDesignerPlanner = null;
            _sd = null;
            return false;
        }
        ShipDesignerOpen = true;
        SetMode("slice");
        _sdFramePending = true;
        return true;
    }

    /// <summary>The slicer's slice kept for its works (the slicer shuts, or sends).</summary>
    private void KeepPlannerSlice()
    {
        if (ShipDesignerPlanner is not { } pl || _sd == null)
            return;
        SliceStore.Keep(pl.World, pl.Works, pl.Design, SliceStore.SliceOf(_sd.Save()));
    }

    /// <summary>Opens the designer over the match at a Ship Designer Console, on the player's own design (the main menu's).</summary>
    public bool OpenShipDesignerAtConsole(ushort body, ushort part)
    {
        if (ShipDesignerOpen)
            return false;
        ShipDesignerConsole = (body, part);
        OpenShipDesigner();
        return true;
    }

    /// <summary>The design APPLY TO SHIP asked for (docked only): Program takes it and sends it to the server.</summary>
    public string? ShipDesignerApply;

    /// <summary>The designer is open on a docked ship, over the match.</summary>
    public bool ShipDesignerDocked => ShipDesignerOpen && ShipDesignerDock != null;

    /// <summary>
    /// Opens the designer over the match on a docked ship's design (its JSON from the shared design table). The main menu's design is
    /// left in its file: the menu's designer opens on it again. Nothing is written to the save folder while docked.
    /// </summary>
    public bool OpenShipDesignerDocked(string json, ushort station, ushort part, ushort ship)
    {
        SdGround(false);
        ResetSdView();
        _sd = new DesignSession();
        ShipDesignerDock = (station, part, ship);
        ShipDesignerApply = null;
        _sdCatDoc ??= JsonDocument.Parse(DesignSession.Catalogue());
        CAT = _sdCatDoc.RootElement;
        var a = Cmd(new JsonObject { ["op"] = "load", ["json"] = json });
        if (Str(a, "error").Length > 0)
        {
            Console.WriteLine($"[ship designer] the docked ship's design isn't read: {Str(a, "error")}");
            ShipDesignerDock = null;
            _sd = null;
            return false;
        }
        ShipDesignerOpen = true;
        _sdTip = ModeTip;
        _sdFramePending = true;
        return true;
    }

    /// <summary>The view's state back to a fresh designer's (a docked ship opens, or the menu's design after one).</summary>
    private void ResetSdView()
    {
        StatsWorlds();
        _sdPalOpen = _sdKeysOpen = false;
        _selKind = null;
        _selId = 0;
        _selStation = -1;
        _roomView = null;
        _linking = null;
        _drawing = false;
        _doorFrom = 0;
        _mergeFrom = 0;
        _placingRiser = null;
        _sdPending = null;
        _sdFileOpen = false;
        _sdHeld.Clear();
        _sdResetHold.Clear();
        _statsPinned = _statsListHovered = false;
        _checksFirstRunShown = false; // (the next design with first-run steps left opens on Checks too)
        _hullCopies.Clear();
        _slicePiece = null;
        _sliceAdding = false;
        _svcTool = ""; // (a Service tool armed on the last design: put down)
        _cabTool = false; // (and Add column: UiShipDesignerCabinets.cs)
        _svcRiserFrom = null;
        _sdMode = "hull";
    }

    /// <summary>Main menu > Ship Designer: opens on the design kept last time (shipdesign.json), else the New Horizon template.</summary>
    public void OpenShipDesigner() => OpenMenuDesigner(false);

    /// <summary>Main menu > Designer > Vehicle Designer: opens on the vehicle kept last time (vehicledesign.json), else the Buggy start.</summary>
    public void OpenVehicleDesigner() => OpenMenuDesigner(true);

    private void OpenMenuDesigner(bool ground)
    {
        SdGround(ground);
        ShipDesignerOpen = true;
        if (_sd != null)
            return;
        ResetSdView();
        _sd = ground ? new DesignSession(DesignVehicles.Starts[0]) : new DesignSession();
        _sdCatDoc ??= JsonDocument.Parse(DesignSession.Catalogue(ground));
        CAT = _sdCatDoc.RootElement;
        var saved = ShipDesignStore.Load(ground);
        JsonElement a = default;
        if (saved != null)
            a = Cmd(new JsonObject { ["op"] = "load", ["json"] = saved });
        if (saved != null && Str(a, "error").Length > 0)
        {
            ShipDesignStore.KeepUnread(saved, ground);
            Toast($"Your saved design could not be read by this version; a copy is kept as {ShipDesignStore.UnreadOf(ground)}.");
        }
        if (saved == null || Str(a, "error").Length > 0)
            Take(_sd.Scene());
        _sdTip = ModeTip;
        _sdFramePending = true;
    }

    /// <summary>APPLY TO SHIP (and --window-shot's "dock apply"): the design to send (Program sends it: the server rebuilds the docked ship, Program.SandboxDock.cs), and the designer shuts.</summary>
    public void ShipDesignerTestApply()
    {
        if (ShipDesignerDock == null || _sd == null)
            return;
        ShipDesignerApply = _sd.Save();
        ForceCloseShipDesigner();
    }

    /// <summary>Shuts it whatever is open in it (a docked ship's designer that has to go: Program.SandboxDock.cs).</summary>
    public void ForceCloseShipDesigner()
    {
        _sdFileOpen = false;
        CloseShipDesigner();
    }

    /// <summary>Back to the main menu (the bar's Back and Esc). The design is kept as it is.</summary>
    public void CloseShipDesigner()
    {
        if (_sdFileOpen)
        {
            _sdFileOpen = false;
            return;
        }
        SdWheelReset();
        ShipDesignerOpen = false;
        ShipYardFrame = null;
        _sdHeld.Clear();
        ShipDesignerConsole = null; // (the console's design is the menu's: kept as it is)
        if (ShipDesignerPlanner != null)
        {
            KeepPlannerSlice(); // (the slice is the works', SliceStore; the design is left as it is)
            ShipDesignerPlanner = null;
            _sd = null;
        }
        if (ShipDesignerDock != null)
        {
            ShipDesignerDock = null;
            _sd = null; // (the menu's designer opens on its own file again)
        }
    }

    // ---------- the C# side (the page's take, cmd, dragCmd, flush)

    private JsonElement Take(string answerText)
    {
        var doc = JsonDocument.Parse(answerText);
        var a = doc.RootElement;
        var scene = a.GetProperty("scene");
        // Hulls left out of a light answer are drawn from the last ones: keep which surfaces each copy had.
        foreach (var h in Arr(scene, "hulls"))
            if (h.TryGetProperty("copies", out var cs) && cs.ValueKind == JsonValueKind.Array)
                _hullCopies[I(h, "id")] = cs.EnumerateArray().Select(c => (I(c, "copy"), D(c, "cladFit"))).ToList();
        if (_roomView != null && !Has(scene, "roomView"))
        {
            // Its room went (deleted, undone): back to the ship.
            _roomView = null;
            _sdOldDocs.Add(doc);
            return ViewCmd();
        }
        if (Plan && !Has(scene, "plan") && _sdDeck >= Arr(scene, "decks").Count() && Arr(scene, "decks").Any())
        {
            // Its deck went (undone): the first deck.
            _sdDeck = 0;
            _sdOldDocs.Add(doc);
            return ViewCmd();
        }
        // The panel being drawn may still read the old scene this frame (a button's command answers mid-draw), so the old
        // document is freed when the next frame's draw starts.
        if (_sdDoc != null)
            _sdOldDocs.Add(_sdDoc);
        _sdDoc = doc;
        S = scene;
        StatsTake(scene);
        _canUndo = B(a, "undo");
        _canRedo = B(a, "redo");
        var err = Str(a, "error");
        if (err.Length > 0)
            Toast(err);
        _sdLoaded = true;
        Rebuild();
        if (ShipDesignerDock == null && ShipDesignerPlanner == null && Arr(S, "hulls").All(h => h.TryGetProperty("copies", out var c) && c.ValueKind == JsonValueKind.Array))
            ShipDesignStore.Save(_sd!.Save(), _sdGround); // (a docked ship's design is the world's: not kept here; a vehicle's is vehicledesign.json)
        return a;
    }

    private static bool Len(JsonElement c, string surf) => c.TryGetProperty(surf, out var m) && m.TryGetProperty("p", out var p) && p.GetArrayLength() > 0;

    // ---------- Solo (Room view, the Interior tab's fourth view): one room, or it and the rooms a door or riser joins to it

    private (int Room, bool Connected)? _roomView;
    private bool _roomOpaque;
    private double _roomCut = 100;

    /// <summary>Room view in or out: a scene with only the rooms it needs (no edit, no undo step).</summary>
    private JsonElement ViewCmd(bool fit = false)
    {
        var rv = _roomView is { } v ? new JsonObject { ["room"] = v.Room, ["connected"] = v.Connected } : null;
        var a = Take(_sd!.Apply(new JsonObject { ["op"] = "view", ["roomView"] = rv, ["plan"] = Plan ? JsonValue.Create(_sdDeck) : null, ["service"] = _planService }.ToJsonString()));
        if (fit)
            FrameRoom();
        return a;
    }

    private void EnterRoomView(int id, bool? connected = null)
    {
        var r = ById(Arr(S, "rooms").ToList(), id);
        if (!Found(r))
        {
            Toast("Pick a room first.");
            return;
        }
        _sdMode = "interior";
        _sdDeck = I(r, "deck");
        _roomView = (id, connected ?? _roomView?.Connected ?? false);
        _drawing = false; // (Solo hides the room kinds: none stays armed unseen)
        _doorFrom = 0;
        _selKind = "room";
        _selId = id;
        _selStation = -1;
        _sdTip = ModeTip;
        ViewCmd(true);
    }

    /// <summary>--sd-do's cmd: one command as the panels send it.</summary>
    public void ShipDesignerTestCmd(string json)
    {
        if (_sd != null)
            Cmd(JsonNode.Parse(json)!.AsObject());
    }

    /// <summary>--sd-do's design: a design file (or a shipped design's name under Constructs/Designs) loaded as Load does.</summary>
    public void ShipDesignerTestLoad(string pathOrName)
    {
        if (_sd == null)
            return;
        var path = File.Exists(pathOrName) ? pathOrName : Path.Combine(AppContext.BaseDirectory, "Constructs", "Designs", pathOrName + ".json");
        if (!File.Exists(path))
        {
            Console.WriteLine($"Ship Designer tool run: no design at {pathOrName}");
            return;
        }
        Cmd(new JsonObject { ["op"] = "load", ["json"] = File.ReadAllText(path) });
    }

    /// <summary>--sd-do's cam: the view from a point at a point (a dev's check of one spot).</summary>
    public void ShipDesignerTestCam(Vector3 from, Vector3 at) => (_camPos, _camTarget) = (from, at);

    /// <summary>--sd-do's room: Room view on a room (0: back to the ship).</summary>
    public void ShipDesignerTestRoom(int id)
    {
        if (id == 0)
            ExitRoomView();
        else
            EnterRoomView(id);
    }

    private void ExitRoomView()
    {
        if (_roomView != null)
            SetInsideView(_insideLast); // (back to the view Solo was opened from)
    }

    /// <summary>The camera on the room: its angle and distance kept, only the orbit target moves to the room's middle (Karl, 2026-11-25).</summary>
    private void FrameRoom()
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        var any = false;
        foreach (var o in _sdObjs)
            if (o.Pick?.Type == "room" && (_roomView == null || o.Pick.Id == _roomView.Value.Room) && o.Geo.Count > 0)
            {
                lo = Vector3.Min(lo, o.Geo.Min + o.Pos);
                hi = Vector3.Max(hi, o.Geo.Max + o.Pos);
                any = true;
            }
        if (!any)
            return;
        var c = (lo + hi) / 2;
        var off = _camPos - _camTarget;
        _camTarget = c;
        _camPos = c + off;
    }

    private JsonElement Cmd(JsonObject op, bool merge = false)
    {
        op["merge"] = merge;
        return Take(_sd!.Apply(op.ToJsonString()));
    }

    private void DragCmd(JsonObject op) => _sdPending = op;

    // A drag's commands are throttled by their own cost (Karl, 2026-11-27: a profile point's hull rebuilt only on letting go): the
    // frame's flush waits until as long as the last command took has passed, so a big design still redraws live during the drag and
    // the screen keeps at least half its time. A release flushes at once.
    private double _sdFlushAfter;

    private JsonElement? Flush(bool frame = false)
    {
        if (_sdPending == null || (frame && _sdNow < _sdFlushAfter))
            return null;
        var op = _sdPending;
        _sdPending = null;
        // A piece's first drag step sends the whole scene, with the hull laid without holes ("preview"), so the hole it leaves closes;
        // the steps after it are light and keep that hull (Sean's PC look, 2026-12-04: the old hole stayed open through the drag).
        if (_dragFirst && (string?)op["op"] == "movePiece" && (bool?)op["preview"] == true)
            op.Remove("light");
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var a = Cmd(op, !_dragFirst);
        _sdFlushAfter = _sdNow + Math.Min(0.25, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalSeconds);
        _dragFirst = false;
        return a;
    }

    private void Toast(string msg, bool info = false)
    {
        _sdToast = msg;
        _sdToastInfo = info;
        _sdToastUntil = _sdNow + 3.2;
    }

    // ---------- reading the scene (JSON, as the page reads it)

    private static IEnumerable<JsonElement> Arr(JsonElement e, string k) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static bool Has(JsonElement e, string k) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined);

    private static double D(JsonElement e, string k, double or = 0) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : or;

    private static int I(JsonElement e, string k, int or = 0) => (int)Math.Round(D(e, k, or));

    private static bool B(JsonElement e, string k, bool or = false) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v.ValueKind == JsonValueKind.True || (v.ValueKind != JsonValueKind.False && or) : or;

    private static string Str(JsonElement e, string k, string or = "") =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : or;

    private static JsonElement Get(JsonElement e, string k) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(k, out var v) ? v : default;

    private static Vector3 V3(JsonElement a)
    {
        if (a.ValueKind != JsonValueKind.Array || a.GetArrayLength() < 3)
            return Vector3.Zero;
        return new Vector3((float)a[0].GetDouble(), (float)a[1].GetDouble(), (float)a[2].GetDouble());
    }

    private static double[] Nums(JsonElement a) => a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.GetDouble()).ToArray() : [];

    private static JsonElement ById(IEnumerable<JsonElement> list, int id) => list.FirstOrDefault(x => I(x, "id") == id);

    private static bool Found(JsonElement e) => e.ValueKind == JsonValueKind.Object;

    private static string Fmt(double v) => (Math.Round(v * 100) / 100).ToString(CultureInfo.InvariantCulture);

    private bool Stacked => B(S, "stacked");
    private bool ManualDoors => B(S, "manualDoors");

    private bool Inside => _sdMode is "interior";

    private static string RoomName(JsonElement r) => Str(r, "label") is { Length: > 0 } l ? l : Str(r, "kind");

    // ---------- selection

    private void Select(string? kind, int id, bool redraw = true)
    {
        _selKind = kind;
        _selId = id;
        _selStation = -1;
        if (redraw)
            Rebuild();
    }

    private void SelectStation(int hull, int i)
    {
        _selKind = "hull";
        _selId = hull;
        _selStation = i;
        Rebuild();
    }

    /// <summary>A mode picked from outside (the --ship-designer command line).</summary>
    public void ShipDesignerMode(string m)
    {
        if (SdTips.ContainsKey(m))
            SetMode(m);
    }

    private void SetMode(string m)
    {
        if (_roomView != null)
        {
            _roomView = null;
            _sdMode = m;
            ViewCmd();
            _sdFramePending = true;
        }
        var wasPlan = _sdMode == "plan";
        _sdMode = m;
        _svcTool = ""; // (a Service tool belongs to the Plan view: it never carries to another mode, or back to Plan)
        _cabTool = false; // (so does Add column)
        _svcRiserFrom = null;
        if (m == "plan" || wasPlan)
        {
            ViewCmd(); // (the model sends the deck's rooms whole, or stops)
            if (m == "plan")
                FramePlan();
        }
        if (m == "interior")
        {
            _insideLast = "whole";
            _doorFrom = 0; // (a door is placed in the plan views only)
        }
        else if (m == "plan")
            _insideLast = _planTilt ? "cutaway" : "top";
        else
        {
            // Out of the Interior tab: its tools stop (a room kind armed would draw on the hull's tab otherwise).
            _drawing = false;
            _linking = null;
            _doorFrom = 0;
            _placingRiser = null;
            _mergeFrom = 0;
        }
        if (m != "hull" && _selKind == "hull")
            Select(null, 0, false);
        if (m != "slice")
            SliceReset();
        else if (_selKind != null)
            Select(null, 0, false); // (a pick from another tab would stay live, unseen, for Delete and Ctrl+X)
        _sdTip = SdTips[m];
        Rebuild();
    }

    // ---------- the screen

    // The screen wears the game's A2 theme (UiTheme.cs; Sean, 2026-12-04, the Ship Designer UI review step 1 D): slate panels and wells,
    // amber for what is on or the main action, cyan for what is picked. The 3D scene keeps its own colours (rooms, handles, pins).
    // (Properties, not fields: a static field set from UiTheme.cs's could be read before that partial file's fields are set.)
    private static readonly float4 SdBg = new(0.106f, 0.137f, 0.161f, 1f);
    private static float4 SdPanel => ThWindow;
    private static float4 SdLine => ThLine;
    private static float4 SdOn => ThAmber;
    private static float4 SdOff => ThSurface;
    private static float4 SdAmber => ThAmber;
    private static float4 SdDimText => ThDim;
    private static float4 SdBad => ThBad;
    private static float4 SdWarn => ThWarn;
    private static float4 SdGood => ThGood;

    /// <summary>Draws the Ship Designer (main menu): the bar, the left panel, the yard, the inspector and the checks.</summary>
    public void DrawShipDesigner(double now)
    {
        ShipYardFrame = null;
        if (!ShipDesignerOpen || _sd == null)
            return;
        _tipSeq = 0;
        _tipAnchored = false;
        _sdBarMenuWas = _sdBarMenuShown;
        _sdBarMenuShown = false;
        SdWheelInnermost();
        _sdNow = now;
        foreach (var d in _sdOldDocs)
            d.Dispose();
        _sdOldDocs.Clear();
        Flush(true); // (the page's animation frame: a drag's command, once a frame at most, throttled by its cost)

        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.WorkPos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(vp.WorkSize, ImGuiCond.Always);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground
                    | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(0, 0));
        ImGui.PushStyleColor(ImGuiCol.Button, ThSurface);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThSurfaceHot);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThSurfaceOn);
        if (ImGui.Begin(_sdGround ? "VEHICLE DESIGNER##sd"u8 : "SHIP DESIGNER##sd"u8, flags))
        {
            var p0 = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            var barH = 44 * _scale;
            var sideW = MathF.Min(330 * _scale, size.X * 0.27f);
            var dl = ImGui.GetWindowDrawList();
            var p1 = p0 + new float2(size.X, barH);
            ImDrawListExtensions.AddRectFilled(dl, in p0, in p1, Sd8(SdPanel), 0, default);
            ImGui.SetCursorScreenPos(p0 + new float2(10 * _scale, 9 * _scale));
            DrawSdBar(size.X - 20 * _scale);

            var top = p0.Y + barH;
            var yardMin = new float2(p0.X + sideW, top);
            var yardMax = new float2(p0.X + size.X - sideW, p0.Y + size.Y);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(10 * _scale, 10 * _scale));
            ImGui.PushStyleColor(ImGuiCol.ChildBg, SdPanel);
            ImGui.SetCursorScreenPos(new float2(p0.X, top));
            if (ImGui.BeginChild("##sdleft"u8, new float2(sideW, size.Y - barH), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.None))
            {
                ImGui.PushTextWrapPos(0);
                if (_sdLoaded)
                    LeftPanel();
                TipFlush();
                ImGui.PopTextWrapPos();
            }
            ImGui.EndChild();
            ImGui.SetCursorScreenPos(new float2(yardMax.X, top));
            // The right panel (Sean, 2026-12-04, UI review step 2 G): two tabs, Inspect (what is picked) and Checks with its count in
            // the warn or bad colour. A new problem after an edit pulses the count; the tab never changes by itself, except once when a
            // design opens with first-run steps left, on Checks, where they are listed.
            var rightH = size.Y - barH;
            if (ImGui.BeginChild("##sdright"u8, new float2(sideW, rightH), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.None))
            {
                ImGui.PushTextWrapPos(0);
                if (_sdLoaded)
                {
                    RightTabs();
                    if (_rightTab == 1)
                        Checks();
                    else
                        Inspector();
                }
                TipFlush();
                ImGui.PopTextWrapPos();
            }
            ImGui.EndChild();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();

            Yard(yardMin, yardMax);
            _sdBarMenuClose = false;
            DrawSdMenu();
            if (_sdFileOpen)
                DesignFileDialog();
            SdPaletteDraw();
            SdKeysDraw();
            TipFlush();
        }
        ImGui.End();
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar();
    }

    private static ImColor8 Sd8(float4 c) => new((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255), (byte)(c.W * 255));

    /// <summary>The "New from..." grid was open last frame (Esc then only shuts it), and Esc asked it to shut.</summary>
    private bool _sdStartOpen, _sdStartClose;

    /// <summary>The File or View menu is open this frame, was last frame (Esc then only shuts it), and Esc asked it to shut.</summary>
    private bool _sdBarMenuShown, _sdBarMenuWas, _sdBarMenuClose;

    /// <summary>Inside an open File or View menu: notes it is open, and shuts it when Esc asked.</summary>
    private void BarMenuOpen()
    {
        _sdBarMenuShown = true;
        if (_sdBarMenuClose)
            ImGui.CloseCurrentPopup();
    }

    /// <summary>A "New from..." tile: the start's picture (StartThumbs.cs; a dark card until it is made), its name and its role under it. True when clicked.</summary>
    private bool StartTile(string name, string role, float w)
    {
        var picH = w * DesignThumb.H / DesignThumb.W;
        var font = 12 * _scale;
        var h = picH + font * 1.25f + font * 3.5f + 8 * _scale;
        var at = ImGui.GetCursorScreenPos();
        var hit = ImGui.InvisibleButton($"##sdstart{name}", new float2(w, h));
        var hot = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var p1 = new float2(at.X + w, at.Y + h);
        var r = 4 * _scale;
        dl.AddRectFilled(at, p1, Sd8(hot ? ThSurfaceHot : SdOff), r);
        if (hot)
            dl.AddRect(at, p1, Sd8(ThAmber), r, default, 1.5f * _scale);
        var pad = 4 * _scale;
        var q0 = new float2(at.X + pad, at.Y + pad);
        var q1 = new float2(at.X + w - pad, at.Y + pad + picH - 2 * pad);
        dl.AddRectFilled(q0, q1, new ImColor8(17, 24, 29, 255), 2 * _scale);
        if (StartThumbs.TryGet(name, out var tex))
            dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, q0, q1, new float2(0, 0), new float2(1, 1), new ImColor8(255, 255, 255, 255));
        dl.PushClipRect(at, p1, true);
        var y = q1.Y + 3 * _scale;
        dl.AddText(new float2(at.X + pad, y), Sd8(new float4(0.9f, 0.93f, 0.95f, 1)), name.ToUpperInvariant());
        y += font * 1.3f;
        ImGui.PushFont(default, 12); // (unscaled: FontScaleMain applies the scale once; `font` is that size in pixels for the layout)
        // The role in up to three lines, broken at the last space that fits.
        var rest = role;
        for (var line = 0; line < 3 && rest.Length > 0; line++)
        {
            var take = rest;
            while (ImGui.CalcTextSize(take).X > w - 2 * pad && take.LastIndexOf(' ') > 0)
                take = take[..take.LastIndexOf(' ')];
            dl.AddText(new float2(at.X + pad, y), Sd8(SdDimText), take);
            rest = rest[take.Length..].TrimStart();
            y += font * 1.15f;
        }
        ImGui.PopFont();
        dl.PopClipRect();
        return hit;
    }

    private static ImColor8 Hex8(uint hex, byte a = 255) => new((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, a);

    /// <summary>A button lit when <paramref name="on"/>: the A2 theme's "on", an amber edge and amber text on the plain surface.</summary>
    private static bool OnButton(string label, bool on, bool disabled = false)
    {
        if (on)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ThAmber);
            ImGui.PushStyleColor(ImGuiCol.Border, ThAmber);
        }
        if (disabled)
            ImGui.BeginDisabled();
        var hit = ImGui.Button(label);
        if (disabled)
            ImGui.EndDisabled();
        if (on)
            ImGui.PopStyleColor(2);
        return hit && !disabled;
    }

    /// <summary>A row of a list (bodies, rooms) lit cyan while <paramref name="on"/>: the theme's colour for what is picked.</summary>
    private static bool PickButton(string label, bool on)
    {
        if (on)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, ThCyanFill);
            ImGui.PushStyleColor(ImGuiCol.Border, ThCyan);
        }
        var hit = ImGui.Button(label);
        if (on)
            ImGui.PopStyleColor(2);
        return hit;
    }

    /// <summary>The theme's main action (amber, dark text); <see cref="PrimaryButton"/> for a string label.</summary>
    private static bool SdPrimary(string label)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, ThAmber);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThAmberHot);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThAmber);
        ImGui.PushStyleColor(ImGuiCol.Text, ThAmberInk);
        ImGui.PushStyleColor(ImGuiCol.Border, ThAmber);
        var hit = ImGui.Button(label);
        ImGui.PopStyleColor(5);
        return hit;
    }

    /// <summary>
    /// The inspector's subject (Sean, 2026-12-04, UI review step 2 E): the picked thing's name in the title face, bright and a size over
    /// the section headings, and whether it fits (green) or what to look at (amber). The section's help folds into its "?".
    /// </summary>
    private static void Subject(string name, string status = "", bool? ok = null)
    {
        ImGui.PushFont(FontHead, 22);
        ImGuiSafe.TextColored(ThText, name.ToUpperInvariant());
        ImGui.PopFont();
        if (status.Length > 0)
        {
            ImGui.SameLine(0, 8);
            var y = ImGui.GetCursorPosY();
            ImGui.SetCursorPosY(y + 5);
            ImGui.PushFont(FontMono, 12);
            ImGuiSafe.TextColored(ok is null ? ThDim : ok.Value ? ThGood : ThWarn, status);
            ImGui.PopFont();
        }
        TipAnchor();
    }

    /// <summary>
    /// A folded group of the inspector, its header showing its values in short while folded ("recess 15 cm, double glazed"), so most
    /// settings stay out of the way until wanted (UI review step 2 E).
    /// </summary>
    private static bool Group(string title, string summary, string id, bool open = false)
    {
        var label = summary.Length > 0 ? $"{title}:  {summary}###sdg{id}" : $"{title}###sdg{id}";
        return Fold(label, open);
    }

    /// <summary>The inspector's foot: a rule, then Delete alone, red, at the right (UI review step 2 E). True when pressed.</summary>
    private bool DeleteFooter(string label = "Delete", string id = "")
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        var w = ImGui.CalcTextSize(label).X + 2 * ImGui.GetStyle().FramePadding.X;
        ImGui.SetCursorPosX(MathF.Max(ImGui.GetCursorPosX(), ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - w));
        ImGui.PushStyleColor(ImGuiCol.Button, new float4(0, 0, 0, 0));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThBadFill);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThBadFillHot);
        ImGui.PushStyleColor(ImGuiCol.Border, ThBadFill);
        ImGui.PushStyleColor(ImGuiCol.Text, ThBad);
        var hit = ImGui.Button($"{label}##sddel{id}");
        ImGui.PopStyleColor(5);
        return hit;
    }

    /// <summary>
    /// The top bar (Sean, 2026-12-04, UI review step 1 B): on the left Back, the title, the design's name and the tabs; on the right
    /// Undo, Redo, a File menu (New from..., Load, Save as, Design file) and Save, the screen's main action. Docked to a ship, Back
    /// gives way to APPLY TO SHIP and CANCEL on the right. A Planner Console's slicer keeps Undo, Redo and Back (SlicerBar).
    /// </summary>
    private void DrawSdBar(float width)
    {
        var docked = ShipDesignerDock != null && ShipDesignerPlanner == null;
        var barY = ImGui.GetCursorScreenPos().Y;
        if (!docked && ShipDesignerPlanner == null)
        {
            if (ImGui.Button("< Back [Esc]##sdback"u8))
                CloseShipDesigner();
            if (MainMenu)
            {
                ImGui.SameLine();
                DesignerSwitcher(_sdGround ? "vehicle" : "ship"); // hop to another designer (UiDesigners.cs)
            }
            ImGui.SameLine(0, 14 * _scale);
        }
        var titleY = ImGui.GetCursorPosY();
        ImGui.PushFont(FontHead, 20);
        ImGui.SetCursorPosY(titleY + 1 * _scale);
        ImGui.Text(_sdGround ? "VEHICLE DESIGNER"u8 : "SHIP DESIGNER"u8);
        ImGui.PopFont();
        ImGui.SameLine();
        ImGui.SetCursorPosY(titleY);
        if (_sdLoaded)
        {
            // The design's name: click it to rename (Karl, 2026-11-27); kept in the design, so it saves with it.
            ImGui.PushStyleColor(ImGuiCol.Text, SdDimText);
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new float4(0, 0, 0, 0));
            ImGui.PushStyleColor(ImGuiCol.Border, new float4(0, 0, 0, 0));
            TextBox("designname", Str(S, "name"), v => Cmd(new JsonObject { ["op"] = "rename", ["name"] = v }), "Ship name", 180 * _scale);
            ImGui.PopStyleColor(3);
            if (ImGui.IsItemHovered() && !ImGui.IsItemActive())
                ImGuiSafe.SetTooltip("Click to rename");
        }
        else
            ImGuiSafe.TextColored(SdDimText, "loading");
        ImGui.SameLine(0, 22 * _scale);
        // Three tabs and Slice (usability steps 4 and 5, 2026-11-30): Interior holds what Interior, Plan and Room view did, as views over the
        // yard; Exterior (the mode "pieces") holds only what goes on the outside, the furniture being Interior's Fit out.
        // (Sean, 2026-11-30: slicing moved to the Planner Console: the designer keeps the shape, a Planner Console's slicer shows Slice only)
        foreach (var (k, t) in ShipDesignerPlanner != null ? SliceTabs : ShapeTabs)
        {
            var hit = SdBarTab($"{t}##sdm{k}", k == "inside" ? InsideTab : _sdMode == k, barY);
            TabBadge(k switch { "hull" => 0, "pieces" => 1, "inside" => 2, _ => -1 }); // (its count of problems: usability step 7)
            if (hit)
            {
                if (k != "inside")
                    SetMode(k);
                else if (!InsideTab)
                    SetInsideView(_insideLast);
            }
            ImGui.SameLine(0, 18 * _scale);
        }
        // The right-hand group measured (Karl, 2026-11-30: a guessed width ran BACK off the edge at 1600 px), and kept clear of the
        // fps counter in the screen's corner (Sean, 2026-12-04: it drew over BACK).
        if (ShipDesignerPlanner != null)
        {
            SlicerBar(width);
            return;
        }
        var st = ImGui.GetStyle();
        float Btn(string t) => ImGui.CalcTextSize(t).X + 2 * st.FramePadding.X + st.ItemSpacing.X;
        var fileW = ImGui.CalcTextSize("File").X + 3 * st.FramePadding.X + 10 * _scale;
        var groupW = Btn("Undo") + Btn("Redo") + fileW + st.ItemSpacing.X + Btn("Save")
            + (docked ? Btn("APPLY TO SHIP") + Btn("CANCEL [Esc]") : 0) + st.WindowPadding.X + FpsCounter.Width;
        var right = ImGui.GetWindowPos().X + width - groupW;
        ImGui.SameLine(MathF.Max(ImGui.GetCursorPosX() + 20 * _scale, right - ImGui.GetWindowPos().X));
        ImGui.SetCursorPosY(titleY);
        if (OnButton("Undo##sdundo", false, !_canUndo))
            Take(_sd!.Undo());
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGuiSafe.SetTooltip("Ctrl+Z (Ctrl+C, Ctrl+X, Ctrl+V copy, cut and paste what is picked)");
        ImGui.SameLine();
        if (OnButton("Redo##sdredo", false, !_canRedo))
            Take(_sd!.Redo());
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGuiSafe.SetTooltip("Ctrl+Y or Ctrl+Shift+Z");
        ImGui.SameLine();
        FileMenu(fileW);
        ImGui.SameLine();
        if (docked ? ImGui.Button("Save##sdsave"u8) : SdPrimary("Save##sdsave"))
            SaveDesignAs(null);
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Saves this design under its name in your ShipDesigns folder, so Creative can spawn it (one of that name is replaced)");
        if (!docked)
            return;
        ImGui.SameLine();
        if (SdPrimary("APPLY TO SHIP##sdapply"))
            ShipDesignerTestApply();
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Rebuilds the docked ship as this design, where it lies, and closes the designer");
        ImGui.SameLine();
        if (ImGui.Button("CANCEL [Esc]##sdcancel"u8))
            CloseShipDesigner();
    }

    /// <summary>A tab of the bar: its name in the title face, upper case, dim; the open one bright with an amber line under it at the
    /// bar's foot. True when clicked.</summary>
    private bool SdBarTab(string label, bool on, float barY)
    {
        var cut = label.IndexOf("##", StringComparison.Ordinal);
        var text = (cut < 0 ? label : label[..cut]).ToUpperInvariant();
        ImGui.PushFont(FontHead, 17);
        var ts = ImGui.CalcTextSize(text);
        var h = ImGui.GetFrameHeight();
        var at = ImGui.GetCursorScreenPos();
        var hit = ImGui.InvisibleButton(label, new float2(ts.X + 4 * _scale, h));
        var hot = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var tp = new float2(at.X + 2 * _scale, at.Y + (h - ts.Y) * 0.5f);
        dl.AddText(tp, Sd8(on || hot ? ThText : ThDim), text);
        ImGui.PopFont();
        if (on)
        {
            var foot = barY - 9 * _scale + 44 * _scale; // (the bar's foot: DrawShipDesigner sets the cursor 9 px into a 44 px bar)
            dl.AddRectFilled(new float2(at.X, foot - 2.5f * _scale), new float2(at.X + ts.X + 4 * _scale, foot), Sd8(ThAmber));
        }
        return hit;
    }

    /// <summary>A button that opens a menu: its name and the theme's drop arrow at its right end, <paramref name="w"/> wide. True when clicked.</summary>
    private bool MenuButton(string label, float w)
    {
        var hit = ImGui.Button(label, new float2(w, 0));
        var mn = ImGui.GetItemRectMin();
        var mx = ImGui.GetItemRectMax();
        var r = 3.5f * _scale;
        var c = new float2(mx.X - ImGui.GetStyle().FramePadding.X - r, (mn.Y + mx.Y) * 0.5f);
        ImGui.GetWindowDrawList().AddTriangleFilled(new float2(c.X - r, c.Y - r * 0.5f), new float2(c.X + r, c.Y - r * 0.5f), new float2(c.X, c.Y + r * 0.6f), Sd8(ThDim));
        return hit;
    }

    /// <summary>The bar's File menu: New from... (the starts' picture grid, opened as its own popup), Load, Save as and Design file.</summary>
    private void FileMenu(float w)
    {
        var openStart = false;
        var at = ImGui.GetCursorScreenPos();
        if (MenuButton("File##sdfile", w))
            ImGui.OpenPopup("##sdfilemenu"u8);
        ImGui.SetNextWindowPos(new float2(at.X + w, at.Y + ImGui.GetFrameHeight() + 4 * _scale), ImGuiCond.Always, new float2(1, 0));
        ImGui.SetNextWindowSizeConstraints(new float2(170 * _scale, 0), new float2(float.MaxValue, float.MaxValue));
        if (ImGui.BeginPopup("##sdfilemenu"u8))
        {
            BarMenuOpen();
            if (ImGui.Selectable("New from...##sdfmnew"u8))
                openStart = true;
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("Start again from a shipped design (Undo brings this one back)");
            if (ImGui.Selectable("Load...##sdfmload"u8))
            {
                _sdDlgKind = 1;
                _sdSaved = ShipDesignStore.List().FindAll(x => x.Ground == _sdGround); // (each designer loads its own kind: a ship or a ground vehicle)
                _sdFileMsg = "";
                _sdFileOpen = true;
            }
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("Opens a design you saved (your ShipDesigns folder) or a shipped one, in place of this one");
            if (ImGui.Selectable("Save as...##sdfmsaveas"u8))
            {
                _sdSaveName ??= new ImInputString(120);
                ImGuiSafe.SetInput(_sdSaveName, DesignNameOf(_sd!.Save()));
                _sdDlgKind = 2;
                _sdFileMsg = "";
                _sdFileOpen = true;
            }
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("Saves this design under a name you give it (and renames it)");
            if (ImGui.Selectable("Design file...##sdfmfile"u8))
            {
                _sdFileText ??= new ImInputString(1 << 21);
                ImGuiSafe.SetInput(_sdFileText, _sd!.Save());
                _sdFileMsg = "";
                _sdDlgKind = 0;
                _sdFileOpen = true;
            }
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("The design as text, to copy out or paste one in");
            ImGui.EndPopup();
        }
        if (openStart)
            ImGui.OpenPopup("##sdstartpop"u8);
        // "New from..." (Karl, 2026-11-29): a grid of the starts, each its picture (StartThumbs, made one a frame while this is open), name and role.
        var tileW = 172 * _scale;
        var vp = ImGui.GetMainViewport();
        var cols = Math.Max(1, Math.Min(4, (int)((vp.WorkSize.X - 40 * _scale) / (tileW + 8 * _scale))));
        var popW = cols * (tileW + ImGui.GetStyle().ItemSpacing.X) + 2 * ImGui.GetStyle().WindowPadding.X + ImGui.GetStyle().ScrollbarSize;
        ImGui.SetNextWindowPos(new float2(at.X + w, at.Y + ImGui.GetFrameHeight() + 4 * _scale), ImGuiCond.Always, new float2(1, 0));
        ImGui.SetNextWindowSizeConstraints(new float2(popW, 0), new float2(popW, vp.WorkSize.Y * 0.75f));
        var startOpen = ImGui.BeginPopup("##sdstartpop"u8);
        _sdStartOpen = startOpen;
        if (startOpen && _sdStartClose)
            ImGui.CloseCurrentPopup();
        _sdStartClose = false;
        if (!startOpen)
            return;
        StartThumbs.Want();
        ImGui.PushFont(FontHead, 16);
        ImGuiSafe.TextColored(SdDimText, "NEW FROM A SHIPPED DESIGN");
        ImGui.PopFont();
        var roles = Arr(CAT, "startRoles").Select(r => r.GetString() ?? "").ToList();
        var n = 0;
        foreach (var s in Arr(CAT, "starts"))
        {
            var name = s.GetString()!;
            if (n % cols != 0)
                ImGui.SameLine();
            if (StartTile(name, n < roles.Count ? roles[n] : "", tileW))
            {
                Cmd(new JsonObject { ["op"] = "start", ["name"] = name });
                Select(null, 0);
                _sdFramePending = true;
                ImGui.CloseCurrentPopup();
            }
            n++;
        }
        ImGui.EndPopup();
    }

    /// <summary>The bar's right-hand group as a Planner Console's slicer: Undo and Redo (of cuts and slice settings), and BACK, which keeps the slice for the works.</summary>
    private void SlicerBar(float width)
    {
        var st = ImGui.GetStyle();
        float Btn(string t) => ImGui.CalcTextSize(t).X + 2 * st.FramePadding.X + st.ItemSpacing.X;
        var groupW = Btn("Undo") + Btn("Redo") + Btn("BACK [Esc]") + st.WindowPadding.X + FpsCounter.Width;
        var right = ImGui.GetWindowPos().X + width - groupW;
        ImGui.SameLine(MathF.Max(ImGui.GetCursorPosX() + 20 * _scale, right - ImGui.GetWindowPos().X));
        if (OnButton("Undo##sdundo", false, !_canUndo))
            Take(_sd!.Undo());
        ImGui.SameLine();
        if (OnButton("Redo##sdredo", false, !_canRedo))
            Take(_sd!.Redo());
        ImGui.SameLine();
        if (ImGui.Button("BACK [Esc]##sdback"u8))
            CloseShipDesigner();
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Keeps this slice for this works and goes back to the planner");
    }

    private static readonly (string, string)[] ShapeTabs = [("hull", "Hull"), ("pieces", "Exterior"), ("inside", "Interior")];
    private static readonly (string, string)[] SliceTabs = [("slice", "Slice")];

    private static string DesignNameOf(string json)
    {
        try
        {
            return ShipDesigner.ShipDesign.FromJson(json).Name;
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or System.Text.Json.JsonException or KeyNotFoundException or ArgumentException)
        {
            Console.WriteLine($"[ship designer] its name isn't read: {ex.Message}");
            return "Ship";
        }
    }

    /// <summary>Saves the open design in the ShipDesigns folder, under <paramref name="newName"/> (renaming it first) or, null, its own name.</summary>
    private void SaveDesignAs(string? newName)
    {
        if (newName != null)
            Cmd(new JsonObject { ["op"] = "rename", ["name"] = newName });
        var json = _sd!.Save();
        var name = DesignNameOf(json);
        Toast(ShipDesignStore.Keep(name, json) ? $"Saved as {ShipDesignStore.FileOf(name)}: Sandbox Creative's parts menu lists it under Designs." : "Not saved: the file couldn't be written (see the log).");
    }

    private void DesignFileDialog()
    {
        if (_sdDlgKind != 0)
        {
            DesignListDialog();
            return;
        }
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.WorkPos + vp.WorkSize * 0.5f, ImGuiCond.Always, new float2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new float2(MathF.Min(760 * _scale, vp.WorkSize.X - 40), MathF.Min(560 * _scale, vp.WorkSize.Y - 40)));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(14 * _scale, 12 * _scale));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, SdPanel);
        if (ImGui.Begin("Design file##sdfiledlg"u8, ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove))
        {
            ImGuiSafe.TextColoredWrapped(SdDimText, "The design as JSON. Copy it to keep it (the game will read this file), or paste one in and load it.");
            var avail = ImGui.GetContentRegionAvail();
            var box = new float2(avail.X, avail.Y - 60 * _scale);
            ImGui.InputTextMultiline("##sdjson"u8, _sdFileText!, in box, ImGuiInputTextFlags.None, null!, IntPtr.Zero);
            if (ImGui.Button("Copy##sdcopy"u8))
            {
                SafeClipboard.Sink(ImGuiSafe.Text(_sdFileText!));
                _sdFileMsg = "Copied.";
            }
            ImGui.SameLine();
            if (ImGui.Button("Load this text##sdload"u8))
            {
                var a = Cmd(new JsonObject { ["op"] = "load", ["json"] = ImGuiSafe.Text(_sdFileText!) });
                var err = Str(a, "error");
                _sdFileMsg = err.Length > 0 ? "Not loaded: " + err : "Loaded.";
                if (err.Length == 0)
                {
                    Select(null, 0);
                    _sdFramePending = true;
                }
            }
            ImGui.SameLine();
            if (ImGui.Button("Close##sdclose"u8))
                _sdFileOpen = false;
            if (_sdFileMsg.Length > 0)
                ImGuiSafe.TextColored(SdDimText, _sdFileMsg);
        }
        ImGui.End();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    /// <summary>The Load list (saved and shipped designs, click one to open it) and the Save as name box.</summary>
    private void DesignListDialog()
    {
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.WorkPos + vp.WorkSize * 0.5f, ImGuiCond.Always, new float2(0.5f, 0.5f));
        var h = _sdDlgKind == 1 ? 480 * _scale : 170 * _scale;
        ImGui.SetNextWindowSize(new float2(MathF.Min(460 * _scale, vp.WorkSize.X - 40), MathF.Min(h, vp.WorkSize.Y - 40)));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(14 * _scale, 12 * _scale));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, SdPanel);
        if (ImGui.Begin(_sdDlgKind == 1 ? "Load a design##sdlistdlg" : "Save as##sdlistdlg", ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove))
        {
            if (_sdDlgKind == 1)
            {
                ImGuiSafe.TextColoredWrapped(SdDimText, "Click a design to open it. The one open now is replaced (Undo brings it back).");
                var avail = ImGui.GetContentRegionAvail();
                if (ImGui.BeginChild("##sdlist"u8, new float2(avail.X, avail.Y - 36 * _scale)))
                {
                    var n = 0;
                    foreach (var d in _sdSaved ?? [])
                    {
                        if (d.Current)
                            continue; // the working copy (shipdesign.json) is what is open already
                        var label = d.Name + (d.Shipped ? "  (shipped)" : "") + "##sdl" + n++;
                        if (ImGui.Selectable(label))
                        {
                            var a = Cmd(new JsonObject { ["op"] = "load", ["json"] = d.Json });
                            var err = Str(a, "error");
                            _sdFileMsg = err.Length > 0 ? "Not loaded: " + err : "";
                            if (err.Length == 0)
                            {
                                Select(null, 0);
                                _sdFramePending = true;
                                _sdFileOpen = false;
                            }
                        }
                    }
                    if (n == 0)
                        ImGuiSafe.TextColored(SdDimText, "No saved designs yet. Use Save or Save as.");
                }
                ImGui.EndChild();
            }
            else
            {
                ImGuiSafe.TextColoredWrapped(SdDimText, "Name for this design. One of that name in your ShipDesigns folder is replaced.");
                ImGui.SetNextItemWidth(-1);
                var enter = ImGui.InputText("##sdsavename"u8, _sdSaveName!, ImGuiInputTextFlags.EnterReturnsTrue);
                if (ImGui.Button("Save##sdsaveok"u8) || enter)
                {
                    var nm = ImGuiSafe.Text(_sdSaveName!).Trim();
                    if (nm.Length is 0 or > 60)
                        _sdFileMsg = "A name is 1 to 60 characters.";
                    else
                    {
                        SaveDesignAs(nm);
                        _sdFileOpen = false;
                    }
                }
                ImGui.SameLine();
            }
            if (ImGui.Button("Close##sdlistclose"u8))
                _sdFileOpen = false;
            if (_sdFileMsg.Length > 0)
            {
                ImGui.SameLine();
                ImGuiSafe.TextColored(SdDimText, _sdFileMsg);
            }
        }
        ImGui.End();
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    // ---------- controls that apply on release (the page's slider, num, colour)

    private readonly Dictionary<string, float> _sdHeld = [];
    private readonly Dictionary<string, float3> _sdHeldColour = [];
    private readonly Dictionary<string, ImInputString> _sdTexts = [];
    private string? _sdTextEditing;

    /// <summary>
    /// A slider whose command goes when it is let go (Karl, 2026-11-24: dragging lagged); dragging only moves the shown value.
    /// <paramref name="v"/> in the slider's own units (cm, %, m), snapped to <paramref name="step"/>.
    /// </summary>
    /// <summary>
    /// A slider whose command goes when it is let go. With <paramref name="def"/> (in the slider's own units, from the catalogue's
    /// defaults) a reset button follows it; <paramref name="onReset"/>, when given, sends the default instead of <paramref name="done"/>.
    /// </summary>
    /// <summary>Sliders whose current press was a double-click reset: what the rest of that press drags is dropped.</summary>
    private readonly HashSet<string> _sdResetHold = [];

    private void Slider(string label, double v, double min, double max, double step, string unit, Action<double> done, string id = "",
        double? def = null, Action<double>? onReset = null)
    {
        var key = label + "##sl" + id;
        var shown = _sdHeld.TryGetValue(key, out var held) ? held : (float)v;
        Label(label);
        ImGui.SetNextItemWidth(-1);
        var fmt = (step >= 1 ? "%.0f" : step >= 0.1 ? "%.1f" : "%.2f") + unit.Replace("%", "%%");
        // A value off its default reads amber; a double-click, or right click > Reset, puts the default back (Sean, 2026-12-04, UI
        // review step 2 E: the "R" button after each slider went). With a default the slider takes no typed value (a double-click
        // would open its text box).
        var off = def is { } d0 && Math.Abs(shown - d0) > Math.Max(step, 1e-6) * 0.5;
        if (off)
            ImGui.PushStyleColor(ImGuiCol.Text, ThAmber);
        ImGui.SliderFloat("##" + key, ref shown, (float)min, (float)Math.Max(min, max), fmt,
            ImGuiSliderFlags.AlwaysClamp | (def is null ? ImGuiSliderFlags.None : ImGuiSliderFlags.NoInput));
        if (off)
            ImGui.PopStyleColor();
        if (step > 0)
            shown = (float)(Math.Round(shown / step) * step);
        // A double-click's second press grabs the slider too, and it would write the mouse's place on every frame the button stays
        // down and send it on release: the reset is sent on the press and the rest of that hold is dropped (_sdResetHold).
        if (def is { } dd && off && ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
        {
            _sdResetHold.Add(key);
            _sdHeld.Remove(key);
            (onReset ?? done)(dd);
        }
        if (_sdResetHold.Contains(key))
        {
            if (!ImGui.IsItemActive())
                _sdResetHold.Remove(key);
        }
        else if (ImGui.IsItemActive())
            _sdHeld[key] = shown;
        else if (ImGui.IsItemDeactivatedAfterEdit())
        {
            _sdHeld.Remove(key);
            done(shown);
        }
        else
            _sdHeld.Remove(key);
        if (def is not { } d)
            return;
        if (ImGui.IsItemHovered() && !ImGui.IsItemActive())
            ImGuiSafe.SetTooltip(off ? $"Default {d}{unit}: double-click or right click to reset" : "At its default");
        if (ImGui.BeginPopupContextItem("##rsm" + key))
        {
            if (ImGui.Selectable($"Reset to {d}{unit}##rsi{key}"))
                (onReset ?? done)(d);
            ImGui.EndPopup();
        }
    }

    /// <summary>A default from the catalogue in slider units (x scale).</summary>
    private double Dflt(string kind, string key, double scale = 1) => Math.Round(D(Get(Get(CAT, "defaults"), kind), key) * scale * 1e6) / 1e6;

    /// <summary>The catalogue's defaults for those keys, as a command's fields.</summary>
    private (string, JsonNode?)[] DfltOf(string kind, params string[] keys)
    {
        var k = Get(Get(CAT, "defaults"), kind);
        return keys.Select(x => (x, k.TryGetProperty(x, out var e) ? JsonNode.Parse(e.GetRawText()) : null)).ToArray();
    }

    /// <summary>A section's Reset all button.</summary>
    private bool ResetAll(string id, string title)
    {
        var hit = ImGui.SmallButton("Reset all##ra" + id);
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip(title);
        return hit;
    }

    /// <summary>A number box that applies when it is left or Enter is pressed.</summary>
    private void Num(string id, double v, Action<double> set, double step = 0.05, float width = 0)
    {
        var key = "##num" + id;
        var shown = _sdHeld.TryGetValue(key, out var held) ? held : (float)v;
        ImGui.SetNextItemWidth(width > 0 ? width : -1);
        ImGui.InputFloat(key, ref shown, (float)step, 0, step >= 1 ? "%.0f" : "%.2f", ImGuiInputTextFlags.None);
        if (ImGui.IsItemActive())
            _sdHeld[key] = shown;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            _sdHeld.Remove(key);
            if (float.IsFinite(shown))
                set(shown);
        }
        else if (!ImGui.IsItemActive())
            _sdHeld.Remove(key);
    }

    /// <summary>A colour swatch whose command goes when the picker is let go.</summary>
    private void Colour(string id, string hex, Action<string> set)
    {
        var key = "##col" + id;
        var c = DesignMesh.Hex(hex);
        var col = _sdHeldColour.TryGetValue(key, out var h) ? h : new float3(c.R / 255f, c.G / 255f, c.B / 255f);
        if (ImGui.ColorEdit3(key, ref col, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel))
            _sdHeldColour[key] = col;
        if (_sdHeldColour.ContainsKey(key) && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            _sdHeldColour.Remove(key);
            set($"#{(int)Math.Round(col.X * 255):x2}{(int)Math.Round(col.Y * 255):x2}{(int)Math.Round(col.Z * 255):x2}");
        }
    }

    /// <summary>A text box that applies when it is left.</summary>
    private void TextBox(string id, string value, Action<string> set, string hint = "", float width = -1, int max = 64)
    {
        if (!_sdTexts.TryGetValue(id, out var t))
            _sdTexts[id] = t = new ImInputString(max + 1);
        if (_sdTextEditing != id)
            ImGuiSafe.SetInput(t, value);
        ImGui.SetNextItemWidth(width);
        ImGui.InputTextWithHint("##txt" + id, hint, t, ImGuiInputTextFlags.None);
        if (ImGui.IsItemActive())
            _sdTextEditing = id;
        else if (_sdTextEditing == id)
            _sdTextEditing = null;
        if (ImGui.IsItemDeactivatedAfterEdit())
            set(ImGuiSafe.Text(t));
    }

    // Tips (Karl, 2026-11-30: "there's a lot of settings here, find a way to make them tidier and easier to read"). Help text (Hint)
    // folds into a "?" at the right of its section's heading: hover it to read the section's help, click it to show every tip inline
    // again (the same "?" hides them). A Note says what something is now (sizes, links, what is left to do) and always shows. The web
    // page does the same (index.html, foldTips).
    private static bool _sdTipsOn;
    private static bool _tipAnchored, _tipWinHovered;
    private static int _tipSeq;
    private static float2 _tipMin, _tipMax, _tipWin, _tipClip0, _tipClip1;
    private static ImDrawListPtr _tipDl;
    private static readonly System.Text.StringBuilder _tipText = new();

    /// <summary>
    /// The wheel goes to the innermost scrolling area under the pointer (Karl, 2026-11-30: a gallery in the inspector scrolled only
    /// with the pointer on its scrollbar). ImGui locks the wheel to the window it last scrolled (WheelingWindow) until the pointer
    /// moves 6 px or 0.7 s pass, so wheeling the panel until a gallery slid under a still pointer kept scrolling the panel (then
    /// nothing, at its end); only moving onto the scrollbar broke the lock. When the hovered window is a scrollable one nested inside
    /// the locked one, the lock is dropped, so the next notch scrolls what is under the pointer.
    /// </summary>
    private static unsafe void SdWheelInnermost()
    {
        var g = ImGui.GetCurrentContext();
        var locked = (Brutal.ImGuiApi.Internal.ImGuiWindow*)g.WheelingWindow;
        var hov = g.HoveredWindow;
        if (locked == null || (Brutal.ImGuiApi.Internal.ImGuiWindow*)hov == null || (Brutal.ImGuiApi.Internal.ImGuiWindow*)hov == locked || hov.ScrollMax.Y <= 0)
            return;
        for (var w = hov.ParentWindow; (Brutal.ImGuiApi.Internal.ImGuiWindow*)w != null; w = w.ParentWindow)
            if ((Brutal.ImGuiApi.Internal.ImGuiWindow*)w == locked)
            {
                g.WheelingWindow = default;
                g.WheelingWindowReleaseTimer = 0;
                return;
            }
    }

    private static void Hint(string text)
    {
        var held = _tipAnchored && InTipWin();
        if (_sdTipsOn || !held)
            ImGuiSafe.TextColoredWrapped(SdDimText, text);
        if (!held)
            return;
        if (_tipText.Length > 0)
            _tipText.Append("\n\n");
        _tipText.Append(text);
    }

    private static bool InTipWin()
    {
        var p = ImGui.GetWindowPos();
        return p.X == _tipWin.X && p.Y == _tipWin.Y;
    }

    /// <summary>What something is now (a size, a link, what to click next): shown whether tips are folded or not.</summary>
    private static void Note(string text) => ImGuiSafe.TextColoredWrapped(SdDimText, text);

    /// <summary>The heading just drawn (the last item) takes the help that follows it, up to the next heading.</summary>
    private static void TipAnchor()
    {
        // (The heading's rect is read first: the last section's "?" button, which TipFlush submits, would be the last item after.)
        var r0 = ImGui.GetItemRectMin();
        var r1 = ImGui.GetItemRectMax();
        TipFlush();
        var size = ImGui.GetFrameHeight() * 0.78f;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowSize().X - ImGui.GetStyle().WindowPadding.X - ImGui.GetStyle().ScrollbarSize * 0.5f;
        var cy = (r0.Y + r1.Y) * 0.5f;
        _tipMin = new float2(right - size, cy - size * 0.5f);
        _tipMax = new float2(right, cy + size * 0.5f);
        _tipWin = ImGui.GetWindowPos();
        _tipClip0 = _tipWin;
        _tipClip1 = _tipWin + ImGui.GetWindowSize();
        _tipWinHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.None);
        _tipDl = ImGui.GetWindowDrawList();
        _tipAnchored = true;
        _tipText.Clear();
    }

    /// <summary>Draws the last heading's "?" when help folded into it (or, with tips shown, a lit one to fold them again).</summary>
    private static void TipFlush()
    {
        if (!_tipAnchored)
            return;
        _tipAnchored = false;
        if (_tipText.Length == 0 || (_sdTipsOn && !InTipWin()))
            return; // (a lit "?" only where a click can be taken)
        var visible = _tipMin.Y >= _tipClip0.Y && _tipMax.Y <= _tipClip1.Y;
        if (!visible)
            return;
        var hot = _tipWinHovered && ImGui.IsMouseHoveringRect(_tipMin, _tipMax, false);
        if (InTipWin())
        {
            // A button over the heading's end, so a click on the "?" doesn't also fold the heading (Fold allows the overlap).
            var back = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(_tipMin);
            ImGui.PushID(_tipSeq++);
            ImGui.InvisibleButton("##sdtipq"u8, _tipMax - _tipMin);
            hot = ImGui.IsItemHovered();
            if (ImGui.IsItemClicked())
                _sdTipsOn = !_sdTipsOn;
            ImGui.PopID();
            ImGui.SetCursorScreenPos(back);
            // (back is where the next item goes, past the content's edge when this is the panel's last section: ImGui takes that for
            // a SetCursorPos stretching the window and logs an error at its End. Nothing is stretched, so the mark is cleared.)
            ImGui.Internal.GetCurrentWindow().DC.IsSetPos = false;
        }
        var c = (_tipMin + _tipMax) * 0.5f;
        var rad = (_tipMax.X - _tipMin.X) * 0.5f;
        var on = _sdTipsOn;
        var ring = hot || on ? Sd8(SdAmber) : Sd8(SdDimText);
        ImDrawListExtensions.AddCircleFilled(_tipDl, in c, rad, on ? Hex8(0x4a3a1a) : hot ? Hex8(0x2a3640) : Hex8(0x1c252c), 16);
        ImDrawListExtensions.AddCircle(_tipDl, in c, rad, ring, 16, 1f);
        var q = ImGui.CalcTextSize("?"u8);
        var at = c - q * 0.5f;
        ImDrawListExtensions.AddText(_tipDl, in at, ring, "?");
        if (hot)
            ImGuiSafe.WrappedTooltip(on ? "Tips are shown in the panels. Click to fold them into these marks." : _tipText + "\n\n(Click to show every tip in the panels.)", 320);
    }

    /// <summary>A section's heading: the title face, upper case, dim (the A2 theme's panel heading; UI review step 1 D).</summary>
    private static void H2(string text, string n = "")
    {
        ImGui.Spacing();
        ImGui.PushFont(FontHead, 17);
        ImGuiSafe.TextColored(SdDimText, text.ToUpperInvariant());
        ImGui.PopFont();
        if (n.Length > 0)
        {
            ImGui.SameLine();
            ImGuiSafe.TextColored(SdDimText, n);
        }
        TipAnchor();
    }

    /// <summary>A group's heading: a rule over it and a little air, so groups read apart; the title face, upper case, dim.</summary>
    private static void H3(string text)
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        ImGui.PushFont(FontHead, 15);
        ImGuiSafe.TextColored(SdDimText, text.ToUpperInvariant());
        ImGui.PopFont();
        TipAnchor();
    }

    /// <summary>
    /// A setting's name in the panel's label column, so the controls after it line up (Karl, 2026-11-30); a name too long for the
    /// column stands on its own line and its control takes the line under it.
    /// </summary>
    private void Label(string text)
    {
        var w = LabelW;
        var x0 = ImGui.GetCursorPosX();
        var fits = ImGui.CalcTextSize(text).X + ImGui.GetStyle().ItemSpacing.X <= w;
        if (fits)
            ImGui.AlignTextToFramePadding(); // (level with the control beside it: PC look, step 2)
        ImGuiSafe.TextColored(SdLabel, text);
        if (fits)
            ImGui.SameLine(x0 + w);
    }

    /// <summary>The label column's width: a share of the panel, at most 120 px at scale 1.</summary>
    private float LabelW => MathF.Min(120 * _scale, ImGui.GetContentRegionAvail().X * 0.4f);

    private static float4 SdLabel => ThDim;
}
