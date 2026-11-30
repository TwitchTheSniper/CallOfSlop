using System.Numerics;

namespace CallOfSlop;

/// <summary>One lifting surface of a construct, cached with its parts (segment frame: a wing on a joint flies by its real pose).</summary>
public struct CSurface
{
    public ushort Part;
    public byte Seg;
    public bool Control; // it has a logic input and a hinge in the part
    public Vector3 At, N, F; // where it acts, its lift side, its leading edge
    public float Area, Cl0, Slope, Stall, Cd0, Induced;
    public float Deflect; // radians now, leading edge up is plus (it rides the pose to clients)
    public float Sent; // what the pose last carried
    public bool Scanned; // a stabilizer commands it (ConstructEffectors.cs); a wire by hand leaves it to the wire
    public float Command; // what it tells it, -1..1
}

public sealed partial class Construct
{
    public const int MaxSurfaces = 512;
    public CSurface[] Surfaces = [];
    public int SurfaceCount;
    public float SurfaceArea; // m2 in all
    public float SurfaceScale = 1; // the kinder scale past a size (Air.json)
    public float SurfaceSpan; // m: how wide its surfaces reach (the ground's cushion goes with it)
    public float FarArea, FarCl0, FarSlope, FarStall, FarCd0, FarInduced; // the summed path: the surfaces that lift, as one
    public Vector3 FarN = Vector3.UnitY, FarF = -Vector3.UnitZ;
    public float BodyDragArea; // Cd A of the rest of it, m2
    /// <summary>
    /// A ship design's drag by its shape (<see cref="ConstructAero.ShapeDrag"/>): Cd A (m2) of the body moving towards each of its six
    /// sides, body frame (+X, -X, +Y, -Y, +Z, -Z). Null: not a design (its drag goes by its mass, <see cref="BodyDragArea"/>).
    /// </summary>
    public float[]? DragFaces;
    public bool ShapeFlying; // a design going fast enough through air that its shape's drag, not the arcade speed limit, holds it back (ConstructAero.ShapeStep)
    public ushort[] Controls = []; // the control surfaces, indices into Surfaces (their angles ride the pose)
    public int ControlCount;
    public int PoseAirAt; // the pose's turn through the rotors and control surfaces
    public float GroundHeight = 1e6f; // m under its centre of mass (the 4 Hz step's ray)
    public float AeroLift; // N this tick the surfaces carry up
    public float AeroDrag; // N this tick, the whole craft
    public bool AeroFlying; // the air, not the arcade damping, slows it this tick
}

/// <summary>
/// Wings (docs/sandbox/CONSTRUCTS.md, "Wings"): every lifting surface in one place. Near a player each surface works out its
/// own angle of attack from its own velocity through the air, lift and drag by that angle with a stall past it, and pushes at
/// its own centre, so a badly balanced plane really tumbles. Further off (<see cref="Construct.LiftNear"/>) the surfaces that
/// lift work as one through the centre of mass, and a sleeping craft costs nothing. Everything here is read from
/// <see cref="SurfaceDef"/>, so a new surface is data, and from <see cref="ConstructAir"/>. A surface's frame is its segment's,
/// so a wing on an ordinary hinge changes its lift by its real pose. Nothing allocates.
/// </summary>
public static class ConstructAero
{
    private const float SeaAir = 1.225f; // kg/m3
    private const float StallWidth = 10 * MathF.PI / 180f; // radians over which a stall goes from lift to a flat plate

