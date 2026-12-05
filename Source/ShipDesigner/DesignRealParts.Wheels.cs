namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The Vehicle Designer's wheels (Sean, 2026-12-04: ground vehicles drawn by hand; DesignVehicles.cs): a table kind made of two game parts, a
/// hub motor on a pad on the body's side and the wheel (or track) the player picks on the hub's axle. The hub is sprung and driven (no shafts:
/// it takes power through its welds, as any part on a design does), so a wheel needs nothing more than a seat that drives (the helm's hidden
/// Driving Module, DesignParts.Systems.cs) and something that gives power.
/// <list type="bullet">
/// <item>The hub stands upright whatever the skin's slope: its +x straight out of the body's side (the square frame's out, made level across
/// the vehicle), its +y up, so its spring works up and down and the wheel rolls along the body. The pad fills from the skin to the hub's mount
/// face, as any skin part's pad does.</item>
/// <item>The wheel hangs on the hub's "axle" socket by its own "axle" socket (the two meet at one point, turned alike), so a track, whose
/// axle is near one end, runs back along the body from the hub.</item>
/// <item>A mirrored copy is the same two parts turned half round (a wheel on the other side faces out the other way): exempt from
/// <see cref="NoMirror"/>, as a leg pod is.</item>
/// </list>
/// </summary>
public static partial class DesignRealParts
{
    /// <summary>A wheel kind's hub motor for a wheel part: the Medium Hub Motor for the big kit's wheels and tracks (names "Medium ..."), else the Small.</summary>
    public static (string Part, string File) HubOf(string wheel) => wheel.StartsWith("Medium ", StringComparison.Ordinal)
        ? ("Medium Hub Motor", "BigDrive/Suspension/MediumHubMotor.json")
        : ("Small Hub Motor", "BigDrive/Suspension/SmallHubMotor.json");

    /// <summary>A wheel kit's part as read from its file (sockets, bounds, mass); null when it can't be read.</summary>
    private static DesignEngines.Part? WheelPart(string part) => FileOf(part) is { } f && DesignEngines.PartFile(part, f) is { Known: true } p ? p : null;

    /// <summary>
    /// How a wheel kit stands at a place: the hub's axes in the vehicle (X out of the side, Y up, Z along), the hub's and the wheel's origins in
    /// the vehicle, the pad (in the piece's square frame: <see cref="Pad"/>) and whether the place faces sideways at all (false: on a roof or a
    /// belly, where the out direction is a guess). Null when the parts can't be read.
    /// </summary>
    public static (double[] X, double[] Y, double[] Z, double[] Hub, double[] Wheel, (double Hx, double Hz, double Bottom, double Top, double Tilt) Pad, bool Side)? WheelStand(Piece p, DesignScene.Place w)
    {
        if (PartOf(p) is not { } wheel || WheelPart(HubOf(wheel).Part) is not { } hub || WheelPart(wheel) is not { } wp)
            return null;
        var (sx, sy, sz) = DesignCatalogue.Axes(w);
        // Out of the side, level: the skin's outward normal's across share (a place on the centre line: its copy's side).
        var across = Math.Abs(w.Y[0]) > 1e-6 ? Math.Sign(w.Y[0]) : w.O[0] < 0 ? -1 : 1;
        var side = Math.Abs(w.Y[0]) >= 0.5;
        double[] x = [across, 0, 0], y = [0, 1, 0], z = [0, 0, across]; // (x cross y: a right-handed frame on both sides)
        // The pad, in the square frame: its half sizes are the hub's footprint on the skin (its y and z sizes), however the frame is turned.
        double Ext(double[] a) => (Math.Abs(Dot(x, a)) * (hub.Max[0] - hub.Min[0]) + Math.Abs(Dot(y, a)) * (hub.Max[1] - hub.Min[1]) + Math.Abs(Dot(z, a)) * (hub.Max[2] - hub.Min[2])) * 0.5;
        var pad = PadOf(w, Ext(sx) + PadMargin, Ext(sz) + PadMargin);
        // The hub's mount face's middle (its -x face) on the pad's top, the pad's top along the square frame's up from the piece's foot.
        double[] foot = [hub.Min[0], (hub.Min[1] + hub.Max[1]) * 0.5, (hub.Min[2] + hub.Max[2]) * 0.5];
        double[] at = [w.O[0] + sy[0] * pad.Top, w.O[1] + sy[1] * pad.Top, w.O[2] + sy[2] * pad.Top];
        double[] Turn(double[] v) => [x[0] * v[0] + y[0] * v[1] + z[0] * v[2], x[1] * v[0] + y[1] * v[1] + z[1] * v[2], x[2] * v[0] + y[2] * v[1] + z[2] * v[2]];
        var f = Turn(foot);
        double[] hubAt = [at[0] - f[0], at[1] - f[1], at[2] - f[2]];
        var ha = hub.Sockets.TryGetValue("axle", out var h) ? h : [hub.Max[0], 0, 0];
        var wa = wp.Sockets.TryGetValue("axle", out var a) ? a : [wp.Min[0], 0, 0];
        var d = Turn([ha[0] - wa[0], ha[1] - wa[1], ha[2] - wa[2]]);
        return (x, y, z, hubAt, [hubAt[0] + d[0], hubAt[1] + d[1], hubAt[2] + d[2]], pad, side);
    }

