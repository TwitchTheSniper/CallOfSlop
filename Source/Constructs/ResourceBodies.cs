using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>The shape family of an underground kind's ore bodies (Resources.json "body"; ore extraction design, Drawing 2b).</summary>
public enum OreFamily : byte
{
    Bed,     // iron: a broad bed dipping across the deposit, shallow on its up-dip edge
    Bowl,    // copper: a porphyry bowl, richest at its core
    Veins,   // gold: thin, nearly upright, branching veins with rich shoots
    Pipe,    // levite: a narrow upright pipe, wider at the top, deep under rock
    Seam,    // stone: a thick, nearly level layer close under the surface
    Blanket, // sand: a thin sheet at or just under the surface
    Dome,    // helium: gas under an arch of cap rock (drill only)
}

/// <summary>
/// The ranges an underground kind's bodies are drawn from (<c>Constructs/Resources.json</c>, "body"). Each deposit draws its
/// own cover, thickness, dip, grade and (veins, pipes) depth from its seed, so a family is a tendency, not a rule.
/// </summary>
public sealed class OreBody
{
    public OreFamily Family;
    public float DipMin, DipMax; // degrees: a bed's or seam's dip across the deposit; a vein's from the level (60 to 85: nearly upright)
    public float ThickMin, ThickMax; // metres: a bed's thickness, a bowl's depth, a vein's width, a pipe's width across, a dome's height
    public float CoverMin, CoverMax; // metres of ground over the body's top
    public float GradeMin = 1, GradeMax = 1; // ore a cubic metre is grade x ResourceField.UnitsPerGrade
    public float DepthMin, DepthMax; // veins and pipes: how far down they reach from their top (m)
    public int BranchMin = 2, BranchMax = 5; // veins: how many in a deposit
    public bool DrillOnly; // a gas: digging finds only the cap rock; a drill taps it

    public static OreBody Read(JsonElement e, string kind)
    {
        string[] known = ["family", "dip", "thickness", "cover", "grade", "depth", "branches", "drillOnly"];
        if (e.ValueKind != JsonValueKind.Object)
            throw new FormatException($"resource kind \"{kind}\": \"body\" is an object");
        foreach (var p in e.EnumerateObject())
            if (!known.Contains(p.Name))
                throw new FormatException($"resource kind \"{kind}\": body: unknown key \"{p.Name}\" (known: {string.Join(", ", known)})");
        var b = new OreBody();
        var fam = e.GetProperty("family").GetString() ?? "";
        if (!Enum.TryParse(fam, true, out b.Family) || int.TryParse(fam, out _))
            throw new FormatException($"resource kind \"{kind}\": body family is one of {string.Join(", ", Enum.GetNames<OreFamily>().Select(n => n.ToLowerInvariant()))}, not \"{fam}\"");
        static (float, float) Pair(JsonElement e, string name, string kind, float lo, float hi, bool need)
        {
            if (!e.TryGetProperty(name, out var p))
                return need ? throw new FormatException($"resource kind \"{kind}\": its body needs \"{name}\" (low, high)") : (0, 0);
            if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 2)
                throw new FormatException($"resource kind \"{kind}\": body \"{name}\" is two numbers (low, high)");
            var (a, b) = (p[0].GetSingle(), p[1].GetSingle());
            if (a < lo || b > hi || b < a)
                throw new FormatException($"resource kind \"{kind}\": body \"{name}\" is {lo} to {hi}, low first");
            return (a, b);
        }
        var deep = b.Family is OreFamily.Veins or OreFamily.Pipe;
        (b.DipMin, b.DipMax) = Pair(e, "dip", kind, 0, b.Family == OreFamily.Veins ? 89 : 60, b.Family == OreFamily.Veins);
        (b.ThickMin, b.ThickMax) = Pair(e, "thickness", kind, 0.1f, 300, true);
        (b.CoverMin, b.CoverMax) = Pair(e, "cover", kind, 0, 200, true);
        (b.GradeMin, b.GradeMax) = Pair(e, "grade", kind, 0.01f, 1, true);
        (b.DepthMin, b.DepthMax) = Pair(e, "depth", kind, 1, 400, deep);
        if (b.Family == OreFamily.Veins && b.DipMin < 10)
            throw new FormatException($"resource kind \"{kind}\": a vein's dip is at least 10 degrees");
        if (e.TryGetProperty("branches", out _))
        {
            var (lo, hi) = Pair(e, "branches", kind, 1, 8, false);
            (b.BranchMin, b.BranchMax) = ((int)lo, (int)hi);
        }
        b.DrillOnly = e.TryGetProperty("drillOnly", out var d) && d.GetBoolean();
        return b;
    }
}

