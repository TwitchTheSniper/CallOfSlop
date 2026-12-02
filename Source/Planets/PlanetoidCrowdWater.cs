namespace CallOfSlop;

public sealed partial class Planetoid
{
    /// <summary>
    /// The crowd window's walls (CrowdWindow.cs): is the ground at unit direction (x, y, z), height h, water deeper than
    /// <paramref name="wade"/> m? A sea's water is always too deep; a river's is by its depth across the channel, so the
    /// crowd wades its edges and stops at the middle of a deep one.
    /// </summary>
    public bool CrowdDeepWater(System.Numerics.Vector3 dir, float h, float wade)
    {
        double x = dir.X, y = dir.Y, z = dir.Z;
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
