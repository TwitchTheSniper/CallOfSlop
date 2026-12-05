using System.Numerics;

namespace CallOfSlop;

/// <summary>What a pit plan stakes out (docs/sandbox/TERRAIN-DIGGING.md "Pit plans"). Append only: the number is on the wire and in a save.</summary>
public enum PitShape : byte
{
    Pad, // a box: a level floor under a rectangle (a pad or a bench)
    Ramp, // a road: a floor sloping along its length between its two ends' heights
    Pit, // a stepped pit: benches of a set height and width down to a floor
    COUNT,
}

/// <summary>
/// One pit plan: a rectangle on the ground in its own frame (<see cref="Origin"/> a corner, <see cref="AxisX"/> along its
/// <see cref="Length"/>, <see cref="AxisZ"/> across its <see cref="Width"/>, both level at the origin) and the design surface the
/// ground is dug down to inside it (<see cref="Design"/>). Heights are a point's Y on flat ground and its distance from the centre on a
/// planetoid, as the shaping ops take them. Everything here is plain maths on the plan's numbers, the same on every peer.
/// </summary>
public struct PitPlan
{
    public ushort Id;
    public PitShape Shape;
    public bool Guard; // tools and rigs stop at its floor and walls (the survey's toggle)
    public Vector3 Origin, AxisX, AxisZ;
    public float Length, Width;
    public float Top; // the ground's height at the first stake: a pit's top, the reference of a pad's depth
    public float Floor; // a pad's and a pit's floor; a ramp's start (x = 0)
    public float FloorEnd; // a ramp's far end (x = Length)
    public float BenchHeight, BenchWidth; // a pit's benches

    // What the server last measured (sent to every peer, not saved): the ground over the design, at staking and now, and the ore in it.
    public float Total, Left, OreLeft;
    public byte OreMaterial;

    /// <summary>A height on this map: Y, or a planetoid's distance from its centre.</summary>
    public static float HeightOf(Vector3 p) => World.Map.Planetoid is { } pl ? Vector3.Distance(p, pl.Center) : p.Y;

    /// <summary>The point over or under <paramref name="p"/> at height <paramref name="h"/>.</summary>
    public static Vector3 AtHeight(Vector3 p, float h)
    {
        if (World.Map.Planetoid is not { } pl)
            return p with { Y = h };
        var d = p - pl.Center;
        return d.LengthSquared() > 1e-6f ? pl.Center + Vector3.Normalize(d) * h : p;
    }

    /// <summary>Up at a point: +Y, or away from a planetoid's centre.</summary>
    public static Vector3 UpAt(Vector3 p) => World.Map.Planetoid is { } pl && (p - pl.Center).LengthSquared() > 1e-6f ? Vector3.Normalize(p - pl.Center) : Vector3.UnitY;

    /// <summary>A point's place in the plan's frame (across the ground).</summary>
    public readonly void Local(Vector3 p, out float x, out float z)
    {
        var d = p - Origin;
        x = Vector3.Dot(d, AxisX);
        z = Vector3.Dot(d, AxisZ);
    }

    public readonly bool Inside(float x, float z) => x >= 0 && x <= Length && z >= 0 && z <= Width;

    /// <summary>Is the point over the plan's rectangle?</summary>
    public readonly bool Covers(Vector3 p)
    {
        Local(p, out var x, out var z);
        return Inside(x, z);
    }

    /// <summary>The middle of the rectangle at the plan's top.</summary>
    public readonly Vector3 Middle => Point(Length * 0.5f, Width * 0.5f, Top);

    /// <summary>Half the rectangle's diagonal: the reach of a quick "is it near" test from <see cref="Middle"/>.</summary>
    public readonly float Reach => 0.5f * MathF.Sqrt(Length * Length + Width * Width);

    /// <summary>The point at (<paramref name="x"/>, <paramref name="z"/>) in the plan's frame at height <paramref name="h"/>.</summary>
    public readonly Vector3 Point(float x, float z, float h) => AtHeight(Origin + AxisX * x + AxisZ * z, h);

    /// <summary>How many benches a pit steps down.</summary>
    public readonly int Levels => Shape == PitShape.Pit && BenchHeight > 0 ? Math.Max(1, (int)MathF.Ceiling((Top - Floor) / BenchHeight - 0.001f)) : 1;

