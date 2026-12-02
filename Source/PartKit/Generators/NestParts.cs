using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The zombie nests of the Tangle's wilds (thread E, Sean 2026-12-02: "sources by biome, structures you destroy"): one part each, a
/// structure the wilds stand on a nest's spot when a person comes near (GameSandboxNests.cs). Every weapon that hurts a construct
/// hurts it; at no health it stands as a dead husk ("onBreak": "disable") and the nest is cleared for good. Group "Nests" is
/// unlisted (Constructs/Categories.json) and the parts are never items (physicsOnly, toolOnly), so nobody builds, carries or
/// crafts one. Each is hidden solid boxes (what a round hits and a person meets) under drawn hulls and spheres (the look; organic
/// shapes, so convex hulls round each lump: any angle, no shared face planes). Writes Constructs/Parts/Nests.
/// </summary>
public sealed class NestParts : IPartGenerator
{
    public string Name => "nest_parts";

    private const string Out = "Constructs/Parts/Nests";
    internal const string Group = "Nests";

    public void Make(PartOutput o) => WriteParts(o, Out, [("", Spire()), ("", HiveTree()), ("", DrownedPit()), ("", Burrow()), ("", SporeTower())]);

    private static Part New(string name, string desc, string material, string color, double health, int armour)
    {
        var p = new Part(name, Large, "Zombie nests", desc, role: "frame", material: material, color: color, group: Group);
        p.Set(("physicsOnly", true), ("toolOnly", true), ("onBreak", "disable"), ("collider", "boxes"));
        p.Stats(40000, health, armour, 30.0);
        p.Sock("base", [0, 0, 0], "-y");
        return p;
    }

    /// <summary>A tiny repeatable wobble (-1 to 1) for lump outlines, from a seed and an index.</summary>
    private static double Wob(int seed, int k)
    {
        var h = (uint)(seed * 73856093 ^ k * 19349663);
        h ^= h >> 13;
        h *= 0x5bd1e995;
        h ^= h >> 15;
        return (h & 0xffff) / 32767.5 - 1;
    }

    /// <summary>A drawn convex lump between two rings (a frustum, leaning if the ends aren't stacked): bottom centre a, top centre b, radii ra and rb, a little uneven.</summary>
    private static void Lump(Part p, double[] a, double[] b, double ra, double rb, string color, string finish, int seed, int sides = 8, double rough = 0.12, bool glow = false)
    {
        var pts = new List<double[]>();
        for (var ring = 0; ring < 2; ring++)
        {
            var c = ring == 0 ? a : b;
            var r = ring == 0 ? ra : rb;
            for (var k = 0; k < sides; k++)
            {
                var ang = (k + 0.5 * ring) * Math.Tau / sides + seed * 0.37;
                var rr = r * (1 + rough * Wob(seed, ring * 31 + k));
                pts.Add([Py.Round(c[0] + Math.Cos(ang) * rr, 3), Py.Round(c[1] + Wob(seed, ring * 57 + k) * rough * r * 0.5, 3), Py.Round(c[2] + Math.Sin(ang) * rr, 3)]);
            }
        }
        double[] mn = [.. Enumerable.Range(0, 3).Select(k => pts.Min(q => q[k]))];
        double[] mx = [.. Enumerable.Range(0, 3).Select(k => pts.Max(q => q[k]))];
        var shape = Kw(("shape", "hull"), ("points", pts.Select(q => (object?)q.Select(x => (object?)x).ToList()).ToList()), ("paintable", false), ("finish", finish));
        if (glow)
            shape["glow"] = true;
        p.Add(Box(mn, mx, color, detail: true, shape: shape));
    }

    /// <summary>A drawn ball (or squashed ball) at c with half sizes h.</summary>
    private static void Ball(Part p, double[] c, double[] h, string color, string finish, bool glow = false)
    {
        var shape = Kw(("shape", "sphere"), ("segments", 10), ("paintable", false), ("finish", finish));
        if (glow)
            shape["glow"] = true;
        p.Add(Box([c[0] - h[0], c[1] - h[1], c[2] - h[2]], [c[0] + h[0], c[1] + h[1], c[2] + h[2]], color, detail: true, shape: shape));
    }

    /// <summary>A hidden solid box: what a round hits and a person meets.</summary>
    private static void Solid(Part p, double x0, double y0, double z0, double x1, double y1, double z1) =>
        p.Add(Box([x0, y0, z0], [x1, y1, z1], hidden: true));

