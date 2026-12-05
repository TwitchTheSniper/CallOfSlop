using CallOfSlop.PartKit.Generators;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer (weapon assemblies, sheet 11; Sean 2026-11-29: its own screen, on its own console): the use key at a Weapon Designer
/// Console opens it over the match (Program.SandboxWeaponDesigner.cs). Laid out as the Weapon Workbench (Sean, 2026-12-01: "drag pieces on
/// and fully explore the customization"): on the left the gun's pieces to drag onto it (UiWeaponDesignerPieces.cs), in the middle the
/// design in 3D with a ring on each place a piece goes, and the gun's bore, barrel and charge under it; on the right the mount's choices
/// (<see cref="WeaponDesign"/>: size, ring, trunk, autoloader, ready magazine, gunhouse) and its numbers and checks
/// (<see cref="WeaponDesignCheck"/>, run again only when a choice changes). Undo and Redo step back through every change; Start from takes
/// up a shipped turret or one of the player's kept designs. Keep puts it in the player's
/// WeaponDesigns; Send to works asks Program to send its blueprint up from the console with a count, to the nearest Building Station
/// that takes it (Game.SandboxPlanBlueprintSend).
/// </summary>
public sealed partial class Ui
{
    public bool WeaponDesignerOpen { get; private set; }

    /// <summary>The blueprint Send to works asked for (its name, text and how many): Program sends it and sets it back to null.</summary>
    public (string Name, string Text, int Count)? WeaponDesignerSendAsk;

    private WeaponDesign _wd = WeaponDesign.New(WeaponMount.Turret, "My Turret"); // (a new turret's gun is built from pieces)
    private WeaponDesignCheck.Result? _wdCheck;
    private ImInputString? _wdName;
    private int _wdCount = 1;
    private List<WeaponDesign>? _wdKept;
    private string _wdSaid = "";
    private string? _wdSendWhy, _wdSendWhyFor; // (the name's send refusal, asked again only when the name changes)

    private string? WdSendWhy()
    {
        _wdSendWhyFor = _wd.Name;
        return _wdSendWhy = _wd.SendRefusal();
    }

    /// <summary>How many of a design one send may ask for.</summary>
    public const int WeaponSendMost = 20;

    public void OpenWeaponDesigner()
    {
        _wdMissiles = null;
        _wdBase ??= _wd.Copy();
        WdDragCancel();
        WeaponDesignerOpen = true;
        WeaponDesignerSendAsk = null;
        _wdKept = null;
        _wdCheck = null;
        _wdSaid = "";
        _wdName ??= new ImInputString(WeaponDesign.MaxName + 1);
        ImGuiSafe.SetInput(_wdName, _wd.Name);
    }

    public void CloseWeaponDesigner()
    {
        WeaponDesignerOpen = false;
        _wdKept = null;
        WeaponPreview.Forget();
    }

    private void WdUse(WeaponDesign d)
    {
        _wd = d.Copy();
        _wdKitKept = null; // (pieces a whole gun set aside belong to the design left)
        _wdSaid = "";
        WdChanged();
        if (_wdName != null)
            ImGuiSafe.SetInput(_wdName, _wd.Name);
    }

    private void WdStartList()
    {
        _wdKept ??= WeaponDesignStore.List();
        {
            var n = 0;
            foreach (var s in WeaponDesign.Shipped)
            {
                ImGui.PushID(n++);
                if (ImGui.Selectable(s.Design.Name))
                {
                    var d = s.Design.Copy();
                    d.Name = s.Design.Name.Replace("Module ", "My ", StringComparison.Ordinal);
                    WdUse(d);
                }
                ImGui.PopID();
                ImGui.SameLine();
                ImGui.TextColored(ThDim, "shipped"u8);
            }
            foreach (var s in WeaponDesign.Starts)
            {
                ImGui.PushID(n++);
                if (ImGui.Selectable(s.Name))
                {
                    var d = s.Copy();
                    d.Name = s.Name.Replace("Module ", "My ", StringComparison.Ordinal);
                    WdUse(d);
                }
                ImGui.PopID();
                ImGui.SameLine();
                ImGui.TextColored(ThDim, "shipped"u8);
            }
            foreach (var d in _wdKept)
            {
                ImGui.PushID(n++);
                if (ImGui.Selectable(d.Name))
                    WdUse(d);
                ImGui.PopID();
                ImGui.SameLine();
                ImGui.TextColored(ThDim, "my designs"u8);
            }
        }
    }

