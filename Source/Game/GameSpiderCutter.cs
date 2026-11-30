using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Spider's cutter (docs/sandbox/design/four-concepts/sections/04-spider-cutter-holes-crawl.md; Karl, 2026-11-30). A Spider with the
/// Cutter Laser or the Punch Ram on its back cuts a 0.3 m hole in a hull with Fire held, its hands empty (no tool out):
/// <list type="bullet">
/// <item>The laser cuts 0.41 m ahead of its nose on its telescoping boom, never under it; the punch under itself. It must stand still: its
/// feet's magnets anchor (2 s, a clank), the laser pierces (4 s on plain skin), then runs the kerf round the square (50 s on plain skin, 25 on
/// a room's wall, 100 on heavy plate, 200 on armour; layers behind each other take their times together). The punch stitches it, 48 blows.</item>
/// <item>The kerf leaks as it goes (ShipRooms); the laser heats, faster in vacuum, and pauses at full heat until it is half cooled; the
/// cutter draws 8 times the Spider's power while it cuts.</item>
/// <item>When the ring closes the plug blows out (towards the lower pressure; it falls in when there is none), the hole is cut through every
/// layer (DesignParts.Cuts.cs) and any cable, tube or rail behind it is cut (ShipNetworkState). F at its mouth crawls through, in or out
/// (ConstructRide.StartCrawl), once the rush of air has eased.</item>
/// </list>
/// Let go and the cut waits where it was (its record, saved): Fire on the same spot goes on. The server owns it all; the cut's records go
/// to everyone (<see cref="CBodyKind.SpiderCuts"/>) and every PC draws and sounds them from those (Program.SandboxSpiderCut.cs).
/// </summary>
public sealed partial class Game
{
    private struct SpiderCutRun
    {
        public ushort Body; // the body it cuts (0: not cutting)
        public Vector3 Feet; // where its feet were anchored (the body's frame)
        public float Heat; // the laser's, 0 to 1
        public float Blow; // the punch: seconds since its last blow
        public bool Paused;
    }

    private readonly SpiderCutRun[] _scRun = new SpiderCutRun[256];

    /// <summary>The check's pace: the cut's work done this many times faster (1 in play).</summary>
    internal static float SpiderCutPace = 1f;

    /// <summary>What the Spider's power draws while its cutter cuts, times its walk's.</summary>
    public const float CutterDraw = 8f;

    /// <summary>The cutter module on a worn Spider's back (the Cutter Laser or the Punch Ram), or null.</summary>
    public static ShellModule? CutterOf(Player p) =>
        p.InShell && ShellFrames.RigOf(p.ShellFrame) == ShellRig.Spider && ShellFrames.Worn(p).Modules[1] is { Kind: ShellModuleKind.Laser or ShellModuleKind.Punch } m ? m : null;

    /// <summary>Is player <paramref name="id"/>'s cutter cutting (server)?</summary>
    internal bool SpiderCutting(byte id) => _scRun[id].Body != 0;

    /// <summary>A rider's look along its face in the body's frame (its up's yaw, the server's last command).</summary>
    private static Vector3 RiderForward(Player p, Vector3 up)
    {
        var yaw = p.LastInput.RideBody == p.Sim.RideBody ? p.LastInput.RideYaw : 0f;
        return Vector3.Normalize(Vector3.Transform(World.FlatForward(yaw), ConstructRide.TurnBetween(Vector3.UnitY, up)));
    }

    /// <summary>Server: <see cref="CActKind.SpiderCut"/>. Returns why it was refused, or null.</summary>
    private string? SpiderCutAct(Player p, byte op)
    {
        switch (op)
        {
            case 0:
                if (_scRun[p.Id].Body != 0 && Constructs.Get(_scRun[p.Id].Body) is { } c)
                    SpiderCutStop(p, c, null);
                _scRun[p.Id].Body = 0;
                return null;
            case 1:
                return SpiderCutStart(p);
            case 2:
                return SpiderCrawl(p);
            default:
                return "no such cutter order";
        }
    }

