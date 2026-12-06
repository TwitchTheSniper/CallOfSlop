using System.Globalization;
using System.Text.Json.Nodes;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// Launchers in the Weapon Designer (fixed mounts briefs L0-L3, 2026-12-06). Brief L1: a launcher is sized by its missile. A box takes cells
/// across and rows up, a well columns across and cells along each, a pylon stations side by side; the racks, the box or well, its doors or
/// hatches and the plug follow the missile's diameter and length (Sean: nothing asks for S, M or L). The shipped Missile Box and Missile
/// Cells keep their catalogue parts wherever a design is their shape with a missile their racks take, so their blueprints stay the same;
/// anything else is made of launcher pieces made to the missile (LauncherPieces.cs, LauncherPieceParts.cs).
/// </summary>
public sealed partial class WeaponDesign
{
    /// <summary>Box front styles (Armour): a flap over each cell (the shipped box's), two leaves a row, a roller door a row, an open front.</summary>
    public static readonly string[] BoxDoorNames = ["flaps", "leaves", "roller", "open"];
    public static readonly string[] BoxDoorWords = ["A flap a cell", "Two leaves", "Roller door", "Open front"];
    /// <summary>Well hatch styles (Armour): a lid over each cell (the shipped well's), one sliding cover.</summary>
    public static readonly string[] HatchNames = ["lids", "slide"];
    public static readonly string[] HatchWords = ["A lid a cell", "Sliding cover"];

    /// <summary>The most a launcher's grid holds each way (a rack's MaxSide along a well's column), a pylon's stations, missiles on a magazine rack.</summary>
    public const int BoxAcrossMost = 8, BoxUpMost = 4, CellsAcrossMost = 6, CellsAlongMost = 8, PylonStationsMost = 8, MagazineRackMost = 8;
    public const int PlateLeastMm = 10, PlateMostMm = 120, PlateDefaultMm = 40;

    public int Across = 3, Up = 2; // a box's cells across and rows up; a well's columns across and cells along each (0: the kind's own default)
    public int Doors; // the box's front (BoxDoorNames) or the well's hatches (HatchNames)
    public int PlateMm = PlateDefaultMm; // the box's or well's plate
    public int RiseCm = RiseDefaultCm; // a pop-out box's floor over the hull when raised (brief L2)
    public bool Stow = true; // a pop-out box goes down again when its fire signal ends (else it stays up, latched)

    /// <summary>A pop-out box's rise over the hull: its floor clears the plug's face by this much when raised (cm).</summary>
    public const int RiseLeastCm = 5, RiseMostCm = 100, RiseDefaultCm = 10;

    /// <summary>Is the launcher a box (the box itself, a pop-out's or a turret's): its grid, doors and plate are a box's.</summary>
    public bool BoxLike => Launcher is "Box" or "Popout" or "Turret";

    /// <summary>A kind's own grid: the shipped box's 3 by 2, the shipped well's 2 columns of 2.</summary>
    public static (int Across, int Up) LauncherGrid(string kind) => kind switch { "Cells" => (2, 2), "Turret" => (2, 2), "Popout" => (3, 1), _ => (3, 2) };

    /// <summary>The most a launcher kind's grid takes each way.</summary>
    public static (int Across, int Up) LauncherGridMost(string kind) => kind == "Cells" ? (CellsAcrossMost, CellsAlongMost) : (BoxAcrossMost, BoxUpMost);

    /// <summary>Its stations on the launcher: a salvo.</summary>
    public int Salvo => Launcher == "Pylon" ? Count : Across * Up;

    /// <summary>Missiles in the hoist's two magazine racks (none on a pylon or without a hoist).</summary>
    public int Reloads => Launcher is "Box" or "Cells" or "Turret" && Hoist ? 2 * Magazine : 0;

    // ---- the missile's measures --------------------------------------------------------------------------------------------------

    /// <summary>A missile's measures as a launcher takes it (mm): across, a station's pitch (its diameter and 3 cm), a rack's length, half its length either side of its lug, a rack's top socket to its middle; its mass (kg).</summary>
    public readonly record struct MissileSize(int DiaMm, int PitchMm, int RackMm, int HalfMm, int HangMm, float Kg);

    /// <summary>The missile's measures, from its part (made from its key the first time: the game thread), or null when it doesn't read.</summary>
    public MissileSize? MissileMeasure()
    {
        if (OrdnanceDesign.Parse(Missile, out _) is not { } od || ConstructParts.Find(Missile) is not { } d)
            return null;
        var dia = od.DiameterCm * 10;
        var half = (int)MathF.Ceiling(MathF.Max(MathF.Abs(d.BoundsMin.Z), MathF.Abs(d.BoundsMax.Z)) * 1000);
        var pitch = dia + 30;
        var rack = (int)(MathF.Ceiling((2 * half + 250) / 10f) * 10);
        var sc = MathF.Max(0.4f, pitch / 250f);
        var hang = (int)MathF.Round((0.12f * sc + 0.05f) * 1000) + dia / 2;
        return new MissileSize(dia, pitch, rack, half, hang, d.Mass);
    }

