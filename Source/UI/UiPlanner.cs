using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Planner Console's panel (the subassembly flow design's sheet 1b, Sean 2026-11-30: "a major point of player interaction"): the use key
/// at the desk opens it (Program.SandboxPlanner.cs). The build's line on top, then the tabs Lines, Map (UiPlannerMap.cs), Stock (UiPlannerStock.cs), Build tree, Gaps, Jobs,
/// Network and Slice, in the game's Slate and Amber theme (UiTheme.cs). The first five read the same rows as the console's big screen
/// (<see cref="PlannerConsoleRows"/>); Slice lists the player's designs, and picking one opens the Ship Designer as this works' slicer
/// (<see cref="OpenShipDesignerSlicing"/>), where Send sends the pieces to the works. The settings (Run ahead, Die grouping) are the
/// console's own, set with the configure tool; they are shown here.
/// </summary>
public sealed partial class Ui
{
    public bool PlannerOpen { get; private set; }
    public ushort PlannerBody { get; private set; }
    public int PlannerPart { get; private set; } = -1;

    /// <summary>The design the Slice tab asked to slice (its JSON): Program takes it, opens the slicer and sets it back to null.</summary>
    public string? PlannerSliceAsk;

    /// <summary>The blueprint the Blueprints tab asked to build: its name, and its file when it is the player's own (null: shipped). Program sends it and sets it back to null.</summary>
    public (string Name, string? OwnFile)? PlannerBuildAsk;

    private List<(string Name, string? File, string Search, string Kind)>? _plBlueprints;
    private ImInputString? _plFilter;

    /// <summary>The window tool's pick of tab (0 Lines ... 5 Slice, 6 Blueprints, 7 Map, 8 Stock; -1: the player's).</summary>
    public int PlannerTab = -1;

    private List<ShipDesignStore.Listed>? _plDesigns;

    private static readonly string[] PlannerTabNames = ["Lines###plt0", "Build tree###plt1", "Gaps###plt2", "Jobs###plt3", "Network###plt4", "Slice###plt5", "Blueprints###plt6", "Map###plt7", "Stock###plt8"];

    // (the order the tabs are drawn in: Map and Stock beside Lines; indices stay as the window tool numbers them)
    private static readonly int[] PlannerTabOrder = [0, 7, 8, 1, 2, 3, 4, 5, 6];

    // (the Gaps tab's label with its count, made again only when the count changes: no string a frame)
    private static int _plGapLabelN = -1;
    private static string _plGapLabel = "Gaps###plt2";

    private float _plNoiseShown = -1, _plNoiseText = -1;
    private double _plNoiseAt;
    private string _plNoiseLabel = "";

