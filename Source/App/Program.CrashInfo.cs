using System.Text;

namespace CallOfSlop;

/// <summary>
/// What the game was doing when it crashed, for the crash report and the crash message box (CrashLog.Describe): the session
/// (host or client, mode, map, players, bodies), the screens open, the player (where, alive, aboard what, the tool in hand).
/// Runs only at a crash, so it may allocate; each part is read on its own so one broken part still leaves the rest.
/// </summary>
public static partial class Program
{
    /// <summary>--crash-test [N]: the main loop throws at frame N (default 600, about 10 s in), to see the crash message and crash.txt.</summary>
    private static long _crashTestAt = -1;

    private static void CrashTest() => throw new InvalidOperationException("--crash-test: a crash made on purpose to try the crash message");

    private static void InstallCrashInfo(string[] args)
    {
        var i = Array.FindIndex(args, a => a.Equals("--crash-test", StringComparison.OrdinalIgnoreCase));
        if (i >= 0)
            _crashTestAt = i + 1 < args.Length && long.TryParse(args[i + 1], out var n) && n > 0 ? n : 600;
        CrashLog.Describe = DescribeForCrash;
        // The last run died without a managed crash report (a native crash, a kill or a power cut: its breadcrumb was still
        // "running"): the main menu says so once, with what it was doing.
        if (CrashLog.PreviousRun is { } prev && prev.Contains(", " + Breadcrumb.Running + ",", StringComparison.Ordinal))
            _lobbyMessage = "The last run closed unexpectedly, with no error report (a crash in native code, or the process was ended). "
                            + "It was doing: " + prev + ". See callofslop.log and any crash dump in " + AppFolders.Logs;
    }

    private static string DescribeForCrash()
    {
        var sb = new StringBuilder();
        void Part(string label, Func<string> read)
        {
            string text;
            try
            {
                text = read();
            }
            catch (Exception e)
            {
                text = "(unreadable: " + e.GetType().Name + ")";
            }
            if (text.Length > 0)
                sb.Append(label).Append(": ").Append(text).Append('\n');
        }

        Part("session", () =>
        {
            if (_session is not { } g)
                return "none (main menu)";
            return (g.IsServer ? "host" : "client") + ", mode " + g.Mode + ", map " + World.Map.Name + ", phase " + g.Phase
                   + ", " + g.Players.Count + " players and bots, " + g.Constructs.Bodies.Count + " construct bodies";
        });
        Part("screens open", () =>
        {
            var open = new List<string>();
            void If(bool on, string name)
            {
                if (on)
                    open.Add(name);
            }
            If(_session != null && Ui.PauseOpen, "pause menu");
            If(_session != null && Ui.MenuOpen, "menu");
            If(Ui.ShipDesignerOpen, "Ship Designer");
            If(Ui.BuildingDesignerOpen, "Building Designer");
            If(Ui.AppearanceOpen, "Appearance");
            If(Ui.CommandOpen, "command view");
            If(Ui.SpaceOpen, "space map");
            If(Ui.WeatherMapOpen, "weather map");
            If(Ui.FactionsOpen, "factions");
            If(Ui.InventoryOpen, "inventory");
            If(Ui.WorkbenchOpen, "workbench");
            If(Ui.AudioMixerOpen, "audio mixer");
            If(Ui.PerfWindowOpen, "perf window");
            If(Ui.PropEditorOpen, "prop editor");
            If(Ui.MusicPlayerOpen, "music player");
            If(Ui.LobbyLoadouts, "lobby loadouts");
            If(InLobbyRoom, "lobby room");
            If(ResultsScreen, "results");
            return open.Count == 0 ? "none" : string.Join(", ", open);
        });
        Part("player", () =>
        {
            if (_session?.Local is not { } p)
                return "";
            var at = p.Sim.Position;
            var aboard = p.SbBody != 0 ? ", aboard construct body " + p.SbBody : "";
            return $"{p.Name} at ({at.X:0.0}, {at.Y:0.0}, {at.Z:0.0}), {(p.Alive ? "alive" : "dead")}{aboard}, tool {_sbToolShown}";
        });
        if (CrashLog.QuitReason.Length > 0)
            sb.Append("quitting: ").Append(CrashLog.QuitReason).Append('\n');
        return sb.ToString().TrimEnd('\n');
    }
}
