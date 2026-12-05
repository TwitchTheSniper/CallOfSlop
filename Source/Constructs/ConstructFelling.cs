using System.Numerics;
using System.Runtime.InteropServices;

namespace CallOfSlop;

// Heavy bodies fell trees (Sean, 2026-12-03). A planet's trunks are solid to constructs (PlanetFlora.GatherTrunks), so a 45 t
// rig on Tangle stopped dead at the first tree it met. Now a free body of at least FellMass that drives into a trunk at
// FellSpeed or more fells it: the tick's contacts with that trunk are dropped, and after the physics the server digs a small
// crater at its foot (the stump torn out). Trees never grow on dug ground, so the tree is gone for collision, drawing,
// people, shots and zombies, the dig is saved with the world's ground and sent to every client: no message of its own.
// A lighter vehicle still stops at a tree, as before.

public static partial class ConstructPhysics
{
    /// <summary>The least mass (kg) of a body that fells a tree it drives into (Sean's choice: about 20 t).</summary>
    public const float FellMass = 20000f;

    /// <summary>The least speed (m/s) at which a body's point meets a trunk, towards its axis, to fell it: a heavy rig at rest against one doesn't.</summary>
    public const float FellSpeed = 0.25f;

    /// <summary>How far (m) a contact point may lie outside a trunk's box and still count as on it.</summary>
    private const float FellReach = 0.3f;

    /// <summary>The world whose trees this step may fell (set each step by <see cref="Step"/>; null: none may: no live ground, or a tool's world).</summary>
    private static ConstructWorld? _fellWorld;

    /// <summary>
    /// The candidates <paramref name="from"/>..<paramref name="n"/> of body <paramref name="c"/> against the planet's trunks and
    /// rocks in <c>_gather</c>: those on a trunk the body drives into hard enough are dropped and the trunk is queued to fell.
    /// Returns the new end of the candidates. No allocation (a few trunks a group at most).
    /// </summary>
    private static int Fell(Construct c, int from, int n)
    {
        var world = _fellWorld;
        if (world == null || c.Mass < FellMass || c.Anchored || n <= from)
            return n;
        var shapes = CollectionsMarshal.AsSpan(_gather);
        Span<int> felled = stackalloc int[8];
        var nf = 0;
        for (var k = from; k < n; k++)
        {
            var p = _cand[k].P;
            var t = TrunkAt(shapes, p, out var radial);
            if (t < 0 || felled[..nf].Contains(t) || nf == felled.Length)
                continue;
            if (-Vector3.Dot(c.PointVel(p), radial) < FellSpeed)
                continue; // (resting against it, or sliding past: it stands)
            ref readonly var box = ref shapes[t].Box;
            var foot = box.Center - box.AxisY * box.Half.Y;
            if (!world.QueueFell(foot))
                continue; // (its fell was refused before, or the queue is full: it stays solid)
            felled[nf++] = t;
        }
        if (nf == 0)
            return n;
        var kept = from;
        for (var k = from; k < n; k++)
            if (!felled[..nf].Contains(TrunkAt(shapes, _cand[k].P, out _)))
                _cand[kept++] = _cand[k];
        return kept;
    }

    /// <summary>The trunk in <paramref name="shapes"/> point <paramref name="p"/> lies on (nearest its axis), or -1; <paramref name="radial"/>: from its axis out to the point, unit.</summary>
    private static int TrunkAt(ReadOnlySpan<ContactShape> shapes, Vector3 p, out Vector3 radial)
    {
        radial = default;
        var best = -1;
        var bestD = float.MaxValue;
        for (var i = 0; i < shapes.Length; i++)
        {
            ref readonly var s = ref shapes[i];
            if (s.Id.Kind != ShapeKind.Trunk || s.Type != ContactShape.TypeBox)
                continue;
            var rel = p - s.Box.Center;
            var along = Vector3.Dot(rel, s.Box.AxisY);
            if (MathF.Abs(along) > s.Box.Half.Y + FellReach)
                continue;
            var out_ = rel - s.Box.AxisY * along;
            var d = out_.Length();
            if (d > s.Box.Half.X * 1.5f + FellReach || d >= bestD || d < 1e-4f)
                continue;
            best = i;
            bestD = d;
            radial = out_ / d;
        }
        return best;
    }
}

public sealed partial class ConstructWorld
{
    /// <summary>The most trees one tick fells, and the most refused feet remembered.</summary>
    private const int MaxFells = 16, MaxFellRefused = 32;

    /// <summary>How wide (m) the crater a felled tree leaves at its foot is: a column or two of the half-metre ground, the stump torn out.</summary>
    public const float FellPit = 0.7f;

    private readonly Vector3[] _fells = new Vector3[MaxFells];
    private int _fellCount;
    private readonly Vector3[] _fellRefused = new Vector3[MaxFellRefused];
    private int _fellRefusedCount, _fellRefusedNext;
    private bool _fellFullLogged;

    /// <summary>Trees felled in this world so far (the checks read it).</summary>
    public int Felled;

    /// <summary>Can this world's ground take a fell this step (the server's, ground dug live)?</summary>
    internal bool FellsLive => ScoopGround is { Live: true, LogRoom: true };

    /// <summary>Queues the tree standing at <paramref name="foot"/> to fell after the physics; false if it can't be (refused before, or the queue is full).</summary>
    internal bool QueueFell(Vector3 foot)
    {
        for (var i = 0; i < _fellRefusedCount; i++)
            if (Vector3.DistanceSquared(_fellRefused[i], foot) < 0.01f)
                return false;
        for (var i = 0; i < _fellCount; i++)
            if (Vector3.DistanceSquared(_fells[i], foot) < 0.01f)
                return true; // (another group of the body, or another body, met it this tick too)
        if (_fellCount >= MaxFells)
        {
            if (!_fellFullLogged)
                Console.WriteLine($"[fell] more than {MaxFells} trees in one tick: the rest stand this tick");
            _fellFullLogged = true;
            return false;
        }
        _fells[_fellCount++] = foot;
        return true;
    }

    /// <summary>Server, after the physics: digs out each queued tree's foot (<see cref="FellPit"/>), which fells it everywhere.</summary>
    private void StepFells(IWorldQuery query)
    {
        if (_fellCount == 0)
            return;
        var g = ScoopGround;
        for (var i = 0; i < _fellCount; i++)
        {
            var foot = _fells[i];
            // (felled only if the tree's own column was dug: a crater that changed only the columns beside it leaves it standing,
            // and without this the rig would be let through it again each tick, a new crater each time)
            if (g is { Live: true, LogRoom: true } && g.Dig(new DigOp(DigKind.Crater, foot, FellPit)) > 0
                && (query is not PhysicsWorld { Planet.Flora: { } flora } || flora.IsDug(foot)))
            {
                Felled++;
                Console.WriteLine($"[fell] a tree felled at {foot.X:0.0},{foot.Y:0.0},{foot.Z:0.0}");
                continue;
            }
            Console.WriteLine($"[fell] REFUSED: the ground at {foot.X:0.0},{foot.Y:0.0},{foot.Z:0.0} took no dig: the tree stands");
            _fellRefused[_fellRefusedNext] = foot;
            _fellRefusedNext = (_fellRefusedNext + 1) % MaxFellRefused;
            _fellRefusedCount = Math.Min(_fellRefusedCount + 1, MaxFellRefused);
        }
        _fellCount = 0;
    }
}
