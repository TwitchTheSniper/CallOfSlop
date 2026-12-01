namespace CallOfSlop;

/// <summary>
/// Ship logistics' first step in play (phase B5; four-concepts neon/10 sections 10.3 and 10.4; the data and the rides are
/// Constructs/RailTotes.cs). Server only, once a second, for every design body whose guns have hidden ammo stores:
/// <list type="bullet">
/// <item><b>Ask.</b> A gun's store under half full asks for a tote; one tote serves a gun at a time, three ride a ship at most.</item>
/// <item><b>Load.</b> The nearest bin on the rails that holds bulk ammo (by the uncut rails from the gun's landing) gives up to a tote's
/// load there and then: the ammo is in the tote from now on, so a save, a cut or a full gun never makes or loses any by magic.</item>
/// <item><b>Ride.</b> At <see cref="RailTotes.Speed"/> along runs with a rail. A rail cut under a tote loses it and its load (everyone aboard
/// is told where); a tote whose every way on is cut waits at its node until a splice opens one.</item>
/// <item><b>Fill.</b> At the gun's landing its hoist fills the store; what didn't fit rides home and goes back into its bin.</item>
/// </list>
/// A gun that is low and can't be served says why once (no rail near it, no ammo on the rails, the rails cut), and the Services map shows
/// each gun's feed and the totes riding (UI/UiServicesMap.cs).
/// </summary>
public sealed partial class Game
{
    /// <summary>Checks only: seconds of tote riding a second (<c>--totes</c> runs them faster).</summary>
    public static float RailTotePace = 1f;

    /// <summary>Server, once a second (NetCablesTick): every design's rail totes and its guns' asks.</summary>
    private void RailTotesTick()
    {
        foreach (var c in Constructs.Bodies)
        {
            if (c.NetState is not { } S || c.Wreck || S.Guns.Length == 0 && S.ToteCount == 0)
                continue; // (a tote whose gun went still rides home)
            S.TotesReadAt = Environment.TickCount64; // (the host's map moves its totes on from this second's step, as a client's does)
            for (var i = 0; i < S.ToteCount;)
                i += ToteStep(c, S, i) ? 1 : 0; // (false: the tote at i went, the last moved into its slot)
            for (var k = 0; k < S.Guns.Length; k++)
                GunFeedStep(c, S, k);
        }
    }

    /// <summary>One tote's second. False when it went (lost, or home and unloaded).</summary>
    private bool ToteStep(Construct c, ShipNetworkState S, int i)
    {
        ref var t = ref S.Totes[i];
        var (node, edge, task, held) = (t.Node, t.Edge, t.Task, t.Held);
        var gunName = t.Gun >= 0 && t.Gun < S.Guns.Length ? S.Guns[t.Gun].Name : "a gun";
        switch (RailTotes.Step(S, ref t, RailTotePace))
        {
            case RailTotes.Ride.Lost:
            {
                var rounds = t.Units * ConstructAmmo.RoundsPerUnit;
                Say(S, $"RAIL TOTE LOST: the rail at FR {ShipNetworkState.FrameOf(S, t.Edge):0} was cut under it{(rounds > 0 ? $", {rounds} rounds for {gunName} gone" : "")}. Splice it at a service hatch");
                Constructs.Events.Add($"construct {c.Id}: a rail tote ({rounds} rounds, for {gunName}) lost on the cut run {t.Edge}");
                RemoveTote(S, i);
                return false;
            }
            case RailTotes.Ride.Held when !held:
                Say(S, $"RAIL TOTE HELD at FR {NodeFrame(S, t.Node):0}: every rail on to {(t.Task == ToteTask.Out ? gunName : "its store")} is cut. Splice one and it goes on");
                break;
            case RailTotes.Ride.Arrived when t.Task == ToteTask.Out:
            {
                if (t.Gun >= 0 && t.Gun < S.Guns.Length)
                {
                    var used = FillGun(c, S.Guns[t.Gun].Part, t.Units);
                    t.Units -= (byte)used;
                    Constructs.Events.Add($"construct {c.Id}: a rail tote filled {gunName} with {used * ConstructAmmo.RoundsPerUnit} rounds");
                }
                (t.Task, t.Goal) = (ToteTask.Back, t.Home);
                RailTotes.Orient(S, ref t);
                break;
            }
            case RailTotes.Ride.Arrived:
            {
                if (t.Units > 0)
                    PutBack(c, S, ref t);
                RemoveTote(S, i);
                return false;
            }
        }
        if (t.Node != node || t.Edge != edge || t.Task != task || t.Held != held)
            S.TotesDirty = true;
        return true;
    }

