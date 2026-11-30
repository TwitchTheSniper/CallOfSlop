using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The inventory's game speed (creative Sandbox, on the host): joined buttons at the right of the Inventory's header row that set the
/// game speed, 1x, 2x, 4x or 8x (<see cref="Game.TimeScaleWanted"/>, GameTimeScale.cs), and shows the speed the game
/// reaches. A debug aid for watching factories run.
/// </summary>
public sealed partial class Ui
{
    private static readonly string[] SpeedLabels = Game.TimeScales.Select(n => $"{n}x##sbspeed{n}").ToArray();
    private string _speedReachedText = "";
    private int _speedReachedKey = -1;

    /// <summary>Is the Speed panel drawn beside the Inventory in this game?</summary>
    private static bool SbSpeedShown(Game game) => game.IsServer && game.NoclipCreative;

    private static readonly string[] SpeedTip = ["1x while someone else is in the game."];

    /// <summary>The game speed as a row of joined buttons at the right end of the Inventory's header row (was its own window).</summary>
    private void SbDrawSpeed(Game game)
    {
        var bw = SegmentedWidth(SpeedLabels);
        var lw = ImGui.CalcTextSize("Speed").X + ImGui.GetStyle().ItemSpacing.X;
        ImGui.SameLine();
        var room = ImGui.GetContentRegionAvail().X - bw - lw;
        if (room > 0)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + room); // (to the row's right end)
        var allowed = game.TimeScaleAllowed;
        string? reached = null;
        if (allowed && game.TimeScale > 1)
        {
            var key = (int)MathF.Round(game.TimeScaleReached * 10);
            if (key != _speedReachedKey)
            {
                _speedReachedKey = key;
                _speedReachedText = $"Reached {key / 10f:0.0}x";
            }
            reached = _speedReachedText;
        }
        var slow = reached != null && game.TimeScaleReached < game.TimeScale * 0.9f;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(slow ? ThWarn : Dim, "Speed"u8); // (amber-yellow while the game can't keep up)
        if (ImGui.IsItemHovered() && (reached != null || !allowed))
            ImGuiSafe.SetTooltip(reached ?? SpeedTip[0]);
        ImGui.SameLine();
        ImGui.BeginDisabled(!allowed);
        var on = Array.IndexOf(Game.TimeScales, game.TimeScaleWanted);
        if (Segmented(SpeedLabels, on) is var k and >= 0)
            game.TimeScaleWanted = Game.TimeScales[k];
        ImGui.EndDisabled();
    }
}
