Ship logistics spec, taken from `/mnt/project-files/shell-routes/ship-logistics.html` (artifact https://claude.ai/artifact/PZruNkQRJWwf4Gt2TbwnB1) and the memory notes `shell-service-network.md` and `hull-cabinets.md`. No code exists yet. The page states its own status: "Rates are sped up so a minute of play shows a fight's worth of traffic; numbers are a starting point to argue about, not balance." The simulation runs at 4x real time (`FAST=4`).

Sources:
- Zero Day design: `/mnt/project-files/hull-gaps/designs/Zero Day 271126 cockpit window.json`
- Courier skiff: `/mnt/project-files/nacelle-cut/courier-skiff.json` (it is not under `Constructs/Designs` in the repo)

## Three ways things move

| Way | Limit | Speed | Runs on | Carries |
|---|---|---|---|---|
| **Tube** | up to 3 kg, carrier 0.15 m across | about 6 m/s | every duct, and also crawlways, risers and ports | spares, cassettes, med kits, food packs, data cards. It lands at a tube port in a room wall or on a cabinet's back. |
| **Rail tote** | up to 20 kg | about 3 m/s | keel and spine crawlway rails only. Hoists in the risers and at each gun mount lift it the last metres. | ammo cans, turret shells, pumps, cable drums |
| **Shell** | not stated | 2 m/s | anywhere | the last metre and the fallback (below) |

- What a shell does: loads a gun's ready box from the hoist, fits a cassette from a tube port, splices a cut line, or carries one spare by hand "at its tenth lift".
- Over 20 kg is cargo, moved by a person or a Half Shell.

## Rules (labelled "How the ship decides")

1. **Ready stocks.** Everything that uses something has a ready stock: the PDC ready box, the turret ready rack, the galley shelf, the Life Support Unit's spare slot. It works from that stock and asks for more when low.
   - In code it asks when `stock + pending <= threshold` and `stock + pending <= max - 1`.
2. **Stores answer.** The stores are the Magazine, the Hold and the Spares workshop, built from the existing storage pieces (shelf bays, store racks, storage bin). Nothing new is placed.
   - The nearest store with stock on a working route takes the job. Distance is the shortest path (Dijkstra) over allowed edges, cut edges excluded.
3. **Size picks the way:** up to 3 kg goes by tube, up to 20 kg by tote, anything heavier is cargo.
4. **Priorities.** Lower number goes first.
   - Life Support is always 0.
   - Combat: guns (both PDCs and the turret) 1, medical 2, galley 3, bridge 4.
   - Cruise: galley 1, medical 2, guns 3, bridge 4.
5. **Concurrency caps:** at most 3 totes and 6 tube carriers in flight at once.
6. **Routes belong to the network.** Tubes run in every duct; rails only in the keel, the spine and the risers' hoists.
   - A cut line is routed round when there is another way, which is why the designer wants two risers.
   - The log notes any route over 45 m as "the long way round".
7. **Cuts need hands (Karl's rule).** Shells act on their own only when an NPC is free.
   - With the engineer free, the engineer sends a shell from the nearer nook (Fwd nook K10 or Main nook K36). It travels over working tube edges at 2 m/s, takes 8 s to splice, then the line is mended. One fix at a time.
   - With the engineer busy, the line stays cut until the player mends it.
8. **No magic.** Every item is in a store, in a carrier on an edge, or in a ready stock.
   - A carrier still due to pass a cut segment is lost (in code: the whole job is dropped and the item is not returned to the store).
   - A store or a tube hit in a fight loses its contents.
9. **Guns stop when the ready box is empty.** The prototype does this and logs "gun-seconds empty". It is still an open question (below).

## Zero Day network (section view, z in metres from the bow, y = height)

- **Decks:** floors at y = -0.5 and y = 2.75.
  - Deck 0: Corridor 4–13, Hold/Magazine 15–27, Workshop/Med bay 27–33, Engineering 33.5–45.
  - Deck 1: Bridge 4.5–13, Cabins 13–21, Cabin/Mess 21.25–30, Spares 30–33.25.
- **Keel crawlway** (rail and tube) at y = -1.25, z 9.5–43. Nodes at z 10 (Fwd nook), 14, 21, 24, 29, 34, 36.5 (Main nook), 39, 42.
- **Spine crawlway** (rail and tube) at y = 6.15, z 9–34.5. Nodes at z 9.5, 14, 21.4, 30, 34.
- **Duct** (tube only) at y = 2.25. Nodes at z 5, 14, 21, 25, 32, 33.25.
- **Risers** (tube and hoist) at z = 14 (keel to duct to spine) and z = 33.5 (keel at 34, duct at 33.25, spine at 34).
- **Ports** (tube and hoist, edge class "h"):
  - from the keel to Hold (18.5), Magazine (24.5), Med bay (30), PDC aft (39.6), LSU (42.6)
  - from the duct to Galley (25), Spares (31.6), Bridge (8)
  - from the spine to PDC fwd (9.5) and Turret ring (21.4)
- **Positions from the design file:** PDCs at frames 9.5 (upper port) and 39 (low starboard), Turret ring M at 21.4, Hold and Torpedo room (the Magazine here) at 15–27, Spares on deck 1 at 30–33.
- **Preset scenario:** "Cut the keel at frame 27" cuts K24–K29, between the Magazine and Engineering.

**Items:**

| Item | Weight | Way |
|---|---|---|
| ammo can | 9 kg | tote |
| turret shell | 14 kg | tote |
| food pack | 1.5 kg | tube |
| cassette | 2 kg | tube |
| med kit | 1 kg | tube |
| data card | 0.1 kg | tube |

**Consumers** (rates are units per second, sped up):

| Consumer | Item | Max | Asks at | Cruise rate | Combat rate |
|---|---|---|---|---|---|
| PDC fwd | ammo can | 4 | 2 | 0 | 1/22 |
| PDC aft | ammo can | 4 | 2 | 0 | 1/22 |
| Turret | turret shell | 6 | 2 | 0 | 1/14 |
| LSU | cassette | 2 | 1 | 1/70 | 1/70 |
| Galley | food pack | 6 | 1 | 1/14 | 1/40 |
| Med bay | med kit | 3 | 2 | 1/120 | 1/28 |
| Bridge | data card | 2 | 1 | 1/90 | 1/60 |

**Starting stores:**
- Magazine: 40 ammo cans, 30 turret shells
- Hold: 60 food packs
- Spares: 12 cassettes, 10 med kits, 8 data cards

## Courier skiff (the first build)

- No keel, no rail and no guns. Its logistics is one tube along each cabinet chase plus the sill duct between them.
- Stores: the Tools and spares cabinet and the Food stores cabinets.
- Asks:
  - CO2 scrubber cabinet: cassettes
  - water reclaimer: filters
  - galley shelf: food
  - First aid: kits
- Ports: a tube port on the back of each of those cabinets, on the chase.
- Anything over 3 kg is carried by the Half Shell or the player.
- First test: drop a Filter Cassette into the spares cabinet and watch it arrive at the scrubber by itself.

## What it builds on and implementation direction

- **Smart terminal chutes become real.** Today each terminal is chuted, hidden in the walls, to every store when the ship is built. Logistics turns those chutes into tubes in the network that take time and can be cut.
- **Production stays Twitch's.** Logistics only moves things inside a ship. Hauler cargo coming in at the cargo hatch lands in the Hold and joins the stock.
- **Same packet model as far haulage:** items hop from store to port along the cheapest route, so the rules scale from one ship to a fleet.
- **Far away it costs nothing.** A ship nobody is near runs its stocks as rates on a timeline; carriers exist only near people.
- **Prototype in the artifact first (Karl agreed).** Once the rules hold, the game takes:
  - `Logistics.json` for items, stocks and rates
  - the network routing the designer already needs for cables
  - expected cost in code: a build, part files and a protocol bump

**Network terms from the memory notes:**
- chase = edge class; Shell bay = nook; sill duct with a flap valve under doors; 0.22 m gauge.
- A cabinet's back always faces the network.
- Each logistics tube needs its own gate at a bulkhead, for pressure (raised as open in v11; drawn in v14).
- Cables are visible on wall clips; there are no trays.
- The plinth spine carries air, water and fuel only.

## Open questions (none has a recorded decision)

1. **Do guns stop when the ready box is empty?** Lean: yes, which is what the prototype does, so a cut keel is a real crisis. The alternative is slower fire from a reserve.
2. **Sending things by hand:** a room tube port that takes whatever you drop in and sends it to any store or port, like a hospital tube system. No lean.
3. **Torpedoes:** they are far over 20 kg. Either a separate loading rail from the Torpedo room to the launcher, or keep them as cargo. No lean.
4. **From the network notes (v11):** fix standard cross-sections, and build one continuous slice on the Zero Day cockpit window design.