    /// <summary>A notice for everyone aboard, after any other this second (a cut's alarm, another gun's) rather than over it.</summary>
    private static void Say(ShipNetworkState S, string said) => S.Alarm = S.Alarm == null ? said : S.Alarm + ". " + said;

    private static void RemoveTote(ShipNetworkState S, int i)
    {
        S.Totes[i] = S.Totes[--S.ToteCount];
        S.TotesDirty = true;
    }

    /// <summary>A spot's frame along the ship, for the player's text.</summary>
    private static double SpotFrame(ShipNetworkState S, RailSpot s) => RailTotes.At(S.N, s) is var p && S.D.Stacked ? p.Y : p.Z;

    /// <summary>A node's frame along the ship, for the player's text.</summary>
    private static double NodeFrame(ShipNetworkState S, int node) => S.D.Stacked ? S.N.Nodes[node].Y : S.N.Nodes[node].Z;

    /// <summary>Rounds a gun's store holds when full.</summary>
    private static int GunCapacity(Construct c, int part)
    {
        var d = c.DefOf(part);
        return d.Role == PartRole.AmmoBox ? d.BoxRounds : ConstructStorage.Capacity(c, part) * ConstructAmmo.RoundsPerUnit;
    }

    /// <summary>A tote's <paramref name="units"/> of bulk ammo into a gun's store, as far as it has room: the units used.</summary>
    private int FillGun(Construct c, int part, int units)
    {
        if (part >= c.PartCount || !c.Parts[part].Working || units <= 0)
            return 0;
        var d = c.DefOf(part);
        if (d.Role == PartRole.AmmoBox)
        {
            var room = d.BoxRounds - c.Parts[part].Rounds;
            var use = Math.Min(units, Math.Max(0, room) / ConstructAmmo.RoundsPerUnit);
            if (use <= 0)
                return 0;
            c.Parts[part].Rounds = (ushort)Math.Min(d.BoxRounds, c.Parts[part].Rounds + use * ConstructAmmo.RoundsPerUnit);
            Constructs.NoteAmmo(c, part);
            return use;
        }
        return Constructs.Deposit(c, part, units, (byte)RecyclingTable.Current.IdOf(ConstructAmmo.Material));
    }

    /// <summary>A tote home with ammo the gun had no room for: back into the bin it came from, else another on the rails (never dropped silently).</summary>
    private void PutBack(Construct c, ShipNetworkState S, ref RailTote t)
    {
        var ammo = (byte)RecyclingTable.Current.IdOf(ConstructAmmo.Material);
        if (t.From >= 0 && t.From < c.PartCount && c.DefOf(t.From).IsBin)
            t.Units -= (byte)Constructs.Deposit(c, t.From, t.Units, ammo);
        foreach (var (part, _) in S.ToteStores)
            if (t.Units > 0 && part < c.PartCount)
                t.Units -= (byte)Constructs.Deposit(c, part, t.Units, ammo);
        if (t.Units > 0)
            Console.WriteLine($"[totes] construct {c.Id}: a rail tote came home with {t.Units * ConstructAmmo.RoundsPerUnit} rounds and no bin on the rails had room: they are lost");
    }

