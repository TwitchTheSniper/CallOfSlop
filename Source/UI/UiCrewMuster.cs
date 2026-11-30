using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The crew console's panel (docs/sandbox/crew.md; Program.SandboxCrewMuster.cs opens it). Roster: each hand aboard with their face, name,
/// rank, kind and job, their six stats, traits, morale, loyalty and share, what is wrong (hungry, no share lately), and Dismiss; the berths
/// and how many days of food and water the hold has. Sign on: the people at the station the ship is moored at (the host's hall,
/// Msg.CrewHall), each with what they ask (a signing and a share) and Sign on. A card's text is made when its roster or hall changes, not
/// each frame; faces come from <see cref="CrewPortraits"/>.
/// </summary>
public sealed partial class Ui
{
    public bool CrewMusterOpen { get; private set; }
    public ushort CrewMusterBody { get; private set; }
    /// <summary>Opened from a crew hiring bench (debug): the Sign on tab shows the bench's hall and hires free, and a Debug tab (UiCrewBench.cs).</summary>
    public bool CrewMusterBench { get; private set; }
    /// <summary>The window tool's pick of tab (0 Roster, 1 Sign on, 2 Debug; -1: the player's).</summary>
    public int CrewMusterTab = -1;

    private sealed class CrewCard
    {
        public uint Uid;
        public byte Slot;
        public string Face = "", Name = "", Line = "", Traits = "", Terms = "", Status = "";
        public readonly string[] StatText = new string[CrewPeople.StatCount];
        public readonly float[] Stat = new float[CrewPeople.StatCount];
        public float Mood = -1, Loyal = -1;
        public string MoodText = "", LoyalText = "";
        public bool Refuses, Prisoner;
    }

    private readonly List<CrewCard> _cmRoster = new(CrewWorld.MaxCrewPerBody), _cmHall = new(12);
    private int _cmRosterVer = -1, _cmHallVer = -1;
    private string _cmHeader = "", _cmHallHead = "";
    private double _cmHeaderAt;

    public void OpenCrewMuster(ushort body, bool bench = false)
    {
        (CrewMusterBody, CrewMusterOpen, CrewMusterBench) = (body, true, bench);
        _cmRosterVer = _cmHallVer = _cbRosterVer = -1;
    }

    public void CloseCrewMuster() => CrewMusterOpen = false;

