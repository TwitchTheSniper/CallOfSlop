# Biomes and plants on planetoids

A planetoid can have **biomes** (Sean, 2026-11-22: "biomes where they fit, such as the Earth-type planet"): regions with
their own ground colours and their own plants. Caledon has six; the barren worlds (Cinder, Glacier, Crumb) have one
"rubble" biome that grows only loose boulders, scree and monoliths (pillars, arches, needles and tors). A world without a `"biomes"` object is drawn as before.

The code: `Source/Planets/PlanetBiomes.cs` (the climate and the map file), `Source/Planets/PlanetFlora.cs` (where each plant
stands, and the trunks constructs hit) and `Source/Render/FoliageRendererPlanet.cs` (the drawing). The worlds' biomes are
written by `tools/planets/make_worlds.py` (`CALEDON_BIOMES`, `barren`), Tangle's by the C# generator (`Source/Planets/Worlds/TangleWorld.cs`).

## The climate

Two smooth fields over the sphere, both functions of the direction and the features' height alone (so every peer and
every thread gets the same answer, and nothing is stored or sent):

- **Temperature** (degrees): `tempEquator` at the equator to `tempPole` at the poles (by the square of the sine of the
  latitude), less `lapse` degrees per km of height above 0, broken by `tempNoise` degrees of noise `tempScale` m across.
- **Wetness** (about 0 to 1): seamless noise `wetScale` m across, plus up to `wetLowAdd` in ground lower than `wetLow`
  (fading over `wetLowEdge` m): hollows and glen floors are wetter; and `featureWet` (0 if not said) times the
  features' own wetness, 0 to 1 near rivers (out to each river's `forest` m, near its level) and on gorge floors
  (PLANETS.md "Rivers"): river forest and swamp follow the water.

Each biome names its `temp`, `wet` and `height` ranges and the steepest `slope` it covers; outside a range it fades over
`tempSoft` (2 degrees), `wetSoft` (0.06) and `heightSoft` (40 m). Where several hold they share the ground by weight: the
ground colour blends and the plants mix. Where none holds the world's own surface shows, with no plants.

## The map file

```json
"planetoid": { "biomes": {
  "seed": 4, "tempPole": 7, "tempEquator": 17, "lapse": 6.5, "wetScale": 2200, "wetLow": -60, "wetLowAdd": 0.3,
  "clearFlats": true,
  "list": [
    { "name": "pinewood", "temp": [5, 10.5], "wet": [0.35, 0.85], "height": [-600, 820], "slope": 30,
      "grass": "#3a4c2c", "dirt": "#4d3f30",
      "plants": [ { "type": "scotspine", "density": 0.012, "size": [12, 20], "color": "#2f4a2a", "bark": "#8a5a3c",
                    "patch": 0.45, "patchScale": 140 } ] }
  ] } }
```

- A biome's `grass`, `dirt` and `rock` replace the world's colours there (the surface's slope rules, sand, snow line and ice
  patches still apply).
- A plant: `type`, `density` (per square metre at High foliage), `size` (trees: height in metres; others: a scale),
  `color`, `bark` (trees), `jitter` (each plant's colour strays this much), `patch` and `patchScale` (0 even; 1 in clumps
  that wide with bare ground between), `slope` (the steepest ground it grows on), `height` ([low, high] metres: it thins
  out over `heightSoft` outside them), `stand` (0 to 1, below) and `skew` (1: sizes even over the range; 2.5: small
  ones common, big ones rare, as the boulders are).
- `cliffFoot` (0 to 30): up to 1 + cliffFoot times as thick at the foot of steep ground (talus under cliffs, gorge walls
  and towers). `PlanetFlora.CliffFoot` asks four heights 16 m off and takes the steepest climb: from about 31 degrees,
  full at 52. Only asked at a point that could take the plant there, so list such plants last in their layer.
- `shore` (metres): grows only within the reach of a wet sea and at most this far above its water (mangroves, palm
  belts). `shallows` (metres): it may also stand on a sea's water up to this deep (mangroves); water counts as flat.
- **Stands** (Sean, 2026-11-23: "groups of one type of tree together"): each kind of plant has its own stand field over
  the land, `standScale` m across (default 260; Caledon 240). Where a kind's field is the highest of the kinds with a
  `stand` that could grow there, it is up to 1 + `stand` times as thick; where another kind leads, down to 1 - `stand`.
  The field is the kind's, not the biome's, so where two forest biomes overlap they meet in stands, not an even mix.
- `clumps` (0 to 1, default 0.75) and `clumpScale` (m, default 90): every plant's density swells and thins together over
  the land (Sean, 2026-11-22), from open glades and clearings to thickets about twice as thick, so cover isn't even. Caledon
  uses 0.9 and 80 m. A plant's own `patch` clumps it on top of that.