    /// <summary>The lowest the design goes.</summary>
    public readonly float Deepest => Shape == PitShape.Ramp ? MathF.Min(Floor, FloorEnd) : Floor;

    /// <summary>The highest floor the design has (a ramp's higher end, a pit's first bench).</summary>
    public readonly float Highest => Shape switch
    {
        PitShape.Ramp => MathF.Max(Floor, FloorEnd),
        PitShape.Pit => MathF.Max(Floor, Top - BenchHeight),
        _ => Floor,
    };

    /// <summary>The design surface's height at (x, z) in the plan's frame (clamped into the rectangle).</summary>
    public readonly float Design(float x, float z)
    {
        x = Math.Clamp(x, 0, Length);
        z = Math.Clamp(z, 0, Width);
        switch (Shape)
        {
            case PitShape.Ramp:
                return Floor + (FloorEnd - Floor) * (Length > 0 ? x / Length : 0);
            case PitShape.Pit:
            {
                var d = MathF.Min(MathF.Min(x, Length - x), MathF.Min(z, Width - z)); // (how far in from the rim)
                var k = BenchWidth > 0 ? (int)(d / BenchWidth) : 0;
                return MathF.Max(Floor, Top - BenchHeight * (k + 1));
            }
            default:
                return Floor;
        }
    }

    /// <summary>A short name for lists and the HUD: "Pit 3", "Pad 1", "Ramp 2".</summary>
    public readonly string Name => $"{ShapeName(Shape)} {Id}";

    public static string ShapeName(PitShape s) => s switch { PitShape.Ramp => "Ramp", PitShape.Pit => "Pit", _ => "Pad" };

    /// <summary>What it is, sized: "stepped pit 40 x 30 m, 12 m deep, 2 m benches".</summary>
    public readonly string Describe() => Shape switch
    {
        PitShape.Ramp => $"ramp {Length:0} x {Width:0} m, {Floor - FloorEnd:+0.0;-0.0;0} m down",
        PitShape.Pit => $"stepped pit {Length:0} x {Width:0} m, {Top - Floor:0.0} m deep, {Levels} benches of {BenchHeight:0.#} x {BenchWidth:0.#} m",
        _ => $"pad {Length:0} x {Width:0} m, {Top - Floor:0.0} m down",
    };

    /// <summary>"40% dug, 2,300 m3 left, 1,200 iron ore left" (the server's last measure; nothing yet: "measuring").</summary>
    public readonly string Progress()
    {
        if (Total <= 0 && Left <= 0)
            return "measuring";
        var done = Total > 0 ? Math.Clamp(1 - Left / Total, 0, 1) : 1;
        var ore = OreMaterial != 0 && OreLeft >= 1 ? $", {OreLeft:N0} {RecyclingTable.Current.NameOf(OreMaterial)} left" : "";
        return Left < 0.5f ? "dug to plan" : $"{done * 100:0}% dug, {Left:N0} m3 left{ore}";
    }
}

/// <summary>
/// The world's pit plans (docs/sandbox/TERRAIN-DIGGING.md "Pit plans"): staked with the ground drill's Survey mode, held by the server, sent
/// to every peer (Msg.PitPlans) and saved with the world (the PITS section). Inside a guarded plan the ground drill's dig, scoops, cutter
/// chains and bucket wheels stop at its design surface and walls (<see cref="KeepBall"/>, <see cref="KeepBench"/>); the hand bench cuts it a
/// strip at a time (<see cref="BenchStrip"/>). Nothing here allocates.
/// </summary>
public sealed class PitPlanSet
{
    /// <summary>The most plans a world holds (one byte of count on the wire).</summary>
    public const int Max = 32;

    /// <summary>A plan's longest side and deepest cut (metres).</summary>
    public const float MaxSide = 64f, MaxDepth = 32f, MinSide = 1f;

    /// <summary>How far over a plan's top its measure reaches for ground (a hill over a pad).</summary>
    public const float MeasureAbove = 8f;

    /// <summary>The most boxes a plan's measure is cut into.</summary>
    public const int MaxBoxes = 256;

    /// <summary>A scoop's smallest ball near a plan's wall (metres): closer, it stops.</summary>
    public const float MinBall = 0.25f;

    public readonly PitPlan[] Plans = new PitPlan[Max];
    public int Count;

    /// <summary>Bumped on any change of a plan's shape, guard or the list; the server sends the list when it moves.</summary>
    public int Version;

