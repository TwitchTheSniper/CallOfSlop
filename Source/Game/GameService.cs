using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Machine service hatches in the game (Sean, 2026-11-29; docs/sandbox/design/service-hatches.md; the rules are Constructs/Service.json
/// and Source/Constructs/ServiceTable.cs). A player in a Service Shell (a shell frame whose jobs have "service") presses F at a
/// machine's hatch and goes in: the machine's level stands as a pocket away from the world (its part, held still, with the parts its
/// tasks are done on stood in its slots), and up to <see cref="MaxInside"/> shells may be in one at once. Inside, the level's draughts
/// lift a shell (both peers step them: <see cref="ConstructRide"/>'s draught), its sump washes a shell back to the entry ledge, its hot
/// pipe wears the shell's plating, and its exit sends it back out of the hatch. F on a slot's part cleans it, or replaces it with a
/// spare from the inventory: either raises that slot's Tune on the machine, which gives the machine its boosts (never less than it
/// always was). Grime takes the Tune back down with use (<see cref="ServiceGrimeStep"/>). Server only: the pocket's bodies are ordinary
/// bodies to a peer, and never go in a save (a shell inside is saved standing at its hatch).
/// </summary>
public sealed partial class Game
{
    public const int MaxInside = 8; // shells in one level at once (Sean, 2026-11-29)
    public const float PocketUp = 300f; // how far above its machine a pocket stands, metres
    public const float PocketApart = 8f; // pockets side by side, metres
    public const int MaxPockets = 32;

    private sealed class ServicePocket
    {
        public ushort Machine; // the machine's body
        public int Part; // its part (checked by kind and place each look: indices move)
        public Vector3 PartPos; // the part's Pos when the pocket opened
        public ServiceMachine M = null!;
        public Construct Level = null!;
        public Construct?[] Slots = [];
        public Vector3 HatchW; // the hatch's world point at the last look (where shells come out if the machine is gone)
        public int Inside;
        public int Index; // which place beside its machine's other pockets
    }

    private struct ServiceTaskRun
    {
        public byte Kind; // 0: none; 1: clean; 2: replace
        public byte Slot;
        public double Ends;
    }

    private readonly List<ServicePocket> _svPockets = [];
    private readonly ServicePocket?[] _svIn = new ServicePocket?[256];
    private readonly ServiceTaskRun[] _svTask = new ServiceTaskRun[256];

    /// <summary>Is this player in a service level now (server)?</summary>
    public bool InService(byte player) => _svIn[player] != null;

    /// <summary>Is this body one of a service pocket's (server: it never goes in a save)?</summary>
    private bool ServicePocketBody(Construct c)
    {
        foreach (var k in _svPockets)
        {
            if (k.Level == c)
                return true;
            foreach (var s in k.Slots)
                if (s == c)
                    return true;
        }
        return false;
    }

    /// <summary>Server, a new match or a world change: no pockets, nobody inside (their bodies went with the world).</summary>
    private void ServiceResetAll()
    {
        _svPockets.Clear();
        Array.Clear(_svIn);
        Array.Clear(_svTask);
    }

    // ---- F --------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Server, F on a part: the service hatches' turn. True when it was theirs (<paramref name="why"/> the refusal or null). F on a
    /// machine with a hatch by anyone but a Service Shell is not theirs: its reading says what the hatch is (<see cref="ServiceReading"/>).
    /// </summary>
    private bool ServiceUse(Player p, Vector3 eye, ushort body, ushort part, out string? why)
    {
        why = null;
        if (Constructs.Get(body) is not { } c || part >= c.PartCount || !p.Alive)
            return false;
        if (_svIn[p.Id] is { } k)
        {
            if (c == k.Level)
            {
                why = "The way out is the drop chute by the entry ledge (or Esc menu > Leave the shell).";
                return true;
            }
            for (var s = 0; s < k.Slots.Length; s++)
                if (k.Slots[s] == c)
                {
                    why = ServiceTaskStart(p, eye, k, s);
                    return true;
                }
        }
        var d = c.DefOf(part);
        if (ServiceTable.Current.MachineOf(d) is not { } m || !ServiceTable.HatchEnters(d) || !p.InShell || Array.IndexOf(ShellFrames.Worn(p).Jobs, "service") < 0)
            return false;
        why = ServiceEnter(p, eye, c, part, m);
        return true;
    }

    /// <summary>The line a machine's F reading adds: its Tune, and who its hatch takes.</summary>
    private string ServiceReading(Player p, Construct c, int part)
    {
        var d = c.DefOf(part);
        if (ServiceTable.Current.MachineOf(d) is not { } m)
            return "";
        var tune = ServiceTable.Tune(c.Parts[part], d, m);
        var slots = "";
        for (var s = 0; s < m.Level.Slots.Length; s++)
            slots += (s == 0 ? "" : ", ") + ServiceTable.TuneAt(c.Parts[part], d, s) + "%";
        var who = !ServiceTable.HatchEnters(d) ? SpareReading(c, part) : p.InShell && Array.IndexOf(ShellFrames.Worn(p).Jobs, "service") >= 0 ? "F at the hatch to go in" : "Service hatch: Service Shell only";
        return $" Tune {tune:0}% ({m.Level.SlotPart}s {slots}). {who}.";
    }

    /// <summary>A machine part's hatch in the world, and its way out (in front of the hatch, a little under it).</summary>
    private static void ServiceHatch(Construct c, int part, ServiceMachine m, out Vector3 hatch, out Vector3 outside)
    {
        ref readonly var cp = ref c.Parts[part];
        var r = Rot24.Quat(cp.Rot);
        hatch = c.SegToWorld(cp.Seg, cp.Pos + Vector3.Transform(m.Hatch, r));
        outside = c.SegToWorld(cp.Seg, cp.Pos + Vector3.Transform(m.Hatch + new Vector3(0, -0.1f, -0.15f), r));
    }

    private string? ServiceEnter(Player p, Vector3 eye, Construct c, int part, ServiceMachine m)
    {
        if (c.Parts[part].Broken)
            return $"the {c.DefOf(part).Name} is wrecked";
        ServiceHatch(c, part, m, out var hatch, out _);
        if (Vector3.Distance(eye, hatch) > m.Reach)
            return "get closer to the hatch";
        ref var h = ref SandboxHands.Hand(p.Id);
        if (h.Seated)
            return "get up first";
        var k = ServicePocketOf(c, part, m);
        if (k == null)
            return "the hatch won't open: the world is full";
        if (k.Inside >= MaxInside)
            return $"{MaxInside} shells are in there already";
        SandboxHands.Release(Constructs, p.Id);
        if (h.RemoteBody != 0)
            SandboxRemoteRelease(ref h, p.Id);
        _svIn[p.Id] = k;
        k.Inside++;
        ServicePut(p, k, k.M.Level.Entry);
        var q = PocketTurn(k);
        var f = k.M.Level.Facing * MathF.PI / 180f;
        var fwd = Vector3.Transform(new Vector3(MathF.Sin(f), 0, -MathF.Cos(f)), q);
        p.Yaw = MathF.Atan2(fwd.X, -fwd.Z);
        p.Pitch = 0;
        SandboxHands.Notices.Add((p.Id, $"Into the {k.M.Part}'s works. F on a {k.M.Level.SlotPart.ToLowerInvariant()} to clean it, or to swap in a spare you carry. Out by the drop chute."));
        Log($"[service] {p.Name} goes into the {k.M.Part} on construct {c.Id} ({k.Inside} inside)");
        return null;
    }

    /// <summary>The pocket's part frame turn (its level part stands at the body's first part, unturned).</summary>
    private static Quaternion PocketTurn(ServicePocket k) => k.Level.Rot;

    /// <summary>A point of the level's part frame in the world.</summary>
    private static Vector3 PocketToWorld(ServicePocket k, Vector3 local) => k.Level.ToWorld(k.Level.Parts[0].Pos + local);

    /// <summary>...and back.</summary>
    private static Vector3 PocketToLocal(ServicePocket k, Vector3 world) => k.Level.ToLocal(world) - k.Level.Parts[0].Pos;

    /// <summary>Stands a player at <paramref name="local"/> (the level's frame), in its frame, still.</summary>
    private void ServicePut(Player p, ServicePocket k, Vector3 local)
    {
        p.Teleport(PocketToWorld(k, local));
        ConstructRide.Rejoin(ref p.Sim, k.Level, 0, Vector3.UnitY, k.Level.Parts[0].Pos + local); // (the deck's pull along the level's down: ShipGravity.SetRider)
    }

    /// <summary>The machine part's open pocket, or a new one (null: the world can't take its bodies).</summary>
    private ServicePocket? ServicePocketOf(Construct c, int part, ServiceMachine m)
    {
        foreach (var k in _svPockets)
            if (k.Machine == c.Id && k.Part == part)
                return k;
        var index = 0; // (the first place no open pocket has: two machines side by side, on two bodies, get two places)
        while (_svPockets.Exists(k => k.Index == index))
            index++;
        if (_svPockets.Count >= MaxPockets)
            return null;
        if (ConstructParts.Find(m.Level.Part) is not { } levelDef || ConstructParts.Find(m.Level.SlotPart) is not { } slotDef)
        {
            Log($"[service] REFUSED a pocket for the {m.Part}: no part \"{m.Level.Part}\" or \"{m.Level.SlotPart}\"");
            return null;
        }
        ServiceHatch(c, part, m, out var hatch, out _);
        var up = GravityFrames.UpAt(hatch);
        var side = Vector3.Cross(up, MathF.Abs(up.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Vector3.UnitX;
        var spot = hatch + up * PocketUp + side * (index * PocketApart);
        // Turned a quarter about its own x, so it is never "level" with the world: a rider stays in its frame, on its deck's own
        // pull, wherever the machine is (on a planet or in space: ConstructRide.Step leaves a level anchored floor to the world).
        var basis = GravityFrames.Curved ? Quaternion.CreateFromRotationMatrix(GravityFrames.Basis(spot)) : Quaternion.Identity;
        var q = Quaternion.Normalize(basis * Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2));
        if (ConstructBuild.PlaceNew(Constructs, levelDef, new FreePlacement { Pos = spot, Rot = q, Anchor = true }) is not { } level)
            return null;
        var k2 = new ServicePocket { Machine = c.Id, Part = part, PartPos = c.Parts[part].Pos, M = m, Level = level, HatchW = hatch, Index = index };
        k2.Slots = new Construct?[m.Level.Slots.Length];
        for (var s = 0; s < k2.Slots.Length; s++)
        {
            var at = PocketToWorld(k2, m.Level.Slots[s]);
            if (ConstructBuild.PlaceNew(Constructs, slotDef, new FreePlacement { Pos = at, Rot = q, Anchor = true }) is { } sb)
            {
                k2.Slots[s] = sb;
                ServicePaint(k2, s, c);
            }
        }
        _svPockets.Add(k2);
        Constructs.Events.Add($"construct {c.Id}: a service level opened ({m.Level.Name})");
        return k2;
    }

    /// <summary>A slot's part shows its Tune: clean pale at 100, grimy brown at 0.</summary>
    private void ServicePaint(ServicePocket k, int slot, Construct machine)
    {
        if (k.Slots[slot] is not { } sb || k.Part < 0 || k.Part >= machine.PartCount)
            return;
        var t = ServiceTable.TuneAt(machine.Parts[k.Part], machine.DefOf(k.Part), slot) / 100f;
        var clean = new Vector3(0.9f, 0.886f, 0.84f);
        var grime = new Vector3(0.33f, 0.27f, 0.18f);
        var v = grime + (clean - grime) * t;
        sb.Parts[0].Paint = ConstructPaint.Rgb((byte)(v.X * 255), (byte)(v.Y * 255), (byte)(v.Z * 255));
        Constructs.NotePaint(sb, 0);
    }

    // ---- Tasks ------------------------------------------------------------------------------------------------------------

    /// <summary>The pocket's machine body when its part is still where it was (an index may move between the pockets' looks).</summary>
    private Construct? ServiceMachineNow(ServicePocket k) =>
        Constructs.Get(k.Machine) is { } c && k.Part >= 0 && k.Part < c.PartCount && c.Parts[k.Part].Pos == k.PartPos && c.DefOf(k.Part).Name == k.M.Part ? c : null;

    private string? ServiceTaskStart(Player p, Vector3 eye, ServicePocket k, int slot)
    {
        if (ServiceMachineNow(k) is not { } c)
            return "the machine has gone";
        var sb = k.Slots[slot]!;
        if (Vector3.Distance(eye, ConstructRender.PartCentre(sb, 0)) > ConstructBuild.UseReach * 0.25f)
            return "get closer";
        if (_svTask[p.Id].Kind != 0)
            return "busy: finish the one in hand first";
        var d = c.DefOf(k.Part);
        var tune = ServiceTable.TuneAt(c.Parts[k.Part], d, slot);
        var spare = ConstructParts.Find(k.M.Replace.Uses.Length > 0 ? k.M.Replace.Uses : k.M.Level.SlotPart);
        var replace = spare != null && tune < k.M.Replace.To && (SandboxHands.InfiniteParts || SandboxHands.Hand(p.Id).Held == spare.Id || SandboxInv.Of(p.Id).Count(spare.Id) > 0);
        var task = replace ? k.M.Replace : k.M.Clean;
        if (tune >= task.To)
            return replace ? $"this one is as good as new ({tune}%)" : $"this one is clean ({tune}%): only a spare {k.M.Level.SlotPart} makes it better";
        _svTask[p.Id] = new ServiceTaskRun { Kind = (byte)(replace ? 2 : 1), Slot = (byte)slot, Ends = SandboxNow + task.Seconds };
        SandboxHands.Notices.Add((p.Id, replace ? $"Swapping in a new {k.M.Level.SlotPart} ({task.Seconds:0} s): stay by it" : $"Cleaning the {k.M.Level.SlotPart} ({task.Seconds:0} s): stay by it"));
        return null;
    }

    /// <summary>Server: a task in hand, done when its time is up if the shell stayed by it.</summary>
    private void ServiceTaskStep(Player p, ServicePocket k)
    {
        ref var t = ref _svTask[p.Id];
        if (t.Kind == 0 || SandboxNow < t.Ends)
            return;
        var kind = t.Kind;
        var slot = t.Slot;
        t = default;
        if (ServiceMachineNow(k) is not { } c || slot >= k.Slots.Length || k.Slots[slot] is not { } sb)
            return;
        if (Vector3.Distance(p.Eye, ConstructRender.PartCentre(sb, 0)) > ConstructBuild.UseReach * 0.25f + 0.3f)
        {
            SandboxHands.Notices.Add((p.Id, "You moved away: the job is left undone"));
            return;
        }
        var task = kind == 2 ? k.M.Replace : k.M.Clean;
        var d = c.DefOf(k.Part);
        if (kind == 2 && !SandboxHands.InfiniteParts && ConstructParts.Find(task.Uses.Length > 0 ? task.Uses : k.M.Level.SlotPart) is { } spare)
        {
            ref var h = ref SandboxHands.Hand(p.Id);
            if (h.Held == spare.Id)
                h.Held = ConstructParts.None;
            else if (!SandboxInv.Of(p.Id).Take(spare.Id))
            {
                SandboxHands.Notices.Add((p.Id, $"no {spare.Name} in your inventory any more"));
                return;
            }
        }
        var was = ServiceTable.TuneAt(c.Parts[k.Part], d, slot);
        ServiceTable.PutTune(ref c.Parts[k.Part], d, slot, Math.Max(was, task.To));
        Constructs.StructureDirty.Add(c.Id);
        ServicePaint(k, slot, c);
        var tune = ServiceTable.Tune(c.Parts[k.Part], d, k.M);
        SandboxHands.Notices.Add((p.Id, $"{k.M.Level.SlotPart} {slot + 1} {(kind == 2 ? "swapped" : "cleaned")}: the {k.M.Part} is at {tune:0}% tune"));
        Constructs.Events.Add($"construct {c.Id}: {p.Name} serviced the {k.M.Part} (slot {slot + 1} {was} to {Math.Max(was, task.To)}, tune {tune:0}%)");
    }

    // ---- Each tick -----------------------------------------------------------------------------------------------------

    /// <summary>Server, each tick: the shells in levels (their zones and tasks), and the pockets (checked four times a second).</summary>
    private void ServiceTick()
    {
        if (_svPockets.Count == 0)
            return;
        foreach (var p in Players.Values)
        {
            if (_svIn[p.Id] is not { } k)
                continue;
            if (!p.Alive || !p.InShell)
            {
                ServiceOut(p, k, why: null);
                continue;
            }
            ServiceZones(p, k);
            if (_svIn[p.Id] == k)
                ServiceTaskStep(p, k);
        }
        if (ServerTick % 15 != 0)
            return;
        for (var i = _svPockets.Count - 1; i >= 0; i--)
        {
            var k = _svPockets[i];
            var why = ServicePocketWhy(k);
            if (why != null)
                foreach (var p in Players.Values)
                    if (_svIn[p.Id] == k)
                        ServiceOut(p, k, why);
            if (why != null || k.Inside <= 0)
                ServiceClose(k);
        }
    }

    /// <summary>Why a pocket can't stay (its machine went or broke, its level went), or null; finds its part again when indices moved.</summary>
    private string? ServicePocketWhy(ServicePocket k)
    {
        if (!Constructs.Bodies.Contains(k.Level))
            return "the service level went";
        foreach (var sb in k.Slots)
            if (sb != null && !Constructs.Bodies.Contains(sb))
                return "the service level went"; // (a slot's part taken out of it: the level closes, so no free spares come of it)
        if (Constructs.Get(k.Machine) is not { } c)
            return "the machine has gone";
        if (k.Part >= c.PartCount || c.DefOf(k.Part).Name != k.M.Part || c.Parts[k.Part].Pos != k.PartPos)
        {
            k.Part = -1;
            for (var i = 0; i < c.PartCount; i++)
                if (c.Parts[i].Pos == k.PartPos && c.DefOf(i).Name == k.M.Part)
                {
                    k.Part = i;
                    break;
                }
            if (k.Part < 0)
                return "the machine has gone";
        }
        if (c.Parts[k.Part].Broken)
            return $"the {k.M.Part} was wrecked";
        ServiceHatch(c, k.Part, k.M, out k.HatchW, out _);
        return null;
    }

    private void ServiceClose(ServicePocket k)
    {
        if (Constructs.Bodies.Contains(k.Level))
            Constructs.Remove(k.Level);
        foreach (var s in k.Slots)
            if (s != null && Constructs.Bodies.Contains(s))
                Constructs.Remove(s);
        _svPockets.Remove(k);
    }

    /// <summary>Server: a shell's zones in its level: the exit takes it out, the sump washes it back, the hot pipe wears its plating.</summary>
    private void ServiceZones(Player p, ServicePocket k)
    {
        var at = PocketToLocal(k, p.Position);
        var l = k.M.Level;
        foreach (var z in l.Exit)
            if (z.Holds(at))
            {
                ServiceOut(p, k, "Out of the hatch.");
                return;
            }
        foreach (var z in l.Wash)
            if (z.Holds(at))
            {
                _svTask[p.Id] = default;
                ServicePut(p, k, l.Entry);
                SandboxHands.Notices.Add((p.Id, "Into the sump: washed back to the entry ledge"));
                return;
            }
        if (!SandboxSurvivalOption)
            return;
        foreach (var z in l.Hot)
            if (z.Holds(at) || z.Holds(at + new Vector3(0, 0.1f, 0)))
            {
                ref var run = ref _sh[p.Id];
                if (run.On)
                {
                    run.Acc[(int)ShellWork.Plating] += z.Value / 100f * 255f * World.TickDt; // (value: % of the plating a second)
                    ShellWearApply(p, ref run, ShellWear.Current);
                }
                break;
            }
    }

    /// <summary>Server: a shell back out of its machine's hatch (<paramref name="why"/>: said to them; null: nothing said).</summary>
    private void ServiceOut(Player p, ServicePocket k, string? why)
    {
        if (_svIn[p.Id] != k)
            return;
        _svIn[p.Id] = null;
        _svTask[p.Id] = default;
        k.Inside--;
        var c = ServiceMachineNow(k);
        var outside = k.HatchW;
        if (c != null)
            ServiceHatch(c, k.Part, k.M, out _, out outside);
        p.Teleport(outside);
        if (c != null && !c.Anchored)
            ConstructRide.Rejoin(ref p.Sim, c, 0, Vector3.UnitY, c.ToLocal(outside)); // (aboard a ship: standing in its frame, by the hatch)
        if (why != null)
            SandboxHands.Notices.Add((p.Id, why));
        Log($"[service] {p.Name} comes out of the {k.M.Part}");
    }

    /// <summary>Server: before a shell goes back to its body (left, lost, the game left): out of any level first.</summary>
    private void ServiceOutFirst(Player p)
    {
        if (_svIn[p.Id] is { } k)
            ServiceOut(p, k, why: null);
    }

    /// <summary>Server, a save's capture: where a shell in a level is saved standing (its hatch), else where its wearer is.</summary>
    private Vector3 ServiceSaveSpot(Player p) => _svIn[p.Id] is { } k ? k.HatchW + GravityFrames.UpAt(k.HatchW) * 0.05f : p.Position;

    /// <summary>
    /// Server, once a second a body (ShipAirTick): breathing through a serviced unit clogs it. Its Tune falls by 100 over the machine's
    /// "grime" person-hours, a whole point at a time, from its most tuned slot. A unit nobody tuned has nothing to lose.
    /// </summary>
    private void ServiceGrimeStep(Construct c)
    {
        if (c.AirCount <= 0 || !c.AirWorks)
            return;
        var t = ServiceTable.Current;
        if (t.Machines.Length == 0)
            return;
        foreach (var i in c.AirIdx)
        {
            if (i >= c.PartCount || c.Parts[i].Broken)
                continue;
            var d = c.Parts[i].D;
            if (t.MachineOf(d) is not { } m || ServiceTable.Tune(c.Parts[i], d, m) <= 0)
                continue;
            c.ServiceGrime += c.AirCount * 100f / (m.GrimeHours * 3600f);
            if (c.ServiceGrime < 1)
                continue;
            var whole = (int)c.ServiceGrime;
            c.ServiceGrime -= whole;
            ServiceTable.Grime(ref c.Parts[i], d, m, whole);
            Constructs.StructureDirty.Add(c.Id); // (a setting changed: peers hear it)
            foreach (var k in _svPockets)
                if (k.Machine == c.Id && k.Part == i)
                    for (var s = 0; s < k.Slots.Length; s++)
                        ServicePaint(k, s, c);
        }
    }
}

public sealed partial class Construct
{
    public float ServiceGrime; // server: Tune points of grime not yet whole (GameService.ServiceGrimeStep)
}