    private static readonly (string Label, string Tip)[] WdMounts =
    [
        ("Turret", "A ring on a round plug: the guns turn all the way round, their works hang through the socket's opening."),
        ("Hardpoint", "Guns bolted straight onto a square plug, proud of the hull: the ship aims them. Cheap and light."),
        ("Casemate", "A gun in an armoured collar sunk in a Well socket, its ball swinging it 15 deg either way: broadside guns."),
        ("Spinal", "A gun in a Spinal Cradle along the ship's axis, through a round socket at the bow: the ship aims it."),
        ("Launcher", "Missiles: an armoured box, a well of vertical cells, or an open pylon rack, with or without its reloads."),
    ];

    private GunKit? _wdKitKept; // (the pieces a Whole gun click set aside, so a click back finds them)

    // The action list's fire rates at the kit's bore (the builder's numbers and the pressed receiver's law: WeaponDesign.KitRpm), kept until a choice that moves them changes.
    private (string, int, int, string, int) _wdRpmFor;
    private readonly Dictionary<string, int> _wdRpm = [];

    private int WdRpm(string action)
    {
        var k = _wd.Kit!;
        var key = (k.Pattern, _wd.KitBoreMm, k.Barrels, $"{k.Feed}|{k.Barrel}|{k.Splitter}|{k.Fitting}|{k.Ammo}|{k.Muzzle}", k.Charge);
        if (key != _wdRpmFor)
        {
            _wdRpmFor = key;
            _wdRpm.Clear();
        }
        if (!_wdRpm.TryGetValue(action, out var rpm))
            _wdRpm[action] = rpm = _wd.KitRpm(action);
        return rpm;
    }

    // What the kit's lines show, worked out again only after a choice changes (WdChoices clears _wdKitSeen) or another design is taken up, never each frame.
    private List<int> _wdBores = [], _wdSeatBores = []; // (mm: every bore the Receiver die presses for the pattern, and those the mount's seat takes)
    private string _wdBoreText = "", _wdBoreMore = "";
    private float _wdBoreTyped = -1;

    private (int Least, int Most) _wdLengths;
    private string _wdActionNow = "", _wdBuiltOf = "", _wdBarrelM = "";
    private GunKit? _wdKitSeen;

    /// <summary>The designer's tooltips, wrapped (brief 2: a long one ran off the screen).</summary>
    private void WdTip(ImString t) => ImGuiSafe.WrappedTooltip(t, 420 * _scale);

    private void WdKitLines(GunKit k)
    {
        if (ReferenceEquals(_wdKitSeen, k))
            return;
        _wdKitSeen = k;
        _wdBores = WeaponDesign.PressBoresMm(k.Pattern);
        _wdSeatBores = _wd.KitBoresTaken(); // (from a 1 mm receiver: Sean 2026-12-05, its numbers keep moving the whole way)
        _wdBoreText = ImGuiSafe.EscapeString($"{WeaponDesign.BarrelBoreWords(WeaponDesign.BarrelBoreMm(k.Pattern, _wd.KitBoreMm))} (receiver {WeaponDesign.BoreWords(_wd.KitBoreMm)})"
            + (_wdSeatBores.Contains(_wd.KitBoreMm) ? "" : " - too big here"));
        _wdBoreMore = _wdSeatBores.Count > 0 && _wdBores.Count > 0 && _wdBores[^1] > _wdSeatBores[^1]
            ? $"Bigger bores need a bigger mount: {(_wd.Mount == WeaponMount.Turret ? (_wd.FitPin > 0 ? $"the {_wd.FitPin} m socket pin stops it here" : "past this, the turret outgrows a 4 m socket") : $"a {WeaponDesign.MountNames[(int)_wd.Mount]} takes up to {WeaponDesign.BoreWords(_wdSeatBores[^1])}; a turret takes more")}." : "";
        _wdLengths = _wd.KitLengths();
        _wdActionNow = $"{(k.Action.Length > 0 ? k.Action : "Stock action")}: {WdRpm(k.Action)} rpm";
        _wdBarrelM = $"{_wd.KitBarrelM:0.00} m";
        _wdBuiltOf = $"Built of{(_wd.GunCount > 1 ? $" (each of {_wd.GunCount} guns)" : "")}: {string.Join(", ", _wd.KitPartNames().Select(WeaponDesign.PieceWords))}.";
    }

