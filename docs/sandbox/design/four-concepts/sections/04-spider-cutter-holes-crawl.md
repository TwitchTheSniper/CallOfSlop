# 4. Spider shell, part 3: the cutter, holes, leaks and crawling through

This section covers how the Spider cuts, what a hole is in the game today, what a real 0.3 m hole needs in each kind of surface, the air that leaves through it, and how the drone gets through its own hole. It assumes sections on the frame and on surface walking (the Spider can already stand on a wall with its own up vector).

Facts marked **checked** were read in the code on 2026-11-30 (protocol 515). Anything else is marked UNVERIFIED or is a proposal.

## 4.1 What exists today (checked)

| Thing | Where | What it does |
| --- | --- | --- |
| Real holes in parts | `Source/Constructs/HullHoles.cs` (984 lines) | A holed part is a named run-time part whose name is its key: `Holed (BASE | x,y,z,dx,dy,dz,ux,uy,uz,w,h,l;...)`. Each hole is a **rectangular tunnel** in the part's frame: mouth centre in cm, direction and up in thousandths, half width, half height and depth in cm. `MaxHoles = 4` per part (holes plus seal sleeves). Every peer rebuilds the same part from the key, so saves, blueprints and the wire carry it as text with nothing new. |
| Which parts can be holed | `HullHoles.Refusal(ConstructPartDef b)` | Only file parts with role Frame, Panel, Foundation, FuelTank, FluidTank or Storage, with no joint, rotor, work boxes, panels, explosive, envelope or breach block. A part **made at run time is refused** ("made at run time"). |
| How a box is cut | `HullHoles` summary | A plain box loses the tunnel along its dominant axis and becomes up to four boxes round it. A thin hull facet (`"shape": "hull"`) is cut in its own plane into up to four convex facets. Any other shaped detail the tunnel reaches is dropped. Pieces thinner than 4 mm are dropped. Mass follows the volume left. |
| Limpet breach | `Source/Constructs/ConstructBreach.cs` (458 lines) | `OpenHole(ConstructWorld world, Construct b, int cutter, Construct c)`: after `HoleTicks = 10 * World.TickRate` on one spot it cuts one tunnel 1.1 m wide (`HoleHalfW = 0.55f`) by `HoleTall = 2.1f`, as deep as the room behind (`RoomBehind`, at most 6 m, or 1.2 m blind). Every part the tunnel crosses is swapped for its holed self; a fitting under 2.5 m that cannot be holed is destroyed. Then `Seal` adds a sleeve. Sets `c.Dirty`, adds to `world.StructureDirty`. Steps at 10 Hz (`StepEvery = 6`). |
| Bore holes | `Source/Constructs/ConstructBores.cs` (558 lines) | `Cut(world, body, part, at, dir, calibre, depth)` queues a square tunnel in `ConstructWorld.HolesWaiting` (at most 256). `Step` cuts the queue every `HoleEvery = 12` ticks within `HoleBudgetMs = 2`, because a broadside cut in one tick once cost 8 to 28 ms. Refused parts keep a scorch mark (`BoreMark`, drawn only, not saved). |
| Room air | `Source/Constructs/ShipRooms.cs`, `DesignParts.Air.cs`, `docs/sandbox/PRESSURE.md` | Ship Designer ships hold air per compartment. Each compartment has one shell part (`AirShell`: walls, floor and ceiling as one part). `CfgKey.Hole` on that part is the hole area in m2. `ShipRooms.Hit(Construct c, int part, float taken)` adds `taken * HolePerDamage` (0.0004 m2 per damage point) up to `MaxHole = 4f`; a wrecked shell counts 4 m2. |
| Flow | `ShipRooms.Step` | Server only, 10 Hz spread over ticks by body (every 5 s when nobody is within 400 m). Choked flow: mass rate `119 * A * (density difference)` kg/s, integrated as an exact exponential. 3 to 6 microseconds per step on the Zero Day, no allocations. |
| Bulkheads, life support | PRESSURE.md | A compartment losing more than 0.005 atm/s straight outside shuts its open doors and raises `RoomAir.Alarm`. Life support refills a compartment at 0.6 kg/s (3 kg/s per ship) unless its group is open to outside by more than 50 cm2. |
| Air on the wire | `CBodyKind.Air` (protocol 503) | u16 body, u8 count, u16 per compartment pressure in 1/40000 atm, on a 0.002 atm change and every 2 s. Clients never step air. Hole area rides the part's settings in the body record and the save. |
| Ship Designer hull | `Source/Constructs/DesignParts.cs` (1320 lines), `DesignParts.Hull.cs` (770) | A design is a body of run-time elements keyed `Design (#hash) element`. It draws as one merged vertex-coloured mesh (`Look`) and collides as convex hulls: the skin as hollow thin plates, rooms as hidden boxes. Compartments and ways are derived on every peer from the design hash, so nothing about them is sent. |
| Player body size | `World.cs` | `PlayerRadius = 0.4f`, `PlayerHeight = 1.8f`, both multiplied by `BodyScale`. At scale 0.2 the Spider's capsule is **0.08 m radius, 0.36 m tall** (0.12 m prone). `World.Gravity = 18f` m/s2. |

