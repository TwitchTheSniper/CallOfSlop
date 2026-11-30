using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A Reload Hoist found at the rebuild: the racks it loads, nearest first, and where it takes from. A hoist bolted behind a launcher's
/// mount loads the launcher racks of its assembly nearer to it than to another hoist there (two drums on one mount, a hoist behind
/// each); a hand-off hoist, bolted to a Module Socket plate's back on the ship's side (missile batteries, Sean 2026-11-30), loads the
/// racks of the module fitted to that plate through its hole: the module's magazine racks first, then its launchers. Either takes from
/// the Ordnance Racks bolted to it (its magazine) and from a store chuted into its Chute in.
/// </summary>
public struct CHoist
{
    public const int MaxTargets = 4;
    public ushort Part; // the hoist
    public HoistTargets Targets; // the racks it loads, in the order it fills them
    public byte TargetCount;
    public ushort Plate; // a hand-off hoist's Module Socket plate, or NoPlate
    public byte Idle; // looks left to skip after one found nothing to move (a rebuild makes a new entry, so a change looks at once)
    public byte Doing; // what the move under way takes from (MoveFrom: a rack, a store), so a different move starts its time again
    public ushort Moving; // ...and the weapon kind it times
    public const ushort NoPlate = ushort.MaxValue;
    public readonly ushort Launcher => TargetCount > 0 ? Targets[0] : NoPlate; // (the first rack it loads)

    /// <summary>Adds a rack it loads (false: it has <see cref="MaxTargets"/>).</summary>
    public bool Add(int rack)
    {
        if (TargetCount >= MaxTargets)
            return false;
        Targets[TargetCount++] = (ushort)rack;
        return true;
    }

    public readonly bool Loads(int rack)
    {
        for (var k = 0; k < TargetCount; k++)
            if (Targets[k] == rack)
                return true;
        return false;
    }
}

[System.Runtime.CompilerServices.InlineArray(CHoist.MaxTargets)]
public struct HoistTargets
{
    private ushort _first;
}

public sealed partial class Construct
{
    public CHoist[] Hoists = []; // its Reload Hoists with a launcher (ConstructWorks.Build)
    public int HoistCount;
}


/// <summary>
/// Reload Hoists (docs/sandbox/design/ship-works.md 6): a hoist bolted behind a launcher's mount moves one weapon at a time from its
/// magazine (the Ordnance Racks bolted to it, or a store chuted into it) onto an empty station of a rack it loads, after a time that
/// grows with the square root of the weapon's mass. A hand-off hoist on a Module Socket plate's back does the same for the missile
/// battery fitted to that plate, filling the battery's magazine racks from the ship's side through the socket's hole. It needs power
/// and must be working; it looks a few times a second, on the server, and a move is a structure change (the part comes off the
/// magazine, or out of the store, and goes on the rack, as a hand would hang it). The hoist's own <see cref="CPart.Cool"/> holds the
/// ticks left of the move under way (0: none), so it lives through the rebuild; when it runs out the hoist makes the move it finds then.
/// </summary>
public static class ConstructHoists
{
    public const int LookEvery = World.TickRate / 4; // ticks between a hoist's looks
    public const int IdleLooks = 8; // looks a hoist skips after one that found nothing to move (2 s)
    public const string ChutePort = "Chute in", HandPort = "Chute out"; // (a store chuted into it is part of its magazine; its out, chuted into a Module Socket's Chute A, hands missiles up to the battery there)

    /// <summary>A move a hoist can make: the weapon (a part on one of its racks, or a kind in its store's slot or kinds) and the station it goes to.</summary>
    public struct Move
    {
        public int Weapon; // the part on a magazine rack, or -1: from the store
        public int Store, Slot; // the store part and its slot (-1: a kind of its parts)
        public ConstructPartDef Def;
        public int Rack, Socket; // where it goes
        public Vector3 At;
        public byte Rot;
    }

    /// <summary>Server, each tick: every few ticks, each body's hoists look and move.</summary>
    public static void Step(ConstructWorld world)
    {
        if (++world.HoistTicks < LookEvery)
            return;
        world.HoistTicks = 0;
        var bodies = world.Bodies;
        for (var ci = 0; ci < bodies.Count; ci++)
        {
            var c = bodies[ci];
            if (c.HoistCount == 0)
                continue;
            if (c.Dirty)
                c.Rebuild();
            for (var k = 0; k < c.HoistCount; k++)
                if (StepHoist(world, c, ref c.Hoists[k]))
                    break; // (the parts were renumbered: the rest look next time)
        }
    }

