using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// The Weapon Designer's 3D picture of the design being built (Sean, 2026-12-01: "a visualization showing the weapon that you're
/// building"). The design's blueprint (<see cref="WeaponDesign.Text"/>) is built in a scratch construct world through the same rules
/// as the server, as <see cref="WeaponDesignCheck.Run"/> builds it, and its boxes are kept (<see cref="SandboxTiles.CollectBuilt"/>).
/// <see cref="Show"/> (the designer's ImGui pass) builds them again only when the design changes; <see cref="Pump"/>, at the start of
/// the next frame before the scene, draws them into one offscreen texture only when the boxes or the view changed, so an open
/// designer that nobody turns costs no GPU work a frame. The view turns round the thing with a drag and zooms with the wheel
/// (<see cref="Turn"/>); the model turns under a fixed eye and light, so its lit side always faces the player.
/// If the framebuffer can't be made, one <c>[weapon preview]</c> line says why and the designer shows no picture.
/// </summary>
public static unsafe class WeaponPreview
{
    /// <summary>The picture's size in pixels (drawn at twice the size it is shown at, mipmapped down: smooth edges).</summary>
    public const int Width = 960, Height = 600;

    /// <summary>The shape of the view the picture is shown in (width over height): the screen crops the picture's middle to it, so the frame keeps the design inside what shows.</summary>
    public static float ViewAspect
    {
        get => _viewAspect;
        set
        {
            _dirty |= value != _viewAspect;
            _viewAspect = value;
        }
    }
    private static float _viewAspect = Width / (float)Height;

    /// <summary>
    /// The picture's half height (m at the design): the design's bounding sphere with a margin, inside what the view shows of the
    /// picture whatever its shape (the review's look check, 2026-12-05: a spinal ran off the top and bottom, a hardpoint was tight).
    /// </summary>
    private static float Half()
    {
        var texA = Width / (float)Height;
        var (u, v) = ViewAspect > texA ? (1f, texA / ViewAspect) : (ViewAspect / texA, 1f);
        return _radius * 1.08f * MathF.Max(1 / v, 1 / (texA * u)) / _zoom;
    }

    /// <summary>The colour behind the weapon (a dark card, as the designer's panels).</summary>
    public static readonly Vector3 Backdrop = new(0.06f, 0.075f, 0.09f);

    private static readonly List<TileBox> Boxes = new(1024);
    private static readonly List<TileBox> Turned = new(1024);
    private static readonly List<TileBox> RealBoxes = new(1024), TrialBoxes = new(1024); // (the real design's and the last trial's boxes)
    private static readonly List<int> Roles = new(1024), RealRoles = new(1024), TrialRoles = new(1024); // (each box's role: RoleHouse, RoleAbove or 0, in the low byte; its part plus one above it, for the cut-away)
    private const byte RoleHouse = 1, RoleAbove = 2, RolePlug = 3, RoleWell = 4;
    private const int RoleKeep = 0x40; // (a turret's ring, floor, pivot and trunk: the cut-away never takes them, only the launcher's box on them)
    private const int RoleBody = 0x80; // (with a role: a launcher's box or well, its hoist, or the plug, which the cut-away cuts through)

    /// <summary>Is the plug framed with the weapon (a fixed mount: its plate's edge is part of the picture, brief G1), and how deep a casemate's well is drawn cut away round it (0: none).</summary>
    private static bool _framePlug;
    private static float _wellDepth;
    private static readonly Vector3 WellColour = new(0.30f, 0.33f, 0.36f);
    private static readonly Vector3 WorksTint = new(0.95f, 0.62f, 0.2f);

    /// <summary>How the picture is drawn (Weapon Designer brief 4: the view follows the step): solid, the gunhouse ghosted, or what stands above the turret's floor dimmed (the works below it bright).</summary>
    public enum Look : byte { Solid, GhostHouse, DimAbove }

    private static Look _look;

    /// <summary>Sets how the picture is drawn; it is drawn again only when this changes.</summary>
    public static void SetLook(Look look)
    {
        if (look == _look)
            return;
        _look = look;
        _dirty = true;
    }
    private static object? _realKey, _trialKey;
    private static string? _realWhy, _trialWhy;
    private static object? _builtFor; // (what the boxes were built for: the designer's check result, made again whenever a choice changes)
    private static string? _why; // (why there is no picture: the design doesn't build)
    private static Vector3 _centre;
    private static float _radius;
    private static float _yaw = DefaultYaw, _pitch = DefaultPitch, _zoom = 1;
    private static bool _dirty, _glReady, _glBroken;
    private static GlFramebuffer _fbo;
    private static uint _tex;
    private static GlRenderbuffer _depth;
    private static bool _drawn;

    private const float DefaultYaw = -0.6f, DefaultPitch = 0.3f;

    /// <summary>The eye's direction (towards the eye): from the front, a little above; the model turns under it.</summary>
    private static readonly Vector3 Eye = Vector3.Normalize(new Vector3(0, 0.15f, -1));

    /// <summary>
    /// The picture of <paramref name="design"/> (a GL texture name, rows bottom first), or 0 while it isn't drawn yet or can't be;
    /// <paramref name="why"/> says why when it can't. <paramref name="key"/> changes whenever the design does (the designer's check
    /// result): only then is the design built again. Call from the ImGui pass: no GL work here.
    /// </summary>
    public static uint Show(WeaponDesign design, object key, out string? why, bool trial = false) => Show((IPreviewDesign)design, key, out why, trial);

