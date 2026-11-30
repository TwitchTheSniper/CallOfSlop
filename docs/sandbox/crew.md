# Crew: signing on and keeping hands

Karl, 2026-11-29: crew for your ship, each with a name, a face, stats and veterancy, in an economy with no money. He picked
**upkeep plus shares**: a hand is never paid a wage. They sign on once, and after that they're owed their keep and a share of what the
ship earns.

## In play

- **The crew console** is a Ship Designer interior piece (Pieces > Inside > Crew). It's a wall terminal: use it (F) to open the Crew panel.
- **Roster tab:** each hand's face, name, rank, faction and job, six stats, traits, morale, loyalty and share, and anything wrong
  (they went short, they haven't had a share lately, they want off). The header gives the hands, the berths, and how many crew days of
  food and water the hold has. Buttons: Dismiss, Hold fire / Fire at will, and Sign on for a prisoner.
- **Sign on tab:** the people looking for a berth at the station your ship is **moored at**: 3 to 6 a crew day, from that station's
  power. You can't hire in deep space. Each one asks a signing, paid off your tab with their power or in goods from the hold (as the
  market pays: `TabOrGoods`), and a share of the take. Someone whose people don't think well enough of you won't sign (Militia need a
  standing of 20). You need a free berth for each hand.
- Prisoners are still signed from the Faction window or the roster; friendly NPC crews' hands as before (GameCrewHire.cs).

## The crew hiring bench (debug)

Karl, 2026-11-30: a piece for debugging crew. **Crew hiring bench** (Ship Designer, Pieces > Inside > Crew) is a desk with yellow and black
stripes; use it (F) in game for the Crew panel with the Sign on tab turned to the bench's own hall and a **Debug** tab. Only the host, or
anyone in Creative, can use it (the host refuses the rest). It works the same crew records as play, with every gate off
(`GameCrewBench.cs`, `UiCrewBench.cs`):

- **Sign on:** the bench's hall, 8 people of the power picked on the Debug tab, anywhere (no mooring), signed free, with no berth or standing
  asked. Reroll makes a new hall.
- **Debug, the ship:** the hall's power, Hire 1 / Hire 5 at random, Fill every station (a hand for each station with nobody at or going to it,
  not the couches), Fire all, Crew day now (upkeep, morale, experience, healing; in Creative too), Take 1000 (a take on your tab with the hall's
  power: the shares are paid first, in Creative too), Bodies off / on (this ship's crew stay records at their stations, or walk and sit as
  bot bodies near a person again), and every stat of every member in the world set to one number (`CrewWorld.StatOverride`; the cards still
  show their own).
- **Debug, each hand:** Heal (full health, fed, a share just paid), Hurt (a quarter), Kill (counts as a shipmate lost), Fire, Reseed (their
  stats' spread and traits roll again; name and face stay), Go to station (straight to a free station of that kind, else the first, whose
  hand stands down; Stand down frees them), Home power, and sliders for skill, experience (the rank), morale and loyalty, sent when let go.
  An own crew's pilot gives the helm back unless the ship is in one of your fleet groups, as in play.
- On the wire: `CrewOrder.Bench` on `CActKind.Crew`, then a u8 `CrewBenchOp` and an i32 (protocol 513). Window tool:
  `crewmuster open bench` and `crewbench OP [VALUE] [#K] | show`.

## Keeping them

Every crew day (`upkeep.dayMinutes`, 20 minutes by default), each hand:

- eats `food.units` of produce and drinks `water.units` of water from the ship's bins. Short of either, morale falls hard. Three days
  without water, and they weaken.
- needs a berth: each **Bunk** piece sleeps two (`berthsPerBunk`), plus any old-style rest stations. Past that, morale falls.
- breathes the ship's air (already counted by the pressurised rooms, ShipRooms.cs).
- gains experience (more on a day the ship fought), and grows a little more loyal.
- loses morale after a fight (by their temper), and for each shipmate lost.
- is healed a little, more with a good medic aboard.

**Shares:** every take that puts value on your tab (a station sale, a bounty, a ransom, a contract) pays the crew first. Each hand's
share is their rank's, plus their kind's and their traits', and the whole crew takes at most `shareCap` (50%) of a take. A share
lifts morale. After `dryDays` days without one, morale slides each day. Creative: no upkeep and no shares.

