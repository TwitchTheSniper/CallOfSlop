Spider Saboteur Drone Shell: spec as of 2026-11-30. This is a concept only: there is no code yet, and the numbers are starting points to tune.

**Sources read:**
- /mnt/project-files/spider-shell/spider-shell.html, the concept page (14:29). It is the same as artifact S85MYeGyX48L6YQDhZoDd3.
- /mnt/project-files/spider-shell/spider-mockup.html, the mock-up (17:56, v23). It is the same as artifact VfKTpNhbK4fB4wxGGUmF97.
- /tmp/claude/memory/team/silo/spider-drone-shell.md.

I didn't fetch the artifacts because the local files were current. Where the concept and the mock-up disagree, the later mock-up decision (v21+) wins.

## Identity and frame
- Karl's words: "a small little drone, like a saboteur". He loved the concept and likes the animatronic direction (v16+).
- Its job is to get in, break things quietly, and die to one boot. It is not a fighter.
- It is **frame 5** in Shells.json. The frame list and the module list are wire bytes, so the Spider and its new modules go at the end of each list and `ProtocolVersion` is bumped.
- It wakes from the **Shell Control Chair** like the other shells. "Chair linking" means only this; nothing else about the chair is specified.
- **Scale 0.2.**
  - Body about 0.25 m tall, leg span about 0.6 m, about cat-sized ("palm-sized" in the lede).
  - It sits between the Service Shell (0.1) and the Half Shell (0.5). The others: Robot 1.0, Mining 1.5, Construction 2.8.
  - It fits through its own 0.3 m hole. Its hole opens the way for boarders (an airlock or door from inside). It does not cut a person-sized hole; that stays the Limpet breaching cutter's job.
- **Chassis:** a hexagonal puck 0.1 m deep, open frame. It holds the power bus, control board and leg drives. Light grey service paint over dark steel, with safety orange only on fast-moving parts (stingers, knee joints).
- **Optics head:** one main lens and two small ones, low and forward. The player's view sits just above the surface it stands on. The head can be swapped for the Plated Head.
- **Docking:** a **Tiny pod**. Folded, it drops onto its belly with legs pulled in tight, knees up and stingers flat in front. The concept also says "legs drawn up over its back". The fold needs new spider joint numbers, the same kind of change the leg modules made.
- It fits ducts, service hatches and the Service Shell's levels.