    /// <summary>
    /// The picture of any designer's design (a Reactor Designer stack: ReactorDesign), as <see cref="Show(WeaponDesign, object, out string?, bool)"/>
    /// does for a weapon; a design that isn't a weapon has no piece places (<see cref="SlotOn"/> all false).
    /// </summary>
    public static uint Show(IPreviewDesign design, object key, out string? why, bool trial = false)
    {
        if (!ReferenceEquals(key, _builtFor))
        {
            // The real design and the last trial keep their boxes, so a piece dragged in and out over the picture swaps them, not builds them.
            _builtFor = key;
            var (kept, keptKey) = trial ? (TrialBoxes, _trialKey) : (RealBoxes, _realKey);
            var keptRoles = trial ? TrialRoles : RealRoles;
            if (ReferenceEquals(key, keptKey))
            {
                Boxes.Clear();
                Boxes.AddRange(kept);
                Roles.Clear();
                Roles.AddRange(keptRoles);
                _why = trial ? _trialWhy : _realWhy;
            }
            else
            {
                Build(design, !trial);
                if (_why != null && Boxes.Count == 0 && kept.Count > 0)
                {
                    Boxes.AddRange(kept); // (a refused design: the last good picture stays, drawn dimmed with the reason over it, never a blank view)
                    Roles.Clear();
                    Roles.AddRange(keptRoles);
                }
                else
                {
                    kept.Clear();
                    kept.AddRange(Boxes);
                    keptRoles.Clear();
                    keptRoles.AddRange(Roles);
                }
                if (trial)
                    (_trialKey, _trialWhy) = (key, _why);
                else
                    (_realKey, _realWhy) = (key, _why);
            }
            _dirty = true;
        }
        why = _why ?? (_glBroken ? "no picture (see the log)" : null);
        return (_why == null || Boxes.Count > 0) && _drawn && !_glBroken ? _tex : 0;
    }

    private static bool _cut;
    private static bool[] PartNear = [];
    private static float[] PartZ = [];
    private static int[] PartN = [];

    /// <summary>
    /// How far a box's middle lies behind the cut (negative: on the eye's side), across the ground only: the cut is an upright plane through
    /// the design's middle facing the eye, so a plate low in a view from above isn't counted near (the turn's pitch left out).
    /// </summary>
    private static float CutZ(in Matrix4x4 model, in Matrix4x4 turn) => Vector3.Transform(model.Translation - _centre, Matrix4x4.CreateRotationY(_yaw)).Z;

    /// <summary>
    /// A box of a launcher's box, well or plug against the cut: false when it lies wholly on the eye's side; one that crosses the cut is
    /// cut down to its far side along its own axis that faces the eye most (a plate keeps its far half, a near wall goes, the floor stays).
    /// </summary>
    private static bool CutBox(ref TileBox b)
    {
        var yaw = Matrix4x4.CreateRotationY(_yaw);
        var n = new Vector3(yaw.M13, yaw.M23, yaw.M33); // (the cut's normal, away from the eye, across the ground)
        var m = b.Model;
        var z = Vector3.Dot(m.Translation - _centre, n);
        Span<float> along = [Vector3.Dot(new Vector3(m.M11, m.M12, m.M13), n), Vector3.Dot(new Vector3(m.M21, m.M22, m.M23), n), Vector3.Dot(new Vector3(m.M31, m.M32, m.M33), n)];
        var half = 0.5f * (MathF.Abs(along[0]) + MathF.Abs(along[1]) + MathF.Abs(along[2]));
        if (z + half < 0.02f)
            return false;
        if (z - half >= -0.02f)
            return true;
        var k = 0;
        for (var j = 1; j < 3; j++)
            if (MathF.Abs(along[j]) > MathF.Abs(along[k]))
                k = j;
        if (MathF.Abs(along[k]) < 1e-4f)
            return z >= -0.02f;
        var t0 = Math.Clamp(-z / along[k], -0.5f, 0.5f); // (where the cut crosses that axis, in the box's own -0.5..0.5)
        var (lo, hi) = along[k] > 0 ? (t0, 0.5f) : (-0.5f, t0);
        if (hi - lo < 0.01f)
            return false;
        var scale = new Vector3(k == 0 ? hi - lo : 1, k == 1 ? hi - lo : 1, k == 2 ? hi - lo : 1);
        var mid = (lo + hi) * 0.5f;
        var shift = new Vector3(k == 0 ? mid : 0, k == 1 ? mid : 0, k == 2 ? mid : 0);
        b = b with { Model = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(shift) * m };
        return true;
    }

