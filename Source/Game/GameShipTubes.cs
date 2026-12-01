namespace CallOfSlop;

/// <summary>
/// Ship logistics' second step in play (phase B5; four-concepts neon/10 sections 10.3 and 10.4; the data and the rides are
/// Constructs/ShipTubes.cs). Server only, once a second, for every design body whose serviced machines keep spares:
/// <list type="bullet">
/// <item><b>Ask.</b> A machine whose spares and those on their way come to <see cref="ShipTubes.AskAt"/> asks for one; six carriers ride a
/// ship at most.</item>
/// <item><b>Send.</b> The nearest part store on the uncut tubes holding the spare gives it up there and then: the part is in the carrier
/// from now on, so a save or a cut never makes or loses one by magic.</item>
/// <item><b>Ride.</b> At <see cref="ShipTubes.Speed"/> along the runs with a tube. A tube cut under a carrier loses it and its part (everyone
/// aboard is told where); a carrier whose every way on is cut waits at its node until a splice opens one.</item>
/// <item><b>Land.</b> At the machine's hatch the spare goes into its rack; a shell on its rounds fits it (GameNetworkShells.cs).</item>
/// </list>
/// A machine that is short and can't be served says why once (no tube to it, no spare in a store on the tubes, the tubes cut), and the
/// Services map shows each machine's spares and the carriers riding (UI/UiServicesMap.cs).
/// </summary>
public sealed partial class Game
{
    /// <summary>Checks only: seconds of tube riding a second (<c>--tubes</c> runs them faster).</summary>
    public static float ShipTubePace = 1f;

    /// <summary>Server, once a second (NetCablesTick): every design's tube carriers and its machines' asks.</summary>
    private void ShipTubesTick()
    {
        foreach (var c in Constructs.Bodies)
        {
            if (c.NetState is not { } S || c.Wreck || S.Spares.Length == 0 && S.TubeCount == 0)
                continue;
            S.TubesReadAt = Environment.TickCount64; // (the host's map moves its carriers on from this second's step, as a client's does)
            for (var i = 0; i < S.TubeCount;)
                i += TubeStep(c, S, i) ? 1 : 0; // (false: the carrier at i went, the last moved into its slot)
            for (var k = 0; k < S.Spares.Length; k++)
                SpareFeedStep(c, S, k);
        }
    }

    /// <summary>One carrier's second. False when it went (lost, or landed).</summary>
    private bool TubeStep(Construct c, ShipNetworkState S, int i)
    {
        ref var t = ref S.Tubes[i];
        var (node, edge, held) = (t.Node, t.Edge, t.Held);
        var item = ConstructParts.Def(t.Item).Name;
        var forName = t.Stock >= 0 && t.Stock < S.Spares.Length ? S.Spares[t.Stock].Name : "a machine";
        switch (ShipTubes.Step(S, ref t, ShipTubePace))
        {
            case ShipTubes.Ride.Lost:
                Say(S, $"TUBE CARRIER LOST: the tube at FR {ShipNetworkState.FrameOf(S, t.Edge):0} was cut under it, a {item} for {forName} gone. Splice it at a service hatch");
                Constructs.Events.Add($"construct {c.Id}: a tube carrier ({item}, for {forName}) lost on the cut run {t.Edge}");
                RemoveTube(S, i);
                return false;
            case ShipTubes.Ride.Held when !held:
                Say(S, $"TUBE CARRIER HELD at FR {NodeFrame(S, t.Node):0}: every tube on to {forName} is cut. Splice one and it goes on");
                break;
            case ShipTubes.Ride.Arrived:
            {
                if (t.Stock >= 0 && t.Stock < S.Spares.Length && S.Spares[t.Stock].Spares < ShipTubes.MaxSpares)
                {
                    S.Spares[t.Stock].Spares++;
                    Constructs.Events.Add($"construct {c.Id}: a tube carrier landed a {item} at {forName} ({S.Spares[t.Stock].Spares} spare(s))");
                }
                else
                    TubeReturn(c, S, t); // (its machine went or is full: the part back into a store, never dropped silently)
                RemoveTube(S, i);
                return false;
            }
        }
        if (t.Node != node || t.Edge != edge || t.Held != held)
            S.TubesDirty = true;
        return true;
    }

