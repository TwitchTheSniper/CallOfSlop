using System.Numerics;
using System.Runtime.CompilerServices;

namespace CallOfSlop;

/// <summary>
/// Hull dents drawn (docs/sandbox/constructs/damage-look.md, brief 2; the dents themselves are HullDents.cs). A band a dent reaches is
/// meshed again on a worker from its look: its triangles cut finer near the dent (each edge split by its own ends alone, so a band and
/// its neighbour cut a shared edge alike and no crack opens) and moved along the dent's way, with a raised crease round it and the paint
/// darkened at its middle; skin near a window stays put. The band is then drawn on its own and its range in the merged mesh zeroed, so
/// nothing else of the ship is merged or sent again. Looks only: the band's collider, its rooms and the light bake are untouched.
/// </summary>
public static partial class ConstructRender
{
    /// <summary>A band drawn dented: its mesh, the job making it, and a hash of the dents it was made for.</summary>
    private sealed class DentedBand
    {
        public Renderer.DesignGpu? Gpu;
        public Task<DentMesh?>? Job;
        public ulong Hash, JobHash;
        public bool Hidden;
    }

    private sealed class DentMesh
    {
        public required float[] Pos, Nor;
        public required uint[] Col;
        public int Count;
    }

    /// <summary>Band re-meshes started in one frame, over every body (a burst waits its turn).</summary>
    public const int DentStartsPerFrame = 3;

    /// <summary>Most vertices one dented band may have (a cut stops refining past it).</summary>
    public const int DentMaxVertices = 240_000;

    /// <summary>Turned off by --no-dents (the bands drawn whole).</summary>
    public static bool DentsDrawn = true;

    /// <summary>Bands re-meshed since the start, and the last one's time on its worker (ms), for the checks and the F9 window.</summary>
    public static int DentMeshes;
    public static double LastDentMs;

    private static int _dentStarts;

    private static readonly ConditionalWeakTable<DesignParts.Look, float[]> _lookBox = [];

    /// <summary>Once a frame for a design body: bands whose dents changed are meshed again, finished ones go up.</summary>
    private static void StepDents(Renderer gfx, Construct c, DesignSet set)
    {
        // Finished jobs: their meshes up, their ranges in the merged mesh hidden.
        foreach (var (i, db) in set.Dented)
        {
            if (db.Job is not { IsCompleted: true } job)
                continue;
            db.Job = null;
            var m = job.IsCompletedSuccessfully ? job.Result : null;
            if (m == null)
                continue;
            db.Gpu = gfx.UploadDesign(db.Gpu, m.Pos, m.Nor, m.Col, m.Count);
            db.Hash = db.JobHash;
            if (!db.Hidden && set.Gpu is { } g && i < set.PartLength.Length)
            {
                gfx.HideDesignRange(g, set.PartFirst[i], set.PartLength[i]);
                db.Hidden = true;
            }
        }
        if (set.DentStamp == c.DentStamp || !DentsDrawn || c.Dents == null || set.Gpu == null)
            return;
        var all = true;
        var dents = c.Dents.AsSpan(0, c.DentCount);
        for (var i = 0; i < c.PartCount && i < set.PartLength.Length; i++)
        {
            if (set.PartLength[i] == 0 || !DesignParts.IsBand(c.Parts[i].D) || DesignParts.LookOf(c.Parts[i].D) is not { } l)
                continue;
            BandBox(c, i, l, out var lo, out var hi);
            var h = 14695981039346656037ul;
            var any = false;
            foreach (ref readonly var d in dents)
            {
                if (!Reaches(d, lo, hi))
                    continue;
                any = true;
                h = (h ^ (ulong)d.Pos.GetHashCode()) * 1099511628211ul;
                h = (h ^ (ulong)(uint)HashCode.Combine(d.Dir, d.Radius, d.Depth, d.Out, d.Hits)) * 1099511628211ul;
            }
            if (!any && !set.Dented.ContainsKey(i))
                continue; // (a band once dented and now cleared, HullDents.Clear, is meshed again with none: as it was)
            if (!set.Dented.TryGetValue(i, out var db))
                set.Dented[i] = db = new DentedBand();
            if (db.Hash == h && db.Job == null || db.Job != null && db.JobHash == h)
                continue;
            if (db.Job != null || _dentStarts >= DentStartsPerFrame)
            {
                all = false; // (its turn comes: the stamp is left so this runs again)
                continue;
            }
            _dentStarts++;
            db.JobHash = h;
            db.Job = StartDentJob(c, i, l, dents.ToArray());
        }
        if (all)
            set.DentStamp = c.DentStamp;
    }

