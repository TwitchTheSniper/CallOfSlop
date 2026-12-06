using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Ship Designer's panels (the page's leftPanel, stationPanel, profileEditor, connectSection, joinControls, inspector and
/// checks): the same sections, buttons, sliders and hints, in the same order.
/// </summary>
public sealed partial class Ui
{
    private string _shapePick = "New Horizon beam";
    private string _newBody = "Main hull";
    private (int Hull, int I)? _shapeFrom; // the station whose cross-section Copy shape remembered
    private int _styleFrom; // the body whose settings Copy settings remembered

    /// <summary>The Connect tool's settings (the page's cOpt): the section, the numbers by their command keys, and three ticks.</summary>
    private sealed class JoinOpt
    {
        public static readonly string[] Keys = ["w", "h", "wb", "hb", "twist", "rotA", "rotB", "sweepUp", "sweepFore", "bias", "segments", "flare", "buttress",
            "openA", "openB", "leaveA", "leaveB", "leaveForeA", "leaveForeB", "tanA", "tanB"];

        public string Section = "Round";
        public readonly Dictionary<string, double> N = new()
        {
            ["w"] = 1.2, ["h"] = 1.6, ["wb"] = 1.2, ["hb"] = 1.6, ["twist"] = 0, ["rotA"] = 0, ["rotB"] = 0, ["sweepUp"] = 0, ["sweepFore"] = 0, ["bias"] = 0,
            ["segments"] = 6, ["flare"] = 1.6, ["buttress"] = 0.8, ["openA"] = 0.9, ["openB"] = 0.9, ["leaveA"] = 0, ["leaveB"] = 0, ["leaveForeA"] = 0,
            ["leaveForeB"] = 0, ["tanA"] = 0.9, ["tanB"] = 0.9,
        };
        public bool Mirror, Follow, SquareHole;

        public double this[string k] { get => N[k]; set => N[k] = value; }

        public void Into(JsonObject o)
        {
            o["section"] = Section;
            foreach (var (k, v) in N)
                o[k] = k == "segments" ? (int)Math.Round(v) : v;
            o["mirror"] = Mirror;
            o["follow"] = Follow;
            o["squareHole"] = SquareHole;
        }
    }

    private readonly JoinOpt _cOpt = new();
    private (string Section, double W, double H, double Len, int Segments, double Dist, double Slide) _cBody = ("Barrel", 3, 3, 12, 4, 5, 0);

    private static JsonObject C(string op, params (string K, JsonNode? V)[] kv)
    {
        var o = new JsonObject { ["op"] = op };
        foreach (var (k, v) in kv)
            o[k] = v;
        return o;
    }

    private static void Checkbox(string label, bool v, Action<bool> set)
    {
        var x = v;
        if (ImGui.Checkbox(label, ref x))
            set(x);
    }

    private static void Row() => ImGui.SameLine();

    /// <summary>Buttons in a row that wrap at the panel's edge.</summary>
    private static bool WrapButton(string label, bool on = false, bool disabled = false)
    {
        var w = ImGui.CalcTextSize(label.Split("##")[0]).X + ImGui.GetStyle().FramePadding.X * 2;
        var last = ImGui.GetItemRectMax().X;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowWidth() - ImGui.GetStyle().WindowPadding.X;
        if (last + ImGui.GetStyle().ItemSpacing.X + w < right && _wrapInRow)
            ImGui.SameLine();
        _wrapInRow = true;
        return OnButton(label, on, disabled);
    }

    private static bool _wrapInRow;