    /// <summary>The savanna's termite spire: a tall fluted mound of red earth with lesser spires round it, vents dark in its flanks.</summary>
    private static Part Spire()
    {
        var p = New("Termite Spire Nest", "A termite spire the dead have hollowed out. The savanna's hordes come from it until it falls.", "stone", "#8a5a3a", 9000, 10);
        Solid(p, -2.4, 0, -2.4, 2.4, 2.2, 2.4);
        Solid(p, -1.3, 2.2, -1.3, 1.3, 6.5, 1.3);
        Solid(p, -0.6, 6.5, -0.6, 0.6, 9.5, 0.6);
        const string earth = "#8a5a3a", dark = "#6c4429", pale = "#a0704a";
        Lump(p, [0, -0.6, 0], [0, 2.4, 0], 3.0, 2.0, earth, "dirt", 1, 10);
        Lump(p, [0, 2.2, 0], [0.1, 6.6, -0.1], 1.9, 1.0, pale, "dirt", 2, 9);
        Lump(p, [0.1, 6.4, -0.1], [-0.15, 9.6, 0.1], 1.05, 0.25, earth, "dirt", 3, 8);
        // Lesser spires leaning off the main one, and buttresses down its flanks.
        double[][] spires = [[2.2, 0.6, 1.0, 5.6], [-2.0, -1.4, 0.9, 4.4], [0.8, -2.4, 0.8, 3.6], [-1.6, 1.9, 0.7, 3.0], [2.6, -1.2, 0.6, 2.4]];
        for (var i = 0; i < spires.Length; i++)
        {
            var s = spires[i];
            Lump(p, [s[0], -0.5, s[1]], [s[0] * 0.9, s[3], s[1] * 0.9], s[2], s[2] * 0.25, i % 2 == 0 ? dark : earth, "dirt", 10 + i, 7);
        }
        for (var k = 0; k < 6; k++)
        {
            var a = k * Math.Tau / 6 + 0.3;
            Lump(p, [Math.Cos(a) * 2.4, -0.5, Math.Sin(a) * 2.4], [Math.Cos(a) * 1.3, 4.2 + Wob(5, k), Math.Sin(a) * 1.3], 0.7, 0.3, dark, "dirt", 20 + k, 6);
        }
        // Vents: dark mouths low in the flanks, where they crawl out.
        for (var k = 0; k < 5; k++)
        {
            var a = k * Math.Tau / 5 + 0.9;
            var r = k < 3 ? 2.75 : 1.85;
            var y = k < 3 ? 0.7 : 3.4;
            Ball(p, [Math.Cos(a) * r, y, Math.Sin(a) * r], [0.5, 0.42, 0.5], "#1e130d", "soot");
        }
        return p;
    }

    /// <summary>The jungle's hive tree: a dead buttressed trunk with bare limbs, hung with pale pods the dead grow in.</summary>
    private static Part HiveTree()
    {
        var p = New("Hive Tree Nest", "A dead giant of the jungle hung with pods the dead grow in. Burn or shoot it down to stop them.", "wood", "#4f4234", 11000, 6);
        Solid(p, -1.6, 0, -1.6, 1.6, 2.0, 1.6);
        Solid(p, -1.0, 2.0, -1.0, 1.0, 12.0, 1.0);
        const string bark = "#4f4234", barkDark = "#3c3128", pod = "#b9ab7c", podDark = "#8f8560", vein = "#6e3c2e";
        Lump(p, [0, -0.6, 0], [0, 4.5, 0], 1.8, 1.2, bark, "wood", 1, 10);
        Lump(p, [0, 4.3, 0], [0.2, 9.0, 0.1], 1.25, 0.9, barkDark, "wood", 2, 9);
        Lump(p, [0.2, 8.8, 0.1], [-0.1, 12.6, 0.3], 0.95, 0.5, bark, "wood", 3, 8);
        // Buttress roots out to the ground, five round.
        for (var k = 0; k < 5; k++)
        {
            var a = k * Math.Tau / 5 + 0.2;
            Lump(p, [Math.Cos(a) * 3.4, -0.6, Math.Sin(a) * 3.4], [Math.Cos(a) * 1.0, 3.2, Math.Sin(a) * 1.0], 0.55, 0.45, k % 2 == 0 ? barkDark : bark, "wood", 10 + k, 6);
        }
        // Bare limbs: up and out from the upper trunk.
        double[][] limbs = [[3.8, 11.6, 1.2, 8.6], [-3.4, 12.4, -1.8, 9.4], [1.0, 13.8, -3.6, 10.6], [-1.6, 10.6, 3.6, 7.8], [3.0, 14.2, 2.4, 11.6]];
        for (var i = 0; i < limbs.Length; i++)
        {
            var l = limbs[i];
            Lump(p, [l[0] * 0.15, l[3], l[2] * 0.15], [l[0], l[1], l[2]], 0.42, 0.14, i % 2 == 0 ? bark : barkDark, "wood", 20 + i, 6);
            // A pod hung under each limb's middle and one at its end, the end one glowing faintly from inside.
            var mid = new[] { l[0] * 0.6, (l[3] + l[1]) * 0.5 - 1.1, l[2] * 0.6 };
            Ball(p, mid, [0.55, 0.85, 0.55], i % 2 == 0 ? pod : podDark, "plastic");
            Lump(p, [mid[0], mid[1] + 0.7, mid[2]], [l[0] * 0.6, (l[3] + l[1]) * 0.5 + 0.05, l[2] * 0.6], 0.08, 0.06, vein, "fabric", 30 + i, 5, 0.05);
            Ball(p, [l[0] * 0.95, l[1] - 1.0, l[2] * 0.95], [0.4, 0.6, 0.4], "#d6c58a", "plastic", glow: i == 1 || i == 3);
        }
        // Pods clustered on the trunk itself, low enough to shoot from the ground.
        for (var k = 0; k < 6; k++)
        {
            var a = k * Math.Tau / 6 + 0.5;
            var y = 3.0 + k * 0.9;
            Ball(p, [Math.Cos(a) * 1.45, y, Math.Sin(a) * 1.45], [0.5, 0.7, 0.5], k % 2 == 0 ? pod : podDark, "plastic");
        }
        return p;
    }

