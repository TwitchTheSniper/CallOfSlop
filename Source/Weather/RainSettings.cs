using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// A map's optional "rain" section (Maps/README.md, "Rain"; docs/weather/WEATHER.md, "Tropical rain"): the weather at
/// ground level on a hot, wet planetoid. Showers and thunderstorms that grow out of the day's heat, drift on the trade
/// wind and rain themselves out, wet spells of steadier rain, ground mist at dawn and after a downpour, and a humid haze
/// (<see cref="RainStorm"/>). Every number comes from the seed, the space clock and the place, so every player sees the
/// same storm over the same hill at the same moment with nothing sent. Looks and sound only: like the sky it is not
/// part of <see cref="Map.ContentHash"/>.
/// </summary>
public sealed class RainSettings
{
    /// <summary>Which storms: the same seed gives the same weather at the same space time.</summary>
    public int Seed = 1;

    /// <summary>How showery it is, 0 (never a shower) to 3 (three times the storm cells of a wet tropical day).</summary>
    public float Showers = 1f;

    /// <summary>The rain under the heart of the strongest storm, mm an hour (a tropical downpour is 50 to 100).</summary>
    public float Peak = 70f;

    /// <summary>How readily a shower grows into a thunderstorm, 0 (never) to 1 (most of the strong ones).</summary>
    public float Thunder = 0.6f;

    /// <summary>A storm cell's life, minutes, from the first tower to the last drizzle.</summary>
    public float Life = 55f;

    /// <summary>The trade wind the storms drift on, m/s.</summary>
    public float Wind = 4f;

    /// <summary>How much ground mist forms at dawn and after rain, 0 to 1.</summary>
    public float Mist = 1f;

    /// <summary>How thick the humid haze is, 0 (clear air) to 1.</summary>
    public float Haze = 0.6f;

    /// <summary>How much of the time a wet spell of steadier rain sets in, 0 to 1.</summary>
    public float Spells = 0.15f;

    /// <summary>The rain's grey in full daylight (the day's light dims it).</summary>
    public Vector3 Color = new(0.56f, 0.60f, 0.60f);

    private static readonly string[] Keys = ["seed", "showers", "peak", "thunder", "life", "wind", "mist", "haze", "spells", "color"];

    public RainSettings Clone() => (RainSettings)MemberwiseClone();

    /// <summary>Reads a "rain" value: true (the defaults), false / null (none) or an object. Mistakes throw with a reason.</summary>
    public static RainSettings? Parse(JsonElement e, string source)
    {
        var where = $"{source}: rain";
        switch (e.ValueKind)
        {
            case JsonValueKind.Null or JsonValueKind.False:
                return null;
            case JsonValueKind.True:
                return new RainSettings();
            case JsonValueKind.Object:
                break;
            default:
                throw new MapFileException($"{where}: expected true, false or an object, got {e}");
        }
        var s = new RainSettings();
        foreach (var p in e.EnumerateObject())
        {
            if (!Keys.Contains(p.Name))
                throw new MapFileException($"{where}: unknown key \"{p.Name}\" (known: {string.Join(", ", Keys)})");
            if (p.Name == "color")
            {
                s.Color = MapFile.ToColour(p.Value, "rain color", source);
                continue;
            }
            if (p.Value.ValueKind != JsonValueKind.Number)
                throw new MapFileException($"{where}: \"{p.Name}\" is a number, got {p.Value}");
            var v = p.Value.GetDouble();
            float In(double lo, double hi, string unit) => v >= lo && v <= hi ? (float)v : throw new MapFileException($"{where}: \"{p.Name}\" is {lo} to {hi}{unit}, got {v}");
            switch (p.Name)
            {
                case "seed":
                    s.Seed = v is >= 0 and <= int.MaxValue && v == Math.Floor(v) ? (int)v : throw new MapFileException($"{where}: \"seed\" is a whole number 0 or more, got {v}");
                    break;
                case "showers": s.Showers = In(0, 3, ""); break;
                case "peak": s.Peak = In(5, 200, " mm an hour"); break;
                case "thunder": s.Thunder = In(0, 1, ""); break;
                case "life": s.Life = In(15, 240, " minutes"); break;
                case "wind": s.Wind = In(0, 25, " m/s"); break;
                case "mist": s.Mist = In(0, 1, ""); break;
                case "haze": s.Haze = In(0, 1, ""); break;
                case "spells": s.Spells = In(0, 1, ""); break;
            }
        }
        return s;
    }

    /// <summary>The "rain" value for these settings (only what differs from the defaults).</summary>
    public string ToJson()
    {
        var d = new RainSettings();
        var parts = new List<string>();
        if (Seed != d.Seed) parts.Add($"\"seed\": {Seed}");
        if (Showers != d.Showers) parts.Add($"\"showers\": {N(Showers)}");
        if (Peak != d.Peak) parts.Add($"\"peak\": {N(Peak)}");
        if (Thunder != d.Thunder) parts.Add($"\"thunder\": {N(Thunder)}");
        if (Life != d.Life) parts.Add($"\"life\": {N(Life)}");
        if (Wind != d.Wind) parts.Add($"\"wind\": {N(Wind)}");
        if (Mist != d.Mist) parts.Add($"\"mist\": {N(Mist)}");
        if (Haze != d.Haze) parts.Add($"\"haze\": {N(Haze)}");
        if (Spells != d.Spells) parts.Add($"\"spells\": {N(Spells)}");
        if (Color != d.Color) parts.Add($"\"color\": [{N(Color.X)}, {N(Color.Y)}, {N(Color.Z)}]");
        return parts.Count == 0 ? "true" : "{ " + string.Join(", ", parts) + " }";
    }

    private static string N(float f) => f.ToString("R", CultureInfo.InvariantCulture);
}
