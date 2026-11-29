namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Blank hulls to start a design from (Karl, 2026-11-29: "20 or so blank hulls, a drop-down with an image of each"): each one a hull and
/// its decks, with no rooms, doors or pieces, so the player lays out the inside. They differ by role and silhouette, not by size alone
/// (ships never look cookie-cutter): commercial haulers set up as working freight, Militia hulls faceted and armoured as a navy's, and
/// Salvager hulls practical, open and bolted together. Every point stays the player's to move: a start, never a kit.
/// The pictures in the drop-down are <see cref="DesignThumb"/>'s, made from these same bodies.
/// </summary>
public static class DesignHulls
{
    /// <summary>A blank hull: its name, who would fly it and what for (the drop-down's line under the picture), and how it is built.</summary>
    public sealed record Hull(string Name, string Role, Action<ShipDesign> Build);

    private const string Commercial = "#cfccc2", Militia = "#7f8a8f", Salvager = "#9c8f78";

    // ---- unit half profiles, keel first: (half width, height) as fractions of a station's half width and height

    private static readonly (double, double)[] Chamfer = [(0.75, 0), (1, 0.25), (1, 0.75), (0.75, 1)];
    private static readonly (double, double)[] Square = [(0.92, 0), (1, 0.08), (1, 0.92), (0.92, 1)];
    private static readonly (double, double)[] Lift = [(0.85, 0), (1, 0.2), (0.85, 0.55), (0.5, 0.85), (0.15, 1)];
    private static readonly (double, double)[] Facet = [(0.4, 0), (1, 0.25), (1, 0.6), (0.75, 0.88), (0.3, 1)];
    private static readonly (double, double)[] Diamond = [(0.08, 0), (0.6, 0.25), (1, 0.5), (0.6, 0.75), (0.08, 1)];
    private static readonly (double, double)[] Belly = [(0.8, 0), (1, 0.15), (1, 0.55), (0.75, 0.9), (0.4, 1)];
    private static readonly (double, double)[] Stepped = [(0.75, 0), (1, 0.12), (1, 0.5), (0.62, 0.62), (0.62, 0.9), (0.4, 1)];
    private static readonly (double, double)[] Slab = [(0.75, 0), (1, 0.15), (1, 0.6), (0.55, 1)];
    private static readonly (double, double)[] Keel = [(0.12, 0), (0.7, 0.3), (1, 0.55), (0.85, 0.82), (0.35, 1)];
    private static readonly (double, double)[] FlatTop = [(0.5, 0), (0.9, 0.2), (1, 0.55), (1, 0.9), (0.95, 1)];
    private static readonly (double, double)[] Round = Oval(6);
    private static readonly (double, double)[] Round8 = Oval(8);

    /// <summary>An oval of n points, its widest point(s) at the full half width (Neon, trial 19: unscaled, an even n peaked at cos 18 deg or
    /// 12.9 deg of it, so a body set flush beside another stood off it by up to 5%).</summary>
    private static (double, double)[] Oval(int n)
    {
        var top = Math.Cos(Math.PI * (Math.Floor((n - 1) / 2.0) / (n - 1) - 0.5));
        return [.. Enumerable.Range(0, n).Select(k => { var a = Math.PI * (k / (double)(n - 1) - 0.5); return (Math.Max(0.05, Math.Cos(a) / top), 0.5 + 0.5 * Math.Sin(a)); })];
    }

    /// <summary>A station at z: a unit profile at a half width, from keel height y0 up through height h (local to its body).</summary>
    private static Station St(double z, (double, double)[] unit, double hw, double y0, double h) =>
        new() { Z = z, P = [.. unit.Select(q => (q.Item1 * hw, y0 + q.Item2 * h))] };

    /// <summary>Adds a body: every station resampled to the most points any of them has, so its facets run its whole length.</summary>
    private static HullBody Body(ShipDesign d, string name, string skin, params Station[] st)
    {
        var n = st.Max(s => s.P.Count);
        var h = new HullBody { Id = d.NewId(), Name = name, Skin = skin, Stations = [.. st] };
        foreach (var s in h.Stations)
            s.P = DesignTemplates.Resample(s.P, n);
        h.Tidy();
        d.Hulls.Add(h);
        return h;
    }