- `clearFlats` (on by default) keeps the world's `flatten` places bare: the landing ground and the kept sites.
- **Field biomes** (fields and clearings, 2026-12-01): a biome with `"field": N` (1 to 32) has no climate; it holds the
  ground only inside the `field` features whose `crop` is N (PLANETS.md "field"), taking their share there while the
  climate biomes give way, so its `grass` and `dirt` are the field's soil and its plants its crop and weeds. A plant in a
  field biome may be planted in rows: `rows` (metres between rows, along the field's bearing) and `rowSpacing` (metres
  between plants in a row; default the same). One plant stands at each slot, and `density` is then the share of slots
  planted (0 to 1). Rows are at least 1.6 sample points apart in their layer (1.44 m ground cover, 2.88 m brush, 7.2 m
  trees): each slot belongs to one sample point's cell, which plants it (`PlanetFlora.RowSlot`). Tea hedges and maize
  turn along their row; other kinds keep a random turn. Only a field biome plants in rows.
- At most 16 biomes, 16 plants each; a plant's density is capped by its layer (below). Bad values are refused with the reason.

## The plants

| Layer | Plants | A sample point every | Drawn within (Low / Medium / High) |
| --- | --- | --- | --- |
| Ground cover | grass, heather, scree, flowers | 0.9 m | grass 22 / 38 / 60 m, heather and scree 45 / 70 / 110 m |
| Brush | shrub (fern), bracken, reed, bush, giantfern | 1.8 m | 45 to 150 m |
| Trees and rocks | tree (oak-like), birch, pine, spruce, scotspine, palm, emergent, acacia, understory, treefern, mangrove, snag, bamboo, boulder, termitemound | 4.5 m | trees 280 / 400 / 600 m (far trees beyond), bamboo 0.8 of that, boulders and termite mounds 0.6 |
| Monoliths | pillar, arch, needle, tor | 40 m | 1500 / 2200 / 3000 m, and at Off as at Low |

Each layer has a lattice of sample points on the six faces' grids, each jittered by its own hash. A point takes a plant from
the biomes under it, each plant's chance its density times its biome's weight, the land's swell (`clumps`) and its own
patch noise, or nothing. A point
whose ground is dug grows nothing (the cells round it are made again within 2 s of the dig).

**Far trees** (Sean, 2026-11-23: "so they don't pop in"): from where the near trees thin out (0.78 of their reach) to
1.2 / 1.8 / 2.5 km, one tree-layer point in nine is drawn as a wide cheap lump (`FarBroadleaf`, a coarse leaf mass three
canopies wide; `FarConifer`, a six-sided cone), standing for it and its neighbours. They are the same trees the near cells
grow at those points, in their colours, made in cells four tree cells across.

Trees are drawn as a canopy and a thin **stem** (`FoliageType.Stem`, in the tree's bark colour). Beyond the trees' reach a
forest is its biome's darker ground colour.

Tree sizes are heights up to 60 m (the giants), a monolith's size a scale up to 2.5 (at 1: a pillar 23 m tall, a needle
24 m, an arch 20 m across and 16 m high, a tor 9 m). Monoliths don't swell with `clumps`; give them a wide `patch` so
they gather in rock country.

## Caledon's forests

Sean (2026-11-23): "pine trees don't spawn in lowlands, deciduous trees don't spawn on mountains". The glen woods (oak,
birch) hold the ground below 450 m, the oaks below 330 m and the birches to 650 m; the pinewood (Scots pine, spruce,
small pine) holds 200 to 1100 m, its pines from 220 m. Between 200 and 450 m the two meet in stands. Rare
giants gather in groves: oaks of 30 to 48 m on the glen floors (under 220 m), spruces of 36 to 56 m in the pinewood.
Rocks: the heather is drawn as sprays of woody sprigs (the old solid cushions read as rocks), half as thick; boulders are
fewer and mostly small; the moors and fells and the meadows hold monoliths.

## Tangle's jungle