    /// <summary>Does the shipped battery's catalogue build take this design: its kind's own grid and look, and a missile its 28 cm by 2.4 m racks take?</summary>
    public bool CatalogueLauncher(in MissileSize m) => Launcher switch
    {
        "Box" => Across == 3 && Up == 2 && Doors == 0 && PlateMm == PlateDefaultMm && Vents && m.DiaMm <= 250 && m.HalfMm <= 1200 && Magazine <= MissileModuleParts.MagazineMost,
        "Cells" => Across == 2 && Up == 2 && Doors == 0 && PlateMm == PlateDefaultMm && m.DiaMm <= 250 && m.HalfMm <= 1200 && Magazine <= MissileModuleParts.MagazineMost,
        "Pylon" => m.DiaMm <= 250 && m.HalfMm <= 1200 && Count <= PylonMost,
        _ => false, // (a pop-out or a turret is always made to its missile)
    };

    // ---- the pieces ------------------------------------------------------------------------------------------------------------

    private LaunchBoxSpec BoxSpec(in MissileSize m) => new(Across, Up, m.PitchMm, m.RackMm, m.HangMm, m.DiaMm / 2, PlateMm, Doors, (Vents ? 1 : 0) | (Hoist && Launcher == "Box" ? 2 : 0)); // (a neck only on a box on the plug: a pop-out rides a piston, a turret's hoist is on its trunk)

    // ---- the pop-out ------------------------------------------------------------------------------------------------------------

    /// <summary>The pistons a pop-out takes, the least first: name, stroke and closed length (mm), force (N) (their part files).</summary>
    private static readonly (string Name, int StrokeMm, int ClosedMm, float Force)[] Pistons =
    [
        ("Piston 3x3 Long", 2000, 750, 60000),
        ("Piston Medium 4 m", 4000, 2000, 300000),
    ];

    /// <summary>How far the pop-out's piston pushes the box (mm): the box's height out of its stowed place under the face, and its rise over the hull.</summary>
    private int RiseMm(in MissileSize m) => (int)Math.Round(LauncherPieceParts.Shape(BoxSpec(m)).H * 1000) + (int)Math.Round(LauncherPieceParts.PopStow * 1000) + RiseCm * 10;

    /// <summary>The box's weight with its missiles and doors (kg), as built.</summary>
    private float PopKg(in MissileSize m)
    {
        var s = BoxSpec(m);
        var kg = ConstructParts.Find(LauncherPieces.BoxKey(s))?.Mass ?? 0;
        if (Doors != 3 && ConstructParts.Find(LauncherPieces.DoorKey(LauncherPieceParts.BoxDoor(s))) is { } dd)
            kg += dd.Mass * LauncherPieceParts.DoorSockets(s, LauncherPieceParts.Shape(s)).Count();
        return kg + Salvo * m.Kg + Up * 30;
    }

    /// <summary>The piston that lifts the box (-1: none does): the least whose stroke takes the rise and whose force holds the box at one and a half g.</summary>
    private int PopPiston(in MissileSize m)
    {
        var rise = RiseMm(m);
        var kg = PopKg(m);
        for (var i = 0; i < Pistons.Length; i++)
            if (Pistons[i].StrokeMm >= rise && Pistons[i].Force >= kg * 9.81f * 1.5f)
                return i;
        return -1;
    }

    private LaunchPopSpec PopSpec(in MissileSize m, int plugW, int plugL)
    {
        var b = LauncherPieceParts.Shape(BoxSpec(m));
        var pi = Math.Max(0, PopPiston(m));
        return new LaunchPopSpec((int)Math.Round(b.Hx * 1000), (int)Math.Round(b.Hz * 1000), (int)Math.Round(b.H * 1000), Pistons[pi].ClosedMm, PlateMm, plugW * 500 - 100, plugL * 500 - 100, Stow ? 0 : 1);
    }

    // ---- the turret -------------------------------------------------------------------------------------------------------------

    /// <summary>A turreted launcher (brief L2): the box on a turret's ring and pivot, trained and elevated as a gun turret is.</summary>
    public bool LaunchTurret => Mount == WeaponMount.Launcher && Launcher == "Turret";

    /// <summary>A turreted launcher's lowest and highest angle by default (deg): level to sixty degrees up.</summary>
    public const int TurretElevMin = 0, TurretElevMax = 60;

    /// <summary>The box as the turret's "gun" (WeaponDesign.Fit.cs): its width, height and ends from its base socket, its weight with its missiles.</summary>
    private GunBody LaunchBody()
    {
        if (MissileMeasure() is not { } m)
            return new GunBody(0.7f, 0.6f, -1.3f, 1.3f, -1.3f, 600, 0.05f, 0);
        var b = LauncherPieceParts.Shape(BoxSpec(m));
        return new GunBody((float)(2 * b.Hx), (float)b.H, (float)-b.Hz, (float)b.Hz, (float)-b.Hz, PopKg(m), 0.05f, 0);
    }

    /// <summary>What a turreted launcher's fit is worked out from, past the turret's own numbers (the box's measures).</summary>
    private string LaunchFitKey => LaunchTurret ? $"{Missile}|{Across}x{Up}|{PlateMm}|{Vents}|{Hoist}{Magazine}" : "";

