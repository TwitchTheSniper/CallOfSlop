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
- **A cache key holds everything that changes the result.** `Laid`, `GlassLaid`, `CanopyLaid`, `Meshes`, `Parts` and the `Checks` key: a field that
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

- 2026-11-28, Karl's two lighting faults that earlier threads left in place:
  - In his words: "I told it there was a light source which didn't make any sense, and it stayed. I
    tried to get the bars to have light coming from the whole bar and it stayed the same." Two threads called each fixed from their own
    reading of the code (PR 736: "the game already covers this") and never saw it on his PC. A lighting fault is fixed when a picture
    from the game at the spot he named shows it gone, not when the code looks right; a stray light is traced to the lamp that makes it
    (which element, which part) before anything is changed. Known suspects for "not the whole bar": a strip lamp's cube shadow is cast
    from its middle point (`LampShadows`), so its lit shape is still a point's; only the nearest lamps light (`ConstructLamps.LampsLit`, 32 until 2026-11-29),
    so a long bar's far segments drop out; and a bar's lamps stop at `MaxBarLamps`. A bar's light is a row of 1.8 m lamps
    (`ConstructLamps.StripSpacing`, `DesignLightBars.Lamps`), each lit from its nearest point since PR 736, made apart from its glow
    mesh, so changing a bar's glow or material never changes how its light falls.
- 2026-11-28: an outside AI's "phase 2" stopped clipping interior panels to the hull in `DesignScene.Json` only: the game's
  `DesignParts.Rooms.cs` still clipped them, so the designer and the game disagreed, and box rooms lost all clipping but their end walls.
  The same change set `HullSideOff` back from 0.08 to 0.015, undoing the 2026-11-27 fix for the shell showing through hull-side panels.
  A constant that carries a dated comment is a past fix: change it only with a picture showing the fault it fixed stays gone.
