namespace CallOfSlop;

/// <summary>
/// Sandbox: the helm's room lights list in the match (UiRoomLights.cs). The seat's lights key at a ship design's helm or command seat
/// opens it; it holds the mouse while open and closes when the player leaves the seat, on Esc and on a local reset.
/// </summary>
public static partial class Program
{
    /// <summary>The seat's lights key (the seat's input, Program.Sandbox.cs): the list opens over the helm.</summary>
    private static void RoomLightsKey(Game g, ushort body, int seat)
    {
        if (MenusOpen || g.Constructs.Get(body) is not { } c || !DesignLightSwitches.AtHelm(c, seat) || DesignLightSwitches.Count(c) == 0)
            return;
        Ui.OpenRoomLights(body);
        SetMouseCaptured(false);
    }

    private static void CloseRoomLightsPanel()
    {
        Ui.CloseRoomLights();
        if (!MenusOpen)
            SetMouseCaptured(true);
        _swallowClick = true; // (the click that closed it mustn't also fire the seat's gun)
    }

    /// <summary>The list over the match (the Sandbox ImGui pass); it closes when the player is no longer at that helm.</summary>
    private static void DrawRoomLightsInMatch()
    {
        if (!Ui.RoomLightsOpen)
            return;
        var g = _game;
        var me = g?.Local;
        var c = g?.Constructs.Get(Ui.RoomLightsBody);
        var gone = _session == null || g is not { SandboxOn: true } || me is not { Alive: true } || g.Phase != MatchPhase.Playing || c == null
            || _mouseCaptured || g.SandboxHands.Hand(me.Id) is not { Seated: true } h || h.SeatBody != c.Id || !DesignLightSwitches.AtHelm(c, h.SeatPart);
        if (!gone && Ui.DrawRoomLights(g!, c!))
            return;
        CloseRoomLightsPanel();
    }
}
