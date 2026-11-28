---
paths:
  - "Source/ShipDesigner/**"
  - "Source/Constructs/DesignParts*.cs"
  - "Source/UI/UiShipDesigner*.cs"
  - "Source/Render/ShipDesignerRenderer.cs"
  - "Source/Render/DesignThumbs.cs"
  - "Source/App/Program.ShipDesigner.cs"
  - "tools/ship-designer/**"
  - "docs/sandbox/SHIP-DESIGNER.md"
---

# Ship Designer: rules, and what went wrong here before

`Source/ShipDesigner` is one library compiled into the game and into the web designer (`tools/ship-designer`, WebAssembly). The rules
first (Karl, 2026-11-28, from a review of an outside refactor plan), then one dated line per past failure. A new lesson goes at the end:
date, what went wrong, why, the rule. Older Ship Designer lessons are in `constructs.md`, `render.md` and `tests-and-ci.md`.

## Rules

- **The designer and the game build from the same code: change both or neither.** The game's `DesignParts.*.cs` calls the same mesh
  builders and adds its own passes (`DesignParts.Rooms.cs` clips room shells and interiors with `ClipToHulls`, builds colliders from them,
  and takes lamp spots from `RoomInterior`'s glow). A change to how the designer page draws a room, a window or a hull is checked against
  those callers in the same change; otherwise the designer shows one ship and the game another. Grep every caller of a builder you change.
- **Every mesh-path static is reset in `DesignSession`'s `finally`.** `DesignScene.Holes`, `Light`, `RoomView`, `DesignClad.CladFitSize`,
  `CladCapped` and the `[ThreadStatic]` `ShipDesign.Exact` are mode flags set for one build. Add no new ones; if one can't be avoided, it is
  reset where the others are.
- **A cache key holds everything that changes the result.** `Laid`, `WrapLaid`, `Meshes`, `Parts` and the `Checks` key: a field that
  changes what is laid or checked goes into the key, and every static cache has a size cap.
- **JSON is for saving, loading and the page's answer, not for keys or drag ticks.** No new parse-and-reserialise of the design to build a
  cache key or to snapshot each `merge: true` drag tick; use the non-indented `ToJson(false)` where a copy is needed.
- **No new `System.Reflection`.** Serialisation is by hand with `System.Text.Json.Nodes`, so the web page trims cleanly.
- **Mirrors and pairs carry every tag.** A mesh copied by `Mirror` or `Pair` keeps its `Glows`, `Panes` and `Leaves` ranges, and a check
  that compares two pieces handles the case where only one of them is mirrored or paired.
- **Both axis layouts.** Stacked (tower) ships swap the along and up axes (`d.Box` is `[x0,x1,Z0,Z1,floor-h,floor]`). Code that indexes a
  box or a point uses `al = Stacked ? 1 : 2`, `up = Stacked ? 2 : 1`, as `DesignLightBars.RoomLine` and `DesignWindows.WindowSleeve` do.
- **A room out to the hull is its outer box, not `d.Box(r)`.** Checks of what is inside a room use `DesignScene.Outer` (and the hull
  edges for `ToHull`), computed once per room, not per sample.
- **Ids and references.** An editor op that creates something returns its id (`DesignEditor.LastId`); deleting a piece, room or body
  clears every `Link`, `Feed` or `CladFrom` that pointed at it (ids can be reused after a load). `CladFrom` is checked with `CanMatchClad`.
- **Hull shape caches are marked dirty.** Anything that changes `Stations`, a station's `Z` or `P`, or the rounded ends calls `Tidy()` or
  `MarkDirty()`; otherwise `Ring` (and everything reading the skin) keeps the old shape.
- **Checking a change to mesh, axis or mirror code:** try it by hand in the designer and in game, on a Stacked and a non-stacked design,
  with a mirrored and a paired body, on the biggest shipped template. Other fixes merge by CLAUDE.md's one merge rule. Edit speed is
  timed by hand (F9); add no self-test section or timing check unless asked.

## Lessons

- 2026-11-28: an outside AI's "phase 2" stopped clipping interior panels to the hull in `DesignScene.Json` only: the game's
  `DesignParts.Rooms.cs` still clipped them, so the designer and the game disagreed, and box rooms lost all clipping but their end walls.
  The same change set `HullSideOff` back from 0.08 to 0.015, undoing the 2026-11-27 fix for the shell showing through hull-side panels.
  A constant that carries a dated comment is a past fix: change it only with a picture showing the fault it fixed stays gone.
