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
        public int Parts; // ...and the body's part count then: a rebuild that renumbers its parts drops the short
        public long Until; // Environment.TickCount64 it ends at
    }

    /// <summary>Is part <paramref name="part"/> shorted now? Nothing to read on a body never stung.</summary>
    public static bool Shorted(Construct c, int part)
    {
        if (c.ShortCount == 0)
            return false;
        var now = Environment.TickCount64;
        for (var i = 0; i < c.ShortCount; i++)
        {
            ref var s = ref c.Shorts![i];
            if (s.Part == part && s.Parts == c.PartCount && now < s.Until)
                return true;
        }
        return false;
    }

    /// <summary>Server: shorts part <paramref name="part"/> for <see cref="Ms"/> from now (again: from now). Spent shorts are dropped first.</summary>
    public static void Add(Construct c, int part)
    {
        c.Shorts ??= new Short[Max];
        var now = Environment.TickCount64;
        var n = 0;
        for (var i = 0; i < c.ShortCount; i++)
            if (c.Shorts[i].Until > now && c.Shorts[i].Parts == c.PartCount && c.Shorts[i].Part != part)
                c.Shorts[n++] = c.Shorts[i];
        if (n == Max)
        {
            Array.Copy(c.Shorts, 1, c.Shorts, 0, Max - 1); // (the oldest gives way)
            n--;
        }
        c.Shorts[n++] = new Short { Part = part, Parts = c.PartCount, Until = now + Ms };
        c.ShortCount = n;
    }

    /// <summary>Seconds left on part <paramref name="part"/>'s short, 0 when none.</summary>
    public static float SecondsLeft(Construct c, int part)
    {
        var now = Environment.TickCount64;
        for (var i = 0; i < c.ShortCount; i++)
            if (c.Shorts![i].Part == part && c.Shorts[i].Parts == c.PartCount && now < c.Shorts[i].Until)
                return (c.Shorts[i].Until - now) / 1000f;
        return 0;
    }
}

public sealed partial class Construct
{
    public ConstructShorts.Short[]? Shorts; // parts a Spider's stinger shorted (ConstructShorts; made on the first sting)
    public int ShortCount;
}