    /// <summary>Which parts the cut-away leaves out: a part whose boxes' middles, as turned, lie on average on the eye's side. Only when the view changes.</summary>
    private static void CutParts(Matrix4x4 turn)
    {
        var parts = 0;
        for (var i = 0; i < Roles.Count; i++)
            parts = Math.Max(parts, Roles[i] >> 8);
        if (PartNear.Length < parts)
            (PartNear, PartZ, PartN) = (new bool[parts], new float[parts], new int[parts]);
        Array.Clear(PartZ, 0, parts);
        Array.Clear(PartN, 0, parts);
        for (var i = 0; i < Boxes.Count && i < Roles.Count; i++)
            if ((Roles[i] & RoleBody) == 0 && Roles[i] >> 8 is var p and > 0)
            {
                PartZ[p - 1] += CutZ(Boxes[i].Model, turn);
                PartN[p - 1]++;
            }
        for (var k = 0; k < PartNear.Length; k++)
            PartNear[k] = k < parts && PartN[k] > 0 && PartZ[k] / PartN[k] < -0.02f;
    }


    /// <summary>
    /// The cut-away (a launcher's Cut, brief L1): the half of the design nearer the eye left out, so a well's cells, racks and hoist
    /// show from the side. A box goes when its middle, as turned, is on the eye's side of the design's middle.
    /// </summary>
    public static bool Cut
    {
        get => _cut;
        set
        {
            if (value == _cut)
                return;
            _cut = value;
            _dirty = true;
        }
    }

    /// <summary>The view from straight above (a launcher's Top: a well's hatches as a grid), the design's front down the picture.</summary>
    public static void TopView()
    {
        (_yaw, _pitch, _zoom) = (0, -1.45f, 1); // (the model tipped towards the eye: its top faces it)
        _dirty = true;
    }

    /// <summary>Is the view the one from above (<see cref="TopView"/>, not turned since)?</summary>
    public static bool FromAbove => _pitch < -1.4f && MathF.Abs(_yaw) < 0.01f;

    /// <summary>Turns the view (a drag: radians), zooms it (the wheel's steps) or puts it back (<paramref name="reset"/>).</summary>
    public static void Turn(float yaw, float pitch, float zoomSteps, bool reset = false)
    {
        if (reset)
        {
            (_yaw, _pitch, _zoom) = (DefaultYaw, DefaultPitch, 1);
            _dirty = true;
            return;
        }
        if (yaw == 0 && pitch == 0 && zoomSteps == 0)
            return;
        _yaw += yaw;
        _pitch = Math.Clamp(_pitch + pitch, -1.45f, 1.45f);
        _zoom = Math.Clamp(_zoom * MathF.Pow(1.15f, zoomSteps), 0.5f, 4f);
        _dirty = true;
    }

    /// <summary>
    /// Where each of the gun's piece places is (<see cref="WeaponDesign.KitSlot"/>, in the model's frame), on the last design built that
    /// wasn't a trial: a piece's middle when it is there, else the face of the receiver or barrel it would go on. <see cref="SlotOn"/> is
    /// false for a place the design has none of (no kit; a whole gun's only place is the receiver's, the gun's middle).
    /// </summary>
    public static readonly Vector3[] SlotAt = new Vector3[WeaponDesign.KitSlots];
    public static readonly bool[] SlotOn = new bool[WeaponDesign.KitSlots];

    /// <summary>A point in the model's frame on the picture (0..1 from its top left), as last drawn. False behind the eye's near plane.</summary>
    public static bool Project(Vector3 p, out Vector2 uv)
    {
        var turn = Matrix4x4.CreateTranslation(-_centre) * Matrix4x4.CreateRotationY(_yaw) * Matrix4x4.CreateRotationX(_pitch);
        var dist = _radius * 3 + 1;
        var view = Matrix4x4.CreateLookAt(Eye * dist, Vector3.Zero, Vector3.UnitY);
        var half = Half();
        var aspect = Width / (float)Height;
        var proj = Matrix4x4.CreateOrthographicOffCenter(-half * aspect, half * aspect, -half, half, MathF.Max(0.01f, dist - _radius * 3f), dist + _radius * 3f);
        var c = Vector4.Transform(new Vector4(p, 1), turn * view * proj);
        uv = c.W > 1e-6f ? new Vector2((c.X / c.W + 1) * 0.5f, (1 - c.Y / c.W) * 0.5f) : default;
        return c.W > 1e-6f;
    }

    // ---- The pose: the gun elevated and the head turned, in the picture only (brief 4's mockup: the elevation preview and Swing) ----

    private static Construct? _posed; // (the real design as last built, kept for posing)
    private static ConstructWorld? _posedWorld;
    private static WeaponDesign? _posedDesign;
    private static float _elevRad, _traverse;
    private static readonly List<TileBox> KeepBoxes = new(1024);
    private static readonly List<int> KeepRoles = new(1024);

    /// <summary>The design's elevating joints' range (degrees, the gun up positive), and whether it has one; where its head turns (the turntable's pivot, model frame).</summary>
    public static bool Elevates { get; private set; }
    public static float ElevMinDeg { get; private set; }
    public static float ElevMaxDeg { get; private set; }
    public static bool Turns { get; private set; }
    public static Vector3 TurnAt { get; private set; }

    /// <summary>A gun's up is its elevating hinge's positive turn (the pivots' limits run from the lowest to the highest, -10 to 70 on a trunnion cradle).</summary>
    private const float ElevSign = 1f;

    /// <summary>A pop-out launcher's piston pushed out (the preview's Raise, brief L2), and whether the design has a piston to push.</summary>
    public static bool Raised;
    public static bool Lifts { get; private set; }
    private static bool _raisedNow;

