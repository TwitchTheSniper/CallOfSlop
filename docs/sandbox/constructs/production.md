# Production

Covers refining, extrusion, the Wheel Former, the Press, machine tiers, assembling, build stations. Part of the construct guide: index in ../CONSTRUCTS.md.

## Refining (decision 14)

The step after gathering: raw material goes into production machines, on a base or a big vehicle, and refined material comes
out. Chutes move it between them. [Assembling](#assembling) uses the results. The chain has three steps: raw ore and wood; first tier
materials (a Smelter's metal, copper, gold and glass, a Sawmill's planks and cloth, with stone and sand as they come out of the ground); second tier materials
from a **Foundry**, which mixes two first tier ones.

- **The machines** (`Constructs/Parts/Refining`, attach tool, physics-only). The **Smelter**, the **Sawmill** and the **Foundry** are block machines with no tiers (2026-11-24, [Refiners as block machines](#refiners-as-block-machines)); the Smelter is
  a 2 m Core (3 t, 3 kW) with a hopper on top (its input), a screen and a small glowing hearth on its front and its output bin inside, made bigger by Hearth Blocks welded on its +x side. The **Sawmill** is a 2 m Core (1.5 t, 1.8 kW) with a log bunker on top (its input)
  under a cyclone tower, made bigger by Saw Blocks ([The Sawmill](#the-sawmill)). The **Foundry** is a 2 m Core (3.5 t, 3.5 kW) with two mixer hoppers on top (its mixed input) and a screen and sight glass on its front, made bigger by Crucible Blocks ([The Foundry](#the-foundry)). Any part with `storage.refine` is a machine: its
  `machine` names it in the table, `capacity`, `min` and `max` are the input bin, and `storage.bulk` (material `any`) is the
  output bin. Both bins draw their fill, in the material's colour (all bins now do), and both must hold at least a batch (100).
- **The table** (`Constructs/Refining.json`, format `call-of-slop-refining/1`; `RefiningTable`). Each recipe gives `machine`,
  `input`, `unitsIn`, `output`, `unitsOut`, `seconds` and optionally `minTier`. A machine has one recipe per input material: what is in the input
  picks it. Units are 1 to 100, seconds 0.1 to 600 (at speed 1; work left over from a step carries into the next batch), materials are the names in
  `Recycling.json`. A bad file is refused with the reason (`--check-construct-parts` prints it, `RefiningTable.Problem`) and
  the built-in recipes are used. A part naming a machine with no recipes is refused.

| Machine | In | Out | Seconds a batch | Rate |
| --- | --- | --- | --- | --- |
| Smelter | 2 iron ore | 1 metal | 0.5 | 2 metal/s |
| Smelter | 2 copper ore | 1 copper | 0.6 | 1.7 copper/s |
| Smelter | 4 gold ore | 1 gold | 1.0 | 1 gold/s |
| Smelter | 2 sand | 1 glass | 0.5 | 2 glass/s |
| Sawmill | 1 wood | 2 planks | 0.5 | 4 planks/s |
| Sawmill | 3 planks | 1 cloth | 1.0 | 1 cloth/s |

  Iron ore gives the same `metal` as the Recycler. A drill rig's Rotary Head (10 a second with a 25 cm bit) feeds several bare Smelter Cores (4 ore a second each), or one
  with a 1 x 1 and a few more. A chute moves 10 a second, more with a higher tier machine or a bigger Smelter at either end. The rates are a
  bare Smelter Core's: its squares multiply them ([the numbers](#the-numbers)). No Smelter recipe asks for a tier any more: a bare Core smelts
  copper, gold and levite ore too.
- **The Foundry's recipes** (machine `foundry`). A recipe lists `inputs`, 1 to 4 of `{"material", "units"}`, in place of `input` and `unitsIn`, and all of a machine's recipes
  are one kind or the other: a mixed machine's `RefineMix` makes its input `CStore`'s mixed one. Same material twice, a repeat of the same set, or the two kinds on one machine are refused.
- **Ammunition** (survival start brief F, 2026-12-05). Bulk `ammo` has two Foundry recipes: 1 steel + 1 bronze gives 8, and **1 steel alone gives 3**, so a starter
  base with iron and stone but no copper can keep its turrets and guns fed. Rounds are not pressed. A one-material recipe runs when that material is all the input
  holds; with bronze in too, the recipe that uses both does (`ConstructRefining.MixRecipe`: the first that uses all of what is there and has a whole batch). A
  Foundry set to the bronze recipe (its recipe setting) waits for its bronze instead of working its steel alone. The steel-only row is last in
  `Refining.json`, so saved recipe settings keep their places. The crash start's sidearm reloads from carried bulk ammo too, 10 rounds a unit (docs/story/STARTS.md).
- **Fuel** (the same brief): no recipe makes it. A Gas Compressor set to Fuel turns hydrogen (a Smelter on dirt) into fuel down its pipe, 80 l a unit (flight.md "Gas").

| Second tier | In | Out | Seconds | From tier | Chains |
| --- | --- | --- | --- | --- | --- |
| steel | 2 metal + 1 stone | 2 | 1.0 | 1 | iron, stone |
| concrete | 2 stone + 2 sand | 3 | 0.8 | 1 | stone, sand |
| laminate | 2 planks + 1 glass | 2 | 1.0 | 1 | wood, sand |
| rubber | 2 planks + 1 sand | 1 | 1.0 | 1 | wood, sand |
| bronze | 2 copper + 1 metal | 3 | 1.0 | 2 | copper, iron |
| circuits | 2 copper + 1 gold | 2 | 2.0 | 3 | copper, gold |

- **A mixed input.** Each material keeps its own amount, up to the input's capacity (`CStore.MixMat`, `MixAmount`, at most 8 kinds). A material goes in only if some recipe of the machine's tier uses it and everything already there
  (`ConstructRefining.MixTakes`), so what is in the input picks the recipe: metal alone waits for stone or copper, metal and stone makes steel, and sand then stays in its source ("no recipe mixes it with 3 metal"). Run one chute in for
  each input: a port takes several. A pair runs until one side runs out; what is left of the other waits for its fellow.
- **Materials.** `copper`, `gold` and `planks` are ids 13 to 15, and `steel`, `bronze`, `concrete` and `laminate` 16 to 19 (2.5, 3, 3 and 1 kg a unit; `rubber`, `circuits` and `cloth` were salvage only, and now have recipes). The ceiling is 63 materials
  (`RecyclingTable.MaxMaterials`; the inventory has 64 slots): a material id is a byte on the wire, so only arrays grow. A Sawmill keeps its weight (1 wood to 2 planks); a Smelter's slag is lost.
- **Two bins in one store.** `CStore.Amount` and `Material` are the output, so a chute out, F, a spill and the mass treat a
  machine as any bin, and a machine's own `InAmount` and `InMaterial` are the input. Only `ConstructWorld.Feed` adds to the input,
  and only the step takes from it (when a batch is done, so a batch in hand loses nothing if the power goes or the machine breaks).
  A chute into a machine ends at `Feed`, a chute out starts at the output: there are no separate chute ports.
- **F** tips what you carry into the input, if it takes it and has room, else takes a load of 100 from the output; the output is
  never tipped into and the input never taken from.
- **Refused and blocked.** A chute bringing what the machine has no recipe for, or another material than its input holds, moves
  nothing: it stays in the source, and the look line says so for 4 s after the chute last tried (`CStore.Refused`). A
  partial batch waits for more. An output that holds another material or has no room for a batch stops the machine until a chute or F
  empties it. The look line: "Smelter: in 40/200 iron ore, out 12/400 metal - REFINING iron ore to metal - F: take 12 metal".
  All but the refusal are worked out from the store on either side (`ConstructRefining.StateOf`, `Status`, `Look`).
- **Power and Run.** As the Recycler (`ConstructRecycler.Powered`): in survival it needs a working battery whose links reach it,
  with charge, and draws only while it works. A wire into **Run** holds it off (`ConstructGatherer.HeldOff`): it waits, keeping the
  batch's progress, and draws nothing. The machine reads its own input and power, so it works on an anchored base with no seat.
- **Creative** (`CreativeRecycling`, infinite parts on): no power, and fast but not instant (2026-11-11, proposed): the whole load that
  fits (as many batches as the input holds and the output has room for) is one job, worked at `ConstructRefining.CreativeSpeed` (8) times
  the survival rate and never in under `CreativeMinSteps` (1.5 s), busy meanwhile, so its lamp shows Running; then made at once. The
  Run wire still holds it, the mains still cut it ([Production lines](#production-lines)), and a recipe's input still counts: a wrong material is refused as ever. A logic part wired to Run has no power on a flat battery either, so it holds the machine off.
- **Mass.** Both bins count (`Construct.LoadOf`: one load per part, the two weights added at their shared centre, in a box round
  both), by the usual `LoadChanged` path. `LoadKey` also follows where a load sits, so a batch that keeps its weight still moves
  the centre of mass.
- **Spilling.** A broken machine spills up to six Material Bundles for each bin, of that bin's material.
- **The Smelting Station** blueprint (and the survival start's **Starter Smelter**, the same with a Small Genset): a bare Smelter Core on a Concrete Foundation 4x4 m, and a second slab beside it with a Battery and two Materials Bins, chutes from the first bin into the
  Smelter and from the Smelter to the second. Tip ore or sand into the first bin (or chute it in), take the product from the second.
  A battery of 300 kJ runs a Smelter for 100 s of work: 200 metal. The **Foundry Works** blueprint is the same with a Foundry and two bins feeding it: tip metal into one and stone into the other.
- **Chute ports.** The machines have named ports on their outside, `Chute in` and `Chute out`, both on the +x side, so a chute needn't reach a building's middle. A port takes any number of chutes.
- **Network (protocol 114; 117 for the mixed input).** Bit 4 of a store's flags byte: a machine's input follows (u16 amount, u8 material, u8 refused
  material), only when it holds something or a chute is refused, so other stores cost the same 5 bytes (plus their slots). Bit 64: a mixed input follows (u8 kinds, then u8 material and u16 amount). The job's
  progress is server-only.
- **Performance.** The step (`ConstructRefining.Step`) runs at 10 Hz and looks only at constructs with a machine
  (`Construct.HasRefiner`). A recipe is an array lookup behind a dictionary; nothing allocates.

Code: `Source/Constructs/ConstructRefining.cs` (the step, the look line), `ConstructRefiningTable.cs` (the table), `ConstructStorage.cs`
(`Feed`, the fill box, the bytes). **Self-test**: "Refining" and "Refining network" (`Source/App/SelfTestRefining.cs`).

Choices made (the developer may change them): the numbers above; the input can't be taken back out by hand (run it through, or break the
machine); a machine takes one input material at a time, so a stray unit short of a batch waits for its fellows; a refusal shows on the
machine's look line, not the source bin's; no named chute ports; pipes carry no bulk yet, only chutes do; the Sawmill has no blueprint of
its own.

## Refiners as block machines

The Smelter (2026-11-24; the Foundry and the Sawmill the same day, [The Foundry](#the-foundry), [The Sawmill](#the-sawmill); a Scrap Breaker is to follow) is a block machine with no tiers, as the Assembler
and the Press are: a **Smelter Core** and **Hearth Blocks** welded on its +x side, the blocks cut into square furnaces that all work at
once, and **Casting Beds** past their far edge. Bigger squares pay more than the same blocks in small ones, so a player plans the furnace,
and every peer works the machine out from its parts alone (`MachineBlocks.Squares`, nothing on the wire). Parts by the part kit's
`smelter_parts` (`Source/PartKit/Generators/SmelterParts.cs`, `--gen-parts smelter_parts`): fix it, not its files.

- **Smelter Core** (`Smelter.json`, the old name and file, tier 1): 2 x 2 x 2 m, 3 t, 6,000 hp, 3 kW. Its hopper on top is **Chute in**,
  **Chute out** is on its free -x side, ports drawn by `MachineLook.Port`; a screen and a small glowing hearth on its front (-z); nothing
  moves. Its `machineBlock` says `"role": "core"`, `"squares": true`, `maxCells` 50, `maxSide` 10, and its `storage.refine` gives the bins
  at x1 (`"bin"` 200, `"outBin"` 400) and the most they grow to (`capacity` 30,000 in, the bulk's 60,000 out).
- **Hearth Block** (`HearthBlock.json`): 2 x 2 x 3 m, 2.6 t, no power of its own, sockets on all four sides and the bottom. Alone (a 1 x 1)
  it is a small furnace: a stub stack, a glowing door and a taphole. In a square of 2 x 2 or more (`MachineBlocks.Merged`, bit 0x80 of
  `Construct.BlockJoined`) its `"alone"` boxes hide and its `"merged"` boxes draw: a charge door each, and the faces between blocks of one
  square lose their dressing (`"seam"`), so a square reads as one furnace.
- **Casting Bed** (`CastingBed.json`): an end piece of the smelter family, 2 x 2 m and 0.5 m tall, sand in steel kerbs with a sow and pig
  moulds. Its pigs glow on each tap and cool to grey. One just past a square's far (+x) edge is that row's bed (`CMachineSquare.Ends`).
- **Recipes** (Assembler, `Assembling.cs`'s Tail): the Core keeps its row; Hearth Block 320 concrete and 140 steel, Casting Bed 90
  concrete and 80 steel.

### The rule

Every Hearth Block on the Core's own layer at cell x 1 or more (the Core is cell 0, 0) works. The cells are cut into full n x n squares,
n 1 to 5 (`MachineBlocks.MaxSquare`), by the **best** split, not a greedy one: of every way to cover the blocks with squares, the one with
the highest rate (`BestSplit`; past its memo of 65,536 states, largest square first, with a `[blocks]` line in the log). The scan runs its
outer loop along the patch's longer side (x on a tie), so the search's frontier is the short side: about 1,100 states for 50 cells, where a
3 x 16 strip scanned across took 70,000; the order comes from the bounds, so every peer splits alike. The list is largest first, then nearest
the Core. Each square
of side n adds n x n (4 + n) to four times the rate, so a 3 x 3 (x16.75) beats nine 1 x 1s (x12.25), and a 2 x 2 beside it is its own
furnace. **Several squares** are fine and all work at once; they need not touch the Core, only its blocks.

- **Rate** r = R4 / 4, R4 = 4 + the sum over squares of whole cells x (4 + n): the Core's own hearth is 1. Work and the bins go x r (the
  bins up to the file's capacities), power is one 3 kW share for the Core and each whole cell, and a chute's load is ceil(10 r) a second,
  eight times that in creative so one chute keeps up (`ConstructRefining.RefineOf`, `Sized`, `ChuteLoadOf`; every reader of a refiner's
  rate, bins, load or power goes through `RefineOf`).
- **Do nothing** (the look line says how many and why): a block stacked on another, one off the Core's +x side, and blocks past 50 cells.
  A **wrecked** block keeps its place in the split, so the squares don't change, and adds nothing until it is mended. A block taken away
  splits the rest again; an input or output over its new size takes no more until it is below it.
- **Look line and screen**: "Smelter: in 120/1400 iron ore, out 30/2800 metal - REFINING iron ore to metal - furnaces 2x2: speed x7 - 4 more
  beside the 2x2 fill a 3x3" (the fewest blocks that fill the next size round the largest square, counting cells other squares hold);
  its screen says "Speed x7: 2x2". A bare Core says "speed x1: weld its blocks on its +x side", and the size text names wrecked
  blocks, blocks that do nothing (off its +x side, stacked, or past its 50: only blocks that can work count to the 50) (`ConstructRefining.SizeText`,
  `MachineBlocks.SquaresText`). `--machine-blocks` prints each Core's squares as `[NxN at x,z, whole, ends bits]`.

### The numbers

| Furnaces | Rate | Power | Input bin | Output bin | Chute a second (creative) | Blocks, mass |
| --- | --- | --- | --- | --- | --- | --- |
| bare Core | x1 | 3 kW | 200 | 400 | 10 (80) | 0, 3 t |
| 1x1 | x2.25 | 6 kW | 450 | 900 | 23 (184) | 1, 5.6 t |
| 2x2 | x7 | 15 kW | 1,400 | 2,800 | 70 (560) | 4, 13.4 t |
| 3x3 | x16.75 | 30 kW | 3,350 | 6,700 | 168 (1,344) | 9, 26.4 t |
| 3x3, 2x2, 1x1 | x24 | 45 kW | 4,800 | 9,600 | 240 (1,920) | 14, 39.4 t |
| 4x4 | x33 | 51 kW | 6,600 | 13,200 | 330 (2,640) | 16, 44.6 t |
| 5x5 | x57.25 | 78 kW | 11,450 | 22,900 | 573 (4,584) | 25, 68 t |
| 2 x 5x5 (50 cells) | x113.5 | 153 kW | 22,700 | 45,400 | 1,135 (9,080) | 50, 133 t |

A bare Core makes 2 metal a second, a 2 x 2 14, a 5 x 5 about 115. The old tiers (Workshop to Plasma, x2 to x16) sit between these.

### Where the works go

What joins the squares is drawn and burns, not built: `SmelterWorks` places it, `SmelterRender` draws it and `SmelterWorks.AddHazards`
burns by it, every peer alike, all in the Core's frame. The front is -z (the Core's screen side).

- **The runner.** One line 0.45 m in front of the frontmost square. Each square's **taphole** is in the column of its front row nearest its
  middle whose cells down to that line are free (none free: it taps into a covered launder, not drawn), with a spur out to the line. The
  runner ends at the Casting Bed nearest the front line (the furthest along x of those), with a short lip into its sow; with no bed it ends
  past the last square's far edge. Each square taps every 4 + n s on its own clock: a glow runs down its spur and the line into the bed,
  sparks fly, and the bed's pigs glow and cool to grey in 3 s.
- **Stacks.** Each square of 2 or more has a row of collared stacks along its back row, one for each column, their tops 1 + n m over the
  furnace top (a 1 x 1 is a lone block: its own stub stack), smoking while it works.
- **The charging belt** leaves the Core's hopper spout up onto the tops along the Core's row, as far as the furthest square, its rollers
  turning and ore riding it; a square off that row gets a cross belt from it on the cell joint by its middle (stacks stand on the column
  middles). A belt over an empty cell stands on a post.
- **The hot-blast main** runs along each square's front at 2.62 m over its free front columns, a tuyere down into each, and rises over the
  roof at its -x end (the stoves' duct).
- **Burns.** While a Smelter works (powered, busy, not held), the band in front of each square's charge doors, the runner's spurs, line and
  lip and every Casting Bed are hot (`world.Hazards`, as the Assemblers' welding: 1 damage a tick, at most 60 boxes in all). A bare Core
  burns no one: its hearth is behind a door. A HOT plate on the Hearth Block and the Casting Bed says so.
- **Cost.** All of it is worked out from the squares each frame and tick, allocating nothing; drawn spans are culled past 150 m.

**The wire.** Part ids moved (protocol 452); nothing else is new: the blocks' joins and the squares are each peer's own. Saves keep
working: "Workshop Smelter" to "Plasma Smelter" load as the Smelter Core (`ConstructParts.Renamed`), and a saved recipe choice keeps its
recipe (`ConstructRefining.SavedRecipe`). **Self-test**: "Machine tier looks", "Refining", "Refining network" (a Hearth Block welded on the
host reaches the client's look line), "Gathering" (`SelfTestMachineTiers.cs`: a bare Core, a 1 x 1 and a 2 x 2 at x1, x2.25 and x7; a
wrecked block), "Display screens", "Assembling".

### The Foundry

The Foundry (2026-11-24) is a block machine on the same rule as the Smelter: the same best split, R4, power shares, bins, chute load and
next-size hint, one recipe at a time, and all of its mixes (ammo, steel, concrete, laminate, rubber, bronze, circuits) at the Core; the
Foundry's tiers and its recipe gates are gone. Parts by the part kit's `foundry_parts` (`Source/PartKit/Generators/FoundryParts.cs`).

- **Foundry Core** (`Foundry.json`, the old name and file, tier 1): 2 x 2 x 2 m, 3.5 t, 3.5 kW. Its two mixer hoppers on top take the
  **Chute in** (on the manifold between them), **Chute out** is on its free -x side, a screen and a sight glass on its front (-z); nothing
  moves but the mixers' paddles. Alone it is the old tier 1: 2 steel a second.
- **Crucible Block** (`CrucibleBlock.json`): 2 x 2 m, a 1.6 m pit frame, 3 t, sockets on all four sides and the bottom. Alone (a 1 x 1)
  it carries its own small crucible on trunnions (`"work": "hinge"` boxes, tipping 30 degrees toward the front on the square's clock, its steel shell
  widening to the rim) with a glowing melt; in a square of 2 or more the faces between its blocks lose their dressing and one crucible 2n - 0.4 m across is drawn over
  the square.
- **Mould Line** (`MouldLine.json`): an end piece of the foundry family, 2 x 2 m and 1 m tall, eight sand moulds on a roller deck. Its
  moulds take the colour of what the Foundry makes as each pour reaches them. Looks only.
- **Recipes** (`Assembling.cs`'s Tail, at the end of AfterCloche): Crucible Block 380 steel and 250 concrete (about 0.85 of the Core's 745
  units), Mould Line 110 steel and 30
  concrete.

| Squares | Rate | Power | Input bin | Output bin | Blocks, mass |
| --- | --- | --- | --- | --- | --- |
| bare Core | x1 | 3.5 kW | 200 | 400 | 0, 3.5 t |
| 1x1 | x2.25 | 7 kW | 450 | 900 | 1, 6.5 t |
| 2x2 | x7 | 17.5 kW | 1,400 | 2,800 | 4, 15.5 t |
| 3x3, 2x2, 1x1 | x24 | 52.5 kW | 4,800 | 9,600 | 14, 45.5 t |
| 5x5 | x57.25 | 91 kW | 11,450 | 22,900 | 25, 78.5 t |

**Where the works go** (`FoundryWorks` places them, `FoundryRender` draws them, `FoundryWorks.AddHazards` burns by them, in the Core's
frame, allocating nothing; culled past 150 m):

- **Crucibles.** One over each square's middle, 2n - 0.4 m across at the rim and 0.96 + 0.6 (n - 1) m tall, a steel shell in three
  courses widening about 15% to the rim with dark bands over the joints, a crust round the melt. It hangs on trunnions along x on two
  A-frame stands in the square's 0.2 m margin (a sector gear and motor on the +x one). Each tips toward the front on its own clock (a
  cycle of 7 + n s from its corner cell: 1.5 s up, 1.5 + 0.4n s pouring, 1.5 s back) by 30 / sqrt(n) degrees, and stands high enough on
  its trunnions that the tipped shell clears the pit's top by 5 cm (`FoundryWorks.Bottom`: 1.98 m on a 1 x 1, 2.71 m on a 5 x 5); its
  spout is long enough that the tipped lip is over the launder's middle (`Spout`). It pours a stream in the colour of the melt (the
  output's colour while the bin holds any, else the recipe it works, set or picked by its input; iron grey before any).
- **The launder.** One trough on trestles 0.3 m in front of the frontmost square, from the first crucible's lip to the Mould Line nearest
  the front (the furthest along x of those), with a lip into its first mould; with no Mould Line it ends in a ladle past the last square.
  A square behind another pours by a spur when the cells in front of its middle are free, else into a covered launder (not drawn). The
  launder glows from the first pouring lip on, and the moulds fill one by one in the output's colour.
- **The hood.** One hood on four posts over the whole bed and its Mould Lines, its eaves at the biggest square's n + 3 m, three stepped
  courses of plated steel (the top one sooted) with a steel batten and bolts along their edges, a ridge vent, a hazard fascia on the front
  eave and gutters, all on Base steel posts and braces, and one collared stack to 12 m that smokes while it works.
- **Burns.** While a Foundry works, each open square's pour and spur, the launder and its lip and every Mould Line are hot (the Smelter's
  `world.Hazards` and cap). A bare Core burns no one: its melt is behind the sight glass.

**The wire.** Part ids moved (protocol 453). Saves keep working: "Workshop Foundry" to "Plasma Foundry" load as the Foundry Core
(`ConstructParts.Renamed`), and a saved recipe keeps its recipe (each old tier's list was a start of the full one). **Self-test**:
"Machine tier looks", "Refining", "Assembling", "Display screens".

### The Sawmill

The Sawmill (2026-11-24) is a block machine on the same rule as the Smelter and the Foundry: the same best split, R4, power shares, bins,
chute load and next-size hint, and both of its recipes (wood to planks, planks to cloth) at the Core; the Sawmill's tiers are gone (it had
no recipe gates). Parts by the part kit's `sawmill_parts` (`Source/PartKit/Generators/SawmillParts.cs`, `--gen-parts sawmill_parts`).

- **Sawmill Core** (`Sawmill.json`, the old name and file, tier 1): 2 x 2 x 2 m, 1.5 t, 1.8 kW. A log bunker on top takes the **Chute in**
  (on its mouth, 2.72 m up), **Chute out** is on its free -x side, the screen on its front (-z), a sawdust hatch and a CUT HAZARD plate
  beside it. A static cyclone tower stands on it to 7.6 m (cone, barrel, outlet and rain cap, a rotary valve and drop pipe, the inlet stub
  the ducts come to); nothing on it moves. Alone it is the old tier 1: 4 planks a second.
- **Saw Block** (`SawBlock.json`): 2 x 2 m, a 1 m bed under a tread plate deck, 1.2 t, sockets on all four sides and the bottom. Alone (a
  1 x 1) it carries its own small band mill: a column with its upper wheel (`"work": "spin"` boxes about x), the band's runs and their
  guards, and a carriage on two rails with a log on it that strokes along x through the band (`"work": "stroke"`, travel 1 m). In a
  square of 2 or more the faces between its blocks lose their dressing and one bigger band mill is drawn over the square.
- **Plank Stacker** (`PlankStacker.json`): an end piece of the sawmill family, 2 x 2 m, a roller table with four stakes. Its pile of
  boards grows while the mill works and clears when it is full. Looks only.
- **Recipes** (`Assembling.cs`'s Tail, at the end of AfterCloche): Saw Block 190 steel, 40 concrete and 40 rubber (about 0.85 of the
  Core's units), Plank Stacker 50 steel and 20 concrete.

| Squares | Rate | Planks | Power | Input bin | Output bin | Blocks, mass |
| --- | --- | --- | --- | --- | --- | --- |
| bare Core | x1 | 4/s | 1.8 kW | 200 | 400 | 0, 1.5 t |
| 1x1 | x2.25 | 9/s | 3.6 kW | 450 | 900 | 1, 2.7 t |
| 2x2 | x7 | 28/s | 9 kW | 1,400 | 2,800 | 4, 6.3 t |
| 3x3, 2x2, 1x1 | x24 | 96/s | 27 kW | 4,800 | 9,600 | 14, 18.3 t |
| 5x5 | x57.25 | 229/s | 46.8 kW | 11,450 | 22,900 | 25, 31.5 t |

Cloth goes at a quarter of the planks' rate (1 a second bare).

**Where the works go** (`SawmillWorks` places them, `SawmillRender` draws them, `SawmillWorks.AddHazards` cuts by them, in the Core's
frame, allocating nothing; culled past 150 m):

- **Band mills.** One headrig over each square: from front to back (z), the log on its carriage, the band's cutting run (which takes a
  board off the log's front), its back run behind a guard and the column, 3 + n m tall, with the upper wheel (radius 0.35 + 0.15n m, its
  axle along x) on two arms over the log; the lower wheel is in the pit under the deck. The wheels and the band's teeth run while it
  works. A bigger square takes a longer, thicker log (n - 0.2 m long, radius 0.2 + 0.1n m).
- **Carriages.** Each square's carriage rides two rails along x behind the band on its own clock (a cycle of 4 + n s from its corner
  cell): 0.7 of it through the band, slowly (the cut), 0.2 back, then a pause while the log is set. It carries bolsters, knees, dogs and a
  setworks box; at every pose neither it nor its log meets the column, the arms, the guide or the back run (`SawmillWorks` lays them out
  so).
- **The log deck.** Behind each column of a square of 2 or more, up to three logs waiting on skids.
- **The plank chain.** One chain bed on trestles 0.35 m in front of the frontmost square, from the first square to the Plank Stacker
  nearest the front (the furthest along x of those); with no Stacker it ends in a stop past the last square. A square behind another
  sends its boards by a transfer when the cells in front of its middle are free, else under a covered way (not drawn). Boards ride the
  chain while it works, in the output's colour.
- **The sawdust duct.** A duct rises from each headrig's top to one trunk along x over the Core's row (over every headrig, at least the
  cyclone's inlet at 6.4 m) and into the cyclone.
- **Cuts.** While a Sawmill works, each square's band (deck to upper wheel) and its carriage's path with the log on it cut a player in
  them (the Smelter's `world.Hazards` and cap; a 1 x 1's too). A bare Core cuts no one.

**The wire.** Part ids moved (protocol 457). Saves keep working: "Workshop Sawmill" to "Plasma Sawmill" load as the Sawmill Core
(`ConstructParts.Renamed`), and a saved recipe keeps its recipe (both were open at every tier). Its ports moved: the Chute in is on the
bunker's mouth on top and the Chute out on the -x side, so a saved chute is laid again to the new ports. **Self-test**: "Machine tier
looks", "Refining", "Assembling", "Gathering".

### The Scrap Breaker

The Scrap Breaker (2026-11-24) is the Recycler on the block system, beside it: the Recycler stays as it is. Same rule as the refiners
above (best split, R4, power share, chute load, next-size hint), with wrecks in place of ore. Parts by the part kit's `breaker_parts`
(`Source/PartKit/Generators/BreakerParts.cs`); the rule is `BreakerWorks`, the take-in `ConstructRecycler.TakeIn`, the drawing
`BreakerRender`, the hurt `BreakerWorks.AddHazards`.

- **Breaker Core** (`Storage/BreakerCore.json`): 2 x 2 x 2 m, 1 t, 0.6 kW, olive like the Recycler. Its own 1.6 m mouth on top (grizzly
  bars over the throat, a white rim with hazard paint at the front), the bin inside, **Chute out** on its -x side (`MachineLook.Port`), the
  screen on its front (-z), a belt hatch under it where the collecting belt comes in, gauges, a mains box, a KEEP CLEAR plate. Nothing on
  it moves. Alone it is a Recycler that takes a wreck bigger than its bin (below).
- **Shredder Block** (`Storage/ShredderBlock.json`): 2 x 2 m, 2 t, a pit 0.3 m up to a 2 m rim, sockets on all four sides and the bottom,
  welded on the Core's +x side. Alone (a 1 x 1) it carries its own small twin rotors, bearings, drive guard and motor and a belt under
  them; in a square of 2 or more the faces between its blocks lose their dressing and one pair of rotors runs across the square.
- **Recipes** (`Assembling.cs`'s Tail, at the end of AfterCloche): Breaker Core 260 steel, 4 Gear Sets, 3 Wiring Looms; Shredder Block
  600 steel, 6 Gear Sets.
- **The mouth is the whole bed**: the Core's own intake and every square's top, up to 3.6 m over the floor (`BreakerWorks.InMouth`). A
  wreck (a single wrecked part, let go: `ConstructRecycler.Feedable`) is taken in when its middle is over any of them, the far squares too.
- **The job**: one wreck at a time, `min(15, 2 + 0.04 kg)` s for each 600 units of its yield (never less than one), over the rate r
  (`BreakerWorks.JobTicks`): a bare Core works at the Recycler's speed. The yield is the Recycler's (`RecyclingTable.YieldOf`). A wreck
  bigger than the bin goes into an empty bin and the rest waits in the job until a chute empties it (the Recycler takes only what fits
  whole). Creative: instant, unpowered, as the Recycler.
- **Bin**: 600 x r units, at most 60,000 (`Storage.recycler.bin`, `ConstructRefining.RefineOf`). Power: 0.6 kW times the square system's
  share, only while it works.

| Squares | Rate | Bin | Blocks, mass | A 2 t wreck (1,000 metal) |
| --- | --- | --- | --- | --- |
| bare Core | x1 | 600 | 0, 1 t | 25 s |
| 1x1 | x2.25 | 1,350 | 1, 3 t | 11.1 s |
| 2x2 | x7 | 4,200 | 4, 9 t | 3.6 s |
| 2x2, 1x1 (Production Showcase) | x8.25 | 4,950 | 5, 11 t | 3.0 s |
| 3x3, 2x2, 1x1 | x24 | 14,400 | 14, 29 t | 1.1 s |
| 4x4 | x33 | 19,800 | 16, 33 t | 0.8 s |

**What is drawn** (`BreakerRender`, in the Core's frame, allocating nothing): each square's two toothed rotors along x (drum radius
0.25 + 0.05n m, counter-turning while it works, a 1 x 1's too) with bearings, gearbox, motor and guard; a belt along z under them to the
square's front; one collecting belt along the bed's front into the Core's belt hatch; a funnel skirt round the bed's outer edges (a tilted
plate per cell edge, flaring 0.55 m out and 0.6 m up, hazard paint on its lip). The wreck being broken is drawn on the square it landed on,
sinking into the rotors and squashing as the job goes (a draw offset only: its body is gone). **Hurt**: while it works, a box over each
square from under its rotors to a metre over the rim hurts a player in it (the Smelter's `world.Hazards` and cap). The Core's own mouth
hurts no one.

**The wire** (protocol 461): a Breaker's store sends the wreck's def (`WriteDef`) and the cell it landed on, under the store's second flags
byte's last bit (128). It isn't saved: a world loaded mid-job finishes the job but draws no wreck. **Self-test**: "Salvage haul",
"Refining", "Assembling".

## Grow beds

Hydroponics (Karl, 2026-11-22: the Cloche is the farmers' hydroponics ship, "it requires water to function"). A storage part with a
`storage.grow` block (`{"units": 4, "seconds": 120, "litres": 3}`) on a bin that names its material (`"bulk": {"material": "produce", ...}`)
grows a crop of `units` every `seconds` while it has power and its construct's Fluid Tanks hold `litres` of water; the crop's water comes
off whatever working tanks hold water, tank by tank, as the crop is made (a bed is plumbed into its craft: no pipe is laid to it). It
draws its `power` only while it grows; a wire into Run holds it off. A crop half grown waits through no water or no power and loses
nothing. Chutes and F take the crop out; nothing goes in (no chute in, F never tips). `ConstructGrowing.cs`, at 10 Hz on bodies with a
grow bed; its stall (no water, full, no power) rides the store's `Blocked` byte, so the look line is the same on a client:
`Cloche Grow Bed: 12/200 produce - growing produce (4 every 2 min, 3 l water each); 107967 l water aboard`.

- **Produce** is a bulk material (Recycling.json, the last id; 0.5 kg a unit, a crate's shape, 0.5 a unit in trade: Crew/Stations.json).
  Nothing eats it yet, and no market buys it by name.
- **Water** in the game today comes only from what a tank is filled with: a blueprint's `"config": {"fluid": "water", "fill": 100}`, the
  Building Station's fill stage, a pipe or hose from another tank, or creative's settings. There is no world source of water yet.
- The Cloche's growers: 19 Cloche Grow Racks (6 every 2 min, 5 l, 1.5 kW), 20 Cloche Grow Beds (4 every 2 min, 3 l, 600 W) and 20
  Cloche Seed Beds (2 every 90 s, 1.5 l, 400 W), on 108 kl of water in its four flank tanks: about 100 l a minute, some 18 hours of
  growing on a full load.

## Extrusion

The developer's mothership loop: a machine that makes long pieces to length, for building panels, frames and shapes. An
**Extruder** pushes bulk material through a die; what comes out is a real, parametric piece; a signal into its **Cut** input, or
its Cut every length, parts it off at the die. Code: `Source/Constructs/ConstructExtrusion.cs` (the pieces), `ConstructExtruder.cs` (the machines),
`ConstructExtrusionTable.cs` (`Constructs/Extrusion.json`). The parts and the Extruder Line blueprint come from `tools/constructs/extrusion_parts.py`.
Self-test: "Extruder", "Extruder network" (`Source/App/SelfTestExtruder.cs`).

- **A piece** is a cross-section swept along a length: an 8 by 8 cell grid (a u64: bit y * 8 + x), a width and height (0.1 to 32 m),
  a length (0.05 to 192 m, in 5 cm steps, so both the 0.1 m and 0.25 m lattices can be hit) and a material. That is all it is
  (`ExtrusionKey`). The grid is meshed into at most 16 solid boxes, the same way on every machine; a solid bar is one box, an
  I-beam three. Presets: Solid bar, Plate, Wall (a skin each side on three studs), Hollow box, I-beam, C-channel, L-angle, T-bar, Cross;
  Custom is the panel's own grid. A section must be connected and mesh into 16 boxes; each refusal says why.
- **Round and Pipe** (the Profile's last two choices). The key's `Shape` is `Round` or `Pipe`, with no grid: Width is the diameter (`W` and `H` both hold it,
  and the die must take it both ways) and a Pipe's **Pipe wall** setting is `Wall`, in cm, 1 to 200, always leaving a 5 cm bore. Mass, health and material use follow the real
  area. **Collision.** A finished Round is a convex hull of its drawn fourteen-sided prism over three hidden boxes; while it grows it is the boxes, since a hull is made once and
  a growing piece is a new def four times a second. A Pipe is 32 hidden boxes round the bore, `ColliderBoxes` set so the tube's outer hull is not made: the bore is open to rays,
  bodies and players, who can walk inside a big one. Boxes don't turn, so the ring is stepped: true on the axes, about 9 % of the radius proud of the circle and into the bore on the diagonals. **Sockets.**
  `base` and `tip` in the middle of each end (a pipe's stand in the bore's air: a weld to them is a weld to the end), and the four faces at the same stations, at the compass points of the round.
  **For later machines.** The key holds all a die needs to read a piece: `Shape`, `W`, `H`, `Wall`, `Mask`, `L`, `Material`.
- **Sheet** (the Profile's last choice, after the foils; factory gap 3, Sean 2026-11-21: a Sheet profile on the Extruder rather than a Rolling Mill).
  A plate for a Panel Former's blank: a key of `Shape` Section with the solid mask (`solid`), `W` its width (0.1 to 32 m, 5 cm steps, up to the die's
  width) and `H` its thickness, 1 to 10 cm in whole centimetres (`Extrusion.MinSheetCm`, `SheetMaxCm`; `Extrusion.IsSheet`). It is the only section
  thinner than `MinSectionCm` (10 cm). The thickness is the machine's **Wall / sheet** setting (a Pipe's wall shares it; Height's 5 cm step can't hold
  a centimetre); the recipe picker's Sheet tile shows a Thickness stepper. A Line Console's bill line takes Sheet the same way. Its name stays
  `Extrusion solid 400x3x500 steel`; its look line says "Sheet 4 m wide, 3 cm thick". A chained Panel Former order still asks for 10 cm sheet
  (`ConstructLogisticsPlan.SheetThickCm`) until the former takes sized blanks.
- **A piece is a real part.** `Extrusion.Def(key)` makes a `ConstructPartDef` the first time a key is asked for and keeps it: ids from
  `Extrusion.RuntimeBase` (0x4000), resolved by `ConstructParts.Def`, never sent. So `Rebuild`, split, join, the renderer, rays, player
  blocking, ghosts, joins, damage and paint read a piece's boxes, sockets, mass and health as they read any part's, with no second path.
  `ConstructParts.All` doesn't list them, so menus, racks and part sweeps see only the files. Bounds are the real section's; collision
  and hits are its solid boxes through `Construct.SolidCount/SolidBox`.
- **Numbers.** `Constructs/Extrusion.json` by material: `unitsPerM3` (mass is that at the material's `kgPerUnit`, so a piece weighs what
  went in), `healthPerM3`, `armourPerCm` of its thinnest wall up to `maxArmour`, and `class` (salvage, hits, burning). A row may name a
  material Recycling.json doesn't have yet (steel, concrete): it is simply not usable until it does. Metal: 200 units/m3, 400 kg/m3.
- **Sockets.** A finished piece has `base` and `tip`, and four faces (`+x0`, `-x0`, `+y0`, `-y0`...) at up to nine stations about 1 m
  apart (further on a long piece), 38 at most, each on the outermost cell of that side nearest the middle. Point and freeform attachments reach everywhere else. A
  piece is physics-only ("extruded"): attach tool, physics gun, cargo volumes.
- **The Extruder** (`Constructs/Parts/Extrusion/Extruder.json`, `storage.extrude`; on the block system since 2026-11-21, Sean: "production machines
  without size classes", design page drawing 15): an **Extruder Core**, a 2 x 2 m face 1.5 m deep, with a bin (`any`, 32,000) and its own 0.5 m die
  low on its +z face, 0.2 m/s, 900 W while it runs. Material comes by chute or F; Run and power as a [production machine](#refining-decision-14)
  (`ConstructGatherer.HeldOff`, `ConstructRecycler.Powered`; creative needs no power but still needs material). Its output wire is the length so far,
  in metres. Configure tool: Profile, Width, Height, Wall / sheet, Cut every, and the cell grid (four `mask` settings drawn as one grid: click a cell and
  what is shown becomes Custom; a Round or a Pipe shows on it too). A change of setting is for the next piece; the panel previews the section on the die.
  The four size classes, Die Frames and Die Extensions are gone, with no compatibility kept (tools/MIGRATING.md).
- **Die Blocks** (`Die Block.json`, `"machineBlock": {"family": "extruder", "role": "block", "plane": "face"}`; MachineBlocks.cs,
  `ConstructExtruderGrowth.cs`). One 2 x 2 m cell of die, 4 m deep (its die tile, container slice, heater and ram). Weld the first to the Core's
  `+x` socket, beside it and flush with its die face, and more beside, above or below that one. The die is the largest full rectangle of blocks that
  holds one welded to the Core, at most 16 x 16 blocks (32 m, `Extrusion.MaxSectionCm`) and 128 blocks; blocks outside it idle, and a block turned off
  the Core's lattice isn't part of the machine. The section is centred across the die and runs 2 cm over its foot onto the Run-out Tables, or with none at the Core's own die's foot, where its conveyor takes it (`ConstructExtruder.PieceY`; Sean 2026-11-21: the piece comes out at the bottom, onto the Run-out Tables). Each block in the die adds 6 kN of push
  (`blockPush`) and 900 W of draw (`blockPower`), so the speed is the same at any size and throughput grows with the die's area. A block's flanges on a
  side are seam boxes, not drawn while a block of the same machine is welded there, so a bank reads as one die plate in one frame (looks pass, Sean
  2026-11-21, design drawings 10, 11 and 14): a tie rod and its nuts in each corner only at the machine's corners (`"seam"` naming both faces; a
  `"seamFill"` fills the corner's notch where a block is welded), sides and top sunk into panels between ribs (a `"seamFill"` closes a panel where a block is welded), oil lines down its right side, heater bands on its outer sides and top, a shear across
  the bottom row, a hazard edge at its foot, and a bank of rams behind (`"work": "ram"`) that slide in as the piece grows and come back each metre. The
  Core's own shear (`"work": "shear"`) drops as each new piece starts; its fume stack smokes and its feed screw turns; a Run-out Table's rollers turn
  while the Extruder it serves works (`ConstructExtruder.TableMachine`). A block's work boxes show its Core's work. Each block keeps its
  own collision and health: a broken one leaves the die at the next rebuild. A piece off a block's die still hands off to the Core's `Piece out`
  conveyor (a conveyor takes at most 2 m, so a wide die's pieces go on Run-out Tables, pads or the crane).
- **The billet press** (Sean, 2026-11-24: the Extruder Lab's direct billet press with the silo tower Core, approved as v12; https://claude.ai/artifact/29CuAK9qB1fhuhhkGRUtXF,
  model `lab-machines/extruder.js` in the project files). The Extruder Core carries a silo tower over its hopper (look boxes only, no collision: legs, bands, a capped top
  with the fume stack, a ladder up its +z side from the cabinet's top, a level glass down its -x side lit to the bin's level). On Die Blocks it is a direct billet press,
  drawn over the die's rectangle by `ExtruderRender.cs` (the press's frame and container enclose the Die Blocks' bodies; only a block's die face details and the ram housing behind it are
  `"bare"`, drawn only while it is no machine's cell, so ghosts, stores, paint, a far die and an idle block still show the blocks): a front platen with the die plate and the glowing aperture, a cylinder
  platen about 9 m behind the die face with the main and side cylinders, four chrome tie bars, a fixed long container on floor rails from the front platen back to the ram's
  rest face, a ram whose long push bar keeps its head out of the container, a heated feed throat over the container's back end with a sight glass and a slide gate, the chute
  to it from the silo's wall aimed at the silo's axis, a butt shear parked over the die, a hot saw on a trolley riding a beam across the line (its posts clear of the parked
  blade and hood), and a puller carriage on its own rail along the tables' +x side whose hinged arm holds a pad (the section's size, at most 1.2 x 0.9 m) on the piece's nose
  at the section's mid height. It runs as one (`ConstructExtruderPress.cs`): each piece is a charge, **Fill charge** (the bin must hold material), **Load**, **Upset**,
  **Extruding** (the ram's travel follows the piece's length against its cut length), **Saw** (when the piece is due off; the cut lands as the saw finishes, a Cut signal is
  kept until then, and a press's chute takes the piece only once the saw is through: `DueOff`), **Ram back**. The step is the store's `Blocked` byte (`PressPhase`, on the wire and in saves), each step's seconds part data (`storage.extrude.press`:
  5, 3, 1.5, 3 and 2 s, the Lab's), so a block Extruder spends 14.5 s a piece besides growing it. A run of one piece on orders comes off one charge
  (Sean, 2026-11-30): when the order piece sawn off is the same as the head order's and the container still holds its material, the bar runs on through the
  die and the saw cuts the next one off, with no ram back or fill (`RunsOn`; about 3-4 s a 5 cm Bearing blank). Run held, no power or no orders stop the steps where they stand. A Core on
  its own die is no press: it runs on as before (the presses' feed Extruders on the Zero Day works). The press is drawn only (no collision past the blocks), and it reaches
  about 6 m further back than the blocks did. Not tried: a joined client's view, a die taller than two blocks.
- **Run-out Tables** (`"runOut": 8`): one roller bed, 2 m wide and 8 m long, on the Core's or any block's `outBed` socket (kind `runOut`: nothing else
  fits), the next on the last one's far end; lay them side by side under a wide die. The longest piece is the Core's 16 m, or out to the farthest
  table's end, up to 192 m (`growLength`, `Extrusion.MaxLengthCm`). A table's top is level with the machine's foot, so a block machine stands on
  Foundations and its tables on the ground in front. The step walks the tables only within 1 m of the plain cap.
  **Inline into a roller run** (Sean 2026-11-21: extruders feed the formers along the conveying system, no arm or crane). A Roller Tile's
  `-z table` socket welds on a table's far-end `roller` socket with the rollers' tops level with the table's (the tile's foot 1 m under the
  table's top: in a line, the Extruder stands so its tables are at the 1 m work height, on a 0.7 m plinth over the floor the tiles stand on).
  A run butted on a Run-out Table is its Extruder's `Piece out` (`RollerRuns.Butted`, `ConstructExtruder.TableMachine`): the link starts at the
  die, so each cut piece is handed off whole (`ConstructConveyor.HandOff`) and rides from the die over the tables and on along the run. Butt
  the run's out end against a Panel Former's or a Laser Cutter's **bed** (Sean, 2026-11-23: a whole extrusion goes from the rollers
  onto the bed, never through the single-block Core) and the run ends on the Core's implicit **Bed in** port, whose point is the bed's
  middle at the run's line (`NamedPort.OnBed`, `MachineBlocks.BedMiddle`, `BedAt`: found by where the run's line goes on past its
  last tile, not by welds, so a Laser Cutter's bed half a tile off the run's grid is still met). The piece rides off the run onto the
  bed to its middle, where the former takes it as the blank of the order it fits (one blank a panel), a cutter as its blank; while a
  blank already lies on the bed, the next waits whole on the run at the bed's edge (`ConstructConveyor.BedHold`, either peer: `OnBed`
  is on the wire). **Rolling through** (Sean, 2026-11-23: "parts rolling through from the extruder past the panel former, past the laser
  cutter, if the steps aren't needed, all the way to the building station"): a piece made for another's order (a station's or a
  terminal's, `PastBed` tags it; `PassesBed`) whose size fits the machine's out run (the run off its Out Tables, the link its own pieces
  go on: `ConstructConveyor.PassesThrough`, either peer) rides onto the free bed and on at the out run's start, keeping its order, health
  and paint (`PassOn`, put on after the step's loop); a full out run keeps it on the bed until there is room. Only a piece too big for
  the out run still waits at the bed's edge for a crane. So a line of Extruder, Panel Former and Laser Cutter rolls a station's plain
  plates to a pick pad at the cutter's run's end, past both machines, with no crane. A run against the Core's back (its `-z` socket) still ends on its Piece in. `--machine-blocks NAME` prints how each
  bed machine is fed. A Panel Former's Core may stand beside its bed's head corner, so the line runs straight from the run onto the bed:
  its Out Tables then close the bed's far end the other way (`MachineBlocks.FindOut` takes that edge when the side across from the Core
  has none). Tried headless (2026-11-21, before the one-blank Panel Former): a 0.5 x 0.1 m plate cut at 6 m off an Extruder, one table, two
  tiles, into a Panel Former's bin. A conveyor a player linked from the Extruder's Piece out keeps it, and the run then starts at its own first tile. Not tried: a joined client's view of the ride, a die wider than one table.
- **What would make it fit.** An order too wide or too long for the machine as built (`WorkOrders.Refusal`, the picker, the look line, the Panel
  Former's blank link) names Die Blocks (how many across and up) or Run-out Tables (`ConstructExtruder.WideFix`, `LongFix`). The recipe picker says the die and the longest piece as built; the screen's length bar reads the grown cap.
- **Sizes.** 192 m keeps a piece inside `ConstructParts.MaxPartReach` (200 m). A piece's mass and health stop at `MaxPartMass` and `MaxPartHealth`
  (50,000 t, 16,000,000): past those a huge solid piece still costs what went in, but weighs and takes hits as the limit does. The table holds 48,000 pieces.
- **Growing.** The piece is a part of the machine's own construct, linked to its `die` socket (kind `die`: nothing else fits), its origin
  at its base end, so it rides with the machine (a mothership included), counts in its mass and is solid. Everything is found from that link
  (`ProductOf`), so nothing has to be kept in step through renumbering, splits or the wire. At 10 Hz the step adds up
  growth; each 5 cm swaps the part's def for the longer one and calls `Construct.RefreshShape` (mass, bounds, contact points; no routes, power, drive line or
  guns), and sends a 5-byte `CBodyKind.Extrude`. At 0.2 m/s that is 4 swaps a second. A shape is made once, so a line in steady work allocates only the bodies it cuts off.
  A growing piece has one socket (the die's), so nothing can be fitted to it, and joins onto it are refused. A piece no longer linked
  to a die (taken off, the machine gone) finishes at the next rebuild, with its full sockets.
- **Its path.** Each step checks the new slab, box by box (an I-beam's notch stays a notch): the ground, walls, its own construct and anything
  anchored stop it ("blocked"). A free body is pushed along the path (`pushForce`, 6 kN and 6 kN a Die Block, at most 0.6 m/s) and growth waits for it to go, so
  nothing is ever grown into; one that doesn't move in 1.5 s stops it ("too heavy to push").
- **Why it stopped** is the store's `Refused` byte (`ExtrudeStall`, on the wire): no power, needs material, can't extrude that, the bin holds another
  material than the piece, the section can't be made, at the cap, blocked, too heavy. The look line has the bin, the die, the section, the length so far, the
  material use and the reason.
- **The cut.** The machine's second input, **Cut**: a rising signal (caught at the logic's rate, so a one-tick pulse counts) parts the whole piece off at the die at its next step. It needs power; it works with Run held off.
  **Cut every** (`cutLength`, metres, 0: off) does the same with no logic when the piece reaches that length, and growth stops there, so lengths are exact at any speed. The piece comes off as a body of its own where it stands,
  moving as the machine moved, keeping its health share and paint, and the part leaves the machine's construct (a full rebuild of that construct, once a cut). The next piece starts from the settings as they stand. Until it has fallen or been taken away a cut piece is
  in the next one's path: it is pushed along as any free body is. Without a cut a piece grows to the cap and stops.
- **On the wire (protocol 143).** A piece in a Full's part list is a mark (0xFFFE) and its key, 10 bytes with a preset section, 18 with a custom one, 10 with a round or a wheel and 12 with a pipe; ids
  are each machine's own, so `StructureHash` mixes the key's hash. `CBodyKind.Extrude` carries width, height and length. A client out of table room (`Extrusion.MaxDefs`, 48,000 pieces in a run) shows a stand-in, and a server
  there stalls with "too many different pieces".
- **Blueprints and saves.** A piece names itself: `"part": "Extrusion i-beam 25x25x400 metal"` (or 16 hex digits for a custom section), `Extrusion round 50x50x400 metal`, `Extrusion pipe3 50x50x400 metal` (a 3 cm wall) or `Extrusion wheel 30x100x0 rubber`
  (30 cm wide, 1 m across) in any step, map list or world save. `base`, `tip`, the face names and a wheel's `axle` are its sockets. **Extruder Line**: two Foundations, an Extruder, and behind it a Battery, a Materials Bin chuted into the hopper, and a Timer wired to the Extruder's Cut.
- **The Cut-off Saws are gone** (2026-11-04). A saved world holding one loads without it: the world's log says "left out N x Cut-off Saw", and what only the saw joined to its construct splits off. A blueprint naming one is refused at that step with the part's name, as any unknown part. The saw's job is the Cut input and Cut every.

Choices made (the developer may change them): the cut is at the die and takes the whole piece (a saw could stand anywhere along the path, and left the rest on the die); Cut every moved from the saw to the Extruder rather than going, so a line needs no logic; a def per length rather than per-part data (the alternative needs every reader of boxes and sockets changed, and the
table is cheap: one line is at most 640 lengths of a section); an 8 by 8 grid (a u64, a simple panel; finer needs a second word); 5 cm steps; the piece on the machine's
own construct, not a body of its own (so it uses one of the construct's 16,000 parts, and growing on a free vehicle gives no reaction); a stalled piece keeps its length; until feat/collision merges, a moving piece touches the map and fixed bodies only with its bounds corners, as every body does (something moving into a fixed piece does meet its real boxes: a post stops at an I-beam's web; the compound collider gives the moving piece the same); tiers aren't built, but `speed`, `die`, `maxSection`, `maxLength` and `pushForce` are part data.

### Run-time parts and their slots

Every part made by key at run time (extrusions, lofted bays, cabs, hoods, panes, trims and fittings, ordnance designs, racks, parts of another material) takes a slot of
`Extrusion.MaxDefs` (48,000 ids from `Extrusion.RuntimeBase`), and the shapes its boxes draw (a lofted part's hulls, its lamps) take slots of `PartShapes.Cap` (65,535: a
ushort on every box, gun piece and scene node). A generated vehicle leaves about 9 parts and 165 shapes behind (the first spawns of a process about 30,000 shapes of warm-up),
so a session spawning a couple of hundred, or a tool over every style, used to run out ("too many different part shapes"). `RuntimeParts` (RuntimeParts.cs) frees them:

- **What is kept.** A sweep marks every part held by a construct, a storage slot or a hand (`Held`, `HeldGone`, `MagFor`) in every `ConstructWorld` and `ConstructEdits`
  of the process (both register themselves), and every part made or asked for by its key in the last 2 minutes (`ConstructPartDef.Touched`, stamped under the key table's lock).
  The rest leave their key tables (asked for again, they are made again, with a new id), their slots and their shapes go back.
- **Shapes are counted.** `ConstructParts.Parse` counts the shapes it asks `PartShapes.For` for (`OwnShapes`); a shape asked for outside a parse (weapon parts, an
  extrusion's unit lathes, the renderer's own) is pinned for good. A mesh nobody holds is dropped and the renderer re-uploads (its version goes up).
- **A freed slot is taken again only once every slot has been used**, oldest first, and the old def stays behind its id until then; caches that know parts by id
  (the mirror's partners, the ammo fit cache, the merged-mesh box counts) are emptied at each sweep. Ids never go on the wire or in a save (keys do), so each machine frees on its own.
- **When.** The game sweeps between ticks (`RuntimeParts.Tick` in Program's loop) when either table is past half full, at most every 30 s (or at once past 90%), and logs
  `[parts] swept in N ms`; past 80% one `[parts] warning` line a minute. Tools that make many vehicles sweep with no grace between them (`--body-report`). Nothing is
  allocated on a frame without a sweep.
- `--bench-parts [N] [--no-sweep] [--net K]` checks it: N generated vehicles built and taken out offline, then a host and a client over RakNet (120 ms, 3% loss) with both
  limits lowered so slots are taken again, each client copy compared by part names, and a vehicle kept throughout.

## The Grow Former

One block machine (design page drawing 22; Sean, 2026-11-21) in place of the twelve Wheel, Fan and Airframe Former parts: a **Grow Former** Core (2 x 2 x 2 m) grows a wheel, a prop or a wing on its hub, fed as an [Extruder](#extrusion) is, and a Cut signal parts the piece off. Code: `ConstructGrowFormer.cs` (sizes, bed, hub) beside `ConstructExtruder.GrowWheel` and `GrowWhole`, `ConstructExtrusion.BuildWheel`; the numbers are the `wheels`, `fans` and `wings` rows of `Constructs/Extrusion.json`; the parts come from the part kit (`Source/PartKit/Generators/ExtrusionParts.cs`: `GrowFormerCore`, `FormerBlock`; `storage.wheel` with `"grow": true`). Self-test: the Extruder sections, "Press stock", "Display screens".

- **Makes.** The **Makes** setting (`growMakes`: Wheel, Prop, Wing) picks what its own settings make and what its Queue button asks; a work order makes what it asks whatever the setting (`GrowShape`: the piece on the hub, else the head order, else the setting). The Wheel settings are the old Wheel Former's (Run mode, width, height), the Prop ones the Fan Former's, the Wing ones the Airframe Former's ([flight.md](flight.md)).
- **Blocks decide the size** (`ConstructExtruder.Sizes`, read from the assembly `MachineBlocks` finds at the rebuild). **Former Blocks** (2 x 2 x 0.3 m, welded on the floor in front of and beside the Core) are its bed; **Mast Blocks** stacked on the Core are the column its hub rides up. With a bed W across and L along and masts M high (m):

  | Piece | Biggest |
  | --- | --- |
  | Wheel | width at most L; diameter at most W and M + 2 (32 x 20 m at most) |
  | Prop | diameter at most 2W and 2M + 2 (64 m at most) |
  | Wing | chord at most W; span at most L, or out over Run-out Tables at the bed's far end (32 x 192 m at most) |

  A Core alone is a 1-cell bed. Sizes snap to 5 cm and never fall under the first piece (0.1 x 0.4 m wheel, 0.5 m prop, 0.3 x 0.5 m wing). An order too big for the blocks is refused naming the blocks to add (`GrowFix`: "weld Former Blocks for a bed 3 across and 2 along", "stack 2 Mast Blocks on the Core").
- **Speed and power** go with the bed: the file's 0.1 m/s times the square root of a quarter of its blocks (a 4-block bed is the old Small former's; a wing's span 2.5 times that); push 1500 N and draw 225 W for the Core and each block, times the tier's power. The bin is 400 and 100 a bed block, times the tier's capacity, at most a bin's 60,000 (`ConstructStorage.MaxBulk`; `GrowBinOf`, `storage.wheel` `bin` and `binBlock`).
- **Tier pieces** (design page drawing 21; `MachineBlocks.Tiers`, generator `MachineTierParts.cs`, files in `Constructs/Parts/TierPieces`). Four slots along the Core's back (sockets `tier2` to `tier5`, kind `tier`) take the four tier pieces in any order: the **Power Coupling** (2 Workshop), **Coolant Loop** (3 Industrial), **Servo Rack** (4 Military) and **Plasma Conditioner** (5 Plasma), each in its tier's colours with a pip a tier on its face. The machine's tier is the highest n with every piece from 2 to n bolted on (a piece with a gap below it does nothing, and the look line names the missing one); the tier's multipliers are the machine tiers' Curve (`MachineTiers.Multipliers`: rate x2, x4, x8, x16 on the growing speed; power x1.8 to x9.6 on draw and push; capacity x2 to x16 on the bin). A piece joins its Core's assembly at the rebuild (role `tier`), so it shows its Core's work (glow, spin, stroke, smoke) and nothing goes on the wire. The role is every Core's: another block machine takes tier pieces once its Core has `tier` sockets and reads `MachineBlocks.TierOf`.
- **The hub slide.** A wheel or a prop starts with its hub raised so its rim clears the bed by 0.1 m at the size it will grow to (`HubAt`), so the piece never moves once started; the carriage and chuck boxes (`"work": "slide"`, and the spinning chuck's `rigTravel`) ride up by the same rise, which the renderer reads from the piece's place (`HubRise`), so nothing new goes on the wire. A wing isn't raised: it grows along the bed.
- A piece that meets the ground, something fixed or its own construct stops with "blocked"; a free body is pushed out from the hub.
- **What it makes** is a run-time part as an extrusion is: key `Shape = Wheel`, `W` its width, `H` its diameter, `L` 0, in 5 cm steps. It is one def per size, at any material in `wheels`: rubber (grip 1.0, flat when broken, like a road tyre), metal, steel, wood, planks, stone, concrete. Mass is the cylinder's volume at the row's `unitsPerM3` (mostly air and rim: a rubber wheel 0.3 x 1 m is 39 kg), and the cost is what went in. A wheel's origin is on its axle face, so width grows away from the hub's plate and only the def changes. Off the machine it has an `axle` socket (the size class's by diameter: under 2 m small, under 7 m medium, under 24 m large), and all a wheel's numbers: `CWheel` reads its radius and width from the def and bounds, its cylinder collider follows, and it has the Tyre settings of every wheel. Loose, it collides as three hidden boxes (as every wheel does). **Growing**, it is the hidden boxes too (`ColliderBoxes`): a growing wheel is a new def every 5 cm, and a cylinder's convex hull made for each cost 6 ms and 60 KB inside the body's collider rebuild (2026-11-11). It is physics-only: the socket weld puts it on a suspension's axle.

Choices made (the developer may change them): depth as the diameter; the `wheels` rows; the limits above; the machines' size; a wheel as one solid material (no rim and tyre of two); no Interact to cut (a Button wired to Cut does it).

## The Press

The user's "complex parts made in the world, not in menus". A **Press** stamps parts out of extruded pieces; it sits beside the Extruder and the Wheel Former, and the [Assembler](#assembling) stays for everything no die covers yet. Code: `Source/Constructs/ConstructPress.cs`, `ConstructPressTable.cs` (`Constructs/Pressing.json`); the parts, the table and the Press Line blueprint come from the part kit's `--gen-parts press_parts`.

- **Modular by size.** Since the block-system rework the Press is one Core and its Press Blocks ([the clamshell](#the-clamshell-block-system-2026-11-21)): its width, daylight and speed come from the blocks. Dies have no size classes (Press part 2, 2026-11-21): one die a family fits a press of any size, and one Die Lathe cuts them all. The table below is the old classed presses', kept for history.

  | Machine | Bays | Across | Stroke speed | Power |
  | --- | --- | --- | --- | --- |
  | Press | 2 | 0.45 m | x1 | 900 W |
  | Medium Press | 3 | 1.8 m | x2 | 3.6 kW |
  | Large Press | 3 | 7.2 m | x4 | 14.4 kW |
  | Capital Press | 3 | 28.8 m | x8 | 57.6 kW |

- **What is in it is a part.** A bay and the die slot are sockets, and a piece or a die in them is a part of the machine's own construct, linked to that socket, as a piece on an Extruder's die is. So it counts in the mass, is solid and drawn, and goes through the wire, world saves and blueprints with no second path; `ConstructPress.PieceIn` and `DieIn` find it from the link. A piece in a bay keeps its `Growing` key (no sockets; nothing welds to it) and stands out of the bay's mouth. It has to fit where it would stand.
- **Fed by hand.** Let a loose piece go with an end in a bay's mouth (`bays[].min/max`, checked at 10 Hz) and it is drawn in. A die: F with it in your hands, in the same way the attach tool would fit it to the slot (the die in there comes back to your hands), or a physics-only die (Large, Capital) let go in the front of the machine. F empty-handed takes out what is nearest: a piece slides out of its mouth, and isn't taken in again for 3 s. Look line: `Press: Button Die - bay 1: wrong material, wants laminate plate - F: take the die out`.
- **Stock always comes out.** What a press, a Die Lathe, an Extruder or a Wheel Former holds comes out in every state: too short, the wrong die or none, no power, held off, a stroke under way. Aim at it (the crosshair lands on the piece, not the machine: `ConstructPress.MachineOf`) and press F, or take it with the physics gun, which draws it out and holds it; on an anchored machine too. F on the machine takes the nearest. It comes back whole, at its length with its health and paint; a stroke takes length only when it ends, so one under way just stops and uses nothing. A piece shorter than a stroke is refused at the mouth ("too short") and stays out; the stub a run leaves stays in its bay until taken. A piece taken out isn't drawn back in until it has left the mouth or been picked up (`Construct.TakenFrom`).
- **Fed by chute.** A chute from an Extruder to a press takes each finished piece whole: at Cut, or at Cut every, the piece waits on the die (`ExtrudeStall.ChuteWaits`) until a chute move finds a bay that will have it, then moves. A chute from a shelf or a Die Rack brings a die of the press's size to an empty slot. **Die swap for orders** (`PressDieSwap.cs`): a press with a chute from a store that holds a die takes an order for that die even with another die fitted (`WorkOrders.PressRefusal` asks `ConstructPress.DieRackOf`); when its head order needs a die it doesn't hold, the chute takes that die from the store and at the start of the next step the old die goes back into the store and the new one goes in the slot (`ChuteSwap`, `DeliverSwap`, as an Assembler's Tool Bay swaps tool blocks). A swap with no slot for the old die is never started; a press with orders takes only its order's die into an empty slot. The chain asks the order's blank at once, whichever die is fitted. The look line says "its order needs the X Die" while it waits. A rack shared by several presses: a press whose head order doesn't need its die gives it back to the rack when another press on that rack waits for it (`SiblingHolding`, a `Return` feed, `DeliverReturn`), and a press with no orders doesn't take a die another press on the rack waits for (`FreeToTake`). A Die Rack holds one kind (one stack), so a give-back needs that rack's shelf empty: lay a rack a die per press line, or chute several racks into each press. The terminal's catalogue and its "made by" lines count the dies on racks chuted into a press. Feeds after a swap in the same step have their part indices moved down (`ShiftFeeds`). A chute of bulk is refused. The press doesn't name its ports: it picks the first free bay that takes the piece. What a stroke makes goes out of the tray by chute as any slots do.
- **Pressing.json.** `rows` is flat: one row per die, material and size band. A row names `die`, `output`, `count`, `seconds` and its `bays`, each with `label`, `sections` (Extrusion presets, `round`, `pipe`), `materials`, `minAcross` and `maxAcross` (the piece's smaller side), and what a stroke takes: `use` (m), for parts of a fixed size, or `useAcross` (times its size across). The first row whose bays are all satisfied runs. A row of several bays names them in order; a **one-bay row** (Bracket, Housing) is every bay's: each bay takes such pieces, and a stroke works the first whose piece is ready (`ConstructPress.BayOf`, 2026-11-11). Rows of a die stand together; a die has no list of its own, so 15 dies times materials times sizes is only more rows. `lathe` rows are chosen as a setting.
- **What the die, the material and the piece do.** The die sets the family; choosing a recipe is swapping it. One die covers every material of its family. Fixed-size parts take their count from length: at `use` 0.1 a 2 m strip is 20 strokes, and a piece with less left than a stroke stops with "too short". Parts with no fixed size follow the section: the rows' bands pick the output, so a 0.15 m bar in a Housing Die makes Housing 0.25 m and a 0.3 m bar Housing 0.5 m.
- **Stroke.** A row's `seconds` at the machine's speed. Power, Run wire and creative as a [production machine](#refining-decision-14); a body that can't leave waits with the pieces untouched. Output: with a conveyor on its **Piece out**, everything a stroke makes rides out on it, whole strokes only, tagged for the order it serves (2026-11-14: a tray part reached its Assembler through a store unseen by the chain, which asked again); without one, in the tray, 12 a slot, and what no tray holds (physics-only, or too big: brackets, housings, dies)  (it waits with "Output conveyor full", "Too big for its conveyor" or "Output conveyor cut"), and drops as a body at the front only when nothing is linked there.
- **The first set** (33 rows):

  | Die | Bays | Makes | By |
  | --- | --- | --- | --- |
  | Button | laminate plate + copper round | Button | length: 10 cm + 5 cm a Button |
  | Board | laminate plate (20 cm up) + copper round | Circuit Board | length |
  | Bracket | metal, steel or bronze L-angle or plate | L Bracket, Corner Bracket, Gusset 0.25 m, Gusset 0.5 m | section |
  | Gear | steel round | Gear Set | length |
  | Piston | steel round + bronze bar | Piston Set | length |
  | Housing (4 sizes) | metal, steel or bronze hollow box or bar | Housing 0.25 to 16 m, 7 sizes, a set in each material: 21 new parts | section, material |
  | Cylinder (4 sizes) | steel pipe + steel plate | Small to Capital Cylinder | section |

  The rest of the Assembler's list stays with the Assembler. **Substitutions:** the game has no plastic or aluminium, so plastic is laminate and aluminium is bronze; a strip, sheet or copper wire is a plate or a 10 cm round (`Extrusion.MinSectionCm`). Laminate and bronze got rows in `Extrusion.json`.
- **Tiers.** Material sets the tier only where the game has a part per tier. Housings do, since they are new. Bracket, Gear Set, Piston Set, Button, Circuit Board and Cylinder have one part each, so those rows take the materials that suit and give that part.
- **Dies.** Parts in `Constructs/Parts/Press/Dies`, `"pressDie": "Button"`, first socket the mount. One die a family, a 0.5 m cassette (lower and upper shoe on four guide posts, the family's coloured punch on top, grab handles, a label plate): an item, on a Die Rack or a shelf, or in hands. The press scales the stamping to the blank, so Housing's and Cylinder's four class dies became one each, and the Medium, Large and Capital dies and the Medium Die Rack went (Press part 2). Starter set, free with a survival start (`SurvivalStart.json`): Button, Bracket, Gear. All the rest come from a Die Lathe, not the Assembler.
- **The Die Lathe** (`"press": {"lathe": true}`) is the press's code with one bay and no slot: a setting chooses the die (`"config": {"recipe": "Board Die"}`). There is one (Press part 2; the Medium, Large and Capital lathes went): a bench lathe on a cabinet, 1.75 x 1.5 x 1.25 m, with a headstock and chuck, two ways, a carriage and tool post, a tailstock and a lead screw. It takes a solid steel bar at least 0.25 m across in its bay at the back (the shared port look) and any die is a 0.25 m cut, so a 1 m bar cuts four dies; the die lands in the tray at the front. While it cuts, the chuck and the lead screw turn and the carriage feeds along the ways.
- **Refusals.** A piece is turned away at the bay and stays where it is. The panel and the look line say why (`BayRefuse`: no die, wrong material, section, size, no room for its length, wrong die size, bulk). It rides in `CStore.Blocked` (reason x 4 + bay, 3 for the die slot) and clears after 5 s or when a die goes in.
- **Performance.** `ConstructPress.Step` at 10 Hz looks only at constructs with `HasPress`; a bay's mouth is a `Near` query only while the bay is empty. Nothing allocates but the bodies it makes.
- **Wire (protocol 144).** No new message. Parts and links carry what is in it, `CBodyKind.Extrude` a shorter piece; the stall is `Refused`, the refusal `Blocked`.

### The block press and its swing lid (block system 2026-11-21, swing lid 2026-11-25)

Since the block-system rework (design page drawing 17b) the Press is one Core (2 m cell) and **Press Blocks** welded round it: the bed is the largest rectangle of blocks level with the Core (`CMachineAsm` X0, Z0, W along the Core's x, the flow; L along z), and its width and bites come from that rectangle. The Medium, Large and Capital presses are gone: a bigger press is more blocks. Code: `ConstructPressBlocks.cs` (sizes), `ConstructPressLid.cs` (the lid's timing, swing check and crush space), `Render/ConstructRenderPress.cs` (the drawn press), `Game/GameSandboxPress.cs` (the crush test); parts from `--gen-parts press_parts`.

- **The swing lid** (Sean, 2026-11-25, the Press Lab's approved design: https://claude.ai/artifact/GHc8jevPq1UbHiNLmHjpFJ, spec `/mnt/project-files/press-lab/BUILD-SPEC.md`). It replaced the housings and round dies of 2026-11-23 (the walls). A press whose bed is at least one block (`HasLid`: `Bed()`) draws, all from its Core (`ConstructRender.DrawPressLid`, nothing in the part files): the bed slab with the deep die's pit, a side frame along each long edge, a hinge pedestal with mitred cheek plates on the hinge side, one heavy lid on a pin with knuckles and arms, two gas struts (barrel and chrome rod), latch posts with hooks through holes in the lid, and the lower and upper dies. The hinge is on the bed's long edge farther from the Core's row (`HingeSide`; a bed centred on the Core's row, a small press, hinges on -z). The top stays open, so a crane can drop a blank on the die. Press Blocks on the bed are covered by it and not drawn (`Covered`); the Core draws as the Power Pack (oil tank, motor, pump, chrome feed lines, a cheek guard; the die screen across its bed side over the bays' mouths, the bays' screens on the front).
- **Daylight from the bed.** The walls are gone, so the daylight comes from the bed's width (`LidSteps` = L / 2: 1.6 m for two or three blocks across, 2 m more for each pair more). Nothing stacks on the bed: a block there stalls the press (`SwingBlocked`, "take the blocks off the bed").
- **Each stroke** (`LidAt`): the lid swings shut from wherever it was (`ShutSec`, 2.2 s, easing in) while the jaws close from the last blank's size to this one's (adjustable jaws: fences on lead screws, scaled to the blank, open on a die swap), the latches swing in (`LatchSec`), the lid squeezes down (`SqueezeSec`); the part is made at the stroke's end, then the latches let go and the lid rises (`UnlatchSec`), swings open to `OpenAngle` (`OpenSec`) and the part is lifted out of a deep die (`EjectSec`), lying on the bed for `MadeShows`. The server waits that opening out before the next stroke (`CStore.LidCool`, `LidOpenSteps`), so a piece costs about 3.3 s more than with the round dies and the shortest stroke is `StrokeMinSteps` (3.4 s). Deep dies by the die's family (`PressJob`): a draw die (housings, tanks, cylinders, pistons, engines, barrels) sinks the part into the pit; a bend die (brackets, arms, beams, springs, shafts) a V; a blank die (gears, buttons, boards, controls, drives) a ring cut-out; the rest ribs. Each peer infers the stroke from the store as before (`StrokeUpdate`); nothing new on the wire.
- **Swing strip.** The open lid stands up past the hinge side, so a strip beside the hinge side, `SwingReach` out (about 1.8 m for a 4-block bed, 1.2 m for a small press) from the frame's top up, must be clear. At the machine's rebuild the first fixed part there, or a block stacked on the bed, is kept as `CMachineAsm.Blocker`; the press stalls with "Lid swing blocked" (`PressStall.SwingBlocked`, a Fault on its line) and the look line names the part and the space to keep clear. `--machine-blocks NAME` prints any blocked press.
- **No stopping for people.** At 10 Hz, for each working press with a lid, players are put in the Core's frame (`LidSpace`: between the frames over the bed, 2.5 m up): one there as the lid shuts (the stroke's clock crossing `ShutSec`) is crushed (killed). Nothing allocates; nothing runs while no press works.
- **Low bed and rolling through** (Sean, 2026-11-23: "parts can roll into the big press bay and roll out"). A **Press Bed Block** is a bed cell whose deck is at the rollers' height (`OutTableParts.WorkY`, 1 m: a piece's underside on a Roller Tile run), on the same 2 m lattice (its sides' sockets 1 m up, as a Press Block's, and 0.5 m up for a Roller Tile's). Rows of them go between the two rows of Press Blocks under the lid's side frames (those stay full height); nothing stacks on one. A press with one between those rows has `CMachineAsm.LowBed` (`--machine-blocks` says "low bed"), and then its bed takes runs as a Panel Former's does (`MachineBlocks.BedAt`): a Roller Tile run whose out end meets the bed ends on the Core's implicit **Bed in** (the bed's middle at the run's line: a blank rolls onto the bed and into bay 1), and a run whose in end meets the bed starts at the Core's **Bed out** (`ConstructParts.BedOutPort`): it is the press's Piece out conveyor (`ConstructConveyor.Out` takes the first), so a stamped part that rides (`PutOut`'s rule: anything too big for a tray, or a tray part when the run leads somewhere that takes it) rolls off the bed. The part on the bed is drawn on the deck under the lid (`ConstructRender.DrawPressLid`). Keep the cell in front of the Core's bays (its -z side) clear: the bays' mouths stick out there, so a run along the Core's own row would leave no room for a blank (bay 1 refuses it, "no room out of its mouth"). The works' presses have the low bed (`ZeroDayWorks.Press`). `--window-shot ... --do "logi onto Roller Tile#2 KEY; logi press Press#1"` puts a piece on a run and reads the press.
- **Saves.** Old saved Medium, Large and Capital presses no longer load as presses, and their Assembling recipe rows went (recipes are saved by index within a family, so a saved Assembler on a later row of that family moves up; the Extruder rework did the same).

### Sized dies (the Press rework)

Design: `docs/sandbox/design/press-rework.md`. A die in `Pressing.json` `"dies"` (`PressDies.cs`) presses a bay's whole blank into one part sized by it, its key its name: `Pressed Part (DIE.PATTERN PROFILE WxHxL MATERIAL)` (`Pressed.cs`; `--press-part list|presets|sweep DIE|DIE.PATTERN "BLANK"`). A pattern names a **like** part (its behaviour), a preset blank (the scale law's reference), a bay 2 kit by formula and the numbers that scale (`maxTorque`, `motorStrength`, `motorSpeed`, `sideLoad`, `maxLoad`, `fuelCapacity`, `hoseLength`). The press's Pattern setting picks one; Auto picks by the blank (a preset's blank first, else the pattern whose standard section is nearest). Sixteen dies: Bracket, Housing, Plate, Button, Gear, Board, Piston, Cylinder, Drive (phases 1-3), and phase 3b's:

| Die | Blanks | Across, length, aspect | Patterns (like part) | Bay 2 | Scales |
| --- | --- | --- | --- | --- | --- |
| Shaft | round, pipe | 0.10-1.8 m, 0.25-32 m, 1-64 | drive shaft, U joint, CV joint, stub axle, wheel hub | Bearing, 2 + 0.5 x length (12) | torque d^3 x S |
| Actuator | pipe, round, solid | 0.10-7.2 m, 0.10-32 m, 0.25-32 | piston, motor hinge, turntable, free pivot | Servo Motor, 1 + 0.01 x kg (8); pivot: Bearing | strength d^2 (linear) or d^3, speed 1/d, side load d^3; travel with length |
| Spring | solid, L, T, plate | 0.10-7.2 m, 0.25-16 m, 1-16 | suspension, leaf spring, rigid mount, light suspension | Bearing, 1 + 2 x across | load d^2 x S; travel with length |
| Cable | round, pipe | 0.10-1.8 m, 0.10-16 m, 0.5-64 | wiring loom, copper coil, power, data and fluid hose reels, fuel line | copper or rubber, 1 + 3 x length | a reel's lead with length |
| Control | plate, hollow, solid | 0.10-7.2 m, 0.10-8 m, 0.1-8 | AND, NOT, timer, delay, compare, proximity and speed sensors | Circuit Board, 1 + 4 x area (16) | none |
| Tank | pipe, hollow | 0.20-28.8 m, 0.25-64 m, 0.5-16 | fuel tank, small fuel tank, drum, fluid tank, small fluid tank | none | capacity with volume |
| Beam | solid, hollow, I, C, T, round | 0.10-28.8 m, 0.5-128 m, 2-64 | girder, column, strut (Frame Beam) | none | none (structure, as an extrusion) |
| Bucket | plate (steel, metal) | 0.25-28.8 m, 0.25-192 m, 0.5-32 | digging, grading, trenching, rock (today's 16 scoops as knots, `"likeBy": "nearest"`), dragline, dipper, clamshell, wheel, ladder (ore extraction kit, Sean 2026-12-01; `PressParts.Buckets.cs`) | none | grown alike by its across (`"uniform": "x"`): capacity b^3, cut force b^1.5, mass the plate's (gathering-and-salvage.md "Scoops") |

- **Rig pieces** (ore extraction kit, brief G, Sean 2026-12-01; `PressParts.Rigs.cs`): Lattice Boom and Dipper Stick on the Beam die, Hoist Drum and Wire Rope on the Cable die (the drum's pull with its across squared, both ropes with the blank's length), Fairlead on the Bracket die, Sheave on the Ring die, Grab Head on the Actuator die, Tub and Walking Shoe on the Plate die; booms and sticks stretch to the blank, the rest grow alike by its across. Appended at each die's end. What they do: gathering-and-salvage.md "Rigs".
- **Like bodies** (`"body": "like"`, `"along"`; `Pressed.BuildLike`). Where behaviour lives in a part's geometry (a joint's base and leaf boxes, pivot and leaf socket, a suspension's axle socket, a shaft's end ports, a reel's hose point), the part is its like part's boxes and sockets stretched per axis to the blank's size, the blank's length along the like part's `along` axis; the die's features are drawn on it; mass, health and armour are the blank's. Pistons' travel and suspensions' travel stretch with it. A like part must be plain boxes (no hull, no screen). Other patterns are blank bodies; their like part's named ports are moved onto the blank's faces.
- **Screens.** A 3-bay press's bay cards are lower than a Small Press's (0.5 cells, 32 columns) and every die screen is 5.8 by 1.2 cells (33 columns), so "Makes Limited-Slip Differential" fits.
- **Presets, and what left the Assembler** (phase 5, protocol 277, and 5b; notes: `docs/sandbox/design/press-phase5-notes.md`). Every die's standard blanks are named in `Pressing.json` `"presets"`, the 3b dies' among them (`PressParts.Presets3b`), so a Gear Die press makes the catalogue **Gear Set**, a Tank die the **Fuel Tank**, a Beam die the **Frame Beam** (`i-beam 45x45x200 steel`, a Small Press), and so on. A catalogue part a die presses this way **has no Assembler recipe** (the sort is `Moved` and `PressedNow` in the part kit's `Assembling.cs`): 73 rows (brackets, housings, plates, the Gear Set, Circuit Board and Piston Set, the Button and Switch, the gearboxes and the two sized differentials, actuators, springs, cables and reels, the six tier 1 drivetrain parts, whose dies take a Gear Set in bay 2, the logic gates and sensors, the tanks, the Frame Beam). What stayed: engine pieces (the sized-engine phase), the building pieces of `Parts/Building` and `Parts/Capital`, and the Differential and Proximity Sensor (two kinds of part input). The survival start kit carries a Beam Die beside the Button, Bracket and Gear Dies, so a first frame needs only the tier 1 Press and Extruder.
- **More parts to the press** (Sean, 2026-11-22: "Move assembler parts to the press where they make sense"; `PressParts.ToPress.cs`). Of the 389 rows the press sweep listed (`--press-sweep`), 160 left the Assembler as presets: the other sizes of kinds a die already made (hinges, pistons, turntables and pivots 1x1 to Medium; suspensions, wishbones, swing and trailing arms and pogo struts in kart to truck grades, each grade a thicker blank; sheet, plate, tread, grate and armour plates 0.25 to 2 m, the Medium armour plates and belts; drive shafts 0.5 and 2 m; the large tanks; I-beams, square beams, Medium Girders 1 to 4 m and Medium Columns 1 to 4 m), and 55 new patterns, each at the end of its die's list: braces, frame nodes and the Beam End Cap (Bracket die), ten switches and knobs (Button die), fifteen logic blocks and sensors (Control die), the Free Swivel (Actuator), four suspension kinds and four arm families (Spring), the Cable Clamp (Cable), rod, tube, angle and channel (Beam, which now takes pipe and L-angle blanks too), and seven gearboxes and axles (Drive). No die's size range was widened. Left on the Assembler: assemblies of unlike parts (hub motors, receivers, belt and chain drives, clutches, speakers, turbine stages, coils and cores), cut panels (frames, vents, triangles: the Laser Cutter's), glass and wood, the building and capital frames past a 2 m girder or column (trusses, buttresses, corbels, nodes, 4 m sections), ship hull and wall pieces, and matches by size alone (a Bearing or a Lens on the Gear die). No other machine gained tier slots or modules.
- **Leg pods to the press** (Sean, 2026-11-22). The 28 leg pod pieces (Brace, Foot and Strut on the Bracket die, Canopy Port and Stbd on the Plate die, Carriage on the Beam die, Housing on the Housing die; S to XL) are presets of seven more patterns, pressed from steel alone: the Bearings and concrete their Assembler rows took are dropped. Each pattern's like body is the piece's own boxes and leaves, so a sized one still opens as its door does.
- **The rows are gone** (phase 5b: the user accepted that an Assembler saved before it may read another recipe, since the setting is `1 +` the row's place in its family's list; `tools/MIGRATING.md`). What says a part is pressed reads the presets: `AssemblingTable.PressedLine(def)` (`the Gear Set is pressed now: a Gear Die and a Round 0.15 m`) and `PressedDieOf(def)`, for a preset part no Assembler builds. The plain Assembler's recipe picker lists those dimmed under "Pressed", the die in the tip; the Technologies page and its notice say "your Presses press X"; a blueprint's or mod's `"config": {"recipe": "Gear Set"}` loads with the recipe None and a `[blueprint] ... is pressed now` line; a loot table may still hold a pressed part; and a terminal's chain treats a linked press with the right die as that kit's maker, so an order for a Clutch asks it for the Gear Set.
- **Gun parts** (sized gun and engine parts, phases 1 to 3): the Barrel die (`fit` [0.7, 1.5], its curves by calibres) and the Receiver die (`"aspect": "preset"`: a blank keeps its pattern preset's shape, each side to the 5 cm lattice, `Pressed.Proportioned`; one free dimension, its across). Their guns: `docs/sandbox/constructs/weapons.md` "Merged receivers". A gun part narrower than its die's least blank is pressed on that least blank with its bore in its key ("... 3mm bore)", `Pressed.FineBoreOf`; a Press takes the bore from its head order, `ConstructPress.OrderedKey`): weapons.md "Fine and giant bores".
- **Sized module sockets** (Sean, 2026-12-02; `PressParts.Sockets.cs`): the Plate die's `modsocket`, `modplug` and `modstand` patterns (never Auto's) press a steel, metal or bronze plate into a Module Socket, Plug or Stand whose footprint is the blank's across by its length in 10 cm steps (`Pressed.ModuleRefusal`, `BuildModule`: the socket generator's own part). Feed a plate cut to the size you want: module-sockets.md 2.1.
- **The drill kit** (ore extraction, brief E, 2026-12-01): a Bit die (round or pipe, steel or metal, 0.10-3 m across) presses the Tricone Bit, Drag Bit, Auger Head, Core Crown and Cutter Pick; the Shaft die's drillrod, the Drive die's rotaryhead (rate across^2, power and shaft torque across^1.8), the Beam die's drillmast and the Tank die's collarhopper (bin with volume) are appended patterns, never Auto's: gathering-and-salvage.md "The drill kit".
- **Not yet:** a pipe shaft's bore in its torque, lift cells, lamps and screens (a like body drops lamps and panels).

Choices made (the developer may change them): one part a press, not a frame you add bays to; a Small press has 2 bays and no recipe uses a third yet; a die only in a press of its own class, never a bigger one; a piece's size is its smaller side; a stroke's cost is a length, not a mass, so a stamped part doesn't weigh what it used; the Housing family is new, with no use yet beyond a box with sockets, and the Assembler can build them too; chutes carry pieces only from an Extruder (a shelf can't hold a piece, since a piece is physics-only); the ram strokes while it stamps (a "work" box, drawn only: [Machine look](look.md#machine-look)).

### A press's orders (Press rework phase 4)

A Press (not a Die Lathe) takes [work orders](#work-orders) (`WorkOrders.PressRefusal`, the press's side in `ConstructPress.SizedRefusal`
and `WorkSized`). Notes and open choices: `docs/sandbox/design/press-phase4-notes.md`. Protocol 269.

- **An order** is a pressed part by its key (`WorkOrder.Name` = `Pressed Part (...)`, the named shape 255 on the wire and in saves, as a
  panel's; `WorkOrders.PressedOrder`), or a catalogue part that is a die's preset (by its id, as an Assembler's). `Pressed.SpecOf` reads a
  key once into its die, pattern, blank and preset, then looks it up, so a press asks every step and allocates nothing.
- **Refusals:** `the Press has no die: this order needs a Bracket Die`, `the Press holds a Button Die: this order needs a Drive Die`,
  `a Medium Press's order: the blank is 0.80 m across`, `not a pressed part`, a full queue. An Extruder or an Assembler given a pressed key:
  `the Extruder presses nothing: L bracket 0.2 x 0.2 x 0.3 m metal is a Press's order`.
- **The head order rules the press:** its pattern (the press's own Pattern setting is left as it is), and a bay takes only its blank
  (`BayRefuse.Order`, "not its order"); the bay card names that blank and says "For its order". Each part pressed counts on the head
  order (`WorkOrders.Made`) and on its console's Made count. A press has no Clear button, so a queue that runs out goes and the press is
  back on its own Pattern (`PressStall.WantsOrder` shows only for a moment). The line console's detail line adds `, order 1/2`.
- **The kit hopper** wants the head order's kit before its blank comes (`KitWanted`), and a kit part riding in at any bay's Piece in goes
  to the hopper (`TakeFromConveyor`).
- **The Crafting Terminal** lists, per linked press, its fitted die's presets by their catalogue parts (`now` when the blank is in linked
  stock or a bay and the kit is in the hopper or stock; `through a chain` when a linked Extruder can make the blank and the kit's maker is
  linked: `ConstructCrafting.PressMissing`). Parts "to size" are not listed: bills and blueprints order those. Pressed parts in linked
  stores are listed by key ("in stock"). A queued order's row says what the press lacks, the same text.
- **Chains** (`ConstructLogisticsPlan.PressInputs`): a terminal's order queued at a press asks for its blank (a piece line at an Extruder,
  by key) and, when the kit is a part, its kit (at an Assembler); both ride to the press, tagged, and count on arrival. Bulk kits are not
  ordered (they come by chute, as an Assembler's materials). A chain line's kind goes on the wire by `ConstructStorage.WriteDef`, so a
  run-time blank reaches a client by its key.
- **Bills** (`ConstructBill`): `Bill.Pressed` (pressed keys and counts), each one's blank added to `Pieces` and its kit to `Kits`; a
  catalogue part with a preset and no Assembler recipe adds its blank and kit too and goes to the console as a Press's order. Blueprint bill
  line: `{"step": n, "pressed": "Pressed Part (bracket.l l-angle 20x20x30 metal)", "count": 3}`. `--bill` prints a "Pressed" group (die,
  pattern, press class, blank, bay 2, seconds), a "Kits (bay 2)" line, and catalogue lines `pressed (Bracket Die, blank ...)`.
- **The recipe picker** on a press is unchanged: its tiles set the press's Pattern (phase 3b's Recipe button). Orders come from a
  terminal, a console's bill or a building station (`ConstructStation.OrderFor` gives a pressed key its press order).

## The Panel Former

Bodywork made by a machine (the user, 2026-11-11: a factory builds whole vehicles, every exact part; "larger panels ... large curves or
S-bends, or maybe even hood pieces"). A **Panel Former** forms a named panel from the material in its bin, by work order: a preset panel
(`Formed Panel (...)`), or one of the vehicle kit's lofted hull parts (`Hull Loft (...)`: bays, cabs, hoods, panes, trims), which had no
recipe. Code: `Source/Constructs/HullLoft.Panels.cs` (the panels, the presets, `--form-panel`), `ConstructPanelFormer.cs` (the machine);
the parts come from the part kit's `--gen-parts panel_former_parts`. Phase 1 (feat/panel-former-1): no designer window yet.

- **A formed panel's key is its name**, as a lofted hull part's is ([Run-time parts](#run-time-parts-and-their-slots)): the part is made
  from the name the first time it is asked for (`HullLoft.Parse`, one door for both), so blueprints, saves, the wire, racks and conveyors
  carry it with no second path, and its id is each machine's own. `Formed Panel (KIND LxW cC rR tT MATERIAL)`:

  | Word | What | Range |
  | --- | --- | --- |
  | `KIND` | the preset: `curve`, `sbend`, `hood`, `fender`, `door`, `roofbow`, `cowl`, `lining` (and `bend`, `loft`, whose keys differ: [Panel Designer](#panel-designer)) | |
  | `LxW` | length and width, cm | 20 to 600, 5 cm steps |
  | `c` | crown: how far the middle stands proud across the width, cm | 0 to 80, at most half the width |
  | `r` | rake, the kind's second number, cm: a curve's or a roof bow's arch along its length, an S-bend's step, a hood's nose drop, a fender's arch height, a door's turn-in at the top, a cowl's rise | -200 to 200, within its length |
  | `t` | thickness, mm | 12 to 40 |
  | `MATERIAL` | a row of `Extrusion.json` | |

  A key past a range, or spelt another way than a machine writes it, is refused ("not a panel"), never clamped: every peer makes the same
  part or none. Example: `Formed Panel (hood 160x150 c14 r18 t20 steel)`.
- **The part.** A grid of flat facets (hull shapes, as a loft's), at most 8 along by 6 across (48), neighbours sharing each corner's
  offset so the seams close; up to four hidden boxes along its length are its collision (a riding or loose panel collides by boxes, never
  a hull). **Edge sockets** about every half metre: `e0..` and `w0..` along its sides, `s0..` and `n0..` across its ends, each on a hidden
  box's face at the surface's height (whole centimetres), and `back` under its middle, at most 25. A welder part, never in the menus
  (`"stage"`). Mass is area by thickness at the material's `unitsPerM3` and weight; health and armour from its row.
- **Presets** (`HullLoft.PanelPresets`, defaults in cm): Curved panel 150x100 c10; S-bend 200x100 r30; Hood 160x150 c14 r18 (narrower at
  the nose); Fender 140x45 c6 r45; Door skin 110x120 c6 r8; Roof bow 200x180 c22 r6; Cowl 60x150 c30 r12. Lining segment 150x240 c40 t20 (a boring machine's lining: a ring of them each 1.5 m, gathering-and-salvage.md "Boring machines").
  `--form-panel PRESET [length=cm] [width=cm] [crown=cm] [rake=cm] [thick=mm] [material=NAME]` (or a whole name in quotes; `list` for the
  presets) prints the key, facets, boxes, sockets, mass, cost, the former that takes it, a hash of its geometry and the time its first
  make took, and makes it a second time as a running game does (a first part, then its facets in slices), which must give the same part;
  output in `callofslop.log`.
- **The machine** (design page drawing 15; `storage.panel`: `speed`, `at`, `maxWidth`, `maxLength`, `blockPower`, on an `any` bin;
  `IsPanelFormer`, a member of the Extruder family, so the bin, feed, power, Run, status lamp, line state, console list and saves are the
  Extruder's) is built on the block system (`MachineBlocks.cs`, family `panel`). It is a **stretch former** (Sean, 2026-11-24, from the
  Panel Former Lab, https://claude.ai/artifact/WNECeRGzmy6ps8hgPRcNQX). The **Panel Former** Core is the slim "Stack" (modules bolted on
  a lattice column, a tread deck and trim cage holding the offcut bin, a beacon; screen and queue, Orders, power, Piece in on its back,
  the Offcut chute port; bin 60,000, 1.2 kW). It stands beside the bed's head row, its bed side `+z`, its screen on `-x` facing the
  in-feed, tied to the bed by a low ribbed base link under the parked side jaw. Identical 2 x 2 m **Bed Blocks** (solid to the roll line,
  1 m; 900 W each while forming) are welded beside it and to each other, and **Out Tables** (role `end`) across the bed's far row carry
  **Piece out** (`MachineBlocks.Owner`). A Roller Tile run butted on the bed's head rolls each blank in (the Core's Bed in). The bed is
  the largest full rectangle of blocks (at most 16 x 16, 128 in all). A panel fits when its longest side fits the bed's length and the
  next its width; **any depth**: the die sinks into a closed pocket under the floor as deep as its shape needs (the Lab's cheat; no
  masts) (`ConstructPanelFormer.Bed`, `BedRefusal`, `BedFits` per step). One stroke is 12 s at any size (`StrokeSeconds`).
- **What it draws** (`PanelFormerRender.cs`, over the whole bed in the bed's frame; drawn only, nothing on the wire): roller lanes along
  both long sides at the roll line (`OutTableParts.WorkY`), the post zones outside them, both cut through by a slot at each out-rigger
  rail; between the lanes the pocket's mouth with a hazard lip, an always-on faint fill and strip lamps (glowing boxes, not real lights),
  and under the floor the pocket's closed box (bare ground hides it). In it the **die**: 0.3 m columns on a table and rams, their tops
  tilted to the head order's panel shape (`ConstructPanelFormer.Die`: the key's surface as it lies, no depth cap). Two jaw sets: swing-out
  **end gates** (two half-gates each end, hinged on lift cylinders in the post zones) for shapes along the bed, and **side jaws** (a beam
  each side on thick carriages riding out-rigger rails through the slots, parked 0.4 m past the bed's edge) for shapes across it
  (`DieInfo.SideGrip`). The stroke (`ConstructPanelFormer.Pose`, clocked on the store from when the drawing first saw it at work), as the
  Lab runs it: the blank rolls in from the bed's in end, the jaws grip, the die rises and the sheet takes its shape exactly (the blank,
  then the panel drawn squashed toward it, `BedLook`) while the end gates pull it 0.2 m out along the bed, it holds, the jaws let go and
  ease down, the die sinks, and the panel rolls to the bed's out end, where the out run takes it (`FormPose.Slide`; with no out run the
  panel stays on the bed's middle, where the server drops it). Each die column is its body, a face plate on its tilted top and thin
  skins cut along the face's edge where it rises (a plate made thick along its tilted normal once stood out sideways over the bed). Columns past the sheet's edge stay down. **Pre-positioning**: while a blank rolls
  in, the set the head order needs waits at its sheet (the gates open at its ends, the side jaws 12 cm outside its edges), the other set
  stowed. A **changeover** (a head order of another shape, 4 s): the die sinks, its columns run a travelling wave (amplitude 0.5) while
  their tops tilt to the new shape, and the jaw sets move to the new panel's spots. A key with no shape (a kit's loft, a plain skin) has
  a flat die. **Draw cost** (2026-11-24): at most 16 columns each way (Sean), so a die over 4.8 m has wider columns; still, columns
  on one plane at one height draw as one face (a fold's flats one face each, a big die 8 to 128 draws where it was 2,720); detail goes
  by the eye's distance from the bed's own outline (rollers, slot linings, pocket ribs within 20 m; tilted faces and the pocket within
  45 m; past that plain sides and a 10 x 10 die). Not done: a sheet narrower than the lanes floats between them while it rolls in.
  Recipes are the Assembling generator's.
- **Stock is one blank a panel** (Sean, 2026-11-21; no stock bin, hopper or chute in). A blank is a flat sheet off an Extruder's Sheet
  profile (`Extrusion.IsSheet`: a solid section, full mask, 1 to 10 cm thick), riding a conveyor into the Core's **Piece in**. Its size
  comes from the panel's **flat size**: the surface unrolled (`HullLoft.PanelFlat`, three lines each way), its thickness in whole cm
  (`round(mm / 10)`, 1 to 10); a kit loft's from its two longest sides and its mass by area (`ConstructPanelFormer.FlatOf`, cached per
  def). `BlankFor(panel)` is the blank asked for: each side the flat size rounded up to 5 cm, in the panel's material. A blank fits
  (`BlankFits`) when its material and thickness are the panel's and each side is from the flat size up to 25% over (`OverMost`, or the
  next 5 cm step), either way round. An arriving blank that fits a queued order moves that order to the head and lies on the bed
  (`TakeFromConveyor`; `JobAmount` its units, `OnBed`, both on the wire and saved); anything else waits on the conveyor. Done, the
  trim (the blank's units less the panel's, `HullLoft.FormedUnits`) goes whole into the **offcut bin** (one material: "offcut bin
  full", empty it by chute from its Offcut port); Cancel or Clear puts a blank on the bed back into the bin whole (`GiveBack`). The
  look line and screen name the blank needed: "needs a 1.71 x 0.47 m steel blank, 2 cm (up to 25% over each way) on Piece in"
  (`Lacks`, `BlankText`). Drawn: the blank lies flat on the lanes, then the panel stretched over the rising die (`BedLook`).
- **Plain hull skins** (Sean, 2026-11-21: "the whole sections should start in the panel former": a formed piece is the base, the
  other pieces are added to it). A plain skin's key, `Hull Section (... - 0 - | ...)` (style `-`, salt 0, extras `-`;
  docs/sandbox/design/hull-dress.md), is a formed name (`HullLoft.IsPlainSectionName`, read with no allocation), so a former takes its order
  like a panel's, from its screen's bill, a terminal, a blueprint's bill or a Building Station's step. Its flat size is its facets unrolled
  side by side (`HullLoft.SectionFlat`: the longest facet edge along, the facet widths added across at the wider end), its blank a 4 cm
  steel sheet (`HullLoft.SectionSkinCm`); the skin weighs its 4 cm plate (area x 0.04 m x the steel row's units a m3 x a unit's weight), so it
  costs what its blank holds. It is made standing as it sits on the hull, so the bed lays it turned (`ConstructPanelFormer.LayOf`): its
  shallowest side up, its longest along the bed, its outer face
  up. The die stays flat under it (no key shape to read). A dressed section's key is refused: "a dressed hull section: the Panel Former
  forms its plain skin, Hull Section (...); a Building Station's Dress skins job dresses it". `--form-panel "Hull Section (...)"` prints
  the flat size, the blank, the depth and the laid turn.
- **Orders only** ([Work orders](#work-orders)). `WorkOrder.Name` is the panel's name; a former with no queue, or an empty one, waits
  ("waiting for orders"). Queue on its screen orders its **Preset** setting at the preset's own size in steel, Order count times; the
  Preset button opens the recipe picker on its presets (below). An order queued at the former itself (its Queue, a bill's Send) asks a
  linked Sheet Extruder for its blanks (`AskBlanks`: those with a conveyor way to the former first); a chained order (a terminal, the
  designer) asks the blank through the planner (`ConstructLogisticsPlan.FormerInputs`), which refuses a blank wider than any linked
  Extruder's die ("Too wide", with the Die Blocks or Run-out Tables it needs). Refusals (`ConstructPanelFormer.Refusal`): "not a panel" (a piece, a
  catalogue part or a name nothing makes), "no bed", "no Out Table", "its Out Tables cover 1 of the bed's 2 blocks across", "panel too large for this bed: 5.98 x 2.98 m needs a 3 x 2 bed, this one is 2 x 2" (the screen: "Bed can't take it"),
  a full queue. An Extruder or an Assembler refuses a panel ("a Panel Former's order").
- **Forming is a timed stroke**: 12 s on the block machine; the finished panel then rides out of the Out Table's **Piece out** on a
  conveyor to a rack, waiting as an Extruder's piece does (too narrow, full, cut; a conveyor out shorter than the panel says so), or with none linked drops on the middle of the bed as
  a loose part, laid along it. Panel keys run up to 32 m (`HullLoft.PanelMaxCm`); a panel over 6 m gets more facets (16 along, 12 across
  at most).
- **A blueprint's bill.** `ConstructBill.FromBlueprint` lists every `Hull Loft (` and `Formed Panel (` step in `Bill.Panels`;
  `ToConsole` and a console's Send deal them to its Panel Formers; a blueprint's bill line is
  `{"step": n, "panel": "Formed Panel (hood 160x150 c14 r18 t20 steel)", "count": 2}` (`BlueprintScript.BillPanel`). `--bill NAME` prints
  them under "Formed panels" with the smallest former that takes each, its cost and seconds. Ten vehicles, kinds without a recipe before
  and after: Swing Arm Buggy 0, 0; Raider Plane 7 8, 8; Monster Truck 2 8, 4; IT Technical 5 9, 5; Mercenary Wagon 2 18, 4;
  Flatbed Fort 9 18, 6; IT Helicopter 8 3, 3; Giant Truck 5 38, 12; IT War Bus 1 33, 4; Titan Walker Fitted 0, 0.
  What is left: the weapon builder's gun parts and the flight surfaces and rotors.
- **Wire (protocol 253) and saves.** A named order's shape byte is 255 (`WorkOrders.NamedShape`): then its material, count, made and
  the name as text (a save: count, made, name). A panel in a Full, a rack's kinds or a conveyor's riders goes as a lofted part does
  (`Extrusion.WireMark`, `HullLoft.WireKind`, its name); a store saves it by name.
- **A new key costs little in its tick** (`HullLoft.PumpPanels`, from `Game.Update`). Making a panel whole took 4 to 8 ms (the largest,
  3.4 MB of garbage), on the server at Queue and on a client at the first packet naming it. So in a running game a key seen for the first
  time gets its part at once with what racks, riders, colliders and welds need (the hidden boxes, sockets, bounds, mass) and a plain slab
  drawn over each box; its facets are made 6 at a time in the following updates, 2 ms an update less what the new keys' first parts cost
  since the last one (every key of one packet shares it), then swapped in for the slabs in place (`RuntimeParts.Redrawn`: bodies' drawn
  batches are made again; nothing solid changes). A tool, with no game pumping, makes every panel whole; `HullLoft.PanelSync` forces that.
  The floats and their order are the same either way, so a part made in slices equals one made whole.
- **Measured** (a throwaway probe, removed; 2026-11-11, the busy 2-core box). *Twenty different largest panels (6 x 4.5 m) in one tick*,
  made whole and deferred: the worst server update 138 ms and 8.2 ms (host and client in one process; twenty first parts are about 6 ms
  of it, which nothing spreads); the worst client update, the client in its own process, 102 ms and 6.1 ms; all twenty finished 0.13 s
  later. *Host and client in separate processes*, the showcase in a creative world: the rack equal by name, geometry hash and box count
  on both (two hoods, two fenders, the kit hood), each process having made the parts from the names alone; the same hashes as
  `--form-panel` gives making them whole. *One process, a client at 80 ms and 2 % loss and a late client*: the bill formed in order and
  racked, the too-large line kept on the console with its reason on the client, a save and a load with a hood racked, a hood riding, two
  orders queued and a stroke under way the same, the late client's rack and console the same. *The Medium Panel Former*, standing alone
  and fed 400 steel: a kit room bay the small former refuses ("too large") formed in 7.3 s and the largest roof bow in 36 s, each dropped
  on its out bed, the same parts on the client. Earlier, 200 orders queued: the former's step median 0.0003 ms, worst 0.02 ms; server
  updates median 0.009 ms, worst 2.2 ms, 0 bytes in 6,802 of 6,845.

Proposed (the user's to confirm): the seven presets and their ranges; cost by mass; sheet counted into the bin rather than kept as a
part on the bed; the two tiers' sizes; a timed stroke; the kit's lofts formed in steel only; for the designer's free shapes, a key
`Formed Panel (#HASH)` with the design stored once per world and sent once per connection. Next: the designer window, the Laser Cutter
(cut-outs), a panel drawn bending on the bed, a cheaper first part for a new key (0.3 ms each today), the kit's own lofts made in slices too, a Large former.

## The Laser Cutter

The machine after the former on the line (design `docs/sandbox/design/laser-cutter.md`, phase 3; notes `laser-cutter-phase3-notes.md`).
It cuts a cut key (`Cut Panel (PANEL | CUTS)` or `Cut Plate (BLANK | CUTS)`, `HullLoft.Cuts.cs`) out of its blank: a formed panel, or a
flat extruded piece (plate, a flat bar either way up). Code: `ConstructLaserCutter.cs`; parts from `--gen-parts laser_cutter_parts`
(`LaserCutterParts.cs`, `Constructs/Parts/LaserCutter`), recipes by the Assembling rule, Production > Extrusion beside the formers.

**On the block system** (design page drawing 16, `MachineBlocks.cs`, like the Extruder): a **Laser Cutter Core** (the source cabinet,
chiller, offcut bin and fume extractor, 1 x 2 m) with **Laser Bed Blocks** (2 x 2 m, recipe 480 steel, 60 rubber, 20 copper, a Wiring Loom
and a Gear Set) welded beside it. The bed is the largest full rectangle of blocks touching the Core (`MachineBlocks`, up to 16 x 16); there
are no size classes. Code: `ConstructLaserCutterBed.cs`.

- **The bed sets the blank.** A blank fits when its longest and next sides fit the bed either way round (less 0.25 m margin), and it is
  at most 2 m tall. A miss says what bed it needs: "needs a 2 x 3 bed (4.0 x 6.0 m), this one is 1 x 2" (`Misfit`, `BedNeeded`); the
  Panel Designer, the recipe picker and a bill's line show the same.
- **Heads.** One bridge runs along the bed on the rails of its outer blocks and carries one head per block across it, each of the Core's
  2.4 kW: a wider bed cuts faster (`Heads`, the time law's power is `kw x heads`) and draws `PowerDraw x heads`.
- **The offcut bin** holds 200 plus 100 for each block in the bed (`BinOf`).
- A Core with no bed cuts nothing: "no bed: weld Laser Bed Blocks beside it".
- **The largest plate** is what the largest bed takes either way round: 32 m on one side and 16 m on the other (`MachineBlocks.MaxSide`
  and `MaxCells` blocks of 2 m; `HullLoft.CutPlateMaxCm`, `CutPlateShortCm`). A larger plate key is refused, and the Panel Designer's
  sliders stop there.
- **In the Production Showcase** the cutter's Run is wired to the orders console: press Start there before ordering a cut (its look line
  says it is held off).
- **Out Table.** An Out Table welded on the bed's far side (the side away from the Core, its -z face against the bed) is the cutter's
  Piece out: a conveyor off it takes the cut parts (`ConstructConveyor.Out`, `MachineBlocks.OutTable`). With none, a cut part lies on the
  bed. The Production Showcase lays one.
- **Look**: seams hide the rails, skirts and bridge where blocks are welded (`seam`, `seamFill`), so one bridge spans the whole bed and
  rails show on its outer edges only (the Core says `"coreSeams": false`, so only a weld to another bed block hides a block's seam: the rails beside the Core and beside the Out Table stay). While it cuts, the bridge and its
  heads follow the cut's outline over the blank lying on the bed (`LookPose`, the path from `HullLoft.CutOutline`), the beam glows and
  sparks fly where it meets the plate. The heads cut at once (`HeadPlan`, Laser Cutter Lab, Sean 2026-11-24): each rides the bridge on
  its own carriage; cuts that run through the same stations along the bed (an opening repeated across the sheet, a pair of corners) are
  one pass, a block of neighbouring heads taking one each, and the heads with nothing to cut run out to the bridge's ends, packed 0.36 m
  apart (a carriage is 0.34 m), pushed ahead of a head cutting out to the blank's edge, onto the end truck if need be. The plan is walked over the cut's own time; the time law is unchanged. Ports use `MachineLook.Port`. Body `#a8365e`.

- **Orders only.** A cut key is a named order; the cutter refuses anything else ("nothing to cut: a Panel Former's order", "too large for
  this cutter", "too tall for the bed", the key's own rule broken). Every other machine refuses a cut key: "a cut part is a Laser Cutter's
  order". Its Queue button adds its Order count of the head order's cut part; its **Design** button opens the recipe picker on the world's
  cut designs, and a pick orders that design at it (`CActKind.CraftNamed` with the cutter as its terminal).
- **No stock of its own.** Only the head order's blank is taken off the conveyor into Piece in (a formed panel by name, an extruded piece by
  its key), one at a time onto its bed (`CStore.JobAmount` 1); anything else waits on the conveyor. Its screen and look line say "needs
  BLANK on its bed". Cancel or Clear with an uncut blank on the bed drops it on the out bed as a loose part.
- **The cut** is a timed stroke: `seconds = 2 + 0.36 x edge (m) x thickness (mm) / power (kW)` (`ConstructLaserCutter.Seconds`), the
  edge being each cut's outline on the sheet less what runs along the sheet's own edges. Power is needed only while it cuts; no power or Run
  held off keeps the blank on the bed and the stroke where it stopped. Done, the cut part rides out of Piece out, or drops on the out bed.
- **The offcut** (the blank's mass less the cut part's) is counted in tenths of a unit (`CStore.InAmount` of `InMaterial`, saved and
  sent); whole units go into its bin as they add up, which a chute empties from its **Offcut** port (chutes can't feed it). Tenths of
  another material round to the nearest unit first. A full bin, or one holding another material, stalls it (`ExtrudeStall.OffcutFull`,
  "offcut bin full"), the cut part waiting on the bed. A cut costs power and time, never material.
- **Where orders come from** (phase 4): the Panel Designer's **Cut-outs** (openings and cut corners on the panel's sliders, up to six;
  a refused cut turns the readout red and holds ORDER), saved as a cut design and ORDERed like a panel; a Crafting Terminal's list (each
  linked cutter's cut designs: now with the blank in stock or on the bed, through a chain when a linked machine makes it); a blueprint's bill
  (`Bill.Cut`, its blank a Panel Former's or an Extruder's line; a bill line `{"step": n, "cut": "Cut Panel (...)", "count": 2}`; `--bill`
  prints "Cut panels"); a Building Station's step (`OrderFor`). A cut order at a cutter chains its blank (`ConstructLogisticsPlan.CutterInputs`):
  a formed panel asked of a linked Panel Former, a plate or flat bar of a linked Extruder, riding to the cutter tagged for it.
- **The Pane** (phase 6, `HullLoft.Pane.cs`; notes `laser-cutter-phase6-notes.md`): `Cut Pane (rA,B,C tT glass)`, glass cut to an
  opening's own outline (`A` along, `B` across, corners cut back `C`, `T` mm, 12 to 40), 7 mm short all round (an opening's socket is on the whole centimetre, up to 5 mm from its true middle). Its blank is the smallest
  flat formed glass sheet that holds it (`Formed Panel (curve LxW c0 r0 tT glass)`, sides rounded up to 5 cm, at least 20); the head cuts
  its whole outline. It welds by its one socket, `back` (the middle of its back face), to an opening's `o` socket, its front `T` mm out on
  the side the sheet faces. A square-cornered pane is one solid glass box (rounds pass it and break it); one with cut corners is a glass hull
  over a hidden box (a round stops on it and breaks it). The designer's **Glazed** box, only on an opening of 10 cm or more wholly inside the sheet, makes ORDER add one
  pane per glazed opening per panel (not saved with the design: a design is its cut key). A cut part like the others: an order, a bill's
  `Bill.Cut` line, a rack's kind, a Building Station's step, all by key.
- **Window tool**: `cutter`, `cutter order KEY [N]`, `cutter feed KEY`, `cutter await` (`Program.WindowShotCutter.cs`). The designer's `design cut rU,V,A,B,C | mK,A,B | clear | drop N | glaze N`; `ray PART U,V M D` deals D damage to what the ray hits (host).
- **Tried** (2026-11-13, Proving Ground, a former, a conveyor and a small cutter; host and a joined client): a 20 mm panel's window and
  corner (1.61 m of edge) cut in 6.9 s, the same at 40 mm in 11.7 s, a 5 cm plate in 14.1 s and a 10 cm plate in 26.2 s, each as the law
  says, on both peers; the tenths 0.6 + 1.1 gave a unit and 0.7 over.

Next: the designer's drawn plan of the sheet (cuts dragged by mouse) and cut plates designed there; the Showcase's cutter; a loose blank let go on the in bed taken in; F taking back a blank from the bed.

## Machine tiers

(History: the Smelter column is gone since 2026-11-24: the Smelter is a block machine with no tiers, [Refiners as block machines](#refiners-as-block-machines), and "Workshop Smelter" to "Plasma Smelter" load as its Core; the Foundry the same day ([The Foundry](#the-foundry)), "Workshop Foundry" to "Plasma Foundry" loading as its Core, and the Sawmill too ([The Sawmill](#the-sawmill)), "Workshop Sawmill" to "Plasma Sawmill" loading as its Core, so the Smelter, Sawmill and Foundry columns below are history; tiers are left only for the Drill and Saw Modules. The Assembler went the same way on 2026-11-21.)

Each of the machine lines comes in five tiers, one for each step of the threat ladder (zombies, raiders, military, the
sci-fi faction, each giving better loot): **1 Scrap, 2 Workshop, 3 Industrial, 4 Military, 5 Plasma**. Tier 1 has the plain name
(Saw Module); the others are named after their tier ("Industrial Saw Module", "Plasma Saw Module"). The Drill Module line went for the drill kit (2026-12-01, gathering-and-salvage.md "The drill kit").

The gathering modules are vehicle-sized. The table below kept the old drill line's rates beside the Saw Module's bin:

| Tier | Size | Solid body | Drill u/s | Saw u/s | Bin | Chute move | Power | Mass, health | Armour |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 Scrap | x1 | 1 m (drill 0.5 m) | 10 | 12 | 400 | 10 | 900 W | x1 | x1 |
| 2 Workshop | x1.25 | 1.25 m (drill 0.63 m), 1.5 m at its pads (drill 1 m) | 20 | 24 | 800 | 20 | 1,620 W | x1.5 | x1.5 |
| 3 Industrial | x1.5 | 1.5 m (drill 0.75 m, 1 m at its pads) | 40 | 48 | 1,400 | 40 | 2,880 W | x2.25 | x2 |
| 4 Military | x2 | 2 m (drill 1 m) | 80 | 96 | 3,200 | 80 | 5,040 W | x4 | x3 |
| 5 Plasma | x2.5 | 2.5 m (drill 1.25 m, 1.5 m at its pads) | 160 | 192 | 6,400 | 160 | 8,640 W | x6.25 | x4 |

Everything else is a building, large and unwieldy at every tier: a truck can't sensibly carry one, so production wants a base, a dedicated heavy carrier or (several of them) a mothership.

(The Assembler column is history: since 2026-11-21 the Assembler is a block machine with no tiers, [Assembling](#assembling).)

| Tier | Speed | Bin, input | Smelter | Sawmill | Foundry | Assembler (gone) |
| --- | --- | --- | --- | --- | --- | --- |
| 1 Scrap | x1 | 400, 200 | 3.5 m, 3.5 m tall, 5.1 t, 3 kW | 3 m, 3 m, 2.2 t, 1.8 kW | 4 m, 3.9 m, 7.7 t, 3.5 kW | 2 m, 2 m, 0.6 t, 1.5 kW |
| 2 Workshop | x2 | 800, 400 | 4.5 m, 6.3 m, 8.5 t, 5.4 kW | 4 m, 4.5 m, 3.8 t, 3.2 kW | 5 m, 6.1 m, 12 t, 6.3 kW | 2.5 m, 2.4 m, 0.9 t, 2.7 kW |
| 3 Industrial | x4 | 1,400, 700 | 6 m, 8.4 m, 15 t, 9.6 kW | 5 m, 5.6 m, 6 t, 5.8 kW | 6.5 m, 7.9 m, 20 t, 11 kW | 3.5 m, 3.9 m, 1.8 t, 4.8 kW |
| 4 Military | x8 | 3,200, 1,600 | 8 m, 6.6 m, 27 t, 17 kW | 7 m, 6.4 m, 12 t, 10 kW | 8 m, 6.6 m, 31 t, 20 kW | 4.5 m, 3.6 m, 3 t, 8.4 kW |
| 5 Plasma | x16 | 6,400, 3,200 | 10 m, 13 m, 42 t, 29 kW | 9 m, 9.9 m, 19 t, 17 kW | 10 m, 12 m, 48 t, 34 kW | 6 m, 5.8 m, 5.4 t, 14 kW |

A unit costs 90 J from a tier 1 drill and 54 J from a tier 5, 10% less a tier. A module's bin holds what its volume holds (size cubed, rounded), so
it takes about 40 s to fill at every tier. A machine's mass and health go by its size squared: 420 kg (Smelter), 240 kg (Sawmill), 480 kg (Foundry) or 150 kg (Assembler) a square metre of width, and 800, 500, 900 or 500 health.
Fitting time grows from x1 to x2.

- **A building, not a brick.** Boxes are in units of the machine's width (`BIG_WIDTH`), so every socket lands on the 0.25 m grid and a building has no pads. Each has a floor plate you step onto (2% of its width), stepped solids and
  open space: a Smelter or Foundry has an aisle across it, between the furnace and the tray, wide enough to walk through at every tier; a Sawmill is two open bays and a saw frame; an Assembler is an open frame with a low hopper at the back. Less than 55% of the bounds is solid.
- **Reach.** A part wider than 3.2 m a side (`ConstructEdits.BigPartHalf`) is reached at the point of its bounds nearest the eye, not its centre (`ConstructEdits.ReachPoint`): the attach tool, paint, configure tool, F and the look ray agree, and you use a 10 m machine from beside it. A smaller part keeps the old rule.
- **Spawning.** A part this size spawns clear of the player's corner distance and lifted out of the ground (`SpawnInFront`). The creative physics gun lifts up to 60 t; in survival the cap starts at 5,000 kg ([tool upgrades](../TOOL-UPGRADES.md) raise it to 80 t), so a heavy machine goes on by the attach tool or stays where it was built.

- **Data.** `"tier"` (1 to 5, default 1) in a part file, on any part; `storage.gather.rate`, `storage.refine.speed` (a multiplier on
  a recipe's `seconds`, default 1) and `storage.bulk.chuteLoad` (default 10, at least 10) carry the numbers.
  the part kit's `machine_tiers` (`Source/PartKit/Generators/MachineTiers.cs`, `--gen-parts machine_tiers`) writes the Drill and Saw Modules' 10 files from one
  table per line and `TierStyle.cs`: fix them, not their output (`--check` compares). The files are `DrillModule.json`, `DrillModuleT2.json` and so on.
- **Size.** Every box, bin and work box grows by the tier's size from the part's origin, the centre of its bottom socket. Collision,
  rays, the outline, ghosts and a player's push all read those boxes, so they follow. Only what hangs below the floor keeps tier 1's
  length: the bit is thicker but still reaches 1.2 m under the part, so a tier 5 drill suits the ground clearance a tier 1 does, and a bit
  still has to be within 25 cm of the ground. A hole is the same at every tier (radius 1.4 m, depth 1.5 m); `DrillShaft`
  reads the bit's world height, so it needs no change. A saw's blade and work box grow in full, so it reaches further
  (3.1 m round the work box's centre at tier 5).
- **On the grid.** Sockets stay on the 0.25 m frame grid: scaled, then snapped. A tier 2 module's 1.25 m body falls between two grid lines, so its
  side and back sockets stand on small solid mounting pads at 0.75 m (a drill's are at 0.5, 0.5, 0.5 and 0.75 m). Bottom sockets stay at the origin, side and back ones on the
  outer faces. A bit overhangs its base at every tier, so a drill goes at a base's edge or on a
  frame. A building needs a 4 m slab at least, and a tier 3 or bigger overhangs that: its bins and battery go on further slabs, clear of it and within a chute segment (8 m) of its ports.
- **The look and the shape.** Each tier of each line has its own solid body, proportions and details, written in the part kit's `TierStyle.cs`
  (`Palette`, and `Look(name, tier)`: `solid`, `detail`, and `hopper` when the body moves the input bin up or down); the numbers stay in `MachineTiers.cs`. A line reads as itself at every tier, and a tier reads the same across lines:
  - **Scrap**: lashed up. Rust in uneven tones, mismatched plates, timber, bolted-on drums. A timber derrick, a slatted crate, a trestle mill, a squat kiln, two odd kilns, a timber frame.
  - **Workshop**: built by a craftsman. Blue paint on cast iron, cream trim, rivets. A pillar drill, a square bin with a motor, a cast mill frame with a flywheel, a brick-bodied furnace with one stack, a matched pair of towers, a machine-tool frame.
  - **Industrial**: tall and busy. Concrete grey and safety yellow, pipes, valves, hazard stripes, ladders. A stepped tower with landings, a raised cab and twin arms, a full-width gantry, a blast furnace with a stepped ramp, a stepped tower pair and pipe bridge, a bridge crane.
  - **Military**: low and hard. Olive armour on slopes, pale stencil bands, sandbags, cages, no bare pipework. A casemate with a thin mast, a hull with a wedge nose, a low blade housing, a bunker furnace, a long bunker with stub stacks, a low shelter.
  - **Plasma**: clean curves. Dark rounded shells, glowing strips and rings, a violet core. A slim pod on a neck, booms with ring blades under a capsule roof, a standing ring round the blade, a ring chamber round the core, twin capsule pods, a slim frame with a ring for the arm.

  Fixed at every tier: the rates, bins, power, mass, health, armour, widths, the bit's reach, every socket and port, the trays, and the aisle. A building's height is a range of its width (`TierHeights` in the self-test); a drill's top is always its shaft socket. A big shape is a solid box drawn as a detail shape, the box itself `"hidden"`, so the collider stays boxes. Every machine says `"collider": "boxes"`, so with the compound collider a wedge or cylinder detail stays a look.
  **"Machine tier looks"** checks that tiers of a line differ pairwise in solid shape (cells of its own size) and in colour, that each keeps the line's signature, and that details stay clear of sockets, ports, bins, trays, aisles and the assembler's open front and near the machine.
  `"glow": true` on a part box draws it unlit and bright (never paintable here). `"front"` on a shaped box (`+x`, `-y`...) says which way its front end points, so a cylinder can stand up or a wedge slope any way; the box is still the one it fills. A part takes up to 256 boxes (it was 32 while each box was a draw; static parts are merged meshes now, docs/render/MERGED-MESHES.md), and a box may reach 16 m from its origin
  (`ConstructParts.MaxPartReach`), for the tier 5 stacks. A box may show its machine working (`"work"`: spin, stroke, glow, smoke; [Machine look](look.md#machine-look)); the tiers here do not use it yet.
- **The gate.** A deposit or a recipe may ask for a tier: `"minTier"` in `Constructs/Resources.json` and `Constructs/Refining.json`,
  default 1. Iron, stone, sand and wood are tier 1; copper is tier 2; gold is tier 3 (deposits; no recipe asks now: the Smelter's and the Foundry's gates went with their tiers). A drill or saw below it gathers nothing; the look
  line says "gold vein needs a tier 3 drill, this is tier 1" and still gives the nearest deposit it can work. A machine
  below it takes nothing: a chute's load stays in the source, F passes over that material, and the look line says why
  ("chute refused: copper ore stays in the source, it needs a tier 2 smelter, this is tier 1"; an empty one, "takes iron ore, sand (copper
  ore needs tier 2, gold ore needs tier 3)"). A drill taps the strongest deposit under it with anything left, so one over iron
  and gold where gold is stronger refuses, however much iron is there.
- **Rates in a step.** The 10 Hz steps add up exactly: a module's units are thousandths, a machine's work is thousandths of a
  tick, and a fast machine finishes several batches in a step. A step takes no more than the bin has room for, so nothing
  tapped is lost.
- **Chutes.** A move carries the larger `chuteLoad` of its two ends, so a chute keeps up with the machine it serves and two
  plain bins still move 10 a second.
- **The wire.** Nothing changed (protocol 114): a part's tier and the tables are data on every peer, and the refused material was already
  on the wire, so a client works out the same look line.
- **The inventory.** The tiered modules are in the **Production** category, sections Drills and Saws, in tier order (the Sawmills, Smelters and Foundries sections hold each Core with its blocks), with the sub-components in Components.

Not yet (choices made, the developer may change them): tiers cost what their recipe says in survival, but nothing unlocks them, since scanning isn't built;
a full tier 5 bin weighs what it holds (6,400 iron ore is 25.6 t, gold ore 51 t) and nothing
stops a truck taking that on; a drill's hole digs faster at a higher tier but is the same size; the Recycler has no tiers. **Self-test**: `Source/App/SelfTestMachineTiers.cs`,
run from "Gathering", "Gathering network", "Refining" and "Refining network".

## Assembling

The step after refining: an **Assembler** builds parts from what the chains make. Code: `Source/Constructs/ConstructAssembling.cs`, `ConstructAssemblingTable.cs`; generator: the part kit's `--gen-parts assembling`.

**Since phase 6 of retiring the Assembler (2026-11-28, [below](#retiring-the-assembler-2026-11-28))** an Assembler builds only what no
press and no oven makes (`BakeKits.OffAssembler`): the hand-held items no die presses yet, the giant parts no oven holds whole, and
(as well as their kits) the production machines' own parts (`BakeKits.Bootstrap`), so an old world with only an Assembler can build
its first oven or press. Its
upgrade modules, Gantry Carriages and Tool Bay are gone (retired stand-ins), so the bullets below on them are history; the table stays
whole as the bill of materials.

- **The machine** (block system, Sean 2026-11-21; design doc "Assembler on the block system"; parts `Constructs/Parts/Assembler`, generator `AssemblerParts.cs`; `MachineBlocks` family `assembler`). It has **no tiers**. The **Assembler** is its Core: a 2 m cell with the hopper on its top (Chute in), four tray cubbies on its front, Chute out on its side, its screen on -x, its own arm over a deck on its front half, and six **upgrade slots** on its back (sockets `module1` to `module6`, kind `tier`). **Assembly Bed Blocks** (2 x 2 x 0.4 m) welded beside it make the bed: the largest full rectangle next to the Core, up to 16 x 16 cells. **Mast Blocks** stand on the floor just *outside* the bed's four corners, welded to a corner block's side by their low sockets (`+x.low` ...), and stack: the shortest corner column sets the clear height, 2 m a mast block, 2 m with none (`CMachineAsm.Masts`). A **Gantry Carriage** welded on a bed block's `carriage` socket (its yellow rail edge) is one more arm: a bare Core has its own one, and the bed takes one a block, 32 a machine at most (`CMachineAsm.Carriages`, `MachineBlocks.MaxCarriages`). `storage.assemble` holds `capacity` (the fill's scale), `speed`, `chuteLoad`, `batches` (how many batches of each input it buffers an arm: 4), and `outAt`, `outDir`, where a body leaves a bare Core. Its `slots` are the tray.
- **Upgrade modules** bolt on the upgrade slots, any mix, any order (`AsmFit`, `ConstructAssembling.FitOf`): the tier pieces are its unlocking modules, each unlocking one kind of work whatever else is fitted: **Power Coupling** (copper, Copper Coils, Wiring Looms, Servo Motors), **Coolant Loop** (bronze, Bearings, Piston Sets, Turbine Stages), **Servo Rack** (gold, circuits, Circuit Boards, Control Units), **Plasma Conditioner** (levite, Field Coils, Levite Cores, anti-grav). Two more stack, 4 at most: the **Overdrive Unit** (build speed x2, draw x1.8, each) and the **Feed Buffer** (the hopper holds twice the batches, each). A module's own recipe needs no module, so a bare Core starts the ladder.
- **Fit.** A recipe's part has a footprint: its plan sides rounded up to whole cells (2 cm slack), either way round. The bed packs as many as fit (its **places**); the part's height must stand under the clear height. A bare Core builds a part up to 2 m a side (an Assembly Bed Block, so survival can start a bed). **Parts at once** = the smaller of its arms and the places: a wave of the recipe's seconds (divided by the Overdrive speed) builds one part an arm that has its batch in, every arm the head order's part. Each working arm draws the Core's 1.5 kW (x1.8 an Overdrive Unit). A part that doesn't fit says what to weld ("needs a 1 x 3 bed, this one is 2 x 2", "needs 4 m clear, this one has 2 m: stack 2 Mast Blocks on each mast column"); a missing module says which ("needs a Servo Rack on the Core"). A work order (a terminal's, a chain's, a station's) is refused by the same rules, so it never sits at the head of the queue for good: a part the bed or clear height can't hold now says what to weld, one bigger than any bed of its Core can grow (`BlockMaxSide`, `BlockMaxCells`) says so, and a missing module names it (`WorkOrders.AssemblerRefusal`, 2026-11-22: the frigate test run's 17 m decks and 33 m railgun were taken by an 8 x 8 m bed). A tool block isn't checked there: a chute from a Block Rack swaps it in. A body built on a bed is set down at its place on the bed for a crane, a Loader Arm or a Piece out conveyor (from an Out Table) to take; a place still holding the last one waits. `--machine-blocks BLUEPRINT` prints a machine's arms, masts and modules and what a few parts fit.
- **Looks and motion** (`AssemblerRender.cs`, drawn, nothing collides; posed from the store's progress byte and busy flag, so no wire change). A bed draws a runway rail along each long side over the clear height, on legs with a lamp each (green at work, amber waiting); a bridge on it over each column of working places, with a trolley, a hoist and a four-axis arm a place whose tool circles the part and flares while it welds; the kit shuttle running from the Core along the bed's edge at the wave's start; the job run on between the progress byte's sends at the recipe's rate; the part filling in from its base, its own boxes cut at a height that rises with the wave (at most 16 places drawn, 400 boxes a part); and the lift platen raising it at the end. Idle, one bridge parks over the Core's end. The Core has a power cabinet (breakers, gauges), a fan that turns at work, a tool rack with spare heads; a bed block a bolt row round its platen and a trench strip.
- **Hazards.** The machine never stops for people: a person standing on a working bed is struck and burned, 60 a second (the whole bed: a part goes to its first free place) (`ConstructAssembling.AddHazards`, through GameMachineHazards). The kerb's stripes are the warning. (The design's "thrown out" knock-back isn't done.)
- **Tool Bay and tool blocks** (Assembler PR 3; `AssemblerToolBay.cs`). A recipe with `"tool"` (`thruster`: thrusters, rocket engines, boosters; `tailor`: lift cells) needs that tool block docked in the Core's Tool Bay: a **Thruster Jig Block** or a **Sewing Table Block** (2 x 2 m, role `tool` in `machineBlock` with its `tool`) on a Core side socket (`+x`, `-x` or `+z`) its bed doesn't use, by its `dock` socket. `MachineBlocks` finds it at the rebuild (`CMachineAsm.Tool`, `ToolPart`; it joins the assembly and shows the Core's work); without it the state is `NeedsTool` and the look line names the block. The **Block Rack** is the Die Rack at 2 m bays (one generator, `PressParts.Rack`; Sean: "the die rack and the block rack the same piece"): two shelves, one kind a shelf, that hold tool blocks and dies. Tool blocks are physics-only, but a rack shelf holds them all the same (`ConstructStorage.RackHolds`); taken by hand, one leaves as a body; let go low over a rack's bay with the physics gun, it goes on the shelf (`ConstructTerminal.Shelve`). An Assembler hands a made tool block out as a body. Its three rows sit after the folded thruster and tailor rows (`Assembling.AfterFolded`), so no saved recipe number moves. **The swap:** a chute from a store into the Core takes the tool block its head recipe needs (`AssemblerToolBay.Chute`); at the start of the next step the old block goes back into that store and the new one docks in its place (`Deliver`, `Dock`); a swap that couldn't finish (no slot for the old block, no free side) is never started (`CanSwap`). Tool blocks on a rack are never refused at the Core (they wait). The look line names the store that holds the wanted block (a store chuted into the Core first, else one on its body: `AssemblerToolBay.HeldIn`). Not done yet: a Hall Crane, Loader Arm or carriage carrying the blocks (Sean: with the factory layout threads).
- **The recipe** is a setting (`"config": [{"key": "recipe"}]`): a choice filled from the table as the parts load, so the configure tool lists every recipe (a filter box stands over a long list) and a blueprint step names one (`"config": {"recipe": "Engine"}`). 0 is none.
- **The table** (`Constructs/Assembling.json`, format `call-of-slop-assembling/1`; `AssemblingTable`). Each recipe gives `output` (a part), `count` (default 1), `materials` (material: units), `parts` (part: count), `seconds` (at speed 1) and optionally `needs` (the upgrade modules it takes, written by the generator from its inputs), `tool` (thruster or tailor: the tool block it will need in the Core's Tool Bay, Assembler PR 3; not yet enforced), `techTier` (how advanced the part is, the old Assembler tier: faction vehicles weigh parts and loot tables cap them by it; the Assembler ignores it) and `minTier` (unused by the Assembler now). At most 6 inputs, one recipe a part. A physics-only part can't be an input, since no chute or hands can bring one, so a chain goes through **components**. A refused file gives no recipes and the reason (`--check-construct-parts`). A part a die presses from a standard blank has no row: it is pressed, not assembled ([The Press](#the-press)).
- **Components** (`Constructs/Parts/Components`, items, in the parts menu's Production category): Gear Set, Bearing, Piston Set, Copper Coil, Wiring Loom, Circuit Board, Servo Motor, Tyre Carcass, Steel Plate, Lens. The Control Unit part still loads but has no recipe: it folded into 2 Circuit Boards (Sean, 2026-11-28; [Retiring the Assembler](#retiring-the-assembler-2026-11-28)).
- **Written and generated.** the part kit's `--gen-parts assembling` holds 46 recipes by hand (every component, and what a player reaches for first) and generates 437 for the long tail from the part files, by rule: half a part's mass in its class's material, what its role must have (an engine's Piston Sets, a gearbox's Gear Sets, an actuator's Servo Motors, a logic part's Circuit Board), and the modules from what that needs. The Thruster Assembler's and the Tailor's rows went to the end of the one list (`tool`), so saved recipe numbers before them keep. Spawners, the Construct Core, a chest's lid and damage stages have none, nor do the weapon builder's generated parts. Fix the tool, not its output (`--check` compares).

| Example (by hand) | Takes | Seconds | Needs |
| --- | --- | --- | --- |
| Tyre Carcass | 4 rubber + 2 cloth | 5 | nothing |
| Wheel | 2 steel + 1 Tyre Carcass | 5 | nothing |
| Seat | 3 cloth + 3 steel | 5 | nothing |
| Engine | 20 steel + 2 Piston Set + 1 Wiring Loom | 20 | Power Coupling, Coolant Loop |

  (Gear Sets, Piston Sets, Wiring Looms, Circuit Boards and Bearings are pressed: [The Press](#the-press); [Retiring the Assembler](#retiring-the-assembler-2026-11-28).)
- **Input.** Materials sit in the mixed input, parts in the store's kinds. Chutes bring both, as many at once as you run: a chute from a bin brings a load of a material the recipe uses; a chute from a shelf or a Storage Volume brings one part a second that the recipe wants, passing over others. What it can't use stays in the source, and the look line says so. Each input holds up to `batches` of what a batch asks. F, in order: the held part if the recipe wants it, the materials it wants from what you carry, a part off the tray, then its input back, which clears a machine whose recipe changed.
- **Output.** An item lands on the tray, in a pile of 12 a slot, and a chute, F or a beacon takes it as from any slots; nothing can be set in. A physics-only part, or one too big for a slot, leaves as a body at the output point, its near side at the point, level, and owned as the machine is. If the world or a player is in the way (or there is no room for another construct) the batch waits with its inputs, draws nothing, looks again twice a second and says why. With a conveyor out of its **Piece out** each batch rides to a rack instead, and with a queue of
  **work orders** its head order sets the recipe ([Work orders](#work-orders), protocol 251); a status lamp stands over its screen, which
  lists the queue over Queue, Cancel, Clear, Up and Down, and an Order count setting.
- **Same rules as the machines.** The batch's inputs go when it is done, so power cut or broken loses nothing. It needs power in survival (`ConstructRecycler.Powered`), draws only while it works, and takes a **Run** wire. In creative (`CreativeRecycling`) it builds a batch a step, unpowered. Its input counts in the mass (`LoadOf`), and a broken one spills its input and tray.
- **Beacons.** A network reads the tray and can take from it. It never sees the input or fills the tray (`SlotCheck.OutputOnly`).
- **The look line**: "Assembler (Engine): in 12 steel + 1 Piston Set, tray 0 - needs 20 steel (a batch: 20 steel + 2 Piston Set + 1 Wiring Loom) - F: tip in your 8 steel". Worked out from the store and the table on either side.
- **The Assembly Bay** blueprint: an Assembler set to Engine with a Power Coupling, a Coolant Loop and an Overdrive Unit, a slab of bins, shelf, Chest and Battery beside it, and chutes to and from its ports.
- **Network (protocol 118).** The recipe is a setting; the mixed input is the Foundry's (bit 64), the parts input is a store's kinds (bit 16), and bit 128 of the flags byte adds u8 blocked and u16 refused part. The job is server-only, and a body is any other construct.
- **Performance.** `ConstructAssembling.Step` runs at 10 Hz and looks only at constructs with `HasAssembler`; a recipe is an array index; nothing allocates except the body a batch makes.

**In survival ([Creative or Survival](overview-and-playing.md#creative-or-survival)).** The Assembler is, with salvage, how parts come into being: nothing comes from nothing. Its upgrade modules need no module to make, but it can't start from nothing: a first Assembler, Foundry, Smelter and Sawmill come with the start kit (or the map). A Battery needs circuits, circuits need gold, and gold needs tier 3 machines, so the first Batteries come from the map too, or from circuits the Recycler gives for wrecked electronics. In survival the physics gun starts at 1,500 kg (a player's Lift Coils raise it), so a heavy built machine stays where it left until the attach tool fits it.

**Self-test**: "Assembling" and "Assembling network" (`Source/App/SelfTestAssembling.cs`): the table and its refusals; the size table, aisle and solid share; ore to metal and stone to steel, into an assembler by real chutes with a shelf of parts, an Engine leaving as a body; missing input, blocked output, power, Run, the module gate, a refused chute; items on the tray and down a chute; F; reach beside a Plasma Foundry; creative; allocation; a real host, a client and a late joiner. "Refining" drives the Foundry.

Choices made (the developer may change them): the recipes and every number; no named input ports (one port takes every chute, and the input sorts itself); physics-only parts can't be inputs, so an Engine can't go into a Monster Truck recipe; a machine buffers 4 batches an arm (x2 a Feed Buffer), and an Assembler on orders no more than its queued orders still need: materials for the head's part (`ConstructAssembling.OrderedBatches`: one Zero Day Keel takes 208 rubber, never 2,800), parts for every queued order that uses them (`PartRoom`, pooled); the tray is 4 slots of 12; one recipe a part and one output a recipe; outputs fit in a slot or leave as bodies; a parts input isn't drawn, only a level; a batch started under one recipe restarts if the recipe changes; generated parts from the weapon builder have no recipes.

## Build stations

The developer's intent: "encourage players to invest in a nice building area with connection to all their available parts". A build station is a
machine you attach to a base, power and chute to your stores; in its range it gives one building aid. Survival needs the stations; away from the
base you build by hand. Code: `Source/Constructs/BuildAids.cs` (the aids, the view, the one rule), `ConstructBeacons.cs` (states), `ConstructEditsAids.cs`
(server: who has what, parts, the gantry's reach), `ConstructMirror.cs`, `ConstructLine.cs`, `ConstructReplace.cs`, `Source/Game/GameSandboxAids.cs`
(view per player, `CActKind.BuildAid`), `Source/App/Program.SandboxAids.cs` (keys, modes, build bar), `Program.SandboxGantry.cs`, `Source/UI/UiBuildAids.cs` (the picker).

- **A station is an Inventory Beacon with an aid.** Its `storage.beacon` id names the aid, so power, Run, wreck, chute network, owner and range are the beacon's rules
  (`ConstructPartDef.Aid`), and in range it serves its network just as a beacon does: Tab opens on it, parts taken off go back to it. All stations on a build area share
  one battery circuit and chute network. `Constructs/Parts/Stations` is written by `Source/PartKit/Generators/StationParts.cs` (mass, power, shapes; the last box is the lamp).
  Ranges are in `Constructs/Beacons.json`. Recipes are in the part kit's `--gen-parts assembling` (tier 3). At most 256 beacons and stations, 64 networks.

| Station | Aid (key) | Range | Mass, power |
| --- | --- | --- | --- |
| Mirror Table | Mirror (M) | 90 m | 160 kg, 150 W |
| Line Layer | Line and fill (O) | 90 m | 180 kg, 150 W |
| Replacer | Replace (P) | 90 m | 170 kg, 150 W |
| Build Gantry | Gantry camera (U) | 120 m | 420 kg, 300 W |
| Selector | Box select | 90 m | 140 kg, 120 W |
| Blueprint Desk | Save and stamp | 90 m | 150 kg, 120 W |

- **The one rule.** `BuildAids.Free(infiniteParts)`: creative needs no stations (decision below). The server's `ConstructEdits.AidWhy` and the client's `Game.SandboxAidLive` both ask it.
- **Parts.** `ConstructEdits.TakeForAid`: creative makes them; survival takes from the inventory, then the network, then the hands. A physics-only piece (nearly all structure,
  all capital parts) is never stored or carried (decision 21), so an aid takes it from **loose pieces within 60 m**, yours or nobody's: a stock yard beside the build.
  Short: it places what it can and says how many are missing. Aiming MMB at a physics-only part with a mode on (or clicking one in the inventory) picks it for the aid; it needs the attach tool.
- **Mirror (M: off, side to side, front to back, up and down; Page Up / Down: move it).** The plane is the table's `mirrorAxis` and `mirrorOffset` settings (the configure tool shows them too, and they save with
  the part); in creative with no table it is the player's own. It is measured from the built-on construct's drive seat, else its root part, square to that part's axes, so one table serves every construct
  in range. A fit or a removal also happens to the image, in the same server action; a part across the plane is its own image. The image's turn is found by shape (`ConstructMirror.TurnOf`, cached):
  of the 24 turns of the part and of its Left / Right partner by name, the one whose boxes and sockets land on the reflected ones. A part with handedness and no partner takes the nearest turn and the HUD says so; a side with
  no free socket says so. The image of a stroke is not mirrored again. freeform-attached pieces aren't mirrored, and neither are the attach tool's socket and point attachments: only the held-part fit, the Line Layer and removal.
- **Line and fill (O).** Press on a ghost and drag: the run lies in the rest-frame plane square to the view at the press, along its two axes, so a straight drag is a row and a diagonal one a field (at most 400 cells).
  The pitch is the next matching socket along the row if there are sockets to follow, else the part's own opposite sockets, else its size. Each cell goes through `ConstructAid.FindFit` (a pose to a free socket, by the rules of a click), in order, so a cell lands on an existing socket
  or on the cell before it. Nothing is sent until the release, so a press with no drag is one part and a stroke never acts on what it made (the `SnapStroke` lesson); RMB cancels. One `BuildAidOp.Line` a stroke. The start part is stamped with its kind and place. The look line shows the run, what is short and the mass; the ghosts are made again only when the run changes.
- **Replace (P).** Aim with a part in hand (or picked) and click; with none, a click opens the picker: every part of the size class that fits, with what you have. The part keeps its index, so joins, wires and links stay;
  a link moves to the new part's matching socket, a routed link's port to the same name, else type and way. Its setting values carry over by key, its paint stays, its health stays as a share. `ConstructReplace.Plan` says why not: a connection that doesn't meet, something in the way, a store with something in it, a link with nowhere to go.
  It refuses joints that carry something, merged or builder receivers, volumes, hoses, freeform attachments, couplings and world links: take those off and fit the new one. The old part goes back as a part taken off does; a physics-only one is set loose above its place.
- **Build Gantry (U).** Aim at a construct (or nearest within range): the camera leaves the body, which stands parked with its inputs off. The mouse moves a cursor, **Left Alt** and the mouse orbits, the wheel zooms up to the range, the move keys slide the point. Every tool works along the cursor's ray.
  Page Up / Down steps a build plane (0.5 m): a ray that meets nothing crosses it, and the nearest free socket to that point takes the part. The server's reach check passes anything within the gantry's range of the station (`ConstructEdits.GantryReach`), never of the body. It ends on the key, on damage, if the construct goes, or when the station fails or the player leaves its range.
- **The build bar.** Bottom centre with a tool out: one icon per aid (green edge: on here; filled: in use; red edge: a station in reach but off; grey: none near), its key, and a line in the tooltip format for what is running. A refused key says why ("Line Layer: off - no chute network - link a chute to a store"), as does the look line on a station.
- **Network.** `CActKind.BuildAid`, u8 `BuildAidOp`, then its fields. `CBodyKind.Aids`, to its player on a change: state, range and distance of each aid, the mirror plane, the gantry flag. The view is worked out at 4 Hz with the beacons' nodes; nothing allocates in a steady tick and ghosts are made again only on a change.
- **World saves.** Stations are ordinary parts and the plane is a part setting, so a save needs nothing new. A player's own creative plane and the gantry aren't saved.

Decisions (the developer may change them):

- Creative needs no stations (`BuildAids.Free`, one line). The stations can still be built there.
- A station also serves its network as an Inventory Beacon does, so a build area needs no separate beacon. The beacon stays the cheap way (60 m, no aid).
- A mirrored, line or swapped part is instant, on top of the first fit's own time: the stations are what you paid for that speed.
- Loose physics-only pieces are the aids' stock, within 60 m of the eye (`ConstructAid.StockReach`).
- Line reach is the Line Layer's range from the eye, and in creative too. 400 cells a stroke.
- The plane steps 0.125 m, the gantry's plane 0.5 m. Being hit ends the gantry; the body isn't made immune.
- Keys: M, O, P, U, Page Up / Down, Left Alt (binds version 19).

## Build stations: the Selector and the Blueprint Desk

Two of the build stations (`Constructs/Parts/Stations`; the framework, ranges and rules for a station are the stations' own: a station is a beacon whose `storage.beacon` id names its aid, and
creative needs none, `BuildAids.Free`). The **Selector** (aid `Select`) works on a group of parts of one construct; the **Blueprint Desk** (aid `Blueprint`) saves a group and stamps it elsewhere.
Every action asks `ConstructEdits.AidWhy` on the server and `Game.SandboxAidLive` on the client; the reason shows on the look line.

**The selector** is a tool like the others, held model `Constructs/Tools/SelectorTool.json`, `ConstructTool.Selector`. It has no slot on the tool wheel (the wheel's compass is muscle memory): the full stop
(`SelectTool`, rebindable) takes it out or puts it away, the Tab inventory's Tools tab lists it, and stamping brings it out. Its reach is `ConstructEdits.AidReach`, 64 m from the eye.

| Input | What it does |
| --- | --- |
| LMB | Picks the part under the crosshair. Shift: adds it, or takes it away if it is selected |
| LMB, drag | A box in the construct's frame, corner to corner: every part it touches. Shift adds; Shift starting on a selected part takes away |
| LMB, drag from open ground | A box on the world, from just under the drag to 48 m above it, for mass selection: a construct whose middle is in it comes whole, one that only reaches in comes with the parts whose middles are. Shift adds. The ground is never selected or saved. Only what the player may delete, within reach |
| Double-click | The whole connected section: every part reached over links without crossing a joint |
| RMB, drag | A rectangle on the screen from the crosshair; the view holds still. It takes the parts whose middles are in it. Shift as above |
| RMB | Clears the selection |
| M, O, P, U | Move, copy, paint (the paint tool's colour; Reset resets), attach. The stations' switches on these keys are off while the selector is out (`Keybinds.Overlap`) |
| Delete, twice | Deletes the group |
| Comma | Saves it as a blueprint (needs a live Desk) |

**Placing** (move, copy, stamp): a ghost follows the crosshair and rests on what is aimed at, or floats at a distance (the wheel). R turns it, the arrows tip it (`GhostTurn`), LMB places, RMB or Esc stops. Aimed at a part
with a free structural socket on the construct's body it snaps there: the clip mates by its own free sockets, outermost first (K: the next one; R: the next spin). A copy or stamp stays up to place again. What lands free is **frozen
where it is** (`Construct.Frozen`, as the physics gun freezes), so a group doesn't fall as it lands; the physics gun lets it go. What lands on a socket is attached on (`ConstructPlace.FindJoin`, `ConstructWorld.Merge`). A selection in pieces
lands as a body each.

**Delete** in creative destroys the parts (containers spill). In survival they come back: through a station's chute network if it has room; else the hands, the backpack or the ground, for up to `MaxDrops` (16) parts. With more than that which can't
go on a network (physics-only, wrecked, or no network), those stay together as one body where they were, not a heap of 2,000 bodies. A refund past a full network is counted on the player.

**Paying** (survival, a paste or stamp): the ghost's line says how many parts are out of reach, and the server checks before it takes anything: the inventory, then the network (`TakeForAid`), and for a
physics-only part, which storage never holds, loose bodies of that part within reach. Short: the refusal lists what is missing, and if another player got there first what was taken goes back. A move costs nothing.

**The selection** (`PartSelection`) is a stamped list: each part with its type, place and turn, checked against the construct every frame. A part another peer renumbered is found again by its stamp; one that went drops out. The server gets it in chunks of
`MaxChunk` u16 part indices, with a hash of those parts' places and turns (never ids: extrusions differ between machines); a hash that doesn't match refuses: "that construct has changed".

**The clip** (`ConstructClip`) is a group held apart from the world: a construct in a `ConstructWorld` of its own, parts in the order a blueprint builds them, numbers in the rest frame they came from. `ConstructWorld.CopyPiece` makes one from a selection and puts one into the real world (a
design only: settings, paint, links, joints, routed links; not health, rounds or contents). A move doesn't copy: `ConstructWorld.CutOut` takes the parts out as they are, contents and all, through `SplitOff`, and what that cuts off falls away as a wreck as any removal does. The same selection gives the same clip
on server and client, so the ghost is what the server places.

**Time.** Selecting and painting are instant. The one structural edit is one tick; checks, payment, refunds, joins and a blueprint's build run as jobs of `ConstructEdits.SelectTick`, 2 ms a tick over all players. A big group's join links through the part tree (`AutoLinkMany`), so joining stays linear. Warm on a
7,921-part hull, 2,000 parts on the 2-core container under load: the request about 1 ms, the commit about 2 ms, the rebuild about 1.5 ms, `WriteFull` under 1 ms. A ghost draws its first `MaxGroupBoxes` boxes and a frame round the whole; the selection outlines its first `MaxOutlines` parts.

**Blueprints** go in the save folder's `ConstructBlueprints` folder, one file each, named after the blueprint (letters, digits, spaces and `- _ ( ) . '`, at most 32; a name in use asks). A file is a real blueprint in the shipped format, and goes by part name, so it can be dropped in `Constructs/Blueprints`. `ConstructClip.ToBlueprint` writes it: a step per part in the clip's order, on the
A saved blueprint records what is, not what the rules would make now. Each step has an `"at"` (the part's place, relative to step 0), so a part stands exactly there even if its socket link is 2 cm out or it overlaps a neighbour; its links are written out too (`"exactLinks": true`, and a step's `"also"`: `[step, their socket, its socket]` for each further link to an earlier step), and a file with `"exactLinks"` makes no others by parts landing on free sockets, because a clip's order isn't the order the parts went on and a free socket here could take one a later step needs; each link has `"laid": true` and `"hosts"` (each node's step), so only its ends and lengths are checked, never its route again, and a blueprint link can carry `"paint"`. A shipped blueprint needs none of these. All of a link's points are relative to step 0, because a selection doesn't start at the construct's origin. A link with an end outside the selection is left out, and the save window says how many; a refusal names what can't build.
earliest step it hangs on, by the sockets they meet at; a freeform attachment is a `"weld"` step, and a piece no link joins to the rest has no `"socket"`: it just stands at its `"at"`, and lands as a body of its own. A save is built back from its own text before it is written, and must give every part. Save needs only the client's copy, so it is a client-side action; the Desk check there is the client's. All 46 shipped blueprints without cargo round-trip. Contents and merged receivers' gun parts don't go in a blueprint (the save says so).
The Tab inventory's Blueprints tab lists them above the shipped ones, with a filter, Stamp and Delete (a survival inventory shows only these). A stamp goes up to the server as deflated text in `UploadChunk` pieces; the server parses it off the game thread, builds it step by step on a scratch world through the normal rules (`ConstructBuild.BuildSteps`), and refuses a part it doesn't have by name.

**Wire**: `CActKind.BuildAid` with `BuildAidOp.Select`, then a `Game.SelOp` (`GameSandboxSelect.cs`). Server: `ConstructEditsSelect.cs`. Client: `SelectController.cs`, `Program.SandboxSelect.cs`, `ConstructRenderSelect.cs`, `UiSandboxBlueprints.cs`.

Choices made (the developer may change them):

- A selection is one construct, unless a box from open ground or Shift reaches others (at most 256). On several, paint, weld and delete go to each in turn; move, copy and save say they need one construct.
- Free landings freeze; attached ones don't.
- Nothing on the wheel: a tenth segment moves every tool on it.
- Physics-only parts are paid in loose bodies near the player.
- A stamped blueprint's fuel and charge are what fitting new tanks and batteries gives (full), as for any blueprint.

## Production lines

The first step of the ore loop (the user, 2026-11-11: rooms and bases felt empty): machines that a generator can place in a row and a player
reads at a glance and runs from one place. Refiners first; the Assembler, Extruder and Recycler are to follow with the same pieces. Code:
`Source/Constructs/ProductionLines.cs`; the parts come from the part kit's `MachineTiers` and `PartScreens` (the lamp) and
the part kit's `control_parts` (the console).

- **Line state** (`ProductionLines.Raw`, `Of`): Running, Stopped (held off: its console or any wire into Run), Starved (empty or short of a
  batch), Blocked (output full or holding another material), Fault (an input it can't work) and No power. Worked out from the store and the
  construct's power on either peer, so nothing new is on the wire. A new state shows once it has lasted 0.3 s (a store's bytes and its Busy
  can come a packet apart), except the first look and Start.
- **The status lamp.** A box marked `"status": true` (an opaque detail) is drawn unlit in the state's colour: green with a bright band
  running along it (Running), dim white (Stopped), amber blinking 1 Hz (Starved), orange 3 Hz (Blocked), red 3 Hz (Fault), out (No power).
  `PartScreens.Mount(..., lamp: true)` grows the screen's plate by a band and stands the lamp in it, the screen's width and at least 0.1 m
  high, so it reads from 20 m where the operator looks. Machines are drawn part by part (a part with a store is never merged), so it costs
  one draw (six while running).
- **A recipe on a refiner.** The `recipe` setting: Auto (what is in the input picks it, as before) or one recipe its tier makes
  (`ConstructRefining.SetOf`, `RefineChoices`, filled as the parts load by `ConstructRefining.Attach`). A set recipe only filters what goes
  in, at a chute and at F (`Feed`, `MixTakes`, `TipMaterial`): what is already in the input is worked as ever, so a change never strands a
  load. The look line says "set to metal", and a refused chute "chute refused sand: set to metal".
- **The Line Console** (`Constructs/Parts/Controls/LineConsole.json`): a desk with a screen, logically a Switch. Wire its output to each
  machine's Run: those wires are the line (`ProductionLines.Machines` walks the construct's data routes from it). Its screen (panel source
  `line`, 10 rows) shows "Line running 2/3" and a row a machine: a marker on the picked one, its name in full ("Extruder 2" when the line has
  two of a kind, numbered in wire order), its state as a whole word in the lamp's colour (in a column as wide as the longest; when a name
  wouldn't fit beside it the state goes under the name), and a dimmer detail line: why it waits (Starved, Blocked, Fault), its recipe or its
  pieces and orders to go; every machine gets one when the rows allow, else the pick. A name too long slides along on the picked row and
  ends in ".." on the others. Its buttons are **Start/Stop** (flips the switch), **Next** (picks the next machine; the pick is the hidden
  `linePick` setting, and a new pick scrolls into view), **Recipe** (opens the recipe picker on the picked refiner, below; on an
  Extruder or Former it says there is none), and **Up** and **Down** (below). F on it flips it too. A new console starts stopped (the `startOn` setting changes that), so its machines are
  held until Start. On a flat battery it puts nothing out, and its machines say No power.
- **Text size and long lists** (2026-11-11, the user: "scroll on long lists", "smaller text"). Every part that shows text has a **Text size**
  setting (Display group, 50 to 150 %, default 100; `CfgKey.TextSize`, protocol 248): the screen is laid out in more rows and longer lines at a
  smaller size. The console's line page, its bill page and a machine's queue scroll: **Up** and **Down** on the screen page by its rows, and
  the mouse wheel scrolls while the crosshair is on the screen with empty hands. The place in the list is the viewer's own (`PanelRender`'s
  slot, never on the wire), with "3-8 of 14" at the right of the title. An order too long for a line takes two (its length and material
  under it); every other line too long ends in "..". A client is sent the first 32 orders of each list (`WorkOrders.Sent`).
- **The recipe picker** (2026-11-11, the user: "nice icons similar to the creative spawn menu"; `Source/UI/UiRecipePicker.cs`,
  `Program.SandboxRecipe.cs`). The console's Recipe button, and a refiner's or an Assembler's recipe row in the configure panel, open a
  window of tiles like the inventory's: the output's picture, its name and count, the inputs as small icons with their amounts, and the
  time a batch takes on this machine (its speed counted). Auto (a refiner) or None (an Assembler) comes first; the current recipe is
  outlined and marked "set"; a recipe the machine's tier can't make is dim, its reason on hover, and can't be picked. Past 12 tiles it
  has a search box, and an Assembler's list the inventory's category tabs (by the output part's category). A click sets it and closes;
  Esc or Close leaves it. From the console a tick box sets every machine of that kind on the line. The pick from the console is
  `CActKind.LineRecipe` (protocol 250: body, console, machine, the recipe setting's value in two bytes, a flag for all), checked as a
  finger on the console's button (reach to the console, its power, who may) and against the line (the machine wired to it, a value
  its recipe setting has, an Assembler's tier); from the configure panel it is the configure tool's own request. The tiles' texts are
  made once per machine kind; drawing it allocates nothing of its own.
- **A machine's own Recipe button** (2026-11-12, the user: "a select for the recipe so the user doesn't have to pull out the configuration
  tool"). Every Assembler (Thruster Assembler and Tailor too, all tiers) has **Recipe** among its screen's buttons, every refiner
  (Smelter, Sawmill, Foundry; its screen five rows, four of text) a Recipe button under its lines, and the Panel Former's **Preset** button
  does the same: a finger on it (Hands out) opens the recipe picker on that machine; a click on a tile sets it, Esc leaves it
  (`Program.MachineRecipePicker`, touch action `machine.recipe`). The pick is `CActKind.LineRecipe` with the machine as its own console
  (no new bytes): the server checks a finger on that machine's button (reach, power, who may) and the console's checks of the value (a
  tier too low is refused; `ProductionLines.RecipeRefusal`, `ConstructEdits.OwnRecipe`); a refusal comes back as a notice. Where this PC
  can't open the picker the touch steps to the next recipe. The screens say the recipe: an Assembler's second line its recipe, or
  "No recipe set" (the top line too when that is why it waits: "Press Recipe below"); a refiner's "Recipe glass", or "Auto: metal" (what
  the input makes) or "Recipe Auto"; a Panel Former's "Preset Hood". Another machine adopts it with one data line, a `machine.recipe`
  button on its screen, and its list in the picker (`Ui.RecipePickable`, `MakeRecipeSet`). The Assembler table no longer writes its
  recipe names over a Panel Former's preset list (`AssemblingTable.Fill`), which had left its Preset at the first preset.
- **The makers adopt it** (2026-11-12, `UiRecipePickerMakers.cs`). The setting a pick sets is `ProductionLines.RecipeKey`: a Fan
  Former's Makes (`fanKind`), an Airframe Former's Cuts (`wingKind`), else the recipe setting, so the same `CActKind.LineRecipe` serves
  them all (no protocol change). Every **Press** has **Recipe** beside **Pattern** on its die screen: the picker shows Auto, the fitted
  die's patterns (the part each is like, a kit icon when bay 2 wants one, "P2" for its Pattern number), then the patterns of every other
  die of its size, dim, one category tab per die ("Bracket (fitted)" first): what it could make with another die fitted. Its tiles are
  made per kind and fitted die (`Ui.RecipeVariant`); the picker closes when the die changes. Pattern still steps through them, and the
  bay cards are as they were. A **Die Lathe**'s die screen has Recipe: None, then every die of the lathe list with its time and its
  block's material; a die of another size is dim and refused (`ConstructPress.LatheCuts`, as its WrongClass stall). A **Fan Former**
  (all sizes) and an **Airframe Former** have a Recipe button on their four-row screens: the kinds, as swatches; size, blades and
  chord stay the configure tool's. The Fan Former's screen now names its kind ("Ducted fan"). The pick from a machine's own button
  marks its body dirty, so a client's screen shows it (it had stayed on the host until something else changed). For window shots,
  `picker` prints the open picker's tiles, `picker N` picks value N as a click does (a scripted click doesn't reach ImGui on a Windows
  desktop: the real cursor wins), `picker @PART` opens it on a part as its button does (a joined window can't fly its eye to a screen).
- **Resource icons** (`Source/Render/ResourceIcons.cs`). Every loose material has an icon: a small 3D stack of its family's shape in
  its colour, drawn from boxes and part shapes into the inventory's tile atlas (`SandboxTiles`, slots of `Kind.Resource`, made first
  and in a few frames; no image files). The family is `Recycling.json`'s `"shapes"` (ore, ingot, plank, log, heap, drum, gas, block,
  sheet, roll, board, crate, coil, beam, crystal; else ore for a name ending in ore, a heap otherwise); a dark material is lifted to a
  dim grey of its hue so its shape reads. They show in the recipe picker, the material painter's list and a beacon's Materials tab. A
  window that shows only a few tiles (`SandboxTiles.WantFew`, `Prefer`) has the resources and its own tiles drawn first, not the whole
  atlas.
- **Recycler and gathering modules** (2026-11-11, the user: "quality of life for some of these machines"). Both are line machines: the
  same six states, a status lamp, a row on a console wired to their Run, and a Data out (a gathering module has no screen, so a monitor
  on its Data out is its screen: `MachineScreens.Gatherer`). A Recycler is Starved with nothing in its intake, Blocked when its output is
  full or a wreck waits for room, Running while it breaks one. A Saw Module or a Rotary Head is Starved off a deposit or with no tree in reach,
  Blocked with a full bin or one holding another material, at Fault when the deposit or the trees need a higher tier, No power when a
  shaft drill's shaft isn't turning. Why it waits rides the store's `Blocked` byte (`GatherStall`; a Recycler's 1 = output full), sent
  and saved as it was, so no wire change. The look line starts with the state word ("Saw Module: 0/400 - Starved: no tree in reach;
  nearest deposit ..."). Lamps: the Recycler's over its screen (its part file), a module's on its hopper's or bin's back rim (`MachineTiers.ModuleLamp`).
- **Press and Die Lathe** on lines (2026-11-11): Running while it stamps or cuts, Starved waiting for a piece or a die, Blocked with its tray,
  its path or its Piece out conveyor full or cut, at Fault with a conveyor too narrow or the wrong size of lathe; from its stall byte
  (`ProductionLines.PressRaw`). Its lamp is a bar on the front of the crown's dark cap, over its die screen (`PressParts.StatusLamp`).
- **Console reading** (2026-11-11): the picked machine sits on a lit strip as well as its ">"; Auto reads "auto: next metal" from what is
  in the input ("auto: by its input" while empty); bill and queue sizes drop trailing zeros (0.25x0.25, 1m); at a big Text size the title
  keeps its count before the scroll mark ("On 2/3  1-2/3").
- **The mains** (2026-11-11, proposed). A Battery takes one wire, its isolator. When every working battery on a body has one and every one
  says off (`Construct.MainsOff`, `ConstructPower.Mains`, on the wire in the gear byte's top bit since protocol 247), the circuit gives
  machines nothing: `ConstructRecycler.Powered` is false for every production machine, recycler, gatherer and beacon it reaches, in creative
  too, so their lamps show No power. Logic, lamps and motors stay on the batteries, so the switch that opened it can close it. An unwired
  battery keeps the mains on, so builds from before have no change (creative machines still need no power at all).
- **Cost.** A stopped line costs what a held machine did (one store lookup a step); the console's list is walked only when its screen
  fills (4 Hz, in view) or a button is pressed; nothing allocates.

Proposed (the user's to confirm): the six states and their colours and blinks; the lamp over the screen rather than a beacon on top;
membership by wire; four machines on the screen; Auto as the default recipe; a console starting stopped. Next: the lamp and console for the
Assembler, Extruder and Recycler; a real moving part per machine family while it runs; a standard chute port height (1.0 m, in at the back
left, out at the front right) so a base generator lays machines in a row.

## Production monitors

Quality of life for the lines (the user, 2026-11-11: "when you connect the data out of the line console to a display, it will show its
queues and line status, but in different size displays"). No monitor part: any display shows a line. Code:
`Source/Constructs/ProductionLines.Monitors.cs`; the hook in `PanelRender.Fill`.

- **Data out.** A Line Console's outputs are **Run** (its switch: the line's wires, as before; an old wire is still Run), **Data out**,
  **Alarm**, **Running** and **Made**. Every refiner, Extruder, Wheel Former, Assembler, Press, Die Lathe and Piece Rack has a **Data
  out** too (an Extruder's first output stays its Length). A data link from a Data out to any logic Display part (readouts, signs,
  gauges, graphs, lamp banks; `ProductionLines.CanMonitor`) makes that display a monitor of its source: its own page is set aside
  while the link is intact. Several displays may hang off one source. The link is an ordinary data wire carrying nothing, so saves,
  blueprints, copies and joiners keep it. Recyclers, Drill and Saw Modules and every store (Materials Bin, Storage Volume, Parts Shelf,
  shelves, chests: `StoreMonitor.cs`) have one as well: a store's monitor shows its fill ("300/528 metal, 57%" and a bar, or a shelf's
  slots and each kind with its count, moving on by itself); tiny: "Storage Volume 57% metal".
- **Size.** A monitor's rows are its panel's height in 6 cm rows at its Text size, up to 16; a panel 2 rows or less shows one line as
  big as fits; a list that would be under 18 characters across takes smaller text (`MonitorRows`). So a Number Readout is small, a Text
  Sign medium, a Text Sign at 50 % or a Medium Number Readout and anything bigger a board.
  - **Tiny** (one line): "Line 2/3 running - 14 to go" (or "- 6 made"), in the worst state's colour.
  - **Small** (3 to 6 rows): a row a machine, its name (numbered as on the console, ".." when cut) and its state in full in its lamp's
    colour; a title when every machine fits under it.
  - **Medium** (7 to 14): the title with what it made, then two lines a machine: name and state, then why it waits, its recipe or its orders.
  - **Large** (15 up): "Production line - running n/m", "Made 6   To go 13   Stops at 6", a table (Machine, State, Queue: the head
    order's made/count and the orders after it, Doing: the detail line), then the Piece Racks the line's conveyors end at (through
    junctions and presses) with their fill, when there is room.
  - A list longer than its rows moves on a row every 2 s by itself and rests at each end (a monitor has no buttons).
  - A machine's monitor is its own screen laid out for the display (tiny: "Extruder: Extruding - 8 to go"); a rack's is its fill
    ("62% full, 131 pieces, 4 kinds"), a bar, and its kinds with counts.
- **Outputs.** Alarm is 1 while any machine on the line is Starved, Blocked, Fault or No power; Running while any runs; Made is the pieces
  (a refiner's batches, an Assembler's parts) made since Start, a number for counters, compares and readouts. Worked out on the server
  at 10 Hz (`ProductionLines.Step`); a wire carries them to lamps as any signal. **Stop after** (General, 0 to 9999, 0 off;
  `CfgKey.LineStopAfter`) turns the console off when Made reaches it; Start counts from 0 again.
- **Network (protocol 253).** Made rides at the end of `CBodyKind.Orders` (u8 n, then u16 part and u32 made per console whose count isn't
  0), sent when it changes. Everything else a monitor shows is what the console's own screen reads on either peer. Made isn't saved: a
  loaded world counts from 0.
- **Cost.** A monitor fills with the panels (4 Hz, in view) and lays out only when its card changes; finding its source is one walk of
  the body's links. Measured (a throwaway host and client over RakNet at 80 ms and 2 % loss, removed): 240 fills of the 16-row board
  (a minute at 4 Hz) 0 bytes, 0.054 ms each; every monitor's text equal on both peers, with the line running and with the mains off;
  the Alarm lamp 1 on both peers with the mains off; Stop after 6 stopped the orders line at 6 on both. The server step walks only
  bodies with a console.

Proposed (the user's to confirm): Data out as a port on the source rather than a monitor part; 6 cm rows and the four bands; the list
moving every 2 s; Made counting a refiner's batches; Made not saved. Not done: a monitor on another body (a world link); a line name.

## Conveyors

The large-piece link (the user, 2026-11-11: a chute carrying a 4 m beam "is not visually satisfying and breaks immersion"). There
are two connection classes: the chute, for small things and loose material, and one large-piece link that is laid like any link
and then set to a size. Its first carrier is the roller conveyor; cranes, carts on tracks and arms are to come on the same link.
Code: `Source/Constructs/ConstructConveyor.cs`; drawing in `RouteRender.Conveyor`; the rack from the part kit's `piece_rack_parts`.

- **Ports.** A `"conveyor"` port names its clear `"opening"` ([across, up], metres). Every Extruder and Wheel Former has an
  implicit **Piece out** on its output face, at the base die's bottom edge (opening: its largest section; a Wheel Former's widest by
  biggest across). The **Piece Rack** (pieces up to 1 x 1 m and 6 m long) and **Long Piece Rack** (2 x 2 m, 12 m) have a
  **Piece in** at their -z end and a `storage.pieces` block (`section`, `length`, `count`, `hold`: the box they pack into). A Press or Die Lathe has an implicit
  **Piece in** at each bay's socket ("Piece in", "Piece in 2"...; the line 11 cm under it, opening its largest piece across): a piece
  that arrives goes into the bay by the rules a loose piece left in its mouth meets (`ConstructPress.TakeFromConveyor`), and waits on
  the conveyor while the bay is full or refuses it (the press's look line says why).
  A Press or Die Lathe also has a **Piece out** after its bays (at its `outAt`, facing `outDir`, the machine's width across, up to 4 m):
  what it stamps that no tray holds goes on that conveyor (`ConstructConveyor.PutMade`). So a rider and a rack's kind are any part, a
  piece by its key or a stamped part by its id (`ConstructStorage.WriteDef`, protocol 247); a stamped part riding into a press waits.
- **Junctions** (the part kit's `conveyor_junction_parts`): the **Conveyor Splitter** (Piece in at -z; Piece out, 2, 3 at +z, +x,
  -x) sends each piece to its linked outputs in turn, past one that is cut, too small for the piece or has no room at its start;
  the **Conveyor Join** (Piece in, 2, 3 at -z, +x, -x; Piece out at +z) takes its inputs each in its turn. Large ones pass 2 x 2 m.
  A piece never splits: it crosses whole. Its ports sit on the edges' middles at the deck's line; a piece rides its *lead-in*
  (the input's end, the junction's middle, the output's start) with its front below 0 on the output and turns from the way it
  came to the way it goes as its middle crosses (`ConstructConveyor.LeadIn`, `CRider.ViaPlus1`); the piece behind stops short by
  as much of it as still lies on the input (`Tails`).
- **The link** is `RouteType.Conveyor`: routed, auto-routed, damaged, mended, painted and deleted as every routed link is; bends
  in 45 degree steps; it doesn't branch. A conveyor has one size, its width (user, 2026-11-11): it is clear
  above, so a piece fits when its section's larger side is no wider (`ConstructConveyor.Needs`). A new conveyor opens to the smaller of
  its ends' opening widths, no wider than its turns leave room for (`CRoute.ConvW`, cm; [Auto-routing](power-and-links.md#routed-links-decision-20)).
  `ConvH` stays in the wire, saves and blueprints and is ignored. Aimed at with the linking tool, the look line says
  "Conveyor 0.30 m wide (max 1.00 m) - wheel: width, R: widest"; the wheel sets the width 5 cm a notch, drawn at once, sent once the
  wheel rests, and the Reload key (R) sets it to the widest its ends and turns allow, sent at once (`RouteEditOp.Size`). The size
  change wakes the body: the machine retries the piece on its die at its next step. It is drawn as a roller bed the set width: a dark under-plate, steel-blue side
  rails (the paint), steel rollers every 0.3 m and amber chevrons on the rails pointing the way the pieces go.
  A straight vertical segment (steeper than `ConstructConveyor.ShaftSteep`, the same steepness past which no vertical curve is
  drawn) is a lift instead (Sean, 2026-11-23; `RouteRender.Shaft`): two mast rails in the paint either side of the line, open front
  and back, with a dark chain and lugs inside, flanges outside and chevrons up their faces; a foot plate and a drive housing where
  no shaft joins on. Its riders go up level on a carriage, facing the way of the nearest sloped or level segment
  (`ConstructConveyor.ShaftFacing`), not standing on end; a slope keeps the roller bed. Timing and spacing are the link's as before.
- **Riding.** A cut at the die (the Cut input or Cut every) with a conveyor out of Piece out puts the finished piece on it whole:
  the part leaves the construct and becomes a rider (`CRider`: its def, link, front in metres, health share, paint). Riders move at
  1 m/s (`ConstructConveyor.Speed`; 0.5 until 2026-11-14, when the user found parts took too long: protocol 318), front first, never closer than 10 cm, and the lead one goes into the rack at the end. The machine waits, the piece on its
  die, when the piece is too wide for the link ("conveyor too narrow: 0.10 m, piece needs 0.30 m - aim the linking tool at it: wheel
  or R to widen"; the screen says "Conveyor too narrow"), when there
  is no room at the start ("blocked: its conveyor is full": a full rack backs the pieces up to the machine) or when the link is cut.
- **Off the link.** A cut or deleted conveyor drops every piece on it as a loose body where it was, moving as the body moved, and so
  does a construct that goes on the server with pieces riding (deleted, destroyed, cleared as a wreck, fallen out of the world:
  `ConstructWorld.Remove`); one that travels takes them in its world copy (`keepRiders`), and a client's removal is the server's
  word. Pieces in a rack are kinds in its store, so a full rack costs no part slots.
- **A rack holds by volume** (`ConstructRackPack.cs`, 2026-11-11). Its room is its hold box, not a count: pieces pack in
  *columns*, one kind each, as long as the piece, laid along the rack; across a column stand *stacks* as many as the piece's width
  lets (2 cm apart), each as high as the hold lets (5 mm between layers). A piece goes on the lowest stack of the first column of
  its kind with room, else a new column opens in the first gap along the rack long enough for it (2 cm between columns); an emptied
  column's gap is reused and the columns after it stay put. So a Piece Rack takes 276 L Brackets or 20 beams of 4 m (0.2 m square),
  a Long Piece Rack 2,350 brackets or 216 such beams, or any mix. `count` stays a hard cap (2,000 and 6,000, above what the holds
  take of the smallest pieces: bounded memory and wire); at most 192 columns and 32 stacks a column. A piece that doesn't fit waits
  on the conveyor: "jammed: rack full", or "piece too long for this rack" / "too big across" (`ConstructConveyor.RackRefusal`).
  The columns are the store's state and go on the wire after its kinds (protocol 249); a save keeps the kinds, and the places are
  packed again on load. The look line and `ConstructConveyor.FillText` (for a console) say "62% full, 131 pieces, 4 kinds".
- **By hand.** A look ray meets a rack's stacks (past its own bars) and its hold, and riding pieces (a look only: shots don't).
  F takes the top piece of the stack looked at into the hands (`Give`: hands, backpack, else dropped; a physics-only piece lies
  beside the rack on the player's side); Shift+F drops up to 40 of that kind loose beside it; the physics gun pulls the top piece
  out where it lay and holds it. F on a riding piece takes it off its conveyor (the physics gun grabs it): the request names the
  conveyor and where the piece's front was, and the server takes the one nearest that (within 1.5 m); the pieces behind close up.
  A conveyor's look line, and its lead piece's, say why it waits ("jammed: rack full").
- **The rack shows what it holds.** Every piece at its packed place at true size within 50 m of the rack's near side, out to 130 m
  every piece less the boxes under 1/350 of the distance (14 cm at 50 m, 37 cm at 130 m), one box a column in its first box's
  colour further off (`RouteRender.DrawRacks`, the links' batch, from the store as heard; 30 m and no middle range before
  2026-11-27, Sean: the pads' pieces went to plain boxes too near).
- **Collisions.** The conveyor is a drawn link: shots and blasts hit its segments (health 120); players and bodies pass through it
  as through every routed link, and through riding pieces.
- **Network (protocol 244, riders 245).** A conveyor's size is 4 bytes after its link in a Full. `CBodyKind.Riders` sends a body's
  riders, the whole list, when one is added, arrives, crosses a junction or drops (and after a structure change), each by its
  piece's key, its front as an f32 and the link it came through; clients step them on by the same rule ten times a second
  (`ClientStep`: no arrivals or junctions, those are the server's word) and keep a piece's own front when the server's word is a
  little behind it, so nothing steps back. Measured at 80 ms and 2 % loss: a piece's middle moves at most 2.2 cm in a frame across
  a splitter. A store's slot or kind that is a run-time piece goes on the wire as `Extrusion.WireMark` and its key.
- **Saves.** After a body's behaviour brief: its conveyors' sizes, then its riders (link, front, health, paint, part name). An older
  save ends before them. A piece saved inside a junction loads at its output's start. Blueprints, copies and player blueprints keep
  a conveyor's size (`"size": [w, h]` in metres on a link, within what its ends take where it is built; without it, the limit).
- **Cost.** Nothing per tick: a 10 Hz step walks only bodies with riders, a few float operations a rider and a link's length once
  a step; only a piece in a junction costs a look at its lead-in; nothing allocates in a steady line. Measured on the 2-core box:
  200 riders on 20 links with 5 splitters, 0.05 ms a step (max 0.15 ms); a client's step 0.003 ms. Racks draw only when they hold
  something (their list is made with the caches).

Proposed (the user's to confirm): the wheel on the linking tool for the size (links have no configure panel); 1 m/s (was 0.5) and a 10 cm
gap; junctions as parts rather than branches of a link; three ways at a junction; the rack storing pieces by kind rather than as
fitted parts, drawing at most 24; F dropping the piece loose by the rack; riders passing through players (not reached: a piece as
a solid box against a player near it is the next step); a piece longer than its whole link refused.

## Smart logistics

Phase 1 of the smart logistics network (design 2026-11-12, the user's decisions D1 to D5 and answers Q1 to Q7): **Routers send pieces
where they are wanted, else to storage.** Code: `Source/Constructs/ConstructLogistics.cs`; the part from the part kit's
`conveyor_junction_parts`; the window tool's `logi` verbs in `Source/App/Program.WindowShotLogi.cs`.

- **The network** is one group of parts on one construct joined by intact conveyors and chutes, either way round (Q1: one construct).
  Its map (`LogiMap`, on `Construct.Logi`) is built on either peer from the links when they change (`Construct.RebuildStamp`; a
  conveyor's width bumps `Construct.LogiStamp`), never per tick: nodes, groups, Routers, destinations, each conveyor's length. Next
  hops are columns, one a destination, made the first time a piece is sent there (a shortest way back from it over intact conveyors,
  through Routers and Joins only: a Splitter deals in turn, so a way through it is no way), at most 4 a conveyor step. A way costs its
  metres plus 2 m a junction.
- **The Conveyor Router** (and the Large one): the Splitter's table, ports and port bytes, in logistics green, `"router": true`, 20 W
  (40 W). Its out arrows are lamps (`"way": 1..3` boxes: ahead, then the two sides in port order) lit orange when its last piece went that way
  to an order, white to storage, and all blinking red while the piece at its input is stuck; a low steel fence on the deck (`"fence"`
  boxes) swings 45 degrees toward the way. Deck lamps only, no post (Q6). Outputs: **Alarm** (1 while a piece is stuck at it) and
  **Moving** (pieces riding its network). Unpowered, it deals in turn like a Splitter and its lamps are out.
- **A piece's destination** (`CRider.Dest`, a store handle; `Tag`, the order; `Flags`, `LogiFlags` with the reason in bits 4-7).
  A machine's piece gets one as it leaves (`AtSource`) when its network has a Router: the oldest order at a terminal on the network
  that asked this machine (else any) for its kind, while the order's Asked is more than what already rides to it. A terminal's fetch
  from a store rides tagged for its order (and a store's way to the tray may now pass a Router: `RouteTo`). A piece with none gets one
  at its first Router: an order that wants it, else the nearest plain Piece Rack on the network with room for it less what already
  rides there (D5). Wants are read from the terminals' orders; no table is kept in phase 1.
- **At a Router** (`ConstructLogistics.Pass`, once per lead piece a step): the destination's way is one array read and one `Takes`.
  Its way cut or too narrow, its order closed or its tray full, it goes to storage as overflow (and is not offered to an order again);
  its way full for 5 s, the same; 32 junctions crossed (a Splitter sending it round), the same. With no storage that has room it waits
  at the Router, **stuck** (Q7): red lamps, Alarm 1, the conveyor's look line "held at the Router: no Piece Rack on the network has room
  for it"; it looks again every 2 s. Nothing is dropped.
- **Seeing it.** Aimed at a Router: "Conveyor Router: last piece Gear Set -> Crafting Terminal (order 1) - 3 ways out, 4 destinations
  (2 for storage)", or "holding ... - stuck: ...". Aimed at a riding piece: its name "on a conveyor -> Crafting Terminal (order 1)" or
  "-> storage: Piece Rack (its order closed)". A client knows the Router's choice from the riders it hears.
- **Net and saves.** Protocol 264: each rider in `CBodyKind.Riders` gains u16 destination handle, u16 order and u8 flags. A save's body
  gains a `LOGI` block after the stations' jobs (written only when a rider has a destination: per rider its destination part plus one,
  order, flags); an older build skips it, an older save loads with no destinations (they get one at their first Router).
- **Orders pull their inputs** (phase 2, one level; `Source/Constructs/ConstructLogisticsPlan.cs`). When a terminal's order is
  queued at an Assembler whose recipe needs parts, each part it doesn't hold or have coming is asked of another Assembler on the
  terminal's network: a chain entry (`ChainEntry`: maker, kind, asked, arrived, the Assembler that needs it, the root order) and a
  work order marked with it (`WorkOrder.Chain`, server only, 0 for the player's own). Every Assembler now has an implicit **Piece in**
  opposite its Piece out; the made part rides there as soon as it leaves its maker (its destination is the entry, with or without a
  Router) and is fed as a chute would (`WantsPart`, `FeedPart`); a part its head recipe doesn't use yet waits at its door. A 2 Hz
  step keeps entries honest: a maker that went or dropped the order is replaced (counting what already rides), a cancelled or done
  root's entries go and their unstarted orders leave their makers (a head order on the die finishes; its part goes to storage at the
  next Router). A link nobody makes stays open and the order's row says "waiting on Gear Set: nothing on the network makes it" (else
  "Gear Set 1/2 from the Assembler"). Loose material is not ordered (the user's answer: kept by levels). Entries are saved in the
  LOGI block after the riders (an entry's maker order is marked again on load, so nothing is asked twice); the row
  travels as the order's note. An order whose part went to storage says why in its row ("a part went to storage: ... - it is fetched
  from there"). Assemblers and Panel Formers are Router destinations (an Assembler's for its chained inputs; a Panel Former has no
  wants yet).
- **Deeper chains, stock first, rank** (phase 2b, the same file). From the step after an entry's maker takes its order, that maker's
  own recipe inputs are asked the same way (one level a step), at most `MaxDepth` (6) levels below the root ("waiting on X: chain too
  deep (6 levels)"), never a kind the root or an ancestor link is (a recipe loop: "recipe loop: the X needs itself"); an entry knows
  its `Parent` and `Depth`, and a link whose parent finished, went or changed maker goes with its unstarted order. Before a maker is
  asked, free stock of the kind in the root's network's stores with a conveyor way to the destination (`ConstructCrafting.RouteTo`,
  joins and Routers) is claimed for it (a `ConstructReserve` claim owned by the destination's store, id the entry's) and sent one
  piece a step with the entry as its destination; only the rest is made (a chute into the machine brings what it wants by itself,
  so stock behind a chute is not claimed). A maker is the Assembler already making that kind, else the shortest queue (one with no plain conveyor way last); a maker
  nothing leads from to the destination (no conveyor, chute, join, Splitter, Router, store, rolled-through bed or lifter edge, walked
  backwards by `ConstructLogisticsPlan.Leads`) is never asked, and the row says "no conveyor or arm leads from the X to the Y: link
  one"; a link whose maker stops leading there (an older save, a cut way) takes its lines back off that maker (`Unask`, a look every
  10 s). Before, such a maker made the pieces, they went to storage, and the link asked again without end (the Zero Day works' line
  Extruders and the Leg Pod Housing XL blanks, 2026-11-24). The chained
  line goes ahead of the first line in that queue it is an input for (else a machine asked for a part and for that part's input
  would wait on itself; that line has no batch under way, an Assembler starts one only with every input in). Cancelling drops a
  chained head line too when its Assembler has no batch under way. **Rank:** roots compete by priority class, then age (the user,
  Q2): every crafting order gets an age stamp when first stepped (`CraftOrder.Stamp`, server, not saved: stamped again in order),
  terminals and stations are stepped oldest open order first, each followed by its own chains (`ConstructLogisticsPlan.Serve`), so
  the oldest claims stock first; the entry table is kept in rank order (class, then the root's stamp), so a maker's piece goes to the
  best-ranked link, and a terminal's own order that asked the same machine for that kind earlier is served first. Every root is
  Normal until phase 3's priorities; stock targets will rank below Low. **The Building Station** is a root like a terminal (it is
  one by data): its craft orders chain the same way, and its panel lists the chained orders' lines under its note.
- **Line split** (2026-11-27, Sean: a station with an extrusion line on each side of its pick pads sent every extrusion job to one
  side; protocol 480). A Building Station's `lineSplit` setting (group Lines) says how an order it asks of its network's machines is
  shared over the alike ones of the same pass (a way to its pads, or none): Extruders and Formers with each other, Panel Formers with
  each other, Laser Cutters with each other (`ConstructCrafting.SplitAsk`; a Press, an Assembler and an oven are never split, ovens
  keep `LeastOven`). **Share** (the default) gives each piece of the order to the machine whose queued work would end soonest (work: an
  extrusion's length, 1 m at least, times the pieces left), so the lines either side of the bay finish together; **Whole orders** sends
  the order whole to the least loaded machine; **First line** is the old rule, the first machine that takes it. Ties go by the order's
  id, so a station's orders alternate. A machine that refuses the order (too short a run, too narrow a die, its pads can't hold the
  piece) takes no share, so a future line with other machines splits only what it can make. Zero Day Works II's line stations are
  laid with Share (`ZeroDayWorks2.Orders`); a player sets it with the configure tool on the station's Core.
- **Chain lines** (protocol 268). Each order's chain is made into at most 6 lines on the server (`ChainLine`: depth, kind, arrived,
  asked, maker, destination, stock claimed, the reason; "and N more"), only when they change, and sent with the order in
  `CBodyKind.Craft`; the Orders tab draws them indented under the order's row on both peers (`ConstructLogisticsPlan.LineText`), a
  link nobody makes in the fault colour. The LOGI block gains a third part after the entries: per entry its parent, depth, class,
  stamp and flags (an older phase 2 block loads as one level).
- **Press bays and Panel Former sheet** as chain destinations. A press's blank and part kit chain since Press phase 4 (they ride
  into the bay that takes them). A Panel Former's order now chains too: each panel asks **one blank** (`ConstructPanelFormer.BlankFor`, 2026-11-21: a Sheet the
  panel's flat size rounded up to 5 cm, at its thickness), less a blank lying on the bed for the head order; when no Extruder on the
  network takes it, the link waits and says what would make it, Die Blocks on an Extruder whose most section takes it, or Run-out Tables
  (`TooWideText`; the old "Too wide: make strips" setting is gone, protocol 423); a blank that
  arrives counts for its link. A maker with a conveyor way to the destination (`ConstructCrafting.RouteTo`: joins and Routers) is
  chosen before one without (a Splitter's line may still bring it, in turn).
- **Logistics settings** (phase 3, protocol 275; `Source/Constructs/StockTargets.cs`, group Logistics in the configure tool, added
  by code after every other setting so older slots keep their place). Piece Rack (not a tray): `storeKeep` "Keep what it holds" (0
  to 200, 0 off), `storePriority` (1 to 5, default 3), `storeTakes` (Anything, Only what it holds now, Nothing). Conveyor Router:
  `routerSpill` (Auto, Ahead, Left, Right), `routerHold` (off, on). Crafting Terminal and Building Station: `feedPriority` "Order
  priority" (Low, Normal, High). The rack's look line ends with them: "keeps 6 of each kind it holds (refills at 4); takes only
  what it holds; store priority 5" (either peer: made from the settings).
  Phase 5: a terminal's line queued at a shared maker goes ahead of unstarted lines of a lower class after the head (`ConstructLogisticsPlan.Ranked`; `WorkOrder.Rank`, server only: 1 a refill, 2 Low, 3 Normal, 4 High, a player's own line as Normal); a later change of the setting doesn't re-rank queued lines. A chain link nobody makes is asked again only when its network's look changes (`Seen`: links, rebuilds, each machine's queue, bin and settings) or after a minute (`RetrySteps`).
- **Stock targets** (design section 6). Within 2 s of a rack's `storeKeep` going above 0 (a scan of every body's racks every 2 s,
  `StockTargets.Scan`), each kind it holds becomes a target (at most 8; an empty rack waits for its first piece). The low mark is
  keep less a quarter rounded up, at least one (keep 20: 15; keep 6: 4). At or below it, with nothing riding to it and no refill
  open, the target asks one maker for keep less held and riding (no more than the rack's room) as a chain link flagged `Stock`
  whose root and destination are the rack (`ConstructLogisticsPlan.AskStock`); it never takes stock from other stores, only makes;
  its own inputs chain as an order's do. A refill closes when its pieces arrive, or when its maker is done or dropped it and nothing
  rides; the next opens no sooner than 5 s later. `storeKeep` 0 ends the targets and their unstarted orders. Targets are stepped
  after every terminal (2 Hz) and rank below every order (`Better`: Stock last, then class, then age). Saved in the LOGI block's
  fourth part (rack part, kind by name); a loaded refill is taken up again by its target, not asked twice.
- **Storage choice** with settings: a rack's `storeTakes` filter holds for storage and overflow (a store always takes a kind it
  keeps); the highest `storePriority` wins, a store that keeps the kind before any other, then the shorter way. A rack is a
  destination for its refill's pieces (they ride tagged to it, Router or not).
- **At a Router:** `routerSpill` pinned sends a piece for storage, or one with nowhere to go, out by that way (it waits if that way
  has no conveyor); ordered pieces follow their order. `routerHold` on: an ordered piece whose way is cut, too narrow or full waits
  at the Router with its order kept, marked stuck (red lamps), tried again every 2 s, instead of going to storage.
- **Order priority:** terminals are stepped best class first, then oldest open order; a root's links take its terminal's class.
- **The network board (phase 4, `ConstructLogisticsBoard.cs`):** a Router's third output, **Data out** (after Alarm and Moving;
  `ConstructLogistics.PortBoard`, `MonitorKind.Network`), linked to any display makes it the board of that Router's network, by the
  monitor bands: one line (`Network: 6 moving, 1 order, storage 57%`, or `STUCK at Router 1: Gear Set - no Piece Rack ...` in red);
  2-6 rows: a title, the stuck spots, the open orders, the stores; 7 rows up: the counts (`Moving Orders Stuck Running n/m`), then
  under headings the stuck Routers with the piece and reason, each open terminal order with its state (where it is held up in amber)
  and its chain lines (maker, or why nobody makes it), the machines with their state and head order, the stores with fill and keep,
  the Routers with their last piece and settings. A long list moves on by itself. Either peer, from what it already holds; names
  of pieces cached once a kind. **The plan map (phase 4b, `ConstructLogisticsMap.cs`, `PanelDraw.Map`):** 15 rows up on a panel
  0.8 m wide or more, the board is a plan from above (the two axes the network is widest on) between the title and a two-line
  caption (the stuck spot or `All moving`; the counts): conveyors as lines (cut: red dashes), machines as squares in their lamp colour
  with a two-letter tag, stores as boxes with a fill bar, Routers diamonds, Splitters triangles, Joins dots, pieces as dots (orange an
  order's, white storage's, red stuck), a red ring blinking round the first stuck Router. A `NetPlan` per body and network keeps the
  lines and nodes until the links change; dots, states and fills are made at each fill (nothing allocated). A store with a keep shows an amber tick at the fill
  that keep of each kind it holds would make (`NetPlan.KeepMark`); a Router a bright stub along the way it last sent a piece (phase 4c;
  a fill costs 1-2 us on the showcase, 17 nodes and 130 riders, nothing allocated). Not yet: dots gliding between fills. The Production Showcase's NETWORK BOARD (a Medium Text Sign in the
  back aisle at x 44) shows it; the window tool's `panel Conveyor Router` prints the plan's counts.
- **The Router's screen (phase 4, `RouterScreen.cs`, panel source `router`):** a low dark plate on each side face's frame, under
  the side ports' conveyor beds (no post: Q6). Lines: what it is doing (sent, STUCK, waiting, no power), its last piece and way and
  whether to an order or storage, the destination or the stuck reason, its settings. Buttons **Spill** (steps `routerSpill`) and
  **Hold** (toggles `routerHold`), labelled with the current value, under the configure tool's rule (`router.spill`,
  `router.hold` in `PanelTouch`); the setting rides with the body, so nothing new is on the wire. A conveyor on a side hides that
  side's plate from a standing player (the other side's stays readable).
- **A Router's name** (phase 4c, protocol 291): a Router holds one text slot (`TextSlots` 1, set for every `"router"` part), set in the
  configure tool's **Name** box (F with Hands still presses its screen's buttons: `ControlFrame` skips Routers). An unnamed one keeps
  its number on its network (`ConstructLogisticsBoard.RouterNo`). The board (title, stuck lines, Routers list, the map's caption), a
  conveyor's held line (`JamText` 8) and an order's note while a piece of it is held (`ConstructLogistics.HeldNote`: "held at North
  Gate: ...") use it. It rides as any part text does: CBody's text tail, the world save, a blueprint step's `"text"`.
- **Window tool:** `panel Conveyor Router` also prints the board at 16, 6 and 1 rows; `logi name PART = TEXT` (a part's text through this peer's own message: stand near it first), `logi list [FILTER]` (the terminal's list rows); `touch LABEL @ PART /N` picks the part's
  N-th screen; a low screen's touch stands the player in front looking down, and a joined client lands before it aims.
- **Not yet (phase 3's rest):** the terminal's Stock tab and `CActKind.StockTarget` (a target for a kind the rack doesn't hold),
  `feedPriority` on machines and `linePriority` on Line Consoles, a material in `storeTakes`, High chains inserted ahead in a
  maker's queue, rounding a refill to the maker's batch, targets on bins (bulk: phase 5), blueprint `"targets"`, store monitors' rows.
- **Not in phase 1:** chains (orders pull their inputs), stock targets and overrides, the Router's settings (`routerSpill`,
  `routerHold`) and screen, the network board (all since added: phases 2 to 4), press bays and the Panel Former as destinations, the source's own "no storage" stall
  (a full network backs up to the Router, stuck, and the line behind it backs up to the machine as today).
- **Showcase:** the Assembler's Piece out runs to a Router; its way ahead to the part rack (storage), its way 3 to a Join before the
  Crafting Terminal's side. Line A keeps its plain Splitter (the press is fed in turn until Press phase 2 gives it orders). A second Assembler on the panel strip's floor feeds the first's Piece in: "ORDER A CLUTCH: THIS ASSEMBLER MAKES ITS GEAR SET".

## Work orders

The first step of automated vehicle building (the user, 2026-11-11: "every exact part to be built", a machine working through a queue
of sizes, another material another line). An Extruder or a Wheel Former takes **orders**, each setting its own section, size and length
and how many to make; a Line Console holds a **bill** and deals it to the machines it runs. Code: `Source/Constructs/WorkOrders.cs`
(`WorkOrders`, `ConstructBill`); the machine's side in `ConstructExtruder.Work`; the parts from the part kit's `extrusion_parts` and
`control_parts`.

- **An order** (`WorkOrder`) is a piece's whole key (shape, section, width, height, pipe wall, length, material; a wheel's length 0) and
  a count, 1 to 999; or a catalogue part and a count, which an Assembler takes (below).
- **The Assembler's orders** (2026-11-11; since 2026-11-21 the one Assembler, its modules in place of tiers). Every Assembler, Thruster Assembler and Tailor takes an order for a catalogue part its family
  has a recipe for at its tier (`AssemblingTable.Of`: one recipe a part); else the reason: "no recipe makes the Rudder", "the Bearing needs
  a tier 2 Assembler (this is tier 1)", "the Capital Jet is made by a Thruster Assembler, not the Assembler", a full queue. With a queue
  its head order sets the recipe (`ConstructAssembling.RecipeOf`), chutes and F feed that recipe, Starved names the missing input, and each
  batch counts its parts made (a recipe that makes 2 may make one more than the order asks); an empty queue waits ("Waiting for orders").
  Queue makes one order of its Recipe setting and Order count. Its screen, lamp, buttons and line state are the Extruder's (below).
- **Piece out on an Assembler.** Every Assembler has an implicit **Piece out** conveyor port at its output point (`outAt`, facing
  `outDir`, the machine's width across). With a conveyor linked, each batch rides it whole to a rack (`ConstructConveyor.PutMade`); a part
  too wide for the conveyor goes to the tray when a slot takes it, else waits ("refused: the part is too wide for its conveyor"); a full
  or cut conveyor holds the batch ("blocked: its conveyor is full"). With none linked, the tray and the output point as before.
  Measured (a throwaway probe, removed; host and client over RakNet at 80 ms and 2 % loss, the showcase in a creative world): the bill's
  three catalogue lines made in order and racked, the rack equal by kind on both peers; a Rudder line kept with "no recipe makes the
  Rudder" on the client's console; an idle Assembler's step 0.0001 ms, 0 bytes; 200 orders queued: the assembling step 0 bytes a call
  (worst 0.02 ms), whole server ticks median 0.014 ms, worst 0.8 ms; a save and a reload kept all 196 orders left.
- **The queue** is the machine's own (`CPart.Orders`), at most 255 orders, so it moves with the part. A machine with a queue, even an
  empty one, works its orders and nothing else: idle with "waiting for orders" when it runs out, so a finished bill spills nothing.
  **Clear** drops the queue and the machine is back on its own settings. The head order replaces the settings: an Extruder grows its
  section and cuts at its length; a Wheel Former grows the width, then the diameter, and cuts. Each cut piece that is the head's counts;
  at its count the head goes and the next begins with the next piece. A piece on the die that isn't the head's (the head was
  cancelled) is cut off as it is. Pieces leave by the Piece out conveyor, or drop as before. Run held (the console stopped) holds the
  queue.
- **Accepting.** `WorkOrders.Refusal` gives one reason and a refused order is never queued: the wrong family (an Extruder takes
  sections, rounds and pipes; a Wheel Former wheels; a Fan Former props; an Airframe Former wings and its presets: [below](#a-formers-orders)), a size past the die as it stands
  (Die Blocks counted) or the machine, a length off the 5 cm step or past `maxLength`, a wheel smaller than the machine's first, a
  section that can't be meshed, a material its table hasn't, a full queue, and **another material**: a machine fed metal refuses an
  order in wood ("the Extruder is fed metal: an order in wood is another line"). An empty bin takes any; it then waits Starved with
  "needs metal for its order" until its chute brings it.
- **At the machine.** Every Extruder and Wheel, Fan and Airframe Former has a status lamp over its screen (the line's colours) and three buttons under
  it: **Queue** (one order of its settings as they stand and its **Order count**: an Extruder's section and Cut every, a Wheel Former's
  Order width and Order diameter; the material its bin holds), **Cancel** (the head) and **Clear**. The screen shows stock, the piece so
  far, the orders and pieces to go and the next three, the head marked.
- **The bill** is the Line Console's. Its fourth button, **Bill**, turns the screen to the bill page, where the buttons are **Add** (one
  line of its Bill line settings: Kind, Profile, Width, Height, Pipe wall, Length, Material, Count), **Send**, **Clear** and **Line**.
  Send deals each line whole, in order, to the console's machines (its wires into their Run) that accept it, round robin on from the
  last that took one; a line none takes stays with the first refusal on the screen (on every peer). The line page lists Extruders and
  Formers with their pieces to go ("own": on their settings), and Assemblers with their parts to go or their recipe. A Send deals catalogue
  lines to the Assemblers and pieces to the Extruders and Formers; a line kept names the reason of a machine of its kind.
- **A blueprint's bill.** `ConstructBill.FromBlueprint` lists everything a blueprint needs: extruded and formed pieces by key, catalogue
  parts by part, each with a count, and its **link stock**: metres of each link type (wire, power cable, pipe, shaft, chute, ammo feed,
  conveyor), measured on the blueprint built in a scratch world. `ToConsole` puts the pieces and the parts a recipe makes on a console's
  bill (the building station will call these). `--bill "NAME|NAME..."` prints it grouped (extruded, formed, catalogue by category with
  the recipe, family and tier that make each part or "no recipe", links) with totals, to `callofslop.log`. Of the shipped blueprints only
  Fabric Flyer and Sky Crane need pieces, and those are fans and wings. What has no recipe (ten vehicles, 2026-11-11): hull lofts (each
  vehicle's own), the weapon builder's gun parts (receivers, barrels, sears, splitters) and the flight surfaces and rotors (wings,
  elevators, ailerons, flaps, rudders, fins, props, rotors). A blueprint's `"bill"` line may name a catalogue part:
  `{"step": n, "part": "Gear Set", "count": 4}`.
- **Network (protocol 246).** `CBodyKind.Orders`, per body when a queue or bill changes, after a Full and to a joiner: each list's
  part, totals, note and its first 32 orders (22 fixed bytes each; three before protocol 248). A client holds only those: all a screen shows.
- **Saves.** After a body's conveyors block (an empty one when it has none), its lists in full: materials and parts by the save's names.
  An older save ends before them. A blueprint carries no machine queues (a blueprint is a design, not a job); a Line Console's bill may ride
  in it: `"bill": [{"step": n, "piece": "Extrusion l-angle 20x20x75 metal", "count": 2}]`, put on that console as it is built
  (`ConstructBill.ParseLine`, `FromLine`; the Production Showcase's). A bill holds orders, never material. Copies and player blueprints don't
  write one yet.
- **Cost.** An idle machine or an empty queue costs a null check (measured: the Extruder step 0.0005 ms, 0 bytes); a 200-order queue on
  two machines 0.03 ms median, 0.4 ms max a step on the 2-core box. A step allocates only what a working Extruder always did: a new
  piece def the first time a key is grown (about 2.5 KB) and the body or rider it cuts. The console's machines are walked only on Send.

Proposed (the user's to confirm): the Line Console holding the bill rather than a new desk part; its wires into Run as the order links;
a machine with a queue working orders only, Clear going back to its settings; an empty bin accepting any material; whole lines dealt
round robin rather than counts split across machines; the queue and bill bounds (255 orders, 999 a line); a cancelled head's piece cut
off as it is; blueprints carrying no orders; an Assembler's order counting parts made by whole batches; with a Piece out conveyor linked, every
batch riding it (a part too wide goes to the tray if it fits there). Next: the building station issuing a blueprint's bill.

### A former's orders

The Fan and Airframe Formers take [work orders](#work-orders) as the Wheel Former does (2026-11-13; notes and open choices:
`docs/sandbox/design/formers-work-orders-notes.md`). Code: `WorkOrders.FormerRefusal`, `ConstructExtruder.GrowWhole` and `CutAs`,
`FormerPresets.cs`. No wire change.

- **An order** is a prop by its key (`Extrusion fan0.straight.3 0x220x0 steel`: kind, blade style, blades, diameter) or a wing by its key
  (`Extrusion wing-aileron 50x0x200 steel`: kind, chord, span), or a catalogue part that is a **preset**. The head order replaces the
  settings: the piece starts at its kind, blades or chord and parts off at the order's diameter or span. Refusals: the other former's
  shape, a material its table hasn't, a size past or under the machine, off the 5 cm step, a full queue, a bin fed another material.
- **At the machine**: lamp, queue, Queue, Cancel, Clear, Recipe, Up, Down and an Order count (part kit `extrusion_parts`). Queue orders its
  settings in the bin's material. A Line Console's bill deals fan and wing lines and preset parts to them; a blueprint's bill line may name a
  fan or wing piece or a preset part.
- **Presets** (`Extrusion.json` `"presets"`, `{"part", "piece"}`): a catalogue wing a former makes exactly, by the same flight numbers and
  mass from its key. An order for it grows the key's piece, paid by volume, and at the cut the **catalogue part itself** comes off in its
  place (by the Piece out conveyor as a made part, else dropped where the piece lay), so blueprints keep the part they name. Twelve: the
  Wing Segment, Short Wing Segment and Swept Wing L and R, Small (tier 1 Airframe Former), Medium and Large. `--former-presets` compares
  every catalogue wing, control surface and rotor with the key a former would cut and fails when the list is wrong. What stayed (no
  recipe, from wrecks, as before): control surfaces, fins and tail planes (mass differs), Narrow and Fabric segments (aspect, lift),
  Capital surfaces (too big) and every rotor (power, rpm and mass differ). Catalogue wings and rotors never had an Assembler recipe, so
  nothing moved off the Assembler. `--bill` lists a preset as `formed (Airframe Former, KEY)`.
- **Not yet**: the Crafting Terminal lists no former's parts and a chain doesn't ask a former (`ConstructCrafting.MachineMakes`).
- **The Crafting Terminal and chains** (phase 4c): the list shows each preset a linked Fan or Airframe Former takes (`ConstructCrafting.Catalogue`),
  an order for one goes to that former, `MachineMakes` names it in a recipe's missing line, and a chain link for a preset may go to it
  (`ConstructLogisticsPlan.FindMaker`). Catalogue wings are physics-only, so no Assembler recipe takes one and a chain never asks for one today.

## Crafting terminal

The user (2026-11-11): "a crafting terminal, which basically will give you a list of what you can possibly make with what's currently
in the network. Similar to the creative spawn menu... if a player wants to make one or two of a piece to build freely within the
world, it can be simple and easy to use." Code: `Source/Constructs/ConstructCrafting.cs` (the network, the list, orders, the wire,
saves), `ConstructReserve.cs` ([Reservations](#reservations)), `Source/UI/UiCrafting.cs` and `Program.SandboxCrafting.cs` (the
panel); the part from the part kit's `crafting_terminal_parts`.

- **The part** (`Constructs/Parts/Crafting/CraftingTerminal.json`, 2 by 2.5 m, 80 W): a desk with a screen at standing height, a
  sorter cabinet with a chute hopper behind it, and a low tray along its right. It is a Piece Rack with `storage.pieces.crafting`
  (`IsCraftTerminal`): the tray is the rack's hold (0.8 x 0.8 m across, 2.3 m long), so it packs by volume, draws what it holds, and F on
  a stack takes that part, by the rack's code. Ports: **Piece in** (conveyor, the tray's back), **Chute in** (the hopper) and
  **Orders** (a data input). Its screen (panel source `craft`) shows what it sees, the tray and its first four orders.
- **The network** (`ConstructCrafting.NetOf`), on the terminal's own construct: every part joined to it by intact conveyors and
  chutes, either way round, through junctions, machines and stores; and the machines of every Line Console whose output is wired into
  its **Orders** port (`ProductionLines.Machines`), with what those machines are joined to. The wire runs console to terminal, so
  nothing new reaches a machine's Run. Machines are Assemblers, Extruders and Wheel Formers (64); stores are racks, shelves,
  chests, volumes and bins (64); refiners are noted for chains (16). It is cached per terminal under a hash of the body's links and
  part count, looked at when an order is placed or stepped, a panel is drawn or the look line is made: never per tick. The look
  line: "Crafting Terminal: 4 machines, 8 stores, 1 console - tray empty".
- **The list** (`Catalogue`, worked out on either peer from stores, links and queues: nothing of it is on the wire): every part in
  linked stores that isn't reserved ("in stock 6"); every recipe a linked Assembler family makes at its tier; from each Extruder
  four sections (solid bar, hollow box, I-beam, L-angle) at 0.1 and 0.2 m in 1, 2 and 4 m, in the material it is fed, where its die
  takes them; each Wheel Former's first wheel. A row is **now** (a batch's inputs are in the machine or in linked stores), **chain**
  (every missing input is itself made by a linked refiner or Assembler: one level) or **later** (the machine exists, inputs
  missing: "needs 4 rubber, 2 cloth").
- **The panel.** F on the terminal (not on a stack in its tray) opens it: tabs **Make**, **In stock** and **Orders**, a search box,
  and the recipe picker's tiles (picture, name, inputs as resource icons, a badge line: "in stock 3, can make", "can make",
  "can make: chain", or what is missing). A dim tile can't be ordered; its reason is on hover. A click selects; the bar below has
  1, 5, a count box and **Order**. Orders lists each request with its state and **Cancel**. Esc closes; it closes on a local reset,
  when the player walks off or dies.
- **An order** (`CraftOrder`, at most 32 open a terminal; `CActKind.CraftOrder`, checked as a finger on a console: reach, power, who
  may) is fulfilled by a 2 Hz step that walks only bodies with open orders (`ConstructCrafting.Step`):
  1. **Stock first.** It reserves what is free in linked stores. A rack whose **Piece out** (an implicit port at every Piece Rack's
     far end) has a conveyor to the terminal's Piece in, straight or through Joins, sends the pieces as riders, one a step. A store
     with a chute into Chute in sends by that chute's own moves, and only what the terminal's orders reserved there
     (`ChuteInto`). A store with neither: "no route from the Long Piece Rack: collect it there", the parts stay reserved for the
     player, and taking them counts.
  2. **The rest is made.** A work order goes to the first linked machine that accepts it (`WorkOrders.Queue`, so the machine's own
     refusals apply). What it makes lands in the tray directly, or in a linked store, where the waiting order reserves and
     fetches it.
  3. A part that lands in the tray counts for the oldest open order of its kind. A full tray holds the store: "held: the tray is
     full - take parts out". A finished order stays listed for 60 s.
  States on either peer: waiting, fetching from X, queued at X, riding to the tray, in the tray, no route from X, held (why).
  **Cancel** drops the order's reservations and takes its unstarted work order off the machine's queue.
- **Network (protocol 254).** `CActKind.CraftOrder` (body, terminal, the order's 22 bytes) and `CraftCancel` (body, terminal, id);
  `CBodyKind.Craft`, per body on a change, after a Full and to a joiner: each terminal's orders (the order, id, got, state, where, a
  note) and each store's reserved kinds.
- **Saves.** After a body's work orders (an empty block when it has none): each terminal's orders with got, asked and riding counts.
  Reservations aren't written: the orders claim again at the first step after a load. An older save ends before the block.
- **Cost.** A world without open orders: one list check a tick. A blueprint carries no orders.
  Measured (a throwaway probe, removed: host and client over RakNet at 80 ms and 2 % loss, the showcase in a creative world): the
  client ordered 2 Gear Sets in stock (reserved, rode from the rack to the tray), 2 Steel Plates (queued at the Assembler, made, rode
  back), a 1 m solid bar (made by the Extruder, racked where no conveyor returns: "no route from the Long Piece Rack: collect it
  there") and a Tyre Carcass whose inputs are missing (queued at the Assembler, which waits starved); both peers agreed on the tray,
  the reserved counts and every order's state; a save taken mid-order loaded all 4 orders; a cancel took the order and its work order
  off the Assembler's queue. The step with 32 open orders on a terminal: 0.03 ms, 0 bytes; an idle world: under 0.5 microseconds a tick.

- **After the first window run** (2026-11-11, `--window-shot` with its `click`, `esc` and `ui` actions). The part follows the
  [machine look](look.md#machine-look): dark base, teal body, accent rails and keys, white at the ways in, orange at the tray's
  front, the screen's middle at 1.5 m. It has a second conveyor input, **Piece in 2**, on the sorter's side (up to 0.5 m). Make has
  a **Can make now** tick, on by default: only what can be made now or through a chain; unticked it adds what lacks inputs, dim.
  A queued order says what its machine lacks ("queued at the Assembler: needs 4 rubber, 2 cloth"), looked at every fifth step.
  The showcase's Long Piece Rack has a return conveyor along the back aisle to Piece in 2, so extruded pieces come back too.
  Seen in the window: F opens it, twenty opens and Esc closes leave the mouse captured, a clicked tile, Order and Cancel work,
  and the made part lands in the tray.

- **Who may order, and a cancel with parts riding** (2026-11-12). An order is checked by the configure rule (`SandboxConfigRefusal`): the
  construct's owner, a faction mate, or anyone when it is nobody's; another player hears "Owned by X: only its owner can configure it"
  (seen from a joined client). A cancelled order whose parts are already on a conveyor shrinks to those parts, asks nothing more of
  the machines, and its row says "cancelled: 1 part on the way arrives anyway" until it lands in the tray; its claims on stock go at once.
  The order bar's buttons come before the part's name, so they stay in place whatever is picked. Formed panels and lofted parts
  (named run-time parts) in a linked store aren't listed yet.
  Seen with a host and a joined client as two windows over RakNet (80 ms, 2 % loss; the window tool's `disown`, `bring` and `craft`
  actions): the client ordered through the panel a part that waits ("queued at the Assembler"), cancelled it, ordered one from In stock
  with no route ("no route from the Piece Rack: collect it there", reserved 1 on both peers) and one that was made (4/4 in the tray on
  both peers); the host's save and load kept the open orders each time. On the host alone: "queued at the Assembler: needs 1 Gear Set
  (the Assembler can make it)", Gun Barrels fetched from the Assembler's rack, and an L-angle from the Long Piece Rack riding the
  return conveyor into the tray.

Not yet: other constructs by world link; splitters on a return path (a splitter deals in turn, so it is no route); chutes of more
than one hop; a Piece Rack as a bigger tray; press products; a custom size entry (the Line Console's bill makes those); reserving a
machine's inputs for an order.

Proposed (the user's to confirm): the console-to-terminal wire as the order link; conveyors and chutes joining either way round;
stock before making; 32 open orders; a done order shown 60 s; reservations worked out again on load; the tray's size.

## Panel Designer

The user (2026-11-11): "a more sophisticated tool that can design larger panels to be used in bodywork. This terminal will then send its
order off to the appropriate extruder to try to make a piece... large curves or S-bends, or maybe even hood pieces." Phase 1
(feat/panel-designer-1): presets with sliders, end to end. Code: `Source/UI/UiPanelDesigner.cs` and `Program.SandboxPanelDesigner.cs` (the
panel and its preview), `Source/Constructs/HullLoft.PanelPreview.cs` (the preview's part), `PanelDesigns.cs` (designs), and the Crafting
Terminal's own code for everything else; the part from the part kit's `panel_designer_parts`.

- **The part** (`Constructs/Parts/PanelDesigner/PanelDesigner.json`, 3.5 by 2.5 m, 120 W, body `#3f6f9a`): a drafting desk with a wide
  screen at standing height over a raked drawing board, a model plinth beside it, a plan chest behind, and along its right a flat tray
  (1.85 m across, 0.6 m high, 2.3 m long) with a **Piece in** at its back. It is a Crafting Terminal with `storage.pieces.designer`
  (`IsPanelDesigner`): its **Orders** port, its network (`ConstructCrafting.NetOf`), its orders, wire block, saves, reservations and tray
  are the terminal's code. Link it to a Panel Former as a terminal is linked: a Line Console's wire into Orders (the console's machines), or
  conveyors and chutes either way round (the former's rack returning to its Piece in). The screen is upright (a panel screen faces an axis).
- **The panel** (F on the desk; Esc, walking off, dying or a local reset closes it; it holds the mouse):
  - *Left:* the seven presets as tiles (pictures in the tile atlas, `SandboxTiles.PanelSlot`: each preset at its own size, after the
    resources), your designs (click loads, x deletes) and this world's designs.
  - *Middle:* the preview, drawn after the UI pass in its own viewport (scissored; the default light): the panel as it will be formed,
    one colour shaded by each facet's normal so the crown and rake read, on a stand 0.9 m up or (**On a frame**) on a beam frame; a floor
    with a line a metre, a 1 m bar, a 1.8 m figure, a mark at each edge socket. Drag turns it, the wheel zooms, left alone it turns slowly.
  - *Right:* sliders with values and units (length, width, crown, the preset's second number under its own name: step, nose drop, arch,
    turn-in, rise; thickness), material tiles (what a linked former is fed first, the rest dim), and readouts: the key it will have, its
    size and mass, the sheet it costs, facets and sockets against their limits, and each linked former: "Panel Former 1: yes" or why not.
    A slider stops at what the key takes and the largest linked former makes; the line under them says which limit and why.
  - *Bottom:* a name and **Save design**, a count, **ORDER**, and the designer's open orders with their state and Cancel.
- **The preview leaves no key behind.** `HullLoft.PanelPreview` makes the part from the key by the real code (`PanelJson`: the same
  floats, the same hash as `--form-panel`) but never interns it: no run-time part slot, no name in the table. A changed key makes its base
  at once (boxes, sockets, mass: the readouts) and from the next frame its facets, 6 a slice inside 1.5 ms, into shapes the preview owns;
  while one is being made the newest key waits for it (the keys between are forgotten), so a dragged slider shows a whole panel every
  few frames; the last whole panel stays drawn until the next is whole and then gives its shapes back; closing the panel gives all back. Only Save
  (nothing made) and Order (the server's `ConstructParts.Find`, as any order) go further.
- **An order** is the terminal's, for a named part: `CActKind.CraftNamed` (body, terminal, count, the key); `CraftOrder.What.Name`. The
  first linked former that accepts it queues it (its own refusals apply: too large, another line, a full queue). The made panel rides the
  former's Piece out to its rack, where the order claims it: with a conveyor from that rack to the designer's Piece in it rides to the tray
  when the tray takes it; else "no route from the Long Piece Rack: collect it there". A former with no conveyor drops it on its out bed
  and the order counts it there ("made: on the Panel Former's out bed", `ConstructCrafting.MadeLoose`).
- **The Crafting Terminal lists panels too**: formed panels in linked stores (In stock), and on Make each linked former's seven presets at
  their own size and the world's designs, in the material the former is fed (steel when empty).
- **Designs** (`PanelDesigns.cs`). A design is a name (the blueprint name rule: ASCII, 32 characters) and a key. *Your library* is
  `ConstructBlueprints/PanelDesigns.txt` in the save folder (one `name TAB key` line, at most 128; written as every save, with a `.bak`;
  the folder is already a save folder, so the package lists need nothing new). *The world's list* (`ConstructWorld.Designs`, at most 64):
  Save sends `CActKind.PanelDesign` (op, name, key); the server checks both and sends the whole list to everyone (`CBodyKind.Designs`) and
  to a joiner before the constructs; the world file keeps it (section `DSGN`, skipped by an older build).
- **In blueprints.** A formed panel on a construct saves by its key, as a lofted part does; `--bill` lists it under "Formed panels" with
  the former that takes it.
- **Wire (protocol 260).** `CActKind.CraftNamed`, `PanelDesign`; `CBodyKind.Designs`; an order in `CBodyKind.Craft` may be named (shape
  255: material, count, the name, then id and state as before). A save's crafting order the same.

- **Bent panels** (phase 2, feat/panel-designer-2; protocol 263). An eighth preset, `bend`: a flat sheet folded along a line across it.
  Its key has three more words after the thickness: `Formed Panel (bend 200x100 c0 r0 t20 a45 p100 b10 steel)`: `a` the fold's angle in
  degrees (-90 to 90, up positive), `p` where the fold's middle lies along the sheet (cm from its back edge, within the length), `b`
  its inside radius (2 to 100 cm; the fold no longer than the sheet). Its rake is 0 and its crown still works. Length is the sheet's own
  (what was cut), so the folded panel's bounds are shorter. Rows follow the fold (`HullLoft.PanelRowS`: back edge, fold start, a row
  every 22.5 degrees, fold end, nose: at most 7 facets along); its collision strips follow the rows; a leg folded past 45 degrees has its
  `n` sockets on its end's top (or bottom) face. Every other kind's key, floats and hash are as they were (hood `d6421922`). The designer
  shows Fold angle, Fold at and Fold radius in place of the rake; `--form-panel bend [angle=] [at=] [radius=]`. An older build refuses
  the name ("not a panel"), hence the protocol.
- **The plinth** shows the world's newest design: `storage.pieces.plinth` `[x, y, z, size]` in the part file (the generator's), the
  design's part found by key once a change of the list (`PanelDesigns.Newest`), drawn scaled into the cube on the plinth's top within
  25 m (`RouteRender.DrawPlinths`), look-only. A design saved again becomes the newest.
- **Too big for the tray**: a panel the tray can't hold (a fold taller than 0.6 m) stays claimed at its rack: "too big for the tray:
  collect it at the Long Piece Rack" (it said "the tray is full").
- **A blocked blueprint step names the part**: "step 3: Formed Panel (...) on Formed Panel (...) "n0": the Deck Plate (step 0) is in the
  way" (`ConstructBuild.BlockerOf`). Phase 1's "two panels of different crown can't be welded edge to edge" was wrong: six pairings of
  different crowns, sizes and kinds weld by `n`/`s` and `e`/`w` sockets; the big panel had hung into the frame under the first.
- **Seen (2026-11-12, phase 2).** Sliders dragged by the mouse in the window (the tool's `drag X1,Y1 X2,Y2`: button down, twelve moves,
  up, through ImGui's queue): Length 200 to 60 cm with 13 panels previewed on the way, Fold angle 45 to 90. Host and a joined client:
  the client folded a panel to 90 degrees by mouse, saved it as "Flange" and ordered it; the host held it racked with hash `7f0cfbd5`,
  the client's preview the same hash; the design on both and through the host's save and load.
- **Lofted panels** (phase 3, feat/panel-designer-3; protocol 270). A ninth preset, `loft`: a sheet ruled between two edge profiles.
  Its key carries the whole design, so it travels, saves and bills as every other formed panel (no world store):
  `Formed Panel (loft 200x120x100 t20 b0,8,13,15,15,13,8,0 f-6,0,4,6,6,4,0,-6 steel)`: length x back width x nose width (cm, 5 cm
  steps), thickness, `b` the back edge's eight heights across it and `f` the nose's (whole cm, -99 to 99, left to right). At most 102
  characters and the material's name (the plan's `#HASH` key with a per-world body was not needed: `docs/sandbox/design/panel-designer-3-notes.md`).
  Crown and rake are 0. Geometry: each edge a Catmull-Rom curve through its eight heights, the width and height straight between the
  edges (`HullLoft.ProfileHeight`, `PanelHalf`); 7 facets across (one when both edges are straight), 1 along when the edges are alike,
  else `L/30` clamped 2 to 6 (at most 42). The heights ride in `PanelShape.Back` and `Nose`, a signed byte each, so the shape stays a value.
  The designer shows Back width, Nose width, **Mirrored** (on by default; a lopsided design loads with it off) and two profile editors,
  eight drag handles each over the curve the former follows. `--form-panel loft [nose=cm] [back=h,h,h,h,h,h,h,h] [front=...]`. Every
  other kind's key, floats and hash are as they were (hood `d6421922`). The default loft: 42 facets, 13 sockets, 22.9 kg, hash `6be2b55e`;
  the largest (6 x 4.5 m, nose 2 m, laminate) 25 sockets, Medium Panel Former only.
- **Seen (2026-11-12, phase 3, this PC).** *Phase 2's late joiner:* a host with a bent panel and a loft welded to a foundation, a client
  joining afterwards: both parts by name and hash on the client as on the host (bend `b5a9ad44`, loft `6be2b55e`), and the body's save
  and load kept both names. *The loft end to end, a host and a late client (two windows):* the designer opened on the showcase, the loft
  preset, two handles dragged (mirrored), the nose narrowed to 80 cm, saved as "Scoop" and ordered; the Panel Former formed it and the
  return conveyor brought it to the tray, hash `7487f415` as the preview's; a client joining after got the design and the tray's panel
  with the same hash; the world saved, and loaded in a fresh process, kept both. The window tool gained `design open|save|order|parts|
  profile H,CM|nose N|mirror 0/1`. Not seen: the panel opened by F on the showcase's designer in this run's tool (the tool's `aim; use`
  found the screen's pointer instead; `design open` calls the same opening), the handles dragged by a real mouse.

- **Seen and measured** (2026-11-12, `--window-shot` on the showcase; the 2-core box at a load average of 11 to 24, so times are upper
  bounds). *Host alone:* every preset in the preview (its hash the same as `--form-panel` gives: hood `d6421922`); a design saved, ordered,
  formed, racked and brought to the tray by the return conveyor; twenty opens and Esc closes, the mouse captured after each. *Host and a
  joined client, two windows over RakNet:* the client designed a fender 140x60, saved it as "Wing" and ordered it; both peers held the
  panel in the tray with hash `08ad6017`, the design on both, the host's save and load of the design list and the order kept both.
  *A second client joining later* got the design with its join, loaded it and ordered another: two in the tray on every peer.
  *A slider dragged* (a new length every frame, 600 frames): 352 panels previewed, the preview's own work 2.6 ms a frame, worst 11 ms;
  run-time parts before and after 1,544 and 1,544 (no key left); part shapes live 30,868 before, 30,916 during, 30,868 after closing.
  Each previewed panel takes about 36 shape slots and gives them back; the slot counter runs on (12,800 slots in that run) and
  the table reuses freed slots when it has been through all 65,535. A preview's part is made from JSON text, so a changing key
  allocates (a still panel allocates nothing of the preview's). *A blueprint* with two designed panels on a Deck Plate built from its
  file and `--bill` listed both ("Panel Former: 18 steel, 12 s", "Medium Panel Former: 60 steel, 28 s"). Two panels of different crown
  welded edge to edge were refused ("something is in the way": their hidden boxes overlap at the seam).

Proposed (the user's to confirm): the designer being a Crafting Terminal; panels collected at the former's rack unless a conveyor returns
them; any player may order, replace or delete a shared design; 64 designs a world, 128 a library; a loft's key in whole cm within 99 cm,
ruled, eight heights an edge (the notes file above). Next: player-added sockets, cut-outs with the Laser Cutter, an eased loft.

## Reservations

Shared by the Crafting Terminal and, next, the blueprint building station (`Source/Constructs/ConstructReserve.cs`,
`ConstructWorld.Reserve`). A reservation is a claim on stock: a store, a kind, a count, and its owner (a terminal's store handle and
its order's id). **Available is held less reserved** (`ConstructCrafting.Available`): the list, another terminal's order and a
station's build see only that. One table a world, at most 1,024 claims.

- It dies with its owner (the terminal removed, the order cancelled or done), with its store, and shrinks as its parts leave for the
  owner.
- **By hand.** Taking a reserved part is allowed. At its owner's next step the claim is cut to what the store still holds and the
  order asks again: it reserves elsewhere, or a work order is issued for the shortfall.
- A rack's look line says "62% full, 12 pieces, 2 kinds (4 reserved)" (`CStore.Reserved`). Clients hear each store's reserved
  kinds in `CBodyKind.Craft`, so their lists read the same.
- Never saved: an order is the truth, a reservation its claim, made again after a load.

## Building station

The end of the factory (the user, 2026-11-11: "fully automate the production of a vehicle"): a station that receives every exact part
of a blueprint and builds it in a bay, part by part, where it can be seen. Phase 1 (2026-11-12). Code: `Source/Constructs/ConstructStation.cs`
(the job, the bay, the wire, saves, `StationPreview`), `ConstructBuild.FitStep` (a blueprint's one step, shared with the loader),
`Source/UI/UiStation.cs` (the panel), `RouteRender.DrawBays` (the outline and the effects); the parts from the part kit's `BuildStationParts.cs`; the crane `StationRender.cs`.

**Rovers and docks (2026-11-24, Sean: "Okay, I like it. Build it.", the Building Station Lab's rover design).** The crane, the hold and
the fitting arms below are history: the station's fitting is done by rovers. Code: `ConstructStationRovers.cs` (the classes, the docks,
the driving and carrying plans), `ConstructStationRoverJob.cs` (the build order, the trips, the wire), `StationRender.cs` (the drawing).

- **The Core** is a flat dock pad for one rover (4 x 2 m, its deck level with the Bay Blocks at 1 m), a console at its back end with the
  screen tilted to the player, and a link-stock hopper with the **Chute in** on top; also **Fluid in** and **Orders**. Its mouth
  (`+x.0`) welds to a Bay Block's side; its foot is `-y.0.0`. It has no hold (`"noHold"` on its pieces store, `StationNoHold`): every
  piece goes to its pick pads (`RackCheck` 3), and an order is taken there (`ConstructCrafting.RouteTo` counts a run ending on one of its
  own pick pads, or a Router with a way there, as the route to the station). It orders in batches as a station
  with pick pads does (the first `BatchSteps` unfitted steps in build order; Sean, 2026-11-26: "have the other lines start production as
  well ... can be run in batches"), so every line works at once, but its pick pads take only a piece a step can fit now
  (`ConstructStation.PadEarly`: the kind's ready steps less what its pads hold). An early piece waits where it is: on its run, on its
  machine's bed, at its store ("waits for room on a pick pad"), in a rack a lifter keeps it in; the conveyors' Deliver, a bed's or a Laser
  Cutter's hand-off to its pad, a lifter's want, storage and hand-off all ask. So a pad never fills with parts whose parents can't come,
  and the build-order stall rule (`StallTicks`) keeps the ready ones moving.
  A Piece Rack or pad whose gaps together hold a piece closes its columns up (`ConstructRackPack.Place`).
- **Dock Expansions** (`stationDock`: small 4 x 2 m, medium 6 x 4, large 12 x 8; Assembler recipes at the end of its list) each hold one
  more rover. A dock is the station's when its mouth lies on the bay's edge (within 0.35 m) and opens into the bay; one on two
  stations' edges is the first station's.
- **Classes** (`StationRovers.Classes`): Small 9 m reach, 8 t, 5 m/s, 4 wheels, 5 m mast; Medium 15 m, 52 t, 3 m/s, 6 wheels, 9 m;
  Large 26 m, 120 t, 1.5 m/s, 8 wheels, 13 m. A piece up to 8 t and 3 m wants a small rover, up to 52 t and 10 m a medium, the rest a
  large. Any idle rover that lifts a piece and reaches its place takes it (Sean 2026-11-28): a step never waits for a busy rover of a
  better size, and the size only breaks near ties between idle ones (5 s a class, `ClassPenalty`; it was 90 s). The hand swings round
  the mast at twice the drive speed (`HandSpeed`). Of the pick pads that hold the piece, a rover takes it off the one that makes its trip
  (to the piece, then to its place) shortest (`PickNear`).
- **Trips**: a rover drives (it never teleports): it turns on the spot to face its way, then drives on through its corners in arcs of
  about one and a half body lengths (Sean 2026-11-28, `StationRovers.Path`: the keys it drives on through are `RoverPlan.Smooth`'s bits,
  protocol 491, eased once over a run by distance), stopping only at the end or at a corner sharper than 120 degrees; round the parts already fitted (Sean
  2026-11-28: `RoverFloor`, the bay in 1 m cells marked where the class's body would be over a fitted step's footprint; the cheapest
  way over the cells, a metre over a fitted part costing 25 of free floor, pulled straight between corners; over the build only when
  there is no room, as a large rover in Works II's 24 m bay). It stands at the nearest spot off the ring round what is fitted so far
  (Sean 2026-11-28; it was the finished build's whole footprint) that reaches, inside it when that doesn't (`StandFor`), moved off fitted parts when a spot within half its reach still reaches (`StationRovers.FreeStand`); out of and into its dock straight by the mouth; it
  squares up with its short end to the work, never drives onto a pick pad (a piece lies against the pad's bay-side edge) and swings its
  arm rather than drive. A piece swings round the mast in an arc. Rovers keep apart, and never go through one another (Sean
  2026-11-28): an idle rover standing in the way goes home first, then a spot beside along the lane (1 to 3 widths), then a later start up
  to 300 s, each try checked a second apart and, clear at that, a quarter second apart (`FirstClash`); a rover parked on its dock is its
  box there. With no clear trip in 48 tries the step waits for the next look (`PlanBlocked`), and the steps after it still go (up to 4 blocked plans a look, `BlockedLooks`). An idle rover drives home at once when no ready step is its own (a piece it lifts, of no nearer class at another dock), else after 15 s; its arm folds as it sets off, and a rover standing in its way doesn't hold it back (Sean 2026-11-27). On a home trip, and on an empty drive over 6 m to a pick (`StationRovers.TuckDrive`), the hook tucks in by the mast and the rover is drawn in its driving pose: mast down, lower arm up, forearm hung beside it. Plans are sent whole (keys of base and hook), and both peers
  play them from the start time; the mast rises as a rover leaves its dock and folds down with its arm when parked.
- **The drop** (Sean 2026-11-27: "moving over there is the time; once there it can drop the piece quickly"): the hook goes down onto a
  piece and onto its place at 4 m/s (`DropSpeed`; it lifts at 1.5 m/s), grips in 0.4 s and holds the piece on its place 0.5 s
  (`DropSeconds`) before it lets go; a rover no longer takes the Core's weld time (2 s + 0.02 s/kg, up to 10 s). On the host the drawn
  trip is eased onto the ticked one each tick (`DrawnPace`: a rover drawn ahead slows, never goes back), so on a works whose tick runs
  over its budget the piece goes on where and when the rover is drawn putting it. A joined client's start is set again from a station
  message more than 0.25 s out; between messages it can still run ahead. The rovers' order off a pad (`Rank`) reads `ArmSetOut`, the
  trip's start as first heard, never the eased one. A piece that goes on more than
  0.25 m from where its rover put it is logged (`FitDrift`: `went on N m from where rover K put it`).
- **The wrist** (the lab's, 2026-11-27): between leaving its pad and coming over its place a piece swings round (yaw) with its
  leading end lifted (pitch), square again before it goes down (a long piece more, a plate tilted edge first; the side alternates trip
  by trip), on top of its turn towards its place. The gripper's head turns about its knuckle to keep the jaws across the piece and tilts
  with it, easing back once it lets go. While a piece is held on its place before it is let go a pale blue shell flickers round it. Times
  come from the trip's hook keys (`RoverPlan.CarryTimes`), so a client draws the same with nothing more on the wire.
- **Clearance** (Sean 2026-11-28, "keep their pieces from clipping through the floor and each other"): the carry height puts the
  piece's lowest point, as it hangs turned and tilted at the top of its swing (`StationRovers.HangDepth`, `TiltOf`), 0.6 m over the
  highest fitted part under its way (Sean 2026-11-28: the way sampled a quarter second apart, the piece's half length and 0.5 m round
  each point, `PathTop`, `RoverFloor.TopNear`), as high as the arm lifts it; a piece drawn where its arm can't lift it that high hangs flatter, never tilted
  into the floor. A trip's tries (a spot beside, a later start) also keep its piece apart from another rover's carried piece at a
  height they share, and low pieces off another rover's chassis (`FirstClash`, `PieceAt`).
- **The build order** (`BuildOrder`): Keel pieces first, then what lies wholly under the lowest deck, then deck by deck (structure, then
  fittings); a step never goes before its parent's rank. With nothing fitted for 30 s the next rank may go (`StallTicks`), but a step past
  the lowest open rank never goes on over a lower rank's step still to fit (its footprint overlapping, its top under the step's bottom:
  a deck over a missing chair, Sean 2026-11-28, `Covers`), so no arm has to reach in under it later.
- **Zero Day Works**: every station keeps its Core's Small rover; the yard has two Large Dock Expansions between and east of its pick
  pads (where two Shipyard Loader Arms stood). `--station-check SITE --build NAME` lists the riders on the station's conveyors.

- **The part** (`Constructs/Parts/BuildingStation/BuildingStation.json`, the station's Core, 2 by 6 m, 600 W while it builds; drawing 18 of
  the block machines' design page, Sean 2026-11-21): an intake housing with the Piece in face and the chute lid, the hold down its
  length, and a control cabinet with the screen, the work top and the power meter. It is a Crafting Terminal by
  data (`storage.pieces.crafting` and `station`: `ConstructPartDef.IsBuildStation`), so its hold is a Piece Rack's (packed by volume, F
  takes a stack), its ports are **Piece in**, **Piece in 2**, **Fluid in** (a pipe, phase 2), **Chute in** and **Orders**, and its
  network and orders are [the terminal's](#crafting-terminal). It is a block machine's Core (`"machineBlock"`, family `station`;
  `MachineBlocks.cs`), with sockets for Bay Blocks along both sides and under it.
- **The bay** is built, not set (2026-11-21; the bay settings are gone). **Bay Blocks** (`BayBlock.json`, 2 x 2 m tread-plate floor tiles, a 1 m deck level with the roller runs and the raised Pad Tiles, Sean
  2026-11-24; the Core stays on the floor, its screen at hand height; their side sockets at a Pad Tile's, 0.1 m, so a bay welds butted on a pad,
  their recipe at the end of the Assembler's list) welded beside the Core make the bay: the largest full rectangle of them, up to 32 cells a
  side and 512 cells in all, masts included (the station's own limit, `"maxSide"` and `"maxCells"` in its `"machineBlock"`; Sean 2026-11-21,
  so one station builds the whole 53 m Zero Day in a 30 x 12 bay, 60 x 24 m; every other block machine keeps 16 a side and 128). The bay has **no height of its own** (Sean
  2026-11-26; masts set it before): it is the clear space over the floor up to the lowest part of the station's body standing over it (a
  roof truss, a pipe, a lamp), `ConstructStation.OpenSky` (200 m, "open above") with nothing over it. The station's own blocks, lifters and
  kit arm pieces, and parts standing on the floor (underside under 0.3 m), don't count (`ClearHeight`, kept per body by `StructStamp`). What
  else limits a build is its **loaders**: as a build starts, each part must be lifted (mass) and reached where it goes (`StationRovers.Reaches`)
  by a docked rover, or lifted by a crane or arm over the bay (`ConstructLifters.MostOverBay`), or the job stops naming the part and what to
  weld (`LoaderRefusal`). Mast Blocks on the corners are optional now; where any corner has one, the corner cells are theirs, so a build
  fits when it is no longer than the bay less two cells on one of its sides (`ConstructStation.FitRefusal(need, bay, BayCorner)`).
  `ConstructStation.Bay` gives the box over the rectangle (floor at the tiles' top); no rectangle, no bay, and Start says to weld Bay
  Blocks. The box is drawn (floor, four posts, top) while the station is looked at or its panel is open (amber; red when the picked
  blueprint doesn't fit) and green while a build is on.
- **The crane** (`Source/Render/StationRender.cs`, drawn on every peer, nothing of it a part): runway rails along the bay's two long
  sides on the masts (on short legs with none), reaching back over the Core's hold, and one bridge per **fitting arm**: one arm for
  each 16 Bay Blocks, at least one, at most 8 (`ConstructStation.Arms`). A runway longer than 12 m between supports is a deeper girder on
  legs along the bay's sides, each braced in to the rail, and a bay wider than 12 m gets truss bridges (a 24 m span reads as a truss, not a
  plank). A piece longer than 3 m hangs on a two-leg bridle from the hook block.
- **The Dress job** (`ConstructStation.Dress.cs`, Sean 2026-11-21): the blueprint `Dress skins` waits for a plain hull skin in the bay
  or the hold and builds its dress blueprint (the station's `dressStyle`, `dressSalt`, `dressExtras`), laying the dress subparts from
  linked steel rather than ordering them; then the next skin. Design: docs/sandbox/design/hull-dress.md "The dress station";
  `--dress-skin` prints a skin's plan and builds it headless.
- **Pick pads under its crane** (`ConstructStationPads.cs`, Sean 2026-11-21: "pick pads for pieces up to 14 t and 14 m long"). A Lay-down
  Pad (or a Pad Tile pad) on the station's body whose deck lies wholly past one side of the bay within 20 m of it, and within the bay's
  span along that side, is a pick pad of the station itself (four at most, the nearest first): past either end across (x), the runway
  drawn on over it, or beside either long side (z; Sean 2026-11-23: "a pad attached to a build station" as its input), the bridges
  drawn reaching out over it. A run ending on the pad's Piece in delivers there, and what lands counts for the station's order even on a
  body with no lifters (`ConstructLifters.PadArrived`). A Pad Tile's deck stands on a skirt with its hold floor
  level with a Roller Tile's rollers (1 m, `PieceRackParts.TileRise`; Sean 2026-11-23), so a run rolls its pieces level onto it; its side
  sockets stay at its foot, its top (masts, Rack Sides) on the raised deck. Its fitting arms take a step's
  part off it as they take one from the hold, up to `storage.pieces.lift` (14,000 kg on the station): the way a part too long or wide for
  the 4.8 m hold (a 14 m stern on a Large Lay-down Pad) is built in without a Hall Crane. A large part is ordered onto it as onto a Loader
  Arm's pick pad (`ConstructLifters.PickPadFor`), what lies there counts as held and is claimed for the build, and an arm's carry off a pad
  goes on the wire (protocol 421) so a client's hook goes to the pad. With no pad the stuck note says to lay one; a part over 14 t says to
  fit it by hand or with a Hall Crane. `--machine-blocks` names a station's arms and pick pads; the window tool's `station stock` puts
  what is too big for the hold onto its pick pad. Each bridge runs to the hold, lowers its hook for the part,
  carries it to its place, lowers it and the weld flashes. The masts' tops carry lamps by the job: green building, amber costing,
  blinking red failed, white done, dark idle.
- **The panel.** F on the station opens it: the blueprints on the left (shipped by group, then the player's own saved ones; a search box),
  and for the picked one whether it **fits** (its bounds, wheels' travel included, against the bay, with both sizes) and its **bill** by
  group: pieces, panels and catalogue parts, each with what the hold and the linked stores have, where the rest would be ordered, or
  "NOTHING MAKES" with the machine's own reason; link stock; fluids. The blueprint is built in a scratch world a 2 ms slice a frame for
  this (`StationPreview`), never in one go. **Start**, a build count or **forever**, **Set repeat**, **Cancel build**, **Release early**.
  It is opened, closed and reset as the terminal's panel (`Ui.CraftingOpen`).
- **The job** (`CPart.Station`, a `StationJob`; server). Start costs the blueprint in a scratch world, 1.5 ms a tick: its bounds (the fit
  is checked again here and refused with the numbers), each link's length, its kinds. Then, at 2 Hz, each kind the build lacks (need
  less fitted, held and asked) becomes a craft order: linked stock is reserved and fetched first, the rest dealt to the wired consoles'
  machines. Every part that can be fitted on arrival (what it goes onto is fitted, or it is the first step) is asked for at once (2026-11-14, the user: no waiting for one part before the next order starts; four new orders a look), and the next level is ordered ahead, parts whose parent's part is held or on its way, one at a time while the hold, packed by its own rule with everything held and coming (a scratch copy, `OrderAhead`/`SimHold`), still has room for the largest ready part not yet in it (the user's choice: "order ahead, keep room"). Nothing deeper is ordered. **In batches with holding bays** (Sean, 2026-11-23: "make as many pieces as possible whenever it can"): when the station's network has a Piece Rack (not a pad, not a terminal) with a road back to the hold, the wait for a parent goes: each look also orders the next batch, the first `BatchSteps` (24) unfitted steps in the blueprint's order whose parts are neither held nor asked, whatever their parents, so the machines work through the whole build in its order (`ConstructStation.OrderBatches`; a terminal keeps up to 96 open orders, `ConstructCrafting.MaxOrders`, protocol 445). The ahead rule above then says only what may come into the hold (`KindDue`): a piece at the door that isn't due goes into a holding bay instead and counts as delivered (`ParkEarly`), the next batch claims it there as stock, and a claimed part is sent on only when due (`Due`; its order reads "held in a holding bay until the build nears its step"). No rack with room: no new batch for 30 s. A station with no such rack but pick pads (its own, or a Loader Arm's or crane's) orders the parts too big for its hold in batches all the same, since lifters lay early ones on its pads or keep them in storage; its hold's parts keep the ahead rule. When the next part can't come in (the hold full of parts left over or brought by hand), the station moves parts no step can take yet to a Piece Rack on its network with a road back, in one decision with a fit check, once per change of the hold (`ConstructStation.MakeRoomFor`); a moved kind is saved with the job and fetched back as stock. With no rack its note says to take one out; a part a player took out by hand isn't asked again while a player is within 16 m (`HandTook`); a part too long for the hold is never moved round: the note says to build a larger station or fit it by hand. A terminal's or station's ask goes first to a machine with a way to it (a conveyor through Joins and Routers, or a chute), then to any (`ConstructCrafting.StepTerminal`).
  What nothing holds or makes is named on the screen with the reason; only what hangs off it waits.
- **Fitting.** The vehicle is an ordinary construct, frozen at its final pose in the bay and `HeldBy` the station: no physics, and every
  edit, grab and seat refuses ("a Building Station is building it"). Each arm fits one part at the end of its trip (a rover's drive,
  its quick drop and a 0.5 s hold: "The drop" above; before the rovers, every `FitSeconds` plus 0.02 s a kg, 10 s at most), the arms in parallel (one fit a tick in the world; an arm takes a step no other arm carries, and only while the hold has
  more of its kind than the arms carry; an arm's carry is on the wire, `ArmSeq`, never saved: the part leaves the hold at the fit): the first unfitted step, in the blueprint's order, whose parent step (and the steps its `"also"` names) is in place and
  whose kind is in the hold, through `ConstructBuild.FitStep`, the loader's own step (socket, turn, `"at"`, weld, also-links, setting,
  config), then its paint and finish. Each fit flashes a shell round the new part and plays the weld's end on every peer.
- **By hand.** F on a station that is building, with a part in the hands the build still needs: it is fitted at once when a step of
  its kind has its parent in place (no wait), else it goes into the hold.
- **Links.** When every part is on, the blueprint's wires and then its links are laid in its order, one a second, each paid from link
  stock in a linked bin: 1 **copper** a metre of wire or cable, 1 **steel** a metre of pipe, chute, shaft, feed or conveyor
  (`WireStock`, `PipeStock`). No stock: the build waits and says how much. A blue pulse runs the new link's length and the link sound
  plays: a different effect from a part's. A link the rules refuse is left out and named.
- **Done, cancel, release.** After the last link `ConstructBuild.FinishBuild` does the rest (fused units, hoses, ropes, tracks, cargo)
  and the body is freed: a normal construct on its wheels, the station's owner's; the screen says "done - drive it out". **Repeat**
  starts the next when the bay is clear of it. **Cancel build** drops the orders and their claims, takes the body apart and gives its
  parts back eight a look: a linked Piece Rack with room, else the hold, else loose beside the bay. **Release early** frees the body
  as it stands and drops the unfitted parts of the hold beside the bay. A build damaged in the bay stops and is freed as it stands.
- **Network (protocol 256).** `CActKind.Station` (body, station, op, n, the blueprint's name: a blueprint goes by name, never an
  index) is checked as a finger on a console: reach, power, who may configure. `CBodyKind.Station`, per body on a change, after a Full
  and to a joiner: each station's state, name, counts, the frozen body, the part fitted last, two effect counters and a note. The
  frozen body is an ordinary Full.
- **Saves.** After a body's crafting orders (an empty block when it has none): each job's name, state, repeat, body and each step's
  part. On load a building job costs its blueprint again and goes on from its fitted set. A finished job isn't kept.
- **Cost.** No job: one list check a tick. Building: a fit at most every 2 s; the 2 Hz look walks the unfitted steps once.

- **After the verification pass** (2026-11-12). The part is 3 by 5 m: its hold is 4.8 m long, since a rack packs a kind a column along
  its length. **A fit told without building**: `ConstructStation.QuickRefusal` walks the steps' part files (a part longer than the bay,
  or boxes adding up to over one and a half times its volume) before any costing, at Start and in the panel; the costing itself is
  the blueprint's steps only (`StepsOnly`: no finish), 1 ms a tick, the bounds from the parts' boxes (`PartBounds`), so one slice
  is as long as its longest single step (a freeform weld on a big body rebuilds it). **Orders** (until 2026-11-14 a kind was
  asked for only while a step of it had its parent in place; now every part it can fit now or next is asked at once, above). **A loose part lying in the
  bay** (a body of one part: set down, or dropped there with the physics gun) that the build lacks is taken at the next look, fitted
  at once or into the hold: the way to supply a physics-only part, which hands don't carry. **Start** refuses while the last build
  stands in the bay ("the bay isn't clear"). **Power**: the station draws its 150 W while it costs or builds and nothing idle
  (`ConstructPower.Step`; proposed); without power it waits and its look line says so. **Link stock** is checked against an estimate
  (the ends as the crow flies, times 1.3) and paid by the length the link is laid at. A hold that is full says "next in: the hold is
  full until what it holds is fitted". After Release early or Cancel, parts already riding still land in the hold.
  The fit from the parts alone compares a part's sides with the bay's, longest first. Costing is budgeted by time (1 ms a tick) and a
  step is never split: of the shipped blueprints a 64 m bay doesn't refuse from their parts, the longest slices were 4.7 ms (IT War
  Bus 1, 212 steps), 4.1 ms (a Giant Truck, 228 steps, the largest that fits) and 3.0 ms (Production Showcase, 442 steps)
  (`station costtop`).
  Measured on the 2-core box (window tool, `station` verbs): the Buggy from Start to drivable 77 s; the station's step while building
  19 ms over 2,075 ticks, 48 KB in all (orders and fits; nothing in an idle tick: the step isn't entered); server tick p99 0.98 ms and
  worst 5.65 ms over the last 600 frames of a build; a world saved and loaded at 11 of 26 went on to Done; a client joining at 1 of 26
  saw the same frozen body and counts to Done; Repeat started the second build only once the first was dragged out.

- **Filling (phase 2, 2026-11-13; notes in `docs/sandbox/design/building-station-phase2-notes.md`).** In survival a part the station
  fits holds nothing: a fuel tank adds no fuel, an ammo box no rounds, a Fluid Tank none of its blueprint's fill (creative with
  untimed machines: full, as a spawned blueprint; `FillsFree`). After the last link a fill stage runs, a look every half second:
  the fuel pool to full, each Fluid Tank to its step's config (fluid and percentage; not hot air, vacuum or exhaust), each ammo box
  to full. Fuel and fluids come through intact pipes laid to the station's **Fluid in** from tanks on its construct (50 L a look; a
  fuel tank gives from its construct's pool); rounds from bulk `ammo` in its linked bins (10 units a look, 10 rounds a unit). It
  ends when all is full or a look moves nothing; the job is then done and the note names what wasn't filled ("not filled: fuel
  0/40 L - pipe tanks to its Fluid in, ammo in a linked bin"). The state reads "filling its tanks". No new bytes; protocol 285
  for the part's new port. Window tool: `link pipe FROM > TO`, `station tanks`, `station await fitted|linked|done`.

- **Fill settings (2026-11-13, the user's answers to phase 2; notes as above, "Fill settings").** The station has a **Fill** group
  of settings, in the configure tool and on a row of its window (the window sets them with any tool in hand: `WindowSets`):
  `fillFuel`, `fillAmmo`, `fillCharge` (0 to 100 %, default 100) and `fillWait` (default off). Each kind is filled to that share:
  fuel pool and Fluid Tanks (a share of the blueprint's fill; gases too), ammo boxes, **fitted magazines** and **Ammo Containers**
  (bulk ammo by the unit) from bulk `ammo` in linked bins, **gases** (hydrogen, helium, oxidiser) from bulk in linked bins as well as
  through pipes (4 units a look, a unit a Gas Compressor's 50 L; a part-used unit's spare is lost), and **batteries**: a survival
  build's start empty and are charged from the station construct's own charge at 50 kW plus what its power plants make (proposed).
  With `fillWait` on, a look that moves nothing keeps the build in the bay ("waits for its fill: ..."; the screen's row 4 reads
  WAITS FOR FILL); off, it finishes short and says so. Creative (untimed machines) comes full, batteries charged. Protocol 289 (the
  part's settings list; no new bytes). Window tool: `station set KEY VALUE` (as the configure tool sends it, either peer).

Not in phase 1: arms and cranes (their own design, `docs/sandbox/design/arms-and-cranes.md`, waits on the user's answers to its
questions 1 and 4); roll-out and carriers; vehicles generated on request; panels ordered from a Panel Former by the station (brought by hand); a part too big for
the hold; hand delivery aimed at the build rather than the station, and of physics-only parts; a client's own saved blueprints (the
host's folder is read); marker posts.

Proposed (the user's to confirm): size settings rather than marker posts; the bay on the station's +x side; 2 s plus mass a part;
a hand-delivered part fitted at once; copper and steel as the link stock, a unit a metre, taken from linked bins; links laid after
the last part, in the blueprint's order (a link's branch and its hosts depend on that order); the frozen body refusing every edit;
blueprints by name.

### The Station Console (2026-11-26)

Sean: "a console ... similar to the line console that just mirrors the build station screen so that a player could set up a control
room with a bunch of consoles and not have to walk around the entire factory." The **Station Console** (`Constructs/Parts/Controls/
StationConsole.json`, `ControlParts.StationConsole`; code `Source/Constructs/ConstructStationConsole.cs`) is the Line Console's desk
in the station colour. It is a logic part (`CLogic.StationConsole`) whose outputs are **Done** and **watch**: link the watch output
to a Building Station on the same body, as a Level Sensor's to a tank (the link carries no signal; `CPart.Watch` names the station).
- **Its screen** (panel source `station.remote`) is the station's own screen (`ConstructStation.Fill`: parts, links, hold, what it
  waits for), titled **STATION n**: the station's number on the body, 1 up in part order, the same number its look line gives. Unlinked
  it says how to link it; unpowered, "No power".
- **The use key** at the desk opens that station's panel (pick a blueprint, cancel, release, repeat) as if at the station. The server
  takes a Station Console that watches the station as reach for those (`ConstructStationConsole.ReachFrom`); handing it a part (Give)
  still needs the station itself.
- **Done** is on while the station's build is done (waiting to be driven out): wire it to a lamp or a horn.
- Nothing new goes on the wire: the watch link is an ordinary data link, and the station's job reaches clients as before. The new part
  file moved the part ids (protocol 473). Its Assembler recipe is the Line Console's, at the end of the list (`Assembling.Tail`).
- Not yet: a console on another body (a link stays on its body), and naming a station (it is a number).

### The Planner Console (2026-11-30)

Sean's subassembly flow redesign (design page https://claude.ai/artifact/9fjvvbmsUtjMeRQZrdEqc2, sheets 1b, 1c, 6, 7; contract
`/mnt/project-files/subassembly-flow/CONTRACT.md`): the planner the player can see and steer. The **Planner Console** (`Constructs/
Parts/Controls/PlannerConsole.json`, `ControlParts.PlannerConsole`, `CLogic.PlannerConsole`) is a wide Line Console desk with a big
screen. Its outputs are **Gaps** (how many gaps the works check found: none until the core planner runs) and **watch**.
- **Its network** (`PlannerNet.cs`): a watch link from the console to a Line Console, a Building Station, a Station Console or a Bake
  Oven adds that part; a Line Console brings the machines on its Run wires, a Station Console the station it watches.
  `PlannerNet.Members` lists them (no allocation), `ConsoleOf` finds a part's console, `Unlinked` the line machines, stations and ovens
  on the body that no planner has. A machine no planner has works on its own settings as before.
- **Settings** (`PlannerSettings.Of`, part settings): the console's Run ahead (0 lean, the default; 1 to 16 rack places ahead, working
  up the tree from parts started) and Die grouping (0 to 120 s, default 20); a Line Console's Role (Auto, Final assembly, Module line,
  Kit line, Hull line, Small parts cell, Extraction: a pit's rigs and stockpiles, gathering-and-salvage.md "Stockpiles"; Auto shows the planner's suggestion from what the line holds); a Bake Oven's Role (Both, Skins,
  Kits). The CfgKey enum is full, so they live in keys other kinds use (Role in `Mode` and `Operator`, Run ahead in `Limit`, Die
  grouping in `Seconds`), each with its own label: read them only through `PlannerSettings`.
- **The big screen** (panel source `planner`, `PlannerScreen.cs`): tabs Lines, Tree, Gaps, Jobs and Network on its keys (the hidden
  Tab setting, `LinePage`), Up and Down scroll. **The use key** opens the planner's panel (`UiPlanner.cs`, Slate and Amber): the same
  tabs, and Slice (see SHIP-DESIGNER.md "Slicing": slices are kept per works in `Slices/`).
- **Blueprints tab** (Sean, 2026-11-30: "I would like it if the planner could build things made in blueprint form"): every blueprint the
  player has ("my blueprints") and every shipped one (kits left out), with a find box and Build. Build sends `CActKind.PlanBlueprint`
  (protocol 520, `GameSandboxPlanBlueprint.cs`): the console's part, own or shipped, the name and, for an own one, its JSON. The host checks
  reach and the send rate, parses an own blueprint (`SubBlueprints.ParseFlat`), keeps it in the player's blueprints (" (sent)" when
  another file has that name) and starts the network's stations biggest bay first (`PlannerStations`), as Send pieces to works does; the
  notice names the station. The Zero Day Frigate is the planner's test article this way.
- The rows come from `PlannerConsoleRows` (line states, station jobs, oven states, each line machine's head order), read four times a
  second at most and kept per console and rebuild; it is the one file that switches to the core planner's `PlannerView` once that is on
  main.
- **Part pictures and the drill-in** (Sean, 2026-12-01: "a graphic showing which part the lines are trying to make... which station is
  trying to make which piece... which pieces are being waited upon"). The Lines tab's first column, Making, shows each row's part as
  the inventory's tile (`SandboxTiles`: a shipped blueprint's atlas tile, a kit's part, a made part's pooled tile; nothing is drawn in 3D
  a frame): a station's build, an oven's head order, a line's running machine's head order (`UiPlannerParts.cs`, worked out four times a
  second). Clicking a row opens its drill-in (`PlannerPartView.cs`, twice a second while shown): the part large, "Waiting on:" the
  pieces asked for and not yet in, and every piece with its picture, fitted of needed, who makes it and how it stands (waited for now:
  the station's note names it; waiting, queued, making, on its way, in the hold, not asked yet, fitted), worst first. A station's pieces
  are its blueprint's kinds counted on its build, joined with its craft orders (`Where` is the machine; a baked part's kit station is
  named beside its oven); an oven's are its queue, each with the station building its kit; a line's are its machines' head orders and
  the station each works for. A station or oven in "Made by" opens in turn, Back goes up. Everything it reads is on the wire (station
  job, craft orders, order queues, the build's parts), so a joined client sees what the host sees. It never changes an order.
  `--station-check SITE --build NAME --planner-view` prints the Lines rows' parts and every drill-in at the end of the run.
- **The Map tab** (Sean, 2026-12-01: "a top-down overview... of all the connected machines and their statuses, so the player can debug
  which machine stalls"). `PlannerMap.cs` lays out the network's machines (members less the consoles) once a rebuild: each its footprint
  from above (a block machine's every cell, a station's bay included), on a floor by its lowest point (a new floor past a 3 m gap; a
  floor picker shows from two), each line's machines in a faint box with its name (not for a line spread over the works), and the links
  that always carry a piece from one machine to another (conveyors and chutes off a machine's own parts through joins and tiles, roller
  runs from the bed or bay their first tile butts to the one past their last, into a station's pick pads or an oven's tunnel; a Router
  ends the walk, and cranes and rovers aren't drawn). States are copied from the console's rows: green working, amber waiting, red
  stuck, grey idle, and a pulsing ring round one waiting or stuck over a minute ("stalled"); how long a machine has held its state
  outlives rebuilds (kept by name). Hover says what it does and for how long; a click opens the Lines drill-in (a station's or oven's
  own, a line machine's line's) in the tab, "< Map" goes back. Wheel zooms, a drag pans, Fit fits. Laying out Works II takes 0.2 ms.
  `--station-check SITE --build NAME --planner-map` prints it; the window tool's `plannertab 7` shows the tab.
- **Stock tab** (storage review brief H, Sean 2026-12-05; `PlannerStock.cs`, `UiPlannerStock.cs`, drawn beside Map): every store on
  the console's body, whatever its network: pads (a welded pad once, by its owner tile, named "Pad 6 x 10"), Piece Racks, shelves and
  Die Walls (any part with slots), bins, silos and bunkers, Storage Volumes, stockpiles and cargo holds; a machine's own bins, a station's
  hold, terminals, benches and beacons are left out. Each row: what it holds (the two biggest kinds and "+N kinds", or the bulk), fill
  (a rack or pad by `ConstructRackPack.Fill`, slots used, bulk against `ConstructStorage.Capacity`, a volume's parts by their space), and
  its role (a pad's Pad role, "keeps N", the Takes filter). A search box (names, roles and every kind held), a kind filter, Hide empty
  and a sort (kind, fullest, most held, name). A click marks the store for 10 s: a cyan outline on it (every tile of a pad) and a 40 m
  beam (`ConstructRenderStockMark.cs`), and a ring on the Map tab, which turns to its floor. Both peers work it out from the stores they
  hold, so nothing new is on the wire (Works II: 120 stores, whose stores are 1-2 KB of a joiner's packets already). The list is made
  again at most once a second and only when `StructStamp` or the part count changed (0.36 ms on Works II); the counts are read once a
  second (0.13 ms) and a row's text made again only when its store changed. `--station-check SITE --build NAME --planner-stock` prints
  it; the window tool's `plannertab 8` shows the tab and `stockmark N` clicks the N-th row.
- `--planner-check SITE [--link lines|all]` builds a site headless with a Planner Console linked to every Line Console (and station and
  oven) and prints the network, the rows and the screen: Zero Day Works II gives 22 linked, 51 members, and its six Laser Cutters not
  linked (no Line Console's Run reaches them). The new part file moved part ids (protocol 511); its recipe is at the end of `Assembling.Tail`.

### Submodules (sub-blueprints, 2026-11-16)

Design and the user's answers: `docs/sandbox/design/sub-blueprints.md`; status and what is left: `sub-blueprints-notes.md` beside it.

- **Uses.** A player blueprint may contain other saved blueprints: its file's `"uses"` (id, name, version, `lock`, Rot24 `turn`,
  `at`, `after`: the parent step its steps follow, `on`: its joining links, `over`: paint and settings kept on that use). A step may
  name a use's step as `["uN", k]` (steps' `on` and `also`, wires, hoses, links). `SubBlueprints.Flatten` (`Source/Constructs/
  SubBlueprints.cs`) resolves every use (a pack's own, `ship:<name>` for a shipped one, else the player's folder by id; a lock its
  `.versions/<id>/<version>.json`), and lays its steps out turned and placed into one ordinary flat blueprint, with a `UseMap` (each
  step's use, each use's steps and its own flat blueprint). Limits: 8 deep, 128 uses a blueprint, 1,024 a tree; a loop and a missing
  version are refused by name. Every reader builds the flat form: the station, a stamp (both peers; the client uploads it packed with
  every version it built), the Blueprint Desk's check, the shipped list (a shipped blueprint may use shipped ones).
- **Ids and versions.** A blueprint gets `"id"` and `"version"` the first time it is stamped or saved with uses; saving over it keeps
  the old text in `ConstructBlueprints/.versions/<id>/` (the last 8 and any a lock names) and bumps the version: a live use builds the
  newest. The Blueprints tab shows each blueprint's uses with Live / Lock per blueprint used, red when it no longer builds (cached in
  `.checks/` by the versions under it), and **Pack** (`Packs/NAME.pack.json`: the blueprint and every version its tree names; one
  dropped in another player's `ConstructBlueprints` folder is unpacked on the next list).
- **Tags.** A stamp tags its parts as one use (`CPart.Use`, `Construct.Uses`: id, version, lock, turn, origin, parent, the parts'
  hash); a station's build tags each use's parts. Tags follow copies, splits, merges and freeform welds, travel at the end of a
  body's Full (protocol 324) and save in a `USES` block. The selector's look line says "part of Pod #2 (v1, live)" (", changed" when
  its parts moved). The save window lists the uses: an intact one (parts as stamped, square, on the grid) is saved as a use, Live or
  Lock; a changed one is saved as plain parts by default, or as the **next version** of its blueprint, or as a **new blueprint**; a
  selection that is nothing but one use keeps its inner uses. Paint and settings changed on a use are kept on it (`over`), and stay
  through a live update.
- **The job tree.** A job whose blueprint has uses is a root: each use is a row (`ConstructStationTree.cs`). A use's steps are
  another station's (never ordered, never fitted here) until it is in place or built here. At the 2 Hz look a waiting use is
  dispatched to a Building Station **on the same construct** whose network shares this one's, its **Sub-jobs** setting Auto (group
  Bay, default on), powered, idle and with a bay big enough: one whose bay touches this one's first, then the smallest bay, then the
  nearest. The sub-station builds the use's own flat blueprint (no finish, no fill: the whole ship's), tags the body as one use and
  either hands it over (bays that touch) or frees it, frozen, for a player to move ("nothing carries it: move it into the main
  station's bay"). A body of that use set down within 8 m of the bay (a sub-job's, or one a player stamped or built) is taken.
  **Nothing takes a use for 30 s: the station builds it itself, part by part** (the user's answer 1).
- **The big fit.** Every part of the body is matched to its flat step at the use's place (part, 1 cm, turn): a part the use doesn't
  have refuses the body with the reason; **a missing or shot-off part is fitted here afterwards as an ordinary step** (the user's
  answer 5). The body is drawn to its spot over the first third of 5 s + 1 s a tonne (60 s at most), then welded in one tick
  (`ConstructWorld.MergeAt`: the exact merge, no sockets auto-linked, one rebuild after the joining links); damage carries over. A
  delivered use's own links are not laid again. Measured on the 2-core box: a 2,605-part use merges, links and rebuilds in 2.5 ms
  (9 ms on its first, with the JIT); costing a tree at the limits (1,005 uses, 2,606 steps) slices at 1.4 to 2.6 ms worst.
- **Wire and saves.** `CBodyKind.Station` carries each job's role, a sub-job's header and up to 64 rows (state, station, body,
  fitted, steps, name, number, note); `StationOp.CancelUse` (n: the row) cancels a use's sub-job and dispatches it again. The
  `SUBJ` block keeps each job's role, stamps, pinned tree (the root's blueprint packed with the versions it started with: a load
  builds the same tree), its way down it and its rows. Cancel at the root cancels every sub-job and takes apart delivered bodies; a
  sub-job whose root is gone waits, and Release frees its body.
- **Tools.** `--sub-blueprint NAME [--roundtrip] [--tree-size]`: the tree, the join check (each use built alone and merged at its
  place equals the flat build), the save round trip (as a station build, as a stamp, with a part off), and a full-size tree timed.
  Window tool: `subbp` (every station's job and rows), `subbp stock`, `subbp cut` and `subbp carry` (host shortcuts: a finished
  sub-job's body loses a part, or is set down beside its main station's bay), `subbp bodies`.
- **Carriers (2026-11-16, the user's answer 7).** A finished body still in its sub-station's bay is carried by a Loader Arm or
  Bridge Crane on the same construct that is idle, powered, not manned, not Off, whose payload and largest piece take the body and
  whose reach holds both the body and its use's spot (`ConstructLifterBodies.cs`). The hand moves on its usual path (an empty hand:
  no new bytes); the server poses the frozen body on it each tick and clients get its poses. At the spot the main station takes it
  for the big fit. The sub-station is free once the body has left its bay; the main station keeps watching the body. Bays that touch
  still hand over; a body set down within 8 m of the bay (out of its own) is still taken.
- **Rank.** A sub-job's orders rank by its main station's Feed priority and its build's age (`StationJob.OrderAge`): the oldest ship
  goes first.
- **The selector's frames.** With the selector out, each outermost use within 60 m has a thin cyan frame and a label ("Submodule Pod
  (live)"), amber with ": changed" when its parts moved (`UseFrameRender.cs`; worked out on a structure change, not per frame).
- **Showcase** (`--gen-parts submodule_showcase`): Submodule Pod, Submodule Skiff (two pods as `ship:` uses, one turned) and
  Submodule Yard (two stations whose bays don't touch, a Loader Arm between). Spawn the yard, pick Submodule Skiff at its first
  station: a pod is built at the second and the arm brings it (42 s on the 2-core box with `subbp stock`).
- **Window tool:** `bpui stamp NAME`, `selectall`, `rows`, `save NAME [replace] [lock|live] [newversion|newblueprint NAME2]`, `list`,
  `lock NAME USE on|off`, `pack NAME`: the Blueprints tab's and the save window's own calls; `subbp arms`.
- **Not yet:** uses inside uses are framed only as their outer use; a Bridge Crane's carry is the arm's code path but untried; uses
  in a selection with ropes, springs, no-collide pairs or tracks are saved as plain parts.

## Linked logistics (2026-11-16)

Design: docs/sandbox/design/linked-logistics.md (the user's answers at its end win); status: linked-logistics-notes.md. Code:
`Source/Constructs/LinkedLogistics*.cs`, `Game/GameSandboxLinked.cs`, `UI/UiLinked.cs`. Parts: the part kit's `logistics_link_parts`
(Constructs/Parts/LinkedLogistics), Tab inventory: Storage and Logistics, Linked logistics.

- **Link ends.** A Logistics Transmitter shows a six-letter code; a Logistics Receiver on the same planetoid takes it (its panel, the use
  key). A Logistics Relay does both and reaches the whole star system (a Relay at each end). A pair is two-way: each network orders from
  the other. A network is the end's whole body, at most 4 ends. Linked output: 1 while a partner answers; Waiting: parts wait for a ship.
- **Remote orders.** What a terminal or station order (or a chained input) can't get from its own network goes to a linked network that
  holds or makes it (same planetoid first, then most stock): there it is an order at that network's **Cargo Dock**, a terminal-like
  staging hold fed by its chutes and Routers; what lands in it is claimed for the line. The consumer's row says "at Works: 4 ready -
  needs a ship". A terminal lists linked networks' stock and makes ("4 at Bluestone Works").
- **Docks and ports.** A ship held by any Docking Clamp of the construct, with its **Cargo Port** within 8 m of a Cargo Dock, trades
  two parts a second each way: unloading into the dock (stock for that network), then loading what waits into its Storage Volumes and
  Piece Racks. Each part is a manifest line on the port (card: MANIFEST). Ship destroyed: its lines are lost and ordered again. A part taken
  from its hold: the line shrinks and is not ordered again.
- **Routes** (Route Computer, a working Flight Stabilizer): 2 to 4 Cargo Dock stops set in its panel or the command view's ROUTE...;
  each stop's leaving rules (full %, minutes waited, nothing more to do; first met). On one planetoid it flies to 30 m over the dock and
  sinks until the clamp takes it. A stop on another world is flown through space to a low orbit there and settled on the ledger at the
  dock's rates (not landed). Fuel: it waits when it has less than 25% over its last trips' most. A pilot's keys suspend it.
- **Closed worlds.** A world nobody is on is asleep: its ends' reports stay, its factories' output for posted lines is estimated (stock
  at once, makers at their recipe's pace, never past their inputs), and a route ship's stop there is settled on the ledger; when the
  world opens, what was settled lands in its stores.
- **Dispatcher.** Route ships of its owner that dock here join its fleet (8); an idle one is sent on a run (here, there, back) when
  waiting cargo reaches its threshold of the ship's payload, or the oldest line passes its timeout. It also fetches from a supplier
  without a Dispatcher.
- **Linked sub-jobs.** A Building Station set to Sub-jobs **Linked** takes sub-blueprint uses offered over a link, before the root's 30 s
  fallback. The finished module is carried into a ship's Cargo Volume; docked at the root's construct (or set down within 60 m of the
  root's bay) it is handed to the root's delivery.
- Showcase: Linked Works, Linked Yard, Linked Hauler (`linked_logistics_showcase`): the hauler flies on four electric lift fans, and each factory's clamp charges it from four Battery Packs (a docked route ship under half charge waits to charge). Headless check: `--linked-check`; window verb `linked`.

## Lifters

Scripted machines that carry pieces (design: `docs/sandbox/design/arms-and-cranes.md`; code `Source/Constructs/ConstructLifters.cs`,
drawing `Source/Render/LifterRender.cs`, parts `Source/PartKit/Generators/LifterParts.cs`, `--gen-parts lifter_parts`). Nothing is
simulated: a carried piece moves on a path worked out from the move's ends on every peer, and passes through everything.

**The fixed arms went (2026-11-24, arm kit part 4).** The tier arms (Loader to Plasma), the Heavy, Shipyard and Long arms and the Module Fitter S
are kit presets now (`ArmKitParts`, "Kit Loader Arm" and on; the Zero Day works' Heavy is a Kit Heavy Arm XL, booms 80 cm longer, so it
reaches its jobs from 3 m over). Their part files and Assembler rows are gone (`AssemblingTable.Removed`, mark `asm-rows-2026-11-24-arms`:
an old choice of one builds an Arm Core). A saved one loads as its preset, shoulder where its shoulder was, bottom on its floor
(`ArmKitMigrate.Restand`). The yard's two north arms stand their folded 30 m masts under the yard crane's rail, raised to 32 m
(`YardMasts` 16), south of the shed's last truss (the 4 m bay at z -197 went: `TrussSouth`). The table below is the old arms', for reading old notes.

**The Loader Arm** stands beside a Building Station and is one more pair of hands: when idle and powered it asks the stations
building in its reach for a step it can fit (the part's middle in reach, the part within its payload and size, its kind in the
hold), takes the part out of the hold, carries it up, round its base and down, and fits it with the station's own fit. A world fits
at most one part a tick. The station keeps fitting on its own timer; nothing changes until an arm stands beside it. Its part file
holds only the plinth and the slewing ring; the turret, upper arm, elbow, forearm, wrist and gripper are posed each frame by two-link
inverse kinematics from the hand (`ArmIk.Solve`), in the tier's colours (`lifter.look`).

| Tier | Part | Reach | Payload | Largest piece | Hand speed | Handle | Power (while it moves) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | Loader Arm | 1 to 4 m | 500 kg | 1.0 by 4 m | 3 m/s | 0.8 s | 600 W |
| 2 | Workshop Loader Arm | 1.2 to 5 m | 1 t | 1.25 by 5 m | 4.5 m/s | 0.6 s | 1.1 kW |
| 3 | Industrial Loader Arm | 1.5 to 6 m | 2 t | 1.5 by 6 m | 6 m/s | 0.45 s | 1.9 kW |
| 4 | Military Loader Arm | 2 to 8 m | 4 t | 2.0 by 8 m | 9 m/s | 0.3 s | 3.4 kW |
| 5 | Plasma Loader Arm | 2.5 to 10 m | 8 t | 2.5 by 10 m | 12 m/s | 0.2 s | 5.8 kW |
| big | Heavy Loader Arm | 3 to 14 m | 16 t | 6 by 16 m | 10 m/s | 0.3 s | 12 kW |
| big | Shipyard Loader Arm | 3.5 to 18 m | 24 t | 10 by 24 m | 9 m/s | 0.4 s | 20 kW |
| big | Long Loader Arm | 3 to 14 m | 6 t | 4 by 16 m | 10 m/s | 0.3 s | 8 kW |

Each tier grows by the machine tiers' size (x1 to x2.5) and has its look: a rusty derrick on timber props, blue cast iron with
cream trim, a yellow hydraulic arm with its power pack, olive armour with sandbags, a dark rounded drum with a glowing ring.
Recipes come from the Assembling generator's rule: Gear Sets at tier 1, Servo Motors from 2, 2 Circuit Boards (once a Control Unit) from 3.

**The big arms** (Sean, 2026-11-24: arms that carry a shipyard's pieces from the line pads straight into its building bay;
`LifterParts.BigArms`, folder `Lifters/BigArms`) are past the tiers: a 3.5 m square pedestal (14 cells, `"centre -y"` stands it
by its middle; the Long arm's is 2 m, the Industrial's, for a narrow strip between two bays) with the Industrial look (yellow, hydraulic) scaled up, the shoulder 4.6 and 6.5 m up and the links 3.5 and 5 times
the tier-1 arm's (the drawing scales by `Upper / 2.3`; the lifter key's `"housing"` keeps the drawn housing and counterweight to the
pedestal's size, so they turn within 1.6 m of its middle). Their screens and the station's Fitters line name them by the part's name
("Shipyard"), not by their machine tier (5). They carry the hull pieces, decks and keel bands a Plasma arm can't (the Zero Day frigate's run
to 14 t and 22 m), and work as every arm does: a piece on a pad or a run's end in reach goes straight to a ready step
(`ConstructLifterDirect.cs`), and the station's offers give them steps whose part lies on a pad they reach. Their Assembling rows
are the last in the table (`AfterCloche`).

`--station-check SITE --build NAME --seconds 3 --reach` reports, for every arm by a station's bay: the steps of the build it can fit
(size, payload and reach at the part's middle with its wrist lift), whether it reaches the hold, and how much of each pad's deck
(the station's own pick pads and any pad within 30 m of the bay) is in its reach; then each pad's cover by any arm, and the steps no
arm fits with the reason.

- **Settings** (configure tool, group Lifter): **Works** (Auto, Station only, Carry only, Off; carrying between machines comes in a
  later phase, so Carry only and Off keep it from station work) and **Carry height** (m over the higher end of a move before it
  turns; capped so the arm never stretches straight). A loaded carry goes higher when something stands in its way: the server
  looks along the arc the piece makes round the base (its footprint as it turns) for the tallest box under the arm's highest carry
  and lifts the piece 0.3 m over it, as a crane does over its straight run (`ConstructLifterClear.cs`, 2026-11-24, for the big arms'
  17 m decks); what stands taller than the arm can reach is passed through.
- **Ports**: in **Run** (a wire held low keeps it from starting a move); out **Busy** (a move runs), **Alarm** (it holds a piece
  nothing takes), **Moved** (parts it fitted since the world loaded).
- **Looking at it**: the look line says what it does or waits on ("fitting a Wheel Hub to the Buggy, step 12 of 26", "waiting:
  nothing in the hold it can carry to a place in its reach", "no power, stopped") and its reach is drawn in amber: two rings at
  its floor and at the top of its reach, and a post over each building station's hold, green when it reaches it.
- **The station's panel** says who fits: "Fitters: the station, 2 Loader Arms (Scrap, Workshop) - about 1.2 light parts a second".
- **Power**: it draws its wattage only while it moves; without power it stops where it is (the client's drawing stops too) and
  goes on when power returns.
- **Saves**: a piece in a hand is saved in the body's `LIFT` block (after `LOGI`) and loads in the hand; the arm's first look
  carries it back into the hold of a station building in its reach, and the build goes on. With no such station it waits holding
  it (Alarm). A part that is no longer a lifter sets the piece down loose.
- **The wire**: `CBodyKind.Lifts`, a body's lifters when a move starts, ends or waits (about 53 bytes a lifter; protocol 290).
- **Window tool**: `lifter` (every lifter: state, reason, moves, the step's cost), `lifter place [TIER] [SLOT]` (host: an arm of
  that tier at slot 0 to 3 round the station's bay), `lifter await`, `lifter holding` (until a hand carries a piece).

**On the logistics network** (phase 5, `ConstructLifterNet.cs`; notes `docs/sandbox/design/lifters-phase5b-notes.md`). An arm also
carries between the points it reaches with no conveyor on them: racks, Lay-down Pads, a machine's Piece out, an Assembler's, a press
bay's or a Panel Former's Piece in, and a Crafting Terminal's tray. On its body's logistics map each pick-to-put pair is an edge
(its metres out and back plus a handling, worked out on each peer from the parts), so a Conveyor Router sends a piece toward the
arm's pick rack or pad when its way goes on by the arm, a chained order or a fetch from stock crosses it, and a terminal's network
reaches the machines an arm serves. Overflow is never carried store to store. A **pick pad** is a Lay-down Pad among an arm's
points: a station's part too big for its hold is asked for as before and delivered to the pad (a Router sends it there, an arm
brings it, a fetch rides there, or a player sets it down on it), and the arm fits it from there; what the pads hold for a build is
claimed for it. A pad takes in a loose part at rest over its hold, as new; a damaged one is left lying. A block Assembler's Piece
out is its whole bed too (2026-11-22, `OutZone`): what it leaves on its bed is picked from there by any lifter that reaches a spot
over the bed, and a machine's out gives any part its machine's recipes make, not only its recipe now (a finished order queue left
the Zero Day keel lying). The lifters take turns at a step's four decisions (with a station open the first four in the list took
them all), and a piece's wrist lift is half its bounds' diagonal from its middle, not from its origin (a ship section's origin is
the ship's; what poses a carry by its origin adds the middle's height over the origin, `OriginLift`). A loaded carry's path is its piece's middle's (`PoseMiddle`, `CarryTicks`; the origin is posed from it), and an empty hook starts
back over where it let go: the Zero Day keel's carry to its pad went from 94 s to 59 s, most of it the yard crane's hoist. Window tool: `lifter net
[TIER] [pad]`, `lifter edges`, `lifter steps`, `lifter bigparts`, `lifter bigrack NAME`, `lifter pickpad [empty]`, `lifter crowd N`;
`logi net` marks a way "by a lifter".

**Straight to the destination** (Sean, 2026-11-23: "parts should move directly to their destination if possible"; `ConstructLifterDirect.cs`).
Production is made to order, not to a backlog, so a lifter in Auto that picks a made piece (a machine's out or tray, a run's end, a stock
rack's piece) fits it at once when a building station has a ready, unclaimed step of that kind whose place the lifter reaches: the piece
counts for the station's order as if it had landed in its hold, the step is claimed and the move ends in the station's own fit
(`DirectStep`, `StartDirect`; log line "straight to step N"). Only a piece no ready step in reach takes goes on as before: a machine's
input that wants it, the pick pad, a hand-off, else storage. A piece riding to a run's end bound only for storage (no order) tries a want
or a hand-off in reach before the store it was riding to. On the Zero Day works line C's crane fitted a deck kit's 13 plates straight
from the Panel Former's run (they had gone to the pick pad and back, one at a time: 4 in 1500 s before, the whole kit after).

**The Bridge Crane** (phase 6, `ConstructCraneRails.cs`; notes `lifters-phase6-notes.md`) is a lifter of kind `bridge`: Crane Rail
sections laid end to end in two runs a span apart on whatever the player stands them on (Medium Columns on an Adapter Medium to Small
on a small floor), and a Crane Bridge bolted to the outer side of one run by its +x socket. Its reach is the box between the runs, under
the rails, down its hook's drop; everything an arm does it does in that box. Its look line, screen and Alarm say when it is off its
rails or its far end has none. The rails are walked again only when a rail's or a bridge's place changes. Four classes: Small (Crane Rail
Small 1 m, a 4 m span, 5 t, for small container ships; `Constructs/Parts/Lifters/SmallCranes`), Medium (8 m, the Dray's hold), Large and Capital.

**The Hall Crane** (design page drawing 24, Sean 2026-11-21; parts from `LifterParts.cs`, `Constructs/Parts/Lifters/HallCranes`) is a
Bridge Crane on the block rules, for moving pieces between machines, pads and roller runs; it comes on top of a machine's own crane,
never in its place. A **Crane Rail Block** (2 x 1 x 2 m, `craneRail`) is 2 m of runway girder for the top of a Mast Block column: blocks
in line end to end make a run, as sections do. A **Crane Core** (2 m cabinet, lifter `bridge` with `"hall": true`) bolts beside a run
by its +x socket (the rail's foot at its middle height). Its numbers come from its rails at each walk (`ConstructCraneRails.HallWalk`):
the span is the gap to the nearest parallel run across at the same height, at most 32 m (`HallSpan`); the reach across stops 1 m short
of each rail; the lift is 20 t plus 5 t a rail block in both runs; the hook drops to the lowest Mast Block foot under the rails (the
floor); the largest piece is the span less 2 m across and the shared run long. Every other fixed part under the span must stay under
the hook's highest point (1.6 m under the rails' top): the tallest one that doesn't stops the crane, named on its look line and
screen ("the Extruder stands up into the bridge's way"). More Cores on the same rails make more bridges, each with its own queue.
Drawn from the hook's place as the classed crane is, at a 2 m scale, with a cab hung under the girders near the near rail (KEEP
CLEAR on its sides), festoon loops along the girder and hazard stripes on the hook block; each rail block's amber lamp flashes while
a bridge moves within 3 m of it (`ConstructLifters.RailLit`, drawing only). The classed cranes stay (the Medium for the Dray's hold;
the Large and Capital keep their Assembler rows, which saved recipe numbers count). The **Hall Bay** blueprint (`HallShowcase.cs`) is
a 24 x 20 m floor with a 16 m Hall Crane on two runs over three-mast columns, an Extruder with no conveyor and a 3 x 4 pad of Pad
Tiles: the crane carries each angle from the Run-out Table to the pad. A crane (or an arm) also picks from the end of a Roller Tile
run that has no way on (`LiftPointKind.RunEnd`, `RollerRuns.EndRunAt`: the run ends at its own last tile's Run end and no conveyor
leaves that tile's Piece out): the lead piece waiting there comes off the run into the hand and goes to the store it was riding to
when that is in reach and takes it, else by the Routers' rule (a want, else storage); the run's look line says "waiting at the run's
end for a crane or an arm". Hand orders don't pick from a run's end. Hall Bay has such a run: three tiles down the bay under the
span (`logi spawn 3 Roller Tile@<tile>` puts Gear Sets on it; `logi runs` lists each run and whether its end is a pick point). Not
yet: a hall crane doesn't yet skip a machine bed that the machine's own crane serves (no machine has its own crane yet).

**Pad Tiles** (design page drawing 23, Sean 2026-11-21; parts from `PieceRackParts.cs`, `Constructs/Parts/Pads`; code
`ConstructPads.cs`). A Pad Tile is a 2 m deck with no Core (`machineBlock` family `pad`, `"seed": true`). Tiles welded side by side are
one pad: `MachineBlocks.Build` floods each weld from its lowest-index tile (the seed, the owner) and takes the largest full rectangle
holding it, at most 16 x 16 and 128 tiles; tiles turned differently from the owner, or outside the rectangle, are pads of their own.
The owner's store is the pad's: `ConstructPads.Owner` sends a conveyor's end, F, Shift+F, the physics gun, the look ray and the
logistics map's node to it, and `ConstructPads.RackDef` gives every tile the rectangle's hold seen from that tile (500 pieces a tile,
capped at `CStore.MaxPerKind`), so packing, drawing and lifters read the same places from any tile. Lists of stores (racks, lifter
points, stock targets, the dock's fill) skip the other tiles. The stack is 1 m with no mast, and 2 m more for each Mast Block on the
tallest column stood on the rectangle; the hold sits inside the kerb and the corner posts, but a mast in the middle of a pad stands in
its hold. A pad lies flat and open, so one piece wider than its hold may use it to its tiles' edges, and with no mast on it one piece
of any height lies there alone (`ConstructRackPack.Fit`; Sean, 2026-11-26: Works II's keel Hull Sections, 3.83 m wide and 2 m tall,
sat on a Laser Cutter's bed for good, as the 4 m lay-by pad it rolls onto could never hold them). Pieces on a pad lie side by side
as well as along it (`ConstructRackPack.PadPlace`; Sean, 2026-11-27: a 9.5 m deck took a whole 20 m row of Works II's main station
pad, centred, and the hull piece the station wanted next sat half on the pad for good): a new column goes in the first free spot by
its near end, then across, its stacks covering at most half the pad's width; with no spot free the pad's columns (24 at most) are
laid out again, largest first, and nothing moves unless they all fit. Each column's place across and width go on the wire. The kerb, its white in bands and the three in ports (-z, -x, +x; +z is the implicit Piece out) are seams, so a pad shows
them only on its open edges. A **Rack Side** is drawn only: a 2 m fence of bars welded to a tile's side; sides end to end show one post
at each joint (`"seamSame"`: a part's seams hide on faces welded to its own kind, `MachineBlocks.SeamSame`). A tile's own store
holds nothing while it is in a bigger pad; pieces it held from before it joined show again if it is split off. Not yet: the showcases'
Piece Racks and Lay-down Pads aren't swapped for tiles, and the old rack parts stay until they are.

**Pallet racks** (storage brief A, Sean 2026-12-05; beams 15 cm deep on a 4 m span, 10 cm on 2 m; parts from `PieceRackParts.cs`, `Constructs/Parts/Racking`; code
`ConstructRackLevels.cs`). A **Rack Upright** is a frame of two dark steel posts with punched slots, foot plates and a zigzag of braces:
2, 4 or 6 m high, 1 m deep (Deep: 2 m); uprights stand on each other by their foot and top sockets (a section on one of its own kind hides
its foot plates and cap: `seamSame`). A **Rack Beam Level** is two yellow beams and a slat deck, 2 or 4 m long, 1 m deep (Deep: 2 m),
welded to an upright's side at any half metre (its end sockets are on the deck's line; the next upright goes on its far end). Each level is
a store of its own that is a pad (`storage.pieces.open` and `level`): it takes what a pad takes (pieces, baked parts, welded groups,
machine blocks, empty store parts), its columns lie side by side as a Pad Tile pad's do (`ConstructRackPack.TilePad`), a piece that only
fits turned lies across it, F takes the piece looked at, and a loose piece set down on it goes in (the pad's take-in). Its hold's top is
10 cm under the beams of the level over it, else 0.5 m past the top of the uprights at its ends, at least 0.5 m over its deck (a
level on its own: 1.5 m); pieces a new level over it leaves with no room are set down loose in front of it, and said in the log; `ConstructRackLevels.Build` works this out on every peer at the rebuild into a derived def (`Construct.PadDefs`, read
through `ConstructPads.RackDef`), so nothing new is saved or sent and a level whose hold changed is packed again. A level with another
over it is *covered*: cranes and arms reach down from above, so their point lists skip it (`ConstructLifterCarry`, a station's pick
pads), and the look line says "by hand or an Aisle Stacker" beside its clear height. The Pad role setting applies. The **Pallet Rack Row** blueprint is three
4 m bays of 4 m uprights with levels at 0.5, 2 and 3.5 m. Not yet: levels side by side don't join into one store.

**Aisle Stacker** (storage brief B; code `ConstructLifterStacker.cs`, part `LifterParts.Stacker`, drawn by `LifterRender.DrawStacker`).
A lifter of kind `"stacker"`: a drive cabinet (Racking section) at the near end of a run of Small Crane Rails laid on the floor down an
aisle, welded to its `rail` socket. It is of the cranes' family (`LifterDef.Bridge` and `Stacker`): its def is copied per part with its
rail's run worked out on each peer (`ConstructCraneRails.Walk`, one run, no far rail; nothing saved or sent), and its lift word and
clocks are a crane's. It reaches every rack level, pad or machine point either side of its rail between 0.6 and 2.4 m across, along its
run, from the floor to 7.5 m, covered levels too (`InReach`'s stacker box), up to 256 points (`PointCap`; other lifters keep 32). A carry
is worked-out legs, no physics: the forks lift the piece 5 cm and draw it into the aisle, the mast travels and the carriage rises or
falls together, the forks reach out and set it down (`StackerAt`); its hand is under the piece (`HandOn`), and an empty return draws its
forks in. It serves no station bay (`NearBay`). On the logistics map a pallet rack's level is stock, not a pad (`ConstructLifters.IsPad`):
a level's piece may go to a pad (a station's pick pad at the aisle's end) but never to another level, and levels take the map's
destination slots after every other store (past 128 they get none, logged `[logi]`). A 20-bay, 5-level aisle (200 levels) costs about
4 us a tick idle and under 0.3 ms at worst. Not yet: a three-way turret head (a piece turned end on into a level), and the panel names
levels only by part.

**Toast racks** (storage brief C, Sean 2026-12-01: deck plates stored on edge; the part from `PieceRackParts.cs`, code
`ConstructRackPack.StandTurn`). A **Toast Rack Tile** is a Pad Tile's deck, kerb and skirt with a row of dark steel posts (rubber caps,
bolted foot plates, yellow rails) at each end of its slots; tiles weld side by side into one rack as Pad Tiles do (their own family,
`machineBlock` "toast"), and the posts are seams, so a rack shows them only at its two ends. It takes **flat** pieces only, whose thinnest
side is at most a sixth of their middle one (`ConstructRackPack.Flat`, `FlatShare`); anything else is refused, "stands flat pieces only".
Each piece stands on edge (`storage.pieces.toast`): its thinnest side across the rack, its longest along the slots and its middle side up,
one piece to a slot as wide as the piece plus 5 cm, no layers. The turn is the first of the 24 that does so, worked out from the def
alone and kept on it (`ConstructPartDef.StandRot`), so nothing is saved or sent; packing, drawing, lifters and the take-in all read it
through `ConstructRackPack.Turn`, `Lo` and `Hi`. The hold is 2 m tall, 2 m more for each Mast Block on the rack. A crane or arm putting
a piece in storage prefers a toast rack in reach over a flat pad (`ConstructLifterCarry.PutFor`). There is no conveyor way in: cranes,
arms and hands load it. Where a column of stood pieces crosses a seam between tiles, 1 m divider posts stand between its slots (its two
sides and every third gap), drawn near and only beside stored pieces (`RouteRender.ToastDividers`), so the pieces in a long rack's
middle read as held.

**Pad roles and tidying** (Sean, 2026-12-01: "idle arms ... should be allowed to move pieces around storage pads to better utilize the
space available", with pads that are outputs of production systems told apart from pure storage; code `ConstructPads.IsOutput`,
`ConstructRackTidy.cs`, `ConstructStationTidy.cs`). Every Lay-down Pad and Pad Tile pad has a **Pad role** (Logistics, in the `mode`
setting's slot since the setting list is full): Auto (default), Production output or Storage. Auto reads how the pad is fed: a conveyor
ending on it, a Roller Tile run butting it or a machine's Out Table beside it makes it a production output, else it is storage; the look
line says which ("storage (auto)"), as does `--station-check`'s pick pads line. A Building Station's rover that has nothing it can fit
now (the look found no step any rover can take, or no build is on) may tidy one of the station's own pick pads whose role is storage,
one piece a trip: a kind's last stack goes onto its earlier stacks when they have room for all of it (a column narrows, an emptied
column frees its floor), and on a Pad Tile pad a one-stack column moves to the first free spot at least 10 cm nearer the pad's fill
corner, so free floor gathers at the far side. Pieces only ever move to an earlier place, so a pad settles. A kind the station's build
still needs is never moved, nor a pad a rover is taking a piece off; a tidying rover is free for the next step at once (`FreeForStep`)
and the store changes only when it sets the piece down, so a tidy cut short leaves the pad as it was. Both peers work the move out from
the pad's store, so a client hides the carried piece with no more on the wire than its pad and kind (protocol 536). Works II's pick
pads are all fed, so all production outputs: set one to Storage to let its station's rovers tidy it.

**Roller Tiles** (drawing 23, Sean 2026-11-21; parts from `PieceRackParts.cs`, `Constructs/Parts/Pads`; code `RollerRuns.cs`). A
Roller Tile is a 2 m bed of powered rollers with its tops at the bed machines' work height (1 m, as an Out Table's), going its +z way.
Tiles welded together are one **run** (`machineBlock` family `roller`, seeded as Pad Tiles are; all turned one way): the largest full
rectangle holding the lowest-index tile. A run is one ordinary conveyor link along its middle, as wide as its tiles across (6 tiles,
12 m, at most) and 30 cm more, since a piece may overhang its rollers a little (`RollerRuns.OverhangCm`: a one-tile run carries 2.3 m), from its -z end to its +z end, which the server lays and lays again after any rebuild that changes it
(`RollerRuns.Sync` on the conveyor step; `IsRun`: a link of two nodes, both on Roller Tiles), so riders, saves and the wire are a
conveyor's and pieces ride at `ConstructConveyor.Speed`. It starts at what is butted on its in end (an Out Table gives its machine's
out table, which the former or cutter hands its piece to; a Run-out Table gives its Extruder's Piece out, "Extrusion" above; a Turntable Tile; a Pad Tile's Piece out; any conveyor out port there) or at
its own first tile's **Run start** port, and ends at what is butted on its out end (a machine's or a pad's Piece in, a Turntable Tile, a Panel Former's or Laser
Cutter's bed: its Core's Bed in, "Extrusion" above) or at its last tile's **Run end**, where pieces wait at the end for a crane, or go on along a conveyor linked from the tile's
**Piece out**. A conveyor linked into any tile's **Piece in** puts its pieces on the run at its start (`ConstructConveyor.Pass`, `RollerRuns.RunOf`). A run butted on another run's tile doesn't join it: crossing runs meet at a Turntable Tile. Tiles on a freeform weld make no run, and a body keeps at most 128 runs laid. **Tiles set down together are one body** (Sean, 2026-11-25): a Roller Tile or Turntable Tile set down on the ground within a metre of a still body's tile squares up so a free side socket meets it (`ConstructPlace.TileSnap`, the ghost and the server alike; the look line says "Joins the tiles beside it"), and when it is done it is welded into every body whose tile it touches, as F with the attach tool would (`ConstructEdits.JoinTiles`: the bigger body stays; only bodies the player may join). One welded onto a body that touches another body's tile joins that too. Tiles already apart in a save stay apart until joined with F. A run an even number of tiles wide
uses the `+x` twins of the run ports, on the line between its middle tiles. Tiles have sockets at 0.5 m (an Out Table's) and at 0.1 m
(a Pad Tile's), so a run welds to either. The rollers turn while a piece is on the run (`RollerRuns.Moving`). The **Turntable Tile** is
a junction: a run ending in it passes its pieces in turn to the runs that start at it, never back out the side they came in, turned
to the new run's way (its disc turns while a piece crosses). A turntable sends a piece that has a destination (a store, a tray
or a machine's input it was given by a Router or its maker's order) the way to it, as a Router does: it is a Router slot on the
logistics map (`LogiMap.Routers`, so a way may pass through it, and it counts towards `MaxRouters`), and `ConstructLogistics.TurntableWay`
reads its next hop, never back out the side the piece came in; while that way is full the piece waits. It only follows a destination:
a piece with none, or with no way from here, goes each way in turn as before, and a turntable never sets a piece off the line, holds
it stuck or has an Alarm. Hall Bay has a line: a Pad Tile, two tiles, a turntable, then one tile north into the big pad and one
tile east into a one-tile pad (`logi spawn 3` sends three Gear Sets along it; `logi dest Pad Tile@<tile>` gives every rider that
pad as its destination). **Turntable fields** (2026-11-26, Zero Day Works II's narrow lines): Turntable Tiles butted side by side, level, are a
field. A run that ends in a tile of a field with no way on from it is carried across, along the field's rows and columns, to the nearest tile
of the same field that a run or a link starts from: one conveyor from tile to tile through each turn, laid by the server as a run's is
(`RollerRuns.SyncCrossings`, `IsCrossing`; out of the first tile's face it leaves by, into the last tile's face it comes in by) and matched
again after each rebuild; the log says "a turntable field carries pieces from tile A to tile B". Before, a piece waited for ever on the
first tile. A crossing whose exit tile hands on only to a short run (under 4 cells) into a bed's Bed in ends in that bed instead, from
the exit tile's middle, so a piece leaves the field sideways straight onto the Panel Former beside it. **Side beds:** a run with nothing
butted on its out end and a bed lying along its long side (two rows or more, its Bed in on that side, not the machine it comes from)
ends in that bed (`RollerRuns.SideBed`), at the bed's point along the run: the narrow lines' 2 m strip between a former's Out Tables and
its Laser Cutter hands each piece sideways onto the cutter. **Transfer tables (2026-11-27, Sean: "weird transfer table routing"):** a
crossing into a bed goes on from the tile it comes in on the way its in-run comes, to the field tile level with the bed's middle, then
straight across onto the bed (`RollerRuns.StraightIntoBed`), never turning through the field's tiles; on a run or a crossing a piece
keeps facing the way of its first segment and slides sideways at the turn (`ConstructConveyor.Pose`), as a transfer table's rollers carry
it; and a crossing is drawn as its tiles, never as a belt (`RouteRender`, as runs). Not yet: a run doesn't carry a person along.

**Hand orders** (phase 7, `ConstructLifterOrders.cs`, the panel `UI/UiLifter.cs`; notes `lifters-phase7-notes.md`). F on an arm, or
on a crane's cabinet from anywhere on the floor under its rails, opens its panel: its points in reach with what each pick point holds
(a rack's or pad's kinds, a machine's pieces at its out and in its tray), and its orders. Click a kind under a pick point, then a put
point, set a count (1 to 99) and press Order: "3 Extrusion plate ...: Piece Rack -> Lay-down Pad". A lifter carries its orders first,
in the order given, before any work of its own and whatever its Works setting (Off stops only its own work); at most 8 a lifter. A
hand order may go store to store or pad to pad, which the lifter's own rule never does, but a put point's own rule still holds (a full
pad, a press bay with a piece in it, a store that refuses the kind). An order whose piece isn't there yet, whose put point refuses it
now or whose point is out of reach waits, its row saying why, and the lifter works on meanwhile. The server decides
(`CActKind.Lifter`, a finger on a console's rule); the orders ride the lift word (protocol 312) and the `LIFT` block's second half,
points on the lifter's own body saved as body 0. Window tool: `lifter panel [arm|crane]`, `lifter order FROM TO N KIND`, `lifter orders`.

**The Lifter Cab** (phase 8, `ConstructLifterCab.cs`; part from `LifterParts.cs`, beside the Loader Arms in the inventory) is a seat, 0.75 by
1.5 by 1 m, that steers the nearest Loader Arm or Bridge Crane on its own construct (one cab a lifter; no link). Sit in it (F): the
lifter finishes the move it is in, then answers only the cab. W, A, S and D move the hook across in the view's frame, Space and Ctrl
raise and lower it, at the lifter's speeds (a crane's travel and hoist), kept in its reach and never under the ground. **F** takes
what is under the hook (within 1.5 m across): a loose single part within its payload and size ("too heavy: 603 kg, it carries
500 kg", "only a single piece"), else a rack's, pad's or press's piece; **F** again puts it into a point there that takes it, else
sets it down loose where it hangs. **E** gets out; a piece left in the hand goes on by the lifter's own rule. While seated the look
line says what it did, its reach is drawn and the hook's shadow falls on what is under it. The hand's moves are lift words at 10 Hz
while it moves; a client eases between them. Window tool: `lifter cab [arm|crane]`, `lifter sit`, `lifter cabstate [bait NAME]`.
A **cargo container** (a part with `"container": true`, the Cargo Container 20 ft) is carried whole: F takes the body itself onto the
hook, frozen, with what it holds, and F lets it fall free (`CabTakeBody`, `CabLetGo`; the Dray's hold, hauler.md).

**Hand-offs to a station** (Sean, 2026-11-22: a part made in the Zero Day works' bay 3 had no way to the yard station 70 m south;
`ConstructLifterHandOff.cs`). A lifter carries a piece that a building station still lacks one hop nearer to it, through runs and
other lifters, to a pick pad the station's arm (or its own crane) fits from. A Roller Tile run whose own first tile has nothing butted
on its in end is a put point (`LiftPointKind.RunStart`, `RollerRuns.StartRunAt`): a lifter sets a piece on its first tile and it rides
the run. About once a second the server works out the **leads**: every pick pad that serves a building station (no hops), then the free
start of each run whose end a lifter reaching a lead picks from (one hop more, at most 4). An idle lifter with a piece in reach (a
machine's out or tray, a rack, a pad, a run's end) that some station lacks (needed, less fitted, in its hold, on its pick pads, riding
to its pad or in a hand bound there) puts it on the lead with the fewest hops in its reach, after any want and before storage. A piece
set on a leading run rides with the pad as its destination (on the same body) and the station's order of its kind as its tag, so the
lifter at the run's end takes it to the pad, or on to the next lead. A pick pad takes a part of any size this way (not only those too
big for the hold), and a part landing on it counts for the station's order as a large part always has. A piece already on a station's
pick pad is never handed on, a damaged or painted piece is never put on a run, and a lifter set to Station only or Off hands nothing
on. A lifter has up to 32 points now (16 before). `--handoff-check [BLUEPRINT] [--seconds S] [--points]` tries it headless: a small
station builds Storage Corner from a stock pad 40 m away, through an arm, a run, an arm, a run and the station's arm (it prints the leads' cost too). A run's start is not a hand order's put point (only hand-offs use it). Not yet: a
station's own conveyor fetch from a store doesn't cross lifters (the store's pieces go by hand-off instead), and the logistics map
has no edge for a run's start or end (a Router doesn't route by them).

**A refused put isn't tried again at once** (Sean, 2026-11-23: a Zero Day works Hall Crane carried a piece back and forth for good).
A pad or rack is a taker only while it has room for the piece (`RackCheck`), not only while it wants one. When a put point still
refuses the piece at the end of the carry, the lifter remembers that point and the one before it (`CLift.Refused`, `Refused2`) and
passes them over for 30 s (`ConstructLifters.RefuseHold`) in every choice of where a piece goes (a want, a rider's destination, a
hand-off, storage): the piece goes to another taker or waits in the hand, stuck, and a put that goes in clears the memory. A lifter
never hands a piece onto a run whose end it picks from itself (`PicksEndOf`): it would only come back to its own hand.
`--handoff-check --pad-full` fills the pick pad and a second one beside the last arm with parts the build doesn't use and counts
the carries (85 in 2 minutes before, 6 now).

**Players in the way**: a piece pushes a player aside by at most 0.75 m; a bigger one waits for them (Alarm after 10 s), and so does
any piece that reaches a player standing on a construct (a floor slab, a pad, a deck: they ride its frame, so nothing moves them).
**Store parts on a pad**: a Lay-down Pad takes a store part (a Collar Hopper, an Ammo Container) as a station's hold does: by conveyor,
arm or fetch as a new, empty one, and set down loose only when it holds nothing ("holds something: empty it first"). The old Drill Module
is 2.2 m tall: a Large pad, not a Medium one.
**Welded groups on a pad** (Sean, 2026-11-21, in place of Cargo Volumes; `PackedGroups.cs`): a welded group set down at rest on a
Lay-down Pad or a Pad Tile pad goes in as one kind, `Packed (#hash)`, and packs as any piece does. Its design is a baked part's
(`BakedParts.cs`: one line a part, its place, turn, paint and finish; the same store, wire message and save section), written in the
pad's frame with the group's longest side along the pad, so the same group set down either way round is one kind and stacks. Any part
may be in it, but each as new (whole, empty, settings at their defaults; paint and finish are kept), and the group rigid: no joint,
every part at a grid turn, no wires, no seat. Whatever takes it out (a crane, an arm, a hand, a spill) makes a body of the one packed
part, which the server turns back into the group at its next lifters' look (each second), welded again where its sockets meet; a body
someone holds waits until they let go. A packed part is physics-only (never in the hands) and only drawn while stored: a group over
256 boxes loses its detail boxes there first. A Lifter Cab carries a welded group whole on its hook, as it does a container (F over
it; its size and mass as packed), so a Hall Crane can set one on a pad. `--pack-check` tries it headless: two groups built in
different orders and turns go in as one kind, a damaged one is refused, one taken out is its group again. Arms and cranes
carry a group by a hand order as any piece (`--pack-check --arm`: a Kit Plasma Arm moves one pad to pad in 19 s). **A stock target
naming a packed kind** (storage review brief H, 2026-12-05; `StockTargetsPacked.cs`): a pad set to "Keep what it holds" that holds a
group keeps its packed kind like any piece, but no machine makes one, so at its low mark it (1) gives a lifter that reaches it and another
store holding the kind a hand order for the rest (shown on its panel, saved, cancellable; a store keeping the kind gives only what it
holds past its own keep), else (2) has an idle Building Station on its body or within 60 m start the blueprint the kind was last built
from (`ConstructWorld.PackedMakers`, noted when a station's build is packed onto a pad; not saved, known again at the next pack), one at a
time. What lifters carry in and stations build counts as coming; a packed target looks again at most every 5 s once it asked.
`--pack-check --arm --keep` tries both.

### Arm kit (2026-11-24, part 1)

A modular loader arm built from pieces (Sean's design page "Design modular loader arms"). Code: `Source/Constructs/ArmKit.cs` (the spec), `Source/Render/ArmKitRender.cs` (the posed chain), the generator `Source/PartKit/Generators/ArmKitParts.cs` (`--gen-parts arm_kit`) and the Arm die in `PressParts.cs`.

- **Arm Core**: a 2 m block (lifter `"kit": true`) with its screen on +x, the slewing bearing on top. Its "chain" socket takes the chain: shoulder **Arm Joint**, upper **Arm Boom**, elbow Joint, fore Boom, **Arm Wrist**, **Pad Clamp**, each on the one before's "tip" by its own "base". **Arm Counterweights** chain from its "weight" socket (-x) through their "back"; **Arm Drive Packs** bolt on its and its **Arm Pedestals'** +z and -z sides; Pedestals stack under it (at most 4 Pedestals, 4 Counterweights, 8 Packs, reach 32 m).
- Every piece but the Core and the Pedestal is pressed to order on the **Arm die** (like bodies of the catalogue pieces: `Pressed Part (arm.boom hollow 40x40x400 steel)`), so its size is the order's. Its numbers come from its size: a joint's moment 1443 a^3 kN m, a boom's from its tube section at 160 MPa, a counterweight by its volume of steel on a 3.25 m lever, a Pack 3 kW a metre of height, the Core 2 kW and a 1,500 kN m bearing, a Pad Clamp's own limit by its width. (The design page's route was Extruder, Cutter and End die; one press die per piece keeps orders to one machine.)
- **Load chart**: P(r) = min((T_sh - M_arm)/(g r), (T_el - M_fore)/(g (r - x_el)), (T_bear - M_arm)/(g r), P_head) at four radii; the payload is the chart at full reach, and the look line names the piece that sets it. **Speed**: v = v_cap min(1, kW / (0.8 kW/t (m_arm + m_load))), v_cap = 10 / (1 + joint side).
- **Mast and fold-out**: the chain stands straight up on the Core as it is built (plain parts). Once it is a whole arm its chain pieces are drawn posed by LifterRender (no collider, left out of the merged batch) and, with power, it folds out over 6 s (`LiftWhy.Folding`) before it works; an idle arm without power folds back. Both peers step the fold (`CLift.Fold`, never sent). A chain that isn't whole says what to fit next (`LiftWhy.ArmChain`, its look line).
- **Presets**: blueprints Bench Arm, Line Arm, Heavy Arm and Yard Arm. `--arm-kit [NAME,...]` builds them headless and prints each Core's chain, chart, speed and power.
- To come: heads and the Head Stand (part 2), the Knuckle and Rail Carriage (part 3), then every fixed arm replaced (part 4).

## Bake Oven and baked parts (2026-11-21)

The Bake Oven (`ConstructBakeOven.cs`, design page drawing 19) is a roller hearth tunnel (Sean, 2026-11-24: the Bake Oven Lab's
tunnel with swing doors): a Recuperator Core (the Oven Core's part, still named "Bake Oven") and the Oven Bed Blocks welded beside it.
Masts are gone. A welded group rolled or set on the hearth bakes into one part, or a baked part un-bakes back into its subparts (the
Core's Mode setting: Bake or Un-bake). The code is `BakedParts.cs`; the looks are `BakeOvenRender.cs`.

- **The tunnel.** Its Roller Tile runs lay it (Sean, 2026-11-28: a Core may stand anywhere round its bed, so a layout puts it where
  nothing else needs the floor): a run whose line meets one end of the bed heading along it makes that end the way in, else a run that
  leaves one end makes that end the way out (`ConstructRollOut.OvenWays`, at the rebuild, into `CMachineAsm.OvenWay`; the first run in
  link order wins, runs along the way the Core's place would give first: a run onto the bed's side turns the tunnel only when no run meets an end that way). An oven with no run in or out falls back to its Core's place: the tunnel runs along the bed's edge the Core stands
  beside, its in end the end nearer the Core. `--station-check` prints each oven's way ("tunnel laid by its runs", its way out). `ConstructBakeOven.Bed`
  gives its frame (`ToCore`: x across, z along from the in end, y up from the foot; a turn about y, never a mirror): 0.4 m walls on the
  bed's outer cells, a swing door zone 0.45 m deep at each end, the hearth's roll line at 1.0 m (`rollTop`, an Out Table's work height:
  the Bed Block is solid to it, so a kit rests on the rollers) and a clear height from the Core's Tunnel height setting (1.5 to 12 m,
  default 3). A group must lie wholly in the clear box (`Overhang`) and under the roof (`TooTall`). Looks: hearth rollers, ribbon windows
  on both walls, radiant tubes, burner boxes and flues, a fill glow in the chamber while it heats (no lamps), two swing leaves at each
  end that open outward, and the Core's drums, blower and a duct to the tunnel wall.
- **The cycle.** With power and the group settled in the tunnel, the doors swing shut (3 s, `doorSeconds`), it heats (2 s a subpart
  times 12 over the bed's blocks, at least 0.5 s a subpart), cools 3 s and the doors swing open. The bake or un-bake happens at the end
  of the heat. A person in a door's swing is hit, one in the tunnel while it heats or cools is burned. Phase and stall bytes are the old
  ones (Drop is doors shutting, Lift doors opening), so saves and the wire are unchanged.
- **Roll-out.** A Roller Tile run butted on the tunnel's out end (its line over the bed past the tunnel's middle: `OutRunOf`) is the
  oven's way out: when the doors are open the baked body is lifted onto the run's line if it lies lower, rolls along the run and is let
  go at its end, or short of the first part of the site in its way (a pad's masts; a pad whose deck is under it is rolled over), once per
  body (`ConstructWorld.OvenRolled`). Lifters leave a body in the tunnel alone while the oven has a way out (`ConstructBakeOven.Keeps`);
  with none, a crane or an arm lifts it off as before. The screen reads "Done: roll it out".
- **What bakes.** Plain structure only: frames, panels and foundations, part files and run-time parts alike (formed skins, pressed slabs,
  extrusions, hull sections, other baked parts), on the body or on freeform welds at a grid turn. Module Socket plates are never baked:
  they stay real parts beside the baked one. A part that works, moves or holds, a joint, a weld at an angle, or more than 256 boxes in all
  is refused before the doors shut ("Can't bake that"; the oven verb and the log say which part). Un-bake takes a body of one baked part
  and its plates ("Not a baked part" otherwise).
- **The part.** `Baked (#hash)`: every subpart's boxes turned and moved to its place, with its paint and finish drawn in (a shaped box
  keeps its subpart's turn in `CPartBox.Turn`), so armour stays where the slabs were; the subparts' sockets less the pairs that met inside
  the group; their mass, health and lamps summed. It recycles by its mass, so it costs what its subparts cost. Its health is the group's
  share of the total; un-baking shares the damage out the same way.
- **The design store.** The hash names a design: one text line a subpart (its name or key, its place in cm from the baked part's origin,
  its turn, paint and finish), sorted, so a group bakes to the same hash anywhere. Every peer keeps designs by hash; a world keeps the
  ones its ovens made (`ConstructWorld.Baked`), saves them in a `BAKE` section ahead of the part names, and sends them to a joiner before any
  body and to everyone as each is made (`CBodyKind.Baked`, protocol 422). A design off the wire or a save is checked against its hash. A
  player blueprint that holds a baked part only builds in a world that knows its design.
- **Trying it.** `--bake-check ["PART;PART..."]` bakes a row of parts headless at mixed turns and checks the round trip: sums, every mesh
  where its subpart drew it, the design through the wire and a save, un-baking back to the same parts and a second bake to the same hash.
  In a window run, the `oven` verb prints each oven and every baked part; `oven put A+B+C` sets a new group of those parts on the bed and
  `oven mode bake|unbake` turns the setting.
- **Not yet.** The no-collide socket hole on a baked part (hull-dress.md) and a Piece out conveyor. Baking by order: [Bake kits](#bake-kits).

### Arm kit heads and the Head Stand (2026-11-24, part 2)

Five more heads go on a Wrist's tip by their "base" socket, each pressed to size on the Arm die (`arm.spreader`, `arm.vacuum`, `arm.magnet`, `arm.fork`, `arm.fitter`). A head's width (its x size) gives the Pad Clamp's rating (`ArmKit.HeadRating`) times its kind's factor, and its kind says what it takes by shape (`ArmKit.Fits`, sides a >= b >= c, w the width):

| Head | Factor | Takes |
| --- | --- | --- |
| Pad Clamp | 1 | b <= 1.5 w |
| Spreader | 1.2 | a >= 2 m and b <= 3 w |
| Vacuum Head | 0.4 | c <= a / 10 and b <= 6 w |
| Magnet Head | 0.8 | steel or iron, b <= 3 w |
| Fork | 1.5 | a <= 3 w |
| Fitter Head | 1 | as a clamp; an arm built with one fits modules as a Module Fitter |

A **Head Stand** (catalogue part, one Assembling row) holds three spares on its `slot0..2` sockets; it stands on the floor or bolts on a Core's or Pedestal's side by its `mount` socket. Every spare on a stand of the same body whose slot is in the arm's reach joins its heads (`ArmSpec.Heads`: its own first, then the spares, at most 8). The Core's **Head** setting (`CfgKey.ArmHead`, which took the retired `Stations` byte) is a choice: Own, or a head kind (`ArmKit.HeadKinds`; its own head if it is that kind, else the first spare of it, else its own). It saves the kind, never a place in the list, so adding or taking away a stand can't change the head an arm wears after a reload; the chart and payload are the chain's held to that head's rating (`ArmKit.Mount`). A carry asks `Carries` whether any head takes the piece; at its start (`Approach`) the arm keeps the mounted head if it fits, else puts on the strongest that does (`SwapFor`): the setting changes, the body goes to clients, and the move waits `SwapTicks` (2.5 s) while the hand goes to the stand and back. Clients draw the swap from the setting changing (`LifterRender.HeadSwap`): the hand goes to the slot, the heads change places at half way, and the spares are drawn on their slots by `ArmKitRender`. The **Line Arm Heads** preset is a Line Arm with a stand of a Spreader, a Vacuum Head and a Fork.

Not yet: a spare on a stand has no collider while it belongs to an arm (as the chain); two spares of one kind are told apart by their order on the body; and a swap between two spares shows the arm's own head on the first spare's slot until it ends.

### Arm kit Knuckle and Rail Carriage (2026-11-24, part 3)

An **Arm Knuckle** (pressed on the Arm die, `arm.knuckle`) goes on the forearm's tip, then a drop Boom, then the Wrist. The forearm runs to the knuckle's middle and the drop hangs plumb from there whatever the arm does (`ArmSpec.Drop`, at most `ArmKit.MaxDrop`), so the hand reaches down into a bay over a wall without losing reach: the two-link solve ends the drop over the hand (`ArmIk.Solve` adds `LifterDef.Drop` to the wrist's lift), `InReach` measures the wrist that much higher, and the arm's `Down` grows by it. The knuckle and drop are hand weight on the chart, and the elbow's limit is held to a tenth of the knuckle's moment over the drop. Drawn up the mast as it stands, plumb once it folds out (`ArmKitRender`).

A **Rail Carriage** (catalogue part, one Assembling row) goes under the Core or its lowest Pedestal, on a Small crane rail (Crane Rail Small 1 m sections end to end) lying along the Core's z. Its run is the rail under its middle (`ArmKit.Carry`, the cranes' `Run`), less half its length at each end (`SlideLo`, `SlideHi`). The arm's shoulder runs along its z with the hand, the same on every peer from the hand alone (`ConstructLifters.Slide`: level with the hand, held to the rail, stepped back when that would put the hand inside its nearest reach), so nothing is sent. Reach checks measure from there; the distance cuts that skip far machines add `LifterDef.Travel`. The Core, its Pedestals, the carriage, its Counterweights and Drive Packs are drawn where it runs (`ArmSpec.Carried`, its wheels roll), left out of the body's batches (`ArmKit.Drawn`). Their collider leaves run with it (`ArmKit.Track` on each peer, from the hand: the server's lifter step and a client's drawing; `Construct.ArmSlideLeaves` moves them by `ConstructCollider.MovePart` once it has gone 2 cm, and a collider rebuild puts them home), and the Core's screen is drawn where it is (`ArmKit.Shift`). The parts themselves keep their places, so saves, links and the part tree stay as built; `--arm-kit` runs a carriage 3 m and back and reads its Core's leaves. The presets **Knuckle Arm** and **Rail Arm** (a Line Arm on 24 m of rail) show both.

Not yet: building onto a riding part while it is away uses its built place (the part tree); an idle arm comes back to its rest point, which is where it was built.

### Arm kit: the fixed arms (2026-11-24, part 4, first step)

Each fixed arm has a kit preset built to at least its reach and its load at full reach (`ArmKitMigrate.Map`; numbers from `--arm-kit`): Kit Loader Arm (4.0 m, 603 kg), Kit Workshop Arm (5.1 m, 1.6 t), Kit Industrial Arm (6.1 m, 2.1 t), Kit Military Arm (8.2 m, 6.9 t), Kit Plasma Arm (10.2 m, 14.1 t), Kit Long Arm (14.4 m, 13.8 t, 1 pedestal), Kit Heavy Arm (14.2 m, 16.4 t, 1 pedestal), Kit Shipyard Arm (18.4 m, 25.7 t, 2 pedestals) and Kit Module Fitter (8.6 m, 20.8 t, a Fitter Head). `--arm-swap-check [BLUEPRINT,...]` (to callofslop.log) says, for each fixed arm in a blueprint, whether its preset fits where it stands: its Core's bottom on the arm's, centred and turned as it is, every part but the chain, and the mast as it stands unpowered, against every part rising over its floor. On 2026-11-24 16 of the 24 placed arms fit; 8 don't (two Long arms' Drive Packs meet a Building Station, one's Counterweights a Mast Block, five Shipyard arms' Counterweights meet Mast Blocks and two of their masts the yard's crane rails and roof, the Production Showcase's Core a Long Piece Rack). Those 8 stay fixed arms, as does the Heavy arm at (63, -118) by line D, whose kit mast would stand in the Ore Bunker's chute to the Assembler; the other 15 are kit presets now (`ZeroDayWorks.Arm`: the preset's Core on the whole metre of floor nearest the fixed arm's shoulder; the Submodule Yard's on the foundation's top23, 0.18 m off). Moving saves and deleting the fixed arms wait on Sean's call on the 9 (factory layout is his); the fixed parts keep loading till then.

**Big pieces (Sean, 2026-11-24: "allow the arms to take bigger pieces ... not a constant bellyache"):** a kit arm takes a piece whose middle side is up to 0.55 of its reach (to 12 m) and whose longest is up to 1.35 times its reach (to 32 m) (`ArmKit.PieceAcross`, `PieceLong`). `ArmKit.HeadFor` first picks a head whose own grip suits the piece (the swap goes to it), and failing that any head that holds the mass, the piece within those sizes. So every preset carries every part of the Zero Day Frigate its fixed arm did (`--arm-swap-carry [BLUEPRINT]`: the parts a fixed arm carries and its preset doesn't), and the yard's swapped Shipyard arms fit as many of the frigate's steps as the fixed ones or more (`--station-check "Zero Day Works" --build "Zero Day Frigate" --reach`).

### Roll-out and roll-in (2026-11-23)

Sean: "The oven should allow parts coming in to be rolled directly into it. Also, the construction station should be able to roll out,
so it can push pieces it's finished constructing out into the conveying system." Code: `ConstructRollOut.cs`. Nothing new on the wire.

- **A station's way out.** A Roller Tile run whose first tile is butted on a Building Station's bay (its line, run back 0.3 m past the
  first tile, is over the bay's floor, and its last tile is outside the bay) is the bay's way out (`ConstructRollOut.RunOut`). When a
  build is done (`Finish`) the station rolls it out at once: the body, held frozen (`HeldBy` the station's construct), lines up on the
  run, rides along it at `ConstructConveyor.Speed` with its underside 2 cm over the run's line, and stops with its front at the run's
  last tile, where it is let go (a blueprint's frozen base stays frozen). A body already at the run's end doesn't move. Repeat starts the
  next build once the bay is clear, as before. Sub-jobs (their main station takes them) and Dress jobs never roll; a station tries once
  a build (`StationJob.RolledBody`), so a body that can't roll stays for a crane or its driver.
- **An oven's way in.** A run whose line, run on 0.3 m past its last tile, meets a Bake Oven's bed is taken by that oven
  (`ConstructRollOut.OvenOf`). A body rolling along it waits at the run's end until the bed is empty with its doors open and no other kit is
  bound there, then goes on onto the bed's middle as a crane sets a kit (`ConstructBakeOven.Landing`, a quarter turn if that is what
  fits the clear cells; a kit too tall standing is laid on its side, as the Zero Day Stern's 9.3 m ring lies 4.5 m in a 6 m tunnel), turning as it goes, and is let go; the oven bakes it. A kit for an oven's order whose station's way out leads to
  that oven rolls (the oven's `Kits` leaves it to the station rather than calling a lifter), and the oven counts it as on its way
  (`OvenKits`) from the start of the roll. A piece riding a run the oven takes, waiting at its end while the bed is empty, comes off as
  a loose body and rolls onto the bed the same way (`RiderOnto`), so a baked part can be sent in to be un-baked.
- **The roll** is a carry, as a lifter's (`ConstructLifterBodies.cs`): the server poses the body every tick in the run's construct's
  frame (a moving ship keeps it), clients see its poses; `CarryingBody` names a rolling body's carrier "Roller Tile run". A save mid-roll
  keeps the body where its roll ends (the run's end, or the bed), let go (`ConstructRollOut.SavedPose`); the roll isn't saved, so a
  kit saved on its way to an oven loads at the run's end, out of the bay, and the oven's order starts another kit (as a load mid-carry
  does). A body that doesn't fit the bed is let go at the run's end and the oven's claim goes.
- **Trying it.** `--station-check SITE ... --roll-tiles "X,Z;..."` welds Roller Tiles on the site before the run (turned and raised as
  its runs south are) and names each way out it finds. On the works (2026-11-23): `--station-check "Zero Day Works" --oven-order
  "Zero Day Upper Deck Aft" --oven-at 39,-160 --kit-loose --roll-tiles "31,-151"` (one tile in the row between line C's station bay and
  its oven's bed, beside the oven's Core): the kit rolled out of the bay (7.4 s), onto the bed and baked at 40.5 s, no crane. The works
  doesn't lay that tile: line C's oven Core stands in that row, so the kit passes through it (a layout matter for the works' threads).
- **Not yet.** A body going on through a Turntable Tile to another run; the rollers turning under a rolling body (they turn for riders
  only); a lifter putting a body on a run. The oven's roll-out is in [Bake Oven and baked parts](#bake-oven-and-baked-parts-2026-11-21).
- **The works (2026-11-24).** Each of the Zero Day works' four ovens (lines A to D) has an in run from its station's bay and an out run
  from the tunnel's far end. Tried headless: lines A and B (`--oven-at 7,-147` / `21,-147`, a Lower Aft Wall) and C (`39,-160`, the
  Upper Deck Aft) roll in, bake and roll out onto their store pads (`--after 40` keeps the run going after the part is made).

### Bake kits (2026-11-23)

Sean: "Large deck parts should be made through the extrusion chain in the factory, put together, and then baked in the oven, not made
in an assembler." The parts listed in `Constructs/BakeKits.json` (the four Zero Day decks) and in `Constructs/BakeKits/` (the Zero Day's keel bands) are
made that way. Code: `BakeKits.cs` (the kits and their match), `ConstructBakeOvenOrders.cs` (the oven's orders).

- **The kit.** One extrusion for each solid, drawn box of the part (detail boxes, seams and markings, come with the bake): its longest
  side the length (5 cm steps), the thinner of the others the height (a Sheet under 10 cm), painted and finished as the box, at the box's
  place and grid turn. The sections are cored (hollow box or wall profile) to weigh about what the part does, so a hall crane's 20 t takes
  a kit (a solid 25 cm deck is three times the part's mass); the baked part has the catalogue part's mass. The kit's blueprint,
  `{part} kit`, is made at run time (the first piece the root, the rest welded freeform at their places), found by name as a shipped
  one is (`ConstructStation.Find`, `Start`).
- **The match.** `BakedParts.Bake` asks `BakeKits.Target` for the group's design hash first: every kit's design at each of the 24 turns
  is worked out once. A kit comes out as the part itself, its own name, sockets, mass and look, turned as the kit lay and where it lay,
  so a ship's blueprint, saves and fittings know it as before; anything else bakes to `Baked (#hash)` as ever. The design's origin is
  now the group's solid middle taken from its bounds to the half centimetre (whole numbers), so a kit welded freeform a hair off its grid
  hashes the same as the one worked out.
- **Orders.** A Bake Oven takes orders (`WorkOrders.TakesOrders`) for kit parts only, in Bake mode; an Assembler refuses them ("a Bake
  Oven's order"). For its head order, with its bed empty and no kit of it on the way, the oven starts the kit's blueprint at the idle,
  powered Building Station on its own construct whose bay is nearest its bed and big enough; the station orders the kit's extrusions as
  for any build. When the kit is done, a Loader Arm or crane reaching both the bay and the bed carries it onto the bed's middle (turned a
  quarter if that is what lies on the clear cells) and lets it go; the oven bakes it, its order counts one, and a lifter takes the part
  off the bed (the bed is the oven's Out point, as a block Assembler's is) to whoever wants it, or to storage. Once a second an oven, at
  its 10 Hz step; the kit on the hook is the world's (`OvenKits`), not saved (a load mid-carry leaves the kit in the bay, carried again).
  The oven's queue note says what it waits for (no free station, no lifter reaches both, the kit doesn't fit the bed).
- **Kits ahead (2026-11-27).** Sean: the hull lines waited for each piece to be baked before starting the next segment's pieces, while
  the rovers are rarely the limit. A station whose builds roll along a run onto an oven's bed (Zero Day Works II) works ahead: once every
  piece of the kit it builds is fitted, held or asked, it orders the pieces of the kit its oven bakes next (`ConstructBakeOven.NextKitFor`:
  the queue's unit after every kit under way, on the bed, rolling to it and at its stations), and those orders outlive the kit's end; the
  pieces queue on its pick pads as early pieces do (half the pad's floor). The oven starts that next kit at the station as soon as its bay
  is clear, while it bakes (a kit rolling to a bed, or lying on one, no longer holds the bay: `ConstructStation.BayClearOf`). A
  crane-fed station still takes one kit at a time. Code: `ConstructStationAhead.cs`. Headless Works II, 900 s: 16 hull pieces baked
  before, 29 after. Sean then saw a line's Extruder still wait on its oven: the station orders the pieces of the next three kits
  (`ConstructStation.AheadKits`), nearest first; 900 s: 34 baked, each big line's Extruder idle about 70 s instead of about 200.
- **Trying it.** `--bake-kit [NAME;NAME...|all]` builds each kit from its blueprint and bakes it, then lays it at five other turns: it
  must come out as the part, at the turn, where the kit lay. `--station-check "Zero Day Works" --oven-order PART [--oven-at X,Z]
  [--kit-loose] [--kit-carry]` queues an order on a site's oven and runs it: `--kit-loose` sets the kit's pieces down in the station's
  bay one by one (as a player drops them) instead of ordering them, `--kit-carry` sets the done kit on the bed (for a site whose cranes
  don't reach both). On the works (2026-11-23) line C's oven took the order, its station built the Upper Deck Aft kit and the kit baked
  into the deck in 11 s with both; without `--kit-carry` it waits: no crane reaches line C's station and oven both (the bay 2 crane's
  rails end at z -137), and the yard's station doesn't reach the oven by its network. Those are the works layout's to give.
- **Listed kits (the keel).** Sean, 2026-11-23: the Keel too is extruded and baked, its curved plates bent on the Panel Former (his card
  answer). A generator may list a kit piece by piece in `Constructs/BakeKits/*.json` (format `call-of-slop-bake-kit-list/1`: each kit a
  `part` and its `pieces`, each a `part` name, `at` in the part's frame to the centimetre, optional `rot`, `paint`, `finish`); a piece
  may be any part found by name, such as a run-time plain Hull Section. The frigate generator notes every skin plate it draws (facet,
  side and band) and writes each Keel band's kit: one plain Hull Section a side and band, its profile the station's half profile closed
  on the centreline (facet 1 the keel flat's half, 2 to 5 the sides, 6 the spine's half), placed at the band's station. Two parts whose
  kits are alike bake into the one the oven's head order names (`BakeKits.Target`'s `want`). `--bake-kit` checks a listed kit's part
  origin against the kit frame's (its skins aren't the part box for box).
- **On the works.** Line C's console wires the station's orders to its Panel Former as well as its Sheet Extruder, so the station's skin
  orders go to the former. A formed skin meant for a station rides past the Laser Cutter as a deck's plate rides past the former: it
  rolls on across the cutter's bed to its pick run's end, where the bay crane lifts it (2026-11-23, rolling through; before, it
  waited at the cutter bed's edge: `ConstructConveyor.PastBed`; `RollerRuns.BedRunAt` also takes a
  run onto a Lay-down Pad, where a skin too long for the pad or not its way waits at the pad's edge). A piece with no order's address
  that no order of the cutter (or the Panel Former) takes rolls on across its bed the same way, onto its out run or its Out Table's pick
  pad (Sean, 2026-11-26: a whole piece needing no cut sat on the cutter's bed for good; `ConstructConveyor.Deliver`'s `idle`; a former
  sheared such a piece into its offcut bin before, and still does where nothing leads on). Line C's store,
  the kit station's and the yard station's pick pad, is 18 x 12 m turned East (its hold 17.7 m long across the bay, a deck 17.25 m) with
  two masts a corner (its stack 4 m: a lower deck is 3.25 m tall); a pad takes a part only along its own z. A 9000 s
  `--station-check "Zero Day Works" --build "Zero Day Frigate"` run (2026-11-23): the Keel bands and the decks made and baked on line C
  and fitted hands-free, 15 of the frigate's 341 parts in.
- **Dressed hull pieces.** Sean, 2026-11-23 ("go forward with the hull piece route"): every other frigate hull piece (the fore and aft
  walls, spine and stern) is a listed kit too, its formed skins plus their Hull Dress. A listed piece with `dress` ("STYLE SALT EXTRAS",
  the frigate's `it` and a salt from its band) is expanded at load through `HullLoft.DressBlueprint` into the skin and its dress
  subparts, each at the skin's place and turn; the station lays the dress from linked steel. A kit over `ConstructParts.MaxBoxes`
  dressed falls back to its plain skins (logged: the Stern), and one over it plain is not listed (the Bow stays assembled). The
  generator keeps the Keel plain. A lifter judges its reach to a station step from the step's middle (`StationJob.LiftPlan.Centre`), as
  `WristLift` is measured over the middle: a hull skin's origin is on the hull's axis, metres under its plate, and the crane refused a
  10 m wall skin as "below its hook" while it sat on the pick pad. `--oven-order "Zero Day Upper Fore Hull Port 3"`: formed, fitted,
  dressed and baked in 324 s. The generator splits a skin whose girth (its blank's length) passes line C's one 8 m Run-out Table
  (`TorpedoFrigateParts.MaxSkinGirth`): the Stern's half profiles (18.8 m) became three skins a side and band, 12 in all, baked in
  2433 s. A kit too tall or long for its station's bay is laid at the lowest of the 24 turns that fits (`ConstructStation.LayTurn`;
  kits bake at any turn), and line C's store has four masts a corner (an 8 m stack: the Stern's side skins stand 6.4 m). The listed
  kits are dressed at a Sandbox match's start (`BakeKits.Warm`, about 200 ms), not on the tick of the first bake or order, and a listed
  kit that can't be made leaves its part to the Assembler (`BakeKits.Has`).
- **Rolled to the oven (line C).** Since roll-out and roll-in (below) line C's oven Core stands east of its bed's first row (it stood in
  the row between the station's bay and the bed), and one Roller Tile in that row, under the bay's and the bed's middle, is the bay's way
  out and the oven's way in: a finished kit rolls onto the bed with no crane. On the works an Upper Deck Aft baked in 314 s, the Upper
  Fore Hull Port 3 in 174 s (324 s craned) and the Keel in 232 s (547 s).
- **Interior walls on lines A and B.** Sean, 2026-11-23: the frigate's 31 interior walls ("Zero Day Lower/Upper Fore/Aft Wall N") are
  made on lines A and B, not the Assembler: they are box kits in BakeKits.json (a one-plate wall is split into two lengths, since a bake
  needs two pieces or more). Each of the two lines is laid as line C: its oven Core beside its bed's first row and a Roller Tile from the
  station's bay onto the bed, a Line Console wiring the station to its Sheet Extruder and Panel Former, and the Laser Cutter's out run
  going on one row onto a raised pad of Pad Tiles butted on the bay's north end (the station's pick pad: pieces roll Extruder, former,
  cutter, pad when no stage takes them). A wall plate longer than a former's out run (14.1 m against 6 m) waits at the former bed's
  edge on the Extruder's feed (`RollerRuns.DieFeed`), and the bay crane lifts it straight to its station step (a piece tagged for a
  station's order goes direct to that station only, its store or one of its own pick pads: `ConstructLifters.DirectIf`'s `dest`).
  Which oven: BakeKits.json `"bigBed"` keeps the decks, keel and hull pieces on a bed of 80 cells or more (line C's 7 x 13; A and B
  are 5 x 9); an oven builds its kit at the station whose roll-out run leads to its bed, never at one rolling to another oven, else the
  nearest (`Kits`, `OrderRefusal`); a station's ask goes to the ovens alike with the shortest queue, the smaller bed on a tie
  (`ConstructCrafting.LeastOven`, as chains rank them). On the works: Lower Aft Wall 1 baked on line A in 234 s, Upper Fore Wall 11
  and Lower Fore Wall 3 on line B in 136 and 221 s, the Upper Deck Aft still on line C in 317 s (refused at A's oven); the yard's
  frigate order puts 16 walls on A's oven and 15 on B's.

- **The rest of the hull (2026-11-26).** Sean: "hulls should almost always be made exclusively on extrusion lines". The hull pieces that
  had no listed kit (the Bow, whose dressed skins pass one part's boxes, the Drive Collar, Spine 5, both Torpedo Bays and both upper
  Ceilings) are box kits in BakeKits.json, the big ones on a `bigBed`; `--bake-kit` passes on each. A refusal that names a catalogue
  part's maker says which (`WorkOrders.CatalogueMaker`: a Bake Oven, a Press or an Assembler), not "an Assembler's order" for all.
- **On Zero Day Works II.** Each line's station takes the console of the first line that ends at its bay (nearest its Laser Cutter),
  wired to every Extruder and Panel Former of the lines that end there (a former takes one input: only this console runs it); the main
  station takes the press line's console, wired to every Bake Oven, Press and Assembler. Each oven's Core stands by its bed's up-flow
  row, the tunnel's in end (Sean's card, 2026-11-26: the layout drew them at the out end; a small line's rover dock in the way slides
  2 m along its bay). `--station-check` starts every stopped Line Console and prints each station's roll-out (into which oven's bed,
  or why none). The frigate's bill there: every deck, wall, keel and hull piece an oven's order.
- **Works II pick pads and presses (2026-11-26).** The big square stations' roller lay-bys are laid as Pad Tiles in the same cells
  (Sean's card: "Swap them to Pad Tiles"), turned so a pad's z runs along the bay's side. A bed machine with no out conveyor hands to
  the pick pad its Out Table butts (`ConstructConveyor.OutPad`): a Laser Cutter's cut part, and a piece rolling through its bed for a
  station's order. An Extruder refuses an order longer than its conveyor out (the piece rides it whole and would wait as "conveyor
  full"), and an oven's kit check asks only the machines its station's own Line Consoles run (`LineLacks`), so the small lines' ovens
  refuse the 14.1 m wall kits and the long lines take them (Lower Aft Wall 1 baked end to end in 274 s). Each press starts with a die
  (Housing, Bracket, Plate, Actuator; a blueprint can't shelve dies on a Die Rack), and the turntable each press line's run comes into
  hands on through one Roller Tile into the press bed beside it (Sean's card: "Lay a short roller run"). Open: a pressed part drops
  loose beside its press (no way on to the main station), the Actuator die's Motor Hinge needs Servo Motors no Assembler there makes,
  and the two unfed presses and the Housing die's big blanks (too big for a 6 m bed) wait for a layout change.
  `--station-check` tools: `--press-order PART --oven-at X,Z [--via-station]`, `--why "PART;..."`, `--near X0,Z0,X1,Z1`, `--nets`.
- **Works II deep deck pads (2026-11-26).** A Lower Deck's sheet (9.5 x 10.2 m, riding lengthwise) never fitted the big stations'
  4 m lay-by pads and sat on its cutter's bed. Sean chose "Move cutter lines 8 m out": the generator's `LinesOut` moves everything past
  each big station's lay-by, within its bay's width (cutter, former, Extruder, bin, console, their runs), 8 m away from the bay, and
  `DeepPads` fills the freed cells as more lay-by, so its pads are 12 m deep. The big line ovens (10 x 10 cells) clear 6 m
  (`BigOvenClear`): a deck's kit stands 3.2 m tall, past the default 3 m tunnel.
- **Works II press lines carry on to the main station (2026-11-26).** Sean: "Motors should be made in the presses if possible, 2
  items pressed together", and fix the rest. What now happens:
  - *Rolling through beds.* A low press bed and a block Assembler's bed pass a piece on when it isn't theirs
    (`ConstructConveyor.RollsThrough`), as a Panel Former's does. Each has implicit `Bed in`/`Bed out` ports (`ConstructPorts`), and the
    piece goes on unless a queued order or the current recipe uses it (`ConstructPress.Keeps`, `ConstructWorld.Keeps`). The logistics
    reach walk counts those beds as passing. So the inner press is fed through the outer one, and a pressed part rolls on through the
    Assembler and the row's tiles onto the station's pick pad.
  - *The generator's changes.* The row's tiles face the station (`_towardStation`) and the pad's tiles lie along the row (`_padAlong`).
    Each pad corner carries three Mast Blocks (6 m stack). A pad butting one of the station's own bay or dock blocks outside its bay
    rectangle is one of its pick pads (`ConstructStationPads.ButtOff`).
  - *Turntable runs.* A run from a Turntable Tile takes a piece up to half a tile longer than itself (`TurnOver`: the 5.65 m Housing blank).
  - *Servo Motors.* The `actuator.servo` pattern presses a Servo Motor from a solid 20x20x35 steel blank with a Copper Coil in bay 2.
    Its Assembler row is gone: rows mark `asm-rows-2026-11-26-servo`, and old choices of it become the Control Unit (the Circuit Board since rows mark `asm-rows-2026-11-28-control-unit`).
  - *The Housing press.* It has a 4-row bed (3.6 m of daylight, for the Fuel Pump M and Drive Core M) and its Die Rack stands 2 m
    further out. Both come from `ZeroDayWorks2.Revisions`, Sean's card answers laid over the lab's export.
  - *Assemblers.* Every Works II Assembler carries a Power Coupling, a Servo Rack and a Coolant Loop. A big Assembler stands west of
    the south-west pick pad (`BigAssembler`: 4 x 4 bed, three Mast Blocks a corner for 6 m clear, a Kit Long Arm onto the pad) for the
    ladders, bulkhead doors, reactor, hatches, shower, Robot Shell Docks and ord racks.
  - *Still open.* The Fuel Pump M's 2.2 m blank is wider than the 2 m roller runs to its press. The Button, Bakelite Switch, OR Gate,
    Input Reader and Leg Pod Carriage XL have no maker. The Railgun is longer than any Assembler bed.
  - *Jams on a shared row (2026-11-27).* A press whose bays are empty takes first a queued order whose blank is at its door
    (`ConstructPress.DoorFirst`; a Loader Arm then swaps the die), so a blank for its next order never holds the head order's blanks
    behind it. A rover station's early piece waits on its run only while nothing queues behind it; with others behind, it lies on the
    pick pad while early pieces cover at most half its floor, each by its largest face (`ConstructStation.EarlyRoom`); a press looks at its door at most once a second and never passes a head whose blank waits at another of its doors.
  - *Check tools.* `--station-check` adds `--floor-map X0,Z0,X1,Z1` (a 1 m map of the floor), Assembler and Extruder looks in
    `--press-order`, and, for a loose piece, why each lifter near it does or doesn't take it (`ConstructLifters.OutWhy`).
- **Works II lines all at once (2026-11-26).** Sean: "Have the other lines start production as well for pieces, like the side pieces
  that come after the keel. Can be run in batches." The yard's rover station used to order only what its next step could take (the
  keel), so one line ran; it now orders in batches (above, "The Core") and all four ovens start kits together, with every press and
  Assembler taking orders; early parts wait on their runs, never on the yard's pick pads. Two faults on the narrow lines came out on the
  way: their turntable fields had no way across (now crossings, "Roller Tiles" above), and their 10 x 3 Panel Formers had no bed (each
  Core stood on the Out Table row, welded to Out Tables only; now by the up-flow row, as an oven's). Pieces now go sideways off the field
  onto the former and off its strip onto the cutter ("Side beds" above), and the strip past each narrow cutter's Out Tables, which butts
  the station's dock, is laid as Pad Tiles: the line's end pick pad (`ZeroDayWorks2.Lay`). The west narrow line ran end to end (Lower Aft
  Wall 3 and 5 built and baked). **An oven refuses a kit its station's end pads can't hold:** for a rover station, a kit piece kind that
  fits none of the pads its own lines' bed machines drop onto (followed down their out runs, a turntable field's crossing included), or
  of all its pick pads when no line drops onto one, is refused with "fits none of the pick pads" (`ConstructBakeOven.PadLacks`), so the
  kit goes to another oven: the 2.75 m plates of Lower Aft Wall 4 waited for ever at the east narrow cutter, whose strip is 2 m deep,
  and now bake on a wide line. **Narrow lines 2 m out (2026-11-27, Sean's card):** most frigate walls have 3 m plates, so the narrow
  lines (cutter, former, transfer table, Extruder and its bin) stand 2 m further from their station (`ZeroDayWorks2.NarrowOut`) and the
  freed row is a second row of the end pad, 4 m deep (`NarrowStrip`); the east narrow line then baked Lower Aft Walls 4 and 6. The line
  consoles pair with their own cutters as a whole (least total distance) and a line's station is the one nearest its cutter's middle:
  paired nearest first, the big cutters' 8 m move gave a narrow console a big line's cutter and the main station lost its ovens (PR 681).
  Still open: the Fuel Pump M's blank is too wide for its run.
- **Works II control row (2026-11-26).** Sean: "all of the line consoles for this entire factory are sitting next to each other in a
  line, so I can just walk through them all", on the open floor by the west gensets. Every Line Console stands in one row along z at
  x -45 from z -38.5 south, a desk every 1.5 m, screens east to the walk by the gensets (`ZeroDayWorks2.ControlRow.cs`); which machines
  and station each one runs is still worked out from where the layout puts it, so only the cables are longer. After a one-desk gap,
  a Station Console for each Building Station (Station 1 to 5, in the order the consoles number them), its watch link over the works
  at 10 m and up. Past one more gap, at (-45, -67.8), the works' **Planner Console** (Sean, 2026-11-30: "add the planner console
  into the 0-day works"): its watch output goes along the back of the row at 2.6 m to every Line Console and Station Console, so its
  network is the whole works (57 members: every line's machines, all six Building Stations and every Bake Oven) and the opt-in planner
  plans it. A Building Station or Bake Oven no desk brings would get a straight link over the works (none does today). The Laser
  Cutters take orders only, so no planner has them (`PlannerNet.Joins`).

### Skin bakes: a sliced design at the works (2026-11-28)

The Planner Console's slicer (the Ship Designer's Slice tab until 2026-11-30) cuts a design's skin into plain Hull Sections (`DesignSlice.Blueprint`: "NAME (sliced)", the first piece
alone and every other welded freeform on it). "Send pieces to works" slices the design on the client (`Program.SandboxDock.cs`) and sends
the blueprint to the host from the Planner Console it was pressed at (`CActKind.SlicePieces`, protocol 496,
`GameSandboxSlice.cs`). The host checks it (every step a plain skin's key, the name ending " (sliced)"), keeps it in the player
blueprints and starts the console's network's biggest-bay Building Station on it (its final assembly), then any other the player may use, nearest first; the notice names the station or why none took it.

At Zero Day Works II no Panel Former leads to the main station: every former's runs end at its own line's station, and the only way
from a line to the main pads is its Bake Oven's roll-out. So a station whose own formers can't bring it a skin (`ConstructStation.PlaceKind`,
`FormerBrings`) orders the skin of an oven instead: `Skin bake Hull Section (...)`, its Part the skin's id (never on the wire or in a save:
its key is), its kit the skin alone (`BakeKits.SkinPrint`). The line's station orders that skin of its own former as any kit's piece, and
the bake hands the lone skin on unchanged (`BakeKits.SkinBaked`, `BakedParts.Bake`); the oven rolls it out to the main station's pads.
Rules learnt on the Zero Day's 70 pieces (all fitted in about 16 minutes of game time):

- A former whose bed can't take a skin's flat blank refuses its order (`BedRefusal`): the 4.46 m band of a 4 m line bed went to a big line.
- A skin's blank may hold far more units than the skin (a bow band's flat rectangle round a narrow wedge): a blank is "the one for this
  order" up to 25% over each way of the skin's own blank (`BlankServes`), else it was sheared up as the wrong one for ever.
- An oven takes a skin only standing as the station laid it (`BedFits(..., upright: true)`), lands it squared to the tunnel
  (`Landing`, `Squared`) and holds it still on the hearth (`ConstructRollOut.End`): let go, a curved skin tips off the hearth and the oven
  waits for good ("Off the hearth").
- **Dressed skins (Sean, 2026-11-30: "the build station never bakes, it has to go through an oven").** Each plain skin in the sent
  blueprint becomes a dressed baked part, `Baked (#hash)` (`SliceDecks.Dressed`): its design is the skin plus `HullLoft.DressBlueprint`'s
  parts (style "it", salt by piece, `HullLoft.SectionExtras`), every part at the skin's own pose, carried in `"bakedDesigns"` as the decks
  are. A piece whose dress fails or passes `MaxBoxes`/`MaxSubparts` stays a plain skin (`[slice] ... goes plain`). The oven takes it as a
  sub-kit (`BakeKits.IsDressedSkinDesign`: one plain skin and dress names only): the line's station forms the skin and fits the dress,
  the oven bakes it, the main station fits the baked piece. A dressed skin's sub-kit may go to any oven whose hearth takes it
  (`SubKit.AnyOven`: no split kit waits on it, and the smallest oven's line may not form that skin), and its kit is held still on the
  hearth as a lone skin is (`BakeKits.IsSkinKit`: let go, the curved kit tipped off a small oven's hearth, "Overhang", for good).
  New Horizon on Works II: 70 of 70 skins dressed, 76 of 76 fitted by about 1920 s (the plain skins took about 1000 s: a dressed kit is
  built at a station first), no REFUSED line.

**Decks (2026-11-28).** Sean: decks are long wide strips across the ship, assembled into a deck as a sub-assembly off the main pads and
set into the ship; split fore and aft when too big; and the piece size is the player's choice (smaller pieces take longer but fit the
works they have). The sent blueprint is `SliceDecks.Blueprint` (`Game/GameSandboxSliceDecks.cs`), the skin plus the decks:

- Each deck (each body copy's) is cut along the ship on its bands' edges into `ceil(length / Deck piece)` runs, as equal as the bands
  allow (the Slice tab's Deck piece, `SliceSettings.DeckPiece`; 0, "Whole deck, one piece", is one), and one more each time a piece
  fits no oven's hearth (`MakerRoutes.HearthFor`); the notice says when that added pieces.
- A piece of two or more strips is a baked part, `Baked (#hash)`, its design the strips where they lie in the first strip's frame
  (`BakedParts.DesignText`), carried in the blueprint's `"bakedDesigns"` (ahead of its steps; `ConstructBuild.ParseBlueprint` registers
  them, so the blueprint builds wherever it is read). A one-strip piece is its cut plate. Each is welded freeform on the skin's first
  piece, turned by `DesignSlice.DeckRot`, after the skin bands that start below its floor. The host accepts only designs of plates
  (`BakeKits.IsSlicedDesign`: cut plates and plain extruded plates) and keeps them in the world (`KeepBaked`).
- An oven takes such a part's order as a sub-kit's (`BakeKits.SlicedSub`, worked out from the design on any peer the first time):
  the line's station builds its strips (the line's Laser Cutters count as its machines, `LineLacks`), the oven bakes it and rolls it
  out to the main pads, and a rover sets it into the ship. A Laser Cutter's lone cut plate goes as a skin bake.
- New Horizon (2 decks, `--slice-check "New Horizon" --deck-piece 19`: 6 pieces of 15 to 18 m, all for the big oven): 76 of 76 fitted
  on Works II. What it took: an oven waits in its tunnel while the pad its run ends on is full (`ConstructRollOut.OutOf`: pieces on a pad
  are stock, not bodies, so an 18 m deck rolled out over a skin there and neither was taken); a station chooses only rovers whose arm
  lifts the piece clear of both ends from where they can stand (`Lifts`: a Medium rover 8 m off a far pad never reached a 9.1 m band);
  and a missing baked piece under a step doesn't hold that step back (`Covers`: it is set in whole from above).

## Production Showcase

One shipped blueprint, **Production Showcase** (`Constructs/Blueprints/ProductionShowcase.json`, group Production), with every machine
that carries the production systems of 2026-11-11 on one 64 by 14 m floor of Foundations, stocked and wired, so the systems can be
tried the moment it is spawned from the creative blueprint list. Made by the part kit's `--gen-parts production_showcase`
(`Source/PartKit/Generators/ProductionShowcase.cs`), which builds it step by step through the game's own rules (`BlueprintScript`), so
a step the rules refuse fails there with their reason. It reads the part files: run it after the part generators.

- **The crane bay** (arms and cranes phase 7): its own floor behind the refining row (x 0 to 22, z -14 to -22), a Medium Bridge Crane
  on two 16 m runs 6 m up on Medium Columns, and under it a line with no conveyor: an Extruder making metal angles (unwired: it runs
  while its stock lasts), a Press with a Bracket Die, a Lay-down Pad. The crane takes each angle into the press's bay and each bracket
  to the pad (about 8 s a carry and 6 s back at its 1 m carry height; in a minute: two angles in, a bracket out) and takes hand orders at its
  cabinet. The whole blueprint is now 86 by 22 m.
- **The Scrap Breaker corner** (2026-11-24): its own floor east of the station's (x 82 to 94, z 0 to -14), a Breaker Core facing the
  front aisle with a 2 x 2 and a 1 x 1 of Shredder Blocks west of it (x8.25, a bin of 4,950) and its Chute out into a Materials Bin;
  signs "drop wrecks on any square" and KEEP CLEAR. The whole blueprint is now 94 by 22 m ([The Scrap Breaker](#the-scrap-breaker)).
- **The layout**, left to right as material flows, a 2 m walkway along the front and one behind the first row, every screen, status lamp
  and sign facing a walkway: **power** (a Small Genset on two Fuel Tanks, a Battery, the main Switch with a Charge Gauge); **stock**
  (Storage Volumes, each beside the machine it feeds); **refining** (Smelter on iron ore, Sawmill on wood, Foundry on metal and stone,
  each chuted from stock into a Materials Bin, one Line Console on their Runs); **line A** (an Extruder fed metal, Piece out onto a
  conveyor to a Conveyor Splitter: one branch to a Press with a Bracket Die on its first bay, the other through a Conveyor Join to a
  Long Piece Rack); **line B** (an Extruder fed planks, its conveyor meeting line A's at the join); **the spur** (an Extruder making a
  0.3 m bar onto a conveyor set to 0.10 m, on purpose, to a Piece Rack); **wheels** (a Wheel Former fed rubber, a conveyor, a Piece
  Rack); **orders** (a second Line Console wired to both Extruders' and the Wheel Former's Runs, its bill already on it: seven sizes of
  metal angle and plate, two of planks, two wheels; 19 pieces; and three catalogue lines, 4 Gear Sets, 4 Steel Plates, 2 Gun Barrels);
  **assembling** (an Assembler fed steel, its Piece out onto a conveyor to a Piece Rack, on the orders console: "Send the bill: the
  Assembler makes these parts"); **panels** (on its own strip of floor behind the second row, x 22 to 50, z -14 to -20: an Extruder making
  steel sheet 0.5 x 0.1 x 1 m, a conveyor into a [Panel Former](#the-panel-former)'s Piece in, its Piece out onto a conveyor to a Long
  Piece Rack; on the orders console, whose bill gains two Hoods, two Fenders and one of the vehicle kit's lofted hoods); **crafting** (a Crafting Terminal between the two end racks, the orders console wired into its Orders port, a
  return conveyor from the Assembler's rack to its tray: "F on the screen: order a part. It arrives in the tray").
- **Added 2026-11-13** (`showcase-repair-notes.md` in `docs/sandbox/design`): rubber chuted to the Assembler beside its steel (an
  Ammo Container needs both); the Assembler's Router's way 2 runs to the Building Station's Piece in 2, so a part the station orders
  of the Assembler rides into the hold; two Loader Arms at the bay's corners by the hold, on the showcase's own power; and a
  **back strip** behind the station (x 56 to 86, z -14 to -20): an Airframe Former whose wing grows 6 m east over clear floor and drops
  (a wing has no conveyor), and the [Laser Cutter](#the-laser-cutter)'s line, an Extruder making 0.5 x 0.1 x 1 m steel plate, a
  Router whose way ahead takes an ordered blank to the cutter and whose way 2 racks the rest, the cutter's Piece out to its own Piece
  Rack, all three on the orders console. Each conveyor before and after the cutter is 2 m: one shorter than the piece jams the Router
  ("the conveyor after the junction is full").
- **Stock** is the Storage Volume's own creative-only Material and Fill settings (`ConstructBuild.SetConfig`): a creative world fills
  each box as the blueprint builds; a survival world builds it empty, so a blueprint gives survival nothing. They are filled to 24%,
  under the 25% an open side may hold before it pours ([Sealed volumes](power-and-links.md#sealed-volumes)), so they need no walls.
- **The bill** rides in the blueprint's `"bill"` ([Work orders](#work-orders), "Saves").
- **The signs** (one a test): MAIN SWITCH (off = machines No power, genset and lamps off); STOCK; press Start on the refining console;
  Bill, then Send, then Line and Start on the orders console; cut line A's first conveyor to see pieces drop; take a piece off the long
  rack with F; the press stamps brackets from line A's angles; line B meets line A at the join; the spur's conveyor is too small on
  purpose; set the wheel line's conveyor too small with the mouse wheel to see a refusal.
- **Monitors** ([Production monitors](#production-monitors); `Monitors()`, the front post line at x 19 to 22 and 57 to 63.5): a Number
  Readout on the refining console's Data out (small), a Text Sign on the orders console's (medium), and the orders board at the
  right-hand end, a Text Sign at Text size 50 % (no adapter takes a medium display onto the small floor), with a red Lamp on a mast
  beside it on the orders console's Alarm; a sign each.
- **What to expect.** The main switch is wired to the genset and to the battery, whose wire is the [mains](#production-lines): off, every
  machine shows No power (creative too) while the consoles stay lit, and the genset stops. Creative refiners take a load in a few seconds,
  so their lamps show Running. The Press puts its brackets on a conveyor out of its Piece out to a Piece Rack behind it (276 brackets: a full
  rack backs the press up, "Output conveyor full"); either bay takes line A's angles.
- **Measured** (a throwaway probe, removed: host and client over RakNet on the Proving Ground, spawned through the parts menu's call,
  the refining console started and the bill sent, a cold process; 2026-11-11 after fix/showcase-bugs): racks equal by key on both peers;
  the refiners reached Running; the switch off gave No power on all seven machines on both peers and on gave them back; 40 brackets in the
  rack, none loose; bay 2 takes an L-angle. Host ticks over the whole bill: worst 15.9 to 20.7 ms (a few one-offs in its first 6 s, the
  JIT), p99 0.8 to 1.3 ms, 58 MB allocated (both peers), no generation-1 collection; the bill again, warm: worst 4.8 to 6.6 ms, p99
  0.9 to 1.9 ms, no collection. Before the fix the Wheel Former's growing wheel made a convex hull for each 5 cm (see [Grow Former](#the-grow-former)):
  ticks of 8 to 83 ms twice a second, 199 MB and a generation-1 collection.

## Factory Showcase

One shipped blueprint, **Factory Showcase** (`Constructs/Blueprints/FactoryShowcase.json`, group Production): a single connected
factory on one body, raw ore, wood, stone and sand in at the west end and the **Works Runabout** built at the east end, every
production machine doing real work on the way. Made by `--gen-parts factory_showcase` (`Source/PartKit/Generators/FactoryShowcase.cs`,
with the Runabout's blueprint, `WorksRunabout.json`, beside it). Notes, the machine list and the numbers:
`docs/sandbox/design/showcase-new-notes.md`. (The older [Production Showcase](#production-showcase) is a row of separate demos.)

- **Spawn it** from the creative blueprint list (group Production) on flat ground: it is 118 by 32 m. On the Proving Ground the oval's
  infield holds it: stand at (-30, 40) facing north (yaw 0) and spawn it; it goes down 65 m ahead, its west end at x -93, its east end at
  x 25, z -12 to -44, clear of the banks. The window tool: `--spawn-at -30,0,40 --spawn-yaw 0`.
- **Start it.** Press Start on the refinery's console (sign 2, at the west end) and on the orders console (the yellow desk by the yard,
  "ORDERS: Start runs every maker"). F on the Building Station (sign 7, east end), pick Works Runabout, Start. In creative the Runabout
  is built in about four minutes: every part it lacks is ordered at once, made on the floor and fitted as it arrives.
- **The walk-through**, west to east along the front walkway (lane markings its whole length), then back along the back floor. Each area has a numbered sign on a lit post (1 RAW STOCK AND POWER to 10 TOOL ROOM) and its own floor tint; every link and junction is one steel colour, so the machines carry the colour; each press is labelled with what it makes:
  1. **Power**: a Small Genset on two fuel tanks, a battery, the main switch (off: every machine No power) and its charge gauge.
  2. **Raw stock and the refinery**: two iron ore heaps, copper ore, stone, wood and sand (Storage Volumes, filled in creative, empty in
     survival) chuted into eight refiners in two rows: Workshop Smelter (ore to metal) and Workshop Foundry (metal and stone to steel;
     tier 2, so their chutes move 20 a second), Sawmill (wood to planks), Foundry (planks and sand to rubber), Workshop Smelter (copper),
     Workshop Foundry (bronze), Sawmill (planks to cloth), Smelter (sand to glass). A Recycler at the west end turns a dropped wreck into
     metal for the steel Foundry. A Number Readout shows the refinery console's line.
  3. **The yard**: every refined material in a bin (steel in a Storage Volume), a Smart Terminal and an Inventory Beacon on its chutes.
  4. **Assembly** (back floor, west): one Workshop Assembler makes every catalogue part (seat, Driving Module, gearbox, differential,
     swing arms, Servo Motors, Steering Pivots, its own Bearings). Its inputs ride in through one Join: Gear Sets from the Gear press,
     Copper Coils from the Cable press (fed by a copper Extruder), and its own Router's loop.
  5. **The press hall** (back floor): the blank Extruder makes each press's ordered blank and five Routers send it north into the press
     that asked: Gear, Tank, Piston (bronze by chute in its kit hopper; its Piston Sets ride into the Cylinder press), Cylinder,
     Engine (Bearing kits from the Assembler's Router), Bracket. The Runabout's extruded rails and bars come off the same Extruder. Every
     press's output rides a conveyor (a Large Join where a 1.18 m Differential must pass) into the station's back port.
  6. **The tool room** (back floor, south): an orders-only Extruder, a Die Lathe set to Bracket Dies, a die stock rack and a Die Rack. Its
     own console's bill is one bar: Bill, then Send, and it cuts one spare Bracket Die (a Die Lathe takes no work orders).
  7. **Panels and the cutter** (main floor, row 1): an Extruder with a Die Block (a 2 m die) makes sheet sized to each panel for the
     Panel Former (the hood); Router P sends a panel the cutter ordered through a Join into the Laser Cutter (the windscreen frame's
     opening), the rest south to the station line. A second Panel Former fed glass forms the pane's blank, cut there too.
  8. **Wheels and the station line** (row 2): the Wheel Former's wheels, the panels and the cut parts meet through Joins at Router S,
     whose way ahead runs into the press line's last Join, way 2 into a rack that feeds back, way 3 to Router T and the Panel Designer
     (design a panel; the Panel Former forms it). Past the last Join a Large Router sends a part ordered at the Crafting Terminal (any
     part made here) to its tray, and everything else into the station's back port.
  9. **The Building Station** with its 6 x 8 m bay, two Loader Arms fitting from its hold, and east of the bay the wing corner: the
     Airframe Former's wing grows over a Lay-down Pad and drops on it; a Military Loader Arm fits it from the pad onto the build. A fuel
     tank on the body's pool is piped into the station's Fluid in. A Medium Text Sign over Router S is the network board.
- **The Works Runabout** (`WorksRunabout.json`, the Swing Arm Buggy's layout): extruded steel rails and bars, four formed rubber wheels,
  a pressed one-cylinder engine (cylinder, crank, Small Carburettor, Small Flywheel), a pressed fuel tank, the Assembler's drivetrain,
  seat and controls, a formed hood, a cut windscreen frame with its cut glass pane, two pressed L Brackets and a formed spoiler. It
  drives (11 m/s on the drive check) and steers.
- **Orders-only machines.** A blueprint step may say `"ordersOnly": true`: the machine is built with an empty queue, so it waits for an
  order and never runs its own settings while its line is on (`BlueprintScript.OrdersOnly`, `ConstructBuild.SetConfig`). Every maker on
  the orders console is built so.
- **What a chute brings a machine on orders.** An Extruder with a queue, even an empty one, takes by chute only its head order's material, up to `ConstructExtruder.OrderFill` (2,000 units, or eight steps of a big die's section; a Wheel, Fan or Airframe Former's order its whole bin), and nothing while no order waits; on its own settings it fills its whole bin. Idle line Extruders filled 32,000-unit bins from the Zero Day works' shared steel bin and the yard Assembler never saw steel (2026-11-22).
- **Measured** (2026-11-14, host, creative, the window tool): Start to Done in under four minutes, 30 of 30 parts and 3 of 3 links; the
  server tick median 0.14 ms, worst 0.72 ms over the sampled frames while it built (`station measure`); the station's own step worst
  3.3 ms in one tick (its costing), 0.4 MB over the build. Notes: `docs/sandbox/design/showcase-new-notes.md`.

### Retiring the Assembler (2026-11-28)

Sean: "Wherever possible, I really want to get rid of the assembler as a machine in the game." The plan (Claude Doc "Retire the
Assembler: migration plan", https://claude.ai/artifact/JFJcWdn8bwkVJfgoPhxtjN) moves every Assembler row to a press chain (items and
components: a die gives a blank its working), a one-piece bake (a placed part of one solid box, baked from one extrusion on an oven with
no station) or a station kit baked in an oven (its components fitted as kit pieces, rubber or concrete as sheet pieces where the recipe
had them). Big parts are made as baked sub-assemblies on the smallest oven that holds them, so the work spreads over every oven size;
only a part that can't be split (a railgun barrel) needs a bigger bed. The Assembler stays a fallback until the last phase.

- **Phase 1.** No Gear Set in a gun or a thruster: the part kit's role map gives `gun` and `thruster` nothing, the hand
  rows for receivers, the Mounted MG, the Shell Hoist and the AA Gun lost theirs, and the Receiver die's bay 2 takes none. Gear Sets
  stay in drivetrain parts (gearboxes, differentials, shafts, hubs, axles, suspension, an Ordnance drum's turning gear). The Zero Day
  Frigate's bill went from 326 Gear Sets to 4. The **Control Unit** row went: every rule and row that gave n Control Units gives 2n
  Circuit Boards (`Assembling.Boards`, at most 20), the run-time Ordnance Rack's too (`AssembledParts`); rows mark
  `asm-rows-2026-11-28-control-unit` moves an old Assembler's choice of it to the Bearing, the row before it. Loot's Control Units became Circuit
  Boards.
- **`--maker-report [--build NAME] [--out FILE]`** (`MakerRoutes.cs`): every Assembler row's route (press chain, one-piece bake,
  station kit + bake, kit already, pressed already) and, for a placed part, the smallest oven that holds it whole (small 20 x 6 m, big
  20 x 20 m, the largest bed a Core takes 32 x 16 m, or a bigger bed); with `--build`, a blueprint's Assembler-made parts by route and
  oven, and its kit pieces by length. 2026-11-28: 433 press chain, 1,452 one-piece bake, 830 station kit, 70 kits already; the frigate's
  76 Assembler-made kinds hold 429 kit pieces, 285 of them 2 m or shorter. With `--build` it also names the blueprint's press chain kinds.
- **Phase 2 (this change; `PressParts.Phase2.cs`).** 62 rows left the Assembler for press presets, each pattern pressing its
  catalogue part from one standard blank (the part's bounds on the 5 cm lattice, a slice of a bar for a disc) with the rest of its old
  row in bay 2 as a kit of one kind, and `"presetsOnly"` (a stretched copy would keep its like's thrust, payload or sensing). Three new
  dies, appended to the Die Lathe's list: the **Ring** (a Bearing from a bronze round, counts unchanged: the frigate still takes 101;
  the Turbine Stage, bronze in bay 2), the **Bell** (a tube pressed on it is a thruster bell: the Thrust Chamber and nine ordnance motors
  and thrusters) and the **Shell** (the four shells and 31 ordnance sections). New patterns on older dies: the **Lens** on the Plate die
  (glass, now one of its materials), the **Field Coil** on the Cable die, the **Levite Core** on the Board die, and the Zero Day
  frigate's small fittings (Bulkhead Light, Ammo Box and Container, Requisition Crate, Medicine Cabinet, Ship Toilet and Basin on the
  Housing die; Fire Director, Long Range Sensor and Computer on the Control die; Turret and Driving Modules on the Button die). The
  frigate's press chain kinds went from 14 to 3 (Server Rack: Boards and Looms; Robot Shell; MMU). Seats and Flight Couches lost their
  Tyre Carcass (the role map gives `seat` nothing). Rows mark `asm-rows-2026-11-28-press-phase2`: the Bearing was the plain list's first
  row, so its group and the groups of marks 3 and 2 that keyed on it stand at the list's start (an After of `""`), and an old choice of one of
  them is no recipe; the other groups key on the row left before them. A stocked Die Wall takes the Ring after the Board; the survival
  start kit carries a Ring Die. Left on the Assembler: rows with two kinds of part input (bay 2 takes one kit: Heat, Laser and Seeker
  Heads, AA Sight, Glide Guidance Kit, Server Rack), assemblies (Robot Shell, MMU, Jetpack), the Thruster Jig rows (phase 4), and the
  long tail of the press chain list (371 rows) not yet sorted die by die.
- **Phase 3 (this change; `BakeKits.cs`, `ConstructBakeOvenOrders.cs`).** `BakeKits` is a rule, not a list: every placed part
  (`PhysicsOnly`) with an Assembler row, no press preset and no tool block (phase 4 lifted that) is made from a box kit worked out from its own boxes
  (`BakeKits.ByRule`, `Make`) and baked into the catalogue part (name, sockets, mass, job unchanged). BakeKits.json and
  `Constructs/BakeKits/` still list kits by hand and win over the rule. The row stays in Assembling.json as the bill (costs, loot,
  market, `--bill`). A rule kit is extruded in its row's main material where an Extruder takes it (else steel); a part drawn only by
  detail and lathe shapes (wheels, domes, bombs) takes its hidden solid boxes. Its row's **components** (Bearings, Circuit Boards, Wiring
  Looms...) are kit pieces laid in rows on the part's top face, and its **rubber or concrete**, where that isn't the kit's own
  material, a 1 cm sheet piece over the top face (the Extruder now takes rubber: Extrusion.json's `materials`; it recycles and colours as
  any rubber part). A kit is at most 193 pieces (one body's freeform welds) and one part's boxes. The kit stands on its biggest extrusion.
  A part whose kit is **one extrusion** bakes alone (a one-piece bake, Sean: "Yes, skip the station"): the piece is unpainted, a lone
  extrusion on a bed bakes when it is a known one-piece kit (`BakeKits.IsOnePieceKey`), and an oven whose head order is one orders the
  piece of an Extruder whose conveyors reach a run the oven takes (`DirectExtruder`, `OnePieceFeed`, one or two pieces under way; the
  reach walk counts such a run as the oven's way in) and the piece rolls off the run's end onto the bed; with no such Extruder the
  one-step kit is built at a station as any other. A rule kit is matched by its oven's orders (its head, then its queue: rule kits are
  too many to hash at a match's start). **Which oven:** an order goes to the smallest oven whose tunnel holds the kit
  (`ConstructBakeOven.BedLacks` refuses the rest), by size class (MakerRoutes.Ovens): a bigger oven takes one only when every smaller
  one that fits has `SpillAt` (4) more orders queued (`ConstructBakeOven.Rank`, used by a station's ask and by chains). **Assemblers:** the
  Assembler stays a fallback until phase 6. A listed kit's part no Assembler builds, as before; a rule kit's part an Assembler refuses
  only while a Bake Oven on its construct takes the order (`BakeKits.OvenServes`: `OrderRefusal`, the kit's pieces made on a station's
  line, its tunnel big enough; asked quietly, with no text made, and kept in the world (`ConstructWorld.OvenServed`) a construct and part:
  again when the body is rebuilt or every 2 s of `SealTick`, which both peers advance, staggered by the key, at most `ServeBudget` (8)
  work-outs a quarter second; the log says once which way each part went), else its
  row builds it (orders, chains, the catalogue, `MachineMakes`). A component a station asks for a bake kit it builds ranks Low at its
  maker (`ConstructCrafting.AskRank`), so the fittings' Bearings never hold the ship's own pressed parts. **`--maker-report`** prints each baked part's tree (its
  pieces, sub-kits and the oven each bakes on) and the work per oven size, whole kits against split ones: a kit too big for the small oven
  is split along its boxes (`BakeKits.Split`: the gap along its longest side that leaves the smallest ovens) until each sub-kit fits it
  or is one piece. 2026-11-28: 140 one-piece bakes, 2,104 station kits, 70 listed, 38 still Assembler (the tool rows); 326 parts split;
  every baked part's subparts, whole 69% small oven, split 82%. With the Bake Oven XL (Sub-kits, below): 168 placed parts need the XL
  whole, 93 fit no oven (83 of them past 50 m), and the report lists those (its oven column is now the hearth's, as the split's). The frigate: 1 one-piece and 46 station-kit kinds (its fittings carry
  Circuit Boards or rubber), its oven work 96% small whole, 97% split. The split is built since 2026-11-28 ([Sub-kits](#sub-kits-2026-11-28)). `--bake-kit rule:N` checks every Nth rule kit. A one-piece kit's direct
  feed needs an Extruder whose conveyor reaches a run into the oven, which no shipped works has yet. On Zero Day Works II (300 s,
  `--station-check ... --build "Zero Day Frigate" --dies`) the frigate fitted 16 of 346 parts (main 17; the leg pod parts come off the presses in another
  order): its kits with a rubber or concrete sheet (Lift, Retro and Drive Jets, Heavy RCS Thrusters, ladders, lockers) fall back to its
  Assemblers, since no line's Extruder there is fed rubber; its doors and hatches go to the ovens. The works rebuild (phase 5) gives
  them their lines. The
  Railgun's 32.9 m kit fits no oven (it never fitted an Assembler bed either).
- **Phase 4 (this change).** The 38 tool rows (Thruster Jig, Sewing Table). `BakeKits.ByRule` no longer leaves out a row with a
  tool block: the 33 placed thruster rows (jets, lift fans, turbojets, rocket engines, solid boosters, repulsors, anti-grav generators,
  the Medium, Large and Capital Decouplers) bake from rule kits, their Turbine Stages, Bearings, Thrust Chambers, Field Coils, Levite
  Cores, Wiring Looms and Circuit Boards as kit pieces (6 to 61 pieces). The Medium, Large and Capital Lift Cells bake too: a steel
  frame cored to the part's mass and a 1 cm **cloth sheet** over its top. The 20 kg Lift Cell is an item and stays the Sewing Table
  Assembler's: an oven puts out a body and nothing yet takes a baked item into a store, so items stay off the rule. Cloth is never a
  kit's own material (`MainMaterial` skips it): a placed rule part whose row takes cloth gets a cloth sheet, as rubber and concrete do
  (the Bunk, the Space Suit Locker and the like; items such as the Seat and Tyre Carcass aren't rule kits). The Extruder takes cloth (Extrusion.json's `materials`: 267
  units a cubic metre, the wing row's; it recycles and colours as cloth already did). The Thruster Jig's one item, the 10 kg
  **Decoupler**, is a Button die pattern (a 50 x 10 x 50 cm steel plate, a Circuit Board in bay 2; `PressParts.Phase2.cs`, appended)
  and its row left the list (`Assembling.PressedNow` takes a tool row whose part is pressed). No Bell die preset was added: every
  other thruster row is a placed part. Rows mark `asm-rows-2026-11-28-tools-phase4` (mark 5): the Decoupler stood after the Capital
  Rocket Engine, and an old choice of it builds the Medium Decoupler; an Assembler's queued Decoupler orders drop as phase 2's do
  (every row is in the plain family now). Protocol 488. The tool rows stay in Assembling.json as the bill, and an Assembler with the
  tool block stays the fallback where no oven on its construct serves (`OvenServes`), as for phase 3's kits; the Thruster Jig and
  Sewing Table blocks still load (phase 6). `--maker-report`: 369 press chain, 165 one-piece bakes, 2,140 station kits, 70 listed,
  3 still Assembler (the Lift Cell, and the Dibber Mid Deck and Roof, whose kits are past a part's boxes); 37 rows still name a tool.
  **An Extruder serves a kit piece only if it can get the material** (`ConstructExtruder.Feeds`: its hopper holds it, or a chute from a
  bin that does): an Extruder takes an order in any material its table lists, so an idle empty one made `OvenServes` say yes to a
  cloth, rubber or concrete sheet nothing brings it, and the Assembler that could build the part refused it for good. The station
  line check (`LineLacks`) and the one-piece feed (`DirectExtruder`) both ask it, so the Assembler fallback stands until the material comes. The capital
  thrusters and the Capital Lift Cell (16 m) need a bigger bed. Works II's frigate: 17 of 346 in 300 s, as main (no tool row is in it).
 - **Phase 5 (this change; `ZeroDayWorks2.NoAssembler.cs`, `ZeroDayWorks.NoAssembler.cs`).** The Zero Day Works lose their
   Assemblers; nothing Sean placed moved. Works II: each press line's Assembler gives way to a third Press (Ring Die, Bearings) on a
   2 x 3 low bed over the Assembler's cells and one free row, its Core on the one free cell beside it (a Press bed is low, so the line's
   runs end on it and start off it, only with three rows across the line); its Run comes from the main station's console. The big
   Assembler and its arm go. Works I: bay 3's block Assembler (and its Block Rack, Sewing Table Block and Thruster Jig) gives way to a
   small Press with a Cable Die, belted into the small presses' join. Every kit line's Extruder is chuted from the copper, concrete,
   rubber and (Works II only: Works I has none) cloth bins beside its steel, by way of its own bin (a straight drop near freeform welds
   was refused, "a segment reaches at most 8 m"); Works II's electronics Extruders take bronze too (Bearing rounds). Works II's frigate:
   16 and 19 of 346 in 300 s (main 16 to 19), 18 with the rows below. The frigate's last Assembler kinds moved too: the **Server Rack**,
   **Robot Shell** and **Manned Manoeuvring Unit** are pressed (Housing die patterns appended at the die's end, a die both works carry;
   `PressParts.Phase2.cs`; bay 2 takes one kit, so each is a steel box round its Circuit Boards, a Wiring Loom counted as one more Board
   and the Robot Shell's copper and rubber dropped), their rows gone under rows mark 6 (protocol 492); a run-time **Ord Rack** or
   **ordnance design** (AssembledParts) bakes from a kit by the rule (`BakeKits.IsMadeKind`: its boxes and its made recipe's components,
   an ordnance round's sections among them; kept by its key, never its id), as a named oven order (`WorkOrder.IsMade`). The station
   check's start report lists oven orders as "NOTHING MAKES" before the line's bins fill, though they queue and bake. A saved works keeps
   its Assemblers (tools/MIGRATING.md).

- **Phase 6 (this change: the machine retires, Sean's card, the recommended option).** The Assembler stays only for what no oven
  (the Bake Oven XL included) and no press makes: `BakeKits.OffAssembler` (worked out once a part, either peer) is true for a part with a
  press preset (whether or not it keeps a row: the Differential, the Proximity Sensor and the Rifle, Heavy and Shell Receivers do, and
  route to presses, carry their blanks on bills and show in the picker's Pressed group: `ConstructBill.PresetOf`,
  `AssemblingTable.PressedSpec`), or a baked part (listed or by the rule) whose kit some oven's hearth holds (`MakerRoutes.OvenFor`;
  a part whose bounds already lie in a hearth is taken as fitting without its kit's size). **Bootstrap** (merge review): every part of the
  Production group and every machine block (the Bake Oven, Press, Extruder, Building Station, Smelter, Foundry, Sawmill and their blocks,
  pads, rollers, racks, dies, modules: `BakeKits.Bootstrap`, from the parts' `group` and `machineBlock`) stays on the Assembler too; a
  station asks a net's oven for one first, else its Assembler (`MachineMakes`); `--maker-report` marks them "the Assembler too" (101 rows,
  563 left on the Assembler in all). `BakeKits.Warm` asks every row's answer at a match's start (the log's "rows off the Assembler"
  time), so a picker or terminal catalogue makes no kits. A saved Assembler set to a row that left says so once in the log and builds
  nothing; a saved queued order for one is dropped with the "[assembler] dropped an order" line. Such a part's row
  stays in Assembling.json as its bill (costs, loot, the market, `--bill`, the bake rule's own test), but no Assembler builds it, whatever
  it is set to (`ConstructAssembling.RecipeOf`), a work order for it is refused with its maker named (`WorkOrders.AssemblerRefusal`), a
  station never asks one (`ConstructCrafting`), and the recipe picker leaves it out. The phase 3 fallback (`OvenServes`: an Assembler
  built a rule kit's part where no oven on its construct took the order) is gone. `--maker-report` 2026-11-28 (its new line "left on the
  Assembler"): 2,720 rows, of which 367 press chain items (the Lift Cell among them now), 2 still Assembler (the Dibber Mid Deck and Roof,
  whose kits are past a part's boxes) and 93 placed parts no oven holds whole stay the Assembler's (462); the 2,253 baked rows and 5
  pressed ones are bill only. The numbering of the recipe setting is unchanged (a row
  that left the Assembler keeps its place, so no saved choice moves for it). **Retired stand-ins:** the Gantry Carriage, Overdrive Unit,
  Feed Buffer, Thruster Jig Block and Sewing Table Block keep their files, names, boxes and sockets, so old saves and blueprints load them
  where they stood, but each is `"retired"` (not offered, no recipe) with no `machineBlock` (no machine counts it), its description
  "Retired Assembler part (was the ...)"; it recycles by its mass (`AssemblerParts.Retire`). Their five rows went under rows mark 7
  (`asm-rows-2026-11-28-retired-phase6`: after the Assembly Bed Block and after the Small Solid Booster; an old choice of one builds the
  row before it). No row names `needs` or `tool` now; `AsmFit.Missing` and `LacksTool` are always nothing, and `AssemblerToolBay.cs`
  went (its chute swap, dock and look line). The Block Rack stays as a die rack at 2 m bays (the Die Rack's piece). The **Assembler
  Core**'s bed grows to `GridHalf` (32 cells, 64 m) a side and `MaxCellsAny` (512) blocks, so the giant rows up to 64 m a side have a
  bed (the 128 m and 144 m ones still need more than any Core may ask: the refusal says so). Its render, recipe setting, orders and
  hazards stay. **Blueprints:** the Production Showcase's two Assemblers lost their upgrade modules (generator); the hand-written
  **Assembly Bay** builds Wheels, with no modules (the "Assembling" self-tests drive its chain on a machine's part the Assembler still
  builds, from steel and a few pressed parts: `SelfTestAssembling.KeptRecipe`, the Cargo Port today; the old module gate check became one
  that a baked part is refused). **Survival start**
  (`Constructs/SurvivalStart.json`, the Ground start's kit): the Starter Assembler stays (items) and three hand-written blueprints join
  it: **Starter Press** (the Press Line with a Small Genset on a Fuel Tank in place of its Battery, hand-written) and **Starter
  Works** (generator `starter_works`, `Source/PartKit/Generators/StarterWorks.cs`, 30 x 14 m): an Extruder with a Die Block fed by two
  Materials Bins (steel; a kit's rubber, concrete or cloth sheet), its pieces on a conveyor onto two Pad Tiles beside a Building Station's
  4 x 3 bay, a Line Console wiring the Extruder into the station's Orders, two Roller Tiles from the bay into a 4 x 3 Bake Oven bed, and a
  Small Genset on two Fuel Tanks with a Battery; south of the pad three Press Cores with the Piston, Cable and Ring Dies fitted (Piston
  Sets, Wiring Looms, Bearings, Turbine Stages), each fed by its own orders-only Extruder, on the console's Run, their Piece out onto the
  pad, bay 2's bronze from a bin of its own (an Extruder's hopper drew a shared bin dry and the Ring press starved). Proven headless with
  `--station-check "Starter Works" --oven-order PART --fill "-0.5,-10,steel,500;-0.5,-8,rubber,200;3.5,-19.5,bronze,300;14.5,-14,bronze,300;15.5,-19.5,copper,300"`:
  Engine 63 s, Small Jet 214 s, Chassis Tub 2 m 75 s, Bolt Deck 1 m 65 s (the console first stood in the Die Block's run, so 2 m pieces
  stuck as "Blocked"). A pressed part is its press's at a station's ask, never an oven's
  (`ConstructCrafting.MachineMakes` asks `BakeKits.Has` with `OffAssembler`). Works II's frigate: 16 of 346 in 300 s (main 16 to 19).
  Protocol 494.

### Sub-kits (2026-11-28)

Sean: bigger oven beds only for parts that can't be split; everything else is built as sub-assemblies on the smallest oven that fits, so
the work spreads over every oven size instead of everything waiting on the big oven. Code: `BakeKits.Subs.cs`; the oven's side in
`ConstructBakeOvenOrders.cs` (`PrintFor`). Protocol 489.

- **The split.** A rule kit (not a listed one: the decks and the keel bake as listed) of three pieces or more whose bounds need more than
  the small oven is split along its boxes (`BakeKits.Split`, sized to the hearth: `MakerRoutes.HearthFor`, the bed less 0.95 m each way,
  as Works II's 20 x 6 m bed has a 19.1 x 5.1 m hearth). Each group of two or more pieces the split leaves on an oven smaller than the
  whole kit's is a **sub-kit**; the rest stay pieces. Worked out once a process at the match's start (`WarmSubs`, with `Warm`: about
  40 ms; 150 kits into 310 sub-kits, 249 designs), the same on every peer.
- **Keys, not ids.** A sub-kit's baked part is `Baked (#hash)`, its canonical design the sub-kit's pieces where they stand in the part
  (registered at the warm, so every peer makes it from its key; kept in the world, `KeepBaked`, with its first order). Its blueprint is
  `Baked (#hash) kit`; the part's **split kit** is `{part} split kit`: the baked sub-assemblies and the leftover pieces at their places,
  the biggest the root (`BakeKits.FindPrint` finds both). Two parts with a sub-kit alike share it, each placing it where its own kit puts it.
- **Orders.** A station building a split kit asks for each sub-assembly by its key (`ConstructStation.OrderFor`: a `WorkOrder` whose
  `Name` is the key and `Part` this peer's id, `IsSub`, kind 1; saved and sent by key in the named-order shape, as a rack's is). Only an oven
  takes it, and only one of the size class the sub-kit needs (`OrderRefusal`: never a bigger one, which may hold the split kit's own order
  at its head). That oven builds the sub-kit at its station like any kit, bakes it, and the bake comes out as the canonical part at the
  turn it lay (`BakeKits.SubTarget`, 24 turns hashed at its first bake); a lifter takes it off the bed to the station that asked.
- **The final bake.** `BakedParts.Bake` asks `BakeKits.Target` for the group as it stands, then with every baked subpart read as its
  design's subparts (`Flat`), so the split kit's design is the whole kit's and comes out as the part; anything else still bakes as before
  (a baked part of baked parts).
- **Which kit an oven builds** (`ConstructBakeOven.PrintFor`, at the station it starts the kit at): the split kit when every sub-kit of it
  is taken by an oven of a smaller size class than this one that the station's orders reach (its craft network, as `ConstructCrafting.Place`
  asks) and whose bed leads to the station (`ConstructLogisticsPlan.Leads`), else the whole kit as before; the log says which, once. Kept
  an oven, part and station, worked out again about every 20 s, at most 4 work-outs an oven look of the world. A station's kit of either
  print counts as the order's (`BakeKits.IsKitOf`), so a change between them never starts a second. A saved `{part} split kit` job whose
  split this build doesn't make takes the whole kit (said once); a saved sub-assembly order this build has no sub-kit for is left out, said
  in the log.
- **Not split:** a kit that fits no oven whole: the split kit's last bake holds the whole kit as its own does, so splitting can't bring
  it onto any oven, and its Assembler row stays its maker. 184 parts at the warm before the Bake Oven XL (below), 64 since (every one
  past its 49 x 33 m hearth or 17 m tunnel: the 112 m capital drive shafts, 64 m capital plates, 48 m capital wheels and buckets).
- **The Bake Oven XL (2026-11-28).** Sean: bigger beds only for parts that can't be split. A second Oven Core (`BakeOvenParts.cs`,
  `Core(xl: true)`; a yellow band round its header) takes the same Oven Bed Blocks in a bed of up to 25 x 17 cells (`"maxSide"` 25,
  `"maxCells"` 425: 50 x 34 m, a 49.1 x 33.1 m hearth) and a Tunnel height of up to 17 m (the Bed's clear height is clamped at
  `ConstructBakeOven.MaxClear`, 24 m; each Core's setting limits it). It is `MakerRoutes.Ovens`' last class ("XL oven 50 x 34 m",
  17 m high), so everything that reads the classes takes it: `HearthFor`, the split (a kit that fits the XL whole now splits into
  sub-kits for the smaller ovens, 230 split kits at the warm, 436 sub-kits; the warm takes about 200 ms against 150 before), `Rank`
  (an order goes to the smallest oven that holds it; a sub-kit never to a bigger class) and `OvenServes` (where an XL oven on the
  construct takes a part's order the Assembler refuses it, else its row stays the fallback). No row moved: the 120 parts it brings in
  were rule kits already, built by the Assembler only because no oven held them. Its row is the last of the table (`Tail`, `AfterCloche`).
  No works carries one yet: the Zero Day Railgun's kit (a 28.5 m steel bar and a 32.9 m rubber sheet among its 4 pieces) needs an XL
  oven on Works II, a station whose bay holds 33 m, and Extruders whose conveyors carry 33 m pieces (Sean places the layouts).
  `--station-check SITE --oven-bake PART [--oven-at X,Z]` sets a part's kit on the nearest oven's bed by hand, queues its order and
  bakes it (a site of an oven alone): on a 25 x 17 bed at 17 m the Railgun, the Capital Axle and the Capital Burner come out as the
  parts in 5, 14 and 4 s.
- **Trying it.** `--bake-kit split:N` builds every Nth split part's sub-kits from their blueprints and at a turn, bakes each into its baked
  part, then builds the split kit with them and bakes it into the part (2026-11-28: all 103 split parts with a big-oven whole pass).
  `--station-check SITE --oven-order PART` lists every oven's answer and the Extruders when the order is refused; `--fill-extruder
  X,Z,MATERIAL,N` fills the nearest Extruder's hopper. On Zero Day Works II the frigate's 300 s run fits 19 of 346, as main does (twice each); none of
  its oven kits splits (they fit the small oven, or are listed). The split candidates there all carry a concrete, rubber or cloth sheet
  or pieces wider than its lines make, so the chain station, small oven, lifter, station, big oven hasn't run on a shipped works yet.

## The Works Planner (2026-11-30, step 1: the build tree and the works check)

Sean, 2026-11-30: production restarts from one plan per ship (design and answers: the Subassembly Flow Redesign page,
https://claude.ai/artifact/9fjvvbmsUtjMeRQZrdEqc2). Step 1 is headless and changes nothing in play. Code: `Source/Constructs/Planning/`.

- **The build tree** (`BuildTreeMaker.Make`): a blueprint becomes ship, modules, kits, parts and pieces. Each step is a node, opened down
  to what makes it by the station's own order rules (`ConstructStation.OrderFor`): a bake kit's pieces and components (one node per kind,
  with its count), a pressed part's blank and bay 2 kit, a formed panel's blank, a cut part's blank. A dress subpart is the station's
  (laid from stock). Each node carries its need rank: the main station's fit rank of the step it serves (`StationJob.StepRank`).
- **Proposed modules** (`ProposeModules`; Sean: the console proposes, the player edits): the steps under one step of the blueprint's
  tree that join the rest only through that step, 4 to 64 steps, headed by a fitting (not frame or panel), no keel piece. The Zero Day
  Frigate gives 10: Stern (19 steps), Bow (7), six Turret Ring S groups (6 each), two Ord Racks (7).
- **The works model** (`WorksModel.Of`): every machine that takes orders, every Building Station (its bay, the oven it rolls onto), the
  main station (the biggest bay that rolls onto no oven), and each Line Console's line with a suggested role (final assembly, module,
  kit, hull, small parts). The Planner Console's network (its own thread) narrows the members later.
- **The works check** (`WorksCheck.Run`): each distinct order asked once of the machines of its kind, by their own refusals
  (`WorkOrders.Refusal`, `ConstructExtruder.NoFeed`); a node none takes is a gap, with its reason and the choices (split into sub-kits,
  fit loose, make the die first, feed an Extruder, hand build, another site). A rough load per maker kind (`PlanTimes`) names the
  bottleneck.
- **`--plan-check SITE --build NAME [--dies] [--settle S] [--no-modules] [--tree FILE]`**: the site spawned, its main station costs the
  blueprint for the ranks, the works runs S seconds (20) so its bins fill, then the tree, modules, lines, load and gaps go to
  `callofslop.log`; the exit code is the gap count. Zero Day Works II and the frigate (2026-11-30, `--dies`): 364 steps, 214 kits,
  1,579 parts, 2,139 pieces; ovens the bottleneck (8 h 46 m of baking on 5 ovens); 16 gaps: laminate plates for 546 Input Readers,
  Buttons, Bakelite Switches and OR Gates, bronze for Bearings and cloth for the Space Suit Locker (no Extruder fed them), the ordnance's
  Bell and Shell dies (no press can swap to them), and the Railgun (32.9 m: no oven, and its 28.5 m and 32.9 m pieces are past the
  Extruders' 16 m).

### Step 2: the planner in shadow

`PlannerShadow` (Source/Constructs/Planning) runs beside today's ordering and changes nothing: from the steps the main station has
fitted it deals every still-wanted node, in need rank order, to the least-loaded capable machine (at most `MaxWaiting` = 2 waiting
beyond the one worked), and compares each machine's real head order with the planner's first job. A machine working a later rank than
the planner would give it is a priority inversion. `--station-check SITE --build NAME --planner-shadow` prints a look every 60 s.

Zero Day Works II and the frigate (2026-11-30, `--dies`, 1800 s): 112/364 fitted at the end, and 3 to 20 machines inverted at every
look, all run long. Ovens baked Torpedo Bays, decks and walls (rank 2-4) while the planner wanted Lift Jets and keels (rank 0-1);
Extruders ran rank 2-4 pieces while rank 0-1 pieces waited; presses pressed a Server Rack or Buttons (rank 5) while leg pod parts
(rank 1) waited. Of the inversions (a node left out when what it goes into is asked or made already), about 60% were jobs nobody had
asked for yet, 25% queued on another machine, 7% queued behind the machine's head, the rest made or asked at a station only. So
re-sorting the machines' queues would mend little: the asking is out of order. Asking the station's batches in its rank order
(`StationJob.RankOrder`) instead of the blueprint's was tried and dropped: it stalled at 83/364 from 1,260 s, waiting on the Lower Deck
Aft queued at an oven (112/364 at 1,800 s without it). Step 3 (the planner releases each order only with its inputs and a machine
booked) has to take the asking whole, not one rule of it.

### Step 3: the planner's oven choice (opt-in)

A works is planned when its ovens are members of a Planner Console's network (`PlannerNet`), or always under `--planner` in a headless
check (`WorksPlanner.Forced`); any other works keeps today's rules. Measured first on Zero Day Works II and the frigate (`--station-check
... --oven-busy`, 1,500 s): the ovens baked 5-12% of the time and waited for kits the rest; the two small-line kit stations waited about
80% on their lines' Extruders, which were never idle (about 9 orders each), while the other lines' Extruders idled 40-65% and the compact
cell's 98%. 118 of the frigate's kits fit any of the four big and small ovens (`--plan-check` "kits taken by ovens"), but a kit went to
the smallest oven that fits (`ConstructBakeOven.Rank`) and, at a station's ask, only to an oven with a conveyor way to it.

Planned, a kit goes to the oven whose kit line would finish it soonest (`WorksPlanner.OvenScore`): the work queued on its kit stations'
line machines plus the pieces and parts of every kit queued at the oven, over the line's Extruders and Presses (the slower of the two),
plus their bakes; the smaller bed breaks a tie, and a station's first pass weighs every oven, its bake going on by crane where no
conveyor leads. The chain's oven pick (`ConstructLogisticsPlan`) uses the same score.

Works II and the frigate, 3,600 s, three runs each: planned 170, 173, 173 of 364; today's rules 168, 73, 90 (two of three runs had a
small-line oven stall for the hour). At 1,500 s: planned 86, 102, 102; today's 99, 66, 83. Runs vary (the spawn and the machines'
budgets are timed), so a change here is judged on three runs a side.

`--station-check` also gains `--oven-busy` (each oven's seconds baking, waiting for a kit, with no orders, holding a baked part; each
Building Station's waits; each Extruder's and Press's idle and queued looks) and `--leads` (the stations each maker has a way to).

### Step 4: a planned oven starts a kit whose made parts are in

Planned (step 3's opt-in), an oven's queue is sorted by need as before (`ByNeed`), then `WorksPlanner.ReadyFirst` looks at the first
`ReadyWindow` (4) orders not yet under way: if the first one's kit still lacks a made part (a catalogue part or a pressed key: a Press's
or an Assembler's, never an Extruder's or a Former's piece, never dress) on its kit stations' pick pads, the first of the others whose
made parts are all there goes ahead of it. The skipped kit's parts are still ordered ahead (`AheadKits`), so it is ready in its turn.

Works II and the frigate, planned, 1,800 s: the big ovens' kit stations had stood 900-1,200 s on a Deck Hatch or Docking Hatch kit whose
Bearings and Turret Rings queued at busy presses, while hull kits of extrusions only waited behind it, and the big ovens baked nothing
after 15-20 minutes (104 of 364). With the rule: 129, 145, 128.

A Planner Console's watch link joins any machine the planner plans (`PlannerNet.Joins`), not only Line Consoles, stations and ovens:
a Laser Cutter takes work orders only and is on no console's Run wire. Works II's console links its six cutters straight (63 members).

### Step 5: small kits on the small lines, alike lines shared (2026-11-30)

Sean, from a live planned run of the frigate: the big deck plates all went to one side while the other stood idle, and seats, chairs and
consoles were built on bigger lines than they need while a line for small pieces existed. Planned, `WorksPlanner.OvenScore` adds, for
each size tier an oven is over the smallest (`ConstructBakeOven.SizeTier`: two a `MakerRoutes.Ovens` size class, the lower one a bed
shorter than 60% of its class's length, as the small-parts cell's 3 x 4 oven is under the 20 x 6 m line ovens), the Planner Console's
**Keep big lines** seconds (`PlannerSettings.KeepBigSeconds`, `CfgKey.Threshold`, 0 to 600, default 240; the default with no console).
Only ovens that take a kit are scored, so it goes to the smallest that does unless that line is that much busier; among alike ovens the
one whose line finishes it soonest, so they share the work. 0 is step 3's rule.

Works II and the frigate, planned, 3,000 s, before the cell had feeds: 240 s 169, 165, 107 of 364; 0 s 158, 128, 107 (runs vary
widely: a run where one small line stalls early ends near 107 either way). The small-parts cell's Extruders were fed steel only, so it
was refused nearly every small kit (couches, consoles, lockers, crates and RCS kits each have a rubber or concrete piece: "nothing on
the line ... makes"), and the small kits went to the small lines.

After the cell's rubber and concrete feeds (PR #959), same run: 240 s 166, 166; 0 s 175, 165. The cell bakes 64 to 67 kits either way
and the two small lines 27 to 29 each, so with the cell fed, size alone already sends small kits to it and the setting changes little
here; it matters where a small line is busy or stalled. One 0 s run sent 25 kits to big oven 3941 against 13 and ended at 175.

### A stalled station asks again (2026-12-01)

Sean saw Works II's line 8 station stand at 6 of 11 on a Docking Clamp Medium kit, waiting for 5 Circuit Boards "queued at a linked
machine". Headless (`--station-check "Zero Day Works II" --build "Zero Day Frigate" --dies --planner --seconds 2400`) the same station
stood at 3 of 11: the order still counted its boards as asked, but no press held a line for them any more, so nothing would ever come
and nothing asked again. Which maker an order goes to is a separate fix; this is the fallback for any order whose ask has died.

`ConstructCraftingStall` (called at the end of each order's terminal step, Building Stations only) keeps a fold of what the order and
its chain have made, have riding and have claimed. When that hasn't moved for 3 minutes (`StallSteps`) and the ask is dead (the lines of that kind left on
the station's machines are fewer than every open order of the kind counts as asked, nothing of it rides or waits at a lifter's pick,
and nothing comes from a linked network) or one of its own makers stands stuck (a fault, or blocked; no power stops everything alike),
its chained inputs and unstarted lines are taken back and it is asked afresh, passing over a stuck maker
once (`CraftOrder.Avoid`). An order waiting its turn behind a busy machine, or a kit in an oven's need order, is never asked again: a
first version that re-asked on time alone took the frigate from 183 to 148 fitted. Guards: nothing is re-asked while anything is sent,
riding or claimed for it; at most `MaxReasks` (2) re-asks until a part comes; after that the order gives up, the station's note starts
`stuck: ` and the Planner Console's Lines and Map tabs show the station red. A re-ask may leave a spare small part or two (Sean
accepted that). Each re-ask and give-up logs a `[stall]` line.
