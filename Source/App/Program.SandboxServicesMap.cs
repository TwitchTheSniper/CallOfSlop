using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Sandbox: the Engineer's panel's Services map in the match (UiServicesMap.cs; phase B4 part 2). The use key on a design's Engineer's panel
/// opens it; it holds the mouse while open and closes on Esc, a local reset, and when the player walks away from the panel.
/// </summary>
public static partial class Program
{
    private static int _servicesMapPart = -1;
    private static bool _servicesMapTest; // (the window tool's "servicesmap": no panel to stand by)

    private static void OpenServicesMap(ushort body, int part)
    {
        _servicesMapPart = part;
        _servicesMapTest &= part < 0;
        Ui.OpenServicesMap(body);
        SetMouseCaptured(false);
    }

    private static void DrawServicesMapInMatch(double now)
    {
        if (!Ui.ServicesMapOpen)
            return;
        var g = _game;
        var me = g?.Local;
        var c = g?.Constructs.Get(Ui.ServicesMapBody);
        var gone = _session == null || g is not { SandboxOn: true } || me is not { Alive: true } || g.Phase != MatchPhase.Playing || c == null || _mouseCaptured
            || !_servicesMapTest && (_servicesMapPart < 0 || _servicesMapPart >= c.PartCount || !DesignParts.IsEngineersPanel(c.DefOf(_servicesMapPart))
            || Vector3.Distance(ConstructRender.PartCentre(c, _servicesMapPart), me.Position + new Vector3(0, 1, 0)) > ConstructBuild.UseReach + 3);
        if (!gone && Ui.DrawServicesMap(g!, c!, now) && !Ui.ServicesMapLinkAsked)
            return;
        if (!gone && Ui.ServicesMapLinkAsked)
            NetDriveAsk(g!, c!.Id, _servicesMapPart); // (LINK: drive a shell from here, Program.SandboxNetDrive.cs)
        Ui.ServicesMapLinkAsked = false;
        Ui.CloseServicesMap();
        if (!MenusOpen)
            SetMouseCaptured(true);
        _swallowClick = true;
    }
}
