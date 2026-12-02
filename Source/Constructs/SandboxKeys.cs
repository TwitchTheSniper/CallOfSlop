namespace CallOfSlop;

/// <summary>
/// The player's binds as the Sandbox's text names them, and the one format of a look line: "Name: state - problem - F: action".
/// <see cref="Refresh"/> runs once a frame and only makes strings when a bind changed, so text built from these stays cached by
/// key: a caller that returns true from Refresh forgets its cached lines (Program.SandboxLookReset), and a cached HUD line
/// folds <see cref="Stamp"/> into its key. The defaults stand until the first Refresh (headless runs).
/// </summary>
public static class SandboxKeys
{
    public static string Use = "F", Fire = "LMB", Aim = "RMB", Reload = "R", Drop = "Delete", Menu = "Tab", Wheel = "Mouse 4";
    public static string Sprint = "Left Shift", FreeRoute = "Left Shift", JumpKey = "Space";

    /// <summary>The selector's keys.</summary>
    public static string SelMove = "M", SelCopy = "O", SelPaint = "P", SelWeld = "U", SelSave = ",", SelTool = ".", Switch = "K";
    /// <summary>The build stations' keys (the build bar).</summary>
    public static string BuildMirror = "M", BuildLine = "O", BuildReplace = "P", BuildGantry = "U", GantryKeys = "";
    /// <summary>The ground drill's Survey mode: depth (the build plane's keys) and a pit's benches or a ramp's width (the ghost turn's keys).</summary>
    public static string PlaneUp = "Page Up", PlaneDown = "Page Down", TurnUp = "Up", TurnDown = "Down", TurnLeft = "Left", TurnRight = "Right";

    /// <summary>Single keys, as the seat controls panel shows them (Game/GameSeatControls.cs).</summary>
    public static string KForward = "W", KBack = "S", KLeft = "A", KRight = "D", KCrouch = "Left Ctrl", KRollLeft = "Q", KRollRight = "E", KHook = "G", KEject = "L", KRadar = "MMB", KDampeners = "Z", KStability = "U", KMouseSteer = "M", KGear = "B", KReactor = "P", KThrusters = "I", KLights = "K";

    /// <summary>The key an input reader's key name stands for (ConstructParts.ReaderKeys).</summary>
    public static string ReaderKey(string name) => name switch
    {
        "fire" => Fire, "aim" => Aim, "reload" => Reload, "forward" => KForward, "back" => KBack, "left" => KLeft, "right" => KRight, "jump" => JumpKey, "sprint" => Sprint, _ => name,
    };

    /// <summary>The key lines a seat shows.</summary>
    public static string Drive = "", DriveStart = "", DriveShift = "", Fly = "", FlyPlane = "", FlyRotor = "", FlyRocket = "", FlyShip = "", FlyShipKeys = "", DampenersOff = "", DampenersHeld = "", StabilityOff = "", StabilityHeld = "", ThrustersOff = "", ReactorOff = "", MouseSteerOff = "", GearLower = "", GearRaise = "", Gunner = "", GunnerTurrets = "", GetOut = "";

    /// <summary>The pilot's key lines on a rail or in a dock, and an ejection seat's (ConstructCarrier.Hint).</summary>
    public static string EvaDock = "", EvaFly = "", PilotHook = "", PilotLaunch = "", PilotUndock = "", PilotEject = "", PilotOpenChute = "", PilotOpenGlider = "", PilotCut = "", PilotGlide = "";

    /// <summary>The physics gun's keys.</summary>
    public static string PhysGun = "";

    /// <summary>The welders', the configure tool's and the cargo box's lines (set every frame: made here, not there).</summary>
    public static string SocketWeld1 = "", SocketWeld2 = "", SocketWeld3 = "", PointWeld1 = "", PointWeld2 = "", PointWeld3 = "", ConfigHint = "", ConfigHintSelected = "", CargoDraw = "", CargoAim = "";

    /// <summary>A tool's main keys when nothing it aims at says more, for its screen (DrawToolCard).</summary>
    public static string PaintKeys = "", TrackKeys = "", TextureKeys = "", FuseKeys = "", MaterialKeys = "";

    /// <summary>The main keys of a tool whose own line is empty just now.</summary>
    public static string ToolIdle(ConstructTool tool) => tool switch
    {
        ConstructTool.Paint => PaintKeys,
        ConstructTool.Texture => TextureKeys,
        ConstructTool.Fuse => FuseKeys,
        ConstructTool.Material => MaterialKeys,
        ConstructTool.Tracks => TrackKeys,
        _ => "",
    };

    /// <summary>Bumped when a bind changes (for a cached line's key).</summary>
    public static int Stamp;

