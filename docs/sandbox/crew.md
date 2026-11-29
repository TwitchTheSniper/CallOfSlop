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

What the stats do so far:
- **Engineering** sets an engineer's job time (`CrewPeople.TimeFactor`).
- **Medical** (the best aboard) heals the crew each day.

Helm, Gunnery, Ordnance and Boarding are shown but don't change play yet.

**Faces** (`CrewPortraits.cs`) are pictures of the very body the game draws for that person (BodyModel's look from their name), from the
chest up against a grey card. A crew body's look now ignores the "[Power]" in front of its name, so a hand looks the same whoever
they serve.

## Code

- `Source/Crew/CrewPeople.cs`: the table, names, stats, traits, ranks, shares and signing.
- `Source/Game/GameCrewMuster.cs`: the hall (`HallOf`, `CrewSign`, Msg.CrewHall), berths, `TabTake`, the crew day and leaving.
- `CrewWorld`: per member `Seed`, `Xp`, `Mood`, `Loyal`, `Unfed` and `Dry`, saved (crew save version 4, with each member's home power) and
  on the roster (protocol 504).
- `Source/Constructs/DesignParts.Crew.cs`, `Source/ShipDesigner/DesignFurnishings.cs` (`Crew console`), `Source/UI/UiCrewMuster.cs`,
  `Source/App/Program.SandboxCrewMuster.cs`.
- Window tool: `crewmuster hall [POWER] | sign N | day | take [POWER] N | open [hall]` (host test states).

## Not yet

- Survivors pulled from wrecks as people to sign.
- Helm, Gunnery, Ordnance and Boarding having an effect, and hands picking jobs by their stats.
- Raiders costing you standing with others when you sign them.
- A faction's uniform on its people (only the space suit exists as a uniform).
