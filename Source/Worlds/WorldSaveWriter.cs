using System.Diagnostics;

namespace CallOfSlop;

/// <summary>
/// A world's file from a <see cref="WorldSnapshot"/>, on the worker thread: the body's sections, packed, written atomically.
/// It reads only the snapshot and what never changes after load (the part defs; an extrusion's def is added once and stays).
/// Sections carry a tag and a length, so a later format can add one and this build's reader skips what it doesn't know.
/// </summary>
public static class WorldSaveWriter
{
    /// <summary>One op of the ground section (read back by <see cref="ReadGroundOp"/>).</summary>
    public static void WriteGroundOp(SaveWriter w, in DigOp op)
    {
        if (op.Kind == DigKind.PitBlock)
        {
            // A folded pit block (PitBlocks): its block and its blob, in place of the ops it stands for.
            w.U8((byte)op.Kind).I32(op.Key).I32(op.Blob?.Length ?? 0);
            w.Bytes(op.Blob ?? []);
            return;
        }
        w.U8((byte)op.Kind).Vec(op.At).F32(op.Radius);
        if (GroundShape.HasTo(op.Kind))
            w.Vec(op.To); // (a grade's or a bench cut's far end)
    }

    /// <summary>One op of the ground section as <see cref="WriteGroundOp"/> wrote it (false: a kind this build doesn't know, skipped).</summary>
    public static bool ReadGroundOp(SaveReader r, out DigOp op)
    {
        var kind = (DigKind)r.U8();
        if (kind == DigKind.PitBlock)
        {
            var key = r.I32();
            op = new DigOp(kind, default, 1, Key: key, Blob: r.Bytes(r.I32()));
            return true;
        }
        var at = r.At();
        var radius = r.F32();
        var to = GroundShape.HasTo(kind) ? r.At() : default; // (a grade's or a bench cut's far end follows its radius)
        op = new DigOp(kind, at, radius, To: to);
        return kind <= GroundShape.LastKind;
    }

    public const uint Names = 0x53454D41, Players = 0x53594C50, Stores = 0x53524F54, Bodies = 0x53594442, Links = 0x534B4E4C, Ground = 0x53444E47, Resources = 0x53435352, Space = 0x53435053, Misc = 0x4353494D, Riders = 0x53524452, Connectors = 0x534E4E43, NoCollide = 0x4C4F434E, Story = 0x59525453, SpaceAway = 0x59415753, SpaceSeats = 0x54455353, Origin = 0x4E494752, FactionsTag = 0x4E544346, FactionLooks = 0x32544346, Opening = 0x4E45504F, TutorialTag = 0x52545554, Fate = 0x45544146, DepotTag = 0x4F504544, ToolsTag = 0x4C4F4F54, FirstsTag = 0x54535246, QuarryTag = 0x52415551, DesignsTag = 0x4E475344, StartTag = 0x54525453, LinkTag = 0x4B4E494C, CrewTag = 0x57455243, PowersTag = 0x52574F50, FleetTag = 0x54454C46, ControllersTag = 0x4C525443, BakedTag = 0x454B4142, ShipDesignTag = 0x47494453, MarketsTag = 0x544B524D, PitPlansTag = 0x53544950, NestsTag = 0x5453454E, CoreLogsTag = 0x45524F43, LocatorTag = 0x41434F4C;

    /// <summary>Makes and writes the file. Null when it's on disk, else why not.</summary>
    public static string? Run(string folder, WorldSnapshot s)
    {
        try
        {
            var clock = Stopwatch.StartNew();
            var body = Body(s);
            var made = clock.Elapsed.TotalMilliseconds;
            var file = WorldFile.Pack(s.Meta, body);
            var bodyLength = body.Length;
            var packed = clock.Elapsed.TotalMilliseconds;
            var why = WorldStore.Write(folder, file);
            Console.WriteLine($"[worlds] {s.Meta.Name}: {s.Meta.Bodies} constructs, {s.Meta.Parts} parts: tick copy {s.CaptureMs:0.00} ms, bytes {made:0} ms, pack {packed - made:0} ms, write {clock.Elapsed.TotalMilliseconds - packed:0} ms, {bodyLength / 1024} KB -> {file.Length / 1024} KB{(why == null ? "" : $", FAILED: {why}")}");
            return why;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.WriteLine($"[worlds] {s.Meta.Name}: the save failed: {ex}");
            return ex.Message;
        }
    }