    /// <summary>Does dent <paramref name="d"/> reach a box (the body's rest frame)?</summary>
    private static bool Reaches(in HullDent d, Vector3 lo, Vector3 hi)
    {
        var r = d.Radius * 1.4f;
        var q = Vector3.Clamp(d.Pos, lo, hi);
        return Vector3.DistanceSquared(q, d.Pos) <= r * r;
    }

    /// <summary>Band <paramref name="i"/>'s look's bounds in the body's rest frame (its own bounds' corners turned there).</summary>
    private static void BandBox(Construct c, int i, DesignParts.Look l, out Vector3 lo, out Vector3 hi)
    {
        if (!_lookBox.TryGetValue(l, out var b))
        {
            b = [float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue];
            for (var v = 0; v < l.Vertices; v++)
                for (var k = 0; k < 3; k++)
                {
                    b[k] = MathF.Min(b[k], l.Pos[v * 3 + k]);
                    b[3 + k] = MathF.Max(b[3 + k], l.Pos[v * 3 + k]);
                }
            _lookBox.AddOrUpdate(l, b);
        }
        ref var p = ref c.Parts[i];
        c.RestPose(p.Seg, out var sq, out var st);
        var q = sq * Rot24.Quat(p.Rot);
        var t = st + Vector3.Transform(p.Pos, sq);
        (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        for (var k = 0; k < 8; k++)
        {
            var w = t + Vector3.Transform(new Vector3(b[(k & 1) != 0 ? 3 : 0], b[(k & 2) != 0 ? 4 : 1], b[(k & 4) != 0 ? 5 : 2]), q);
            (lo, hi) = (Vector3.Min(lo, w), Vector3.Max(hi, w));
        }
    }

    /// <summary>The band's look as the merged mesh has it (and its glass, where the skin stays put), handed to a worker.</summary>
    private static Task<DentMesh?> StartDentJob(Construct c, int i, DesignParts.Look l, HullDent[] dents)
    {
        var n = l.Vertices - l.GlassVertices;
        var pos = new float[n * 3];
        var nor = new float[n * 3];
        var col = new uint[n];
        n = AddLook(c, i, l, pos, nor, col, 0, n, Glass.Solid);
        var gn = l.GlassVertices;
        var gpos = new float[gn * 3];
        if (gn > 0)
            gn = AddLook(c, i, l, gpos, new float[gn * 3], new uint[gn], 0, gn, Glass.Only);
        // What sits in the skin and doesn't move with it (a hull window, a hatch, a socket, armour): the skin round it stays put.
        BandBox(c, i, l, out var blo, out var bhi);
        var fixedBoxes = new List<(Vector3, Vector3, float)>();
        for (var j = 0; j < c.PartCount; j++)
        {
            if (j == i || DesignParts.ElementOfDef(c.Parts[j].D) is not { Kind: "piece" or "armour" or "door" or "engine" or "join" } ej
                || DesignParts.LookOf(c.Parts[j].D) is not { Vertices: > 0 } lj)
                continue;
            BandBox(c, j, lj, out var lo, out var hi);
            var size = hi - lo;
            var thin = MathF.Min(size.X, MathF.Min(size.Y, size.Z)) < 0.6f; // (a join is a ring: its box is thin across the hull, however wide)
            if (ej.Kind == "join" ? !thin : MathF.Max(size.X, MathF.Max(size.Y, size.Z)) > 8f)
                continue;
            if (lo.X > bhi.X + 0.5f || lo.Y > bhi.Y + 0.5f || lo.Z > bhi.Z + 0.5f || hi.X < blo.X - 0.5f || hi.Y < blo.Y - 0.5f || hi.Z < blo.Z - 0.5f)
                continue;
            fixedBoxes.Add((lo, hi, ej.Kind == "join" ? 0f : 0.15f)); // (a join between hull sections: the skin eases to it over its last 15 cm; a piece set in it keeps 15 cm round it still)
        }
        return RunDentJob(pos, nor, col, n, gpos, gn, dents, [.. fixedBoxes]);
    }

    private static Task<DentMesh?> RunDentJob(float[] pos, float[] nor, uint[] col, int n, float[] gpos, int gn, HullDent[] dents, (Vector3, Vector3, float)[] fixedBoxes) =>
        Task.Run(() => DentBand(pos, nor, col, n, gpos, gn, dents, fixedBoxes));

    /// <summary>The dented mesh of one band (on a worker): its triangles cut finer near each dent and moved by them.</summary>
    private static DentMesh? DentBand(float[] pos, float[] nor, uint[] col, int n, float[] gpos, int gn, HullDent[] dents, (Vector3, Vector3, float)[] fixedBoxes)
    {
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var v = 0; v < n * 3; v++)
            pos[v] = MathF.Round(pos[v] * 10000f) / 10000f; // (to a tenth of a millimetre: a band and its neighbour cut a shared edge alike)
        var job = new DentJob(dents, gpos, gn, fixedBoxes);
        var plates = PlateSet.Make(pos, nor, col, n, dents);
        job.Plates = plates;
        for (var t = 0; t + 2 < n; t += 3)
        {
            var p = plates?.Of[t / 3] ?? -1;
            if (p >= 0 && plates!.Stage[p] == 3)
                continue; // (gone: the frames show through)
            job.Plate = p;
            var a = new Vector3(pos[t * 3], pos[t * 3 + 1], pos[t * 3 + 2]);
            var b = new Vector3(pos[t * 3 + 3], pos[t * 3 + 4], pos[t * 3 + 5]);
            var cc = new Vector3(pos[t * 3 + 6], pos[t * 3 + 7], pos[t * 3 + 8]);
            var nn = new Vector3(nor[t * 3], nor[t * 3 + 1], nor[t * 3 + 2]);
            job.Tri(a, b, cc, nn, col[t], 0);
        }
        if (plates != null)
        {
            job.Plate = -1;
            for (var p = 0; p < plates.Stage.Length; p++)
                if (plates.Stage[p] >= 2)
                    Members(plates, p, job.Raw);
        }
        var m = job.Finish();
        LastDentMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        Interlocked.Increment(ref DentMeshes);
        return m;
    }

