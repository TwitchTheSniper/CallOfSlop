# The shell service network (phases B1 and B2, 2026-11-30)

**Shelved (Sean, 2026-12-02).** "Smaller ships definitely don't handle it well": the in-wall service network is on the back burner,
and may come back for bigger ships. `DesignNetwork.Shelved` (DesignNetwork.Route.cs) is true, so `Route` returns an empty network: no
design carries runs, a mesh, cables, cuts, Service Shells, rail totes or tubes, and the Engineer's panel opens no Services map. The
designer (game and page) hides the Show > Service network tick and the Service pieces' group (a design that holds them still loads), and
`--design-check`'s `--network`, `--cuts`, `--tubes`, `--totes` and `--shells` say it is shelved and pass without running. Nothing of it is
in the self-test or CI. Everything below is kept as it was built: set `Shelved` to false to bring it all back, and run those checks again.

The design's runs that service shells walk, routed from the hull and rooms by the Ship Designer itself. The design is under
`docs/sandbox/design/four-concepts/` on the project-thread branch (DECISIONS.md wins; neon/06-network-data-routing.md). B1 is the
network as data, its routing, its checks and stats, and the Service layer. B2 (neon/07) gives it a body: its runs drawn at their true size
in the designer and in game, the service pieces, power and data cables, and cables a hit cuts and a player splices. The hull cabinets'
chases, ledges, sill ducts and shell bay nooks are B3 (`CABINETS.md`, `DesignNetwork.Cabinets.cs`); shells walking it come later.

## In play

In the Ship Designer (game or web page), open the Interior tab in Plan (Top or Cutaway), then tick **Show > Service network**. The deck's
runs are drawn in gold at the cut:

- crawlways and rails are strong lines;
- ducts are plain lines and side galleries dashed;
- spurs to hatches are faint;
- a single-path feed is red;
- bars are flap valves, squares are nooks, hatches and ports, and rings are risers.

The left panel shows the network's length, the hatches reached, the longest trip from a nook, a nook round's time and its node and edge
count (128 of each at most). Below them are the findings and four tools that click on the deck: **Add nook** (a click on the player's own
nook takes it out), **Move riser** (click its ring, then the new spot), **Toggle crawlway** (on a side gallery) and **Toggle rail** (on
every run of the clicked kind). The panel also sets how many autonomous shells are carried. Esc puts a tool away.

A spawned design carries its network: `DesignParts.AirOf(hash).Network`, routed with the air layout from the same design.

## B2: pieces, cables, cuts and splices

**What a player meets.** In the Ship Designer the Interior's plan, room view and x-ray now draw the network's runs: the keel crawlway
(0.9 x 0.8 m, grating, rail to port, tube to starboard, valves, strip lamps, frame stencils), ducts with a shelf and lid hatches, a
corridor's slotted soffit, risers with rungs, flap-valve locks (two flaps 0.6 m apart, green lamps, a sealed plate with glands, the tube
gate), nooks with four Micro pods and a spares bin, hatch lamps, and the orange power and violet data cables on L brackets every 0.5 m
(no trays). The room furnishings have a **Service** group: Shell nook (the network starts at the player's nooks when there are any), Skirting
flap, Tube port, Spares hutch and Service hatch. In game the spawned ship carries the same mesh as one element, `service`, that collides
with nothing: nobody enters the network (Karl).

In play, in Survival or Creative: a round, shell or blast landing (`ConstructWorld.DamagePart`, 25 damage or more) within 0.4 m of a run
(plus half its section) cuts that run's cables. What is fed through it downstream goes off: its rooms' lamps go dark whatever their
switch, engines and drive pieces stop, guns hold fire, power draws stop. Everyone aboard reads **CABLE CUT: FR n: Mess, Galley and 3
more without power or data. Splice it at a service hatch (F, 6 s, a Wiring Loom)**, or **TRUNK CUT (BACKUP ACTIVE)** when a doubled
trunk's other side still feeds everything. A player splices it by hand: F on a plain floor or wall (one that does nothing else) within
2.5 m of the cut run, six seconds standing by, and a Wiring Loom from the pack, the hands or the ship's stores (free in Creative). Moving
away leaves the splice undone and gives the loom back (as does dying, or someone else splicing it first); when it is done, "power and
data back". A hit that breaks parts off waits for the body's rebuild before it says which parts lost their feed (their indices move).

**Code.**

- `DesignService.cs`: the network's mesh (`Mesh`, cached by `Key`) and the five service pieces (`Furs`, group `Service`). Drawn only
  where a run's whole section is clear of the rooms (past their walls' lining) and the doorways (`OpenSpace`, `ShipNetwork.Doorways`; a
  corridor's soffit inside its own corridor), then pulled inside the skin; faces that meet are 2 to 5 mm apart. A room's port is laid
  0.3 m clear of its doorways where it has wall elsewhere. `--design-check NAME --network` counts the mesh's triangles that show in a room
  or doorway (none should).
- `DesignNetwork.Cables.cs`: power from the Reactor or Engineering ports (else the Bridge, else the main nook), data from the Bridge; a
  shortest way to every port and hatch; the Bridge's power and the Engineering or Reactor's data and every gun hatch's are critical and
  laid again round the first way (`TrunkAvoid`), marked `Trunk`. A design with no second way round (the cockpit-window Zero Day) carries
  two cables in the same run.
- The page draws the scene's `network` block (`DesignScene.Service.cs` `NetworkMeshJson`, `drawNetwork` in index.html); the game's
  designer view `UiShipDesignerScene.DrawNetwork`; a spawned ship `DesignParts.Service.cs` (`AddService`, 12 kg a metre).
- `Constructs/ShipNetworkState.cs`: a body's cut bits per edge (power, data, tube, rail), what each part is fed through (a room's lamps,
  switch and pieces by its port, a piece by its hatch), the reach from the sources (stack only, allocates nothing, worked out only on a
  cut, splice, load or rebuild), `CPart.NetCut`, the alarm, `Hit`, `CutNear`, `Splice`. Gates: `ConstructPower.On`,
  `ConstructThrust.Live`, the gun step in `ConstructWeapons`, `DesignLightSwitches`.
