# 8. Hull cabinets: single-column modular systems and crew-vs-racks fix

This section specifies the Hull Cabinets feature: 0.5 m wide modular columns that fill the sloped hull sides of small ships (such as the Courier skiff) and the outboard room walls of larger ships (such as New Horizon and Zero Day) with working ship systems from the start. It also specifies the mandatory prerequisite fix that stops NPC crews from pulling cabinet fronts and in-wall bays open as they walk past.

Everything marked **checked** was read in the attached code and specs on 2026-11-30. Anything not present in the attached files is marked UNVERIFIED.

## 8.1 Decisions already made (fixed)

* **Standard depths:** 0.30, 0.45, 0.60 and 0.75 m. Cut-to-hull is a per-column trim option only (for when internal volume matters more than swappable insides).
* **Single-column placement:** columns are placed one at a time in the Ship Designer. There is no dragged run tool.
* **Working systems from the start:** batteries, fuel, water, oxygen, scrubbers and stowage feed the ship's real stats and Survival mechanics immediately.
* **Plinth spine media:** air supply, air return, water/coolant loop, and fuel (in a sealed channel with overboard vent) only. Power and data reach every column individually through a **rear plug panel** fed from the service network's wall-edge brackets (section 07).
* **Back faces the network:** on sloped hulls the back opens into the service chase; on straight-walled big ships it sits flush against the outboard room wall with a 0.22 m opening straight into the side gallery (no second gap).
* **Crews must not pull racks open as they walk past:** fixed first, in the same PR.

## 8.2 Prerequisite: crews versus racks and cabinet fronts

### The fault

Today, NPC crew navigation (`BotNav` / `CrewNav`, UNVERIFIED exact file names) treats every upright `DesignMesh.Leaf` event door in a room as a walkable doorway. When a crew member walks past an in-wall bay or a swing-aside cabinet door, they trigger it open and try to route into it.

### The fix (`DesignParts.Doors.cs`, `ConstructDoor.cs`, crew navigation)

Add a 3-bit `LeafRole` tag to every generated door leaf in `Source/ShipDesigner/DesignMesh.cs` (copied by `Mirror` and `Pair`, per `code/ship-designer.md`):

```csharp
public enum LeafRole : byte
{
    Doorway = 0,     // walkable room-to-room or airlock doorway (crews may open and walk through)
    Hatch = 1,       // exterior cargo/boarding/docking hatch
    CabinetFront = 2,// hull cabinet or Wall Bay Socket drawer/flip/swing door (never a doorway)
    NetworkFlap = 3, // 0.22 m skirting flap or bulkhead flap-valve lock (shells only, never people)
}

```

* `DesignParts.Doors.cs` copies `LeafRole` onto the runtime door/panel element's flags.
* Crew pathing and proximity-open checks (`CrewNav` / `GameCrew`, UNVERIFIED) ignore any leaf where `Role != LeafRole.Doorway`.
* This single change fixes existing in-wall bays, all 17 hull cabinet types, and section 07's skirting flaps in one pass.

## 8.3 Column geometry and hull fitting (`Source/ShipDesigner/DesignCabinets.cs`)

### Dimensions (all in metres)

