using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// Main menu > DESIGNER > Building Designer (Sean, 2026-12-06; docs/sandbox/BUILDING-DESIGNER.md): buildings drawn rooms first, on
/// storeys, with solid walls 0.2 to 3 m thick that grow round the rooms (<see cref="BuildingSolids"/>). The screen is the other designers'
/// layout: Back and the Designers switcher top left, the tools and storeys on the left, the yard (the building in 3D, drawn by Program
/// behind the panels as the Ship Designer's is) in the middle, Inspect and Checks on the right, the numbers along the yard's foot.
/// Partial files: this one (the screen and the panels), UiBuildingDesignerYard.cs (the 3D, the camera and the mouse).
/// </summary>
public sealed partial class Ui
{
    /// <summary>The Building Designer is up (main menu only).</summary>
    public bool BuildingDesignerOpen;

    /// <summary>The yard to draw this frame (Program draws it behind the UI with the Ship Designer's renderer).</summary>
    public ShipDesignerFrame? BuildingYardFrame;

    private enum BdTool { Select, Room, Solid, Door, Stair, Ladder, Ring }
    private string _bdOpenKind = "Doorway"; // (what the Opening tool cuts)

    private BuildingDesign _bd = DesignBuildings.Start("Bunker");
    private readonly List<string> _bdUndo = [], _bdRedo = [];
    private string _bdLast = "";
    private BdTool _bdTool = BdTool.Select;
    private int _bdStorey;
    private int _bdCut; // 0 auto (a tool that draws cuts the view away), 1 always, 2 never
    private bool _bdJoints = true;
    private string? _bdSel; // room, wall, solid, door, riser
    private int _bdSelId, _bdSelSide;
    private int _bdRightTab;
    private string _bdToast = "";
    private double _bdToastUntil, _bdNow;
    private ImInputString? _bdName, _bdLabel, _bdSaveName;
    private bool _bdSaveOpen, _bdLoadOpen;
    private List<(string Name, string Json)>? _bdKept;

    // What the design makes, kept until it changes (the solids and their meshes every edit; the checks a moment after the last).
    private BuildingSolids? _bdSolids;
    private List<DesignBuildings.Finding>? _bdChecks;
    private DesignBuildings.Stats? _bdStats;
    private bool _bdDirty = true;
    private double _bdChangedAt;

    public void OpenBuildingDesigner()
    {
        BuildingDesignerOpen = true;
        if (_bdLast.Length > 0)
            return; // (kept from the last time it was open)
        var saved = BuildingDesignStore.Load();
        if (saved != null)
        {
            try
            {
                _bd = BuildingDesign.FromJson(saved);
            }
            catch (FormatException ex)
            {
                Console.WriteLine($"[building designer] {BuildingDesignStore.FileName} isn't read ({ex.Message}): kept aside as {BuildingDesignStore.UnreadName}, the Bunker opened");
                BuildingDesignStore.KeepUnread(saved);
                _bd = DesignBuildings.Start("Bunker");
                BdSay($"Your last building couldn't be read: it is kept as {BuildingDesignStore.UnreadName}.");
            }
        }
        _bdLast = _bd.ToJson(false);
        _bdStorey = Math.Clamp(_bd.Ground, 0, _bd.Storeys.Count - 1);
        BdChanged();
        _bdFramePending = true;
    }

    public void CloseBuildingDesigner()
    {
        BuildingDesignerOpen = false;
        BuildingYardFrame = null;
        _bdDrag = null;
        _bdSaveOpen = _bdLoadOpen = false;
    }

    private void BdSay(string text)
    {
        _bdToast = text;
        _bdToastUntil = _bdNow + 4;
    }

    /// <summary>The design changed (an edit, a drag's step): its solids are made again; the checks wait for a still moment.</summary>
    private void BdChanged()
    {
        _bdDirty = true;
        _bdChangedAt = _bdNow;
        _bdChecks = null;
    }

    /// <summary>An edit is done: an undo step, the open file kept.</summary>
    private void BdCommit()
    {
        var json = _bd.ToJson(false);
        if (json == _bdLast)
            return;
        _bdUndo.Add(_bdLast);
        if (_bdUndo.Count > 100)
            _bdUndo.RemoveAt(0);
        _bdRedo.Clear();
        _bdLast = json;
        BuildingDesignStore.Save(_bd.ToJson());
        BdChanged();
    }

    private void BdUndo(bool redo)
    {
        var from = redo ? _bdRedo : _bdUndo;
        if (from.Count == 0)
            return;
        var json = from[^1];
        from.RemoveAt(from.Count - 1);
        (redo ? _bdUndo : _bdRedo).Add(_bdLast);
        _bd = BuildingDesign.FromJson(json);
        _bdLast = json;
        _bdStorey = Math.Clamp(_bdStorey, 0, _bd.Storeys.Count - 1);
        BuildingDesignStore.Save(_bd.ToJson());
        BdKeepSelection();
        BdChanged();
    }

    /// <summary>A new design in (a start, a loaded one): undo can bring the last back.</summary>
    private void BdReplace(BuildingDesign d)
    {
        _bd = d;
        BdCommit();
        _bdSel = null;
        _bdStorey = Math.Clamp(d.Ground, 0, d.Storeys.Count - 1);
        _bdFramePending = true;
        BdChanged();
    }

    private void BdKeepSelection()
    {
        var gone = _bdSel switch
        {
            "room" or "wall" => _bd.Room(_bdSelId) is null,
            "solid" => _bd.Solid(_bdSelId) is null,
            "door" => _bd.Door(_bdSelId) is null,
            "ring" => _bd.Ring(_bdSelId) is null,
            "riser" => _bd.Riser(_bdSelId) is null,
            _ => false,
        };
        if (gone)
            _bdSel = null;
    }

    private void BdSelect(string? kind, int id = 0, int side = 0)
    {
        _bdSel = kind;
        _bdSelId = id;
        _bdSelSide = side;
        _bdRightTab = 0;
        if (kind == "room" && _bd.Room(id) is { } r && (_bdStorey < r.Storey || _bdStorey > r.Top))
            _bdStorey = r.Storey;
    }

