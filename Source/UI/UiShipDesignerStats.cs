using System.Text.Json;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using CallOfSlop.Space;

namespace CallOfSlop;

/// <summary>
/// The Ship Designer's stats in the 3D view (Karl, 2026-11-30: "ship stats in the ship designer here? Mass, Takeoff capacity, etc."): a card
/// in the yard's top left corner, under the view toggles, with the lines the scene's <c>"flight"</c> carries (ShipDesigner/DesignStats.cs,
/// the same the web page shows): mass, take-off, lift, thrust each way, crew, air, cargo. Each line's meaning is its hover; the
/// "Stats" toggle hides it.
/// </summary>
public sealed partial class Ui
{
    private bool _vStats; // (hidden until the player asks: Sean, 2026-11-30, "a toggleable thing you can view"; the HUD stays quiet)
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
        _sdStats = [.. Arr(f, "lines").Select(l => (Str(l, "k"), Str(l, "v"), Str(l, "tip"), Str(l, "level")))];
    }

    /// <summary>The card, at <paramref name="at"/> (the yard's top left under its toggles); its hovered line's meaning as a tooltip.</summary>
    private void StatsCard(ImDrawListPtr dl, float2 at, float2 yardMax)
    {
        if (!_vStats || _sdStats.Length == 0 || Plan || _sdMode == "slice")
            return;
        var lh = ImGui.GetTextLineHeight() + 2 * _scale;
        var pad = 8 * _scale;
        var keyW = 0f;
        var valW = 0f;
        foreach (var (k, v, _, _) in _sdStats)
        {
            keyW = MathF.Max(keyW, ImGui.CalcTextSize(k).X);
            valW = MathF.Max(valW, ImGui.CalcTextSize(v).X);
        }
        var gap = 12 * _scale;
        var width = MathF.Min(pad * 2 + keyW + gap + valW, yardMax.X - at.X - 10 * _scale);
        var c0 = at;
        var c1 = new float2(at.X + width, at.Y + pad * 2 + lh * _sdStats.Length);
        if (c1.Y > yardMax.Y - 40 * _scale)
            return; // (a short yard: the card would cover the tips)
        ImDrawListExtensions.AddRectFilled(dl, in c0, in c1, new ImColor8(14, 19, 23, 200), 4 * _scale, default);
        var mouse = ImGui.GetIO().MousePos;
        var hover = -1;
        for (var i = 0; i < _sdStats.Length; i++)
        {
            var (k, v, _, level) = _sdStats[i];
            var kp = new float2(at.X + pad, at.Y + pad + i * lh);
            var vp = new float2(kp.X + keyW + gap, kp.Y);
            ImDrawListExtensions.AddText(dl, in kp, new ImColor8(140, 156, 166, 255), k);
            var col = level switch { "ok" => Hex8(0x5cd07a), "bad" => Hex8(0xff8a6a), _ => new ImColor8(232, 238, 242, 255) };
            ImDrawListExtensions.AddText(dl, in vp, col, v);
            if (mouse.X >= c0.X && mouse.X < c1.X && mouse.Y >= kp.Y && mouse.Y < kp.Y + lh)
                hover = i;
        }
        // An item over the card, so a click on it neither picks nor turns the view behind it.
        ImGui.SetCursorScreenPos(c0);
        ImGui.InvisibleButton("##sdstats"u8, c1 - c0);
        if (hover >= 0 && ImGui.IsItemHovered() && _sdStats[hover].Tip.Length > 0)
            ImGuiSafe.WrappedTooltip(_sdStats[hover].Tip, 420 * _scale);
    }
}
