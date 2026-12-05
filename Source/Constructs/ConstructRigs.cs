using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>What a rig piece of the ore extraction kit is (brief G, "Dragline, shovel and grab"; the part file's <c>"rig"</c> block).</summary>
public enum RigKind : byte
{
    None,
    Lead, // a Sheave or a Fairlead: a drum's rope runs over it (its "at"), so the rope hangs from there
    Drum, // a Hoist Drum: a winch hitch (a hook) whose rope leaves by its "out" face, over the lead it faces
    Rope, // a Wire Rope: a fixed pendant (a hook with a chain), drawn as rope, over the lead it faces
    Grab, // a Grab Head: an eye whose output shuts and opens its grab's hinges, a step each time it is set down
    Shoe, // a Walking Shoe: steps its body along while its input is wired (a dragline walks)
    Skip, // a Skip (terrain brief K5): a door scoop with an eye for a drum's rope; it tips into a store beside it at the top of its wind
    Cage, // a Cage: an eye for a drum's rope on a car a person rides in a shaft
    Guide, // a Shaft Guide: rails along its y that a Skip or a Cage hanging beside it rides, so it doesn't swing (ConstructShaft.cs)
}

/// <summary>A rig piece's numbers (<see cref="ConstructPartDef.Rig"/>; docs/sandbox/constructs/gathering-and-salvage.md "Rigs").</summary>
public sealed class RigDef
{
    public RigKind Kind;
    public Vector3 At; // a lead's rope point, the middle of its groove (part frame)
    public byte Out = 4; // a drum's or a rope's face its rope leaves by (a direction, 0..5: +z by default)
    public float Radius = 0.25f; // a drum's or a lead's rope radius: how far the rope is from its axle (m), so it turns by the rope run
    public byte Axle = 0; // a drum's or a lead's axle (a direction: +x by default): its "spin" boxes turn about it
    public float Step, Cycle; // a shoe: metres a step, seconds a step (down and up)
    public Vector3 Eye; // a Skip's or a Cage's eye (part frame): where a drum's rope hooks it (the part's HitchAt, an eye on a part that isn't a hitch)

    /// <summary>This one pressed at another size: points mapped by <paramref name="map"/>, lengths by <paramref name="g"/> (Pressed.BuildLike).</summary>
    public RigDef Sized(Func<Vector3, Vector3> map, float g)
    {
        var r = (RigDef)MemberwiseClone();
        r.At = map(At);
        r.Eye = map(Eye);
        r.Radius = Radius * g;
        r.Step = Step * g;
        r.Cycle = Cycle * MathF.Sqrt(MathF.Max(g, 0.01f)); // (a bigger shoe steps further and a little slower)
        return r;
    }
}

public sealed partial class ConstructPartDef
{
    /// <summary>"rig": a dragline's, a shovel's or a grab's piece (<see cref="ConstructRigs"/>); null for every other part.</summary>
    public RigDef? Rig;

    /// <summary>Does this part couple by a hitch: a hitch part, or a Skip or a Cage (an eye on a scoop or a car, terrain brief K5)?</summary>
    public bool Couples => Role == PartRole.Hitch || Rig is { Kind: RigKind.Skip or RigKind.Cage };
}

/// <summary>A drum's or a rope's lead on its body: the rope hangs from the lead's point, not the drum's (rebuilt with the body).</summary>
public struct CRopeLead
{
    public ushort Hitch, Lead;
}

public sealed partial class Construct
{
    public const int MaxRopeLeads = 16, MaxShoes = 16, MaxGuides = 128;
    public ushort[]? Guides; // Shaft Guides on this body (ConstructShaft.cs), made the first time a body has one
    public int GuideCount;
    public bool ShaftRider; // a Skip or a Cage on this body: it rides the guides of a shaft it hangs in
    public ShaftGuideHold GuideHold; // server: the guide a rider rides (ConstructShaft.Step)
    public CRopeLead[]? RopeLeads; // (made the first time a body has one)
    public int RopeLeadCount;
    public ushort[]? Shoes;
    public int ShoeCount;
    public float ShoeClock; // server: 0 to 1 through a step (0 to 0.5: the shoes down and pushing, the tub lifted; then the shoes swing forward)
    public sbyte ShoeWay; // server: the way the step under way goes (1 forward, -1 back, 0 standing)

    /// <summary>Finds every rope's lead and the walking shoes (from the segments' rebuild; no allocation after a body's first).</summary>
    private void RebuildRigs()
    {
        RopeLeadCount = 0;
        ShoeCount = 0;
        GuideCount = 0;
        ShaftRider = false;
        var any = false;
        for (var i = 0; i < PartCount; i++)
            if (Parts[i].D.Rig != null)
            {
                any = true;
                break;
            }
        if (!any)
            return;
        for (var i = 0; i < PartCount; i++)
        {
            var d = Parts[i].D;
            if (d.Rig is not { } r)
                continue;
            if (r.Kind is RigKind.Skip or RigKind.Cage)
                ShaftRider = true;
            else if (r.Kind == RigKind.Guide)
            {
                if (GuideCount == MaxGuides)
                {
                    Console.WriteLine($"[shaft] {Id}: more than {MaxGuides} Shaft Guides on one body: part {i} and on aren't ridden (press longer guides)");
                    continue;
                }
                Guides ??= new ushort[MaxGuides];
                Guides[GuideCount++] = (ushort)i;
            }
            else if (r.Kind == RigKind.Shoe && ShoeCount < MaxShoes)
            {
                Shoes ??= new ushort[MaxShoes];
                Shoes[ShoeCount++] = (ushort)i;
            }
            else if (r.Kind is RigKind.Drum or RigKind.Rope && RopeLeadCount < MaxRopeLeads && ConstructRigs.LeadFor(this, i) is var lead and >= 0)
            {
                RopeLeads ??= new CRopeLead[MaxRopeLeads];
                RopeLeads[RopeLeadCount++] = new CRopeLead { Hitch = (ushort)i, Lead = (ushort)lead };
            }
        }
    }

    /// <summary>The lead a drum's or a rope's rope runs over, or -1.</summary>
    public int LeadOf(int hitch)
    {
        for (var k = 0; k < RopeLeadCount; k++)
            if (RopeLeads![k].Hitch == hitch)
                return RopeLeads[k].Lead;
        return -1;
    }

    /// <summary>The drum or rope whose rope runs over this lead, or -1.</summary>
    public int RopeOver(int lead)
    {
        for (var k = 0; k < RopeLeadCount; k++)
            if (RopeLeads![k].Lead == lead)
                return RopeLeads[k].Hitch;
        return -1;
    }
}

/// <summary>
/// The dragline, shovel and grab rigs (ore extraction kit, brief G, Sean 2026-12-01; design page "Big scoops"; docs/sandbox/constructs/
/// gathering-and-salvage.md "Rigs"). Every rig is a blueprint of pieces, each a loose part the press makes at any size:
///   Hoist Drum   a winch on its own body: its rope leaves by its "out" face and runs over the nearest Sheave or Fairlead within 60
///                degrees of that face, and from there to the hook's eye (a bucket's bail, a grab's head), which it reels in and pays
///                out as its wire says. Its pull goes as its across squared, its rope as its across.
///   Wire Rope    a fixed pendant: a hook on a rope of its pressed length, over the lead it faces as a drum's is (a grab hung off a crane).
///   Sheave, Fairlead  the leads: a rope hangs from their groove. A sheave turns with the rope through it; a fairlead swings to face it.
///   Grab Head    an eye with an output: wire it to the two motor hinges its Clamshell Halves hang on (mirrored, so 1 shuts both). Each
///                time it is set down (its rope slack, its body still) it changes over: set down open, it shuts as it is lifted; set down
///                shut (over a hopper), it opens and empties. A wire into it held high keeps it open.
///   Walking Shoe a dragline's foot: while its input is wired (1 forward, -1 back) and it has power, every shoe on the body steps
///                together: down and pushing, carrying most of the body's weight off its Tub, for half a step, then up and forward.
/// Lattice Boom, Dipper Stick, Tub and the crowd piston are structure; buckets are the Bucket die's (brief B).
/// </summary>
public static class ConstructRigs
{
    /// <summary>How far off a drum's out face a lead may stand (cosine of 60 degrees: a rope may climb steeply to a boom's foot).</summary>
    public const float LeadCos = 0.5f;

    /// <summary>A shoe's grip on the ground (a share of the weight it carries, as horizontal push).</summary>
    public const float ShoeGrip = 0.6f;

    public const byte GrabShut = 0x40, GrabRested = 0x80; // a Grab Head's State bits: shut, and it was resting last tick

    internal static RigDef Parse(ConstructPartDef d, JsonElement b, string file)
    {
        if (b.ValueKind != JsonValueKind.Object)
            throw new ConstructPartException($"{file}: \"rig\" is an object");
        ConstructParts.Known(b, ["kind", "at", "out", "radius", "axle", "step", "cycle", "eye"], $"{file}, rig");
        var r = new RigDef
        {
            Kind = ConstructParts.Str(ConstructParts.Opt(b, "kind") ?? throw new ConstructPartException($"{file}: rig.kind is missing"), file, "rig.kind") switch
            {
                "lead" => RigKind.Lead, "drum" => RigKind.Drum, "rope" => RigKind.Rope, "grab" => RigKind.Grab, "shoe" => RigKind.Shoe,
                "skip" => RigKind.Skip, "cage" => RigKind.Cage, "guide" => RigKind.Guide,
                _ => throw new ConstructPartException($"{file}: rig.kind is \"lead\", \"drum\", \"rope\", \"grab\", \"shoe\", \"skip\", \"cage\" or \"guide\""),
            },
        };
        if (ConstructParts.Opt(b, "at") is { } at)
            r.At = ConstructParts.Vec(at, file, "rig.at");
        if (ConstructParts.Opt(b, "out") is { } o)
            r.Out = ConstructParts.DirOf(ConstructParts.Str(o, file, "rig.out"), file, "rig.out");
        if (ConstructParts.Opt(b, "axle") is { } ax)
            r.Axle = ConstructParts.DirOf(ConstructParts.Str(ax, file, "rig.axle"), file, "rig.axle");
        if (ConstructParts.Opt(b, "radius") is { } rad)
        {
            r.Radius = ConstructParts.Num(rad, file, "rig.radius");
            ConstructParts.Range(r.Radius, 0.02f, 20, file, "rig.radius");
        }
        if (r.Kind is RigKind.Skip or RigKind.Cage)
            r.Eye = ConstructParts.Vec(ConstructParts.Opt(b, "eye") ?? throw new ConstructPartException($"{file}: a skip's or a cage's rig names its \"eye\""), file, "rig.eye");
        else if (ConstructParts.Opt(b, "eye") != null)
            throw new ConstructPartException($"{file}: only a skip or a cage has an \"eye\"");
        if (r.Kind == RigKind.Shoe)
        {
            r.Step = ConstructParts.Num(ConstructParts.Opt(b, "step") ?? throw new ConstructPartException($"{file}: a shoe's rig names its \"step\" (m)"), file, "rig.step");
            r.Cycle = ConstructParts.Num(ConstructParts.Opt(b, "cycle") ?? throw new ConstructPartException($"{file}: a shoe's rig names its \"cycle\" (s)"), file, "rig.cycle");
            ConstructParts.Range(r.Step, 0.05f, 20, file, "rig.step");
            ConstructParts.Range(r.Cycle, 1, 600, file, "rig.cycle");
        }
        return r;
    }

    /// <summary>The rig block's rules against the part's role (after the role's own block is read).</summary>
    internal static void Check(ConstructPartDef d, string file)
    {
        if (d.Rig is not { } r)
            return;
        switch (r.Kind)
        {
            case RigKind.Drum when d.Role != PartRole.Hitch || d.Hitch != HitchKind.Hook || !d.IsWinch:
                throw new ConstructPartException($"{file}: a drum's rig is on a hook hitch with a \"winch\"");
            case RigKind.Rope when d.Role != PartRole.Hitch || d.Hitch != HitchKind.Hook || d.IsWinch:
                throw new ConstructPartException($"{file}: a rope's rig is on a hook hitch with a chain and no winch");
            case RigKind.Grab when d.Role != PartRole.Hitch || d.Hitch != HitchKind.Eye:
                throw new ConstructPartException($"{file}: a grab's rig is on an eye hitch");
            case RigKind.Lead or RigKind.Shoe or RigKind.Guide or RigKind.Cage when d.Role == PartRole.Hitch:
                throw new ConstructPartException($"{file}: a lead, a shoe, a guide or a cage isn't a hitch (a cage's rig carries its eye)");
            case RigKind.Skip when d.Role != PartRole.Storage || d.Scoop is not { Door: true }:
                throw new ConstructPartException($"{file}: a skip's rig is on a scoop with a door");
        }
        if (r.Kind is RigKind.Skip or RigKind.Cage)
        {
            if (Outside(d, r.Eye))
                throw new ConstructPartException($"{file}: rig.eye is outside the part");
            d.Hitch = HitchKind.Eye; // (an eye on a part that isn't a hitch: a drum's hook couples to it, ConstructLinks)
            d.HitchAt = r.Eye;
        }
        if (r.Kind == RigKind.Lead && Outside(d, r.At))
            throw new ConstructPartException($"{file}: rig.at is outside the part");
    }

    private static bool Outside(ConstructPartDef d, Vector3 v) =>
        v.X < d.BoundsMin.X - 0.01f || v.Y < d.BoundsMin.Y - 0.01f || v.Z < d.BoundsMin.Z - 0.01f
        || v.X > d.BoundsMax.X + 0.01f || v.Y > d.BoundsMax.Y + 0.01f || v.Z > d.BoundsMax.Z + 0.01f;

    /// <summary>
    /// The lead a drum's or a rope's rope runs over: the nearest Sheave or Fairlead on its body that stands within 60 degrees of its out
    /// face and within its rope's length, or -1 (the rope hangs from the drum itself). Read at the body's rebuild, in its rest pose.
    /// </summary>
    internal static int LeadFor(Construct c, int hitch)
    {
        ref var hp = ref c.Parts[hitch];
        var hd = hp.D;
        c.WorldFrame(hp.Seg, out var hq, out var ht);
        var from = ht + Vector3.Transform(hp.Pos, hq);
        var way = Vector3.Transform(Rot24.Apply(hp.Rot, ConstructParts.DirVector(hd.Rig!.Out)), hq);
        var best = -1;
        var bestD = hd.HitchChain + 1;
        for (var i = 0; i < c.PartCount; i++)
        {
            ref var p = ref c.Parts[i];
            if (i == hitch || p.D.Rig is not { Kind: RigKind.Lead } lr)
                continue;
            c.WorldFrame(p.Seg, out var q, out var t);
            var to = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, lr.At), q) - from;
            var dist = to.Length();
            if (dist < 0.05f || dist >= bestD || Vector3.Dot(to / dist, way) < LeadCos)
                continue;
            best = i;
            bestD = dist;
        }
        return best;
    }

    /// <summary>A lead's rope point in the world (its segment as it is now).</summary>
    public static Vector3 LeadPoint(Construct c, int lead)
    {
        ref var p = ref c.Parts[lead];
        c.WorldFrame(p.Seg, out var q, out var t);
        return t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, p.D.Rig!.At), q);
    }

    // ---- The Grab Head --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Server, the logic tick: a Grab Head's output. It changes over once each time it comes to rest set down (its rope slack by more than
    /// 0.2 m, its body still), and a wire into it held high keeps it open. 1: shut (each hinge at its max), -1: open.
    /// </summary>
    internal static float GrabOut(ConstructWorld world, Construct c, int part, ref CPart p, bool tripped)
    {
        var rest = c.Vel.LengthSquared() < 0.09f && Slack(world, c, part);
        if (rest && (p.State & GrabRested) == 0)
            p.State ^= GrabShut; // (set down: it changes over)
        p.State = (byte)(rest ? p.State | GrabRested : p.State & ~GrabRested);
        if (tripped)
            p.State = (byte)(p.State & ~GrabShut);
        return (p.State & GrabShut) != 0 ? 1 : -1;
    }

    /// <summary>Is the rope on this eye slack (or none: a grab on the ground, or held in hand)?</summary>
    private static bool Slack(ConstructWorld world, Construct c, int part)
    {
        var k = world.CouplingOf(c, part);
        if (k < 0)
            return c.Vel.LengthSquared() < 0.0025f && c.Asleep; // (no rope: it rests when it sleeps)
        ref var cp = ref world.Couplings[k];
        if (cp.Length <= 0 || world.Get(cp.BodyA) is not { } a || world.Get(cp.BodyB) is not { } b)
            return false;
        return Vector3.Distance(ConstructWorld.HitchPoint(a, cp.PartA), ConstructWorld.HitchPoint(b, cp.PartB)) < cp.Length - 0.2f;
    }

    // ---- Walking Shoes --------------------------------------------------------------------------------------------------

    /// <summary>
    /// Server, the logic tick: a Walking Shoe's output, which goes to the clients with the pose (its look's phase): the step's share times
    /// its way (0 standing). Read from the body's step clock (<see cref="Step"/>).
    /// </summary>
    internal static float ShoeOut(Construct c) => c.ShoeWay == 0 ? 0 : c.ShoeWay * MathF.Max(0.001f, c.ShoeClock);

    /// <summary>
    /// The physics tick, every awake free body with shoes: the step clock runs while a shoe's input is wired and it has power (the first
    /// such shoe's sign is the way: 1 forward along the shoes' +z). In the step's first half each shoe's pad reaches down by up to
    /// <see cref="ShoeExtend"/> and stands on the ground at its toe and its heel, each a stiff spring (<see cref="ShoeHz"/>): together they
    /// lift the Tub off the ground and hold the body level against what hangs off it (a dragline's bucket on its boom pulls the house down
    /// over the Tub's front rim: a lift at the centre of mass alone left that rim on the ground), and push the body along at a step's
    /// length a half-step, within their grip. In the second half the shoes swing forward in the air and the body rests on its Tub. A step
    /// under way finishes. Gives the body its impulses itself, at the pads (ConstructPhysics).
    /// </summary>
    internal static void Step(Construct c, IWorldQuery query, in Matrix4x4 invI, Vector3 weight, float dt)
    {
        var way = 0;
        var lead = -1;
        for (var k = 0; k < c.ShoeCount; k++)
        {
            int i = c.Shoes![k];
            ref var p = ref c.Parts[i];
            if (p.Broken || !ConstructPower.On(c, i))
                continue;
            if (lead < 0)
                lead = i;
            if (way == 0 && p.InCount > 0 && MathF.Abs(p.In) >= 0.5f)
                way = MathF.Sign(p.In) > 0 ? 1 : -1;
        }
        if (lead < 0)
        {
            c.ShoeWay = 0;
            return;
        }
        if (c.ShoeWay == 0)
        {
            if (way == 0)
                return;
            c.ShoeWay = (sbyte)way;
            c.ShoeClock = 0;
        }
        var r = c.Parts[lead].D.Rig!;
        var clock = c.ShoeClock + dt / r.Cycle;
        if (clock >= 1)
        {
            clock -= 1;
            if (way == 0)
            {
                c.ShoeClock = 0;
                c.ShoeWay = 0;
                return;
            }
            c.ShoeWay = (sbyte)way;
        }
        c.ShoeClock = clock;
        c.Wake();
        if (clock >= 0.5f)
            return; // (the shoes swing forward in the air)
        var g = weight.Length();
        if (g < 0.01f || c.Mass <= 0)
            return;
        var up = -weight / g;
        var reach = ShoeExtend * MathF.Sin(clock / 0.5f * MathF.PI); // (the pads go down and come back up over the push)
        var com = c.WorldCom;
        // Each pad's toe and heel on the ground: a spring each, sharing the body's weight.
        var points = 0;
        for (var k = 0; k < c.ShoeCount; k++)
            if (!c.Parts[c.Shoes![k]].Broken)
                points += 2;
        var share = c.Mass / Math.Max(1, points);
        var omega = MathF.Tau * ShoeHz;
        var ks = share * omega * omega;
        var cd = 2 * ShoeDamp * MathF.Sqrt(ks * share);
        Span<Vector3> at = stackalloc Vector3[2 * Construct.MaxShoes];
        Span<float> held = stackalloc float[2 * Construct.MaxShoes];
        var n = 0;
        var support = 0f;
        var fwd = Vector3.Zero;
        for (var k = 0; k < c.ShoeCount; k++)
        {
            int i = c.Shoes![k];
            ref var p = ref c.Parts[i];
            if (p.Broken || !ConstructPower.On(c, i))
                continue;
            c.WorldFrame(p.Seg, out var q, out var t);
            var d = p.D;
            var midX = (d.BoundsMin.X + d.BoundsMax.X) * 0.5f;
            var toes = 0;
            for (var e = 0; e < 2; e++)
            {
                var z = e == 0 ? d.BoundsMin.Z + ShoeEnd : d.BoundsMax.Z - ShoeEnd;
                var sole = t + Vector3.Transform(p.Pos + Rot24.Apply(p.Rot, new Vector3(midX, d.BoundsMin.Y, z)), q);
                var hit = query.Raycast(sole + up * 0.3f, -up, 0.3f + reach + 0.3f, QueryFilter.All);
                if (!(hit < 0.3f + reach + 0.3f))
                    continue; // (this end of the pad over nothing within reach: it carries nothing)
                var x = reach + 0.3f - hit; // (how far the reaching pad's end is pressed into the ground)
                if (x <= 0)
                    continue;
                var ground = sole + up * (0.3f - hit);
                var vUp = Vector3.Dot(c.Vel + Vector3.Cross(c.AngVel, ground - com), up);
                var force = MathF.Max(0, ks * x - cd * vUp);
                at[n] = ground;
                held[n] = force;
                n++;
                toes++;
                support += force;
            }
            if (toes > 0)
                fwd += Vector3.Transform(Rot24.Apply(p.Rot, Vector3.UnitZ), q);
        }
        if (n == 0)
            return;
        fwd -= up * Vector3.Dot(fwd, up);
        if (fwd.LengthSquared() > 1e-4f)
            fwd = Vector3.Normalize(fwd);
        else
            fwd = Vector3.Zero;
        var want = c.ShoeWay * r.Step / (0.5f * r.Cycle);
        var along = Vector3.Dot(c.Vel, fwd);
        var push = Math.Clamp((want - along) * c.Mass / 0.05f, -ShoeGrip * support, ShoeGrip * support); // (to the step's speed in a twentieth of a second, within its grip: the Tub's last drag on the ground is small)
        for (var k = 0; k < n; k++)
        {
            var j = (up * held[k] + fwd * (support > 0 ? push * held[k] / support : 0)) * dt;
            ConstructPhysics.ApplyImpulse(c, invI, at[k] - com, j);
        }
    }

    /// <summary>How far a Walking Shoe's pad reaches below where it hangs at the middle of its push (m): under its springs' load it lifts the Tub a few centimetres (the Militia Dragline hangs its pads 0.1 m over the Tub's bottom).</summary>
    public const float ShoeExtend = 0.35f;

    /// <summary>The pads' springs: how stiff (a pad end's share of the body bounces at this many hertz) and how damped (1: critically).</summary>
    public const float ShoeHz = 2.5f, ShoeDamp = 0.8f;

    /// <summary>How far in from each end of a pad its toe and heel stand (m).</summary>
    private const float ShoeEnd = 0.2f;

    /// <summary>
    /// A shoe's look on this peer from its output (the step's share and its way): its pad, in the part's frame, moves back along +z as
    /// it pushes (lowered: the Tub lifted), then forward through the air.
    /// </summary>
    public static Vector3 ShoeOffset(ConstructPartDef d, float shown)
    {
        if (shown == 0 || d.Rig is not { } r)
            return Vector3.Zero;
        var way = MathF.Sign(shown);
        var s = Math.Clamp(MathF.Abs(shown), 0, 1);
        var half = r.Step * 0.5f;
        var lift = ShoeExtend; // (as far as the physics' pad reaches: Step)
        if (s < 0.5f)
        {
            var u = s / 0.5f;
            return new Vector3(0, -lift * MathF.Sin(u * MathF.PI), way * (half - r.Step * u));
        }
        var v = (s - 0.5f) / 0.5f;
        return new Vector3(0, lift * 1.5f * MathF.Sin(v * MathF.PI), way * (-half + r.Step * v));
    }
}