    private static readonly int[] Seen = new int[Keybinds.Total]; // (every binding, slot by slot: a key line names an action's first)
    private static bool _any;

    static SandboxKeys() => Compose(Keybinds.Defaults, named: false);

    /// <summary>A short name for a bind: the mouse buttons as LMB, RMB, MMB.</summary>
    private static string Short(int code) =>
        code == Keybinds.Mouse(Brutal.GlfwApi.GlfwMouseButton.Left) ? "LMB"
        : code == Keybinds.Mouse(Brutal.GlfwApi.GlfwMouseButton.Right) ? "RMB"
        : code == Keybinds.Mouse(Brutal.GlfwApi.GlfwMouseButton.Middle) ? "MMB"
        : Keybinds.Name(code);

    /// <summary>Reads the binds. True when one changed since the last call (the caller's cached text is stale).</summary>
    public static bool Refresh(int[] binds)
    {
        if (_any && binds.AsSpan().SequenceEqual(Seen))
            return false;
        _any = true;
        binds.AsSpan().CopyTo(Seen);
        Compose(binds, named: true);
        Stamp++;
        return true;
    }

    private static void Compose(int[] b, bool named)
    {
        string K(GameAction a) => named ? Short(Keybinds.First(b, a)) : a switch
        {
            GameAction.MoveForward => "W", GameAction.MoveBack => "S", GameAction.MoveLeft => "A", GameAction.MoveRight => "D", GameAction.Jump => "Space",
            GameAction.CrouchHold => "Left Ctrl", GameAction.Sprint or GameAction.FreeRouting => "Left Shift", GameAction.Interact => "F", GameAction.Fire => "LMB",
            GameAction.Aim => "RMB", GameAction.Reload => "R", GameAction.SandboxDrop => "Delete", GameAction.SandboxInventory => "Tab", GameAction.ToolWheel => "Mouse 4", GameAction.Weapon3 => "3",
            GameAction.BuildMirror => "M", GameAction.BuildLine => "O", GameAction.BuildReplace => "P", GameAction.BuildGantry => "U", GameAction.BuildPlaneUp => "Page Up", GameAction.BuildPlaneDown => "Page Down", GameAction.GantryOrbit => "Left Alt", GameAction.RotateUp => "Up", GameAction.RotateDown => "Down", GameAction.RotateLeft => "Left", GameAction.RotateRight => "Right",
            GameAction.SelectMove => "M", GameAction.SelectCopy => "O", GameAction.SelectPaint => "P", GameAction.SelectWeld => "U", GameAction.SelectSave => ",", GameAction.SelectTool => ".", GameAction.SeatRollLeft => "Q", GameAction.SeatRollRight => "E", GameAction.SnapSwitch => "K",
            GameAction.SeatHook => "G", GameAction.SeatEject => "L", GameAction.SeatRadar => "MMB", GameAction.SeatDampeners => "Z", GameAction.SeatStability => "U", GameAction.SeatMouseSteer => "M", GameAction.SeatGear => "B", GameAction.SeatReactor => "P", GameAction.SeatThrusters => "I", GameAction.SeatLights => "K", _ => "?",
        };
        Use = K(GameAction.Interact);
        Fire = K(GameAction.Fire);
        Aim = K(GameAction.Aim);
        Reload = K(GameAction.Reload);
        Drop = K(GameAction.SandboxDrop);
        Menu = K(GameAction.SandboxInventory);
        Wheel = K(GameAction.ToolWheel);
        Sprint = K(GameAction.Sprint);
        FreeRoute = K(GameAction.FreeRouting);
        JumpKey = K(GameAction.Jump);
        SelMove = K(GameAction.SelectMove);
        SelCopy = K(GameAction.SelectCopy);
        SelPaint = K(GameAction.SelectPaint);
        SelWeld = K(GameAction.SelectWeld);
        SelSave = K(GameAction.SelectSave);
        SelTool = K(GameAction.SelectTool);
        Switch = K(GameAction.SnapSwitch);
        GetOut = $"{Use}: get out";
        KForward = K(GameAction.MoveForward);
        KBack = K(GameAction.MoveBack);
        KLeft = K(GameAction.MoveLeft);
        KRight = K(GameAction.MoveRight);
        KCrouch = K(GameAction.CrouchHold);
        KRollLeft = K(GameAction.SeatRollLeft);
        KRollRight = K(GameAction.SeatRollRight);
        KHook = K(GameAction.SeatHook);
        KEject = K(GameAction.SeatEject);
        KRadar = K(GameAction.SeatRadar);
        KDampeners = K(GameAction.SeatDampeners);
        KStability = K(GameAction.SeatStability);
        KMouseSteer = K(GameAction.SeatMouseSteer);
        KGear = K(GameAction.SeatGear);
        KReactor = K(GameAction.SeatReactor);
        KThrusters = K(GameAction.SeatThrusters);
        KLights = K(GameAction.SeatLights);
        ThrustersOff = $"THRUSTERS SHUT DOWN: nothing burns - {KThrusters}: start them";
        ReactorOff = $"REACTOR SHUT DOWN: running on the batteries - {KReactor}: start it";
        BuildMirror = K(GameAction.BuildMirror);
        BuildLine = K(GameAction.BuildLine);
        BuildReplace = K(GameAction.BuildReplace);
        BuildGantry = K(GameAction.BuildGantry);
        PlaneUp = K(GameAction.BuildPlaneUp);
        PlaneDown = K(GameAction.BuildPlaneDown);
        TurnUp = K(GameAction.RotateUp);
        TurnDown = K(GameAction.RotateDown);
        TurnLeft = K(GameAction.RotateLeft);
        TurnRight = K(GameAction.RotateRight);
        GantryKeys = $"{K(GameAction.GantryOrbit)}: orbit, wheel: zoom, {K(GameAction.BuildPlaneUp)}/{K(GameAction.BuildPlaneDown)}: plane, {BuildGantry}: leave";
        var steer = $"{K(GameAction.MoveLeft)}/{K(GameAction.MoveRight)}: steer";
        var brake = $"{K(GameAction.Jump)}: brake";
        Drive = $"{K(GameAction.MoveForward)}/{K(GameAction.MoveBack)}: drive, {steer}, {brake}, {GetOut}";
        DriveStart = $"{K(GameAction.MoveForward)}: start, {K(GameAction.MoveBack)}: reverse, {steer}, {brake}, {GetOut}";
        DriveShift = $"{K(GameAction.MoveForward)}/{K(GameAction.MoveBack)}: drive, {steer}, {brake}, {Reload}: gear up, {Sprint}: gear down, {GetOut}";
        Fly = $"{K(GameAction.MoveForward)}/{K(GameAction.MoveBack)}: thrust, {K(GameAction.MoveLeft)}/{K(GameAction.MoveRight)}: turn, {K(GameAction.SeatRollLeft)}/{K(GameAction.SeatRollRight)}: roll, {Sprint}: up and hold, {K(GameAction.CrouchHold)}: down, {GetOut}";
        var pitch = $"{K(GameAction.MoveForward)}/{K(GameAction.MoveBack)}";
        var sides = $"{K(GameAction.MoveLeft)}/{K(GameAction.MoveRight)}";
        var seatRoll = $"{K(GameAction.SeatRollLeft)}/{K(GameAction.SeatRollRight)}";
        PilotHook = $"{K(GameAction.SeatHook)}: hook to the rail";
        PilotLaunch = $"{K(GameAction.SeatHook)}: launch";
        PilotUndock = $"{K(GameAction.SeatHook)}: undock";
        PilotEject = $"{K(GameAction.SeatEject)}: eject";
        EvaDock = $"{K(GameAction.SeatEject)}: detach and fly the MMU, {Use}: get out (it stays docked)";
        EvaFly = $"MMU: mouse turns and pitches, {K(GameAction.SeatRollLeft)}/{K(GameAction.SeatRollRight)}: roll, {K(GameAction.MoveForward)}/{K(GameAction.MoveBack)}: along the look, {K(GameAction.MoveLeft)}/{K(GameAction.MoveRight)}: across, {K(GameAction.Jump)}/{K(GameAction.CrouchHold)}: up/down, {K(GameAction.SeatDampeners)}: inertia dampeners, {K(GameAction.SeatEject)}: take it off";
        PilotOpenChute = $"{K(GameAction.Jump)}: parachute";
        PilotOpenGlider = $"{K(GameAction.Jump)}: glider";
        PilotCut = $"{K(GameAction.Jump)}: cut away";
        PilotGlide = $"{K(GameAction.MoveForward)}: dive, {K(GameAction.MoveBack)}: flare, {K(GameAction.MoveLeft)}/{K(GameAction.MoveRight)}: turn, {K(GameAction.Jump)}: cut away";
        var lift = $"{Sprint}/{K(GameAction.CrouchHold)}";
        FlyPlane = $"{pitch}: nose down, up, {sides}: roll, {seatRoll}: yaw, {lift}: throttle, {K(GameAction.Jump)}: brake, {GetOut}";
        FlyRotor = $"{pitch}: forward, back, {sides}: yaw, {seatRoll}: roll, {lift}: climb, descend, {GetOut}";
        FlyRocket = $"{pitch}: lean on, back, {sides}: lean left, right, {seatRoll}: spin, {lift}: throttle, {GetOut}";
        var damp = K(GameAction.SeatDampeners);
        var stab = K(GameAction.SeatStability);
        var mouseKey = K(GameAction.SeatMouseSteer);
        FlyShip = $"mouse: steer the nose, {pitch}: forward, back, {sides}: slide, {seatRoll}: roll, {lift}: up, down, {damp}: dampeners, {stab}: stability, {mouseKey}: let go of the mouse, {GetOut}";
        GearLower = $"Landing gear up - {K(GameAction.SeatGear)}: lower it";
        GearRaise = $"Landing gear down - {K(GameAction.SeatGear)}: raise it";
        FlyShipKeys = $"{pitch}: forward, back, {sides}: yaw, {seatRoll}: roll, {lift}: up, down, {damp}: dampeners, {stab}: stability, {mouseKey}: mouse steering, {GetOut}";
        MouseSteerOff = $"MOUSE STEERING OFF: the mouse looks round, the nose holds - {mouseKey}: take control";
        DampenersOff = $"DAMPENERS OFF: it coasts, the keys only burn - {damp}: on";
        DampenersHeld = $"DAMPENERS OFF, held on while the autopilot or an order flies it - {damp}: on";
        StabilityOff = $"STABILITY OFF: nothing holds its attitude, the turn keys only burn, the mouse looks round - {stab}: on";
        StabilityHeld = $"STABILITY OFF, held on while the autopilot or an order flies it - {stab}: on";
        Gunner = $"{Fire}: shoot, {GetOut}";
        GunnerTurrets = $"{Fire}: shoot, {Aim}: next turret, {GetOut}";
        const string spin = "mouse or wheel: spin (Shift: free, Ctrl: 5 deg)";
        var back = $"{Aim}: back, Esc: cancel";
        SocketWeld1 = $"Socket attach 1/3: {Fire} a socket on the piece to move, up to {SocketWeld.PullReach:0} m away, {Sprint}: point attach, {Aim}: break the seam lit, {Sprint}+{Aim}: take the part off";
        SocketWeld2 = $"Socket attach 2/3: {Fire} a socket or flat face, {back}";
        SocketWeld3 = $"Socket attach 3/3: {spin}, {Reload}: next facing, {Fire}: attach, {back}";
        PointWeld1 = $"Point attach 1/3 ({Sprint} held): {Fire} a point on the piece to move, up to {SocketWeld.PullReach:0} m away, {Sprint}+{Aim}: take the part off";
        PointWeld2 = $"Point attach 2/3: {Fire} a point on the construct, {back}";
        PointWeld3 = $"Point attach 3/3: {spin}, {Reload}: flip, {Fire}: attach, {back}";
        ConfigHint = $"Shift+{Fire}: select more of a kind";
        ConfigHintSelected = $"Shift+{Fire}: select more, {Aim}: clear";
        CargoDraw = $"Hold {Fire} and drag, corner to corner";
        CargoAim = $"Aim at the construct the volume is on, {Reload}: cancel";
        PaintKeys = $"{Fire}: paint, {Aim}: pick a colour";
        TrackKeys = $"{Fire}: wheels in turn round the loop";
        TextureKeys = $"{Fire}: paint the texture, {Aim}: pick a part's texture, {Reload}: textures";
        MaterialKeys = $"{Fire}: remake the part in the material, {Aim}: pick a part's material, {Reload}: materials";
        FuseKeys = $"{Fire}: fuse the selection or the piece aimed at into one unit, {Aim}: un-fuse it";
        PhysGun = $"hold {Fire}: grab, wheel: distance, {Use} + mouse: turn (Shift: snap), {Aim}: freeze, {Reload} {Reload}: unfreeze yours";
    }

    /// <summary>"F: take it": a key and what it does.</summary>
    public static string Do(string key, string what) => $"{key}: {what}";

    /// <summary>The look line: "Name: state - problem - action"; a null or empty piece is left out.</summary>
    public static string Line(string name, string? state = null, string? problem = null, string? action = null) =>
        name + (string.IsNullOrEmpty(state) ? "" : ": " + state) + (string.IsNullOrEmpty(problem) ? "" : " - " + problem) + (string.IsNullOrEmpty(action) ? "" : " - " + action);

    /// <summary>State words joined with commas; a null or empty one is left out.</summary>
    public static string Join(params string?[] words) => string.Join(", ", words.Where(w => !string.IsNullOrEmpty(w)));
}
