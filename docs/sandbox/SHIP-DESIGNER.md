# The ship designer

Karl (2026-11-23): an in-game ship designer, based on the Zero Day: choose hull segments and shape the hull as you like (the hull
pieces), put external pieces on it, set docking points, lay out the interior (decks, rooms, cargo holds), connect sockets such
as docks and cargo hatches to the rooms inside, look round it in 3D, drag parts on and off, and cut open where two
hull bodies meet (an option a body). First as an Artifact in C#, then in the game.

The Vehicle Designer (ground vehicles, Sean 2026-12-04) is this engine in ground mode: docs/sandbox/VEHICLE-DESIGNER.md.

**State.** Phase 1: the designer's model in C# (`Source/ShipDesigner`, built into the game and, unchanged, into the web page)
and the web page (`tools/ship-designer`, published as the Ship Designer Artifact, https://claude.ai/artifact/3EGCrZFDUpEqUAEvFVYHni).
Nothing in the game uses the model yet. Phase 2 is the designer in the game: the same model behind a screen of its own, and a
design turned into a blueprint (each band of each body a pair of Hull Sections, `HullLoft.Section.cs`, whose key takes the
same keel-to-spine half profiles; floors, walls and doors from the rooms; the pieces on their sockets).

## The model (`Source/ShipDesigner`)

Plain data, no game types, so it compiles to WebAssembly. Coordinates are the Zero Day generator's: x across (0 the
centreline), y up, z along the ship with the bow at the smallest z, metres.

- `ShipDesign`: hull bodies, pieces, decks and rooms; the design file (JSON, `"format": "CallOfSlop ship design"`).
- `HullBody`: a lofted, faceted body between stations, each a half profile of 3 to 8 points keel first (the Zero Day's `At`,
  `SkinHalf` and `MustFit`, and a Hull Section's profile). Every station of a body has the same point count. Offset, Mirror
  (a pair at -x) and Cut (where it meets another body, the skin inside the other is left out).
- `PieceKinds`: drives (on a body's end face), RCS, guns, systems, and the sockets (the Airlock was taken out for rework, Karl 2026-11-27; old designs load without it): Docking collar, Cargo hatch and
  Boarding hatch (the boarding shaft kit's belly hatch). Each draws itself in its own frame (X across, Y out of the skin, Z
  towards the bow). A piece sits at a station position and a place round the profile, or on an end face.
- A room's **glass** (`RoomGlass` on each room, `DesignRoomGlass.cs` and `DesignRoomCanopy.cs`; Karl 2026-11-30, replacing the
  hull's wraparound window, which went with no backwards compatibility: an old design's `wrapWindows` are dropped with a log line).
  In the room's panel, "Glass walls and canopy": the walls picked (Fore, Port, Starboard, Aft; Port and Starboard only on a tower)
  take a band of glass from the Sill over the floor to the Head under the ceiling, Wrap round the sides carries it that far down
  the side walls from a glazed end, in panes of about Pane width with a Post between. Each pane is a grid (`GlassSub`) cast out of
  the wall along its normal to the skin (or, where the wall stands out of the skin, back in to it, and down where the roof is
  under the head), so the glass follows the skin's curve over a raked nose; the skin is cut along the wall's normal round each
  pane (`GlassCuts`), the room's walls open behind it (`GlassWays`, a window opening marked by its ninth value, `IsGlassWay`, which
  also opens a ceiling bent down onto the skin under the glass). A box room takes glass only within `GlassReach` (1 m) of the skin,
  with a sleeve lining its wall out to the glass; a room out to the hull reaches `GlassReachToHull`; another room between is
  refused. The Canopy is a fighter's bubble over a small room's roof: a dome on the skin (Height, Pointed nose, Hoops, Frame), the
  skin cut under it, the ceiling opened in 0.5 m squares and a well lined up to it. A wall that can't take glass, or a canopy that
  can't be laid, is a Checks warning and draws red. In the game the glass is one element (`DesignParts.RoomGlass.cs`, "Room
  glass") with thin hulls along the glass, four grid cells by four, so the room stays open.
- Windows are pieces (Karl 2026-11-29, `DesignWindowPieces.cs`), in the palette's Windows group: a **Hull window** (a skin socket with its
  own width, height and shape, `glassW`, `glassH`, `shape`; its Size stays 1) and an **Interior window** (only a palette entry: it makes a
  `RoomDoor` of kind Window between two rooms). Both are placed in the Interior tab's plan views (`placeWindow`: on the outside wall nearest the pointer
  of the room under it, its glass straight out on the skin, refused when another room stands between; `placeInteriorWindow`: in the
  wall two rooms share nearest the pointer); a Hull window goes on in the Hull view too. The room-wall hull window (`HullWindow`) is gone,
  with its ops and its game element; saved ones are dropped on load, and old "Window" pieces load as Hull windows at their old size.