    /// <summary>A well's column pitch (mm): its spine, a rack's depth to the missile's far side, and room for the hatch's hinge bar.</summary>
    private static int ColMm(in MissileSize m) => m.HangMm + m.DiaMm / 2 + 100 + (int)(LauncherPieceParts.SpineT * 1000);

    /// <summary>The room under a well's cells for the hoist and its magazine racks (mm): the shipped well's 1.6 m, grown with the missile's rack.</summary>
    private int ZoneMm(in MissileSize m) => Hoist ? Math.Max(1600, HoistArm(m) + Magazine * m.PitchMm / 2 + 150) : 150;

    /// <summary>The most missiles on each of the hoist's magazine racks: they stack up its side, so a rack's half height stays inside its arm (0.9 m) above the floor or under the plate.</summary>
    public int MagazineFor(in MissileSize m) => Math.Clamp(2 * (HoistArm(m) - 50) / m.PitchMm, 0, MagazineRackMost);

    /// <summary>The hoist that lifts this missile: the S up to its 400 kg, the L up to its 3000 kg (their part files' "serves").</summary>
    public static string HoistFor(in MissileSize m) => m.Kg <= HoistSKg ? "Reload Hoist S" : "Reload Hoist L";

    private const float HoistSKg = 400, HoistLKg = 3000;

    /// <summary>The hoist's magazine sockets, in mm: the S's 0.4 m out either side 0.9 m along it from its back, the L's 0.7 m and 1.7 m (their part files).</summary>
    private static int HoistSide(in MissileSize m) => m.Kg <= HoistSKg ? 400 : 700;

    private static int HoistArm(in MissileSize m) => m.Kg <= HoistSKg ? 900 : 1700;

    private LaunchWellSpec WellSpec(in MissileSize m, int plugW, int plugL)
    {
        var minHx = Hoist ? HoistSide(m) + m.HangMm + m.DiaMm / 2 + 40 : 0;
        var minHz = Hoist ? m.RackMm / 2 + 50 : 0; // (the magazine racks lie along z, centred on the hoist)
        return new LaunchWellSpec(Across, Up, m.PitchMm, ColMm(m), 2 * m.HalfMm, m.HangMm, m.DiaMm / 2, PlateMm, Doors, plugW * 500 - 100, plugL * 500 - 100, ZoneMm(m), minHx, minHz, Hoist ? 2 : 0);
    }

    /// <summary>The plug a launcher stands on (cells across and along): the smallest whole-metre square plug its box, well or rack takes, at least the shipped one's when a hoist hangs under it.</summary>
    public (int W, int L) LaunchPlug()
    {
        if (MissileMeasure() is not { } m)
            return Launcher switch { "Cells" => (3, 3), "Pylon" => (1, 3), "Turret" => (3, 3), _ => (2, 3) };
        if (CatalogueLauncher(m) && Launcher != "Pylon")
            return Launcher == "Cells" ? (3, 3) : (2, 3);
        if (Launcher == "Turret")
            return (Fit().D, Fit().D); // (a round plug: the least its ring and the box's swing take)
        int w, l;
        switch (Launcher)
        {
            case "Pylon":
                w = (int)Math.Ceiling((Count * m.PitchMm + 100) / 1000.0);
                l = (int)Math.Ceiling((m.RackMm + 100) / 1000.0);
                if (CatalogueLauncher(m) && Count <= PylonMost)
                    (w, l) = (1, 3);
                break;
            case "Popout":
            {
                var pw = LauncherPieceParts.Shape(PopSpec(m, 60, 60));
                var t = PlateMm / 1000.0;
                w = (int)Math.Ceiling(2 * (pw.InX + t) + 0.21);
                l = (int)Math.Ceiling(2 * (pw.InZ + t) + 0.21);
                break;
            }
            case "Cells":
            {
                var s = WellSpec(m, 60, 60); // (its well with no flange to fit; then the plug round it)
                var shape = LauncherPieceParts.Shape(s);
                w = (int)Math.Ceiling(2 * shape.Hx + 0.21);
                l = (int)Math.Ceiling(2 * shape.Hz + 0.21);
                break;
            }
            default:
            {
                var b = LauncherPieceParts.Shape(BoxSpec(m));
                w = (int)Math.Ceiling(2 * b.Hx + 0.1);
                l = (int)Math.Ceiling(2 * b.Hz + 0.1);
                if (Hoist) // (the magazine racks hang off the hoist's sides under the plate)
                    w = Math.Max(w, (int)Math.Ceiling((2 * (HoistSide(m) + m.HangMm + m.DiaMm / 2) + 60) / 1000.0));
                break;
            }
        }
        w = Math.Max(1, w);
        return (w, Math.Max(w, l));
    }

    /// <summary>The socket style a launcher needs: Opening where anything hangs under the plate (a well, a hoist, the shipped box's neck), else Proud.</summary>
    private string LaunchStyle()
    {
        if (Launcher is "Cells" or "Popout" or "Turret")
            return "Opening";
        if (Launcher == "Pylon")
            return "Proud";
        return Hoist || MissileMeasure() is not { } m || CatalogueLauncher(m) ? "Opening" : "Proud";
    }