/// <summary>What ground scooped or drilled out of one place held of an ore body (<see cref="ResourceField.OreCut"/>).</summary>
public struct OreTake
{
    public int Deposit; // the body's deposit (-1: none)
    public byte Material; // its material
    public float Share; // of the solid ground cut, the share that lay in the body (0 to 1)
    public float Grade; // the mean grade over that share

    /// <summary>The ore units in <paramref name="volume"/> cubic metres of cut ground.</summary>
    public readonly float UnitsIn(float volume) => volume * Share * Grade * ResourceField.UnitsPerGrade;
}

/// <summary>
/// Ore bodies in the ground (ore extraction design, PR 0 part 1; docs/sandbox/constructs/gathering-and-salvage.md "Ore bodies"):
/// each underground deposit keeps its plan shape (the ellipse, the seed, the outcrops) and gains a body under a cover, by its
/// kind's family. Ground cut inside a body gives ore at grade x <see cref="UnitsPerGrade"/> a cubic metre; ground over and
/// round it gives the ground's own material (Digging.json). A deposit's total comes from its body's volume. Everything here
/// is worked out from the seed, so every peer knows the same bodies; only the server keeps what is left (<c>Left</c>), and
/// what has been dug is the terrain log's own record, so nothing is kept per spot. Nothing allocates.
/// </summary>
public sealed partial class ResourceField : IOreShade
{
    /// <summary>Ore units a cubic metre of grade 1 (Sean, 2026-12-01: iron at 0.6 gives 60).</summary>
    public const float UnitsPerGrade = 100;

    private const float LensEdge = 0.35f; // strength over which a body thins to nothing at its deposit's edge
    private const float MaxBedDrop = 60f; // a dipping bed's far edge lies at most this much deeper than its up-dip edge (m)
    private const int MaxNear = 16; // candidate deposits a point is tested against

    /// <summary>A deposit's body drawn from its seed and its kind's ranges (after its plan shape).</summary>
    /// <remarks>A placed deposit may set its cover, grade and thickness by hand (<paramref name="cover"/> and the rest at 0 or more): the draws still happen, so the rest stays as its seed gives it.</remarks>
    private static void MakeBody(ref Deposit d, ResourceKind kind, uint h, float cover = -1, float grade = -1, float thick = -1)
    {
        d.Seed = h;
        if (kind.Body is not { } b)
            return;
        static float Lerp(ref uint h, float lo, float hi) => lo + Unit(ref h) * (hi - lo);
        d.Cover = Lerp(ref h, b.CoverMin, b.CoverMax);
        d.Thick = Lerp(ref h, b.ThickMin, b.ThickMax);
        d.Grade = Lerp(ref h, b.GradeMin, b.GradeMax);
        if (cover >= 0)
            d.Cover = cover;
        if (thick >= 0)
            d.Thick = thick;
        if (grade >= 0)
            d.Grade = grade;
        d.Depth = Lerp(ref h, b.DepthMin, b.DepthMax);
        var dip = Lerp(ref h, b.DipMin, b.DipMax) * MathF.PI / 180;
        d.Branches = (byte)Math.Clamp(b.BranchMin + (int)(Unit(ref h) * (b.BranchMax - b.BranchMin + 1)), 1, 8);
        d.Tan = b.Family == OreFamily.Veins ? 1 / MathF.Tan(dip) // (a vein: metres it moves across per metre down)
            : MathF.Min(MathF.Tan(dip), MaxBedDrop / MathF.Max(2 * d.Rz, 1)); // (a bed: metres down per metre across)
        if (b.Family == OreFamily.Pipe)
            d.Thick = MathF.Min(d.Thick, 2 * MathF.Min(d.Rx, d.Rz)); // (a pipe stays inside its plan)
        d.Total = (int)Math.Clamp(BodyUnits(d, b), 1, int.MaxValue / 2.0);
        d.Left = d.Total;
    }

    /// <summary>A deposit's place in its own frame: metres along its long axis and across it.</summary>
    private static void Frame(in Deposit d, float x, float z, out float a, out float b)
    {
        float dx = x - d.X, dz = z - d.Z;
        a = dx * d.Cos + dz * d.Sin;
        b = dz * d.Cos - dx * d.Sin;
    }

