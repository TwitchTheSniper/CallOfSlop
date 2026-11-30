# Machine service hatches

Sean, 2026-11-29. The design page with the drawings is the "Machine service hatches" Artifact
(https://claude.ai/artifact/Hn6RKgRj2weyAN1iP9mCEc). This file says what the game does and where the code is.

## The rule

Maintenance is optional. A machine that is never serviced works exactly as it always did. Servicing it gives it boosts, and the boosts
fade back to normal as grime builds with use. Nothing reads a machine's Tune to make it worse than normal: `ServiceTable.Parse` refuses
a boost that would.

## What a player does

1. Build a **Service Shell** (a robot shell at a tenth of a person's size, 0.18 m: frame "Service" in `Constructs/Shells.json`, part from
   `ShellParts.ServiceShell`). It hops about twice its height (`"jump"`) and climbs ledges up to 0.3 m (`"climb"`). It is not in any
   survival start. A **Micro Shell Pod** (bolted or flush, a Tiny pod drawn at 0.3) parks it.
2. Wake in it from a Shell Control Chair and walk it to a machine's yellow hatch. The first machine is the **Life Support Unit**: its
   hatch is low on its front.
3. Press F at the hatch. The shell goes into the machine's level (the **Scrubber Stack**): updrafts lift it, the sump washes it back to
   the entry ledge, the hot pipe wears its plating (in Survival), and the drop chute by the entry takes it back out of the hatch.
4. Press F on a **Filter Cassette** in the filter bank. With no spare it is cleaned (4 s, to 80%). With a Filter Cassette in the
   inventory or in hand it is swapped (2 s, to 100%, the spare is used). A cassette's colour shows its slot's Tune.

Up to 8 shells may be in one level at once. Levels work in Survival and Creative.

## Tune and boosts

- Each slot keeps a Tune of 0 to 100 on the machine, in two hidden settings it never otherwise has (`CfgKey.ShellWear0/1`, two slots a
  setting). It rides saves, blueprints and CBody.
- The machine's Tune is the slots' mean. Its boosts go in line from 1 at Tune 0 to the file's `"atFull"` at 100.
- The Life Support Unit at full Tune: the air a person breathes aboard x0.8, the tanks' refill in a planet's air x1.25, a suit's fill from
  the ship x0.67. A body takes its best-tuned working unit (`ServiceTable.Boost`).
- Grime: every person breathing through a tuned unit takes Tune off it, 100 points over the machine's `"grime"` person-hours (40), a
  whole point at a time from the most tuned slot (`Game.ServiceGrimeStep`).

## Code

- `Constructs/Service.json`: levels (part, entry, zones, slots) and machines (part, hatch, reach, level, grime, tasks, boosts).
- `Source/Constructs/ServiceTable.cs`: the file, Tune read and write, boosts, the level a body is, the draught at a point.
- `Source/Game/GameService.cs`: F at a hatch, the pocket (the level part and its slot parts as held bodies 300 m above the machine, turned
  a quarter so a rider stays in its frame on its deck's own pull), zones, tasks, leaving, grime. Server only. The pocket's bodies are never
  saved: a shell inside is saved standing at its hatch.
- Both peers: the draught in `ConstructRide.Step` (it holds a rider rising at the zone's speed) and the level's deck pull in
  `ShipGravity.SetRider`. Both go by the body's first part being a level part.
- Parts: `Source/PartKit/Generators/ServiceKitParts.cs` (`service_kit`: Scrubber Stack, Filter Cassette; keep its numbers and
  Service.json's together), the hatch on `EvaParts` LifeSupport, the Filter Cassette's press pattern in `PressParts.Phase2` (Plate die,
  steel with cloth), the Micro pods in `ShellParts.Pods`.

## A new machine

1. A level part in `ServiceKitParts` (group `"Service"`), and the part its slots hold.
2. A level and a machine in `Service.json`. A boost needs a `ServiceStat` and a reader where the machine's number is used.
3. A hatch look on the machine's own part.

## Not done yet

The Service Arm and Spring Leg modules, the Oxygen Generator's hatch, moving louvres and pulsing hot pipes, and a joined client's run
through a level (the host's was tried).
