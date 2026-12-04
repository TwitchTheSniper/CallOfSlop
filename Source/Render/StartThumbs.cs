using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;
using CallOfSlop.ShipDesigner;

namespace CallOfSlop;

/// <summary>
/// The Ship Designer's "New from..." pictures in the game (Karl, 2026-11-29): each start's picture as the web page draws it
/// (<see cref="DesignThumb"/>, made in software from the start's hull), one a frame into its own texture while the drop-down wants them.
/// <see cref="Want"/> (the open drop-down) starts it, <see cref="Pump"/> at the start of a frame makes the next. One <c>[start thumbs]</c>
/// line in callofslop.log says why if they can't be made; the drop-down then shows names alone.
/// </summary>
public static unsafe class StartThumbs
{
    private static bool _wanted, _broken;
    private static readonly Dictionary<string, uint> _tex = [];

    public static void Want() => _wanted = true;

    public static bool TryGet(string name, out uint tex) => _tex.TryGetValue(name, out tex);

    public static void Pump(Renderer gfx)
    {
        if (!_wanted || _broken)
            return;
        _wanted = false;
        var name = DesignTemplates.Starts.Concat(DesignVehicles.Starts).FirstOrDefault(s => !_tex.ContainsKey(s)); // (the Vehicle Designer's too)
        if (name == null)
            return;
        try
        {
            var px = DesignThumb.ForStart(name) ?? new byte[DesignThumb.W * DesignThumb.H * 4];
            // (rows top first, as ImGui reads a texture's v = 0 at the top)
            GlTexture t = default;
            Native.glGenTextures(1, &t);
            Native.glBindTexture(GL_TEXTURE_2D, t.Id);
            fixed (byte* p = px)
                Native.glTexImage2D(GL_TEXTURE_2D, 0, (int)GL_RGBA8, DesignThumb.W, DesignThumb.H, 0, GL_RGBA, GL_UNSIGNED_BYTE, p);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
            Native.glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
            Native.glBindTexture(GL_TEXTURE_2D, 0);
            if (t.Id == 0)
                throw new InvalidOperationException("no texture");
            _tex[name] = t.Id;
            if (_tex.Count == DesignTemplates.Starts.Length + DesignVehicles.Starts.Length)
                Console.WriteLine($"[start thumbs] {_tex.Count} start pictures made");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[start thumbs] pictures off: {ex.Message}");
            _broken = true;
        }
        finally
        {
            gfx.Rebind();
        }
    }
}
