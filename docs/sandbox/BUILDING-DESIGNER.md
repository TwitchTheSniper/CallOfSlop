# Building Designer

The sixth entry on the Designer hub (Main menu > DESIGNER > Building Designer). Buildings are drawn rooms first on storeys; their walls
grow round the rooms as solid blocks, 0.2 to 3 m thick, not as the Ship Designer's inner and outer skin. Design and choices:
the Building Designer analysis doc (https://claude.ai/artifact/A88XZE61uCQqAnnby6a5hW) and the briefs in the project files
(`building-designer/BRIEFS.md`). This file covers brief 1, the model and the screen; openings (brief 2) and the world body (brief 3)
come after it.

## Code

| File | What |
| --- | --- |
| `Source/BuildingDesigner/BuildingDesign.cs` | The design: storeys, wall defaults, rooms (with per-side overrides and roofs), Solids, doorways, stairs and ladders; JSON with `"kind":"building"` |
| `Source/BuildingDesigner/BuildingSolids.cs` | A design to solid boxes: one compressed grid on every box edge, filled by priority, cut by rooms, doorways and stair holes; prisms for pitched roofs, batters and ramps; greedy split into blocks |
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

## Checks

Rooms that overlap or whose walls nearly touch (move fix), walls with nothing under them above the ground storey, doorways past
a wall's end (fit fix), onto a drop or into the ground (remove fix), stairs inside rooms with a landing, spans over 9 m (warning),
and a walk check (as `BuildingWalkCheck`: a standing person from outside, stepping 0.55 m, through doorways and up stairs and
ladders; every room reached and stood in). The bill is the material's volume times its units per m3 from `Constructs/Extrusion.json`.

## Trying it

`--building-design-check [NAME|FILE|all]` builds the starts (Bunker, Watchtower, Garage, Warehouse hall, Barracks, Wall and gate,
Blank plot) or a file headless and prints the grid, blocks, timings, numbers, round trip and findings to `callofslop.log`
(`[building]` lines; exit code = designs with a fault). The window's `--sd-do` has `page building`, `bstart NAME`, `bstorey N`,
`btool NAME`, `bcut on|off|auto`, `bpick KIND ID` and `bview YAW PITCH DIST`.

## Not yet

Openings other than plain doorways (brief 2), the world body and plots (brief 3), slicing. Furniture, catalogue parts, lamps and
switches and the orientation cube are the Ship Designer's and not shown here yet.
