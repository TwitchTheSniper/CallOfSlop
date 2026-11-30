# 7. Service network, part 2: pieces, meshes, cables and cut state

This section turns the network graph from section 06 into physical 3D geometry inside designed ships, routes the ship's power and data cables along the network's edges on wall-edge brackets (never trays), and defines the authoritative runtime cable-cut state shared with the Spider shell (sections 04 and 05), Service Shells (section 09) and Ship Logistics (section 10).

Everything under "today" was read in `code/PieceKinds.cs`, `code/ship-designer.md`, `specs/network.md` and `concepts/network-interior.html`. Anything not opened is marked UNVERIFIED.

## 7.1 What exists today

* Ship Designer pieces are `PieceKind(Name, Group, Where, Socket, Needs, Desc, Draw)` in `Source/ShipDesigner/PieceKinds.cs`, spread into `PieceKinds.All`.
* Game-side registration is `DesignParts.Pieces.cs` (`RegisterPieces`), and room interiors/clipping run in `DesignParts.Rooms.cs`.
* All touching boxes must be offset by 2 to 5 mm to prevent z-fighting (`code/ship-designer.md` and `CLAUDE.md`).
* Every mesh change requires `--design-check FILE --gaps` and `--air` on Karl's designs and New Horizon before and after.
* `DesignMesh` supports `Box`, `Frustum`, `Barrel`, `Quad`, `Leaf(int id, Action)` (for moving doors/flaps), `Pane` (glass), and glow ranges. `Mirror` and `Pair` must preserve all `Glows`, `Panes` and `Leaves` ranges.

## 7.2 Network pieces and meshes (`Source/ShipDesigner/DesignService.cs`)

Network geometry has two sources: **auto-generated runs** built directly from `ShipDesign.Network` edges during `DesignScene` / `DesignParts` assembly, and **placeable `PieceKind`s** exposed in `DesignService.Kinds` (spread into `PieceKinds.All`) for nooks, wall ports, hutches and hatches.

### Auto-generated run meshes (built from `Network.Edges`)

| Edge class | Generated geometry (true size, metres) | Collision & z-fighting |
| --- | --- | --- |
| `KeelCrawlway` | 0.90 m wide x 0.80 m high tunnel. Grating floor (`y + 0.06`, 0.60 m wide), side girders (`x = +-0.45`, 0.02 m thick) with 0.35 m diameter lightening holes every 0.50 m, top deck plate (`y + 0.80`, offset 4 mm from room floor above). Overhead I-beam rail at `x = -0.17, y = 0.70` (port). Teal logistics tube (`r = 0.075`) at `x = +0.30, y = 0.62` (starboard) with ring clamps every 1.0 m. Warm ceiling strip lamps (`0.20 x 0.02 x 0.05`) every 2.5 m (switch to red under combat lighting). | Solid floor, walls and roof; lightening holes are open for Service Shells (0.18 m) and Spider (0.25 m) but block standing people (1.8 m). |
| `KeelCrawlway` dressing (v13, decoration) | Fuel main pipe (red `#b8322b`, `r = 0.05`) at `x = +0.33, y = 0.115` (starboard, away from power cables); coolant main pipe (blue `#2f68b0`, `r = 0.045`) at `x = -0.33, y = 0.14` (port, below cables). Isolation valve boxes with gold hand wheels every 2.5 m; cable junction boxes with gold lids every 2.5 m; two gold shell-lane lines (`0.012 m` wide) on the grating at `x = +0.11` and `+0.27`. | Detail-only meshes (no extra colliders) so shell movement never snags on valves. |
| `SideGallery`, `SoffitDuct`, `DorsalDuct` | 0.30 x 0.30 m duct (`0.02 m` wall thickness, clear passage `0.22 m` wide x `0.22 m` tall below the top shelf). Top shelf (`0.012 m` thick) sits under the lid; logistics tube (`r = 0.028`) hangs from the shelf on straps every 0.75 m. Ring frames every 0.75 m. Hinged service hatch (`0.30 x 0.50 m`, gold rim) in the lid every 4 m so a person can reach in without entering. | Solid walls/floor/lid. Soffit ducts replace the top 0.30 m of a corridor with slotted steel grilles (`0.02 m` slats every `0.06 m`) every 2.5 m; grilles are solid to people and transparent to light. |
| `Riser` | 0.40 x 0.40 m shaft (0.80 x 0.80 m when `HasRail`), gold rungs (`0.015 m` bar) every 0.25 m along one wall. Landings at every meeting duct. | Rung wall tagged as climbable for Service/Spider shells only. |
| `FlapValve` (node) | Placed automatically at every compartment crossing. Two top-hinged sprung flaps (`Leaf 0` and `Leaf 1`) **0.60 m apart** (`0.25 x 0.22 m`, dark steel with gold bottom bar and gold frame rim). State lamps (`Glow` range) on both sides of each flap: green (`#1fbf4a`) when shut, red (`#ff2a1a`) when open. Above each flap, a sealed plate closes the upper run zone with gold glands round every cable and the tube. | **Air model:** counts as a sealed compartment wall at all times (never leaks). When a shell crosses across a pressure differential, it cycles as a 3 s lock (section 09). |
| `TubeGate` (at `FlapValve`) | Inline bulkhead gate box (`0.085 x 0.075 x 0.11 m`, dark steel with gold collars) mounted on the logistics tube right in the bulkhead plane. | Prevents the logistics tube from ever joining two air compartments. |
| Stencils | Decal/quad plates on crawlway and duct walls every 2.5 m: frame number (`FR 24`), `NOOK >`, `< RISER`, `LOCK` in gold/white ASCII. | Offset 4 mm inboard of wall face (no z-fighting). |

