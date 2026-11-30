using System.Runtime.CompilerServices;

namespace CallOfSlop;

/// <summary>
/// An idealised temperature profile of the air over one place: a constant lapse rate up to the tropopause, isothermal
/// above. Ported from the planet engine (github.com/mtdsvvzbff-stack/Game-Engine, src/Planet.Weather/Convection.cs),
/// without its capping inversion, which the tropical rain (<see cref="RainStorm"/>) has no use for.
/// </summary>
public struct Sounding
{
    /// <summary>Temperature of the profile extrapolated to sea level (K).</summary>
    public float SeaLevelT;

    /// <summary>Environmental lapse rate (K/m) below the tropopause.</summary>
    public float Lapse;

    /// <summary>Height of the tropopause (m above sea level).</summary>
    public float Tropopause;

    /// <summary>The air temperature (K) at height z (m above sea level).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly float At(float z) => SeaLevelT - Lapse * MathF.Min(z, Tropopause);
}

/// <summary>
/// Moist convection from first principles, ported from the planet engine (Game-Engine's
/// src/Planet.Weather/Convection.cs, which its global weather runs in every cell every step). A surface parcel is lifted
/// through a <see cref="Sounding"/>: dry adiabatically to its lifting condensation level, then along the moist
/// (pseudo-)adiabat. Its buoyancy gives CAPE (the energy a storm can release) and CIN (the work needed to get it there).
/// Every output is a continuous function of the inputs (fixed levels, the condensation level handled exactly inside its
/// layer, CIN over a fixed depth), so nothing switches on or off at a border. Allocation-free. The tropical rain uses it
/// to say how ripe the air over a place is for a thunderstorm as the day heats the ground.
/// </summary>
public static class Convection
{
    public const float G = 9.81f, Cp = 1005, Rd = 287, Lv = 2.5e6f, Eps = 0.622f;

    /// <summary>Layer depth of the parcel walk (m) and how high it goes (m above sea level).</summary>
    public const float Dz = 1000, Top = 15_000;

    /// <summary>CIN is taken over this depth above the ground (m): the boundary layer and the cap above it.</summary>
    public const float CinDepth = 3_000;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Smooth(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Pressure (Pa) at height z (m): an 8.4 km scale height.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Pressure(float z) => 101_325f * MathF.Exp(-z / 8_400f);

    // Pressure() at the parcel walk's fixed levels k Dz and at the middle of the layer below each, worked out once
    // with the same arithmetic as the walk, so the values are the same bit for bit.
    private static readonly float[] LevelP = Levels(false), MidP = Levels(true);

    private static float[] Levels(bool mid)
    {
        var n = (int)(Top / Dz) + 1;
        var p = new float[n];
        for (var k = 0; k < n; k++)
            p[k] = !mid ? Pressure(k * Dz) : k == 0 ? 0 : Pressure((k - 1) * Dz + 0.5f * (k * Dz - (k - 1) * Dz));
        return p;
    }

    /// <summary>Saturation mixing ratio over water (kg/kg) at T (K) and p (Pa): Tetens.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float SatQ(float t, float p)
    {
        var tc = t - 273.15f;
        var es = 610.94f * MathF.Exp(17.625f * tc / (tc + 243.04f));
        return Eps * es / MathF.Max(p - es, 1);
    }

    /// <summary>The moist adiabatic lapse rate (K/m) at T (K) and p (Pa).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float MoistLapse(float t, float p)
    {
        var rs = SatQ(t, p);
        return G * (1 + Lv * rs / (Rd * t)) / (Cp + Lv * Lv * rs * Eps / (Rd * t * t));
    }

    /// <summary>Height of the lifting condensation level above the start (m) for a parcel at T (K) with mixing ratio
    /// q at pressure p: 125 m per kelvin of dew-point depression (Espy).</summary>
    public static float LclHeight(float t, float q, float p)
    {
        var e = MathF.Max(q, 1e-7f) * p / (Eps + q);
        var g = MathF.Log(e / 610.94f);
        var td = 273.15f + 243.04f * g / (17.625f - g);
        return 125 * MathF.Max(0, t - td);
    }

    /// <summary>Lifts a parcel that starts at height <paramref name="ground"/> (m) with temperature
    /// <paramref name="t0"/> (K) and mixing ratio <paramref name="q0"/> through the sounding.</summary>
    /// <param name="cape">Convective available potential energy (J/kg): the positive buoyancy area.</param>
    /// <param name="cin">Convective inhibition (J/kg, positive): the negative buoyancy area in the lowest
    /// <see cref="CinDepth"/>.</param>
    /// <param name="lcl">Lifting condensation level, height above the ground (m): the cloud base.</param>
    public static void Parcel(in Sounding s, float ground, float t0, float q0, out float cape, out float cin, out float lcl)
    {
        ground = MathF.Max(0, ground);
        lcl = LclHeight(t0, q0, Pressure(ground));
        var zLcl = ground + lcl;
        var tLcl = t0 - G / Cp * lcl;
        cape = 0;
        cin = 0;
        var te0 = s.At(ground);
        float z = ground, tp = t0, bPrev = G * (t0 - te0) / te0;
        // Fixed levels every Dz above sea level (the first layer is the part from the ground up to the next level), so
        // the walk changes smoothly with the ground's height.
        for (var k = (int)(ground / Dz) + 1; k * Dz <= Top; k++)
        {
            var zTop = k * Dz;
            if (zTop <= zLcl)
                tp = t0 - G / Cp * (zTop - ground); // dry all the way through the layer
            else
            {
                var from = z;
                if (z < zLcl)
                {
                    tp = tLcl; // dry to the condensation level, moist above
                    from = zLcl;
                }
                var dz = zTop - from;
                // The moist adiabat by the midpoint rule (whole layers read their pressures from the table).
                var half = 0.5f * dz;
                var whole = from == (k - 1) * Dz;
                var tm = tp - MoistLapse(tp, whole ? LevelP[k - 1] : Pressure(from)) * half;
                tp -= MoistLapse(tm, whole ? MidP[k] : Pressure(from + half)) * dz;
            }
            var te = s.At(zTop);
            float b = G * (tp - te) / te, layer = zTop - z;
            // Trapezoids of the positive and negative parts (each continuous in the inputs); CIN only over the part of
            // the layer inside the lowest CinDepth.
            cape += 0.5f * (MathF.Max(0, b) + MathF.Max(0, bPrev)) * layer;
            var low = Math.Clamp(ground + CinDepth - z, 0, layer);
            cin += 0.5f * (MathF.Max(0, -b) + MathF.Max(0, -bPrev)) * low;
            bPrev = b;
            z = zTop;
        }
    }

    /// <summary>How strongly deep convection runs (0..1) given CAPE and CIN (J/kg) and the rising air (m/s): the
    /// trigger is Kain and Fritsch's temperature kick, 1 K (cm/s)^(-1/3) of rising air, worth about 33 J/kg per kelvin
    /// over the boundary layer, on top of the 15 J/kg turbulence always supplies.</summary>
    public static float Activity(float cape, float cin, float lift)
    {
        var kick = MathF.Cbrt(MathF.Max(0, lift) * 100); // K
        var allow = 15 + 33 * kick;
        return Smooth(100, 800, cape) * (1 - Smooth(0.5f * allow, allow, cin));
    }
}