    /// <summary>The next plan's number (server).</summary>
    public ushort NextId = 1;

    public void Clear()
    {
        Count = 0;
        NextId = 1;
        Version++;
    }

    public int IndexOf(ushort id)
    {
        for (var k = 0; k < Count; k++)
            if (Plans[k].Id == id)
                return k;
        return -1;
    }

    /// <summary>The plan over a point (the last staked wins where they overlap), or -1.</summary>
    public int At(Vector3 p)
    {
        for (var k = Count - 1; k >= 0; k--)
            if (Plans[k].Covers(p))
                return k;
        return -1;
    }

    /// <summary>The plan over a point or within <paramref name="margin"/> of its rectangle (a rig on the rim working in), or -1.</summary>
    public int Near(Vector3 p, float margin)
    {
        for (var k = Count - 1; k >= 0; k--)
        {
            ref readonly var q = ref Plans[k];
            q.Local(p, out var x, out var z);
            if (x >= -margin && x <= q.Length + margin && z >= -margin && z <= q.Width + margin && MathF.Abs(PitPlan.HeightOf(p) - q.Top) < PitPlanSet.MaxDepth + margin)
                return k;
        }
        return -1;
    }

    /// <summary>Server: a new plan, numbered. False when the list is full.</summary>
    public bool Add(ref PitPlan plan)
    {
        if (Count >= Max)
            return false;
        plan.Id = NextId++;
        if (NextId == 0)
            NextId = 1;
        Plans[Count++] = plan;
        Version++;
        return true;
    }

    public bool Remove(ushort id)
    {
        var i = IndexOf(id);
        if (i < 0)
            return false;
        Array.Copy(Plans, i + 1, Plans, i, Count - i - 1);
        Count--;
        Version++;
        return true;
    }

    // ---- Staking

    /// <summary>
    /// A plan from the survey's stakes (both peers: the client's ghost and the server's act): <paramref name="a"/> and <paramref name="b"/>
    /// an edge (a ramp's ends), <paramref name="c"/> which side of it and how wide (a pad's and a pit's; a ramp takes <paramref name="rampWidth"/>).
    /// A pad's and a pit's floor is <paramref name="depth"/> under the ground at <paramref name="a"/>; a ramp runs from the ground at
    /// <paramref name="a"/> to <paramref name="depth"/> under the ground at <paramref name="b"/>. Null when it can be, else why not.
    /// </summary>
    public static string? Make(PitShape shape, Vector3 a, Vector3 b, Vector3 c, float depth, float benchHeight, float benchWidth, float rampWidth, out PitPlan plan)
    {
        plan = default;
        if (shape >= PitShape.COUNT || !float.IsFinite(a.X + a.Y + a.Z + b.X + b.Y + b.Z + c.X + c.Y + c.Z + depth + benchHeight + benchWidth + rampWidth))
            return "that plan can't be";
        var up = PitPlan.UpAt(a);
        var x = b - a;
        x -= up * Vector3.Dot(x, up);
        var length = x.Length();
        if (length < MinSide)
            return "too short: stake the far end at least a metre away";
        if (length > MaxSide)
            return $"too long: a plan is at most {MaxSide:0} m a side";
        x /= length;
        var z = Vector3.Normalize(Vector3.Cross(up, x));
        if (!(depth >= 0) || depth > MaxDepth)
            return $"a plan goes at most {MaxDepth:0} m down";
        var ha = PitPlan.HeightOf(a);
        plan = new PitPlan { Shape = shape, Guard = true, AxisX = x, Length = length, Top = ha };
        if (shape == PitShape.Ramp)
        {
            var w = Math.Clamp(rampWidth, MinSide, GroundShape.BenchMaxRadius * 2);
            plan.Width = w;
            plan.AxisZ = z;
            plan.Origin = a - z * (w * 0.5f);
            plan.Floor = ha;
            plan.FloorEnd = PitPlan.HeightOf(b) - depth;
            plan.Top = MathF.Max(plan.Floor, plan.FloorEnd);
            return null;
        }
        var across = Vector3.Dot(c - a, z);
        if (MathF.Abs(across) < MinSide)
            return "too narrow: stake its width at least a metre from the first edge";
        if (MathF.Abs(across) > MaxSide)
            return $"too wide: a plan is at most {MaxSide:0} m a side";
        plan.AxisZ = across < 0 ? -z : z;
        plan.Width = MathF.Abs(across);
        plan.Origin = a;
        if (depth < TerrainEdits.MinSpan)
            return "set a depth (the depth keys)";
        plan.Floor = ha - depth;
        if (shape == PitShape.Pit)
        {
            plan.BenchHeight = Math.Clamp(benchHeight, 0.5f, 16f);
            plan.BenchWidth = Math.Clamp(benchWidth, 0.5f, 16f);
            var levels = plan.Levels;
            var floorW = MathF.Min(plan.Length, plan.Width) - 2 * plan.BenchWidth * (levels - 1);
            if (floorW < MinSide)
                return $"too small for {levels} benches of {plan.BenchWidth:0.#} m: make it wider, shallower or the benches taller";
        }
        return null;
    }