### Placeable `PieceKind`s (`DesignService.Kinds`)

| Piece name | Group | Where | Socket | Footprint / opening | Description |
| --- | --- | --- | --- | --- | --- |
| `Shell nook` | `Service` | `interior` | `interior` | 1.2 x 0.8 m floor | Holds 2-4 Micro Shell Pods on the DC bus, a spares bin, rail terminus and skirting flap into the adjacent room. |
| `Skirting flap` | `Service` | `interior` | `interior` | 0.26 x 0.26 m wall base | 0.22 m gold-rimmed floor-level flap letting Service Shells enter a room from a gallery or chase. |
| `Tube port` | `Service` | `interior` | `interior` | 0.26 m dia wall, 1.25 m high | Round pneumatic port (`TUBE 07`) with hinged lid (`Leaf 0`) and gold ring. |
| `Spares hutch` | `Service` | `interior` | `interior` | 0.40 x 0.30 m wall | Drop box where a player places a spare part for a Service Shell to collect from the duct side. |
| `Service hatch` | `Service` | `interior` | `interior` | 0.24 x 0.24 m | Yellow-rimmed machine/duct access hatch with status lamp (amber while a shell works inside, green on exit). |

**No people in the network (hard rule):** every duct, crawlway, riser and skirting flap is sized or collared so a 1.8 m standing or crouched person (capsule radius 0.4 m) cannot enter. Keel crawlway access from rooms is through 0.22 m skirting flaps or hinged inspection hatches only—there is no person-sized hatch into the keel.

## 7.3 Cable routing and brackets (`Source/ShipDesigner/DesignNetwork.Cables.cs`)

Karl's decided rule (v8/v14): cables run on **wall-edge brackets every 0.5 m**, never in trays, so they are always visible and reachable by a Service Shell (or a Spider's stinger).

### Cable routing algorithm

Runs right after `DesignNetwork.Route` inside `Source/ShipDesigner`:

1. **Identify sources and loads:**
* **Power sources:** `Reactor` room core, `Battery drawer` cabinets (B3), `Power board` cabinets, ship main generator.
* **Data sources:** `Bridge` flight computer / helm seat, `Comms and sensors` cabinet.
* **Power loads:** every room (lights, doors, machines), every powered hull piece (drives, PDCs, turrets, sensors, radiators, landing legs, pods), every powered cabinet column.
* **Data loads:** every room panel/door, every weapon mount, every sensor/comms piece, every cabinet column (reports level, wear and Tune).


2. **Primary shortest path:** for each load, run Dijkstra over `Network.Edges` (excluding `Ledge` edges) from the nearest source of that medium. Mark every traversed edge with `HasPowerCable = true` or `HasDataCable = true` and record the load's `FeedEdgeSet` (as a `ulong` + `ulong` 128-bit bitmask of edge indices—16 bytes per load, zero allocations).
3. **Doubled critical trunks:** for the Reactor power trunk (Reactor -> Engineering -> Bridge/weapons) and the Bridge data backbone (Bridge -> Engineering/weapons):
* Route path 1 (shortest, typically keel + port gallery).
* Multiply the weight of all edges used by path 1 (except the terminal `PortBranch` spurs) by `10.0` and run Dijkstra a second time to obtain path 2 (typically starboard gallery).
* If path 2 shares an internal edge with path 1, record a `Single-path critical feed` warning for `DesignCheck.Network.cs` (section 06).


