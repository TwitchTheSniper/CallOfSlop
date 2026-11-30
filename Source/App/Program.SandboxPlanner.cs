using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Sandbox: the Planner Console's panel in the match (UiPlanner.cs; the subassembly flow design's sheet 1b). The use key at the desk opens
/// it; it holds the mouse while open and closes on Esc, a local reset, and when the player walks away. Its Slice tab opens the Ship
/// Designer as the works' slicer (Ui.OpenShipDesignerSlicing): the panel shuts while the slicer is open, Send there sends the sliced
/// blueprint up from this console (Game.SandboxSlicePiecesSend), and the slicer shuts on Esc or BACK, keeping the slice for the works.
/// </summary>
public static partial class Program
{
    private static (ushort Body, int Part) _plannerAt = (0, -1);
    private static bool _slicerOpen;

    /// <summary>How far (m) a player may stand from a Planner Console's desk and keep its panel or slicer open (the server sends at 8 m).</summary>
    private const float PlannerReach = 6f;

    private static void OpenPlanner(Game g, ushort body, int part)
    {
        if (MenusOpen)
            return;
        _plannerAt = (body, part);
        Ui.OpenPlanner(body, part);
        SetMouseCaptured(false);
    }

    private static bool PlannerAway(Game? g, out Construct? c)
    {
        c = g?.Constructs.Get(_plannerAt.Body);
        var me = g?.Local;
        return _session == null || g is not { SandboxOn: true } || me is not { Alive: true } || g.Phase != MatchPhase.Playing || c == null
            || _plannerAt.Part < 0 || _plannerAt.Part >= c.PartCount || !PlannerNet.IsPlanner(c.DefOf(_plannerAt.Part)) || c.Parts[_plannerAt.Part].Broken
            || Vector3.Distance(ConstructRender.PartCentre(c, _plannerAt.Part), me.Position + new Vector3(0, 1, 0)) > PlannerReach;
    }

    /// <summary>The works a Planner Console's slices are kept for (SliceStore): the world's name and the desk's place.</summary>
    private static (string World, string Works) PlannerWorks(Game g, Construct c, int part) =>
        (g.WorldShownName, SliceStore.WorksKey(c.Parts[part].Pos));

    private static void DrawPlannerInMatch(double now)
    {
        if (_slicerOpen)
        {
            var sg = _game;
            var away = PlannerAway(sg, out var sc);
            if (!away && Ui.ShipDesignerSlicing)
            {
                Ui.DrawShipDesigner(now);
                SendSlicedPieces(sg!, _plannerAt.Body, (ushort)_plannerAt.Part);
                if (Ui.ShipDesignerSlicing)
                    return;
            }
            CloseSlicer();
            return;
        }
        if (!Ui.PlannerOpen)
            return;
        var g = _game;
        var gone = PlannerAway(g, out var c) || _mouseCaptured;
        if (!gone && Ui.DrawPlanner(g!.Constructs, c!, now))
        {
            if (Ui.PlannerBuildAsk is { } ask)
            {
                Ui.PlannerBuildAsk = null;
                string? own = null;
                try
                {
                    own = ask.OwnFile == null ? null : File.ReadAllText(ask.OwnFile);
                    if (own != null)
                    {
                        // Packed with every sub-blueprint version it uses, so the host builds the player's own tree, not its library's
                        // namesakes (as a stamp's upload does: PlayerBlueprints.Packed). One parse, on a press of Build.
                        var src = new SubBlueprints.Source();
                        SubBlueprints.ParseFlat(own, ask.Name, src);
                        own = SubBlueprints.Pack(own, src);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ConstructPartException or System.Text.Json.JsonException or FormatException)
                {
                    g.SandboxSay($"{ask.Name} couldn't be read: {e.Message}");
                    return;
                }
                g.SandboxPlanBlueprintSend(_plannerAt.Body, (ushort)_plannerAt.Part, ask.Name, own); // (GameSandboxPlanBlueprint.cs)
            }
            if (Ui.PlannerSliceAsk is { } json)
            {
                Ui.PlannerSliceAsk = null;
                var (world, works) = PlannerWorks(g, c!, _plannerAt.Part);
                Ui.ClosePlanner();
                if (Ui.OpenShipDesignerSlicing(json, _plannerAt.Body, (ushort)_plannerAt.Part, world, works))
                    _slicerOpen = true;
                else
                {
                    g.SandboxSay("that design couldn't be opened (see the log)");
                    ClosePlannerPanel();
                }
            }
            return;
        }
        ClosePlannerPanel();
    }

    /// <summary>The planner's panel and its slicer shut (Esc, a reset, the player walked off): the mouse goes back to aiming.</summary>
    private static void ClosePlannerPanel()
    {
        var was = Ui.PlannerOpen || _slicerOpen;
        Ui.ClosePlanner();
        CloseSlicer();
        if (!was)
            return;
        if (_session != null && !MenusOpen)
            SetMouseCaptured(true);
        _swallowClick = true;
    }

    private static void CloseSlicer()
    {
        if (!_slicerOpen)
            return;
        _slicerOpen = false;
        if (Ui.ShipDesignerPlanner != null)
            Ui.ForceCloseShipDesigner(); // (keeps the slice for the works: Ui.CloseShipDesigner)
        Ui.ShipDesignerSendPieces = null;
        if (_session != null && !MenusOpen)
            SetMouseCaptured(true);
        _swallowClick = true;
    }
}
