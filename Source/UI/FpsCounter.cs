using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// A small, dim fps readout in the top-right corner (Settings > Video: "Show FPS counter", on by default).
/// Averaged over half a second so the number is readable; drawn on the foreground list so it sits over everything.
/// </summary>
public static class FpsCounter
{
    private static double _windowStart = -1, _lastShown;
    private static int _frames;
    private static readonly char[] Text = new char[24]; // reused: no string twice a second
    private static int _textLength;
    private static int _drawnFrame = -1;
    private static float _width;

    /// <summary>How much of the screen's top right the counter takes this frame (0 when it isn't drawn), so a bar can keep clear of it.</summary>
    public static float Width => _drawnFrame == ImGui.GetFrameCount() ? _width : 0;

    public static void Draw(double now)
    {
        _frames++;
        if (_windowStart < 0)
            _windowStart = now;
        var span = now - _windowStart;
        if (span >= 0.5)
        {
            _lastShown = _frames / span;
            Text.AsSpan().TryWrite($"{_lastShown:0} fps", out _textLength);
            _frames = 0;
            _windowStart = now;
        }
        if (_textLength == 0)
            return;
        var text = Text.AsSpan(0, _textLength);
        var size = ImGui.GetIO().DisplaySize;
        var textSize = ImGui.CalcTextSize(text);
        var pos = new float2(size.X - textSize.X - 8, 4);
        _drawnFrame = ImGui.GetFrameCount();
        _width = textSize.X + 16;
        var dl = ImGui.GetForegroundDrawList();
        dl.AddText(pos + new float2(1, 1), new ImColor8(0, 0, 0, 140), text);
        dl.AddText(pos, new ImColor8(200, 205, 210, 170), text);
    }
}
