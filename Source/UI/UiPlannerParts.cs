using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Planner Console's part pictures (Sean, 2026-12-01): each row of the Lines tab shows the part it is trying to make (a station's
/// build, an oven's head order, a line's running machine's head order), and clicking a row opens its drill-in (<see cref="PlannerPartView"/>):
/// the part large, the pieces it is waiting on, and every piece with its picture, who makes it and how it stands. A station, oven or line in
/// the "Made by" column opens in turn; Back goes up again. The pictures are the inventory's tiles (SandboxTiles: drawn once into the atlas or
/// the made-part pool, then only sampled), so the panel adds no 3D drawing a frame; what each row shows is worked out four times a second.
/// </summary>
public sealed partial class Ui
{
    private readonly PlannerPic[] _plPics = new PlannerPic[64];
    private PlannerConsoleRows.View? _plPicView;
    private double _plPicAt = double.NegativeInfinity;
    private readonly PlannerPartView _plDetail = new();
    private bool _plDetailOpen;
    private readonly int[] _plBack = new int[8]; // the rows the drill-in came through (Back)
    private int _plBackN, _plBackStamp;

    private const float PlRowPic = 40, PlBigPic = 112, PlPiecePic = 36;

    /// <summary>Closes the drill-in (the panel opened again, or closed).</summary>
    private void PlannerDetailReset()
    {
        _plDetailOpen = false;
        _plDetailFromMap = false;
        _plBackN = 0;
        _plPicView = null;
        PlannerSectionReset();
    }

    /// <summary>What each row of the Lines tab makes, worked out again at most four times a second.</summary>
    private void PlannerRowPics(ConstructWorld world, Construct c, PlannerConsoleRows.View v, double now)
    {
        if (ReferenceEquals(_plPicView, v) && now - _plPicAt < 0.25 && now >= _plPicAt)
            return;
        if (!ReferenceEquals(_plPicView, v))
            for (var k = 0; k < _plPics.Length; k++)
                _plPics[k].Clear();
        (_plPicView, _plPicAt) = (v, now);
        Span<int> line = stackalloc int[ProductionLines.MaxListed];
        for (var k = 0; k < v.LineN && k < _plPics.Length; k++)
        {
            ref readonly var r = ref v.Lines[k];
            ref var p = ref _plPics[k];
            if (r.Part >= c.PartCount)
            {
                p.Clear();
                continue;
            }
            switch (r.Kind)
            {
                case PlannerRowKind.Station:
                    if (c.Parts[r.Part].Station is { State: not StationState.Idle } j && j.Name.Length > 0)
                        p.OfName(j.Name);
                    else
                        p.Clear();
                    break;
                case PlannerRowKind.Oven:
                    if (WorkOrders.HeadOf(c.Parts[r.Part], out var head))
                        p.OfOrder(head);
                    else
                        p.Clear();
                    break;
                default:
                {
                    var n = ProductionLines.Machines(c, r.Part, line);
                    var got = false;
                    for (var pass = 0; pass < 2 && !got; pass++)
                        for (var i = 0; i < n && !got; i++)
                        {
                            if (!WorkOrders.HeadOf(c.Parts[line[i]], out var h))
                                continue;
                            if (pass == 0 && (world.StoreOf(c, line[i]) is not { } st || ProductionLines.Of(world, c, line[i], st, ConstructRender.Now) != LineState.Running))
                                continue;
                            p.OfOrder(h);
                            got = true;
                        }
                    if (!got)
                        p.Clear();
                    break;
                }
            }
        }
    }

