using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// The design check's lift ride (DesignCheck.cs): <c>--lift-ride [--rider "Buggy,Truck,part:Crate Stack"] [--lift-trace]</c>. Every lift
/// platform of the design is let down (F, as a player works it), then each rider in turn (a shipped blueprint, or "part:NAME" for one
/// loose part) is set in the middle of its deck and ridden up, down and up again. Each tick the rider's place in the deck's frame and
/// its tilt against the deck are read: it rides when it ends where it stood, level, with the lift at its stop. <c>--lift-trace</c> logs
/// the ride four times a second with what pushes on the rider and what each wheel stands on. Karl, 2026-11-29: a rover on a lift
/// platform clipped into the ship as the platform neared the top (a wheel's ray met the ship's bounding boxes, and the lift's ram
/// left a 1 cm box in the middle of the well).
/// </summary>
public static partial class DesignCheck
{
    /// <summary>A ride passes when the rider ends this near where it stood on the deck (m) and never tilts past this against it (degrees).</summary>
    private const float RideSlip = 0.1f, RideTilt = 6f;

    private static void LiftRide(Run r)
    {
        var (world, c) = (r.World, r.Body);
        var ri = Array.FindIndex(r.Args, a => a.Equals("--rider", StringComparison.OrdinalIgnoreCase));
        var riders = (ri >= 0 && ri + 1 < r.Args.Length ? r.Args[ri + 1] : "Buggy,part:Crate Stack").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var trace = r.Has("--lift-trace");
        var decks = new List<int>();
        for (var i = 0; i < c.PartCount; i++)
            if (DesignParts.IsDesign(c.DefOf(i)) && c.DefOf(i).Description.StartsWith("Lift platform", StringComparison.Ordinal) && c.DefOf(i).Name.EndsWith(".car", StringComparison.Ordinal))
                decks.Add(i);
        if (decks.Count == 0)
        {
            r.Fail("--lift-ride: the design has no lift platform");
            return;
        }
        static string V(Vector3 v) => $"({v.X:0.00} {v.Y:0.00} {v.Z:0.00})";
        void Tick(int n)
        {
            for (var k = 0; k < n; k++)
                world.Step(World.Query, World.TickDt);
        }
        var ok = 0;
        foreach (var deck in decks)
        {
            Span<int> slots = stackalloc int[Construct.MaxJoints];
            if (DesignParts.LiftJoints(c, deck, slots) != 1)
            {
                r.Fail($"--lift-ride: the lift platform {c.DefOf(deck).Name} hasn't one piston");
                continue;
            }
            var slot = slots[0];
            var seg = c.Parts[deck].Seg;
            int Run(int max)
            {
                var k = 0;
                for (var still = 0; k < max && still < 30; k++)
                {
                    Tick(1);
                    still = MathF.Abs(c.Joints[slot].Vel) < 0.01f ? still + 1 : 0;
                }
                return k;
            }
            var why = DesignParts.LiftUse(c, deck, c.ToWorld(Vector3.Zero));
            var took = Run(20 * World.TickRate);
            Console.WriteLine($"[design] --lift-ride: {c.DefOf(deck).Name}: F lets it down ({(why == "" ? "moved" : why)}), to {c.Joints[slot].Angle:0.00} of {c.Joints[slot].Max:0.00} m in {took / (float)World.TickRate:0.0} s");
            foreach (var name in riders)
            {
                // The deck's top face's middle (the world), from its first solid box.
                c.SolidBox(deck, 0, out var dc, out var dh);
                c.WorldFrame(seg, out var dq, out var dt);
                var top = dt + Vector3.Transform(dc + Vector3.UnitY * dh.Y, dq);
                if (RideRider(world, name, top, c.Rot, out var why2) is not { } rider)
                {
                    r.Fail($"--lift-ride: the rider \"{name}\" wasn't made: {why2}");
                    continue;
                }
                {
                    // (one bigger than the deck can't ride it: the lift stops where its overhang meets the ship, as it should)
                    var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
                    foreach (var (a, b) in ColliderBoxes(rider))
                        (lo, hi) = (Vector3.Min(lo, a), Vector3.Max(hi, b));
                    var size = hi - lo;
                    var room = Vector3.Abs(Vector3.Transform(dh * 2, dq));
                    if (size.X > room.X || size.Z > room.Z)
                    {
                        Console.WriteLine($"[design]   the {name} is {size.X:0.00} x {size.Z:0.00} m, past the deck's {room.X:0.00} x {room.Z:0.00}: left out");
                        world.Remove(rider, quiet: true);
                        continue;
                    }
                }
                Tick(3 * World.TickRate);
                Vector3 InDeck(Vector3 w) { c.WorldFrame(seg, out var q, out var t); return Vector3.Transform(w - t, Quaternion.Conjugate(q)); }
                float Tilt() { c.WorldFrame(seg, out var q, out _); var a = Vector3.Transform(Vector3.UnitY, rider.Rot); var b = Vector3.Transform(Vector3.UnitY, q); return MathF.Acos(Math.Clamp(Vector3.Dot(a, b), -1, 1)) * 180 / MathF.PI; }
                var tilt0 = Tilt();
                Console.WriteLine($"[design]   the {name} ({rider.Mass:0} kg, {rider.PartCount} parts) set on the deck: at {V(InDeck(rider.WorldCom))} in its frame, tilted {tilt0:0.0} deg against it");
                foreach (var (label, to) in new[] { ("up", 0), ("down", 1), ("up again", 0) })
                {
                    var from = InDeck(rider.WorldCom);
                    DesignParts.LiftTo(c, slots[..1], to);
                    var (worstOff, worstTilt, worstAt, worstJ) = (0f, 0f, 0, 0f);
                    var k = 0;
                    for (var still = 0; k < 20 * World.TickRate && still < 60; k++)
                    {
                        Tick(1);
                        var off = Vector3.Distance(InDeck(rider.WorldCom), from);
                        var tilt = MathF.Abs(Tilt() - tilt0);
                        if (off > worstOff || tilt > worstTilt)
                            (worstAt, worstJ) = (k, c.Joints[slot].Angle);
                        (worstOff, worstTilt) = (MathF.Max(worstOff, off), MathF.Max(worstTilt, tilt));
                        still = MathF.Abs(c.Joints[slot].Vel) < 0.01f && rider.Vel.Length() < 0.05f ? still + 1 : 0;
                        if (trace && (k % 15 == 0 || k < 12 || r.Has("--lift-every")))
                            RideTrace(world, c, rider, k, c.Joints[slot].Angle, InDeck(rider.WorldCom) - from);
                    }
                    var end = InDeck(rider.WorldCom);
                    var at = c.Joints[slot].Angle;
                    var reached = to == 0 ? at < 0.03f : at > c.Joints[slot].Max - 0.5f; // (down: the ground may stop it short)
                    var line = $"{name} {label}: the lift at {at:0.00} of {c.Joints[slot].Max:0.00} m after {k / (float)World.TickRate:0.0} s; the rider {Vector3.Distance(end, from):0.00} m from where it stood on the deck (worst {worstOff:0.00}), tilted {worstTilt:0.0} deg more at worst ({worstAt / (float)World.TickRate:0.0} s in, the lift at {worstJ:0.00} m)";
                    if (reached && Vector3.Distance(end, from) < RideSlip && worstTilt < RideTilt)
                    {
                        ok++;
                        Console.WriteLine("[design]   ok " + line);
                    }
                    else
                        r.Fail("--lift-ride: " + line);
                }
                world.Remove(rider, quiet: true);
            }
        }
        Console.WriteLine($"[design] --lift-ride: {ok} ok");
    }

