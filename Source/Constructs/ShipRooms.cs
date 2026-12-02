using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// One design body's room air at run time (docs/sandbox/PRESSURE.md): the gas in each compartment of its <see cref="AirLayout"/>, the
/// part each way's leaf or glass is, the holes shot in each compartment's shell. The server steps it (<see cref="ShipRooms.Step"/>);
/// a joined client holds what the server last told it (<see cref="CBodyKind.Air"/>) for its own breath and HUD.
/// </summary>
public sealed class RoomAir
{
    public AirLayout L = null!;
    public float[] Gas = []; // kg in each compartment
    public float[] Before = []; // each compartment's density at the last step (the bulkheads' rate)
    public float[] Hole = []; // m2 shot through each compartment's shell (its parts' Hole settings, a wrecked shell part ShipRooms.Wrecked)
    public float[] Sent = []; // server: each compartment's density as last sent
    public short[] WayPart = [], WayPart2 = []; // each way's leaf or glass part (-1: none named, or gone: open)
    public bool[] WayNamed = [], WayNamed2 = [];
    public long[] ForcedAt = []; // ms each way's door was last forced open (the bulkheads leave it a while)
    public short[] Anchor = []; // each compartment's first shell part: its gas rides in that part's AirGas setting (saves)
    public short[] PartComp = []; // each part's compartment when it is a shell part, else -1
    public int[] Root = []; // scratch: the step's groups
    public float[] GroupOut = []; // scratch
    public float[] Open = []; // scratch: each way's open area this step
    public float[] Out = []; // scratch: each compartment's open area straight out of the ship this step, but its meshes' own leak
    public bool Asleep, NetDirty;
    public int Quiet;
    public long SentAt; // ms
    public float Owed; // kg of the stock used and not yet taken (under one unit)
    public float Filling; // kg/s the life support put in at the last step
    public int Cycle = -1, CycleComp = -1, CycleDoor = -1; // a door being cycled: its way, the compartment pumped, the door part
    public float CycleTo; // kg/m3 it is pumped to
    public long CycleUntil;
    public int ForceWay = -1;
    public long ForceAt;
    public string? Alarm; // server: a notice for everyone aboard (the game hands it out once a second)

    public float Pressure(int k) => (uint)k < (uint)Gas.Length ? Gas[k] / L.Rooms[k].Volume / ShipRooms.Rho0 : 0;
}

/// <summary>
/// Pressurised rooms (Karl, 2026-11-29; docs/sandbox/PRESSURE.md): the air in a Ship Designer ship's compartments, venting through
/// its holes, open doors, shattered windows and its meshes' own leaks (<see cref="DesignAirLeaks"/>), refilled from the ship's air stock
/// (ShipAir.cs, in kg) by a working Life Support Unit. A door won't open against pressure: F cycles it (the life support pumps the side
/// it can to match), F again within <see cref="ForceMs"/> forces it. A compartment losing pressure fast shuts its doors.
/// Near people a body steps ten times a second, spread over the ticks by body; out of everyone's reach every <see cref="FarSeconds"/> by
/// the same exact rule, so a far ship's leaks, holes and stock come out the same.
/// </summary>
public static class ShipRooms
{
    public const float Rho0 = 1.204f; // kg/m3: air at sea level, 20 C
    public const float Choke = 119f; // kg/s per m2 per kg/m3: choked flow through a hole, discharge 0.6 (k = Choke * A / V)
    public const float BreathAtm = 0.3f; // a room thinner than this can't be breathed
    public const float DoorAtm = 0.05f; // a door won't open across more than this
    public const float FillPerRoom = 0.6f, FillMax = 3f, PumpRate = 3f; // kg/s: the life support's fill, each compartment and in all; a cycle's pump
    public const float Damper = 0.005f; // m2: a compartment group open to outside past this isn't filled (its dampers shut)
    public const float AlarmRate = 0.005f; // atm/s: a compartment losing air out of the ship faster shuts its doors
    public const float HolePerDamage = 0.0004f, Wrecked = 4f, MaxHole = 4f; // m2 a point of damage to a shell holes it; a wrecked shell
    public const float PumpDownMax = 60f; // m3: a door out isn't cycled from a compartment bigger than this (it would pump the whole room down)
    public const int StepEvery = 6, FarSeconds = 5, ForceMs = 4000, CycleMs = 60000, ForcedMs = 15000;
    public const float NearReach = 400f;
    public const float KgPerUnit = ShipAir.Kg; // the ship's air stock's unit (ShipAir.cs)
    internal static float? TestOutside; // --design-check --air: the air outside as if in space (0), wherever the check stands it

