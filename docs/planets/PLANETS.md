# Planetoids

A planetoid is a whole world kilometres across: ground all the way round, gravity towards its centre and a horizon
in every direction. The first one is the Dev map **Planetoid** (`Maps/Dev/Planetoid.json`, 10 km radius). The code is in
`Source/Planets/`; the "Planetoid" self-test section checks it (`Source/App/SelfTestPlanetoid.cs`).

This is step 1 of the plan (one planetoid you can walk on). Still to come: Sandbox on it (constructs still assume gravity
points down -Y), gravity play (islands and moonlets with their own pull), several planetoids, and travel between them.

## The shape: a cube-sphere

- Six faces of a cube (+X, -X, +Y, -Y, +Z, -Z), each a grid of `N` x `N` cells, pushed out onto the sphere. The grid
  is **equiangular** (`Planetoid.Warp`: tan of the face coordinate), so cells are nearly square everywhere (about
  1.92 m on the 10 km map, `N` = 8192).
- `N` is a power of two, so every grid coordinate is exact in floating point and a vertex on a face's edge is
  **bit for bit** the neighbouring face's (same direction, same height). "Planetoid" checks every seam.
- Each face's grid axes satisfy v x u = outward normal, the same handedness as the flat terrain's x and z, so the drawing
  reuses the flat terrain's index list and the collision its winding.
- A vertex's height is a function of its direction alone (`Planetoid.HeightAt`), worked out in doubles and rounded to
  1/1024 m, so any part of the world can be made on its own and every peer gets the same numbers.

## The map file

The top-level `"planetoid"` object (MapFile.cs calls `Planetoid.Parse`):

| Key | Default | Meaning |
| --- | --- | --- |
| `radius` | 10000 | Radius of the ground at height 0 (500 to 40000 m). |
| `cell` | 2 | About this many metres per cell; rounded so a face has a power of two of them. |
| `strength` | 11 | Gravity at the surface (m/s2). The Dev map uses 18, the game's usual. |
| `base` | 0 | Height before any feature. |
| `surface` | | Colours and slope rules, exactly as a flat terrain's `surface`. |
| `cavity` | | A hollow planetoid: its crust, glow and core ("Hollow planetoids" below). |
| `features` | | Applied in order (below). |