    private static readonly string[] WdPivotTips =
    [
        "Trunnion cradle: the guns lift on side pins in a cradle, -10 to 70 deg. The shipped turrets' pivot.",
        "High-angle fork: tall fork arms let the guns lift to 90 deg for anti-air, at more weight and torque.",
        "Ball mantlet: each gun swings in a ball in an armoured front plate, -10 to 20 deg, well protected and short.",
        "Fixed elevation: no pivot motor; the guns are held at one angle and the turret only turns.",
    ];

    private static readonly string[] WdHouseTips =
    [
        "Slab: upright walls and a flat roof, the shipped gunhouse's look.",
        "Wedge: a long sloped glacis at the front, the sides running under it.",
        "Faceted: the roof edges and front corners cut away, the cheeks angled in.",
        "Shield: a front plate and cheeks only, open behind.",
        "Low mount: a sloped armoured skirt up to the pivot, the guns and mantlet open above.",
        "None: the guns and pivot bare on the floor, lightest.",
    ];

    private List<(string Name, string Key)>? _wdMissiles;

    // ---- Stat bars (brief 3: the Workbench's bars, with the trial's values while a piece is dragged over the gun) ----------------------

    private WeaponDesign? _wdTrialCheckOf;
    private WeaponDesignCheck.Result? _wdTrialCheck;

    /// <summary>The dragged piece's trial design built and read (once per piece and design), or null when nothing is dragged or it doesn't build.</summary>
    private WeaponDesignCheck.Result? WdTrialCheck()
    {
        if (!_wdDragging || WdTrial() is not { } t)
            return null;
        if (!ReferenceEquals(t, _wdTrialCheckOf))
        {
            _wdTrialCheckOf = t;
            _wdTrialCheck = WeaponDesignCheck.Run(t);
        }
        return _wdTrialCheck is { Refused: null, Guns.Count: > 0 } ? _wdTrialCheck : null;
    }

    /// <summary>
    /// A bar on a log scale from <paramref name="lo"/> to <paramref name="hi"/>, as the Workbench's (WbBar): grey now, and while a piece is
    /// dragged the change in green or red, with the trial's own number in its colour and the change after it ("255 a shot +236%").
    /// </summary>
    private void WdBar(string label, float now, float? then, float lo, float hi, string fmt, bool higherIsBetter)
    {
        float Fill(float v) => v <= lo ? 0.02f : Math.Clamp(MathF.Log(v / lo) / MathF.Log(hi / lo), 0.02f, 1f);
        var dl = ImGui.GetWindowDrawList();
        var p0 = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        ImGui.Dummy(new float2(w, 20 * _scale));
        var (labelW, valueW) = (78 * _scale, 150 * _scale);
        DlText(dl, new float2(p0.X, p0.Y + 2 * _scale), Dim8, label);
        var b0 = new float2(p0.X + labelW, p0.Y + 6 * _scale);
        var bw = MathF.Max(20 * _scale, w - labelW - valueW);
        var b1 = b0 + new float2(bw, 8 * _scale);
        dl.AddRectFilled(b0, b1, new ImColor8(40, 43, 52, 255), 3 * _scale);
        var a = Fill(now);
        var changed = then is { } tv && MathF.Abs(tv - now) > MathF.Max(1e-3f, MathF.Abs(now) * 0.005f);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (changed)
        {
            var t = then!.Value;
            var c = Fill(t);
            var better = higherIsBetter ? t > now : t < now;
            dl.AddRectFilled(b0, new float2(b0.X + bw * MathF.Min(a, c), b1.Y), new ImColor8(200, 202, 210, 255), 3 * _scale);
            if (MathF.Abs(c - a) > 1e-4f)
                dl.AddRectFilled(new float2(b0.X + bw * MathF.Min(a, c), b0.Y), new float2(b0.X + bw * MathF.Max(a, c), b1.Y), better ? Green8 : Red8, 0);
            var txt = t.ToString(fmt, inv);
            DlText(dl, new float2(b1.X + 8 * _scale, p0.Y + 2 * _scale), better ? Green8 : Red8, txt);
            var ch = StatBars.Change(MathF.Max(now, 1e-3f), t);
            if (ch.Length > 0)
                DlText(dl, new float2(b1.X + 8 * _scale + ImGui.CalcTextSize(txt).X + 6 * _scale, p0.Y + 2 * _scale), better ? Green8 : Red8, ch);
        }
        else
        {
            dl.AddRectFilled(b0, new float2(b0.X + bw * a, b1.Y), new ImColor8(200, 202, 210, 255), 3 * _scale);
            DlText(dl, new float2(b1.X + 8 * _scale, p0.Y + 2 * _scale), White8, now.ToString(fmt, inv));
        }
    }