    /// <summary>The solids, meshes, numbers and (a quarter second after the last change) checks, made again when the design changed.</summary>
    private void BdRefresh()
    {
        var cut = BdCutaway;
        var view = cut ? _bdStorey : -1;
        if (_bdDirty)
        {
            _bdDirty = false;
            _bdSolids = BuildingSolids.Build(_bd, cut ? _bdStorey : int.MaxValue, cut ? 1.5 : null);
            _bdWhole = cut ? BuildingSolids.Build(_bd) : _bdSolids;
            _bdStats = DesignBuildings.Measure(_bd, _bdWhole);
            _bdBuiltView = view;
            BdMeshes();
        }
        else if (view != _bdBuiltView && _bdWhole != null)
        {
            // (another storey or the cutaway turned: only the view's solids again, the design is the same)
            _bdSolids = cut ? BuildingSolids.Build(_bd, _bdStorey, 1.5) : _bdWhole;
            _bdBuiltView = view;
            BdMeshes();
        }
        if (_bdChecks == null && _bdDrag == null && _bdNow - _bdChangedAt > 0.25 && _bdWhole != null)
            _bdChecks = DesignBuildings.Check(_bd, _bdWhole);
    }

    private BuildingSolids? _bdWhole;
    private int _bdBuiltView = int.MinValue; // (the storey the view was cut to when its solids were made; -1 whole)

    /// <summary>The view is cut away to the storey being drawn on (Auto: while a tool that draws is picked).</summary>
    private bool BdCutaway => _bdCut == 1 || (_bdCut == 0 && _bdTool != BdTool.Select);

    // ---------- the screen