    /// <summary>
    /// A palette card (Karl, 2026-11-27): the piece's picture (DesignThumbs.cs) with its name under it, wrapping in rows like
    /// <see cref="WrapButton"/>; a socket's card has an amber edge. Until its picture is made it shows the name alone.
    /// </summary>
    private void PieceTile(string name, bool on, bool socket)
    {
        var size = 76 * _scale;
        var font = 12 * _scale;
        var nameH = font * 2 + 4 * _scale;
        var last = ImGui.GetItemRectMax().X;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowWidth() - ImGui.GetStyle().WindowPadding.X;
        if (last + ImGui.GetStyle().ItemSpacing.X + size < right && _wrapInRow)
            ImGui.SameLine();
        _wrapInRow = true;
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton($"##sdpal{name}", new float2(size, size + nameH));
        var hot = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        var p1 = new float2(at.X + size, at.Y + size + nameH);
        var r = 4 * _scale;
        var bg = on ? ThCyanFill : hot ? ThSurfaceHot : SdOff;
        dl.AddRectFilled(at, p1, Sd8(bg), r);
        if (on)
            dl.AddRect(at, p1, Sd8(ThCyan), r, default, 1.5f * _scale); // (picked: the theme's cyan)
        if (socket)
        {
            // A socket's badge: a small amber ring in the top right corner (UI review step 2 H; it was an amber edge round the card).
            var bc = new float2(at.X + size - 8 * _scale, at.Y + 8 * _scale);
            dl.AddCircle(bc, 4 * _scale, Sd8(SdAmber), 14, 1.6f * _scale);
        }
        var pad = size * 0.06f;
        if (DesignThumbs.TryGet(name, out var tex, out var uv0, out var uv1))
            dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, new float2(at.X + pad, at.Y + pad), new float2(at.X + size - pad, at.Y + size - pad),
                new float2(uv0.X, uv0.Y), new float2(uv1.X, uv1.Y), new ImColor8(255, 255, 255, 255));
        // The name, in up to two lines under the picture (split at the space nearest its middle when one line is too wide).
        ImGui.PushFont(default, font);
        var lines = new List<string> { name };
        if (ImGui.CalcTextSize(name).X > size - 4 * _scale && name.Contains(' '))
        {
            var mid = name.Length / 2;
            var cut = Enumerable.Range(0, name.Length).Where(i => name[i] == ' ').MinBy(i => Math.Abs(i - mid));
            lines = [name[..cut], name[(cut + 1)..]];
        }
        dl.PushClipRect(at, p1, true);
        var y = at.Y + size - 2 * _scale + (lines.Count == 1 ? font * 0.5f : 0);
        foreach (var line in lines)
        {
            var w = ImGui.CalcTextSize(line).X;
            dl.AddText(new float2(at.X + Math.Max(2 * _scale, (size - w) / 2), y), Sd8(new float4(0.88f, 0.91f, 0.93f, 1)), line);
            y += font;
        }
        dl.PopClipRect();
        ImGui.PopFont();
    }

    private static void EndRow() => _wrapInRow = false;

    /// <summary>
    /// A named row of buttons (Karl, 2026-11-30: tidier settings): the name in the label column, the buttons after it, wrapping back
    /// to the column's edge, not under the name.
    /// </summary>
    private void ButtonRow(string label, params (string Text, Action Act)[] buttons)
    {
        var hit = Choice(label, [.. buttons.Select(b => (b.Text, false))]);
        if (hit >= 0)
            buttons[hit].Act();
    }

    /// <summary>
    /// A row of choices, the lit ones as <see cref="OnButton"/> (Sean, 2026-12-04, UI review step 1 A: a fixed row of buttons ran off the
    /// panel's edge, hiding a window's Hexagon and Own corners). With a <paramref name="label"/> it sits in the label column and the
    /// buttons wrap back to the column's edge; without, they wrap to where the row began. The index clicked, or -1.
    /// </summary>
    private int Choice(string? label, IReadOnlyList<(string Text, bool On)> opts, bool disabled = false)
    {
        if (label != null)
            Label(label);
        var x0 = ImGui.GetCursorPosX();
        var right = x0 + ImGui.GetContentRegionAvail().X;
        var hit = -1;
        for (var k = 0; k < opts.Count; k++)
        {
            var t = opts[k].Text;
            var cut = t.IndexOf("##", StringComparison.Ordinal);
            var w = ImGui.CalcTextSize(cut < 0 ? t : t[..cut]).X + ImGui.GetStyle().FramePadding.X * 2;
            if (k > 0)
            {
                var last = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X;
                if (last + ImGui.GetStyle().ItemSpacing.X + w <= right)
                    ImGui.SameLine();
                else
                    ImGui.SetCursorPosX(x0);
            }
            if (OnButton(t, opts[k].On, disabled))
                hit = k;
        }
        return hit;
    }

    /// <summary>The piece gallery's filter: "All", "Outside", "Inside" or one group; and its search text.</summary>
    private string _palCat = "All";
    private ImInputString? _palFind;

    /// <summary>The outside groups in the gallery's order (any other group the catalogue names goes after them).</summary>
    private static readonly string[] OutsideGroups = [ShipDesigner.DesignVehicles.Group, "Windows", "Sockets", "Boarding", "Docking", "Hangar", "Drives", "Engines", "Weapons", "Armour", "Systems", "Mining", "Lights"];

    private static string GroupTitle(string g) => g == "Sockets" ? "Windows, docks and hatches" : g == ShipDesigner.DesignVehicles.Group ? "Wheels, power and doors" : g;

    /// <summary>
    /// The Pieces palette as a gallery (Karl, 2026-11-27): filters for outside the hull, inside a room and each category, a search over names
    /// and descriptions, then picture cards (DesignThumbs.cs) under their category headings, outside pieces first. A piece is inside when it
    /// stands on a room's floor (the seat's socket: DesignSeats, DesignFurnishings).
    /// </summary>
    private void PieceGallery(bool insideOnly = false, Action? afterFilter = null)
    {
        var pieces = Arr(CAT, "pieces").ToList();
        bool Inside(JsonElement k) => Str(k, "socket") is "seat" or "interior";
        if (insideOnly)
            pieces = [.. pieces.Where(k => Inside(k) || Str(k, "socket") == "window")]; // (Interior's Fit out: what stands on a floor, and the windows)
        else
            pieces = [.. pieces.Where(k => !Inside(k))]; // (Exterior: only what goes on the outside; furniture is Interior's Fit out: usability step 5)
        var groups = pieces.Select(p => Str(p, "group")).Distinct().ToList();
        int Order(string g) => Array.IndexOf(OutsideGroups, g) is var i and >= 0 ? i : Array.IndexOf(ShipDesigner.DesignFurnishings.Groups, g) is var j and >= 0 ? 100 + j : 200;
        groups = [.. groups.OrderBy(Order)];
        EndRow();
        if (_palCat is "Outside" or "Inside" || (_palCat != "All" && !groups.Contains(_palCat)))
            _palCat = "All";
        // One row (Sean, 2026-12-04, UI review step 2 H): the search, and a drop-down of All and each group (14 filter buttons were here).
        _palFind ??= new ImInputString(48);
        var comboW = MathF.Min(130 * _scale, ImGui.GetContentRegionAvail().X * 0.42f);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - comboW - ImGui.GetStyle().ItemSpacing.X);
        ImGui.InputTextWithHint("##sdpalfind"u8, "Search pieces"u8, _palFind, ImGuiInputTextFlags.None);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(comboW);
        if (ImGui.BeginCombo("##sdpalcat"u8, _palCat, ImGuiComboFlags.HeightLargest))
        {
            if (ImGui.Selectable("All##sdpalfAll", _palCat == "All"))
                _palCat = "All";
            foreach (var g in groups)
                if (ImGui.Selectable($"{g}##sdpalg{g}", _palCat == g))
                    _palCat = g;
            ImGui.EndCombo();
        }
        var find = ImGuiSafe.Text(_palFind).Trim();
        afterFilter?.Invoke();
        var shown = 0;
        // Outside pieces first, then inside ones; a group with both (Lights) shows under each.
        foreach (var inside in new[] { false, true })
        {
            var head = false;
            foreach (var g in groups)
            {
                if (_palCat != "All" && _palCat != g)
                    continue;
                var inG = pieces.Where(p => Str(p, "group") == g && Inside(p) == inside).ToList();
                if (find.Length > 0)
                    inG = [.. inG.Where(p => Str(p, "name").Contains(find, StringComparison.OrdinalIgnoreCase) || Str(p, "desc").Contains(find, StringComparison.OrdinalIgnoreCase) || g.Contains(find, StringComparison.OrdinalIgnoreCase))];
                if (inG.Count == 0)
                    continue;
                if (!head)
                {
                    head = true;
                    ImGui.Separator();
                    H2(inside ? "Inside a room" : "Outside the hull");
                    Hint(insideOnly ? (inside ? "Drag it onto a room's floor in the plan; a door or an Interior window onto the wall two rooms share." : "Drag a Hull window onto a room's outside wall in the plan: its glass goes on the hull straight out from there.") : inside ? "Drop it on the hull by a room (or link it to one): it stands on that room's floor, a wall piece against the nearest wall." :
                        "Drag onto the hull. Sockets (a ring at the corner) cut their opening through the skin and open into a room inside.");
                }
                H2(GroupTitle(g), $"{inG.Count}");
                EndRow();
                foreach (var k in inG)
                {
                    var name = Str(k, "name");
                    var sock = Has(k, "socket") && !inside;
                    PieceTile(name, _paletteDrag?.Kind == name, sock);
                    shown++;
                    if (ImGui.IsItemActivated())
                        PaletteStart(name);
                    if (ImGui.IsItemHovered())
                        ImGuiSafe.WrappedTooltip($"{Str(k, "desc")}\n{(inside ? "in a room" : Has(k, "socket") ? "needs " + Str(k, "needs") : Str(k, "where") == "skin" ? "on the skin" : "on a hull's end")}", 320 * _scale);
                }
                EndRow();
            }
        }
        if (shown == 0)
            Note("No piece matches.");
    }


    /// <summary>The room kinds to draw (the Interior tab), each with its colour.</summary>
    private void RoomKindButtons()
    {
        EndRow();
        foreach (var k in Arr(CAT, "rooms"))
        {
            var name = Str(k, "name");
            var c = DesignMeshHex(Str(k, "colour"));
            var armed = name == _roomKind && _drawing;
            ImGui.PushStyleColor(ImGuiCol.Text, armed ? new float4(1, 1, 1, 1) : new float4(c.X * 0.5f + 0.5f, c.Y * 0.5f + 0.5f, c.Z * 0.5f + 0.5f, 1));
            if (WrapButton($"{name}##sdrk{name}", armed))
            {
                // A kind picked arms drawing (the next drag on the deck lays one); picked again, it stops.
                _drawing = !armed;
                _roomKind = name;
                _sdTip = _drawing ? $"Drag on the deck to draw a {name}. Esc stops." : ModeTip;
            }
            ImGui.PopStyleColor();
            var mn = ImGui.GetItemRectMin();
            var mx = new float2(mn.X + 4 * _scale, ImGui.GetItemRectMax().Y);
            ImDrawListExtensions.AddRectFilled(ImGui.GetWindowDrawList(), in mn, in mx, new ImColor8((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255), 255), 0, default);
            if (ImGui.IsItemHovered())
                ImGuiSafe.WrappedTooltip(Str(k, "desc"), 300 * _scale);
        }
        EndRow();
    }

    private void LeftPanel()
    {
        if (_sdMode == "slice")
        {
            SliceLeftPanel();
            return;
        }
        var rooms = Arr(S, "rooms").ToList();
        if (_sdMode == "hull")
        {
            var hulls = Arr(S, "hulls").ToList();
            H2("Hull bodies", $"{hulls.Count}");
            foreach (var h in hulls)
                if (PickButton($"{Str(h, "name")} - {Arr(h, "stations").Count()} stations{(B(h, "mirror") ? " - pair" : "")}##sdhb{I(h, "id")}", _selKind == "hull" && _selId == I(h, "id")))
                    Select("hull", I(h, "id"));
            ImGui.SetNextItemWidth(150 * _scale);
            if (ImGui.BeginCombo("##sdnewbody"u8, _newBody))
            {
                foreach (var b in Arr(CAT, "bodies"))
                    if (ImGui.Selectable(b.GetString()!, b.GetString() == _newBody))
                        _newBody = b.GetString()!;
                ImGui.EndCombo();
            }
            Row();
            if (ImGui.Button("Add body##sdaddbody"u8))
            {
                Cmd(C("addHull", ("preset", _newBody)));
                Select("hull", I(Arr(S, "hulls").Last(), "id"));
            }
            Hint("Bodies that meet are cut open where they touch (Cut, on each body), so a pod or a dorsal block opens into the main hull.");
            ImGui.Separator();
            ConnectSection();
        }
        else if (_sdMode == "pieces")
        {
            H2("Exterior pieces");
            Hint("Drag a picture onto the hull. Furniture and windows between rooms are in the Interior tab, under Fit out.");
            DesignThumbs.Want(); // (the piece pictures: made over the next frames, then kept)
            PieceGallery(afterFilter: () =>
            {
                // The placing settings fold to one line that shows their values (UI review step 2 H).
                var placing = $"{Fmt(_pieceSize * 100)}%, recess {Fmt(_pieceRecess * 100)} cm, {(_pMirror ? "mirrored" : "no mirror")}{(_pPair ? ", on both" : "")}";
                if (Group("Placing", placing, "lplace"))
                {
                    Checkbox("Mirror on its own body##sdpm", _pMirror, v => _pMirror = v);
                    Checkbox("On a mirrored pair, put it on both##sdpp", _pPair, v => _pPair = v);
                    Slider("Size to place", Math.Round(_pieceSize * 100), 25, 400, 5, "%", v => _pieceSize = v / 100, "ps");
                    Slider("Recess to place", Math.Round(_pieceRecess * 100), 0, 200, 5, " cm", v => _pieceRecess = v / 100, "pr");
                }
            });
        }
        else
            InteriorLeftPanel();
    }

    /// <summary>The Link rooms tool: the passage's kind and the first room clicked (0: none yet).</summary>
    private sealed class SdLink(string kind)
    {
        public string Kind = kind;
        public int From;
    }

    private SdLink? _linking;
    private int _deckBody;
    private bool _fillMirror; // the Fill body with a room tickbox (Karl, 2026-11-28)
    private int _fillCrew, _fillRole; // Fill with rooms (Karl, 2026-12-02): crew (0: from the floor), role (0: the hull's own, else Roles[n - 1])
    private bool _fillKeep;

    /// <summary>
    /// A cutout's sliders: how far the hull cladding keeps clear (reset: auto, from the plates' depth), the hole's size, and a window's
    /// glazing (the inner pane's depth, double glazed or not).
    /// </summary>
    private void CutControls(JsonElement o, Action<(string, JsonNode?)[]> send, string kind, bool glass)
    {
        if (kind == "piece" && !B(o, "cut"))
            return;
        var dk = Get(Get(CAT, "defaults"), kind);
        var auto = Math.Round(D(o, "gapAuto", 0.15) * 100);
        var gap = D(o, "gap", -1);
        Slider(gap < 0 ? "Cladding clearance (auto)" : "Cladding clearance", gap < 0 ? auto : Math.Round(gap * 100), 0, 100, 1, " cm", v => send([("gap", v / 100)]), kind + "gap",
            auto, _ => send([("gap", D(dk, "gap", -1))]));
        if (!(kind == "piece" && Str(o, "socket") == "ramp")) // (a ramp's hole is its own width and length: its Ramp section)
            Slider("Hole size", Math.Round(D(o, "hole", 1) * 100), 50, 250, 5, "%", v => send([("hole", v / 100)]), kind + "hole", Math.Round(D(dk, "hole", 1) * 100),
                _ => send([("hole", D(dk, "hole", 1))]));
        if (!glass)
            return;
        Slider("Depth", Math.Round(D(o, "depth", 0.2) * 100), 5, 100, 1, " cm", v => send([("depth", v / 100)]), kind + "gdepth", Math.Round(D(dk, "depth", 0.2) * 100),
            _ => send([("depth", D(dk, "depth", 0.2))]));
        Checkbox($"Double glazed##sddg{kind}", B(o, "double", true), v => send([("double", v)]));
    }

    private static float3 DesignMeshHex(string hex)
    {
        var c = ShipDesigner.DesignMesh.Hex(hex);
        return new float3(c.R / 255f, c.G / 255f, c.B / 255f);
    }

    private void StationPanel(JsonElement h)
    {
        var hid = I(h, "id");
        var stations = Arr(h, "stations").ToList();
        var i = _selStation;
        Subject(Str(h, "name"), i >= 0 ? $"station {i + 1} of {stations.Count}" : "pick a station ring");
        Label("Name");
        TextBox("hullname" + hid, Str(h, "name"), v => Cmd(C("setHull", ("hull", hid), ("name", v))));
        double hx = D(h, "x"), hy = D(h, "y"), hz = D(h, "z");
        ImGuiSafe.TextColored(SdLabel, "Position x y z"); // (on its own line: three number boxes with - and + don't fit after the label column)
        var w3 = (ImGui.GetContentRegionAvail().X - 2 * ImGui.GetStyle().ItemSpacing.X) / 3;
        Num("hx" + hid, hx, v => Cmd(C("moveHull", ("hull", hid), ("x", v), ("y", hy), ("z", hz))), 0.25, w3);
        Row();
        Num("hy" + hid, hy, v => Cmd(C("moveHull", ("hull", hid), ("x", hx), ("y", v), ("z", hz))), 0.25, w3);
        Row();
        Num("hz" + hid, hz, v => Cmd(C("moveHull", ("hull", hid), ("x", hx), ("y", hy), ("z", v))), 0.25, w3);
        Label("Skin colour");
        Colour("skin" + hid, Str(h, "skin"), v => Cmd(C("setHull", ("hull", hid), ("skin", v))));
        Checkbox("Cut where it meets##sdcut", B(h, "cut"), v => Cmd(C("setHull", ("hull", hid), ("cut", v))));
        Row();
        Checkbox("Mirrored pair##sdmir", B(h, "mirror"), v => Cmd(C("setHull", ("hull", hid), ("mirror", v))));

        void Hs(params (string, JsonNode?)[] kv) => Cmd(C("setHull", [("hull", hid), .. kv]));

        // The shape (Karl, 2026-11-30: tidier): the shape to use, then what to do with it, each row named in the label column. One fold
        // with the picked station's editor and buttons, like Material and Cladding (Karl, 2026-12-01); open until folded.
        if (Fold("Shape##sdfShape", open: true))
            ShapeFold(h, hid, stations, i);

        if (Fold("Material##sdfMaterial"))
        {
            MatCombo("hm" + hid, Str(h, "material", "Painted"), MatNames, v => Hs(("material", v)));
            Row();
            if (ResetAll("hmat", "Material back to its default"))
                Hs(DfltOf("hull", "material"));
            Hint("Painted is the flat look; metals reflect the room and tint the paint. Connections take hull A's material.");
        }

        if (Fold("Cladding##sdfCladding"))
        {
            // Cladding: plates of varied size laid on the skin, raised a few cm, off every opening. Match body follows another body's live.
            var clad = Get(h, "clad");
            var ck = Str(clad, "kind", "Off");
            var hulls = Arr(S, "hulls").ToList();
            var from = I(h, "cladFrom");
            bool Reaches(int a, int b)
            {
                var x = ById(hulls, a);
                for (var n = 0; Found(x) && n <= hulls.Count; n++, x = ById(hulls, I(x, "cladFrom")))
                    if (I(x, "id") == b)
                        return true;
                return false;
            }
            Label("Match body");
            var src = from != 0 ? ById(hulls, from) : default;
            ImGui.SetNextItemWidth(170 * _scale);
            if (ImGui.BeginCombo("##sdcladmatch"u8, Found(src) ? Str(src, "name") : "None"))
            {
                if (ImGui.Selectable("None##sdcmnone"u8, from == 0))
                    Hs(("cladFrom", null));
                foreach (var o in hulls.Where(o => I(o, "id") != hid))
                {
                    var loop = Reaches(I(o, "id"), hid);
                    if (ImGui.Selectable($"{Str(o, "name")}##sdcm{I(o, "id")}", from == I(o, "id"), loop ? ImGuiSelectableFlags.Disabled : ImGuiSelectableFlags.None))
                        Hs(("cladFrom", I(o, "id")));
                }
                ImGui.EndCombo();
            }
            if (ck != "Off")
            {
                // The end caps' plating, each its own tickbox (Karl, 2026-11-27); the body's own even when it matches another's.
                Checkbox("Clad front##sdhcf", B(h, "cladFore", true), v => Hs(("cladFore", v)));
                Row();
                Checkbox("Clad back##sdhca", B(h, "cladAft", true), v => Hs(("cladAft", v)));
                Row();
                Checkbox("Smooth busy areas##sdhcs", B(h, "cladSmooth", false), v => Hs(("cladSmooth", v)));
            }
            if (Found(src))
                Note($"Follows {Str(src, "name")}'s cladding (kind, seed, panel size, depth, material and damage). Set Match body to None for this body's own.");
            else
            {
                ImGui.Text("Style"u8);
                Row();
                MatCombo("sdhck" + hid, ck, ShipDesigner.HullBody.CladKinds, v => Hs(("clad", v)));
                if (ck != "Off")
                {
                    ImGui.Text("Material"u8);
                    Row();
                    MatCombo("hcm" + hid, Str(clad, "material", "Hull"), MatNames.Prepend("Hull"), v => Hs(("cladMaterial", v)));
                    Row();
                    if (ResetAll("hcmat", "Cladding material back to the hull's"))
                        Hs(DfltOf("hull", "cladMaterial"));
                    Slider("Panel size", Math.Round(D(clad, "size", 1.5) * 100), 40, 600, 5, " cm", v => Hs(("cladSize", v / 100)), "hcs", Dflt("hull", "cladSize", 100));
                    var fit = _hullCopies.TryGetValue(hid, out var kc) && kc.Count > 0 ? kc[0].CladFit : 0;
                    if (fit > 0)
                        Note($"{(ck == "Hex" ? "Hex" : "Panel")} size raised to {Math.Round(fit * 100)} cm to fit");
                    Slider("Depth", Math.Round(D(clad, "depth", 1) * 100), 25, 250, 5, "%", v => Hs(("cladDepth", v / 100)), "hcd", Dflt("hull", "cladDepth", 100));
                    if (ResetAll("hcsd", "Panel size and depth back to their defaults"))
                        Hs(DfltOf("hull", "cladSize", "cladDepth"));
                    SeedRow("hcseed", I(clad, "seed", 1), v => Hs(("cladSeed", v)));
                }
            }
            Hint("Plates: flush courses. Heavy: raised belts and fittings. Hex: tiles. Patchwork and Rugged: plates merged at random at random heights. Armour: chamfered slabs. Ribbed: frames over infill bays. Clinker: lapped strakes with ring frames. Corrugated: fluted panels. The depth slider scales the rise; windows and sockets stay bare.");
        }

        if (Fold("Damage##sdfDamage"))
        {
            // Damage (apart from paint's wear): plates missing, tilted and dented, scorched patches, and past 60% dents in the drawn skin.
            Slider("Damage", Math.Round(D(h, "damage") * 100), 0, 100, 1, "%", v => Hs(("damage", v / 100)), "hdmg", Dflt("hull", "damage", 100));
            SeedRow("hdseed", I(h, "damageSeed", 1), v => Hs(("damageSeed", v)));
            if (ResetAll("hdmg", "Damage and its seed back to their defaults"))
                Hs(DfltOf("hull", "damage", "damageSeed"));
            Hint("Plates and tiles go missing, lift or dent; scorch and grime darken patches; past 60% the skin itself dents (drawn only: placement is unchanged). Connections take hull A's.");
        }

        if (Fold("Rounded ends##sdfRoundedends"))
        {
            // Rounded ends: the skin curves into the cap over this radius.
            var rMaxF = Math.Max(0, Math.Floor(D(h, "roundMaxFore") * 20) * 5);
            var rMaxA = Math.Max(0, Math.Floor(D(h, "roundMaxAft") * 20) * 5);
            Slider("Fore radius", Math.Round(Math.Min(D(h, "roundFore"), D(h, "roundMaxFore")) * 100), 0, rMaxF, 5, " cm", v => Hs(("roundFore", v / 100)), "rf", Dflt("hull", "roundFore", 100));
            Slider("Aft radius", Math.Round(Math.Min(D(h, "roundAft"), D(h, "roundMaxAft")) * 100), 0, rMaxA, 5, " cm", v => Hs(("roundAft", v / 100)), "ra", Dflt("hull", "roundAft", 100));
            if (ResetAll("hround", "Both radii back to their defaults"))
                Hs(DfltOf("hull", "roundFore", "roundAft"));
            Hint("0: a hard edge. At most half the end's smallest half-size, and short of the next station.");
        }

        if (Fold("Paint##sdfPaint"))
        {
            // Paint: mostly dark with bold accent areas, over the facets and the cladding plates.
            var pa = Get(h, "paint");
            ImGui.Text("Base"u8);
            Row();
            Colour("base" + hid, Str(h, "skin"), v => Hs(("skin", v)));
            Row();
            ImGui.Text("Accent"u8);
            Row();
            Colour("accent" + hid, Str(pa, "accent", "#d8742a"), v => Hs(("accent", v)));
            Slider("Accent amount", Math.Round(D(pa, "amount") * 100), 0, 100, 1, "%", v => Hs(("accentAmount", v / 100)), "pam", Dflt("hull", "accentAmount", 100));
            var pat = Str(pa, "pattern", "Blocks");
            string[] pats = ["Blocks", "Stripes", "Bands"];
            if (Choice("Pattern", [.. pats.Select(k => ($"{k}##sdpat{k}", pat == k))]) is var hp and >= 0)
                Hs(("pattern", pats[hp]));
            Slider(pat == "Blocks" ? "Block size" : "Stripe width", Math.Round(D(pa, "stripe", 1.5) * 100), 20, 1000, 5, " cm", v => Hs(("stripe", v / 100)), "pst", Dflt("hull", "stripe", 100));
            Slider("Wear", Math.Round(D(pa, "wear") * 100), 0, 100, 1, "%", v => Hs(("wear", v / 100)), "pw", Dflt("hull", "wear", 100));
            if (ResetAll("hpaint", "Accent amount, stripe width and wear back to their defaults"))
                Hs(DfltOf("hull", "accentAmount", "stripe", "wear"));
            SeedRow("pseed", I(pa, "seed", 1), v => Hs(("paintSeed", v)));
            Hint("Blocks: that share of the hull in accent areas of the block size. Stripes run along the ship, bands across it. Wear darkens and varies the tones. Connections take hull A's paint.");
        }

        EndRow(); // (wrapped: four buttons ran off a narrow panel, Remove body cut)
        if (WrapButton("Copy body##sdcopyb"))
            Cmd(C("copyHull", ("hull", hid)));
        if (WrapButton("Copy settings##sdcopys"))
            _styleFrom = hid;
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Remember this body's profile, cladding and paint, to paste onto another");
        if (WrapButton("Paste settings##sdpastes", false, _styleFrom == 0 || _styleFrom == hid))
            Cmd(C("pasteHullStyle", ("hull", hid), ("from", _styleFrom)));
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGuiSafe.SetTooltip(_styleFrom == 0 ? "Copy another body's settings first" : "Take the copied body's settings; this body keeps its place");
        EndRow();
        if (DeleteFooter("Remove body", "b"))
        {
            Cmd(C("delHull", ("hull", hid)));
            Select(null, 0);
        }
    }

    /// <summary>The Shape fold of a hull body: the shape to use, the points, and the picked station's profile and buttons.</summary>
    private void ShapeFold(JsonElement h, int hid, List<JsonElement> stations, int i)
    {
        Hint("Pick a shape, then add a segment at either end or use it on the picked station.");
        Gallery("sdgal", _shapePick, n => _shapePick = n);
        ButtonRow("Add segment", ("At bow##sdsb", () => Cmd(C("addStationFront", ("hull", hid), ("preset", _shapePick), ("len", 4)))),
            ("At stern##sdss", () => Cmd(C("addStation", ("hull", hid), ("i", stations.Count - 1), ("preset", _shapePick), ("len", 4)))));
        // Each station keeps its own point count: with a station picked the list changes that one, else every station.
        var one = _selStation >= 0 && _selStation < stations.Count;
        var cur = Arr(stations[one ? _selStation : 0], "p").Count();
        Label(one ? "Points (this)" : "Points (all)");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##sdpts"u8, $"{cur} points ({(cur - 1) * 2 + 2} facets round)"))
        {
            for (var n = 3; n <= 16; n++)
                if (ImGui.Selectable($"{n} points ({(n - 1) * 2 + 2} facets round)", n == cur))
                    Cmd(one ? C("points", ("hull", hid), ("i", _selStation), ("n", n)) : C("points", ("hull", hid), ("n", n)));
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip(one ? "Points on this station's half profile (pick no station to set every station)." : "Points on every station's half profile (pick a station to set only that one).");
        if (i >= 0 && i < stations.Count)
        {
            var s = stations[i];
            H3($"Station {i + 1}");
            ProfileEditor(h, i);
            Label("Along (z m)");
            Num("stz" + hid + "." + i, D(s, "z"), v => Cmd(C("moveStation", ("hull", hid), ("i", i), ("z", v))), 0.25);
            Checkbox("Move the point on every station##sdall", _allStations, v => _allStations = v);
            ButtonRow("Station", ("Use shape##sduse", () => Cmd(C("section", ("hull", hid), ("i", i), ("preset", _shapePick)))),
                ("Split after##sdsplit", () => Cmd(C("addStation", ("hull", hid), ("i", i)))),
                ("Remove##sddelst", () =>
                {
                    Cmd(C("delStation", ("hull", hid), ("i", i)));
                    _selStation = -1;
                    Rebuild();
                }));
            ButtonRow("Size", [.. new[] { ("Wider", 1.1, 1.0), ("Narrower", 0.9, 1.0), ("Taller", 1.0, 1.1), ("Lower", 1.0, 0.9), ("Bigger", 1.1, 1.1), ("Smaller", 0.9, 0.9) }
                .Select(x => ($"{x.Item1}##sdsc{x.Item1}", (Action)(() => Cmd(C("scaleStation", ("hull", hid), ("i", i), ("sx", x.Item2), ("sy", x.Item3))))))]);
            ButtonRow("Move", ("Up##sdshUp", () => Cmd(C("shiftStation", ("hull", hid), ("i", i), ("dy", 0.25)))),
                ("Down##sdshDown", () => Cmd(C("shiftStation", ("hull", hid), ("i", i), ("dy", -0.25)))));
            if (_shapeFrom is { } sf)
                ButtonRow("Profile", ("Copy##sdcpsh", () => _shapeFrom = (hid, i)), ("Paste##sdpssh", () => Cmd(C("pasteShape", ("hull", hid), ("i", i), ("fromHull", sf.Hull), ("from", sf.I)))));
            else
                ButtonRow("Profile", ("Copy##sdcpsh", () => _shapeFrom = (hid, i)));
        }
    }

    /// <summary>Which folds are open, by their id (the label's "##" or "###" part, else the whole label).</summary>
    private static readonly Dictionary<string, bool> _folds = [];

    /// <summary>
    /// A folding section of an inspector (its look: material, cladding, paint...), closed to start unless asked open (the shape). Drawn
    /// as a plain bar (Sean, 2026-12-04, UI review step 1 D: the theme's surface, dim text, no blue bar), the width of the panel's
    /// content so it ends on the sliders' line (ImGui's own header ran into the panel's padding).
    /// </summary>
    private static bool Fold(string label, bool open = false)
    {
        ImGui.Spacing();
        var cut = label.IndexOf("##", StringComparison.Ordinal);
        var text = cut < 0 ? label : label[..cut];
        var key = cut < 0 ? label : label[cut..].TrimStart('#');
        if (!_folds.TryGetValue(key, out var isOpen))
            _folds[key] = isOpen = open;
        var at = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var h = ImGui.GetFrameHeight();
        ImGui.SetNextItemAllowOverlap(); // (the "?" at its end takes its own clicks: TipFlush)
        if (ImGui.InvisibleButton("##fold" + key, new float2(w, h)))
            _folds[key] = isOpen = !isOpen;
        var hot = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(at, at + new float2(w, h), Sd8(hot ? ThSurfaceHot : ThSurface), 2);
        var r = h * 0.16f;
        var c = new float2(at.X + h * 0.5f, at.Y + h * 0.5f);
        if (isOpen)
            dl.AddTriangleFilled(new float2(c.X - r, c.Y - r * 0.5f), new float2(c.X + r, c.Y - r * 0.5f), new float2(c.X, c.Y + r * 0.6f), Sd8(ThDim));
        else
            dl.AddTriangleFilled(new float2(c.X - r * 0.5f, c.Y - r), new float2(c.X - r * 0.5f, c.Y + r), new float2(c.X + r * 0.6f, c.Y), Sd8(ThDim));
        dl.PushClipRect(at, at + new float2(w - h, h), true);
        dl.AddText(new float2(at.X + h, at.Y + (h - ImGui.GetTextLineHeight()) * 0.5f), Sd8(hot ? ThText : ThDim), text);
        dl.PopClipRect();
        TipAnchor();
        return isOpen;
    }

    private void SeedRow(string id, int seed, Action<int> set)
    {
        Label("Seed");
        Num(id, seed, v => set((int)Math.Round(v)), 1, 110 * _scale);
        Row();
        if (ImGui.Button($"New pattern##{id}"))
            set(Random.Shared.Next(99999));
    }

    /// <summary>
    /// The section shapes as a drop-down (Karl, 2026-11-30: the gallery took half the panel): the picked shape's picture and name in the
    /// box, and each shape's picture and name in the list. The web page's shapePicker is the same.
    /// </summary>
    private void Gallery(string id, string pick, Action<string> onPick)
    {
        var secs = Arr(CAT, "sections").ToList();
        var lh = ImGui.GetTextLineHeight();
        var box = MathF.Round(lh * 2.2f); // the picture's square in the box and in each row
        var cur = secs.FirstOrDefault(s => Str(s, "name") == pick);
        ImGui.SetNextItemWidth(-1);
        ImGui.SetNextWindowSizeConstraints(new float2(0, 0), new float2(float.MaxValue, (box + ImGui.GetStyle().ItemSpacing.Y) * 8.5f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new float2(box + 8 * _scale, (box - lh) / 2 + 2 * _scale));
        var open = ImGui.BeginCombo("##" + id, pick.Length > 0 ? pick : "Pick a shape", ImGuiComboFlags.HeightLargest);
        ImGui.PopStyleVar();
        var mn = ImGui.GetItemRectMin();
        if (Found(cur))
            ShapeIcon(ImGui.GetWindowDrawList(), Points(cur), new float2(mn.X + 4 * _scale, mn.Y + 2 * _scale), box * 0.8f, Hex8(0xffb02e));
        if (!open)
            return;
        var dl = ImGui.GetWindowDrawList();
        foreach (var s in secs)
        {
            var name = Str(s, "name");
            var on = name == pick;
            if (ImGui.Selectable($"##{id}r{name}", on, ImGuiSelectableFlags.None, new float2(0, box)))
                onPick(name);
            if (on)
                ImGui.SetItemDefaultFocus();
            var p0 = ImGui.GetItemRectMin();
            ShapeIcon(dl, Points(s), p0, box * 0.8f, on ? Hex8(0xffb02e) : Hex8(0x9fb3c0));
            var tp = new float2(p0.X + box + 8 * _scale, p0.Y + (box - lh) / 2);
            ImDrawListExtensions.AddText(dl, in tp, new ImColor8(200, 212, 220, 255), name);
        }
        ImGui.EndCombo();
    }

    private static List<(double H, double Y)> Points(JsonElement s) => Arr(s, "p").Select(q => (q[0].GetDouble(), q[1].GetDouble())).ToList();

    /// <summary>A half profile drawn whole (both sides) in a square of <paramref name="size"/> at <paramref name="p0"/>.</summary>
    private static void ShapeIcon(ImDrawListPtr dl, List<(double H, double Y)> p, float2 p0, float size, ImColor8 col)
    {
        if (p.Count == 0)
            return;
        double w = 0.5, y0 = 1e9, y1 = -1e9;
        foreach (var (x, y) in p)
        {
            w = Math.Max(w, x);
            y0 = Math.Min(y0, y);
            y1 = Math.Max(y1, y);
        }
        var span = Math.Max(w * 2, y1 - y0) * 1.15;
        var sc = size / span;
        var cx = p0.X + size / 0.8f / 2;
        var cy = p0.Y + size / 0.8f * 0.45f + (y0 + y1) / 2 * sc;
        var pts = new List<(double, double)> { (0, p[0].Y) };
        pts.AddRange(p);
        pts.Add((0, p[^1].Y));
        var all = pts.Select(q => new float2((float)(cx + q.Item1 * sc), (float)(cy - q.Item2 * sc))).ToList();
        all.AddRange(pts.AsEnumerable().Reverse().Select(q => new float2((float)(cx - q.Item1 * sc), (float)(cy - q.Item2 * sc))));
        all.Add(all[0]);
        ImDrawListExtensions.AddPolyline(dl, all.ToArray(), col, ImDrawFlags.None, 1.5f);
    }

    // The half profile at one station, drawn whole (both sides), with its neighbours ghosted and the decks across it; drag a point to move it.
    private int _profDrag = -1;
    private double _profSc, _profCy; // the view's scale and middle height, held while a point is dragged
    private (double X, double Y) _profLast;

    private void ProfileEditor(JsonElement h, int i)
    {
        var hid = I(h, "id");
        var stations = Arr(h, "stations").Select(s => Arr(s, "p").Select(q => (X: q[0].GetDouble(), Y: q[1].GetDouble())).ToList()).ToList();
        var W = ImGui.GetContentRegionAvail().X;
        var Hh = W * 230 / 260;
        var pad = 14 * _scale;
        double maxH = 1, y0 = 1e9, y1 = -1e9;
        foreach (var s in stations)
            foreach (var (x, y) in s)
            {
                maxH = Math.Max(maxH, x);
                y0 = Math.Min(y0, y);
                y1 = Math.Max(y1, y);
            }
        var span = Math.Max(maxH * 2, y1 - y0) * 1.12;
        var sc = (Math.Min(W, Hh) - pad * 2) / span;
        var p0 = ImGui.GetCursorScreenPos();
        var cx = p0.X + W / 2;
        var cy = p0.Y + Hh / 2 + (y0 + y1) / 2 * sc;
        // While a point is dragged the view holds still: a scale worked out from the point being moved ran it away from the mouse.
        if (_profDrag >= 0 && _profSc > 0)
        {
            sc = _profSc;
            cy = p0.Y + _profCy;
        }
        float X(double x) => (float)(cx + x * sc);
        float Y(double y) => (float)(cy - y * sc);
        ImGui.InvisibleButton("##sdprof"u8, new float2(W, Hh));
        var dl = ImGui.GetWindowDrawList();
        var pEnd = p0 + new float2(W, Hh);
        ImDrawListExtensions.AddRectFilled(dl, in p0, in pEnd, new ImColor8(14, 19, 23, 255), 4, default);
        void Path(List<(double X, double Y)> p, ImColor8 col, float width)
        {
            var pts = new List<(double X, double Y)> { (0, p[0].Y) };
            pts.AddRange(p);
            pts.Add((0, p[^1].Y));
            var all = pts.Select(q => new float2(X(q.X), Y(q.Y))).ToList();
            all.AddRange(pts.AsEnumerable().Reverse().Select(q => new float2(X(-q.X), Y(q.Y))));
            ImDrawListExtensions.AddPolyline(dl, all.ToArray(), col, ImDrawFlags.None, width);
        }
        if (!Stacked)
            foreach (var d in Arr(S, "decks"))
                foreach (var y in new[] { D(d, "floor"), D(d, "floor") + D(d, "height") })
                {
                    var ly = Y(y - D(h, "y"));
                    for (var x = p0.X; x < p0.X + W; x += 6)
                    {
                        var a = new float2(x, ly);
                        var b = new float2(MathF.Min(x + 3, p0.X + W), ly);
                        ImDrawListExtensions.AddLine(dl, in a, in b, Hex8(0x3c6a52), 1);
                    }
                }
        var ax0 = new float2(cx, p0.Y);
        var ax1 = new float2(cx, p0.Y + Hh);
        ImDrawListExtensions.AddLine(dl, in ax0, in ax1, Hex8(0x33414b), 1);
        if (i > 0)
            Path(stations[i - 1], Hex8(0x5d7383), 1);
        if (i < stations.Count - 1)
            Path(stations[i + 1], Hex8(0x5d7383, 140), 1);
        var cur = stations[i];
        Path(cur, Hex8(0xffb02e), 2);
        var mouse = ImGui.GetIO().MousePos;
        if (ImGui.IsItemActivated())
        {
            _profDrag = -1;
            var best = 9 * _scale;
            for (var k = 0; k < cur.Count; k++)
            {
                var dx = mouse.X - X(cur[k].X);
                var dy = mouse.Y - Y(cur[k].Y);
                var dd = MathF.Sqrt(dx * dx + dy * dy);
                if (dd < best)
                {
                    best = dd;
                    _profDrag = k;
                }
            }
            _dragFirst = true;
            _profSc = sc;
            _profCy = cy - p0.Y;
            _profLast = _profDrag >= 0 ? cur[_profDrag] : default;
        }
        // The hull follows the point live (Karl, 2026-11-27): a command only when the point has moved, which the frame's flush
        // throttles by its cost; letting go sends the last one at once.
        if (ImGui.IsItemActive() && _profDrag >= 0 && _profDrag < cur.Count)
        {
            // The point stops at the view's edges and at the centre line (Karl, 2026-11-27): a mouse far outside the view, or across
            // the middle, no longer carries it out to a spike or mirrors it back out; its height stays between its neighbours', as
            // the model keeps it.
            var mx = Math.Clamp(mouse.X, p0.X, p0.X + W);
            var my = Math.Clamp(mouse.Y, p0.Y, p0.Y + Hh);
            var nx = Math.Max(0.05, (mx - cx) / sc);
            var ny = (cy - my) / sc;
            if (_profDrag > 0)
                ny = Math.Max(ny, cur[_profDrag - 1].Y + 0.05);
            if (_profDrag < cur.Count - 1)
                ny = Math.Min(ny, cur[_profDrag + 1].Y - 0.05);
            cur[_profDrag] = (nx, ny);
            if (Math.Abs(nx - _profLast.X) > 1e-4 || Math.Abs(ny - _profLast.Y) > 1e-4)
            {
                _profLast = (nx, ny);
                DragCmd(C("setPoint", ("hull", hid), ("i", i), ("k", _profDrag), ("h", nx), ("y", ny), ("all", _allStations)));
            }
        }
        if (ImGui.IsItemDeactivated() && _profDrag >= 0)
        {
            _profDrag = -1;
            _profSc = 0;
            Flush();
        }
        for (var k = 0; k < cur.Count; k++)
        {
            var c = new float2(X(cur[k].X), Y(cur[k].Y));
            ImDrawListExtensions.AddCircleFilled(dl, in c, 7 * _scale, Hex8(0x1b2329), 16);
            ImDrawListExtensions.AddCircleFilled(dl, in c, 5.5f * _scale, Hex8(0xffb02e), 16);
            var dx = mouse.X - c.X;
            var dy = mouse.Y - c.Y;
            if (ImGui.IsItemHovered() && dx * dx + dy * dy < 81 * _scale * _scale)
                ImGuiSafe.SetTooltip($"point {k + 1}: {Fmt(cur[k].X)} m out, {Fmt(cur[k].Y)} m up");
        }
        var lab = new float2(p0.X + 8, p0.Y + Hh - ImGui.GetTextLineHeight() - 6);
        ImDrawListExtensions.AddText(dl, in lab, Hex8(0x93a3ad), $"{Fmt(maxH * 2)} m beam - decks dashed");
    }

    // The Connect tool: a first point on a hull, the connection's shape, size and segments, then the second body (a point on one already
    // there, or a new body set out at a distance); the design lofts the connection between. Every change places it again.
    private void ConnectSection()
    {
        H2("Connect");
        var label = _conn?.Step == "a" ? "Click the first point..." : _conn != null ? "Connecting (press to stop)" : "Connect";
        if (OnButton(label + "##sdconn", _conn != null))
        {
            _conn = _conn != null ? null : new ConnState();
            _sdTip = _conn != null ? "Click the hull where the connection starts." : SdTips["hull"];
        }
        if (_conn == null || _conn.Step == "a")
        {
            Hint("Press Connect, click a point on the hull, set the connection, then click the second body or add a new one. A pylon, a strut or a neck out to a nacelle or a pod.");
            return;
        }
        JoinControls(_cOpt, () =>
        {
            if (_conn.JoinId != 0)
                PlaceJoin();
        }, "cn");
        void LiveBody()
        {
            if (_conn!.NewBody)
                PlaceJoin();
        }
        H3("Second object");
        Note("Click another body where the connection should meet it, or add a new body this far out:");
        Gallery("sdbgal", _cBody.Section, n => { _cBody.Section = n; LiveBody(); });
        Slider("Width", _cBody.W, 0.5, 20, 0.25, " m", v => { _cBody.W = v; LiveBody(); }, "bw");
        Slider("Height", _cBody.H, 0.5, 20, 0.25, " m", v => { _cBody.H = v; LiveBody(); }, "bh");
        Slider("Length", _cBody.Len, 1, 80, 0.5, " m", v => { _cBody.Len = v; LiveBody(); }, "bl");
        Slider("Segments", _cBody.Segments, 1, 16, 1, "", v => { _cBody.Segments = (int)v; LiveBody(); }, "bs");
        Slider("Distance", _cBody.Dist, 0, 30, 0.25, " m", v => { _cBody.Dist = v; LiveBody(); }, "bd");
        Slider("Slide along", _cBody.Slide, -40, 40, 0.25, " m", v => { _cBody.Slide = v; LiveBody(); }, "bsl");
        if (ImGui.Button(_conn.NewBody ? "New body placed##sdnb" : "Add new body##sdnb"))
        {
            _conn.NewBody = true;
            _conn.B = null;
            PlaceJoin();
        }
        Row();
        if (ImGui.Button("Done##sdcdone"u8))
        {
            var id = _conn.JoinId;
            _conn = null;
            _sdTip = SdTips["hull"];
            if (id != 0)
                Select("join", id);
        }
    }

    // Places the connection again (the first placing is an undo step, the rest merge into it).
    private void PlaceJoin()
    {
        if (_conn == null || (_conn.B == null && !_conn.NewBody))
            return;
        var op = C("connect", ("a", _conn.A!.DeepClone()), ("replaceJoin", _conn.JoinId), ("replaceHull", _conn.HullId));
        _cOpt.Into(op);
        if (_conn.NewBody)
            op["body"] = new JsonObject { ["section"] = _cBody.Section, ["w"] = _cBody.W, ["h"] = _cBody.H, ["len"] = _cBody.Len, ["segments"] = _cBody.Segments, ["dist"] = _cBody.Dist, ["slide"] = _cBody.Slide };
        else
            op["b"] = _conn.B!.DeepClone();
        var a = Cmd(op, _conn.JoinId != 0);
        if (Str(a, "error").Length > 0)
        {
            Toast(Str(a, "error"));
            return;
        }
        _conn.JoinId = I(a, "id");
        _conn.Step = "set";
        _conn.HullId = _conn.NewBody ? I(Arr(S, "hulls").Last(), "id") : 0;
    }

    private void JoinControls(JoinOpt o, Action apply, string id)
    {
        // Each slider resets to HullJoin's default (the catalogue's), as its own step.
        void Js(string label, string key, double scale, double min, double max, double step, string unit) =>
            Slider(label, Math.Round(o[key] * scale * 1e6) / 1e6, min, max, step, unit, v => { o[key] = v / scale; apply(); }, id + key, Dflt("join", key, scale));
        void All(string rid, params string[] keys)
        {
            if (ResetAll(id + rid, "Every slider here back to its default"))
            {
                foreach (var k in keys)
                    o[k] = Dflt("join", k);
                apply();
            }
        }
        H3("Connection shape");
        Gallery("sdjg" + id, o.Section, n => { o.Section = n; apply(); });
        EndRow();
        EndRow();
        foreach (var (n, label) in new[] { ("TriangleUp", "Triangle up"), ("TriangleDown", "Triangle down"), ("Wedge", "Wedge"), ("Diamond", "Diamond"), ("Hexagon", "Hexagon") })
            if (WrapButton($"{label}##sdjx{id}{n}", o.Section == n))
            {
                o.Section = n;
                apply();
            }
        EndRow();
        Js("Width A", "w", 1, 0.2, 8, 0.1, " m");
        Js("Height A", "h", 1, 0.2, 8, 0.1, " m");
        Js("Width B", "wb", 1, 0.2, 8, 0.1, " m");
        Js("Height B", "hb", 1, 0.2, 8, 0.1, " m");
        Js("Twist", "twist", 1, -180, 180, 1, " deg");
        Js("Rotate end A", "rotA", 1, -180, 180, 1, " deg");
        Js("Rotate end B", "rotB", 1, -180, 180, 1, " deg");
        H3("Arch (how each end leaves its hull)");
        Js("Leave A toward B", "leaveA", 1, -80, 80, 1, " deg");
        Js("Leave A along hull", "leaveForeA", 1, -80, 80, 1, " deg");
        Js("Tangent length A", "tanA", 100, 5, 250, 5, "%");
        Js("Leave B toward A", "leaveB", 1, -80, 80, 1, " deg");
        Js("Leave B along hull", "leaveForeB", 1, -80, 80, 1, " deg");
        Js("Tangent length B", "tanB", 100, 5, 250, 5, "%");
        All("arch", "leaveA", "leaveForeA", "tanA", "leaveB", "leaveForeB", "tanB");
        H3("Sweep and bias");
        Js("Sweep up", "sweepUp", 1, -20, 20, 0.1, " m");
        Js("Sweep fore", "sweepFore", 1, -20, 20, 0.1, " m");
        Js("Thickness bias", "bias", 100, -90, 90, 5, "%");
        Js("Segments", "segments", 1, 1, 24, 1, "");
        All("shape", "w", "h", "wb", "hb", "twist", "rotA", "rotB", "sweepUp", "sweepFore", "bias", "segments");
        H3("Buttress (the cladding where it meets each hull)");
        Js("Flare", "flare", 100, 100, 400, 5, "%");
        Js("Runs up", "buttress", 1, 0, 6, 0.1, " m");
        All("butt", "flare", "buttress");
        Checkbox($"Follow the hull (its base laid onto the skin)##sdfol{id}", o.Follow, v => { o.Follow = v; apply(); });
        H3("Sockets (the hole each end cuts)");
        Checkbox($"Square holes (else oval)##sdsq{id}", o.SquareHole, v => { o.SquareHole = v; apply(); });
        Js("First end", "openA", 100, 0, 150, 5, "%");
        Js("Second end", "openB", 100, 0, 150, 5, "%");
        All("open", "openA", "openB");
        Checkbox($"Mirror to the other side##sdjm{id}", o.Mirror, v => { o.Mirror = v; apply(); });
    }

    /// <summary>The page's material drop-down.</summary>
    /// <summary>
    /// A hangar piece's own controls, as the page's hangarControls (Karl, 2026-11-27: "hangar size doesn't change anything"): a bay's
    /// width, height and depth and its door's width, height and type; a lift platform's or ramp deck's width, length and travel; a docking
    /// arm's or cradle's bay and its spot in the bay. Resets from the catalogue's defaults.hangar[kind].
    /// </summary>
    private void HangarControls(JsonElement p, int pid)
    {
        var kind = Str(p, "kind");
        var dk = Get(Get(Get(CAT, "defaults"), "hangar"), kind);
        if (!Found(dk))
            return;
        void M(string label, string key, double min, double max, double step) =>
            Slider(label, D(p, key), min, max, step, " m", v => Cmd(C("setPiece", ("id", pid), (key, v))), "hg" + key + pid, D(dk, key));
        if (Has(p, "bay"))
        {
            var size = Nums(Get(p, "bay"));
            H3("Hangar bay");
            var match = B(p, "bayMatch");
            // (a roof or belly bay: its door's height runs along its length, fore and aft, and its height is down into the ship)
            var flat = B(p, "bayFlat");
            Checkbox(flat ? $"Match door (width and length)##sdhgm{pid}" : $"Match door (width and height)##sdhgm{pid}", match, v => Cmd(C("setPiece", ("id", pid), ("bayMatch", v))));
            var onFloor = B(p, "bayOnFloor") && I(p, "room") != 0;
            if (!match)
                M("Width", "bayW", ShipDesigner.DesignHangar.BayMinW, ShipDesigner.DesignHangar.BayMaxW, 0.5);
            if (flat && !match)
                M("Length", "bayD", ShipDesigner.DesignHangar.BayMinD, ShipDesigner.DesignHangar.BayMaxD, 0.5);
            if ((flat || !match) && !onFloor)
                M("Height", "bayH", ShipDesigner.DesignHangar.BayMinH, ShipDesigner.DesignHangar.BayMaxH, 0.5);
            if (I(p, "room") != 0)
            {
                // Its floor on the floor of the room it opens into (Karl, 2026-11-27): its height follows (DesignHangar.Fit).
                Checkbox($"Floor on its room's floor##sdhgf{pid}", B(p, "bayOnFloor"), v => Cmd(C("setPiece", ("id", pid), ("bayOnFloor", v))));
                if (B(p, "bayOnFloor"))
                    Note($"Its height follows its room: {Fmt(size.Length > 1 ? size[1] : 0)} m, from its door down to the room's floor (a side bay: centred on its door).");
            }
            if (!flat)
                M("Depth", "bayD", ShipDesigner.DesignHangar.BayMinD, ShipDesigner.DesignHangar.BayMaxD, 0.5);
            if (ResetAll("hgbay" + pid, "Width, height and depth back to the bay's own"))
                Cmd(C("setPiece", [("id", pid), .. DfltOf2(dk, "bayW", "bayH", "bayD")]));
            H3("Hangar door");
            M("Door width", "bayDoorW", ShipDesigner.DesignHangar.DoorMinW, Math.Min(ShipDesigner.DesignHangar.DoorMaxW, size.Length > 0 && !match ? size[0] : 48), 0.5);
            M(flat ? "Door length" : "Door height", "bayDoorH", ShipDesigner.DesignHangar.DoorMinH, Math.Min(ShipDesigner.DesignHangar.DoorMaxH, size.Length > 2 && !match ? size[flat ? 2 : 1] : 32), 0.5);
            Label("Type");
            MatCombo("hgdoor" + pid, Str(p, "bayDoor", ShipDesigner.DesignHangar.DefDoor), ShipDesigner.DesignHangar.DoorTypes, v => Cmd(C("setPiece", ("id", pid), ("bayDoor", v))));
            if (Str(p, "bayDoor") is "Shutter" or "Side shutter")
            {
                var two = I(p, "shutterRollers", 1) == 2;
                var sideways = Str(p, "bayDoor") == "Side shutter";
                Label(sideways ? "Sets" : "Rollers");
                string[] counts = sideways ? ["One", "Two (one into each side)"] : ["One", "Two (split in the middle)"];
                MatCombo("hgsr" + pid, two ? counts[1] : counts[0], counts, v => Cmd(C("setPiece", ("id", pid), ("shutterRollers", v == "One" ? 1 : 2))));
                Label(two ? "Split" : sideways ? "Runs to" : "Roller at");
                var side = Str(p, "shutterSide", "Fore");
                string[] sides = two ? ["Fore and aft", "Left and right"] : ShipDesigner.DesignHangar.ShutterSides;
                var shown = two ? (side is "Fore" or "Aft" ? sides[0] : sides[1]) : side;
                MatCombo("hgss" + pid, shown, sides, v => Cmd(C("setPiece", ("id", pid), ("shutterSide", v == "Fore and aft" ? "Fore" : v == "Left and right" ? "Right" : v))));
                Slider(sideways ? "Panels" : "Slats", I(p, "shutterSlats", 4), 1, ShipDesigner.DesignHangar.ShutterMaxSlats, 1, two ? " each" : "", v => Cmd(C("setPiece", ("id", pid), ("shutterSlats", (int)v))), "hgsl" + pid, 4);
            }
            H3("Hangar floor");
            Label("Floor");
            MatCombo("hgfloor" + pid, Str(p, "bayFloor", "Fixed"), ShipDesigner.DesignHangar.Floors, v => Cmd(C("setPiece", ("id", pid), ("bayFloor", v))));
            if (Str(p, "bayFloor") == "Lift-out")
                Hint("The floor is a platform the craft stands on: F pushes it out through the mouth by the bay's depth (up from a roof bay, down from a belly bay, sideways from a side bay), carrying a held craft with it. Open the door first.");
            if (ResetAll("hgdoor" + pid, "Door back to its defaults"))
                Cmd(C("setPiece", [("id", pid), .. DfltOf2(dk, "bayDoorW", "bayDoorH", "bayDoor")]));
            var n = I(p, "fittings");
            if (size.Length == 3)
                Note($"The bay is {Fmt(size[0])} m across, {(flat ? $"{Fmt(size[2])} m long and {Fmt(size[1])} m tall" : $"{Fmt(size[1])} m tall and {Fmt(size[2])} m deep")}. {Str(p, "bayDoor") switch
                {
                    "Rolling" => "The door rolls out along the hull on rails twice the opening's length, half of them where it parks.",
                    "Shutter" => "A sectional garage door: its slats run on tracks to the side you pick and on along the bay's ceiling there, or split in the middle to both sides.",
                    "Side shutter" => "A side-sliding sectional door: a chain of hinged panels that runs to the side you pick and turns the corner down into the ship beside the bay, or two sets, one into each side.",
                    "Hinged" => "The door swings out on motor hinges.",
                    _ => "The door slides aside inside the well on a piston.",
                }} {n} docking fitting{(n == 1 ? "" : "s")} linked.");
            return;
        }
        if (Has(p, "travel"))
        {
            H3(kind);
            M("Width", "w", ShipDesigner.DesignHangar.DeckMin, ShipDesigner.DesignHangar.DeckMax, 0.5);
            M("Length", "l", ShipDesigner.DesignHangar.DeckMin, ShipDesigner.DesignHangar.DeckMax, 0.5);
            M("Travel", "travel", ShipDesigner.DesignHangar.TravelMin, ShipDesigner.DesignHangar.TravelMax, 0.1);
            if (Has(p, "flush"))
                Checkbox($"Flush with its room's floor##sdlfl{pid}", B(p, "flush"), v => Cmd(C("setPiece", ("id", pid), ("flush", v))));
            if (ResetAll("hgdeck" + pid, "Width, length and travel back to their defaults"))
                Cmd(C("setPiece", [("id", pid), .. DfltOf2(dk, "w", "l", "travel")]));
            return;
        }
        if (Has(p, "link"))
        {
            H3("Hangar link");
            var bays = Arr(S, "pieces").Where(q => Has(q, "bay")).ToList();
            var link = I(p, "link");
            var names = new List<string> { "Not linked" };
            names.AddRange(bays.Select(b => $"{Str(b, "kind")} #{I(b, "id")}"));
            var at = bays.FindIndex(b => I(b, "id") == link);
            Label("Bay");
            MatCombo("hglink" + pid, at >= 0 ? names[at + 1] : names[0], names, v =>
            {
                var i = names.IndexOf(v);
                Cmd(C("setPiece", ("id", pid), ("link", i <= 0 ? 0 : I(bays[i - 1], "id"))));
            });
            void Pc(string label, string key) =>
                Slider(label, Math.Round(D(p, key) * 100), -50, 50, 1, "%", v => Cmd(C("setPiece", ("id", pid), (key, v / 100))), "hg" + key + pid, Math.Round(D(dk, key) * 100));
            Pc("Along the bay", "along");
            Pc("Across the bay", "across");
            Note(link != 0 ? "Linked to the bay and its door; it sits on the bay's floor." : "Not linked: it sits where it was dropped. Pick the bay it serves.");
        }
    }

    /// <summary>The given keys of a defaults object, as a command's fields.</summary>
    private static (string, JsonNode?)[] DfltOf2(JsonElement k, params string[] keys) =>
        keys.Select(x => (x, k.TryGetProperty(x, out var e) ? JsonNode.Parse(e.GetRawText()) : null)).ToArray();

    // The weapon designs a module socket offers (Sean, 2026-11-30; every mount since brief F, 2026-12-02): the player's kept Weapon Designer
    // designs, read again at most every few seconds (never a folder read a frame).
    private static List<WeaponDesign> _keptTurrets = [];
    private static long _keptTurretsAt;
    private static bool _keptTurretsRead; // (a first-read flag, not a MinValue stamp: TickCount64 - long.MinValue wraps negative, render.md 2026-11-24)
    private const long KeptTurretsMs = 3000;
    private const string NoTurret = "(empty)";

    /// <summary>Whether a design fits a module socket piece: its mount the socket's kind, its plug the socket's shape and size.</summary>
    private static bool FitsSocket(WeaponDesign w, ShipDesigner.PieceWeapons.Mount k) =>
        WeaponDesign.MountNames[(int)w.Mount] == k.Takes && w.Round == (k.ModL == 0) && w.W == (int)k.Module && (w.Round || w.L == k.ModL);

    /// <summary>A module socket's module: none, a shipped module or starting design of its kind and size (PieceWeapons.Offers), or one of the
    /// player's own designs that fits it (sent with its JSON, so the host makes it).</summary>
    private void ModuleSocketControls(JsonElement p, int pid, ShipDesigner.PieceWeapons.Mount k)
    {
        H3(k.Takes switch { "launcher" => "Missiles", "hardpoint" => "Guns", "spinal" => "Spinal gun", _ => "Turret" });
        Label("Module");
        if (!_keptTurretsRead || Environment.TickCount64 - _keptTurretsAt > KeptTurretsMs)
        {
            _keptTurretsRead = true;
            _keptTurrets = WeaponDesignStore.List();
            _keptTurretsAt = Environment.TickCount64;
        }
        var names = new List<string> { NoTurret };
        names.AddRange(ShipDesigner.PieceWeapons.Offers(k));
        foreach (var kd in _keptTurrets)
            if (FitsSocket(kd, k) && !names.Contains(kd.Name))
                names.Add(kd.Name);
        var current = Str(p, "module");
        if (current.Length > 0 && !names.Contains(current))
            names.Add(current); // (a design this PC doesn't keep: it still travels with the ship)
        MatCombo("modsock" + pid, current.Length == 0 ? NoTurret : current, names, v =>
        {
            if (v == NoTurret)
                Cmd(C("setPiece", ("id", pid), ("module", "")));
            else if (_keptTurrets.Find(kd => kd.Name == v && FitsSocket(kd, k)) is { } kept && !ShipDesigner.PieceWeapons.Offers(k).Contains(v))
                Cmd(C("setPiece", ("id", pid), ("module", v), ("moduleDesign", kept.ToJson())));
            else
                Cmd(C("setPiece", ("id", pid), ("module", v), ("moduleDesign", "")));
        });
        Hint($"The game's {ShipDesigner.PieceWeapons.SocketName(k)} in {(k.Takes == "hardpoint" ? "Proud" : "Opening")} style: the module named here is fitted when the ship is spawned in Creative (in Survival the socket stays empty for a works to supply). Design more at a Weapon Designer Console.{(ShipDesigner.PieceWeapons.ModuleDepth(k) > 0 ? " Its works hang in through the plate: keep rooms out of the hologram." : " Its guns stand proud and fire towards the bow.")}");
    }

    // The reactor designs a Ship reactor offers (Sean, 2026-12-03): the ready ones, then the player's kept Reactor Designer designs, read
    // again at most every few seconds (never a folder read a frame).
    private static List<ReactorDesign> _keptReactors = [];
    private static long _keptReactorsAt;
    private static bool _keptReactorsRead;

    /// <summary>A Ship reactor's design: a ready one by name, or one of the player's own (sent with its text, so the host builds it).</summary>
    private void ShipReactorControls(JsonElement p, int pid)
    {
        H3("Reactor design");
        if (!_keptReactorsRead || Environment.TickCount64 - _keptReactorsAt > KeptTurretsMs)
        {
            _keptReactorsRead = true;
            _keptReactors = RdKeptList();
            _keptReactorsAt = Environment.TickCount64;
        }
        var ready = ReactorDesign.Starts.Select(s => s.Name).ToList();
        var names = new List<string>(ready);
        foreach (var kd in _keptReactors)
            if (!names.Contains(kd.Name))
                names.Add(kd.Name);
        var current = Str(p, "module");
        if (current.Length == 0)
            current = ShipDesigner.DesignReactors.Default;
        if (!names.Contains(current))
            names.Add(current); // (a design this PC doesn't keep: it still travels with the ship)
        MatCombo("shipreactor" + pid, current, names, v =>
        {
            if (!ready.Contains(v) && _keptReactors.Find(kd => kd.Name == v) is { } kept)
                Cmd(C("setPiece", ("id", pid), ("module", v), ("moduleDesign", DesignParts.ReactorCarried(kept))));
            else if (ready.Contains(v))
                Cmd(C("setPiece", ("id", pid), ("module", v), ("moduleDesign", "")));
        }, 220);
        var shape = ShipDesigner.DesignReactors.Shapes?.Invoke(current, Str(p, "moduleDesign"));
        if (shape is { Refused.Length: 0 })
            Note($"{shape.Mw:0.#} MW, {shape.Stacks} stack{(shape.Stacks == 1 ? "" : "s")}, {shape.Max[0] - shape.Min[0]:0.0} x {shape.Max[2] - shape.Min[2]:0.0} m and {shape.Max[1] - shape.Min[1]:0.0} m tall, {shape.Kg / 1000:0.#} t. Built as the design's own pieces, steam pipes and radiators on the room's floor; its injectors burn the ship's fuel. Make more at a Reactor Designer Console.");
        else
            Note($"This design can't be built: {shape?.Refused ?? "no game"}. It is made as plain structure.");
    }

    private void MatCombo(string id, string value, IEnumerable<string> names, Action<string> set, float width = 170)
    {
        ImGui.SetNextItemWidth(width * _scale);
        if (ImGui.BeginCombo("##sdmat" + id, value))
        {
            foreach (var n in names)
                if (ImGui.Selectable(n, n == value))
                    set(n);
            ImGui.EndCombo();
        }
    }

    private static IEnumerable<string> MatNames => SdMats.Select(m => m.Name);

    private void CladControls(string id, JsonElement clad, double defSize, string kindKey, string sizeKey, string depthKey, string seedKey, Action<JsonObject> set,
        string dfltKind = "join")
    {
        var kind = Str(clad, "kind", "Off");
        ImGui.Text("Style"u8);
        Row();
        MatCombo("sdclk" + id, kind, ShipDesigner.HullBody.CladKinds, v => set(new JsonObject { [kindKey] = v }));
        if (kind == "Off")
            return;
        Slider("Panel size", Math.Round(D(clad, "size", defSize) * 100), 40, 600, 5, " cm", v => set(new JsonObject { [sizeKey] = v / 100 }), id + "s", Dflt(dfltKind, sizeKey, 100));
        Slider("Depth", Math.Round(D(clad, "depth", 1) * 100), 25, 250, 5, "%", v => set(new JsonObject { [depthKey] = v / 100 }), id + "d", Dflt(dfltKind, depthKey, 100));
        if (ResetAll(id + "sd", "Panel size and depth back to their defaults"))
            set(new JsonObject { [sizeKey] = Dflt(dfltKind, sizeKey), [depthKey] = Dflt(dfltKind, depthKey) });
        SeedRow(id + "seed", I(clad, "seed", 1), v => set(new JsonObject { [seedKey] = v }));
    }

    private JsonElement Merge(string op, int id, JsonObject extra, string idKey = "id")
    {
        var o = C(op, (idKey, id));
        foreach (var kv in extra.ToList())
        {
            extra.Remove(kv.Key);
            o[kv.Key] = kv.Value;
        }
        return Cmd(o);
    }

    private void Inspector()
    {
        if (_sdMode == "slice")
        {
            SliceInspector();
            return;
        }
        var rooms = Arr(S, "rooms").ToList();
        var stacked = Stacked;
        if (_selKind == "door")
        {
            var p = ById(Arr(S, "placedDoors"), _selId);
            if (!Found(p))
                return;
            var pid = I(p, "id");
            string Nm(int id) => ById(rooms, id) is var rr && Found(rr) ? RoomName(rr) : "?";
            void Sl(string label, string key, double v, double min, double max, double step, string unit, double scale) =>
                Slider(label, Math.Round(v * scale), min, max, step, unit, x => Cmd(C("setDoor", ("id", pid), (key, x / scale))), "dr" + key);
            var kind = Str(p, "kind");
            Subject(kind);
            Note($"Between {Nm(I(p, "a"))} and {Nm(I(p, "b"))}. Drag it along their wall, or:");
            Sl("Along the wall", "t", D(p, "t"), 0, 100, 1, "%", 100);
            if (kind == "Door")
            {
                DoorOpening(p, pid, Nm);
                EndRow();
                foreach (var (n, w, h) in new[] { ("Narrow", 0.75, 2.0), ("Standard", 0.9, 2.1), ("Wide", 1.2, 2.1), ("Double", 1.8, 2.1), ("Cargo", 3.0, 2.8), ("Bay", 5.0, 3.0) })
                    if (WrapButton($"{n} {Fmt(w)} m##sddp{n}", Math.Abs(D(p, "w") - w) < 0.01 && Math.Abs(D(p, "h") - h) < 0.01))
                        Cmd(C("setDoor", ("id", pid), ("w", w), ("h", h)));
                EndRow();
                Sl("Width", "w", D(p, "w"), 50, 600, 5, " cm", 100);
                Sl("Height", "h", D(p, "h"), 150, 300, 5, " cm", 100);
            }
            if (kind == "Window")
            {
                var shape = Str(p, "shape");
                string[] dshapes = ["Rect", "Round", "Oval", "Arch"];
                if (Choice(null, [.. dshapes.Select(sh => ($"{(sh == "Rect" ? "Square" : sh)}##sdws{sh}", shape == sh))]) is var hd and >= 0)
                    Cmd(C("setDoor", ("id", pid), ("shape", dshapes[hd])));
                Sl("Width", "w", D(p, "w"), 30, 400, 5, " cm", 100);
                if (shape != "Round")
                    Sl("Height", "h", D(p, "h"), 30, 240, 5, " cm", 100);
                Sl("Sill", "sill", D(p, "sill"), 0, 200, 5, " cm", 100);
            }
            if (DeleteFooter(kind == "Window" ? "Delete" : "Remove door", "dd"))
            {
                Cmd(C(kind == "Window" ? "delDoor" : "noDoor", ("id", pid)));
                Select(null, 0);
            }
            return;
        }
        if (_selKind == "passage")
        {
            var k = ById(Arr(S, "passages"), _selId);
            if (!Found(k))
                return;
            var kid = I(k, "id");
            string Nm(int id) => ById(rooms, id) is var r && Found(r) ? RoomName(r) : "?";
            Subject(Str(k, "kind"), B(k, "ok", true) ? $"{Fmt(D(k, "clear"))} m clear" : Get(k, "pts").GetArrayLength() > 0 ? "arm too thin" : "see checks", B(k, "ok", true));
            Note($"From {Nm(I(k, "a"))} through the arm to {Nm(I(k, "b"))}, along the arm's curve, with a door in each room's wall.");
            string[] pks = ["Lift", "Walkway"];
            if (Choice(null, [.. pks.Select(t => ($"{t}##sdpsk{t}", Str(k, "kind") == t))]) is var hk and >= 0)
                Cmd(C("setPassage", ("id", kid), ("kind", pks[hk])));
            foreach (var rid in new[] { I(k, "a"), I(k, "b") })
            {
                if (ImGui.Button($"Solo: {Nm(rid)}##sdpsrv{rid}"))
                    EnterRoomView(rid, true);
                Row();
            }
            ImGui.NewLine();
            if (DeleteFooter("Delete", "ps"))
            {
                Cmd(C("delPassage", ("id", kid)));
                Select(null, 0);
            }
            return;
        }
        if (_selKind == "riser")
        {
            var k = ById(Arr(S, "risers"), _selId);
            if (!Found(k))
                return;
            var kid = I(k, "id");
            var decks = Arr(S, "decks").Count();
            void DeckSel(string key, int v)
            {
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo("##sdrs" + key, $"Deck {v + 1}"))
                {
                    for (var i = 0; i < decks; i++)
                        if (ImGui.Selectable($"Deck {i + 1}", i == v))
                        {
                            var a = Cmd(C("setRiser", ("id", kid), (key, i)));
                            if (Str(a, "error").Length > 0)
                                Toast(Str(a, "error"));
                        }
                    ImGui.EndCombo();
                }
            }
            var kind = Str(k, "kind");
            Subject(kind, B(k, "ok") ? "fits" : "see checks", B(k, "ok"));
            string[] rks = ["Ladder", "Lift"];
            if (Choice("Kind", [.. rks.Select(name => ($"{name}##sdrk{name}", kind == name))]) is var hr and >= 0)
                Cmd(C("setRiser", ("id", kid), ("kind", rks[hr])));
            Label("From");
            DeckSel("from", I(k, "from"));
            Label("To");
            DeckSel("to", I(k, "to"));
            Label("x (m)");
            Num("rx" + kid, D(k, "x"), v => Cmd(C("setRiser", ("id", kid), ("x", v))), 0.25);
            Label(stacked ? "y (m)" : "z (m)");
            Num("rz" + kid, D(k, "z"), v => Cmd(C("setRiser", ("id", kid), ("z", v))), 0.25);
            if (kind == "Lift")
            {
                foreach (var (key, label) in new[] { ("w", "Car across"), ("l", "Car along") })
                {
                    Label(label);
                    ImGui.SetNextItemWidth(-1);
                    var cur = I(k, key);
                    if (ImGui.BeginCombo("##sdcar" + key, $"{cur} m"))
                    {
                        for (var i = 1; i <= 8; i++)
                            if (ImGui.Selectable($"{i} m", i == cur))
                                Cmd(C("setRiser", ("id", kid), (key, i)));
                        ImGui.EndCombo();
                    }
                }
            }
            Hint("It stops at every deck between its two ends, and joins the room round it on each.");
            if (DeleteFooter("Delete", "rs"))
            {
                Cmd(C("delRiser", ("id", kid)));
                Select(null, 0);
            }
            return;
        }
        if (_selKind == "join")
        {
            var j = ById(Arr(S, "joins"), _selId);
            if (!Found(j))
                return;
            var jid = I(j, "id");
            var o = new JoinOpt { Section = Str(j, "section"), Mirror = B(j, "mirror"), Follow = B(j, "follow"), SquareHole = B(j, "squareHole") };
            foreach (var k in JoinOpt.Keys)
                o[k] = Has(j, k) ? D(j, k) : k == "wb" ? D(j, "w") : k == "hb" ? D(j, "h") : o[k];
            Subject("Connection");
            string Face(string k) => Str(j, k, "Side") is var f && f != "Side" ? $"{f.ToLowerInvariant()} cap" : "side skin";
            Note($"Face: end A on the {Face("faceA")}, end B on the {Face("faceB")}.");
            JoinControls(o, () =>
            {
                var op = C("setJoin", ("id", jid));
                o.Into(op);
                Cmd(op);
            }, "j" + jid);
            void Jc(params (string, JsonNode?)[] kv) => Cmd(C("setJoin", [("id", jid), .. kv]));

            // The base plate: a pad on the skin under each end that the buttress stands on.
            H3("Base plate");
            var collar = B(j, "collar", true);
            Checkbox("Base plate##sdcollar", collar, v => Jc(("collar", v)));
            if (collar)
            {
                Slider("Height", Math.Round(D(j, "collarHeight", 0.22) * 100), 2, 100, 1, " cm", v => Jc(("collarHeight", v / 100)), "jch", Dflt("join", "collarHeight", 100));
                Slider("Margin", Math.Round(D(j, "collarMargin", 0.25) * 100), 0, 200, 1, " cm", v => Jc(("collarMargin", v / 100)), "jcm", Dflt("join", "collarMargin", 100));
                Slider("Bevel", Math.Round(D(j, "collarBevel", 0.05) * 100), 0, 50, 1, " cm", v => Jc(("collarBevel", v / 100)), "jcb", Dflt("join", "collarBevel", 100));
                if (ResetAll("jcol", "Height, margin and bevel back to their defaults"))
                    Jc(DfltOf("join", "collarHeight", "collarMargin", "collarBevel"));
            }
            Hint("A pad laid over the skin round each end, following its curve; its top sits just above Heavy cladding (20 cm). The hull's plates stop at its edge and the buttress stands on it.");

            // Match hull colour: the arm, its cladding and its base plates in hull A's paint and material; unticked, its own.
            H3("Colour");
            var matchColour = B(j, "matchColour", true);
            Checkbox("Match hull colour##sdjmc", matchColour, v => Jc(("matchColour", v)));
            if (matchColour)
                Note("Follows hull A's paint and material (base, accent, pattern, wear, seed). Untick for this connection's own.");
            else
            {
                var jp = Get(j, "paint");
                void Jp(string k, JsonNode? v) => Jc(("paint", new JsonObject { [k] = v }));
                ImGui.Text("base"u8);
                Row();
                Colour("jpb" + jid, Str(jp, "skin", "#c9cdd2"), v => Jp("skin", v));
                Row();
                ImGui.Text("accent"u8);
                Row();
                Colour("jpa" + jid, Str(jp, "accent", "#d8742a"), v => Jp("accent", v));
                Row();
                MatCombo("jpat" + jid, Str(jp, "pattern", "Blocks"), ["Blocks", "Stripes", "Bands"], v => Jp("pattern", v), 110);
                Slider("Accent", Math.Round(D(jp, "amount") * 100), 0, 100, 1, "%", v => Jp("amount", v / 100), "jpam");
                Slider("Wear", Math.Round(D(jp, "wear") * 100), 0, 100, 1, "%", v => Jp("wear", v / 100), "jpw");
                MatCombo("jpm" + jid, Str(jp, "material", "Painted"), MatNames, v => Jp("material", v));
                SeedRow("jps" + jid, I(jp, "seed", 1), v => Jp("seed", v));
            }

            // Cladding on the strut, as a body's; the flared ends into the skins have their own. Match hull follows hull A's live.
            const string matchHint = "Follows hull A's cladding (kind, seed, panel size, depth, material and damage). Untick for this connection's own.";
            H3("Cladding");
            Checkbox("Match hull##sdjmcl", B(j, "matchClad"), v => Jc(("matchClad", v)));
            if (B(j, "matchClad"))
                Note(matchHint);
            else
                CladControls("jc", Get(j, "clad"), 1.5, "clad", "cladSize", "cladDepth", "cladSeed", v => Merge("setJoin", jid, v));
            Hint("Plates rise 1-8 cm (Heavy: up to 20 cm, with greebles); the depth slider scales that. The flared ends have their own cladding below.");
            H3("Buttress cladding");
            Checkbox("Match hull##sdjmbu", B(j, "matchButtress"), v => Jc(("matchButtress", v)));
            if (B(j, "matchButtress"))
                Note(matchHint);
            else
                CladControls("jb", Get(j, "buttressClad"), 0.8, "buttressClad", "buttressSize", "buttressDepth", "buttressSeed", v => Merge("setJoin", jid, v));
            Hint("Rows of plates over each flared end, out to where it sinks under the skin; the mouths stay clear. Needs a buttress length above 0.");
            if (DeleteFooter("Delete", "j"))
            {
                Cmd(C("delJoin", ("id", jid)));
                Select(null, 0);
            }
            return;
        }
        if (_selKind == "piece")
        {
            var p = ById(Arr(S, "pieces"), _selId);
            if (!Found(p))
                return;
            var pid = I(p, "id");
            var k = Arr(CAT, "pieces").FirstOrDefault(x => Str(x, "name") == Str(p, "kind"));
            var sock = Has(k, "socket");
            // In groups (Sean, 2026-12-04, UI review step 2 E): its name and whether it fits; the settings changed most; a folded
            // Opening group for the rest of how it sits in the skin; its own kind's sections; Placing; Delete alone at the foot.
            Subject(Str(p, "kind"), B(p, "ok", true) ? "fits" : "see checks", B(p, "ok", true));
            Hint(Str(k, "desc"));
            var bay = Has(p, "bay"); // a hangar bay's size is its own width, height and depth (HangarControls), not the Size slider
            var plate = B(p, "armour"); // an armour plate has its own width, height and stand-off, and sits on struts, not in a recess
            var glazed = Str(p, "socket") == "window";
            var engine = ShipDesigner.DesignEngines.Is(Str(p, "kind")); // an engine is the game's parts at their own size (DesignEngines)
            var real = Has(p, "realSizes"); // a piece built as a game part: its size is a pick of the game's (DesignRealParts)
            if (Has(p, "fitVariant"))
            {
                // A catalogue fitting (Fittings, Karl 2026-12-06): its function is its kind; the maker and the maker's variant are picked here.
                H3("Fitting");
                var makers = Arr(p, "fitMakers").Select(x => x.GetString() ?? "").ToArray();
                if (makers.Length > 1)
                {
                    Label("Maker");
                    MatCombo("fitmaker" + pid, Str(p, "fitMaker"), makers, v => Cmd(C("setPiece", ("id", pid), ("maker", v))));
                }
                else
                    Hint("Made by " + Str(p, "fitMaker") + ".");
                var variants = Arr(p, "fitVariants").Select(x => x.GetString() ?? "").ToArray();
                if (variants.Length > 1)
                {
                    Label("Variant");
                    MatCombo("fitvariant" + pid, Str(p, "fitVariant"), variants, v => Cmd(C("setPiece", ("id", pid), ("variant", v))));
                }
                // How it meets its wall (Fittings.MountOf, wall fittings phase 5): on the surface, half sunk or flush, as its variant allows,
                // and how high its foot is lifted off the floor. A mount the wall can't take turns the piece red, and the check says why.
                var mounts = Arr(p, "fitMounts").Select(x => x.GetString() ?? "").ToArray();
                if (mounts.Length > 1)
                {
                    Label("Mount");
                    MatCombo("fitmount" + pid, Str(p, "fitMount"), mounts, v => Cmd(C("setPiece", ("id", pid), ("mount", v))));
                }
                if (Array.IndexOf(mounts, "floor") < 0)
                    Slider("Height off the floor", Math.Round(D(p, "fitUp") * 100), 0, ShipDesigner.Fittings.MaxUp * 100, 5, " cm", v => Cmd(C("setPiece", ("id", pid), ("up", v / 100))), "fitup" + pid, 0);
                Hint(Str(p, "fitDesc"));
                var uses = Arr(p, "fitUses").Select(x => x.GetString() ?? "").ToArray();
                var wear = Arr(p, "fitWear").Select(x => x.GetString() ?? "").ToArray();
                if (uses.Length + wear.Length > 0)
                    Note((uses.Length > 0 ? "Uses " + string.Join(", ", uses).ToLowerInvariant() + ". " : "") + (wear.Length > 0 ? "Wears " + string.Join(", ", wear).ToLowerInvariant() + "." : ""));
            }
            if (real)
            {
                var sizes = Arr(p, "realSizes").Select(x => x.GetString() ?? "").ToArray();
                if (sizes.Length > 1)
                {
                    Label("Size");
                    MatCombo("realpart" + pid, Str(p, "realPart"), sizes, v => Cmd(C("setPiece", ("id", pid), ("part", v))));
                }
                var rs = Arr(p, "realSize").Select(x => x.GetDouble()).ToArray();
                Hint($"Built as the game's {Str(p, "realPart")}" + (rs.Length == 3 ? $", {rs[0]:0.0#} x {rs[1]:0.0#} x {rs[2]:0.0#} m, {D(p, "realKg"):0} kg" : "") + ": it works as the loose part does, at its own size.");
                if (Str(p, "realNoMirror").Length > 0)
                    Note("No mirror or pair: " + Str(p, "realNoMirror") + ".");
            }
            if (!bay && !plate && !glazed && !engine && !real)
                Slider("Size", Math.Round(D(p, "size") * 100), 25, 400, 5, "%", v => Cmd(C("setPiece", ("id", pid), ("size", v / 100))), "pcs");
            if (glazed)
            {
                // A Hull window's own width, height and shape (Karl, 2026-11-29: the room-wall hull window's, now the piece's).
                H3("Size and shape");
                Slider("Width", Math.Round(D(p, "glassW", 1.8) * 100), 30, 800, 5, " cm", v => Cmd(C("setPiece", ("id", pid), ("glassW", v / 100))), "pcgw");
                Slider("Height", Math.Round(D(p, "glassH", 1.1) * 100), 30, 400, 5, " cm", v => Cmd(C("setPiece", ("id", pid), ("glassH", v / 100))), "pcgh");
                var shape = Str(p, "shape", "Rect");
                var shapes = new[] { ("Rect", "Square"), ("Round", "Round"), ("Oval", "Oval"), ("Arch", "Arched"), ("Hex", "Hexagon"), (ShipDesigner.DesignWindowCorners.Shape, "Own corners") };
                if (Choice("Shape", [.. shapes.Select(x => ($"{x.Item2}##sdpws{x.Item1}", shape == x.Item1))]) is var hs and >= 0)
                    Cmd(C("setPiece", ("id", pid), ("shape", shapes[hs].Item1)));
                if (!Plan && _ptTool == "corners" && shape == ShipDesigner.DesignWindowCorners.Shape) // (its buttons only work on Own corners)
                {
                    // The Corners tool's buttons, here only while the tool is on (UiShipDesignerPieceTools.cs).
                    Label("Corners");
                    ImGui.NewLine();
                    PieceToolsPanel(PtPiece);
                }
            }
            HangarControls(p, pid);
            // The most changed setting of a plain piece stays out; the rest of how it sits in the skin folds into Opening.
            if (!plate && !glazed)
                Slider("Recess", Math.Round(D(p, "recess") * 100), 0, 200, 5, " cm", v => Cmd(C("setPiece", ("id", pid), ("recess", v / 100))), "pcr");
            var cut = B(p, "cut");
            if (sock || glazed || cut || (!plate && D(p, "recess") > 0))
            {
                var bits = new List<string>();
                if (sock)
                    bits.Add($"clad {Fmt(D(p, "clad") * 100)} cm");
                if (glazed)
                    bits.Add($"recess {Fmt(D(p, "recess") * 100)} cm");
                if (glazed && cut)
                    bits.Add(B(p, "double", true) ? "double glazed" : "single glazed");
                if (glazed && B(p, "wrap", false))
                    bits.Add("wrapped");
                if (cut && !glazed && Str(p, "socket") != "ramp")
                    bits.Add($"hole {Fmt(D(p, "hole", 1) * 100)}%");
                if (Group("Opening", string.Join(", ", bits), "popen"))
                {
                    if (sock)
                        Slider("Cladding", Math.Round(D(p, "clad") * 100), 0, 200, 5, " cm", v => Cmd(C("setPiece", ("id", pid), ("clad", v / 100))), "pcc");
                    if (glazed)
                        Slider("Recess", Math.Round(D(p, "recess") * 100), 0, 200, 5, " cm", v => Cmd(C("setPiece", ("id", pid), ("recess", v / 100))), "pcr");
                    if (!plate && D(p, "recess") > 0)
                    {
                        // Its recess's walls clad (DesignRecess, Karl 2026-11-27), in its hull's cladding colour unless unticked.
                        Checkbox("Clad the recess walls##sdprc" + pid, B(p, "recessClad", false), v => Cmd(C("setPiece", ("id", pid), ("recessClad", v))));
                        if (B(p, "recessClad", false))
                            Checkbox("Cladding from the hull##sdpch" + pid, B(p, "cladHull", true), v => Cmd(C("setPiece", ("id", pid), ("cladHull", v))));
                    }
                    if (glazed)
                        Checkbox("Wrap round the hull's bends##sdpwr" + pid, B(p, "wrap", false), v => Cmd(C("setPiece", ("id", pid), ("wrap", v))));
                    if (glazed)
                        // Its frame's (bezel's) width (Sean, 2026-12-04), flat or glazed into the skin.
                        Slider("Frame width", Math.Round(D(p, "frameW", 0.15) * 100), 2, 40, 1, " cm", v => Cmd(C("setPiece", ("id", pid), ("frameW", v / 100))), "pfw");
                    if (glazed)
                        // The same frame on the room's side (Sean, 2026-12-06), round the glass where it opens a room out to the hull.
                        Checkbox("Inner frame##sdpif" + pid, B(p, "innerFrame", true), v => Cmd(C("setPiece", ("id", pid), ("innerFrame", v))));
                    if (glazed && ImGui.IsItemHovered())
                        ImGuiSafe.SetTooltip("The frame inside the room too, as wide as the outer one");
                    if (glazed && B(p, "wrap", false))
                    {
                        // Glazed into the skin (DesignWindowGlaze, window wrap step 3): its crease mullions.
                        Checkbox("Mullions on the creases##sdpmu" + pid, B(p, "mullions", true), v => Cmd(C("setPiece", ("id", pid), ("mullions", v))));
                        if (B(p, "mullions", true))
                            Slider("Mullion width", Math.Round(D(p, "mullionW", 0.075) * 100), 2, 40, 1, " cm", v => Cmd(C("setPiece", ("id", pid), ("mullionW", v / 100))), "pmw");
                    }
                    if (glazed)
                        Checkbox("Line the inner reveal##sdprv" + pid, B(p, "revealClad", false), v => Cmd(C("setPiece", ("id", pid), ("revealClad", v))));
                    if (glazed && ImGui.IsItemHovered())
                        ImGuiSafe.SetTooltip("A wall panel across the reveal's inner end");
                    CutControls(p, kv => Cmd(C("setPiece", [("id", pid), .. kv])), "piece", glazed);
                }
            }
            if (Str(p, "kind") == ShipDesigner.DesignSeats.Kind)
            {
                // A seat's role (DesignSeats, Karl 2026-11-26): the Helm flies the ship.
                H3("Crew");
                Label("Role");
                MatCombo("seatrole" + pid, Str(p, "role", ShipDesigner.DesignSeats.DefRole), ShipDesigner.DesignSeats.Roles, v => Cmd(C("setPiece", ("id", pid), ("role", v))));
                Hint(Str(p, "role") == "Helm" ? "The helm flies the ship: its drives and RCS answer this seat, with nothing to wire." : "It stands on its room's floor, facing the bow (turn it with Turn left and right).");
            }
            if (Str(p, "kind") == ShipDesigner.DesignReactors.Kind)
                ShipReactorControls(p, pid); // (a Reactor Designer design: below)
            if (Str(p, "kind") == ShipDesigner.DesignCatalogue.Kind)
                CatalogueControls(p, pid); // (any game part, pressed sizes too: UiShipDesignerCatalogue.cs)
            if (engine)
                EngineControls(p, pid); // (its add-ons in a line behind the bell: UiShipDesignerEngines.cs)
            if (ShipDesigner.PieceWeapons.MountOf(Str(p, "kind")) is { } mount)
            {
                if (mount.Module > 0)
                    ModuleSocketControls(p, pid, mount);
                else
                {
                    // A Hull mount or Turret ring (brief F, Sean 2026-12-02): the game's own part, empty.
                    H3("Mount");
                    Note($"Built as the game's {(mount.Ring ? "Turret Ring" : "Hull Mount")} {mount.Name[^1]}, empty: fit what goes in it by hand. For a weapon, place a module socket and pick its module.");
                }
            }
            if (Str(p, "kind") == ShipDesigner.DesignRamp.HatchKind)
            {
                // The boarding hatch's ladder (Karl, 2026-11-27): 1 to 3 telescoping sections down to the ground.
                H3("Boarding ladder");
                Slider("Segments", D(p, "ladderSegs", 1), ShipDesigner.DesignRamp.MinLadderSegments, ShipDesigner.DesignRamp.MaxLadderSegments, 1, "",
                    v => Cmd(C("setPiece", ("id", pid), ("ladderSegs", v))), "pcls", Dflt("ramp", "ladderSegs"));
                Hint("On a ship with landing legs, F opens the hatch, then the ladder's sections telescope down to the ground; F again draws the ladder up, then the hatch shuts. More sections reach further from a high belly.");
            }
            if (Str(p, "kind") == ShipDesigner.DesignRamp.Kind)
            {
                // A boarding ramp's extension (DesignRamp, Karl 2026-11-27): how far its second section runs out once it is down.
                H3("Ramp");
                // The hatch's own size (Karl, 2026-11-27): across and along, each apart; the ramp, its extension and the holes follow.
                Slider("Hatch width", Math.Round(D(p, "rampW", ShipDesigner.DesignRamp.DefWidth) * 100), Math.Round(ShipDesigner.DesignRamp.MinWidth * 100), Math.Round(ShipDesigner.DesignRamp.MaxWidth * 100), 5, " cm",
                    v => Cmd(C("setPiece", ("id", pid), ("rampW", v / 100))), "pcrw", Dflt("ramp", "rampW", 100));
                Slider("Hatch length", Math.Round(D(p, "rampL", ShipDesigner.DesignRamp.DefLength) * 100), Math.Round(ShipDesigner.DesignRamp.MinLength * 100), Math.Round(ShipDesigner.DesignRamp.MaxLength * 100), 5, " cm",
                    v => Cmd(C("setPiece", ("id", pid), ("rampL", v / 100))), "pcrl", Dflt("ramp", "rampL", 100));
                Slider("Extension", Math.Round(D(p, "extend") * 100), 0, Math.Round(D(p, "extendMax", ShipDesigner.DesignRamp.MaxExtend) * 100), 5, " cm",
                    v => Cmd(C("setPiece", ("id", pid), ("extend", v / 100))), "pcext", Dflt("ramp", "extend", 100));
                // More sections and its angle (Karl, 2026-11-27): a longer reach from a hatch nearer the ship's end.
                Slider("Segments", D(p, "rampSegs", 1), ShipDesigner.DesignRamp.MinSegments, ShipDesigner.DesignRamp.MaxSegments, 1, "",
                    v => Cmd(C("setPiece", ("id", pid), ("rampSegs", v))), "pcrs", Dflt("ramp", "rampSegs"));
                var deg = D(p, "rampAngleNow", 37);
                Slider("Ramp angle", Math.Round(deg), ShipDesigner.DesignRamp.MinAngle, ShipDesigner.DesignRamp.MaxAngle, 1, " deg",
                    v => Cmd(C("setPiece", ("id", pid), ("rampAngle", v))), "pcra", Dflt("ramp", "rampAngle"));
                if (D(p, "rampAngle") <= 0 || deg > ShipDesigner.DesignRamp.WalkDeg)
                    Note((D(p, "rampAngle") > 0 ? "" : "Angle: automatic (Default).") +
                        (deg > ShipDesigner.DesignRamp.WalkDeg ? $" Steeper than {ShipDesigner.DesignRamp.WalkDeg:0} deg: too steep to walk up." : ""));
                Hint("F lowers the ramp out of the hatch, then runs its sections out in turn, sharing the extension (shown lowered here); F again brings them in and the ramp up into the floor.");
            }
            if (B(p, "bar"))
            {
                // A light bar (DesignLightBars, Karl 2026-11-27): its length, colour and brightness; a room's, where in the room and how high.
                H3("Light bar");
                Slider("Length", D(p, "barLen"), ShipDesigner.DesignLightBars.MinLen, ShipDesigner.DesignLightBars.MaxLen, 0.05, " m",
                    v => Cmd(C("setPiece", ("id", pid), ("barLen", v))), "pcbl", Dflt("bar", "barLen"));
                Slider("Brightness", Math.Round(D(p, "bright") * 100), 5, 100, 5, "%", v => Cmd(C("setPiece", ("id", pid), ("bright", v / 100))), "pcbb", Dflt("bar", "bright", 100));
                ImGui.Text("Colour"u8);
                Row();
                Colour("pcbc" + pid, Str(p, "beam", ShipDesigner.DesignLightBars.DefColour), v => Cmd(C("setPiece", ("id", pid), ("beam", v))));
                if (ImGui.BeginPopupContextItem("##pcbcrm"u8))
                {
                    if (ImGui.Selectable("Reset to the default colour##pcbcr"u8))
                        Cmd(C("setPiece", ("id", pid), ("beam", ShipDesigner.DesignLightBars.DefColour)));
                    ImGui.EndPopup();
                }
                if (Has(p, "barOn"))
                {
                    Label("On the");
                    MatCombo("pcbo" + pid, Str(p, "barOn", "Wall"), ShipDesigner.DesignLightBars.Mounts, v => Cmd(C("setPiece", ("id", pid), ("barOn", v))));
                    if (Str(p, "barOn") == "Wall")
                        Slider("Height", D(p, "barUp"), 0, Math.Max(0.5, D(p, "barUpMax", 3)), 0.05, " m", v => Cmd(C("setPiece", ("id", pid), ("barUp", v))), "pcbu", Dflt("bar", "barUp"));
                    Note(Str(p, "barRoom") is { Length: > 0 } br
                        ? $"In {br}. {(Str(p, "barOn") == "Wall" ? "It goes on the wall nearest where it was dropped, its middle this high over the floor (turned 90 deg: upright)." : "It runs along the room through where it was dropped (turned 90 deg: across).")} It never runs past the room's corners."
                        : "It has no room: drop it on the skin by a room, or pick its room below.");
                }
                else
                {
                    // How it meets the hull's cladding (Karl, 2026-11-27): cut round it, flush with the plates, or over them.
                    Label("Cladding");
                    MatCombo("pcbk" + pid, Str(p, "barClad", ShipDesigner.DesignLightBars.DefClad), ShipDesigner.DesignLightBars.CladModes, v => Cmd(C("setPiece", ("id", pid), ("barClad", v))));
                    Hint(BarCladHint(Str(p, "barClad", ShipDesigner.DesignLightBars.DefClad), true));
                    if (!B(p, "barCladOn"))
                        Note("This body has no cladding yet, so it lies on the skin.");
                    Hint("Along the hull it follows the skin's curve; turned it runs straight across. In the game it lights what is round it, always on.");
                }
            }
            if (B(p, "lightSwitch"))
            {
                // A room's light switch (DesignSwitchPieces, Karl 2026-11-30): its height on its room's wall; the page says the same.
                H3("Light switch");
                Slider("Height", D(p, "barUp"), 0, Math.Max(0.5, D(p, "barUpMax", 3)), 0.05, " m", v => Cmd(C("setPiece", ("id", pid), ("barUp", v))), "pcsu", ShipDesigner.DesignSwitchPieces.DefUp);
                Hint(Str(p, "barRoom") is { Length: > 0 } sr
                    ? $"In {sr}. It sits flush on the wall nearest where it was dropped, its middle this high over the floor, and works every light in the room. A second switch in the same room flips the same lights from the other end."
                    : "It has no room: drop it on the skin by a room, or pick its room below.");
            }
            if (B(p, "armour"))
            {
                // A stand-off armour plate (DesignArmour, Karl 2026-11-27): its size, thickness, stand-off and its outer face's cladding.
                H3("Armour plate");
                Slider("Width (along)", D(p, "armW"), ShipDesigner.DesignArmour.MinW, ShipDesigner.DesignArmour.MaxW, 0.05, " m",
                    v => Cmd(C("setPiece", ("id", pid), ("armW", v))), "pcaw", Dflt("armour", "armW"));
                Slider("Height (round)", D(p, "armH"), ShipDesigner.DesignArmour.MinH, ShipDesigner.DesignArmour.MaxH, 0.05, " m",
                    v => Cmd(C("setPiece", ("id", pid), ("armH", v))), "pcah", Dflt("armour", "armH"));
                Slider("Thickness", Math.Round(D(p, "armT") * 100), Math.Round(ShipDesigner.DesignArmour.MinT * 100), Math.Round(ShipDesigner.DesignArmour.MaxT * 100), 1, " cm",
                    v => Cmd(C("setPiece", ("id", pid), ("armT", v / 100))), "pcat", Dflt("armour", "armT", 100));
                Slider("Stand-off", Math.Round(D(p, "armOff") * 100), Math.Round(ShipDesigner.DesignArmour.MinOff * 100), Math.Round(ShipDesigner.DesignArmour.MaxOff * 100), 5, " cm",
                    v => Cmd(C("setPiece", ("id", pid), ("armOff", v / 100))), "pcao", Dflt("armour", "armOff", 100));
                Slider("Console button", D(p, "armButton"), 0, ShipDesigner.DesignArmour.ConsoleButtons, 1, "", v => Cmd(C("setPiece", ("id", pid), ("armButton", v))), "pcabt", 0);
                Note(D(p, "armButton") > 0 ? $"Worked by button {D(p, "armButton"):0} on any Utilities console aboard (Inside > Command), and by F on the plate." : "No console button: F on the plate works it. Set a button to work it from a Utilities console.");
                Label("Held by");
                MatCombo("pcab" + pid, Str(p, "armStruts", ShipDesigner.DesignArmour.DefStruts), ShipDesigner.DesignArmour.StrutKinds, v => Cmd(C("setPiece", ("id", pid), ("armStruts", v))));
                Label("Outer cladding");
                MatCombo("pcac" + pid, Str(p, "armClad", ShipDesigner.DesignArmour.DefClad), ShipDesigner.HullBody.CladKinds, v => Cmd(C("setPiece", ("id", pid), ("armClad", v))));
                if (Str(p, "armClad") != "Off")
                    Slider("Panel size", D(p, "armCladSize"), ShipDesigner.HullBody.CladSizeMin, ShipDesigner.HullBody.CladSizeMax, 0.05, " m",
                        v => Cmd(C("setPiece", ("id", pid), ("armCladSize", v))), "pcas", Dflt("armour", "armCladSize"));
                // The plate screen (Karl, 2026-11-27): how it shapes round the hull, and its outline seen flat, sculpted by its edges.
                H3("Plate shape");
                Slider("Follow the hull", Math.Round(D(p, "armFollow", 1) * 100), 0, 100, 5, "%", v => Cmd(C("setPiece", ("id", pid), ("armFollow", v / 100))), "pcaf", 100);
                ArmourOutline(p, pid);
                if (ImGui.Button("Reset shape##sdarmreset"u8))
                    Cmd(C("setPiece", ("id", pid), ("armReset", true)));
                Hint("Follow 100%: it bends with the hull at its stand-off; 0%: flat. Drag the outline's points up or down to grow or cut its edges; Reset squares it again. F in the game: its rams push it out slowly, F again lets it go.");
            }
            var turn = D(p, "turn");
            var roomId = I(p, "room");
            string RoomText()
            {
                var r = ById(rooms, roomId);
                return Found(r) ? RoomName(r) + $" on deck {I(r, "deck") + 1}" : "a room that is gone";
            }
            var drive = Str(k, "group") == "Drives";
            var placing = new List<string>();
            if (B(p, "mirror"))
                placing.Add("mirrored");
            if (B(p, "onPair") && B(p, "pair"))
                placing.Add("on both");
            placing.Add($"{Fmt(turn)} deg");
            if ((sock || drive) && roomId != 0 && ById(rooms, roomId) is var pr0 && Found(pr0))
                placing.Add("into " + RoomName(pr0));
            if (!Group("Placing", string.Join(", ", placing), "pplace", open: true)) // (open to start: used on nearly every piece)
            {
                if (DeleteFooter("Delete", "pc"))
                {
                    Cmd(C("delPiece", ("id", pid)));
                    Select(null, 0);
                }
                return;
            }
            Checkbox("Mirror on its own body##sdpcm", B(p, "mirror"), v => Cmd(C("setPiece", ("id", pid), ("mirror", v))));
            if (B(p, "onPair"))
                Checkbox("Both bodies of the pair##sdpcp", B(p, "pair"), v => Cmd(C("setPiece", ("id", pid), ("pair", v))));
            if (ImGui.Button("Centre##sdpcc"u8))
                Cmd(C("centrePiece", ("id", pid)));
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("Onto the ship's centreline: the middle of its keel or spine, or of a hull's end");
            Row();
            if (ImGui.Button("Turn left##sdpctl"u8))
                Cmd(C("setPiece", ("id", pid), ("turn", turn - 15)));
            Row();
            if (ImGui.Button("Turn right##sdpctr"u8))
                Cmd(C("setPiece", ("id", pid), ("turn", turn + 15)));
            Row();
            ImGui.Text($"{Fmt(turn)} deg");
            if (drive)
                Note($"Its service socket (feed and access panel) is inside, opposite it, in {(roomId != 0 ? RoomText() : "the nearest room it can reach")}.");
            if (sock)
                Note(roomId != 0 ? $"Opens into {RoomText()}." : bay ? $"Opens into no room: there is none within {ShipDesigner.Tolerances.HangarRoomReach:0} m of it. Pick the room it opens into (a wide doorway into it), or put one beside it." : "Opens into the nearest room it can reach.");
            if (drive || sock)
            {
                if (OnButton("Pick its room##sdpcpr", _pickRoomFor == pid))
                {
                    _pickRoomFor = pid;
                    Rebuild();
                    _sdTip = drive ? "Click the room its service socket goes in." : "Click the room it opens into (the rooms show through the hull).";
                }
                if (roomId != 0)
                {
                    Row();
                    if (ImGui.Button("Nearest room##sdpcnr"u8))
                        Cmd(C("setPiece", ("id", pid), ("room", 0)));
                }
                if (sock && !bay)
                {
                    Row();
                    if (ImGui.Button("Add a room behind it##sdpcar"u8))
                        Cmd(C("autoRoom", ("id", pid)));
                }
            }
            if (DeleteFooter("Delete", "pc"))
            {
                Cmd(C("delPiece", ("id", pid)));
                Select(null, 0);
            }
            return;
        }
        if (_selKind == "room")
        {
            var r = ById(rooms, _selId);
            if (!Found(r))
                return;
            RoomInspector(r, rooms);
            return;
        }
        if (_selKind == "hull")
        {
            var h = ById(Arr(S, "hulls"), _selId);
            if (!Found(h))
                return;
            var st = Arr(h, "stations").ToList();
            var len = D(st[^1], "z") - D(st[0], "z");
            // In the Hull tab the body's whole editor is here (Karl, 2026-11-30, usability step 3: it was a long scroll on the left while
            // this side stayed empty): its shape first, its look in folding sections under it.
            if (_sdMode == "hull")
            {
                StationPanel(h);
                return;
            }
            Subject(Str(h, "name"));
            Note($"{Fmt(len)} m long, {st.Count - 1} segments, {string.Join("/", st.Select(s => Arr(s, "p").Count()).Distinct())} points a profile{(B(h, "mirror") ? ", a mirrored pair" : "")}. Drag the arrows to move the body.");
            return;
        }
        if (InsideTab)
        {
            ShipWideSettings();
            return;
        }
        H2("Selection");
        Note(_sdMode == "pieces" ? "Click a piece to pick it." : "Click a hull body to pick it.");
    }

    /// <summary>
    /// A picked door's way of opening (Karl, 2026-12-02): Sliding with one leaf or two, or Hinged, opening into one of its two rooms with its
    /// hinge at one end of the wall (named for the way that end lies on the ship: fore or aft, left or right).
    /// </summary>
    private void DoorOpening(JsonElement p, int pid, Func<int, string> nm)
    {
        var style = Str(p, "style", ShipDesigner.DesignDoors.Sliding);
        var hinged = style == ShipDesigner.DesignDoors.Hinged;
        Label("Opens");
        EndRow();
        if (WrapButton("Sliding##sddsty0", !hinged))
            Cmd(C("setDoor", ("id", pid), ("style", ShipDesigner.DesignDoors.Sliding)));
        if (WrapButton("Hinged##sddsty1", hinged))
            Cmd(C("setDoor", ("id", pid), ("style", ShipDesigner.DesignDoors.Hinged)));
        EndRow();
        if (!hinged)
        {
            Label("Leaves");
            EndRow();
            var leaves = I(p, "leaves", 1);
            if (WrapButton("One##sddlv1", leaves != 2))
                Cmd(C("setDoor", ("id", pid), ("leaves", 1)));
            if (WrapButton("Two, parting in the middle##sddlv2", leaves == 2))
                Cmd(C("setDoor", ("id", pid), ("leaves", 2)));
            EndRow();
            Note(leaves == 2 ? "Each leaf slides into the wall on its own side; F on either opens both." : "Its leaf slides into the wall on the side with more of it.");
            return;
        }
        int ra = I(p, "a"), rb = I(p, "b"), into = I(p, "into");
        Label("Opens into");
        EndRow();
        if (WrapButton("The bigger room##sddin0", into == 0))
            Cmd(C("setDoor", ("id", pid), ("into", 0)));
        foreach (var rid in new[] { ra, rb })
            if (WrapButton($"{nm(rid)}##sddin{rid}", into == rid))
                Cmd(C("setDoor", ("id", pid), ("into", rid)));
        EndRow();
        // The wall's two ends by how they lie on the ship: a wall along z (its normal across x) runs fore and aft; one along x, left to right.
        var s0 = V3(Get(p, "s0"));
        var s1 = V3(Get(p, "s1"));
        var alongZ = MathF.Abs(s1.Z - s0.Z) > MathF.Abs(s1.X - s0.X);
        var (lo, hi) = Stacked ? ("Low", "High") : alongZ ? ("Aft", "Fore") : ("Left", "Right"); // (+z is fore, +x right: as a hangar's shutter sides)
        var hinge = I(p, "hinge");
        Label("Hinge side");
        EndRow();
        if (WrapButton("Where more wall is##sddhg0", hinge == 0))
            Cmd(C("setDoor", ("id", pid), ("hinge", 0)));
        if (WrapButton($"{lo} end##sddhg-1", hinge < 0))
            Cmd(C("setDoor", ("id", pid), ("hinge", -1)));
        if (WrapButton($"{hi} end##sddhg1", hinge > 0))
            Cmd(C("setDoor", ("id", pid), ("hinge", 1)));
        EndRow();
        Note("The plan shows the leaf part open, from its hinge into the room it swings into.");
    }

    private void RoomInspector(JsonElement r, List<JsonElement> rooms)
    {
        var rid = I(r, "id");
        var rd = I(r, "deck");
        var stacked = Stacked;
        // One room inspector in every view of the Interior tab (usability step 4), its own settings first (Sean, 2026-12-04, UI review:
        // name, kind, size, the hull ticks, then ladders and lifts folded, the look folds, Merge and Split, Remove room at the foot).
        Subject(RoomName(r), $"deck {rd + 1}, {Fmt(D(r, "area"))} m2");
        Label("Kind");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##sdrkind"u8, Str(r, "kind")))
        {
            foreach (var k in Arr(CAT, "rooms"))
                if (ImGui.Selectable(Str(k, "name"), Str(k, "name") == Str(r, "kind")))
                    Cmd(C("setRoom", ("id", rid), ("kind", Str(k, "name"))));
            ImGui.EndCombo();
        }
        Label("Name");
        TextBox("roomlabel" + rid, Str(r, "label"), v => Cmd(C("setRoom", ("id", rid), ("label", v))), Str(r, "kind"));
        // From and to on one row under their name (two boxes with their - and + don't fit after the label column).
        var half = 0f;
        foreach (var (a, b, la) in new[] { ("x0", "x1", "Across x (m), from and to"), ("z0", "z1", "Along z (m), from and to") })
        {
            ImGuiSafe.TextColored(SdLabel, la);
            half = (ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ItemSpacing.X) / 2;
            Num("r" + a + rid, D(r, a), v => Cmd(C("setRoom", ("id", rid), (a, v))), 0.25, half);
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("From");
            Row();
            Num("r" + b + rid, D(r, b), v => Cmd(C("setRoom", ("id", rid), (b, v))), 0.25, half);
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("To");
        }
        Label("Height (m)");
        Num("rh" + rid, D(r, "height"), v => Cmd(C("setRoom", ("id", rid), ("height", v))), 0.25);
        Hint("Drag its top to make it taller (through the decks above). Split cuts it in two parts that stay one room, each sized on its own.");
        Note(Str(r, "kind") == "Hold" ? $"{Fmt(D(r, "area") * D(r, "height"))} m3 of cargo." : B(r, "reached") ? "Reached from a way aboard." : "Not reached from any way aboard yet.");
        Checkbox("Out to the hull (its open sides follow the skin)##sdth", B(r, "toHull"), v => Cmd(C("setRoom", ("id", rid), ("toHull", v))));
        if (B(r, "toHull") && !stacked)
        {
            // Short labels, the rest as a tooltip (Sean, 2026-12-04, UI review step 1 A: the long ones ran off the panel).
            Checkbox("Run on into the nose##sdro", B(r, "runOn"), v => Cmd(C("setRoom", ("id", rid), ("runOn", v))));
            if (ImGui.IsItemHovered())
                ImGuiSafe.WrappedTooltip("Its fore end follows the hull; it can't be dragged while on.", 320 * _scale);
            Checkbox("Run on into the stern##sdra", B(r, "runAft"), v => Cmd(C("setRoom", ("id", rid), ("runAft", v))));
            if (ImGui.IsItemHovered())
                ImGuiSafe.WrappedTooltip("Its aft end follows the hull; it can't be dragged while on.", 320 * _scale);
        }
        if (Group("Ladders and lifts", "", "rladder"))
        {
            EndRow();
            foreach (var (k, dir, t) in new[] { ("Ladder", -1, "Ladder down"), ("Ladder", 1, "Ladder up"), ("Lift", -1, "Lift down"), ("Lift", 1, "Lift up") })
                if (WrapButton($"{t}##sdrr{t}", _placingRiser is { } pr && pr.Room == rid && pr.Kind == k && pr.Dir == dir, OtherDeck(rd, dir) < 0))
                {
                    _placingRiser = (k, dir, rid);
                    _sdDeck = rd;
                    Rebuild();
                    _sdTip = $"Click where in {RoomName(r)} the {k.ToLowerInvariant()} goes (it reaches the room {(dir < 0 ? "below" : "above")}).";
                }
            EndRow();
            Hint("Then click where in the room it goes; off the room puts it in the middle.");
            // Doors are pieces now (Karl, 2026-12-02): dragged from Fit out onto the wall two rooms share, not added from here.
            Hint("Doors and windows between rooms: drag a Door, a Sliding door or an Interior window from Fit out onto the wall two rooms share.");
        }
        if (Fold("Extend the room##sdfext"))
        {
            var extSides = new List<(string, string)> { ("x0", "Port"), ("x1", "Starboard") };
            extSides.AddRange(stacked ? [("z0", "Down"), ("z1", "Up")] : [("z0", "Fore"), ("z1", "Aft"), ("up", "Ceiling")]);
            EndRow();
            foreach (var (side, t) in extSides)
                if (WrapButton($"{t}##sdext{side}"))
                {
                    var a = Cmd(C("addExt", ("id", rid), ("side", side), ("shape", side == "up" ? _extUp : _extShape), ("depth", side == "up" ? 1 : 1.5), ("width", 2)));
                    if (Str(a, "error").Length > 0)
                        Toast(Str(a, "error"));
                    else
                        Toast("The room grows that way. Shape and size it below.", true);
                }
            EndRow();
            var exts = Arr(r, "exts").ToList();
            string[] wshapes = ["Box", "Bay", "Hex", "Round"];
            if (Choice("Wall shape", [.. wshapes.Select(x => ($"{x}##sdews{x}", _extShape == x))]) is var hw and >= 0 && wshapes[hw] is var wk)
            {
                {
                    _extShape = wk;
                    var last = exts.Select((e, i) => (e, i)).LastOrDefault(x => Str(x.e, "side") != "up");
                    if (last.e.ValueKind == JsonValueKind.Object)
                        Cmd(C("setExt", ("id", rid), ("i", last.i), ("shape", wk)));
                    else
                        Toast("Now pick a wall above: the room grows out of it in this shape.", true);
                }
            }
            string[] cshapes = ["Vault", "Gable", "Hex"];
            if (Choice("Ceiling shape", [.. cshapes.Select(x => ($"{x}##sdecs{x}", _extUp == x))]) is var hc and >= 0 && cshapes[hc] is var ck)
            {
                {
                    _extUp = ck;
                    var last = exts.Select((e, i) => (e, i)).LastOrDefault(x => Str(x.e, "side") == "up");
                    if (last.e.ValueKind == JsonValueKind.Object)
                        Cmd(C("setExt", ("id", rid), ("i", last.i), ("shape", ck)));
                    else
                        Toast("Now press Ceiling above: the ceiling rises in this shape.", true);
                }
            }
            for (var i = 0; i < exts.Count; i++)
            {
                var e = exts[i];
                var ei = i;
                void Set(JsonObject x)
                {
                    var a = Merge("setExt", rid, x.Also("i", ei));
                    if (Str(a, "error").Length > 0)
                        Toast(Str(a, "error"));
                }
                var side = Str(e, "side");
                var up = side == "up";
                var off = side switch { "x0" => "port", "x1" => "starboard", "z0" => stacked ? "the bottom" : "fore", _ => stacked ? "the top" : "aft" };
                Note($"{i + 1}. {Str(e, "shape")} {(up ? "ceiling" : "off " + off)}");
                var eshapes = up ? new[] { "Vault", "Gable", "Hex" } : ["Box", "Bay", "Hex", "Round"];
                if (Choice(null, [.. eshapes.Select(x => ($"{x}##sdex{i}{x}", Str(e, "shape") == x))]) is var he and >= 0)
                    Set(new JsonObject { ["shape"] = eshapes[he] });
                Row();
                if (ImGui.Button($"Delete##sdexd{i}"))
                {
                    var a = Cmd(C("delExt", ("id", rid), ("i", ei)));
                    if (Str(a, "error").Length > 0)
                        Toast(Str(a, "error"));
                }
                Slider(up ? "Rise" : "Depth", Math.Round(D(e, "depth") * 100), 25, 600, 5, " cm", v => Set(new JsonObject { ["depth"] = v / 100 }), "exd" + i);
                if (!up)
                {
                    Slider("Width", Math.Round(D(e, "width") * 100), 50, 1200, 5, " cm", v => Set(new JsonObject { ["width"] = v / 100 }), "exw" + i);
                    Slider("Along the wall", Math.Round(D(e, "t") * 100), 0, 100, 1, "%", v => Set(new JsonObject { ["t"] = v / 100 }), "ext" + i);
                }
            }
            Hint("Grows the room out of a wall (a box, an angled bay, half a hexagon or a round apse) or raises its ceiling (vaulted, gabled or chamfered). Red: it pokes through the skin.");
        }
        void SetW(params (string, JsonNode?)[] kv)
        {
            var a = Cmd(C("setRoom", [("id", rid), .. kv]));
            if (Str(a, "error").Length > 0)
                Toast(Str(a, "error"));
        }
        if (Fold("Glass walls and canopy##sdfglass"))
        {
            // A room's glass (DesignRoomGlass.cs): a band on the walls picked, laid on the skin, and a bubble canopy over its roof.
            var gs = Get(r, "glassSet");
            var on = Arr(gs, "on").Select(x => x.GetString() ?? "").ToList();
            void SetG(params (string K, JsonNode? V)[] kv)
            {
                var go = new JsonObject();
                foreach (var (k, v) in kv)
                    go[k] = v;
                SetW(("glass", go));
            }
            var sides = stacked ? new[] { ("x0", "Port"), ("x1", "Starboard") } : [("z0", "Fore"), ("x0", "Port"), ("x1", "Starboard"), ("z1", "Aft")];
            if (Choice("Glass on", [.. sides.Select(x => ($"{x.Item2}##sdgl{x.Item1}", on.Contains(x.Item1)))]) is var hg and >= 0)
                SetG(("side", sides[hg].Item1), ("glazed", !on.Contains(sides[hg].Item1)));
            if (on.Count > 0)
            {
                if (!stacked && (on.Contains("z0") || on.Contains("z1")) && (on.Contains("x0") || on.Contains("x1")))
                    Slider("Wrap round the sides", Math.Round(D(gs, "wrap", 1.5) * 100), 0, 600, 5, " cm", v => SetG(("wrap", v / 100)), "glwrap");
                Slider("Sill above the floor", Math.Round(D(gs, "sill", 0.9) * 100), 0, 250, 5, " cm", v => SetG(("sill", v / 100)), "glsill");
                Slider("Head below the ceiling", Math.Round(D(gs, "head", 0.15) * 100), 0, 150, 5, " cm", v => SetG(("head", v / 100)), "glhead");
                Slider("Pane width", Math.Round(D(gs, "pane", 1.2) * 100), 40, 400, 5, " cm", v => SetG(("pane", v / 100)), "glpane");
                Slider("Posts", Math.Round(D(gs, "post", 0.08) * 100), 3, 30, 1, " cm", v => SetG(("post", v / 100)), "glpost");
            }
            Checkbox("Bubble canopy over its roof##sdglcan", B(gs, "canopy", false), v => SetG(("canopy", v)));
            if (B(gs, "canopy", false))
            {
                Slider("Canopy height", Math.Round(D(gs, "canopyH", 0.7) * 100), 30, 250, 5, " cm", v => SetG(("canopyH", v / 100)), "glch");
                Slider("Pointed nose", Math.Round(D(gs, "canopyPoint", 0.5) * 100), 0, 100, 1, "%", v => SetG(("canopyPoint", v / 100)), "glcp");
                Slider("Hoops", I(gs, "ribs", 2), 0, 8, 1, "", v => SetG(("ribs", (int)v)), "glribs");
                Slider("Frame", Math.Round(D(gs, "canopyFrame", 0.07) * 100), 3, 30, 1, " cm", v => SetG(("canopyFrame", v / 100)), "glcf");
            }
            foreach (var w in Arr(S, "glass"))
                if (I(w, "id") == rid && !B(w, "ok", true))
                    Hint("Can't lay: " + Str(w, "why"));
            Hint("A band of glass along the walls you pick, from the sill to the head, laid on the skin with a post between panes: a bridge or cockpit's windows. The canopy is a fighter's bubble over a small room's roof.");
        }
        if (Fold("Walls and floor##sdfwall"))
        {
            Slider("Wall thickness", Math.Round(D(r, "wallThick", 0.1) * 100), 0, 30, 1, " cm", v => SetW(("wallThick", v / 100)), "wt", Dflt("room", "wallThick", 100));
            if (ResetAll("rwt", "Wall thickness back to its default"))
                SetW(DfltOf("room", "wallThick"));
            Hint("A shell inside the room's box, so each room has its own walls, back to back with its neighbour's. It stops at the skin and leaves doors between rooms open (0: none).");
            ImGui.Text("Cladding"u8);
            Row();
            MatCombo("rws" + rid, Str(r, "wallStyle", "Plain"), ["Plain", "Panels", "Ribbed", "Padded", "Grate", "Conduit", "Hex", "Industrial", "Corridor", "Zero Day"], v => SetW(("wallStyle", v)), 120);
            Row();
            ImGui.Text("Colour"u8);
            Row();
            Colour("rwc" + rid, Str(r, "wallColour", "#6b7480"), v => SetW(("wallColour", v)));
            Row();
            if (ImGui.Button("Kind's##sdrwck"u8))
                SetW(("wallColour", ""));
            Label("Floor");
            MatCombo("rfl" + rid, Str(r, "floor", "Plates"), ["Plates", "Hex", "Plain", "Diamond", "Grating", "Tiles", "Rubber", "Wood", "Hazard"], v => SetW(("floor", v)), 120);
            Slider("Seed", I(r, "seed"), 0, 999, 1, "", v => SetW(("seed", (int)v)), "rseed", Dflt("room", "seed"));
            if (ResetAll("rwall", "Cladding, colour, floor and seed back to their defaults"))
                SetW([.. DfltOf("room", "wallStyle", "wallColour", "floor", "seed").Where(x => Str(r, "kind") != "Corridor" || x.Item1 is not ("wallStyle" or "floor")),
                    .. Str(r, "kind") == "Corridor" ? DfltOf("corridor", "wallStyle", "floor") : []]);
            Hint("Cladding is relief on the walls when the interior style is Off (the interior has its own). Plates and Hex floors are the interior's plate layer; the others are laid with or without it.");
        }
        if (Fold("Interior##sdfint"))
        {
            void SetI(JsonObject x)
            {
                var a = Merge("setRoom", rid, x);
                if (Str(a, "error").Length > 0)
                    Toast(Str(a, "error"));
            }
            var style = Str(r, "interior", "Off");
            string[] styles = ["Off", "Clean", "Industrial"];
            if (Choice("Style", [.. styles.Select(k => ($"{k}##sdis{k}", style == k))]) is var hi and >= 0)
                SetI(new JsonObject { ["interior"] = styles[hi] });
            var wear = Str(r, "wear", "None");
            string[] wears = ["None", "Worn", "Wrecked"];
            if (Choice("Wear", [.. wears.Select(k => ($"{k}##sdiw{k}", wear == k))]) is var hw2 and >= 0)
                SetI(new JsonObject { ["wear"] = wears[hw2] });
            Slider("Rib spacing", D(r, "ribSpacing", 2), 1, 4, 0.25, " m", v => SetI(new JsonObject { ["ribSpacing"] = v }), "rib", Dflt("room", "ribSpacing"));
            if (ResetAll("rrib", "Rib spacing back to its default"))
                SetW(DfltOf("room", "ribSpacing"));
            ImGui.Text("Panels"u8);
            Row();
            Colour("panel" + rid, Str(r, "panelColour", "#d9dee3"), v => SetI(new JsonObject { ["panelColour"] = v }));
            Row();
            ImGui.Text("Trim"u8);
            Row();
            Colour("trim" + rid, Str(r, "trimColour", "#e0a526"), v => SetI(new JsonObject { ["trimColour"] = v }));
            Row();
            var lights = B(r, "lights", true);
            if (OnButton(lights ? "Lights on##sdli" : "Lights off##sdli", lights))
                SetI(new JsonObject { ["lights"] = !lights });
            Hint("Cladding on the room's inside: framed panels, ribs at the spacing, a kick plate, light strips on the ceiling and floor. Industrial adds vents and hazard trim. Doors stay clear. Worn and Wrecked leave panels missing, broken or hanging, the cables and pipes behind them showing.");
        }
        // One row: Merge with... and Split (Fable's note on step 2: the room's own settings first, these at its foot).
        if (OnButton("Merge with...##sdmerge", _mergeFrom == rid))
        {
            _mergeFrom = _mergeFrom == rid ? 0 : rid;
            _mergeAcross = null;
            Rebuild();
            _sdTip = _mergeFrom != 0 ? "Click the room to merge into this one (on this deck, or the deck above or below)." : ModeTip;
        }
        Row();
        if (ImGui.Button("Split##sdsplitr"u8))
        {
            var sa = Cmd(C("splitRoom", ("id", rid)));
            if (Str(sa, "error").Length == 0)
                Select("room", I(sa, "id"));
        }
        if (_mergeAcross is { } ma && ma.A == rid && ById(rooms, ma.B) is var o && Found(o))
        {
            void Go(string owner)
            {
                var a = Cmd(C("mergeRoom", ("a", ma.A), ("b", ma.B), ("owner", owner)));
                _mergeAcross = null;
                if (Str(a, "error").Length > 0)
                    Toast(Str(a, "error"));
                else
                {
                    var kept = ById(Arr(S, "rooms"), owner == "a" ? rid : ma.B);
                    if (Found(kept))
                    {
                        _sdDeck = I(kept, "deck");
                        Select("room", I(kept, "id"));
                    }
                    Toast("Merged through both decks. Undo splits them again.", true);
                }
            }
            Note($"One room through deck {rd + 1} and deck {I(o, "deck") + 1}. Which deck owns it (its plan, and where it is listed)?");
            if (ImGui.Button($"Deck {rd + 1} ({RoomName(r)})##sdma"))
                Go("a");
            Row();
            if (ImGui.Button($"Deck {I(o, "deck") + 1} ({RoomName(o)})##sdmb"))
                Go("b");
            Row();
            if (ImGui.Button("Cancel##sdmc"u8))
                _mergeAcross = null;
        }
        if (DeleteFooter("Remove room", "r"))
        {
            Cmd(C("delRoom", ("id", rid)));
            Select(null, 0);
        }
    }

    /// <summary>The right panel's tab: 0 Inspect, 1 Checks.</summary>
    private int _rightTab;

    /// <summary>The problem count last seen (a rise after an edit pulses the Checks tab's count until then).</summary>
    private int _checksSeen = -1;
    private double _checksPulseUntil;

    /// <summary>The Checks tab has been opened by itself once for this design's first-run steps.</summary>
    private bool _checksFirstRunShown;

    /// <summary>The next of a group of like problems a click on the group picks (the group's text: how far round it has got).</summary>
    private readonly Dictionary<string, int> _checkTurn = [];

    /// <summary>The right panel's two tabs, Inspect and Checks N (UI review step 2 G), in the bar's tab look.</summary>
    private void RightTabs()
    {
        var issues = Arr(S, "issues").ToList();
        var errs = issues.Count(i => Str(i, "level") == "error");
        if (_checksSeen >= 0 && issues.Count > _checksSeen)
            _checksPulseUntil = _sdNow + 2.5; // (a new problem: the count pulses; the tab stays where it is)
        _checksSeen = issues.Count;
        if (!_checksFirstRunShown && Arr(S, "firstRun").Any(x => !B(x, "done")) && !_firstRunHidden)
        {
            _checksFirstRunShown = true;
            _rightTab = 1; // (first-run steps left: the panel opens on Checks once, where they are listed)
        }
        if (PanelTab("INSPECT", _rightTab == 0, "", default, false, "rt0"))
            _rightTab = 0;
        ImGui.SameLine(0, 16 * _scale);
        if (PanelTab("CHECKS", _rightTab == 1, issues.Count > 0 ? $"{issues.Count}" : "", errs > 0 ? ThBad : ThWarn, _sdNow < _checksPulseUntil, "rt1"))
            _rightTab = 1;
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip(issues.Count > 0 ? $"{errs} to fix, {issues.Count - errs} to look at" : "All clear");
        PanelTabsRule();
    }

    /// <summary>A tab at a panel's top in the bar's tab look: the title face, dim, the open one bright and underlined in amber; an
    /// optional count after the name in its own colour, pulsing while <paramref name="pulse"/>. True when clicked.</summary>
    private bool PanelTab(string text, bool on, string count, float4 countCol, bool pulse, string id)
    {
        var dl = ImGui.GetWindowDrawList();
        ImGui.PushFont(FontHead, 17);
        var ts = ImGui.CalcTextSize(text);
        var cs = count.Length > 0 ? ImGui.CalcTextSize(count) : default;
        var w = ts.X + (count.Length > 0 ? cs.X + 13 * _scale : 0) + 4 * _scale;
        var h = ts.Y + 8 * _scale;
        var at = ImGui.GetCursorScreenPos();
        var hit = ImGui.InvisibleButton($"##sdpt{id}", new float2(w, h));
        var hot = ImGui.IsItemHovered();
        dl.AddText(at + new float2(2 * _scale, 2 * _scale), Sd8(on || hot ? ThText : ThDim), text);
        if (count.Length > 0)
        {
            var cp = at + new float2(2 * _scale + ts.X + 10 * _scale, 2 * _scale); // (clear of the pulse's backing: PC look, step 2)
            var c = countCol;
            if (pulse)
            {
                var t = (float)(0.5 + 0.5 * Math.Sin(_sdNow * 10));
                dl.AddRectFilled(cp - new float2(3 * _scale, 1 * _scale), cp + cs + new float2(3 * _scale, 1 * _scale), Sd8(countCol with { W = 0.25f + 0.35f * t }), 2 * _scale);
                c = new float4(countCol.X + (1 - countCol.X) * t * 0.5f, countCol.Y + (1 - countCol.Y) * t * 0.5f, countCol.Z + (1 - countCol.Z) * t * 0.5f, 1);
            }
            dl.AddText(cp, Sd8(c), count);
        }
        ImGui.PopFont();
        if (on)
            dl.AddRectFilled(new float2(at.X, at.Y + h - 2.5f * _scale), new float2(at.X + w, at.Y + h), Sd8(ThAmber));
        return hit;
    }

    /// <summary>The rule under a panel's tabs.</summary>
    private static void PanelTabsRule()
    {
        var x0 = ImGui.GetWindowPos().X + ImGui.GetStyle().WindowPadding.X;
        var x1 = ImGui.GetWindowPos().X + ImGui.GetWindowWidth() - ImGui.GetStyle().WindowPadding.X;
        var ly = ImGui.GetItemRectMax().Y;
        ImGui.GetWindowDrawList().AddLine(new float2(x0, ly), new float2(x1, ly), Sd8(ThLine));
        ImGui.Spacing();
    }

    private void Checks()
    {
        var issues = Arr(S, "issues").ToList();
        var errs = issues.Count(i => Str(i, "level") == "error");
        // The status in body text and its colour (the tab carries the heading: Fable's note on step 1).
        var head = issues.Count > 0 ? $"{errs} to fix, {issues.Count - errs} to look at." : "All clear.";
        ImGuiSafe.TextColored(errs > 0 ? SdBad : issues.Count > 0 ? SdWarn : SdGood, head);
        FirstRunList(); // (the first-run steps, while any is left: UiShipDesignerHelp.cs)
        if (issues.Count > 0)
            Checkbox("Pins in the view##sdpins", _vPins, v => _vPins = v);
        if (issues.Count == 0)
            ImGuiSafe.TextColoredWrapped(SdGood, "Every room fits, every socket opens into a room, and every room can be reached.");
        // Automatic fixes (ShipDesigner/DesignFixes.cs): a button on each problem that has a safe one, and Fix all; each is one undo step.
        var fixable = issues.Count(i => Str(i, "fix").Length > 0 && !B(i, "fixOne")); // (a fix that adds a room or a connector: its own button only)
        if (fixable > 0 && ImGui.Button($"Fix all ({fixable})##sdfixall"))
        {
            var was = issues.Count;
            var a = Cmd(C("fixAll"));
            if (Str(a, "error").Length == 0)
            {
                var left = Arr(S, "issues").Count();
                Toast($"{(was - left > 0 ? $"{was - left} fixed" : "Fixed")}, {(left > 0 ? $"{left} left for you" : "all clear")}. Undo takes it back.", true);
            }
            return; // (the list is the new scene's next frame)
        }
        // Like problems (the same words, on different things: three drives with the same service socket) are one line with a count;
        // a click picks the next of them in turn (Karl, 2026-11-30: they filled the list).
        var groups = new List<(string Text, List<JsonElement> Of)>();
        foreach (var i in issues)
        {
            var t = Str(i, "text");
            var g = groups.FindIndex(x => x.Text == t);
            if (g < 0)
                groups.Add((t, [i]));
            else
                groups[g].Of.Add(i);
        }
        var n = 0;
        foreach (var (text, of) in groups)
        {
            var i = of[0];
            var col = Str(i, "level") == "error" ? SdBad : SdWarn;
            ImGui.PushStyleColor(ImGuiCol.Text, col);
            ImGui.Bullet();
            ImGui.SameLine();
            ImGuiSafe.TextWrapped(of.Count > 1 ? $"{text} (x{of.Count})" : text);
            n++;
            var hovered = ImGui.IsItemHovered();
            var clicked = ImGui.IsItemClicked();
            if (Str(Get(i, "fit"), "words") is { Length: > 0 } fw)
            {
                // The numbers the check measured (ShipDesigner/Tolerances.cs, Fit), under its words.
                ImGui.Indent();
                ImGuiSafe.TextDisabled(fw);
                ImGui.Unindent();
                hovered |= ImGui.IsItemHovered();
                clicked |= ImGui.IsItemClicked();
            }
            if (hovered)
                HoverFit(FitOf(i));
            if (hovered)
                ImGuiSafe.SetTooltip(Str(i, "what").Length == 0 ? (Str(i, "jump").Length > 0 ? "Click to go where it is fixed." : "A problem of the whole ship.") : of.Count > 1 ? "Click to pick one; click again for the next." : "Click to pick it.");
            if (clicked)
            {
                var k = _checkTurn.GetValueOrDefault(text) % of.Count;
                _checkTurn[text] = k + 1;
                PickCheck(of[k]);
                _fitPicked = FitOf(of[k]);
            }
            ImGui.PopStyleColor();
            if (Str(i, "fix") is { Length: > 0 } label)
            {
                ImGui.Indent();
                var hit = ImGui.SmallButton($"{label.Replace("#", "")}{(of.Count > 1 ? " (first)" : "")}##sdfix{n}"); // (a room's name may hold ImGui's ## id mark)
                if (ImGui.IsItemHovered())
                    ImGuiSafe.SetTooltip(of.Count > 1 ? "Fix the first of these automatically (Fix all does them all; undo takes it back)." : "Fix this automatically (undo takes it back).");
                ImGui.Unindent();
                if (hit)
                {
                    Cmd(C("fix", ("text", Str(i, "text")), ("what", Str(i, "what")), ("n", 0)));
                    return; // (the list is the new scene's next frame)
                }
            }
        }
    }

    /// <summary>A check clicked: its room, passage, riser, body or piece picked, in the tab that shows it; a problem of the whole ship
    /// goes where it is fixed by hand (UiShipDesignerPins.cs).</summary>
    private void PickCheck(JsonElement i) => PickWhat(Str(i, "what"), Str(i, "jump"));

    private void PickWhat(string whatText, string jump)
    {
        if (!SplitWhat(whatText, out var type, out var id))
        {
            if (jump.Length > 0)
                JumpTo(jump);
            return;
        }
        if (type == "riser")
        {
            if (!InsideTab || _roomView != null)
                SetInsideView(_insideLast);
            Select(type, id);
        }
        else if (type == "hull")
        {
            if (_sdMode != "hull" || _roomView != null)
                SetMode("hull");
            Select("hull", id);
        }
        else if (type == "room")
        {
            var r = ById(Arr(S, "rooms"), id);
            if (Found(r))
            {
                // The Interior tab, in the view it was last in (Solo goes back to it), on the room's deck.
                if (!InsideTab || _roomView != null)
                    SetInsideView(_insideLast);
                SetPlanDeck(I(r, "deck"));
                Select("room", id);
            }
        }
        else if (type == "passage")
        {
            if (_sdMode != "interior" || _roomView != null)
                SetInsideView("whole"); // (a passage runs through an arm between bodies: the 3D view shows it)
            Select("passage", id);
        }
        else if (type == "piece")
        {
            // A seat or furniture is Interior's (where its pin and badge are), in a plan view; the rest is Exterior's.
            if (PieceInside(Str(ById(Arr(S, "pieces"), id), "socket")))
            {
                if (!Plan || _roomView != null)
                    SetInsideView(Plan ? (_planTilt ? "cutaway" : "top") : _insideLast is "cutaway" or "top" ? _insideLast : "cutaway");
            }
            else if (_sdMode != "pieces" || _roomView != null)
                SetMode("pieces");
            Select("piece", id);
        }
    }

    /// <summary>The ship's numbers, under the inspector.</summary>
    /// <summary>What a hull light bar's cladding setting does (DesignLightBars.Lift, Cuts); the page says the same.</summary>
    private static string BarCladHint(string mode, bool clad) => (mode switch
    {
        "Flush" => "Flush: the plates are cut close round it and it stands on a housing, its face level with the plates' tops.",
        "Over" => "Over: the plates run on under it and it sits on a housing over them.",
        _ => "Cut: the plates are cut round its whole length and it lies on the skin in the channel (Gap sets how wide).",
    }) + (clad ? "" : " This body has no cladding yet, so it lies on the skin.");
}

internal static class SdJsonExt
{
    public static JsonObject Also(this JsonObject o, string k, JsonNode? v)
    {
        o[k] = v;
        return o;
    }
}