    /// <summary>A square plug's part: the catalogue's for its six sizes, else one pressed to size on a Plate die (sized module sockets, PR #1085).</summary>
    public static string SquarePlug(int w, int l) => w <= 3 && l <= 3
        ? $"Module Plug {w}x{l}"
        : $"{Pressed.Prefix}plate.modplug plate {w * 100}x10x{l * 100} steel)";

    /// <summary>The plug's socket in its top's middle: a cell's middle where the plug has one there, else "tc" (a big pressed plug has no small cell sockets).</summary>
    private static string PlugCentre(int w, int l)
    {
        var cell = ModuleSocketParts.CentreTop(w, l);
        return ConstructParts.Find(SquarePlug(w, l)) is { } d && Array.Exists(d.Sockets, s => s.Name == cell) ? cell : "tc";
    }

    /// <summary>A square socket's part, as <see cref="SquarePlug"/>: the catalogue's, else one pressed to size.</summary>
    public static string SquareSocket(int w, int l) => w <= 3 && l <= 3
        ? $"Module Socket {w}x{l}"
        : $"{Pressed.Prefix}plate.modsocket plate {w * 100}x10x{l * 100} steel)";

    // ---- refusals, words, numbers ------------------------------------------------------------------------------------------------

    /// <summary>Why a launcher can't be built (null: it can).</summary>
    private string? LauncherRefusal()
    {
        if (Array.IndexOf(Launchers, Launcher) < 0)
            return $"a launcher is a {string.Join(", ", Launchers)}";
        if (OrdnanceDesign.Parse(Missile, out var bad) is not { } od)
            return $"its missile doesn't read: {bad}";
        if (od.Kind != OrdKind.Missile)
            return "its racks take missiles, not bombs";
        if (MissileMeasure() is not { } m)
            return "its missile's part can't be made";
        if (Launcher == "Pylon" && (Count < 1 || Count > PylonStationsMost))
            return $"a pylon's rack has 1 to {PylonStationsMost} stations";
        if (Launcher != "Pylon")
        {
            var (aw, uw) = LauncherGridMost(Launcher);
            if (Across < 1 || Across > aw || Up < 1 || Up > uw)
                return Launcher == "Cells" ? $"a well has 1 to {aw} columns of 1 to {uw} cells" : $"a box has 1 to {aw} cells across in 1 to {uw} rows";
            if (Magazine < 0 || Magazine > MagazineRackMost)
                return $"a magazine rack holds 0 to {MagazineRackMost} missiles";
            if (Hoist && Launcher == "Popout")
                return "a pop-out box has no Reload Hoist: it rides its piston up out of the well; reload it by hand or leave the hoist off";
            if (Launcher == "Popout" && (RiseCm < RiseLeastCm || RiseCm > RiseMostCm))
                return $"a pop-out box rises {RiseLeastCm} to {RiseMostCm} cm over the hull";
            if (Launcher == "Turret" && Doors != 3)
                return "a turreted box has an open front: doors can't swing on a turret's pivot";
            if (Launcher == "Turret" && Hoist)
                return "a turreted box is reloaded by hand: a Turret Ring's well has no room for a Reload Hoist's magazine racks round its trunk; leave the hoist off";
            if (Launcher == "Turret" && (Pivot is not (PivotKind.Cradle or PivotKind.Fixed) || House != HouseStyle.None || TurretGuns != 1 || Loader || Ready || SpacingCm != 0))
                return "a turreted box stands on a trunnion cradle or a fixed-elevation mount, with no gunhouse and no gun works";
            if (Launcher == "Turret" && PivotBand(Pivot) is var band && (ElevMin < band.MinLo || ElevMin > band.MinHi || Pivot != PivotKind.Fixed && (ElevMax < band.MaxLo || ElevMax > band.MaxHi)))
                return Pivot == PivotKind.Fixed ? $"a fixed mount holds the box at {band.MinLo} to {band.MinHi} deg"
                    : $"a trunnion cradle lifts the box from {band.MinLo} to {band.MinHi} deg at the lowest and {band.MaxLo} to {band.MaxHi} deg at the highest";
            if (Launcher == "Turret" && Fit().Why is { } tw)
                return tw;
            if (Launcher == "Popout" && Doors != 3)
                return "a pop-out box has an open front: stowed, the well covers it, and doors can't swing on a piston";
            if (Launcher == "Popout" && PopPiston(m) < 0)
                return $"no piston lifts this box: it rises {RiseMm(m) / 1000f:0.0#} m and weighs {PopKg(m):0} kg, and the biggest, a {Pistons[^1].Name}, pushes out {Pistons[^1].StrokeMm / 1000} m and holds {Pistons[^1].Force / 1000 / 9.81f / 1.5f:0.#} t: fewer rows, a lower rise or a smaller missile";
            if (Hoist && (Launcher == "Cells" ? Across : Up) > CHoist.MaxTargets)
                return $"a Reload Hoist loads {CHoist.MaxTargets} racks at most: {(Launcher == "Cells" ? "columns" : "rows")} past {CHoist.MaxTargets} go without one";
            if (Hoist && m.Kg > HoistLKg)
                return $"a {m.Kg:0} kg missile is past what a Reload Hoist L lifts ({HoistLKg:0} kg): leave the hoist off";
            if (Hoist && Magazine > MagazineFor(m))
                return $"the hoist's magazine racks stack up its side: {MagazineFor(m)} of these missiles on each at most";
            if (Doors < 0 || Doors >= (Launcher == "Cells" ? HatchNames.Length : BoxDoorNames.Length))
                return "its doors are one of the designer's styles";
            if (PlateMm < PlateLeastMm || PlateMm > PlateMostMm)
                return $"its plate is {PlateLeastMm} to {PlateMostMm} mm";
        }
        if (ModularRack.Refusal(RackLayout.Grid, 1, Launcher == "Pylon" ? Count : Launcher == "Cells" ? Up : Across, m.RackMm, m.PitchMm) is { } rw)
            return $"its racks: {rw}";
        var (w, l) = LaunchPlug();
        if (l > ModuleSocketTable.MostSide)
            return $"its missile ({od.DiameterCm} cm across, {2 * m.HalfMm / 1000f:0.0#} m long) wants a {w}x{l} plug: the biggest module socket is {ModuleSocketTable.MostSide}x{ModuleSocketTable.MostSide} m";
        return null;
    }

