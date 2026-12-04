using System.Text;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// What the editor tells a player about itself, written once for the game and the page (usability step 8, 2026-11-30): the key sheet the
/// ? key opens, the first-run steps the Checks dock ticks off from the design, and the designer's colours (the page's dark theme is made
/// from them, so the two front ends look alike). The catalogue carries the keys and colours (<see cref="Json"/>), the scene the steps.
/// </summary>
public static class DesignHelp
{
    /// <summary>The key sheet: the keys, what they do, and where ("" both, "game" or "page" only).</summary>
    public static readonly (string Keys, string What, string Where)[] Keys =
    [
        ("1  2  3", "Hull, Exterior, Interior", ""),
        ("4", "Slice", "game"),
        ("Ctrl+K", "Find a command, a room kind or a piece", ""),
        ("?", "This sheet", ""),
        ("F", "Frame the ship (the deck in Cutaway and Top, the room in Solo)", ""),
        ("Page Up  Page Down  ]  [", "Deck up and down (Interior)", ""),
        ("Mouse 4 or Q, held", "The quick wheel: flick to a slice and let go", "game"),
        ("Left drag", "Turn the view (pan in Top); move what is picked", ""),
        ("Right drag", "Pan the view", ""),
        ("Right click", "The menu for what is under the pointer", ""),
        ("Wheel", "Zoom", ""),
        ("Shift+drag", "Draw a room of the last kind (Interior)", ""),
        ("R  Shift+R", "Turn a picked piece (by 90 or 15 degrees)", ""),
        ("G  W  E  T", "The tool rail: Free, Move, Rotate, a window's Corners (a picked piece, body or room)", "game"),
        ("Ctrl+Z  Ctrl+Y", "Undo, redo", ""),
        ("Ctrl+C  Ctrl+X  Ctrl+V", "Copy, cut, paste what is picked", ""),
        ("Ctrl+D", "Copy what is picked in place", ""),
        ("Delete", "Remove what is picked", ""),
        ("Esc", "Stop the tool, leave Solo, drop the pick", ""),
    ];

    /// <summary>The designer's colours (0xRRGGBB): the game's editor draws with them and the page's dark theme is made from them.</summary>
    public static readonly (string Name, uint Rgb)[] Theme =
    [
        ("bg", 0x0D1217), ("panel", 0x12181E), ("chip", 0x263038), ("line", 0x2E3E4E), ("ink", 0xE8EFF5), ("ink2", 0x94A3AD),
        ("accent", 0x29578C), ("accent-ink", 0xE8EFF5), ("ok", 0x5CD17A), ("warn", 0xFFC259), ("bad", 0xFF6B4F), ("yard", 0x11181D),
    ];

    public static uint Colour(string name)
    {
        foreach (var (n, c) in Theme)
            if (n == name)
                return c;
        return 0xFF00FF;
    }

    /// <summary>A first-run step: its words, whether the design has done it, and where a click goes (as <see cref="DesignScene.Issue.Jump"/>, or "tab:T").</summary>
    public readonly record struct Step(string Label, bool Done, string Jump);

    /// <summary>The first-run steps, ticked from the design as it is (nothing is stored: a step done and undone is open again).</summary>
    public static Step[] FirstRun(ShipDesign d, DesignScene.Check c)
    {
        var rooms = d.Rooms.Count > 0;
        return
        [
            new("Shape a hull", d.Hulls.Count > 0, "tab:hull"),
            new("Draw rooms on a deck", rooms, "tab:inside"),
            new("Put in a bridge", d.Rooms.Any(r => r.Kind == "Bridge"), "room:Bridge"),
            new("Add a way aboard", rooms && !c.Issues.Any(i => i.Jump == "group:Sockets"), "group:Sockets"),
            new("Make a seat the helm", d.Pieces.Any(p => p.Kind == DesignSeats.Kind && p.Role == "Helm"), "kind:" + DesignSeats.Kind),
            new("Clear the checks' errors", rooms && !c.Issues.Any(i => i.Level == "error"), ""),
        ];
    }

    public static void FirstRunJson(ShipDesign d, DesignScene.Check c, StringBuilder sb)
    {
        sb.Append('[');
        var s = FirstRun(d, c);
        for (var i = 0; i < s.Length; i++)
            sb.Append(i > 0 ? "," : "").Append("{\"label\":").Append(DesignScene.Q(s[i].Label)).Append(",\"done\":").Append(s[i].Done ? "true" : "false")
              .Append(",\"jump\":").Append(DesignScene.Q(s[i].Jump)).Append('}');
        sb.Append(']');
    }

    /// <summary>The catalogue's part: "keys" and "theme" (each colour as "#rrggbb").</summary>
    public static void Json(StringBuilder sb)
    {
        sb.Append(",\"keys\":[").AppendJoin(',', Keys.Select(k => $"{{\"keys\":{DesignScene.Q(k.Keys)},\"what\":{DesignScene.Q(k.What)},\"where\":{DesignScene.Q(k.Where)}}}"));
        sb.Append("],\"theme\":{").AppendJoin(',', Theme.Select(t => $"{DesignScene.Q(t.Name)}:\"#{t.Rgb:x6}\"")).Append('}');
    }
}