    private static void RemoveTube(ShipNetworkState S, int i)
    {
        S.Tubes[i] = S.Tubes[--S.TubeCount];
        S.TubesDirty = true;
    }

    /// <summary>A carrier whose machine can't take its part: into the first store on the ship with room, else logged lost.</summary>
    private void TubeReturn(Construct c, ShipNetworkState S, in TubeCarrier t)
    {
        var d = ConstructParts.Def(t.Item);
        foreach (var (part, _) in S.TubeStores)
            if (part < c.PartCount && c.Parts[part].Working && ShipTubes.StoreKind(c.DefOf(part)) is { } k && (k.PutPart(Constructs, c, part, d, true) || k.PutPart(Constructs, c, part, d, false)))
            {
                Constructs.Events.Add($"construct {c.Id}: a tube carrier's {d.Name} had no machine to land at and went into part {part}");
                return;
            }
        Console.WriteLine($"[tubes] construct {c.Id}: a tube carrier's {d.Name} had no machine to land at and no store on the ship had room: lost");
    }

    /// <summary>A machine's second: its feed worked out, a carrier sent when it is short and one can go, and the crew told once when none can.</summary>
    private void SpareFeedStep(Construct c, ShipNetworkState S, int k)
    {
        ref var s = ref S.Spares[k];
        if (s.Part >= c.PartCount)
            return;
        var pending = 0;
        for (var i = 0; i < S.TubeCount; i++)
            if (S.Tubes[i].Stock == k)
                pending++;
        var feed = pending > 0 ? TubeFeed.Coming : TubeFeed.Full;
        var have = s.Spares + pending;
        if (c.Parts[s.Part].Working && have <= ShipTubes.AskAt && have <= ShipTubes.MaxSpares - 1)
            feed = !ShipTubes.Tubed(S.N, s.Node) ? TubeFeed.NoTube
                : S.TubeCount >= ShipTubes.Max ? s.Feed is TubeFeed.NoStock or TubeFeed.Cut ? s.Feed : feed
                : SendTube(c, S, k) is var sent && sent == TubeFeed.Coming ? sent : pending > 0 ? TubeFeed.Coming : sent;
        if (feed != s.Feed)
            (s.Feed, S.TubesDirty) = (feed, true);
        if (feed is TubeFeed.NoTube or TubeFeed.NoStock or TubeFeed.Cut && s.Told != feed)
        {
            var item = ConstructParts.Def(s.Item).Name;
            Say(S, feed switch
            {
                TubeFeed.NoTube => $"{s.Name}: {s.Spares} spare {item}{(s.Spares == 1 ? "" : "s")}, and no tube reaches its hatch",
                TubeFeed.NoStock => $"{s.Name}: {s.Spares} spare {item}{(s.Spares == 1 ? "" : "s")}, and no store on the tubes holds one: put {item}s in a storage bin aboard",
                _ => $"{s.Name}: {s.Spares} spare {item}{(s.Spares == 1 ? "" : "s")}, and every tube from the stores to it is cut: splice the tube",
            });
        }
        s.Told = feed is TubeFeed.Full or TubeFeed.Coming ? TubeFeed.Full : feed;
    }

