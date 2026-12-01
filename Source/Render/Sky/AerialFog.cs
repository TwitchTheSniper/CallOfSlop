using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// The haze as a volume of lit air over a planetoid (fog step 3, Sean 2026-12-01: option C of the research page "Why Tangle's fog
/// glows", after Hillaire 2020's aerial perspective). Each frame a compute pass marches the air round the camera and keeps, in a
/// <see cref="Az"/> x <see cref="El"/> x <see cref="Slices"/> RGBA16F texture, what a ray in each direction lets through (alpha) and what the
/// air adds to it (rgb) at each distance out to the fog's end: the air thins with height (<see cref="ScaleHeight"/>), so valleys hold
/// more haze than ridges and a climbing ray clears; each sample is lit by the sky and by the sun only as far as the clouds over it let
/// it through (the cloud shadow grid, <see cref="CloudVolume"/>.Shade), so shafts of sun and shade lie in the haze; its colour is the
/// sky's gradient towards that way, so a clear day looks as it did. Every scene shader's <c>ApplyFog</c> (and the planet's ground) reads
/// it in place of the flat distance fog: colour x what gets through + what the air adds, which never adds light the air doesn't get.
/// Directions are by azimuth round the camera's up and a height packed towards the horizon, distance by its square root (fine near,
/// coarse far). Its frame lives in the cloud block's head (floats 20-31). Planetoids with a sky only; off in the offscreen pictures.
/// Looks only; nothing on the wire. <para>--no-aerial-fog: the step 1 fog (a before picture, a cost check).</para>
/// </summary>
public static unsafe class AerialFog
{
    /// <summary>The volume's cells: round, up and out.</summary>
    public const int Az = 64, El = 32, Slices = 32;

    /// <summary>Sub-steps between two slices.</summary>
    public const int SubSteps = 2;

    /// <summary>How fast the haze thins with height over the planet's ground radius (m).</summary>
    public const float ScaleHeight = 1500f;

    /// <summary>The texture unit every scene shader reads it on (0-31 are taken).</summary>
    public const int Unit = 32;

    /// <summary>--no-aerial-fog.</summary>
    public static bool ForcedOff;

    /// <summary>True when this frame's volume was made (F9, checks).</summary>
    public static bool Live { get; private set; }

    private static GlCompute? _cs;
    private static bool _broken;
    private static uint _tex;
    private static int _lEye, _lCentre, _lAxes0, _lAxes1, _lAxes2, _lAir, _lLight, _lZenith, _lHorizon, _lGround, _lHaze, _lHazeDir, _lCloud, _lSun;
    private static readonly float[] Off = new float[12];

