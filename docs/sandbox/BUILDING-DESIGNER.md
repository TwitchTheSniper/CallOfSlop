# Building Designer

The sixth entry on the Designer hub (Main menu > DESIGNER > Building Designer). Buildings are drawn rooms first on storeys; their walls
grow round the rooms as solid blocks, 0.2 to 3 m thick, not as the Ship Designer's inner and outer skin. Design and choices:
the Building Designer analysis doc (https://claude.ai/artifact/A88XZE61uCQqAnnby6a5hW) and the briefs in the project files
(`building-designer/BRIEFS.md`). This file covers brief 1 (the model and the screen) and brief 2 (openings); the world body (brief 3) comes
after it.

## Code

| File | What |
| --- | --- |
| `Source/BuildingDesigner/BuildingDesign.cs` | The design: storeys, wall defaults, rooms (with per-side overrides and roofs), Solids, doorways, stairs and ladders; JSON with `"kind":"building"` |
| `Source/BuildingDesigner/BuildingSolids.cs` | A design to solid boxes: one compressed grid on every box edge, filled by priority, cut by rooms, doorways and stair holes; prisms for pitched roofs, batters and ramps; greedy split into blocks |
| `Source/BuildingDesigner/BuildingOpenings.cs` | Openings cut through their wall, their dress prisms, lintels, roof rings and the pieces that fill them |
| `Source/BuildingDesigner/BuildingMesh.cs` | One merged mesh: faces between two filled cells are dropped; board-marked concrete bands; the block joints as lines |
| `Source/BuildingDesigner/DesignBuildings.cs` | The starts, the materials (Extrusion.json), the numbers, the checks and their fixes, the walk check, `--building-design-check` |
| `Source/App/BuildingDesignStore.cs` | `buildingdesign.json` (the open design) and the `BuildingDesigns/` folder |
| `Source/UI/UiBuildingDesigner.cs`, `UiBuildingDesignerYard.cs` | The screen and the 3D yard (drawn by the Ship Designer's renderer) |

## The rules it follows

- **Walls are derived.** Each room side has a wall of the room's (or the design's) thickness, outside its floor rectangle. A room
  drawn a wall's thickness from another shares that wall (the yard snaps a drawn edge to the neighbour's face, or to its face plus
  the thickness). Boxes that overlap fill the same grid cells, so a shared wall is one mass, never two faces at one plane.
- **Outside only:** parapets (flat roofs nobody stands on), the plinth band and the batter (ground storey) go only where no room or
  room wall is just past the wall. A batter is a wedge, mitred at corners and stopped square at doorways.
- **Floors and roofs** are flat blocks, the room grown by its walls. Roofs: Flat (with parapet, the default), Mono-pitch, Gable (a
  0.2 m fascia and a prism over the slab), Thrown slab (overhangs every side).
- **Footings** run under every wall no lower room carries, `FootDepth` down and `FootOut` wider each side. Storeys under the ground
  are allowed (Add below ground).
- **Stairs** are 1.75 m wide and climb 3.5 m in 12 steps (more steps for a taller storey, never a rise over 0.25 m); the slab over
  them is cut. Ladders are 0.9 m.
- **Snap** 0.25 m, or the 2 m module.

## Openings (brief 2)

The Opening tool (D) cuts the kind picked under the tools; Inspect changes any of them. Each is a hole through the wall's block,
its reveal the block's own faces (no sleeve), never wider than what fills it.

| Kind | What it is |
| --- | --- |
| Doorway | A plain hole from the floor, out past the plinth |
| Door | A doorway with a leaf at the inner face, the middle or the outer face |
| Vehicle door | 2.5 to 12 m: a roller shutter (box inside over the hole) or a sliding leaf on a rail inside |
| Window | On a sill; glass at any depth, the frame width slider, a sill that falls 15 degrees outside the glass (at most 15 cm) |
| Slit | 8 to 30 cm wide outside, splayed in to the room's face: a person shoots out, a body doesn't fit |
| Socket | A well cut in from the outer face, any size in 0.1 m steps (as sized sockets), with a blanking cover; deeper than the wall is a warning with the fix "Thicken this wall" |
| Casemate | A gun's hole at the room's face opening out to a wide mouth, with a stand-in mount (a Weapon Designer casemate is picked by name; brief 3 fits the real one) |
| Pass-through | A hole lined with a steel sleeve 2 cm proud of each face, sized for a chute, roller run, belt, pipe or cable |
| Roof ring | (Roof ring tool, G) a turret ring in a flat roof or thrown slab, 1 to 8 m in 0.1 m steps, over a square hole whose corners stay under it |

A hole wider than 2 m (`BdDoor.LintelSpan`) gets a lintel block over it, through the wall and bearing 30 cm each side, 0.3 to 0.9 m
deep (a Checks note; a warning when there is no room under the ceiling). A batter is opened over each opening's outer width and
height only, so it carries on under a window's sill and over its head. The dress that isn't a box (splays, sloped sills) is a prism
that draws only the faces that don't lie on the grid's mass (`BdPrism.Hide`).

## In the world (brief 3)