| Parameter | Value | Rule |
| --- | --- | --- |
| Column width | `0.50 m` | Neighbours share a side frame (`0.02 m` thick) and lock with 2 cam latches. A `0.25 m` trim filler closes an odd gap at a bulkhead. |
| Plinth | `0.50 m` deep x `0.12 m` tall | Sits on the room floor under every column. Houses the 4 media spine channels. |
| Tier heights | Base `0.60 m` (`y = 0.12..0.72`), Mid `0.50 m` (`0.72..1.22`), Top `0.40 m` (`1.22..1.62`), Trim close-out (`1.62..ceiling`) | Tiers stop at the room ceiling. |
| Head line & aisle | Front plane sits at the `1.90 m` standing head line under the inner skin | Minimum clear aisle between opposing fronts is `0.70 m` (half aisle `0.35 m`). |
| Standard depths | `0.30, 0.45, 0.60, 0.75 m` | Each tier selects the deepest standard depth that clears the inner skin by at least `0.05 m` (`50 mm`). Inner skin is `0.10 m` inside outer plating. |
| Minimum depth | `< 0.30 m` | Slot cannot take a working cabinet; automatically becomes a `TRM` sloped trim close-out. |
| Base capacity | `0.15` to `0.20 m3` | At standard depth `0.60 m` (0.48 x 0.56 x 0.58 m internal). |
| Rear hatch & opening | `0.22 x 0.22 m` centred at `y = 0.41 m` | Meets the `0.22 m` wall opening directly (zero second gap). Contains the `0.16 x 0.16 m` rear plug panel (power + data). |
| Mouse-hole in side frames | `0.22 x 0.22 m` | Cut in shared side frames at the chase level (`y = 0.12..0.34`) and ledge level (`y = 0.72..0.94`) so Service Shells walk continuously behind a run. |

### Cut-to-hull trim option

Per-column boolean `CutToHull`:

* When `false` (default): cabinet uses the deepest standard depth clearing the inner skin by 50 mm, leaving the service chase (`~0.29 m` midship on the skiff) open behind the base tier and the ledge (`~0.15 m`) behind the mid tier.
* When `true`: the column's back extends to within `0.05 m` of the inner skin using clipped hull-profile quads (`SlantBox` style from `PieceKinds.cs`), increasing stowage/tank volume by ~30% at the cost of **blocking the chase** behind that column (flagged by the broken-shell-road check if it strands a rear hatch).

### Straight-sided hull compatibility

On big ships where the outboard wall stays vertical up to `1.90 m` (such as New Horizon deck 0, where the hull flares out at `x = 5.3..6.0 m`), two adjacent 0.5 m column slots can optionally merge into one `0.90 x 1.90 m` **Wall Bay Socket** to accept existing bay fills. Both Hull Cabinets and Wall Bay Sockets share one unified fill-picker UI.

### Front types and aisle clearance

| Front kind | Motion (`Leaf 0`) | Aisle room needed | Used by |
| --- | --- | --- | --- |
| `SlideOut` | Base drawer on plinth rails | `depth + 0.60 m` | `BAT`, `O2`, `FOD`, `TLS` |
| `FlipDown` | Mid cassette tray hinged at bottom | `0.50 m` | `SCR`, `PDB`, `H2F`, `AVX`, `COM` |
| `FlipUp` | Top hinged panel (opens access to chase) | `0.00 m` | `TRM`, `FAN` |
| `SwingAside` | Side-hinged door (with Twist Latch on `FUL`) | `0.50 m` | `FUL`, `H2O`, `COL`, `STO`, `MED`, `SBY` |