    /// <summary>Is the hoist working and powered (as every electric part: a battery's links reach it and the power is on, or the construct isn't electrical)?</summary>
    public static bool Powered(Construct c, int part) => c.Parts[part].Working && ConstructPower.On(c, part);

    /// <summary>One hoist's look. True when it moved a weapon (the body's parts changed).</summary>
    private static bool StepHoist(ConstructWorld world, Construct c, ref CHoist h)
    {
        ref var hp = ref c.Parts[h.Part];
        if (h.Idle > 0)
        {
            h.Idle--; // (the magazine, the racks and what's in their way change through a rebuild, which makes a new entry: a repair or a re-powered rack waits this long)
            return false;
        }
        if (!Powered(c, h.Part))
        {
            hp.Cool = 0; // (it can't: a move under way starts again)
            return false;
        }
        if (!Next(world, c, h, out var mv))
        {
            hp.Cool = 0;
            h.Idle = IdleLooks; // (nothing to move: the search is a room check a weapon a station, so it waits for a change)
            return false;
        }
        if (hp.Cool == 0)
        {
            hp.Cool = (ushort)Math.Clamp((int)MathF.Round(Seconds(mv.Def) * World.TickRate), LookEvery + 1, ushort.MaxValue);
            return false;
        }
        if (hp.Cool > LookEvery)
        {
            hp.Cool -= LookEvery;
            return false;
        }
        hp.Cool = 0;
        return Make(world, c, mv);
    }

    /// <summary>A move's time (s): ShipWorks.json's hoistSeconds for a weapon of hoistMass, growing with the square root of the mass.</summary>
    public static float Seconds(ConstructPartDef weapon)
    {
        var t = ShipWorks.Current;
        return t.HoistSeconds * MathF.Sqrt(MathF.Max(1, weapon.Mass) / t.HoistMass);
    }

    /// <summary>
    /// The hoist's next move: for each rack it loads in turn, the first weapon of its magazine (its racks, then its store) that it can
    /// lift and that fits an empty station of that rack.
    /// </summary>
    public static bool Next(ConstructWorld world, Construct c, in CHoist h, out Move mv)
    {
        mv = default;
        var serves = c.DefOf(h.Part).WorksServes;
        var store = StoreIn(world, c, h.Part);
        var st = store >= 0 ? world.StoreOf(c, store) : null;
        Span<ushort> held = stackalloc ushort[ConstructOrdnance.MaxHeld];
        Span<int> tried = stackalloc int[MaxTried]; // (kinds that found no station on this rack: StationFor walks the body's parts a station, so a magazine of one missile kind costs one walk, not one a missile)
        for (var t = 0; t < h.TargetCount; t++)
        {
            int rack = h.Targets[t];
            if ((uint)rack >= (uint)c.PartCount || !c.Parts[rack].Working)
                continue;
            var nTried = 0;
            for (var e = c.FirstLink(h.Part); e >= 0; e = c.NextLink(e))
            {
                var mag = c.OtherEnd(e);
                if (h.Loads(mag) || c.DefOf(mag).Logic != CLogic.BombRack || !c.Parts[mag].Working)
                    continue;
                var n = ConstructOrdnance.Held(c, mag, held);
                for (var j = 0; j < n; j++)
                {
                    var d = c.DefOf(held[j]);
                    if (d.Mass <= serves && Try(c, rack, d, tried, ref nTried, ref mv))
                    {
                        (mv.Weapon, mv.Store, mv.Slot, mv.Def, mv.Rack) = (held[j], -1, -1, d, rack);
                        return true;
                    }
                }
            }
            if (st == null)
                continue;
            for (var k = 0; k < st.SlotCount; k++)
                if (st.Count[k] > 0 && ConstructParts.Get(st.Def[k]) is { } d && Liftable(d, serves) && Try(c, rack, d, tried, ref nTried, ref mv))
                {
                    (mv.Weapon, mv.Store, mv.Slot, mv.Def, mv.Rack) = (-1, store, k, d, rack);
                    return true;
                }
            for (var k = 0; k < st.KindN; k++)
                if (st.KindCount![k] > 0 && ConstructParts.Get(st.KindDef![k]) is { } d && Liftable(d, serves) && Try(c, rack, d, tried, ref nTried, ref mv))
                {
                    (mv.Weapon, mv.Store, mv.Slot, mv.Def, mv.Rack) = (-1, store, -1, d, rack);
                    return true;
                }
        }
        return false;
    }