    private static bool IsElevating(in CJoint j) => j.Type is JointType.Motor or JointType.Passive or JointType.Swivel && MathF.Abs(j.Axis.Y) < 0.5f;

    private static void Limits(Construct c)
    {
        Elevates = Turns = Lifts = false;
        for (var j = 0; j < c.JointCount; j++)
        {
            ref readonly var jt = ref c.Joints[j];
            Lifts |= jt.Type == JointType.Piston;
            if (jt.Type == JointType.Turntable && !Turns)
                (Turns, TurnAt) = (true, jt.Pivot);
            else if (IsElevating(jt) && !Elevates && jt.Max > jt.Min)
            {
                var (a, b) = (jt.Min * ElevSign * 180 / MathF.PI, jt.Max * ElevSign * 180 / MathF.PI);
                (Elevates, ElevMinDeg, ElevMaxDeg) = (true, MathF.Min(a, b), MathF.Max(a, b));
            }
        }
    }

    private static void ApplyPose(Construct c)
    {
        for (var j = 0; j < c.JointCount; j++)
        {
            ref var jt = ref c.Joints[j];
            var a = jt.Type == JointType.Turntable ? _traverse : jt.Type == JointType.Piston ? (_raisedNow ? jt.Max : jt.Min) : IsElevating(jt) ? _elevRad * ElevSign : float.NaN;
            if (float.IsNaN(a))
                continue;
            if (jt.Max > jt.Min)
                a = Math.Clamp(a, jt.Min, jt.Max);
            jt.Angle = jt.PrevAngle = a;
        }
    }

    /// <summary>
    /// Poses the picture: the guns at <paramref name="elevDeg"/> (up positive, held to the pivot's range) and the head turned
    /// <paramref name="traverse"/> radians. Drawn again from the kept design, never built again; the frame stays as it was at rest.
    /// </summary>
    public static void Pose(float elevDeg, float traverse)
    {
        var e = elevDeg * MathF.PI / 180;
        if (e == _elevRad && traverse == _traverse && Raised == _raisedNow)
            return;
        (_elevRad, _traverse, _raisedNow) = (e, traverse, Raised);
        if (_posed == null)
            return;
        ApplyPose(_posed);
        var showing = ReferenceEquals(_builtFor, _realKey) && _realWhy == null;
        RealBoxes.Clear();
        RealRoles.Clear();
        KeepBoxes.Clear();
        KeepBoxes.AddRange(Boxes);
        KeepRoles.Clear();
        KeepRoles.AddRange(Roles);
        Boxes.Clear();
        Roles.Clear();
        SandboxTiles.CollectBuilt(_posed, Boxes);
        MarkRoles(_posed);
        RealBoxes.AddRange(Boxes);
        RealRoles.AddRange(Roles);
        if (_posedDesign != null)
            FindSlots(_posedDesign, _posed);
        if (!showing)
        {
            Boxes.Clear();
            Boxes.AddRange(KeepBoxes);
            Roles.Clear();
            Roles.AddRange(KeepRoles);
        }
        _dirty = true;
    }

    /// <summary>Forgets the boxes (the designer closed): built again when it next opens.</summary>
    public static void Forget()
    {
        if (_posed != null)
            _posedWorld!.Remove(_posed);
        (_posed, _posedWorld, _posedDesign) = (null, null, null);
        (_elevRad, _traverse) = (0, 0);
        _cut = false;
        _builtFor = _realKey = _trialKey = null;
        RealBoxes.Clear();
        TrialBoxes.Clear();
        Boxes.Clear();
        Roles.Clear();
        RealRoles.Clear();
        TrialRoles.Clear();
        Turned.Clear();
        _drawn = false;
    }

    private static void Build(IPreviewDesign d, bool real)
    {
        Boxes.Clear();
        Roles.Clear();
        _why = null;
        if (real)
            Array.Clear(SlotOn);
        try
        {
            (_framePlug, _wellDepth) = d is WeaponDesign wdf && wdf.Mount is not (WeaponMount.Turret or WeaponMount.Launcher)
                ? (true, wdf.Mount == WeaponMount.Casemate ? wdf.CollarHeight : 0) : (false, 0f);
            if (d.Refusal() is { } refused)
            {
                _why = refused;
                return;
            }
            var bp = ConstructBuild.ParseBlueprint(d.PreviewText(), $"{d.Name}.json");
            var world = new ConstructWorld { CreativeRecycling = true };
            var c = ConstructBuild.Build(world, bp, Vector3.Zero, Quaternion.Identity, out var whyNot);
            if (c == null)
            {
                _why = $"it doesn't build ({whyNot})";
                return;
            }
            if (real)
                Limits(c);
            SandboxTiles.CollectBuilt(c, Boxes);
            MarkRoles(c);
            if (Boxes.Count > 0 && (real || _radius <= 0))
            {
                // Framed at rest and at the guns' highest (so the elevation preview stays in view), never on a pose or a swing: the view never moves.
                KeepBoxes.Clear();
                if (real && (Elevates || Lifts))
                {
                    // (and a pop-out's box up on its piston, so Raise stays in view too)
                    var (e, t, r) = (_elevRad, _traverse, _raisedNow);
                    (_elevRad, _traverse, _raisedNow) = (Elevates ? ElevMaxDeg * MathF.PI / 180 : 0, 0, true);
                    ApplyPose(c);
                    SandboxTiles.CollectBuilt(c, KeepBoxes);
                    (_elevRad, _traverse, _raisedNow) = (e, t, r);
                    ApplyPose(c);
                }
                FrameBoxes();
            }
            ApplyPose(c);
            if (_elevRad != 0 || _traverse != 0 || _raisedNow)
            {
                Boxes.Clear();
                Roles.Clear();
                SandboxTiles.CollectBuilt(c, Boxes);
                MarkRoles(c);
            }
            if (real && d is WeaponDesign wd)
                FindSlots(wd, c);
            if (real)
            {
                if (_posed != null)
                    _posedWorld!.Remove(_posed);
                (_posed, _posedWorld, _posedDesign) = (c, world, d as WeaponDesign); // (kept: a pose or a swing draws it again without building it)
            }
            else
                world.Remove(c);
        }
        catch (Exception ex)
        {
            _why = $"no picture: {ex.Message}";
            Console.WriteLine($"[weapon preview] {d.Name}: {ex.GetType().Name}: {ex.Message}");
            Boxes.Clear();
            Roles.Clear();
            return;
        }
        if (Boxes.Count == 0)
        {
            _why = "no picture: nothing to draw";
            return;
        }
    }

