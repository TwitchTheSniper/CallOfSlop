HULL CABINETS: SPEC (concept only, no code yet; Karl 2026-11-30)
Sources: memory /tmp/claude/memory/team/silo/hull-cabinets.md (v1 to v8); artifact WV4FxhUTJ16bMz2zfnZg9R ("Hull cabinets", worked example on the Courier skiff, /mnt/project-files/nacelle-cut/courier-skiff.json). /mnt/project-files/storage-pieces/ holds only two pictures (storage-bin.png, terminal-and-rack.png) and no spec text. Related pages: the service network FbsuF5D3BLh9PewGpCvFm4 and the network cables page 42UCCK4D7V1VgXt9MwDJmq.

PURPOSE
Modular cabinets fill the sloped space along the hull sides of small ships with working ship systems: life support, fuel, batteries, water, data and stowage.

DECIDED (Karl, 2026-11-30)
1. Standard depths. Cut to hull is only a trim option, chosen per column, for when volume matters more than swappable insides.
2. Working systems from the start. Batteries, fuel, water and life support feed the ship's stats and Survival.
3. Columns are placed one at a time. There is no dragged run.
4. People don't crawl the network. Ship cables are routed through it. Shells act on their own only when an NPC is free. In zero-g, shells keep to duct floors with magnetic feet.
5. (v8, agreed in the shell routes thread) Power and data reach each column by a plug panel in its rear hatch. The panel is fed from network cables on wall brackets every 0.5 m. The plinth spine carries only air, water and fuel. A cut takes out one column, not the run.
6. (v7) The back always faces the network: the chase on a sloped hull, or a side gallery on big ships (for example New Horizon, where the rear hatches open into the gallery). Batteries feed power back into the ship through their own plug.

GEOMETRY (artifact constants)
- Column width 0.5 m. A 0.25 m filler closes an odd gap. Neighbours share a side frame and lock with 2 cam latches.
- Plinth: 0.5 m deep x 0.12 m tall under every column. Tiers: base 0.6 m tall, mid 0.5 m, top 0.4 m, then a sloped trim close-out.
- Fronts sit on the 1.9 m head line: the front is where a 1.9 m person can stand upright under the inner skin. The aisle is at least 0.7 m (half aisle 0.35 m).
- Standard depths are 0.3, 0.45, 0.6 and 0.75 m. Each tier takes the deepest one that clears the inner skin by 50 mm. The inner skin is 0.1 m inside the plating. Below 0.3 m the slot becomes trim, and the tiers stop at the ceiling.
- Skiff numbers: floor 0.25 m, ceiling 2.55 m. Sixteen columns per side run from z 3.25 to 11.25 m. The port side has a 1 m gap for the airlock door. The nose aisle is about 0.7 m.
- The wedge behind the boxes is the service chase. A lift-off sloped trim panel closes it. Nothing touches the plating.
- Base capacity at standard depth is about 0.15 to 0.2 m3.

HOW A COLUMN CLIPS IN
- The column frame is a module socket like the Wall Bay Socket, and each cabinet is a fill fitted with F.
- The base cabinet rolls back on plinth rails until it blind-mates with the spine (in its own medium) and plugs into the rear hatch panel.
- Mid and top tiers drop onto 2 locating pins and take their feeds through a riser in the back corner of the tier below.
- On straight-sided hulls that stay upright to 1.9 m, two columns can form one 0.9 x 1.9 m Wall Bay Socket and take the existing fills. The skiff's slope rules that out.