    private const string Src = """
        #version 460 core
        layout(local_size_x = 8, local_size_y = 8) in;
        layout(rgba16f, binding = 0) writeonly uniform image3D uOut;
        uniform vec3 uSunDir;      // towards the sun (the key light)
        """ + "\n" + CloudVolume.ShadeGlsl + "\n" + """
        uniform vec3 uEye;         // the camera (world)
        uniform vec4 uCentre;      // xyz: the planet's centre (world), w: its ground radius (m)
        uniform vec4 uAxR;         // the volume's across axis at the camera; w: the reach (m)
        uniform vec4 uAxS;         // ...its along axis; w: the air's extinction at the ground (1/m)
        uniform vec4 uAxU;         // ...up at the camera; w: the scale height (m)
        uniform vec4 uAir;         // x: the least that gets through (1 - FogMax), y: horizon dip, z: the storm's share, w: 1 while the cloud grid is live
        uniform vec4 uLight;       // x: the sky's ambient, y: the sun (before the clouds), z: the sun's weight, w: one over a clear day's light
        uniform vec3 uZenith;
        uniform vec3 uHorizon;
        uniform vec3 uGroundCol;
        uniform vec4 uHaze;        // rgb: the sun's glow colour, w: its strength
        uniform vec3 uHazeDir;     // towards the real sun
        uniform float uCloud;      // the sun through the clouds on average (past the grid, or without one)
        const int AZ = 64, EL = 32, SL = 32, SUB = 2;

        void main()
        {
            ivec2 c = ivec2(gl_GlobalInvocationID.xy);
            if (c.x >= AZ || c.y >= EL)
                return;
            vec2 uv = (vec2(c) + 0.5) / vec2(AZ, EL);
            float az = (uv.x - 0.5) * 6.2831853;
            float s = (uv.y - 0.5) * 2.0;
            float e = sign(s) * s * s;
            float hz = sqrt(max(1.0 - e * e, 0.0));
            vec3 d = uAxU.xyz * e + (uAxR.xyz * cos(az) + uAxS.xyz * sin(az)) * hz;
            // The sky's colour that way (Lighting's FogGradient before its light): the hue the lit air takes.
            float y = (e + uAir.y) / (1.0 + uAir.y);
            vec3 sky = y >= 0.0 ? mix(uHorizon, uZenith, sqrt(min(y, 1.0))) : mix(uHorizon, uGroundCol, smoothstep(0.0, 0.3, -y));
            float glow = uHaze.w * pow(max(dot(d, uHazeDir), 0.0), 6.0) * (1.0 - 0.6 * min(abs(y), 1.0));
            float reach = uAxR.w;
            vec3 add = vec3(0.0);
            float through = 1.0, prevT = 0.0;
            for (int k = 0; k < SL; k++)
            {
                float t1 = (float(k) + 0.5) / float(SL);
                t1 = t1 * t1 * reach;
                float dt = (t1 - prevT) / float(SUB);
                for (int j = 0; j < SUB; j++)
                {
                    float t = prevT + dt * (float(j) + 0.5);
                    vec3 p = uEye + d * t;
                    float h = length(p - uCentre.xyz) - uCentre.w;
                    float beta = uAxS.w * exp(-max(h, -0.5 * uAxU.w) / uAxU.w);
                    float cs = uAir.w > 0.5 ? CloudSun(p) : uCloud;
                    float lit = (uLight.x + uLight.z * uLight.y * cs) * uLight.w;
                    lit = mix(lit, 1.0, uAir.z);
                    vec3 col = mix(sky, uHaze.rgb, clamp(glow * cs, 0.0, 1.0)) * lit;
                    float step = exp(-beta * dt);
                    add += through * (1.0 - step) * col;
                    through *= step;
                }
                prevT = t1;
                float tr = through;
                vec3 ad = add;
                if (tr < uAir.x) // (the fog never fully hides things: FogMax, as the flat fog had it)
                {
                    ad *= (1.0 - uAir.x) / max(1.0 - tr, 1e-4);
                    tr = uAir.x;
                }
                imageStore(uOut, ivec3(c, k), vec4(ad, tr));
            }
        }
        """;