    private sealed class DentJob(HullDent[] dents, float[] gpos, int gn, (Vector3, Vector3, float)[] fixedBoxes)
    {
        private readonly List<float> _pos = new(4096), _nor = new(4096);
        private readonly List<uint> _col = new(1400);
        private readonly (Vector3 Lo, Vector3 Hi, float Still)[] _glass = [.. GlassBoxes(gpos, gn), .. fixedBoxes];
        private readonly Vector3[] _t1 = Tangent(dents, 1), _t2 = Tangent(dents, 2);
        public PlateSet? Plates;
        public int Plate = -1; // (the loose plate the triangles now emitted are of, or -1)
        private const int MaxDepth = 8;
        private const float MinEdge = 0.03f;

        private static (Vector3, Vector3, float)[] GlassBoxes(float[] g, int gn)
        {
            var o = new (Vector3, Vector3, float)[gn / 3];
            for (var t = 0; t < o.Length; t++)
            {
                var a = new Vector3(g[t * 9], g[t * 9 + 1], g[t * 9 + 2]);
                var b = new Vector3(g[t * 9 + 3], g[t * 9 + 4], g[t * 9 + 5]);
                var c = new Vector3(g[t * 9 + 6], g[t * 9 + 7], g[t * 9 + 8]);
                o[t] = (Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)), 0.15f);
            }
            return o;
        }

        /// <summary>Each dent's first (1) or second (2) way across its face.</summary>
        private static Vector3[] Tangent(HullDent[] dents, int which)
        {
            var o = new Vector3[dents.Length];
            for (var k = 0; k < dents.Length; k++)
            {
                var d = dents[k].Dir;
                var t1 = Vector3.Normalize(Vector3.Cross(d, MathF.Abs(d.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
                o[k] = which == 1 ? t1 : Vector3.Cross(d, t1);
            }
            return o;
        }

        /// <summary>Is edge a-b cut in two? By its two ends alone (and alike either way round), so both triangles that share it agree.</summary>
        private bool Split(Vector3 a, Vector3 b)
        {
            var len = Vector3.Distance(a, b);
            if (len < MinEdge)
                return false;
            if (len > 0.3f && Plate >= 0 && Plates!.Stage[Plate] == 1 && Plates.EdgeDist(Plate, (a + b) * 0.5f) > 0.002f)
                return true; // (inside a bowed plate: cut fine enough to bend; its outline is left as its neighbour cuts it)
            var ab = b - a;
            var l2 = MathF.Max(ab.LengthSquared(), 1e-12f);
            foreach (ref readonly var d in dents.AsSpan())
            {
                var u = Math.Clamp(Vector3.Dot(d.Pos - a, ab) / l2, 0f, 1f);
                var q = a + ab * u;
                var reach = d.Radius * 1.4f;
                if (Vector3.DistanceSquared(q, d.Pos) > reach * reach)
                    continue;
                if (len > MathF.Max(d.Radius * 0.2f, MinEdge))
                    return true;
            }
            return false;
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 n, uint col, int depth)
        {
            var full = _col.Count > DentMaxVertices - 12;
            var sab = depth < MaxDepth && !full && Split(a, b);
            var sbc = depth < MaxDepth && !full && Split(b, c);
            var sca = depth < MaxDepth && !full && Split(c, a);
            if (!sab && !sbc && !sca)
            {
                Emit(a, b, c, n, col);
                return;
            }
            var ab = (a + b) * 0.5f;
            var bc = (b + c) * 0.5f;
            var ca = (c + a) * 0.5f;
            depth++;
            switch ((sab ? 1 : 0) | (sbc ? 2 : 0) | (sca ? 4 : 0))
            {
                case 1:
                    Tri(a, ab, c, n, col, depth);
                    Tri(ab, b, c, n, col, depth);
                    break;
                case 2:
                    Tri(a, b, bc, n, col, depth);
                    Tri(a, bc, c, n, col, depth);
                    break;
                case 4:
                    Tri(a, b, ca, n, col, depth);
                    Tri(ca, b, c, n, col, depth);
                    break;
                case 3:
                    Tri(ab, b, bc, n, col, depth);
                    Tri(a, ab, bc, n, col, depth);
                    Tri(a, bc, c, n, col, depth);
                    break;
                case 6:
                    Tri(bc, c, ca, n, col, depth);
                    Tri(a, b, bc, n, col, depth);
                    Tri(a, bc, ca, n, col, depth);
                    break;
                case 5:
                    Tri(a, ab, ca, n, col, depth);
                    Tri(ab, b, c, n, col, depth);
                    Tri(ab, c, ca, n, col, depth);
                    break;
                default:
                    Tri(a, ab, ca, n, col, depth);
                    Tri(ab, b, bc, n, col, depth);
                    Tri(ca, bc, c, n, col, depth);
                    Tri(ab, bc, ca, n, col, depth);
                    break;
            }
        }

        /// <summary>How far a point of the skin is moved (the body's rest frame), and how bare its paint is (0 to 1).</summary>
        private Vector3 Move(Vector3 p, out float bare)
        {
            Vector3 pin = Vector3.Zero, pout = Vector3.Zero;
            bare = 0f;
            for (var k = 0; k < dents.Length; k++)
            {
                ref readonly var d = ref dents[k];
                var v = p - d.Pos;
                var along = Vector3.Dot(v, d.Dir);
                if (MathF.Abs(along) > MathF.Max(0.25f, d.Radius * 0.6f))
                    continue; // (the hull's far side, or a deck behind: not this dent's)
                var x = Vector3.Dot(v, _t1[k]);
                var y = Vector3.Dot(v, _t2[k]);
                var r = MathF.Sqrt(x * x + y * y);
                if (r > d.Radius * 1.4f)
                    continue;
                // An uneven outline (the same on every PC: from its place), and its depth: a smooth bowl, a raised crease round it.
                var ph = d.Pos.X * 7.1f + d.Pos.Y * 3.3f + d.Pos.Z * 5.7f;
                var ang = MathF.Atan2(y, x);
                var s = r / d.Radius * (1f + 0.13f * MathF.Sin(3f * ang + ph) + 0.07f * MathF.Sin(5f * ang + ph * 1.7f));
                var bowl = s < 1f ? (1f - s * s) * (1f - s * s) : 0f;
                var crease = MathF.Exp(-MathF.Pow((s - 1.02f) / 0.13f, 2f)) * 0.22f;
                var push = d.Dir * (d.Depth * (bowl - crease));
                if (d.Out)
                    pout += push;
                else
                    pin += push;
                bare = MathF.Max(bare, Math.Clamp((bowl - 0.55f) * 2.5f, 0f, 1f) * Math.Clamp(d.Depth / 0.02f, 0f, 1f));
            }
            if (pin.Length() > HullDents.MaxIn)
                pin = Vector3.Normalize(pin) * HullDents.MaxIn;
            if (pout.Length() > HullDents.MaxOut)
                pout = Vector3.Normalize(pout) * HullDents.MaxOut;
            var move = pin + pout;
            if (move == Vector3.Zero)
                return move;
            // Skin by what doesn't move stays put: by a window, a hatch or a socket (its frame and the skin's reveal round it) still for
            // 15 cm and eased in over 30 cm past that; at a join between hull sections eased in over 15 cm, so no step opens there.
            var keep = 1f;
            foreach (var (lo, hi, still) in _glass)
            {
                var dist = Vector3.Distance(Vector3.Clamp(p, lo, hi), p);
                var ease = still > 0f ? 0.3f : 0.15f;
                if (dist < still + ease)
                {
                    var w = Math.Clamp((dist - still) / ease, 0f, 1f);
                    keep = MathF.Min(keep, w * w * (3f - 2f * w));
                }
            }
            move *= keep;
            bare *= keep;
            return move;
        }

        private void Emit(Vector3 a, Vector3 b, Vector3 c, Vector3 n, uint col)
        {
            var ma = a + Move(a, out var ba);
            var mb = b + Move(b, out var bb);
            var mc = c + Move(c, out var bc);
            if (Plate >= 0 && Plates!.Stage[Plate] == 1)
                (ma, mb, mc) = (ma + Plates.Bow(Plate, a), mb + Plates.Bow(Plate, b), mc + Plates.Bow(Plate, c));
            else if (Plate >= 0 && Plates!.Stage[Plate] == 2)
            {
                ref readonly var sw = ref Plates.Swing[Plate];
                (ma, mb, mc) = (Vector3.Transform(ma, sw), Vector3.Transform(mb, sw), Vector3.Transform(mc, sw));
                n = Vector3.TransformNormal(n, sw);
            }
            var f = Vector3.Cross(mb - ma, mc - ma);
            var fl = f.Length();
            f = fl > 1e-12f ? f / fl : n;
            if (Vector3.Dot(f, n) < 0f)
                f = -f; // (the same side as the look's: the winding is left as it was)
            Add(ma, f, Bare(col, ba));
            Add(mb, f, Bare(col, bb));
            Add(mc, f, Bare(col, bc));
        }

        /// <summary>Paint cracked to dark metal at a dent's middle (its alpha, the skin's tag, kept).</summary>
        private static uint Bare(uint col, float bare)
        {
            if (bare <= 0f)
                return col;
            var k = 1f - 0.45f * bare;
            var r = (uint)((col & 0xff) * k);
            var g = (uint)((col >> 8 & 0xff) * k);
            var b = (uint)((col >> 16 & 0xff) * k);
            return col & 0xff000000u | b << 16 | g << 8 | r;
        }

        /// <summary>A triangle added as it is (the members under a loose plate): flat, lit from the side it faces.</summary>
        public void Raw(Vector3 a, Vector3 b, Vector3 c, uint col)
        {
            if (_col.Count > DentMaxVertices - 3)
                return;
            var f = Vector3.Cross(b - a, c - a);
            var fl = f.Length();
            if (fl < 1e-12f)
                return;
            f /= fl;
            Add(a, f, col);
            Add(b, f, col);
            Add(c, f, col);
        }

        private void Add(Vector3 p, Vector3 n, uint col)
        {
            _pos.Add(p.X);
            _pos.Add(p.Y);
            _pos.Add(p.Z);
            _nor.Add(n.X);
            _nor.Add(n.Y);
            _nor.Add(n.Z);
            _col.Add(col);
        }

        public DentMesh Finish() => new() { Pos = [.. _pos], Nor = [.. _nor], Col = [.. _col], Count = _col.Count };
    }

    /// <summary>A body's dented bands go (its mesh merged again: they are made again from it).</summary>
    private static void FreeDents(Renderer gfx, DesignSet set)
    {
        foreach (var (_, db) in set.Dented)
            if (db.Gpu is { } g)
                gfx.FreeDesign(g);
        set.Dented.Clear();
        set.DentStamp = int.MinValue;
    }
}
