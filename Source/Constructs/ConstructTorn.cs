using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Server: torn holes in Ship Designer skin (damage look brief D, Sean 2026-12-06; the look is DesignParts.Torn.cs). Two things tear one:
/// a big round boring through (<see cref="ConstructBores.Cut"/> on a design element: each skin it crosses, entry and exit alike, torn along
/// the round's way), and a big blast (<see cref="Blast"/>: the nearest skin of each body in reach, along the line from the blast to the
/// body's middle). Each waits in <see cref="ConstructWorld.HolesWaiting"/> and is cut by <see cref="ConstructBores.Step"/> within its
/// budget, as every other hole is: the part swapped for its torn self rides the structure patch and saves as the part's key. A hole a part
/// can't take (glass, a working piece, all its holes) leaves only the marks every PC draws.
/// </summary>
public static class ConstructTorn
{
    /// <summary>Blasts and big rounds tear real holes in design skin (false: marks only; --no-torn-holes).</summary>
    public static bool On = !Environment.GetCommandLineArgs().Contains("--no-torn-holes");

    /// <summary>A bore's calibre (its hole's half size, m; ConstructBores.Calibre) from which it tears design skin, and the torn hole's half size as a share of it.</summary>
    public const float RoundCalibre = 0.1f, RoundScale = 1.6f;

    /// <summary>A blast's radius (m) from which it tears, its hole's half size as a share of the radius, and the least and most it makes.</summary>
    public const float BlastMin = 2.5f, BlastShare = 0.08f, MinHalf = 0.2f, MaxHalf = 2.5f;

    /// <summary>The share of a blast's radius within which skin is torn (past it the skin is only marked), and how far back of the blast the ray starts (a shell bursts on the face).</summary>
    public const float BlastReach = 0.5f, RayBack = 0.6f;

    /// <summary>Bodies one blast tears at most, and how deep its tunnel goes (m: the skin and a little past, never the ship's far side).</summary>
    public const int BlastBodies = 6;
    public const float TearDepth = 0.45f;

    public static long Torn; // (holes queued, for a check)

    /// <summary>
    /// Queue a torn hole through design part <paramref name="part"/>, its tunnel's mouth at <paramref name="at"/> (world, a little before the
    /// skin), along <paramref name="dir"/> (the way the round or blast went), of half size <paramref name="half"/>, <paramref name="depth"/> m long.
    /// </summary>
    public static bool Tear(ConstructWorld world, Construct body, int part, Vector3 at, Vector3 dir, float half, float depth)
    {
        if (!On || part < 0 || part >= body.PartCount || world.HolesWaiting.Count >= ConstructBores.MaxWaiting)
            return false;
        ref var p = ref body.Parts[part];
        if (p.Broken || body.Rides(part))
            return false;
        var d = body.DefOf(part);
        if (!DesignParts.IsDesign(d) || d.HasGlass)
            return false;
        Freeform.PartWorld(body, part, out var pos, out var rot);
        var iq = Quaternion.Conjugate(rot);
        var ld = Vector3.Transform(dir, iq);
        var up = ConstructBores.Across(Vector3.Normalize(ld), out _);
        var local = HullHoles.Hole.Of(Vector3.Transform(at - pos, iq), ld, up, half, half, depth) with { Torn = true };
        world.HolesWaiting.Add((body.Id, part, p.Pos, local, p.Def));
        Torn++;
        return true;
    }

    /// <summary>Other parts one tear may reach at most (the next bands round a hole bigger than its band).</summary>
    public const int MaxNeighbours = 4;