    // ---- The stop: ops inside a guarded plan kept above its design and inside its walls

    /// <summary>
    /// A round op (a scoop, a flat bite) whose middle is over a guarded plan is kept off its walls (its radius no more than the distance to
    /// the nearest one) and over its design surface (its ball raised until its bottom is no lower than the design anywhere under it). False
    /// when nothing of it may be cut (it would be too small by a wall). Ops outside every plan are left as they are.
    /// </summary>
    public bool KeepBall(ref DigOp op)
    {
        if (Count == 0 || op.Kind is not (DigKind.Scoop or DigKind.Crater))
            return true;
        for (var k = 0; k < Count; k++)
        {
            ref readonly var p = ref Plans[k];
            if (!p.Guard || Vector3.DistanceSquared(op.At, p.Middle) > Sq(p.Reach + op.Radius + 64f))
                continue;
            p.Local(op.At, out var x, out var z);
            if (!p.Inside(x, z))
                continue;
            var r = MathF.Min(op.Radius, MathF.Min(MathF.Min(x, p.Length - x), MathF.Min(z, p.Width - z)));
            if (r < MinBall)
                return false;
            var most = p.Design(x, z);
            for (var i = 0; i < 8; i++)
            {
                var (s, c) = MathF.SinCos(i * (MathF.Tau / 8));
                most = MathF.Max(most, MathF.Max(p.Design(x + c * r, z + s * r), p.Design(x + c * r * 0.5f, z + s * r * 0.5f)));
            }
            var h = PitPlan.HeightOf(op.At);
            var at = h - r < most ? PitPlan.AtHeight(op.At, most + r) : op.At;
            op = op with { At = at, Radius = r };
            op = op.Quantised;
        }
        return true;
    }

    /// <summary>
    /// Is a round cut (a wheel's slice: its line <see cref="DigOp.At"/> to <see cref="DigOp.To"/> and its radius) within reach of a guarded
    /// plan? A rig there cuts its bench box, which <see cref="KeepBench"/> keeps to the plan; the disc can reach past the box.
    /// </summary>
    public bool Guarded(in DigOp op)
    {
        if (Count == 0)
            return false;
        var mid = (op.At + op.To) * 0.5f;
        var reach = Vector3.Distance(op.At, op.To) * 0.5f + op.Radius;
        for (var k = 0; k < Count; k++)
            if (Plans[k].Guard && Vector3.DistanceSquared(mid, Plans[k].Middle) <= Sq(Plans[k].Reach + reach + 1f))
                return true;
        return false;
    }

