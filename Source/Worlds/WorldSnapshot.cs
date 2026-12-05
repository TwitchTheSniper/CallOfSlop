using System.Numerics;
using CallOfSlop.Space;

namespace CallOfSlop;

/// <summary>A body's own fields in a <see cref="WorldSnapshot"/>; its parts, links, joints and routes are slices of the snapshot's arrays.</summary>
public struct BodySnap
{
    public ushort Id, CarriedBy, CarryTag, CarryPart, SpaceShip, Frame; // (Frame: the moving construct whose frame it is in, ConstructFrames.cs)
    public byte Owner, FrozenBy, CarrySeg;
    public bool Wreck, Asleep, Damaged, Pinned, Frozen, HoverOn;
    public int Root, Gear;
    public string StationTitle; // (Construct.StationTitle, and its hauler's route below: saved as setting keys of its first part)
    public float Fuel, Charge, Cap, HoverY; // (Cap: its Capacitor Banks' kJ, saved as a setting of its first part an older reader skips)
    public ulong Clad; // (its cladding's wear, a byte a side: Construct.CladWear; saved as two settings of its first part, 0: none)
    public Vector3 Pos, Vel, AngVel, CarryPos, FramePos; // (FramePos, FrameRot: its pose in Frame's frame)
    public Quaternion FrameRot;
    public Quaternion Rot, CarryRot;
    public int Parts, PartCount, Links, LinkCount, Joints, JointCount, Routes, RouteCount, Nodes, Tracks, TrackCount, TrackParts;
    public CRider[]? Conveyed; // pieces riding its conveyors (ConstructConveyor.cs; written after the brief)
    public (ushort Part, OrderList List)[]? Orders; // its work-order queues and bills, copied (WorkOrders.cs; written after the conveyors)
    public (ushort Part, CraftList List)[]? Craft; // its Crafting Terminals' open orders, copied (ConstructCrafting.cs; written after the work orders)
    public ChainEntry[]? Chains; // its chained orders' links, copied (ConstructLogisticsPlan.cs; written in the LOGI block)
    public (ushort Part, ushort Kind)[]? Targets; // its racks' stock targets (StockTargets.cs; written in the LOGI block's fourth part)
    public (ushort Part, StationJob Job)[]? Station; // its Building Stations' jobs, copied (ConstructStation.cs; written after the crafting orders)
    public (ushort Part, ushort Def, uint Paint)[]? Lifts; // its lifters' hands that hold a piece (ConstructLifters.Snapshot; the LIFT block, after LOGI)
    public byte[]? Uses; // its sub-blueprint uses (SubBlueprints.SaveBytes; the USES block, after SIDE)
    public byte[]? Crew; // its crew (CrewWorld.SaveBytes; the CREW block, last)
    public byte[]? SpiderCuts; // Spider cuts in it (ShellCutter.SaveBytes; the SPCT block, after NETC)
    public byte[]? NetCut; // a design's cut service cables (ShipNetworkState.SaveBytes; the NETC block, after CREW)
    public byte[]? Totes; // a design's rail totes riding (RailTotes.SaveBytes; the TOTE block, after SPCT)
    public byte[]? Plans; // a part-built body's missing parts (ConstructPlans.SaveBytes; the PLAN block, after TUBE)
    public byte[]? Tubes; // a design's machines' spares and tube carriers (ShipTubes.SaveBytes; the TUBE block, after TOTE)
    public byte[]? SubJobs; // its stations' sub-blueprint jobs (ConstructStationTree.SaveBytes; the SUBJ block, after USES)
    public byte[]? LinkParts; // its linked logistics parts' state (LinkedLogistics.SaveBytes; the LLNK block, after SUBJ)
    public (ushort Lifter, LiftOrder Order)[]? LiftOrders; // its lifters' hand orders (ConstructLifters.SnapshotOrders; the LIFT block's second half, phase 7)
    public VehicleKit.VehicleBrief? Brief; // a generated faction vehicle's behaviour data (written after the tracks; the tick doesn't change a brief once it is on its construct)
}

/// <summary>One ship off the map's bubble, as space keeps it.</summary>
public struct ShipSnap
{
    public ushort Id;
    public int Primary;
    public Vec3d R, V;
    public string System; // (the Away section only: the star system it flies in, by name; null in the bubble's own)
}

