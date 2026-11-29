using System.Numerics;
using Brutal.GlfwApi;

namespace CallOfSlop;

/// <summary>
/// The configure tool on this PC (docs/sandbox/CONSTRUCTS.md, "The configure tool"; the panel is UiSandboxConfig.cs):
/// with it out, Fire on a part opens that part's settings panel (the mouse comes free for it), Shift+Fire adds a part to
/// the selection the panel changes together (parts of one kind). The panel closes on Esc, its Close button, death, a
/// seat, putting the tool away, the part going or walking out of reach. A key-capture field takes the next key pressed.
/// </summary>
public static partial class Program
{
    private static long _sbCfgLookKey = -1;
    private static string _sbCfgLookText = "";

    /// <summary>The configure tool's keys while the mouse is captured (from SandboxInput).</summary>
    private static void SandboxConfigInput(Game g, Player me, bool aimed, in ConstructHit aim)
    {
        var hit = aim;
        if (aimed)
            hit.Part = ConstructDoor.ConfigPart(hit.Body, hit.Part); // (a door is set on its hinge)
        if (!aimed)
        {
            g.SandboxConfigHint = Ui.SandboxConfigSelection.Length > 0
                ? SandboxKeys.ConfigHintSelected
                : SandboxKeys.ConfigHint;
            if (Pressed(GameAction.Aim))
                Ui.SandboxConfigClearSelection();
            return;
        }
        var c = hit.Body;
        var d = c.DefOf(hit.Part);
        var why = g.SandboxConfigRefusal(c, me.Id);
        var key = ((long)c.Id << 40) | ((long)hit.Part << 16) | (long)Ui.SandboxConfigSelection.Length << 8 | (why != null ? 1L : 0) | (d.Settable ? 2L : 0) ^ (d.Labelled && c.Parts[hit.Part].Text != null ? (long)c.Parts[hit.Part].Text!.GetHashCode() << 20 : 0);
        if (key != _sbCfgLookKey)
        {
            _sbCfgLookKey = key;
            var label = d.Labelled ? c.Parts[hit.Part].Text : null;
            _sbCfgLookText = why ?? (d.Settable
                ? SandboxKeys.Line(label != null ? $"{label} ({d.Name})" : d.Name, Ui.SandboxConfigSelection.Length > 0 ? $"{Ui.SandboxConfigSelection.Length} selected" : null, null, SandboxKeys.Do(SandboxKeys.Fire, "settings"))
                : $"{d.Name}: no settings");
        }
        g.SandboxLookText = _sbCfgLookText;
        if (Pressed(GameAction.Aim))
            Ui.SandboxConfigClearSelection();
        if (!Pressed(GameAction.Fire) || _swallowClick)
            return;
        var onTrack = hit.TrackPlus1 > 0 && hit.TrackPlus1 <= c.TrackCount ? hit.TrackPlus1 - 1 : d.Role == PartRole.Wheel ? c.TrackHolding(hit.Part) : -1;
        if (onTrack >= 0 && why == null)
        {
            Ui.OpenSandboxTrack(c, onTrack); // (a track's settings: width, links, tension, friction)
            SetMouseCaptured(false);
            return;
        }
        if (!d.Settable)
        {
            g.SandboxSay($"a {d.Name} has no settings");
            return;
        }
        if (why != null)
        {
            g.SandboxSay(why);
            return;
        }
        var shift = ShiftHeld;
        if (shift)
        {
            var n = Ui.SandboxConfigSelect(c, hit.Part);
            g.SandboxSay(n > 0 ? $"{n} {d.Name}{(n == 1 ? "" : "s")} selected" : "selection cleared");
            return;
        }
        if (Ui.SandboxConfigSelection.Length > 0)
            Ui.SandboxConfigSelect(c, hit.Part); // (a click on one of the kind joins the selection, or starts anew)
        Ui.OpenSandboxConfig(c, hit.Part);
        SetMouseCaptured(false);
    }

    /// <summary>The settings panel over the match; it closes (and the mouse goes back to aiming) when it should.</summary>
    private static void DrawSandboxConfigInMatch(double now)
    {
        if (!Ui.SandboxConfigOpen)
        {
            ConstructRender.ClearPreview();
            return;
        }
        var me = _game.Local;
        var gone = _session == null || _mouseCaptured || !_game.SandboxOn || me is not { Alive: true } || _game.Phase != MatchPhase.Playing;
        if (!gone)
        {
            ref var h = ref _game.SandboxHands.Hand(me!.Id);
            var (body, part) = Ui.SandboxConfigTarget;
            gone = h.Seated || h.Tool != ConstructTool.Configure || _game.Constructs.Get(body) is not { } c || part >= c.PartCount
                   || Vector3.Distance(_game.TickEye(me!), ConstructEdits.ReachPoint(c, part, _game.TickEye(me!))) > ConstructConfig.Reach + 2;
        }
        if (!gone && Ui.DrawSandboxConfig(_game, now))
            return;
        Ui.CloseSandboxConfig();
        if (!MenusOpen)
            SetMouseCaptured(true);
        _swallowClick = true; // (the click that closed it mustn't open it again)
    }

    /// <summary>A key or mouse button while the panel's key field is capturing: the reader key it is bound to, if a seat reads it.</summary>
    private static bool SandboxConfigKey(int code)
    {
        if (Ui.SandboxConfigCapture < 0)
            return false;
        if (code == Keybinds.Key(GlfwKey.Escape))
        {
            Ui.SandboxConfigCaptured(_game, -1, Glfw.Time);
            return true;
        }
        var (body, part) = Ui.SandboxConfigTarget;
        if (_game.Constructs.Get(body) is not { } c || part >= c.PartCount)
        {
            Ui.SandboxConfigCaptured(_game, -1, Glfw.Time);
            return true;
        }
        var d = c.DefOf(part);
        var e = d.Config[Math.Min(Ui.SandboxConfigCapture, d.Config.Length - 1)];
        for (var k = 0; k < e.Options.Length; k++)
            if (ReaderAction(e.Options[k]) is { } a && _settings.HasBind(a, code))
            {
                Ui.SandboxConfigCaptured(_game, k, Glfw.Time);
                return true;
            }
        _game.SandboxSay($"{Keybinds.Name(code)} isn't a key a seat passes on (it reads: {string.Join(", ", e.Options)})");
        return true;
    }

    private static GameAction? ReaderAction(string key) => key switch
    {
        "fire" => GameAction.Fire,
        "aim" => GameAction.Aim,
        "reload" => GameAction.Reload,
        "jump" => GameAction.Jump,
        "sprint" => GameAction.Sprint,
        "forward" => GameAction.MoveForward,
        "back" => GameAction.MoveBack,
        "left" => GameAction.MoveLeft,
        "right" => GameAction.MoveRight,
        _ => null,
    };
}
