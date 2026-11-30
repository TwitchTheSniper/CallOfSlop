Shell service network interiors: the spec, read from these sources:
- `/mnt/project-files/shell-routes/shell-routes.html` (concept page, artifact FbsuF5D3BLh9PewGpCvFm4)
- `/mnt/project-files/shell-routes/network-interior.html` (3D page, artifact 42UCCK4D7V1VgXt9MwDJmq, three.js r128)
- `/tmp/claude/memory/team/silo/shell-service-network.md`

No code exists yet. Where the sources disagree, the later memory entries (v8 to v14) win over shell-routes.html.

**Status**
- Concept from Karl, 2026-11-30, for Service Shells. These are 0.18 m shells, frame "Service" in `Constructs/Shells.json`. The goal is that ships feel alive.
- Worked at real dimensions on New Horizon (`Constructs/Designs`).
- The planned first continuous slice is the "Zero Day 271126 cockpit window" design.

**Graph model**
- The network is a second, smaller map on each design: a graph of nodes and edges. The designer's routing produces it, it is saved with the design and drawn as the Service layer.
- Size: about 60 nodes per ship, so a shortest-path route takes microseconds.
- Edge classes: duct keel crawlway, double-bottom lightening holes, side galleries, deck-0 corridor soffit duct, dorsal duct, risers, cabinet chases and sill ducts.
- Nodes: junctions, hatches, nooks, flap valves and tube diverters (each diverter is a route node).
- Speeds: a Service Shell walks about 2 m/s and rides the rail at about 3 m/s. The concept page plays routes 8x fast.

**Spaces and dimensions**
- **Keel crawlway:** 0.8 m high. v9 changed it from 1.0 m, and 0.7 m clipped. shell-routes.html still says 0.9 x 1.0 m; the width stays 0.9 m.
  - Floor: a grating walkway, with lightening holes in the side girders.
  - Contents: the rail and its tote to port, beside the shell's path. Power and data on brackets along the port wall. The teal logistics tube in the upper corner.
  - Pipes: fuel to starboard, away from the power cables. Coolant to port, under the cables.
  - Fittings: an isolation valve (gold hand wheel) and a cable junction box every 2.5 m. Two gold lines mark the shell's lane.
  - Placed when the double bottom is at least 1.1 m.
  - A Half Shell can stand in it. A Service Shell rides at 0.15 m above the grating.
  - The fuel side, the coolant position, the valves, the junction boxes and the lane lines are v13 changes Fable made. Karl has not confirmed them.
- **Riser:** the same size as the crawlway (v9). Rungs every 0.25 m, because a Service Shell climbs 0.3 m ledges. On New Horizon the risers sit at frame 14 (ladder shaft), 34 (engineering bulkhead) and 42 (aft bulkhead).
- **Ducts:** 0.3 x 0.3 m, holding a shell passage 0.22 m wide.
  - From v6, a shelf sits below the lid. The tube hangs under the shelf, visible from the shell passage, and there is a service hatch in the lid.
  - From v8 and v14 there is no tray anywhere. Karl's reason: cables must be visible to the service bot.
- **Side galleries:** outboard of deck 0's rooms, placed where a room stops 0.35 m or more short of the hull. On deck 1 a wide wedge makes a second crawlway. They reach the hull pieces: legs, cargo hatch, boarding hatch, sponson.
- **Corridor soffit:** the deck-0 corridor ceiling drops 0.3 m and the gap becomes a duct with grilles.
- **Dorsal duct:** placed when there is 0.45 m or more above the top deck. It serves the mast, the PDCs, the radiator and the aft RCS.
- **Double bottom:** the floors' lightening holes let shells cross the ship, so the keel reaches both galleries at every frame.

**Cables (v8 and v14)**
- Cables run on wall-edge brackets every 0.5 m, visible and attachable. In ducts they sit on wall clips along the inboard wall.
- Colours: power orange, data violet.
- Each cabinet gets a plug panel in each rear hatch, fed by a tap and short leads from the gallery runs.
- Power and data reach each cabinet column through its own plug (v11, agreed).

**Flap-valve lock and tube gate (v14)**
- Where a duct crosses a bulkhead (the mock-up is frame 13), the shell passes through a lock of two sprung flaps 0.6 m apart.
- Each flap has a lamp: green when shut, red when open.
- Above each flap a sealed plate closes the duct, with a gold gland round each cable and the tube. Bulkhead cable glands are separate parts.
- The logistics tube has its own gate in the bulkhead. Neither the shell path nor the tube may join two compartments.
- The designer places flaps automatically wherever the network crosses a compartment boundary from the air model. Nobody places them by hand.

**Nooks and room interface**
- Nooks hold Micro Shell Pods and a spares bin; hutches are also allowed.
- A cabinet Shell bay column counts as a nook.
- Rooms have one or two skirting flaps, 0.22 m, at floor level.
- Room walls carry a round tube port and soffit grilles.
- Machine hatches lead into service levels.
- Hatch lamp: amber while a shell works inside, green when it leaves.
- Stencils show the frame number and NOOK / RISER arrows.