**Origin.** The centre is the World's origin (Karl, 2026-11-04), and the +Y pole (latitude 90) is at `(0, radius +
height, 0)`: that's where spawns and play start. A map file's own points (`teamSpawns`, `hills`, `flags`) are World
points, so they carry the radius in Y. With the origin in the middle, every spot on the ground is about a radius from
it, so float precision is the same all round. Under 16 km floats step in 1 mm; past it 2 mm, past 32 km 4 mm (Karl's 4x
worlds of 2026-11-19: Glacier is 32 km). Before, the pole was the origin, the far side was 20 km out, and a parked Buggy
there never slept. Now what moves in small steps keeps what floats can't hold of its place from step to step, in doubles:
construct bodies (`Construct.PosRest`, `ConstructPhysics.Place`), ragdolls (stepped relative to an anchor near the body
with their gathered shapes, `Ragdoll.ToLocal`/`ToWorld`) and thrown things (`Projectile.PosRest`). On a 32 km test copy of
the Dev map, blocks, plates, a buggy, ragdolls and grenades settle as they do at 10 km. Gibs and prop debris (short-lived)
and players (who move in steps far over a float's) still step in the World's floats. World saves record the centre (`Origin` section) and an older save is moved onto the new one as
it loads (docs/sandbox/WORLD-SAVES.md). The map gets point gravity
towards the centre unless it gives its own `"gravity"`; `halfX`/`halfZ` (up to 40000) set the top of the sky as on any
planet map. Surface ops (`SurfaceSpawn`, `SurfaceBlock`, `SurfaceMesh`...) place things on the planetoid's ground by
latitude and longitude.

Features (lat/lon in degrees: latitude 90 is the +Y pole, longitude 0 faces +Z and 90 faces +X):

| Feature | Keys | What it does |
| --- | --- | --- |
| `noise` | amplitude, scale, octaves = 4, persistence = 0.5, lacunarity = 2, seed = 1, ridged | 3D fBm value noise over the sphere (scale in metres): seamless everywhere. |
| `mountain` | lat, lon, radius, height, seed, ridges, erosion, warp | The flat terrain's eroded mountain, laid on the ground round its centre. |
| `flatten` | lat, lon, radius, height, edge = 20 | Flat at `height` within `radius`, blending back over `edge`. Pick a height near the natural ground there, or the edge is a cliff. |
| `crater` | lat, lon, radius, depth, rim = depth / 4 | A bowl with a raised rim out to twice the radius. |
| `rift` | lat, lon, length, width, depth, bearing = 0, floor = 0.3, wander = 0, seed = 1, steps, sharp = 0.8, fall, sides = 0, sideLength = length x 0.12 | A trench `length` long through its centre along `bearing` (0 north, 90 east): a flat floor `floor` of its width across, sides rising to the ground either side, ends that taper out, and a line that wanders up to `wander` metres. Canyons, glens, crevasses; a negative depth is a wall. With `fall` (m a km, 0 to 200) the floor is a level: the ground along its centre line less `depth`, kept as the running lowest from the end that digs the less, so it is flat across and only ever falls along its length (drops become falls for rivers); it lies deeper than `depth` where the ground rises. `steps` (m) cuts the walls into benches, a riser over the last `1 - sharp` of each but never under 10 m across (narrower risers alias into a sawtooth on the ground mesh), fading out at the rim. `sides` short side canyons (up to 12, `sideLength` long, half as wide, 0.55 of the depth) leave it at 45 to 75 degrees, hanging at its floor (`sideLength` at most half the length). Tangle's gorges (2026-12-01). |
| `terrace` | step, sharp = 0.8, and optionally lat, lon, radius, edge | Steps the height so far into flat treads `step` high with a riser over the last `1 - sharp` of each: mesas, benches, a layered crust. Everywhere, or within `radius` of a place, fading over `edge`. Put it after the big shapes and before the fine noise. |
| `ridge` | lat, lon, length, width, height, bearing = 0, peaks = 0.5, rough = 0.15, wander = 0, seed = 1 | A ridge `length` long along `bearing`: a crest `height` high with steep upper flanks and scree-like feet, falling to the ground over half its `width` either side. `peaks` lets the crest dip into passes (0 an even crest, 0.9 deep saddles: the way over), `rough` breaks its flanks (a share of the height), `wander` bends its line. Nunatak spurs, ice pressure ridges, hogbacks. |
| `crevasses` | lat, lon, radius, edge = radius x 0.3, bearing = 0, spacing = 70, length = 90, width = 8, depth = 25, share = 0.5, spread = 20, lip = 0.8, seed = 1 | A field of cracks round a place: the ground cut into cells (`spacing` across the bearing, about the crack's length along it), a `share` of them holding a crack with its own middle, size and turn (up to `spread` degrees). A crack is a slot with near-upright walls, `depth` deep, pinching out at its ends, with a low `lip` of snow along each side. Only the nine cells round a point are asked, so a field costs the same however big. The gaps between cracks are the routes through. |
| `karst` | lat, lon, radius, edge = radius x 0.3, spacing = 90, width = 28, height = 95, flat = 0.4, share = 0.5, seed = 1 | A field of tower karst: the ground cut into a lattice of `spacing` m cells (never less than a tower's widest reach), a `share` of them holding a tower anywhere in its cell, its radius `width` x 0.7 to 1.3 and its height `height` x 0.6 to 1.25. A tower has a gently domed top out to `flat` of its radius (plants grow there), steep walls fluted round its girth and a scree skirt; where neighbours crowd the higher wins. Ground like any other, so the walls are solid and dig. Only the nine cells round a point are asked. Tangle's karst (Neon's review, 2026-12-01). |
| `drifts` | lat, lon, radius, amplitude, edge = radius x 0.3, bearing = 0, scale = 6, stretch = 6, octaves = 2, seed = 1 | Ridged noise stretched along the wind's `bearing`: crests `scale` m apart across the wind, `stretch` times longer along it, about `amplitude` m from crest to trough. Small: sastrugi (Glacier lays half a metre on all its open snow, from a centre at the far pole). Big (amplitude 5 to 11, scale 40 to 60): a field of pressure ridges. |
| `escarpment` | lat, lon, radius, height, edge = height x 1.2, wall = height x 0.18 (at least 6), wander = 0.25, tilt = height x 0.06, rough = height x 0.03, talus = 0.22, open, bearing = 0, length, seed = 1 | A table mountain (tepui): high ground whose near-flat top is the ground just outside its foot (the median round it) plus `height`, tilted by `tilt` m across and roughened by `rough` m; a sheer wall `wall` m across, buttressed by noise along its line; a concave talus apron `edge` wide holding `talus` of the wall's height. Its outline wanders by `wander` of its radius. The wall is tallest over valleys, and hills taller than the top poke through it. With `open` it is a fault scarp: a wall `length` long along `bearing`, the high ground on its left `radius` deep before falling back over as far again (its top dropping `tilt` m from the rim), its ends fading over the radius. Tangle's tepuis and the Break (2026-12-01). |
| `hummocks` | lat, lon, radius, edge = radius x 0.3, spacing = 150, width = 55, height = 16, share = 0.6, stretch = 1, bearing = 0, seed = 1 | Soft knolls in a lattice of `spacing` m cells (never less than 1.75 widths), a `share` of them holding one, its radius `width` x 0.7 to 1.3 and height `height` x 0.5 to 1.2, a rounded bell (at most about 25 degrees). A `stretch` over 1 draws them out along `bearing` into drumlins, blunt at the end the bearing comes from. Only the nine cells round a point are asked. |
| `gullies` | lat, lon, radius, edge = radius x 0.3, inner = radius x 0.15, depth = 12, spacing = 90, stretch = 4, octaves = 3, seed = 1 | V cuts running out from a centre down a mountain's flanks (put it on the mountain's centre, after it): about `spacing` m apart halfway out and `stretch` times longer than that, up to `depth` deep; each octave adds finer, shallower ones between. None within `inner` (the summit), full by half as far again. |
| `outcrops` | lat, lon, radius, edge = radius x 0.3, spacing = 40, width = 6, height = 3, share = 0.5, stretch = 1.8, wall = 0.45, dip = 0.6, layer = 0, patch = 0.85, patchScale = 400, seed = 1 | Small broken rocks (Sean, 2026-12-01: "smaller detailed rock outcroppings") in a lattice of `spacing` m cells (never less than one rock's widest reach), each anywhere in its cell, a `share` of cells holding one, thinned by a slow `patch` field `patchScale` m across so they gather in rocky stretches. Each is a ragged slab of radius `width` x 0.6 to 1.4, drawn out up to `stretch` times along its own bearing, `height` x 0.5 to 1.35 high, tilted by `dip`: a steep face taking `wall` of its radius on one side, a longer back slope on the other, a top falling towards its back, an optional ledge every `layer` m, and a low scree skirt; its footprint and skirt are scree for `GroundMarks`. Keep `wall` x `width` over about 2 m: a face narrower than two ground cells saws into teeth on the 1.5 m grid (so do ledges under a cell high). |
| `field` | lat, lon, length, width, bearing = 0, square = 4, wander = 0.15, edge = 25, step = 0, sharp = 0.8, flat = 0, cut = 6, crop = 0, overgrown = 0, seed = 1 | A field or clearing (PlanetFields.cs): a superellipse `length` x `width` along `bearing` (`square` 2 an ellipse, more a rounded box) whose outline wanders by `wander`, fading out over `edge` m. Its ground is eased towards the median ground round it by `flat` (0 to 1), at most `cut` m either way, then stepped into paddy terraces `step` m high following the contours (risers over the last 1 - `sharp` of a step). `crop` names a field biome (BIOMES.md "Field biomes") whose soil and plants take over inside it; `overgrown` (0 to 1) gives patches about 28 m across back to the land round it. Put fields after the fine grain, so treads lie smooth. |
| `sea` | lat, lon, radius, depth, edge = radius x 0.4, coast = 0.35, water = false, rough = 2, seed = 1 | A sea's basin ("Seas" below): the ground drawn down to a bed `depth` under the water's level in its middle, a ragged coast (`coast` 0 round to 0.6 deeply bayed) and a shore `edge` wide. `water` fills it to the level with flat ground; without it, it is a dry sea bed with `rough` m of swells. The level is worked out from the ground round the rim. Put it after every noise (the fine grain too), so the water is flat. |
| `river` | lat, lon, width, path, toLat, toLon, steer = 14, bearing = 0, length = 20000, mouth = width x 2.5, depth = 1 + width x 0.08, drop = 2.5, bank = width x 1.5 + 10, fall = 0.5, wander = width x 1.5 + 8, meander = width x 14 + 120, bends = 0, bendLength = bends x 5, zigzag = 0, rough = 0.3, silt = 0.35, forest = 150, seed = 1 | A river ("Rivers" below) from its source at lat / lon: through the `path` points ([lat, lon] pairs), or traced down the ground along `bearing` (towards `toLat`, `toLon` if given) until it meets a lake's or a sea's water or runs `length` m. Its water is the ground along it less `drop`, kept as the running lowest, so it never climbs: rapids and falls where the ground drops, a cut gorge where it rises. Put rivers last, after the seas. |
| `cave` | lat, lon, bearing, radius = 2.6, chamber = 8, cover = 14, climb = 8, wander = radius x 2, seed = 1 | Not a height: a cave dug when a fresh world starts ("Caves" below). |

A `noise` may also take `lat`, `lon`, `radius` and `edge` (half the radius if not said): the noise is laid only round
that place and fades out over the edge (a dune sea, one side's broken ground).

Features placed by lat/lon work in their own local ground coordinates (azimuthal equidistant: true distance and bearing
from the centre), so a mountain looks the same wherever it is. `Planetoid.WorkOutBounds` gives the lowest and highest the
features can make the ground (from their own limits, never a sampling), which rays, the far plane and the drawing's
culling rely on. Features that are everywhere add up; features placed by lat / lon add up only where they can meet
(the worst group that all reach one another), so mountains spread round a world don't stack: the Planetoid's bound
fell from 5,651 m to 3,550 m (its ground tops out at 2,355 m). The features' numbers are read once
(`Planetoid.Placed`), not by name for every vertex.

## Seas

(Sean, 2026-11-24.) A `sea` feature is a basin kilometres across. Inside its coast the ground is drawn down towards a bed
under the sea's level, deepest in the middle; across the shore it eases back to the ground round it. The coast's line
is the distance from the centre warped by noise (bays and headlands). The level is the ground the earlier features make
along the rim, low in that ring (its tenth lowest share), less 1.5 m, so the water meets the shore almost all the way
round (`Planetoid.SeaLevel`, worked out once when the features are placed). Where the rim has a gap lower than the level
(a glen running out of it), the ground rises to the water over the shore's outer half, a bank, so there is no step and
no dry moat.

**Water is drawn ground.** A wet sea's water is flat ground at its level, walked and built on like any other:
there is no water simulation, swimming or buoyancy yet. It is coloured by `Planetoid.SeaTint` after the ground's own
colour (the planet's pages, dug ground and `--png`): the surface's `sea` in the shallows darkening to `seaDeep` with
the water's depth over the basin's bed, and `seaShore` (else `sand`) on a beach up to 4 m over the water. Plants don't grow on the water
(`Planetoid.IsWater`). A dry sea (no `water`) keeps a trace of the ground that was there plus its own swells, coloured
`seaBed` in pale salt pans and darker silt.

The ground's shader draws it as water (`PlanetRenderer` `WaterAt`): a page vertex on water carries `-1 - depth` in its
fourth channel (rockiness 0..1 on land), and the shore is drawn where that crosses half way along a triangle. Eight
sine waves (whole cycles per 64 m, so they never jump with the texture origin; deep-water speeds, faded with distance)
tilt the normal, the sky's gradient reflects by Fresnel, the sun glints, the shallows are lighter and foam laps at the
edge. No textures or extra geometry; reflections are the sky only (no ground, plants or ships). `--check-planetoid` prints each sea's level and the share of the world under water.

Two seas mustn't overlap (their levels differ: make_worlds.py places them apart). Seas are made in
`tools/planets/make_worlds.py` (`SEAS`, WORLDS.md "Seas").

## Rivers

(Tangle terrain wave 2, Sean 2026-12-01: full rivers and lakes.) A `river` is a course from a source (`PlanetoidRivers.cs`).
With `path` the course runs through the points given, the way that digs the less (as a level rift floor), and with a
`length` it is then traced on from its lower end. Without `path` it is traced from the source: every 40 m it steps to the
lowest of seven points in a fan 120 degrees wide ahead, a little against turning and against ground it passed before;
with a target (`toLat`, `toLon`) turning away from it costs `steer` m a 60 degrees, a quarter of that while the ground
still falls ahead and all of it where every way climbs or after a dozen steps without getting lower (a crater's bowl:
the course climbs out towards the target and the level cuts the outlet). A course starting on a lake's water leaves it
and never goes back in; it ends in the next lake or sea it meets (three steps into the water). The course is rounded,
swung into wide loops by `bends` m either way about `bendLength` m apart (default 5 x `bends`; Sean, 2026-12-01: "a
meandering, zigzaggy path"), bent into small meanders (`wander` m either way, `meander` m apart) and cut into 30 m
segments. The loops' spacing and size wander along the course and lean downstream; `zigzag` 0 to 1 sharpens them from
round bends to straight reaches between sharp turns. Each loop's size follows the ground along the course (its fall
averaged over a few hundred metres): full on the flat, under a third down a slope steeper than 1 in 6, so a river winds
across the lowland and runs nearly straight down a mountain, rather than trenching through every hill.

**The water's level** is the ground along the course (the features before the river) less `drop`, kept as the running
lowest from the source and falling at least `fall` m a km; on a lake's water it is the lake's level. A mouth in a sea
holds the level up to the sea's, so it never dips under it by a low coast. Where the ground falls fast the level falls
with it (rapids from 4%, falls from 35% over a segment; `--check-planetoid` counts both); where it rises the bed is cut
through it, a gorge. **The ground** across the channel (half its width: `width` at the source widening to `mouth`) is
the water's top, sloped along the course: water is drawn ground, as a sea's. The banks shelve out over `bank` m, wider
where the cut is deep (up to 2.5 times, so a deep cut opens into a V, not a slot), roughened by `rough` along their edge.

Each river's segments sit in bins over the cube's six faces (each in the cell of its middle on every face that sees it,
a cell at least twice the banks' reach); a height asks the 2 x 2 cells nearest it, so its cost doesn't grow with the
river's length (Tangle's eight rivers: no change to the 1.1 to 1.3 us a height `--check-planetoid` measures). A second
set of bins, wider by `forest`, serves the biomes.

**What reads them.** `IsWater` and `SeaTint` see a river's water (the colour: the sea's, deeper in the middle, muddied
by `silt`; its depth from the middle out to the edge for the shader), `OverSea` gives a calm river's banks to the plants
of a shore (mangroves, palm belts; not rapids or falls), `GroundMarks` wets the banks, and
`Planetoid.FeatureWetness` (a river's valley out to `forest` m, down near its level, and gorge floors) adds the biomes'
`featureWet` to their wetness: river forest and swamp follow the water.

**Flowing water.** The ground shader reads the water's slope from the ground's normal (a sea's is flat): where it tilts
and the water is a little deep, its waves are carried down the slope in two phases half a cycle apart and crossfaded,
faster the steeper; rapids froth in streaks along the flow and falls are white water. `--check-planetoid ... --png OUT
--zoom LAT,LON,KM` draws a place up close (600 x 600, north up) with the rivers, banks and white water.

**Spray and sound.** `Planetoid.WhiteWater` (PlanetoidWhiteWater.cs) lists where the rivers run white: each run of falls
segments (steeper than 0.35 m a m) as one spot at the foot of the last, with its top and its whole drop, and each rapids
segment (over 0.04) at its middle. `WaterSpray` (Source/Render/WaterSpray.cs), once a frame on each PC: a fall's foot
boils up spray (the `spray` particle kind) that drifts downstream, more and bigger the further it drops, with a veil of
mist down its face; rapids throw small puffs off the water, within 320 m of the eye and thinning from half of it. Two
looping sounds (Audio.Water.cs, made in SynthWater.cs) follow the camera: a fall's deep roar and the rapids' rush,
each as loud as the white water within 700 m (falling off with the square of the distance past 12 m), set on the side
it is on, on the mixer's Weather row. Nothing goes on the wire. `--check-planetoid` prints the spots and a view of the
tallest fall to try with `--window-shot --at ... --look-at ...`.

Tangle has a crater lake in the Crown's caldera and the crater at 15, 120, tarns on four peaks, pools at three gorges'
low ends, two lowland lakes (-40, 172 and 50, -35), thirteen rivers traced from the lakes, peaks and tepuis to the seas,
lakes and pools (three off tepui walls, as falls), winding on the flat, and three along the gorges' level floors to their
pools, with small bends inside the floor.

## Rock layers, wet ground and scree

Ground colour only (Tangle terrain variety, Sean 2026-12-01); no textures, no change to the ground's shape.

- **Strata.** The surface's `strata` (`{ "shades": [2 to 6 colours], "band": 9, "tilt": 40, "wobble": 3, "mix": 0.85 }`)
  draws rock in bands by height: `band` m thick on average (thick and thin), the band surfaces dipping up to `tilt` m
  over a kilometre or two and wobbling `wobble` m along a wall, each band's shade picked by a hash of its number and
  kept to the plain rock's brightness (so a biome's pale or dark rock stays pale or dark). `mix` is how far the bands
  replace the plain rock colour. The planet's ground shader works them out per pixel (`PlanetRenderer` `StrataRock`),
  so a sheer karst or tepui wall a few vertices tall still shows its layers, and a band under a pixel or two fades to
  the shades' mean far off; the dug tops and `--png` use the same rule on the CPU (`TerrainData.StrataRock`,
  `StrataWarp`: keep the two alike).
- **Wet ground and scree** come from the features (`Planetoid.GroundMarks`, PlanetoidMarks.cs): a sea's shore up to 12 m
  over its water and a gorge's floor (a `rift` deeper than 15 m) are wet, a karst tower's skirt and a gorge wall's foot
  hold scree; only on a world whose surface gives `wetDark` or `scree` (Tangle). `TerrainData.ColourOf` darkens wet ground by `wetDark` (0 to 0.6) with patches of `mud` on gentle wet ground,
  and lays speckled `scree` (else the rock's colour, a little lighter) on gentle ground there. A new feature that makes
  water or walls (rivers, tepuis) adds its marks in `GroundMarks`. `--check-planetoid` prints their cost a point and the
  share of the world they touch.

## Making a world

New worlds and overhauls are written by the game's C# planet generator (Sean, 2026-11-30): a world is a class under
`Source/Planets/Worlds/` built from `PlanetGen`'s helpers (`Noise`, `Mountain`, `Crater`, `Rift`, `Terrace`, `Sea`,
`Biome`, `Plant`, `Monolith`) in real metres, and `--gen-planet NAME|all [--check]` writes `Maps/Planetoids/NAME.json`
(`--check` compares only). The older worlds stay in `tools/planets/make_worlds.py` until they are overhauled.

`--check-planetoid FILE [--png OUT.png] [--at LAT,LON]...` loads a planetoid map and prints its bounds, the heights and
slopes a sampling of 259,200 points finds, how much is cliff, slope and low ground, the time a height takes, a digest
of the heights (the same on every machine: a change that shouldn't move old ground keeps it) and, in a star system,
where the sun stands overhead through a turn. `--at` tells whether a place is level (the ground within 40 m) and how
it sits in the country round it (the ground 300 m out); `--png` draws the whole world unrolled, coloured and shaded as
the game colours it. The story's worlds are in docs/planets/WORLDS.md.

**What the ground costs.** A height is worked out for every vertex of every tile (on worker threads, once, then cached),
so a feature's price is what a tile takes to make, never a frame's: `--check-planetoid` prints it. Glacier's rough
country (2026-11-13: 32 more features, 61 in all) took a height from 0.63 to 0.84 us on the cloud box (a 33 x 33 tile
from about 0.7 to 0.9 ms); digging and the dug meshes cost the same as before (`--bench-dig --map Glacier --at 70,30`).
A local feature costs one dot product where it doesn't reach; put the big ones where they belong rather than everywhere.
`--line LAT,LON,LAT,LON[,N]` prints the heights along a line between two places (a crevasse's walls, a ridge's pass).

## Caves

A height field has no roofs, so a cave is dug: a `"cave"` in the features list is a chamber under its `lat` and `lon`
(its top `cover` m under the ground there, `chamber` m across its middle, a few balls wide and squashed) and a tunnel
`radius` m round leaving it along `bearing`, climbing `climb` degrees and wandering up to `wander` m either side, until
it comes out of the ground: the mouth is found, so a cave put under a ridge's crest opens on whichever flank it heads
for. Where the tunnel has less than 6 m of ground over it the roof falls in (`TerrainEdits.MinRoof`), so the last
stretch is an open cut into the slope. A tunnel still in the ground after 320 m is sealed (dig to find it).

The scoops are the ground drill's own (`DigKind.Scoop`, `Source/Planets/PlanetCaves.cs`), dug by the server when a
**fresh** Sandbox world starts on the map (`Game.SandboxCaves`, before anything is placed), so they save, reach a
joiner and can be dug further like any dug ground; a saved world keeps its own ground log, so a world from before a
cave never gets it. Inside, a tunnel is dug ground's columns, its floor and roof sloping between them (TERRAIN-DIGGING.md "Every surface slopes") and its walls rounded in plan ("Rounded walls"). `--check-planetoid` lists
each cave: its chamber, tunnel length, scoops and mouth. Glacier's eight take 495 scoops, about 0.1 to 0.2 s at a
world's start on the cloud box.

## Collision

The planetoid isn't a heightfield over x and z, so it isn't `Map.Terrain`. `PhysicsWorld.Planet` answers for it in
every query, with `ShapeKind.Terrain` ids (footsteps and impacts treat it as dirt):

- **Triangles** (`Planetoid.Gather`): two per cell, split along the cell's (0,0)-(1,1) diagonal like the drawing, front
  faces out. The capsule mover (`SweptMover`, always used on point-gravity maps) and capsule/sphere casts get them through
  `PhysicsWorld.Gather`.
- **Rays** (`Planetoid.Raycast`): clip to the shell between the lowest and highest ground, march by half the height
  above the ground (the features' smooth height while more than 1 m up, so a long ray makes no cached tiles), then halve
  down onto the triangles. Within 3 mm of the triangles in the self-test.
- **Vertices** are cached in 32 x 32-cell tiles (17 KB, 1,024 kept, the least recently used dropped). A tile takes about
  1 ms (2 ms on a mountain); a player walking makes a few a second.
- Overlap checks (`OverlapBody`, `PointInside`, `OverlapBox`, `OverlapCapsule`) also refuse anything under the ground
  (`Planetoid.Altitude`), and `World.ClampToSky` puts a player back on top as a safety net.

## Loose things

What lies about falls towards the centre and lands on the ground anywhere on the planetoid ("Planetoid loose items",
`Source/App/SelfTestPlanetLoose.cs`, checks the pole, a face seam, a cube corner, the equator and a crater):

- **Loose construct bodies** (a part dropped from the hands or the backpack, a part cut free, a wreck): gravity per body
  from `GravityFrames.GravityAt` at its centre of mass, and their solid pieces meet the planetoid's triangles
  (`ConstructPhysics.PlanetGround`, the flat map's ground contacts with the planet's `Gather`; a big body asks leaf by
  leaf). A body is out of the world 30 m under the lowest ground (`ConstructWorld.FellOut`, `PhysicsWorld.Underworld`),
  never at Y -30: the far side of the planet is kilometres below Y 0. A part dropped or placed with a yaw stands upright in
  the frame where it lands (`ConstructBuild.PlaceNew`, `ConstructEdits.Drop`, `DropPack`).
- **Ragdolls** gather the ground's triangles with their shapes, and are broken only 500 m under the ground.
- **Grenades** bounce off the ground (their curved step's rays include the terrain layer).
- Gibs and prop debris already found their floor with a ray along "up".

## Drawing

`PlanetRenderer` (drawn from `TerrainRenderer.Draw` when the map has a planetoid) is the streamed terrain's CDLOD per
face: a quadtree per face (the top level is the whole face, 8 levels on the 10 km map), 65 x 65-texel pages made on a
worker thread, one instanced draw a frame, morphing between levels and skirts along "up".
A level's range falls from 2 node widths (`RangeScale`) to 1.6 (`FarRangeScale`) with distance, nodes and quarters below the
horizon (a ball just under the lowest ground, `BelowHorizon`) or facing away are skipped, near ground is drawn first, and the
masked program (dug ground) is used only while a dug page is in view. Far constructs have their own level of detail
(`ConstructRenderCull.cs`).

- A page stores each vertex's **position relative to the page's origin** (the node's centre on the sphere), so the
  shader adds the origin and nothing far away loses precision. Normals come from the 3D positions, colours from the flat
  terrain's surface rules with the slope measured against "up".
- Nodes wholly on the far side of the planet are skipped; nodes not yet made are bounded by nine directions at the
  lowest and highest ground plus the arc's sagitta.
- **Sky and light follow the local up.** `SkyRenderer` turns the sky's rays, sun and moon into the frame at the camera,
  and drops the sky's horizon to the planet's limb (`PlanetRenderer.HorizonDip`): from 700 m up the limb is 21 degrees
  below level. The ground shader corrects the ambient light (sky above "up", not world +Y) and colours its haze with the
  same local sky. The sun stays where the map puts it in the world, so the far side of the planet is in night.
- Far plane: to the horizon from the highest ground and on to ground as high behind it (`Map.PlanetoidFarPlane`, 20 km
  on the Dev map); fog runs from 300 m to 90% of it.

## Digging

Sandbox with Destruction on digs a planetoid the way it digs a flat map (docs/sandbox/TERRAIN-DIGGING.md): blasts leave
craters, the ground drill digs and fills, and the same `DigOp`s go over the wire (`Msg.TerrainDig`, unchanged).
`Source/Planets/PlanetEdits.cs` holds it, behind the same `IDigGround` interface as `TerrainEdits`, so the game's digging
code doesn't care which ground it has.

- **Radial columns.** A touched cell splits into 4 x 4 columns (0.48 m). The equiangular grid's lines are great circles,
  so every column wall is a plane through the centre and a column is a narrow cone along "up". Its spans are kept as
  altitudes above the radius, carved and filled with the flat map's span maths (`TerrainEdits.SubtractSpans/AddSpans`).
  Column directions are rounded to 2^-30 so every peer gets the same numbers.
- **Seams and corners.** Grid points on a face's edge are bit-identical between neighbouring faces, so cells meet
  without gaps; an op's footprint is worked out per face from its box's corners, and a side face looks its neighbour up
  across a seam (`Neighbour`) by direction. Craters across one, two and three faces come out round.
- **Collision.** `Altitude`, `GroundUnder` and `NormalUnder` read the spans; `Gather` gives touched cells' column faces
  instead of their triangles; every span's top and underside slopes (TERRAIN-DIGGING.md "Smooth tops" and "Every surface
  slopes", `PlanetEditsTops.cs`), across a face's seam too (`SeamCorners`), and walls round off in plan ("Rounded
  walls": nodes on a face's edge stay put, so seams stay exact).
  Near dug cells the raycast steps by the height over the ground as built (at least 25 cm), tests each step against the
  columns exactly (`SegmentHit`) and checks untouched cells against their triangles.
- **Drawing.** Level-0 pages with a dug cell get a mask (a texture array on unit 8) that drops those cells and their
  skirts; the columns' faces go into one small mesh per block of 8 x 8 cells (`DigBlocks`, `PlanetRendererDug.cs`),
  and only changed blocks are made again, for at most 2 ms a frame.
- `RestoreProps` clears the digging like a flat map's. "Planetoid digging" tests a crater at the pole, on a seam and at a
  cube corner (depth, roundness, 400 rays each against brute force, walks, fill and burying, a copy's digest, drawing,
  host + client + late joiner, the ground drill).

## Hollow planetoids

A planetoid can be hollow: a crust round a glowing cavity, reached by digging through. The Dev map **Geode**
(`Maps/Dev/Geode.json`) is one: 1.2 km radius, a crust 180 m thick (about 90 m under the Sinkhole, the deep crater at
latitude 78, longitude 35), a 1,020 m cavity and a glowing core 45 m across at the centre.

```json
"cavity": { "crust": 180, "glow": "#ff8a3a", "core": 45 }
```

A world may also set the heaviest ship that can land from space, `"landing": { "tonnes": 40, "why": "..." }`
(docs/planets/WORLDS.md "Landing limits").

`crust` (10 to 2000 m, at most 80% of the radius) is the thickness under the base height: the cavity's roof is the
sphere at `radius + base - crust`. `glow` colours the cavity's seams, haze and core; `core` is the core's radius (0: none;
it's a light, nothing touches it). A map is refused if its features can bring the ground within 8 m of the roof
(`WorkOutBounds` is the judge, so it is cautious) or the cavity has no room round its core.

- **Ground.** Everything below the roof is air (`Planetoid.Inner`, an altitude). `Altitude` in the cavity is the height
  over its wall, `GroundUnder` and `NormalUnder` give the wall and its normal (towards the centre). `Gather` hands out each
  untouched cell's two triangles on the roof as well, facing the centre, and rays go on past the lowest ground, so a ray
  down a shaft crosses the cavity and lands on its far wall.
- **Digging.** Bedrock is the roof: a column dug that far is open to the cavity (its lowest span stops at the roof, and
  nothing at or below the roof is solid: `PlanetEdits.SolidAt`). A dug cell's columns still solid down to the roof draw
  their underside there. `PlanetEdits.OpenToCavity` says whether anything has been dug through.
- **Gravity.** The map's point gravity carries the cavity's radius (`PointGravity.Inside`, `"inside"` in a map's point
  gravity): inside it the pull turns round, so things in the cavity are held to its wall and "up" points at the core.
  Players walk on the inside of the crust, upside down to the people on top. Under a hole dug right through the turn comes
  2.1 m inside the cavity instead (`Planetoid.TurnRadius`), and a fall in the cavity's air is braked (0.8 a second,
  `SweptMover.CavityDragBlend`): someone who drops down a shaft shoots into the cavity, comes back to rest just inside
  the hole's mouth, clear of its rim, and walks off onto the roof. Climbing back out needs a ladder, a ship or a jump pad.
  The camera's up eases round as it turns (`GravityFrames.SmoothUp`). Nothing falls out of a hollow planetoid
  (`PhysicsWorld.Underworld`).
- **Drawing** (`PlanetRendererCavity.cs`). The roof is an exact sphere, traced per pixel: a cube round it is drawn from
  inside and each pixel finds where its ray leaves the sphere (the near side is always in the crust or a hole), and the
  core in front of it, writing that depth. Dug cells are left out through a bit-per-cell texture (unit 4). Rock lit by
  the core with glowing seams, and a glowing haze with distance. It is drawn only from inside the cavity, or once a hole
  is open.

Not yet: loose bodies and vehicles get no cavity air brake (one dropped down a shaft keeps swinging through the hole),
other renderers (players, constructs) are lit by the sun inside the cavity, and the roof is a smooth sphere (no shapes
of its own). A hollow planetoid is at most 4 km in radius: the cavity's texture is N / 8 x N x 6 bytes (768 KB on Geode, 12 MB at
4 km).

## In a star system

The Dev system (`Systems/Dev.json`) names this map, so it is played as that system's Planetoid (docs/space/SPACE.md, "The
bubble"): the sun is the star's real direction for the space time, the planetoid turns once a day and leans 23.4
degrees, and the moonlet crosses the sky. The polar spawn is in midsummer at the start (the sun circles 23 degrees up);
walk south for day and night.

## Not yet


- Constructs (step 2): loose bodies fall and rest (above), but vehicles, wheels, suspension, thrusters, the physics gun,
  build ghosts and joints still assume Y is up. (Drill rigs do bore and draw ore on a planetoid: WORLDS.md "Ore".)
- Map boxes more than 500 m below Y 0 count as "parked" (switched off) in `PhysicsWorld`: harmless on the Dev map (its
  blocks are at the pole) but a trap for anything placed in the southern half. (Rockets leave a planetoid map below
  its ground or past its sky's edge.)
- Dug tops slope (smooth tops), but a tall rim's outline is still the column grid's staircase seen from above (flat maps
  cut those corners; planetoids don't yet), and bots don't see digging.
- Bots have no nav graph on a planetoid (they steer straight; zombies steer on fields round each player: docs/sandbox/WILDS.md); props, foliage, weather and buildings are flat-map things.
- Other renderers (boxes, props, players) still take their ambient light from world +Y, so far from the pole things
  lit only by the sky look a little off.
- The gravity frame's "north" has no direction at the two points the axis (-Z) passes through, on the equator.
