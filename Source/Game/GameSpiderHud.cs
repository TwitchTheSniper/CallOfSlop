using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// What the Spider's own HUD plate shows (UiShellPanel.cs draws it over the shell panel, bottom left; docs/sandbox/design/four-concepts/neon/05):
/// its kit (cutter and power), its grip against the pull it feels on the face under its feet, its cutter's heat while it cuts, and its own
/// keys as bound. Read on this PC every frame from its own state (the cling's felt pull, the cut records everyone has): nothing is sent.
/// Strings are made again only when what they show changes, so a steady frame allocates nothing.
/// </summary>
public sealed partial class Game
{
    /// <summary>Is this PC's player wearing a Spider shell (its own keys are live: Keybinds' Spider context)?</summary>
    public bool SpiderWorn => SandboxOn && Local is { Alive: true, InShell: true } me && ShellFrames.RigOf(me.ShellFrame) == ShellRig.Spider;

    /// <summary>One frame of the Spider plate: its lines, and its bars from 0 to 1 (Grip: the pull off the face over the grip; Heat: -1 when not cutting).</summary>
    public struct SpiderHudView
    {
        public string Kit, GripText, HeatText, Keys;
        public float Grip, Heat;
        public bool Torn;
    }

    private SbText _shKit, _shGrip, _shHeat, _shKeys;

    /// <summary>The Spider plate as it stands this frame, or false when no Spider is worn (its keys from <paramref name="settings"/>' binds).</summary>
    public bool SpiderHud(out SpiderHudView v, Settings settings)
    {
        v = default;
        if (!SpiderWorn || Local is not { } me)
            return false;
        var mods = ShellFrames.Worn(me).Modules;
        var back = mods[1];
        var power = mods[ShellFrames.PowerSlot];
        if (_shKit.Stale((back?.GetHashCode() ?? 0) * 31L + (power?.GetHashCode() ?? 0)))
            _shKit.Text = $"{(back?.Kind == ShellModuleKind.Punch ? "PUNCH RAM" : back?.Kind == ShellModuleKind.Laser ? "CUTTER LASER" : "NO CUTTER")}  +  {(power?.Kind == ShellModuleKind.Engine ? "RC ENGINE" : power?.Kind == ShellModuleKind.Battery ? "BATTERY" : "NO POWER")}";
        v.Kit = _shKit.Text;

        // Grip: what holds it (the face under its feet, less 15% a lost leg) against the pull off that face (the felt pull, the segment's frame).
        var s = me.Sim;
        var torn = (s.Cling & ConstructRide.ClingTorn) != 0;
        var cls = -1;
        if (s.RideBody != 0 && Constructs.Get(s.RideBody) is { } c && me.RenderHitUp is var upW && upW != Vector3.Zero)
        {
            var at = me.RenderPosition + upW * 0.05f;
            if (Constructs.Raycast(at, -upW, 0.2f, out var hit, only: c) && hit.Part < c.PartCount)
                cls = ConstructRide.SurfaceClass(c.DefOf(hit.Part));
        }
        var legs = ConstructRide.LegsLost(s);
        var grip = cls < 0 ? 0f : ConstructRide.GripOf(cls) * (1f - 0.15f * legs);
        var up = s.RideUp != Vector3.Zero ? Vector3.Normalize(s.RideUp) : Vector3.UnitY;
        var pull = s.RideFeltOn ? s.RideFelt : -up * ShipGravity.G;
        var away = MathF.Max(0f, Vector3.Dot(pull, up)) / ShipGravity.G; // (g pulling it off the face; 0 on a floor)
        v.Grip = grip > 0 ? Math.Clamp(away / grip, 0f, 1f) : 0f;
        v.Torn = torn;
        var gk = torn ? -1L : cls < 0 ? -2L : cls * 1_000_000L + (long)(grip * 10) * 1000 + (long)(away * 10) + legs * 100_000_000L;
        if (_shGrip.Stale(gk))
            _shGrip.Text = torn ? "GRIP  TORN OFF: drawn back to a face within 2.5 m"
                : cls < 0 ? "GRIP  NO FACE UNDER THE FEET"
                : $"GRIP {grip:0.0} g  {(cls == 1 ? "STONE" : cls == 2 ? "POOR (GLASS, RUBBER, WOOD)" : "STEEL")}  pull off it {away:0.0} g{(legs > 0 ? $"  ({legs} leg{(legs == 1 ? "" : "s")} lost)" : "")}";
        v.GripText = _shGrip.Text;

        // The cutter's heat (the laser) while one of its cuts is live; the punch has none.
        v.Heat = -1f;
        if (s.RideBody != 0 && Constructs.Get(s.RideBody) is { SpiderCutCount: > 0 } cc)
            for (var i = 0; i < cc.SpiderCutCount; i++)
                if (cc.SpiderCuts![i].Has(SpiderCut.Active) && cc.SpiderCuts[i].Owner == me.Id && !cc.SpiderCuts[i].Has(SpiderCut.Punch))
                {
                    v.Heat = cc.SpiderCuts[i].Heat / 255f;
                    var paused = cc.SpiderCuts[i].Has(SpiderCut.Paused);
                    if (_shHeat.Stale(cc.SpiderCuts[i].Heat * 2L + (paused ? 1 : 0)))
                        _shHeat.Text = paused ? $"HEAT {cc.SpiderCuts[i].Heat * 100 / 255}%  COOLING" : $"HEAT {cc.SpiderCuts[i].Heat * 100 / 255}%";
                    v.HeatText = _shHeat.Text;
                    break;
                }

        // Its keys, as bound now (the names change only when the player rebinds).
        var (sting, crawl, level, view, fire) = (settings.Bind(GameAction.SpiderSting), settings.Bind(GameAction.SpiderCrawl), settings.Bind(GameAction.SpiderLevel), settings.Bind(GameAction.ThirdPerson), settings.Bind(GameAction.Fire));
        if (_shKeys.Stale(HashCode.Combine(sting, crawl, level, view, fire)))
            _shKeys.Text = $"{Keybinds.Name(fire)} CUT   {Keybinds.Name(sting)} STING   {Keybinds.Name(crawl)} CRAWL   {Keybinds.Name(view)} VIEW   {Keybinds.Name(level)} LEVEL";
        v.Keys = _shKeys.Text;
        return true;
    }
}
