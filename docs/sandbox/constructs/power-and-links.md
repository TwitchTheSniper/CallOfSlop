# Power and links

Covers links between constructs and power, routed links, world links. Part of the construct guide: index in ../CONSTRUCTS.md.

## Links between constructs and power (milestone 3)

Board item dev-sandbox-m3, part 3 of 4 (the developer approved it 2026-10-29). Code: `Source/Constructs/ConstructLinks.cs`
(couplings, wires between constructs), `Source/Constructs/ConstructPower.cs` (the electrical system), the coupling rows
and joint reactions in `ConstructPhysics.cs`.

### Couplings: hitches and chains

- A **hitch** part (`"role": "hitch"`, a `"hitch"` block: `kind` `ball`, `eye` or `hook`, `at` the coupling point in
  the part's frame, and for a hook its `chain` in metres) couples to a hitch on **another** construct: a ball or a hook
  to an eye. Shipped: **Tow Hitch** (a tow ball on a crossbar), **Tow Eye** (a drawbar's eye), **Chain Hook** (2.5 m of
  chain) and **Wrecking Ball** (450 kg with an eye on top).
- **Coupling and uncoupling**: with the **attach tool** out, F on a hitch couples it to the nearest free hitch that fits (a
  ball's point within 0.6 m of an eye's; a hook's eye within its chain and 0.3 m) or uncouples it. Bare hands or another
  tool: "take out the attach tool (3) to couple or uncouple". A coupling also goes when either hitch is **shot off** or
  wrecked, when its parts end up on one construct, or when the two are torn more than 1.5 m apart (a teleport, a blast).
- **A tow ball is a free pivot**: three rows in the contact solve (one per axis) hold the two coupling points together,
  pushing either way (no friction), so the trailer turns any way about the ball and can't come off it. **A chain** is one
  row along the line between the points that only pulls (the ball swings and drops, but never further than the chain).
  Each side moves its body and every joint up its hitch's chain, like a contact, so a chain hook on a turret's arm works.
  Coupled constructs still collide everywhere except within 0.7 m of the hitch points.
- A towed construct (coupled to one that is driving) lets go of its **parking brake**; coupled constructs wake each
  other when one moves. Couplings name their parts by a stable tag (`CPart.Tag`), so they survive other parts coming off
  either side (salvage, a split).
- The chain is drawn as links along a curve that sags when it is slack; a tow ball shows a pin.

### Ropes and springs

Free constraints between any two points, tied with the **attach tool** (the old attach tool; its code name is still `ConstructTool.Welder`, byte unchanged): its ring has **Rope** and **Spring** at the two ends, with Socket attach, the default, straight out from the tool. The attach tool joins pieces; the linking tool links what is already placed. Code: `Source/Constructs/ConstructConnectors.cs` (the list, the tick, the solver rows), `ConstructEditsConnectors.cs` (the server's checks), `Source/App/Program.SandboxConnectors.cs` (the tool), `Source/Render/ConnectorRender.cs`, `Source/UI/UiSandboxConnector.cs`.

- **Using it.** LMB picks the first point on any construct, wreck, loose body or the world (terrain, map geometry); walk if you like (up to 120 m); LMB picks the second. A ghost line runs to the crosshair, green, or red with the reason, and the HUD line gives its length, size and survival cost. RMB or Esc cancels. With nothing held, RMB at a line takes it off. R steps the size: by the parts at its ends, S, M, L, XL. The **configure tool** on a line opens its panel (length; strength or stiffness and damping); the **remover**'s LMB deletes one at once.
- **Rope.** Its ends stay within its length (new: the gap + 2% + 5 cm); below that it is slack and doesn't push. A one-sided row in the contact solve, the coupling chain's row, warm started, each side moving its body and every joint up its part's chain. Over its rating (smoothed: a quarter of each tick's pull, so one jerk counts but one tick's noise doesn't) it **snaps**: both halves whip back to their ends, with a crack, fibres and a word to the players near. Nothing else damages it. A rope has no weight, doesn't touch anything along its length, and isn't shot through.
- **Spring.** Pushes and pulls to a rest length (new: the gap) with a stiffness (N/m) and a damping (N s/m; new: 30% of critical for what it held when fitted). An implicit soft row, `ConstructFlex.FlexPrep`'s sum on two points, so no stiffness can blow it up. **Stiffness 0 is a plain damper** (it draws as two tubes): no kind of its own. A spring doesn't snap.
- **Sizes.** S, M, L, XL: rope 1.5, 6, 25, 120 t; spring 15, 60, 250, 1200 kN/m. By default the smaller end part's biggest side picks it (up to 0.6, 1.5, 4 m). The panel can set a rope weaker, or in creative up to 20 times stronger. The size itself is fixed once tied.
- **Cost.** Creative: free. Survival: from what you carry, then your beacon's network, no Build Station: **wood** for a rope, 1 unit a metre times 1, 2, 4, 8 by size, rounded up; **metal** for a spring, 2 a metre of its rest length, times the same. Short of it, the refusal says so as a look line (`Rope: 12 wood - you reach 5`). Lengthening a rope in the panel pays for the new metres. Nothing comes back when one is taken off: a rope is used up. A pasted one is free (a clip's cost is its parts).
- **Storage.** One list on the world (`ConstructWorld.Connectors`, 1024 at most, grown as used), whether its ends are on two bodies, one body across a joint, or a body and the world. It is never a segment. Ends name their parts by `CPart.Tag` with the point in the part's own frame, so a rope survives other parts coming off, splits, joins and moves. It goes when an end's part goes or is wrecked (a tie made to a part already wrecked stays), when it is pulled 6 m past its length, or when the ground under a world end goes (one end a tick is checked). Both points on one rigid piece is refused (a joint must lie between them). World saves: section `Connectors`. Blueprints and selector copies: `"connectors"`, when both ends are in the selection; world ends stay behind.
- **Wire.** `CBodyKind.Connectors`: the whole list (a joiner, after the bodies; a big change), or a patch of those made or changed (renumbered parts) and the ids gone; u16 part indices. `CActKind.Connector` new, delete, set. `CFireKind.ConnectorSnap` carries both ends. Clients draw from the list; the pull isn't sent, so taut or slack is worked out from the distance.
- **Waking.** A taut rope or any spring wakes a sleeping body when the other end moves (a body, or an end carried by a joint), and both ends are simulated together in a big world. A sleeping or anchored body is a fixed point to the row.

**Tool or parts.** Both exist. The tool gives the free constraints: any two points, any length, no sockets, no 40-odd part files by size and length, and it reaches the world; its costs are that it is not a thing you can place in a catalogue, attach, shoot or see the mass of. Dedicated parts (`feat/linear-joints`: sliders, electric and shaft actuators, rails, and Pistons) are for guided and powered motion, which needs a socket, an axis, a segment and a motor. A rope or spring gives none of those: it is a row between two bodies, so it can't guide anything along a line, and powered travel stays with the parts.

### Hydraulics

`Source/Constructs/ConstructHydraulics.cs`, the ram row in `ConstructConnectors.cs`, parts from the part kit's `--gen-parts hydraulics_parts` (`Constructs/Parts/Hydraulics`).

- **Cylinder.** The attach tool's fifth ring option. Like the Spring: click two points; R cycles the size (electric S to XL, then hydraulic S to XL). A `ConnectorKind.Cylinder` pinned on ball ends, with a capped two-way row in the contact solve, so it drives hinges as a real linkage (the rope's one-body path across a joint). Its A end stands on a tool-made **head** part (`toolOnly`: never in the inventory or the Assemblers), freeform-welded at the first point, which carries the ports: that gives it hoses, health and a place in blueprints, saves and joins with no new format. `Stiffness` holds its shortest length, `Damping` its longest, `Rating` its most force, `Length` what it is told to be, `RowForce` the force this tick (0: limp, no row). Cost: 4 times a rope's a metre, through `BulkPay`.
- **Electro-Hydraulic Cylinder.** The electric heads: self-contained, weak and slow. Power and a Set signal (0 to 1 of the stroke), nothing else.
- **Circuits.** No fluid simulation. A Hydraulic Pump, turned by a shaft or on power with none linked, charges a circuit of pipe links (decision: the pipe type with fluid oil, no new link type). `Solve` runs at 6 Hz (`Hz`) per construct: each pump has one pressure and one flow, each head traces pump, valve and hose (`Trace`). Force is pressure times area, capped by the head; speed is the head's share of the flow over its area, so ten cylinders on one pump go a tenth of the speed. A circuit stays on one construct: world links aren't traced. Nothing is held in the pipes: a shut valve holds what it holds with the pump stopped.
- **Cut hose.** The head goes `HoseCut`: `RowForce` 0, limp, and it sprays (a fire event). The wrench or attach tool repairs the hose as any link.
- **Engine load.** Work on the rods comes off the engine (`Construct.HydLoad`, in `ConstructDrillDrive.Carry` with the drills and rails), as displacement times the pressure the work asks; a head that can't move asks the full relief pressure. An engine held under 30% of that load for 2 s stalls, dead for 3 s (`StepStall`, and `DriveOn` is off meanwhile). A gearbox in the shaft trades speed for torque. A small pump doesn't stall the 260 N m Engine; a Medium pump against a stop stalls it and the V8.
- **Valves.** A valve's signal, -1 to 1, is how far it is open and which way. Lever Valve: the Analog Lever's handle, sprung to the middle, metered by how far you push; stack them side by side for a bank (each is one section). Digital Valve Block: a `scale` logic part driven by data, from a seat's Input Reader or any logic.
- **Cost of nothing.** A construct with no hydraulics has empty lists: `StepHydraulics` skips it, and `Solve` allocates nothing.

### Cable alignment

Three things keep links tidy.

