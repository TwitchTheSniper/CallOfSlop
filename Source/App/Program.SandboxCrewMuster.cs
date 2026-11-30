using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Sandbox: the crew console's panel in the match (and the crew hiring bench's, the same panel with a Debug tab: UiCrewBench.cs) (UiCrewMuster.cs; docs/sandbox/crew.md). The use key on a design's crew console opens it
/// and asks the host for the hall of the station the ship is moored at; it holds the mouse while open and closes on Esc, a local reset,
/// and when the player walks away from the console.
/// </summary>
public static partial class Program
{
    private static int _crewMusterPart = -1;
    private static bool _crewMusterTest; // (the window tool's "crewmuster open": no console to stand by)

    private static void OpenCrewMuster(Game g, ushort body, int part, bool bench = false)
    {
        (_crewMusterPart, _crewMusterTest) = (part, false);
        Ui.OpenCrewMuster(body, bench);
        if (bench)
            g.SandboxSendCrewBench(body, 0, CrewBenchOp.Hall, 0); // (the bench's own hall: any power, anywhere; GameCrewBench.cs)
        else
            g.SandboxSendCrewOrder(body, 0, CrewOrder.Hall);
        SetMouseCaptured(false);
    }

    private static void DrawCrewMusterInMatch()
    {
        if (!Ui.CrewMusterOpen)
            return;
        var g = _game;
        var me = g?.Local;
        var c = g?.Constructs.Get(Ui.CrewMusterBody);
        var gone = _session == null || g is not { SandboxOn: true } || me is not { Alive: true } || g.Phase != MatchPhase.Playing || c == null || _mouseCaptured
            || !_crewMusterTest && (_crewMusterPart < 0 || _crewMusterPart >= c.PartCount || !(Ui.CrewMusterBench ? DesignParts.IsCrewBench(c.DefOf(_crewMusterPart)) : DesignParts.IsCrewConsole(c.DefOf(_crewMusterPart)))
            || Vector3.Distance(ConstructRender.PartCentre(c, _crewMusterPart), me.Position + new Vector3(0, 1, 0)) > ConstructBuild.UseReach + 3);
        if (!gone && Ui.DrawCrewMuster(g!, c!))
            return;
        Ui.CloseCrewMuster();
        if (!MenusOpen)
            SetMouseCaptured(true);
        _swallowClick = true;
    }
}