    /// <summary>
    /// <see cref="Tear"/> in <paramref name="part"/> and in the design parts beside it whose bounds the hole's square reaches (the band past
    /// a seam, a frame), each with the same tunnel, so a hole wider than its band is torn whole: the same numbers in every element of a
    /// design's frame give the same ragged edge both sides of a seam. A part the tunnel misses is left as it was when the holes are cut.
    /// </summary>
    public static bool TearAround(ConstructWorld world, Construct body, int part, Vector3 at, Vector3 dir, float half, float depth, bool self = true)
    {
        if (self && !Tear(world, body, part, at, dir, half, depth))
            return false;
        if (body.FrameOf(body.Parts[part].Seg) != 0)
        {
            if (ConstructBores.Trace)
                Console.WriteLine($"    tear: part {part} on frame {body.FrameOf(body.Parts[part].Seg)}: alone");
            return true; // (a part on a freeform weld: its neighbours' frames differ; the hit part alone)
        }
        var local = body.ToLocal(at + dir * (depth * 0.5f));
        var reach = new Vector3(half * DesignParts.TornScorch + depth * 0.5f); // (its scorch too: a band beside it takes the soot, its edge lined up)
        var n = body.PartsInBox(local - reach, local + reach, Construct.PartScratch);
        var added = 0;
        for (var k = 0; k < n && added < MaxNeighbours; k++)
        {
            var i = Construct.PartScratch[k];
            if (i == part || body.FrameOf(body.Parts[i].Seg) != 0 || !DesignParts.IsDesign(body.DefOf(i)))
                continue;
            body.PartBounds(i, out var mn, out var mx);
            if (Vector3.Max(mn, local - reach) is var lo && Vector3.Min(mx, local + reach) is var hi && (lo.X >= hi.X || lo.Y >= hi.Y || lo.Z >= hi.Z))
                continue;
            if (Tear(world, body, i, at, dir, half, depth))
                added++;
        }
        if (ConstructBores.Trace)
            Console.WriteLine($"    tear: part {part}, {n} near, {added} beside it torn too");
        return true;
    }

    /// <summary>
    /// A torn hole in <paramref name="part"/> grew by a merge into <paramref name="made"/> (its own frame): the parts beside it are torn with
    /// it, so the hole doesn't stop at its band's seam. Each merges it in turn; a hole inside one it has merges to nothing (DesignParts.Merge),
    /// so the spread settles.
    /// </summary>
    public static void Spread(ConstructWorld world, Construct body, int part, in HullHoles.Hole made)
    {
        Freeform.PartWorld(body, part, out var pos, out var rot);
        var dir = Vector3.Normalize(Vector3.Transform(made.Dir, rot));
        TearAround(world, body, part, pos + Vector3.Transform(made.Origin, rot), dir, made.HalfW, made.Depth, self: false);
    }

    /// <summary>A bore's tear in a design part it crosses (<see cref="ConstructBores.Cut"/>): false when its round is too light (its marks alone show).</summary>
    public static bool Round(ConstructWorld world, Construct body, int part, Vector3 at, Vector3 dir, float calibre, float depth) =>
        calibre >= RoundCalibre && TearAround(world, body, part, at - dir * ConstructBores.HoleBefore, dir, Math.Clamp(calibre * RoundScale, MinHalf, MaxHalf), MathF.Min(depth, TearDepth) + ConstructBores.HoleBefore); // (the skin it went in by alone: where it leaves a ring of skin it meets it again, torn the other way)

    /// <summary>
    /// A blast at <paramref name="centre"/> of <paramref name="radius"/> m: each body in <paramref name="near"/> (the blast's own broadphase
    /// answer) is torn at the first skin a ray from the blast toward its middle meets, if that is within <see cref="BlastReach"/> of the
    /// radius. Called once a blast, before its damage walk (a part it breaks is skipped when the holes are cut).
    /// </summary>
    public static void Blast(ConstructWorld world, List<Construct> near, Vector3 centre, float radius)
    {
        if (!On || radius < BlastMin)
            return;
        var torn = 0;
        for (var i = 0; i < near.Count && torn < BlastBodies; i++)
        {
            var c = near[i];
            if (!c.HasDesign)
                continue;
            var to = c.WorldCom - centre;
            var dist = to.Length();
            if (dist < 1e-3f || dist > radius + c.Radius)
                continue;
            var dir = to / dist;
            var reach = radius * BlastReach;
            if (!world.Raycast(centre - dir * RayBack, dir, reach + RayBack, out var hit, only: c) || hit.RoutePlus1 > 0 || hit.TrackPlus1 > 0 || hit.SlotPlus1 > 0 || hit.Glass)
                continue;
            var k = 1f - MathF.Max(0f, hit.Distance - RayBack) / reach; // (nearer the blast, the bigger the hole)
            var half = MathF.Min(radius * BlastShare * (0.5f + 0.5f * k), MaxHalf);
            // (a wide hole in a curved skin: its tunnel starts back of the hit by half its size and runs on past it, so the skin bulging
            // toward the blast round the hit and the skin falling away beyond it are both torn, not cut off flat at the tunnel's ends)
            var back = ConstructBores.HoleBefore + half * 0.5f;
            if (half >= MinHalf && TearAround(world, c, hit.Part, hit.Point - dir * back, dir, half, back + TearDepth + half * 0.6f))
                torn++;
        }
    }
}