    /// <summary>The panel (between NewFrame and Render). True while it stays open.</summary>
    public bool DrawCrewMuster(Game game, Construct c)
    {
        if (!CrewMusterOpen)
            return false;
        var open = true;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + vp.WorkSize.X * 0.5f, vp.WorkPos.Y + vp.WorkSize.Y * 0.5f), ImGuiCond.Appearing, new float2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new float2(MathF.Min(720 * _scale, vp.WorkSize.X * 0.95f), MathF.Min(620 * _scale, vp.WorkSize.Y * 0.9f)), ImGuiCond.Appearing);
        ImGui.SetNextWindowBgAlpha(0.96f);
        if (ImGui.Begin(CrewMusterBench ? "Crew hiring bench (debug)###crewmuster"u8 : "Crew###crewmuster"u8, ref open, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse))
        {
            if (ImGui.BeginTabBar("##cmtabs"u8))
            {
                if (ImGui.BeginTabItem("Roster"u8, CrewMusterTab == 0 ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
                {
                    DrawCrewRoster(game, c);
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("Sign on"u8, CrewMusterTab == 1 ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
                {
                    DrawCrewHall(game, c);
                    ImGui.EndTabItem();
                }
                if (CrewMusterBench && ImGui.BeginTabItem("Debug"u8, CrewMusterTab == 2 ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
                {
                    DrawCrewBench(game, c);
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
            CrewMusterTab = -1;
        }
        ImGui.End();
        if (!open)
            CloseCrewMuster();
        return CrewMusterOpen;
    }

    private void DrawCrewRoster(Game game, Construct c)
    {
        game.CrewRosters.TryGetValue(c.Id, out var v);
        if (v != null && v.Version != _cmRosterVer)
        {
            _cmRosterVer = v.Version;
            _cmRoster.Clear();
            foreach (var m in v.Members)
                _cmRoster.Add(CardOf(m));
        }
        var now = ImGui.GetTime();
        if (now - _cmHeaderAt > 1 || _cmHeader.Length == 0)
        {
            _cmHeaderAt = now;
            _cmHeader = CrewHeader(game, c, v);
        }
        ImGuiSafe.TextWrapped(_cmHeader);
        if (v is not { Own: true } && v is not { Prize: true })
        {
            ImGuiSafe.TextColored(Dim, "No hands aboard yet. Moor at a station and sign people on (the Sign on tab), or take a ship and sign its prisoners.");
            return;
        }
        if (v.Own && ImGui.SmallButton(v.HoldFire ? "Fire at will"u8 : "Hold fire"u8))
            game.SandboxSendCrewOrder(c.Id, 0, v.HoldFire ? CrewOrder.FireAtWill : CrewOrder.HoldFire);
        ImGui.Separator();
        if (ImGui.BeginChild("##cmroster"u8, new float2(0, 0)))
        {
            foreach (var card in _cmRoster)
            {
                ImGui.PushID((int)card.Uid);
                DrawCard(card);
                if (card.Prisoner)
                {
                    if (ImGui.SmallButton("Sign on (prisoner)"u8))
                        game.SandboxSendCrewOrder(c.Id, card.Uid, CrewOrder.Hire);
                }
                else if (v.Own && ImGui.SmallButton("Dismiss"u8))
                    game.SandboxSendCrewOrder(c.Id, card.Uid, CrewOrder.Dismiss);
                ImGui.Separator();
                ImGui.PopID();
            }
        }
        ImGui.EndChild();
    }

    private void DrawCrewHall(Game game, Construct c)
    {
        if (game.HallVersion != _cmHallVer)
        {
            _cmHallVer = game.HallVersion;
            _cmHall.Clear();
            // (the bench's hall and a station's share the one client hall: only the one this panel asked for is shown, or a card's slot would sign someone else)
            var mine = game.HallShip == c.Id && game.HallStation.StartsWith(Game.BenchHallName, StringComparison.Ordinal) == CrewMusterBench;
            if (mine)
                foreach (var x in game.Hall)
                    _cmHall.Add(CardOf(x));
            _cmHallHead = !mine ? "Asking the station..." : game.HallWhy.Length > 0 ? $"Nobody to sign on: {game.HallWhy}."
                : CrewMusterBench ? $"At {game.HallStation}: {game.Hall.Count}. Their signing and share are shown as play would ask them; the bench asks nothing."
                : $"Looking for a berth at {(game.HallStation.Length > 0 ? game.HallStation : "the station")} today: {game.Hall.Count}. A signing is paid off your tab with their power, or in goods from the hold.";
        }
        ImGuiSafe.TextWrapped(_cmHallHead);
        if (CrewMusterBench)
        {
            if (ImGui.SmallButton("Reroll"u8))
                game.SandboxSendCrewBench(c.Id, 0, CrewBenchOp.Reroll, 0);
            ImGui.SameLine();
            ImGuiSafe.TextColored(Dim, "The bench's hall: anyone, anywhere, signed free (pick the power on the Debug tab)."u8);
        }
        else if (ImGui.SmallButton("Ask again"u8))
            game.SandboxSendCrewOrder(c.Id, 0, CrewOrder.Hall);
        ImGui.Separator();
        if (ImGui.BeginChild("##cmhall"u8, new float2(0, 0)))
        {
            foreach (var card in _cmHall)
            {
                ImGui.PushID(card.Slot);
                DrawCard(card);
                if (CrewMusterBench)
                {
                    if (ImGui.SmallButton("Sign on (free)"u8))
                        game.SandboxSendCrewBench(c.Id, card.Slot, CrewBenchOp.HireSlot, 0);
                }
                else if (card.Refuses)
                    ImGuiSafe.TextColored(Dim, "Won't sign with you: their people don't think well enough of you.");
                else if (ImGui.SmallButton("Sign on"u8))
                    game.SandboxSendCrewOrder(c.Id, card.Slot, CrewOrder.Sign);
                ImGui.Separator();
                ImGui.PopID();
            }
        }
        ImGui.EndChild();
    }

    private static readonly float4 CmName = new(0.95f, 0.78f, 0.35f, 1f), CmWarn = new(0.95f, 0.45f, 0.35f, 1f);

    private void DrawCard(CrewCard card)
    {
        var face = 84 * _scale;
        var at = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        if (CrewPortraits.Want(card.Face, out var tex, out var uv0, out var uv1))
            dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, at, new float2(at.X + face, at.Y + face), new float2(uv0.X, uv0.Y), new float2(uv1.X, uv1.Y), new ImColor8(255, 255, 255, 255));
        else
            dl.AddRectFilled(at, new float2(at.X + face, at.Y + face), new ImColor8(70, 74, 78, 255));
        dl.AddRect(at, new float2(at.X + face, at.Y + face), new ImColor8(30, 32, 36, 255));
        ImGui.Dummy(new float2(face, face));
        ImGui.SameLine();
        ImGui.BeginGroup();
        ImGuiSafe.TextColored(CmName, card.Name);
        ImGuiSafe.TextColored(Dim, card.Line);
        var bw = 108 * _scale;
        for (var i = 0; i < CrewPeople.StatCount; i++)
        {
            if (i % 3 != 0)
                ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, Orange);
            ImGui.ProgressBar(card.Stat[i], new float2(bw, 0), card.StatText[i]);
            ImGui.PopStyleColor();
        }
        if (card.Mood >= 0)
        {
            ImGui.ProgressBar(card.Mood, new float2(bw, 0), card.MoodText);
            ImGui.SameLine();
            ImGui.ProgressBar(card.Loyal, new float2(bw, 0), card.LoyalText);
        }
        if (card.Traits.Length > 0)
            ImGuiSafe.TextWrapped(card.Traits);
        ImGuiSafe.TextWrapped(card.Terms);
        if (card.Status.Length > 0)
            ImGuiSafe.TextColored(CmWarn, card.Status);
        ImGui.EndGroup();
    }

    // ---- The cards' text ---------------------------------------------------------------------------------------------------------------

    private static CrewCard CardOf(in Game.RosterHand m)
    {
        var card = Person(m.Name, m.Seed, m.Fac, m.Skill, m.Xp);
        card.Uid = m.Uid;
        card.Prisoner = m.State == CrewState.Surrendered;
        var job = card.Prisoner ? "prisoner" : m.Job.ToString().ToLowerInvariant();
        card.Line = $"{card.Line} - {job} - health {m.Hp * 100 / 255}%";
        if (!card.Prisoner)
        {
            (card.Mood, card.Loyal) = (m.Mood / 255f, m.Loyal / 255f);
            (card.MoodText, card.LoyalText) = ($"Morale {m.Mood * 100 / 255}%", $"Loyalty {m.Loyal * 100 / 255}%");
            card.Terms = $"Share of the take: {CrewPeople.ShareOf(m.Seed, m.Fac, m.Xp)}%. Eats {CrewPeople.FoodOf(m.Seed, m.Fac)} {CrewPeople.T.FoodMat} and drinks {CrewPeople.T.WaterUnits} {CrewPeople.T.WaterMat} a day.";
            var bad = new List<string>(3);
            if (m.Unfed > 0)
                bad.Add($"went short of food or water ({m.Unfed} day{(m.Unfed == 1 ? "" : "s")})");
            if (m.Dry > CrewPeople.T.DryDays)
                bad.Add($"no share of a take for {m.Dry} days");
            var line = (CrewPeople.KindPeople(m.Fac)?.QuitMood ?? 0.25f) * (1 - 0.7f * m.Loyal / 255f);
            if (m.Mood / 255f < line)
                bad.Add("wants off at the next dock");
            card.Status = bad.Count > 0 ? string.Join("; ", bad) : "";
        }
        else
            card.Terms = "Held aboard. Signing them on costs their power's hire.";
        return card;
    }

    private static CrewCard CardOf(in Game.HallHand x)
    {
        var card = Person(CrewNames.Of(x.Name), x.Seed, x.Power, x.Skill, x.Xp);
        card.Slot = x.Slot;
        card.Refuses = x.Refuses;
        card.Terms = $"Asks a signing of {x.Signing} and a {x.Share}% share of the take; eats {CrewPeople.FoodOf(x.Seed, x.Power)} {CrewPeople.T.FoodMat} and drinks {CrewPeople.T.WaterUnits} {CrewPeople.T.WaterMat} a day, and wants a berth.";
        return card;
    }

    /// <summary>A person's card: name, rank and kind, stats and traits.</summary>
    private static CrewCard Person(string name, ushort seed, byte power, byte skill, ushort xp)
    {
        var t = CrewPeople.T;
        var card = new CrewCard { Face = name, Name = name };
        var kind = CrewPowers.KindOf(power)?.Name ?? "Independent";
        card.Line = $"{t.Ranks[CrewPeople.RankOf(xp)].Name} ({xp} xp) - {(kind == "Player Crew" ? "your own" : kind)}";
        for (var i = 0; i < CrewPeople.StatCount; i++)
        {
            var s = CrewPeople.Stat((CrewStat)i, seed, power, skill, xp);
            (card.Stat[i], card.StatText[i]) = (s / 100f, $"{CrewPeople.StatNames[i]} {s}");
        }
        var (a, b) = CrewPeople.TraitsOf(seed, power);
        var traits = new List<string>(2);
        foreach (var k in (ReadOnlySpan<int>)[a, b])
            if (k >= 0)
                traits.Add($"{t.Traits[k].Name}: {t.Traits[k].About}");
        card.Traits = string.Join("  ", traits);
        return card;
    }

    /// <summary>The roster's header: hands and berths, and the hold's food and water in crew days (the client's copy of the bins).</summary>
    private static string CrewHeader(Game game, Construct c, Game.CrewRosterView? v)
    {
        var t = CrewPeople.T;
        int hands = 0, eat = 0;
        if (v != null)
            foreach (var m in v.Members)
                if (m.State is not (CrewState.Dead or CrewState.Surrendered))
                {
                    hands++;
                    eat += CrewPeople.FoodOf(m.Seed, m.Fac);
                }
        var food = RecyclingTable.Current.IdOf(t.FoodMat);
        var water = RecyclingTable.Current.IdOf(t.WaterMat);
        long haveFood = 0, haveWater = 0;
        for (var i = 0; i < c.PartCount; i++)
                if (c.DefOf(i).IsBin && game.Constructs.StoreOf(c, i) is { Amount: > 0 } st)
                {
                    if (st.Material == food)
                        haveFood += st.Amount;
                    else if (st.Material == water)
                        haveWater += st.Amount;
                }
        var drink = hands * t.WaterUnits;
        string Days(long have, int per) => per <= 0 ? "-" : $"{have / per} day{(have / per == 1 ? "" : "s")}";
        return $"{hands} hand{(hands == 1 ? "" : "s")}, {v?.Berths ?? 0} berths (each bunk sleeps {t.BerthsPerBunk}). The hold: {haveFood} {t.FoodMat} ({Days(haveFood, eat)}), {haveWater} {t.WaterMat} ({Days(haveWater, drink)}). A crew day is {t.DayMinutes:0} minutes.";
    }
}
