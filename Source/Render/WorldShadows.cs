using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// The sun's shadows from a planetoid's own ground, trees and standing rocks (Settings > Video > World shadows; the Tangle look's step 3,
/// 2026-12-01). <see cref="SunShadows"/> only casts from ships and vehicles; this is a second depth map from the key light over a wider square
/// (<see cref="Reach"/> round the camera, a little ahead of it), drawn from the planet's ground pages (<see cref="PlanetRenderer.DrawShadow"/>,
/// their sun-facing faces culled, so a lit slope never shades itself) and its plants' trees, stems, boulders and monoliths
/// (<see cref="FoliageRenderer.DrawPlanetShadow"/>, at rest: crowns cast without their sway). Every scene shader reads it through
/// <c>Lighting.Glsl</c>'s <c>SunShadow</c> (the LitFrame block's uWorldVP, uWorldC, uWorldQ; texture unit <see cref="Unit"/>, compared in
/// hardware), and so does the volumetric fog, which turns it into shafts of sun through the canopy.
/// <para>The map is drawn again only when what it shows changes: its square moves in steps of <see cref="SnapStep"/>, the sun is held while
/// within <see cref="SunHold"/> of the true one, and new ground pages or plant cells redraw it at most every <see cref="StreamFrames"/>
/// frames. A still camera pays nothing but the lookups (4 hardware-compared taps a lit pixel). The cost of a redraw and of the lookups
/// is to be measured with <c>--bench</c> on the Windows PC; Low turns it off.</para>
/// </summary>
public static unsafe class WorldShadows
{
    public const int Unit = 31; // (0-30 are taken: the ship light grid's 25-27, the clouds' 28-30)

    /// <summary>The setting (Video: World shadows Low off, Medium a 2048 map over <see cref="ReachMedium"/>, High 4096 over <see cref="ReachHigh"/>); <see cref="ForcedOff"/>: --no-world-shadows.</summary>
    public static bool On = true, ForcedOff;

    public static int Size = 2048;

    public const float ReachMedium = 200f, ReachHigh = 320f;

    /// <summary>Half the side of the square the map covers round the camera (m).</summary>
    public static float Reach = ReachMedium;

    /// <summary>The light's depth either side of the square's centre (m): a low sun reaches a ridge kilometres off along its column.</summary>
    public const float Depth = 2400f;

    /// <summary>The square moves in steps of about this many metres; the sun is held while within this of the true one (a cosine: about 0.15 degrees).</summary>
    public const float SnapStep = 16f, SunHold = 0.9999966f;

    /// <summary>New ground pages or plant cells redraw the map at most this often (frames): streaming while you fly costs a redraw now and then, not every frame.</summary>
    public const int StreamFrames = 8;

    /// <summary>True while the map holds this frame's shadows (the LitFrame block turns them on).</summary>
    public static bool Live { get; private set; }

    /// <summary>World less <see cref="Centre"/> to the map's u, v and stored depth.</summary>
    public static Matrix4x4 Lookup { get; private set; } = Matrix4x4.Identity;

    public static Vector3 Centre { get; private set; }

    /// <summary>Times the map was drawn, and the ground instances and plants in the last draw (F9, checks).</summary>
    public static int Drawn, LastGround, LastPlants;

    public static float TexelUv => 1f / Size;

    public static float DepthSign => RenderCaps.ReversedDepth ? -1f : 1f;

    /// <summary>The depth bias in stored units (about 15 cm) and the normal offset in metres (about two texels).</summary>
    public static float DepthBias => 0.15f / (Depth * 2f);

    public static float NormalOffset => 2f * Reach * 2f / Size;

    private static bool _ready, _broken;
    private static int _size;
    private static GlFramebuffer _fbo;
    private static uint _tex;
    private static long _key;
    private static int _version = -1, _frame, _drawnFrame;
    private static Vector3 _keySun;

    /// <summary>Forget the map (a new world, a planet changed): the next frame draws it again.</summary>
    public static void Forget() => _key = 0;

    public static void EndWorld() => Live = false;

