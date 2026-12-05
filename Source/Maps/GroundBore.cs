using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A bore (<see cref="DigKind.Bore"/>, docs/sandbox/TERRAIN-DIGGING.md "Bores"): a round cut of a radius along a straight line, any way
/// at all, its ends round (a capsule, so bores laid end to end along a turning line leave no wedge between them). Shared by flat ground
/// (TerrainEditsBore.cs: vertical columns) and planetoids (PlanetEditsBore.cs: radial columns): each column is a line, and the capsule
/// cuts it in one interval (a capsule is convex), found in closed form with products and square roots only, so every peer cuts the same.
/// <para>A flat-floored bore keeps its floor on a plane along its line <see cref="FloorDrop"/> of its radius under it (across the line
/// level with the ground's up), or, steeper than the floor can follow, on a level floor that far under its lower end (a shaft's flat
/// foot). A held bore's roof stands however thin; any other falls in under <see cref="TerrainEdits.MinRoof"/> as a scoop's does.</para>
/// <para>A bucket wheel's slice (<see cref="DigKind.WheelCut"/>) is the same round cut with flat ends: the wheel's disc swept along its axle,
/// so the floor it leaves is the rim's arc. Up to <see cref="WheelMaxRadius"/> round.</para>
/// </summary>
public readonly struct GroundBore
{
    /// <summary>The longest bore (metres, end to end); one past it changes nothing on every peer.</summary>
    public const float MaxLength = 32f;

    /// <summary>The widest bore's radius (metres).</summary>
    public const float MaxRadius = 6f;

    /// <summary>The narrowest bore's radius (metres): a column is half a metre wide.</summary>
    public const float MinRadius = 0.25f;

    /// <summary>The biggest wheel cut's radius (metres): a 40 m wheel. A bigger wheel cuts bench boxes.</summary>
    public const float WheelMaxRadius = 20f;

    /// <summary>A flat floor lies this share of the radius under the line (a 6 m bore's floor is 4.8 m wide).</summary>
    public const float FloorDrop = 0.6f;

    /// <summary>A line closer to the ground's up than this (the up's share left across it, squared) has no floor plane: a shaft's foot is level.</summary>
    private const double SteepAcross2 = 0.04;

    private readonly double _ax, _ay, _az, _bx, _by, _bz, _dx, _dy, _dz, _len, _r2;
    private readonly double _nx, _ny, _nz, _h; // the floor's plane: (p - A).n >= -h (a flat floor along the line)
    private readonly double _ux, _uy, _uz, _foot; // the foot: p.u >= foot (a flat floor under a steep line's lower end)
    private readonly bool _plane, _flatFoot, _flatEnds;

    /// <summary>Is it held (its roof stands however thin)?</summary>
    public readonly bool Held;

    /// <summary>Its radius (metres).</summary>
    public readonly float Radius;

    /// <summary>Its length, end to end (metres).</summary>
    public float Length => (float)_len;

    public static bool IsHeld(DigKind k) => k is DigKind.BoreHeld or DigKind.BoreHeldFlat;

    public static bool Flat(DigKind k) => k is DigKind.BoreFlat or DigKind.BoreHeldFlat;

    /// <summary>The bore kind with these options.</summary>
    public static DigKind Kind(bool flat, bool held) => (DigKind)((int)DigKind.Bore + (flat ? 1 : 0) + (held ? 2 : 0));

    /// <summary>Is a bore one this game makes: finite, its radius within <see cref="MinRadius"/>..<see cref="MaxRadius"/>, no longer than <see cref="MaxLength"/>?</summary>
    public static bool Fits(in DigOp op) =>
        GroundShape.IsRound(op.Kind) && op.Radius >= MinRadius - 0.005f && op.Radius <= (op.Kind == DigKind.WheelCut ? WheelMaxRadius : MaxRadius) + 0.005f
        && float.IsFinite(op.At.X + op.At.Y + op.At.Z + op.To.X + op.To.Y + op.To.Z) && Vector3.Distance(op.At, op.To) <= MaxLength + 0.01f;

    /// <summary>
    /// The bore of <paramref name="op"/> with its points relative to <paramref name="origin"/> (a planetoid's centre; flat ground: zero) and
    /// the ground's <paramref name="up"/> there (unit). False when it isn't one this game makes.
    /// </summary>
    public static bool Make(in DigOp op, Vector3 origin, Vector3 up, out GroundBore bore)
    {
        bore = default;
        if (!Fits(in op))
            return false;
        bore = new GroundBore(in op, origin, up);
        return true;
    }

    private GroundBore(in DigOp op, Vector3 origin, Vector3 up)
    {
        Radius = op.Radius;
        Held = IsHeld(op.Kind);
        _flatEnds = op.Kind == DigKind.WheelCut;
        double r = op.Radius;
        _r2 = r * r;
        (_ax, _ay, _az) = ((double)op.At.X - origin.X, (double)op.At.Y - origin.Y, (double)op.At.Z - origin.Z);
        (_bx, _by, _bz) = ((double)op.To.X - origin.X, (double)op.To.Y - origin.Y, (double)op.To.Z - origin.Z);
        double ex = _bx - _ax, ey = _by - _ay, ez = _bz - _az;
        _len = Math.Sqrt(ex * ex + ey * ey + ez * ez);
        if (_len > 1e-6)
            (_dx, _dy, _dz) = (ex / _len, ey / _len, ez / _len);
        else
            (_dx, _dy, _dz, _len) = (up.X, up.Y, up.Z, 0);
        (_ux, _uy, _uz) = (up.X, up.Y, up.Z);
        _h = FloorDrop * r;
        _nx = _ny = _nz = _foot = 0;
        _plane = _flatFoot = false;
        if (!Flat(op.Kind))
            return;
        // The floor's plane holds the line and the level across it: its normal is the up less its share along the line.
        var ud = _ux * _dx + _uy * _dy + _uz * _dz;
        double nx = _ux - ud * _dx, ny = _uy - ud * _dy, nz = _uz - ud * _dz;
        var n2 = nx * nx + ny * ny + nz * nz;
        if (_len > 1e-6 && n2 >= SteepAcross2)
        {
            var nl = Math.Sqrt(n2);
            (_nx, _ny, _nz, _plane) = (nx / nl, ny / nl, nz / nl, true);
            return;
        }
        // Too steep for a floor along it (or a point): a level foot under its lower end.
        _foot = Math.Min(_ax * _ux + _ay * _uy + _az * _uz, _bx * _ux + _by * _uy + _bz * _uz) - _h;
        _flatFoot = true;
    }

    /// <summary>
    /// The part of the line <paramref name="o"/> + s <paramref name="v"/> (relative to the same origin; <paramref name="v"/> unit) inside the
    /// bore: <paramref name="s0"/>..<paramref name="s1"/>. False when the line misses it.
    /// </summary>
    public bool Cut(double ox, double oy, double oz, double vx, double vy, double vz, out double s0, out double s1)
    {
        s0 = double.MaxValue;
        s1 = double.MinValue;
        if (!_flatEnds)
            Sphere(_ax, _ay, _az, ox, oy, oz, vx, vy, vz, ref s0, ref s1);
        if (_len > 0)
        {
            if (!_flatEnds)
                Sphere(_bx, _by, _bz, ox, oy, oz, vx, vy, vz, ref s0, ref s1);
            // The round side between the ends: |w + s v|^2 - ((w + s v).d)^2 <= r^2 with 0 <= (w + s v).d <= len.
            double wx = ox - _ax, wy = oy - _ay, wz = oz - _az;
            var wd = wx * _dx + wy * _dy + wz * _dz;
            var vd = vx * _dx + vy * _dy + vz * _dz;
            var a = 1 - vd * vd;
            var b = wx * vx + wy * vy + wz * vz - wd * vd;
            var c = wx * wx + wy * wy + wz * wz - wd * wd - _r2;
            double lo, hi;
            if (a < 1e-9)
            {
                // Along the line: inside the round everywhere or nowhere.
                if (c > 0 || Math.Abs(vd) < 1e-9)
                    goto Floor;
                (lo, hi) = (-wd / vd, (_len - wd) / vd);
            }
            else
            {
                var disc = b * b - a * c;
                if (disc <= 0)
                    goto Floor;
                var q = Math.Sqrt(disc);
                (lo, hi) = ((-b - q) / a, (-b + q) / a);
                if (Math.Abs(vd) >= 1e-9)
                {
                    double t0 = -wd / vd, t1 = (_len - wd) / vd;
                    if (t0 > t1)
                        (t0, t1) = (t1, t0);
                    (lo, hi) = (Math.Max(lo, t0), Math.Min(hi, t1));
                }
                else if (wd < 0 || wd > _len)
                    goto Floor;
            }
            if (lo <= hi)
            {
                s0 = Math.Min(s0, lo);
                s1 = Math.Max(s1, hi);
            }
        }
        Floor:
        if (s0 >= s1)
            return false;
        if (_plane)
            Above(ox - _ax, oy - _ay, oz - _az, _nx, _ny, _nz, -_h, vx, vy, vz, ref s0, ref s1);
        else if (_flatFoot)
            Above(ox, oy, oz, _ux, _uy, _uz, _foot, vx, vy, vz, ref s0, ref s1);
        return s0 < s1;
    }

    /// <summary>The part of the line inside the ball of the bore's radius at an end, joined to [s0, s1].</summary>
    private void Sphere(double ex, double ey, double ez, double ox, double oy, double oz, double vx, double vy, double vz, ref double s0, ref double s1)
    {
        double wx = ox - ex, wy = oy - ey, wz = oz - ez;
        var b = wx * vx + wy * vy + wz * vz;
        var c = wx * wx + wy * wy + wz * wz - _r2;
        var disc = b * b - c;
        if (disc <= 0)
            return;
        var q = Math.Sqrt(disc);
        s0 = Math.Min(s0, -b - q);
        s1 = Math.Max(s1, -b + q);
    }

    /// <summary>Keeps the part of [s0, s1] where (w + s v).n >= <paramref name="least"/>.</summary>
    private static void Above(double wx, double wy, double wz, double nx, double ny, double nz, double least, double vx, double vy, double vz, ref double s0, ref double s1)
    {
        var vn = vx * nx + vy * ny + vz * nz;
        var wn = wx * nx + wy * ny + wz * nz;
        if (Math.Abs(vn) < 1e-9)
        {
            if (wn < least)
                s1 = s0; // (the line runs under the floor)
            return;
        }
        var s = (least - wn) / vn;
        if (vn > 0)
            s0 = Math.Max(s0, s);
        else
            s1 = Math.Min(s1, s);
    }

    /// <summary>The middle of the bore's line, relative to its origin.</summary>
    public Vector3 Middle => new((float)((_ax + _bx) * 0.5), (float)((_ay + _by) * 0.5), (float)((_az + _bz) * 0.5));

    /// <summary>How far from <see cref="Middle"/> any of it reaches (metres).</summary>
    public float Reach => _flatEnds ? (float)Math.Sqrt(_len * _len * 0.25 + _r2) : (float)(_len * 0.5) + Radius;
}