    public void DrawBuildingDesigner(double now)
    {
        BuildingYardFrame = null;
        if (!BuildingDesignerOpen)
            return;
        _bdNow = now;
        BdRefresh();
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.WorkPos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(vp.WorkSize, ImGuiCond.Always);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground
                    | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(0, 0));
        var open = true;
        if (ImGui.Begin("BUILDING DESIGNER##bd"u8, flags))
        {
            var p0 = ImGui.GetWindowPos();
            var size = ImGui.GetWindowSize();
            var barH = 44 * _scale;
            var sideW = MathF.Min(320 * _scale, size.X * 0.26f);
            var dl = ImGui.GetWindowDrawList();
            var p1 = p0 + new float2(size.X, barH);
            ImDrawListExtensions.AddRectFilled(dl, in p0, in p1, Bd8(ThWindow), 0, default);
            ImGui.SetCursorScreenPos(BackSpot);
            if (BackButton("Close the Building Designer. Your building stays here until you open another. Key: Esc"))
                open = false;
            ImGui.SameLine();
            DesignerSwitcher("building");
            ImGui.SameLine(0, 14 * _scale);
            BdBar();

            var top = p0.Y + barH;
            var yardMin = new float2(p0.X + sideW, top);
            var yardMax = new float2(p0.X + size.X - sideW, p0.Y + size.Y);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(10 * _scale, 10 * _scale));
            ImGui.PushStyleColor(ImGuiCol.ChildBg, ThWindow);
            ImGui.SetCursorScreenPos(new float2(p0.X, top));
            if (ImGui.BeginChild("##bdleft"u8, new float2(sideW, size.Y - barH), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.None))
            {
                ImGui.PushTextWrapPos(0);
                BdLeft();
                ImGui.PopTextWrapPos();
            }
            ImGui.EndChild();
            ImGui.SetCursorScreenPos(new float2(yardMax.X, top));
            if (ImGui.BeginChild("##bdright"u8, new float2(sideW, size.Y - barH), ImGuiChildFlags.AlwaysUseWindowPadding, ImGuiWindowFlags.None))
            {
                ImGui.PushTextWrapPos(0);
                BdRight();
                ImGui.PopTextWrapPos();
            }
            ImGui.EndChild();
            ImGui.PopStyleColor();
            ImGui.PopStyleVar();
            BdYard(yardMin, yardMax);
            BdKeys();
        }
        ImGui.End();
        ImGui.PopStyleVar();
        BdDialogs();
        if (!open)
            CloseBuildingDesigner();
    }

    private static ImColor8 Bd8(float4 c) => new((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255), (byte)(c.W * 255));

    private void BdBar()
    {
        ImGui.PushFont(FontHead, 22);
        ImGui.TextColored(ThText, "BUILDING DESIGNER"u8);
        ImGui.PopFont();
        ImGui.SameLine(0, 16 * _scale);
        ImGui.BeginDisabled(_bdUndo.Count == 0);
        if (ImGui.Button("Undo##bd"u8))
            BdUndo(false);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Steps back one change. Key: Ctrl+Z"u8);
        ImGui.SameLine();
        ImGui.BeginDisabled(_bdRedo.Count == 0);
        if (ImGui.Button("Redo##bd"u8))
            BdUndo(true);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Does again what Undo took back. Key: Ctrl+Y"u8);
        ImGui.SameLine();
        if (ImGui.Button("New from...##bd"u8))
            ImGui.OpenPopup("##bdstart"u8);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Start from a ready building (Undo brings this one back)."u8);
        if (ImGui.BeginPopup("##bdstart"u8))
        {
            foreach (var s in DesignBuildings.StartNames)
                if (ImGui.Selectable(s))
                {
                    BdReplace(DesignBuildings.Start(s));
                    BdSay($"{s}: a ready building to change as you like.");
                }
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Load...##bd"u8))
        {
            _bdKept = BuildingDesignStore.List();
            _bdLoadOpen = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Save as...##bd"u8))
        {
            _bdSaveName ??= new ImInputString(BuildingDesign.MaxName + 1);
            ImGuiSafe.SetInput(_bdSaveName, _bd.Name);
            _bdSaveOpen = true;
        }
        ImGui.SameLine();
        _bdName ??= new ImInputString(BuildingDesign.MaxName + 1);
        if (!ImGui.IsAnyItemActive() || ImGuiSafe.Text(_bdName) == "")
            ImGuiSafe.SetInput(_bdName, _bd.Name);
        ImGui.SetNextItemWidth(MathF.Max(120 * _scale, ImGui.GetContentRegionAvail().X - 12 * _scale));
        if (ImGui.InputTextWithHint("##bdname"u8, "Building name"u8, _bdName))
        {
            var n = ImGuiSafe.Text(_bdName).Trim();
            if (n.Length > 0)
                _bd.Name = BuildingDesign.Clip(n);
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
            BdCommit();
    }

    private void BdDialogs()
    {
        if (_bdSaveOpen)
        {
            ImGui.OpenPopup("Save building##bdsave"u8);
            _bdSaveOpen = false;
        }
        if (ImGui.BeginPopupModal("Save building##bdsave"u8, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextColored(ThDim, "Keeps the building under this name in BuildingDesigns."u8);
            ImGui.SetNextItemWidth(300 * _scale);
            ImGui.InputText("##bdsavename"u8, _bdSaveName!);
            if (ImGui.Button("Save##bdsaveok"u8))
            {
                var n = ImGuiSafe.Text(_bdSaveName!).Trim();
                if (n.Length > 0)
                {
                    _bd.Name = BuildingDesign.Clip(n);
                    BdCommit();
                    BdSay(BuildingDesignStore.Keep(_bd.Name, _bd.ToJson()) ? $"Kept as \"{_bd.Name}\"." : "It couldn't be written: see the log.");
                }
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel##bdsavecancel"u8))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
        if (_bdLoadOpen)
        {
            ImGui.OpenPopup("Load building##bdload"u8);
            _bdLoadOpen = false;
        }
        if (ImGui.BeginPopupModal("Load building##bdload"u8, ImGuiWindowFlags.AlwaysAutoResize))
        {
            if (_bdKept is not { Count: > 0 })
                ImGui.TextColored(ThDim, "No kept buildings yet: Save as keeps one."u8);
            else
                foreach (var (name, json) in _bdKept)
                    if (ImGui.Selectable(name))
                    {
                        try
                        {
                            BdReplace(BuildingDesign.FromJson(json));
                            BdSay($"{name} loaded (Undo brings the last one back).");
                        }
                        catch (FormatException ex)
                        {
                            BdSay($"{name} couldn't be read: {ex.Message}");
                        }
                        ImGui.CloseCurrentPopup();
                    }
            if (ImGui.Button("Close##bdloadclose"u8))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    // ---------- the left panel: tools, storeys, view

    private static readonly (BdTool Tool, string Name, string Key, string Tip)[] BdTools =
    [
        (BdTool.Select, "Select", "S", "Pick a room, a wall, a Solid, a doorway or a stair; drag a room or a Solid to move it, a room's handles to size it. Drag empty ground to turn the view."),
        (BdTool.Room, "Room", "R", "Drag on the storey to draw a room. Its walls grow outward round it; drawn a wall's thickness from another room, the two share the wall."),
        (BdTool.Solid, "Solid", "B", "Drag to draw a Solid: a block with no room (a plinth, a buttress, a pier, a column), or a ramp."),
        (BdTool.Door, "Opening", "D", "Click a wall to cut the opening picked under the tools through it: a hole as deep as the wall, its reveal the wall's own faces."),
        (BdTool.Stair, "Stair", "T", "Click a room to put a stair's foot there: 1.75 m wide, it rises to the storey over this one. Turn it in Inspect."),
        (BdTool.Ladder, "Ladder", "L", "Click a room to put a ladder through a hatch to the storey over this one."),
        (BdTool.Ring, "Roof ring", "G", "Click a room's flat roof to set a turret ring in it (the room's top storey). Size it in Inspect."),
    ];

    private void BdLeft()
    {
        ImGui.TextColored(ThDim, "TOOLS"u8);
        foreach (var (tool, name, key, tip) in BdTools)
        {
            var on = _bdTool == tool;
            if (on)
                ImGui.PushStyleColor(ImGuiCol.Button, ThCyanFill);
            if (ImGui.Button($"{name}  [{key}]##bdt{name}", new float2(ImGui.GetContentRegionAvail().X, 0)))
                _bdTool = tool;
            if (on)
                ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
                ImGuiSafe.SetTooltip(tip);
            if (tool == BdTool.Door && on && BdCombo("Cuts##bdok", _bdOpenKind, BdDoor.Kinds, out var ok))
                _bdOpenKind = ok;
        }
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(ThDim, "STOREYS"u8);
        for (var k = _bd.Storeys.Count - 1; k >= 0; k--)
        {
            var label = k == _bd.Ground ? $"Storey {k - _bd.Ground + 1} (ground)" : k < _bd.Ground ? $"Below ground {_bd.Ground - k}" : $"Storey {k - _bd.Ground + 1}";
            var rooms = _bd.Rooms.Count(r => r.Storey <= k && r.Top >= k);
            if (ImGui.Selectable($"{label}   {_bd.Floor(k):0.0} m, {rooms} room{(rooms == 1 ? "" : "s")}##bdst{k}", k == _bdStorey))
                _bdStorey = k;
        }
        var st = _bd.Storeys[_bdStorey];
        var h = (float)st.Height;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.6f);
        if (ImGui.SliderFloat("Height##bdsh"u8, ref h, (float)BuildingDesign.MinStoreyHeight, 8, "%.2f m"))
        {
            st.Height = Math.Round(h / 0.05) * 0.05;
            BdChanged();
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
            BdCommit();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("This storey's clear height, floor to ceiling."u8);
        var sl = (float)st.Slab;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.6f);
        if (ImGui.SliderFloat("Slab##bdss"u8, ref sl, (float)Storey.MinSlab, (float)Storey.MaxSlab, "%.2f m"))
        {
            st.Slab = Math.Round(sl / 0.05) * 0.05;
            BdChanged();
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
            BdCommit();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The floor slab this storey stands on."u8);
        ImGui.BeginDisabled(_bd.Storeys.Count >= BuildingDesign.MaxStoreys);
        if (ImGui.Button("Add over##bd"u8))
        {
            _bd.Storeys.Add(new Storey { Height = _bd.Storeys[^1].Height, Slab = _bd.Storeys[^1].Slab });
            _bdStorey = _bd.Storeys.Count - 1;
            BdCommit();
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("A storey on top."u8);
        ImGui.SameLine();
        if (ImGui.Button("Add below ground##bd"u8))
        {
            _bd.Storeys.Insert(0, new Storey { Height = 3, Slab = 0.4 });
            BdShiftStoreys(0, 1);
            _bd.Ground++;
            _bdStorey = 0;
            BdCommit();
            BdSay("A storey below ground: its ground is dug out as a pit before its blocks go in.");
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("A storey under the lowest, dug into the ground (a basement)."u8);
        ImGui.BeginDisabled(_bd.Storeys.Count <= 1);
        if (ImGui.Button("Remove this storey##bd"u8))
            BdRemoveStorey(_bdStorey);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Takes this storey out, with every room, Solid and way up that starts on it."u8);
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(ThDim, "VIEW"u8);
        ImGui.TextColored(ThDim, "Cutaway"u8);
        ImGui.SameLine();
        if (ImGui.RadioButton("Auto##bdca"u8, _bdCut == 0)) _bdCut = 0;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Cut away to the storey you draw on while a drawing tool is picked; the whole building with Select."u8);
        ImGui.SameLine();
        if (ImGui.RadioButton("On##bdca"u8, _bdCut == 1)) _bdCut = 1;
        ImGui.SameLine();
        if (ImGui.RadioButton("Off##bdca"u8, _bdCut == 2)) _bdCut = 2;
        ImGui.Checkbox("Block joints##bdj"u8, ref _bdJoints);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Lines where the building's blocks meet (each block is made and fitted on its own)."u8);
        var mod = _bd.Module;
        if (ImGui.Checkbox("Snap to the 2 m module##bdm"u8, ref mod))
        {
            _bd.Module = mod;
            BdCommit();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Rooms snap to the building kit's 2 m grid instead of a quarter metre."u8);
        if (ImGui.Button("Frame  [F]##bdf"u8))
            _bdFramePending = true;
        ImGui.SameLine();
        if (ImGui.Button("Top view##bdtop"u8))
            BdTopView();
        ImGui.Spacing();
        ImGui.TextColored(ThDim, "Drag empty ground to turn, right drag to slide, the wheel to zoom. Del removes what is picked."u8);
    }

    private void BdShiftStoreys(int from, int by)
    {
        foreach (var r in _bd.Rooms)
            if (r.Storey >= from)
                r.Storey += by;
        foreach (var s in _bd.Solids)
            if (s.Storey >= from)
                s.Storey += by;
        foreach (var x in _bd.Doors)
            if (x.Storey >= from)
                x.Storey += by;
        foreach (var k in _bd.Risers)
            if (k.Storey >= from)
                k.Storey += by;
    }

    private void BdRemoveStorey(int k)
    {
        var gone = _bd.Rooms.Where(r => r.Storey == k).Select(r => r.Id).ToHashSet();
        _bd.Rooms.RemoveAll(r => gone.Contains(r.Id));
        _bd.Doors.RemoveAll(x => gone.Contains(x.Room) || x.Storey == k);
        _bd.Rings.RemoveAll(x => gone.Contains(x.Room));
        _bd.Solids.RemoveAll(s => s.Storey == k);
        _bd.Risers.RemoveAll(x => x.Storey == k || x.Storey + 1 == k);
        foreach (var r in _bd.Rooms)
            if (r.Storey < k && r.Top >= k)
                r.Span--;
        _bd.Storeys.RemoveAt(k);
        BdShiftStoreys(k + 1, -1);
        if (_bd.Ground > k || _bd.Ground >= _bd.Storeys.Count)
            _bd.Ground = Math.Max(0, _bd.Ground - 1);
        _bdStorey = Math.Clamp(_bdStorey, 0, _bd.Storeys.Count - 1);
        BdKeepSelection();
        BdCommit();
    }

    // ---------- the right panel: Inspect and Checks

    private void BdRight()
    {
        var count = _bdChecks?.Count(f => f.Level > DesignBuildings.Note) ?? 0;
        if (ImGui.BeginTabBar("##bdtabs"u8))
        {
            if (ImGui.BeginTabItem("Inspect##bdti"u8, ImGuiTabItemFlags.None))
            {
                _bdRightTab = 0;
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem($"Checks ({(_bdChecks == null ? "..." : count.ToString())})###bdtc", ImGuiTabItemFlags.None))
            {
                _bdRightTab = 1;
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        if (_bdRightTab == 1)
            BdChecks();
        else
            BdInspect();
    }

    private void BdChecks()
    {
        if (_bdChecks == null)
        {
            ImGui.TextColored(ThDim, "Checking..."u8);
            return;
        }
        if (_bdChecks.Count == 0)
            ImGui.TextColored(ThGood, "Nothing found: every room is reached on foot, every wall stands on something."u8);
        var i = 0;
        foreach (var f in _bdChecks.ToList())
        {
            ImGui.PushID(i++);
            var col = f.Level == DesignBuildings.Bad ? ThBad : f.Level == DesignBuildings.Warn ? ThWarn : ThDim;
            ImGuiSafe.TextColoredWrapped(col, (f.Level == DesignBuildings.Bad ? "Fault: " : f.Level == DesignBuildings.Warn ? "" : "Note: ") + f.Text);
            if (f.Pick != null)
            {
                if (ImGui.SmallButton("Show"u8))
                    BdSelect(f.Pick, f.Id);
                if (f.Fix != null)
                    ImGui.SameLine();
            }
            if (f.Fix != null && ImGui.SmallButton(f.FixName ?? "Fix"))
            {
                if (f.Fix(_bd))
                {
                    BdCommit();
                    BdSay($"{f.FixName}: done (Undo puts it back).");
                }
            }
            ImGui.Spacing();
            ImGui.PopID();
        }
    }

    private bool BdSlider(string label, ref double value, double min, double max, double step, string fmt, string? tip = null)
    {
        var v = (float)value;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.58f);
        // (the grab see-through, so the value under it stays readable: the look check's note on the first screen)
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, new float4(ThAmber.X, ThAmber.Y, ThAmber.Z, 0.4f));
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, new float4(ThAmberHot.X, ThAmberHot.Y, ThAmberHot.Z, 0.55f));
        var changed = ImGui.SliderFloat(label, ref v, (float)min, (float)max, fmt);
        ImGui.PopStyleColor(2);
        if (changed)
        {
            value = Math.Clamp(Math.Round(v / step) * step, min, max);
            BdChanged();
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
            BdCommit();
        if (tip != null && ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip(tip);
        return changed;
    }

    private bool BdCombo(string label, string current, IReadOnlyList<string> items, out string picked)
    {
        picked = current;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.58f);
        var changed = false;
        if (ImGui.BeginCombo(label, current))
        {
            foreach (var it in items)
                if (ImGui.Selectable(it, it == current) && it != current)
                {
                    picked = it;
                    changed = true;
                }
            ImGui.EndCombo();
        }
        return changed;
    }

    private void BdHeading(string what, string sub)
    {
        ImGui.PushFont(FontHead, 20);
        ImGuiSafe.TextColored(ThText, what);
        ImGui.PopFont();
        if (sub.Length > 0)
            ImGuiSafe.TextColoredWrapped(ThDim, sub);
        ImGui.Spacing();
    }

    /// <summary>A wall's settings, for a room's walls or one wall's (with what it overrides marked and a way back to the room's).</summary>
    private void BdWallSpec(WallSpec w, string id, WallOverride? over = null, WallSpec? room = null)
    {
        var t = w.Thick;
        if (BdSlider($"Thickness##{id}t", ref t, BuildingDesign.MinThick, BuildingDesign.MaxThick, BuildingDesign.ThickStep, "%.2f m", "The wall's thickness, 0.2 to 3 m. It grows outward: the room keeps its size."))
            if (over != null) over.Thick = t; else w.Thick = t;
        if (BdCombo($"Material##{id}m", w.Material, DesignBuildings.Materials, out var m))
        {
            if (over != null) over.Material = m; else w.Material = m;
            BdCommit();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("What its blocks are made of: any material an Extruder makes."u8);
        var b = w.Batter;
        if (BdSlider($"Batter##{id}b", ref b, 0, WallSpec.MaxBatter, 0.01, "%.2f m per m", "Outside walls of the ground storey only: the outer face leans in going up, this far out at its foot per metre of height."))
            if (over != null) over.Batter = b; else w.Batter = b;
        var p = w.Plinth;
        if (ImGui.Checkbox($"Plinth band##{id}p", ref p))
        {
            if (over != null) over.Plinth = p; else w.Plinth = p;
            BdCommit();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Outside walls of the ground storey: a band 0.6 m tall standing 10 cm proud at the wall's foot."u8);
        var q = w.Parapet;
        if (BdSlider($"Parapet##{id}q", ref q, 0, WallSpec.ParapetMax, 0.05, "%.2f m", "Over an outside wall where it meets a flat roof (0: none)."))
            if (over != null) over.Parapet = q; else w.Parapet = q;
        if (over != null && !over.Empty && ImGui.Button($"Back to the room's walls##{id}r"))
        {
            foreach (var (k, v) in _bd.Room(_bdSelId)?.Sides ?? [])
                if (v == over)
                {
                    _bd.Room(_bdSelId)!.Sides.Remove(k);
                    break;
                }
            BdCommit();
        }
    }

    private void BdInspect()
    {
        switch (_bdSel)
        {
            case "room" when _bd.Room(_bdSelId) is { } r:
                BdInspectRoom(r);
                return;
            case "wall" when _bd.Room(_bdSelId) is { } r:
            {
                var side = BdRoom.SideNames[_bdSelSide];
                if (!r.Sides.TryGetValue(side, out var over))
                    r.Sides[side] = over = new WallOverride();
                var shown = over.Over(r.Walls);
                var len = _bdSelSide < 2 ? r.L : r.W;
                var outside = BuildingSolids.Outside(_bd, r, _bdSelSide).Sum(o => o.A1 - o.A0);
                BdHeading($"The {DesignBuildings.SideWords[_bdSelSide]} wall of {DesignBuildings.Name(_bd, r)}",
                    $"{len:0.##} m long, {(outside > len - 1e-3 ? "all outside" : outside < 1e-3 ? "shared with the room beside it" : $"{outside:0.##} m of it outside")}. What you change here is this wall's own; the rest follows the room.");
                BdWallSpec(shown, "bdw", over, r.Walls);
                if (over.Empty)
                    r.Sides.Remove(side);
                if (ImGui.Button($"Add a {(_bdOpenKind == "Doorway" ? "doorway" : _bdOpenKind.ToLowerInvariant())} in its middle##bdwd"))
                {
                    var at = _bdSelSide < 2 ? (r.Z0 + r.Z1) / 2 : (r.X0 + r.X1) / 2;
                    var x = new BdDoor { Id = _bd.NewId(), Room = r.Id, Side = _bdSelSide, At = at, Storey = Math.Clamp(_bdStorey, r.Storey, r.Top) };
                    x.Preset(_bdOpenKind);
                    x.Clamp(_bd);
                    _bd.Doors.Add(x);
                    BdCommit();
                    BdSelect("door", x.Id);
                }
                if (ImGui.Button("Pick its room##bdwr"u8))
                    BdSelect("room", r.Id);
                return;
            }
            case "solid" when _bd.Solid(_bdSelId) is { } s:
            {
                BdHeading(s.Kind == "Ramp" ? "Ramp" : "Solid", $"{s.X1 - s.X0:0.##} by {s.Z1 - s.Z0:0.##} m, on {BdStoreyName(s.Storey)}. A block with no room: a plinth, a buttress, a pier, a column.");
                if (BdCombo("Kind##bdsk", s.Kind, BdSolid.Kinds, out var k))
                {
                    s.Kind = k;
                    BdCommit();
                }
                var h = s.Height;
                BdSlider("Height##bdsh2", ref h, 0.1, 30, 0.05, "%.2f m", "How tall it stands over its storey's floor (a ramp: its high end).");
                s.Height = h;
                var dn = s.Down;
                BdSlider("Goes down##bdsd", ref dn, 0, 5, 0.05, "%.2f m", "How far under its storey's floor it starts (to the footings, or into the ground).");
                s.Down = dn;
                if (BdCombo("Material##bdsm", s.Material, DesignBuildings.Materials, out var m))
                {
                    s.Material = m;
                    BdCommit();
                }
                if (s.Kind == "Ramp")
                {
                    if (ImGui.Button("Turn the ramp##bdsr"u8))
                    {
                        s.Dir = (s.Dir + 1) % 4;
                        BdCommit();
                    }
                    ImGui.SameLine();
                    ImGuiSafe.TextColored(ThDim, $"rises to the {DesignBuildings.SideWords[s.Dir switch { 0 => 1, 1 => 3, 2 => 0, _ => 2 }]}");
                }
                BdDeleteButton();
                return;
            }
            case "door" when _bd.Door(_bdSelId) is { } x && _bd.Room(x.Room) is { } r:
            {
                BdInspectOpening(x, r);
                return;
            }
            case "ring" when _bd.Ring(_bdSelId) is { } g && _bd.Room(g.Room) is { } r:
            {
                BdHeading("Roof ring", $"A turret ring on the roof of {DesignBuildings.Name(_bd, r)}, over a square hole it covers.");
                var dd = g.D;
                BdSlider("Diameter##bdgd", ref dd, BdRing.MinD, BdRing.MaxD, 0.1, "%.1f m", "The ring's outer diameter, in 0.1 m steps as sized round sockets are.");
                g.D = dd;
                double hr = g.D / 2, gx = g.X, gz = g.Z;
                BdSlider("Across##bdgx", ref gx, r.X0 - r.Wall(0).Thick + hr, Math.Max(r.X0 - r.Wall(0).Thick + hr, r.X1 + r.Wall(1).Thick - hr), 0.05, "%.2f m", "Where its middle is, across (x).");
                BdSlider("Along##bdgz", ref gz, r.Z0 - r.Wall(2).Thick + hr, Math.Max(r.Z0 - r.Wall(2).Thick + hr, r.Z1 + r.Wall(3).Thick - hr), 0.05, "%.2f m", "Where its middle is, along (z).");
                (g.X, g.Z) = (gx, gz);
                BdDeleteButton();
                return;
            }
            case "riser" when _bd.Riser(_bdSelId) is { } k:
            {
                var climb = k.Storey + 1 < _bd.Storeys.Count ? _bd.Floor(k.Storey + 1) - _bd.Floor(k.Storey) : 0;
                var (n, rise) = BdRiser.Steps(climb);
                BdHeading(k.Kind, k.Kind == "Stair"
                    ? $"From {BdStoreyName(k.Storey)} up {climb:0.##} m: {n} steps of {rise * 100:0} cm, 1.75 m wide, through an opening in the slab over its whole flight."
                    : $"From {BdStoreyName(k.Storey)} up {climb:0.##} m through a hatch in the slab.");
                if (BdCombo("Kind##bdrk", k.Kind, BdRiser.Kinds, out var kk))
                {
                    k.Kind = kk;
                    BdCommit();
                }
                if (ImGui.Button("Turn it  [R]##bdrt"u8))
                {
                    k.Dir = (k.Dir + 1) % 4;
                    BdCommit();
                }
                ImGui.SameLine();
                ImGuiSafe.TextColored(ThDim, $"rises to the {DesignBuildings.SideWords[k.Dir switch { 0 => 1, 1 => 3, 2 => 0, _ => 2 }]}");
                BdDeleteButton();
                return;
            }
        }
        _bdSel = null;
        BdHeading(_bd.Name, "Nothing picked. These are the walls a new room takes; pick a room to change its own, or one wall of it on its own.");
        ImGui.TextColored(ThDim, "NEW ROOMS' WALLS"u8);
        BdWallSpec(_bd.Walls, "bdd");
        ImGui.Spacing();
        ImGui.TextColored(ThDim, "FOOTINGS"u8);
        var fd = _bd.FootDepth;
        BdSlider("Depth##bdfd", ref fd, 0.2, 3, 0.05, "%.2f m", "How deep the footing under the lowest walls goes under their slab.");
        _bd.FootDepth = fd;
        var fo = _bd.FootOut;
        BdSlider("Spread##bdfo", ref fo, 0, 1, 0.05, "%.2f m", "How far the footing stands out each side of its wall.");
        _bd.FootOut = fo;
    }

    private string BdStoreyName(int k) => k == _bd.Ground ? "the ground storey" : k < _bd.Ground ? $"{_bd.Ground - k} below ground" : $"storey {k - _bd.Ground + 1}";

    private void BdInspectOpening(BdDoor x, BdRoom r)
    {
        var t = r.Wall(x.Side).Thick;
        BdHeading(x.Kind, $"In the {DesignBuildings.SideWords[x.Side]} wall of {DesignBuildings.Name(_bd, r)}, {t:0.##} m thick.");
        if (BdCombo("Kind##bdok2", x.Kind, BdDoor.Kinds, out var kind))
        {
            var at = x.At;
            x.Preset(kind);
            x.At = at;
            x.Clamp(_bd);
            BdCommit();
        }
        var (w0, w1, h0, h1, s0, s1, p0, p1) = BdDoor.Limits(x.Kind);
        var step = x.Kind == "Socket" ? 0.1 : 0.05;
        var room = x.Headroom(_bd);
        if (x.Kind == "Pass-through" && BdCombo("Carries##bdop", x.Pass, BdDoor.PassKinds, out var pass))
        {
            x.Pass = pass;
            (x.W, x.H) = BdDoor.PassSize(pass);
            x.Clamp(_bd);
            BdCommit();
        }
        if (x.Kind == "Vehicle door" && BdCombo("Leaf##bdov", x.Style, BdDoor.VehicleStyles, out var style))
        {
            x.Style = style;
            BdCommit();
        }
        var w = x.W;
        BdSlider("Width##bddw", ref w, w0, w1, step, "%.2f m", x.Kind == "Slit" ? "Its width at the outer face (a body doesn't fit through)." : x.Kind == "Casemate" ? "The gun's hole at the room's face." : null);
        x.W = w;
        var h = x.H;
        BdSlider("Height##bddh", ref h, h0, Math.Max(h0, Math.Min(h1, room - x.Sill)), step, "%.2f m");
        x.H = h;
        if (s1 > 0)
        {
            var sill = x.Sill;
            BdSlider("Sill##bdds", ref sill, s0, Math.Max(s0, Math.Min(s1, room - x.H)), 0.05, "%.2f m", "Its foot over the storey's floor.");
            x.Sill = sill;
        }
        if (p1 > 0)
        {
            var sp = x.Splay;
            BdSlider(x.Kind == "Slit" ? "Splay##bddp" : "Mouth##bddp", ref sp, Math.Max(p0, x.W), p1, 0.05, "%.2f m",
                x.Kind == "Slit" ? "Its width at the room's face: it splays in from the narrow outside so a person can aim along it." : "Its width at the outer face: the gun's arc opens out through the wall.");
            x.Splay = sp;
        }
        if (x.Kind is "Door" or "Vehicle door" or "Window")
        {
            var labels = (IReadOnlyList<string>)["Inner face", "Middle", "Outer face"];
            var cur = x.Depth < 0.25 ? 0 : x.Depth > 0.75 ? 2 : 1;
            if (x.Kind == "Window")
            {
                var dp = x.Depth;
                BdSlider("Glass at##bddg", ref dp, 0, 1, 0.05, "%.2f", "Where the glass stands in the wall: 0 the inner face, 1 the outer face.");
                x.Depth = dp;
                var f = x.Frame;
                BdSlider("Frame width##bddf", ref f, 0.03, 0.2, 0.01, "%.2f m", "The frame round the glass.");
                x.Frame = f;
                var sl = x.SlopedSill;
                if (ImGui.Checkbox("Sloped sill##bddss"u8, ref sl))
                {
                    x.SlopedSill = sl;
                    BdCommit();
                }
            }
            else if (!(x.Kind == "Vehicle door" && x.Style == "Sliding") && BdCombo("Leaf at##bddl", labels[cur], labels, out var at))
            {
                x.Depth = at == "Inner face" ? 0 : at == "Middle" ? 0.5 : 1;
                BdCommit();
            }
        }
        if (x.Kind == "Socket")
        {
            var well = x.Well;
            BdSlider("Well depth##bddwl", ref well, 0.1, 3, 0.05, "%.2f m", "How deep the well is cut in from the outer face: as deep as the module needs.");
            x.Well = well;
            var cv = x.Cover;
            if (ImGui.Checkbox("Blanking cover##bddcv"u8, ref cv))
            {
                x.Cover = cv;
                BdCommit();
            }
            if (x.Well > t + 1e-6)
                ImGuiSafe.TextColoredWrapped(ThAmber, $"The well is deeper than the wall ({t:0.##} m): thicken this wall (Checks has the fix).");
        }
        if (x.Kind == "Casemate")
        {
            var mounts = DesignBuildings.Mounts();
            if (mounts.Count > 0)
            {
                if (BdCombo("Mount##bddm", x.Mount.Length > 0 ? x.Mount : "(none)", mounts, out var mt))
                {
                    x.Mount = mt;
                    BdCommit();
                }
            }
            else
                ImGuiSafe.TextColoredWrapped(ThDim, "No Weapon Designer designs saved yet: a stand-in mount is shown.");
        }
        if (x.CutW > BdDoor.LintelSpan)
            ImGuiSafe.TextColoredWrapped(ThDim, $"Wider than {BdDoor.LintelSpan:0.#} m: a lintel goes over it.");
        var lo = x.Side < 2 ? r.Z0 : r.X0;
        var hi = x.Side < 2 ? r.Z1 : r.X1;
        var al = x.At;
        BdSlider("Along##bdda", ref al, lo + x.CutW / 2, Math.Max(lo + x.CutW / 2, hi - x.CutW / 2), 0.05, "%.2f m", "Where along the wall its middle is.");
        x.At = al;
        BdDeleteButton();
    }

    private void BdDeleteButton()
    {
        ImGui.Spacing();
        ImGui.PushStyleColor(ImGuiCol.Button, ThBadFill);
        if (ImGui.Button("Remove  [Del]##bddel"u8))
            BdDelete();
        ImGui.PopStyleColor();
    }

    private void BdInspectRoom(BdRoom r)
    {
        BdHeading(DesignBuildings.Name(_bd, r), $"{r.W:0.##} by {r.L:0.##} m inside ({r.W * r.L:0.#} m2), on {BdStoreyName(r.Storey)}{(r.Span > 1 ? $", up through {r.Span} storeys" : "")}.");
        _bdLabel ??= new ImInputString(BuildingDesign.MaxName + 1);
        if (!ImGui.IsAnyItemActive())
            ImGuiSafe.SetInput(_bdLabel, r.Label);
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.58f);
        if (ImGui.InputTextWithHint("Name##bdrl"u8, "Room name"u8, _bdLabel))
            r.Label = BuildingDesign.Clip(ImGuiSafe.Text(_bdLabel).Trim());
        if (ImGui.IsItemDeactivatedAfterEdit())
            BdCommit();
        if (BdCombo("Kind##bdrk2", r.Kind, BdRoom.Kinds, out var kind))
        {
            r.Kind = kind;
            BdCommit();
        }
        var span = r.Span;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X * 0.58f);
        if (ImGui.SliderInt("Storeys tall##bdrs"u8, ref span, 1, Math.Max(1, _bd.Storeys.Count - r.Storey), "%d"u8))
        {
            r.Span = span;
            BdChanged();
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
            BdCommit();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("A hall or a shaft runs up through the storeys over it, with no floor between."u8);
        ImGui.Spacing();
        ImGui.TextColored(ThDim, "ITS WALLS"u8);
        BdWallSpec(r.Walls, "bdr");
        if (r.Sides.Count > 0)
            ImGuiSafe.TextColored(ThDim, $"{r.Sides.Count} of its walls are set on their own.");
        ImGui.Spacing();
        ImGui.TextColored(ThDim, "ITS ROOF"u8);
        ImGui.TextColored(ThDim, "Where nothing stands on it."u8);
        if (BdCombo("Roof##bdrr", r.Roof, BdRoom.Roofs, out var roof))
        {
            r.Roof = roof;
            BdCommit();
        }
        var rt = r.RoofThick;
        BdSlider("Slab##bdrt2", ref rt, Storey.MinSlab, Storey.MaxSlab, 0.05, "%.2f m");
        r.RoofThick = rt;
        if (r.Roof is "Mono-pitch" or "Gable")
        {
            var p = r.Pitch;
            BdSlider("Pitch##bdrp", ref p, BdRoom.MinPitch, BdRoom.MaxPitch, 1, "%.0f deg");
            r.Pitch = p;
        }
        if (r.Roof != "Flat")
        {
            var o = r.Overhang;
            BdSlider("Overhang##bdro", ref o, 0, BdRoom.MaxOverhang, 0.05, "%.2f m", "How far the roof runs out past the walls.");
            r.Overhang = o;
        }
        BdDeleteButton();
    }

    private void BdDelete()
    {
        switch (_bdSel)
        {
            case "room" or "wall":
                _bd.Rooms.RemoveAll(r => r.Id == _bdSelId);
                _bd.Doors.RemoveAll(x => x.Room == _bdSelId);
                _bd.Rings.RemoveAll(x => x.Room == _bdSelId);
                break;
            case "solid": _bd.Solids.RemoveAll(s => s.Id == _bdSelId); break;
            case "door": _bd.Doors.RemoveAll(x => x.Id == _bdSelId); break;
            case "ring": _bd.Rings.RemoveAll(x => x.Id == _bdSelId); break;
            case "riser": _bd.Risers.RemoveAll(x => x.Id == _bdSelId); break;
            default: return;
        }
        _bdSel = null;
        BdCommit();
    }

    /// <summary>The screen's keys (not while a field takes text; Esc is Program's: <see cref="BuildingDesignerEscape"/>).</summary>
    private bool BdKeys()
    {
        var io = ImGui.GetIO();
        if (io.WantTextInput || ImGui.IsPopupOpen(""u8, ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel))
            return false;
        var ctrl = io.KeyCtrl || io.KeySuper;
        if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Z, false))
            BdUndo(io.KeyShift);
        else if (ctrl && ImGui.IsKeyPressed(ImGuiKey.Y, false))
            BdUndo(true);
        if (ctrl)
            return false;
        if (ImGui.IsKeyPressed(ImGuiKey.Delete, false) || ImGui.IsKeyPressed(ImGuiKey.Backspace, false))
            BdDelete();
        foreach (var (tool, _, key, _) in BdTools)
            if (ImGui.IsKeyPressed(Enum.Parse<ImGuiKey>(key), false))
                _bdTool = tool;
        if (ImGui.IsKeyPressed(ImGuiKey.F, false))
            _bdFramePending = true;
        if (_bdSel == "riser" && _bdTool == BdTool.Select && ImGui.IsKeyPressed(ImGuiKey.R, false) && _bd.Riser(_bdSelId) is { } k)
        {
            k.Dir = (k.Dir + 1) % 4;
            _bdTool = BdTool.Select;
            BdCommit();
        }
        if (ImGui.IsKeyPressed(ImGuiKey.PageUp, false))
            _bdStorey = Math.Min(_bd.Storeys.Count - 1, _bdStorey + 1);
        if (ImGui.IsKeyPressed(ImGuiKey.PageDown, false))
            _bdStorey = Math.Max(0, _bdStorey - 1);
        return false;
    }

    /// <summary>Esc (Program's key callback): puts down the drag, then the tool, then the pick, then shuts the designer.</summary>
    public void BuildingDesignerEscape()
    {
        if (ImGui.GetIO().WantTextInput)
            return;
        if (_bdDrag != null)
            BdDragCancel();
        else if (_bdTool != BdTool.Select)
            _bdTool = BdTool.Select;
        else if (_bdSel != null)
            _bdSel = null;
        else
            CloseBuildingDesigner();
    }

    // ---------- tool runs (--sd-do "page building; bstart NAME; bstorey N; btool NAME; bcut on|off|auto; bview YAW PITCH DIST")

    public void BuildingDesignerTestStart(string name)
    {
        BuildingDesignStore.ReadOnly = true;
        BdReplace(DesignBuildings.Start(name));
        BdRefresh();
    }

    public void BuildingDesignerTestStorey(int k) => _bdStorey = Math.Clamp(k, 0, _bd.Storeys.Count - 1);

    public void BuildingDesignerTestTool(string name)
    {
        // (a tool by its name, "doorway" still the Opening tool; "opening KIND" picks what it cuts)
        var words = name.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
            return;
        if (words[0].Equals("doorway", StringComparison.OrdinalIgnoreCase) || words[0].Equals("opening", StringComparison.OrdinalIgnoreCase))
        {
            _bdTool = BdTool.Door;
            if (words.Length > 1 && BdDoor.Kinds.FirstOrDefault(k => k.Equals(words[1], StringComparison.OrdinalIgnoreCase)) is { } kind)
                _bdOpenKind = kind;
            BdChanged();
            return;
        }
        foreach (var (tool, n, _, _) in BdTools)
            if (n.Equals(name, StringComparison.OrdinalIgnoreCase) || (tool == BdTool.Ring && words[0].Equals("ring", StringComparison.OrdinalIgnoreCase)))
            {
                _bdTool = tool;
                BdChanged();
                return;
            }
        Console.WriteLine($"[building designer] tool run: no tool \"{name}\" (select, room, solid, opening [KIND], stair, ladder, ring)");
    }

    public void BuildingDesignerTestCut(string how)
    {
        _bdCut = how switch { "on" => 1, "off" => 2, _ => 0 };
        BdChanged();
    }

    public void BuildingDesignerTestPick(string kind, int id) => BdSelect(kind, id);

    public void BuildingDesignerTestView(float yaw, float pitch, float dist, Vector3? at = null)
    {
        _bdFramePending = true;
        _bdTestView = (yaw, pitch, dist, at);
    }
}
