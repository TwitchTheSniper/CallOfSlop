using System.Numerics;
using Brutal.GlfwApi;
using Brutal.ImGuiApi;
using Brutal.OpenGlApi;

namespace CallOfSlop;

/// <summary>
/// <c>--window-shot OUT.png|bmp [--map NAME] [--creative] [--blueprint NAME | --design NAME|FILE] [--start-wait S] [--at X,Y,Z] [--look-at X,Y,Z | --yaw D --pitch D] [--calm] [--frames N] [--every N] [--do "a; b; ..."] [--size WxH]</c>:
/// pictures of the real game in its real window, for an agent's own checking (README.md "Testing without playing"). It starts an offline creative
/// Sandbox world (default map Proving Ground: a big blueprint fits inside its arena) on a throwaway copy of the saves, optionally spawns a blueprint in front of the player through the
/// parts menu's own call (CActKind.Blueprint), flies the player (noclip) to the camera, runs a short script of actions through the real input
/// paths, waits <c>--frames</c> frames (<c>--design</c>: a ship design, shipped or saved by name or a design file, read and asked for as a
/// blueprint of its body as DesignCheck does, set down in front of the host's player through the spawner's queue; its elements answer the
/// verbs by element id, name, kind or role: <see cref="DesignByName.NamesOf"/>) and saves the frame (with <c>--every N</c> a numbered series over those frames), prints the paths and quits.
/// Exit code: 0, or 1 when the window, the world or an action failed (the reason is printed).
/// Actions (<see cref="WsActions"/>): aim PART[#n], near PART[#n] [m], use, key ACTION, touch LABEL[@PART#n], wheel N, wait N, tool NAME, mains off|on, gang NAME SIDE,UP,OUT, period NAME, incident GANG KIND, panel PART[#n], shot [NAME], deposit [TIER], fill PART[#n] N MATERIAL, link FROM[#n] > TO[#m].
/// </summary>
public static unsafe partial class Program
{
    private static bool _windowShot, _wsCalm, _wsNoWilds;
    private static float _wsDusk; // --dusk F: 0 day to 1 dark, on any map (Program.Storm.cs)
    private static int _wsExit;
    private static string _wsOut = "", _wsMap = "Proving Ground", _wsBlueprint = "", _wsDesign = ""; // (--design: _wsBlueprint holds its name once picked)
    private static Vector3? _wsAt, _wsLookAt, _wsSpawnAt;
    private static float? _wsSpawnYaw;
    private static bool _wsNoHands; // (--no-hands: nothing drawn in the first-person hands and no legs, so a picture from the flying camera shows the scene)
    private static string _wsNet = "", _wsNotice = "";
    private static double _wsJoinTry; // (when a joining client last tried the host: it may still be loading)

    /// <summary>
    /// The window tool's joined client (<c>--net join:IP</c>), whose session has just been dropped: true when it joins again
    /// instead. Two windows started together reach RakNet before the host is listening (a headless start is 15-20 s of data and
    /// maps), and RakNet gives up after a few seconds with "Could not reach host": the client keeps trying while the host comes up.
    /// </summary>
    private static bool WsRejoin(string status, double now)
    {
        if (!_windowShot || !_wsNet.StartsWith("join:", StringComparison.OrdinalIgnoreCase) || _quit || now - _wsStart > 180)
            return false;
        if (now - _wsJoinTry < 2)
            return true; // (the session stays as it is for a moment: the next frame tries again)
        _wsJoinTry = now;
        WsSay($"joining again at {now - _wsStart:0} s ({status})");
        StartSession(LobbyAction.Join);
        _wsStep = 1;
        return true;
    }
    private static int _wsDesignTries;
    private static int _wsDragLeft, _wsDragAll, _wsDragKeys;
    private static long _wsDragBytes, _wsDragAt;
    private static float? _wsYaw, _wsPitch;
    private static Construct? _wsPlate; // (the "plate" step's target)
    private static float _wsStartWait = 40;
    private static int _wsFrames = 45, _wsEvery, _wsStep, _wsWait, _wsShots, _wsCount;
    private static int _wsWaitSeen, _wsWaitFrames; // (WsWaiting: the wait being timed and the frames it has run)
    private static long _wsWaitSince, _wsLiftSince, _wsSetDownSince; // (Stopwatch stamps: the wait's start, a polling verb's first look, the blueprint's order)
    private static long _wsJoinSeen; // (lifter stand others: when a joined player was first seen)
    private static double _wsStart;
    private static int _wsPlayWait; // (frames waited for play: the first frames after the start load and compile for half a minute and more under xvfb's software GL)
    private static int _wsAwait; // frames a "station await" has waited
    private static readonly Queue<string> _wsQueue = new();
    private static readonly List<string> _wsSaved = [];
    private static string? _wsShotPath; // saved at the end of this frame, after the UI
    private static GameAction? _wsPress; // pressed for one frame (ORed into the real input: PollActions)
    private static ushort _wsBody; // the spawned blueprint
    private static TextWriter? _wsStdout;

    private const string WsActions = "aim PART[#n], near PART[#n] [m], from PART[#n] SIDE,UP,OUT, use, waitnear PART[#n] [m], key ACTION, touch LABEL[@PART#n], wheel N, wait N, tool NAME, mains off|on, panel PART[#n], shot [NAME], deposit [TIER], fill PART[#n] N MATERIAL, link FROM[#n] > TO[#m], saveload";

