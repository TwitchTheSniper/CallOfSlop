namespace CallOfSlop.ShipDesigner;

/// <summary>
/// How a piece's moving runs move (<see cref="DesignMesh.Anims"/>; the hydroponics, Karl 2026-11-29: "animated hydroponics setups").
/// Each is a vertex shader's work on the mesh as built, with no state: leaves sway, water ripples along a channel, bubbles rise up a
/// photobioreactor's tubes, drips fall from feed lines. One GLSL (<see cref="Glsl"/>) is used by all three that draw a design: the web
/// page (three.js, through Api.AnimGlsl), the in-game designer (ShipDesignerRenderer) and the game's design shader (Renderer.Design.cs),
/// so they move alike. It works on the vertex's place in the design's frame, which is the design body's rest frame in the game too.
/// </summary>
public static class DesignAnim
{
    /// <summary>A leaf or a stem swaying in the fans' draught (moves its vertices a centimetre or so across).</summary>
    public const int Sway = 1;

    /// <summary>Water running in a channel or a tray: bright ripples move along it (its colour only).</summary>
    public const int Flow = 2;

    /// <summary>Bubbles rising in a tube: light bands climb it (its colour only). Four phases (<see cref="Rise"/> + 0 to 3), so tubes side by side differ.</summary>
    public const int Rise = 3;

    /// <summary>Drops falling down a feed line or a drain (its colour only).</summary>
    public const int Drip = 7;

    /// <summary>The highest kind (the game packs a kind in a vertex's alpha: DesignParts.AnimAlpha).</summary>
    public const int Max = 7;

    /// <summary>The time the shaders are given (s), wrapped so a float keeps its precision.</summary>
    public static float Time(double seconds) => (float)(seconds % 3600.0);

    /// <summary>
    /// GLSL for the three renderers (GLSL 4.60 and GLSL ES 3.00 alike): <c>DesignAnimMove</c> moves a vertex, <c>DesignAnimTint</c> its colour.
    /// <c>kind</c> is the run's kind (0: still), <c>zup</c> 1 on a stacked (tower) design, whose up is -Z (its decks' floors face -Z); <c>t</c> is <see cref="Time"/>.
    /// </summary>
    public const string Glsl = """

        vec3 DesignAnimMove(vec3 p, float kind, float zup, float t)
        {
            if (kind < 0.5 || kind > 1.5)
                return p;
            float ph = dot(p, vec3(3.1, 1.7, 2.3)) * 1.6; // (neighbouring leaves out of step, a leaf's own corners nearly in step)
            float a = 0.011;
            float u = a * (sin(t * 1.9 + ph) + 0.45 * sin(t * 3.3 + ph * 1.9));
            float v = a * 0.8 * cos(t * 1.4 + ph * 1.3);
            float w = 0.003 * sin(t * 2.6 + ph * 2.1);
            return p + (zup > 0.5 ? vec3(u, v, w) : vec3(u, w, v));
        }

        vec3 DesignAnimTint(vec3 c, vec3 p, float kind, float zup, float t)
        {
            float h = zup > 0.5 ? -p.z : p.y; // (up: a stacked design's is -Z)
            vec2 g = zup > 0.5 ? p.xy : p.xz;
            if (kind > 1.5 && kind < 2.5)
            {
                float w = dot(g, vec2(9.0, 13.0)) - t * 3.2; // (ripples down the channel)
                float b = pow(0.5 + 0.5 * sin(w), 5.0) + 0.5 * pow(0.5 + 0.5 * sin(w * 0.37 + 1.3 + t * 0.7), 7.0);
                return c * (0.8 + 0.55 * b);
            }
            if (kind > 2.5 && kind < 6.5)
            {
                float ph = (kind - 3.0) * 1.9 + dot(g, vec2(0.9, 0.6)); // (each tube's phase is its kind's)
                float b = pow(0.5 + 0.5 * sin(h * 11.0 - t * 2.4 + ph), 18.0) + pow(0.5 + 0.5 * sin(h * 6.5 - t * 1.7 + ph * 1.3 + 2.0), 22.0);
                return mix(c * 0.9, vec3(0.78, 0.92, 0.66), clamp(b, 0.0, 1.0) * 0.75);
            }
            if (kind > 6.5 && kind < 7.5)
            {
                float ph = dot(g, vec2(23.0, 31.0));
                float b = pow(0.5 + 0.5 * sin(h * 7.0 + t * 6.0 + ph), 30.0);
                return mix(c, vec3(0.8, 0.9, 1.0), b * 0.85);
            }
            return c;
        }

        """;
}
