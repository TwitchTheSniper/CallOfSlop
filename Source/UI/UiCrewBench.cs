using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The crew hiring bench's Debug tab (docs/sandbox/crew.md "The crew hiring bench"; the host's side is GameCrewBench.cs): the hall's power,
/// hiring at random or for every empty station, firing all, a crew day or a take now, the ship's crew bodies off and on and a world-wide stat
/// override; then each hand on the roster with Heal, Hurt, Kill, Fire and Reseed, sliders for skill, experience, morale and loyalty (sent
/// when let go), a station to go to and a home power. Each button only sends an order; the roster the host sends back shows the result.
/// Line text is made when the roster changes, not each frame.
/// </summary>
public sealed partial class Ui
{
    private readonly List<string> _cbLines = new(CrewWorld.MaxCrewPerBody);
    private int _cbRosterVer = -1;
    private byte _cbPower;
    private int _cbStats = -1;
    private uint _cbDragUid;
    private int _cbDragField, _cbDragVal;
    private static string[]? _cbPowerNames, _cbStationNames;
    private static byte[]? _cbPowerIds;

    private static readonly string[] CbFields = ["Skill", "Experience", "Morale", "Loyalty"];

    private void DrawCrewBench(Game game, Construct c)
    {
        if (_cbPowerIds == null)
        {
            var ids = new List<byte>();
            for (var f = 1; f <= CrewPowers.Count && f < Game.TabPowers; f++)
                if (CrewPowers.KindOf((byte)f) is { Name: not "Player Crew" })
                    ids.Add((byte)f);
            _cbPowerIds = [.. ids];
            _cbPowerNames = ids.Select(f => $"{CrewPowers.Of(f)!.Name} ({CrewPowers.KindOf(f)!.Name})").ToArray();
            _cbStationNames = Enum.GetValues<CrewStationKind>().Select(k => CrewWorld.StationName(k)).ToArray();
        }
        ImGuiSafe.TextColored(Dim, "Debug: works for the host, or anyone in Creative. No berth, standing or signing is asked."u8);
        var at = Array.IndexOf(_cbPowerIds, _cbPower);
        ImGui.SetNextItemWidth(260 * _scale);
        if (ImGui.BeginCombo("Hall's power"u8, at >= 0 ? _cbPowerNames![at] : "(the first that hires)"))
        {
            for (var k = 0; k < _cbPowerIds.Length; k++)
                if (ImGui.Selectable(_cbPowerNames![k], k == at))
                {
                    _cbPower = _cbPowerIds[k];
                    game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.Power, _cbPower);
                }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Reroll hall"u8))
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.Reroll, 0);
        if (ImGui.SmallButton("Hire 1"u8))
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.HireRandom, 1);
        ImGui.SameLine();
        if (ImGui.SmallButton("Hire 5"u8))
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.HireRandom, 5);
        ImGui.SameLine();
        if (ImGui.SmallButton("Fill every station"u8))
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.Fill, 0);
        ImGui.SameLine();
        if (ImGui.SmallButton("Fire all"u8))
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.FireAll, 0);
        if (ImGui.SmallButton("Crew day now"u8))
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.Day, 0);
        ImGuiSafe.SetItemTooltip("Upkeep (food and water from the bins, berths), morale, loyalty, experience and healing, as every crew day."u8);
        ImGui.SameLine();
        if (ImGui.SmallButton("Take 1000"u8))
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.Take, 1000);
        ImGuiSafe.SetItemTooltip("1000 on your tab with the hall's power, as a sale would: the crew's shares are paid first (in Creative too)."u8);
        ImGui.SameLine();
        if (ImGui.SmallButton("Bodies off"u8))
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.Bodies, 0);
        ImGui.SameLine();
        if (ImGui.SmallButton("Bodies on"u8))
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.Bodies, 1);
        ImGuiSafe.SetItemTooltip("Crew bodies walk and sit only near a person; off, this ship's crew stay records at their stations."u8);
        var own = _cbStats >= 0;
        if (ImGui.Checkbox("Every stat in the world"u8, ref own))
        {
            _cbStats = own ? 50 : -1;
            game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.StatOverride, _cbStats);
        }
        if (own)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(160 * _scale);
            ImGui.SliderInt("##cbstats"u8, ref _cbStats, 5, 99);
            if (ImGui.IsItemDeactivatedAfterEdit())
                game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.StatOverride, _cbStats);
        }
        ImGui.Separator();

        game.CrewRosters.TryGetValue(c.Id, out var v);
        if (v == null || v.Members.Count == 0)
        {
            ImGuiSafe.TextColored(Dim, "Nobody aboard: hire someone above, or on the Sign on tab."u8);
            return;
        }
        if (v.Version != _cbRosterVer)
        {
            _cbRosterVer = v.Version;
            _cbDragUid = 0; // (the host's answer: the slider shows what is now so)
            _cbLines.Clear();
            foreach (var m in v.Members)
            {
                var t = CrewPeople.T;
                var stats = string.Join(" ", Enumerable.Range(0, CrewPeople.StatCount).Select(i => $"{CrewPeople.StatNames[i][..3]} {CrewPeople.Stat((CrewStat)i, m.Seed, m.Fac, m.Skill, m.Xp)}"));
                var kind = CrewPowers.Of(m.Fac)?.Name ?? "nobody";
                _cbLines.Add($"{m.Name} (uid {m.Uid}, {t.Ranks[CrewPeople.RankOf(m.Xp)].Name}, {kind}): {m.Job.ToString().ToLowerInvariant()}, {m.State.ToString().ToLowerInvariant()}, health {m.Hp * 100 / 255}%, seed {m.Seed}\n{stats}");
            }
        }
        if (!ImGui.BeginChild("##cbhands"u8, new float2(0, 0)))
        {
            ImGui.EndChild();
            return;
        }
        var w = 150 * _scale;
        for (var k = 0; k < v.Members.Count && k < _cbLines.Count; k++)
        {
            var m = v.Members[k];
            ImGui.PushID((int)m.Uid);
            ImGuiSafe.TextColored(CmName, _cbLines[k]);
            if (ImGui.SmallButton("Heal"u8))
                game.SandboxSendCrewBench(c.Id, m.Uid, CrewBenchOp.Heal, 0);
            ImGuiSafe.SetItemTooltip("Full health, fed and watered, a share just paid."u8);
            ImGui.SameLine();
            if (ImGui.SmallButton("Hurt"u8))
                game.SandboxSendCrewBench(c.Id, m.Uid, CrewBenchOp.Hurt, 0);
            ImGui.SameLine();
            if (ImGui.SmallButton("Kill"u8))
                game.SandboxSendCrewBench(c.Id, m.Uid, CrewBenchOp.Kill, 0);
            ImGui.SameLine();
            if (ImGui.SmallButton("Fire"u8))
                game.SandboxSendCrewBench(c.Id, m.Uid, CrewBenchOp.Fire, 0);
            ImGui.SameLine();
            if (ImGui.SmallButton("Reseed"u8))
                game.SandboxSendCrewBench(c.Id, m.Uid, CrewBenchOp.Reseed, 0);
            ImGuiSafe.SetItemTooltip("A new seed: their stats' spread and traits roll again (their name and face stay)."u8);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(w);
            if (ImGui.BeginCombo("##cbst"u8, "Go to station..."u8))
            {
                if (ImGui.Selectable("Stand down"u8))
                    game.SandboxSendCrewBench(c.Id, m.Uid, CrewBenchOp.Station, 255);
                for (var s = 0; s < _cbStationNames!.Length; s++)
                    if (ImGui.Selectable(_cbStationNames[s]))
                        game.SandboxSendCrewBench(c.Id, m.Uid, CrewBenchOp.Station, s);
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(w);
            if (ImGui.BeginCombo("##cbhome"u8, "Home power..."u8))
            {
                for (var f = 0; f < _cbPowerIds.Length; f++)
                    if (ImGui.Selectable(_cbPowerNames![f], _cbPowerIds[f] == m.Fac))
                        game.SandboxSendCrewBench(c.Id, m.Uid, CrewBenchOp.Home, _cbPowerIds[f]);
                ImGui.EndCombo();
            }
            BenchSlider(game, c, m.Uid, 0, m.Skill, 0, 255, CrewBenchOp.Skill, w);
            ImGui.SameLine();
            BenchSlider(game, c, m.Uid, 1, m.Xp, 0, 3000, CrewBenchOp.Xp, w);
            ImGui.SameLine();
            BenchSlider(game, c, m.Uid, 2, m.Mood, 0, 255, CrewBenchOp.Mood, w);
            ImGui.SameLine();
            BenchSlider(game, c, m.Uid, 3, m.Loyal, 0, 255, CrewBenchOp.Loyal, w);
            ImGui.Separator();
            ImGui.PopID();
        }
        ImGui.EndChild();
    }

    /// <summary>One of a hand's numbers: dragged here, sent to the host when let go.</summary>
    private void BenchSlider(Game game, Construct c, uint uid, int field, int now, int lo, int hi, CrewBenchOp op, float width)
    {
        var val = _cbDragUid == uid && _cbDragField == field ? _cbDragVal : now;
        ImGui.PushID(field);
        ImGui.SetNextItemWidth(width);
        if (ImGui.SliderInt("##cbv"u8, ref val, lo, hi, field switch { 0 => "Skill %d"u8, 1 => "Xp %d"u8, 2 => "Morale %d"u8, _ => "Loyalty %d"u8 }))
            (_cbDragUid, _cbDragField, _cbDragVal) = (uid, field, val);
        if (ImGui.IsItemDeactivatedAfterEdit())
            game.SandboxSendCrewBench(c.Id, uid, op, val);
        ImGuiSafe.SetItemTooltip(field switch
        {
            0 => "Skill (0-255): the base of all six stats, with their seed's spread, kind, rank and traits.",
            1 => "Experience: Green, Able at 300, Veteran at 1000, Old Hand at 2500.",
            2 => "Morale (0-255): under their line (their kind's, lowered by loyalty) they want off at the next dock; under half, their stats fall.",
            _ => "Loyalty (0-255): holds a low-morale hand on longer.",
        });
        ImGui.PopID();
    }
}
