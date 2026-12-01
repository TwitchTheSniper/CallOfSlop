using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Spider shell's camera (docs/sandbox/design/four-concepts/sections/03-spider-surface-walking.md "Camera"): by default its view
/// rolls with the wall or ceiling it walks on (the rider's up, eased by Game.RideCamUp); with Settings' "Spider shell: keep the
/// horizon level" it keeps the construct's own up instead, unless the look is within 18 degrees of that axis, where it rolls as before
/// rather than flip. Local only: nothing is sent.
/// </summary>
public static partial class Program
{
    private static Vector3 _spiderUp;

    private static Vector3 SpiderCameraUp(Player? local, Vector3 camUp, Vector3 fwd, float dt)
    {
        if (local is not { Alive: true, InShell: true, RenderRide: true } || !ShellFrames.Clings(local.ShellFrame) || _game?.Constructs.Get(local.Sim.RideBody) is not { } c)
        {
            _spiderUp = Vector3.Zero;
            return camUp;
        }
        var want = camUp;
        if (_settings.SpiderLevel)
        {
            var home = Vector3.Normalize(Vector3.Transform(ConstructRide.UpFor(c, GravityFrames.UpAt(local.RenderPosition)), c.Rot));
            if (MathF.Abs(Vector3.Dot(fwd, home)) < 0.951f) // (cos 18 degrees: looking near straight along the axis, it rolls rather than flip)
                want = home;
        }
        if (_spiderUp == Vector3.Zero || Vector3.Dot(_spiderUp, want) < -0.9f)
            _spiderUp = want; // (a half turn at once: an eased one would pass through nothing)
        _spiderUp = Vector3.Normalize(Vector3.Lerp(_spiderUp, want, 1f - MathF.Exp(-dt * 10f)));
        return _spiderUp.LengthSquared() > 0.5f ? _spiderUp : camUp;
    }

    /// <summary>A Spider's level-horizon key (Keybinds: SpiderLevel, H): the Settings switch flipped, saved and said.</summary>
    private static void SpiderLevelInput(Game g)
    {
        if (!g.SpiderWorn || !Pressed(GameAction.SpiderLevel))
            return;
        _settings.SpiderLevel = !_settings.SpiderLevel;
        _settings.Save();
        g.SandboxSay(_settings.SpiderLevel ? "HORIZON LEVEL: the view keeps the ship's up" : "HORIZON FREE: the view rolls with the wall or ceiling you walk on", 2.5f);
    }
}
