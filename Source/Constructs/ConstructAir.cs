using System.Numerics;
using System.Text.Json;

namespace CallOfSlop;

/// <summary>A blade's shape (a row of Air.json's "bladeStyles"): what it does to a rotor's push, power and top speed, and four stations root to tip: width over the chord, and how far off the radius it lies, over the radius.</summary>
public sealed record BladeStyleRow(string Id, string Label, float Push, float Power, float Top, Vector2[] Stations)
{
    /// <summary>Its mean width over the chord: its area, so its material and how much of the disc it fills.</summary>
    public float Area => (Stations[0].X + Stations[1].X + Stations[2].X + Stations[3].X) / 4;
}

/// <summary>
/// A planetoid's air: <paramref name="Surface"/> its thickness at the ground (1: sea level's, 0: none), thinning by e every
/// <paramref name="ScaleHeight"/> m up; its fog (VolumeFog.cs): <paramref name="FogDensity"/> per metre at the ground (0: none),
/// thinning by e every <paramref name="FogHeight"/> m, scattering light by <paramref name="FogTint"/>.
/// </summary>
public readonly record struct WorldAir(float Surface, float ScaleHeight, float FogDensity = 0f, float FogHeight = 300f, Vector3 FogTint = default);

/// <summary>The air's numbers (Constructs/Air.json), loaded once; the defaults when the file is missing or refused.</summary>
public sealed class AirTable
{
    public const string Format = "call-of-slop-air/1";
    public float ScaleHeight = 1200, SeaLevel;
    public float LiftHydrogen = 1.12f, LiftHelium = 1.04f, LiftHotAir = 0.31f, LiftVacuum = 1.225f;
    public float GasLitresPerM3 = 1;
    public float SoftFromM3 = 20000, SoftPower = 0.35f, SoftMost = 6;
    public float LeakSpeed = 6, HolePerDamage = 0.002f, HoleMost = 2, HoleCell = 40, IgniteDamage = 80;
    public float CoolShare = 0.008f, VentShare = 0.04f, VentHotShare = 0.12f, PumpShare = 0.02f, BurnShare = 0.25f;
    public float Drag = 0.6f, DragArm = 0.25f, SpinDrag = 0.5f, Turbulence = 0.012f, WindAloftAt = 800, NearMetres = 600;
    public float GroundEffect = 0.25f, GroundEffectSpans = 1;
    public float SoftWingM2 = 600; // past this much wing, lift scales kindly
    public float BodyDrag = 0.004f; // Cd A of a craft, m2 per kg^(2/3): everything that isn't a wing
    public float FlightTop = 140; // m/s: the most a craft flying on its surfaces goes (the arcade cap is 60)
    public float RotorProfile = 0.14f, RotorFigure = 0.75f; // the share of a rotor's power that makes no push, and how well the rest does
    public float RotorHit = 0.3f, RotorShake = 0.2f; // the share of a spinning disc a round meets a blade in; a lost blade's shake as a share of the push
    public BladeStyleRow[] BladeStyles =
    [
        new("straight", "Straight", 1, 1, 1, [new(1, 0), new(1, 0), new(1, 0), new(1, 0)]),
    ];
    /// <summary>Each planetoid's own air (Air.json "worlds", by map name): how thick at its ground (1: sea level's) and how fast it thins. A world not listed has sea-level air thinning by e every <see cref="PlanetScale"/> m.</summary>
    public Dictionary<string, WorldAir> Worlds = new(StringComparer.OrdinalIgnoreCase);
    public float PlanetScale = 1200; // a planetoid's air thins by e every this many metres over its ground, unless "worlds" says otherwise
    public string Problem = "";

    /// <summary>The air round a planetoid map (<see cref="Worlds"/>, else sea-level air at <see cref="PlanetScale"/>).</summary>
    public WorldAir WorldOf(string map) => Worlds.TryGetValue(map, out var w) ? w : new WorldAir(1, PlanetScale);

    public static string FilePath => Path.Combine(AppFolders.Data, "Constructs", "Air.json");

    private static AirTable? _current;

    public static AirTable Current => _current ??= Load(FilePath);

    /// <summary>Sets the table in use (a test; null: load the file again).</summary>
    public static void Use(AirTable? t)
    {
        _current = t;
        ConstructAir.ForgetPlanet();
    }

