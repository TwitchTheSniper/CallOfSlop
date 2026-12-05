using System.Text.Json.Nodes;
using static CallOfSlop.PlanetGen;

namespace CallOfSlop;

/// <summary>
/// The survival start's district on Tangle (survival start brief D, 2026-12-05; design https://claude.ai/artifact/CzveujTB6Bda9UmgJDRipD):
/// one fixed place in lowland jungle at a middle latitude, the same in every world, every spot written as metres east and
/// north of the warehouse so a seed can move the whole district later by moving <see cref="Warehouse"/>. Chosen with
/// <c>--check-planetoid Maps/Planetoids/Tangle.json --png ... --zoom 47,118,10</c> and <c>--at</c>: low jungle with no river,
/// the savanna's edge to the north-west for the open-ground copper and the wreck, the karst field to the east behind the nest.
/// What it lays: a glade at the crash, the warehouse's levelled yard, a levelled pad at the shuttle wreck, old depot tracks
/// (fields of grass and fern, no trunks) from the warehouse to the iron bed, the poor copper and on to the wreck, the
/// district's ore bodies, a 300 m safe circle at the crash, the nest on the rich copper, and the named places the starts,
/// the locator and the warehouse read (<c>Planetoid.Places</c>, "start.*"). docs/planets/WORLDS.md "The start district".
/// </summary>
public static partial class TangleWorld
{
    /// <summary>The warehouse's spot: every other spot is metres from it.</summary>
    public const double WarehouseLat = 47, WarehouseLon = 118;

    /// <summary>The district's spots: metres east and north of the warehouse.</summary>
    private static readonly (string Name, double East, double North)[] Spots =
    [
        ("start.warehouse", 0, 0),
        ("start.crash", -320, 320), // 450 m north-west, in a glade on the jungle floor
        ("start.stone", -300, -250), // 390 m
        ("start.sand", 250, 250), // 350 m
        ("start.iron", -500, -750), // 900 m south-south-west: a shallow bed with an outcrop
        ("start.copper.poor", -1083, 625), // 1.25 km north-west, on the savanna's open edge
        ("start.copper.rich", 1650, -600), // 1.76 km east-south-east, in the jungle under the karst field; 2.2 km from the crash
        ("start.nest", 1650, -600), // on the rich copper
        ("start.wreck", -2462, 434), // 2.5 km west on open savanna
    ];

    /// <summary>The old depot tracks: each a line of spots (by name) from the warehouse.</summary>
    private static readonly (string Name, string[] Via)[] Tracks =
    [
        ("start.track.iron", ["start.warehouse", "start.iron"]),
        ("start.track.copper", ["start.warehouse", "start.copper.poor"]),
        ("start.track.wreck", ["start.warehouse", "start.copper.poor", "start.wreck"]),
    ];

    private const double TrackWidth = 10, TrackStep = 150; // a track's width and its fields' length along it (m)
    private const int TrackCrop = 7, YardCrop = 8;
    private const int KeepRadius = 1800; // no scattered nest this near the warehouse (m): the iron bed at 900 m stays 900 m from any // the field biomes "depot track" and "depot yard"

    /// <summary>A spot's latitude and longitude, <paramref name="east"/> and <paramref name="north"/> metres from the warehouse along the ground.</summary>
    public static (double Lat, double Lon) Offset(double radius, double east, double north)
    {
        double la = WarehouseLat * Math.PI / 180, lo = WarehouseLon * Math.PI / 180;
        var d = Math.Sqrt(east * east + north * north) / radius;
        if (d < 1e-12)
            return (WarehouseLat, WarehouseLon);
        var b = Math.Atan2(east, north);
        var la2 = Math.Asin(Math.Sin(la) * Math.Cos(d) + Math.Cos(la) * Math.Sin(d) * Math.Cos(b));
        var lo2 = lo + Math.Atan2(Math.Sin(b) * Math.Sin(d) * Math.Cos(la), Math.Cos(d) - Math.Sin(la) * Math.Sin(la2));
        return (Math.Round(la2 * 180 / Math.PI, 5), Math.Round(lo2 * 180 / Math.PI, 5));
    }

    private static (double East, double North) Spot(string name)
    {
        foreach (var s in Spots)
            if (s.Name == name)
                return (s.East, s.North);
        throw new ArgumentException($"no district spot {name}");
    }

