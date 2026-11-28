namespace CallOfSlop;

/// <summary>
/// Sandbox: the Ship Docking Station's console (GameSandboxDock.cs). The use key on it opens the Ship Designer over the match on the
/// design ship docked there (UiShipDesigner.cs, <see cref="Ui.OpenShipDesignerDocked"/>); it holds the mouse while open and closes on Esc,
/// on a local reset, and when the player dies, walks off or the station goes. APPLY TO SHIP sends the edited design to the server, which
/// rebuilds the ship where it lies. The Ship Designer Console (ShipDockParts.cs, Sean 2026-11-28) opens it the same way on the player's own
/// design (the main menu's, shipdesign.json): no ship, nothing sent; Keep in my designs puts it in the Creative parts menu's Designs.
/// </summary>
public static unsafe partial class Program
{
    private static (ushort Station, ushort Part, ushort Ship) _dockAt;
    private static bool _dockOpen;
    private static (ushort Body, ushort Part) _consoleAt;
    private static bool _consoleOpen;

    /// <summary>How far (m) a player may stand from a Ship Designer Console's desk and keep its designer open.</summary>
    private const float DesignerConsoleReach = 6f;

    /// <summary>The use key on a Ship Designer Console: the player's own design in the designer, over the match.</summary>
    private static void OpenShipDesignerConsole(Construct c, int part)
    {
        if (MenusOpen || _consoleOpen || _dockOpen)
            return;
        if (!Ui.OpenShipDesignerAtConsole(c.Id, (ushort)part))
            return;
        _consoleAt = (c.Id, (ushort)part);
        _consoleOpen = true;
        SetMouseCaptured(false);
    }

    /// <summary>A Ship Designer Console's desk in the world (its part's origin).</summary>
    private static System.Numerics.Vector3 DesignerConsoleAt(Construct c, int part)
    {
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        return t + System.Numerics.Vector3.Transform(p.Pos, q);
    }

    /// <summary>The use key on a Ship Docking Station: the docked ship in the designer, or why not. The press is spent by the caller's branch.</summary>
    private static void OpenShipDock(Game g, Construct c, int part)
    {
        if (MenusOpen)
            return;
        if (g.DockedShip(c, part, out var design, out var why) is not { } ship)
        {
            g.SandboxSay(why);
            return;
        }
        if (g.DockEditRefusal(ship, g.LocalId) is { } no)
        {
            g.SandboxSay(no);
            return;
        }
        if (!Ui.OpenShipDesignerDocked(design!.Text, c.Id, (ushort)part, ship.Id))
        {
            g.SandboxSay("the docked ship's design couldn't be opened (see the log)");
            return;
        }
        _dockAt = (c.Id, (ushort)part, ship.Id);
        _dockOpen = true;
        SetMouseCaptured(false);
    }

    /// <summary>The designer over the match while docked (the Sandbox ImGui pass); an apply is sent, and the mouse goes back when it closes.</summary>
    private static void DrawShipDockInMatch(double now)
    {
        if (_consoleOpen)
        {
            var cg = _game;
            var cme = cg?.Local;
            var cs = cg?.Constructs.Get(_consoleAt.Body);
            var away = _session == null || cg is not { SandboxOn: true } || cme is not { Alive: true } || cg.Phase != MatchPhase.Playing || cs == null
                || _consoleAt.Part >= cs.PartCount || !cs.DefOf(_consoleAt.Part).IsShipDesignerConsole
                || System.Numerics.Vector3.Distance(cme!.Position, DesignerConsoleAt(cs, _consoleAt.Part)) > DesignerConsoleReach;
            if (!away && Ui.ShipDesignerConsole != null && Ui.ShipDesignerOpen)
            {
                Ui.DrawShipDesigner(now);
                SendSlicedPieces(cg!, _consoleAt.Body, _consoleAt.Part);
                if (Ui.ShipDesignerConsole != null && Ui.ShipDesignerOpen)
                    return;
            }
            CloseShipDock();
            return;
        }
        if (!_dockOpen)
            return;
        var g = _game;
        var me = g?.Local;
        var st = g?.Constructs.Get(_dockAt.Station);
        var gone = _session == null || g is not { SandboxOn: true } || me is not { Alive: true } || g.Phase != MatchPhase.Playing || st == null
            || _dockAt.Part >= st.PartCount || st.DefOf(_dockAt.Part).ShipDockRange <= 0
            || System.Numerics.Vector3.Distance(me!.Position, Game.DockPad(st, _dockAt.Part)) > st.Radius + Game.DockReach;
        if (!gone && Ui.ShipDesignerDocked)
        {
            Ui.DrawShipDesigner(now);
            if (g != null)
                SendSlicedPieces(g, _dockAt.Station, _dockAt.Part);
        }
        if (Ui.ShipDesignerApply is { } json && g != null)
        {
            Ui.ShipDesignerApply = null;
            g.SandboxDockSend(_dockAt.Station, _dockAt.Part, _dockAt.Ship, json);
        }
        if (!gone && Ui.ShipDesignerDocked)
            return;
        CloseShipDock();
    }

    /// <summary>
    /// The Slice tab's "Send pieces to works" (UiShipDesignerSlice.cs): the design it holds sliced into its blueprint here (DesignSlice), and
    /// sent to the host from the console or dock it was pressed at, which saves it and starts the nearest Building Station on it
    /// (GameSandboxSlice.cs). Taken once: the field goes back to null.
    /// </summary>
    private static void SendSlicedPieces(Game g, ushort body, ushort part)
    {
        if (Ui.ShipDesignerSendPieces is not { } json)
            return;
        Ui.ShipDesignerSendPieces = null;
        string? bp, why;
        var said = "";
        try
        {
            bp = SliceDecks.Blueprint(ShipDesigner.ShipDesign.FromJson(json), out why, out said); // (the skin and the deck pieces: GameSandboxSliceDecks.cs)
        }
        catch (Exception e)
        {
            (bp, why) = (null, e.Message);
            Console.WriteLine($"[slice] the design couldn't be sliced: {e}");
        }
        if (bp == null)
        {
            g.SandboxSay($"Nothing sent: {why}", 5);
            return;
        }
        if (why.Length > 0 || said.Length > 0)
            g.SandboxSay(why.Length > 0 && said.Length > 0 ? $"{why}; {said}" : why + said, 5);
        g.SandboxSlicePiecesSend(body, part, bp);
    }

    /// <summary>The docked designer, or a console's, shuts (Esc, a reset, the player walked off): nothing is sent, the mouse goes back to aiming.</summary>
    private static void CloseShipDock()
    {
        if (Ui.ShipDesignerDock != null || Ui.ShipDesignerConsole != null)
            Ui.ForceCloseShipDesigner();
        Ui.ShipDesignerApply = null; // (an apply never waits for a later session)
        if (!_dockOpen && !_consoleOpen)
            return;
        _dockOpen = false;
        _consoleOpen = false;
        if (_session != null && !MenusOpen)
            SetMouseCaptured(true);
        _swallowClick = true; // (the click that closed it mustn't also fire the tool)
    }
}
