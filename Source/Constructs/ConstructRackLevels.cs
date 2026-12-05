using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Pallet racks (storage brief A, Sean 2026-12-05; docs/sandbox/constructs/production.md "Pallet racks"; parts from
/// PieceRackParts.cs, <c>Constructs/Parts/Racking</c>). A <b>Rack Beam Level</b> is an open pad (<c>storage.pieces.open</c> and
/// <c>level</c>) welded between two <b>Rack Uprights</b> at any 0.5 m step: it takes what a pad takes, packs side by side as a Pad Tile
/// pad does (<see cref="ConstructRackPack.TilePad"/>), and shows the real pieces. Its hold's top is the underside of the next level over
/// it, else the top of the uprights at its ends (at least <see cref="MinHold"/> over its deck). Each level is its own store.
/// Built at the rebuild on every peer from the parts alone (after the pads, in <see cref="ConstructPads.Build"/>): each level's hold, seen
/// as a derived def in <see cref="Construct.PadDefs"/> (made once per height and kept), so whatever reads a rack's hold through
/// <see cref="ConstructPads.RackDef"/> (packing, F, the take-in, the drawing) sees it. Nothing is saved or sent: a save keeps the kinds
/// and the places are packed again for the hold (<see cref="ConstructRackPack.Ensure"/>). A level with another over it is
/// <see cref="Covered"/>: cranes and arms reach down from above, so their point lists skip it (hands only, until the aisle stacker).
/// </summary>
public static class ConstructRackLevels
{
    public const float MinHold = 1f; // m of hold a top level keeps over its deck however short its uprights are
    public const float MaxHold = 8f; // ...and at most
    private const float Reach = 0.25f; // how far past a level's ends an upright may stand and still cap it (its own are welded on, 0)
    private const float Under = 0.02f; // between the hold's top and the underside of the level over it
    private const float Overlap = 0.05f; // how far two boxes must overlap across and along to be over or beside each other

    private static readonly Dictionary<(ConstructPartDef Def, int TopMm, bool Covered), ConstructPartDef> _defs = [];
    private static readonly Lock _gate = new();

    /// <summary>Does the body have a rack level (any peer, at the rebuild)?</summary>
    public static bool Any(Construct c)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (c.Parts[i].D.IsRackLevel)
                return true;
        return false;
    }

    /// <summary>Is rack level <paramref name="part"/> under another level (lifters from above don't serve it)? False for any other part.</summary>
    public static bool Covered(Construct c, int part) => (uint)part < (uint)c.PartCount && ConstructPads.RackDef(c, part).RackCovered;

    /// <summary>
    /// Each level's hold from the levels and uprights about it (<c>c.PadDefs</c> sized and cleared by the caller). Levels and uprights
    /// against each other: a warehouse of a few hundred levels is a few hundred thousand box tests at a rebuild, nothing per tick.
    /// </summary>
    internal static void Build(Construct c)
    {
        var n = c.PartCount;
        using var scratch = Scratch.Begin();
        var list = scratch.Take<ushort>(n);
        var m = 0;
        for (var i = 0; i < n; i++)
            if (!c.Parts[i].Broken && (c.Parts[i].D.IsRackLevel || c.Parts[i].D.IsRackUpright))
                list[m++] = (ushort)i;
        for (var a = 0; a < m; a++)
        {
            int i = list[a];
            var d = c.Parts[i].D;
            if (!d.IsRackLevel)
                continue;
            ConstructRackPack.Hold(d, out var lo, out var hi);
            var inv = Rot24.Inverse(c.Parts[i].Rot);
            float above = float.MaxValue, posts = float.MinValue;
            for (var b = 0; b < m; b++)
            {
                int j = list[b];
                if (j == i || c.Parts[j].Seg != c.Parts[i].Seg)
                    continue;
                BoxIn(c, j, i, inv, out var bmin, out var bmax);
                if (c.Parts[j].D.IsRackLevel)
                {
                    // Another level over this one's hold (across and along), its underside over this one's floor: the hold stops under it.
                    if (bmin.Y > lo.Y + 0.05f && Over(bmin.X, bmax.X, lo.X, hi.X) && Over(bmin.Z, bmax.Z, lo.Z, hi.Z))
                        above = MathF.Min(above, bmin.Y);
                }
                else if (bmax.Y > lo.Y && Over(bmin.Z, bmax.Z, lo.Z, hi.Z) && bmin.X < hi.X + Reach && bmax.X > lo.X - Reach)
                    posts = MathF.Max(posts, bmax.Y); // (an upright at its ends, or a section stacked on one: the frame's top)
            }
            var covered = above < float.MaxValue;
            float top;
            if (covered)
                top = above - Under;
            else if (posts > float.MinValue)
                top = MathF.Max(posts, lo.Y + MinHold);
            else
                continue; // (a level on its own, or on its uprights' foot: its own hold)
            top = Math.Clamp(top, lo.Y + 0.1f, lo.Y + MaxHold);
            c.PadDefs[i] = Derived(d, top, covered);
        }
    }

    private static bool Over(float a0, float a1, float b0, float b1) => MathF.Min(a1, b1) - MathF.Max(a0, b0) > Overlap;

    /// <summary>Part <paramref name="j"/>'s bounds in part <paramref name="i"/>'s frame (<paramref name="inv"/>: i's turn undone), as a box.</summary>
    private static void BoxIn(Construct c, int j, int i, byte inv, out Vector3 min, out Vector3 max)
    {
        ref readonly var pj = ref c.Parts[j];
        var dj = pj.D;
        var mid = pj.Pos + Rot24.Apply(pj.Rot, (dj.BoundsMin + dj.BoundsMax) * 0.5f);
        var half = Rot24.ApplyHalf(pj.Rot, (dj.BoundsMax - dj.BoundsMin) * 0.5f);
        var at = Rot24.Apply(inv, mid - c.Parts[i].Pos);
        half = Rot24.ApplyHalf(inv, half);
        min = at - half;
        max = at + half;
    }

    /// <summary>The level's def with its hold's top at <paramref name="top"/> (its own frame), kept per height.</summary>
    private static ConstructPartDef Derived(ConstructPartDef level, float top, bool covered)
    {
        var mm = (int)MathF.Round(top * 1000);
        var key = (level, mm, covered);
        lock (_gate)
        {
            if (_defs.TryGetValue(key, out var d))
                return d;
            d = level.ShallowCopy();
            d.RackHoldMax = new Vector3(level.RackHoldMax.X, mm / 1000f, level.RackHoldMax.Z);
            d.RackSection = new Vector2(level.RackSection.X, d.RackHoldMax.Y - d.RackHoldMin.Y);
            d.RackCovered = covered;
            _defs[key] = d;
            return d;
        }
    }
}
