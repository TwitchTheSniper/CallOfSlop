using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Planner Console's slicer (design: the "Ship slicer" Artifact, Sheets 1-3; contract: the project's ship-slicer/CONTRACT.md; Sean,
/// 2026-11-30: slicing moved out of the Ship Designer, which keeps the shape only, into the Planner Console, where the designer opens with
/// this tab alone: <see cref="ShipDesignerPlanner"/>, and the slice is kept per works, <see cref="SliceStore"/>):
/// the skin cut into Hull Section pieces. Bands run one way (horizontal strakes or vertical rings) at a band size the player sets; hand
/// cuts are added, dragged and taken off on the hull. Everything here reads the model's <c>scene.slices</c> and sends its slice
/// commands (setSlice, addCut, moveCut, delCut, resetCuts) through the session; the pieces are drawn coloured on the hull from their
/// own meshes, red when no listed machine holds them, and the cut lines are the skin crossed by each cut's plane.
/// </summary>
public sealed partial class Ui
{
    /// <summary>
    /// The design that "Send pieces to works" asked to send (its JSON, the slice settings and hand cuts in it): Program takes it and
    /// hands it to the works (the nearest Building Station builds the sliced blueprint) and sets it back to null. Null when nothing is waiting.
    /// </summary>
    public string? ShipDesignerSendPieces;

    /// <summary>Raised with the design's JSON when "Send pieces to works" is pressed (the same JSON <see cref="ShipDesignerSendPieces"/> holds).</summary>
    public event Action<string>? ShipDesignerPiecesSent;

    private string? _slicePiece;        // the picked piece's or deck strip's id, or null
    private bool _sliceDecks;           // the deck strips drawn (the hull see-through)
    private bool _sliceAdding;          // "+ Add cut" is waiting for a click on the hull
    private string _sliceCutDir = "";   // the next hand cut's direction: "h" a height, "v" a place along; "" the bands' own

    /// <summary>A cut line as drawn: the skin crossed by its plane (world segments, pushed out a little), and the hand cut it is, if any.</summary>
    private sealed class SliceLine
    {
        public int Id, Hull;
        public string Dir = "h";
        public double At;
        public bool Auto;
        public readonly List<Vector3> Seg = [];
    }

    private readonly List<SliceLine> _sliceLines = [];

    private static readonly (string Key, string Name)[] SliceLimits =
    [
        ("oven", "Bake Oven 20 x 6 m"), ("ovenXL", "Bake Oven XL 50 x 34 m"), ("section", "Hull Section limit 32 x 16 m"),
    ];

    // Piece colours on the hull (sRGB): far apart side by side, none of them red, which is kept for a piece too big.
    private static readonly uint[] SlicePalette = [0x4f8fd8, 0x5cc08a, 0xd8b04f, 0x9a7ad8, 0x4fc4c8, 0xc88a5a, 0x8ab04f, 0xc86fa8];
    private static readonly uint[] SliceDeckPalette = [0xb8c4cc, 0x8c9aa4];
    private const uint SliceTooBig = 0xe0412e, SliceAutoLine = 0x7ec4ff, SliceHandLine = 0xffb02e, SlicePickedLine = 0xffffff;

    private JsonElement Slices => Get(S, "slices");

    private string SliceDir => Str(Slices, "dir", "h");

    private string NextCutDir => _sliceCutDir.Length > 0 ? _sliceCutDir : SliceDir;

    private static string LimitName(string key) => SliceLimits.FirstOrDefault(l => l.Key == key).Name ?? key;

    private static string FitsName(string fits) => fits switch
    {
        "oven" => "Bake Oven",
        "ovenXL" => "Bake Oven XL",
        "section" => "Hull Section only",
        _ => "too big",
    };

    /// <summary>The tab's state back to a fresh one (another mode, a design loaded).</summary>
    private void SliceReset()
    {
        _sliceAdding = false;
        _slicePiece = null;
        if (_selKind == "cut")
            Select(null, 0, false);
    }

