using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>One body a carrier carries, as its mass sees it (the carrier's body frame): its mass, centre and half size.</summary>
public readonly record struct CCargoMass(float Mass, Vector3 Centre, Vector3 Half);

/// <summary>
/// Cargo volumes (the developer's decision 21, board item dev-sandbox-cargo-volumes-cv01; docs/sandbox/CONSTRUCTS.md,
/// "Cargo volumes"): a Cargo Volume part is a small control panel with a box of space on its construct (its size and
/// centre are its settings, so the configure tool's panel, its face handles and blueprints all set them). The panel is
/// frozen or not: F on it flips it, and a change of its data input sets it (the last change wins). While it is frozen,
/// every loose body mostly inside the box (its centre of mass in it and at least half its part mass) rides with the
/// construct kinematically: no physics of its own, no collisions with the carrier or the carrier's other cargo, its mass
/// and centre of mass counted in the carrier's. Unfreezing (or the volume going) lets everything go with the carrier's
/// velocity at that point. Something that enters while it is frozen is caught once it has settled (moving with the
/// construct, under <see cref="SettleSpeed"/> relative to it); a thing held by the physics gun is never caught until it
/// is let go. Server-authoritative: a carried body's structure message carries its carrier and its pose in the frame of
/// the volume's segment, and every machine moves it with the carrier.
/// </summary>
public static class ConstructCargo
{
    public const int MaxVolumes = 32; // cargo volumes a construct (more are refused when fitted; was 4: a carrier has a hangar a deck). Each frozen one is a broadphase look every ScanEvery ticks
    public const int MaxPerConstruct = 128; // bodies a construct carries at once (the rest stay loose; was 24: a carrier's air wing). Its cargo list grows with what it carries (Construct.Cargo)
    public const float MinSide = 0.2f, MaxSide = 8f; // a volume's box, each side (metres)
    public const int ScanEvery = 6; // ticks between looks for what entered or left (10 Hz)
    public const float SettleSpeed = 1f; // m/s relative to the carrier under which something entering is caught
    public const float InsideShare = 0.5f; // of a body's part mass that must be in the box ("mostly inside")
    public const float LeaveMargin = 0.3f; // a carried body's centre this far out of its box (it was resized) lets it go

    public static readonly Vector3 DefaultSize = new(2f, 1f, 2f);

    public static bool IsVolume(ConstructPartDef d) => d.Role == PartRole.Logic && d.Logic == CLogic.Cargo;

    /// <summary>A part with a box of space the configure tool sizes: a cargo volume or a Storage Volume (ConstructStoreVolume.cs).</summary>
    public static bool HasBox(ConstructPartDef d) => IsVolume(d) || d.IsSizedBox || d.Logic == CLogic.GravityGen; // (and a gravity generator's field: ConstructGravity.cs)

    /// <summary>The longest side that part's box takes.</summary>
    public static float SideLimit(ConstructPartDef d) => d.Envelope is { } env ? env.Side : d.IsSizedBox ? ConstructStoreVolume.MaxSide : d.IsDock ? d.DockSide : d.Logic == CLogic.GravityGen ? ConstructGravity.MaxSide : MaxSide;

    /// <summary>A volume part that is frozen now (its signal; on a client too).</summary>
    public static bool IsFrozen(in CPart p) => !p.Broken && p.Out >= 0.5f;

    /// <summary>The volume's size and centre from its settings (the part's frame).</summary>
    public static void Settings(in CPart p, ConstructPartDef d, out Vector3 size, out Vector3 at)
    {
        size = new Vector3(ConstructConfig.Get(p, d, CfgKey.SizeX, DefaultSize.X), ConstructConfig.Get(p, d, CfgKey.SizeY, DefaultSize.Y), ConstructConfig.Get(p, d, CfgKey.SizeZ, DefaultSize.Z));
        at = new Vector3(ConstructConfig.Get(p, d, CfgKey.AtX, 0), ConstructConfig.Get(p, d, CfgKey.AtY, DefaultSize.Y * 0.5f), ConstructConfig.Get(p, d, CfgKey.AtZ, 0));
    }

    /// <summary>The volume's box in its segment's rest frame (axis-aligned there: every part turn is a Rot24).</summary>
    public static void Box(Construct c, int part, out Vector3 centre, out Vector3 half)
    {
        ref var p = ref c.Parts[part];
        Settings(p, p.D, out var size, out var at);
        BoxFrom(p, size, at, out centre, out half);
    }

    /// <summary>The box a volume part would have with this size and centre (the configure tool's handles preview it).</summary>
    public static void BoxFrom(in CPart p, Vector3 size, Vector3 at, out Vector3 centre, out Vector3 half)
    {
        centre = p.Pos + Rot24.Apply(p.Rot, at);
        half = Rot24.ApplyHalf(p.Rot, size * 0.5f);
    }

    /// <summary>The cargo volume parts a construct has.</summary>
    public static int CountVolumes(Construct c)
    {
        var n = 0;
        for (var i = 0; i < c.PartCount; i++)
            if (IsVolume(c.Parts[i].D) && !c.Parts[i].D.IsDock)
                n++; // (docks and locks have no limit of their own: a carrier has rows of them)
        return n;
    }

    /// <summary>What a carried body's carrier carries it in: the volume part (found again by its tag after parts are renumbered), or -1.</summary>
    public static int CarriedIn(Construct carrier, Construct b) => VolumeOf(carrier, b);

    private static int VolumeOf(Construct carrier, Construct b)
    {
        if (b.CarryTag == 0)
            return -1; // (gripped by its own grapples: no volume holds it, and a server's tags start at 1, so no walk of the carrier's parts)
        if (b.CarryPart < carrier.PartCount && carrier.Parts[b.CarryPart].Tag == b.CarryTag && IsVolume(carrier.Parts[b.CarryPart].D))
            return b.CarryPart;
        for (var i = 0; i < carrier.PartCount; i++)
            if (carrier.Parts[i].Tag == b.CarryTag && IsVolume(carrier.Parts[i].D))
            {
                b.CarryPart = (ushort)i;
                return i;
            }
        return -1;
    }

    /// <summary>Is a world point inside a volume's box (grown by <paramref name="margin"/>)?</summary>
    private static bool Inside(Construct c, int part, Vector3 world, float margin)
    {
        Box(c, part, out var centre, out var half);
        c.WorldFrame(c.Parts[part].Seg, out var q, out var t);
        var local = Vector3.Transform(world - t, Quaternion.Conjugate(q)) - centre;
        var h = half + new Vector3(margin);
        return MathF.Abs(local.X) <= h.X && MathF.Abs(local.Y) <= h.Y && MathF.Abs(local.Z) <= h.Z;
    }

    /// <summary>Is body <paramref name="b"/> mostly inside the volume: its centre of mass in the box and at least <see cref="InsideShare"/> of its part mass (by part centres)?</summary>
    public static bool MostlyInside(Construct c, int part, Construct b)
    {
        if (b.Dirty)
            b.Rebuild();
        if (!Inside(c, part, b.WorldCom, c.Parts[part].D.DockPull > 0 ? 1.5f : 0.02f)) // (a pull dock's grip reaches: a craft's gear or a hull may stop it short of the box)
            return false;
        if (c.Parts[part].D.IsDock)
            return true; // (a clamp holds what its grip is on: a plane's wings may stick out of the box)
        float inside = 0, all = 0;
        for (var i = 0; i < b.PartCount; i++)
        {
            var m = b.DefOf(i).Mass;
            all += m;
            b.WorldFrame(b.Parts[i].Seg, out var q, out var t);
            b.PartBounds(i, out var mn, out var mx);
            if (Inside(c, part, t + Vector3.Transform((mn + mx) * 0.5f, q), 0.02f))
                inside += m;
        }
        return all > 0 && inside >= all * InsideShare;
    }

    /// <summary>Does a clamp or a magnetic lock take one craft at a time (a hangar bay, which throws what it lets go out of its mouth, holds as many as fit)?</summary>
    public static bool OneCraft(ConstructPartDef d) => d.IsDock && d.DockEject <= 0;

    /// <summary>
    /// Does dock <paramref name="part"/> of <paramref name="c"/> already hold a craft other than <paramref name="except"/>: one
    /// caught in it, or gripped (by its own grapples) in its box? Walks the bodies, so callers ask only when <paramref name="c"/>
    /// carries something or a catch is near.
    /// </summary>
    public static bool DockTaken(ConstructWorld world, Construct c, int part, Construct? except)
    {
        foreach (var b in world.Bodies)
            if (b != except && (b.CarriedBy == c.Id && (b.CarryTag != 0 ? CarriedIn(c, b) == part : MostlyInside(c, part, b)) || b.MooredTo == c.Id && b.MoorPart == part))
                return true; // (a client isn't told the carry's tag, nor is a grapple's grip one: the craft in the port's box; a station's berth moors a ship: GameStations.cs)
        return false;
    }

    /// <summary>Why <paramref name="b"/> can't be caught by carrier <paramref name="c"/> (null: it can).</summary>
    /// <remarks>A station's berths never carry: they moor (Game.StationMoor, GameStations.cs).</remarks>
    public static bool Catchable(ConstructWorld world, Construct c, Construct b, ConstructPartDef volume)
    {
        if (b == c || c.IsStation || world.CarrierClock < b.DockAway || b.CarriedBy != 0 || b.CargoCount > 0 || b.PartCount == 0 || b.Anchored || b.Pinned || b.Frozen || b.GrabbedBy != 255)
            return false;
        if (volume.IsDock)
        {
            if (b.Mass > volume.DockMaxMass)
                return false;
        }
        else
        {
            if (b.Driver != 255)
                return false;
            for (var i = 0; i < b.PartCount; i++)
                if (b.Parts[i].SitterPlus1 != 0)
                    return false; // (a dock holds a vehicle with its crew aboard; a cargo volume only freight)
        }
        for (var k = 0; k < world.CouplingCount; k++)
        {
            ref var cp = ref world.Couplings[k];
            if (cp.BodyA == b.Id && cp.BodyB == c.Id || cp.BodyA == c.Id && cp.BodyB == b.Id)
                return false; // (a trailer hitched to it stays a trailer)
        }
        return true;
    }

    /// <summary>Server: <paramref name="b"/> rides in volume <paramref name="part"/> of <paramref name="c"/> from now on (where it is now).</summary>
    public static void Catch(ConstructWorld world, Construct c, int part, Construct b)
    {
        if (c.Dirty)
            c.Rebuild();
        if (b.Dirty)
            b.Rebuild();
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        var inv = Quaternion.Conjugate(q);
        // The carrier takes the cargo's momentum (a free carrier; an anchored one holds still).
        if (!c.Anchored && c.Mass + b.Mass > 0)
            c.Vel = (c.Vel * c.Mass + b.Vel * b.Mass) / (c.Mass + b.Mass);
        b.CarriedBy = c.Id;
        b.CarryTag = p.Tag;
        b.CarryPart = (ushort)part;
        b.CarrySeg = p.Seg;
        b.CarryPos = Vector3.Transform(b.Pos - t, inv);
        b.CarryRot = Quaternion.Normalize(inv * b.Rot);
        b.Asleep = true;
        world.StructureDirty.Add(b.Id);
        world.CargoChanged = true;
        world.Events.Add($"construct {c.Id}: the {c.DefOf(part).Name} caught construct {b.Id} ({b.Mass:0} kg)");
    }

    /// <summary>Server: <paramref name="b"/> rides no longer: normal physics again, at the velocity its carrier gave it there.</summary>
    public static void Release(ConstructWorld world, Construct b)
    {
        if (b.CarriedBy == 0)
            return;
        if (world.Get(b.CarriedBy) is { } c)
        {
            var at = b.WorldCom;
            b.Vel = c.PointVel(at) + c.SegPointVel(b.CarrySeg, at);
            b.AngVel = c.AngVel;
            b.KeepSpeed(); // (a ship's speed in orbit is far past the physics' limit for a free body: it keeps it, Construct.SpeedKept)
            world.Events.Add($"construct {c.Id}: let construct {b.Id} go");
            if (c.SpaceShip != 0)
                (b.LooseFrom, b.LooseClear) = (c.Id, 0); // (a ship in space: it may lie into its cradle, clear of it before they meet, ConstructPhysics.LooseFromCarrier)
        }
        b.CarriedBy = 0;
        b.CarryTag = 0;
        b.BreachSealed = false;
        b.Wake();
        world.StructureDirty.Add(b.Id);
        world.CargoChanged = true;
    }

    /// <summary>A carried body's pose from its carrier's (the server every tick; a client every frame from the blended poses).</summary>
    public static void Follow(Construct carrier, Construct b)
    {
        var seg = b.CarrySeg <= carrier.JointCount ? b.CarrySeg : 0;
        carrier.WorldFrame(seg, out var q, out var t);
        b.Pos = t + Vector3.Transform(b.CarryPos, q);
        b.Rot = Quaternion.Normalize(q * b.CarryRot);
        var at = b.WorldCom;
        b.Vel = carrier.PointVel(at) + carrier.SegPointVel(seg, at);
        b.AngVel = carrier.AngVel;
        // (the host draws a body between its last two poses: the carried one's last pose is where the carrier's last pose
        // held it, so it is drawn on its cradle however fast the carrier went; a ship posed out of the bubble has the same
        // two poses, and its cargo then has too)
        var back = carrier.PrevRot * Quaternion.Conjugate(carrier.Rot);
        b.PrevPos = carrier.PrevPos + Vector3.Transform(b.Pos - carrier.Pos, back);
        b.PrevRot = Quaternion.Normalize(back * b.Rot);
    }

    /// <summary>Client, every frame after the poses are blended: every carried body drawn where its carrier holds it.</summary>
    public static void FollowAll(ConstructWorld world)
    {
        foreach (var b in world.Bodies)
            if (b.CarriedBy != 0 && world.Get(b.CarriedBy) is { } c && c.CarriedBy == 0)
                Follow(c, b);
    }

    /// <summary>
    /// Host, after the space step has posed the ships out of the bubble (GameSpaceLaunch.cs, which runs after the constructs'
    /// step): what they carry follows them again, or it would be drawn a tick behind and shake against its cradle. Allocates nothing.
    /// </summary>
    public static void FollowPosed(ConstructWorld world)
    {
        foreach (var b in world.Bodies)
            if (b.CarriedBy != 0 && world.Get(b.CarriedBy) is { SpaceShip: not 0, CarriedBy: 0 } c)
                Follow(c, b);
    }

    /// <summary>
    /// Server, every tick after the physics: carried bodies follow (or are let go when their volume unfroze, broke or
    /// went); ten times a second (and at once after a volume changes state) what has entered a frozen volume is caught and
    /// what has left one is let go; the carriers' masses follow. Allocates nothing.
    /// </summary>
    public static void Step(ConstructWorld world)
    {
        var bodies = world.Bodies;
        for (var i = 0; i < bodies.Count; i++)
        {
            var b = bodies[i];
            if (b.CarriedBy == 0)
                continue;
            var c = world.Get(b.CarriedBy);
            var part = c == null || c.CarriedBy != 0 ? -1 : VolumeOf(c, b);
            if (part < 0 && c != null && c.CarriedBy == 0 && ConstructBreach.Holds(b))
            {
                Follow(c, b); // (gripped on its hull by its own grapples, no volume of the carrier's: ConstructBreach.cs)
                b.Asleep = true;
                b.SleepTicks = 0;
                continue;
            }
            if (c == null || part < 0 || !IsFrozen(c.Parts[part]))
            {
                ConstructCarrier.LetGo(world, b); // (a hangar bay's signal launches: out along its front)
                continue;
            }
            b.CarrySeg = c.Parts[part].Seg;
            Follow(c, b);
            b.Asleep = true;
            b.SleepTicks = 0;
        }
        if (++world.CargoTicks < ScanEvery && !world.CargoScanNow)
        {
            if (world.CargoChanged)
                Refresh(world);
            return;
        }
        world.CargoTicks = 0;
        world.CargoScanNow = false;
        Scan(world);
        Refresh(world);
        Feed(world);
    }

    /// <summary>One chute's load from a bin of the docked body into a bin of the construct that holds it.</summary>
    private static void Unload(ConstructWorld world, Construct c, Construct b)
    {
        for (var from = 0; from < b.PartCount; from++)
        {
            if (!b.Parts[from].D.IsBin || b.Parts[from].Broken || world.StoreOf(b, from) is not { Amount: > 0 })
                continue;
            for (var to = 0; to < c.PartCount; to++)
                if (c.Parts[to].D.IsBin && !c.Parts[to].Broken && ConstructRoutes.ChuteMove(world, b, from, c, to))
                    return;
        }
    }

    /// <summary>Ten times a second: what a dock with a supply holds is charged and refuelled from the construct it is docked to (their batteries and tanks).</summary>
    private static void Feed(ConstructWorld world)
    {
        var dt = ScanEvery * World.TickDt;
        var bodies = world.Bodies;
        for (var i = 0; i < bodies.Count; i++)
        {
            var b = bodies[i];
            if (b.CarriedBy == 0 || world.Get(b.CarriedBy) is not { } c || VolumeOf(c, b) is not (var part and >= 0))
                continue;
            var d = c.Parts[part].D;
            if (d.DockCharge > 0 && ConstructPower.On(c, part))
            {
                var kj = MathF.Min(d.DockCharge * dt, MathF.Min(c.Charge, b.ChargeCapacity - b.Charge));
                if (kj > 0)
                {
                    c.Charge -= kj;
                    b.Charge += kj;
                }
            }
            if (d.DockFuel > 0)
            {
                var l = MathF.Min(d.DockFuel * dt, MathF.Min(c.Fuel, b.FuelCapacity() - b.Fuel));
                if (l > 0)
                {
                    c.Fuel -= l;
                    b.Fuel += l;
                }
            }
            if (d.DockChute)
                Unload(world, c, b);
        }
    }

    private static void Scan(ConstructWorld world)
    {
        var bodies = world.Bodies;
        // What left its box (a volume made smaller) goes.
        for (var i = 0; i < bodies.Count; i++)
        {
            var b = bodies[i];
            if (b.CarriedBy != 0 && world.Get(b.CarriedBy) is { } c && VolumeOf(c, b) is var v and >= 0 && !Inside(c, v, b.WorldCom, LeaveMargin))
                Release(world, b);
        }
        // Each carrier's count, in one walk (a walk of every body for each body with logic cost 2-3 ms a tick in a world of 2,000).
        var scan = ++_stamp;
        foreach (var b in bodies)
            if (b.CarriedBy != 0 && world.Get(b.CarriedBy) is { } carrier)
            {
                if (carrier.CargoStamp != scan)
                    (carrier.CargoStamp, carrier.CarriedNow) = (scan, 0);
                carrier.CarriedNow++;
            }
        for (var ci = 0; ci < bodies.Count; ci++)
        {
            var c = bodies[ci];
            if (c.CarriedBy != 0 || !c.HasLogic)
                continue; // (no cargo in cargo; a volume is a logic part: thousands of bodies without logic cost a test each)
            var carried = c.CargoStamp == scan ? c.CarriedNow : 0;
            for (var part = 0; part < c.PartCount; part++)
            {
                ref var p = ref c.Parts[part];
                if (!IsVolume(p.D))
                    continue;
                var frozen = IsFrozen(p);
                var fresh = frozen && (p.State & 4) == 0; // (just frozen: everything inside is caught, moving or not)
                p.State = (byte)(frozen ? p.State | 4 : p.State & ~4);
                if (!frozen)
                    continue;
                Box(c, part, out var centre, out var half);
                c.WorldFrame(p.Seg, out var q, out var t);
                var world0 = t + Vector3.Transform(centre, q);
                var reach0 = half.Length();
                var one = OneCraft(p.D);
                if (one && carried > 0 && DockTaken(world, c, part, null))
                    continue; // (a clamp or a lock that holds a craft takes no second one: two docked ships stood in each other)
                var near = world.Near(world0, reach0, _near); // (the broadphase: what may be inside)
                for (var bi = 0; bi < near.Count; bi++)
                {
                    if (carried >= MaxPerConstruct)
                        break;
                    var b = near[bi];
                    if (!Catchable(world, c, b, p.D))
                        continue;
                    var reach = reach0 + b.Radius;
                    if (Vector3.DistanceSquared(b.WorldCom, world0) > reach * reach)
                        continue;
                    if (!fresh && !b.Asleep && (b.Vel - c.PointVel(b.WorldCom)).LengthSquared() > p.D.DockSettle * p.D.DockSettle)
                        continue; // (still falling in, or driving through: caught once it settles)
                    if (MostlyInside(c, part, b) && (p.D.DockPull <= 0 || fresh || ConstructCarrier.Snapped(c, part, b)))
                    {
                        Catch(world, c, part, b);
                        carried = CarriedCount(world, c);
                        if (one)
                            break;
                    }
                }
            }
        }
    }

    private static int CarriedCount(ConstructWorld world, Construct c)
    {
        var n = 0;
        foreach (var b in world.Bodies)
            if (b.CarriedBy == c.Id)
                n++;
        return n;
    }

    private static readonly List<Construct> _near = new(256), _carried = new(64);
    private static int _stamp;

    /// <summary>Every carrier's cargo list (its mass and where it sits, body frame); a carrier whose list changed rebuilds its mass.</summary>
    private static void Refresh(ConstructWorld world)
    {
        world.CargoChanged = false;
        var bodies = world.Bodies;
        // The carried bodies once (in list order), so each carrier walks only them, not every body.
        // Each carrier is stamped (in a volume, or gripped by a craft's own grapples), so a body that carried nothing and
        // carries nothing now costs a test (walking the carried list for every body with logic cost 0.4 ms a tick in a world of 2,000).
        _carried.Clear();
        _stamp++;
        foreach (var b in bodies)
            if (b.CarriedBy != 0)
            {
                _carried.Add(b);
                if (world.Get(b.CarriedBy) is { } carrier)
                    carrier.CargoStamp = _stamp;
            }
        foreach (var c in bodies)
        {
            if (c.CargoCount == 0 && c.CargoStamp != _stamp)
                continue; // (carries nothing, and didn't: nothing to refresh)
            var n = 0;
            var mass = 0f;
            var changed = false;
            foreach (var b in _carried)
            {
                if (b.CarriedBy != c.Id || n >= MaxPerConstruct)
                    continue;
                if (b.Dirty)
                    b.Rebuild();
                var rel = Quaternion.Conjugate(c.Rot) * b.Rot;
                var m = Matrix4x4.CreateFromQuaternion(rel);
                var h = (b.LocalMax - b.LocalMin) * 0.5f;
                var half = new Vector3(
                    MathF.Abs(m.M11) * h.X + MathF.Abs(m.M21) * h.Y + MathF.Abs(m.M31) * h.Z,
                    MathF.Abs(m.M12) * h.X + MathF.Abs(m.M22) * h.Y + MathF.Abs(m.M32) * h.Z,
                    MathF.Abs(m.M13) * h.X + MathF.Abs(m.M23) * h.Y + MathF.Abs(m.M33) * h.Z);
                var entry = new CCargoMass(b.Mass, c.ToLocal(b.WorldCom), half);
                if (n == c.Cargo.Length)
                    Array.Resize(ref c.Cargo, Math.Min(MaxPerConstruct, Math.Max(4, n * 2))); // (only when it carries more than ever before: never shrinks)
                if (n >= c.CargoCount || MathF.Abs(c.Cargo[n].Mass - entry.Mass) > 0.01f || Vector3.DistanceSquared(c.Cargo[n].Centre, entry.Centre) > 1e-4f)
                    changed = true;
                c.Cargo[n++] = entry;
                mass += entry.Mass;
            }
            if (n != c.CargoCount)
                changed = true;
            c.CargoCount = n;
            c.CargoMass = mass;
            if (changed)
                c.Dirty = true; // (its mass, centre of mass and inertia are rebuilt with the cargo in)
        }
    }

    // ---- The volume's box handles (the configure tool; Program.SandboxCargo.cs) ----------------------------------------

    /// <summary>The construct grid a volume's faces snap to (metres).</summary>
    public const float Snap = 0.1f;

    public static float SnapTo(float v) => MathF.Round(v / Snap) * Snap;

    /// <summary>A point in the world in a volume part's own frame (the frame its size and centre are in).</summary>
    public static Vector3 ToRest(Construct c, int part, Vector3 world)
    {
        c.WorldFrame(c.Parts[part].Seg, out var q, out var t);
        return Vector3.Transform(world - t, Quaternion.Conjugate(q));
    }

    public static Vector3 ToPart(Construct c, int part, Vector3 world)
    {
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        var rest = Vector3.Transform(world - t, Quaternion.Conjugate(q));
        return Vector3.Transform(rest - p.Pos, Quaternion.Conjugate(Rot24.Quat(p.Rot)));
    }

    /// <summary>A point in a volume part's own frame in the world.</summary>
    public static Vector3 FromPart(Construct c, int part, Vector3 local)
    {
        ref var p = ref c.Parts[part];
        c.WorldFrame(p.Seg, out var q, out var t);
        return t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, local), q);
    }

    /// <summary>Face <paramref name="face"/> (0..5: +x -x +y -y +z -z, the part's frame) of a box: its centre, in the part's frame.</summary>
    public static Vector3 FaceAt(Vector3 size, Vector3 at, int face)
    {
        var axis = face >> 1;
        var f = at;
        f[axis] += ((face & 1) == 0 ? 0.5f : -0.5f) * size[axis];
        return f;
    }

    /// <summary>
    /// A face handle dragged: face <paramref name="face"/> moves along its axis to where that axis passes nearest the
    /// look ray (part frame), snapped to <see cref="Snap"/>; the opposite face stays. The new size and centre, held inside
    /// <see cref="MinSide"/> .. <paramref name="maxSide"/>.
    /// </summary>
    public static void DragFace(Vector3 size0, Vector3 at0, int face, Vector3 rayFrom, Vector3 rayDir, out Vector3 size, out Vector3 at, float maxSide = MaxSide)
    {
        size = size0;
        at = at0;
        var axis = face >> 1;
        var sign = (face & 1) == 0 ? 1f : -1f;
        var u = Vector3.Zero;
        u[axis] = 1;
        var p0 = FaceAt(size0, at0, face);
        // The point on the axis line p0 + u s nearest the ray rayFrom + rayDir t.
        var d = rayDir.LengthSquared() > 1e-8f ? Vector3.Normalize(rayDir) : u;
        var w0 = p0 - rayFrom;
        var b = Vector3.Dot(u, d);
        var den = 1 - b * b;
        var s = den < 1e-4f ? 0 : (b * Vector3.Dot(d, w0) - Vector3.Dot(u, w0)) / den;
        var moved = SnapTo(p0[axis] + s);
        var keep = at0[axis] - sign * size0[axis] * 0.5f; // (the opposite face)
        var len = Math.Clamp((moved - keep) * sign, MinSide, maxSide);
        size[axis] = len;
        at[axis] = keep + sign * len * 0.5f;
    }

    /// <summary>
    /// A box dragged out from corner <paramref name="a"/> to <paramref name="b"/> (both on the construct, part frame): it
    /// spans them across x and z (snapped), and rises <paramref name="height"/> from the lower of the two.
    /// </summary>
    public static void DragOut(Vector3 a, Vector3 b, float height, out Vector3 size, out Vector3 at, float maxSide = MaxSide)
    {
        float x0 = SnapTo(MathF.Min(a.X, b.X)), x1 = SnapTo(MathF.Max(a.X, b.X)), z0 = SnapTo(MathF.Min(a.Z, b.Z)), z1 = SnapTo(MathF.Max(a.Z, b.Z));
        var y0 = SnapTo(MathF.Min(a.Y, b.Y));
        size = new Vector3(Math.Clamp(x1 - x0, MinSide, maxSide), Math.Clamp(SnapTo(height), MinSide, maxSide), Math.Clamp(z1 - z0, MinSide, maxSide));
        at = new Vector3(x0 + size.X * 0.5f, y0 + size.Y * 0.5f, z0 + size.Z * 0.5f);
    }

    /// <summary>The config slots of a volume's six box settings (size x y z, centre x y z), or false when the part lacks one.</summary>
    public static bool BoxSlots(ConstructPartDef d, Span<byte> slots)
    {
        ReadOnlySpan<CfgKey> keys = [CfgKey.SizeX, CfgKey.SizeY, CfgKey.SizeZ, CfgKey.AtX, CfgKey.AtY, CfgKey.AtZ];
        for (var k = 0; k < keys.Length; k++)
        {
            var s = d.CfgSlot[(int)keys[k]];
            if (s < 0)
                return false;
            slots[k] = (byte)s;
        }
        return true;
    }

    // ---- Blueprints: the cargo a blueprint is built carrying ---------------------------------------------------------

    /// <summary>One loose part a blueprint carries: its kind, its origin in the construct's frame and its Rot24 turn there.</summary>
    public readonly record struct CargoSpec(string Part, Vector3 At, byte Turn);

    /// <summary>A blueprint's <c>"cargo"</c> list: <c>[{ "part": "Crate", "at": [x, y, z], "turn": 0 }]</c>.</summary>
    public static CargoSpec ParseSpec(JsonElement e, string file, int k)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new ConstructPartException($"{file}: cargo[{k}] is {{\"part\", \"at\", \"turn\"}}");
        string part = "";
        var at = Vector3.Zero;
        byte turn = 0;
        foreach (var f in e.EnumerateObject())
            switch (f.Name)
            {
                case "part": part = f.Value.GetString() ?? ""; break;
                case "at":
                    if (f.Value.ValueKind != JsonValueKind.Array || f.Value.GetArrayLength() != 3)
                        throw new ConstructPartException($"{file}: cargo[{k}].at is [x, y, z]");
                    at = new Vector3(f.Value[0].GetSingle(), f.Value[1].GetSingle(), f.Value[2].GetSingle());
                    break;
                case "turn":
                    var tn = f.Value.GetInt32();
                    if (tn < 0 || tn >= Rot24.Count)
                        throw new ConstructPartException($"{file}: cargo[{k}].turn is 0 to {Rot24.Count - 1}");
                    turn = (byte)tn;
                    break;
                default:
                    throw new ConstructPartException($"{file}: cargo[{k}]: unknown key \"{f.Name}\" (part, at, turn)");
            }
        if (ConstructParts.Find(part) == null)
            throw new ConstructPartException($"{file}: cargo[{k}]: no part named \"{part}\"");
        if (!float.IsFinite(at.X + at.Y + at.Z) || at.Length() > 30)
            throw new ConstructPartException($"{file}: cargo[{k}].at is more than 30 m out");
        return new CargoSpec(part, at, turn);
    }

    /// <summary>
    /// A blueprint's cargo, built: each one a loose part at its place on construct <paramref name="c"/>, caught by the
    /// frozen volume it is in (a volume a blueprint step sets to start frozen). Null, or why not (the caller removes the lot).
    /// </summary>
    public static string? BuildCargo(ConstructWorld world, Construct c, IReadOnlyList<CargoSpec> cargo, List<Construct> made)
    {
        if (cargo.Count == 0)
            return null;
        c.Rebuild();
        for (var i = 0; i < c.PartCount; i++)
            if (IsVolume(c.Parts[i].D))
                c.Parts[i].Out = c.Parts[i].OutNext = (c.Parts[i].State & 1) != 0 ? 1 : 0; // (its state now, before the first logic step)
        for (var k = 0; k < cargo.Count; k++)
        {
            var spec = cargo[k];
            var def = ConstructParts.Need(spec.Part);
            var rot = Quaternion.Normalize(c.Rot * Rot24.Quat(spec.Turn));
            if (ConstructBuild.PlaceNew(world, def, new FreePlacement { Pos = c.ToWorld(spec.At), Rot = rot }) is not { } b)
                return $"cargo[{k}]: the world is full";
            made.Add(b);
            b.Rebuild();
            var vol = -1;
            for (var i = 0; i < c.PartCount && vol < 0; i++)
                if (IsVolume(c.Parts[i].D) && IsFrozen(c.Parts[i]) && MostlyInside(c, i, b))
                    vol = i;
            if (vol < 0)
                return $"cargo[{k}]: the {def.Name} isn't inside a cargo volume that starts frozen";
            Catch(world, c, vol, b);
        }
        Refresh(world);
        c.Rebuild();
        return null;
    }

    /// <summary>A craft a blueprint carries: another blueprint, built with its origin at <c>At</c> (the carrier's frame), turned by
    /// <c>Turn</c> (Rot24), held by the dock it is in.</summary>
    public readonly record struct CarrySpec(string Blueprint, Vector3 At, byte Turn);

    /// <summary>A blueprint's <c>"carry"</c> list: <c>[{ "blueprint": "Shuttle", "at": [x, y, z], "turn": 0 }]</c>.</summary>
    public static CarrySpec ParseCarry(JsonElement e, string file, int k, string key = "carry")
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new ConstructPartException($"{file}: {key}[{k}] is {{\"blueprint\", \"at\", \"turn\"}}");
        string name = "";
        var at = Vector3.Zero;
        byte turn = 0;
        foreach (var f in e.EnumerateObject())
            switch (f.Name)
            {
                case "blueprint": name = f.Value.GetString() ?? ""; break;
                case "at":
                    if (f.Value.ValueKind != JsonValueKind.Array || f.Value.GetArrayLength() != 3)
                        throw new ConstructPartException($"{file}: {key}[{k}].at is [x, y, z]");
                    at = new Vector3(f.Value[0].GetSingle(), f.Value[1].GetSingle(), f.Value[2].GetSingle());
                    break;
                case "turn":
                    var tn = f.Value.GetInt32();
                    if (tn < 0 || tn >= Rot24.Count)
                        throw new ConstructPartException($"{file}: {key}[{k}].turn is 0 to {Rot24.Count - 1}");
                    turn = (byte)tn;
                    break;
                default:
                    throw new ConstructPartException($"{file}: {key}[{k}]: unknown key \"{f.Name}\" (blueprint, at, turn)");
            }
        if (name.Length == 0)
            throw new ConstructPartException($"{file}: {key}[{k}] names no blueprint");
        if (!float.IsFinite(at.X + at.Y + at.Z) || at.Length() > 200)
            throw new ConstructPartException($"{file}: {key}[{k}].at is more than 200 m out");
        return new CarrySpec(name, at, turn);
    }

    /// <summary>
    /// A blueprint's carried craft, built: each one its blueprint at its place on construct <paramref name="c"/>, held by the dock
    /// (a docking clamp a blueprint step sets to start holding) whose box its centre of mass is in. Null, or why not (the caller
    /// removes the lot). A blueprint never carries itself. <paramref name="rebuilt"/>: <paramref name="c"/> was rebuilt last, and isn't again unless dirty.
    /// </summary>
    public static string? BuildCarry(ConstructWorld world, Construct c, IReadOnlyList<CarrySpec> carry, List<Construct> made, bool rebuilt = false)
    {
        if (!rebuilt || c.Dirty)
            c.Rebuild(); // (rebuilt: the caller's rebuild came last, so another finds nothing new: 1.4 ms on a Zero Day)
        for (var i = 0; i < c.PartCount; i++)
            if (IsVolume(c.Parts[i].D))
                c.Parts[i].Out = c.Parts[i].OutNext = (c.Parts[i].State & 1) != 0 ? 1 : 0; // (its state now, before the first logic step)
        for (var k = 0; k < carry.Count; k++)
        {
            var spec = carry[k];
            if (ConstructBuild.FindCarried(spec.Blueprint) is not { } sub || sub.Carry.Count > 0)
                return $"carry[{k}]: no blueprint \"{spec.Blueprint}\" (or it carries craft of its own)";
            var rot = Quaternion.Normalize(c.Rot * Rot24.Quat(spec.Turn));
            if (ConstructBuild.Build(world, sub, c.ToWorld(spec.At), rot, out var why) is not { } b)
                return $"carry[{k}]: {spec.Blueprint}: {why}";
            made.Add(b);
            b.Owner = c.Owner;
            b.NpcFaction = c.NpcFaction;
            b.Rebuild();
            var vol = -1;
            for (var i = 0; i < c.PartCount && vol < 0; i++)
                if (IsVolume(c.Parts[i].D) && c.Parts[i].D.IsDock && IsFrozen(c.Parts[i]) && MostlyInside(c, i, b))
                    vol = i;
            if (vol < 0)
                return $"carry[{k}]: the {spec.Blueprint} isn't in a dock that starts holding";
            Catch(world, c, vol, b);
        }
        Refresh(world);
        c.Rebuild();
        return null;
    }

    /// <summary>Construct <paramref name="c"/>'s cargo as a blueprint's <c>"cargo"</c> list (the loose single parts it carries; null: none).</summary>
    public static string? ToJson(ConstructWorld world, Construct c)
    {
        var sb = new StringBuilder();
        foreach (var b in world.Bodies)
        {
            if (b.CarriedBy != c.Id || b.PartCount != 1)
                continue;
            var at = c.ToLocal(b.Pos);
            // (the part's whole turn in the construct's frame: its body's turn there, then its own in the body)
            var rel = Quaternion.Normalize(Quaternion.Conjugate(c.Rot) * b.Rot * Rot24.Quat(b.Parts[0].Rot));
            var turn = Rot24.Nearest(rel, out _);
            at = c.ToLocal(b.ToWorld(b.Parts[0].Pos));
            sb.Append(sb.Length == 0 ? "[" : ", ");
            sb.Append(CultureInfo.InvariantCulture, $"{{ \"part\": \"{b.DefOf(0).Name}\", \"at\": [{at.X:0.###}, {at.Y:0.###}, {at.Z:0.###}], \"turn\": {turn} }}");
        }
        return sb.Length == 0 ? null : sb.Append(']').ToString();
    }
}

/// <summary>The world's side of cargo volumes (ConstructCargo.cs).</summary>
public sealed partial class ConstructWorld
{
    internal int CargoTicks;
    internal int BreachTicks; // (ConstructBreach.Step's count to its next look: one a world, as two worlds may tick in turn)
    public uint CarrierClock; // server: ticks, for what a dock or arrestor leaves alone a while (ConstructCarrier.cs)
    /// <summary>A volume changed state (frozen or not): the cargo step looks at once rather than at its next 10 Hz look.</summary>
    public bool CargoScanNow;
    internal bool CargoChanged;
}
