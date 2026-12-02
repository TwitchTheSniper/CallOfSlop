using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Ground that can be dug (docs/sandbox/TERRAIN-DIGGING.md): a flat map's terrain (<see cref="TerrainEdits"/>) or a
/// planetoid (<see cref="PlanetEdits"/>, docs/planets/PLANETS.md "Digging"). The game's digging (blasts, the ground drill,
/// the network log) works through this, so it doesn't care which.
/// </summary>
public interface IDigGround
{
    /// <summary>Applies one op (logged when it changed something). Returns the columns it changed.</summary>
    int Apply(DigOp op);

    /// <summary>
    /// The recent ops applied, in order (<see cref="PitBlocks.LogWindow"/> or more): a count for checks, not what joiners or saves replay
    /// (<see cref="State"/>). Empty only when nothing was dug since the map was last restored.
    /// </summary>
    List<DigOp> Ops { get; }

    /// <summary>Ops logged since the map was last restored (the log itself keeps only the recent ones).</summary>
    long Applied { get; }

    /// <summary>
    /// The ground as state (<see cref="PitBlocks"/>): a pit block for every drawing block holding dug ground, nearest <paramref name="near"/> first,
    /// into <paramref name="into"/>. Applied to the map's own ground in any order, it gives this ground bit for bit. What a world save writes and a
    /// joiner is sent.
    /// </summary>
    void State(List<DigOp> into, Vector3 near);

    /// <summary>The server's tick: keeps the blocks' state ready, a few a tick (<see cref="PitBlocks.Upkeep"/>). Returns the blobs written.</summary>
    int Upkeep();

    /// <summary>What an op would take out or put in, by kind of ground, without changing anything. Returns the total (cubic metres).</summary>
    float Measure(in DigOp op, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> byKind);

    /// <summary>
    /// What a shaping op (<see cref="GroundShape"/>) would change, without changing anything: the cubic metres it cuts away, by kind of
    /// ground, into <paramref name="cutByKind"/> (returned as the total), and the cubic metres it fills in.
    /// </summary>
    float MeasureShape(in DigOp op, ReadOnlySpan<GroundKind> surfaceGives, float stoneDepth, Span<float> cutByKind, out float fill);

    /// <summary>
    /// The cubic metres of laid ground (a fill's, by its kind) that the measures since this was last cleared counted as cut: loose ground,
    /// which digs at <see cref="DiggingTable.LooseHardness"/> (GroundHardness.cs). The caller clears it before measuring.
    /// </summary>
    float[] Loose { get; }

    /// <summary>Would a fill put new ground inside the world box <paramref name="min"/>..<paramref name="max"/>?</summary>
    bool FillTouches(in DigOp op, Vector3 min, Vector3 max);

    /// <summary>How far a point is above the ground's surface as built (straight up there), for the fill's height limit.</summary>
    float AboveBuilt(Vector3 p);

    /// <summary>Every change undone and the log emptied.</summary>
    void Clear();

    /// <summary>
    /// Room made ahead for <paramref name="columns"/> more dug columns past those already made room for, at most <paramref name="most"/> of their span
    /// lists a call (a big crater's, over the ticks before its first band: Game.MegaDigTick), so the band that first digs them makes nothing. Returns
    /// how many are still to make: pass that back next time.
    /// </summary>
    int Reserve(int columns, int most);
}