    /// <summary>The swamp's drowned pit: a ring of black mud round still dark water, reeds and dead stakes standing out of it.</summary>
    private static Part DrownedPit()
    {
        var p = New("Drowned Pit Nest", "A sunken pit of black water ringed with mud. The swamp's dead rise out of it until it is filled in by blasts.", "stone", "#3b3a2c", 8000, 14);
        Solid(p, -5.0, 0, -5.0, 5.0, 0.9, -3.4);
        Solid(p, -5.0, 0, 3.4, 5.0, 0.9, 5.0);
        Solid(p, -5.0, 0, -3.4, -3.4, 0.9, 3.4);
        Solid(p, 3.4, 0, -3.4, 5.0, 0.9, 3.4);
        Solid(p, -3.4, 0, -3.4, 3.4, 0.3, 3.4);
        const string mud = "#3b3a2c", mudWet = "#2b2a20", reed = "#5a6a33", reedDry = "#7d7a45", stake = "#3a2f25";
        for (var k = 0; k < 10; k++)
        {
            var a = k * Math.Tau / 10;
            var r = 4.2 + Wob(7, k) * 0.4;
            Lump(p, [Math.Cos(a) * r, -0.5, Math.Sin(a) * r], [Math.Cos(a) * (r - 0.4), 1.1 + Wob(8, k) * 0.3, Math.Sin(a) * (r - 0.4)], 1.6, 0.9, k % 2 == 0 ? mud : mudWet, "dirt", 10 + k, 7);
        }
        // The water: a flat dark lens sunk in the middle, glossy.
        Ball(p, [0, 0.32, 0], [3.5, 0.12, 3.5], "#12201b", "glass");
        Ball(p, [0, 0.05, 0], [3.6, 0.3, 3.6], "#0d1411", "soot");
        // Reeds in clumps on the rim, thin and tall.
        for (var k = 0; k < 14; k++)
        {
            var a = k * Math.Tau / 14 + Wob(9, k) * 0.2;
            var r = 3.3 + Wob(10, k) * 0.5;
            var h = 1.6 + Wob(11, k) * 0.6;
            double x = Math.Cos(a) * r, z = Math.Sin(a) * r;
            Lump(p, [x, 0.3, z], [x + Wob(12, k) * 0.3, 0.3 + h, z + Wob(13, k) * 0.3], 0.07, 0.02, k % 3 == 0 ? reedDry : reed, "fabric", 30 + k, 4, 0.05);
        }
        // Dead stakes leaning out of the water.
        double[][] stakes = [[1.1, 0.6, 2.8, 0.7], [-1.4, -0.9, 2.2, -0.4], [0.3, -1.8, 3.4, 0.5]];
        for (var i = 0; i < stakes.Length; i++)
        {
            var s = stakes[i];
            Lump(p, [s[0], -0.2, s[1]], [s[0] + s[3], s[2], s[1] + s[3] * 0.5], 0.16, 0.06, stake, "wood", 50 + i, 6);
        }
        return p;
    }

