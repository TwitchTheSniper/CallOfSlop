using System.Text.Json.Nodes;
using static CallOfSlop.PlanetGen;

namespace CallOfSlop;

/// <summary>
/// Tangle, Caledon's big jungle moon (Karl, 2026-11-29), overhauled after the second opinion on its look (Sean,
/// 2026-11-30: /mnt/project-files/second-opinion/6-tangle-look, Neon's direction adopted): sunlit, humid, vertical
/// tropical country, high-contrast rather than grey-green; more relief so highland jungle and cloud forest show; rock on
/// cliffs from 32 degrees; cloud base above the peaks; clearer calm days. Every metre here is the ground's own (the old
/// Python tool wrote it at a quarter size and grew it; the values below are those grown ones where unchanged).
/// </summary>
public static partial class TangleWorld
{
    public static PlanetDef Make()
    {
        var w = new PlanetDef
        {
            Name = "Tangle", Order = 8, Radius = 16000, Strength = 10, Landing = -45, PoleFlat = 90, PoleEdge = 220, // (level with the low jungle round the pole: the broader relief put 36 m on a mesa)
            Description = "Tangle, Caledon's big moon in Frostreach (Systems/Frostreach.json): a 16 km jungle, hot and wet from pole to pole. Giant trees stand over a closed canopy, karst towers break the slopes, cloud forest caps the volcanic peaks, and gorges, crater lakes and palm swamps cut the low ground. Gold and copper under the roots.",
        };
        w.Skybox = new JsonObject
        {
            ["preset"] = "clear", ["zenith"] = "#6e9498", ["horizon"] = "#dce4d2", ["ground"] = "#3a4a2c",
            ["sun"] = new JsonObject { ["color"] = "#fff2cc", ["intensity"] = 1.35 },
            ["clouds"] = new JsonObject { ["coverage"] = 0.48, ["density"] = 0.65, ["altitude"] = 2300, ["speed"] = 8 }, // (base above the 1.7 km peaks)
            ["haze"] = new JsonObject { ["color"] = "#c8d6c4", ["strength"] = 0.55 },
            ["ambient"] = 0.65,
            ["twilight"] = 2.5, // (the one-hour day, Frostreach.json: the sun's light fails from about 14 degrees up to 6 under, some five minutes)
        };
        w.Rain = new JsonObject { ["seed"] = 11, ["haze"] = 0.28 }; // (calm days see about 4 km; storms and their mist still close in)
        w.Surface = new JsonObject
        {
            ["grass"] = "#283e18", ["dirt"] = "#3e3220", ["rock"] = "#464b42", ["sand"] = "#a89668",
            ["dirtSlope"] = 24, ["rockSlope"] = 36, ["sandBelow"] = -120, // (rock from 32 degrees, full at 40: cliffs and gorge walls show rock)
            ["sea"] = "#2d7a6e", ["seaDeep"] = "#133d3a", ["seaShore"] = "#a89668",
            // Rock layers (Sean, 2026-12-01: terrain variety): pale limestone, ochre and grey bands by height on every cliff,
            // dipping one way over a region; gorge floors and shores wet and muddy, scree at tower and gorge walls' feet.
            ["strata"] = new JsonObject
            {
                ["shades"] = new JsonArray("#a49c84", "#8a6a44", "#6a6a60", "#b4ab92", "#76583a"),
                ["band"] = 8, ["tilt"] = 45, ["wobble"] = 2.5, ["mix"] = 0.75,
            },
            ["wetDark"] = 0.32, ["mud"] = "#3a2e1e", ["scree"] = "#7a7466",
        };
        w.Ore = new JsonObject
        {
            ["gold vein"] = 1.5, ["copper vein"] = 1.5, ["sand bed"] = 1, ["iron vein"] = 0.6, ["stone seam"] = 0.8, ["helium pocket"] = 0, ["levite seam"] = 0.5,
        };
        // Karl (2026-11-30): "populated with zombies", risen from the ground 35-80 m off. Sean (2026-12-02): by the biome they
        // rise in, with quiet ground (a third of each biome by a slow mask, glades, cliffs, water, tepui and tower tops) and a
        // 300 m safe ring round the landing at the pole. Rows: the analysis page's table (docs/sandbox/WILDS.md).
        w.Wilds = Wilds();

        w.Features.AddRange(
        [
            Noise(230, 5600, 6, 91), // broad relief: enough height for the highland tiers
            Noise(180, 2480, 5, 92, ("ridged", true)), // broken hill country everywhere
            Mountain(40, 60, 3600, 1240, 93, ridges: 0.9, erosion: 0.9), // the Crown, the tallest
            Mountain(-20, 150, 3000, 1040, 94, ridges: 0.9, erosion: 0.9),
            Mountain(10, 260, 3200, 1120, 95, ridges: 0.85, erosion: 0.9),
            Mountain(-55, 320, 2600, 880, 96, ridges: 0.9, erosion: 0.85),
            Mountain(60, 200, 2400, 800, 97, ridges: 0.85, erosion: 0.9),
            Mountain(82, 35, 2200, 950, 98, ridges: 0.9, erosion: 0.9), // the Watch: the peak on the start's skyline
            Crater(40, 60, 480, 180, 50), // the Crown's caldera
            Crater(-30, 40, 880, 140, 60),
            Crater(15, 120, 640, 110, 40),
            // Table mountains and a fault scarp (Tangle terrain, Sean 2026-12-01): flat tops over sheer walls and talus aprons,
            // their tops the ground at their feet plus their height, so they stand clear of the hill country round them.
            Tepui(80, 140, 700, 220, 51), // the Watchtower: in sight of the start
            Tepui(-30, 110, 1100, 300, 52, ("wander", 0.32)), // the Anvil
            Tepui(30, 330, 520, 150, 53, ("wander", 0.2)),
            Scarp(-35, 230, 60, 7000, 1400, 170, 54), // the Break: high country on its north-west side
            // Gullies down the mountains' flanks, finer ones between.
            Gullies(40, 60, 3400, 700, 18, 120, 61),
            Gullies(-20, 150, 2900, 600, 15, 110, 62),
            Gullies(10, 260, 3000, 650, 15, 110, 63),
            Gullies(-55, 320, 2500, 500, 13, 100, 64),
            Gullies(60, 200, 2300, 480, 13, 100, 65),
            Gullies(82, 35, 2100, 420, 12, 95, 66),
            Terrace(44, 0.7, -5, 200, 4400, 2400), // the Stair: karst benches
            // Gorges: narrower and more winding than before, so they read as cuts, not worms, from the air.
            // Their floors are levels that only fall along the bearing (room for wave 2's rivers), their walls benches.
            More(Rift(25, 100, 70, 12800, 560, 340, 0.2, 1800, 31), ("steps", 40.0), ("fall", 2.0), ("sides", 4)), // the Throat
            More(Rift(-10, 220, 160, 10400, 500, 280, 0.2, 1600, 32), ("steps", 35.0), ("fall", 1.5), ("sides", 3)),
            More(Rift(55, 300, 30, 8800, 480, 240, 0.25, 1700, 33), ("steps", 30.0), ("fall", 1.5)),
            More(Rift(-40, 90, 120, 8000, 440, 220, 0.25, 1520, 34), ("steps", 30.0), ("fall", 1.5), ("sides", 2)),
            Noise(9, 60, 3, 35, ("ridged", true), ("lat", -5.0), ("lon", 200.0), ("radius", 4400.0), ("edge", 2000.0)), // the Stair's broken limestone
            More(Rift(0, -60, 110, 14000, 600, 300, 0.15, 2080, 35), ("steps", 45.0), ("fall", 2.0), ("sides", 5)), // the Abyss
            More(Rift(84, 60, 45, 3600, 520, 180, 0.2, 900, 37), ("steps", 25.0), ("fall", 3.0), ("sides", 2)), // the Cut: a gorge in sight of the start
            // Tower karst (Neon, 2026-11-30): fields of sheer, flat-topped limestone towers 60-120 m tall, jungle on their tops.
            Karst(-5, 200, 3600, 800, 79, 28, 95, 0.5, 0.6, 41), // the Stair's towers
            Karst(85.5, 200, 650, 200, 68, 24, 80, 0.5, 0.65, 42), // a cluster in sight of the start
            Karst(30, 80, 2500, 600, 79, 28, 95, 0.5, 0.6, 43),
            Karst(-15, 280, 2500, 600, 84, 30, 105, 0.5, 0.55, 44),
            Karst(50, 140, 2000, 500, 74, 26, 90, 0.5, 0.6, 45),
            Karst(-45, 25, 2000, 500, 74, 26, 85, 0.5, 0.65, 46),
            Karst(5, 330, 2200, 600, 79, 28, 100, 0.5, 0.55, 47),
            Karst(65, 20, 1800, 500, 74, 26, 90, 0.5, 0.6, 48),
            // Knolls on the low ground and savanna, and a drumlin field: soft hills 10-25 m high.
            Hummocks(85, 300, 600, 140, 50, 14, 0.6, 71, ("edge", 200.0)), // in sight of the start
            Hummocks(75, 280, 1500, 150, 55, 18, 0.6, 72),
            Hummocks(20, 200, 1800, 160, 60, 20, 0.55, 73),
            Hummocks(-60, 180, 2000, 120, 40, 16, 0.65, 74, ("stretch", 3.0), ("bearing", 30.0)), // drumlins
            Hummocks(-5, 20, 1600, 150, 55, 22, 0.5, 75),
            // Rock outcrops (Sean, 2026-12-01: "smaller detailed rock outcroppings"): broken slabs a few metres high, one face
            // sheer, gathered in rocky stretches. Bigger tors on the mountains' shoulders and the tepuis' aprons, small ledges
            // in the hill country and kopjes on the savanna. Before the grain, so the grain roughens their faces.
            Outcrops(86, 250, 1400, 36, 5, 3.5, 0.45, 111, ("edge", 400.0)), // in sight of the start
            Outcrops(82, 35, 3200, 70, 10, 7, 0.5, 112, ("patchScale", 700.0)), // the Watch's shoulders
            Outcrops(40, 60, 4200, 80, 12, 9, 0.45, 113, ("patchScale", 800.0)), // the Crown
            Outcrops(-20, 150, 3600, 75, 11, 8, 0.45, 114, ("patchScale", 800.0)),
            Outcrops(10, 260, 3800, 75, 11, 8, 0.45, 115, ("patchScale", 800.0)),
            Outcrops(-55, 320, 3200, 70, 10, 7, 0.5, 116, ("patchScale", 700.0)),
            Outcrops(60, 200, 3000, 70, 10, 7, 0.5, 117, ("patchScale", 700.0)),
            Outcrops(80, 140, 1600, 45, 7, 5, 0.55, 118, ("edge", 400.0)), // round the Watchtower's apron
            Outcrops(-30, 110, 2200, 50, 8, 5, 0.5, 119), // the Anvil's
            Outcrops(30, 330, 1300, 45, 7, 5, 0.5, 120),
            Outcrops(-35, 230, 6000, 50, 8, 5, 0.45, 121, ("stretch", 3.0)), // along the Break
            Outcrops(-5, 20, 5000, 40, 6, 4, 0.35, 122), // hill country
            Outcrops(20, 200, 5000, 40, 6, 4, 0.35, 123),
            Outcrops(-60, 180, 5000, 40, 6, 3.5, 0.3, 124),
            Outcrops(45, -100, 5000, 40, 6, 4, 0.3, 125),
            Outcrops(-20, -40, 5000, 40, 6, 4, 0.3, 126),
            Outcrops(65, 260, 4500, 40, 6, 4, 0.35, 127),
            Outcrops(-40, 40, 4500, 40, 6, 4, 0.35, 128),
            Outcrops(26, 35, 4500, 55, 9, 6, 0.4, 129, ("dip", 0.3), ("patchScale", 600.0)), // kopjes, rounder
            Outcrops(-10, 100, 4500, 55, 9, 6, 0.4, 130, ("dip", 0.3), ("patchScale", 600.0)),
            Noise(4, 30, 3, 36),
            Noise(0.5, 12, 2, 9), // the grain under your feet
            // Fields and clearings (Tangle terrain, Sean 2026-12-01: "overgrown, looks only"): old paddy terraces stepped
            // down the hillsides, plantations in rows (bananas, tea under shade trees, maize, oil palms) and glades, the
            // jungle creeping back into them. After the grain, so treads and plantation floors lie smooth; crops are the
            // field biomes below (1 paddies, 2 bananas, 3 tea, 4 maize, 5 glade, 6 palms).
            Field(85, -60, 320, 190, 20, 1, 81, ("step", 2.4), ("sharp", 0.6), ("overgrown", 0.35)), // paddies in sight of the start
            Field(85, -90, 420, 260, 70, 2, 82, ("flat", 0.6), ("cut", 8.0), ("overgrown", 0.3)), // bananas beside them
            Field(82, 120, 460, 280, 140, 4, 83, ("flat", 0.7), ("cut", 6.0), ("overgrown", 0.45)), // maize on the savanna edge
            Field(88, 120, 170, 110, 30, 5, 84, ("flat", 0.3), ("cut", 3.0), ("square", 2.0), ("wander", 0.3), ("overgrown", 0.2)), // a glade by the landing
            Field(79, 90, 360, 200, 110, 3, 85, ("flat", 0.4), ("cut", 6.0), ("overgrown", 0.25)), // a tea garden
            Field(76, -90, 380, 220, 160, 1, 86, ("step", 2.6), ("sharp", 0.6), ("overgrown", 0.4)),
            Field(79, -60, 400, 240, 10, 2, 87, ("flat", 0.6), ("cut", 8.0), ("overgrown", 0.35)),
            Field(76, 150, 500, 300, 60, 4, 88, ("flat", 0.7), ("cut", 6.0), ("overgrown", 0.5)),
            Field(85, 150, 150, 100, 0, 5, 89, ("flat", 0.3), ("cut", 3.0), ("square", 2.0), ("wander", 0.35), ("overgrown", 0.2)),
            Field(10, -60, 340, 200, 45, 1, 90, ("step", 2.2), ("sharp", 0.6), ("overgrown", 0.3)),
            Field(-20, -30, 300, 180, 120, 1, 91, ("step", 2.5), ("sharp", 0.6), ("overgrown", 0.45)),
            Field(-50, 150, 360, 220, 80, 1, 92, ("step", 2.4), ("sharp", 0.6), ("overgrown", 0.35)),
            Field(25, -150, 300, 200, 15, 1, 93, ("step", 2.6), ("sharp", 0.6), ("overgrown", 0.4)),
            Field(-5, -60, 420, 260, 100, 2, 94, ("flat", 0.6), ("cut", 8.0), ("overgrown", 0.3)),
            Field(10, 90, 380, 240, 30, 2, 95, ("flat", 0.6), ("cut", 8.0), ("overgrown", 0.35)),
            Field(-50, 120, 400, 240, 140, 2, 96, ("flat", 0.6), ("cut", 8.0), ("overgrown", 0.4)),
            Field(40, -90, 380, 220, 60, 3, 97, ("flat", 0.4), ("cut", 6.0), ("overgrown", 0.3)),
            Field(55, -120, 340, 200, 150, 3, 98, ("flat", 0.4), ("cut", 6.0), ("overgrown", 0.35)),
            Field(25, 0, 360, 210, 20, 3, 99, ("flat", 0.4), ("cut", 6.0), ("overgrown", 0.3)),
            Field(-20, 60, 480, 300, 90, 4, 100, ("flat", 0.7), ("cut", 6.0), ("overgrown", 0.5)),
            Field(10, 0, 440, 260, 160, 4, 101, ("flat", 0.7), ("cut", 6.0), ("overgrown", 0.45)),
            Field(40, 0, 420, 260, 40, 4, 102, ("flat", 0.7), ("cut", 6.0), ("overgrown", 0.5)),
            Field(55, 90, 520, 340, 75, 6, 103, ("flat", 0.5), ("cut", 8.0), ("overgrown", 0.3)),
            Field(-35, 60, 480, 320, 10, 6, 104, ("flat", 0.5), ("cut", 8.0), ("overgrown", 0.35)),
            Field(40, -150, 180, 120, 50, 5, 105, ("flat", 0.3), ("cut", 3.0), ("square", 2.0), ("wander", 0.3), ("overgrown", 0.2)),
            Field(25, -90, 160, 110, 120, 5, 106, ("flat", 0.3), ("cut", 3.0), ("square", 2.0), ("wander", 0.35), ("overgrown", 0.2)),
            Field(-5, 120, 200, 130, 80, 5, 107, ("flat", 0.3), ("cut", 3.0), ("square", 2.0), ("wander", 0.3), ("overgrown", 0.25)),
            // Seas after the fine grain (water is flat), where the old tool's seeded draw put them.
            Sea(27.44, 155.66, 4400, 90, 1520, 0.41, true, 360),
            Sea(15.96, 16.81, 3200, 80, 1200, 0.5, true, 361),
            Sea(-57.2, 255.09, 2400, 70, 960, 0.45, true, 362),
            // Lakes (Tangle terrain wave 2, Sean 2026-12-01): a crater lake in the Crown's caldera and the crater at 15, 120,
            // and tarns in the mountains' high hollows. Each is a small sea: its level the ground round its rim.
            Sea(40, 60, 300, 35, 150, 0.25, true, 363), // the Crown's crater lake
            Sea(15, 120, 420, 30, 200, 0.3, true, 364),
            Sea(-18, 147, 160, 14, 90, 0.35, true, 365), // tarns
            Sea(13, 263, 170, 14, 90, 0.35, true, 366),
            Sea(58, 203, 140, 12, 80, 0.35, true, 367),
            Sea(-52, 322, 150, 12, 80, 0.35, true, 368),
            Sea(84.59, 119.0, 150, 10, 70, 0.3, true, 369), // pools at the gorges' low ends, where their rivers end
            Sea(8.78, -80.34, 170, 10, 80, 0.3, true, 370),
            Sea(-25.42, -134.13, 160, 10, 80, 0.3, true, 371),
            Sea(-40, 172, 900, 25, 450, 0.45, true, 372), // lowland lakes where the new rivers end (Sean, 2026-12-01: "a few more rivers")
            Sea(50, -35, 800, 22, 400, 0.45, true, 373),
            // Rivers last (water is flat across and only ever falls along them): traced down the ground from their sources
            // to the seas, with rapids where it steepens and falls over the cliffs, or along a gorge's level floor.
            River(40, 60, 235, 40000, 10, 34, 381, ("toLat", 18.0), ("toLon", 21.0), ("steer", 40.0), ("bends", 760.0), ("bendLength", 2200.0)), // the Crown river: out of the caldera lake, down to the sea at 16, 17
            River(13, 263, 190, 40000, 8, 30, 382, ("toLat", -54.0), ("toLon", 256.0), ("bends", 600.0), ("bendLength", 1760.0), ("zigzag", 0.6)), // out of the tarn on the third peak, south to the sea at -57, 255
            River(-18, 147, 10, 40000, 8, 28, 383, ("toLat", 24.0), ("toLon", 155.0), ("bends", 520.0), ("bendLength", 1540.0)), // out of the tarn on the second peak, north to the sea at 27, 156
            River(58, 203, 230, 40000, 7, 26, 384, ("toLat", 29.0), ("toLon", 160.0), ("bends", 480.0), ("bendLength", 1430.0), ("zigzag", 0.5)),
            River(15, 120, 75, 40000, 9, 28, 385, ("toLat", 26.0), ("toLon", 151.0), ("bends", 640.0), ("bendLength", 1650.0)), // out of the crater lake
            // More rivers (Sean, 2026-12-01: "a few more rivers"), winding on the flat and straighter down the mountains.
            River(-52, 322, 250, 40000, 8, 26, 389, ("toLat", -55.0), ("toLon", 258.0), ("steer", 60.0), ("bends", 560.0), ("bendLength", 1650.0), ("zigzag", 0.4)), // out of the tarn on the fourth peak, west to the sea at -57, 255
            River(79, 20, 230, 40000, 9, 30, 390, ("toLat", 50.0), ("toLon", -35.0), ("steer", 30.0), ("bends", 720.0), ("bendLength", 2100.0)), // off the Watch, south-west to the lowland lake at 50, -35
            River(63, 195, 330, 40000, 7, 22, 391, ("toLat", 84.5), ("toLon", 119.0), ("bends", 440.0), ("bendLength", 1320.0), ("zigzag", 0.7)), // north to the polar gorge pool
            River(10, 266, 80, 40000, 7, 22, 392, ("toLat", 8.8), ("toLon", -80.3), ("bends", 400.0), ("bendLength", 1210.0)),
            River(-22, 153, 150, 40000, 8, 26, 393, ("toLat", -40.0), ("toLon", 172.0), ("bends", 600.0), ("bendLength", 1760.0), ("zigzag", 0.5)), // to the lowland lake at -40, 172
            River(30, 330, 0, 40000, 7, 24, 394, ("toLat", 50.0), ("toLon", -35.0), ("bends", 560.0), ("bendLength", 1650.0), ("zigzag", 0.5)), // off the tepui at 30, 330, over its wall, north to the same lake
            River(-30, 110, 120, 40000, 6, 20, 395, ("toLat", -40.0), ("toLon", 172.0), ("bends", 520.0), ("bendLength", 1540.0), ("zigzag", 0.6)), // off the Anvil's top, over its wall
            River(80, 140, 290, 40000, 5, 14, 396, ("toLat", 84.5), ("toLon", 119.0), ("bends", 240.0), ("bendLength", 770.0)), // off the Watchtower, a fall in sight of the start
            // Gorge rivers along the level floors, ending in a pool at the low end.
            RiverAlongRift(16000, 84, 60, 45, 3600, 520, 900, 37, 9, 16, 386, 0.07, ("bends", 22.0), ("bendLength", 300.0), ("zigzag", 0.5)), // the Cut's river, in sight of the start
            RiverAlongRift(16000, 0, -60, 110, 14000, 600, 2080, 35, 12, 30, 387, 0.06, ("bends", 35.0), ("bendLength", 450.0), ("zigzag", 0.5)), // the Abyss's river
            RiverAlongRift(16000, -10, 220, 160, 10400, 500, 1600, 32, 10, 26, 388, 0.06, ("bends", 30.0), ("bendLength", 420.0)),
        ]);
        AddStartDistrict(w); // (after the wilds and features it adds to: TangleDistrict.cs)
        w.Sites.Add(("home", 25, 100, 80, -335, 140)); // (on the Throat's level floor)
        w.Sites.Add(("data", -30, 40, 110, -100, 160));
        w.Biomes = Biomes();
        return w;
    }

