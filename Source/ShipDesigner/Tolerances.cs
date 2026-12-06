namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Every limit the Ship Designer's checks hold a design to, in one place (Karl, 2026-12-06: "tolerances used throughout the Ship Designer",
/// wall-mounted fittings plan, phase 2). A check measures, compares with one of these and says why in a <see cref="Fit"/>: the number it
/// found, the limit and where on the ship. Sizes that only shape a mesh, and the ranges an editor field is clamped to, are not limits and
/// stay with their own code. Lengths in metres, angles in degrees.
/// </summary>
public static class Tolerances
{
    // ---- a fitting's face on a wall (the mounts of phase 5)

    /// <summary>How far a wall may stand off flat under a fitting's face, per metre of face (a 1.5 m face takes 7.5 mm).</summary>
    public const double FlatPerMetre = 0.005;

    /// <summary>The most a fitting's bezel is shimmed out to meet a curved wall; past it the wall is too bent for the face.</summary>
    public const double MaxShim = 0.03;

    /// <summary>The most a wall leans from upright and is still a wall: flatter is a ceiling or a floor.</summary>
    public const double MaxWallTilt = 45;

    /// <summary>What a recessed fitting needs behind its body past its own depth (the shortest ray back to the next surface).</summary>
    public const double DepthMargin = 0.02;

    /// <summary>The least a recess's back stays off the hull's skin.</summary>
    public const double SkinClear = 0.05;

    /// <summary>How far a lining's cut stands open round a fitting's face, all round (the shadow gap).</summary>
    public const double ShadowGap = 0.005;

    /// <summary>Cuts closer than this are taken as one (no sliver of panel left between them).</summary>
    public const double CutMerge = 0.15;

    /// <summary>The flatness a face of <paramref name="size"/> m (its longer side) is held to.</summary>
    public static double Flatness(double size) => FlatPerMetre * Math.Max(size, 0);

    // ---- people

    /// <summary>Head height of a person standing.</summary>
    public const double PersonHead = 1.8;

    /// <summary>The least width a person needs to walk.</summary>
    public const double PersonWidth = 0.6;

    /// <summary>How far into each room a person comes up to a doorway, and their clearance past the leaf.</summary>
    public const double DoorReach = 1.0, DoorSide = 0.3;

    /// <summary>How far a sliding door's open leaf may run past the clear wall beside it (into the end wall's thickness) and still fit.</summary>
    public const double SlideLap = 0.05;

    /// <summary>The least clear height and width inside a passage's arm.</summary>
    public const double PassageClear = 1.2;

    /// <summary>The headroom a piece on a room's floor keeps under the ceiling.</summary>
    public const double FitGap = 0.02;

    // ---- rooms and the skin

    /// <summary>How far inside the skin a room's walls, extensions and floor must stay.</summary>
    public const double RoomInSkin = 0.06;

    /// <summary>How deep a skin piece may stand inside another body before its skin there counts as cut away.</summary>
    public const double SkinCutDepth = 0.05;

    /// <summary>How far a hangar piece reaches for the room it opens into.</summary>
    public const double HangarRoomReach = 3;

    /// <summary>The longest connector shaft between two bodies.</summary>
    public const double MaxConnector = 12;

    // ---- game parts on the skin

    /// <summary>The most a game part stands off the skin's slope (it turns in square steps only; its pad fills the rest).</summary>
    public const double MaxPartTilt = 15;

    /// <summary>How far off the keel or the centreline a tow fitting may sit before a tow pulls the ship round.</summary>
    public const double TowOff = 0.6;

    // ---- vehicles

    /// <summary>The least ground clearance under a vehicle's body between its wheels.</summary>
    public const double VehicleClearance = 0.15;

    /// <summary>How far over the ground the lowest wheel sets another wheel may stand and still carry its share.</summary>
    public const double WheelTouch = 0.08;

    /// <summary>The least angle a vehicle leans to before it tips, sideways and end to end.</summary>
    public const double VehicleTip = 30;
}

/// <summary>
/// Why something doesn't fit, with numbers (wall-mounted fittings plan, phase 2): what was <see cref="Measured"/>, the <see cref="Limit"/> it
/// is held to (a <see cref="Tolerances"/> value or a size of the design), its <see cref="Unit"/>, whether the limit is the most allowed
/// (<see cref="Most"/>) or the least, and the region of the ship it is about (world box <see cref="Lo"/> to <see cref="Hi"/>; null when it is
/// the whole ship). The page and the game shade the region and print the numbers beside the check's words; the fix is the issue's own.
/// </summary>
public sealed record Fit(double Measured, double Limit, string Unit, bool Most, double[]? Lo = null, double[]? Hi = null)
{
    /// <summary>What was measured, held to +-1 km (a probe outside a hull's length measures -infinity; JSON has no such number).</summary>
    public double Measured { get; } = double.IsNaN(Measured) ? double.NaN : Math.Clamp(Measured, -1000, 1000);

    /// <summary>A fit with no number, only the region it is about (a box round <paramref name="at"/>).</summary>
    public static Fit Region(double[] at, double half = 0.5) =>
        new(double.NaN, double.NaN, "", true, [at[0] - half, at[1] - half, at[2] - half], [at[0] + half, at[1] + half, at[2] + half]);

    /// <summary>Whether it carries numbers (a region-only fit doesn't).</summary>
    public bool Measures => !double.IsNaN(Measured);

    /// <summary>A fit about a box round <paramref name="at"/>, <paramref name="half"/> each way.</summary>
    public static Fit Near(double measured, double limit, string unit, bool most, double[] at, double half = 0.5) =>
        new(measured, limit, unit, most, [at[0] - half, at[1] - half, at[2] - half], [at[0] + half, at[1] + half, at[2] + half]);

    /// <summary>A fit about a box as <c>ShipDesign.Box</c> gives one: [x0, x1, y0, y1, z0, z1].</summary>
    public static Fit In(double measured, double limit, string unit, bool most, double[] box) =>
        new(measured, limit, unit, most, [box[0], box[2], box[4]], [box[1], box[3], box[5]]);

    /// <summary>A fit about the box spanned by <paramref name="points"/> (grown by <paramref name="pad"/>).</summary>
    public static Fit Over(double measured, double limit, string unit, bool most, IEnumerable<double[]> points, double pad = 0.1)
    {
        double[] lo = [double.MaxValue, double.MaxValue, double.MaxValue], hi = [double.MinValue, double.MinValue, double.MinValue];
        foreach (var p in points)
            for (var i = 0; i < 3; i++)
                (lo[i], hi[i]) = (Math.Min(lo[i], p[i] - pad), Math.Max(hi[i], p[i] + pad));
        return lo[0] > hi[0] ? new(measured, limit, unit, most) : new(measured, limit, unit, most, lo, hi);
    }

    /// <summary>The numbers in words: "2.92 m tall, at most 2.77 m" (the limit takes the unit's first word only).</summary>
    public string Words => !Measures ? "" : $"{Num(Measured)} {Unit}, {(Most ? "at most" : "at least")} {Num(Limit)} {Unit.Split(' ')[0]}".Replace(" deg", " degrees");

    private static string Num(double v) => Math.Abs(v) >= 100 ? v.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
        : Math.Abs(v) >= 10 ? v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}
