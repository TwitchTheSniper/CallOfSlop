using System.Numerics;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Where a design's compartments are (docs/sandbox/PRESSURE.md), with no game types: which rooms make one compartment (the segments of one
/// room, by <see cref="Room.Group"/>), each room's box out to the hull (<see cref="DesignScene.Outer"/>) and, for a room out to the hull, its
/// walls sampled (<see cref="DesignScene.Edges"/>), so a point can be put in its compartment with nothing allocated. The game's air layout
/// (Constructs/DesignParts.Air.cs, <c>AirLayout</c>) and the service network (DesignNetwork.Route.cs) both ask this one query, so the network's
/// flap valves fall where the game's bulkheads are, in the game and on the designer page alike.
/// </summary>
public static class DesignAirBounds
{
    public const int EdgeAlong = 48, EdgeUp = 8;

    /// <summary>A room out to the hull's walls, sampled: the cell's left and right edges, <see cref="EdgeAlong"/> by <see cref="EdgeUp"/>.</summary>
    public sealed record EdgeTable(float Z0, float Z1, float Floor, float Height, float[] Lo, float[] Hi);

    /// <summary>Each room's compartment (by the room's index): the segments of one room are one, numbered in the order their first room
    /// comes. <paramref name="count"/> is how many there are.</summary>
    public static int[] Compartments(ShipDesign d, out int count)
    {
        var n = d.Rooms.Count;
        var root = new int[n];
        for (var i = 0; i < n; i++)
            root[i] = i;
        int Find(int i) => root[i] == i ? i : root[i] = Find(root[i]);
        for (var a = 0; a < n; a++)
            for (var b = a + 1; b < n; b++)
                if (d.Rooms[a].Group != 0 && d.Rooms[a].Group == d.Rooms[b].Group)
                    root[Find(a)] = Find(b);
        var comp = new int[n];
        var compOf = new Dictionary<int, int>();
        count = 0;
        for (var i = 0; i < n; i++)
        {
            var f = Find(i);
            if (!compOf.TryGetValue(f, out var k))
                compOf[f] = k = count++;
            comp[i] = k;
        }
        return comp;
    }

    /// <summary>A room's box out to the hull as two corners (the ship's frame).</summary>
    public static (Vector3 Min, Vector3 Max) OuterBox(ShipDesign d, Room r)
    {
        var ob = DesignScene.Outer(d, r);
        return (new Vector3((float)ob[0], (float)ob[2], (float)ob[4]), new Vector3((float)ob[1], (float)ob[3], (float)ob[5]));
    }

    /// <summary>Samples the walls of every room out to the hull (null for a box room, and for every room of a stacked design).</summary>
    public static EdgeTable?[] Sample(ShipDesign d)
    {
        var t = new EdgeTable?[d.Rooms.Count];
        if (d.Stacked)
            return t;
        for (var ri = 0; ri < d.Rooms.Count; ri++)
        {
            var r = d.Rooms[ri];
            if (!r.ToHull)
                continue;
            var dk = d.DeckOf(r);
            var (lo, hi) = (new float[EdgeAlong * EdgeUp], new float[EdgeAlong * EdgeUp]);
            for (var i = 0; i < EdgeAlong; i++)
                for (var j = 0; j < EdgeUp; j++)
                {
                    // (the widest of the cell's corners and middle: a cell is in if any of it is)
                    double l = double.MaxValue, rr = double.MinValue;
                    foreach (var (fi, fj) in (ReadOnlySpan<(double, double)>)[(0, 0), (1, 0), (0, 1), (1, 1), (0.5, 0.5)])
                    {
                        var z = r.Z0 + (r.Z1 - r.Z0) * (i + fi) / EdgeAlong;
                        var y = Math.Max(0.05, dk.Height * (j + fj) / EdgeUp);
                        var (el, er) = DesignScene.Edges(d, r, z, y);
                        (l, rr) = (Math.Min(l, el), Math.Max(rr, er));
                    }
                    (lo[i * EdgeUp + j], hi[i * EdgeUp + j]) = ((float)l, (float)rr);
                }
            t[ri] = new EdgeTable((float)r.Z0, (float)r.Z1, (float)dk.Floor, (float)dk.Height, lo, hi);
        }
        return t;
    }

    /// <summary>A room out to the hull: <paramref name="p"/> within its walls at that height and place along it, not only its outer box
    /// (true for a room with no table). Allocates nothing: the game asks it every tick for everyone aboard.</summary>
    public static bool InHullRoom(EdgeTable?[] tables, int ri, Vector3 p)
    {
        if (ri >= tables.Length || tables[ri] is not { } t)
            return true;
        var i = Math.Clamp((int)((p.Z - t.Z0) / (t.Z1 - t.Z0) * EdgeAlong), 0, EdgeAlong - 1);
        var j = Math.Clamp((int)((p.Y - t.Floor) / t.Height * EdgeUp), 0, EdgeUp - 1);
        return p.X >= t.Lo[i * EdgeUp + j] - 0.15f && p.X <= t.Hi[i * EdgeUp + j] + 0.15f;
    }
}