Two consequences drive the plan:

1. Today's holes are **rectangles**, not circles, and steel construct parts already take them. A Spider hole in a plate, frame or tank is nearly free.
2. Ship Designer elements are run-time parts, so `HullHoles` refuses them. A bore through a design ship leaves only a scorch mark and a hole area in the air model. Real geometry in design skin is new work, as the spec says.

## 4.2 The cutter

### Boom geometry (decided by Karl)

The cutter never works under the drone. The Laser rides a telescoping boom under the belly:

- Stowed: boom retracted, swing arm folded back. Walking pose.
- Deployed: the cut centre is **0.41 m ahead of the nose** along the drone's forward axis, on the surface it stands on. The arm sweeps a **0.3 m diameter circle** (circumference 0.94 m).
- The Punch version, as specified, still punches under itself. **Default taken:** move the ram to the boom too, so one rule and one code path serve both. This was offered to Karl and is undecided.

The cut point is found by one ray from the boom tip along the drone's down (minus its surface normal), at most 0.25 m long. No hit means "nothing to cut" (the boom hangs over an edge).

### State machine (server authoritative)

New file `Source/Constructs/ShellCutter.cs` (proposed), stepped at 10 Hz per active cutter, like `ConstructBreach.Step`.

| State | Enter | Lasts | Exit |
| --- | --- | --- | --- |
| Stowed | default | | Cut key held, standing still, grip over 1 g: go to Anchoring |
| Anchoring | boom slides out | 2 s (120 ticks) | Anchored. Speed is 0. A magnet clank sound event at the feet. |
| Piercing | laser on at the ring's start angle | 8 s | 5 mm hole: 0.2 cm2 added to the room's hole area. Hiss and glow on the inside face. |
| Ring | arm sweeps | 0.94 m divided by the material rate | Kerf area grows with length (see 4.5). Stops at 0.89 m. |
| Tab | last 5 cm | 5 cm divided by rate | Plug freed: the hole is made (4.4). Go to Cooling or Stowed. |
| Paused | heat full, charge empty, grip lost, or key released | | Progress is kept on the cut record. Re-anchoring within 0.05 m of the same centre resumes. |
| Line | Cut key held while walking | while held | A line kerf at the walk speed capped by the material rate. Cuts cables and pipes (1 to 2 s each); makes no plug. |

### Cut rates

| Material | Rate | A full ring |
| --- | --- | --- |
| Interior wall, door leaf | 3 cm/s | 30 s |
| Plain design skin, light plate | 2 cm/s | 50 s |
| Heavy plate, hull frame | 1 cm/s | 1.6 min |
| Armour | 0.5 cm/s | 3.2 min |
| Glass, rubber | 4 cm/s | 25 s |

The material comes from the part under the ray: its armour value and role for construct parts, the element kind (skin, room shell, door, glass, `DesignParts.Armour.cs`) for a design. The exact mapping from armour points to these five classes is UNVERIFIED and needs a small table in data (`Constructs/Shells.json`, a `cutRates` block).

### Laser heat and charge

- Heat is a number 0 to 1. Cutting adds 1/90 per second in air and 1/50 per second in vacuum (`Eva.Vacuum` decides; the radiator is the only cooling). At 1 the cutter pauses until heat falls under 0.5. Cooling when idle: **proposed** 1/30 per second in air, 1/60 in vacuum.
- Charge: the pack holds three plain-skin rings, so 150 s of beam time. Armour therefore takes more than one pack per hole (192 s). **Default taken:** charge is spent per second of beam, not per hole, so armour needs a trip back to the pod. Battery power doubles the charge. The RC Engine recharges the pack in the field at a proposed 1 s of beam per 4 s of running.

### Punch stitch

