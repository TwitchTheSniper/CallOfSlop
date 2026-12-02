using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Hard rock (terrain brief G; docs/sandbox/TERRAIN-DIGGING.md "Hard rock"): how hard a cut is against dirt, one rule for every tool that
/// digs. The ground drill's rate, a scoop's push and bite (ConstructScoops), a cutter's energy a cubic metre (ConstructCutters) and a drill
/// rig's bore (ConstructDrillRig) all read it. Each kind of ground has its <see cref="DiggingTable.Hardness"/>; native stone is also times
/// its rock layer's factor (<see cref="Layer"/>: the world's strata band at that height, by the band's shade, so a band that digs hard is
/// the same colour everywhere on a world); ground a fill laid (a blast's rubble, a tipped heap) digs as <see cref="DiggingTable.LooseHardness"/>
/// whatever it is made of; an ore body's share as <see cref="DiggingTable.OreHardness"/>. Pure functions of the ground and the table, so a
/// client works out the same as its server. Allocates nothing.
/// </summary>
public static class GroundHardness
{
    /// <summary>The strata band a height is in (TerrainData.StrataRock's band number, before its soft top edge).</summary>
    public static int Band(TerrainSurface s, float h, float warp)
    {
        var u = (h + warp) / s.StrataBand;
        u += 0.4 * Math.Sin(u * 0.9 + 1.3 * Math.Sin(u * 0.37));
        return (int)Math.Floor(u);
    }

    /// <summary>The shade a band is drawn in (TerrainData.StrataBand's hash), out of <paramref name="shades"/>.</summary>
    public static int ShadeOf(int band, int shades)
    {
        var hsh = unchecked((uint)band * 2654435761u) ^ 0x5bd1e995u;
        hsh ^= hsh >> 15;
        hsh *= 0x2c1b3c6du;
        hsh ^= hsh >> 12;
        return (int)(hsh % (uint)Math.Max(shades, 1));
    }

    /// <summary>The rock layer's factor on native stone at a world point (1 on a map with no ground). A world with no strata drawn still has bands.</summary>
    public static float Layer(Vector3 at, DiggingTable t)
    {
        var layers = t.Layers;
        if (layers.Length <= 1)
            return layers.Length == 1 ? layers[0] : 1f;
        var map = World.Map;
        TerrainSurface s;
        float h, warp;
        if (map.Terrain is { } tr)
        {
            s = tr.Surface;
            h = at.Y;
            warp = (float)(s.StrataTilt * TerrainGen.ValueNoise(at.X / 900.0, at.Z / 900.0, 6151) + s.StrataWobble * TerrainGen.ValueNoise(at.X / 31.0, at.Z / 31.0, 6152));
        }
        else if (map.Planetoid is { } pl)
        {
            s = pl.Surface;
            var rel = new Vector3((float)(at.X - pl.Cx), (float)(at.Y - pl.Cy), (float)(at.Z - pl.Cz));
            h = rel.Length() - (float)pl.Radius;
            warp = TerrainData.StrataWarp(s, rel);
        }
        else
            return 1f;
        var shade = ShadeOf(Band(s, h, warp), s.Strata?.Length ?? layers.Length);
        return layers[shade % layers.Length];
    }

    /// <summary>
    /// How hard a measured cut is against dirt: <paramref name="vol"/> by kind (a Measure's), <paramref name="loose"/> the laid share of
    /// each (<see cref="IDigGround.Loose"/>), <paramref name="oreShare"/> an ore body's share of the native ground, <paramref name="at"/>
    /// where its stone's layer is read. 1 for nothing.
    /// </summary>
    public static float Of(DiggingTable t, ReadOnlySpan<float> vol, ReadOnlySpan<float> loose, float oreShare, Vector3 at)
    {
        var total = 0f;
        var weighed = 0f;
        var native = 0f;
        for (var k = 0; k < vol.Length; k++)
        {
            var laid = MathF.Min(MathF.Max(k < loose.Length ? loose[k] : 0, 0), vol[k]);
            var own = vol[k] - laid;
            total += vol[k];
            native += own;
            weighed += laid * t.LooseHardness;
            if (own > 0)
                weighed += own * (1 - oreShare) * t.Hardness[k] * (k == (int)GroundKind.Stone ? Layer(at, t) : 1f);
        }
        weighed += native * oreShare * t.OreHardness;
        return total > 1e-6f ? weighed / total : 1f;
    }

    /// <summary>Measures <paramref name="op"/> into <paramref name="vol"/> (its total returned) and how hard it is (<see cref="Of"/>), ore share given.</summary>
    public static float Measure(IDigGround g, in DigOp op, DiggingTable t, Span<float> vol, float oreShare, out float hard)
    {
        var loose = g.Loose;
        Array.Clear(loose);
        var total = g.Measure(in op, t.Ground, t.StoneDepth, vol);
        hard = Of(t, vol, loose, oreShare, op.At);
        return total;
    }
}
