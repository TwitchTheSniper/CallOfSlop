using System.Text;

namespace CallOfSlop;

/// <summary>
/// Ship designs spawned from Creative's parts menu (its Designs tab, UI/UiSandboxDesigns.cs; DesignParts.cs). The client sends the design's
/// JSON inside a held spawn's prepare (CActKind.SpawnDesign in CActKind.SpawnPrepare): the host reads it as a design, keeps it in its table
/// and its world, and makes it ready as any parts-menu blueprint is (the spawner builds its elements a slice a tick), so its ghost comes out
/// and it is placed by aiming (GameSandboxBlueprintGhost.cs). The design reaches every peer before the body that names its elements.
/// </summary>
public sealed partial class Game
{
    /// <summary>Client: a design from the Designs tab, placed with a ghost; <paramref name="partBuilt"/> names a part-built entry (Constructs/PartBuilt.json) to place it as ("" whole).</summary>
    public void SandboxPrepareDesign(string json, string name, string partBuilt = "")
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        if (bytes.Length > DesignParts.MaxText)
        {
            SandboxSay($"the {name} is too big to send ({bytes.Length / 1024} KB)");
            return;
        }
        var w = new PacketWriter(bytes.Length + 64); // (a rare message, sized for its design)
        w.Begin(Msg.CAct).U8((byte)CActKind.SpawnDesign);
        w.U32((uint)bytes.Length).Bytes(bytes);
        w.Str(partBuilt); // (protocol 575)
        SpawnPrepareSend(w, name);
    }

    /// <summary>Server: CActKind.SpawnDesign after its kind byte: the design read, kept and asked for as a blueprint of its body.</summary>
    private string? SandboxSpawnDesign(Player p, ref PacketReader r)
    {
        var n = r.U32();
        if (n > DesignParts.MaxText)
            return "that design is too big";
        var json = Encoding.UTF8.GetString(r.Take((int)n));
        var partBuilt = r.Remaining > 0 ? r.Str() : "";
        if (BuildingDesign.IsBuilding(json))
            return SandboxSpawnBuilding(p, json, partBuilt == BuildingPlot); // (protocol 587: a building design, BuildingBody.cs)
        ConstructPlans.Spec? spec = null;
        if (partBuilt.Length > 0 && (spec = ConstructPlans.FindShipped(partBuilt)) is null)
            return $"there is no part-built \"{partBuilt}\" (Constructs/PartBuilt.json)";
        if (SandboxMenuSpawnRefusal(p) is { } no)
            return no;
        if (!SandboxInfiniteParts)
            return "ship designs spawn only in a creative world";
        if (DesignParts.Canon(json) is not { } text || DesignParts.Register(text) is not { } hash)
            return $"that isn't a ship design this build reads ({DesignParts.LastRefusal})";
        var name = DesignParts.Find(hash)!.Name;
        Constructs.KeepShipDesign(hash); // (to everyone with the next flush, before the body)
        var bp = DesignParts.BlueprintOf(hash, name);
        var ground = ConstructWorld.Ground(World.Query, p.Position + GravityFrames.FlatForward(p.Position, p.Yaw) * 6f);
        var done = spec is null ? _blueprintSpawned ??= BlueprintSpawned : PartBuiltSpawned(spec);
        if (VehicleSpawn.RequestBlueprint(bp, ground, p.Yaw, p.Id, p.Id, done) is { } busy)
            return busy;
        if (VehicleSpawn.HoldFor != p.Id)
            SandboxHands.Notices.Add((p.Id, $"placing the {name}"));
        Console.WriteLine($"[design] player {p.Id} asked for \"{name}\" ({hash}, {text.Length} bytes){(spec is null ? "" : $" part-built as \"{spec.Name}\"")}");
        return null;
    }

    /// <summary>The part-built name a building's spawn sends to be placed as a plot (every block a ghost: BuildingBody.ToPlot).</summary>
    public const string BuildingPlot = "plot";

    /// <summary>Server: a building design from the Designs tab, built whole or as a plot, placed by aiming as a ship design is.</summary>
    private string? SandboxSpawnBuilding(Player p, string json, bool plot)
    {
        if (SandboxMenuSpawnRefusal(p) is { } no)
            return no;
        if (!SandboxInfiniteParts)
            return "buildings spawn only in a creative world";
        BuildingDesign d;
        try
        {
            d = BuildingDesign.FromJson(json);
        }
        catch (FormatException e)
        {
            return "that isn't a building design this build reads (" + e.Message + ")";
        }
        var bp = BuildingBody.BlueprintOf(json, d.Name);
        var ground = ConstructWorld.Ground(World.Query, p.Position + GravityFrames.FlatForward(p.Position, p.Yaw) * 10f);
        VehicleSpawner.Finished done = plot ? (c, name, why, who) =>
        {
            BlueprintSpawned(c, name, why, who);
            if (c != null && Constructs.Get(c.Id) == c)
                BuildingBody.ToPlot(Constructs, c);
        } : _blueprintSpawned ??= BlueprintSpawned;
        if (VehicleSpawn.RequestBlueprint(bp, ground, p.Yaw, p.Id, p.Id, done) is { } busy)
            return busy;
        if (VehicleSpawn.HoldFor != p.Id)
            SandboxHands.Notices.Add((p.Id, $"placing the {d.Name}{(plot ? " plot" : "")}"));
        Console.WriteLine($"[building] player {p.Id} asked for \"{d.Name}\"{(plot ? " as a plot" : "")} ({json.Length} bytes)");
        return null;
    }

    /// <summary>A held spawn's end for a part-built placing: as any spawn's, then its parts left off (ConstructPlans.Apply).</summary>
    private VehicleSpawner.Finished PartBuiltSpawned(ConstructPlans.Spec spec) => (c, name, why, who) =>
    {
        BlueprintSpawned(c, name, why, who);
        if (c != null && Constructs.Get(c.Id) == c)
            ConstructPlans.Apply(Constructs, c, spec);
    };
}
