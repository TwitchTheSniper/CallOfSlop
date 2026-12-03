---
paths:
  - "Source/Maps/Terrain*.cs"
  - "Source/Maps/Dig*.cs"
  - "Source/Maps/Ground*.cs"
  - "Source/Render/TerrainRenderer*.cs"
  - "Source/Planets/**"
  - "Source/Game/GameTerrain*.cs"
  - "Source/Physics/TerrainHeadroom.cs"
  - "Source/Constructs/ConstructDigging.cs"
  - "Source/Constructs/ConstructScoops.cs"
  - "Source/Constructs/ConstructDrill*.cs"
  - "docs/sandbox/TERRAIN-DIGGING.md"
  - "docs/perf/STREAMING.md"
  - "docs/planets/**"
---

# Ground, digging and planetoids: what went wrong here before

Each line is a past failure's rule. Add a new one at the end: date, what went wrong, why, the rule.

- **Dug ground** (docs/sandbox/TERRAIN-DIGGING.md). Blasts dig craters (`TerrainEdits.cs`, runtime only, cleared by `RestoreProps`). Every terrain query goes through `TerrainData`, which answers from the dug columns first: code that reads `Heights` or `Voids` directly doesn't see digging. Overhangs are allowed, so movement checks headroom over the whole footprint (`TerrainHeadroom.Over`).
- **Streamed terrain** (docs/perf/STREAMING.md section 8). A terrain with `"stream": true` has empty `Heights`/`MaterialIds`: tiles are made on demand (`TerrainStream.cs`). Read ground through `TerrainData.Height`, `Material` and `CellCorners`, never the arrays, and never loop over the whole grid. Bots get no nav graph on it yet.
- Stack blasts when trying digging. A nav graph finished over dug ground is flagged and dropped when the ground goes back (`NavGraph.BuiltOnDugGround`, `ForgetDug`).
- 2026-11-10: after the ordnance cook-offs a broken bomb went off as a landed shell, and the Terrain streaming check counted prop blasts only. A change that moves an effect to a new path updates the checks that count the old one (`ShellsLanded`).
- 2026-11-10: a Titan Walker lying on Caledon made Sandbox ticks 15 ms: `PlanetGround` asked every leaf of a big group for its own patch of ground (5,300 ground queries a tick). Per-tick work against the world is bounded per body whatever its size: the lowest pieces kept from tick to tick plus a slice of the rest, a shared triangle budget (`PickGroundLeaves`, `MaxGroundTris`); measure with the biggest blueprint lying on a slope, not standing on the flat.
- 2026-11-10: the smooth tops (PR #91) were judged on single craters and drill holes; in play, blasts on the floor of earlier craters left overhanging lips, sides steeper than 2 m a column stayed bars, and a hole's side stopped square at the untouched cell beside it. Judge dug ground on a dozen blasts in one place and on a very big crater with small ones inside, from the ground and from above (`TerrainEdits.CraterTop`, `TouchBeside`, `GroundTops.Near`).
- 2026-11-11: after PR #96 a hole dug with the hand drill was still blocks and dark faces: a player drills at an angle from beside the hole, so every scoop undercuts the far side, and the checks dug straight down. Try a tool the way a player holds it (from an eye beside the hole, aiming into it), not with ops placed from above (`TerrainEdits.MinRoof`).
- 2026-11-12: players stood still on the colony's floors on Glacier drifted 1-10 cm/s: the swept mover moves along the planet's up, tilted a little from +Y away from the pole, and `BlockPlayer` put the feet back on the floor straight up +Y. A position fix that undoes a move along up goes back along that same up (`GravityFrames.UpAt`), never along a world axis; try a change to standing with a player left still for 6 s on a tilted planet floor.
- 2026-11-14: a hosted (net) world on Glacier had no caves, metro or graded benches: the match reset dug them (`ResetSandbox`: `SandboxCaves`, and the metro of the city since removed) and then `OnMatchStarted` called `Map.RestoreProps`, which clears dug ground; offline the order hid it. Ground made at a world's start is cleared before it is made (`Map.ClearDugGround` in the fresh-world block), never after, and the server sends its log again after `MatchStart` (which clears a client's); try a start dig in a `--net host` window, not only offline (`cave N` reads it).
- 2026-11-14: a blueprint asked for in a cave came down on the world's top 26 m over the player: `ConstructWorld.Ground(q, near)` cast down from 60 m over the ground, which meets the cave's roof first. Under a roof in dug ground the ray starts under the roof over the point; try a spawn, a ghost and a `bring` inside a cave (`cave 1`, `spawnbp`).
- 2026-12-01: Tangle's gorge walls showed a sawtooth down every bench (Sean): a riser over a share of a 35 m step on a steep wall was 3-4 m across, under the ground mesh's 3-12 m cells past the nearest ring, so each edge zigzagged cell to cell. A shape with a sharp edge keeps it at least a few cells of the level it is seen at wide (`Planetoid.RiftRiserWidth`); try it in a `--window-shot` from a few hundred metres, not only the nearest ring.
- 2026-12-02: a planetoid copy given the ground as pit blocks "differed" though every column matched: `PlanetEdits.Digest` hashes cells in the order they were touched, and state by block touches them block by block. Compare grounds built different ways with `StateDigest` (by place); and a check that asks whether a column is still as built reads no `TerrainData` query (`Column`, `Height` answer from the dug columns first): use what `Touch` kept (`_orig`, the cell's void kind).
- 2026-12-02: after bulk went to 100 units a cubic metre (terrain brief C) a loaded bucket heaped its spoil as Material Bundles and a Militia Excavator tipped over slewing it: constants kept in units (the scoops' `MinLump`, lumps, bin sizes) had meant ten times the volume, and nothing had weighed a loaded arm. A change to a material's units a cubic metre or its kg a unit rescales every constant counted in its units and is tried through `--excavator-check`, `--haul-check` and the rig checks against main's logs.
- 2026-12-03: walkers on Tangle walked down a 4 m bench-cut ditch the zombies' fields called a wall (terrain brief J): the joined skin draws a sheer dug side as a ramp under a metre across, a 1.5 m field cell's middle fell half way down it, and two 2 m half-steps passed where one 4 m step wouldn't. A grid that samples dug ground at one point a cell snaps a cell straddling a face to its top or foot (`CurvedFlow.FaceSide`); and a ring of ops whose ends overlap is laid from the ground as it was before the first, or each cut's floor starts under the last one's.
- 2026-12-03: the planetoid's dug-face cache was flushed by every edit version anywhere, so a slumping wall made every ground query near the zombies rebuild its faces. A cache over dug ground is keyed by the versions of the chunks it read (`Planetoid.DugStamp`), never by one global count.
- 2026-12-03: the bucket ladder's spoil was deleted ("nowhere to throw it", 660 dirt a run) and its Ring Chute dropped 24 bundles: a fill under a spout was refused for burying the rig pouring it or a bundle already lying there, so every later lump spilled as another bundle, and a forced throw poured one lump and dropped the rest. A refused fill tries spots beside its own (`ConstructScoops.Fill`), a loose bundle under a lip doesn't stop a heap, and a throw that must empty a bin spills what no heap took; try a rig whose spout hangs over its own frame (`--wheel-check --rig ladder`) and grep its log for "nowhere".