    /// <summary>
    /// The frame's map for <paramref name="map"/>'s planetoid seen from <paramref name="cam"/> (looking along <paramref name="fwd"/>). Call
    /// after the camera is set and before the world is drawn; leaves the main target bound with its viewport.
    /// </summary>
    public static void Render(Renderer gfx, Map map, TerrainRenderer terrain, FoliageRenderer foliage, Vector3 cam, Vector3 fwd)
    {
        Live = false;
        _frame++;
        var l = Lighting.Current;
        if (!On || ForcedOff || _broken || map.Planetoid is not { } pl || SpaceSky.Away || CameraFeeds.InPass || l.SunColor.LengthSquared() < 1e-6f)
            return;
        var sun = l.SunDir;
        if (sun.LengthSquared() < 1e-6f)
            return;
        sun = Vector3.Normalize(sun);
        var upHere = Vector3.Normalize(cam - pl.Center);
        if (Vector3.Dot(sun, upHere) < -0.05f) // (the sun under the ground here: night, nothing to cast)
            return;
        var alt = Vector3.Distance(cam, pl.Center) - pl.Ground - pl.MaxHeight;
        if (alt > Reach * 4f) // (high above the summits: the shadows are a few pixels)
            return;
        if (!Init())
            return;
        if (_key != 0 && Vector3.Dot(sun, _keySun) > SunHold)
            sun = _keySun;
        // The light's frame: its square across the sun, centred a little ahead of the camera along the ground, snapped to steps so the map
        // stays right for a while (and whole texels, so it doesn't shimmer when it does move).
        var up = MathF.Abs(sun.Y) > 0.98f ? Vector3.UnitZ : Vector3.UnitY;
        var right = Vector3.Normalize(Vector3.Cross(up, sun));
        var lup = Vector3.Cross(sun, right);
        var flat = fwd - upHere * Vector3.Dot(fwd, upHere);
        var ahead = cam + (flat.LengthSquared() > 1e-4f ? Vector3.Normalize(flat) * (Reach * 0.35f) : Vector3.Zero);
        var texel = Reach * 2f / Size;
        var step = texel * MathF.Max(1f, MathF.Round(SnapStep / texel));
        double cr = Math.Round(Vector3.Dot(ahead, right) / (double)step) * step, cu = Math.Round(Vector3.Dot(ahead, lup) / (double)step) * step, cs = Math.Round(Vector3.Dot(ahead, sun) / (double)SnapStep) * SnapStep;
        var centre = new Vector3((float)(right.X * cr + lup.X * cu + sun.X * cs), (float)(right.Y * cr + lup.Y * cu + sun.Y * cs), (float)(right.Z * cr + lup.Z * cu + sun.Z * cs));

        var version = (terrain.PlanetShadowVersion * 7919 + foliage.PlanetShadowVersion) * 31 + pl.DugVersion; // (dug ground changes the ground's shape too)
        var key = Mix(Mix(Mix(Mix(Mix((long)pl.GetHashCode(), BitConverter.SingleToInt32Bits(centre.X)), BitConverter.SingleToInt32Bits(centre.Y)), BitConverter.SingleToInt32Bits(centre.Z)),
            BitConverter.SingleToInt32Bits(sun.X) ^ (long)BitConverter.SingleToInt32Bits(sun.Y) << 20 ^ (long)BitConverter.SingleToInt32Bits(sun.Z) << 40), _size) | 1;
        var stale = key != _key || version != _version && _frame - _drawnFrame >= StreamFrames;
        if (stale)
        {
            var view = Matrix4x4.CreateLookAt(sun * Depth, Vector3.Zero, up);
            var ortho = Matrix4x4.CreateOrthographicOffCenter(-Reach, Reach, -Reach, Reach, 0f, Depth * 2f);
            var toClip = Matrix4x4.Identity;
            var toMap = Matrix4x4.Identity;
            (toMap.M11, toMap.M41, toMap.M22, toMap.M42) = (0.5f, 0.5f, 0.5f, 0.5f);
            if (RenderCaps.ReversedDepth)
                (toClip.M33, toClip.M43, toMap.M33, toMap.M43) = (-1f, 1f, -1f, 1f);
            else
                (toClip.M33, toClip.M43) = (2f, -1f);
            var lightClip = Matrix4x4.CreateTranslation(-centre) * view * ortho * toClip; // (world points: the ground and plant shaders take world positions)
            Lookup = view * ortho * toMap;
            Centre = centre;
            var column = new ShadowColumn(centre, right, lup, sun, Reach, Depth);

            var vp = stackalloc int[4];
            Native.glGetIntegerv(GL_VIEWPORT, vp);
            var blend = Native.glIsEnabled((GlEnum)(uint)GlCapability.Blend);
            var cull = Native.glIsEnabled((GlEnum)(uint)GlCapability.CullFace);
            var scissor = Native.glIsEnabled((GlEnum)(uint)GlCapability.ScissorTest);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, _fbo);
            Native.glViewport(0, 0, Size, Size);
            Native.glColorMask(false, false, false, false);
            Native.glDepthMask(true);
            Native.glEnable(GlCapability.DepthTest);
            Native.glDisable(GlCapability.Blend);
            Native.glDisable(GlCapability.ScissorTest);
            Native.glClear(GL_DEPTH_BUFFER_BIT); // (the game's clear depth: the far end either way)
            // The ground with its sun-facing faces culled: what's left is the far side of each hill, which shades what lies behind it
            // but never the lit slope itself (no acne at the low pole sun).
            Native.glEnable(GlCapability.CullFace);
            Native.glCullFace(GlFace.Front);
            LastGround = terrain.DrawPlanetShadow(lightClip, cam, in column);
            Native.glCullFace(GlFace.Back);
            Native.glDisable(GlCapability.CullFace);
            LastPlants = foliage.DrawPlanetShadow(pl, lightClip, cam, in column);
            Native.glColorMask(true, true, true, true);
            if (blend)
                Native.glEnable(GlCapability.Blend);
            if (cull)
                Native.glEnable(GlCapability.CullFace);
            if (scissor)
                Native.glEnable(GlCapability.ScissorTest);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, Renderer.MainFbo);
            Native.glViewport(vp[0], vp[1], vp[2], vp[3]);
            (_key, _keySun, _version, _drawnFrame) = (key, sun, version, _frame);
            Drawn++;
            gfx.Rebind(); // (the box renderer's program and arrays: its unbatched draws trust them)
        }
        Native.glActiveTexture(GL_TEXTURE0 + Unit);
        Native.glBindTexture(GL_TEXTURE_2D, _tex);
        Native.glActiveTexture(GL_TEXTURE0);
        Live = true;
    }

    private static long Mix(long h, long v) => (h ^ v) * 0x100000001B3L + (h >> 29);

    private static bool Init()
    {
        if (_broken)
            return false;
        if (_ready && _size == Size)
            return true;
        try
        {
            if (!_ready)
            {
                GlFramebuffer fb;
                Native.glGenFramebuffers(1, &fb);
                _fbo = fb;
            }
            if (_tex != 0)
            {
                var old = new GlTexture(_tex);
                Native.glDeleteTextures(1, &old);
            }
            GlTexture tex = default;
            Native.glGenTextures(1, &tex);
            _tex = tex.Id;
            Native.glActiveTexture(GL_TEXTURE0 + Unit);
            Native.glBindTexture(GL_TEXTURE_2D, _tex);
            Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_DEPTH_COMPONENT32F, Size, Size, 0, GL_DEPTH_COMPONENT, GL_FLOAT, null);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_COMPARE_MODE, (int)GL_COMPARE_REF_TO_TEXTURE);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_COMPARE_FUNC, (int)(RenderCaps.ReversedDepth ? GL_GEQUAL : GL_LEQUAL));
            Native.glActiveTexture(GL_TEXTURE0);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, _fbo);
            Native.glFramebufferTexture2D(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_TEXTURE_2D, _tex, 0);
            var status = Native.glCheckFramebufferStatus(GL_FRAMEBUFFER);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, Renderer.MainFbo);
            if (status != GL_FRAMEBUFFER_COMPLETE)
            {
                Console.WriteLine($"[shadows] world shadows off: the depth map's framebuffer is incomplete (0x{status:x})");
                _broken = true;
                return false;
            }
            _ready = true;
            _size = Size;
            _key = 0;
            Console.WriteLine($"[shadows] world shadows ready: {Size} x {Size}, {Reach * 2:0} m square, texture unit {Unit}");
        }
        catch (Exception ex)
        {
            _broken = true;
            _ready = false;
            Console.WriteLine($"[shadows] world shadows off: {ex.Message}");
        }
        return _ready;
    }
}

/// <summary>The light's column a shadow map covers: a square <see cref="Reach"/> either side of its centre across the sun, <see cref="Depth"/> along it either way.</summary>
public readonly struct ShadowColumn(Vector3 centre, Vector3 right, Vector3 up, Vector3 sun, float reach, float depth)
{
    public readonly Vector3 Centre = centre, Right = right, Up = up, Sun = sun;
    public readonly float Reach = reach, Depth = depth;

    /// <summary>Could anything in the box fall in the column?</summary>
    public bool Touches(Vector3 min, Vector3 max)
    {
        var c = (min + max) * 0.5f - Centre;
        var e = (max - min) * 0.5f;
        return MathF.Abs(Vector3.Dot(c, Right)) <= Reach + Spread(e, Right)
            && MathF.Abs(Vector3.Dot(c, Up)) <= Reach + Spread(e, Up)
            && MathF.Abs(Vector3.Dot(c, Sun)) <= Depth + Spread(e, Sun);
    }

    private static float Spread(Vector3 e, Vector3 a) => e.X * MathF.Abs(a.X) + e.Y * MathF.Abs(a.Y) + e.Z * MathF.Abs(a.Z);
}
