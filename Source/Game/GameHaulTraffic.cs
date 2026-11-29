using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>A peer's view of the station haulers out on a leg as records (the command view's logistics layer: UI/UiCommandHaulers.cs).</summary>
public sealed class HaulTrafficView
{
    /// <summary>Legs shown at most (the ones with an end in this world first, then the soonest in).</summary>
    public const int Max = 96;

    public struct Leg
    {
        public byte From, To, Power; // stations by StationMarkets.All, and the power flying it
        public int Left, Length; // ticks to its arrival at Tick, and the whole leg's
    }

    public readonly Leg[] Legs = new Leg[Max];
    public int Count;
    public uint Tick; // the server tick Left was taken at
    public int Version; // bumped when the set of legs changes
}

/// <summary>
/// Station haulers in transit, for the command view (2026-11-29, finishing trial 9: "the command view doesn't show haulers mid-leg"). A hauler
/// that is a record has no body, so the host sends the legs themselves: which two stations, whose, and how far through it is. Each peer draws a
/// marker along the line between the two ends (a station body in this world where it has one, else its planet) at the leg's share of its time,
/// moving on by its own server tick between sends. The host takes the view again every 2 s (a walk over the records, no allocation) and sends it
/// when the set of legs changed, and to each joiner.
/// </summary>
public sealed partial class Game
{
    /// <summary>This peer's view of the haulers out on a leg as records (the host's own; a client's as sent).</summary>
    public readonly HaulTrafficView HaulTraffic = new();

    private int _trafficHash, _trafficSent = -1;
    private long _trafficAt;

    /// <summary>Host, each tick space is up (after RecordsTick): the view taken again every 2 s, and sent when its legs changed.</summary>
    private void HaulTrafficTick()
    {
        if (EconTick - _trafficAt < 2 * World.TickRate)
            return;
        _trafficAt = EconTick;
        var v = HaulTraffic;
        var n = 0;
        var hash = 17;
        for (var pass = 0; pass < 2 && n < HaulTrafficView.Max; pass++) // (those with an end in this world first)
            foreach (var r in _recs)
            {
                if (n >= HaulTrafficView.Max)
                    break;
                if (r.State != RecState.Transit || r.Route >= StationMarkets.Haulers.Length)
                    continue;
                var h = StationMarkets.Haulers[r.Route];
                var (from, to) = r.AtTo ? (h.From, h.To) : (h.To, h.From); // (AtTo: bound for its route's second)
                var here = StationBodyOf(from) != 0 || StationBodyOf(to) != 0;
                if (here != (pass == 0) || from > 255 || to > 255)
                    continue;
                v.Legs[n++] = new HaulTrafficView.Leg
                {
                    From = (byte)from, To = (byte)to, Power = CrewPowers.Find(h.Power),
                    Left = (int)Math.Clamp(r.Arrive - EconTick, 0, int.MaxValue), Length = (int)Math.Clamp(r.Arrive - r.Depart, 1, int.MaxValue),
                };
                hash = hash * 31 + (int)r.Id * 7 + (int)r.Depart;
            }
        (v.Count, v.Tick) = (n, ServerTick);
        if (hash != _trafficHash)
        {
            _trafficHash = hash;
            v.Version++;
        }
        if (v.Version != _trafficSent && !Net.IsOffline)
        {
            _trafficSent = v.Version;
            WriteHaulTraffic(SbW);
            Net.Broadcast(SbW.Span, PacketReliability.ReliableOrdered);
        }
    }

    /// <summary>Server: the haulers' legs to one joiner.</summary>
    private void SendHaulTrafficTo(RakNetGUID to)
    {
        if (HaulTraffic.Count == 0)
            return;
        WriteHaulTraffic(SbW);
        Net.SendTo(to, SbW.Span, PacketReliability.ReliableOrdered);
    }

    /// <summary><see cref="Msg.HaulTraffic"/>: u32 server tick, u8 n, each (u8 from, u8 to, u8 power, u32 ticks left, u32 leg's ticks).</summary>
    private void WriteHaulTraffic(PacketWriter w)
    {
        var v = HaulTraffic;
        w.Begin(Msg.HaulTraffic).U32(v.Tick).U8((byte)v.Count);
        for (var i = 0; i < v.Count; i++)
            w.U8(v.Legs[i].From).U8(v.Legs[i].To).U8(v.Legs[i].Power).U32((uint)v.Legs[i].Left).U32((uint)v.Legs[i].Length);
    }

    /// <summary>Client: the haulers' legs (after the id).</summary>
    internal void ReadHaulTraffic(ref PacketReader r)
    {
        if (IsServer || !r.Has(5))
            return;
        var v = HaulTraffic;
        v.Tick = r.U32();
        var n = Math.Min((int)r.U8(), HaulTrafficView.Max);
        var k = 0;
        for (var i = 0; i < n && r.Has(11); i++)
        {
            var leg = new HaulTrafficView.Leg { From = r.U8(), To = r.U8(), Power = r.U8(), Left = (int)Math.Min(r.U32(), int.MaxValue), Length = (int)Math.Clamp(r.U32(), 1, int.MaxValue) };
            if (leg.From < StationMarkets.All.Length && leg.To < StationMarkets.All.Length)
                v.Legs[k++] = leg; // (a station this peer's data doesn't have is left out)
        }
        v.Count = k;
        v.Version++;
    }

    /// <summary>The share of leg <paramref name="i"/> flown now, by this peer's server tick (0 to 1).</summary>
    public float HaulTrafficShare(int i)
    {
        ref var l = ref HaulTraffic.Legs[i];
        var gone = (long)(int)(ServerTick - HaulTraffic.Tick);
        return Math.Clamp(1f - (float)((l.Left - gone) / (double)l.Length), 0f, 1f);
    }

    /// <summary>The window tool's and a check's line: the legs this peer knows of.</summary>
    internal string HaulTrafficText()
    {
        var v = HaulTraffic;
        var sb = new System.Text.StringBuilder($"{v.Count} haulers on a leg");
        for (var i = 0; i < v.Count && i < 8; i++)
            sb.Append(FormattableString.Invariant($"; {CrewPowers.Of(v.Legs[i].Power)?.Name ?? "?"} {StationMarkets.All[v.Legs[i].From].Name} -> {StationMarkets.All[v.Legs[i].To].Name} {HaulTrafficShare(i) * 100:0}%"));
        return sb.ToString();
    }
}