    private static float Taper(float s) => Math.Clamp(s / LensEdge, 0f, 1f);

    /// <summary>
    /// A layered body's column at (a, b): its top and bottom (metres under the ground as built) and its grade there; false where
    /// the column holds none. Beds, bowls, seams, blankets and domes; veins and pipes change with depth (<see cref="GradeIn"/>).
    /// </summary>
    private static bool Column(in Deposit d, OreFamily fam, float a, float b, float s, out float top, out float bottom, out float grade)
    {
        top = bottom = grade = 0;
        if (s <= 0)
            return false;
        var t = Taper(s);
        float u = a / d.Rx, v = b / d.Rz;
        switch (fam)
        {
            case OreFamily.Bed: // dipping across: its up-dip edge (b = -Rz) shallowest
                top = d.Cover + d.Tan * (b + d.Rz);
                bottom = top + d.Thick * t;
                grade = d.Grade * (0.85f + 0.15f * t);
                break;
            case OreFamily.Seam:
                top = MathF.Max(0, d.Cover + d.Tan * (b + d.Rz) + 1.2f * MathF.Sin(u * 3.3f + d.Phase));
                bottom = top + d.Thick * t;
                grade = d.Grade;
                break;
            case OreFamily.Blanket:
                top = d.Cover * (1 - 0.5f * t);
                bottom = top + d.Thick * t * (0.75f + 0.25f * MathF.Sin(u * 4.1f + v * 2.3f + d.Phase));
                grade = d.Grade;
                break;
            case OreFamily.Bowl:
            {
                var r2 = u * u + v * v;
                if (r2 >= 1)
                    return false;
                var r = MathF.Sqrt(r2);
                top = d.Cover;
                bottom = top + d.Thick * MathF.Sqrt(1 - r2) * MathF.Min(1, t * 2);
                grade = d.Grade * (0.75f + 0.75f * MathF.Max(0, 1 - r / 0.45f)); // (the rich core: half as rich again at its middle)
                break;
            }
            case OreFamily.Dome:
            {
                var r2 = u * u + v * v;
                if (r2 >= 1)
                    return false;
                top = d.Cover + 0.8f * d.Thick * r2; // (the cap rock's arch: highest at its middle)
                bottom = top + 0.5f * d.Thick * (1 - r2); // (a flatter floor: the pocket is a lens under the arch)
                grade = d.Grade;
                break;
            }
            default:
                return false;
        }
        return bottom > top + 0.01f;
    }

    /// <summary>The grade of a deposit's body at (a, b) in its frame, <paramref name="depth"/> metres under the ground as built (0: none).</summary>
    private float GradeIn(in Deposit d, OreBody body, float a, float b, float s, float depth)
    {
        if (depth <= 0)
            return 0;
        switch (body.Family)
        {
            case OreFamily.Veins:
                return VeinGrade(d, a, b, s, depth);
            case OreFamily.Pipe:
            {
                if (depth < d.Cover || depth > d.Cover + d.Depth)
                    return 0;
                var r = d.Thick * 0.5f * (1 - 0.4f * (depth - d.Cover) / d.Depth); // (wider at the top)
                var off = MathF.Sqrt(a * a + b * b);
                return off < r ? d.Grade * (0.8f + 0.4f * (1 - off / r)) : 0;
            }
            default:
                return Column(d, body.Family, a, b, s, out var top, out var bottom, out var grade) && depth >= top && depth < bottom ? grade : 0;
        }
    }

    /// <summary>A vein deposit: a main vein down its long axis and branches off it, each <c>Thick</c> wide, leaning by <c>Tan</c> as they go down.</summary>
    private static float VeinGrade(in Deposit d, float a, float b, float s, float depth)
    {
        if (depth < d.Cover || depth > d.Cover + d.Depth || s < -0.2f)
            return 0;
        var half = d.Thick * 0.5f;
        b -= (depth - d.Cover) * d.Tan; // (steep, not upright: deeper down the vein lies further across)
        var best = MathF.Abs(b - VeinMid(d, a));
        if (MathF.Abs(a) > d.Rx * 0.95f)
            best = float.MaxValue;
        for (var i = 1; i < d.Branches && best >= half; i++)
        {
            Branch(d, i, out var a0, out var b0, out var da, out var db, out var len);
            var t = Math.Clamp((a - a0) * da + (b - b0) * db, 0, len);
            float ex = a - (a0 + da * t), ez = b - (b0 + db * t);
            best = MathF.Min(best, MathF.Sqrt(ex * ex + ez * ez));
        }
        if (best >= half)
            return 0;
        var shoot = MathF.Max(0, MathF.Sin(a * 0.05f + d.Phase * 2)); // (rich shoots along the vein)
        return d.Grade * (0.8f + 0.8f * shoot * shoot * shoot * shoot);
    }

