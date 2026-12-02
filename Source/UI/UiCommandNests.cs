using Brutal.ImGuiApi;
using Brutal.Numerics;
using CallOfSlop.Space;

namespace CallOfSlop;

/// <summary>
/// The wild nests this PC has seen, on the command view (thread F of the Tangle wilds, docs/sandbox/WILDS.md "Signs and loot"): a red
/// diamond on the ground where a live nest's structure stood when it was last in sight, a grey one where it was destroyed, named while
/// the view is close enough to tell them apart (under 8 km up the screen). Only the near side of the world: a mark whose ground faces
/// away from the view is hidden. From <see cref="Game.NestsSeen"/>; nothing when none was seen.
/// </summary>
public sealed partial class Ui
{
    /// <summary>Marks are drawn while the view spans less than this (m up the screen), named under <see cref="CmdNestNamed"/>.</summary>
    private const double CmdNestShown = 60000, CmdNestNamed = 8000;

    private void CmdNests(ImDrawListPtr dl, Game g, float fade)
    {
        var seen = g.NestsSeen;
        if (seen.Length == 0 || _cmdSpan > CmdNestShown || World.Map.Planetoid is not { } pl)
            return;
        var h = 4.5f * _scale;
        var named = _cmdSpan < CmdNestNamed;
        foreach (ref readonly var n in seen)
        {
            var up = n.At - pl.Center;
            var p = _cvPose.ToEcliptic(Vec3d.From(n.At));
            var faces = _cvPose.ToEcliptic(Vec3d.From(n.At + up * (1f / up.Length()))) - p; // (the ground's up there, in the view's space)
            if (Vec3d.Dot(faces, _cvDir) > 0)
                continue; // (the far side of the world)
            var at = CmdP(p);
            if (!float.IsFinite(at.X + at.Y))
                continue;
            var col = n.Dead ? CmdDim : CmdRed;
            ImDrawListExtensions.AddQuadFilled(dl, at + new float2(0, -h), at + new float2(h, 0), at + new float2(0, h), at + new float2(-h, 0), Hud.Colour(col, (n.Dead ? 0.6f : 0.9f) * fade));
            if (named)
                CmdText(dl, at + new float2(h + 4 * _scale, -6 * _scale), 10.5f, col, 0.85f * fade, n.Label);
        }
    }
}
