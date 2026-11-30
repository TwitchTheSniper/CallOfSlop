using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// A short celebration in the middle of the screen when a faction teaches the player a technology or they fit a tool upgrade. It
/// reads what every peer has: the faction table's per-player masks (<see cref="FactionTable.PlayerLearnt"/>) and the hands state's
/// tool levels, so each player in co-op sees their own. The watcher compares a few bytes a frame and only makes strings when
/// something is learnt; the celebration waits out the opening, the workbench and the menus, and plays one at a time. (The
/// Logbook's Technologies page went with the story, 2026-11-21.)
/// </summary>
public sealed partial class Ui
{
    /// <summary>How long one celebration stays (s), its rise and its fade.</summary>
    private const double CelShow = 5.0, CelIn = 0.35, CelOut = 0.7;
    public const string ShellFirstTitle = "FIRST ROBOT SHELL"; // (GameMilestones: dropped once its wearer is out of the shell)
    private bool _celShellSeen;

    /// <summary>For the first seconds in a game what is already known is taken as known (a join, a load, a save's levels): no celebration.</summary>
    private const double CelSettle = 4.0;

    private Game? _celGame;
    private byte _celSelf = byte.MaxValue;
    private double _celFrom, _celLast = -1, _celT = -1; // the watcher's start; the last frame; the current one's age (-1: none showing)
    private int _celVersion = -1;
    private readonly byte[] _celMask = new byte[FactionTable.MaxStory];
    private readonly byte[] _celLevels = new byte[(int)ToolStat.COUNT];
    private readonly (string Title, string Name, string Line, string Hint)[] _celQ = new (string, string, string, string)[8];
    private int _celHead, _celCount;
    private readonly float[] _celWidth = new float[4]; // the current one's line widths at the font's own size (measured once)

    /// <summary>A technology's line as the table holds it ("Remote Control (Registered): Remote Transmitter, ..."), in its parts.</summary>
    private static (string Name, string Tier, string Parts) TechLine(string line)
    {
        var colon = line.IndexOf("): ", StringComparison.Ordinal);
        if (colon < 0)
            return (line, "", "");
        var open = line.LastIndexOf(" (", colon, StringComparison.Ordinal);
        return open < 0 ? (line[..colon], "", line[(colon + 3)..]) : (line[..open], line[(open + 2)..colon], line[(colon + 3)..]);
    }

    /// <summary>
    /// "Your Assemblers build X, Y." for a technology's parts, naming the Press for those a die presses now (Press phase 5: a preset part with
    /// no Assembler recipe): "Your Assemblers build X; your Presses press Y." Made when the rows are (not per frame).
    /// </summary>
    private static string MakersLine(string parts)
    {
        var built = new List<string>();
        var pressed = new List<string>();
        foreach (var name in parts.Split(", "))
            (ConstructParts.Find(name) is { } d && AssemblingTable.PressedDieOf(d) is not null ? pressed : built).Add(name);
        return pressed.Count == 0 ? $"Your Assemblers build {parts}."
            : built.Count == 0 ? $"Your Presses press {string.Join(", ", pressed)}."
            : $"Your Assemblers build {string.Join(", ", built)}; your Presses press {string.Join(", ", pressed)}.";
    }

    private void CelAdd(string title, string name, string line, string hint)
    {
        if (_celCount == _celQ.Length) // (a flood: the oldest waiting one gives way)
        {
            _celHead = (_celHead + 1) % _celQ.Length;
            _celCount--;
        }
        _celQ[(_celHead + _celCount) % _celQ.Length] = (title, name, line, hint);
        _celCount++;
    }