/// <summary>
/// A world on one tick (docs/sandbox/WORLD-SAVES.md): plain copies of the arrays the tick owns, so the worker thread turns
/// them into bytes while the game plays on. The arrays are kept for the next save (<see cref="Grow{T}"/>), so a save
/// allocates only when the world has grown. Blittable structs copy in bulk: a <see cref="Array.Copy(Array, Array, int)"/> a
/// body is all the tick pays.
/// </summary>
public sealed class WorldSnapshot
{
    public WorldMeta Meta = new();
    public BodySnap[] Bodies = new BodySnap[256];
    public int BodyCount;
    public CPart[] Parts = new CPart[4096];
    public int PartCount;
    public CLink[] Links = new CLink[4096];
    public int LinkCount;
    public CJoint[] Joints = new CJoint[256];
    public int JointCount;
    public CRoute[] Routes = new CRoute[256];
    public int RouteCount;
    public CRouteNode[] Nodes = new CRouteNode[1024];
    public int NodeCount;
    public CTrack[] Tracks = [];
    public int TrackCount;
    public ushort[] TrackParts = [];
    public int TrackPartCount;
    public CStore[] Stores = [];
    public int StoreCount;
    public CCoupling[] Couplings = [];
    public int CouplingCount;
    public CXWire[] XWires = [];
    public int XWireCount;
    public WLink[] WorldLinks = [];
    public int WorldLinkCount;
    public WNode[] WorldNodes = [];
    public int WorldNodeCount;
    public CHose[] Hoses = [];
    public int HoseCount;
    public CConnector[] Connectors = [];
    public int ConnectorCount;
    public ushort NextConnector;
    public CNoCollide[] NoCollides = [];
    public int NoCollideCount;
    public ushort NextTag;
    public PanelDesign[] Designs = []; // the world's shared panel designs (PanelDesigns.cs; the DSGN section)
    public string[] ShipDesigns = []; // the ship designs its bodies are built of, as text (DesignParts.cs; the SDIG section, ahead of the part names)
    public string[] Baked = []; // the world's baked designs as text (BakedParts.cs; the BAKE section, ahead of the part names)
    public DigOp[] Ops = [];
    public int OpCount;
    public bool GroundOnPlanet;
    public ResourceFieldState? Resources;
    public WorldPlayer[] Players = [];
    public readonly ushort[] OwnerRecord = new ushort[256]; // an owner byte -> its player record, plus one (0: nobody's)
    public long SpaceNs;
    public int SpaceSpeed;
    public string SpaceSystem = "";
    public OpeningSave? Opening; // the survival opening's colony and crash site (GameSandboxOpening.cs), or null
    public byte[]? CrewFactions; // how each NPC faction kind sees each player faction (Game/GameCrewFactions.cs; in the Crew section), null: none met
    public byte[]? Fleet; // the NPC powers' groups and admirals (CrewFleet.SaveBytes; the FLET section)
    public byte[]? Powers; // the NPC powers' relations, pacts and news (PowerRelations.SaveBytes; the POWR section)
    public byte[]? Controllers; // the powers' controllers: stocks, places, ships, missions (PowerControllers.SaveBytes; the CTRL section, after POWR)
    public PitPlan[] PitPlans = []; // the world's pit plans (PitPlans.cs; the PITS section)
    public int PitPlanCount;
    public ushort PitPlanNext = 1;
    public byte[]? CoreLogs; // the world's core logs (CoreLogSet.SaveBytes; the CORE section)
    public byte[]? Markets; // the stations' stock (main world only) and this world's moorings (Game/GameStationSave.cs; the MRKT section)
    public byte[]? Nests; // the wilds' nests cleared or hurt, by site (Game/GameSandboxNests.cs; the NEST section)
    public byte[]? LinkLedger; // the host's link ledger (LinkLedger.SaveBytes; the LINK section), the main world's only
    public string Start = ""; // the story start the world was made with (GameStoryStart.cs; "": the default)
    public string[] FactionNames = []; // player factions by id ("": free; the players' records say who is in which)
    public uint[] FactionColours = []; // by id, with FactionTags, FactionOpen and FactionStances: the FCT2 section (GameSandboxFactions.cs)
    public string[] FactionTags = [];
    public bool[] FactionOpen = [];
    public sbyte[] FactionStances = []; // [a * FactionTable.Max + b]
    public ShipSnap[] Ships = [];
    public int ShipCount;
    public ShipSnap[] AwayShips = []; // ships in other star systems (phase 6 jumps), with their system's name
    public int AwayCount;