    /// <summary>What a launcher is, for <see cref="About"/>. A launcher has no gun, so this reads nothing of <see cref="Gun"/> (brief L0: a kept launcher's file writes none).</summary>
    private string LauncherAbout()
    {
        var what = OrdnanceDesign.Parse(Missile, out _) is { } od && Missile != ShippedMissile ? $"{od.DiameterCm} cm missiles of the player's design" : "radar-guided missiles";
        var m = MissileMeasure();
        if (m is { } ms && CatalogueLauncher(ms) && Launcher != "Pylon" || m == null)
        {
            var mag = Hoist && Launcher != "Pylon" ? $", with a Reload Hoist and two magazine racks of {MissileModuleParts.MagazineMost} ({Magazine} on each) under the plate that load it again" : ", no reloads";
            return Launcher switch
            {
                "Cells" => $"A 3x3 vertical-launch missile battery designed at a Weapon Designer Console: four {what} standing nose up in a deep well behind a hatch each, fired as a salvo by the plug's Data 1{mag}",
                "Pylon" => $"A 1x3 pylon designed at a Weapon Designer Console: an open rack of {Count} {what} hanging off the plug's face, fired as a salvo by the plug's Data 1; reload it by hand",
                _ => $"A 2x3 missile battery designed at a Weapon Designer Console: six {what} in an armoured box proud of the hull, two racks of three behind a door each, fired as a salvo by the plug's Data 1{mag}",
            };
        }
        var (w, l) = LaunchPlug();
        var reload = Hoist && Launcher != "Pylon" ? $", with a Reload Hoist and two magazine racks of {Magazine} under the plate that load it again" : ", no reloads";
        return Launcher switch
        {
            "Cells" => $"A {w}x{l} vertical-launch missile battery designed at a Weapon Designer Console: {Salvo} {what} standing nose up in {Across} column{(Across == 1 ? "" : "s")} of {Up} in a deep well under {(Doors == 1 ? "a sliding cover" : "a hatch each")}, {PlateMm} mm plate, fired as a salvo by the plug's Data 1{reload}",
            "Pylon" => $"A {w}x{l} pylon designed at a Weapon Designer Console: an open rack of {Count} {what} hanging off the plug's face, fired as a salvo by the plug's Data 1; reload it by hand",
            "Turret" => $"A {w} m round turreted missile battery designed at a Weapon Designer Console: {Salvo} {what} in an armoured box, {Up} row{(Up == 1 ? "" : "s")} of {Across} with an open front, {PlateMm} mm plate, on {AnA(PivotWords[(int)Pivot].ToLowerInvariant())}{(Pivot == PivotKind.Fixed ? $" at {ElevMin} deg" : $" ({ElevMin} to {ElevMax} deg)")} on a turret floor and a {RingWords}; the ship's fire director trains it, and the plug's Data 1 fires a salvo; reload it by hand",
            "Popout" => $"A {w}x{l} pop-out missile battery designed at a Weapon Designer Console: {Salvo} {what} in an armoured box, {Up} row{(Up == 1 ? "" : "s")} of {Across} with an open front, {PlateMm} mm plate, stowed flush in a well and raised on a piston to fire a salvo by the plug's Data 1; reload it by hand",
            _ => $"A {w}x{l} missile battery designed at a Weapon Designer Console: {Salvo} {what} in an armoured box proud of the hull, {Up} row{(Up == 1 ? "" : "s")} of {Across} behind {BoxDoorWords[Math.Clamp(Doors, 0, 3)].ToLowerInvariant()}, {PlateMm} mm plate, fired as a salvo by the plug's Data 1{reload}",
        };
    }

    /// <summary>A launcher's Works numbers: the salvo, the reloads, and the time the hoist takes to load a salvo again (s; 0 with no hoist).</summary>
    public (int Salvo, int Reloads, float ReloadSeconds) LaunchNumbers()
    {
        var seconds = 0f;
        if (Reloads > 0 && ConstructParts.Find(Missile) is { } md)
            seconds = Math.Min(Reloads, Salvo) * ConstructHoists.Seconds(md);
        return (Salvo, Reloads, seconds);
    }