    /// <summary>
    /// A bench cut (a cutter chain's, a bucket wheel's) whose middle is over a guarded plan: its run cut back to the plan's rectangle, its
    /// half-width narrowed so its corners stay inside, and its floor raised to the highest design under it. False when nothing of it is left.
    /// </summary>
    public bool KeepBench(ref DigOp op)
    {
        if (Count == 0 || op.Kind != DigKind.BenchCut)
            return true;
        for (var k = 0; k < Count; k++)
        {
            ref readonly var p = ref Plans[k];
            var mid = (op.At + op.To) * 0.5f;
            if (!p.Guard || Vector3.DistanceSquared(mid, p.Middle) > Sq(p.Reach + GroundShape.BenchMaxLength + 32f))
                continue;
            p.Local(mid, out var mx, out var mz);
            if (!p.Inside(mx, mz))
                continue;
            p.Local(op.At, out var ax, out var az);
            p.Local(op.To, out var bx, out var bz);
            var floor = PitPlan.HeightOf(op.At);
            var top = PitPlan.HeightOf(op.To);
            var half = op.Radius;
            // The run's direction and side in the plan's frame.
            var dx = bx - ax;
            var dz = bz - az;
            var len = MathF.Sqrt(dx * dx + dz * dz);
            var (ux, uz) = len > 1e-4f ? (dx / len, dz / len) : (1f, 0f);
            var (sx, sz) = (-uz, ux);
            // Narrow and shorten until its corners (its square ends reach half past each end) are inside.
            for (var tries = 0; tries < 8; tries++)
            {
                var worst = 0f;
                for (var e = 0; e < 4; e++)
                {
                    var (ex, ez) = (e & 1) == 0 ? (ax - ux * half, az - uz * half) : (bx + ux * half, bz + uz * half);
                    var side = (e & 2) == 0 ? half : -half;
                    worst = MathF.Max(worst, Outside(p, ex + sx * side, ez + sz * side));
                }
                if (worst <= 0.001f)
                    break;
                // Bring the ends in first (they are what reaches out along a wall's line), then narrow.
                var inA = Outside(p, ax - ux * half, az - uz * half);
                var inB = Outside(p, bx + ux * half, bz + uz * half);
                if ((inA > 0 || inB > 0) && len > 0.05f)
                {
                    var cutA = MathF.Min(inA, len * 0.5f);
                    var cutB = MathF.Min(inB, len * 0.5f);
                    (ax, az) = (ax + ux * cutA, az + uz * cutA);
                    (bx, bz) = (bx - ux * cutB, bz - uz * cutB);
                    len = MathF.Max(0, len - cutA - cutB);
                    continue;
                }
                half = MathF.Max(0, half - worst - 0.01f);
                if (half < MinBall)
                    return false;
            }
            if (half < MinBall)
                return false;
            // The highest design under it: its corners, its middle line and its sides, a metre apart.
            var most = float.MinValue;
            var steps = Math.Max(1, (int)MathF.Ceiling((len + 2 * half) / 1f));
            for (var i = 0; i <= steps; i++)
            {
                var t = -half + (len + 2 * half) * i / steps;
                var (lx, lz) = (ax + ux * t, az + uz * t);
                for (var s = -1; s <= 1; s++)
                    most = MathF.Max(most, p.Design(lx + sx * half * s, lz + sz * half * s));
            }
            floor = MathF.Max(floor, most);
            if (top - floor < TerrainEdits.MinSpan)
                return false;
            op = op with { At = p.Point(ax, az, floor), To = p.Point(bx, bz, top), Radius = half };
            op = op.Quantised;
        }
        return true;
    }

    /// <summary>How far a point lies outside the plan's rectangle (0: inside).</summary>
    private static float Outside(in PitPlan p, float x, float z) =>
        MathF.Max(MathF.Max(-x, x - p.Length), MathF.Max(MathF.Max(-z, z - p.Width), 0));

    private static float Sq(float v) => v * v;

    // ---- The hand bench: a strip across the plan

    /// <summary>
    /// The hand bench's cut at <paramref name="at"/> in plan <paramref name="p"/>: a strip <paramref name="strip"/> wide along the plan, across it
    /// as far as the design stays at the aimed spot's level (a pit's bench, a pad's floor; at most a bench cut's run), at most
    /// <paramref name="layer"/> under the aimed ground and never under the design. Null when it can, else why not.
    /// </summary>
    public static string? BenchStrip(in PitPlan p, Vector3 at, float strip, float layer, out DigOp op)
    {
        op = default;
        p.Local(at, out var x, out var z);
        if (!p.Inside(x, z))
            return "aim inside a pit plan";
        var half = MathF.Min(strip * 0.5f, p.Length * 0.5f);
        x = Math.Clamp(x, half, p.Length - half);
        var level = Band(p, x, z, half);
        float za = z, zb = z;
        const float Step = 0.25f;
        while (za - Step >= 0 && MathF.Abs(Band(p, x, za - Step, half) - level) < 0.01f && zb - (za - Step) <= GroundShape.BenchMaxLength)
            za -= Step;
        while (zb + Step <= p.Width && MathF.Abs(Band(p, x, zb + Step, half) - level) < 0.01f && (zb + Step) - za <= GroundShape.BenchMaxLength)
            zb += Step;
        za = MathF.Max(0, za);
        zb = MathF.Min(p.Width, zb);
        // Its run's ends: half in from the strip's ends (a bench cut's square ends reach half past them).
        float ea, eb;
        if (zb - za <= 2 * half)
            ea = eb = (za + zb) * 0.5f;
        else
            (ea, eb) = (za + half, zb - half);
        var h = PitPlan.HeightOf(at);
        if (h - level < TerrainEdits.MinSpan + 0.05f)
            return "this strip is down to the plan's floor";
        var floor = MathF.Max(level, h - layer);
        var top = MathF.Min(floor + GroundShape.BenchMaxHeight, h + 3f); // (the ground a little over the aimed spot too: a strip on a slope)
        op = new DigOp(DigKind.BenchCut, p.Point(x, ea, floor), MathF.Max(half, MinBall), To: p.Point(x, eb, top)).Quantised;
        return null;
    }

