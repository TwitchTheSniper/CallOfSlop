using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Planner Console's Map tab (Sean, 2026-12-01): the network's machines from above (<see cref="PlannerMap"/>), each a box its footprint's
/// size in its state's colour (green working, amber waiting, red stuck, grey idle), a ring round any that has waited or been stuck over a
/// minute, the conveyors and chutes between them as arrows and each line's machines in a faint box with its name. A floor picker shows when
/// the works has more than one. Hovering a machine says what it does and for how long; clicking it opens the Lines tab's drill-in (its own
/// for a station or oven, its line's for a line machine) here, and Back returns to the map. The wheel zooms, a drag pans, Fit fits the floor.
/// The layout is made once a rebuild and the states copied four times a second; a frame only draws the boxes it has.
/// </summary>
public sealed partial class Ui
{
    private readonly PlannerMap _plMap = new();
    private int _plMapFloor, _plMapVersion = -1;
    private float _plMapZoom = 1;
    private System.Numerics.Vector2 _plMapPan; // metres, from the floor's middle
    private bool _plMapLinks = true, _plMapHeld, _plMapDragged;
    private float2 _plMapDown;
    private bool _plDetailFromMap; // the drill-in was opened from the map (Back returns there)
    private bool _plMapGoMark; // the Stock tab marked a store: the map turns to its floor once

    private static readonly string[] PlMapFloorIds = Enumerable.Range(0, PlannerMap.MaxFloors).Select(k => $"##plmf{k}").ToArray();

    private void PlannerMapReset()
    {
        _plMap.Reset();
        (_plMapFloor, _plMapVersion, _plMapZoom, _plMapPan, _plDetailFromMap, _plMapHeld, _plMapDragged) = (0, -1, 1, default, false, false, false);
    }

    private void PlannerMapTab(ConstructWorld world, Construct c, PlannerConsoleRows.View v, double now)
    {
        if (_plDetailOpen && _plDetailFromMap)
        {
            if (PlannerDetail(world, c, v, now))
                return;
            PlannerDetailReset();
        }
        if (v.MemberN == 0)
        {
            PlannerEmpty(v);
            return;
        }
        _plMap.Update(world, c, PlannerPart, v, now);
        var map = _plMap;
        if (map.Version != _plMapVersion)
        {
            _plMapVersion = map.Version;
            if (_plMapFloor >= map.FloorN)
                _plMapFloor = 0;
        }
        // A store the Stock tab marked (ConstructRender.MarkStock): its floor, the first time the map is drawn after.
        var markOn = ConstructRender.StockMarkAt(c, now, out var markLo, out var markHi);
        var markFloor = 0;
        if (markOn)
            while (markFloor + 1 < map.FloorN && markLo.Y >= map.Floors[markFloor + 1] - 0.01f)
                markFloor++;
        if (markOn && _plMapGoMark)
            (_plMapFloor, _plMapZoom, _plMapPan) = (markFloor, 1, default);
        _plMapGoMark = false;
        // The bar: floors, counts, Fit and Links.
        if (map.FloorN > 1)
        {
            for (var f = 0; f < map.FloorN; f++)
            {
                ImGui.PushID(PlMapFloorIds[f]);
                if (ImGui.RadioButton(map.FloorNames[f], _plMapFloor == f) && _plMapFloor != f)
                    (_plMapFloor, _plMapZoom, _plMapPan) = (f, 1, default);
                ImGui.PopID();
                ImGui.SameLine();
            }
            ImGui.TextColored(ThDim, "|"u8);
            ImGui.SameLine();
        }
        ImGuiSafe.TextColored(ThGood, PlMapNum(map.Running));
        ImGui.SameLine(0, 4 * _scale);
        ImGui.TextColored(ThDim, "working"u8);
        ImGui.SameLine();
        ImGuiSafe.TextColored(ThWarn, PlMapNum(map.Waiting));
        ImGui.SameLine(0, 4 * _scale);
        ImGui.TextColored(ThDim, "waiting"u8);
        ImGui.SameLine();
        ImGuiSafe.TextColored(ThBad, PlMapNum(map.Stuck));
        ImGui.SameLine(0, 4 * _scale);
        ImGui.TextColored(ThDim, "stuck"u8);
        ImGui.SameLine();
        ImGuiSafe.TextColored(map.Stalled > 0 ? ThBad : ThDim, PlMapNum(map.Stalled));
        ImGui.SameLine(0, 4 * _scale);
        ImGui.TextColored(ThDim, "stalled"u8);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Waiting or stuck for over a minute: ringed on the map"u8);
        ImGui.SameLine();
        if (ImGui.SmallButton("Fit"u8))
            (_plMapZoom, _plMapPan) = (1, default);
        ImGui.SameLine();
        ImGui.Checkbox("Links"u8, ref _plMapLinks);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The conveyors and chutes that always carry one machine's pieces to another (a Router's choices are left out)"u8);