    /// <summary>A planetoid map's centre in the World (null: not a planetoid), so a later build that moves the origin can move the save with it.</summary>
    public Vector3? PlanetCentre;


    public double CaptureMs;
    public SaveWriter? Scratch, Head; // (the worker's)

    /// <summary>Room for <paramref name="n"/>; what a pooled array holds doesn't matter (a save overwrites it). Grows by half again so the next save needn't.</summary>
    public static void Grow<T>(ref T[] a, int n)
    {
        if (n > a.Length)
            a = new T[n + n / 2];
    }
}

/// <summary>What the world keeps of a person (docs/sandbox/WORLD-SAVES.md): found again by their saved key or Steam id.</summary>
public sealed class WorldPlayer
{
    public ulong Key, SteamId;
    public string Name = "";
    public bool HasPlace; // alive when last seen: they come back there
    public Vector3 Pos;
    public float Yaw, Pitch, Health;
    public ConstructTool Tool;
    public ushort Held = ConstructParts.None; // the part in the hands (this run's id)
    public (ushort Def, ushort Count)[] Parts = [];
    public (string Key, ushort Count)[] Made = []; // made parts counted in the inventory, by key (an id could be swept while they are away: inventory-run-time-parts.md phase 2)
    public (byte Material, ushort Count)[] Materials = [];
    public CStore Pack = new();
    public string[] Builds = []; // the built weapons in their slots, as text ("": none)
    public bool Spawned; // it has been spawned since it arrived: its place is used up
    public ushort RideBody; // standing in a construct when last seen: its id (stable in a save), and where in its frame (ConstructRideMove.cs)
    public byte RideSeg;
    public Vector3 RideLocal, RideUp;
    public ushort SpaceSeatBody, SpaceSeatPart; // seated in a ship out in space when last seen: they sit there again (there is nowhere to stand)
    public byte Online = 255; // the player id they have now (255: not here)
    public byte Offline = 255; // the owner byte their constructs carry while they're away (255: more people than bytes)
    public byte Faction; // their faction's index in WorldSnapshot.FactionNames + 1 (0: none; GameSandboxFactions.cs)
    public bool FactionLeader;
    public byte FactionRank; // their rank in it (FactionRanks.Player; saved in the FCT2 section)
    public bool Opened; // has been through the survival opening here (GameSandboxOpening.cs; saved in the Opening section)
    public bool Fallen; // dead for good in a permadeath world (GameSandboxDeath.cs; saved in the Fate section)
    public bool Died; // dead when last seen: their next spawn is a respawn, at their checkpoint
    public ushort BunkBody; // their checkpoint: the bunk they last lay in (its construct, stable in a save; 0: none), segment and place in its rest frame
    public byte BunkSeg;
    public Vector3 BunkPos;
    public byte Locator; // their locator marks, two bits each (GameLocator.cs; saved in the Locator section)
    public ushort Firsts; // their milestones for firsts, a bit each (GameMilestones.cs; saved in the Firsts section)
    public byte[] Upgrades = []; // their tool upgrade levels, a byte a ToolStat (ConstructEditsUpgrades.cs; saved in the Tools section)
    public (string Power, long Owed)[] Tabs = []; // what each NPC power owes them, by power name (Game/GameTabs.cs; saved in the Crew section)
    public (string Faction, sbyte Standing)[] NpcStanding = []; // how each NPC faction kind they've met sees them, when not in a player faction (saved in the Crew section)

    public WorldPlayer Copy()
    {
        var c = (WorldPlayer)MemberwiseClone();
        c.Upgrades = (byte[])Upgrades.Clone();
        c.NpcStanding = ((string, sbyte)[])NpcStanding.Clone();
        c.Tabs = ((string, long)[])Tabs.Clone();
        c.Pack = new CStore();
        WorldStores.Copy(Pack, c.Pack);
        return c;
    }
}

