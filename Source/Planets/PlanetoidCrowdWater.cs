namespace CallOfSlop;

public sealed partial class Planetoid
{
    /// <summary>
    /// The crowd window's walls (CrowdWindow.cs): is the ground at unit direction (x, y, z), height h, water deeper than
    /// <paramref name="wade"/> m? A sea's water is always too deep; a river's is by its depth across the channel, so the
    /// crowd wades its edges and stops at the middle of a deep one; a flooded pit's by its depth over h.
    /// </summary>
    public bool CrowdDeepWater(System.Numerics.Vector3 dir, float h, float wade)
    {
        double x = dir.X, y = dir.Y, z = dir.Z;
        if (_edits is { Any: true, Wet: true } e && e.DugWater(x, y, z, out var level, out var top, out var sea))
        {
            // Dug ground near a sea (PlanetEditsWater.cs), as WaterDepth reads it: a flooded column's water over the ground
            // at h (a cave's floor under its top, or ground over the level: dry); a column of the sea's own is the sea, too deep.
            if (float.IsNaN(level) || h > level + WaterTolerance || h < top - 0.5f)
                return false;
            return sea || level - h > wade;
        }
        foreach (var p in Seas)
        {
            if (!p.Flag || Math.Abs(h - p.G) > Quantum)
                continue;
            var c = x * p.Dx + y * p.Dy + z * p.Dz;
            if (c <= p.CosReach)
                continue;
            if (SeaWeight(p, x, y, z, Math.Acos(Math.Clamp(c, -1, 1)) * Radius, out _) > 0)
                return true;
        }
        return Rivers.Length > 0 && RiverWater(x, y, z, h, out var depth, out _, out _) && depth > wade;
    }
}
