using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>A table kind made of several game parts (brief E): none, an RCS quad's block of four jets, or a landing leg pod's kit.</summary>
public enum KitKind
{
    None,
    Quad,
    LegPod,
    Wheel, // a hub motor on a pad and the wheel or track on its axle (DesignRealParts.Wheels.cs)
}

/// <summary>
/// Table kinds made of several game parts (brief E, Sean 2026-12-02: the RCS quads and landing legs as the game's own parts):
/// <list type="bullet">
/// <item><b>Quad</b> (RCS quad, Heavy RCS): a designer-drawn block on the skin (its pad, standing square to the ship as a skin part's pad
/// does) with four of the game's RCS Thrusters (or Heavy RCS Thrusters) on its sides, each by its base, its bell out across the skin along
/// the square frame's +X, -X, +Z and -Z (<see cref="Jets"/>). The flight computer finds them as it finds any thrusters, and turns on them
/// first (their part files say "rcs"). They burn the design's fuel, plumbed with no pipes, as an engine's bell does.</item>
/// <item><b>LegPod</b> (Landing leg): the game's leg pod kit (the part kit's LegPodParts, S, M, L or XL): the housing hung under the skin by its
/// top on a pad as any skin part's, and its six moving parts (two canopy leaves, the strut, the carriage and its brace, the foot) each in the
/// housing's frame, hung on the housing's (the brace on the carriage's) socket of the same name (<see cref="PodKit"/>). The helm's gear key
/// works them as it works any leg pod (ConstructDoors.ToggleGear).</item>
/// </list>
/// </summary>
public static partial class DesignRealParts
{
    /// <summary>The leg pod kit's sizes, the first a new Landing leg's (XL: the old leg's 3.25 m reach under the skin).</summary>
    /// (A property, not a field: the table, in the other file of this class, reads it while its own fields are set.)
    public static string[] LegPodSizes => ["XL", "L", "M", "S"];

    /// <summary>
    /// Each size's pad sole under its housing's top with its legs down, standing at 1 g (LegPodParts.ReachOf, which the game checks it against:
    /// DesignParts.Real.cs): what an old Landing leg's size is matched to on load, and where a design stands.
    /// </summary>
    public static double[] LegPodStanding => [3.24, 2.59, 1.94, 1.3];

    /// <summary>The Landing leg's old drawing's pad sole under the skin at Size 1 (before brief E): an old design's leg takes the size nearest its reach.</summary>
    public const double OldLegReach = 3.25;

    /// <summary>A leg pod kit's moving parts for housing size <paramref name="size"/>: each one's part, file and socket it hangs on (the housing's; the brace's is the carriage's, "brace").</summary>
    public static (string Part, string File, string On)[] PodKit(string size) =>
    [
        ($"Leg Pod Canopy Port {size}", $"LegPods/LegPodCanopyPort{size}.json", "canopyL"),
        ($"Leg Pod Canopy Stbd {size}", $"LegPods/LegPodCanopyStbd{size}.json", "canopyR"),
        ($"Leg Pod Strut {size}", $"LegPods/LegPodStrut{size}.json", "strut"),
        ($"Leg Pod Carriage {size}", $"LegPods/LegPodCarriage{size}.json", "carriage"),
        ($"Leg Pod Brace {size}", $"LegPods/LegPodBrace{size}.json", "brace"),
        ($"Leg Pod Foot {size}", $"LegPods/LegPodFoot{size}.json", "foot"),
    ];

    /// <summary>A leg pod housing's size letter ("Leg Pod Housing XL": "XL").</summary>
    public static string PodSize(string housing) => housing[(housing.LastIndexOf(' ') + 1)..];

    /// <summary>Where a Landing leg piece's pad stands under its housing's top, standing at 1 g (m); 0 for any other piece.</summary>
    public static double LegReach(Piece p) =>
        p.Kind == "Landing leg" && PartOf(p) is { } h && Array.IndexOf(LegPodSizes, PodSize(h)) is var i and >= 0 ? LegPodStanding[i] : 0;

    /// <summary>An old Landing leg (saved before brief E, at a Size): the pod size whose reach is nearest the old drawing's.</summary>
    private static string OldLegPart(double size)
    {
        var want = OldLegReach * size;
        var best = 0;
        for (var i = 1; i < LegPodSizes.Length; i++)
            if (Math.Abs(LegPodStanding[i] - want) < Math.Abs(LegPodStanding[best] - want))
                best = i;
        return best == 0 ? "" : $"Leg Pod Housing {LegPodSizes[best]}";
    }

    /// <summary>A Landing leg read from a file saved before brief E (a size and no part): its pick from its old size.</summary>
    private static void ReadOld(JsonObject o, Piece p)
    {
        if (p.Kind == "Landing leg" && o["part"] is null && o["size"] is not null)
            p.Part = OldLegPart(ShipDesign.F(o["size"], 1));
    }