    // ---- the blueprint ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A launcher's blueprint: the shipped box and well through the part kit's own writers (MissileModuleParts) when the catalogue takes
    /// the design, else the plug, a box or well made to the missile, its racks and doors, the missiles, and the hoist and its magazine.
    /// </summary>
    private string LauncherText(double depth, string? about, string by)
    {
        var mag = Hoist && Launcher != "Pylon" ? " A Reload Hoist beside the socket with its Chute out into the plate's Chute A fills the magazine from the ship." : "";
        var m = MissileMeasure() ?? new MissileSize(250, 280, 2400, 1075, 309, 67);
        var (w, l) = LaunchPlug();
        var cat = CatalogueLauncher(m);
        switch (Launcher)
        {
            case "Box" when cat:
                return MissileModuleParts.BoxBlueprint(Name, Missile, Hoist, Magazine, Words(about ?? About(), $"Fit it to a Module Socket 2x3 in Opening style at least {Num(depth)} m deep, the box's front clear: it fires along the socket's -z.{mag}", ""), by);
            case "Cells" when cat:
                return MissileModuleParts.CellsBlueprint(Name, Missile, Hoist, Magazine, Words(about ?? About(), $"Fit it to a Module Socket 3x3 in Opening style at least {Num(depth)} m deep.{mag}", ""), by);
        }
        var module = $"{{ \"w\": {w}, \"l\": {l}, \"primary\": \"missile\", \"tags\": [\"missile\"] }}";
        var plug = $"    {{ \"part\": \"{SquarePlug(w, l)}\", \"config\": {{ \"modPrimary\": {1 + (int)ModTag.Missile} }} }}";
        var centre = PlugCentre(w, l);
        var steps = new List<string> { plug };
        var racks = new List<int>();
        string Rack(int stations) => cat ? MissileModuleParts.RackName(stations) : MissileModuleParts.RackName(stations, m.PitchMm, m.RackMm);
        const string Fire = ", \"config\": { \"fireOrder\": 1 }";
        switch (Launcher)
        {
            case "Pylon":
                steps.Add(Step(Rack(Count), 0, centre, "top", Fire));
                racks.Add(1);
                for (var k = 0; k < Count; k++)
                    steps.Add(Step(Missile, 1, $"lug{k}", "lug"));
                var text = Blueprint(Name, Words(about ?? About(), $"Fit it to a Module Socket {w}x{l} in Proud style, under a wing or the hull, its front clear: it fires along the socket's -z.", by), module, steps, racks, []);
                return text.Replace("  \"links\": [\n\n  ]\n", "  \"links\": []\n");
            case "Cells":
            {
                var s = WellSpec(m, w, l);
                var well = steps.Count;
                steps.Add(Step(LauncherPieces.WellKey(s), 0, centre, "base"));
                for (var i = 0; i < Across; i++)
                {
                    var r = steps.Count;
                    steps.Add(Step(Rack(Up), well, $"rack{i}", "top", $", \"spin\": {MissileModuleParts.CellRackSpinOf}" + Fire));
                    racks.Add(r);
                    for (var k = 0; k < Up; k++)
                        steps.Add(Step(Missile, r, $"lug{k}", "lug", $", \"spin\": {MissileModuleParts.CellMissileSpinOf}"));
                }
                var hatch = LauncherPieces.DoorKey(LauncherPieceParts.WellHatch(s));
                foreach (var (_, n) in LauncherPieceParts.HatchSockets(s))
                    steps.Add(Step(hatch, well, $"hatch{n}", "hang", $", \"spin\": {(Doors == 1 ? MissileModuleParts.HatchSpinPlusOf : MissileModuleParts.HatchSpinPlusOf)}"));
                if (Hoist)
                    HoistSteps(steps, well, MissileModuleParts.CellHoistSpinOf, m, cat);
                break;
            }
            case "Turret":
                return LaunchTurretText(depth, about, by, m, Rack);
            case "Popout":
            {
                var s = BoxSpec(m);
                var ps = PopSpec(m, w, l);
                var pi = Math.Max(0, PopPiston(m));
                var well = steps.Count;
                steps.Add(Step(LauncherPieces.PopKey(ps), 0, centre, "base"));
                var piston = steps.Count;
                var riseM = RiseMm(m) / 1000.0;
                steps.Add(Step(Pistons[pi].Name, well, "lift", "base", $", \"config\": {{ \"min\": 0, \"max\": {Num(riseM)}, \"speed\": 0.8 }}"));
                var box = steps.Count;
                steps.Add(Step(LauncherPieces.BoxKey(s), piston, "top", "base"));
                BoxSteps(steps, box, s, Rack, racks);
                var extra = new List<(int, int)>();
                if (Stow)
                    racks.Add(piston); // (the plug's Data 1 pushes it out; it pulls in when the signal ends)
                else
                {
                    var latch = steps.Count;
                    steps.Add(Step("Latch", well, "latch", "-y"));
                    racks.Add(latch); // (the plug's Data 1 sets the latch, which holds the piston out)
                    extra.Add((latch, piston));
                }
                var popFit = $"Fit it to a Module Socket {w}x{l} in Opening style at least {Num(depth)} m deep. Stowed, the box's roof lies flush in the plug's hole; the plug's Data 1 raises it {RiseCm} cm clear of the hull on its {Pistons[pi].Name} and lets the salvo go{(Stow ? ", and it stows when the signal ends" : "; it stays up")}. Give the ship's power to the piston.";
                var popText = Blueprint(Name, Words(about ?? About(), popFit, by), module, steps, racks, []).Replace("  \"links\": [\n\n  ]\n", "  \"links\": []\n");
                foreach (var (a, b) in extra)
                    popText = popText.Replace("  \"wires\": [ ", $"  \"wires\": [ [{a}, {b}], ");
                return popText;
            }
            default:
            {
                var s = BoxSpec(m);
                var box = steps.Count;
                steps.Add(Step(LauncherPieces.BoxKey(s), 0, centre, "base"));
                BoxSteps(steps, box, s, Rack, racks);
                if (Hoist)
                    HoistSteps(steps, box, MissileModuleParts.BoxHoistSpinOf, m, cat);
                break;
            }
        }
        var fit = Launcher == "Cells"
            ? $"Fit it to a Module Socket {w}x{l} in Opening style at least {Num(depth)} m deep.{mag}"
            : $"Fit it to a Module Socket {w}x{l} in {(Hoist ? "Opening" : "Proud")} style{(Hoist ? $" at least {Num(depth)} m deep" : "")}, the box's front clear: it fires along the socket's -z.{mag}";
        var all = Blueprint(Name, Words(about ?? About(), fit, by), module, steps, racks, []);
        return all.Replace("  \"links\": [\n\n  ]\n", "  \"links\": []\n");
    }

