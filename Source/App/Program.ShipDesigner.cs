using Brutal.ImGuiApi;

namespace CallOfSlop;

/// <summary>
/// Main menu > SHIP DESIGNER from the command line (a dev's check of the screen): <c>--ship-designer [hull|pieces|interior|plan|slice]</c>
/// (or <c>--weapon-designer [FILE]</c>, the Weapon Designer, with the steps <c>wstep N</c> and <c>wdesign FILE</c>)
/// opens it at start in that mode; <c>--sd-shot N</c> also writes a picture after N frames (smoke_shipdesigner.bmp in the log
/// folder) and quits. Neither writes the kept design (shipdesign.json).
/// </summary>
public static unsafe partial class Program
{
    private static int _sdShotIn = -1;
    private static bool _sdOpenAtStart;
    private static string? _sdStartMode;

    private static bool _wdOpenAtStart;
    private static string? _wdStartFile;

    private static void ShipDesignerArgs(string[] args)
    {
        // --weapon-designer [FILE]: the Weapon Designer at start (a design file to open in it), driven by the same --sd-do steps.
        var wi = Array.FindIndex(args, a => a.Equals("--weapon-designer", StringComparison.OrdinalIgnoreCase));
        if (wi >= 0)
        {
            _wdOpenAtStart = true;
            if (wi + 1 < args.Length && !args[wi + 1].StartsWith("--", StringComparison.Ordinal))
                _wdStartFile = args[wi + 1];
        }
        var i = Array.FindIndex(args, a => a.Equals("--ship-designer", StringComparison.OrdinalIgnoreCase));
        if (i < 0)
        {
            ShipDesignerScript(args); // (--sd-do alone drives the main menu: its "page" step)
            return;
        }
        _sdOpenAtStart = true;
        ShipDesignStore.ReadOnly = true;
        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            _sdStartMode = args[i + 1].ToLowerInvariant();
        ShipDesignerScript(args);
    }

