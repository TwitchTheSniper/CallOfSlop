using System.Diagnostics;
using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Crew members' faces for the Crew panel (UiCrewMuster.cs; docs/sandbox/crew.md): a head-and-shoulders picture of the very body the game
/// draws for them (BodyModel's look from their name: skin, hair, beard, headwear), lit plainly against a grey card like an ID photo. The
/// panel asks for the names it shows (<see cref="Want"/>); <see cref="Pump"/>, before the world is drawn, renders a few new ones a frame into
/// a texture atlas of <see cref="Slots"/> tiles, the least lately asked-for given up first. Nothing is made while no panel asks.
/// </summary>
public static unsafe class CrewPortraits
{
    public const int Tile = 128, Render = Tile * 2, Columns = 8, Slots = 64, PerFrame = 2;

    private static bool _glReady, _broken;
    private static GlFramebuffer _tileFbo, _atlasFbo;
    private static uint _atlas;
    private static readonly string?[] _name = new string?[Slots];
    private static readonly bool[] _ready = new bool[Slots];
    private static readonly long[] _asked = new long[Slots];
    private static readonly Queue<string> _wanted = new(Slots);
    private static long _frame;
    private static readonly Player _sitter = new() { Id = 7, Team = Game.NoTeam };

    /// <summary>The panel wants <paramref name="name"/>'s face this frame: true with its tile once it is made.</summary>
    public static bool Want(string name, out uint tex, out Vector2 uv0, out Vector2 uv1)
    {
        tex = 0;
        uv0 = uv1 = default;
        if (_broken)
            return false;
        var at = Array.IndexOf(_name, name);
        if (at < 0)
        {
            if (!_wanted.Contains(name) && _wanted.Count < Slots)
                _wanted.Enqueue(name);
            return false;
        }
        _asked[at] = _frame;
        if (!_ready[at] || _atlas == 0)
            return false;
        int x = at % Columns * Tile, y = at / Columns * Tile, h = Slots / Columns * Tile, w = Columns * Tile;
        tex = _atlas;
        uv0 = new Vector2(x / (float)w, (y + Tile) / (float)h); // (GL rows go up: the tile's top is y + Tile)
        uv1 = new Vector2((x + Tile) / (float)w, y / (float)h);
        return true;
    }

    /// <summary>Before the world is drawn: a few wanted faces into the atlas.</summary>
    public static void Pump(Renderer gfx, double now)
    {
        _frame++;
        if (_wanted.Count == 0 || _broken)
            return;
        if (!_glReady && !InitGl())
            return;
        int prevFbo;
        Native.glGetIntegerv(GL_FRAMEBUFFER_BINDING, &prevFbo);
        var vp = stackalloc int[4];
        Native.glGetIntegerv(GL_VIEWPORT, vp);
        try
        {
            SkyRenderer.UseDefaultLight();
            for (var n = 0; n < PerFrame && _wanted.Count > 0; n++)
            {
                var name = _wanted.Dequeue();
                var slot = Array.IndexOf(_name, null);
                if (slot < 0)
                {
                    slot = 0;
                    for (var i = 1; i < Slots; i++)
                        if (_asked[i] < _asked[slot])
                            slot = i;
                }
                (_name[slot], _ready[slot], _asked[slot]) = (name, false, _frame);
                Native.glBindFramebuffer(GL_FRAMEBUFFER, _tileFbo);
                Draw(gfx, name, now);
                Native.glBindFramebuffer(GL_READ_FRAMEBUFFER, _tileFbo);
                Native.glBindFramebuffer(GL_DRAW_FRAMEBUFFER, _atlasFbo);
                int x = slot % Columns * Tile, y = slot / Columns * Tile;
                Native.glBlitFramebuffer(0, 0, Render, Render, x, y, x + Tile, y + Tile, GL_COLOR_BUFFER_BIT, GL_LINEAR);
                _ready[slot] = true;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[crew faces] pictures off: {ex.Message}");
            _broken = true;
        }
        finally
        {
            Native.glBindFramebuffer(GL_FRAMEBUFFER, new GlFramebuffer((uint)prevFbo));
            Native.glViewport(vp[0], vp[1], vp[2], vp[3]);
            gfx.Rebind();
        }
    }

    /// <summary>One face: a grey card, the body from the chest up, square on with a slight turn.</summary>
    private static void Draw(Renderer gfx, string name, double now)
    {
        gfx.SetViewport(0, 0, Render, Render);
        Native.glClearColor(0.46f, 0.48f, 0.5f, 1);
        Native.glClear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);
        gfx.SetCamera(Matrix4x4.Identity, Matrix4x4.CreateOrthographicOffCenter(0, Render, 0, Render, -1, 1));
        gfx.SetDepthTest(false);
        gfx.SetBlend(true);
        for (var i = 0; i < 8; i++)
        {
            var inset = i * Render * 0.05f;
            gfx.Rect(inset, inset * 1.4f, Render - 2 * inset, Render - 2 * inset, new Vector3(0.6f, 0.62f, 0.64f), 0.12f); // (a soft light behind the head)
        }
        gfx.SetBlend(false);
        var p = _sitter;
        p.Name = name;
        p.Look = default;
        p.Alive = true;
        p.Health = World.MaxHealth;
        p.RenderPosition = Vector3.Zero;
        p.RenderYaw = MathF.PI + 0.32f; // (facing the camera, turned a little)
        p.RenderPitch = 0;
        p.RenderStance = Stance.Stand;
        p.RenderVelocity = Vector3.Zero;
        p.RenderGrounded = true;
        p.RenderMantling = false;
        var s = BodyModel.Stances[0];
        var head = new Vector3(0, s.HeadAt.Y + s.TorsoAt.Y, 0);
        var look = head - new Vector3(0, s.HeadSize.Y * 0.9f, 0);
        var eye = look + new Vector3(0, s.HeadSize.Y * 0.4f, -2.2f);
        var view = Matrix4x4.CreateLookAt(eye, look, Vector3.UnitY);
        gfx.ClearDepthBuffer();
        gfx.SetDepthTest(true);
        gfx.SetCamera(view, Matrix4x4.CreatePerspectiveFieldOfView(0.3f, 1, 0.05f, 20f));
        PlayerRender.DrawBust(gfx, p, now);
    }