    // ---- Build -----------------------------------------------------------------------------------------------------------------

    /// <summary>With the caches: the body's compartments from its design (null: not a design, or one with no rooms), its gas kept across rebuilds.</summary>
    public static void Build(Construct c)
    {
        if (!c.HasDesign || DesignHash(c) is not { } hash || DesignParts.AirOf(hash) is not { } L || L.Rooms.Length == 0)
        {
            c.RoomAir = null;
            return;
        }
        var R = c.RoomAir;
        var fresh = R == null || R.L != L;
        if (fresh)
        {
            var n = L.Rooms.Length;
            var w = L.Ways.Length;
            R = new RoomAir
            {
                L = L, Gas = new float[n], Before = new float[n], Hole = new float[n], Sent = new float[n], Anchor = new short[n],
                WayPart = new short[w], WayPart2 = new short[w], WayNamed = new bool[w], WayNamed2 = new bool[w], ForcedAt = new long[w],
                Root = new int[n], GroupOut = new float[n], Open = new float[w], Out = new float[n],
            };
            for (var i = 0; i < w; i++)
                (R.WayNamed[i], R.WayNamed2[i]) = (L.Ways[i].Element != null, L.Ways[i].Element2 != null);
            c.RoomAir = R;
        }
        var parts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < c.PartCount; i++)
            if (ElementOf(c.Parts[i].D) is { } el)
                parts.TryAdd(el, i);
        for (var i = 0; i < L.Ways.Length; i++)
        {
            R!.WayPart[i] = (short)(L.Ways[i].Element is { } a && parts.TryGetValue(a, out var pa) ? pa : -1);
            R.WayPart2[i] = (short)(L.Ways[i].Element2 is { } b && parts.TryGetValue(b, out var pb) ? pb : -1);
        }
        if (R!.PartComp.Length != c.PartCount)
            R.PartComp = new short[c.PartCount];
        Array.Fill(R.PartComp, (short)-1);
        Array.Fill(R.Anchor, (short)-1);
        foreach (var (el, comp) in L.ShellOf)
            if (parts.TryGetValue(el, out var i))
            {
                R.PartComp[i] = (short)comp;
                if (R.Anchor[comp] < 0)
                    R.Anchor[comp] = (short)i;
            }
        Holes(c, R);
        for (var k = 0; k < L.Rooms.Length && fresh; k++)
        {
            var saved = R.Anchor[k] >= 0 ? ConstructConfig.Get(c.Parts[R.Anchor[k]], c.Parts[R.Anchor[k]].D, CfgKey.AirGas, -1) : -1;
            R.Gas[k] = saved >= 0 ? saved : Rho0 * L.Rooms[k].Volume; // (a new ship comes full)
            R.Before[k] = R.Gas[k] / L.Rooms[k].Volume;
            R.Sent[k] = -1;
        }
        R.Asleep = false;
        R.Quiet = 0;
        R.NetDirty = true;
    }

    /// <summary>The hash of the design the body's parts are made of, or null.</summary>
    public static string? DesignHash(Construct c)
    {
        for (var i = 0; i < c.PartCount; i++)
            if (DesignParts.IsDesign(c.Parts[i].D) && c.Parts[i].D.Name is var nm && nm.Length > DesignParts.Prefix.Length + 18)
                return nm.Substring(DesignParts.Prefix.Length, 16);
        return null;
    }

    private static string? ElementOf(ConstructPartDef d) => DesignParts.ElementIdOf(d); // (an element with holes cut in it is still its element: DesignParts.Cuts.cs)

    /// <summary>Each compartment's holes again from its shell parts' settings and wrecks.</summary>
    private static void Holes(Construct c, RoomAir R)
    {
        Array.Clear(R.Hole);
        for (var i = 0; i < R.PartComp.Length && i < c.PartCount; i++)
        {
            int k = R.PartComp[i];
            if (k < 0)
                continue;
            ref readonly var p = ref c.Parts[i];
            R.Hole[k] += p.Broken ? Wrecked : ConstructConfig.Get(p, p.D, CfgKey.Hole, 0);
        }
    }

    // ---- Damage ----------------------------------------------------------------------------------------------------------------

    /// <summary>Server: part <paramref name="part"/> took <paramref name="taken"/> damage: a shell part is holed by it.</summary>
    public static void Hit(Construct c, int part, float taken)
    {
        if (c.RoomAir is not { } R || (uint)part >= (uint)R.PartComp.Length || R.PartComp[part] < 0 || taken <= 0)
            return;
        ref var p = ref c.Parts[part];
        var s = p.D.CfgSlot[(int)CfgKey.Hole];
        if (s < 0)
            return;
        p.Cfg[s] = MathF.Min(MaxHole, p.Cfg[s] + taken * HolePerDamage);
        Holes(c, R);
        R.Asleep = false;
        R.Quiet = 0;
    }

    /// <summary>Something that moves air happened (a door started, a part changed): step the body again.</summary>
    public static void Wake(Construct c)
    {
        if (c.RoomAir is { } R)
        {
            R.Asleep = false;
            R.Quiet = 0;
        }
    }

    // ---- The step --------------------------------------------------------------------------------------------------------------

    /// <summary>Server, every tick: the design bodies whose turn it is.</summary>
    public static void Step(ConstructWorld world, ref int ticks)
    {
        ticks++;
        var bodies = world.Bodies;
        for (var b = 0; b < bodies.Count; b++)
        {
            var c = bodies[b];
            if (c.RoomAir is not { } R)
                continue;
            var turn = ticks + c.Id;
            if (turn % StepEvery != 0)
                continue;
            float dt = StepEvery * World.TickDt;
            if (!Near(world, c))
            {
                if (turn % (FarSeconds * World.TickRate) != 0)
                    continue;
                dt = FarSeconds;
            }
            else if (R.Asleep && turn % (2 * World.TickRate) != 0)
                continue; // (asleep: looked at every 2 s, in case the air outside changed)
            StepBody(world, c, R, dt);
        }
    }

    /// <summary>--design-check --air: the mean cost of one body's step (ms) and what it allocates (bytes) over <paramref name="n"/> steps.</summary>
    internal static (double Ms, long Bytes) TimeStep(ConstructWorld world, Construct c, int n)
    {
        if (c.RoomAir is not { } R)
            return (0, 0);
        StepBody(world, c, R, StepEvery * World.TickDt);
        var b0 = GC.GetAllocatedBytesForCurrentThread();
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var k = 0; k < n; k++)
            StepBody(world, c, R, StepEvery * World.TickDt);
        var ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds / n;
        return (ms, GC.GetAllocatedBytesForCurrentThread() - b0);
    }

    private static bool Near(ConstructWorld world, Construct c)
    {
        var com = c.WorldCom;
        var reach = NearReach + c.Radius;
        for (var k = 0; k < world.PlayerSpotCount; k++)
            if (Vector3.DistanceSquared(world.PlayerSpots[k], com) <= reach * reach)
                return true;
        return false;
    }

    /// <summary>The density of the air outside the body (kg/m3): none in vacuum.</summary>
    public static float Outside(Construct c)
    {
        if (TestOutside is { } t)
            return t;
        var at = c.WorldCom;
        return Eva.Vacuum(at) ? 0 : Rho0 * ConstructAir.Density(at);
    }

    private static void StepBody(ConstructWorld world, Construct c, RoomAir R, float dt)
    {
        var L = R.L;
        var n = L.Rooms.Length;
        var outside = Outside(c);
        var moved = 0f;
        // What each way has open now.
        Array.Copy(R.Hole, R.Out, n);
        for (var i = 0; i < L.Ways.Length; i++)
        {
            R.Open[i] = OpenArea(c, R, i);
            if (L.Ways[i].B < 0 && i != R.Cycle)
                R.Out[L.Ways[i].A] += R.Open[i];
        }
        // The air through each way, then out through each compartment's leaks and holes: each an exact exponential (stable at a far body's 5 s).
        for (var i = 0; i < L.Ways.Length; i++)
        {
            var A = R.Open[i];
            if (A <= 0)
                continue;
            var w = L.Ways[i];
            moved += w.B < 0 ? Out(R, w.A, A, outside, dt) : Pair(R, w.A, w.B, A, dt);
        }
        // Spider cuts (ShellCutter.cs): a kerf leaking while it is cut, a cut hole once its plug is out; out of the ship, or into the next room.
        for (var i = 0; i < c.SpiderCutCount; i++)
        {
            ref readonly var k = ref c.SpiderCuts![i];
            if (k.Kerf <= 0 || k.CompIn >= n || k.CompOut >= n || k.CompIn == k.CompOut)
                continue;
            if (k.CompIn >= 0 && k.CompOut >= 0)
                moved += Pair(R, k.CompIn, k.CompOut, k.Kerf, dt);
            else
            {
                var a = Math.Max(k.CompIn, k.CompOut);
                R.Out[a] += k.Kerf;
                moved += Out(R, a, k.Kerf, outside, dt);
            }
        }
        for (var k = 0; k < n; k++)
            if (Leaks(R, k) is var A and > 0)
                moved += Out(R, k, A, outside, dt);
        // The life support: fills each compartment whose group isn't open to outside, from the stock.
        var air = ShipAir.AirBody(world, c);
        var works = air != null && ShipAir.Pressurised(air);
        R.Filling = 0;
        if (works)
        {
            Groups(R, c);
            var budget = FillMax * dt;
            for (var k = 0; k < n && budget > 0; k++)
            {
                var V = L.Rooms[k].Volume;
                var want = Rho0 * V - R.Gas[k];
                if (want <= 0.0005f * V || R.GroupOut[Find(R, k)] > Damper || k == R.CycleComp)
                    continue;
                var m = MathF.Min(MathF.Min(want, FillPerRoom * dt), budget);
                R.Gas[k] += m;
                budget -= m;
                R.Filling += m / dt;
                moved += m / V;
                Bill(world, air!, R, m);
            }
        }
        StepCycle(world, c, R, air, works, dt, ref moved);
        // Bulkheads: a compartment losing air out of the ship fast (a hole, a shattered window, a door forced open) shuts its doors into
        // the rest (pressure doors: they need nothing of the life support). Air moving between rooms, or its meshes' own leak, doesn't.
        for (var k = 0; k < n; k++)
        {
            var rho = R.Gas[k] / L.Rooms[k].Volume;
            R.Before[k] = rho;
            var rate = Choke * R.Out[k] * (rho - outside) / L.Rooms[k].Volume / Rho0; // atm/s
            if (rate > AlarmRate && k != R.CycleComp)
                Bulkheads(world, c, R, k);
        }
        // Sleep, the save and the wire.
        R.Quiet = moved < 1e-5f && R.Cycle < 0 ? R.Quiet + 1 : 0;
        R.Asleep = R.Quiet >= 3;
        for (var k = 0; k < n; k++)
        {
            if (R.Anchor[k] >= 0 && R.Anchor[k] < c.PartCount)
            {
                ref var p = ref c.Parts[R.Anchor[k]];
                var s = p.D.CfgSlot[(int)CfgKey.AirGas];
                if (s >= 0)
                    p.Cfg[s] = R.Gas[k];
            }
            if (MathF.Abs(R.Gas[k] / L.Rooms[k].Volume - R.Sent[k]) > 0.002f * Rho0)
                R.NetDirty = true;
        }
    }

    /// <summary>A compartment's leaks to outside other than its ways: its meshes' own (the leak rays) and its holes.</summary>
    private static float Leaks(RoomAir R, int k) => (R.L.LeaksDone ? R.L.Leak[k] : 0) + R.Hole[k];

    private static float Pair(RoomAir R, int a, int b, float A, float dt)
    {
        float Va = R.L.Rooms[a].Volume, Vb = R.L.Rooms[b].Volume;
        var d = R.Gas[a] / Va - R.Gas[b] / Vb;
        if (MathF.Abs(d) < 1e-7f)
            return 0;
        var inv = 1 / Va + 1 / Vb;
        var m = d * (1 - MathF.Exp(-Choke * A * inv * dt)) / inv;
        R.Gas[a] -= m;
        R.Gas[b] += m;
        return MathF.Abs(m) * inv;
    }

    private static float Out(RoomAir R, int a, float A, float outside, float dt)
    {
        var V = R.L.Rooms[a].Volume;
        var d = R.Gas[a] / V - outside;
        if (MathF.Abs(d) < 1e-7f)
            return 0;
        var m = d * V * (1 - MathF.Exp(-Choke * A / V * dt));
        R.Gas[a] = MathF.Max(0, R.Gas[a] - m);
        return MathF.Abs(m) / V;
    }

    /// <summary>How much of way <paramref name="i"/> is open (m2): a door by how far its leaf (and the leaf in series) is open, glass once it's gone.</summary>
    public static float OpenArea(Construct c, RoomAir R, int i)
    {
        var w = R.L.Ways[i];
        switch (w.Kind)
        {
            case AirWayKind.Open:
                return w.Area;
            case AirWayKind.Glass:
                return R.L is { LeaksDone: true, GlassSeen: { } seen } && !seen[i] ? 0 : !R.WayNamed[i] || Gone(c, R.WayPart[i]) ? w.Area : 0;
            case AirWayKind.Joint:
                return w.Area * JointOpen(c, R.WayPart[i]);
            default:
                var f = R.WayNamed[i] ? LeafOpen(c, R.WayPart[i]) : 1;
                if (R.WayNamed2[i])
                    f = w.Side ? (f + LeafOpen(c, R.WayPart2[i])) * 0.5f : MathF.Min(f, LeafOpen(c, R.WayPart2[i])); // (two leaves side by side: half each)
                return w.Area * f;
        }
    }

    /// <summary>How far a stowed deck on its joint is out of its opening: shut at its stowed end, open past a few centimetres (or degrees).</summary>
    private static float JointOpen(Construct c, int part)
    {
        if (Gone(c, part))
            return 1;
        var seg = c.Parts[part].Seg;
        if (seg == 0 || seg > c.JointCount)
            return 0;
        ref readonly var j = ref c.Joints[seg - 1];
        return Math.Clamp((MathF.Abs(j.Angle - j.Min) - 0.02f) / 0.3f, 0, 1);
    }

    private static bool Gone(Construct c, int part) => part < 0 || part >= c.PartCount || c.Parts[part].Broken;

    private static float LeafOpen(Construct c, int part)
    {
        if (Gone(c, part))
            return 1;
        var k = c.DoorOf(part);
        return k < 0 ? 0 : ConstructDoors.OpenFraction(c, k, byTicks: true);
    }

    private static int Find(RoomAir R, int k)
    {
        while (R.Root[k] != k)
            k = R.Root[k] = R.Root[R.Root[k]];
        return k;
    }

    /// <summary>The compartments joined by open ways, and each group's open area to outside.</summary>
    private static void Groups(RoomAir R, Construct c)
    {
        var L = R.L;
        for (var k = 0; k < L.Rooms.Length; k++)
            (R.Root[k], R.GroupOut[k]) = (k, 0);
        for (var i = 0; i < L.Ways.Length; i++)
            if (R.Open[i] > Damper && L.Ways[i].B >= 0)
                R.Root[Find(R, L.Ways[i].A)] = Find(R, L.Ways[i].B);
        for (var i = 0; i < c.SpiderCutCount; i++)
            if (c.SpiderCuts![i] is { Kerf: > Damper, CompIn: >= 0, CompOut: >= 0 } k && k.CompIn < L.Rooms.Length && k.CompOut < L.Rooms.Length)
                R.Root[Find(R, k.CompIn)] = Find(R, k.CompOut); // (a Spider's cut hole through a room's wall: ShellCutter.cs)
        for (var k = 0; k < L.Rooms.Length; k++)
            R.GroupOut[Find(R, k)] += Leaks(R, k);
        for (var i = 0; i < L.Ways.Length; i++)
            if (L.Ways[i].B < 0)
                R.GroupOut[Find(R, L.Ways[i].A)] += R.Open[i];
        for (var i = 0; i < c.SpiderCutCount; i++)
        {
            ref readonly var k = ref c.SpiderCuts![i];
            if (k.Kerf <= Damper || k.CompIn >= L.Rooms.Length || k.CompOut >= L.Rooms.Length || k.CompIn == k.CompOut)
                continue;
            if (k.CompIn < 0 || k.CompOut < 0)
                R.GroupOut[Find(R, Math.Max(k.CompIn, k.CompOut))] += k.Kerf;
        }
    }

    /// <summary>The air volume of compartment <paramref name="k"/>'s group (the compartments open to it: <see cref="Groups"/> first).</summary>
    private static float GroupVolume(RoomAir R, int k)
    {
        var g = Find(R, k);
        var v = 0f;
        for (var j = 0; j < R.L.Rooms.Length; j++)
            if (Find(R, j) == g)
                v += R.L.Rooms[j].Volume;
        return v;
    }

    /// <summary>The stock pays for <paramref name="kg"/> of air (whole units of <see cref="KgPerUnit"/> as they add up).</summary>
    private static void Bill(ConstructWorld world, Construct air, RoomAir R, float kg)
    {
        R.Owed += kg;
        if (R.Owed < KgPerUnit)
            return;
        var units = (int)(R.Owed / KgPerUnit);
        R.Owed -= units * KgPerUnit;
        ShipAir.Take(world, air, units);
    }

    // ---- Doors -----------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Server, F opening door part <paramref name="door"/>: null when it may open; else why not. Across more than <see cref="DoorAtm"/>
    /// it cycles (the life support pumps one side to match, then opens it) or says why it can't; F again within <see cref="ForceMs"/>
    /// forces it (and the bulkheads leave it a while).
    /// </summary>
    public static string? Refuse(ConstructWorld world, Construct c, int door, bool mayForce = true)
    {
        if (c.RoomAir is not { } R)
            return null;
        var L = R.L;
        var outside = Outside(c);
        var ms = Environment.TickCount64;
        var dk = c.DoorOf(door);
        for (var i = 0; i < L.Ways.Length; i++)
        {
            if (L.Ways[i].Kind != AirWayKind.Door || !(R.WayPart[i] >= 0 && c.DoorOf(R.WayPart[i]) == dk || R.WayPart2[i] >= 0 && c.DoorOf(R.WayPart2[i]) == dk))
                continue;
            var w = L.Ways[i];
            var ra = R.Gas[w.A] / L.Rooms[w.A].Volume;
            var rb = w.B < 0 ? outside : R.Gas[w.B] / L.Rooms[w.B].Volume;
            var dp = MathF.Abs(ra - rb) / Rho0;
            if (dp < DoorAtm)
                continue;
            if (mayForce && R.ForceWay == i && ms - R.ForceAt < ForceMs)
            {
                R.ForceWay = -1;
                R.ForcedAt[i] = ms;
                if (R.Cycle == i)
                    EndCycle(R);
                world.Events.Add($"construct {c.Id}: {w.Name} of {L.Rooms[w.A].Name} forced open across {dp:0.00} atm");
                return null;
            }
            if (mayForce)
                (R.ForceWay, R.ForceAt) = (i, ms);
            var force = mayForce ? "; F again to force it" : "";
            var here = $"{L.Rooms[w.A].Name} {ra / Rho0:0.00} atm, {(w.B < 0 ? "outside" : L.Rooms[w.B].Name)} {rb / Rho0:0.00}";
            if (R.Cycle == i)
                return $"cycling ({here})" + force;
            var air = ShipAir.AirBody(world, c);
            if (air == null || !ShipAir.Pressurised(air))
                return $"won't open against the pressure ({here}), and no life support works to cycle it" + force;
            // The side to pump: out of the ship, the compartment down (a small one only); between rooms, the thinner side up.
            int comp;
            float to;
            Groups(R, c);
            if (w.B < 0)
            {
                if (GroupVolume(R, w.A) > PumpDownMax && ra > rb)
                    return $"won't open: it would vent {L.Rooms[w.A].Name}{(GroupVolume(R, w.A) > L.Rooms[w.A].Volume + 0.5f ? " and the rooms open to it" : "")} ({here}); go through an airlock" + force;
                (comp, to) = (w.A, rb);
            }
            else
                (comp, to) = ra < rb ? (w.A, rb) : (w.B, ra);
            if (to > R.Gas[comp] / L.Rooms[comp].Volume && R.GroupOut[Find(R, comp)] > Damper)
                return $"won't open: {L.Rooms[comp].Name} is open to space and can't be filled ({here})" + force;
            (R.Cycle, R.CycleComp, R.CycleDoor, R.CycleTo, R.CycleUntil) = (i, comp, door, to, ms + CycleMs);
            R.Asleep = false;
            R.Quiet = 0;
            var secs = MathF.Abs(to - R.Gas[comp] / L.Rooms[comp].Volume) * L.Rooms[comp].Volume / PumpRate;
            return $"cycling: {(to > R.Gas[comp] / L.Rooms[comp].Volume ? "filling" : "pumping down")} {L.Rooms[comp].Name}, about {MathF.Ceiling(secs):0} s ({here})";
        }
        return null;
    }

    private static void EndCycle(RoomAir R) => (R.Cycle, R.CycleComp, R.CycleDoor) = (-1, -1, -1);

    private static void StepCycle(ConstructWorld world, Construct c, RoomAir R, Construct? air, bool works, float dt, ref float moved)
    {
        if (R.Cycle < 0)
            return;
        var L = R.L;
        var w = L.Ways[R.Cycle];
        if (!works || R.CycleComp >= L.Rooms.Length || Environment.TickCount64 > R.CycleUntil)
        {
            EndCycle(R);
            return;
        }
        var k = R.CycleComp;
        var V = L.Rooms[k].Volume;
        // The far side may have moved on (a room still filling): follow it.
        var other = w.A == k ? (w.B < 0 ? Outside(c) : R.Gas[w.B] / L.Rooms[w.B].Volume) : R.Gas[w.A] / L.Rooms[w.A].Volume;
        R.CycleTo = other;
        var d = R.CycleTo * V - R.Gas[k];
        var m = MathF.Sign(d) * MathF.Min(MathF.Abs(d), PumpRate * dt);
        R.Gas[k] += m;
        moved += MathF.Abs(m) / V;
        if (m > 0)
            Bill(world, air!, R, m);
        else if (m < 0)
            ShipAir.Fill(world, air!, (int)(-m / KgPerUnit)); // (pumped back into the stock)
        if (MathF.Abs(R.Gas[k] / V - R.CycleTo) / Rho0 < DoorAtm * 0.5f)
        {
            // Matched: the way's leaves open (by the way, whose parts Build maps again after a rebuild: never a part index kept from before).
            var way = R.Cycle;
            EndCycle(R);
            // (the bulkheads leave a door just cycled open alone, as they do a forced one: the last of the matched air going out through it
            // read as a breach and shut it again, so an airlock's door out never stayed open; found 2026-11-29 on the Gleaner's belly hatch)
            R.ForcedAt[way] = Environment.TickCount64;
            foreach (var part in (ReadOnlySpan<short>)[R.WayPart[way], R.WayPart2[way]])
                if (part >= 0 && part < c.PartCount && c.DoorOf(part) is var dk and >= 0 && !ConstructDoors.Locked(c, c.Doors[dk].Part))
                    ConstructDoors.Command(world, c, dk, true);
        }
    }

    /// <summary>Server: door part <paramref name="door"/> was forced open some other way (a Spider's stinger shorted it): the bulkheads leave its ways a while.</summary>
    public static void Forced(Construct c, int door)
    {
        if (c.RoomAir is not { } R)
            return;
        var dk = c.DoorOf(door);
        var ms = Environment.TickCount64;
        for (var i = 0; i < R.L.Ways.Length; i++)
            if (R.L.Ways[i].Kind == AirWayKind.Door && (R.WayPart[i] >= 0 && c.DoorOf(R.WayPart[i]) == dk || R.WayPart2[i] >= 0 && c.DoorOf(R.WayPart2[i]) == dk))
                R.ForcedAt[i] = ms;
    }

    /// <summary>Compartment <paramref name="k"/> is losing pressure fast: every door of it that is open (and not just forced) shuts.</summary>
    private static void Bulkheads(ConstructWorld world, Construct c, RoomAir R, int k)
    {
        var L = R.L;
        var ms = Environment.TickCount64;
        var shut = 0;
        for (var i = 0; i < L.Ways.Length; i++)
        {
            var w = L.Ways[i];
            if (w.Kind != AirWayKind.Door || w.A != k && w.B != k || R.Open[i] <= 0 || ms - R.ForcedAt[i] < ForcedMs || i == R.Cycle)
                continue;
            foreach (var part in (ReadOnlySpan<short>)[R.WayPart[i], R.WayPart2[i]])
                if (part >= 0 && !Gone(c, part) && c.DoorOf(part) is var dk and >= 0 && ConstructDoors.TargetOpen(c, c.Doors[dk].Part) && !ConstructDoors.Locked(c, c.Doors[dk].Part))
                {
                    ConstructDoors.Command(world, c, dk, false);
                    shut++;
                }
        }
        if (shut > 0)
        {
            R.Alarm = $"PRESSURE ALARM: {L.Rooms[k].Name} is venting ({R.Pressure(k):0.00} atm): {shut} door{(shut == 1 ? "" : "s")} shut";
            world.Events.Add($"construct {c.Id}: {L.Rooms[k].Name} venting, {shut} bulkhead doors shut");
        }
    }

    // ---- Who breathes ----------------------------------------------------------------------------------------------------------

    /// <summary>The compartment holding world point <paramref name="at"/> aboard <paramref name="c"/> (-1: in none).</summary>
    public static int CompAt(Construct c, Vector3 at) => c.RoomAir is { } R ? R.L.CompAt(c.ToLocal(at)) : -1;

    /// <summary>
    /// Can someone at world point <paramref name="at"/> aboard <paramref name="c"/> breathe its rooms' air: true for a body with no
    /// compartments (the whole-ship rule, ShipAir.cs), else only inside a compartment holding at least <see cref="BreathAtm"/>.
    /// </summary>
    public static bool Breathable(Construct? c, Vector3 at)
    {
        if (c?.RoomAir is not { } R)
            return true;
        var k = R.L.CompAt(c.ToLocal(at));
        return k >= 0 && R.Pressure(k) >= BreathAtm;
    }

    /// <summary>
    /// <see cref="Breathable"/> for a crew record at its station's spot: a station part out in the hull, in no compartment, is worked from
    /// the nearest one (Karl, 2026-11-30: the Gleaner's engine hands went for suits in a full ship, and choked).
    /// </summary>
    public static bool BreathableNear(Construct? c, Vector3 at)
    {
        if (c?.RoomAir is not { } R)
            return true;
        var k = R.L.CompNear(c.ToLocal(at));
        return k >= 0 && R.Pressure(k) >= BreathAtm;
    }

    // ---- The wire ----------------------------------------------------------------------------------------------------------------

    public const int SendTicks = 15, RefreshMs = 2000;

    /// <summary>Server: a body's compartments' pressures, when they changed or are due a refresh (CBodyKind.Air: u16 body, u8 n, u16 each, 1/40000 atm). False: nothing to send.</summary>
    public static bool Write(PacketWriter w, Construct c)
    {
        if (c.RoomAir is not { } R || R.Gas.Length > 255)
            return false;
        var ms = Environment.TickCount64;
        if (!R.NetDirty && ms - R.SentAt < RefreshMs)
            return false;
        (R.NetDirty, R.SentAt) = (false, ms);
        w.Begin(Msg.CBody).U8((byte)CBodyKind.Air).U16(c.Id).U8((byte)R.Gas.Length);
        for (var k = 0; k < R.Gas.Length; k++)
        {
            var rho = R.Gas[k] / R.L.Rooms[k].Volume;
            R.Sent[k] = rho;
            w.U16((ushort)Math.Clamp((int)MathF.Round(rho / Rho0 * 40000), 0, 65535));
        }
        return true;
    }

    /// <summary>Client: a body's compartments' pressures. One whose compartments don't match is read past and left as it is.</summary>
    public static void Read(ref PacketReader r, ConstructWorld world)
    {
        var id = r.U16();
        int n = r.U8();
        var R = world.Get(id)?.RoomAir;
        for (var k = 0; k < n; k++)
        {
            var atm = r.U16() / 40000f;
            if (R != null && R.Gas.Length == n)
                R.Gas[k] = atm * Rho0 * R.L.Rooms[k].Volume;
        }
    }
}

public sealed partial class Construct
{
    public RoomAir? RoomAir; // a design's compartments and their air (ShipRooms.cs; with the caches)
}