    public static AirTable Load(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ConstructPartException or InvalidOperationException)
        {
            Console.WriteLine($"[constructs] {path}: {ex.Message}: the defaults stand");
            return new AirTable { Problem = ex.Message };
        }
    }

    public static AirTable Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (ConstructParts.Opt(root, "format")?.GetString() != Format)
            throw new ConstructPartException($"\"format\" must be \"{Format}\"");
        ConstructParts.Known(root, ["format", "about", "scaleHeight", "seaLevel", "lift", "gasLitresPerM3", "softFromM3", "softPower", "softMost", "leakSpeed", "holePerDamage", "holeMost", "holeCell", "igniteDamage", "coolShare", "ventShare", "ventHotShare", "pumpShare", "burnShare", "drag", "dragArm", "spinDrag", "turbulence", "windAloftAt", "nearMetres", "groundEffect", "groundEffectSpans", "softWingM2", "bodyDrag", "flightTop", "rotorProfile", "rotorFigure", "rotorHit", "rotorShake", "bladeStyles", "planetScale", "worlds"], "Air.json");
        var t = new AirTable();
        static float Num(JsonElement e, string key, float now, float lo, float hi)
        {
            if (ConstructParts.Opt(e, key) is not { } v)
                return now;
            var n = v.GetSingle();
            if (!(n >= lo && n <= hi))
                throw new ConstructPartException($"\"{key}\" is {lo} to {hi}");
            return n;
        }
        t.ScaleHeight = Num(root, "scaleHeight", t.ScaleHeight, 10, 100_000);
        t.SeaLevel = Num(root, "seaLevel", t.SeaLevel, -100_000, 100_000);
        t.PlanetScale = Num(root, "planetScale", t.PlanetScale, 10, 100_000);
        if (ConstructParts.Opt(root, "worlds") is { } worlds)
            foreach (var w in worlds.EnumerateObject())
            {
                ConstructParts.Known(w.Value, ["air", "scaleHeight", "fog", "about"], $"Air.json, worlds, {w.Name}");
                var air = Num(w.Value, "air", 1, 0, 100);
                float fogD = 0f, fogH = 300f;
                var tint = Vector3.One;
                if (ConstructParts.Opt(w.Value, "fog") is { } fog)
                {
                    ConstructParts.Known(fog, ["density", "height", "tint"], $"Air.json, worlds, {w.Name}, fog");
                    fogD = Num(fog, "density", 0, 0, 1);
                    fogH = Num(fog, "height", fogH, 1, 100_000);
                    if (ConstructParts.Opt(fog, "tint") is { } tc)
                    {
                        if (tc.GetArrayLength() != 3)
                            throw new ConstructPartException($"worlds, {w.Name}, fog: \"tint\" is [r, g, b]");
                        tint = new Vector3(tc[0].GetSingle(), tc[1].GetSingle(), tc[2].GetSingle());
                        if (!(tint.X is >= 0 and <= 2 && tint.Y is >= 0 and <= 2 && tint.Z is >= 0 and <= 2))
                            throw new ConstructPartException($"worlds, {w.Name}, fog: \"tint\" is 0 to 2 a channel");
                    }
                    if (air <= 0 && fogD > 0)
                        throw new ConstructPartException($"worlds, {w.Name}: fog needs air");
                }
                t.Worlds[w.Name] = new WorldAir(air, Num(w.Value, "scaleHeight", t.PlanetScale, 10, 100_000), fogD, fogH, tint);
            }
        if (ConstructParts.Opt(root, "lift") is { } lift)
        {
            ConstructParts.Known(lift, ["hydrogen", "helium", "hotAir", "vacuum"], "Air.json, lift");
            t.LiftHydrogen = Num(lift, "hydrogen", t.LiftHydrogen, 0, 100);
            t.LiftHelium = Num(lift, "helium", t.LiftHelium, 0, 100);
            t.LiftHotAir = Num(lift, "hotAir", t.LiftHotAir, 0, 100);
            t.LiftVacuum = Num(lift, "vacuum", t.LiftVacuum, 0, 100);
        }
        t.GasLitresPerM3 = Num(root, "gasLitresPerM3", t.GasLitresPerM3, 0.01f, 1000);
        t.SoftFromM3 = Num(root, "softFromM3", t.SoftFromM3, 1, 1e9f);
        t.SoftPower = Num(root, "softPower", t.SoftPower, 0, 2);
        t.SoftMost = Num(root, "softMost", t.SoftMost, 1, 1000);
        t.LeakSpeed = Num(root, "leakSpeed", t.LeakSpeed, 0, 1000);
        t.HolePerDamage = Num(root, "holePerDamage", t.HolePerDamage, 0, 10);
        t.HoleMost = Num(root, "holeMost", t.HoleMost, 0, 10000);
        t.HoleCell = Num(root, "holeCell", t.HoleCell, 0, 100000);
        t.IgniteDamage = Num(root, "igniteDamage", t.IgniteDamage, 0, 1e6f);
        t.CoolShare = Num(root, "coolShare", t.CoolShare, 0, 1);
        t.VentShare = Num(root, "ventShare", t.VentShare, 0, 1);
        t.VentHotShare = Num(root, "ventHotShare", t.VentHotShare, 0, 1);
        t.PumpShare = Num(root, "pumpShare", t.PumpShare, 0, 1);
        t.BurnShare = Num(root, "burnShare", t.BurnShare, 0, 1);
        t.Drag = Num(root, "drag", t.Drag, 0, 10);
        t.DragArm = Num(root, "dragArm", t.DragArm, 0, 1);
        t.SpinDrag = Num(root, "spinDrag", t.SpinDrag, 0, 100);
        t.Turbulence = Num(root, "turbulence", t.Turbulence, 0, 10);
        t.WindAloftAt = Num(root, "windAloftAt", t.WindAloftAt, 1, 1e6f);
        t.NearMetres = Num(root, "nearMetres", t.NearMetres, 0, 1e7f);
        t.GroundEffect = Num(root, "groundEffect", t.GroundEffect, 0, 10);
        t.GroundEffectSpans = Num(root, "groundEffectSpans", t.GroundEffectSpans, 0.01f, 100);
        t.SoftWingM2 = Num(root, "softWingM2", t.SoftWingM2, 1, 1e9f);
        t.BodyDrag = Num(root, "bodyDrag", t.BodyDrag, 0, 1);
        t.FlightTop = Num(root, "flightTop", t.FlightTop, ConstructPhysics.MaxSpeed, ConstructPhysics.MaxFlightSpeed);
        t.RotorProfile = Num(root, "rotorProfile", t.RotorProfile, 0, 0.9f);
        t.RotorFigure = Num(root, "rotorFigure", t.RotorFigure, 0.1f, 1);
        t.RotorHit = Num(root, "rotorHit", t.RotorHit, 0, 1);
        t.RotorShake = Num(root, "rotorShake", t.RotorShake, 0, 2);
        if (ConstructParts.Opt(root, "bladeStyles") is { } styles)
        {
            var rows = new List<BladeStyleRow>();
            foreach (var e in styles.EnumerateArray())
            {
                ConstructParts.Known(e, ["id", "label", "push", "power", "top", "stations"], "Air.json, bladeStyles");
                var st = e.GetProperty("stations").EnumerateArray().Select(x => new Vector2(x[0].GetSingle(), x[1].GetSingle())).ToArray();
                if (st.Length != 4 || Array.Exists(st, x => !(x.X is >= 0.1f and <= 3 && x.Y is >= -0.5f and <= 0.5f)))
                    throw new ConstructPartException("\"stations\" is four [width, offset] rows");
                rows.Add(new BladeStyleRow(e.GetProperty("id").GetString() ?? "", e.GetProperty("label").GetString() ?? "", Num(e, "push", 1, 0.3f, 3), Num(e, "power", 1, 0.3f, 3), Num(e, "top", 1, 0.3f, 3), st));
            }
            if (rows.Count is 0 or > Extrusion.MaxBladeStyles)
                throw new ConstructPartException($"\"bladeStyles\" lists 1 to {Extrusion.MaxBladeStyles} rows");
            t.BladeStyles = rows.ToArray();
        }
        return t;
    }
}