    private static bool InitGl()
    {
        GlDebug.Error(); // (an error left by earlier drawing is not ours)
        try
        {
            int w = Columns * Tile, h = Slots / Columns * Tile;
            GlFramebuffer tileFbo, atlasFbo;
            Native.glGenFramebuffers(1, &tileFbo);
            Native.glGenFramebuffers(1, &atlasFbo);
            GlTexture tex = default, atlas = default;
            Native.glGenTextures(1, &tex);
            Native.glBindTexture(GL_TEXTURE_2D, tex.Id);
            Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, Render, Render, 0, GL_RGBA, GL_UNSIGNED_BYTE, null);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            Native.glGenTextures(1, &atlas);
            Native.glBindTexture(GL_TEXTURE_2D, atlas.Id);
            Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, w, h, 0, GL_RGBA, GL_UNSIGNED_BYTE, null);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            Native.glBindTexture(GL_TEXTURE_2D, 0);
            GlRenderbuffer depth;
            Native.glGenRenderbuffers(1, &depth);
            Native.glBindRenderbuffer(GL_RENDERBUFFER, depth);
            Native.glRenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH_COMPONENT24, Render, Render);
            Native.glBindRenderbuffer(GL_RENDERBUFFER, new GlRenderbuffer(0));
            int prev;
            Native.glGetIntegerv(GL_FRAMEBUFFER_BINDING, &prev);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, tileFbo);
            Native.glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, tex.Id, 0);
            Native.glFramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, depth);
            var status = (uint)Native.glCheckFramebufferStatus(GL_FRAMEBUFFER);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, atlasFbo);
            Native.glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, atlas.Id, 0);
            var status2 = (uint)Native.glCheckFramebufferStatus(GL_FRAMEBUFFER);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, new GlFramebuffer((uint)prev));
            var err = GlDebug.Error();
            if (tileFbo.Id == 0 || atlasFbo.Id == 0 || tex.Id == 0 || atlas.Id == 0 || depth.Id == 0 || err != 0
                || status != GL_FRAMEBUFFER_COMPLETE || status2 != GL_FRAMEBUFFER_COMPLETE)
                throw new InvalidOperationException($"framebuffers {tileFbo.Id}/{atlasFbo.Id}, status 0x{status:X}/0x{status2:X}, GL error 0x{err:X}");
            (_tileFbo, _atlasFbo, _atlas) = (tileFbo, atlasFbo, atlas.Id);
            _glReady = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[crew faces] pictures off: {ex.Message}");
            _broken = true;
        }
        return _glReady;
    }
}