    /// <summary>Where the main vein lies across a vein deposit at <paramref name="a"/> metres along it.</summary>
    private static float VeinMid(in Deposit d, float a) => 0.25f * d.Rz * MathF.Sin(a / d.Rx * 2.2f + d.Phase);

    /// <summary>A vein deposit's branch <paramref name="i"/> (1 on): its root on the main vein, its way (a unit vector) and its length, in the deposit's frame.</summary>
    private static void Branch(in Deposit d, int i, out float a0, out float b0, out float da, out float db, out float len)
    {
        var h = Mix(d.Seed, 0xB4A7C000u + (uint)i);
        a0 = (Unit(ref h) * 1.3f - 0.65f) * d.Rx;
        b0 = VeinMid(d, a0);
        var turn = (0.35f + 0.5f * Unit(ref h)) * (Unit(ref h) < 0.5f ? -1 : 1) + (Unit(ref h) < 0.5f ? 0 : MathF.PI); // (20 to 50 degrees off the strike, either way)
        (da, db) = (MathF.Cos(turn), MathF.Sin(turn));
        len = (0.3f + 0.4f * Unit(ref h)) * d.Rx;
    }

    /// <summary>What a deposit's body holds, in ore units: its volume times its grade, summed over its plan.</summary>
    private static double BodyUnits(in Deposit d, OreBody b)
    {
        switch (b.Family)
        {
            case OreFamily.Pipe: // a cone cut off at 0.6 of its top radius
                return MathF.PI * MathF.Pow(d.Thick * 0.5f, 2) * d.Depth * (1 + 0.6f + 0.36f) / 3 * d.Grade * 0.93f * UnitsPerGrade;
            case OreFamily.Veins:
            {
                var len = 1.9f * d.Rx;
                for (var i = 1; i < d.Branches; i++)
                {
                    Branch(d, i, out _, out _, out _, out _, out var l);
                    len += l;
                }
                return len * d.Thick * d.Depth * d.Grade * 1.05f * UnitsPerGrade;
            }
        }
        const int n = 20;
        double sum = 0;
        float ra = d.Rx * 1.25f, rb = d.Rz * 1.25f;
        var cell = 2 * ra / n * (2 * rb / n);
        for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
            {
                float a = -ra + (i + 0.5f) * 2 * ra / n, b2 = -rb + (j + 0.5f) * 2 * rb / n;
                // (the plan strength in the deposit's frame, as Strength works it out)
                float u = a / d.Rx, v = b2 / d.Rz;
                var s = 1f + 0.22f * MathF.Sin(u * 3.1f + d.Phase) * MathF.Cos(v * 2.7f + d.Phase) - MathF.Sqrt(u * u + v * v);
                if (Column(d, b.Family, a, b2, s, out var top, out var bottom, out var grade))
                    sum += (bottom - top) * grade * cell;
            }
        return sum * UnitsPerGrade;
    }

    /// <summary>The underground deposits whose plan reaches near (x, z) of a face, into <paramref name="into"/> (at most <see cref="MaxNear"/>).</summary>
    private int Near(int face, float x, float z, Span<int> into)
    {
        var n = 0;
        for (var k = 0; k < _grid.Length && n < into.Length; k++)
        {
            if (_table.Kinds[k].Surface || _nx[k] == 0)
                continue;
            var cx = (int)MathF.Floor((x + _halfX) / _cell[k]);
            var cz = (int)MathF.Floor((z + _halfZ) / _cell[k]);
            var reach = (int)MathF.Ceiling(_rmax[k] * 1.25f / _cell[k]);
            for (var j = Math.Max(cz - reach, 0); j <= Math.Min(cz + reach, _nz[k] - 1); j++)
                for (var i = Math.Max(cx - reach, 0); i <= Math.Min(cx + reach, _nx[k] - 1); i++)
                {
                    var di = _grid[k][(face * _nz[k] + j) * _nx[k] + i];
                    if (di >= 0 && n < into.Length && Strength(_deposits[di], x, z) > -0.3f)
                        into[n++] = di;
                }
        }
        foreach (var di in _placed)
            if (n < into.Length && _deposits[di].Face == face && !_table.Kinds[_deposits[di].Kind].Surface && Strength(_deposits[di], x, z) > -0.3f)
                into[n++] = di;
        return n;
    }