    /// <summary>
    /// This frame's volume, after the light (<see cref="Lighting.LitFog"/>) and the cloud shadow grid, before the world is drawn; off
    /// (the flat fog of step 1) anywhere it doesn't apply.
    /// </summary>
    public static void Frame(Renderer gfx)
    {
        Live = false;
        var map = World.Map;
        var l = Lighting.Current;
        if (ForcedOff || map.Planetoid is not { } pl || l.LitFog.W < 0.5f || !l.SkyFog || gfx.FogRange.Y <= gfx.FogRange.X || !Init())
        {
            if (CloudVolume.AerialFlag)
                CloudVolume.SetHead(Off);
            return;
        }
        var eye = gfx.CameraPosition;
        PlanetRenderer.LocalAxes(pl, eye, out var r, out var up, out var south);
        var reach = gfx.FogRange.Y;
        var minT = 1f - Math.Clamp(l.FogMax, 0f, 0.999f);
        // At the ground a level ray keeps 1 - FogMax at the fog's end, as the flat fog had it.
        var beta = -MathF.Log(minT) / reach;
        var terms = Lighting.LitTerms;

        var p = _cs!.Program;
        p.Use();
        Native.glUniform3f(_lSun, l.SunDir.X, l.SunDir.Y, l.SunDir.Z);
        Native.glUniform3f(_lEye, eye.X, eye.Y, eye.Z);
        Native.glUniform4f(_lCentre, pl.Center.X, pl.Center.Y, pl.Center.Z, pl.Ground);
        Native.glUniform4f(_lAxes0, r.X, r.Y, r.Z, reach);
        Native.glUniform4f(_lAxes1, south.X, south.Y, south.Z, beta);
        Native.glUniform4f(_lAxes2, up.X, up.Y, up.Z, ScaleHeight);
        Native.glUniform4f(_lAir, minT, l.LitFog.Z, terms.StormK, CloudVolume.ShadeLive ? 1f : 0f);
        Native.glUniform4f(_lLight, terms.Amb, terms.Sun, Lighting.FogSunShare, terms.InvRef);
        Native.glUniform3f(_lZenith, l.Zenith.X, l.Zenith.Y, l.Zenith.Z);
        Native.glUniform3f(_lHorizon, l.Horizon.X, l.Horizon.Y, l.Horizon.Z);
        Native.glUniform3f(_lGround, l.Ground.X, l.Ground.Y, l.Ground.Z);
        Native.glUniform4f(_lHaze, l.Haze.X, l.Haze.Y, l.Haze.Z, l.Haze.W);
        Native.glUniform3f(_lHazeDir, l.HazeDir.X, l.HazeDir.Y, l.HazeDir.Z);
        Native.glUniform1f(_lCloud, terms.CloudAvg);
        Native.glBindImageTexture(0, _tex, 0, true, 0, GL_WRITE_ONLY, GL_RGBA16F);
        _cs.Dispatch(Az / 8, El / 8);
        GlCompute.Barrier(GL_TEXTURE_FETCH_BARRIER_BIT);
        Native.glActiveTexture(GL_TEXTURE0 + Unit);
        Native.glBindTexture(GL_TEXTURE_3D, _tex);
        Native.glActiveTexture(GL_TEXTURE0);

        Span<float> h = [r.X, r.Y, r.Z, 1f / reach, south.X, south.Y, south.Z, 1f, up.X, up.Y, up.Z, 0f];
        CloudVolume.SetHead(h);
        Live = true;
    }

    private static bool Init()
    {
        if (_cs != null)
            return true;
        if (_broken)
            return false;
        _cs = GlCompute.Create(Src, "AerialFog");
        if (_cs == null)
        {
            _broken = true;
            Console.WriteLine("[fog] haze volume off: its compute program did not build");
            return false;
        }
        GlTexture t = default;
        Native.glGenTextures(1, &t);
        _tex = t.Id;
        Native.glActiveTexture(GL_TEXTURE0 + Unit);
        Native.glBindTexture(GL_TEXTURE_3D, _tex);
        Native.glTexStorage3D(GL_TEXTURE_3D, 1, GL_RGBA16F, Az, El, Slices);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_S, (int)GL_REPEAT);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        Native.glTexParameteri(GL_TEXTURE_3D, GL_TEXTURE_WRAP_R, (int)GL_CLAMP_TO_EDGE);
        Native.glActiveTexture(GL_TEXTURE0);
        var p = _cs.Program;
        _lSun = Loc(p, "uSunDir\0"u8);
        _lEye = Loc(p, "uEye\0"u8);
        _lCentre = Loc(p, "uCentre\0"u8);
        _lAxes0 = Loc(p, "uAxR\0"u8);
        _lAxes1 = Loc(p, "uAxS\0"u8);
        _lAxes2 = Loc(p, "uAxU\0"u8);
        _lAir = Loc(p, "uAir\0"u8);
        _lLight = Loc(p, "uLight\0"u8);
        _lZenith = Loc(p, "uZenith\0"u8);
        _lHorizon = Loc(p, "uHorizon\0"u8);
        _lGround = Loc(p, "uGroundCol\0"u8);
        _lHaze = Loc(p, "uHaze\0"u8);
        _lHazeDir = Loc(p, "uHazeDir\0"u8);
        _lCloud = Loc(p, "uCloud\0"u8);
        return true;
    }

    private static int Loc(GlProgram p, ReadOnlySpan<byte> name)
    {
        fixed (byte* n = name)
            return Native.glGetUniformLocation(p, n);
    }
}
