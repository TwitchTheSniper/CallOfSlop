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

## Not yet

The world body and plots (brief 3; openings' pieces become real parts there), slicing, round sockets. Furniture, catalogue parts, lamps and
switches and the orientation cube are the Ship Designer's and not shown here yet.