24 holes round the same 0.3 m ring, 2 blows each, 48 blows. No heat, no charge; it needs the air bottle (refilled by the compressor from the same power). The Punch ignores the material rate above heavy plate: **proposed** 0.6 s a blow on anything up to heavy plate (29 s a ring) and 1.2 s on armour (58 s). Each blow is a loud sound event with a hearing radius about four times the laser's hiss, and each stitch hole leaks: 24 holes of 12 mm give 27 cm2, close to the laser kerf. The web between stitches breaks on the last blow, which stands in for the Tab state.

## 4.3 Where a cut is stored

A cut in progress is small server state, not geometry:

```
struct ShellCut            // proposed, in ConstructWorld.Cuts (List, cap 64 per world)
  ushort Body; int Part; Vector3 PartKey;   // found again by Pos, as BoreMark does
  Vector3 Centre, Normal, Up;               // part's segment frame
  ushort DoneMm;                            // kerf length cut so far, 0..942
  byte Kind;                                // 0 laser ring, 1 punch ring, 2 line
  byte Stage;                               // pierce, ring, tab, done
```

It is drawn on every peer as a glowing arc that cools (the bore marks' renderer, `Program.SandboxBores.cs`, already draws a hot rim that cools). It is **saved**, unlike bore marks, so a half-cut ring survives a reload: about 40 bytes each, in a new section of the world save. Finished cuts are removed once their hole exists.

## 4.4 A real 0.3 m hole in each kind of surface

**Shape.** `HullHoles.Hole` is a rectangle. **Default taken:** the Spider's hole is a square tunnel of half width and half height 15 cm (`W = H = 15`), with a round scorch rim drawn over it. A square of 0.3 m passes the 0.16 m wide capsule with 7 cm to spare each side. A true circle needs a new shape flag in the key and new cut code for boxes and facets; it is not worth it for a hole this small. Open question for Karl: is a square hole with a round burnt rim acceptable?

| Surface | Today | What the Spider needs |
| --- | --- | --- |
| Steel construct part (plate, frame, foundation, tank, storage) | `HullHoles.WithHole` works | Call `ConstructBores.Cut`-style queueing with a 0.15 m half size and depth = part thickness along the normal plus 0.1 m. Nothing new. |
| Construct part that refuses holes (machine, door, lamp, anything with a joint) | Scorch mark only | The ring cannot finish. The HUD says "Can't cut this: NAME" at Anchoring, before any time is spent. A door leaf is the exception the spec wants: see below. |
| Door leaf (construct door or a design's `adoor`/`door` element) | No holes | **Default taken:** no geometry. A finished ring on a door leaf sets the door's way open by 0.07 m2 in the air model and marks the leaf as passable to Spider-scale bodies only (a flag on the cut record). The Stinger shorting the panel is the intended way through doors. |
| Glass (window pane, canopy) | Shatters whole when broken | A ring at 4 cm/s. On Tab the pane shatters by the existing rule (`Element.Glass`). Simple and already synced. |
| Part already at 4 holes | Refused | Refuse at Anchoring with "This plate is cut to pieces". |
| Ship Designer skin and room shells | Refused (run-time part); air only | New work, below. |

### Ship Designer surfaces: two steps

**Step 1, scorch ring and air only (ships first).** The finished ring adds 0.0707 m2 to the compartment behind it and leaves a saved scorch decal. No geometry changes, so the drone cannot pass. This is honest only if the HUD says so; it is a stopgap.

**Step 2, real holes.** A per-body list of skin cuts, because the design itself (and its hash) must not change:

- `Construct.SkinCuts`: at most **16 per design body** (proposed), each a `HullHoles.Hole` in the body frame plus the element index it pierces. 16 by about 30 bytes is under 500 bytes a ship.
- Geometry: when a cut is added, the element's working def is remade as a new named run-time part, key `Holed (Design (#hash) element | tunnel)`, reusing the `HullHoles` key format. This needs (a) `Refusal` to admit design skin and shell elements, (b) a cutter for the merged `Look` mesh (drop triangles wholly inside the tunnel, clip those crossing its four planes, add four rim quads through the skin thickness), and (c) the thin-plate convex hulls split into up to four convex hulls round the square, which is the same sum the hull-facet cut already does. Room shells collide as hidden boxes (`Element.Boxes`), which the existing box cut handles.
- Cost: the cut runs through the `HolesWaiting` queue and its 2 ms budget, never in the tick that finishes the ring. A design's merged mesh is big, so the mesh rebuild must touch only the pierced element's vertex range. Whether `Look` keeps per-element ranges is UNVERIFIED; if it does not, that is the first task.
- Key length: `ConstructParts.MaxRuntimeName = 240`. A design element key is about 30 characters and each tunnel about 45, so four holes fit. Checked by arithmetic, not by a run.
- `--design-check NAME --gaps` and `--air` must be run before and after on the shipped designs, since this changes what a skin element is.

### Skin, void, room: one layer per cut

The Limpet cuts one deep tunnel through everything to the room. The Spider cuts **only the layer its boom touches** (depth = that layer's thickness plus 0.1 m). On a design this gives three cases, decided by `AirLayout.CompAt` at a probe point 0.2 m behind the cut:

| Behind the cut | Air effect | Plug |
| --- | --- | --- |
| A compartment (the room runs out to the hull, or the drone is cutting a room wall from a void) | 0.0707 m2 added to that compartment's shell part via `CfgKey.Hole` | Blows out if the room is above about 0.1 atm over the cutter's side, else falls in |
| A void between skin and rooms (cofferdam, engine arm) | None | Falls in; no hiss, no alarm |
| Another compartment on both sides (interior wall) | **New:** an extra way between two compartments of 0.0707 m2. `ShipRooms` has ways only from the design, so this needs a small per-body list of extra ways (at most 8), stepped with the others | Pushed towards the low side |

The interior-wall case is the one real change to the air model. Without it the Spider could cut between rooms with no air moving, which players would notice at once.

## 4.5 Leak maths with the game's own flow rule

The game's rule is mass rate = 119 x A x density difference. For a compartment of volume V venting to vacuum this is an exponential with time constant **tau = V / (119 A)** seconds, and the half-pressure time is 0.69 tau. Initial pressure fall is 1/tau atm per second.

| Opening | Area | 30 m3 cabin: tau | Half pressure | First-second loss | Trips bulkheads (0.005 atm/s)? |
| --- | --- | --- | --- | --- | --- |
| Pierce, 5 mm | 0.2 cm2 | 3.5 hours | 2.4 hours | 0.00008 atm/s | No |
| Full kerf, 0.94 m by 2 mm (spec counts 3 mm: 28 cm2; spec text says about 20 cm2) | 20 cm2 | 126 s | 87 s | 0.008 atm/s | Yes, in rooms under 48 m3 |
| Punch stitches, 24 by 12 mm | 27 cm2 | 93 s | 65 s | 0.011 atm/s | Yes, under 64 m3 |
| Open 0.3 m hole (round) | 707 cm2 | **3.6 s** | **2.5 s** | 0.28 atm/s | Always |
| Open 0.3 m square | 900 cm2 | 2.8 s | 1.9 s | 0.36 atm/s | Always |

**This contradicts the concept page.** The spec says a 0.3 m hole vents a 30 m3 cabin to half pressure "in under a minute: a slow, nasty leak, not a blow-out". Under the game's existing choked-flow constant it is half pressure in about 2.5 s, which is a blow-out for a small room. A 300 m3 hold takes 25 s. Options: (a) accept it, since the bulkheads then shut and the loss stays in one room, which is good counterplay; (b) give Spider holes an effective area factor (a ragged plug edge, say 0.25); (c) change the constant, which would retune every hole in the game and is not recommended. **Default taken: (a)**, and the hole's air area is the round 0.0707 m2 whatever the geometry's shape. Karl should confirm.

**Life support masks the kerf.** At 1 atm (about 1.2 kg/m3) a 20 cm2 kerf loses 0.29 kg/s. Life support fills at 0.6 kg/s while the opening is under 50 cm2, so a ship with stock keeps the room at pressure during the whole ring and only its air stock falls. Whether the bulkhead trigger reads gross loss or net pressure fall is UNVERIFIED; if net, the kerf never trips bulkheads on a ship with working life support, and the new hull contact sensor becomes the only warning. That is arguably the right saboteur fantasy, but it must be a choice.

**Plug blow-out.** Force on the plug = pressure difference x area: 101 kPa x 0.0707 m2 = **7.2 kN** at 1 atm. Plug mass is area x the skin's areal mass (`DesignStats.SkinKgPerM2`; value UNVERIFIED, assume 40 kg/m2, so about 3 kg). The plug is a short-lived loose body, not a construct: spawn it with speed v = sqrt(2 x F x d / m) over the skin thickness d, capped at **20 m/s**, along the normal towards the low-pressure side. Under 0.1 atm difference it drops in at 1 m/s and falls by local pull. It deals 8 damage to an unsuited person it hits and is removed after 10 s or made into a 3 kg scrap item the Spider can carry (lift 0.1). **Default taken:** a visual debris body with one damage ray at spawn; no persistent plug item in the first build. Because the boom puts the cut 0.41 m ahead, the plug's path never crosses the drone when it blows away from the room. When the drone cuts from inside a room towards vacuum the plug leaves outward, also clear.

**Wind on the drone.** A 1 atm difference across a 0.3 m hole pulls on a body within about one hole diameter. The Spider is anchored (grip 4 g on steel) during the Tab state, so it holds. **Default taken:** no wind force on players in the first build; the only pressure effect on the drone is during the crawl (4.6).

## 4.6 Getting through the hole (Karl's addition)

Karl asked for a way through with an animation: the drone folds its legs and squeezes through. The capsule is 0.16 m across, so the body fits; the 0.6 m leg span is visual only. The difficulty is that the two sides have different "up", possibly different air, and the hole's rim is thin collision geometry that a free-moving capsule would snag on. So the crawl is a **scripted traverse**, not physics.

### Trigger

A "Crawl through" key (in `Keybinds`, rebindable) when the drone is within 0.5 m of a finished Spider-sized opening and facing it within 45 degrees. Openings that qualify: a hole whose record has `W` and `H` of at least 12 cm, found by a ray from the head. The same verb should accept any `HullHoles` hole or duct mouth of that size, so bore holes become Spider doors for free.

### Sequence (server authoritative, 2.4 s, 144 ticks)

| Phase | Ticks | What happens |
| --- | --- | --- |
| Approach | 0 to 30 | Drone is moved along a spline to the mouth centre, 0.15 m short of the surface, turning its forward into the tunnel direction. Legs fold to the dock pose (the fold joints exist for the Tiny pod). Collision with the body it is on is off for this player; damage is still taken. |
| Squeeze | 30 to 96 | Moves through the tunnel at 0.35 m/s over the tunnel depth plus 0.3 m. The stance is forced Prone (capsule height 0.12 m). |
| Emerge | 96 to 144 | A probe finds the landing surface: first the far side of the same wall (the drone rolls 180 degrees round the rim and stands on the inside face, its up now the inward normal), else a floor within 0.6 m along the room's down. Legs unfold, magnets plant, collision returns. |

The server sets a `Crawling` flag and the traverse's start tick, mouth, direction and exit pose. The player's inputs are ignored except Jump, which aborts during Approach only.

### Refusals

- Exit blocked: a capsule sweep of the far side finds no free spot within 0.6 m. Message: "Something is in the way on the far side".
- The hole is still venting hard: if the pressure difference across it is over **0.3 atm**, the crawl against the flow is refused ("Too much air coming out"); with the flow it is allowed and takes half the time, and the drone is thrown 2 m/s out of the far side unanchored. With the half-pressure times above, a small room equalises in seconds, so this is a short wait, not a wall. **Default taken** as stated; Karl may prefer no pressure rule at all.
- The body is moving the drone out of grip (felt pull over its grip): refused, as it would be torn off on emerging.

### Both sides' frames

The whole traverse is expressed in the **holed body's frame** (the same frame riders use; `MoveState.RideUp` in `Source/Net/Snapshot.cs` is the existing per-player up, sent as three bytes since protocol 130). A hole is always in one body, so both ends share one frame even when the ship turns or burns. The only frame change is the drone's own up, which flips from the outer normal to the inner one at the Emerge phase. Outside-to-void and void-to-room use the same code: the landing probe simply finds a different surface.

### Net sync

- The server sends one event when a crawl starts: player id, body id, mouth (three i16 in cm, body frame), direction (three bytes), depth (u8, cm), exit position and up, start tick. About **22 bytes**, reliable. This is a new message at the end of `Msg`, and `ServerBrowser.ProtocolVersion` (515 today) is bumped.
- Every peer plays the same 144-tick animation from the start tick. The owning client suppresses prediction for that time and snaps to the server's exit pose at the end, so there is no rubber-banding through the rim.
- A client joining mid-crawl gets the flag and start tick in the player's snapshot (one spare bit plus the event resent on join).
- Cut progress: `ShellCut` records are sent on change at 2 Hz at most (10 bytes each: id, DoneMm, stage) and in full to a joiner. Finished holes need nothing new: construct parts go as the structure patch (`world.StructureDirty`), design skin cuts as a short per-body list in the body record.

### View

First and third person both work: in first person the camera follows the head through the tunnel with the field of view narrowed 10 degrees; in third person it stays on the near side until Emerge, then cuts to the far side.

## 4.7 Persistence and limits

| What | Saved how | Limit |
| --- | --- | --- |
| Holes in construct parts | The part's key, already (`Holed (...)`) | 4 per part (`HullHoles.MaxHoles`) |
| Hole area in a room | `CfgKey.Hole` on the shell part, already | 4 m2 per compartment (`ShipRooms.MaxHole`) |
| Skin cuts on a design body (new) | A list in the body's record in the world save; old saves read as none | 16 per body, 4 per element |
| Extra ways between compartments (new) | With the skin cuts | 8 per body |
| Cuts in progress (new) | New world-save section, about 40 bytes each | 64 per world, 2 active per Spider |
| Plug debris, crawl in progress | Not saved. A drone saved mid-crawl loads at its start pose. | |
| Scorch rings | Saved with the cut record (unlike bore marks) | 64 per world, oldest dropped with a log line |

Patching: a welder closing a hole removes the tunnel from the key (construct parts) or the entry from `SkinCuts`, and subtracts its area from `CfgKey.Hole`. Shared with bore and breach holes; out of scope here beyond keeping the area bookkeeping per hole so it can be subtracted.

**Far ships ("dots on edges").** A ship nobody is near still steps its air every 5 s with the same exponential, so a hole made before the players left keeps venting correctly as plain numbers. A Spider cannot cut on a body with no player near, since it is a player's shell; if the pilot's link drops, the cut pauses and its record stays.

## 4.8 Tick budget

- Cutter step: 10 Hz, one ray and a few adds per active cutter. Under 5 microseconds. No allocations (records are structs in a preallocated list).
- Hole creation: through `HolesWaiting`, at most one rebuild of a body per 12 ticks and 2 ms per pass. A design skin cut must be measured on the Zero Day; if one element's remake passes 2 ms it must be made off the game thread, as `DesignAirLeaks` already is.
- Crawl: no physics; one spline evaluation per tick per crawling drone.
- Air: unchanged per step; the extra-ways list adds at most 8 pairs per body.

## 4.9 Build order and hand tests

1. `ShellCutter.cs`: boom, state machine, heat and charge, the cut record, drawn kerf. Test: `--window-shot out.png --do` with a Spider on a steel plate, hold cut, read the HUD numbers.
2. Holes in construct parts via the bore queue; refusal messages. Test on a plate, a tank and a machine; check `callofslop.log` for REFUSED lines.
3. Air on designs: pierce, kerf and plug areas through `CfgKey.Hole`; the three behind-the-cut cases; extra ways. Test: `--design-check NAME --air` with a scripted hole, and compare the pressure curve with the table in 4.5.
4. Plug debris and sounds.
5. Crawl through on construct-part holes: event, animation, refusals. Test on host and on a joined client (`--net host`, `--net join:IP`), on a ship under way (`--ride-check` style).
6. Real holes in design skin (`SkinCuts`, mesh and hull cutters), then the crawl on designs. `--design-check NAME --gaps` before and after.
7. Punch version on the boom.

## 4.10 Risks

- **Design skin geometry** is the largest unknown: merged mesh ranges, hull splitting, and rebuild cost on a 2048-hull ship.
- **Leak speed** (4.5) makes the plug far more violent than the concept describes.
- **Life support hiding the kerf** changes the stealth balance either way.
- **Snagging** on thin rim hulls if the crawl were ever made physical; hence scripted.
- **Flags and wire**: the crawl bit and cut records touch the player snapshot and body record; every reader of those bytes must be found by hand.
- **Square holes** may look wrong against a round laser sweep.

## 4.11 Open questions, with the default taken

| Question | Default |
| --- | --- |
| Square 0.3 m hole with a round scorched rim, or true round holes | Square |
| Accept a 2.5 s half-pressure time for a 30 m3 room | Yes; air area fixed at 0.0707 m2 |
| Should the kerf trip bulkheads when life support keeps up | No: only the contact sensor warns |
| Punch ram on the boom | Yes |
| Charge per second of beam (armour needs two packs) | Yes |
| Crawl refused against more than 0.3 atm | Yes |
| Doors: geometry or pass flag | Pass flag, no geometry |
| Plug becomes a carried item | Not in the first build |
| Scorch-only stage on design skin shipped on its own | Yes, with a HUD line saying the drone cannot pass yet |