    /// <summary>Reads the flags (before the window): the size and a throwaway save folder are set here.</summary>
    private static bool WindowShotArgs(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--window-shot", StringComparison.OrdinalIgnoreCase));
        if (i < 0)
            return false;
        _windowShot = true;
        _wsStdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        string? Val(string flag) => args.SkipWhile(a => !a.Equals(flag, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault();
        _wsOut = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? Path.GetFullPath(args[i + 1]) : AppFolders.LogPath("window_shot.png");
        _wsMap = Val("--map") ?? _wsMap;
        _wsBlueprint = Val("--blueprint") ?? "";
        _wsDesign = Val("--design") ?? "";
        _wsStartWait = Val("--start-wait") is { } sw && float.TryParse(sw, System.Globalization.CultureInfo.InvariantCulture, out var swv) ? swv : 40; // (s to reach play: the cloud's software GL takes many times the PC's)
        if (_wsDesign.Length > 0)
            _wsBlueprint = _wsDesign; // (spawned and found as a blueprint is; its name is the design's once read)
        _wsAt = Val("--at") is { } at ? WsVec(at) : null;
        _wsCalm = args.Any(a => a.Equals("--calm", StringComparison.OrdinalIgnoreCase)); // (no cold storm: a site is seen whole)
        _wsNoWilds = args.Any(a => a.Equals("--no-wilds", StringComparison.OrdinalIgnoreCase)); // (the host's map without its wild zombies)
        _wsNoHands = args.Any(a => a.Equals("--no-hands", StringComparison.OrdinalIgnoreCase));
        ConstructRender.NoAimGlow = _wsNoHands; // (and no HUD: Program.cs)
        _wsDusk = float.TryParse(Val("--dusk"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dk) ? Math.Clamp(dk, 0f, 1f) : 0f; // (a dusk on any map: its light dimmed, lamps throwing their dark light; Program.Storm.cs)
        _wsLookAt = Val("--look-at") is { } la ? WsVec(la) : null;
        _wsSpawnAt = Val("--spawn-at") is { } sa ? WsVec(sa) : null;
        _wsSpawnYaw = Val("--spawn-yaw") is { } sy && float.TryParse(sy, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var syd) ? syd : null;
        _wsNet = Val("--net") ?? "";
        if (_wsNet.StartsWith("join:", StringComparison.OrdinalIgnoreCase))
            _wsBlueprint = _wsDesign = ""; // (a client finds the host's constructs by their parts' names)
        _wsYaw = float.TryParse(Val("--yaw"), System.Globalization.CultureInfo.InvariantCulture, out var y) ? y * MathF.PI / 180 : null;
        _wsPitch = float.TryParse(Val("--pitch"), System.Globalization.CultureInfo.InvariantCulture, out var p) ? p * MathF.PI / 180 : null;
        _wsFrames = int.TryParse(Val("--frames"), out var f) ? Math.Max(1, f) : _wsFrames;
        _wsEvery = int.TryParse(Val("--every"), out var e) ? Math.Max(0, e) : 0;
        if (Val("--do") is { } script)
            foreach (var a in script.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                _wsQueue.Enqueue(a);
        foreach (var a in _wsQueue)
            if (!WsKnown(a))
            {
                WsSay($"unknown action \"{a}\"; actions: {WsActions}");
                _wsExit = 1;
            }
        return true;
    }

    private static void WindowShotSettings(string[] args)
    {
        _settings.Display = DisplayMode.Windowed;
        (_settings.Width, _settings.Height) = (1280, 720);
        if (args.SkipWhile(a => !a.Equals("--size", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault()?.Split('x') is [var w, var h] && int.TryParse(w, out var wi) && int.TryParse(h, out var hi))
            (_settings.Width, _settings.Height) = (Math.Clamp(wi, 320, 3840), Math.Clamp(hi, 240, 2160));
        _settings.Mode = GameMode.Sandbox;
        _settings.SandboxSurvival = args.Any(a => a.Equals("--survival", StringComparison.OrdinalIgnoreCase)); // (creative by default; --survival: a survival world on the map as it is, unless --start names a start)
        _settings.MapRandom = false;
        var start = args.SkipWhile(a => !a.Equals("--start", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() ?? ""; // (a start by id, on its own planetoid: GameStoryStart.cs)
        // No --start: the any-map start, so the map is the one asked for (Survival played the penal colony until 2026-11-17).
        _settings.StoryStart = start.Length > 0 ? start : Array.Find(StoryStarts.All, a => a.AnyMap)?.Id ?? "";
        _settings.Bots = 0;
        _settings.ShowFps = false;
        if (args.SkipWhile(a => !a.Equals("--materials", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } mat && Enum.TryParse<VideoLevel>(mat, true, out var mq) && Enum.IsDefined(mq))
            _settings.Materials = mq; // (--materials Low|Medium|High: the Video setting the picture is drawn with)
        if (args.SkipWhile(a => !a.Equals("--post", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } post && Enum.TryParse<VideoLevel>(post, true, out var pq) && Enum.IsDefined(pq))
            _settings.PostEffects = pq; // (--post Low|Medium|High: the Post effects setting; --ao-strength N, --ao-radius M with High)
        if (args.SkipWhile(a => !a.Equals("--ao-strength", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } aoS && float.TryParse(aoS, System.Globalization.CultureInfo.InvariantCulture, out var aoSv))
            _settings.AoStrength = aoSv;
        if (args.SkipWhile(a => !a.Equals("--ao-radius", StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() is { } aoR && float.TryParse(aoR, System.Globalization.CultureInfo.InvariantCulture, out var aoRv))
            _settings.AoRadius = aoRv;
        if (args.Any(a => a.Equals("--ao-clean", StringComparison.OrdinalIgnoreCase)))
            _settings.AoClassic = false; // (the clean ambient occlusion, the default since 2026-11-23, whatever style the copied settings hold)
        WsTourSettings(args);
        LoadoutStore.ReadOnly = AppearanceStore.ReadOnly = BuildStore.ReadOnly = BlueprintStore.ReadOnly = true;
    }

    private static Vector3? WsVec(string s) =>
        s.Split(',') is [var x, var y, var z] && float.TryParse(x, System.Globalization.CultureInfo.InvariantCulture, out var a)
        && float.TryParse(y, System.Globalization.CultureInfo.InvariantCulture, out var b) && float.TryParse(z, System.Globalization.CultureInfo.InvariantCulture, out var c) ? new Vector3(a, b, c) : null;

    private static bool WsKnown(string action) => action.Split(' ', 2)[0].ToLowerInvariant() is "design" or "extr" or "oven" or "plate" or "fitpart" or "inv" or "fuel" or "cutter" or "put" or "side" or "walk" or "ray" or "guns" or "engines" or "bundle" or "drag" or "mousemove" or "station" or "subbp" or "linked" or "bpui" or "lifter" or "aimlink" or "aim" or "near" or "from" or "inside" or "me" or "mmu" or "coast" or "person" or "use" or "waitnear" or "key" or "touch" or "ladder" or "ladderclimb" or "wheel" or "wait" or "tool" or "mains" or "panel" or "shot" or "rain" or "deposit" or "fill" or "link" or "click" or "clickup" or "esc" or "ui" or "picker" or "bring" or "craft" or "disown" or "saveload" or "stock" or "feed" or "kit" or "poke" or "joints" or "local" or "timed" or "saveworld" or "loadworld" or "logi" or "period" or "gang" or "incident" or "plannertab" or "stockmark" or "ztype" or "zlurk" or "zcrowd" or "zlist" || WsGhostKnown(action) || WsDockKnown(action) || WsNavKnown(action) || WsTourKnown(action) || WsScriptKnown(action) || WsPlayKnown(action) || WsHeldKnown(action) || WsBoreKnown(action) || WsCoreKnown(action);

    private static void WsSay(string s)
    {
        Console.WriteLine($"[windowshot] {s}");
        _wsStdout?.WriteLine($"[windowshot] {s}");
    }

    private static void WsFail(string why)
    {
        WsSay($"FAILED: {why}");
        _wsExit = 1;
        QuitBecause("the WindowShot tool run finished");
    }

    /// <summary>Once a frame, before the input and the game's update (the main loop, beside the smoke test).</summary>
    private static void WindowShotTick(double now)
    {
        if (_wsExit != 0 && _wsStep == 0)
        {
            WsFail("bad arguments");
            return;
        }
        _wsCount++;
        WsTourFrame();
        switch (_wsStep)
        {
            case 0: // start the world
                var map = Maps.Find(_wsMap);
                if (map == null)
                {
                    WsFail($"no map \"{_wsMap}\"");
                    return;
                }
                _settings.MapName = map.Name;
                if (_wsNoWilds && map.Sandbox != null)
                    map.Sandbox.Wilds = null; // (--no-wilds: a machine tried without the wild zombies coming for it, as --excavator-check does)
                if (_wsNet.StartsWith("host", StringComparison.OrdinalIgnoreCase))
                {
                    if (_wsNet.Split(':') is [_, var hp] && ushort.TryParse(hp, out var hport))
                        _settings.Port = hport;
                    _settings.HostBots = 0;
                    StartSession(LobbyAction.Host); // (the real transport: a client joins with --net join:IP[:PORT])
                }
                else if (_wsNet.StartsWith("join:", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = _wsNet.Split(':');
                    _settings.JoinAddress = parts[1];
                    if (parts.Length > 2 && ushort.TryParse(parts[2], out var jport))
                        _settings.Port = jport;
                    StartSession(LobbyAction.Join);
                }
                else
                    StartSession(LobbyAction.SinglePlayer);
                if (_session == null)
                {
                    WsFail("the session didn't start");
                    return;
                }
                _wsStart = now;
                _wsPlayWait = 0;
                _wsStep = 1;
                return;
            case 1: // wait for play
                if (_session is not { } g)
                {
                    WsFail("the session ended");
                    return;
                }
                if (g.InLobby && g.IsServer)
                    g.LobbyStart(force: true, now); // (a host: START at once)
                if (g.Phase == MatchPhase.Warmup)
                {
                    g.SetReady(true);
                    g.RequestRespawn();
                }
                else if (g.Phase == MatchPhase.Playing && Ui.MenuOpen && g.Local is { Alive: true })
                    Ui.AutoDeploy(g, now);
                else if (g.Phase == MatchPhase.Playing && g.Local is not { Alive: true } && !g.RespawnRequested)
                    g.RequestRespawn();
                if (g.Phase == MatchPhase.Playing && g.Local is { Alive: true } me && !Ui.MenuOpen)
                {
                    me.ImmuneUntil = now + 3600;
                    SetMouseCaptured(true);
                    if (!g.SandboxOn)
                    {
                        WsFail($"{World.Map.Name} isn't a Sandbox map");
                        return;
                    }
                    if (_wsBlueprint.Length == 0 && _wsSpawnAt is { } sp0)
                        me.Teleport(WsGroundAt(sp0)); // (no blueprint: the player stands there, for the actions)
                    if (_wsDesign.Length > 0)
                    {
                        if (!WsSpawnDesign(g, me))
                            return;
                    }
                    else if (_wsBlueprint.Length > 0)
                    {
                        var all = ConstructBuild.Blueprints;
                        var index = -1;
                        for (var k = 0; k < all.Count && index < 0; k++)
                            if (all[k].Name.Equals(_wsBlueprint, StringComparison.OrdinalIgnoreCase))
                                index = k;
                        if (index < 0)
                        {
                            WsFail($"no blueprint \"{_wsBlueprint}\"{string.Concat(ConstructBuild.RefusedBlueprints.Select(r => $"; refused: {r}"))}"); // (a scratch blueprint refused at load says why)
                            return;
                        }
                        if (_wsSpawnAt is { } sp)
                            me.Teleport(WsGroundAt(sp)); // (the blueprint goes down in front of here)
                        if (_wsSpawnYaw is { } sy)
                            me.Yaw = g.LookYaw = sy * MathF.PI / 180f; // (--spawn-yaw D: the player faces that way, so the spawn's place and heading are known; the look too, which the next input frame copies)
                        _wsBody = (ushort)(g.Constructs.Bodies.Count > 0 ? g.Constructs.Bodies.Max(b => b.Id) : 0);
                        g.SandboxSend(CActKind.Blueprint, part: (ushort)index); // (the parts menu's own call: UiSandboxParts.cs)
                    }
                    _wsStep = 2;
                    _wsWait = 0;
                }
                else if (++_wsPlayWait > 120 && now - _wsStart > (_wsNet.StartsWith("join:", StringComparison.OrdinalIgnoreCase) ? 180 : _wsStartWait)) // (a joined client waits out the host's own start-up: two windows loading at once take a minute and more on the Windows PC; and 120 frames at least, since one slow first frame on the cloud box's software GL took the whole 40 s)
                    WsFail($"the world didn't reach play (phase {g.Phase}, alive {g.Local?.Alive}, menu {Ui.MenuOpen}{(g.Disconnected ? $", {g.Status}" : "")})");
                return;
            case 2: // the blueprint down, then the camera
                if (_session is not { Local: { } p } game)
                {
                    WsFail("the session ended");
                    return;
                }
                if (_wsBlueprint.Length > 0)
                {
                    Construct? made = null;
                    foreach (var b in game.Constructs.Bodies)
                        if (b.Id > _wsBody && (made == null || b.PartCount > made.PartCount))
                            made = b;
                    if (made == null)
                    {
                        if (_wsSetDownSince == 0)
                            _wsSetDownSince = System.Diagnostics.Stopwatch.GetTimestamp();
                        if (System.Diagnostics.Stopwatch.GetElapsedTime(_wsSetDownSince).TotalSeconds > (game.VehicleSpawn.Pending > 0 ? 300 : 10)) // (a big blueprint goes down a slice a tick: the Zero Day Works takes longer than 10 s on the cloud box)
                            WsFail($"the {_wsBlueprint} wasn't set down ({string.Join("; ", game.SandboxHands.Notices.Select(n => n.Item2))})");
                        return;
                    }
                    _wsBody = made.Id;
                    WsSay($"{_wsBlueprint}: construct {made.Id}, {made.PartCount} parts, centre {made.WorldCom:0.0}, radius {made.Radius:0.0} m");
                }
                game.NoclipShot = _wsAt != null; // (a survival world's camera flies too when it is put somewhere)
                p.NoclipWanted = game.NoclipAllowed(p); // (hover where the camera is put)
                var spawned = WsSpawned(game);
                if (_wsAt is { } at)
                    WsEyeTo(game, p, at);
                else if (spawned != null)
                {
                    // Back and up from the blueprint, the way the player looks: all of it in view.
                    var fwd = Vector3.Normalize(new Vector3(spawned.WorldCom.X - p.Position.X, 0, spawned.WorldCom.Z - p.Position.Z) + new Vector3(1e-4f, 0, 0));
                    WsEyeTo(game, p, spawned.WorldCom - fwd * (spawned.Radius * 1.3f + 2) + new Vector3(0, spawned.Radius * 0.6f + 1, 0));
                }
                if (_wsLookAt is { } look)
                    WsLook(game, p.Eye, look);
                else if (_wsYaw != null || _wsPitch != null)
                    (game.LookYaw, game.LookPitch) = (_wsYaw ?? game.LookYaw, _wsPitch ?? game.LookPitch);
                else if (spawned != null)
                    WsLook(game, p.Eye, spawned.WorldCom);
                _wsStep = 3;
                _wsWait = 20; // (the camera and the first fills settle before the script)
                return;
            case 3: // the script
                if (_session is { } sg && sg.SandboxNotice is { Length: > 0 } said && said != _wsNotice)
                    WsSay($"notice: {said}"); // (a refusal or a hint on the HUD)
                _wsNotice = _session?.SandboxNotice ?? "";
                if (WsWaiting())
                    return;
                if (_wsQueue.Count == 0)
                {
                    _wsStep = 4;
                    _wsWait = _wsFrames;
                    return;
                }
                WsRun(_wsQueue.Dequeue(), now);
                return;
            case 4: // settle, then the picture (or a series)
                _wsWait--;
                if (_wsEvery > 0 && (_wsFrames - _wsWait) % _wsEvery == 0 && _wsWait > 0)
                    WsShot($"{_wsShots:000}");
                if (_wsWait > 0)
                    return;
                WsShot(_wsEvery > 0 ? $"{_wsShots:000}" : null);
                _wsStep = 5;
                return;
            case 5:
                WsSay($"done: {_wsSaved.Count} picture(s), {_wsCount} frames");
                foreach (var s in _wsSaved)
                    WsSay($"saved {s}");
                QuitBecause("the WindowShot tool run finished");
                _wsStep = 6;
                return;
        }
    }

    /// <summary>
    /// A wait on the simulation (<c>wait</c>, <c>put</c>, <c>walk</c>, the polling lifter and cutter verbs): N simulation ticks
    /// (<see cref="World.TickRate"/> a second) of real time and at least min(N, 3) frames, so a script lasts as long at 60 fps as
    /// uncapped (counted in frames, at 160 fps a host's "wait 600" ended before its client joined). Every other <c>_wsWait</c> is
    /// frames, as before: the bench, the tour's <c>perf</c>, <c>design drag</c> and <c>station await</c> measure frames.
    /// </summary>
    private static void WsWaitTicks(int n)
    {
        _wsWait = n;
        _wsWaitInTicks = true;
    }

    private static bool _wsWaitInTicks;

    /// <summary>Once a frame in the script: true while the last wait runs (frames, or ticks after <see cref="WsWaitTicks"/>).</summary>
    private static bool WsWaiting()
    {
        if (_wsWait <= 0)
        {
            _wsWaitSeen = 0;
            _wsWaitInTicks = false;
            return false;
        }
        if (!_wsWaitInTicks)
        {
            _wsWait--;
            return true;
        }
        if (_wsWait != _wsWaitSeen)
        {
            _wsWaitSeen = _wsWait;
            _wsWaitSince = System.Diagnostics.Stopwatch.GetTimestamp();
            _wsWaitFrames = 0;
        }
        _wsWaitFrames++;
        if (System.Diagnostics.Stopwatch.GetElapsedTime(_wsWaitSince).TotalSeconds * World.TickRate < _wsWait || _wsWaitFrames < Math.Min(_wsWait, 3))
            return true;
        _wsWait = 0;
        _wsWaitSeen = 0;
        _wsWaitInTicks = false;
        return false;
    }

    /// <summary>A polling verb (it puts itself back on the queue) may look again: true until <paramref name="seconds"/> real seconds after its first look.</summary>
    private static bool WsLiftWait(double seconds)
    {
        if (_wsLiftSince == 0)
            _wsLiftSince = System.Diagnostics.Stopwatch.GetTimestamp();
        if (System.Diagnostics.Stopwatch.GetElapsedTime(_wsLiftSince).TotalSeconds < seconds)
            return true;
        _wsLiftSince = 0;
        return false;
    }

    /// <summary>
    /// Before a verb that presses the game's keys: the mouse held again, as a player's click into their window holds it. Two windows (host and
    /// join) take the focus from each other, and a window that loses it lets the mouse go (Program.cs, OnFocus); the game reads no tool, use or
    /// panel key while the mouse is free (SandboxInput), so a press then did nothing and said nothing. Not while a menu has the mouse.
    /// </summary>
    private static void WsGrabMouse()
    {
        if (_mouseCaptured || MenusOpen)
            return;
        SetMouseCaptured(true);
        WsSay(_mouseCaptured ? "mouse: held again (the window had lost the focus to another)" : "mouse: can't be held (a screen has it)");
    }

    private static Construct? WsSpawned(Game g) => _wsBlueprint.Length > 0 ? g.Constructs.Get(_wsBody) : null;

    /// <summary>
    /// <c>--design NAME|FILE</c> (the host): the design read and registered as DesignCheck does (DesignByName), kept in the world so its body's
    /// elements reach every peer first, and asked for as a blueprint of its body, set down in front of the player (--spawn-at, --spawn-yaw).
    /// </summary>
    private static bool WsSpawnDesign(Game g, Player me)
    {
        if (!g.IsServer)
        {
            WsFail("--design: the host spawns it (a joined client finds it by its elements' names)");
            return false;
        }
        if (DesignByName.Find(_wsDesign, out var why) is not { } f)
        {
            WsFail($"--design: {why}");
            return false;
        }
        if (_wsSpawnAt is { } sp)
            me.Teleport(new Vector3(sp.X, World.Map.GroundHeight(sp.X, sp.Z), sp.Z));
        if (_wsSpawnYaw is { } sy)
            me.Yaw = g.LookYaw = sy * MathF.PI / 180f;
        _wsBlueprint = f.Name;
        _wsBody = (ushort)(g.Constructs.Bodies.Count > 0 ? g.Constructs.Bodies.Max(b => b.Id) : 0);
        g.Constructs.KeepShipDesign(f.Hash);
        var ground = ConstructWorld.Ground(World.Query, me.Position + GravityFrames.FlatForward(me.Position, me.Yaw) * 6f); // (as the Designs tab's spawn: GameSandboxDesigns.cs)
        if (g.VehicleSpawn.RequestBlueprint(DesignParts.BlueprintOf(f.Hash, f.Name), ground, me.Yaw, me.Id, me.Id) is { } busy)
        {
            WsFail($"--design: the spawner refused the {f.Name}: {busy}");
            return false;
        }
        WsSay($"--design: {f.Name} ({f.Hash}, {f.Text.Length} bytes) asked for at {ground:0.0}");
        return true;
    }

    /// <summary>The ground at --spawn-at: under its (x, z) on a flat map; on a planetoid, under the point along its up (a point off the pole is anywhere round the ball).</summary>
    private static Vector3 WsGroundAt(Vector3 sp) =>
        World.Map.Planetoid != null ? ConstructWorld.Ground(World.Query, sp) + GravityFrames.UpAt(sp) * 0.05f : new Vector3(sp.X, World.Map.GroundHeight(sp.X, sp.Z), sp.Z);

    /// <summary>The player's eye to a place (noclip holds them there).</summary>
    private static void WsEyeTo(Game g, Player p, Vector3 eye)
    {
        var feet = eye - (p.Eye - p.Position);
        if (Vector3.DistanceSquared(World.ClampToArena(feet), feet) > 0.01f)
            WsSay($"note: {feet:0.0} is outside {World.Map.Name}'s arena or under its ground: the player stops at the edge (a bigger map: --map)");
        if (!g.IsServer && Vector3.Distance(feet, p.Position) > 1f && _wsClientFlown++ == 0)
            WsSay("note: a joined client's player is the host's to place: a jump here is taken back. The host brings it (bring PART), or it walks (hold MoveForward 2; secs 2)");
        p.Teleport(feet);
    }

    private static void WsLook(Game g, Vector3 eye, Vector3 at)
    {
        var d = at - eye;
        if (d.LengthSquared() < 1e-6f)
            return;
        d = Vector3.Normalize(d);
        if (GravityFrames.Curved)
        {
            (g.LookYaw, g.LookPitch) = GravityFrames.Angles(g.LookFrame, d); // (the look's angles are in the gravity frame there, as Game.LookDir reads them: a round world's side)
            g.LookPitch = Math.Clamp(g.LookPitch, -1.5f, 1.5f);
            return;
        }
        g.LookYaw = MathF.Atan2(d.X, -d.Z);
        g.LookPitch = Math.Clamp(MathF.Asin(Math.Clamp(d.Y, -1f, 1f)), -1.5f, 1.5f);
    }

    /// <summary>The n-th part (from 1) of a name on the spawned blueprint ("Extruder#2"), or any body when nothing was spawned.</summary>
    private static (Construct? C, int Part) WsFind(Game g, string spec)
    {
        if (spec.Trim().Equals("helm", StringComparison.OrdinalIgnoreCase))
            return WsHelm(g, g.Local);
        Construct? only = null; // ("NAME@bN": on body N, past the spawned blueprint; "NAME@w": the newest wrecked loose one of that name)
        if (spec.LastIndexOf("@b", StringComparison.Ordinal) is var ab and > 0 && ushort.TryParse(spec[(ab + 2)..], out var bid))
            (only, spec) = (g.Constructs.Get(bid), spec[..ab]);
        else if (spec.EndsWith("@new", StringComparison.Ordinal)) // ("NAME@new": the newest body holding a part of that name, run 7: one just built by a test step)
        {
            spec = spec[..^4];
            foreach (var b in g.Constructs.Bodies)
                if ((only == null || b.Id > only.Id) && WsCount(b, spec.Trim()) > 0)
                    only = b;
            if (only == null)
                return (null, -1);
        }
        else if (spec.EndsWith("@w", StringComparison.Ordinal))
        {
            spec = spec[..^2];
            foreach (var b in g.Constructs.Bodies)
                if (b.PartCount == 1 && b.Parts[0].Broken && b.DefOf(0).Name.Equals(spec.Trim(), StringComparison.OrdinalIgnoreCase) && (only == null || b.Id > only.Id))
                    only = b;
            if (only == null)
                return (null, -1);
        }
        var hash = spec.LastIndexOf('#');
        var name = hash > 0 ? spec[..hash].Trim() : spec.Trim();
        var nth = hash > 0 && int.TryParse(spec[(hash + 1)..], out var n) ? n : 1;
        if (only != null)
            return WsNth(only, name, nth);
        if (WsSpawned(g) is { } s)
            return WsNth(s, name, nth);
        if (g.IsServer || g.Local is not { } me)
        {
            foreach (var c in g.Constructs.Bodies)
                if (WsNth(c, name, nth) is { C: not null } on)
                    return on;
                else
                    nth -= WsCount(c, name);
            return (null, -1);
        }
        // A joined client spawned nothing, and other bodies hold parts of the same names (a vehicle by the spawn has a Seat too): the n-th
        // on the body nearest this player that has that many, so "Seat" is the host's buggy it was brought to, not the first in the list.
        (Construct? C, int Part) best = (null, -1);
        var bestD = float.MaxValue;
        var holders = 0;
        foreach (var c in g.Constructs.Bodies)
            if (WsNth(c, name, nth) is { C: not null } on)
            {
                holders++;
                var dist = Vector3.Distance(c.WorldCom, me.Position) - c.Radius;
                if (dist < bestD)
                    (best, bestD) = (on, dist);
            }
        if (holders > 1 && best.C != null && WsNoted.Add((best.C.Id, name)))
            WsSay($"note: {holders} bodies hold \"{spec}\": the nearest, construct {best.C.Id} ({best.C.PartCount} parts, {MathF.Max(0, bestD):0.0} m away)");
        return best;
    }

    /// <summary>
    /// Where to aim at a part from this eye: its middle when the crosshair's ray meets the part there, else the first of 26 points over its box
    /// (corners, edges, faces, pulled a tenth in) that it does meet, as a player leans to see a seat past a car's hood. A joined client stands
    /// where the host brought it and can't move its eye to a clear view, so the middle alone was often behind another part.
    /// </summary>
    private static Vector3 WsSeenSpot(Game g, Vector3 eye, Construct c, int part, Vector3 spot)
    {
        bool Meets(Vector3 at)
        {
            var d = at - eye;
            var len = d.Length();
            if (len < 1e-3f)
                return false;
            d /= len;
            var wall = World.RaycastWorld(eye, d, ConstructBuild.Reach + 1);
            return g.Constructs.Raycast(eye, d, MathF.Min(wall, ConstructBuild.Reach + 1), out var h, look: true, noTracks: true) && h.Body == c && h.Part == part;
        }
        if (Meets(spot))
            return spot;
        c.PartBounds(part, out var mn, out var mx);
        var mid = (mn + mx) * 0.5f;
        var half = (mx - mn) * 0.45f;
        c.WorldFrame(c.Parts[part].Seg, out var q, out var t);
        for (var x = -1; x <= 1; x++)
            for (var y = 1; y >= -1; y--) // (the top first: a seat is seen from above)
                for (var z = -1; z <= 1; z++)
                {
                    if (x == 0 && y == 0 && z == 0)
                        continue;
                    var at = t + Vector3.Transform(mid + half * new Vector3(x, y, z), q);
                    if (Meets(at))
                    {
                        WsSay($"aim: the middle of {c.DefOf(part).Name} is hidden from here; aimed at a point of it in view");
                        return at;
                    }
                }
        WsSay($"aim: no point of {c.DefOf(part).Name} in view from {eye:0.0} (another part or the ground is in front)");
        return spot;
    }

    private static readonly HashSet<(ushort, string)> WsNoted = [];
    private static int _wsClientFlown;

    private static (Construct? C, int Part) WsNth(Construct c, string name, int nth)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (WsNamed(c, i, name) && --nth == 0)
                return (c, i);
        return (null, -1);
    }

    private static int WsCount(Construct c, string name)
    {
        var n = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (WsNamed(c, i, name))
                n++;
        return n;
    }

    /// <summary>Is part <paramref name="i"/> called <paramref name="name"/>? A holed part (HullHoles) by its file part's name too.</summary>
    private static bool WsNamed(Construct c, int i, string name)
    {
        var d = c.DefOf(i);
        if (d.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || HullHoles.IsHoled(d) && HullHoles.BaseOf(d).Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            return true;
        if (!DesignParts.IsDesign(d))
            return false;
        if (!WsDesignNames.TryGetValue(d, out var names))
            WsDesignNames[d] = names = DesignByName.NamesOf(d) ?? [];
        foreach (var n in names)
            if (n.Length > 0 && n.Equals(name, StringComparison.OrdinalIgnoreCase))
                return true; // (a design's element by its id, name, kind or role: "near p3", "sit Helm seat", "panel seat")
        return false;
    }

    private static readonly Dictionary<ConstructPartDef, string[]> WsDesignNames = new(ReferenceEqualityComparer.Instance);

    /// <summary>Where a part is looked at: the middle of its first screen, else the middle of the part.</summary>
    private static Vector3 WsPartSpot(Construct c, int part, out Vector3 normal)
    {
        var d = c.DefOf(part);
        if (d.Panels.Length > 0)
        {
            PanelTouch.Frame(c, part, d.Panels[0], out var centre, out normal, out _);
            return centre;
        }
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        normal = Vector3.Zero;
        return t + Vector3.Transform(p.Pos, q);
    }

    private static void WsRun(string action, double now)
    {
        if (_session is not { Local: { } me } g)
        {
            WsFail("the session ended");
            return;
        }
        var parts = action.Split(' ', 2, StringSplitOptions.TrimEntries);
        var verb = parts[0].ToLowerInvariant();
        var arg = parts.Length > 1 ? parts[1] : "";
        WsSay($"> {action}");
        if (WsNavVerb(g, me, verb, arg))
            return;
        if (WsScriptVerb(g, me, verb, arg))
            return; // (secs, hold, seat, where, heard: Program.WindowShotScript.cs)
        if (WsTourVerb(g, me, verb, arg))
            return; // (the tour's actions: Program.WindowShotTour.cs)
        if (WsInvVerb(g, me, verb, arg))
            return; // (run-time parts in the hands, backpack and stores: Program.WindowShotInv.cs)
        if (WsCutVerb(g, me, verb, arg))
            return; // (cut parts: Program.WindowShotCuts.cs)
        if (WsGhostVerb(g, me, verb, arg))
            return; // (the blueprint ghost's actions: Program.WindowShotGhost.cs)
        if (WsDockVerb(g, verb, arg))
            return; // (the Ship Docking Station's: Program.WindowShotDock.cs)
        if (WsHeldVerb(g, verb, arg))
            return; // (the physics gun's swing: Program.WindowShotPhysGun.cs)
        if (WsBoreVerb(g, verb, arg))
            return; // (railgun bores at a part: Program.WindowShotBores.cs)
        if (WsCoreVerb(g, me, verb, arg))
            return; // (core logs and the planner's Section view: Program.WindowShotCores.cs)
        if (WsPlayVerb(g, me, verb, arg))
            return; // (seats, the recycler, copy and paste, a part's numbers: Program.WindowShotPlay.cs)
        switch (verb)
        {
            case "wait":
                if (arg == "bake") // ("wait bake": until a ship design's light bake has finished, none runs and its grid is all on the GPU: ShipLightBake.cs)
                {
                    if (ShipLightBake.Running > 0 || ShipLightBake.Finished == 0 || ConstructRender.ShipLightSending())
                    {
                        _wsQueue.EnqueueFront("wait bake");
                        WsWaitTicks(30);
                    }
                    return;
                }
                WsWaitTicks(int.TryParse(arg, out var w) ? Math.Max(0, w) : 30);
                return;
            case "aimlink":
            {
                // "aimlink PART[#n] [K]": the eye beside the middle of link K (default 0) of PART's body, looking at it, as the player
                // aims at a laid cable; `ui` then prints the look line (the linking tool's names of both ends).
                var sp2 = arg.LastIndexOf(' ');
                var numbered = sp2 > 0 && int.TryParse(arg[(sp2 + 1)..], out _);
                var kk = numbered ? int.Parse(arg[(sp2 + 1)..]) : 0;
                var (lc, _) = WsFind(g, numbered ? arg[..sp2] : arg);
                if (lc == null && !g.IsServer && WsLiftWait(30))
                {
                    _wsQueue.EnqueueFront(action);
                    _wsWait = 30;
                    return;
                }
                _wsLiftSince = 0;
                if (lc == null || kk < 0 || kk >= lc.RouteCount)
                {
                    WsFail($"aimlink: no link {kk} on \"{arg}\"'s body ({lc?.RouteCount ?? 0} links)");
                    return;
                }
                var cnt = lc.Routes[kk].Count;
                var (pa, pb) = (ConstructRoutes.WorldPoint(lc, kk, -1), ConstructRoutes.WorldPoint(lc, kk, 0));
                for (var i = 0; i <= cnt; i++)
                {
                    var (qa, qb) = (ConstructRoutes.WorldPoint(lc, kk, i - 1), ConstructRoutes.WorldPoint(lc, kk, i));
                    if (Vector3.DistanceSquared(qa, qb) > Vector3.DistanceSquared(pa, pb))
                        (pa, pb) = (qa, qb);
                }
                var mid = (pa + pb) * 0.5f;
                var along = Vector3.Normalize(pb - pa + new Vector3(1e-4f, 0, 0));
                var side = Vector3.Cross(along, Vector3.UnitY);
                side = side.LengthSquared() < 1e-4f ? Vector3.UnitX : Vector3.Normalize(side);
                Vector3[] tries = [Vector3.Normalize(side + Vector3.UnitY), Vector3.Normalize(-side + Vector3.UnitY), Vector3.UnitY, side, -side];
                var eye = mid + tries[0] * 1.2f;
                foreach (var t in tries)
                {
                    var e = mid + t * 1.2f;
                    if (g.Constructs.Raycast(e, -t, 1.3f, out var lh) && lh.Body == lc && lh.RoutePlus1 == kk + 1)
                    {
                        eye = e;
                        break;
                    }
                }
                if (g.IsServer)
                    WsEyeTo(g, me, eye);
                else
                    eye = me.Eye; // (a joined client's player is the host's to place: `bring PART` on the host, then this only turns the look)
                WsLook(g, eye, mid);
                WsSay($"aimlink: link {kk} ({ConstructRoutes.Name(lc.Routes[kk].Type)}) of body {lc.Id}, eye {eye:0.00} looking at {mid:0.00}");
                _wsWait = 3;
                return;
            }
            case "aim" or "near" or "panel":
            {
                var spec = verb == "near" && arg.LastIndexOf(' ') is var sp and > 0 && float.TryParse(arg[(sp + 1)..], System.Globalization.CultureInfo.InvariantCulture, out _) ? arg[..sp] : arg;
                var (c, part) = WsFind(g, spec);
                if (c == null && !g.IsServer && WsLiftWait(30))
                {
                    _wsQueue.EnqueueFront(action); // (a joined client: the host's bodies may not have reached it yet; looks again for 30 s)
                    _wsWait = 30;
                    return;
                }
                _wsLiftSince = 0;
                if (c == null)
                {
                    WsFail($"no part \"{spec}\"");
                    return;
                }
                var spot = WsPartSpot(c, part, out var normal);
                if (verb == "near")
                {
                    var dist = spec.Length < arg.Length ? float.Parse(arg[(spec.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture) : 1.6f;
                    var away = normal != Vector3.Zero ? normal : Vector3.Normalize(new Vector3(me.Eye.X - spot.X, 0, me.Eye.Z - spot.Z) + new Vector3(1e-4f, 0, 0));
                    WsEyeTo(g, me, spot + away * dist + (normal == Vector3.Zero ? new Vector3(0, dist * 0.6f + 0.5f, 0) : Vector3.Zero)); // (no screen: from above and aside)
                }
                if (verb == "panel")
                {
                    WsDumpPanels(g, c, part);
                    return;
                }
                WsLook(g, me.Eye, WsSeenSpot(g, me.Eye, c, part, spot));
                _wsWait = 3;
                return;
            }
            case "stock": // what a store holds by name (slots, and kinds: a rack's pieces too) as this peer has it, and the loose one-part bodies within 6 m of it
            {
                var (sc, spart) = WsFind(g, arg);
                if (sc == null)
                {
                    WsFail($"no part \"{arg}\"");
                    return;
                }
                var held = new SortedDictionary<string, int>(StringComparer.Ordinal);
                void Count(ushort id, int n)
                {
                    if (id != ConstructParts.None && n > 0)
                        held[ConstructParts.Def(id).Name] = held.GetValueOrDefault(ConstructParts.Def(id).Name) + n;
                }
                if (g.Constructs.StoreOf(sc, spart) is { } sst)
                {
                    for (var k = 0; k < sst.SlotCount; k++)
                        Count(sst.Def[k], sst.Count[k]);
                    for (var k = 0; k < sst.KindN; k++)
                        Count(sst.KindDef![k], sst.KindCount![k]);
                }
                var bulk = g.Constructs.StoreOf(sc, spart) is { } bst && (bst.Amount > 0 || bst.InAmount > 0)
                    ? $" (bulk {bst.Amount} {RecyclingTable.Current.NameOf(bst.Material)}{(bst.InAmount > 0 ? $", input {bst.InAmount} {RecyclingTable.Current.NameOf(bst.InMaterial)}" : "")})" : ""; // (a bin's or a machine's bulk too)
                WsSay($"stock: {sc.DefOf(spart).Name}: {(held.Count == 0 ? "nothing" : string.Join(", ", held.Select(kv => $"{kv.Key} x{kv.Value}")))}{bulk}");
                var spotS = WsPartSpot(sc, spart, out _);
                var reach = 6 + (sc.DefOf(spart).BoundsMax - sc.DefOf(spart).BoundsMin).Length(); // (6 m past a big machine's far side)
                var loose = new SortedDictionary<string, int>(StringComparer.Ordinal);
                foreach (var b in g.Constructs.Bodies)
                    if (b != sc && b.PartCount == 1 && Vector3.Distance(b.WorldCom, spotS) < reach)
                        loose[b.DefOf(0).Name] = loose.GetValueOrDefault(b.DefOf(0).Name) + 1;
                WsSay($"stock: loose near it: {(loose.Count == 0 ? "nothing" : string.Join(", ", loose.Select(kv => $"{kv.Key} x{kv.Value}")))}");
                return;
            }
            case "feed": // host: a piece by its key into a press's bay, by the bays' own rule (its Piece in's: refused with the reason, or taken)
            {
                var keyAt = arg.IndexOf(" " + Extrusion.Prefix, StringComparison.Ordinal); // (PRESS may be two words: "Medium Press#1 2 Extrusion ...")
                var head = keyAt > 0 ? arg[..keyAt] : "";
                var sp = head.LastIndexOf(' ');
                var (fc, fpart) = sp > 0 && g.IsServer ? WsFind(g, head[..sp]) : (null, 0);
                if (fc == null || !int.TryParse(head[(sp + 1)..], out var fbay) || ConstructParts.Find(arg[(keyAt + 1)..]) is not { IsExtrusion: true } piece || g.Constructs.StoreOf(fc, fpart) is not { } fst)
                {
                    WsFail("feed PRESS[#n] BAY EXTRUSION-KEY (on the host or offline)");
                    return;
                }
                var why = ConstructPress.Refusal(PressTable.Current, fc, fpart, fbay - 1, piece.ExKey); // (the store's byte keeps an earlier refusal a while)
                var taken = ConstructPress.TakeFromConveyor(g.Constructs, World.Query, fc, fpart, fbay - 1, piece, 1, 0);
                WsSay($"feed: {piece.Name} into bay {fbay}: {(taken ? "taken" : why != BayRefuse.None ? $"refused ({why})" : "not taken (no room out of its mouth, or the bay is full)")}");
                _wsWait = 2;
                return;
            }
            case "kit": // host: N of a part or a material into a press's bay 2 (its kit hopper), by the hopper's own rule
            {
                var bits = arg.Split(' ');
                var at = Array.FindIndex(bits, b => int.TryParse(b, out _));
                var (kc, kpart) = at > 0 && at < bits.Length - 1 && g.IsServer ? WsFind(g, string.Join(' ', bits[..at])) : (null, 0);
                if (kc == null)
                {
                    WsFail("kit PRESS[#n] N PART-OR-MATERIAL (on the host or offline)");
                    return;
                }
                var n = int.Parse(bits[at]);
                var what = string.Join(' ', bits[(at + 1)..]);
                var took = 0;
                if (ConstructParts.Find(what) is { } kp && RecyclingTable.Current.IdOf(what) == 0)
                    for (var k = 0; k < n && ConstructPress.FeedKitPart(g.Constructs, kc, kpart, kp); k++)
                        took++;
                else
                    took = ConstructPress.FeedKitMaterial(g.Constructs, kc, kpart, n, RecyclingTable.Current.IdOf(what));
                WsSay($"kit: {took} of {n} {what} went into bay 2");
                _wsWait = 2;
                return;
            }
            case "timed": // host: machines work as in survival (their time and power) in this creative world
                g.Constructs.TimedMachines = true;
                WsSay("timed: machines take their time and need power");
                return;
            case "poke": // host: a button pressed as F presses it on the server (ConstructEdits.Use: its hold time), for a check that needs no aim
            {
                var (pc, ppart) = g.IsServer ? WsFind(g, arg) : (null, 0);
                if (pc == null || pc.DefOf(ppart).Logic is not (CLogic.Button or CLogic.Switch))
                {
                    WsFail($"poke: no button or switch \"{arg}\" (on the host or offline)");
                    return;
                }
                ref var bp = ref pc.Parts[ppart];
                if (pc.DefOf(ppart).Logic == CLogic.Switch)
                    bp.State ^= 1; // (a switch: flipped, as F flips a latched one)
                else if (ConstructConfig.Get(bp, bp.D, CfgKey.Latched, 0) >= 0.5f)
                    bp.State ^= 1; // (latched: push on, push off)
                else
                    bp.Count = (ushort)Math.Max(1, (int)MathF.Round(ConstructConfig.Get(bp, bp.D, CfgKey.Hold, ConstructLogic.ButtonSeconds) * World.TickRate));
                pc.Wake();
                WsSay($"poke: pressed the {pc.DefOf(ppart).Name}");
                _wsWait = 2;
                return;
            }
            case "local": // "local X,Y,Z [LX,LY,LZ]": the eye at that point in the spawned body's own frame (a spot on a design's floor, to feetup onto), looking at the second when given
            {
                var lsp = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                arg = lsp.Length > 0 ? lsp[0] : "";
                var lookAt = lsp.Length > 1 ? lsp[1].Split(',') : null;
                var lv = arg.Split(',');
                if (WsSpawned(g) is not { } lc || lv.Length != 3 || !lv.All(o => float.TryParse(o, System.Globalization.CultureInfo.InvariantCulture, out _)))
                {
                    WsFail("local X,Y,Z");
                    return;
                }
                var lp = new Vector3(float.Parse(lv[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(lv[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(lv[2], System.Globalization.CultureInfo.InvariantCulture));
                WsEyeTo(g, me, lc.ToWorld(lp));
                if (lookAt is { Length: 3 } && lookAt.All(o => float.TryParse(o, System.Globalization.CultureInfo.InvariantCulture, out _)))
                    WsLook(g, lc.ToWorld(lp), lc.ToWorld(new Vector3(float.Parse(lookAt[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(lookAt[1], System.Globalization.CultureInfo.InvariantCulture), float.Parse(lookAt[2], System.Globalization.CultureInfo.InvariantCulture))));
                _wsWait = 3;
                return;
            }
            case "joints": // each joint of the spawned body as this peer has it: its part, type, angle (a piston's metres), limits and input
                if (WsSpawned(g) is { } jc)
                {
                    WsSay(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"joints: body at <{jc.Pos.X:0.000}, {jc.Pos.Y:0.000}, {jc.Pos.Z:0.000}> rot {jc.Rot.X:0.00000} {jc.Rot.Y:0.00000} {jc.Rot.Z:0.00000} {jc.Rot.W:0.00000}"));
                    for (var j = 0; j < jc.JointCount; j++)
                    {
                        ref var jt = ref jc.Joints[j];
                        WsSay(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"joints: {j} {jc.DefOf(jt.Hinge).Name} {jt.Type} at {jt.Angle:0.000} ({jt.Min:0.00}..{jt.Max:0.00}) input {jt.Input:0.00} wired {jt.Wired} axis {jt.Axis} pivot {jt.Pivot} seg {jc.SegMass[j + 1]:0} kg"));
                    }
                }
                else
                    WsSay("joints: no spawned body");
                return;
            case "engines": // each modular engine of the spawned body as this peer derives it (sized parts phase 5: host and client agree): its readout, scale, stroke, revs and whether it runs
                if ((WsSpawned(g) ?? g.Constructs.Bodies.FirstOrDefault(b => b.ModCount > 0)) is { ModEngines: { } mes } ec)
                    for (var k = 0; k < ec.ModCount; k++)
                    {
                        var me2 = mes[k];
                        me2.Rpm(EngineRules.Current, out var idle, out var peak, out var max);
                        WsSay(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"engines: {k} {ConstructEngine.Readout(me2)}; scale {me2.Scale:0.###} ({ConstructEngine.SizeNames[me2.Size]}), stroke {me2.Stroke:0.###}, {me2.Kw:0.#} kW, idle {idle:0} rpm, peak {peak:0}, limiter {max:0}, {me2.Kw * 1000 / (peak / ConstructDrive.RpmPerRadS):0} N m; fault {me2.Fault}; running {ec.EngineRunning}, rpm now {ec.Rpm:0}"));
                    }
                else
                    WsSay("engines: no body with a modular engine");
                return;
            case "guns": // each gun of the spawned body as this peer derives it (sized parts: host and client agree): its part, problem, reach, spread, damage and rate
                if ((WsSpawned(g) ?? g.Constructs.Bodies.OrderByDescending(b => b.GunCount).FirstOrDefault(b => b.GunCount > 0)) is { } gc) // (a client spawned nothing: the body with the most guns)
                    for (var k = 0; k < gc.GunCount; k++)
                    {
                        ref var cg = ref gc.Guns[k];
                        WsSay(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"guns: {k} {gc.DefOf(cg.Part).Name}: {(cg.Problem.Length > 0 ? cg.Problem : "fires")}, reach {cg.MaxRange:0.##} m, spread {cg.Spread * 180 / MathF.PI:0.####} deg, damage {cg.Def?.Damage ?? 0}, every {cg.Interval} ticks, {cg.Shots} a shot, {cg.PerShot} rounds a shot, magazine drawn {(cg.MagPart >= 0 ? gc.ScaleOf(cg.MagPart) : 0)}x"));
                        if (k == gc.GunCount - 1)
                            for (var l = 0; l < gc.LinkCount; l++) // (each gun part's link: its two sockets as drawn should meet)
                            {
                                ref var lk = ref gc.Links[l];
                                if (lk.A >= gc.PartCount || lk.B >= gc.PartCount || gc.DefOf(lk.A).Role is not (PartRole.GunPart or PartRole.Gun) || gc.DefOf(lk.B).Role is not (PartRole.GunPart or PartRole.Gun))
                                    continue;
                                gc.SocketAt(lk.A, lk.SA, out var sa, out _);
                                gc.SocketAt(lk.B, lk.SB, out var sb, out _);
                                WsSay(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"guns: link {gc.DefOf(lk.A).Name} ({gc.ScaleOf(lk.A)}x) to {gc.DefOf(lk.B).Name} ({gc.ScaleOf(lk.B)}x): sockets {Vector3.Distance(sa, sb):0.###} m apart"));
                            }
                    }
                else
                    WsSay("guns: no spawned body");
                return;
            case "fitpart" when g.IsServer: // host: "fitpart NAME | PART[#n] SOCKET": the nearest loose one-part body of NAME fitted onto that socket by the build rules (Place, Attach), its own matching socket first, as the hand's fit does; the loose body goes
            {
                var bar = arg.IndexOf('|');
                var rest = bar < 0 ? "" : arg[(bar + 1)..].Trim();
                var sp = rest.LastIndexOf(' ');
                var (fc, fpart) = sp > 0 ? WsFind(g, rest[..sp]) : (null, 0);
                if (bar < 0 || fc == null)
                {
                    WsFail("fitpart NAME | PART[#n] SOCKET (on the host)");
                    return;
                }
                var name = arg[..bar].Trim();
                var at = WsPartSpot(fc, fpart, out _);
                Construct? loose = null;
                foreach (var b in g.Constructs.Bodies)
                    if (b != fc && b.PartCount == 1 && b.DefOf(0).Name == name && (loose == null || Vector3.Distance(b.WorldCom, at) < Vector3.Distance(loose.WorldCom, at)))
                        loose = b;
                var socket = Array.FindIndex(fc.DefOf(fpart).Sockets, s => s.Name == rest[(sp + 1)..]);
                if (loose == null || socket < 0)
                {
                    WsFail($"fitpart: {(loose == null ? $"no loose \"{name}\"" : $"no socket \"{rest[(sp + 1)..]}\"")}");
                    return;
                }
                var def = loose.DefOf(0);
                string? why = "no socket of its fits";
                var first = true;
                foreach (var ds in Enumerable.Range(0, def.Sockets.Length).OrderBy(s => def.Sockets[s].Name == "back" ? 0 : 1)) // (a gun part's "back" first: it goes on by its rear)
                {
                    if (why == null)
                        break;
                    var pw = ConstructBuild.Place(fc, fpart, socket, def, ds, 0, out var ghost);
                    if (pw == null)
                        why = ConstructBuild.Attach(g.Constructs, fc, def, ghost) >= 0 ? null : "attach refused";
                    else if (first)
                        why = pw;
                    first = false;
                }
                if (why == null)
                    g.Constructs.Remove(loose);
                WsSay($"fitpart: {name} onto {fc.DefOf(fpart).Name} {rest[(sp + 1)..]}: {why ?? "fitted"}");
                _wsWait = 3;
                return;
            }
            case "plate" when g.IsServer: // host: "plate DIST": a Plate Steel 1 m (armour 20) stood up DIST m out from the spawned body's first gun along its aim, as a body of its own; "plate" again prints its health
            {
                if (_wsPlate != null && g.Constructs.Bodies.Contains(_wsPlate))
                {
                    WsSay($"plate: at {_wsPlate.WorldCom.X:0.0},{_wsPlate.WorldCom.Y:0.0},{_wsPlate.WorldCom.Z:0.0}, health {_wsPlate.Parts[0].Health:0.#} of {_wsPlate.DefOf(0).Health:0.#}{(_wsPlate.Parts[0].Broken ? ", wrecked" : "")}{(WsSpawned(g) is { GunCount: > 0 } gb && gb.Guns[0].Part < gb.PartCount ? $"; the gun holds {gb.Parts[gb.Guns[0].Part].Rounds} rounds, {gb.Guns[0].BoxCount} ammo box(es) reach it, the first holding {(gb.Guns[0].BoxCount > 0 ? gb.Parts[gb.GunBoxes[0]].Rounds : 0)}, reload {gb.Parts[gb.Guns[0].Part].Reload}, trigger in {gb.Parts[gb.Guns[0].Part].In:0.##} of {gb.Parts[gb.Guns[0].Part].InCount} wire(s), body asleep {gb.Asleep}" : "")}");
                    return;
                }
                if (_wsPlate != null && arg.Length == 0)
                {
                    WsSay("plate: gone (shot to pieces)");
                    return;
                }
                if (WsSpawned(g) is not { GunCount: > 0 } pc || ConstructParts.Find("Plate Steel 1 m") is not { } pd || !float.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dist))
                {
                    WsFail("plate DIST (on the host, a spawned body with a gun)");
                    return;
                }
                ref var cg = ref pc.Guns[0];
                pc.WorldFrame(pc.Parts[cg.Part].Seg, out var q, out var t);
                var from = t + Vector3.Transform(cg.Muzzle, q);
                var aim = Vector3.Normalize(Vector3.Transform(cg.Forward, q) with { Y = 0 });
                var spot = from + aim * dist;
                _wsPlate = ConstructBuild.PlaceNew(g.Constructs, pd, new FreePlacement { Pos = spot - new Vector3(0, 0.4f, 0), Rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(aim.X, aim.Z)) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2), Anchor = true }); // (stood up across the line of fire, pinned)
                WsSay($"plate: {(_wsPlate == null ? "not placed" : $"body {_wsPlate.Id} at {spot.X:0.0},{spot.Y:0.0},{spot.Z:0.0}, health {_wsPlate.Parts[0].Health:0.#}")}; the muzzle at {from.X:0.0},{from.Y:0.0},{from.Z:0.0} aims {aim.X:0.00},{aim.Z:0.00}");
                _wsWait = 3;
                return;
            }
            case "saveworld" or "loadworld": // host: the world saved under a name through the real save and copied out, or (a fresh process) that copy loaded; then the run-time parts of every body
            {
                WsSay($"{verb}: " + (verb == "saveworld" ? g.StationSaveProbe(arg) : g.StationLoadProbe(arg)));
                foreach (var b in g.Constructs.Bodies)
                {
                    var made = new SortedDictionary<string, int>(StringComparer.Ordinal);
                    for (var i = 0; i < b.PartCount; i++)
                        if (b.DefOf(i).RuntimeMade)
                            made[b.DefOf(i).Name] = made.GetValueOrDefault(b.DefOf(i).Name) + 1;
                    if (made.Count > 0)
                        WsSay($"{verb}: body {b.Id} ({b.PartCount} parts): {string.Join(", ", made.Select(kv => $"{kv.Key} x{kv.Value}"))}");
                    for (var i = 0; i < b.PartCount; i++) // (a spilled bundle's material and worth; a Line Console's Made count)
                        if (b.DefOf(i).Name == ConstructStorage.MaterialBundle)
                            WsSay($"{verb}: body {b.Id}: Material Bundle of {RecyclingTable.Current.NameOf(b.Parts[i].Setting)}, worth {b.Parts[i].Rounds}");
                        else if (b.Parts[i].LineMade != 0)
                            WsSay($"{verb}: body {b.Id}: {b.DefOf(i).Name} part {i}: Made {b.Parts[i].LineMade}");
                }
                _wsWait = 5;
                return;
            }
            case "waitnear": // "waitnear PART[#n] [M]": the script waits (up to 90 s) until this player stands within M m (the use reach) of the part: a joined client waits for the host's "bring", or its own walk, before it aims
            {
                var cut = arg.LastIndexOf(' ');
                var wm = 0f;
                var hasM = cut > 0 && float.TryParse(arg[(cut + 1)..], System.Globalization.CultureInfo.InvariantCulture, out wm);
                var within = hasM ? wm : ConstructBuild.UseReach;
                var (nc, npart) = WsFind(g, hasM ? arg[..cut] : arg);
                var gap = nc != null ? Vector3.Distance(me.Eye, WsPartSpot(nc, npart, out _)) : float.MaxValue;
                if (gap > within && WsLiftWait(90))
                {
                    _wsQueue.EnqueueFront(action);
                    _wsWait = 15;
                    return;
                }
                _wsLiftSince = 0;
                if (gap > within)
                {
                    WsFail($"waitnear: {(nc == null ? "no such part" : $"still {gap:0.0} m from it")} after 90 s (eye {me.Eye:0.0})");
                    return;
                }
                WsSay($"waitnear: {gap:0.0} m from {nc!.DefOf(npart).Name} of construct {nc.Id}");
                _wsWait = 10; // (the host's placing settles)
                return;
            }
            case "plannertab": // "plannertab N": the open Planner Console panel shows tab N (0 Lines ... 6 Blueprints, 7 Map, 8 Stock)
                Ui.PlannerTab = int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
                WsSay($"plannertab: {(Ui.PlannerOpen ? "open" : "the planner isn't open")}, tab {Ui.PlannerTab}");
                _wsWait = 3;
                return;
            case "stockmark": // "stockmark N": the open Planner Console's Stock tab marks its N-th row shown, as a click on it does
                Ui.PlannerStockPick = int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
                WsSay($"stockmark: {(Ui.PlannerOpen ? "open" : "the planner isn't open")}, row {Ui.PlannerStockPick}");
                _wsWait = 3;
                return;
            case "use":
                WsGrabMouse();
                _wsPress = GameAction.Interact;
                _wsWait = 3;
                return;
            case "key":
                if (!Enum.TryParse<GameAction>(arg, true, out var ga))
                {
                    WsFail($"no action \"{arg}\" ({string.Join(", ", Enum.GetNames<GameAction>())})");
                    return;
                }
                WsGrabMouse();
                _wsPress = ga;
                _wsWait = 3;
                return;
            case "wheel":
                WsGrabMouse(); // (the wheel's game uses read the held mouse: OnScroll)
                ScrollInput(int.TryParse(arg, out var by) ? by : 1);
                _wsWait = 2;
                return;
            case "tool":
                if (!Enum.TryParse<ConstructTool>(arg, true, out var tool))
                {
                    WsFail($"no tool \"{arg}\" ({string.Join(", ", Enum.GetNames<ConstructTool>())})");
                    return;
                }
                g.SandboxSend(CActKind.Tool, part: (byte)tool);
                _wsWait = 5;
                return;
            case "touch":
                WsTouch(g, me, arg);
                return;
            case "ladder" or "ladderclimb" when g.IsServer: // host: "ladder PART[#n] foot|top": this player out of the flight, standing at that end of a ladder; then F on it (ConstructRide.ClimbLadder)
            {
                var cut = arg.LastIndexOf(' ');
                var end = cut > 0 ? arg[(cut + 1)..].ToLowerInvariant() : "";
                var (c, part) = WsFind(g, cut > 0 ? arg[..cut] : arg);
                if (c == null || part < 0 || c.DefOf(part).LadderTop <= 0 || end is not ("foot" or "top"))
                {
                    WsFail("ladder PART[#n] foot|top (a ladder)");
                    return;
                }
                if (verb == "ladderclimb" && Game.LadderOnShutDoor(c, part))
                {
                    var dw = ConstructDoors.Use(g.Constructs, c, part); // (as F on it does: CActKind.Use)
                    WsSay($"ladder: F works its door: {(dw == "" ? "opening" : dw)}");
                    _wsWait = 1;
                    return;
                }
                if (verb == "ladderclimb" && ConstructRide.OpenWay(g.Constructs, c, part))
                {
                    WsSay("ladder: F opens the way (its hatches and sections)"); // (as F on it does: GameSandbox Use)
                    _wsWait = 1;
                    return;
                }
                if (verb == "ladderclimb")
                {
                    var why = g.SandboxGrabOn(me, c, part, ladder: true);
                    WsSay(why == null ? $"ladder: climbing {(end == "top" ? "down" : "up")} {c.DefOf(part).Name} #{part}" : $"ladder: refused: {why}");
                    _wsWait = 1;
                    return;
                }
                me.NoclipWanted = false;
                g.NoclipShot = false;
                me.Sim.Noclip = false;
                ConstructRide.LadderEnds(c.DefOf(part), out var lfoot, out var ltop);
                ref var lp = ref c.Parts[part];
                c.WorldFrame(lp.Seg, out var lq, out var lt);
                me.Teleport(lt + Vector3.Transform(lp.Pos + Rot24.Apply(lp.Rot, end == "top" ? ltop : lfoot), lq) + new Vector3(0, 0.05f, 0));
                _wsQueue.EnqueueFront($"ladderclimb {arg}");
                WsWaitTicks(30); // (on their feet, in the ship's frame, before F)
                return;
            }
            case "zlist" when g.IsServer: // host: "zlist [R]": the live zombies within R m (default 150) of this player by state, the nearest three and the horde's whole count (play-proof probe)
            {
                var zl = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var r = zl.Length > 0 && float.TryParse(zl[0], System.Globalization.CultureInfo.InvariantCulture, out var zr) ? zr : 150f;
                int near = 0, all = 0;
                var states = new Dictionary<ZState, int>();
                var closest = new List<(float D, Zombie Z)>();
                foreach (var z in g.Horde)
                {
                    if (!z.Alive)
                        continue;
                    all++;
                    var d = Vector3.Distance(z.Sim.Position, me.Position);
                    if (d > r)
                        continue;
                    near++;
                    states[z.State] = states.GetValueOrDefault(z.State) + 1;
                    closest.Add((d, z));
                }
                WsSay($"zlist: {near} live within {r:0} m ({string.Join(", ", states.Select(kv => $"{kv.Key} {kv.Value}"))}); {all} live in all; nearest: "
                    + string.Join("; ", closest.OrderBy(c => c.D).Take(3).Select(c => $"#{c.Z.Id} {c.D:0} m {c.Z.State} hp {c.Z.Health}/{c.Z.MaxHealth} at {c.Z.Sim.Position:0.0} v {c.Z.Sim.Velocity.Length():0.0} target {c.Z.Target}")));
                if (zl.Length > 2 && zl[1] == "go" && closest.Count > 0 && float.TryParse(zl[2], System.Globalization.CultureInfo.InvariantCulture, out var goD))
                {
                    // ("zlist R go D": a test state, this player stood D m from the nearest, on the way from where they were)
                    var zp0 = closest.MinBy(c => c.D).Z.Sim.Position;
                    var back = me.Position - zp0;
                    back -= Vector3.Normalize(zp0) * Vector3.Dot(back, Vector3.Normalize(zp0));
                    me.Teleport(zp0 + Vector3.Normalize(back) * goD + Vector3.Normalize(zp0) * 0.05f);
                    zl[1] = "look";
                }
                if (zl.Length > 1 && zl[1] == "look" && closest.Count > 0)
                {
                    // ("zlist R look": the look turned to the nearest, as a player turns to face it)
                    var zp = closest.MinBy(c => c.D).Z.Sim.Position;
                    var to = zp + Vector3.Normalize(zp) * 0.8f - me.Eye;
                    (g.LookYaw, g.LookPitch) = GravityFrames.Curved ? GravityFrames.Angles(me.Position, to) : (MathF.Atan2(to.X, -to.Z), MathF.Asin(Math.Clamp(Vector3.Normalize(to).Y, -1f, 1f)));
                }
                return;
            }
            case "ztype" when g.IsServer: // host: "ztype KEY[,KEY...] [DIST]": one zombie of each type (ZombiesRules.json "types") rising in a row DIST m (default 4) ahead, facing the eye: a type's size, colours and dress
            {
                var zargs = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var dist = zargs.Length > 1 && float.TryParse(zargs[1], System.Globalization.CultureInfo.InvariantCulture, out var dd) ? dd : 4f;
                var keys = zargs.Length > 0 ? zargs[0].Split(',') : [];
                var fwd = World.FlatForward(me.Yaw);
                var side = World.FlatRight(me.Yaw);
                for (var i = 0; i < keys.Length; i++)
                {
                    var t = g.ZRules.TypeIndex(keys[i]);
                    var feet = me.Position + fwd * dist + side * ((i - (keys.Length - 1) * 0.5f) * 1.6f);
                    if (t < 0 || g.SandboxSpawnTypeAt(feet, t, me.Position, now) == null)
                    {
                        WsFail($"ztype: no zombie of \"{keys[i]}\" (a type key, a Sandbox map, room in the horde)");
                        return;
                    }
                    Console.WriteLine($"[window-shot] ztype {keys[i]} at {feet.X:0.0},{feet.Y:0.0},{feet.Z:0.0}");
                }
                _wsWait = 1;
                return;
            }
            case "zlurk" when g.IsServer: // host: "zlurk KIND[,KIND...] [DIST] [hold]": one zombie lying in wait of each kind (snag: a barkback, prone: a walker, under: a mire, perch: a dropper) in a row DIST m (default 14) ahead (ZombiesAmbush.cs)
            {
                var zargs = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var dist = zargs.Length > 1 && float.TryParse(zargs[1], System.Globalization.CultureInfo.InvariantCulture, out var dd) ? dd : 14f;
                var kinds = zargs.Length > 0 ? zargs[0].Split(',') : [];
                var fwd = GravityFrames.FlatForward(me.Position, me.Yaw);
                var side = Vector3.Normalize(Vector3.Cross(fwd, GravityFrames.UpAt(me.Position)));
                for (var i = 0; i < kinds.Length; i++)
                {
                    if (!Enum.TryParse<ZombieLurk>(kinds[i], true, out var lk) || lk == ZombieLurk.None)
                    {
                        WsFail($"zlurk: \"{kinds[i]}\" is not snag, prone, under or perch");
                        return;
                    }
                    var key = lk switch { ZombieLurk.Snag => "barkback", ZombieLurk.Under => "mire", ZombieLurk.Perch => "dropper", _ => "walker" };
                    var feet = ConstructWorld.Ground(World.Query, me.Position + fwd * dist + side * ((i - (kinds.Length - 1) * 0.5f) * 2.5f));
                    if (g.CheckSpawnLurker(feet, key, lk, now) is not { } z)
                    {
                        WsFail($"zlurk: no {lk} near {feet.X:0.0},{feet.Y:0.0},{feet.Z:0.0} (a trunk for a perch, shallows for under)");
                        return;
                    }
                    if (zargs.Length > 2 && zargs[2].Equals("hold", StringComparison.OrdinalIgnoreCase))
                        z.LurkCheckAt = double.MaxValue; // ("hold": it never looks for anyone, so a picture up close shows it waiting; a hit still wakes it)
                    Console.WriteLine($"[window-shot] zlurk {lk} ({key}) at {z.Position.X:0.0},{z.Position.Y:0.0},{z.Position.Z:0.0}");
                }
                _wsWait = 1;
                return;
            }
            case "zcrowd" when g.IsServer: // host: "zcrowd N [DIST]": a crowd group of N, DIST m (default 60) ahead: every biome row's cast on a map with them, as a surge past the cap (MASS-HORDE.md "Kinds"), else walkers
            {
                var zargs = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var n = zargs.Length > 0 && int.TryParse(zargs[0], out var zn) ? Math.Clamp(zn, 65, Game.SpawnZombieMax) : 2000;
                var dist = zargs.Length > 1 && float.TryParse(zargs[1], System.Globalization.CultureInfo.InvariantCulture, out var dd) ? dd : 60f;
                var at = ConstructWorld.Ground(World.Query, me.Position + GravityFrames.FlatForward(me.Position, me.Yaw) * dist);
                if (World.Map.Sandbox?.Wilds is { Biomes.Count: > 0 } wilds && wilds.Biomes.Where(b => b.CastKeys.Count > 0).ToList() is { Count: > 0 } rows)
                    for (var k = 0; k < rows.Count; k++)
                        g.SelfTestQueueCrowdCast(at, n / rows.Count + (k == 0 ? n % rows.Count : 0), rows[k]);
                else if (g.SandboxSpawnRequest(me, SbSpawnKind.Zombies, BotDifficulty.Normal, SbLoadKind.Class, 0, 1, n, at) is { } why)
                    Console.WriteLine($"[window-shot] zcrowd: {why}");
                Console.WriteLine($"[window-shot] zcrowd {n} at {at.X:0.0},{at.Y:0.0},{at.Z:0.0}");
                _wsWait = 1;
                return;
            }
            case "person": // "person NAME X,UP,Z": the eye that far from a person's body (a player or a crew member) along the world's x, up and z, looking at their chest
            {
                var cut = arg.LastIndexOf(' ');
                var off = cut > 0 ? arg[(cut + 1)..].Split(',') : [];
                var who = cut > 0 ? g.Players.Values.FirstOrDefault(q => q.Alive && q.Name.Equals(arg[..cut], StringComparison.OrdinalIgnoreCase)) : null;
                if (who == null || off.Length != 3 || !off.All(o => float.TryParse(o, System.Globalization.CultureInfo.InvariantCulture, out _)))
                {
                    WsFail("person NAME X,UP,Z (someone alive by that name)");
                    return;
                }
                var v = off.Select(o => float.Parse(o, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var at = who.RenderPosition + Vector3.UnitY;
                WsEyeTo(g, me, at + new Vector3(v[0], v[1], v[2]));
                WsLook(g, me.Eye, at);
                _wsWait = 3;
                return;
            }
            case "from": // "from PART[#n] SIDE,UP,OUT": the eye that far beside, above and in front of the part's screen (OUT negative: behind it), looking at it
            {
                var cut = arg.LastIndexOf(' ');
                var off = cut > 0 ? arg[(cut + 1)..].Split(',') : [];
                var (c, part) = WsFind(g, cut > 0 ? arg[..cut] : arg);
                if (c == null || off.Length != 3 || !off.All(o => float.TryParse(o, System.Globalization.CultureInfo.InvariantCulture, out _)))
                {
                    WsFail("from PART[#n] SIDE,UP,OUT");
                    return;
                }
                var v = off.Select(o => float.Parse(o, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var spot = WsPartSpot(c, part, out var normal);
                if (normal == Vector3.Zero)
                    normal = Vector3.UnitZ;
                WsEyeTo(g, me, spot + Vector3.Cross(Vector3.UnitY, normal) * v[0] + Vector3.UnitY * v[1] + normal * v[2]);
                WsLook(g, me.Eye, spot);
                _wsWait = 3;
                return;
            }
            case "inside": // "inside PART[#n] X,Y,Z LX,LY,LZ": the eye at a point in the part's own frame, looking at another (a room in a big hull piece)
            {
                var bits = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                float[]? Vec(string t)
                {
                    var q = t.Split(',');
                    var o = new float[3];
                    return q.Length == 3 && q.Select((x, i) => float.TryParse(x, System.Globalization.CultureInfo.InvariantCulture, out o[i])).All(b => b) ? o : null;
                }
                var (c, part) = bits.Length >= 3 ? WsFind(g, string.Join(' ', bits[..^2])) : (null, -1);
                if (c == null || Vec(bits[^2]) is not { } e || Vec(bits[^1]) is not { } l)
                {
                    WsFail("inside PART[#n] X,Y,Z LX,LY,LZ");
                    return;
                }
                var seg = c.Parts[part].Seg;
                Vector3 W(float[] v) => c.SegToWorld(seg, c.Parts[part].Pos + Rot24.Apply(c.Parts[part].Rot, new Vector3(v[0], v[1], v[2])));
                g.NoclipShot = true;
                me.NoclipWanted = g.NoclipAllowed(me);
                WsEyeTo(g, me, W(e));
                WsLook(g, me.Eye, W(l));
                _wsWait = 3;
                return;
            }
            case "mains":
            {
                var (c, part) = WsFind(g, "Switch");
                if (c == null)
                {
                    WsFail("no Switch on the blueprint");
                    return;
                }
                var wantOff = arg.Equals("off", StringComparison.OrdinalIgnoreCase);
                if (c.MainsOff == wantOff)
                    return;
                var spot = WsPartSpot(c, part, out _);
                WsEyeTo(g, me, spot + Vector3.Normalize(new Vector3(me.Eye.X - spot.X, 0, me.Eye.Z - spot.Z) + new Vector3(1e-4f, 0, 0)) * 1.4f + new Vector3(0, 0.3f, 0));
                WsLook(g, me.Eye, spot);
                _wsQueue.EnqueueFront("use");
                _wsWait = 3;
                return;
            }
            case "click": // the left mouse button at a window pixel "X,Y", through ImGui's own event queue (a panel's tile or button)
            {
                if (arg.Split(',') is not [var cx, var cy] || !float.TryParse(cx, System.Globalization.CultureInfo.InvariantCulture, out var px) || !float.TryParse(cy, System.Globalization.CultureInfo.InvariantCulture, out var py))
                {
                    WsFail($"click X,Y: \"{arg}\"");
                    return;
                }
                Ui.ToolMouse = true; // (from now the tool owns the mouse: a real cursor outside the window would undo its moves)
                var io = Brutal.ImGuiApi.ImGui.GetIO();
                io.AddMousePosEvent(px, py);
                io.AddMouseButtonEvent(0, true);
                _wsQueue.EnqueueFront("clickup");
                _wsWait = 3;
                return;
            }
            case "drag": // the left button held from "X1,Y1" to "X2,Y2" over 12 frames, through ImGui's event queue (a slider dragged by the mouse)
            {
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                if (arg.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [var from, var to] || from.Split(',') is not [var ax, var ay] || to.Split(',') is not [var dbx, var dby]
                    || !float.TryParse(ax, ci, out var x1) || !float.TryParse(ay, ci, out var y1) || !float.TryParse(dbx, ci, out var x2) || !float.TryParse(dby, ci, out var y2))
                {
                    WsFail($"drag X1,Y1 X2,Y2: \"{arg}\"");
                    return;
                }
                Ui.ToolMouse = true;
                var dio = Brutal.ImGuiApi.ImGui.GetIO();
                dio.AddMousePosEvent(x1, y1);
                dio.AddMouseButtonEvent(0, true);
                _wsQueue.EnqueueFront("clickup");
                for (var k = 12; k >= 1; k--)
                    _wsQueue.EnqueueFront(string.Create(ci, $"mousemove {x1 + (x2 - x1) * k / 12f:0.#},{y1 + (y2 - y1) * k / 12f:0.#}"));
                _wsWait = 2;
                return;
            }
            case "mousemove":
            {
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                if (arg.Split(',') is [var mx, var my] && float.TryParse(mx, ci, out var mpx) && float.TryParse(my, ci, out var mpy))
                    Brutal.ImGuiApi.ImGui.GetIO().AddMousePosEvent(mpx, mpy);
                _wsWait = 1;
                return;
            }
            case "clickup":
                Brutal.ImGuiApi.ImGui.GetIO().AddMouseButtonEvent(0, false);
                _wsWait = 3;
                return;
            case "esc": // the Escape key, through the window's key handler
                OnKey(_window!, GlfwKey.Escape, 0, GlfwKeyAction.Press, default);
                _wsWait = 3;
                return;
            case "disown": // host: the spawned blueprint belongs to nobody, so a joined client may work its consoles and terminals
                if (g.IsServer && WsSpawned(g) is { } mine)
                {
                    mine.Owner = 255;
                    g.Constructs.StructureDirty.Add(mine.Id);
                    WsSay("disown: the blueprint is nobody's");
                }
                return;
            case "bring": // host: every other player to stand in front of a part's screen (a client's player can't be flown by its own tool); "bring PART deck" keeps the part's own height, for a part on a deck above the ground (a ship's couch)
            {
                var onDeck = arg.EndsWith(" deck", StringComparison.OrdinalIgnoreCase);
                if (onDeck)
                    arg = arg[..^5];
                var (bc, bpart) = WsFind(g, arg);
                if (bc == null)
                {
                    WsFail($"no part \"{arg}\"");
                    return;
                }
                var spot = WsPartSpot(bc, bpart, out var normal);
                var low = bc.DefOf(bpart).Panels is [var first, ..] && first.At.Y < 0.8f && MathF.Abs(normal.Y) < 0.5f; // (a Router's low screen: stand in a finger's reach)
                var stand = spot + (normal != Vector3.Zero ? normal : Vector3.UnitZ) * (low ? 1.0f : 1.8f);
                var feet = onDeck ? stand + Vector3.UnitY * 0.35f
                    : World.Map.Planetoid != null // (on a planetoid: the ground under the spot along its up, a cave's floor under a roof; run 7: the flat height put a client 4 km up)
                    ? ConstructWorld.Ground(World.Query, stand) + GravityFrames.UpAt(stand) * 0.35f
                    : new Vector3(stand.X, World.Map.GroundHeight(stand.X, stand.Z) + 0.35f, stand.Z);
                var n = 0;
                foreach (var other in g.Players.Values)
                    if (other != me)
                    {
                        other.Teleport(feet);
                        n++;
                    }
                WsSay($"bring: {n} player(s) to {feet:0.0}");
                _wsWait = 5;
                return;
            }
            case "saveload": // host: the spawned body written as a world save writes it and read back into a fresh world; the parts' names before and after
            {
                if (WsSpawned(g) is not { } sb)
                {
                    WsFail("saveload: no spawned blueprint");
                    return;
                }
                var snap = new WorldSnapshot();
                g.Constructs.CaptureInto(snap);
                var names = new WorldNames();
                var body = new SaveWriter();
                ConstructWorld.WriteBody(body, snap, snap.Bodies.First(b => b.Id == sb.Id), names);
                var nameBytes = new SaveWriter();
                names.Write(nameBytes);
                var read = new WorldNamesRead();
                read.Read(new SaveReader(nameBytes.Span.ToArray()));
                var loaded = new ConstructWorld().ReadBody(new SaveReader(body.Span.ToArray()), read, _ => 0);
                var same = loaded != null && loaded.PartCount == sb.PartCount;
                for (var i = 0; i < sb.PartCount; i++)
                {
                    var after = loaded != null && i < loaded.PartCount ? loaded.DefOf(i).Name : "(missing)";
                    same &= after == sb.DefOf(i).Name;
                    WsSay($"saveload: part {i} {sb.DefOf(i).Name} -> {after}");
                }
                WsSay($"saveload: {(same ? "the same parts" : "DIFFERENT")} ({body.Span.Length} bytes)");
                return;
            }
            case "logi": // smart logistics (Program.WindowShotLogi.cs): riders, a Router's net and why; host: order, cut, fill, spawn
                WsLogi(g, arg);
                return;
            case "craft": // a Crafting Terminal's orders, tray and reserved parts as this peer has them; on the host, also a save and load of its body
            {
                var (cc, cpart) = WsFind(g, arg);
                if (cc == null || !cc.DefOf(cpart).IsCraftTerminal || g.Constructs.StoreOf(cc, cpart) is not { } tray)
                {
                    WsFail($"no Crafting Terminal \"{arg}\"");
                    return;
                }
                var q = cc.Parts[cpart].Craft;
                var kinds = string.Join(", ", Enumerable.Range(0, tray.KindN).Select(k => $"{tray.KindCount![k]} {ConstructParts.Get(tray.KindDef![k])?.Name}").OrderBy(x => x));
                var reserved = 0;
                for (var i = 0; i < g.Constructs.Reserve.Count; i++)
                    reserved += g.Constructs.Reserve.Items[i].Count;
                WsSay($"craft: {q?.Count ?? 0} order(s); tray [{kinds}]; reserved {reserved}");
                for (var k = 0; q != null && k < q.Count; k++)
                    WsSay($"craft:   #{q.Items[k].Id} {q.Items[k].Got}/{q.Items[k].What.Count} {ConstructCrafting.NameOf(q.Items[k].What)}: {ConstructCrafting.StateText(cc, q.Items[k])}");
                if (g.IsServer)
                {
                    var snap = new WorldSnapshot();
                    g.Constructs.CaptureInto(snap);
                    var names = new WorldNames();
                    var body = new SaveWriter();
                    ConstructWorld.WriteBody(body, snap, snap.Bodies.First(b => b.Id == cc.Id), names);
                    var nameBytes = new SaveWriter();
                    names.Write(nameBytes);
                    var read = new WorldNamesRead();
                    read.Read(new SaveReader(nameBytes.Span.ToArray()));
                    var w2 = new ConstructWorld();
                    var loaded = w2.ReadBody(new SaveReader(body.Span.ToArray()), read, _ => 0);
                    // (the body alone: the tray is a store, saved in the world's stores section, so it isn't in this round trip; saveworld covers it)
                    WsSay($"craft: saved and loaded: {(loaded == null ? "NO BODY" : $"{loaded.Parts[cpart].Craft?.Count ?? 0} order(s) (the tray is saved with the world's stores, not the body)")}");
                }
                return;
            }
            case "design": // the Panel Designer's panel: "design" reports it; "design preset 2", "design length 600" set the sliders as a drag would (clamped the same)
            {
                if (arg is "await" or "held" || arg.StartsWith("bring ", StringComparison.Ordinal))
                {
                    // Two windows keep no common clock: wait for the other side instead of counting frames. "await": press use until the designer's
                    // panel is open; "held": until a store holds a formed panel; "bring N": until N other players are here, then bring them to the desk.
                    var others = g.Players.Values.Count(pl => pl != me && pl.Bot == null && pl.Alive); // (alive: a joined player is listed before it spawns, and a body brought then is left behind when it spawns at its own spawn point)
                    var held = false;
                    foreach (var hs in g.Constructs.Stores)
                        for (var k = 0; hs is { Live: true } && k < hs.KindN; k++)
                            held |= ConstructParts.Get(hs.KindDef![k]) is { } hd && (HullLoft.IsPanelName(hd.Name) || HullLoft.IsCutName(hd.Name)) && hs.KindCount![k] > 0;
                    var ready = arg == "await" ? Ui.DesignerOpen : arg == "held" ? held : int.TryParse(arg[6..], out var need) && others >= need;
                    if (!ready)
                    {
                        if (++_wsDesignTries > 400)
                        {
                            WsFail($"design {arg}: never happened");
                            return;
                        }
                        _wsQueue.EnqueueFront("design " + arg);
                        if (arg == "await")
                        {
                            _wsQueue.EnqueueFront("use");
                            if (WsFind(g, "Panel Designer").Item1 != null)
                                _wsQueue.EnqueueFront("aim Panel Designer"); // (a client is brought to the desk by the host: it looks at the screen itself)
                        }
                        _wsWait = 30;
                        return;
                    }
                    WsSay($"design {arg}: after {_wsDesignTries} waits");
                    _wsDesignTries = 0;
                    if (arg.StartsWith("bring ", StringComparison.Ordinal) && WsFind(g, "Panel Designer").Item1 != null)
                        _wsQueue.EnqueueFront("bring Panel Designer"); // (no desk: they only had to be here)
                    _wsWait = 20;
                    return;
                }
                if (arg.StartsWith("drag ", StringComparison.Ordinal) && int.TryParse(arg[5..], out var dragFrames))
                {
                    // A slider dragged: a new length every frame for N frames (each a new key), then what it cost and what it left behind.
                    if (_wsDragLeft == 0)
                    {
                        _wsDragLeft = _wsDragAll = Math.Max(1, dragFrames);
                        _wsDragBytes = GC.GetTotalAllocatedBytes();
                        _wsDragAt = System.Diagnostics.Stopwatch.GetTimestamp();
                        (Ui.DesignerSpentMs, Ui.DesignerWorstMs) = (0, 0);
                        _wsDragKeys = Ui.DesignerPreview.Made;
                    }
                    Ui.DesignerSet("length", 20 + (_wsDragAll - _wsDragLeft) * 5 % 230);
                    if (--_wsDragLeft > 0)
                    {
                        _wsQueue.EnqueueFront(action);
                        _wsWait = 1;
                        return;
                    }
                    var secs = System.Diagnostics.Stopwatch.GetElapsedTime(_wsDragAt).TotalSeconds;
                    WsSay($"design drag: {_wsDragAll} values in {secs:0.0} s ({secs * 1000 / _wsDragAll:0.0} ms a frame, all of the game); the preview's own work {Ui.DesignerSpentMs / _wsDragAll:0.000} ms a frame, worst {Ui.DesignerWorstMs:0.00} ms; {(GC.GetTotalAllocatedBytes() - _wsDragBytes) / _wsDragAll} bytes a frame (the whole process); {Ui.DesignerPreview.Made - _wsDragKeys} keys previewed; {RuntimeParts.Line()}");
                    return;
                }
                var dw = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (arg == "open") // the panel opened on the first Panel Designer as the use key on its desk opens it (the aim skipped)
                {
                    if (WsFind(g, "Panel Designer") is ({ } oc, var op))
                        OpenPanelDesigner(oc, op);
                    WsSay($"design open: {(Ui.DesignerOpen ? "open" : "NOT OPEN")}");
                    _wsWait = 5;
                    return;
                }
                if (arg is "save" or "order")
                {
                    Ui.DesignerPress(arg); // (the button, pressed at the panel's next frame)
                    _wsWait = 3;
                    return;
                }
                if (arg == "parts") // every formed panel placed on a body, by name and geometry hash: two peers compare them
                {
                    foreach (var b in g.Constructs.Bodies)
                        for (var i = 0; i < b.PartCount; i++)
                            if (HullLoft.IsPanelName(b.DefOf(i).Name) || HullLoft.IsCutName(b.DefOf(i).Name))
                                WsSay($"design: placed on body {b.Id} part {i}: {b.DefOf(i).Name} hash {HullLoft.PanelHash(b.DefOf(i)):x8} at {b.Parts[i].Pos.X:0.0000},{b.Parts[i].Pos.Y:0.0000},{b.Parts[i].Pos.Z:0.0000} rot {b.Parts[i].Rot}; sockets o: {string.Join(" ", b.DefOf(i).Sockets.Where(s => s.Name.StartsWith('o')).Select(s => $"{s.Name} {s.At.X:0.0000},{s.At.Y:0.0000},{s.At.Z:0.0000}"))}");
                    return;
                }
                if (arg == "players") // every player as this peer has them: who is local, alive, where (a joined client's reach to the desk)
                {
                    foreach (var pl in g.Players.Values)
                        WsSay($"design players: #{pl.Id}{(pl == me ? " (local)" : "")} alive {pl.Alive} at {pl.Position:0.0}; designer {(Ui.DesignerOpen ? "open" : "closed")}");
                    return;
                }
                if (dw.Length >= 1 && dw[0] is "plan" or "plandrag" or "planclick")
                {
                    // The flat plan (the designer's flat plan phase), by the real mouse through ImGui: "plandrag U1,V1 U2,V2" drags from one point of
                    // the sheet (cm) to another, "planclick U,V" presses there; "plan" reports the cuts, the selected one, the red ones and why.
                    if (dw[0] != "plan")
                    {
                        var pts = new List<Brutal.Numerics.float2>();
                        foreach (var word in dw.Skip(1))
                            if (word.Split(',') is [var su, var sv] && double.TryParse(su, System.Globalization.CultureInfo.InvariantCulture, out var pu)
                                && double.TryParse(sv, System.Globalization.CultureInfo.InvariantCulture, out var pvv) && Ui.DesignerPlanPoint(pu, pvv) is { } pp)
                                pts.Add(pp);
                        if (pts.Count != (dw[0] == "plandrag" ? 2 : 1))
                        {
                            WsFail($"design {arg}: no plan drawn, or not U,V cm points");
                            return;
                        }
                        var ci = System.Globalization.CultureInfo.InvariantCulture;
                        _wsQueue.EnqueueFront("design plan");
                        _wsQueue.EnqueueFront(dw[0] == "plandrag" ? string.Create(ci, $"drag {pts[0].X:0.#},{pts[0].Y:0.#} {pts[1].X:0.#},{pts[1].Y:0.#}") : string.Create(ci, $"click {pts[0].X:0.#},{pts[0].Y:0.#}"));
                        return;
                    }
                    WsSay($"design plan: {Ui.DesignerPlanText}; key {Ui.DesignerKey}; preview {Ui.DesignerPreview.ShownCut ?? "(uncut)"}{(Ui.DesignerPreview.Shown is { } psh ? $" hash {HullLoft.PanelHash(psh):x8}" : "")}");
                    return;
                }
                if (dw.Length >= 2 && dw[0] == "profile" && dw[1].Split(',') is { Length: 2 } pv && int.TryParse(pv[0], out var ph) && int.TryParse(pv[1], out var pcm))
                {
                    Ui.DesignerProfile(ph, pcm); // "profile H,CM": a loft's handle H (0-7 the back edge, 8-15 the nose) to CM, as a drag would
                    _wsWait = 3;
                }
                else if (dw.Length == 2 && dw[0] == "cut" || arg.StartsWith("cut drop ", StringComparison.Ordinal) || arg.StartsWith("cut glaze ", StringComparison.Ordinal))
                {
                    WsSay($"design cut: {Ui.DesignerCut(arg[4..].Trim())}; panes [{Ui.DesignerPaneText}]"); // "cut r70,60,40,50,5", "cut m0,30,30", "cut clear", "cut drop N" (laser cutter phase 4), "cut glaze N" (phase 6: toggles opening N's Glazed box)
                    _wsWait = 3;
                }
                else if (dw.Length >= 2 && dw[0] == "name")
                    Ui.DesignerName(arg[(arg.IndexOf(' ') + 1)..].Trim());
                else
                    if (dw.Length == 2 && int.TryParse(dw[1], out var dv))
                {
                    Ui.DesignerSet(dw[0], dv);
                    _wsWait = 3;
                }
                var ds = Ui.DesignerShape;
                WsSay($"design: {(Ui.DesignerOpen ? "open" : "closed")}; {(HullLoft.PanelRefusal(ds) ?? Ui.DesignerKey)}; cuts {Ui.DesignerCuts}{(Ui.DesignerCuts > 0 && HullLoft.CutRefusal(Ui.DesignerKey) is { } cw ? $" (refused: {cw})" : "")}; preview {(Ui.DesignerPreview.Shown == null ? "none" : $"{Ui.DesignerPreview.ShownCut ?? HullLoft.PanelKey(Ui.DesignerPreview.ShownShape)} hash {HullLoft.PanelHash(Ui.DesignerPreview.Shown):x8}")}{(Ui.DesignerPreview.Building ? " (building)" : "")}, {Ui.DesignerPreview.Made} keys previewed; links {Ui.DesignerLinks}; library {Ui.DesignerDesigns}; world designs [{string.Join("; ", g.Constructs.Designs.Select(x => $"{x.Name} = {x.Key}"))}]");
                WsSay($"design: {RuntimeParts.Line()}");
                foreach (var st in g.Constructs.Stores)
                    for (var k = 0; st is { Live: true } && k < st.KindN; k++)
                        if (ConstructParts.Get(st.KindDef![k]) is { } fd && (HullLoft.IsPanelName(fd.Name) || HullLoft.IsCutName(fd.Name)))
                            WsSay($"design:   held {st.KindCount![k]} x {fd.Name} hash {HullLoft.PanelHash(fd):x8}");
                if (g.IsServer && g.Constructs.Designs.Count > 0)
                {
                    var sw = new SaveWriter();
                    PanelDesigns.WriteSave(sw, g.Constructs.Designs);
                    var w3 = new ConstructWorld();
                    PanelDesigns.ReadSave(new SaveReader(sw.Span.ToArray()), w3);
                    WsSay($"design: saved and loaded: {w3.Designs.Count} design(s)");
                }
                return;
            }
            case "lifter": // lifters (ConstructLifters.cs): "lifter" prints every lifter as this peer has it; "lifter place" (host) stands a Loader Arm in the station's bay's back corner
            {
                if (arg.Trim() == "await") // "lifter await": waits (110 s at most) until the station has fitted every part; prints the seconds since its start
                {
                    var (ac, apart) = WsFind(g, "Building Station");
                    var aj = ac?.Parts[apart].Station;
                    var secs = aj == null ? 0 : (System.Diagnostics.Stopwatch.GetTimestamp() - aj.Started) / (double)System.Diagnostics.Stopwatch.Frequency;
                    if (aj is { Steps: > 0 } && aj.Fitted >= aj.Steps || aj == null || secs > 110)
                    {
                        WsSay($"lifter: await: {(aj == null ? "no job" : $"{aj.Fitted}/{aj.Steps} parts fitted {secs:0.0} s after the start")}");
                        return;
                    }
                    _wsQueue.EnqueueFront("lifter await");
                    _wsWait = 1;
                    return;
                }
                if (arg.Trim().StartsWith("carrying ", StringComparison.Ordinal) && WsLiftWait(60)) // "lifter carrying NAME": waits (60 s at most) until a lifter carries a piece whose name holds NAME, in the first third of its move (run 7: then "lifter stand me put")
                {
                    var want = arg.Trim()[9..];
                    var seen = false;
                    foreach (var hb in g.Constructs.LiftBodies)
                        for (var hi = 0; hi < hb.N; hi++)
                            seen |= hb.Lifts[hi] is { State: LiftState.Carry, Def: > 0 } hl && hl.Age - hl.Fetch < (hl.Dur - hl.Fetch) / 3 && ConstructParts.Get(hl.Def)?.Name.Contains(want, StringComparison.OrdinalIgnoreCase) == true;
                    if (!seen)
                    {
                        _wsQueue.EnqueueFront(arg.Trim().Length > 0 ? "lifter " + arg.Trim() : "lifter");
                        WsWaitTicks(1);
                        return;
                    }
                    _wsLiftSince = 0;
                    WsSay($"lifter: carrying {want}: seen");
                    return;
                }
                if (arg.Trim() == "holding" && WsLiftWait(20)) // "lifter holding": waits (20 s at most) until a hand carries a piece to a fit
                {
                    var held = false;
                    foreach (var hb in g.Constructs.LiftBodies)
                        for (var hi = 0; hi < hb.N; hi++)
                            held |= hb.Lifts[hi] is { State: LiftState.Carry, Def: > 0, Why: LiftWhy.None } hl && hl.Age > hl.Fetch + 6 && hl.Age < hl.Dur - 12;
                    if (!held)
                    {
                        _wsQueue.EnqueueFront("lifter holding");
                        WsWaitTicks(1);
                        return;
                    }
                    _wsLiftSince = 0;
                }
                if (arg.Trim().StartsWith("place", StringComparison.Ordinal) && g.IsServer) // "lifter place [TIER] [SLOT]": TIER Scrap, Workshop, Industrial, Military or Plasma; SLOT 0 to 3 round the bay
                {
                    var pw = arg.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var (lc, lpart) = WsFind(g, "Building Station");
                    var builtIn = false; // (the Production Showcase has its own arms at slots 0 and 1: a placed one defaults to slot 2, beside them, not into them)
                    for (var bi = 0; lc != null && bi < lc.PartCount && !builtIn; bi++)
                        builtIn = lc.DefOf(bi).Lifter != null;
                    WsSay("lifter: place: " + (lc == null ? "no Building Station" : LifterProbe.Place(g.Constructs, lc, lpart, pw.Length > 1 ? pw[1] : "", pw.Length > 2 && int.TryParse(pw[2], out var ps) ? ps : builtIn ? 2 : 0)));
                }
                var lw = arg.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (lw.Length > 0 && lw[0] == "joined" && g.IsServer) // "lifter joined" (host): waits (3 minutes at most) until a joined player has been in for 15 s
                {
                    var inNow = g.Players.Values.Any(pl => pl.Bot == null && pl != me && pl.Alive);
                    _wsJoinSeen = inNow ? (_wsJoinSeen == 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : _wsJoinSeen) : 0;
                    if ((_wsJoinSeen == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(_wsJoinSeen).TotalSeconds < 15) && WsLiftWait(180))
                    {
                        _wsQueue.EnqueueFront("lifter joined");
                        WsWaitTicks(30);
                        return;
                    }
                    _wsLiftSince = 0;
                }
                else if (lw.Length > 0 && lw[0] == "screen") // "lifter screen": every lifter's screen as this peer fills it (they stand on their own foundations, outside the blueprint "panel" searches)
                {
                    foreach (var sb in g.Constructs.LiftBodies)
                        if (g.Constructs.Get(sb.Body) is { } sbc)
                            for (var si = 0; si < sb.N; si++)
                                if (sb.Lifts[si].Part < sbc.PartCount)
                                    WsDumpPanels(g, sbc, sb.Lifts[si].Part);
                    return;
                }
                else if (lw.Length > 0 && lw[0] == "walk") // "lifter walk": this peer's player out of the window tool's flight, on its feet (a client before the host's "lifter stand others")
                {
                    me.NoclipWanted = false;
                    g.NoclipShot = false;
                }
                else if (lw.Length > 0 && lw[0] is "stand" or "pen" && g.IsServer)
                {
                    // "lifter stand [me|others]" (host): the players where a carry that has just begun will pass its piece; "lifter pen
                    // [me|others]": the same with four Crate Stacks round them, so a push can't get them out (pinned: the arm must wait).
                    var pinfo = "";
                    var anyJoined = g.Players.Values.Any(pl => pl.Bot == null && pl != me && pl.Alive);
                    _wsJoinSeen = anyJoined ? (_wsJoinSeen == 0 ? System.Diagnostics.Stopwatch.GetTimestamp() : _wsJoinSeen) : 0;
                    var waitJoin = lw.Length > 1 && lw[1] == "others" && (_wsJoinSeen == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(_wsJoinSeen).TotalSeconds < 15); // (joined 15 s ago: its window has spawned it)
                    var pspotOr = waitJoin ? null : LifterProbe.PathSpot(g.Constructs, lw.Length > 2 && lw[2] == "put", out pinfo); // ("lifter stand me put": where a crane's piece comes down)
                    if (pspotOr is not { } pspot)
                    {
                        if (WsLiftWait(180))
                        {
                            _wsQueue.EnqueueFront($"lifter {arg.Trim()}");
                            WsWaitTicks(waitJoin ? 30 : 1); // (a join takes seconds: look again every half second)
                            return;
                        }
                        WsFail($"lifter: no carry began (or no player joined) in time: {(waitJoin ? "nobody joined" : pinfo)}");
                        return;
                    }
                    _wsLiftSince = 0;
                    var who = lw.Length > 1 ? lw[1] : "me";
                    if (who != "others")
                    {
                        me.NoclipWanted = false;
                        g.NoclipShot = false;
                    }
                    var moved = 0;
                    foreach (var pl in g.Players.Values)
                        if (pl.Bot == null && (who == "others" ? pl != me : pl == me))
                        {
                            pl.NoclipWanted = false; // (the window tool flies every player: on their feet first)
                            pl.Teleport(pspot + new Vector3(0, 0.05f, 0));
                            moved++;
                        }
                    var pens = lw[0] == "pen" ? LifterProbe.Pen(g.Constructs, pspot) : 0;
                    WsSay($"lifter: {lw[0]}: {moved} player(s) to {pspot:0.00}{(pens > 0 ? $", {pens} Crate Stacks round them" : "")}; {pinfo}");
                }
                else if (lw.Length > 0 && lw[0] is "sit" or "cabstate")
                {
                    // Phase 8 (either peer): "lifter sit" sits this peer's player in the first Lifter Cab (the host straight through the
                    // server's Use with its eye at the seat; a client sends the use key's action: the host's "bring Lifter Cab" first);
                    // "lifter cabstate" prints the cab's lifter as this peer has it: steered, the hand, the piece, the look line.
                    Construct? cc = null;
                    var cpart = -1;
                    foreach (var cb in g.Constructs.Bodies)
                        for (var ci = 0; ci < cb.PartCount && cc == null; ci++)
                            if (cb.DefOf(ci).LifterCab)
                                (cc, cpart) = (cb, ci);
                    if (cc == null)
                        WsSay("lifter: sit: no Lifter Cab");
                    else if (lw.Length > 1 && lw[1] == "cut" && g.IsServer)
                    {
                        // "lifter cabstate cut" (host): the cab taken off its construct while it is sat in (the review's case: Steered must go)
                        g.Constructs.RemovePart(cc, cpart);
                        cc.Rebuild();
                        g.Constructs.StructureDirty.Add(cc.Id);
                        WsSay($"lifter: cabstate: cut the cab off body {cc.Id}");
                    }
                    else if (lw.Length > 2 && lw[1] is "bait" or "baitfull" && g.IsServer && ConstructLifters.CabLifter(g.Constructs, cc, cpart) is { } bl
                             && g.Constructs.Get(bl.Body) is { } bb && ConstructLifters.DefOf(bb, bl.Part) is { } bld && ConstructParts.Find(string.Join(' ', lw.Skip(2))) is { } bd)
                    {
                        // "lifter cabstate bait NAME" (host): that part loose on the ground under the cab's hook
                        ConstructLifters.Frame(bb, bl.Part, bld, out var blp, out var blr, out _);
                        var hw = blp + Vector3.Transform(bl.To, blr);
                        var bait = ConstructEdits.DropLoose(g.Constructs, bd, hw with { Y = World.Map.GroundHeight(hw.X, hw.Z) + 0.3f }, Quaternion.Identity);
                        if (lw[1] == "baitfull" && bait != null && g.Constructs.StoreOf(bait, 0) is { } bst)
                            (bst.Amount, bst.Material) = (10, (byte)RecyclingTable.Current.IdOf("iron ore")); // ("baitfull": a store with 10 iron ore in it)
                        WsSay($"lifter: cabstate: bait {bd.Name} at {hw:0.0}: {(bait == null ? "no room" : $"body {bait.Id}")}");
                    }
                    else if (lw[0] == "sit")
                    {
                        me.NoclipWanted = false;
                        g.NoclipShot = false;
                        if (g.IsServer)
                            WsSay($"lifter: sit: {g.SandboxHands.Use(g.Constructs, me.Id, ConstructEdits.SeatFeet(cc, cpart) + Vector3.UnitY, cc.Id, cpart) ?? "seated"}");
                        else
                        {
                            g.SandboxSend(CActKind.Use, body: cc.Id, part: (ushort)cpart);
                            WsSay($"lifter: sit: asked to sit in body {cc.Id} part {cpart}");
                        }
                    }
                    else
                    {
                        var cl = ConstructLifters.CabLifter(g.Constructs, cc, cpart);
                        ref var ch = ref g.SandboxHands.Hand(me.Id);
                        WsSay($"lifter: cabstate: seated {ch.Seated} (body {ch.SeatBody} part {ch.SeatPart}, seat keys {cc.Parts[cpart].Keys:x4}, yaw {cc.Parts[cpart].AimYaw:0.00}, held buttons {g.HeldButtons}); " + (cl == null ? "no lifter for the cab"
                            : $"lifter part {cl.Part}: steered {cl.Steered}, {cl.State} {cl.Why}, hand {cl.To:0.00}, piece {(cl.Def != 0 ? ConstructParts.Get(cl.Def)?.Name : "none")}, moves {cl.Moves}; look: {g.SandboxLookText}"));
                    }
                }
                else if (lw.Length > 0 && lw[0] is "panel" or "order" or "orders")
                {
                    // Phase 7 (either peer): "lifter panel [arm|crane]" opens that lifter's panel (the newest of the kind this peer knows) through
                    // the use key's own call; "lifter order FROM TO N KIND" picks point FROM's KIND, point TO and N in it and presses Order the
                    // next frame; "lifter orders" prints its points, what each holds and its orders as this peer has them.
                    if (lw[0] == "panel")
                    {
                        var crane = lw.Length > 1 && lw[1] == "crane";
                        Construct? pc = null;
                        var pp = -1;
                        foreach (var plb in g.Constructs.LiftBodies)
                            if (g.Constructs.Get(plb.Body) is { } pbc)
                                for (var pi = 0; pi < plb.N; pi++)
                                    if (plb.Lifts[pi].Part < pbc.PartCount && ConstructLifters.DefOf(pbc, plb.Lifts[pi].Part) is { } pld && pld.Bridge == crane
                                        && (crane || ConstructConfig.Get(pbc.Parts[plb.Lifts[pi].Part], pbc.DefOf(plb.Lifts[pi].Part), CfgKey.LiftMode, 0) != 3 || pc == null))
                                        (pc, pp) = (pbc, plb.Lifts[pi].Part);
                        if (pc == null)
                            WsSay($"lifter: panel: no {(crane ? "crane" : "arm")} known here");
                        else
                        {
                            OpenLifterPanel(pc, pp);
                            WsSay($"lifter: panel: {(Ui.LifterOpen ? "open" : "NOT OPEN")} on body {pc.Id} part {pp} ({pc.DefOf(pp).Name})");
                        }
                    }
                    else if (lw[0] == "order" && lw.Length >= 5 && int.TryParse(lw[1], out var of) && int.TryParse(lw[2], out var ot) && int.TryParse(lw[3], out var on))
                    {
                        Ui.LifterAuto = (of, string.Join(' ', lw.Skip(4)), ot, on);
                        WsSay($"lifter: order: {on} {string.Join(' ', lw.Skip(4))} from point {of} to point {ot}, on the next frame (panel {(Ui.LifterOpen ? "open" : "NOT OPEN")})");
                    }
                    else
                    {
                        var (ob, opart) = Ui.LifterTarget;
                        WsSay($"lifter: orders: panel {(Ui.LifterOpen ? "open" : "closed")}, last order: {Ui.LifterSaid}; {Ui.LifterPointCount} points");
                        for (var k = 0; k < Ui.LifterPointCount; k++)
                            WsSay("lifter:   " + Ui.LifterPointText(k));
                        if (ConstructLifters.Find(g.Constructs, ob, opart) is { } ol)
                            for (var oi = 0; oi < ol.OrderN; oi++)
                                WsSay($"lifter:   order {ol.Orders![oi].Id}: {ConstructLifters.OrderText(g.Constructs, ol.Orders[oi])}");
                    }
                }
                else if (lw.Length > 0 && lw[0] is "line" or "hold" or "set" or "mains" or "points" or "base" or "flip" or "reset" or "press" or "drop" or "pickpad" or "net" or "edges" or "bigparts" or "bigrack" or "steps" or "mapcost" or "weld" or "ride" or "crowd" or "crane" or "cranecut" or "cranes" or "cranepoints" or "pad2" or "stationcrane" or "cab" && g.IsServer)
                {
                    // Lifters phase 4 (LifterLineProbe.cs): "lifter line [TIER]" an arm, an Assembler, a stocked rack and a pad round this player;
                    // "lifter hold NAME" that piece at the line's Assembler's out; "lifter set liftMode|carryHeight V"; "lifter mains on|off"; "lifter points".
                    var rest4 = lw.Length > 1 ? string.Join(' ', lw.Skip(1)) : "";
                    WsSay("lifter: " + lw[0] switch
                    {
                        "line" => LifterProbe.Lines(g.Constructs, me.Position, rest4),
                        "hold" => LifterProbe.Hold(g.Constructs, LifterProbe.LineAsm, rest4),
                        "set" => LifterProbe.Set(g.Constructs, lw.Length > 1 ? lw[1] : "", lw.Length > 2 && float.TryParse(lw[2], System.Globalization.CultureInfo.InvariantCulture, out var sv) ? sv : 0),
                        "mains" => LifterProbe.Mains(g.Constructs, lw.Length > 1 && lw[1] == "off"),
                        "base" => LifterProbe.Base(g.Constructs, me.Position, rest4), // ("lifter base [TIER]": an arm welded into a powered base here; a "lifter line" after it is built round that arm)
                        "flip" => LifterProbe.Flip(g.Constructs, rest4),
                        "reset" => LifterProbe.Reset(), // ("lifter reset": the step's cost counters from now, past the first ticks' JIT)
                        "press" => LifterProbe.Press(g.Constructs, me.Position, rest4), // (phase 5: an arm, a Press with a Button Die and its kit, a rack of blanks and a pad)
                        "drop" => LifterProbe.Drop(g.Constructs, rest4), // (phase 5: a loose piece over the line's pad: "blank" or a part name)
                        "pickpad" => WsFind(g, "Building Station") is ({ } ppc, var ppt) ? LifterProbe.PickPad(g.Constructs, ppc, ppt, rest4 != "empty") : "pickpad: no Building Station", // (phase 5: a pick pad behind the newest arm, stocked with the job's parts)
                        "net" => LifterProbe.Net(g.Constructs, me.Position, rest4), // (phase 5b: the press line on one body, fed by a Router, with a terminal: LifterNetProbe.cs)
                        "edges" => LifterProbe.Edges(g.Constructs),
                        "bigparts" => WsFind(g, "Building Station") is ({ } bpc, var bpt) ? LifterProbe.BigParts(g.Constructs, bpc, bpt) : "bigparts: no Building Station",
                        "bigrack" => WsFind(g, "Building Station") is ({ } brc, var brt) ? LifterProbe.BigRack(g.Constructs, brc, brt, rest4) : "bigrack: no Building Station",
                        "steps" => WsFind(g, "Building Station") is ({ } stc, var stt) ? LifterProbe.Steps(g.Constructs, stc, stt) : "steps: no Building Station",
                        "mapcost" => WsFind(g, "Building Station") is ({ } mcc, _) ? LifterProbe.MapCost(g.Constructs, mcc) : "mapcost: no Building Station",
                        "weld" => WsFind(g, "Building Station") is ({ } wdc, _) ? LifterProbe.Weld(g.Constructs, wdc) : "weld: no Building Station",
                        "ride" => LifterProbe.Ride(g.Constructs, rest4), // (phase 5b review: an unordered long blank onto the rig's stock conveyor)
                        "crowd" => LifterProbe.Crowd(g.Constructs, me.Position, int.TryParse(rest4, out var cn) ? cn : 300),
                        "crane" => LifterProbe.Crane(g.Constructs, me.Position, rest4), // (phase 6: the press line under a Bridge Crane: LifterCraneProbe.cs)
                        "cranecut" => LifterProbe.CraneCut(g.Constructs, rest4),
                        "cranepoints" => g.Constructs.Get(LifterProbe.CraneBody) is { } cpc ? ConstructLifters.CranePoints(g.Constructs, cpc, 0) : "no crane",
                        "pad2" => LifterProbe.Pad2(g.Constructs),
                        "cab" => LifterProbe.Cab(g.Constructs, rest4),
                        "stationcrane" => WsFind(g, "Building Station") is ({ } scc, var sct) ? LifterProbe.StationCrane(g.Constructs, scc, sct) : "stationcrane: no Building Station",
                        "cranes" => LifterProbe.Cranes(g.Constructs, me.Position, int.TryParse(rest4, out var kn) ? kn : 4),
                        _ => LifterProbe.Points(g.Constructs),
                    });
                }
                else if (lw.Length > 0 && lw[0] == "free" && g.IsServer) // "lifter free" (host): every player 4 m north, out of a pen
                    foreach (var pl in g.Players.Values)
                        if (pl.Bot == null)
                            pl.Teleport(pl.Position + new Vector3(0, 0.05f, -4f));
                WsSay("lifter: " + LifterProbe.Text(g.Constructs));
                foreach (var pl in g.Players.Values)
                    if (pl.Bot == null)
                        WsSay($"lifter: player {pl.Id}{(pl == me ? " (this peer)" : "")} feet {pl.Position:0.00}, riding body {pl.Sim.RideBody} up {pl.Sim.RideUp:0.0}");
                return;
            }
            case "bpui": // the Blueprint Desk's chain through its own calls (Program.WindowShotSubBp.cs)
                WsBpUi(g, arg);
                return;
            case "linked": // linked logistics (Program.WindowShotLinked.cs)
                WsLinked(g, arg);
                return;
            case "subbp": // sub-blueprints: every station's job tree ("subbp", "subbp stock", "subbp bodies": Program.WindowShotSubBp.cs)
                WsSubBp(g, arg);
                return;
            case "station": // a Building Station: "station" prints the first one's job; then "station pick NAME", start [N], cancel, release, stock (host: the parts it lacks into its hold), hold NAME (host: that part into this player's hands), save (host: its body saved and loaded)
            {
                var words = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (g.IsServer && arg.StartsWith("loadworld ", StringComparison.Ordinal))
                    WsSay("station: " + g.StationLoadProbe(arg[10..])); // (first: the station is in the world it loads)
                var (sc, spart) = WsFind(g, "Building Station");
                if (sc == null || !sc.DefOf(spart).IsBuildStation)
                {
                    WsFail($"no Building Station {arg}");
                    return;
                }
                var sverb = words.Length > 0 ? words[0] : "";
                var rest = words.Length > 1 ? words[1] : "";
                switch (sverb)
                {
                    case "pick":
                        WsSay($"station: pick {rest}: {(Ui.StationPick(rest) ? "ok" : "NO SUCH BLUEPRINT")}");
                        break;
                    case "start":
                        g.SandboxStation(sc.Id, spart, StationOp.Start, (ushort)(int.TryParse(rest, out var times) ? Math.Max(0, times - 1) : 0), Ui.StationPicked);
                        break;
                    case "cancel":
                        g.SandboxStation(sc.Id, spart, StationOp.Cancel);
                        break;
                    case "release":
                        g.SandboxStation(sc.Id, spart, StationOp.Release);
                        break;
                    case "give":
                        g.SandboxStation(sc.Id, spart, StationOp.Give);
                        break;
                    case "stock" when g.IsServer:
                        WsSay($"station: stock: {StationProbe.Stock(g.Constructs, sc, spart)}");
                        break;
                    case "take" when g.IsServer && ConstructParts.Find(rest) is { } td: // host: one NAME out of the hold as a hand takes it (counted as taken by hand), set down beside the bay
                    {
                        if (g.Constructs.StoreOf(sc, spart) is not { } ts || !ConstructRackPack.LastOf(ts, (ushort)td.Id, out var tslab, out var tlane) || g.Constructs.RackTakeAt(sc, spart, tslab, tlane) is not { } got)
                        {
                            WsSay($"station: take: no {td.Name} in the hold");
                            break;
                        }
                        ConstructStation.HandTook(sc, spart, got);
                        ConstructStation.Bay(sc, spart, out var tfloor, out var tturn, out var tsize);
                        ConstructBuild.PlaceNew(g.Constructs, got, tfloor + System.Numerics.Vector3.Transform(new System.Numerics.Vector3(tsize.X * 0.5f + 1.5f, 0.3f, 0), tturn), 0);
                        WsSay($"station: took a {got.Name} out of the hold by hand");
                        break;
                    }
                    case "hold" when g.IsServer && ConstructParts.Find(rest) is { } hd:
                        foreach (var pl in g.Players.Values)
                            g.SandboxHands.Hands[pl.Id].Held = (ushort)hd.Id; // (every player: a client's give is tried with it)
                        WsSay($"station: every player holds a {hd.Name}{(hd.PhysicsOnly ? " (PHYSICS-ONLY: real hands refuse it)" : "")}");
                        break;
                    case "reload" when g.IsServer: // the whole world through the real save and the real load, in place
                        WsSay("station: reload: " + g.StationReloadProbe());
                        (sc, spart) = WsFind(g, "Building Station");
                        if (sc == null)
                        {
                            WsFail("no Building Station after the load");
                            return;
                        }
                        break;
                    case "drop" or "droploaded" when g.IsServer && ConstructParts.Find(rest) is { } loose: // a loose part set down in the bay, as the physics gun would leave it; "droploaded": a store part with 50 units of ammo in it
                    {
                        ConstructStation.Bay(sc, spart, out var bfloor, out var bturn, out var bsize);
                        var made = ConstructBuild.PlaceNew(g.Constructs, loose, bfloor + System.Numerics.Vector3.Transform(new System.Numerics.Vector3(bsize.X * 0.3f, 0.3f, bsize.Z * 0.3f), bturn), 0);
                        if (made != null && sverb == "droploaded" && g.Constructs.StoreOf(made, 0) is { } lst)
                        {
                            lst.Amount = 50;
                            lst.Material = (byte)RecyclingTable.Current.IdOf(ConstructAmmo.Material);
                            lst.Version++;
                            g.Constructs.StoreDirty.Add(lst.Handle);
                        }
                        WsSay(made == null ? "station: drop: no room" : "station: a loose " + loose.Name + " lies in the bay (construct " + made.Id + (sverb == "droploaded" ? $", {g.Constructs.StoreOf(made, 0)?.Amount ?? -1} units in it" : "") + ")");
                        break;
                    }
                    case "costtop": // the biggest shipped blueprints a 64 m bay doesn't refuse from their parts, costed as a station does
                        foreach (var line in StationCostProbe.CostTop(new System.Numerics.Vector3(64, 64, 64), int.TryParse(rest, out var topN) ? topN : 6))
                            WsSay("station: cost: " + line);
                        break;
                    case "saveworld" when g.IsServer:
                        WsSay("station: " + g.StationSaveProbe(rest));
                        break;
                    case "loadworld" when g.IsServer:
                        // (loaded above, before the station was looked for)
                        (sc, spart) = WsFind(g, "Building Station");
                        if (sc == null)
                        {
                            WsFail("no Building Station after the load");
                            return;
                        }
                        break;
                    case "set": // "station set fillAmmo 50": one of the station's settings by its key, sent as the configure tool sends it (either peer)
                    {
                        var kv = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        var sd = sc.DefOf(spart);
                        var slot = kv.Length == 2 ? Array.FindIndex(sd.Config, e => e.Key == kv[0]) : -1;
                        if (slot < 0 || !float.TryParse(kv[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sv))
                        {
                            WsFail($"station set {rest}: no such setting");
                            return;
                        }
                        g.SandboxConfigure(sc.Id, [(ushort)spart], [(byte)slot], [sv]);
                        WsSay($"station: set {kv[0]} {sv}");
                        break;
                    }
                    case "repeat":
                        g.SandboxStation(sc.Id, spart, StationOp.Repeat, (ushort)(int.TryParse(rest, out var more) ? more : 0));
                        break;
                    case "await": // "station await fitted|linked|done": the script waits (a frame at a time, 100 s at most: no long runs) until the job gets there
                    {
                        var aj = sc.Parts[spart].Station;
                        var met = rest switch
                        {
                            "fitted" => aj is { Steps: > 0 } && aj.Fitted >= aj.Steps,
                            "linked" => aj is { Steps: > 0 } && aj.Fitted >= aj.Steps && aj.LinksDone >= aj.Links,
                            "done" => aj is { State: StationState.Done or StationState.Failed },
                            _ => true,
                        };
                        if (!met && _wsAwait++ < 60 * 100)
                        {
                            _wsQueue.EnqueueFront("station await " + rest);
                            _wsWait = 1;
                            return;
                        }
                        var waited = _wsAwait;
                        _wsAwait = 0;
                        if (!met)
                        {
                            WsFail($"station await {rest}: not reached after {waited} frames ({StationProbe.Text(g.Constructs, sc, spart)})");
                            return;
                        }
                        WsSay($"station: await {rest}: reached after {waited} frames");
                        break;
                    }
                    case "tanks": // the build's fuel, Fluid Tanks and ammo boxes as this peer has them, and the station's own source
                        WsSay("station: tanks: " + StationProbe.Tanks(g.Constructs, sc, spart));
                        break;
                    case "cutpipe" or "mendpipe" when g.IsServer: // every pipe into the station cut through (as a blast leaves it), or repaired whole
                        for (var k = 0; k < sc.RouteCount; k++)
                            if (sc.Routes[k].Type == RouteType.Pipe && sc.Routes[k].To == spart)
                                WsSay($"station: {sverb} pipe {k}: " + (sverb == "cutpipe" ? (ConstructRoutes.Damage(g.Constructs, sc, k, 0, 1e9f) ? "cut" : "not cut") : ConstructRoutes.Repair(g.Constructs, sc, k) ? "repaired" : "nothing to repair"));
                        break;
                    case "clear" when g.IsServer && sc.Parts[spart].Station is { } cj && g.Constructs.Get(cj.Body) is { HeldBy: 0 } built: // the finished vehicle is dragged 14 m out of the bay
                        ConstructStation.Bay(sc, spart, out _, out var brot, out _);
                        built.Pos += System.Numerics.Vector3.Transform(new System.Numerics.Vector3(14, 0.3f, 0), brot);
                        built.PrevPos = built.NetPos = built.NetFromPos = built.Pos;
                        built.NetHistReset();
                        built.Wake();
                        WsSay("station: the built vehicle was dragged out of the bay");
                        break;
                    case "measure":
                        StationProbe.On = true;
                        Ui.PerfMode = PerfView.Overlay; // (the profiler times the server tick while its overlay is up)
                        WsSay("station: " + StationProbe.Cost());
                        {
                            var ticks = new List<float>();
                            for (var back = 0; back < Perf.History; back++)
                                if (Perf.Ticks(back) > 0)
                                    ticks.Add(Perf.TickWorstMs(back));
                            ticks.Sort();
                            WsSay(ticks.Count == 0 ? "station: no frames measured yet" : "station: server tick over the last " + ticks.Count + " frames: median " + ticks[ticks.Count / 2].ToString("0.00") + " ms, p99 " + ticks[(int)(ticks.Count * 0.99)].ToString("0.00") + " ms, worst " + ticks[^1].ToString("0.00") + " ms");
                        }
                        break;
                    case "save" when g.IsServer:
                    {
                        var snap = new WorldSnapshot();
                        g.Constructs.CaptureInto(snap);
                        var names = new WorldNames();
                        var body = new SaveWriter();
                        ConstructWorld.WriteBody(body, snap, snap.Bodies.First(b => b.Id == sc.Id), names);
                        var nameBytes = new SaveWriter();
                        names.Write(nameBytes);
                        var read = new WorldNamesRead();
                        read.Read(new SaveReader(nameBytes.Span.ToArray()));
                        var w2 = new ConstructWorld();
                        var loaded = w2.ReadBody(new SaveReader(body.Span.ToArray()), read, _ => 0);
                        WsSay($"station: saved ({body.Length} bytes) and loaded: {(loaded == null ? "NO BODY" : StationProbe.Text(w2, loaded, spart))}; fitted steps kept {loaded?.Parts[spart].Station?.PartOf.Count(p => p >= 0) ?? -1}");
                        break;
                    }
                }
                WsSay($"station: {StationProbe.Text(g.Constructs, sc, spart)}");
                if (!ConstructRecycler.Powered(g.Constructs, sc, spart))
                    WsSay("station: " + StationPowerProbe.Text(sc));
                if (Ui.StationPreview is { Ready: true } pv && sverb == "pick")
                    WsSay($"station: preview {pv.Name}: {pv.Parts} parts, cost {pv.CostMs:0.0} ms, worst slice {pv.WorstMs:0.00} ms");
                _wsWait = 2;
                return;
            }
            case "fuel": // the Building Station's body (the Showcase): its fuel pool and charge as this peer has them; "fuel N [SHARE]" (host) sets them, as a drain or a charge would (it stays still)
            {
                if (WsFind(g, "Building Station").C is not { } fb)
                {
                    WsFail("no Building Station");
                    return;
                }
                var fw = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (g.IsServer && fw.Length > 0 && float.TryParse(fw[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var litres))
                    fb.Fuel = Math.Clamp(litres, 0, fb.FuelCapacity());
                if (g.IsServer && fw.Length > 1 && float.TryParse(fw[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var share))
                    fb.Charge = Math.Clamp(share, 0, 1) * fb.ChargeCapacity;
                WsSay($"fuel: body {fb.Id} fuel {fb.Fuel:0.0}/{fb.FuelCapacity():0.0} L, charge {fb.Charge:0}/{fb.ChargeCapacity:0} kJ, {(fb.Asleep ? "asleep" : "awake")}{(fb.Anchored ? ", anchored" : "")}, {fb.JointCount} joints");
                return;
            }
            case "picker": // "picker": the open recipe picker's tiles (value, or dim); "picker N": picks the tile of value N as a click does;
                // "picker @PART[#n]": opens it on that machine as its Recipe button does (a joined window, whose eye a touch can't fly)
                if (arg.StartsWith('@'))
                {
                    var (pc, pp) = WsFind(g, arg[1..].Trim());
                    WsSay(pc != null && MachineRecipePicker(pc, pp) ? $"picker: opened on {pc.DefOf(pp).Name} (part {pp})" : $"picker: not opened on {arg[1..].Trim()}");
                    _wsWait = 3;
                }
                else if (arg.Length > 0 && char.IsLetter(arg[0]))
                {
                    // An Extruder's picker (UiRecipePickerExtruder.cs): "picker size W H [WALL]" (cm), "picker length CM", "picker count N", "picker cell N", "picker set", "picker queue".
                    WsSay($"picker: {Ui.ExtruderPickerDo(arg) ?? "no Extruder picker open"}");
                    _wsWait = 3;
                }
                else if (int.TryParse(arg, out var pickValue))
                {
                    Ui.RecipePickerPick(pickValue);
                    _wsWait = 3;
                }
                else
                    WsSay($"picker: {Ui.RecipePickerDump()}");
                return;
            case "ui": // what is open and who has the mouse
                WsSay($"ui: menus {(MenusOpen ? "open" : "closed")}, crafting {(Ui.CraftingOpen ? "open" : "closed")} ({Ui.CraftingTiles} tiles), designer {(Ui.DesignerOpen ? "open" : "closed")}, mouse {(_mouseCaptured ? "captured" : "free")}");
                {
                    // What the crosshair meets as the game's aim sees it, and the HUD's look line (a client's refused press says why here).
                    var dir = g.LookDir(g.LookYaw, g.LookPitch);
                    var hitOn = g.Constructs.Raycast(me.Eye, dir, MathF.Min(World.RaycastWorld(me.Eye, dir, ConstructBuild.Reach + 1), ConstructBuild.Reach + 1), out var uh, look: true, noTracks: true);
                    WsSay($"ui: eye {me.Eye:0.0}, aim {(hitOn && uh.Part >= 0 && uh.Part < uh.Body.PartCount ? $"{uh.Body.DefOf(uh.Part).Name} part {uh.Part} of {uh.Body.Id} at {uh.Distance:0.00} m" : "nothing")}; look line \"{g.SandboxLookText}\"; seated {g.SandboxHands.Hand(me.Id).Seated}");
                }
                return;
            case "mmu" when g.IsServer: // a suit and a full MMU on the host's player
                g.WsGiveMmu(me);
                WsSay($"mmu: worn, {me.Sim.JetFuel} fuel, free {PilotGear.MmuFree(me.Sim)}");
                return;
            case "coast": // the MMU's dampeners off or on (the Z key's toggle)
                g.MmuToggleDampers();
                WsSay($"coast: {(g.MmuCoasting ? "dampeners off" : "dampeners on")}");
                return;
            case "me": // where this player is: feet, height over the ground, the frame they stand in and whether it is a ship in space
            {
                if (g.SandboxHands.Hand(me.Id) is { Seated: true } sh && g.Constructs.Get(sh.SeatBody) is { StabCount: > 0 } sc && sc.Stabs[0].Part < sc.PartCount)
                {
                    // Seated on a stabilised craft: its nose against the level here, and its speed.
                    var nose = Vector3.Transform(-Vector3.UnitZ, Quaternion.Multiply(sc.Rot, Rot24.Quat(sc.Parts[sc.Stabs[0].Part].Rot)));
                    var upHere = ConstructPhysics.HoldUp(sc.WorldCom);
                    WsSay($"craft: nose {MathF.Asin(Math.Clamp(Vector3.Dot(nose, upHere), -1, 1)) * 180 / MathF.PI:0} deg from level, {sc.Vel.Length():0.0} m/s{(sc.SpaceShip != 0 ? ", in space" : "")}");
                }
                var ride = g.Constructs.Get(me.Sim.RideBody);
                var height = World.Map.Planetoid is { } mpl ? (float)mpl.Altitude(me.Position) : me.Position.Y;
                WsSay($"me: feet {me.Position:0.0}, {height:0} m up, alive {me.Alive}, grounded {me.Sim.Grounded}, stance {me.Sim.Stance}; velocity {me.Sim.Velocity.Length():0.0} m/s own (+{(ride == null ? 0 : ConstructRide.RiderSurfaceVel(ride, me.Sim, me.Position).Length()):0.0} the frame's), on segment {ConstructRide.Carrier(me.Sim)}; frame {(ride == null ? "none" : $"construct {ride.Id} at {ride.Vel.Length():0} m/s{(ride.SpaceShip != 0 ? $", in space (ship {ride.SpaceShip})" : "")}, local {me.Sim.RideLocal:0.00}")}; seated {g.SandboxHands.Hand(me.Id).Seated}; opening {g.OpeningLocal}; eva {me.Eva}, pack fuel {me.Sim.JetFuel} of {Eva.MmuFull}");
                return;
            }
            case "rain": // tropical rain (a map with a "rain" section): "rain 0.9" a storm that strong forced over the camera, "rain off" the weather as the clock has it; then what it is doing here
            {
                RainStorm.FreezeAge = -1f;
                if (arg.StartsWith("bolt", StringComparison.Ordinal)) // "rain bolt [M]": a ground flash M m (default 1500) ahead now, held at its first stroke for the picture until the next "rain"
                {
                    RainStorm.FreezeAge = 0.04f;
                    RainStorm.ForceFlash(_worldEye, -new System.Numerics.Vector3(_worldView.M13, _worldView.M23, _worldView.M33), arg.Length > 5 ? float.Parse(arg[5..], System.Globalization.CultureInfo.InvariantCulture) : 1500f);
                }
                else
                    RainStorm.Force = arg is "off" or "" ? -1f : Math.Clamp(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture), 0f, 1f);
                WsSay(RainStorm.Active
                    ? $"rain: {RainStorm.RainMm:0.0} mm/h (level {RainStorm.Rain:0.00}), cover {RainStorm.Cover:0.00}, mist {RainStorm.Mist:0.00}, visibility {RainStorm.Visibility:0} m, {RainStorm.CellCount} cells, {RainStorm.FlashCount} flashes, outside {RainStorm.Outside:0.00}, wind {RainStorm.Wind.Length():0.0} m/s, cape {RainStorm.Cape:0} J/kg, base {RainStorm.CloudBase:0} m, {RainStorm.Temperature - 273.15f:0.0} C {RainStorm.Humidity * 100:0}%, clock {RainStorm.Clock / 3600:0.00} h, flash light {RainStorm.FlashLight:0.000} sky {RainStorm.FlashSky:0.000}, bolt segments {LightningBolt.Segments[(int)((RainStorm.FlashCount + RainStorm.MaxFlashes - 1) % RainStorm.MaxFlashes)]} from {LightningBolt.Points[0]} to {LightningBolt.Points[1]}"
                    : "rain: none on this map");
                _wsWait = 1;
                return;
            }
            case "shot":
                WsShot(arg.Length > 0 ? arg : $"{_wsShots:000}");
                _wsWait = 1;
                return;
            case "link": // a data link FROM's Data out (or only output) to TO, as the linking tool sends it: "link Materials Bin#1 > Text Sign#3"; "link pipe Fuel Tank#1 > Building Station": a straight pipe from FROM's first pipe out to TO's first pipe in
            {
                var pipe = arg.StartsWith("pipe ", StringComparison.Ordinal);
                var ends = (pipe ? arg[5..] : arg).Split('>', StringSplitOptions.TrimEntries);
                var (c, from) = ends.Length == 2 ? WsFind(g, ends[0]) : (null, -1);
                var (c2, to) = ends.Length == 2 ? WsFind(g, ends[1]) : (null, -1);
                if (c == null || c2 != c)
                {
                    WsFail($"link FROM[#n] > TO[#m] on one construct (\"{arg}\")");
                    return;
                }
                if (g.SandboxHands.Hand(me.Id).Tool != ConstructTool.Linker)
                {
                    g.SandboxSend(CActKind.Tool, part: (byte)ConstructTool.Linker);
                    _wsQueue.EnqueueFront($"link {arg}");
                    _wsWait = 5;
                    return;
                }
                var spot = WsPartSpot(c, to, out _);
                WsEyeTo(g, me, spot + new Vector3(0, 1.2f, 0) + Vector3.Normalize(new Vector3(me.Eye.X - spot.X, 0, me.Eye.Z - spot.Z) + new Vector3(1e-4f, 0, 0)) * 1.5f);
                if (pipe)
                {
                    byte outP = 255, inP = 255;
                    foreach (var np in c.DefOf(from).NamedPorts)
                        if (np.Type == RouteType.Pipe && np.Out && outP == 255)
                            outP = np.Byte;
                    foreach (var np in c.DefOf(to).NamedPorts)
                        if (np.Type == RouteType.Pipe && np.In && inP == 255)
                            inP = np.Byte;
                    if (!g.IsServer)
                    {
                        WsFail("link pipe: on the host (a test state, laid without the tool's reach)");
                        return;
                    }
                    // Out of each port half a metre, straight up 5 m (over the machines), and across in steps of at most 4 m.
                    var up = new Vector3(0, 5f, 0);
                    var pa = ConstructRoutes.PortPoint(c, from, outP, RouteType.Pipe) + ConstructRoutes.PortDir(c, from, outP, RouteType.Pipe) * 0.5f;
                    var pb = ConstructRoutes.PortPoint(c, to, inP, RouteType.Pipe) + ConstructRoutes.PortDir(c, to, inP, RouteType.Pipe) * 0.5f;
                    var segs = Math.Max(1, (int)MathF.Ceiling(Vector3.Distance(pa, pb) / 4f));
                    var pnodes = new CRouteNode[segs + 3];
                    pnodes[0] = new CRouteNode { Host = (ushort)from, Pos = pa };
                    for (var s = 0; s <= segs; s++)
                        pnodes[s + 1] = new CRouteNode { Host = (ushort)(s * 2 < segs ? from : to), Pos = Vector3.Lerp(pa, pb, s / (float)segs) + up };
                    pnodes[segs + 2] = new CRouteNode { Host = (ushort)to, Pos = pb };
                    var bad = ConstructRoutes.Check(g.Constructs, c, RouteType.Pipe, from, outP, CRoute.NoParent, 0, default, pnodes, to, inP);
                    if (bad == null && ConstructRoutes.Add(g.Constructs, c, RouteType.Pipe, from, outP, CRoute.NoParent, 0, default, pnodes, to, inP) < 0)
                        bad = "no room for another link";
                    if (bad == null)
                    {
                        c.Rebuild();
                        g.Constructs.StructureDirty.Add(c.Id);
                    }
                    WsSay($"link: pipe {c.DefOf(from).Name}#{from} > {c.DefOf(to).Name}#{to}: {bad ?? "laid"}");
                    _wsWait = 5;
                    return;
                }
                var port = c.DefOf(from).DataOut is { Length: > 1 } outs ? ConstructRoutes.DataPortByte(Array.IndexOf(outs, "Data out")) : (byte)255;
                g.SandboxSendRoute(c.Id, RouteType.Data, from, port, CRoute.NoParent, 0, default, ReadOnlySpan<CRouteNode>.Empty, to, 255);
                _wsWait = 5;
                return;
            }
            case "fill": // a store's bin set on the server (a test state: a full output, another material), sent as any change is
            {
                var bits = arg.Split(' ');
                var at = Array.FindLastIndex(bits, b => int.TryParse(b, out _)); // (a material may be two words: "iron ore")
                var amount = at > 0 ? int.Parse(bits[at]) : 0;
                if (at < 1 || at == bits.Length - 1 || !g.IsServer)
                {
                    WsFail("fill PART[#n] N MATERIAL, link FROM[#n] > TO[#m] (on the host or offline)");
                    return;
                }
                var (c, part) = WsFind(g, string.Join(' ', bits[..at]));
                var mat = RecyclingTable.Current.IdOf(string.Join(' ', bits[(at + 1)..]));
                if (c == null || g.Constructs.StoreOf(c, part) is not { } st || mat == 0)
                {
                    WsFail($"fill: no store or material in \"{arg}\"");
                    return;
                }
                st.Amount = Math.Clamp(amount, 0, ConstructStorage.Capacity(c, part));
                st.Material = st.Amount > 0 ? mat : (byte)0;
                st.Version++;
                g.Constructs.StoreDirty.Add(st.Handle);
                _wsWait = 2;
                return;
            }
            case "bundle" when g.IsServer: // "bundle N MATERIAL" (host): a spilled Material Bundle of N units 2 m in front of the player, as a broken bin spills one
            {
                var sp = arg.IndexOf(' ');
                var bmat = sp > 0 ? RecyclingTable.Current.IdOf(arg[(sp + 1)..]) : (byte)0;
                if (!int.TryParse(sp > 0 ? arg[..sp] : "", out var bunits) || bmat == 0)
                {
                    WsFail("bundle N MATERIAL (on the host or offline)");
                    return;
                }
                var bat = me.Position + new Vector3(MathF.Sin(me.Yaw), 0, MathF.Cos(me.Yaw)) * 2 + Vector3.UnitY;
                WsSay($"bundle: {(g.Constructs.SpillBundle(bmat, bunits, bat, Vector3.Zero) ? "spilled" : "refused")} {bunits} {RecyclingTable.Current.NameOf(bmat)}");
                _wsWait = 2;
                return;
            }
            case "deposit": // the nearest ground a drill of this tier taps (rings out from the player, 4 m apart): for --spawn-at
            {
                var tier = int.TryParse(arg, out var t) ? t : 1;
                if (World.Map.Resources is not { } field)
                {
                    WsSay("deposit: this map has no resources");
                    return;
                }
                if (World.Map.Planetoid != null)
                {
                    WsSay(field.NearestMiddle(me.Position, out var mid) is { } k
                        ? $"deposit: {k.Name}, its middle at {mid.X:0},{mid.Y:0},{mid.Z:0} ({Vector3.Distance(mid, me.Position):0} m away)"
                        : "deposit: none on this planetoid");
                    return;
                }
                for (var r = 0f; r <= 600; r += 4)
                    for (var a = 0f; a < MathF.Tau; a += r > 0 ? 4 / r : MathF.Tau)
                    {
                        float x = me.Position.X + r * MathF.Cos(a), z = me.Position.Z + r * MathF.Sin(a);
                        if (field.TappableAt(x, z) is { } kind && kind.MinTier <= tier && WsDeep(field, x, z, kind))
                        {
                            WsSay($"deposit: {kind.Name} at {x:0},{field.Ground(x, z):0.0},{z:0} ({r:0} m away)");
                            return;
                        }
                    }
                WsSay("deposit: none within 600 m");
                return;
            }
        }
        WsFail($"unknown action \"{action}\"; actions: {WsActions}");
    }

    /// <summary>Well inside a deposit: the same kind 12 m out every way (a blueprint spawned near it lands on it).</summary>
    private static bool WsDeep(ResourceField field, float x, float z, ResourceKind kind)
    {
        for (var k = 0; k < 8; k++)
            if (field.TappableAt(x + 12 * MathF.Cos(k * MathF.Tau / 8), z + 12 * MathF.Sin(k * MathF.Tau / 8)) != kind)
                return false;
        return true;
    }

    /// <summary>A finger on a screen's button by its label, through the crosshair: Hands out, the eye in front of it, the view on it, then LMB.</summary>

    private static void WsTouch(Game g, Player me, string arg)
    {
        var screen = -1; // "Hold: Off @ Conveyor Router /1": that part's second screen only (a part with a screen each side)
        if (arg.LastIndexOf(" /", StringComparison.Ordinal) is var sl and > 0 && int.TryParse(arg[(sl + 2)..], out var sn))
            (arg, screen) = (arg[..sl], sn);
        var on = arg.IndexOf('@'); // "Bill @ Line Console#2": that part's button only
        var label = on > 0 ? arg[..on].Trim() : arg;
        var (only, onlyPart) = on > 0 ? WsFind(g, arg[(on + 1)..]) : (null, -1);
        if (on > 0 && only == null)
        {
            WsFail($"no part \"{arg[(on + 1)..].Trim()}\"");
            return;
        }
        foreach (var c in only != null ? [only] : WsSpawned(g) is { } s ? [s] : g.Constructs.Bodies)
            for (var part = 0; part < c.PartCount; part++)
            {
                if (only != null && part != onlyPart)
                    continue;
                var d = c.DefOf(part);
                for (var n = 0; n < d.Panels.Length; n++)
                {
                    if (screen >= 0 && n != screen)
                        continue;
                    var panel = d.Panels[n];
                    var card = WsFill(g, c, part, panel);
                    for (var b = 0; b < panel.Touch.Length; b++)
                    {
                        var now = card.TouchLabels[b] ?? panel.Touch[b].Label;
                        if (!now.Equals(label, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (g.SandboxHands.Hand(me.Id).Tool != ConstructTool.Hands)
                        {
                            g.SandboxSend(CActKind.Tool, part: (byte)ConstructTool.Hands);
                            _wsQueue.EnqueueFront(screen >= 0 ? $"touch {arg} /{screen}" : $"touch {arg}");
                            _wsWait = 5;
                            return;
                        }
                        PanelTouch.Frame(c, part, panel, out var centre, out var normal, out var up);
                        var right = Vector3.Cross(up, normal);
                        var r = panel.Touch[b].At;
                        var spot = centre + right * (((r.X + r.Z) * 0.5f - 0.5f) * panel.Size.X) + up * (((r.Y + r.W) * 0.5f - 0.5f) * panel.Size.Y);
                        var moved = Vector3.Distance(me.Eye, spot) > 2.2f || Vector3.Dot(me.Eye - spot, normal) < 0.3f;
                        if (moved && !g.IsServer)
                        {
                            // (a joined client can't fly itself: the host owns its position and snaps a teleport back. It presses from where it
                            // stands, as a player would, when that is in reach and in front; else the host brings it first: "bring PART")
                            if (Vector3.Distance(me.Eye, spot) > ConstructBuild.UseReach - 0.1f || Vector3.Dot(me.Eye - spot, normal) < 0.1f)
                            {
                                WsFail($"touch: the joined client stands {Vector3.Distance(me.Eye, spot):0.0} m from that button (eye {me.Eye:0.0}); the host brings it first: bring PART");
                                return;
                            }
                            moved = false;
                        }
                        if (moved)
                            WsEyeTo(g, me, panel.At.Y < 0.8f && MathF.Abs(normal.Y) < 0.5f
                                ? centre + normal * 0.9f + Vector3.UnitY * 1.2f // (a low screen, a Router's: read standing, looking down, as a player does)
                                : centre + normal * 1.3f);
                        WsLook(g, me.Eye, spot);
                        {
                            // (what the crosshair's ray meets on the way, as the pointer will see it: the ground or a wall first, another part, or this button)
                            var dir = g.LookDir(g.LookYaw, g.LookPitch);
                            var wall = World.RaycastWorld(me.Eye, dir, ConstructBuild.Reach + 1);
                            var aimed = g.Constructs.Raycast(me.Eye, dir, MathF.Min(wall, ConstructBuild.Reach + 1), out var th, look: true, noTracks: true);
                            Vector2 tat = default;
                            var tp = aimed && th.Part >= 0 && th.Part < th.Body.PartCount ? PanelTouch.Find(th.Body, th.Part, me.Eye, dir, out tat) : -1;
                            WsSay($"touch ray: button {Vector3.Distance(me.Eye, spot):0.00} m (reach {ConstructBuild.UseReach}), ground or wall {wall:0.00} m, "
                                + (aimed ? $"hit {th.Body.DefOf(th.Part).Name} part {th.Part} at {th.Distance:0.00} m, slot {th.SlotPlus1}, route {th.RoutePlus1}, panel {tp}{(tp >= 0 ? $" button {PanelTouch.Region(th.Body.DefOf(th.Part).Panels[tp], tat)}" : "")}" : "no part"));
                        }
                        _wsQueue.EnqueueFront("key Fire");
                        _wsWait = 3; // (the pointer finds the button first, then the click)
                        WsSay($"touch: {d.Name} (part {part}) panel {n} button {b} \"{now}\"");
                        return;
                    }
                }
            }
        WsFail($"no button \"{label}\" on any screen");
    }

    private static PanelCard WsFill(Game g, Construct c, int part, PanelDef panel)
    {
        var card = new PanelCard { Touch = panel.Touch, PanelSize = panel.Size };
        var d = c.DefOf(part);
        if (PanelRender.ViewOf(PanelRender.Key(c.Id, part, Array.IndexOf(d.Panels, panel)), out var scroll, out var follow))
            (card.Scroll, card.Follow) = (scroll, follow); // (a list's place is this PC's own, moved by Up and Down: read as drawn, not from the top)
        var percent = ConstructConfig.Has(d, CfgKey.TextSize) ? ConstructConfig.Get(c.Parts[part], d, CfgKey.TextSize, 100) : 100;
        var source = panel == d.Panels[0] ? ProductionLines.MonitorSource(c, part) : -1;
        if (source >= 0)
        {
            card.Rows = card.TextRows = ProductionLines.MonitorRows(panel, percent, out var cols);
            card.Cols = cols;
            ProductionLines.FillMonitor(g.Constructs, c, source, card);
        }
        else if (panel.Fill != null)
        {
            card.Rows = ConstructPanels.RowsAt(panel, percent);
            card.Cols = Math.Min(PanelCard.MaxChars, PanelRender.Columns(panel.Size, card.Rows));
            card.TextRows = ConstructPanels.FreeRows(panel, card.Rows);
            panel.Fill(g.Constructs, c, part, panel, card);
        }
        return card;
    }

    /// <summary>A part's screens as this peer fills them, and what is open over the match.</summary>
    private static void WsDumpPanels(Game g, Construct c, int part)
    {
        var d = c.DefOf(part);
        WsSay($"panel: {d.Name} (part {part} of construct {c.Id}) at {WsPartSpot(c, part, out _):0.00}, {d.Panels.Length} screen(s); eye {g.Local?.Eye:0.00}, look {g.LookDir(g.LookYaw, g.LookPitch):0.00}; open:recipe picker {Ui.RecipePickerOpen}, configure {Ui.SandboxConfigOpen}, pause {Ui.PauseOpen}, menus {MenusOpen}");
        WsSay($"  logic: out {c.Parts[part].Out:0.##}, in {c.Parts[part].In:0.##}, state {c.Parts[part].State}, count {c.Parts[part].Count}; the body: {c.WireCount} wires, logic {c.HasLogic}, powered {c.Parts[part].Powered}; power on {c.PowerOn}, charge {c.Charge:0} kJ, draw {c.PowerUse:0} W, motors {c.MotorWork:0.0}");
        if (g.Constructs.StoreOf(c, part) is { } st)
            WsSay($"  store: line state {(ProductionLines.Raw(g.Constructs, c, part, st) is { } s ? ProductionLines.Word(s) : "-")}, busy {st.Busy}, held {st.Held}, blocked {st.Blocked}, {st.Amount} {RecyclingTable.Current.NameOf(st.Material)}, {st.ItemCount} items, mains off {c.MainsOff}; creative {g.Constructs.CreativeRecycling} (parts {g.SandboxInfiniteParts}, survival option {g.SandboxSurvivalOption}, map {World.Map.Name})");
        if (d.Monitor != MonitorKind.None && (d.Panels.Length == 0 || d.Monitor is MonitorKind.Store or MonitorKind.Network))
        {
            // What a display on its Data out shows: a medium one (6 rows of 24) and a tiny one (a line); a Router's board also as a 14-row one of 40.
            foreach (var rows in d.Monitor == MonitorKind.Network ? (ReadOnlySpan<int>)[16, 6, 1] : [6, 1])
            {
                var card = new PanelCard { Rows = rows, TextRows = rows, Cols = rows > 6 ? 64 : 24 };
                ProductionLines.FillMonitor(g.Constructs, c, part, card);
                for (var l = 0; l < rows; l++)
                    if (card.Length(l) > 0)
                        WsSay($"  monitor{rows} {l}| {card.Line(l)}");
            }
            if (d.Monitor == MonitorKind.Network)
            {
                // A big sign's board (16 rows on a 1.6 m panel): the plan map's data and its caption.
                var card = new PanelCard { Rows = 16, TextRows = 16, Cols = 64, PanelSize = new Vector2(1.6f, 0.9f) };
                ProductionLines.FillMonitor(g.Constructs, c, part, card);
                if (card.Plan is { } plan)
                {
                    var kinds = new int[7];
                    for (var i = 0; i < plan.NodeN; i++)
                        kinds[(int)plan.NodeKind[i]]++;
                    var cuts = 0;
                    for (var i = 0; i < plan.LineN; i++)
                        cuts += plan.LineCut[i] ? 1 : 0;
                    var dots = new int[3];
                    for (var i = 0; i < plan.DotN; i++)
                        dots[plan.DotKind[i]]++;
                    WsSay($"  map: axes {plan.Axis0},{plan.Axis1}, {plan.Min:0.0} to {plan.Max:0.0} m; {plan.LineN} conveyors ({cuts} cut), {plan.PointN} points; nodes: {kinds[0]} machines, {kinds[1]} stores, {kinds[2]} terminals, {kinds[3]} Routers, {kinds[4]} splitters, {kinds[5]} joins, {kinds[6]} other; dots {dots[0]} storage, {dots[1]} ordered, {dots[2]} stuck; ring {(plan.Ring >= 0 ? c.DefOf(plan.NodePart[plan.Ring]).Name : "none")}; hash {plan.Hash:x8}");
                    // The fill's cost (design 9.3): the board and its plan filled again 200 times, timed, and what it allocated.
                    var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    var a0 = GC.GetAllocatedBytesForCurrentThread();
                    for (var n = 0; n < 200; n++)
                    {
                        card.Clear();
                        ProductionLines.FillMonitor(g.Constructs, c, part, card);
                    }
                    var us = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds * 1000 / 200;
                    WsSay($"  map fill: {us:0.0} us a fill over 200, {(GC.GetAllocatedBytesForCurrentThread() - a0) / 200} bytes a fill; {plan.NodeN} nodes, {plan.LineN} conveyors, {c.ConveyedCount} riders on the body");
                    for (var i = 0; i < plan.NodeN; i++)
                        if (plan.NodeKind[i] is PlanNode.Machine or PlanNode.Store or PlanNode.Terminal or PlanNode.Router)
                            WsSay($"    {plan.NodeTag[i * 2]}{plan.NodeTag[i * 2 + 1]} {c.DefOf(plan.NodePart[i]).Name}#{plan.NodePart[i]} at {plan.NodeAt[i]:0.0}{(plan.NodeFill[i] >= 0 ? $", fill {plan.NodeFill[i]:0.00}" : "")}{(plan.NodeKeep[i] >= 0 ? $", keep mark {plan.NodeKeep[i]:0.00}" : "")}{(plan.NodeWay[i] != Vector2.Zero ? $", way stub {plan.NodeWay[i]:0.00}" : "")}");
                }
                else
                    WsSay("  map: none (the board drew a list)");
                for (var l = 0; l < 16; l++)
                    if (card.Length(l) > 0)
                        WsSay($"  map16 {l}| {card.Line(l)}");
            }
        }
        for (var n = 0; n < d.Panels.Length; n++)
        {
            var card = WsFill(g, c, part, d.Panels[n]);
            WsSay($"  screen {n} ({d.Panels[n].Source}, {card.Rows} rows x {card.Cols}): state {card.State}, bar {card.Bar:0.00}, scroll {card.Scroll}/{card.ScrollMax}");
            for (var l = 0; l < PanelCard.MaxLines; l++)
                if (card.Length(l) > 0)
                    WsSay($"  {l,2}| {card.Line(l)}");
            for (var b = 0; b < d.Panels[n].Touch.Length; b++)
                WsSay($"  button {b}: {card.TouchLabels[b] ?? d.Panels[n].Touch[b].Label}");
        }
    }

    /// <summary>The frame is saved at its end (after the UI): OUT, or OUT_NAME for a series or a named shot.</summary>
    private static void WsShot(string? name)
    {
        var ext = Path.GetExtension(_wsOut);
        _wsShotPath = name == null ? _wsOut : Path.Combine(Path.GetDirectoryName(_wsOut) ?? ".", $"{Path.GetFileNameWithoutExtension(_wsOut)}_{name}{(ext.Length > 0 ? ext : ".png")}");
        _wsShots++;
    }

    /// <summary>The main loop's end of frame: the back buffer read and written, full size.</summary>
    private static void WindowShotSave()
    {
        if (_wsShotPath is not { } path)
            return;
        _wsShotPath = null;
        var fb = _window.FramebufferSize;
        int w = fb.X, h = fb.Y;
        var rgba = new byte[w * h * 4];
        Gfx.Present(); // (the scene target's picture, if one is still bound: reversed depth)
        OpenGl.Native.glPixelStorei(OpenGl.GL_PACK_ALIGNMENT, 1);
        fixed (byte* px = rgba)
            OpenGl.Native.glReadPixels(0, 0, w, h, OpenGl.GL_RGBA, OpenGl.GL_UNSIGNED_BYTE, px);
        var rgb = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                int i = ((h - 1 - y) * w + x) * 4, o = (y * w + x) * 3; // (GL rows run bottom up)
                (rgb[o], rgb[o + 1], rgb[o + 2]) = (rgba[i], rgba[i + 1], rgba[i + 2]);
            }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            if (path.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase))
                WsBmp(path, w, h, rgb);
            else
                MapKit.PngWriter.Write(path, w, h, rgb);
            _wsSaved.Add(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            WsFail($"can't write {path}: {ex.Message}");
        }
    }

    private static void WsBmp(string path, int w, int h, byte[] rgb)
    {
        var rowBytes = (w * 3 + 3) & ~3;
        using var f = new BinaryWriter(File.Create(path));
        f.Write((byte)'B');
        f.Write((byte)'M');
        f.Write(54 + rowBytes * h);
        f.Write(0);
        f.Write(54);
        f.Write(40);
        f.Write(w);
        f.Write(h);
        f.Write((short)1);
        f.Write((short)24);
        f.Write(0);
        f.Write(rowBytes * h);
        f.Write(2835);
        f.Write(2835);
        f.Write(0);
        f.Write(0);
        var row = new byte[rowBytes];
        for (var y = h - 1; y >= 0; y--)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 3;
                (row[x * 3], row[x * 3 + 1], row[x * 3 + 2]) = (rgb[i + 2], rgb[i + 1], rgb[i]);
            }
            f.Write(row);
        }
    }

    /// <summary>PollActions: the script's key, down for one frame.</summary>
    private static void WindowShotKeys(bool[] down)
    {
        WindowShotHold(down); // (a key held over frames: Program.WindowShotCuts.cs)
        WsScriptHold(down); // (keys held for real seconds, a pilot's: Program.WindowShotScript.cs)
        if (_wsPress is { } a)
        {
            down[(int)a] = true;
            _wsPress = null;
        }
    }
}

internal static class WsQueueExt
{
    /// <summary>Puts an action at the head of the script (a step that needs another first).</summary>
    public static void EnqueueFront(this Queue<string> q, string item)
    {
        var rest = q.ToArray();
        q.Clear();
        q.Enqueue(item);
        foreach (var r in rest)
            q.Enqueue(r);
    }
}
