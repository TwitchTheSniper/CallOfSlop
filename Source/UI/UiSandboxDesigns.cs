using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The inventory's Designs tab (creative worlds; DesignParts.cs, GameSandboxDesigns.cs): the shipped ship designs (Constructs/Designs), the
/// player's own (their ShipDesigns folder, kept from the Ship Designer) and the one open in the designer. A click makes it ready on the host
/// and its ghost comes out to be placed by aiming, as a blueprint's does. The list is read again each time the tab opens or Refresh is pressed.
/// </summary>
public sealed partial class Ui
{
    private List<ShipDesignStore.Listed>? _sbDesigns;
    private string[] _sbDesignLabels = [];
    private bool _sbDesignsShown;
    private string[] _sbPartBuiltLabels = [];
    private List<(string Name, string Json)>? _sbBuildings;

    private void SbDrawDesigns(Game game, Player me)
    {
        if (!game.SandboxInfiniteParts)
        {
            ImGui.Spacing();
            ImGui.TextColored(Dim, "Ship designs spawn only in a creative world."u8);
            return;
        }
        if (_sbDesigns == null || !_sbDesignsShown)
        {
            _sbDesigns = ShipDesignStore.List();
            _sbDesignLabels = _sbDesigns.Select((d, i) => $"{d.Name}  ({(d.Shipped ? "shipped" : d.Current ? "open in the Ship Designer" : "yours")})##sbd{i}").ToArray();
            _sbBuildings = BuildingDesignStore.List();
        }
        _sbDesignsShown = true;
        ImGui.Spacing();
        ImGui.TextColored(Dim, "Click: it is made ready, then place it by aiming (as a blueprint). Keep your own from the Ship Designer with Save or Save as."u8);
        if (ImGui.Button("Refresh##sbdrefresh"u8))
            _sbDesigns = null;
        SbDrawSpawnNote(game);
        ImGui.Separator();
        if (ImGui.BeginChild("##sbdesigns"u8, new float2(0, 0), ImGuiChildFlags.None) && _sbDesigns != null)
        {
            if (_sbDesigns.Count == 0)
                ImGui.TextColored(Dim, "No designs: make one in the Ship Designer (main menu, or a Ship Designer Console) and keep it."u8);
            for (var i = 0; i < _sbDesigns.Count; i++)
                if (ImGui.Button(_sbDesignLabels[i]))
                {
                    game.SandboxSay("");
                    game.SandboxPrepareDesign(_sbDesigns[i].Json, _sbDesigns[i].Name);
                    CloseSandboxParts();
                    break;
                }
            // Part-built placings of shipped designs (Constructs/PartBuilt.json, ConstructPlans.cs): the named parts left off as ghosts, supplied loose beside it.
            var pb = ConstructPlans.Shipped;
            if (pb.Count > 0)
            {
                ImGui.Spacing();
                ImGui.TextColored(Dim, "Part-built: its missing parts show as ghosts and lie loose beside it; fit them with the attach tool."u8);
                for (var i = 0; i < pb.Count; i++)
                {
                    if (_sbPartBuiltLabels.Length != pb.Count)
                        _sbPartBuiltLabels = pb.Select((s, k) => $"{s.Name}  (part-built {s.Design})##sbpb{k}").ToArray();
                    if (ImGui.Button(_sbPartBuiltLabels[i]) && _sbDesigns.Find(d => d.Shipped && d.Name.Equals(pb[i].Design, StringComparison.OrdinalIgnoreCase)) is { Json: not null } sd)
                    {
                        game.SandboxSay("");
                        game.SandboxPrepareDesign(sd.Json, sd.Name, pb[i].Name);
                        CloseSandboxParts();
                        break;
                    }
                }
            }
            // Buildings kept from the Building Designer (BuildingBody.cs): whole, or as a plot whose blocks are ghosts to fit.
            if (_sbBuildings is { Count: > 0 } bl)
            {
                ImGui.Spacing();
                ImGui.TextColored(Dim, "Buildings: whole, or as a plot (every block a ghost, a peg at its corner)."u8);
                for (var i = 0; i < bl.Count; i++)
                {
                    if (ImGui.Button($"{bl[i].Name}##sbbw{i}"))
                    {
                        game.SandboxSay("");
                        game.SandboxPrepareDesign(bl[i].Json, bl[i].Name);
                        CloseSandboxParts();
                        break;
                    }
                    ImGui.SameLine();
                    if (ImGui.Button($"Plot##sbbp{i}"))
                    {
                        game.SandboxSay("");
                        game.SandboxPrepareDesign(bl[i].Json, bl[i].Name, Game.BuildingPlot);
                        CloseSandboxParts();
                        break;
                    }
                }
            }
        }
        ImGui.EndChild();
    }
}