## Stats (proposed)
- Speed: 0.9 on floors, 0.7 on walls and ceilings, 0 while anchored.
- The mock-up walk darts up to about 1.5 m/s in bursts, as an alternating tripod: two sets of three feet. Each foot stays planted until it falls behind, so the stride always matches the speed.
- Jump 0.3, climb 0.15 m ledges (the Service Shell's numbers).
- Damage 2, as fragile as the Service Shell. One hit or stamp kills it; losing one leg doesn't stop it.
- Lift 0.1, sit false. It can carry a fuse, a chip or its own cut plug.
- Tech tier 2.

## Proposed Shells.json fields
```
{ "name":"Spider","part":"Spider Shell","scale":0.2,"speed":0.9,"damage":2,"lift":0.1,"sit":false,
  "jobs":["saboteur"],"jump":0.3,"climb":0.15,"climb":"any" /*new: any surface*/,
  "slots":{"head":"Optics Head","back":"Cutter Laser","leftArm":"Stinger Limb","rightArm":"Stinger Limb",
           "leftLeg":"Spider Leg Bank","rightLeg":"Spider Leg Bank"},
  "fixed":["back","leftLeg","rightLeg"], "fold":{ /*new spider joints*/ } }
modules (appended):
{ "name":"Cutter Laser","slot":"back","kind":"laser","part":"Shell Cutter Laser","power":1200 }
{ "name":"Stinger Limb","slot":"arm","kind":"stinger","part":"Shell Stinger Limb" }
{ "name":"Spider Leg Bank","slot":"leg","kind":"leg","legs":3,"grip":"magnet" }
```
- The proposal uses the key `climb` twice (0.15 and "any"). It needs a separate name, for example `surface:"any"`.
- The six slots are unchanged.
- The back slot's laser pack replaces the Power Pack and carries its own cells.
- On the Shell Gantry, the laser and leg banks are fixed. The stingers can be swapped for a Grip Arm (to steal a small part) or a Welder Arm (a small hull-repair crawler).

## Versions (mock-up Version switch)
- **Laser:** cells, coolant and radiator fins.
  - In the concept the pack and three fins sit on its back.
  - From v13–15 the back pack and fins were removed, and the laser capacitor or air cylinder moved into a small slatted bay inside the rear of the body. The mock-up's part text still describes back fins, so it is stale.
  - Heat: about 90 s of cutting in air, about 50 s in vacuum (the radiator is its only cooling), then it pauses.
  - The pack holds about 3 plain-skin holes, then the drone goes back to its pod to charge.
- **Punch:** a dented air bottle on rubber straps, a small compressor, and a pneumatic short-stroke ram with a hardened chisel.
  - It stitch-punches **24 holes** in a ring, 2 blows each, shuffling round between them, to free a 0.3 m plug.
  - No heat limit and better against armour ("armour or not"), but very loud: it "rattles like a washing machine full of spanners", with a wobbling bottle, loose flap and puffs.
  - A round top-hinged air hatch on the rear quarter clacks open on every blow.
  - The Punch still punches under itself. Moving the ram onto the boom has been offered to Karl but not decided.

## Power (mock-up Power switch: Pack only / Battery / Engine)
- **Pack only:** the default described above.
- **Battery:** four cells inside the open-frame body. Silent, about twice the running time, but heavy for its size. Recharges in the pod.
- **RC Engine:** a single-cylinder (I1) Engine Kit engine at RC model size.
  - Layout: an upright air-cooled cylinder on two bearer rails across the body, crank along z. Finned cylinder with a red anodised head, glow plug, carburettor with a foam filter, flywheel belted to an alternator, fuel tank, tuned pipe out the +z side (the smoke comes from there).
  - Speeds: 6,000 rpm idle, 15,000 cutting or punching, about 22,000 at a full dart.
  - Runs for hours on a cup of fuel, but it is loud, smoky and vibrates the frame: "suits a salvage drone better than a saboteur".
  - **New work:** the Engine Kit's smallest size today is Small (a 28 kg cylinder), so a **Tiny size** has to be added to the kit.
- Not decided: which power options ship.

## Magnet feet and walking on any surface
- Each foot is an electromagnet with a ring of hardened steel spines. The claws splay on planting and the pad tilts to the surface normal.
- Grip by surface:

| Surface | Holds with | Grip | Pace |
| --- | --- | --- | --- |
| Steel (design skin, decks, steel parts) | Magnets | 4 g | 1.0 |
| Rock, ice, concrete, terrain | Spines | 1.5 g | 0.7 |
| Glass, rubber, wood | Friction | 0.4 g | 0.6 |
| Each leg lost | | −15% grip | −10% pace |

- **Rule:** the part of the felt pull that points away from the surface must stay below the grip. On a ship that pull is `ShipGravity.PersonPull` (exists today); on the ground it is the planet's pull. Pull along the surface only slows it.
  - A 5 g burn tears it off forward skin; at 2 g it holds and crawls slowly.
  - A 1 g rock cave roof holds only because of the 1.5 g spines. On heavy worlds it falls off ceilings.
  - Two legs lost on one side leaves about 2.7 g.
- **Torn off:** it drifts. Like magnet boots, a surface within 2.5 m under its feet draws it back in. Jump pushes off on purpose.
- **Edges (new work):** "down" becomes the surface normal read from leg probes. It rolls round convex edges and climbs from floor to wall at concave ones.
  - The camera rolls with it, with an option to keep the horizon level.
  - In the mock-up (v23), convex corners use a roll-over state: stop at the edge, pivot at 9 rad/s, continue.
  - Known rough spot: the rear legs overstretch to about 1.13–1.2 reach for a few frames.
  - `padSafe` tests flatness along the local surface normal.
- **Legs (animatronic, v16–20):** swivelling hip servo; lift and knee-flex cylinders riding above a slotted twin-rail thigh, on clevis hinges; a knee servo drum whose lamp is amber while the leg is in the air; an ankle ball. Knees sit high and feet wide.

## Cutter (decided: forward boom, never under the drone)
- Karl's point: a belly cut would blow the plug into the drone. So the Laser cutter rides a **telescoping boom** under the belly.
  - Walking: the boom is retracted and its swing arm folded back.
  - Cutting: the boom slides out ahead of the nose, with the cut centre **0.41 m in front**, and the arm sweeps the **0.3 m circle** there.
- **Design rule for the real shell: never cut the hole under the drone.** This replaces the concept's belly turret ring.
- **Sequence:**
  1. Anchor, 2 s: a magnet clank that people aboard can hear.
  2. Pierce, about 8 s: a 5 mm leak, a hiss and a glowing spot inside.
  3. Ring, about 50 s: a 2 mm kerf. Kerf leak area = length × 3 mm, reaching about 20 cm²; only a small room trips its bulkheads.
  4. Tab: the last 5 cm is burnt from the side. The 0.07 m² plug blows out (held in by about 7 kN at 1 atm), or falls in if the room is already empty.
- A 0.3 m hole vents a 30 m³ cabin to half pressure in under a minute: a slow, nasty leak, not a blow-out.
- Fire while walking makes a **Line cut** for salvage. Moving off a ring keeps the kerf; anchoring over it again carries on.
- **Cut rates** (circumference 0.95 m; a cable or pipe takes 1–2 s):

| Material | Rate | Its hole |
| --- | --- | --- |
| Interior wall, door leaf | 3 cm/s | 30 s |
| Plain design skin, light plate | 2 cm/s | 50 s |
| Heavy plate, hull frame | 1 cm/s | 1.6 min |
| Armour | 0.5 cm/s | 3.2 min |
| Glass, rubber | 4 cm/s | 25 s |

- **Air:** holes add area through `CfgKey.Hole` (up to 4 m², choked flow, exists today). Nothing about the air changes on the wire.
- **Hulls:** steel construct parts take real holes through HullHoles (up to 4 per part, exists today). Ship Designer skin has no cut geometry yet (new work); until then it gets a scorch-ring decal and still vents.

## Stinger (2 front limbs)
- They fold like a mantis under the head while walking. The melee key rears the drone and jabs forward.
- Reach 0.35 m, stroke 0.6 s. Hardened spike with copper electrodes in the tip. It can't sting while anchored. They also walk otherwise.
- **Effects:**
  - A person without a suit: 8 damage.
  - A cable, pipe or link: cut until rewired (new).
  - A machine: shorted, stopped for 20 s, with a little damage (new).
  - A robot shell: hits a limb's actuator by the existing hit-by-limb rule.
  - A space suit: a slow leak, about 60 s of air (new, open question).
  - A door panel: shorted, so the airlock or door opens or locks (new).
- Numbers go in the weapon builder's `MeleeStats`; the shell code needs a new stinger kind.

## Recipe (tier 2)
| Part | Materials | Parts | Time |
| --- | --- | --- | --- |
| Spider Shell | steel 6, copper 3, rubber 1 | Circuit Board 1 | 18 s |
| Shell Cutter Laser | steel 3, copper 5, gold 1, glass 1 | Circuit Board 1 | 20 s |
| Shell Stinger Limb | steel 1, copper 1 | Bearing 1 | 6 s |
| Spider Leg Bank | steel 2, copper 1, rubber 1 | Bearing 3 | 8 s |

The whole drone costs steel 15, copper 12, rubber 3, gold 1, glass 1, Circuit Board 2, Bearing 8.

## Counterplay
- Faint foot ticks and the pierce hiss can be heard. A new **hull contact sensor** part puts a line on the alarm panel naming the room.
- The cut glows red on the inside of the wall.
- A burn or spin past 4 g shakes it off.
- It is easy to shoot or stamp on.
- Armour is 4× slower. Cofferdams and empty rooms vent harmlessly. Cables in conduit behind plate get cut first.
- A welder can patch a hole (new work, shared with bore holes and the breaching cutter).
- Later: crew take long guns to the spot, as boarded crews already do.

## Build order
1. Frame, parts and a six-legged floor walk (shell parts generator, a new gait), and Tiny pod docking.
2. Walking on any surface: grip against pull, edges and the camera.
3. Ring and Line cuts: room air holes, real holes in steel parts, a scorch decal on design skin, cut cables.
4. Real holes in Ship Designer skin, and the plug flying out.
5. Stingers: shorted machines and doors, suit punctures.
6. Counterplay: the contact sensor, welded patches, crew response.

## Open questions for Karl
| Question | Lean |
| --- | --- |
| 8 limbs (6 legs + 2 walking stingers) or 6 | 8: the mock-up and module design use 6 legs + 2 stingers |
| Is size 0.2 small enough | answered: Karl confirmed "small little drone" |
| Cut times: 50 s plain skin, about 3 min armour | proposed values only |
| Plug blowout, step off before the last cut | lean yes: the tab rule, and now moot through the boom |
| Real holes in Ship Designer skin now, or a scorch ring first | lean: scorch ring first, real holes later (build order step 4) |
| Stinger punctures suits; a cut cable breaks the link | lean yes, both listed as new work |
| Punch ram onto the boom | offered, undecided |
| Which power options ship; Tiny Engine Kit size | undecided |

Mock-up working notes: `moveRig` (rollN/rollE), the leg helper is `placeH` (not `place2`), hinges use `mkHinge`/`setHinge`, and recordings go to the artifact db collection `recordings`.

STATUS: done (read only, nothing changed).
## Karl's additions, 2026-11-30 18:04 (these win over anything above)
- First person and third person view for the spider, switchable.
- Its own UI on the bottom-left of the screen (charge, heat, grip, cut progress, version, power).
- Keybinds for its actions (cut, sting, anchor, boom, view, crawl through), in Keybinds so they can be rebound.
- A way to get through the hole it has cut, with an animation (it folds its legs and squeezes through).
- Ship both versions (Laser and Punch) and both power options (Battery, RC Engine); it needs its own Tiny pod dock and links from the Shell Control Chair.