    /// <summary>The karst's burrow: a heap of fallen limestone over a dark mouth in the rock. Rounds barely mark it; a blast brings it down.</summary>
    private static Part Burrow()
    {
        var p = New("Burrow Nest", "A burrow under fallen limestone where the dead den. Rounds barely mark it: collapse it with blasts.", "stone", "#77736a", 14000, 80);
        Solid(p, -3.8, 0, -3.0, 3.8, 2.6, 3.4);
        Solid(p, -2.4, 2.6, -2.0, 2.6, 4.2, 2.6);
        const string rock = "#77736a", rockDark = "#5f5c55", rockPale = "#8d887c", moss = "#4c5a32";
        double[][] blocks =
        [
            [-2.2, 0.8, 2.6, 2.0], [1.9, 1.1, 2.4, 2.2], [0.0, 2.0, 2.2, 1.6], [-2.6, -1.6, 1.8, 1.6], [2.4, -1.4, 2.0, 1.8],
            [0.4, -0.6, 3.8, 1.9], [-0.9, 1.8, 3.2, 1.2], [1.2, 0.2, 4.0, 1.0],
        ];
        for (var i = 0; i < blocks.Length; i++)
        {
            var b = blocks[i];
            Lump(p, [b[0], -0.5, b[1]], [b[0] * 0.8, b[2], b[1] * 0.8], b[3], b[3] * 0.55, i % 3 == 0 ? rockDark : i % 3 == 1 ? rock : rockPale, "stone", 10 + i, 6, 0.2);
        }
        // The mouth: dark, on the -z side, under a lintel slab.
        Ball(p, [0, 1.0, -3.0], [1.2, 1.0, 0.7], "#12100e", "soot");
        Lump(p, [-1.6, 2.0, -2.8], [1.6, 2.5, -2.6], 0.55, 0.5, rockPale, "stone", 30, 5, 0.1);
        // Moss on the tops.
        for (var k = 0; k < 4; k++)
            Ball(p, [Wob(31, k) * 1.8, 3.3 + Wob(32, k) * 0.4, Wob(33, k) * 1.6], [0.8, 0.25, 0.7], moss, "fabric");
        return p;
    }

    /// <summary>The cloud forest's and flowering slopes' spore tower: a pale fungal stalk with shelf caps, glowing spore sacs among them.</summary>
    private static Part SporeTower()
    {
        var p = New("Spore Tower Nest", "A fungal tower that breathes spores the dead rise from. It burns well and tears under fire.", "wood", "#cbbca2", 7000, 4);
        Solid(p, -1.6, 0, -1.6, 1.6, 1.6, 1.6);
        Solid(p, -0.9, 1.6, -0.9, 0.9, 8.5, 0.9);
        const string stalk = "#cbbca2", stalkDark = "#a89a82", cap = "#a8577e", capDark = "#7d3d5d", gill = "#e0b9c9", sac = "#d9f08a";
        Lump(p, [0, -0.5, 0], [0, 1.8, 0], 2.0, 1.1, stalkDark, "fabric", 1, 9);
        Lump(p, [0, 1.6, 0], [0.2, 6.0, -0.1], 1.1, 0.75, stalk, "fabric", 2, 8);
        Lump(p, [0.2, 5.8, -0.1], [0.0, 8.6, 0.2], 0.8, 0.45, stalk, "fabric", 3, 8);
        // Shelf caps up the stalk, flat and wide, and a crown cap.
        double[][] caps = [[0.6, 2.6, 0.2, 1.6], [-0.7, 3.8, -0.4, 1.9], [0.4, 5.1, -0.6, 1.5], [-0.3, 6.4, 0.5, 1.7]];
        for (var i = 0; i < caps.Length; i++)
        {
            var c = caps[i];
            Lump(p, [c[0], c[1], c[2]], [c[0] * 1.6, c[1] + 0.35, c[2] * 1.6], c[3], c[3] * 0.65, i % 2 == 0 ? cap : capDark, "fabric", 10 + i, 9, 0.15);
            Ball(p, [c[0] * 1.2, c[1] - 0.06, c[2] * 1.2], [c[3] * 0.8, 0.08, c[3] * 0.8], gill, "fabric");
        }
        Lump(p, [0, 8.4, 0.2], [0, 9.6, 0.2], 2.4, 0.6, cap, "fabric", 20, 10, 0.1);
        // Spore sacs: bright, among the caps and at the foot.
        for (var k = 0; k < 7; k++)
        {
            var a = k * Math.Tau / 7 + 0.4;
            var y = 1.0 + k * 1.05;
            var r = 1.0 + 0.15 * (k % 3);
            Ball(p, [Math.Cos(a) * r, y, Math.Sin(a) * r], [0.32, 0.4, 0.32], sac, "plastic", glow: k % 2 == 1);
        }
        return p;
    }
}
