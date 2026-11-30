using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Spider shell on six legs (frame "rig": "spider"; docs/sandbox/design/four-concepts/spider.md): a worn one walking (third person, and
/// its legs in first person), one standing that nobody wears (Game.DrawStandingShells) and one folding in or out of its pod
/// (ShellPodRender). Drawn straight from its parts' boxes (ShellParts.cs makes them from SpiderLook.cs): the Spider Shell's chassis, each
/// fitted module's part at its place on the body, and the leg bank's middle leg posed six times by two-bone IK (SpiderLook.Bones).
/// <para>
/// The gait is the mock-up's alternating tripod: each foot stays planted on the floor until it falls behind its rest point by more than the
/// stride allows (or its leg nears full stretch), then its whole tripod swings forward together, led by the walk, so the stride always
/// matches the speed and nothing is a cadence table. Feet are kept in the walker's own frame, moved back by its velocity and turned by its
/// yaw each frame, so it works the same standing in a moving ship. Cosmetic and on each PC alone: nothing about feet is on the wire.
/// A fixed array of gaits by player id, made on first use: nothing allocates in a steady frame.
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
    }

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
        var bob = Step(g, p, time, k);
        Span<bool> air = stackalloc bool[6];
        for (var leg = 0; leg < 6; leg++)
            air[leg] = g.Swing[leg] >= 0;
        var feet = Matrix4x4.CreateScale(k) * Eased(g, PlayerRender.BodyFrame(p), dt);
        var jab = (float)((time - g.Sting) / StingSeconds);
        var strike = jab is > 0 and < 1 ? MathF.Sin(jab * MathF.PI) : 0f;
        var mods = ShellFrames.Worn(p).Modules;
        var body = Draw(gfx, feet, SpiderLook.BodyHeight + bob, g.Foot, air, mods, Lost(p), legsOnly, 0f, g.Reach, strike);
        if (!legsOnly && mods[ShellFrames.PowerSlot]?.Kind == ShellModuleKind.Engine && !Game.SpiderFlat(p))
            Exhaust(g, body, p.RenderVelocity, dt);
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
        if (!g.Init || time - g.Time > 0.5 || time < g.Time)
        {
            for (var leg = 0; leg < 6; leg++)
            {
                g.Plant[leg] = g.Foot[leg] = SpiderLook.RestFoot(leg);
                g.Swing[leg] = -1;
            }
            (g.Init, g.Yaw) = (true, yaw);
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

    private static void Start(Gait g, int leg)
    {
        if (g.Swing[leg] >= 0)
            return;
        g.Swing[leg] = 0;
        g.From[leg] = g.Plant[leg];
    }

    /// <summary>The whole Spider in <paramref name="feetFrame"/> (its feet frame in the world, its size in): body, modules and legs.</summary>
    private static Matrix4x4 Draw(Renderer gfx, in Matrix4x4 feetFrame, float bodyHeight, ReadOnlySpan<Vector3> feet, ReadOnlySpan<bool> air, ShellModule?[] mods, int lost, bool legsOnly, float stingerUp, Span<float> reach, float strike = 0f)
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
            var r = SpiderLook.Bones(hip, feet[leg] + new Vector3(0, SpiderLook.AnkleUp, 0), bones);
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
