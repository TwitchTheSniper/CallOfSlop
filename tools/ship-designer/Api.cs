using System.Runtime.InteropServices.JavaScript;

namespace CallOfSlop.ShipDesigner;

/// <summary>What the page calls: the game's own <see cref="DesignSession"/>, which the in-game editor uses too.</summary>
public static partial class Api
{
    private static readonly DesignSession _s = new() { Deltas = true }; // (meshes as buffers, and as their key alone once sent: index.html's take)

    public static void Main() { }

    [JSExport]
    public static string Scene() => _s.Scene();

    [JSExport]
    public static string Apply(string command) => _s.Apply(command);

    [JSExport]
    public static string Undo() => _s.Undo();

    [JSExport]
    public static string Full() => _s.Full();

    [JSExport]
    public static string Redo() => _s.Redo();

    [JSExport]
    public static string Save() => _s.Save();

    [JSExport]
    public static string Handles(int room) => _s.Handles(room);

    [JSExport]
    public static bool OnExt(int room, double x, double along) => _s.OnExt(room, x, along);

    [JSExport]
    public static string Menu(string request) => _s.Menu(request);

    [JSExport]
    public static string StartPicture(string name) => DesignSession.StartPicture(name);

    [JSExport]
    public static string Catalogue() => DesignSession.Catalogue();

    /// <summary>The moving runs' GLSL (DesignAnim.Glsl), so the page's shader moves them as the game's does.</summary>
    [JSExport]
    public static string AnimGlsl() => DesignAnim.Glsl;
}
