using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// HUD and menus for game modes and ready-up: the warmup panel (who's ready, READY / FORCE START), the mode score in
/// the match bar, the objective panel, the team scoreboard, the results line, the loadout footer's READY button and
/// the lobby's mode picker. What a mode shows comes from its module (GameModeModule's HUD hooks); this draws it.
/// </summary>
public sealed partial class Ui
{
    private Settings? _hudSettings; // for key names in the match bar
    private readonly List<HudLine> _modeHudLines = new();


    private static float4 TeamRgba(byte team) => Rgba(GameModes.TeamColor(team));

    // ---- Lobby ------------------------------------------------------------------------------

    /// <summary>Compact game mode picker (the Single player screen; hosting: the lobby room's Match tab), with the rules underneath.</summary>
    private void ModePicker(Settings s)
    {
        var map = s.MapRandom ? null : Maps.Find(s.MapName);
        var mode = GameModeRegistry.Get(s.Mode);
        ImGui.SetNextItemWidth(260 * _scale);
        if (ImGui.BeginCombo("Game mode"u8, mode.Name))
        {
            foreach (var m in GameModeRegistry.ForMap(map)) // Zombies only on maps made for it; Dev-only modes on dev-pack maps
                if (ImGui.Selectable(m.Name, m.Id == s.Mode))
                    s.Mode = m.Id;
            ImGui.EndCombo();
        }
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 620 * _scale);
        if (!mode.Fits(map))
            ImGuiSafe.TextColored(Orange, mode.MapWarning);
        else
            ImGuiSafe.TextColored(Dim, mode.HasTimeLimit ? $"{mode.Rules()} {Game.MatchSeconds / 60:0} minutes max." : mode.Rules());
        ImGui.PopTextWrapPos();
        ScoreLimitPicker(s);
    }

    /// <summary>Score limit: Auto (scales with the player count, ScoreLimits.cs) or Fixed (the classic limits).</summary>
    private void ScoreLimitPicker(Settings s)
    {
        if (!ScoreLimits.HasLimit(s.Mode))
            return;
        ImGui.SetNextItemWidth(260 * _scale);
        if (ImGui.BeginCombo("Score limit"u8, ScoreLimits.ChoiceName(s.ScoreLimit)))
        {
            foreach (var c in new[] { ScoreLimitMode.Auto, ScoreLimitMode.Fixed })
                if (ImGui.Selectable(ScoreLimits.ChoiceName(c), c == s.ScoreLimit))
                    s.ScoreLimit = c;
            ImGui.EndCombo();
        }
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 620 * _scale);
        ImGuiSafe.TextColored(Dim, ScoreLimits.Describe(s.Mode, s.ScoreLimit));
        ImGui.PopTextWrapPos();
    }

    // ---- Loadout footer ------------------------------------------------------------------------

    /// <summary>The READY toggle in the loadout footer (warmup only). Returns true if it was drawn.</summary>
    private bool ReadyButton(Game game, float2 size)
    {
        if (!game.IsWarmup || game.Local is not { } me)
            return false;
        var ready = me.Ready;
        ImGui.PushStyleColor(ImGuiCol.Button, ready ? new float4(0.2f, 0.55f, 0.25f, 1f) : new float4(0.75f, 0.42f, 0.12f, 1f));
        if (ImGui.Button(ready ? "READY!###ready"u8 : "READY UP###ready"u8, size))
            game.ToggleReady();
        ImGui.PopStyleColor();
        ImGui.SameLine();
        return true;
    }

    // ---- HUD -----------------------------------------------------------------------------------

    /// <summary>Everything mode-related on the HUD (called every frame while a match is on).</summary>
    /// <summary>The bottom of the top centre hint plate this frame (0: none), so the SPECTATE note sits under it (Program.Spectate.cs).</summary>
    internal float ModeHudBottom;

    private void DrawModeHud(Game game, double now, float2 pos, float2 size, Settings settings)
    {
        ModeHudBottom = 0;
        if (game.IsWarmup)
            DrawReadyPanel(game, pos, size, settings);
        if (game.Phase != MatchPhase.Playing || game.Local is not { } me || PauseOpen || MenuOpen)
            return; // (not over the Esc menu)
        var lines = _modeHudLines; // (reused: no list per frame)
        lines.Clear();
        System.Numerics.Vector3? pointAt = null;
        game.Module.HudLines(game, me, lines, ref pointAt); // the mode's objective lines (the hill, the flags, the Gun Game ladder...)
        float? arrow = null;
        string? arrowText = null;
        if (pointAt is { } target)
            (arrow, arrowText) = Pointer(game, me, target);
        if (lines.Count == 0)
            return;

        var glass = !game.Module.ArenaExtras; // (Sandbox: the HUD's glass; the archived modes keep their faint box)
        ImGui.SetNextWindowPos(new float2(pos.X + size.X / 2, pos.Y + (glass ? 0 : 108 * _scale)), ImGuiCond.Always, new float2(0.5f, 0)); // (Sandbox: flush with the top; the archived modes: under their match bar)
        if (glass)
        {
            ImGui.SetNextWindowBgAlpha(0f);
            ImGui.SetNextWindowSizeConstraints(new float2(HudStripWidth * _scale, 0), new float2(float.MaxValue, float.MaxValue)); // (flush with the screen's top: Sean, 2026-11-30)
        }
        else
            ImGui.SetNextWindowBgAlpha(0.35f);
        if (ImGui.Begin("##modehud"u8, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize
                                       | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav))
        {
            foreach (var line in lines)
            {
                var color = line.Color;
                ImGuiSafe.TextColored(new float4(color.X, color.Y, color.Z, color.W), line.Text);
                if (line.Bar >= 0)
                    HudBar(line.Bar, color);
            }
            if (arrow is { } rel)
            {
                // Arrow pointing at the objective relative to where you're looking, then the distance.
                var s = 11 * _scale;
                var start = ImGui.GetCursorScreenPos();
                var c = start + new float2(s, s);
                float2 Rot(float x, float y) => c + new float2(x * MathF.Cos(rel) - y * MathF.Sin(rel), x * MathF.Sin(rel) + y * MathF.Cos(rel));
                ImDrawListExtensions.AddTriangleFilled(ImGui.GetWindowDrawList(), Rot(0, -s), Rot(s * 0.7f, s * 0.8f), Rot(-s * 0.7f, s * 0.8f),
                    new ImColor8(240, 150, 40, 255));
                ImGui.Dummy(new float2(s * 2, s * 2));
                ImGui.SameLine();
                ImGui.Text(arrowText ?? "");
            }
            if (glass)
                GlassBehindWindow(0f);
            ModeHudBottom = ImGui.GetWindowPos().Y + ImGui.GetWindowSize().Y;
        }
        ImGui.End();
    }

    /// <summary>
    /// A gauge on the end of the HUD line just written (a vehicle's charge): a dark track, filled to <paramref name="share"/> in the line's
    /// colour, its last fifth (the first 20% from empty) red, filled or not, so a driver sees the reserve coming (survival brief Q3).
    /// </summary>
    private void HudBar(float share, System.Numerics.Vector4 color)
    {
        ImGui.SameLine();
        var h = ImGui.GetTextLineHeight();
        var w = 110 * _scale;
        var at = ImGui.GetCursorScreenPos() + new float2(0, h * 0.2f);
        Gauge(ImGui.GetWindowDrawList(), at, at + new float2(w, h * 0.6f), share, color);
        ImGui.Dummy(new float2(w, h));
    }

    /// <summary>A charge gauge in a box (the HUD line's and the seat panel's): a dark track filled to the share, its first fifth red.</summary>
    private void Gauge(ImDrawListPtr dl, float2 at, float2 end, float share, System.Numerics.Vector4 color)
    {
        var w = end.X - at.X;
        var fifth = at.X + w * 0.2f;
        share = Math.Clamp(share, 0, 1);
        var fill = at.X + w * share;
        dl.AddRectFilled(at, end, new ImColor8(20, 22, 26, 200));
        dl.AddRectFilled(at, new float2(fifth, end.Y), new ImColor8(90, 24, 20, 220)); // (the reserve: dark red while charged past it)
        if (fill > at.X)
            dl.AddRectFilled(at, new float2(MathF.Min(fill, fifth), end.Y), new ImColor8(230, 60, 45, 255));
        if (fill > fifth)
            dl.AddRectFilled(new float2(fifth, at.Y), new float2(fill, end.Y),
                new ImColor8((byte)(color.X * 255), (byte)(color.Y * 255), (byte)(color.Z * 255), 255));
        dl.AddRect(at, end, new ImColor8(150, 150, 150, 160), 0, ImDrawFlags.None, _scale);
    }

    /// <summary>Screen angle (0 = straight ahead, positive = to the right) and distance text to a point.</summary>
    private static (float? Angle, string Text) Pointer(Game game, Player me, System.Numerics.Vector3 target)
    {
        var d = target - me.RenderPosition;
        var yaw = MathF.Atan2(d.X, -d.Z);
        var rel = World.WrapAngle(yaw - game.LookYaw);
        var dist = new System.Numerics.Vector2(d.X, d.Z).Length();
        var height = d.Y > 2f ? " (up)" : d.Y < -2f ? " (down)" : "";
        return (rel, $"{dist:0} m{height}");
    }

    /// <summary>Warmup: who's ready, the READY toggle and (host) FORCE START. Clickable while the mouse is free.</summary>
    private void DrawReadyPanel(Game game, float2 pos, float2 size, Settings settings)
    {
        ImGui.SetNextWindowPos(new float2(pos.X + 24 * _scale, pos.Y + size.Y * 0.3f), ImGuiCond.Always, new float2(0, 0));
        ImGui.SetNextWindowBgAlpha(0.6f);
        if (ImGui.Begin("##ready"u8, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings
                                     | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoMove))
        {
            var (ready, humans) = game.ReadyCount;
            ImGui.TextColored(Orange, "WARMUP"u8);
            ImGuiSafe.TextColored(Dim, $"{ready}/{humans} ready");
            ImGuiSafe.TextColored(new float4(0.9f, 0.9f, 0.92f, 1f), $"{World.Map.Name} - {game.Module.Name}"); // the map and mode being warmed up on
            if (game.IsTeamMode && game.Local is { Team: < 2 } mine)
                ImGuiSafe.TextColored(TeamRgba(mine.Team), game.ManualTeams ? $"You: {GameModes.TeamNames[mine.Team]} - TEAMS to switch" : $"You: {GameModes.TeamNames[mine.Team]}"); // TEAMS window: UiTeams.cs
            var lastTeam = (byte)254;
            foreach (var p in game.Players.Values.OrderBy(p => p.Team).ThenBy(p => p.Bot != null).ThenBy(p => p.Id))
            {
                if (game.IsTeamMode && p.Team < 2 && p.Team != lastTeam)
                {
                    lastTeam = p.Team; // a heading per team: the team list
                    ImGuiSafe.TextColored(TeamRgba(p.Team), $"{GameModes.TeamNames[p.Team].ToUpperInvariant()} ({game.Players.Values.Count(o => o.Team == p.Team)})");
                }
                var ok = p.Ready || p.Bot != null;
                ImGui.TextColored(ok ? Green : Red, ok ? "[x]"u8 : "[ ]"u8);
                ImGui.SameLine();
                ImGuiSafe.TextColored(Rgba(p.Color), (p.Id == game.LocalId ? $"{game.NameOf(p.Id)} (you)" : game.NameOf(p.Id)) + game.VoiceTag(p, Brutal.GlfwApi.Glfw.Time)); // talking / muted (GameVoice.cs)
            }
            var key = Keybinds.Name(settings.Bind(GameAction.Ready));
            if (game.Local is { } me && ImGui.Button(me.Ready ? $"NOT READY ({key})###rdy" : $"READY ({key})###rdy", new float2(180 * _scale, 0)))
                game.ToggleReady();
            if (game.IsServer && !game.Net.IsOffline && ImGui.Button("FORCE START"u8, new float2(180 * _scale, 0)))
                game.ForceStart();
            if (game.AutoStartIn > 0)
                ImGuiSafe.TextColored(Orange, $"Starting in {Math.Ceiling(game.AutoStartIn):0} s");
        }
        ImGui.End();
    }

    /// <summary>The match bar during the warmup.</summary>
    private void DrawWarmupBar(Game game, Settings? settings)
    {
        var (ready, humans) = game.ReadyCount;
        ImGui.PushFont(default, 32);
        ImGui.TextColored(Orange, "WAITING FOR PLAYERS"u8);
        ImGui.PopFont();
        var key = settings != null ? Keybinds.Name(settings.Bind(GameAction.Ready)) : "F3";
        if (game.Net.IsOffline)
            ImGuiSafe.TextColored(Dim, $"Pick your loadout, then READY or DEPLOY ({key}) to start.");
        else
            ImGuiSafe.TextColored(Dim, $"{ready}/{humans} ready - press {key} or click READY. The match starts when everyone is ready.");
        ImGuiSafe.TextColored(Dim, game.ModeGoalText);
    }

    /// <summary>The match bar while playing a mode with its own bar (team scores, Gun Game's ladder, Zombies' round). Returns false for the plain free-for-all bar.</summary>
    private bool DrawModeScoreBar(Game game, ReadOnlySpan<char> clock, int t)
    {
        if (DrawZombiesBar(game))
            return true; // the round instead of a clock (UiZombies.cs)
        var mode = game.Module;
        var solo = mode.TeamBased ? null : mode.ScoreBar(game);
        if (!mode.TeamBased && solo == null)
            return false;
        ImGui.PushFont(default, 24);
        if (!mode.Endless) // (Test Range: no clock, the match never ends)
        {
            ImGuiSafe.TextColored(t <= 60 ? Red : new float4(1, 1, 1, 1), clock);
            ImGui.SameLine(0, 24 * _scale);
        }
        if (mode.TeamBased)
        {
            ImGuiSafe.TextColored(TeamRgba(0), $"BLUE {game.TeamScore[0]}");
            ImGui.SameLine();
            ImGui.TextColored(Dim, "-"u8);
            ImGui.SameLine();
            ImGuiSafe.TextColored(TeamRgba(1), $"{game.TeamScore[1]} RED");
            ImGui.PopFont();
            var team = game.Local?.Team ?? Game.NoTeam;
            var limit = $"first to {game.ScoreLimit} {mode.ScoreUnit}";
            ImGuiSafe.TextColored(team < 2 ? TeamRgba(team) : Dim, team < 2 ? $"{mode.Name} - you're on {GameModes.TeamNames[team]} - {limit}" : $"{mode.Name} - {limit}");
        }
        else
        {
            var (big, sub) = solo!.Value;
            ImGuiSafe.TextColored(Orange, big);
            ImGui.PopFont();
            ImGuiSafe.TextColored(Dim, sub);
        }
        return true;
    }

    /// <summary>Scoreboard for team modes (grouped by team) and modes with their own columns (Gun Game: by ladder step). False: use the normal one.</summary>
    private bool DrawModeScoreboard(Game game, float2 size, float2 pos)
    {
        var mode = game.Module;
        if (mode is FreeForAllModule or TestRangeModule)
            return false; // the plain free-for-all scoreboard (kills and deaths)
        ImGui.SetNextWindowPos(new float2(pos.X + size.X / 2, pos.Y + size.Y * 0.3f), ImGuiCond.Always, new float2(0.5f, 0));
        ImGui.SetNextWindowSize(new float2(MathF.Min(ScoreboardWidth * _scale, size.X - 16 * _scale), 0));
        if (ImGui.Begin("Scoreboard"u8, ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGuiSafe.TextColored(Orange, $"SCOREBOARD - {ScoreboardModel.UpperName(mode)}");
            var heads = ScoreboardModel.Headers(mode, false); // Player, Level, the mode's two columns, Weapon, Status (no HP)
            if (ImGui.BeginTable("##modescores"u8, heads.Length, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV))
            {
                SetupScoreColumns(heads, false);
                ScoreboardModel.Rank(game, _scoreRanked);
                for (var g = 0; g < (mode.TeamBased ? 2 : 1); g++)
                {
                    var team = mode.TeamBased ? (byte)g : Game.NoTeam;
                    if (team < 2)
                    {
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        ImGuiSafe.TextColored(TeamRgba(team), $"{ScoreboardModel.TeamUpper[team]} TEAM   {game.TeamScore[team]}");
                    }
                    foreach (var p in _scoreRanked)
                    {
                        if (mode.TeamBased && p.Team != team)
                            continue;
                        ImGui.TableNextRow();
                        ImGui.TableNextColumn();
                        var tag = mode.ScoreboardTag(game, p);
                        var picked = mode.TeamBased && p.Bot == null && p.TeamChoice < 2; // * picked their team (UiTeams.cs)
                        ImGuiSafe.TextColored(Rgba(p.Color), $"{game.NameOf(p.Id)}{(p.Id == game.LocalId ? " (you)" : "")}{(tag.Length > 0 ? " " : "")}{tag}{(picked ? " *" : "")}{game.VoiceTag(p, Brutal.GlfwApi.Glfw.Time)}"); // talking / muted (GameVoice.cs)
                        ImGui.TableNextColumn();
                        DrawLevelCell(game, p);
                        var (cell1, cell2) = mode.ScoreboardCells(game, p);
                        ImGui.TableNextColumn();
                        ImGui.Text(cell1);
                        ImGui.TableNextColumn();
                        ImGui.Text(cell2);
                        ImGui.TableNextColumn();
                        ImGui.Text(p.WeaponDef.Name);
                        ImGui.TableNextColumn();
                        ImGuiSafe.TextColored(p.Alive ? Green : Red, ScoreboardModel.Status(p, false));
                    }
                }
                ImGui.EndTable();
            }
            if (game.ManualTeams)
                ImGui.TextColored(Dim, "* picked their team. Switch sides: Esc > TEAMS, or TEAMS on the loadout screen."u8);
        }
        ImGui.End();
        return true;
    }

    /// <summary>Results screen: the mode and, for team modes, the final team score (other modes: their own line, if any).</summary>
    private void DrawModeResultsLine(Game game)
    {
        var mode = game.Module;
        if (mode.TeamBased)
        {
            ImGuiSafe.TextColored(Dim, $"{mode.Name}:");
            ImGui.SameLine();
            ImGuiSafe.TextColored(TeamRgba(0), $"Blue {game.TeamScore[0]}");
            ImGui.SameLine();
            ImGui.TextColored(Dim, "-"u8);
            ImGui.SameLine();
            ImGuiSafe.TextColored(TeamRgba(1), $"{game.TeamScore[1]} Red");
            if (game.Local is { Team: < 2 } me)
            {
                ImGui.SameLine();
                ImGuiSafe.TextColored(Dim, $"  (you were {GameModes.TeamNames[me.Team]})");
            }
        }
        else if (mode.ResultsLine(game) is { } line)
            ImGuiSafe.TextColored(Dim, line);
    }
}