        var size = ImGui.GetContentRegionAvail();
        if (size.X < 40 || size.Y < 40)
            return;
        if (!ImGui.BeginChild("##plmap"u8, size, ImGuiChildFlags.Borders, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImGui.EndChild();
            return;
        }
        var o = ImGui.GetCursorScreenPos();
        var area = ImGui.GetContentRegionAvail();
        ImGui.InvisibleButton("##plmapin"u8, area);
        var hot = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(o, o + area, Col8(ThWell));

        // The floor's bounds, the view's scale and middle.
        var lo = new System.Numerics.Vector2(float.MaxValue);
        var hi = new System.Numerics.Vector2(float.MinValue);
        var shown = 0;
        for (var k = 0; k < map.NodeN; k++)
            if (map.Nodes[k].FloorIx == _plMapFloor)
            {
                lo = System.Numerics.Vector2.Min(lo, map.Nodes[k].Min);
                hi = System.Numerics.Vector2.Max(hi, map.Nodes[k].Max);
                shown++;
            }
        if (shown == 0)
        {
            ImGui.EndChild();
            return;
        }
        var span = System.Numerics.Vector2.Max(hi - lo, new System.Numerics.Vector2(4));
        var pad = 24 * _scale;
        var fit = MathF.Min((area.X - 2 * pad) / span.X, (area.Y - 2 * pad) / span.Y);
        var s = MathF.Max(0.05f, fit * _plMapZoom);
        var mid = (lo + hi) * 0.5f + _plMapPan;
        var centre = new float2(o.X + area.X * 0.5f, o.Y + area.Y * 0.5f);

        // Input: the wheel zooms round the cursor, a drag pans, a click opens.
        var io = ImGui.GetIO();
        var mouse = io.MousePos;
        if (hot && io.MouseWheel != 0)
        {
            var before = new System.Numerics.Vector2((mouse.X - centre.X) / s, (mouse.Y - centre.Y) / s) + mid;
            _plMapZoom = Math.Clamp(_plMapZoom * MathF.Pow(1.25f, io.MouseWheel), 0.5f, 40f);
            var s2 = MathF.Max(0.05f, fit * _plMapZoom);
            var after = new System.Numerics.Vector2((mouse.X - centre.X) / s2, (mouse.Y - centre.Y) / s2) + mid;
            _plMapPan += before - after;
            mid += before - after;
            s = s2;
        }
        if (hot && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            (_plMapHeld, _plMapDragged, _plMapDown) = (true, false, mouse);
        if (_plMapHeld)
        {
            if (!_plMapDragged && (mouse - _plMapDown).Length() > 5 * _scale)
                _plMapDragged = true;
            if (_plMapDragged)
            {
                _plMapPan -= new System.Numerics.Vector2(io.MouseDelta.X / s, io.MouseDelta.Y / s);
                mid -= new System.Numerics.Vector2(io.MouseDelta.X / s, io.MouseDelta.Y / s);
            }
        }

        dl.PushClipRect(o, o + area, true);
        // Line boxes, under everything.
        for (var r = 0; r < map.LineN; r++)
        {
            if (map.LineFloor[r] != _plMapFloor)
                continue;
            var a = PlMapAt(map.LineMin[r], mid, s, centre) - new float2(6 * _scale, 6 * _scale);
            var b = PlMapAt(map.LineMax[r], mid, s, centre) + new float2(6 * _scale, 6 * _scale);
            dl.AddRectFilled(a, b, Col8(ThSurface with { W = 0.45f }), 4 * _scale);
            dl.AddRect(a, b, Col8(ThLine), 4 * _scale, ImDrawFlags.None, 1);
            if (b.X - a.X > ImGui.CalcTextSize(map.LineName[r]).X + 8 * _scale)
                dl.AddText(new float2(a.X + 4 * _scale, a.Y - ImGui.GetTextLineHeight() - 1), Col8(ThDim), map.LineName[r]);
        }
        // Which machine is under the mouse (the smallest box, so a machine inside a station's bay can be picked).
        var hover = -1;
        var hoverArea = float.MaxValue;
        if (hot)
            for (var k = 0; k < map.NodeN; k++)
            {
                ref readonly var n = ref map.Nodes[k];
                if (n.FloorIx != _plMapFloor)
                    continue;
                PlMapBox(n, mid, s, centre, out var a, out var b);
                if (mouse.X < a.X || mouse.Y < a.Y || mouse.X > b.X || mouse.Y > b.Y)
                    continue;
                var ar = (b.X - a.X) * (b.Y - a.Y);
                if (ar < hoverArea)
                    (hover, hoverArea) = (k, ar);
            }
        // Machines, biggest first (a station's bay under what stands in it).
        var pulse = 0.5f + 0.5f * MathF.Sin((float)(now * 5 % (2 * Math.PI)));
        Span<int> order = stackalloc int[map.NodeN];
        Span<float> areas = stackalloc float[map.NodeN];
        var on = 0;
        for (var k = 0; k < map.NodeN; k++)
            if (map.Nodes[k].FloorIx == _plMapFloor)
            {
                var d = map.Nodes[k].Max - map.Nodes[k].Min;
                (order[on], areas[on++]) = (k, -d.X * d.Y);
            }
        areas[..on].Sort(order[..on]);
        var th = ImGui.GetTextLineHeight();
        for (var i = 0; i < on; i++)
        {
            var k = order[i];
            ref readonly var n = ref map.Nodes[k];
            PlMapBox(n, mid, s, centre, out var a, out var b);
            var col = PlColour(n.State);
            var station = n.Kind == PlannerRowKind.Station;
            dl.AddRectFilled(a, b, Col8(col with { W = station ? 0.12f : 0.3f }), 3 * _scale);
            dl.AddRect(a, b, Col8(k == hover ? ThCyan : col), 3 * _scale, ImDrawFlags.None, (k == hover ? 2.5f : 1.5f) * _scale);
            if (PlannerMap.IsStalled(n, now))
            {
                var g = 4 * _scale;
                dl.AddRect(a - new float2(g, g), b + new float2(g, g), Col8(ThBad with { W = 0.35f + 0.65f * pulse }), 5 * _scale, ImDrawFlags.None, 2 * _scale);
            }
            var w = ImGui.CalcTextSize(n.Name).X;
            if (b.X - a.X > w + 6 * _scale && b.Y - a.Y > th + 2)
            {
                var ty = station ? a.Y + 3 * _scale : (a.Y + b.Y - th) * 0.5f;
                dl.AddText(new float2((a.X + b.X - w) * 0.5f, ty), Col8(n.State == PlannerRowState.Idle ? ThDim : ThText), n.Name);
            }
        }
        // Links, over the machines so a run across a bay still shows.
        if (_plMapLinks)
            for (var e = 0; e < map.EdgeN; e++)
            {
                ref readonly var ed = ref map.Edges[e];
                ref readonly var na = ref map.Nodes[ed.From];
                ref readonly var nb = ref map.Nodes[ed.To];
                if (na.FloorIx != _plMapFloor || nb.FloorIx != _plMapFloor)
                    continue;
                var lit = ed.From == hover || ed.To == hover;
                var pa = PlMapAt((na.Min + na.Max) * 0.5f, mid, s, centre);
                var pb = PlMapAt((nb.Min + nb.Max) * 0.5f, mid, s, centre);
                var col = Col8(lit ? ThCyan : ThDim with { W = 0.55f });
                var thick = (lit ? 2f : 1.2f) * _scale;
                dl.AddLine(pa, pb, col, thick);
                var dir = new float2(pb.X - pa.X, pb.Y - pa.Y);
                var len = MathF.Sqrt(dir.X * dir.X + dir.Y * dir.Y);
                if (len < 12 * _scale)
                    continue;
                dir = new float2(dir.X / len, dir.Y / len);
                var tip = new float2(pa.X + dir.X * len * 0.6f, pa.Y + dir.Y * len * 0.6f);
                var sz = (lit ? 7f : 5.5f) * _scale;
                var side = new float2(-dir.Y * sz * 0.6f, dir.X * sz * 0.6f);
                var back = new float2(tip.X - dir.X * sz, tip.Y - dir.Y * sz);
                dl.AddTriangleFilled(tip, back + side, back - side, col);
            }
        if (markOn && markFloor == _plMapFloor)
        {
            var g = (4 + 3 * pulse) * _scale;
            var ma = PlMapAt(new System.Numerics.Vector2(markLo.X, markLo.Z), mid, s, centre) - new float2(g, g);
            var mb = PlMapAt(new System.Numerics.Vector2(markHi.X, markHi.Z), mid, s, centre) + new float2(g, g);
            dl.AddRectFilled(ma, mb, Col8(ThCyan with { W = 0.25f }), 3 * _scale);
            dl.AddRect(ma, mb, Col8(ThCyan), 3 * _scale, ImDrawFlags.None, 2.5f * _scale);
            dl.AddText(new float2(ma.X, mb.Y + 2), Col8(ThCyan), "Store");
        }
        dl.PopClipRect();

        var open = -1;
        if (hover >= 0 && !_plMapDragged)
        {
            ref readonly var n = ref map.Nodes[hover];
            var row = PlannerMap.OpensRow(n);
            PlMapTooltip(map, n, v, now, row >= 0);
            if (_plMapHeld && !ImGui.IsMouseDown(ImGuiMouseButton.Left) && row >= 0)
                open = row;
        }
        if (_plMapHeld && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
            _plMapHeld = false;
        ImGui.EndChild();
        if (open >= 0 && open < v.LineN)
        {
            _plDetailOpen = false;
            _plBackN = 0;
            PlannerOpenDetail(c, v, v.Lines[open].Part);
            _plDetailFromMap = _plDetailOpen;
        }
    }

    private static readonly string[] PlMapNums = Enumerable.Range(0, PlannerMap.MaxNodes + 1).Select(k => k.ToString()).ToArray();

    private static string PlMapNum(int n) => PlMapNums[Math.Clamp(n, 0, PlMapNums.Length - 1)];

    private static float2 PlMapAt(System.Numerics.Vector2 p, System.Numerics.Vector2 mid, float s, float2 centre) =>
        new(centre.X + (p.X - mid.X) * s, centre.Y + (p.Y - mid.Y) * s);

    /// <summary>A machine's box on the screen, at least a few pixels a side so a small machine can still be seen and picked.</summary>
    private void PlMapBox(in PlannerMapNode n, System.Numerics.Vector2 mid, float s, float2 centre, out float2 a, out float2 b)
    {
        a = PlMapAt(n.Min, mid, s, centre);
        b = PlMapAt(n.Max, mid, s, centre);
        var least = 8 * _scale;
        if (b.X - a.X < least)
            (a.X, b.X) = ((a.X + b.X - least) * 0.5f, (a.X + b.X + least) * 0.5f);
        if (b.Y - a.Y < least)
            (a.Y, b.Y) = ((a.Y + b.Y - least) * 0.5f, (a.Y + b.Y + least) * 0.5f);
    }

    /// <summary>The hovered machine: its name and kind, its state and for how long, its line, and what a click opens (made only while hovered).</summary>
    private void PlMapTooltip(PlannerMap map, in PlannerMapNode n, PlannerConsoleRows.View v, double now, bool opens)
    {
        ImGui.BeginTooltip();
        ImGuiSafe.TextColored(ThText, n.Name);
        ImGui.SameLine();
        ImGuiSafe.TextColored(ThDim, n.Name == n.KindName ? "" : n.KindName);
        var held = now - n.Since;
        var how = held < 1 ? "" : held < 60 ? $" for {held:0} s" : held < 3600 ? $" for {(int)(held / 60)} min {(int)(held % 60)} s" : $" for {held / 3600:0.0} h";
        ImGuiSafe.TextColored(PlColour(n.State), PlMapWord(n, now) + how);
        if (n.Word.Length > 0)
            ImGuiSafe.TextColoredWrapped(ThDim, n.Word);
        if (n.Line >= 0 && n.Line < v.LineN)
            ImGuiSafe.TextColored(ThDim, "On " + v.Lines[n.Line].Name);
        ImGuiSafe.TextColored(ThDim, opens ? (n.Row >= 0 ? "Click: what it is making and waiting on" : "Click: its line's machines and what they make") : "Not on a line: link it from a Line Console to see its orders here");
        ImGui.EndTooltip();
    }

    /// <summary>The map's word for a machine's state (working, waiting, stuck, idle; stalled once it has waited or been stuck over a minute).</summary>
    private static string PlMapWord(in PlannerMapNode n, double now) =>
        PlannerMap.IsStalled(n, now) ? (n.State == PlannerRowState.Stuck ? "Stalled (stuck)" : "Stalled (waiting)")
        : n.State switch { PlannerRowState.Running => "Working", PlannerRowState.Waiting => "Waiting", PlannerRowState.Stuck => "Stuck", _ => "Idle" };
}
