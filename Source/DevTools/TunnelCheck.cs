using System.Diagnostics;
using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// <c>--tunnel-check [--speeds 30,60,...] [--fill N] [--ship NAME|FILE] [--no-boxes] [--no-ship]</c>: does a fast body stop on a small one,
/// or pass through it? Headless, on the Proving Ground.
/// <para>
/// Boxes: a 1 m box is fired at a small target (a 1 m box, a 1 m armour plate edge-on and face-on), free and asleep or anchored, at each
/// speed, in a world of three bodies (every body walked) and in one filled to <c>--fill</c> bodies, past <see cref="ConstructWorld.LinearBelow"/>
/// (the broadphase grid). The shot keeps its speed past the air's limit as a piece off a fast ship does (<see cref="Construct.SpeedKept"/>).
/// A case is "clean" when the tick the shot is first slowed ends with it at most <see cref="Late"/> into the target.
/// </para>
/// <para>
/// Ship: a Ship Designer design (the New Horizon unless <c>--ship</c> names another), built as the held spawn builds it, is flown at each
/// speed into a 1 m box asleep and an anchored one and an anchored 1 m plate edge-on, in the filled world; then skimmed 3 m over the ground, each physics step timed.
/// </para>
/// One line a case; the exit code is the number of cases that passed through or met the target late. A dev tool: it allocates freely.
/// </summary>
public static class TunnelCheck
{
    /// <summary>Metres a shot may end its first slowed tick inside its target and still count as met in time.</summary>
    private const float Late = 0.15f;

    private static readonly bool Trace = Environment.GetEnvironmentVariable("TUNNEL_TRACE") == "1";

    public static int Cli(string[] args)
    {
        string Arg(string name, string def) => args.SkipWhile(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).Skip(1).FirstOrDefault() ?? def;
        bool Has(string name) => args.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var speeds = Arg("--speeds", "30,60,72,100,150,300,600,1200").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(s => float.Parse(s, inv)).ToArray();
        var fill = int.Parse(Arg("--fill", "60"), inv);
        if (Maps.Find("Proving Ground") is not { } yard)
        {
            Console.WriteLine("no Proving Ground map");
            return 1;
        }
        yard.RestoreProps();
        World.SetMap(yard);
        var cube = ConstructParts.Need("Medium Box Frame 1 m");
        var plate = ConstructParts.Need("Armour Plate 1 m");
        int through = 0, late = 0, cases = 0;
        double worst = 0;
        void Count(string result)
        {
            cases++;
            if (result.Contains("THROUGH"))
                through++;
            else if (result.Contains("LATE"))
                late++;
        }
        if (!Has("--no-boxes"))
            foreach (var grid in new[] { false, true })
                foreach (var (target, face) in new[] { (cube, false), (plate, false), (plate, true) })
                    foreach (var anchored in new[] { false, true })
                        foreach (var v in speeds)
                        {
                            var (result, ms) = Shot(cube, target, face, anchored, v, grid ? fill : 0);
                            worst = Math.Max(worst, ms);
                            Count(result);
                            Console.WriteLine($"{(grid ? "grid" : "list")} {target.Name}{(target == plate ? face ? " face-on" : " edge-on" : "")} {(anchored ? "anchored" : "asleep")} at {v} m/s: {result} (worst step {ms:0.00} ms)");
                        }
        if (!Has("--no-ship"))
        {
            var name = Arg("--ship", "New Horizon");
            if (ShipBlueprint(name) is not { } bp)
            {
                Console.WriteLine($"ship {name}: not a design");
                return through + late + 1;
            }
            foreach (var (target, anchored) in new[] { (cube, false), (cube, true), (plate, true) })
                foreach (var v in speeds.Where(v => v >= 60))
                {
                    var (result, ms) = ShipInto(bp, target, anchored, v, fill);
                    worst = Math.Max(worst, ms);
                    Count(result);
                    Console.WriteLine($"ship {name} into a {target.Name}{(target == plate ? " edge-on" : "")} {(anchored ? "anchored" : "asleep")} at {v} m/s: {result} (worst step {ms:0.00} ms)");
                }
            foreach (var v in speeds.Where(v => v >= 60))
                Console.WriteLine($"ship {name} 3 m over the ground at {v} m/s: {Skim(bp, v, fill)}");
        }
        Console.WriteLine($"tunnel check: {through} of {cases} passed through, {late} more met it late (over {Late} m in); worst physics step {worst:0.00} ms");
        return through + late;
    }

    /// <summary>The world for a case: <paramref name="fill"/> anchored boxes 300 m off (to put it on the broadphase grid).</summary>
    private static ConstructWorld Filled(ConstructPartDef box, Vector3 at, int fill)
    {
        var w = new ConstructWorld();
        for (var k = 0; k < fill; k++)
        {
            var f = Single(w, box, at + new Vector3(-300 + 6 * (k % 20), 0, 300 + 6 * (k / 20)));
            f.Anchored = true;
            f.Asleep = true;
        }
        return w;
    }