    /// <summary>Server: Fire held. A cut planned where the Spider stands (or the one waiting there taken up again), its feet anchoring.</summary>
    private string? SpiderCutStart(Player p)
    {
        if (CutterOf(p) is not { } mod)
            return "your Spider has no cutter on its back";
        if (_scRun[p.Id].Body != 0)
            return null; // (already cutting)
        if (SpiderFlat(p))
            return "your Spider's power is flat: the cutter won't run";
        ref var s = ref p.Sim;
        if (s.RideBody == 0 || s.RideUp == Vector3.Zero || Constructs.Get(s.RideBody) is not { } c)
            return "stand on a hull to cut it";
        if (s.RideClimb > 0 || (s.Cling & ConstructRide.ClingTorn) != 0 || !s.Grounded)
            return "get your feet on the hull first";
        var punch = mod.Kind == ShellModuleKind.Punch;
        var up = Vector3.Normalize(s.RideUp);
        var fwd = RiderForward(p, up);
        // The cut's middle: the face under the laser's boom, 0.41 m ahead of the feet along the face (the punch: under the body).
        var from = s.RideLocal + up * 0.2f + (punch ? Vector3.Zero : fwd * ShellCutter.Ahead);
        var upW = Vector3.Transform(up, c.Rot);
        if (!Constructs.Raycast(c.ToWorld(from), -upW, 0.45f, out var hit, only: c) || hit.Body != c || hit.RoutePlus1 > 0 || hit.SlotPlus1 > 0)
            return punch ? "the punch finds no face under you" : "the laser's boom reaches no face 0.4 m ahead: face along a flat stretch of hull";
        var n = Vector3.Normalize(Vector3.Transform(hit.Normal, Quaternion.Conjugate(c.Rot)));
        if (Vector3.Dot(n, up) < 0.8f)
            return punch ? "the punch needs a flat face under you" : "the face 0.4 m ahead isn't flat with the one you stand on";
        var at = c.ToLocal(hit.Point);
        var sq = fwd - n * Vector3.Dot(fwd, n);
        sq = sq.LengthSquared() > 1e-4f ? Vector3.Normalize(sq) : Vector3.Normalize(Vector3.Cross(n, MathF.Abs(n.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        if (ShellCutter.Near(c, at, 0.25f, open: true) >= 0)
            return "there is a hole there already: F at its mouth crawls through";
        var k = ShellCutter.Near(c, at, 0.1f, open: false);
        if (k >= 0)
        {
            ref var was = ref c.SpiderCuts![k];
            if (was.Has(SpiderCut.Active) && was.Owner != p.Id)
                return "another Spider is cutting there";
            if (was.Has(SpiderCut.Punch) != punch)
                return punch ? "a laser's cut waits there: only a laser takes it up" : "a punch's cut waits there: only a punch takes it up";
            was.Flags = (byte)(was.Flags & ~SpiderCut.Paused | SpiderCut.Active | SpiderCut.Anchoring);
            (was.Owner, was.Anchor) = (p.Id, 0);
            c.SpiderCutsDirty = true;
        }
        else
        {
            Span<ShellCutter.Layer> layers = stackalloc ShellCutter.Layer[8];
            var count = ShellCutter.Layers(c, at, n, sq, layers, out var depth, out var why);
            if (count == 0)
                return why ?? "nothing to cut there";
            var plan = new SpiderCut { At = at, N = n, Up = sq, Depth = depth };
            for (var i = 0; i < count; i++)
                if (!layers[i].Glass && ShellCutter.KeyRefusal(c, layers[i].Part, plan) is { } no)
                    return $"can't cut the {DesignParts.ShownName(c.DefOf(layers[i].Part)) ?? c.DefOf(layers[i].Part).Name}: {no}"; // (before any work: a fourth hole in one band, a plate cut to pieces)
            var slow = 0f;
            for (var i = 0; i < count; i++)
                slow += 1f / layers[i].Rate;
            var (ci, co) = ShellCutter.Comps(c, at, n, depth);
            var rec = new SpiderCut
            {
                Flags = (byte)(SpiderCut.Active | SpiderCut.Anchoring | (punch ? SpiderCut.Punch : 0)), Owner = p.Id,
                At = at, N = n, Up = sq, Depth = depth, Rate = 1f / slow, CompIn = ci, CompOut = co,
            };
            if ((k = ShellCutter.Add(c, rec)) < 0)
                return $"this hull has all the cuts it can take ({ShellCutter.MaxCuts}): finish one that waits, or cut another hull";
            Constructs.Events.Add($"player {p.Id} began a {(punch ? "punch" : "laser")} cut in construct {c.Id}: {count} layer(s), {depth * 100:0} cm deep, {rec.Rate:0.0} mm/s");
        }
        ref var run = ref _scRun[p.Id];
        (run.Body, run.Feet, run.Blow) = (c.Id, s.RideLocal, 0);
        return null;
    }

    /// <summary>Server: the cut stops (let go, moved, flat, gone); a cut that hadn't started goes, any other waits where it is.</summary>
    private void SpiderCutStop(Player p, Construct c, string? why)
    {
        _scRun[p.Id].Body = 0;
        for (var i = 0; i < c.SpiderCutCount; i++)
        {
            ref var k = ref c.SpiderCuts![i];
            if (!k.Has(SpiderCut.Active) || k.Owner != p.Id)
                continue;
            k.Flags = (byte)(k.Flags & ~(SpiderCut.Active | SpiderCut.Anchoring | SpiderCut.Paused));
            c.SpiderCutsDirty = true;
            if (k.Pierce <= 0 && k.Ring <= 0)
                ShellCutter.Remove(c, i);
            break;
        }
        if (why != null)
            SandboxHands.Notices.Add((p.Id, why));
    }

    /// <summary>Server, each tick: every cutter at work, and every laser's heat going off.</summary>
    private void SpiderCutTick()
    {
        var dt = World.TickDt * SpiderCutPace;
        if (ServerTick % World.TickRate == 7)
            foreach (var c in Constructs.Bodies)
                for (var i = 0; i < c.SpiderCutCount; i++)
                {
                    // (a cut whose Spider left the game, or stopped without a word: it waits)
                    ref var k = ref c.SpiderCuts![i];
                    if (k.Has(SpiderCut.Active) && (!Players.ContainsKey(k.Owner) || _scRun[k.Owner].Body != c.Id))
                    {
                        k.Flags = (byte)(k.Flags & ~(SpiderCut.Active | SpiderCut.Anchoring | SpiderCut.Paused));
                        c.SpiderCutsDirty = true;
                    }
                }
        foreach (var p in Players.Values)
        {
            ref var run = ref _scRun[p.Id];
            if (run.Body == 0)
            {
                run.Heat = MathF.Max(0, run.Heat - World.TickDt / 30f);
                continue;
            }
            if (Constructs.Get(run.Body) is not { } c)
            {
                run.Body = 0;
                continue;
            }
            var idx = -1;
            for (var i = 0; i < c.SpiderCutCount && idx < 0; i++)
                if (c.SpiderCuts![i].Has(SpiderCut.Active) && c.SpiderCuts[i].Owner == p.Id)
                    idx = i;
            if (idx < 0)
            {
                run.Body = 0;
                continue;
            }
            string? stop = null;
            if (!p.Alive || CutterOf(p) == null)
                stop = "";
            else if (SpiderFlat(p))
                stop = "Your Spider's power is flat: the cutter stopped. The cut waits there.";
            else if (p.Sim.RideBody != c.Id || p.Sim.RideClimb > 0 || (p.Sim.Cling & ConstructRide.ClingTorn) != 0)
                stop = "Your feet left the hull: the cutter stopped. The cut waits there; hold Fire on the same spot to go on.";
            else if (Vector3.DistanceSquared(p.Sim.RideLocal, run.Feet) > 0.06f * 0.06f)
                stop = "You moved off the cut: it waits there. Stand still and hold Fire on the same spot to go on.";
            if (stop != null)
            {
                SpiderCutStop(p, c, stop.Length > 0 ? stop : null);
                continue;
            }
            ref var k = ref c.SpiderCuts![idx];
            c.SpiderCutsDirty = true;
            if (k.Has(SpiderCut.Anchoring))
            {
                k.Anchor = MathF.Min(1f, k.Anchor + dt / ShellCutter.AnchorSeconds);
                if (k.Anchor >= 1f)
                    k.Flags = (byte)(k.Flags & ~SpiderCut.Anchoring); // (the magnets bite: a clank on every PC)
                continue;
            }
            var kerf = k.Kerf;
            if (k.Has(SpiderCut.Punch))
            {
                // A blow a stitch: 0.6 s, longer through harder plate.
                run.Blow += dt;
                var every = ShellCutter.BlowSeconds * (k.Rate >= ShellCutter.PlainRate - 0.1f ? 1f : k.Rate >= 11.9f ? 2f : 4f);
                if (run.Blow >= every)
                {
                    run.Blow -= every;
                    k.Ring = MathF.Min(ShellCutter.PathMm, k.Ring + ShellCutter.BlowMm);
                    k.Pierce = 1;
                }
            }
            else
            {
                // The laser heats as it cuts, faster in vacuum (nothing carries the heat off); full, it pauses until half cooled.
                var vacuum = Eva.Vacuum(c.ToWorld(k.At));
                if (run.Paused)
                {
                    run.Heat -= World.TickDt / 30f;
                    if (run.Heat <= 0.5f)
                        run.Paused = false;
                }
                else
                {
                    run.Heat += World.TickDt / (vacuum ? 50f : 90f);
                    if (run.Heat >= 1f)
                    {
                        (run.Heat, run.Paused) = (1f, true);
                        SandboxHands.Notices.Add((p.Id, $"CUTTER HOT: it pauses to cool ({(vacuum ? "slower in vacuum: nothing carries the heat off" : "about 15 s")}). Keep holding Fire."));
                    }
                    else if (k.Pierce < 1f)
                        k.Pierce = MathF.Min(1f, k.Pierce + dt * k.Rate / (ShellCutter.PierceSeconds * ShellCutter.PlainRate));
                    else
                        k.Ring = MathF.Min(ShellCutter.PathMm, k.Ring + dt * k.Rate);
                }
                k.Flags = (byte)(run.Paused ? k.Flags | SpiderCut.Paused : k.Flags & ~SpiderCut.Paused);
                k.Heat = (byte)Math.Clamp((int)(run.Heat * 255), 0, 255);
            }
            k.Kerf = k.Pierce > 0 ? ShellCutter.PierceArea * k.Pierce + k.Ring / 1000f * ShellCutter.KerfWide : 0;
            if (k.Kerf != kerf)
                ShipRooms.Wake(c);
            if (k.Ring >= ShellCutter.PathMm)
                SpiderCutOpen(p, c, idx);
        }
    }

    /// <summary>Server: the ring closed. The plug goes, the hole is cut through, and the punch's drone steps back off it.</summary>
    private void SpiderCutOpen(Player p, Construct c, int idx)
    {
        ref var k = ref c.SpiderCuts![idx];
        _scRun[p.Id].Body = 0;
        c.SpiderCutsDirty = true;
        if (ShellCutter.CutThrough(Constructs, c, ref k, out var layers) is { } refused)
        {
            // (the ship changed under it while it waited, or a layer won't take the hole: nothing is cut and it stays shut, its kerf as it was)
            k.Flags = (byte)(k.Flags & ~(SpiderCut.Active | SpiderCut.Anchoring | SpiderCut.Paused));
            Console.WriteLine($"[spider] REFUSED the hole player {p.Id} cut in construct {c.Id} at {k.At:0.00}: {refused}");
            SandboxHands.Notices.Add((p.Id, $"The cut won't go through: {refused}. Nothing was cut out."));
            return;
        }
        var (pin, pout) = ShellCutter.Pressures(c, k);
        k.Flags = (byte)(k.Flags & ~(SpiderCut.Active | SpiderCut.Anchoring | SpiderCut.Paused) | SpiderCut.Open | (pin > pout + 0.02f ? SpiderCut.Outward : 0));
        (k.Ring, k.Pierce, k.Kerf) = (ShellCutter.PathMm, 1, ShellCutter.HoleArea);
        ShipRooms.Wake(c);
        Constructs.Events.Add($"player {p.Id} cut a hole in construct {c.Id} through {layers} layer(s)");
        var rush = MathF.Abs(pin - pout);
        SandboxHands.Notices.Add((p.Id, rush > 0.1f
            ? $"THROUGH: the plug blew {(pin > pout ? "out" : "in")} ({rush:0.0} atm). F at the hole's mouth crawls through once the air has eased."
            : "THROUGH: the plug drops in. F at the hole's mouth crawls through."));
        if (k.Has(SpiderCut.Punch) && p.Sim.RideBody == c.Id && p.Sim.RideClimb == 0)
        {
            // (the punch stood over its hole: it shuffles back off it, the way it came)
            var up = Vector3.Normalize(p.Sim.RideUp);
            var back = -RiderForward(p, up) * 0.32f;
            p.Sim.RideClimbTo = p.Sim.RideLocal + back;
            p.Sim.RideClimb = ConstructRide.LegTicks(back.Length(), 0.6f);
            p.Sim.RideLadder = 0;
            p.Sim.RideVel = Vector3.Zero;
        }
    }

    /// <summary>Server: F at an open hole's mouth: the Spider crawls through it, in or out. Returns why not, or null.</summary>
    private string? SpiderCrawl(Player p)
    {
        if (!p.InShell || !ShellFrames.Clings(p.ShellFrame))
            return "only a Spider fits through";
        ref var s = ref p.Sim;
        if (s.RideBody == 0 || s.RideUp == Vector3.Zero || Constructs.Get(s.RideBody) is not { } c)
            return "no hole in reach";
        if (s.RideClimb > 0)
            return null;
        if (CrawlHole(c, s.RideLocal, out var k, out var inside) is var hi && hi < 0)
            return "no hole in reach: get to its mouth";
        if (!ShellCutter.Through(Constructs, c, c.SpiderCuts![hi]))
            return "the hole isn't clear through: something is in the way";
        var (pin, pout) = ShellCutter.Pressures(c, k);
        if (MathF.Abs(pin - pout) > ShellCutter.CrawlFlow)
            return $"the air is still rushing through ({MathF.Abs(pin - pout):0.0} atm): wait for it to ease";
        var up = Vector3.Normalize(s.RideUp);
        ShellCutter.CrawlPath(k, s.RideLocal, RiderForward(p, up), out var mouth, out var through, out var landing);
        ConstructRide.StartCrawl(ref s, mouth, through, landing);
        Constructs.Events.Add($"player {p.Id} crawled {(inside ? "out" : "in")} through a cut hole in construct {c.Id}");
        return null;
    }

    /// <summary>
    /// The open hole whose mouth (on either side) feet at <paramref name="feet"/> are in reach of (the body's frame), as seen from that side:
    /// <paramref name="k"/> turned to face the feet when they are inside. Returns its index, or -1.
    /// </summary>
    internal static int CrawlHole(Construct c, Vector3 feet, out SpiderCut k, out bool inside)
    {
        k = default;
        inside = false;
        var best = -1;
        var bd = ShellCutter.CrawlReach * ShellCutter.CrawlReach;
        for (var i = 0; i < c.SpiderCutCount; i++)
        {
            ref readonly var r = ref c.SpiderCuts![i];
            if (!r.Has(SpiderCut.Open))
                continue;
            var side = Vector3.Dot(feet - r.At, r.N) < -r.Depth * 0.5f;
            var mouth = side ? r.At - r.N * r.Depth : r.At;
            var d = Vector3.DistanceSquared(feet, mouth);
            if (d >= bd)
                continue;
            (best, bd, k, inside) = (i, d, r, side);
            if (side)
                (k.At, k.N) = (mouth, -r.N);
        }
        return best;
    }

    // ---- Client ---------------------------------------------------------------------------------------------------------------------

    private bool _scHeld;

    /// <summary>Client (and the host's own player): Fire with a cutter on a Spider's back and the hands empty is the cut. True: the trigger is the cutter's.</summary>
    internal bool SpiderCutTrigger(bool held)
    {
        var mine = SpiderCutReady;
        held &= mine;
        if (held != _scHeld)
        {
            _scHeld = held;
            SandboxSend(CActKind.SpiderCut, part: (byte)(held ? 1 : 0));
        }
        return mine;
    }

    /// <summary>Client: this PC's player is a Spider with a cutter on its back and its hands empty (no tool but its bare hands, nothing held, not seated): Fire cuts.</summary>
    internal bool SpiderCutReady =>
        SandboxOn && Local is { Alive: true } me && CutterOf(me) != null && SandboxHands.Hand(me.Id) is { Seated: false, Tool: ConstructTool.None or ConstructTool.Hands } h && h.Held == ConstructParts.None;

    /// <summary>Client: while the trigger holds the cutter, the drone stands still (its speed at the least the server takes).</summary>
    internal bool SpiderCutHolds => _scHeld;

    /// <summary>Client: F with a Spider at an open hole's mouth crawls through. True when it took the key.</summary>
    internal bool SpiderCrawlPress()
    {
        if (Local is not { Alive: true, InShell: true } me || !ShellFrames.Clings(me.ShellFrame) || me.Sim.RideBody == 0 || me.Sim.RideClimb > 0
            || Constructs.Get(me.Sim.RideBody) is not { SpiderCutCount: > 0 } c || CrawlHole(c, me.Sim.RideLocal, out _, out _) < 0)
            return false;
        SandboxSend(CActKind.SpiderCut, part: 2);
        return true;
    }

    private SbText _sbCutter;

    /// <summary>The HUD's cutter line while this PC's player wears a Spider with one (from <see cref="ShellHud"/>).</summary>
    private void SpiderCutHud(Player me, List<HudLine> lines, Vector4 orange, Vector4 dim)
    {
        if (CutterOf(me) is not { } mod)
            return;
        var punch = mod.Kind == ShellModuleKind.Punch;
        var c = me.Sim.RideBody != 0 ? Constructs.Get(me.Sim.RideBody) : null;
        var key = 0L;
        var hot = false;
        SpiderCut k = default;
        if (c != null)
        {
            for (var i = 0; i < c.SpiderCutCount; i++)
                if (c.SpiderCuts![i].Has(SpiderCut.Active) && c.SpiderCuts[i].Owner == me.Id)
                {
                    k = c.SpiderCuts[i];
                    hot = true;
                    key = 1 + (long)(k.Progress * 100) * 1000 + k.Heat / 13 * 10 + (k.Has(SpiderCut.Anchoring) ? 1 : k.Has(SpiderCut.Paused) ? 2 : k.Pierce < 1 && !punch ? 3 : 4);
                    break;
                }
            if (!hot && CrawlHole(c, me.Sim.RideLocal, out _, out var inside) >= 0)
                key = inside ? -2 : -1;
        }
        if (_sbCutter.Stale(key))
            _sbCutter.Text = key switch
            {
                -1 => "CUT HOLE  -  F crawls in through it",
                -2 => "CUT HOLE  -  F crawls out through it",
                0 => punch ? "PUNCH RAM  -  hold Fire with your hands empty: it punches a 0.3 m hole under you (stand still)"
                    : "CUTTER LASER  -  hold Fire with your hands empty: it cuts a 0.3 m hole 0.4 m ahead (stand still)",
                _ when k.Has(SpiderCut.Anchoring) => $"ANCHORING  {k.Anchor * 100:0}%  -  hold still",
                _ when k.Has(SpiderCut.Paused) => $"CUTTER HOT  {k.Heat * 100 / 255}%  -  cooling, keep holding Fire",
                _ when !punch && k.Pierce < 1 => $"PIERCING  {k.Progress * 100:0}%  heat {k.Heat * 100 / 255}%",
                _ => punch ? $"PUNCHING  {k.Progress * 100:0}%  ({k.Ring / ShellCutter.BlowMm:0} of {ShellCutter.PathMm / ShellCutter.BlowMm:0} blows)"
                    : $"CUTTING  {k.Progress * 100:0}%  heat {k.Heat * 100 / 255}%  ({(ShellCutter.PathMm - k.Ring) / MathF.Max(0.1f, k.Rate):0} s left)",
            };
        lines.Add(new HudLine(_sbCutter.Text, hot || key < 0 ? orange : dim));
    }

    // ---- Sounds (every PC, every frame) -------------------------------------------------------------------------------------------

    private struct CutSeen
    {
        public ushort Body;
        public Vector3 At;
        public byte Flags;
        public float Ring;
        public double HissAt;
    }

    private readonly CutSeen[] _scSeen = new CutSeen[64], _scNow = new CutSeen[64];
    private int _scSeenN;

    /// <summary>The cut whose state changed this frame, for the drawing (a plug out: Program.SandboxSpiderCut.cs).</summary>
    internal readonly List<(ushort Body, Vector3 At, Vector3 N, bool Outward)> SpiderPlugs = new(8);

    /// <summary>
    /// Every frame, host and clients: the cuts' sounds from their records (a clank as the feet anchor, the punch's blows, the plug, the
    /// kerf's hiss) and the laser's beam as a weld loop (<see cref="SpiderCutLoops"/>).
    /// </summary>
    internal void SpiderCutFrame(double now)
    {
        var n = 0;
        foreach (var c in Constructs.Bodies)
        {
            for (var i = 0; i < c.SpiderCutCount && n < _scNow.Length; i++)
            {
                ref readonly var k = ref c.SpiderCuts![i];
                var prev = -1;
                for (var j = 0; j < _scSeenN && prev < 0; j++)
                    if (_scSeen[j].Body == c.Id && Vector3.DistanceSquared(_scSeen[j].At, k.At) < 1e-4f)
                        prev = j;
                var was = prev >= 0 ? _scSeen[prev] : new CutSeen { Body = c.Id, At = k.At, Flags = k.Flags, Ring = k.Ring };
                var at = c.ToWorld(k.At);
                if (prev >= 0)
                {
                    if ((was.Flags & SpiderCut.Anchoring) != 0 && !k.Has(SpiderCut.Anchoring) && k.Has(SpiderCut.Active))
                        Audio.Effect3DPitched(Sfx.DockClamp, at, 0.6f, 2.4f); // (the feet's magnets bite)
                    if (k.Has(SpiderCut.Punch) && (int)(k.Ring / ShellCutter.BlowMm) > (int)(was.Ring / ShellCutter.BlowMm))
                        Audio.Effect3DPitched(Sfx.ImpactMetal, at, 0.8f, 1.5f + 0.1f * (float)Random.Shared.NextDouble());
                    if (k.Has(SpiderCut.Paused) && (was.Flags & SpiderCut.Paused) == 0)
                        Audio.Effect3DPitched(Sfx.SmokeHiss, at, 0.35f, 1.8f); // (the laser hot: it pauses)
                    if (k.Has(SpiderCut.Open) && (was.Flags & SpiderCut.Open) == 0)
                    {
                        Audio.Effect3DPitched(Sfx.BreakMetal, at, 1f, 0.9f);
                        if (k.Has(SpiderCut.Outward))
                            Audio.Effect3DPitched(Sfx.SmokeHiss, at, 1f, 0.6f);
                        if (SpiderPlugs.Count < 8)
                            SpiderPlugs.Add((c.Id, k.At, k.N, k.Has(SpiderCut.Outward)));
                    }
                }
                // The kerf's hiss while air goes through it: louder the bigger it is and the harder the air pushes.
                if (k.Kerf > 0 && now >= was.HissAt)
                {
                    var (pin, pout) = ShellCutter.Pressures(c, k);
                    var push = MathF.Abs(pin - pout);
                    if (push > 0.03f)
                    {
                        Audio.Effect3DPitched(Sfx.SmokeHiss, at, Math.Clamp(push * (0.25f + 6f * MathF.Sqrt(k.Kerf)), 0.05f, 0.8f), k.Has(SpiderCut.Open) ? 0.8f : 1.6f);
                        was.HissAt = now + 1.1;
                    }
                }
                _scNow[n++] = new CutSeen { Body = c.Id, At = k.At, Flags = k.Flags, Ring = k.Ring, HissAt = was.HissAt };
            }
        }
        Array.Copy(_scNow, _scSeen, n);
        _scSeenN = n;
    }

    /// <summary>The cutting lasers as weld loops at their kerfs (from BuildHands: the nearest few).</summary>
    private void SpiderCutLoops(ref int loops, Vector3 listener)
    {
        foreach (var c in Constructs.Bodies)
            for (var i = 0; i < c.SpiderCutCount; i++)
            {
                ref readonly var k = ref c.SpiderCuts![i];
                if (!k.Has(SpiderCut.Active) || k.Has(SpiderCut.Anchoring) || k.Has(SpiderCut.Paused) || k.Has(SpiderCut.Punch))
                    continue;
                var at = c.ToWorld(ShellCutter.PathPoint(k, k.Ring));
                var d = Vector3.DistanceSquared(at, listener);
                var range = BuildSounds.LoopRange(true);
                if (d <= range * range)
                    BuildLoopPick(ref loops, d, at, true);
            }
    }
}
