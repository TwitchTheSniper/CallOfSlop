using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Inventory pictures and short text drawn in the world (docs/sandbox/constructs/storage-and-cargo.md, "Labels and level marks"): a
/// store's label shows the inventory atlas tile of what it holds (<see cref="SandboxTiles"/>, the backpack strip's pictures) and a
/// count; a crate's face shows a kind's picture. Anything may queue quads between <see cref="Begin"/> and <see cref="Flush"/>, in the
/// render origin's frame (as <see cref="ConstructRender.Draw"/>'s body matrices are), with <c>right</c> and <c>up</c> as half
/// extents. The plate behind a label is the caller's own lit box; these quads are unlit, so a label reads in any light.
/// <para>
/// Cost. Every queued quad of a frame goes into one stream buffer: the text and plain swatches in one draw, then one draw per atlas
/// page the pictures come from (a wall of 200 shelf labels is a handful of draws, not 200). A picture not drawn into the atlas yet is
/// asked for (<see cref="SandboxTiles.Prefer"/>, <see cref="SandboxTiles.WantFew"/>: only the tiles on show are made, not the whole
/// atlas) and a swatch in the part's colour stands in meanwhile. The arrays grow to the most quads shown, then stay: nothing
/// allocates in a steady frame. Past <see cref="MaxQuads"/> a frame the rest wait (counted in <see cref="LastDropped"/>).
/// </para>
/// </summary>
public static unsafe class WorldTiles
{
    public const int MaxQuads = 16384;
    private const int VertFloats = 8; // xyz, uv, rgb
    private const int MaxPages = 64; // distinct picture textures a frame (the catalogue's pages and the made parts')

    /// <summary>Queued quads last frame (text and swatches, pictures), draws made and quads left out for the cap (the F9 window, checks).</summary>
    public static int LastQuads, LastPictures, LastDraws, LastDropped;

    /// <summary>True between <see cref="Begin"/> and <see cref="Flush"/> in a pass that draws them (not a camera feed's, a recorder's or a shadow's).</summary>
    public static bool Open { get; private set; }

    private struct Quad
    {
        public Vector3 Centre, Right, Up, Colour;
        public Vector2 Uv0, Uv1;
        public uint Texture; // 0: text or a swatch (the font pass); else a picture's page
    }

    private static Quad[] _quads = new Quad[256];
    private static int _count, _pictures;
    private static float[] _verts = new float[256 * 6 * VertFloats];
    private static readonly uint[] _pages = new uint[MaxPages];
    private static bool _ready, _broken;
    private static GlProgram _program;
    private static GlVertexArray _vao;
    private static GlBuffer _vbo;
    private static uint _font;
    private static int _locViewProj, _locMode, _bufferBytes;

    private const string VertexSrc = """
        #version 460 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec2 aUv;
        layout(location = 2) in vec3 aColour;
        uniform mat4 uViewProj;
        out vec2 vUv;
        out vec3 vColour;
        void main()
        {
            vUv = aUv;
            vColour = aColour;
            gl_Position = uViewProj * vec4(aPos, 1.0);
        }
        """;

    // Mode 0: text from the panels' signed distance font, or a plain swatch (u below 0). Mode 1: an atlas page's picture, its
    // clear backdrop cut away (the tiles are drawn on a clear background and blitted down, so an edge's colour is premultiplied).
    // No blending: an edge is a cut at half, so the quads need no sorting and write depth like the boxes round them; alpha 1 as any
    // opaque shader (the back buffer's alpha is the bloom mark: a label isn't a light).
    private const string FragmentSrc = """
        #version 460 core
        in vec2 vUv;
        in vec3 vColour;
        uniform sampler2D uTex;
        uniform int uMode;
        out vec4 FragColor;
        void main()
        {
            if (uMode == 1)
            {
                vec4 t = texture(uTex, vUv);
                if (t.a < 0.45)
                    discard;
                FragColor = vec4(t.rgb / t.a * vColour, 1.0);
                return;
            }
            if (vUv.x < 0.0)
            {
                FragColor = vec4(vColour, 1.0);
                return;
            }
            vec2 texels = vUv * vec2(textureSize(uTex, 0));
            float w = clamp(0.083 * max(length(dFdx(texels)), length(dFdy(texels))), 0.01, 0.3);
            if (smoothstep(0.5 - w, 0.5 + w, texture(uTex, vUv).r) < 0.5)
                discard;
            FragColor = vec4(vColour, 1.0);
        }
        """;

