using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A client's picture of the mass horde's crowd (docs/sandbox/MASS-HORDE.md, "Network"): per network cell, how many crowd
/// zombies are in it and which way they are heading, from <see cref="Msg.ZCrowd"/> (protocol 71). The client never
/// knows where each crowd zombie is: its persistent visual agents (<see cref="CrowdAgents"/>) stand in for each cell's
/// zombies, walking its heading. The individual zombies near the players come in <see cref="Msg.ZEnts"/> as ever.
/// </summary>
public sealed class CrowdPicture
{
    public int Cols, Rows;
    public float Cell = 4f, MinX, MinZ, Y;

    /// <summary>The round the picture belongs to (a keyframe starts a new one); -1 none.</summary>
    public int Round = -1;

    public byte[] Count = [], Head = [];

    /// <summary>The types the crowd carries and their shares, as the last message said (HordeCrowd.Kinds.cs).</summary>
    public readonly CrowdKinds Kinds = new();

    /// <summary>Crowd zombies in the picture (the cells' counts summed).</summary>
    public int Total;

    /// <summary>Messages read and bytes in them (self-test, log).</summary>
    public int Reads;

    public long BytesRead;

    public void Clear()
    {
        Round = -1;
        Total = 0;
        if (Frame.On)
            FrameGen++;
        Frame = default;
        Ground = null;
        Kinds.Reset();
        Array.Clear(Count);
        Array.Clear(Head);
    }

    /// <summary>A keyframe: the grid's shape (allocates only when it changes) and every cell empty.</summary>
    public void Reset(int round, int cols, int rows, float cell, float minX, float minZ, float y)
    {
        Round = round;
        Cols = cols;
        Rows = rows;
        Cell = cell;
        MinX = minX;
        MinZ = minZ;
        Y = y;
        var n = cols * rows;
        if (Count.Length != n)
        {
            Count = new byte[n];
            Head = new byte[n];
        }
        else
        {
            Array.Clear(Count);
            Array.Clear(Head);
        }
        Total = 0;
    }

    /// <summary>A round world's window (HordeCrowd.Window.cs): the frame the picture's cells are in (off: the world's), and its ground, laid here a slice a frame.</summary>
    public CrowdFrame Frame;

    public CrowdWindowGround? Ground;

    /// <summary>Bumped when the frame changes (the drawing starts afresh).</summary>
    public int FrameGen;

    /// <summary>A keyframe's window: the frame from its origin (the same sums as the host's), and a new ground to lay when it moved.</summary>
    public void SetWindow(bool on, Vector3 origin)
    {
        if (!on)
        {
            if (Frame.On)
                FrameGen++;
            Frame = default;
            Ground = null;
            return;
        }
        if (Frame.On && Frame.O == origin)
            return;
        Frame = CrowdFrame.At(origin);
        Ground = World.Map.Planetoid is { } planet ? new CrowdWindowGround(planet, Frame) : null;
        DugSeq = -1; // (the notes from the first draw on are patched in once it is laid)
        FrameGen++;
    }

    /// <summary>The picture's ground for drawing: a round world's window ground once laid (a slice a call until then; null meanwhile), else the map's terrain.</summary>
    public TerrainData? GroundForDrawing(out bool waiting) => GroundForDrawing(out waiting, null);

    /// <summary>The dug notes (DugNotes) the window ground has caught up to (-1: none taken yet).</summary>
    public long DugSeq = -1;

    /// <summary>
    /// <see cref="GroundForDrawing(out bool)"/>, with the digs and fills since the window was begun probed into its heights
    /// (terrain brief J: the crowd is drawn on a pit's floor or a bank's top), a few a call.
    /// </summary>
    public TerrainData? GroundForDrawing(out bool waiting, DugNotes? dug)
    {
        if (dug != null && DugSeq < 0)
            DugSeq = dug.Seq;
        if (dug != null && Ground is { Ground: not null } laid && DugSeq < dug.Seq)
        {
            if (dug.Seq - DugSeq > DugNotes.Size)
                DugSeq = dug.Seq - DugNotes.Size;
            var budget = 1500;
            while (DugSeq < dug.Seq && budget > 0)
                if (dug.TryGet(DugSeq++, out var at, out var reach))
                {
                    var l = Frame.ToLocal(at);
                    if (MathF.Abs(l.X) < CrowdWindowGround.Half + reach && MathF.Abs(l.Z) < CrowdWindowGround.Half + reach)
                        budget -= 1 + laid.Reprobe(l.X - reach, l.Z - reach, l.X + reach, l.Z + reach);
                }
        }
        waiting = false;
        if (!Frame.On)
            return World.Map.Terrain;
        if (Ground is not { } g)
        {
            waiting = true;
            return null;
        }
        if (!g.Step(CrowdWindowGround.HN * 8, 1.0)) // (at most about 2,000 probes or 1 ms a frame: cold ground costs far more a probe)
            waiting = true;
        return g.Ground;
    }

    public void Set(int cell, byte count, byte head)
    {
        if ((uint)cell >= (uint)Count.Length)
            return;
        Total += count - Count[cell];
        Count[cell] = count;
        Head[cell] = head;
    }
}