    private static void ShipDesignerScript(string[] args)
    {
        var s = Array.FindIndex(args, a => a.Equals("--sd-shot", StringComparison.OrdinalIgnoreCase));
        if (s >= 0 && s + 1 < args.Length && int.TryParse(args[s + 1], out var n))
            _sdShotIn = n;
        var d = Array.FindIndex(args, a => a.Equals("--sd-do", StringComparison.OrdinalIgnoreCase));
        if (d >= 0 && d + 1 < args.Length)
            foreach (var step in args[d + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                _sdSteps.Enqueue(step);
    }

    // --sd-do "wait N; mode NAME; deck N; pick KIND ID; handles; mv X Y; dn; up; rdn; rup; mdn; mup; m4dn; m4up; wheel N; key NAME; ctrl NAME; cam X Y Z X Y Z; cutaway [YAW PITCH|off]; design FILE|NAME; service [off]; shot NAME; quit": the headless mouse and keys, a step a frame.
    private static readonly Queue<string> _sdSteps = new();

    /// <summary>A scripted Ship Designer run (--sd-shot or --sd-do): a tool run, no crash box (CrashLog.ShowDialog).</summary>
    private static bool ShipDesignerToolRun => _sdShotIn >= 0 || _sdSteps.Count > 0;
    private static int _sdWait;
    private static string? _sdRelease;

    private static void ShipDesignerStep()
    {
        if (_sdWait > 0)
        {
            _sdWait--;
            return;
        }
        string? step = null;
        if (_sdRelease != null)
            (step, _sdRelease) = (_sdRelease, null);
        else if (!_sdSteps.TryDequeue(out step))
            return;
        var w = step.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var io = Brutal.ImGuiApi.ImGui.GetIO();
        float F(int i) => float.Parse(w[i], System.Globalization.CultureInfo.InvariantCulture);
        switch (w[0])
        {
            case "wait": _sdWait = (int)F(1); break;
            case "mv":
                Ui.ToolMouse = true; // (the run owns the mouse from its first move: a real cursor outside a focused window undid them, as --window-shot found)
                io.AddMousePosEvent(F(1), F(2));
                break;
            case "dn": io.AddMouseButtonEvent(0, true); break;
            case "up": io.AddMouseButtonEvent(0, false); break;
            case "rdn": io.AddMouseButtonEvent(1, true); break;
            case "rup": io.AddMouseButtonEvent(1, false); break;
            case "mdn": io.AddMouseButtonEvent(2, true); break;
            case "mup": io.AddMouseButtonEvent(2, false); break;
            case "m4dn": io.AddMouseButtonEvent(3, true); break;
            case "m4up": io.AddMouseButtonEvent(3, false); break;
            case "wheel": io.AddMouseWheelEvent(0, F(1)); break;
            case "key" or "ctrl":
                var k = Enum.Parse<Brutal.ImGuiApi.ImGuiKey>(w[1], true);
                if (w[0] == "ctrl")
                {
                    io.AddKeyEvent(Brutal.ImGuiApi.ImGuiKey.LeftCtrl, true);
                    io.AddKeyEvent(Brutal.ImGuiApi.ImGuiKey.Mod_Ctrl, true); // (io.KeyCtrl reads the modifier, not the key)
                }
                io.AddKeyEvent(k, true);
                _sdRelease = "__release " + w[1] + (w[0] == "ctrl" ? " ctrl" : "");
                break;
            case "__release":
                io.AddKeyEvent(Enum.Parse<Brutal.ImGuiApi.ImGuiKey>(w[1], true), false);
                if (w.Length > 2)
                {
                    io.AddKeyEvent(Brutal.ImGuiApi.ImGuiKey.LeftCtrl, false);
                    io.AddKeyEvent(Brutal.ImGuiApi.ImGuiKey.Mod_Ctrl, false);
                }
                break;
            case "shot":
                _shotFull = true;
                SaveScreenshot("sd_" + w[1]);
                break;
            case "design": Ui.ShipDesignerTestLoad(step[7..].Trim()); break; // a design file (path or a shipped name), as Load does
            case "cmd": Ui.ShipDesignerTestCmd(step[4..]); break; // a designer command's JSON (no ';' in it)
            case "mode": Ui.ShipDesignerMode(w[1]); break; // a tab: hull, pieces, interior, plan, slice
            case "deck": Ui.ShipDesignerTestDeck((int)F(1)); break; // the deck shown (Interior, Plan), from 0
            case "cutaway": Ui.ShipDesignerTestCutaway(w.Length < 2 || w[1] != "off", w.Length > 2 ? F(1) : null, w.Length > 2 ? F(2) : null); break; // Plan's cutaway view (turned and tilted, degrees), or Top
            case "room": Ui.ShipDesignerTestRoom(w.Length > 1 ? (int)F(1) : 0); break; // Room view on that room id (0: out)
            case "cam": Ui.ShipDesignerTestCam(new(F(1), F(2), F(3)), new(F(4), F(5), F(6))); break; // the view from X Y Z at X Y Z
            case "pick": Ui.ShipDesignerTestPick(w[1], (int)F(2)); break; // pick a piece, room, ... by id, as a click does
            case "handles": Ui.ShipDesignerTestHandles(); break; // print the picked piece's tool handles' screen points (UiShipDesignerPieceTools.cs)
            case "wstep": Ui.WeaponDesignerTestStep((int)F(1)); break; // the Weapon Designer's step tab, from 0 (Mount, Gun, Works, Armour)
            case "wdesign": Ui.WeaponDesignerTestLoad(step[8..].Trim()); break; // a Weapon Designer design file
            case "wview" when w.Length > 2 && float.TryParse(w[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _):
                Ui.WeaponDesignerTestView(F(1), F(2)); break; // the Weapon Designer's picture turned from the usual side (yaw, pitch deg)
            case "wview": Ui.WeaponDesignerTestView(w.Length > 1 ? w[1] : "frame"); break; // the Weapon Designer's view: frame, top, cut or uncut
            case "wraise": WeaponPreview.Raised = F(1) > 0.5f; break; // the Weapon Designer's Raise (a pop-out launcher's box up on its piston)
            case "wpose": Ui.WeaponDesignerTestPose(F(1), w.Length > 2 ? F(2) : float.NaN); break; // the Weapon Designer's elevation preview (deg) and Swing at a turn (deg)
            case "page": Ui.TestMenuPage(w[1], _settings, AudioSystem); break; // a main menu page or screen (main, single, multi, settings, designers, music, appearance, maps) or a designer by id (UiBack.cs)
            case "bstart": Ui.BuildingDesignerTestStart(step[7..].Trim()); break; // the Building Designer on a start, by name (nothing written)
            case "bstorey": Ui.BuildingDesignerTestStorey((int)F(1)); break; // the storey drawn on, from 0 (the lowest)
            case "btool": Ui.BuildingDesignerTestTool(step[5..].Trim()); break; // select, room, solid, opening [KIND], stair, ladder, ring
            case "bcut": Ui.BuildingDesignerTestCut(w[1]); break; // the cutaway: on, off, auto
            case "bpick": Ui.BuildingDesignerTestPick(w[1], (int)F(2)); break; // pick a room, wall, solid, door or riser by id
            case "bview": Ui.BuildingDesignerTestView(F(1), F(2), F(3), w.Length > 6 ? new System.Numerics.Vector3(F(4), F(5), F(6)) : null); break; // the view's turn, tilt (radians) and distance, round the building's middle or a point X Y Z
            case "quit": QuitBecause("the Ship Designer tool run's quit step"); break;
        }
    }

    private static void ShipDesignerShotFrame()
    {
        if (_wdOpenAtStart && _session == null)
        {
            _wdOpenAtStart = false;
            Ui.OpenWeaponDesigner();
            if (_wdStartFile != null)
                Ui.WeaponDesignerTestLoad(_wdStartFile);
        }
        if (_sdOpenAtStart && _session == null)
        {
            _sdOpenAtStart = false;
            Ui.OpenShipDesigner();
            if (_sdStartMode != null)
                Ui.ShipDesignerMode(_sdStartMode);
        }
        ShipDesignerStep();
        if (_sdShotIn < 0)
            return;
        if (_sdShotIn-- == 0)
        {
            _shotFull = true;
            SaveScreenshot("shipdesigner");
            QuitBecause("the Ship Designer tool run finished");
        }
    }
}