    /// <summary>Starts a frame's quads. Nothing is queued in a pass that won't flush them (a camera feed's, a recorder's).</summary>
    public static void Begin(Renderer gfx)
    {
        _count = _pictures = 0;
        LastDropped = 0;
        Open = !CameraFeeds.InPass && gfx.Recorder == null && !_broken;
    }

    private static ref Quad Next(out bool ok)
    {
        if (_count >= MaxQuads)
        {
            LastDropped++;
            ok = false;
            return ref _quads[0];
        }
        if (_count == _quads.Length)
            Array.Resize(ref _quads, Math.Min(MaxQuads, _quads.Length * 2)); // (grows to the most shown, then stays)
        ok = true;
        return ref _quads[_count++];
    }

    /// <summary>A plain coloured quad (a stand-in swatch, a bar). <paramref name="right"/> and <paramref name="up"/> are half extents.</summary>
    public static void QueueSolid(Vector3 centre, Vector3 right, Vector3 up, Vector3 colour)
    {
        if (!Open)
            return;
        ref var q = ref Next(out var ok);
        if (!ok)
            return;
        q = new Quad { Centre = centre, Right = right, Up = up, Colour = colour, Uv0 = new Vector2(-1, 0), Uv1 = new Vector2(-1, 0) };
    }

    /// <summary>
    /// An atlas slot's picture (<see cref="SandboxTiles.SlotOf"/>, a resource's or a blueprint's too). False while it isn't drawn yet:
    /// it is asked for, and <paramref name="swatch"/> fills the quad's middle meanwhile.
    /// </summary>
    public static bool QueueSlot(int slot, Vector3 centre, Vector3 right, Vector3 up, Vector3 swatch, float shade = 1f)
    {
        if (!Open)
            return false;
        if (SandboxTiles.TryGet(slot, out var tex, out var uv0, out var uv1))
            return Picture(tex, uv0, uv1, centre, right, up, shade);
        SandboxTiles.Prefer(slot);
        SandboxTiles.WantFew();
        QueueSolid(centre, right * 0.55f, up * 0.55f, swatch * shade);
        return false;
    }

    /// <summary>Any part's picture by id: a catalogue part's atlas tile or a made part's pooled one (<see cref="SandboxTiles.TryGetPart"/>). False while it waits (a swatch in its colour stands in).</summary>
    public static bool QueuePart(ushort id, Vector3 centre, Vector3 right, Vector3 up, float shade = 1f)
    {
        if (!Open || ConstructParts.Get(id) is not { } d)
            return false;
        if (SandboxTiles.TryGetPart(id, out var tex, out var uv0, out var uv1))
            return Picture(tex, uv0, uv1, centre, right, up, shade);
        if (!Extrusion.IsRuntimeId(id))
        {
            SandboxTiles.Prefer(SandboxTiles.SlotOf(SandboxTiles.Kind.Part, id));
            SandboxTiles.WantFew();
        }
        QueueSolid(centre, right * 0.55f, up * 0.55f, (d.Boxes.Length > 0 ? d.Boxes[0].Color : new Vector3(0.5f)) * shade);
        return false;
    }

    private static bool Picture(uint tex, Vector2 uv0, Vector2 uv1, Vector3 centre, Vector3 right, Vector3 up, float shade)
    {
        ref var q = ref Next(out var ok);
        if (!ok)
            return false;
        // (the atlas's UVs are ImGui's, v from the top: uv0 the top left; a quad's Uv0 is its -right -up corner)
        q = new Quad { Centre = centre, Right = right, Up = up, Colour = new Vector3(shade), Uv0 = new Vector2(uv0.X, uv1.Y), Uv1 = new Vector2(uv1.X, uv0.Y), Texture = tex };
        _pictures++;
        return true;
    }

    /// <summary>The width a line of text takes at a glyph height (metres): monospaced, as <see cref="QueueText"/> lays it.</summary>
    public static float TextWidth(int chars, float height) => chars * height * GlyphAspect;

    private const float GlyphAspect = 0.75f; // a glyph's width to its height (the panels' 6 x 8 cell)

