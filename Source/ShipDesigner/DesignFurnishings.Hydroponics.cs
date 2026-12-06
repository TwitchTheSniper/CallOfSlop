namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The ship's gardens (Karl, 2026-11-29: "animated hydroponics setups", the oxygen garden of a long-haul ship as the mood: dense, warm-lit,
/// humid green rows in working steel). Six working setups as a grower would fit them in a hull, each drawn after the real kit: a nutrient
/// film rack, an aeroponic tower, a tomato bench under its strings, an algae photobioreactor, a propagation rack and the nutrient station
/// that feeds them. What moves is a moving run (<see cref="DesignAnim"/>): leaves sway in the fans' draught, water ripples in the trays,
/// bubbles climb the algae tubes and drops run down the feed lines. In a spawned ship the plants make oxygen for the ship's air
/// (<see cref="Oxygen"/>; DesignParts.Pieces.cs, ShipAir.cs), as a weak Life Support Unit with no store of its own.
/// </summary>
public static partial class DesignFurnishings
{
    /// <summary>The garden pieces' group in the gallery.</summary>
    public const string GardenGroup = "Hydroponics";

    // Plants and growing kit (sRGB). The lamps are a warm full-spectrum white, the propagation strips the pink of red and blue LEDs.
    private const string Leaf1 = "#3f7a2e", Leaf2 = "#5c9a36", Leaf3 = "#2f5f28", Leaf4 = "#7fae45", Basil = "#2e5a26", Stem = "#56803a",
        Pvc = "#d8dcd6", Alu = "#9aa1a6", Galv = "#7d8489", Tray = "#24282b", Wool = "#c9b98f", Cup = "#1c1f22", Tomato = "#c8452a",
        Unripe = "#8fb04a", Orange = "#d97a2b", Lamp = "#ffd79a", Pink = "#ff74c8", Housing = "#3a3f44", Culture = "#4f9a2f",
        CultureDeep = "#3b7d26", Foam = "#cfe0b0", Nutrient = "#3f7f8f", Line = "#b9c4c8", Twine = "#c8c0a8";

    /// <summary>The oxygen a garden piece makes, as a share of what one person breathes (at Size 1; it goes by its size squared).</summary>
    public static double Oxygen(string kind) => kind switch
    {
        "NFT rack" => 0.2,
        "Aeroponic tower" => 0.15,
        "Tomato bench" => 0.25,
        "Algae bioreactor" => 0.5,
        "Propagation rack" => 0.03,
        _ => 0,
    };

    private static Fur[] Gardens =>
    [
        new("NFT rack", GardenGroup, 1.2, 0.36, 2.2, Mount.Surface, "A nutrient film rack: three tiers of channels with lettuce and greens in net cups, a thin film of feed running down each from the manifold to the gutter, an LED bar over every channel and the reservoir and pump under it all. Its plants make about a fifth of one person's oxygen for the ship's air.", NftRack),
        new("Aeroponic tower", GardenGroup, 0.6, 0.6, 2.6, Mount.Floor, "An aeroponic tower: herbs and strawberries in ports round a misted column over its reservoir, four LED posts round it and a sight tube showing the return. Its plants make about a sixth of one person's oxygen.", AeroTower),
        new("Tomato bench", GardenGroup, 1.2, 0.5, 2.4, Mount.Floor, "An ebb and flow bench: tomato vines on rockwool slabs in a flooded tray, trained up strings to the top wire, with LED interlighting between the rows. Its plants make about a quarter of one person's oxygen.", TomatoBench),
        new("Algae bioreactor", GardenGroup, 0.9, 0.3, 2.3, Mount.Surface, "A tubular photobioreactor: seven glass tubes of green algae culture in front of a light panel, air bubbled up through them from the sparger, a degassing tank on top and the circulation pump below. Algae is the best oxygen maker aboard: about half of one person's.", AlgaeReactor),
        new("Propagation rack", GardenGroup, 0.6, 0.35, 2.0, Mount.Surface, "A propagation rack: four shelves of seedling trays under pink red and blue LED strips, where the gardens' plants start. A little oxygen.", PropagationRack),
        new("Nutrient station", GardenGroup, 0.8, 0.3, 1.9, Mount.Surface, "The gardens' nutrient station: the mixing tank, the A and B feed and pH dosing jugs on their peristaltic pumps, the filter and the controller that keeps the feed right. It makes no oxygen; the gardens need it to grow.", NutrientStation),
    ];