    /// <summary>Each frame in a game: what the local player has learnt since last frame goes in the queue.</summary>
    private void CelWatch(Game game, double now)
    {
        var self = game.LocalId;
        var t = game.FactionTable;
        if (!ReferenceEquals(game, _celGame) || self != _celSelf)
        {
            (_celGame, _celSelf, _celFrom, _celVersion, _celCount, _celT) = (game, self, now, -1, 0, -1);
            _celLevels.AsSpan().Clear();
            _celMask.AsSpan().Clear();
        }
        while (game.Celebrations.TryDequeue(out var c)) // (what the server or this peer's own code decided: GameCelebrate.cs)
            CelAdd(c.Title, c.Name, c.Line, "");
        if (self == byte.MaxValue)
            return;
        var settling = now - _celFrom < CelSettle;
        var hint = "";
        if (t.Version != _celVersion)
        {
            _celVersion = t.Version;
            var count = Math.Min(t.StoryTech.Length, Math.Min(t.StoryNames.Length, FactionTable.MaxStory));
            for (var f = 0; f < FactionTable.MaxStory; f++)
            {
                var m = t.PlayerLearnt[self * FactionTable.MaxStory + f];
                var fresh = (byte)(m & ~_celMask[f]);
                _celMask[f] = m;
                if (fresh == 0 || settling || f >= count)
                    continue;
                for (var k = 0; k < t.StoryTech[f].Length && k < 8; k++)
                    if ((fresh & (1 << k)) != 0)
                    {
                        var (name, _, parts) = TechLine(t.StoryTech[f][k]);
                        var list = parts.Split(", ");
                        if (list.Length > 3)
                            parts = $"{string.Join(", ", list.Take(3))} and {list.Length - 3} more";
                        CelAdd("TECHNOLOGY LEARNT", name, parts.Length > 0 ? $"Taught by {t.StoryNames[f]}. {MakersLine(parts)}" : $"Taught by {t.StoryNames[f]}.", hint);
                    }
            }
        }
        if (!game.SandboxOn)
            return;
        var creative = game.SandboxInfiniteParts;
        var table = ToolUpgrades.Current;
        for (var s = 0; s < _celLevels.Length; s++)
        {
            var level = game.SandboxHands.Level(self, (ToolStat)s);
            var was = _celLevels[s];
            _celLevels[s] = level;
            if (level <= was || settling || creative)
                continue;
            var st = table.Of((ToolStat)s);
            var tool = ToolUpgrades.ToolName(st.Tool);
            tool = char.ToUpperInvariant(tool[0]) + tool[1..];
            CelAdd("TOOL UPGRADE", st.Function ? $"{tool}: {st.Name}" : $"{tool}: {st.Name} Mk {level + 1}",
                st.About.Length > 0 ? st.About : $"Your {table.Gives((ToolStat)s, level)}.", hint);
        }
    }

    /// <summary>
    /// Each frame in a game (Program.cs, after the HUD): the watcher, then the current celebration, unless <paramref name="hold"/>
    /// (the opening, a ride, the workbench) or a menu is up, when it waits where it is. Returns true when one began this frame
    /// (the caller plays its sound).
    /// </summary>
    public bool DrawCelebration(Game game, double now, bool hold)
    {
        CelWatch(game, now);
        var dt = _celLast < 0 ? 0 : Math.Clamp(now - _celLast, 0, 0.25);
        _celLast = now;
        if (_celCount == 0 || hold || PauseOpen || MenuOpen)
            return false;
        var began = false;
        if (_celT < 0)
        {
            _celT = 0;
            began = true;
            var c = _celQ[_celHead];
            _celWidth[0] = ImGui.CalcTextSize(c.Title).X;
            _celWidth[1] = ImGui.CalcTextSize(c.Name).X;
            _celWidth[2] = ImGui.CalcTextSize(c.Line).X;
            _celWidth[3] = ImGui.CalcTextSize(c.Hint).X;
        }
        else
            _celT += dt;
        if (began)
            _celShellSeen = false;
        if (_celQ[_celHead].Title == ShellFirstTitle)
        {
            // (the shell's first card is about the shell: once its wearer is back in their body, the shell docked in its pod or
            // left, it fades at once; seen in the shell first, as the card can come a moment before the shell's own message)
            if (game.Local is { InShell: true })
                _celShellSeen = true;
            else if (_celShellSeen && _celT < CelShow - CelOut)
                _celT = CelShow - CelOut;
        }
        if (_celT >= CelShow)
        {
            _celQ[_celHead] = default;
            _celHead = (_celHead + 1) % _celQ.Length;
            _celCount--;
            _celT = -1;
            return false;
        }
        DrawCelebrationCard(_celQ[_celHead], (float)_celT);
        return began;
    }