    /// <summary>A gun store's second: its feed worked out, a tote sent when it is low and one can go, and the crew told once when none can.</summary>
    private void GunFeedStep(Construct c, ShipNetworkState S, int k)
    {
        ref var g = ref S.Guns[k];
        if (g.Part >= c.PartCount)
            return;
        var rounds = ConstructAmmo.RoundsIn(Constructs, c, g.Part);
        var cap = GunCapacity(c, g.Part);
        var feed = GunFeed.Full;
        for (var i = 0; i < S.ToteCount; i++)
            if (S.Totes[i].Gun == k && S.Totes[i].Task == ToteTask.Out)
                feed = GunFeed.Coming;
        if (feed != GunFeed.Coming && c.Parts[g.Part].Working && rounds < cap * RailTotes.AskBelow)
            feed = !g.Landing.Some ? GunFeed.NoRail : S.ToteCount >= RailTotes.Max ? g.Feed is GunFeed.NoStock or GunFeed.Cut ? g.Feed : GunFeed.Full : SendTote(c, S, k, cap - rounds);
        if (feed != g.Feed)
            (g.Feed, S.TotesDirty) = (feed, true);
        if (feed is GunFeed.NoRail or GunFeed.NoStock or GunFeed.Cut && g.Told != feed)
            Say(S, feed switch
            {
                GunFeed.NoRail => $"{g.Name}: {rounds} rounds left, and no rail comes within a hoist's reach of it ({RailTotes.HoistReach:0.#} m): give it a rail in the Ship Designer's Service view",
                GunFeed.NoStock => $"{g.Name}: {rounds} rounds left, and no bin on the rails holds ammo: load ammo into a bin by the rails (the hold's)",
                _ => $"{g.Name}: {rounds} rounds left, and every rail from the ammo to it is cut: splice the rail",
            });
        g.Told = feed is GunFeed.Full or GunFeed.Coming ? GunFeed.Full : feed;
    }

    private bool AnyStock(Construct c, ShipNetworkState S, int ammo)
    {
        foreach (var (part, _) in S.ToteStores)
            if (part < c.PartCount && c.Parts[part].Working && Constructs.StoreOf(c, part) is { Amount: > 0 } st && st.Material == ammo)
                return true;
        return false;
    }

    /// <summary>A tote loaded at the nearest bin on the uncut rails with ammo, sent to gun <paramref name="k"/>: Coming, or why none could go.</summary>
    private GunFeed SendTote(Construct c, ShipNetworkState S, int k, int wantRounds)
    {
        ref var g = ref S.Guns[k];
        var ammo = RecyclingTable.Current.IdOf(ConstructAmmo.Material);
        if (!AnyStock(c, S, ammo))
            return GunFeed.NoStock; // (before the rail searches: an empty hold costs a low gun nothing a second)
        Span<float> distA = stackalloc float[CallOfSlop.ShipDesigner.ShipNetwork.MaxNodes];
        Span<float> distB = stackalloc float[CallOfSlop.ShipDesigner.ShipNetwork.MaxNodes];
        Span<byte> prev = stackalloc byte[CallOfSlop.ShipDesigner.ShipNetwork.MaxNodes];
        RailTotes.Paths(S, S.N.Edges[g.Landing.Edge].A, distA, prev);
        RailTotes.Paths(S, S.N.Edges[g.Landing.Edge].B, distB, prev);
        var (best, bestD) = (-1, float.MaxValue);
        for (var s = 0; s < S.ToteStores.Length; s++)
        {
            var (part, land) = S.ToteStores[s];
            if (part >= c.PartCount || !c.Parts[part].Working || Constructs.StoreOf(c, part) is not { Amount: > 0 } st || st.Material != ammo)
                continue;
            if (RailTotes.SpotDist(S, g.Landing, distA, distB, land) is var dd && dd < bestD)
                (bestD, best) = (dd, s);
        }
        if (best < 0)
            return GunFeed.Cut;
        var (from, home) = S.ToteStores[best];
        var want = Math.Clamp((wantRounds + ConstructAmmo.RoundsPerUnit - 1) / ConstructAmmo.RoundsPerUnit, 1, RailTotes.Units);
        var units = Constructs.Withdraw(c, from, want);
        if (units <= 0)
            return GunFeed.NoStock;
        var he = S.N.Edges[home.Edge];
        ref var t = ref S.Totes[S.ToteCount++];
        t = new RailTote
        {
            Node = he.A, Edge = home.Edge, Next = he.B, T = home.T, Goal = g.Landing, Home = home, Units = (byte)units, Task = ToteTask.Out, Gun = (sbyte)k, From = from,
        };
        RailTotes.Orient(S, ref t); // (loaded part way along a run: it sets off the shorter way)
        S.TotesDirty = true;
        Constructs.Events.Add($"construct {c.Id}: a rail tote loaded {units * ConstructAmmo.RoundsPerUnit} rounds at FR {SpotFrame(S, home):0} for {g.Name}, {bestD:0} m of rail");
        return GunFeed.Coming;
    }
}