Karl (2026-11-29): a jungle world, Tangle, 22 to 31 degrees from pole to equator. Overhauled 2026-11-30 after the second
opinion on its look (Sean; Neon's direction, `/mnt/project-files/second-opinion/6-tangle-look`), now written by the C#
generator (`Source/Planets/Worlds/TangleWorld.cs`): sunlit and humid rather than grey-green (clear preset, sun 1.35,
ambient 0.65, haze 0.55, cloud base 2.3 km above the 1.7 km peaks, `rain.haze` 0.28 so calm days see about 4 km), more
relief (broad noise 230 m) so the tiers show, rock on slopes from 32 degrees (`rockSlope` 36), teal seas with sand rims,
narrower winding gorges, a peak and a gorge in sight of the pole start, whose landing ground sits level with the jungle
round it (-45 m). Seven biomes, shares by `--check-planetoid`: lowland jungle 44% (emergents 44-60 m, crowns clear over a 15-22 m
canopy, gold flowering crowns, palms, ferns), highland jungle 17% (130-400 m: umbrella crowns, red flowering crowns),
karst towers 11% (120-900 m in a band of wetness 0.42-0.68: palms and trees on the slopes; the towers themselves are
eight `karst` terrain fields, 50-130 m tall with planted tops, not monoliths), savanna 10%, flowering slope 9% (magenta heather),
coastal swamp 6% and cloud forest 2% (above 280 m; only the peaks rise that high).
**Palm** (a `FoliageType` of its own, 2026-11-29) is a bare stem to 0.92 of its height with ten arching fronds. A
planet's trees swap to their far mesh at 80 / 130 / 200 m (Low, Medium, High; `PlanetTreeLod`), further out than a flat
map's. On a planet each plant swaps mesh whole at its own distance within the LOD band, and its distance fade dithers
over 4% of the fade range (15% on flat maps), so far crowns don't show the screen-door pattern.

**Faceted crowns and the jungle kinds** (Tangle redesign, 2026-12-01; meshes in `Source/Render/FoliageMeshes.cs`). Crowns
are low-poly clusters with a flat normal per face (`FlatBlob`, `FlatPad`), not smooth balls; broadleaves fork into
limbs and stems flare into four root fins. Each leaf cluster carries a tint (a ninth vertex float, read by
`FoliageRenderer.Tinted`): green crowns get several shades, and a warm (flowering) colour blooms only on clusters under
0.55, the rest leaf green, so a gold or red crown is blossom among leaves. Wood (limbs) tints towards bark brown.
New kinds: **emergent** (a jungle giant, 30-48 m: stem to 0.72, six tiered umbrella pads), **acacia** (flat-topped
umbrella on leaning limbs, stem to 0.6), **understory** (a 5-10 m pagoda tree with three tiers of pads, stem to 0.44: the
mid-height layer under the canopy), **giantfern** (brush layer, a fan of eight creased fronds about 2 m across at scale 1).

**More kinds** (Tangle terrain variety, 2026-12-01). Trees (solid trunks): **treefern** (4-8 m, a slim stem to 0.88
under a wide crown of long creased fronds and a skirt of dead brown ones), **mangrove** (5-10 m, a low broad crown over a
cage of stilt roots, stem to 0.52; with `shore` and `shallows` it lines the seas and stands in the shallows), **snag** (a
dead tree, 6-14 m: bare grey stem broken off at the top and bare limbs in the plant's own colour; no far lump). Not solid:
**bamboo** (a grove clump 7-13 m tall, its scale its height: jointed culms arching out with drooping leaf sprays; culms
lighter than the leaves), **termitemound** (a knobbly earth spire 1.5-4 m tall with turrets), **flowers** (ground cover:
a carpet of leaves and star heads; give it a warm colour, as a flowering crown, so the leaves turn green and the heads
keep it). Tangle also has talus boulders (`cliffFoot`) and mossy tor and pillar erratics on gentle ground.

**Crops** (fields, 2026-12-01; looks only, no farming): **rice** (ground cover: a knee-high clump of upright blades and
nodding heads), **teabush** (brush: a 2.6 m length of clipped hedge, 1 m wide and high, laid along its row), **maize**
(brush: a 2.4 m length of a maize row, four 2.2 m stalks with strap leaves and tassels, laid along its row) and
**banana** (trees layer, not solid: its scale is its height, a soft stem to 0.55 under a crown of big creased paddle
leaves). Tangle's six field biomes are rice paddies, a banana plantation, a tea garden under acacia shade trees, a maize
field, a glade (grass, flowers, ferns and saplings) and an oil palm grove; each keeps a few saplings, and the fields'
overgrown patches give ground back to the jungle round them.

## Monoliths

Big standing rocks, a few to a square kilometre in rock country: `FoliageType.Pillar`, `Arch`, `Needle`, `Tor`, made of
the blocks in `PlanetFlora.MonolithBoxes` (the drawn mesh and the solid boxes come from the same table, so what you see
is what you hit). They are **solid to everything**: people (PhysicsWorld's gather, with the terrain), shots and rays
(`PlanetFlora.RayRocks`) and constructs (the construct contacts, beside the trunks), as `ShapeKind.Rock` boxes. They
stand whatever is dug round them. Each question asks the few monolith points round it through a small per-thread cache.
`--check-planetoid` names one near the place it reports and checks a ray down meets its top.

## Solid trunks

Trees are **solid to everything** (Karl, 2026-11-30, for Tangle's zombies; before, Sean's 2026-11-22 rule had them solid
to constructs only): people and zombies (the movers' gather under `QueryLayers.Trunks`), shots and sight
(`PlanetFlora.RayTrunks`, which skips a trunk's top, under its crown, so a ray down for the ground or a spawn never lands
on one), bodies and points inside the world (`ObbInTrunk`, so nothing spawns in a trunk) and constructs (the construct
contacts ask `PlanetFlora.GatherTrunks` themselves, with the clearings round anchored bases). Underbrush never collides.
Each trunk is a box standing along "up", as tall as its stem and as thick as its middle. Only the tree layer's points
round the box are asked, through a direct-mapped cache per thread (16,384 points, cleared when the ground is dug), so a
vehicle or a walker in a forest costs a few lookups a tick; a group more than about 90 m across meets no trees (a
`[flora]` line says so once). Navigation leaves trunks out: zombies steer round them on fields of their own
(docs/sandbox/WILDS.md). A box over a cube face's edge sees only one face's trees. Plants on dug ground: the
simulation asks the dug ground itself; the drawing's workers don't read it (it changes on the main thread), and a cell's
plants on dug ground are folded away as it uploads.

**Heavy bodies fell trees** (Sean, 2026-12-03). A free body of at least 20 t (`ConstructPhysics.FellMass`) whose point
meets a trunk moving towards its axis at 0.25 m/s or more (`FellSpeed`) fells it: that tick's contacts with the trunk are
dropped, and after the physics the server digs a 0.7 m crater at the trunk's foot (`ConstructWorld.StepFells`,
`ConstructFelling.cs`), the stump torn out. Nothing grows on dug ground, so the tree is gone for every query and the
drawing, saved with the world's ground and sent to clients as any dig is (no message of its own). A lighter vehicle, and a
heavy one resting against a trunk, still stops at it. Where the ground takes no dig (a world with digging off) nothing is
felled; a foot whose dig changed nothing is remembered and stays solid (a `[fell] REFUSED` line). A felled tree gives no
timber yet, and simply vanishes (no fall).

## Dug ground

Dug, filled and smoothed ground on a world with biomes takes the biomes' colours (Sean, 2026-11-23): the undug tops of a
dug cell are coloured as the planet's drawing colours its ground there, and its dug faces shade towards the biomes' dirt
and rock there (`PlanetEdits.GroundColour`, `Shade`). A dirt fill is the biomes' dirt. (Ore deposits' tint isn't applied
to dug cells.)

## Bases clear the plants

Sean (2026-11-23): "trees removed and foliage removed when a foundation is placed, or an object is anchored, so trees
don't pop through buildings". Every anchored construct on a planet (a working foundation, or pinned) clears the plants
whose foot stands in its box (`PlanetClearings.cs`): trees within 3 m of it sideways (their canopies), other plants within
0.5 m, from 3 m under its bottom to its top. Each game keeps its own clearings from its own constructs (a joined client's
from what it was sent), remade at most twice a second; the drawing builds the cells round a clearing that came or went
again, and the construct contacts skip trunks inside one. Monoliths don't give way (a part can't be placed in one).
Unanchoring or removing the base brings the plants back.

Sean (2026-11-30): "ship interiors shouldn't display foliage". A landed ship clears the same way while it stands still:
any loose body at least `PlanetClearings.ShipSize` (8 m) on its longest side, not carried or riding another's frame,
slower than 0.3 m/s; it keeps its clearing until it moves faster than 1.5 m/s (so a settling ship doesn't fold and unfold
the cells round it), and the plants come back when it lifts off. This is the one place that decides where no plant may
stand: a new foliage renderer reads `PlanetClearings.Boxes` (or `AnyCovers`) for the plants it places.

## What it costs

- **Making cells** (worker threads, at most two at once, the nearest first): `--check-planetoid` prints the time a cell
  of each layer takes and what a cell at the pole holds. About 1 to 7 ms a cell on the cloud box.
- **Drawing**: one instanced draw per plant type, mesh (near or far) and visible cell; nothing is uploaded except finished
  cells (at most three a frame), nothing is allocated per frame. The `[foliage] planet` line in the log every 5 s gives the
  cells, plants, draws and CPU time.
- Foliage quality Off draws none and frees the cells.

## Trying it

`--check-planetoid FILE [--at LAT,LON]` prints each biome's share of the ground, the cells' cost, and at each `--at` place
its temperature, wetness and biomes; `--png` colours the picture with the biomes' ground. In a window:
`--window-shot OUT.png --map Caledon --calm --do "view geo 45,60 | 40,12,30; wait 300"`.

## Not yet

- Trees aren't felled for wood on planets (the flat maps' forests, ResourceField.cs, are a resource).
- Bullets and tools don't hit trunks; only constructs do.
- Mille (hollow) and Slopolis have no biomes; Redrock and the Dev worlds neither.
- Monoliths cast no shadows (foliage isn't in the shadow pass), and dug ground round one leaves it standing.
