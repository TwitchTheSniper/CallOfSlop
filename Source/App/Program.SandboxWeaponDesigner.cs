using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Sandbox: the Weapon Designer Console (ShipDockParts.cs; weapon assemblies sheet 11). The use key at the desk opens the Weapon Designer
/// over the match (UiWeaponDesigner.cs); it holds the mouse while open and closes on Esc, a local reset, and when the player dies or walks
/// away or the console goes. Send to works sends the design's blueprint up from this console with a count (Game.SandboxPlanBlueprintSend,
/// GameSandboxPlanBlueprint.cs), to the nearest free, powered Building Station that takes it.
/// </summary>
public static partial class Program
{
    private static (ushort Body, int Part) _weaponDeskAt = (0, -1);

    /// <summary>How far (m) a player may stand from a Weapon Designer Console's desk and keep the designer open (the server sends at 8 m).</summary>
    private const float WeaponDeskReach = 6f;

    private static void OpenWeaponDesigner(Construct c, int part)
    {
        if (MenusOpen)
            return;
        _weaponDeskAt = (c.Id, part);
        Ui.OpenWeaponDesigner();
        SetMouseCaptured(false);
    }

    private static bool WeaponDeskAway(Game? g)
    {
        var c = g?.Constructs.Get(_weaponDeskAt.Body);
        var me = g?.Local;
        return _session == null || g is not { SandboxOn: true } || me is not { Alive: true } || g.Phase != MatchPhase.Playing || c == null
            || _weaponDeskAt.Part < 0 || _weaponDeskAt.Part >= c.PartCount || !c.DefOf(_weaponDeskAt.Part).IsWeaponDesignerConsole || c.Parts[_weaponDeskAt.Part].Broken
            || Vector3.Distance(ConstructRender.PartCentre(c, _weaponDeskAt.Part), me.Position + new Vector3(0, 1, 0)) > WeaponDeskReach;
    }

    private static void DrawWeaponDesignerInMatch()
    {
        if (!Ui.WeaponDesignerOpen)
            return;
        var g = _game;
        if (!WeaponDeskAway(g) && !_mouseCaptured && Ui.DrawWeaponDesigner())
        {
            if (Ui.WeaponDesignerSendAsk is { } ask)
            {
                Ui.WeaponDesignerSendAsk = null;
                g!.SandboxPlanBlueprintSend(_weaponDeskAt.Body, (ushort)_weaponDeskAt.Part, ask.Name, ask.Text, ask.Count); // (GameSandboxPlanBlueprint.cs)
            }
            return;
        }
        CloseWeaponDesigner();
    }

    /// <summary>The Weapon Designer shut (Esc, a reset, the player walked off): the mouse goes back to aiming.</summary>
    private static void CloseWeaponDesigner()
    {
        var was = Ui.WeaponDesignerOpen;
        Ui.CloseWeaponDesigner();
        if (!was)
            return;
        if (_session != null && !MenusOpen)
            SetMouseCaptured(true);
        _swallowClick = true;
    }
}
