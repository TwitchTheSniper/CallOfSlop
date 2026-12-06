using System.Runtime.InteropServices.JavaScript;

namespace CallOfSlop.ShipDesigner;

/// <summary>What the page calls: the game's own <see cref="DesignSession"/>, which the in-game editor uses too.</summary>
public static partial class Api
{
    // The engines' part files, built into the page (ShipDesigner.Web.csproj), so it draws them as the game does (DesignEngines.PartText). First: the session reads them.
    private static readonly bool _parts = InstallParts();

    private static bool InstallParts()
    {
        DesignEngines.PartText = rel =>
        {
            using var s = typeof(Api).Assembly.GetManifestResourceStream("parts/" + rel);
            return s is null ? null : new StreamReader(s).ReadToEnd();
        };
        // The fittings catalogue's files, built in as well (Fittings.Source; the game reads them next to the exe).
        Fittings.Source = () =>
        {
            var asm = typeof(Api).Assembly;
            string? Text(string name)
            {
                using var s = asm.GetManifestResourceStream(name);
                return s is null ? null : new StreamReader(s).ReadToEnd();
            }
            var makers = asm.GetManifestResourceNames().Where(n => n.StartsWith("fittings/Makers/", StringComparison.Ordinal)).Order(StringComparer.Ordinal)
                .Select(n => (n["fittings/Makers/".Length..], Text(n) ?? "")).ToList();
            return (Text("fittings/Functions.json"), makers);
        };
        return true;
    }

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
