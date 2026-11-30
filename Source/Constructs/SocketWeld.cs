using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Where a socket weld puts the piece (board item dev-sandbox-socket-weld-3step-sw01, decision 26): a socket of a part of
/// the construct welded to, or a point on a flat face of one of its parts (<see cref="SocketWeld.FacePoint"/>: sockets guide,
/// they don't limit). <see cref="At"/> and <see cref="Dir"/> are the face point's place and outward facing in that part's
/// segment rest frame (unused for a real socket, which says its own).
/// </summary>
public struct WeldTarget
{
    public ushort Body;
    public ushort Part;
    public byte Socket;
    public Vector3 At;
    public byte Dir;

    public readonly bool Face => Socket == SocketWeld.FacePoint;
}

/// <summary>What a socket marker shows (its colour): free, in use, the picked source, or a target the piece can go on.</summary>
public enum WeldMarkerState : byte
{
    Free,
    Used,
    Selected,
    Target,
}

/// <summary>One socket marker of the welder's socket-weld mode: a dot and a short arrow along the socket's facing (world).</summary>
public struct WeldMarker
{
    public ushort Body;
    public ushort Part;
    public byte Socket;
    public Vector3 At, Dir;
    public WeldMarkerState State;
    public float Fade, Off; // alpha share (distance), and how far off the crosshair's ray (the sine of the angle)
    public float Size; // the dot's scale: past ShowRange it grows with distance, so a far piece's sockets can be seen and picked
    public WeldLook Look; // what the socket connects (its marker's shape and colour: SocketWeld.LookOf)
    public byte Side; // a joint part's side (JointSides: base or moving side), 0 otherwise
    public byte Class; // its size class (ConstructParts.ClassNames): the marker grows with it
}

/// <summary>
/// What a socket marker of the socket weld says it connects (Sean 2026-11-24: one look per connection type, so the many
/// modular parts are easier to put together): the snappy-build connection types (<see cref="ConnType"/>, same values) for
/// the structural and functional sockets, then the special socket kinds that only take one thing.
/// </summary>
public enum WeldLook : byte
{
    // (0..16: ConnType's values, in its order)
    Die = 32, // an Extruder's die
    PressDie, // a press's die slot or a die's mount
    RunOut, // an out bed or a Run-out Table's end
    Module, // a Module Socket's face or a Module Plug
    Tier, // a block machine's tier slot or a tier piece's mount
    Port, // a shaft port's stand: nothing bolts here
}

/// <summary>
/// The welder's three-step socket weld (board item dev-sandbox-socket-weld-3step-sw01, decision 26; docs/sandbox/CONSTRUCTS.md,
/// "Socket weld"), the rules shared by the client (markers, ghost, green or red with the reason) and the server (which
/// checks the final pose): pick a source socket on the piece to move (a loose body or a separate construct), pick a target
/// socket (or a point on a flat face) on the construct, spin about the socket axis. The piece's socket lands on the target
/// point, facing opposite the target's normal, turned by the angle about that normal. Multiples of 90 degrees onto a real
/// socket keep it on the construct's Rot24 grid (the two merge, ConstructJoin.cs); any other angle, a face point, or a
/// target on a moving or freeform segment joins it as a fixed-pose freeform segment (ConstructFreeform.cs). Onto a joint's
/// leaf socket (a hinge's, a piston's top, a turntable's...) the piece always hangs on that joint, on the grid linked as the
/// wrench's part is, off it as a fixed-pose segment on the joint's segment (board item wh01). Nothing here allocates.
/// </summary>
public static class SocketWeld
{
    public const byte FacePoint = 255; // WeldTarget.Socket: a point on a flat face, not a socket
    public const int MaxMarkers = 64; // markers shown at once (the nearest the crosshair)
    public const int MaxBodies = 4; // the aimed body and the bodies nearest the crosshair
    public const float ShowRange = 7f; // metres: markers fade out by here
    public const float PullReach = 30f; // metres: how far off the piece to move may be, in survival and creative (the target stays in reach)
    public const float FitStep = 15f; // degrees: the steps tried to tell whether any angle fits (the spin's own snaps)
    public const float IconStand = 0.22f; // metres (times the marker's Size): how far out along its facing a socket's icon stands, on a thin stem to the exact point (Sean 2026-11-24)
    public const float PickSine = 0.07f; // a marker within about 4 degrees of the crosshair is picked (the magnet)
    public const float NearSine = 0.25f; // bodies within about 14 degrees of the crosshair (plus their size) show markers
    public const float Step = 15f, FineStep = 5f; // degrees: the spin's snaps (Ctrl: the fine ones; Shift: free)
    public const float AngleUnit = 0.01f; // degrees: the angle on the wire (u16, 0..35999)
    public const float Grid = 0.01f; // metres: a face point's grid

    /// <summary>The angle as it goes on the wire (and as both ends use it): 0..360, to <see cref="AngleUnit"/>.</summary>
    public static ushort WireAngle(float degrees)
    {
        var a = MathF.Round(Wrap(degrees) / AngleUnit);
        return (ushort)(a >= 36000 ? 0 : a);
    }

    public static float FromWire(ushort a) => a % 36000 * AngleUnit;

    public static float Wrap(float degrees)
    {
        if (!float.IsFinite(degrees))
            return 0;
        var a = degrees % 360f;
        return a < 0 ? a + 360f : a;
    }

    /// <summary>Is the angle a multiple of 90 degrees (the grid's)?</summary>
    public static bool OnGrid(float degrees)
    {
        var q = Wrap(degrees) / 90f;
        return MathF.Abs(q - MathF.Round(q)) < 0.0005f;
    }