    // ---- the quad

    /// <summary>An RCS quad's block (square frame): its half width across both ways and its height over its pad's top, round its jet's bell (<paramref name="r"/>, the jet's half width).</summary>
    public static (double Half, double H) Block(double r) => (Math.Round(r + 0.12, 3), Math.Round(2 * r + 0.2, 3));

    /// <summary>
    /// A quad's four jets in its square frame (origin the piece's foot): each one's base point (the jet's "base" socket, on the block's side,
    /// halfway up it) and the way its bell points (its exhaust: +X, -X, +Z, -Z), from the block over the pad's top <paramref name="top"/>.
    /// </summary>
    public static (double[] At, double[] Dir)[] Jets(double half, double h, double top)
    {
        var y = top + h * 0.5;
        return
        [
            ([half, y, 0], [1, 0, 0]), ([-half, y, 0], [-1, 0, 0]),
            ([0, y, half], [0, 0, 1]), ([0, y, -half], [0, 0, -1]),
        ];
    }

    /// <summary>A jet's part axes in the square frame: its -y along its exhaust, its +z up (the frame's +Y), its +x to make it right-handed.</summary>
    public static (double[] X, double[] Y, double[] Z) JetAxes(double[] dir)
    {
        double[] y = Neg(dir), z = [0, 1, 0];
        return ([y[1] * z[2] - y[2] * z[1], y[2] * z[0] - y[0] * z[2], y[0] * z[1] - y[1] * z[0]], y, z);
    }

    /// <summary>A quad's block and its pad at a place: the block's half size and height, and the pad under it (<see cref="Pad"/>).</summary>
    public static (double Half, double H, (double Hx, double Hz, double Bottom, double Top, double Tilt) Pad)? Quad(Piece p, DesignScene.Place w)
    {
        if (Of(p.Kind) is not { Kit: KitKind.Quad } || PartOf(p) is not { } part || Bounds(part) is not { } b)
            return null;
        var (half, h) = Block(Math.Max(b.Max[0], -b.Min[0]));
        return (half, h, PadOf(w, half, half));
    }

    /// <summary>A quad's jet's push (N), from its part file: what the stats count each of the four for.</summary>
    public static double JetForce(Piece p) =>
        Of(p.Kind) is { Kit: KitKind.Quad } r ? DesignEngines.PartFile(r.Sizes[0].Part, r.Sizes[0].File).Force : 0;

    /// <summary>Draws a quad: its block as a pad (the piece's own element in the game) and its four jets (its leaf: in the game they are the parts).</summary>
    private static bool DrawQuad(Piece p, DesignScene.Place w, DesignMesh m, string part, double[] min, double[] max)
    {
        if (Quad(p, w) is not { } q)
            return false;
        m.Box(-q.Half, q.Pad.Bottom, -q.Half, q.Half, q.Pad.Top + q.H, q.Half, PieceKinds.Armour);
        m.Leaf(0, () =>
        {
            foreach (var (at, dir) in Jets(q.Half, q.H, q.Pad.Top))
            {
                var (jx, jy, jz) = JetAxes(dir);
                m.Within(at[0], at[1], at[2], jx, jy, jz, () => DrawPart(m, part, [0, 0, 0])); // (its base socket, at its origin, on the block's side)
            }
        });
        return true;
    }

    /// <summary>Draws a leg pod's moving parts in the housing's frame (the mesh's current frame; <paramref name="foot"/> the housing's point at its origin).</summary>
    private static void DrawPodKit(DesignMesh m, string housing, double[] foot)
    {
        foreach (var (kit, _, _) in PodKit(PodSize(housing)))
            DrawPart(m, kit, foot);
    }

    /// <summary>A kit's mass past its first part: a quad's other three jets, a pod's moving parts (kg).</summary>
    private static double KitKg(Piece p, Real r, string part) => r.Kit switch
    {
        KitKind.Quad => 3 * (Bounds(part)?.Kg ?? 0),
        KitKind.LegPod => PodKit(PodSize(part)).Sum(k => KitBounds(k.Part, k.File)?.Kg ?? 0),
        KitKind.Wheel => KitBounds(HubOf(part).Part, HubOf(part).File)?.Kg ?? 0,
        _ => 0,
    };

    /// <summary>A kit part's bounds and mass: the game's where there is a game, else its file.</summary>
    private static (double[] Min, double[] Max, double Kg)? KitBounds(string part, string file)
    {
        if (DesignCatalogue.Shapes?.Invoke(part) is { } s)
            return (s.Min, s.Max, s.Kg);
        return DesignEngines.PartFile(part, file) is { Known: true } f ? (f.Min, f.Max, f.Kg) : null;
    }
}
