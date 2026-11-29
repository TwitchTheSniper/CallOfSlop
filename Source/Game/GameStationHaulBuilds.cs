using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Station haulers and their escorts built a slice a tick (2026-11-29: a Survival start on Glacier built eight Zero Day haulers and
/// four escorts in one second-tick, 611 ms, then built their 36 colliders in the next physics step, 178 ms: a half-second freeze).
/// Each ship's blueprint steps run on a world of its own (<see cref="ConstructBuild.GroundJob"/>), a share of the tick at a time, one
/// ship after another; a ship joins the world whole on a tick of its own, placed where its station or hauler is then, and the next
/// one's steps start on the tick after. Nothing of a half-built ship is simulated, saved or sent.
/// </summary>
public sealed partial class Game
{
    private sealed class HaulBuild
    {
        public required ConstructBuild.GroundJob Job;
        public int Route;
        public bool Escort; // an escort (Near: its hauler) or a hauler (Near: the station it sets out from)
        public bool AtTo;
        public ushort Near;
        public int K; // an escort's place beside its hauler
        public int PutAt = -1; // a hauler with neither of its route's stations here: the planet it is put at (HaulPut)
        public List<ConstructBuild.GroundJob>? Carried; // the craft it carries, built on worlds of their own only to find their parts (WarmStep)
        public List<ConstructPartDef>? Warm; // its parts' kinds, and its carried craft's, whose convex colliders aren't made yet
        public int WarmAt = -1; // the next of them to make (-1: not gathered yet)
    }

    private readonly List<HaulBuild> _haulBuilds = new(16);

    /// <summary>The carried craft whose part kinds were looked at for <see cref="WarmStep"/> (part kinds' colliders stay made for the game).</summary>
    private static readonly HashSet<string> _carriedWarm = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A hauler's or escort's steps per tick (ms of CPU: the held spawn's share, ConstructSpawners).</summary>
    private const double HaulBuildMs = 2.0;

    /// <summary>
    /// Host, every tick while space is up: the first ship in hand builds for <paramref name="budgetMs"/>; once its steps are done it joins
    /// on a tick of its own (what follows the steps, its crew and its colliders are the join's cost). Headless fast runs pass no limit.
    /// </summary>
    private void HaulBuildsTick(double budgetMs = HaulBuildMs)
    {
        while (_haulBuilds.Count > 0)
        {
            var b = _haulBuilds[0];
            if (budgetMs < double.MaxValue && !WarmStep(b, budgetMs))
                return; // (the join waits for a tick of its own)
            while (!b.Job.Step(1000))
            {
            }
            _haulBuilds.RemoveAt(0);
            if (b.Escort)
                EscortJoin(b);
            else
                HaulerJoin(b);
            if (budgetMs < double.MaxValue)
                return;
        }
    }

    /// <summary>
    /// A share of <paramref name="b"/>'s work before it joins, for about <paramref name="budgetMs"/>: its steps, then the convex colliders of
    /// its part kinds and its carried craft's that aren't made yet (one a tick at least). The first Zero Day of a game made them all in its
    /// first physics step, 115 ms (68 ms the Shuttle Nose alone): they are made once a game, so later ships skip this. True once it is done.
    /// </summary>
    private static bool WarmStep(HaulBuild b, double budgetMs)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!b.Job.Ready)
        {
            b.Job.Step(budgetMs);
            return false;
        }
        if (b.WarmAt < 0)
        {
            if (b.Carried == null)
            {
                b.Carried = [];
                foreach (var spec in b.Job.Bp.Carry)
                    if (_carriedWarm.Add(spec.Blueprint) && ConstructBuild.FindCarried(spec.Blueprint) is { } sub)
                        b.Carried.Add(new ConstructBuild.GroundJob(new ConstructWorld(), sub)); // (once a game for each kind of craft)
            }
            foreach (var job in b.Carried)
                if (!job.Step(budgetMs))
                    return false;
            b.Warm = [];
            WarmKinds(b.Warm, b.Job.Body);
            foreach (var job in b.Carried)
                WarmKinds(b.Warm, job.Body);
            b.Carried.Clear();
            b.WarmAt = 0;
            return b.Warm.Count == 0;
        }
        if (b.WarmAt >= b.Warm!.Count)
            return true;
        var until = start + (long)(budgetMs * System.Diagnostics.Stopwatch.Frequency / 1000);
        do
            ConstructHulls.Of(b.Warm![b.WarmAt++]);
        while (b.WarmAt < b.Warm.Count && System.Diagnostics.Stopwatch.GetTimestamp() < until);
        return false; // (done or not, the join has a tick of its own)
    }

    /// <summary>The part kinds of <paramref name="c"/> whose convex colliders aren't made yet, each once, onto <paramref name="into"/>.</summary>
    private static void WarmKinds(List<ConstructPartDef> into, Construct? c)
    {
        if (c == null)
            return;
        for (var i = 0; i < c.PartCount; i++)
            if (c.DefOf(i) is { Hulls: null } d && !into.Contains(d))
                into.Add(d);
    }

    /// <summary>The construct a finished build becomes, at <paramref name="pos"/> turned <paramref name="rot"/> (null and why when it can't join).</summary>
    private Construct? HaulJoin(HaulBuild b, Vector3 pos, Quaternion rot, out string why)
    {
        var job = b.Job;
        if (job.JoinRefusal(0, null) is { } no)
        {
            if (no != ConstructWorld.AdoptUnusual && job.Body != null)
            {
                why = no.Length > 0 ? no : "too many constructs";
                return null;
            }
            if (job.Body == null)
            {
                why = no;
                return null;
            }
            Log($"[haul] {job.Bp.Name}: {no}: built again at once");
            return ConstructBuild.Build(Constructs, job.Bp, pos, rot, out why); // (what its steps' world can't hand over: correct, at a tick's cost)
        }
        return job.JoinAt(pos, rot, 0, out why);
    }

    /// <summary>A ship's turn on its orbit: level with the planet under it, its nose along <paramref name="fwd"/>.</summary>
    private static Quaternion OrbitRot(Vector3 up, Vector3 fwd)
    {
        var z = -fwd;
        var x = Vector3.Cross(up, z);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, up.X, up.Y, up.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }

    /// <summary>Haulers of route <paramref name="ri"/> being built.</summary>
    private int HaulBuildsOf(int ri)
    {
        var n = 0;
        foreach (var b in _haulBuilds)
            if (!b.Escort && b.Route == ri)
                n++;
        return n;
    }

    /// <summary>Escorts being built for hauler <paramref name="ship"/>.</summary>
    private int EscortBuildsOf(ushort ship)
    {
        var n = 0;
        foreach (var b in _haulBuilds)
            if (b.Escort && b.Near == ship)
                n++;
        return n;
    }
}
