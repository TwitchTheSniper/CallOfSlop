# Wild zombies and zombies on planetoids

Karl (2026-11-30): Tangle, the jungle moon, "will then be populated with zombies". The Zombies mode stays archived; what
comes back is its zombie (the AI, the horde controller, the clients' zombie stream, the drawing), which Sandbox already
used for its Spawn tab, now at home on a round world.

## The wilds (`Source/Game/GameSandboxWilds.cs`)

A map's `"sandbox"` section may hold `"wilds"` (`SandboxWilds`, MapSandbox.cs; Tangle's comes from
`tools/planets/make_worlds.py`):

| Key | Default | Meaning |
| --- | --- | --- |
| `zombies` | 12 | How many round each person (0 to 64; 0: none). |
| `near`, `far` | 35, 80 | They rise out of the ground between these distances (m), never within 50 degrees of where the person looks unless past 60 m, not in a trunk, a rock or a construct, and not 25 m above or below them. |
| `gone` | 170 | A wild zombie further than this from every person goes. |
| `every` | 3 | Seconds between risings per person while there are fewer (half that under half the count). |
| `runners` | 0.25 | The share that run; the rest walk. |

Survival and Creative alike. Server only: they are ordinary zombies of the Sandbox's horde (nobody's, under the host's
zombie cap and the individual tier's), so clients see them through the zombie stream as any spawned zombie. People are
hunted; spawned bots are not counted as people (enemy bots are on nobody's side, friendly bots fight them).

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
- Not done: the
  stuck watch's later stages (re-path, nudge) need a nav graph, the special types' leaps and climbs still think in world
  +Y (the wilds raise walkers and runners only), and a dead zombie's ragdoll falls along the world's gravity there.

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
not steel. Gibs and ragdolls keep the type's colours. Perching (dropper) and standing dormant as a snag (barkback) or
under water (mire) are the ambush thread's; until then they hunt like the special they come from.

See them: `--window-shot OUT.png --do "ztype mire,stalker,dropper,barkback,hollow,sporer 9; wait 110"` (host: one of
each rising in a row 9 m ahead, facing the eye).

## Trying it

`--wilds-check [--map Tangle] [--at LAT,LON] [--seconds S]` (SelfTestWildsCheck.cs) stands an immune host at the pole and
in Tangle's jungle (5, 100 when named; 30, 60 by default with the pole): a shot at the nearest trunk, a body inside it, a
walk into it, then S seconds of the wilds (raised, sent away, reached the host, stood stuck), the fields (laid, solved,
blocked and reachable cells, their cost warm, a relay after the host steps 30 m) and the tick, to `wildscheck.log`.
On the cloud box, 60 s in thick jungle at 5, 100: 13 raised, 11 reached the host, none stuck, the fields 0.01 ms a tick
(worst 1.25 ms warm, a solve 0.8 ms), the whole tick 0.5-0.75 ms mean.

A window: `--window-shot OUT.png --map Tangle --spawn-at 15802,1405,-2786 --do "wait 60; feetup 0.3; wait 1800; look 0 -5;
shot a"` (`--spawn-at` on a planetoid stands the player on the ground under that point; `feetup` takes noclip off, and a
noclip player isn't hunted).
