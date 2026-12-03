# Gathering and salvage

Covers salvage and the inventory, the salvage haul, gathering, scoops. Part of the construct guide: index in ../CONSTRUCTS.md.

## Salvage and the inventory (milestone 3)

Decision 7, the loot loop: what you salvage is what survives, so disabling an enemy by shooting its cheap exposed parts
leaves more to take. Board item dev-sandbox-m3, part 2 of 4 (the developer approved it 2026-10-29).

- **The inventory.** Every player has one on the server (`SandboxInventory`, Source/Constructs/ConstructInventory.cs):
  a count of each part kind (by part id, up to 9,999 each), the **materials** they carry (loads taken from bins; up to 9,999 each; scrap is gone, see [Salvage haul](#salvage-haul-decision-31))
  (resources come later; always empty now, but the wire carries them). Each player's client hears its own whole
  inventory when it changes (protocol 81), so the HUD and the inventory window show it; nobody else's is sent. It resets
  with the match like the constructs (nothing is saved yet). It survives death; a leaving player's empties (their id may
  be someone else's next). The read API: `Game.SandboxInventory(playerId)` (counts in `Parts[partId]` or `Count(id)`,
  `Materials`, `TotalMaterials`, `TotalParts`, `Kinds`, `Infinite`, and `Version`, which goes up on every change so a window can
  rebuild its text only then). On a client only the local player's is known.
- **Owners.** A construct a player starts (sets its first part down, or spawns from the parts menu) is **theirs**, and
  what is built onto it stays theirs; the map's constructs are nobody's. A piece that falls away keeps its owner. A
  leaving player's constructs become nobody's.
- **Salvage.** With the tool the part needs (the attach tool) out, hold aim on a part: the same timed removal as taking
  a part off (60% of its fitting time), but it goes **into the inventory**, not the hand. Anyone may salvage a **wreck**
  (a piece cut off, or a broken-off part), a **loose part**, a construct **nobody owns**, or someone else's construct
  once it is **disabled** (any part of it wrecked: broken off or stopped working; `Construct.Damaged`). Someone else's
  working construct is refused: "that construct is someone else's: disable it first (shoot a part off)". Nobody may take
  parts off while someone drives it. The look line says "hold aim to salvage it" (or "to take it off as a wrecked part", or "someone else's:
  disable it to salvage").
- **Wrecked parts (not scrap).** A part that was destroyed (a wrecked part: broken off as debris, or stopped working in
  place) is **not** salvaged on site any more (decision 31, [Salvage haul](#salvage-haul-decision-31)): taking it off leaves
  a physical wrecked part, and a lone wrecked part can't be salvaged again.
- **Your own constructs.** With infinite parts on (Construct Yard), taking a part off your own construct puts it in your
  hand as before. With them off, it goes back into the inventory.
- **Building from the inventory** (the map's `"infiniteParts": false`). The rack hands out the next of its kinds that
  your inventory holds, and the parts menu only a part you hold ("no Piston in your inventory (salvage one)"); either
  takes one out of the inventory into your hands (what you held goes back first). Fitting or setting it down uses it,
  and the next of the same kind comes out into your hand at once, so a row of them needs no trips back. Dropping (T)
  sets the part down as a loose part (picked up again with F); dying puts a held part back into the inventory. With
  infinite parts on the rack and the menu stay endless and nothing is counted.
- **The HUD** while holding a part shows its count ("Wheel: ... 3 more in your inventory", "the last one in your
  inventory", or "Inventory: 3 (parts are endless here)"), and a line with the totals ("Inventory: 7 parts (4 kinds), 25
  material") whenever the inventory holds anything.
- **Debris expiry.** A **wreck** (a piece cut off, or a broken-off part) is cleared away once nobody has been within
  `debrisNear` metres of it (12 by default; or its own size) and nobody has been taking a part off it for `debrisSeconds`
  (180 by default; 0: never), checked every half second. Constructs players build and loose parts they set down never
  expire. The cap on bodies (64 in all) still stops new debris appearing when the world is full.

Choices made (the developer may change them): salvage always goes into the inventory, even with infinite parts on (so
the loot loop and the counts work on the yard); a construct counts as **disabled** as soon as any of its parts is
wrecked (there is no repair yet, so it stays salvageable); after a fit the next of the same kind comes into the hand
automatically; the debris defaults (3 minutes, 12 m); inventories survive death but not leaving or a new match; the
scrap rates by material.

## Salvage haul (decision 31)

Board item dev-sandbox-salvage-haul-sh01, the developer's decision 31 (2026-10-31). It replaces the on-site scrap above and is the
first piece of decision 14's refining chain.

- **No on-site scrap.** There is no scrap count on the player, no "salvage for N scrap", no Scrap Bin. Taking a wrecked
  part off a construct (the attach tool, the same timed edit) leaves a **wrecked part**: a single-part body that is
  darkened, damaged and carries the part's mass and material. It is a body whatever its size (a lamp or an engine); the
  physics gun, a hoist, a cargo volume or a vehicle carry it. It **can't be fitted** to anything (a wrecked part has no
  sockets to build on) and a lone wrecked part can't be salvaged again ("a wrecked part already: haul it to a Recycler").
  Debris that broke off is the same thing. Wrecked parts clear away like other debris. An **intact** part taken off is
  still a usable part (decision 7); the contested-construct rule for enemy wrecks is unchanged.
- **The Recycler** (`Constructs/Parts/Storage/Recycler.json`, attach tool, 220 kg: physics-only like any attach tool part): a steel
  hopper with a bin for its output. Leave a wrecked part in its **intake** (the box in `storage.recycler`) once nothing
  holds it (the physics gun has let go; it is not riding in a cargo volume) and it is taken in, one at a time, ten times a
  second. Intact parts and bodies with more than one part are never taken in. It processes for
  `baseSeconds + mass * secondsPerKg` (2 s + 0.04 s a kg, at most 15), then the material arrives in its bin; the part's
  **class** (its role's entry in the table's `roles`, else its `material`) and mass give the units. If its bin holds another
  material, or has no room, the part stays in the intake until it does. A **chute** (routed link) from the Recycler to a
  Materials Bin carries the output on (the Recycling Station blueprint does this). Its block version, the **Scrap Breaker** (a
  Breaker Core with Shredder Blocks: a mouth the size of its bed, faster and a bigger bin by its squares), is in production.md
  "The Scrap Breaker".
- **Power.** In survival (infinite parts off) it needs the electrical system: a working battery whose links reach it with
  charge in it ("without power nothing happens"), and draws its `power` (600 W) only while it works. In **creative**
  (infinite parts on) it works instantly and needs no power.
- **The table** (`Constructs/Recycling.json`, format `call-of-slop-recycling/1`; `RecyclingTable`): `materials` are the bulk
  materials in id order (the wire id is 1-based: metal, wood, rubber, circuits, stone, glass, cloth, sand, the ores, dirt, then the refined copper, gold and planks), with their
  `colours` (the bin's fill); `classes` map a class to what it `gives` and `perKg`; `roles` map a part role to a class (logic,
  battery and alternator parts are electronics: circuits); the timing keys. Steel and armour give metal (0.5 and 0.6 a kg:
  a 120 kg engine, 60), wood wood, rubber rubber, concrete stone, electronics circuits (1 a kg), at least 1 a part. A bad
  file is refused with the reason and the built-in defaults are used. Material names are the later assembling step's inputs.
- **Bins hold one material at a time** (a bucket's and a cutter's bin a mix; loose ground and ore by volume: [Weight and mixed loads](#weight-and-mixed-loads)). The **Materials Bin** (the old Scrap Bin, 600 units) takes any one; the first deposit
  sets it and it frees when empty (`CStore.Material`). A chute only moves like to like. F tips in the materials you carry, or
  takes a load of 100 into your carried materials (`SandboxInventory.Materials`, up to 9,999 each).
- **A load has weight.** What a bin holds counts in its construct's mass, centre of mass and inertia, at the fill's own place
  and on the segment the bin rides on, for every part with `storage.bulk`. `kgPerUnit` in the table gives each material's
  weight and `defaultKgPerUnit` any other's (metal 2, wood 1, rubber 1.5, circuits 1, stone 3, glass 2.5, cloth 0.5, sand 2,
  iron ore 4): 600 metal is 1,200 kg, and a full buggy leans to its bin and drives a third of the way in the same time. A
  weight outside 0.01 to 100, or one for an unknown material, refuses the file with the reason. See "Bin loads" below.
- **Spilling.** A broken bin spills up to six **Material Bundles**: wrecked parts of 100 units whose Setting is the material
  (`"yield"` in the part file); feed them to a Recycler to get the material back.
- **Old scrap.** Scrap counts from older inventories load as metal (one for one) in up to three Materials Bins set down
  beside the player, the rest carried (`ConstructLegacyScrap.Import`, `Game.SandboxImportLegacyScrap`). Nothing saves
  the Sandbox inventory yet, so there is no live caller; the function is what a world or inventory load calls.
- **Network (protocol 106).** The inventory message drops its scrap; a store (`CBody` Store) ends with its material (u8)
  and a flags byte (u8: 1 busy, 2 held off by its Run wire, protocol 111; 4 a machine's input follows, protocol 114). The wrecked part and its darkening are the existing `CBody` (Broken flag). The job itself (ticks
  left, units) is server-only.
- **Performance.** The Recycler step looks only at constructs with a Recycler (`Construct.HasRecycler`), counts a job's ticks
  and scans the intakes at 10 Hz; nothing allocates except the log line when a part goes in or comes out.

Code: `Source/Constructs/ConstructRecycler.cs` (the step), `ConstructRecycling.cs` (the table), `ConstructLegacyScrap.cs`,
`ConstructGive.DropWreck`, `ConstructStorage.cs` (materials in bins). **Self-test**: "Salvage haul" and "Salvage haul network"
(`Source/App/SelfTestSalvageHaul.cs`).

Choices made (the developer may change them): a wrecked part is a body at every size (the hands and backpack hold parts by
id, not wrecked state, so small wrecks are not hand-carried yet: use the physics gun or a cargo volume); the Recycler takes
a wreck from the physics gun only once let go; one part at a time; the intake is the hopper and the bin's inside; creative is
instant and unpowered; the rates above; bins take one material at a time.

## Gathering (decision 14)

The first step of the resource chain: raw material comes out of the world on its own, and it comes grouped by type (the
developer, 2026-11-02: plentiful, but a forest has a lot of trees and an iron vein is quite large).

- **On a planetoid** the field lies on the six faces of the cube round the world, underground kinds only, and a map's
  `"mix"` makes a kind commoner or rarer there (docs/planets/WORLDS.md "Ore"; `ResourceSphere.cs`). Code that asks the
  field passes a world point (`KindAt(Vector3, ...)`, `TappableAt`, `Tap`, `NearestUnderground`); the (x, z) calls answer
  nothing on a round world.
- **The field** (`Constructs/Resources.json`, format `call-of-slop-resources/1`; `ResourceTable`, `ResourceField`,
  `Map.Resources`). Each kind scatters large deposits, one `chance` per `cell` metres square: `forest` (wood, 60 a tree),
  `iron vein` (a long dipping bed), `copper vein` (a round bowl), the rarer `gold vein`, `stone seam`, `sand bed`, `helium pocket` and the deep `levite seam`. Each underground deposit is an ore body under the ground ([Ore bodies](#ore-bodies)). Deposits are generated from the map's name, so
  every peer holds the same field and no map file changes. A world smaller than `minWorldHalf` (150 m) generates none, so
  the Construct Yard stays bare.
- **A map's say** (`"sandbox": {"resources": {...}}`, `SandboxResources`): `"generate": false` turns generation off, `"seed"`
  picks another layout, and `"deposits": [{"kind", "x", "z", "radius", "aspect", "yaw"}]` adds its own (`aspect` and `yaw`
  are optional). An unknown kind refuses the map.
- **Ore bodies** (Sean, 2026-12-01: ore by volume, each kind its own shape; ore extraction design, part A; `ResourceBodies.cs`).
  Each underground deposit keeps its plan (the ellipse, its seed, its outcrops) and has a body under a cover, drawn from its
  seed and its kind's `"body"` in `Resources.json`, which replaced `"units"`: a `family`, and ranges for `cover` (metres of
  ground over the ore), `thickness`, `dip`, `grade` and, for veins and pipes, `depth` (and `branches` for veins). Ground cut
  inside a body gives ore at grade x 100 units a cubic metre (`ResourceField.UnitsPerGrade`: iron at 0.6 gives 60); ground
  over and round it gives the ground's own material at Digging.json's 100 a cubic metre (brief C, 2026-12-02; it was 10). A deposit holds what its body's
  volume holds (`Total`, summed over its plan when the field is made; a planetoid's bigger plans hold more, so `"planet"`
  has no `units` now). The families are tendencies, not rules: their ranges overlap.
  - `bed` (iron): a bed `thickness` thick dipping across the deposit, `cover` under the ground on its up-dip edge, at most
    60 m deeper on the other; it thins to nothing at the plan's edge (a lens). Its outcrop streak runs along the up-dip edge.
  - `bowl` (copper): a round body under `cover`, `thickness` deep at its middle, richest in its core (half as rich again);
    its outcrop is a round stained patch with veinlets running out.
  - `veins` (gold): 2 to 5 veins `thickness` wide (0.5 to 3 m), from `cover` down `depth` metres, leaning by their `dip`
    (60 to 85 degrees), a main vein down the long axis and branches off it, with rich shoots along them; outcrops are thin
    pale quartz lines where they meet the surface.
  - `pipe` (levite): an upright pipe `thickness` across at its top, narrowing to 0.6 of that `depth` metres down, under 20 to
    40 m of rock; its outcrop is a low ring of dark rock, no ore showing.
  - `seam` (stone) and `blanket` (sand): level layers near the surface (grade 1: 100 a cubic metre, as cover gives).
  - `dome` (helium, `"drillOnly": true`): gas under an arch of cap rock. Digging finds only the rock; a drill taps it. A few
    pale stones on its rise.
- **Digging into ore** (`ResourceField.OreCut`: a 4 x 4 x 4 sample of the cut's ball under the ground as built). The ground
  drill's scoop (`GameSandboxSculpt.SculptDig`) gives the body's share of the cut as ore and the rest as dirt, stone or sand;
  a scoop part (`ConstructScoops.Bite`) and a cutter keep every kind a bite gives as a mixed load ([Weight and mixed loads](#weight-and-mixed-loads)). Ore cut comes off the deposit's `Left`. What has been dug is the terrain log's
  own record, so nothing is kept per spot for digging: dug ground can't be dug again. The drill kit's Rotary Head draws off the
  deposit's plan, its 3 m spots and its `Left`. A world saved before 2026-12-01 kept its
  deposits' amounts in the old fixed units: they start full (`ResourceFieldState.ByVolume`, a byte at the end of the
  resources section).
- **Dug faces show the ore** (`IOreShade`, set on `TerrainData.OreShade` / `Planetoid.OreShade` when the field is made): a dug
  wall, floor or roof through a body draws in its kind's outcrop colour (`TerrainEdits.OreShadeShare`), so a player sees the
  seam in a bench and can follow it. Gas bodies don't show.
- **Checking them**: `--ore-check [--map NAME] [--kind NAME] [--dig]` prints every kind's deposits and totals, the body of the
  one nearest the spawn in words and as a section, and with `--dig` a ground-drill column dug through it on the real dug
  ground: the ore and the spoil it gave (`OreCheck.cs`; the default map is the Proving Ground, a planetoid works too).
- **Trees** stand on a 6 m lattice inside a forest, 80% of the cells, never on a solid box's footprint. A tree is known by
  its lattice cell (`ResourceField.TreeKey`), so only felled trees are stored or sent. They draw through the foliage
  renderer (`DrawAround`: 800 m around the camera, at most 30,000, rebuilt after a 150 m move or a felled tree), each with
  a drawn `FoliageType.Trunk`, because map trees get their trunks from solid boxes and these have none. A felled tree
  leaves a drawn `FoliageType.Stump` (map files can place neither), and a saw passes it by.
- **Solid trees** (`ResourceTrunks.cs`, `ConstructTrunks.cs`). A trunk is an upright cylinder, 5 cm of radius per metre of
  tree, up to the drawn trunk's top (62% of the tree; the canopy isn't solid). It is not in `Map.Solid`: trees aren't map
  data, so the content hash, map bake, pins and nav graph never see them. `PhysicsWorld.Forest` (the game's live world
  only, `WithTrees`) answers rays, body, point, box, capsule and `Gather` queries through `QueryLayers.Trunks`
  (`ShapeKind.Trunk`, its index the tree key): a look at the lattice cells the query crosses, behind a coarse forest mask
  and a small table of "in a forest" answers, with no allocation and nothing that loops over the world. So bullets (they
  stop, no decal yet), grenades, placing parts, the capsule mover and ragdolls all meet trunks with no code of their own,
  and a felled tree simply stops answering. The classic mover pushes a body round a trunk (`PushOut`). Each
  trunk near a moving body meets the body's solid boxes (wheels included) as a speculative contact (`ConstructPhysics.TrunkContacts`, server only: `ConstructWorld.Resources`),
  also for parts beyond a joint. Bot navigation leaves trunks out (`QueryLayers.Nav`, the nav build's as-built copy);
  bots slide round them with the mover.
- **Regrowth.** A felled tree grows back after its kind's `regrowSeconds` in `Constructs/Resources.json` (default 1800, 0
  means never). The server counts it in `ConstructGatherer.Step` (`ResourceField.Cut` queues it); a tree waits, trying again
  every 10 s, while a player or a construct stands where the trunk would be.
- **A drill works out its spot** (the user, 2026-11-17: "extraction must follow the ore"). Each 3 m spot of a deposit gives `ResourceField.SpotUnits` (1,200: a minute of a Workshop drill), then the drill stalls "this spot is worked out" (`GatherStall.WorkedOut`). The deposit's own total still counts down as before. Spots are kept by `ResourceField.SpotKey` (3D on a round world) and saved after the trees in the world save's resources section (older saves have none). A drill whose carriage rides an Electric rail (Linear Actuator sections in Position mode, nothing wired into Set) moves itself on: the server steps the rail's Rest a spot along; two such rails in a chain (a cross rail on a rail's carriage) work a patch row by row (`ConstructDrillFollow.cs`). While a carriage carries it the drill says so and draws nothing; a carriage held up short of its step says "carriage jammed", one whose rail has no power "no rail power". At the end of its rails it stays worked out: move the works.
- **Saw Module** (and the Drill Module, gone for [the drill kit](#the-drill-kit) on 2026-12-01: what is said of a drill here is history) (`Constructs/Parts/Gathering`, attach tool, 900 W at tier 1, five tiers: [Machine tiers](production.md#machine-tiers);
  `storage.gather` holds `kind`, `rate` and the work box; `ConstructGatherer.cs`). The numbers here are tier 1's. The saw cuts the nearest standing tree in its work box, 12 wood a second. The drill,
  with its bit within 25 cm of the ground over an underground deposit, taps it at 10 units a second. The saw fills its own
  bin of 400; the drill has only a small buffer ([The drill's shaft](#the-drills-shaft)). F takes a load and a chute carries it on, as with the Recycler. A bin holds one material, so a drill stops
  over a different deposit until it is emptied. In survival they need the electrical system and draw power only while
  they work; in creative they need none (a drill may run from a drive shaft instead). The look line says what a module is doing, and an idle drill names the nearest
  deposit.
- **A drill digs a hole** (`DrillShaft`, `ConstructDrillShaft.cs`). One `DigKind.Scoop` through `Game.Dig` for every 60 units
  tapped (6 s) on a body that isn't moving, so the usual `Msg.TerrainDig` carries it to every peer and joiner and no wire
  format changed. `ConstructWorld.DrillDig` is the narrow hook: the game sets it, and with `TerrainDigLive` false (no
  terrain, Destruction off, or a test's world) the drill still taps and digs nothing. Decided, the developer may change it:
  the hole itself is the only state. Its depth is measured from the surface as built (`TerrainData.BaseGroundTop`,
  `TerrainEdits.TryBuiltTop`) and it ends 1.5 m down, after at most 6 scoops, however long the drill runs. A bit counts as
  touching within 25 cm of the ground, and also over a hole: not above the surface as built with the floor at most 2.25 m
  below (`DrillShaft.Touches`), so digging never moves the ground away. A drill lifted out stops; brought back, or a
  second drill set there, it resumes with no more ops. 1.5 m is chosen so a player who falls in mantles out: a deeper hole
  needs shelves wider than a half-metre column, which is a trap. Bounds: one scoop a gather step across the world (the
  terrain log no longer stops them: TERRAIN-DIGGING.md "Pit blocks"). Each scoop is a little lower and narrower than the
  last, so the holes leave no overhang on open ground. An anchored construct never moves, so one over a hole stays where it
  is, hanging; a free one wakes and settles in (`Game.AfterDig`), and a loose drill keeps digging where it comes to rest.
- **Outcrops** (`ResourceOutcrops.cs`, `"outcrop"` in `Resources.json`: `tint`, `spacing`, `size`). Each underground deposit
  shows rocks by its body's shape ([Ore bodies](#ore-bodies)): a bed's streak along its up-dip edge, seams and blankets a streak
  down the middle, 3 to 6 rocks a cluster, iron ore rust, copper orange, gold yellow, stone grey, sand pale; veins pale lines,
  a bowl a round patch, a pipe a dark ring, a dome a few stones.
  They are worked out from the seed like the forest lattice, so they are the same on every peer and nothing is sent. Drawn
  through the foliage renderer as `FoliageType.Outcrop` (at most 16,000, on top of the trees' budget, in the same rebuild),
  never under a solid box's lattice cell, never where a stronger deposit is what a drill would find, and a map file can't
  place them (`Foliage.IsGenerated`). They aren't solid, stay when a deposit runs out (only the server knows what is
  left), don't follow dug ground until the list is next rebuilt, and like all foliage don't draw at foliage quality Off.
- **Network (protocol 111).** `Msg.ResourceFell` (u16 count, u32 tree keys) goes out as trees fall and to each joiner, and
  `Msg.ResourceGrew` as they grow back, so a joiner hears only what is felled now. How much a deposit holds stays on the
  server. A new match puts trees, deposits and regrowth timers back (`Map.RestoreProps`); nothing is saved with a world yet.
- **Performance.** The step runs at 10 Hz and looks only at constructs with a module (`Construct.HasGatherer`). Drilling
  allocates nothing; a part-cut tree takes one dictionary entry, a felled tree one more. A collision question costs a mask
  lookup per lattice cell outside a forest and a hash inside one.
- **The Run input.** Saw Modules, the drill kit's Rotary Head, the Recycler and production machines have one data input, **Run** (`DataIn`, port byte 255, listed in
  the linking tool's picker; a blueprint wires it with `"links"` or `"wires"`). Nothing wired: they run as before. Wired: only
  while the signal into Run is on (`ConstructGatherer.HeldOff`, at least 0.5, adding the wires as an engine's run port does).
  A cut cable still counts as wired and carries nothing, so it holds the module off until it is mended; a deleted link is
  unwired again. It reads the part's own input, so it works on an anchored base with no seat. Held off, a module gathers
  nothing and draws nothing; a Recycler takes nothing in, and a job in hand waits without drawing, then finishes. The look
  line ends "held off: its Run wire is off". The flag is on the wire: bit 2 of a store's busy byte (protocol 112).

### The drill's shaft

The Drill Modules this section was written for went with the drill kit (2026-12-01: [The drill kit](#the-drill-kit)); their buffer, Chute out and tier table went with them. What stays is how a drill runs from a drive shaft, which the kit's Rotary Head uses (`ConstructDrillDrive.cs`).

- **Drive in.** A named shaft input on the head (socket `drive`), facing up. Two ways to run: electric power, or a drive shaft. A shaft link ends
  there, or a drive part (a gearbox, a clutch, an engine's Drive out) bolts to that socket. It may come from an engine directly, with no transmission,
  or anywhere on the drive line past the gearbox, through transfer parts, a power take-off's outlet or a differential's output (`Construct.BuildShaftFeeds`,
  `FeedShafts`). A shaft can't cross a joint or leave the construct, as ever.
- **The rule (decision; the developer may change it).** With a shaft linked, the shaft alone runs the drill: it draws no electric power and needs no battery, and a shaft that
  isn't turning stops it with a reason, even with a charged battery there. A cut shaft is still linked, as a cut Run cable is. Delete the shaft and it is on electric
  power again. In creative the rule is the same. The look line: "stopped: the engine on its drive shaft isn't running", "the clutch on its drive shaft is out",
  "its drive shaft is cut", "its drive shaft doesn't reach a working engine". The **Run** input holds it either way.
- **The load.** A working drill takes its torque off the engine, through its reductions and losses (`ConstructDrillDrive.Load`, at 10 Hz; `Carry`, each tick), never more
  than the engine gives at that rpm and throttle; an engine that can't carry it is pulled down and the drill slows ("overloaded: a lower gear or a stronger engine").
- **Network (protocol 117).** Bit 64 of a store's flags byte: a shaft-driven drill's state follows (u8 `ShaftState`, u16 rpm rounded to 10, u8 share of its rate), so the
  look line reads the same on every peer. Only the server runs the step.

### Bin loads

A bin's load is read from its store (`Construct.LoadOf`, through `StorePool`), never kept a second time, so every rebuild is
right after a split, an attachment, a spill or a part taken off. A deposit or a withdrawal, the two places a server's bulk changes,
only raises `ConstructWorld.LoadChanged`. `ConstructWorld.LoadStep`, at most four times a second (`LoadEvery`), compares each
body that has a bin (`HasBin`) with its last build (`LoadKey`, weighted by part, so a load moved between two bins of one body
counts as a change) and redoes only the mass properties (`Construct.RefreshMass`: the same `BuildMass` and `BuildSegMass` a
rebuild uses, no drive line, links or power). Physics reads `Mass`, `InvMass`, `Com` and the inertia every step, so the
wheels, the engine's load and tipping all follow; the pose stays and the velocity stays with the centre of mass. The server
wakes a free body it changed, so a parked truck settles under its load. Clients run the same step from the stores they hear
(their mass shows in the physics gun's refusal and the look line, their centre of mass in the culling), and nothing about
mass goes on the wire. An empty bin changes no number, so the seeded digests stand. A carried body's load reaches its
carrier through the cargo step. Blueprints hold no bin contents and nothing saves a world yet, so a load isn't saved.
Self-test: "Bin loads", "Module Run input" and "Modules network" (`Source/App/SelfTestModules.cs`).

Not yet (choices made, the developer may change them): a stump isn't solid and a tree doesn't die or take damage from a crash;
a trunk takes no bullet decal; a drawn tree over dug ground keeps its height until the next redraw (its collider follows the ground); bots don't plan
round trees; a drill's hole is one depth, with no way to sink a deeper shaft; parts stored in slots add no mass (only a bin's bulk does).
The "Gathering" and "Gathering network" self-test sections cover the field, both modules, holes, outcrops and the wire
(`Source/App/SelfTestGathering.cs`, `SelfTestGatheringDrill.cs`); "Terrain digging" climbs out of a drill's hole with both movers.

By hand, the ground drill digs the ground itself into carried dirt, stone and sand (`dirt` is a bulk material in
`Constructs/Recycling.json`) and puts it back: [Sculpting](../TERRAIN-DIGGING.md#sculpting).

## The drill kit

The ore extraction kit's drill (brief E, Sean 2026-12-01; design page "Drills"). A drill rig is loose pieces welded on one body: there is no rig part and no rig generator. Every piece is pressed at any size (production.md "Sized dies"), and is a loose part the Ship Designer and the vehicle kit place too (a Catalogue part piece names any part key, a pressed one's too). Parts in `Constructs/Parts/DrillKit`, written by `Source/PartKit/Generators/DrillKitParts.cs`; the press patterns in `PressParts.Drill.cs`; the rig in `Source/Constructs/ConstructDrillRig.cs`.

| Piece | Die (pattern) | Preset blank | What it does |
| --- | --- | --- | --- |
| Tricone Bit, Drag Bit, Auger Head, Core Crown | Bit (tricone, drag, auger, core), new | round 25x25x30 steel (drag 25, auger 60) | the string's foot: its diameter d sets the rate and the cone. Bore speed in dirt, stone, ore, and its draw: Tricone 0.8, 1, 1, 1; Drag 1.5, 0.35, 0.6, 1; Auger 1.3, 0.25, 0.5, 1.1; Core Crown 0.6, 0.6, 0.6, 0.25, and its look line reads the body's grade |
| Cutter Pick | Bit (pick) | round 10x10x15 steel | a trencher's chain pick (brief F) |
| Drill Rod | Shaft (drillrod) | round 10x10x300 steel | the string: every rod on the rig (in the string, welded on by its sides as a spare, or held in a Piece Rack on it) adds its length to the reach |
| Rotary Head | Drive (rotaryhead) | solid 50x50x70 steel, a Gear Set in bay 2 | the machine: power or a drive shaft, Run, its line state and look line. Rate, power and shaft torque scale with its across (2, 1.8, 1.8) |
| Drill Mast | Beam (drillmast) | hollow 40x40x400 steel | the tower: a head on its front, a hopper and a genset by its foot, spare rods up its side; its feed cylinder works while the rig bores |
| Collar Hopper | Tank (collarhopper) | hollow 60x60x60 steel | the bin the ore lands in (120 at the preset, with its volume); its Chute out as any bin's |
| Blast Charge | (Assembling row) | | a red stick fired by a wire: set down a bored hole's collar, it blasts the rock at depth and leaves most of it as rubble (TERRAIN-DIGGING.md "Blasting") |

The appended patterns are never Auto's, so a press on Auto makes what it made before. The kit's pieces have no Assembler rows (`PressedNow`).

- **The rate** is 10 x (d / 0.25)^2 ore a second, by the bit's draw factor; power 0.9 kW x (rate / 10)^0.9, electric or by a drive shaft by the shaft rule ([The drill's shaft](#the-drills-shaft)). A head turns a bit up to half its own width, a rod one up to 4 times its own: past either the rig works the bit as that size, and the look line names the piece.
- **A bore.** With the bit's foot at the ground (0.3 m over to 1.6 m under) and the body still, the head digs a 1 m collar (one scoop op) and bores down 3 m a minute over the ground's hardness (`Digging.json` `hardness`, stone by the rock layer at the tip: TERRAIN-DIGGING.md "Hard rock") (the bit's factor; 15 s at each rod's joint). The string below the collar isn't simulated and no ground is dug past the collar: the bore is a depth on the head's store (`JobAmount`, mm, saved; what a slow bit gains under a millimetre a step is carried on the bore, so a bit in the hardest rock still gets on). A bit worked at 1 m or more sinks a real shaft instead ([Shafts and hoists](#shafts-and-hoists)). A bore that reaches its rods' end with no ore stops: "no ore within its rods' reach".
- **The draw.** Once the bore's tip is in an ore body (`ResourceField.OreAt`), the head draws that body's ore from every 3 m spot within the cone of radius 6 d round the collar: half of what each spot's column holds down to the reach (the rest stays for an excavator), taken from the deposit (`TakeOre`) and from the spot's own count, so a second rig over it finds less. A worked-out cone steps a drill-follow rail on 2 x 6 d; a moved bit starts a new bore. Helium domes are tapped this way (drill only).
- **Core logs** (underground brief K6, Sean 2026-12-02). A rig with a Core Crown bores on through any ore to its rods' reach and keeps what it passed through: every 0.5 m from the collar, the ore body's material and grade there and the rock layer's hardness (`CoreLogs.cs`, the ground as built). Only there does it start to draw, from the first body down the hole. Each hole is a log of the world's (at most 128, the one grown longest ago dropped with a `[corelog]` line; 256 m of hole at most), kept after the rig moves on, saved (the CORE section) and sent to every peer (`Msg.CoreLogs`, protocol 561: a grown log at most once a second). The rig's look line says it is logging. Other bits log nothing.
- **The Section view.** On the Planner Console, an Extraction line's drill-in (a line whose Role is Extraction or that has rigs on its Run wires) has a Section view button: pick two core holes within 400 m of the console and the ground between them is drawn as a slice to scale, the ground's top as it was found, each hole down its own line in bands (cover brown, stone grey and darker where its layer is harder, ore in its material's colour, brighter by grade), other holes within 25 m of the slice thinner, and faint bands joining the same ore in neighbouring holes where the runs overlap in height: a guess until it is drilled. Hovering a hole gives its log and the sample under the cursor (`UiPlannerSection.cs`).
- **Rotary Drill Rig** (`Constructs/Blueprints/RotaryDrillRig.json`): a mast, a head, a rod and a Tricone Bit, four spare rods (15 m of string), a Collar Hopper and a Small Genset with its fuel.
- **Try it headless:** `--ore-check --kind "iron vein" --drill [--seconds S]` stands the Rotary Drill Rig over the nearest deposit's richest column in a creative world and runs it, its bore and draw a minute at a time; `--core` fits a Core Crown, prints its core log and reads it back through the save and the wire (a core crown in hard rock is slow: `--seconds 3600`). The window verb `coresection [N] [DEPTH]` (host) stands a Planner Console with an Extraction line by the player, logs N core holes across the nearest ore body and opens the Section view.

The kit replaced the Drill Modules (2026-12-01): they are gone, the Drill Pod, the factory kit's extraction posts and the survival start use the kit, and a save drops any it held (`tools/MIGRATING.md`). Not yet: a rig's feed by piston or winch is a look only (the head doesn't travel down the mast); rods aren't taken from a Piece Rack into the string one by one (a rack's rods count at once).

## Scoops

A scoop is a bucket for an arm: a bin with a cutting edge. Push the edge into the ground and it digs out a chunk, and what it cut lands in the bucket as bulk material. Tip it and that runs out over its lowest rim, into a store underneath if there is one that takes it, else onto the world. Parts in `Constructs/Parts/Scoops`, written by `Source/PartKit/Generators/ScoopParts.cs`; code in `Source/Constructs/ConstructScoops.cs`, the game's side in `Source/Game/GameSandboxScoops.cs`.

**The styles.** Four, in the four size classes (16 parts; the inventory has them under Production, Scoops):

| Style | Small width | Holds (small) | What it does |
| --- | --- | --- | --- |
| Digging Bucket | 1.25 m | 7 | The all-rounder: teeth, two round bites side by side. Slowed to 0.4 in stone. |
| Grading Bucket | 1.75 m | 7 | Wide and shallow, a plain lip: three flat bites across, each a `DigKind.Crater`. Holds the same on a lighter cut, poor in stone (0.12). Tips soonest. |
| Trenching Bucket | 0.75 m | 4 | Narrow, deep and strong: one round bite the width of its edge. 0.6 in stone. |
| Rock Bucket | 1.25 m | 6 | Bars and big teeth: full speed in stone, and feels its hardness least. Dirt and sand mostly fall through the bars (`keep`: 0.3 and 0.1). |

Medium is 3 m (the Trenching 1 m, the Grading 5 m), Large 12 m, Capital 48 m. Capacity is the fill box's volume at a bin's 400 units a cubic metre, which is 100 a cubic metre of loose ground or ore ([Weight and mixed loads](#weight-and-mixed-loads)), so what a bucket carries is what it dug and it fills back the same ground. A Capital bucket's is capped at 10,000,000 (`ConstructStoreVolume.MaxBulk`): 25,000 cubic metres. Mass goes with the plate. A scoop goes on by its `back`, `top` or `under` socket.

**Any width: the Bucket die** (ore extraction kit, brief B, Sean 2026-12-01). The Press's Bucket die (production.md "Sized dies") presses every bucket from a steel or metal plate 0.25 to 28.8 m across, the plate's across its edge width; the parts above are its presets, so an Assembler order or a station's kit for one goes to a Press ("is pressed: a Press's order", as for every preset since the Assembler was retired); a Capital Digging, Grading or Rock Bucket is wider than a press takes and stays the Assembler's. The rig buckets' Assembling rows are only their bill. A pressed bucket is its nearest knot grown alike every way (`"uniform": "x"`, `Pressed.SizeScoop`): capacity with width cubed (0.36 b^3 cubic metres through the Digging Bucket), its points, reach and bites with width (a bite at least 0.2 m), its cut force with width to the 1.5 (never under 2.5 times its weight), its mass, health and armour the plate's. `--press-part bucket.digging "plate 250x25x890 steel"` prints its bucket line.

**The rig buckets** (`ScoopParts.Rigs.cs`, one knot each on the Bucket die):

| Part | Width | What it does |
| --- | --- | --- |
| Dragline Bucket | 2 m | An arch over its mouth, hoist and drag chain sockets (the drag lugs 10 cm over its floor): dragged in on its chains, three bites across. Tips at 100 degrees. A drag scoop (`"drag": true`, below). |
| Dipper | 1.5 m | A shovel's dipper: a deep box with a door in its back. A wire into its **Trip** (`ConstructScoops.TripPort`) at 0.5 or more drops the door: the load pours straight down from the door's point whatever the angle, and the door is drawn swinging open (a `"work": "hinge"` look). |
| Clamshell Half | 1.5 m | One jaw of a grab (`"pair": true`): two halves face to face on a hinge each. While its edge meets another pair scoop's edge middle (within a tenth of its width), the jaws are shut and nothing pours, whatever the angle; open them and it pours as a bucket does. |
| Wheel Bucket | 1 m | For a bucket wheel's rim (`rim` socket). |
| Ladder Bucket | 1 m | Flat-backed, for a ladder dredge's chain (`linkL`, `linkR`). |

Every bucket is also a Ship Designer piece (Mining group: SHIP-DESIGNER.md "Mining buckets").

**The data.** A scoop is a storage part with `bulk` (material `any`) and a `scoop` block, in the part's frame: `edge` (two points), `rim` (two points: the far side of the mouth), `cuts` (the way the edge points), `mouth` (the open side), `reach` (how deep the edge counts), `cutForce` (N, on dirt), `biteRadius`, `bites`, `flat`, `spillDegrees`, `pourSeconds`, `stoneRate`, `keep`. The interior is the bulk fill box. Being a bin gives it the rest: F takes a load or tips in what you carry, chutes, mass, the drawn fill rising with the load, the look line, spilling when it breaks, the wire, saves. Blueprints carry the part, empty, like any bin. Beacons put nothing in one. The ground's numbers are the `scoops` block of `Constructs/Digging.json`; how hard each kind digs is its `hardness` block, shared with every digger (TERRAIN-DIGGING.md "Hard rock"): past dirt's, cut force and bite rate fall by the bucket's `stoneRate`.

**Digging** (each tick, server, awake bodies only). The edge's real motion is read from where it was a tick ago, so a hinge, a piston, a rail and a whole vehicle are the same thing. A parked scoop moves nothing and digs nothing.

- *The ground gives way.* While the edge is in the ground (`Engaged`) the scoop's boxes stay out of the ground's contacts (`ConstructPhysicsContacts`, `ConstructCollider.Leaf.Scoop`) and one row at the edge stands for them (`ScoopRows`): a contact whose impulse is capped at the ground's strength (`Contact.Cap`), with a friction limit of its own (`Contact.Drag`). Under `cutForce` it stands on the ground; past it, it moves. So a parked bucket rests, a strong arm goes in and a weak one stalls. `cutForce` is never under 2.5 times the bucket's weight.
- *A drag scoop* (`"drag": true`, the Dragline Bucket, 2026-12-03). Lying on the ground and pulled the way its edge points (its edge not pointing up), it engages without its edge being 5 cm in, so a dragline's bucket bites level ground instead of skating over it; dragged, it cuts at least 0.4 of its reach deep and its bites' balls sit that much lower (its teeth go under its lip). While engaged a second row holds up its heel (the back of its floor) as the ground would (`CScoop.Heel`, `ScoopRows`): with the edge's row alone it pivoted on its lip and its back sank into the ground. Reared up past about 20 degrees (landing heel first, or lifted at the front) it is on its boxes again, and falls onto its floor.
- *Bites.* Moving at least 3 cm/s with a fifth of that along the way the edge points, it sweeps edge width x depth x speed. Swept ground adds up to a bite: one to three balls just ahead of the edge, taken out by the usual `Game.Dig`. Each is measured first (`TerrainEdits.Measure`), so what lands in the bucket is what left the ground, down to fractions kept on the scoop by kind (`CScoop.Bits0`...). Pushed faster than it bites (at most one bite in 0.25 s, four in a tenth of a second across the world), the ground holds it harder.
- *What it gets.* The ground's own material, through the table: dirt, stone under 3 m or on rock, sand, or what a fill laid, and ore where the bite is in an ore body. Each kind it keeps (`keep`) goes into the bucket as a mixed load: nothing is lost but what its room can't take.
- *Full.* It stops digging. The ground holds it at `fullForce` (8) times its cut force against going deeper, and lets it go coming out. An edge that isn't leading is the same. A scoop that isn't in the ground meets it with its boxes, like any part.
- *Wedged.* Ground goes in half-metre columns, and a bucket can lodge on one between the points it feels at. A joint it hangs on pushing past 1.5 times its rating within 30 cm of the ground counts as being in it, so an arm can always bring a full bucket out. Bedrock and the map's edge can't be cut: it meets those as a solid.
- *Limits.* A loose scoop, a broken one, and any scoop where ground can't be dug (`Game.TerrainDigLive` false: Destruction off, no terrain) is solid and doesn't dig. A planetoid digs through the same calls; that hasn't been run.

**Tipping** (10 Hz, sleeping bodies too while there is a load). Where gravity's up stands against `mouth`: past `spillDegrees` the contents leave at up to capacity / `pourSeconds` by volume (a full load runs out in `pourSeconds` whatever it is), one kind of a mix after another, a fifth of that just past the angle, all of it about 20 degrees past. With no gravity nothing falls out, and with its lip in the ground nothing can.

A ray goes straight down from the middle of the lowest side of the mouth, up to 80 m:

- A store it hits first takes it: a bin, a machine's input (`Feed`), an Assembler's, or a Storage Volume, whose box counts though it isn't solid, as long as the ray reaches the box first. A truck bed is a Storage Volume sized to the bed, or a bin on the deck. Its own construct counts, so a machine can load itself. What a full or unsuitable store won't take carries on as below.
- Open ground takes **dirt, stone and sand as fill** (`DigKind.FillDirt`...), a lump at a time (an eighth of the bucket's units of that kind, at least 4), on the lowest spot just round where it lands, so a pour spreads into a heap. When that spot is taken (the fill would bury the rig pouring it, a Material Bundle lying there or a person), the lump goes beside it, on a ring of spots further out each way (`ConstructScoops.Fill`, two rings); a loose bundle under the lip never stops a heap. It is ground like any other: scoops and the ground drill dig it back for what it was. The drill's rules apply (nobody buried, 16 m over the surface). A fill never holds more than went in; the last few units of a load, too few to fill anything, are lost.
- Anything else: **Material Bundles** fall from the lip with the scoop's velocity. That is on a construct that won't take it, a building, ground that refused the fill, ore, or Destruction off. A bundle is worth what went in (`CPart.Rounds`; the Recycler gives that back; a broken bin's bundles too now, which were worth 100 however little was in them). They are debris: they clear away, and only a Recycler takes them back. A Cargo Volume carries them once they are in it, as any loose body.

**The look line.** `Digging Bucket: 52 dirt + 8 iron ore, 85% full (1.0 t), digging - F: take 52 dirt`. `Busy` says digging, and `CStore.Blocked` says why it stopped or where a pour is going, both on the wire with the store. Nothing new on the wire, so the protocol stands.

**Cost.** 96 scoops awake near the ground: about 0.34 ms a tick in the container, nothing allocated. A sleeping one costs a test, or a look at its angle at 10 Hz while it holds a load. Every scoop takes a store handle, and a world has 128, like every store.

Choices made (the developer may change them): 100 units a cubic metre, the sculpting rate, so scoops and the drill balance, and a cubic metre of dirt 1,600 kg ([Weight and mixed loads](#weight-and-mixed-loads)); a mixed load; what a skeleton bucket drops is lost; fill for ground kinds, bundles for the rest; a pour lands at once, with nothing drawn falling; the fill draws as a box rising from the bucket's floor and doesn't tilt with it; a scoop needs no power.

## Weight and mixed loads

Terrain deformation brief C (2026-12-02; review page area 5). Hauling spoil and ore weighs on a truck, an arm and a ship.

- **Densities** (`Constructs/Recycling.json`). Dug ground and ore are loose bulk: `looseUnitsPerM3` gives each 100 units a cubic metre (`RecyclingTable.LooseOf`), and `kgPerUnit` makes a cubic metre of dirt 1,600 kg (16 a unit), sand 1,600 (16), stone 2,600 (26), iron ore 2,500 (25), copper ore 2,200, gold ore 2,600, levite ore 2,000. Digging gives 100 units a cubic metre of dirt, stone and sand (`Digging.json` `units`, 10 before), ore 100 a cubic metre at grade 1 as before. Every other material packs at `binUnitsPerCubicMetre` (400). Stone extrudes at 100 units a cubic metre (`Extrusion.json`), so a stone piece weighs 2,600 kg a cubic metre; the Recycler gives stone and sand back by their new weight (`classes` `concrete` 0.035, `sand` 0.05 a kg).
- **Bins hold loose bulk by volume** (`BulkLoads`). A bin's capacity counts units at 400 a cubic metre; a loose material takes four of those a unit (`RecyclingTable.BinShare` 0.25), so a Materials Bin, an Ore Bunker, a silo, a hopper, a scoop or a Storage Volume holds a quarter as many units of dirt or ore as of steel. `ConstructStorage.Capacity(c, part, st)` is a bin's room in what it holds now; `Deposit` takes only what fits by volume. A creative fill sets the same share. Machines' own bins (refiners, Recyclers, Laser Cutters, Grow Formers) and Stockpile Pads keep their own rules (a pad already holds its heap at the material's units a cubic metre).
- **Mixed loads.** A bucket's and a cutter's bin hold every kind a bite or a bench cut gives (`BulkLoads.Mixes`): the first in `CStore.Material`/`Amount`, the rest in the store's mix list (`MixMat`, at most 8 kinds), each kind's fraction kept until it is a whole unit. Taking out takes the first; when it runs out the largest of the rest comes up (`BulkLoads.Promote`), so a tip pours each kind in turn (fill for ground, bundles for ore), a bucket tipped into a Tipper Body keeps the mix, and a belt off a cutter's bin carries each kind as a run of its own, which a Belt Sorter parts. Mass counts each kind. Nothing new on the wire or in a save: a store's mix list was already sent and saved for machines' mixed inputs; the wire carries each kind's amount as a u16, so a client reads at most 60,000 of one kind in a Large or Capital bucket's mix (the server keeps the whole).
- **Retune.** Bucket capacities went to the fill box at 400 a cubic metre (the same box, the same volume of dirt), the Tipper Body's to its box (894: 2.2 cubic metres of dirt, 3.6 t). Cutter chain, spoil auger, bucket wheel, rim arc, ring chute and ladder bins hold eight times their old units (1.2 to 8 cubic metres of ground), and a thrown lump, a stacker's drop and a Storage Volume's pour are 100 units, a cubic metre, so the terrain log takes about as many fill ops for a pit as before. A scoop pours onto the ground at least 40 units (0.4 cubic metres) a fill op, as its 4 old units were. A scoop's pour and an auger's spout run by volume. Belts carry `LooseOf` units a cubic metre (a 1 m belt 30 iron ore a second).
- **Mixed into single bins.** A bin that holds one material (a Tipping Bunker, an Ore Bunker, a Materials Bin) takes the first kind a mixed load pours and refuses the rest, which spills as Material Bundles beside it, so nothing is lost; a refinery's hopper still takes only its ore. Sort a mixed load first (a Belt Sorter), or dig ore apart from its overburden.
- **Old saves.** A world saved before this loads its bins as they were saved, at the new weight (tools/MIGRATING.md).
- **Shipped vehicles.** The Militia Ore Hauler's bed takes 223 iron ore (5.6 t), past a Motor Hinge 3x3 Medium's 30 kN m, so it tips on a pressed hinge a size over (`actuator.hinge solid 90x95x55 steel`, about 2.2 times the pull); `--haul-check` runs the loop. The Militia Excavator's boom takes the same pressed hinge (its 3x3 gave way under a loaded bucket; the stick keeps its 3x3) and a new Small Ballast Slab (1.1 t, BigDriveParts, Assembling's last row) behind its genset, since a bucket of dirt slewed out over a track tipped the 2.8 t machine; `--excavator-check` (host and joined client) digs, slews, heaps the spoil and loads a hauler. No shipped ship carries bulk in its blueprint, so no lift-off changed; a ship's bulk hold loaded in play weighs more than before (2,500 kg a cubic metre of ore, against 1,600: 400 units at 4 kg).

## Rigs: draglines, shovels and grabs

The ore extraction kit's brief G (Sean 2026-12-01; design page "Big scoops"). A rig is a blueprint of loose pieces, each a part the Press makes at any size, put on a design by the Catalogue part piece (SHIP-DESIGNER.md "Catalogue parts") or built by hand. It uses brief B's buckets (above: Dragline Bucket, Dipper, Clamshell Half). Parts in `Constructs/Parts/Rigs`, written by `Source/PartKit/Generators/RigParts.cs`; their press patterns in `PressParts.Rigs.cs`; the rules in `Source/Constructs/ConstructRigs.cs`, the looks in `Source/Render/ConstructRender.Rigs.cs`. In the inventory under Gathering, Rigs.

| Piece | Die | Preset blank | What it is |
| --- | --- | --- | --- |
| Lattice Boom | Beam | hollow 50x50x400 | A dragline's or a crane's boom: four chords, battens and lacing; sockets along each side every metre. Stretched to the blank. |
| Dipper Stick | Beam | hollow 50x50x300 | A shovel's stick, a rack along its top for the crowd: wire a Piston (the Actuator die's) as the crowd. Stretched to the blank. |
| Hoist Drum | Cable | round 100x100x200 | A winch: its rope leaves by its front (+z) face over the nearest Sheave or Fairlead within 60 degrees of that face, and hooks an eye. Wire 1 to reel in, -1 to pay out. Pull goes as its across squared (60 kN at 1 m, 960 kN at 4 m, the Cable die's widest), rope as the blank's volume (32 m at the preset, at most `ConstructParts.MaxRopeLength`, 200 m: a mine shaft's hoist). |
| Wire Rope | Cable | round 50x50x1200 | A fixed pendant: a hook on a rope of its blank's length (12 m), over the lead it faces as a drum's does. |
| Fairlead | Bracket | solid 75x75x50 | A lead: the rope hangs from its rollers; its frame swings about its up to face the rope. |
| Sheave | Ring | round 75x75x25 | A lead: the rope hangs from its groove's top; it turns with the rope through it. |
| Grab Head | Actuator | solid 75x75x75 | An eye with an output, for a clamshell grab: hang two Clamshell Halves on Motor Hinges on its jaw sockets and wire its output to both (mirrored, so 1 shuts both). |
| Tub | Plate | plate 200x25x200 | A dragline's round base. |
| Walking Shoe | Plate | plate 75x25x200 | A dragline's foot: by a side socket on a Tub's side, its pad 2 cm over the Tub's bottom. Needs power. |

**Ropes.** A Hoist Drum or a Wire Rope is a hook hitch (construct-links: couplings): it couples to an eye (a Dragline Bucket's bail, a Dipper's, a Grab Head) as a Cargo Winch does, but its coupling's point is its lead's: the Sheave or Fairlead it runs over, found when the body is built (`ConstructRigs.LeadFor`: the nearest one on the body in front of its out face within 60 degrees and within its rope's length; none, and the rope leaves the drum itself). So the rope's length is measured from the boom's point sheave, as on a real dragline, and the bucket swings under it. The rope is drawn from the drum to the lead straight and on to the eye, sagging when slack; the drum and the sheave turn by the rope that runs (eased on each peer, so a client's turn as smoothly as the host's), and a fairlead swings to the eye. One lead a rope.

**The grab.** A Grab Head changes over each time it is set down: its body still and its rope slack by more than 0.2 m (or, with no rope, asleep). Set down open, it shuts and stays shut as it is lifted (a bite of ore in the halves); set down shut, over a hopper, it opens and empties. A wire into it held at 0.5 or more keeps it open. Its output is 1 shut, -1 open; it runs on its own body's logic tick, so a grab hanging alone needs no wires but the hinges'.

**The shovel.** A Dipper (B's) on a Dipper Stick, the stick on a Motor Hinge at a Lattice Boom's middle, a Piston on the stick's rack as the crowd, and a Hoist Drum's rope over the boom's point sheave to the Dipper's bail. The door is the Dipper's Trip wire (B).

**Walking.** While a Walking Shoe's input is wired (1 forward along its +z, -1 back) and it has power, every shoe on the body steps together on one clock (`ConstructRigs.Step`, from `ConstructPhysics`): for the first half of each cycle (12 s at 0.8 m, the preset) each pad reaches down by up to 0.35 m (`ShoeExtend`) and stands on the ground at its toe and its heel, each a stiff damped spring (2.5 Hz for its share of the body: `ShoeHz`) given at that point, so together they lift the Tub and hold the body level against what hangs off it, and push it on at a step's length a half cycle, within a grip of 0.6 of what they hold up; for the second half the pads swing forward in the air and the Tub sits. (Until 2026-12-03 the shoes lifted 95% of the weight at the centre of mass: a dragline's hung bucket kept the Tub's front rim on the ground and it walked backwards or not at all.) A step under way finishes when the wire goes. The pad's look follows the shoe's output (the step's share times its way, sent with the pose). On flat ground a walk makes about three quarters of its step (the Tub's last drag).

**Cycle times.** The design's dragline cycle (30 + 2.5 b s for a b m bucket) and the shovel's (25 + 1.5 b s) come out of the drum's speed (1.5 m/s at every size) and the swing joints' speeds; nothing enforces them.

**The check.** `--rig-check` (headless, the Proving Ground, nothing saved): a Hoist Drum and a Sheave on a mast lift a Grab Head by a Switch, the rope measured from the sheave, the grab changing over at each set-down; a Tub on two Walking Shoes walks three cycles and stops.

**A winch stalls on a taut rope** (`ConstructWorld.WinchTaut`, 2026-12-03): a drum reeling in a rope already stretched past its length by a quarter of a metre plus 0.15 m for each m/s of its reel (`WinchTautPerSpeed`: a hanging load on a fast winch stretches its rope a little as it reels) (what it holds held back: a dragline's bucket on its drag rope) stops reeling, where it used to reel on until the coupling tore.

Not yet: a rig's designer panel (Sean: the pieces first); a rope over two leads; ropes and drums on a joined client are drawn from the coupling as the host's but have not been watched there.

## Shafts and hoists

Underground brief K5 (Sean 2026-12-02; design page https://claude.ai/artifact/8kEhhhcDpwAbVZcjocLtVK "Shaft"): a real vertical shaft down to an ore body, ore and people going up and down it. Every piece is a loose pressed part; a headframe is player-built (a Drill Mast or beams, a Sheave on top, a Hoist Drum by the foot). Parts in `Constructs/Parts/Shaft`, written by `Source/PartKit/Generators/ShaftParts.cs` (the Skip by `ScoopParts.Shaft.cs`); patterns appended to their dies (`PressParts.Rigs.cs` `ShaftPatternList`, `PressParts.Buckets.cs`); the rules in `Source/Constructs/ConstructShaft.cs`; numbers in `Constructs/Digging.json` `"shaft"`.

| Piece | Die (pattern) | Preset blank | What it is |
| --- | --- | --- | --- |
| Skip | Bucket (skip) | plate 150x75x570 steel | a 1.5 m square, 2.5 m tall box hung by an eye on its bail, a door in its floor. Filled at the foot as any bin is (a chute, a scoop, a hopper over it). Wound up until its eye is within 2.5 m of the sheave its rope hangs from, still, it tips: the door opens and the load goes into the nearest bin or hopper of another body within 4 m of the door ("at the top: no bin or hopper by its door with room for it" when there is none). Its Trip wire opens it anywhere, as a Dipper's. |
| Cage | Tank (cage) | hollow 200x200x250 steel | a 2 m car with mesh on three sides, open on +z with a toe board, an eye on its roof; a person rides it as a deck. Sockets under, back, roof and a lamp socket under its roof. |
| Shaft Guide | Beam (shaftguide) | hollow 50x50x400 steel | 4 m of rails and ladder rungs (every 0.3 m) on a strap bolted down the shaft's wall, a lamp socket on its top. Guides end to end make one line; F climbs them, guide to guide, as any chained ladder. |

- **The shaft.** A Rotary Head whose bit it works at `shaft.minBit` (1 m) or more digs real bore ops down its string, `shaft.step` (1 m) at a time, as deep as it has bored, as round as its bit (radius half the bit, 0.25 to 6 m: `GroundBore`), flat at its foot, held through the top `shaft.heldDepth` (6 m: the lined collar) and under `MinRoof` below (K4's Lining Segments line the rest). Each op goes through the world's dig (`World.DrillDig`, so the server's `Game.Dig`, one a gather step in the whole world) and is measured first: its ground by kind and an ore body's share come up the string as spoil into the Collar Hopper, a material at a time as its room allows; the rig waits at the face ("its Collar Hopper is full") until a chute takes it on. A shaft doesn't stop to draw at the first ore it meets: it sinks to its rods' reach ("its shaft is sunk as deep as its rods reach"). A head turns a bit half its width and a rod one four times its own, so a 6 m shaft needs a 12 m head (the Drive die's widest) and 1.5 m rods; the Bit die presses up to 6 m. The waiting spoil isn't saved (a reload loses one op's worth).
- **The hoist.** A drum's rope runs over the headframe's Sheave to the Skip's or the Cage's eye as to any eye (Rigs, above), up to 200 m. A full Skip of stone is 11-12 t, 210 kN at the game's gravity: a 1.8 m drum (194 kN) stalls, a 4 m one (960 kN) lifts it. Wire 1 winds up, the drum's pay-out input lowers.
- **The guides.** A Skip or a Cage whose eye comes within 4 m of a guide's line (on another body: the shaft wall's, anchored, or the headframe's) takes it, keeping its eye under the lead its rope hangs from and the turn it had: from then on it rides the line with the guide body's motion, no swing, guide to guide on that body, until it passes the line's ends (0.35 m over). Pushed off its place by more than 5 cm (a rough wall, another rider) it rides where it was pushed, and its spin is brought to the guide's a fifth a tick, so the rails never wedge it against a wall. The guides take no load back, and nothing about them goes on the wire: clients see the poses. At most 128 guides a body (`Construct.MaxGuides`; press longer ones).
- **Try it:** `--shaft-check [--map NAME] [--depth M] [--bit CM] [--hours H]` (headless, Tangle by default: a flat map digs only 24 m under its lowest ground, `TerrainEdits.BedrockDepth`). A 6 m rig stood beside the levite pipe nearest the map's middle sinks the shaft (its ops, their time, the spoil), its wall is measured by rays; a headframe with two 4 m drums and two sheaves, 30 guides down the wall, a full Skip wound up from the foot and tipped into a hopper, a Cage paid down to the foot and wound back up, each measured for swing and turn. Measured 2026-12-02 (cloud box): 120 m in 156 min of game time, 120 ops at 0.12 ms (worst 5.9 ms), 339,000 units of spoil; the Skip up in 85 s, 0.19 m off its line at most; the Cage down in 80 s and up in 79 s. The dug wall stands 2.3 to 3.6 m from a 3 m bit's axis (the columns' grain), so riders hang at least half a metre clear of it.

Not yet: a person riding the Cage and climbing the guides was not tried (no headless player rides; try it in a window: `digbore`, then place the pieces by hand), nor a joined client's view of a hoist (the drum's rope and the riders are drawn from the coupling and the poses as any rig's); a shaft's lining below the collar is K4's; the hoist has no automatic winder (wire a sensor at the top yourself).

## Trenchers

A trencher cuts a narrow slot with a chain of picks running round a boom (ore extraction kit, brief F, Sean 2026-12-01; design page "Trenching chains"). Its pieces are loose parts, built by hand or welded onto any carrier and placed in the Ship Designer as Catalogue part pieces (any key, pressed sizes too); a designer panel comes later. The parts (`Source/PartKit/Generators/TrencherParts.cs`, section Trenchers, in the inventory under Production, Scoops), each also a Press pattern on its die at any size (`PressParts.Trencher.cs`, `dieFeatures` off, appended at the end of each die's list):

| Part | Die (pattern) | What it is |
| --- | --- | --- |
| Trencher Sprocket | Drive (`sprocket`) | The drive wheel at the boom's root: weld a hinge's leaf to an axle end so the boom swings about it. A Cutter Chain runs only with one on its body. |
| Trencher Boom | Beam (`trencherboom`) | The girder the chain runs round: the sprocket on its -z, the Nose Idler on its +z, the chain on its top, sockets under and beside it for a Crumber Shoe, a hinge or a ram. |
| Nose Idler | Drive (`noseidler`) | The plain wheel at the boom's tip. |
| Cutter Chain | Drive (`cutterchain`) | The cutter, one part for the whole loop: a bin (`storage.bulk`, 60 units) with a Spoil out chute port and a Run input. 15 kW at 0.3 m wide; pressed, its blank's across is the cut's width, its length the loop's, and its power goes as 15 kW x (width / 0.3)^1.8 (`CutterDef.Watts`). Digs 0.87 x its loop deep at the usual 60 degrees. The Drive die takes blanks up to 16 times as long as across for it. |
| Spoil Auger | Shaft (`spoilauger`) | A flighted screw in a trough: the chain hands it what it cuts and it throws it off its spout at -x, or holds it for a belt or chute linked from its Spoil out. |
| Crumber Shoe | Plate (`crumber`, grown alike every way) | The shoe that trails in the slot's floor behind the chain. Looks and weight only for now. |

**The data.** A `"trencher"` block names the piece's kind. A chain's also gives its loop in its own frame: `root` and `nose` (the wheels' middles), `half` (the loop's half height to the picks' tips), `width`, `pitch` (a link's, for the drawing) and `throw` (its spout); an auger's gives `throw`. The chain and the auger must be bins (`ConstructCutters.ParseDef`).

**Cutting** (`Source/Constructs/ConstructCutters.cs`, server, each tick from `ConstructScoops.Step`). The loop's motion is read from where its ends were a tick ago, so a hinge lowering the boom, the carrier's tracks or a crane move it alike.

- *In the ground.* Eight points along the loop's middle line (its ends reach the whole half height down, its runs that times the tilt) are felt against the ground as it is now; while any is under it the chain is `Engaged`. Its sprocket, boom, idler, chain and shoe then stay out of the ground's contacts (`Construct.CutterInGround`, `Leaf.Scoop`) and one capped row at the loop's lowest point stands for them (`ConstructPhysicsContacts.ScoopRows`), as a scoop's edge does.
- *Running.* Powered (`ConstructRecycler.Powered`), a Trencher Sprocket on its body and its Run not held off. Ground it passes through adds up: the face its depth under the ground as built, times its speed along the trench's line (the boom's, level), plus its buried run times its speed down (the plunge), times its width.
- *The hold.* The chain's power cuts power / energy cubic metres a second (dirt 50 kJ a cubic metre, sand 35, ore 100, stone 150, by what it last cut). Faster than that, the rest is a backlog, and the row holds the carrier back at energy x width x depth times the backlog over a quarter metre of advance, from a tenth up to `fullForce` (8): a weak chain makes its carrier creep at about volume / (width x depth). A chain that isn't running is held as a full scoop: whatever pushes it stalls.
- *Bench cuts.* Each metre of advance (width x depth of ground), or half a metre of plunge, one `DigKind.BenchCut`: a level box the chain's width (at least 0.3 m each side of its line, so every half-metre column's middle is in it) along the line over what the loop has in uncut ground and back to the last bench within 4 m, from the loop's lowest point up 0.6 m past the ground as built. They share the scoops' log room and their four ops a 10 Hz step (`DiggingTable.ScoopOpsPerStep`). Lifted out, what it swept since the last cut goes in one more.
- *What it gets.* The bench measures the ground it takes out (`IScoopGround.Measure`); the ore body's share of the box (`ResourceField.OreCutBox`, a 6 x 3 x 4 sample) pays out as ore by `OreTake.UnitsIn` and comes off the body (`TakeOre`), the rest as each kind of ground it met at the table's units. It goes into the chain's bin as a mixed load ([Weight and mixed loads](#weight-and-mixed-loads)); only when the bin is full is what it owes thrown.
- *Spoil.* 10 Hz: the chain hands its load to the nearest Spoil Auger on its body with room; an auger with no belt or chute from its Spoil out throws its load off its spout in 100-unit lumps (a cubic metre of ground) (its whole load when the chain waits with another material), and a chain with no auger and no link throws off its own spout. A throw goes as a scoop's tip does (`ConstructScoops.Into`): into a store under the spout (a truck's bed, a hopper), else onto open ground as fill (a spoil heap), else as Material Bundles. A Spoil out linked by a bulk belt or chute holds it for the link.

**What it shows.** The chain's store's `Busy` (on the wire) says it is cutting: every trencher piece on that body then works. Its links and picks scroll round the loop by their pitch (`BoxWork.Slide`, drawn in `ConstructRender.WorkMove`), the sprocket, idler and auger's flight spin, the lamps light and dust falls off the auger's spout. The look line: `Cutter Chain: 0.30 m wide, 15 kW, digs 2.8 m deep at 60 degrees - cutting - 12 dirt + 3 stone, 5% full (240 kg)`; it says what keeps it still (its Run wire off, no sprocket on its body). Power: the chain draws its wattage while it cuts, nothing idle (`ConstructPower`). Nothing new on the wire: no protocol bump.

**`--trench-check [--map NAME] [--width CM] [--length CM] [--speed M/S] [--seconds S]`** builds a sprocket, boom, chain (pressed to the size asked), idler and auger on a host's Proving Ground over the ore body nearest the spawn, the boom down at 60 degrees, and moves it by hand: an 8 s plunge, then dragged back along its line. It prints the bench cuts, what was cut (ore and ground), where the spoil went, the hold, the worst tick and what the world step allocated. On 2026-12-01: the stock chain laid 9 bench cuts over 6 m (86 units of dirt, the iron bed lying under 2.6 m of cover); a 0.5 x 8 m chain reached 6.9 m and cut 488 units of copper ore and 210 of ground, its 38 kW falling behind a 0.2 m/s drag (a backlog of 13 m3, holding 2.9 MN). Not tried yet: a carrier driving a trencher on its own power (the row's creep under a real drive), or a joined client's view.

Choices made (the developer may change them): one chain per sprocket body; the chain's power is the whole cutting budget (the auger has no draw of its own); a bench cut takes the whole box down to the loop's lowest point, so a trench is full depth along its length.

## Bucket wheels and ladders

The continuous bucket diggers (ore extraction kit, brief H, Sean 2026-12-01; design page "Bucket excavators: the wheel and the ladder"). As with the trencher, every piece is a loose part, pressed at any size and placed in the Ship Designer as a Catalogue part piece; there is no rig generator. A wheel rig is these pieces on any carrier: a sized Turret Ring as its slew, a deck on the ring, the Box Boom hinged at its front and luffed by a winch or ram, Counterweights behind, the wheel on the boom's tip, and a bulk belt (brief D) from the Ring Chute along the boom. The parts (`Source/PartKit/Generators/BucketWheelParts.cs`, section Bucket wheels, in the inventory under Production, Scoops), each a Press pattern at the end of its die's list (`PressParts.Wheel.cs`, after the trencher's, `dieFeatures` off):

| Part | Die (pattern) | What it is |
| --- | --- | --- |
| Bucket Wheel | Plate (`bucketwheel`, grown alike by its across) | The wheel, one pressing up to 28.8 m: rim, spokes, eight buckets drawn round it, its boss with sockets each side. The cutter: a bin (240 units) with an Out chute port and a Run input. Cuts 0.000374 D^3 cubic metres a second in dirt (0.08 at 6 m, 0.65 at 12, 5.2 at 24), draws 350 kW a cubic metre a second (28 kW at 6 m). The look line names max(6, 0.8 D) buckets. |
| Rim Arc | Beam (`rimarc`, grown alike by its across, the radius) | A quarter wheel for wheels past 28.8 m (up to 57.6 m), joined at a Building Station: four on one centre, one axle line and one segment cut as one wheel (`ConstructCutters.MergeWheels`); each draws a quarter of the power. Fewer than four cut as their share, and only over the quarters they cover (`ArcMask`: the empty part of the circle feels nothing). |
| Bucket Wheel Hub | Drive (`wheelhub`, grown alike) | The drive: a gearbox and motor that stand, a flange that turns. A wheel or its arcs turn only with one on their body. |
| Ring Chute | Plate (`ringchute`, grown alike) | The stepped chute inside the rim the buckets tip onto: a bin (400 units) that hands its load to a belt or chute linked from its Out, or drops it off its lip. |
| Box Boom | Beam (`boxboom`) | The wheel's boom: a box girder with troughed idler sets along its top for the boom belt, a walkway and rail. |
| Counterweight | Plate (`counterweight`) | A 2 x 0.5 x 2 m steel slab (15.7 t) to stack on the counterweight boom. |
| Tumbler | Drive (`tumbler`, grown alike) | A ladder's five-sided tumbler, one each end of the frame. A ladder chain runs only with a Tumbler (or a Trencher Sprocket) on its body. |
| Ladder Frame | Beam (`ladderframe`) | The girder the bucket chain runs round, rollers along its top. Hung at an angle it digs 0.7 x its length deep. |
| Bucket Ladder Chain | Drive (`ladderchain`) | The ladder's cutter, the whole loop of buckets: a trencher chain (its `"trencher"` block's `"rate"`) whose buckets cap it at 0.105 b^2 cubic metres a second for buckets b wide (0.1 at 1 m, 0.95 at 3 m), drawing 350 kW a cubic metre a second. |

**The data.** A wheel's `"trencher"` block is `{"kind": "wheel", "root": its centre, "axis": its axle (a part axis), "half": its radius to the lips, "width", "share" (a Rim Arc 0.25), "mid" (a Rim Arc: the way from the centre to its middle, across the axle), "throw"}`. A ladder chain is a trencher chain with `"rate"`. A pressed wheel grows alike, so its rate and power follow its new diameter (`ConstructCutters.Size`); a pressed ladder chain's follow its new width.

**Cutting** (`ConstructCutters.Wheel`, server, each tick). A wheel's rim is felt at 16 points round its centre in its plane, and each of those half a width and more either side (`WheelEdge`), against the ground as it is now: in the ground, it is engaged (the wheel, hub, tumblers and frame leave the ground's contacts to its row, as a trencher's do). How its centre moved gives the ground it goes through: slewed along its axle, the rim's segment under the ground; crowded in its own plane, its width by its bite; lowered, its width by the chord. Its buckets take at most its rate (by its arcs' share; dirt's 50 kJ against what it last cut slows it in harder ground), the rest is a backlog holding it back exactly as a trencher's. A slice's worth (its face by a metre), or half a metre lowered, lays one bench cut: a level box over every rim point in the ground and its width either side, along the way its centre went since the last cut (or its axle) and back to the last bench, floor at the rim's lowest point; wider than a bench (16 m), it keeps the middle. A whole wheel slewed along its axle lays a round slice instead (`DigKind.WheelCut`, TERRAIN-DIGGING.md "Wheel cuts"): its disc swept the way it went, so the floor and the face's toe are its rim's arc. What it cuts pays out by `OreCutBox` into its bin and on to the nearest Ring Chute (or Spoil Auger) on its body, or off its throw point with none; a wheel and a chute drop in lumps of a quarter of their bin (at least 40 units), so a big wheel with no belt makes fewer fill ops and Material Bundles. A ladder chain cuts as a trencher's chain, its rate capping what its power would. When its bin must take another material and nothing on the body takes what it holds (a Ring Chute holding the other kind, no belt), what one lump on the ground doesn't take is set down beside it as Material Bundles (one a kind of a mixed bin) rather than lost (terrain brief Q). 

**What it shows.** While any cutter on the body runs: the wheel's rim, spokes and buckets, its hub's flange and the tumblers turn about their own axles (`ConstructRender.BucketTurn`: a wheel at 3 m/s at its lips, a tumbler at the chain's speed), the ladder's buckets climb their frame (`slide`), lumps slide down the Ring Chute and dust puffs off its lip, the Box Boom's idlers spin and the lamps light. The look lines: `Bucket Wheel: 6.0 m wheel, 6 buckets, 0.08 m3/s in dirt, 28 kW, benches to 3.6 m - cutting - 40/240 dirt` and `Bucket Ladder Chain: 1.00 m buckets, 0.10 m3/s in dirt, 37 kW, digs 4.5 m deep - digging - ...`. Nothing new on the wire; the part files moved the part ids (protocol 543).

**`--wheel-check [--rig wheel|arcs|ladder] [--arcs N] [--map NAME] [--size CM] [--bite M] [--speed M/S] [--seconds S]`** builds the rig on a host's Proving Ground over the ore body nearest the spawn and moves it by hand: a wheel (or `--arcs` 1 to 4 Rim Arcs, the lower quarters first) round a hub with a Ring Chute, lowered its bite (a third of its radius) and slewed along its axle; a ladder at 45 degrees, lowered and dragged back. It prints the bench cuts, ground and ore cut, the chute's load, the hold and backlog, the worst tick and the world step's allocation. On 2026-12-01: the stock 6 m wheel at a 1 m bite slewed 2.4 m in 30 s (2 bench cuts, 101 units of dirt; its 0.08 m3/s far behind a 0.08 m/s slew, a 7 m3 backlog holding it at 1.2 MN); four 9 m Rim Arcs (a 19.9 m wheel, 3 m3/s, 1 MW) cut 8,924 units of ore and 6,668 of ground over 9 m at a 5 m bite; a 3 m ladder chain (0.95 m3/s) 5,264 of ore. The worst world tick (JIT left out) was 6.5 ms, all of it the 60 Material Bundles the chute dropped with no belt; the cutters' own step is under 0.1 ms, a bench cut's tick about 7 ms with the JIT.

Choices made (the developer may change them): the wheel's buckets are drawn on its rim (eight on a wheel, two on an arc) rather than separate Wheel Bucket parts, so they turn with it; a wheel's bench is a box over its bite when it is crowded or lowered (a slewed whole wheel cuts a round slice since terrain brief M, 2026-12-03); the slew, luff and crowd are the player's (a Turret Ring, a hinge, a winch); belts need no power yet (brief D).


## Road headers

The tunnelling head (underground mining, terrain brief K3, Sean 2026-12-02; design page https://claude.ai/artifact/8kEhhhcDpwAbVZcjocLtVK "The tunnelling head"). Drive a decline to a vein and haul ore out. As with the trencher and the wheel, every piece is a loose part pressed at any size and placed in the Ship Designer as a Catalogue part piece; there is no rig generator, only the shipped Road Header. The parts (`Source/PartKit/Generators/RoadHeaderParts.cs`, section Road headers, in the inventory under Production, Scoops), each a Press pattern at the end of its die's list (`auto` off, `dieFeatures` off):

| Part | Die (pattern) | What it is |
| --- | --- | --- |
| Cutter Drum | Bit (`drum`, blank `round 100x100x120 steel`: across, across, head length) | A geared neck (small sockets at its base and sides) and a spinning stepped head of carbide picks along its +y. The cutter: a bin (800 units) with a Run input. Cuts 0.25 D^3 cubic metres a second in dirt (0.25 at 1 m, 2 at 2 m, 6.75 at 3 m), slower by the ground's hardness (brief G's table), and draws 350 kW a cubic metre a second (88 kW at 1 m). A pressed drum's head is its blank's across (its collider reaches the picks' tips, so the scale is exact). |
| Gathering Apron | Bucket (`apron`, blank `plate 300x10x240 steel`, grown alike by its across) | The loading apron at a carrier's nose: a sloped deck 3 m wide, its lip on the floor ahead, two spinning gathering stars and a centre slide to a conveyor head at its back. A bin (1600 units) that takes what a drum on its body cuts and hands it to a belt linked from its Out (or drops it off its lip). |

The Ring Chute (bucket wheels) gained an In port (chute, on its top) so a belt can end on it: the Road Header's tail chute.

**The data.** A drum's `"trencher"` block is `{"kind": "drum", "root": where its head starts, "nose": its tip, "axis": a part axis, "half": its radius, "width": its head's length, "throw"}`; its rate and power come from `Constructs/Digging.json`'s `"tunnelling"` block (`drumRate` 0.25, `drumWatts` 350,000, `drumStep` 0.6, `drumStepMin` 0.15), whatever the file says, and a pressed drum's follow its new diameter (`ConstructCutters.Size`). An apron's is `{"kind": "apron", "throw"}`.

**Cutting** (`ConstructCutters.Drum`, server, each tick). The head is felt at three stations along its axis (its axis and four points at its radius each) and at its tip against the ground as it is now: in the ground, it is engaged. A running drum whose boxes meet the ground's contacts (a real touch, not a speculative point a few centimetres off: `ConstructPhysicsContacts` marks `CCutter.Touched`) counts as a sliver in the ground for half a second (`TouchHold`) even where no feel point is 2 cm in: the drawn skin of a dug side lies off the columns' face, and against it the contacts held a drum off for good, so it never bit (the header stalled at the face, 2026-12-03); as a sliver it is engaged, the contacts leave its boxes alone, it cuts where it stands and the cut takes that skin away. How its middle moved gives the ground it goes through: swept across its axis, its length by its diameter; sumped along it, its round; by the share of those points in the ground. Its picks take at most its rate (slower by what it last cut); the rest is a backlog that holds the boom back, as a wheel's does, and a still drum (its Run off) is a solid in the face. Once its middle or tip has moved `drumStep` of its radius (at least 0.15 m) since its last cut, it lays one flat-floored, unheld bore (`DigKind.BoreFlat` through `Game.Dig`): its head's capsule as it stands (its ends kept at least 0.2 m apart along its axis, so a head no longer than its diameter still has a line), the floor 0.6 of its radius under its axis, level across: on a slope the floor follows the drum down the slope. Swept over a face a row at a time, floor first, those cuts make a tunnel of any section its boom reaches, with a flat floor for the tracks; it never stops for supports, and by Sean's roof rule a cut under 6 m of cover falls in (open cut near a portal). What it cuts pays out by `OreCutBore` into its bin and on to the nearest Gathering Apron (or Spoil Auger, Ring Chute) on its body, or off its throw point with none.

**The Road Header** (`Source/VehicleKit/Generators/RoadHeader.cs`, Militia, `Constructs/Blueprints/MilitiaRoadHeader1.json`): the Excavator's tracked undercarriage and slewing house; a short post on the pressed motor hinge with a 4 m beam boom forward from its top and a 1 m Cutter Drum at its tip; the Gathering Apron welded to the nose rails, its lip on the floor; a belt from the apron's Out back under the house (laid, through its pedestal) to the tail, then up a tail conveyor of its own: a 2 m post on a wing out of the tail sill's right end, a 7 m beam boom back from its top beside the belt, a short arm in from the boom's end and a pressed Ring Chute (`plate.ringchute plate 45x50x200`, 0.56 scale) on its tip. The belt climbs the boom at 19 degrees (a bulk belt climbs at most 20) and drops off its head into the chute's In; the chute's lip stands about 2.7 m over the floor, over an Ore Hauler's bed rim (2.35 m), so a hauler backs its bed under it, and its top clears a 4.5 m drift's roof. What it pours goes into the bed under the lip, or heaps on the floor (a chute over its own machine's frame heaps beside it rather than spilling bundles). A Small Genset, a battery and a ballast slab at the house's back; the engine drinks from the house's tank. From the seat: the tracks drive it; Q and E slew the house, sweeping the drum across the face; the lever right of the seat luffs the boom from 40 degrees up (a 6 m roof) to 35 down (the floor ahead of the apron); the switch beside it runs the drum. A work lamp on the boom lights the face (underground is dark).

**What it shows.** While its Run is on, the drum's head and picks turn (`ConstructRender.BucketTurn`: 2.5 m/s at the picks) and the apron's stars and flights turn and slide. The look lines: `Cutter Drum: 1.00 m head, 0.25 m3/s in dirt, 88 kW - cutting - 120/800 stone` (it adds "no Gathering Apron on its body: it drops what it cuts" when there is none) and the apron's `... - Out - ...`. Nothing new on the wire; the part files moved the part ids (protocol 563).

**`--header-check [--map Tangle] [--size CM] [--width M] [--height M] [--down M] [--drift M] [--no-net] [--no-vehicles] [--wilds]`** (headless, a client joined over loopback with its own copy of the planetoid): a drum (pressed `--size`, 300 cm by default) and an apron on one posed body (no chute: a chute pours what it holds onto the floor as ground, and would heap the bore), swept over the face a row at a time as an operator sweeps it, held while its backlog is high: a 6 x 4.5 m decline at 1 in 7 down 40 m on the heading that keeps most ground over it, towards the ore body nearest the spawn, its foot eased into the level over a 12 m vertical curve (a sharp knee at 1 in 7 grounds a long truck between its axles), a 30 m turning bay four bores wide and a 30 m level drift, then a clean-up pass lifted back to the open cut by the portal and swept up the decline's floor (the open cut's walls slump onto it). It prints the bore cuts, ground and ore cut, the floor's flatness and width down the line, the worst tick and the step's allocation, and the drum's hours against its rate. Then the shipped Road Header is built in the drift 9 m short of the face (each vehicle is built again turned by what its heading came out off: on a round world the build's yaw is about its own frame) and driven on until its drum bites, held on the line by taps of the stick, then its house slewed across the face at four boom heights from the seat; an Ore Hauler is built on the decline facing up it and backed down it, through the bay and up the drift to the header's tail (loaded while the header cuts on if its bed gets under the chute), then driven forward up and out; and the client's ground is compared with the host's.

Measured on the cloud box (2026-12-03, Tangle's copper vein, the 300 cm drum, defaults): 3,273 bore cuts in 1.38 h of the drum's time (14% of it held by its backlog, peak 7 m3), 465,127 units of ore and 356,663 of ground; the floor within 0.17 m of its line under a roof (77 of 85 points, the rest the open cut by the portal), the section 5.5 to 6.5 m across; the worst host tick 2.9 to 6.3 ms of CPU while cutting over two runs (none over 8 ms), the host step allocating about 90 B a tick cutting (47 B in ticks that laid no cut, 9 B with the drum in the open: not run down); about 10 minutes of wall time. The joined client's ground matched the host's (3,275 of 3,275 ops, equal digests).

The machines (2026-12-03, after the tail conveyor): at both the default site and the short one (`--down 10 --drift 12`) the Road Header drives 2.5 to 5 m up to the face, bites, slews across it at four boom heights and holds together; the Ore Hauler backs down the decline into the bay with no backing and filling, up the drift until its bed is under the chute's lip, takes 213 units of copper ore while the header cuts on (backing after it between passes as the header sumps in), and drives forward back up and out loaded. What had stood in the way: the tail chute stood under a metre over the floor (now the tail conveyor); the drum was held off the face by the dug side's skin (now its touch bites); Tangle's wild zombies came down the drift and broke the header's beams (the check is of the machines: `--wilds` keeps them, as `--excavator-check` does); and the check's own bore had left a 0.5 m slab across the decline's foot (its vertical curve began a slice late) and 0.45 m ribs across the bay's floor every other slice (the bay is now cut at half slices), on which a hauler's 0.45 m wheels stalled. The tracks' "stall on dug ground" seen before was not a track fault: it did not come back once those were gone, and `--excavator-check --map Tangle` passes. Two faults seen in the first runs did not come back with the wilds kept out: the house slewed hard into the wall for 12 s each way at three boom heights (the drum held by the wall, the house stalled) broke nothing, and the Ore Hauler rammed backwards into the header for 6 s and forwards into both walls for 10 s each lost no part and no pipe; the beams had been broken by zombies' swipes (`SandboxZombiesVsConstructs`), as a stack trace on the break showed. In the one run after that ramming, the hauler (223 units in its bed) stalled and rolled back on the decline's stepped floor, not seen in plain runs with 213. The decline's floor was a staircase: the 1 m drum's head (2.9 m long, 1.5 m round) was laid as a point, whose flat floor is level, so each cut down the 1 in 7 slope left a 0.13-0.27 m step; the cut now keeps its axis (above) and the check reads the decline's floor every 0.5 m in three lanes: the worst step between samples fell from 0.23 m to 0.08 m. The check's own bay still sits about 0.2 m under the vertical curve's end (a ramp over a metre at its back edge, printed as "into the bay"; the hauler drives over it loaded).

Choices made (the developer may change them): the drum's cut is its head's capsule laid at steps of its radius, always flat-floored and never held (supports are not the header's job: Sean's roof rule); its rate is its own law (0.25 D^3), not the wheel's (a drum's picks cut its whole head, a wheel only its buckets); the apron's stars and slide are drawn on it rather than separate parts; the Road Header's drum is 1 m (88 kW on a Small Genset) and a bigger one is a pressing away.

## Boring machines

A tunnel boring machine for long, lined drives, and for tunnels through the top 6 m and soft ground (underground brief K4, Sean 2026-12-02; design page https://claude.ai/artifact/8kEhhhcDpwAbVZcjocLtVK "Tunnelling heads"). Every piece is a loose part, pressed at any size and placed in the Ship Designer as a Catalogue part piece; there is no rig generator. A machine is a Shield, a Face Wheel welded to its front (+z) and a Segment Erector on the back of its bulkhead, with power, a bulk belt from the wheel's Out for its spoil, and Lining Segments brought up behind. The parts (`Source/PartKit/Generators/BoringMachineParts.cs`, section Boring machines, in the inventory under Production, Scoops), each a Press pattern at the end of its die's list (`PressParts.Boring.cs`, `dieFeatures` off):

| Part | Die (pattern) | What it is |
| --- | --- | --- |
| Face Wheel | Ring (`facewheel`, grown alike by its across) | The cutter, the tunnel's width: 3 m across, 0.6 m deep, its gauge cutters cutting 4% wider (a 3.12 m bore: room round the shield). A bin (1,600 units) with an Out chute port and a Run input. 0.1 m a second of advance in dirt at any size; it draws the bucket wheels' 350 kW a cubic metre a second of its face's advance (247 kW at 3 m). The Ring die now takes blanks up to 12 m across and 4 m long for it (its Bearings and Turbine Stages press bigger too). |
| Shield | Tank (`shield`) | The tube the machine lives in, 2.9 x 2.9 x 4 m, a little narrower than its bore, its bulkhead at the front. Its rams push 1.5 MN (pressed, by its across squared). A Face Wheel cuts only with one on its body. |
| Segment Erector | Bracket (`erector`, grown alike) | The ring and arm that set the lining, 2 m across. Without it a machine lays no lining. |
| Lining Segment | Panel Former, `lining` preset | `Formed Panel (lining 150x240 c40 r0 t20 steel)`, 38 kg: a curved steel segment 1.5 m long and 2.4 m round. Any length, width and material formed with the `lining` kind is a segment. |

**The data.** A Face Wheel's `"trencher"` block is `{"kind": "facewheel", "root": its centre, "axis": forward (a part axis), "half": the bore's radius, "width": its depth, "throw"}`; a Shield's `{"kind": "shield", "force": N, "axis": forward}`; an Erector's `{"kind": "erector"}`. The bore's numbers are in `Constructs/Digging.json` `"boring"`: `advance` (0.1 m/s in dirt), `step` (1 m) and `ramSpeed` (0.5 m/s).

**Boring** (`Source/Constructs/ConstructCutters.Bore.cs`, server, each tick from `ConstructScoops.Step`, asleep too).

- *The drive line.* Where the wheel first runs, its centre and axis fix a straight line; the tunnel follows it whatever the machine does, so it never sags. Moved more than a third of its radius off it, or turned more than 10 degrees, the wheel starts a new line there.
- *At the face.* Each 10 Hz step it measures its next step (`IScoopGround.Measure` of the step's bore): ground in it is its face (`Engaged`; the wheel's boxes then leave the ground's contacts to one capped row at the face, as a trencher's do). Running (power, a Shield on its body, its Run not held off) at its face, it chews towards the next step at `advance` x dirt's energy over what the step holds (slower in harder ground: stone at 3 times dirt's goes at a third). A whole step chewed, it lays one `DigKind.Bore` of its radius from its face less its depth to a step past it, along the line, through `Game.Dig` (logged, sent, saved like any dig), and what that cut pays out by `ResourceField.OreCutBore` and the ground's units goes into the wheel's bin.
- *Held or not* (Sean's roof rule, depth only). The step is laid **held** (its roof stands) while the machine has a ring's worth of Lining Segments; with none, it is laid unheld only where its crown is at least `TerrainEdits.MinRoof` (6 m) under the ground as built, and in the top 6 m it waits ("waiting: out of Lining Segments in the top 6 m"). Ground a bore can't take (bedrock, the map's edge) stops it.
- *The rams.* While there is room between the wheel and its face, the Shield's rams push the machine on along its line at up to `ramSpeed` (slowing as it closes), and steer it back onto the line, across and turned (a step opening jolts it a few degrees).
- *The lining.* Each segment's length the shield's tail goes, the erector sets a ring there: as many segments as go round the bore (5 at 3.12 m), taken first from loose ones within 6 m plus the bore's width of the erector, then from any store on the machine; the ring is a pipe of the bore's size, the segment's length and its thickness (an Extrusion pipe, `ExShape.Pipe`), anchored along the line. Segments short of a ring are taken and that length stays bare (a log line says so). Formed panels can't go in a Storage Volume, so a crew brings segments up behind the machine.
- *Spoil.* As a bucket wheel's: the bin hands its load to a bulk belt or chute linked from its Out (the trailing belt), else drops it a metre behind the Shield's tail (`ConstructCutters.FaceSpout`) into a store there, else as Material Bundles, which fill a tunnel fast.

**What it shows.** Busy while it chews, its look line: `Face Wheel: 3.1 m bore, 0.76 m3/s (0.10 m/s) in dirt, 247 kW - boring - lining: 2 rings on board, 5 Formed Panel (lining 150x240 c40 r0 t20 steel) a ring - 40 stone`, or what keeps it still (no Shield, its Run off, waiting for lining, hard ground, "push its face into the ground"), with "boring, unlined (the roof stands by depth)" below 6 m. The rings are ordinary anchored bodies and the ground goes by `Msg.TerrainDig`, so a joined client sees both with nothing new on the wire: no protocol bump. While it chews the wheel and the erector's ring turn about their axles (`ConstructRender.WorkMove`, 0.6 rad/s), by its store's Busy as a trencher's.

**`--boring-check [--map NAME] [--size CM] [--cover M] [--segments N] [--seconds S] [--slow-ticks MS] [--profile]`** sets a machine (pressed to `--size` across, 300 cm the catalogue parts) in a short held chamber bored level under the Proving Ground's spawn, its crown `--cover` metres down (3), with a bulk belt from its Out back through the shield to a Materials Bin behind it, which a crew empties every 2 s, and `--segments` Lining Segments (40) brought up behind it a ring's worth at a time; powered, it runs for `--seconds`. It prints each 10 s, the steps, rings, spoil, and the worst tick and allocation of the world step. On 2026-12-03 in the 2-core cloud container: the stock machine bored 7.9 m in 300 s (8 steps of 1 m in ground three times as hard as dirt, so at a third of its pace, 5 rings), worst world tick 5.1 ms of the thread's CPU (JIT left out), no allocation in a step without a dig or a ring; with `--segments 0` at 3 m cover it waited, at 10 m it bored on unlined. A pressed 5 m machine (a 5.2 m bore, 743 kW, 7 segments a ring) bored and lined 4 m in 150 s, but ticks reached 11 ms of CPU (239 over 8 ms) while its rams moved it: the cost is the general ground contacts of a big body in a bore (1,656 dug-ground triangles gathered against its pieces in one tick, `ConstructPhysicsContacts`' whole-group gather, which a big footprint on the open ground avoids by going leaf by leaf), not the machine's own step. Terrain brief P (2026-12-03) found that cost was a flat map's dug faces worked out again for every query (`TerrainEdits.CellFaces`, 60% of the construct physics): they are now cached per cell for collision as a planetoid's are (`PhysicsWorld.DugFacesCached`), and the 5 m machine's 90 s run has its physics at 0.7 ms a tick (from 7-8), worst world tick 5.5 ms of CPU, none over 8 ms. Not tried yet: a portal bored into a hillside, a 100 m drive, a joined client's view of the rings, and any of it on the Windows PC.

Choices made (the developer may change them): the wheel's gauge cutters cut 4% wider than the wheel; a step is 1 m whatever the size; the rams set the machine's speed (no thrust force against the face, which the capped row stands for); a ring is one anchored pipe rather than the segments themselves, so a ring can't be taken apart into segments again; the erector reaches loose segments within 6 m plus the bore's width.

## Stockpiles

The store between a pit and its smelters (ore extraction kit, brief I, Sean 2026-12-01; design page "Hoppers, stockpiles, sorters"). Both pieces are loose parts, pressed at any size and placed in the Ship Designer as Catalogue part pieces; the vehicle kit's Militia Stacker is a ready one ("Shipped rigs", below). A stacker is a sized Turret Ring, a Box Boom hinged on it and a bulk belt along the boom to a Stacker Head at its tip; a reclaimer is a Bucket Wheel on the same pieces. The parts (`Source/PartKit/Generators/StockpileParts.cs`, section Stockpiles, in the inventory under Storage and Logistics, Conveyors), each a Press pattern at the end of its die's list (`PressParts.Stockpile.cs`, after the bucket wheel's, `dieFeatures` off), pressed only:

| Part | Die (pattern) | What it is |
| --- | --- | --- |
| Stockpile Pad | Plate (`stockpilepad`, stretched) | A 12 m concrete slab in a steel kerb that holds one material as a heap (`ConstructStockpiles.Heap`): a pyramid at 35 degrees from its middle until it meets the short sides, then a ridge along the long way. It holds its heap's volume at the material's units a cubic metre (`BulkBelts.UnitsPerM3`: 173 m3, 10,373 iron ore on the 12 m pad; a pressed pad holds by its footprint, up to 10 million units). Bulk dropped on it fills it (a Stacker Head, a scoop, a chute, a belt into its Chute in on the +z kerb); a belt or chute from its Chute out (the reclaim feeder under the -z kerb) takes from it. Its corner lamps light and their beacon vanes turn while it changes. Drawn as eight stacked layers in the material's colour. |
| Stacker Head | Housing (`stackerhead`, stretched) | A boom tip's discharge: a hood over a head pulley and a nose chute with rubber curtains. What comes in by its Chute in (-z) drops from its nose onto the pad under it (within 12 m), else as a tipped scoop pours (a bin, the ground as a heap, bundles). Over a full pad, or a pad of another material, it waits ("the pile under it is full"): it never spills past it, and the belt behind it backs up. While it drops the pulley turns, the curtains sway, dust puffs and its lamp lights. |

**Reclaiming** (`ConstructCutters.Reclaim.cs`): a turning Bucket Wheel (or Rim Arcs) whose rim's lower half reaches into a pad's heap takes from the pile at its own rate (0.000374 D^3 m3/s, loose bulk at dirt's rate) into its bin and on as it hands what it cuts (a Ring Chute, a belt). Loose ore slumps into the buckets, so it needs no slew or crowd; it lays no bench cut and the pile doesn't hold the wheel back. A wheel is reclaiming only while its body is awake.

**The Planner Console** (`PlannerExtraction.cs`, `PlannerConsoleRows.Pit`/`OreGaps`): a Line Console's Role has a sixth choice, Extraction (appended to `LineRole`; Auto suggests it for a line with a rig on its Run wires). Its Run wires bring the pit's pieces into the planner's network beside its machines: the rigs (Cutter Chain, Bucket Wheel, Rim Arc, Bucket Ladder Chain, a drill's Rotary Head) and the bulk pieces (Surge Hopper, Belt Sorter, Stockpile Pad, Stacker Head). The Lines tab shows each Extraction line's rigs, their ore a second and how many stall (no power, or a bin full with nowhere to go). The Gaps tab compares, for each ore, what the network's rigs dig against what its smelters take, and names the short side when they differ by more than a tenth: "iron ore 38/s in, smelters take 57/s: the mine is short" with "add a 6 m bucket wheel or a drill", or "the smelters are short, the stockpile fills" with "add a furnace square or another Smelter". A rig's rate is nominal (the wheel's and ladder's laws, a chain's power over dirt's cutting energy, a drill head's rated rate) at the grade of the ore body under it (grade x 100 a cubic metre), so it reads the same on every peer before the rig has cut anything. An ore no rig digs makes a gap only when a smelter's recipe is set to it (a Smelter on Auto could work any). Pit plans (TERRAIN-DIGGING.md "Pit plans") within 400 m of the console are listed under the Lines table with what is dug and left, and an Extraction line names the plan its rigs work in; inside a guarded plan the rigs stop at its floor and walls.

`--stockpile-check [--map NAME] [--seconds S]` runs it headless on the Proving Ground: a head stacking a pad, the full pad's wait, a wheel reclaiming, and a works body's Planner Console with an Extraction line and a Smelter line (its Lines and Gaps rows printed).

Not done yet: the rig rate is nominal, not measured; a wheel reclaiming counts as new ore in the Gaps tab; the Planner Console's Gaps output wire still reads 0; no window pictures were taken.

## Shipped rigs

Terrain brief N (2026-12-03): the digging rigs as ready blueprints, spawned and driven like any vehicle, not only built piece by piece in a check. They are vehicle kit generators (`Source/VehicleKit/Generators/Trencher.cs`, `WheelExcavator.cs`, `Stacker.cs`, `Dragline.cs`), Militia style, written to `Constructs/Blueprints/Militia<Name>1.json` by `--gen-vehicle "Militia <Name>"` and compared by `--gen-vehicles`. The brief asked for Ship Designer designs; the vehicle kit was used instead, since it already builds the Militia Excavator and Road Header through the game's own build rules and checks each one (`VehicleChecks`), and a rig is a ground vehicle with no hull. Each has a seat and its levers wired.

| Rig | What it is | Controls |
| --- | --- | --- |
| Militia Trencher | The Excavator's tracked undercarriage (V8, automatic) with a Small Genset, a Motor Hinge 3x3 Medium on its tail swinging a Trencher Boom (sprocket, Cutter Chain, Nose Idler, Spoil Auger) from level to 75 degrees down. 38 parts, 2.5 t. | W, A, S, D drive it; the lever lowers the boom (forward: down); the red switch runs the chain. Lower the running chain and drive on: the auger throws the spoil beside the trench. |
| Militia Wheel Excavator | A cross girder on two Medium Hub Motors with Medium Bogies (skid steered from the circuit's 1 MW, no engine), a Turret Ring pressed 3.2 m across (`actuator.turretring solid 320x320x200`), the house on a riser, a Motor Hinge Medium luffing a pressed 4 m Box Boom with a Bucket Wheel Hub and the stock 6 m Bucket Wheel, a counter girder with the Medium Genset and its bunker and a Ring Chute (the wheel hands what it cuts to it). 26 parts, 48 t. | Drive from the seat; Q and E slew the house; the lever luffs (25 up to 35 down, forward: down); the switch runs the wheel. |
| Militia Stacker | The Wheel Excavator's machine (`MediumRig`) with a pressed 8 m Box Boom, a Stacker Head under its tip, a Surge Hopper hung beside the counter girder and a bulk belt from the hopper along the boom to the head. It travels with the boom right up. 24 parts, 43 t. | Drive from the seat; Q and E slew; the lever luffs (20 up, 10 down). Pour or tip into the hopper and the head drops it on a Stockpile Pad under its nose. |
| Militia Dragline | A house (a spine of Square Beams) on a Turntable 3x3 Medium hung upside down over a Tub pressed 4 m across (`plate.tub plate 400x25x400`, the 2 m one let a hung bucket tip it), four Small Ballast Slabs over the Tub, two Walking Shoes hung beside the Tub from the front cross beams, two Lattice Booms welded at 45 degrees with a Sheave on the tip, a hoist drum facing up the boom, a drag drum facing forward through a Fairlead hung low under the right front beam (0.8 m over the ground: from the beam's height the drag rope's pull reared the bucket up on its lip), a Small Genset. 32 parts, 6 t. It spawns with a Militia Dragline Bucket (a Dragline Bucket with Tow Eyes on its hoist and right drag sockets, the fairlead's side) hung under the sheave, coupled to both drums. | Four levers beside the seat, each centred to stop: hoist, drag (forward: reel in), slew (right), walk (forward). It walks with its bucket hung or set down. A cast: pay out the hoist and the drag together to set the bucket down under the boom's point, reel in the drag to pull it through the ground (stop short of the Tub), then reel in the hoist while paying the drag out slowly (a free drag lets the bucket swing out under the boom and rock the house). |

**A towed body on ropes** (`ConstructBuild.SpawnOnHooks`): a blueprint with a `tow` and hook hitches but no ball (a dragline's drums) spawns its tow hanging 3 m under its first hook's coupling point (the hoist rope's sheave), and couples each hook to an eye in part order (the hoist drum to the bucket's hoist eye, the drag drum to its drag eye).

**The kit's checks.** `VehicleCheckOptions.HubMotors` (the Wheel Excavator and Stacker) drops the engine and shaft checks for a vehicle driven on Medium Hub Motors from its circuit; the drive and turn runs still happen. The Dragline is checked as a towed body is (no wheels to drive): its walk is the dig rig check's.

`--dig-rig-check [NAME,...] [--map NAME] [--no-client] [--wilds] [--fell]` spawns each rig (the four by default) on Tangle with the wilds off (brief O is theirs), each on its own level ground, seats the host, drives it (W 2 s, S 2 s, each followed by 2 s of Space to brake: let go, a hub-motor rig coasts on at 6 m/s off its spot) and works it, with a joined client watching. Its spots are level ground with the fewest trees within 12 m: Tangle's trunks are solid, and one stopped a 45 t hub-motor rig dead from 7 m/s (the "stalls" of the first runs). On 2026-12-03 (cloud box, three runs): the Trencher drove 4 to 15 m in 4 s, lowered its boom to 75 degrees and cut 17 to 47 dig ops driving on 9 to 16 m; the Wheel Excavator drove 3 to 17 m, luffed 35 degrees down and cut 12 to 22 dig ops into its chute (about 190 units of dirt or sand), Q and E slewing it only a few degrees against its backlog; the Stacker raised its boom and piled 289 to 775 of 1,410 iron ore poured into its hopper on a pad, E slewing it 57 to 138 degrees; the Dragline slewed 60 to 72 degrees in 4 s, walked 1 m in 14 s, dragged its bucket in 2.4 to 4 m and hoisted it 2 m. The client's copy sat within 0.06 m of the host's. The hub-motor rigs failed to drive one way now and then (the Stacker 0.4 m forward in 4 s on one spot while reversing 5.7 m; the Wheel Excavator likewise once) (a tree trunk each time: the spots now keep clear of trees), and a rig spawned on a slope over 10 degrees fails its standing line. Worst host tick after the first spawn's JIT: 7.8 to 16 ms (the spawn itself about 200 ms).

On 2026-12-03 after the fixes (cloud box, every rig in one run): the Dragline walked 0.7 m in 14 s with its bucket hung, tilting at most 10.7 degrees on a slope, set its bucket down, dragged it 2 m through the ground (9 dig ops) and hoisted it out with 89 units of sand; the Wheel Excavator and the Stacker drove 8.6 and 21.8 m in 4 s.

**Trees.** A body of 20 t or more that drives into a trunk fells it (Sean, 2026-12-03: docs/planets/BIOMES.md "Solid trunks"), so the Wheel Excavator, the Stacker and the Dragline's house knock down the trees in their way, and a swinging boom does too; the Trencher (2.5 t) still stops at one. `--fell` stands each driven rig 7 m short of a tree, facing it, before its W drive, and checks that a heavy one felled it and a light one didn't. On 2026-12-03 (cloud box): the Trencher stopped at its tree, the Wheel Excavator (47.9 t) and the Stacker (43.2 t) felled theirs. Before, the Stacker's longer drive had been stopped by a tree beside its spot; with trees falling it coasted 22 m on after its drive, off its spot, so the check now brakes.

Not yet: a felled tree gives no timber and doesn't fall (it vanishes, its stump dug out); a dragline's cast is short (the bucket lands about 6 m out under a 45-degree boom, and is dragged in 2 m before the Tub), so a cast fills a 2 m bucket with 40 to 100 units; the Stacker's house drifts round downhill with no input on a slope of 5 degrees (its turntable doesn't hold); the Wheel Excavator's slew is weak while its wheel has a backlog; tracked and hub-motor rigs sometimes stall on a dug planetoid floor (as the Excavator does, "Road headers"). A window run on Tangle in the container (`--window-shot --map Tangle --no-wilds --net host`, and a second window joined): the host spawned the Trencher through the parts menu, sat and drove it at 5.5 m/s; the host sat in the Dragline and a joined client brought beside it saw it whole (house, ballast, levers, the host in its seat). The dragline's levers weren't worked in a window (that is the check's).
