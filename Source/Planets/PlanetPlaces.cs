using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// Named places on a planetoid (survival start brief D, 2026-12-05): the map's <c>"planetoid": { "places": { "start.crash":
/// [[lat, lon]], "start.track.iron": [[lat, lon], ...] } }</c>, written by the planet generator from a world's district
/// (TangleWorld.District) so the starts, the locator and the warehouse read a spot by its name rather than a copied number,
/// and a seed can move the district later. A spot is one point; a track is a line of them. docs/planets/WORLDS.md "Places".
/// </summary>
public sealed partial class Planetoid
{
    /// <summary>Each place's points, latitude and longitude in turn (degrees).</summary>
    public readonly Dictionary<string, double[]> Places = new(StringComparer.Ordinal);

    /// <summary>A unit direction from the centre for a latitude and longitude (degrees).</summary>
    public static Vector3 DirOfLatLon(double lat, double lon)
    {
        double la = lat * Math.PI / 180, lo = lon * Math.PI / 180;
        return new Vector3((float)(Math.Cos(la) * Math.Sin(lo)), (float)Math.Sin(la), (float)(Math.Cos(la) * Math.Cos(lo)));
    }

    /// <summary>A named place's first point as a unit direction from the centre; false if the map has no such place.</summary>
    public bool Place(string name, out Vector3 dir)
    {
        dir = default;
        if (!Places.TryGetValue(name, out var ll) || ll.Length < 2)
            return false;
        dir = DirOfLatLon(ll[0], ll[1]);
        return true;
    }

    /// <summary>A named place's first point on the ground as built (world space); false if the map has no such place.</summary>
    public bool PlaceOnGround(string name, out Vector3 at)
    {
        at = default;
        if (!Place(name, out var d))
            return false;
        at = Center + d * (float)(Radius + HeightAt(d.X, d.Y, d.Z));
        return true;
    }

    /// <summary>The "places" line of the map file (empty with none), so <see cref="ToJson"/> reads back to the same places.</summary>
    private string PlacesJson(string indent)
    {
        if (Places.Count == 0)
            return "";
        static string Js(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        var parts = Places.Select(kv =>
        {
            var pts = new List<string>();
            for (var i = 0; i + 1 < kv.Value.Length; i += 2)
                pts.Add($"[{Js(kv.Value[i])}, {Js(kv.Value[i + 1])}]");
            return $"{JsonSerializer.Serialize(kv.Key)}: [{string.Join(", ", pts)}]";
        });
        return $"{indent}\"places\": {{ {string.Join(", ", parts)} }},\n";
    }

    private static void ParsePlaces(Planetoid p, JsonElement e, string where)
    {
        if (e.ValueKind != JsonValueKind.Object)
            throw new MapFileException($"{where} should be an object of name to a list of [lat, lon]");
        foreach (var kv in e.EnumerateObject())
        {
            if (kv.Value.ValueKind != JsonValueKind.Array || kv.Value.GetArrayLength() == 0)
                throw new MapFileException($"{where}.{kv.Name} should be a list of [lat, lon] (one for a spot, more for a line)");
            var pts = new double[kv.Value.GetArrayLength() * 2];
            var i = 0;
            foreach (var pt in kv.Value.EnumerateArray())
            {
                if (pt.ValueKind != JsonValueKind.Array || pt.GetArrayLength() != 2)
                    throw new MapFileException($"{where}.{kv.Name}: each point is [lat, lon]");
                pts[i++] = Range(pt[0].GetDouble(), -90, 90, where, kv.Name + " lat");
                pts[i++] = Range(pt[1].GetDouble(), -360, 360, where, kv.Name + " lon");
            }
            p.Places[kv.Name] = pts;
        }
    }
}
