namespace CallOfSlop;

/// <summary>
/// Creative Sandbox's game speed, a debug aid (the inventory's Speed panel, UiSandboxSpeed.cs): the host runs 1, 2, 4 or 8
/// whole server ticks of <see cref="World.TickDt"/> each per tick of real time, so nothing simulates with a bigger step and
/// the factories, physics and machines behave as they do at 1x, only sooner. Only where no joined player would see it
/// (single player, or a host alone with bots): a client's clock runs at real time, so it stays 1x with anyone joined.
/// What reads wall time (some timers and effects) is not sped up. A tick costs what it costs: past the frame's budget the
/// game reaches less than the speed asked, and the panel shows what it got.
/// </summary>
public sealed partial class Game
{
    public static readonly int[] TimeScales = [1, 2, 4, 8];

    /// <summary>The speed asked for (1 = normal). Not saved: every game starts at 1x.</summary>
    public int TimeScaleWanted { get; set; } = 1;

    /// <summary>The speed the main loop uses now: the one asked for where it is allowed, else 1.</summary>
    public int TimeScale => TimeScaleWanted > 1 && TimeScaleAllowed ? TimeScaleWanted : 1;

    /// <summary>Creative Sandbox on this game's server, in play, with no other person joined.</summary>
    public bool TimeScaleAllowed => IsServer && NoclipCreative && Phase == MatchPhase.Playing && !OtherHumanJoined();

    /// <summary>The speed reached over the last second of real time (ticks run / 60), for the panel.</summary>
    public float TimeScaleReached { get; private set; } = 1f;

    private double _tsSince = -1;
    private int _tsTicks;

    private bool OtherHumanJoined()
    {
        foreach (var p in Players.Values)
            if (p.Bot == null && p.Id != LocalId)
                return true;
        return false;
    }

    /// <summary>Counts the server ticks run this frame towards <see cref="TimeScaleReached"/>.</summary>
    private void TimeScaleCount(double now, int ticks)
    {
        if (_tsSince < 0 || now < _tsSince)
            _tsSince = now;
        _tsTicks += ticks;
        if (now - _tsSince >= 1.0)
        {
            TimeScaleReached = (float)(_tsTicks / ((now - _tsSince) * World.TickRate));
            _tsSince = now;
            _tsTicks = 0;
        }
    }
}
