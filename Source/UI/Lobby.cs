using Brutal.ImGuiApi;
using Brutal.Numerics;

using CallOfSlop.Platform.Steam;

namespace CallOfSlop;

public enum LobbyAction
{
    None,
    SinglePlayer,
    Host,
    Join,
    Quit,
}

public enum PauseAction
{
    None,
    Resume,
    Loadout,
    Leave,
    Quit,
    Suicide,
    BackToLobby, // the host: the lobby room now (HostControls.cs)
}

/// <summary>The lobby (main menu), the in-game pause menu and the shared settings panel.</summary>
public sealed partial class Ui
{
    /// <summary>One Low, Medium, High row of the Video settings.</summary>
    private static void VideoLevelRow(ReadOnlySpan<byte> title, string id, ref VideoLevel level)
    {
        ImGui.Text(title);
        var v = (int)level;
        for (var i = 0; i <= (int)VideoLevel.High; i++)
        {
            ImGui.SameLine();
            if (ImGui.RadioButton($"{(VideoLevel)i}##{id}", ref v, i))
                level = (VideoLevel)v;
        }
    }

    private enum Page
    {
        Main,
        Story, // (archived 2026-11-14 with the story: the page is gone, the value stays)
        SinglePlayer,
        Multiplayer,
        Settings,
        Music, // the music player (UiMusicPlayer.cs)
        Designers, // the DESIGNER hub: every designer, each with its icon (UiDesigners.cs)
    }

    private Page _page = Page.Main;
    public bool PauseOpen;
    private bool _pauseSettings;
    private ImInputString? _nameInput;
    private ImInputString? _addressInput;
    private int _portInput;

    private const ImGuiWindowFlags Panel = // (a scroll bar only when a big text size makes it taller than the screen: CenterNext)
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.AlwaysAutoResize;

    private void EnsureInputs(Settings s)
    {
        if (_nameInput != null)
            return;
        _nameInput = new ImInputString(32);
        ImGuiSafe.SetInput(_nameInput, s.Name);
        _addressInput = new ImInputString(128);
        ImGuiSafe.SetInput(_addressInput, s.JoinAddress);
        _portInput = s.Port;
        _serverNameInput = new ImInputString(33);
        ImGuiSafe.SetInput(_serverNameInput, s.ServerName);
        _masterInput = new ImInputString(256);
        ImGuiSafe.SetInput(_masterInput, s.MasterServer);
    }

    private ImInputString? _serverNameInput, _masterInput;
    private ServerBrowser? _browser;
    private int _mpTab; // 0 browser, 1 host, 2 direct

    /// <summary>A main-menu button's width in layout pixels. The main menu panel is this wide (text wraps at it, never widens it).</summary>
    internal const float MenuButtonWidth = 360;

    private bool BigButton(string label, float width = MenuButtonWidth)
    {
        ImGui.PushFont(FontHead, 24); // (the theme's title face: UiTheme.cs)
        var clicked = ImGui.Button(label, new float2(width * _scale, 52 * _scale));
        ImGui.PopFont();
        return clicked;
    }

