# The Vehicle Designer

Sean (2026-12-04): "a general vehicle designer for ground vehicles. A designer to aid in the production of cars, tanks, things
like that. Why I want it separate is they'll have different body styling rules from the ship designer." He chose to draw them by
hand, as ships are drawn (not picked from the vehicle kit's generators). Mining vehicles are one kind it makes.

Main menu > DESIGNER > Vehicle Designer. It is the Ship Designer's engine (`Source/ShipDesigner`, docs/sandbox/SHIP-DESIGNER.md)
on a design with `ShipDesign.Ground` set (saved as `"kind": "ground vehicle"`): the same lofted bodies, rooms, pieces, handles,
undo, Save and Load, with its own rules in `DesignVehicles.cs`.

## What differs from a ship

- **Starts** (`DesignVehicles.Starts`): Buggy, Pickup, Flatbed (below), Light tank (six road wheels a side and a turret socket), Mining hauler
  (four Medium Tyres on the heavy hubs, a Medium Genset) and a Blank chassis. Each has a cab with a driver's seat, a door, wheels
  and power.
- **Palette** (`DesignVehicles.Offered`): the ship-only groups (Drives, Engines, Docking, Boarding, Hangar) and kinds (landing legs,
  life support, jump drive and the like) are left out; the **Wheels** group is in. The Ship Designer's palette leaves the Wheels group
  out (`GroundOnly`).
- **Wheels** (`KitKind.Wheel`, `DesignRealParts.Wheels.cs`): a Wheel piece is the game's Small Hub Motor (1 t a wheel, 60 kW, sprung)
  on a pad on the body's side, with the wheel the player picks (Off-Road, Road, Slick, Solid, Spiked, Small, Monster, Tank Road
  Wheel, Short Track, Track) on its axle. A Heavy wheel is the Medium Hub Motor (60 t a wheel, 1.5 MW) with a Medium Tyre, Drive
  Wheel, Bogie or Track. The hub stands upright whatever the skin's slope (+x out of the side, +y up); Mirror puts its twin on
  the other side, turned half round.
- **Power**: a Battery pack (the Battery Pack or Battery), a Genset (Small or Medium) and a Fuel tank, each under the skin. A
  genset burns the design's fuel tanks with no pipes (`Construct.FuelReaches`).
- **Driving**: every seat is the plain Seat (`DesignVehicles.DriverSeat`, 0.95 m tall); the Helm seat gets a hidden Driving Module
  halfway to the wheels, wired into every hub motor (`DesignParts.DriveHubs`), so it drives as any built buggy does (skid steering:
  no wheel steers yet).
- **Cab door** (`DesignVehicles.CabDoor`, socket `cabdoor`): a 1 m by 0.9 m sliding side door. The Boarding ladder is still there
  for a tall rig.
- **Decks** go down to 1 m (`DesignVehicles.MinDeck`) against a ship's 2.2 m.
- **Body panels** weigh 30 kg/m2 (`DesignStats.GroundSkinKgPerM2`) against a ship's 80: armour goes on as Armour plates.
- **Checks** (`DesignVehicles.Check`): no wheels; a wheel on a roof or belly; a wheel off the ground the lowest wheel sets; each
  wheel's share of the mass against its hub's rating; ground clearance between the wheels (0.15 m); the tip-over angle across and
  along (30 degrees); a driver's seat; power, and fuel for a genset; the size class (BODY-STYLES.md's compact, standard, heavy,
  giant).

- **Tipping skip** (`DesignVehicles.Skip`, `DesignParts.Skips.cs`): a 2 m by 2.5 m ore skip on bearers, the game's Tipper Body (a
  bulk store) on a motor hinge along its starboard edge, tipped 75 degrees in 4 s (20 past the Tipper Body's 55-degree spill, so it pours on a side slope) by F on its lever (the lift path,
  `DesignParts.LiftUse`, one stop as a ramp) and set down by F again. The hinge pushes 160 kN m: a skip full of iron ore with half
  again to spare. It needs the vehicle's power. The designer weighs it at 374 kg.

## The Depot Flatbed (brief V, the Tangle crash start)

`Constructs/Designs/Depot Flatbed.json`, written from the Flatbed start by `--design-check --write-shipped`: a depot runabout, 5.4 m,
a two-seat cab forward on six Off-Road Wheels, a low bed with the tipping skip, two work lights at the cab's corners, a Tow Hitch on
the bed's end for the starter drill rig, a Power Lead Socket on the bed's side (a Power Lead Reel charges it) and twelve Battery Packs
(240 MJ, three across each row under the cab and the bed: survival brief Q3, the wreck run flat out with a fifth left). Built in the game
it weighs 5.6 t empty and tops out at about 18.5 m/s; the designer warns each hub carries about 1.2 t of its 1 t (a mid-size hub is still missing).

On 2026-12-05 (`--part-built-check --range`, the flat drive floor): at 8 m/s, 3 km out empty took 17 MJ and 3 km back with the skip
full of iron ore (9.9 t) 53 MJ, so the round trip to the wreck fits in a charge with 10 MJ left. Flat out (20 m/s) the same charge
runs flat after 3.5 km. A full skip of iron ore is over the six 1 t hubs' rating (the Small Hub Motor is the only light hub); it
drives, slowly. A mid-size hub would fix that (Later).

The Survival start places it part-built (docs/sandbox/constructs/building-and-tools.md "Part-built bodies"): `Constructs/PartBuilt.json`'s
"Depot Flatbed (half-finished)" leaves off two wheels, the two lights and the hitch, with a flat battery.

## Files

- `vehicledesign.json` (and `vehicledesign.unread.json`) in the save folder is the open vehicle, as `shipdesign.json` is the open
  ship. Saved designs share the ShipDesigns folder, so Sandbox Creative's parts menu lists vehicles under Designs and spawns them.
- `Ui.SdGround` (UiShipDesigner.cs) swaps the screen between ship and ground mode, parking the other mode's session, so a hop between the two
  designers keeps both designs.

## Trying it

`--part-built-check [NAME] [--range [--cruise M/S]]` places a part-built entry (default the flatbed's), checks a joined client's
ghosts and the save, fits every part back, tips the skip full of ore and, with `--range`, drives the round trip.
`--design-check "Buggy"` (any start's name, or a file) builds it as a world body, drops it and steps it;
`--blueprint-out FILE` writes its player blueprint, and `--speed-test FILE` drives that flat out. On 2026-12-04: Buggy 2.3 t,
22 m/s, 0-10 m/s in 1.9 s; Light tank 5.3 t, 22.9 m/s; Mining hauler 41.8 t, 17.4 m/s.

## Later

Steering hubs (front wheels that turn), a mid-size hub motor between 1 t and 60 t a wheel, engines with gearboxes, and body style
rules of their own (BODY-STYLES.md's faction silhouettes as checks or starts).
