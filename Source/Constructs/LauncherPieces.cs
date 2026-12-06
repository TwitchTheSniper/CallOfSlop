using System.Globalization;
using CallOfSlop.PartKit;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// Launcher pieces made to their missile (Weapon Designer fixed mounts brief L1, 2026-12-06): a missile box's shell, a missile well and
/// their doors of any size, each a named run-time part whose name is its key: "Launcher Piece (box ...)", "(well ...)", "(door ...)", whole
/// millimetres. Made from its key the first time it is asked for by the part kit's own generator (LauncherPieceParts.cs) through the part
/// file reader, as <see cref="TurretPieces"/> are; its name on the wire (HullLoft.Read) and in saves and blueprints.
/// </summary>
public static class LauncherPieces
{
    public const string Prefix = "Launcher Piece (";
    private const int MostMm = 20000;
    private static readonly Dictionary<string, ConstructPartDef> Interned = new(StringComparer.Ordinal);

    public static bool IsName(string? name) => name != null && name.StartsWith(Prefix, StringComparison.Ordinal);

    private static string Key(string kind, params int[] v) => $"{Prefix}{kind} {string.Join(' ', v.Select(x => x.ToString(CultureInfo.InvariantCulture)))})";

    public static string BoxKey(in LaunchBoxSpec s) => Key("box", s.Cols, s.Rows, s.PitchMm, s.LenMm, s.HangMm, s.RMm, s.PlateMm, s.Doors, s.Flags);
    public static string WellKey(in LaunchWellSpec s) => Key("well", s.Cols, s.Rows, s.PitchMm, s.ColMm, s.MissileMm, s.HangMm, s.RMm, s.PlateMm, s.Hatch, s.FlangeXMm, s.FlangeZMm, s.ZoneMm, s.MinHxMm, s.MinHzMm, s.Flags);
    public static string PopKey(in LaunchPopSpec s) => Key("pwell", s.BoxHxMm, s.BoxHzMm, s.BoxHMm, s.PistonMm, s.PlateMm, s.FlangeXMm, s.FlangeZMm, s.Flags);
    public static string DoorKey(in LaunchDoorSpec s) => s.CellsW > 0 ? Key("door", s.Kind, s.WMm, s.HMm, s.TMm, s.CellsW, s.CellsH) : Key("door", s.Kind, s.WMm, s.HMm, s.TMm);

    private static int[]? Ints(string body, int count)
    {
        var w = body.Split(' ');
        if (w.Length != count)
            return null;
        var v = new int[count];
        for (var i = 0; i < count; i++)
            if (!int.TryParse(w[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v[i]) || Math.Abs(v[i]) > MostMm)
                return null;
        return v;
    }

    /// <summary>The part a key names, made the first time (null: not a launcher piece's key, numbers out of range, or the run-time table full).</summary>
    public static ConstructPartDef? Parse(string key)
    {
        if (!IsName(key) || !key.EndsWith(')') || key.Length > ConstructParts.MaxRuntimeName)
            return null;
        lock (Interned)
        {
            if (Interned.TryGetValue(key, out var have))
            {
                have.Touched = Environment.TickCount64;
                return have;
            }
        }
        var inner = key[Prefix.Length..^1];
        var sp = inner.IndexOf(' ');
        if (sp < 0)
            return null;
        var body = inner[(sp + 1)..];
        Part? p;
        try
        {
            p = inner[..sp] switch
            {
                "box" when Ints(body, 9) is { } v && v[0] is >= 1 and <= ModularRack.MaxSide && v[1] is >= 1 and <= 8 && v[2] >= 50 && v[3] >= 250 && v[4] > 0 && v[5] > 0 && v[6] is >= 5 and <= 500 && v[7] is >= 0 and <= 3
                    => LauncherPieceParts.ShellPart("Launcher Piece", new LaunchBoxSpec(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8])),
                "well" when Ints(body, 15) is { } v && v[0] is >= 1 and <= 16 && v[1] is >= 1 and <= ModularRack.MaxSide && v[2] >= 50 && v[3] >= 100 && v[4] >= 200 && v[5] > 0 && v[6] > 0 && v[7] is >= 5 and <= 500 && v[8] is 0 or 1 && v[9] > 0 && v[10] > 0 && v[11] >= 0
                    => LauncherPieceParts.WellPart("Launcher Piece", new LaunchWellSpec(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13], v[14])),
                "pwell" when Ints(body, 8) is { } v && v[0] >= 100 && v[1] >= 100 && v[2] >= 100 && v[3] >= 100 && v[4] is >= 5 and <= 500 && v[5] > 0 && v[6] > 0
                    => LauncherPieceParts.PopWellPart("Launcher Piece", new LaunchPopSpec(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7])),
                "door" when Ints(body, 4) is { } v && v[0] is >= 0 and <= 4 && v[1] >= 40 && v[2] >= 40 && v[3] >= 5
                    => LauncherPieceParts.DoorPart("Launcher Piece", new LaunchDoorSpec(v[0], v[1], v[2], v[3])),
                "door" when Ints(body, 6) is { } v && v[0] == 4 && v[1] >= 40 && v[2] >= 40 && v[3] >= 5 && v[4] is >= 1 and <= 16 && v[5] is >= 1 and <= 16
                    => LauncherPieceParts.DoorPart("Launcher Piece", new LaunchDoorSpec(v[0], v[1], v[2], v[3], v[4], v[5])),
                _ => null,
            };
        }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException or ArgumentException)
        {
            Console.WriteLine($"[launcher] REFUSED {key}: the generator failed: {e.GetType().Name}: {e.Message}");
            return null;
        }
        if (p == null)
            return null;
        ConstructPartDef def;
        try
        {
            var json = p.Json();
            json["name"] = key;
            json["stage"] = true;
            def = ConstructParts.Parse(PyJson.Dumps(json, 2), key);
        }
        catch (Exception e) when (e is ConstructPartException or InvalidOperationException)
        {
            Console.WriteLine($"[launcher] REFUSED {key}: {e.Message}");
            return null;
        }
        def.IsNamedRuntime = true;
        def.ExHash = Fnv(key);
        def.PhysicsOnly = true;
        if (string.IsNullOrEmpty(def.PhysicsWhy))
            def.PhysicsWhy = "made to its missile";
        lock (Interned)
        {
            if (Interned.TryGetValue(key, out var raced))
                return raced;
            if (!Extrusion.Adopt(def))
                return null;
            Interned[key] = def;
        }
        return def;
    }

    /// <summary>A key from the wire, as this machine's part id: a stand-in, never a dropped packet, when it can't be made.</summary>
    public static ushort ReadWire(string key)
    {
        if (Parse(key) is { } d)
            return d.Id;
        Console.WriteLine($"[launcher] REFUSED from the wire: {key} can't be made here, a Missile Box Shell stands in");
        return ConstructParts.Need("Missile Box Shell").Id;
    }

    /// <summary>(RuntimeParts) Drops the doomed pieces from the key table.</summary>
    internal static void Forget(Func<ConstructPartDef, bool> doomed)
    {
        lock (Interned)
            RuntimeParts.Drop(Interned, doomed);
    }

    private static uint Fnv(string s)
    {
        var h = 2166136261u;
        foreach (var ch in s)
            h = (h ^ ch) * 16777619u;
        return h;
    }
}