    /// <summary>
    /// A line of ASCII text, its left edge's middle at <paramref name="left"/>, running along <paramref name="right"/> (a unit vector) with
    /// <paramref name="up"/> (a unit vector) up the glyphs, <paramref name="height"/> metres tall. Returns its width.
    /// </summary>
    public static float QueueText(ReadOnlySpan<char> text, Vector3 left, Vector3 right, Vector3 up, float height, Vector3 colour)
    {
        if (!Open)
            return 0;
        var w = height * GlyphAspect;
        var u = 1f / PanelFontData.Columns;
        var v = 1f / PanelFontData.Rows;
        var mx = w * PanelFontData.Margin / PanelFontData.BoxW;
        var my = height * PanelFontData.Margin / PanelFontData.BoxH;
        var hr = right * (w * 0.5f + mx);
        var hu = up * (height * 0.5f + my);
        for (var k = 0; k < text.Length; k++)
        {
            var g = text[k] - 32;
            if (g <= 0 || g >= PanelFontData.Columns * PanelFontData.Rows)
                continue; // (a space, or not ASCII)
            ref var q = ref Next(out var ok);
            if (!ok)
                break;
            int col = g % PanelFontData.Columns, row = g / PanelFontData.Columns;
            q = new Quad { Centre = left + right * (w * (k + 0.5f)), Right = hr, Up = hu, Colour = colour, Uv0 = new Vector2(col * u, (row + 1) * v), Uv1 = new Vector2((col + 1) * u, row * v) };
        }
        return w * text.Length;
    }

    /// <summary>Writes a count the way labels show it ("x7", "x1250", "x12k", "x3.4M") into <paramref name="to"/>: its length. Allocates nothing.</summary>
    public static int CountText(Span<char> to, int count, char lead = 'x')
    {
        var n = 0;
        to[n++] = lead;
        if (count < 10_000)
            return n + Digits(to[n..], count);
        if (count < 1_000_000)
        {
            n += Digits(to[n..], count / 1000);
            to[n++] = 'k';
            return n;
        }
        var tenths = count / 100_000;
        n += Digits(to[n..], tenths / 10);
        if (tenths < 100)
        {
            to[n++] = '.';
            to[n++] = (char)('0' + tenths % 10);
        }
        to[n++] = 'M';
        return n;
    }

    private static int Digits(Span<char> to, int value)
    {
        value = Math.Max(0, value);
        var len = 1;
        for (var v = value; v >= 10; v /= 10)
            len++;
        if (len > to.Length)
            len = to.Length;
        for (var k = len - 1; k >= 0; k--)
        {
            to[k] = (char)('0' + value % 10);
            value /= 10;
        }
        return len;
    }

    /// <summary>Draws what was queued: one draw for text and swatches, one per picture page; the renderer's own state is back afterwards.</summary>
    public static void Flush(Renderer gfx)
    {
        var open = Open;
        Open = false;
        LastQuads = _count;
        LastPictures = _pictures;
        LastDraws = 0;
        if (!open || _count == 0 || gfx.Recorder != null)
            return;
        if (!_ready && !Init())
            return;
        // The pages the pictures come from (a few), then the vertices: text and swatches first, each page's pictures after.
        var pages = 0;
        for (var k = 0; k < _count && _pictures > 0; k++)
        {
            var t = _quads[k].Texture;
            if (t == 0)
                continue;
            var known = false;
            for (var p = 0; p < pages && !known; p++)
                known = _pages[p] == t;
            if (!known && pages < MaxPages)
                _pages[pages++] = t;
        }
        var need = _count * 6 * VertFloats;
        if (need > _verts.Length)
            Array.Resize(ref _verts, need * 3 / 2);
        Span<int> starts = stackalloc int[MaxPages + 2];
        var o = 0;
        starts[0] = 0;
        for (var p = -1; p < pages; p++)
        {
            var want = p < 0 ? 0u : _pages[p];
            for (var k = 0; k < _count; k++)
                if (_quads[k].Texture == want)
                    Emit(ref o, in _quads[k]);
            starts[p + 2] = o / VertFloats;
        }
        _program.Use();
        var vp = gfx.ViewProjRelative;
        Native.glUniformMatrix4fv(_locViewProj, 1, false, &vp.M11);
        _vao.Bind();
        Native.glBindBuffer(GL_ARRAY_BUFFER, _vbo);
        var bytes = o * sizeof(float);
        if (bytes > _bufferBytes)
            _bufferBytes = bytes * 2;
        Native.glBufferData(GL_ARRAY_BUFFER, _bufferBytes, null, GL_STREAM_DRAW); // orphan: no stall on the last copy
        fixed (float* p = _verts)
            Native.glBufferSubData(GL_ARRAY_BUFFER, 0, bytes, p);
        Native.glActiveTexture(GL_TEXTURE0);
        for (var p = -1; p < pages; p++)
        {
            int from = starts[p + 1], to = starts[p + 2];
            if (to <= from)
                continue;
            Native.glUniform1i(_locMode, p < 0 ? 0 : 1);
            Native.glBindTexture(GL_TEXTURE_2D, p < 0 ? _font : _pages[p]);
            Native.glDrawArrays(GL_TRIANGLES, from, to - from);
            PerfCounters.Draw(to - from);
            LastDraws++;
        }
        Native.glBindTexture(GL_TEXTURE_2D, 0);
        gfx.Rebind();
    }

