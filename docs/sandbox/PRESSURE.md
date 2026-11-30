# Pressurised rooms

Ship Designer ships hold air room by room (Karl, 2026-11-29; the plan was a second opinion, `neon-trial/14-pressurised-rooms` in the
project files). A room vents through holes shot in it, open doors, shattered windows and its own meshes' gaps; doors won't open against
the pressure; the life support refills what is sealed again from the ship's stock (in kg: EVA.md "Ship air"). Code:
`Source/Constructs/DesignParts.Air.cs` (the layout), `DesignAirLeaks.cs` (the seal gate), `ShipRooms.cs` (the air at run time),
`Game/GameShipAir.cs` (breath, crew, alarms), `DevTools/DesignCheck.Air.cs` (`--design-check NAME --air`).

## Compartments and ways, from the design

Worked out once per design hash on every peer from the design itself, so nothing about them goes on the wire (`AirLayout`, made by the
`AddAir` stage of `DesignParts.ElementSteps`, read with `DesignParts.AirOf(hash)`):

- **A compartment** is a room, the segments of one room (its `Group`), or a passage through an arm. Its volume is its box, or for a room
  out to the hull its walls' width integrated along and up it. A room drawn with no walls (WallThick 0) holds nothing (20 m2 open).
- **Its shell** is the room's floor element (`room{n}`, `pass{n}`: walls, floor and ceiling are one part, `AirShell`): a hit holes the
  compartment (`CfgKey.Hole`, m2: `HolePerDamage` a point of damage, at most 4 m2), and a wrecked shell is a 4 m2 breach. The shell part
  also keeps the compartment's gas for the save (`CfgKey.AirGas`, kg; -1: never stepped, it comes full).
- **Spider cuts** (phase A3, Karl 2026-11-30; `GameSpiderCutter.cs`, `ShellCutter.cs`): a Spider's cut leaks through its kerf while it is
  cut (0.2 cm2 once pierced, then 3 mm wide along the kerf, 36 cm2 at most) and through its 0.3 m square hole (0.09 m2) once the plug is
  out: to outside, or into the next compartment when it goes through a wall between two (a pair way). The record on the body (sent as
  `CBodyKind.SpiderCuts`, saved in the body's SPCT block) names the compartments behind and in front of it, and the step and the groups
  read it as a way, so the bulkheads and the life support see it. The plug blows out towards the lower pressure; a Spider crawls through
  once less than 0.3 atm pushes across the hole. A big room vents slowly through 0.09 m2 (Engineering, 243 m3: half in 16 s); a cabin of
  30 m3 in about 2 s.
- **Ways** come from the designer's own checks (`DesignScene.Check.Ways`): doorways (every doorway the designer adds now gets a sliding
  leaf, `adoor{a}.{b}`; a placed door is `door{id}`), shafts and risers' wells (always open), passages' ends, and the sockets out of the
  ship: a socket's leaves (each its share of the opening; a boarding hatch's lid in series with its floor cover), a gangway or ladder
  socket's own sliding door, a lift platform's or ramp deck's deck (shut while stowed on its joint), or open with a note when it has none.
  Windows out (Hull window pieces and rooms' glass walls and canopies) are glass: shut while the pane holds, open once it shatters. A pane its
  room can't see the sky through (a wall or the skin whole behind it) is no way at all.
- **An airlock** is an Airlock room, or a room of 30 m3 or less with a door out and a door in and nothing always open into the ship.

## The seal gate

Once a design is made, off the game's thread, `DesignAirLeaks` casts rays from points inside each compartment as `--design-check --gaps`
does: a ray that meets nothing left through a hole you could see the sky through. A compartment's share of such rays becomes a leak always
open to outside (`AirLayout.Leak`, 20 cm2 to 1 m2), so a room the designer left open can't count as sealed. It logs `[air] "NAME": ROOM
leaks to the sky...`; find the hole with `--gaps`. Until it is done a room counts as sealed.

## The air

The server steps each design body ten times a second, spread over the ticks by body (`ShipRooms.Step`, after the seals and lift cells);
a body nobody is within 400 m of steps every 5 s by the same rule. Each way, hole and leak moves air as choked flow, mass rate
`119 * A * (density difference)` kg/s, taken as an exact exponential per pair so a 5 s step is as stable as a tenth's. Outside is nothing
in vacuum (`Eva.Vacuum`), else the planet's air. A body whose air settles sleeps and is looked at every 2 s; a door that moves, a hit or a
rebuild wakes it. A step costs 3-6 us on the Zero Day copies and allocates nothing.

- **Life support.** While the ship's unit works and has stock, each compartment under 1 atm whose group (the compartments open to it)
  isn't open to outside past 50 cm2 is filled at 0.6 kg/s (3 kg/s in all), paid from the stock. An open group isn't filled (its dampers).
  With the stock gone the rooms keep what they hold.
- **Doors.** F on a door across more than 0.05 atm doesn't open it: with the life support it cycles (the thinner side is filled to match,
  or a door out pumps its compartment down into the stock, then the door opens), else it says why. A door out of a compartment group over
  60 m3 isn't cycled (it would pump the room down: go through an airlock). F again within 4 s forces any door open. Crew never force a
  door (`ConstructDoors.Use(..., mayForce: false)`): they start its cycle or wait. Climbing a ladder opens its lids by the same rule.
- **Bulkheads.** A compartment losing air straight out of the ship faster than 0.005 atm/s (a hole, a shattered window, a door forced
  open; not its meshes' own leak, not air moving between rooms) shuts every door of it that is open and wasn't forced in the last 15 s,
  and everyone aboard is told (`RoomAir.Alarm`). They need nothing of the life support.
- **Breath.** Aboard a design you breathe the compartment at your eye: at 0.3 atm or more with the unit working (`ShipRooms.Breathable`,
  `Game.OnShipAir`); outside every compartment, or in a vented one, you breathe what is outside the ship. The vitals panel has a ROOM row
  with its pressure. Crew members (a body, or at their station's seat) hold their breath and choke as a player does unless their body wears
  a suit (`Game.ShipRoomsTick`); on a ship with no Life Support Unit fitted at all they don't (they came for it suited). Ships with no
  rooms keep the whole-ship rule.
- **The wire.** `CBodyKind.Air` (protocol 503): u16 body, u8 count, u16 each compartment's pressure (1/40000 atm), when one moved past
  0.002 atm and every 2 s. Clients don't step the air.

## Checking a design

`--design-check NAME|FILE --air [--ops FILE] [--air-far]` lists the compartments and ways with the part each leaf or glass is, the leak
rays' verdict and a trial of them (glass taken out, each room with a window out must leak), then in space: 20 s with doors shut (sealed
rooms hold), a door out opened against the pressure (cycled, refused, then forced), the biggest room's shell holed (its bulkheads shut,
the rest hold), patched and refilled through a door, the step's cost and the wire. `--ops` with `placeInside` lines adds a "Life support
unit" and "Oxygen tanks" to a design that has none.

A design body saved before protocol 503 lacks the new door leaves: those ways count as open and its rooms beside them vent (old saves
needn't load, Karl 2026-11-22: spawn the design again).

Not yet: oxygen apart from pressure (a room's air never goes stale while its unit works), heat, the designer page showing compartments,
a power draw for the unit, and far ships turned into records (they step every 5 s).
