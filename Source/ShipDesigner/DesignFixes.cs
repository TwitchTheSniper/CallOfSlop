using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The Checks list's automatic fixes (Karl, 2026-11-29: "Can we also add automatic fixes to the ship designer?"). A check that has one
/// safe, mechanical answer carries it on its <see cref="DesignScene.Issue"/> as an editor command (<see cref="DesignScene.Issue.Fix"/>)
/// and a button label; the page and the game's screen show a Fix button beside it and Fix all over the list. A fix never restyles the
/// ship (no new shapes, no hull fill): it centres, links, unlinks, slides or fits what the message
/// already tells the player to do. Problems that need the player's eye carry no fix and stay warnings. The two that change the layout are
/// bounded: a room through the skin has its walls brought in at most <see cref="MaxRoomMove"/>, and a door or window with no wall to sit
/// in (it opens nowhere) is removed.
/// Every fix is checked after it runs (<see cref="Holds"/>): it must clear its own problem and add none, or it is taken back. A fix that
/// adds to the ship (an airlock room, a connector) is <see cref="DesignScene.Issue.Alone"/>: its own button only, never Fix all. "fix" and "fixAll" are one editor command each, so one undo takes either back whole.
/// </summary>
public static class DesignFixes
{
    /// <summary>The most fixes one Fix all makes (each costs a check or two: it stops a fix that keeps making new work).</summary>
    public const int MaxAll = 32;

    /// <summary>The most one Fix all works before it stops (ms); each fix costs a run of the checks, a few times slower in the web page.</summary>
    public const int MaxAllMs = 1500;

    /// <summary>The most a room's walls move in all to fit the skin (fitRoom, m); a room that needs more is the player's to redraw.</summary>
    public const double MaxRoomMove = 2;

    /// <summary>An editor command as the JSON an issue carries.</summary>
    public static string Op(string op, params (string K, JsonNode? V)[] fields)
    {
        var o = new JsonObject { ["op"] = op };
        foreach (var (k, v) in fields)
            o[k] = v;
        return o.ToJsonString();
    }

    /// <summary>
    /// Did a fix hold: one fewer of its own problem (two alike count apart), no problem that wasn't there before and none more often (a
    /// fix that trades an error for a new warning, or rewords it, "isn't a Bridge" to "needs a Bridge", is not a fix), and no room lost a
    /// way to a neighbour (a room brought in off another drops their automatic door with no warning). Found 2026-11-29 by a second
    /// opinion (Gemini Neon): the first rule, counts only, kept an error traded for a warning and could never fix two problems alike.
    /// </summary>
    public static bool Holds(DesignScene.Issue fixedOne, DesignScene.Check before, DesignScene.Check after)
    {
        var was = Tally(before);
        var now = Tally(after);
        var key = (fixedOne.Level, fixedOne.Text, fixedOne.What);
        if (now.GetValueOrDefault(key) >= was.GetValueOrDefault(key))
            return false;
        foreach (var (k, n) in now)
            if (n > was.GetValueOrDefault(k))
                return false;
        foreach (var (room, nb) in before.Joined)
        {
            var an = after.Joined.GetValueOrDefault(room);
            if (nb.Any(b => an is null || !an.Contains(b)))
                return false;
        }
        return true;
    }

    private static Dictionary<(string, string, string), int> Tally(DesignScene.Check c)
    {
        var t = new Dictionary<(string, string, string), int>();
        foreach (var i in c.Issues)
            t[(i.Level, i.Text, i.What)] = t.GetValueOrDefault((i.Level, i.Text, i.What)) + 1;
        return t;
    }

    /// <summary>The issue a "fix" command names: by its text and what it points at (the n-th of those alike).</summary>
    public static DesignScene.Issue? Find(DesignScene.Check c, string text, string what, int n) =>
        c.Issues.Where(i => i.Text == text && i.What == what && i.Fix.Length > 0).Skip(Math.Max(0, n)).FirstOrDefault();
}