**Cabinets**
- Rule: a cabinet's back always faces the network.
  - On small sloped ships, the back faces the hull chase.
  - On big ships, the run stands on the outboard room wall, with rear hatches opening into the side gallery.
- From v12, cabinets stand back against the room wall with no second gap, and the rear hatch meets the wall opening.
- Agreed with the hull cabinets thread:
  - a chase is an edge class
  - a Shell bay is a nook
  - a rear hatch is a machine hatch
  - the gauge is 0.22 m
  - a door crossing is a sill duct with a flap
  - the lower road is about 0.29 m (check it per column); the upper road, 0.15 m, is a ledge, not a duct
- From v11, the plinth spine carries air, water and fuel only. This replaces the "power board column = junction" idea, and that column's role is now open.
- The network routes cables only. Battery drawers act as sources.

**Designer auto-routing**
- Like automatic door placement, the designer routes the network into the space rooms leave.
- Cables are routed from each source to each load along the network edges, by shortest path, with power and data kept separate.
- The reactor trunk and the bridge data go out both galleries, so they have two paths.
- Checks:
  - a single-path critical feed
  - a hatch no nook reaches
  - a compartment with no way in
  - a riser without rungs
  - a route past the reactor with no shielded section
  - more shells than pod spaces
- Stats: network length, hatches reached, longest trip from a nook, and round time.
- Users can add nooks, move risers, mark a gallery as a crawlway, or add a rail.
- The Courier skiff case: two cabinet chases, one sill duct at the airlock, one Shell bay, no keel, so no rail.

**Service layer in Plan:** shown in gold in Plan and Plan Cutaway.

**Rules Karl decided (2026-11-30)**
- No person ever crawls into the network. People reach in through grilles or access panels only.
- Shells act on their own only while an NPC crew member is free (not at a station, asleep or busy). Otherwise they wait in their nooks until a player links in.
- In zero-g, shells use magnetic feet. The rail stays for parts.

**Cable cut and splice**
- A hit on a duct cuts the cables in it.

| Cut | Effect | Fix |
|---|---|---|
| Branch to a room | Lights, doors and machines out; the door holds its state | One shell, one splice, a few seconds |
| Gun or hull piece feed | That piece is down | A splice; if the run is long, a cable drum comes by rail |
| One side of a doubled trunk | Nothing yet | Splice before the second side goes |
| Single-path trunk | Everything aft is down | The designer warned about it |

- Splice cable comes from a nook's bin, so stock matters in a fight.

**On rails**
- A shell in a duct is a dot on an edge (start time and speed), computed only when asked.
- It becomes a body only when it enters a room or level, when someone links to it, or when a player is near a grille.
- Server cost per tick is zero.

**Logistics (ship-logistics prototype, artifact PZruNkQRJWwf4Gt2TbwnB1)**
- Tubes: up to 3 kg at 6 m/s, in every duct.
- Rail totes: up to 20 kg at 3 m/s, on the keel, spine and hoists.
- Shells handle the last metre and the cuts.
- Ready stocks ask for supplies, and the nearest store with a route answers.
- Priorities: the LSU first, then in combat ammo before med before food.
- The skiff starts tube-only.
- PDC hoist: a tote rides up to the mount, and a shell loads the ready box (4 cans).
- Recycling loop: waste goes by tube to the Recycler's hopper, and recovered metal goes back to stores by tote.
- Coolant and fuel at the engineering bulkhead: the coolant goes through the heat exchanger to the radiators, with hand-wheel valves. The fuel goes through a filter housing (its gold lid is a service hatch) to the feed pump.

**Build order (proposed)**
1. The network as design data, plus the Service layer.
2. Pieces: ducts, crawlway, grilles, skirting flaps, flap valves, risers, nooks and pods.
3. Walking it: a linked shell and way-marks, then F at a hatch, starting with the Life Support Unit.
4. Autonomous rounds, faults and spares as dots.
5. Rail and tote, and the Engineer's panel services map.
6. Cable routing, cuts and splices.

**Open questions and leans**
- The power board column's role after v11: open, no lean.
- Standard cross-sections: still to be fixed. The current numbers (crawlway 0.8 m high, duct 0.3, gauge 0.22, cabinet lower road about 0.29) are the lean.
- Tube gate at a bulkhead: raised as an open point in v11, then drawn into the mock-up in v14. Effectively adopted.
- v13 items (fuel moved to starboard, valves and junction boxes every 2.5 m, lane lines): Karl has not confirmed them.
- The 3D page's finishes, colours and lamp spacing are marked "to argue about".
- The first build target leans to the Zero Day cockpit window design.

**Conflicts to note**
- shell-routes.html still says "trays", "keel 0.9 x 1.0" and "power board = junction". Memory entries v8, v9, v11 and v14 supersede all three.
- The 3D page's legend still says "0.9 x 1.0 m" and "in trays", but its own mock-up descriptions already say 0.8 m high, brackets and clips.