FRONTS (the in-wall bays' pull-outs, v4)
| Front | Used by | Room needed in front |
|---|---|---|
| Slide out (base drawer on rails) | Battery drawer, Oxygen bottles, Food stores, Tools and spares | its depth + 0.6 m |
| Flip down (mid cassette tray) | CO2 scrubber, Power board, Water reclaimer, Flight computer, Comms | 0.5 m |
| Flip up | Trim panel, Air handler grille (opens the chase) | none |
| Swing aside | Fuel cabinet (with a Twist Latch), Water tank, Coolant pump, Stowage, First aid, Shell bay | 0.5 m |

- Narrow aisles offer the flip-down or swing-aside front of the same cabinet.
- The wear cassette sits above and the consumable drawer below.
- Bays and cabinets share one fill picker, which the bays still lack. Their wear and supply bars become real.

PLINTH SPINE (v8)
- Channels: air supply, air return, water/coolant loop, and fuel in a sealed channel drained to an overboard vent. Power and data come only by the rear plug.
- Fuel cabinets go only against the hull, never by a door. Fuel and batteries never touch: a water or stowage column stands between them. On the skiff, water tanks are the firebreak.
- A run with Oxygen + Scrubber + fan counts as a Life support unit.

CABINETS (key / tier / inside / connection / what you do / replaces)
- BAT Battery drawer / base / 2 LiFe modules, about 10 kWh / plug (power in and out, data), temperature / swap a module / Battery bank
- PDB Power board / mid / breakers, shore-power inlet / plug / reset and isolate at eye height / Power board
- COL Coolant pump / base / pump, header tank, heat exchanger / coolant loop, plug / top up, replace the seal / new
- FUL Fuel cabinet / base / bladder in a sealed steel box, about 150 L / sealed channel, overboard vent, level / gauge window, shut the valve / Fuel tank S
- H2O Water tank / base / about 160 L, also shields the cabin / water loop / front fill point / Water tank
- H2F Water reclaimer / mid / filter + UV / water loop, plug / swap the cartridge / new
- O2 Oxygen bottles / base / 3 bottles fore and aft, regulator / air supply, data / change a bottle / Oxygen tanks
- SCR CO2 scrubber / mid / fan through 2 cassettes / air return and supply, plug / swap a cassette (consumable) / Air scrubber
- FAN Air handler / mid or top / fan, dust filter, grille / air supply, plug / clean the filter / Life support unit (with O2 + SCR)
- AVX Flight computer / base or mid / 3 card slots / plug / swap a card / new
- COM Comms and sensors / mid / radio, transponder, sensors / plug, antenna lead up the chase / swap a module / Comms console
- STO Stowage locker / any / shelves or bins, a store for the Smart terminal / data / store and take / Locker, Storage bin
- FOD Food stores / base / ration packs / restock / Locker
- MED First aid / mid / kit, stimpacks / heal / Medicine cabinet
- TLS Tools and spares / base or mid / spare cassettes, filters, seals / feeds the other cabinets' wear parts / Tool rack
- SBY Shell bay / base / Micro Shell Pods at the back, a Tiny Shell Pod at the front, spares bin / plug (charging, data) / Micro and Tiny Shell Pods
- TRM Trim panel / top / sloped close-out, grab rail, light / light only / lift off for the chase

Every cabinet reports its level and wear over data to the Engineer's panel and the Smart terminal.

Placement rules:
- Heavy things sit low (batteries, water, fuel). Things you swap often sit at chest height (cassettes, breakers).
- Skiff layout: on starboard, AVX/COM, STO/COM, SBY/PDB, 3x BAT, BAT/MED, 3x H2O, 4x FUL, COL. On port, O2/SCR x3, FOD/FAN, the airlock gap at columns 9 and 10, then stowage. A PDB sits at the run ends.

POWER BOARD = BREAKER PANEL (open, with a lean taken)
Karl said "either, not important now; going with the first". The first option is the lean: the Power board is the breaker panel for the taps on its stretch of wall, with a shore-power inlet, so a group of columns can be isolated from the aisle. The alternative was to drop it and put each column's breaker on its own plug panel. Under v7, a power board column stands at each end of a run.

SHIP DESIGNER PLACEMENT
- Pick a cabinet in Pieces, then click a hull side in Plan. It snaps to the hull and to neighbours. Doors, airlocks and window sockets refuse it.
- Click above a column to stack the next tier. Only cabinets that fit that tier's depth are offered, and the front is chosen where the aisle allows more than one.
- Checks flag: fuel next to a battery, fuel within 1.5 m of a door, an aisle under 0.7 m, and a broken shell road (a cut-to-hull column that fills the chase, or a run with no Shell bay a shell can reach).
- The stats card counts battery capacity, fuel, water, oxygen and air turnover.
- Faction finishes:
  - Traders: flush white fronts, printed labels, a light strip.
  - Militia: grey stencilled fronts, red-tag quick-release latches, armoured fuel and O2 doors.
  - Salvagers: mixed fronts, cargo straps, doors missing.

CREWS VS RACKS (prerequisite)
Crews treat every upright event door as a doorway and would pull racks open as they walk past. This must be fixed before crewed ships get cabinets, and the fix covers the in-wall bays as well.

SHELL SERVICING (v2, v5 to v8; optional, like Sean's service hatches in docs/sandbox/design/service-hatches.md)
- Network terms:
  - The chase is an edge class: the lower road on top of the plinth, behind the base tier, about 0.29 m mid-ship on the skiff and checked per column. A cut-to-hull column closes it.
  - The ledge is the upper road behind the shallower mid tier, about 0.15 m. It is under gauge, so shells walk it rather than treating it as a duct.
  - The riser is the Shell bay's, with rungs every 0.25 m and a 0.6 m climb.
  - The nook is the Shell bay column: one on the skiff, forward on starboard.
  - The sill duct runs under the airlock door with a flap valve that stays shut when the airlock is vented, so one bay serves both runs.
- Shell gauge is 0.22 m. Side frames have a 0.22 m mouse-hole at each road level.
- The skiff has no duct keel, so there is no parts rail or tote. Spares go one at a time at a tenth of the lift.
- Service Shell (0.18 m):
  - Parks in a Micro pod in the Shell bay.
  - With nobody near it is a dot on an edge, costing nothing per tick, and becomes a body only when someone links in or stands by a grille.
  - Presses F at a yellow rear hatch to enter the cabinet's service level. The CO2 scrubber reuses the Scrubber Stack level as it is.
  - A lamp on the front shows amber while a shell works inside and green when it leaves.
  - Takes spares from the bin to the neediest cabinet.
- Half Shell (0.9 m; 0.48 m folded, under the base tier's 0.6 m):
  - Folds into the Tiny pod at the front of the Shell bay.
  - Pulls whole cabinets out on their rails and pushes new ones home (its lift is 1.5 t).
  - Works the nose columns, restocks the bin from TLS, takes worn parts to recycling, and stands in for missing crew.
- Autonomous jobs run only when an NPC is free; otherwise shells wait in their pods.
  - Rounds: the lowest-Tune hatches first.
  - Faults: a cut spine or feed, spliced from the chase.
  - Spares: carried from the bin.
  - Charge: back to a pod under 30%.
  - Shelter: keep working in a holed cabin, crossing only through flap valves.
- The Engineer's panel services map shows shells as dots, a cut spine in red, and each cabinet's Tune.
- Service levels, each as slots / boost at full Tune / grime source. The page calls these suggestions in the shape of Service.json: never worse than normal, fading as grime builds.
  - SCR Scrubber Stack: 2 Filter Cassettes / air a person uses x0.8 / people breathing, 40 h
  - BAT cell rack (walk the busbar ledge): 4 cell straps and a balance lead / capacity x1.1, charge x1.25 / charge cycles
  - FUL bladder bay, cold and tight: fuel filter, vent flame trap / fuel used x0.95 / fuel burnt
  - H2F filter run with a UV tube: filter, UV lamp / water won back x1.2 / litres treated
  - O2 manifold under the regulator: regulator seat / bottle refill x1.25 / bottles drawn
  - COL pump well, warm and wet: impeller, shaft seal / heat carried x1.2 / hours under load
  - FAN fan plenum, a strong draught: dust filter / fan power x0.8 / hours running
  - AVX and COM card cage: card contacts, cooling fan / sensor and comms range x1.1 / hours powered

STILL OPEN
1. Where you link to the shells on a shuttle. Lean: the Engineer's panel, rather than a Shell Control Chair or a cockpit seat.
2. How a shell crosses a door. Largely answered by the shell routes work: a sill duct with a spring flap.
3. Power board role. Lean taken: breaker panel + shore inlet (above).
4. Engineer rounds (from memory). No lean recorded.