/// <summary>
/// The air (docs/sandbox/CONSTRUCTS.md, "Air and lift"): the one place flight reads it. How thick it is at a point (1 at sea
/// level, thinning with height; none off world: on a planetoid or in space there is no lift, only thrusters and anti-grav),
/// the wind there from the weather, and the hooks for what flies through it. Nothing here allocates.
/// </summary>
public static class ConstructAir
{
    /// <summary>The wind low down and at cloud height (m/s, world x and z), read from the weather four times a second; both zero with no weather. The server's own.</summary>
    public static Vector3 WindLow, WindHigh;
    private static bool _weatherWind;

    /// <summary>Is there air on this world at all? Yes on a planetoid with air (Air.json "worlds": Crumb has none), thinning away above it (<see cref="Density"/>); no on a map with its own curved gravity and no planetoid, which is open space. A gravity generator's volume on a flat world changes nothing.</summary>
    public static bool HasAir => World.Map.Planetoid != null ? Planet.Surface > 0 : GravityFrames.Base == null;

    private static Map? _planetMap;
    private static WorldAir _planet;

    /// <summary>The air of the planetoid map in play (<see cref="AirTable.WorldOf"/>), looked up again when the map changes.</summary>
    public static WorldAir Planet
    {
        get
        {
            var m = World.Map;
            if (!ReferenceEquals(m, _planetMap))
            {
                _planet = AirTable.Current.WorldOf(m.Name);
                _planetMap = m;
            }
            return _planet;
        }
    }

