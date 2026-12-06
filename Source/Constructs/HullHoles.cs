using System.Globalization;
using System.Numerics;
using System.Text;

namespace CallOfSlop;

/// <summary>
/// Holes through parts (Karl, 2026-11-18: a boarding cutter takes a door-sized hole out of a hull piece's mesh and collision, so you
/// see space through it and walk through the gap; the phase 0 spike of "Punching holes through capital ships", draft PR 201,
/// docs/sandbox/design/hull-holes-spike.md, is where the cut was first tried). Used by the breaching cutter (ConstructBreach.cs).
/// <para>
/// A holed part is a named run-time part (<see cref="ConstructPartDef.IsNamedRuntime"/>, as a cut panel or a pressed part is): its key is
/// <c>Holed (Zero Day Upper Fore Hull Port 1 | x,y,z,dx,dy,dz,ux,uy,uz,w,h,l;...)</c>, the file part's name, then each hole as a
/// rectangular tunnel (an "r" first: a round one, <see cref="Hole.Round"/>) in the part's own frame: the middle of its mouth (cm), the way in (thousandths), its up (thousandths), its half
/// width and half height (cm) and its depth (cm). Every machine makes the same part from the key, so saves, blueprints and the wire
/// (after <see cref="Extrusion.WireMark"/> and <see cref="HullLoft.WireKind"/>, as text) carry it with nothing new.
/// </para>
/// <para>
/// The cut, per box: a plain box (solid, hidden or drawn) loses the tunnel along the axis it runs down most, as up to four boxes round
/// it (the slices of the box before and past the tunnel's depth stay whole); a thin hull facet (<c>"shape": "hull"</c>, the ships'
/// skin, which collides since PR 275) is cut in its own plane into up to four convex facets round the opening; any other shaped detail
/// the tunnel reaches is left out. A part keeps its sockets, health and links; its mass goes with the solid volume left.
/// </para>
/// </summary>
public static class HullHoles
{
    public const string Prefix = "Holed (";
    private const string Split = " | ";

    /// <summary>Holes a part may take (the key holds them all).</summary>
    public const int MaxHoles = 4;

    /// <summary>A hull facet thinner than this share of its narrower side, and than <see cref="ThinMax"/>, is cut as a sheet.</summary>
    private const float ThinShare = 0.3f, ThinMax = 0.6f;

    /// <summary>A piece thinner than this (m) is left out.</summary>
    private const float MinPiece = 0.004f;