    /// <summary>
    /// A turreted launcher (brief L2): the round plug, the ring on its middle, the floor, the pivot (made to the box, with no mantlet in
    /// front of it), the box on the pivot's leaf by its base, its racks and missiles. The plug's Data 1 wired into every rack: a ship's
    /// fire director wired into the plate's Data 1 reaches them through the socket (ModuleSockets.PassWires) and trains them
    /// (ConstructWeapons.Racks.cs).
    /// </summary>
    private string LaunchTurretText(double depth, string? about, string by, in MissileSize m, Func<int, string> rack)
    {
        var parts = TurretParts();
        var d = D;
        var steps = new List<string>
        {
            $"    {{ \"part\": \"Round Module Plug {d} m\", \"config\": {{ \"modPrimary\": {1 + (int)ModTag.Missile} }} }}",
            $"    {{ \"part\": \"{RingPart()}\", \"on\": 0, \"socket\": \"{Middle(d)}\", \"by\": \"base\" }}",
            $"    {{ \"part\": \"{parts[2]}\", \"on\": 1, \"socket\": \"top\", \"by\": \"base\" }}",
            Step(parts[0]!, 2, "top", "base", Pivot == PivotKind.Fixed ? $", \"config\": {{ \"min\": {ElevMin}, \"max\": {ElevMin} }}" : ""),
        };
        var s = BoxSpec(m);
        var box = steps.Count;
        steps.Add(Step(LauncherPieces.BoxKey(s), 3, "leaf", "base"));
        var racks = new List<int>();
        BoxSteps(steps, box, s, rack, racks);
        // (the trunk down the ring's bore to over its rotary coupling, as a gun turret's: bare, it carries nothing yet, but the Ammo in's
        // coupling hung alone under the plate without it: L2's look check)
        var trunk = $"Turret Trunk {"SML"[Trunk]}";
        for (int k = 0, n = MostSegments(Trunk), last = 2; k < n; k++)
        {
            steps.Add($"    {{ \"part\": \"{trunk}\", \"on\": {last}, \"socket\": \"{(k == 0 ? "under" : "bottom")}\", \"by\": \"top\" }}");
            last = steps.Count - 1;
        }
        var fit = $"Fit it to a Round Module Socket {d} m in Opening style at least {Num(depth)} m deep, and wire the ship's fire director into the plate's Data 1: its gunner trains the box and fires the salvo.";
        var text = Blueprint(Name, Words(about ?? About(), fit, by), $"{{ \"w\": {d}, \"l\": {d}, \"round\": true, \"primary\": \"missile\", \"tags\": [\"missile\"] }}", steps, racks, []);
        return text.Replace("  \"links\": [\n\n  ]\n", "  \"links\": []\n");
    }

    /// <summary>A box's racks, top row first (as the shipped box steps them), their missiles, and its doors.</summary>
    private void BoxSteps(List<string> steps, int box, in LaunchBoxSpec s, Func<int, string> rack, List<int> racks)
    {
        const string Fire = ", \"config\": { \"fireOrder\": 1 }";
        for (var k = Up - 1; k >= 0; k--)
        {
            var r = steps.Count;
            steps.Add(Step(rack(Across), box, $"rack{k}", "top", Fire));
            racks.Add(r);
            for (var i = 0; i < Across; i++)
                steps.Add(Step(Missile, r, $"lug{i}", "lug"));
        }
        if (Doors == 3)
            return;
        var door = LauncherPieces.DoorKey(LauncherPieceParts.BoxDoor(s));
        var b = LauncherPieceParts.Shape(s);
        foreach (var (_, n) in LauncherPieceParts.DoorSockets(s, b))
            steps.Add(Step(Doors == 1 ? LeafKey(s, n) : door, box, $"door{n}", "hang"));
    }

