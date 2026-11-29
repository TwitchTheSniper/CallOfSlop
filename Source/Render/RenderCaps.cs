using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// What the OpenGL context can do (docs/render/OPENGL46.md). The game needs an OpenGL 4.6 core context: the window asks
/// for one and <see cref="Detect"/> refuses to go on, with a message naming what is missing, when the driver can't give
/// one or lacks an entry point the renderers use. There is no other tier (the 4.1 fallback and the Mac build went on
/// 2026-11-29), so compute, storage buffers, buffer storage, multi-draw indirect, DSA and KHR_debug are always there.
///
/// Shaders: every source starts with <c>#version 460 core</c> and goes through <see cref="Glsl"/> before compiling,
/// which adds the context's defines after that line (<c>REVZ</c>: reversed depth).
///
/// Experiments (<see cref="PersistentBuffers"/>) have a default and <c>--gl-on=NAME[,NAME]</c> /
/// <c>--gl-no=NAME[,NAME]</c> flip them for an A/B (the bench, <c>--gl-bench</c>, does that itself).
/// </summary>
public static unsafe class RenderCaps
{
    /// <summary>The first line of every shader source in the game.</summary>
    public const string SourceVersion = "#version 460 core";

    /// <summary>A 4.6 context was made and checked (false headless: nothing here may touch GL then).</summary>
    public static bool Ready { get; private set; }

    /// <summary>The context version the driver reports.</summary>
    public static int Major { get; private set; }

    public static int Minor { get; private set; }

    /// <summary>GL_RENDERER / GL_VERSION, for logs.</summary>
    public static string Renderer { get; private set; } = "";

    public static string Version { get; private set; } = "";

    /// <summary>
    /// Experiment: per-frame instance data written straight into a persistently mapped, triple-buffered ring (fenced)
    /// instead of glBufferData orphaning + glBufferSubData (the box batch: horde bodies, players, guns). Off by
    /// default: measured within noise on llvmpipe (docs/render/OPENGL46.md "Measurements"); <c>--gl-on=persistent</c>.
    /// </summary>
    public static bool PersistentBuffers => Active("persistent");

    /// <summary>
    /// Reversed depth (docs/render/DEPTH.md): glClipControl's 0-to-1 depth (4.5 core), a projection that puts the near
    /// plane at 1 and the far plane at 0, GEQUAL depth tests, depth cleared to 0, and the world drawn into a 32-bit float
    /// depth buffer (<see cref="CallOfSlop.Renderer.BeginScene"/>). A float's precision then follows the perspective's,
    /// so faces 2 mm apart stay apart at a kilometre where the 24-bit buffer lost them past 100 m (a capital ship's hull
    /// plates z-fought seen from above). Fixed when the context is made (shaders take <c>REVZ</c>); <c>--gl-no=revz</c> turns it off.
    /// </summary>
    public static bool ReversedDepth { get; private set; }

    /// <summary>The near and far depth a shader writes straight into gl_Position.z (the sky, the snow's far quad): 1 / 0 reversed.</summary>
    public static float FarDepth => ReversedDepth ? 0f : 1f;

    /// <summary>The experiments <c>--gl-on=</c> / <c>--gl-no=</c> can name (and the bench toggles), with their defaults.</summary>
    public static readonly (string Name, bool Default)[] Experiments = { ("persistent", false) };

    private static readonly Dictionary<string, bool> Forced = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Is experiment <paramref name="name"/> on: its default, unless <c>--gl-on=</c>, <c>--gl-no=</c> or the bench said otherwise.</summary>
    public static bool Active(string name)
    {
        if (Forced.TryGetValue(name, out var on))
            return on;
        foreach (var (n, d) in Experiments)
            if (n.Equals(name, StringComparison.OrdinalIgnoreCase))
                return d;
        return false;
    }

    /// <summary>Turns an experiment on or off (the bench's A/B; renderers read the flag every frame), or back to its default with null.</summary>
    public static void Force(string name, bool? on)
    {
        if (on is { } v)
            Forced[name] = v;
        else
            Forced.Remove(name);
    }