    /// <summary>The highest design over a strip's width at (x, z).</summary>
    private static float Band(in PitPlan p, float x, float z, float half) =>
        MathF.Max(p.Design(x, z), MathF.Max(p.Design(x - half, z), p.Design(x + half, z)));

    // ---- The measure: the plan cut into bench-cut boxes over its design

    /// <summary>
    /// The plan as bench-cut boxes over its design (none overlapping), into <paramref name="into"/>: what its measure sums (dirt, stone and
    /// ore over the design, up to <see cref="MeasureAbove"/> over its top). Returns the count (at most the span's length).
    /// </summary>
    public static int Boxes(in PitPlan p, Span<DigOp> into)
    {
        var n = 0;
        switch (p.Shape)
        {
            case PitShape.Ramp:
            {
                var strips = Math.Max(1, (int)MathF.Ceiling(p.Length));
                var step = p.Length / strips;
                var above = MathF.Max(p.Floor, p.FloorEnd) + MeasureAbove;
                for (var i = 0; i < strips; i++)
                {
                    var lo = MathF.Max(p.Design(i * step, 0), p.Design((i + 1) * step, 0));
                    Tile(p, i * step, (i + 1) * step, 0, p.Width, lo, above, into, ref n);
                }
                break;
            }
            case PitShape.Pit:
            {
                var levels = p.Levels;
                for (var k = 0; k < levels; k++)
                {
                    var inset = k * p.BenchWidth;
                    if (2 * inset >= p.Length || 2 * inset >= p.Width)
                        break;
                    var lo = MathF.Max(p.Floor, p.Top - p.BenchHeight * (k + 1));
                    var hi = k == 0 ? p.Top + MeasureAbove : p.Top - p.BenchHeight * k;
                    Tile(p, inset, p.Length - inset, inset, p.Width - inset, lo, hi, into, ref n);
                }
                break;
            }
            default:
                Tile(p, 0, p.Length, 0, p.Width, p.Floor, p.Top + MeasureAbove, into, ref n);
                break;
        }
        return n;
    }

    /// <summary>A rectangle of the plan's frame from <paramref name="lo"/> to <paramref name="hi"/>, as boxes within a bench cut's limits.</summary>
    private static void Tile(in PitPlan p, float x0, float x1, float z0, float z1, float lo, float hi, Span<DigOp> into, ref int n)
    {
        if (hi - lo < TerrainEdits.MinSpan || x1 - x0 < 0.1f || z1 - z0 < 0.1f)
            return;
        // Run along the longer side; strips across the shorter one no wider than a bench cut's; pieces along no longer than its run.
        var alongX = x1 - x0 >= z1 - z0;
        var (r0, r1, s0, s1) = alongX ? (x0, x1, z0, z1) : (z0, z1, x0, x1);
        var strips = Math.Max(1, (int)MathF.Ceiling((s1 - s0) / (2 * GroundShape.BenchMaxRadius)));
        var pieces = Math.Max(1, (int)MathF.Ceiling((r1 - r0) / GroundShape.BenchMaxLength));
        var layers = Math.Max(1, (int)MathF.Ceiling((hi - lo) / GroundShape.BenchMaxHeight));
        var sw = (s1 - s0) / strips;
        var rl = (r1 - r0) / pieces;
        var lh = (hi - lo) / layers;
        var half = sw * 0.5f;
        for (var s = 0; s < strips; s++)
            for (var q = 0; q < pieces; q++)
                for (var l = 0; l < layers; l++)
                {
                    if (n >= into.Length)
                        return;
                    var mid = s0 + sw * (s + 0.5f);
                    var (ra, rb) = rl <= 2 * half ? (r0 + rl * (q + 0.5f), r0 + rl * (q + 0.5f)) : (r0 + rl * q + half, r0 + rl * (q + 1) - half);
                    var (ax, az, bx, bz) = alongX ? (ra, mid, rb, mid) : (mid, ra, mid, rb);
                    into[n++] = new DigOp(DigKind.BenchCut, p.Point(ax, az, lo + lh * l), half, To: p.Point(bx, bz, lo + lh * (l + 1)));
                }
    }

