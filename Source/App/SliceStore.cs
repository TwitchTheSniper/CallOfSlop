using System.Text.Json.Nodes;

namespace CallOfSlop;

/// <summary>
/// How each works slices each design (Sean, 2026-11-30: slicing moves from the Ship Designer to the Planner Console, and a slice is kept
/// per works, not in the design: one design can be sliced differently at each works). A design's slice settings and hand cuts (the
/// design file's own <c>slice</c> object, SliceSettings.ToJson) kept in the save folder's <see cref="FolderName"/> folder, one file a
/// world: <c>{ "works": { WORKS: { DESIGN: slice } } }</c>, a works named by its Planner Console's place on its body to the metre (a works
/// doesn't move; a console moved is a new works). Written atomically with a .bak (SavePaths.WriteAtomic) when the planner's slicer closes;
/// a save file in the Saves rules' sense (SavePaths.SaveFolders, tools/package.ps1, tools/MIGRATING.md, .gitignore).
/// </summary>
public static class SliceStore
{
    public const string FolderName = "Slices";

    /// <summary>Test runs set this so nothing is written.</summary>
    public static bool ReadOnly;

    public static string Folder => Path.Combine(SavePaths.Folder, FolderName);

    /// <summary>A works' key: its Planner Console's place on its body (the part's own position, not the world's: a works on a ship that
    /// moves, or a ground works the world's origin shifts under, keeps its key), whole metres.</summary>
    public static string WorksKey(System.Numerics.Vector3 consoleAt) => $"{MathF.Round(consoleAt.X):0},{MathF.Round(consoleAt.Y):0},{MathF.Round(consoleAt.Z):0}";

    private static string FileOf(string world) => Path.Combine(Folder, ShipDesignStore.FileOf(world.Length > 0 ? world : "World"));

    private static JsonObject Read(string world)
    {
        var path = FileOf(world);
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject o)
                return o;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Console.WriteLine($"[slices] {path} not read: {ex.Message}");
        }
        return new JsonObject();
    }

    /// <summary>The slice a works keeps for a design (its JSON object), or null when it has none: the design is sliced at the defaults.</summary>
    public static JsonObject? Load(string world, string works, string design) =>
        Read(world)["works"]?[works]?[design] is JsonObject s ? (JsonObject)s.DeepClone() : null;

    /// <summary>Keeps a works' slice of a design (null or the default: forgets it). False when it couldn't be written.</summary>
    public static bool Keep(string world, string works, string design, JsonObject? slice)
    {
        if (ReadOnly)
            return true;
        var root = Read(world);
        var all = root["works"] as JsonObject ?? new JsonObject();
        root["works"] = all;
        var at = all[works] as JsonObject ?? new JsonObject();
        all[works] = at;
        if (slice == null)
            at.Remove(design);
        else
            at[design] = slice.DeepClone();
        if (at.Count == 0)
            all.Remove(works);
        try
        {
            Directory.CreateDirectory(Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[slices] {Folder} not made: {ex.Message}");
            return false;
        }
        var ok = SavePaths.WriteAtomic(FileOf(world), root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(ok ? $"[slices] kept the slice of \"{design}\" at the works at {works}" : $"[slices] {FileOf(world)} not written");
        return ok;
    }

    /// <summary>A design's JSON with its own slice taken out and the works' put in (none: the defaults).</summary>
    public static string WithSlice(string designJson, JsonObject? slice)
    {
        if (JsonNode.Parse(designJson) is not JsonObject d)
            return designJson;
        d.Remove("slice");
        if (slice != null)
            d["slice"] = slice.DeepClone();
        return d.ToJsonString();
    }

    /// <summary>The slice in a design's JSON (null: none, the defaults).</summary>
    public static JsonObject? SliceOf(string designJson) =>
        JsonNode.Parse(designJson) is JsonObject d && d["slice"] is JsonObject s ? (JsonObject)s.DeepClone() : null;
}