4. **Cabinet column taps (v11/v12 rule):** behind every cabinet run, power and data run along the gallery/chase outer wall on brackets. At each column, a tap box (`0.03 x 0.10 x 0.06 m`) feeds two short leads straight into that column's **rear plug panel** (`0.16 x 0.16 m` dark panel with two gold plugs sitting inside the 0.22 m wall opening). The cabinet plinth spine carries air, water and fuel only—never power or data.

### Cable visual generation

For every edge with `HasPowerCable` or `HasDataCable`:

* Place L-shaped steel brackets (`0.006 m` spine + `0.04 m` arms) every **0.50 m** along the inboard duct wall (or port wall in the keel, outer wall in a cabinet gallery), skipping 0.15 m either side of a `FlapValve`.
* Draw power cables as 12-18 mm orange cylinders (`#d8742a`, two parallel runs for trunks, one for branches) and data cables as 7-9 mm violet cylinders (`#6a5bb0`), offset 3 mm off the bracket arms.
* At every bulkhead (`FlapValve`), draw steel bulkhead cable glands (`Torus` rings) where each cable pierces the bulkhead and seal plate.
* All cable meshes on a ship are merged into one static vertex-coloured mesh per ship element so they add zero extra draw calls.

## 7.4 Runtime cable cut state (`Source/Constructs/ShipNetworkState.cs`)

This is the single shared cut state referenced by sections 01, 04, 05, 09 and 10.

### Data layout (zero allocations per tick)

Attached to `Construct` (allocated once when a designed ship spawns, `null` for non-design constructs):

```csharp
public sealed class ShipNetworkState
{
    public const int MaxEdges = 128;
    public readonly byte[] EdgeCut = new byte[MaxEdges]; // bit 0: Power, bit 1: Data, bit 2: Tube, bit 3: Rail
    public readonly byte[] ColumnUnplugged = new byte[64]; // 1 bit per cabinet column (max 512 cols)
    public ulong PoweredRoomsLo, PoweredRoomsHi;          // cached reachability bitmasks
    public ulong DataRoomsLo, DataRoomsHi;
    public ulong PoweredPiecesLo, PoweredPiecesHi;
    public bool Dirty;                                    // set on any cut, splice, or source loss
}

```

Total memory per designed ship: **~240 bytes**.

### Who writes `EdgeCut`