    /// <summary>One hole: a rectangular tunnel in the part's frame.</summary>
    public readonly record struct Hole(int X, int Y, int Z, short Dx, short Dy, short Dz, short Ux, short Uy, short Uz, ushort W, ushort H, ushort L)
    {
        public Vector3 Origin => new Vector3(X, Y, Z) / 100f;
        public Vector3 Dir => Vector3.Normalize(new Vector3(Dx, Dy, Dz));
        public float HalfW => W / 100f;
        public float HalfH => H / 100f;
        public float Depth => L / 100f;

        /// <summary>Its up, square to its way in.</summary>
        public Vector3 Up
        {
            get
            {
                var d = Dir;
                var u = new Vector3(Ux, Uy, Uz);
                u -= d * Vector3.Dot(u, d);
                if (u.LengthSquared() < 1e-6f)
                    u = MathF.Abs(d.Y) < 0.9f ? Vector3.UnitY - d * d.Y : Vector3.UnitX - d * d.X;
                return Vector3.Normalize(u);
            }
        }

        /// <summary>
        /// A lined hole (a socket's well, Sean 2026-11-22: the cut's sides through the hull's thickness): four walls from <see cref="LineFrom"/>
        /// to <see cref="LineTo"/> cm down the tunnel, their inner faces <see cref="LineIn"/> cm inside its sides, <see cref="Sleeve.Wall"/> thick.
        /// Three more numbers on the hole's own entry, where a separate <see cref="Sleeve"/> took some 80 characters and pushed a deck with
        /// a second well past <see cref="ConstructParts.MaxRuntimeName"/>. <see cref="LineIn"/> 0: not lined.
        /// </summary>
        public ushort LineFrom { get; init; }
        public ushort LineTo { get; init; }
        public ushort LineIn { get; init; }
        public bool Lined => LineIn > 0 && LineTo > LineFrom;

        /// <summary>
        /// A round hole (Sean, 2026-12-01: "circular holes cut in a ship, visually round, clipping right; the collider may stay boxes"): the
        /// tunnel's cross-section is the ellipse of half sizes <see cref="HalfW"/> and <see cref="HalfH"/> (a circle when they match), drawn as
        /// a polygon of <see cref="RoundHoles.Sides"/> sides. Its key entry starts with <see cref="RoundMark"/>.
        /// </summary>
        public bool Round { get; init; }

        public const char RoundMark = 'r';

        /// <summary>
        /// A torn hole (damage look brief D, Sean 2026-12-06): a blast's or a big round's hole in a Ship Designer element, round to its colliders
        /// as a <see cref="Round"/> one is, drawn with a ragged outline, scorch and a rim of torn metal bent the way it went (along <see cref="Dir"/>:
        /// in where it went in, out where it came out; DesignParts.Torn.cs). The rim is drawn only. Its key entry starts with <see cref="TornMark"/>.
        /// </summary>
        public bool Torn { get; init; }

        public const char TornMark = 't';

        /// <summary>The tunnel alone (no lining): what says two entries are the same cut.</summary>
        public string TunnelText => string.Create(CultureInfo.InvariantCulture, $"{(Torn ? TornMark.ToString() : Round ? RoundMark.ToString() : "")}{X},{Y},{Z},{Dx},{Dy},{Dz},{Ux},{Uy},{Uz},{W},{H},{L}");

        public string Text => Lined ? string.Create(CultureInfo.InvariantCulture, $"{TunnelText},{LineFrom},{LineTo},{LineIn}") : TunnelText;

        /// <summary>This hole lined from <paramref name="from"/> to <paramref name="to"/> m down it, the walls' inner faces <paramref name="inset"/> m inside its sides.</summary>
        public Hole WithLining(float from, float to, float inset)
        {
            static ushort C(float v) => (ushort)Math.Clamp((int)MathF.Round(v * 100), 0, 4000);
            var a = C(MathF.Max(from, 0));
            var b = C(MathF.Min(to, Depth + 2f));
            var i = (ushort)Math.Clamp((int)MathF.Round(inset * 100), 1, Math.Max(1, Math.Min(W, H) - 1));
            return b > a ? this with { LineFrom = a, LineTo = b, LineIn = i } : this;
        }

        /// <summary>Do this and <paramref name="o"/> start at one mouth and run down one line at one size (a socket's well cut again at another depth)?</summary>
        public bool SameLine(in Hole o) =>
            Dx == o.Dx && Dy == o.Dy && Dz == o.Dz && Ux == o.Ux && Uy == o.Uy && Uz == o.Uz && W == o.W && H == o.H && Round == o.Round && Torn == o.Torn
            && Math.Abs(X - o.X) <= 1 && Math.Abs(Y - o.Y) <= 1 && Math.Abs(Z - o.Z) <= 1;

        public static Hole Of(Vector3 origin, Vector3 dir, Vector3 up, float halfW, float halfH, float depth, bool round = false)
        {
            dir = Vector3.Normalize(dir);
            up = Vector3.Normalize(up);
            static short T(float v) => (short)Math.Clamp((int)MathF.Round(v * 1000), -1000, 1000);
            static ushort C(float v) => (ushort)Math.Clamp((int)MathF.Round(v * 100), 1, 2000);
            return new Hole((int)MathF.Round(origin.X * 100), (int)MathF.Round(origin.Y * 100), (int)MathF.Round(origin.Z * 100),
                T(dir.X), T(dir.Y), T(dir.Z), T(up.X), T(up.Y), T(up.Z), C(halfW), C(halfH), C(depth)) { Round = round };
        }

        public static bool TryParse(string s, out Hole h)
        {
            h = default;
            var round = s.Length > 0 && s[0] == RoundMark;
            var torn = s.Length > 0 && s[0] == TornMark;
            var f = (round || torn ? s[1..] : s).Split(',');
            if (f.Length is not (12 or 15))
                return false;
            Span<int> v = stackalloc int[15];
            for (var i = 0; i < f.Length; i++)
                if (!int.TryParse(f[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v[i]))
                    return false;
            for (var i = 3; i < 9; i++)
                if (Math.Abs(v[i]) > 1000)
                    return false;
            if (v[3] == 0 && v[4] == 0 && v[5] == 0)
                return false;
            for (var i = 9; i < 12; i++)
                if (v[i] < 1 || v[i] > 2000)
                    return false;
            if (Math.Abs(v[0]) > 40000 || Math.Abs(v[1]) > 40000 || Math.Abs(v[2]) > 40000)
                return false;
            h = new Hole(v[0], v[1], v[2], (short)v[3], (short)v[4], (short)v[5], (short)v[6], (short)v[7], (short)v[8], (ushort)v[9], (ushort)v[10], (ushort)v[11]) { Round = round, Torn = torn };
            if (f.Length == 15)
            {
                if (v[12] < 0 || v[13] <= v[12] || v[13] > 4000 || v[14] < 1 || v[14] >= Math.Min(v[9], v[10]))
                    return false;
                h = h with { LineFrom = (ushort)v[12], LineTo = (ushort)v[13], LineIn = (ushort)v[14] };
            }
            return true;
        }
    }

    /// <summary>
    /// A seal sleeve (Karl, 2026-11-18: the Limpet's door-shaped seal ring): a rectangular tube lofted from one opening to another in
    /// the part's frame, four walls a few centimetres thick, drawn and colliding as hull plates, so nothing outside shows between a
    /// boarding pod's door and the hole it cut. Each end: its middle (cm), its across and its up (thousandths), its inner half width and
    /// half height (cm). Its key text starts with "s".
    /// </summary>
    public readonly record struct Sleeve(int Ax, int Ay, int Az, short Aux, short Auy, short Auz, short Avx, short Avy, short Avz, ushort Aw, ushort Ah,
        int Bx, int By, int Bz, short Bux, short Buy, short Buz, short Bvx, short Bvy, short Bvz, ushort Bw, ushort Bh)
    {
        public const char Mark = 's';
        public const float Wall = 0.05f; // m: its walls' thickness, outward of its opening

        public string Text => string.Create(CultureInfo.InvariantCulture,
            $"{Mark}{Ax},{Ay},{Az},{Aux},{Auy},{Auz},{Avx},{Avy},{Avz},{Aw},{Ah},{Bx},{By},{Bz},{Bux},{Buy},{Buz},{Bvx},{Bvy},{Bvz},{Bw},{Bh}");

        public static Sleeve Of(Vector3 a, Vector3 aAcross, Vector3 aUp, float aHalfW, float aHalfH, Vector3 b, Vector3 bAcross, Vector3 bUp, float bHalfW, float bHalfH)
        {
            static int M(float v) => (int)MathF.Round(v * 100);
            static short T(float v) => (short)Math.Clamp((int)MathF.Round(v * 1000), -1000, 1000);
            static ushort C(float v) => (ushort)Math.Clamp((int)MathF.Round(v * 100), 1, 2000);
            aAcross = Vector3.Normalize(aAcross);
            aUp = Vector3.Normalize(aUp);
            bAcross = Vector3.Normalize(bAcross);
            bUp = Vector3.Normalize(bUp);
            return new Sleeve(M(a.X), M(a.Y), M(a.Z), T(aAcross.X), T(aAcross.Y), T(aAcross.Z), T(aUp.X), T(aUp.Y), T(aUp.Z), C(aHalfW), C(aHalfH),
                M(b.X), M(b.Y), M(b.Z), T(bAcross.X), T(bAcross.Y), T(bAcross.Z), T(bUp.X), T(bUp.Y), T(bUp.Z), C(bHalfW), C(bHalfH));
        }

        public static bool TryParse(string s, out Sleeve v)
        {
            v = default;
            if (s.Length < 2 || s[0] != Mark)
                return false;
            var f = s[1..].Split(',');
            if (f.Length != 22)
                return false;
            Span<int> n = stackalloc int[22];
            for (var i = 0; i < 22; i++)
                if (!int.TryParse(f[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i]))
                    return false;
            for (var e = 0; e < 2; e++)
            {
                var o = e * 11;
                for (var i = 0; i < 3; i++)
                    if (Math.Abs(n[o + i]) > 40000)
                        return false;
                for (var i = 3; i < 9; i++)
                    if (Math.Abs(n[o + i]) > 1000)
                        return false;
                if (n[o + 3] == 0 && n[o + 4] == 0 && n[o + 5] == 0 || n[o + 6] == 0 && n[o + 7] == 0 && n[o + 8] == 0)
                    return false;
                if (n[o + 9] is < 1 or > 2000 || n[o + 10] is < 1 or > 2000)
                    return false;
            }
            v = new Sleeve(n[0], n[1], n[2], (short)n[3], (short)n[4], (short)n[5], (short)n[6], (short)n[7], (short)n[8], (ushort)n[9], (ushort)n[10],
                n[11], n[12], n[13], (short)n[14], (short)n[15], (short)n[16], (short)n[17], (short)n[18], (short)n[19], (ushort)n[20], (ushort)n[21]);
            return true;
        }

        /// <summary>End <paramref name="e"/>'s (0: A, 1: B) corner <paramref name="k"/> (0..3 round it), grown by <paramref name="grow"/> m.</summary>
        public Vector3 Corner(int e, int k, float grow)
        {
            Vector3 mid, u, v;
            float w, h;
            if (e == 0)
                (mid, u, v, w, h) = (new Vector3(Ax, Ay, Az) / 100f, new Vector3(Aux, Auy, Auz), new Vector3(Avx, Avy, Avz), Aw / 100f, Ah / 100f);
            else
                (mid, u, v, w, h) = (new Vector3(Bx, By, Bz) / 100f, new Vector3(Bux, Buy, Buz), new Vector3(Bvx, Bvy, Bvz), Bw / 100f, Bh / 100f);
            u = Vector3.Normalize(u);
            v -= u * Vector3.Dot(v, u);
            v = Vector3.Normalize(v);
            float su = k is 1 or 2 ? 1 : -1, sv = k >= 2 ? 1 : -1;
            return mid + u * (su * (w + grow)) + v * (sv * (h + grow));
        }
    }

    private sealed record Made(ConstructPartDef Base, Hole[] Holes, Sleeve[] Sleeves);

    /// <summary>The tables, made on the first hole (a nested class, so a sweep or a look before any hole allocates nothing).</summary>
    private static class Store
    {
        internal static readonly Dictionary<string, ConstructPartDef?> Interned = new(StringComparer.Ordinal);
        internal static readonly Dictionary<ConstructPartDef, Made> Info = new();
        internal static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal); // (why a key interned as null was refused: asked again, it says so, not "the cut failed")
    }

    /// <summary>Set by the first <see cref="Parse"/>: until then there is nothing to look up or forget.</summary>
    private static volatile bool _used;

    /// <summary>Counts for a check: parts made, the time it took, pieces left out, refusals.</summary>
    public static int DefsMade, Refused, PiecesDropped, FacetsCut, BoxesCut;
    public static double BuildMs;

    /// <summary>Why the last <see cref="WithHole"/> or <see cref="Parse"/> gave nothing ("misses": the tunnel reaches none of its boxes).</summary>
    [ThreadStatic] public static string? LastRefusal;

    public const string Misses = "misses";
    public const string NothingLeft = "nothing would be left of it";

    /// <summary>The file part a part was holed from (itself when it has no holes).</summary>
    public static ConstructPartDef BaseOf(ConstructPartDef d)
    {
        if (!_used)
            return d;
        lock (Store.Interned)
            return Store.Info.TryGetValue(d, out var m) ? m.Base : d;
    }