    /// <summary>A box's two leaves over its whole front: the left leaf on door socket 0, the right on 1.</summary>
    private static string LeafKey(in LaunchBoxSpec s, int n)
    {
        var d = LauncherPieceParts.BoxDoor(s);
        return LauncherPieces.DoorKey(d with { Kind = n % 2 == 0 ? 1 : 2 });
    }

    /// <summary>The Reload Hoist on its mount and its two magazine racks of <see cref="Magazine"/>, loaded.</summary>
    private void HoistSteps(List<string> steps, int on, int spin, in MissileSize m, bool cat)
    {
        var hoist = steps.Count;
        steps.Add(Step(HoistFor(m), on, "hoist", "back", spin != 0 ? $", \"spin\": {spin}" : ""));
        if (Magazine <= 0)
            return;
        var rack = cat ? MissileModuleParts.RackName(MissileModuleParts.MagazineMost) : MissileModuleParts.RackName(Magazine, m.PitchMm, m.RackMm);
        foreach (var side in new[] { "+x", "-x" })
        {
            var r = steps.Count;
            steps.Add(Step(rack, hoist, side, "top"));
            for (var k = 0; k < Magazine; k++)
                steps.Add(Step(Missile, r, $"lug{k}", "lug"));
        }
    }

    // ---- the file ----------------------------------------------------------------------------------------------------------------

    /// <summary>A launcher's own lines in its file: the grid, the doors, the plate and the vents (written only when off its kind's default, so an older file reads as it was).</summary>
    private void LauncherToJson(JsonObject o)
    {
        var mount = (JsonObject)o["mount"]!;
        var grid = LauncherGrid(Launcher);
        if (Launcher != "Pylon" && (Across, Up) != grid)
        {
            mount["across"] = Across;
            mount["up"] = Up;
        }
        if (Doors != 0)
            mount["doors"] = Launcher == "Cells" ? HatchNames[Math.Clamp(Doors, 0, HatchNames.Length - 1)] : BoxDoorNames[Math.Clamp(Doors, 0, BoxDoorNames.Length - 1)];
        if (PlateMm != PlateDefaultMm)
            mount["plate"] = PlateMm;
        if (!Vents)
            mount["vents"] = false;
        if (Launcher == "Turret")
        {
            mount["pivot"] = PivotNames[Math.Clamp((int)Pivot, 0, PivotNames.Length - 1)];
            mount["min"] = ElevMin;
            mount["max"] = ElevMax;
        }
        if (Launcher == "Popout")
        {
            if (RiseCm != RiseDefaultCm)
                mount["rise"] = RiseCm;
            if (!Stow)
                mount["stow"] = false;
        }
    }

    private void LauncherFromJson(JsonObject mount)
    {
        var grid = LauncherGrid(Launcher);
        Across = (int?)mount["across"] ?? grid.Across;
        Up = (int?)mount["up"] ?? grid.Up;
        var doors = (string?)mount["doors"];
        Doors = doors == null ? (Launcher is "Popout" or "Turret" ? 3 : 0) : Array.IndexOf(Launcher == "Cells" ? HatchNames : BoxDoorNames, doors) is var di and >= 0 ? di : 255;
        PlateMm = (int?)mount["plate"] ?? PlateDefaultMm;
        Vents = (bool?)mount["vents"] ?? true;
        RiseCm = (int?)mount["rise"] ?? RiseDefaultCm;
        Stow = (bool?)mount["stow"] ?? true;
        if (Launcher == "Turret")
        {
            (House, TurretGuns, SpacingCm, Loader, Ready) = (HouseStyle.None, 1, 0, false, false);
            var pv = Array.IndexOf(PivotNames, (string?)mount["pivot"] ?? "cradle");
            Pivot = pv < 0 ? (PivotKind)255 : (PivotKind)pv;
            ElevMin = (int?)mount["min"] ?? TurretElevMin;
            ElevMax = (int?)mount["max"] ?? (Pivot == PivotKind.Fixed ? ElevMin : TurretElevMax);
        }
    }

    /// <summary>A launcher kind chosen: its own grid and look (the designer's kind cards).</summary>
    public void SetLauncher(string kind)
    {
        Launcher = kind;
        (Across, Up) = LauncherGrid(kind);
        Doors = 0;
        if (kind == "Turret")
        {
            (Hoist, Doors, House, TurretGuns, SpacingCm, Loader, Ready) = (false, 3, HouseStyle.None, 1, 0, false, false);
            (Pivot, ElevMin, ElevMax) = (PivotKind.Cradle, TurretElevMin, TurretElevMax);
        }
        if (kind == "Popout")
        {
            Hoist = false; // (it rides a piston: reloaded by hand)
            Doors = 3; // (an open front: doors only swing on the body's own frame, not on a piston's, ConstructDoors; stowed, the well keeps it)
        }
    }
}
