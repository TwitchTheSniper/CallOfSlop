Robot shells, Ship Designer pieces and the checks: code map (read only, nothing changed)

**1. Decided rules and numbers (from memory notes)**

Spider saboteur shell (Karl, 2026-11-30). Concept and mock-up only, no code yet:
- **Frame:** frame 5 in Shells.json, scale 0.2 (0.25 m body, 0.6 m span), Tiny pod, damage 2.
- **Slots:**
  - back: Cutter Laser
  - legs: 3-leg banks
  - arms: stinger limbs
- **Grip against pull:** 4 g on steel, 1.5 g on rock.
- **Cutting:**
  - A ring cut makes a 0.3 m hole in about 50 s on plain skin.
  - The kerf leaks through `CfgKey.Hole`, then the plug blows out.
  - Rule: never cut a hole under the drone. The laser rides a telescoping boom, cutting 0.41 m ahead of the nose.
- **Stinger:** cuts cables, shorts machines, punctures suits.
- **Walking:**
  - Crawls on floors, walls and ceilings, darting up to about 1.5 m/s.
  - At a convex edge: stop, swing to the new face at 9 rad/s, then go on.
  - In zero g: magnetic feet.
- **Open, with no lean:** 8 or 6 limbs, cut time, plug blow-out, real cut holes in Ship Designer skin (new work), suit puncture.
- **Second version in the mock-up:** Punch, a pneumatic ram that punches 24 holes. It still punches under itself, against the cut rule; moving the ram onto the boom was offered, not agreed.

Service network (Karl, 2026-11-30, concept only):
- **Shells:**
  - Only Service Shells use it; people never crawl.
  - Shells act on their own only when a free NPC crew member runs them; otherwise they wait for a player to link in.
- **Cables:** the network routes the ship's power and data cables. They run on wall-edge brackets every 0.5 m, never in trays.
- **Cabinets:**
  - A cabinet's back always faces the network.
  - Each column gets power and data from a plug panel in its rear hatch.
  - The plinth spine carries air, water and fuel only.
- **Sizes:**
  - 0.22 m duct gauge.
  - Keel crawlway 0.8 m high, with the rail on the port side.
  - Riser rungs every 0.25 m.
  - Where the network crosses a door: a sill duct with a flap valve.
- **Display:** a Service layer in Plan; shells off-screen are drawn as dots on edges.
- **Leans:**
  - Power board column: a breaker panel for its stretch of wall plus a shore inlet (role still open).
  - The logistics tube needs its own gate at a bulkhead.

Hull cabinets (concept only):
- 0.5 m columns, fronts on a 1.9 m head line.
- Standard depths 0.3, 0.45, 0.6 and 0.75 m, with 50 mm clearance to the hull.
- Columns are placed one by one, not dragged as a run.
- A Shell bay column holds Micro pods, a Tiny pod and a spares bin.

Docks (PR 259, merged):
- Linking unclamps the docked shell.
- Only F on a free dock, from inside the shell, clamps it back and returns you to your body.

**2. Shell code**

`Constructs/Shells.json` (format `call-of-slop-shells/1`):
- `slots` order is the wire order: head, back, leftArm, rightArm, leftLeg, rightLeg.
- `modules` (kinds head, pack, hopper, hand, drill, tool, leg): a module's index is a wire and save byte, so new ones go at the end.
- `frames`: a frame's index is its wire byte, so new ones go at the end. Today:
  - 0 Standard, scale 1
  - 1 Mining, 1.5
  - 2 Half, 0.5
  - 3 Construction, 2.8
  - 4 Service, 0.1