**Leaving:** a hand whose morale falls under their line (their kind's `quitMood`, lowered by loyalty) wants off. They say so, and sign
off the next time the ship is moored at a station. Nobody leaves in space.

## Who they are

`Crew/People.json` (`CrewPeople.cs`) holds the names lists per faction kind, each kind's stat leanings and temper, the traits, the ranks
and the upkeep numbers. A person is made from a few bytes the host and every client share: their name number (its top four bits pick the
names list), a seed, their home power, a skill and their experience. Stats (Helm, Gunnery, Engineering, Ordnance, Medical, Boarding, 5-99)
are skill plus the seed's spread, the kind's lean, the rank's bonus and the traits'. Ranks: Green, Able (300 xp), Veteran (1000) and Old
Hand (2500). A higher rank gives better stats, and the hand asks for a bigger signing and share.

## What the stats do

Karl, 2026-11-29: every stat counts, in ways you can measure (`CrewWorld.StatOf`: their stat, less up to 10 while their morale is under
half: a hand who wants off doesn't try). A ship with no crew record at a seat (a check with no crew) flies and aims true, as before.

- **Helm** (the pilot at the helm; `ConstructShipAi.cs`): the pilot flies by a picture `CrewPeople.HelmLag` old (0.4 s at 5, 0.12 s at 50,
  none from 70), holds the closing speed it wants to within `1 + (99 - Helm) / 25` m/s, jinks in its stand-off band more often the better it
  is (the interval times `TimeFactor`; under 25, `ShipAi.JinkMin`, it doesn't jink at all) and sees a missile coming sooner (flares). The
  helm's fixed guns are aimed with the ship, so they go by the pilot's Helm, not Gunnery. Formation and order flying (`CrewOrders.cs`) and
  the flight computer are untouched.
- **Gunnery** (each gunner, the spotter's place, sensors): a gunner lays the guns off the true lead by a slow wander across the line of sight
  (`CrewPeople.AimErrorDeg`: one sigma 0.6 degrees at 50, 1 degree at 15, a thirtieth at 99) and misjudges the lead by a share of it
  (`LeadError`: 15% at 50), and fires when the guns bear where they think they should. Point defence goes through the same aim.
  Measured (`--crew-check --seconds 40 --range 400 --crew-stat N`, Zero Day Frigate on a flying Zero Day Frigate at about 250-300 m): rounds
  that met a part, 56% at 15, 69% at 50, 77% at 90; against a still target (`--still --range 600`), 24% at 15 and 74% at 90.
- **Under fire:** for 3 s after the ship is shot at (`ShipAi.ShakenSeconds`), a gunner's aim error is up to 75% wider, times their traits'
  `underFire` ("Steady under fire" 0.4, "Hot-headed" 1.4).
- **Engineering** sets an engineer's job time (`CrewPeople.TimeFactor`).
- **Ordnance**: a loader's carries come `TimeFactor` sooner or later, and the racks' launch gap (8 s) goes by the best Ordnance hand aboard.
- **Medical** (the best aboard) heals the crew each day.
- **Boarding** (hand to hand, a crew body's bot brain: `Game.CrewFighter`): aim error and reaction time are a Normal bot's times
  `TimeFactor(Boarding)` (99 about 0.6, as good as a Hard bot; 5 about 1.4), turning speed the other way.

**Hands go to the work they're best at** (`CrewWorld.Fit`, `Sort`): a free hand picked for a station scores its distance less one metre for
each point of the stat the station's work goes by (`CrewPeople.StatFor`), so the better hand gets it unless they're far further off. Every
5 s while the ship isn't fighting or boarded, one hand at a station stands down when a free hand (a spare, or on a couch) would do it at
least 8 m of fit better (`SortMargin`), and the next fill gives it to the best; a seated body stands up beside its seat first.

## Suits

Karl, 2026-11-29: crew put suits on when their room vents (`CrewWorld.SuitLook`, the game's side `GameShipAir.cs`). Once a second, a hand
whose spot can't be breathed goes to the nearest of the ship's **suit lockers** (the Ship Designer's Suit locker piece, or any part with
`eva: locker`), each holding `suits.perLocker` (4), if one is free: the walk there and back (at `CrewWorld.WalkSpeed`) and `suits.donSeconds`
(8, times their traits' `suitUp`: "Spacer born" 0.6, "Ex-Militia" 0.7, "Drinker" 1.3), holding their breath (20 s) meanwhile. **While they're
away their station is unmanned** (`CrewShip.Manned`, `HelmOn`): a vented gun deck falls silent for that long. A suit's air lasts 30 minutes
out of the air and fills again in it; its fill is billed to the ship's air as a person's is. After `suits.offAfter` (60) s calm they put it
back. A crew body wears it (`Player.Eva`, on the roster); a body made for a suited member is suited.

Drilled crews suit up **before** a fight in vacuum: a faction kind with `suitForBattle` (Militia, Mercenaries) goes to battle stations in
suits when its captain engages; the pilot and gunners stay at their posts then (only a vented post sends them). A pilot gone for a suit
leaves the helm holding its last input until they're back (`GraceUntil`).

Measured with `--design-check FILE --air` (a hand standing in the holed room, the rooms stepped): with two lockers added to New Horizon, the
hand 6 m from one is in a suit 20 s after, having held their breath 19 s; New Horizon as shipped has no locker, and the hand chokes.

**Faces** (`CrewPortraits.cs`) are pictures of the very body the game draws for that person (BodyModel's look from their name), from the
chest up against a grey card. A crew body's look now ignores the "[Power]" in front of its name, so a hand looks the same whoever
they serve.

## Code

- `Source/Crew/CrewPeople.cs`: the table, names, stats, traits, ranks, shares and signing.
- `Source/Game/GameCrewMuster.cs`: the hall (`HallOf`, `CrewSign`, Msg.CrewHall), berths, `TabTake`, the crew day and leaving.
- `CrewWorld`: per member `Seed`, `Xp`, `Mood`, `Loyal`, `Unfed` and `Dry`, saved (crew save version 4, with each member's home power) and
  on the roster (protocol 504).
- `Source/Constructs/DesignParts.Crew.cs`, `Source/ShipDesigner/DesignFurnishings.cs` (`Crew console`, `Crew hiring bench`), `Source/UI/UiCrewMuster.cs`, `UiCrewBench.cs`, `Source/Game/GameCrewBench.cs`,
  `Source/App/Program.SandboxCrewMuster.cs`.
- Window tool: `crewmuster hall [POWER] | sign N | station N (the real Sign on at the moored station) | day | take [POWER] N | open [hall]` (host test states).

## Not yet

- Survivors pulled from wrecks as people to sign.
- Suits are timers, not walks: a body doesn't visibly go to the locker (it stays at its station, which is unmanned meanwhile). Suit state
  isn't saved (everyone's out of their suit on a load).
- Ships in orbit (posed, `c.SpaceShip != 0`) have no helm or gun driver, so Helm and Gunnery only show in a fight in the air or on the ground.
- Raiders costing you standing with others when you sign them.
- A faction's uniform on its people (only the space suit exists as a uniform).
