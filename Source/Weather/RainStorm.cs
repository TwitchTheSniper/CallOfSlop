using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The tropical rain on a map with a "rain" section (<see cref="RainSettings"/>; docs/weather/WEATHER.md, "Tropical
/// rain"): Tangle's weather as this PC sees it. Storm cells are born over the planetoid, grow, drift on the trade wind,
/// rain themselves out and die; how strong each gets follows how ripe the air under it is, from a parcel lifted through
/// the tropical sounding (<see cref="Convection"/>, ported from the planet engine) as the day heats the ground, so the
/// big thunderstorms come in the afternoon and the nights have only the odd shower. Wet spells bring steadier rain,
/// ground mist forms at dawn and after a downpour, and the humid air hazes the distance.
/// <para>
/// Nothing here has a state that matters: every cell, every flash and every gust is a function of the seed, the space
/// clock (<see cref="SpaceSession.Now"/>, the host's) and the place, so every player sees the same storm over the same
/// hill at the same moment, a late joiner too, and nothing goes on the wire. Each frame works the cells out afresh at
/// four times (now, and 10, 25 and 50 minutes ago for the wet ground's mist), a few dozen cells each; no allocations.
/// Looks and sound only: the simulation never sees it.
/// </para>
/// </summary>
public static class RainStorm
{
    /// <summary>One storm cell as it is at one moment.</summary>
    public struct Cell
    {
        public Vector3 Dir;      // unit, from the planetoid's centre (world axes)
        public float Strength;   // 0..1: how hard it rains under its heart, of the settings' peak
        public float Storm;      // 0..1: how much of a thunderstorm it is (flashes a minute follow it)
        public float Radius;     // m: the rain core's radius (the cloud reaches 2.5 times as far)
        public int Slot;
        public long Epoch;
    }

    /// <summary>One flash (the lightning's shape is in <see cref="Bolts"/>).</summary>
    public struct Flash
    {
        public double Time;        // weather seconds when it fired
        public Vector3 At;         // where the channel meets the ground (or the glow inside the cloud), world
        public float Distance;     // m from the eye when it fired
        public float Energy;       // brightness: 1 a ground stroke, more a positive one, less inside the cloud
        public bool Ground;
        public bool Positive;
        public int Strokes;
        public float Seed;
        public bool Heard;         // its thunder has been handed to the sound
    }

    public const int MaxCells = 96, MaxFlashes = 4;

    /// <summary>
    /// How long the ground's heat lags the sun, seconds: a tropical afternoon is hottest about 2.5 hours after noon in a
    /// 24-hour day, so the same share of the body's own turn (Tangle's one-hour day, survival start brief D: 6 minutes;
    /// a fixed 2.5 h there would be 2.5 turns and put the heat at midnight). A locked or unknown turn counts as 24 hours.
    /// </summary>
    public static double HeatLag(double rotationPeriod) => (rotationPeriod > 0 ? rotationPeriod : 86400) * (2.5 / 24);

    /// <summary>The rain of the map last given to <see cref="Frame"/>, or null (no tropical weather there).</summary>
    public static RainSettings? Settings { get; private set; }

    /// <summary>Is there tropical weather on this map?</summary>
    public static bool Active => Settings != null;

    /// <summary>The weather's clock now, seconds (the space clock's; a local one with no star system).</summary>
    public static double Clock { get; private set; }

    /// <summary>The rain where the camera is, mm an hour, and as a level 0..1 for the looks (a downpour is near 1).</summary>
    public static float RainMm { get; private set; }
    public static float Rain { get; private set; }

    /// <summary>Cloud overhead, 0 (the map's own sky) to 1 (a storm's dark base from edge to edge).</summary>
    public static float Cover { get; private set; }

    /// <summary>How dark it is under the storm, 0 to 1 (the cover, deeper in heavy rain).</summary>
    public static float Gloom { get; private set; }

    /// <summary>Ground mist at the camera, 0 to 1 (dawn's radiation mist and the mist off ground a downpour has wetted).</summary>
    public static float Mist { get; private set; }

    /// <summary>The air at the camera: temperature (K), relative humidity (0..1), CAPE (J/kg) and the cloud base (m over the ground).</summary>
    public static float Temperature { get; private set; } = 300f;
    public static float Humidity { get; private set; } = 0.85f;
    public static float Cape { get; private set; }
    public static float CloudBase { get; private set; } = 600f;

    /// <summary>
    /// Where a bolt goes into the cloud, metres over the ground: the cloud base, but no lower than most of the way to the
    /// sky's own cloud layer (the map's skybox), since that is the cloud the eye sees and a bolt that vanished well under
    /// it would look cut off. On a small world the curve hides a bolt's foot a few kilometres off, so the channel shows
    /// mostly over the treetops.
    /// </summary>
    public static float BoltBase { get; private set; } = 900f;

    /// <summary>How much the camera is out in the open, 0 (under a roof) to 1, eased.</summary>
    public static float Outside { get; private set; } = 1f;

    /// <summary>The wind at the camera, m/s, along the ground (the trade wind and the storms' outflow).</summary>
    public static Vector3 Wind { get; private set; }

    /// <summary>Up at the camera.</summary>
    public static Vector3 Up { get; private set; } = Vector3.UnitY;

    /// <summary>How far you see now, metres (the fog's end).</summary>
    public static float Visibility { get; private set; } = 3000f;

    /// <summary>The rain's grey and the storm's in this light.</summary>
    public static Vector3 Color { get; private set; } = new(0.5f);

    /// <summary>The flashes' light at the camera now, as a share of the noon sun (the light and the sky add it).</summary>
    public static float FlashLight { get; private set; }

    /// <summary>The flashes' glow in the sky's clouds now, 0.. (the sky veil brightens by it).</summary>
    public static float FlashSky { get; private set; }

    /// <summary>The rain's drift so far, metres, wrapped to <see cref="RainBox"/> (the renderer's offset).</summary>
    public static Vector3 Drift => new((float)_driftX, (float)_driftY, (float)_driftZ);

    /// <summary>The box of rain round the camera, metres across.</summary>
    public const float RainBox = 26f;

    /// <summary>How fast the drops fall, m/s (Game-Engine's PrecipLook: 6.5), and the share of the wind they lag.</summary>
    public const float FallSpeed = 7.5f, Shear = 0.3f;

    /// <summary>Checks and pictures: every flash held at this age (s) so a picture catches its stroke, or below 0 (the window tool's <c>rain bolt</c> sets it, <c>rain off</c> clears it).</summary>
    public static float FreezeAge = -1f;

    /// <summary>A flash's age now, seconds.</summary>
    public static float AgeOf(in Flash f) => FreezeAge >= 0f ? FreezeAge : (float)(Clock - f.Time);

    /// <summary>A forced storm over the camera for checks and pictures (the window tool's <c>rain</c> verb), 0..1, or below 0 for none.</summary>
    public static float Force = -1f;

    /// <summary>The cells this frame (the first <see cref="CellCount"/>).</summary>
    public static ReadOnlySpan<Cell> Cells => _cells.AsSpan(0, CellCount);
    public static int CellCount { get; private set; }

    /// <summary>The newest flashes (a ring of <see cref="MaxFlashes"/>, slot n % MaxFlashes); <see cref="FlashCount"/> fired so far.</summary>
    public static ReadOnlySpan<Flash> Flashes => _flashes;
    public static long FlashCount { get; private set; }

    private static readonly Cell[] _cells = new Cell[MaxCells + 1], _past = new Cell[MaxCells + 1];
    private static readonly Flash[] _flashes = new Flash[MaxFlashes];
    private static Map? _map;
    private static double _local, _lastFlashT = double.NaN, _driftX, _driftY, _driftZ, _nextShelter, _lastClock;
    private static float _openTarget = 1f, _wet;
    private static double _nextWet, _wetAt;
    private static readonly float[] Ripe = new float[33], Base = new float[33], CapeTable = new float[33];
    private static bool _tables;

    /// <summary>Back to calm (a new map, or the menus).</summary>
    public static void Reset()
    {
        Settings = null;
        _map = null;
        RainMm = Rain = Cover = Gloom = Mist = FlashLight = FlashSky = 0f;
        Outside = _openTarget = 1f;
        Visibility = 3000f;
        Wind = Vector3.Zero;
        CellCount = 0;
        _lastFlashT = double.NaN;
        _nextShelter = 0;
        _nextWet = 0;
        _wet = 0f;
        Array.Clear(_flashes);
    }

    // ---- The air over a place --------------------------------------------------------------------------------------

    /// <summary>
    /// The tropical sounding's parcel for a ground heated by <paramref name="heat"/> (the day's sun on it, a few hours
    /// late, 0 at night to 1 under a noon sun overhead): how ripe the air is for a storm (0..1), its CAPE (J/kg), its
    /// cloud base (m) and the air's temperature (K) and relative humidity. Tabled once (33 steps of heat), then read.
    /// </summary>
    public static float AirAt(float heat, out float cape, out float lcl, out float temperature, out float humidity)
    {
        if (!_tables)
            BuildTables();
        heat = Math.Clamp(heat, 0f, 1f);
        temperature = SurfaceT(heat);
        humidity = SurfaceRh(heat);
        var f = heat * 32f;
        var i = Math.Min((int)f, 31);
        var k = f - i;
        cape = CapeTable[i] + (CapeTable[i + 1] - CapeTable[i]) * k;
        lcl = Base[i] + (Base[i + 1] - Base[i]) * k;
        return Ripe[i] + (Ripe[i + 1] - Ripe[i]) * k;
    }

    // A wet tropical day near sea level: 295.5 K at dawn, 303.5 K by mid-afternoon, the humidity falling from 96% to 70%
    // as the air warms; the free troposphere over it warm and moist (lapse 6.2 K/km up to a 15 km tropopause).
    private static float SurfaceT(float heat) => 295.5f + 8.0f * heat; // (the night's ground cooler than the air over it: a lid of CIN)
    private static float SurfaceRh(float heat) => 0.96f - 0.26f * heat;

    private static void BuildTables()
    {
        var s = new Sounding { SeaLevelT = 299.0f, Lapse = 0.0062f, Tropopause = 15_000 };
        for (var i = 0; i <= 32; i++)
        {
            var heat = i / 32f;
            var t = SurfaceT(heat);
            var q = SurfaceRh(heat) * Convection.SatQ(t, Convection.Pressure(0));
            Convection.Parcel(s, 0, t, q, out var cape, out var cin, out var lcl);
            CapeTable[i] = cape;
            Base[i] = lcl;
            // How ripe: Game-Engine's activity (CAPE against CIN, with the day's thermals as the trigger: 0.3 m/s of rising
            // air under a hot sun, the sea breezes and slopes), never quite nothing (a night shower off the warm ground).
            // The energy beyond what the trigger needs sets how big the storms grow: the afternoon's 4-5 kJ/kg, the strongest.
            Ripe[i] = 0.12f + 0.88f * Convection.Activity(cape, cin, 0.02f + 0.3f * heat) * (0.3f + 0.7f * Convection.Smooth(1500, 4500, cape));
        }
        _tables = true;
    }

    // ---- The cells -------------------------------------------------------------------------------------------------

    private static uint Hash(uint x)
    {
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return x;
    }

    private static float H(int seed, int slot, long epoch, int n) =>
        Hash((uint)seed * 0x9E3779B1u ^ Hash((uint)slot * 0x85EBCA77u ^ Hash((uint)epoch ^ (uint)(epoch >> 32) * 0xC2B2AE3Du) ^ (uint)n * 0x27D4EB2Fu)) / 4_294_967_296f;

    private static float Smooth(float a, float b, float x)
    {
        var k = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return k * k * (3f - 2f * k);
    }

    /// <summary>How many cells a planetoid of <paramref name="radius"/> m has at once: one for every 300 km2 of ground on a showery day.</summary>
    public static int SlotsFor(RainSettings s, float radius) =>
        Math.Clamp((int)MathF.Round(s.Showers * 4f * MathF.PI * radius * radius / 1e6f / 300f), 0, MaxCells);

    /// <summary>The planetoid's axis (its poles are up and down the map's Y: latitude 90 is +Y): the storms drift round it on the trade wind (world axes).</summary>
    private static readonly Vector3 Axis = Vector3.UnitY;

    /// <summary>
    /// How much the sun has heated the ground under <paramref name="dir"/>, 0 (the end of the night) to 1 (mid-afternoon),
    /// from the local solar time: <paramref name="sunLag"/> is the sun a few hours ago, so the heat peaks after noon. A
    /// jungle "hot and wet from pole to pole" is warm by its air, not by how high its sun climbs, so only the hour counts,
    /// and near the poles, where the hour means little, the heat settles to a steady middle.
    /// </summary>
    public static float HeatAt(Vector3 sunLag, Vector3 dir)
    {
        var sh = sunLag - Axis * Vector3.Dot(sunLag, Axis);
        var dh = dir - Axis * Vector3.Dot(dir, Axis);
        var w = dh.Length();
        var sl = sh.Length();
        if (sl < 1e-3f || w < 1e-4f)
            return 0.45f;
        var cosH = Vector3.Dot(sh / sl, dh / w);
        var local = MathF.Pow(MathF.Max(cosH, 0f), 0.8f);
        return 0.45f + (local - 0.45f) * MathF.Min(w * 1.6f, 1f);
    }

    /// <summary>
    /// The storm cells at weather time <paramref name="t"/> (seconds) over a planetoid of <paramref name="radius"/> m whose
    /// ground the sun heated as <paramref name="sunLag"/> shows (its direction a few hours ago, world axes), into
    /// <paramref name="into"/>; the count back. Each slot lives a cell's life again and again, born somewhere new each
    /// time (from the seed, the slot and that life's number), so the set is the same on every PC.
    /// </summary>
    public static int CellsAt(RainSettings s, double t, float radius, Vector3 sunLag, Span<Cell> into)
    {
        var slots = Math.Min(SlotsFor(s, radius), into.Length);
        var n = 0;
        var spin = s.Wind / MathF.Max(radius, 100f); // (rad/s the trade wind carries a cell round)
        for (var k = 0; k < slots; k++)
        {
            var period = s.Life * 60.0 * (0.75 + 0.5 * H(s.Seed, k, -1, 0));
            var x = t / period + H(s.Seed, k, -1, 1);
            var epoch = (long)Math.Floor(x);
            var age = (float)(x - epoch);
            var life = Smooth(0f, 0.28f, age) * (1f - Smooth(0.5f, 1f, age));
            if (life <= 0f)
                continue;
            // Born at a point spread evenly over the sphere, then carried along by the trade wind since.
            var z = H(s.Seed, k, epoch, 2) * 2f - 1f;
            var a = H(s.Seed, k, epoch, 3) * MathF.Tau;
            var r = MathF.Sqrt(MathF.Max(1f - z * z, 0f));
            var birth = new Vector3(r * MathF.Cos(a), z, r * MathF.Sin(a));
            var dir = Vector3.Transform(birth, Quaternion.CreateFromAxisAngle(Axis, (float)(spin * age * period)));
            var heat = HeatAt(sunLag, dir);
            var ripe = AirAt(heat, out _, out _, out _, out _);
            var potential = MathF.Pow(H(s.Seed, k, epoch, 4), 1.4f);
            var strength = potential * ripe * life;
            if (strength < 0.01f)
                continue;
            ref var c = ref into[n++];
            c.Dir = dir;
            c.Strength = strength;
            // A thunderstorm: a strong cell in ripe air, at its height (the mature stage), more so with the setting.
            c.Storm = Smooth(0.75f - 0.4f * s.Thunder, 1.05f - 0.4f * s.Thunder, potential * ripe) * Smooth(0.15f, 0.4f, age) * (1f - Smooth(0.55f, 0.8f, age)) * MathF.Min(s.Thunder * 3f, 1f);
            c.Radius = (1200f + 1800f * H(s.Seed, k, epoch, 5)) * (0.7f + 0.6f * potential);
            c.Slot = k;
            c.Epoch = epoch;
        }
        return n;
    }

    /// <summary>The wet spell over <paramref name="dir"/> at <paramref name="t"/>, 0..1: a slow swell over days, a front's edge moving round the world.</summary>
    public static float SpellAt(RainSettings s, double t, Vector3 dir)
    {
        if (s.Spells <= 0f)
            return 0f;
        var ph = s.Seed * 0.618034;
        var hours = t / 3600.0;
        var swell = 0.5 + 0.3 * Math.Sin(Math.Tau * (hours / 31.0 + ph)) + 0.2 * Math.Sin(Math.Tau * (hours / 13.7 + ph * 1.7) + dir.X * 1.9 + dir.Z * 1.3 + dir.Y * 0.7);
        var th = 1f - s.Spells;
        return Smooth(th - 0.08f, th + 0.12f, (float)swell);
    }

    /// <summary>
    /// The rain (mm an hour) at the point of the ground under <paramref name="dir"/>, the cloud over it (0..1) and the wind
    /// from the cells' outflow there (m/s, world axes), from cells already worked out for one time.
    /// </summary>
    public static float RainAt(RainSettings s, ReadOnlySpan<Cell> cells, float spell, float radius, Vector3 dir, out float cover, out Vector3 outflow)
    {
        var mm = spell * (0.8f + 2.2f * spell); // (a wet spell's steady rain: drizzle to a moderate 3 mm/h)
        var clear = 1f - 0.85f * spell;
        outflow = Vector3.Zero;
        foreach (ref readonly var c in cells)
        {
            var dot = Math.Clamp(Vector3.Dot(c.Dir, dir), -1f, 1f);
            var d = MathF.Acos(dot) * radius;
            var q = d / c.Radius;
            if (q > 6f)
                continue;
            mm += c.Strength * s.Peak * MathF.Exp(-q * q);
            var qc = q / 2.5f;
            clear *= 1f - MathF.Min(c.Strength * 2.2f, 1f) * MathF.Exp(-qc * qc);
            // The cold outflow under a storm: out from the heart, strongest a core's width out (the gust front), along the ground.
            var away = c.Dir * -1f + dir * dot; // (from the cell, tangent at the point)
            var al = away.Length();
            if (al > 1e-5f)
                outflow += away / al * (c.Strength * 11f * q * MathF.Exp(0.5f * (1f - q * q)));
        }
        cover = 1f - clear;
        return mm;
    }

    // ---- The frame -------------------------------------------------------------------------------------------------

    /// <summary>
    /// Moves the weather on to <paramref name="clock"/> (weather seconds: the space clock's, or null for a local clock) with
    /// the camera at <paramref name="eye"/> on <paramref name="map"/>. <paramref name="sunLag"/>: the sun's direction about
    /// 2.5 hours ago (the ground's heat lags it; world axes, null on a map with a fixed sun). <paramref name="dt"/>: real
    /// seconds since the last frame.
    /// </summary>
    public static void Frame(Map map, double? clock, double dt, Vector3 eye, Vector3 sunLag, in LightSetup light, ConstructWorld? constructs)
    {
        if (!ReferenceEquals(map, _map))
        {
            Reset();
            _map = map;
            Settings = map.Rain;
        }
        if (Settings is not { } s || map.Planetoid is not { } pl)
            return;
        dt = Math.Clamp(dt, 0, 0.25);
        _local += dt;
        var t = clock ?? _local;
        var tick = t - _lastClock;
        _lastClock = t;
        Clock = t;
        var centre = pl.Center;
        var radius = pl.Ground;
        var fromC = eye - centre;
        var dir = fromC.LengthSquared() > 1f ? Vector3.Normalize(fromC) : Vector3.UnitY;
        var up = GravityFrames.UpAt(eye);
        Up = up;

        // The air over the camera: the ground's heat now (the sun a few hours ago on it) and the cells now.
        var heat = HeatAt(sunLag, dir);
        AirAt(heat, out var cape, out var lcl, out var temp, out var rh);
        var n = CellsAt(s, t, radius, sunLag, _cells);
        if (Force >= 0f && n < _cells.Length)
            _cells[n++] = new Cell { Dir = dir, Strength = Force, Storm = Smooth(0.45f, 0.8f, Force), Radius = 2500f, Slot = -1, Epoch = 0 };
        CellCount = n;
        var spell = SpellAt(s, t, dir);
        var mm = RainAt(s, _cells.AsSpan(0, n), spell, radius, dir, out var cover, out var outflow);
        var height = pl.RoughAltitude(eye);
        CloudBase = MathF.Max(lcl * (1f - 0.5f * MathF.Min(mm / 30f, 1f)), 250f); // (rain-cooled air under a storm brings the base down)
        BoltBase = MathF.Max(CloudBase + 300f, (map.Skybox?.CloudAltitude ?? 1200f) * 0.85f);
        // Above the cloud base the rain is gone (you are in the cloud, then over it).
        var below = 1f - Smooth(CloudBase, CloudBase * 1.6f + 200f, height);
        RainMm = mm * below;
        Rain = 1f - MathF.Exp(-RainMm / 22f);
        Cover = cover * (1f - Smooth(CloudBase * 1.6f + 200f, CloudBase * 4f + 1500f, height));
        Gloom = Cover * (0.55f + 0.45f * Rain);
        Cape = cape;
        // Rain cools the air and wets it to saturation.
        Temperature = temp - 4f * Rain;
        Humidity = MathF.Min(rh + (1f - rh) * MathF.Min(Rain * 2f + Cover * 0.3f, 1f), 1f);

        // Mist: the dawn's (the ground cold and the air near saturation until the late sun warms it) and the steam off
        // ground a downpour has wetted (the rain 10, 25 and 50 minutes ago here: no state, so a late joiner sees it too).
        if (_local >= _nextWet || Math.Abs(t - _wetAt) > 30)
        {
            _nextWet = _local + 1.0; // (once a second is plenty: the wet ground changes over minutes)
            _wetAt = t;
            _wet = 0f;
            ReadOnlySpan<double> ago = [600, 1500, 3000];
            ReadOnlySpan<float> share = [0.45f, 0.35f, 0.2f];
            for (var i = 0; i < ago.Length; i++)
            {
                var m = CellsAt(s, t - ago[i], radius, sunLag, _past);
                _wet += share[i] * RainAt(s, _past.AsSpan(0, m), SpellAt(s, t - ago[i], dir), radius, dir, out _, out _);
            }
        }
        var wet = _wet;
        var dawn = 1f - Smooth(0.05f, 0.35f, heat);
        var mist = s.Mist * MathF.Max(dawn * Smooth(0.9f, 0.95f, rh) * 0.75f, Smooth(2f, 20f, wet) * (0.75f - 0.35f * heat));
        Mist = mist * (1f - Smooth(150f, 400f, height));

        // The wind along the ground: the trade wind (round the axis, eastward) and the storms' outflow, gusting.
        var trade = Vector3.Cross(Axis, dir);
        trade = trade.LengthSquared() > 1e-6f ? Vector3.Normalize(trade) : Vector3.Zero;
        var gust = 0.75f + 0.25f * (float)(Math.Sin(t * 0.9) * Math.Sin(t * 0.37 + 1.1));
        var wind = (trade * s.Wind * (1f + Smooth(0f, 200f, height)) + outflow) * gust;
        wind -= up * Vector3.Dot(wind, up);
        Wind = wind;

        // The drops: falling, slanting with the wind (they lag it by Shear).
        var fall = Wind * (1f - Shear) - up * FallSpeed;
        _driftX = Wrap(_driftX + fall.X * dt);
        _driftY = Wrap(_driftY + fall.Y * dt);
        _driftZ = Wrap(_driftZ + fall.Z * dt);

        // Out in it or sheltered (the cold storm's rays).
        if (_local >= _nextShelter)
        {
            _nextShelter = _local + 0.1;
            var w = Wind.LengthSquared() > 0.01f ? Vector3.Normalize(Wind) : Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
            _openTarget = ColdStorm.Openness(eye, up, w, constructs);
        }
        Outside += (_openTarget - Outside) * (1f - MathF.Exp(-(float)dt * 3f));

        // How far you see: the humid haze, the rain (a 50 mm/h downpour about 350 m) and the mist.
        var hazeVis = 6000f / (1f + 2.5f * s.Haze * Humidity * Humidity) * (1f + MathF.Max(height, 0f) / 600f); // (the haze lies in the low air: from a height you see the ground through it)
        var rainVis = 9000f / (1f + MathF.Pow(RainMm, 1.1f) * 0.45f);
        var mistVis = 2000f / (1f + 18f * Mist);
        Visibility = MathF.Min(MathF.Min(hazeVis, rainVis), MathF.Min(mistVis, map.FarPlane * 0.9f));

        // The rain's and the storm's grey in this light.
        var sunUp = MathF.Max(Vector3.Dot(light.SunDir, up), 0f);
        var lum = (light.AmbSky.X + light.AmbSky.Y + light.AmbSky.Z) / 3f * 0.9f + (light.SunColor.X + light.SunColor.Y + light.SunColor.Z) / 3f * MathF.Sqrt(sunUp) * 0.6f;
        Color = s.Color * Math.Clamp(lum, 0.04f, 1.05f) * (1f - 0.45f * Gloom);

        Lightning(s, pl, t, tick, eye);
    }

    // ---- Lightning ---------------------------------------------------------------------------------------------------

    /// <summary>Flashes are drawn for in time slots of this many seconds, each cell's from its own hash.</summary>
    private const double FlashSlot = 1.5;

    private static void Lightning(RainSettings s, Planetoid pl, double t, double tick, Vector3 eye)
    {
        // The slots since the last frame (a jump of the clock, a time warp or a first frame: only the last few seconds).
        if (double.IsNaN(_lastFlashT) || tick < 0 || tick > 6)
            _lastFlashT = t - Math.Min(Math.Max(tick, 0), 6);
        var from = (long)Math.Floor(_lastFlashT / FlashSlot);
        var to = (long)Math.Floor(t / FlashSlot);
        for (var slot = from; slot <= to; slot++)
            for (var i = 0; i < CellCount; i++)
            {
                ref readonly var c = ref _cells[i];
                if (c.Storm <= 0.01f)
                    continue;
                // Up to 6 flashes a minute from the strongest (most inside the cloud).
                var rate = 6f / 60f * c.Storm;
                var key = c.Slot < 0 ? 977 : c.Slot;
                var roll = H(s.Seed ^ 0x5bd1e995, key, slot, 0);
                if (roll >= rate * FlashSlot)
                    continue;
                var when = (slot + H(s.Seed ^ 0x5bd1e995, key, slot, 1)) * FlashSlot;
                if (when <= _lastFlashT || when > t)
                    continue;
                Fire(s, pl, c, key, slot, when, eye);
            }
        _lastFlashT = t;

        // The flashes' light now, at the camera and in the clouds overhead.
        var light = 0f;
        var sky = 0f;
        foreach (ref readonly var f in _flashes.AsSpan())
        {
            if (f.Energy <= 0f)
                continue;
            var b = LightningBolt.Light(AgeOf(f), f.Ground, f.Strokes, f.Positive, f.Seed) * f.Energy;
            if (b <= 0f)
                continue;
            light += LightningBolt.GroundLight(b, f.Distance, 1f);
            sky += b * 3000f * 3000f / (f.Distance * f.Distance + 3000f * 3000f);
        }
        FlashLight = float.IsFinite(light) ? light : 0f; // (never a NaN into the light: it blacks out the frame and the post effects' history)
        FlashSky = float.IsFinite(sky) ? sky : 0f;
    }

    private static void Fire(RainSettings s, Planetoid pl, in Cell c, int key, long slot, double when, Vector3 eye, bool forceGround = false)
    {
        var seed = H(s.Seed ^ 0x2545F491, key, slot, 2);
        // Where in the cell: anywhere in its core.
        var tangentA = Vector3.Normalize(Vector3.Cross(c.Dir, MathF.Abs(c.Dir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var tangentB = Vector3.Cross(c.Dir, tangentA);
        var ang = H(s.Seed, key, slot, 3) * MathF.Tau;
        var off = MathF.Sqrt(H(s.Seed, key, slot, 4)) * c.Radius * 0.7f / pl.Ground;
        var dir = Vector3.Normalize(c.Dir + (tangentA * MathF.Cos(ang) + tangentB * MathF.Sin(ang)) * off);
        // Ground or cloud: Price and Rind's share for a deep tropical storm (the freezing level near 4.8 km, tops 12-15 km).
        var ground = forceGround || H(s.Seed, key, slot, 5) < LightningBolt.GroundShare(7f + 3f * c.Storm) * 1.6f;
        var positive = ground && H(s.Seed, key, slot, 6) < 0.1f;
        var strokes = 0;
        if (ground && !positive)
        {
            strokes = 1;
            for (var m = 0; strokes < LightningBolt.MaxStrokes && H(s.Seed, key, slot, 7 + m) < 0.72f; m++)
                strokes++; // (a mean of about 3.5)
        }
        else if (positive)
            strokes = 1;
        var index = (int)(FlashCount % MaxFlashes);
        FlashCount++;
        var surface = LightningBolt.GroundRadius(pl, dir);
        var at = pl.Center + dir * (ground ? surface : surface + BoltBase + 1200f);
        ref var f = ref _flashes[index];
        f = new Flash
        {
            Time = when, At = at, Distance = MathF.Max(Vector3.Distance(at, eye), 30f), Energy = positive ? 1.5f : ground ? 1f : 0.6f,
            Ground = ground, Positive = positive, Strokes = strokes, Seed = seed,
        };
        if (ground)
            LightningBolt.Build(index, pl, dir, BoltBase, seed);
        else
            LightningBolt.Clear(index);
    }

    /// <summary>A ground flash forced <paramref name="distance"/> m out along <paramref name="toward"/> from the camera now (the window tool's <c>rain bolt</c>, for checks and pictures).</summary>
    public static void ForceFlash(Vector3 eye, Vector3 toward, float distance)
    {
        if (Settings is not { } s || _map?.Planetoid is not { } pl)
            return;
        var up = Vector3.Normalize(eye - pl.Center);
        var flat = toward - up * Vector3.Dot(toward, up);
        flat = flat.LengthSquared() > 1e-6f ? Vector3.Normalize(flat) : Vector3.Normalize(Vector3.Cross(up, Vector3.UnitX));
        var dir = Vector3.Normalize(up + flat * (distance / pl.Ground));
        if (!float.IsFinite(dir.X + dir.Y + dir.Z))
            return;
        var c = new Cell { Dir = dir, Strength = 1f, Storm = 1f, Radius = 1f, Slot = 999, Epoch = 0 };
        Fire(s, pl, c, 999, FlashCount + 7, Clock, eye, forceGround: true);
    }

    /// <summary>The next thunder due to be heard by now: its distance and loudness; false when none is due.</summary>
    public static bool TakeThunder(out float distance, out float energy, out bool ground)
    {
        for (var i = 0; i < _flashes.Length; i++)
        {
            ref var f = ref _flashes[i];
            if (f.Heard || f.Energy <= 0f || Clock - f.Time < f.Distance / 343f)
                continue;
            f.Heard = true;
            if (Clock - f.Time > f.Distance / 343f + 2.0) // (a time warp or a jump: too late to be heard)
                continue;
            (distance, energy, ground) = (f.Distance, f.Energy, f.Ground);
            return true;
        }
        (distance, energy, ground) = (0f, 0f, false);
        return false;
    }

    private static double Wrap(double v)
    {
        v %= RainBox;
        return v < 0 ? v + RainBox : v;
    }

    // ---- Light and fog ---------------------------------------------------------------------------------------------

    /// <summary>
    /// <paramref name="light"/> under the weather: the sun dimmed by the cloud over you and spread into a flat grey
    /// ambient, the sky's colours pulled to the storm's grey, a flash's light on top. Steps of 1/40 in the cover so the
    /// light is re-sent only a few times a minute, except while a flash lasts.
    /// </summary>
    public static LightSetup Light(in LightSetup light)
    {
        if (!Active)
            return light;
        var k = MathF.Round(Gloom * 40f) / 40f;
        var c = new Vector3(MathF.Round(Color.X * 64f), MathF.Round(Color.Y * 64f), MathF.Round(Color.Z * 64f)) / 64f;
        var sun = light.SunColor * (1f - 0.85f * k);
        var spread = light.SunColor * (0.28f * k);
        var flash = new Vector3(0.75f, 0.8f, 1f) * MathF.Round(MathF.Min(FlashLight, 1.5f) * 64f) / 64f;
        return light with
        {
            SunColor = sun,
            AmbSky = Vector3.Lerp(light.AmbSky, c * 1.1f, 0.5f * k) * (1f - 0.35f * k) + spread + flash,
            AmbGround = Vector3.Lerp(light.AmbGround, c * 0.8f, 0.5f * k) * (1f - 0.35f * k) + spread * 0.7f + flash * 0.6f,
            Zenith = Vector3.Lerp(light.Zenith, c * 0.8f, k),
            Horizon = Vector3.Lerp(light.Horizon, c, k),
            Ground = Vector3.Lerp(light.Ground, c * 0.7f, k),
            Haze = light.Haze * (1f - 0.5f * k),
        };
    }

    /// <summary>The fog under the weather: out to <see cref="Visibility"/>, greyer in the rain.</summary>
    public static (Vector3 Color, float Start, float End) Fog(Vector3 mapSky, float start, float end)
    {
        if (!Active)
            return (mapSky, start, end);
        var v = MathF.Round(Visibility / 10f) * 10f;
        var e = end > start ? MathF.Min(end, v) : v;
        var c = new Vector3(MathF.Round(Color.X * 64f), MathF.Round(Color.Y * 64f), MathF.Round(Color.Z * 64f)) / 64f;
        c = Vector3.Lerp(mapSky * (1f - 0.4f * Gloom), c, MathF.Min(MathF.Round(MathF.Max(Gloom, Mist * 0.6f) * 40f) / 40f * 1.5f, 1f));
        return (c, MathF.Min(start, e * 0.1f), e);
    }

    /// <summary>The volumetric fog's density and height scale under the weather (VolumeFog: ground mist hugs the hollows, rain thickens the air).</summary>
    public static (float Density, float Height) FogScale() =>
        !Active ? (1f, 1f) : (MathF.Min(1f + 2.5f * Mist + 1.2f * Rain, 3f), 1f - 0.4f * Mist + 0.5f * Rain);
}
