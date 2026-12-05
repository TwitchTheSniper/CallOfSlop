using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The locator's bearing (survival start brief L, GameLocator.cs): one quiet mark near the top of the screen, a small amber
/// chevron over the way to go with the mark's name and how far under it. It slides along the top as you turn, sits at the
/// edge pointing round when the way is off the screen, and fades in a little as you near it. Nothing else: Sean wants the HUD quiet.
/// Background draw list, under the HUD windows. It allocates only when the distance it shows changes (a 10 m step).
/// </summary>
public static class LocatorHud
{
    private static readonly Vector3 Amber = new(1f, 0.78f, 0.38f);
    private static string _text = "", _label = "";
    private static int _shownMetres = -1;

    public static void Draw(Game game, float scale)
    {
        var cam = Hud.Camera;
        if (!game.LocatorOn || !cam.Valid || game.Local is not { Alive: true } || !Hud.CanDraw())
            return;
        var eye = cam.Eye;
        var to = game.LocatorAt - eye;
        var dist = to.Length();
        if (!(dist > 1f))
            return;
        var up = GravityFrames.UpAt(eye);
        var flat = to - up * Vector3.Dot(to, up);
        var fwd = cam.Forward - up * Vector3.Dot(cam.Forward, up);
        if (flat.LengthSquared() < 1e-4f || fwd.LengthSquared() < 1e-6f)
            return;
        flat = Vector3.Normalize(flat);
        fwd = Vector3.Normalize(fwd);
        var side = Vector3.Dot(Vector3.Cross(fwd, flat), up); // (positive: the way is to the left)
        var turn = MathF.Atan2(side, Vector3.Dot(fwd, flat));

        var vp = ImGui.GetMainViewport();
        float2 org = vp.WorkPos, area = vp.WorkSize;
        var margin = 40f * scale;
        // Where the way meets the screen: a point well out along it at eye height, projected; at the edge when it is off the screen.
        float x;
        var onScreen = Hud.Project(cam.ViewProj, eye + flat * 1000f, area.X, area.Y, out var s, out _) && s.X >= margin && s.X <= area.X - margin;
        if (onScreen)
            x = s.X;
        else
            x = turn > 0 ? margin : area.X - margin;
        var y = MathF.Round(area.Y * 0.07f);
        var alpha = onScreen ? 0.75f : 0.55f;
        var dl = ImGui.GetBackgroundDrawList();
        var c = new float2(org.X + x, org.Y + y);
        var r = 6f * scale;
        var col = Hud.Colour(Amber, alpha);
        var shade = Hud.Colour(Vector3.Zero, alpha * 0.6f);
        if (onScreen) // (a chevron pointing down at the way)
        {
            ImDrawListExtensions.AddTriangleFilled(dl, c + new float2(-r, -r * 0.6f + 1), c + new float2(r, -r * 0.6f + 1), c + new float2(0, r * 0.7f + 1), shade);
            ImDrawListExtensions.AddTriangleFilled(dl, c + new float2(-r, -r * 0.6f), c + new float2(r, -r * 0.6f), c + new float2(0, r * 0.7f), col);
        }
        else // (at the edge: pointing round to it)
        {
            var d = turn > 0 ? -1f : 1f;
            ImDrawListExtensions.AddTriangleFilled(dl, c + new float2(-d * r * 0.6f + 1, -r + 1), c + new float2(-d * r * 0.6f + 1, r + 1), c + new float2(d * r * 0.8f + 1, 1), shade);
            ImDrawListExtensions.AddTriangleFilled(dl, c + new float2(-d * r * 0.6f, -r), c + new float2(-d * r * 0.6f, r), c + new float2(d * r * 0.8f, 0), col);
        }
        var metres = dist >= 1000f ? (int)MathF.Round(dist / 100f) * 100 : (int)MathF.Round(dist / 10f) * 10;
        if (metres != _shownMetres || !ReferenceEquals(_label, game.LocatorLabel))
        {
            _shownMetres = metres;
            _label = game.LocatorLabel;
            _text = metres >= 1000 ? $"{_label}  {metres / 1000f:0.0} km" : $"{_label}  {metres} m";
        }
        var size = 13f * scale;
        var w = Hud.TextWidth(_text, size);
        var tx = Math.Clamp(x - w * 0.5f, 4f, area.X - w - 4f);
        Hud.ShadowText(dl, new float2(org.X + tx, org.Y + y + r * 1.2f), size, _text, Amber, alpha * 0.9f);
    }
}
