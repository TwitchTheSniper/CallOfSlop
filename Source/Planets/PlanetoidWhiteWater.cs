using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Where a planetoid's rivers run white (wave 3 of the Tangle terrain work): the foot of each falls segment and each
/// rapids segment as a spot, for the spray, the mist and the water's sound (<see cref="WaterSpray"/>). Worked out once
/// from the rivers' courses the first time it is asked for, on any peer, from the world file alone: nothing on the wire.
/// </summary>
public sealed partial class Planetoid
{
    /// <summary>One place where a river runs white.</summary>
    public readonly struct WhiteWaterSpot
    {
        /// <summary>Where the water lands (a fall's foot) or runs fastest (rapids), from the planetoid's centre.</summary>
        public readonly Vector3 Rel;
        /// <summary>Where it came over (a fall's lip, the rapids' head), from the centre.</summary>
        public readonly Vector3 Top;
        /// <summary>The way the water runs on (unit, along the ground) and up there (unit).</summary>
        public readonly Vector3 Flow, Up;
        /// <summary>Half the channel's width there, and how far the water falls over the segment (m).</summary>
        public readonly float Half, Drop;
        /// <summary>A fall (steeper than <see cref="FallGrad"/>) rather than rapids.</summary>
        public readonly bool Falls;

        public WhiteWaterSpot(Vector3 rel, Vector3 top, Vector3 flow, Vector3 up, float half, float drop, bool falls)
        {
            Rel = rel;
            Top = top;
            Flow = flow;
            Up = up;
            Half = half;
            Drop = drop;
            Falls = falls;
        }
    }

    /// <summary>A segment falling more than this (m a m) is a fall; more than <see cref="RapidsGrad"/>, rapids (as <see cref="RiverSummary"/> counts them).</summary>
    public const double FallGrad = 0.35, RapidsGrad = 0.04;

    [NotBaked]
    private WhiteWaterSpot[]? _whiteWater;

    /// <summary>Every place the rivers run white (none on a world without rivers).</summary>
    public WhiteWaterSpot[] WhiteWater => _whiteWater ??= MakeWhiteWater();

    private WhiteWaterSpot[] MakeWhiteWater()
    {
        var spots = new List<WhiteWaterSpot>();
        foreach (var p in Rivers)
        {
            if (p.River is not { } r)
                continue;
            var n = r.W.Length;
            for (var i = 0; i + 1 < n; i++)
            {
                if (r.Lake[i] || r.Grad[i] <= RapidsGrad)
                    continue;
                var falls = r.Grad[i] > FallGrad;
                // A fall down a tall cliff is several steep segments in a row: one spot, its top the first one's top,
                // its foot the last one's foot, so the spray boils up where the water really lands.
                var last = i;
                if (falls)
                    while (last + 2 < n && !r.Lake[last + 1] && r.Grad[last + 1] > FallGrad)
                        last++;
                var a = Dir(r, i);
                var b = Dir(r, last + 1);
                var top = a * (float)(Radius + r.W[i]);
                var foot = b * (float)(Radius + r.W[last + 1]);
                var up = Vector3.Normalize(b);
                // The way on: from the foot along the next segment (the water leaving the fall), else the way it came.
                var along = last + 2 < n ? Dir(r, last + 2) - b : b - Dir(r, last);
                along -= up * Vector3.Dot(along, up);
                var flow = along.LengthSquared() > 1e-12f ? Vector3.Normalize(along) : Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
                // Rapids: the middle of the run; a fall: its foot, where the water lands.
                var at = falls ? foot : (top + foot) * 0.5f;
                spots.Add(new WhiteWaterSpot(at, top, flow, up, (float)(r.Half[i] + r.Half[last + 1]) * 0.5f, (float)(r.W[i] - r.W[last + 1]), falls));
                i = last;
            }
        }
        return spots.ToArray();

        static Vector3 Dir(RiverData r, int i) => new((float)r.P[i * 3], (float)r.P[i * 3 + 1], (float)r.P[i * 3 + 2]);
    }
}
