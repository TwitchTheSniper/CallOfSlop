namespace CallOfSlop;

/// <summary>Dug ground for the far view (PlanetRendererFar.cs): a cell's tops, averaged, read on the main thread.</summary>
public sealed partial class PlanetEdits
{
    /// <summary>
    /// The mean over cell (i, j)'s columns of each one's highest solid top (altitude; <see cref="Bedrock"/> for a column dug
    /// to nothing), or NaN where the cell is untouched. Caves and ledges under the top don't count: from afar only the top shows.
    /// </summary>
    public float CellTop(int face, int i, int j)
    {
        if (!Touched(face, i, j))
            return float.NaN;
        var first = SlotAt(face, i, j) - 1;
        var sum = 0.0;
        var n = Sub * Sub;
        for (var c = first; c < first + n; c++)
        {
            var k = _count[c];
            sum += k > 0 ? _spans[c][k * 2 - 1] : Bedrock;
        }
        return (float)(sum / n);
    }
}