    // ---------- the left panel

    private void SliceLeftPanel()
    {
        var sl = Slices;
        if (!Found(sl))
        {
            H2("Slice");
            Hint("This version of the designer can't slice yet.");
            return;
        }
        H2("Slice");
        Hint("Cuts the skin into pieces the works can make. Decks, rooms and fittings are left as they are.");

        H3("Bands");
        var dir = SliceDir;
        if (OnButton("Horizontal##slh", dir == "h"))
            Cmd(C("setSlice", ("dir", "h")));
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Long strips one above the other, like a ship's strakes: good for long plain panels");
        Row();
        if (OnButton("Vertical##slv", dir == "v"))
            Cmd(C("setSlice", ("dir", "v")));
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Rings one behind the other, bow to stern: each one a station-to-station piece");
        Slider(dir == "h" ? "Band height" : "Band length", D(sl, "size", 3), 0.5, 32, 0.5, " m", v => Cmd(C("setSlice", ("size", v))), "slsize", 3.0);
        // Panel length: 0 is auto (as long as the largest piece allows); set, the skin is cut both ways, a grid.
        var plen = D(sl, "length");
        Slider("Panel length", plen, 0, 32, 0.5, " m", v => Cmd(C("setSlice", ("length", v < 0.5 ? 0 : v))), "sllen", 0);
        Hint(plen < 0.5 ? "Panel length 0: auto, each panel as long as the largest piece allows. Set it to cut a grid."
            : dir == "h" ? $"A joint every {Fmt(plen)} m along the ship." : $"Each ring split round its girth at about {Fmt(plen)} m.");
        var joints = Str(sl, "joints", "stagger");
        ImGui.Text("Joints"u8);
        Row();
        if (OnButton("Staggered##sljs", joints == "stagger"))
            Cmd(C("setSlice", ("joints", "stagger")));
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Every other band's joints sit half a panel on, so seams don't line up");
        Row();
        if (OnButton("Parallel##sljp", joints == "parallel"))
            Cmd(C("setSlice", ("joints", "parallel")));
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Joints in line from band to band");
        if (dir == "h")
            Checkbox("Snap to hull corners##slsnap", B(sl, "snap", true), v => Cmd(C("setSlice", ("snap", v))));
        DeckPieceControls(sl);
        Checkbox("Show deck strips##sldecks", _sliceDecks, v =>
        {
            _sliceDecks = v;
            Rebuild();
        });
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Each deck cut into strips across the ship, wall to wall, a band deep: the hull goes see-through to show them");

        H3("Largest piece");
        var limit = Str(sl, "limit", "oven");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##sllimit"u8, LimitName(limit)))
        {
            foreach (var (k, n) in SliceLimits)
                if (ImGui.Selectable(n, k == limit))
                    Cmd(C("setSlice", ("limit", k)));
            ImGui.EndCombo();
        }
        Hint("A piece bigger than this is cut again where it can be; one that still won't fit turns red.");

        H3("Hand cuts");
        var cuts = Arr(sl, "cuts").ToList();
        var next = NextCutDir;
        if (OnButton("At a height##slcdh", next == "h"))
            _sliceCutDir = "h";
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("The next cut runs along the ship at one height");
        Row();
        if (OnButton("Across##slcdv", next == "v"))
            _sliceCutDir = "v";
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("The next cut goes across the ship at one place along it");
        if (OnButton("+ Add cut##sladd", _sliceAdding))
        {
            _sliceAdding = !_sliceAdding;
            _sdTip = _sliceAdding ? "Click the hull where the cut goes (Shift: keep adding). Esc stops." : SdTips["slice"];
        }
        Row();
        if (OnButton("Reset to auto##slreset", false, cuts.Count == 0))
        {
            Cmd(C("resetCuts"));
            SliceReset();
            Rebuild();
        }
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Takes off every hand cut: only the bands are left");
        Hint(cuts.Count == 0 ? "No hand cuts. Drag a cut on the hull to move it; pick one and press Delete to take it off."
            : $"{cuts.Count} hand cut{(cuts.Count == 1 ? "" : "s")}. Drag one to move it; pick one and press Delete to take it off.");

        ImGui.Separator();
        var count = I(sl, "count");
        var tooBig = I(sl, "tooBig");
        var deckCount = I(sl, "deckCount");
        tooBig += Arr(sl, "decks").Count(d => Str(d, "fits").Length == 0);
        ImGui.Text($"{count} piece{(count == 1 ? "" : "s")}, {deckCount} deck strip{(deckCount == 1 ? "" : "s")}");
        if (tooBig > 0)
        {
            ImGui.SameLine();
            ImGuiSafe.TextColored(SdBad, $"{tooBig} too big");
        }
        var canSend = count > 0 && tooBig == 0 && ShipDesignerPlanner != null; // (Sean, 2026-11-30: pieces are sent from a Planner Console's slicer only)
        ImGui.PushStyleColor(ImGuiCol.Button, canSend ? SdOn : SdOff);
        if (!canSend)
            ImGui.BeginDisabled();
        var send = ImGui.Button("Send pieces to works##slsend"u8, new float2(-1, 0));
        if (!canSend)
            ImGui.EndDisabled();
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGuiSafe.SetTooltip(ShipDesignerPlanner == null ? "Slice and send at a Planner Console: it sends the pieces to its works"
                : tooBig > 0 ? "A red piece is too big for every machine: cut it, or pick a bigger largest piece"
                : count == 0 ? "Nothing to send" : "The works' final assembly station builds the ship from these pieces, keel first, bow to stern");
        if (send && canSend)
            SliceSend();
    }