    /// <summary>Rebuilt with the caches, after the mass.</summary>
    public static void Build(Construct c)
    {
        var n = 0;
        foreach (var i in c.Specials) // (surfaces are special parts)
            if (c.Parts[i].D.Surface != null && !c.Parts[i].Broken)
                n++;
        n = Math.Min(n, Construct.MaxSurfaces);
        Span<float> keep = stackalloc float[Math.Min(c.SurfaceCount, 64)];
        Span<ushort> keepPart = stackalloc ushort[keep.Length];
        for (var k = 0; k < keep.Length; k++)
        {
            keep[k] = c.Surfaces[k].Deflect;
            keepPart[k] = c.Surfaces[k].Part;
        }
        if (n > c.Surfaces.Length)
            c.Surfaces = new CSurface[Math.Min(Construct.MaxSurfaces, Math.Max(n, 8))];
        if (n > c.Controls.Length)
            c.Controls = new ushort[c.Surfaces.Length];
        c.SurfaceCount = c.ControlCount = 0;
        c.SurfaceArea = 0;
        c.AeroDrag = 0; // (a craft that lost its last surface steps no Step to clear it: a stale drag would bias ConstructRide.AirBraking)
        c.FarArea = c.FarCl0 = c.FarSlope = c.FarStall = c.FarCd0 = c.FarInduced = 0;
        var far = Vector3.Zero;
        var farF = Vector3.Zero;
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        foreach (var i in c.Specials)
        {
            if (c.SurfaceCount >= n)
                break;
            ref var p = ref c.Parts[i];
            if (p.D.Surface is not { } d || p.Broken)
                continue;
            var at = p.Pos + Rot24.Apply(p.Rot, d.At);
            var normal = Rot24.Apply(p.Rot, d.Normal);
            var forward = Rot24.Apply(p.Rot, d.Forward);
            ref var s = ref c.Surfaces[c.SurfaceCount++];
            s = new CSurface { Part = (ushort)i, Seg = p.Seg, Control = d.Control > 0, At = at, N = normal, F = forward, Area = d.Area, Cl0 = d.Cl0, Slope = d.Slope, Stall = d.Stall, Cd0 = d.Cd0, Induced = d.Induced };
            for (var k = 0; k < keep.Length; k++)
                if (keepPart[k] == i)
                    s.Deflect = keep[k];
            if (s.Control)
                c.Controls[c.ControlCount++] = (ushort)(c.SurfaceCount - 1);
            c.SurfaceArea += d.Area;
            if (normal.Y > 0.7f && p.Seg == 0 && !s.Control)
            {
                c.FarArea += d.Area;
                c.FarCl0 += d.Cl0 * d.Area;
                c.FarSlope += d.Slope * d.Area;
                c.FarStall += d.Stall * d.Area;
                c.FarCd0 += d.Cd0 * d.Area;
                c.FarInduced += d.Induced * d.Area;
                far += normal * d.Area;
                farF += forward * d.Area;
            }
            lo = Vector3.Min(lo, at);
            hi = Vector3.Max(hi, at);
        }
        if (c.FarArea > 0)
        {
            c.FarCl0 /= c.FarArea;
            c.FarSlope /= c.FarArea;
            c.FarStall /= c.FarArea;
            c.FarCd0 /= c.FarArea;
            c.FarInduced /= c.FarArea;
            c.FarN = Vector3.Normalize(far);
            c.FarF = farF.LengthSquared() > 1e-6f ? Vector3.Normalize(farF) : -Vector3.UnitZ;
        }
        var t = AirTable.Current;
        c.SurfaceScale = c.SurfaceArea <= t.SoftWingM2 ? 1f : MathF.Min(t.SoftMost, MathF.Pow(c.SurfaceArea / t.SoftWingM2, t.SoftPower));
        c.SurfaceSpan = c.SurfaceCount > 0 ? MathF.Max(1, MathF.Max(hi.X - lo.X, hi.Z - lo.Z)) : 0;
        c.BodyDragArea = t.BodyDrag * MathF.Pow(MathF.Max(1, c.Mass), 2f / 3f);
        if (c.HasDesign)
            ShapeDrag(c);
        else
            (c.DragFaces, c.ShapeFlying) = (null, false);
    }

    /// <summary>Cells a side of the shape raster (<see cref="ShapeDrag"/>).</summary>
    private const int DragCells = 48;