    /// <summary>A wheel part's radius from its file's "wheel" block, else half its bounds' height (m).</summary>
    public static double WheelRadius(string wheel) => WheelPart(wheel) is { } p ? (p.Max[1] - p.Min[1]) * 0.5 : 0.4;

    /// <summary>A hub motor's rated load (kg) and its drive power (kW), from its file; (0, 0) when it can't be read.</summary>
    public static (double Load, double Kw) HubRating(string wheel)
    {
        var (part, file) = HubOf(wheel);
        return DesignEngines.PartText?.Invoke(file) is { } text && System.Text.Json.Nodes.JsonNode.Parse(text) is System.Text.Json.Nodes.JsonObject o
            && o["suspension"] is System.Text.Json.Nodes.JsonObject s
            ? (ShipDesign.F(s["maxLoad"], 0), s["motor"] is System.Text.Json.Nodes.JsonObject mo ? ShipDesign.F(mo["power"], 0) : 0)
            : (0, 0);
    }

    /// <summary>Draws a wheel kit: the pad in the square frame, then the hub and the wheel as its leaf (in the game they are real parts on the pad).</summary>
    private static bool DrawWheel(Piece p, DesignScene.Place w, DesignMesh m, string wheel)
    {
        if (WheelStand(p, w) is not { } st)
            return false;
        var (sx, sy, sz) = DesignCatalogue.Axes(w);
        m.Frame(w.O[0], w.O[1], w.O[2], sx, sy, sz);
        double[] In(double[] a) => [Dot(a, sx), Dot(a, sy), Dot(a, sz)];
        m.Box(-st.Pad.Hx, st.Pad.Bottom, -st.Pad.Hz, st.Pad.Hx, st.Pad.Top, st.Pad.Hz, PieceKinds.Armour);
        double[] Rel(double[] q) => In([q[0] - w.O[0], q[1] - w.O[1], q[2] - w.O[2]]);
        var hub = HubOf(wheel).Part;
        m.Leaf(0, () =>
        {
            var ho = Rel(st.Hub);
            m.Within(ho[0], ho[1], ho[2], In(st.X), In(st.Y), In(st.Z), () => DrawPart(m, hub, [0, 0, 0]));
            var wo = Rel(st.Wheel);
            m.Within(wo[0], wo[1], wo[2], In(st.X), In(st.Y), In(st.Z), () => DrawPart(m, wheel, [0, 0, 0]));
        });
        return true;
    }
}