    /// <summary>The richest body among <paramref name="near"/> at a field point, <paramref name="depth"/> m down (gas too when <paramref name="gas"/>): its grade, or 0.</summary>
    private float BestIn(ReadOnlySpan<int> near, float x, float z, float depth, bool gas, out int deposit)
    {
        deposit = -1;
        var best = 0f;
        foreach (var di in near)
        {
            var d = _deposits[di];
            if (_table.Kinds[d.Kind].Body is not { } body || body.DrillOnly && !gas)
                continue;
            Frame(d, x, z, out var a, out var b);
            var g = GradeIn(d, body, a, b, Strength(d, x, z), depth);
            if (g > best)
                (best, deposit) = (g, di);
        }
        return best;
    }

    /// <summary>How deep a world point lies under the ground as built (m; negative: over it).</summary>
    public float DepthUnder(Vector3 p) => DepthOf(p);

    /// <summary>The ground's top as built over a world point, and how deep the point lies under it (m).</summary>
    private float DepthOf(Vector3 p)
    {
        if (_planet is { } pl)
        {
            var rel = p - pl.Center;
            var len = rel.Length();
            if (len < 1)
                return float.MaxValue;
            var dir = rel / len;
            return (float)(pl.Radius + pl.HeightAt(dir.X, dir.Y, dir.Z)) - len;
        }
        return BuiltTop(p.X, p.Z) - p.Y;
    }

    private float BuiltTop(float x, float z) => _map.Terrain is { } t ? t.BaseGroundTop(x, z) : _map.GroundHeight(x, z);

    /// <summary>
    /// The ore at a world point (flat map or planetoid), as the ground was built: its kind and grade, or null. Gas bodies (helium)
    /// answer too: only a drill gets them out.
    /// </summary>
    public ResourceKind? OreAt(Vector3 p, out float grade, out int deposit)
    {
        Locate(p, out var f, out var x, out var z);
        Span<int> near = stackalloc int[MaxNear];
        var n = Near(f, x, z, near);
        deposit = -1;
        grade = n == 0 ? 0 : BestIn(near[..n], x, z, DepthOf(p), true, out deposit);
        return deposit < 0 ? null : _table.Kinds[_deposits[deposit].Kind];
    }

    /// <summary>
    /// What a ball of ground (a scoop's bite, the ground drill's scoop) cuts out of an ore body: the body most of its ore is in,
    /// the share of its solid ground in it and the mean grade. Sampled on a 4 x 4 x 4 grid inside the ball, under the ground as
    /// built; the cut's volume itself comes from the terrain (what is already dug isn't there to cut). False: no ore.
    /// </summary>
    public bool OreCut(Vector3 at, float radius, out OreTake take)
    {
        take = new OreTake { Deposit = -1 };
        Locate(at, out var f, out var x, out var z);
        Span<int> near = stackalloc int[MaxNear];
        var n = Near(f, x, z, near);
        if (n == 0)
            return false;
        near = near[..n];
        var up = _planet is { } pl ? Vector3.Normalize(at - pl.Center) : Vector3.UnitY;
        var top = DepthOf(at); // (depth of the middle: a sample's depth is this less its height over the middle)
        Span<int> hits = stackalloc int[MaxNear];
        Span<float> grades = stackalloc float[MaxNear];
        var kept = 0;
        const int g = 4;
        for (var k = 0; k < g * g * g; k++)
        {
            var o = new Vector3((k % g + 0.5f) / g * 2 - 1, (k / g % g + 0.5f) / g * 2 - 1, (k / (g * g) + 0.5f) / g * 2 - 1);
            if (o.LengthSquared() > 1)
                continue;
            var p = at + o * radius;
            var depth = top - Vector3.Dot(p - at, up);
            if (depth <= 0)
                continue;
            kept++;
            float px = x, pz = z;
            if (_planet != null)
            {
                Locate(p, out var pf, out px, out pz);
                if (pf != f)
                {
                    kept--;
                    continue; // (over a cube face's seam: the candidates are this face's deposits)
                }
            }
            else
                (px, pz) = (p.X, p.Z);
            var grade = BestIn(near, px, pz, depth, false, out var di);
            if (di < 0)
                continue;
            var slot = near.IndexOf(di);
            hits[slot]++;
            grades[slot] += grade;
        }
        var bi = -1;
        for (var i = 0; i < n; i++)
            if (hits[i] > 0 && (bi < 0 || hits[i] > hits[bi]))
                bi = i;
        if (bi < 0 || kept == 0)
            return false;
        var dep = _deposits[near[bi]];
        if (dep.Left <= 0)
            return false; // (worked out: what is left of its body is the ground's own, as a drill finds it)
        take = new OreTake
        {
            Deposit = near[bi],
            Material = RecyclingTable.Current.IdOf(_table.Kinds[dep.Kind].Material),
            Share = (float)hits[bi] / kept,
            Grade = grades[bi] / hits[bi],
        };
        return take.Material != 0;
    }