`Source/BuildingDesigner/BuildingBlocks.cs` and `BuildingBody.cs`. A building in the world is one anchored body of block parts:

- **Blocks are named run-time parts** (`ConstructPartDef.IsNamedRuntime`), their name their key, every length whole millimetres in the
  part's frame: `Building Block (box MAT KIND SHADE x0 y0 z0 x1 y1 z1)` for each box of `BuildingSolids.Blocks`, `(prism MAT KIND SHADE x y z ...)`
  for a block that isn't a box (a batter, a gable, a splay: 4 to 16 corners), `(piece HEX GLASS x y z ...)` for a frame, glass, cover,
  liner, mount or ring segment, `(door HEX 1|2 AXIS AMOUNT px py pz x0 y0 z0 x1 y1 z1)` for a leaf that swings (degrees) or slides (mm): an event
  door, F opens it, and `(peg)`, a plot's anchor. Each sits at its corner rounded to the centimetre (a part's place travels in cm), the
  remainder in its key. The same key is always the same def; keys go on the wire (HullLoft.Write/Read) and in saves (ConstructParts.Find).
- **Numbers by volume from `Constructs/Extrusion.json`**: mass (units a m3 times the unit's weight), health a m3, armour a cm of the
  thinnest side to the row's most, and its class's depth rule (stopPerM). Pieces are thin steel (glass where they are glass).
  Footings are foundations, so the body is anchored. A box collides as its box; a prism or shaped piece as its hull (the hidden box
  round it stands for nothing in collision: `HullCovers`).
- **The body** (`BuildingBody.BuildSteps`, from `ConstructBuild.Blueprint.BuildingJson`): every part at its place, then a weld between
  every two parts whose bounds touch (within 6 mm); one touching nothing is welded to the nearest. The held spawn builds it in slices and
  sets the ground storey's floor (y 0) on the ground: slab and footings go below it (`ConstructBuild.LowOf`).
- **Plots** (`BuildingBody.ToPlot`): the built body's parts all become ghosts (`ConstructPlans`, up to `ConstructPlans.Max` = 4096 since
  protocol 587, a u16 on the wire) and a peg at its corner holds it. A block fitted where its ghost is takes the ghost off (Settle).
- **Breaches**: a block shot to nothing on an anchored building leaves rubble and a ghost where it was (`BuildingBody.Breached`, from
  `ConstructWorld.DamagePart`); fitting a new block repairs it. Damaged blocks show the hit marks every part does.
- **Creative**: the Designs tab lists the saved buildings under Buildings: the name places it whole, Plot as a plot. The client sends
  the design's text in the ship design's spawn (`CActKind.SpawnDesign`, the part-built name `"plot"` for a plot); the host tells a
  building by its kind.
- **Measured** (`--building-body-check`, container): the starts are 89 to 372 parts; a world tick with the Warehouse hall standing is
  0.005 ms on average, 0.04 ms at worst (Bunker 0.35 ms); a whole Full is 10 to 45 KB, a plot's 8 to 34 KB.

## Checks

Rooms that overlap or whose walls nearly touch (move fix), walls with nothing under them above the ground storey, openings past
a wall's end (fit fix), taller than their room, overlapping in one wall, a socket's well deeper than its wall (thicken fix), ways
through onto a drop or into the ground (remove fix), roof rings in a pitched roof, under a room or off the roof, stairs inside rooms
with a landing, spans over 9 m (warning),
and a walk check (as `BuildingWalkCheck`: a standing person from outside, stepping 0.55 m, through doorways and up stairs and
ladders; every room reached and stood in). The bill is the material's volume times its units per m3 from `Constructs/Extrusion.json`.

## Trying it

`--building-design-check [NAME|FILE|all]` builds the starts (Bunker, Watchtower, Garage, Warehouse hall, Barracks, Wall and gate,
Blank plot) or a file headless and prints the grid, blocks, timings, numbers, round trip and findings to `callofslop.log`
(`[building]` lines; exit code = designs with a fault). The window's `--sd-do` has `page building`, `bstart NAME`, `bstorey N`,
`btool NAME`, `bcut on|off|auto`, `bpick KIND ID` and `bview YAW PITCH DIST [X Y Z]`.

`--building-body-check [NAME|all]` builds each start (or a saved building) as a body on the Proving Ground headless: parts, footings,
anchored, the worst tick, a joined client's copy, every name read back, a wall block breached and refitted, then a plot: its ghosts on a
client and through a save's PLAN bytes, three blocks fitted at their ghosts (`[buildingbody]` lines; exit code = failures). In a window,
`--window-shot OUT.png --design building:NAME[:plot]` places one in front of the player.

## Not yet

Slicing blocks into what a works makes (brief 4: a block today is a whole run of wall, up to tens of metres); fitting blocks
by hand or crane (brief 5: today a ghost comes off only when a block lands exactly on it); the casemate's real mount, a socket's real
module socket and a real turret ring (stand-in pieces now); digging the ground under a building (brief 7); round sockets. Furniture, catalogue parts, lamps and
switches and the orientation cube are the Ship Designer's and not shown here yet.