    /// <summary>The spin's snapped angle: free (Shift), 5 degree steps (Ctrl), else 15.</summary>
    public static float Snap(float raw, bool free, bool fine)
    {
        if (free)
            return Wrap(raw);
        var s = fine ? FineStep : Step;
        return Wrap(MathF.Round(raw / s) * s);
    }

    /// <summary>A direction square to <paramref name="dir"/> (the spin's 0 mark).</summary>
    public static byte PerpDir(byte dir) => (byte)((dir / 2 + 1) % 3 * 2);

    /// <summary>
    /// The piece's side of a weld as a <see cref="WeldTarget"/> (board item pw01: the point weld's origin may be a point on a
    /// flat face of the piece, <see cref="FacePoint"/>, its place and facing in the piece's body frame). A socket index out
    /// of a byte's range is no socket (never a face point).
    /// </summary>
    public static WeldTarget Src(int part, int socket) => new()
    {
        Part = (ushort)Math.Clamp(part, 0, 255),
        Socket = socket is >= 0 and < FacePoint ? (byte)socket : (byte)(FacePoint - 1),
    };

    /// <summary>The source socket in its body's frame: on the piece's main body (segment 0) only. False: no such socket.</summary>
    public static bool SourceFrame(Construct m, int part, int socket, out Vector3 at, out byte dir)
    {
        at = default;
        dir = 0;
        if (part < 0 || part >= m.PartCount || socket < 0 || socket >= m.DefOf(part).Sockets.Length || m.Parts[part].Seg != 0)
            return false;
        m.SocketAt(part, socket, out at, out dir);
        return true;
    }