| Writer | Bit(s) set or cleared | Condition |
| --- | --- | --- |
| Weapon / explosion hit on a duct or gallery element | Sets bits 0, 1, 2 (and 3 if `HasRail`) | Hit damage >= 25 HP within 0.4 m of the edge segment (`ShipNetworkDamage.OnHit`) |
| Spider laser Line/Ring cut (section 04) | Sets bits 0 and 1 (and 2 if cutting tube) | 1.5 s of laser contact on the cable run |
| Spider stinger jab (section 05) | Sets bits 0 and 1 (or sets column's `ColumnUnplugged` bit on a rear plug) | Instant on tick 10 of jab |
| Service Shell splice (section 09) or player reaching through a duct service hatch | Clears targeted bit(s) | 6 s splice (8 s in logistics prototype; configurable in `Logistics.json`), consumes 1 cable unit from nook bin or player inventory |

### Re-evaluation on change (`ShipNetworkState.Recompute`)

Runs **only when `Dirty == true**` (never on steady ticks):

1. Run one zero-allocation BFS (`stackalloc byte[128]` queue) from all live Power sources over edges with `HasPowerCable && (EdgeCut[e] & 1) == 0`. Mark every reached room, piece and plugged-in cabinet column in `PoweredRooms` / `PoweredPieces`.
2. Run one zero-allocation BFS from all live Data sources over edges with `HasDataCable && (EdgeCut[e] & 2) == 0`. Update `DataRooms`.
3. Apply transitions:
* **Room loses power:** room lights go off (`DesignLightBars` / `RoomInterior` lamp toggle), machines in the room disable, doors **hold their current open/closed state** (they do not snap shut or open).
* **Room loses data:** room's cabinets and machines stop reporting to the Engineer's panel and Smart terminal (shown as `NO DATA` / greyed).
* **Gun or hull piece loses power:** that turret, PDC, drive, sensor or landing leg disables until spliced.
* **One side of a doubled trunk cut:** BFS still reaches all loads via the second gallery; **nothing shuts down**, but the cut edge turns red on the Engineer's services map and posts `TRUNK CUT (BACKUP ACTIVE): FR <z>`.
* **Single-path trunk cut:** everything downstream loses power/data immediately.
* **Single cabinet column unplugged:** only that column goes offline; the rest of the run keeps working.



## 7.5 Host vs client, wire, saves and cost per tick

### Wire format (`ProtocolVersion` bump)

* **On spawn / join (`CBody`):** for designed ships, append `u8 edgeCount` followed by `edgeCount` bytes of `EdgeCut`, plus `u8 colByteCount` and `ColumnUnplugged` bytes (typically ~70 bytes once on join).
* **On change (`Msg.NetworkCut`, appended to `enum Msg : byte`):** `u16 body, u8 kind (0=Edge, 1=Column), u16 index, u8 value`. 6 bytes, reliable ordered.
* **Host vs client:** host owns `EdgeCut`, damage hits, and `Recompute` effects (doors, machines, weapons). Clients mirror `EdgeCut` from `Msg.NetworkCut` and run the same local `Recompute` solely to toggle room lights, hatch lamps, flap lamps, and spark/red-line visuals on the Engineer's panel.

### Saves

`EdgeCut` and `ColumnUnplugged` are written inside the construct body's existing record in `WorldSaveBodies` (raw byte length + bytes). Old saves with 0 length default to all-zero (all cables intact). No new save file.

### Cost per tick

* Steady tick (no cuts): **0 ms** CPU, **0 bytes** allocated.
* On a cut or splice event: two 60-node BFS passes take **< 10 microseconds** on stack buffers.
* Render: cable brackets and runs are baked into the ship's static design mesh; flap lamps and hatch lamps update a small uniform/instance colour buffer only on state change.

## 7.6 Build order and hand tests

1. Add `DesignService.cs` with `DesignService.Kinds`, register in `PieceKinds.All`, `DesignParts.Pieces.cs`, `DesignThumbs.cs`, and `docs/sandbox/SHIP-DESIGNER.md`.
2. Add auto-generated crawlway, duct, grille, riser, `FlapValve` and `TubeGate` mesh builders to `DesignScene` and `DesignParts.Rooms.cs` / `DesignParts.Pieces.cs` (ensuring `Mirror` and `Pair` copy all `Leaves` and `Glows`).
3. Implement `DesignNetwork.Cables.cs` (cable routing, doubled critical trunks, wall-edge brackets every 0.5 m, cabinet rear taps and plugs).
4. Implement `ShipNetworkState.cs` (`EdgeCut`, `ColumnUnplugged`, BFS `Recompute`, weapon damage hook, room/piece power & data integration).
5. Wire `Msg.NetworkCut`, `CBody` sync, world save persistence, and bump `ServerBrowser.ProtocolVersion`.

**Hand tests:**

* Run `--design-check "Zero Day 271126 cockpit window.json" --gaps --air` and `--design-check "New Horizon" --gaps --air` before and after. Verify zero new sky leaks, zero z-fighting warnings, and that every `FlapValve` keeps compartments sealed.
* `--window-shot keel.png --design "Zero Day 271126 cockpit window"`: inspect keel crawlway (0.8 m high, port rail, orange/violet cables on 0.5 m brackets, no trays, starboard fuel pipe, gold lane lines), a frame-13 flap-valve lock with green/red lamps and tube gate, and a corridor soffit grille.
* Shoot a port gallery duct on a live host with a joined client (`--net join:IP`): verify a doubled trunk stays powered while flagging red, a branch cut turns off only that room's lights while holding its door state, and saving/reloading preserves the cut.

## 7.7 Risks and open questions

* **Risks:**
* Auto-generated duct meshes colliding with room linings or hull cladding on tight ships. Mitigation: run `--gaps` on every shipped template and enforce 4 mm clearance offsets on all duct outer faces.
* Lighting budget: ceiling strip lamps every 2.5 m inside the keel crawlway could push a large ship over `ConstructLamps` limits if treated as full room lights. Mitigation: crawlway lamps are unshadowed emissive strips with short-range (2.5 m) confined lights culled whenever the viewer is outside the network (`!InNetwork`).
* Flaps and `TubeGate` leaf counts increasing `DesignMesh.Leaves`: ensure `DesignParts.Doors.cs` distinguishes network flaps from person-sized doors (feeds directly into section 08's crew-vs-racks fix).


* **Open questions (defaults taken):**
* Keep v13 crawlway dressing (starboard fuel pipe, valves and junction boxes every 2.5 m, gold lane lines)? **Default:** yes, as detail-only geometry; can be toggled off by one flag if Karl wants a plainer keel.
* Can a player splice a cut cable by hand through a duct's hinged service hatch? **Default:** yes, when standing in reach of the hatch, using the same 6 s splice action as a Service Shell.
* Cable mesh LOD on far ships: **Default:** omit cable cylinders and brackets past 40 m (still baked in a separate detail sub-range) to keep draw cost low.
