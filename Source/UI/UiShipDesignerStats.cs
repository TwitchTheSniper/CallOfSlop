using System.Text.Json;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CallOfSlop.Space;

namespace CallOfSlop;

/// <summary>
/// The Ship Designer's numbers (Karl, 2026-11-30: "ship stats in the ship designer here? Mass, Takeoff capacity, etc."), as one strip at
/// the yard's foot (Sean, 2026-12-04, UI review step 2 F: a stats card in the view and a Ship table in the right panel said the same
/// things twice). The strip carries Mass, Take-off, Ahead, Crew, Hold and length x beam x height; hovering it, or a click to keep it
/// open, shows the full list above it: the scene's <c>"flight"</c> lines (ShipDesigner/DesignStats.cs, the same the web page shows),
/// each with its meaning, and the ship's sizes and counts.
/// </summary>
public sealed partial class Ui
{
    private bool _statsPinned, _statsListHovered;

    /// <summary>The full list is up this frame (the mode tip hides while it is).</summary>
    private bool _statsListShown;
    private (string K, string V, string Tip, string Level)[] _sdStats = [];

    private static bool _sdWorldsSet;

    /// <summary>
    /// The worlds the take-off line judges by, from the game's own Survival system (Frostreach's bodies with a map, each its surface pull):
    /// the web page has the same list built in (DesignStats.Worlds), this keeps the game's exact if the system file changes.
    /// </summary>
    private static void StatsWorlds()
    {
        if (_sdWorldsSet)
            return;
        _sdWorldsSet = true;
        var sys = StarSystems.All.Select(e => e.System).FirstOrDefault(s => s.File == "Frostreach.json");
        if (sys is null)
        {
            Console.WriteLine("[designer] no Frostreach system: the stats' take-off line keeps its built-in worlds");
            return;
        }
        ShipDesigner.DesignStats.SetWorlds(sys.Bodies.Where(b => b.Map is not null).Select(b => (b.Name, b.SurfaceGravity)));
    }

    /// <summary>The stats lines of a new scene, taken once (the draw reads these, not the JSON, each frame).</summary>
    private void StatsTake(JsonElement scene)
    {
        var f = Get(scene, "flight");
        _sdStats = [.. Arr(f, "lines").Select(l => (Str(l, "k"), One(Str(l, "v")), Str(l, "tip"), Str(l, "level")))];
    }

    /// <summary>The strip shows in the 3D views (not Plan, a room alone or Slice), where it covers no deck.</summary>
    private bool StatsStripShown => _sdLoaded && !Plan && _roomView == null && _sdMode != "slice" && _sdStats.Length > 0;

    /// <summary>The strip's height (0 when it isn't shown): the mode tip sits above it.</summary>
    private float StatsStripH => StatsStripShown ? 26 * _scale : 0;

    /// <summary>"1 seats" as "1 seat" (the library's lines count without a singular).</summary>
    private static string One(string v) => System.Text.RegularExpressions.Regex.Replace(v, @"(?<![\d.])1 (seat|bunk|helm|gunner|store|drive)s\b", "1 $1");

    private (string K, string V, string Tip, string Level) StatLine(string k) => _sdStats.FirstOrDefault(x => x.K == k);

    /// <summary>The ship's sizes and counts (once the right panel's Ship table), for the full list.</summary>
    private (string V, string K)[] ShipCells()
    {
        var st = Get(S, "stats");
        return new[] { ($"{Fmt(D(st, "length"))} m", "Length"), ($"{Fmt(D(st, "beam"))} m", "Beam"), ($"{Fmt(D(st, "height"))} m", "Height"), ($"{Fmt(D(st, "floor"))} m2", "Floor"),
            ($"{Fmt(D(st, "hold"))} m3", "Cargo hold"), ($"{I(st, "bunks")}", "Bunks"), ($"{I(st, "rooms")}{(I(st, "podRooms") > 0 ? $" ({I(st, "podRooms")} in pods)" : "")}", "Rooms") }
            .Concat(I(st, "podRooms") > 0 ? [($"{Fmt(D(st, "podFloor"))} m2", "Pod floor")] : [])
            .Concat(I(st, "passages") > 0 ? [($"{I(st, "passages")}", "Passages")] : [])
            .Append(($"{I(st, "pieces")}", "Pieces")).ToArray();
    }

