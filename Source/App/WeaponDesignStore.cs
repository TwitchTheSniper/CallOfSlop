namespace CallOfSlop;

/// <summary>
/// The players' own weapon designs (the Weapon Designer, Program.SandboxWeaponDesigner.cs): one file a design in the save folder's
/// WeaponDesigns (SavePaths.SaveFolders), named after it, written atomically with a .bak (SavePaths.WriteAtomic).
/// </summary>
public static class WeaponDesignStore
{
    public const string FolderName = "WeaponDesigns";

    /// <summary>Test runs set this so nothing is written.</summary>
    public static bool ReadOnly;

    public static string Folder => Path.Combine(SavePaths.Folder, FolderName);

    /// <summary>A design's file name from its name (as a ship design's: ShipDesignStore.FileOf).</summary>
    public static string FileOf(string name) => ShipDesignStore.FileOf(name);

    /// <summary>Keeps a design under its name (an older one of that name is replaced). False when it couldn't be written.</summary>
    public static bool Keep(WeaponDesign d)
    {
        if (ReadOnly)
            return true;
        try
        {
            Directory.CreateDirectory(Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[weapon designer] {Folder} not made: {ex.Message}");
            return false;
        }
        var ok = SavePaths.WriteAtomic(Path.Combine(Folder, FileOf(d.Name)), d.ToJson());
        Console.WriteLine(ok ? $"[weapon designer] kept \"{d.Name}\" as {FileOf(d.Name)}" : $"[weapon designer] {FileOf(d.Name)} not written");
        return ok;
    }

    /// <summary>Every kept design that reads, by name; a file that isn't one is left out, logged.</summary>
    public static List<WeaponDesign> List()
    {
        var list = new List<WeaponDesign>();
        try
        {
            if (!Directory.Exists(Folder))
                return list;
            foreach (var f in Directory.GetFiles(Folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
                if (WeaponDesign.FromJson(File.ReadAllText(f), out var why) is { } d)
                    list.Add(d);
                else
                    Console.WriteLine($"[weapon designer] {f}: {why}, not listed");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[weapon designer] {Folder} not read: {ex.Message}");
        }
        return list;
    }
}