    private void DrawCelebrationCard((string Title, string Name, string Line, string Hint) c, float t)
    {
        var vp = ImGui.GetMainViewport();
        var dl = ImGui.GetForegroundDrawList();
        var font = ImGui.GetFont();
        var fs = ImGui.GetFontSize();
        var a = t < CelIn ? t / (float)CelIn : t > CelShow - CelOut ? (float)((CelShow - t) / CelOut) : 1f;
        a = Math.Clamp(a, 0f, 1f);
        var rise = t < CelIn ? t / (float)CelIn : 1f;
        var pop = 1f + 0.25f * MathF.Max(0f, 1f - rise) * MathF.Sin(rise * MathF.PI); // (a little overshoot as it comes in)
        float2 centre = new(vp.WorkPos.X + vp.WorkSize.X * 0.5f, vp.WorkPos.Y + vp.WorkSize.Y * 0.34f);

        var pxTitle = SubtitlePx(17f);
        var pxName = SubtitlePx(34f) * pop;
        var pxLine = SubtitlePx(15f);
        var pxHint = SubtitlePx(12f);
        var width = MathF.Max(MathF.Max(_celWidth[0] * pxTitle / fs, _celWidth[1] * pxName / fs), _celWidth[2] * pxLine / fs) + 80 * _scale;
        var lineH = pxLine * 1.25f;
        var height = pxTitle * 1.4f + pxName * 1.25f + lineH + pxHint * 1.6f + 36 * _scale;
        var top = centre.Y - height * 0.5f;

        // Rays behind it, turning slowly, and sparks flying out as it comes: a few dozen shapes, worked out from the age alone.
        var gold = new System.Numerics.Vector3(1f, 0.78f, 0.3f);
        var reach = width * 0.48f;
        for (var i = 0; i < 14; i++)
        {
            var ang = i * (MathF.Tau / 14) + t * 0.25f;
            var (sn, cs) = MathF.SinCos(ang);
            var len = reach * (0.75f + 0.25f * MathF.Sin(i * 2.3f + t * 1.7f)) * rise;
            ImDrawListExtensions.AddLine(dl, centre + new float2(cs, sn) * (height * 0.3f), centre + new float2(cs, sn) * len,
                Hud.Colour(gold, a * 0.13f), 5f * _scale);
        }
        if (t < 2.2f)
            for (var i = 0; i < 36; i++)
            {
                var ang = i * 2.39996f; // (the golden angle: an even spread with no table)
                var (sn, cs) = MathF.SinCos(ang);
                var speed = (180f + 140f * ((i * 37 % 17) / 17f)) * _scale;
                var age = t - (i % 4) * 0.06f;
                if (age <= 0)
                    continue;
                var at = centre + new float2(cs * 1.4f, sn) * (speed * age) + new float2(0, 60f * _scale * age * age);
                var fade = Math.Clamp(1f - age / 2f, 0f, 1f) * a;
                var tint = (i % 3) switch { 0 => gold, 1 => SubtitleTint, _ => new System.Numerics.Vector3(1f, 1f, 1f) };
                ImDrawListExtensions.AddCircleFilled(dl, in at, (2.5f + i % 3) * _scale, Hud.Colour(tint, fade), 6);
            }

        // The card.
        ImDrawListExtensions.AddRectFilled(dl, new float2(centre.X - width * 0.5f, top), new float2(centre.X + width * 0.5f, top + height),
            Hud.Colour(new System.Numerics.Vector3(0.05f, 0.05f, 0.07f), a * 0.82f), 8 * _scale, ImDrawFlags.None);
        ImDrawListExtensions.AddRectFilled(dl, new float2(centre.X - width * 0.5f, top), new float2(centre.X + width * 0.5f, top + 3 * _scale),
            Hud.Colour(gold, a), 0, ImDrawFlags.None);
        var y = top + 14 * _scale;
        CelText(dl, font, c.Title, _celWidth[0] * pxTitle / fs, pxTitle, centre.X, y, gold, a);
        y += pxTitle * 1.4f;
        CelText(dl, font, c.Name, _celWidth[1] * pxName / fs, pxName, centre.X, y, SubtitleTint, a);
        y += pxName * 1.25f;
        CelText(dl, font, c.Line, _celWidth[2] * pxLine / fs, pxLine, centre.X, y, new System.Numerics.Vector3(0.85f, 0.85f, 0.88f), a);
        y += lineH + 6 * _scale;
        CelText(dl, font, c.Hint, _celWidth[3] * pxHint / fs, pxHint, centre.X, y, new System.Numerics.Vector3(0.6f, 0.6f, 0.65f), a);
    }

    private static void CelText(ImDrawListPtr dl, ImFontPtr font, string text, float w, float px, float cx, float y, System.Numerics.Vector3 rgb, float a)
    {
        var at = new float2(cx - w * 0.5f, y);
        var off = MathF.Max(1f, px / 14f);
        dl.AddText(font, px, at + new float2(off, off), Hud.Colour(System.Numerics.Vector3.Zero, a * 0.8f), text);
        dl.AddText(font, px, at, Hud.Colour(rgb, a), text);
    }
}