    private void WdStatBars(WeaponDesignCheck.Result r, WeaponDesignCheck.Result? t)
    {
        var g = r.Guns[0];
        WeaponDesignCheck.GunLine? h = t != null ? t.Guns[0] : null;
        var n = Math.Max(1, r.Guns.Count);
        float Dps(WeaponDesignCheck.GunLine x) => x.Damage * x.Rpm / 60f;
        WdBar("Damage", g.Damage, h?.Damage, 0.01f, 3000, "0.### a shot", true); // (a fine bore's numbers keep moving: Sean 2026-12-05)
        WdBar("Fire rate", g.Rpm, h?.Rpm, 10, 120000, "0 rpm", true);
        WdBar("DPS", Dps(g) * n, h is { } hd ? Dps(hd) * Math.Max(1, t!.Guns.Count) : null, 1, 20000, "0.# a s", true);
        // (brief 4: the gun's own load, so a receiver dragged over shows its change; a ready magazine's share on its own bar)
        WdBar("Load", g.Ready ? g.OwnMag : g.Mag, h is { } hm ? (hm.Ready ? hm.OwnMag : hm.Mag) : null, 1, 100000, "0 rounds", true);
        if (g.Ready)
            WdBar("Ready mag", g.Mag, h?.Mag, 1, 5000, "0 a gun", true);
        WdBar("Reload", MathF.Max(0.05f, g.Reload), h is { } hr ? MathF.Max(0.05f, hr.Reload) : null, 0.05f, 60, "0.0 s", false);
        WdBar("Reach", g.Range, h?.Range, 50, 2000, "0 m", true);
        WdBar("Spread", MathF.Max(0.01f, g.SpreadDeg), h is { } hs ? MathF.Max(0.01f, hs.SpreadDeg) : null, 0.05f, 10, "0.00 deg", false);
        WdBar("Kick", MathF.Max(0.1f, g.Kick), h is { } hk ? MathF.Max(0.1f, hk.Kick) : null, 0.5f, 5000, "0 N s", false);
        if (r.TurnDegS > 0) // (the ring's speed: how fast the turret comes round on a target)
            WdBar("Turns", r.TurnDegS, t is { TurnDegS: > 0 } ? t.TurnDegS : null, 5, 180, "0 deg/s", true);
        WdBar("Gun mass", MathF.Max(0.1f, r.GunMass), t != null ? MathF.Max(0.1f, t.GunMass) : null, 1, 20000, "0 kg", false);
        // (brief 2's look check: a big gun's own load is a handful; with a ready magazine it fires its share of that first)
        if (g.Reload <= 0)
            ImGui.TextColored(ThDim, "Fed as it fires: no reload."u8);
        if (g.Problem.Length > 0)
            ImGuiSafe.TextColoredWrapped(ThBad, $"The gun: {g.Problem}.");
    }
}
