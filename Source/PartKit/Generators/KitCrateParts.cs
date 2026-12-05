using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The Kit Crates (storage brief F, Sean 2026-12-05): a closed plywood crate on skids with a steel corner frame, holding a fixed list of
/// parts of any kind (welded machine pieces and heavy ones included) by count, as a works packs a machine to ship it. F with empty
/// hands opens it; a ghost in reach draws its parts from it (ConstructKits.cs; docs/sandbox/constructs/storage-and-cargo.md "Kit
/// Crates"). Two sizes, 1 m and 2 m, on the small lattice, so they bolt to any floor, stack, and sit loose on pads and rack levels.
///
/// Frame: the small lattice's (the origin a quarter cell in from the -x, -y, -z corner), y up; the skids run along x. Writes Constructs/Parts/Crates (Parts tab: Storage and Logistics).
/// </summary>
public sealed class KitCrateParts : IPartGenerator
{
    public string Name => "kit_crates";

    private const string Out = "Constructs/Parts/Crates";

    // Paint: weathered plywood, darker battens and skids, the Die Wall's dark steel at the corners, a yellow stencil plate.
    private const string Ply = "#a5814f", Batten = "#7d5e37", Skid = "#4e3b26", Steel = "#33383e", Plate = "#d8a320", Ink = "#1b1714", Lug = "#5b636c";

    public static string CrateName(int n) => $"Kit Crate {n} m";

    /// <summary>The shipped crates' names, in file order (Assembling's Tail and AfterCloche list them so).</summary>
    public static readonly string[] Names = [CrateName(1), CrateName(2)];

    private static Part Crate(int n)
    {
        var p = new Part(CrateName(n), Small, "Crates", "A packed kit: a machine's or a vehicle's parts. F with empty hands unpacks it; a ghost in reach builds from it.",
            role: "storage", tool: "wrench", material: "wood", color: Ply, group: "Storage");
        var s = (double)n;
        double lo = Small.Lo(), hi = Small.Hi(4 * n); // (the small lattice: it bolts to any floor, a foundation's or a deck's)
        var mid0 = (lo + hi) / 2;
        double skid = 0.07 * s + 0.02, f = 0.035 + 0.02 * s; // the skids' height; the corner angles' width
        double y0 = lo + skid, y1 = hi;
        // The body: one solid plywood box over the skids (it collides and takes the sockets' faces).
        p.Add(Box([lo, y0, lo], [hi, y1, hi], Ply));
        // Skids: three runners along x under it, with a cross bearer at each end.
        foreach (var z in new[] { lo + 0.06 * s, mid0, hi - 0.06 * s })
            p.Add(Box([lo + 0.02, lo, z - 0.05 * s], [hi - 0.02, y0 + 0.004, z + 0.05 * s], Skid));
        // The steel corner angles: the twelve edges, a little proud of the panels.
        foreach (var x in new[] { lo, hi - f })
            foreach (var z in new[] { lo, hi - f })
                p.Add(Box([x, y0, z], [x + f, y1, z + f], Steel, detail: true));
        foreach (var y in new[] { y0, y1 - f })
        {
            foreach (var z in new[] { lo, hi - f })
                p.Add(Box([lo + f, y, z], [hi - f, y + f, z + f], Steel, detail: true));
            foreach (var x in new[] { lo, hi - f })
                p.Add(Box([x, y, lo + f], [x + f, y + f, hi - f], Steel, detail: true));
        }
        // Battens: a band round the middle of each side, and two across the lid.
        var mid = (y0 + y1) / 2;
        var bw = 0.05 + 0.03 * s;
        const double proud = 0.012;
        p.Add(Box([lo + f, mid - bw / 2, lo - proud], [hi - f, mid + bw / 2, lo + 0.02], Batten, detail: true));
        p.Add(Box([lo + f, mid - bw / 2, hi - 0.02], [hi - f, mid + bw / 2, hi + proud], Batten, detail: true));
        p.Add(Box([lo - proud, mid - bw / 2, lo + f], [lo + 0.02, mid + bw / 2, hi - f], Batten, detail: true));
        p.Add(Box([hi - 0.02, mid - bw / 2, lo + f], [hi + proud, mid + bw / 2, hi - f], Batten, detail: true));
        foreach (var x in new[] { lo + (hi - lo) * 0.3, lo + (hi - lo) * 0.7 })
            p.Add(Box([x - bw / 2, y1 - 0.02, lo + f], [x + bw / 2, y1 + proud, hi - f], Batten, detail: true));
        // The stencil plate on each long face, over the band: yellow with a black bar (where a kit's name would be stencilled).
        double pw = 0.22 * s, ph = 0.1 * s, py = mid + bw / 2 + 0.03 + ph / 2;
        foreach (var (z0, z1) in new[] { (hi - 0.015, hi + proud + 0.004), (lo - proud - 0.004, lo + 0.015) })
        {
            p.Add(Box([mid0 - pw, py - ph / 2, z0], [mid0 + pw, py + ph / 2, z1], Plate, detail: true));
            var zi = z0 > mid0 ? z1 + 0.002 : z0 - 0.006;
            p.Add(Box([mid0 - pw * 0.8, py - ph * 0.15, zi], [mid0 + pw * 0.8, py + ph * 0.15, zi + 0.004], Ink, detail: true));
        }
        // Lifting lugs on the lid's four corners, for a crane's hooks.
        var lug = 0.04 + 0.02 * s;
        foreach (var x in new[] { lo + f + 0.03, hi - f - 0.03 - lug })
            foreach (var z in new[] { lo + f + 0.03, hi - f - 0.03 - lug })
                p.Add(Box([x, y1 - 0.005, z], [x + lug, y1 + 0.03 + 0.02 * s, z + lug], Lug, detail: true));
        BlockSockets(p, 4 * n, 4 * n, 4 * n, limit: new() { ["-y"] = (2, 2), ["+y"] = (2, 2), ["-x"] = (1, 1), ["+x"] = (1, 1), ["-z"] = (1, 1), ["+z"] = (1, 1) });
        p.Stats(n == 1 ? 55 : 190, n == 1 ? 260 : 520, 4, seconds: n == 1 ? 3.0 : 5.0);
        p.Set(("storage", Kw(("kit", true))));
        return p;
    }

    public void Make(PartOutput o) => WriteParts(o, Out, Names.Select((_, k) => ("", Crate(k + 1))));
}
