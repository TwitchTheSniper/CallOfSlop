using System.Globalization;
using System.Numerics;
using System.Text;

namespace CallOfSlop;

/// <summary>
/// The blocks of a building in the world (Building Designer brief 3, docs/sandbox/BUILDING-DESIGNER.md "In the world"): each wall, slab,
/// roof, lintel and footing block, each block that isn't a box (a batter, a gable, a splay), each piece that fills an opening (a frame, glass,
/// a cover, a liner, a ring) and each leaf that opens is a named run-time part (<see cref="ConstructPartDef.IsNamedRuntime"/>) whose name is
/// its key: <c>Building Block (box concrete wall 100 x0 y0 z0 x1 y1 z1)</c>, <c>(prism ...)</c>, <c>(piece ...)</c>, <c>(door ...)</c>, every
/// length whole millimetres in the part's frame. The same shape and material is always the same def; it goes on the wire and into saves by
/// its name (HullLoft.Write/Read, ConstructParts.Find), so a joined client and a reloaded world make it again from the key alone.
/// <para>
/// A block's numbers are its material's row in Extrusion.json, by volume: mass (units a m3 times the unit's weight), health (a m3) and armour
/// (a cm of its thinnest side, to the row's most), and the row's depth rule (stopPerM) through its class. A box collides as its box; a prism as
/// its convex hull (the box round it is hidden and stands for nothing). Pieces are thin steel, glass where they are glass. A plot's peg
/// (<see cref="PegKey"/>) is the one real part of a plot before its blocks are fitted: it anchors the body.
/// </para>
/// </summary>
public static class BuildingBlocks
{
    public const string Prefix = "Building Block (";
    public const string PegKey = Prefix + "peg)";
    private const int MostMm = 200_000; // (a block reaches 200 m at most: ConstructParts.MaxPartReach)
    public const int MostPoints = 16; // corners of a prism or a piece in its key
    private const float PieceKgPerM3 = 7850f * 0.25f; // a piece's solid: thin steel round air, a quarter of steel's weight

    private static readonly Dictionary<string, ConstructPartDef> Interned = new(StringComparer.Ordinal);

    public static bool IsName(string? name) => name != null && name.StartsWith(Prefix, StringComparison.Ordinal);

    public static bool IsBlock(ConstructPartDef d) => d.IsNamedRuntime && IsName(d.Name);

    /// <summary>Is <paramref name="c"/> a building (its first part a block or a plot's peg)?</summary>
    public static bool IsBuilding(Construct c) => c.PartCount > 0 && IsBlock(c.DefOf(0));

    // ---- Keys ---------------------------------------------------------------------------------------------------------------

    private static int Mm(double m) => (int)Math.Round(m * 1000);

    private static string Ints(StringBuilder sb, IEnumerable<int> v)
    {
        foreach (var x in v)
            sb.Append(' ').Append(x.ToString(CultureInfo.InvariantCulture));
        return sb.Append(')').ToString();
    }

    /// <summary>A box block: its material, kind, shade (per cent) and its corners in the part's frame (m).</summary>
    public static string BoxKey(string mat, BlockKind kind, int shade, Vector3 lo, Vector3 hi) =>
        Ints(new StringBuilder(Prefix).Append("box ").Append(mat).Append(' ').Append(kind.ToString().ToLowerInvariant()).Append(' ').Append(shade),
            [Mm(lo.X), Mm(lo.Y), Mm(lo.Z), Mm(hi.X), Mm(hi.Y), Mm(hi.Z)]);

    /// <summary>A block that isn't a box: its corners in the part's frame (m).</summary>
    public static string PrismKey(string mat, BlockKind kind, int shade, IEnumerable<Vector3> points) =>
        Ints(new StringBuilder(Prefix).Append("prism ").Append(mat).Append(' ').Append(kind.ToString().ToLowerInvariant()).Append(' ').Append(shade),
            points.SelectMany(p => new[] { Mm(p.X), Mm(p.Y), Mm(p.Z) }));

