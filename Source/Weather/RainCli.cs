using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using CallOfSlop.Space;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>
/// <c>--rain-sim [MAP] [--hours H] [--every MIN] [--from H] [--at X,Y,Z]</c>: the tropical rain (<see cref="RainStorm"/>)
/// on a planetoid map with a "rain" section (default Tangle), headless, from the space clock's start: at the map's spawn
/// (or <c>--at</c>) every MIN minutes the sun, the ground's heat, the air (temperature, humidity, CAPE, cloud base), the
/// cells over the world and the storms among them, the rain, the cloud and the wind there; then a summary (how much of
/// the time it rains, the rain a day, the flashes an hour, the cost of a frame's cells). The sun comes from the map's
/// star system, as in play, so the afternoons are the real ones. For tuning a "rain" section and for checking that the
/// weather is the same function of time it should be.
/// </summary>
public static class RainCli
{
    public static int Run(string[] args)
    {
        var mapName = "Tangle";
        double hours = 36, every = 30, from = 0;
        Vector3? at = null;
        for (var i = 0; i < args.Length; i++)
        {
            var v = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i].ToLowerInvariant())
            {
                case "--rain-sim" when v.Length > 0 && !v.StartsWith("--", StringComparison.Ordinal): mapName = v; break;
                case "--hours": hours = double.Parse(v, CultureInfo.InvariantCulture); break;
                case "--every": every = double.Parse(v, CultureInfo.InvariantCulture); break;
                case "--from": from = double.Parse(v, CultureInfo.InvariantCulture); break;
                case "--at":
                    var p = v.Split(',');
                    at = new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture));
                    break;
            }
        }
        var file = Path.Combine(AppContext.BaseDirectory, "Maps", "Planetoids", mapName + ".json");
        if (!File.Exists(file))
        {
            Console.WriteLine($"[rain] no map file {file}");
            return 1;
        }
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        var root = doc.RootElement;
        if (!root.TryGetProperty("rain", out var rainEl) || RainSettings.Parse(rainEl, mapName) is not { } s)
        {
            Console.WriteLine($"[rain] {mapName} has no rain section");
            return 1;
        }
        var radius = root.GetProperty("planetoid").GetProperty("radius").GetSingle();
        var eye = at ?? new Vector3(0, radius + 36, 0);
        var dir = Vector3.Normalize(eye);
        SpaceBubble? bubble = StarSystems.ForMap(mapName, out var entry, out var body) ? new SpaceBubble(entry.System, body) : null;
        Console.WriteLine($"[rain] {mapName}: radius {radius:0} m, {RainStorm.SlotsFor(s, radius)} cell slots, seed {s.Seed}, {(bubble != null ? entry.System.Name + " sun" : "a fixed sun overhead")}");
        Vector3 Sun(double t) => bubble?.SunDirection(SpaceTime.FromSeconds(Math.Max(t, 0)), eye) ?? Vector3.UnitY;
        var cells = new RainStorm.Cell[RainStorm.MaxCells];
        double raining = 0, mmSum = 0, samples = 0, stormSlots = 0;
        var sw = new Stopwatch();
        var evals = 0;
        for (var t = from * 3600; t <= (from + hours) * 3600; t += every * 60)
        {
            var sunNow = Sun(t);
            var sunLag = Sun(t - RainStorm.HeatLag(bubble?.BodyInfo.RotationPeriod ?? 0));
            sw.Start();
            var n = RainStorm.CellsAt(s, t, radius, sunLag, cells);
            var spell = RainStorm.SpellAt(s, t, dir);
            var mm = RainStorm.RainAt(s, cells.AsSpan(0, n), spell, radius, dir, out var cover, out var outflow);
            sw.Stop();
            evals++;
            var heat = RainStorm.HeatAt(sunLag, dir);
            var ripe = RainStorm.AirAt(heat, out var cape, out var lcl, out var temp, out var rh);
            var storms = 0;
            for (var i = 0; i < n; i++)
                if (cells[i].Storm > 0.05f)
                    storms++;
            stormSlots += storms;
            samples++;
            mmSum += mm;
            if (mm > 0.5f)
                raining++;
            var sunUp = MathF.Asin(Math.Clamp(Vector3.Dot(sunNow, dir), -1f, 1f)) * 180f / MathF.PI;
            Console.WriteLine($"{t / 3600,7:0.0} h  sun {sunUp,5:0}  heat {heat:0.00}  {temp - 273.15f,4:0.0} C {rh * 100,3:0}%  cape {cape,5:0}  ripe {ripe:0.00}  base {lcl,4:0} m  cells {n,2} (storms {storms,2})  spell {spell:0.00}  rain {mm,6:0.0} mm/h  cover {cover:0.00}  outflow {outflow.Length(),4:0.0} m/s");
        }
        var flashesPerHour = stormSlots / Math.Max(samples, 1) * 6 * 60 * 0.5; // (a storm at its height flashes up to 6 a minute; about half that on average)
        Console.WriteLine($"[rain] raining {raining / Math.Max(samples, 1) * 100:0}% of the time here, {mmSum / Math.Max(samples, 1) * 24:0} mm a day; about {flashesPerHour:0} flashes an hour over the world; a frame's cells and rain {sw.Elapsed.TotalMilliseconds * 1000 / Math.Max(evals, 1):0} us");
        return 0;
    }
}