    /// <summary>A part's or a blueprint's picture in a square at the cursor (a swatch of its colour until the tile is drawn; a dash for none).</summary>
    private void PlPicture(in PlannerPic p, float side)
    {
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new float2(side, side));
        var dl = ImGui.GetWindowDrawList();
        var b = new float2(at.X + side, at.Y + side);
        dl.AddRectFilled(at, b, Col8(ThSurface), 4 * _scale);
        if (!p.Any)
            return;
        var pad = side * 0.05f;
        bool got;
        uint tex;
        System.Numerics.Vector2 uv0, uv1;
        if (p.Slot >= 0)
        {
            got = SandboxTiles.TryGet(p.Slot, out tex, out uv0, out uv1);
            if (!got)
                SandboxTiles.Prefer(p.Slot);
        }
        else
        {
            got = SandboxTiles.TryGetPart(p.Def, out tex, out uv0, out uv1);
            if (!got && !Extrusion.IsRuntimeId(p.Def))
                SandboxTiles.Prefer(SandboxTiles.SlotOf(SandboxTiles.Kind.Part, p.Def));
        }
        if (got)
        {
            dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, new float2(at.X + pad, at.Y + pad), new float2(b.X - pad, b.Y - pad), new float2(uv0.X, uv0.Y), new float2(uv1.X, uv1.Y), new ImColor8(255, 255, 255, 255));
            return;
        }
        if (p.Def != ConstructParts.None && ConstructParts.Get(p.Def) is { Boxes.Length: > 0 } d)
        {
            var col = d.Boxes[0].Color;
            dl.AddRectFilled(new float2(at.X + side * 0.3f, at.Y + side * 0.3f), new float2(b.X - side * 0.3f, b.Y - side * 0.3f), new ImColor8((byte)(Math.Clamp(col.X, 0, 1) * 255), (byte)(Math.Clamp(col.Y, 0, 1) * 255), (byte)(Math.Clamp(col.Z, 0, 1) * 255), 255), 3 * _scale);
        }
    }

    /// <summary>Opens a row's drill-in; from another drill-in, its row goes on the Back list.</summary>
    private void PlannerOpenDetail(Construct c, PlannerConsoleRows.View v, int part)
    {
        var kind = PlannerPartView.KindOf(c, v, part);
        if (kind == PlannerRowKind.Machine)
            return;
        if (_plDetailOpen && _plDetail.Part != part)
        {
            if (_plBackN == _plBack.Length)
                Array.Copy(_plBack, 1, _plBack, 0, --_plBackN);
            _plBack[_plBackN++] = _plDetail.Part;
        }
        _plDetail.Open(c, part, kind);
        _plDetailOpen = true;
        _plBackStamp = c.RebuildStamp;
    }

    private static float4 PieceColour(PieceState s) => s switch
    {
        PieceState.Named => ThBad,
        PieceState.Waiting or PieceState.Queued => ThWarn,
        PieceState.Making or PieceState.Coming or PieceState.Ready => ThGood,
        PieceState.Fitted => ThText,
        _ => ThDim,
    };

    /// <summary>A line row that is the pit's: its Role is Extraction, or it has rigs on its Run wires.</summary>
    private static bool PlannerIsPit(PlannerConsoleRows.View v, int part)
    {
        for (var k = 0; k < v.LineN; k++)
            if (v.Lines[k].Part == part && v.Lines[k].Kind == PlannerRowKind.Line)
                return v.Lines[k].Role == LineRole.Extraction || v.Lines[k].Rigs > 0;
        return false;
    }

    /// <summary>The drill-in, in place of the Lines tab's table. False: it closed (Back from the top, or its row is gone).</summary>
    private bool PlannerDetail(ConstructWorld world, Construct c, PlannerConsoleRows.View v, double now)
    {
        var dv = _plDetail;
        if (c.RebuildStamp != _plBackStamp)
            (_plBackN, _plBackStamp) = (0, c.RebuildStamp); // (the Back list holds part indices: a rebuild may renumber them)
        if (!dv.Refresh(world, c, v, now))
            return false;
        SandboxTiles.WantFew();
        if (ImGui.Button(_plBackN > 0 ? "< Back"u8 : _plDetailFromMap ? "< Map"u8 : "< All lines"u8))
        {
            if (_plBackN > 0)
            {
                var back = _plBack[--_plBackN];
                dv.Open(c, back, PlannerPartView.KindOf(c, v, back));
                dv.Refresh(world, c, v, now);
            }
            else
                return false;
        }
        ImGui.SameLine();
        if (dv.Kind == PlannerRowKind.Line && PlannerIsPit(v, dv.Part))
        {
            if (ImGui.Button(_plSection ? "Machines"u8 : "Section view"u8))
                _plSection = !_plSection;
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("The ground between two core holes, as a slice: bore them with a Core Crown on a drill rig");
            ImGui.SameLine();
        }
        else
            _plSection = false;
        ImGuiSafe.TextColored(ThDim, dv.Title);
        if (_plSection)
        {
            ImGui.Separator();
            PlannerSection(world, c);
            return true;
        }
        // The part, large, with how far it has come.
        PlPicture(dv.Pic, PlBigPic * _scale);
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGui.PushFont(FontHead, 20);
        ImGuiSafe.TextColored(ThText, dv.Pic.Any || dv.Pic.Name.Length > 0 ? dv.Pic.Name : "nothing");
        ImGui.PopFont();
        if (dv.Total > 0)
        {
            ImGuiSafe.TextColored(ThDim, dv.Kind == PlannerRowKind.Station ? $"{dv.Done} of {dv.Total} parts fitted" : $"{dv.Done} of {dv.Total} made");
            ImGui.ProgressBar((float)dv.Done / dv.Total, new float2(320 * _scale, 6 * _scale), ""u8);
        }
        ImGuiSafe.TextColoredWrapped(ThDim, dv.Sub);
        if (dv.Kind != PlannerRowKind.Line)
        {
            if (dv.WaitN > 0)
                ImGuiSafe.TextColoredWrapped(ThWarn, $"Waiting on: {dv.Waits}");
            else if (dv.RowN > 0)
                ImGuiSafe.TextColored(ThGood, "Waiting on nothing");
        }
        ImGui.EndGroup();
        ImGui.Separator();
        if (dv.RowN == 0)
        {
            ImGuiSafe.TextColoredWrapped(ThDim, dv.Kind == PlannerRowKind.Line ? "No machines on this line's Run wires." : "No pieces to show.");
            return true;
        }
        if (!ImGui.BeginTable("##plpieces"u8, 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY))
            return true;
        var line = dv.Kind == PlannerRowKind.Line;
        ImGui.TableSetupColumn(line ? "Making"u8 : "Piece"u8, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn(line ? "Made"u8 : "Fitted"u8, ImGuiTableColumnFlags.WidthFixed, 70 * _scale);
        ImGui.TableSetupColumn(line ? "Machine"u8 : "Made by"u8, ImGuiTableColumnFlags.WidthFixed, 230 * _scale);
        ImGui.TableSetupColumn("State"u8, ImGuiTableColumnFlags.WidthFixed, 200 * _scale);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        var open = -1;
        for (var k = 0; k < dv.RowN; k++)
        {
            ref readonly var r = ref dv.Rows[k];
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            if (!ImGui.IsRectVisible(new float2(1, PlPiecePic * _scale)))
            {
                ImGui.Dummy(new float2(1, PlPiecePic * _scale)); // (a row scrolled out of view: its height only, no text made and no picture asked for)
                continue;
            }
            PlPicture(r.Pic, PlPiecePic * _scale);
            ImGui.SameLine();
            ImGuiSafe.TextColored(r.State == PieceState.Fitted ? ThDim : ThText, r.Pic.Name);
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(ThDim, r.Need > 0 ? $"{r.Fitted}/{r.Need}" : "");
            ImGui.TableNextColumn();
            if (r.Drill)
            {
                ImGui.PushID(k);
                if (ImGui.SmallButton(r.MakerName))
                    open = r.Maker;
                ImGui.PopID();
                if (ImGui.IsItemHovered())
                    ImGuiSafe.SetTooltip("Open what it is making");
            }
            else
                ImGuiSafe.TextColored(r.Maker >= 0 ? ThText : ThDim, r.Maker >= 0 ? r.MakerName : line ? "" : "no maker asked yet");
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(PieceColour(r.State), line ? r.Text : PlannerPartView.Word(r.State));
            if (!line && r.Text.Length > 0)
            {
                if (ImGui.IsItemHovered())
                    ImGuiSafe.SetTooltip(r.Text);
            }
            if (!line && (r.Have > 0 || r.Coming > 0) && r.State != PieceState.Fitted)
                ImGuiSafe.TextColored(ThDim, $"{r.Have} in the hold, {r.Coming} on the way");
        }
        ImGui.EndTable();
        if (open >= 0)
            PlannerOpenDetail(c, v, open);
        return true;
    }
}