    private static Construct Single(ConstructWorld w, ConstructPartDef def, Vector3 at)
    {
        var c = w.Create(at, Quaternion.Identity)!;
        w.AddPart(c, def, Vector3.Zero, 0);
        c.Rebuild();
        return c;
    }

    private static (string, double) Shot(ConstructPartDef shotDef, ConstructPartDef targetDef, bool face, bool anchored, float speed, int fill)
    {
        var at = ConstructWorld.Ground(World.Query, 0, 0) + new Vector3(0, 80, 0); // (the ground further off than the shot's whole way)
        var w = Filled(shotDef, at, fill);
        var t = Single(w, targetDef, at);
        // The way in: along the target's thinnest axis (a plate face-on), or along one in its plane (edge-on: it meets the thin edge).
        var size = t.LocalMax - t.LocalMin;
        var axis = face ? Smallest(size) : Largest(size, Smallest(size));
        var dir = axis switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ };
        var tmid = t.ToWorld((t.LocalMin + t.LocalMax) * 0.5f);
        var gap = Math.Clamp(speed * 0.1f, 4f, 30f); // (at most six ticks off: gravity drops it a few centimetres; inside the yard)
        var s = Single(w, shotDef, Vector3.Zero);
        var smid = (s.LocalMin + s.LocalMax) * 0.5f;
        t.Anchored = anchored;
        s.Anchored = true;
        s.Pos = s.PrevPos = tmid - dir * gap - smid;
        w.Step(World.Query, World.TickDt); // (a still tick: the fresh bodies settled into the world, then fired)
        s.Pos = s.PrevPos = tmid - dir * gap - smid;
        s.Anchored = false;
        s.Asleep = false;
        s.Vel = dir * speed;
        s.SpeedKept = speed;
        t.Vel = t.AngVel = Vector3.Zero;
        t.Asleep = !anchored;
        var touch = 0.5f * (MathF.Abs(Vector3.Dot(s.LocalMax - s.LocalMin, dir)) + MathF.Abs(Vector3.Dot(t.LocalMax - t.LocalMin, dir))); // (centres this far apart along the way: faces touching)
        var startT = t.WorldCom;
        var (worst, sank, met) = (0.0, 0f, -1);
        var ticks = (int)MathF.Ceiling((gap + 6f) / (speed * World.TickDt)) + 4;
        for (var k = 0; k < ticks; k++)
        {
            var st = Stopwatch.GetTimestamp();
            w.Step(World.Query, World.TickDt);
            var ms = Stopwatch.GetElapsedTime(st).TotalMilliseconds;
            worst = Math.Max(worst, ms);
            if (met < 0 && Vector3.Dot(s.Vel, dir) < 0.5f * speed)
            {
                met = k;
                sank = Vector3.Dot(s.WorldCom - t.WorldCom, dir) + touch; // (how far into the target it ended the tick it was stopped)
            }
            if (Trace)
                Console.WriteLine($"  tick {k} {ms:0.00} ms: shot {Vector3.Dot(s.WorldCom - tmid, dir):0.00} m at {s.Vel.Length():0.0} m/s spin {s.AngVel.Length():0.0}, target {(t.WorldCom - startT).Length():0.00} m off at {t.Vel.Length():0.0} m/s");
        }
        var past = Vector3.Dot(s.WorldCom - tmid, dir);
        var moved = (t.WorldCom - startT).Length();
        var keep = Vector3.Dot(s.Vel, dir) / speed;
        var how = met < 0 ? "never slowed" : sank > Late ? $"LATE, {sank:0.00} m in" : "clean";
        var result = past > 1.5f && keep > 0.8f && moved < 0.05f ? "THROUGH" : past > 1.5f && moved < 0.05f ? $"met, went on past it (kept {keep * 100:0}%), {how}" : $"met, target moved {moved:0.0} m, {how}";
        return (result, worst);
    }

    /// <summary>A design's blueprint (its name in the designs folder, a file, or a designer template), registered as the game does.</summary>
    private static ConstructBuild.Blueprint? ShipBlueprint(string what)
    {
        var json = File.Exists(what) ? File.ReadAllText(what) : ShipDesignStore.List().FirstOrDefault(x => x.Name.Equals(what, StringComparison.OrdinalIgnoreCase)).Json;
        json ??= DesignTemplates.Starts.FirstOrDefault(n => n.Equals(what, StringComparison.OrdinalIgnoreCase)) is { } start ? DesignTemplates.Start(start).ToJson() : null;
        if (json == null || DesignParts.Canon(json) is not { } text || DesignParts.Register(text) is not { } hash)
            return null;
        return DesignParts.BlueprintOf(hash, what);
    }

    /// <summary>The design built as the held spawn builds it into <paramref name="w"/>, posed <paramref name="up"/> over the ground, still.</summary>
    private static Construct? Ship(ConstructWorld w, ConstructBuild.Blueprint bp, float up)
    {
        var job = new ConstructBuild.GroundJob(w, bp);
        while (!job.Step(VehicleSpawner.SliceMs))
        {
        }
        if (job.Body == null || job.Join(ConstructWorld.Ground(World.Query, 0, 0), 0, out _) is not { } c)
            return null;
        c.Rebuild();
        c.Pos = c.PrevPos = c.Pos + new Vector3(0, up, 0);
        c.Vel = c.AngVel = Vector3.Zero;
        return c;
    }

    private static (string, double) ShipInto(ConstructBuild.Blueprint bp, ConstructPartDef box, bool anchored, float speed, int fill)
    {
        var ground = ConstructWorld.Ground(World.Query, 0, 0);
        var w = Filled(box, ground + new Vector3(0, 80, 0), fill);
        if (Ship(w, bp, 80) is not { } c)
            return ("the ship didn't build", 0);
        var dir = Vector3.UnitX;
        var half = 0.5f * MathF.Abs(c.LocalMax.X - c.LocalMin.X);
        var gap = Math.Clamp(speed * 0.1f, 4f, 30f);
        var t = Single(w, box, Vector3.Zero);
        t.Pos = t.PrevPos = c.WorldCom + dir * (half + gap) - (t.LocalMin + t.LocalMax) * 0.5f; // (on the line through its middle: the hull is there)
        t.Anchored = anchored;
        c.Anchored = true;
        w.Step(World.Query, World.TickDt);
        c.Anchored = false;
        c.Wake();
        c.Vel = dir * speed;
        c.SpeedKept = speed;
        t.Vel = t.AngVel = Vector3.Zero;
        t.Asleep = !anchored;
        var startT = t.WorldCom;
        var worst = 0.0;
        var ticks = (int)MathF.Ceiling((gap + 2 * half + 6f) / (speed * World.TickDt)) + 4;
        for (var k = 0; k < ticks; k++)
        {
            var st = Stopwatch.GetTimestamp();
            w.Step(World.Query, World.TickDt);
            worst = Math.Max(worst, Stopwatch.GetElapsedTime(st).TotalMilliseconds);
            if (Trace)
                Console.WriteLine($"  tick {k}: ship {c.Vel.Length():0.0} m/s, box {Vector3.Dot(t.WorldCom - c.WorldCom, dir):0.00} m ahead of its middle at {t.Vel.Length():0.0} m/s");
        }
        var behind = Vector3.Dot(t.WorldCom - c.WorldCom, dir) < 0; // (left behind the ship's middle)
        var moved = (t.WorldCom - startT).Length();
        var keep = MathF.Max(0, Vector3.Dot(c.Vel, dir) / speed);
        var result = behind && moved < 0.05f ? $"THROUGH (the ship kept {keep * 100:0}%)" : anchored ? $"met: the ship kept {keep * 100:0}% of its speed{(behind ? ", went past it" : "")}" : $"met: the box was thrown {moved:0} m, at {t.Vel.Length():0} m/s";
        return (result, worst);
    }

    /// <summary>The design flown level 3 m over the ground at <paramref name="speed"/> for a second: each physics step's cost.</summary>
    private static string Skim(ConstructBuild.Blueprint bp, float speed, int fill)
    {
        var w = Filled(ConstructParts.Need("Medium Box Frame 1 m"), ConstructWorld.Ground(World.Query, 0, 0) + new Vector3(0, 80, 0), fill);
        if (Ship(w, bp, 3) is not { } c)
            return "the ship didn't build";
        c.Pos = c.PrevPos = c.Pos - new Vector3(speed * 0.5f, 0, 0); // (it crosses the yard's middle)
        c.Anchored = true;
        w.Step(World.Query, World.TickDt);
        c.Anchored = false;
        c.Wake();
        var costs = new List<double>();
        for (var k = 0; k < 60; k++)
        {
            c.Vel = new Vector3(speed, 0, 0); // (held level and at speed: what the ground costs it, not its fall)
            c.AngVel = Vector3.Zero;
            c.SpeedKept = speed;
            var st = Stopwatch.GetTimestamp();
            w.Step(World.Query, World.TickDt);
            costs.Add(Stopwatch.GetElapsedTime(st).TotalMilliseconds);
            if (Trace)
                Console.WriteLine($"  skim {k}: {costs[^1]:0.00} ms, {ConstructPhysics.LastContacts} contacts, {c.ToWorld(c.LocalMin).Y - ConstructWorld.Ground(World.Query, c.WorldCom.X, c.WorldCom.Z).Y:0.0} m up, gc {GC.CollectionCount(0)}");
        }
        costs.Sort();
        return $"a physics step median {costs[costs.Count / 2]:0.00} ms, 95th {costs[costs.Count * 95 / 100]:0.00} ms, worst {costs[^1]:0.00} ms";
    }

    private static int Smallest(Vector3 v) => v.X <= v.Y && v.X <= v.Z ? 0 : v.Y <= v.Z ? 1 : 2;

    private static int Largest(Vector3 v, int not)
    {
        var best = -1;
        for (var k = 0; k < 3; k++)
            if (k != not && (best < 0 || v[k] > v[best]))
                best = k;
        return best;
    }
}
