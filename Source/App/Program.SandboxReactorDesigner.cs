using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Sandbox: the Reactor Designer (Sean 2026-12-02: "its own reactor design screen and hand building"; UiReactorDesigner.cs). The use key
/// at a Reactor Designer Console opens it on the design last drawn; at any piece of a reactor stack standing in the world it opens on that
/// stack, read from its welds (ReactorDesign.FromBody), so a hand-built stack's sums can be read and its design kept or changed. It holds
/// the mouse while open and closes on Esc, a local reset, and when the player dies or walks away or the part goes. Send to works (from a
/// console only) sends the design's blueprint up with a count, as the Weapon Designer Console does (Game.SandboxPlanBlueprintSend).
/// </summary>
public static partial class Program
{
    private static (ushort Body, int Part) _reactorDeskAt = (0, -1);
    private static bool _reactorAtConsole;

    /// <summary>How far (m) a player may stand from the console or piece and keep the designer open (the server sends at 8 m).</summary>
    private const float ReactorDeskReach = 6f;

    private static void OpenReactorDesigner(Construct c, int part)
    {
        if (MenusOpen)
            return;
        var d = c.DefOf(part);
        _reactorDeskAt = (c.Id, part);
        _reactorAtConsole = d.IsReactorDesignerConsole;
        ReactorDesign? stack = null;
        var why = "";
        if (!_reactorAtConsole && (stack = ReactorDesign.FromBody(c, part, out why)) == null)
            Console.WriteLine($"[reactor designer] {d.Name}: {why}");
        Ui.OpenReactorDesigner(stack, _reactorAtConsole, stack == null && !_reactorAtConsole ? why : null);
        SetMouseCaptured(false);
    }

    /// <summary>
    /// Does F on a reactor piece open its stack here? Not on a free (unanchored) body seen from outside it: there F grabs on and climbs
    /// aboard (Game.SandboxUse's OutsideOf rule, the same test), which a stack on a rover's side must not take.
    /// </summary>
    private static bool ReactorPieceOpens(Construct c, Player me)
    {
        if (c.Anchored || me.Sim.RideBody == c.Id)
            return true;
        var at = c.ToLocal(me.Sim.Position + new Vector3(0, 0.9f, 0));
        return at.X >= c.LocalMin.X && at.Y >= c.LocalMin.Y && at.Z >= c.LocalMin.Z && at.X <= c.LocalMax.X && at.Y <= c.LocalMax.Y && at.Z <= c.LocalMax.Z;
    }

    private static bool ReactorDeskAway(Game? g)
    {
        var c = g?.Constructs.Get(_reactorDeskAt.Body);
        var me = g?.Local;
        if (_session == null || g is not { SandboxOn: true } || me is not { Alive: true } || g.Phase != MatchPhase.Playing || c == null
            || _reactorDeskAt.Part < 0 || _reactorDeskAt.Part >= c.PartCount)
            return true;
        var d = c.DefOf(_reactorDeskAt.Part);
        return !(_reactorAtConsole ? d.IsReactorDesignerConsole && !c.Parts[_reactorDeskAt.Part].Broken : d.ReactorKind != ReactorPiece.None)
            || Vector3.Distance(ConstructRender.PartCentre(c, _reactorDeskAt.Part), me.Position + new Vector3(0, 1, 0)) > ReactorDeskReach;
    }

    private static void DrawReactorDesignerInMatch()
    {
        if (!Ui.ReactorDesignerOpen)
            return;
        var g = _game;
        if (!ReactorDeskAway(g) && !_mouseCaptured && Ui.DrawReactorDesigner())
        {
            if (Ui.ReactorDesignerSendAsk is { } ask)
            {
                Ui.ReactorDesignerSendAsk = null;
                if (_reactorAtConsole)
                    g!.SandboxPlanBlueprintSend(_reactorDeskAt.Body, (ushort)_reactorDeskAt.Part, ask.Name, ask.Text, ask.Count); // (GameSandboxPlanBlueprint.cs)
            }
            return;
        }
        CloseReactorDesigner();
    }

    /// <summary>The Reactor Designer shut (Esc, a reset, the player walked off): the mouse goes back to aiming.</summary>
    private static void CloseReactorDesigner()
    {
        var was = Ui.ReactorDesignerOpen;
        Ui.CloseReactorDesigner();
        if (!was)
            return;
        if (_session != null && !MenusOpen)
            SetMouseCaptured(true);
        _swallowClick = true;
    }
}
