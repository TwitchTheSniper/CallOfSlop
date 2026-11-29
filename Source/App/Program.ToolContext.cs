using Brutal.GlfwApi;
using Brutal.Numerics;
using Brutal.OpenGlApi;

namespace CallOfSlop;

// A hidden window's OpenGL context for a headless check that needs the GPU (--design-check NAME --light-bake --gpu: ShipLightGpu.cs).
public static unsafe partial class Program
{
    /// <summary>Makes a hidden 4.6 window current on this thread and reads its context; false (logged) when the driver can't.</summary>
    public static bool OpenToolContext()
    {
        try
        {
            if (!Glfw.Init())
                return false;
            ContextHints(4, 6, debug: !BuildInfo.IsRelease);
            Glfw.WindowHint(GlfwWindowHint.Visible, Glfw.Constants.GLFW_FALSE);
            _window = Glfw.CreateWindow(new GlfwWindow.CreateInfo { Title = "Call of Slop (a check)", Size = new int2(64, 64) });
            if (_window.IsNull())
                return false;
            _window.MakeContextCurrent();
            if (!Glad.Initialize(GlLoader))
                return false;
            RenderCaps.Detect();
            if (!BuildInfo.IsRelease)
                GlDebug.Install();
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[gl] no context for the check: {ex.Message}");
            return false;
        }
    }
}
