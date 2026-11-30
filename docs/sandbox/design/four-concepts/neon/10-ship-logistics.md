# 10. Ship logistics: tubes, rail totes, ready stocks and far-ship timelines

This section specifies internal ship logistics: how finished items (ammo cans, turret shells, filter cassettes, med kits, food packs, data cards, scrap) move automatically from ship stores to consumers along the service network built in sections 06–09. It replaces the Smart terminal's hidden magic chutes with real pneumatic tubes, keel/spine rail totes and gun hoists that take time, consume stock, and can be cut in combat.

Everything marked **checked** was read in `specs/logistics.md`, `concepts/ship-logistics.html` and `designs/*.json`. Anything not opened is marked UNVERIFIED.

## 10.1 Decisions already made (fixed)

* **No parts production:** factories belong to another developer (TwitchTheSniper). Logistics only moves finished items inside a single ship. Cargo brought aboard at a cargo hatch lands in the Hold and joins ship stock.
* **No magic:** every item exists in a store, inside a carrier in transit on an edge, or in a consumer's ready stock. If a tube or rail edge is cut while a carrier is due to cross it, the carrier and its item are lost.
* **Stores are existing storage pieces:** shelf bays, store racks, storage bins, and `STO`/`FOD`/`TLS` hull cabinets. Nothing new is placed to mark a store.
* **Guns stop when empty (lean taken):** when a PDC ready box or turret ready rack hits 0, the weapon stops firing until a tote arrives.
* **Far away it costs nothing:** ships with no player within 400 m simulate stocks as rates on a timeline, never spawning carriers.

## 10.2 Data format (`Constructs/Logistics.json`)

New data file (format `call-of-slop-logistics/1`), parsed at startup by `Source/Constructs/LogisticsDefs.cs` (bad files refused with a reason, zero runtime reflection):

```json
{
  "format": "call-of-slop-logistics/1",
  "limits": {
    "tubeMaxKg": 3.0, "tubeSpeed": 6.0, "maxTubeCarriers": 6,
    "toteMaxKg": 20.0, "toteSpeed": 3.0, "maxRailTotes": 3,
    "shellSpeed": 2.0, "longRouteWarnM": 45.0
  },
  "items": [
    { "id": "ammo_can",     "part": "PDC Ammo Can",    "kg": 9.0,  "way": "tote" },
    { "id": "turret_shell", "part": "Turret Shell",    "kg": 14.0, "way": "tote" },
    { "id": "food_pack",    "part": "Ration Pack",     "kg": 1.5,  "way": "tube" },
    { "id": "cassette",     "part": "Filter Cassette", "kg": 2.0,  "way": "tube" },
    { "id": "med_kit",      "part": "Med Kit",         "kg": 1.0,  "way": "tube" },
    { "id": "data_card",    "part": "Data Card",       "kg": 0.1,  "way": "tube" },
    { "id": "water_filter", "part": "Water Filter",    "kg": 1.2,  "way": "tube" },
    { "id": "scrap",        "part": "Metal Scrap",     "kg": 2.5,  "way": "tube" },
    { "id": "metal_ingot",  "part": "Steel Ingot",     "kg": 12.0, "way": "tote" }
  ],
  "consumers": [
    { "piece": "PDC socket",    "item": "ammo_can",     "max": 4, "askAt": 2, "priCruise": 3, "priCombat": 1 },
    { "piece": "Turret ring M", "item": "turret_shell", "max": 6, "askAt": 2, "priCruise": 3, "priCombat": 1 },
    { "piece": "Life support",  "item": "cassette",     "max": 2, "askAt": 1, "priCruise": 0, "priCombat": 0 },
    { "piece": "SCR",           "item": "cassette",     "max": 2, "askAt": 1, "priCruise": 0, "priCombat": 0 },
    { "piece": "H2F",           "item": "water_filter", "max": 2, "askAt": 1, "priCruise": 0, "priCombat": 0 },
    { "piece": "Mess",          "item": "food_pack",    "max": 6, "askAt": 1, "priCruise": 1, "priCombat": 3 },
    { "piece": "Med bay",       "item": "med_kit",      "max": 3, "askAt": 2, "priCruise": 2, "priCombat": 2 },
    { "piece": "MED",           "item": "med_kit",      "max": 3, "askAt": 2, "priCruise": 2, "priCombat": 2 },
    { "piece": "Bridge",        "item": "data_card",    "max": 2, "askAt": 1, "priCruise": 4, "priCombat": 4 }
  ]
}

```