    /// <summary>The holes a part has (none for a whole part).</summary>
    public static Hole[] HolesOf(ConstructPartDef d)
    {
        if (!_used)
            return [];
        lock (Store.Interned)
            return Store.Info.TryGetValue(d, out var m) ? m.Holes : [];
    }

    /// <summary>The seal sleeves a part has (none for a whole part).</summary>
    public static Sleeve[] SleevesOf(ConstructPartDef d)
    {
        if (!_used)
            return [];
        lock (Store.Interned)
            return Store.Info.TryGetValue(d, out var m) ? m.Sleeves : [];
    }

    /// <summary>The name a person sees: the file part's, and what was done to it.</summary>
    public static string Shown(ConstructPartDef d)
    {
        if (!IsHoled(d))
            return d.Name;
        var b = BaseOf(d);
        return SleevesOf(d).Length > 0 && HolesOf(d).Length == 0 ? $"{b.Name} (sealed)" : $"{b.Name} (cut through)";
    }

    public static bool IsHoled(ConstructPartDef d) => d.IsNamedRuntime && d.Name.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Can this file part take holes? Structure, plates, foundations and tanks with no moving, lit or worked boxes.</summary>
    public static string? Refusal(ConstructPartDef b)
    {
        if (b.Id >= ConstructParts.MaxTypes || b.RuntimeMade)
            return "made at run time";
        if (b.Role is not (PartRole.Frame or PartRole.Panel or PartRole.Foundation or PartRole.FuelTank or PartRole.FluidTank or PartRole.Storage))
            return $"role {b.Role}";
        if (b.HasJoint || b.Rotor != null || b.HasRig || b.HasWork || b.HasEngineBoxes || b.HasRouterBoxes || b.UseBoxes.Length > 0 || b.StatusBox >= 0
            || b.Panels.Length > 0 || b.Explosive != null || b.IsEnvelope || b.DamagedTo >= 0 || b.Stage || b.Breach != BreachKind.None)
            return "it has boxes or a job a hole would break";
        return null;
    }

    /// <summary>
    /// <paramref name="d"/> with one more hole (made the first time its key is asked for). Null: the part can't take holes, or has all it
    /// may, or the hole misses it, or the cut would pass a limit (<see cref="LastRefusal"/> says which).
    /// </summary>
    public static ConstructPartDef? WithHole(ConstructPartDef d, Hole h, bool recut = false)
    {
        var b = BaseOf(d);
        var had = HolesOf(d);
        var sleeves = SleevesOf(d);
        if (Refusal(b) is { } why)
            return Refuse(why);
        // A socket's well cut again (recut: ModuleCut only): a hole from the same mouth down the same line at the same size is this cut
        // made before at another depth, so the new one takes its place, with the liner the well had then (a separate sleeve down that
        // line, before lined holes); a socket cut again doesn't pile entries onto the part until its key is too long for its liner
        // (Sean, 2026-11-22). Never for bores or breaches: a second round or pod down one line keeps the first one's hole.
        if (recut && Array.Exists(had, o => o.SameLine(h)))
        {
            sleeves = Array.FindAll(sleeves, v => !Array.Exists(had, o => o.SameLine(h) && LinesSleeve(o, v)));
            had = Array.FindAll(had, o => !o.SameLine(h));
        }
        if (had.Length + sleeves.Length >= MaxHoles)
            return Refuse($"{MaxHoles} holes already");
        if (!Reaches(d, h))
            return Refuse(Misses);
        return MakeKey(KeyOf(b, [.. had, h], sleeves));
    }

    /// <summary>
    /// <paramref name="d"/> with its hole <paramref name="tunnel"/> (by <see cref="Hole.TunnelText"/>) lined from <paramref name="from"/> to
    /// <paramref name="to"/> m down it, the walls' inner faces <paramref name="inset"/> m inside its sides. Null: no such hole, or the key
    /// would be too long (<see cref="LastRefusal"/>).
    /// </summary>
    public static ConstructPartDef? WithLining(ConstructPartDef d, string tunnel, float from, float to, float inset)
    {
        var b = BaseOf(d);
        var had = (Hole[])HolesOf(d).Clone();
        var k = Array.FindIndex(had, o => o.TunnelText == tunnel);
        if (k < 0)
            return Refuse("it has no such hole");
        var lined = had[k].WithLining(from, to, inset);
        if (!lined.Lined)
            return Refuse("the lining would be empty");
        if (lined == had[k])
        {
            LastRefusal = null;
            return d;
        }
        had[k] = lined;
        return MakeKey(KeyOf(b, had, SleevesOf(d)));
    }

    /// <summary>Is sleeve <paramref name="v"/> a liner down hole <paramref name="h"/> (both its ends on the hole's middle line)?</summary>
    private static bool LinesSleeve(in Hole h, in Sleeve v)
    {
        var d = h.Dir;
        foreach (var m in (Vector3[])[new Vector3(v.Ax, v.Ay, v.Az) / 100f, new Vector3(v.Bx, v.By, v.Bz) / 100f])
        {
            var rel = m - h.Origin;
            if ((rel - d * Vector3.Dot(rel, d)).LengthSquared() > 0.015f * 0.015f)
                return false;
        }
        return true;
    }

    /// <summary><paramref name="d"/> with a seal sleeve as well (<see cref="Sleeve"/>). Null: it can't take one (<see cref="LastRefusal"/>).</summary>
    public static ConstructPartDef? WithSleeve(ConstructPartDef d, Sleeve v)
    {
        var b = BaseOf(d);
        var had = HolesOf(d);
        var sleeves = SleevesOf(d);
        if (Refusal(b) is { } why)
            return Refuse(why);
        if (had.Length + sleeves.Length >= MaxHoles)
            return Refuse($"{MaxHoles} holes already");
        return MakeKey(KeyOf(b, had, [.. sleeves, v]));
    }

    private static ConstructPartDef? MakeKey(string key)
    {
        if (key.Length > ConstructParts.MaxRuntimeName)
            return Refuse("the key is too long");
        LastRefusal = null;
        return Parse(key) ?? Refuse(LastRefusal ?? "the cut failed");
    }

    private static ConstructPartDef? Refuse(string why)
    {
        LastRefusal = why;
        Refused++;
        return null;
    }

    public static string KeyOf(ConstructPartDef b, IReadOnlyList<Hole> holes, IReadOnlyList<Sleeve>? sleeves = null)
    {
        var s = new StringBuilder(Prefix).Append(b.Name).Append(Split);
        for (var i = 0; i < holes.Count; i++)
            s.Append(i == 0 ? "" : ";").Append(holes[i].Text);
        for (var i = 0; i < (sleeves?.Count ?? 0); i++)
            s.Append(i + holes.Count == 0 ? "" : ";").Append(sleeves![i].Text);
        return s.Append(')').ToString();
    }