    /// <summary>
    /// Seven tiers (Neon's table, 2026-11-30), their heights tuned to the ground with --check-planetoid: lowland jungle
    /// about 44%, highland 17%, karst 11% (a band of wetness, so it doesn't take every hill), savanna 10%, flowering slope 9%,
    /// coastal swamp 6%, cloud forest 2% (only the six peaks rise past 280 m). Emergents, acacias, understory trees and giant
    /// ferns have their own meshes (FoliageMeshes, 2026-12-01).
    /// </summary>
    /// <summary>
    /// Tangle's wild zombies (docs/sandbox/WILDS.md): a row per biome (zombies round a person, seconds between risings,
    /// runners, danger, cast by type key, and a surge on night or noise). Every zombie type has a place (Sean 2026-12-02);
    /// mire, stalker, dropper, barkback, hollow and sporer are the six Tangle types, and until they exist each rises as the
    /// walker. The juggernaut is the rarest (the matriarch of a nest is thread E's).
    /// </summary>
    private static JsonObject Wilds()
    {
        static JsonObject Row(int zombies, double every, double runners, double danger, params (string Key, double Weight)[] cast)
        {
            var c = new JsonObject();
            foreach (var (k, wt) in cast)
                c[k] = wt;
            var row = new JsonObject { ["zombies"] = zombies, ["every"] = every, ["runners"] = runners, ["danger"] = danger };
            if (cast.Length > 0)
                row["cast"] = c;
            return row;
        }
        static JsonObject Crawl(JsonObject row, double share)
        {
            row["crawlers"] = share; // (the walkers' share that lie flat in the crop until a person comes near: ZombiesAmbush.cs)
            return row;
        }
        static JsonObject Surge(JsonObject row, int zombies, double seconds, string on)
        {
            row["surge"] = new JsonObject { ["zombies"] = zombies, ["seconds"] = seconds, ["on"] = new JsonArray(on, "alarm") }; // (and a nest's alarm, thread E)
            return row;
        }
        static JsonObject Nest(string part, double baseScale, double scale, double climb, int horde) =>
            new() { ["part"] = part, ["base"] = baseScale, ["scale"] = scale, ["climb"] = climb, ["horde"] = horde };
        return new JsonObject
        {
            ["zombies"] = 9, ["near"] = 35, ["far"] = 80, ["gone"] = 170, ["every"] = 3, ["runners"] = 0.25,
            ["quiet"] = 0.3, ["quietScale"] = 600, ["slope"] = 42,
            ["safe"] = new JsonArray(new JsonObject { ["lat"] = 90, ["lon"] = 0, ["radius"] = 300 }),
            ["biomes"] = new JsonObject
            {
                ["coastal swamp"] = Surge(Row(14, 2, 0.1, 1, ("mire", 3), ("walker", 2), ("bloater", 1), ("grabber", 1)), 60, 240, "night"), // slow and thick, up out of the water beside you
                ["lowland jungle"] = Surge(Row(9, 3, 0.25, 1, ("walker", 4), ("stalker", 2), ("dropper", 1), ("pouncer", 0.5), ("brute", 0.2), ("juggernaut", 0.02)), 48, 90, "noise"), // the default: heard before seen
                ["highland jungle"] = Row(7, 3.5, 0.2, 1.3, ("walker", 3), ("barkback", 2), ("dropper", 1), ("brute", 0.5), ("juggernaut", 0.03)), // fewer, tougher
                ["karst towers"] = Row(5, 4, 0.3, 1.2, ("climber", 2), ("walker", 2), ("armoured", 1)), // down the tower walls at you
                ["cloud forest"] = Row(3, 6, 0.5, 1.2, ("hollow", 2), ("walker", 1)), // nearly empty, silent, fast in the mist
                ["savanna"] = Surge(Row(4, 5, 0.8, 0.8, ("skitterer", 2), ("walker", 1), ("pouncer", 1)), 40, 60, "noise"), // open: packs seen 150 m off
                ["flowering slope"] = Row(2, 8, 0.2, 1, ("sporer", 1), ("walker", 1)), // pretty and nearly safe
                ["rice paddies"] = Crawl(Row(8, 2.5, 0.2, 1, ("mire", 2), ("walker", 2), ("grabber", 1)), 0.4),
                ["maize field"] = Crawl(Surge(Row(10, 2.5, 0.3, 1, ("walker", 3), ("armoured", 0.3)), 30, 120, "night"), 0.6), // you can't see your feet: crawlers lie in the crop
                ["banana plantation"] = Row(5, 4, 0.25, 1, ("walker", 3), ("dropper", 1), ("armoured", 0.3)),
                ["tea garden"] = Row(3, 4, 0.25, 1, ("walker", 3), ("armoured", 0.3)),
                ["palm grove"] = Row(6, 4, 0.25, 1, ("walker", 3), ("dropper", 1), ("pouncer", 0.5)),
                ["glade"] = Row(0, 3, 0, 1), // a place to breathe and build
                ["depot track"] = Row(6, 3.5, 0.25, 1, ("walker", 4), ("stalker", 1)), // the start district's old tracks: fewer than the jungle round them
                ["depot yard"] = Row(0, 3, 0, 1), // its yards: nothing rises on the hard standing
            },
            // Nests (thread E, Sean 2026-12-02: sources by biome, mostly structures, rarely a matriarch; cleared for good): sites at
            // least 1.5 km apart, none within 1.5 km of the landing; a territory of 320 m where the count climbs and the crowd
            // masses the kind's horde behind the individuals until the nest is destroyed (GameSandboxNests.cs).
            ["nests"] = new JsonObject
            {
                ["spacing"] = 1500, ["clear"] = 1500, ["territory"] = 320, ["chance"] = 0.6, ["show"] = 650, ["hide"] = 850, ["seed"] = 2012,
                ["matriarch"] = new JsonObject { ["share"] = 0.08, ["type"] = "juggernaut", ["danger"] = 4 },
                ["kinds"] = new JsonObject
                {
                    ["spire"] = Nest("Termite Spire Nest", 1.5, 3, 150, 700), // the savanna's: packs out of the grass, big and fast
                    ["hive"] = Nest("Hive Tree Nest", 1.5, 3, 180, 600), // the jungles': pods in a dead giant
                    ["pit"] = Nest("Drowned Pit Nest", 1.5, 3.5, 200, 800), // the swamps' and paddies': slow, thick, many
                    ["burrow"] = Nest("Burrow Nest", 1.3, 2.5, 240, 400), // the karst's: rounds barely mark it, a blast brings it down
                    ["spore"] = Nest("Spore Tower Nest", 1.5, 3, 240, 300), // the cloud forest's and flowering slopes': few but strange
                },
                ["biomes"] = new JsonObject
                {
                    ["savanna"] = "spire", ["lowland jungle"] = "hive", ["highland jungle"] = "hive", ["palm grove"] = "hive",
                    ["banana plantation"] = "hive", ["coastal swamp"] = "pit", ["rice paddies"] = "pit", ["karst towers"] = "burrow",
                    ["cloud forest"] = "spore", ["flowering slope"] = "spore",
                },
            },
        };
    }