    /// <summary>Forget the cached planet air (a test that swaps the air table).</summary>
    public static void ForgetPlanet() => _planetMap = null;

    /// <summary>How thick the air is at a point: 1 at sea level, thinner with height, 0 off world.</summary>
    public static float Density(Vector3 p)
    {
        if (!HasAir)
            return 0;
        if (World.Map.Planetoid != null)
            return DragShare(p); // (a planetoid's air: 1 at its radius, thinning with height)
        var t = AirTable.Current;
        return p.Y <= t.SeaLevel ? 1f : MathF.Exp((t.SeaLevel - p.Y) / t.ScaleHeight);
    }

    /// <summary>
    /// How much of the arcade air drag a flyer feels (the old <see cref="ConstructPhysics.AirAt"/>): 1 at a planetoid's ground, thinning
    /// by e every scale height of its own air (<see cref="Planet"/>) over <see cref="Planetoid.Ground"/>. Not by how thick its air is at the
    /// ground: this is the game's damping of players, loose bodies and flyers near a world (a merge review, 2026-11-29: scaled by it, a
    /// jump in thin air kept an eighth of its steering, and on airless Crumb blast debris went undamped past its 85 m/s escape speed).
    /// What heats and what is drawn reads <see cref="AirShare"/>.
    /// </summary>
    public static float DragShare(Vector3 p)
    {
        if (GravityFrames.Point is not { } planet || World.Map.Planetoid is not { } pl)
            return 1f;
        return MathF.Exp(-MathF.Max(0, Vector3.Distance(p, planet.Center) - pl.Ground) / Planet.ScaleHeight);
    }

    /// <summary>How thick a planetoid's air really is at a point, of sea level's (<see cref="DragShare"/> times its air at the ground; 0 on an airless world): reentry heat's.</summary>
    public static float AirShare(Vector3 p) =>
        World.Map.Planetoid == null ? DragShare(p) : Planet.Surface <= 0 ? 0f : Planet.Surface * DragShare(p);

    /// <summary>Reads the weather's wind (server, four times a second). Weather only runs on a map with a "weather" section.</summary>
    public static void ReadWeather()
    {
        if (!Weather.Active)
        {
            if (_weatherWind)
                WindLow = WindHigh = Vector3.Zero;
            _weatherWind = false;
            return;
        }
        _weatherWind = true;
        Weather.ReadWind(out var low, out var high);
        WindLow = new Vector3(low.X, 0, low.Y);
        WindHigh = new Vector3(high.X, 0, high.Y);
    }

    /// <summary>The wind at a point (m/s, world axes): the weather's low wind, turning into its cloud-level wind with height. None off world.</summary>
    public static Vector3 Wind(Vector3 p)
    {
        if (!HasAir)
            return Vector3.Zero;
        var t = AirTable.Current;
        if (GravityFrames.Point is { } planet && World.Map.Planetoid is { } pl)
        {
            // Round a planetoid the weather's wind blows along the ground under it, from its radius up.
            var up = GravityFrames.UpOf(planet, p);
            var wind = Vector3.Lerp(WindLow, WindHigh, Math.Clamp((Vector3.Distance(p, planet.Center) - (float)pl.Radius) / t.WindAloftAt, 0, 1));
            return wind - up * Vector3.Dot(wind, up);
        }
        return Vector3.Lerp(WindLow, WindHigh, Math.Clamp((p.Y - t.SeaLevel) / t.WindAloftAt, 0, 1));
    }

    /// <summary>A hook for lifting surfaces: how much more they lift this far over the ground, for this span (1: none).</summary>
    public static float GroundEffect(float height, float span)
    {
        var t = AirTable.Current;
        return 1 + t.GroundEffect * MathF.Max(0, 1 - MathF.Max(0, height) / MathF.Max(0.1f, span * t.GroundEffectSpans));
    }

    /// <summary>The gusts at a point (m/s2): smooth noise in space and time, stronger with the wind. The same at the same point and tick.</summary>
    public static Vector3 Turbulence(Vector3 p, uint tick, float windSpeed)
    {
        var a = AirTable.Current.Turbulence * windSpeed;
        if (a <= 0)
            return Vector3.Zero;
        var w = tick * 0.021f;
        return a * new Vector3(MathF.Sin(p.Z * 0.031f + w) + MathF.Sin(p.Y * 0.053f + w * 1.7f), 0.5f * (MathF.Sin(p.X * 0.041f - w * 1.3f) + MathF.Sin(p.Z * 0.027f + w * 0.6f)), MathF.Sin(p.X * 0.029f + w * 0.8f) + MathF.Sin(p.Y * 0.047f - w * 1.1f));
    }
}
