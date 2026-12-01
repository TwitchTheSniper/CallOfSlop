# Hull cabinets (phase B3, 2026-11-30)

Columns of cabinets along a room's hull wall, laid in the Ship Designer and worked in play. The design is under
`docs/sandbox/design/four-concepts/` on the project-thread branch (DECISIONS.md wins; neon/08-hull-cabinets.md, cabinets.md). The
service network they hook into is `SERVICE-NETWORK.md`.

## In the designer

Interior tab, Plan view (Top or Cutaway), the **Hull cabinets** section: **Add column** arms a click. A click in a room puts a 0.5 m
column (0.25 m with Filler ticked) against the room's nearer side wall, snapped to the room's 0.5 m grid or against a neighbour's end
within 0.2 m. Click again for the next column; Add column again (or Esc in the page) stops. A doorway in that wall refuses a column
(hull windows don't).

Click a column to pick it. Its panel sets:

- **Each tier's fill**, from the fills that go in that tier (a trim tier takes only the Trim Panel), and its **front** (Slide-out,
  Flip-down, Flip-up, Swing-aside). A narrow aisle swaps a slide-out for a swing-aside (base) or a flip-down (mid) itself.
- **Cut to the hull**: the column's backs follow the skin, a slanted back; it fills the chase behind, which the checks warn about.
- **Filler** (0.25 m, no fill: a close-out), **Finish** (Traders, Militia, Salvagers: their own colours, Militia armour plates on fuel
  and oxygen, Salvager straps and a door now and then missing), **Move** a column along or to the other wall, **Delete** (or the Delete key).

The section also shows what the cabinets add: kWh, fuel, water, oxygen, air turnover, store slots and whether life support is aboard.

### How a column is laid (`DesignCabinets.LayOf`)

- The front stands at the inner skin at head height (1.9 m), or a base's depth proud of an upright wall. Tiers: base 0.12-0.72 m (over a
  0.12 m plinth), mid 0.72-1.22 m, top 1.22-1.62 m when the ceiling allows. Each takes the deepest standard depth (0.30, 0.45, 0.60,
  0.75 m) that leaves 50 mm to the skin; under 0.30 m it is trim (a sloped close-out).
  Nothing closes the column over its last tier (Karl, 2026-12-01: the sloped close-out to the ceiling went).
- Behind the base, on the plinth, is the **chase**; behind the mid tier, where it is shallow enough, the **ledge**. Each is a road of
  the service network when it is a shell's gauge (0.22 m) or more.
- The plinth spine carries air, water and fuel only; power and data come in by a rear plug panel per column (the yellow hatch with its
  red and blue sockets).

### Checks (`DesignCabinets.Check`, in the Checks list)

A column that can't stand (past the room's end, too little hull for a base, too low a room), an aisle under 0.7 m, a front that needs
more aisle than there is, a **Fuel cabinet next to a Battery** (error), a **Fuel cabinet too close to a door** (1.5 m, error), a
cut-to-hull column that breaks the shell road, a run of four or more with no Shell bay in its room, a CO2 scrubber without oxygen
bottles and an air handler.

### The fills (`DesignCabinets.Fills`)

| Key | Fill | Tiers | In the game |
| --- | --- | --- | --- |
| BAT | Battery Drawer | base | a battery, 10 kWh, in the ship's circuit |
| FUL | Fuel Cabinet | base | a fuel tank, 150 L, in the ship's fuel pool |
| O2 | Oxygen Bottles | base | an oxygen tank holding 1500 (its compartment's air) |
| SCR | CO2 Scrubber | mid | a life support unit for its compartment |
| STO, FOD, TLS, MED | Stowage, Food, Tools and Spares, First Aid | as listed | a store of one shelf slot (a Shelf Bay 0.5's, scaled), listed by a Smart Terminal |
| PDB, COL, H2O, H2F, FAN, AVX, COM, SBY, TRM | Power Board, Coolant Pump, Water Tank, Water Reclaimer, Air Handler, Flight Computer, Comms Rack, Shell Bay, Trim Panel | as listed | structure for now; the designer's stats count them, a Shell Bay is a nook of the service network |

## The service network (`DesignNetwork.Cabinets.cs`)

Each run of columns (one room's side, end to end) gives a **chase** run behind its bases, and a **ledge** behind its mid tiers where two
or more leave room, joined to the chase by a riser at the run's Shell bay (else its fore end). A gap of up to 1.6 m between two runs on
one side (a doorway) is crossed under the floor by a **sill duct**. Each Shell bay column is a **nook**. The network's cache key holds
the cabinets.

## In play

A design ship's columns and tiers are parts of its body (`DesignParts.Cabinets.cs`): a column element `cab{id}` (welded to its room's
shell) and a tier element `cab{id}.{t}` for each working tier, welded to its column. Every fill has a catalogue part, **Cabinet NAME**
(`Constructs/Parts/Cabinets`, the part kit's `cabinet_parts`), made at an Assembler and carried in the hands or the inventory.

- **Hold a Cabinet fill and press F on a tier** to fit it: the fill that was there comes back (to a beacon's network, the inventory, or at
  the player's feet). A fill that doesn't go in that tier is refused with the tiers it takes; a store must be empty first.
- **F with empty hands** on a working fill takes it out into the hands; on a store it opens the store, as any shelf. On an open bay it
  says what to do.
- The ship's numbers follow at once: a battery drawer fitted adds its 10 kWh of capacity, a fuel cabinet its 150 L, an oxygen rack its
  bottles, all empty (a fill taken out and fitted again never makes charge, fuel or oxygen); taken out, the capacity goes and the charge
  and fuel are clamped to what is left. A design spawned whole still starts full, as any ship does.

A swap changes the tier's part in place, as a press's die does (`ConstructEditsCabinets.Swap`): its key becomes the tier's variant
`cab{id}.{t}~FILL` (`~-` an open bay), made on first ask from the design with the same box and origin, so welds, wires and part indices
stay; the body is marked dirty and goes to every peer as any edit does. Survival and Creative alike (Creative doesn't use up the held
fill).

The Courier skiff (`Constructs/Designs/Courier Skiff.json`, Creative's Designs tab) is the worked example: 30 columns in its cabin,
starboard flight computer and comms, power boards, a shell bay, three battery drawers, water and four fuel cabinets with stowage between
them and the batteries; port oxygen bottles under scrubbers, food, an air handler, a reclaimer and stowage, with a doorway gap.

## Checking

- `--design-check FILE --cabinets`: the designer's totals against the built body's battery, fuel, oxygen and stores, then F through the
  real `ConstructEdits.Use` as a survival player: a Fuel Cabinet into a stowage base, a Battery Drawer taken out by hand and fitted back,
  an Air Handler refused in a base tier.
- `--design-check FILE --network` lists the chases, ledges, sill ducts and the shell bay's nook with the rest.
- `--ops FILE` applies `addCabinet` ops (`room`, `side`, `z`, `base`, `mid`, `top`, `cutToHull`, `finish`, `filler`; or `deck`, `x`,
  `z` as a click) before the check; `--ops-save FILE` writes the result.

## Not yet

Fronts don't open in play (the leaves are drawn shut); the power board, coolant pump, water, reclaimer, air handler, flight computer and
comms rack are structure in the game; a column may stand in front of a hull window (on the Courier skiff two of its four cabin windows
are behind columns: `--gaps` says "can't be seen from Cabin"); a swap in play isn't held to the designer's rules (fuel beside a battery is allowed there); a
stacked design has no cabinets.