    /// <summary>The holed part a key names, or null when it isn't one (or can't be made).</summary>
    public static ConstructPartDef? Parse(string name)
    {
        if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(')') || name.Length > ConstructParts.MaxRuntimeName)
            return null;
        var cut = name.LastIndexOf(Split, StringComparison.Ordinal);
        if (cut <= Prefix.Length)
            return null;
        var baseName = name[Prefix.Length..cut];
        var list = name[(cut + Split.Length)..^1].Split(';');
        if (list.Length is 0 or > MaxHoles)
            return null;
        var holes = new List<Hole>(list.Length);
        var sleeves = new List<Sleeve>();
        foreach (var e in list)
        {
            if (e.Length > 0 && e[0] == Sleeve.Mark)
            {
                if (!Sleeve.TryParse(e, out var v))
                    return null;
                sleeves.Add(v);
            }
            else if (Hole.TryParse(e, out var h))
                holes.Add(h);
            else
                return null;
        }
        if (ConstructParts.Find(baseName) is not { } b || Refusal(b) != null) // (before the lock: the first ask loads the parts)
            return null;
        _used = true;
        var Interned = Store.Interned;
        var Info = Store.Info;
        lock (Interned)
        {
            if (Interned.TryGetValue(name, out var have))
            {
                if (have != null)
                    have.Touched = Environment.TickCount64;
                else
                    LastRefusal = Store.Refused.GetValueOrDefault(name); // (a module well that swallows a part whole reads NothingLeft each time it plans: ModuleCut)
                return have;
            }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var made = Build(b, [.. holes], [.. sleeves], name);
            if (made != null && !Extrusion.Adopt(made))
            {
                PartShapes.Release(made.OwnShapes);
                made = null;
                LastRefusal = "the run-time part table is full";
            }
            BuildMs += clock.Elapsed.TotalMilliseconds;
            if (made == null)
            {
                Console.WriteLine($"[holes] REFUSED \"{name}\": {LastRefusal}");
                if (LastRefusal != null)
                    Store.Refused[name] = LastRefusal;
            }
            Interned[name] = made;
            if (made != null)
            {
                Info[made] = new Made(b, [.. holes], [.. sleeves]);
                DefsMade++;
            }
            return made;
        }
    }

    /// <summary>A key off the wire (after <see cref="HullLoft.WireKind"/>), as this machine's part id: the whole part, never a dropped packet, when it can't be made.</summary>
    internal static ushort Read(string name)
    {
        if (Parse(name) is { } d)
            return d.Id;
        var cut = name.LastIndexOf(Split, StringComparison.Ordinal);
        return cut > Prefix.Length && ConstructParts.Find(name[Prefix.Length..cut]) is { Id: < ConstructParts.MaxTypes } b ? b.Id : ConstructParts.Need("Frame Beam").Id;
    }

    /// <summary>(RuntimeParts) Drops the doomed parts from the key table.</summary>
    internal static void Forget(Func<ConstructPartDef, bool> doomed)
    {
        if (_used)
            ForgetUsed(doomed); // (the lambda in a method of its own: its closure is made when the scope opens)
    }

    private static void ForgetUsed(Func<ConstructPartDef, bool> doomed)
    {
        var Interned = Store.Interned;
        var Info = Store.Info;
        lock (Interned)
        {
            RuntimeParts.DropOrNull(Interned, d => d == null || doomed(d));
            Store.Refused.Clear(); // (the null entries went with them)
            List<ConstructPartDef>? gone = null;
            foreach (var d in Info.Keys)
                if (doomed(d))
                    (gone ??= new()).Add(d);
            if (gone != null)
                foreach (var d in gone)
                    Info.Remove(d);
        }
    }

    // ---- The tunnel --------------------------------------------------------------------------------------------------

    /// <summary>A hole's tunnel in the part's frame: mouth middle, way in, across, up, half sizes, depth.</summary>
    private readonly struct Tunnel
    {
        public readonly Vector3 O, D, U, V;
        public readonly float W, H, L;
        public readonly bool Round;

        public Tunnel(in Hole h)
        {
            Round = h.Round;
            O = h.Origin;
            D = h.Dir;
            V = h.Up;
            U = Vector3.Normalize(Vector3.Cross(V, D));
            W = h.HalfW;
            H = h.HalfH;
            L = h.Depth;
        }

        /// <summary>A round tunnel's rim line <paramref name="i"/> of <paramref name="n"/> at its mouth (the outline's corner: <see cref="RoundHoles.Corner"/>).</summary>
        public Vector3 Rim(int i, int n)
        {
            var c = RoundHoles.Corner(W, H, i, n, false);
            return O + U * c.X + V * c.Y;
        }

        /// <summary>Its eight corners' bounds.</summary>
        public void Bounds(out Vector3 lo, out Vector3 hi)
        {
            lo = new Vector3(float.MaxValue);
            hi = new Vector3(float.MinValue);
            for (var k = 0; k < 8; k++)
            {
                var p = O + D * ((k & 1) != 0 ? L : 0) + U * ((k & 2) != 0 ? W : -W) + V * ((k & 4) != 0 ? H : -H);
                lo = Vector3.Min(lo, p);
                hi = Vector3.Max(hi, p);
            }
        }
    }

    /// <summary>Does the tunnel reach any of the part's boxes (their bounds, the skin's too)?</summary>
    private static bool Reaches(ConstructPartDef d, in Hole h)
    {
        new Tunnel(h).Bounds(out var lo, out var hi);
        foreach (var x in d.Boxes)
        {
            var a = x.Center - x.Half;
            var b = x.Center + x.Half;
            if (a.X < hi.X && b.X > lo.X && a.Y < hi.Y && b.Y > lo.Y && a.Z < hi.Z && b.Z > lo.Z)
                return true;
        }
        return false;
    }

    /// <summary>Does hole <paramref name="local"/> (in the part's frame) reach part bounds <paramref name="mn"/>..<paramref name="mx"/>?</summary>
    public static bool ReachesBounds(Vector3 mn, Vector3 mx, in Hole local)
    {
        new Tunnel(local).Bounds(out var lo, out var hi);
        return mn.X < hi.X && mx.X > lo.X && mn.Y < hi.Y && mx.Y > lo.Y && mn.Z < hi.Z && mx.Z > lo.Z;
    }

    // ---- The cut -----------------------------------------------------------------------------------------------------

    private static ConstructPartDef? Build(ConstructPartDef b, Hole[] holes, Sleeve[] sleeves, string name)
    {
        var outer = PartShapes.BeginCollect();
        ConstructPartDef? d = null;
        try
        {
            var list = new List<CPartBox>(b.Boxes);
            var next = new List<CPartBox>(list.Count + 16);
            var cutAny = false;
            (_fillMin, _fillMax) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var h in holes)
            {
                next.Clear();
                var t = new Tunnel(h);
                foreach (var x in list)
                    cutAny |= Cut(x, t, next);
                (list, next) = (next, list);
                if (list.Count > ConstructParts.MaxBoxes)
                {
                    LastRefusal = $"over {ConstructParts.MaxBoxes} boxes";
                    return null;
                }
            }
            if (!cutAny && sleeves.Length == 0)
            {
                LastRefusal = Misses;
                return null;
            }
            var skinMin = b.HasSkin ? b.SkinMin : new Vector3(float.MaxValue);
            var skinMax = b.HasSkin ? b.SkinMax : new Vector3(float.MinValue);
            var filled = _fillMin.X <= _fillMax.X; // (a round hole's fills round a plain box: hull plates, so they collide as the skin does)
            if (filled)
                (skinMin, skinMax) = (Vector3.Min(skinMin, _fillMin), Vector3.Max(skinMax, _fillMax));
            var look = Array.Find(b.Boxes, x => !x.Hidden && x.Shape == 0);
            foreach (var v in sleeves)
                for (var k = 0; k < 4; k++)
                    if (SleeveWall(look, v, k, list) is { } at)
                    {
                        skinMin = Vector3.Min(skinMin, at.Center - at.Half);
                        skinMax = Vector3.Max(skinMax, at.Center + at.Half);
                    }
            var lined = false;
            foreach (var h in holes)
                if (h.Lined && h.Round)
                {
                    lined = true;
                    RoundLining(look, h, list, ref skinMin, ref skinMax);
                }
                else if (h.Lined)
                {
                    lined = true;
                    var v = LiningOf(h);
                    for (var k = 0; k < 4; k++)
                        if (SleeveWall(look, v, k, list) is { } at)
                        {
                            skinMin = Vector3.Min(skinMin, at.Center - at.Half);
                            skinMax = Vector3.Max(skinMax, at.Center + at.Half);
                        }
                }
            if (list.Count > ConstructParts.MaxBoxes)
            {
                LastRefusal = $"over {ConstructParts.MaxBoxes} boxes";
                return null;
            }
            var solid = 0;
            foreach (var x in list)
                solid += x.Detail ? 0 : 1;
            if (solid == 0 || solid == list.Count && list.TrueForAll(x => x.Hidden))
            {
                LastRefusal = NothingLeft;
                return null;
            }
            var boxes = new CPartBox[list.Count];
            int si = 0, di = solid;
            foreach (var x in list)
                boxes[x.Detail ? di++ : si++] = x;
            d = b.ShallowCopy();
            d.Name = name;
            d.File = "";
            d.Description = holes.Length > 0 ? $"{b.Description} Cut through ({holes.Length})." : $"{b.Description} Sealed to a hull.";
            d.Boxes = boxes;
            d.SolidBoxes = solid;
            d.HasGlass = Array.Exists(boxes, x => x.IsGlass);
            d.Hulls = null; // (made again from the cut boxes on first use: ConvexHull.Of)
            d.HullCovers = null;
            d.HullSkin = null;
            if (sleeves.Length > 0 || lined || filled)
                (d.HasSkin, d.SkinMin, d.SkinMax) = (true, skinMin, skinMax); // (the sleeve's walls are hull plates: they collide)
            d.Mass = Math.Clamp(b.Mass * SolidVolume(boxes, solid) / MathF.Max(SolidVolume(b.Boxes, b.SolidBoxes), 1e-6f), b.Mass * 0.1f, b.Mass);
            d.PhysicsOnly = true;
            d.PhysicsWhy = "holed";
            d.Stage = true; // (never offered: a cutter makes it)
            d.IsNamedRuntime = true;
            d.MatBase = null;
            d.ExHash = Fnv(name);
            return d;
        }
        finally
        {
            var shapes = PartShapes.EndCollect(outer);
            if (d != null)
                d.OwnShapes = shapes;
            else
                PartShapes.Release(shapes);
        }
    }

    /// <summary>Wall <paramref name="k"/> of a sleeve (0: the floor, then round it) as a hull plate, added to <paramref name="into"/>; null when it can't be made.</summary>
    private static CPartBox? SleeveWall(CPartBox look, in Sleeve v, int k, List<CPartBox> into)
    {
        var pts = new Vector3[8];
        var n = 0;
        for (var e = 0; e < 2; e++)
            foreach (var c in (int[])[k, (k + 1) % 4])
            {
                pts[n++] = v.Corner(e, c, 0);
                pts[n++] = v.Corner(e, c, Sleeve.Wall);
            }
        if (Plate(look, pts, into, true) is { } box)
            return box;
        Console.WriteLine($"[holes] a seal sleeve's wall {k} couldn't be made: left out");
        return null;
    }

    /// <summary>
    /// A convex hull plate through <paramref name="pts"/> (the part's frame) in <paramref name="look"/>'s finish, added to <paramref name="into"/>
    /// as a detail box (it collides as the skin does); <paramref name="gasket"/>: in the seal's black rubber. Null when it can't be made.
    /// </summary>
    private static CPartBox? Plate(in CPartBox look, Vector3[] pts, List<CPartBox> into, bool gasket)
    {
        var mn = new Vector3(float.MaxValue);
        var mx = new Vector3(float.MinValue);
        foreach (var p in pts)
            (mn, mx) = (Vector3.Min(mn, p), Vector3.Max(mx, p));
        var centre = (mn + mx) * 0.5f;
        var half = Vector3.Max((mx - mn) * 0.5f, new Vector3(0.0005f));
        for (var i = 0; i < pts.Length; i++)
            pts[i] -= centre;
        try
        {
            var id = PartShapes.For(new PartBox { Shape = "hull", Size = half * 2, Points = pts });
            var box = gasket
                ? look with { Center = centre, Half = half, Shape = id, Front = 0, Detail = true, Hidden = false, Glass = 0, Glow = false, Paintable = false, Color = SleeveColour }
                : look with { Center = centre, Half = half, Shape = id, Front = 0, Detail = true };
            into.Add(box);
            return box;
        }
        catch (WeaponFileException)
        {
            PiecesDropped++; // (too thin or too many corners to make a hull of)
            return null;
        }
    }

    /// <summary>
    /// A round lined hole's lining: one wall a side of its outline (<see cref="RoundHoles.Sides"/>), from <see cref="Hole.LineFrom"/> to
    /// <see cref="Hole.LineTo"/> down the tunnel, the inner faces <see cref="Hole.LineIn"/> inside its rim, <see cref="Sleeve.Wall"/> thick.
    /// </summary>
    private static void RoundLining(in CPartBox look, in Hole h, List<CPartBox> into, ref Vector3 skinMin, ref Vector3 skinMax)
    {
        var t = new Tunnel(h);
        var inset = h.LineIn / 100f;
        float w = MathF.Max(t.W - inset, 0.01f), hh = MathF.Max(t.H - inset, 0.01f);
        var a = t.O + t.D * (h.LineFrom / 100f);
        var b = t.O + t.D * (h.LineTo / 100f);
        var n = RoundHoles.Sides(MathF.Max(w, hh));
        var dropped = 0;
        for (var i = 0; i < n; i++)
        {
            // (each wall's inner face on the outline's side, its outer face on the outline Wall wider: the walls meet edge to edge)
            var c0 = RoundHoles.Corner(w, hh, i, n, false);
            var c1 = RoundHoles.Corner(w, hh, i + 1, n, false);
            var g0 = RoundHoles.Corner(w + Sleeve.Wall, hh + Sleeve.Wall, i, n, false);
            var g1 = RoundHoles.Corner(w + Sleeve.Wall, hh + Sleeve.Wall, i + 1, n, false);
            var pts = new Vector3[8];
            var k = 0;
            foreach (var m in (Vector3[])[a, b])
                foreach (var q in (Vector2[])[c0, c1, g0, g1])
                    pts[k++] = m + t.U * q.X + t.V * q.Y;
            if (Plate(look, pts, into, true) is { } at)
                (skinMin, skinMax) = (Vector3.Min(skinMin, at.Center - at.Half), Vector3.Max(skinMax, at.Center + at.Half));
            else
                dropped++;
        }
        if (dropped > 0)
            Console.WriteLine($"[holes] {dropped} of a round lining's {n} walls couldn't be made: left out");
    }

    /// <summary>A lined hole's lining as the sleeve it draws: straight down the tunnel, its inner faces <see cref="Hole.LineIn"/> inside its sides.</summary>
    private static Sleeve LiningOf(in Hole h)
    {
        var t = new Tunnel(h);
        var inset = h.LineIn / 100f;
        float w = MathF.Max(t.W - inset, 0.01f), hh = MathF.Max(t.H - inset, 0.01f);
        return Sleeve.Of(t.O + t.D * (h.LineFrom / 100f), t.U, t.V, w, hh, t.O + t.D * (h.LineTo / 100f), t.U, t.V, w, hh);
    }

    private static readonly Vector3 SleeveColour = new(0.11f, 0.12f, 0.125f); // (the gasket's black rubber)

    private static float SolidVolume(CPartBox[] boxes, int solid)
    {
        var v = 0f;
        for (var i = 0; i < solid; i++)
            v += boxes[i].Half.X * boxes[i].Half.Y * boxes[i].Half.Z * 8;
        return v;
    }

    /// <summary>Box <paramref name="x"/> with the tunnel taken out of it, into <paramref name="into"/>. True: it was cut.</summary>
    private static bool Cut(in CPartBox x, in Tunnel t, List<CPartBox> into)
    {
        if (x.Shape != 0 && PartShapes.KindOf(x.Shape) == "hull" && CutFacet(x, t, into, out var cut))
            return cut;
        var lo = x.Center - x.Half;
        var hi = x.Center + x.Half;
        t.Bounds(out var tlo, out var thi);
        if (!(lo.X < thi.X && hi.X > tlo.X && lo.Y < thi.Y && hi.Y > tlo.Y && lo.Z < thi.Z && hi.Z > tlo.Z))
        {
            into.Add(x);
            return false;
        }
        if (x.Shape != 0 && x.Detail)
        {
            PiecesDropped++; // (a shaped detail the tunnel reaches: gone; the boxes under it are cut)
            return true;
        }
        // The tunnel runs along the box's axis it goes down most.
        var d = t.D;
        var ax = MathF.Abs(d.X) >= MathF.Abs(d.Y) && MathF.Abs(d.X) >= MathF.Abs(d.Z) ? 0 : MathF.Abs(d.Y) >= MathF.Abs(d.Z) ? 1 : 2;
        int ux = (ax + 1) % 3, vx = (ax + 2) % 3;
        // Along that axis the tunnel spans its mouth to its depth (its corners: a slant widens it); the box's slices before and past it stay whole.
        float s0 = MathF.Max(lo[ax], tlo[ax]), s1 = MathF.Min(hi[ax], thi[ax]);
        if (s1 - s0 < MinPiece)
        {
            into.Add(x);
            return false;
        }
        if (t.Round)
            return CutRound(x, t, ax, ux, vx, s0, s1, lo, hi, into);
        // The opening in the box's other two axes: the tunnel's cross-section where its middle line crosses the slab's two ends.
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        var eu = MathF.Abs(t.U[ux]) * t.W + MathF.Abs(t.V[ux]) * t.H;
        var ev = MathF.Abs(t.U[vx]) * t.W + MathF.Abs(t.V[vx]) * t.H;
        for (var e = 0; e < 2; e++)
        {
            var s = e == 0 ? s0 : s1;
            var k = MathF.Abs(d[ax]) > 1e-4f ? Math.Clamp((s - t.O[ax]) / d[ax], 0, t.L) : 0;
            var p = t.O + d * k;
            u0 = MathF.Min(u0, p[ux] - eu);
            u1 = MathF.Max(u1, p[ux] + eu);
            v0 = MathF.Min(v0, p[vx] - ev);
            v1 = MathF.Max(v1, p[vx] + ev);
        }
        if (u1 <= lo[ux] || u0 >= hi[ux] || v1 <= lo[vx] || v0 >= hi[vx])
        {
            into.Add(x);
            return false;
        }
        BoxesCut++;
        Slab(x, ax, lo[ax], s0, into);
        Slab(x, ax, s1, hi[ax], into);
        float cu0 = MathF.Max(lo[ux], u0), cu1 = MathF.Min(hi[ux], u1);
        Piece(x, ax, s0, s1, ux, vx, lo[ux], u0, lo[vx], hi[vx], into);
        Piece(x, ax, s0, s1, ux, vx, u1, hi[ux], lo[vx], hi[vx], into);
        Piece(x, ax, s0, s1, ux, vx, cu0, cu1, lo[vx], v0, into);
        Piece(x, ax, s0, s1, ux, vx, cu0, cu1, v1, hi[vx], into);
        return true;
    }

    /// <summary>
    /// A plain box less a round tunnel (<see cref="Hole.Round"/>), along axis <paramref name="ax"/> from <paramref name="s0"/> to <paramref name="s1"/>:
    /// the slabs before and past it and four boxes round the opening's bounding rectangle as a square cut makes them, and between that
    /// rectangle and the opening's outline one convex hull plate a side (<see cref="RoundHoles.Fills"/>), so the hole reads round.
    /// </summary>
    private static bool CutRound(in CPartBox x, in Tunnel t, int ax, int ux, int vx, float s0, float s1, Vector3 lo, Vector3 hi, List<CPartBox> into)
    {
        // The outline where the tunnel crosses the slab's two ends (a slant sweeps it across), as one convex polygon in (ux, vx).
        var d = t.D;
        var n = RoundHoles.Sides(MathF.Max(t.W, t.H));
        var pts = new List<Vector2>(n * 2);
        for (var i = 0; i < n; i++)
        {
            var q0 = t.Rim(i, n);
            for (var e = 0; e < 2; e++)
            {
                var s = e == 0 ? s0 : s1;
                var k = MathF.Abs(d[ax]) > 1e-4f ? Math.Clamp((s - q0[ax]) / d[ax], 0, t.L) : 0;
                var p = q0 + d * k;
                pts.Add(new Vector2(p[ux], p[vx]));
            }
        }
        var hole = Hull2(pts);
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        foreach (var p in hole)
            (u0, u1, v0, v1) = (MathF.Min(u0, p.X), MathF.Max(u1, p.X), MathF.Min(v0, p.Y), MathF.Max(v1, p.Y));
        if (u1 <= lo[ux] || u0 >= hi[ux] || v1 <= lo[vx] || v0 >= hi[vx])
        {
            into.Add(x);
            return false;
        }
        BoxesCut++;
        Slab(x, ax, lo[ax], s0, into);
        Slab(x, ax, s1, hi[ax], into);
        float cu0 = MathF.Max(lo[ux], u0), cu1 = MathF.Min(hi[ux], u1), cv0 = MathF.Max(lo[vx], v0), cv1 = MathF.Min(hi[vx], v1);
        Piece(x, ax, s0, s1, ux, vx, lo[ux], u0, lo[vx], hi[vx], into);
        Piece(x, ax, s0, s1, ux, vx, u1, hi[ux], lo[vx], hi[vx], into);
        Piece(x, ax, s0, s1, ux, vx, cu0, cu1, lo[vx], v0, into);
        Piece(x, ax, s0, s1, ux, vx, cu0, cu1, v1, hi[vx], into);
        if (s1 - s0 < MinPiece)
            return true;
        var fills = new List<List<Vector2>>(hole.Count);
        RoundHoles.Fills(hole, new Vector2(cu0, cv0), new Vector2(cu1, cv1), fills);
        foreach (var f in fills)
        {
            if (Area(f) < MinPiece * MinPiece * 4)
                continue;
            var p3 = new Vector3[f.Count * 2];
            for (var i = 0; i < f.Count; i++)
                for (var e = 0; e < 2; e++)
                {
                    var p = Vector3.Zero;
                    p[ax] = e == 0 ? s0 : s1;
                    p[ux] = f[i].X;
                    p[vx] = f[i].Y;
                    p3[i * 2 + e] = p;
                }
            if (p3.Length > 64)
            {
                PiecesDropped++;
                continue;
            }
            if (Plate(x, p3, into, false) is { } at)
                (_fillMin, _fillMax) = (Vector3.Min(_fillMin, at.Center - at.Half), Vector3.Max(_fillMax, at.Center + at.Half));
        }
        return true;
    }

    /// <summary>The bounds of the fills round plain boxes in the part being built (<see cref="CutRound"/>; under the key table's lock).</summary>
    private static Vector3 _fillMin, _fillMax;

    private static void Slab(in CPartBox x, int ax, float a0, float a1, List<CPartBox> into)
    {
        if (a1 - a0 < MinPiece)
            return;
        var c = x.Center;
        var h = x.Half;
        c[ax] = (a0 + a1) * 0.5f;
        h[ax] = (a1 - a0) * 0.5f;
        into.Add(x with { Center = c, Half = h, Shape = 0 });
    }

    private static void Piece(in CPartBox x, int ax, float a0, float a1, int ux, int vx, float u0, float u1, float v0, float v1, List<CPartBox> into)
    {
        if (u1 - u0 < MinPiece || v1 - v0 < MinPiece || a1 - a0 < MinPiece)
            return;
        var c = x.Center;
        var h = x.Half;
        c[ax] = (a0 + a1) * 0.5f;
        h[ax] = (a1 - a0) * 0.5f;
        c[ux] = (u0 + u1) * 0.5f;
        h[ux] = (u1 - u0) * 0.5f;
        c[vx] = (v0 + v1) * 0.5f;
        h[vx] = (v1 - v0) * 0.5f;
        into.Add(x with { Center = c, Half = h, Shape = 0 });
    }

    /// <summary>
    /// A flat hull facet cut in its own plane: up to four convex facets round the opening (the tunnel's cross-section where it meets the
    /// sheet). False: not a thin sheet, so the caller treats it as any other shaped box. <paramref name="cut"/>: it was cut.
    /// </summary>
    private static bool CutFacet(in CPartBox x, in Tunnel t, List<CPartBox> into, out bool cut)
    {
        cut = false;
        var mesh = PartShapes.Mesh(x.Shape);
        var fv = PartShapes.FloatsPerVertex;
        if (mesh.Length < fv * 3)
            return false;
        var pts = new List<Vector3>(mesh.Length / fv);
        var n = Vector3.Zero;
        var bestArea = 0f;
        for (var k = 0; k + fv * 3 <= mesh.Length; k += fv * 3)
        {
            var a = x.ShapePoint(new Vector3(mesh[k], mesh[k + 1], mesh[k + 2]));
            var b = x.ShapePoint(new Vector3(mesh[k + fv], mesh[k + fv + 1], mesh[k + fv + 2]));
            var c = x.ShapePoint(new Vector3(mesh[k + fv * 2], mesh[k + fv * 2 + 1], mesh[k + fv * 2 + 2]));
            var cr = Vector3.Cross(b - a, c - a);
            if (cr.LengthSquared() > bestArea)
                (bestArea, n) = (cr.LengthSquared(), cr);
            AddPoint(pts, a);
            AddPoint(pts, b);
            AddPoint(pts, c);
        }
        if (bestArea < 1e-10f)
            return false;
        n = Vector3.Normalize(n);
        var u0 = MathF.Abs(n.X) < 0.9f ? Vector3.Normalize(Vector3.Cross(n, Vector3.UnitX)) : Vector3.Normalize(Vector3.Cross(n, Vector3.UnitY));
        var v0 = Vector3.Cross(n, u0);
        float lo = float.MaxValue, hi = float.MinValue, minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
        foreach (var p in pts)
        {
            var w = Vector3.Dot(p, n);
            (lo, hi) = (MathF.Min(lo, w), MathF.Max(hi, w));
            var pu = Vector3.Dot(p, u0);
            var pv = Vector3.Dot(p, v0);
            (minU, maxU, minV, maxV) = (MathF.Min(minU, pu), MathF.Max(maxU, pu), MathF.Min(minV, pv), MathF.Max(maxV, pv));
        }
        var thick = hi - lo;
        if (thick > ThinMax || thick > ThinShare * MathF.Min(maxU - minU, maxV - minV))
            return false;
        var dn = Vector3.Dot(t.D, n);
        if (MathF.Abs(dn) < 0.15f)
        {
            into.Add(x); // (the tunnel runs along the sheet: no opening through it)
            return true;
        }
        // Where the tunnel's middle line meets the sheet: within its depth (and the sheet's thickness), or it misses.
        var along = ((lo + hi) * 0.5f - Vector3.Dot(t.O, n)) / dn;
        var slack = thick / MathF.Abs(dn);
        if (along < -slack || along > t.L + slack)
        {
            into.Add(x);
            return true;
        }
        var at = t.O + t.D * along;
        // The opening on the sheet: the tunnel's four edges carried along its way in onto the plane, as a rectangle round them along the
        // tunnel's up as it lies on the sheet.
        var vv = t.V - n * Vector3.Dot(t.V, n);
        vv = vv.LengthSquared() > 1e-6f ? Vector3.Normalize(vv) : v0;
        var uu = Vector3.Cross(n, vv);
        if (t.Round)
            return CutFacetRound(x, t, pts, n, uu, vv, dn, lo, hi, into, out cut);
        float ou0 = float.MaxValue, ou1 = float.MinValue, ov0 = float.MaxValue, ov1 = float.MinValue;
        for (var k = 0; k < 4; k++)
        {
            var c = at + t.U * ((k & 1) != 0 ? t.W : -t.W) + t.V * ((k & 2) != 0 ? t.H : -t.H);
            c -= t.D * (Vector3.Dot(c - at, n) / dn); // (onto the sheet's mid-plane along the way in)
            var cu = Vector3.Dot(c, uu);
            var cv = Vector3.Dot(c, vv);
            (ou0, ou1, ov0, ov1) = (MathF.Min(ou0, cu), MathF.Max(ou1, cu), MathF.Min(ov0, cv), MathF.Max(ov1, cv));
        }
        var slant = t.D - n * dn; // (through a slanted sheet the far face's opening is offset: take both)
        var su = MathF.Abs(Vector3.Dot(slant, uu)) / MathF.Abs(dn) * thick * 0.5f;
        var sv = MathF.Abs(Vector3.Dot(slant, vv)) / MathF.Abs(dn) * thick * 0.5f;
        ou0 -= su;
        ou1 += su;
        ov0 -= sv;
        ov1 += sv;
        var poly = new List<Vector2>(pts.Count);
        foreach (var p in pts)
            poly.Add(new Vector2(Vector3.Dot(p, uu), Vector3.Dot(p, vv)));
        poly = Hull2(poly);
        var whole = Area(poly);
        var pa = Clip(poly, new Vector2(1, 0), ou0);
        var pb = Clip(poly, new Vector2(-1, 0), -ou1);
        var mid = Clip(Clip(poly, new Vector2(-1, 0), -ou0), new Vector2(1, 0), ou1);
        var pc = Clip(mid, new Vector2(0, 1), ov0);
        var pd = Clip(mid, new Vector2(0, -1), -ov1);
        if (Area(pa) + Area(pb) + Area(pc) + Area(pd) >= whole - 1e-5f)
        {
            into.Add(x); // (the opening misses this facet)
            return true;
        }
        FacetsCut++;
        cut = true;
        foreach (var piece in (List<Vector2>[])[pa, pb, pc, pd])
            Facet(x, piece, uu, vv, n, lo, hi, into);
        return true;
    }

    /// <summary>
    /// <see cref="CutFacet"/> for a round tunnel: the facet less the outline where the tunnel crosses its two faces (a slant sweeps it), as
    /// the four pieces round the outline's bounding rectangle and one piece a side of the outline between it and that rectangle.
    /// </summary>
    private static bool CutFacetRound(in CPartBox x, in Tunnel t, List<Vector3> pts, Vector3 n, Vector3 uu, Vector3 vv, float dn, float lo, float hi, List<CPartBox> into, out bool cut)
    {
        cut = false;
        var sides = RoundHoles.Sides(MathF.Max(t.W, t.H));
        var rim = new List<Vector2>(sides * 2);
        for (var i = 0; i < sides; i++)
        {
            var q0 = t.Rim(i, sides);
            foreach (var plane in (ReadOnlySpan<float>)[lo, hi])
            {
                var p = q0 + t.D * ((plane - Vector3.Dot(q0, n)) / dn);
                rim.Add(new Vector2(Vector3.Dot(p, uu), Vector3.Dot(p, vv)));
            }
        }
        var hole = Hull2(rim);
        var poly = new List<Vector2>(pts.Count);
        foreach (var p in pts)
            poly.Add(new Vector2(Vector3.Dot(p, uu), Vector3.Dot(p, vv)));
        poly = Hull2(poly);
        if (Area(ClipTo(hole, poly)) < 1e-5f)
        {
            into.Add(x); // (the opening misses this facet)
            return true;
        }
        float ou0 = float.MaxValue, ou1 = float.MinValue, ov0 = float.MaxValue, ov1 = float.MinValue;
        foreach (var p in hole)
            (ou0, ou1, ov0, ov1) = (MathF.Min(ou0, p.X), MathF.Max(ou1, p.X), MathF.Min(ov0, p.Y), MathF.Max(ov1, p.Y));
        FacetsCut++;
        cut = true;
        var pa = Clip(poly, new Vector2(1, 0), ou0);
        var pb = Clip(poly, new Vector2(-1, 0), -ou1);
        var mid = Clip(Clip(poly, new Vector2(-1, 0), -ou0), new Vector2(1, 0), ou1);
        var pc = Clip(mid, new Vector2(0, 1), ov0);
        var pd = Clip(mid, new Vector2(0, -1), -ov1);
        foreach (var piece in (List<Vector2>[])[pa, pb, pc, pd])
            Facet(x, piece, uu, vv, n, lo, hi, into);
        var fills = new List<List<Vector2>>(hole.Count);
        RoundHoles.Fills(hole, new Vector2(ou0, ov0), new Vector2(ou1, ov1), fills);
        foreach (var f in fills)
            Facet(x, ClipTo(f, poly), uu, vv, n, lo, hi, into);
        return true;
    }

    /// <summary>Convex polygon <paramref name="a"/> clipped to convex polygon <paramref name="b"/> (anticlockwise).</summary>
    private static List<Vector2> ClipTo(List<Vector2> a, List<Vector2> b)
    {
        for (var i = 0; i < b.Count && a.Count >= 3; i++)
        {
            var e = b[(i + 1) % b.Count] - b[i];
            var o = new Vector2(e.Y, -e.X); // (out of b across that side)
            a = Clip(a, o, Vector2.Dot(o, b[i]));
        }
        return a;
    }

    private static void AddPoint(List<Vector3> pts, Vector3 p)
    {
        foreach (var q in pts)
            if (Vector3.DistanceSquared(p, q) < 1e-8f)
                return;
        pts.Add(p);
    }

    private static void Facet(in CPartBox x, List<Vector2> poly, Vector3 uu, Vector3 vv, Vector3 n, float lo, float hi, List<CPartBox> into)
    {
        if (poly.Count < 3 || Area(poly) < MinPiece * MinPiece * 4)
            return;
        var pts = new Vector3[poly.Count * 2];
        var mn = new Vector3(float.MaxValue);
        var mx = new Vector3(float.MinValue);
        for (var i = 0; i < poly.Count; i++)
        {
            var at = uu * poly[i].X + vv * poly[i].Y;
            pts[i * 2] = at + n * lo;
            pts[i * 2 + 1] = at + n * hi;
            mn = Vector3.Min(mn, Vector3.Min(pts[i * 2], pts[i * 2 + 1]));
            mx = Vector3.Max(mx, Vector3.Max(pts[i * 2], pts[i * 2 + 1]));
        }
        var centre = (mn + mx) * 0.5f;
        var half = Vector3.Max((mx - mn) * 0.5f, new Vector3(0.0005f));
        for (var i = 0; i < pts.Length; i++)
            pts[i] -= centre;
        if (pts.Length > 64)
        {
            PiecesDropped++;
            return;
        }
        try
        {
            var id = PartShapes.For(new PartBox { Shape = "hull", Size = half * 2, Points = pts });
            into.Add(x with { Center = centre, Half = half, Shape = id, Front = 0 });
        }
        catch (WeaponFileException)
        {
            PiecesDropped++; // (too thin or too many corners to make a hull of)
        }
    }

    /// <summary>The convex hull of 2D points, anticlockwise (Andrew's monotone chain).</summary>
    internal static List<Vector2> Hull2(List<Vector2> p)
    {
        p.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        var h = new List<Vector2>(p.Count * 2);
        static float Turn(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        foreach (var q in p)
        {
            while (h.Count >= 2 && Turn(h[^2], h[^1], q) <= 1e-9f)
                h.RemoveAt(h.Count - 1);
            h.Add(q);
        }
        var lower = h.Count + 1;
        for (var i = p.Count - 2; i >= 0; i--)
        {
            while (h.Count >= lower && Turn(h[^2], h[^1], p[i]) <= 1e-9f)
                h.RemoveAt(h.Count - 1);
            h.Add(p[i]);
        }
        if (h.Count > 1)
            h.RemoveAt(h.Count - 1);
        return h;
    }

    /// <summary>The part of a convex polygon where dot(k, p) is at most c (Sutherland-Hodgman against one line).</summary>
    internal static List<Vector2> Clip(List<Vector2> poly, Vector2 k, float c)
    {
        var o = new List<Vector2>(poly.Count + 2);
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            var da = Vector2.Dot(k, a) - c;
            var db = Vector2.Dot(k, b) - c;
            if (da <= 0)
                o.Add(a);
            if (da < 0 && db > 0 || da > 0 && db < 0)
                o.Add(a + (b - a) * (da / (da - db)));
        }
        return o;
    }

    internal static float Area(List<Vector2> p)
    {
        var s = 0f;
        for (var i = 0; i < p.Count; i++)
        {
            var a = p[i];
            var b = p[(i + 1) % p.Count];
            s += a.X * b.Y - b.X * a.Y;
        }
        return MathF.Abs(s) * 0.5f;
    }

    private static uint Fnv(string s)
    {
        var h = 2166136261u;
        foreach (var ch in s)
            h = (h ^ ch) * 16777619u;
        return h;
    }
}

