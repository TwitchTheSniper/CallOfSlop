using System.Globalization;
using CallOfSlop.PartKit;
using CallOfSlop.PartKit.Generators;

namespace CallOfSlop;

/// <summary>
/// Turret pieces made to their gun (Weapon Designer brief 1, 2026-12-05): a pivot, a gunhouse, a floor and a spacer of any size, kind and
/// style, each a named run-time part (<see cref="ConstructPartDef.IsNamedRuntime"/>) whose name is its key: "Turret Piece (pivot ...)",
/// "(house ...)", "(floor ...)", "(spacer ...)", whole millimetres and degrees. Made from its key the first time it is asked for, by the
/// part kit's own generators (ShipWorksParts.Turret.cs) through the part file reader, so it is checked as any part file is; its id this
/// machine's own, its name on the wire (HullLoft.Write/Read) and in saves and blueprints. <see cref="WeaponDesign"/> names them.
/// </summary>
public static class TurretPieces
{
    public const string Prefix = "Turret Piece (";
    private const int MostMm = 20000;
    private static readonly Dictionary<string, ConstructPartDef> Interned = new(StringComparer.Ordinal);

    public static bool IsName(string? name) => name != null && name.StartsWith(Prefix, StringComparison.Ordinal);

    private static string Key(string kind, params int[] v) => $"{Prefix}{kind} {string.Join(' ', v.Select(x => x.ToString(CultureInfo.InvariantCulture)))})";

    public static string PivotKey(in PivotSpec s) => Key("pivot", s.Kind, s.N, s.HalfMm, s.HsMm, s.KPm, s.HpMm, s.LeafZMm, s.GunHMm, s.Min, s.Max, s.ElevKg, s.MantZ0Mm, s.BallRMm);
    public static string HouseKey(in HouseSpec s) => Key("house", s.Style, s.Flags, s.N, s.KPm, s.WiMm, s.WallMm, s.SlotMm, s.RoofMm, s.BackMm, s.FrontMm, s.SlotBackMm, s.LowTopMm, s.LowMm, s.ZsMm);
    public static string FloorKey(in FloorSpec s) => Key("floor", s.Trunk, s.RingRMm, s.FloorRMm, s.ZsMm);
    public static string SpacerKey(in SpacerSpec s) => Key("spacer", s.WMm, s.HMm, s.DMm);

    /// <summary>Is <paramref name="d"/> a turret's elevation pivot (a Gun Trunnion, or a pivot made to its gun)?</summary>
    /// <summary>A spacer between two guns side by side: what finds a gun's ring walks through it as from gun to gun (ConstructWorks.FindMount).</summary>
    public static bool IsSpacer(ConstructPartDef d) => d.IsNamedRuntime && d.Name.StartsWith(Prefix + "spacer ", StringComparison.Ordinal);

    public static bool IsPivot(ConstructPartDef d) => d.Name.StartsWith("Gun Trunnion", StringComparison.Ordinal) || d.Name.StartsWith(Prefix + "pivot ", StringComparison.Ordinal);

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

    /// <summary>The part a key names, made the first time (null: not a turret piece's key, numbers out of range, or the run-time table full).</summary>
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
                "pivot" when Ints(body, 13) is { } v && v[0] is >= 0 and <= 3 && v[1] is >= 1 and <= WeaponDesign.GunsMost && v[2] > 0 && v[4] > 0 && v[5] > 0 && v[7] > 0 && (v[0] == 3 ? v[8] == v[9] && Math.Abs(v[8]) <= 90 : v[8] <= 0 && v[9] >= v[8]) && v[10] > 0
                    => ShipWorksParts.TurretPivot("Turret Piece", new PivotSpec(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12])),
                "house" when Ints(body, 14) is { } v && v[0] is >= 0 and <= 4 && v[2] is >= 1 and <= WeaponDesign.GunsMost && v[3] > 0 && v[4] > 0 && v[5] > 0 && v[7] > 0 && v[8] > v[9]
                    => ShipWorksParts.TurretHouse("Turret Piece", new HouseSpec(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8], v[9], v[10], v[11], v[12], v[13])),
                "floor" when Ints(body, 4) is { } v && v[0] is >= 0 and <= 2 && v[1] > 0 && v[2] > 0
                    => ShipWorksParts.TurretFloor("Turret Piece", new FloorSpec(v[0], v[1], v[2], v[3])),
                "spacer" when Ints(body, 3) is { } v && v[0] >= 10 && v[1] >= 10 && v[2] >= 10
                    => ShipWorksParts.TurretSpacer("Turret Piece", new SpacerSpec(v[0], v[1], v[2])),
                _ => null,
            };
        }
        catch (Exception e) when (e is InvalidOperationException or NullReferenceException or ArgumentException)
        {
            Console.WriteLine($"[turret] REFUSED {key}: the generator failed: {e.GetType().Name}: {e.Message}");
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
            Console.WriteLine($"[turret] REFUSED {key}: {e.Message}");
            return null;
        }
        def.IsNamedRuntime = true;
        def.ExHash = Fnv(key);
        def.PhysicsOnly = true;
        if (string.IsNullOrEmpty(def.PhysicsWhy))
            def.PhysicsWhy = "made to its gun";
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
        Console.WriteLine($"[turret] REFUSED from the wire: {key} can't be made here, a Gun Trunnion S stands in");
        return ConstructParts.Need("Gun Trunnion S").Id;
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