    /// <summary>
    /// What a box of ground (a trencher's bench cut, ConstructCutters.cs) cuts out of an ore body, as <see cref="OreCut"/> does for a
    /// ball: <paramref name="a"/> and <paramref name="b"/> are the ends of its floor's middle line, <paramref name="half"/> its half
    /// width and <paramref name="height"/> how far it reaches up from its floor. Sampled 6 along by 3 across by 4 up, under the ground
    /// as built. False: no ore.
    /// </summary>
    public bool OreCutBox(Vector3 a, Vector3 b, float half, float height, out OreTake take)
    {
        take = new OreTake { Deposit = -1 };
        var mid = (a + b) * 0.5f;
        Locate(mid, out var f, out var x, out var z);
        Span<int> near = stackalloc int[MaxNear];
        var n = Near(f, x, z, near);
        if (n == 0)
            return false;
        near = near[..n];
        var up = _planet is { } pl ? Vector3.Normalize(mid - pl.Center) : Vector3.UnitY;
        var line = b - a;
        line -= up * Vector3.Dot(line, up);
        var across = line.LengthSquared() > 1e-4f ? Vector3.Normalize(Vector3.Cross(up, line)) : Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        Span<int> hits = stackalloc int[MaxNear];
        Span<float> grades = stackalloc float[MaxNear];
        var kept = 0;
        const int na = 6, nc = 3, nu = 4;
        for (var k = 0; k < na * nc * nu; k++)
        {
            var fa = (k % na + 0.5f) / na;
            var fc = ((k / na) % nc + 0.5f) / nc * 2 - 1;
            var fu = (k / (na * nc) + 0.5f) / nu;
            var p = Vector3.Lerp(a, b, fa) + across * (fc * half) + up * (fu * height);
            var depth = DepthOf(p);
            if (depth <= 0)
                continue;
            kept++;
            float px = x, pz = z;
            if (_planet != null)
            {
                Locate(p, out var pf, out px, out pz);
                if (pf != f)
                {
                    kept--;
                    continue; // (over a cube face's seam: the candidates are this face's deposits)
                }
            }
            else
                (px, pz) = (p.X, p.Z);
            var grade = BestIn(near, px, pz, depth, false, out var di);
            if (di < 0)
                continue;
            var slot = near.IndexOf(di);
            hits[slot]++;
            grades[slot] += grade;
        }
        var bi = -1;
        for (var i = 0; i < n; i++)
            if (hits[i] > 0 && (bi < 0 || hits[i] > hits[bi]))
                bi = i;
        if (bi < 0 || kept == 0)
            return false;
        var dep = _deposits[near[bi]];
        if (dep.Left <= 0)
            return false;
        take = new OreTake
        {
            Deposit = near[bi],
            Material = RecyclingTable.Current.IdOf(_table.Kinds[dep.Kind].Material),
            Share = (float)hits[bi] / kept,
            Grade = grades[bi] / hits[bi],
        };
        return take.Material != 0;
    }

