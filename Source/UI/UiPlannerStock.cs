using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Planner Console's Stock tab (storage review brief H, Sean 2026-12-05): every store on the console's body with what it holds,
/// how full it is and its role (<see cref="PlannerStock"/>), a search box over names and every kind held, and a kind filter. Clicking a
/// row marks the store for <see cref="ConstructRender.StockMarkSeconds"/>: a beam and an outline in the world (ConstructRenderStockMark.cs)
/// and a ring on the Map tab. The rows are the stock view's; a frame filters and sorts only when the view, the search or the sort changed.
/// </summary>
public sealed partial class Ui
{
    /// <summary>The window tool's mark (<c>stockmark N</c>): the N-th row shown, as a click; -1: none.</summary>
    public int PlannerStockPick = -1;

    private ImInputString? _plStockFind;
    private string _plStockFindText = "";
    private int _plStockKind; // 0: every kind, else a StockKind
    private bool _plStockHideEmpty;
    private int _plStockSort, _plStockSortSeen = -1, _plStockVersion = -1, _plStockKindSeen = -1;
    private bool _plStockHideSeen;
    private string _plStockFindSeen = "";
    private PlannerStock.View? _plStockView; // (the view the order was made for: another console's has its own versions)
    private int[] _plStockOrder = new int[PlannerStock.MaxRows];
    private int _plStockShown;
    private string _plStockTotals = "";

    private static readonly string[] PlStockKinds = ["All kinds", "Pads", "Racks", "Shelves", "Bins", "Silos and bunkers", "Storage Volumes", "Stockpiles", "Holds"];
    private static readonly string[] PlStockSorts = ["By kind", "Fullest first", "Most held first", "By name"];
    private static readonly string[] PlPercents = Enumerable.Range(0, 101).Select(k => $"{k}%").ToArray();