    /// <summary>
    /// A rider for the lift ride: a shipped blueprint, or "part:NAME" (one loose part), built in <paramref name="world"/> and set with
    /// the middle of its colliders over <paramref name="top"/> (a deck's top) and its lowest box 5 cm over it, still. Null and why: none.
    /// </summary>
    private static Construct? RideRider(ConstructWorld world, string name, Vector3 top, Quaternion rot, out string why)
    {
        var bp = name.StartsWith("part:", StringComparison.OrdinalIgnoreCase)
            ? ConstructBuild.ParseBlueprint($"{{\"format\":\"call-of-slop-construct-blueprint/1\",\"name\":\"lift rider\",\"steps\":[{{\"part\":{System.Text.Json.JsonSerializer.Serialize(name[5..])}}}]}}", "lift rider.json")
            : ConstructBuild.FindBlueprint(name);
        if (bp == null)
        {
            why = "no such blueprint";
            return null;
        }
        var job = new ConstructBuild.GroundJob(world, bp);
        while (!job.Step(VehicleSpawner.SliceMs))
        {
        }
        if (job.JoinAt(top + Vector3.UnitY * 3f, rot, 0, out why) is not { } rider)
            return null;
        var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var (a, b) in ColliderBoxes(rider))
            (lo, hi) = (Vector3.Min(lo, a), Vector3.Max(hi, b));
        // (its middle by its colliders, not its centre of mass: a buggy's engine sits aft, so its tail would overhang the deck)
        rider.Pos += new Vector3(top.X - (lo.X + hi.X) * 0.5f, top.Y + 0.05f - lo.Y, top.Z - (lo.Z + hi.Z) * 0.5f);
        rider.PrevPos = rider.Pos;
        rider.Vel = rider.AngVel = Vector3.Zero;
        return rider;
    }

    /// <summary>--lift-trace: the lift and the rider, what pushes on the rider hardest and what each of its wheels stands on.</summary>
    private static void RideTrace(ConstructWorld world, Construct c, Construct rider, int tick, float lift, Vector3 moved)
    {
        static string V(Vector3 v) => $"({v.X:0.00} {v.Y:0.00} {v.Z:0.00})";
        Console.WriteLine($"[design]     {tick / (float)World.TickRate:0.00} s: lift {lift:0.000}; the rider moved {V(moved)} on the deck, speed {V(rider.Vel)}, asleep {rider.Asleep}, frame {rider.Frame}, ship asleep {c.Asleep}");
        var cts = new List<(Construct? Other, Vector3 At, Vector3 N, float Gap, float Jn)>();
        ConstructPhysics.DevContactsOf(rider, cts);
        foreach (var ct in cts.Where(x => x.Jn > 1f).OrderByDescending(x => x.Jn).Take(4))
        {
            var what = ct.Other == null ? "the map" : ct.Other == c ? "the ship" : "another body";
            if (ct.Other is { } ob && world.Raycast(ct.At + ct.N * 0.3f, -ct.N, 0.6f, out var ch, rider, only: ob))
                what += $"'s {ob.DefOf(ch.Part).Name}";
            Console.WriteLine($"[design]       pushed by {what} at {V(ct.At)}, normal {V(ct.N)}, gap {ct.Gap:0.000} m, {ct.Jn:0} N s");
        }
        for (var w = 0; w < rider.WheelCount; w++)
        {
            rider.WheelFrame(w, out var wc, out _);
            var hub = rider.ToWorld(wc);
            var under = world.Raycast(hub, -Vector3.Transform(Vector3.UnitY, rider.Rot), 3f, out var wh, rider);
            Console.WriteLine($"[design]       wheel {w}: {(rider.Wheels[w].Touching ? "touching" : "off")}, sprung {rider.Wheels[w].Compression:0.00} of {rider.Wheels[w].Travel:0.00} m; under it {(under ? $"{wh.Body?.DefOf(wh.Part).Name} {wh.Distance:0.00} m down" : "nothing")}");
        }
    }

    /// <summary>A body's collider leaves as world boxes (each box's or hull's bounds); a wheel's stand-in boxes left out.</summary>
    private static List<(Vector3 Lo, Vector3 Hi)> ColliderBoxes(Construct b)
    {
        if (b.Dirty)
            b.Rebuild();
        var list = new List<(Vector3, Vector3)>();
        var col = b.Collider;
        for (var g = 0; g < col.GroupCount; g++)
        {
            b.WorldFrame(col.Groups[g].Seg, out var q, out var t);
            for (var k = 0; k < col.LeafCount; k++)
            {
                ref var l = ref col.Leaves[k];
                if (b.MoveSeg(l.Seg) != col.Groups[g].Seg || l.Dead || l.Stub)
                    continue;
                var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
                for (var s = 0; s < 8; s++)
                {
                    var h = new Vector3((s & 1) == 0 ? -l.Half.X : l.Half.X, (s & 2) == 0 ? -l.Half.Y : l.Half.Y, (s & 4) == 0 ? -l.Half.Z : l.Half.Z);
                    var p = t + Vector3.Transform(l.Turned ? l.Centre + l.AX * h.X + l.AY * h.Y + l.AZ * h.Z : l.Centre + h, q);
                    (lo, hi) = (Vector3.Min(lo, p), Vector3.Max(hi, p));
                }
                list.Add((lo, hi));
            }
        }
        return list;
    }
}