    /// <summary>A <see cref="BigButton"/> as the screen's main action (amber, dark text: UiTheme.cs).</summary>
    private bool BigPrimary(string label, float width = MenuButtonWidth)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, ThAmber);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThAmberHot);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThAmber);
        ImGui.PushStyleColor(ImGuiCol.Text, ThAmberInk);
        var clicked = BigButton(label, width);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>A <see cref="BigButton"/> that leaves or ends something (dark red fill, red edge: UiTheme.cs).</summary>
    private bool BigDanger(string label, float width = MenuButtonWidth)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, ThBadFill);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, ThBadFillHot);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, ThBadFill);
        ImGui.PushStyleColor(ImGuiCol.Border, ThBad);
        var clicked = BigButton(label, width);
        ImGui.PopStyleColor(4);
        return clicked;
    }

    /// <summary>A <see cref="BigButton"/> in its own colour (BACK TO LOBBY green, CLOSE SERVER red).</summary>
    private bool BigButtonColored(string label, float4 color)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, color);
        var clicked = BigButton(label);
        ImGui.PopStyleColor();
        return clicked;
    }

    private void Title(string subtitle)
    {
        ImGui.PushFont(FontHead, 52);
        ImGui.TextColored(Orange, "CALL OF SLOP"u8);
        ImGui.PopFont();
        ImGuiSafe.TextColored(Dim, subtitle);
        ImGui.Spacing();
        ImGui.Spacing();
    }

    private void CenterNext(bool back = false)
    {
        var vp = ImGui.GetMainViewport();
        // Never taller than the screen less the credits line top and bottom (it scrolls instead, at big text sizes). A page with the
        // Back button keeps its panel under the button's strip at the top (UiBack.cs), centred in what is left.
        var foot = (16 + ImGui.GetStyle().FontSizeBase + 8) * _scale;
        var top = back ? MathF.Max(BackBand, foot) : foot;
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + vp.WorkSize.X / 2, vp.WorkPos.Y + (top + vp.WorkSize.Y - foot) / 2), ImGuiCond.Always, new float2(0.5f, 0.5f));
        ImGui.SetNextWindowSizeConstraints(new float2(0, 0), new float2(MathF.Max(vp.WorkSize.X - 16 * _scale, 1), MathF.Max(vp.WorkSize.Y - top - foot, 1)));
    }

    private static ReadOnlySpan<byte> Credits => "Built with the BRUTAL framework - Copyright (c) 2024 Ahwoo Limited - www.ahwoo.com/brutal"u8;

    private void Footer()
    {
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + vp.WorkSize.X / 2, vp.WorkPos.Y + vp.WorkSize.Y - 16 * _scale), ImGuiCond.Always, new float2(0.5f, 1f));
        if (ImGui.Begin("##credits"u8, Overlay))
        {
            // Smaller when it would run into the build's corner (a big text size on a narrow window).
            var room = vp.WorkSize.X - 2 * (ImGui.CalcTextSize(BuildInfo.Label).X + 40 * _scale);
            var wide = ImGui.CalcTextSize(Credits).X;
            var shrink = wide > room && room > 0;
            if (shrink)
                ImGui.PushFont(default, ImGui.GetStyle().FontSizeBase * MathF.Max(room / wide * 0.9f, 0.5f)); // (0.9: a pixel font's advances round up at small sizes)
            ImGuiSafe.TextColored(Dim, Credits);
            if (shrink)
                ImGui.PopFont();
        }
        ImGui.End();
        BuildCorner(); // this build's version, bottom-right (UiUpdates.cs)
    }

    private string? _nowPlayingName, _nowPlayingText;

    /// <summary>A subtle "Now playing" line in the bottom-left corner of the main menu.</summary>
    private void NowPlaying(Audio audio)
    {
        if (audio.Music.NowPlaying is not { } name || audio.Music.Volume <= 0f)
            return;
        if (!ReferenceEquals(name, _nowPlayingName))
        {
            _nowPlayingName = name;
            _nowPlayingText = $"Now playing: {name}";
        }
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + 16 * _scale, vp.WorkPos.Y + vp.WorkSize.Y - 44 * _scale), ImGuiCond.Always, new float2(0f, 1f)); // just above the credits line
        if (ImGui.Begin("##nowplaying"u8, Overlay))
            ImGuiSafe.TextColored(Dim, _nowPlayingText!); // track names are plain text, never formats
        ImGui.End();
    }

    // =====================================================================
    // Lobby
    // =====================================================================

    /// <summary>Draws the lobby. Returns what the player chose this frame.</summary>
    public LobbyAction DrawLobby(Settings s, string message, Audio audio)
    {
        EnsureInputs(s);
        var action = LobbyAction.None;
        if (_page != Page.Multiplayer && _browser != null)
        {
            _browser.Dispose(); // close the discovery socket when the browser isn't on screen
            _browser = null;
        }
        Footer();
        if (_page == Page.Main)
            NowPlaying(audio);
        if (_msOpen && _page is (Page.SinglePlayer or Page.Multiplayer))
        {
            DrawMapSelect(s, audio); // the map select screen replaces the lobby panel until it's closed (UiMapSelect.cs)
            return action;
        }
        _msOpen = false;
        if (_page == Page.Music)
        {
            DrawMusicPlayer(s, audio); // its own bigger panel (UiMusicPlayer.cs)
            return action;
        }

        CenterNext(_page != Page.Main);
        ImGui.SetNextWindowBgAlpha(0.88f);
        if (ImGui.Begin("##lobby"u8, Panel))
        {
            switch (_page)
            {
                case Page.Main:
                    Title("Survive, build, fight and fly. Alone or with friends.");
                    UpdateBanner(s); // "Update available" (UiUpdates.cs)
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + MenuButtonWidth * _scale); // long text wraps at the button width instead of widening the panel
                    if (message.Length > 0)
                    {
                        ImGuiSafe.TextColored(Red, message);
                        ImGui.Spacing();
                    }
                    if (WeaponSet.ErrorSummary is { } weaponErrors)
                    {
                        ImGuiSafe.TextColored(Red, weaponErrors); // long file paths
                        ImGui.Spacing();
                    }
                    ImGui.PopTextWrapPos();
                    // (Karl, 2026-11-14: Single player and Multiplayer, each Survival or Creative. The story, the arena modes'
                    // loadouts and the Zombies workbench preview are archived: docs/sandbox/SURVIVAL.md)
                    if (BigButton("SINGLE PLAYER"))
                        _page = Page.SinglePlayer;
                    if (BigButton("MULTIPLAYER"))
                        _page = Page.Multiplayer;
                    if (BigButton("DESIGNER"))
                        _page = Page.Designers; // the hub of every designer: ships, weapons, reactors... (UiDesigners.cs)
                    if (BigButton("APPEARANCE"))
                        OpenAppearance(); // your look and your hat (UiAppearance.cs)
                    if (BigButton("MUSIC PLAYER"))
                        OpenMusicPlayer(audio); // every track in the game (UiMusicPlayer.cs)
                    if (BigButton("SETTINGS"))
                        _page = Page.Settings;
                    ImGui.Spacing();
                    if (BigButton("QUIT"))
                        action = LobbyAction.Quit;
                    break;

                case Page.SinglePlayer:
                {
                    Title("Single player");
                    PlayStylePicker(s);
                    var savedWorld = DrawSinglePlayerWorld(s); // (a saved world brings its own map, mode and start: UiWorlds.cs)
                    if (!savedWorld)
                        StartPicker(s);
                    if (s.SandboxSurvival && !savedWorld)
                        DeathPicker(ref s.SandboxDeath, ref s.SandboxKeepPack); // (survival's death rules: GameSandboxDeath.cs)
                    if (!savedWorld && ShipGravityPicker(ref s.SandboxShipGravity))
                        s.Save(); // (felt gravity aboard: ShipGravity.cs)
                    s.Bots = 0;
                    ImGui.Spacing();
                    var problem = savedWorld ? null : StartMapProblem(s);
                    if (problem != null)
                        ImGuiSafe.TextColored(Orange, problem);
                    ImGui.BeginDisabled(problem != null);
                    var go = BigButton("START");
                    ImGui.EndDisabled();
                    if (go)
                    {
                        if (!savedWorld)
                            ApplyStartMap(s);
                        s.Save();
                        action = LobbyAction.SinglePlayer;
                    }
                    break;
                }

                case Page.Multiplayer:
                {
                    Title($"Multiplayer - up to {Game.MaxPeople} players over LAN or the internet (each map has its own limit)");
                    PlayStylePicker(s);
                    StartPicker(s);
                    var problem = StartMapProblem(s);
                    if (problem != null)
                        ImGuiSafe.TextColored(Orange, problem);
                    ImGui.BeginDisabled(problem != null);
                    var host = BigButton("HOST A GAME");
                    ImGui.EndDisabled();
                    if (host)
                    {
                        ApplyStartMap(s);
                        s.Bots = s.HostBots = 0;
                        s.Save();
                        action = LobbyAction.Host; // straight into your lobby (UiLobbyRoom.cs)
                        break;
                    }
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 640 * _scale);
                    ImGui.TextColored(Dim, "Hosting opens your lobby: pick or make a saved world there, then start. Friends join from the server browser or your invite code, and wake with you."u8);
                    ImGui.PopTextWrapPos();
                    ImGui.Spacing();
                    SteamLobbyPicker(s); // who finds the Steam lobby (with Steam running)
                    if (ImGui.BeginTabBar("##mp"u8))
                    {
                        if (ImGui.BeginTabItem("Server browser"u8))
                        {
                            _mpTab = 0;
                            ImGui.EndTabItem();
                        }
                        if (ImGui.BeginTabItem("Join by code or address"u8))
                        {
                            _mpTab = 2;
                            ImGui.EndTabItem();
                        }
                        ImGui.EndTabBar();
                    }
                    if (_mpTab != 0 && _browser != null)
                    {
                        _browser.Dispose();
                        _browser = null;
                    }
                    if (_mpTab == 0)
                        DrawServerBrowser(s, ref action);
                    else
                        DrawDirectJoin(s, ref action); // _mpTab 2 (1 was the old Host tab: hosting now opens the lobby straight away)
                    break;
                }

                case Page.Designers:
                    Title("Designer");
                    DrawDesignerHub(); // (UiDesigners.cs)
                    break;

                case Page.Settings:
                    Title("Settings");
                    SettingsPanel(s, audio);
                    break;
            }
        }
        ImGui.End();
        // Back to the main menu from the top-left corner, as on every page and designer (UiBack.cs). Settings saves on the way out,
        // and keeps Esc for itself (a key being bound).
        if (_page != Page.Main && action == LobbyAction.None
            && ScreenBack(_page == Page.Settings ? "Saves your settings and goes back to the main menu."u8 : "Back to the main menu. Key: Esc"u8, esc: _page != Page.Settings))
        {
            if (_page == Page.Settings)
                s.Save();
            _page = Page.Main;
        }
        if (action != LobbyAction.None && _browser != null)
        {
            _browser.Dispose();
            _browser = null;
        }
        return action;
    }

    /// <summary>Under HOST A GAME with Steam running: who finds the Steam lobby (Settings.SteamLobby; SteamLobbies.cs).</summary>
    private void SteamLobbyPicker(Settings s)
    {
        if (!SteamPlatform.Available)
            return;
        ImGui.Text("Steam lobby"u8);
        ImGui.SameLine(0, 20 * _scale);
        var kind = (int)Math.Min(s.SteamLobby, (byte)2);
        if (ImGui.RadioButton("Public##steamlobby"u8, kind == 2))
            kind = 2;
        ImGui.SameLine();
        if (ImGui.RadioButton("Friends##steamlobby"u8, kind == 1))
            kind = 1;
        ImGui.SameLine();
        if (ImGui.RadioButton("Invite only##steamlobby"u8, kind == 0))
            kind = 0;
        s.SteamLobby = (byte)kind;
        ImGuiSafe.TextColored(Dim, kind switch
        {
            2 => "Anyone on Steam sees your game in their server browser; friends can join from your profile.",
            1 => "Friends see your game on your profile and in their browser; others need an invite.",
            _ => "Only the friends you invite (the overlay, or the lobby's Invite button) can join over Steam.",
        });
        ImGui.Spacing();
    }

    /// <summary>Survival or Creative, Sandbox's two ways to play (the arena modes are archived: CLAUDE.md), with what each means.</summary>
    private void PlayStylePicker(Settings s)
    {
        s.Mode = GameMode.Sandbox;
        if (ImGui.RadioButton("Survival##playstyle"u8, s.SandboxSurvival))
            s.SandboxSurvival = true;
        ImGui.SameLine(0, 20 * _scale);
        if (ImGui.RadioButton("Creative##playstyle"u8, !s.SandboxSurvival))
            s.SandboxSurvival = false;
        ImGui.TextColored(Dim, s.SandboxSurvival
            ? "Gather, refine and make everything you build. No parts menu."u8
            : "Every part and blueprint on the Tab parts menu, free. Nothing to gather."u8);
        ImGui.Spacing();
    }

    /// <summary>
    /// A new world's start (Story/Starts, docs/story/STARTS.md), as a drop-down in the menus' order (it scrolls once the
    /// list outgrows its height; hovering a start shows what it is), and what the picked one is; an any-map start picks its
    /// map here.
    /// </summary>
    private void StartPicker(Settings s)
    {
        var offered = StoryStarts.Offered;
        var picked = StoryStarts.Picked(s.StoryStart);
        if (offered.Length > 1)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.Text("Start"u8);
            ImGui.SameLine(0, 14 * _scale);
            ImGui.SetNextItemWidth(360 * _scale);
            if (ImGui.BeginCombo("##start"u8, StartLabel(picked), ImGuiComboFlags.HeightLarge))
            {
                foreach (var st in offered)
                {
                    if (ImGui.Selectable($"{StartLabel(st)}##start{st.Id}", st == picked))
                        picked = st;
                    if (st == picked)
                        ImGui.SetItemDefaultFocus();
                    if (st.About.Length > 0 && ImGui.IsItemHovered())
                        ImGuiSafe.WrappedTooltip(st.About, 420 * _scale);
                }
                ImGui.EndCombo();
            }
        }
        s.StoryStart = picked.Id;
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 640 * _scale);
        ImGuiSafe.TextColored(Dim, picked.About);
        if (picked.Character.Length > 0 || picked.Background.Length > 0)
            ImGuiSafe.TextColored(Dim, picked.Background.Length > 0 ? $"{picked.Character}: {picked.Background}" : picked.Character);
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        if (picked.AnyMap)
            MapPicker(s);
    }

    /// <summary>A start's name in the Start drop-down, marked when it is a placeholder.</summary>
    private static string StartLabel(StoryStart st) => st.Placeholder ? $"{st.Name} (placeholder)" : st.Name;

    /// <summary>The start a new game plays (Settings.PlayedStartId).</summary>
    private static StoryStart PlayedStart(Settings s) => StoryStarts.Find(s.PlayedStartId) ?? StoryStarts.Default;

    /// <summary>Why START can't play the start picked (no Sandbox map for it), or null.</summary>
    private static string? StartMapProblem(Settings s)
    {
        var start = PlayedStart(s);
        if (!start.AnyMap)
            return Maps.Find(start.Map) is { Sandbox: not null } ? null : $"The {start.Name} start's world, {start.Map}, isn't in the Maps folder.";
        if (s.MapRandom)
            return "Pick one map for this start (Change map...): a new world goes on one map.";
        return Maps.Find(s.MapName) is { Sandbox: not null } ? null : $"{s.MapName} isn't a Survival and Creative map: Change map... to pick one that is.";
    }

    /// <summary>At START or HOST: the map the start plays on (its own planetoid, or the one picked).</summary>
    private static void ApplyStartMap(Settings s)
    {
        var start = PlayedStart(s);
        if (!start.AnyMap && Maps.Find(start.Map) is { Sandbox: not null } own)
            s.MapName = own.Name;
        s.MapRandom = false;
    }

    /// <summary>"8 / 16 players on Quarry" (or, random from a pack, how many of its maps take that many).</summary>
    private static string PlayerCountLine(Settings s, int players, int max)
    {
        if (!s.MapRandom)
            return $"{players} / {max} players on {s.MapName}";
        var pool = MapPack.RandomPool(s.MapPack, Maps.Packs, Maps.All); // the pack, or every pack for True Random
        var fit = pool.Count(m => m.MaxPlayers >= players);
        return $"{players} / {max} players - {(MapPack.IsTrueRandom(s.MapPack) ? "True Random" : "random")} from the {fit} of {pool.Count} maps that take {players}";
    }

    /// <summary>The server browser tab. Returns true if it already handled the rest of the page.</summary>
    private bool DrawServerBrowser(Settings s, ref LobbyAction action)
    {
        _browser ??= new ServerBrowser();
        _browser.Tick(s);
        var list = _browser.Servers.ToList();

        if (ImGui.Button("Refresh"u8))
            _browser.Refresh(s);
        ImGui.SameLine();
        ImGuiSafe.TextColored(Dim, _browser.Searching ? "Searching your network..." : $"{list.Count} game(s) found");
        ImGuiSafe.TextColored(Dim, _browser.MasterStatus.Length > 0
            ? $"Server lists: {_browser.MasterStatus}"
            : "Showing games on your network. Join a friend by invite code once and their server list is added for you (or add one in Settings > Multiplayer).");

        if (ImGui.BeginTable("##servers"u8, 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.ScrollY, new float2(820 * _scale, 300 * _scale)))
        {
            ImGui.TableSetupColumn("Server"u8, ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Map"u8, ImGuiTableColumnFlags.WidthFixed, 150 * _scale);
            ImGui.TableSetupColumn("Players"u8, ImGuiTableColumnFlags.WidthFixed, 90 * _scale);
            ImGui.TableSetupColumn("Ping"u8, ImGuiTableColumnFlags.WidthFixed, 70 * _scale);
            ImGui.TableSetupColumn(""u8, ImGuiTableColumnFlags.WidthFixed, 80 * _scale);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();
            foreach (var e in list)
            {
                var i = e.Info;
                var humans = i.Players - i.Bots;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGuiSafe.TextColored(e.VersionOk ? new float4(1, 1, 1, 1) : Dim, i.Name.Length > 0 ? i.Name : "(unnamed)");
                ImGui.SameLine();
                ImGuiSafe.TextColored(Dim, SourceLabel(e));
                var compat = BuildCompatText.Compare(i.Version, i.Build, ServerInfo.ProtocolVersion, BuildInfo.ReleaseVersion); // ServerBrowser.cs
                if (!e.VersionOk)
                    ImGuiSafe.TextColored(Red, $"{BuildCompatText.Describe(compat, i.Build)} (protocol {i.Version}, yours {ServerInfo.ProtocolVersion})");
                else if (compat == BuildCompat.OtherBuild)
                    ImGuiSafe.TextColored(Dim, BuildCompatText.Describe(compat, i.Build));
                ImGui.TableNextColumn();
                ImGuiSafe.TextColored(Maps.Find(i.MapName) != null ? new float4(1, 1, 1, 1) : Orange, i.MapName); // orange: you don't have this map
                ImGui.SameLine();
                ImGuiSafe.TextColored(Dim, GameModes.Short(i.Mode));
                ImGui.SameLine();
                ImGuiSafe.TextColored(i.Phase == MatchPhase.Lobby ? Green : Dim, PhaseLabel(i.Phase)); // "In lobby": join before it starts (UiLobbyRoom.cs)
                if (i.Rotation.Length > 0)
                    ImGuiSafe.TextColored(Orange, i.Rotation); // e.g. "True Random": the next maps come from every pack
                if (i.Gravity != 100)
                    ImGuiSafe.TextColored(Orange, Game.GravityLabel(i.Gravity)); // the host's gravity setting (GameGravity.cs)
                ImGui.TableNextColumn();
                ImGuiSafe.TextColored(i.Players >= i.MaxPlayers && i.Bots == 0 ? Red : new float4(1, 1, 1, 1), i.Bots > 0 ? $"{humans}/{i.MaxPlayers} +{i.Bots} bots" : $"{humans}/{i.MaxPlayers}");
                ImGui.TableNextColumn();
                if (e.SteamOnly)
                    ImGui.TextColored(Dim, "Steam"u8); // joined through the lobby: the relay picks the route
                else
                    ImGuiSafe.TextColored(e.PingMs < 80 ? Green : e.PingMs < 160 ? Orange : Red, $"{e.PingMs} ms");
                ImGui.TableNextColumn();
                if (!e.VersionOk)
                    ImGui.TextColored(Dim, "-"u8);
                else if (ImGui.Button($"Join##{e.Address}:{i.Port}"))
                {
                    s.JoinAddress = e.Address; // a Steam row: "steam:lobby:ID", joined through the lobby (Program.SteamNet.cs)
                    if (!e.SteamOnly)
                    {
                        s.Port = i.Port;
                        s.LearnMaster(ListLearner.FromInfo(e.Address, i)); // the host's server list, for next time
                    }
                    s.Save();
                    action = LobbyAction.Join;
                }
            }
            ImGui.EndTable();
        }
        if (list.Count == 0)
            ImGui.TextColored(Dim, SteamPlatform.Available
                ? "No games yet. Games on your network and public Steam lobbies show up here; friends' invites arrive through Steam."u8
                : "No games yet. Games hosted on your network show up here automatically; ask a friend for their address to use Join by address."u8);
        if (Program.SteamJoinStatus.Length > 0)
            ImGuiSafe.TextColored(Orange, Program.SteamJoinStatus);
        ImGui.Spacing();
        return false;
    }

    private void DrawDirectJoin(Settings s, ref LobbyAction action)
    {
        ImGui.SetNextItemWidth(420 * _scale);
        try
        {
            ImGui.InputTextWithHint("Invite code or address"u8, "ABCD-EFGH-JKMN-PQRS, or an IP such as 203.0.113.45"u8, _addressInput!);
        }
        catch (Exception ex)
        {
            ImGuiSafe.FieldFailed("address", ex);
        }
        var text = ImGuiSafe.Text(_addressInput!);
        var isInvite = InviteCode.LooksLikeInvite(text);
        if (!isInvite)
        {
            ImGui.SetNextItemWidth(200 * _scale);
            if (ImGui.InputInt("Port"u8, ref _portInput, 1, 100))
                _portInput = Math.Clamp(_portInput, 1024, 65535);
        }
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 640 * _scale);
        ImGuiSafe.TextColored(Dim, "Paste the invite code (or link) the host copied from their lobby, or type the address shown at the top-left of their screen (\"ip:port\" works too).");
        ImGui.PopTextWrapPos();
        if (_joinError.Length > 0)
            ImGuiSafe.TextColored(Red, _joinError);
        if (BigButton("JOIN GAME"))
        {
            if (InviteCode.TryParseJoin(text.Length > 0 ? text : "127.0.0.1", (ushort)_portInput, out var host, out var port, out var invite, out var error))
            {
                _joinError = "";
                s.JoinAddress = host;
                s.Port = port;
                if (invite is { } inv)
                    s.LearnMaster(ListLearner.FromInvite(inv)); // the host's server list: the group shares one without typing it
                else
                    _portInput = port;
                s.Save();
                action = LobbyAction.Join;
            }
            else
                _joinError = error;
        }
        ImGui.Spacing();
    }

    private string _joinError = "";

    /// <summary>
    /// The current map choice and "Change map...", which opens the map select screen (UiMapSelect.cs). The lobby
    /// background previews the choice (it tours the pack, or every pack, when random).
    /// </summary>
    private void MapPicker(Settings s)
    {
        ImGui.Text("Map"u8);
        ImGui.SameLine(0, 20 * _scale);
        ImGui.PushFont(default, 18);
        ImGuiSafe.TextColored(Orange, MapSelect.ChoiceText(s));
        ImGui.PopFont();
        if (ImGui.Button("Change map...##openmapselect"u8, new float2(200 * _scale, 0)))
            OpenMapSelect(s);
        ImGui.SameLine();
        if (ImGui.Button("Refresh maps"u8))
            _mapReloadMsg = (Maps.Reload().Summary, (Environment.TickCount64 / 1000.0) + 8);
        if (_mapReloadMsg is { } rm && (Environment.TickCount64 / 1000.0) < rm.Until)
            ImGuiSafe.TextColored(Dim, rm.Text);
        if (Maps.LoadErrors.Count > 0)
            ImGuiSafe.TextColored(Red,
                $"{Maps.LoadErrors.Count} map file(s) in the Maps folder didn't load: {Maps.LoadErrors[0]}{(Maps.LoadErrors.Count > 1 ? " (more in callofslop.log)" : "")}");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 640 * _scale);
        if (!s.MapRandom && Maps.Find(s.MapName) is { } chosen)
            ImGuiSafe.TextColored(Dim, $"{chosen.SizeLabel}, up to {chosen.MaxPlayers} players. {chosen.Description}");
        else if (MapPack.IsTrueRandom(s.MapPack))
            ImGuiSafe.TextColored(Dim, $"A random one of {MapPack.TrueRandomPool(Maps.Packs, Maps.All).Count} maps from every pack each time (Dev test maps left out). After a match, players vote on the next one from any pack.");
        else if (Maps.FindPack(s.MapPack) is { } pack)
            ImGuiSafe.TextColored(Dim, $"A random one of the {pack.Maps.Count} maps in {pack.Name} each time. After a match, players vote on the next one from the same pack.");
        else
            ImGuiSafe.TextColored(Dim, $"The pack '{s.MapPack}' isn't in the Maps folder, so it's a random one of all {Maps.All.Length} maps. Change map to pick a pack.");
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
    }

    /// <summary>Shown under a bot slider at 0: what a match with nobody else in it does.</summary>
    private void TestModeHint()
    {
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + 560 * _scale);
        ImGui.TextColored(Orange, "No bots (test mode): while you're alone the match clock stops and nobody can win, so try anything for as long as you like."u8);
        ImGui.PopTextWrapPos();
    }

    private void DifficultyPicker(ref BotDifficulty d)
    {
        var v = (int)d;
        ImGui.Text("Difficulty"u8);
        ImGui.SameLine();
        ImGui.RadioButton("Easy"u8, ref v, 0);
        ImGui.SameLine();
        ImGui.RadioButton("Normal"u8, ref v, 1);
        ImGui.SameLine();
        ImGui.RadioButton("Hard"u8, ref v, 2);
        ImGui.SameLine();
        ImGui.RadioButton("Insane"u8, ref v, 3);
        d = (BotDifficulty)v;
    }

    /// <summary>Settings controls shared by the lobby and the pause menu. Changes apply live.</summary>
    // ---- Keybind capture (driven by Program's key/mouse callbacks) -------------------
    public GameAction? Rebinding;
    /// <summary>Which of <see cref="Rebinding"/>'s bindings the next key goes to (0 is the primary; Keybinds.Slots).</summary>
    public int RebindSlot;
    public double RebindStarted;

    /// <summary>A Controls button's action, done after the table is drawn (the 2026-11-07 rule: an ImGui button only notes its action).</summary>
    internal enum BindEdit : byte { None, Clear, Reset }

    private (BindEdit Edit, GameAction Action, int Slot) _bindEdit;

    /// <summary>The self-test's click on a Controls button (applied on the next draw, as a click is).</summary>
    internal void BindEditTest(BindEdit edit, GameAction a, int slot) => _bindEdit = (edit, a, slot);

    /// <summary>Settings > Controls: each action's bindings side by side, a clear button on each, a warning on a key two live actions share.</summary>
    internal void ControlsSettings(Settings s)
    {
        ImGui.TextColored(Dim, "Click a binding, then press a key or mouse button (Esc cancels). x clears it. Any of an action's bindings works it."u8);
        ImGui.TextColored(Dim, "Sandbox keys only work in Sandbox, so they can share a key with one that only works in the other modes. Sandbox keys may be Shift + a key."u8);
        var clashes = 0;
        for (var i = 0; i < s.Binds.Length; i++)
            if (Keybinds.ClashAt(s.Binds, i) >= 0)
                clashes++;
        if (clashes > 0)
            ImGuiSafe.TextColored(Red, $"{clashes} binding(s) share a key with another action live at the same time (in red): both act on that key.");
        if (ImGui.BeginTable("##binds"u8, 1 + Keybinds.Slots, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV))
        {
            ImGui.TableSetupColumn("Action"u8, ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Primary"u8, ImGuiTableColumnFlags.WidthFixed, 170 * _scale);
            ImGui.TableSetupColumn("Second"u8, ImGuiTableColumnFlags.WidthFixed, 170 * _scale);
            ImGui.TableSetupColumn("Third"u8, ImGuiTableColumnFlags.WidthFixed, 170 * _scale);
            ImGui.TableHeadersRow();
            // Everything but Sandbox first, then the Sandbox keys under their own heading (Keybinds.Context).
            for (var n = 0; n < 2 * (int)GameAction.COUNT; n++)
            {
                var i = n % (int)GameAction.COUNT;
                var action = (GameAction)i;
                if ((Keybinds.Context(action) is Keybinds.BindContext.Sandbox or Keybinds.BindContext.Seat or Keybinds.BindContext.Spider) != (n >= (int)GameAction.COUNT) || Keybinds.Removed(action))
                    continue;
                if (action == Keybinds.FirstSandboxAction)
                {
                    // (the heading row, once, before the first Sandbox action)
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextColored(Orange, "Sandbox"u8);
                    for (var c = 0; c < Keybinds.Slots; c++)
                        ImGui.TableNextColumn();
                }
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.Text(Keybinds.Label(action));
                for (var slot = 0; slot < Keybinds.Slots; slot++)
                {
                    ImGui.TableNextColumn();
                    var at = Keybinds.At(action, slot);
                    var code = s.Binds[at];
                    var waiting = Rebinding == action && RebindSlot == slot;
                    var clash = waiting ? -1 : Keybinds.ClashAt(s.Binds, at);
                    if (waiting)
                        ImGui.PushStyleColor(ImGuiCol.Button, Orange);
                    if (clash >= 0)
                        ImGui.PushStyleColor(ImGuiCol.Text, Red);
                    var label = waiting ? $"press a key...##bind{slot}_{i}" : $"{Keybinds.Name(code)}##bind{slot}_{i}";
                    var clearW = code != Keybinds.Unbound && !waiting ? ImGui.GetFrameHeight() : 0;
                    if (ImGui.Button(label, new float2(clearW > 0 ? -clearW - ImGui.GetStyle().ItemSpacing.X : -1, 0)) && !waiting)
                    {
                        Rebinding = action;
                        RebindSlot = slot;
                        RebindStarted = Brutal.GlfwApi.Glfw.Time;
                    }
                    if (clash >= 0)
                    {
                        ImGui.PopStyleColor();
                        ImGuiSafe.SetItemTooltip($"{Keybinds.Name(code)} is also on: {Keybinds.Label((GameAction)clash)}. Both act on it.");
                    }
                    if (waiting)
                        ImGui.PopStyleColor();
                    if (clearW > 0)
                    {
                        ImGui.SameLine();
                        if (ImGui.Button($"x##clear{slot}_{i}", new float2(clearW, 0)))
                            _bindEdit = (BindEdit.Clear, action, slot);
                    }
                }
            }
            ImGui.EndTable();
        }
        ImGui.TextColored(Dim, "Esc (menu) and the mouse wheel (swap weapon) are fixed."u8);
        if (ImGui.Button("Reset to defaults"u8))
            _bindEdit = (BindEdit.Reset, default, 0);
        BindsApply(s);
    }

    /// <summary>Does the Controls button noted this frame (after the table: no list changes while it is drawn).</summary>
    private void BindsApply(Settings s)
    {
        var (edit, action, slot) = _bindEdit;
        _bindEdit = default;
        switch (edit)
        {
            case BindEdit.Clear:
                Keybinds.Clear(s.Binds, action, slot);
                if (Rebinding == action && RebindSlot == slot)
                    Rebinding = null;
                break;
            case BindEdit.Reset:
                Keybinds.Defaults.CopyTo(s.Binds, 0);
                Rebinding = null;
                break;
        }
    }
    private float _pendingUiScale = -1;

    private static readonly int[] TimeSpeedChoices = [10, 100, 1000, 10_000, 100_000, 1_000_000];
    private static readonly string[] TimeSpeedLabels = ["10x", "100x", "1000x", "10000x", "100000x", "1000000x"];

    /// <summary>Settings > Gameplay: how ships travel between planets (Karl, 2026-11-16). Host settings: in a joined game the host's count.</summary>
    private void GameplaySettings(Settings s, float w)
    {
        ImGui.SeparatorText("Travel between planets"u8);
        ImGui.TextColored(Dim, "These are the host's: in a game you joined, the host's settings fly the ships."u8);
        ImGui.SetNextItemWidth(w);
        var fuel = s.TripFuelPercent;
        if (ImGui.SliderInt("Trip fuel"u8, ref fuel, Game.TripFuelLeast, Game.TripFuelMost, "%d%% of the tank"u8))
            s.TripFuelPercent = Math.Clamp(fuel, Game.TripFuelLeast, Game.TripFuelMost);
        if (ImGui.IsItemDeactivatedAfterEdit())
            s.Save();
        ImGui.TextColored(Dim, "How much of a ship's fuel an order to another planet may burn. More fuel is a quicker trip; less leaves more for the way home. A ship plans its trip when it leaves, so a change counts from the next order."u8);
        ImGui.Spacing();
        ImGui.SetNextItemWidth(w);
        var use = s.SpaceFuelPercent;
        if (ImGui.SliderInt("Fuel use in space"u8, ref use, Game.SpaceFuelLeast, 100, "%d%%"u8))
            s.SpaceFuelPercent = Math.Clamp(use, Game.SpaceFuelLeast, 100);
        if (ImGui.IsItemDeactivatedAfterEdit())
            s.Save();
        ImGuiSafe.TextColored(Dim, $"How much fuel thrusters burn in space. Less fuel per burn is more speed change from a tank, so trips between planets are quicker and reach further: a Magpie carries about {26 * 100 / Math.Max(1, s.SpaceFuelPercent)} km/s at {s.SpaceFuelPercent}%. Flight in the air is unchanged.");
        ImGui.Spacing();
        var at = Array.IndexOf(TimeSpeedChoices, s.TimeSpeedMost);
        if (at < 0)
            at = TimeSpeedChoices.Length - 1;
        ImGui.SetNextItemWidth(w);
        if (ImGui.BeginCombo("Fastest time speed"u8, TimeSpeedLabels[at]))
        {
            for (var k = 0; k < TimeSpeedChoices.Length; k++)
                if (ImGui.Selectable(TimeSpeedLabels[k], k == at))
                {
                    s.TimeSpeedMost = TimeSpeedChoices[k];
                    s.Save();
                }
            ImGui.EndCombo();
        }
        ImGui.TextColored(Dim, "The fastest the command view (Home) may run time while ships coast. Time runs at 1x while any ship in space burns, and slows by itself before an ordered ship's next burn."u8);
    }

    private void SettingsPanel(Settings s, Audio audio)
    {
        EnsureInputs(s);
        var w = 320 * _scale;
        var panel = new float2(760 * _scale, MathF.Min(560 * _scale, ImGui.GetMainViewport().WorkSize.Y * 0.6f));

        if (!ImGui.BeginTabBar("##settings_tabs"u8))
            return;

        // ---- Player ----------------------------------------------------------------
        if (ImGui.BeginTabItem("Player"u8))
        {
            ImGui.BeginChild("##player"u8, panel);
            ImGui.PushTextWrapPos(0); // help lines wrap at the panel's edge at any text size
            ImGui.SetNextItemWidth(w);
            try
            {
                if (ImGui.InputText("Name"u8, _nameInput!))
                    s.Name = Settings.Clean(ImGuiSafe.Text(_nameInput!));
            }
            catch (Exception ex)
            {
                ImGuiSafe.FieldFailed("player name", ex);
            }
            ImGui.TextColored(Dim, "Name changes apply to your next match."u8);
            if (SteamPlatform.Available)
            {
                ImGui.Checkbox("Use my Steam name"u8, ref s.SteamName);
                ImGuiSafe.TextColored(Dim, $"Steam: {SteamPlatform.PersonaName} (App ID {SteamPlatform.AppId})");
            }
            else if (SteamPlatform.State == SteamState.Unavailable)
                ImGuiSafe.TextColored(Dim, $"Steam: unavailable ({SteamPlatform.Reason})");
            ImGui.SetNextItemWidth(w);
            ImGui.SliderFloat("Mouse sensitivity"u8, ref s.Sensitivity, 0.1f, 4f, "%.2fx"u8);
            ImGui.Checkbox("Invert mouse Y"u8, ref s.InvertY);
            ImGui.Checkbox("Spider shell: keep the horizon level"u8, ref s.SpiderLevel); // (else its view rolls with the wall or ceiling it walks on)
            ImGui.SetNextItemWidth(w);
            ImGui.SliderFloat("Field of view"u8, ref s.Fov, 60f, 110f, "%.0f deg"u8);
            ImGui.Checkbox("Show network stats"u8, ref s.ShowNetStats);

            // Where the saves live (SavePaths.cs): they carry over to new builds automatically.
            ImGui.Spacing();
            ImGui.SeparatorText("Saves"u8);
            ImGuiSafe.TextColored(Dim, $"Save folder: {SavePaths.Folder}");
            if (ImGui.Button("Open save folder"u8))
                SavePaths.OpenFolder();
            ImGui.SameLine();
            ImGui.TextColored(Dim, "Loadouts and settings carry over to new builds."u8);
            if (SavePaths.Warning is { } saveWarning)
                ImGuiSafe.TextColored(Red, saveWarning);
            UpdateSettings(s); // Updates: check at startup, Check for updates (UiUpdates.cs)
            ImGui.PopTextWrapPos();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        // ---- Gameplay: travel between planets (host settings: GameNavTrip.cs) ------------------
        if (ImGui.BeginTabItem("Gameplay"u8))
        {
            ImGui.BeginChild("##gameplay"u8, panel);
            ImGui.PushTextWrapPos(0);
            GameplaySettings(s, w);
            ImGui.PopTextWrapPos();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        // ---- Multiplayer: server lists, invite links (UiInvite.cs) ------------------------
        if (ImGui.BeginTabItem("Multiplayer"u8))
        {
            ImGui.BeginChild("##mpsettings"u8, panel);
            MultiplayerSettings(s, w);
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        // ---- Controls ----------------------------------------------------------------
        if (ImGui.BeginTabItem("Controls"u8))
        {
            ImGui.BeginChild("##controls"u8, panel);
            ControlsSettings(s);
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        // ---- Tool wheel --------------------------------------------------------------
        if (ImGui.BeginTabItem("Tool wheel"u8))
        {
            ImGui.BeginChild("##toolwheel"u8, panel);
            try
            {
                DrawToolWheelEditor(s);
            }
            catch (Exception ex)
            {
                // (never the game's end: ImGui's error recovery closes what was left open, and the lists are made again)
                Console.WriteLine($"[ui] tool wheel screen: {ex}");
                _twSeenStamp = -1;
            }
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        // ---- Video -------------------------------------------------------------------
        if (ImGui.BeginTabItem("Video"u8))
        {
            ImGui.BeginChild("##video"u8, panel);
            ImGui.PushTextWrapPos(0); // help lines wrap at the panel's edge at any text size
            ImGui.Text("Display mode"u8);
            var mode = (int)s.Display;
            var changed = ImGui.RadioButton("Windowed"u8, ref mode, 0);
            ImGui.SameLine();
            changed |= ImGui.RadioButton("Borderless fullscreen"u8, ref mode, 1);
            ImGui.SameLine();
            changed |= ImGui.RadioButton("Fullscreen"u8, ref mode, 2);
            if (changed)
            {
                s.Display = (DisplayMode)mode;
                s.DisplayDirty = true;
            }

            // Resolutions the primary monitor supports (largest first).
            var modes = MonitorResolutions();
            var current = $"{s.Width} x {s.Height}";
            ImGui.Spacing();
            ImGui.BeginDisabled(s.Display == DisplayMode.Borderless);
            ImGui.SetNextItemWidth(w);
            if (ImGui.BeginCombo("Resolution"u8, current))
            {
                foreach (var (rw, rh) in modes)
                {
                    if (ImGui.Selectable($"{rw} x {rh}", rw == s.Width && rh == s.Height))
                    {
                        s.Width = rw;
                        s.Height = rh;
                        s.DisplayDirty = true;
                    }
                }
                ImGui.EndCombo();
            }
            ImGui.EndDisabled();
            ImGuiSafe.TextColored(Dim, s.Display switch
            {
                DisplayMode.Borderless => "Borderless always uses your monitor's native resolution.",
                DisplayMode.Fullscreen => "Exclusive fullscreen switches your monitor to this resolution.",
                _ => "Window size. You can also drag the window edges.",
            });

            ImGui.Spacing();
            TextSizeControl(s, w); // (UiTextSize.cs)

            ImGui.Spacing();
            SubtitleControls(s, w); // (UiSubtitles.cs)

            ImGui.Spacing();
            ImGui.Text("HUD width"u8);
            var hud = (int)s.HudWidth;
            for (var i = 0; i <= (int)HudWidth.Full; i++)
            {
                if (i > 0)
                    ImGui.SameLine();
                if (ImGui.RadioButton($"{HudLayout.Label((HudWidth)i)}##hud", ref hud, i))
                    s.HudWidth = (HudWidth)hud;
            }
            ImGui.TextColored(Dim, "On ultra-wide monitors, keeps the in-match HUD in a centred area this wide. The crosshair is always centred."u8);

            ImGui.Spacing();
            ImGui.Text("Name tags"u8);
            var tagMode = (int)s.NameTags;
            for (var i = 0; i <= (int)NameTagMode.Off; i++)
            {
                if (i > 0)
                    ImGui.SameLine();
                if (ImGui.RadioButton($"{NameTagRules.Label((NameTagMode)i)}##nametags", ref tagMode, i))
                    s.NameTags = (NameTagMode)tagMode;
            }
            ImGui.SameLine();
            ImGui.Checkbox("Teammate health bars"u8, ref s.NameTagHealth);
            ImGui.TextColored(Dim, "Names over heads. Teammates show within 60 m, through walls. Enemies show only while you aim at one you can see (40 m)."u8);

            ImGui.Spacing();
            ImGui.SetNextItemWidth(w);
            ImGui.SliderInt("Head bob"u8, ref s.HeadBob, 0, 100, "%d%%"u8, ImGuiSliderFlags.AlwaysClamp);
            ImGui.TextColored(Dim, "How much the camera bobs as you walk and sprint. At 0 the view stays perfectly steady. Never affects your aim."u8);

            ImGui.Spacing();
            ImGui.Text("Foliage"u8);
            var foliage = (int)s.FoliageQuality;
            for (var i = 0; i <= (int)FoliageQuality.High; i++)
            {
                if (i > 0)
                    ImGui.SameLine();
                if (ImGui.RadioButton($"{(FoliageQuality)i}##foliage", ref foliage, i))
                    s.FoliageQuality = (FoliageQuality)foliage;
            }
            ImGui.TextColored(Dim, "Grass, bushes and tree tops on maps that have them. Lower it for more fps. Tree trunks are always there (they stop bullets)."u8);

            ImGui.Spacing();
            ImGui.Text("Sky quality"u8);
            var skyQ = (int)s.SkyQuality;
            for (var i = 0; i <= (int)SkyQuality.High; i++)
            {
                if (i > 0)
                    ImGui.SameLine();
                if (ImGui.RadioButton($"{(SkyQuality)i}##sky", ref skyQ, i))
                    s.SkyQuality = (SkyQuality)skyQ;
            }
            ImGui.TextColored(Dim, "Maps with a sky: Low draws the gradient, sun and moon; High adds drifting clouds and stars."u8);

            ImGui.Spacing();
            VideoLevelRow("Materials"u8, "materials", ref s.Materials);
            if (s.Materials > VideoLevel.Low)
            {
                ImGui.Checkbox("Edge bevels##mat"u8, ref s.EdgeBevels);
                ImGui.SameLine();
                ImGui.Checkbox("Material contrast##mat"u8, ref s.MaterialContrast);
            }
            ImGui.TextColored(Dim, "Parts and props: Low is the plain look. Medium adds metal, wood, rubber and glass that catch the sun and the sky, worn edges and rust on hurt parts. High adds fine surface detail up close. Edge bevels give every part's edges a thin highlight, so panels stand apart. Material contrast gives paint a satin sheen and dark frames and rubber a rougher, flatter finish."u8);
            VideoLevelRow("Particles"u8, "particles", ref s.Particles);
            ImGui.TextColored(Dim, "Flames, smoke, sparks, dust and blasts: how many at once."u8);
            VideoLevelRow("Post effects"u8, "post", ref s.PostEffects);
            if (s.PostEffects > VideoLevel.Low)
            {
                ImGui.Checkbox("Bloom##post"u8, ref s.Bloom);
                ImGui.SameLine();
                ImGui.Checkbox("Heat haze##post"u8, ref s.HeatHaze);
                if (s.PostEffects == VideoLevel.High)
                {
                    ImGui.SameLine();
                    ImGui.Checkbox("Ambient occlusion##post"u8, ref s.AmbientOcclusion);
                    if (s.AmbientOcclusion)
                    {
                        var aoStyle = s.AoClassic ? 0 : 1;
                        ImGui.Text("Ambient occlusion style"u8);
                        ImGui.SameLine();
                        if (ImGui.RadioButton("Classic##aostyle"u8, ref aoStyle, 0))
                            s.AoClassic = true;
                        ImGui.SameLine();
                        if (ImGui.RadioButton("Clean##aostyle"u8, ref aoStyle, 1))
                            s.AoClassic = false;
                        ImGui.SliderFloat("Shade strength##ao"u8, ref s.AoStrength, 0.25f, 2f, "%.2fx"u8);
                        ImGui.SliderFloat("Shade reach##ao"u8, ref s.AoRadius, 0.3f, 2.5f, "%.1f m"u8);
                    }
                }
            }
            ImGui.TextColored(Dim, "Low: none. Medium: a glow round lamps, flames and screens, and heat haze over flames. High: a wider glow, and soft shade in corners."u8);
            if (s.PostEffects > VideoLevel.Low && s.Bloom)
                ImGui.SliderFloat("Bloom strength##post"u8, ref s.BloomStrength, 0.2f, 2f, "%.2fx"u8);
            ImGui.Checkbox("Contact shadows##post"u8, ref s.ContactShadows);
            ImGui.TextColored(Dim, "A soft shadow on the ground under ships and vehicles, darker the closer they sit."u8);
            VideoLevelRow("Sun shadows"u8, "sunshadows", ref s.SunShadows);
            ImGui.TextColored(Dim, "Ships and vehicles near you cast the sun's shadow on the ground, buildings and each other. Low: off. Medium: soft edges. High: sharper detail, a little slower."u8);
            VideoLevelRow("World shadows"u8, "worldshadows", ref s.WorldShadows);
            ImGui.TextColored(Dim, "On planets, hills, trees and rocks cast the sun's shadow (and shafts of light through the fog). Low: off. Medium: 400 m round you. High: 640 m, sharper."u8);
            ImGui.SliderFloat("Key light"u8, ref s.KeyLight, 0.7f, 1.6f, "%.2fx"u8);
            ImGui.TextColored(Dim, "How strong the sun is against the sky's light: higher gives harder light and deeper shade."u8);
            ImGui.Checkbox("Dark interiors"u8, ref s.DarkInteriors);
            ImGui.TextColored(Dim, "Rooms shut inside ships and vehicles get no daylight: dark but for their own lamps. A little slower."u8);
            ImGui.Checkbox("Eye adjustment"u8, ref s.EyeAdjust);
            ImGui.TextColored(Dim, "Your eyes get used to the dark: walking into an unlit room the picture slowly brightens a little, and back out into daylight it settles again quickly. Daylight looks the same either way."u8);
            VideoLevelRow("Lamp shadows"u8, "lampshadows", ref s.LampShadows);
            ImGui.TextColored(Dim, "Walls, floors and shut doors keep a lamp's light in its own room. Low: off. Medium: the 8 nearest lamps. High: 12, with sharper edges."u8);
            ImGui.Checkbox("Baked ship lighting"u8, ref s.BakedShipLight);
            ImGui.TextColored(Dim, "On: every lamp of a designed ship lights its rooms, shadowed by walls and doors, worked out once (a door redoes only its own part). Off: lamps light live, the nearest ones only."u8);
            ImGui.Checkbox("Light beams"u8, ref s.LampBeams);
            ImGui.TextColored(Dim, "Spot lamps (high-bay pendants, floodlights) show a faint cone of light in the air under them."u8);
            ImGui.Checkbox("Volumetric fog"u8, ref s.VolumeFog);
            ImGui.TextColored(Dim, "A planet's low fog, lit by the sun and by lamps and floodlights, with shafts of shade under ships. Off: only the distance haze."u8);

            ImGui.Spacing();
            ImGui.Text("Big ships"u8);
            ImGui.Checkbox("Skip hidden parts##ships"u8, ref s.HiddenCulling);
            ImGui.TextColored(Dim, "Rooms and fittings behind hulls and walls aren't drawn. Faster on big ships; turn it off if parts flicker as you turn."u8);
            VideoLevelRow("Far detail"u8, "fardetail", ref s.FarDetail);
            ImGui.TextColored(Dim, "Small fittings far away: Low leaves them out sooner, Medium once they are under a pixel, High draws everything at any distance."u8);

            ImGui.Spacing();
            ImGui.Text("Lighting"u8);
            var lightQ = (int)s.Lighting;
            for (var i = 0; i <= (int)LightingQuality.Full; i++)
            {
                if (i > 0)
                    ImGui.SameLine();
                if (ImGui.RadioButton(i == (int)LightingQuality.Full ? "Baked + flashes##lighting" : $"{(LightingQuality)i}##lighting", ref lightQ, i))
                    s.Lighting = (LightingQuality)lightQ;
            }
            ImGui.TextColored(Dim, "Maps with lamps, torches and candles: their light is baked into the map, so it costs almost nothing. Baked + flashes also lets muzzle flashes and blasts light them. Off draws every map with the plain light."u8);

            ImGui.Spacing();
            ImGui.Text("Bullet impacts"u8);
            var impacts = (int)s.ImpactDecals;
            for (var i = 0; i <= (int)ImpactDecalQuality.High; i++)
            {
                if (i > 0)
                    ImGui.SameLine();
                if (ImGui.RadioButton($"{(ImpactDecalQuality)i}##impacts", ref impacts, i))
                    s.ImpactDecals = (ImpactDecalQuality)impacts;
            }
            ImGui.TextColored(Dim, "Bullet holes left on walls and floors: High keeps 1024, Medium 512, Low 128 (each player at most 64; the oldest fade out)."u8);

            ImGui.Spacing();
            ImGui.Text("Blood overlay"u8);
            var blood = (int)s.BloodOverlay;
            for (var i = 0; i <= (int)BloodMode.Off; i++)
            {
                if (i > 0)
                    ImGui.SameLine();
                if (ImGui.RadioButton($"{(BloodMode)i}##blood", ref blood, i))
                    s.BloodOverlay = (BloodMode)blood;
            }
            ImGui.Text("Blood colour"u8);
            var bloodColour = (int)s.BloodColour;
            for (var i = 0; i <= (int)BloodColour.Dark; i++)
            {
                ImGui.SameLine();
                if (ImGui.RadioButton($"{(BloodColour)i}##bloodcol", ref bloodColour, i))
                    s.BloodColour = (BloodColour)bloodColour;
            }
            ImGui.TextColored(Dim, "Blood splatters at the screen edges as your health drops (more the lower it gets, from the side you were hit), and blood marks on hurt players and zombies. They fade as health comes back. Subtle: fewer and fainter; Off: none. Dark: a darker colour instead of red."u8);
            ImGui.Text("Gore"u8);
            var gore = (int)s.Gore;
            for (var i = 0; i <= (int)GoreMode.Off; i++)
            {
                if (i > 0)
                    ImGui.SameLine();
                if (ImGui.RadioButton($"{(GoreMode)i}##gore", ref gore, i))
                    s.Gore = (GoreMode)gore;
            }
            ImGui.TextColored(Dim, "Animals you shoot and anyone killed right next to a blast burst into meaty gibs. Reduced throws fewer and leaves no blood; Off: animals just poof, blast kills fall as ragdolls."u8);
            ImGui.Text("Bodies and gore"u8);
            var lasting = (int)s.GoreLasting;
            for (var i = 0; i <= (int)GoreLasting.Stay; i++)
            {
                ImGui.SameLine();
                if (ImGui.RadioButton($"{(GoreLasting)i}##gorelast", ref lasting, i))
                    s.GoreLasting = (GoreLasting)lasting;
            }
            ImGui.TextColored(Dim, "Fade: dead bodies and gibs fade away after about 15 seconds. Stay: they lie where they fell, and only the oldest go once a lot have piled up. Bodies fall on each other and you can walk over them. Playing online, the host's choice holds for the bodies."u8);

            ImGui.Spacing();
            ImGui.Checkbox("VSync"u8, ref s.VSync);
            if (ImGui.IsItemHovered())
                ImGui.SetItemTooltip("Frames wait for the monitor's refresh: no tearing, the frame rate is the refresh rate. With VSync on, the Max FPS cap below is not used (the menu and background caps still are)."u8);
            DrawFrameCaps(s, w); // Max FPS (UiFrameCap.cs, FrameLimiter.cs)
            ImGui.Checkbox("Show FPS counter"u8, ref s.ShowFps);
            if (BuildInfo.IsRelease)
            {
                ImGui.Checkbox("Allow the weapon tweak window"u8, ref s.AllowWeaponTweaks);
                if (ImGui.IsItemHovered())
                    ImGuiSafe.SetItemTooltip($"A debug window ({Keybinds.Name(s.Bind(GameAction.WeaponTweaks))}) for changing weapon stats live while you host. Dev builds always have it.");
                ImGui.Checkbox("Allow the dev tools (look-at inspector, prop editor)"u8, ref s.AllowDevTools);
                if (ImGui.IsItemHovered())
                    ImGuiSafe.SetItemTooltip($"{Keybinds.Name(s.Bind(GameAction.LookAtInspector))} names what the crosshair is on ({Keybinds.Name(s.Bind(GameAction.CopyLookAt))} copies it for a report); {Keybinds.Name(s.Bind(GameAction.PropEditor))} edits that prop offline and saves a change package. Dev builds always have them.");
            }
            ImGui.PopTextWrapPos();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        // ---- Audio -------------------------------------------------------------------
        if (ImGui.BeginTabItem("Audio"u8))
        {
            ImGui.BeginChild("##audio"u8, panel);
            ImGui.PushTextWrapPos(0); // help lines wrap at the panel's edge at any text size
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat("Master volume"u8, ref s.Volume, 0f, 1f, "%.2f"u8))
                audio.MasterVolume = s.Volume;
            ImGui.SameLine();
            if (ImGui.Button("Test"u8))
                audio.Shot(Weapons.DefaultPrimary, null);
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat("Music volume"u8, ref s.MusicVolume, 0f, 1f, "%.2f"u8))
                audio.Music.Volume = s.MusicVolume;
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat("Screens volume"u8, ref s.MediaVolume, 0f, 1f, "%.2f"u8))
                MediaDirector.Level = s.MediaVolume;
            if (ImGui.IsItemHovered())
                ImGui.SetItemTooltip("Video Screens and Music Players in the world, on top of each one's own Volume."u8);
            if (ImGui.Checkbox("Play other players' videos"u8, ref s.MediaOthers))
                MediaDirector.Others = s.MediaOthers;
            if (ImGui.IsItemHovered())
                ImGui.SetItemTooltip("Off: links other players start stay dark and silent on this PC. The game's own tracks still play."u8);
            if (ImGui.Checkbox("Show other players' web pages"u8, ref s.MediaOthersWeb))
                MediaDirector.OthersWeb = s.MediaOthersWeb;
            if (ImGui.IsItemHovered())
                ImGui.SetItemTooltip("Off: other players' Browser Screens stay blank. On: their sites load on this PC, which shows those sites your address and runs what they chose."u8);
            var musicStyle = (int)s.MusicChoice;
            ImGui.Text("Music style"u8);
            ImGui.SameLine();
            ImGui.RadioButton("Mixed"u8, ref musicStyle, (int)MusicChoice.Mixed);
            ImGui.SameLine();
            ImGui.RadioButton("Hardbass only"u8, ref musicStyle, (int)MusicChoice.HardbassOnly);
            s.MusicChoice = (MusicChoice)musicStyle;
            audio.Music.HardbassOnly = s.MusicChoice == MusicChoice.HardbassOnly;
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat("Effects volume"u8, ref s.EffectsVolume, 0f, 1f, "%.2f"u8))
                audio.EffectsVolume = s.EffectsVolume;
            ImGui.SameLine();
            if (ImGui.Button("Test##fx"u8))
                audio.Effect(Sfx.Headshot, 0.8f);
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat("Own gun volume"u8, ref s.OwnGunVolume, 0f, 1f, "%.2f"u8))
                audio.OwnGunVolume = s.OwnGunVolume;
            ImGui.SameLine();
            if (ImGui.Button("Test##owngun"u8))
                audio.Shot(Weapons.DefaultPrimary, null);
            if (ImGui.IsItemHovered())
                ImGui.SetItemTooltip("Your own gunshots, on top of the effects volume. At 1 your gun is the loudest thing you hear (other players' shots are about 7.5 dB quieter up close and fade with distance)."u8);
            ImGui.SetNextItemWidth(w);
            if (ImGui.SliderFloat("Footstep volume"u8, ref s.FootstepVolume, 0f, 1f, "%.2f"u8))
                audio.FootstepVolume = s.FootstepVolume;
            ImGui.SameLine();
            if (ImGui.Button("Test##steps"u8))
                audio.Footstep(new StepEvent(0, StepKind.Run, FootSurface.Concrete, default, 1f), self: true);
            ImGui.TextColored(Dim, "Generated hardbass, hardstyle, industrial, drum & bass and darksynth in the menus and lobbies; silent while a match is live."u8);
            DrawVoiceSettings(s, audio); // voice chat (UiChat.cs)
            ImGui.Spacing();
            if (ImGui.Button("Open audio mixer"u8))
                AudioMixerOpen = true; // UiAudioMixer.cs
            ImGui.SameLine();
            ImGuiSafe.TextColored(Dim, $"Debug window: a level slider per sound category, meters and test sounds ({Keybinds.Name(s.Bind(GameAction.AudioMixer))} opens it anywhere).");
            ImGui.PopTextWrapPos();
            ImGui.EndChild();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private static List<(int W, int H)>? _resolutions;

    private static List<(int W, int H)> MonitorResolutions()
    {
        if (_resolutions != null)
            return _resolutions;
        var list = new List<(int, int)>();
        try
        {
            foreach (var m in Brutal.GlfwApi.Glfw.PrimaryMonitor.VideoModes)
                if (m.Width >= 800 && m.Height >= 600 && !list.Contains((m.Width, m.Height)))
                    list.Add((m.Width, m.Height));
        }
        catch
        {
            // No monitor info: offer common sizes.
        }
        if (list.Count == 0)
            list.AddRange([(1280, 720), (1600, 900), (1920, 1080), (2560, 1440), (3840, 2160)]);
        _resolutions = list.OrderByDescending(r => r.Item1 * r.Item2).ToList();
        return _resolutions;
    }

    // =====================================================================
    // Pause menu (Esc in a match)
    // =====================================================================

    private (string Text, double Until)? _mapReloadMsg; // result of the last map reload, shown for a few seconds

    public PauseAction DrawPauseMenu(Game game, Settings s, string joinInfo = "")
    {
        if (!PauseOpen)
        {
            _pauseTeams = false;
            _pauseHost = false;
            _pauseConfirm = PauseAction.None;
            ResetPausePlayers(); // UiChat.cs
            return PauseAction.None;
        }
        var action = PauseAction.None;

        CenterNext();
        ImGui.SetNextWindowBgAlpha(0.92f);
        if (ImGui.Begin("##pause"u8, Panel))
        {
            if (_pauseConfirm != PauseAction.None)
            {
                Title(_pauseConfirm == PauseAction.Quit ? "Quit and close the server?" : "Close the server?");
                switch (DrawConfirmClose(game, inMatch: true))
                {
                    case CloseChoice.Close:
                        action = _pauseConfirm;
                        break;
                    case CloseChoice.BackToLobby:
                        action = PauseAction.BackToLobby;
                        break;
                    case CloseChoice.Cancel:
                        _pauseConfirm = PauseAction.None;
                        break;
                }
            }
            else if (_pauseTeams)
                DrawPauseTeams(game, s); // UiTeams.cs
            else if (_pauseHost)
                action = DrawPauseHost(game); // bots and BACK TO LOBBY (UiHostPanel.cs)
            else if (_pausePlayers)
                DrawPausePlayers(game, s); // mute voice / chat (UiChat.cs)
            else if (_pauseSettings)
            {
                Title("Settings");
                SettingsPanel(s, game.Audio);
                ImGui.Spacing();
                if (BigButton("SAVE & BACK"))
                {
                    s.Save();
                    _pauseSettings = false;
                }
            }
            else
            {
                var sandbox = !game.Module.ArenaExtras; // (Sandbox: a world, not a match; its rarer buttons go in a row of two)
                Title(sandbox ? game.Net.IsOffline ? "Paused" : "Menu - the world keeps running" : game.Net.IsOffline ? "Single player - paused" : "Menu - the match keeps running");
                if (BigPrimary("RESUME"))
                    action = PauseAction.Resume;
                if (sandbox)
                {
                    var half = (MenuButtonWidth - ImGui.GetStyle().ItemSpacing.X / _scale) * 0.5f;
                    if (BigButton("LOADOUT", half))
                        action = PauseAction.Loadout;
                    ImGui.SameLine();
                    ImGui.BeginDisabled(!game.CanRequestSuicide);
                    if (BigButton("RESPAWN", half))
                        action = PauseAction.Suicide;
                    ImGui.EndDisabled();
                }
                else if (BigButton("CHANGE LOADOUT"))
                    action = PauseAction.Loadout;
                if (game.IsTeamMode && BigButton("TEAMS"))
                    _pauseTeams = true; // Join Blue / Join Red / Auto and the rosters (UiTeams.cs)
                if (game.IsServer && game.Module.HostPanelInMatch && BigButton(sandbox ? "HOST PANEL" : "HOST (bots, back to lobby)"))
                    OpenPauseHost(game); // UiHostPanel.cs
                if (!game.Net.IsOffline && BigButton("PLAYERS (mute)"))
                    _pausePlayers = true; // mute someone's voice or chat (UiChat.cs)
                if (!sandbox)
                {
                    ImGui.BeginDisabled(!game.CanRequestSuicide);
                    if (BigButton("KILL YOURSELF (respawn)"))
                        action = PauseAction.Suicide;
                    ImGui.EndDisabled();
                }
                if (BigButton("SETTINGS"))
                    _pauseSettings = true;
                if (game.IsServer && (!sandbox || game.NoclipCreative) && BigButton("RELOAD MAP FILES")) // (Sandbox: a creative world's tool only)
                    _mapReloadMsg = (game.ReloadMapFiles(), (Environment.TickCount64 / 1000.0) + 10);
                if (game.IsServer && (game.Mode == GameMode.Zombies || game.BuilderRange) && BigButton("RELOAD PART FILES"))
                    _mapReloadMsg = (game.ReloadPartFiles(), (Environment.TickCount64 / 1000.0) + 10); // weapon builder parts (GamePartsReload.cs)
                if (_mapReloadMsg is { } rm && (Environment.TickCount64 / 1000.0) < rm.Until)
                {
                    ImGui.PushStyleColor(ImGuiCol.Text, Dim);
                    ImGuiSafe.TextWrapped(rm.Text);
                    ImGui.PopStyleColor();
                }
                if (!game.Module.ArenaExtras)
                    DrawPauseSandboxInfo(game, s, joinInfo); // the invite and the keys, off the HUD in Sandbox (UiSandboxHud.cs)
                ImGui.Spacing();
                ImGui.Separator();
                ImGui.Spacing();
                // The two ways out look nothing alike: BACK TO LOBBY green (everyone stays), the host's CLOSE SERVER red,
                // a gap between them, and closing asks first while anyone else is connected.
                var exits = PauseExits(game.IsServer, game.Net.IsOffline, game.CanReturnToLobby);
                if (sandbox && game.Net.IsOffline)
                    exits.Leave = "LEAVE WORLD (main menu)";
                if (game.WorldSession is { Applied: true })
                {
                    if (BigButton("SAVE NOW"))
                        game.WorldSaveButton(); // (GameWorldSave.cs)
                    ImGui.Spacing();
                }
                if (exits.BackToLobby != null)
                {
                    ImGui.PushStyleColor(ImGuiCol.Button, LobbyGreen);
                    if (BigButton(exits.BackToLobby))
                        action = PauseAction.BackToLobby; // Game.ReturnToLobbyNow: the lobby room, everyone still connected (HostControls.cs)
                    ImGui.PopStyleColor();
                    ImGuiSafe.TextColored(Dim, "Ends the match: everyone stays connected and goes to the lobby room.");
                    ImGui.Spacing();
                    ImGui.Spacing();
                }
                var closes = game.IsServer && !game.Net.IsOffline;
                if (BigDanger(exits.Leave))
                {
                    if (game.IsServer && !game.Net.IsOffline && game.HumanCount > 1)
                        _pauseConfirm = PauseAction.Leave; // the others would be disconnected: ask first
                    else
                        action = PauseAction.Leave; // EndSession: the main menu
                }
                if (!(sandbox && game.Net.IsOffline))
                    ImGuiSafe.TextColored(Dim, exits.LeaveHint); // (offline Sandbox: "LEAVE WORLD (main menu)" says it all)
                if (BigDanger("QUIT GAME"))
                {
                    if (closes && game.HumanCount > 1)
                        _pauseConfirm = PauseAction.Quit; // quitting closes the server too: ask first
                    else
                        action = PauseAction.Quit;
                }
            }
        }
        ImGui.End();

        if (action != PauseAction.None)
        {
            PauseOpen = false;
            _pauseSettings = false;
            _pauseTeams = false;
            _pauseHost = false;
            _pauseConfirm = PauseAction.None;
            ResetPausePlayers();
        }
        return action;
    }

    public void ResetLobby()
    {
        if (ShipDesignerDock != null || ShipDesignerConsole != null)
            ForceCloseShipDesigner(); // (a docked ship's designer never outlives its session: Program.SandboxDock.cs)
        ShipDesignerApply = null;
        _page = Page.Main;
        _worlds = null; // (the saved worlds are read again: UiWorlds.cs)
    }

    /// <summary>
    /// The pause menu's two ways out, kept apart: BACK TO LOBBY (the host, hosting with the lobby room: the match ends,
    /// the server and every connection stay) and LEAVE GAME (the main menu: for the host that closes the server, for a
    /// client only they leave). <c>BackToLobby</c> is null when that option isn't there (clients, single player).
    /// </summary>
    internal static (string? BackToLobby, string Leave, string LeaveHint) PauseExits(bool isServer, bool offline, bool canReturnToLobby)
    {
        // Short enough to fit the button (the old labels were cut off: "BACK TO LOBBY (end match, keep ev").
        if (offline)
            return (null, "LEAVE MATCH (main menu)", "Back to the main menu.");
        if (isServer)
            return (canReturnToLobby ? "BACK TO LOBBY (keep everyone)" : null, "CLOSE SERVER (main menu)",
                "Disconnects everyone and goes to the main menu.");
        return (null, "LEAVE GAME (main menu)", "Only you leave: the match goes on. The host can take everyone back to the lobby.");
    }

    private PauseAction _pauseConfirm; // CLOSE SERVER or QUIT GAME, waiting for the host's yes
    private bool _roomConfirmClose;

    private enum CloseChoice { None, Close, Cancel, BackToLobby }
    private static readonly float4 LeaveRed = new(0.55f, 0.16f, 0.14f, 1f);
    private static readonly float4 LobbyGreen = new(0.16f, 0.45f, 0.22f, 1f);

    /// <summary>
    /// The host asked to close the server while other people are connected: say what that does and ask, offering
    /// BACK TO LOBBY instead in a match (<paramref name="inMatch"/>) where it's possible.
    /// </summary>
    private CloseChoice DrawConfirmClose(Game game, bool inMatch)
    {
        var others = Math.Max(0, game.HumanCount - 1);
        var lobby = inMatch && game.CanReturnToLobby;
        ImGui.PushStyleColor(ImGuiCol.Text, Red);
        ImGuiSafe.TextWrapped($"Closing the server disconnects {others} other {(others == 1 ? "person" : "people")} and sends everyone to the main menu."
                              + (lobby ? " To change the map or mode and keep everyone, go BACK TO LOBBY instead." : ""));
        ImGui.PopStyleColor();
        ImGui.Spacing();
        var choice = CloseChoice.None;
        if (lobby && BigButtonColored("BACK TO LOBBY (keep everyone)", LobbyGreen))
            choice = CloseChoice.BackToLobby;
        if (BigButtonColored("YES, CLOSE THE SERVER", LeaveRed))
            choice = CloseChoice.Close;
        if (BigButton("CANCEL"))
            choice = CloseChoice.Cancel;
        return choice;
    }
}