    /// <summary>A piece: its colour, glass or not, and its corners in the part's frame (m).</summary>
    public static string PieceKey(int hex, bool glass, IEnumerable<Vector3> points) =>
        Ints(new StringBuilder(Prefix).Append("piece ").Append(hex.ToString("x6", CultureInfo.InvariantCulture)).Append(' ').Append(glass ? 1 : 0),
            points.SelectMany(p => new[] { Mm(p.X), Mm(p.Y), Mm(p.Z) }));

    /// <summary>A leaf that opens: its colour, swing (1) or slide (2), the direction, degrees or mm, the hinge (m) and its box (m), part's frame.</summary>
    public static string DoorKey(int hex, int opens, int axis, double amount, Vector3 pivot, Vector3 lo, Vector3 hi) =>
        Ints(new StringBuilder(Prefix).Append("door ").Append(hex.ToString("x6", CultureInfo.InvariantCulture)).Append(' ').Append(opens).Append(' ').Append(axis),
            [opens == 1 ? (int)Math.Round(amount) : Mm(amount), Mm(pivot.X), Mm(pivot.Y), Mm(pivot.Z), Mm(lo.X), Mm(lo.Y), Mm(lo.Z), Mm(hi.X), Mm(hi.Y), Mm(hi.Z)]);

    // ---- Parts --------------------------------------------------------------------------------------------------------------

    /// <summary>The part a key names, made the first time (null: not a block's key, or numbers out of range; logged REFUSED).</summary>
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
        string? json;
        string? why = null;
        try
        {
            json = Json(key, out why);
        }
        catch (FormatException e)
        {
            (json, why) = (null, e.Message);
        }
        if (json == null)
        {
            Console.WriteLine($"[building] REFUSED {key}: {why ?? "not a block's key"}");
            return null;
        }
        ConstructPartDef def;
        try
        {
            def = ConstructParts.Parse(json, key);
        }
        catch (Exception e) when (e is ConstructPartException or InvalidOperationException)
        {
            Console.WriteLine($"[building] REFUSED {key}: {e.Message}");
            return null;
        }
        def.IsNamedRuntime = true;
        def.ExHash = Fnv(key);
        def.PhysicsOnly = true;
        def.PhysicsWhy = "a building's block";
        def.OnBreak = PartBreak.Detach;
        if (key.StartsWith(Prefix + "box ", StringComparison.Ordinal) || key.StartsWith(Prefix + "prism ", StringComparison.Ordinal))
        {
            def.SurfaceOverride = SurfaceRules.OfBulk(key[(key.IndexOf(' ', Prefix.Length) + 1)..].Split(' ')[0]);
            SurfaceRules.Apply(def);
        }
        if (def.Boxes.Length > def.SolidBoxes && def.SolidBoxes == 1 && def.Boxes[0].Hidden)
        {
            // A prism or a shaped piece: its hull collides, the hidden box round it (its mass, bounds and hits) doesn't.
            _ = ConstructHulls.Of(def);
            if (def.Hulls is { Length: > 0 })
                def.HullCovers = [true];
        }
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
        Console.WriteLine($"[building] REFUSED from the wire: {key} can't be made here, a Concrete Wall 2 m stands in");
        return ConstructParts.Need("Concrete Wall 2 m").Id;
    }

    /// <summary>(RuntimeParts) Drops the doomed blocks from the key table.</summary>
    internal static void Forget(Func<ConstructPartDef, bool> doomed)
    {
        lock (Interned)
            RuntimeParts.Drop(Interned, doomed);
    }

