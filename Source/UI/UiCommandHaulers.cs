using Brutal.ImGuiApi;
using Brutal.Numerics;
using CallOfSlop.Space;

namespace CallOfSlop;

/// <summary>
/// The station haulers out on a leg as records, on the command view's logistics layer (docs/space/COMMAND.md "The logistics layer"; 2026-11-29,
/// finishing trial 9). A record has no body, so each is drawn from <see cref="Game.HaulTraffic"/>: a small diamond in its power's colour on a faint
/// line between its two stations (a station body in this world, else its planet), at the share of the leg it has flown, and the one under the mouse
/// names its power, its destination and the minutes left. Two ends at one far planet put it on a small circle round that planet. A ship that came in
/// as a body is drawn as a craft (UiCommandShip.cs), not here. Off with the layer: one bool check a frame.
/// </summary>
public sealed partial class Ui
{
    private CmdLabel _cmdHaulLabel;

    private void CmdHaulers(ImDrawListPtr dl, Game g, SpaceSession s, float fade)
    {
        if (!CommandLinksOn || g.HaulTraffic.Count == 0)
            return;
        var v = g.HaulTraffic;
        var sys = s.System;
        var mouse = ImGui.GetMousePos();
        var (hover, hoverD) = (-1, 12 * _scale * 12 * _scale);
        var hoverAt = default(float2);
        var h = 3.5f * _scale;
        for (var i = 0; i < v.Count; i++)
        {
            ref var leg = ref v.Legs[i];
            if (!CmdHaulEnd(g, sys, leg.From, out var a) || !CmdHaulEnd(g, sys, leg.To, out var b))
                continue;
            var share = g.HaulTrafficShare(i);
            var col = CmdPowerColour(leg.Power);
            float2 at;
            if (CmdD2(a, b) < 16 * _scale * _scale)
            {
                // (both ends round one planet out of this world: on a small circle round it, going round as the leg goes)
                var ang = share * MathF.PI + i * 0.7f;
                at = a + new float2(MathF.Cos(ang), MathF.Sin(ang)) * (20 * _scale + i % 4 * 5 * _scale);
            }
            else
            {
                at = a + (b - a) * share;
                CmdLine(dl, at, b, col, 0.18f * fade);
            }
            if (!CmdOn(at, 20))
                continue;
            var c = Hud.Colour(col, 0.85f * fade);
            ImDrawListExtensions.AddQuadFilled(dl, at + new float2(0, -h), at + new float2(h, 0), at + new float2(0, h), at + new float2(-h, 0), c);
            var d = CmdD2(at, mouse);
            if (d < hoverD)
                (hover, hoverD, hoverAt) = (i, d, at);
        }
        if (hover < 0)
            return;
        ref var hl = ref v.Legs[hover];
        var left = Math.Max(0, (hl.Left - (long)(int)(g.ServerTick - v.Tick)) / (60 * World.TickRate));
        if (_cmdHaulLabel.Stale(hover | (long)hl.To << 8 | (long)hl.Power << 16 | left << 24 | (long)(v.Version & 0xffff) << 48))
            _cmdHaulLabel.Text = $"{CmdPowerTag(hl.Power)} HAULER  TO {StationMarkets.All[hl.To].Name.ToUpperInvariant()}  {(left > 0 ? $"{left} MIN" : "ARRIVING")}";
        CmdText(dl, hoverAt + new float2(h + 6 * _scale, -6 * _scale), 10, CmdPowerColour(hl.Power), 0.95f * fade, _cmdHaulLabel.Text!);
    }

    private static float CmdD2(float2 a, float2 b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    /// <summary>Where station <paramref name="def"/> is on the map: its body in this world, else its planet. False: neither is known here.</summary>
    private bool CmdHaulEnd(Game g, StarSystem sys, int def, out float2 at)
    {
        foreach (var m in g.StationMarketsHere.Values)
            if (m.Def == def && g.Constructs.Get(m.Body) is { } c && g.NavState(c, _cvTime, out var p, out _))
            {
                at = CmdP(p);
                return true;
            }
        var b = def < StationMarkets.All.Length ? sys.IndexOf(StationMarkets.All[def].Planet) : -1;
        at = b >= 0 ? CmdP(sys.PositionOf(b, _cvTime)) : default;
        return b >= 0;
    }
}