- `Game/GameServiceNetwork.cs`: the splice in hand (`NetSpliceUse` from the Use handler in `GameSandbox.cs`) and the once-a-second alarms.
- Wire: `CBodyKind.Network` (body, edge count, a byte per edge), sent on a change and every 5 s while any run is cut (protocol 519). Save:
  the `NETC` block after `CREW` in `WorldSaveBodies.cs` (only when something is cut).

## B4 part 1: autonomous Service Shells (2026-12-01)

A design carries autonomous Service Shells in its nooks' Micro pods: the designer's shell count, or one a nook when it gives none, at most
8 (`Constructs/NetShells.cs`). Each is a dot on the network, never a body: the node it is at, or the run it walks and how far along, its
task and its job. The server steps them once a second (`Game/GameNetworkShells.cs`, from `NetCablesTick`) on a crewed ship that is awake.

- **Only with a crew member free (Karl).** A spare with no station, or the engineer at the Engineer's Panel with nothing in hand, runs them.
  Nobody free: none sets out, and one on its way goes home (one already at a cut or a hatch finishes). A ship with no crew keeps them docked.
- **Faults first.** A cut run sends the nearest docked shell (no two take one cut); it walks there (2 m/s, 3 on a rail, 3 s through a flap
  valve's lock), splices it in 6 s, and everyone aboard reads "A service shell spliced the ... at FR n: power and data back". No loom is used.
- **Rounds.** With nothing cut, a machine fed through a hatch or its room's flap whose Tune is under 70% sends one; 5 s there put its Tune
  back to 100. Design pieces are not serviced machines yet (a design's Life Support Unit goes by its element's name), so on today's designs
  the rounds find nothing.
- Home to its nook after each job. Nothing is saved: a loaded world starts them docked.

Check: `--design-check NAME --spider-cut --net --shells` (at 10x pace: a cut with no crew stays cut; crewed, a shell splices it and goes
home; the rounds when a machine is behind a hatch).

## B4 part 2: the Services map (2026-12-01)

F at a design's Engineer's panel (`DesignParts.IsEngineersPanel`) opens the Services map (`UI/UiServicesMap.cs`, opened and closed by
`App/Program.SandboxServicesMap.cs`): the network side on and from above, runs in gold, a cut run pulsing red, nooks, hatches and flap
valves, and the shells as dots (grey docked, gold out, white at work). A line names the operator, or says "NO FREE CREW - SHELLS DOCKED";
another counts the cut runs and the ports and hatches they leave without power or data. AUTO ROUNDS [ON]/[OFF] sends
`CActKind.NetworkRounds` (the server takes it only from someone aboard). It closes on Esc, walking away from the panel, or the body going.

- The dots go to clients as `CBodyKind.NetShells` (protocol 529; `NetShells.Write`/`Read`): sent when a task, node, run or the operator
  changes, and every 5 s while one is out; a client draws them where the server last had them. Rounds and the operator are in its flags.
- Window tool verb: `servicesmap` (opens it on the nearest Engineer's panel).
- Dots also carry their driver (protocol 531); a driven dot is teal.

## B4 part 3: driving a shell (2026-12-01)

LINK TO A SHELL on the Services map (`CActKind.NetworkLink`, `Game/GameNetworkDrive.cs`) wakes a free shell (a docked one first) for the
player at the panel. Their body stays standing there, its inputs off; the view rides the shell along the runs 0.15 m over the centreline,
with a headlamp (`App/Program.SandboxNetDrive.cs`). The shell stays a dot: no body and no colliders in the ducts, so the runs are the only
ways it can go.

- **Moving.** W/S go along the run the way the view faces it (2 m/s, 3 on a rail); at a node, W takes the run nearest the look (risers
  by looking up or down). A flap valve holds it 3 s. The client walks it and sends its place 5 times a second (`CActKind.NetworkDrive`);
  the server takes only a step to the same run or a neighbour.
- **Way-marks.** The look line names where it is (FR and run), the nearest cut (else the nook) in metres and which way the next run to it
  lies (ahead, left, right, behind, up, down).
- **Splicing.** F on a cut run, or at its end, splices it in 6 s; the shell is the player's again after.
- **Letting go.** Esc; the body moving more than 2 m from where it linked, being hurt, leaving the ship or the game. The shell walks home.
- Window tool verbs: `netlink` (stand at the panel first: `near Engineer's panel 2`), `netcut` (cut the longest power run), `netdrive SECS`
  (walk towards the way-mark), `netsplice`.
- Not yet: flap locks that cycle air, service levels behind hatches (F at a hatch), the Shell Control Chair's link, zero-g feet, and
  seeing a shell in a duct from a room.

## B5 step 1: rail totes feed the guns (2026-12-01)

Ship logistics' first step (four-concepts neon/10): rail totes keep a design's guns fed from the ship's own ammo
(`Constructs/RailTotes.cs`, the rules in `Game/GameRailTotes.cs`).

- **Who asks.** Each gun's hidden ammo store (the Ammo Box welded to a mount's gun, a module socket's Ammo Container) asks when it is
  under half full. One tote serves a gun at a time; three ride a ship at most.
- **Where it comes from.** Any bin on the ship holding bulk ammo (a Storage bin in the hold, a Materials Bin a player put aboard) whose
  landing is on a rail. Ammo bought at a station lands in the ship's bins; a foundry makes it from steel and bronze.
- **Landings.** A gun's store and a bin each meet the rails at the place on a rail run nearest them within 4.5 m (a hoist or a drop the
  last few metres; it is not drawn and can't be cut yet). A gun with no rail that near is told "no rail within a hoist's reach".
- **The ride.** The tote is loaded at the nearest bin by the uncut rails (the ammo leaves the bin then), rides at 3 m/s, fills the gun's
  store at its landing (an Ammo Box by rounds, a Container by units) and rides home with what didn't fit, which goes back into its bin.
  A save keeps the totes riding with their loads (the `TOTE` block after `SPCT`), so nothing is made or lost by a save.
- **Cuts.** A rail cut (a hit on the run, `ShipNetworkState.CutRail`) under a tote loses it and its load; a tote whose every way on is cut
  waits at its node (pulsing on the map) until a splice opens one. A gun whose rails to the ammo are all cut is told so once.
- **Seeing it.** The Services map draws rails orange and the totes as orange boxes, and lists each gun's rounds and feed (a tote coming,
  no rail, no ammo on the rails, rail cut). The crew aboard hear a lost or held tote and a gun that can't be fed.
- **Wire.** `CBodyKind.Totes` (protocol 533): the totes and each gun's feed, on a change and every 2 s while one rides; the client moves a
  tote on along its run between messages.
- **Rails.** The routing lays a rail on the keel crawlway, a spine crawlway over the top deck where there is room and a gun on the back,
  risers between two railed runs (hoists), and a gun's spur off a railed run; the player turns rails on or off per kind of run in the
  Service view (`netRail`). The Horizon Freighter turns its dorsal rail on so its railgun is fed from the hold's bins.
- **Check:** `--design-check NAME --totes` on a host with a joined client: each gun's and bin's landing, a gun emptied and filled from a
  bin with every round counted, a riding tote's save bytes read back, and a tote lost on a cut rail. Window verb `totes` (loads a bin and
  empties a gun so a tote sets out).
