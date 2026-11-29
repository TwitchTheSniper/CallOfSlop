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
/// Every fix is checked after it runs (<see cref="Holds"/>): it must clear its own problem, add no error and leave no more problems than
/// before, or it is taken back. "fix" and "fixAll" are one editor command each, so one undo takes either back whole.
/// </summary>
public static class DesignFixes
{
    /// <summary>The most fixes one Fix all makes (each costs a check or two: it stops a fix that keeps making new work).</summary>
    public const int MaxAll = 32;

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

    /// <summary>Did a fix hold: its own problem gone, no new error, no more problems than before, and one error fewer when it fixed an
    /// error (an unlinked socket whose error only changed its words, "isn't a Bridge" to "needs a Bridge", is not fixed).</summary>
    public static bool Holds(DesignScene.Issue fixedOne, DesignScene.Check before, DesignScene.Check after) =>
        Errors(after) <= Errors(before) - (fixedOne.Level == "error" ? 1 : 0) && after.Issues.Count <= before.Issues.Count
        && !after.Issues.Any(i => i.Text == fixedOne.Text && i.What == fixedOne.What);

    private static int Errors(DesignScene.Check c) => c.Issues.Count(i => i.Level == "error");

    /// <summary>The issue a "fix" command names: by its text and what it points at (the n-th of those alike).</summary>
    public static DesignScene.Issue? Find(DesignScene.Check c, string text, string what, int n) =>
        c.Issues.Where(i => i.Text == text && i.What == what && i.Fix.Length > 0).Skip(Math.Max(0, n)).FirstOrDefault();
}