    /// <summary>
    /// What a bore (<see cref="DigKind.Bore"/>: a round cut of radius <paramref name="r"/> along <paramref name="a"/> to <paramref name="b"/>)
    /// cuts out of an ore body, as <see cref="OreCut"/> does for a ball: sampled 6 along its line by 12 across its round, under the ground as
    /// built. False: no ore.
    /// </summary>
    public bool OreCutBore(Vector3 a, Vector3 b, float r, out OreTake take)
    {
        take = new OreTake { Deposit = -1 };
        var mid = (a + b) * 0.5f;
        Locate(mid, out var f, out var x, out var z);
        Span<int> near = stackalloc int[MaxNear];
        var n = Near(f, x, z, near);
        if (n == 0)
            return false;
        near = near[..n];
        var up = _planet is { } pl ? Vector3.Normalize(mid - pl.Center) : Vector3.UnitY;
        var axis = b - a;
        var dir = axis.LengthSquared() > 1e-4f ? Vector3.Normalize(axis) : up;
        var e1 = Vector3.Cross(dir, MathF.Abs(Vector3.Dot(dir, up)) < 0.9f ? up : MathF.Abs(dir.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ);
        e1 = Vector3.Normalize(e1);
        var e2 = Vector3.Cross(dir, e1);
        Span<int> hits = stackalloc int[MaxNear];
        Span<float> grades = stackalloc float[MaxNear];
        var kept = 0;
        const int na = 6, g = 4;
        for (var k = 0; k < na * g * g; k++)
        {
            float gx = (k % g + 0.5f) / g * 2 - 1, gy = (k / g % g + 0.5f) / g * 2 - 1;
            if (gx * gx + gy * gy > 1)
                continue;
            var p = Vector3.Lerp(a, b, (k / (g * g) + 0.5f) / na) + e1 * (gx * r) + e2 * (gy * r);
            var depth = DepthOf(p);
            if (depth <= 0)
                continue;
            kept++;
            float px = x, pz = z;
            if (_planet != null)
            {
                Locate(p, out var pf, out px, out pz);
                if (pf != f)
                {
                    kept--;
                    continue; // (over a cube face's seam: the candidates are this face's deposits)
                }
            }
            else
                (px, pz) = (p.X, p.Z);
            var grade = BestIn(near, px, pz, depth, false, out var di);
            if (di < 0)
                continue;
            var slot = near.IndexOf(di);
            hits[slot]++;
            grades[slot] += grade;
        }
        var bi = -1;
        for (var i = 0; i < n; i++)
            if (hits[i] > 0 && (bi < 0 || hits[i] > hits[bi]))
                bi = i;
        if (bi < 0 || kept == 0)
            return false;
        var dep = _deposits[near[bi]];
        if (dep.Left <= 0)
            return false;
        take = new OreTake
        {
            Deposit = near[bi],
            Material = RecyclingTable.Current.IdOf(_table.Kinds[dep.Kind].Material),
            Share = (float)hits[bi] / kept,
            Grade = grades[bi] / hits[bi],
        };
        return take.Material != 0;
    }

    /// <summary>Server: ore cut out of a deposit's body comes off what it holds.</summary>
    public void TakeOre(int deposit, int units)
    {
        if ((uint)deposit >= (uint)_deposits.Count || units <= 0)
            return;
        var d = _deposits[deposit];
        d.Left = Math.Max(0, d.Left - units);
        _deposits[deposit] = d;
    }

    /// <summary>
    /// A dug face's colour where it cuts an ore body (<see cref="IOreShade"/>): the kind's outcrop colour, so a player sees the
    /// seam in a bench and can follow it. Asked by the dug ground's meshing (maybe off the main thread): reads only what doesn't
    /// change after the field is made.
    /// </summary>
    public bool OreTint(Vector3 p, float depth, out Vector3 tint)
    {
        tint = default;
        Locate(p, out var f, out var x, out var z);
        Span<int> near = stackalloc int[MaxNear];
        var n = Near(f, x, z, near);
        if (n == 0 || BestIn(near[..n], x, z, depth, false, out var di) <= 0)
            return false;
        tint = Vector3.Min(_table.Kinds[_deposits[di].Kind].OutcropTint * 1.15f, Vector3.One);
        return true;
    }

    /// <summary>A deposit's body in words ("bed 8.2 m thick under 4.1 m, dip 14 deg, grade 0.62, 1,204,000 units, 1,190,000 left"), for the checks.</summary>
    public string BodyText(int deposit)
    {
        var d = _deposits[deposit];
        var kind = _table.Kinds[d.Kind];
        if (kind.Body is not { } b)
            return kind.Name;
        var shape = b.Family switch
        {
            OreFamily.Bed => $"bed {d.Thick:0.#} m thick under {d.Cover:0.#} m, dropping {d.Tan * 2 * d.Rz:0} m across",
            OreFamily.Seam => $"seam {d.Thick:0.#} m thick under {d.Cover:0.#} m",
            OreFamily.Blanket => $"blanket {d.Thick:0.#} m thick under {d.Cover:0.#} m",
            OreFamily.Bowl => $"bowl {d.Thick:0} m deep under {d.Cover:0.#} m",
            OreFamily.Dome => $"dome {d.Thick:0.#} m high under {d.Cover:0.#} m of cap rock",
            OreFamily.Veins => $"{d.Branches} veins {d.Thick:0.#} m wide from {d.Cover:0.#} m down to {d.Cover + d.Depth:0} m, dip {MathF.Atan(1 / d.Tan) * 180 / MathF.PI:0} deg",
            OreFamily.Pipe => $"pipe {d.Thick:0} m across from {d.Cover:0} m down to {d.Cover + d.Depth:0} m",
            _ => "",
        };
        return $"{kind.Name}: {shape}, plan {2 * d.Rx:0} x {2 * d.Rz:0} m, grade {d.Grade:0.00}, {d.Total:N0} units, {d.Left:N0} left";
    }

    /// <summary>The deposit index nearest a world point's plan (any kind underground), or -1.</summary>
    public int NearestDeposit(Vector3 p)
    {
        Locate(p, out var f, out var x, out var z);
        var (best, bi) = (float.MaxValue, -1);
        for (var i = 0; i < _deposits.Count; i++)
        {
            var d = _deposits[i];
            if (d.Face != f || _table.Kinds[d.Kind].Surface)
                continue;
            var dist = (d.X - x) * (d.X - x) + (d.Z - z) * (d.Z - z);
            if (dist < best)
                (best, bi) = (dist, i);
        }
        return bi;
    }

    /// <summary>A deposit's middle as a world point on the ground as built.</summary>
    public Vector3 MiddleOf(int deposit)
    {
        var d = _deposits[deposit];
        if (_planet is { } pl)
        {
            var dir = DirOf(d.Face, d.X, d.Z);
            return pl.Center + dir * (float)(pl.Radius + pl.HeightAt(dir.X, dir.Y, dir.Z));
        }
        return new Vector3(d.X, BuiltTop(d.X, d.Z), d.Z);
    }

    /// <summary>A world point <paramref name="along"/> and <paramref name="across"/> metres from a deposit's middle in its frame, <paramref name="depth"/> m under the ground as built.</summary>
    public Vector3 PointIn(int deposit, float along, float across, float depth)
    {
        var d = _deposits[deposit];
        float x = d.X + along * d.Cos - across * d.Sin, z = d.Z + along * d.Sin + across * d.Cos;
        if (_planet is { } pl)
        {
            var dir = DirOf(d.Face, x, z);
            return pl.Center + dir * (float)(pl.Radius + pl.HeightAt(dir.X, dir.Y, dir.Z) - depth);
        }
        return new Vector3(x, BuiltTop(x, z) - depth, z);
    }

    /// <summary>The plan half-sizes of a deposit (along, across, m).</summary>
    public (float Along, float Across) PlanOf(int deposit) => (_deposits[deposit].Rx, _deposits[deposit].Rz);

    /// <summary>What a deposit's body holds when full, and what is left (ore units).</summary>
    public int TotalOf(int deposit) => _deposits[deposit].Total;

    public int LeftOf(int deposit) => _deposits[deposit].Left;

    /// <summary>How deep a deposit's body goes at most under the ground as built (m).</summary>
    public float DeepestOf(int deposit)
    {
        var d = _deposits[deposit];
        return _table.Kinds[d.Kind].Body?.Family switch
        {
            OreFamily.Veins or OreFamily.Pipe => d.Cover + d.Depth,
            OreFamily.Bed => d.Cover + d.Tan * 2 * d.Rz + d.Thick,
            OreFamily.Dome => d.Cover + d.Thick * 0.9f,
            _ => d.Cover + d.Thick + 1.5f,
        };
    }

    /// <summary>A deposit's kind.</summary>
    public ResourceKind KindOf(int deposit) => _table.Kinds[_deposits[deposit].Kind];
}

/// <summary>What dug ground's meshing asks of the ore under it (ResourceField: faces cut through a body draw in its colour).</summary>
public interface IOreShade
{
    /// <summary>The colour of ore at a world point <paramref name="depth"/> metres under the ground as built, or false.</summary>
    bool OreTint(Vector3 p, float depth, out Vector3 tint);
}