Exact part names in `"part"` are UNVERIFIED against `Constructs/Parts` and must be matched to existing part names (or aliased) during implementation.

## 10.3 Three ways things move

| Way | Weight limit | Speed | Allowed edge classes | Concurrency cap / ship | Visual & endpoints |
| --- | --- | --- | --- | --- | --- |
| **Tube** | `<= 3.0 kg` | `6.0 m/s` | Any edge with `HasTube` (`KeelCrawlway`, `SideGallery`, `SoffitDuct`, `DorsalDuct`, `Riser`, `Chase`, `SillDuct`, `PortBranch`) where `(EdgeCut & 4) == 0` | **6** carriers | 0.15 m teal canister (`#178a8f`) visible through translucent teal tubes; passes `TubeGate` at bulkheads without air leak; lands at room `Tube port` or cabinet rear port. |
| **Rail tote** | `<= 20.0 kg` | `3.0 m/s` | Any edge with `HasRail` (`KeelCrawlway`, dorsal spine crawlway, hoist `Riser`, weapon-mount `PortBranch`) where `(EdgeCut & 8) == 0` | **3** totes | 0.38 x 0.26 x 0.34 m orange box (`#d8742a`) hanging from port I-beam rail; lifted vertically by riser and gun hoists (`HOIST - PDC AFT`). |
| **Shell** | `<= 3 kg` (0.1 lift) | `2.0 m/s` | All walkable edges | Free NPC gated | Loads gun ready box from hoist landing, fits delivered cassette at machine hatch, splices cut tube/rail edges. |
| **Cargo** | `> 20.0 kg` | - | Rooms / corridors | - | Moved by a player or Half Shell (includes torpedoes, per lean). |

## 10.4 Dispatch state machine (`Source/Constructs/ShipLogistics.cs`)

### Runtime data (pre-allocated per designed ship, zero per-tick allocations)

```csharp
public struct ReadyStock // fixed array ReadyStocks[32] per ship
{
    public byte NodeId;       // consumer network node
    public byte ItemIdx;      // index into Logistics.json items
    public byte Stock;        // current units ready (0..Max)
    public byte Max;
    public byte AskAt;        // reorder threshold
    public byte Pending;      // units currently in flight to this consumer
    public byte Flags;        // bit 0: blocked (no route), bit 1: empty logged, bit 2: isWeapon
    public ushort PartOrComp; // weapon mount part id or room/cabinet id
}

public struct LogisticsCarrier // fixed array Carriers[9] per ship (6 tube + 3 tote)
{
    public byte Active;       // 0 free, 1 tube, 2 tote
    public byte ItemIdx;
    public byte TargetStock;  // index into ReadyStocks (or 0xFF for store/recycler return)
    public byte PathLen;      // number of edges in Path (max 24)
    public byte PathPos;      // current index in Path
    public fixed byte Path[24]; // edge indices along the route
    public float EdgeT;       // 0..1 progress along Path[PathPos]
    public float Speed;       // 6.0 or 3.0 m/s
}

```

Total memory per ship: ~1.1 KB, allocated once at ship spawn.

### Dispatch loop (server authoritative, runs at **2 Hz**, staggered by `body.Id % 30`)

1. **Advance active carriers:**
* Advance `EdgeT += Speed * 0.5f / edge.Length`.
* **Cut check:** if the current edge `e = Path[PathPos]` or any remaining edge ahead in `Path` has its transport bit set in `ShipNetworkState.EdgeCut` (bit 2 for tube, bit 3 for rail):
* If the cut is on a future edge, attempt one re-route from the current node to `TargetStock.NodeId`. If a bypass exists (e.g. via the second riser), splice the new `Path` in place.
* If the cut is on the **current edge** (or no bypass exists and the carrier hits the cut end): **carrier and item are lost** (`Active = 0`, `ReadyStocks[TargetStock].Pending--`, post log `CARRIER LOST AT FR <z>: <ITEM>`).


* **Arrival:** when `PathPos == PathLen`:
* Increment `ReadyStocks[TargetStock].Stock` (clamped to `Max`), decrement `Pending`, clear `empty` flag, free slot (`Active = 0`).
* If `TargetStock` is a weapon mount (`PDC socket` / `Turret ring M`), feed the ammo directly into the weapon's ready box (`ConstructWeapons`, UNVERIFIED exact field) and animate the hoist/ready-box lamp.
* If `TargetStock` is `Recycler`, feed scrap into the Recycler's hopper (`Recycling`, UNVERIFIED); when the Recycler outputs a `metal_ingot`, queue a reverse tote job back to the nearest `Hold` / `STO` store.