    /// <summary>
    /// Each box's role, in <see cref="SandboxTiles.CollectBuilt"/>'s order (a part's drawn boxes, part by part): the gunhouse's
    /// (a made-to-gun house or the catalogue Gunhouse), or standing above the turret floor's deck (what turns over the plate), else 0.
    /// </summary>
    private static void MarkRoles(Construct c)
    {
        var floorY = float.MaxValue;
        for (var i = 0; i < c.PartCount; i++)
        {
            var n = c.DefOf(i).Name;
            if (n.StartsWith("Turret Piece (floor", StringComparison.Ordinal) || n.StartsWith("Turret Floor", StringComparison.Ordinal))
            {
                PartBounds(c, i, out var mn, out var mx);
                floorY = MathF.Min(floorY, mx.Y - 0.08f);
            }
        }
        for (var i = 0; i < c.PartCount; i++)
        {
            var d = c.DefOf(i);
            var house = d.Name.StartsWith("Turret Piece (house", StringComparison.Ordinal) || d.Name.StartsWith("Gunhouse", StringComparison.Ordinal)
                || d.Name.StartsWith("Turret Piece (ccradle", StringComparison.Ordinal) || d.Name.StartsWith("Casemate Cradle", StringComparison.Ordinal); // (a casemate's collar is its house: ghosted on the Gun step)
            var plug = d.ModPart == ModPart.Plug; // (a catalogue plug or a pressed one: one quiet colour whatever its size)
            var body = plug || d.Name.StartsWith("Launcher Piece (box", StringComparison.Ordinal) || d.Name.StartsWith("Launcher Piece (well", StringComparison.Ordinal) || d.Name.StartsWith("Launcher Piece (pwell", StringComparison.Ordinal)
                || d.Name is "Missile Box Shell" or "Missile Cell Well" || d.Name.StartsWith("Reload Hoist", StringComparison.Ordinal); // (a hoist cut through too: its magazine racks never float off it)
            var keep = d.Name.Contains("Turret Ring", StringComparison.Ordinal) || d.Name.StartsWith("Turret Trunk", StringComparison.Ordinal)
                || d.Name.StartsWith("Turret Piece (floor", StringComparison.Ordinal) || d.Name.StartsWith("Turret Piece (pivot", StringComparison.Ordinal);
            foreach (var b in d.Boxes)
            {
                if (b.Hidden)
                    continue;
                var at = Roles.Count < Boxes.Count ? Boxes[Roles.Count].Model.Translation.Y : 0;
                Roles.Add((house ? RoleHouse : plug ? RolePlug : at > floorY ? RoleAbove : 0) | (body ? RoleBody : keep ? RoleKeep : 0) | (i + 1) << 8);
            }
            if (SandboxTiles.DrawsRod(c, i, out _))
                Roles.Add((i + 1) << 8); // (a piston's rod, drawn after its boxes: a pop-out's, its roles kept in step with the boxes)
        }
        while (Roles.Count < Boxes.Count)
            Roles.Add(0);
        if (_wellDepth > 0)
            AddWell(c);
    }