    /// <summary>The whole body: the names first (made while the rest is written), then the sections.</summary>
    public static ReadOnlySpan<byte> Body(WorldSnapshot s)
    {
        var names = new WorldNames();
        var w = s.Scratch ??= new SaveWriter(s.PartCount * 72 + (1 << 16)); // (kept between saves: a big world's bytes aren't garbage every 5 minutes)
        var head = s.Head ??= new SaveWriter(s.PartCount * 72 + (1 << 16));
        w.Clear();
        head.Clear();
        if (s.PlanetCentre is { } centre)
            w.Section(Origin, () => w.Vec(centre)); // (first: a reader shifts what follows by it, ReadOrigin)
        w.Section(Misc, () => w.U16(s.NextTag));
        if (s.Designs.Length > 0)
            w.Section(DesignsTag, () => PanelDesigns.WriteSave(w, s.Designs)); // (shared panel designs: a section of its own, so an older reader skips it)
        w.Section(Players, () =>
        {
            w.I32(s.Players.Length);
            foreach (var p in s.Players)
                WritePlayer(w, p, names);
        });
        w.Section(Riders, () =>
        {
            // (a section of its own: an older reader skips it, and a save without one brings nobody back aboard)
            var n = 0;
            foreach (var p in s.Players)
                if (p.RideBody != 0)
                    n++;
            w.I32(n);
            foreach (var p in s.Players)
                if (p.RideBody != 0)
                    w.U64(p.Key).U16(p.RideBody).U8(p.RideSeg).Vec(p.RideLocal).Vec(p.RideUp);
        });
        var seated = 0;
        foreach (var p in s.Players)
            if (p.SpaceSeatBody != 0)
                seated++;
        if (seated > 0)
            w.Section(SpaceSeats, () =>
            {
                w.I32(seated); // (who sat in a ship out in space: an older reader skips it and they stand up)
                foreach (var p in s.Players)
                    if (p.SpaceSeatBody != 0)
                        w.U64(p.Key).U16(p.SpaceSeatBody).U16(p.SpaceSeatPart);
            });
        if (Array.Exists(s.FactionNames, n => n.Length > 0))
            w.Section(FactionsTag, () =>
            {
                // (player factions, GameSandboxFactions.cs: a section of its own, so an older reader skips it)
                w.I32(s.FactionNames.Length);
                foreach (var name in s.FactionNames)
                    w.Str(name);
                w.I32(s.Players.Length);
                foreach (var p in s.Players)
                    w.U64(p.Key).U64(p.SteamId).U8(p.Faction).U8((byte)(p.FactionLeader ? 1 : 0));
            });
        if (Array.Exists(s.FactionNames, n => n.Length > 0) && s.FactionColours.Length == s.FactionNames.Length)
            w.Section(FactionLooks, () =>
            {
                // (player factions' colours, tags, joining, stances and ranks: a section of its own after FCTN, so an older reader skips it)
                w.I32(s.FactionNames.Length);
                for (var id = 0; id < s.FactionNames.Length; id++)
                    w.U32(s.FactionColours[id]).Str(s.FactionTags[id]).U8((byte)(s.FactionOpen[id] ? 1 : 0));
                var stances = 0;
                foreach (var v in s.FactionStances)
                    if (v != 0)
                        stances++;
                w.I32(stances);
                for (var k = 0; k < s.FactionStances.Length; k++)
                    if (s.FactionStances[k] != 0)
                        w.U16((ushort)k).U8((byte)s.FactionStances[k]);
                w.I32(s.Players.Length);
                foreach (var p in s.Players)
                    w.U64(p.Key).U64(p.SteamId).U8(p.FactionRank);
            });
        if (s.Opening is { } op)
            w.Section(Opening, () =>
            {
                // (the survival opening, GameSandboxOpening.cs: a section of its own, so an older reader skips it)
                w.Str(op.Map).U16(op.Colony).Vec(op.Crash);
                var n = 0;
                foreach (var p in s.Players)
                    if (p.Opened)
                        n++;
                w.I32(n);
                foreach (var p in s.Players)
                    if (p.Opened)
                        w.U64(p.Key).U64(p.SteamId);
                // (worlds from before 2026-11-17 have the penal colony's barracks, depot, data centres, quarry and buildings
                // after this; the colony is gone, so nothing more is written and a reader stops here)
            });
        if (s.Start.Length > 0)
            w.Section(StartTag, () => w.Str(s.Start)); // (the start, GameStart.cs: a section of its own, so an older reader skips it; none for a world from before starts)
        // (TutorialTag, DepotTag and QuarryTag were the penal colony's induction, Orbital Depot and first duty: no longer
        // written since 2026-11-17, and skipped like any unknown section in an older world)
        if (Array.Exists(s.Players, p => p.Fallen || p.Died || p.BunkBody != 0))
            w.Section(Fate, () =>
            {
                // (death and checkpoints, GameSandboxDeath.cs: a section of its own, so an older reader skips it)
                var those = Array.FindAll(s.Players, p => p.Fallen || p.Died || p.BunkBody != 0);
                w.I32(those.Length);
                foreach (var p in those)
                    w.U64(p.Key).U64(p.SteamId).U8((byte)((p.Fallen ? 1 : 0) | (p.Died ? 2 : 0))).U16(p.BunkBody).U8(p.BunkSeg).Vec(p.BunkPos);
            });
        if (Array.Exists(s.Players, p => Array.Exists(p.Upgrades, v => v != 0)))
            w.Section(ToolsTag, () =>
            {
                // (tool upgrades, ConstructEditsUpgrades.cs: a section of its own, so an older reader skips it and everyone starts at the base)
                var those = Array.FindAll(s.Players, p => Array.Exists(p.Upgrades, v => v != 0));
                w.I32(those.Length);
                foreach (var p in those)
                {
                    w.U64(p.Key).U64(p.SteamId).U8((byte)p.Upgrades.Length);
                    foreach (var v in p.Upgrades)
                        w.U8(v);
                }
            });
        if (Array.Exists(s.Players, p => p.Firsts != 0))
            w.Section(FirstsTag, () =>
            {
                // (milestones for firsts, GameMilestones.cs: a section of its own, so an older reader skips it)
                var those = Array.FindAll(s.Players, p => p.Firsts != 0);
                w.I32(those.Length);
                foreach (var p in those)
                    w.U64(p.Key).U64(p.SteamId).U16(p.Firsts);
            });
        if (Array.Exists(s.Players, p => p.Locator != 0))
            w.Section(LocatorTag, () =>
            {
                // (the locator's marks, GameLocator.cs: a section of its own, so an older reader skips it)
                var those = Array.FindAll(s.Players, p => p.Locator != 0);
                w.I32(those.Length);
                foreach (var p in those)
                    w.U64(p.Key).U64(p.SteamId).U8(p.Locator);
            });
        if (s.CrewFactions != null || Array.Exists(s.Players, p => p.Tabs.Length > 0 || p.NpcStanding.Length > 0))
            w.Section(CrewTag, () =>
            {
                // The crews' world (Game/GameCrewFactions.cs): each person's tabs (version 2: GameTabs.cs) and standings, then the player factions' standings.
                var those = Array.FindAll(s.Players, p => p.Tabs.Length > 0 || p.NpcStanding.Length > 0);
                w.U8(2).I32(those.Length);
                foreach (var p in those)
                {
                    w.U64(p.Key).U64(p.SteamId).U8((byte)Math.Min(p.Tabs.Length, 255));
                    for (var k = 0; k < p.Tabs.Length && k < 255; k++)
                        w.Str(p.Tabs[k].Power).I64(p.Tabs[k].Owed);
                    w.U8((byte)Math.Min(p.NpcStanding.Length, 255));
                    for (var k = 0; k < p.NpcStanding.Length && k < 255; k++)
                        w.Str(p.NpcStanding[k].Faction).U8((byte)p.NpcStanding[k].Standing);
                }
                w.I32(s.CrewFactions?.Length ?? 0).Bytes(s.CrewFactions ?? []);
            });
        if (s.Powers is { } powers)
            w.Section(PowersTag, () => w.I32(powers.Length).Bytes(powers)); // (the NPC powers' relations, Crew/CrewRelations.cs: a section of its own, so an older reader skips it)
        if (s.Fleet is { } fleet)
            w.Section(FleetTag, () => w.I32(fleet.Length).Bytes(fleet)); // (groups and admirals, Crew/CrewFleet.cs: a section of its own, so an older reader skips it)
        if (s.Controllers is { } ctl)
            w.Section(ControllersTag, () => w.I32(ctl.Length).Bytes(ctl)); // (the powers' controllers, Crew/CrewControllers.cs: after POWR and FLET; its missions find their groups again at each power's next think; an older reader skips it)
        if (s.Markets is { } markets)
            w.Section(MarketsTag, () => w.I32(markets.Length).Bytes(markets)); // (the stations' stock and this world's moorings, Game/GameStationSave.cs: an older reader skips it)
        if (s.Nests is { } nests)
            w.Section(NestsTag, () => w.I32(nests.Length).Bytes(nests)); // (the wilds' nests cleared or hurt, Game/GameSandboxNests.cs: an older reader skips it)
        if (s.LinkLedger is { } ledger)
            w.Section(LinkTag, () => w.Bytes(ledger)); // (the link ledger, LinkedLogisticsLedger.cs: a section of its own, so an older reader skips it)
        w.Section(Stores, () =>
        {
            w.I32(s.StoreCount);
            for (var k = 0; k < s.StoreCount; k++)
                ConstructWorld.WriteStore(w, s.Stores[k], names);
        });
        w.Section(Bodies, () =>
        {
            w.I32(s.BodyCount);
            for (var k = 0; k < s.BodyCount; k++)
            {
                var at = w.Length;
                w.I32(0);
                ConstructWorld.WriteBody(w, s, s.Bodies[k], names);
                w.PatchI32(at, w.Length - at - 4);
            }
        });
        w.Section(Links, () => WriteLinks(w, s));
        w.Section(Connectors, () => ConstructWorld.WriteConnectors(w, s));
        w.Section(NoCollide, () => ConstructWorld.WriteNoCollides(w, s));
        w.Section(Ground, () =>
        {
            w.U8((byte)(s.GroundOnPlanet ? 1 : 0)).I32(s.OpCount);
            foreach (ref var op in s.Ops.AsSpan(0, s.OpCount))
                WriteGroundOp(w, in op);
        });
        if (s.CoreLogs is { } cores)
            w.Section(CoreLogsTag, () => w.I32(cores.Length).Bytes(cores)); // (the world's core logs, CoreLogs.cs: a section of its own, so an older reader skips it)
        if (s.PitPlanCount > 0)
            w.Section(PitPlansTag, () =>
            {
                w.U16(s.PitPlanNext).U8((byte)s.PitPlanCount); // (the world's pit plans, PitPlans.cs: a section of its own, so an older reader skips it)
                for (var k = 0; k < s.PitPlanCount; k++)
                    PitPlanSet.Save(w, in s.PitPlans[k]);
            });
        if (s.Resources is { } field)
            w.Section(Resources, () =>
            {
                w.U32(field.Seed).I32(field.Deposits).I64(field.Clock);
                w.I32(field.Worked.Length);
                foreach (var (index, left) in field.Worked)
                    w.I32(index).I32(left);
                w.I32(field.Felled.Length);
                foreach (var key in field.Felled)
                    w.U32(key);
                w.I32(field.Regrow.Length);
                foreach (var (key, due) in field.Regrow)
                    w.U32(key).I64(due);
                w.I32(field.Cut.Length);
                foreach (var (key, done) in field.Cut)
                    w.U32(key).I32(done);
                w.I32(field.Spots.Length);
                foreach (var (key, taken) in field.Spots)
                    w.U32(key).I32(taken);
                w.U8(1); // (deposits' ore by volume, 2026-12-01: GameWorldSave.WorldReadResources)
            });
        if (s.SpaceSystem.Length > 0)
            w.Section(Space, () =>
            {
                w.Str(s.SpaceSystem).I64(s.SpaceNs).I32(s.SpaceSpeed).I32(s.ShipCount);
                foreach (ref var ship in s.Ships.AsSpan(0, s.ShipCount))
                    w.U16(ship.Id).I32(ship.Primary).F64(ship.R.X).F64(ship.R.Y).F64(ship.R.Z).F64(ship.V.X).F64(ship.V.Y).F64(ship.V.Z);
            });
        if (s.AwayCount > 0)
            w.Section(SpaceAway, () =>
            {
                w.I32(s.AwayCount); // (ships in other star systems: a section of its own, so an older build skips it)
                foreach (ref var ship in s.AwayShips.AsSpan(0, s.AwayCount))
                    w.Str(ship.System).U16(ship.Id).I32(ship.Primary).F64(ship.R.X).F64(ship.R.Y).F64(ship.R.Z).F64(ship.V.X).F64(ship.V.Y).F64(ship.V.Z);
            });
        if (s.ShipDesigns.Length > 0)
            head.Section(ShipDesignTag, () => DesignParts.WriteSave(head, s.ShipDesigns)); // (ahead of the names: a design element's part is made from its design as the names are read)
        if (s.Baked.Length > 0)
            head.Section(BakedTag, () => BakedParts.WriteSave(head, s.Baked)); // (ahead of the names: a baked part's name is made from its design as the names are read)
        head.Section(Names, () => names.Write(head));
        head.Bytes(w.Span);
        return head.Span;
    }