/// <summary>
/// Round holes' outlines in a plane (<see cref="HullHoles.Hole.Round"/>; HullHoles' plain boxes and hull facets, a design's elements in
/// DesignParts.Cuts.cs): the polygon a round hole is drawn as, and the convex pieces between it and a rectangle round it. Every peer makes
/// the same pieces from the key.
/// </summary>
public static class RoundHoles
{
    /// <summary>The longest side (m) of a round hole's outline, and the fewest and most sides it takes (a multiple of four).</summary>
    public const float Edge = 0.08f;
    public const int MinSides = 12, MaxSides = 32;

    /// <summary>The sides of a round hole's outline at radius <paramref name="r"/> (m).</summary>
    public static int Sides(float r) => Math.Clamp((int)MathF.Ceiling(2 * MathF.PI * r / Edge / 4) * 4, MinSides, MaxSides);

    /// <summary>
    /// Corner <paramref name="i"/> of an <paramref name="n"/>-sided outline of the ellipse of half sizes <paramref name="w"/> and
    /// <paramref name="h"/>, anticlockwise, with a side (not a corner) square across each axis; <paramref name="outside"/>: its sides touch
    /// the ellipse (the outline round it), else its corners lie on it.
    /// </summary>
    public static Vector2 Corner(float w, float h, int i, int n, bool outside)
    {
        var a = MathF.PI * (2 * i + 1) / n;
        var k = outside ? 1f / MathF.Cos(MathF.PI / n) : 1f;
        return new Vector2(w * k * MathF.Cos(a), h * k * MathF.Sin(a));
    }

