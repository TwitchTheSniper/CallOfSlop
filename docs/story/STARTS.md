# Starts

Karl (2026-11-13): "allow it such that there may be different starts to the game on different planets/characters/backgrounds";
(2026-11-14) Survival and Creative, "both with the rust bucket as the first start you can choose from". A start describes
how a new world begins. The menus (Single player and Multiplayer) list the starts in order for both Survival and Creative.
The penal colony start and its tutorial, the warden's induction, were removed (2026-11-17; docs/removals-notes.md, the old
docs in docs/archive/colony).
The story was removed (2026-11-21, docs/removals-notes.md): starts stay. Code: `Source/Game/StoryStarts.cs` (the files), `Source/Game/GameStoryStart.cs` (the
game's side). Check them with `--check-starts` (to `callofslop.log` next to the DLL); a start aboard a design with no Life support unit is a
problem there, since nobody can breathe its rooms (they would wake on suit air).

## A start file

`Story/Starts/<Id>.json`, format `call-of-slop-start/1`. The file's name is its id, which the settings (`story_start`) and a
saved world keep. Text is ASCII.

| Key | What |
| --- | --- |
| `name`, `order` | the menus' Start row (low order first) |
| `default` | the start the menus fall back to (the rust bucket). A world saved without a start plays none of these: `StoryStarts.Legacy`, no opening |
| `placeholder` | a rough start; the chooser says "(placeholder)" |
| `character`, `background`, `about` | who you are, a line on who you were, the menus' paragraph |
| `map` | the planetoid it begins on (a Sandbox map), or `"any"`: the map picked on the menu |
| `opening` | a file in `Story/Opening` (docs/story/OPENING.md), or `"none"`. An opening with no `"ship"` wakes everyone at the start, with the wreck (when named) out past them |
| `tutorial` | `"none"` or left out (the induction went with the penal colony; any other value is refused) |
| `kit` | the start kit by blueprint or part name; left out: the shipped one (`Constructs/SurvivalStart.json`). A map's own `"survivalStart"` still wins |

## A ship start

An opening (Story/Opening) whose `"ship"` names a blueprint builds it in orbit over the start
(`"orbit"`: m over the ground, at least the sky's edge plus 400 m), going round at a circular orbit's speed, and everyone
wakes standing in its frame at the `"wake"` spots (`[x, y, z]` in the ship's own metres from its first part's middle, one
each in turn). The next space tick makes it a ship (docs/space/SPACE.md). An opening's `"company"`
(`[{ "ship": BLUEPRINT, "faction": KIND, "behind": M }]`) adds a nobody's ship on the same circular orbit, `behind` m back
along it (negative: ahead; 150 m to 5 km), crewed by that NPC faction kind (Crew/Factions): `GameSpaceStart.OpeningCompanion`. The save keeps the ship (the Opening section),
so friends who join later wake aboard it too. A ship start works in Creative too (no kit; the parts menu has
everything; stock guns kept): `SandboxStartKit` builds only the ship there. Code: `Source/Game/GameSpaceStart.cs`.

`"design"` in place of `"ship"` (the lap, 2026-11-30) names a shipped Ship Designer design (`Constructs/Designs`, by file name)
instead of a blueprint: it is built as a design body (docs/sandbox/SHIP-DESIGNER.md), its tanks full. With no `"wake"` spots
everyone wakes on the deck by its seats, helm first (`GameSpaceStart.OpeningSeatSpot`). An opening names one or the other.

## A site start

An opening whose `"site"` names a blueprint (Sean, 2026-11-25: the Zero Day works test start) builds it whole on the ground,
on the flattest dry ground within 1.5 km of the map's spawn (its footprint's ground varying under 2.5 m is taken at once, else
the least varied; never a sea's water), its floor on the highest ground under it, turned as the blueprint is. Everyone wakes
`"siteGap"` m (default 15) out past its front, the blueprint's low-z end, facing it. `"siteIdle": true` builds every Line Console
on it stopped (its "start on" setting off too, so a save keeps it so). Survival and Creative: in Creative its stores come
as any creative spawn of the blueprint (the works' bunkers, silos and fuel full), in Survival empty, and `"kit": []` gives no
kit. The save keeps the wake spot (the Opening section's crash site). A site and a ship are not both allowed. Code:
`Source/Game/GameSiteStart.cs`.

## A crash start

A site start whose opening names `"crashAt"` (Sean, 2026-12-05, the Tangle crash: brief A in project files
survival-start/BRIEFS.md) wakes everyone far from the site. Places are a map's named place (brief D's district: `"start.crash"`,
`"start.warehouse"`) or `[lat, lon]` in degrees, on a planetoid only; a place not on the map falls back to the plain site start.
- `"siteAt"`: the site is built on the flattest dry ground round that place instead of round the spawn.
- `"crashAt"`: the opening's `"wreck"` lies there burnt out (every part broken, nothing works, salvage only; not debris, so it
  never clears away), nose towards the site, and everyone wakes `"crashGap"` m (default 12, 3 to 60) from it on the site's side,
  facing it. Late joiners wake there too (the Opening section keeps the spot).
- `"shuttle"` with `"shuttleAt"`: a part-built entry (`Constructs/PartBuilt.json`; the Depot Shuttle wreck) built on the ground at
  that place and its parts left off (`ConstructPlans.Apply`); the whole modules cut out of it are laid at the site blueprint's
  `"modules"` spots (the depot's engine row), so each fits the ghost its socket shows. A site blueprint's `"sleepers"` are laid prone
  when a person first comes within 120 m (power-and-links.md "Loose bodies, sleepers and module spots"). Once the site's genset
  runs, those still down get up one by one, 12 to 55 s after (GameSiteStart.cs).
- A death with no bunk to wake in (any death rule but permadeath; with "Last checkpoint", until a Bunk is lain in) brings the
  person back to the crash site, not the map's spawn points.
- `"sunsetIn"`: minutes of daylight left at the wake spot when a new world begins (Creative too). The server moves the space
  clock on, under one turn of the planet, the first tick the map's space is up; polar day or night leaves it.
- Survival only: `"sidearmOnly"` gives the sidearm in both gun slots (no rifle; one gun, one magazine) with `"sidearmMags"` spare
  magazines (0 to 14), full again at each spawn; the count reaches the client in `Msg.Fate`'s bits 2-5 (protocol 573). Other
  Survival worlds keep endless reserve. A reload short of a full magazine tops the counted reserve up from carried bulk `ammo`, 10 rounds
  a unit (the Foundry's, production.md "Ammunition"): the client counts the rounds and the server takes the units, a byte after
  `Msg.Reload` (protocol 576, `GameSandboxSidearmAmmo.cs`). With none carried an empty gun says so. `"capLamp"` puts a Cap Lamp in each person's backpack as they first wake.

Code: `Source/Game/GameSiteStart.cs` (the places, the wreck, the wake), `Source/Game/GameCrashStart.cs` (guns, lamp, respawn,
clock).

### The locator

An opening's `"locator"` (brief L, 2026-12-05) is a list of up to four marks, each `{ "label": "Depot", "to": "site" | place,
"after": place, "near": 150, "reach": 40 }`. A person sees one quiet bearing near the top of the HUD: a small amber chevron over
the way with the name and distance under it, at the screen's edge pointing round when the way is off screen (`UI/LocatorHud.cs`).
A mark unlocks for a person once they come within `"near"` m of its `"after"` place (none: from the start) and goes for good once
they come within `"reach"` m of its place; of the unlocked, unreached marks they see the last in the list. `"to": "site"` is the
site's `"siteAt"` place. The Tangle crash points at the depot until you reach it, then at the shuttle wreck once you have been to
the iron bed. The server works it out once a second (`Source/Game/GameLocator.cs`) and sends a person their mark when it changes
(`Msg.Locator`, protocol 577); each person's progress is two bits a mark in their world record (the save's Locator section), so
a rejoin carries on. A place the map hasn't got is logged as REFUSED and its mark never shows. The Depot Wall Map (a part,
`DistrictMap.cs`) shows the rest of the district: [buildings.md](../sandbox/constructs/buildings.md) "The Depot Wall Map".

## How a world picks its start

- **New world**: the host's choice (the Start row on the Single player or Multiplayer page; `Settings.PlayedStartId`), on
  that start's own planetoid, or the map picked for an any-map start. A start asked for
  on another map (a host who changes the map in the lobby) gives the any-map start there (`StoryStarts.For`). Window-tool
  runs with no `--start` play the any-map start, on the map as it is.
- **Saved world**: the start it was made with. The save keeps it in a `STRT` section, written for every start since
  2026-11-17 (before, the default's was left out). A world with none is from before starts, which made it a penal colony
  world: it plays `StoryStarts.Legacy`, with no opening, and its colony stays as plain constructs.
- **Server only**: clients never need the start. The opening's captions and lines come from the server, and the skip hint is the default
  opening's.

## The starts now

- `Grafter` (the lap, 2026-11-30: docs in project files gameplay-loop/LOOP.md): the Grafter, Karl's salvage shuttle from the Ship
  Designer (it replaced the Gleaner tug on 2026-12-02), 5.8 km over Caledon with Caledon Highport 40 km up (its shipyard sells the
  next ship: station.md "Shipyard"). Its drives burn fuel from its one tank, and refuelling is at a station. It has no lift drives, so it
  lifts off only the small moons (Mille, Crumb), not Caledon. Its life support unit stands at the hold's aft wall and its oxygen
  tanks on the cabin's fore wall (2026-12-02: without them the helm read vacuum in a full room). Not the default. Survival and Creative.

- `RustBucket`, `Magpie` and `ZeroDay` were removed with the old generated ships (Karl, 2026-11-28: ships come from the Ship
  Designer now; the Zero Day frigate stays as what the Zero Day works build). `Ground` is the default start.
- `Interactions` (Karl, 2026-11-20: the trade world, the Traders first): a Zero Day Frigate (a stand-in since the Magpie went) over
  Caledon with Caledon Highport 40 km up, its own card (`Story/Opening/Interactions.json`). The Traders run their supply lines between
  their stations (`Crew/Stations.json`), each station uses and makes goods, and trade is barter with a tab (`Game/GameTabs.cs`).
  `--economy-sim` plays it. Survival and Creative.
- `CapitalDuel` (two Mainframes held 10 km apart off Redrock) was removed with the Mainframe (Karl, 2026-11-20: capital ships
  on the back burner): docs/archive/capital/mainframe.md says how to bring both back. The openings' `"hold"` stays.
- `ZeroDayWorks` (TEST START, last; Sean, 2026-11-25: "a starting point that spawns you in front of an idle, full Zero Day
  factory, for quicker testing"): the whole Zero Day works (docs/sandbox/constructs/zeroday-works.md) on Caledon's flattened
  pole (the landing ground, 175 m across: WORLDS.md "Places kept flat"), its Line Consoles stopped, everyone waking 20 m south
  of its assembly yard, looking north into it. A site start (above); no kit. Survival and Creative.
- `ZeroDayWorks2` (TEST START, after it; Sean, 2026-11-25): Zero Day Works II, Sean's Factory Lab layout (`zeroday_works2`,
  Source/PartKit/Generators/ZeroDayWorks2.cs, the layout in Constructs/Factories/Layouts/ZeroDayWorks2.json) with no walls or roof,
  224 x 216 m (its corners 156 m from its middle, inside the pole's 175 m), Line Consoles stopped, everyone waking 20 m past its
  low-z end. A site start; no kit. Survival and Creative. Its four 714 kW gensets are bodies of their own beside it (a body runs one
  engine), each on a heavy power cable to a Heavy Power Terminal on the floor: power-and-links.md "Heavy power cables".
- `TangleCrash` ("Crash on Tangle", Sean 2026-12-05; beside the ground start, which stays the default until this one is proven):
  a crash start on Tangle, late afternoon, the sidearm with two spare magazines and a Cap Lamp, no kit, a depot about 450 m
  off: the Tangle Depot (brief W, `Source/PartKit/Generators/TangleDepot.cs`: Smelter, Foundry, a bare Press with six dies on racks,
  painted floor bays, bunk room, genset, roof sentries, four dormant walkers), the Depot Shuttle wreck on its pad 2.5 km west with its
  lift engine modules in the depot's east bay. The crash wreck is still a burnt Limpet (look work). Survival and Creative.
  The cache (brief X, 2026-12-06), the same however many play (Sean: each person brings only their own sidearm and Cap Lamp): a
  Kit Crate in each of six floor bays (Extruder, Building Station, Bake Oven, Panel Former, Laser Cutter, Sawmill: `Constructs/Kits.json`),
  58 steel blanks on a Piece Rack chuted into the Press, Life Support spares (2 Circuit Boards, a Wiring Loom), a Planner Console,
  a Power Lead Reel for the flatbed, the Rotary Drill Rig loose (1.1 t), three crates of depot stock (Batteries, Bulkhead Lights, Fuel
  Tanks: parts Caledon Highport buys), a battery lamp on the genset. The Smelter's hydrogen goes by a Belt Sorter into a Gas
  Compressor set to Fuel and on into the genset's tanks (380 l: about 30 h idle, about 3 h with the line running flat out); the
  Foundry's rounds go by a second sorter into an Ammo Container whose feeds reach the three roof guns (their Ammo Crates, 1,200 rounds each, are the reserve: brief Q2 sized it to night two).
  The genset's switch by the east door also lights the hall and the canopy and wakes the guns (a Wireless Sender on channel 93, a
  Receiver by each floodlight, an AND Gate before each gun), so the depot is dark and its guns asleep until someone starts it. An
  ammunition locker by that door (an Ammo Container) holds 6 units of bulk ammo, 60 sidearm rounds. Two Fluid Hose Reels on the shuttle
  pad's painted middle fill a landed Depot Shuttle from the depot's fuel, leaving the genset 40 l (an inlet on each side of its hold; the compressor makes 300 l
  in about 3 min while hydrogen lasts).
  `--depot-check [--seconds S]` builds it as the site start does and runs it headless: fuel from tipped dirt, rounds to the guns, the cache.
- `Ground` (the default): the map picked on the menu, the shipped start kit round its parts rack in Survival, no opening: what every
  Sandbox world was before the openings.
- `PenalColony` was removed with the colony and its induction (2026-11-17): a world made with it plays the any-map start.
- `Castaway` (PLACEHOLDER) went with the story (docs/removals-notes.md).