    private static void WriteLinks(SaveWriter w, WorldSnapshot s) => ConstructWorld.WriteLinks(w, s);

    private static void WritePlayer(SaveWriter w, WorldPlayer p, WorldNames names)
    {
        w.U64(p.Key).U64(p.SteamId).Str(p.Name).U8((byte)(p.HasPlace ? 1 : 0)).Vec(p.Pos).F32(p.Yaw).F32(p.Pitch).F32(p.Health);
        w.Str(p.Tool.ToString()).U16(names.Part(p.Held));
        w.I32(p.Parts.Length + p.Made.Length);
        foreach (var (def, count) in p.Parts)
            w.U16(names.Part(def)).U16(count);
        foreach (var (key, count) in p.Made)
            w.U16(names.PartNamed(key)).U16(count); // (made parts in the same list, by key: an older build drops them, as it did)
        w.I32(p.Materials.Length);
        foreach (var (material, count) in p.Materials)
            w.U8(material).U16(count);
        ConstructWorld.WriteStore(w, p.Pack, names);
        w.I32(p.Builds.Length);
        foreach (var b in p.Builds)
            w.Str(b);
    }

    /// <summary>A player's record from <see cref="WritePlayer"/>; what no longer exists is left out.</summary>
    public static WorldPlayer ReadPlayer(SaveReader r, WorldNamesRead names)
    {
        var p = new WorldPlayer { Key = r.U64(), SteamId = r.U64(), Name = r.Str(), HasPlace = r.U8() != 0, Pos = r.At(), Yaw = r.F32(), Pitch = r.F32(), Health = r.F32() };
        if (!float.IsFinite(p.Pos.X + p.Pos.Y + p.Pos.Z))
            p.HasPlace = false;
        p.Tool = Enum.TryParse<ConstructTool>(r.Str(), out var tool) ? ConstructToolWire.Current(tool) : ConstructTool.None; // (a save from before the wrench went comes back with the attach tool)
        p.Held = names.Part(r.U16(), "a player's hands");
        var n = r.Count(4);
        var parts = new List<(ushort, ushort)>();
        List<(string, ushort)>? made = null;
        for (var k = 0; k < n; k++)
        {
            var def = names.Part(r.U16(), "an inventory");
            var count = r.U16();
            if (def != ConstructParts.None && def < SandboxInventory.MaxKinds)
                parts.Add((def, count));
            else if (def != ConstructParts.None && Extrusion.IsRuntimeId(def))
                (made ??= new()).Add((ConstructParts.Def(def).Name, count)); // (a made part, by its key: inventory-run-time-parts.md phase 2)
        }
        p.Parts = parts.ToArray();
        p.Made = made?.ToArray() ?? [];
        n = r.Count(3);
        var mats = new List<(byte, ushort)>();
        for (var k = 0; k < n; k++)
        {
            var m = names.Material(r.U8());
            var count = r.U16();
            if (m != 0)
                mats.Add((m, count));
        }
        p.Materials = mats.ToArray();
        var handle = r.U16();
        ConstructWorld.ReadStore(r, p.Pack, names);
        p.Pack.Handle = handle;
        n = r.Count(4);
        p.Builds = new string[n];
        for (var k = 0; k < n; k++)
            p.Builds[k] = r.Str();
        return p;
    }
}