    /// <summary>A straight body from z0 to z1 of one unit profile, its two ends drawn in to <paramref name="end"/> of its size over <paramref name="taper"/> metres.</summary>
    private static HullBody Run(ShipDesign d, string name, string skin, (double, double)[] unit, double hw, double y0, double h, double z0, double z1, double end = 0.85, double taper = 0.4)
    {
        double mid = y0 + h / 2, eh = h * end;
        return Body(d, name, skin, St(z0, unit, hw * end, mid - eh / 2, eh), St(z0 + taper, unit, hw, y0, h), St(z1 - taper, unit, hw, y0, h), St(z1, unit, hw * end, mid - eh / 2, eh));
    }

    private static void Decks(ShipDesign d, params (double Floor, double Height)[] decks)
    {
        foreach (var (f, h) in decks)
            d.Decks.Add(new Deck { Floor = f, Height = h });
    }

    public static readonly Hull[] All =
    [
        // ---- small

        new("Courier skiff", "Commercial courier, 15 m, one deck", d =>
        {
            Body(d, "Skiff hull", Commercial, St(0, Lift, 0.4, 0.2, 0.9), St(2.5, Lift, 1.6, -0.4, 2.6), St(6, Lift, 2.4, -0.6, 3.6), St(11, Lift, 2.4, -0.6, 3.6), St(14, Lift, 1.9, -0.4, 3.0));
            var n = Run(d, "Drive nacelles", Commercial, Round, 0.7, -0.1, 1.4, 8, 15.2, 0.55, 1.0);
            (n.X, n.Mirror) = (2.6, true);
            Decks(d, (0.25, 2.3));
        }),
        new("Prospector", "Salvager ore prospector, 17 m, one deck", d =>
        {
            Body(d, "Prospector hull", Salvager, St(0, Round, 1.2, 0.0, 2.2), St(0.8, Round, 2.1, -0.5, 3.4), St(4.5, Round, 2.3, -0.6, 3.6),
                St(6, Chamfer, 1.4, -0.4, 3.2), St(11, Chamfer, 1.4, -0.4, 3.2), St(12, Chamfer, 2.6, -0.8, 4.0), St(16, Chamfer, 2.6, -0.8, 4.0), St(17, Chamfer, 2.2, -0.6, 3.6));
            var p = Run(d, "Ore panniers", Salvager, Square, 0.7, -0.3, 1.4, 6.2, 10.8);
            (p.X, p.Mirror) = (1.85, true);
            Decks(d, (0.25, 2.4));
        }),
        new("Salvage tug", "Salvager tug, 20 m, flat push face, two decks", d =>
        {
            Body(d, "Tug hull", Salvager, St(0, Chamfer, 3.2, -1.0, 5.0), St(0.6, Chamfer, 3.5, -1.2, 5.4), St(12, Chamfer, 3.5, -1.2, 5.4), St(15, Chamfer, 3.0, -1.0, 5.0), St(19, Chamfer, 2.4, -0.6, 4.2));
            Run(d, "Push frame", "#8a8478", Square, 4.4, -1.8, 6.8, -0.9, 0.3, 0.96, 0.15);
            var o = Run(d, "Thruster outriggers", Salvager, Round, 0.8, 0.8, 1.6, 3, 13, 0.6, 0.8);
            (o.X, o.Mirror) = (3.95, true);
            Decks(d, (-0.6, 2.2), (1.8, 2.2));
        }),
        new("Surface lander", "Commercial lander, 15 m, wide flat belly", d =>
        {
            Body(d, "Lander hull", Commercial, St(0, Lift, 1.0, 0.0, 0.8), St(2, Lift, 3.2, -0.3, 2.4), St(5, Lift, 4.4, -0.5, 3.4), St(11, Lift, 4.6, -0.5, 3.4), St(15, Lift, 4.0, -0.4, 3.0));
            var k = Run(d, "Landing skids", "#8a8478", Square, 0.25, -1.3, 0.5, 2.5, 13.5, 0.8, 0.3);
            (k.X, k.Mirror) = (3.0, true);
            foreach (var z in new[] { 4.0, 10.5 })
            {
                var st = Run(d, "Skid struts", "#8a8478", Square, 0.2, -1.1, 0.9, z, z + 1.0, 1, 0.25);
                (st.X, st.Mirror) = (3.0, true);
            }
            Body(d, "Flight deck hump", Commercial, St(2.5, Round, 0.5, 2.2, 0.5), St(3.8, Round, 1.1, 1.8, 1.4), St(7.5, Round, 1.1, 1.8, 1.4), St(8.5, Round, 0.7, 1.9, 0.9)).Cut = true;
            Decks(d, (0.1, 2.4));
        }),
        new("Picket", "Militia corvette, 28 m, tall and narrow, two decks", d =>
        {
            Body(d, "Picket hull", Militia, St(0, Facet, 0.25, 2.2, 1.0), St(3, Facet, 1.5, 0.2, 4.4), St(8, Facet, 2.3, -0.8, 6.6), St(17, Facet, 2.3, -0.8, 6.6), St(17.4, Facet, 3.1, -1.3, 7.6), St(25, Facet, 3.1, -1.3, 7.6), St(28, Facet, 2.7, -1.0, 7.0));
            Run(d, "Keel fin", Militia, Diamond, 0.45, -2.9, 2.0, 18, 26.5, 0.5, 1.5);
            Run(d, "Dorsal fin", Militia, Diamond, 0.4, 5.4, 2.3, 9, 16, 0.5, 1.5);
            Decks(d, (0.0, 2.5), (2.8, 2.5));
        }),
        new("Interceptor", "Militia interceptor, 13 m, cockpit and twin drives", d =>
        {
            Body(d, "Interceptor hull", Militia, St(0, Facet, 0.2, 0.9, 0.4), St(3, Facet, 1.4, 0.0, 2.6), St(8, Facet, 2.0, -0.3, 3.3), St(12, Facet, 1.6, -0.1, 2.9));
            var p = Run(d, "Drive pods", Militia, Round8, 0.65, 0.0, 1.3, 5, 12.8, 0.5, 1.2);
            (p.X, p.Mirror) = (2.6, true);
            var w = Body(d, "Wings", Militia, St(5.5, Diamond, 1.6, 0.35, 0.3), St(10.5, Diamond, 1.6, 0.35, 0.3));
            (w.X, w.Mirror) = (1.6, true);
            Decks(d, (0.1, 2.2));
        }),

        // ---- medium

        new("Box hauler", "Commercial freighter, 45 m, cab on a cargo box", d =>
        {
            var box = Run(d, "Cargo box", Commercial, Square, 3.6, -1.0, 6.4, 10, 38.4, 0.94, 0.4);
            Body(d, "Cab", Commercial, St(0, Chamfer, 1.0, 1.0, 2.0), St(2.5, Chamfer, 2.4, 0.0, 4.0), St(6, Chamfer, 2.8, -0.5, 4.8), St(11, Chamfer, 2.8, -0.5, 4.8)).Cut = true;
            Body(d, "Drive block", Commercial, St(38, Chamfer, 2.6, -0.2, 4.4), St(44, Chamfer, 2.6, -0.2, 4.4), St(45, Chamfer, 2.0, 0.2, 3.6)).Cut = true;
            Decks(d, (0.0, 2.4));
            d.Decks.Add(new Deck { Floor = 2.6, Height = 2.4, Hull = box.Id }); // (the upper deck in the box alone: the cab and drive block are one deck high)
        }),
        new("Tanker", "Commercial tanker, 51 m, four tanks round a spine", d =>
        {
            Body(d, "Tanker spine", Commercial, St(0, Round, 0.6, 0.8, 1.4), St(2, Round, 2.2, -0.4, 3.6), St(7, Round, 2.4, -0.6, 4.0), St(9, Chamfer, 1.5, 0.0, 3.0),
                St(44, Chamfer, 1.5, 0.0, 3.0), St(45, Chamfer, 2.8, -0.8, 4.6), St(50, Chamfer, 2.8, -0.8, 4.6), St(51, Chamfer, 2.2, -0.4, 3.8));
            var t = Run(d, "Side tanks", "#d9d9d6", Round8, 1.7, -0.2, 3.4, 10, 44, 0.6, 1.5);
            (t.X, t.Mirror) = (2.95, true);
            Run(d, "Dorsal tank", "#d9d9d6", Round8, 1.5, 2.75, 3.0, 10, 44, 0.6, 1.5);
            Run(d, "Ventral tank", "#d9d9d6", Round8, 1.5, -2.75, 3.0, 10, 44, 0.6, 1.5);
            Decks(d, (0.3, 2.3));
        }),
        new("Bulk carrier", "Commercial ore carrier, 58 m, bridge aft", d =>
        {
            Body(d, "Bulk hull", Commercial, St(0, Belly, 1.2, 0.6, 2.4), St(3, Belly, 3.6, -1.6, 6.2), St(8, Belly, 4.6, -2.2, 7.2), St(46, Belly, 4.6, -2.2, 7.2), St(52, Belly, 4.4, -2.0, 7.0), St(58, Belly, 3.8, -1.6, 6.4));
            var b = Run(d, "Bridge tower", Commercial, Chamfer, 3.0, 4.4, 4.8, 44, 52, 0.92, 0.4);
            b.Cut = true;
            Decks(d, (-1.2, 2.6), (1.8, 2.6));
            d.Decks.Add(new Deck { Floor = 5.0, Height = 2.6, Hull = b.Id });
        }),
        new("Breaker", "Salvager wreck breaker, 64 m, twin hulls, open bay", d =>
        {
            var h = Body(d, "Twin hulls", Salvager, St(0, Chamfer, 1.4, -0.5, 3.6), St(3, Chamfer, 2.2, -1.3, 5.2), St(6, Chamfer, 2.4, -1.5, 5.6), St(60, Chamfer, 2.4, -1.5, 5.6), St(64, Chamfer, 2.0, -1.2, 5.0));
            (h.X, h.Mirror) = (7.5, true);
            Run(d, "Fore cross block", Salvager, Chamfer, 9.6, 0.6, 3.4, 4, 14, 0.94, 0.5).Cut = true;
            Run(d, "Aft drive bridge", Salvager, Chamfer, 9.6, -0.2, 4.4, 52, 62, 0.94, 0.5).Cut = true;
            Run(d, "Gantry", Salvager, Chamfer, 0.8, 3.2, 1.2, 13.5, 52.5, 1, 0.3);
            Decks(d, (0.9, 2.6));
        }),
        new("Mining barge", "Salvager mining barge, 60 m, drill boom", d =>
        {
            Body(d, "Barge hull", Salvager, St(0, Stepped, 1.6, 0.0, 2.2), St(2.5, Stepped, 4.2, -1.0, 4.8), St(6, Stepped, 5.0, -1.2, 5.4), St(38, Stepped, 5.0, -1.2, 5.4), St(42, Stepped, 4.6, -1.0, 5.2), St(46, Stepped, 4.0, -0.8, 4.8));
            Run(d, "Drill boom", Salvager, Round8, 0.7, 0.2, 1.4, -11.5, 3, 0.6, 0.6);
            Body(d, "Cutter head", "#8a8478", St(-14, Round8, 0.6, 0.3, 1.2), St(-13, Round8, 1.8, -0.9, 3.6), St(-11.5, Round8, 1.8, -0.9, 3.6), St(-10.8, Round8, 1.0, 0.1, 2.0));
            Run(d, "Ore hopper", Salvager, Square, 2.9, 3.6, 2.6, 26, 40, 0.9, 0.5).Cut = true;
            Decks(d, (-0.2, 2.6));
        }),
        new("Frigate", "Militia frigate, 58 m, stepped armour belts, sponsons", d =>
        {
            Body(d, "Frigate hull", Militia, St(0, Slab, 0.6, 1.0, 1.2), St(4, Slab, 2.8, -0.6, 4.6), St(10, Slab, 4.2, -1.2, 6.4), St(10.3, Slab, 4.6, -1.4, 6.8), St(24, Slab, 4.6, -1.4, 6.8),
                St(24.3, Slab, 4.3, -1.2, 6.5), St(36, Slab, 4.3, -1.2, 6.5), St(36.3, Slab, 4.7, -1.4, 6.9), St(50, Slab, 4.7, -1.4, 6.9), St(54, Slab, 4.4, -1.2, 6.6), St(58, Slab, 3.8, -0.8, 6.0));
            var s = Run(d, "Sponsons", Militia, Facet, 1.4, 0.6, 2.8, 15, 32, 0.6, 2.0);
            (s.X, s.Mirror, s.Cut) = (5.4, true, true);
            var cit = Run(d, "Citadel", Militia, Slab, 2.4, 4.8, 3.0, 14, 42, 0.75, 2.5);
            cit.Cut = true;
            Decks(d, (-0.3, 2.5), (2.5, 2.4));
            d.Decks.Add(new Deck { Floor = 5.2, Height = 2.3, Hull = cit.Id });
        }),
        new("Survey cutter", "Commercial survey ship, 37 m, sensor ball forward", d =>
        {
            Body(d, "Cutter hull", Commercial, St(2, Round, 1.0, 0.4, 2.4), St(5, Round, 2.2, -0.6, 4.2), St(28, Round, 2.2, -0.6, 4.2), St(33, Round, 2.6, -0.9, 4.8), St(36, Round, 2.2, -0.6, 4.2));
            Body(d, "Sensor ball", "#e2e0da", St(-1, Round8, 0.8, 0.9, 1.2), St(0, Round8, 2.4, -0.9, 4.8), St(3, Round8, 2.4, -0.9, 4.8), St(4.2, Round8, 1.4, 0.1, 2.8)).Cut = true;
            Run(d, "Antenna boom", Commercial, Round, 0.25, 3.45, 0.6, 8, 31, 0.6, 0.3);
            Decks(d, (0.2, 2.5));
        }),
        new("Packet liner", "Commercial passenger liner, 64 m, three decks", d =>
        {
            Body(d, "Liner hull", Commercial, St(0, Round8, 0.8, 2.5, 1.5), St(4, Round8, 3.6, -1.0, 8.0), St(10, Round8, 5.2, -2.0, 10.0), St(46, Round8, 5.2, -2.0, 10.0), St(56, Round8, 4.6, -1.6, 9.2), St(64, Round8, 3.2, -0.6, 7.2));
            Run(d, "Promenade", "#e6e3da", Round, 3.2, 6.6, 2.4, 8, 48, 0.5, 3.0).Cut = true;
            var lp = Run(d, "Drive pods", Commercial, Round8, 1.3, 1.0, 2.6, 44, 64, 0.6, 1.5);
            (lp.X, lp.Mirror) = (5.2, true);
            Decks(d, (-0.8, 2.6), (2.1, 2.6), (5.0, 2.4));
        }),
        new("Gunboat", "Militia gunboat, 41 m, spinal gun through the bow", d =>
        {
            Body(d, "Gunboat hull", Militia, St(0, Slab, 1.2, 0.4, 1.6), St(3, Slab, 3.2, -0.6, 3.6), St(8, Slab, 4.0, -0.8, 4.2), St(26, Slab, 4.0, -0.8, 4.2), St(29, Slab, 3.8, -0.7, 4.0), St(32, Slab, 3.2, -0.5, 3.6));
            // (its barrel in a trough along the spine, over the deck's ceiling, so the deck runs clear under it)
            Body(d, "Spinal barrel", "#6c7579", St(-8.0, Round8, 0.45, 2.75, 0.9), St(-7.6, Round8, 0.6, 2.6, 1.2), St(20, Round8, 0.6, 2.6, 1.2));
            Run(d, "Muzzle", "#6c7579", Square, 0.9, 2.3, 1.8, -9, -7.4, 0.8, 0.2);
            Decks(d, (0.2, 2.4));
        }),
        new("Wreck tender", "Salvager tender, 46 m, open keel and cradle", d =>
        {
            Body(d, "Crew pod", Salvager, St(0, Round, 0.8, 1.0, 1.6), St(1.5, Round, 2.4, -0.4, 4.4), St(8, Chamfer, 2.6, -0.6, 4.8), St(10, Chamfer, 2.2, -0.4, 4.4));
            Run(d, "Keel girder", Salvager, Chamfer, 1.2, 0.0, 3.0, 9, 37, 1, 0.3).Cut = true; // (the deck walks through it, pod to drive block)
            var c = Run(d, "Cradle rails", "#8a8478", Chamfer, 0.5, -0.6, 1.2, 8, 39, 0.8, 0.3);
            (c.X, c.Mirror) = (2.5, true);
            Run(d, "Drive block", Salvager, Chamfer, 3.0, -0.8, 5.0, 36, 46, 0.85, 1.0).Cut = true;
            Decks(d, (0.25, 2.6));
        }),

        // ---- large

        new("Container spine", "Commercial container carrier, 92 m, four bays", d =>
        {
            Body(d, "Cab", Commercial, St(0, Chamfer, 1.0, 1.0, 2.0), St(2.5, Chamfer, 2.4, 0.0, 4.0), St(8, Chamfer, 2.6, -0.4, 4.6), St(10, Chamfer, 2.6, -0.4, 4.6));
            Run(d, "Spine", Commercial, Chamfer, 1.1, 0.0, 2.8, 9.5, 83, 1, 0.3).Cut = true;
            for (var i = 0; i < 4; i++)
                Run(d, $"Container bay {i + 1}", i % 2 == 0 ? "#b5763f" : "#5f7f8f", Square, 4.0, -2.4, 8.0, 14 + 17.5 * i, 29 + 17.5 * i, 0.97, 0.2);
            Run(d, "Drive block", Commercial, Chamfer, 3.2, -1.2, 5.0, 82, 92, 0.8, 1.0).Cut = true;
            Decks(d, (0.25, 2.3));
        }),
        new("Destroyer", "Militia destroyer, 90 m, tall keel, four decks", d =>
        {
            Body(d, "Destroyer hull", Militia, St(0, Keel, 0.3, 2.5, 1.5), St(5, Keel, 2.8, -0.8, 6.4), St(14, Keel, 4.6, -2.6, 10.4), St(60, Keel, 4.6, -2.6, 10.4),
                St(60.3, Keel, 5.1, -2.8, 10.8), St(80, Keel, 5.1, -2.8, 10.8), St(84, Keel, 4.7, -2.6, 10.4), St(88, Keel, 4.1, -2.2, 9.6));
            var t = Body(d, "Command tower", Militia, St(32, Slab, 1.6, 6.8, 3.0), St(35, Slab, 2.6, 6.8, 4.4), St(52, Slab, 2.6, 6.8, 4.4), St(58, Slab, 1.8, 6.8, 3.4));
            t.Cut = true;
            var s = Run(d, "Sponsons", Militia, Facet, 1.4, 1.8, 3.0, 18, 38, 0.6, 2.5);
            (s.X, s.Mirror, s.Cut) = (5.1, true, true);
            Run(d, "Drive flare", Militia, Facet, 5.8, -3.4, 12.2, 84, 90, 0.85, 1.5).Cut = true;
            Decks(d, (-1.4, 2.6), (1.5, 2.6), (4.4, 2.6));
            d.Decks.Add(new Deck { Floor = 7.2, Height = 2.4, Hull = t.Id });
        }),
        new("Carrier", "Militia carrier, 112 m, flank hangars, offset island", d =>
        {
            Body(d, "Carrier hull", Militia, St(0, FlatTop, 2.0, 1.0, 3.0), St(6, FlatTop, 6.0, -1.5, 7.5), St(14, FlatTop, 8.0, -2.4, 10.4), St(100, FlatTop, 8.0, -2.4, 10.4), St(106, FlatTop, 7.6, -2.2, 10.0), St(112, FlatTop, 6.8, -1.8, 9.2));
            var g = Run(d, "Flank hangars", Militia, Square, 2.6, -1.0, 6.4, 24, 76, 0.85, 1.5);
            (g.X, g.Mirror, g.Cut) = (9.6, true, true);
            var i = Run(d, "Island", Militia, Slab, 1.8, 7.6, 6.2, 60, 80, 0.8, 1.5);
            (i.X, i.Cut) = (5.0, true);
            Decks(d, (-1.4, 2.8), (1.7, 3.3), (5.3, 2.4));
            d.Decks.Add(new Deck { Floor = 8.3, Height = 2.6, Hull = i.Id });
        }),
        new("Colony hauler", "Commercial colony ship, 124 m, drums round a spine", d =>
        {
            Body(d, "Colony spine", Commercial, St(0, Round8, 1.0, 2.0, 2.0), St(4, Round8, 4.2, -1.2, 8.8), St(16, Round8, 4.2, -1.2, 8.8), St(19, Round8, 1.8, 1.2, 3.6), St(110, Round8, 1.8, 1.2, 3.6),
                St(113, Round8, 3.4, -1.2, 8.6), St(122, Round8, 3.4, -1.2, 8.6), St(124, Round8, 2.8, -0.4, 7.0));
            for (var k = 0; k < 2; k++)
            {
                double z0 = 28 + 36 * k, z1 = z0 + 30;
                var s = Run(d, $"Side drums {k + 1}", "#bfc4c0", Round8, 2.4, 0.6, 4.8, z0, z1, 0.7, 1.5);
                (s.X, s.Mirror, s.Cut) = (3.8, true, true);
                Run(d, $"Dorsal drum {k + 1}", "#bfc4c0", Round8, 2.4, 4.4, 4.8, z0, z1, 0.7, 1.5).Cut = true;
                Run(d, $"Ventral drum {k + 1}", "#bfc4c0", Round8, 2.4, -3.2, 4.8, z0, z1, 0.7, 1.5).Cut = true;
            }
            Decks(d, (-0.9, 2.3), (1.7, 2.6), (4.6, 2.3));
        }),
    ];

    /// <summary>The design a blank hull starts: its bodies and decks, named for it ("(blank)"), nothing inside.</summary>
    public static ShipDesign? Start(string name)
    {
        var h = Array.Find(All, k => k.Name == name);
        if (h == null)
            return null;
        var d = new ShipDesign { Name = h.Name };
        h.Build(d);
        return d;
    }
}