    /// <summary>The least and most drag coefficient a side takes: a side that runs back to a point, and a flat wall.</summary>
    public const float CdPointed = 0.2f, CdFlat = 1.05f;

    /// <summary>A part box stands in for the shape it bounds (a hull band's box round its ring): its share of a cell's area.</summary>
    private const float BoxFill = 0.85f;

    /// <summary>
    /// A design's drag by its shape (landing and orbit step 3, Karl 2026-11-29: "aerodynamic drag that's efficient"), made with the caches:
    /// its parts' boxes (rest frame) rastered onto a grid across each axis, keeping each cell's nearest box face from either end. Each of
    /// the six sides gets the area it shows the air and a drag coefficient by how blunt it is: how near the end its cells are first met
    /// (all at once: a flat wall, <see cref="CdFlat"/>; further back the further from the middle: a nose, down to <see cref="CdPointed"/>).
    /// So a long ship slips through the air nose first and is braked hard belly first, as a capsule is. Nothing allocates after its first.
    /// </summary>
    public static void ShapeDrag(Construct c)
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        var boxes = System.Buffers.ArrayPool<Vector3>.Shared.Rent(Math.Max(2, c.PartCount * 2)); // (each part's rest bounds, read once)
        var nb = 0;
        for (var i = 0; i < c.PartCount; i++)
        {
            if (c.Parts[i].Broken)
                continue;
            c.RestBounds(i, out var mn, out var mx);
            (boxes[nb * 2], boxes[nb * 2 + 1]) = (mn, mx);
            nb++;
            (lo, hi) = (Vector3.Min(lo, mn), Vector3.Max(hi, mx));
        }
        if (nb == 0)
        {
            System.Buffers.ArrayPool<Vector3>.Shared.Return(boxes);
            (c.DragFaces, c.ShapeFlying) = (null, false);
            return;
        }
        var faces = c.DragFaces ??= new float[6];
        Span<float> front = stackalloc float[DragCells * DragCells], back = stackalloc float[DragCells * DragCells];
        for (var a = 0; a < 3; a++)
        {
            int u = a == 0 ? 1 : 0, v = a == 2 ? 1 : 2;
            float u0 = lo[u], v0 = lo[v], cell = MathF.Max(MathF.Max(hi[u] - lo[u], hi[v] - lo[v]) / DragCells, 0.05f);
            front.Fill(float.MaxValue);
            back.Fill(float.MinValue);
            for (var bi = 0; bi < nb; bi++)
            {
                var (mn, mx) = (boxes[bi * 2], boxes[bi * 2 + 1]);
                int i0 = Math.Clamp((int)((mn[u] - u0) / cell), 0, DragCells - 1), i1 = Math.Clamp((int)MathF.Ceiling((mx[u] - u0) / cell) - 1, i0, DragCells - 1);
                int j0 = Math.Clamp((int)((mn[v] - v0) / cell), 0, DragCells - 1), j1 = Math.Clamp((int)MathF.Ceiling((mx[v] - v0) / cell) - 1, j0, DragCells - 1);
                for (var j = j0; j <= j1; j++)
                    for (var k = i0; k <= i1; k++)
                    {
                        ref var f = ref front[j * DragCells + k];
                        ref var b = ref back[j * DragCells + k];
                        f = MathF.Min(f, mn[a]);
                        b = MathF.Max(b, mx[a]);
                    }
            }
            var n = 0f;
            for (var q = 0; q < front.Length; q++)
                if (front[q] != float.MaxValue)
                    n++;
            // How far back a side's cells may be met and it still counts as blunt: a quarter of its width (its cross-section's root), so
            // a cylinder side on is blunt (Cd about 0.7), a nose tapering over two widths is pointed, whatever the ship's length.
            var fall = 0.25f * MathF.Sqrt(n) * cell + 0.3f;
            float bluntP = 0, bluntN = 0;
            for (var q = 0; q < front.Length; q++)
            {
                if (front[q] == float.MaxValue)
                    continue;
                bluntP += MathF.Exp(-(hi[a] - back[q]) / fall); // (moving towards +a: met first at its +a end)
                bluntN += MathF.Exp(-(front[q] - lo[a]) / fall);
            }
            var area = n * cell * cell * BoxFill;
            faces[a * 2] = area * (n > 0 ? CdPointed + (CdFlat - CdPointed) * bluntP / n : 0f);
            faces[a * 2 + 1] = area * (n > 0 ? CdPointed + (CdFlat - CdPointed) * bluntN / n : 0f);
        }
        System.Buffers.ArrayPool<Vector3>.Shared.Return(boxes);
    }

    /// <summary>Over this speed through the air (m/s) a design is <see cref="Construct.ShapeFlying"/>: its shape's drag holds it, not the arcade limit (60 m/s at the ground).</summary>
    public const float ShapeFlyFrom = 40f;

    /// <summary>
    /// One tick of a free, awake design's drag by its shape (<see cref="ShapeDrag"/>), wings or none: in the world's real air (none on an
    /// airless world), by the way it meets the air. Every tick it moves, not only while its drives burn.
    /// </summary>
    public static void ShapeStep(Construct c, float dt)
    {
        if (c.DragFaces == null || c.Mass <= 0)
        {
            c.ShapeFlying = false;
            return;
        }
        if (c.SurfaceCount == 0 && c.RotorCount == 0)
            c.AeroDrag = 0; // (Step, which clears it, didn't run)
        var com = c.WorldCom;
        var rel = c.Vel - ConstructAir.Wind(com);
        var speed2 = rel.LengthSquared();
        var thick = 0.5f * SeaAir * ConstructAir.AirShare(com);
        c.ShapeFlying = thick > 0 && speed2 > ShapeFlyFrom * ShapeFlyFrom;
        if (speed2 <= 1 || thick <= 0)
            return;
        var v = MathF.Sqrt(speed2);
        var dv = MathF.Min(v * 0.5f, thick * DragArea(c, rel / v) * speed2 * c.InvMass * dt);
        c.Vel -= rel / v * dv;
        c.AeroDrag += dv * c.Mass / dt;
    }

    /// <summary>Cd A (m2) of <paramref name="c"/> moving through the air along <paramref name="way"/> (unit, world): by its shape's sides (<see cref="ShapeDrag"/>), or its mass's.</summary>
    public static float DragArea(Construct c, Vector3 way)
    {
        if (c.DragFaces is not { } f)
            return c.BodyDragArea;
        var b = Vector3.Transform(way, Quaternion.Conjugate(c.Rot)); // (the body's frame)
        return b.X * b.X * (b.X > 0 ? f[0] : f[1]) + b.Y * b.Y * (b.Y > 0 ? f[2] : f[3]) + b.Z * b.Z * (b.Z > 0 ? f[4] : f[5]);
    }

    /// <summary>Lift and drag coefficients at an angle of attack (radians): straight to the stall, then over to a flat plate; any angle, flying backwards too.</summary>
    public static void Coefficients(float alpha, float cl0, float slope, float stall, float cd0, float induced, out float cl, out float cd)
    {
        var a = alpha;
        if (a > MathF.PI / 2)
            a -= MathF.PI;
        else if (a < -MathF.PI / 2)
            a += MathF.PI;
        var fromZero = a + (slope > 0 ? cl0 / slope : 0); // (from the angle of no lift)
        var past = MathF.Abs(fromZero) - stall;
        cl = slope * fromZero;
        cd = cd0 + induced * cl * cl;
        if (past <= 0)
            return;
        var t = MathF.Min(1, past / StallWidth);
        t *= t * (3 - 2 * t);
        var sin = MathF.Sin(a);
        var cos = MathF.Cos(a);
        cl += (2.2f * sin * cos - cl) * t;
        cd += (cd0 + 1.8f * sin * sin - cd) * t;
    }

    /// <summary>The lift coefficient a surface can reach: the top of its straight line.</summary>
    public static float ClMax(in CSurface s) => s.Slope * s.Stall;

    /// <summary>Where all its surfaces lift from (rest frame, by area), and how much area: the balance marker's and the HUD's sum.</summary>
    public static float CentreOfLift(Construct c, out Vector3 at)
    {
        at = Vector3.Zero;
        var area = 0f;
        for (var k = 0; k < c.SurfaceCount; k++)
        {
            ref var s = ref c.Surfaces[k];
            var share = s.Area * MathF.Abs(s.N.Y);
            at += s.At * share;
            area += share;
        }
        at = area > 0 ? at / area : c.Com;
        return area;
    }

    /// <summary>The speed (m/s) at which its surfaces lift its weight at their best angle, in air this thick (share of sea level), level: its stall speed.</summary>
    public static float StallSpeed(Construct c, float density = 1)
    {
        var lift = 0f;
        for (var k = 0; k < c.SurfaceCount; k++)
        {
            ref var s = ref c.Surfaces[k];
            if (s.N.Y > 0.7f && !s.Control)
                lift += s.Area * ClMax(in s);
        }
        lift *= c.SurfaceScale;
        return lift > 0 && density > 0 ? MathF.Sqrt(2 * c.Mass * ConstructPhysics.GravityAccel / (SeaAir * density * lift)) : 0;
    }

    private const float MarkerSpeed = 40; // m/s: the speed the balance markers count a surface's lift at

    /// <summary>What a surface lifts at sea level at <see cref="MarkerSpeed"/>, at a small angle, kg: by its lift slope, as it answers a change of pitch.</summary>
    public static float LiftKgAt(Construct c, in CSurface s) => 0.5f * SeaAir * MarkerSpeed * MarkerSpeed * s.Area * s.Slope * 0.1f * c.SurfaceScale / MathF.Max(1, ConstructPhysics.GravityAccel);

    /// <summary>
    /// What a control surface can do, for a stabilizer's scan of the body: where it pushes and which way for a plus signal (segment frame), and the
    /// force (N) a full signal changes at this air speed, at sea level. False: it isn't a control surface. Its input is the part's own, <c>DataIn[0]</c>; a wire into it is <c>InCount &gt; 0</c>.
    /// </summary>
    public static bool Effector(Construct c, int surface, float speed, out Vector3 at, out Vector3 dir, out float force)
    {
        ref var s = ref c.Surfaces[surface];
        at = s.At;
        dir = s.N;
        force = 0;
        if (!s.Control || s.Part >= c.PartCount || c.Parts[s.Part].D.Surface is not { } d)
            return false;
        if (d.Sign < 0 != ConstructConfig.Get(c.Parts[s.Part], c.Parts[s.Part].D, CfgKey.Reverse, 0) >= 0.5f)
            dir = -dir;
        force = 0.5f * SeaAir * speed * speed * s.Area * s.Slope * ThrowOf(c.Parts[s.Part], c.Parts[s.Part].D, d.Control) * d.Effect * c.SurfaceScale;
        return true;
    }

    public const float ThrowMost = 0.75f; // rad: no setting takes a surface or nozzle past this

    /// <summary>A control surface's or nozzle's full deflection as its Throw sets it (radians, from what its part gives it).</summary>
    public static float ThrowOf(in CPart p, ConstructPartDef d, float full) => MathF.Min(full * ConstructConfig.Get(p, d, CfgKey.Throw, 100) / 100f, MathF.Max(full, ThrowMost));

    /// <summary>Soft around the middle, the same at the ends (expo 0..1).</summary>
    public static float Curve(float x, float expo) => x * (1 - expo) + x * x * x * expo;

    /// <summary>A control surface's input, its trim and its reversal: how far it wants to be (radians). Only its own wire moves it.</summary>
    public static float Asked(in CPart p, ConstructPartDef d, bool scanned = false, float command = 0)
    {
        var s = d.Surface!;
        var cmd = !p.Working ? 0f : scanned ? Math.Clamp(command, -1, 1) * s.Sign : p.InCount > 0 ? Math.Clamp(p.In, -1, 1) * s.Sign : 0f;
        if (ConstructConfig.Get(p, d, CfgKey.Reverse, 0) >= 0.5f)
            cmd = -cmd;
        var most = ThrowOf(p, d, s.Control);
        return Math.Clamp(Curve(cmd, ConstructConfig.Get(p, d, CfgKey.Expo, 0) / 100f) * most + ConstructConfig.Get(p, d, CfgKey.Trim, 0) * MathF.PI / 180f, -most, most);
    }

    /// <summary>One tick of a free, awake construct's surfaces (the thrusters and rotors' hover hold reads what they carry).</summary>
    public static void Step(Construct c, in Matrix4x4 invI, Vector3 weight, float dt)
    {
        var com = c.WorldCom;
        var density = ConstructAir.Density(com);
        c.AeroLift = 0;
        c.AeroDrag = 0;
        var wind = ConstructAir.Wind(com);
        var rel = c.Vel - wind;
        var speed2 = rel.LengthSquared();
        c.AeroFlying = density > 0 && speed2 > 4;
        for (var k = 0; k < c.SurfaceCount; k++)
        {
            ref var s = ref c.Surfaces[k];
            if (!s.Control || s.Part >= c.PartCount || c.Parts[s.Part].D.Surface is not { } sd)
                continue;
            var want = Asked(in c.Parts[s.Part], c.Parts[s.Part].D, s.Scanned && c.StabOwns, s.Command);
            var rate = sd.ControlRate * dt;
            s.Deflect += Math.Clamp(want - s.Deflect, -rate, rate);
        }
        if (density <= 0 || c.Mass <= 0)
            return;
        var air = 0.5f * SeaAir * density;
        var up = weight.LengthSquared() > 1e-6f ? -Vector3.Normalize(weight) : ConstructPhysics.HoldUp(com);
        var cushion = c.SurfaceCount > 0 ? ConstructAir.GroundEffect(c.GroundHeight, c.SurfaceSpan) : 1f;
        var vel = c.Vel;
        var ang = c.AngVel;
        if (c.LiftNear)
        {
            for (var k = 0; k < c.SurfaceCount; k++)
                OneSurface(c, ref c.Surfaces[k], invI, com, vel - wind, ang, up, air, cushion, dt);
        }
        else if (c.FarArea > 0 && speed2 > 1)
            Far(c, rel, MathF.Sqrt(speed2), up, air, cushion, dt);
        if (speed2 > 1 && c.BodyDragArea > 0 && c.DragFaces == null) // (a design's body drag is its shape's: ShapeStep)
        {
            // The rest of it: what isn't wing still has to go through the air.
            var v = MathF.Sqrt(speed2);
            var dv = MathF.Min(v * 0.5f, air * c.BodyDragArea * speed2 * c.InvMass * dt);
            c.Vel -= rel / v * dv;
            c.AeroDrag += dv * c.Mass / dt;
        }
    }

    private static void OneSurface(Construct c, ref CSurface s, in Matrix4x4 invI, Vector3 com, Vector3 relVel, Vector3 ang, Vector3 up, float air, float cushion, float dt)
    {
        if (s.Part >= c.PartCount)
            return;
        Quaternion q;
        Vector3 at;
        if (s.Seg == 0)
        {
            q = c.Rot;
            at = c.Pos + Vector3.Transform(s.At, q);
        }
        else
        {
            c.WorldFrame(s.Seg, out q, out var o);
            at = o + Vector3.Transform(s.At, q);
        }
        var r = at - com;
        var v = relVel + Vector3.Cross(ang, r);
        var n = Vector3.Transform(s.N, q);
        var f = Vector3.Transform(s.F, q);
        var vn = Vector3.Dot(v, n);
        var vf = Vector3.Dot(v, f);
        var v2 = vn * vn + vf * vf;
        if (v2 < 0.25f)
            return;
        var alpha = MathF.Atan2(-vn, vf);
        if (s.Control && c.Parts[s.Part].D.Surface is { } sd)
            alpha += s.Deflect * sd.Effect;
        ConstructAero.Coefficients(alpha, s.Cl0, s.Slope, s.Stall, s.Cd0, s.Induced, out var cl, out var cd);
        ref var p = ref c.Parts[s.Part];
        var share = p.D.Surface is { Tears: true } ? Math.Clamp(p.Health / MathF.Max(1, p.D.Health), 0, 1) : 1f;
        var q0 = air * v2 * s.Area * c.SurfaceScale * share;
        var speed = MathF.Sqrt(v2);
        var eL = (n * vf - f * vn) / speed; // (across the flow, in the surface's chord plane: lift)
        var eD = -(n * vn + f * vf) / speed; // (down the flow: drag)
        var j = (eL * (cl * q0 * cushion) + eD * (cd * q0 / cushion)) * dt;
        // Never more than brings that point to the air's speed: a light wing at speed can't ring in one tick.
        var most = 0.8f * speed / MathF.Max(1e-6f, c.InvMass + 2 * Vector3.Dot(Vector3.Cross(Construct.Mul(invI, Vector3.Cross(r, eL)), r), eL));
        var size = j.Length();
        if (size > most)
            j *= most / size;
        c.Vel += j * c.InvMass;
        c.AngVel += Construct.Mul(invI, Vector3.Cross(r, j));
        c.AeroLift += Vector3.Dot(j, up) / dt;
        c.AeroDrag += -Vector3.Dot(j, v) / speed / dt;
    }

    /// <summary>The summed path: what lifts, as one, through the centre of mass (it can't tumble out here, so it costs one surface).</summary>
    private static void Far(Construct c, Vector3 rel, float speed, Vector3 up, float air, float cushion, float dt)
    {
        var n = Vector3.Transform(c.FarN, c.Rot);
        var f = Vector3.Transform(c.FarF, c.Rot);
        var vn = Vector3.Dot(rel, n);
        var vf = Vector3.Dot(rel, f);
        var v2 = vn * vn + vf * vf;
        if (v2 < 0.25f)
            return;
        ConstructAero.Coefficients(MathF.Atan2(-vn, vf), c.FarCl0, c.FarSlope, c.FarStall, c.FarCd0, c.FarInduced, out var cl, out var cd);
        var q0 = air * v2 * c.FarArea * c.SurfaceScale;
        var v = MathF.Sqrt(v2);
        var force = (n * vf - f * vn) / v * (cl * q0 * cushion) - (n * vn + f * vf) / v * (cd * q0 / cushion);
        var j = force * dt;
        var most = 0.8f * speed * c.Mass;
        if (j.Length() > most)
            j *= most / j.Length();
        c.Vel += j * c.InvMass;
        c.AngVel *= 1 - MathF.Min(1, 2f * dt); // (no tail out here to hold it: it doesn't swing either)
        c.AeroLift += Vector3.Dot(j, up) / dt;
    }

    /// <summary>The look line's note on a surface.</summary>
    public static string Note(Construct c, int part)
    {
        var d = c.Parts[part].D.Surface!;
        var stall = StallSpeed(c);
        return $"{d.Area:0.##} m2 of {c.SurfaceArea:0.#}, stalls at {stall * 3.6f:0} km/h{(d.Control > 0 ? ", wire its angle" : "")}";
    }

    public static long LookKey(Construct c, int part) => (long)(c.SurfaceArea * 10) ^ (long)(c.Mass * 0.1f) << 12;
}