- Hull windows that touch merge (Karl 2026-11-30, `DesignWindowGroups.cs`): windows on one body and copy, mirrored and paired alike,
  opening into the same room, whose frames come within `WindowTouch` (10 cm) at under 75 degrees between their faces are one glazed panel: the convex outline round
  all their glass, laid on the skin in a frame of their mean facing, one frame round it, one skin cut (the first window's, by id; a
  slice along it when the panel curves past the plain cut's reach) and one opening in the room's wall behind. A mirrored window's twin
  is a window of its own, so one put by the centreline with Mirror on meets its twin. Each window stays a piece: it draws the part of
  the panel nearest its middle (its mirror the twin's part), and the first window gives the panel its depth, glazing, recess and lining. Groups and each
  panel's skin grid are kept for the build (`BuildContext.WinGroups`, `WinLaid`), so a panel is laid once, not once per window.
- `RoomKinds`: what a room is for. A Hold is a cargo hold; a Shaft joins the decks it overlaps.
- `DesignScene`: the checks and the page's scene. Rooms must sit 6 cm inside the skin (MustFit's margin) and apart; rooms
  that share 0.9 m of wall get a door (with the Interior panel's door placement on Manual, only the doors the player places); each socket must be within its reach of a room of the kind it needs (a cargo hatch a
  Hold, a boarding hatch a room on the lowest deck over it); every room must be reachable from a way aboard.
- `DesignFixes` (Karl, 2026-11-29): automatic fixes in the Checks list, page and game alike. A check with one safe answer carries
  it as an editor command and a button label (`Issue.Fix`, `FixLabel`; the page gets only the label as `fix`); the button sends
  `{op:"fix", text, what, n}` and Fix all `{op:"fixAll"}`, each one undo step. A fix is kept only if one fewer of its own problem
  is left, no problem is new or more often, and no room lost a way to a neighbour (`DesignFixes.Holds`), else it is taken back with
  the reason. A fix that adds to the ship (an airlock room, a connector link past a socket's reach) is `Issue.Alone` (`fixOne` on
  the page): its own button only, never Fix all. Fix all stops after 32 fixes or 1.5 s (`MaxAll`, `MaxAllMs`). Fixed now: tow points
  centred, a helm picked (the bridge seat first), sockets and service sockets linked to the room a connector reaches, links to a
  gone room or bay re-linked to the nearest, docking arms linked to the nearest bay, a bay door fitted to its bay, a door slid
  off a riser's well, an airlock room behind a socket with none (`autoRoom`), a door or window with no wall to sit in removed,
  and a room through the skin brought in (`fitRoom`, `DesignScene.FitRoom` as a deck move fits its rooms, at most
  `MaxRoomMove` 2 m of wall travel). The helm fix picks a bridge seat, a passenger's before a crew post's. The rest need the player's eye and carry no fix. No fix restyles the ship or fills the hull.
- `DesignEditor`: every edit as a JSON command with undo (a drag's commands after its first merge into one step).
- `DesignHandles` (Karl, 2026-11-28): a picked room's handles in the Interior tab, a block on each wall and its top (size it along
  that axis, the far side kept) and two arrows on its top (move it across or along). Where they sit (`ForRoom`, the page's
  `Api.Handles`) and what a drag does (`Drag`, the `dragRoom` op, from the room as it was grabbed) are shared; the page draws them
  in `index.html`, the game in `UI/UiShipDesignerHandles.cs`. A run-on end has no handle. Another view of the rooms takes the same.
  Room extensions (grown out of a wall or up through the ceiling, "Extend the room") were deleted on 2026-12-06 (Karl): a
  room is its box; reshape it with more rooms of one group.
- A box room under a narrowing hull (Karl, 2026-11-30): over a floor inside the skin, its shell's wall and ceiling cells outside the
  skin are kept and bent onto it by the clip (`RoomShell`'s `UnderSkin`), so its ceiling follows the hull's sloped upper sides down
  to its walls instead of stopping short with the bare skin above. So a box room fails the skin check at its
  floor only; one out to the hull is checked at floor and ceiling as before.
- `DesignTemplates`: the New Horizon start (the Zero Day frigate's hull: its ten stations, two decks and a room plan in its rooms' widths), section shapes and
  bodies to add. Shapes are starts only: no ship kit, every point is the player's.
- `DesignHulls` (Karl, 2026-11-29): 20 blank hulls in "New from...", after the New Horizon and the plain blank hull: bodies and decks,
  no rooms, doors or pieces. Each is a role and a silhouette of its own, 13 to 124 m: commercial (courier, lander, box hauler, tanker,
  bulk carrier, survey cutter, liner, container spine, colony hauler), Militia (picket, interceptor, frigate, gunboat, destroyer,
  carrier) and Salvager (prospector, tug, breaker, mining barge, wreck tender). A new one goes in `All` with a role line; look at it
  with `--start-pictures OUT.png` (every start's picture on one sheet, with its bodies, decks and check counts in callofslop.log).
- `DesignThumb`: the drop-down's pictures, drawn in software from a start's hull meshes (and outside pieces), so the page and the game
  show the same one. The page draws each into a canvas from `Api.StartPicture` (RGBA as base64) the first time the menu opens; the
  game makes one texture a frame while its combo is open (`Render/StartThumbs.cs`).

## The page (`tools/ship-designer`)

`ShipDesigner.Web.csproj` compiles `Source/ShipDesigner` plus `Api.cs` (the `[JSExport]` calls) with the .NET SDK's own
WebAssembly SDK (no workload). The page draws with three.js and asks C# for everything else. Build and stage:

```
cd tools/ship-designer
dotnet publish -c Release -o OUT
```

then copy `OUT/wwwroot/index.html` and `OUT/wwwroot/_framework/*` (not `.br` or `.gz`) into a folder as `index.html` and
`framework/` (an Artifact reserves paths starting with `_`), and publish it to the same Artifact with the `.wasm` files as
`application/wasm`. File names carry a hash: remove the old ones (null) when they change. The game's own build leaves
`tools/ship-designer` out (`Directory.Build.props`).

The page's session answers with deltas (`DesignSession.Deltas`, Phase 3 b, 2026-11-28): a keyed mesh goes as base64 buffers
(`"pb"` float32 positions, `"cb"` colour bytes), and a mesh the last answer carried as `{"k"}` alone; the page fills it from what
it kept (`index.html` `inflate`) and asks `Full()` when it lacks one. An unchanged Zero Day scene is 22 KB, not 3 MB. The game's
own editor and the dev checks read the plain form.

## The Interior tab: Cutaway, Top, Whole and Solo (Karl, 2026-11-28; one tab since 2026-11-30)

Interior, Plan and Room view were three places for one job; since usability step 4 (2026-11-30) they are one **Interior** tab with four
views over the yard: **Cutaway** (the tab's first view) and **Top** are the deck plan below, **Whole** is the 3D view of the whole ship
with rooms as boxes and their handles, **Solo** is Room view (the picked room alone; Solo again or Esc goes back to the view it came
from). Internally the modes stay `plan` and `interior` (`--ship-designer plan`, `--sd-do "mode plan"`). One left panel serves every view
(`InteriorLeftPanel`, the page's `interiorLeft`): decks (body, deck buttons, + Deck, the deck's floor and moves folded), the deck's rooms,
Draw a room (a kind picked is armed and the next drag on the deck draws it; Shift+drag draws the last kind; Esc disarms), ladders and
lifts, links between bodies (only with more than one body) and Fit out (the interior pieces, in the plan views). One room inspector serves
every view (ladder, lift and door first, then the room, its walls and interior folded). With nothing picked the inspector
holds the ship-wide switches: door placement, Fill unset rooms and deck orientation. "Mount a socket from this room" went (the Exterior
gallery places sockets); the model's `mount` op stays.

Keys (usability step 6, 2026-11-30, game and page alike unless said): 1, 2 and 3 open Hull, Exterior and Interior (Slice is the Planner Console's since 2026-11-30);
Page Up / Page Down or ] / [ change deck in Interior; F frames the deck in the plan views, the room in Solo, else the ship; R turns a picked
piece in Exterior and the plan views; the quick wheel (game) opens on Mouse 4 or Q held. A right click with no drag opens the menu, a right
drag pans (below). Ctrl+K and ? are under "Finding things" below; the key sheet itself is the model's list (`DesignHelp.Keys`).

The plan views: a deck seen straight down, with everything over its ceilings cut away (the hull too), for laying out the inside, in the
page and in the game's editor alike (`UiShipDesignerPlan.cs`; the page's `planCtl`).

- **The model.** The session's `view` op takes `plan: deck` (`BuildContext.Plan`, cleared by Room view and the other way round). The
  scene then carries `"plan": {deck, floor, cut, rooms}` (`DesignScene.PlanOf`): the rooms on that deck or running through its floor get
  their shells and interiors (as Room view's one room does), the hull and pieces stay, and `cut` is the height over the floor where
  everything is cut, 30 cm under the lowest ceiling of the deck's own rooms (at least 1.2 m).
- **The view.** An orthographic camera over the deck, the bow at the top of the screen (a stacked design's dorsal side): a left drag on
  nothing, or a right or middle drag, pans; the wheel zooms on the pointer; Page Up and Page Down change deck. The cut is the renderer's
  clipping plane, and picking skips what it leaves out. A metre grid (every fifth line brighter) and each room's name and size are drawn
  over it; a room that fails the checks has its label edged red, one not reached from a way aboard amber.
- **Cutaway (Karl, 2026-11-29).** View: Top or Cutaway. Cutaway tilts the same orthographic camera down at the deck (50 degrees to start,
  20 to 85) and a middle drag turns and tilts it about the deck (pans and zooms move in the deck's plane). Over a 45 cm stub, what lies
  within 40 cm in from a cut side of its plan box goes (a shader test on the world point: the game's `ShipDesignerRenderer` `uNearBox`,
  the page's `nearMaterial`; picking skips it too). Each thing's box and sides (`PlanNearBoxes`, the page's `planNearBoxes`): a room's
  own sides facing the camera, plus its far sides with another of the deck's rooms within 1 m behind them, so only the deck's back walls
  stand, a doll's house; the hull, joins, hull windows, rooms' glass and outside pieces on the deck's box (its rooms together) facing the
  camera; placed doors and windows between rooms over the stub wherever they are. Interior pieces, ladders, passages, the grid and the
  person stay whole. `--sd-do "cutaway [YAW PITCH|off]"` sets it.
- **Interior pieces.** Seats, the interior pieces (`DesignFurnishings`) and room light bars are dragged from the Inside gallery onto a
  room's floor, dragged to move (25 cm snap, a box to turn it off), turned with R (Shift+R by 15 degrees), and deleted and copied as
  anywhere. A piece placed this way keeps its own floor point, `Piece.At` (the file's `"at"`, written only when set), which
  `DesignSeats.PlaceOf`, `RoomOf`, `DesignLightBars.RoomLine` and `DesignScene.Spots` read in place of the skin point; it still gets a skin
  spot beside its room so the rest of the model has one. Ops: `placeInside` (kind, room or the room under the point by
  `DesignScene.RoomAt`, size, turn, a world point) and `moveInside` (id, point). A piece dropped on the skin (no `At`) works as before.
- **Rooms, doors and ladders.** A drag on the deck with a room kind armed (or Shift+drag) draws a room; a room is dragged to move it, or by
  an edge or a corner to size it (Interior's `RoomGrab`, `RoomDraw`). A picked room shows its ladder and lift buttons
  (the Connectors tab's, folded into Plan on 2026-11-29), then its own settings with its walls and interior. Doors are pieces (Karl,
  2026-12-02, `DesignDoors.cs`): Door (hinged) and Sliding door in Fit out's Doors group are dragged onto the wall two rooms share in
  Cutaway or Top (op `placeInteriorDoor`, as the Interior window's `placeInteriorWindow`; one door a pair of rooms), or added from a
  room's right-click menu. A picked door switches between Sliding, with one leaf or two parting in the middle (the game's two leaves are
  one staged group: F on either works both), and Hinged, choosing the room it opens into and the end of the wall its hinge is at; the plan
  draws a hinged leaf part open that way. `DesignDoors.Ways` gives the designer's drawing and the game's hinged leaves the same answer,
  and `DesignDoors.Slides` the sliding ones': the designer's check and the game's leaf read it, with the leaf's numbers (`LeafInset`,
  `PairGap`, `LeafGap`, `LeafRun`) in one place. Automatic doorways stay sliding. A sliding door needs its wall to run on clear beside it
  for its leaves (2026-12-06, `DesignDoors.SlideRoom`): one leaf its width, into the side with more clear wall (the longer wall when both
  fit or neither does), two leaves half that each side; the game slides a leaf that doesn't fit all the same, with a log line, never
  hinging it in its place. Another doorway, a window, a bore or well, or
  past the shared wall's end another room or the skin is an error with the metres found and needed (`Tolerances.SlideLap` of slack); a
  placed door's fix slides it where it fits, else gives it one leaf, else hinges it. Placed doors are drawn and dragged along their wall; Ladder and Lift on the left place one on the deck. A check's room clicked in the checks list opens the Interior tab in its last view, on the room's deck.
- **Window runs:** `--ship-designer plan` opens on it; `--sd-do`'s `mode NAME`, `deck N` and `cutaway [YAW PITCH|off]` change tab, deck and view.

## Ship logistics (removed 2026-12-06)

The shell service network (ducts and crawlways under the floors, risers and their hoists, nooks, Service Shell rounds and driving, cut and
spliced cables), rail totes feeding guns and tubes carrying LSU filter cassettes were removed at Karl's request (2026-12-06, protocol 585),
code, checks (`--network`, `--cuts`, `--tubes`, `--totes`, `--shells`), the designer's Service layer and pieces, and the Ammo hoist piece.
Design guns fire from their own ammo and life support units run without spares, as they did while the network was shelved (2026-12-02).
The person and vehicle lifts (deck risers, lift platforms, passages) are not part of it and stay.

## Spider cuts in the skin (phase A3, 2026-11-30)

A Spider's cutter (`Game/GameSpiderCutter.cs`; design in `four-concepts/sections/04-spider-cutter-holes-crawl.md`) cuts real holes in a
design's elements. A cut element is a variant part, its key the element's with the holes after a `|` (`Design (#hash) id|hole;hole`, each
hole a `HullHoles.Hole` tunnel, at most 4 an element and within `MaxRuntimeName`), made the first time its key is asked for
(`DesignParts.Cuts.cs`): its look clipped out of the tunnel with a dark rim round the opening (never in another face's plane), its hulls
clipped, its boxes split round the tunnel. Glass (it shatters), joints, working parts and ladders are refused. The element's id stays its
name to the air (`ShipRooms`), so a cut skin is still its room's shell. The cut goes through every
plate within 8 cm behind the face and on into a room's lining within 40 cm, and stops there; New Horizon's rooms stand about a metre in
from its skin, so a Spider cuts the skin, crawls into the space between, and cuts the room's wall. Check: `--design-check NAME
--spider-cut [--net]` (a room's wall cut, the hole's meshes and rays, its venting, a save, the crawl; `--net` the whole thing played on a
host and a joined client; `--net --sting` instead jabs a door and a powered part, and holes the host's suit).

A Spider's **stinger** (its melee, `SpiderSting`; `Game/GameSpiderSting.cs`, four-concepts neon/05 section 5.5), when no person is in reach,
acts on the part it meets, the first that fits: a routed link is cut until mended; a door jumps the other way (shut to open, open to shut) and
its panel is shorted for 20 s, answering neither F, its wires nor the bulkheads (`ConstructShorts`, read by `ConstructDoors.Locked`); a part
that takes power is shorted for 20 s (no power: `ConstructPower.On`, `ConstructRecycler.Powered`) and takes 10 HP. Shorts are the server's alone and not saved.

## Checks in the view (usability step 7, 2026-11-30)

The Checks list stays in the inspector, and the yard shows it too. Each thing a check names (a room, a passage, a riser, a body or a piece) gets a pin over it, amber for "look at" and red for "to fix", but only in the tab that fixes it: rooms, risers, passages and inside pieces in Interior, outside pieces in Exterior, bodies in Hull. A click on a pin picks the thing, as a click on its line does. The game finds a pin's spot from the bounds of what it drew for that thing (`UiShipDesignerPins.cs`, worked out again after each rebuild or change of tab, not each frame), and the page does the same from its meshes; a thing not drawn (another deck in Cutaway) gets no pin. "Pins in the view" under Checks turns them off. Each tab carries a badge with its count of problems, red when one is an error.

**Tolerances and the Fit (wall-mounted fittings plan, phase 2, 2026-12-06).** Every limit a check holds a design to is in one class, `Tolerances` (`Source/ShipDesigner/Tolerances.cs`): rooms 6 cm inside the skin, a person's 1.8 m head and 0.6 m width, the doorway's reach, a passage's 1.2 m clear, a game part's 15 degrees off the skin, a vehicle's clearance and tip, a tow point's offset, and the fittings' limits to come (flatness 5 mm per metre of face, a shimmed bezel up to 30 mm, a wall up to 45 degrees from upright, depth = shortest ray + 20 mm, 50 mm off the skin). Sizes that only shape a mesh and an editor field's ranges are not limits and stay with their code. A check that measures puts a `Fit` on its issue (`Issue.Fit`: measured, limit, unit, at most or at least, and a world box), sent as `fit` (`words` such as "2.92 m tall, at most 2.77 m", and `lo`/`hi`). The Checks list prints the words under the check; hovering or clicking a check (or its pin) shades its box red on the ship, page (`fitShade`) and game (`FitShade`) alike. A pin shows one reason (an error first) with "+N more". The fix is still the issue's own (`DesignFixes`); "move to the nearest green spot" comes with the mounts' placement (phase 5).

**The cut model (wall-mounted fittings plan, phase 3, 2026-12-06).** Every opening cut into a surface goes through one model (`Source/ShipDesigner/Cuts.cs`): a `Surface` (`WallSurface`, `SlopedWallSurface`, `FloorSurface`, `CeilingSurface`, `LiningSurface` for a room out to the hull's clipped meshes, `SkinSurface` for a body's skin and cladding) is cut by `ICutter`s (`DoorwayCutter`, `FloorHoleCutter`, `BoreCutter`, `GlazedPaneCutter`, `DesignLightBars.HullBarCutter`, `GivenCutter`), chained as `new WallSurface(...).By(a).By(b)`. Each `Cut` is a Rect, Round or Poly outline in the surface's frame, or on a plane of its own (`Cut.Prism`: a glazed pane's, a bar run's). The surface's `ICutPolicy` shapes its cuts first (`Exact`, the default; `FitToPanels`, `ShadowGap` 5 mm, `Merge` within 0.15 m, for the fittings), `Surface.Around` lays what is left, and an `IEdge` (`FramedEdge`, a doorway's lining and architrave) finishes each framed cut. Openings are typed (`Opening`, `Openings.cs`: a door, a hole or a window, with its half, top, sill and wall) in place of the old number arrays. A new cutter (a fitting's well) is one more `ICutter`; the move was proved by every design's meshes hashing the same (`--design-hash`).

A problem of the whole ship names no thing, so the model gives it a jump (`Issue.Jump`, sent as `jump`): "No bridge" arms the Bridge room kind in Interior's Cutaway, "No way aboard" opens Exterior's windows, docks and hatches, and "No seat" opens Fit out with a tip. `group:G` opens the gallery on a group, `kind:K` on a piece kind's group, in whichever tab holds it, and `room:K` arms a room kind.

## Stats in the view (Karl, 2026-11-30)

A card in the yard's top left, under the view toggles ("Stats" hides it; not in Plan or Slice), shows the ship's numbers: mass, take-off, lift, thrust ahead, braking and sideways (each with its acceleration), drives and RCS, fuel, crew, guns, air and cargo. Each line's meaning is its hover. The lines come from the model (`DesignStats.Lines`, sent as the scene's `flight`), so the game's editor (`UiShipDesignerStats.cs`) and the page show the same text.

The numbers are the game's: the mass densities and the drives' and RCS's thrusts live in `DesignStats` and `DesignParts` reads them from there, and the skin is weighed band by band with the same `BandArea`. Pieces and connections are weighed from their meshes, kept under each mesh's key (`BuildContext.Kg`), so an edit weighs again only what it changed. The view leaves out the small parts the game adds on its own (room door leaves, ladders, lamps, hidden logic, passages); `--design-check NAME` prints the view's mass and lift beside the spawned parts' sums. Take-off is lift (everything that pushes up, drives and RCS, as the flight computer uses them) over weight on each landable world of Frostreach (its bodies with a map; the page has the list built in, the game reads the system file), and the Proving Ground's 18 m/s2; the host's gravity setting scales them all.

## Finding things (usability step 8, 2026-11-30)

- **The command palette.** Ctrl+K opens it, in the game (`UiShipDesignerHelp.cs`) and on the page (`openPalette`). It holds the tabs, the Interior views, Frame, Undo, Redo, Fix all, the key sheet, Door and Ladder (game), every room kind ("Draw a room: X" arms it in Cutaway), and every piece. An outside piece is "Place: X": the game carries it on the pointer as the quick wheel does, and the page opens its gallery group. An inside piece is "Fit out: X", which opens Fit out. Typing narrows the list to the entries that hold every word. Up and Down pick, Enter or a click runs, Esc shuts it.
- **The key sheet.** ? or F1 opens it. Its rows are `DesignHelp.Keys`, each marked for both front ends, the game only or the page only, so the two sheets can't drift apart.
- **First-run steps.** These head the Checks dock while any is left: shape a hull, draw rooms, put in a bridge, add a way aboard, make a seat the helm, clear the errors. The model ticks them from the design as it is (`DesignHelp.FirstRun`, sent as the scene's `firstRun`), so nothing is stored. A click goes where the step is done (the same jumps as the checks, plus `tab:T`). Hide puts them away for the session.
- **One set of colours.** `DesignHelp.Theme` holds the designer's colours. The game's editor draws with them (SdOn, SdOff, SdBad and the rest), and the page builds its dark theme from the catalogue's `theme`. The page's light theme is its own.

## Piece tools: Move, Rotate and a window's Corners (Sean, 2026-12-02)

A picked piece in the Exterior tab has a Tool row at the top of its panel: Free (drag it anywhere on the skin, as before), Move (W:
two arrows on the skin, one up the hull and one along it, 10 cm steps through `movePiece`), Rotate (E: a ring about the skin's normal,
5 degree steps through `setPiece`'s turn) and, for a Hull window, Corners (T). Esc goes back to Free. The game draws and drags them
(`UI/UiShipDesignerPieceTools.cs`); the page has no handles for pieces yet.

Corners turns the window's shape to `Custom` (`DesignWindowCorners`): a rectangle's four corners, a hexagon's six, a round or oval
window as four bent edges. A yellow block per corner moves it (5 cm snap), a blue dot per edge bends it out into a curve (a quadratic
whose middle stands up to half the edge's length out); a double-click on a dot, or Add corner, splits that edge; Remove corner,
Straighten and Square are on the panel. The corners are kept as shares of the glass's half height and width (`pts`, with `bends`
per edge), so the Width and Height sliders still scale the shape, and its box is always round the farthest corner. Every cut, glass
fan and frame rim takes a convex outline round the window's middle, so `setWindowShape` refuses an outline that folds in or leaves
the middle, and the tool says why instead of sending it. Up to 12 corners.

**Glazed into the skin (Sean, 2026-12-04: option C of the window wrap review).** A Hull window's "Wrap round the hull's bends" tick
(`wrap` on the piece, off by default; not on a fore or aft cap yet) glazes the window into the skin (`DesignWindowGlaze.cs`), as a
helicopter's canopy is: flat panes joined by frame strips on the skin's creases. Its outline is a polygon in skin coordinates, metres
along the skin's line through its middle and round the hull at its middle (running on over the spine or keel; a share of the girth, so on
a taper a rectangle narrows with the hull), turned with the piece. Each hull face (one band, one profile segment) is clipped once by it
(`Glaze`): inside is a pane, flat on its face; the same clip, as a `Cutout` whose `Map` is the chart, is the hole in the skin and the
cladding's trim, and the band between the glass's outline and the frame's is the frame strip. Every point laid off the skin (panes in,
frame proud) is carried out mitred (`SkinChart.Offset`): on a crease it lands on both faces' offset planes, so the panes meet on the crease
and the strip turns it as one piece. A crease inside the outline (turning over 2 deg) carries a mullion, half the outer strip's width and
mitred the same way, clipped to the glass (`mullions`, on by default; the toggle is step 3).

Each pane is its own opening into the room behind (`GlazeLayOf`, `GlazePane`): a doorway-form opening of its box on its own plane, so a
window across two rooms or round a corner of one opens each where its pane is, and the room's walls, ceiling and panels are cut by the same
rule as a flat window's. A box room gets a sleeve per pane, out to the lining's box. A room out to the hull is not opened by the pane's
box: its shell and interior panels are cut along the pane's own outline once they are clipped to the skin (`GlazeCut`, `LiningCuts`,
`CutGlazed`: the outline carried in along the pane's normal only as deep as the lining lies, its rim's edges 3 mm in, against an
embrasure in the lining's colour that closes the cut edges round the glass, its creases cut right to the line), the glass stands no further in than the lining's face and its reveal ends just
past it, and nothing closes the reveal (Sean's Grafter S on his PC, 2026-12-04: the box round a long slanting pane opened the lining far past the glass,
and the plate that closed it stood in the cockpit as a grey slab). The first wrap (PR 1140, then a
projection, Sean 2026-12-03) cast the flat outline down onto the skin and opened rooms by near-flat patches; its creases came out jagged,
its frame fanned at edge-on skin and its patches left saw-teeth, so it went in step 2 (the projection code with it).
Step 3 (2026-12-04): the piece's panel sets the frame strip's width (`frameW`, 2-40 cm, default 15; any hull window's bezel, flat or
glazed, Sean 2026-12-04) and the mullions' (`mullionW`, default half the default frame) and turns mullions off. A face narrower than twice a mullion's width inside the outline (a long sliver between two creases)
gets no glass: one solid post covers it crease to crease, a few mm under the mullions' tops. A mirrored window that reaches its own twin is
clipped on the spine or keel (`SkinChart.Middles`): no frame strips there, one mullion where the middle is a crease, none where it is flat. A
flat hull window inside a glazed one is laid as it is and the glazed one gives way to it (`GlazeKeeps`: the panes run on to the middle of
its frame, the frame band and mullions stop clear of it); one lying across a crease (its outline bends in the skin's chart) can't be cut
cleanly, so both are drawn and the Checks warn. A mirrored or paired glazed window only gives way to flat windows its twin meets too.
A flat (unwrapped) hull window whose skin falls more than 8 cm off the plane under its middle lies across a bend (`FlatAcrossBend`): it is
glazed as a wrapped one is (`Glazed(p, h)`), since laid flat its glass stood off the hull with its plate showing and its opening ran along
the ship as a slot in the lining (Sean's Grafter S side window, 2026-12-04). The Corners tool's handles stand on the skin where each corner lies (`PtSkin`), and a drag is read back through the skin's
chart, so a corner round a bend moves on the skin; the white selection outline still shows the flat place. Not yet: the bow or stern cap as a
face a window runs onto (a wrapped window on a cap is laid flat), extra pane lines the player adds.

**Solid glass that shoots out (Sean, 2026-12-06).** In game a Hull window's copy is two elements (`DesignParts.Windows.cs`): its glass,
under the copy's own id (the air's Glass way, saves and the cracks name it), and its frame, `<id>.frame`. The glass collides as thin
slabs laid on its panes (one a plane, 2 cm through, at most 24), which `ClipHulls` leaves alone, since it is what closes its own opening;
the frame's hull is kept off the panes as a walkway's tube is (`PassKeeps`). A round stops on the glass and cracks it
(`DesignGlassCracks.cs`); its health is `WindowHpPerM2` of its drawn surface (a 1.8 x 1.1 m window takes about seven rifle rounds) and at
nothing it shatters alone, the frame staying round an open hole that vents its room. A glazed pane into a room out to the hull also
cuts that room's shell colliders round it (`CutGlazedColliders`, the box round each `LiningCuts` cut), as its look was already cut, so the
glass can be reached from inside and the hole walked through once it goes. `--design-check NAME --windows` meets every pane out of a
compartment from inside and outside, then shoots the first out in space and watches its room vent. A body saved before this has no
frame element (logged): spawn the design again.

## The right-click menu (Karl, 2026-11-30)

A right click with no drag (under 5 px of travel) picks what is under the pointer and opens the actions that fit it; a right drag
still pans, in the 3D views and the plan views. What it is on follows the tab, as a left click picks: Hull picks connections and
bodies; Exterior picks pieces, else the body; Interior picks doors, ladders and lifts, pieces and passages over the
rooms round them, then rooms, else empty deck. The list comes from one place, `DesignMenu.Json` (`DesignSession.Menu`, the page's
`api.Menu`), so the game (`UI/UiShipDesignerMenu.cs`, an ImGui popup) and the page (`ctxOpen` in `index.html`) offer the same:
copy, cut, paste, duplicate; a piece's turns, mirror, pair, centre and room link; a room's Solo, out to the hull, a door, hull or
interior window at the point clicked, ladders and lifts up or down; a body's settings and mirrored pair; delete;
and the Checks' own Fix commands for that thing (Fix all on empty space, which also has Paste, Undo, Redo, Add a room here and Frame).
Add a room here (Karl, 2026-12-06) lays a Cabin over the biggest box of free floor that holds the point clicked
(`DesignRoomFill.FreeBox`, on the room fill's grid: the deck's floor inside the hull, less the rooms there and the weapon mounts'
reserves), out to the hull on a side with no room beyond and on into the nose or stern past an end with no floor, as the fill's rooms
are. A sliver under a metre across gets no entry; a stacked ship, or a point off the deck's floor, gets a 3 m square as before.
An entry is an editor command (`op`, one undo step, with `after`/`select` for what is picked next) or an editor-side `act` (the
clipboard, undo, Solo, picking a room, placing a door or a riser), which each editor drops when it can't do it now.

## Catalogue parts: any game part on a design (Sean, 2026-12-01)

One piece kind, **Catalogue part** (palette group Parts; `Source/ShipDesigner/DesignCatalogue.cs`), stands for any part the game knows
by its key (`Piece.Part`, saved as `"part"` only when set): a part file's name, a pressed part's sized key (`Pressed Part (DIE.PATTERN
BLANK)`), an extrusion's key. It is the shared hook for parts made outside the designer (the ore extraction kit's buckets, belts, drills
and so on): a part that works loose works on a design with nothing more.

- **Picking.** The piece's panel (`UI/UiShipDesignerCatalogue.cs`) lists the Tab inventory's parts by category with a search, makes a
  pressed part at a size (die, pattern, the blank's sides in 5 cm steps and its material, refused sizes say why: `Pressed.Refusal`), and
  takes any key typed in. `setPiece` refuses a key the game doesn't know.
- **Drawing.** The library has no part table: the game hands it each part's visible boxes, colours, bounds and mass through
  `DesignCatalogue.Shapes` (`DesignParts.InstallCatalogue`, once at start-up, kept by key up to 512). The web page has none, so it draws
  a marked crate and can't pick a part. The part stands on the skin with its footprint's middle at the piece's point and its lowest face
  on the skin, turned to the nearest of the 24 square turns (`DesignCatalogue.Axes`); Turn and Recess move it, Size doesn't.
- **Building.** Its element is not a design part: `DesignParts.Catalogue.cs` gives it `Element.Real` (the key), the same turn and foot,
  and the socket facing into the skin; `BuildSteps` adds the real part there and welds it to the band it stands on by that socket. It
  saves, recycles and goes over the wire as the loose part does. A part the game doesn't know, a design's own or one with no socket is
  left out with a `[design] REFUSED` line, and the checks warn about a piece with no part or an unknown one.
- **Not yet.** Mirrored or paired copies draw their boxes mirrored while the game turns the copy's part (a part not symmetric across its
  own x comes out turned, not mirrored). Pieces go on the skin only (no room-floor placement). The slicer and the works don't make or fit
  catalogue parts: a ship spawned from a design carries them in Creative and Survival alike. There is no vehicle designer in the repo;
  when one comes it can take the same key and `Element.Real` path.

## Pieces built as real parts (Sean, 2026-12-02)

"Where possible, use existing parts with function." One table, `DesignRealParts.Table` (`Source/ShipDesigner/DesignRealParts.cs`), maps a
piece kind to the game parts it may be, each with its file under `Constructs/Parts` (built into the web page,
`tools/ship-designer/ShipDesigner.Web.csproj`). A kind in the table keeps its name, palette group and placing; only its route changes: the
game builds it as the real part (`DesignParts.Real.cs`, through the catalogue piece's `AsReal`), which works, saves, recycles and goes over
the wire as the loose part does. Brief A's kinds: Locker, Crash couch, Container 1, 2 and 3 m (Standard Containers), Long-range sensor.
Brief C's skin systems (2026-12-02): Floodlight S, M, L (Floodlight, Medium, Large), Tow eye and Tow hitch, Docking clamp S, M, L and
Capital, Magnetic lock (Lock or Lock Medium), Hull grapple, Breaching cutter, Ammo socket, and Shell magazine (Large or Medium).
Brief B adds the rooms' furniture (below).
Brief D made new parts where the game had none
(`ShipFittingParts` in the part kit, `Constructs/Parts/ShipFittings`): Fuel tank S and L are the Ship Fuel Tank S and L (2,000 and
12,000 L; a pick between the two; a design's drives and the game's own engines on it burn from them with no pipes, as before:
`Construct.DesignTankWorking`, `DesignParts.IsShipTank`), Air scrubber the Air Scrubber (a Life Support Unit with a quarter of its
reserve, 1 kW), Sensor mast the Sensor Mast (on the skin; a 20 km radar with the Long Range Sensor's proximity output), Crew console the
Crew Console (F opens the Crew panel: `DesignParts.IsCrewConsole` reads the part) and Crew hiring bench the Crew Hiring Bench (a part
file's `"creativeOnly": true`: offered only with infinite parts). The Retro Pod (a skin housing whose front plate is a mount for a Drive
Nozzle XS, its train inside) is the Engines group's **Retro pod** (brief E): a works mount, its bell ahead, its train (Reaction Chamber XS,
Fuel Injector XS and an Igniter XS, so it lights at once) run back inside it.
Brief D's consoles: Sensor console is the Sensor Console (a seat at a radar desk with its own 10 km set; its operator locks a contact
for the missiles with no Fire Director: `ConstructRadar.CanLock`), Comms console the Comms Console (a radio sender out to 50 km on its
channel, `radiotx`), and Utilities console the Utilities Console (logic kind `utilities`: eight keyed buttons, each flipping its own Data
out, 1 to 8, kept in its Value setting; a press also works the design's armour plates set to that number, `DesignParts.ArmourPlates`).
Ship heat (Sean, 2026-12-02: designer ships first; `ConstructShipHeat.cs`): Radiator is the Hull Radiator (a skin part, `"radiator":
{"area": 31}`). A design's body is one heat loop: each reactor makes 1 MW of heat per MW it gives, each drive of 1 MN or more 0.5 MW per
MN it pushes (smaller bells and nozzles none). Radiators shed 0.25 MW a square metre, twice that in full air; with none, the sources shed
a tenth of the reactors' rated heat and a quarter of the drives'. The rest fills a store of 2 MJ a piece on the loop; past 90% full
every source is cut towards what is shed (all the way at full): the seat line says "HOT: output 86%", the vitals a SHIP HEAT row. The
pose carries the fill and the share (protocol 562). Bodies with no design element (the Zero Day frigate, hand-built ships) have no
heat, except a modular reactor stack with a Reactor Exchanger, which heats the loop on any body (power-and-links.md "Modular
reactor stacks"). Cooling Jackets and separate loops come later with the kit.

- **In a room.** Placed as furniture is (`DesignSeats.PlaceOf`: on the floor, or backed onto the nearest wall, facing in) with the part's
  own footprint and height; the part's footprint middle and lowest face on that point, its +Z the way the piece faces, turned to the
  nearest square turn. Welded to the hull band it stands over, as every piece is (the band and the room's shell are one body).
- **On the skin.** The part stands square to the ship on a designer-drawn pad (`DesignRealParts.Pad`) from the curved skin up to a flat
  top; the pad is the piece's element, the part an element of its own welded to it. Past 15 degrees between the skin and the square turn
  the checks warn and the build logs the pad's depth. A row's `Out` names the part's own axis that points out of the skin: `+y` stands on
  the pad, `-y` hangs from it (the grapple and the cutter grip out of their -y), `-x` lies along the ship's up. An
  `Inside` row has no pad: the part goes under the skin, its face towards the skin 3 cm under the skin's lowest point over its footprint,
  and the piece's element is the part, as in a room (the magazines and the ammo socket). `DesignRealParts.Stand` is the one place
  that works this out, for the page's drawing and the game's build alike.
- **Systems.** A floodlight is on the helm's lights switch and takes the piece's beam colour and aim as its own settings: the Floodlight
  parts are spots out of their lens (S 30 m in a 30 degree half cone, M 60 m in 24, L 160 m in 18) with Aim up and Aim round settings
  (`ConstructLamps.Aimed`; the settings use `CfgKey.Pitch` and `TargetHeading`, the enum being full). A grapple or cutter is on the helm's
  hook key. A Shell magazine that feeds a module socket still holds that socket's hidden store (`SocketMagazines`); the magazine part
  itself comes empty.
- **Cargo hatch.** Each cargo hatch carries the game's Cargo Port's rules on a small hidden box in its frame (`DesignParts.CargoPortIn`):
  held by a Docking Clamp with the hatch within 8 m of a Cargo Dock, the dock loads and unloads the ship's stores (`LinkDocks`), and the
  port keeps its manifest. `--design-check` prints the port. RCS quads and landing legs are the game's parts since brief E (below), mounts and rings go to F; the light
  switch and the docking hatch lids stay designer-built (Sean, 2026-12-02).
- **Size.** A kind with several parts shows a pick of them in place of the Size slider (saved as `"part"` only when not the first); Size is
  always 1, and an old design's Size is put back to 1 on load.
- **Mirror and Pair.** A copy is the part turned. A part that isn't the same across its own x (details aside: `DesignRealParts.Symmetric`)
  refuses mirror and pair with a reason, and the checks warn on an old design that has them. None of brief A's parts is one-sided.
- **Power and light.** A part that draws power is on the ship's circuit by its welds (ConstructPower walks links), with nothing wired by
  hand. Real parts are not in the design's merged mesh, so they cast no shadow in the rooms' baked light (`ShipLightBake`).
- **Checking.** `--design-check` lists each real part on the body (`real part: N x NAME`, and whether it is on the circuit).

### Brief B: the rooms' furniture (2026-12-02)

Every room piece with a game part is that part: the seat, Battery bank (Ship Battery Bank, 24 MJ in place of the drawn bank's 60), Power
board, Life support unit, Oxygen tanks, Gravity generator, Water tank (Fluid Tank), Container cradle, Crate stack, the Shelf bays and Store
racks (each a pick of its family's three sizes), Smart terminal, Bunk, Suit locker, MMU dock, Chart table, Engineer's panel, Gunnery console,
the galley, hygiene and medical pieces, Repair bench, Tool rack, Gun rack, Ammo crates and Jump drive. Their drawings are gone: the designer
draws the part.

- **Seat.** Its part follows its role, not a pick: the Helm is the Bridge Helm, every other role a Crew Station set to the role's Station
  (`DesignSeats.StationOf`, `Element.RealSetting`). The part faces its -z (`DesignRealParts.Real.Back`), so it is turned half round. It stays
  the systems' seat (`Fn` "seat" and its role on the real element): the hidden flight computer and Fire Directors hang on it as before. It
  turns in square steps, as every real part does; the drawn seat's free yaw is gone.
- **Stores.** A real Shelf bay, Store rack or Smart terminal keeps `Fn` "store:PART", so `StoreChutes` still chutes every terminal to every
  store aboard; the chutes stay hidden on a design body (`Construct.HasDesign`; a player's own Network chute there is hidden too), and a terminal with no battery or reactor aboard still works unpowered (`ConstructBeacons`). The Storage bin stays
  the designer's walled Storage Volume (its box is set from the piece; a real part has its file's defaults).
- **Bunk.** A real Bunk on a design body is a berth (`DesignParts.IsBerth`, read by `GameCrewMuster`); a Bunk on any other body isn't.
- **Boarding.** F on the hull sits you in the helm (`BoardSeat` takes any seat on a design body); a real seat or store in reach takes F instead.
- **Old saves.** A body saved before keeps its other parts and loses these pieces (logged as REFUSED with the part they are now): spawn the design again.
- **Engineer's panel.** The real part reads the circuit's charge.
- **Retired.** Cargo racks went with the old wall pieces' names (2026-12-06: no design reads an old kind's name).
- Left for brief D: Air scrubber, Sensor and Comms consoles, the Crew console and bench, the Utilities console, the reactors and fuel tanks.

### The fittings catalogue (Karl, 2026-12-06; wall fittings plan phase 4)

The wall pieces that are generic functions come from a catalogue: **function x maker x variant** (`Fittings.cs`). A function
(`Constructs/Fittings/Functions.json`) is a piece kind: Battery, Power board, Life support unit, Air scrubber, Tank, Shelf, Rack, Storage
terminal, Bunk, Locker, Suit dock, Console, Control panel and Galley unit, each with the generic consumables and wear parts any maker's unit
takes. A maker (`Constructs/Fittings/Makers/*.json`, one file each) is a named manufacturer with its seed and its modifiers; the first is
Haldane Cold Works. A variant is how that maker builds a function: the game part it is, its mounts (`Mount`, below), its size and
its description. A placed piece keeps its function as `kind` and names `maker` and `variant`; its panel picks them. Today's 28 variants are
the parts the old pieces were (the Console's are the Sensor, Gunnery, Comms and Crew consoles, the Crew hiring bench and the Repair bench;
the Locker's are the Locker, Suit locker and Gun rack; the Control panel's the Utilities console and Engineer's panel), so every design
builds the same parts; phase 6 gives Haldane its own. The modifiers are read and checked, and applied from phase 6 (base stats) and phase 7
(wear). A wrong file or entry is refused with a `[fittings] REFUSED` line; the web page reads its built-in copies (`Api.cs`).

**Mounts and height (phase 5).** A variant lists the mounts it allows, its first the default: `surface` (its back 2 cm off the wall),
`semi` (sunk to its middle) or `flush` (its front 4 mm proud of the wall's face). A piece saves `mount` and `up` (its foot over the floor, 0
to 3 m) only when they aren't the default, so older designs are unchanged; the panel picks both. A recessed fitting cuts its **well**:
`Fittings.Wells` adds a bore (`DesignScene.Void` with `Well`) round its body, 5 mm clear (`Tolerances.ShadowGap`), so the room's shell
leaves out its cells there, the interior panels are cut round it and the sleeve through the lining is a dark bezel (`BoreFrames`). It is
placed at the wall's face (`Fittings.WallFace`: the shell, and the interior's panels where it has them; `DesignSeats.PlaceOf`), faces
straight out (its turn is ignored), and only in a wall that is a plane of the room's box: on a side out on the skin it stays on the surface.
The checks (`Fittings.Family.MountCheck`) are errors that turn the piece red with their numbers and spot (`Fit`) and a fix: a lifted
fitting's top must stay under the ceiling (`FitGap`); a recessed one must not be on a side out on the skin, and the wall behind it must
have its body's depth and `Tolerances.DepthMargin` before another room's box or `SkinClear` from the skin (9 rays back over its body; the
fix offers semi where that fits, else surface). Not yet: sloped walls and tilt with the hull, deckhead and deck mounts, through mounts, a
well's bezel in the maker's own look, and a door or window crossing a well.

Fixtures stay as they were (`DesignFurnishings`, with `Mount` in place of the old wall flag): Toilet, Shower, Basin and the garden racks.
The Medicine cabinet piece was deleted (Karl, 2026-12-06); the game's Medicine Cabinet part stays for buildings and blueprints. Old designs'
wall pieces under their old names are dropped on load ("no such piece kind"): the shipped designs were rewritten once.

## Engines: thrusters and their add-ons (Karl, 2026-12-01)

`DesignEngines.cs`. The Engines group holds the game's four thrusters as skin pieces: Drive Nozzle XS, S, M and L, each an engine module
in a round engine socket (Sean, 2026-12-03: "the sockets on the ship still aren't functional sockets"): a Round Module Socket of 1, 2, 3 or
4 m, set to take engines in the Opening style, its plate's back on the skin and on it a Round Module Plug of that size (stacked, as a
fitted module is) with the bell on its top's middle (a Retro pod keeps its pod). Every module's way in (a socketed engine's bell and
train, a module socket's module) is a bore (`DesignScene.Bores`, Sean 2026-12-03): the room linings it goes through leave out their
cells in it, cut at its edges, so their colliders open too, and a box room's wall, floor or ceiling square to it gets a dark frame
round the hole (`BoreFrames`), with thin dark walls lining its sides from that lining out to the skin, so the space between the skins isn't seen (Sean 2026-12-04); `--gaps` doesn't count the skin seen down a bore. The hull's collider plates leave the bore open past the drawn cut (the drawn hole is the plate's size), and a socket's guide (eject, the physics gun's pull) slides a module out until none of it is left behind the face (`ModuleGuide.ClearOut`: a through socket's train) before it lets go. `--design-check` logs each fitted module drawn straight out (`pull-out`: what it would catch on); `--eject` ejects them all and says how far each came out. The physics gun's pull catches a held module by its plug near the socket's face or near its mouth (clear of the face by all it reaches behind the plug, so an engine's train never has to touch the plate first), has no contact with that ship once caught, goes straight in from where it is when it is on the axis but can't get out to the mouth (the ground under a landed belly socket), and says once why a socket near it won't take it (Sean 2026-12-06); `--eject --refit` takes each ejected module in a player's gun beside its mouth and checks it is drawn back onto its seat. A piece carries a train of add-ons (`"train"`, at most 16), front to back on the bell's axis behind it, back through plug and plate: the drive cores,
fuel pumps and coolant exchanger, and every XS train piece (Reaction Chamber, Fuel Injector, Turbopump Drive, Cooling Jacket and the rest,
the Train Spacer and the Bore Adapter). A new engine starts with the works its bell needs. The panel (game and page alike) lists the train
with Up, Down and Remove, and adds an add-on at the back. Parts are drawn as the game draws them (Sean, 2026-12-02): in the game from its
own box shapes (`DesignEngines.GameMesh`, `DesignParts.Engines.cs`), on the page from the part files built into it (`DesignEngines.PartText`,
a round box along its "front"), and the push shown and warned about follows `ConstructWorks`' rules: the works
a bell needs (a quarter push without them), an XS train's zones (hot, then feed, then supply), one bore and its length.

In the game (`DesignParts.Engines.cs`) the socket is a design module socket (`ModSockFn`, kind Engine, Opening, as deep as the train
reaches), the plug sits on its face, the nozzle on the plug's top middle socket of its own class and the train front to back from the
bell's "train" socket, each a real part, so the engine is a module: it ejects, locks and swaps as any module does, a player's own welded
engine on a plug of that size fits the socket, and `ConstructWorks` finds the train (through the plug and plate) and decides the push. A design's fuel tanks
feed its engines and their injectors with no pipes. `--design-check` prints a line per engine with what the game made of it. Not yet: a Bore
Adapter always faces bell-forward, so a train can step its bore one way only.

### The Dynamic engine (Sean, 2026-12-06)

"Dynamic engine" in the Engines group is one engine at any **diameter**, 0.3 m to 25 m in 0.1 m steps (`Piece.EngineD`, saved as
`engineD`; a Diameter slider and field in the panel), with any **stack** of the engine-train kit behind its bell (the same piece list as
the other engines; it starts with Reaction Chamber, Fuel Injector and Igniter, and adds a Turbopump Drive when grown past 2 MN). Every
piece is the kit's XS part pressed to size on the Housing die (`Pressed Part (housing.P hollow WxWxL steel)`, `DesignEngines.KeyOf`):
across is the diameter, length keeps the XS piece's aspect, and a chamber and injector are lengthened so what they serve keeps up with
the bell, which pushes by its area (750 kN/m2: 21 kN at 0.3 m, 3 MN at 2 m, 96 MN at 20 m; `PressParts.ToPress` drivenozzle). The
socket is a round module socket of the bell's width, at least 0.8 m: the 1-4 m files at whole metres, else a pressed round socket
(module-sockets.md "Round sized sockets"), with the plug to match; so a capital engine still plugs in, ejects and swaps whole. The
designer draws the stretched XS parts (`DesignEngines.KitPart`); the game builds the pressed parts. For neighbours (the shroud thread):
`DesignEngines.SocketDiameter(p)` and `LipOut(p)` give the hole's diameter and how far the bell's lip stands off the skin. Not yet:
the diameter field on the web page.

### Socket plates follow the skin (Sean, 2026-12-04)

`DesignSocketPads.cs`. A socketed engine's plate (with its plug, bell and train) and a module socket's plate are laid out square on the
ship's grid as before, about the piece's foot, then turned as one onto the skin's own slope, across the ring and fore and aft (`Where`
gives these pieces the skin's run, as windows have it). In game they ride one freeform weld on their band (`DesignParts.Pieces.cs`
`TiltPlate`, `Element.Free`, a `JointType.Fixed` element in `BuildSteps`), every part on that segment's own grid; a thruster on such a
segment reads its push and place in the body's frame (`ConstructThrust`). A socket on a plate off the 90-degree grid keeps its room,
face and a module's fit in its plate's own frame (`ModuleSockets.TiltSeg`, `FrameWorld`; other frames' boxes and hulls are tested
against its room as they lie), so it takes modules by hand, by a fitter and at a design's build as any socket does. A module socket's
plate lies on the plane fitted through the skin under it (not one facet's normal at its foot); an engine keeps the normal at its foot,
its thrust's line. A flat plate on a curved skin still stands off it towards its rim, so it is lifted `Clear` (2 cm) over the highest
skin under it and a skirt in the skin's colour (the `.pad` element, no collider) closes the gap down to the skin, from an engine's
ring face (its layout's first step out) or a plate's face. A socket's rounds' store sinks in until it is under a curved skin
(`StoreUnder`). The skin is never cut. A recessed piece keeps its well, square; past
the body's joints or freeform welds a plate stands square, logged. The designer draws the same turn, lift and skirt (`PieceMesh`; the
game's piece look is drawn `square` and turned with its segment).

## The Ship Designer Console (Sean, 2026-11-28)

A placeable desk (Launch and landing, `Constructs/Parts/ShipDock/ShipDesignerConsole.json`, made by `ShipDockParts.cs`, `"shipDesigner": true`).
The use key at it opens the designer over the match on the player's own design, the one the main menu's designer keeps
(`shipdesign.json`, `ShipDesignStore`): no ship is edited and nothing goes to the server. Save and Save as write it (Load opens one from there) to the
ShipDesigns folder, and the Creative parts menu's Designs tab spawns it (the open design is listed there too). It closes on
Esc, a local reset, death, or walking more than 6 m from the desk (`Program.SandboxDock.cs`). A ship already built is edited at
a Ship Docking Station instead. Slicing is not here: a design is sliced at a Planner Console (below).

## Slicing (Sean, 2026-11-28)

**Moved to the Planner Console (Sean, 2026-11-30).** The Ship Designer keeps the shape only: it has no Slice tab and no Send. The
Planner Console's panel (`UiPlanner.cs`, its Slice tab) lists the player's designs; picking one opens the designer as that works'
slicer (`Ui.OpenShipDesignerSlicing`, `ShipDesignerPlanner`): the Slice tab alone, the shape locked (no shape keys, wheel or bar
buttons), nothing written to `shipdesign.json`, and Send sends the pieces from the console (`Program.SandboxPlanner.cs`). The slice
(the same `"slice"` object below) is kept per works, not in the design: `SliceStore` (`Slices/<world>.json` in the save folder,
`{ "works": { "<x,y,z of the console>": { "<design>": slice } } }`), loaded into the design when the slicer opens and kept when it
shuts or sends. A slice still in an older design file is ignored by the slicer. Production.md "The Planner Console" has the rest.

A design's skin cut into production pieces: plain Hull Sections (`HullLoft.Section.cs`) the works make (sheet, Panel Former, dress,
Bake Oven) and a Building Station fits back where they sat (since 2026-11-30 each skin is sent dressed, a baked part a line's station
builds and an oven bakes: production.md "Skin bakes"). Design page with drawings: https://claude.ai/artifact/PhSEGdPJN19KGxzULiiQoG;
the three threads' contract: `/mnt/project-files/ship-slicer/CONTRACT.md` (project files). The model is `DesignSlice.cs`:

- Settings in the design file's `"slice"` (written only when not the default, and left out of a spawned ship's hash by `DesignParts.Canon`
  and of the checks' cache key): bands `h` (strips at a height) or `v` (rings along), the band size, Snap (a horizontal band's edge on
  the nearest profile corner, or a corner added there), the largest piece (`oven` 20 x 6 m, `ovenXL` 50 x 34 m, `section` 32 m) and the
  hand cuts (`h` a height, `v` a z, kept hull-local; the commands and the scene give them in design metres). A hand cut slides off any
  piece on the skin (`DesignSlice.Clear`). Commands: `setSlice`, `addCut`, `moveCut`, `delCut`, `resetCuts`.
- A Hull Section is one straight loft, so a body is first split into runs of stations whose loft is straight (`DesignSlice.Runs`); every
  run end is a cut. Inside a run the auto bands go one way; a horizontal strip past the largest piece gets joints, staggered band to band;
  a ring's girth (or a strip's height) past the largest piece's short side is split by facets. Each side's profile gets the keel's and
  the spine's middles, as the designer's skin path has them, so port and starboard pieces close the keel and the spine.
- The scene's `slices` (pieces with key, sizes, the smallest limit each fits, outline and a 2 cm proud mesh; cut lines) and
  `DesignSlice.Blueprint` (a flat blueprint `NAME (sliced)`, keel bands first, every piece welded freeform onto the first).
- `--slice-check [NAME|FILE] [--dir h|v] [--size M] [--snap on|off] [--limit ...]` slices headless, makes every key into its part and
  writes the blueprint to `slice-check.json` beside the DLL. The New Horizon template: 76 pieces horizontal at 3 m, 158 vertical at 4 m, all
  made, in about 40 ms.

## Flying a design (Karl, 2026-11-26)

**Out of a planetoid's pull** (brief S, 2026-12-05): `--design-check NAME --ascent [--map Tangle] [--station-orbit M]` builds the design on
the planetoid's ground at the pole and flies it from its Bridge Helm as a player does: Shift (the hover climbs at about 10 m/s), Shift and W
from 200 m up, out of the bubble, then W in space until the orbit's low point is 1 km up. A clean 10 s burn then gives the litres a metre a
second (the velocity change less gravity's), and the rest of a trip to a station's orbit round the primary (default 40 km, the Highport) is
worked out on paper: out of the planetoid's pull and a Hohmann transfer. It fails past 75% of the tank (`DesignCheck.Ascent.cs`, lines
`[ascent]`). The Depot Shuttle (the survival start's wreck, `Constructs/Designs/Depot Shuttle.json`: the Grafter's hull and drives with a
helm, three passenger seats, a bunk, a suit locker, life support and a small hold) leaves Tangle in about 5 minutes on 690 L and needs
about 740 L of its 2,000 L to reach Caledon Highport. What a starter line must make to build it is in the project file
`survival-start/shuttle-line.md`.

A spawned design flies from its own helm on its own drives and RCS; nothing is turned into the shipped parts. All the mapping
is in `DesignParts.cs` (the bill of materials):

- **Fill a body with a room** (Karl, 2026-11-28; `DesignEditor.FillHull`, op `fillHull`): with a side pod or a nacelle picked as
  the Interior tab's Body, "Fill with a ..." lays one room of the kind picked to draw on that body's deck (its first, or a new one):
  out to the skin (ToHull), running on into the nose and stern, its ends brought in until no sample pokes out. The tickbox "Same in
  its mirrored partner" does the same in the mirrored pair's other copy, or in a body of its own at -x (same y and z; its deck of
  the same rank, or a new one level with ours). Refused on the main hull, where a room is already, or when the deck is taller than
  the body (the Pod pair preset is 2 m inside: too low for a 2.2 m deck).
- **Seats** (`DesignSeats.cs`): a Seat socket dropped on the skin by a room (or linked to one) stands on that room's floor,
  facing the bow (turned by Turn). Its role is Helm, Captain, Gunner, Engineer, Navigation, Sensors, Comms or Passenger; in the
  game it is a seat part on its own element, the Helm the drive seat, the others the cockpit stations' kinds where one
  matches. The design checks warn when a ship with drives has no Helm. F on the hull sits you at the free helm.
- **Weapon sockets** (Sean, 2026-11-30: "the Ship Designer names a weapon design per socket"; brief F, Sean 2026-12-02: the old
  fitted guns, the PDC socket, the gun sponson, the railgun sockets and the torpedo sponson are retired; `DesignWeaponMounts.cs`,
  `DesignParts.Turrets.cs`): every weapon piece is a game part. Module socket S and M are the game's Round Module Socket 2 m and
  3 m, taking a turret in Opening style; Hardpoint socket S and M the square Module Socket 1x3 and 2x3, taking a fixed gun in Proud
  style (its guns fire along the socket's -z, laid towards the piece's +Z); Missile box socket the Module Socket 2x3 and Missile
  cells socket the 3x3, taking a launcher (Box or Cells) in Opening style; Spinal socket a Round Module Socket 2 m on the bow face
  taking the Spinal Cradle module. Each plate's face lies on the skin, square to the ship's nearest way (logged past 15 degrees),
  drawn as that part, its face just proud of the skin (`PieceWeapons.GamePartOf`). Hull mount S, M and L and Turret ring S, M and L
  are the game's Hull Mount and Turret Ring parts themselves (`Element.Real`), with no gun and no designer trunk: a turret is a
  module on a socket now. Old designs convert on load (`PieceWeapons.Migrate`, logged per piece): a PDC socket becomes an empty
  Module socket S; a gun sponson, or a mount with a fitted gun, a Module socket S or M with the Module Turret of its size; a railgun
  socket a Hardpoint socket M with the Module Hardpoint M Cannons; the spinal railgun socket a Spinal socket with the Spinal Cradle;
  a torpedo sponson (or a fitted torpedo) a Missile box socket with the Missile Box. The text keeps `"fit": ""` so a design's hash
  doesn't move. The shipped New Horizon and Horizon Freighter carry the converted pieces (their torpedo rooms shrank by 1 m to
  take the box's 2.25 m; the 4.5 m Cells would need a room moved). The piece names its turret (`Piece.Module`): the game's editor lists "(empty)", the shipped Module Turret of its
  size and the player's own Weapon Designer designs of its size (`WeaponDesignStore`); a player's design also carries its JSON
  (`Piece.ModuleDesign`, written only when set), so it travels with the ship's text to the host, which makes the turret's blueprint
  again from it (never a client's text). The designer reserves its trunk and works as a hologram (the shipped turret's depth for its
  size) and warns when a room or the skin clips it; in the game the socket's Opening takes the depth `WeaponDesignCheck` asks for,
  and a room shell in its way blocks the fit as on any socket (the design's own skin is passed: its collar stands for the cut).
  Socket visuals brief S2 (2026-12-03): an empty Opening socket, a Turret ring and a Hull mount show the part's blanking cover
  (`PieceWeapons.Covered`, module-sockets.md 2.1 "The blanking cover"), a Hardpoint socket's Proud plate is drawn whole as the game
  draws it, and the cladding round a round mount keeps clear on a circle just past its flange (`PieceWeapons.RoundClear` plus the
  plates' own clearance, cut on a fine outline) with a trim ring of the flange metal over the plates' cut edge, laid on the skin's
  curve (`PieceWeapons.TrimRing`). The old 16-sided designer trunk of a Turret ring went with brief F: the ring is the game's part,
  its bore under the cover. When
  the body is built in Creative, each named turret is built and fitted by the socket's rules (`ConstructEdits.FitBody`), a step a
  turret (`--design-check FILE --creative` shows the sockets and what each holds); in Survival the socket stays empty for a works to
  supply (logged). Fed and wired (2026-12-01): the plate joins the systems pass as a gun, wired from its nearest Gunner seat's
  Fire Director (else the helm's) into its Data 1, which passes the order through the plug to the turret's guns
  (`ModuleSockets.PassWires`), so they lay on the gunner's look (bearing and trunnion) and fire on his key; each socket gets a hidden
  Ammo Container (0.5 x 0.4 x 0.5 m, 400 rounds, on a 2 m socket; 0.7 x 0.5 x 0.7 m, 980 rounds, on a 3 m) just in under the skin
  beside its room, filled as a spawned ship's boxes are and linked from its Ammo out into the plate's Ammo A, where the turret's
  trunk and loader take rounds. A Shell magazine that feeds the socket (linked, else the nearest) holds the store instead
  (a 1 m cube in its drum, 4,000 rounds). `--design-check FILE --creative --systems` fires them and logs the stores and
  magazines second by second. Not yet: the Planner Console ordering turrets, a shipyard's price for them, and the skin cut under
  the plate. The web page shows the name only; the pick is the game's.
- **Mining buckets** (ore extraction kit, Sean 2026-12-01: every extraction piece is a loose part and a designer piece;
  `DesignMining.cs`, `DesignParts.Buckets.cs`): the Mining group's Digging, Grading, Trenching and Rock buckets, Dragline bucket,
  Dipper, Clamshell half, Wheel bucket and Ladder bucket each stand on a 0.9 m mounting pad on the skin, edge towards the piece's +Z,
  mouth out of the skin. The piece's size is the bucket's edge width, 2 m at size 1 (0.5 to 8 m). The designer draws the bucket as a
  guide to its size (a door leaf, so the game leaves it out of the pad's element); in the game the pad is the element and the bucket
  is the Bucket die's own pressed part at that width (`DesignParts.BucketKey`: the nearest knot's plate grown alike), added on the
  pad and welded by its "under" socket once the body is built, with the part's looks, store and scoop, so it digs, holds, pours (the
  Dipper's door on its Trip wire) and comes off as a loose bucket does. Creative only, as a turret is; in Survival the pad stays bare
  (logged). `--design-check FILE --creative` logs "fitted N bucket(s)". Not yet: an arm or boom to swing one (pieces E to H).
- **Light bars** (`DesignLightBars.cs`, Karl 2026-11-27): a glowing strip in a dark channel, with its length, colour and
  brightness. A Light bar goes on the skin (along the hull it follows the skin's curve, turned it runs straight across). Its
  Cladding setting says how it meets the plates: Cut (the default: the plates are cut along its whole line, run by run, and it
  lies on the skin in the channel), Flush (cut tight, the bar on a housing with its face level with the plates' tops) or Over
  (no cut; it sits on a housing over the plates). A Light bar (room) is dropped by a room or linked to one, as a seat is, and goes on that room's
  wall nearest the drop point at its height over the floor, or on its ceiling or floor (turned 90 degrees: upright on a wall,
  across on a ceiling). Its strip is a lit run of its mesh (`DesignMesh.Glowing`): the designer and the page draw it unlit,
  and the game's design shader draws a vertex whose colour has alpha 0 unlit with bloom (a lit room's ceiling strips too). In
  the game its element has no collider and holds lamps along the strip, one a straight run (split past 6 m, at most 14), always on.
- **Baked room light** (Karl, 2026-11-28, the doc "Ship lighting without hard limits"; `Source/Render/ShipLightBake.cs`): when a
  design body's mesh is merged, every steady lamp (room strips and light bars, as lines) is baked on worker threads into a light
  grid in the body's frame, 10 cm cells in bricks of 8, only the bricks that hold light kept (the New Horizon template: 149 lamps,
  31 MB, about 40 s on the cloud's 2 cores). Rays go against the design's own mesh, so walls, furniture and shut doors shadow it,
  and there is no cap on a room's lamps. The design shader reads it (`Lighting.Glsl` `ShipLight`) and leaves those lamps' live
  copies out (they are still offered, marked, for people and loose parts). The main thread only notes each part's look and pose;
  the bake places the triangles. A new grid goes to the GPU 2 MB a frame into new textures, drawn once full. When a door settles,
  only the lamps whose light gets to its old or new place are taken off the kept sums and put back, over the cells a ray through it
  could come from (2-5 s on the cloud for a Zero Day door, against 35 s for a whole bake), and the bricks that changed go up 64 a
  frame (performance audit, 2026-11-28: a whole re-bake's 31 MB sent at once made 9-22 ms frames). The bake keeps its sums (67 MB on
  the Zero Day). `--design-check NAME --light-bake` times a bake, then moves three doors and checks the door bakes' grid against a
  whole one, then turns two room switches off and checks again; a window shot waits for one with `wait bake`.
  The rays and cells are traced on the GPU (2026-11-29, step 4 of the OpenGL 4.6 plan; `Source/Render/ShipLightGpu.cs`): the
  worker still places the triangles, builds the trees and voxels, floods each lamp (now side by side on the pool) and packs the
  sums; a compute shader runs `LightOne`'s two passes lamp by lamp within 6 ms of GPU a frame (2 ms took 5-8 s for a whole bake on an RTX 4070 Ti: a slice waits on its slowest thread), the main thread sending its data
  4 MB a frame, and the sums come back in batches through a mapped buffer. With no context (a headless check) or `--cpu-light-bake`
  the CPU's tracer runs, and it stays the reference: `--light-bake --gpu` bakes in a hidden window and compares the GPU's whole
  bake with the CPU's cell by cell (Light Test, a Zero Day copy: the same rays, 0.2% of lit cells a rounding apart, 1 by more than
  2%); `--bake-budget MS` and `--frame-ms MS` (0: straight on) set the pace.
- **Baked sky** (dark-first lighting L1, Sean 2026-12-02: option B, dark where unknown, a 3% floor; `ShipLightBake.Sky.cs`): the
  same bake stores how open the sky is at every cell, so a design's own pixels no longer ask the dark interiors' camera-centred maps
  (`RoomShade`, which gave the dark bubble, the hull X and black hull sides). The grid now spans the whole mesh and 40 cm round it
  (a design with no lamp gets one too). A traced cell casts 48 rays over the sphere against the design's mesh (windows and open
  doors let them by); twice the share that leaves, capped at 1 and eased as `RoomShade` eased its share, is the share of the half a
  surface a cell and a half away faces, so a flat hull side reads 1. The 20 cm voxels are flooded from the grid's edge through air
  (the outside) and through air and glass (where the sky gets to): a cell no sky can reach is 0 with no ray, a cell of the outside
  more than a voxel from any surface is 1 with no ray, other far air takes one trace a voxel, and every cell near a surface is traced.
  The value is the w of the light atlas's direction texel; a brick with no light and a mixed sky goes into a byte-a-cell atlas of its
  own (index top bit), one all open is marked open in the index (`ShipLightBake.Open`) and one all shut is left out: the shader reads
  that as the floor. `Lighting.Glsl` `ShipRead` reads the grid once a pixel, the sky 4 cells off the surface (the share steps from
  open to none at the skin, and a cell and a half out a sloped side's filter reached back into it: dark patches on the Grafter's
  nose); sky ambient is `mix(Floor, 1, share)`, 1 past the grid,
  and `gLitAmb` follows it. The sun stays on its shadow maps. A door's bake traces the sky again within 6 m of the door's old and new
  places (`SkyReach`); a part shot off still bakes the whole body, the next whole bake waiting as long as the last took and a
  second at least (`ConstructRender.FullBakeGap`). The first-person gun reads the share at the eye, a ray to the sun through the
  still parts and the baked lamps' light there (they are no live lamps), from the smallest design's grid holding the eye, so a
  craft in a ship's bay lights the gun as its own walls (`ConstructRender.EyeSky`, `ShipLightBake.SampleLight`). Other
  bodies' pixels inside a design (a docked craft, loose parts, people) keep `RoomShade`. On the cloud's 4 cores the Horizon Freighter's
  sky takes 64 million rays, about 7 s, and its grid 38.7 MB (32.5 MB lamps alone); `--design-check NAME --light-bake` compares the
  door bakes' sky with a whole bake's too.
- **Room light switches** (Karl, 2026-11-28; `DesignParts.Switches.cs`, `DesignLightSwitches.cs`): each lit room (its ceiling
  strips, its room light bars) gets a light switch on the wall inside its first door, on the latch side 1.25 m up (a room with no
  door: its first wall), and a button by each other door wired into it. The switch is a Toggle, on at the spawn: F flips it, a
  pulse on its input flips it, and the configure tool sets its room's light colour and brightness. At the helm or the command seat,
  K opens the room lights list (`UiRoomLights.cs`; the server lets the helm reach a switch). The room's lamps follow the switch with
  a quarter-second fade, its strips' glow follows it in the shader (each switch a glow group in the glow vertices' alpha, at most 62
  rooms; a stacked design's lights have no switches yet), and the baked light takes the room's lamps out or puts them back as a
  door's bake does (about 1 s on the cloud).
  **Light switch pieces** (Karl, 2026-11-30; `DesignSwitchPieces.cs`): a Light switch (Pieces > Lights, an inside piece) dropped by a
  room goes flush on its nearest wall at its Height: laid as a short upright room light bar (`DesignLightBars.RoomLine`), then put
  on the first face the room's own clipped shell and cladding show behind it (`Snap`), so it sits on sloped and bent hull walls.
  Placed ones replace the automatic switches for their room (the first is the switch, the rest buttons); a lit room with none still
  gets them by its doors, laid by the same rule. Checks warn for a switch with no room or in a room with no lights.
- **Wear** (`DesignInterior.cs` `WornPanel`, Karl 2026-11-29): a room's interior cladding can be None, Worn or Wrecked (the Interior
  panel). A worn room's wall panels stand `WearDepth` (7.5 cm) off the wall on studs, and that cavity carries the same runs the whole
  wall long (a cable tray low, a pipe at waist height, a high bundle and an air duct), so every hole shows the same runs. Each panel
  is seeded from the room's id, its seed and the wall: whole (grimed), gone (in Wrecked sometimes leant against the wall at its
  foot), broken off part way up, or hanging off one fixing; never next to a door. It is drawn only: colliders come from the shell.
  Room floors carry no raised boxes (Karl: random blocks), Industrial or not.
- **Interior pieces** (`DesignFurnishings.cs`, 2026-11-27): reactors, batteries, life support, tanks, containers, bunks,
  lockers, consoles, galley, heads, med bay, workshop, armoury and the jump drive, each drawn fresh after the game part named in
  its description. They share the seat's socket and placing (`DesignSeats.PlaceOf`): a free-standing one stands on its room's
  floor at the point nearest the drop, a wall one backs onto the nearest wall, facing in. In the game each is solid structure
  for now (no function yet), but the Life support unit, Oxygen tanks and Suit locker, which are the game's parts (2026-11-29).
- **Hydroponics and moving runs** (Karl, 2026-11-29: "animated hydroponics setups", a long-haul ship's oxygen garden as the mood):
  the Inside gallery's Hydroponics group (`DesignFurnishings.Hydroponics.cs`) holds an NFT rack, an aeroponic tower, a tomato bench,
  an algae bioreactor, a propagation rack and the nutrient station, and a Hydroponics room kind. What moves in them is a moving run
  (`DesignMesh.Animated`, `Anims`): leaves sway, water ripples, bubbles climb the algae tubes (four phases, so neighbours differ) and
  drops run down feed lines. A run is still geometry, moved by a vertex shader from one GLSL, `DesignAnim.Glsl`, in all three
  renderers: the page (its `anim` meshes, a three.js material patched by `animMaterial`, the GLSL from `Api.AnimGlsl`), the in-game
  designer (`ShipDesignerRenderer`'s `uAnim`) and the game's design shader (a vertex's alpha `DesignParts.AnimAlpha` + kind x 2 + 1
  on a stacked design, moved alike in the depth pass, which tests equal). It works on the vertex's place in the design's frame, so the
  same piece moves the same everywhere; shadows and the light bake see it still. In game the plants make oxygen (EVA.md "Gardens").
- **Pressurised rooms** (2026-11-29): each room, room group and passage holds its own air in game; every doorway gets a sliding
  door there, gangway and ladder sockets get one too, and windows shatter. [PRESSURE.md](PRESSURE.md); check a design with
  `--design-check NAME --air`. The checks warn when one is taller than its room or won't fit its floor. The Exterior tab's palette
  (the mode `pieces`; usability step 5, 2026-11-30) is a gallery of what goes outside only: per-category filters, a search, picture cards
  under category headings. Furniture and windows between rooms are the Interior tab's Fit out; a floor piece's link to its room isn't
  drawn in Exterior, and R (Shift+R by 15 degrees) turns a picked piece there as in the plan views.
- **Thrusters** (brief E, Sean 2026-12-02: the four stand-in drives retired): a design's drives are the Engines group's game engines
  (below), and a saved Main, Small, Lift or Retro drive loads as one: Main as a Drive Nozzle M with its train, Small as a Drive Nozzle
  S, Lift as a Drive Nozzle S on the belly, Retro as a Retro pod (`DesignEngines.Retired`, `DesignRealParts.Retired`). An **RCS quad**
  or **Heavy RCS** is a block on the skin with four of the game's RCS Thrusters (80 kN) or Heavy RCS Thrusters (250 kN) on its sides,
  their bells out across the skin (`DesignRealParts.Kits.cs`); their part files say `"rcs"`, so the flight computer turns on them
  first, and the stats count their push. A **Landing leg** is the game's leg pod kit, S, M, L or XL (a pick; an old leg takes the
  size nearest its old reach): the housing on a pad under the skin, its six moving parts hung on it, built shut and settled open as
  the ship is made, worked by the helm's gear key as any leg pod. A pod hangs straight down, so it stands as far out as its pad: on
  a sloping belly its pad is deep. New Horizon flies on three Drive Nozzle M and two S astern, four Drive Nozzle M lifts on its
  belly (two mirrored pairs, before the rooms and under Engineering), eight Retro pods on its flanks at its centre of mass's height,
  four Heavy RCS quads at each end, and four XL leg pods well out on the belly's slope (tipping past 28 degrees). **Fuel and power** (Karl, 2026-11-30, the lap's step 2; `DesignParts.Power.cs`): a design with a Fuel tank piece burns fuel: each
  Fuel tank S holds 2,000 L and an L 12,000 L (by size cubed), coming full; every engine, Retro pod and RCS jet burns as its
  part file says, fed from every working tank aboard with no pipes (`ConstructPartDef.ShipPlumbed`);
  dry or with every tank shot away, nothing pushes. A design with no tank flies unfed as before (Creative test pieces). A Ship reactor
  (below) and a Battery bank (60 MJ) make the ship electrical: its Life Support Unit then
  draws 4 kW and stops with the charge (the vitals panel says NO POWER). Creative keeps a design's tanks full. Moored at a station that
  sells hydrogen, the station card's REFUEL fills the tanks off your tab (`Game/GameStationRefuel.cs`, 80 L a unit). `--design-check`'s
  sortie lines print the fuel, charge and plant output.
- **Ship reactor** (Sean, 2026-12-03; `DesignReactors.cs`, game side `DesignParts.Reactor.cs`): one room piece (group Power) that takes
  any Reactor Designer design, a ready one by name or the player's own (its blueprint's text carried in the piece, `Piece.ModuleDesign`,
  as a module socket carries a weapon design). The game builds the design once in a world of its own and keeps its plan; the piece's
  footprint, height, mass and drawing are the design's, square to the ship (quarter turns only). In a spawned ship it is the design's own
  parts, welded as the design welds them, every part that stood on the design's deck welded to the room floor's band (the deck is left
  out), its steam pipes laid along the design's nodes and its wing radiators on. Its injectors take the ship's fuel (a design's tanks are
  plumbed to them, `Construct.FuelReaches`). The retired Reactor S, M and L are read as a Ship reactor taking Turbine Stack S, M or L.
  The panel lists the ready designs and the kept ones with the design's MW, size and mass. `--design-check` prints a "reactor stack" line
  per stack (fed, rated, its look line). The web page has no reactor kit and draws the old Reactor S in its place. A mirrored or
  paired copy mirrors its layout as the designer draws it: each part's place mirrored across the design's x and its turn mirrored about
  its own x (the kit's pieces are alike across their own x), its welds by the socket at the mirrored place (an Exchanger's left mount
  for its right). The first ship that takes a design builds its plan in that step (about 30 ms for a three-stack design),
  once a process. A ship spawned before 2026-12-03 with a Reactor S, M or L loads without it (spawn the design again).
- **Flight:** a design with thrust gets a hidden flight computer by its helm, a Flight Stabilizer on the Ship pattern with no
  wires, which takes the helm (Shift up, Ctrl down, W ahead, A/D turn, as any ship). Its RCS Thrusters are RCS by name
  (`ThrustRcs`): it turns on them alone, at their spool's pace, and each translation goes on the drives the way it has a strong
  one, and the way it hasn't on every jet that pushes that way by its force (`ConstructFlight.Mix`, `LeanPush`: by name the
  retros, as strong as an RCS jet, took 2% of a stop). Let go on the way up, it holds the height where it stops (`CStab.Rising`):
  the real bells take a second or more to spool down, and pulled back to the stop it was set for, it sank as W was pressed. Spin is lost only to the air (none in vacuum), and the speed the
  keys ask for rises as the air thins, to 2,000 m/s (2026-11-29). **Flip and burn** (Karl, 2026-11-29: retros near the ground
  and for docking, flip and burn at speed): dampened, S held above 60 m/s, 400 m or more over the ground or out in space, where
  turning its stern into the way it goes and stopping on the main drive is quicker than the retros, it turns (the nose on the way
  back), the stop comes on the main drive as it comes round, and under 6 m/s the nose goes back to the look (`ConstructFlight.FlipCheck`).
  Letting go never flips it (a mouse-aimed ship letting go of W in a fight keeps its guns on). **Out in space** letting go coasts on
  its orbit (the dampeners no longer stop it over the planet and hold it up there) and the keys burn as with the dampeners off; S
  flips and burns against the nearest ship or station within 10 km (none near: S just burns the retros). Its autopilot, orders and
  crews fly their own way. `--design-check NAME --flip` sets it 1.5 km up at 150 m/s with S held and logs the flip (the proving
  ground's air does much of the stop there, so it also prints the vacuum figures).
- `--design-check [NAME]` prints the flight line and flies a sortie from the helm on the proving ground (lift, hover, ahead,
  stop, turn, hold, land), judging each leg and the world step's time (`--no-fly` skips it).
- `--design-check NAME --berths` builds every station blueprint Crew/Stations.json names (its markets and station kinds) and lists each berth against the design: box, the most it holds, and whether it moors there by a Dock order's rules (`Game.BerthFits` and the port's mass); it fails when a station has no berth for it. 2026-11-30: the Gleaner (333 t, 15 x 13 x 40 m) moors at 12 of the Highport blueprint's 16 berths and 4 of Hexkey Orbital's 19; the Horizon Freighter (384 t, 54 m long) at 8 and 2.
- `--design-check FILE --lift-ride [--rider "Buggy,part:Crate Stack"] [--lift-trace]` lets each lift platform down (F), sets each
  rider (a shipped blueprint, or `part:NAME` for one loose part) in the middle of its deck and rides it up, down and up again: it
  passes when the rider ends where it stood on the deck, level, with the lift at its stop (a rider bigger than the deck is left out).
  `--lift-trace` logs the ride four times a second, with what pushes on the rider and what each wheel stands on. Karl's rover
  (2026-11-29) clipped near the top for three reasons, each fixed in the physics, not in the lift: a wheel standing on a ship read
  every part's solid box, and a design element's is its whole bounds, so inside the hull's outline the wheels lost the deck and the
  vehicle fell onto its frame (`DeckRay` now skips boxes a part's hulls stand for and meets the hulls); a lift's ram, an element
  with no collider, still collided with other bodies as its 1 cm mass box in the middle of the well (`ConstructPartDef.MassOnly`:
  no other body, wheel or foot meets it); and a parked vehicle crept sideways on a moving deck (the wheels' hold now holds still
  against a deck moving straight). A crate on the lowered deck was also thrown off as the lift set off: a joint's push on a body
  asleep that tick is no longer carried into the next tick's warm start.

## Walking inside a design (step 4)

The groundwork is in; the walking is not yet. `DesignParts` is now one partial class: the core (`DesignParts.cs`: the
elements, the stage pipeline AddBands, AddJoins, AddPieces, AddRooms, AddDoors, AddRisers, AddSystems, the kinds' tables
and `PartOf`) and a file per kind (`.Hull`, `.Pieces`, `.Rooms`, `.Doors`, `.Risers`, `.Systems`, `.Templates`). An element
can now carry boxes, a door, a ladder, a seat turn, a segment and joint, and wires, and `BuildSteps` adds the joints and
wires. Today a room's floor is still a slab welded to its band (the room's own shell replaces it later), and no doors,
ladders or lifts are made yet; F on a design's door, ladder, hitch, dock or lamp is no longer sent to the helm.
`ProtocolVersion` is 475, since a design key now names elements an older peer builds differently. `--design-check`
gains `--fingerprint` (prints only the hashes of the elements and of the built body, for a before and after, and stops),
and `--walk`, `--doors` and `--systems` (stubs for now, which say "not made yet"). The test tools spawn designs too:
`--window-shot --design NAME|FILE` sets one down in front of the host's player, its elements answering the verbs by id,
name, kind or role (`sit Helm seat`), and `--ladder-check --design NAME|FILE[,...]` climbs a design's ladders.

**The hollow hull** (DesignParts.Hull.cs). The skin collides as thin plates (`PlateM`, 5 cm, thickened inwards), one a facet
of the loft between two rings plus strips across the two true end caps, so a person fits inside; the rings between bands
are open. A facet is plated where the designer's own skin mesh covers it, so every socket's opening, connection mouth and
cutting body the designer cut is left open: a facet covered whole is one plate, one covered in part is tested in 20 cm cells
merged into rectangles. Joins' and pieces' colliders are kept out of the rooms and out of the sockets' openings (split by
the side they are on, so a hatch keeps its frame; a fitting wholly inside a room keeps its collider). A design's colliders
are held to `MaxHulls` (the overflow is logged). `--design-check NAME --hollow` prints the counts, stands a person in each
room, measures each opening's clearance, drops a chest on the spine at 8 to 153 m/s (tunnelling) and drops the ship rolled.

**Holes and poke-through: `--design-check NAME|FILE --gaps`** (2026-11-29, DevTools/DesignCheck.Gaps.cs) checks the meshes the game
draws (every element's look), headless, in 2-4 s a ship, with no drop or flight. From a grid of points inside each room (kept where a
room's own shell meets four of six axis rays) it casts 64 rays for **leaks** (a ray that meets nothing went out to the sky) and 26
chords for **lining** holes (the first thing met is the bare skin: a wall cut wider than what fills it) and **poke-through** (the first
thing met inside the room's box is a join, armour or an outside piece). It also walks every open edge of each body's bare skin
(`HullMeshes`, cladding left out) for **seams**: an edge more than `--gap-cm` (2) from every other mesh, with a line through the hole
from something to the sky (a collar or frame that stands off but covers it is not a fault). Findings are grouped by place (0.6 m),
named with the elements nearest, and each place is a failure. `--gap-trace "X,Y,Z,DX,DY,DZ;..."` prints what rays meet and
`--gap-slice "Z X0 X1 Y0 Y1"` the triangles crossing a plane, and `--gap-doors` each room's doorways as its shell takes them, to look into one. `--ops FILE` runs designer commands (one JSON a line)
on the design first, to check a variant; `--ops-save OUT.json` writes the design after them (a design built from commands, headless: `addPiece` and
`placeInside` take world points, so no skin `t` is worked out by hand).
