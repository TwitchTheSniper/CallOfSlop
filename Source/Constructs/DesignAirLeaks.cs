using System.Numerics;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// The seal gate of pressurised rooms (docs/sandbox/PRESSURE.md): a compartment the design's own meshes leave open to the sky can't hold
/// air, however its doors stand. Once a design is made, off the game's thread, points inside each compartment cast rays as
/// <c>--design-check --gaps</c> does (its leak check, on the same triangles: every element's look): a ray that meets nothing at all left
/// the ship through a hole you could see the sky through. Each compartment's share of such rays becomes a leak (<see cref="AirLayout.Leak"/>,
/// m2), always open to outside, so a slit the designer cut wrong vents the room in play as it shows the sky. The result is the same on
/// every peer (the same triangles, the same rays); only the server's air steps by it.
/// </summary>
public static class DesignAirLeaks
{
    public const int PointsPerRoom = 12, Rays = 256;
    public const float MinLeak = 0.002f, MaxLeak = 1f; // m2

    /// <summary>Starts the leak rays for a design just made (on the thread pool); headless checks may <see cref="Wait"/> on it.</summary>
    public static void Start(AirLayout layout, List<DesignParts.Element> els, string name)
    {
        var task = Task.Run(() =>
        {
            try
            {
                Run(layout, els, name);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[air] the leak rays of \"{name}\" failed ({ex.GetType().Name}: {ex.Message}): its rooms count as sealed");
            }
            finally
            {
                layout.LeaksDone = true;
            }
        });
        lock (Running)
            Running[layout] = task;
    }

    private static readonly Dictionary<AirLayout, Task> Running = new(ReferenceEqualityComparer.Instance);

    /// <summary>Waits for a layout's leak rays (a headless check, before it reads them).</summary>
    public static void Wait(AirLayout layout)
    {
        Task? t;
        lock (Running)
            Running.TryGetValue(layout, out t);
        t?.Wait();
    }

    /// <summary>The leak rays here and now, on this thread (--design-check --air's trial of them).</summary>
    internal static void RunNow(AirLayout layout, List<DesignParts.Element> els, string name) => Run(layout, els, name);

    private static void Run(AirLayout L, List<DesignParts.Element> els, string name)
    {
        var all = new DesignCheck.TriSet();
        var shell = new bool[els.Count];
        for (var ei = 0; ei < els.Count; ei++)
        {
            var e = els[ei];
            shell[ei] = e.Kind == "floor";
            var l = e.Look;
            var q = Rot24.Quat(e.Rot);
            for (var v = 0; v + 2 < l.Vertices; v += 3)
            {
                Vector3 P(int k) => e.Origin + Vector3.Transform(new Vector3(l.Pos[k * 3], l.Pos[k * 3 + 1], l.Pos[k * 3 + 2]), q);
                all.Add(P(v), P(v + 1), P(v + 2), ei, false);
            }
        }
        if (all.Tris == 0)
            return;
        all.Build();
        var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var v in all.V)
            (lo, hi) = (Vector3.Min(lo, v), Vector3.Max(hi, v));
        var reach = (hi - lo).Length() + 1;
        var dirs = DesignCheck.Sphere(Rays);
        var axes = new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ };
        var seen = new List<Vector3>[L.Rooms.Length];
        for (var k = 0; k < L.Rooms.Length; k++)
        {
            seen[k] = [];
            var cp = L.Rooms[k];
            if (cp.NoShell)
                continue;
            int points = 0, rays = 0, out_ = 0;
            float surface = 0;
            foreach (var (bmin, bmax, _) in cp.Boxes)
            {
                var size = bmax - bmin;
                if (size.X < 0.4f || size.Y < 0.4f || size.Z < 0.4f)
                    continue;
                surface += 2 * (size.X * size.Y + size.Y * size.Z + size.X * size.Z);
                var inset = MathF.Min(0.3f, MathF.Min(size.X, MathF.Min(size.Y, size.Z)) * 0.3f);
                var (inLo, inHi) = (bmin + new Vector3(inset), bmax - new Vector3(inset));
                var n = Math.Max(1, (int)MathF.Round(MathF.Cbrt(PointsPerRoom * 2)));
                for (var i = 0; i < n; i++)
                    for (var j = 0; j < n; j++)
                        for (var m = 0; m < n; m++)
                        {
                            var p = new Vector3(Mix(inLo.X, inHi.X, i, n), Mix(inLo.Y, inHi.Y, j, n), Mix(inLo.Z, inHi.Z, m, n)) + new Vector3(0.013f, 0.021f, 0.017f);
                            if (L.CompAt(p) != k || all.Near(p, 0.12f, out _) >= 0)
                                continue;
                            var own = 0;
                            foreach (var a in axes)
                                if (all.Ray(p, a, reach, out _) is var t and >= 0 && shell[all.Owner[t]])
                                    own++;
                            if (own < 4)
                                continue; // (a point of the box outside the clipped shell)
                            points++;
                            seen[k].Add(p);
                            foreach (var dir in dirs)
                            {
                                rays++;
                                if (all.Ray(p, dir, reach, out _) < 0)
                                    out_++;
                            }
                        }
            }
            if (rays == 0 || out_ == 0)
                continue;
            var leak = Math.Clamp((float)out_ / rays * surface, MinLeak, MaxLeak);
            L.Leak[k] = leak;
            Console.WriteLine($"[air] \"{name}\": {cp.Name} leaks to the sky through its own meshes ({out_} of {rays} rays from {points} points): it can't hold air, about {leak * 1e4:0} cm2 open (find it with --design-check --gaps)");
        }

        // Each pane out of the ship: does a room it is a way of see the sky through it (a straight line from a point inside meets the pane
        // first, and nothing else after)? A pane over a wall or skin not cut behind it isn't a way at all: shattering it opens nothing.
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var ei = 0; ei < els.Count; ei++)
            index.TryAdd(els[ei].Id, ei);
        L.GlassSeen = new bool[L.Ways.Length];
        for (var i = 0; i < L.Ways.Length; i++)
        {
            var w = L.Ways[i];
            if (w.Kind != AirWayKind.Glass || w.Element == null || !index.TryGetValue(w.Element, out var ge))
            {
                L.GlassSeen[i] = true;
                continue;
            }
            var g = els[ge];
            var gf = index.TryGetValue(w.Element + DesignParts.FrameSuffix, out var fe) ? fe : ge; // (a window's frame counts as the window, as when they were one element)
            var gq = Rot24.Quat(g.Rot);
            var mid = (g.BoxMin + g.BoxMax) * 0.5f; // (its part's frame: turned into the ship's below)
            // (a room's glass, DesignParts.RoomGlass.cs, can lie on both sides of its room: its colliders' middles are on the glass, where its
            // bounds' middle is in the room)
            var hullAims = Math.Min(g.Hulls.Length, 24);
            foreach (var p in seen[w.A])
            {
                for (var t = 0; t < 9 + hullAims && !L.GlassSeen[i]; t++)
                {
                    // (the pane's middle and points round it, a little in from its bounds; then each of its colliders' middles)
                    var local = t < 9 ? mid + (g.BoxMax - g.BoxMin) * 0.3f * new Vector3(t % 3 - 1, (t / 3) - 1, ((t + 1) % 3) - 1) : Middle(g.Hulls[(t - 9) * g.Hulls.Length / hullAims].V);
                    var aim = g.Origin + Vector3.Transform(local, gq);
                    var dir = aim - p;
                    var len = dir.Length();
                    if (len < 0.01f)
                        continue;
                    if (all.Ray(p, dir / len, len + 0.5f, out _) is var hit and >= 0 && (all.Owner[hit] == ge || all.Owner[hit] == gf) && all.Ray(p, dir / len, reach, out _, tri => all.Owner[tri] == ge || all.Owner[tri] == gf) < 0)
                        L.GlassSeen[i] = true; // (it meets the pane first, and with the pane gone it would see the sky)
                }
                if (L.GlassSeen[i])
                    break;
            }
            if (!L.GlassSeen[i])
                Console.WriteLine($"[air] \"{name}\": the {w.Name} {w.Element} can't be seen from {L.Rooms[w.A].Name}: a wall or the skin is whole behind it, so it is no way out");
        }

        static Vector3 Middle(Vector3[] v)
        {
            var c = Vector3.Zero;
            foreach (var x in v)
                c += x;
            return v.Length > 0 ? c / v.Length : c;
        }

        static float Mix(float a, float b, int i, int n) => n == 1 ? (a + b) * 0.5f : a + (b - a) * i / (n - 1);
    }
}