Where an aisle is narrower than `depth + 0.60 m` (e.g. the skiff's 0.70 m nose aisle), the designer automatically offers the `FlipDown` or `SwingAside` front variant of the same cabinet fill. Wear cassettes sit in the upper half of a cabinet and consumable drawers below.

## 8.4 The 17 cabinet fills and working system integration

All 17 fills are declared in a new data-driven table `Constructs/Cabinets.json` (format `call-of-slop-cabinets/1`, loaded by `Source/ShipDesigner/CabinetDefs.cs` and shared by the game). Each column socket behaves like a Wall Bay Socket: in game, pressing `F` with a fill part (or picking from the fit panel in Creative / Ship Designer) clips the base cabinet back on plinth rails until it blind-mates with the spine and rear plug panel; mid and top tiers drop onto 2 locating pins and feed through a rear corner riser from the tier below.

| Key | Name | Tier | Front | Spine media | Rear plug | Working system behaviour (live from day 1) |
| --- | --- | --- | --- | --- | --- | --- |
| `BAT` | Battery drawer | Base | SlideOut | None | Power (in/out), Data | 2 LiFe modules, **10 kWh** capacity. Feeds `ConstructPower` grid and acts as a power source on the service network (holds DC bus if reactor is down; primary power on skiff). |
| `PDB` | Power board | Mid | FlipDown | None | Power, Data | Breaker panel for its stretch of wall + shore-power inlet. Lets crew isolate/reset a group of columns from the aisle. One placed at each end of a run (lean taken). |
| `COL` | Coolant pump | Base | SwingAside | Water/coolant | Power, Data | Circulates ship coolant loop; increases radiator heat rejection (`ConstructHeat`, UNVERIFIED). |
| `FUL` | Fuel cabinet | Base | SwingAside (Twist Latch) | Fuel (sealed + overboard vent) | Data (level) | Bladder in sealed steel box, **150 L** fuel (`ConstructFluid`). Front gauge window + shut-off valve. |
| `H2O` | Water tank | Base | SwingAside | Water | Data (level) | **160 L** potable/coolant water (`ConstructFluid`). Also adds minor radiation/ballistic shielding to cabin. Front fill point. |
| `H2F` | Water reclaimer | Mid | FlipDown | Water | Power, Data | Filter + UV lamp; recycles grey water back into the `H2O` spine loop. |
| `O2` | Oxygen bottles | Base | SlideOut | Air supply | Data | 3 high-pressure bottles (adds `ShipAir` oxygen stock, 150 kg / 1500 air units). |
| `SCR` | CO2 scrubber | Mid | FlipDown | Air return & supply | Power, Data | Fan + 2 Filter Cassettes; scrubs cabin CO2. Reuses the existing `Scrubber Stack` service level. |
| `FAN` | Air handler | Mid/Top | FlipUp | Air supply | Power, Data | Circulates cabin air; dust filter. **A run containing `O2` + `SCR` + `FAN` counts as a working `Life support unit**` in `ShipRooms` / `ShipAir`. |
| `AVX` | Flight computer | Base/Mid | FlipDown | None | Power, Data | 3 card slots; provides flight guidance/nav data source on the network. |
| `COM` | Comms & sensors | Mid | FlipDown | None | Power, Data, antenna lead | Radio, transponder and short-range sensor feed; antenna lead runs up the chase. |
| `STO` | Stowage locker | Any | SwingAside | None | Data | Shelves/bins registered as a **store** for Smart terminal and Ship Logistics (section 10). |
| `FOD` | Food stores | Base | SlideOut | None | Data | Ration packs; registered as a food **store** for Logistics. |
| `MED` | First aid | Mid | SwingAside | None | Data | Med kits and stimpacks; `F` heals player or dispenses kit. |
| `TLS` | Tools & spares | Base/Mid | SlideOut | None | Data | Holds spare cassettes, filters, seals and cable; registered as a spares **store** for Service Shells and Logistics. |
| `SBY` | Shell bay | Base | SwingAside | None | Power (charging), Data | **Counts as a network `Nook`.** Holds 2 Micro Shell Pods at the back (Service Shells), 1 Tiny Shell Pod at the front (Half Shell / Spider), and a spares bin. Includes a 0.6 m riser with 0.25 m rungs to the ledge. |
| `TRM` | Trim panel | Top | FlipUp | None | Light only | Sloped close-out, grab rail and warm LED strip. Lifts off for manual chase access. |

Every cabinet reports its fill level, wear (0..255) and Tune (0..100%) over the data network to the Engineer's panel and Smart terminal. If a column's rear plug is unplugged (by a Spider stinger) or its gallery data cable is cut, its readout shows `NO DATA`.

## 8.5 Ship Designer placement, checks and faction finishes

### Data structure (`ShipDesign.cs`)

Stored under `"cabinets"` in the design JSON (hand-serialised via `System.Text.Json.Nodes`):

```json
"cabinets": [
  {
    "id": 401, "room": 7, "side": 1, "z": 3.25,
    "cutToHull": false, "finish": "Traders",
    "base": { "key": "SBY", "front": "SwingAside" },
    "mid":  { "key": "PDB", "front": "FlipDown" },
    "top":  { "key": "TRM", "front": "FlipUp" }
  }
]

```

* Deleting a room clears all cabinets referencing `room` (per `code/ship-designer.md` ids rule).
* Placement UI (in both `UiShipDesignerPlan.cs` and `tools/ship-designer/wwwroot/index.html`):
1. Pick a cabinet fill in Pieces -> Cabinets, then click an outboard hull side or room wall in Plan.
2. Snaps to the 0.5 m grid along the hull and to adjacent columns. Doors, airlocks and window sockets refuse overlap.
3. Clicking above an existing column stacks the next tier (`mid`, then `top`); the picker filters to fills valid for that tier and computed standard depth.


* **Faction finishes** (per run or inherited from ship paint style):
* **Traders:** flush matte white fronts (`#e6e9ec`), dark printed ASCII labels, warm top light strip.
* **Militia:** mid-grey stencilled fronts (`#6b7178`), red-tag quick-release latches, armoured plates on `FUL` and `O2`.
* **Salvagers:** mixed panel colours, webbing cargo straps across `STO`/`FOD`, occasional missing door leaves.



### Designer checks (`Source/ShipDesigner/DesignCheck.Cabinets.cs`)

| Check | Condition | Severity | Message (ASCII) |
| --- | --- | --- | --- |
| Fuel next to battery | `FUL` column adjacent (within 0.5 m) to `BAT` without a firebreak (`H2O` or `STO`) | Error | `Fuel cabinet next to Battery at frame <z>` |
| Fuel near door | `FUL` column within 1.5 m of any door or airlock, or not against outer hull | Error | `Fuel cabinet too close to door at frame <z>` |
| Narrow aisle | Clear aisle between opposing cabinet fronts < 0.70 m | Error | `Cabinet aisle under 0.7 m at frame <z>` |
| Broken shell road | A `cutToHull: true` column blocks a chase with rear hatches behind it, or a run has no reachable `SBY` / `Nook` | Warning | `Broken shell road behind cabinets at frame <z>` |

The Ship Designer stats card sums cabinet battery kWh, fuel L, water L, O2 capacity and air turnover into the ship's totals.

### Worked example: Courier skiff (`designs/courier-skiff.json`)

Cabin floor `0.25 m`, ceiling `2.55 m`, `z = 3.25..11.25 m` (16 columns per side, 0.5 m each):

* **Starboard (`side = +1`):** `AVX/COM`, `STO/COM`, `SBY/PDB`, 3x `BAT`, `BAT/MED`, 3x `H2O` (firebreak), 4x `FUL`, `COL`, `PDB` at stern end.
* **Port (`side = -1`):** 3x `O2/SCR`, `FOD/FAN`, 1.0 m airlock door gap (columns 9 and 10, crossed underneath by a `SillDuct` + `FlapValve`), then `STO` / `TLS` to stern with `PDB` at end.
* Nose aisle stays >= 0.70 m; `H2O` separates `BAT` from `FUL`; `O2` + `SCR` + `FAN` satisfies Life Support.

## 8.6 Host vs client, wire, saves and cost per tick

### Wire and saves (`ProtocolVersion` bump)

* **Design elements:** cabinet column frames, plinths, doors (`LeafRole.CabinetFront`) and rear plug panels build deterministically from the design JSON on host and client alike (`DesignParts.Cabinets.cs`).
* **Runtime state per cabinet fill (`CabinetState`):** 4 bytes per active fill (`u8 wear, u8 tune, u16 level` — e.g. Wh, mL or item count) stored in a flat array on `Construct`.
* **On change (`Msg.CabinetState`, appended to `enum Msg : byte`):** `u16 body, u16 colIndex, u8 tier, u8 wear, u8 tune, u16 level` (9 bytes, reliable ordered; sent on 1% change or interaction).
* **Fill swap (`CActKind.CabinetFit`, appended):** player presses `F` on a column slot with a fill item; server validates tier/depth/power-off, swaps the fill, and broadcasts `Msg.CabinetState`.
* **Saves:** `CabinetState[]` saved in `WorldSaveBodies` with the construct body. No new save file.

### Cost per tick

* **Server:** cabinets aggregate into the ship's existing `ConstructPower`, `ConstructFluid` and `ShipAir` pools when built or when a column is cut/unplugged (`ShipNetworkState.Recompute`). Steady-state tick cost is **< 2 microseconds per ship** (1 Hz wear/grime increment on active systems only). Zero allocations.
* **Far ships:** aggregate capacities and consumption rates feed the exact same far-ship timeline used by `ShipAir` (every 5 s) and section 10 Logistics.

## 8.7 Build order and hand tests

1. Implement `LeafRole` in `DesignMesh.cs` and `DesignParts.Doors.cs`; update crew nav so NPCs never open `CabinetFront` or `NetworkFlap` leaves.
2. Add `Constructs/Cabinets.json` and `CabinetDefs.cs` (all 17 fills, depths, front types, recipes in `Assembling.cs`, Tab categories in `Categories.json`).
3. Implement `DesignCabinets.cs` (single-column geometry, 50 mm skin clearance, 1.9 m head line, 0.22 m mouse-holes, rear plug panels, plinth spine, `CutToHull` trim, faction finishes).
4. Wire `DesignNetwork.Route.cs` to create `Chase`, `Ledge`, `SillDuct` and `SBY` `Nook` nodes from placed cabinets; add `DesignCheck.Cabinets.cs`.
5. Add single-column placement UI and shared fill picker to `UiShipDesignerPlan.cs` and `tools/ship-designer/wwwroot/index.html`.
6. Implement `DesignParts.Cabinets.cs` and runtime system hooks (`ConstructPower`, `ConstructFluid`, `ShipAir` O2+SCR+FAN LSU rule, `STO`/`FOD`/`TLS` store registration, `SBY` pods).
7. Add `Msg.CabinetState`, `CActKind.CabinetFit`, world save persistence, and bump `ProtocolVersion`.

**Hand tests (throwaway `--save-dir`):**

* Place a crewed ship with Wall Bay Sockets and cabinets; walk an NPC crew member down the aisle and confirm zero cabinet fronts or racks are pulled open.
* Lay out the Courier skiff's 16+16 columns in both the game designer and web designer; verify fuel-next-to-battery and aisle checks trigger when violated and clear on the valid layout.
* Run `--design-check "courier-skiff.json" --gaps --air --network`; verify zero sky leaks, zero coplanar face warnings, and a working LSU from `O2 + SCR + FAN`.
* `--window-shot skiff-cabinets.png --design "courier-skiff"`: open a SlideOut drawer, FlipDown tray and SwingAside door; unplug one `BAT` column's rear plug from the chase and verify only that column goes offline while the rest of the run stays powered.

## 8.8 Risks and open questions

* **Risks:**
* Sloped hull clipping on tight noses (e.g. skiff `z = 3.25`) may leave thin sliver boxes under 1 cm that PartKit/collider builders reject; clamp minimum box thickness to 16 mm and fall back to `TRM` whenever depth < 0.30 m.
* `toHull: true` rooms with cabinets on curved walls must offset cabinet backs from outer hull plating by at least 50 mm (`HullSideOff` lesson in `code/ship-designer.md`) so the outer shell never pokes through.


* **Open questions (defaults taken):**
* Power board (`PDB`) role: **Default:** breaker panel for its stretch of wall + shore-power inlet, one at each end of a run.
* Do `STO`/`FOD`/`TLS` cabinets use the existing `ConstructStorage` item UI on `F`? **Default:** yes, opening the drawer/door opens the existing storage panel.