    private static int[] Numbers(string[] w, int from, int count)
    {
        if (count >= 0 && w.Length - from != count)
            throw new FormatException($"{w.Length - from} numbers, not {count}");
        var v = new int[w.Length - from];
        for (var i = 0; i < v.Length; i++)
            if (!int.TryParse(w[from + i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v[i]) || Math.Abs(v[i]) > MostMm)
                throw new FormatException($"\"{w[from + i]}\" isn't a length in mm");
        return v;
    }

    private static Vector3[] Points(int[] v)
    {
        if (v.Length % 3 != 0 || v.Length / 3 is < 4 or > MostPoints)
            throw new FormatException($"4 to {MostPoints} corners, as x y z in mm");
        var p = new Vector3[v.Length / 3];
        for (var i = 0; i < p.Length; i++)
            p[i] = new Vector3(v[i * 3], v[i * 3 + 1], v[i * 3 + 2]) / 1000f;
        return p;
    }

    private static string F(float v) => MathF.Round(v, 4).ToString(CultureInfo.InvariantCulture);
    private static string V(Vector3 v) => $"[{F(v.X)},{F(v.Y)},{F(v.Z)}]";
    private static string Hex(int hex) => "#" + hex.ToString("x6", CultureInfo.InvariantCulture);

    private static int Shade(int hex, double f) =>
        ((int)Math.Min(255, (hex >> 16 & 255) * f) << 16) | ((int)Math.Min(255, (hex >> 8 & 255) * f) << 8) | (int)Math.Min(255, (hex & 255) * f);

    private static string Head(string key, string description, string role, string material, float kg, float hp, float armour, int hex, float seconds) =>
        $"{{\"format\":\"call-of-slop-construct-part/1\",\"name\":{System.Text.Json.JsonSerializer.Serialize(key)},\"description\":{System.Text.Json.JsonSerializer.Serialize(description)}," +
        $"\"group\":\"Building\",\"section\":\"Blocks\",\"role\":\"{role}\",\"tool\":\"welder\",\"stage\":true,\"centreSockets\":false," +
        $"\"mass\":{F(Math.Clamp(kg, 0.5f, ConstructParts.MaxPartMass))},\"health\":{(int)Math.Clamp(hp, 10, ConstructParts.MaxPartHealth)},\"armour\":{F(armour)}," +
        $"\"material\":\"{material}\",\"color\":\"{Hex(hex)}\",\"attachSeconds\":{F(Math.Clamp(seconds, 1, 30))}";

    /// <summary>A key's part file, or null with the reason.</summary>
    private static string? Json(string key, out string? why)
    {
        why = null;
        var w = key[Prefix.Length..^1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (w.Length == 0)
            return null;
        switch (w[0])
        {
            case "peg" when w.Length == 1:
                // A surveyor's peg: an orange stake on a little concrete pad, the plot's anchor until its blocks are fitted.
                return Head(key, "A building plot's peg: it holds the plot to the ground until its blocks are fitted.", "foundation", "concrete", 120, 2000, 10, 0xd0782a, 2) +
                    ",\"boxes\":[{\"min\":[-0.2,-0.3,-0.2],\"max\":[0.2,0.05,0.2],\"color\":\"#8e8a80\"},{\"min\":[-0.03,0.05,-0.03],\"max\":[0.03,1.25,0.03]}," +
                    "{\"min\":[-0.035,1.05,-0.035],\"max\":[0.035,1.2,0.035],\"color\":\"#f2efe6\",\"detail\":true}]" + Sock(new Vector3(-0.2f, -0.3f, -0.2f), new Vector3(0.2f, 0.05f, 0.2f)) + "}";
            case "box" or "prism" when w.Length >= 4:
            {
                var mat = ExtrusionTable.Current.FindByName(w[1]);
                if (mat == null)
                {
                    why = $"no Extruder material \"{w[1]}\"";
                    return null;
                }
                if (!Enum.TryParse<BlockKind>(w[2], true, out var kind) || kind == BlockKind.None || !int.TryParse(w[3], NumberStyles.None, CultureInfo.InvariantCulture, out var shade) || shade is < 20 or > 150)
                {
                    why = $"\"{w[2]} {w[3]}\" isn't a kind and a shade";
                    return null;
                }
                var c = BuildingMesh.Colour(kind, w[1]);
                var hex = Shade(c.R << 16 | c.G << 8 | c.B, shade / 100.0);
                var units = RecyclingTable.Current;
                var kgPerM3 = mat.UnitsPerM3 * units.WeightOf(units.IdOf(mat.Material));
                var role = kind is BlockKind.Foundation ? "foundation" : "frame";
                var what = kind.ToString().ToLowerInvariant();
                if (w[0] == "box")
                {
                    var v = Numbers(w, 4, 6);
                    Vector3 lo = new Vector3(v[0], v[1], v[2]) / 1000f, hi = new Vector3(v[3], v[4], v[5]) / 1000f, size = hi - lo;
                    if (size.X < 0.01f || size.Y < 0.01f || size.Z < 0.01f)
                    {
                        why = "a box under 1 cm a side";
                        return null;
                    }
                    var vol = size.X * size.Y * size.Z;
                    var thin = MathF.Min(size.X, MathF.Min(size.Y, size.Z));
                    return Head(key, $"A building's {what} block, {size.X:0.##} by {size.Y:0.##} by {size.Z:0.##} m of {w[1]}.", role, mat.Class, vol * kgPerM3, vol * mat.HealthPerM3,
                            MathF.Min(mat.MaxArmour, mat.ArmourPerCm * thin * 100), hex, 2 + vol * 2) +
                        $",\"boxes\":[{{\"min\":{V(lo)},\"max\":{V(hi)}}}]" + Sock(lo, hi) + "}";
                }
                else
                {
                    var p = Points(Numbers(w, 4, -1));
                    var vol = HullVolume(p);
                    if (vol <= 1e-6f)
                    {
                        why = "a flat prism";
                        return null;
                    }
                    var (lo, hi) = Bounds(p);
                    var thin = MathF.Min(hi.X - lo.X, MathF.Min(hi.Y - lo.Y, hi.Z - lo.Z));
                    return Head(key, $"A building's {what} block that isn't a box, {vol:0.###} m3 of {w[1]}.", role, mat.Class, vol * kgPerM3, vol * mat.HealthPerM3,
                            MathF.Min(mat.MaxArmour, mat.ArmourPerCm * MathF.Max(1, thin * 100)), hex, 2 + vol * 2) + Shaped(lo, hi, p, false) + Sock(lo, hi) + "}";
                }
            }
            case "piece" when w.Length >= 3:
            {
                var hex = int.Parse(w[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                var glass = w[2] == "1";
                var p = Points(Numbers(w, 3, -1));
                var (lo, hi) = Bounds(p);
                var vol = HullVolume(p);
                var mass = glass ? vol * 2500 : vol * PieceKgPerM3;
                var head = Head(key, glass ? "A building's pane of glass." : "A building's fitting: a frame, a cover, a liner or a ring.", "frame", glass ? "glass" : "steel",
                    mass, glass ? Math.Max(30, vol * 900) : Math.Max(60, mass * 3), glass ? 0 : 4, hex, 1.5f);
                return head + (Boxy(p, lo, hi) ? $",\"boxes\":[{{\"min\":{V(lo)},\"max\":{V(hi)}{(glass ? ",\"glass\":true" : "")}}}]" : Shaped(lo, hi, p, glass)) + Sock(lo, hi) + "}";
            }
            case "door" when w.Length == 14:
            {
                var hex = int.Parse(w[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (w[2] is not ("1" or "2") || w[3] is not ("0" or "1" or "2" or "3" or "4" or "5"))
                {
                    why = "a door swings (1) or slides (2) along a direction 0 to 5";
                    return null;
                }
                var v = Numbers(w, 4, 10);
                Vector3 pivot = new Vector3(v[1], v[2], v[3]) / 1000f, lo = new Vector3(v[4], v[5], v[6]) / 1000f, hi = new Vector3(v[7], v[8], v[9]) / 1000f, size = hi - lo;
                if (size.X < 0.01f || size.Y < 0.01f || size.Z < 0.01f)
                {
                    why = "a leaf under 1 cm a side";
                    return null;
                }
                var swing = w[2] == "1";
                var kg = size.X * size.Y * size.Z * PieceKgPerM3;
                var axis = ConstructParts.DirName(byte.Parse(w[3], CultureInfo.InvariantCulture));
                var door = swing
                    ? $"{{\"kind\":\"swing\",\"axis\":\"{axis}\",\"pivot\":{V(pivot)},\"angle\":{v[0]},\"seconds\":1.2,\"hang\":\"hang\"}}"
                    : $"{{\"kind\":\"slide\",\"axis\":\"{axis}\",\"travel\":{F(v[0] / 1000f)},\"seconds\":{F(Math.Clamp(v[0] / 1000f, 1.2f, 6f))},\"hang\":\"hang\"}}";
                return Head(key, swing ? "A building's door leaf." : "A building's sliding leaf or roller shutter.", "door", "steel", kg, Math.Max(120, kg * 3), 8, hex, 2) +
                    $",\"door\":{door},\"boxes\":[{{\"min\":{V(lo)},\"max\":{V(hi)}}}]" + Sock(lo, hi).Replace("\"base\"", "\"hang\"") + "}";
            }
        }
        why = "not a block's key";
        return null;
    }

    /// <summary>A shaped block's boxes: one hidden box round it (its mass, bounds and hits; the hull stands for it in collision) and its hull drawn.</summary>
    private static string Shaped(Vector3 lo, Vector3 hi, Vector3[] p, bool glass)
    {
        // (a hull's box is at least 1 cm each way, as every box is)
        var mid = (lo + hi) * 0.5f;
        var half = Vector3.Max((hi - lo) * 0.5f, new Vector3(0.0051f));
        var sb = new StringBuilder();
        sb.Append($",\"boxes\":[{{\"min\":{V(mid - half)},\"max\":{V(mid + half)},\"hidden\":true}},");
        sb.Append($"{{\"min\":{V(mid - half)},\"max\":{V(mid + half)},\"detail\":true,\"shape\":\"hull\",\"points\":[");
        sb.Append(string.Join(",", p.Select(V)));
        sb.Append(glass ? "],\"glass\":true}]" : "]}]");
        return sb.ToString();
    }

    /// <summary>A block's one socket: the middle of its underside, facing down (what it is set on; welds between blocks are the body's own).</summary>
    private static string Sock(Vector3 lo, Vector3 hi) => $",\"sockets\":[{{\"name\":\"base\",\"at\":{V(new Vector3((lo.X + hi.X) * 0.5f, lo.Y, (lo.Z + hi.Z) * 0.5f))},\"dir\":\"-y\"}}]";

    private static (Vector3 Lo, Vector3 Hi) Bounds(ReadOnlySpan<Vector3> p)
    {
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (var q in p)
        {
            lo = Vector3.Min(lo, q);
            hi = Vector3.Max(hi, q);
        }
        return (lo, hi);
    }

    /// <summary>Is every corner on a corner of the box round them (a piece that is a box: drawn and collided as one)?</summary>
    private static bool Boxy(Vector3[] p, Vector3 lo, Vector3 hi)
    {
        if (p.Length != 8)
            return false;
        static bool On(float v, float a, float b) => MathF.Abs(v - a) < 1e-4f || MathF.Abs(v - b) < 1e-4f;
        return p.All(q => On(q.X, lo.X, hi.X) && On(q.Y, lo.Y, hi.Y) && On(q.Z, lo.Z, hi.Z)) && p.Distinct().Count() == 8;
    }

    /// <summary>The volume of the convex hull of <paramref name="p"/> (its faces from ConvexHull: a fan of tetrahedra from its middle).</summary>
    private static float HullVolume(Vector3[] p)
    {
        if (ConvexHull.Of(p) is not { } h)
            return 0;
        var mid = Vector3.Zero;
        foreach (var v in h.V)
            mid += v;
        mid /= h.V.Length;
        var vol = 0f;
        for (var f = 0; f < h.N.Length; f++)
        {
            var a = h.V[h.FaceIdx[h.FaceStart[f]]];
            for (var i = h.FaceStart[f] + 1; i + 1 < h.FaceStart[f + 1]; i++)
                vol += MathF.Abs(Vector3.Dot(a - mid, Vector3.Cross(h.V[h.FaceIdx[i]] - mid, h.V[h.FaceIdx[i + 1]] - mid))) / 6;
        }
        return vol;
    }

    private static uint Fnv(string s)
    {
        var h = 2166136261u;
        foreach (var ch in s)
            h = (h ^ ch) * 16777619u;
        return h;
    }
}