- **Beside.** The auto-router's lattice has planes one link-width off every existing run (`RunBox`: the two radii and `LoomGap`), and a run there costs half (`BesideFactor`, against 0.8 along a surface), so a new link lies beside an old one when that isn't much further. Tray lanes get the same discount.
- **The Loom.** A mode on the linking tool's ring. LMB picks links on one construct (2 to 12; LMB again drops one), R goes on to the run, LMB lays its points (each square to the last; Free routing lets it go any way), R lays them; RMB steps back. `ConstructRoutes.LoomPlanFor` runs on the client for the preview and on the server for the edit (`CActKind.Loom`): the links lie across the run one link-width apart, in the order their ends come so they don't cross, every bend mitred so the spacing holds round it. Each link joins the run from its own end, straight when the path rule passes, otherwise square; a link whose ends sit the other way round runs the bundle backwards. All of them pass the one path rule, or none changes. A shaft can't be bundled, and a link with branches off it is refused. New segments are at full health, as with Re-route.
- **Cable Trays and Clamps** (`ConstructTrays.cs`, a part's `tray` block). A node set on one snaps to its nearest lane, the auto-router prefers lanes, and `ConstructRoutes.Damage` takes off up to 80% (`Shield`) by how much of the segment lies in a guard. A clamp is short but guards a metre of run. A construct with none costs nothing.

### Wires between constructs

- The linking tool now wires **into another construct**: fire on an output, then on an input of any construct within
  **12 m** (part centre to part centre). The same rules as a wire inside one construct ("those are already wired", a
  part's input limit counts both kinds), and "an input reader reads a seat of its own construct". Aim on a part cuts
  its wires of both kinds. A wire between constructs carries its source's value from **last tick**, like every wire.
- It **breaks** when either part is gone or wrecked, or when the parts are more than 12 m apart (a towed trailer driven
  off, a wall button's post carried away). Drawn with the linking tool out, orange while off.
- A map can wire its starting constructs (below): the yard's **Wall Button** runs the **Motor Gate**.

### Power

- A construct with a **Battery** part (`"battery": {"capacity": kJ}`; it comes charged, 300 kJ) is **electrical**: its
  electrical parts work only while a **working battery's links reach them** (the frame is the circuit: a wrecked part
  breaks it, so shooting the battery or the beam between cuts the power) and the batteries have charge. Electrical
  parts: every logic part (with no power they put out 0), every moving joint's motor except steering pivots (a motor
  with no power lets go: a lift sinks, a motor gate hangs loose), and anything with a `"power"` draw.
- **The draw** (watts, `"power"` in a part file): a part draws while its signal is on (lamps 60 W, horns 120 W, other
  logic parts 2 W); a motor draws 10 W while it moves plus its work (torque times speed) over 0.8. `Construct.PowerUse`
  is last tick's total. A flat battery comes back on at 0.2 kJ (no flicker at empty).
- **The engine needs the starter**: asked to go (the driver's throttle, or a signal into it) an electrical construct's
  engine takes 2.5 kJ to start (the engine must be on the battery's circuit); flat: "It won't start: the battery is flat".
  It runs until nobody asks it to. An **Alternator** touching the engine charges the batteries while it runs (1.5 kW); a
  **Generator Head** on its shaft makes it a power plant ([Engine generators](#engine-generators)).
- **Optional per map** (decision): a construct without a battery runs as milestone 2 did (nothing needs power), so every
  earlier blueprint keeps working; a map's `"power": "required"` makes every construct electrical (no battery: no logic,
  no motors, no start). The Wired Buggy (battery, alternator, charge gauge), the Motor Gate (battery, charge gauge) and
  the Lamp Post carry batteries; the Buggy, Gate, Lift and Turret don't.
- The **HUD** while driving shows the gear and the charge ("charge 84%", "(flat)", "engine off"); the look line shows a
  battery's charge and "(no power)" on an electrical part without it.
- Construct guns don't draw power (yet): a gun part could, by giving it a `"power"` draw and checking
  `ConstructPower.On(construct, part)`.

**Capacitor Banks** (docs/sandbox/design/ship-works.md 8) are a pool of their own beside the batteries (`Construct.Cap`): energy guns (`gun.energy`: railguns, lasers) fire from them only, never from batteries (Karl, 2026-11-17). The circuit refills the working banks it reaches at their `capacitor.rate`, out of the batteries, as a draw, never taking the last quarter of the batteries (`ConstructPower.CapReserve`: then they fill only as fast as the plants make power); a broken bank takes its share of the charge. The pool rides the pose as a byte (protocol 331).

### Engine generators

A fuelled engine as a station's or a base's power plant (the user, 2026-11-17; notes in docs/sandbox/design/engine-generators-notes.md). Code:
`Source/Constructs/ConstructGenset.cs`; parts `Constructs/Parts/EngineGenerators`, written by the part kit (`--gen-parts generator_heads`,
`Source/PartKit/Generators/GeneratorHeadParts.cs`).

- **Generator Heads** (role `generator` with `"shaft"`: its efficiency; `"fuel": "none"`): Small 150 kW (90%), Medium 400 kW (92%), Large 1 MW
  (94%), Huge 4 MW (95%), one for each Engine Kit preset. A head is a power plant an engine turns through its **Drive in**: bolted on a
  modular engine's flywheel output (its `drive` socket on the flywheel's `+z`), or at the end of a drive shaft from a flywheel, gearbox or power
  take-off (found with the drills' shaft feeds, `ConstructDrillDrive`). Every head's shaft stands 0.5 m over its feet, so a Small-piece
  engine on it clears the floor. It makes the body electrical and holds a little (twice its kW in kJ), like any plant.
- **What it gives**: the heads' rating, or the engine's power at its peak times their efficiency (times the shaft's own losses) times 0.95
  (`Headroom`, the governor's margin), whichever is less (`Construct.GenMax`). Measured (`--genset-run`): a 120 kW engine gives 102.6 kW,
  307 kW gives 268.5, 800 gives 714, 2966 gives 2677.
- **Burn follows load.** The head follows what the circuit asks (the draw, plus what the batteries lack), up over its `spool` (2 to 6 s)
  and only as fast as the engine carries it. It asks the engine for that power: the engine is governed to an rpm that rises with the
  demand and the throttle that carries the head's torque, and burns by that load (`ConstructDrive.Burn`: the head's torque is carried like
  a drill's, `Construct.GenLoad`). 1.2 to 1.85 l a kWh at full load, 1.7 to 2.7 at a fifth or half (it idles part of the burn).
- **Start and stop.** A stopped set starts when the batteries fall under half, or the draw would flatten them within 60 s; with the
  batteries full and the draw under 2% of what it gives for 20 s it stops (`StartBelow`, `StartSeconds`, `IdleStop`). The batteries carry
  the gap while it starts and spools. A big engine needs its starter and a charged battery ("won't start" otherwise).
- **Overload**: a draw past what it gives says "overloaded" and the batteries run down; an engine that can't carry the head (another load
  on the shaft, a misfiring cylinder) sheds load rather than be pulled down (`KeepUp`). No heat: modular engines don't overheat.
- **Fuel**: the engine's own (a tank touching it or piped to its Fuel in, fuel lines, hoses, the logistics' fuel deliveries): dry, it
  stops ("no fuel"); filled, it starts again on the next demand.
- **Its run input** (a wire) holds it off. **Its output** (the part's Data out) is its load, 0 to 1 (`GenOut / GenMax`), for a gauge or logic.
- **On a vehicle**: the set governs only an engine nobody drives and with no driven wheels; on a vehicle the head takes its load off what the
  driver's throttle turns (an alternator that follows the circuit). One engine a body (the first that runs), so one set a body.
- **The look line** (host and joined client): "Small Generator Head: 20.5 of 102.6 kW, draw 20.5 kW, 2734 rpm, fuel 149 l", then why not
  ("standby: starts when the batteries run down", "no fuel", "won't start", "overloaded", "held off by its run wire", "no engine").
- **Sound**: the engine's (its rpm and load ride every pose), so a set is quiet in standby and labours with the load; a head doesn't
  hum as a reactor does (`MachineSounds.Hums` leaves heads out). The stacks smoke with the head's load.
- **Network (protocol 339)**: the pose's plant block gains a byte of `GenState` and, with a set, f32 what it can give, a byte of its
  output's share and a byte of the draw (0 to twice what it gives). Nothing is saved: the set's state comes back from the batteries and the
  demand on the first tick after a load.

### Modular reactor stacks

A ship's reactor built the way an engine train is (Sean, 2026-12-02: the "Modular Ship Reactors" page, brief D). Code:
`Source/Constructs/ConstructReactor.cs`; parts `Constructs/Parts/ReactorKit`, written by the part kit (`--gen-parts reactor_kit`,
`Source/PartKit/Generators/ReactorKitParts.cs`); a part file's `"reactorPiece": {"kind", "rating", "bore"}`.

- **Pieces** in three bores, S (1.0 m across), M (1.5 m) and L (2.4 m), welded front to back; pieces of one bore welded together are
  a stack (at most 16 pieces, 8 stacks a body). Each stands on a deck by its small "bottom" socket.
  - **Core Segment**: the burn, 1.5 MW for each metre of length times diameter squared: 1.5 MW (S), 5.06 (M), 20.7 (L). Both its ends
    must be welded to pieces of its stack, or the stack won't light ("a core's end is open").
  - **End Dome**: closes a stack's hot end.
  - **Reactor Injector**: every stack needs one, fed with fuel (a pipe to its Fuel in, a tank welded on, a design's plumbed tanks).
    A stack burns 0.025 L/s for each MW it gives.
  - **Turbine Section** with an **Alternator Section**: turn the core's rating to power (the less of the two counts); spools in 8 s.
  - **Direct Converter**: turns two thirds of a core's rating for its size, follows the load at once (0.5 s).
  - **Reactor Exchanger**: carries the stack's rating into the body's heat loop (`ConstructShipHeat.cs`, Hull Radiators shed it). With
    none the stack holds at a tenth of what its cores make (what it sheds by itself). Its "left" and "right" side mounts (small
    sockets) take a Hull Radiator each: an outboard pod's wings.
  - **Coolant Pump**: a Hull Radiator further than 20 m (`ConstructShipHeat.PumpReach`) from every working Reactor Exchanger sheds
    only while a working Coolant Pump is aboard; its look line says so ("sheds nothing: over 20 m ..."). A body with no exchanger
    keeps every radiator.
- **Steam pipes** join stacks into one plant (the page's layouts B and C): a pipe from a Core Segment's "Steam out" (on its top) to a
  Turbine Section's or a Direct Converter's "Steam in" in another stack; several pipes may end at one Steam in. A plant gives what
  each stack turns of its own cores' heat, plus nine tenths (`ConstructReactor.SteamCarry`) of the heat its stacks can't turn
  themselves on the turners that have room, capped by what all its exchangers carry. It lights as one (an injector, a core, every
  core closed and something that turns anywhere in it). Its first stack is its head: it holds the plant's sums and runs it, and the
  look line of any piece reads "2 stacks on steam pipes: ...". So a twin loop (two cores, one turbine pair, the second core's steam
  to a second leg) gives 1.9 cores, and a cluster (two core stacks piped into one stack of two turbine pairs) 1.8.
- **Tower** (layout D): an End Dome's "foot" socket (small, on a pad round its vent boss) stands a stack upright on a deck.
- **Outboard pod** (layout E): a stack on a pylon, its radiators on the exchanger's side mounts, or further out with a Coolant Pump.
- **Hot Tap** (layout F; S, M, L, a piece welded into a stack like the others): a pipe from its "Steam out" (the valve box on its top)
  to a drive's "Steam in" (a boss on top of each Drive Core and the Reaction Chamber XS) gives that drive the tap's rating (half a core
  of its size) of the plant's heat. That heat is taken out of what the plant turns (`CStack.Tapped`; the look line says "taps X MW to a
  drive"), whether or not the drive runs. While the plant is fed and not shut down (whether or not the circuit asks it for power),
  the drive burns 30% less above half its thrust
  (`ConstructReactor.TapBurn`, `TapSaving`, `TapFrom`), and the plant burns fuel for the tapped heat on the ticks it is drawn, as for
  power (an XS drive at full saves about 0.14 l/s; an S tap costs about 0.02). Found at a rebuild: `CWorksHead.Tap` (`TapInto`, after
  the works' train functions), copied to the thruster's `Tap`. A tap with no pipe, or piped to anything else, takes nothing.
- **Run add-ons** (brief D, 2026-12-03: the page's "Add-ons that change how it runs"; S, M, L, each one piece welded into a stack like
  the others, read for the whole plant; first figures in `ConstructReactor`; rows after the Hot Tap's):
  - **Governor**: a dial (CfgKey.Strength, -100 to 100%, or a wire -1 to 1 into it) from Economy, 80% of the plant's output at 70% of
    the fuel for it, to Power, 110% at 130% (over its rating: Power is the one way past the three sums).
  - **Surge Ring**: while its wire is on and the plant is lit, 25% more at twice the fuel, for up to 20 s; spent, the plant is held to
    90% for 40 s while it recovers (as an engine's Reheat Ring). `CStack.SurgeUsed`, `SurgeSpent` (the server's).
  - **Confinement Sleeve**: its rating (30% of a core of its bore) more heat in the cores, for the turners to use if they have room;
    it takes 5% of what the plant gives for each one (`SleeveDraw`).
  - **Capacitor Tap**: the plant runs up to its rating (half a core) over what the circuit draws and puts it straight into the ship's
    Capacitor Banks, past their own refill rate, before the batteries' recharge. Fuel and heat as for power.
  - **Start Cell**: a **cold start** (after a scram with no Scram Valve, or a burst) now takes 200 kJ of the ship's charge for each MW
    its cores make (`ColdStartKjPerMw`: S 300 kJ, L 4 MJ; at most half of what its batteries hold) when its timer runs out. With too
    little it starts slowly on its own heat, 120 s more (`FlatStart`), and lights at once if charge or a ready cell comes first:
    "SCRAMMED: no charge for a cold start: lights slowly in N s" (an event too; the pose's state byte carries 0x80 for it, protocol
    571). So a ship whose batteries go flat in a scram is slow to relight, never dark for good. A ready Start Cell lights it with no
    charge, then recharges over 5 minutes (a burst breaks its cells with the rest of the stack: they work once mended). A Scram
    Valve's relight is warm and needs nothing; a body with no circuit or no battery needs nothing.
  - **Heat Sink**: 90 s of its rating (a core of its bore) more in the heat loop's store, on a plant with an exchanger.
  - **Core Fuel Buffer**: a lit plant runs on 15 s after its fuel is cut (a shot line, an empty tank), burning nothing; it fills again
    while fed. Each one adds. A cold plant never lights on it. (It also keeps a critical core's alarm running 15 s after its fuel is cut.)
  - **Core Armour**: each one takes 15 off every hit on its plant's Core Segments (`ConstructWorks.ArmourOf`), and with any fitted a
    burst's blast is halved.
  - **Reactor Sensor Ring**: four data outputs, the plant's level (%), the ship's heat store (%), its worst core's health (%) and its
    state (0 runs, 1 scrammed, 2 critical), whole numbers read by the logic tick (`ConstructReactor.SensorPort`).
- **What it gives** (one stack) is the least of what its cores make, its converters turn and its exchangers carry. It is a power plant on the
  body's circuit (`ConstructPlant.Step`): it follows what the circuit asks (the draw and what the batteries lack), so a body needs a
  battery as with any plant. A piece broken to "disabled" drops out of its sum.
- **Heat**: a stack with an exchanger puts 1 MW of heat in the loop for each MW it gives, on any body (a hand-built one too); its pieces
  add 2 MJ each to the loop's store. Too few radiators fill the store and cut it back to what they shed.
- **The look line** (host and joined client, from the parts alone): "Core Segment M: makes 5.06, turns 5.06, carries 5.06 MW - gives up
  to 5.06 MW, 100% of the ship's plants", or why it can't light.
- **Network (protocol 563)**: stacks are rebuilt from the parts on each peer; a body with a stack carries the plants' share in its pose
  (as plants do), so a joined client's look line reads it. Nothing is saved: the level comes back from the circuit after a load. No hum
  yet (the machine and engine sounds walk plant parts only).
- **Check**: `--reactor-check [--size S|M|L] [--seconds N]` builds twenty-two cases headless (turbine with radiators, the same with none,
  a converter, no exchanger, an open core end, no injector; then a twin loop, a cluster, a tower, a pod with wing radiators, and
  radiators past the pump's reach without and with a Coolant Pump; the run add-ons: a Confinement Sleeve, a Governor at Economy and at
  Power, a Surge Ring held on, a Heat Sink, a Core Fuel Buffer with its fuel cut, a Capacitor Tap filling an emptied bank, a Shaft
  Take-off turning a Hydraulic Pump at half its rating then twice it, a Baffle; and a Hot Tap piped to an XS drive on a Hull Mount), fuels and runs each against its rating, and checks the fuel
  burnt and a joined client's copy. `--reactor-check --damage [--size S|M|L]` hurts, mends and destroys a stack's core with and without a Scram
  Valve and a Control Collar (ten cases: scram and relight, cold start, forced to critical and burst, the valve tripping, the Force
  taken off, destroyed while lit, destroyed while scrammed; a cold start waiting for charge, a Start Cell lighting it, Core Armour) and reads a joined client's copy of a critical stack.
- **Damage: scram, relight and burst** (Sean, 2026-12-02: "a combination of scramming and relighting the reactor, and if it's damaged
  sufficiently, it can explode"; the page's bands, first figures in `ConstructReactor`). A stack reads its worst working core's health:
  - **Scram**: lit and under 60%, it shuts down at once (output 0). It relights 30 s later with a **Scram Valve** in the stack, 60 s (a
    cold start) without, and only once its cores are mended over 60%.
  - **Forced relight**: a **Control Collar**'s Force relight setting (CfgKey.Latched) runs a hurt core anyway (and counts the relight
    down while hurt). Lit and forced under 25% with no valve it goes **critical**: a 20 s alarm (the look line counts it down), then it
    **bursts**. A Scram Valve trips it by itself; taking the Force off shuts it down (a cold start); a cut fuel line puts it out.
  - **Destroyed outright while lit** (`ConstructWorld.DamagePart`: a core at 0): it bursts at once. A scrammed or unlit core never bursts.
  - **Burst**: a blast by the fuel blasts' table (`Constructs/FuelBlasts.json`) of 40 energy-litres for each MW of its cores' rating
    (S about 4.4 m, M 6.3 m, L 9.9 m), at its cores' middle, a tick later; every piece of the stack is broken to disabled, and it stands
    scrammed from cold. The world's events say each scram, alarm, relight and burst.
  - The state is the server's (`ConstructReactor.StepDamage` in the power step, `After` for events and bursts). **Network (protocol
    564)**: the plants' block carries a count of stacks and each one's state and timer, so a joined client's look line reads it. Not
    saved: a loaded stack starts lit-ready and scrams again on its first step if its cores are still hurt.
  - Not yet: a "run" wire on the Control Collar, the white glow and the alarm on panels and in sound.
- **The Reactor Designer** (Sean, 2026-12-02: "its own reactor design screen and hand building"; 2026-12-03). Code:
  `Source/Constructs/ReactorDesign.cs` (the design, its blueprint, read back from a blueprint or a standing stack, and
  `ReactorDesignCheck`), `Source/UI/UiReactorDesigner.cs`, `Source/App/Program.SandboxReactorDesigner.cs`.
  - **Opened** with the use key at a **Reactor Designer Console** (the Weapon Designer Console's desk with a teal screen, Workbenches;
    `"reactorDesigner": true`, ShipDockParts.cs) on the design last drawn, or at **any piece of a stack** standing in the world, on its
    whole plant (`ReactorDesign.FromBody`: every stack steam pipes join to it, each walked from its welds, the pipes, the Hull Radiators
    on its exchangers and whether it stands upright; a stack that branches says so). It closes on Esc, a reset, death
    and 6 m away. Built self-contained, so it can later become a Ship Designer tab or a pop-out from a placed piece.
  - **Laid out as the Weapon Designer**: the bore (S, M, L) and the seven pieces and thirteen add-ons (Scram Valve, Control Collar, Coolant Pump, Hot Tap and the run add-ons) on the left, dragged onto the stack or double-clicked
    onto its front (before an End Dome that closes it); the stack in 3D in the middle (`WeaponPreview`, through `IPreviewDesign`) and
    under it a row of its stacks (up to `ReactorDesign.MaxStacks`, 4: one picked, "+ Stack", "Take away") and a strip of the picked
    stack's pieces from back to front, each as long as the piece, dragged to move, right-clicked to take off, a white mark where a steam
    pipe ends; on the right what it gives, the three sums with the one (or the tie) that holds it back in amber, fuel and heat at full,
    the Hull Radiators to shed that heat in space, length and mass, hints, the layout, and the order to weld it by hand. Undo and Redo
    (Ctrl+Z, Ctrl+Y).
  - **Layouts** (the page's B to E): **steam pipes** listed with an X and added from two pickers (a Core Segment, any stack; a Turbine
    Section or Direct Converter in another), kept on their pieces when pieces move and dropped with a piece or stack taken away
    (`ReactorDesign.Insert/RemoveAt/Move/RemoveStack`, `Tidy`); **Upright on the End Domes' feet** (D, every stack needs a dome at its
    back and takes no wing radiators); **radiators on the picked stack's exchanger**, 0 to 2 Hull Radiators on its first Reactor
    Exchanger's "right" then "left" mount (E). One lying stack is a blueprint by itself; two or more, or an upright one, stand on the
    smallest **Steel Floor Panel** (8x8 m, then 16x16 m) they fit on side by side (`ReactorDesign.Place`: each stack on the first top
    socket clear of the last by its width and wings), since a blueprint is one body and a steam pipe joins parts of one body; in a ship
    the stacks stand on its own deck instead. Stacks no pipe joins run as plants of their own: the numbers add them up and say so.
  - **The numbers** are the stack's own: the design is built in a scratch world (`ConstructBuild.Build`) and its `CStack` read, so the
    designer and the game never disagree. An End Dome goes only at an end (it has no back): the designer refuses one in the middle.
  - **Keep in my blueprints** writes it as a player blueprint (a held spawn in Creative); its description starts with
    `ReactorDesign.Marker`, which "Start from" lists beside ten ready designs (Turbine S, Direct S, Turbine M, Twin Core M, Turbine L;
    then the layouts Twin Loop M, Cluster S, Tower S, Outboard Pod S, Hot Tap S). The designer has no drives, so a Hot Tap's numbers
    are the plant's before it is piped; a note says how much its taps take once piped to a drive.
    **Send to works** (at a console only) sends it to the nearest Building Station with a count, as the Weapon Designer Console does
    (`Game.SandboxPlanBlueprintSend`; protocol 565 for the console part).
  - **Check**: `--reactor-design [--write DIR]` runs each ready design's numbers against the rule (a twin loop 1.9 cores, a cluster
    1.8), reads its blueprint back from its text and from each piece of the body it builds, and tries the refusals and hints on a few
    bad stacks and layouts; `--write DIR` also writes each ready design's blueprint there, to spawn one in a window run.
- **On a Ship Designer ship**: the Ship reactor piece takes any of these designs, ready or kept, and is built as its stacks on the
  room's floor (SHIP-DESIGNER.md "Ship reactor").
- **Shaft Take-off** (2026-12-03; S, M, L, rating half a core of its bore: S 0.75 MW, L 10.4 MW): welded into a stack with a Turbine
  Section, its Drive out (a port socket on its side gearbox) takes a shaft link to drills, hydraulic pumps and shaft rails. On a body
  with **no engine** the drive line starts from the first working take-off with something on it (`Construct.ShaftReactor`,
  `ConstructDrillDrive.BuildReactorShaft`, the engine's own walk), and the plant turns it at 3000 rpm (`TakeOffRpm`, governed; a drill
  rated slower takes a reduction gearbox on the line) while it is lit: `ConstructPhysics.DriveAsked` reads `ReactorShaftLive`. The
  shaft's load (drills, pumps and rails at the shaft, N m, times its speed) is asked of the plant with the circuit's
  need, up to the take-off's rating; the shaft takes first and the Alternator gives the rest, and a load past the rating (or past what
  the plant gives) is carried at its share (`ShaftShare`, at least `MinCarry`), as an engine lugs. Fuel and heat go with the whole
  output; past the rating it lugs on with no stall (an engine's pumps stall it, `StepStall`; a reactor has no stall). A Direct
  Converter turns no shaft. A body with an engine keeps the engine's line. Only drills, pumps and shaft rails take the shaft: a
  rotor, a walker leg or a Generator Head needs an engine's throttle and gets no feed from a take-off. A joined client reads the
  take-off as turning while the pose says its plants give (look lines). Server state: the drill's and pump's stores carry what clients show.
- **Baffle** (2026-12-03; S, M, L, a long lagged piece): quiet running. Its plant runs at 70% (`BaffleOutput`, on its rating), and
  while every plant aboard that can light has one, other craft's radar sees the ship only at half its range (`Construct.Mark`,
  `BaffleMark`, read by `ConstructRadar.IsContact`: contacts, locks and a missile's radar target). The mark is the rebuild's, from the
  parts, so a joined client's scope agrees. Radar is the only sensor that reads it.
- The engine train's Fuel Filter, Fuel Selector and Bore Adapter have no reactor version: stacks have no breakdowns to filter, take
  fuel from every tank the pipe reaches, and are one bore throughout.

### Joint reactions

A joint's motion pushes back on the body it is mounted on: what the joint gained this tick (its speed against the last
tick's, in momentum: `_jVel0`, `_jReacted`), whatever gave it, the body takes back as a turn about the joint's axis or a
piston's push at its pivot. A turret swung hard rocks a light buggy; a turntable under a block hanging on a chain turns
the block the other way; a slider that hits its stop kicks the body. Steering pivots don't (they are the driver's hands
on a rack). `ConstructPhysics.JointReactions` turns it off (the self-test compares).

It is the motion, not the motor's push. A motor that only holds an arm up gains no motion, so it reacts nothing: that
weight is on the body already. Three details keep the books right for joints in series:

- The reaction goes through the whole body's inertia (`_invI`), because that is the body the joint's solve leaves
  unchanged. An arm heavier than the base it stands on stays stable; the base's inertia alone gave it momentum from nothing.
- A body's mass and centre are those of its rest pose, so `ArmWeight` adds the turn from each jointed piece's weight
  being somewhere else now, through what holds the body up last tick (`held`: ground, wheels, thrust; nothing in free fall).
- A body the physics gun holds takes neither: the beam carries the arm's weight and what swings on it, so the body isn't kicked against the beam's aim every tick.
- What a joint carries is posed joint by joint (`Construct.PoseCarried`, `SegNow`), so an elbow's bend moves the shoulder's load.
- What a joint turns has the inertia of its spread as well as its centre's swing (`SegSpin`, rest shape), so a beam centred on a
  turntable is as heavy to turn as it looks.

### Gears

A transmission may have `"transmission": {"gears": [ratios], "labels": [...], "gear": n}`. Since the drivetrain families
a ratio is a **reduction** (the engine turns that many times for each turn out, the lowest gear first) and the engine has
a torque curve and a limiter ([Drivetrain parts](drivetrain-and-engines.md#drivetrain-parts-the-families)); the shipped Transmission has three
(4.4, 3.0, 2.1; it starts in 2). The linking tool's R picks its gear; a signal wired in (one input) picks it instead
(1 the first gear, rounded; below 0.5 the R gear). The **Gear Selector** (logic kind `selector`) steps 1, 2, 3, 1... on
F or a rising input (an input reader on the driver's reload key makes a gear shift).

### More parts

**Bumper** (rubber-faced bar, armour 10, 500 health), **Fender** (a mudguard panel), **Speed Gauge**, **Fuel Gauge** and
**Charge Gauge** (logic sensors with a **dial**: `"dial": {"at", "face", "max"}` draws a needle swept 270 degrees by the
signal; the fuel and charge gauges put out 0 to 1, in hundredths), the **Gear Selector**, Battery, Alternator and the
hitches above. 12 new part files; 50 in all.

### The map's links and the yard

The `"sandbox"` section takes `"power": "optional" | "required"`, `"couplings": [{"hitch": [construct, step], "eye":
[construct, step]}]` (the second construct is moved so its eye meets the ball) and `"wires": [{"from": [construct,
step], "to": [construct, step]}]`, constructs by their index in `"constructs"` and parts by blueprint step. Construct
Yard adds a **Trailer** coupled to the Buggy (which now has a Tow Hitch), a **Wall Button** at (-6, -14) wired into the
Motor Gate's toggle, and a battery **Lamp Post** at (-13, -5) that lights while someone is within 6 m. (They are listed
after the weapons' constructs, so the map's couplings and wires name constructs 12, 13 and 14 and the Motor Gate, 3.)

### Self-test and pictures

The **Construct links and power** section (`Source/App/SelfTestConstructLinks.cs`): 16 bad hitch, battery, gauge, gear
and sandbox-section files refused for the right reason; the buggy tows the trailer 19 m in 3 s and round a 90 degree
turn with the coupling points within 1 cm; bare hands refused, the attach tool uncouples (the buggy drives off alone) and
couples again, the hitch shot off; a wrecking ball swings on its chain and never gets further than 2.5 m from the hook;
a wall button wired into the Motor Gate opens it, the wire's refusals, and the wire breaks when the button is carried
out of range; a flat battery stops the Motor Gate's motor, the wired buggy's lamps and its starter, a little charge
starts it and the alternator charges it, a shot battery cuts the power, and a map that requires power stops a buggy with
no battery; a turntable under a block hanging on the chain turns the block back (not with reactions off); gear 1 pulls
harder and tops out at 11.4 m/s while gear 3 goes faster, and a gear selector picks gears 1, 2, 3; the yard's trailer,
wall button wire and lamp post; a client's copy of the links, the charge and the gear, a truncated links packet
refused; no allocation in 120 ticks of all of it. "Constructs"' loopback also checks a client and a late joiner mirror
the couplings, the wires between constructs and the power.

### Choices made (the developer may change them)

1. Power is **optional per construct**: no battery means milestone 2's free power, unless the map says `"required"`.
2. The **frame is the circuit** (no wire parts): power reaches whatever a working battery's links reach.
3. Steering pivots and the engine's drive don't use the battery (only the starter does); a running engine charges only
   through an alternator touching it.
4. Wires between constructs reach **12 m**; couplings carry no power or signals.
5. Coupling is **instant** with the attach tool (F), not timed; a rigid coupling made up to 0.6 m apart pulls together.
6. A body's mass, centre and inertia use the rest pose, with `ArmWeight` for the weight's moment; so an arm reached out tips
   the body truly, while the body still turns about its rest centre and with its rest inertia.
7. Gears: three in the shipped transmission, the second as before; no reverse gear (S still reverses).

## Routed links (decision 20)

Board item dev-sandbox-routed-links-rl02 (the developer's design, 2026-10-30). Code: `Source/Constructs/ConstructRoutes.cs`
(the links, their rules, flow, damage, the wire format), `ConstructRoutesBuild.cs` (blueprints' `"links"`, the migration),
`ConstructEditsRoutes.cs` (the server's edits), `Source/App/Program.SandboxLinks.cs` (the linking tool on this PC),
`Source/UI/SandboxLinkWheel.cs` (the linking tool's options on the tool wheel's outer ring), `Source/Render/RouteRender.cs` (drawing them).

One routed-link system on the linking tool replaces the invisible wires and the Fuel Line part. A link is a polyline of
**nodes** from an **output** to an **input** on one construct, routed node by node over its surface, drawn by one
segment piece and one elbow piece per type (instanced), and simulated as a graph edge (never a physics body).

| Type | Look | Routing rule | Carries | Segment health |
| --- | --- | --- | --- | --- |
| Data | small flat cable | free | on/off and number signals (the logic's wires) | 20 |
| Power | larger flat cable, red stripe | free | electricity from a battery or alternator to anything that draws it | 40 |
| Pipe | round, a flange ring at each node, one neutral look | bends in 15 degree steps | fluids from tanks to engines | 80 |
| Drive shaft | round steel, a U joint at each bend | straight, at most 45 degrees a bend (and into a port), no corners (a gearbox does that), no bare junctions (a T gearbox does that), never across a joint (a U or CV joint device does that), except its end into a suspension's Drive in ([half shafts](drivetrain-and-engines.md#half-shafts)) | torque from engines, gearboxes, transfer parts and differentials, port to port, and into a Drill Module's Drive in | 250 |
| Chute | square duct with rims, a bellows across a moving joint ([Flexible chutes](joints-and-logic.md#flexible-chutes)) | bends in 45 degree steps | items between storage parts (a load of bulk or one stored part a second); a part may name its own chute ports (a Storage Volume's Chute in and Chute out, a Collar Hopper's Chute out, which takes nothing in) | 80 |

**Inclines and overpasses** (docs/sandbox/design/conveyor-inclines.md, the user's answer of 2026-11-17: the look and the laying
only). A chute's or a conveyor's change of grade alone (both segments in one upright plane, the same way along it, up to a right
angle) may be any angle (`ConstructRoutes.BendRule(type, from, to)`, `GradeOnly`); plan turns keep their steps. Such a node is drawn
as a vertical curve (`RouteCurves`: radius the larger of 1.5 m and three bed widths, a chute's 1.2 m, each curve at most 45% of
either segment; 2 to 80 degrees, so a flat-to-vertical corner keeps its elbow), and a riding piece is drawn following it
(`ConstructConveyor.Pose(..., drawn: true)`, `OnCurve`; the server's positions stay on the straight segments). Nothing about what a
link carries changes: its length, a piece's distance along it, the speed, gaps, junctions and every timing still come from the
straight segments between its nodes, and old links keep their nodes. While routing a chute or conveyor, Reload cycles the grade the
next node is snapped to (free in 5 degree steps, level, 20, 40; `ConstructRoutes.Grade`, back to free when the link ends), and the
HUD shows the next segment's grade. The auto-router tries a chute's or conveyor's straight way first, inclines included (user,
2026-11-19, below: "The straight way first"); a shorter link is only its geometry, and no transfer rule changed. **Trestles**, **Trestle Posts** (1 to 8 m)
and **Link Bridges** (4, 6, 8 m) carry links over an aisle (part kit `link_supports`; their Assembling rows go after every older
row, `Assembling.LateFolders`); their tops are saddles (a `tray` block), so a node snaps to a lane's centreline 0.12 m over the top.
`--factory-check` fails a factory whose chute or conveyor is under 2.4 m over its aisle or 4.5 m over its vehicle lane.

**One pipe** (decision 28): there is a single pipe and it carries any fluid (fuel, water, oil, steam...). There are no pipe
styles, no per-style radius or ratings (every pipe is 5 cm in radius) and no wrong-pipe failures: nothing weeps, burns,
bursts or makes an engine sputter because of what runs through it. It is drawn one neutral way, round with a flange ring
at each end of a section, so at every node (its colour is for the paint tool to change). Pipes still carry what the
source tank holds to the engines it feeds; a cut pipe still pours fuel out. Blueprints and saves from before the change
may still say `"style": "fuel"` (or water, oil, steam) on a pipe link: it is read and ignored, and the link loads as the
one pipe. Blueprints no longer write it. On the wire the type byte of a link is the type alone (protocol 98); the high
nibble that held the style is masked off when read.

**Routing** (the linking tool): Fire on a device (a picker of ALL its ports, every type, by name: "Fuel in", "Drive out"; the port picked gives the link's type; a one-port device gets a one-option picker too; [Link type from the port](flight.md#link-type-from-the-port-at01)); each
(**starting at an input**, Karl 2026-11-22: picking a free input, say a ramp's Toggle, keeps it and asks for the device the link
comes from; Fire on that, pick its output, and the end picker opens on the kept input with the route found, so a second control
for a device is two clicks on the device and one on the button; an event door takes four wires on each of its ports, which add up);
Fire places a node on the surface under the crosshair: off the surface by the link's radius, on the construct's 5 cm grid
along the surface, onto the straight line on from the last segment when close to it, lined up with a neighbouring link's
nodes, then turned to the type's angle rule. The preview shows the link so far and the next segment, red with the reason
when a rule is broken (too close, a node sinking into a part, a segment through a solid part, the bend, a span over
8 m between nodes). A link has no limit on its length: only each span has one (user, 2026-11-04). What is left is the
storage for nodes, 8,192 a construct (`MaxRouteNodes`, 65 km of link at full spans), and 8,192 in the world for world links. Fire on an input finishes it, by the route the game found ([Auto-routing](#routed-links-decision-20), below; a picker when it has several free ports, with the port nearest the crosshair highlighted so one more click confirms); Aim or Backspace takes
the last node off; Esc cancels. A straight data cable may still go into **another** construct's input (milestone 3's wire
between constructs). The server checks the whole link again (`ConstructRoutes.Check`). The player must be in reach of the input, the end clicked last,
and no longer of the output: a long link is laid by walking along it, placing nodes (through the Build Gantry's camera, its range counts as reach, for
laying a link and for the edit modes). The preview checks only the last segments as the crosshair moves (`PathRule`'s `checkFrom`), since the rest was
checked as it was laid; the server's check of the whole link runs once. Nothing in a link is read per tick by its length, and `ConstructRoutes.Ray` skips
16 segments at a time on one test when they are too far from the ray to touch it (`CRoute.RayRun`).

**Clipping grace and embedding** (board item dev-sandbox-link-clip-grace-lg01; `ConstructRoutes.PathRule`, the one rule
the server's `Check` and the client's preview both run). Along the first and last stretch of a link nothing clips it:
for `Grace(radius)` = 2 x the link's diameter + 10 cm (`GraceDiameters`, `GraceExtra`) from where it leaves its output
(or from its junction) and up to where it enters its input, nodes and segments ignore every part (the rail or frame a
device sits on too). The grace counts from where the link leaves the device's own boxes (`ExitAlong`; a port at a part's
centre would otherwise use it up inside the part), and the device itself stays exempt on its end segment as before.
Past the grace a link may sink up to `EmbedFraction` (60%) of its thickness into a part: its centreline may be
(2 x 0.6 - 1) = 0.2 x radius inside a surface (`EmbedDepth`). Nodes use a signed distance to the boxes
(`SignedDistance`, `NodeSinks`); segments test the centreline against each box shrunk by that depth (`SegmentBlocked`),
which is what lets a link turn round the outside of a corner. Nodes are still snapped onto the surface (decision 20).

**Hold to adjust** (lg01): when the preview is red, LMB doesn't drop the node: it freezes at the click and the adjust
mode starts. The game first searches along the surface normal (out 1 cm at a time up to 50 cm, then in down to the
embedding limit: `AdjustSearch`) and jumps to the nearest valid offset; while LMB is held the wheel moves it along that
normal (1 cm a notch, Ctrl 5 cm; not Shift, which is free routing) and the preview re-checks every step, red with the
reason or green. Letting go on green places the node; on red nothing is placed (RMB cancels too). The offset shows in cm
beside the crosshair, and the wheel neither swaps weapons nor turns the wheels meanwhile. The same works for the input
end (the last node before the input moves along the normal it was placed on, then the link finishes) and for the edit
mode's move node, whose preview is now checked with the server's rule (`CheckMove`) and goes red too. The node rules are
reusable `INodeRule`s (`OpenRule`, `ClosedRule`, `MoveRule`); nothing new goes on the wire.

**Free routing** (board item dev-sandbox-link-shift-free-ls01; `ConstructRoutes.ClickEnds`): while the **Free routing**
key is held (Left Shift by default, rebindable; it shares the key with Sprint, see `Keybinds.Overlap`), aiming at any
device places an ordinary node on its surface (the normal snap, grid, angle, grace and embedding rules) and never ends
the link, opens the port picker or branches, so a link can run along a device with a matching port or beside another
link. The device's highlight is hidden while it is held; the HUD line says "Left Shift: free routing (no port snap)".
Let go of it to end at an input. Before the first click it does nothing special. It keeps working while adjusting a
node, and a moved node may sit on a device either way. The server needs nothing new: a node on a device is a legal node.

**Auto-routing** (`Source/Constructs/ConstructAutoRoute.cs`, `RouteSearch`; `Source/App/Program.SandboxAutoRoute.cs`, the tool). With
an output picked, aiming at an input shows the whole route as a live ghost: blue while it is searched for, green when it fits,
red with the reason. One click confirms it (an input with one free port); an input with several ports opens the picker as
before, its ghost follows the port the pointer is on and a click there confirms. A click on a surface still drops a node, and
the router carries on from that node, so nodes clicked on the way are waypoints; aimed at a surface the straight line can't reach,
the ghost routes to that spot, and the click takes the route with the spot as its last node. Hold the Free routing key for the old
manual flow: straight segments only, no search. Hold to adjust is unchanged, and acts when no route was found. The look line says where it
stands in the usual form: `Pipe to Engine: route found, 5 nodes, 6.2 m - LMB: confirm`,
`Pipe to Engine: no route - no way round the parts - LMB a surface: place a node`.

- **The straight line comes first.** A straight link that fits is used as it is when it is a shaft's, under 75 cm, or square with the
  construct's axes. A longer diagonal goes to the router for a tidier square route, and comes back as the straight line
  only if no square route exists.
- **The straight way first** (chutes and conveyors into an input; user, 2026-11-19; `ConstructAutoRouteDirect.cs`, `RouteSearch.Direct`).
  Before the lattice, the router tries what a fitter lays by eye, fewest nodes first, then the shortest: one straight run (sloped
  where the heights differ: a grade change is free), one turn (where the way out meets the way in, or a 45 degree leg), two turns
  (out, across, in; or a climb, a level run and straight down into a port that faces up or a machine entered from above). A run
  leaves and enters a port within 45 degrees of its facing free, out of its side at the lattice's side price, never back into it;
  no candidate doubles back or narrows a conveyor's bed, a conveyor is never shorter than the longest piece its output makes (an
  Extruder's longest cut, else 1 m: production lesson 2026-11-13), slopes keep to the tool's grade snap (Level: none; 20 or 40
  degrees), and each passes the server's whole check. The first that passes is the route (at most 16 checks, run under the
  search's 2 ms a frame); only when none does is the lattice searched. A waypoint keeps the
  lattice's square arrival, and pipes and cables keep the lattice (they are fixed to structure). On the Production Showcase's
  port pairs (`--route-ends`) conveyor turns fell from 181 to 123 and length from 845 to 744 m, chutes from 190 to 97 turns.
- **Cables, pipes and chutes** search a lattice of box faces: the planes one link radius off each box, the two ends' planes and a stub off
  them (a Hanan grid: the shortest square route round axis-aligned boxes lies on it), thinned to at least 5 cm apart. Edges a box
  touches are marked in a grid, which is what keeps A* cheap: looking up an edge costs one array read. A* runs over (point, direction),
  charging 0.8 m a bend (plus a conveyor's width), 0.95 x the length along a surface, 0.85 x beside another link's run or in a tray lane,
  and 2.5 x along another link's run: hugging and lying beside only break ties, they never buy a turn (route-ends, 2026-11-11). All
  turns are 90 degrees, which suit the pipe's 15 and the chute's 45 degree steps, and a run between bends is at least 10 cm
  (1.5 x the radius for a chute, a conveyor's width). A link leaves and arrives along a port's face, on a stub at least 4 link radii long (a
  conveyor's width; sideways costs 2.5 m, backwards never), and the first and last stretch may pass through what the clipping grace forgives.
- **The ends are solved again** (`TidyEnd`): the lattice turns where its planes are, so a few cm between the last run and a port or a
  waypoint used to come out as two or three short jogs. From each of the last five corners, and from the far end, the router tries the
  shapes with at most two turns into the port (straight, sloped up to 3 degrees, an L, a Z, each axis in turn), legs square or barely
  sloped and long enough for their turns, and keeps the one that leaves fewest turns and short legs and passes `Check`. Small offsets are
  taken up by sloping or moving a long leg. `--route-ends [BLUEPRINT]` measures it (`RouteEndsProbe.cs`): on the Production Showcase,
  routes with a short leg (under 0.5 m) or more than two turns within 2 m of an end went from 77% to 29% (conveyors 95% to
  19%), mean turns 4.0 to 2.8; from a waypoint in front of a port 90% to 35%, 2.7 turns to 1.2. A conveyor search takes longer (58 ms
  mean over its frames, at most 0.4 s, at 2 ms a frame).
- **A conveyor's turns** (`ConstructRoutesEnds.cs`): a bed can't turn in less room than its width, so a new conveyor opens to what both
  ends take and its turns leave room for (`ConveyorMax`: between two bends its width, from a port to a bend half of it), and the wheel
  can't widen it past that. One whose turns leave room for no conveyor (10 cm) is refused, in `Check` and in the preview alike. The 12 m
  looks plan beds at most 0.5 m wide (`BedCap`). The ghost is the bed at the width it will be laid, and the look line says it.
  Blueprints and saves keep their sizes: nothing here is applied to them. Four stages widen the look: 1 m round the ends, 4 m, 12 m,
  then 12 m on a 2 cm lattice with the clearance dropped to nothing, centreline on the surface, which `EmbedDepth` allows; that is for slots narrower than a link.
- **A flood from the goal** first marks every lattice point that can reach it, whatever the bends, so a shut-in goal costs one pass of
  the lattice, and A* stays out of pockets with no way on.
- **Shafts** can't turn 90 degrees, so they search an even lattice (10 cm, growing with the distance) in the 18 directions a 45 degree
  limit can step between, finishing as soon as a straight run reaches the port, or a stub off it. More than 4 bends is refused
  (`ShaftMaxBends`), and the reason names what is needed: `no gentle shaft run: fit a right-angle gearbox at the corner` when the
  ports are more than 80 degrees apart, else `no clear shaft run: line the ports up, or fit a gearbox or a U joint on the way`.
- **Joints and constructs.** A shaft across a joint gets the old refusal at once. Other links may cross: nodes go on the output's side until
  a node is nearer the input's side, so a chute crosses once, in one flexible section. Off the construct, a data cable into
  another construct and world links behave as they did: the router only runs on one construct.
- **Nodes** are ordinary nodes: each goes on the nearest part on its side of the joint, in the path's frame (`Hosts`). Pieces freeform-attached at an
  angle count as their bounds. The client checks the result with `ConstructRoutes.Check`, and the server checks it as it checks a manual
  link: nothing new is trusted and nothing new is sent. It searches at most 24 m at a time (`RouteSearch.MaxReach`): further than that the look line asks
  for a node on the way, and it carries on from there.
- **Cost.** It runs on the client, 2 ms a frame (`BudgetMs`), and nothing allocates after its first use makes its tables (about 19 MB, once). A search restarts
  when the construct is rebuilt (`RebuildStamp` is in the key), and 8 results are kept per link and goal, so sweeping between ports searches nothing twice.
  Caps: 1,048,576 lattice points, 262,144 states, 200,000 states searched per stage. Waypoints wait for the crosshair
  to rest for 150 ms. Measured on the 2-core box under load, on random 30% full block hulls (shared ports, searches up to 24 m):
  a 2,000-part hull found routes in a median of 1 to 4 frames (shafts 12 to 16) and a 7,990-part hull in 2 to 8, worst 254 frames (4 s) for
  a failing search; the final `Check` takes 0.02 ms on 7,990 parts, because `Blocked` and `NodeSinks` now ask the part tree when it can answer.
- **Limits.** Routes are square, so a pipe or chute tail left at an odd angle by a manual node may have no legal way on (the look line says so:
  take the node off or carry on by hand). Links aren't obstacles to each other, only a cost. A search that gives up says so, and manual nodes
  still work.

**Junctions**: Fire on a link of the type picked starts a branch at that point (a junction node goes into the link).
Power, fluids and items split evenly at a junction (each way gets an equal share of what arrives: the look-at line shows
the share; a chute's branches take turns); data copies the signal to every branch. Shafts don't branch.

**Attachment**: every node sits in the rest frame of the part it is on, so links on jointed parts move with them; a cable
or pipe crossing a joint flexes there. Links go with their parts when a construct splits or is joined, and with the
blueprint.

**Destruction and repair**: bullets, construct guns and blasts hit link segments like parts (each on its own). A cut
segment stops the flow beyond it: a cut fuel pipe pours fuel out (0.5 l/s) and a blast through it lights the tank, a cut
power cable sparks. The the attach tool (Fire, nothing in hand) mends a link; the edit ring's re-route starts it
again from its output.

**Edit modes** (options on the tool wheel's outer ring round the linking tool): delete a link (and its branches), move a node, re-route a link, highlight
all (every link bright through the parts). Data and power cables are dimmer unless the linking tool is out. A straight data cable from part to part (no nodes) on an anchored build counts as wired in the walls and is drawn only while the linking tool is out (`RouteRender.Concealed`: a building's light switch no longer strings a cable across the room); route it through nodes to show it. A pre-built's own wires are routed as conduit when it is built (below), so only one the router couldn't lay stays straight and hidden.

**Conduit in pre-builts** (`Source/Constructs/ConstructConduit.cs`; user, 2026-11-14: a colony building's cables jumped from one side of the room to the other). When a blueprint's `"wires"` are built on an anchored construct (a foundation, or a frozen base: the colony's buildings, the spaceport's, outposts, the lamp post), each wire is laid by the auto-router in its **conduit mode** (`RouteAsk.Conduit`) instead of straight: a metre off every surface costs 6 (against 0.95 along one), so the cable runs up the wall from the switch, along the wall's top or the ceiling, round corners and through doorways, and drops to the lamp. In that mode the cable's centreline lies 0.25 radii off a surface (`ConduitClear`; a switch's centre is already against the wall, so it goes up flat at once instead of out and back), it leaves a part and meets one any way (no port face), its lattice keeps planes 3 cm apart (`ConduitGap`, so every wall's own plane is there) from the 4 m look on, the ends aren't re-solved by `TidyEnd` (a shape with fewer turns would leave the wall), and A* leans on its guess (weight 1.5, `ConduitWeight`: dear air makes the plain guess weak). Each wire tries air at 6, then 3, then on the tool's 5 cm lattice, 250 ms each at most; one that still finds nothing, or whose ends lie across a joint (a turret's turntable, a gate's leaf: it would flex in the open), stays the straight hidden wire, with a `[conduit]` line in `callofslop.log`. A Building Station's build and every vehicle keep their straight wires, unless the blueprint says `"conduit": true` (a walkable ship that isn't anchored: the generated ships' lamps); `--conduit-check` lists those too. The route is an ordinary link with nodes, checked with `ConstructRoutes.Check`, so saves, the wire and the renderer need nothing new; routes are kept per blueprint and wire, so a second copy of a building searches nothing. **When**: the routes are found while the blueprints load (`ConstructBuild.LoadBlueprints` builds every pre-built with wires, `ConstructConduit.Wanted`), never in a server tick; a dev build keeps them in `Cache/conduit-routes.txt` beside the blueprint check's cache and under its stamp, so a blueprint that passed unchanged isn't built at start just for them. A build in play with nothing kept (a blueprint the load couldn't route in time) searches at most 20 ms in all (`PlayMs`): the rest stay straight that once and are tried again on the next build; running out of time is never kept as a failure. The search's tables (19 MB) are let go after the load. A cable lies on the walls it runs along: a wall panel it is fixed to that goes (removed, destroyed) cuts it, as any link's host part does. On the 2-core box all 38 switch-to-lamp wires of the colony, spaceport and Ministry buildings route in 0.3 s together, at most 43 ms one. `--conduit-check [NAME,NAME...]` builds each anchored blueprint with wires and lists every link: nodes, length against the straight line and metres in the open (over 8 cm from every part; `--trace` prints the points). Worlds saved before keep their straight wires.

**Ship links and walls** (user, 2026-11-15: the generated ships' chutes and cables ran from one side of a room to the other). On a `"conduit": true` ship the blueprint's `"links"` with no nodes of their own (chutes, pipes, power and data cables; not a conveyor or a shaft, nor a branch) are laid by the same router as its wires, as entries after them in the cache (`ConstructConduit.Entries`, `Lays`; `ConstructRoutes.BuildLink` takes the blueprint). A chute or pipe keeps its port faces and its own clearance (it lies on a wall, not sunk into it), and its ends are tidied as the tool's are; a cable leaves and meets a part any way. A link whose ends lie across a joint (a turret's guns, a drill on its ram, a gate) is laid too: it runs on the fixed side to the joint and crosses it once, in one flexing section; only a node on a third moving part is refused. **Through walls**: a conduit may pass straight through a box of a frame or panel part no thicker than 30 cm across (`RouteSearch.PierceMax`: a wall, a deck, a hull plate, a housing's back plate), like a gland through a ship's bulkhead, at a cost of 2.5 m of air a wall (`PierceCost`, once per wall however many lattice planes lie in it). That is what lets a gun station's wire reach a PDC in its housing outside the hull, or a lamp in a sealed space, instead of staying straight. Such a route is checked by its ends and spans (`Check`'s `straight`, as a saved link's `"laid"` is), since the lattice kept it clear of everything but the plates it passes; `RouteSearch.Result.Pierced` says so. A ship tries open air at 30 a metre first (`ConstructConduit.AirShip`: dearer than several walls passed and the bends round them, so a link never cuts across a room or a corridor to save a run along its walls; 2026-11-16, a Rust Bucket corridor lamp wire). On a big ship that search's plain guess (the straight distance) wanders and settles for a run across a bay, so a route that still runs more than 30 cm in the open (`OpenLength`, `OpenMax`) is searched again with the true cost to the goal as its guess (`RouteAsk.Exact`: one pass over the lattice from the goal first, bends and walls left out), which took the Halberd's (since removed) and Zero Day's turret and hatch wires from 52 m and 27 m in the open to 4 and 5; then a building's three tries (6, 3, 6 on a 5 cm lattice), then a last one at cheap air (1.5) on an 8 cm lattice for the big searches the dear ones give up on. A change to how the router lays them bumps `RouterVersion`, which keys the disk cache. On the 2-core box every ship's and building's links route in about 4 s at load (dev builds keep them in `Cache/conduit-routes.txt`); the ships' only straight wires are a gun station's two 20 to 40 cm logic hops. Anchored buildings' blueprint links keep the routes they give: only their wires are laid. `--preview-shot NAME --links` draws the links in the picture, and the Ship gallery has a Links toggle (tools/preview/README.md).

**Links in the walls** (Karl, 2026-11-18: cables hidden in floors and walls, only the switches seen; no cable over a seat. Code: `Source/Constructs/ConstructRoutesWalls.cs`, `RouteSearch.Bury` in `ConstructAutoRoute.cs`).
- **What may lie in a wall.** A cable (data, power) or a pipe may lie inside, or pass through, any solid opaque box of a frame or panel part: past the grace its nodes don't "sink" into such a box and its segments aren't blocked by one (`PathRule`'s `walls`, `NodeSinks`/`Blocked`'s `walls`). Glass shows what is in it, so a pane still blocks. A chute, feed, shaft or conveyor is too big and keeps the old rules. A segment into or out of a device may be 2 cm (`MinEndSegment`: the dip from a switch into the wall behind it).
- **Hidden is geometry, not a flag.** A segment whose centreline lies inside frame and panel boxes (and its end devices) all along, but for 3 cm of seams, is in the wall (`SegmentBuried`, rebuilt with the links into `CRouteNode.Buried` / `CRoute.EndBuried`). It isn't drawn, a bullet's ray passes it (a blast still reaches it, and it is cut with the part it is fixed to), and with the linking tool out it shows as a thin line through the wall within 6 m of the eye (`RouteRender.DrawOverlay`; "highlight all" shows every link as before). The tool's look ray finds one up to 35 cm behind the surface it meets, so the edit modes (delete, move, re-route) reach it. Nothing new is on the wire or in a save: a link is its nodes, as it always was.
- **The tool's lay** (`ConstructRoutes.Lay`, this PC's setting, kept from link to link): while routing a cable or pipe, Reload cycles **in the wall** (the default), **on this side** (the old way) and **on the far side**; the HUD line says which. A clicked node goes in the middle of a thin wall (just under the face of a thick one: `WallSink`, its radius + 3 cm), or one radius past the far face of a wall up to 30 cm thick (`FarMax`), or on the surface (`LaySurface`). In the wall or past it, a node only goes on a frame or a panel. The auto-router is asked for the lay (`RouteAsk.Lay`): it runs along the walls as a pre-built's wiring does (`Conduit` 6, `ConstructConduit.AirWall`), then moves each corner that lies against a wall's face into that wall (`Bury`; a corner of a room into both), keeps every run square (corners joined by runs off an axis share their place on it), and dips from each device into the wall it is mounted on (a device's middle up to 15 cm off it). If that doesn't pass the rule, the route found goes on the surface and the look line says "on the surface: no way through the walls here". The straight line is no longer taken first for a link in the wall.
- **Fixed to structure** (`IsFixing`, `RouteAsk.Tidy`, `Check`'s `tidy`): a node the tool lays (by hand, by the router, or moved) sits on structure or machinery (a frame, a panel, a foundation, a tray, a link support, an engine, a tank), never on a seat, a door, a switch, lamp or sensor, a crate, a gun or its ammo, a wheel or a joint, the link's own two end parts excepted ("a data cable is fixed to walls, floors and frames, not to the Seat"). The router gives fittings no hugging discount and puts a corner on the wall behind a fitting. Shafts and conveyors keep their rules. Blueprints and saves aren't checked against it.
- **Pre-builts.** A pre-built's cables (its `"wires"`, and a conduit ship's data and power links) are laid in the walls the same way (`RouterVersion` 4); pipes and chutes stay on them. `--conduit-check` shows each link's metres in the walls. On the shipped ships every lamp wire is in the walls; gun stations' wires through their housings are partly in the open.
- **Not done:** a lay per node (one link half in the wall, half on it, other than by switching the lay between clicks), pipes in the pre-builts' walls, and a link laid in a wall cut when the wall is merely shot (only when its host part goes).

**Migration**: logic wires are data links routed straight (a blueprint's `"wires"` still work); when a blueprint is built,
each chain of Fuel Line parts between a tank and an engine becomes a fuel pipe along the same path, and each chain of
plain drive shafts between two drive parts a shaft link from port to port (the shipped Buggy, Wired Buggy and Hood Gun
Buggy now carry their tank on the deck with a fuel pipe; the 4x4 Truck's five shafts became two shaft links). A chain
whose removal would drop a part (a tank hung only on its line) keeps the old parts, which still work. The Fuel Line and
the plain drive shafts are `"legacy": true`: not in the parts menu or on a rack. U and CV joints, gearboxes, T boxes,
transfer cases, clutches, chain and belt drives (they have ratios), power take-offs, hubs and differentials stay devices.

**Blueprints**: `"links": [{"type": "pipe", "style": "fuel", "from": step, "to": step, "nodes": [[x, y, z], ...]}]`, with
`"fromPort"` / `"toPort"` (socket names) for shafts and `"branch": [link, segment], "at": [x, y, z]` in place of `"from"`
for a branch; nodes in the construct's frame, each on the part nearest it.

### Bulk belts (ore extraction brief D, 2026-12-01, protocol 539)

A **bulk belt** (`RouteType.Belt`, key `"belt"`) carries loose bulk (ore, cover, sand) where a chute drops it and a conveyor carries
pieces. It is laid with the linking tool from any chute port: the picker lists each chute port twice, the second as `(belt)`. It
starts at a bin, a Surge Hopper or a machine's Chute out and ends at a bin, a hopper, a Belt Sorter or a machine's Chute in
(a refiner's input, an Extruder on orders, an Assembler); never at a terminal, a Panel Former, a craft terminal or a Press.

- **Width** is its one size: 0.3 to 3 m in 10 cm steps (default 1 m), set with the mouse wheel aimed at it (`RouteEditOp.Size`).
  Speed is 2 + b m/s and a metre carries 0.1 b^2 m3 full, so a 1 m belt moves 0.3 m3/s (18 iron ore a second at 60 units a m3;
  dirt, stone and sand 10, the rest 100: `BulkBelts.UnitsPerM3`). The look line and the tool's line give its numbers.
- **Laying rules**: no branches (part runs with a Belt Sorter); it climbs and falls at most 20 degrees, but may drop straight down
  off its head into a top port below (drawn as a chute: `BulkBelts.Grade`); plan turns in the chute's steps.
- **What it carries**: up to six runs (`MaxRuns`), each one material from a front to a back in metres from the tail, its units
  spread along it. Loading opens a run at the tail as the source gives; another material starts a new run. At the head a run
  pours as far as it passes the end; when the input takes less, the whole belt stops short (nothing spills). Stepped at 10 Hz
  (`BulkBelts.Step`, every 6 ticks), in place on the route (`CRoute.Runs`, an inline array): no particles, no allocation.
- **Wire**: `CBodyKind.Belts` per body (each belt's runs, its travel and whether it moves), sent at once when runs open or close
  and every half second while one moves; both peers draw the runs moved on at the belt's speed from the last state.
- **Saves and blueprints** keep a belt's width (`"size": [w, 0]`); what lies on it is not saved (a few seconds' load). A belt
  taken up, or whose end part goes, loses its load with a `[belt]` line in `callofslop.log`.
- **One construct**: a belt is never a world link (refused: tip into a chute to the other construct). It joins a Crafting
  Terminal's network as a chute does.
- **Power**: none yet: a belt runs whenever its ends let it. The Bulk Belt Drive is its look.

**The pieces** (`Source/PartKit/Generators/BulkBeltParts.cs`, section "Bulk belts", Storage and Logistics > Conveyors), each a loose
part and a Press pattern that stretches it to any blank its die takes (`PressParts.Belt.cs`, `"dieFeatures": false`):
**Belt Idler Set** (Shaft die; rolls turn while a belt on its body runs), **Belt Pulley** and **Bulk Belt Drive** (Drive die),
**Surge Hopper** (Tank die; a bin of 2,400 at its own size, scaled by volume when pressed: `Pressed.BuildLike`; Chute in on top,
Chute out at the feeder's lip, its gate opens while a belt loads from it) and **Belt Sorter** (Housing die; a 400-unit bin whose
setting names a material: that material leaves only by Match out, the rest only by Rest out, belts and chutes alike; its flap swings
to the way it feeds). Two sorters in a row part three ways. The look is `Source/Render/RouteRender.Belt.cs`: stringers, idler sets
every 1.2 m, the troughed belt and its return run, splice marks moving with it, drums at the ends and each run as a heap in its
material's colour, as high as the run is full.

`--belt-check [--seconds S]` runs a hopper, a climbing belt, a sorter and two bins headless (iron to one bin, copper to the other),
times the step, counts its allocations and sends the belts over the wire and back (output in `callofslop.log`).

### Named link ports (np01)

Board item dev-link-named-ports-np01 (the developer, 2026-10-30 / 31). A part file declares the ports its links use **by
function**, with a top-level `"ports"` list (`Source/Constructs/ConstructPorts.cs`): `name` ("Fuel in", "Drive out",
"Input shaft"), `type` (`shaft`, `pipe`, `power`, `chute`; data ports stay the logic part's `DataIn` / `DataOut`), `dir`
(`in`, `out`, `both`), and where it is: a shaft port names its `socket` (that socket's index is still the link's port byte, so
the drive solver and the wire format are unchanged) and may move its point (`at`) and facing (`face`) to the middle of a
face; a pipe or power port gives its own `at` + `face`. A pipe port may name its `fluid` (fuel, coolant, exhaust, oil,
water; none: any) and any port may say `"noEffect": true` (listed in the picker as "(no effect yet)": the exhaust and coolant ports,
a battery's Power in; the simulation has no exhaust or cooling system yet and does nothing with them, and a
tank's pipe into an engine's Coolant in does not feed it). A fuel tank's Fill takes fuel from a Fluid Tank ([Fluid tanks](#fluid-tanks)). The first port of a type on a part is port byte 255, the next ones
`0x80 | k` (shafts use the socket index). Every part that draws power gets an implicit "Power in".

- **What a link starts and ends at.** `ConstructRoutes.IsOutput` / `IsInput` for shafts, pipes and power cables are "the part
  declares a port of that type that can start (end) a link"; a part without one is red with "the X has no shaft port"
  (structural parts never offer shaft ports). A link starts and ends exactly at the declared point of its port
  (`PortPoint` / `PortDir`): a differential's "Input shaft" is the middle of its -Z face, its "Output left" / "Output right"
  the middle of the side faces; each port has a small flange or stub drawn on the face. A shaft leaves a port straight out.
- **The picker** lists only the ports of the link's type that can take it and are free, by name, with a hint: in / out, the
  fluid, "(no effect yet)". A pipe carries what its output port produces, so ending one on an engine lists just the inlets
  that want that fluid ("Fuel in"); with a single candidate it connects with no picker. While aiming at a part, its matching
  ports show as small labelled markers where they sit.
- **What a link connects (user, 2026-11-17).** With the linking tool (or the paint, remover or repair welder) aimed at a laid link, the look
  line names both ends, device and port: "Power cable: Battery #2: Power out -> Extruder: Power in" (`ConstructRoutes.EndLabel`; a device is
  numbered among the parts of its kind on its body, in part order, only when there are two or more; a branch adds ", via a junction"). A world
  link's line does the same for its two bodies. With the linking tool the two devices are outlined in light blue (`ConstructRender.LinkEnd*`).
  Everything comes from the client's own copy (links, ports and defs), so a joined client shows the same; the string is made only when the look's key changes.
- **Fluid warning.** An input port that wants another fluid than the pipe carries (exhaust into a fuel inlet) is allowed but
  the link's look line says "WARNING: exhaust into a fuel inlet" (`ConstructRoutes.FluidWarning`, `EndNote`).
- **Old saves.** A blueprint link whose `fromPort` / `toPort` is a socket's name (the old directional ports: "+z", "-z0")
  loads onto the nearest named port of the same type that fits (`TryPortByName`, `NearestPort`); with none the link is
  dropped and logged ("a drive shaft at the X's old port ... dropped"). The old drive-shaft parts migrate the same way.
  Blueprints now write the port's name. Protocol 103.
- **Checks.** `--check-construct-parts` prints every part's ports and flags a part with a linking role missing the ports it
  needs (`ConstructParts.PortProblems`); the loader refuses a port whose point is not on the part's surface. Self-test:
  **Named link ports** (`SelfTestNamedPorts.cs`).

### Fluid tanks

Six sizes in `Constructs/Parts/FluidTanks` (written by `Source/PartKit/Generators/FluidTankParts.cs`, the fuel tanks' bodies and
capacities): Small Fluid Tank (15 l), Fluid Tank (40 l), Large Fluid Tank (150 l), and Medium, Large and Capital Fluid Bunker
(20 kl, 1 Ml, 4 Ml). Role `fluidtank`, code in `Source/Constructs/ConstructFluid.cs`.

**Fluids.** The game's list is `enum Fluid`: fuel, water, oil, steam, coolant, exhaust, and for [lift cells](flight.md#air-and-lift) hydrogen, helium, hot air and vacuum (no pipe carries the last two). Engines, power plants and thrusters burn fuel. Water, oil, steam, coolant and exhaust are carried and stored, and no part makes or consumes them yet (the
exhaust and coolant ports stay "(no effect yet)"). Refining and assembling work in bulk materials over chutes, not fluids.

**Two stores.** Fuel tanks share one pool per construct (`Construct.Fuel`), and pipes between them only say what reaches what.
A Fluid Tank is a store of its own: one fluid and a fill level, as two part settings (`fluid`, `fill`), so it moves with the
part and rides in blueprints, world saves and joiners' CBody like any setting. The two are joined at their pipes:

- **Direction.** A pipe runs from an output to an input as it was laid: each tank has a **Fluid out** and a **Fluid in**, and
  a pipe moves fluid only that way. Two tanks that should trade both ways take two pipes.
- **Flow.** Each tick a pipe with a Fluid Tank at either end moves what fits, up to the narrower tank's `flow` (a pool's end
  doesn't limit it) times its share at junctions, in tank to tank, pool to tank (a fuel tank's Fuel out) and tank to pool (a
  fuel tank's Fill). A cut pipe pours a Fluid Tank's contents out at 0.5 l/s, whatever they are.
- **Empty.** A tank with no fluid or at 0% is empty, takes whatever arrives first, and goes back to no fluid when it runs dry.
- **Mismatch.** A pipe bringing another fluid than the tank holds moves nothing and takes nothing out of the source. The link
  stays. The look line says so at both ends (`Large Fluid Tank: 15 of 150 l oil - refused: a pipe brings water, this holds oil`,
  `Fluid Tank: 20 of 40 l water - refused: the Large Fluid Tank holds oil`) and on the pipe (`WARNING: water refused, the tank
  holds oil`). Water piped into an engine's Fuel in is the same: `refused: the Engine burns fuel`.
- **Burning.** A Fluid Tank feeds a burner it touches or that a pipe from it reaches a fuel inlet of, as a fuel tank does.
  Burners draw on the pool first, then on the feeding tanks that hold fuel (`Construct.FuelLeft`, `ConstructFluid.Burn`); the
  gauge and the driver's HUD count both. A tank of water reaches the engine, and the engine has no fuel.
- **Between constructs.** A world pipe works as a pipe does, at the same flow rule. A fluid hose first moves the pools as
  before, then from the first tank with something in it to the first that has room for it (`ConstructFluid.MoveAny`).
- **Wrecked.** What it held is lost, and it stops working until mended. A Fluid Tank holding fuel, hydrogen, oxidiser or oil goes
  up when it is wrecked ("Fuel blasts"). Taken off, it goes back to the inventory empty, as a part loses its settings.

**Creative only.** The configure tool sets the fluid and the fill in creative worlds. Both are `"creative": true` settings: in
survival the panel shows them read-only (Reset, Paste and Apply to selected go too), and the server refuses a request that
names one (`ConstructEdits.Configure`), whatever the client sends. A survival world building a blueprint, or pasting a copy,
leaves those values out, so its tanks arrive empty: neither can bring in what the configure tool can't set. Moving a selection
keeps them. A survival tank fills from pipes.

**The network.** A client's copy follows the server's: `CBodyKind.Fluid` (u16 body, u16 part, u8 fluid, f32 fill each), five
times a second for the constructs whose tanks changed, ordered and reliable (protocol 138). The fill is a percentage in a
float, so what a tick's sip can't register on a big tank waits in `CPart.FluidOwed` (not saved: a fraction of a litre).

**Choices made (the developer may change them):** two pipes for two ways rather than one both-way port; a mismatch refuses at
the flow, not when the pipe is laid, since what a tank holds changes; a fill set with no fluid chosen holds nothing; picking a
fluid at 0% doesn't reserve the tank; the survival blueprint rule above; no fire; no liquid weight; a Fluid Tank's fluid isn't
drawn on the part; a Bunker of fuel has no Fill, so a pipe can't fill it (a world pipe, a hose or a dock still can).

### Tank Volume

One block (`Constructs/Parts/FluidTanks/TankVolume.json`, written by `Source/PartKit/Generators/FluidTankParts.cs`; wrench, 14 kg, 400 health) with a box of space you size yourself: a Fluid Tank in every other way (role `fluidtank`, `"fluidTank": {"volume": true, "flow": 5000}`), so everything in [Fluid tanks](#fluid-tanks) holds: one fluid, Fluid in and Fluid out on the block, mismatches, burners, world pipes, hoses, creative `fluid` and `fill`.

- **Sizing: the Storage Volume's own tool.** The box is the same six settings (`sizeX/Y/Z` 0.2 to 40 m, `atX/Y/Z` up to 40 m from the block; 2 m cube above the block by default), so `ConstructCargo.HasBox` gives it the configure tool's face handles, R's corner-to-corner drawing, the panel, the reach to the box and blueprints with no new code or wire. While you drag, the look line says what that box would hold.
- **Capacity.** 1,000 l a cubic metre of the box as sized (`ConstructFluid.Capacity`): 8 l to 64 Ml, 8 kl by default, less what its open faces cost ([Sealed volumes](#sealed-volumes)).
- **Resizing.** What it holds stays: the fill percentage changes, not the litres. A box too small for that is refused and undone ("Empty it first"), and growing into another Tank or Storage Volume on its segment is refused. Survival may size the box; only `fluid` and `fill` are creative.
- **In the world.** The outline, floor marks and handles are the Storage Volume's, in blue. The fluid is a see-through box in its fluid's colour (`ConstructFluid.Colour`) rising along the block's up, with a brighter surface so the level reads. It isn't drawn while its box is being dragged.
- **Not solid.** Box and fluid collide with nothing. Only a player's look ray meets the fluid, so the look line and the configure tool's Fire work at the level. An empty box has only its block to aim at.
- **Mass.** The block weighs 14 kg, whatever the box's size. What it holds weighs too, through a bin's path (`Construct.LoadOf`, the 4 Hz load step, at the fluid's centre): kg a litre fuel 0.8, oil 0.9, water and coolant 1, steam and exhaust 0.01 (64 Ml of water is 64,000 t). A plain Fluid Tank's contents still weigh nothing.
- **Limits.** 4 Tank Volumes a construct. Flow 5,000 l/s at most, whatever the box's size. The attach tool refuses to take off one that holds anything ("empty the Tank Volume first"); the remover still deletes it, contents and all. Part replace refuses it, as for other volumes. Wrecked, it loses what it holds.
- **Survival.** It costs what its part costs (3 steel, 1 rubber), whatever the box's size. A blueprint or paste keeps the box and arrives empty.

**Choices made (the developer may change them):** the block's cost and flow don't grow with the box; contents weigh here but not in plain Fluid Tanks, which are small and would change existing vehicles; one block, no size classes.

### Sealed volumes

A Tank Volume or Storage Volume is meant to sit inside walls. Code: `Source/Constructs/ConstructSeal.cs`; numbers: `Constructs/Sealing.json`.

- **The check.** Each of the box's six faces is tested when the construct changes: a grid of points on the face (one a metre, 3 to 6 a side), each covered if a solid box of the construct's own lies across it within 0.35 m either way. 90% covered seals the face. The result is a 6-bit mask, `CPart.SealedFaces`, worked out in `Construct.Rebuild` (a part added, removed or shot off) and again when a non-steering joint has moved, on the server and each client alike, so nothing goes on the wire and nothing is saved. Terrain doesn't seal: only the construct's own solids.
- **The cost.** The mask is read at the bins' 4 Hz. A construct with no such volume costs one check. One check took 0.15 ms at 126 parts, and it allocates nothing.
- **A box being sized** waits half a second after each change before it can pour (`Construct.SealWait`), so dragging or typing costs nothing.
- **The look line** says what is open: `Tank Volume: 3 of 8 kl water - 2 faces open: holds 83%`. With a tool out, open faces are outlined in red.

| Penalty | Tank Volume | Storage Volume |
| --- | --- | --- |
| Capacity, all six faces open (each face a sixth of it) | -50% | -10% |
| Pour rate, of the box a second | 4%, at least 20 l/s | 0.4%, at least 10 units/s |
| Level over an open side's lowest point before it pours, of the box's height | 2% | 25% |
| Acceleration ignored below, and how much of the rest counts | 2 m/s2, all | 5 m/s2, 60% |
| Fire eats, of the box a second | 2% | 0.5% |
| What can catch | fuel, oil | wood, planks, cloth, rubber |

1. **Capacity.** Over its new limit, the rest pours out.
2. **Tilt.** Down is apparent gravity. The level is the fill's share of the box's height along it; if the lowest corner of an open face is under the level, it pours. So an open bottom empties a box, an open side drains a tank at rest, and an open top only matters when tipped or braked.
3. **Acceleration.** The same check with the body's acceleration taken off gravity (`Construct.Accel`), so hard braking throws contents out and a parked base is safe.
4. **Where it goes.** Off the open face's lowest corner, clear of the rim. Fluid goes into a tank under it (a part, or a Tank Volume's box), else it is lost with a spill splash. Bulk goes as a tipped scoop's does (`ConstructScoops.PourVolume`): into a store under it, heaped ground for dirt, stone and sand, or Material Bundles, in lumps of 40 or more. Stored parts stay put.
5. **Fire.** An incendiary round or flame landing in or at an open box of something that burns lights its block (`ConstructSeal.IgniteAt`, `ConstructWorld.CanBurn`). The fire then eats the contents and lasts while they do; a Tank Volume holding fuel goes up when it is wrecked, burning or not ("Fuel blasts"). A plain Storage Volume's block doesn't otherwise burn.

**Old builds.** The mask needs no data, so saves and blueprints load unchanged and every box is checked on load. An open box over its new limit starts to pour within a quarter of a second of the world starting, and an open side or bottom drains what stands above it.

**Cargo Volumes** aren't included: a logic part that freezes bodies, with no contents to lose.

**Choices made (the developer may change them):** six equal faces; contents in a face's 10% gap don't leak; parts in a Storage Volume aren't spilled, though the capacity limit stops more going in; a volume's pour goes into its own construct's stores if one is under it.

## World links (board item wl01)

A routed link may leave its construct: a base can be laid out on the ground with pipes, cables and chutes running across
the terrain between constructs. The code is `Source/Constructs/WorldLinks.cs` (the list and its tick),
`ConstructRoutesWorld.cs` (the rules), `ConstructEditsWorldLinks.cs` (the server's checks), `Game/GameSandboxWorldLinks.cs`
(actions, the network, hints) and `App/Program.SandboxWorldLinks.cs` (the linking tool).

- **What it is.** A server-owned list beside the constructs (`ConstructWorld.WorldLinks`, at most 64, 1024 nodes). Each
  end is a construct's part (named by its tag, resolved each tick like the wires between constructs); each node is either
  on the world (a world position on the terrain or static map geometry: map boxes, buildings, props) or on a construct's
  part (the rest frame of that part's segment, like an ordinary link's node).
- **Routing.** With the linking tool, start a link at an output as usual; the first click off the construct (on the ground,
  a wall or another construct) makes it a world link. Each LMB places a node on whatever is under the crosshair, snapped
  off the surface by the link's radius (on the ground, the height is found again under the snapped spot), on the 5 cm
  grid and to the type's angle rule (`ConstructRoutes.WorldSnap`, sharing `AngleSnap` with the construct links). A red
  node moves to the nearest valid spot along its surface normal when there is one (the shared `AdjustSearch` with
  `WorldOpenRule`). LMB on a matching input of any construct finishes it; RMB or Backspace takes the last node off; Esc
  cancels. A data cable clicked straight into another construct's input with no nodes is still milestone 3's straight
  wire. The delete mode deletes a world link; its look line names its ends.
- **The rules** (`ConstructRoutes.WorldPathRule`, one rule for the server and the preview): the construct links' span
  limit (8 m), angle rules, clipping grace at the ends and embedding forgiveness, checked against every
  construct near the path (in its rest frame) and against the static world by rays (a segment lifted by the embedding
  depth must not hit anything; a world node must not sink deeper than it). A world node must sit on a surface (within its
  radius plus 15 cm). The end must be in reach of the player; the start may be any distance behind.
- **What flows.** Fuel from a tank into another construct's tank (2 l/s, while it has room); charge from a battery or
  alternator into another construct's batteries (5 kW; a heavy power cable 1 MW, below); signals (the logic reads the source's value like a wire between
  constructs); items from storage to storage (a chute's move a second). Anchored constructs count as the world.
- **Moving constructs.** A link with any point on a free (not anchored) construct snaps when that point moves more than
  5 cm or its construct turns more than 3 degrees since the link was made (`SnapMetres`, `SnapDegrees`): it is removed,
  the end sparks (a power cable) or spills (a pipe) (`CFireKind.LinkSnap`), and the players within 25 m get the hint
  "the power cable to the vehicle tore off, sparking: it moved". Nothing is damaged. Making a link doesn't wake a free
  construct (a parked buggy woken on flat ground creeps about 5 cm before it sleeps again, which would snap it at once).
- **Ground going.** Each tick one world node checks its surface is still there (a ray the way it found it when made); if
  it is gone the link breaks ("the ground under it is gone"). Blasts now dig craters (decision 16,
  docs/sandbox/TERRAIN-DIGGING.md); the self-test stands in a world that loses its ground.

- **Heavy power cables** (Sean, 2026-11-25: a body runs one engine, so a works' gensets are bodies of their own, and 5 kW
  can't carry a genset's output). A **Heavy Power Terminal** (`Constructs/Parts/ShipPower`, the part kit's `ship_batteries`) is a
  battery (2 MJ of buffer) with a `"cableKw"` in its battery block (1000). A world power cable from one terminal to another carries
  the lower of the two ratings instead of `CableFlow`'s 5 kW (`WorldLinks.CableKw`), leaving `HeavyReserve` (two starter
  pulls) in the source's batteries so a genset can always start again. The rating comes from the end parts' files, so the wire,
  the saves and the linking tool need nothing new: a player lays one terminal-to-terminal with the ordinary power cable. Per tick
  it is the same one `MoveCharge` as any power cable: no allocation, bounded by the link count (64).
- **Bodies beside a blueprint** (`"beside": [{"blueprint", "at", "turn"}]`, `ConstructBuild.SpawnBeside`): each named blueprint is
  built as a body of its own at that spot in the blueprint's frame, owned as it is, and tied to it by a heavy power cable with no
  nodes from its first Heavy Power Terminal to the blueprint's nearest one. `BuildOnGround` and the sliced spawn's `Join` do it once
  the body is set down; a site start does it once the site stands where it stays (`GameSiteStart`). What won't build or has no
  terminal is a `[build] ... beside:` line in `callofslop.log`. Zero Day Works II spawned its four gensets this way until
  2026-12-01, when one Works Generator replaced them (below). Not yet: removing the blueprint's body doesn't take the bodies beside it, and a blueprint saved from the
  works (copy, stamp) doesn't carry them.
- **Loose bodies, sleepers and module spots** (2026-12-05, the Tangle Depot): `"loose": [{"blueprint", "at", "turn"}]` (up to 32) builds
  each as a body of its own at its spot with no cable (what stands on a building's floor; `SpawnBeside` lays them first). A site start
  reads two more: `"sleepers": [{"at", "type"}]` (up to 16 zombies laid prone at those spots, as the wilds lay a lurker, the first time a
  living person comes within 120 m: `SiteSleepersTick`; not saved, so a world loaded before anyone went near has none) and
  `"modules": [{"at", "turn"}]` (up to 16 spots where an opening's `"shuttle"` lays the whole modules cut out of its part-built wreck,
  each module's plug at the spot turned as the Rot24 says, frozen until moved: docs/story/STARTS.md "A crash start").

- **The Works Generator** (Sean, 2026-12-01: one large generator instead of many small high-pitched sets; the part kit's
  `works_generator`, `Constructs/Parts/WorksPower`). One Medium part, 5 x 15 m and 8 m to its stack tops: a slow V16 and its
  alternator on one bedplate, a power plant on fuel (3000 kW, 8 s spool, 0.6 l/s at full output) that feeds the circuit of the
  body it stands on, so a works needs no cable. Its look boxes work while it gives power (`ConstructRender.PlantGives`: the body's
  `PlantShow`, which every peer has): the flywheel's spokes, the alternator's flange and the two radiator fans turn, the rocker
  gear strokes, the exhaust manifold, stubs and turbo housings glow, both stacks smoke and the cabinet lamps light. Its generator
  block's `"cylinders"` and `"rpm"` (both or neither, fuel plants only) make it heard as an engine (`EngineSounds`): a 16-cylinder
  loop at 375 rpm, a low beat. Zero Day Works II stands one at the back middle (site x 0, z 124: ZeroDayWorks2.Power.cs) with two
  Medium Fluid Bunkers of fuel piped to it and four Ship Battery Banks. `--station-check "Zero Day Works II" --power` makes the
  site need power and prints what the plants give and the works draws each minute.

### Hoses (temporary connections)

Six parts in `Constructs/Parts/Hoses` (role `"hose"`, a `"hose"` block: `end` outlet or inlet, `carries` fluid,
power or data, `at` where the hose leaves or plugs in, and on an outlet `length` and `flow`): the Fluid Hose Reel (12 m,
2 l/s), Power Lead Reel (10 m, 6 kW) and Data Lead Reel (8 m), and their inlets (Fluid Hose Inlet, Power Lead Socket, Data
Lead Socket). The fluid hose replaced the fuel and water hoses (decision 28); the old names "Fuel Hose Reel", "Water Hose
Reel" and the two inlets still load as the fluid hose (`ConstructParts.Renamed`), and `"carries": "fuel"` or `"water"` in a
part file reads as `"fluid"`. The inventory lists them under Joints, "Hoses and leads".

- F with empty hands (any tool) on a reel takes the receiver (a nozzle or plug); it is held while the hose is out, not a
  backpack item, and counts as full hands for `ConstructEdits.Give`. F on a matching inlet of another construct within
  the hose's length plugs it in; F on the plugged inlet takes it out into the hands; F on its reel hangs it back; the
  Drop key lets go (it reels back), as does dying or leaving.
- It connects any two constructs, moving or not: pulled past its length (a vehicle driving off) a plugged hose pops out,
  and a held one slips from the hands 25 cm past it; it reels back, nothing is damaged, and the players near get a hint.
- What flows goes from the reel's construct into the inlet's at the reel's rated flow: fluid (between tanks that hold the same
  fluid: fuel into fuel tanks, water into water tanks), charge into the batteries, and a data lead's signal (wired into the reel, it comes out of
  the socket).
- A hose is drawn as a sagging rope (a parabola from its slack, 12 thin boxes) from the reel to the receiver in the
  holder's hands or the inlet; nothing is simulated or collides. The look line on a reel or an inlet says what F does
  there; holding one, the HUD says how much hose is out.

### Network and state (protocol 95)

`CBodyKind.WorldLinks` carries the whole list (each link: type, ends' construct ids and parts, nodes: construct id, 0
for the world, part, position; each hose off its reel: the reel, the holder, the inlet) whenever it changes, and to a
joiner. `CAct.WorldRoute` and `CAct.WorldRouteEdit` (delete) are at the end of `CActKind`; hoses use `CAct.Use` on their
parts (the server sees the role) and `CAct.Drop`. `CFireKind.LinkSnap` draws a snap's sparks or spill.

**What's missing:** world saving doesn't exist yet, so world links and hoses live as long as the match (they round-trip
through the join snapshot); blueprints don't carry them (they are between constructs). World links take no damage yet
(construct links do), and they carry whatever the tanks hold (fuel or water) through the same pipe.

### Self-test

"World links" (`SelfTestWorldLinks.cs`): a pipe across the ground between two pinned tanks carries 2 l of fuel in a second (and the same pipe with the tanks holding water, 2 l of water),
and a sunk node, a wrong bend and a shaft are refused; a data cable across the ground lights a lamp on another construct,
and a node in the air is refused; a power cable from a buggy still settling to a pinned battery stays while it comes to
rest, charges it, and snaps within a tick of the buggy driving off with the hint and sparks; the ground going breaks a
link; a fluid hose from a station refuels the buggy at its rated flow, unplugs and hangs back by hand, and pops out at its
length when the buggy drives off, unhurt; the wire round trip; no allocation per tick; a real host and a separate client
on the Construct Yard: the client routes a world link and plugs a hose over the network, and it and a late joiner mirror them.

### Choices made (the developer may change them)

- A drive shaft can't be a world link: torque stays on one body (two bodies' drive lines would need joining).
- A world pipe ends at a tank, not an engine: the engine runs from its own tank (one fuel pool per construct).
- The hold-to-adjust mode is for construct links; a red world node jumps to the nearest valid spot along its normal.
- Links keep the construct links' limit (8 m a span, no limit overall); hoses pick up with E only (not LMB).
- Hoses go from the reel's construct to the inlet's (a station refuels, a base charges); a reel is a station's or a
  vehicle's alike.