    /// <summary>
    /// The base's noise (survival brief C: MachineNoise.cs): the machines running within the noise's carry of the console's
    /// body, as a bar against the level that brings the jungle in waves. The level shown eases as the wilds' does (a few
    /// seconds up, the table's fade down), from what this peer sees run; the wilds add night on the host.
    /// </summary>
    private void PlannerNoise(ConstructWorld world, Construct c, double now)
    {
        var t = NoiseTable.Current;
        if (_plNoiseShown < 0 || now - _plNoiseAt >= 0.25)
        {
            // (four times a second: every body within carry is read, as the wilds read the standing and noisy ones)
            var at = c.ToWorld(c.Com);
            var sum = 0f;
            var c2 = t.Carry * t.Carry;
            foreach (var b in world.Bodies)
                if (b.PartCount > 0 && !b.Wreck && System.Numerics.Vector3.DistanceSquared(b.ToWorld(b.Com), at) < c2)
                    sum += MachineNoise.Now(world, b, now);
            var dt = _plNoiseShown < 0 ? 1f : (float)Math.Clamp(now - _plNoiseAt, 0, 1);
            _plNoiseAt = now;
            _plNoiseShown = _plNoiseShown < 0 ? sum : MachineNoise.Ease(_plNoiseShown, sum, dt, t);
        }
        var shown = MathF.Round(_plNoiseShown, 1);
        if (shown != _plNoiseText)
        {
            _plNoiseText = shown;
            var every = shown >= t.Threshold && shown > 0 ? Math.Clamp(t.WaveEvery / shown, t.MinEvery, t.MaxEvery) : 0;
            _plNoiseLabel = shown < t.Threshold ? $"Noise {shown:0.#}: {MachineNoise.Word(shown)}, nothing hears it" : $"Noise {shown:0.#}: {MachineNoise.Word(shown)}, a wave of about {Math.Min(t.WaveSize * shown, t.MaxWave):0} every {every:0} s (more at night)";
        }
        ImGuiSafe.TextColored(ThDim, "Noise");
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, shown < t.Threshold ? ThDim : shown < 4f ? ThText : new float4(0.9f, 0.45f, 0.2f, 1f));
        ImGui.ProgressBar(Math.Clamp(_plNoiseShown / 20f, 0f, 1f), new float2(-1, 0), _plNoiseLabel);
        ImGui.PopStyleColor();
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip("Running machines make noise; the jungle comes to a loud base in waves. Stop them and it fades over a minute.");
    }

    public void OpenPlanner(ushort body, int part)
    {
        (PlannerBody, PlannerPart, PlannerOpen) = (body, part, true);
        _plNoiseShown = _plNoiseText = -1; // (a new console: its own noise, not the last one's)
        _plDesigns = null;
        _plBlueprints = null;
        PlannerSliceAsk = null;
        PlannerBuildAsk = null;
        PlannerDetailReset();
        PlannerMapReset();
        _plStockView = null;
    }

    public void ClosePlanner()
    {
        PlannerOpen = false;
        _plDesigns = null;
        _plBlueprints = null;
        PlannerDetailReset();
        PlannerMapReset();
    }

    /// <summary>The panel (between NewFrame and Render). True while it stays open.</summary>
    public bool DrawPlanner(ConstructWorld world, Construct c, double now)
    {
        if (!PlannerOpen || PlannerPart < 0 || PlannerPart >= c.PartCount)
            return false;
        var v = PlannerConsoleRows.Of(world, c, PlannerPart, now);
        var set = PlannerSettings.Of(c, PlannerPart);
        var open = true;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + vp.WorkSize.X * 0.5f, vp.WorkPos.Y + vp.WorkSize.Y * 0.5f), ImGuiCond.Appearing, new float2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new float2(MathF.Min(860 * _scale, vp.WorkSize.X * 0.95f), MathF.Min(640 * _scale, vp.WorkSize.Y * 0.9f)), ImGuiCond.Appearing);
        ImGui.SetNextWindowBgAlpha(0.97f);
        if (ImGui.Begin("Planner###planner"u8, ref open, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse))
        {
            ImGui.PushFont(FontHead, 22);
            ImGuiSafe.TextColored(ThText, v.TreeN > 0 ? $"PLANNER  {v.Tree[0].Name}" : "PLANNER");
            ImGui.PopFont();
            if (v.Steps > 0)
            {
                ImGui.SameLine();
                ImGuiSafe.TextColored(ThDim, $"{v.Fitted} of {v.Steps} fitted");
            }
            ImGuiSafe.TextColored(ThDim, $"{v.LineN} on the network, {v.MemberN} parts.  Run ahead: {(set.Lean ? "lean" : $"{set.RunAhead} places")}.  Die grouping: {set.DieGroupSeconds:0} s.  Keep big lines: {(set.KeepBigSeconds <= 0 ? "off" : $"{set.KeepBigSeconds:0} s")}.");
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("The console's own settings: set them with the configure tool on the desk");
            PlannerNoise(world, c, now);
            ImGui.Separator();
            if (ImGui.BeginTabBar("##pltabs"u8))
            {
                foreach (var t in PlannerTabOrder)
                {
                    if (t == 2 && v.GapN != _plGapLabelN)
                    {
                        _plGapLabelN = v.GapN;
                        _plGapLabel = v.GapN > 0 ? $"Gaps ({v.GapN})###plt2" : PlannerTabNames[2];
                    }
                    var label = t == 2 ? _plGapLabel : PlannerTabNames[t];
                    if (!ImGui.BeginTabItem(label, PlannerTab == t ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
                        continue;
                    switch (t)
                    {
                        case 0:
                            if (_plDetailOpen && _plDetailFromMap)
                                PlannerDetailReset(); // (opened on the map: the Lines tab starts at its list)
                            if (_plDetailOpen && !PlannerDetail(world, c, v, now))
                                PlannerDetailReset();
                            if (!_plDetailOpen)
                                PlannerLines(world, c, v, now);
                            break;
                        case 1:
                            PlannerTree(v);
                            break;
                        case 2:
                            PlannerGaps(v);
                            break;
                        case 3:
                            PlannerJobs(v);
                            break;
                        case 4:
                            PlannerNetwork(v);
                            break;
                        case 5:
                            PlannerSlice();
                            break;
                        case 7:
                            PlannerMapTab(world, c, v, now);
                            break;
                        case 8:
                            PlannerStockTab(world, c, now); // (UiPlannerStock.cs)
                            break;
                        default:
                            PlannerBlueprints();
                            break;
                    }
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
            PlannerTab = -1;
        }
        ImGui.End();
        if (!open)
            ClosePlanner();
        return PlannerOpen;
    }

    private static float4 PlColour(PlannerRowState s) => s switch
    {
        PlannerRowState.Running => ThGood,
        PlannerRowState.Waiting => ThWarn,
        PlannerRowState.Stuck => ThBad,
        _ => ThDim,
    };

    private void PlannerEmpty(PlannerConsoleRows.View v)
    {
        ImGuiSafe.TextColoredWrapped(ThDim, "Nothing on this network yet. Link the console's watch output to Line Consoles, Building Stations, Station Consoles and Bake Ovens: each joins the network, and a Line Console brings the machines on its Run wires.");
    }

    private void PlannerLines(ConstructWorld world, Construct c, PlannerConsoleRows.View v, double now)
    {
        if (v.LineN == 0)
        {
            PlannerEmpty(v);
            return;
        }
        PlannerRowPics(world, c, v, now);
        SandboxTiles.WantFew(); // (the rows' pictures, made over a few frames if they aren't yet)
        var planRoom = v.PlanN > 0 ? (v.PlanN * 2 + 2) * ImGui.GetTextLineHeightWithSpacing() : 0; // (room under the table for the pit plans' lines, which may wrap once)
        if (!ImGui.BeginTable("##pllines"u8, 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY, new float2(0, -planRoom)))
            return;
        ImGui.TableSetupColumn("Making"u8, ImGuiTableColumnFlags.WidthFixed, 210 * _scale);
        ImGui.TableSetupColumn("Line"u8, ImGuiTableColumnFlags.WidthFixed, 140 * _scale);
        ImGui.TableSetupColumn("Role"u8, ImGuiTableColumnFlags.WidthFixed, 170 * _scale);
        ImGui.TableSetupColumn("Busy"u8, ImGuiTableColumnFlags.WidthFixed, 110 * _scale);
        ImGui.TableSetupColumn("Doing"u8, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        var open = -1;
        for (var k = 0; k < v.LineN; k++)
        {
            ref readonly var r = ref v.Lines[k];
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            // The part it is making, and the whole row a button into its drill-in.
            var top = ImGui.GetCursorScreenPos();
            ImGui.PushID(k);
            if (ImGui.Selectable("##plrow"u8, false, ImGuiSelectableFlags.SpanAllColumns | ImGuiSelectableFlags.AllowOverlap, new float2(0, PlRowPic * _scale)))
                open = r.Part;
            ImGui.PopID();
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("Open: the part, which station or machine makes each piece, and what it waits on");
            ImGui.SetCursorScreenPos(top);
            ref readonly var pic = ref _plPics[Math.Min(k, _plPics.Length - 1)];
            PlPicture(pic, PlRowPic * _scale);
            ImGui.SameLine();
            ImGuiSafe.TextColored(pic.Any ? ThText : ThDim, pic.Any ? pic.Name : "nothing");
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(ThText, r.Name);
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(r.Kind == PlannerRowKind.Line && r.Role == LineRole.Auto ? ThDim : ThText, PlannerConsoleRows.RoleText(r));
            if (r.Kind == PlannerRowKind.Line && ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip("The Line Console's Role setting (configure tool). Auto: the planner's suggestion from what the line holds");
            ImGui.TableNextColumn();
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, PlColour(r.State));
            ImGui.ProgressBar(r.Busy01, new float2(-1, 0), PlannerConsoleRows.Word(r.State));
            ImGui.PopStyleColor();
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(PlColour(r.State), r.Kind == PlannerRowKind.Line ? $"{r.Running}/{r.Machines} running, {r.Text}" : r.Text);
        }
        ImGui.EndTable();
        if (v.PlanN > 0)
        {
            ImGuiSafe.TextColored(ThText, "Pit plans"); // (staked with the ground drill's Survey mode: PitPlans.cs)
            for (var k = 0; k < v.PlanN; k++)
                ImGuiSafe.TextColoredWrapped(ThDim, v.PlanText[k]);
        }
        if (open >= 0)
            PlannerOpenDetail(c, v, open);
    }

    private void PlannerTree(PlannerConsoleRows.View v)
    {
        if (v.TreeN == 0)
        {
            ImGuiSafe.TextColoredWrapped(ThDim, "No build on this network. Slice a design and send it from the Slice tab, or start a build at one of its Building Stations.");
            return;
        }
        for (var k = 0; k < v.TreeN; k++)
        {
            ref readonly var t = ref v.Tree[k];
            ImGui.Indent(t.Depth * 16 * _scale + 1);
            ImGuiSafe.TextColored(ThText, t.Name);
            ImGui.SameLine();
            ImGuiSafe.TextColored(PlColour(t.State), $"{t.Done}/{t.Total}");
            ImGui.SameLine();
            ImGuiSafe.TextColored(ThDim, t.Text);
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, PlColour(t.State));
            ImGui.ProgressBar(t.Total > 0 ? (float)t.Done / t.Total : 0, new float2(-1, 4 * _scale), ""u8);
            ImGui.PopStyleColor();
            ImGui.Unindent(t.Depth * 16 * _scale + 1);
        }
        ImGuiSafe.TextColoredWrapped(ThDim, "Modules, kits and parts show under each build once the planner runs this network's orders.");
    }

    private void PlannerGaps(PlannerConsoleRows.View v)
    {
        if (v.GapN == 0)
        {
            ImGuiSafe.TextColoredWrapped(ThDim, "No gaps. When a design is sent, the works check lists here what this network can't make (a kit too big for any oven, no machine for a kind), each with its choices and their cost in time; the build starts once each has one picked.");
            return;
        }
        for (var k = 0; k < v.GapN; k++)
        {
            ref readonly var g = ref v.Gaps[k];
            ImGuiSafe.TextColored(ThWarn, $"{g.Node}: {g.Reason}");
            ImGuiSafe.TextColored(ThDim, g.Choices);
        }
    }

    private void PlannerJobs(PlannerConsoleRows.View v)
    {
        if (v.JobN == 0)
        {
            PlannerEmpty(v);
            return;
        }
        if (!ImGui.BeginTable("##pljobs"u8, 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY))
            return;
        ImGui.TableSetupColumn("Machine"u8, ImGuiTableColumnFlags.WidthFixed, 200 * _scale);
        ImGui.TableSetupColumn("State"u8, ImGuiTableColumnFlags.WidthFixed, 120 * _scale);
        ImGui.TableSetupColumn("Order"u8, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        for (var k = 0; k < v.JobN; k++)
        {
            ref readonly var j = ref v.Jobs[k];
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(ThText, j.Name);
            ImGui.TableNextColumn();
            var s = j.State switch
            {
                LineState.Running => PlannerRowState.Running,
                LineState.Starved => PlannerRowState.Waiting,
                LineState.Blocked or LineState.Fault or LineState.NoPower => PlannerRowState.Stuck,
                _ => PlannerRowState.Idle,
            };
            ImGuiSafe.TextColored(PlColour(s), j.Word);
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(ThDim, j.Count > 0 ? $"head order {j.Made}/{j.Count}" : "no order");
        }
        ImGui.EndTable();
    }

    private void PlannerNetwork(PlannerConsoleRows.View v)
    {
        ImGuiSafe.TextColored(ThDim, $"{v.LinkedN} linked, {v.MemberN - Math.Min(v.MemberN, v.LinkedN)} through them, {v.UnlinkedN} on this body that no planner has.");
        if (v.NetN == 0)
        {
            PlannerEmpty(v);
            return;
        }
        if (!ImGui.BeginTable("##plnet"u8, 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY))
            return;
        ImGui.TableSetupColumn("Part"u8, ImGuiTableColumnFlags.WidthFixed, 220 * _scale);
        ImGui.TableSetupColumn("Kind"u8, ImGuiTableColumnFlags.WidthFixed, 150 * _scale);
        ImGui.TableSetupColumn("On the network"u8, ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        for (var k = 0; k < v.NetN; k++)
        {
            ref readonly var n = ref v.Net[k];
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(n.Linked || n.Through ? ThText : ThDim, n.Name);
            ImGui.TableNextColumn();
            ImGuiSafe.TextColored(ThDim, n.Kind);
            ImGui.TableNextColumn();
            if (n.Linked)
                ImGuiSafe.TextColored(ThGood, "linked");
            else if (n.Through)
                ImGuiSafe.TextColored(ThText, "through its line or console");
            else
                ImGuiSafe.TextColored(ThWarn, "not linked: it works on its own settings");
        }
        ImGui.EndTable();
    }

    private void PlannerSlice()
    {
        ImGuiSafe.TextColoredWrapped(ThDim, "Pick a design to slice for this works: the skin is cut into pieces its machines can make, and Send gives them to its final assembly station. Each works keeps its own slice of a design; the design itself is left as it is.");
        _plDesigns ??= ShipDesignStore.List();
        if (_plDesigns.Count == 0)
        {
            ImGuiSafe.TextColored(ThDim, "No designs. Make one in the Ship Designer (main menu, or a Ship Designer Console).");
            return;
        }
        for (var k = 0; k < _plDesigns.Count; k++)
        {
            var d = _plDesigns[k];
            ImGui.PushID(k);
            if (PrimaryButton("Slice"u8))
                PlannerSliceAsk = d.Json;
            ImGui.PopID();
            ImGui.SameLine();
            ImGuiSafe.TextColored(ThText, d.Name);
            ImGui.SameLine();
            ImGuiSafe.TextColored(ThDim, d.Shipped ? "shipped" : d.Current ? "open in the designer" : "my designs");
        }
    }

    private void PlannerBlueprints()
    {
        ImGuiSafe.TextColoredWrapped(ThDim, "Build a blueprint at this works: it goes to the final assembly station (the biggest bay on the network), and the planner plans its parts over the lines and ovens.");
        if (_plBlueprints == null)
        {
            _plBlueprints = [];
            foreach (var e in PlayerBlueprints.List())
                _plBlueprints.Add((e.Name, e.File, e.Name.ToLowerInvariant(), "my blueprints"));
            foreach (var b in ConstructBuild.Blueprints)
                if (!b.Name.EndsWith(BakeKits.KitSuffix, StringComparison.Ordinal))
                    _plBlueprints.Add((b.Name, null, b.Name.ToLowerInvariant(), b.Group.Length > 0 ? b.Group.ToLowerInvariant() : "shipped"));
        }
        _plFilter ??= new ImInputString(41);
        ImGui.SetNextItemWidth(260 * _scale);
        ImGui.InputText("Find##plbpf"u8, _plFilter);
        var find = ImGuiSafe.Text(_plFilter).Trim().ToLowerInvariant();
        if (!ImGui.BeginChild("##plbps"u8, default, ImGuiChildFlags.None))
        {
            ImGui.EndChild();
            return;
        }
        for (var k = 0; k < _plBlueprints.Count; k++)
        {
            var b = _plBlueprints[k];
            if (find.Length > 0 && !b.Search.Contains(find, StringComparison.Ordinal))
                continue;
            ImGui.PushID(k);
            if (PrimaryButton("Build"u8))
                PlannerBuildAsk = (b.Name, b.File);
            ImGui.PopID();
            ImGui.SameLine();
            ImGuiSafe.TextColored(ThText, b.Name);
            ImGui.SameLine();
            ImGuiSafe.TextColored(ThDim, b.Kind);
        }
        ImGui.EndChild();
    }
}
