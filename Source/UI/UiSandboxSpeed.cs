using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The inventory's Speed panel (creative Sandbox, on the host): a small window to the right of the Inventory that sets the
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

    /// <summary>The panel's width, which the Inventory leaves free on its right.</summary>
    private float SbSpeedWidth => 150 * _scale;

    /// <summary>Draws the panel with its top left at <paramref name="pos"/> and the Inventory's height.</summary>
    private void SbDrawSpeed(Game game, float2 pos, float h)
    {
        ImGui.SetNextWindowPos(pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(new float2(SbSpeedWidth, MathF.Min(h, 230 * _scale)), ImGuiCond.Always);
        ImGui.PushFont(FontHead, 20);
        var shown = ImGui.Begin("Speed###sbspeed"u8, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize);
        ImGui.PopFont();
        if (shown)
        {
            ImGui.TextColored(Dim, "Game speed"u8);
            var allowed = game.TimeScaleAllowed;
            for (var k = 0; k < Game.TimeScales.Length; k++)
            {
                if (ImGui.RadioButton(SpeedLabels[k], game.TimeScaleWanted == Game.TimeScales[k]))
                    game.TimeScaleWanted = Game.TimeScales[k];
            }
            ImGui.Spacing();
            if (!allowed)
                ImGui.TextWrapped("1x while someone else is in the game."u8);
            else if (game.TimeScale > 1)
            {
                var key = (int)MathF.Round(game.TimeScaleReached * 10);
                if (key != _speedReachedKey)
                {
                    _speedReachedKey = key;
                    _speedReachedText = $"Reached {key / 10f:0.0}x";
                }
                ImGuiSafe.TextColored(game.TimeScaleReached < game.TimeScale * 0.9f ? new float4(1f, 0.7f, 0.3f, 1f) : Dim, _speedReachedText);
            }
        }
        ImGui.End();
    }
}