    private static void Emit(ref int o, in Quad q)
    {
        var v = _verts;
        Vector3 a = q.Centre - q.Right - q.Up, b = q.Centre + q.Right - q.Up, c = q.Centre + q.Right + q.Up, d = q.Centre - q.Right + q.Up;
        Vert(v, ref o, a, q.Uv0.X, q.Uv0.Y, q.Colour);
        Vert(v, ref o, b, q.Uv1.X, q.Uv0.Y, q.Colour);
        Vert(v, ref o, c, q.Uv1.X, q.Uv1.Y, q.Colour);
        Vert(v, ref o, a, q.Uv0.X, q.Uv0.Y, q.Colour);
        Vert(v, ref o, c, q.Uv1.X, q.Uv1.Y, q.Colour);
        Vert(v, ref o, d, q.Uv0.X, q.Uv1.Y, q.Colour);
    }

    private static void Vert(float[] v, ref int o, Vector3 p, float u, float w, Vector3 c)
    {
        v[o] = p.X; v[o + 1] = p.Y; v[o + 2] = p.Z;
        v[o + 3] = u; v[o + 4] = w;
        v[o + 5] = c.X; v[o + 6] = c.Y; v[o + 7] = c.Z;
        o += VertFloats;
    }

    private static bool Init()
    {
        try
        {
            using var vs = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(VertexSrc)).Compile();
            using var fs = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(FragmentSrc)).Compile();
            var program = CreateProgram();
            Native.glAttachShader(program, vs);
            Native.glAttachShader(program, fs);
            Native.glLinkProgram(program);
            int linked;
            Native.glGetProgramiv(program, GL_LINK_STATUS, &linked);
            if (linked == 0)
                throw new InvalidOperationException("world tiles shader link failed");
            GlDebug.Label(GL_PROGRAM, program.Id, "WorldTiles");
            _program = program;
            program.Use();
            fixed (byte* n = "uViewProj\0"u8)
                _locViewProj = Native.glGetUniformLocation(program, n);
            fixed (byte* n = "uMode\0"u8)
                _locMode = Native.glGetUniformLocation(program, n);
            fixed (byte* n = "uTex\0"u8)
                Native.glUniform1i(Native.glGetUniformLocation(program, n), 0);
            GlVertexArray vao = default;
            Native.glGenVertexArrays(1, &vao);
            _vao = vao;
            GlBuffer vbo = default;
            Native.glGenBuffers(1, &vbo);
            _vbo = vbo;
            _vao.Bind();
            Native.glBindBuffer(GL_ARRAY_BUFFER, _vbo);
            var stride = VertFloats * sizeof(float);
            Native.glEnableVertexAttribArray(0);
            Native.glEnableVertexAttribArray(1);
            Native.glEnableVertexAttribArray(2);
            Native.glVertexAttribPointer(0, 3, GL_FLOAT, false, stride, (void*)0);
            Native.glVertexAttribPointer(1, 2, GL_FLOAT, false, stride, (void*)(3 * sizeof(float)));
            Native.glVertexAttribPointer(2, 3, GL_FLOAT, false, stride, (void*)(5 * sizeof(float)));
            // The panels' font, a texture of our own (PanelRender keeps its on a unit of its own; this one binds on unit 0 per draw).
            var atlas = PanelRender.Atlas(out var w, out var h);
            GlTexture t = default;
            Native.glGenTextures(1, &t);
            Native.glActiveTexture(GL_TEXTURE0);
            Native.glBindTexture(GL_TEXTURE_2D, t.Id);
            Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 1);
            fixed (byte* p = atlas)
                Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_R8, w, h, 0, GL_RED, GL_UNSIGNED_BYTE, p);
            Native.glPixelStorei(GL_UNPACK_ALIGNMENT, 4);
            Native.glGenerateMipmap(GL_TEXTURE_2D);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR_MIPMAP_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            Native.glBindTexture(GL_TEXTURE_2D, 0);
            _font = t.Id;
            _ready = true;
            return true;
        }
        catch (Exception e)
        {
            _broken = true;
            Console.WriteLine($"[labels] off: {e.Message}");
            return false;
        }
    }
}