    /// <summary>
    /// A casemate's well drawn round it, cut away on the side the view starts from (brief G1): its walls from the plug's face up to the hull
    /// and the hull's plate round the opening, so the collar reads as sunk in the ship with its lip at the skin.
    /// </summary>
    private static void AddWell(Construct c)
    {
        var (mn, mx, face) = (new Vector3(float.MaxValue), new Vector3(float.MinValue), float.NaN);
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i) is var d && d.Name.StartsWith("Module Plug", StringComparison.Ordinal))
            {
                PartBounds(c, i, out mn, out mx);
                foreach (var so in d.Sockets) // (its face: where the modules stand, under its corner lugs)
                    if (so.Name.StartsWith("top", StringComparison.Ordinal))
                        face = mn.Y + so.At.Y - d.BoundsMin.Y;
                break;
            }
        if (float.IsNaN(face))
            return;
        const float t = 0.05f, flange = 0.45f, skin = 0.06f;
        var (x0, x1, z0, z1) = (mn.X - 0.01f, mx.X + 0.01f, mn.Z - 0.01f, mx.Z + 0.01f); // (the well's inside, 1 cm round the plug)
        var (y0, y1) = (face - 0.003f, face + _wellDepth); // (from the plug's face, under it by 3 mm, to the hull's skin)
        void Box(float ax, float ay, float az, float bx, float by, float bz, float shade)
        {
            Boxes.Add(new TileBox(Matrix4x4.CreateScale(bx - ax, by - ay, bz - az) * Matrix4x4.CreateTranslation((ax + bx) / 2, (ay + by) / 2, (az + bz) / 2), WellColour * shade));
            Roles.Add(RoleWell);
        }
        // The walls: the back (+z) and the two sides; the front (-z, towards the eye at rest) cut away.
        Box(x0 - t, y0, z1, x1 + t, y1 - skin - 0.004f, z1 + t, 0.8f);
        Box(x0 - t, y0, z0 + 0.25f, x0, y1 - skin - 0.004f, z1, 0.9f);
        Box(x1, y0, z0 + 0.25f, x1 + t, y1 - skin - 0.004f, z1, 0.9f);
        // The hull's plate round the opening, its front strip cut back the same way.
        Box(x0 - flange, y1 - skin, z1, x1 + flange, y1, z1 + flange, 1.1f);
        Box(x0 - flange, y1 - skin, z0 + 0.25f, x0, y1, z1, 1.1f);
        Box(x1, y1 - skin, z0 + 0.25f, x1 + flange, y1, z1, 1.1f);
    }

    /// <summary>
    /// The middle of the boxes' bounds and a sphere round them: the view turns about it and keeps one scale as it turns. Framed on the
    /// weapon and its collar, not the plug's plate (brief 4's look check: a hardpoint's plate filled the view, the gun a sliver).
    /// </summary>
    private static void FrameBoxes()
    {
        var mn = new Vector3(float.MaxValue);
        var mx = new Vector3(float.MinValue);
        var anyOther = false;
        for (var i = 0; i < Boxes.Count && !anyOther && !_framePlug; i++) // (a fixed mount frames its plate too, brief G1)
            anyOther = i >= Roles.Count || (Roles[i] & 0x3F) != RolePlug;
        for (var i = 0; i < Boxes.Count; i++)
        {
            var b = Boxes[i];
            if (anyOther && i < Roles.Count && (Roles[i] & 0x3F) == RolePlug)
                continue;
            for (var k = 0; k < 8; k++)
            {
                var p = Vector3.Transform(new Vector3((k & 1) == 0 ? -0.5f : 0.5f, (k & 2) == 0 ? -0.5f : 0.5f, (k & 4) == 0 ? -0.5f : 0.5f), b.Model);
                mn = Vector3.Min(mn, p);
                mx = Vector3.Max(mx, p);
            }
        }
        for (var i = 0; i < KeepBoxes.Count; i++) // (the guns at their highest, when framing a design that elevates: in the boxes' order, so the plug stays out)
            for (var k = 0; k < 8 && !(anyOther && i < Roles.Count && (Roles[i] & 0x3F) == RolePlug); k++)
            {
                var p = Vector3.Transform(new Vector3((k & 1) == 0 ? -0.5f : 0.5f, (k & 2) == 0 ? -0.5f : 0.5f, (k & 4) == 0 ? -0.5f : 0.5f), KeepBoxes[i].Model);
                mn = Vector3.Min(mn, p);
                mx = Vector3.Max(mx, p);
            }
        KeepBoxes.Clear();
        _centre = (mn + mx) * 0.5f;
        _radius = MathF.Max(0.1f, (mx - mn).Length() * 0.5f); // (the plate runs on past the frame)
    }

    /// <summary>A part's bounds in the model's frame (its boxes as drawn: <see cref="SandboxTiles.CollectBuilt"/>'s transforms).</summary>
    private static void PartBounds(Construct c, int i, out Vector3 mn, out Vector3 mx)
    {
        mn = new Vector3(float.MaxValue);
        mx = new Vector3(float.MinValue);
        var d = c.DefOf(i);
        var seg = c.Parts[i].Seg > 0 && c.Parts[i].Seg <= c.JointCount ? ConstructRender.SegMatrix(c, c.Parts[i].Seg, 1f) : Matrix4x4.Identity;
        for (var b = 0; b < d.Boxes.Length; b++)
        {
            c.BoxOf(i, b, out var centre, out _);
            var m = d.Boxes[b].Model(c.Parts[i].Rot, centre) * seg;
            for (var k = 0; k < 8; k++)
            {
                var p = Vector3.Transform(new Vector3((k & 1) == 0 ? -0.5f : 0.5f, (k & 2) == 0 ? -0.5f : 0.5f, (k & 4) == 0 ? -0.5f : 0.5f), m);
                mn = Vector3.Min(mn, p);
                mx = Vector3.Max(mx, p);
            }
        }
    }

    private static int FirstPart(Construct c, string name)
    {
        if (name.Length == 0)
            return -1;
        for (var i = 0; i < c.PartCount; i++)
            if (string.Equals(c.DefOf(i).Name, name, StringComparison.Ordinal))
                return i;
        return -1;
    }

    /// <summary>Half a box's reach along a unit direction.</summary>
    private static float HalfAlong(Vector3 size, Vector3 dir) => 0.5f * (MathF.Abs(size.X * dir.X) + MathF.Abs(size.Y * dir.Y) + MathF.Abs(size.Z * dir.Z));

    /// <summary>The gun's piece places on the built design (the first gun's, on a twin mount).</summary>
    private static void FindSlots(WeaponDesign d, Construct c)
    {
        if (d.Kit is not { } k)
        {
            var g = FirstPart(c, d.Gun);
            if (g >= 0)
            {
                PartBounds(c, g, out var gn, out var gx);
                SlotAt[(int)WeaponDesign.KitSlot.Receiver] = (gn + gx) * 0.5f;
                SlotOn[(int)WeaponDesign.KitSlot.Receiver] = true;
            }
            return;
        }
        var r = FirstPart(c, d.KitReceiver());
        if (r < 0)
            return;
        PartBounds(c, r, out var rn, out var rx);
        var rc = (rn + rx) * 0.5f;
        var rs = rx - rn;
        var front = FirstPart(c, k.Splitter.Length > 0 ? k.Splitter : d.KitBarrel());
        var barrel = FirstPart(c, d.KitBarrel());
        Vector3 fwd = -Vector3.UnitZ, bc = rc;
        if (front >= 0)
        {
            PartBounds(c, front, out var fn, out var fx);
            bc = (fn + fx) * 0.5f;
            if ((bc - rc).LengthSquared() > 1e-6f)
                fwd = Vector3.Normalize(bc - rc);
        }
        var up = Vector3.UnitY;
        var side = Vector3.Cross(up, fwd);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Vector3.UnitX;
        if (Vector3.Dot(rc - _centre, side) < 0)
            side = -side; // (the feed goes on the gun's outer side)
        void Set(WeaponDesign.KitSlot s, Vector3 p)
        {
            SlotAt[(int)s] = p;
            SlotOn[(int)s] = true;
        }
        Vector3 At(int part, Vector3 otherwise)
        {
            if (part < 0)
                return otherwise;
            PartBounds(c, part, out var a, out var b);
            return (a + b) * 0.5f;
        }
        Set(WeaponDesign.KitSlot.Receiver, rc);
        if (k.Splitter.Length > 0 && front >= 0) // (no ring where there's no splitter: the barrel's ring takes one dropped there)
            Set(WeaponDesign.KitSlot.Splitter, At(front, rc));
        var muzzleEnd = bc;
        if (barrel >= 0)
        {
            PartBounds(c, barrel, out var bn, out var bx);
            var mid = (bn + bx) * 0.5f;
            muzzleEnd = mid + fwd * HalfAlong(bx - bn, fwd);
            Set(WeaponDesign.KitSlot.Barrel, mid);
        }
        else
            Set(WeaponDesign.KitSlot.Barrel, bc);
        Set(WeaponDesign.KitSlot.Muzzle, At(FirstPart(c, k.Muzzle), muzzleEnd));
        Set(WeaponDesign.KitSlot.Action, At(FirstPart(c, k.Action), rc - fwd * HalfAlong(rs, fwd)));
        Set(WeaponDesign.KitSlot.Feed, At(FirstPart(c, k.Feed), rc + side * HalfAlong(rs, side)));
        Set(WeaponDesign.KitSlot.Optic, At(k.Optic.Length > 0 ? FirstPart(c, k.Optic) : -1, rc + up * HalfAlong(rs, up)));
        if (k.Fitting.Length > 0 && FirstPart(c, k.Fitting) is var fp and >= 0)
            Set(WeaponDesign.KitSlot.Fitting, At(fp, rc));
        SlotOn[(int)WeaponDesign.KitSlot.Ammo] = false; // (the rounds have no place on the gun: dropped anywhere on it)
    }

    /// <summary>Draws the picture again if the design or the view changed (call before the scene: it changes framebuffer, viewport and shader state).</summary>
    public static void Pump(Renderer gfx)
    {
        if (!_dirty || _glBroken || Boxes.Count == 0)
            return;
        _dirty = false;
        if (!_glReady)
            InitGl();
        if (!_glReady)
            return;
        int prevFbo;
        Native.glGetIntegerv(GL_FRAMEBUFFER_BINDING, &prevFbo);
        var vp = stackalloc int[4];
        Native.glGetIntegerv(GL_VIEWPORT, vp);
        GlDebug.Error(); // (an error left by earlier drawing is not ours)
        try
        {
            // The model turned about its middle (yaw round up, then pitch round across), the eye fixed in front of it.
            var turn = Matrix4x4.CreateTranslation(-_centre) * Matrix4x4.CreateRotationY(_yaw) * Matrix4x4.CreateRotationX(_pitch);
            if (_cut)
                CutParts(turn);
            Turned.Clear();
            for (var i = 0; i < Boxes.Count; i++)
            {
                var b = Boxes[i];
                var role = i < Roles.Count ? (byte)(Roles[i] & 0x3F) : (byte)0;
                if (role == RolePlug)
                    b = b with { Color = b.Color * 0.25f + new Vector3(0.16f, 0.18f, 0.2f) }; // (the plug's plate quiet, whatever the step: the weapon on it is the subject)
                else if (_look == Look.GhostHouse && role == RoleHouse)
                    b = b with { Color = new Vector3(0.62f, 0.72f, 0.8f), Glass = 0.06f }; // (the gunhouse a pale ghost: the gun inside shows)
                else if (_look == Look.DimAbove && role is RoleHouse or RoleAbove)
                    b = b with { Color = b.Color * 0.3f + Backdrop * 0.5f }; // (what turns above the plate dimmed: the works under it stand out)
                else if (_look == Look.DimAbove && role == 0)
                    b = b with { Color = Vector3.Lerp(b.Color, WorksTint, 0.3f) * 1.15f }; // (the works under the plate warmed and lifted: what the step is about)
                if (_cut)
                {
                    if (i < Roles.Count && ((Roles[i] & RoleKeep) != 0 || (Roles[i] & (RoleBody | 0x3F)) == (RoleBody | RolePlug) && _posedDesign is { LaunchTurret: true }))
                    {
                        // (a turreted launcher's mount and plate stay whole: the cut opens its box)
                    }
                    else if (i >= Roles.Count || (Roles[i] & RoleBody) != 0)
                    {
                        if (!CutBox(ref b))
                            continue; // (the cut-away: the box or well and the plug sliced through, their far halves kept)
                    }
                    else if (Roles[i] >> 8 is var pp && pp > 0 && pp <= PartNear.Length && PartNear[pp - 1])
                        continue; // (what is in them left out whole, never sliced)
                }
                Turned.Add(b with { Model = b.Model * turn });
            }
            var view = Matrix4x4.CreateLookAt(Eye * (_radius * 3 + 1), Vector3.Zero, Vector3.UnitY);
            var half = Half();
            var aspect = Width / (float)Height;
            var dist = _radius * 3 + 1;
            var proj = Matrix4x4.CreateOrthographicOffCenter(-half * aspect, half * aspect, -half, half, MathF.Max(0.01f, dist - _radius * 3f), dist + _radius * 3f);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, _fbo);
            gfx.BeginPass(Width, Height, Backdrop);
            SkyRenderer.UseDefaultLight();
            gfx.SetCamera(view, proj);
            gfx.SetFog(Vector3.Zero, 0, 0);
            SandboxTiles.DrawTile(gfx, Turned, Eye);
            Native.glBindTexture(GL_TEXTURE_2D, _tex);
            Native.glGenerateMipmap(GL_TEXTURE_2D);
            Native.glBindTexture(GL_TEXTURE_2D, 0);
            _drawn = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[weapon preview] pictures off: {ex.Message}");
            _glBroken = true;
        }
        finally
        {
            Native.glBindFramebuffer(GL_FRAMEBUFFER, new GlFramebuffer((uint)prevFbo));
            Native.glViewport(vp[0], vp[1], vp[2], vp[3]);
            gfx.SetDepthWrite(true);
            gfx.SetBlend(false);
            gfx.Rebind();
        }
        var err = GlDebug.Error();
        if (err != 0)
            Console.WriteLine($"[weapon preview] GL error 0x{err:X} after the picture");
    }

    private static void InitGl()
    {
        GlDebug.Error(); // (an error left by earlier drawing would fail the check below: not ours)
        try
        {
            GlFramebuffer fbo;
            Native.glGenFramebuffers(1, &fbo);
            GlTexture tex = default;
            Native.glGenTextures(1, &tex);
            Native.glBindTexture(GL_TEXTURE_2D, tex.Id);
            Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, Width, Height, 0, GL_RGBA, GL_UNSIGNED_BYTE, null);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, 3); // (mipmapped after each picture: drawn at twice its shown size)
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR_MIPMAP_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            Native.glBindTexture(GL_TEXTURE_2D, 0);
            GlRenderbuffer depth;
            Native.glGenRenderbuffers(1, &depth);
            Native.glBindRenderbuffer(GL_RENDERBUFFER, depth);
            Native.glRenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_COMPONENT24, Width, Height);
            Native.glBindRenderbuffer(GL_RENDERBUFFER, new GlRenderbuffer(0));
            int prev;
            Native.glGetIntegerv(GL_FRAMEBUFFER_BINDING, &prev);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, fbo);
            Native.glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, tex.Id, 0);
            Native.glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, depth);
            var status = (uint)Native.glCheckFramebufferStatus(GL_FRAMEBUFFER);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, new GlFramebuffer((uint)prev));
            var err = GlDebug.Error();
            if (fbo.Id == 0 || tex.Id == 0 || depth.Id == 0 || err != 0 || status != GL_FRAMEBUFFER_COMPLETE)
                throw new InvalidOperationException($"framebuffer {fbo.Id}, texture {tex.Id}, depth {depth.Id}, status 0x{status:X}, GL error 0x{err:X}");
            (_fbo, _tex, _depth) = (fbo, tex.Id, depth);
            _glReady = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[weapon preview] no framebuffer, no picture: {ex.Message}");
            _glBroken = true;
        }
    }
}
