# Terrain digging (decision 16)

Blasts leave craters in the ground, drill rigs dig a collar, and the ground drill digs the ground into carried dirt, stone
and sand and puts it back ([Sculpting](#sculpting)), all in Sandbox and networked.

## The idea: layered stacks over the heightfield

The approach comes from Peytavie et al., "Arches: a Framework for Modeling Complex Terrains" (2009), building on Benes and
Forsbach (2001). Untouched ground stays the map's heightfield (with its holes and caves) and costs nothing. The first dig
in a terrain cell turns that cell into columns about 0.5 m wide (`TerrainEdits.Sub` per cell side). Each column is a short
list of solid spans (bottom, top), read off the heightfield at the column's middle. The lowest span reaches down for
ever, and bedrock is 24 m under the map's lowest ground. A dig takes an interval out of every column it covers. Craters,
overhangs, tunnels and caves above caves are all just spans.

- **Queries.** `TerrainData.Sample`, `GroundBelow`, `CeilingAbove`, `SolidAt`, `NormalBelow` and the ray cast answer
  from a dug column first. `HeightfieldCollision.HasVoids` is true once anything is dug, so movement, grenades and
  ragdolls take their cave-aware paths. A column's highest top slopes (see "Smooth tops"): height, normal, solidity and
  ray hits all read that slope, and so do every lower top and underside (see "Every surface slopes"). Between columns
  whose ends don't meet there is still a wall.
- **Drawing.** Only the faces where solid meets air are drawn (`TerrainEdits.CellFaces`). Where a dug column meets
  untouched ground, its wall follows that ground's sloping surface so the seam is closed. The terrain renderer turns dug
  cells into degenerate triangles in place (a chunk's index range never changes length). The faces go into one small
  mesh per drawing block of 8 x 8 cells (`DigBlocks`, `TerrainRendererDug.cs`); see "What it costs".
- **Smoothed rims (drawing only).** The renderer asks for `CellFaces(..., smooth: true)` (`TerrainEditsSmooth.cs`):
  marching squares on the columns. Where four columns meet and only one (or only three) of them is solid over a step at
  least `MinSmoothStep` (1 m) tall, the lone column's quarter loses its corner triangle (or the open one's gains one),
  legs half a column. A staircase outline becomes a line through its steps' middles, so a hole or a floating island
  reads as round. Only those rim columns take the slower path (the Streamed Terrain island: 410k triangles against
  368k as plain blocks); shorter steps (the island's 0.5 m terraces) and corners touching untouched ground keep their
  squares. Rim columns keep level tops (the cut and filled corners are drawn on them). Collision, rays and physics
  stay the square columns there (at most 0.18 m off at a corner). "Terrain digging" and
  "Terrain streaming" check every smoothed face against the shape it draws (`DrawnSolid`).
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
- **Level still:** floating islands' columns and the columns along a smoothed rim on flat maps. On a planetoid a tall
  rim's outline is still the column grid's staircase seen from above.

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
- **Not yet:** walls still stand on the column grid (stage 2 rounds them), and floating islands and smoothed rims keep
  level ends.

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

## Rules

- **Who digs.** In Sandbox, with the lobby's Destruction setting on, on a map with terrain
  (`Game.TerrainDigLive`), a blast digs a crater. That covers grenades, launchers, kill streaks and explosive props
  (`SandboxBlast`), and construct guns' explosive rounds and cook-offs (`BlastTargets`). The crater's radius is 0.4 of the
  blast's (0.75 to 6 m), and its depth is 0.55 of its radius. A bomb's own crater goes to 60 m, a massive blast's to 120 m
  ([Big craters](#big-craters)).
- **Drills.** A working drill (once a Drill Module, now the drill kit's Rotary Head, which digs only a 1 m collar) takes scoops out under its bit (`DrillShaft`, `ConstructDrillShaft.cs`; docs/sandbox/
  CONSTRUCTS.md "Gathering"): at most 6 ops a hole, 1.5 m deep under the surface as built, at most one op a gather step in
  the world, and only up to half of `MaxOps`. Each scoop keeps R(k)^2 = R(k-1)^2 - step^2, so it always meets the one
  before it and leaves no shelf on open ground (a steep slope may keep a thin lip: overhangs are allowed, as below).
- **Scoops.** A bucket on an arm takes bites when it is really pushed in, and pours dirt, stone and sand back as fill (docs/sandbox/CONSTRUCTS.md "Scoops"). Same ops, same log, stopping at `scoops.logShare`.
- **Network.** The server applies an op and broadcasts it (`Msg.TerrainDig`, 15 bytes per op, protocol 108). A joiner
  gets the match's whole log, folded ([Pit blocks](#pit-blocks)). The ops use no trigonometry, so every peer ends with the same ground. Only ops that
  changed something are logged, up to `MaxOps` (65,536).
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
ball of 0.8 m radius, one every 0.3 s while held (slower in hard ground: [Hard rock](#hard-rock)), 10 units a cubic metre both ways.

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
- **A fill draws as what it was made of**, in the map's own dirt, rock or sand colour. A column remembers one fill, the last,
  from the lowest ground it added up (`_fillKind`, `_fillLo`): a stone fill with dirt laid over it digs and draws as dirt.
  Per-span materials would be exact and cost a list per column.
- **The server's rate.** A bucket of 3 actions refilling at the repeat time (`Game.SculptBurst`): a client that asks
  faster is ignored, one that keeps the rate survives bunched packets.

**The log.** Sculpting makes far more ops than blasts, so `MaxOps` went from 16,384 to 65,536, and the tool stops at 75% of
that (`logShare`, 49,152 ops) with a HUD reason; drills stop at half (32,768), so blasts always have room. At 3.3 ops a
second that is 4.1 hours of one player's held button, about an hour of four players'. A log that full is 720 KB to a joiner
(64 ops a packet) and replays in about 100 ms (2 us an op, "Terrain sculpting" prints it). A compact state of columns
was rejected: a column is about 8 bytes and a dug cell up to 64 columns, so the log is the smaller of the two until a spot has
been worked over many times. The log is empty again when the map restores. A world save keeps it (section `GNDS`). Since pit blocks (protocol 538) a worked
block folds into one snapshot, so the log grows with the area worked, not the ops ([Pit blocks](#pit-blocks)).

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

Every logged op notes the drawing blocks (`DigBlocks`, 8 x 8 cells) it can read or change: its footprint, padded by a cell
(`PitBlocks`, `OpKeys`). When 256 ops (`PitBlocks.FoldAt`) have been noted in one block since its last fold, the ground folds it: a
`DigKind.PitBlock` entry goes in the log for that block, and for the blocks of the small ops that share it (up to 25), each holding the
block's columns as they stand (spans, fill kind and fill start, bit for bit, deflated: a few KB). Then the log is compacted walking back
from its end: an op is dropped when every block it reaches is set again by a later pit block with no kept op between them that reaches
it, and a pit block when a later one of its block is. What is left replays to the same ground bit for bit (`StateDigest`, by place, not
by the order cells were dug).

- **Who folds.** Every peer, on its own counts: peers that applied the same ops fold at the same moment, so a live client's log stays the
  server's. A joiner replays the folded log and then folds on its own counts; its log may differ from the server's, its ground doesn't.
  Only the server stops at `MaxOps` (`Game.Dig`); a peer applies what it is sent up to `PitBlocks.HardCap` (twice that). The tools' log
  shares (`logShare`, the drill's half) read the folded log, so a worked pit no longer runs them out.
- **Wire and saves.** A pit block is its kind byte, its key (u32 on the wire, i32 in a save), its blob's length and the blob; on the wire
  it goes in a `Msg.TerrainDig` packet of its own. A blob this build can't read is refused with a `[dig] REFUSED` line.
- **What it costs** (`--bench-dig`, "pit" lines): six levels of benches stepped down a 24 m square and 4,000 scoops over its floor are
  about 3,900 ops that changed the ground; with folding the log grows by 170-230 entries (13-15 folds, 3,700-3,900 dropped), a joiner is
  sent 13-14 KB and a save holds 14-15 KB of it, and both replay to the same ground. A fold, the slowest op, walks the whole log: 0.4-0.7 ms
  on a short one, about 4.6 ms with 60,000 entries before it (the bench digs those first). Ops reaching more than 64 blocks (a big crater's
  band) aren't counted towards a fold.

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
deposit's count: digging the rubble over an ore body gives ore as any dig there does. Sizing a lens costs 0.02-2 ms (a rare
7 ms on Tangle); a 6 m crater's own dig costs about 10 ms, as before.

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

## Next slices

1. Nav patches around craters, foliage removed over dug ground.
2. Artillery.