2. **Collect requests:**
* Scan `ReadyStocks`. A consumer asks when `Stock + Pending <= AskAt && Stock + Pending <= Max - 1`.
* Sort asking indices in place (insertion sort on `stackalloc byte[32]`) by priority:
* **Life Support (`LSU`, `SCR`, `H2F`):** always priority `0`.
* **Combat mode** (ship in alert / weapons fired in last 30 s): Guns `1`, Med `2`, Galley `3`, Bridge `4`.
* **Cruise mode:** Galley `1`, Med `2`, Guns `3`, Bridge `4`.




3. **Assign carriers:**
* For each asking consumer, check concurrency cap (`tubeCount < 6` for tube, `toteCount < 3` for tote).
* Run zero-allocation Dijkstra over `ShipNetwork` edges matching `HasTube && (EdgeCut & 4) == 0` (or `HasRail && (EdgeCut & 8) == 0`) from every store node (`Hold`, `Magazine`, `Spares`, `STO`, `FOD`, `TLS`) that currently holds `>= 1` unit of `ItemIdx` in its `ConstructStorage`.
* Pick the nearest store with a working route. Deduct 1 unit from that store immediately ("no magic"), increment `Pending`, fill a `LogisticsCarrier` slot.
* If the route length exceeds `45 m`, post a subtle Engineer log line: `<ITEM> FOR <CONSUMER> REROUTED (<len> M)`.
* If no store has stock or all routes are cut, set `Flags |= Blocked` and log once.



### Smart terminal chutes

Today, Smart terminals pull items instantaneously from any store on the ship through hidden wall chutes. With Logistics active:

* Pulling an item `<= 3 kg` at a Smart terminal dispatches a real `tube` carrier from the nearest store to the terminal's room `Tube port` (arrives in `distance / 6.0` seconds).
* If the tube route to the store is cut, the Smart terminal refuses the pull with `TUBE ROUTE CUT - FETCH BY HAND`.
* Items `> 3 kg` still require a rail tote to a keel/hoist drop or manual carry.

## 10.5 Far-ship simulation ("rates on a timeline")

When no player is within **400 m** of a designed ship:

* All active `LogisticsCarrier`s finish their remaining ETA analytically (no 2 Hz loop runs).
* Every `FarSeconds` (`5.0 s`, matching `ShipRooms.Step`), for each consumer with a non-zero consumption rate (e.g. LSU cassettes, crew food):
* Compute `consumed = rate * dt`.
* If an uncut route to a store with stock exists (cached boolean updated only when `ShipNetworkState.Dirty`), deduct `consumed` directly from store stock and keep `ReadyStock` topped up.
* If the route is cut or the store is empty, drain `ReadyStock` to 0 (and weapons/LSU stop accordingly).


* Result: **zero carrier simulation** and **< 1 microsecond per 5 s** on far ships, with exact conservation of items when a player returns.

## 10.6 Worked examples

### Courier skiff (first build target)

* Tube-only network along starboard and port cabinet chases plus the sill duct under the airlock door. No keel, no rail, no guns.
* Stores: `TLS` (Tools and spares) and `FOD` (Food stores) cabinets.
* Consumers: `SCR` (cassettes), `H2F` (water filters), `MED` (med kits), galley shelf (food packs).
* First test: drop a `Filter Cassette` into `TLS`; within 2 s a teal carrier zips along the chase tube and lands in `SCR`.

### Zero Day cockpit window (`designs/Zero Day 271126 cockpit window.json`)

* Keel rail (`z = 9.5..42.5`), spine rail (`z = 9.5..34.5`), risers with hoists at frames `14` and `33.5`, soffit tube (`z = 5..33`).
* Stores: `Port hold` (`food_pack`), `Torpedo room` / Magazine (`ammo_can`, `turret_shell`), `Spares` (`cassette`, `med_kit`, `data_card`).
* Consumers: `PDC fwd` (`z = 9.5`), `PDC aft` (`z = 39`), `Turret ring M` (`z = 21.4`), `Life Support`, `Mess`, `Med bay`, `Bridge`.
* **Cut test (`K24-K29` at frame 27):** cuts the keel between Magazine and Engineering. `PDC aft` ammo totes automatically reroute up the forward riser (`z = 14`), along the spine crawlway, down the aft riser (`z = 33.5`) and aft along the keel (`> 45 m`, logged as rerouted). If both the keel and spine are cut, `PDC aft` fires its 4 ready cans and stops until a Service Shell splices the line.

