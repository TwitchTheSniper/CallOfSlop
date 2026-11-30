# Implementation plan: spider shell, service network, ship logistics and hull cabinets

**Ground rules for every phase**
- Each phase is one builder agent working in its own worktree and branch.
- The game and the web designer change together. A designer change follows `.claude/rules/ship-designer.md`, including `--design-check --gaps` on Karl's designs and New Horizon, before and after.
- No new self-test sections.
- No per-tick allocations. Off-screen shells and carriers are "dots on edges" and cost nothing per tick. No tick goes over 8 ms, measured on the biggest blueprint.
- Logistics only moves items inside a ship. Nothing here makes parts or recipes that compete with Twitch's factories.
- New wire bytes go at the end of their lists (frames, modules, `Msg`), with one `ProtocolVersion` bump per phase that needs it.
- Recipe costs are the spec's.

The plan has two tracks that can run side by side, A (Spider) and B (network, cabinets, logistics), since they touch different files. B2 and A3 meet at cables and holes.

---

## Track A: Spider Saboteur shell

### A1. Spider frame, parts, floor walk and Tiny pod docking
**Files**
- `Source/PartKit/Generators/ShellParts.cs`: a new `SpiderShell()`, drawn at full size and scaled to 0.2, as `ServiceShell()` does. It also makes the module parts `Shell Cutter Laser`, `Shell Stinger Limb` and `Spider Leg Bank`.
- `Constructs/Shells.json`: frame 5 "Spider" and three modules, all appended at the end.
- `Source/Constructs/ShellFrames.cs`: new `ShellModuleKind` values `laser`, `stinger` and `leg-bank` (`legs:3`, `grip`), and a new key `surface` (parsed only, used from A2). Widen the scale comment and range to 0.1–3.
- `Render/LegAnimator.cs` and `ConstructRenderShellRigs.cs`: a six-legged rig with an alternating tripod gait, where each foot stays planted until it falls behind.
- `fold` gets the spider's folded pose: belly down, knees up, stingers flat.
- `Net/ServerBrowser.cs`: `ProtocolVersion` bump.

**Numbers**
- Scale 0.2, speed 0.9, jump 0.3, climb 0.15, damage 2, lift 0.1, sit false, tier 2.
- Fixed slots: back, leftLeg, rightLeg.
- The stingers can be swapped for the Grip Arm or the Welder Arm on the Gantry.
- Recipes: Spider Shell steel 6, copper 3, rubber 1, Circuit Board 1, 18 s; the module recipes as in the spec.

**Defaults taken**
- 6 legs + 2 stingers (the lean).
- Pack-only power. Battery and the RC engine are deferred, so there is no Tiny Engine Kit size yet.
- The Laser version only. Punch is deferred.

**Out of scope:** surface walking, cutting, stinger effects.

**Try it by hand**
- `--gen-parts Shells --check` (the generator name needs confirming), then `--check-construct-parts`.
- `--window-shot` of the Shell Control Chair: link, walk, then dock in a Tiny pod (class 0.36 m, which is Tiny).
- Do the same on a joined client (`--net`).

### A2. Walking on any surface (depends on A1)
**Files**
- `World.cs`: a new movement mode with an up vector for each player (built from the `Sim.RideUp` path), surface normals from leg probes, a roll-over state at convex edges (9 rad/s) and floor-to-wall climbs at concave ones.
- `Snapshot.cs`/`Net.cs`: the up vector goes on the wire, with a protocol bump.
- Camera roll, with a "keep horizon level" option in Settings.