    /// <summary>The strip along the yard's foot, and the full list over it while it is hovered or pinned.</summary>
    private void StatsStrip(ImDrawListPtr dl, float2 min, float2 max)
    {
        if (!StatsStripShown)
        {
            _statsPinned = _statsListHovered = false; // (a list out of sight neither holds clicks nor eats an Esc)
            return;
        }
        var h = StatsStripH;
        var s0 = new float2(min.X, max.Y - h);
        var s1 = max;
        ImDrawListExtensions.AddRectFilled(dl, in s0, in s1, Sd8(ThGlass), 0, default);
        var l1 = new float2(s1.X, s0.Y);
        ImDrawListExtensions.AddLine(dl, in s0, in l1, Sd8(ThLine), 1);
        var st = Get(S, "stats");
        string First(string v) => v.Split(',')[0].Trim();
        var items = new List<(string K, string V, string Level)>();
        void Add(string label, string key, bool first = true)
        {
            var l = StatLine(key);
            if (l.K != null)
                items.Add((label, first ? First(l.V) : l.V, l.Level));
        }
        Add("MASS", "Mass");
        Add("TAKE-OFF", "Takeoff");
        Add("AHEAD", "Ahead");
        Add("CREW", "Crew");
        items.Add(("HOLD", $"{Fmt(D(st, "hold"))} m3", ""));
        items.Add(("", $"{Fmt(D(st, "length"))} x {Fmt(D(st, "beam"))} x {Fmt(D(st, "height"))} m", ""));
        var x = s0.X + 12 * _scale;
        var y = s0.Y + (h - ImGui.GetTextLineHeight()) * 0.5f;
        ImGui.PushFont(FontMono, 12);
        foreach (var (k, v, level) in items)
        {
            var kw = k.Length > 0 ? ImGui.CalcTextSize(k).X + 6 * _scale : 0;
            var vw = ImGui.CalcTextSize(v).X;
            if (x + kw + vw > s1.X - 10 * _scale)
                break; // (a narrow yard: the rest stay in the full list)
            if (k.Length > 0)
            {
                var kp = new float2(x, y);
                ImDrawListExtensions.AddText(dl, in kp, Sd8(ThDim), k);
            }
            var vp = new float2(x + kw, y);
            ImDrawListExtensions.AddText(dl, in vp, Sd8(level switch { "ok" => ThGood, "bad" => ThBad, _ => ThText }), v);
            x += kw + vw + 18 * _scale;
        }
        ImGui.PopFont();
        // An item over the strip, so a click on it neither picks nor turns the view behind it; a click keeps the list open.
        var back = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(s0);
        if (ImGui.InvisibleButton("##sdstatsstrip"u8, s1 - s0))
            _statsPinned = !_statsPinned;
        var hot = ImGui.IsItemHovered();
        ImGui.SetCursorScreenPos(back);
        if (hot)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (!hot && !_statsPinned && !_statsListHovered)
            return;
        _statsListShown = true;
        ImGui.SetNextWindowPos(new float2(s0.X + 6 * _scale, s0.Y - 4 * _scale), ImGuiCond.Always, new float2(0, 1));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, ThGlass with { W = 0.95f });
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new float2(10 * _scale, 8 * _scale));
        var open = ImGui.Begin("##sdstatslist"u8, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor();
        if (open)
        {
            _statsListHovered = ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
            ImGui.PushFont(FontHead, 16);
            ImGuiSafe.TextColored(ThDim, "SHIP");
            ImGui.PopFont();
            // Two columns (Fable's note on step 2: one ran 19 lines tall over the ship): what it does on the left, its sizes on the right.
            if (ImGui.BeginTable("##sdstatsfull"u8, 4, ImGuiTableFlags.None))
            {
                ImGui.TableSetupColumn("k"u8, ImGuiTableColumnFlags.WidthFixed, 74 * _scale);
                ImGui.TableSetupColumn("v"u8, ImGuiTableColumnFlags.WidthFixed, 250 * _scale);
                ImGui.TableSetupColumn("k2"u8, ImGuiTableColumnFlags.WidthFixed, 80 * _scale);
                ImGui.TableSetupColumn("v2"u8, ImGuiTableColumnFlags.WidthFixed, 110 * _scale);
                var cells = ShipCells();
                for (var i = 0; i < Math.Max(_sdStats.Length, cells.Length); i++)
                {
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    if (i < _sdStats.Length)
                    {
                        var (k, v, tip, level) = _sdStats[i];
                        ImGuiSafe.TextColored(ThDim, k);
                        ImGui.TableNextColumn();
                        ImGuiSafe.TextColored(level switch { "ok" => ThGood, "bad" => ThBad, _ => ThText }, v);
                        if (tip.Length > 0 && ImGui.IsItemHovered())
                            ImGuiSafe.WrappedTooltip(tip, 420 * _scale);
                    }
                    else
                        ImGui.TableNextColumn();
                    ImGui.TableNextColumn();
                    if (i < cells.Length)
                    {
                        ImGuiSafe.TextColored(ThDim, cells[i].K);
                        ImGui.TableNextColumn();
                        ImGui.Text(cells[i].V);
                    }
                    else
                        ImGui.TableNextColumn();
                }
                ImGui.EndTable();
            }
            ImGuiSafe.TextColored(ThDim, _statsPinned ? "Click the strip to close." : "Click the strip to keep this open.");
        }
        else
            _statsListHovered = false;
        ImGui.End();
    }
}