    /// <summary>A spare taken from the nearest store on the uncut tubes that holds one and sent to machine <paramref name="k"/>: Coming, or why none could go.</summary>
    private TubeFeed SendTube(Construct c, ShipNetworkState S, int k)
    {
        ref var s = ref S.Spares[k];
        var any = false;
        foreach (var (part, _) in S.TubeStores)
            if (part < c.PartCount && c.Parts[part].Working && ShipTubes.StoreKind(c.DefOf(part)) is { } kind && kind.Holds(Constructs, c, part, s.Item) > 0)
            {
                any = true;
                break;
            }
        if (!any)
            return TubeFeed.NoStock; // (before the tube search: an empty store costs a short machine nothing a second)
        Span<float> dist = stackalloc float[CallOfSlop.ShipDesigner.ShipNetwork.MaxNodes];
        ShipTubes.Paths(S, s.Node, dist);
        var (best, bestD) = (-1, float.MaxValue);
        for (var j = 0; j < S.TubeStores.Length; j++)
        {
            var (part, node) = S.TubeStores[j];
            if (part >= c.PartCount || !c.Parts[part].Working || dist[node] >= bestD || ShipTubes.StoreKind(c.DefOf(part)) is not { } kind || kind.Holds(Constructs, c, part, s.Item) <= 0)
                continue;
            (bestD, best) = (dist[node], j);
        }
        if (best < 0)
            return TubeFeed.Cut;
        var (from, at) = S.TubeStores[best];
        var item = ConstructParts.Def(s.Item);
        if (ShipTubes.StoreKind(c.DefOf(from)) is not { } store || !store.TakePart(Constructs, c, from, item))
            return TubeFeed.NoStock;
        S.Tubes[S.TubeCount++] = new TubeCarrier { Node = at, Edge = ShipTubes.None, Next = ShipTubes.None, Goal = s.Node, Item = s.Item, Stock = (sbyte)k };
        S.TubesDirty = true;
        Constructs.Events.Add($"construct {c.Id}: a tube carrier took a {item.Name} from part {from} at FR {NodeFrame(S, at):0} for {s.Name}, {bestD:0} m of tube");
        return TubeFeed.Coming;
    }

    /// <summary>A design machine's reading: its spares by tube, and who services it.</summary>
    private static string SpareReading(Construct c, int part)
    {
        if (c.NetState is not { } S || Array.FindIndex(S.Spares, s => s.Part == part) is not (var k and >= 0))
            return "Serviced by the ship's service shells";
        var item = ConstructParts.Def(S.Spares[k].Item).Name;
        return $"{S.Spares[k].Spares}/{ShipTubes.MaxSpares} spare {item}s in its rack, brought by tube from the stores; the ship's service shells fit them on their rounds";
    }

    /// <summary>
    /// A shell's round on a machine with a hatch (GameNetworkShells.cs): each slot with a spare to hand is replaced (to the task's Tune, a
    /// spare used), the rest cleaned (never below where they were). A machine that keeps no spares by tube is cleaned only. Returns the spares used.
    /// </summary>
    internal static int ServiceRound(Construct c, ShipNetworkState S, int part, ServiceMachine m)
    {
        ref var p = ref c.Parts[part];
        var def = p.D;
        var k = Array.FindIndex(S.Spares, s => s.Part == part);
        var used = 0;
        var slots = Math.Min(m.Level.Slots.Length, ServiceTable.MaxSlots);
        var done = 0; // (a bit a slot)
        for (var n = 0; n < slots; n++)
        {
            int low = -1, lowTune = int.MaxValue; // (the most clogged slot not yet done first: the spares go where they do most)
            for (var s = 0; s < slots; s++)
                if ((done >> s & 1) == 0 && ServiceTable.TuneAt(p, def, s) is var t && t < lowTune)
                    (low, lowTune) = (s, t);
            if (low < 0)
                break;
            done |= 1 << low;
            if (k >= 0 && S.Spares[k].Spares > 0)
            {
                S.Spares[k].Spares--;
                used++;
                ServiceTable.PutTune(ref p, def, low, Math.Max(lowTune, m.Replace.To));
            }
            else
                ServiceTable.PutTune(ref p, def, low, Math.Max(lowTune, m.Clean.To));
        }
        if (used > 0)
            S.TubesDirty = true;
        return used;
    }
}