- Frame keys: `name`, `part`, `scale` (0.5–3 per the file's comment, though Service already uses 0.1), `speed`, `damage`, `lift` (0.1–10), `sit`, `jump`, `climb`, `jobs`, `slots`, `fixed`, `fold`.
  - `fold` has hip, knee, bend, the shoulders, the elbows, head, drop, shift and height.

`Source/Constructs/ShellFrames.cs`:
- Types `ShellModule`, `ShellFold`, `ShellFrame` (`Allows`, `ModuleFor`, `Find`), and `ShellFrames` with `SlotCount=6`.
- Methods: `All`, `Of`, `ScaleOf`, `JumpOf`, `ClimbOf`, `FrameOf(def)` (matches `part` by name), `Parse`.
- Kit storage: the fitted modules are hidden settings `CfgKey.ShellKit0..2`, read and written by `ReadKit`/`WriteKit`; `Fit`, `Refit`, `FitRefusal`.

`Source/PartKit/Generators/ShellParts.cs` (output in `Constructs/Parts/Shells`):
- Shell bodies: `Shell()`, `HalfShell()`, `MiningShell()`, `ConstructionShell()`, and `ServiceShell()`.
  - `ServiceShell()` draws the robot at full size and scales its boxes by 0.1, growing any box thinner than 16 mm to 16 mm.
  - Each body has `"shell":{"body":true}`, a channel setting and a `bottom` socket.
- `Chair()`: the Shell Control Chair, with `"shell":{"range":3000}` and `Range = 3000`.
- `Module(...)` and `ToolArms()` make the modules; `Spare(...)` the spares.
- Pods: `PodSizes` = Tiny (half 0.35, depth 0.55), Small (0.62, 1.0), Medium (0.95, 1.5, a bin of `HopperUnits` 5400).
  - `Pod(z, flush, k)` makes each size bolted-on and flush.
  - `Pods()` adds Micro as a Tiny pod at `MicroScale = 0.3`.
  - The description text switches on `z.Class`.

Pods and docks:
- `Source/Constructs/ConstructShellPod.cs`:
  - `ShellPodDef`: Class, Half, Top, Depth, Flush, Scale.
  - `ClassNames` = Micro, Tiny, Small, Medium, Large, Huge.
  - `ClassHeights` = 0.3, 1, 2, 5, 15, 30 m.
  - `ClassOf(frame)` = `PlayerHeight * scale` against those heights. `Fits` is class <= pod class.
  - Also `Parse` (the `shellPod` key), `StandFeet`, `InFrame`, `Store`, `TakeOut`, `Stand`, `Release`, `Pose`.
- Rendering is `Source/Render/ShellPodRender.cs`; the game side is `Game/GameShellPod.cs`.
- The wall dock is `CrewFittingsParts.cs` ("Robot Shell Dock", `DockHalf=0.43`).
- `ConstructShell.cs` has `Find`, `DockHolds`, `Docked` and `Wakeable`, and `ConstructEdits.ClipOnDock`.

Linking and wearing:
- `Game/GameRobotShell.cs`:
  - `ShellLinkSeconds = 2`, `ShellCheckEvery = 10` ticks.
  - `SandboxShellChair`, `ShellEnter` (sets `p.ShellFrame`, `ReadKit`, `Refit`), `ShellReturn`, `ShellBroadcast` (sent with `Msg.Shell`).
- Also `GameShellWear.cs`, `GameShellGantry.cs`, `GameShellHopper.cs`, `GameShellStandIns.cs`, `GameSandboxShells.cs`.

Movement:
- `World.cs`: `BodyScale`, and `Body(in MoveState)` is a `BodyScope` that sets the capsule radius and height from `ScaleOf`.
- Step height and mantle reach stay a person's; jump and climb come from the frame.
- There is no surface or wall walking and no magnetic feet anywhere yet. A spider needs a new movement mode, an up vector per player (the `Sim.RideUp` path is the nearest existing hook), and that is a protocol bump.

Rig rendering:
- `Render/ConstructRenderShellRigs.cs`, `ConstructRenderShells.cs`, `ShellFittedLooks.cs`, `LegAnimator.cs` (hock for digitigrade legs).
- `ShellKitNodes` and `ShellModuleNodes` assumed, not looked at.
- A 6- or 8-leg rig is new work in `LegAnimator` and the rig code.

Holes:
- `CfgKey.Hole` today is only the lift cell and fluid tank leak: `ConstructLift.cs` around lines 277–481, and `ConstructFluid.cs:621`.
- Real holes in parts are `Source/Constructs/HullHoles.cs`: a run-time part `Holed (BASE | tunnels)` with at most 4 holes, sent by its key.
- `ConstructBreach.OpenHole`/`Seal` cut 1.1 x 2.1 m holes; `ConstructBores.Cut` makes square tunnels, queued in `ConstructWorld.HolesWaiting` every 12 ticks.
- Air in rooms is `DesignParts.Air.cs` and `ShipAir.cs`.
- Real holes in Ship Designer skin are new work, as the open questions say.

**3. Steps to add**

A new shell frame:
1. Add the part in `ShellParts.cs` (a new `XShell()` method, yielded where the other shells are). For a tiny shell, follow `ServiceShell()`: draw at full size, then scale.
2. Run `--gen-parts Shells --check` (generator name assumed to be "Shells", not confirmed).
3. Add any new modules at the END of `modules`, with their parts.
4. Add the frame at the END of `frames`, with `part` matching the part's name exactly, plus `fold`, `sit`, `lift`, `jump`, `climb`.
5. Its pod class follows from 1.8 x scale: 0.2 makes 0.36 m, which is Tiny (the note's choice; Micro holds 0.3 m at most).
6. Rig drawing: `LegAnimator` and the rig renderers if the body plan is new.
7. A new module kind means a new value in `ShellModuleKind` and its handling in the parse code.
8. If movement or anything sent changes, bump `ProtocolVersion`.

A new dock (pod) size:
1. Add a row to `PodSizes`, or a scaled one as Micro is, in `ShellParts.cs`, and add its `z.Class` case to the description switch.
2. A new class also goes into `ConstructShellPod.ClassNames` and `ClassHeights`. Those are matched by name only, so the parse accepts the new name.
3. Check `ShellPodRender` with the new `Scale`.
4. A wall dock instead is `CrewFittingsParts.cs`.

A new Ship Designer piece kind:
1. Make a `PieceKind(Name, Group, Where, Socket, Needs, Desc, Draw)`.
   - A room item is a `Fur` row in `DesignFurnishings.All`: socket "seat", "any room"; `Wall` backs it onto the wall; `Store` maps it to a game shelf part.
   - A skin item goes in `DesignFittings.Kinds` (plus its `Footprint`), or a new `DesignX.cs` with its own `Kinds`.
2. Spread it into `PieceKinds.All` (`PieceKinds.cs` around line 156), and add any footprint or opening in `PieceKind.Footprint`/`Opening`.
3. Game side: register its function in `DesignParts.Pieces.cs` `RegisterPieces` via `k.Piece(name, ...)`. A piece with a mesh is a solid element automatically.
4. The web designer picks it up through the catalogue: `DesignSession.cs:196` sends every kind (`CAT.pieces`).
   - Exterior lists sockets other than seat and interior; Fit out lists seat, window and interior.
   - Only special UI needs `tools/ship-designer/wwwroot/index.html` edits, as the light switch needed 10 lines.
5. The game editor's matching code is `UI/UiShipDesignerPanels.cs`; thumbnails are `Render/DesignThumbs.cs`; docs go in `docs/sandbox/SHIP-DESIGNER.md`.
6. The light switch (#941) is the template; its commit touched 14 files, including `ShipDesign.cs`, `DesignScene.cs`, `DesignCheck.Gaps.cs` and a protocol bump.

**4. Plan view**

There is no layer system. The Plan (Interior tab) has only the checkboxes `pgrid` Metre grid, `plabels` Room names, `phull` Hull and `pperson` Person for scale (around `index.html:2267`), plus the views Cutaway, Top, Whole and Solo. A Service layer would be a new checkbox on both the page and `UiShipDesignerPlan.cs`, with data from `DesignScene.PlanOf`.

**5. Ship Designer rules (`.claude/rules/ship-designer.md`)**

- The designer page and the game build from the same code: change both or neither, and grep every caller.
- Every mesh-path static is reset in `DesignSession`'s `finally`; add no new ones.
- Cache keys hold every field that changes the result, and every static cache has a size cap.
- No JSON round trip for keys or drag ticks; no new `System.Reflection`.
- `Mirror` and `Pair` carry every tag (Glows, Panes, Leaves).
- Handle both axis layouts: `al = Stacked ? 1 : 2`, `up = Stacked ? 2 : 1`.
- Inside a room, use `DesignScene.Outer`, not `d.Box(r)`.
- Deleting something clears every `Link`, `Feed` and `CladFrom` that pointed at it.
- Shape changes call `Tidy()` or `MarkDirty()`.
- Try mesh changes by hand on a Stacked and a flat design, a mirrored and a paired body, and the biggest template.
- A change to a room's shell, a socket's cut or a piece's mesh runs `--design-check FILE --gaps` on Karl's designs and New Horizon, before and after.
- A pod or piece that reaches down to a floor takes its depth from the room over it (`HatchWellDepth` is the example).

**6. Checks**

- Ship Designer: `--design-check [NAME|FILE]` with `--gaps`, `--air` or `--lift-ride`; code in `Source/DevTools/DesignCheck*.cs` (Walk, Stores, Systems, Doors and others).
- Parts: `--gen-parts NAME --check`, `--check-construct-parts`.
- Shell self-test sections: none found here; list them with `--selftest-list`.
- CLAUDE.md: no new tests unless asked; a wire change bumps `ServerBrowser.ProtocolVersion`.

STATUS: done, read only.