    /// <summary>A repeatable number in [0, 1) for seed <paramref name="i"/>.</summary>
    private static double Rand(int i)
    {
        var x = Math.Sin(i * 12.9898 + 78.233) * 43758.5453;
        return x - Math.Floor(x);
    }

    /// <summary>
    /// A leaf from its foot (x, y, z): <paramref name="yaw"/> round the up axis (0 along +X), <paramref name="tilt"/> up from level, drooping
    /// to its tip; a diamond of two triangles, folded a little along its midrib.
    /// </summary>
    private static void LeafAt(DesignMesh m, double x, double y, double z, double yaw, double tilt, double len, double wid, string colour, double tone = 1)
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw), ct = Math.Cos(tilt), st = Math.Sin(tilt);
        var tip = (x + len * ct * cy, y + len * st - 0.25 * len * ct, z + len * ct * sy);
        double mx = x + 0.45 * len * ct * cy, my = y + 0.45 * len * st, mz = z + 0.45 * len * ct * sy;
        double px = -sy * wid / 2, pz = cy * wid / 2, fold = wid * 0.18;
        var c = DesignMesh.Tone(DesignMesh.Hex(colour), tone);
        m.Quad((x, y, z), (mx + px, my - fold, mz + pz), tip, (mx - px, my - fold, mz - pz), c);
    }

    /// <summary>A lettuce or greens rosette standing at (x, y, z), <paramref name="r"/> its leaves' length.</summary>
    private static void Rosette(DesignMesh m, double x, double y, double z, double r, int seed)
    {
        var n = 7 + (int)(Rand(seed) * 3);
        var cols = new[] { Leaf2, Leaf1, Leaf4 };
        var col = cols[(int)(Rand(seed + 1) * 3)];
        for (var i = 0; i < n; i++)
        {
            var yaw = 2 * Math.PI * (i + Rand(seed + 10 + i) * 0.5) / n;
            var tilt = 0.45 + 0.55 * Rand(seed + 30 + i);
            var len = r * (0.8 + 0.35 * Rand(seed + 50 + i));
            LeafAt(m, x, y + 0.01, z, yaw, tilt, len, len * 0.75, col, 0.8 + 0.3 * Rand(seed + 70 + i));
        }
        m.Frustum(y, r * 0.22, y + r * 0.45, r * 0.12, 6, Leaf4, cx: x, cz: z); // (its heart)
    }

    /// <summary>A ball of fruit (a tomato, a strawberry) round (x, y, z).</summary>
    private static void Fruit(DesignMesh m, double x, double y, double z, double r, string colour)
    {
        m.Frustum(y - r, r * 0.55, y, r, 7, colour, cx: x, cz: z);
        m.Frustum(y, r, y + r * 0.9, r * 0.5, 7, colour, cap0: false, cx: x, cz: z);
    }

    /// <summary>A pipe along the frame's X from x0 to x1 at (y, z): a square tube of half side h.</summary>
    private static void PipeX(DesignMesh m, double x0, double x1, double y, double z, double h, string c) => m.Box(x0, y - h, z - h, x1, y + h, z + h, c);

    private static void PipeZ(DesignMesh m, double z0, double z1, double x, double y, double h, string c) => m.Box(x - h, y - h, z0, x + h, y + h, z1, c);

    private static void PipeY(DesignMesh m, double y0, double y1, double x, double z, double h, string c) => m.Box(x - h, y0, z - h, x + h, y1, z + h, c);

    /// <summary>A lamp's lit face, unlit and bright (<see cref="DesignMesh.Glowing"/>).</summary>
    private static void Lit(DesignMesh m, double x0, double y0, double z0, double x1, double y1, double z1, string c) => m.Glowing(() => m.Box(x0, y0, z0, x1, y1, z1, c));

    // ---------------------------------------------------------------- the nutrient film rack

    private static void NftRack(DesignMesh m)
    {
        const double X = 1.2, Z = 0.36;
        // Its frame: four aluminium uprights, a top frame, cross bearers under each tier.
        foreach (var x in new[] { -X + 0.02, X - 0.02 })
            foreach (var z in new[] { -Z + 0.03, Z - 0.03 })
                PipeY(m, 0.004, 2.2, x, z, 0.02, Alu);
        foreach (var y in new[] { 0.32, 1.02, 1.72, 2.16 })
            foreach (var x in new[] { -X + 0.02, X - 0.02 })
                PipeZ(m, -Z + 0.054, Z - 0.054, x, y, 0.018, Galv);
        PipeX(m, -X + 0.044, X - 0.044, 2.16, -Z + 0.03, 0.016, Galv); // (the top frame's back rail)
        // The reservoir and its pump under the bottom tier: water seen through the open lid's hatch.
        m.Box(-0.7, 0.004, -0.28, 0.5, 0.26, 0.26, "#30383d");
        m.Box(-0.66, 0.26, -0.24, -0.1, 0.27, 0.22, "#30383d"); // (its lid, the hatch's half open)
        m.Box(-0.08, 0.25, -0.24, 0.46, 0.256, 0.22, "#21272b"); // (the hatch's rim, down in the opening)
        m.Animated(DesignAnim.Flow, () => m.Box(-0.06, 0.2, -0.22, 0.44, 0.244, 0.2, Water));
        m.Box(0.58, 0.004, -0.15, 0.82, 0.18, 0.1, Steel); // its pump
        m.Barrel(0.7, 0.12, 0.096, 0.16, 0.06, 10, Housing);
        PipeY(m, 0.176, 1.06, 0.64, -0.08, 0.016, Line); // the riser to the manifold, up the left side ...
        PipeX(m, -X + 0.1, 0.656, 1.06, -0.08, 0.014, Line);
        PipeY(m, 0.3, 1.08, -X + 0.1, -0.08, 0.014, Line); // (... and along to the feed end)
        PipeY(m, 0.3, 1.78, -X + 0.1, -0.24, 0.014, Line);
        for (var tier = 0; tier < 3; tier++)
        {
            var y = 0.36 + tier * 0.7; // (a tier's channel floor)
            // The feed manifold along Z at the feed end, a micro tube dropping into each channel's head.
            PipeZ(m, -Z + 0.06, Z - 0.06, -X + 0.1, y + 0.16, 0.016, Line);
            // The gutter at the drain end, the film's run-off rippling in it.
            m.Box(X - 0.17, y - 0.06, -Z + 0.06, X - 0.06, y + 0.02, Z - 0.06, Pvc);
            m.Animated(DesignAnim.Flow, () => m.Box(X - 0.16, y - 0.04, -Z + 0.07, X - 0.07, y + 0.014, Z - 0.07, Water));
            for (var ch = 0; ch < 3; ch++)
            {
                var z = -0.2 + ch * 0.2;
                m.Box(-X + 0.06, y, z - 0.05, X - 0.13, y + 0.065, z + 0.05, Pvc); // the channel
                m.Box(-X + 0.06, y + 0.061, z - 0.054, -X + 0.1, y + 0.07, z + 0.054, Alu); // (its end cap)
                m.Animated(DesignAnim.Flow, () => m.Box(X - 0.134, y + 0.012, z - 0.03, X - 0.12, y + 0.05, z + 0.03, Water)); // (the film running out)
                m.Animated(DesignAnim.Drip, () => PipeY(m, y + 0.066, y + 0.15, -X + 0.13, z, 0.004, Line));
                var seed = tier * 97 + ch * 31;
                for (var k = 0; k < 9; k++)
                {
                    var x = -X + 0.2 + k * 0.245 + (ch % 2) * 0.06;
                    m.Frustum(y + 0.061, 0.03, y + 0.08, 0.035, 8, Cup, cx: x, cz: z); // its net cup
                    var r = 0.09 + 0.05 * Rand(seed + k * 7) + 0.02 * tier;
                    var s = seed + k * 13;
                    m.Animated(DesignAnim.Sway, () => Rosette(m, x, y + 0.078, z, r, s));
                }
                // Its LED bar under the tier above (the top frame's for the top tier), in a dark housing.
                var top = y + 0.62;
                m.Box(-X + 0.07, top, z - 0.035, X - 0.07, top + 0.04, z + 0.035, Housing);
                Lit(m, -X + 0.1, top - 0.012, z - 0.022, X - 0.1, top + 0.004, z + 0.022, Lamp);
            }
            // Its shelf: the bearer the channels lie on.
            m.Box(-X + 0.04, y - 0.026, -Z + 0.05, X - 0.04, y + 0.004, Z - 0.05, Galv);
        }
    }

    // ---------------------------------------------------------------- the aeroponic tower

    private static void AeroTower(DesignMesh m)
    {
        // Its reservoir and lid, the pump and filter beside it.
        m.Frustum(0.004, 0.42, 0.42, 0.42, 8, "#30383d");
        m.Frustum(0.416, 0.44, 0.46, 0.4, 8, "#3c464c");
        m.Box(0.22, 0.004, 0.3, 0.46, 0.2, 0.52, Steel);
        m.Barrel(0.34, 0.12, 0.516, 0.56, 0.05, 10, Housing);
        // The column, white, its misting head on top.
        m.Frustum(0.456, 0.15, 2.38, 0.15, 12, Pvc);
        m.Frustum(2.376, 0.17, 2.46, 0.12, 12, "#c4c9c3");
        m.Frustum(2.456, 0.04, 2.52, 0.04, 8, Steel);
        // The return sight tube down its front: drops falling back to the reservoir.
        PipeY(m, 0.46, 2.36, 0, 0.162, 0.01, "#8fb3c4");
        m.Animated(DesignAnim.Drip, () => PipeY(m, 0.47, 2.34, 0, 0.17, 0.006, Water));
        // Its ports, eight rows of six round the column, each with its herb or strawberry.
        for (var row = 0; row < 8; row++)
        {
            var y = 0.62 + row * 0.22;
            for (var k = 0; k < 6; k++)
            {
                var a = 2 * Math.PI * (k + 0.5 * (row % 2)) / 6 + 0.26;
                if (Math.Abs(Math.Sin(a)) > 0.97 && Math.Cos(a) > -0.5 && Math.Sin(a) > 0)
                    continue; // (the sight tube's side, at +Z, is left clear)
                double cx = Math.Cos(a), cz = Math.Sin(a), px = cx * 0.16, pz = cz * 0.16;
                m.Box(px - 0.022, y - 0.022, pz - 0.022, px + 0.022, y + 0.022, pz + 0.022, "#c4c9c3"); // its port's collar, out of the wall
                var seed = row * 41 + k * 7;
                var herb = (row + k) % 3 != 0;
                m.Animated(DesignAnim.Sway, () =>
                {
                    var n = herb ? 9 : 6;
                    for (var i = 0; i < n; i++)
                    {
                        var yaw = a + (Rand(seed + i) - 0.5) * 1.9;
                        var tilt = herb ? 0.3 + 0.7 * Rand(seed + 20 + i) : -0.1 + 0.5 * Rand(seed + 20 + i);
                        var len = herb ? 0.11 + 0.07 * Rand(seed + 40 + i) : 0.12 + 0.05 * Rand(seed + 40 + i);
                        LeafAt(m, px + cx * 0.02, y + 0.01, pz + cz * 0.02, yaw, tilt, len, len * (herb ? 0.6 : 0.85), herb ? (i % 3 == 0 ? Leaf2 : Basil) : Leaf1, 0.9 + 0.35 * Rand(seed + 60 + i));
                    }
                    if (!herb)
                        for (var f = 0; f < 2; f++) // (strawberries hanging off the port)
                            Fruit(m, px + cx * (0.09 + 0.03 * f), y - 0.06 - 0.04 * f, pz + cz * (0.09 + 0.03 * f) + 0.02 * f, 0.018, f == 0 ? Tomato : Unripe);
                });
            }
        }
        // Four LED posts round it, their strips facing in.
        foreach (var (sx, sz) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) })
        {
            double x = sx * 0.5, z = sz * 0.5;
            m.Box(x - 0.04, 0.004, z - 0.04, x + 0.04, 0.03, z + 0.04, Housing); // its foot
            PipeY(m, 0.026, 2.5, x, z, 0.022, Housing);
            double ix = x - sx * 0.026, iz = z - sz * 0.026; // (the strip on its inner corner)
            Lit(m, ix - 0.012, 0.6, iz - 0.012, ix + 0.012, 2.4, iz + 0.012, Lamp);
        }
    }

    // ---------------------------------------------------------------- the tomato bench

    private static void TomatoBench(DesignMesh m)
    {
        const double X = 1.2, Z = 0.5;
        foreach (var x in new[] { -X + 0.05, X - 0.05 }) // its legs and the end posts carrying the top wire
            foreach (var z in new[] { -Z + 0.05, Z - 0.05 })
                PipeY(m, 0.004, 0.76, x, z, 0.025, Galv);
        foreach (var x in new[] { -X + 0.05, X - 0.05 })
        {
            PipeY(m, 0.84, 2.34, x, 0, 0.025, Galv);
            PipeZ(m, -0.3, 0.3, x, 2.3, 0.02, Galv); // (its T bar)
        }
        // The ebb and flow tray, flooded: water rippling round the rockwool slabs.
        m.Box(-X, 0.756, -Z, X, 0.8, Z, Tray);
        m.Box(-X, 0.796, -Z, X, 0.88, -Z + 0.03, Tray);
        m.Box(-X, 0.796, Z - 0.03, X, 0.88, Z, Tray);
        m.Box(-X, 0.796, -Z + 0.026, -X + 0.03, 0.88, Z - 0.026, Tray);
        m.Box(X - 0.03, 0.796, -Z + 0.026, X, 0.88, Z - 0.026, Tray);
        m.Animated(DesignAnim.Flow, () => m.Box(-X + 0.034, 0.79, -Z + 0.034, X - 0.034, 0.83, Z - 0.034, "#2c5c6a")); // (feed in a black tray reads dark)
        // The flood and drain fittings under it, the feed line down to the floor.
        PipeY(m, 0.3, 0.76, -X + 0.25, -0.2, 0.02, Line);
        PipeY(m, 0.3, 0.76, -X + 0.25, 0.2, 0.025, Line);
        PipeZ(m, -0.2, 0.2, -X + 0.25, 0.3, 0.026, Line);
        PipeY(m, 0.004, 0.3, -X + 0.25, 0, 0.026, Line);
        // The interlighting: an LED bar each side of the row, between the vines, at mid height.
        foreach (var z in new[] { -0.32, 0.32 })
        {
            m.Box(-X + 0.08, 1.38, z - 0.025, X - 0.08, 1.42, z + 0.025, Housing);
            Lit(m, -X + 0.1, 1.372, z - 0.016, X - 0.1, 1.384, z + 0.016, Lamp);
            Lit(m, -X + 0.1, 1.416, z - 0.016, X - 0.1, 1.428, z + 0.016, Lamp);
            foreach (var x in new[] { -X + 0.05, X - 0.05 })
                PipeZ(m, Math.Min(0, z), Math.Max(0, z), x, 1.4, 0.012, Galv); // (hung off the end posts)
        }
        PipeX(m, -X + 0.075, X - 0.075, 2.3, 0, 0.006, Line); // the top wire
        // Five slabs, a vine on each, up its string.
        for (var v = 0; v < 5; v++)
        {
            var x = -0.88 + v * 0.44;
            var z = (v % 2 == 0 ? -0.08 : 0.08);
            m.Box(x - 0.18, 0.8, z - 0.09, x + 0.18, 0.89, z + 0.09, Wool);
            m.Box(x - 0.05, 0.886, z - 0.05, x + 0.05, 0.95, z + 0.05, "#b8a87d"); // (its propagation block)
            PipeY(m, 0.95, 2.3, x, z, 0.0025, Twine); // its string
            var seed = v * 59;
            var x0 = x;
            m.Animated(DesignAnim.Sway, () =>
            {
                // The stem winding up the string, a little off it.
                for (var y = 0.94; y < 2.2; y += 0.12)
                {
                    var off = 0.012 * Math.Sin(y * 9 + v);
                    m.Box(x0 + off - 0.007, y, z - 0.007, x0 + off + 0.007, y + 0.124, z + 0.007, Stem);
                }
                // Its leaves, two-sided along the stem, each a compound leaf of three leaflets.
                var i = 0;
                for (var y = 1.0; y < 2.2; y += 0.12, i++)
                {
                    var yaw = i * 2.4 + (Rand(seed + i) - 0.5) * 0.8; // (round the stem, as a tomato's leaves spiral)
                    var len = 0.24 + 0.1 * Rand(seed + 20 + i) - 0.05 * (y - 1.0);
                    var cy = Math.Cos(yaw);
                    var sy = Math.Sin(yaw);
                    var tone = 0.85 + 0.3 * Rand(seed + 40 + i);
                    LeafAt(m, x0, y, z, yaw, 0.25, len, len * 0.4, Leaf1, tone); // its leaf: the end leaflet and two pairs along the rachis
                    foreach (var (at, sz) in new[] { (0.35, 0.5), (0.65, 0.6) })
                    {
                        double ax = x0 + cy * len * at, az = z + sy * len * at, ay = y + 0.04 * at;
                        LeafAt(m, ax, ay, az, yaw + 1.0, 0.1, len * sz, len * sz * 0.5, Leaf3, tone);
                        LeafAt(m, ax, ay, az, yaw - 1.0, 0.1, len * sz, len * sz * 0.5, Leaf1, tone * 0.95);
                    }
                }
                // Its trusses: ripe low down, turning and green higher up.
                for (var t = 0; t < 3; t++)
                {
                    var ty = 1.08 + t * 0.36 + 0.05 * Rand(seed + 90 + t);
                    var side = t % 2 == 0 ? 1 : -1;
                    var colour = t == 0 ? Tomato : t == 1 ? Orange : Unripe;
                    for (var f = 0; f < 5; f++)
                    {
                        var fx = x0 + side * (0.05 + 0.03 * f);
                        var fy = ty - 0.02 * f - 0.03 * Rand(seed + 100 + t * 7 + f);
                        Fruit(m, fx, fy, z + (f % 2 == 0 ? 0.025 : -0.02), 0.021 + 0.007 * Rand(seed + 120 + f), t == 1 && f > 2 ? Unripe : colour);
                    }
                    m.Box(x0, ty + 0.025, z - 0.004, x0 + side * 0.18, ty + 0.035, z + 0.004, Stem); // (its truss stem)
                }
            });
        }
    }

    // ---------------------------------------------------------------- the algae photobioreactor

    private static void AlgaeReactor(DesignMesh m)
    {
        const double X = 0.9, Z = 0.3;
        // Its back frame and the light panel the tubes stand in front of.
        m.Box(-X, 0.004, -Z, X, 2.3, -Z + 0.06, Housing);
        Lit(m, -X + 0.08, 0.3, -Z + 0.056, X - 0.08, 2.0, -Z + 0.07, Lamp);
        m.Box(-X, 0.004, -Z + 0.056, X, 0.22, Z, "#2a3034"); // (its skid, the pump and the sparger's air line in it)
        m.Box(-X + 0.1, 0.216, -0.02, -X + 0.42, 0.42, 0.2, Steel); // the circulation pump
        m.Barrel(-X + 0.26, 0.32, 0.196, 0.25, 0.07, 10, Housing);
        // The headers: the sparger along the foot, the return along the top, the degassing tank over it.
        PipeX(m, -X + 0.04, X - 0.04, 0.27, 0.04, 0.035, Steel);
        PipeX(m, -X + 0.04, X - 0.04, 2.06, 0.04, 0.035, Steel);
        m.Box(0.2, 2.09, -0.18, 0.84, 2.3, 0.16, "#c4c9c3");
        m.Box(0.24, 2.12, 0.156, 0.42, 2.26, 0.164, Nutrient); // (its sight glass)
        // A CO2 bottle strapped at the side, its regulator and line to the sparger.
        m.Frustum(0.22, 0.09, 1.3, 0.09, 10, "#6b6f73", cx: X - 0.1, cz: 0.18);
        m.Frustum(1.296, 0.09, 1.4, 0.03, 10, "#6b6f73", cx: X - 0.1, cz: 0.18);
        m.Box(X - 0.13, 1.4, 0.15, X - 0.07, 1.47, 0.21, Steel);
        // Its control panel: a lit readout and the gauges.
        m.Box(-X + 0.5, 0.26, 0.17, -X + 0.86, 0.6, 0.23, Housing);
        Lit(m, -X + 0.53, 0.46, 0.226, -X + 0.83, 0.57, 0.234, "#7ee08a");
        // Seven tubes of culture, each a little different in its density, bubbles rising in them.
        for (var i = 0; i < 7; i++)
        {
            var x = -0.72 + i * 0.24;
            m.Frustum(0.3, 0.06, 0.34, 0.06, 10, Steel, cx: x, cz: 0.04); // its foot and head collars
            m.Frustum(1.98, 0.06, 2.02, 0.06, 10, Steel, cx: x, cz: 0.04);
            var colour = i % 3 == 0 ? CultureDeep : Culture;
            var kind = DesignAnim.Rise + i % 4;
            m.Animated(kind, () => m.Frustum(0.336, 0.052, 1.94, 0.052, 10, colour, cap0: false, cap1: false, cx: x, cz: 0.04));
            m.Frustum(1.936, 0.052, 1.984, 0.052, 10, Foam, cap0: false, cx: x, cz: 0.04); // (the foam at its head)
            m.Box(x - 0.012, 1.1, -Z + 0.06, x + 0.012, 1.14, 0.0, Steel); // its bracket
        }
    }

    // ---------------------------------------------------------------- the propagation rack

    private static void PropagationRack(DesignMesh m)
    {
        const double X = 0.6, Z = 0.35;
        m.Box(-X, 0.004, -Z, -X + 0.03, 2.0, Z, "#e6e9e8"); // its white sides and back, to throw the light back
        m.Box(X - 0.03, 0.004, -Z, X, 2.0, Z, "#e6e9e8");
        m.Box(-X + 0.026, 0.004, -Z, X - 0.026, 2.0, -Z + 0.02, "#dfe3e2");
        m.Box(-X + 0.026, 1.97, -Z + 0.016, X - 0.026, 2.0, -Z + 0.06, Galv); // (its top rails, open over the top shelf's lamps)
        m.Box(-X + 0.026, 1.97, Z - 0.05, X - 0.026, 2.0, Z - 0.01, Galv);
        for (var s = 0; s < 4; s++)
        {
            var y = 0.12 + s * 0.46;
            m.Box(-X + 0.026, y - 0.02, -Z + 0.016, X - 0.026, y, Z - 0.01, Galv); // its shelf
            // The pink strips under the shelf over it.
            var top = y + 0.42;
            foreach (var z in new[] { -0.15, 0.1 })
            {
                m.Box(-X + 0.026, top, z - 0.02, X - 0.026, top + 0.02, z + 0.02, Housing); // (from side to side)
                Lit(m, -X + 0.07, top - 0.012, z - 0.012, X - 0.07, top + 0.004, z + 0.012, Pink);
            }
            // Two seedling trays, their cells in rows, a seedling's two first leaves in each.
            foreach (var tx in new[] { -0.28, 0.28 })
            {
                m.Box(tx - 0.26, y - 0.004, -0.26, tx + 0.26, y + 0.05, 0.24, Tray);
                m.Box(tx - 0.25, y + 0.046, -0.25, tx + 0.25, y + 0.054, 0.23, "#3a2f24"); // (the plugs' compost)
                var seed = s * 211 + (int)(tx * 100);
                m.Animated(DesignAnim.Sway, () =>
                {
                    for (var r = 0; r < 6; r++)
                        for (var c = 0; c < 5; c++)
                        {
                            double x = tx - 0.2 + c * 0.1, z = -0.21 + r * 0.08;
                            var k = seed + r * 5 + c;
                            if (Rand(k) < 0.08)
                                continue; // (one that didn't come up)
                            var h = 0.02 + 0.04 * Rand(k + 3) + 0.015 * s;
                            m.Box(x - 0.002, y + 0.05, z - 0.002, x + 0.002, y + 0.05 + h, z + 0.002, Stem);
                            var yaw = Rand(k + 5) * Math.PI;
                            LeafAt(m, x, y + 0.05 + h, z, yaw, 0.35, 0.025 + 0.012 * s, 0.02 + 0.006 * s, Leaf4, 0.9 + 0.2 * Rand(k + 7));
                            LeafAt(m, x, y + 0.05 + h, z, yaw + Math.PI, 0.35, 0.025 + 0.012 * s, 0.02 + 0.006 * s, Leaf2, 0.9 + 0.2 * Rand(k + 9));
                        }
                });
            }
        }
    }

    // ---------------------------------------------------------------- the nutrient station

    private static void NutrientStation(DesignMesh m)
    {
        const double X = 0.8, Z = 0.3;
        m.Box(-X, 0.004, -Z, X, 0.08, Z, "#2a3034"); // its bunded skid
        m.Box(-X, 0.076, -Z, X, 1.9, -Z + 0.04, Housing); // its back board
        // The mixing tank, its open inspection port showing the feed going round.
        m.Frustum(0.076, 0.28, 1.0, 0.28, 14, "#d4d8d2", cx: -0.42, cz: 0.0);
        m.Frustum(0.996, 0.28, 1.04, 0.24, 14, "#c4c9c3", cap1: false, cx: -0.42, cz: 0.0);
        m.Animated(DesignAnim.Flow, () => m.Frustum(0.98, 0.236, 1.0, 0.236, 14, Nutrient, cap0: false, cx: -0.42, cz: 0.0));
        m.Box(-0.44, 0.15, 0.276, -0.4, 0.95, 0.29, "#8fb3c4"); // (its level tube)
        m.Barrel(-0.06, 0.95, -0.02, 0.0, 0.02, 8, Steel); // (its stirrer's motor, off the board)
        m.Box(-0.5, 1.04, -0.04, -0.34, 1.12, 0.04, Steel);
        // Three dosing jugs on a shelf: A and B feed and the pH down, labelled by colour.
        m.Box(0.02, 0.6, -Z + 0.036, X - 0.02, 0.63, 0.12, Galv);
        var jugs = new[] { ("#3f6fb0", 0.12), ("#c0392b", 0.34), ("#c9a21c", 0.56) };
        foreach (var (label, x) in jugs)
        {
            m.Box(x - 0.08, 0.626, -0.18, x + 0.08, 0.92, -0.02, "#e8ecea");
            m.Box(x - 0.082, 0.72, -0.024, x + 0.082, 0.8, -0.016, label);
            m.Frustum(0.916, 0.03, 0.96, 0.03, 8, label, cx: x, cz: -0.1);
            PipeY(m, 0.96, 1.22, x, -0.1, 0.004, Line); // its suction line up to its pump
        }
        // The peristaltic pumps on the board, the controller over them.
        foreach (var (_, x) in jugs)
        {
            m.Box(x - 0.07, 1.2, -Z + 0.036, x + 0.07, 1.34, -0.16, Steel);
            m.Barrel(x, 1.27, -0.164, -0.14, 0.05, 10, "#d9a23d");
        }
        m.Box(0.02, 1.42, -Z + 0.036, 0.7, 1.82, -0.2, Housing);
        Lit(m, 0.06, 1.56, -0.204, 0.4, 1.78, -0.196, "#7ee08a"); // (its readout: EC, pH, temperature)
        for (var b = 0; b < 4; b++)
            m.Box(0.46 + b * 0.055, 1.5, -0.206, 0.5 + b * 0.055, 1.54, -0.19, b == 0 ? "#c0392b" : Steel);
        // The dosing lines into the tank, drops running down them.
        foreach (var (_, x) in jugs)
            m.Animated(DesignAnim.Flow, () => PipeX(m, -0.2, x - 0.004, 1.3, -0.17 + 0.01 * x, 0.004, "#8fb3c4"));
        m.Animated(DesignAnim.Drip, () => PipeY(m, 1.04, 1.3, -0.21, -0.165, 0.005, "#8fb3c4"));
        // The filter housing and the feed main out to the gardens.
        m.Frustum(0.076, 0.07, 0.6, 0.07, 10, "#b8bdc4", cx: X - 0.12, cz: 0.18);
        PipeY(m, 0.6, 1.9, X - 0.12, 0.18, 0.025, Line);
        PipeX(m, -0.14, X - 0.12, 0.3, 0.18, 0.025, Line);
    }
}