    /// <summary>Reads <c>--gl-on=a,b</c> and <c>--gl-no=a,b</c>.</summary>
    public static void ReadArgs(string[] args)
    {
        foreach (var a in args)
        {
            if (a.StartsWith("--gl-no=", StringComparison.OrdinalIgnoreCase))
                foreach (var n in a["--gl-no=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    Force(n, false);
            else if (a.StartsWith("--gl-on=", StringComparison.OrdinalIgnoreCase))
                foreach (var n in a["--gl-on=".Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    Force(n, true);
        }
    }

    /// <summary>
    /// Reads the made context (call once, after the GL functions are loaded) and throws, with a message for the player,
    /// when it is not 4.6 or an entry point or limit the renderers rely on is missing.
    /// </summary>
    public static void Detect()
    {
        int major = 0, minor = 0;
        if (Native.glGetIntegerv != null)
        {
            Native.glGetIntegerv(GL_MAJOR_VERSION, &major);
            Native.glGetIntegerv(GL_MINOR_VERSION, &minor);
        }
        Major = major;
        Minor = minor;
        Renderer = Str(GL_RENDERER);
        Version = Str(GL_VERSION);
        var missing = new List<string>();
        if (major * 10 + minor < 46)
            missing.Add($"the driver gave OpenGL {major}.{minor}");
        void Need(bool loaded, string name)
        {
            if (!loaded)
                missing.Add(name);
        }
        Need(Native.glDebugMessageCallback != null && Native.glDebugMessageControl != null && Native.glObjectLabel != null, "KHR_debug");
        Need(Native.glBufferStorage != null && Native.glMapBufferRange != null && Native.glFenceSync != null && Native.glClientWaitSync != null
             && Native.glDeleteSync != null, "buffer storage");
        Need(Native.glMultiDrawElementsIndirect != null, "multi-draw indirect");
        Need(Native.glDispatchCompute != null && Native.glBindBufferBase != null, "compute");
        Need(Native.glCreateBuffers != null && Native.glNamedBufferSubData != null && Native.glNamedBufferStorage != null
             && Native.glMapNamedBufferRange != null && Native.glUnmapNamedBuffer != null, "direct state access");
        Need(Native.glMemoryBarrier != null && Native.glDrawArraysInstancedBaseInstance != null, "memory barriers and base instance");
        Need(Native.glClipControl != null, "clip control");
        if (missing.Count == 0)
        {
            int blocks = 0;
            Native.glGetIntegerv(GL_MAX_VERTEX_SHADER_STORAGE_BLOCKS, &blocks);
            if (blocks < 2)
                missing.Add($"storage buffers in vertex shaders ({blocks})");
        }
        if (missing.Count > 0)
            throw new NotSupportedException($"Call of Slop needs OpenGL 4.6. This graphics driver ({Renderer}, {Version}) lacks: {string.Join(", ", missing)}. "
                                            + "Update the graphics driver; a GPU from 2012 or later (NVIDIA, AMD) or 2015 or later (Intel) has it.");
        Ready = true;
        ReversedDepth = !(Forced.TryGetValue("revz", out var revz) && !revz); // (not an experiment the bench flips: shaders are built for it)
        float max = 1f;
        Native.glGetFloatv(GlMaxTextureMaxAnisotropy, &max);
        MaxAnisotropy = max >= 1f ? max : 1f;
        Console.WriteLine("[gl] " + Describe());
    }

    /// <summary>The most anisotropic filtering a texture may ask for (1: none, or no context).</summary>
    public static float MaxAnisotropy { get; private set; } = 1f;

    private const uint GlMaxTextureMaxAnisotropy = 0x84FF;

    /// <summary>Asks the bound texture on <paramref name="target"/> for anisotropic filtering, up to <paramref name="want"/> and what the driver allows.</summary>
    public static void Anisotropy(uint target, float want)
    {
        if (MaxAnisotropy <= 1f)
            return;
        Native.glTexParameterf(target, GL_TEXTURE_MAX_ANISOTROPY, MathF.Min(want, MaxAnisotropy));
    }

    /// <summary>One log line: the driver's version and renderer, the depth mode and the experiments.</summary>
    public static string Describe()
    {
        var exps = string.Join(", ", Experiments.Select(e => e.Name + (Active(e.Name) ? " on" : " off")));
        return $"OpenGL {Major}.{Minor} ({Version}; {Renderer}), anisotropy {MaxAnisotropy:0}x, {(ReversedDepth ? "reversed float depth" : "standard depth")}; experiments: {exps}";
    }

    /// <summary>What follows <see cref="SourceVersion"/> in every compiled source.</summary>
    public static string Prelude => ReversedDepth ? "#version 460 core\n#define REVZ 1\n" : "#version 460 core\n#define REVZ 0\n";

    /// <summary>
    /// A shader source ready for this context: its first line (<see cref="SourceVersion"/>) becomes <see cref="Prelude"/>.
    /// A source without that line is a bug and throws, so a new shader can't silently skip the prelude.
    /// </summary>
    public static string Glsl(string source)
    {
        if (!source.StartsWith(SourceVersion, StringComparison.Ordinal))
            throw new InvalidOperationException($"shader source must start with \"{SourceVersion}\"");
        var rest = source.AsSpan(SourceVersion.Length).TrimStart(' ').TrimStart('\r');
        if (rest.Length > 0 && rest[0] == '\n')
            rest = rest[1..];
        return Prelude + rest.ToString();
    }

    private static string Str(uint name)
    {
        if (Native.glGetString == null)
            return "";
        var p = Native.glGetString(name);
        return p == null ? "" : new string((sbyte*)p);
    }
}
