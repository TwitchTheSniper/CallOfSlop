using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>
/// Core logs on the wire (underground brief K6; the logs are CoreLogs.cs): the server sends each log that grew to every peer at most once a
/// second, with the ids it dropped, and all of them to a joiner (after the constructs, whose arrival clears the client's ConstructWorld), in
/// messages of at most <see cref="LogsPerMessage"/> logs. Only a grown log is written, so a steady tick sends nothing and allocates nothing.
/// </summary>
public sealed partial class Game
{
    private const int LogsPerMessage = 16;
    private double _coreSentAt = double.NegativeInfinity;
    private int _coreVersionSent = -1, _coreCleared = -1;
    private readonly Dictionary<ushort, int> _coreSent = new(CoreLogSet.Max + 1); // (each log's version last sent)

    private void CoreLogsTick(double now)
    {
        var set = Constructs.CoreLogs;
        if (!IsServer || set.Version == _coreVersionSent || now - _coreSentAt < 1 && now >= _coreSentAt)
            return;
        _coreVersionSent = set.Version;
        if (set.Cleared != _coreCleared)
        {
            _coreCleared = set.Cleared;
            _coreSent.Clear(); // (another world: every log is new)
        }
        _coreSentAt = now;
        var w = _w;
        var n = 0;
        var at = 0;
        foreach (var l in set.Logs)
        {
            if (_coreSent.TryGetValue(l.Id, out var v) && v == l.Version)
                continue;
            if (n == 0)
                at = CoreBegin(w, set.Dropped);
            _coreSent[l.Id] = l.Version;
            CoreLogSet.Write(w, l);
            if (++n == LogsPerMessage)
            {
                CoreSend(w, at, n, null);
                n = 0;
            }
        }
        if (n > 0)
            CoreSend(w, at, n, null);
        else if (set.Dropped.Count > 0)
            CoreSend(w, CoreBegin(w, set.Dropped), 0, null);
        foreach (var id in set.Dropped)
            _coreSent.Remove(id);
        set.Dropped.Clear();
    }

    /// <summary>Server: a joiner gets every log.</summary>
    private void SendCoreLogs(RakNetGUID to)
    {
        var set = Constructs.CoreLogs;
        var w = _w;
        var n = 0;
        var at = 0;
        foreach (var l in set.Logs)
        {
            if (n == 0)
                at = CoreBegin(w, null);
            CoreLogSet.Write(w, l);
            if (++n == LogsPerMessage)
            {
                CoreSend(w, at, n, to);
                n = 0;
            }
        }
        if (n > 0)
            CoreSend(w, at, n, to);
    }

    /// <summary>The message's head (dropped ids, a count patched in later); returns where the count is.</summary>
    private static int CoreBegin(PacketWriter w, List<ushort>? dropped)
    {
        var d = dropped == null ? 0 : Math.Min(dropped.Count, 255);
        w.Begin(Msg.CoreLogs).U8((byte)d);
        for (var k = 0; k < d; k++)
            w.U16(dropped![k]);
        var at = w.Length;
        w.U8(0);
        return at;
    }

    private void CoreSend(PacketWriter w, int at, int n, RakNetGUID? to)
    {
        w.PatchU8(at, (byte)n);
        if (to is { } guid)
            Net.SendTo(guid, w.Span, PacketReliability.ReliableOrdered);
        else
            Net.Broadcast(w.Span, PacketReliability.ReliableOrdered);
    }

    private void ReadCoreLogs(ref PacketReader r)
    {
        var set = Constructs.CoreLogs;
        if (!r.Has(1))
            return;
        int d = r.U8();
        if (!r.Has(d * 2 + 1))
        {
            Console.WriteLine("[corelog] REFUSED a core log message: it didn't read");
            return;
        }
        for (var k = 0; k < d; k++)
            set.Remove(r.U16());
        int n = r.U8();
        for (var k = 0; k < n; k++)
            if (!set.Read(ref r))
            {
                Console.WriteLine($"[corelog] REFUSED core log {k + 1} of {n}: it didn't read");
                return;
            }
    }
}