    /// <summary>
    /// The convex pieces of the rectangle <paramref name="lo"/>..<paramref name="hi"/> outside the convex, anticlockwise outline
    /// <paramref name="hole"/>, one a side of it (each between that side and the rectangle, within the rays from the outline's middle
    /// through the side's two corners), into <paramref name="into"/>; empty ones are left out.
    /// </summary>
    public static void Fills(List<Vector2> hole, Vector2 lo, Vector2 hi, List<List<Vector2>> into)
    {
        if (hole.Count < 3 || hi.X <= lo.X || hi.Y <= lo.Y)
            return;
        var c = Vector2.Zero;
        foreach (var p in hole)
            c += p;
        c /= hole.Count;
        for (var i = 0; i < hole.Count; i++)
        {
            var a = hole[i];
            var b = hole[(i + 1) % hole.Count];
            List<Vector2> poly = [lo, new Vector2(hi.X, lo.Y), hi, new Vector2(lo.X, hi.Y)];
            var e = b - a;
            var inward = new Vector2(-e.Y, e.X);
            poly = HullHoles.Clip(poly, inward, Vector2.Dot(inward, a)); // (outside the side)
            var ra = a - c;
            var ma = new Vector2(ra.Y, -ra.X);
            poly = HullHoles.Clip(poly, ma, Vector2.Dot(ma, c)); // (past the ray through a)
            var rb = b - c;
            var mb = new Vector2(-rb.Y, rb.X);
            poly = HullHoles.Clip(poly, mb, Vector2.Dot(mb, c)); // (short of the ray through b)
            if (poly.Count >= 3 && HullHoles.Area(poly) > 1e-7f)
                into.Add(poly);
        }
    }
}
