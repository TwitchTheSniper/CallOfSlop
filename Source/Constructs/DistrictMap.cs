using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Depot Wall Map's plan (survival start brief L, 2026-12-05; <see cref="PanelDraw.District"/>): a planetoid's start district
/// (its <c>"start.*"</c> places, brief D: Planetoid.Places) flattened round the warehouse, east to the right and north up, in metres.
/// Tracks are the places with more than one point; each spot gets a symbol and a short name by what it is. Worked out once per map
/// on whichever side draws it (the map file is on both), so nothing goes on the wire. docs/sandbox/constructs/displays.md "The wall map".
/// </summary>
public sealed class DistrictPlan
{
    public enum Kind : byte { Depot, Crash, Iron, Copper, Nest, Wreck, Stone, Sand, Other }

    public readonly record struct Spot(Vector2 At, Kind What, string Label);

    public Spot[] Spots = [];
    public Vector2[][] Tracks = [];
    public Vector2 Min, Max; // metres round the warehouse, every spot and track inside
    public int Hash;

    private static DistrictPlan? _plan;
    private static Map? _map;

    /// <summary>This map's district (null: the map has no start district).</summary>
    public static DistrictPlan? Of(Map map)
    {
        if (ReferenceEquals(_map, map))
            return _plan;
        _map = map;
        _plan = map.Planetoid is { } pl ? Make(pl) : null;
        return _plan;
    }

    /// <summary>The district's plan from a planetoid's places, or null when it has none.</summary>
    public static DistrictPlan? Make(Planetoid pl)
    {
        var origin = pl.Place("start.warehouse", out var o) ? o : default;
        var spots = new List<Spot>();
        var tracks = new List<Vector2[]>();
        var names = pl.Places.Keys.Where(k => k.StartsWith("start.", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (names.Count == 0)
            return null;
        if (origin == default)
            origin = Vector3.Normalize(names.Aggregate(Vector3.Zero, (a, n) => pl.Place(n, out var d) ? a + d : a));
        var east = Vector3.Cross(Vector3.UnitY, origin);
        east = east.LengthSquared() > 1e-8f ? Vector3.Normalize(east) : Vector3.UnitX; // (at a pole: any way is east)
        var north = Vector3.Cross(origin, east);
        var r = (float)pl.Radius;
        Vector2 Flat(double lat, double lon)
        {
            var d = Planetoid.DirOfLatLon(lat, lon);
            return new Vector2(Vector3.Dot(d, east), Vector3.Dot(d, north)) * r;
        }
        foreach (var name in names)
        {
            var ll = pl.Places[name];
            if (ll.Length > 2)
            {
                var line = new Vector2[ll.Length / 2];
                for (var i = 0; i < line.Length; i++)
                    line[i] = Flat(ll[2 * i], ll[2 * i + 1]);
                tracks.Add(line);
                continue;
            }
            var (kind, label) = KindOf(name);
            spots.Add(new Spot(Flat(ll[0], ll[1]), kind, label));
        }
        var p = new DistrictPlan { Spots = [.. spots], Tracks = [.. tracks] };
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var s in p.Spots)
            (min, max) = (Vector2.Min(min, s.At), Vector2.Max(max, s.At));
        foreach (var t in p.Tracks)
            foreach (var v in t)
                (min, max) = (Vector2.Min(min, v), Vector2.Max(max, v));
        p.Min = min;
        p.Max = max;
        var h = 17;
        foreach (var s in p.Spots)
            h = HashCode.Combine(h, s.At, s.What, s.Label);
        foreach (var t in p.Tracks)
            h = HashCode.Combine(h, t.Length, t[0], t[^1]);
        p.Hash = h;
        return p;
    }

    /// <summary>A spot's kind and its name on the map, by its place name ("start.copper.rich": RICH COPPER).</summary>
    private static (Kind, string) KindOf(string name)
    {
        var rest = name["start.".Length..];
        return rest switch
        {
            "warehouse" => (Kind.Depot, "DEPOT"),
            "crash" => (Kind.Crash, "CRASH"),
            "wreck" => (Kind.Wreck, "SHUTTLE"),
            "nest" => (Kind.Nest, "NEST"),
            "stone" => (Kind.Stone, "STONE"),
            "sand" => (Kind.Sand, "SAND"),
            _ when rest.StartsWith("iron", StringComparison.Ordinal) => (Kind.Iron, "IRON"),
            "copper.poor" => (Kind.Copper, "COPPER"),
            "copper.rich" => (Kind.Copper, "RICH COPPER"),
            _ when rest.StartsWith("copper", StringComparison.Ordinal) => (Kind.Copper, "COPPER"),
            _ => (Kind.Other, rest.Replace('.', ' ').ToUpperInvariant()),
        };
    }

    /// <summary>
    /// The wall map's card (<c>"district.map"</c>): the district plan, and where the map itself hangs as "you are here" (east and north
    /// of the warehouse, NaN off the district). A map with no start district says so.
    /// </summary>
    public static void Fill(ConstructWorld world, Construct c, int part, PanelDef panel, PanelCard card)
    {
        card.State = PanelState.Idle;
        if (World.Map.Planetoid is not { } pl || Of(World.Map) is not { } plan)
        {
            card.Add(0, "No district here");
            return;
        }
        card.Draw = PanelDraw.District;
        card.District = plan;
        var here = new Vector2(float.NaN);
        if (pl.Place("start.warehouse", out var o) && c.WorldCom - pl.Center is { } rel && rel.LengthSquared() > 1f)
        {
            var d = Vector3.Normalize(rel);
            var east = Vector3.Cross(Vector3.UnitY, o);
            east = east.LengthSquared() > 1e-8f ? Vector3.Normalize(east) : Vector3.UnitX;
            var flat = new Vector2(Vector3.Dot(d, east), Vector3.Dot(d, Vector3.Cross(o, east))) * (float)pl.Radius;
            if (Vector3.Dot(d, o) > 0 && flat.X >= plan.Min.X - 300 && flat.X <= plan.Max.X + 300 && flat.Y >= plan.Min.Y - 300 && flat.Y <= plan.Max.Y + 300)
                here = new Vector2(MathF.Round(flat.X / 20) * 20, MathF.Round(flat.Y / 20) * 20); // (to 20 m: a body rocking on its feet doesn't lay it out again)
        }
        card.DistrictHere = here;
    }
}