## 10.7 Host vs client, wire, saves and cost per tick

### Wire format (`ProtocolVersion` bump)

* `Msg.Logistics` (appended to `enum Msg : byte`): sent to clients within 400 m on carrier spawn, reroute, loss, or arrival.
* Carrier spawn: `u16 body, u8 slot, u8 active, u8 itemIdx, u8 pathLen, byte[pathLen] path` (~12–30 bytes, reliable ordered).
* Stock update (on change, max 2 Hz): `u16 body, u8 count`, then per changed stock `u8 idx, u8 stock, u8 pending, u8 flags`.


* **Host vs client:** host owns all store deductions, carrier routing, cut losses, and weapon ammo feeds. Clients smoothly animate visible teal tube carriers along translucent tubes, orange totes along the port keel rail and gun hoists, and live stock bars on the Engineer's panel.

### Saves

`ReadyStocks[32]` and active `Carriers[9]` (total ~450 bytes per ship) are saved in the construct body's record in `WorldSaveBodies`. No new save file.

### Cost per tick

* **Server (nearby ship):** 2 Hz step, staggered by `body.Id % 30`. Advancing <= 9 carriers + checking <= 32 ready stocks takes **< 15 microseconds**; Dijkstra runs only on new dispatch (< 15 microseconds on stack buffers). Zero per-tick heap allocations.
* **Server (far ship):** < 1 microsecond every 5 s.
* **Client:** renders <= 9 moving carrier/tote meshes per nearby ship using instanced transforms; zero per-frame allocations.

## 10.8 Build order and hand tests

1. Add `Constructs/Logistics.json` and `LogisticsDefs.cs` (strict parser, refusal logging).
2. Add `ShipLogistics.cs` (`ReadyStock`, `LogisticsCarrier`, 2 Hz dispatch loop, Dijkstra over `HasTube`/`HasRail`, cut-loss handling, far-ship timeline).
3. Wire existing storage pieces (`ConstructStorage`), weapon ready boxes (`ConstructWeapons`), `Life support` / `SCR` / `H2F` cabinets, Smart terminal chutes, and the `Recycler` waste/ingot loop.
4. Add client rendering for translucent tube carriers, keel/spine rail totes, `TubeGate` pass-through animation, and PDC/turret hoist movement; add Logistics stock board tab to the Engineer's panel (`UiServicesMap.cs`).
5. Add `Msg.Logistics`, world save persistence, and bump `ProtocolVersion`.

**Hand tests (throwaway `--save-dir`):**

* **Courier skiff:** drop 1 Filter Cassette into the `TLS` cabinet; verify a teal carrier travels the chase tube and refills `SCR` (`stock` increments, `TLS` decrements). Cut the chase tube with a Spider or weapon; verify carrier stops and `SCR` logs `NO ROUTE`.
* **Zero Day combat test:** switch to combat / fire `PDC fwd`, `PDC aft` and `Turret ring M`; verify orange totes ride the keel/spine rails and hoists, and that cutting `K24-K29` triggers a reroute via frame 14/33.5 risers. Cut both routes and verify `PDC aft` stops firing at 0 ready cans.
* **Multiplayer (`--net host` + `--net join:IP`):** verify joined client sees carriers, totes, and stock bars match the host; save and reload mid-delivery and confirm the carrier resumes without duplicating or losing its item.
* **Far ship:** fly > 500 m away for 60 s, return, and verify LSU cassettes and food stores consumed at the exact timeline rate with zero CPU spike.

## 10.9 Risks and open questions

* **Risks:**
* Item duplication or loss across save/reload or store edits: deduct from `ConstructStorage` atomically on dispatch and store `Carriers[]` in the same body save block so store + carriers + ready stocks always sum to the exact total.
* Smart terminal latency frustrating players during base building: keep the 6 m/s tube speed fast enough that a 30 m ship delivers in 5 s, and allow instant manual pickup directly from any storage piece.
* Weapon fire integration (`ConstructWeapons` ready box): UNVERIFIED how existing PDC/turret turrets draw ammo from magazines; must cleanly replace or wrap the existing direct magazine feed so weapons do not double-draw.


* **Open questions (defaults taken):**
* Guns stop when ready box is empty: **Default:** yes (prototype lean).
* Hand-send tube port (hospital-style drop-and-send to any room): **Default:** no in B5; can be added later as a UI action on `Tube port`.
* Torpedo loading rail: **Default:** no; torpedoes (> 20 kg) stay cargo.
