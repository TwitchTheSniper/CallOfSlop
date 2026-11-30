using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Spider shell on six legs (frame "rig": "spider"; docs/sandbox/design/four-concepts/spider.md): a worn one walking (third person, and
/// its legs in first person), one standing that nobody wears (Game.DrawStandingShells) and one folding in or out of its pod
/// (ShellPodRender). Drawn straight from its parts' boxes (ShellParts.cs makes them from SpiderLook.cs): the Spider Shell's chassis, each
/// fitted module's part at its place on the body, and the leg bank's middle leg posed six times by two-bone IK (SpiderLook.Bones).
/// <para>
/// The gait is the mock-up's alternating tripod: each foot stays planted until it falls behind its rest point by more than the stride
/// allows (or its leg nears full stretch), then its whole tripod swings forward together, led by the walk, so the stride always matches the
/// speed and nothing is a cadence table. Cosmetic and on each PC alone: nothing about feet is on the wire. A fixed array of gaits by player
/// id, made on first use: nothing allocates in a steady frame.
/// </para>
/// <para>
/// On a construct (<see cref="StepFaces"/>) each foot plants on the real face it reaches: a step's target is probed by rays from the hip
/// and round its rest point (<see cref="Probe"/>), the foot lands on the hit, its pad tilted to the face, and the plant is kept in the
/// ridden segment's own frame, so it stays put however the body turns, rolls onto a wall or the ship moves. A foot with no face in reach
/// (over an edge, a gap, the end of a beam) hangs and feels about, probing again every <see cref="SearchEvery"/> s. Off a construct (the
/// world's ground) the feet plant on the flat plane under the body as before: they are kept in the walker's own frame, moved back by its
/// velocity and turned by its yaw each frame.
/// </para>
/// </summary>
public static class SpiderRender
{
    private const float Stride = 0.16f, Lift = 0.045f, LiftStill = 0.03f;

    private sealed class Gait
    {
        public readonly Vector3[] Plant = new Vector3[6], From = new Vector3[6], Foot = new Vector3[6];
        public readonly float[] Swing = new float[6], Reach = new float[6];
        public float Yaw, Smoke;
        public Quaternion Turn; // the body's turn as drawn: eased to the rider's at 9 rad/s when its up changes (a wall, an edge rolled over)
        public double Time, Sting = -10;
        public bool Init;
        // On a construct's faces (StepFaces): Plant, From and To are in the ridden segment's frame (metres), with their faces' ups; Foot
        // and Sole are the drawn foot and its pad's up in the feet frame. Held: planted on a face (else hanging, searching from Search).
        public readonly Vector3[] PlantN = new Vector3[6], FromN = new Vector3[6], To = new Vector3[6], ToN = new Vector3[6], Sole = new Vector3[6];
        public readonly bool[] Held = new bool[6];
        public readonly Vector2[] Off = new Vector2[6]; // (where it landed across the feet frame from its rest point: an obstacle may have put it off)
        public readonly double[] Search = new double[6];
        public bool OnFaces;
        public Vector3 LastAt, Walk; // (on faces: the feet frame's origin in the segment's frame last frame, and the walk it shows, eased)
        public ushort Body;
        public byte Seg;
    }

    /// <summary>The constructs a Spider's feet plant on (the drawing game's: set each frame by Game.SandboxFrameRender).</summary>
    public static ConstructWorld? Bodies;

    /// <summary>How often a foot with nothing to stand on (or a step that found no face) probes again, seconds.</summary>
    private const float SearchEvery = 0.12f;

    /// <summary>How long a stinger jab takes (its melee: Game.ServerMelee), seconds.</summary>
    private const float StingSeconds = 0.6f;

    /// <summary>A player's Spider jabbed with its stingers (Msg.MeleeFx, or their own melee key): drawn rearing and striking.</summary>
    public static void OnSting(byte id, double now) => (_gaits[id] ??= new Gait()).Sting = now;

    private static readonly Gait?[] _gaits = new Gait?[256];

    /// <summary>One box of the look, as drawn: its model in its bone's (or the body's) frame.</summary>
    private readonly record struct Bit(Matrix4x4 Model, Vector3 Colour, int Shape, float Surface, bool Glow, byte Bone);

    private static ConstructPartDef? _shellDef, _legDef;
    private static Bit[] _chassis = [], _leg = [];
    private static readonly Dictionary<ShellModule, (Bit[] Right, Bit[] Left)> _modules = new(ReferenceEqualityComparer.Instance);
    private static bool _said;

    private static Bit BitOf(in CPartBox b, Vector3 centre, byte bone = 0) =>
        new(b.Model(0, centre), b.Color, b.Shape, Surfaces.Code(b.Surface, 0f), b.Glow, bone);

    /// <summary>The look from the parts (made again only if a part reloads): false when a part is missing (said once in the log).</summary>
    private static bool Ensure()
    {
        var shell = ConstructParts.Find("Spider Shell");
        var legs = ConstructParts.Find("Shell Spider Leg Bank");
        if (shell == null || legs == null)
        {
            if (!_said)
                Console.WriteLine("[shells] the Spider Shell or Shell Spider Leg Bank part isn't loaded: a Spider is drawn as nothing");
            _said = true;
            return false;
        }
        if (ReferenceEquals(shell, _shellDef) && ReferenceEquals(legs, _legDef))
            return true;
        (_shellDef, _legDef) = (shell, legs);
        _modules.Clear();
        // The chassis: the Spider Shell's first boxes, in SpiderLook.Chassis's order (ShellParts.SpiderShell), from the feet to the body frame.
        var n = SpiderLook.Chassis().Count;
        var up = new Vector3(0, SpiderLook.BodyHeight, 0);
        var list = new List<Bit>(n);
        for (var i = 0; i < n && i < shell.Boxes.Length; i++)
            if (!shell.Boxes[i].Hidden)
                list.Add(BitOf(shell.Boxes[i], shell.Boxes[i].Center - up));
        _chassis = [.. list];
        // The leg: the bank's middle leg (SpiderLook.LegBand), each box in its bone's frame.
        list.Clear();
        foreach (ref readonly var b in legs.Boxes.AsSpan())
        {
            if (b.Hidden || MathF.Abs(b.Center.Z) > SpiderLook.LegBand)
                continue;
            var bone = SpiderLook.BoneOf(b.Center.X);
            if (bone >= 0)
                list.Add(BitOf(b, b.Center - new Vector3(SpiderLook.BoneStart(bone), SpiderLook.LegY, 0), (byte)bone));
        }
        _leg = [.. list];
        return true;
    }

    /// <summary>A module's boxes on the body (its part's, at SpiderLook's place for it; a left limb mirrored), or empty: not drawn.</summary>
    private static (Bit[] Right, Bit[] Left) ModuleBits(ShellModule? m)
    {
        if (m == null)
            return ([], []);
        if (_modules.TryGetValue(m, out var made))
            return made;
        // A tool arm on a spider (a Grip or Welder Arm for a stinger) is drawn as a stinger in this phase.
        var kind = m.Kind == ShellModuleKind.Tool ? ShellModuleKind.Stinger : m.Kind;
        var pieces = SpiderLook.Of(kind);
        var part = kind == m.Kind ? ConstructParts.Find(m.Part) : ConstructParts.Find("Shell Stinger Limb");
        if (pieces == null || part == null)
            return _modules[m] = ([], []);
        var o = SpiderLook.Origin(pieces);
        var right = new List<Bit>();
        var left = new List<Bit>();
        foreach (ref readonly var b in part.Boxes.AsSpan())
        {
            if (b.Hidden)
                continue;
            right.Add(BitOf(b, b.Center + o));
            left.Add(BitOf(b, new Vector3(-(b.Center.X + o.X), b.Center.Y + o.Y, b.Center.Z + o.Z)));
        }
        return _modules[m] = ([.. right], [.. left]);
    }

    /// <summary>Is <paramref name="p"/> a Spider to be drawn here (a shell worn, or a stand-in, of a spider frame)?</summary>
    public static bool Draws(Player p) => p.Alive && p.InShell && ShellFrames.RigOf(p.ShellFrame) == ShellRig.Spider;

    /// <summary>A walking Spider (a worn shell; <paramref name="legsOnly"/>: your own in first person, its legs alone).</summary>
    public static void DrawPlayer(Renderer gfx, Player p, double time, bool legsOnly)
    {
        if (!Ensure())
            return;
        var g = _gaits[p.Id] ??= new Gait();
        var k = ShellFrames.ScaleOf(p) / SpiderLook.Scale;
        var dt = (float)Math.Clamp(time - g.Time, 0, 0.1);
        var frame = Eased(g, PlayerRender.BodyFrame(p), dt);
        var faces = OnFaces(p, out var c);
        var bob = faces ? StepFaces(g, p, time, k, c!) : Step(g, p, time, k);
        Span<bool> air = stackalloc bool[6];
        for (var leg = 0; leg < 6; leg++)
            air[leg] = g.Swing[leg] >= 0 || faces && !g.Held[leg];
        var feet = Matrix4x4.CreateScale(k) * frame;
        var jab = (float)((time - g.Sting) / StingSeconds);
        var strike = jab is > 0 and < 1 ? MathF.Sin(jab * MathF.PI) : 0f;
        var mods = ShellFrames.Worn(p).Modules;
        var body = Draw(gfx, feet, SpiderLook.BodyHeight + bob, g.Foot, air, mods, Lost(p), legsOnly, 0f, g.Reach, strike, faces ? g.Sole : default);
        if (!legsOnly && mods[ShellFrames.PowerSlot]?.Kind == ShellModuleKind.Engine && !Game.SpiderFlat(p))
            Exhaust(g, body, p.RenderVelocity, dt);
    }

    /// <summary>
    /// Headless (the ride check's <c>--feet</c>): <paramref name="p"/>'s gait stepped as <see cref="DrawPlayer"/> steps it, with no drawing
    /// (the legs' stretch worked out as Draw would), and its feet in the world with their pads' ups and states (0 planted, 1 stepping,
    /// 2 hanging). Returns how many feet stand on a face.
    /// </summary>
    internal static int FeetNow(Player p, double time, float k, Span<Vector3> at, Span<Vector3> up, Span<byte> state)
    {
        var g = _gaits[p.Id] ??= new Gait();
        var dt = (float)Math.Clamp(time - g.Time, 0, 0.1);
        var frame = Eased(g, PlayerRender.BodyFrame(p), dt);
        var faces = OnFaces(p, out var c);
        var bob = faces ? StepFaces(g, p, time, k, c!) : Step(g, p, time, k);
        var feet = Matrix4x4.CreateScale(k) * frame;
        Span<Matrix4x4> bones = stackalloc Matrix4x4[4];
        var n = 0;
        for (var leg = 0; leg < 6; leg++)
        {
            var sole = faces ? g.Sole[leg] : Vector3.UnitY;
            g.Reach[leg] = SpiderLook.Bones(SpiderLook.Hip(leg) + new Vector3(0, SpiderLook.BodyHeight + bob, 0), g.Foot[leg] + sole * SpiderLook.AnkleUp, bones, sole);
            at[leg] = Vector3.Transform(g.Foot[leg], feet);
            up[leg] = Vector3.Normalize(Vector3.TransformNormal(sole, frame));
            state[leg] = (byte)(g.Swing[leg] >= 0 ? 1 : faces && !g.Held[leg] ? 2 : 0);
            if (state[leg] == 0)
                n++;
        }
        return n;
    }

    /// <summary>
    /// The body frame with its turn eased: the simulation snaps the rider's up onto a wall or round an edge in one tick, so the drawn body
    /// rolls over at <see cref="RollRate"/> instead (the mock-up's roll-over). A turn under a fifth of a radian (a yaw, a ship's own turn) is
    /// taken at once.
    /// </summary>
    private static Matrix4x4 Eased(Gait g, Matrix4x4 frame, float dt)
    {
        var at = frame.Translation;
        var q = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(frame));
        if (g.Turn == default)
            g.Turn = q;
        var dot = MathF.Abs(Quaternion.Dot(g.Turn, q));
        var angle = 2f * MathF.Acos(MathF.Min(1f, dot));
        g.Turn = angle < 0.2f || dt <= 0 ? q : Quaternion.Slerp(g.Turn, q, MathF.Min(1f, RollRate * dt / angle));
        return Matrix4x4.CreateFromQuaternion(g.Turn) * Matrix4x4.CreateTranslation(at);
    }

    /// <summary>How fast the drawn body turns onto a new face, rad/s.</summary>
    private const float RollRate = 9f;

    /// <summary>A running RC engine's smoke, puffed out of its tuned pipe at the back: faster as it darts (the mock-up's 6,000 to 22,000 rpm).</summary>
    private static void Exhaust(Gait g, in Matrix4x4 body, Vector3 vel, float dt)
    {
        if (!Fx.On)
            return;
        var rate = 6f + 10f * MathF.Min(1f, vel.Length() / 1.5f); // puffs a second
        g.Smoke += dt * rate;
        if (g.Smoke < 1f)
            return;
        g.Smoke = MathF.Min(g.Smoke - 1f, 1f);
        var at = Vector3.Transform(new Vector3(-0.05f, 0.045f, 0.092f), body);
        var aft = Vector3.TransformNormal(Vector3.UnitZ, body);
        Fx.Emit(FxKind.Smoke, at, vel + aft * 0.4f + Vector3.TransformNormal(Vector3.UnitY, body) * 0.15f, 0.06f, 1.1f);
    }

    /// <summary>A Spider nobody wears, standing still in its part's frame (Game.DrawStandingShells' stand-in: its frame, kit and wear).</summary>
    public static void DrawStanding(Renderer gfx, Player stand)
    {
        if (!Ensure())
            return;
        Span<Vector3> feet = stackalloc Vector3[6];
        Span<bool> air = stackalloc bool[6];
        for (var leg = 0; leg < 6; leg++)
            feet[leg] = SpiderLook.RestFoot(leg);
        var k = ShellFrames.ScaleOf(stand) / SpiderLook.Scale;
        Draw(gfx, Matrix4x4.CreateScale(k) * PlayerRender.BodyFrame(stand), SpiderLook.BodyHeight, feet, air, ShellFrames.Worn(stand).Modules, Lost(stand), false, 0f, default);
    }

    private static readonly ShellModule?[] _podMods = new ShellModule?[ShellFrames.SlotCount];

    /// <summary>
    /// A Spider between standing (<paramref name="fold"/> 0) and folded on its belly in its pod (1): its feet drawn in by the frame's
    /// "tuck", its body down onto the floor and its stingers up off it. <paramref name="place"/> is its feet frame in the world.
    /// </summary>
    public static void DrawFolded(Renderer gfx, in Matrix4x4 place, float fold, byte frame, ReadOnlySpan<byte> kit)
    {
        if (!Ensure())
            return;
        var fr = ShellFrames.Of(frame);
        for (var s = 0; s < ShellFrames.SlotCount; s++)
            _podMods[s] = ShellFrames.ModuleAt(frame, kit, s);
        Span<Vector3> feet = stackalloc Vector3[6];
        Span<bool> air = stackalloc bool[6];
        for (var leg = 0; leg < 6; leg++)
            feet[leg] = Vector3.Lerp(SpiderLook.RestFoot(leg), SpiderLook.TuckedFoot(leg, fr.Fold.Tuck), fold);
        var k = fr.Scale / SpiderLook.Scale;
        Draw(gfx, Matrix4x4.CreateScale(k) * place, float.Lerp(SpiderLook.BodyHeight, SpiderLook.FoldedBody, fold), feet, air, _podMods, 0, false, fold * fr.Fold.StingerFlat, default);
    }

    /// <summary>Legs lost to a leg bank's wear, a bit a leg (a bank's actuator at 85, 170 and 255 of wear has lost its rear, middle, front leg).</summary>
    private static int Lost(Player p)
    {
        var mask = 0;
        for (var side = 0; side < 2; side++)
        {
            var wear = p.ShellWear[(int)(side == 0 ? ShellWork.LegR : ShellWork.LegL)];
            var gone = wear >= 255 ? 3 : wear >= 170 ? 2 : wear >= 85 ? 1 : 0;
            for (var j = 0; j < gone; j++)
                mask |= 1 << (side * 3 + 2 - j);
        }
        return mask;
    }

    /// <summary>The gait's frame: plants carried with the walk, a tripod swung when it falls behind. Returns the body's bob.</summary>
    private static float Step(Gait g, Player p, double time, float k)
    {
        var dt = (float)Math.Clamp(time - g.Time, 0, 0.1);
        var yaw = p.RenderRide ? p.RenderRideYaw : p.RenderYaw;
        if (!g.Init || g.OnFaces || time - g.Time > 0.5 || time < g.Time)
        {
            for (var leg = 0; leg < 6; leg++)
            {
                g.Plant[leg] = g.Foot[leg] = SpiderLook.RestFoot(leg);
                g.Swing[leg] = -1;
            }
            (g.Init, g.Yaw, g.OnFaces) = (true, yaw, false);
        }
        g.Time = time;
        // The walk in its own frame (a rider's relative to the construct: LegAnimator's rule), in the drone's metres.
        var v = p.RenderRide ? Vector3.Transform(p.RenderVelocity, Quaternion.Conjugate(p.RenderRideRot)) : GravityFrames.ToLocal(p.RenderPosition, p.RenderVelocity);
        v = Vector3.Transform(v with { Y = 0 }, Matrix4x4.CreateRotationY(yaw)) / k;
        var turn = Matrix4x4.CreateRotationY(World.WrapAngle(yaw - g.Yaw));
        g.Yaw = yaw;
        var speed = v.Length();
        if (!p.RenderGrounded)
        {
            // In the air: its feet hang at rest, ready to plant where it lands.
            for (var leg = 0; leg < 6; leg++)
            {
                g.Plant[leg] = g.Foot[leg] = SpiderLook.RestFoot(leg) with { Y = -0.012f };
                g.Swing[leg] = -1;
            }
            return 0f;
        }
        var walking = speed > 0.05f;
        var swingT = Math.Clamp(Stride * 0.5f / MathF.Max(0.2f, speed), 0.05f, 0.12f);
        var thr = walking ? MathF.Max(0.03f, Stride * 0.5f * MathF.Min(1f, speed / 0.6f)) : 0.022f;
        var lead = walking ? v / speed * thr * 0.9f : Vector3.Zero;
        var swinging = false;
        for (var leg = 0; leg < 6; leg++)
        {
            g.Plant[leg] = Vector3.Transform(g.Plant[leg], turn) - v * dt;
            g.Plant[leg].Y = 0;
            g.From[leg] = Vector3.Transform(g.From[leg], turn) - v * dt;
            if (g.Swing[leg] >= 0)
            {
                g.Swing[leg] += dt / swingT;
                var to = SpiderLook.RestFoot(leg) + lead;
                if (g.Swing[leg] >= 1)
                {
                    g.Swing[leg] = -1;
                    g.Plant[leg] = to;
                }
                else
                {
                    var q = g.Swing[leg];
                    g.Foot[leg] = Vector3.Lerp(g.From[leg], to, q * q * (3 - 2 * q)) + new Vector3(0, MathF.Sin(q * MathF.PI) * (walking ? Lift : LiftStill), 0);
                    swinging = true;
                }
            }
            if (g.Swing[leg] < 0)
                g.Foot[leg] = g.Plant[leg];
        }
        // A leg near full stretch steps at once; else, with no tripod in the air, the one furthest behind steps when it is past the stride's share.
        for (var leg = 0; leg < 6; leg++)
            if (g.Swing[leg] < 0 && g.Reach[leg] > 0.97f)
                Start(g, leg);
        if (!swinging)
        {
            var best = -1;
            var bestErr = 0f;
            for (var grp = 0; grp < 2; grp++)
            {
                var m = 0f;
                for (var leg = 0; leg < 6; leg++)
                    if (SpiderLook.Group(leg) == grp)
                        m = MathF.Max(m, Vector3.Distance(g.Plant[leg], SpiderLook.RestFoot(leg)));
                if (m > bestErr)
                    (bestErr, best) = (m, grp);
            }
            if (bestErr > thr)
                for (var leg = 0; leg < 6; leg++)
                    if (SpiderLook.Group(leg) == best && Vector3.Distance(g.Plant[leg], SpiderLook.RestFoot(leg)) > 0.005f)
                        Start(g, leg);
        }
        return walking ? MathF.Abs(MathF.Sin((float)time * 22f)) * 0.004f * MathF.Min(1f, speed) : 0f;
    }

    /// <summary>Is <paramref name="p"/> standing on a construct whose faces its feet can probe (its drawn segment frame this frame)?</summary>
    private static bool OnFaces(Player p, out Construct? c)
    {
        c = null;
        if (!p.RenderRide || p.RenderRideId == 0 || p.RenderLadder || Bodies?.Get(p.RenderRideId) is not { } body || p.RenderRideSegment > body.JointCount)
            return false;
        c = body;
        return true;
    }

    /// <summary>
    /// The gait on a construct's faces: the same tripods as <see cref="Step"/>, but each step lands where <see cref="Probe"/> finds a face,
    /// the plants are kept in the segment's frame (so nothing slides as the body walks, turns or rolls over an edge, and a moving ship
    /// carries them), and a foot with no face in reach hangs and searches. Returns the body's bob.
    /// </summary>
    private static float StepFaces(Gait g, Player p, double time, float k, Construct c)
    {
        var dt = (float)Math.Clamp(time - g.Time, 0, 0.1);
        var seg = p.RenderRideSegment;
        // The feet frame in the segment's: Lf takes a feet-frame point (the drone's metres, times k) to the segment's frame from oL.
        var qL = Quaternion.Normalize(Quaternion.Conjugate(p.RenderRideSegRot) * g.Turn);
        var iqL = Quaternion.Conjugate(qL);
        var oL = p.RenderRideLocal;
        if (!g.Init || !g.OnFaces || g.Body != p.RenderRideId || g.Seg != seg || time - g.Time > 0.5 || time < g.Time)
        {
            for (var leg = 0; leg < 6; leg++)
            {
                g.Foot[leg] = SpiderLook.RestFoot(leg);
                g.Sole[leg] = Vector3.UnitY;
                g.Swing[leg] = -1;
                g.Held[leg] = false;
                g.Search[leg] = 0; // (probed at once: it lands where it stands)
            }
            (g.Init, g.OnFaces, g.Body, g.Seg, g.LastAt, g.Walk) = (true, true, p.RenderRideId, seg, oL, Vector3.Zero);
        }
        g.Time = time;
        g.Yaw = p.RenderRideYaw;
        // The walk as the body really goes over the face (the feet frame, the drone's metres): pressed against a wall it goes nowhere,
        // and its feet stand still rather than step for ever.
        if (dt > 1e-4f)
        {
            var went = Vector3.Transform(oL - g.LastAt, iqL) / (k * dt);
            g.Walk = Vector3.Lerp(g.Walk, went with { Y = 0 }, MathF.Min(1f, dt * 20f));
        }
        g.LastAt = oL;
        var v = g.Walk;
        var speed = v.Length();
        if (!p.RenderGrounded)
        {
            // In the air: its feet hang, ready to probe and plant the moment it lands.
            for (var leg = 0; leg < 6; leg++)
            {
                g.Foot[leg] = SpiderLook.RestFoot(leg) with { Y = -0.012f };
                g.Sole[leg] = Vector3.UnitY;
                g.Swing[leg] = -1;
                g.Held[leg] = false;
                g.Search[leg] = 0;
            }
            return 0f;
        }
        var walking = speed > 0.05f;
        var swingT = Math.Clamp(Stride * 0.5f / MathF.Max(0.2f, speed), 0.05f, 0.12f);
        var thr = walking ? MathF.Max(0.03f, Stride * 0.5f * MathF.Min(1f, speed / 0.6f)) : 0.022f;
        // Where a step aims: its rest point, led by the walk, plus how far the body goes while the foot is in the air (it lands ahead).
        var lead = walking ? v / speed * thr * 0.9f + v * swingT : Vector3.Zero;
        var swinging = false;
        for (var leg = 0; leg < 6; leg++)
        {
            if (g.Swing[leg] >= 0)
            {
                g.Swing[leg] += dt / swingT;
                if (g.Swing[leg] >= 1)
                {
                    g.Swing[leg] = -1;
                    (g.Plant[leg], g.PlantN[leg], g.Held[leg]) = (g.To[leg], g.ToN[leg], true);
                    var landed = Vector3.Transform(g.To[leg] - oL, iqL) / k - SpiderLook.RestFoot(leg);
                    g.Off[leg] = new Vector2(landed.X, landed.Z);
                }
                else
                {
                    var q = g.Swing[leg];
                    var at = Vector3.Lerp(g.From[leg], g.To[leg], q * q * (3 - 2 * q));
                    var n = Vector3.Normalize(Vector3.Lerp(g.FromN[leg], g.ToN[leg], q) + new Vector3(0, 1e-4f, 0));
                    g.Foot[leg] = Vector3.Transform(at - oL, iqL) / k + Vector3.Transform(n, iqL) * (MathF.Sin(q * MathF.PI) * (walking ? Lift : LiftStill));
                    g.Sole[leg] = Vector3.Transform(n, iqL);
                    swinging = true;
                }
            }
            if (g.Swing[leg] >= 0)
                continue;
            if (g.Held[leg])
            {
                g.Foot[leg] = Vector3.Transform(g.Plant[leg] - oL, iqL) / k;
                g.Sole[leg] = Vector3.Transform(g.PlantN[leg], iqL);
                continue;
            }
            // Hanging (over an edge, a gap): drawn in a little under the hip and feeling about; it probes again now and then.
            var t = (float)time * 6f + leg * 1.7f;
            g.Foot[leg] = SpiderLook.RestFoot(leg) * 0.85f + new Vector3(MathF.Sin(t) * 0.025f, -0.03f + MathF.Sin(t * 1.5f) * 0.012f, MathF.Cos(t) * 0.025f);
            g.Sole[leg] = Vector3.UnitY;
            if (time >= g.Search[leg])
            {
                g.Search[leg] = time + SearchEvery + leg * 0.01f;
                if (Probe(c, seg, oL, qL, k, leg, SpiderLook.RestFoot(leg) + lead, out var to, out var toN))
                {
                    (g.From[leg], g.FromN[leg]) = (oL + Vector3.Transform(g.Foot[leg] * k, qL), Vector3.Transform(Vector3.UnitY, qL));
                    (g.To[leg], g.ToN[leg], g.Swing[leg]) = (to, toN, 0);
                    swinging = true;
                }
            }
        }
        // A leg near full stretch steps at once; else, with no tripod in the air, the one furthest behind steps when it is past the
        // stride's share (by its foot's distance from rest across the feet frame: a face lower or higher doesn't count).
        for (var leg = 0; leg < 6; leg++)
            if (g.Swing[leg] < 0 && g.Held[leg] && g.Reach[leg] > 0.97f)
                StartFaces(g, c, seg, oL, qL, k, leg, lead, time, stretched: true);
        if (!swinging)
        {
            var best = -1;
            var bestErr = 0f;
            for (var grp = 0; grp < 2; grp++)
            {
                var m = 0f;
                for (var leg = 0; leg < 6; leg++)
                    if (SpiderLook.Group(leg) == grp && g.Held[leg])
                        m = MathF.Max(m, Across(g, leg));
                if (m > bestErr)
                    (bestErr, best) = (m, grp);
            }
            if (bestErr > thr)
                for (var leg = 0; leg < 6; leg++)
                    if (SpiderLook.Group(leg) == best && g.Held[leg] && Across(g, leg) > 0.005f)
                        StartFaces(g, c, seg, oL, qL, k, leg, lead, time, stretched: false);
        }
        return walking ? MathF.Abs(MathF.Sin((float)time * 22f)) * 0.004f * MathF.Min(1f, speed) : 0f;
    }

    /// <summary>
    /// How far a planted foot has fallen out of place across the feet frame (its height left out): from where it landed against its rest
    /// point, so a foot an obstacle put off its rest doesn't step again and again to the same place while the body stands still.
    /// </summary>
    private static float Across(Gait g, int leg)
    {
        var r = SpiderLook.RestFoot(leg);
        return (new Vector2(g.Foot[leg].X - r.X, g.Foot[leg].Z - r.Z) - g.Off[leg]).Length();
    }

    /// <summary>
    /// A planted foot steps: to the face <see cref="Probe"/> finds ahead. With none, a leg at full stretch lets go and hangs, searching;
    /// any other stays planted and asks again after <see cref="SearchEvery"/> (an edge ahead never pulls a good foot off).
    /// </summary>
    private static void StartFaces(Gait g, Construct c, int seg, Vector3 oL, Quaternion qL, float k, int leg, Vector3 lead, double time, bool stretched)
    {
        if (g.Swing[leg] >= 0 || time < g.Search[leg])
            return;
        if (Probe(c, seg, oL, qL, k, leg, SpiderLook.RestFoot(leg) + lead, out var to, out var toN))
        {
            (g.From[leg], g.FromN[leg]) = (g.Plant[leg], g.PlantN[leg]);
            (g.To[leg], g.ToN[leg], g.Swing[leg]) = (to, toN, 0);
            return;
        }
        g.Search[leg] = time + SearchEvery;
        if (stretched)
            g.Held[leg] = false;
    }

    /// <summary>
    /// The face a foot aimed at <paramref name="target"/> (the feet frame, the drone's metres) lands on, in the segment's frame: a ray from
    /// the hip down to just under the target (a step up, a wall in the way, a beam), one straight down from over it (a step down), and one
    /// in under the target's edge back towards the body (the face round a convex edge). A hit counts if it faces the ray and the leg reaches
    /// it. Rays go through the body's ticked frame (what <see cref="ConstructWorld.Raycast"/> reads), so the answer is the segment's.
    /// </summary>
    private static bool Probe(Construct c, int seg, Vector3 oL, Quaternion qL, float k, int leg, Vector3 target, out Vector3 at, out Vector3 n)
    {
        at = n = default;
        if (Bodies is not { } bodies)
            return false;
        c.WorldFrame(seg, out var qt, out var tt);
        var hip = SpiderLook.Hip(leg) + new Vector3(0, SpiderLook.BodyHeight, 0);
        const float Most = (SpiderLook.Thigh + SpiderLook.Shin) * 0.92f; // (under the 0.97 that makes a leg step: a new plant is never one stretched already)
        // A target out of the leg's reach on the feet's plane (a fast walk's lead on a front leg) is drawn in towards the hip until it is in.
        var across = new Vector2(target.X - hip.X, target.Z - hip.Z);
        var reachAcross = MathF.Sqrt(Most * Most - (hip.Y - SpiderLook.AnkleUp) * (hip.Y - SpiderLook.AnkleUp)) * 0.96f;
        if (across.Length() > reachAcross)
        {
            across *= reachAcross / across.Length();
            target = new Vector3(hip.X + across.X, target.Y, hip.Z + across.Y);
        }
        for (var ray = 0; ray < 3; ray++)
        {
            Vector3 o, d;
            float len;
            switch (ray)
            {
                case 0:
                    o = hip;
                    d = target - new Vector3(0, 0.03f, 0) - hip;
                    len = d.Length() + 0.06f;
                    d = Vector3.Normalize(d);
                    break;
                case 1:
                    o = target + new Vector3(0, 0.1f, 0);
                    d = -Vector3.UnitY;
                    len = 0.3f;
                    break;
                default:
                    var inward = new Vector2(-target.X, -target.Z);
                    if (inward.LengthSquared() < 1e-6f)
                        continue;
                    inward = Vector2.Normalize(inward);
                    o = target - new Vector3(0, 0.08f, 0);
                    d = new Vector3(inward.X, 0, inward.Y);
                    len = 0.3f;
                    break;
            }
            var oSeg = oL + Vector3.Transform(o * k, qL);
            var dSeg = Vector3.Transform(d, qL);
            if (!bodies.Raycast(tt + Vector3.Transform(oSeg, qt), Vector3.Transform(dSeg, qt), len * k, out var hit, only: c) || hit.Distance < 0.01f * k)
                continue; // (none, or it starts inside a part)
            var nSeg = Vector3.Transform(hit.Normal, Quaternion.Conjugate(qt));
            var nFeet = Vector3.Transform(nSeg, Quaternion.Conjugate(qL));
            if (Vector3.Dot(nFeet, d) > -0.1f || nFeet.Y < -0.5f)
                continue; // (an edge-on face, or the underside of something)
            var foot = o + d * (hit.Distance / k);
            if (Vector3.Distance(foot + nFeet * SpiderLook.AnkleUp, hip) > Most)
                continue;
            (at, n) = (oSeg + dSeg * hit.Distance, Vector3.Normalize(nSeg));
            return true;
        }
        return false;
    }

    private static void Start(Gait g, int leg)
    {
        if (g.Swing[leg] >= 0)
            return;
        g.Swing[leg] = 0;
        g.From[leg] = g.Plant[leg];
    }

    /// <summary>The whole Spider in <paramref name="feetFrame"/> (its feet frame in the world, its size in): body, modules and legs.</summary>
    private static Matrix4x4 Draw(Renderer gfx, in Matrix4x4 feetFrame, float bodyHeight, ReadOnlySpan<Vector3> feet, ReadOnlySpan<bool> air, ShellModule?[] mods, int lost, bool legsOnly, float stingerUp, Span<float> reach, float strike = 0f, ReadOnlySpan<Vector3> soles = default)
    {
        // A jab (strike 0 to 1 and back): the body rears, nose up, and the stingers lunge forward and up from under the head.
        var rear = Matrix4x4.CreateRotationX(strike * 0.22f);
        var lift = new Vector3(0, bodyHeight + strike * 0.02f, 0);
        var body = rear * Matrix4x4.CreateTranslation(lift) * feetFrame;
        var arms = Matrix4x4.CreateTranslation(0, stingerUp * 0.04f + strike * 0.03f, -strike * 0.14f) * body; // (folded in a pod: up off the floor in front)
        Module(gfx, mods[3], arms, false); // (its stingers: in first person too, under the view)
        Module(gfx, mods[2], arms, true);
        if (!legsOnly)
        {
            foreach (ref readonly var b in _chassis.AsSpan())
                Put(gfx, b, body);
            Module(gfx, mods[1], body, false); // its back: the Cutter Laser or the Punch Ram
            Module(gfx, mods[ShellFrames.PowerSlot], body, false); // its power: the Battery or the RC Engine
        }
        Span<Matrix4x4> bones = stackalloc Matrix4x4[4];
        for (var leg = 0; leg < 6; leg++)
        {
            if ((lost & 1 << leg) != 0)
                continue;
            var hip = Vector3.Transform(SpiderLook.Hip(leg), rear) + lift;
            var sole = soles.IsEmpty ? Vector3.UnitY : soles[leg]; // (a pad tilted to its face: the ankle stands off it along its up)
            var r = SpiderLook.Bones(hip, feet[leg] + sole * SpiderLook.AnkleUp, bones, sole);
            if (!reach.IsEmpty)
                reach[leg] = r;
            for (var k = 0; k < bones.Length; k++)
                bones[k] *= feetFrame;
            foreach (ref readonly var b in _leg.AsSpan())
            {
                if (b.Glow && b.Bone == 2 && air[leg])
                    gfx.Draw(b.Model * bones[b.Bone], SpiderLook.LampAir, 1f, mode: 2, shape: b.Shape); // (the knee lamp: amber in the air)
                else
                    Put(gfx, b, bones[b.Bone]);
            }
        }
        return body;
    }

    private static void Module(Renderer gfx, ShellModule? m, in Matrix4x4 body, bool left)
    {
        var (r, l) = ModuleBits(m);
        foreach (ref readonly var b in (left ? l : r).AsSpan())
            Put(gfx, b, body);
    }

    private static void Put(Renderer gfx, in Bit b, in Matrix4x4 frame) =>
        gfx.Draw(b.Model * frame, b.Colour, 1f, mode: b.Glow ? 2 : 0, shape: b.Shape, surface: b.Surface);
}