    private static JsonObject Biomes()
    {
        var list = new JsonArray
        {
            Biome("coastal swamp", 0.72, 3.0, -600, 60, 14, "#243d1e", "#3e3220", "#464b42",
                Plant("log", 0.0008, 5, 9, "#40402a", ("slope", 15.0)), // (fallen palms, mossy)
                Plant("palm", 0.014, 9, 15, "#2d5e1e", ("bark", "#4e3c28"), ("patch", 0.5), ("patchScale", 40.0), ("stand", 0.6)),
                Plant("mangrove", 0.012, 6, 11, "#2a4c1e", ("bark", "#5a4a38"), ("slope", 10.0), ("shore", 4.0), ("shallows", 2.5), ("patch", 0.5), ("patchScale", 60.0), ("stand", 0.7)), // (mangroves: the shore and the shallows)
                Plant("snag", 0.0012, 7, 14, "#7c776c", ("bark", "#7c776c"), ("patch", 0.6), ("patchScale", 90.0), ("jitter", 0.1)), // (dead trees standing in the swamp)
                Plant("reed", 0.16, 1.2, 1.9, "#4d5b24", ("patch", 0.6), ("patchScale", 14.0), ("slope", 8.0)),
                Plant("bracken", 0.10, 0.9, 1.5, "#2a4d20", ("patch", 0.4), ("patchScale", 25.0)),
                Plant("bush", 0.04, 1.0, 1.6, "#1f3a19", ("patch", 0.4)),
                Plant("grass", 0.30, 0.7, 1.2, "#30421e", ("jitter", 0.2))),
            Biome("lowland jungle", 0.38, 3.0, -600, 180, 42, "#223c16", "#3e3220", "#7a7c70", // (rock: weathered limestone, so the karst towers' walls read pale)
                Plant("log", 0.0012, 6, 12, "#3c3b26", ("slope", 22.0), ("jitter", 0.15)), // (fallen trunks, moss on bark)
                Plant("mossystones", 0.0014, 0.8, 1.8, "#4a5a34", ("slope", 35.0), ("patch", 0.5), ("patchScale", 60.0), ("jitter", 0.15)),
                Plant("emergent", 0.0016, 44, 60, "#3b6e22", ("bark", "#3c3022"), ("patch", 0.6), ("patchScale", 120.0), ("stand", 0.5)), // (emergents)
                Plant("tree", 0.013, 15, 22, "#244d18", ("bark", "#3a2e20"), ("patch", 0.3), ("patchScale", 70.0), ("stand", 0.7), ("jitter", 0.12)),
                Plant("understory", 0.006, 5, 10, "#24461a", ("bark", "#3a2e20"), ("patch", 0.4), ("patchScale", 50.0), ("stand", 0.5)), // (the mid layer under the canopy)
                Plant("emergent", 0.00035, 40, 54, "#d49a2a", ("bark", "#4a3a2a"), ("patch", 0.75), ("patchScale", 300.0), ("jitter", 0.15)), // (gold flowering emergents)
                Plant("palm", 0.009, 9, 14, "#2d5e1e", ("bark", "#4e4230"), ("patch", 0.4), ("patchScale", 45.0), ("stand", 0.5)),
                Plant("mangrove", 0.012, 6, 11, "#2a4c1e", ("bark", "#5a4a38"), ("slope", 10.0), ("shore", 3.0), ("shallows", 2.5), ("patch", 0.5), ("patchScale", 60.0), ("stand", 0.7)),
                Plant("palm", 0.022, 10, 16, "#35662a", ("bark", "#5a4a34"), ("shore", 16.0), ("patch", 0.5), ("patchScale", 80.0)), // (palm belts along the seas' shores)
                Plant("bamboo", 0.004, 8, 14, "#7a9a3a", ("patch", 0.8), ("patchScale", 110.0), ("stand", 0.6), ("slope", 35.0)), // (bamboo groves)
                Plant("giantfern", 0.14, 1.4, 2.2, "#2a521c", ("patch", 0.4), ("patchScale", 12.0)), // (giant ferns)
                Plant("bracken", 0.10, 1.0, 1.7, "#244516", ("patch", 0.5)),
                Plant("bush", 0.05, 1.0, 1.7, "#1b3512", ("patch", 0.3)),
                Plant("grass", 0.18, 0.5, 0.9, "#293e19", ("patch", 0.4)),
                Plant("boulder", 0.0003, 0.6, 2.8, "#7a7c70", ("cliffFoot", 20.0), ("slope", 30.0), ("skew", 2.0))), // (talus under the towers and gorge walls: last, so its cliff test is asked least)
            Biome("highland jungle", 0.25, 3.0, 130, 400, 48, "#28441c", "#3e3220", "#74766a",
                Plant("log", 0.001, 5, 10, "#3e3c28", ("slope", 22.0), ("jitter", 0.15)),
                Plant("mossystones", 0.0018, 0.8, 2.0, "#4e5c3a", ("slope", 40.0), ("patch", 0.5), ("patchScale", 60.0)),
                Plant("acacia", 0.0018, 30, 44, "#2f5a20", ("bark", "#6b5946"), ("patch", 0.5), ("patchScale", 150.0), ("stand", 0.5)), // (umbrella crowns)
                Plant("tree", 0.012, 14, 22, "#1f4216", ("bark", "#3d3024"), ("patch", 0.3), ("patchScale", 60.0), ("stand", 0.6), ("jitter", 0.12)),
                Plant("tree", 0.0003, 24, 34, "#a8443a", ("bark", "#4a3a2a"), ("patch", 0.7), ("patchScale", 300.0), ("jitter", 0.15)), // (red flowering crowns, rarer)
                Plant("palm", 0.004, 8, 12, "#2d5e1e", ("bark", "#4e4230")),
                Plant("bamboo", 0.005, 7, 12, "#82a040", ("patch", 0.8), ("patchScale", 90.0), ("stand", 0.6), ("slope", 40.0)),
                Plant("treefern", 0.002, 4, 7, "#2e5a22", ("bark", "#3a2e22"), ("patch", 0.5), ("patchScale", 60.0), ("slope", 42.0)),
                Plant("giantfern", 0.14, 1.2, 1.8, "#2e5224", ("patch", 0.3)),
                Plant("bracken", 0.10, 0.9, 1.5, "#28471c", ("patch", 0.4), ("patchScale", 15.0)),
                Plant("boulder", 0.0015, 0.4, 1.8, "#4c5240", ("slope", 45.0), ("skew", 2.2), ("cliffFoot", 8.0)),
                Monolith("tor", 0.00002, 0.5, 0.9, "#5e6a50", ("slope", 14.0))), // (mossy erratics on the gentle tops)
            Biome("karst towers", 0.42, 0.68, 120, 900, 90, "#2c4822", "#4e3b26", "#8e9186",
                Plant("mossystones", 0.0022, 1.0, 2.2, "#6e7464", ("slope", 45.0), ("patch", 0.4), ("patchScale", 50.0)), // (limestone blocks, pale)
                Plant("palm", 0.008, 7, 12, "#2a501a", ("bark", "#4e4230"), ("slope", 32.0)),
                Plant("tree", 0.008, 10, 16, "#1f3c16", ("bark", "#3d3024"), ("slope", 35.0), ("stand", 0.5)),
                Plant("bracken", 0.08, 0.8, 1.4, "#294a20", ("slope", 40.0), ("patch", 0.4)),
                Plant("boulder", 0.003, 0.5, 2.4, "#7e8176", ("slope", 50.0), ("skew", 2.4), ("cliffFoot", 10.0)), // (talus heaped under the tower walls)
                Monolith("tor", 0.00003, 0.5, 1.0, "#6c7660", ("slope", 16.0)), // (mossy limestone erratics)
                Monolith("pillar", 0.000012, 0.4, 0.8, "#727a68", ("slope", 12.0))),
            Biome("cloud forest", -1.0, 3.0, 280, 20000, 65, "#2d4628", "#3a4028", "#464b42",
                Plant("log", 0.0012, 4, 8, "#3e4430", ("slope", 25.0)),
                Plant("mossystones", 0.002, 0.8, 1.8, "#4a5e3e", ("slope", 45.0), ("patch", 0.4)),
                Plant("tree", 0.014, 7, 13, "#2a4824", ("bark", "#3a3a2e"), ("patch", 0.3), ("patchScale", 40.0), ("stand", 0.6), ("slope", 48.0)),
                Plant("spruce", 0.004, 9, 15, "#1b381e", ("bark", "#3e3226"), ("stand", 0.5), ("slope", 48.0)),
                Plant("treefern", 0.01, 4, 8, "#2e5c24", ("bark", "#3a2e22"), ("patch", 0.4), ("patchScale", 50.0), ("stand", 0.6), ("slope", 48.0)), // (tree ferns in the mist)
                Plant("shrub", 0.16, 0.8, 1.3, "#325026", ("patch", 0.3)),
                Plant("heather", 0.14, 0.5, 0.9, "#5a354a", ("patch", 0.4)),
                Plant("boulder", 0.002, 0.4, 2.0, "#4b4d45", ("slope", 60.0), ("skew", 2.4), ("cliffFoot", 6.0))),
            Biome("savanna", -1.0, 0.30, -600, 700, 26, "#7e8c34", "#6a4b2b", "#585a50",
                Plant("mossystones", 0.0008, 0.8, 1.6, "#6a6a56", ("slope", 30.0), ("patch", 0.6), ("patchScale", 120.0)), // (dry, lichen-grey)
                Plant("grass", 0.85, 0.8, 1.5, "#8fa038", ("jitter", 0.22), ("patch", 0.3)),
                Plant("grass", 0.22, 0.6, 1.1, "#b59e42", ("jitter", 0.2), ("patch", 0.6), ("patchScale", 15.0)),
                Plant("acacia", 0.0014, 12, 22, "#2f561e", ("bark", "#715c44"), ("patch", 0.5), ("patchScale", 120.0)), // (acacias)
                Plant("palm", 0.001, 8, 12, "#3c6224", ("bark", "#5e4f3a"), ("patch", 0.4), ("patchScale", 80.0)),
                Plant("bush", 0.015, 0.9, 1.6, "#2e4a1c", ("patch", 0.5), ("patchScale", 35.0)),
                Plant("termitemound", 0.0025, 1.5, 4.2, "#8e5c3a", ("slope", 20.0), ("patch", 0.5), ("patchScale", 140.0), ("skew", 1.8), ("jitter", 0.1)), // (termite mounds, red earth)
                Plant("flowers", 0.10, 0.7, 1.2, "#d89a30", ("patch", 0.75), ("patchScale", 30.0)), // (gold flower patches in the grass)
                Plant("boulder", 0.0022, 0.6, 2.4, "#565852", ("skew", 2.0), ("cliffFoot", 8.0)),
                Monolith("tor", 0.00004, 0.5, 1.0, "#6a6a58", ("slope", 12.0))), // (lichen-grey erratics on the open ground)
            Biome("flowering slope", 0.26, 0.42, 80, 480, 38, "#5a662c", "#5a3a24", "#5a5c54",
                Plant("heather", 0.28, 0.6, 1.1, "#9e476e", ("patch", 0.65), ("patchScale", 35.0)),
                Plant("flowers", 0.32, 0.7, 1.3, "#c0508a", ("patch", 0.65), ("patchScale", 28.0)), // (flower carpets: pink, and orange below)
                Plant("flowers", 0.16, 0.6, 1.1, "#e07a2a", ("patch", 0.7), ("patchScale", 20.0)),
                Plant("grass", 0.40, 0.6, 1.0, "#728033", ("patch", 0.4)),
                Plant("acacia", 0.0008, 12, 20, "#2f561e", ("bark", "#715c44"), ("patch", 0.5), ("patchScale", 100.0)),
                Plant("scree", 0.12, 0.4, 1.0, "#5a5c54", ("patch", 0.5), ("patchScale", 12.0)),
                Plant("boulder", 0.002, 0.4, 1.8, "#50524a", ("slope", 45.0), ("skew", 2.2), ("cliffFoot", 8.0))),
            // Field biomes: no climate of their own, only inside the fields that name them (PlanetFields.cs). Each keeps a
            // little of the jungle (saplings, a few trees) beside the field's overgrown patches.
            FieldBiome("rice paddies", 1, "#5e7c2c", "#4c5a28",
                Plant("rice", 0.9, 1.1, 1.45, "#a8c444", ("rows", 1.5), ("rowSpacing", 1.5), ("jitter", 0.12)), // (rice in rows on each tread)
                Plant("rice", 0.7, 1.0, 1.3, "#9cb83e", ("jitter", 0.15)),
                Plant("grass", 0.18, 0.6, 1.0, "#4e6a24", ("patch", 0.4)),
                Plant("reed", 0.03, 1.2, 1.8, "#5a6a2a", ("patch", 0.6), ("patchScale", 18.0)),
                Plant("palm", 0.0002, 8, 13, "#2d5e1e", ("bark", "#4e4230")),
                Plant("understory", 0.0003, 3, 6, "#2a4c1c", ("bark", "#3a2e20"))), // (saplings creeping in)
            FieldBiome("banana plantation", 2, "#3c5622", "#4e3a24",
                Plant("banana", 0.9, 4.2, 6.5, "#6aa832", ("bark", "#7a8a44"), ("rows", 8.0), ("rowSpacing", 7.5), ("jitter", 0.15)),
                Plant("understory", 0.0008, 3, 7, "#244a1a", ("bark", "#3a2e20")),
                Plant("giantfern", 0.015, 1.2, 1.9, "#2e5620", ("patch", 0.5)),
                Plant("bush", 0.006, 0.9, 1.4, "#24401a", ("patch", 0.5)),
                Plant("grass", 0.28, 0.6, 1.0, "#3a5420", ("patch", 0.4))),
            FieldBiome("tea garden", 3, "#3a5622", "#4e3a24",
                Plant("teabush", 0.95, 0.95, 1.1, "#3e7426", ("rows", 3.0), ("rowSpacing", 3.0), ("jitter", 0.08)), // (clipped hedges along the rows)
                Plant("acacia", 0.0007, 14, 20, "#2f561e", ("bark", "#715c44")), // (shade trees over the tea)
                Plant("understory", 0.0004, 3, 6, "#244a1a", ("bark", "#3a2e20")),
                Plant("grass", 0.3, 0.5, 0.9, "#3e5a22", ("patch", 0.4))),
            FieldBiome("maize field", 4, "#7a7c3a", "#6a4b2b",
                Plant("maize", 0.9, 0.9, 1.1, "#7c8c34", ("bark", "#8a9a44"), ("rows", 3.0), ("rowSpacing", 3.0), ("jitter", 0.15)),
                Plant("bush", 0.003, 0.9, 1.5, "#2e4a1c", ("patch", 0.5)),
                Plant("grass", 0.45, 0.6, 1.1, "#98943e", ("jitter", 0.2)),
                Plant("flowers", 0.04, 0.6, 1.0, "#d89a30", ("patch", 0.7), ("patchScale", 25.0)),
                Plant("acacia", 0.0003, 10, 18, "#2f561e", ("bark", "#715c44"))),
            FieldBiome("glade", 5, "#4c6626", "#4a3a24",
                Plant("log", 0.0008, 5, 10, "#3c3b26", ("slope", 22.0)),
                Plant("mossystones", 0.0008, 0.8, 1.6, "#4a5a34", ("patch", 0.5)),
                Plant("understory", 0.0012, 3, 7, "#2a4c1c", ("bark", "#3a2e20"), ("patch", 0.6), ("patchScale", 40.0)), // (saplings)
                Plant("giantfern", 0.03, 1.2, 1.9, "#2e5620", ("patch", 0.6), ("patchScale", 20.0)),
                Plant("flowers", 0.12, 0.6, 1.1, "#e0b030", ("patch", 0.7), ("patchScale", 18.0)),
                Plant("grass", 0.7, 0.6, 1.2, "#5e7a2a", ("jitter", 0.2))),
            FieldBiome("palm grove", 6, "#3e5824", "#4e3a24",
                Plant("palm", 0.9, 10, 14, "#35662a", ("bark", "#5a4a34"), ("rows", 9.0), ("rowSpacing", 9.0), ("jitter", 0.12)), // (oil palms in rows)
                Plant("bracken", 0.06, 0.9, 1.5, "#2a4d20", ("patch", 0.5)),
                Plant("understory", 0.0006, 3, 6, "#244a1a", ("bark", "#3a2e20")),
                Plant("grass", 0.3, 0.6, 1.0, "#3e5a22", ("patch", 0.4))),
        };
        foreach (var b in DistrictBiomes()) // (the start district's tracks and yards: TangleDistrict.cs)
            list.Add(b);
        return new JsonObject
        {
            ["seed"] = 7, ["tempPole"] = 22, ["tempEquator"] = 31, ["lapse"] = 6.5, ["tempNoise"] = 1.5, ["tempScale"] = 2400,
            ["wetScale"] = 2400, ["wetLow"] = 40, ["wetLowEdge"] = 160, ["wetLowAdd"] = 0.35, ["featureWet"] = 0.3,
            ["clumps"] = 0.78, ["clumpScale"] = 95, ["standScale"] = 220,
            ["list"] = list,
        };
    }
}
