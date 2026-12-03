# Terrain digging (decision 16)

Blasts leave craters in the ground, drill rigs dig a collar, and the ground drill digs the ground into carried dirt, stone
and sand and puts it back ([Sculpting](#sculpting)), all in Sandbox and networked.

## The idea: layered stacks over the heightfield

The approach comes from Peytavie et al., "Arches: a Framework for Modeling Complex Terrains" (2009), building on Benes and
Forsbach (2001). Untouched ground stays the map's heightfield (with its holes and caves) and costs nothing. The first dig
in a terrain cell turns that cell into columns about 0.5 m wide (`TerrainEdits.Sub` per cell side). Each column is a short
list of solid spans (bottom, top), read off the heightfield at the column's middle. The lowest span reaches down for
ever, and bedrock is 24 m under the map's lowest ground (on every Frostreach world far under the deepest ore: see "Bores"). A dig takes an interval out of every column it covers. Craters,
overhangs, tunnels and caves above caves are all just spans.

- **Queries.** `TerrainData.Sample`, `GroundBelow`, `CeilingAbove`, `SolidAt`, `NormalBelow` and the ray cast answer
  from a dug column first. `HeightfieldCollision.HasVoids` is true once anything is dug, so movement, grenades and
  ragdolls take their cave-aware paths. A column's highest top slopes (see "Smooth tops"): height, normal, solidity and
  ray hits all read that slope, and so do every lower top and underside (see "Every surface slopes"). Between columns
  whose ends don't meet there is still a wall, rounded in plan (see "Rounded walls").
- **Drawing.** Only the faces where solid meets air are drawn (`TerrainEdits.CellFaces`). Where a dug column meets
  untouched ground, its wall follows that ground's sloping surface so the seam is closed. The terrain renderer turns dug
  cells into degenerate triangles in place (a chunk's index range never changes length). The faces go into one small
  mesh per drawing block of 8 x 8 cells (`DigBlocks`, `TerrainRendererDug.cs`); see "What it costs".
- **Rounded walls.** Walls don't stand on the column grid: each column corner (node) moves in plan so a staircase
  outline reads as a curve, and drawing, collision and queries all follow it (see "Rounded walls").
- **Physics bodies.** `PhysicsWorld.AddTerrain` gives a dug cell's faces as two-sided triangles.
- **Added ground.** A fill adds an interval to its columns (`TerrainEdits.Add`, on undug cells too: the cell turns into
  columns first). Filled ground can stand over the map's highest sample, so anything asking "can this reach the ground?"
  asks `TerrainData.HighestGround`, not `MaxHeight`.
- **Not yet.** Bot nav graphs, foliage, baked decals and baked lighting still see the map as built. A tree on dug ground
  stays where it was, floating over a hole or sunk in a heap, and can still be felled.

## Smooth tops

The ground is still columns of spans; only the open top of each column's highest span stops being a level square
(`GroundTops.cs`, `TerrainEditsTops.cs`, `PlanetEditsTops.cs`). Nothing is stored, sent or saved for it: tops are worked
out from the spans, the same on every peer.

- **Corner heights.** At every corner where four columns meet, each dug column's top gets a height: the ground as built
  at the corner plus a weighted mean of how far the columns there have been dug or filled (top now less top as built).
  Columns side by side always share the height, however far apart their changes: a hole's side is a slope all the way
  down, steep where the hole is deep. (Walls were kept past 2 m, then 8 m, and every deep hole's sides drew as bars.)
  Only columns whose
  top spans stand side by side count (not a ledge over another's floor). Untouched ground at the corner pulls the top
  to its own surface, so a dug cell meets the map's ground with no wall and ground nobody changed is exactly the map's.
- **A column's top** is two triangles between its four corners where its middle lies on their diagonal (ground as
  built, a level pad, an even slope), else a fan of four round its middle. The middle is the span's top, held within
  25 cm of the mean of its corners (`GroundTops.Middle`): the ground is where the spans say at a column's middle, so a
  drill's hole is as deep and a heap as big as before, but one column left standing in a crater (or bored down alone)
  is a low bump and not a spike, and a column on a steep side is a plain ramp and not a tooth.
- **A dug border makes its neighbours dug cells.** When a dig takes ground from a column on its cell's border, the
  cells beside it become dug cells too, still the ground as built (`TouchBeside`). The hole's side then runs out across
  the border as a slope; held to the untouched cell's edge it drew every hole's outline in 2 m squares.
- **Walls** between columns are drawn from the two tops' edges, whatever is left between them.
- **Filled ground stays walkable.** Where a fill's step was one a player could walk up (0.55 m), its top slopes at
  most 40 degrees and the rest is a riser of at most 13 cm (`GroundTops.Ease`). Dug slopes are left unbroken, so a
  bowl's side reads as one surface; a side too steep to walk slides a player, as steep terrain does.
- **Shading.** Corners that share a height share a normal and a colour (grass blends into dirt), so a bowl shades
  round. A cut shallower than 0.6 m fades from the surface's own colour (`TerrainEdits.ShadeFade`), so a hole's edge
  has no hard line round it. Dug ground draws with the dirt texture for its rock layer too: the map's rock layer has
  slab lines, which ran across every crater. Colours are kept per dug cell and collision never asks for them.
- **Dug ground is the world's colour** (`TerrainEdits.DugShade`, used by planetoids too). Each column remembers the
  ground's own colour there as built (grass, snow, sand: whatever its top drew), and a dug face starts from it with a
  fifth of the world's dirt colour, turning towards its rock (`DugRock` 0.4) and darker by `DugDeep` (4 m) down. So a
  snowy world digs white to blue-grey and a green one green to grey-green, not the map's dirt and rock alone. Fills
  still draw as what they were made of.
- **Kept per dug cell** (five floats a column plus the as-built corners), made on first use and forgotten when the cell
  or one next to it changes (`Bump`). The arrays grow with the columns, so a query never allocates.
- **Level still:** floating islands' columns.

## Every surface slopes

The joined skin's first stage (2026-12-02, `GroundSkin.cs`): every span end, each top and each underside of each span,
has corner heights shared with the columns beside it, the way the highest top has (above). A ledge, a cave's floor and
a tunnel's roof slope across columns as one surface instead of standing as level squares. Nothing is stored, sent or
saved for it; it is worked out from the spans when a cell's tops are made, the same on every peer.

- **Which ends meet.** At a corner, an end meets an end of the same kind (top with top, underside with underside) in a
  column beside it when their spans overlap in height and so does the air beside them: nothing solid in either column
  lies between the two (`GroundSkin.Match`). It takes the mean of the ends it meets; a lower top that meets another
  column's open (highest) top takes that top's height, so a tunnel's floor runs out into the pit it opens on. The
  highest top keeps its own rules (above: the ground as built, untouched ground pinning it). A cave's roof or floor
  that runs out to untouched ground ends at a wall there.
- **Order.** A column's ends stay in order at every corner (`GroundSkin.Order`): a span at least `MinSpan` thick (a
  thin span's underside and top go to their mean less and plus half of it), and a tunnel's floor and roof may meet at
  a corner but never cross. A lower end's middle is the span's own end, held within `MiddleSlack` of its corners'
  mean, so volumes and depths stay as dug.
- **Walls.** On the edge between two columns the wall is what one column's solid leaves uncovered by the other's,
  measured from both columns' corners at the edge's two ends (`GroundSkin.Walls`): where lines cross the edge is cut,
  so every piece lies between two straight lines, and where two ends share both corners there is no wall. Against
  untouched ground it is solid up to the ground as built, and the dug column draws the faces both ways.
- **Queries.** `TerrainData.GroundBelow`, `CeilingAbove`, `SolidAt`, `NormalBelow` and the ray read the sloped ends
  (`TerrainEdits.TrySkin`; on a planetoid `PlanetEdits.TrySkin`, `Altitude`, `GroundUnder`, `NormalUnder`,
  `SegmentHit`, `HitNormal`), so feet on a cave's floor rest on what is drawn. A column's lower ends' corners are kept
  per column (`_lower`, five floats an end), made room for when its spans change, so a query never allocates.
- **The classic mover** judges a roof over a move where the body would stand on the ground under it, so a jump under a
  roof onto a rising floor doesn't land the head in the roof.
- **Shading.** Ends that meet at a corner share a shading normal there (`EndVertex`); undersides take the dug and ore
  shades as before.
- **Level still:** floating islands' ends.

## Rounded walls

The joined skin's second stage (2026-12-02, `GroundSkin.Node`), on flat maps and planetoids alike, in place of the
old drawing-only smoothed rims (`TerrainEditsSmooth.cs`, removed): where four dug columns meet (a node), the node moves
in plan, and every face that touches it moves with it. Nothing is stored, sent or saved for it; it is worked out with a
cell's tops, from the corner heights of the four columns' ends at the node.

- **Marching squares by height.** Between each two heights there, if one column is solid the node moves a quarter
  column towards it each way (the corner is cut); if three are, towards the open one (the corner is filled); two, none
  or all four leave it. The moves of every height with a wall at the node are averaged by how tall each is, and a node
  whose walls are lower than `MinSmoothStep` (1 m) moves in proportion, so a small step barely bends and a round well
  reads as round.
- **Seams stay exact.** A node with an untouched column, the terrain's edge or, on a planetoid, a face's edge never
  moves, so dug ground still meets the heightfield, the next face and the far view along the same lines.
- **One stretch for everything.** A column's faces are stretched bilinearly over its four nodes' moves (`NodeMove` in
  `TerrainEdits.CellFaces`; on a planetoid the cell's corner directions are moved), so faces two columns share move
  alike from either and nothing opens. Walls face along their moved line. Queries find the column whose stretched
  square holds the point and where in it, by Newton's method on the stretch (`GroundSkin.Unstretch`, in `ColumnAt`),
  so collision, rays, heights and normals read the ground as drawn. "Terrain digging" checks every face against
  `DrawnSolid` (the same answer the queries give).
- **Kept per dug cell:** two floats a node (`_nodes`) and whether any moves (`_cellMoves`), made with its tops.
- **Window tool:** `well R DEPTH [TARGET]` digs a well of scoops (steep sides) to look at.
- **Cost** (`--bench-dig`, the cloud box, against main before it): a block's mesh on the Planetoid the same (0.18 ms),
  on Streamed Terrain half (0.23 ms against 0.44: the rim path is gone); a height query 1.6-2x (50 to 80-99 ns) and the
  ray down onto the site 1.7-2x (2.2 to 3.7-4.4 us) on Streamed Terrain, the same on the Planetoid.

## What it costs

`--bench-dig [--map NAME] [--at LAT,LON]` (a planetoid: dig there, not by the first spawn) digs a work site with the drill's own ops on the Planetoid and on Streamed Terrain and
prints what each op, a mesh rebuild, a collision gather, a height query and a ray cost (lines `[dig bench]` in
`callofslop.log`; run it with `DOTNET_TieredCompilation=0`, and twice, because the cloud box is noisy). Measured
2026-11-10 against the code before smooth tops:

| | Planetoid before | after | Streamed Terrain before | after |
| --- | --- | --- | --- | --- |
| Mesh made again after a change | 1.9 ms a chunk (worst 4.4) | 0.26 ms a block (worst 0.5) | 4.6 ms (worst 8) | 0.5 ms (worst 1.4) |
| Collision gather, a player's box | 43 us | 29 us | 11.5 us | 7.8 us |
| Collision gather, a vehicle's box | 140 us | 90 us | 73 us | 50 us |
| Ray down onto the site | 104 us | 35-40 us | 4.3 us | 7 us |
| Height under a point | 128 ns | 146 ns | 28 ns | 50 ns |
| A drill's scoop (the op itself) | 3.6 us | 3.6 us | 1.5 us | 1.6 us |
| A 30 m crater | 3.2 ms | 3.2 ms | 0.51 ms | 0.57 ms |

- **Drawing blocks.** A change used to make its whole 32 x 32-cell chunk's mesh again, at most three chunks a frame:
  a scoop on a worked site cost the whole site. Now the faces are kept in blocks of 8 x 8 cells (`DigBlocks`), only
  the blocks a change touched are made again, and a frame spends at most 2 ms on it (`PlanetRenderer.DugRebuildMs`,
  always at least one block). On flat maps a chunk's surface is cut out once all its blocks are made.
- **Collision** has fewer shapes to gather: a slope is two or four triangles where it was a top and a wall.
- **Planetoid rays** next to dug ground stepped 5 cm at a time anywhere under the height of the tallest fill on the
  planetoid. Dug columns are met exactly along a step (`SegmentHit`), so the step is now bounded by the ground as
  built alone and is at least 25 cm, as it is away from dug ground.
- **Dearer:** a height query and a flat map's ray over dug ground, by the slope's interpolation.

## Big craters

A massive blast's crater (docs/sandbox/CONSTRUCTS.md, "Massive blasts"; up to 120 m) is not dug in one op: 120 m is
about 180,000 columns, tens of milliseconds on the server and on every client at once. The server (`Game.MegaDigTick`)
waits until the shock front is past it, then digs it a band of the footprint's rows a tick: op k of n (`DigOp.Slice`,
`Slices`) takes rows `cj0 + rows * k / n` to `cj0 + rows * (k + 1) / n - 1` of the same ball, on flat ground and on each face
of a planetoid, so every peer digs the same columns in the same order. A band is at most 3,500 columns (about 0.5 ms;
the first time a map digs its columns, up to 4 ms, making them). On the wire a sliced op's kind byte has 0x80 set and two
bytes follow, its slice and slices (protocol 195); it is logged and sent like any op, so a joiner replays the bands.

## Planetoids

A planetoid digs too, with radial columns instead of vertical ones (`Source/Planets/PlanetEdits.cs`, docs/planets/PLANETS.md "Digging"). Game code reaches either ground through `IDigGround` (`Game.DigGround`).

**From afar** (`PlanetRendererFar.cs`, 2026-12-02). Dug blocks are drawn only under level-0 pages drawn that frame (their
mask cuts the cells out). Past them the coarser pages take the dug ground themselves: the main thread keeps each dug
block's cell tops (`PlanetEdits.CellTop`: the mean of its columns' highest tops, so caves don't show) where the page worker
reads them, and a coarse vertex takes the mean of up to 4 x 4 cells under it (dug tops, or the ground as built) and shades
towards dirt. A change marks the coarse pages over it, made again two a frame while the worker's queue is half empty;
the old page is drawn until the new one is in. Reading tops costs at most `FarDugMs` (1 ms) a frame. `--no-far-dug`
leaves the coarse pages as built (a before picture). Window verb `crater R [TARGET]` (host) digs a crater to look at:
`crater 60 geo 30,30; view geo 30,30|1000,400,0`. Flat streamed terrain still shows dug ground only near the camera.
### Rock in dug walls

(2026-12-02, terrain brief L.) A dug face on a planetoid takes the world's rock layers where its own ground is rocky: the dug
program sets the same strata uniforms as the ground (`PlanetRenderer.SetStrata`), and the shader mixes the bands in by the face's
rockiness, which grows with depth under the surface as built (`TerrainEdits.DugShade`: from 0.25 at the top to all of it by about
2 m). So a well, a crater's side or a bench wall on Tangle cuts through the same 8 m bands its gorges and cliffs show, and the
bands line up with them. Steep dug faces also show their bedding: thin layers by height (by distance from the world's middle, so
they never move with the texture origin), faded out on floors and where they would be under a pixel apart (`uDugWalls`).

- **Fills and ore faces take neither.** `PlanetEdits.Shade` adds `LooseShade` (2) to their rockiness; the dug mesh splits it off
  into a loose flag of its own per vertex (`DugVertex.Of`, a fourth attribute), so the GPU blends the flag and the rockiness
  apart, and a corner a fill shares with the world's own ground (`TopVertex`) goes to whichever most of its columns are.
  Rubble, a dirt heap or a sand fill keeps its own grain and colour; an ore body's face keeps its outcrop tint.
- `--no-dug-strata`: dug faces as before (a before picture). Flat maps have no strata (no flat map has a `strata` block), so
  nothing changed there. Costs a few shader instructions a dug pixel; no mesh or tick cost.

### Material per span

(2026-12-02, terrain brief L.) Each dug column keeps its laid ground as fill bands (`FillBands.cs`): a short list of (bottom, top,
kind), lowest first, never overlapping, at most 8 (past that the thinnest goes and its ground reads as the column's own). A fill
adds a band for each stretch of air it closed, over whatever a band said was there; a dig cuts its interval out of the bands, so
a band only ever covers solid ground. Ground outside every band is the world's own and reads by its depth, as before.

- **What it changes.** `Measure` (what a scoop, chain or wheel gives, and the hard rock table's loose share) and the faces'
  colours read the kind at each height: stone laid under dirt digs back as stone and dirt, a sand heap tipped on a dirt fill
  keeps both, and natural ground under a fill is the world's own again (it was read as the fill from the fill's lowest point
  up). Before this a column remembered one fill, the last, from its lowest point up.
- **Kept, sent and saved** with the column: the bands go in pit blocks (layout 3), so a joiner and a save get them; a world
  save's ground section is unchanged otherwise. `StateDigest` hashes them.
- **Cost:** 24 floats for a column that has been filled (made on its first fill); a lookup walks a handful of bands.

### Water in dug ground

A pit dug below a sea's or a lake's level and joined to it by dug ground floods to that level (terrain brief H,
2026-12-02; `Source/Planets/PlanetEditsWater.cs`). A sea's water as built is its flat top, which is ground; in dug cells
the columns are the ground, so the water there is worked out as a **flood**:

- **Sources.** When a cell is first dug, `FloodStep` sorts it: near a wet sea (its reach and two cells) or not. In one near,
  a column whose ground as built is the sea's water top is a source at that sea's level (`Planetoid.SeaLevelAt`), and so is
  one on a face's seam whose untouched neighbour over the seam is (within a face a dug border column touches the cell
  beside it, so that ground is a column of its own).
- **Spread.** From every source whose highest top is still at or under its level, the water runs four ways through dug
  columns whose highest top is under the level (over cells and face seams). A flooded column holds water from its highest
  top to the level. Filled ground over the level is dry, a dam across a trench dries what is past it, and a pit nothing
  joins stays dry. Caves and tunnels under a top don't fill. Rivers keep the ground as built.
- **Cost.** Worked out again only when the ground or the sources change, a slice a call: at most `FloodBudget` columns and
  0.25 ms of sorting cells. The answer in use is the last finished one (two buffers), so water lags a dig by a few ticks.
  A 40 m blast crater on a shore floods 24,000 columns in about 18 steps, the slowest about 1.3 ms (warm code). The
  server steps it in the Sandbox tick (for the zombies); every peer's renderer steps its own planetoid's (nothing on the
  wire: every peer has the same columns).
- **Answers.** `Planetoid.WaterDepth` keeps its signatures and its answers on undug ground. In a dug column near a sea it
  answers from the flood: the water over the column's top (or over height `h` in the fields' overload; nothing over the
  level or down a cave), and in a column of the sea's own at least the sea's depth there; a dry one -1.
  `CrowdDeepWater` (the crowd window's walls) reads the flood the same way (a column of the sea's own is always too deep).
  The crowd window and the individuals' fields (`CurvedFlow`) lay their walls once, so each keeps a hash of the flooded
  columns under it when laid (`FloodHashWithin`, about 1 ms over a 40 m crater's 24,000); when `FloodVersion` moves, a
  field compares it at most every 2 s (one field a tick) and a window every 5 s, and is laid again at the same spot
  when it differs (the old one carries on until the new one is in).
- **Drawing.** `PlanetRendererFlood.cs`: a quad per flooded column at the level, 5 mm up, one mesh per drawing block, drawn
  with the dug blocks' program, whose fragment shader draws a fourth channel under -1 as water of that depth (waves,
  foam, the deep's colour). Its edges follow the columns. It is drawn where the dug blocks under it are (under level-0
  pages); past them the coarse pages show the dug tops as ground, with no water yet.
- **Trying it.** `--flood-check [--map Tangle] [--at LAT,LON]` (headless, `floodcheck.log`): a trench from a lake's water
  inland, a pit beside it, a dam, a 40 m shore crater, the depths along each and the slowest step. In a window run,
  `flood [LAT,LON]` digs the same on the host through `Game.Dig` and `flood read` prints this peer's flood.
- **Later.** Canals and rivers in dug ground, dams that hold a level of their own, pumps, water under roofs.

## Rules

- **Who digs.** In Sandbox, with the lobby's Destruction setting on, on a map with terrain
  (`Game.TerrainDigLive`), a blast digs a crater. That covers grenades, launchers, kill streaks and explosive props
  (`SandboxBlast`), and construct guns' explosive rounds and cook-offs (`BlastTargets`). The crater's radius is 0.4 of the
  blast's (0.75 to 6 m), and its depth is 0.55 of its radius. A bomb's own crater goes to 60 m, a massive blast's to 120 m
  ([Big craters](#big-craters)).
- **Drills.** A working drill (once a Drill Module, now the drill kit's Rotary Head, which digs only a 1 m collar) takes scoops out under its bit (`DrillShaft`, `ConstructDrillShaft.cs`; docs/sandbox/
  CONSTRUCTS.md "Gathering"): at most 6 ops a hole, 1.5 m deep under the surface as built, at most one op a gather step in
  the world. Each scoop keeps R(k)^2 = R(k-1)^2 - step^2, so it always meets the one
  before it and leaves no shelf on open ground (a steep slope may keep a thin lip: overhangs are allowed, as below).
- **Scoops.** A bucket on an arm takes bites when it is really pushed in, and pours dirt, stone and sand back as fill (docs/sandbox/CONSTRUCTS.md "Scoops"). Same ops, same log.
- **Slumping.** Loose ground left too steep slides down by itself ([Slumping](#slumping)).
- **Network.** The server applies an op and broadcasts it (`Msg.TerrainDig`, 15 bytes per op, protocol 108). A joiner
  gets the ground's state by block, nearest first, then the live ops ([Pit blocks](#pit-blocks)). The ops use no trigonometry, so every peer
  ends with the same ground. Only ops that changed something are logged, and nothing limits how many there are.
- **Restore.** `Map.RestoreProps` (every match) fills the ground in again.
- **Thin roofs fall in.** A crater takes its flattened ball and everything up to a radius over the blast. Then, for
  a crater and a drill's scoop alike, a roof left over the dig that is thinner than `TerrainEdits.MinRoof` (6 m; a
  crater's radius if that is more) falls in with it (`RoofTop`, `CraterTop`). So a hole dug from the surface is open to
  the sky and all of it is sloping tops: a player drills at an angle from beside the hole, which used to undercut the
  far side and leave ledges that drew as blocks with dark sides. A tunnel wants 6 m of ground over it; ledges and the
  floors under them are still level squares with walls. A gap too low to stand in is a wall for a standing player (crouch to go in): the classic
  mover checks the head over the whole footprint (`TerrainHeadroom.Over`) when walking, jumping and climbing, and
  `PhysicsWorld.OverlapBody` (room to stand, mantle targets) does too. Two blasts in one spot can leave a pit with walls
  taller than a mantle (1.7 m). "Terrain digging" (`DigCraterEscape`) checks no head ever goes into the ground with
  either mover. A drill's hole on open ground has no overhang, a player climbs out of it every way, and stacked on craters
  no head goes into the ground (`DigShaftEscape`).

## Sculpting

The ground drill (tool wheel; `ConstructTool.GroundDrill`, wire byte 7; held model `Constructs/Tools/HandDrill.json`) digs and
fills with the crosshair. The numbers are in `Constructs/Digging.json` (`DiggingTable`, ConstructDigging.cs): 5 m reach, a
ball of 0.8 m radius, one every 0.3 s while held (slower in hard ground: [Hard rock](#hard-rock)), 100 units a cubic metre both ways (1,600 kg of dirt: gathering-and-salvage.md "Weight and mixed loads").

- **LMB digs** a `DigKind.Scoop` at the aimed ground through `Game.Dig`. Bedrock holds; the drill module's 1.5 m limit doesn't
  apply. The tool stays on while held and bores deeper at the rate; digging has nothing of its own to act on, and it stops
  when the ground leaves its reach. What comes out is measured before the op (`TerrainEdits.Measure`), column by column:
  the surface's material through the table's `ground` (grass and dirt give dirt, rock stone, sand sand), everything more than 3 m
  (`stoneDepth`) under the surface as built stone, and ground a fill laid gives back what it was made of. Fractions of a
  unit are kept per player on the server (`SandboxInventory.AddBulk`), so cutting a stroke up doesn't change what it gives.
- **RMB fills** a `DigKind.FillDirt`, `FillStone` or `FillSand` at the aimed ground, for what it measures to add, with a
  column's gap under the ball closed when no taller than the radius (so a fill on a slope has no air under it). A stroke
  never acts on what it laid: a new spot must clear every spot of the stroke by 1.1 radii across the ground
  (`SculptStroke`), so a stationary hold places once, and a sweep lays a line. Refused, with the reason on the HUD: it would
  bury a player or a construct (`Game.FillBuries`, column by column: only new ground inside a body's box counts), not enough carried, more than 16 m over the surface as built. Creative: free.
- **What it places.** The wheel's outer ring round the tool holds the materials, Stone, **Dirt** (the default) and Sand (a green
  dot on the pick), then the modes: **Dig** (the default, in the middle of the arc: the ring's marker), Flatten, Clean holes
  and Fill slope ("Shaping" below). When none of the pick is carried it uses the first of dirt, stone, sand that is. The HUD line
  shows the mode, the material and what is carried.
- **A fill draws as what it was made of**, in the map's own dirt, rock or sand colour, and digs back as it: each column keeps
  its fills by kind ("Material per span" below), so a stone fill with dirt laid over it digs and draws as stone under dirt.
- **The server's rate.** A bucket of 3 actions refilling at the repeat time (`Game.SculptBurst`): a client that asks
  faster is ignored, one that keeps the rate survives bunched packets.

**The log.** Until 2026-12-02 the server stopped at `MaxOps` (65,536 ops), the tool at 75% of it and drills at half, because
joiners and saves replayed the log. Now they take the ground's state by block ([Pit blocks](#pit-blocks)), so the log keeps only
the recent ops (`PitBlocks.LogWindow`, 8,192 to 16,384) for counts, and no tool stops for it: a world dug for weeks never fills
anything. `Game.DigOps` counts every op applied since the map was restored (`IDigGround.Applied`). The `logShare` keys of
`Digging.json` are read and left alone.

Overhangs and pits follow the rules above. A pit can be dug too deep to climb out of; dirt carried builds a way out.
Constructs and loose bodies near a change wake (`AfterDig`). Zombies and props are not checked by a fill. "Terrain sculpting"
and "Terrain sculpting network" (`Source/App/SelfTestSculpt.cs`) cover all of this.

## Shaping

The drill's other three modes (protocol 215; `GroundShape.cs`, `TerrainEditsShape.cs`, `PlanetEditsShape.cs`, the input in
`Program.SandboxSculpt.cs`). Each is one op in the log, so it syncs, replays to joiners and saves like a scoop. The table's
`shapeRadius` (1.5 m) and `cleanRadius` (2 m) size them; a yellow outline shows what the next one touches.

- **Flatten** (`DigKind.GradeDirt`, `GradeStone`, `GradeSand` with its two ends at one point). LMB held levels a pad of
  `shapeRadius` round the crosshair to the height of the ground where the stroke began; RMB to the height of your feet. A
  sweep lays pads 0.66 radii apart. Ground over the level is cut away up to `GroundShape.Headroom` (4 m) above it and carried
  off as digging gives it; the gap under it is filled with the picked material, at most `GroundShape.Depth` (12 m) deep. What
  the same op cuts counts towards what it fills, so levelling a bump into a dip pays for itself.
- **Fill slope** (the same op with two ends). LMB on one end, LMB on the other: a ramp twice `shapeRadius` wide, its top the
  straight line between the two ends' heights, cut and filled as Flatten. At most `GroundShape.MaxLength` (32 m) long. RMB
  lets go of the first end, as does changing mode or tool. On a planetoid a height is a distance from the centre and the
  ramp's top runs between the ends' altitudes.
- **Clean holes** (`DigKind.SmoothDirt`, `SmoothStone`, `SmoothSand`). LMB held fills pits and ragged dig marks in a disc of
  `cleanRadius`: the surface under the crosshair is closed (the most of its neighbours' heights within `GroundShape.Kernel`,
  1.25 m, then the least of those), so a pit up to about 2.5 m across comes up to the ground round it and a slope, a bump or a
  wide dip stays as it is. It only fills, at most `GroundShape.SmoothRise` (3 m) a go.

The server checks reach (to the nearest point of a ramp), the 16 m over the surface rule, what is carried and burial (`FillBuries`
through each op's own fill) exactly as for a fill, and is quiet when a Flatten or Clean holes spot needs nothing (a sweep goes over
ground already done). A grade carries its far end after the op on the wire (`Msg.TerrainDig`, `CActKind.Sculpt`) and in a world
save's ground section (`GNDS`), so an older build can't read the ground of a world saved with a grade in it. A plan of every column's top
is made once for the ground's version (the measure, the burial checks and the op share it): a Clean holes op is about 0.5 ms, a
32 m diagonal ramp about 0.1 ms.

## Bench cuts

`DigKind.BenchCut` (protocol 538; `TerrainEditsPits.cs`, `PlanetEditsPits.cs`) cuts a level bench in one op, for the extraction rigs that work
big pits (a trencher lays one each metre of advance). The op is a box in the ground's own frame: `At` and `To` are its two ends across the
ground (square ends; both at one point make a square pad), its half-width is the radius, its floor is `At`'s height and its top `To`'s (on a
planetoid both are altitudes and the box lies along the floor's sphere). Every column whose middle is in the box loses [floor, top], and a
roof thinner than `MinRoof` over it falls in, as for a scoop; it never fills. Limits (`GroundShape.BenchFits`): half-width up to 8 m, run up
to 32 m, height from a sliver to 16 m; an op past them changes nothing on every peer. It carries its far end on the wire and in a save as a
grade does (`GroundShape.HasTo`), measures what it gives like any dig (`Measure`), and only the server's own code asks for one (`Game.Dig`):
the rigs, and the ground drill's Bench mode inside a pit plan (below). A 24 m x 4 m x 2 m bench is about 0.2 ms on a planetoid, 0.03 ms on flat ground (`--bench-dig`).

## Bores

`DigKind.Bore` (protocol 560; `GroundBore.cs`, `TerrainEditsBore.cs`, `PlanetEditsBore.cs`) cuts a shaft, a decline or a tunnel in one op, for
underground mining (design: https://claude.ai/artifact/8kEhhhcDpwAbVZcjocLtVK). The op is a round cut of its radius along the straight line
`At` to `To`, any way at all (down: a shaft; sloped: a decline; level: a tunnel), its ends round (a capsule), so bores laid end to end along a
turning line leave no wedge between them. Each column is a line (vertical on flat ground, out from the centre on a planetoid) and a capsule
cuts a line in one interval, found in closed form with products and square roots only, so every peer cuts the same; on a planetoid a bore
cuts both faces' columns across a cube face's seam. Limits (`GroundBore.Fits`): radius 0.25 to 6 m, at most 32 m end to end; an op past
them changes nothing on every peer.

- **Four kinds:** `Bore`, `BoreFlat`, `BoreHeld`, `BoreHeldFlat` (`GroundBore.Kind(flat, held)`).
- **Flat floor.** The floor is a plane along the line `FloorDrop` (0.6) of the radius under it, level across with the ground's up (a 6 m
  bore's floor is 4.8 m wide). A line within about 11 degrees of straight up or down has no floor along it: its floor is level that far
  under its lower end (a shaft's flat foot).
- **Held.** A held bore's roof never falls in, whatever is over it: a portal into a hillside, a lined collar through the top 6 m. Any
  other bore follows `MinRoof` as a scoop does (Sean, 2026-12-02: depth is the only roof rule): a roof thinner than 6 m over it falls in.
- It carries its far end on the wire and in a save as a grade does (`GroundShape.HasTo`), measures what it gives like any dig (`Measure`),
  its ore through `ResourceField.OreCutBore` (6 along its line by 12 across its round), wakes bodies along its line, and folds into pit
  blocks like every op.
- **The drill's Bore mode** (Creative only, to try it by hand; the second row of the drill's ring): LMB on the ground is its start, LMB
  again cuts it from there along the crosshair, as long as set, and the next starts where it ended, so a shaft or a tunnel goes on a click
  at a time (the server takes a bore whose start is within the drill's reach plus a bore's length of the eye). RMB lets go. The build-plane keys set the length (1 m, 4 m with Sprint), the rotate keys up and down the radius (0.25 m, 1 m),
  R cycles plain, flat floor, held, held and flat. The outline is a ring across the line at each end and four lines along it. Pit plans
  don't stop it.
- **The road header** (brief K3): a Cutter Drum lays a flat-floored, unheld bore of its head each time it moves a share of its radius
  (`DigKind.BoreFlat` through `Game.Dig`, `ConstructCutters.Drum.cs`), so a drum swept over a face a row at a time cuts a tunnel of any
  section its boom reaches; its rate follows the drum's size and the ground's hardness (brief G's table). It never stops for supports: by
  the roof rule a cut under 6 m of cover falls in. See gathering-and-salvage.md "Road headers" and `--header-check`.
- **Window verb** `digbore shaft R DEPTH [held]` (a flat-footed shaft under the feet, the player put on its foot) and `digbore drift R LEN [held]`
  (a level tunnel along the facing), host only, through `Game.Dig`.
- **`--bore-check [--map Tangle] [--at LAT,LON] [--flat NAME]`** (headless, `borecheck.log`): every planetoid's bedrock against its deepest
  ore body; on the planetoid a 6 m shaft 100 m down, a 1 in 7 decline held beside one not held (the held roof stands 3.4 m thin, the other
  falls in), a level tunnel over a cube seam, op timings, the ground given back as pit blocks and a bore over the wire; then a shaft and a
  tunnel on a flat map.
- **What it costs** (cloud box, 2026-12-02, warm): a machine's 1 m advance 6 m round 0.08 ms; a 32 m bore 8 m round 1.8-2.4 ms; the biggest
  (32 m, 12 m round) 3.3 ms. The first bores of a map pay for making its columns and the JIT (10-24 ms once), as any first dig does.
- **Machine shafts** (brief K5): a drill rig whose bit is 1 m or more digs its shaft as flat-footed bores, 1 m an op, held through the top 6 m (`Digging.json` `"shaft"`; gathering-and-salvage.md "Shafts and hoists"). `--shaft-check` sinks a 6 m shaft 120 m on Tangle; on a flat map bedrock (below) stops it 24 m under the lowest ground.
- **Bedrock is deep enough** (measured 2026-12-02, `--bore-check`): bedrock is 24 m under a world's lowest ground, and on every Frostreach
  world that is far under every ore body's foot (levite pipes included): the least room is 78 m on Mille (a hollow world: its bedrock is
  the cavity's roof), 88 m on Crumb, 393 m on Redrock and over 1.5 km on the big worlds. `BedrockDepth` is unchanged.

## Wheel cuts

`DigKind.WheelCut` (protocol 567, terrain brief M; `GroundBore.cs`, so `TerrainEditsBore.cs` and `PlanetEditsBore.cs` cut it) is a bucket
wheel's slewed slice: the wheel's disc, its radius round, swept along the straight line `At` to `To` (the way its axle went since its last cut,
the slab its buckets cover either side included), its ends flat. So the floor across the slice and the toe of the face it leaves are the
rim's arc, where a bench box left a square corner; slices side by side leave the shallow cusps a real wheel does. It is a bore with flat ends
and no floor plane: the same closed form, a roof thinner than `MinRoof` over it falls in, its ore through `ResourceField.OreCutBore`, its far
end on the wire and in a save (`GroundShape.HasTo`; `GroundShape.IsRound` is a bore or a wheel cut). Limits (`GroundBore.Fits`): radius 0.25 to
`WheelMaxRadius` (20 m, a 40 m wheel), at most 32 m end to end. Only a rig lays one (`ConstructCutters.Slice`):

- A whole wheel (a Bucket Wheel, or Rim Arcs that make all four quarters) moved within about 37 degrees of along its axle since its last cut
  (`SlewShare`) cuts a slice. Crowded or lowered in its own plane, a wheel short of a whole, or one past 40 m cuts the bench box as before.
- Within reach of a guarded pit plan (`PitPlans.Guarded`: the disc could pass the box the plan checks), it lays the bench box kept to the
  plan instead, so a wheel still stops at the plan's floor and walls.
- `--wheel-check` counts the round slices and reads the floor across the last one against the rim's arc: on 2026-12-03 the stock 6 m wheel
  read 0.34 m up 1.3 m either side of 0.02 m under its centre (the arc: 0.32 m), the 12 m Rim Arc wheel 0.65 / 0.01 / 0.65 (0.63), a 22 m
  wheel 1.10 / 0.00 / 1.15 (1.15), on the Proving Ground and on Tangle alike.

## Dark underground

Mining brief K2 (Sean, 2026-12-02): a mine is dark until the player lights it. There is no free light under ground: past a portal's
daylight only the 3% floor every unlit place keeps (`RoomShade.Floor`) is left, so an unlit tunnel is faint, not black.

- **Sky on dug ground** (planetoids; `PlanetEditsSky.cs`). Each vertex of a dug block's mesh gets the share of the sky that reaches it,
  worked out once as the block is made (`PlanetRendererDug`), never per frame: thirteen rays from 0.3 m off the face (straight up, six at
  55 degrees and six at 20 degrees round the local up, weighted by the sine of their rise) marched in growing steps until each meets solid
  ground (blocked), rises out of the dug ground above its column's surface as built (sky) or has gone `SkyReach` (48 m: blocked). Answers
  are kept per metre of column and of height while a block is made. Open ground and wide pits read 1, a shaft 29 m down about 0.13, its
  foot 100 m down and a tunnel a few metres past its portal 0.
- **The shader** (`Lighting.cs`): the dug faces set `gUnderSky`; `ApplyLightAt` then takes the sky's ambient down to
  `mix(0.03, 1, sky)` and the sun with it (`smoothstep(0.05, 0.45, sky)`, whatever the sun's shadow map holds). Lamps are added as before.
  Everything else under ground takes the same answer through the below-ground map (next).
- **Bodies, players, zombies and the air** (lighting brief L2, `UnderSky.cs`). A 128 m map round the camera on a planetoid, a texel a
  metre on the tangent plane, holds each dug column's covered hollow: the bottom of its top solid span (the roof: what is under it has
  rock over it), the floor of the hollow under that roof, the sky share there and the least share in any hollow lower down (`SkyAt`
  at a person's middle over the floor). A column of one span (untouched ground, a pit, a crater, a trench) has no roof: what stands
  there is in the open. `Lighting.Glsl`'s `UnderAt` reads the four texels round a pixel and filters their answers, so a body falls
  dark from a portal into a tunnel as the dug walls round it do; `ApplyLightAt` takes it as `gUnderSky` for any pixel that has none
  (constructs over their own dark interiors' share: the lower wins), `ApplyFog` and the planet ground's fog fade the haze with it
  (the air under ground holds no sky light), the lit fog (`VolumeFog`) takes the eye's share for its sun and sky, and the first-person
  gun takes the share at the eye. Made on the CPU a slice a frame (`UnderSky.BudgetMs`, 0.35 ms) into a second array, sent whole when
  done: again when the camera moves 24 m from its middle, or when a chunk it read changed (at most every half second while a machine
  digs). Off planetoids, with no dug chunk within reach of the map, or no covered hollow on it, nothing runs and the shaders skip it on
  one uniform (open ground's whole cost: that test, and an altitude for pixels under the map's highest roof).
- **Lamps under ground** (lighting brief L2, `LampShadows.cs`). A shadowed lamp near drawn dug blocks takes them as casters in its
  cube maps (`PlanetRenderer.DrawDugNear`, its own small program), so a lamp in one tunnel doesn't light the next through the rock;
  a slot is drawn again when a dug block near it is made again (`DugNearStamp`), inside the lamp maps' budget of four slots a frame. Lamps past the
  shadowed ones (`LightGrid.MaxShadowed`) and a carried light (the Cap Lamp, the flashlight) aren't shadowed and still reach through.
- **`--no-under-dark`** draws bodies, players, the air and lamps under ground as before L2 (a before picture, a bench); `--no-dug-dark`
  turns the dug faces' sky off too, and with it the map.
- **Limits.** A dig redoes only the blocks it changed, so opening a shaft over an old tunnel lights that tunnel's blocks when their own
  ground next changes. Flat maps' dug ground isn't darkened (their caves are: `TerrainVoids.Light`). `--no-dug-dark` draws dug ground as
  before (a before picture, a bench).
- **Cost** (cloud box, `--bore-check`'s "sky" lines): about 1.5-2 us a vertex with a block's answers kept (6,200 tunnel wall vertices in
  10 ms), paid inside the 2 ms a frame dug blocks are given (`DugRebuildMs`; a block is always made whole).
- **Lights** (`Constructs/Parts/Mine`, `MineParts.cs`, each pressed at any size: `PressParts.Mine.cs`). The **Arch Set** (Beam die, grown
  alike by its width) and the **Mine Prop** (Shaft die, stretched to its height) hold nothing up (the roof rule is depth only): they carry
  a lamp socket each, and the power circuit runs along them as along any frame. The **Mine Lamp** (Housing die) is a mains lamp, a 75 degree
  cone down 16 m, lit while the circuit reaches it, no wire needed: weld arch sets in a row with a battery on the run and the tunnel lights
  as it is built. Machines use the Lamp part and its light block.
- **The Cap Lamp** (Housing die, `"wear": "caplamp"`, `PilotGear.CapLamp`). Carried in the backpack it is worn, and the character's light key
  (L, `GameSandboxFlashlight.cs`) lights it: in Survival the only light on foot, a weaker, wider beam (16 m, about 42 degrees) than
  Creative's flashlight, which every Creative player wears (Sean, 2026-12-02). Without one, L says so; put away, the light goes off. The
  server sends a player's beam only while they wear one.

## Pit plans

A player marks out a pit, a pad or a ramp once, and hand tools, rigs and friends dig to it (protocol 553; `PitPlans.cs`,
`GameSandboxPitPlans.cs`, `Program.SandboxPitPlans.cs`, `PitPlanRender.cs`; numbers in `Constructs/Digging.json` "plans").

- **Shapes.** A plan is a rectangle in the ground's frame (an origin, two axes along the ground, a length and a width; on a planetoid its
  heights are altitudes). A **pad** (or a bench) is a level floor `depth` under the first stake's ground. A **ramp** is a strip of
  `rampWidth` centred on its first edge, from the first stake's ground down to `depth` under the second's. A **stepped pit** is benches of
  `benchHeight` by `benchWidth` stepping in from the rim down to a floor `depth` under the rim (one design height per point:
  `PitPlan.Design`). Sides 1-64 m, depth up to 32 m, at most 32 plans a world (`PitPlanSet`).
- **Survey mode** (the ground drill's ring; the ring is two rows now: Survey, Bench, Dig, Flatten, Clean holes, then Fill slope and the
  three materials, Dig straight out). LMB stakes the first corner, then the far end of the first edge (a ramp is done here), then the
  width; RMB steps back, or with nothing staked takes up the plan under the crosshair. R cycles pad, ramp and pit, or with nothing staked
  over a plan turns its guard on or off. The build-plane keys change the depth (0.5 m, 2 m with Sprint), the rotate keys up and down a
  pit's bench height or a ramp's width, left and right the bench width. The ghost is drawn through the ground, green or red with the
  reason it can't be staked, and the HUD says the dirt, stone and ore it holds (`Measure` and `OreCutBox` over its boxes, one a frame).
- **World state.** The server holds the plans (`ConstructWorld.PitPlans`, cleared with the world): staked, guarded, taken up and cut
  through the Sculpt act's kind bytes 0xF0-0xF3 (every dig kind is under them), sent whole as `Msg.PitPlans` (the slot of the removed
  jobs message) when one changes, to a joiner after the constructs, and saved in the world's "PITS" section (older builds skip it). The
  server measures each plan a box a tick (`PitPlanSet.Boxes`: one level box, ring or strip each, at most 256) and sends the dug share,
  the cubic metres left and the ore left when they move by a cubic metre, at most every half second.
- **The stop.** Inside a guarded plan the ground drill's scoops, the scoop rigs' bites (`ConstructScoops`) and the cutters (trencher
  chains, bucket wheels, rim arcs and ladders: `ConstructCutters.Cut`) stop at the plan's floor and walls: a ball keeps above the highest
  design height under it and inside the wall (`KeepBall`), a bench cut is pulled in and its floor raised (`KeepBench`). The drill says
  "down to the pit plan's floor here" when nothing is left. Blasts and fills ignore plans. Turning the guard off (R in Survey mode) lets
  everything dig past.
- **Bench mode.** LMB held inside a plan cuts a `BenchCut` strip across it every 1.5 s (`benchStrip` 1 m wide, up to `benchLayer` 2 m deep
  and down to the design level, as long as the design stays level: `PitPlanSet.BenchStrip`), carried off as digging gives it, ore
  included. The next strip shows as a box.
- **The Planner Console.** A network with an Extraction line lists up to eight plans within 400 m of the console under the Lines table
  (shape, size, the dug share, what is left and the ore left), and an Extraction line's text names the plan its rigs dig in.

## Pit blocks

The dug ground is kept as state by drawing block (`DigBlocks`, 8 x 8 cells; `PitBlocks.cs`, `TerrainEditsPits.cs`, `PlanetEditsPits.cs`).
A `DigKind.PitBlock` holds one block's columns as they stand: for each dug cell its columns' spans and fill bands, bit for
bit, deflated. A column still as the map made it is one byte. Blob layout 3 (protocol 558) keeps the fill bands; layouts 2 and 1
(one fill a column, from protocol 555 and 538) are still read, their fill as one band from where it started to the column's top. Applied to
the map's own ground in any order, the pit blocks of every block that ever held dug ground give the same ground (`StateDigest`, by
place, not by the order cells were dug).

- **Saves** (section `GNDS`, its format unchanged): a pit block for every dug block and no ops. An older save's ops (and its folded pit
  blocks) still load, op by op, and the next save writes them as state.
- **Joiners** (`Game.WriteTerrainDigState`): the same pit blocks, nearest the joiner first (their player if placed, else the host's),
  each in a `Msg.TerrainDig` packet of its own; ops broadcast afterwards go on the same ordered channel and land on that state.
- **Kept ready.** Each block's blob is kept with the drawing count it was written at (`DigBlocks.Version`). On the server's tick
  `IDigGround.Upkeep` looks at 256 blocks round the list and writes again those whose count moved and has since stood still for 2 s
  (`SettleTicks`: a block being dug now waits), until 0.5 ms is spent (`UpkeepMs`; always one when one is due). A save or a join writes
  only what changed in the last moments. A pit block applied (a load) keeps the blob it was given, and the blocks beside it, drawn
  again, keep theirs (`PitBlocks.Keep`), so a world loaded and saved again writes nothing.
- **The log** keeps only the recent ops (`PitBlocks.LogWindow`): nothing replays it, nothing folds it, nothing stops at it.
- **Wire and saves.** A pit block is its kind byte, its key (u32 on the wire, i32 in a save), its blob's length and the blob. A blob this
  build can't read is refused with a `[dig] REFUSED` line.
- **What it costs** (`--bench-dig`, "pit" and "state" lines, Tangle, cloud box, 2026-12-02): 60,000 scattered scoops over a 490 m square
  then a benched 24 m pit (about 64,000 ops that changed the ground) are 1,690 blocks, 856 KB of state (the log of the same was 980 KB);
  writing every block is about 205 ms (120 us a block: once, after an old save loads, spread by the upkeep), and with the blobs kept a
  save's state takes 1 ms. A joiner replays it in 174 ms (the folded log took 299 ms). The upkeep is 3 us a tick, at worst 0.28 ms when it
  writes a block. The worst op in the pit is 0.14 ms (a fold was 4 ms). Before this the server stopped at 65,536 ops.

## Slumping

Heaps and dirt walls behave like dirt; rock holds a face (`GameSandboxSlump.cs`, numbers under `"slump"` in `Constructs/Digging.json`).

- **Where it looks.** Every op the server applies (`Game.Dig`) notes a spot round it, its radius plus two steps (a grade or bench
  cut: its middle and half its run more; at most 72 m). The queue holds 64 spots; a new op where one already is starts that
  one over. Each tick the server looks at `scanPerTick` (48) points of the spots, on a grid `step` (1 m) apart in the ground's
  own frame (a planetoid's tangent plane), every other pass shifted half a step. A spot gets a second pass always and more while
  it still moves ground (`passes`, 8), then leaves the queue. A move notes a small spot of its own (`follow`, 3 m), so a slide
  carries on up a wall.
- **What is too steep.** Each point's highest top is compared with its neighbours a step along both axes and both diagonals.
  A pair moves when one of them is dug or filled (ground nobody touched holds any face) and the high one stands over the low one by
  more than its angle of repose allows, and by more than the ground as built did there, by at least `minExcess` (0.2 m). The
  angle is the material's: sand 33 degrees, dirt laid as fill (its top over the surface as built) 35, dug dirt 40. What the
  material is comes from `Measure` of the scoop, as digging gives it: stone (more than 3 m under the surface as built, rock,
  stone fills) holds a face, so a 10 m bench wall in dirt slumps only in its top 3 m.
- **A move.** A `DigKind.Scoop` off the high column's edge (radius half the excess, 0.4 to 0.8 m) and a fill of the same
  kind at the foot. What comes off runs on downhill (`runout`, 24 m at most) while the ground under it is still steeper than it
  rests at, so a crater's rim gathers in its bowl. The fill's ball sits 0.4 of its radius under the foot's top (a low cap, no
  air under its sides) and is sized by `Measure` after the scoop for what the scoop really took, read off the columns round it
  (a thin roof falls in with a scoop: more than `Measure` says), plus what earlier fills of that kind came short of (carried
  up to 8 cubic metres). Volume is kept to about 1% over thousands of moves. Both are ordinary ops through `Game.Dig`: every
  peer applies the same ops, a joiner replays them, a save keeps them, and nothing new is on the wire.
- **Who it spares.** Nothing is filled onto a player or a body, and no ground is taken from under one: a move whose scoop
  ball would touch one holds (`FillBuries`' rule both ways, a body by its whole box). The caves a fresh world digs for itself don't slump.
- **Its bounds.** Moves come out of the scoops' op budget: two ops a move, at most `movesPerStep` (1) a scoop step of 0.1 s,
  only while `ScoopOps` has two left. Its own work in a tick is a few hundredths of a millisecond (0.5 ms at most on the cloud
  box); the dig ops it makes cost what any op costs (since the ground is kept by block, no fold spikes).
- **How fast.** About 0.1 to 1 cubic metre a move, ten moves a second. Tried headless on Construct Yard and Tangle: a tipped heap
  of six fills settles in 6-9 s, a 2.5 m trench in 8 s (a player 2 m from its lip stays standing), a 10 m bench wall in dirt in
  about 5 minutes; a 30 m crater's rim is still sliding after 15 minutes. `movesPerStep` speeds it up at the cost of the scoops'
  budget. `"on": false` turns it off.

## Hard rock

Terrain brief G (2026-12-02). How hard ground is to dig is one table, the `hardness` block of `Constructs/Digging.json`
(`DiggingTable.Hardness`, `LooseHardness`, `OreHardness`, `Layers`), and every digger reads it through `GroundHardness.cs`:

- **The kinds.** Dirt 1, stone 3, sand 0.7: a factor on the time a dig takes (1 is dirt's pace).
- **Rock layers.** Stone is harder or softer by the world's rock band at that depth: the same bands the dug walls draw
  (`TerrainData.StrataRock`; a flat map's bands by height with a noise warp, a planetoid's by altitude with `StrataWarp`). The band's
  shade picks a factor from `layers` (1, 1.5, 0.8, 2, 1.25, 1.75 as shipped), so a pit meets softer and harder beds as it goes down.
- **Loose ground** (anything a fill laid: a pour, the drill's RMB, blast rubble) digs at `loose` (1) whatever it is made of.
  The measure tells laid ground from native (`IDigGround.Loose`, summed in `CutVolume` beside the kinds).
- **Ore** digs at `ore` (2), weighted by the share of the cut that is ore (`OreCut`).

A cut's hardness is its measured volume's mean of these (`GroundHardness.Of`). Who reads it:

- **The ground drill.** A scoop in hard ground leaves a debt on the server's rate bucket (`hardness - 1` actions, at most
  `Game.MaxSculptDebt`, 8), and the client paces its next scoop by the same measure (`Game.SculptHardness`, both sides), so it
  slows rather than being refused. The HUD says "dig (hard ground, 2.4 x slower)" from 1.2 up. Bench mode does the same per strip
  (`BenchHardness`).
- **Scoops.** A bucket's cut force and bite rate fall with hardness past dirt's by its `stoneRate`: a Rock Bucket feels it least
  (CONSTRUCTS.md, gathering-and-salvage.md "Scoops").
- **Chains and wheels** (trenchers, bucket wheels, ladders). A cut's energy is dirt's times its hardness (`ConstructCutters`).
- **Drill rigs.** A bore's pace in stone is the stone hardness times the layer at its tip (`ConstructDrillRig`).

## Blasting

A blast in rock leaves most of what it broke in its crater's floor as loose rubble (`Game.CraterDig`,
`GameSandboxBlasting.cs`). The crater's op is dug as before; then a `FillStone` lens holding `blasting.rubble` (0.6) of the stone
the crater measured is laid in its floor: a fill ball sunk half its radius under the floor, sized from a flat floor's cap and
corrected with up to three measures. Both are ordinary ops through `Game.Dig`, so they are logged, sent and saved, and nothing
new is on the wire. Rubble is laid ground, so a bucket or the drill loads it at loose ground's ease. Dirt and sand are thrown out.
Craters under `minCrater` (1 m) or over 8 m (`Game.RubbleMaxCrater`; the measures would cost a tick too much) leave none, and
rubble that would bury a player or a body is left out with a `[dig] rubble ... left out` line. Ore in a blast stays in the
deposit's count: digging the rubble over an ore body gives ore as any dig there does. Sizing a lens costs 0.02-2 ms.

**Within a tick (terrain brief P, 2026-12-03).** On a round world the planet makes its ground in cached tiles (64 m, a few ms
each to make) the first time anything asks for them, so a blast where nobody stood paid for its tiles in the tick that dug it
(9.6 ms for a 6 m blast on the Windows PC). Now `CraterDig` asks first (`Planetoid.TilesMadeAround`, the crater's reach and its
rubble's): if any tile is missing, the crater waits (`CraterWaitTick`, at most 16 waiting, one dug a tick) while a worker makes
them (`MakeTilesAround`); after `CraterWaitMax` (2 s) it is dug anyway, with a `[dig]` line. And a crater with more columns than
a band of a big one (`MegaDigColumnsPerTick`, a planetoid's `MegaDigPlanetColumnsPerTick`) goes a band a tick through the big
craters' queue, whatever made it (a bomb prop's 60 m crater was one op). On the 2-core box a 6 m blast on Tangle is now 2 ms of
CPU with its rubble, an 8 m one 3-4 ms. `--blast-check` waits for the worker (`FinishWaitingCraters`) and times only the
digging thread's CPU, less the JIT.

**Drill and blast.** The drill kit's **Blast Charge** (`Constructs/Parts/DrillKit/BlastCharge.json`, `DrillKitParts.Charge`;
logic kind `blastcharge`, an `explosive` part) fires on a rising wire input: a Switch or any logic on its body, or across bodies.
A Rotary Head notes each hole it bores (`ConstructWorld.NoteHole`: collar, way down, depth; 64 kept, server only, not saved: a
rig notes its hole again when it next bores). A fired charge whose foot is within `holeReach` (1.2 m) of a collar takes that
hole: it sits down it as far as `burden` (0.8) of its crater, the blast's effects (players, parts, props, fireball) come out at
the collar, and its crater is dug at the charge, leaving `holeRubble` (0.9) of the stone as rubble: rock broken in place for a
shovel. Away from a hole it blasts where it stands, as any blast. Shot or burnt it cooks off like any warhead. A charge is used
up (`ConstructBlastCharges.cs`; a fire is queued in the logic and done after it, like drops and decouples).

**Try it headless:** `--blast-check [--map NAME] [--no-net]` (Proving Ground by default, `--map Tangle` for a round world)
prints the hardness down a line and the layers met, open blasts and their rubble and sizing time, a charge down a 5 m hole fired by a
wired Switch, one in the open, and on a flat map whether a joined client ends with the host's ground.

## Zombies at earthworks

A ditch, a bank or a pit holds the zombies on a round world by how each type moves (walkers stop at a 2 m drop, wall
climbers scale it, pouncers leap a narrow trench, a deep pit holds what falls in), and a fill that would bury one lifts
or kills it: docs/sandbox/WILDS.md "Earthworks".

## Next slices

1. Nav patches around craters, foliage removed over dug ground.
2. Underground mining on bores (briefs K2-K6): lamps and dark voids, the road header and decline, the boring machine and lining, the shaft
   and its hoist, core logs.
3. Artillery.
