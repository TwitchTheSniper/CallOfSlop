using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Where the ground was dug or filled lately (terrain brief J, docs/sandbox/WILDS.md "Earthworks"): a ring of the last
/// <see cref="Size"/> ops' reach (a ball round each), numbered in order, so what the zombies laid over the ground (the
/// individuals' fields, CurvedFlow.cs; the crowd window's cells and heights, HordeCrowd.Window.cs) can ask whether
/// anything changed under it since it last looked, and where. Both sides note what they apply (the server in
/// <c>Game.Dig</c>, a client as its <see cref="Msg.TerrainDig"/> ops land); a pit block (a save's or a joiner's state) is
/// no note: what reads the ground after it is laid after it. No allocation after the first.
/// </summary>
public sealed class DugNotes
{
    /// <summary>Notes kept: a reader further behind than this takes everything as changed.</summary>
    public const int Size = 1024;

    /// <summary>A note's reach past its op's own (m): a slump, a smoothed edge and the skin's shared corners reach a little further.</summary>
    public const float Margin = 2f;

    private readonly Vector3[] _at = new Vector3[Size];
    private readonly float[] _reach = new float[Size];

    /// <summary>Notes made so far (the next one's number).</summary>
    public long Seq { get; private set; }

    /// <summary>Notes the op <paramref name="op"/> (applied: it changed something).</summary>
    public void Note(in DigOp op)
    {
        if (op.Kind == DigKind.PitBlock)
            return;
        var at = op.At;
        var reach = op.Radius;
        if (GroundShape.HasTo(op.Kind))
        {
            at = (op.At + op.To) * 0.5f;
            reach += Vector3.Distance(op.At, op.To) * 0.5f;
            if (op.Kind == DigKind.BenchCut)
                reach += GroundShape.BenchMaxHeight * 0.5f; // (its top is the far end's height)
        }
        else if (op.Kind == DigKind.Crater)
            reach *= 1.2f;
        var k = (int)(Seq % Size);
        _at[k] = at;
        _reach[k] = reach + Margin;
        Seq++;
    }

    /// <summary>
    /// Has the ground changed within <paramref name="reach"/> m of <paramref name="at"/> since note <paramref name="seen"/>?
    /// Moves <paramref name="seen"/> on to now. A reader left further behind than the ring holds is told yes.
    /// </summary>
    public bool ChangedNear(ref long seen, Vector3 at, float reach)
    {
        var now = Seq;
        if (seen >= now)
            return false;
        var from = seen;
        seen = now;
        if (now - from > Size)
            return true;
        for (var s = from; s < now; s++)
        {
            var k = (int)(s % Size);
            var r = reach + _reach[k];
            if (Vector3.DistanceSquared(_at[k], at) < r * r)
                return true;
        }
        return false;
    }

    /// <summary>Note <paramref name="s"/> (no older than <see cref="Size"/> behind <see cref="Seq"/>): its middle and reach.</summary>
    public bool TryGet(long s, out Vector3 at, out float reach)
    {
        if (s < 0 || s >= Seq || Seq - s > Size)
        {
            at = default;
            reach = 0;
            return false;
        }
        var k = (int)(s % Size);
        at = _at[k];
        reach = _reach[k];
        return true;
    }
}