**Grip rule:** the pull pointing away from the surface (`ShipGravity.PersonPull`, or the planet's pull) must stay under the grip.

| Surface | Grip | Pace |
| --- | --- | --- |
| Steel | 4 g | 1.0 |
| Rock, ice, concrete, terrain | 1.5 g | 0.7 |
| Glass, rubber, wood | 0.4 g | 0.6 |
| Each leg lost | −15% grip | −10% pace |

- Torn off, it drifts. A surface within 2.5 m under its feet draws it back in.
- Jump pushes off on purpose.
- Speed is 0.7 on walls and ceilings.

**Try it by hand:** `--ride-check` on a moving ship with a Spider. A `--window-shot --do` that walks a wall and then a ceiling, on the host and on a client. Check a 5 g burn tears it off.

### A3. Ring and line cuts (depends on A2; touches holes, which B2 also uses)
**Files**
- New `Source/Constructs/ShellCutter.cs`: the telescoping boom, with the cut centre 0.41 m ahead of the nose and never under the drone.
- `HullHoles.cs`: real 0.3 m holes in steel parts (at most 4 per part, sent by key).
- Rooms: the kerf leaks through the existing `CfgKey.Hole`.
- Ship Designer skin gets a scorch-ring decal that still vents.
- `Render` for the glow on the inside of the wall.

**Sequence**
1. Anchor, 2 s, with a clank.
2. Pierce, 8 s: a 5 mm leak.
3. Ring: a 2 mm kerf, its leak area length × 3 mm.
4. Tab: the last 5 cm is burnt from the side, and the 0.07 m² plug blows out, or falls in if the room is already empty.

**Cut rates**

| Material | Rate |
| --- | --- |
| Interior wall, door leaf | 3 cm/s |
| Plain skin, light plate | 2 cm/s |
| Heavy plate, hull frame | 1 cm/s |
| Armour | 0.5 cm/s |
| Glass, rubber | 4 cm/s |

**Heat and charge**
- 90 s of cutting in air, 50 s in vacuum, then it pauses.
- The pack holds 3 holes, then the drone goes back to its pod to charge.

**Line cut:** firing while walking makes a line cut. Moving off a ring keeps the kerf, and anchoring over it again carries on.

**Cables:** cutting a cable or pipe takes 1–2 s. If B2 has landed, use its cut state; if not, use the existing link break.

**Try it by hand:** `--design-check --air` on a holed room. Cut a hole in a `--window-shot` on a steel part and on designer skin.

### A4. Stingers (depends on A1; best after B2)
**Files**
- `MeleeStats` holds the numbers.
- The shell code gets the `stinger` kind: reach 0.35 m, stroke 0.6 s, can't sting while anchored, and the melee key rears the drone and jabs.

**Effects**
- A person without a suit: 8 damage.
- A cable or link: cut until rewired.
- A machine: stopped for 20 s, with a little damage.
- A door panel: shorted, so it opens or locks.
- A robot shell: hits a limb's actuator by the existing rule.
- A space suit: a slow leak, about 60 s of air (the lean).

### A5 (later)
- Real holes in Ship Designer skin, with the plug flying out.
- The hull contact sensor part, which puts a line on the alarm panel naming the room.
- Welded patches, shared with the bore and breach holes.
- Shaken off past 4 g.
- Kept for Karl to decide: Punch, Battery and the RC engine (with the Tiny Engine Kit size).

---

## Track B: service network, hull cabinets, logistics

### B1. Network as design data, plus the Service layer
**Files**
- `Source/ShipDesigner`: a new `ShipNetwork.cs` (nodes, edges and edge classes) and `ShipDesign.cs`, which saves it with the design.
- `DesignScene.PlanOf` gives the layer's data.
- New `DesignNetwork.Route.cs`: auto-routing into the space rooms leave, as door placement does.
- A Service checkbox in `UiShipDesignerPlan.cs` and in `tools/ship-designer/wwwroot/index.html`, drawn in gold in Plan and Plan Cutaway.

**Graph**
- Edge classes: keel crawlway, double bottom, side gallery, soffit duct, dorsal duct, riser, chase, ledge and sill duct.
- Node kinds: junction, hatch, nook, flap valve and tube diverter.
- About 60 nodes per ship. Routes use Dijkstra.

**Placement rules**
- Keel crawlway when the double bottom is 1.1 m or more: 0.9 × 0.8 m, with the rail to port.
- Galleries where a room stops 0.35 m or more short of the hull.
- Dorsal duct when there is 0.45 m or more above the top deck.
- Corridor soffit: the ceiling drops 0.3 m.
- Ducts 0.3 × 0.3 m with a 0.22 m gauge. Risers are crawlway-sized with rungs every 0.25 m.
- Flaps are placed automatically wherever the network crosses a compartment boundary from the air model, 0.6 m apart as pairs.

**Checks and stats**
- Checks: a single-path critical feed, a hatch no nook reaches, a compartment with no way in, a riser without rungs, a route past the reactor with no shielded section, and more shells than pod spaces.
- Stats: network length, hatches reached, the longest trip from a nook, and round time.
- Users can add nooks, move risers, mark a gallery as a crawlway, or add a rail.

**Defaults taken**
- The v13 crawlway dressing is kept as decoration only: fuel to starboard, valves and junction boxes every 2.5 m, lane lines.
- The standard cross-sections are the leaned numbers.

**Out of scope:** meshes and shells.

**Try it by hand:** a new `--design-check FILE --network` flag on the Zero Day cockpit window, New Horizon and the Courier skiff (no keel, two chases, one sill duct). This flag is a check command, not a self-test section. Also check the Plan on both the page and in the game.

### B2. Pieces and cables (depends on B1)
**Pieces**
- Ducts, crawlway grating, grilles, 0.22 m skirting flaps, flap-valve locks (with green and red lamps), the tube gate, bulkhead glands, risers, nooks with Micro pods and a spares bin, stencils, and hatch lamps (amber while a shell works inside, green when it leaves).
- Each is a `PieceKind` in a new `DesignService.cs` with `Kinds`, plus `PieceKinds.All`, `DesignParts.Pieces.cs`, `DesignThumbs`, `SHIP-DESIGNER.md`, and a protocol bump if pieces go on the wire.

**Cables**
- Routed from source to load by shortest path, with power and data kept separate.
- The reactor trunk and the bridge data go out both galleries.
- Drawn on brackets every 0.5 m (power orange, data violet), with no trays.

**Cut and splice:** a hit on a duct cuts its cables. The branch, gun, doubled and single-path cases behave as in the spec's table.

**Try it by hand:** `--gaps` and `--air` on Karl's designs and New Horizon, before and after. `--window-shot --design` of the keel.

### B3. Hull cabinets (depends on B1; the crew-vs-racks fix comes first, in the same PR)
**Crews vs racks:** stop crews treating upright event doors as doorways, which also covers the in-wall bays.

**Files:** `DesignCabinets.cs`: a column socket like the Wall Bay Socket, and the fills, all 17 kinds BAT … TRM.

**Geometry**
- 0.5 m columns, with a 0.25 m filler for an odd gap.
- Plinth 0.5 × 0.12 m. Tiers 0.6, 0.5 and 0.4 m, then a sloped trim close-out.
- Fronts on the 1.9 m head line. Aisle at least 0.7 m.
- Depths 0.3, 0.45, 0.6 and 0.75 m with 50 mm clearance to the inner skin. Below 0.3 m the slot becomes trim.

**Placement**
- Placed one column at a time; you click above a column to stack the next tier.
- Fronts offered by aisle width.
- Cut to hull is a trim option per column.
- Faction finishes as in the cabinets spec.
- Checks: fuel next to a battery, fuel within 1.5 m of a door, an aisle under 0.7 m, and a broken shell road.

**Working systems:** cabinets feed the ship's stats and Survival through the existing systems: batteries about 10 kWh, fuel about 150 L, water about 160 L, O2, and the scrubber. O2 + SCR + FAN counts as a Life support unit.

**Network side**
- A rear plug panel per column, fed through B1's network.
- The plinth spine carries air, water and fuel only.
- The chase and ledge become edges; the Shell bay is a nook.

**Defaults taken:** the Power board is a breaker panel plus a shore inlet, with one at each end of a run.

**Try it by hand:** lay out the skiff's 16+16 columns. `--design-check` and `--gaps` on it. Fit a fill with F in a `--window-shot`.

### B4. Service Shells walking the network (depends on B2 and B3)
- A linked Service Shell follows way-marks through the network.
- F at a hatch enters a service level. Start with the LSU; the CO2 scrubber reuses the Scrubber Stack.
- A shell in a duct is a dot on an edge. It becomes a body in a room or level, when someone links to it, or when a player is near a grille.

**Rules**
- No person ever crawls into the network.
- Shells act on their own only while an NPC crew member is free; otherwise they wait in their nooks until a player links in.
- In zero-g, shells use magnetic feet.

**Autonomous work**
- Rounds: the lowest-Tune hatches first.
- Splices: spare cable from a nook's bin.
- Charge: back to a pod under 30%.
- The Engineer's panel services map shows dots, a cut spine in red, and each cabinet's Tune.

**Defaults taken:** on a shuttle you link through the Engineer's panel (the lean).

**Out of scope:** the Half Shell pulling whole cabinets out (later).

### B5. Ship logistics (depends on B4)
**Files**
- `Constructs/Logistics.json` for the items, stocks and rates.
- New `ShipLogistics.cs`.

**How it decides**
- Ready stocks ask when `stock + pending ≤ threshold` and `≤ max − 1`.
- The nearest store with stock on a working route answers.
- Weight picks the way: up to 3 kg by tube (6 m/s), up to 20 kg by rail tote (3 m/s, keel, spine and hoists), anything heavier is cargo.
- At most 3 totes and 6 tube carriers in flight at once.
- Priorities: Life Support 0; combat guns, med, galley, bridge 1–4; cruise galley, med, guns, bridge 1–4.
- A carrier still due to pass a cut is lost, and so is its item.
- A ship nobody is near runs its stocks as rates on a timeline.
- Smart terminal chutes become tubes.
- Stores are the existing storage pieces; nothing new is placed.
- The rail, tote and PDC hoist come in this phase.

**Defaults taken**
- Guns stop when the ready box is empty (the lean).
- No hand-send port.
- Torpedoes stay cargo.

**Try it by hand:** on the skiff, drop a Filter Cassette into the TLS cabinet and watch it reach the scrubber by itself. On the Zero Day, cut the keel at K24–K29 and watch the reroute.

---

**Dependencies**

| Phase | Needs |
| --- | --- |
| A1 | nothing |
| A2 | A1 |
| A3 | A2 |
| A4 | A1 (best after B2) |
| B1 | nothing |
| B2 | B1 |
| B3 | B1 |
| B4 | B2, B3 |
| B5 | B4 |

A3 and B2 share the cable cut state: whichever lands first defines it.

**Not decided (for Karl):**
- The power board column's role after v11.
- The v13 crawlway dressing (fuel side, valves, junction boxes, lane lines).
- Punch on the boom.
- Which spider power options ship.
- The hand-send tube port.
- Torpedo loading.
- Engineer rounds.

STATUS: done, read only, nothing changed.