    private const int MaxTried = 8;

    /// <summary>A free station on the rack for a weapon of this kind, skipping a kind that already found none on it this look (past <see cref="MaxTried"/> kinds it asks again).</summary>
    private static bool Try(Construct c, int rack, ConstructPartDef d, Span<int> tried, ref int nTried, ref Move mv)
    {
        for (var i = 0; i < nTried; i++)
            if (tried[i] == d.Id)
                return false;
        if (ConstructOrdnance.StationFor(c, rack, d, out mv.Socket, out mv.At, out mv.Rot))
            return true;
        if (nTried < tried.Length)
            tried[nTried++] = d.Id;
        return false;
    }

    /// <summary>A stored part the hoist can hang on a rack: ordnance with a lug, no heavier than it lifts.</summary>
    private static bool Liftable(ConstructPartDef d, float serves) => d.IsOrdnance && d.Mass <= serves && ConstructOrdnance.LugOf(d) >= 0;

    /// <summary>The store chuted into the hoist's Chute in (a fed link from a store of the ship), or -1.</summary>
    public static int StoreIn(ConstructWorld world, Construct c, int hoist)
    {
        for (var k = 0; k < c.RouteCount; k++)
        {
            ref readonly var r = ref c.Routes[k];
            if (r.Type == RouteType.Chute && r.To == hoist && r.FedEnd && r.Source < c.PartCount && r.Source != hoist && world.StoreOf(c, r.Source) != null)
                return r.Source;
        }
        return -1;
    }

    /// <summary>The weapons in a hoist's magazine racks (their held parts; its store's are <see cref="InStore"/>).</summary>
    public static int InMagazine(Construct c, in CHoist h)
    {
        var count = 0;
        Span<ushort> held = stackalloc ushort[ConstructOrdnance.MaxHeld];
        for (var e = c.FirstLink(h.Part); e >= 0; e = c.NextLink(e))
        {
            var mag = c.OtherEnd(e);
            if (!h.Loads(mag) && c.DefOf(mag).Logic == CLogic.BombRack && c.Parts[mag].Working)
                count += ConstructOrdnance.Held(c, mag, held);
        }
        return count;
    }

    /// <summary>The ordnance a hoist could lift in the store chuted into it.</summary>
    public static int InStore(ConstructWorld world, Construct c, int hoist)
    {
        var store = StoreIn(world, c, hoist);
        if (store < 0 || world.StoreOf(c, store) is not { } st)
            return 0;
        var serves = c.DefOf(hoist).WorksServes;
        var n = 0;
        for (var k = 0; k < st.SlotCount; k++)
            if (st.Count[k] > 0 && ConstructParts.Get(st.Def[k]) is { } d && Liftable(d, serves))
                n += st.Count[k];
        for (var k = 0; k < st.KindN; k++)
            if (st.KindCount![k] > 0 && ConstructParts.Get(st.KindDef![k]) is { } d && Liftable(d, serves))
                n += st.KindCount[k];
        return n;
    }

    /// <summary>
    /// The weapon goes on the rack's station (a new part: from a magazine rack its health and paint kept) and comes off the magazine
    /// rack, or out of the store.
    /// </summary>
    private static bool Make(ConstructWorld world, Construct c, in Move mv)
    {
        var def = mv.Def;
        var lug = ConstructOrdnance.LugOf(def);
        var i = world.AddPart(c, def, mv.At, mv.Rot, c.Parts[mv.Rack].Seg);
        if (i < 0)
            return false;
        world.AddLink(c, mv.Rack, mv.Socket, i, lug);
        if (mv.Weapon >= 0)
        {
            c.Parts[i].Health = c.Parts[mv.Weapon].Health;
            c.Parts[i].Paint = c.Parts[mv.Weapon].Paint;
            world.RemovePart(c, mv.Weapon); // (the new part, last, moves down one)
        }
        else if (mv.Slot >= 0)
            world.TakeOut(c, mv.Store, mv.Slot);
        else if (world.StoreOf(c, mv.Store) is { } st)
            world.TakeKind(st, def.Id, 1);
        c.Wake();
        return true;
    }

