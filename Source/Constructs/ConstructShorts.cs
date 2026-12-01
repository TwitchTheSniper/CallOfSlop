namespace CallOfSlop;

/// <summary>
/// Parts a Spider's stinger shorted (four-concepts neon/05 section 5.5; GameSpiderSting.cs): for <see cref="ConstructShorts.Ms"/> a shorted
/// machine has no power (<see cref="ConstructPower.On"/>, <see cref="ConstructRecycler.Powered"/>) and a shorted door answers nothing
/// (<see cref="ConstructDoors.Locked"/>: F, the bulkheads and a staged group leave it as the sting left it). The server's alone, not saved
/// (it lasts seconds); a joined client sees what the server's machines and doors then do. Read by a clock, so nothing steps them.
/// </summary>
public static class ConstructShorts
{
    public const int Ms = 20_000; // how long a short lasts
    public const int Max = 16; // shorts held on one body at once (the oldest gives way)

    public struct Short
    {
        public int Part; // the part index when stung...
        public int Parts; // ...the body's part count then...
        public ConstructPartDef Def; // ...and its def: a rebuild that renumbers its parts drops the short
        public long Until; // Environment.TickCount64 it ends at
    }

    /// <summary>Is part <paramref name="part"/> shorted now? Nothing to read on a body never stung.</summary>
    public static bool Shorted(Construct c, int part)
    {
        if (c.ShortCount == 0)
            return false;
        var now = Environment.TickCount64;
        if (now >= c.ShortsEnd)
        {
            c.ShortCount = 0; // (all spent: the body reads as never stung again)
            return false;
        }
        for (var i = 0; i < c.ShortCount; i++)
            if (Live(c, ref c.Shorts![i], now) && c.Shorts[i].Part == part)
                return true;
        return false;
    }

    private static bool Live(Construct c, ref Short s, long now) =>
        now < s.Until && s.Parts == c.PartCount && (uint)s.Part < (uint)c.PartCount && c.Parts[s.Part].D == s.Def;

    /// <summary>Server: shorts part <paramref name="part"/> for <see cref="Ms"/> from now (again: from now). Spent shorts are dropped first.</summary>
    public static void Add(Construct c, int part)
    {
        c.Shorts ??= new Short[Max];
        var now = Environment.TickCount64;
        var n = 0;
        for (var i = 0; i < c.ShortCount; i++)
            if (Live(c, ref c.Shorts[i], now) && c.Shorts[i].Part != part)
                c.Shorts[n++] = c.Shorts[i];
        if (n == Max)
        {
            Array.Copy(c.Shorts, 1, c.Shorts, 0, Max - 1); // (the oldest gives way)
            n--;
        }
        c.Shorts[n++] = new Short { Part = part, Parts = c.PartCount, Def = c.Parts[part].D, Until = now + Ms };
        c.ShortCount = n;
        c.ShortsEnd = now + Ms; // (the newest ends last)
    }

    /// <summary>Seconds left on part <paramref name="part"/>'s short, 0 when none.</summary>
    public static float SecondsLeft(Construct c, int part)
    {
        var now = Environment.TickCount64;
        for (var i = 0; i < c.ShortCount; i++)
            if (c.Shorts![i].Part == part && Live(c, ref c.Shorts[i], now))
                return (c.Shorts[i].Until - now) / 1000f;
        return 0;
    }
}

public sealed partial class Construct
{
    public ConstructShorts.Short[]? Shorts; // parts a Spider's stinger shorted (ConstructShorts; made on the first sting)
    public int ShortCount;
    public long ShortsEnd; // when the last of them ends (past it, ConstructShorts.Shorted empties the list)
}