    // ---- Wire and save

    /// <summary>A plan on the wire (Msg.PitPlans): its shape and the server's measure.</summary>
    public static void Write(PacketWriter w, in PitPlan p)
    {
        w.U16(p.Id).U8((byte)p.Shape).U8((byte)(p.Guard ? 1 : 0)).Vec(p.Origin).Vec(p.AxisX).Vec(p.AxisZ);
        w.F32(p.Length).F32(p.Width).F32(p.Top).F32(p.Floor).F32(p.FloorEnd).F32(p.BenchHeight).F32(p.BenchWidth);
        w.F32(p.Total).F32(p.Left).F32(p.OreLeft).U8(p.OreMaterial);
    }

    public const int WireBytes = 2 + 1 + 1 + 36 + 28 + 12 + 1;

    public static bool Read(ref PacketReader r, out PitPlan p)
    {
        p = default;
        if (!r.Has(WireBytes))
            return false;
        p.Id = r.U16();
        p.Shape = (PitShape)r.U8();
        p.Guard = (r.U8() & 1) != 0;
        (p.Origin, p.AxisX, p.AxisZ) = (r.Vec(), r.Vec(), r.Vec());
        (p.Length, p.Width, p.Top, p.Floor, p.FloorEnd, p.BenchHeight, p.BenchWidth) = (r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32());
        (p.Total, p.Left, p.OreLeft, p.OreMaterial) = (r.F32(), r.F32(), r.F32(), r.U8());
        return Valid(ref p);
    }

    /// <summary>A plan in a world save (its shape; the measure is made again).</summary>
    public static void Save(SaveWriter w, in PitPlan p)
    {
        w.U16(p.Id).U8((byte)p.Shape).U8((byte)(p.Guard ? 1 : 0)).Vec(p.Origin).Vec(p.AxisX).Vec(p.AxisZ);
        w.F32(p.Length).F32(p.Width).F32(p.Top).F32(p.Floor).F32(p.FloorEnd).F32(p.BenchHeight).F32(p.BenchWidth);
    }

    public static bool Load(SaveReader r, out PitPlan p)
    {
        p = default;
        p.Id = r.U16();
        p.Shape = (PitShape)r.U8();
        p.Guard = (r.U8() & 1) != 0;
        (p.Origin, p.AxisX, p.AxisZ) = (r.At(), r.Vec(), r.Vec()); // (the origin is a world point: moved with the save's shift)
        (p.Length, p.Width, p.Top, p.Floor, p.FloorEnd, p.BenchHeight, p.BenchWidth) = (r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32(), r.F32());
        return Valid(ref p);
    }

    /// <summary>Is a plan read in one this build makes (finite, sized within the limits, unit axes)?</summary>
    private static bool Valid(ref PitPlan p)
    {
        if (p.Shape >= PitShape.COUNT || !float.IsFinite(p.Origin.X + p.Origin.Y + p.Origin.Z + p.Length + p.Width + p.Top + p.Floor + p.FloorEnd + p.BenchHeight + p.BenchWidth)
            || !(p.Length >= MinSide - 0.01f && p.Length <= MaxSide + 0.01f) || !(p.Width >= MinSide - 0.01f && p.Width <= MaxSide + 0.01f)
            || p.AxisX.LengthSquared() < 0.5f || p.AxisZ.LengthSquared() < 0.5f || !float.IsFinite(p.Total + p.Left + p.OreLeft))
            return false;
        p.AxisX = Vector3.Normalize(p.AxisX);
        p.AxisZ = Vector3.Normalize(p.AxisZ);
        if (p.Shape == PitShape.Pit && (p.BenchHeight < 0.5f || p.BenchWidth < 0.5f))
            return false;
        return true;
    }
}

public sealed partial class ConstructWorld
{
    /// <summary>The world's pit plans (PitPlans.cs): cleared with the world, read by the rigs' stop and the Planner Console.</summary>
    public readonly PitPlanSet PitPlans = new();
}