    /// <summary>The piece's socket or face point (<see cref="Src"/>) in its body frame: on the main body only. False: none.</summary>
    public static bool SourceFrame(Construct m, in WeldTarget s, out Vector3 at, out byte dir)
    {
        if (!s.Face)
            return SourceFrame(m, s.Part, s.Socket, out at, out dir);
        at = s.At;
        dir = s.Dir;
        return s.Part < m.PartCount && m.Parts[s.Part].Seg == 0 && dir < 6 && float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>
    /// Does a weld onto <paramref name="w"/> hang on a joint (board item wh01)? A joint part's leaf socket, or (a face point,
    /// board item pw01) a point on the leaf's end of a joint part (the outer quarter along the leaf socket's facing, as
    /// <see cref="Freeform.OnLeafSide"/> has it for freeform welds).
    /// </summary>
    public static bool OnLeaf(Construct t, in WeldTarget w)
    {
        if (!w.Face)
            return ConstructBuild.OnLeaf(t, w.Part, w.Socket);
        if (w.Part >= t.PartCount || t.DefOf(w.Part) is not { HasJoint: true, LeafIndex: >= 0 } d)
            return false;
        t.SocketAt(w.Part, d.LeafIndex, out _, out var dir);
        t.PartBounds(w.Part, out var mn, out var mx);
        var n = ConstructParts.DirVector(dir);
        var along = Vector3.Dot(w.At - (mn + mx) * 0.5f, n);
        return along > Vector3.Dot(Vector3.Abs(n), (mx - mn) * 0.5f) * 0.5f;
    }

    /// <summary>The target point and its outward facing in the target part's segment rest frame. False: no such target.</summary>
    public static bool TargetFrame(Construct t, in WeldTarget w, out Vector3 at, out byte dir)
    {
        at = w.At;
        dir = w.Dir;
        if (w.Part >= t.PartCount)
            return false;
        if (w.Face)
            return dir < 6 && float.IsFinite(at.X + at.Y + at.Z);
        if (w.Socket >= t.DefOf(w.Part).Sockets.Length)
            return false;
        t.SocketAt(w.Part, w.Socket, out at, out dir);
        return true;
    }

    /// <summary>Angle 0's turn: the first of the four turns taking the source facing to face the target, upright first (ConstructBuild.Place's order).</summary>
    public static byte BaseTurn(byte sourceDir, byte targetDir)
    {
        Span<byte> turns = stackalloc byte[4];
        var n = Rot24.Matching(sourceDir, (byte)(targetDir ^ 1), turns);
        byte best = 0;
        var bestUp = float.MinValue;
        for (var k = 0; k < n; k++)
        {
            var up = SmartRotation.OldUpright(turns[k]);
            if (up > bestUp)
            {
                bestUp = up;
                best = turns[k];
            }
        }
        return best;
    }

    /// <summary>The piece's body turn in the target segment's frame at <paramref name="degrees"/> about the target's facing.</summary>
    public static Quaternion Turn(byte sourceDir, byte targetDir, float degrees) =>
        Quaternion.Normalize(Quaternion.CreateFromAxisAngle(ConstructParts.DirVector(targetDir), Wrap(degrees) * MathF.PI / 180f) * Rot24.Quat(BaseTurn(sourceDir, targetDir)));

    /// <summary>
    /// Where the piece goes: its body frame in the target part's segment rest frame (<paramref name="relPos"/>,
    /// <paramref name="relRot"/>) and in the world (<paramref name="pos"/>, <paramref name="rot"/>). False: a socket is gone.
    /// </summary>
    public static bool Pose(Construct mover, int part, int socket, Construct target, in WeldTarget w, float degrees,
        out Vector3 relPos, out Quaternion relRot, out Vector3 pos, out Quaternion rot) =>
        Pose(mover, Src(part, socket), target, w, degrees, out relPos, out relRot, out pos, out rot);

    /// <summary><see cref="Pose(Construct, int, int, Construct, in WeldTarget, float, out Vector3, out Quaternion, out Vector3, out Quaternion)"/> from a socket or face point on the piece.</summary>
    public static bool Pose(Construct mover, in WeldTarget src, Construct target, in WeldTarget w, float degrees,
        out Vector3 relPos, out Quaternion relRot, out Vector3 pos, out Quaternion rot)
    {
        relPos = pos = default;
        relRot = rot = Quaternion.Identity;
        if (!SourceFrame(mover, src, out var sAt, out var sDir) || !TargetFrame(target, w, out var tAt, out var tDir))
            return false;
        relRot = Turn(sDir, tDir, degrees);
        relPos = tAt - Vector3.Transform(sAt, relRot);
        if (OnRotGrid(mover, src, target, w, degrees))
        {
            relRot = Rot24.Quat(Rot24.Nearest(relRot, out _));
            relPos = ConstructWorld.Quantise(relPos); // (on the grid the parts sit on the centimetre grid, as an attached part does)
        }
        target.WorldFrame(target.Parts[w.Part].Seg, out var qs, out var ts);
        rot = Quaternion.Normalize(qs * relRot);
        pos = ts + Vector3.Transform(relPos, qs);
        return true;
    }

    /// <summary>The angle (0, 90, 180 or 270) whose turn is nearest the piece's body turn <paramref name="bodyTurn"/> (the target frame).</summary>
    public static float AngleOf(byte sourceDir, byte targetDir, Quaternion bodyTurn)
    {
        var best = 0f;
        var bestDot = -1f;
        for (var k = 0; k < 4; k++)
        {
            var d = MathF.Abs(Quaternion.Dot(Turn(sourceDir, targetDir, k * 90f), bodyTurn));
            if (d > bestDot)
            {
                bestDot = d;
                best = k * 90f;
            }
        }
        return best;
    }

    /// <summary>
    /// Does this weld stay on the construct's Rot24 grid (the piece merges in, linked socket to socket)? A multiple of 90
    /// degrees, onto a real free socket of the same kind on the construct's main body, from the piece's main body.
    /// Otherwise it joins as a freeform segment. A wheel's axle onto a suspension's (an <see cref="SocketKind.Axle"/> pair)
    /// always goes on the grid, at any spin (a wheel turned about its own axle is the same wheel: it snaps to the nearest
    /// grid turn), and so does a rolling piece (a wheel or a suspension, no joints of its own) onto a socket on a moving
    /// joint's segment (a steering pivot's): the wheel then rolls on its suspension exactly as one the wrench fitted does,
    /// where a fixed-pose segment would hold it still (board item wheel-weld).
    /// </summary>
    public static bool OnRotGrid(Construct mover, int part, int socket, Construct target, in WeldTarget w, float degrees) =>
        OnRotGrid(mover, Src(part, socket), target, w, degrees);

    /// <summary><see cref="OnRotGrid(Construct, int, int, Construct, in WeldTarget, float)"/> from the piece's side: a face point is never on the grid.</summary>
    public static bool OnRotGrid(Construct mover, in WeldTarget src, Construct target, in WeldTarget w, float degrees)
    {
        int part = src.Part, socket = src.Socket;
        if (src.Face || w.Face || w.Part >= target.PartCount || part < 0 || part >= mover.PartCount)
            return false;
        var td = target.DefOf(w.Part);
        var md = mover.DefOf(part);
        if (w.Socket >= td.Sockets.Length || socket >= md.Sockets.Length)
            return false;
        var leaf = ConstructBuild.OnLeaf(target, w.Part, w.Socket);
        if (!ConstructBuild.KindsMate(td.Sockets[w.Socket].Kind, md.Sockets[socket].Kind, leaf) || md.Sockets[socket].Kind == SocketKind.Port)
            return false; // (a door's leaf socket or a panel's plain one goes on any joint's leaf, as the wrench's Place has it)
        if (td.Sockets[w.Socket].Class != md.Sockets[socket].Class)
            return false; // (a capital socket and a small one: through an adapter, ConstructParts.ClassNames)
        var axle = md.Sockets[socket].Kind == SocketKind.Axle;
        if (!axle && !OnGrid(degrees))
            return false;
        var seg = target.Parts[w.Part].Seg;
        if (leaf)
            return target.FrameOf(seg) == 0; // (onto a joint's leaf: it hangs on the joint, linked, as the wrench's part does)
        return seg == 0 || mover.JointCount == 0 && target.FrameOf(seg) == 0 && (axle || Rolling(mover));
    }

    /// <summary>Does the piece hold a wheel or a suspension (what rolls only on the grid, linked socket to socket)?</summary>
    public static bool Rolling(Construct c)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.Role is PartRole.Wheel or PartRole.Suspension)
                return true;
        return false;
    }

    /// <summary>
    /// The physical rules (the client's preview and the server's check; who may is the server's,
    /// <see cref="ConstructEdits.BeginSocketWeld"/>). Null, or why not.
    /// </summary>
    public static string? Check(ConstructWorld world, IWorldQuery? q, Construct mover, int part, int socket, Construct target, in WeldTarget w, float degrees, ReadOnlySpan<Vector3> feet) =>
        Check(world, q, mover, Src(part, socket), target, w, degrees, feet);

    /// <summary><see cref="Check(ConstructWorld, IWorldQuery?, Construct, int, int, Construct, in WeldTarget, float, ReadOnlySpan{Vector3})"/> from a socket or a face point on the piece (board item pw01).</summary>
    public static string? Check(ConstructWorld world, IWorldQuery? q, Construct mover, in WeldTarget src, Construct target, in WeldTarget w, float degrees, ReadOnlySpan<Vector3> feet)
    {
        int part = src.Part, socket = src.Socket;
        if (mover == target)
            return "that's the same body: pick a socket on the construct to attach it to";
        if (part < 0 || part >= mover.PartCount || w.Part >= target.PartCount)
            return "that part is gone";
        if (mover.Parts[part].Broken || target.Parts[w.Part].Broken)
            return "that part is wrecked";
        if ((ConstructExtruder.GrowingRefusal(mover, part) ?? ConstructExtruder.GrowingRefusal(target, w.Part)) is { } growing)
            return growing;
        if (mover.Parts[part].Seg != 0)
            return src.Face ? "pick a point on the piece's main body (not on a joint)" : "pick a socket on the piece's main body (not on a joint)";
        if (src.Face)
        {
            if (!SourceFrame(mover, src, out _, out _))
                return "no such point";
        }
        else if (socket < 0 || socket >= mover.DefOf(part).Sockets.Length)
            return "no such socket";
        else if (mover.SocketUsed(part, socket))
            return "that socket is in use: pick a free one";
        if (!w.Face && (w.Socket >= target.DefOf(w.Part).Sockets.Length || target.SocketUsed(w.Part, w.Socket)))
            return w.Socket >= target.DefOf(w.Part).Sockets.Length ? "no such socket" : "something is already attached there";
        if (PieceRefusal(mover) is { } piece)
            return piece;
        if (world.CanMerge(target, mover) is { } merge)
            return merge;
        // Onto a joint's leaf (board item wh01): it hangs on the joint (a new one, or the empty one it has), as the wrench's part does.
        var leaf = OnLeaf(target, w);
        var newJoint = leaf && target.JointOf(w.Part) < 0 ? target.DefOf(w.Part).JointSlots : 0;
        if (leaf && ConstructBuild.LeafRefusal(target, w.Part, mover.JointCount) is { } full)
            return full;
        if (newJoint > 0 && world.TotalJoints + 1 > world.JointCap)
            return "the world has too many joints";
        if (!OnRotGrid(mover, src, target, w, degrees))
        {
            // A fixed-pose freeform segment (ConstructFreeform.cs): its limits.
            if (target.FreeformCount + mover.FreeformCount + 1 > Freeform.MaxPerConstruct)
                return $"at most {Freeform.MaxPerConstruct} freeform attachments a construct";
            if (target.JointCount + mover.JointCount + 1 + newJoint > Construct.MaxJoints)
                return $"together they'd have more than {Construct.MaxJoints} joints and freeform attachments";
            if (world.TotalJoints + 1 + newJoint > world.JointCap)
                return "the world has too many joints";
        }
        if (!Pose(mover, src, target, w, degrees, out _, out _, out var pos, out var rot))
            return "that socket is gone";
        if (leaf && LockRefusal(target, w.Part, mover, pos, rot) is { } locks)
            return locks;
        if (!src.Face && !w.Face && (mover.DefOf(part).Sockets[socket].Kind == SocketKind.Module || target.DefOf(w.Part).Sockets[w.Socket].Kind == SocketKind.Module)
            && ModuleWeldRefusal(world, mover, part, target, w.Part, degrees, pos, rot, src, w) is { } module)
            return module;
        return Overlap(world, q, mover, target, pos, rot, feet);
    }

    /// <summary>A socket weld onto a Module socket (module-sockets.md 6.1): a module's plug onto a free plate, on the turn grid, by the fit's rules. Null, or why not.</summary>
    private static string? ModuleWeldRefusal(ConstructWorld world, Construct mover, int part, Construct target, int plate, float degrees, Vector3 pos, Quaternion rot, in WeldTarget src, in WeldTarget w)
    {
        if (mover.DefOf(part).ModPart != ModPart.Plug || target.DefOf(plate).ModPart != ModPart.Socket)
            return "a module goes on by its plug, onto a Module Socket's face";
        if (!OnRotGrid(mover, src, target, w, degrees))
            return "a module sits square on its socket: turn it in steps of 90 degrees";
        if (mover.Dirty)
            mover.Rebuild();
        if (target.Dirty)
            target.Rebuild();
        var si = ModuleSockets.SocketOfPlate(target, plate);
        var mi = ModuleSockets.ModuleOfPart(mover, part);
        if (si < 0 || mi < 0)
            return "that socket or module isn't ready yet";
        return ModuleSockets.FitRefusal(target, si, mover, mi, rot, pos, byHand: true, world.Creative);
    }

    /// <summary>What stops this body being the piece that moves, wherever it is and whatever the pose (step 1 says so; a frozen body is not held: it moves). Null, or why not.</summary>
    public static string? PieceRefusal(Construct mover)
    {
        if (Freeform.Grounded(mover))
            return "that piece is held to the ground: pick it as the construct to attach to instead";
        if (mover.CarriedBy != 0)
            return "it rides in a cargo volume: let it go first";
        if (mover.CargoCount > 0)
            return "that piece carries cargo: let the cargo go first";
        return null;
    }

    /// <summary>
    /// Does the weld pass <see cref="Check"/> at any step of <see cref="FitStep"/> degrees (step 3's "no angle fits")? The point
    /// weld's sockets are lined up per angle as the ghost's are (<paramref name="point"/>). A hint: finer angles aren't tried,
    /// and the spin is never stopped. Stops at the first that fits; up to 24 full checks, so the caller doesn't run it per frame.
    /// </summary>
    public static bool AnyAngleFits(ConstructWorld world, IWorldQuery? q, Construct mover, in WeldTarget src, Construct target, in WeldTarget w, bool point)
    {
        for (var a = 0f; a < 360f; a += FitStep)
        {
            var s = src;
            var t = w;
            var degrees = a;
            if (point)
                PointWeld.Resolve(mover, ref s, target, ref t, ref degrees);
            if (Check(world, q, mover, s, target, t, degrees, ReadOnlySpan<Vector3>.Empty) == null)
                return true;
        }
        return false;
    }

    public const float LockReach = 0.03f; // a piece's free socket this near a free socket on the joint's fixed side (facing it) would weld to it

    /// <summary>
    /// A piece hung on joint part <paramref name="joint"/>'s leaf, its body at world pose <paramref name="pos"/> /
    /// <paramref name="rot"/>: would it also weld to the joint's fixed side (one of its free structural sockets meeting a free
    /// one, face to face, on a part of the construct that isn't on the leaf, other than the joint part), tying the two sides
    /// together? Null, or why (board item wh01: refused, never silently locked; resting against the fixed side, as a lid
    /// on its chest, is fine). Socket and freeform welds share it.
    /// </summary>
    public static string? LockRefusal(Construct target, int joint, Construct mover, Vector3 pos, Quaternion rot)
    {
        if (target.Dirty)
            target.Rebuild();
        var j = target.JointOf(joint);
        var leafSeg = j >= 0 ? target.LeafSegOf(j) : -1;
        for (var i = 0; i < mover.PartCount; i++)
        {
            var d = mover.DefOf(i);
            mover.SegPose(mover.Parts[i].Seg, out var sq, out var st);
            var pq = Quaternion.Normalize(rot * sq);
            var pt = pos + Vector3.Transform(st, rot);
            for (var s = 0; s < d.Sockets.Length; s++)
            {
                if (d.Sockets[s].Kind != SocketKind.Struct || mover.SocketUsed(i, s) || d.HasJoint && s == d.LeafIndex)
                    continue;
                mover.SocketAt(i, s, out var at, out var dir);
                var wAt = pt + Vector3.Transform(at, pq);
                var wDir = Vector3.Transform(ConstructParts.DirVector(dir), pq);
                if (Vector3.Distance(target.WorldCom, wAt) > target.Radius + LockReach)
                    continue;
                for (var k = 0; k < target.PartCount; k++)
                {
                    if (k == joint || leafSeg > 0 && target.Under(k, leafSeg) || target.Parts[k].Broken)
                        continue;
                    var od = target.DefOf(k);
                    target.WorldFrame(target.Parts[k].Seg, out var cq, out var ct);
                    for (var t = 0; t < od.Sockets.Length; t++)
                    {
                        if (od.Sockets[t].Kind != SocketKind.Struct || od.HasJoint && t == od.LeafIndex || target.SocketUsed(k, t))
                            continue;
                        target.SocketAt(k, t, out var oat, out var odir);
                        if (Vector3.DistanceSquared(ct + Vector3.Transform(oat, cq), wAt) > LockReach * LockReach
                            || Vector3.Dot(Vector3.Transform(ConstructParts.DirVector(odir), cq), wDir) > -0.9f)
                            continue;
                        return $"that would lock the {target.DefOf(joint).Name}: it would join to the {od.Name} on its fixed side as well as its moving side";
                    }
                }
            }
        }
        return null;
    }

    /// <summary>Would the piece at world pose <paramref name="pos"/> / <paramref name="rot"/> overlap the construct, the map or a player? Null, or why.</summary>
    public static string? Overlap(ConstructWorld world, IWorldQuery? q, Construct mover, Construct target, Vector3 pos, Quaternion rot, ReadOnlySpan<Vector3> feet, int skipPart = -1)
    {
        if (target.Dirty)
            target.Rebuild();
        for (var i = 0; i < mover.PartCount; i++)
        {
            var d = mover.DefOf(i);
            mover.SegPose(mover.Parts[i].Seg, out var sq, out var st);
            var pq = Quaternion.Normalize(rot * sq);
            var pt = pos + Vector3.Transform(st, rot);
            for (var b = 0; b < ConstructBuild.PlaceSolids(d); b++) // (a flush pod: its lid; its body sinks into what it goes on)
            {
                mover.BoxOf(i, b, out var bc, out var bh);
                var obb = new Obb(pt + Vector3.Transform(bc, pq), Vector3.Max(bh - new Vector3(0.012f), new Vector3(0.004f)), pq);
                if (q != null && q.OverlapBox(obb, QueryFilter.Placing(q)))
                    return "it would be inside the ground or a wall";
                for (var k = 0; k < feet.Length; k++)
                    if (Geometry.ObbOverlap(obb, new Obb(feet[k] + new Vector3(0, World.PlayerHeight * 0.5f, 0), new Vector3(World.PlayerRadius, World.PlayerHeight * 0.5f, World.PlayerRadius), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ)))
                        return "someone is standing there";
                var reach = obb.Half.Length();
                if (Vector3.Distance(target.WorldCom, obb.Center) > target.Radius + reach)
                    continue;
                for (var j = 0; j < target.PartCount; j++)
                {
                    if (j == skipPart)
                        continue; // (a Flush or Well socket's plate: its module goes down through the frame to the well's floor)
                    var od = target.DefOf(j);
                    target.WorldFrame(target.Parts[j].Seg, out var cq, out var ct);
                    for (var k = 0; k < od.SolidBoxes; k++)
                    {
                        target.BoxOf(j, k, out var oc, out var oh);
                        var oc2 = ct + Vector3.Transform(oc, cq);
                        if (Vector3.Distance(oc2, obb.Center) > oh.Length() + reach)
                            continue;
                        if (Geometry.ObbOverlap(obb, new Obb(oc2, oh, cq)))
                            return $"it would overlap the {od.Name}";
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// A point on a flat face as a target (sockets guide, they don't limit): the face of part <paramref name="part"/>'s box
    /// under <paramref name="world"/> (the box face whose outward axis is nearest <paramref name="normal"/>), the point on
    /// the 1 cm grid of that segment's rest frame, on the face's plane. False: no solid box there.
    /// </summary>
    public static bool FaceAt(Construct c, int part, Vector3 world, Vector3 normal, out WeldTarget w)
    {
        w = new WeldTarget { Body = c.Id, Part = (ushort)part, Socket = FacePoint };
        if (part < 0 || part >= c.PartCount)
            return false;
        c.WorldFrame(c.Parts[part].Seg, out var q, out var t);
        var iq = Quaternion.Conjugate(q);
        var local = Vector3.Transform(world - t, iq);
        var n = Vector3.Transform(normal, iq);
        var d = c.DefOf(part);
        var best = -1;
        var bestD = float.MaxValue;
        Vector3 bc = default, bh = default;
        for (var b = 0; b < d.SolidBoxes; b++)
        {
            c.BoxOf(part, b, out var oc, out var oh);
            var e = Vector3.Max(Vector3.Abs(local - oc) - oh, Vector3.Zero).Length();
            if (e < bestD)
            {
                bestD = e;
                best = b;
                bc = oc;
                bh = oh;
            }
        }
        if (best < 0 || bestD > 0.05f)
            return false;
        byte dir = 0;
        var most = float.MinValue;
        for (byte k = 0; k < 6; k++)
        {
            var dot = Vector3.Dot(ConstructParts.DirVector(k), n);
            if (dot > most)
            {
                most = dot;
                dir = k;
            }
        }
        var axis = ConstructParts.DirVector(dir);
        var p = new Vector3(MathF.Round(local.X / Grid) * Grid, MathF.Round(local.Y / Grid) * Grid, MathF.Round(local.Z / Grid) * Grid);
        p = Vector3.Clamp(p, bc - bh, bc + bh);
        // On the face's plane exactly (the grid point may sit a hair inside it).
        var plane = Vector3.Dot(bc + axis * Vector3.Dot(bh, Vector3.Abs(axis)), axis);
        p += axis * (plane - Vector3.Dot(p, axis));
        w.At = p;
        w.Dir = dir;
        return true;
    }

    /// <summary>
    /// The socket markers to show: the sockets of the aimed body and of the bodies nearest the crosshair (at most
    /// <see cref="MaxBodies"/>), within <paramref name="range"/> (default <see cref="ShowRange"/>), the <see cref="MaxMarkers"/> nearest the crosshair's ray,
    /// faded with distance. <paramref name="source"/> (its body, part and socket) is marked selected; with
    /// <paramref name="targets"/>, a free socket on a body other than the source's is a target. Returns how many.
    /// </summary>
    public static int Markers(ConstructWorld world, Vector3 eye, Vector3 dir, Construct? aimed, Span<WeldMarker> into,
        ushort sourceBody = 0, int sourcePart = -1, int sourceSocket = -1, bool targets = false, float range = ShowRange)
    {
        Span<ushort> bodies = stackalloc ushort[MaxBodies];
        Span<float> along = stackalloc float[MaxBodies];
        var nb = 0;
        if (aimed != null)
        {
            bodies[nb] = aimed.Id;
            along[nb++] = -1;
        }
        foreach (var c in world.Bodies)
        {
            if (c == aimed || c.PartCount == 0)
                continue;
            var to = c.WorldCom - eye;
            var t = Vector3.Dot(to, dir);
            if (t < 0 || t > range + c.Radius)
                continue;
            var off = (to - dir * t).Length();
            if (off > c.Radius + 0.4f + t * NearSine)
                continue;
            // Kept nearest first (insertion into the few slots).
            var at = nb;
            while (at > 0 && along[at - 1] > t)
                at--;
            if (at >= MaxBodies)
                continue;
            for (var k = Math.Min(nb, MaxBodies - 1); k > at; k--)
            {
                bodies[k] = bodies[k - 1];
                along[k] = along[k - 1];
            }
            bodies[at] = c.Id;
            along[at] = t;
            if (nb < MaxBodies)
                nb++;
        }
        var n = 0;
        var cap = Math.Min(into.Length, MaxMarkers);
        var srcDef = targets && sourceBody != 0 && world.Get(sourceBody) is { } src && sourcePart >= 0 && sourcePart < src.PartCount
            && sourceSocket >= 0 && sourceSocket < src.DefOf(sourcePart).Sockets.Length ? src.DefOf(sourcePart) : null; // (null: a face point, which goes anywhere)
        for (var b = 0; b < nb; b++)
        {
            if (world.Get(bodies[b]) is not { } c)
                continue;
            for (var i = 0; i < c.PartCount; i++)
            {
                if (c.Parts[i].Broken)
                    continue;
                var sockets = c.DefOf(i).Sockets.Length;
                c.WorldFrame(c.Parts[i].Seg, out var q, out var t);
                for (var s = 0; s < sockets; s++)
                {
                    c.SocketAt(i, s, out var at, out var sdir);
                    var wAt = t + Vector3.Transform(at, q);
                    var to = wAt - eye;
                    var dist = to.Length();
                    var fade = Math.Clamp((range - dist) / 3f, 0f, 1f);
                    if (fade <= 0 || Vector3.Dot(to, dir) <= 0.05f)
                        continue;
                    var offRay = (to - dir * Vector3.Dot(to, dir)).Length() / dist;
                    var wDir = Vector3.Transform(ConstructParts.DirVector(sdir), q);
                    var size = MathF.Max(1f, dist / ShowRange);
                    var toIcon = to + wDir * (IconStand * size);
                    var iconDist = toIcon.Length();
                    if (iconDist > 1e-4f) // (the icon picks it as well as the point)
                        offRay = MathF.Min(offRay, (toIcon - dir * Vector3.Dot(toIcon, dir)).Length() / iconDist);
                    var used = c.SocketUsed(i, s);
                    var receiving = targets && c.Id != sourceBody;
                    // (picking where it goes: only the free sockets that take the picked socket's connection, Sean 2026-11-24)
                    if (receiving && (used || srcDef != null && !Receives(srcDef, sourceSocket, c, i, s)))
                        continue;
                    var state = c.Id == sourceBody && i == sourcePart && s == sourceSocket ? WeldMarkerState.Selected
                        : used ? WeldMarkerState.Used
                        : receiving ? WeldMarkerState.Target : WeldMarkerState.Free;
                    var sd = c.DefOf(i);
                    var m = new WeldMarker { Body = c.Id, Part = (ushort)i, Socket = (byte)s, At = wAt, Dir = wDir, State = state, Fade = fade, Off = offRay, Size = size,
                        Look = LookOf(c, i, s), Side = JointSides.SocketSide(sd, s), Class = sd.Sockets[s].Class };
                    if (n < cap)
                    {
                        into[n++] = m;
                        continue;
                    }
                    // Full: this one replaces the one furthest off the crosshair, if it is nearer.
                    var worst = 0;
                    for (var k = 1; k < n; k++)
                        if (into[k].Off > into[worst].Off)
                            worst = k;
                    if (into[worst].Off > offRay && into[worst].State != WeldMarkerState.Selected)
                        into[worst] = m;
                }
            }
        }
        return n;
    }

    /// <summary>
    /// Does socket <paramref name="socket"/> of part <paramref name="part"/> of <paramref name="c"/> take the piece's socket
    /// <paramref name="own"/> of a part of kind <paramref name="def"/>? The same socket kind and size class (what keeps a weld on
    /// the grid, <see cref="OnRotGrid(Construct, in WeldTarget, Construct, in WeldTarget, float)"/>), and when both ends are
    /// functional, connections that mate (<see cref="SnapBuild.Mates"/>: a fuel end onto a fuel port, not a power one); a plain
    /// mount on either end takes anything of its kind. The markers shown in step 2 (any other socket can still be welded to as
    /// a point on its face).
    /// </summary>
    public static bool Receives(ConstructPartDef def, int own, Construct c, int part, int socket)
    {
        if (own < 0 || own >= def.Sockets.Length || part >= c.PartCount)
            return false;
        var td = c.DefOf(part);
        if (socket >= td.Sockets.Length)
            return false;
        var ts = td.Sockets[socket];
        var ds = def.Sockets[own];
        var leaf = ConstructBuild.OnLeaf(c, part, socket);
        if (!ConstructBuild.KindsMate(ts.Kind, ds.Kind, leaf) || ts.Kind == SocketKind.Port || ds.Kind == SocketKind.Port || ts.Class != ds.Class)
            return false;
        if (leaf || ts.Kind != SocketKind.Struct)
            return true; // (a special kind or a joint's leaf: the kind says it all)
        var ot = SnapBuild.OwnType(def, own);
        var port = SnapBuild.PortType(td, socket);
        return ot == ConnType.Mount || port == ConnType.Mount || SnapBuild.Mates(ot, port);
    }

    /// <summary>What socket <paramref name="s"/> of part <paramref name="i"/> connects, as its marker shows it.</summary>
    public static WeldLook LookOf(Construct c, int i, int s)
    {
        var d = c.DefOf(i);
        return d.Sockets[s].Kind switch
        {
            SocketKind.Axle => (WeldLook)ConnType.Hub,
            SocketKind.Leaf => (WeldLook)ConnType.Leaf,
            SocketKind.Die => WeldLook.Die,
            SocketKind.PressDie => WeldLook.PressDie,
            SocketKind.RunOut => WeldLook.RunOut,
            SocketKind.Module => WeldLook.Module,
            SocketKind.Tier => WeldLook.Tier,
            SocketKind.Port => WeldLook.Port,
            _ => d.HasJoint && s == d.LeafIndex ? (WeldLook)ConnType.Leaf : (WeldLook)SnapBuild.PortType(d, s),
        };
    }

    /// <summary>The connection a look names, for the look line ("fuel", "press die"...).</summary>
    public static string LookLabel(WeldLook l) => l switch
    {
        WeldLook.Die => "extruder die",
        WeldLook.PressDie => "press die",
        WeldLook.RunOut => "run-out",
        WeldLook.Module => "module",
        WeldLook.Tier => "tier slot",
        WeldLook.Port => "shaft port",
        _ => SnapBuild.Label((ConnType)l),
    };

    /// <summary>The marker colour of a look.</summary>
    public static Vector3 LookColour(WeldLook l) => l switch
    {
        WeldLook.Die => new Vector3(1f, 0.45f, 0.1f),
        WeldLook.PressDie => new Vector3(0.85f, 0.3f, 0.95f),
        WeldLook.RunOut => new Vector3(0.55f, 0.9f, 0.2f),
        WeldLook.Module => new Vector3(0.2f, 0.95f, 0.95f),
        WeldLook.Tier => new Vector3(1f, 0.8f, 0.1f),
        WeldLook.Port => new Vector3(0.5f, 0.5f, 0.55f),
        _ => SnapBuild.Colour((ConnType)l),
    };

    /// <summary>The marker the crosshair magnet-snaps to: the one nearest the ray within <see cref="PickSine"/> (only on <paramref name="onlyBody"/>, never on <paramref name="notBody"/>, free sockets only), or -1.</summary>
    public static int PickMarker(ReadOnlySpan<WeldMarker> markers, ushort onlyBody = 0, ushort notBody = 0)
    {
        var best = -1;
        var bestOff = PickSine;
        for (var k = 0; k < markers.Length; k++)
        {
            ref readonly var m = ref markers[k];
            if (m.State == WeldMarkerState.Used || onlyBody != 0 && m.Body != onlyBody || notBody != 0 && m.Body == notBody)
                continue;
            if (m.Off < bestOff)
            {
                bestOff = m.Off;
                best = k;
            }
        }
        return best;
    }

    /// <summary>
    /// Smart rotation's start angle (sr01) for a one-part piece onto a real socket: the best-ranked turn that fits, as an
    /// angle; <paramref name="rots"/> gets the ranked part turns (best first) for R and for learning. Other pieces start at 0.
    /// Returns how many turns were ranked.
    /// </summary>
    public static int StartAngle(Construct target, in WeldTarget w, Construct mover, int part, int socket, SmartRotationMemory? memory, Span<int> variants, Span<byte> rots, out float degrees)
    {
        degrees = 0;
        if (w.Face || mover.PartCount != 1 || w.Part >= target.PartCount || !SourceFrame(mover, part, socket, out _, out var sDir) || !TargetFrame(target, w, out _, out var tDir))
            return 0;
        var n = SmartRotation.Rank(target, mover.DefOf(part), w.Part, w.Socket, memory, variants, rots, onlyDefSocket: socket);
        if (n > 0)
            degrees = AngleOfPartTurn(mover, part, sDir, tDir, rots[0]);
        return n;
    }

    /// <summary>The angle that puts part <paramref name="part"/> of the piece at part turn <paramref name="partTurn"/> (the target frame).</summary>
    public static float AngleOfPartTurn(Construct mover, int part, byte sourceDir, byte targetDir, byte partTurn) =>
        AngleOf(sourceDir, targetDir, Quaternion.Normalize(Rot24.Quat(partTurn) * Quaternion.Conjugate(Rot24.Quat(mover.Parts[part].Rot))));

    /// <summary>The part's Rot24 turn in the target frame at a grid angle (smart rotation learns it).</summary>
    public static byte PartTurnAt(Construct mover, int part, Quaternion relRot) =>
        Rot24.Nearest(Quaternion.Normalize(relRot * Rot24.Quat(mover.Parts[part].Rot)), out _);
}

public sealed partial class ConstructWorld
{
    /// <summary>
    /// The socket weld itself (call <see cref="SocketWeld.Check"/> first): the piece goes to the pose and joins the
    /// construct, merged on its Rot24 grid (linked socket to socket) when <see cref="SocketWeld.OnRotGrid"/>, else as a
    /// fixed-pose freeform segment on the target part's segment. The piece goes. Null, or why not.
    /// </summary>
    public string? SocketWeldApply(Construct target, Construct mover, int part, int socket, in WeldTarget w, float degrees) =>
        SocketWeldApply(target, mover, SocketWeld.Src(part, socket), w, degrees);

    /// <summary><see cref="SocketWeldApply(Construct, Construct, int, int, in WeldTarget, float)"/> from a socket or a face point on the piece (board item pw01).</summary>
    public string? SocketWeldApply(Construct target, Construct mover, in WeldTarget src, in WeldTarget w, float degrees)
    {
        int part = src.Part, socket = src.Socket;
        if (!SocketWeld.Pose(mover, src, target, w, degrees, out var relPos, out var relRot, out var pos, out var rot))
            return "that socket is gone";
        // Onto a joint's leaf (board item wh01): the piece hangs on that joint's segment (made now, at rest, as the wrench's
        // Attach makes it: ConstructBuild.HangOnLeaf), never on the joint part's own (base) segment, which would hold it still.
        var leaf = SocketWeld.OnLeaf(target, w);
        if (leaf && ConstructBuild.LeafRefusal(target, w.Part, mover.JointCount) is { } full)
            return full;
        var grid = SocketWeld.OnRotGrid(mover, src, target, w, degrees);
        byte turn = 0;
        if (grid)
        {
            turn = Rot24.Nearest(relRot, out var match);
            if (match < 0.9999f)
                return "that turn is off the grid";
        }
        var seg = target.Parts[w.Part].Seg;
        if (leaf && (seg = ConstructBuild.HangOnLeaf(this, target, w.Part)) == 0)
            return "the world has too many joints";
        if (grid)
        {
            var plan = new JoinPlan { Other = mover, PartA = w.Part, SockA = w.Socket, PartB = part, SockB = socket, Turn = turn, Offset = relPos, Seg = seg };
            return Merge(target, plan) ? null : "they can't be joined";
        }
        // Off the grid: the piece snaps to the ghost and is welded on there as a fixed-pose segment (on the leaf: hanging on the joint's segment).
        var vel = target.PointVel(pos + Vector3.Transform(mover.Com, rot));
        mover.Pos = mover.PrevPos = pos;
        mover.Rot = mover.PrevRot = rot;
        mover.Vel = vel;
        mover.AngVel = target.AngVel;
        return FreeformWeld(target, w.Part, mover, part, leaf ? seg : -1) >= 0 ? null : "they can't be attached";
    }
}
