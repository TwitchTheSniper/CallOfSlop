namespace CallOfSlop.ShipDesigner;

/// <summary>What an opening through a room's shell is: a doorway in a wall, a hole through a floor and the ceiling under it (a shaft's,
/// a hatch's, a ladder's well), or a window's opening in a wall or a ceiling.</summary>
public enum OpeningKind { Door, Hole, Window }

/// <summary>
/// An opening a room's shell is cut for (<see cref="DesignScene.Check.Doors"/>; the cut model's cutters read it, Cuts.cs): the middle of its foot
/// <see cref="At"/> (world frame), its clearance <see cref="Half"/> either side (0.55 m, a 0.9 m door's) and how far up it reaches
/// (<see cref="Top"/>, 2.1 m). A window's carries the wall's normal axis (<see cref="Wall"/>) and how far along it from its foot a wall is
/// still cut (<see cref="Reach"/>: a room lined out to the hull has its wall on the skin); a ceiling window (its normal up) its half along the
/// room too (<see cref="HalfAlong"/>); a room's own glass is a <see cref="GlassWay"/>. A cargo hatch's doorway is <see cref="Cargo"/>, with the
/// bottom of its opening high in a sloping side (<see cref="Sill"/>, 0 when cut from the floor). Kept by reference: a way's opening and a
/// socket's way aboard are the very object.
/// </summary>
public sealed class Opening
{
    public const double HalfDefault = 0.55, TopDefault = 2.1;

    public readonly double[] At;
    public double Half { get; init; } = HalfDefault;
    public double Top { get; init; } = TopDefault;
    public OpeningKind Kind { get; init; }
    public int Wall { get; init; }
    public double Reach { get; init; }
    public bool GlassWay { get; init; }
    public bool Cargo { get; init; }
    public double Sill { get; init; }

    private readonly double? _halfAlong;

    /// <summary>A ceiling window's half along the room (its half across otherwise).</summary>
    public double HalfAlong { get => _halfAlong ?? Half; init => _halfAlong = value; }

    public Opening(double[] at) => At = [at[0], at[1], at[2]];

    /// <summary>Everything that shapes what it cuts, as text for a cache key (DesignSceneCache).</summary>
    public string Key => FormattableString.Invariant($"{At[0]:R},{At[1]:R},{At[2]:R},{Half:R},{Top:R},{(int)Kind},{Wall},{Reach:R},{(GlassWay ? 1 : 0)},{(Cargo ? 1 : 0)},{Sill:R},{HalfAlong:R}");

    public bool IsHole => Kind == OpeningKind.Hole;
    public bool IsWindow => Kind == OpeningKind.Window;
}