/// <summary>A world in play on the host: its save, who has been in it, and the one save running on the worker.</summary>
public sealed class WorldSession
{
    /// <summary>Owner bytes from here up mean someone who is away (player ids stay under <see cref="Game.MaxPlayers"/>; 255: nobody).</summary>
    public const int OfflineBase = Game.MaxPlayers; // (31 away records fit: 224 to 254; later ones read as nobody's while away)

    public string Folder = "";
    public WorldMeta Meta = new();
    public bool HasSave; // the file exists: the world loads from it, the map's constructs don't build
    public bool Applied; // the world stands in the map (loaded, or a new one's set built)
    public bool Live; // play has run since: there is something to save
    public bool SaveAtStart; // a new world: saved as soon as play starts, so the list shows it
    public readonly List<WorldPlayer> Players = new();
    public readonly WorldSnapshot Snapshot = new();
    public Task<string?>? Writing;
    public double NextAutosave;
    public double PlayedBefore, PlayStarted = -1;
    public bool SaveQueued; // (a save asked for while one is on its way)
    public string LastBody = ""; // what the last save measured, for the log

    /// <summary>Their record, found by key or Steam id, or null.</summary>
    public WorldPlayer? Find(ulong key, ulong steam)
    {
        foreach (var p in Players)
            if (p.Online == 255 && (steam != 0 && p.SteamId == steam || key != 0 && p.Key == key))
                return p;
        return null;
    }

    /// <summary>A record for someone new.</summary>
    public WorldPlayer Add(ulong key, ulong steam, string name)
    {
        var r = new WorldPlayer { Key = key, SteamId = steam, Name = name };
        r.Offline = Players.Count + OfflineBase < 255 ? (byte)(Players.Count + OfflineBase) : (byte)255;
        Players.Add(r);
        return r;
    }

    /// <summary>Waits for the save on its way; the reason it failed, or null.</summary>
    public string? Finish()
    {
        if (Writing is not { } t)
            return null;
        Writing = null;
        try
        {
            return t.GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}

/// <summary>Copies of what a store holds, for a snapshot.</summary>
public static class WorldStores
{
    public static void Copy(CStore from, CStore to)
    {
        to.Handle = from.Handle;
        to.Live = from.Live;
        to.SlotCount = from.SlotCount;
        Array.Copy(from.Def, to.Def, CStore.MaxSlots);
        Array.Copy(from.Rot, to.Rot, CStore.MaxSlots);
        Array.Copy(from.Count, to.Count, CStore.MaxSlots);
        Array.Copy(from.Health, to.Health, CStore.MaxSlots);
        to.Amount = from.Amount;
        to.Material = from.Material;
        to.Held = from.Held;
        to.InAmount = from.InAmount;
        to.InMaterial = from.InMaterial;
        to.Blocked = from.Blocked;
        to.JobTicks = from.JobTicks;
        to.JobFull = from.JobFull;
        to.JobAmount = from.JobAmount;
        to.OnBed = from.OnBed;
        to.JobMaterial = from.JobMaterial;
        to.JobDef = from.JobDef; // (a Scrap Breaker's wreck under way: what it draws sinking)
        to.JobCellX = from.JobCellX;
        to.JobCellZ = from.JobCellZ;
        to.MixN = from.MixN;
        if (from.MixN > 0)
        {
            to.MixMat ??= new byte[CStore.MaxMix];
            to.MixAmount ??= new int[CStore.MaxMix];
            Array.Copy(from.MixMat!, to.MixMat, from.MixN);
            Array.Copy(from.MixAmount!, to.MixAmount, from.MixN);
        }
        to.KindN = from.KindN;
        if (from.KindN > 0)
        {
            to.KindDef ??= new ushort[CStore.MaxKinds];
            to.KindCount ??= new int[CStore.MaxKinds];
            Array.Copy(from.KindDef!, to.KindDef, from.KindN);
            Array.Copy(from.KindCount!, to.KindCount, from.KindN);
        }
        ConstructRackPack.Copy(from, to); // (a Piece Rack's columns: where its pieces lie)
    }
}