- 2026-11-28, interior lighting (gathered from the lighting threads of 2026-11-21 to 11-27, before Phase 3's room lights). Each line was
  a fault Karl saw; a new lighting scheme for designs keeps every one of them fixed:
  - Lamps shone through walls (PR 455 gave them cube shadows; the lab's shadowless live lamps leaked into the next room the same way). A
    light without a shadow is confined to its room in the shader (its room's box, or the box plus its open doors), not only culled: a
    lamp culled to the eye's room still lights the far side of that room's walls, which are the next room's walls.
  - Rooms were lit like day with no lamp on (PR 450, `RoomShade`): the sky's ambient is occluded inside. Fewer or no lamps must leave a
    shut room dark, not fall back to ambient.
  - Strips lit as bulbs: a hot spot on the ceiling a strip hangs from, and a round spot on the wall beside a bar, for the baked light and
    again for the live lamps (PR 736, then Karl in the lab: "lights still coming from single source in bar"). Strip light faces into the
    room (Lambert, x2) and is a line along the strip (closest point on the segment). A room-sized aggregate must not bring back a point
    look: what a bar lights near it still reads as a line.
  - "Looks like a horror movie": only the nearest 8 lamps lit, the rest of the room black; and Karl (11-21) asked that a room's light not
    change with where he stands. A room's light comes from all its lamps whatever the eye's place, a room seen through an open door is
    lit too (graph from the eye's room, not the eye's room alone), and a lamp's rank in the order moves smoothly (`ConstructLamps.HideEase`),
    never popping in or out.
  - The cloud's software renderer measures nothing (PR 762: 1046 to 451 ms there; Karl's GPU took 10 ms on constructs, lit overdraw times
    every lamp). Light cost is measured on Karl's PC (F9, the "Constructs" GPU pass) aboard his Zero Day copy, before and after.
  - The lab is not the game: three.js numbers (the rectangle light's 0.35/(length x width), its exposure) don't carry over; the game's
    own `Lighting.Glsl` and `ConstructLamps` constants do. Check a lighting change in game, not in the lab page.
  - Light bars and ceiling strips glow unlit in the designer page and in game alike; the game's lamps come from the same glow mesh
    (`DesignParts.CeilingLamps`, `DesignLightBars.Lamps`), so a change to the glow mesh moves the lamps too.
- 2026-11-29: the ground showed through where a nacelle's arm met it (Karl's Zero Day copy): `HullJoin` slid each end-ring point along the arm onto the skin but took a line as a miss when its far end (up to 22 m on) was outside, which it always is past a slim pod, so the arm's end fell back to the nearest skin point and stopped short of the mouth's hole, which is cut straight along the arm. A cast onto a skin walks the line in steps to the first crossing (`HullJoin.SkinCross`), never judges by the far end alone; a hole and the wall round it are laid by the same rule.
- 2026-11-29: the first `--design-check --gaps` runs found three faults nobody had seen: a 6 cm slit between a cargo hatch's two leaves
  (the sky through it from the hold), a hole cut for a riser in a room's floor that also opened its ceiling (`Keep` tested a hole's plan,
  not its height), and a 10 cm slot across each doorway from a box room into a room out to the hull (the hull shell's floor stopped a
  wall's thickness short, so with the wall cut away nothing closed it). A change to a room's shell, a socket's cut or a piece's mesh runs
  `--design-check FILE --gaps` on Karl's designs and New Horizon before and after, and a new finding is looked at, not explained away.
- 2026-11-29: the next `--gaps` pass found four openings cut to the wrong shape, each the room's box standing in for the wall the player sees: a cargo hatch in a hold out to the hull had its door at the box's side, so only wall cells within its half of that line were cut (the hatch walled over at its top, bare skin under it), and it was cut from the floor though the hatch sits high in the slope; a hatch into a box room had one well depth on a tilted skin, so its upper side stopped short of the wall and the void showed over it; a hull window's cut, 5 cm wider than its glass for a box room's sleeve, left a ring of bare skin in a room whose wall is the skin; and a window near a room's end cut the end wall too. A cut follows the surface it opens: a room out to the hull's walls are on the skin, a tilted well ends on the wall on a slant (`CargoWellSlant`), and a door or window cuts only cells on its own wall. Stacked rooms out to the hull are broken before this (`Outer` widens a stacked room's up axis); untested here.
- 2026-11-29, walk faults on Karl's cockpit-window Zero Day: the walk check routed round a lift's well inside the room's box only, so the way past it on the skin's side of a room out to the hull was refused and it walked into the well (the floor was there: `Outer`); a door the designer put at its wall's middle opened beside a 2 m lift's well with 35 cm to pass it (designer-placed doors now slide off riser wells, `OffRisers`; a door the player slid there is warned about); and on Ship keys with no mouse aim the nose was held at a pitch rate of nought only, with no integral, so full lift on Shift tipped it 21 deg and W then sank it 1.4 m (now it comes level when not pitched, as Level says). A check or a placement that asks where a person can be in a room out to the hull uses its outer box or `Edges`, never `d.Box`.
- 2026-11-29: the boarding hatch drew its kit's fixed 2.2 m well, ladder and stowed drop, made for a hatch a deck's height under its room; in the Gleaner's airlock (floor 0.75 m over the belly, as New Horizon's) it stood 1.5 m up in the room as a tall dark box. A piece that reaches in to a floor takes its depth from the room over it (`DesignScene.HatchWellDepth`, as `RampDepth` does for ramps), the designer and the game alike, and its mesh key carries the plans.
- 2026-11-29, Karl's cockpit-window Zero Day under `--design-check`: a weapon mount's trunk (0.6 m on a PDC socket, 1 m on a Turret ring M) ran its full depth in whatever lay behind the skin, so in a room out to the hull it stood half a metre into the room (it did before the PDC went bare: the gun's reserve only began past the trunk). A mount's trunk now stops short of the first room straight in (`DesignScene.TrunkDepth`, as `HatchWellDepth` stops a well), and the game's split mount takes the same depth. In the same run, "no collider" listed every element with no hull, light switches and door leaves among them, though they collide as their boxes: the check now names only what meets nothing and isn't meant to. And a design made before PR 860 fails its sortie for want of Lift and Retro drive pieces (no lift, or a 470 m drift off the proving ground); the check now says so, and it is the design that needs them.
- 2026-11-29: Karl's Zero Day had hull windows opening into the Mess from the Corridor ("on the other side"): the room-wall `HullWindow` was laid out from its room's wall to wherever the skin was, so a window on a wall with another room behind it lay on that room's skin and opened through it. It went (windows are pieces placed in the Hull and Plan views); placing one from a wall walks out to the skin and refuses when another room's box is crossed (`DesignWindowPieces.SkinOut`), and a Window piece finds its room by its outer box (`Outer`), since a room out to the hull reaches past its box to the glass.
- 2026-11-29: six of the 20 blank hulls (PR 878) had bodies floating free (tanker tanks, lander skids, picket fin, survey antenna, tug outriggers, colony drums), found by Neon in trial 19, not by Claude or the checks: they were placed by eye against `hw`, and `Oval(n)` with an even n peaks at cos 18 deg (6 points) or 12.9 deg (8) of `hw`, so "flush" left 4-15 cm of air; vertical gaps were simply miscounted. A start's bodies are joined by overlap of 0.2 m or more, never edge to edge, and `--start-pictures` now prints each body's reach into its neighbours and FLOATS when a ship splits into groups.
- 2026-11-30: no design's seats could be sat in (Karl, the Gleaner's bridge): `ClipHulls` kept each piece out of the rooms, whose keep-outs start 3 cm over the floor, so a seat, console or bunk standing on the floor kept only a 2 cm slab of its feet as its collider, and the look's ray (and a person) went through the rest. A fitting on a room's floor (socket "seat" or "interior") is kept out of the openings only; a change to piece colliders is tried by aiming at the piece (the look finds it) as well as by `--design-check --walk`, which now walks round fittings.
- 2026-12-01, Karl's nose windows and busy cladding: a window on a 55 deg nose was placed level (`Where` takes its normal from the ring only), so its glass was cast up to a skin that fell away past its 0.8 m reach and its frame stood off as a shelf; windows now lie on the skin's slope fore and aft (`SkinRun`) and a skin turned past `MaxWallRay` from the room's wall is cast along its own normal. The trimmed cladding round an opening was laid as 5 cm runs merged straight across the profile's creases, so a band laid as one cell (a nose's terminus row) drew chords inside the hull and showed bare, and each trimmed cell was seamed all round, so the seams radiated from a porthole as cracks. Trimmed cells are traced by marching squares on a grid with a line on every crease and ring, and neighbours join as one plate. And a run's outward normal was judged against the whole run's middle height, so the low front of a sloping nose laid its plates under the skin: judge out from the ring's own middle at that z. Check cladding with a tinted render of the cladding against the skin, not by eye on a grey ship: bare skin and plates look alike.
- 2026-12-01, Karl's Grafter: a raked nose window had its bridge's ceiling lining and panels across its upper half, and roof windows cut nothing at all. A room out to the hull bends its ceiling down onto a sloping skin, and window openings only cut wall cells (a room's glass alone cut the ceiling); a window looking down into a room was skipped (`face == up`). Windows now open a bent ceiling where the skin is under their head, roof windows get a ceiling opening (`CeilingWindow`, q[6] = up, q[9] its half along), in the shell, the interior panels and the box rooms' sleeves alike. Check a window change with `--design-check FILE --gaps` before and after: an opening a few cm wider than the glass shows bare skin at its edge.
- 2026-12-01, Karl's Grafter (a small ship): the service network's ducts and port flaps stood in a doorway and through walls. The mesh was kept out of rooms by its centreline alone with a 2 cm margin, so a run along the wall two rooms share stood half its width in each, and a run in a wall's thickness showed where the doorway cuts that wall; the port went at the wall point nearest the run, often the doorway. A run is kept out by its whole section, past each room's lining and out of every doorway (`DesignService.OpenSpace`), and `--design-check --network` counts what still shows. The same ship's Shell bay was 4 m from the only run, so nothing was reachable: a nook joins at a room's reach.
- 2026-12-02, Karl's Grafter after PR 1047: two dark strips still crossed the raked nose window, and a tall window on the hull's step showed a grey plate. The end wall's top row over the window's head and one ceiling slice that ran on past the head (kept by its middle) were both bent down onto the skin across the glass; a ceiling slice now ends where the skin rises past the head, and wall cells over the head go where the skin there is under it. The step window's glass lay wholly beside its room's box, so its opening, clamped to the box, was nothing: in a room out to the hull it is cut on the glass's plane within the outer box (`DoorsOf` takes such windows by `Outer`). `--gap-trace` from outside through the glass names what lies across it; a window shot (`--window-shot --design FILE --do "inside helm X,Y,Z LX,LY,LZ"`) runs in about 4 minutes in the container.
- 2026-12-02, Karl's Grafter: roof and nose windows drew no glass and a side window a sawtooth half pane, and the step window still showed a grey plate. The glass mesh is sized by the looks' glass vertices, but `AddLook` filtered by glass only in a look that had some, so a hull band's whole skin went in first and cut the windows after it short; and the step's lining slice was kept by a middle past the window's side. A sized buffer's filler skips what it didn't count (a look with no glass adds nothing to the glass mesh), and a window facing along the ship splits the hull shell where the skin crosses its sides (`HullShell`). Try glass with a coloured pane (alpha kept below `GlowLow`: 192 and over is drawn as a lamp's glow, in the opaque pass) before reasoning about its lighting.
- 2026-12-02, Karl's Grafter after deleting and re-adding the bridge: the step window still showed a dark strip over its aft part. Its glass sits recessed ~20 cm in x behind the sloping step, and the opening's span across the ship was taken from the glass's own corners, while the lining's cells are kept by their own x near the skin, so the cut sat 5-10 cm along the slope from what the glass looks through and the next cell's 10 cm edge (cut straight across the ship) stood behind the glass. A window beside a room's box on a sloping side wall takes its span from its corners carried out along its normal to the lining's faces (`DesignWindows.LiningSpan`), and the slice splits at its sides use the same probe x (`Edges` + 3 cm), not the skin. Check from outside with `--gap-trace` along the glass's normal, at its middle and near each side.
- 2026-12-03 (brief F review): making the Turret Ring a real part (`Element.Real`) dropped the designer trunk that stopped short of rooms, so a ring over a room hung its 0.6-1.5 m trunk from the ceiling (Courier Skiff's Cabin). A real part can't be cut: `PieceWeapons.Reserve` now holds a mount's or ring's part under the skin, the checks warn when a room clips it and room fill keeps clear; check every shipped design's warnings when a designer piece turns into a whole game part.
- 2026-12-04, Sean's wrapped windows: one touching another window (or its own mirror) was laid as its share of a flat merged window over its wrapped hole ("hide the square original location"), and its frame stood in combs where its edge ran onto skin seen edge-on (a roof from a side window). A wrapped window stays out of `WindowGroups`, and a projection treats skin steeper than 80 deg like the silhouette. Separately, Add corner halved a bent edge's bend, which kinked a round outline in at the new corner, so the second press was refused: a split bent edge takes the bend nearest the curve's that keeps the outline convex.
- 2026-12-04, Sean's Grafter S cockpit: a shaped window's reveal plate (the plate closing its reveal's inner end out to the lining's box) ran across the next window's glass, a full-size panel over it from inside, and on past its room's end wall over the next room's lining. The plate is cut along other windows' glass (`PlateCut`, exactly, not by cell middles, which left saw-teeth) and to its room's length, and the piece's mesh key holds the windows near it (`PlateKey`). Anything a piece's mesh reads from its neighbours goes into its key.