    /// <summary>
    /// After the module sockets' rebuild (ModuleSockets.Build): a Reload Hoist whose Chute out is linked into a Module Socket plate's
    /// chute coupling (its Chute A) is a hand-off hoist for the module fitted there (missile batteries, Sean 2026-11-30: the ship's
    /// side passes missiles up through the socket's hole), loading its racks, the module's magazine racks (racks bolted to a hoist of
    /// its own) before its launchers. The hoist stands beside the socket's room, on the ship. Bounded: a pass over the links, and over
    /// the parts only for a plate that has one.
    /// </summary>
    public static void Handoffs(Construct c)
    {
        if (c.ModSockets.Length == 0)
            return;
        for (var r = 0; r < c.RouteCount; r++)
        {
            ref readonly var rt = ref c.Routes[r];
            if (rt.Type != RouteType.Chute || rt.Parent != CRoute.NoParent || rt.From >= c.PartCount || rt.To >= c.PartCount
                || c.DefOf(rt.From).WorksKind != WorksKind.Hoist || c.DefOf(rt.To).ModPart != ModPart.Socket || Of(c, rt.From) >= 0)
                continue;
            var s = -1;
            for (var k = 0; k < c.ModSockets.Length && s < 0; k++)
                if (c.ModSockets[k].Plate == rt.To)
                    s = k;
            if (s < 0)
                continue;
            var module = c.ModSockets[s].Module;
            var h = new CHoist { Part = rt.From, Plate = rt.To };
            if (module >= 0 && c.ModuleOf is { } of)
                for (var pass = 0; pass < 2; pass++)
                    for (var i = 0; i < c.PartCount && i < of.Length; i++)
                        if (of[i] == module && c.DefOf(i).Logic == CLogic.BombRack && OnAHoist(c, i) == (pass == 0) && !h.Add(i))
                            Caps.Hit("racks a hand-off hoist loads", CHoist.MaxTargets);
            if (c.Hoists.Length == c.HoistCount)
                Array.Resize(ref c.Hoists, Math.Max(2, c.HoistCount * 2));
            c.Hoists[c.HoistCount++] = h;
        }
    }

    /// <summary>Is the rack bolted to a Reload Hoist (a hoist's magazine)?</summary>
    private static bool OnAHoist(Construct c, int rack)
    {
        for (var e = c.FirstLink(rack); e >= 0; e = c.NextLink(e))
            if (c.DefOf(c.OtherEnd(e)).WorksKind == WorksKind.Hoist)
                return true;
        return false;
    }

    /// <summary>The hoist's look line: what it serves, the racks it loads and its magazine, and why it waits.</summary>
    public static string Look(ConstructWorld? world, Construct c, int part, string wrecked, string? action)
    {
        var d = c.DefOf(part);
        var k = Of(c, part);
        if (k < 0)
            return SandboxKeys.Line(d.Name, SandboxKeys.Join($"lifts {d.WorksServes:0} kg", wrecked), "no rack to load: bolt it behind a Hull Mount a launcher rack is on, or chute its Chute out into the Chute A of a Module Socket a missile battery is on", action);
        var h = c.Hoists[k];
        var mag = InMagazine(c, h);
        var stored = world != null ? InStore(world, c, part) : 0;
        var what = h.Plate != CHoist.NoPlate ? "the battery on its socket" : h.TargetCount > 0 ? $"the {c.DefOf(h.Launcher).Name}" : "its racks";
        var state = !c.Parts[part].Working ? ""
            : h.TargetCount == 0 ? (h.Plate != CHoist.NoPlate ? "no missile battery on its socket" : "no launcher on its mount")
            : !Powered(c, part) ? "no power"
            : mag + stored == 0 ? "its magazine is empty: hang weapons on the racks bolted to it, or chute a store of them into it"
            : world != null && Next(world, c, h, out var mv) ? $"loading {what} ({Seconds(mv.Def):0} s a load)"
            : $"{what} is full";
        return SandboxKeys.Line(d.Name, SandboxKeys.Join($"lifts {d.WorksServes:0} kg, {mag + stored} in its magazine", wrecked), state, action);
    }

    /// <summary>The hoist entry of part <paramref name="part"/>, or -1.</summary>
    public static int Of(Construct c, int part)
    {
        for (var k = 0; k < c.HoistCount; k++)
            if (c.Hoists[k].Part == part)
                return k;
        return -1;
    }
}
