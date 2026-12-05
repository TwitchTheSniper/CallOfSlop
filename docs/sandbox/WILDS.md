# Wild zombies and zombies on planetoids

Karl (2026-11-30): Tangle, the jungle moon, "will then be populated with zombies". The Zombies mode stays archived; what
comes back is its zombie (the AI, the horde controller, the clients' zombie stream, the drawing), which Sandbox already
used for its Spawn tab, now at home on a round world.

## The wilds (`Source/Game/GameSandboxWilds.cs`)

A map's `"sandbox"` section may hold `"wilds"` (`SandboxWilds`, MapSandbox.cs; Tangle's is written by
`Source/Planets/Worlds/TangleWorld.cs`, `--gen-planet Tangle`):

| Key | Default | Meaning |
| --- | --- | --- |
| `zombies` | 12 | How many round each person (0 to 64; 0: none) on ground no biome row names. |
| `near`, `far` | 35, 80 | They rise out of the ground between these distances (m), never within 50 degrees of where the person looks unless past 60 m, not in a trunk, a rock or a construct, and not 25 m above or below them. |
| `gone` | 170 | A wild zombie further than this from every person goes. |
| `every` | 3 | Seconds between risings per person while there are fewer (half that under half the count). |
| `runners` | 0.25 | The share that run; the rest walk (a type with its own gait keeps it). |
| `danger` | 1 | Health scale of the zombies risen (the Sandbox has no rounds). |
| `quiet`, `quietScale` | 0.3, 600 | On a planetoid: the share of the ground a slow noise mask (that many metres across) keeps quiet. |
| `slope` | 42 | Nothing rises on ground steeper than this (degrees; a planetoid's). |
| `held`, `heldSight` | 60, 120 | Held ground (below): nothing rises within `held` m of a standing structure a person has taken (0: off); a rising moved out of it goes where no person within `heldSight` m sees it. |
| `safe` | none | Circles where nothing rises: `{"lat", "lon", "radius"}` on a planetoid, `{"x", "z", "radius"}` on a flat map. Zombies may still follow a person in. |
| `biomes` | none | Rows by planetoid biome name (fields included): `zombies`, `every`, `runners`, `danger`, `cast` (type key to weight), `surge` and `crawlers` (Ambushes). A row's unset values are the section's. |
| `nests` | none | On a planetoid: the sources of the hordes (Nests, below). |

Survival and Creative alike. Server only: they are ordinary zombies of the Sandbox's horde (nobody's, under the host's
zombie cap and the individual tier's), so clients see them through the zombie stream as any spawned zombie. People are
hunted; spawned bots are not counted as people (enemy bots are on nobody's side, friendly bots fight them).

### Held ground (survival start brief B, Sean 2026-12-05)

Sean: the player never sees a zombie appear; they come at a base on foot from the jungle (`Source/Game/GameSandboxHeld.cs`).
Held ground is the box of every standing structure (an anchored or pinned body, or one with a Rotary Head: a lone drill rig
counts) plus the `held` band beyond it. Vehicles, loose pieces, wrecks and nest structures hold nothing, and a structure
holds its ground only once taken: a person has stood within its band with no live zombie inside it (a site start's
building counts once it is cleared), and never while a live nest's territory covers it. It lapses when the body goes or
stops standing.

A rising try whose ground lands on held ground (`WildQuiet.Held`) is not dropped: it walks on out along its bearing,
away from the person, in 16 m steps until it leaves every band, then 10 m more, and rises there only if no person within
`heldSight` sees it (a clear line from their eye to its head past the ground, trunks, rocks, constructs and dense cover),
so as many come. Such a zombie isn't sent away nearer than where it rose plus 40 m (`Zombie.SbGone`), and counts toward
the person's number while it walks in; that leave shrinks 0.8 m a second (a walker makes 1.3), so one stuck out there still goes. The surge's crowd groups take their spot the same way; a perch or a hide is never
on held ground. Zombies still walk in, follow people in and attack what is there.

Cost: the bodies are looked at 512 a tick in a rolling pass, never per rising (whether a free body carries a Rotary Head is kept on the body per part count); a finished pass lays a hash of 64 m cells
naming the structures that reach each (only when what stands changed), so a try asks one cell's few boxes. With Zero Day
Works II standing on Tangle (one 5,646-part body, 323 m across) the held tick was 0.002-0.015 ms mean.

### Machine noise (survival start brief C, Sean 2026-12-05)

A base is attacked because it is loud; a silent base is left alone (`Source/Constructs/MachineNoise.cs`,
`Source/Game/GameSandboxNoise.cs`, numbers in `Constructs/Noise.json`). Each kind of running machine makes a number of
noise (`kinds`: genset 1; press, Extruder, formers, cutters, ovens 2; refiner, recycler, gatherer 3; smelter, Foundry,
drill head, digging pieces 4; a part's own name in `parts` wins). Running is the machine's own working state (its lamp's
Running and a busy store; a fuel plant giving power; an engine genset's engine running), so both peers read it alike.

Once a second, over held ground's standing bodies (the held pass: it runs with `held` 0 too), each body's level eases
towards its noise now: up in a few seconds, down over `fade` (60 s) once machines stop, times `night` (1.5) after dark.
A person within `carry` (250 m) of bodies whose levels add to `threshold` (0.5) or more draws waves on top of the biome's
rows: one every `waveEvery` / level seconds (240 / level, between `minEvery` 30 and `maxEvery` 300; sooner as it gets
louder), of `waveSize` x level zombies (2 a level, at most `maxWave` 120), shared among the people there. A wave takes
its spot as any rising (past held ground, out of sight), goes into the crowd where the crowd covers it and rises as
wild individuals elsewhere. From `surgeAt` (3) the person also counts as making noise (their biome row's noise surge),
so a lone genset is a trickle (2 every 4 minutes), a drill rig brings 8 a minute and the row's surge, a full line at
night much more. Nothing running: nothing comes.

Shown: a running machine's look line ends `noise N (quiet|loud|...)`, and the Planner Console has a Noise bar under its
settings line (the machines running within `carry` of its desk, eased the same way, with the wave it brings). This and
held ground together answer terrain brief O (wild zombies wrecked a parked rig in a minute).

### By biome (Sean, 2026-12-02)

Zombies belong to the ground they rise from (design page https://claude.ai/artifact/AgcauAHsMFBX4X9DbFdnpj). On a
planetoid with `biomes` rows (`WildsGround.cs` holds the rules; the game and the threat picture read the same answer):

- **Round a person** the count and the cadence blend the rows by the biomes' shares where they stand
  (`PlanetBiomes.Weights` with the fields), so a person in a glade draws none and one on a swamp's edge draws most.
- **At a spot** (each of the four tries a rising takes), read by direction before any ray: quiet ground raises nothing;
  else a biome is picked by its share there, a row with 0 raises nothing, and the row's count against the person's is the
  chance it rises, so the jungle side of a savanna edge fills and the grass side stays thin. The zombie's type is picked
  from that row's cast by weight, its gait by the row's runners unless the type has its own, its health scaled by the
  row's danger; a pack type (skitterer) brings its pack up round it.
- **Quiet ground**, all read at the spot (`WildQuiet`): a safe circle, slope past `slope`, water (`Planetoid.IsWater`),
  a high flat top (`Planetoid.OnHighTop`: inside a tepui's wall, a karst tower's top), the noise mask (its cut found
  from 4,096 even samples of the sphere once), a biome row of 0, and (thread E) a cleared nest's ground.
- **Casts.** Every zombie type has a place (Sean, 2026-12-02); a key with no type yet (mire, stalker, dropper,
  barkback, hollow, sporer: thread C) rises as the walker with one `[wilds]` log line per row, and so do pouncers and
  climbers on a round world until their leaps and climbs work along the local up (`WildLeapsOnCurved`, thread B). A type
  with an alive cap (the juggernaut) rises as the walker once its cap is out.
- **Surge** (Sean, 2026-12-02: "large quantities of zombies when the situation demands it"): a row's
  `"surge": {"zombies": N, "seconds": S, "on": "noise" | "night" | "alarm" | [...]}`. When the row with the most share
  where a person stands has one and its trigger is on (their shot at a zombie or blast in the last 3 s; the sun 6 degrees
  under their horizon; a nest's alarm, thread E), their count is N for S seconds and risings come four times as fast.
  Individuals stop at the server's caps; what a surge wants past them goes to the crowd tier (`WildSurgeOverflow`): at
  most once a second a batch of up to 400 (`WildCrowdBatch`) is queued as a crowd group of the biome's cast on the wild
  ring (a spot as an individual's), until the crowd holds what the surge wants. They carry their types
  (MASS-HORDE.md "Kinds"), promote to individuals as the cap frees, and stay when the surge ends: a horde is there until
  it is killed. The check reports what was wanted and queued (`--cap N` sets a small individual cap to try it).
- **Nests** (below) raise the count in their territory (`WildNestScale`), keep a destroyed one's ground quiet for good
  (`WildCleared`), turn the risings to their side (`WildNestToward`) and raise an alarm (`WildAlarm`).

Tangle's rows (TangleWorld.cs `Wilds()`): swamp 14 every 2 s (mire, walker, bloater, grabber; night surge 60),
lowland jungle 9 every 3 s (walker, stalker, dropper, pouncer, a few brutes, a very rare juggernaut; noise surge 48),
highland jungle 7 every 3.5 s, danger 1.3 (walker, barkback, dropper, brute, rare juggernaut), karst 5 (climber, walker,
armoured), cloud forest 3 every 6 s (hollow, walker), savanna 4 every 5 s, 80% runners (skitterer packs, walker,
pouncer; noise surge 40), flowering slope 2 every 8 s (sporer, walker), paddies 8 (mire, walker, grabber), maize 10
(walker, armoured; night surge 30), plantations and palms 3 to 6, glades 0; a third of every biome quiet by the mask and
nothing within 300 m of the landing at the pole.

## Zombies on a round world

- **Their frame** (`Source/Game/Horde/HordeFrame.cs`). On a planetoid "along the ground", "height", a yaw and a ring
  offset round a target are taken in the tangent frame at the zombie the tick is thinking for; on flat maps every sum is
  exactly the old (x, z) one. The zombie's yaw is the local one the movers read (as a player's), its swipe reach is
  measured across and along the local up, its hit box is tested with the ray turned into its upright frame
  (`GravityFrames.RayToLocal`), and it is drawn standing on the curve (`ZombieAnim.Stand`).
- **The neighbour grid** (`HordeGrid`) hashes 3D cells on a round world (4,096 buckets) and measures across up.
- **Steering** (`Source/Game/Horde/CurvedFlow.cs`). A planetoid has no nav graph, so round each hunted person (up to 8,
  within 160 m of a zombie) a field 64 x 64 cells of 1.5 m (96 m) is laid on the tangent plane and dropped onto the
  ground: cells blocked by trunks and monolith blocks (a body's clearance round them, the cell under each trunk always),
  steps refused past about 47 degrees, climbs costed, then a Dijkstra from the person's cell. A zombie on a field walks to
  the cell two steps down, or straight at its goal when the straight line is about as short; off every field, straight.
  The ground and blocks are laid 768 cells a tick into a second field and swapped in when solved; the distances are
  solved again at most every 12 ticks as the person changes cell, and a new field is laid when they walk 24 m from its
  middle. No allocation after the first fields, nothing on the wire.
- Zombie bodies block people here as in Zombies mode (`Game/ZombieBlock.cs`, Karl 2026-11-30), as upright cylinders along
  the planet's local up: a person is pushed out of a zombie and a walking zombie held off a standing person.
- **Leaps and climbs** (Source/Game/ZombieTypes.cs, thread B 2026-12-02) go by the zombie's own frame: a pouncer's arc
  (stalker, dropper) rises along the local up against the planet's own pull, a wall climber probes its wall's height
  along that up and climbs it there (`ClimbTopY` is the height over where it started), and a brute's knock, a grabber's
  hold and a burst's reach are measured the same way. On a planet's ground (outcrops, karst) a wall slopes back with a
  rounded lip: the climber lands on the first ground past the face level enough to stand on (normal within about 37
  degrees of up), and climbs on until there is some, or it would slide back down. A built wall on a planet, and every
  wall on flat maps, is landed on just over its top as before. `GameSandboxWilds.WildLeapsOnCurved` is true, so a cast's
  pouncers and climbers rise as themselves on Tangle. A ragdoll's shove, gib reach and blast lift go along the local up too
  (its fall already did).
- **Water** (Source/Game/ZombiesWater.cs, Sean 2026-12-02: wade shallows, stop at deep water). A planetoid's water is
  ground at the water's flat top, so `Planetoid.WaterDepth` (PlanetoidWater.cs) says how deep it is over its bed there
  (seas, lakes, rivers; -1 dry). In water a zombie's pace falls with the depth (`CurvedFlow.WadeMult`: 45% at 1.2 m);
  the fields block cells deeper than `CurvedFlow.DeepWater` (1.2 m) and cost shallows by that pace, so the way round or
  a ford is taken; a zombie in water or a stride from it checks the ground ahead the way it is sent and the way it faces
  (further at a run) and stands at the edge rather than step onto deep water; one that ends up on deep water (pushed,
  scattered, slid down a steep bank, risen there) walks for the nearest shallows (rings 2 to 64 m out, once a second)
  and on. Read every 15 ticks on dry ground, every other tick in or by water, the way ahead every 3 or 4; a field asks only the seas and rivers that can
  reach it (`Planetoid.WaterNear`).
- Not done: the stuck watch's later stages (re-path, nudge) need a nav graph. At 30, 60 a few zombies stand stuck 10 m
  from the host, 4 m below it, on a slope too steep to climb (main the same before thread B; the field's way round is
  missed). A zombie wading isn't drawn sunk into the water (it walks on the water's top).

## Biome types

Six types for the Tangle's biomes (2026-12-02; design https://claude.ai/artifact/AgcauAHsMFBX4X9DbFdnpj), appended to
`Parts/Tables/ZombiesRules.json` "types" and `ZombieTypeDef.Defaults` after the juggernaut (a type's index is a wire
value: never reorder or renumber), which makes 15 types. `ZombieTypeDef.MaxTypes` is 64 since protocol 547 (Sean, 2026-12-02: every variety usable): a typed zombie's type is a byte of its own in Msg.ZEnts, where it was 4 bits (16 types). Each is an
existing special retuned; every one has Zombies weight 0, so only the wilds' biome casts (by key) raise them.

| Key | Biome | From | What it is |
| --- | --- | --- | --- |
| mire | coastal swamp, paddies | grabber | slow, twice a walker's health, holds you 4 s; reeds |
| stalker | lowland jungle | pouncer | leaf green, leaps from 6 m, comes in twos (`pack` 1); vines |
| dropper | jungle crowns, palms | pouncer | the tree zombie: frail, a longer leap (8 m); vines |
| barkback | highland jungle | armoured | bark plates (250 each) take shots first, shrugs off staggers; bark |
| hollow | cloud forest | skitterer | pale, sprints, nearly silent (`voiceGain` 0.25); moss |
| sporer | flowering slope | bloater | pink caps, bursts within 2 m (45) when it dies or lands a swipe; fungus |

A type's `dress` (none, moss, bark, reeds, fungus, vines) is a few boxes over the body in its upper-body, head and
forearm frames (`Source/Render/ZombieDress.cs`), drawn only at the body's detail range and kept on the ragdoll (the
upper-body pieces); none shares a face plane with a body box. A bark-dressed type's armour plates are drawn in bark,
not steel. Gibs and ragdolls keep the type's colours. The dropper, the barkback and the mire lie in wait when the wilds
raise them ("Ambushes" below).

## Ambushes

Brief D of the Tangle wilds (Sean, 2026-12-02; `Source/Game/ZombiesAmbush.cs`). A type's `lurk` in
`Parts/Tables/ZombiesRules.json` (none, snag, prone, under, perch) and its `wakeRange` (m) say how it waits when the wilds
raise it; a wilds row's `crawlers` (0 to 1) is the share of its walkers that lie flat in the crop instead of rising.

| Lurk | Who | Where it waits | Wakes |
| --- | --- | --- | --- |
| snag | barkback (wake 12 m) | where it rose, standing stiff, arms up like dead branches, head hung | lurches straight off |
| prone | a row's crawlers: maize 0.6, rice 0.4 (walkers, wake 10 m) | flat in the crop where it rose | climbs up out of the crop (the rising) |
| under | mire (wake 7 m) | the nearest shallows (0.4 m to the deep line, `CurvedFlow.DeepWater`) within 16 m, just under the top | climbs up out of the water |
| perch | dropper (6 m across the ground) | up the nearest trunk within 14 m at least 7.5 m tall, 6 to 12 m up, clinging and facing it | drops: a leap down that lands on the person (the pounce's air state, its speed set to land there), then a swipe where it lands |

A lurker costs no AI and no steering: it is out of the horde controller (`Zombie.HordeActive`), its think is skipped, it
is never moved, no field is laid for it, the crowd never demotes it, and it looks for the nearest person four times a
second. It wakes when a person comes within its wake range, when it is hurt (a shot, a plate off, a blast's stagger),
or when a person within twice its range fires. With no place for it (no trunk, no shallows, a flat map for those two; a mire or a dropper moved into a safe circle or within half the near ring of a person)
it rises and hunts like the special it comes from. It holds nobody off (a snag does, as a trunk would), is silent until
it wakes (one growl then), a mire's and a crawler's hit box is the prone box (a mire's from the water's top, where it lies just under). Clients see
the lurk in the type state byte's bits 3-5 (protocol 552; a walker lying in wait sends its type bytes too) and draw the
waiting pose (`ZAnimMode.Lurk`).

Try it: `--zombie-planet-check --ambush` (SelfTestZombieAmbush.cs, to `zombieplanet.log`) lays each kind with the host 40 m
off for 4 s (it must not move or wake), then stands the host near it (it must wake within a second and reach the host;
the dropper must drop once from at least 5 m), hurts a snag 60 m off (it must wake at once and come), and reports the
zombie tick with 100 snags round the host against 100 hunting barkbacks. On the cloud box (2026-12-02): every kind woke
in 0.03 s; the dropper fell 10 m and reached the host in 1.5 s; 100 snags 0.05 ms a tick against 4.3 ms hunting.
`--wilds-check` reports what lay in wait by kind and how many woke. A window: `--do "look 90 0; zlurk snag,prone 4 hold"`
lays them ahead of the host (`hold`: they never look for anyone, so they can be seen up close; `zlurk perch 3 hold` for a
dropper up a trunk).

See them: `--window-shot OUT.png --do "ztype mire,stalker,dropper,barkback,hollow,sporer 9; wait 110"` (host: one of
each rising in a row 9 m ahead, facing the eye).

## Nests

Thread E (Sean, 2026-12-02: "sources by biome: mostly structures you destroy, rarely a matriarch you kill"; cleared nests
stay cleared; nests feed endless hordes until destroyed). `Source/Game/GameSandboxNests.cs`, the scatter in
`WildNestSites.cs`, the structures in `Source/PartKit/Generators/NestParts.cs` (`--gen-parts nest_parts`).

- **Where.** `wilds.nests` (`WildNests`, MapSandbox.cs) scatters sites by its `seed` over a jittered Fibonacci lattice
  (one candidate per lattice cell, a step of 1.15 x `spacing`): kept where a seeded roll passes `chance`, the ground is
  land a zombie stands on (not water, not past the wilds' `slope`, not a high flat top), its strongest biome names a kind
  in `biomes`, it is at least `spacing` from every kept site, `clear` from every safe circle's centre (the landing) and
  outside every `keep` circle (`[{"lat", "lon", "radius"}]`: no nest there, but zombies still rise). Nests in `placed`
  (`[{"lat", "lon", "kind"}]`: Tangle's start district's hive on its rich copper) are laid first, where they are put, as
  structures with ids from `WildNestSites.PlacedIds` (20,000) on, and the scatter keeps its spacing from them. A
  site is a `matriarch` instead of a structure by its `share`. The scatter is a function of the map, laid on a worker at
  the first tick (Tangle: 458 nests in about 20 ms), so a site's id is its place in the lattice and only what changed is
  saved: the world file's NEST section (cleared, or hurt and its health), read on a load and on landing on a planetoid.
- **Territory** (`territory` m round the site). The count round a person inside is times the kind's `base` at once,
  climbing to times its `scale` over `climb` seconds inside (it cools at half that rate when nobody is in). Risings come
  from the nest's side (within about 65 degrees of the bearing to it), and the noise mask's quiet stretches don't hold
  there. Behind the individuals the crowd tier is topped up towards the kind's `horde` times the climb (all of it in an
  alarm), a batch of up to 200 every 3 s, on the ground between the person and the nest (220 m from them at most, so the
  crowd's window holds it), as the biome's cast: endless, refilled as they die, until the nest is destroyed. Kills change
  nothing.
- **The structure** (a nest part: Termite Spire, Hive Tree, Drowned Pit, Burrow, Spore Tower; group Nests, unlisted, never
  an item) is stood on its site, anchored and sunk 0.5 m, while a person is within `show` (650 m) and taken away past
  `hide` (850 m), its health kept. It is a construct, so every weapon that hurts a construct hurts it (its armour is the
  kind's: the burrow's 80 turns rounds, a blast brings it down). At no health it stays as a dead husk ("onBreak":
  "disable") until people leave; taken apart, it is gone; either way the nest is cleared. A nest's body is never written
  into a world save (`Construct.WildNest`): its nest stands it again.
- **The matriarch** (`matriarch.type`, the juggernaut, health times `danger`) rises on her site within `show` and goes
  past `hide`, her health kept; she is never sent away by the wilds or demoted into the crowd. Killing her clears it.
- **Alarm.** Hurting a nest (or her), or a person within 40 m of it, raises its alarm for the kind's `alarm` seconds: its
  climb counts as full, its horde is fed in full and a row's surge with `"on": "alarm"` fires round people in its
  territory.
- **Cleared** for good: its territory raises nothing (`WildQuiet.Cleared`), and the people near are told. Clients see a
  structure as any construct (its health on the look line, the husk when it dies) and the matriarch as any zombie.
- Cost: once a second over the sites (a dot per person each), the ground found with the scatter; 0.1 ms the worst sweep
  warm on the cloud box, a structure's stand 0.3 ms.

Tangle's (TangleWorld.cs): spacing 1.5 km, none within 1.5 km of the landing, territory 320 m, chance 0.6, 8% matriarchs
(danger 4); termite spires on the savanna (base 1.5, scale 3, climb 150 s, horde 700), hive trees in the lowland and highland
jungle, palms and bananas (3, 180 s, 600), drowned pits in the swamps and paddies (3.5, 200 s, 800), burrows in the karst
(2.5, 240 s, 400), spore towers in the cloud forest and on the flowering slopes (3, 240 s, 300). Every surge row also
fires on a nest's alarm. Not done: the dressing round a nest (bones, trampled ground), the measured nest fight on the
Windows PC and the caps set from it; the matriarch doesn't keep to her nest; the "gorge walls" burrow site (no gorge-wall
biome); flooded pits (PR #1091) as water to the crowd (below).

### Signs and loot

Thread F (`Source/Game/GameSandboxNestSigns.cs`, the marks `Source/UI/UiCommandNests.cs`). What warns a player, nearest first:

- **The crowd's roar.** A nest's horde lives in the crowd tier; its roar (MASS-HORDE.md "Audio") now plays in the Sandbox
  too, on a round world in the crowd window's frame, so the mass behind the trees is heard up to 160 m off.
- **The nest's call.** On every PC, every half second the nest structures among the bodies are found (a body of one part of
  group Nests); the nearest live one within 480 m gives a deep growl every 4 to 8 s (`Audio.NestCall`, the zombie voices row,
  heard to 480 m), so a structure is heard well before its territory (320 m) begins.
- **Notices** (server, to the person): once when they come within the territory and 150 m of a live nest ("The dead are
  thick ahead: a hive tree nest lies 430 m north-east", or "You are in the ground of ..." when inside), told again after they
  have gone past `hide`; and once an alarm, to those in the territory, "The horde of a hive tree is roused".
- **The command view** (Home) marks the nests this PC has seen on this map (up to 64, `Game.NestsSeen`): a red diamond where
  a live structure stood when last in sight, a grey one where it was destroyed, named under 8 km up the screen; the far side
  of the world is hidden. Nothing is sent for them: a client knows what reached it as a body.
- **Loot.** A cleared nest spills a loot table's haul (Constructs/Loot.json `nest`, or `matriarch` for one; at most 10 pieces)
  as loose parts round its site, 6 m out and on, on the ground as it is now: the scrap the dead dragged in.

**Dug ground.** A structure or a matriarch stands on the ground as it is when it stands (`NestGround`: from over any fill down
to the highest ground, so a cave under it is no floor), not at the scatter's height, and a stood structure whose ground has
moved more than half a metre (a pit dug under it, ground filled over it) is taken away and stood again at once, its health
kept. The crowd's own deep-water walls (`Planetoid.CrowdDeepWater`, CrowdWindow.cs, and `CurvedFlow`'s laid fields) read
flooded pits as `WaterDepth` does (`PlanetEdits.DugWater`, PR #1099), and a window or a field laid before a pit flooded or
drained is laid again at the same spot when the flood under it changes (`FloodHashWithin`; TERRAIN-DIGGING.md "Water in dug
ground") (individual zombies read `WaterDepth` live and need nothing).

## Earthworks (terrain brief J, 2026-12-03)

Dug ground is ground to the zombies, and a ditch, a bank or a pit round a base holds them by how each type moves
(`Source/Game/GameZombieEarthworks.cs`, `Source/Game/Horde/CurvedFlow.cs`, `Source/Game/Horde/DugNotes.cs`). Server
only; nothing new on the wire, no protocol change.

- **Notes of what was dug.** Every op that changes the ground (`Game.Dig` on the server, a `Msg.TerrainDig` op on a
  client; a pit block isn't one) notes its middle and reach in `Game.DugNotes`, a ring of the last 1,024. What the zombies
  laid over the ground asks it what changed near it since it last looked: the individuals' fields every few ticks
  (`CurvedFlow.PatchDug`: each cell under a note probed again, 384 cells a tick for all fields, then solved again), the
  crowd window each tick (`HordeCrowd.PatchWindow`: its height points, flow cells and their open neighbours, 1,500 cells a
  tick). Only a field or a window left more than 1,024 notes behind is laid again whole (a slumping dirt wall makes a
  note for each move, so re-laying on every note cost 17 ms ticks).
- **Faces.** The joined skin draws a sheer dug side as a ramp under a metre across, and a field cell's middle can fall
  half way down it: two half steps in a row would take a walker down (or up) a wall no single step allows. A cell on or
  beside dug ground whose ground steps more than 2 m within it (four more probes, 0.68 m either side of its middle)
  takes the top or the foot of the face, whichever its middle is nearer (`CurvedFlow.FaceSide`), so every way over the
  face meets all of it in one step. Ground nobody dug is laid as before.
- **Rules by type** (`Game.ZMoveOf`; each way has its own distances on the field, solved when a zombie of that way first
  steers on it). A step past what a way can take costs 1,000 more (a barrier), so a zombie goes to the nearest edge on the
  way to its prey and stands there (`FlowStep.Hold`), facing it.
  - A **walker** (every type that neither climbs nor leaps, and a crawler) walks up a step no steeper than 47 degrees and
    down one no deeper than 2 m. One that falls or is pushed into a pit stays there, pressed against the side nearest its
    prey.
  - A **wall climber** goes up or down a face as high as 14 m (`CurvedFlow.ClimbReach`), costed hand over hand; its field
    tells it to climb (`Zombie.FieldClimbUntil`) and its own climb (ZombieTypes.cs) finds the top.
  - A **pouncer** leaps a trench up to 3 cells (4.5 m) across to ground within 1 m as high on the far side, with ground at
    least 1 m lower between (`CurvedFlow.LeapOk`, `Game.TryLeapGap`: its pounce's arc, landing on the far lip). A pit
    deeper than its drop holds it as it holds a walker.
  - A barrier nobody dug (a natural ledge or drop) is as before: the zombie walks straight at its prey and the stuck
    watch side-steps it; it stands at an edge only where the cells are on or beside dug ground. A cell blocked by a trunk
    or a rock stays blocked when the ground round it is dug, and a pouncer leaps only a dip, never a trunk.
  - A zombie whose next step is a plain walk and whose way is about the straight line walks straight at its prey as
    before, but never when the next step is an edge, a climb or a leap, nor when its way crosses an edge.
- **Standing at an edge is cheap.** A zombie holding still at an edge skips the mover 7 ticks in 8 (`HoldMoveEvery`):
  it only turns to face; the eighth tick it is stepped as usual, so ground dug from under it is felt. The mover on dug
  ground costs about twice what it does on ground as built, and a horde waits at a ditch in hundreds.
- **Fills bury.** A fill (or a grade, a clean) that would put ground on a live zombie (`ZBuryBefore`, by its body from feet
  to head) lifts it onto the new ground when it is buried less than 1.2 m (`Game.BuryLift`), and kills it when deeper
  (no kill, no points; on a flat map, where the ground's top over a tunnel can't tell a roof from a fill, deeper is left
  alone).
- **The crowd.** The crowd window reads the patched heights: a step too steep for the crowd is a wall between flow cells,
  and the mass's step from cell to cell checks every flow cell between (`HordeCrowd.MassStepOpen`), so a ditch or a bank's
  face narrower than a mass cell holds the mass too.
- **Dirt slumps.** A ditch's sides in its top 3 m are dirt and slump to 40 degrees (TERRAIN-DIGGING.md "Slumping"); a
  narrow dirt trench slumps into a wider, shallower one a walker walks down, and a deep one keeps its stone face below. A
  walker can so end up down a slumped ditch's dirt slope and in it, still outside the ring.
- **Not done.** On flat maps the zombies steer by the nav graph, which a dig doesn't change (`NavGraph.BuiltOnDugGround`
  drops a graph laid on dug ground); a construct isn't a wall to the fields. A joined client has not been tried (nothing
  of this is on the wire). The tick on Sean's PC with a horde at a ditch is not measured yet.

## Trying it

`--wilds-check [--map Tangle] [--at LAT,LON] [--seconds S] [--cap N]` (SelfTestWildsCheck.cs) stands an immune host at the pole (inside the
landing's safe ring), 700 m off it (87.5, 0) and in Tangle's jungle (30, 60; or one spot named), 60 s each: a shot at the nearest trunk, a body inside it, a
walk into it, then S seconds of the wilds (raised, sent away, reached the host, stood stuck; risings by biome and by
type, spawn tries refused by reason; a shot at three quarters of the run and what a surge wanted past the cap), the
fields (laid, solved, blocked and reachable cells, their cost warm, a relay after the host steps 30 m) and the tick, to
`wildscheck.log`. A host inside a safe circle must see nothing rise. `--base NAME [--base-off M]` stands a blueprint M m (40)
to the host's right first: held ground's structures, those taken, tries moved out and refused as seen, and any wild
zombie that rose on held ground (a problem). On the cloud box (2026-12-05), Zero Day Works II at 30, 60 for 180 s: 164
tries moved out, none rose on held ground; at 87.5, 0 for 120 s zombies still reached the host. At 30, 60 the host is
reached by none and a third stand stuck in 180 s with or without a base (so on main before held ground). The same run
prints the base's machine noise (its running machines, its level, the host's noise, waves due and sent); at 87.5, 0 for
120 s Zero Day Works II's smelters and sawmills (noise 48 at the start, 72 at night) sent 3 waves of 290 zombies. On the cloud box (2026-12-02), 60 s at 30, 60: 25
raised (lowland and highland jungle, a noise surge after the shot), the whole tick 0.66 ms mean; at the pole, nothing.
The 2026-11-30 figures in thick jungle at 5, 100: 13 raised, 11 reached the host, the fields 0.01 ms a tick.

`--wilds-check --nests [--seconds S]` (SelfTestWildsNests.cs) lays the scatter (count by kind, the time, the nearest to
the landing, the closest pair), stands an immune host 200 m from the structure nest nearest the landing for S seconds (90):
the structure stood, the climb, the share of risings from the nest's side, the crowd fed, the tick and the nests' sweep
less the JIT; the signs (people told, calls played); four craters dug under it (it stands again on the pit's floor, how far
lower and its foot over the ground there); then hurts it (the alarm), destroys it (cleared, risings refused on its ground), takes the host away (the husk
goes), stands another warm (its cost), raises and kills a matriarch (cleared), and reads the save's NEST bytes into a new
game (still cleared); the destroyed nest's loot is counted. On the cloud box (2026-12-02): 458 nests laid in 18 ms, 7 of 8 risings from the nest's side, 290 sent
into the crowd, the sweep 0.1 ms, a stand 0.3 ms; the crowd's first window there takes up to a minute to lay.

`--zombie-planet-check [--map Tangle] [--seconds S]` (SelfTestZombiePlanet.cs) raises single zombies with the wilds off,
each scene its own game, to `zombieplanet.log`: a walker ashore with the host out on the crater lake at 40, 60 (it stops
at the edge), one raised on deep water with the host ashore (it walks out), one across the river at 79.85, 30.42 from
the host (it wades: 0.8 m deep), a pouncer at three spots round the world (the leap's height over the local ground) and a
climber at the foot of a 5 m rock face near 40, 60 with the host on top. On the cloud box (2026-12-02): stopped 33 m off
the host, out of deep water in 17.5 s, across the river in 13 s, leaps 0.5-1 m high, up the face in one climb. `--probe
LAT,LON` prints the water round a spot.

`--zombie-planet-check --earthworks [--seconds S]` (SelfTestZombieEarthworks.cs) runs only the earthworks scenes, each
its own game on the flattest ground near 30, 60, the ring ditches dug while the zombie already hunts: a walker and a wall
climber at a ditch 3 m wide and 6 m deep (dirt slumping), a pouncer and a walker at one 3 m wide and 4 m deep (its sides
held: slump off), a walker with a pit dug under it, and a shallow and a deep fill on two walkers. On the cloud box
(2026-12-03, 25 s each): the walker stood at the ditch (it slid down the slumped dirt into it, never inside), the
climber was inside in 7.5 s, the pouncer leapt over in 2.9 s, the second walker held 11.8 m out, the pit held its walker
on the floor, the shallow fill lifted a walker 0.75 m and the deep one killed one.

`--crowd-world-check --crowd 5000 --earthworks [--ditch R] [--mix] [--fill]` (SelfTestCrowdWorld.cs) digs a ring ditch
about 6 m wide and 6 m deep R m (18) round the host after the crowd is in, and a bank inside it, then runs the crowd at it:
nobody may be inside the ring at the end. On the cloud box (2026-12-03): plain, 0 inside, the tick 1.33 ms mean, 13.7 ms
worst (the crowd's flow refresh, as main); with `--mix --fill` (300 individuals awake, 292 of them down in the ditch), 0
inside, 930 stands at the edge, 25 leaps, 113,100 mover steps skipped standing, the tick 11.6 ms mean (main's same run
without a ditch: 8.3-9.3 ms on this 2-core box).

**Tick budget (terrain brief P, 2026-12-03).** The Windows PC found the earthworks crowd at p95 8.4 ms, worst 9.0, and the
tick after the ditch at 33 ms. What changed: the fields lay and patch by ground probes, not cells (a cell on dug ground is five:
`CurvedFlow.DugCellProbes`), and patch a big note a row at a time; a solve does the walk's way at once and the climb's and the
leap's one a tick after (`Field.Pending`), and a field only patched (its target cell unchanged) is solved again at most every
`DirtyResolveTicks` (0.5 s); the crowd window patches a note in 8 m strips; a planet's rock gather asks the world's height sum
once, not once per cube face (it was most of a zombie's ground gather), and shares it with the trunks; dug cells whose faces the
query box misses are passed whole. The check itself had its allocation marks on while it timed ticks: they cost the movers about
a third, so its ticks are now timed with them off and the marks taken over a second after. The tick after the ditch is 50-65 ms
of JIT on its first run (the code that reads dug ground compiled) and about 9 ms of CPU less JIT on the 2-core box. On the 2-core
box (2026-12-03, `--mix --fill`): plain 5.8 ms mean, p95 7.5; with the ditch 10-11 ms mean, p95 13-15 (before: 15 and 20). A
move on dug ground still costs about twice one on plain ground (five times the contact shapes). Left over: 450 B a tick from
the pit blocks' upkeep (`PitBlocks.Upkeep` writing the blobs of a slumping ditch's blocks), and now and then one zombie in the
ring at the end (a stalker or a dropper; seen before these changes too).

`--check-planetoid FILE --png OUT.png [--zoom LAT,LON,KM]` also writes `OUT-threat.png` (and a threat picture per zoom)
for a map with wilds: grey quiet ground (blue grey water), yellow to red the count round a person standing there.

A window: `--window-shot OUT.png --map Tangle --spawn-at 15802,1405,-2786 --do "wait 60; feetup 0.3; wait 1800; look 0 -5;
shot a"` (`--spawn-at` on a planetoid stands the player on the ground under that point; `feetup` takes noclip off, and a
noclip player isn't hunted).