- Not yet (tubes and the life support's cassettes came in step 2, below): a shell carrying the last metre,
  drawn hoists and tote models in the ducts, priorities in combat, far ships as rates.

## B5 step 2: tubes bring the life support its filter cassettes (2026-12-01)

The pneumatic tubes carry spares to the machines that wear (`Constructs/ShipTubes.cs`, the rules in `Game/GameShipTubes.cs`).

- **Who asks.** A serviced machine whose service "replace" uses a part a tube can carry (3 kg at most: a Life Support Unit's Filter
  Cassette) keeps a rack of 2 spares at its hatch, and asks when its spares and those on their way come to 1. A design's Life support
  unit is now a serviced machine (`ConstructPartDef.ServiceAs`): it keeps a Tune, clogs with breathing and is on the shells' rounds (a
  player's own shell can't go in through a design unit's hatch yet: its level is the catalogue part's shape).
- **Where it comes from.** Any part store on the ship fed through the network (a Storage bin, a locker, a shelf: `ConstructBeacons.Kinds`)
  holding one; the nearest by uncut tube gives it up there and then. Six carriers ride a ship at most, at 6 m/s.
- **Fitting.** A shell's round (GameNetworkShells.cs) fits a spare from the rack to each of the most clogged slots (Tune to the replace's
  100) and cleans the rest (to the clean's 80, never lower than they were). No spares: cleaned only. Before this a round set every slot
  to 100 from nothing.
- **Cuts.** A tube cut under a carrier loses it and its part; one whose every way on is cut waits at its node until a splice. A machine
  that can't be served says why once (no tube to it, none in a store on the tubes, the tubes cut).
- **Tubes.** The double bottom's lightening holes now carry the tube as well: on a ship with no keel crawlway (the Gleaner, the skiff) it
  is the only way fore and aft, and without it the hold's port was cut off from the engine room's hatches.
- **Seeing it.** The Services map lists each machine's Tune, spares and feed, and draws the carriers as small diamonds. The machine's F
  reading gives its spares. Saves keep the racks and the carriers riding (the `TUBE` block after `TOTE`); `CBodyKind.Tubes` (protocol 544).
- **Check:** `--design-check Gleaner --tubes` on a host with a joined client: the machine and the stores, cassettes put in the hold's bin
  and carried to the rack with every one counted, the client's rack, a round fitting them, a riding carrier's save read back, and a
  carrier lost on a cut tube.
- **Small ships (2026-12-01, Karl's Grafter).** A hull cabinet's CO2 Scrubber is a serviced machine as a room's unit is, reached
  through its room's port; a Shell bay is joined to the nearest run within a room's reach (10 m), not 4 m, so a small ship whose rooms fill
  the hull still reaches its hatches.
- Not yet: food, med kits and data cards (nothing in the game uses them yet), the Smart terminal's chutes as tubes, drawn carriers in
  the ducts, priorities in combat, far ships as rates.

## Data and routing

- `ShipNetwork.cs`: nodes (junction, hatch, nook, flap valve, port, ...), edges (keel crawlway, double bottom, side gallery, soffit,
  dorsal, riser, port branch, ...), stats and issues. `NetworkSpec` (`ShipDesign.Network`) holds only the player's overrides (nooks,
  risers, crawlways, rails) and the shell count. It is saved only when not default, so older designs keep their hash.
- `DesignNetwork.Route.cs`: deterministic from the design. Every peer and the page route the same network, so nothing goes on the wire
  (no protocol bump in B1). Its order is:
  1. a keel crawlway where it is clear 1.1 m, otherwise an underfloor duct;
  2. side galleries, corridor soffits and a dorsal run per ceiling level;
  3. risers at shafts and engineering bulkheads;
  4. stitching, nooks, ports and hatch spurs;
  5. flap valves where a run crosses an air zone;
  6. merging, then the 128-node and 128-edge cap, with a lean re-route when it is passed.
- `DesignNetwork.Checks.cs`: hatches unreachable from a nook (error), single-path power and bridge feeds, compartments with no access,
  risers without rungs, an unshielded reactor and more shells than pods (warnings).
- `DesignAirBounds.cs`: the compartment query shared by the game's air layout and the network.
- `DesignNetwork.Service.cs` / `DesignScene.Service.cs`: the page's `service` block (sent only while the layer is on, cached per design
  in the session's `BuildContext`) and the editor ops `netNook`, `netRiser`, `netCrawlway`, `netRail`, `netShells`.
- The game's layer is `UI/UiShipDesignerService.cs`. The page's is `drawService`, `serviceClick` and `servicePanel` in
  `tools/ship-designer/wwwroot/index.html`.

## Checking

`--design-check FILE|NAME --network [--network-list]` routes twice and compares (determinism), then prints counts, stats and findings.
It fails on an error, an overflow, or a game ship whose network differs from the designer's.

`--design-check FILE|NAME --cuts` spawns the body and prints its cables and what is fed; shoots one side of a doubled trunk (critical loads
must stay fed) and the run whose cut takes most, through `DamagePart` as a round does; sends the bits through the wire and a save and back;
times the reach worked out again (no allocation); then splices every run and checks everything is fed again. A design's `service` element
and its triangles are in the plain check's element list.