    private void PlannerStockTab(ConstructWorld world, Construct c, double now)
    {
        var v = PlannerStock.Of(world, c, PlannerPart, now);
        if (v.RowN == 0)
        {
            ImGuiSafe.TextColoredWrapped(ThDim, "No stores on this works yet: pads, racks, shelves, bins, silos, Storage Volumes and stockpiles built on the same body as the console show here.");
            return;
        }
        _plStockFind ??= new ImInputString(41);
        ImGui.SetNextItemWidth(220 * _scale);
        ImGui.InputText("Find##plstf"u8, _plStockFind);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A store's name, its kind or role, or any kind it holds"u8);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(150 * _scale);
        PlStockCombo("##plstk"u8, ref _plStockKind, PlStockKinds);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(140 * _scale);
        PlStockCombo("##plsts"u8, ref _plStockSort, PlStockSorts);
        ImGui.SameLine();
        ImGui.Checkbox("Hide empty"u8, ref _plStockHideEmpty);

        var find = ImGuiSafe.Text(_plStockFind);
        if (!string.Equals(find, _plStockFindText, StringComparison.Ordinal))
            _plStockFindText = find;
        if (!ReferenceEquals(v, _plStockView) || v.Version != _plStockVersion || _plStockKind != _plStockKindSeen || _plStockSort != _plStockSortSeen || _plStockHideEmpty != _plStockHideSeen
            || !ReferenceEquals(_plStockFindSeen, _plStockFindText))
            PlStockFilter(v);

        ImGuiSafe.TextColored(ThDim, _plStockTotals);
        if (!ImGui.BeginTable("##plstock"u8, 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY))
            return;
        ImGui.TableSetupColumn("Store"u8, ImGuiTableColumnFlags.WidthFixed, 180 * _scale);
        ImGui.TableSetupColumn("Kind"u8, ImGuiTableColumnFlags.WidthFixed, 80 * _scale);
        ImGui.TableSetupColumn("Holds"u8, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Fill"u8, ImGuiTableColumnFlags.WidthFixed, 90 * _scale);
        ImGui.TableSetupColumn("Role"u8, ImGuiTableColumnFlags.WidthFixed, 190 * _scale);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        var marked = ConstructRender.StockMarked(c, now);
        var pick = -1;
        for (var i = 0; i < _plStockShown; i++)
        {
            var k = _plStockOrder[i];
            if (k >= v.RowN)
                continue;
            ref readonly var r = ref v.Rows[k];
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.PushID(k);
            if (ImGui.Selectable("##plst"u8, r.Part == marked, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowOverlap))
                pick = k;
            ImGui.PopID();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Click: mark it in the world and on the Map tab for 10 s"u8);
            ImGui.SameLine();
            ImGuiSafe.TextColored(ThText, r.Name);
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(ThDim, PlannerStock.Word(r.Kind));
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(r.Holds.Length > 0 ? ThText : ThDim, r.Holds.Length > 0 ? r.Holds : "empty");
            ImGui.TableNextColumn();
            if (r.Fill >= 0)
            {
                ImGui.PushStyleColor(ImGuiCol.PlotHistogram, r.Fill >= 0.9f ? ThWarn : ThGood);
                ImGui.ProgressBar(r.Fill, new float2(-1, ImGui.GetTextLineHeight()), PlPercents[Math.Clamp((int)MathF.Round(r.Fill * 100), 0, 100)]);
                ImGui.PopStyleColor();
            }
            else
                ImGui.TextColored(ThDim, "-"u8);
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(ThDim, r.Role);
        }
        ImGui.EndTable();
        if (PlannerStockPick >= 0)
        {
            if (PlannerStockPick < _plStockShown)
                pick = _plStockOrder[PlannerStockPick];
            PlannerStockPick = -1;
        }
        if (pick >= 0)
        {
            ref readonly var r = ref v.Rows[pick];
            ConstructRender.MarkStock(c, r.Part, now);
            _plMapGoMark = true; // (the Map tab turns to the mark's floor when next drawn)
        }
    }

    private static void PlStockCombo(ReadOnlySpan<byte> id, ref int at, string[] names)
    {
        at = Math.Clamp(at, 0, names.Length - 1);
        if (!ImGui.BeginCombo(id, names[at]))
            return;
        for (var k = 0; k < names.Length; k++)
            if (ImGui.Selectable(names[k], k == at))
                at = k;
        ImGui.EndCombo();
    }

    /// <summary>The rows the search, the kind and Hide empty leave, in the sort's order (made again only when one of them or the view changed).</summary>
    private void PlStockFilter(PlannerStock.View v)
    {
        _plStockView = v;
        (_plStockVersion, _plStockKindSeen, _plStockSortSeen, _plStockHideSeen, _plStockFindSeen) = (v.Version, _plStockKind, _plStockSort, _plStockHideEmpty, _plStockFindText);
        var find = _plStockFindText.Trim().ToLowerInvariant();
        _plStockShown = 0;
        for (var k = 0; k < v.RowN; k++)
        {
            ref readonly var r = ref v.Rows[k];
            if (_plStockKind > 0 && (int)r.Kind != _plStockKind || _plStockHideEmpty && r.Count == 0 || find.Length > 0 && !r.Search.Contains(find, StringComparison.Ordinal))
                continue;
            _plStockOrder[_plStockShown++] = k;
        }
        var rows = v.Rows;
        Comparison<int> by = _plStockSort switch
        {
            1 => (a, b) => rows[b].Fill.CompareTo(rows[a].Fill) is var x and not 0 ? x : a.CompareTo(b),
            2 => (a, b) => rows[b].Count.CompareTo(rows[a].Count) is var x and not 0 ? x : a.CompareTo(b),
            3 => (a, b) => string.CompareOrdinal(rows[a].Name, rows[b].Name) is var x and not 0 ? x : a.CompareTo(b),
            _ => (a, b) => rows[a].Kind.CompareTo(rows[b].Kind) is var x and not 0 ? x : a.CompareTo(b),
        };
        Array.Sort(_plStockOrder, 0, _plStockShown, Comparer<int>.Create(by));
        _plStockTotals = $"{v.RowN} store{(v.RowN == 1 ? "" : "s")}{(v.Capped > 0 ? $" (and {v.Capped} more not listed)" : "")}: {v.Pieces:N0} pieces and parts, {v.Units:N0} units of bulk; {v.Full} over 90% full."
            + (_plStockShown < v.RowN ? $" {_plStockShown} shown." : "");
    }
}