    /// <summary>
    /// Deck piece length (slice.deckPiece, m; 0 the whole deck as one piece): the works cut each deck along the ship into equal pieces
    /// of at most this, on band edges, so a deck fits the line stations and ovens the player has. Smaller pieces take longer to make.
    /// </summary>
    private void DeckPieceControls(JsonElement sl)
    {
        var runs = Arr(sl, "deckRuns").Where(r => I(r, "copy") == 0).ToList();
        if (runs.Count == 0)
            return;
        H3("Deck pieces");
        var dp = D(sl, "deckPiece");
        Checkbox("Whole deck, one piece##sldpw", dp <= 0, v => Cmd(C("setSlice", ("deckPiece", v ? 0 : 20))));
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Off: each deck is cut along the ship into pieces that fit your line stations and ovens (smaller pieces take longer)");
        if (dp > 0)
            Slider("Deck piece length", Math.Clamp(dp, 6, 48), 6, 48, 1, " m", v => Cmd(C("setSlice", ("deckPiece", v))), "sldp", 20);
        foreach (var r in runs)
        {
            var len = D(r, "len");
            var bands = Math.Max(1, I(r, "bands"));
            var n = dp <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling(len / dp - 1e-6));
            var each = Math.Min(len, Math.Ceiling((double)bands / n) * len / bands); // (whole bands a piece)
            Hint($"deck {I(r, "deck") + 1}: {n} piece{(n == 1 ? "" : "s")} of {(n > 1 ? "up to " : "")}{Fmt(each)} m");
        }
    }

    /// <summary>"Send pieces to works": the design (with its slices) for Program to hand to the works.</summary>
    private void SliceSend()
    {
        KeepPlannerSlice(); // (what was sent is the works' slice: SliceStore)
        var json = _sd!.Save();
        ShipDesignerSendPieces = json;
        ShipDesignerPiecesSent?.Invoke(json);
        Toast($"{I(Slices, "count")} pieces sent to the works.", true);
    }

    // ---------- the right panel: what is picked, and the pieces

    private void SliceInspector()
    {
        var sl = Slices;
        var pieces = Arr(sl, "pieces").ToList();
        if (_selKind == "cut")
        {
            var c = Arr(sl, "cuts").FirstOrDefault(x => I(x, "id") == _selId);
            if (Found(c))
            {
                var cid = I(c, "id");
                H2("Hand cut", Str(c, "dir") == "h" ? "at a height" : "across");
                ImGui.Text(Str(c, "dir") == "h" ? "Height"u8 : "Along the ship"u8);
                ImGui.SameLine();
                Num("slcut", D(c, "at"), v => Cmd(C("moveCut", ("id", cid), ("at", v))), 0.1, 110 * _scale);
                ImGui.SameLine();
                ImGuiSafe.TextColored(SdDimText, "m");
                if (ImGui.Button("Take this cut off##sldel"u8))
                {
                    Cmd(C("delCut", ("id", cid)));
                    Select(null, 0);
                }
                ImGui.Separator();
            }
            else
                Select(null, 0, false); // (ids are renumbered when a design loads, undo included: the pick is let go)
        }
        else if (_slicePiece != null && pieces.FirstOrDefault(p => Str(p, "id") == _slicePiece) is { ValueKind: JsonValueKind.Object } pk)
        {
            var fits = Str(pk, "fits");
            H2(Str(pk, "id"), SideName(pk));
            ImGui.Text($"{Fmt(D(pk, "len"))} x {Fmt(D(pk, "w"))} m, {Fmt(D(pk, "z0"))} to {Fmt(D(pk, "z1"))} m along");
            ImGui.Text($"Facets {I(pk, "k0")} to {I(pk, "k1")}");
            if (fits.Length == 0)
                ImGuiSafe.TextColoredWrapped(SdBad, "Too big for every machine. Add a cut across it, or a smaller band size.");
            else
                ImGuiSafe.TextColoredWrapped(SdGood, $"Made in: {FitsName(fits)}");
            if (Str(pk, "why") is { Length: > 0 } why)
                ImGuiSafe.TextColoredWrapped(SdWarn, why);
            ImGui.Separator();
        }

        else if (_slicePiece != null && Arr(sl, "decks").FirstOrDefault(d => Str(d, "id") == _slicePiece) is { ValueKind: JsonValueKind.Object } dk)
        {
            var fits = Str(dk, "fits");
            H2("Deck strip", $"deck {I(dk, "deck") + 1}");
            ImGui.Text($"{Fmt(D(dk, "len"))} x {Fmt(D(dk, "w"))} m, {Fmt(D(dk, "z0"))} to {Fmt(D(dk, "z1"))} m along");
            if (I(dk, "parts") > 1)
                ImGui.Text($"Part {I(dk, "part") + 1} of {I(dk, "parts")} across");
            if (fits.Length == 0)
                ImGuiSafe.TextColoredWrapped(SdBad, "Too big for every machine. Pick a smaller band size or a bigger largest piece.");
            else
                ImGuiSafe.TextColoredWrapped(SdGood, $"Made in: {FitsName(fits)}");
            if (Str(dk, "why") is { Length: > 0 } dwhy)
                ImGuiSafe.TextColoredWrapped(SdWarn, dwhy);
            ImGui.Separator();
        }

        H2("Pieces", $"{pieces.Count}");
        if (pieces.Count == 0)
            Hint("No pieces: the design has no skin to cut.");
        var i = 0;
        foreach (var p in pieces)
        {
            var id = Str(p, "id");
            var fits = Str(p, "fits");
            var col = fits.Length == 0 ? SliceTooBig : SlicePalette[i++ % SlicePalette.Length];
            var sw0 = ImGui.GetCursorScreenPos() + new float2(0, 3 * _scale);
            var sw1 = sw0 + new float2(10 * _scale, 10 * _scale);
            ImDrawListExtensions.AddRectFilled(ImGui.GetWindowDrawList(), in sw0, in sw1, Hex8(col), 2 * _scale, default);
            ImGui.Dummy(new float2(14 * _scale, 10 * _scale));
            ImGui.SameLine();
            if (fits.Length == 0)
                ImGui.PushStyleColor(ImGuiCol.Text, SdBad);
            var label = $"{id} {SideName(p)}  {Fmt(D(p, "len"))} x {Fmt(D(p, "w"))} m  {(fits.Length == 0 ? "too big" : FitsName(fits))}##slp{id}";
            if (ImGui.Selectable(label, _slicePiece == id))
            {
                _slicePiece = _slicePiece == id ? null : id;
                if (_selKind == "cut")
                    Select(null, 0, false);
                Rebuild();
            }
            if (fits.Length == 0)
                ImGui.PopStyleColor();
        }
        var decks = Arr(sl, "decks").ToList();
        if (decks.Count > 0)
        {
            H2("Deck strips", $"{decks.Count}");
            var j = 0;
            foreach (var d in decks)
            {
                var id = Str(d, "id");
                var fits = Str(d, "fits");
                var col = fits.Length == 0 ? SliceTooBig : SliceDeckPalette[j++ % SliceDeckPalette.Length];
                var sw0 = ImGui.GetCursorScreenPos() + new float2(0, 3 * _scale);
                var sw1 = sw0 + new float2(10 * _scale, 10 * _scale);
                ImDrawListExtensions.AddRectFilled(ImGui.GetWindowDrawList(), in sw0, in sw1, Hex8(col), 2 * _scale, default);
                ImGui.Dummy(new float2(14 * _scale, 10 * _scale));
                ImGui.SameLine();
                if (fits.Length == 0)
                    ImGui.PushStyleColor(ImGuiCol.Text, SdBad);
                var label = $"Deck {I(d, "deck") + 1}  {Fmt(D(d, "len"))} x {Fmt(D(d, "w"))} m  {(fits.Length == 0 ? "too big" : FitsName(fits))}##sld{id}";
                if (ImGui.Selectable(label, _slicePiece == id))
                {
                    _slicePiece = _slicePiece == id ? null : id;
                    if (_selKind == "cut")
                        Select(null, 0, false);
                    Rebuild();
                }
                if (fits.Length == 0)
                    ImGui.PopStyleColor();
            }
        }
        if (Arr(sl, "pieces").Any(p => Str(p, "fits").Length == 0) || decks.Any(d => Str(d, "fits").Length == 0))
            Hint("Red: no machine on the list holds it.");
    }

    private static string SideName(JsonElement p) => Str(p, "side") == "s" ? "starboard" : "port";

    // ---------- the yard: the pieces coloured, the cut lines

    /// <summary>Draws the pieces and the cut lines over the hull (Rebuild, in the Slice tab).</summary>
    private void DrawSlices()
    {
        _sliceLines.Clear();
        var sl = Slices;
        if (!Found(sl))
            return;
        var i = 0;
        foreach (var p in Arr(sl, "pieces"))
        {
            var mesh = Get(p, "mesh");
            var id = Str(p, "id");
            var fits = Str(p, "fits");
            var col = fits.Length == 0 ? SliceTooBig : SlicePalette[i++ % SlicePalette.Length];
            if (!Found(mesh) || Get(mesh, "p").GetArrayLength() == 0)
                continue;
            var picked = _slicePiece == id;
            var mat = new Mat(col, Emissive: picked ? 0x2a3a4au : fits.Length == 0 ? 0x3a0a04u : 0, Order: 2);
            if (_sliceDecks && Arr(sl, "decks").Any())
                mat = mat with { Alpha = picked ? 0.7f : 0.3f, Transparent = true, DepthWrite = false };
            Add(GeoOf(mesh), mat, new DesignPick("slicepiece", Hull: I(p, "hull"), Copy: I(p, "copy"), Surface: id), true);
        }

        if (_sliceDecks)
            DrawDeckStrips(sl);

        // Every cut line: the hull's skin (each copy's) crossed by the plane y = at (h) or z = at (v).
        var lines = new List<SliceLine>();
        var cuts = Arr(sl, "cuts").ToList();
        foreach (var l in Arr(sl, "lines"))
        {
            var ln = new SliceLine { Hull = I(l, "hull"), Dir = Str(l, "dir", "h"), At = D(l, "at"), Auto = B(l, "auto", true) };
            if (!ln.Auto)
            {
                // The hand cut it is: by its id when the line carries one, else by where it lies.
                ln.Id = Has(l, "id") ? I(l, "id")
                    : I(cuts.FirstOrDefault(c => I(c, "hull") == ln.Hull && Str(c, "dir") == ln.Dir && Math.Abs(D(c, "at") - ln.At) < 1e-3), "id");
            }
            lines.Add(ln);
        }
        // Lines are once per body: each crosses the skin of every copy (a mirrored pair's both sides).
        foreach (var grp in lines.GroupBy(l => l.Hull))
        {
            var h = ById(Arr(S, "hulls"), grp.Key);
            if (!Found(h))
                continue;
            var hpos = new Vector3((float)D(h, "x"), (float)D(h, "y"), (float)D(h, "z"));
            var list = grp.ToList();
            var copies = _hullCopies.TryGetValue(grp.Key, out var kept) ? kept.Select(k => k.Copy) : [0];
            foreach (var copy in copies)
            {
                if (!_hullGeo.TryGetValue($"{grp.Key}/{copy}/skin", out var hg))
                    continue;
                var off = new Vector3((copy == 1 ? -1 : 1) * (hpos.X - hg.At.X), hpos.Y - hg.At.Y, hpos.Z - hg.At.Z);
                CrossSkin(hg.G, off, list);
            }
        }
        _sliceLines.AddRange(lines);

        var auto = new GB { Lines = true };
        var hand = new GB { Lines = true };
        var pick = new GB { Lines = true };
        foreach (var ln in _sliceLines)
        {
            var b = ln.Auto ? auto : _selKind == "cut" && _selId == ln.Id ? pick : hand;
            for (var k = 0; k + 1 < ln.Seg.Count; k += 2)
                b.Seg(ln.Seg[k], ln.Seg[k + 1]);
        }
        if (auto.P.Count > 0)
            Add(auto, new Mat(SliceAutoLine, Unlit: true, Order: 6));
        if (hand.P.Count > 0)
            Add(hand, new Mat(SliceHandLine, Unlit: true, Order: 7));
        if (pick.P.Count > 0)
            Add(pick, new Mat(SlicePickedLine, Unlit: true, Order: 8));
    }

    /// <summary>
    /// The deck strips: each a flat plate filled from its outline (a fan: the outline is flat and convex, its corners cut), with its
    /// edge drawn, two greys turn about so neighbours part, red when too big.
    /// </summary>
    private void DrawDeckStrips(JsonElement sl)
    {
        var edges = new GB { Lines = true };
        var j = 0;
        foreach (var d in Arr(sl, "decks"))
        {
            var id = Str(d, "id");
            var fits = Str(d, "fits");
            var col = fits.Length == 0 ? SliceTooBig : SliceDeckPalette[j++ % SliceDeckPalette.Length];
            var pts = Arr(d, "outline").Select(V3).ToList();
            if (pts.Count < 3)
                continue;
            var g = new GB();
            for (var k = 1; k + 1 < pts.Count; k++)
                g.Tri(pts[0], pts[k], pts[k + 1]);
            var picked = _slicePiece == id;
            Add(g, new Mat(col, Emissive: picked ? 0x2a3a4au : fits.Length == 0 ? 0x3a0a04u : 0, Order: 3), new DesignPick("slicedeck", Hull: I(d, "hull"), Copy: I(d, "copy"), Surface: id), true);
            var up = new Vector3(0, 0.01f, 0);
            for (var k = 0; k < pts.Count; k++)
                edges.Seg(pts[k] + up, pts[(k + 1) % pts.Count] + up);
        }
        if (edges.P.Count > 0)
            Add(edges, new Mat(0x2a3238, Unlit: true, Order: 6));
    }

    /// <summary>
    /// Each line's segments: every skin triangle that the line's plane crosses gives one segment, pushed 4 cm out along the
    /// triangle's face (away from the body's middle) so it sits over the piece meshes, which lie 2 cm out.
    /// </summary>
    private void CrossSkin(DesignGeo g, Vector3 off, List<SliceLine> lines)
    {
        var p = g.P;
        var mid = g.Centre + off;
        Span<Vector3> v = stackalloc Vector3[3];
        Span<float> d = stackalloc float[3];
        for (var t = 0; t + 8 < p.Length; t += 9)
        {
            for (var k = 0; k < 3; k++)
                v[k] = new Vector3(p[t + k * 3], p[t + k * 3 + 1], p[t + k * 3 + 2]) + off;
            float y0 = MathF.Min(v[0].Y, MathF.Min(v[1].Y, v[2].Y)), y1 = MathF.Max(v[0].Y, MathF.Max(v[1].Y, v[2].Y));
            float z0 = MathF.Min(v[0].Z, MathF.Min(v[1].Z, v[2].Z)), z1 = MathF.Max(v[0].Z, MathF.Max(v[1].Z, v[2].Z));
            Vector3 n = default;
            var haveN = false;
            foreach (var ln in lines)
            {
                var h = ln.Dir == "h";
                var at = (float)ln.At;
                if (h ? at < y0 || at > y1 || y0 == y1 : at < z0 || at > z1 || z0 == z1)
                    continue;
                for (var k = 0; k < 3; k++)
                    d[k] = (h ? v[k].Y : v[k].Z) - at;
                Vector3? a = null, b = null;
                for (var k = 0; k < 3; k++)
                {
                    var k1 = (k + 1) % 3;
                    if ((d[k] < 0) == (d[k1] < 0))
                        continue;
                    var q = v[k] + (v[k1] - v[k]) * (d[k] / (d[k] - d[k1]));
                    if (a == null)
                        a = q;
                    else
                        b = q;
                }
                if (a is not { } qa || b is not { } qb)
                    continue;
                if (!haveN)
                {
                    n = Vector3.Cross(v[1] - v[0], v[2] - v[0]);
                    n = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitY;
                    var c = (v[0] + v[1] + v[2]) / 3;
                    var axis = new Vector3(mid.X, mid.Y, c.Z); // (a hull is lofted along z in both layouts)
                    if (Vector3.Dot(n, c - axis) < 0)
                        n = -n;
                    haveN = true;
                }
                ln.Seg.Add(qa + n * 0.04f);
                ln.Seg.Add(qb + n * 0.04f);
            }
        }
    }

    // ---------- the mouse in the yard

    /// <summary>The nearest hand cut's line within a few pixels of the mouse, and a point on it.</summary>
    private (SliceLine Line, Vector3 At)? HandLineAt(float2 m)
    {
        (SliceLine, Vector3)? best = null;
        var bd = 8 * _scale;
        foreach (var ln in _sliceLines)
        {
            if (ln.Auto || ln.Id == 0)
                continue;
            for (var k = 0; k + 1 < ln.Seg.Count; k += 2)
            {
                if (ToScreen(ln.Seg[k]) is not { } a || ToScreen(ln.Seg[k + 1]) is not { } b)
                    continue;
                var dd = SegDist(m, a, b);
                if (dd < bd)
                {
                    bd = dd;
                    best = (ln, (ln.Seg[k] + ln.Seg[k + 1]) / 2);
                }
            }
        }
        return best;
    }

    /// <summary>A click in the Slice tab: adds a cut, grabs a hand cut to drag, or picks a piece.</summary>
    private void SlicePointerDown(float2 m, bool shift)
    {
        if (_sliceAdding)
        {
            if (HullHit(m) is not { } hh)
            {
                Toast("Click on a hull to put the cut there.");
                return;
            }
            var dir = NextCutDir;
            var a = Cmd(C("addCut", ("hull", hh.O.Pick!.Hull), ("dir", dir), ("at", dir == "h" ? hh.Point.Y : hh.Point.Z)));
            if (!shift)
                _sliceAdding = false;
            if (I(a, "id") is var id && id != 0)
            {
                _slicePiece = null;
                Select("cut", id);
            }
            _sdTip = _sliceAdding ? _sdTip : SdTips["slice"];
            return;
        }
        if (HandLineAt(m) is { } hl)
        {
            _slicePiece = null;
            Select("cut", hl.Line.Id);
            _drag = new SdDrag { What = "cut", Id = hl.Line.Id, I = hl.Line.Dir == "h" ? 0 : 1, At = hl.At, X0 = m.X, Y0 = m.Y };
            _dragFirst = true;
            return;
        }
        var hit = CastAt(m).Cast<Hit?>().FirstOrDefault(x => x!.Value.O.Pick?.Type is "slicepiece" or "slicedeck");
        var pid = hit?.O.Pick?.Surface;
        if (_selKind == "cut")
            Select(null, 0, false);
        if (pid != _slicePiece)
        {
            _slicePiece = pid;
            Rebuild();
        }
        else
            Rebuild();
    }

    /// <summary>A hand cut dragged: its plane follows the mouse up and down (a height) or along the ship (across).</summary>
    private void SliceDragMove(SdDrag d, float2 m)
    {
        var (o, dir) = RayAt(m);
        var axis = d.I == 0 ? Vector3.UnitY : Vector3.UnitZ;
        if (AxisParam(d.At, axis, o, dir) is not { } t)
            return;
        var at = d.I == 0 ? d.At.Y + t : d.At.Z + t;
        DragCmd(new JsonObject { ["op"] = "moveCut", ["id"] = d.Id, ["at"] = Math.Round(at * 100) / 100 });
        _sdTip = $"{(d.I == 0 ? "Height" : "Along the ship")} {Fmt(at)} m";
    }

    private void SliceHover(float2 m)
    {
        if (_sliceAdding)
        {
            _sdCursor = HullHit(m) != null ? ImGuiMouseCursor.Hand : ImGuiMouseCursor.NotAllowed;
            return;
        }
        if (HandLineAt(m) is { } hl)
        {
            _sdCursor = hl.Line.Dir == "h" ? ImGuiMouseCursor.ResizeNS : ImGuiMouseCursor.ResizeEW;
            _sdTip = "Drag the cut to move it; Delete takes a picked cut off.";
            return;
        }
        var hit = CastAt(m).Cast<Hit?>().FirstOrDefault(x => x!.Value.O.Pick?.Type is "slicepiece" or "slicedeck");
        if (hit?.O.Pick?.Surface is { } did && hit?.O.Pick?.Type == "slicedeck"
            && Arr(Slices, "decks").FirstOrDefault(p => Str(p, "id") == did) is { ValueKind: JsonValueKind.Object } dk)
        {
            _sdCursor = ImGuiMouseCursor.Hand;
            _sdTip = $"Deck {I(dk, "deck") + 1} strip: {Fmt(D(dk, "len"))} x {Fmt(D(dk, "w"))} m, {(Str(dk, "fits").Length == 0 ? "too big for every machine" : FitsName(Str(dk, "fits")))}";
        }
        else if (hit?.O.Pick?.Surface is { } pid && Arr(Slices, "pieces").FirstOrDefault(p => Str(p, "id") == pid) is { ValueKind: JsonValueKind.Object } pk)
        {
            _sdCursor = ImGuiMouseCursor.Hand;
            _sdTip = $"{pid} {SideName(pk)}: {Fmt(D(pk, "len"))} x {Fmt(D(pk, "w"))} m, {(Str(pk, "fits").Length == 0 ? "too big for every machine" : FitsName(Str(pk, "fits")))}";
        }
        else
            _sdTip = SdTips["slice"];
    }
}