    private static void AddStartDistrict(PlanetDef w)
    {
        (double Lat, double Lon) At(string name)
        {
            var (e, n) = Spot(name);
            return Offset(w.Radius, e, n);
        }

        // Ground: before the seas and rivers (water lies over it), after the grain (so the yards lie smooth).
        var ground = new List<JsonObject>();
        var (cl, co) = At("start.crash");
        ground.Add(Field(cl, co, 130, 90, 35, 5, 201, ("flat", 0.4), ("cut", 4.0), ("square", 2.5), ("wander", 0.3), ("edge", 20.0), ("overgrown", 0.15))); // the glade the lander came down in
        var (wl, wo) = At("start.warehouse");
        ground.Add(Field(wl, wo, 120, 90, 0, YardCrop, 202, ("flat", 1.0), ("cut", 12.0), ("square", 6.0), ("wander", 0.05), ("edge", 30.0))); // the depot's yard: 60 x 40 m of building and its apron, level
        var (rl, ro) = At("start.wreck");
        ground.Add(Field(rl, ro, 70, 50, 80, YardCrop, 203, ("flat", 1.0), ("cut", 8.0), ("square", 5.0), ("wander", 0.1), ("edge", 25.0))); // the shuttle's old pad
        var legs = new HashSet<(string, string)>();
        var seed = 210;
        foreach (var (_, via) in Tracks)
            for (var i = 1; i < via.Length; i++)
                if (legs.Add((via[i - 1], via[i])))
                    foreach (var f in TrackFields(w.Radius, Spot(via[i - 1]), Spot(via[i]), ref seed))
                        ground.Add(f);
        var sea = w.Features.FindIndex(f => (string?)f["type"] == "sea");
        w.Features.InsertRange(sea < 0 ? w.Features.Count : sea, ground);

        // The named places.
        foreach (var (name, _, _) in Spots)
            w.Places.Add((name, [At(name)]));
        foreach (var (name, via) in Tracks)
            w.Places.Add((name, via.Select(At).ToList()));

        // Ore by rule (brief D): a shallow iron bed with an outcrop under 1 km, stone and sand under 500 m, a small poor copper
        // bowl on open ground under 1.5 km, a rich copper bowl at 1.5 to 2 km under the nest.
        void Ore(string spot, string kind, double radius, double aspect, double yaw, double cover, double grade, double thick)
        {
            var (la, lo) = At(spot);
            w.Deposits.Add(new JsonObject
            {
                ["kind"] = kind, ["lat"] = N(la), ["lon"] = N(lo), ["radius"] = N(radius), ["aspect"] = N(aspect), ["yaw"] = N(yaw),
                ["cover"] = N(cover), ["grade"] = N(grade), ["thickness"] = N(thick),
            });
        }
        Ore("start.iron", "iron vein", 75, 0.4, 30, 0.5, 0.6, 8);
        Ore("start.stone", "stone seam", 45, 0.7, 60, 0.3, 1, 8);
        Ore("start.sand", "sand bed", 40, 0.8, 0, 0.2, 1, 3);
        Ore("start.copper.poor", "copper vein", 22, 0.9, 0, 1, 0.15, 8);
        Ore("start.copper.rich", "copper vein", 90, 0.85, 20, 4, 0.6, 60);

        // The wilds: a 300 m safe circle at the crash beside the pole's (no nest within the clear distance of it), and the
        // hive on the rich copper.
        var wilds = w.Wilds!;
        ((JsonArray)wilds["safe"]!).Add(new JsonObject { ["lat"] = N(cl), ["lon"] = N(co), ["radius"] = 300 });
        var (nl, no) = At("start.nest");
        ((JsonObject)wilds["nests"]!)["placed"] = new JsonArray(new JsonObject { ["lat"] = N(nl), ["lon"] = N(no), ["kind"] = "hive" });
        // No scattered nest over the warehouse's own ground, the iron bed and the near tracks (its territory would cover them).
        ((JsonObject)wilds["nests"]!)["keep"] = new JsonArray(new JsonObject { ["lat"] = N(wl), ["lon"] = N(wo), ["radius"] = KeepRadius });
    }

    /// <summary>A straight track from one spot to the next as overlapping fields of the track biome, each about <see cref="TrackStep"/> m long.</summary>
    private static IEnumerable<JsonObject> TrackFields(double radius, (double E, double N) a, (double E, double N) b, ref int seed)
    {
        var list = new List<JsonObject>();
        double de = b.E - a.E, dn = b.N - a.N, len = Math.Sqrt(de * de + dn * dn);
        var count = Math.Max((int)Math.Ceiling(len / TrackStep), 1);
        for (var i = 0; i < count; i++)
        {
            var t = (i + 0.5) / count;
            var (la, lo) = Offset(radius, a.E + de * t, a.N + dn * t);
            // The bearing at the field's own middle, towards its far end: north turns across the district (meridians close in
            // by about 7 degrees over its width at 47 degrees), so the warehouse's bearing would break the track at the joints.
            var (la2, lo2) = Offset(radius, a.E + de * (i + 1.0) / count, a.N + dn * (i + 1.0) / count);
            var bearing = Bearing(la, lo, la2, lo2);
            list.Add(Field(la, lo, len / count + TrackWidth, TrackWidth, Math.Round(bearing, 2), TrackCrop, seed++, ("square", 6.0), ("wander", 0.0), ("edge", 2.0)));
        }
        return list;
    }

    /// <summary>The initial bearing (degrees clockwise from north) from one latitude and longitude to another.</summary>
    private static double Bearing(double lat1, double lon1, double lat2, double lon2)
    {
        double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180, dl = (lon2 - lon1) * Math.PI / 180;
        return Math.Atan2(Math.Sin(dl) * Math.Cos(p2), Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl)) * 180 / Math.PI;
    }

    /// <summary>The district's field biomes: the depot's tracks (grass and fern, no trunks) and its yards (cracked hard standing gone to grass).</summary>
    private static IEnumerable<JsonObject> DistrictBiomes() =>
    [
        FieldBiome("depot track", TrackCrop, "#3e5422", "#4a3c26",
            Plant("grass", 0.6, 0.4, 0.9, "#4a6424", ("jitter", 0.2)),
            Plant("giantfern", 0.02, 0.8, 1.3, "#2e5620", ("patch", 0.6), ("patchScale", 10.0)),
            Plant("bracken", 0.05, 0.5, 0.9, "#2a4d20", ("patch", 0.5), ("patchScale", 12.0)),
            Plant("flowers", 0.04, 0.5, 0.9, "#e0b030", ("patch", 0.7), ("patchScale", 15.0))),
        FieldBiome("depot yard", YardCrop, "#5a6038", "#5e5848",
            Plant("grass", 0.35, 0.3, 0.7, "#5e6e2c", ("jitter", 0.25), ("patch", 0.5), ("patchScale", 8.0)),
            Plant("bracken", 0.02, 0.5, 0.9, "#2a4d20", ("patch", 0.6), ("patchScale", 10.0)),
            Plant("mossystones", 0.0006, 0.5, 1.0, "#6e7062", ("patch", 0.5))), // (broken slabs of the old hard standing)
    ];
}
