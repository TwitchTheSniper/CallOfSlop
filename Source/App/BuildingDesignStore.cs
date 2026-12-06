namespace CallOfSlop;

/// <summary>
/// The Building Designer's files (docs/sandbox/BUILDING-DESIGNER.md): the open design, kept in the save folder as buildingdesign.json
/// after each edit (the designer opens on it again), a copy of one this build couldn't read, and the players' saved buildings, one file
/// each in BuildingDesigns (apart from ShipDesigns, whose files are all ship designs).
/// </summary>
public static class BuildingDesignStore
{
    public const string FileName = "buildingdesign.json", UnreadName = "buildingdesign.unread.json", FolderName = "BuildingDesigns";

    /// <summary>Tool runs set this so nothing is written.</summary>
    public static bool ReadOnly;

    public static string Folder => Path.Combine(SavePaths.Folder, FolderName);

    public static string? Load()
    {
        try
        {
            var p = SavePaths.PathOf(FileName);
            return File.Exists(p) ? File.ReadAllText(p) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[building designer] {FileName} not read: {ex.Message}");
            return null;
        }
    }

    public static void Save(string json)
    {
        if (ReadOnly)
            return;
        if (!SavePaths.WriteAtomic(SavePaths.PathOf(FileName), json))
            Console.WriteLine($"[building designer] {FileName} not written");
    }

    public static void KeepUnread(string json)
    {
        if (ReadOnly)
            return;
        if (!SavePaths.WriteAtomic(SavePaths.PathOf(UnreadName), json))
            Console.WriteLine($"[building designer] {UnreadName} not written");
    }

    /// <summary>Keeps a design in the players' folder under its name (one of that name is replaced). False when it couldn't be written.</summary>
    public static bool Keep(string name, string json)
    {
        if (ReadOnly)
            return true;
        try
        {
            Directory.CreateDirectory(Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[building designer] {Folder} not made: {ex.Message}");
            return false;
        }
        var file = ShipDesignStore.FileOf(name);
        var ok = SavePaths.WriteAtomic(Path.Combine(Folder, file), json);
        Console.WriteLine(ok ? $"[building designer] kept \"{name}\" as {file}" : $"[building designer] {file} not written");
        return ok;
    }

    /// <summary>The players' saved buildings: name and text, each file read once a call; a file that isn't a building is left out, logged.</summary>
    public static List<(string Name, string Json)> List()
    {
        var list = new List<(string, string)>();
        try
        {
            if (!Directory.Exists(Folder))
                return list;
            foreach (var f in Directory.GetFiles(Folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                var text = File.ReadAllText(f);
                try
                {
                    list.Add((BuildingDesign.FromJson(text).Name, text));
                }
                catch (FormatException ex)
                {
                    Console.WriteLine($"[building designer] {f}: not a building design ({ex.Message}), not listed");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[building designer] {Folder} not read: {ex.Message}");
        }
        return list;
    }
}
