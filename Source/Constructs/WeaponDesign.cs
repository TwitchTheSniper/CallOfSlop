using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>What a weapon design stands on (the design file's "mount.kind").</summary>
public enum WeaponMount : byte
{
    Turret, // a ring on a round plug: the gun turns (Opening style)
    Hardpoint, // guns bolted straight onto a square plug's face: the ship aims them (Proud)
    Casemate, // a gun in an armoured collar on a square plug, swinging a few degrees in a ball mount (Well)
    Spinal, // a gun in a Spinal Cradle down a round plug's hole, along the ship's axis (Opening)
    Launcher, // missiles: an armoured box, a well of cells or an open pylon rack, and their reloads (Opening or Proud)
}

/// <summary>
/// A weapon design (weapon assemblies, the Weapon Designer; design https://claude.ai/artifact/REAYNt3ZJtZa9WxEH5uPfq sheet 11): a weapon
/// module as a few choices, written out as the module blueprint a Building Station builds. Five mounts (<see cref="WeaponMount"/>):
/// <list type="bullet">
/// <item>a <b>turret</b>: size S (a Turret Ring S on a 2 m Round Module Plug, one gun on a Gun Trunnion S) or M (Ring M on 3 m, a twin pair
/// on a Gun Trunnion M), the gun, how many Turret Trunk segments hang under the floor, an Autoloader of the ring's size on the last one, a
/// ready magazine (M: its offset is the trunk M's) and the gunhouse;</item>
/// <item>a <b>hardpoint</b>: one gun on a 1x3 Module Plug (S) or two side by side on a 2x3 (M), with an Ammo Box on each if asked
/// (3 m long: the plug's room takes the whole gun, and a Cannon is 2.2 m);</item>
/// <item>a <b>casemate</b>: a gun standing out of a 2x2 (S) or 3x3 (M) plug in a Casemate Cradle and Yoke (FixedMountParts.cs), a ball
/// mount swinging it 15 deg either way, its collar as tall as the socket's well is deep;</item>
/// <item>a <b>spinal</b> mount: a gun in a Spinal Cradle on a 2 m round plug (ShipWorksParts.Cradle);</item>
/// <item>a <b>launcher</b>: the Missile Box (2x3) or the Missile Cells (3x3) with any missile the racks take, with or without the Reload
/// Hoist and its magazine (MissileModuleParts.cs), or an open pylon rack of one to three missiles on a 1x3 plug.</item>
/// </list>
/// The shipped turrets and spinal mount are designs too (<see cref="Shipped"/>): the part kit writes their blueprints through
/// <see cref="Text"/> (turret_module, TurretModuleParts.cs), and the missile batteries through the same MissileModuleParts writers the
/// launchers use, so the designer and the kit have one source. Saved as JSON (<see cref="Format"/>) in the save folder's WeaponDesigns
/// (WeaponDesignStore.cs). Free of game state: a design check builds it (WeaponDesignCheck.cs).
/// </summary>
public sealed partial class WeaponDesign : IPreviewDesign
{
    string IPreviewDesign.Name => Name;

    string IPreviewDesign.PreviewText() => Text(0); // (the Weapon Designer's picture: WeaponPreview)

    public const string Format = "call-of-slop-weapon-design/1";

    /// <summary>The guns a mount may carry: those with the bottom socket a trunnion takes, the right socket a twin pair joins by and the back a cradle takes.</summary>
    public static readonly string[] Guns = ["Autocannon", "Cannon", "AA Gun", "Mounted MG"];

    /// <summary>The mounts' names in a design file, in <see cref="WeaponMount"/>'s order.</summary>
    public static readonly string[] MountNames = ["turret", "hardpoint", "casemate", "spinal", "launcher"];

    /// <summary>A launcher's kinds: the armoured box, the vertical cells, the open pylon rack.</summary>
    public static readonly string[] Launchers = ["Box", "Cells", "Pylon"];

    /// <summary>The missile the shipped batteries carry, which a new launcher starts with.</summary>
    public const string ShippedMissile = MissileModuleParts.Missile;

    /// <summary>The widest missile a launcher's racks take (cm): their stations are 28 cm apart.</summary>
    public const int MissileMostCm = 25;

    /// <summary>The most stations a pylon's rack has, across its 1 m plug.</summary>
    public const int PylonMost = 3;

    /// <summary>The longest name a design may have (it names its blueprint, PlayerBlueprints.NameRefusal).</summary>
    public const int MaxName = PlayerBlueprints.MaxName;

    public string Name = "My Turret";
    public WeaponMount Mount = WeaponMount.Turret;
    public char Size = 'S'; // 'S' or 'M' (a turret's, a hardpoint's and a casemate's; a spinal mount is S)
    public string Gun = "Autocannon";
    public int Segments = 2; // (a turret's trunk)
    public bool Loader = true, Ready, Gunhouse = true; // (a turret's works)
    public int RingCm; // a turret's ring across (cm; 0: its size's own Turret Ring, 1 m or 1.6 m); any other is a sized ring pressed to order (RingPart)
    public float Serves; // the guns its Autoloader serves (0: its size's own Autoloader, 1 or 2); any but 1, 2 or 4 is a sized loader pressed to order (LoaderPart)
    public int Count = 1; // a pylon's stations (1 to PylonMost)
    public bool Box; // an Ammo Box bolted on each gun (a hardpoint's or a casemate's)
    public string Launcher = "Box", Missile = ShippedMissile;
    public bool Hoist = true; // a launcher's Reload Hoist and magazine (the box and the cells)
    public int Magazine = 2; // missiles on each of the hoist's two magazine racks

    /// <summary>A round plug's diameter, or a square plug's short side (m).</summary>
    public int D => Mount switch
    {
        WeaponMount.Turret => Fit().D, // (the smallest round socket its ring, gunhouse and works take, or its pin: brief 1)
        WeaponMount.Spinal => Fitted ? FixedFit() is { D: > 0 } sf ? sf.D : 4 : 2, // (made to its gun: brief G1)
        _ => W,
    };

    /// <summary>The plug's cells across and along (a round plug's are its diameter).</summary>
    public int W => Mount switch
    {
        WeaponMount.Hardpoint or WeaponMount.Casemate when Fitted => FixedFit() is { W: > 0 } f ? f.W : 3, // (made to its gun, brief G1; a refused one shows on the biggest)
        WeaponMount.Hardpoint => Size == 'M' ? 2 : 1,
        WeaponMount.Casemate => Size == 'M' ? 3 : 2,
        WeaponMount.Launcher => Launcher switch { "Cells" => 3, "Pylon" => 1, _ => 2 },
        _ => D,
    };
    public int L => Mount switch
    {
        WeaponMount.Hardpoint when Fitted => FixedFit() is { L: > 0 } f ? f.L : 3,
        WeaponMount.Launcher or WeaponMount.Hardpoint => 3, // (a hardpoint's plug as long as a ship gun: a Cannon is 2.2 m)
        _ => W,
    };

    /// <summary>On a round plug (a turret, a spinal mount), else a square one.</summary>
    public bool Round => Mount is WeaponMount.Turret or WeaponMount.Spinal;

    /// <summary>The socket style it is made for: Opening (works behind the plate), Well (a casemate) or Proud (nothing behind the plate).</summary>
    public string Style => Mount switch
    {
        WeaponMount.Turret or WeaponMount.Spinal => "Opening",
        WeaponMount.Casemate => "Well",
        WeaponMount.Launcher when Launcher != "Pylon" => "Opening",
        _ => "Proud",
    };

    /// <summary>The socket's name in words: "Round Module Socket 2 m" or "Module Socket 2x3".</summary>
    public string SocketName => Round ? $"Round Module Socket {D} m" : $"Module Socket {W}x{L}";

    public bool Twin => Mount == WeaponMount.Turret && TurretGuns >= 2;

    /// <summary>The guns it carries (none on a launcher).</summary>
    public int GunCount => Mount switch
    {
        WeaponMount.Turret => Math.Clamp(TurretGuns, 1, GunsMost),
        WeaponMount.Hardpoint when Fitted => Math.Clamp(TurretGuns, 1, GunsMost),
        WeaponMount.Casemate when Fitted => Math.Clamp(TurretGuns, 1, CasemateMost),
        WeaponMount.Hardpoint => Size == 'M' ? 2 : 1,
        WeaponMount.Launcher => 0,
        _ => 1,
    };

    /// <summary>The missiles it holds as built: on its stations, and in the hoist's magazine.</summary>
    public int Missiles => Mount != WeaponMount.Launcher ? 0 : Launcher switch
    {
        "Box" => 6,
        "Cells" => 4,
        _ => Count,
    } + (Launcher != "Pylon" && Hoist ? 2 * Magazine : 0);

    public WeaponDesign Copy()
    {
        var d = (WeaponDesign)MemberwiseClone();
        d.Kit = Kit?.Copy();
        return d;
    }

    /// <summary>The fewest and most guns a designed Autoloader serves (the press's loaders between half an S's and an L's).</summary>
    public const float LoaderLeast = 0.5f, LoaderMost = 4f;

    /// <summary>Its ring in words: "Turret Ring S", or "1.3 m Turret Ring" for a sized one.</summary>
    public string RingWords => Pressed.IsName(RingPart()) ? $"{RingAcross / 100f:0.0#} m Turret Ring" : RingPart();

    /// <summary>Its Autoloader in words: "Autoloader S", or "Autoloader for 1.5 guns" for a sized one.</summary>
    public string LoaderWords => Pressed.IsName(LoaderPart()) ? $"Autoloader for {LoaderServesReal(LoaderServes):0.##} guns" : LoaderPart();

    /// <summary>The most trunk segments ring <paramref name="size"/> takes: the stack from the floor's neck ends 2 cm over the ring's rotary coupling.</summary>
    public static int MostSegments(char size) => size is 'S' or 'M' ? MostSegments(size == 'M' ? 1 : 0) : 0;

    /// <summary>The most trunk segments a trunk class's own ring takes (0 S, 1 M, 2 L).</summary>
    public static int MostSegments(int s)
    {
        var n = 0;
        while (ShipWorksParts.NeckOver - (n + 1) * ShipWorksParts.TrunkSeg[s] >= -ShipWorksParts.TrunkD[s] + ShipWorksParts.Coupling + 0.02)
            n++;
        return n;
    }

    // ---- Sized turret pieces (weapon assemblies sheet 11, Sean's answer Q5, 2026-11-29) ------------------------------------------------
    // A ring of any diameter from its size's own up to what the plug holds, and an Autoloader serving any share of guns: each the press's
    // sized piece (Pressed.SizedTurret: the nearest catalogue size stretched to its blank, its numbers by curves through S, M and L), keyed
    // by its blank. The floor, trunk, trunnion and gunhouse stay the turret's size: a ring at least its size's own takes them in its bore.

    private static readonly string[] Letters = ["S", "M", "L"];

    /// <summary>The catalogue rings' diameters (cm), S, M and L: ShipWorksParts' races.</summary>
    public static int RingPresetCm(int s) => (int)Math.Round(ShipWorksParts.RingR[s] * 200);

    /// <summary>A turret size's own ring across (cm), and the widest its plug takes (four fifths of the plug: 1.6 m on 2 m, 2.4 m on 3 m).</summary>
    public static int RingLeastCm(char size) => RingPresetCm(size == 'M' ? 1 : 0);
    public static int RingMostCm(char size) => (size == 'M' ? 3 : 2) * 80;
    public const int RingStepCm = 10;

    /// <summary>The ring it stands on, across (cm).</summary>
    public int RingAcross => Mount == WeaponMount.Turret ? Fit().RingCm : RingCm > 0 ? RingCm : RingLeastCm(Size);

    /// <summary>The least ring this turret takes (its trunk's own, or what carries its gunhouse and torque) and the widest its socket holds (cm).</summary>
    public int RingLeast()
    {
        var keep = RingCm;
        RingCm = 0;
        var least = Fit().RingCm;
        RingCm = keep;
        return least;
    }

    public int RingMost => 80 * (FitPin > 0 ? FitPin : 4); // (a wider ring takes a bigger socket, up to the pin's or the biggest)

    /// <summary>The ring's part name: a catalogue Turret Ring at an S, M or L diameter, else its pressed key.</summary>
    public string RingPart()
    {
        var cm = RingAcross;
        for (var s = 0; s < 3; s++)
            if (cm == RingPresetCm(s))
                return $"Turret Ring {Letters[s]}";
        var knot = RingKnot(cm); // (the press's like: the nearest catalogue ring in log of across, PressPattern.For)
        var like = ConstructParts.Find($"Turret Ring {Letters[knot]}");
        var size = like == null ? new System.Numerics.Vector3(1, 0.9f, 1) * (RingPresetCm(knot) / 100f) : like.BoundsMax - like.BoundsMin;
        var f = cm / 100f / size.X; // (a like body maps its bounds onto the blank: the blank is the like part's shape, scaled; width x, height z, length up y)
        return $"{Pressed.Prefix}actuator.turretring solid {cm}x{Lattice(size.Z * f)}x{Lattice(size.Y * f)} steel)";
    }

    /// <summary>The guns its Autoloader serves as designed: its size's own (1 or 2) unless set.</summary>
    public float LoaderServes => Serves > 0 ? Serves : Mount == WeaponMount.Turret ? Math.Clamp(TurretGuns, 1, GunsMost) : Fitted ? GunCount : Size == 'M' ? 2 : 1;

    /// <summary>The Autoloader's part name: a catalogue one for 1, 2 or 4 guns, else a pressed one of the volume the press's curve gives those guns.</summary>
    public string LoaderPart()
    {
        var (w, h, l, preset) = LoaderBlank(LoaderServes);
        return preset >= 0 ? $"Autoloader {Letters[preset]}" : $"{Pressed.Prefix}housing.autoloader solid {w}x{h}x{l} steel)";
    }

    /// <summary>
    /// An Autoloader serving <paramref name="v"/> guns: its sides (cm: across, height, depth back from the trunk) and the catalogue size it is
    /// (-1: pressed to order). A pressed one is its nearest catalogue size scaled to the volume the press's curve gives those guns, each side
    /// to the 5 cm lattice, so it serves about that many (<see cref="LoaderServesReal"/>). Pure: constants only.
    /// </summary>
    public static (int W, int H, int L, int Preset) LoaderBlank(float v)
    {
        for (var s = 0; s < 3; s++)
            if (MathF.Abs(v - (float)ShipWorksParts.LoaderServes[s]) < 1e-4f)
                return (Cm(ShipWorksParts.LoaderW[s]), Cm(ShipWorksParts.LoaderH[s]), Cm(ShipWorksParts.LoaderD[s]), s);
        var lv = Math.Log(v);
        var i = lv > Math.Log(ShipWorksParts.LoaderServes[1]) ? 1 : 0; // (the curve's segment, the end one past the ends, as PressScale.At)
        var t = (lv - Math.Log(ShipWorksParts.LoaderServes[i])) / (Math.Log(ShipWorksParts.LoaderServes[i + 1]) - Math.Log(ShipWorksParts.LoaderServes[i]));
        var vol = Math.Exp(Math.Log(LoaderVolume(i)) + t * (Math.Log(LoaderVolume(i + 1)) - Math.Log(LoaderVolume(i))));
        var knot = Math.Abs(lv - Math.Log(ShipWorksParts.LoaderServes[i])) <= Math.Abs(lv - Math.Log(ShipWorksParts.LoaderServes[i + 1])) ? i : i + 1;
        var f = (float)Math.Cbrt(vol / LoaderVolume(knot));
        return (Lattice((float)ShipWorksParts.LoaderW[knot] * f), Lattice((float)ShipWorksParts.LoaderH[knot] * f), Lattice((float)ShipWorksParts.LoaderD[knot] * f), -1);
    }

    private static double LoaderVolume(int s) => ShipWorksParts.LoaderW[s] * ShipWorksParts.LoaderH[s] * ShipWorksParts.LoaderD[s];
    private static int Cm(double m) => (int)Math.Round(m * 100);

    /// <summary>The guns an Autoloader of <see cref="LoaderBlank"/> really serves: the press's curve read at its lattice sides' volume (three figures), so a few hundredths off the asked number.</summary>
    public static float LoaderServesReal(float v)
    {
        var (w, h, l, preset) = LoaderBlank(v);
        if (preset >= 0)
            return (float)ShipWorksParts.LoaderServes[preset];
        var lvol = Math.Log(w * h * l / 1e6);
        var i = lvol > Math.Log(LoaderVolume(1)) ? 1 : 0;
        var t = (lvol - Math.Log(LoaderVolume(i))) / (Math.Log(LoaderVolume(i + 1)) - Math.Log(LoaderVolume(i)));
        return Pressed.Sig3((float)Math.Exp(Math.Log(ShipWorksParts.LoaderServes[i]) + t * (Math.Log(ShipWorksParts.LoaderServes[i + 1]) - Math.Log(ShipWorksParts.LoaderServes[i]))));
    }

    /// <summary>
    /// The most guns a size's Autoloader may serve (in halves): the most whose loader, bolted by its front to the trunk's flat side, ends
    /// inside the plug's hole (the square its solid frame leaves, <see cref="ModuleSocketParts.PlugHole"/>), so it neither meets the frame
    /// nor sweeps past the socket's room as the ring turns.
    /// </summary>
    public static float LoaderMostFor(char size) => LoaderMostFor(size == 'M' ? 1 : 0, size == 'M' ? 3 : 2);

    /// <summary><see cref="LoaderMostFor(char)"/> for a trunk class on a plug <paramref name="d"/> m across.</summary>
    public static float LoaderMostFor(int s, int d)
    {
        var room = ModuleSocketParts.PlugHole(d) - ShipWorksParts.TrunkT[s] / 2;
        var most = LoaderLeast;
        for (var v = LoaderLeast; v <= LoaderMost + 1e-4f; v += 0.5f)
            if (LoaderBlank(v).L / 100.0 <= room + 1e-6)
                most = v;
        return most;
    }

    /// <summary>
    /// How far its works reach under the ring's base (m), worked out from its pieces' sizes, never built (element making runs off the game
    /// thread: DesignParts.Turrets): the ring's own foot (its coupling, stretched with its diameter from its nearest catalogue ring), the
    /// trunk stack's bottom, and the loader's and the ready magazine's undersides (bolted at the last segment's middle). Turrets only.
    /// </summary>
    public double TurretReach()
    {
        var s = Trunk;
        var cm = RingAcross;
        var knot = RingKnot(cm);
        var f = cm / (double)RingPresetCm(knot);
        var under = ShipWorksParts.RingH[knot] * f - (ShipWorksParts.RingH[s] - ShipWorksParts.NeckOver); // (the floor's under socket, over the ring's base)
        var seg = ShipWorksParts.TrunkSeg[s];
        var mid = (Segments - 0.5) * seg - under; // (the last segment's middle, under the base)
        var reach = Math.Max(ShipWorksParts.TrunkD[knot] * f, Segments * seg - under);
        if (Loader)
            reach = Math.Max(reach, mid + LoaderBlank(LoaderServes).H / 200.0);
        if (Ready)
            reach = Math.Max(reach, mid + 0.35); // (the ready magazine: 0.7 m tall whatever its depth, TurretText)
        return reach;
    }

    /// <summary>
    /// The socket depth a turret design wants, never built (DesignParts.Turrets' element making): the shipped turret's of its size, deeper
    /// by how much further its works reach than that one's (<see cref="TurretReach"/>), in the socket's depth steps, at most its deepest.
    /// </summary>
    public float TurretDepth()
    {
        var t = ModuleSocketTable.Current;
        // (the shipped turret of its size, else of the nearest size: the plug's and the works' depth past the ring's base is the same whatever the socket)
        ShippedTurret? own = null;
        foreach (var sh in Shipped)
            if (sh.Design.Mount == WeaponMount.Turret && (own == null || Math.Abs(sh.Design.D - D) < Math.Abs(own.Design.D - D)))
                own = sh;
        if (own == null)
            return MathF.Min(t.MostDepth(D), MathF.Max(t.DepthStep, MathF.Ceiling(((float)TurretReach() + 0.1f) / t.DepthStep - 1e-3f) * t.DepthStep));
        var more = TurretReach() - own.Design.TurretReach();
        return more <= 1e-3 ? (float)own.Depth : MathF.Min(t.MostDepth(D), (float)own.Depth + MathF.Ceiling((float)more / t.DepthStep - 1e-3f) * t.DepthStep);
    }

    /// <summary>The catalogue ring a ring of <paramref name="cm"/> is stretched from: the nearest in log of across (PressPattern.For).</summary>
    public static int RingKnot(int cm)
    {
        var knot = 0;
        for (var s = 1; s < 3; s++)
            if (Math.Abs(Math.Log(cm) - Math.Log(RingPresetCm(s))) < Math.Abs(Math.Log(cm) - Math.Log(RingPresetCm(knot))))
                knot = s;
        return knot;
    }

    private static string PressWhy(string key) => Pressed.TryParse(key, out _, out _, out _, out var why) ? "the run-time part table is full" : why;

    /// <summary>A length (m) to the blank lattice (cm, 5 cm steps, at least the least blank).</summary>
    private static int Lattice(float m) => Math.Max(Pressed.MinCm, (int)MathF.Round(m * 100 / Extrusion.StepCm, MidpointRounding.AwayFromZero) * Extrusion.StepCm);

    /// <summary>Has it a piece sized off the catalogue (a ring or a loader the press makes to order)?</summary>
    public bool Sized => Mount == WeaponMount.Turret && (Pressed.IsName(RingPart()) || Loader && Pressed.IsName(LoaderPart()));

    /// <summary>
    /// The most trunk segments its ring takes: <see cref="MostSegments(char)"/> for its size's own ring; for another, the floor's neck
    /// from that ring's top (its "top" socket) down to 2 cm over its rotary coupling (its Ammo in), as the press stretched it.
    /// </summary>
    public int MostSegmentsNow()
    {
        var t = Trunk;
        var cm = RingAcross;
        if (cm == RingPresetCm(t))
            return MostSegments(t);
        if (_mostFor == (t, cm)) // (the designer asks every frame: the ring's part is read once a size)
            return _most;
        _mostFor = (t, cm);
        return _most = MostSegmentsOf();
    }

    private (int, int) _mostFor;
    private int _most;

    private int MostSegmentsOf()
    {
        var ring = ConstructParts.Find(RingPart());
        if (ring == null || Array.Find(ring.Sockets, k => k.Name == "top") is not { Name: not null } top || Array.Find(ring.NamedPorts, q => q.Name == "Ammo in") is not { } feed)
            return MostSegments(Trunk);
        var s = Trunk;
        var under = top.At.Y - (ShipWorksParts.RingH[s] - ShipWorksParts.NeckOver);
        var n = 0;
        while (under - (n + 1) * ShipWorksParts.TrunkSeg[s] >= feed.At.Y + ShipWorksParts.Coupling + 0.02)
            n++;
        return n;
    }

    /// <summary>A new design of a mount with its own first choices (the designer's mount buttons).</summary>
    public static WeaponDesign New(WeaponMount mount, string name) => mount switch
    {
        WeaponMount.Hardpoint => new WeaponDesign { Name = name, Mount = mount, Size = 'S', Gun = "AA Gun", Kit = new GunKit() },
        WeaponMount.Casemate => new WeaponDesign { Name = name, Mount = mount, Size = 'S', Gun = "Autocannon", Kit = new GunKit() },
        WeaponMount.Spinal => new WeaponDesign { Name = name, Mount = mount, Size = 'S', Gun = "Cannon", Kit = new GunKit { Pattern = "shell", Calibres = 16 } },
        WeaponMount.Launcher => new WeaponDesign { Name = name, Mount = mount, Launcher = "Box", Count = PylonMost },
        _ => new WeaponDesign { Name = name, Kit = new GunKit() },
    };

    /// <summary>Why this design can't be written (null: it can), in words a player reads.</summary>
    public string? Refusal()
    {
        if (Mount > WeaponMount.Launcher)
            return "its mount is a turret, a hardpoint, a casemate, a spinal mount or a launcher";
        if (Mount != WeaponMount.Launcher)
        {
            if (Mount != WeaponMount.Turret && Size is not ('S' or 'M'))
                return "the size is S or M";
            if (Mount == WeaponMount.Spinal && Size != 'S')
                return "a spinal mount comes in size S (a Spinal Cradle on a 2 m round plug)";
            if (Kit != null)
            {
                if (KitRefusal() is { } kw)
                    return kw;
                if (Fitted && FixedRefusal() is { } fw) // (made to its gun: brief G1)
                    return fw;
            }
            else if (Array.IndexOf(Guns, Gun) < 0)
                return $"{Gun} isn't a ship gun ({string.Join(", ", Guns)})";
        }
        switch (Mount)
        {
            case WeaponMount.Turret:
            {
                if (TurretGuns < 1 || TurretGuns > GunsMost)
                    return $"a turret carries 1 to {GunsMost} guns side by side";
                if (SpacingCm < 0 || SpacingCm > SpacingMostCm)
                    return $"the guns stand 0 to {SpacingMostCm} cm apart";
                if (Pivot > PivotKind.Fixed || House > HouseStyle.None)
                    return "its pivot or gunhouse is of a kind the designer doesn't have";
                var band = PivotBand(Pivot);
                if (ElevMin < band.MinLo || ElevMin > band.MinHi || Pivot != PivotKind.Fixed && (ElevMax < band.MaxLo || ElevMax > band.MaxHi))
                    return Pivot == PivotKind.Fixed ? $"a fixed mount holds its guns at {band.MinLo} to {band.MinHi} deg"
                        : $"a {PivotWords[(int)Pivot].ToLowerInvariant()} lifts its guns from {band.MinLo} to {band.MinHi} deg at the lowest and {band.MaxLo} to {band.MaxHi} deg at the highest";
                if (BustleCm < 0 || BustleCm > 150 || ArmourMm < 0 || ArmourMm > 300)
                    return "a gunhouse's bustle is 0 to 1.5 m and its plate up to 300 mm";
                if (FitPin is < 0 or > 4)
                    return "a turret is pinned to a round socket of 1 to 4 m, or none";
                var fit = Fit();
                if (fit.Why != null)
                    return fit.Why;
                if (RingCm != 0 && (RingCm > RingMost || RingCm % RingStepCm != 0))
                    return $"its ring is at most {RingMost / 100f:0.0#} m across (four fifths of its {D} m plug), in {RingStepCm} cm steps";
                if (Serves != 0 && (Serves < LoaderLeast || Serves > LoaderMostFor(Trunk, D) || MathF.Abs(Serves * 2 - MathF.Round(Serves * 2)) > 1e-4f))
                    return $"its Autoloader serves {LoaderLeast:0.#} to {LoaderMostFor(Trunk, D):0.#} guns, in halves: a bigger one reaches past the plug's hole";
                foreach (var piece in TurretParts())
                    if (piece != null && TurretPieces.IsName(piece) && ConstructParts.Find(piece) == null)
                        return $"a piece of its turret can't be made: {piece}";
                if (Pressed.IsName(RingPart()) && ConstructParts.Find(RingPart()) == null)
                    return $"a {RingAcross / 100f:0.0#} m ring can't be pressed: {PressWhy(RingPart())}";
                if (Loader && Pressed.IsName(LoaderPart()) && ConstructParts.Find(LoaderPart()) == null)
                    return $"an Autoloader for {LoaderServes:0.#} guns can't be pressed: {PressWhy(LoaderPart())}";
                var most = MostSegmentsNow();
                if (Segments < 1 || Segments > most)
                    return $"a {RingWords} takes 1 to {most} trunk segments: more reach under the ring's base, past its Ammo in's coupling";
                if (Ready && Trunk < 1)
                    return "a ready magazine goes on a Turret Trunk M or L (two guns or more)";
                if (ReadyX != 0 && (ReadyX < ReadyLeast - 1e-4f || ReadyX > ReadyMost + 1e-4f || MathF.Abs(ReadyX / ReadyStep - MathF.Round(ReadyX / ReadyStep)) > 1e-3f))
                    return $"a ready magazine stands {ReadyLeast:0.0} to {ReadyMost:0.0} m off the trunk, in {ReadyStep:0.0} m steps: a deeper one reaches past the plug's hole";
                break;
            }
            case WeaponMount.Launcher:
                if (Array.IndexOf(Launchers, Launcher) < 0)
                    return $"a launcher is a {string.Join(", ", Launchers)}";
                if (OrdnanceDesign.Parse(Missile, out var bad) is not { } od)
                    return $"its missile doesn't read: {bad}";
                if (od.Kind != OrdKind.Missile)
                    return "its racks take missiles, not bombs";
                if (od.DiameterCm > MissileMostCm)
                    return $"its missile is {od.DiameterCm} cm across: the racks take {MissileMostCm} cm at most";
                if (Launcher == "Pylon" && (Count < 1 || Count > PylonMost))
                    return $"a pylon's rack has 1 to {PylonMost} stations";
                if (Launcher != "Pylon" && (Magazine < 0 || Magazine > MissileModuleParts.MagazineMost))
                    return $"a magazine rack holds 0 to {MissileModuleParts.MagazineMost} missiles";
                break;
        }
        if (PlayerBlueprints.NameRefusal(Name) is { } why) // (the host keeps its blueprint under this name)
            return $"its name: {why}";
        return null;
    }

    /// <summary>Why a player's design may not be kept or sent under its name (null: it may): <see cref="Refusal"/>, or a shipped blueprint's name, which a station would build instead of the design (ConstructStation.Start looks there first).</summary>
    public string? SendRefusal() =>
        Refusal() ?? (ConstructBuild.FindBlueprint(Name) != null ? $"a shipped blueprint is named {Name}: give the design a name of its own" : null);

    private static string AnA(string word) => ("AEIOU".Contains(word[0]) ? "an " : "a ") + word;

    /// <summary>What it is, for its blueprint's description (the shipped ones keep their own words: <see cref="Shipped"/>).</summary>
    public string About()
    {
        if (Fitted)
            return FittedAbout();
        var one = Kit != null ? KitWords() : AnA(Gun);
        var many = GunCount switch { 2 => "twin", 3 => "three", _ => "four" };
        var guns = Kit != null ? Twin ? $"{many} guns, each {KitWords()}" : one : Twin ? $"{many} {Gun}s" : AnA(Gun);
        switch (Mount)
        {
            case WeaponMount.Hardpoint:
                return $"A {W}x{L} hardpoint designed at a Weapon Designer Console: {(GunCount == 2 ? Kit != null ? $"two guns side by side, each {one}" : $"two {Gun}s side by side" : one)} bolted to the plug's face{(!Box ? "" : Kit != null ? GunCount == 2 ? ", each with an Ammo Box on its side" : ", an Ammo Box on its side" : GunCount == 2 ? ", each with an Ammo Box on top" : ", an Ammo Box on top")}; the ship aims {(GunCount == 2 ? "them" : "it")}, and the plug's Data 1 fires {(GunCount == 2 ? "them" : "it")}";
            case WeaponMount.Casemate:
                return $"A {W}x{W} casemate designed at a Weapon Designer Console: {AnA(Gun)} in a Casemate Yoke {Size}'s ball, swinging {FixedMountParts.Swing} deg either way on a Casemate Cradle {Size} inside its armoured collar{(Box ? ", an Ammo Box on the gun" : "")}; the plug's Data 1 fires it";
            case WeaponMount.Spinal:
                return $"A spinal gun designed at a Weapon Designer Console: {AnA(Gun)} in a Spinal Cradle on a 2 m round plug, its breech {ShipWorksParts.CradleD + 0.15:0.0#} m back behind the plug and its barrel out past the face";
            case WeaponMount.Launcher:
            {
                var what = OrdnanceDesign.Parse(Missile, out _) is { } od && Missile != ShippedMissile ? $"{od.DiameterCm} cm missiles of the player's design" : "radar-guided missiles";
                var mag = Hoist && Launcher != "Pylon" ? $", with a Reload Hoist and two magazine racks of {MissileModuleParts.MagazineMost} ({Magazine} on each) under the plate that load it again" : ", no reloads";
                return Launcher switch
                {
                    "Cells" => $"A 3x3 vertical-launch missile battery designed at a Weapon Designer Console: four {what} standing nose up in a deep well behind a hatch each, fired as a salvo by the plug's Data 1{mag}",
                    "Pylon" => $"A 1x3 pylon designed at a Weapon Designer Console: an open rack of {Count} {what} hanging off the plug's face, fired as a salvo by the plug's Data 1; reload it by hand",
                    _ => $"A 2x3 missile battery designed at a Weapon Designer Console: six {what} in an armoured box proud of the hull, two racks of three behind a door each, fired as a salvo by the plug's Data 1{mag}",
                };
            }
        }
        var parts = TurretParts();
        var sz = GunCount == 2 ? "M" : "S";
        var house = parts[1] == null ? "" : CatalogueTurret ? $" in a Gunhouse {sz}" : $" in a {HouseWords[(int)House].ToLowerInvariant()} gunhouse made to {(Twin ? "them" : "it")}";
        var works = (Loader, Ready) switch
        {
            (true, true) => $", with an {LoaderWords} and a ready magazine (an Ammo Container{(ReadyX > 0 ? $" {ReadyDepth:0.0} m deep" : "")}) bolted to its trunk, which turns with the gun{(Twin ? "s" : "")}",
            (true, false) => $", with an {LoaderWords} bolted to its trunk, which turns with the gun{(Twin ? "s" : "")}",
            (false, true) => $", with a ready magazine (an Ammo Container) bolted to its trunk, which turns with the gun{(Twin ? "s" : "")}",
            _ => "",
        };
        var pivot = CatalogueTurret ? $"a Gun Trunnion {sz}" : AnA(PivotWords[(int)Pivot].ToLowerInvariant()) + (Pivot == PivotKind.Fixed ? $" at {ElevMin} deg" : $" ({ElevMin} to {ElevMax} deg)");
        var floor = CatalogueTurret ? RingPart() == $"Turret Ring {sz}" ? $"a Turret Floor and Turret Ring {sz}" : $"a Turret Floor {sz} and a {RingWords}" : $"a turret floor and a {RingWords}";
        return $"A {D} m round turret module designed at a Weapon Designer Console: {guns}{(SpacingCm > 0 && Twin ? $" {SpacingCm} cm apart" : "")} on {pivot}{house}, on {floor}{works}; the plug's Data 1 fires {(Twin ? "them" : "it")}";
    }

    /// <summary>
    /// The module blueprint (call-of-slop-construct-blueprint/1). <paramref name="depth"/> is how deep its socket must be (m; a casemate's
    /// well, a Proud mount's none), for the description; <paramref name="about"/> and <paramref name="by"/> its description's first and
    /// last words.
    /// </summary>
    public string Text(double depth, string? about = null, string by = "") => Mount switch
    {
        WeaponMount.Hardpoint when Fitted => FittedHardpointText(about, by),
        WeaponMount.Casemate when Fitted => FittedCasemateText(depth, about, by),
        WeaponMount.Spinal when Fitted => FittedSpinalText(depth, about, by),
        WeaponMount.Hardpoint => HardpointText(about, by),
        WeaponMount.Casemate => CasemateText(depth, about, by),
        WeaponMount.Spinal => SpinalText(depth, about, by),
        WeaponMount.Launcher => LauncherText(depth, about, by),
        _ => TurretText(depth, about, by),
    };

    private static string Num(double v) => v.ToString("0.0#", CultureInfo.InvariantCulture);
    private static string Step(string part, int on, string socket, string by, string extra = "") => $"    {{ \"part\": \"{part}\", \"on\": {on}, \"socket\": \"{socket}\", \"by\": \"{by}\"{extra} }}";

    private static string Blueprint(string name, string description, string module, List<string> steps, IEnumerable<int> wired, IEnumerable<int> fed) =>
        "{\n" +
        "  \"format\": \"call-of-slop-construct-blueprint/1\",\n" +
        $"  \"name\": \"{name}\",\n" +
        $"  \"description\": \"{description}\",\n" +
        $"  \"module\": {module},\n" +
        "  \"steps\": [\n" + string.Join(",\n", steps) + "\n  ],\n" +
        // the trigger: the plug's Data 1 wired into every gun or rack; the plug's Ammo A fed into every gun
        "  \"wires\": [ " + string.Join(", ", wired.Select(g => $"[0, {g}]")) + " ],\n" +
        "  \"links\": [\n" + string.Join(",\n", fed.Select(g => $"    {{ \"type\": \"feed\", \"from\": 0, \"to\": {g}, \"fromPort\": \"Ammo A\" }}")) + "\n  ]\n" +
        "}\n";

    /// <summary>A square plug's step, its primary set (1 + the tag), so a light gun's mount (a casemate's collar, a pylon's rack) never outweighs it into a Utility module.</summary>
    private string PlugStep(ModTag primary) => $"    {{ \"part\": \"Module Plug {W}x{L}\", \"config\": {{ \"modPrimary\": {1 + (int)primary} }} }}";

    private string SquareModule(string tag) => $"{{ \"w\": {W}, \"l\": {L}, \"primary\": \"{tag}\", \"tags\": [\"{tag}\"] }}";

    private string Words(string about, string fit, string by) => $"{about}. {fit}{(by.Length > 0 ? " " + by : "")}";

    /// <summary>A hardpoint: the guns stand on the plug's face by their bottoms, on its back row (a 2x3's pair side by side).</summary>
    private string HardpointText(string? about, string by)
    {
        var steps = new List<string> { PlugStep(ModTag.Turret) };
        var guns = new List<int>();
        string[] spots = W == 1 ? ["s0.2"] : ["s0.2", "s1.2"]; // (on the back row: a Cannon reaches 1.75 m ahead of its middle and 0.45 m behind it)
        foreach (var spot in spots)
        {
            steps.Add(Kit != null ? Step(KitReceiver(), 0, spot, "bottom", KitConfig()) : Step(Gun, 0, spot, "bottom"));
            guns.Add(steps.Count - 1);
        }
        if (Box)
            foreach (var g in guns.ToArray())
                steps.Add(Kit != null ? Step("Ammo Box", g, "right", "left", Kit.Ammo.Length > 0 ? $", \"config\": {{ \"ammoType\": \"{Kit.Ammo}\" }}" : "") : Step("Ammo Box", g, "top", "bottom")); // (a kit's top takes its optic; the box holds the rounds it is designed to fire)
        if (Kit != null)
            foreach (var g in guns.ToArray())
                KitSteps(steps, g, "left", fitSide: Box ? null : "right");
        return Blueprint(Name, Words(about ?? About(), $"Fit it to a {SocketName} in Proud style, its guns' line clear: they fire along the socket's -z. Run the ship's ammo feed into the plate's Ammo A.", by),
            SquareModule("turret"), steps, guns, guns);
    }

    /// <summary>A casemate: the Casemate Cradle on the plug's middle, its Yoke on the cradle's leaf, the gun on the yoke's breech by its back, pointing out of the plug's face.</summary>
    private string CasemateText(double depth, string? about, string by)
    {
        var steps = new List<string>
        {
            PlugStep(ModTag.Turret),
            Step($"Casemate Cradle {Size}", 0, Middle(W), "base"),
            Step($"Casemate Yoke {Size}", 1, "yoke", "base"),
            Step(Gun, 2, "breech", "back"),
        };
        if (Box)
            steps.Add(Step("Ammo Box", 3, "top", "bottom"));
        return Blueprint(Name, Words(about ?? About(), $"Fit it to a {SocketName} in Well style {Num(depth)} m deep, so the collar's lip meets the hull and the gun points out along the socket's normal: the ship aims it, the ball trims it. Run the ship's ammo feed into the plate's Ammo A.", by),
            SquareModule("turret"), steps, [3], [3]);
    }

    /// <summary>A spinal mount: a Spinal Cradle on the plug's middle, the gun on its breech by its back (the shipped Module Spinal S's text).</summary>
    private string SpinalText(double depth, string? about, string by) =>
        Blueprint(Name, Words(about ?? About(), $"Fit it to a Round Module Socket 2 m in Opening style at least {Num(depth)} m deep at the bow, facing forward: the ship aims it. Run the ship's ammo feed into the plate's Ammo A; the plate's Data 1 fires it.", by),
            "{ \"w\": 2, \"l\": 2, \"round\": true, \"primary\": \"turret\", \"tags\": [\"turret\"] }",
            [
                "    { \"part\": \"Round Module Plug 2 m\" }",
                Step("Spinal Cradle", 0, Middle(2), "base"),
                Step(Gun, 1, "breech", "back"),
            ], [2], [2]);

    /// <summary>A launcher: the box and the cells through the part kit's own writers (MissileModuleParts), the pylon here: one rack on the plug's face, its missiles under it.</summary>
    private string LauncherText(double depth, string? about, string by)
    {
        var mag = Hoist ? " A Reload Hoist beside the socket with its Chute out into the plate's Chute A fills the magazine from the ship." : "";
        switch (Launcher)
        {
            case "Box":
                return MissileModuleParts.BoxBlueprint(Name, Missile, Hoist, Magazine, Words(about ?? About(), $"Fit it to a Module Socket 2x3 in Opening style at least {Num(depth)} m deep, the box's front clear: it fires along the socket's -z.{mag}", ""), by);
            case "Cells":
                return MissileModuleParts.CellsBlueprint(Name, Missile, Hoist, Magazine, Words(about ?? About(), $"Fit it to a Module Socket 3x3 in Opening style at least {Num(depth)} m deep.{mag}", ""), by);
        }
        var steps = new List<string>
        {
            PlugStep(ModTag.Missile),
            Step(MissileModuleParts.RackName(Count), 0, "s0.1", "top", ", \"config\": { \"fireOrder\": 1 }"),
        };
        for (var k = 0; k < Count; k++)
            steps.Add(Step(Missile, 1, $"lug{k}", "lug"));
        var text = Blueprint(Name, Words(about ?? About(), "Fit it to a Module Socket 1x3 in Proud style, under a wing or the hull, its front clear: it fires along the socket's -z.", by),
            SquareModule("missile"), steps, [1], []);
        return text.Replace("  \"links\": [\n\n  ]\n", "  \"links\": []\n");
    }

    /// <summary>
    /// A turret: the plug, the ring on its middle, the floor, the trunnion and gun(s), the trunk's segments, the works on the last one, the
    /// gunhouse; the plug's Data 1 wired into every gun, its Ammo A fed into the ring's Ammo in.
    /// </summary>
    private string TurretText(double depth, string? about, string by)
    {
        var parts = TurretParts(); // (pivot, gunhouse, floor, spacer: catalogue for the shipped build, else made to the gun)
        var steps = new List<string>
        {
            $"    {{ \"part\": \"Round Module Plug {D} m\" }}",
            $"    {{ \"part\": \"{RingPart()}\", \"on\": 0, \"socket\": \"{Middle(D)}\", \"by\": \"base\" }}", // (a sized ring by its pressed key, Pressed.SizedTurret)
            $"    {{ \"part\": \"{parts[2]}\", \"on\": 1, \"socket\": \"top\", \"by\": \"base\" }}",
            Step(parts[0]!, 2, "top", "base", Pivot == PivotKind.Fixed ? $", \"config\": {{ \"min\": {ElevMin}, \"max\": {ElevMin} }}" : ""), // (the elevation pivot: its leaf socket centres the row of guns on the axis; a fixed mount held at its angle)
        };
        string GunStep(int on, string socket, string by) => Kit != null ? Step(KitReceiver(), on, socket, by, KitConfig()) : Step(Gun, on, socket, by);
        steps.Add(GunStep(3, "leaf", "bottom"));
        var guns = new List<int> { 4 };
        for (var k = 1; k < GunCount; k++) // (each next gun on the one before's right side, a spacer between them if they stand apart)
        {
            var on = guns[^1];
            if (parts[3] is { } spacer)
            {
                steps.Add(Step(spacer, on, "right", "left"));
                on = steps.Count - 1;
            }
            steps.Add(GunStep(on, "right", "left"));
            guns.Add(steps.Count - 1);
        }
        // The trunk: segments down the ring's bore under the floor, each by socket (a bare "at" would land on the still side).
        var trunk = $"Turret Trunk {"SML"[Trunk]}";
        var last = 2;
        for (var k = 0; k < Segments; k++)
        {
            steps.Add($"    {{ \"part\": \"{trunk}\", \"on\": {last}, \"socket\": \"{(k == 0 ? "under" : "bottom")}\", \"by\": \"top\" }}");
            last = steps.Count - 1;
        }
        if (Loader) // (across the guns, on the trunk's flat side)
            steps.Add($"    {{ \"part\": \"{LoaderPart()}\", \"on\": {last}, \"socket\": \"+x\", \"by\": \"front\" }}");
        if (Ready) // the ready magazine on the trunk's other side (ConstructWeapons.Autoload): ReadyDepth x 0.7 x 0.8 m, its near face 5 mm off the trunk's face (the container's +x socket, at 0.2), so its middle at 0.195 - depth/2 (-0.105 at the shipped 0.6), its top under the ring's base
            steps.Add($"    {{ \"part\": \"Ammo Container\", \"on\": {last}, \"socket\": \"-x\", \"by\": \"+x\", \"config\": {{ \"sizeX\": {Num(ReadyDepth)}, \"sizeY\": 0.7, \"sizeZ\": 0.8, \"atX\": {Math.Round(0.195 - ReadyDepth / 2, 3).ToString("0.0##", CultureInfo.InvariantCulture)}, \"atY\": 0, \"atZ\": 0, \"material\": \"ammo\"{(Kit is { Ammo.Length: > 0 } ka ? $", \"ammoType\": \"{ka.Ammo}\"" : "")} }} }}");
        if (parts[1] is { } house)
            steps.Add($"    {{ \"part\": \"{house}\", \"on\": 2, \"socket\": \"house\", \"by\": \"base\" }}"); // (the gunhouse last, so the steps the wires name keep their places)
        if (Kit != null) // (a kit's pieces after everything, so no step index moves: the feed on the row's outer sides only)
            for (var k = 0; k < guns.Count; k++)
                KitSteps(steps, guns[k], k == 0 ? "left" : "right", k == 0 || k == guns.Count - 1, TurretFitSide(k, guns.Count));
        return "{\n" +
            "  \"format\": \"call-of-slop-construct-blueprint/1\",\n" +
            $"  \"name\": \"{Name}\",\n" +
            $"  \"description\": \"{about ?? About()}. The trunk{(Loader ? " and its works hang" : " hangs")} back through the plug's hole: fit it to a Round Module Socket {D} m in Opening style at least {depth.ToString("0.0#", CultureInfo.InvariantCulture)} m deep, and run the ship's ammo feed into the plate's Ammo A.{(by.Length > 0 ? " " + by : "")}\",\n" +
            $"  \"module\": {{ \"w\": {D}, \"l\": {D}, \"round\": true, \"primary\": \"turret\", \"tags\": [\"turret\"] }},\n" +
            "  \"steps\": [\n" + string.Join(",\n", steps) + "\n  ],\n" +
            // the trigger: the plug's Data 1 wired into every gun, so a ship's fire signal into the plate's Data 1 fires the turret
            // through the socket's data coupling (ModuleSockets.PassWires), with nothing on the turret to sit in
            "  \"wires\": [ " + string.Join(", ", guns.Select(g => $"[0, {g}]")) + " ],\n" +
            "  \"links\": [\n" +
            "    { \"type\": \"feed\", \"from\": 0, \"to\": 1, \"fromPort\": \"Ammo A\", \"toPort\": \"Ammo in\" }\n" +
            "  ]\n" +
            "}\n";
    }

    /// <summary>A plug's middle socket: a cell's middle on odd sizes, the centre socket on even ones (ModuleSocketParts, ModuleSocketParts.Round).</summary>
    public static string Middle(int d) => d % 2 == 0 ? "tc" : $"s{d / 2}.{d / 2}";

    /// <summary>One shipped weapon module the part kit writes from its design: its design, its blueprint's file (Constructs/Blueprints), its description's words and how deep its socket must be.</summary>
    public sealed record ShippedTurret(WeaponDesign Design, string File, string About, double Depth);

    /// <summary>The shipped turret and spinal modules (the part kit's turret_module writes them), which the designer also offers to start from.</summary>
    public static readonly ShippedTurret[] Shipped =
    [
        // (the works go on the second segment, their tops under the ring's base, so they turn under the race and inside the plug's hole)
        new(new WeaponDesign { Name = "Module Turret S", Size = 'S', Gun = "Autocannon", Segments = 2, Loader = true }, "ModuleTurretS.json",
            "A 2 m round turret module: an Autocannon on a Gun Trunnion S in a Gunhouse S, on a Turret Floor and Turret Ring S, with an Autoloader S bolted to its trunk, which turns with the gun; the plug's Data 1 fires it", 1.25),
        new(new WeaponDesign { Name = "Module Turret M", Size = 'M', TurretGuns = 2, Gun = "Autocannon", Segments = 2, Loader = true, Ready = true }, "ModuleTurretM.json",
            "A 3 m round turret module: twin Autocannons on a Gun Trunnion M in a Gunhouse M, on a Turret Floor and Turret Ring M, with an Autoloader M (it serves both) and a ready magazine (an Ammo Container: the guns' burst, refilled by the ring's hoist) bolted to its trunk, which turns with the guns; the plug's Data 1 fires them", 1.75),
        // (a short spinal mount, weapon assemblies phase 2: the Cannon's breech deep behind the plug, its barrel out past the face)
        new(new WeaponDesign { Name = "Module Spinal S", Mount = WeaponMount.Spinal, Size = 'S', Gun = "Cannon" }, "ModuleSpinalS.json",
            $"A short spinal gun on a 2 m round plug: a Cannon in a Spinal Cradle, its breech {ShipWorksParts.CradleD + 0.15:0.0#} m back behind the plug and its barrel out past the face", 2.5),
    ];

    /// <summary>Designs to start from: guns built from pieces (no shipped blueprint: the designer writes them when sent), and the shipped missile batteries (the missile_module kit writes them through the same writers, MissileModuleParts).</summary>
    public static readonly WeaponDesign[] Starts =
    [
        new() { Name = "Module Turret S Assembled", Size = 'S', Kit = new GunKit { Pattern = "heavy", Calibres = 7, Action = "Autocannon Drive" } },
        new() { Name = "Module Turret M Assembled", Size = 'M', TurretGuns = 2, Ready = true, Kit = new GunKit { Pattern = "heavy", Calibres = 11, Action = "Autocannon Drive", Muzzle = "Gun Muzzle Brake" } },
        new() { Name = "Module Hardpoint S Assembled", Mount = WeaponMount.Hardpoint, Size = 'S', Box = true, Kit = new GunKit { Pattern = "rifle", Calibres = 12, Splitter = WeaponDesign.TwinSplitter, Feed = "Box Magazine", Optic = "Gun Scope" } },
        new() { Name = "Module Hardpoint M Cannons", Mount = WeaponMount.Hardpoint, Size = 'M', Gun = "Cannon", Box = true }, // (the Ship Designer's hull railgun socket's place, brief F: PieceWeapons.HardpointM)
        new() { Name = "Module Missile Box 2x3", Mount = WeaponMount.Launcher, Launcher = "Box" },
        new() { Name = "Module Missile Cells 3x3", Mount = WeaponMount.Launcher, Launcher = "Cells" },
    ];

    public string ToJson()
    {
        var o = new JsonObject
        {
            ["format"] = Format,
            ["name"] = Name,
        };
        switch (Mount)
        {
            case WeaponMount.Turret:
                o["mount"] = new JsonObject { ["kind"] = "turret", ["pivot"] = PivotNames[(int)Pivot], ["min"] = ElevMin, ["max"] = ElevMax, ["gunhouse"] = HouseNames[(int)House] }; // (no size: brief 1, everything follows from the gun)
                if (RingCm != 0) // (written only when widened past what the turret needs)
                    o["mount"]!["ring"] = RingCm;
                if (FitPin != 0)
                    o["mount"]!["fit"] = FitPin;
                if (BustleCm != 0 || ArmourMm != 0 || !Sight || !Hatch || !Vents)
                    o["mount"]!["house"] = new JsonObject { ["bustle"] = BustleCm, ["armour"] = ArmourMm, ["sight"] = Sight, ["hatch"] = Hatch, ["vents"] = Vents };
                o["gun"] = new JsonObject { ["part"] = Kit != null ? Assembly : Gun, ["count"] = GunCount };
                if (SpacingCm != 0)
                    o["gun"]!["spacing"] = SpacingCm;
                if (Kit != null)
                    o["gun"]!["kit"] = Kit.ToJson();
                o["works"] = new JsonObject { ["segments"] = Segments, ["loader"] = Loader, ["ready"] = Ready };
                if (Serves != 0)
                    o["works"]!["serves"] = Serves;
                if (ReadyX != 0)
                    o["works"]!["readySize"] = ReadyX;
                break;
            case WeaponMount.Launcher:
                o["mount"] = new JsonObject { ["kind"] = "launcher", ["launcher"] = Launcher };
                o["missile"] = new JsonObject { ["part"] = Missile, ["stations"] = Count };
                o["works"] = new JsonObject { ["hoist"] = Hoist, ["magazine"] = Magazine };
                break;
            default:
                o["mount"] = Fitted ? new JsonObject { ["kind"] = MountNames[(int)Mount] } // (no size: made to its gun, brief G1)
                    : new JsonObject { ["kind"] = MountNames[(int)Mount], ["size"] = Size.ToString() };
                o["gun"] = new JsonObject { ["part"] = Kit != null ? Assembly : Gun, ["count"] = GunCount };
                if (Fitted && SpacingCm != 0)
                    o["gun"]!["spacing"] = SpacingCm;
                if (Fitted && FitPin != 0)
                    o["mount"]!["fit"] = FitPin;
                if (Kit != null)
                    o["gun"]!["kit"] = Kit.ToJson();
                o["works"] = new JsonObject { ["box"] = Box };
                break;
        }
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
    }

    /// <summary>A design from its JSON, or null with why not in <paramref name="why"/>; a design that reads but can't be written is returned with its refusal in <paramref name="why"/>.</summary>
    public static WeaponDesign? FromJson(string json, out string? why) => FromJson(json, out why, true);

    /// <summary>A design from its JSON; <paramref name="check"/> false reads it without <see cref="Refusal"/> (which may make pressed parts: never off the game thread).</summary>
    public static WeaponDesign? FromJson(string json, out string? why, bool check)
    {
        why = null;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o || (string?)o["format"] != Format)
            {
                why = "not a weapon design";
                return null;
            }
            var mount = o["mount"] as JsonObject;
            var kind = Array.IndexOf(MountNames, (string?)mount?["kind"] ?? "");
            if (kind < 0)
            {
                why = $"its mount is one of {string.Join(", ", MountNames)}";
                return null;
            }
            var size = (string?)mount!["size"] ?? "S";
            var works = o["works"] as JsonObject;
            var gun = o["gun"] as JsonObject;
            var missile = o["missile"] as JsonObject;
            var d = new WeaponDesign
            {
                Name = (string?)o["name"] ?? "",
                Mount = (WeaponMount)kind,
                Size = size.Length == 1 ? size[0] : '?',
                Gunhouse = mount["gunhouse"] is not JsonValue gh || !gh.TryGetValue<bool>(out var ghb) || ghb,
                Gun = (string?)gun?["part"] ?? "",
                Segments = (int?)works?["segments"] ?? 2,
                Loader = (bool?)works?["loader"] ?? true,
                Ready = (bool?)works?["ready"] ?? false,
                Box = (bool?)works?["box"] ?? false,
                Launcher = (string?)mount["launcher"] ?? "Box",
                Missile = (string?)missile?["part"] ?? ShippedMissile,
                Hoist = (bool?)works?["hoist"] ?? true,
                Magazine = (int?)works?["magazine"] ?? 2,
                RingCm = (int?)mount["ring"] ?? 0,
                Serves = (float?)works?["serves"] ?? 0,
                ReadyX = (float?)works?["readySize"] ?? 0,
            };
            if (d.Gun == Assembly && gun?["kit"] is JsonObject kit) // (a gun built from pieces: its whole-gun fallback stays the default; "assembly" with no kit is refused by name)
            {
                d.Kit = GunKit.FromJson(kit);
                d.Gun = "Autocannon";
            }
            d.Count = d.Mount == WeaponMount.Launcher ? (int?)missile?["stations"] ?? PylonMost : (int?)gun?["count"] ?? 1;
            if (d.Mount is WeaponMount.Hardpoint or WeaponMount.Casemate or WeaponMount.Spinal)
            {
                // Brief G1: a fixed mount made to its gun has no size; an older file's "size" M hardpoint carried two guns.
                d.TurretGuns = (int?)gun?["count"] ?? (size == "M" && d.Mount == WeaponMount.Hardpoint ? 2 : 1);
                d.SpacingCm = (int?)gun?["spacing"] ?? 0;
                d.FitPin = (int?)mount["fit"] ?? 0;
            }
            if (d.Mount == WeaponMount.Turret)
            {
                // Brief 1: a turret has no size. An older file's "size" reads as its guns (S one, M a twin pair); its gunhouse flag as Slab or None.
                d.TurretGuns = (int?)gun?["count"] ?? (size == "M" ? 2 : 1);
                d.Size = d.TurretGuns >= 2 ? 'M' : 'S';
                d.SpacingCm = (int?)gun?["spacing"] ?? 0;
                var pv = Array.IndexOf(PivotNames, (string?)mount["pivot"] ?? "cradle");
                d.Pivot = pv < 0 ? (PivotKind)255 : (PivotKind)pv;
                var band = PivotBand(d.Pivot);
                d.ElevMin = (int?)mount["min"] ?? band.Min;
                d.ElevMax = (int?)mount["max"] ?? band.Max;
                var hs = mount["gunhouse"] is JsonValue hv && hv.TryGetValue<string>(out var hn) ? Array.IndexOf(HouseNames, hn) : d.Gunhouse ? 0 : (int)HouseStyle.None;
                d.House = hs < 0 ? (HouseStyle)255 : (HouseStyle)hs;
                d.Gunhouse = d.House != HouseStyle.None;
                d.FitPin = (int?)mount["fit"] ?? 0;
                if (mount["house"] is JsonObject ho)
                {
                    d.BustleCm = (int?)ho["bustle"] ?? 0;
                    d.ArmourMm = (int?)ho["armour"] ?? 0;
                    d.Sight = (bool?)ho["sight"] ?? true;
                    d.Hatch = (bool?)ho["hatch"] ?? true;
                    d.Vents = (bool?)ho["vents"] ?? true;
                }
            }
            why = check ? d.Refusal() : null;
            return d;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            why = e.Message;
            return null;
        }
    }
}
