# 6. Service network, part 1: design data, auto-routing and the Service layer

This section defines the service network as a first-class data structure inside `Source/ShipDesigner`, how the designer automatically routes it through leftover hull space, how it is drawn as the Service layer in both the game and the web designer, and how `--design-check FILE --network` validates it. Meshes, pieces and cables are section 07; shells walking the network are section 09.

Everything under "today" was read in `code/PieceKinds.cs`, `code/ship-designer.md`, `specs/code-map.md`, `specs/network.md`, and the two design JSONs in `designs/`. Anything not opened is marked UNVERIFIED.

## 6.1 What exists today

* `Source/ShipDesigner` is one C# library compiled into both the game and the WebAssembly web designer (`tools/ship-designer/ShipDesigner.Web.csproj`). It must use no file I/O, no threads, no game types, and no new `System.Reflection` (hand serialisation with `System.Text.Json.Nodes`).
* Every mesh-path static is reset in `DesignSession`'s `finally`; no new statics may be added.
* Both axis layouts exist: `along` (`al = 2, up = 1`) and `stacked` (`al = 1, up = 2`).
* Rooms with `toHull: true` extend beyond `d.Box(r)` to the hull skin; interior checks use `DesignScene.Outer`.
* Plan view has no layer system today: `tools/ship-designer/wwwroot/index.html` has four checkboxes (`pgrid`, `plabels`, `phull`, `pperson`) and `Source/UI/UiShipDesignerPlan.cs` mirrors them.
* Worked reference designs (checked):
* **Zero Day cockpit window** (`designs/Zero Day 271126 cockpit window.json`): main hull stations from `z = -3.5` to `46.5`, bottom at `y = -1.6` (midship `z = 14..41.75`), top at `y = 7.4`. Decks at `floor = -0.5` (height 3.0) and `floor = 2.75` (height 3.0). Double bottom depth is `(-0.5) - (-1.6) = 1.10 m`. Dorsal clearance above deck 1 (`2.75 + 3.0 = 5.75`) is `7.4 - 5.75 = 1.65 m`.
* **Courier skiff** (`designs/courier-skiff.json`): hull `z = 0..14`, bottom `y = -0.6` (midship `z = 6..11`), top `y = 3.0`. Single deck at `floor = 0.25`, height `2.3`. Double bottom depth is `0.25 - (-0.6) = 0.85 m` (< 1.1 m, so no keel crawlway). Single Cabin `x = -0.75..1.0`, `z = 3..11.25`, `toHull: true`.



## 6.2 Graph data model (`Source/ShipDesigner/ShipNetwork.cs`)

The network is a small undirected graph (typically 15 nodes on a skiff, 50 to 80 nodes on a frigate, hard cap **128 nodes** and **128 edges** per ship so every node and edge index fits in a `byte` and per-edge runtime state fits in 128 bytes).

### Enums and records

```csharp
public enum NetNodeKind : byte
{
    Junction = 0,
    Hatch = 1,        // machine or hull-piece service hatch
    Nook = 2,         // shell bay / Micro pod dock + spares bin
    FlapValve = 3,    // auto-placed pair of sprung flaps + tube gate at compartment boundary
    TubeDiverter = 4, // pneumatic tube branch junction
    Port = 5,         // room wall tube port / skirting flap
    Hutch = 6,        // wall spares drop hutch
}

public enum NetEdgeClass : byte
{
    KeelCrawlway = 0, // 0.90 x 0.80 m, rail to port, tube upper starboard, cables port
    DoubleBottom = 1, // transverse floor lightening holes (0.35 m dia every 0.5 m)
    SideGallery = 2,  // 0.30 x 0.30 m duct (or 0.90 x 0.80 m crawlway when marked)
    SoffitDuct = 3,   // 0.30 x 0.30 m above dropped corridor ceiling, with grilles
    DorsalDuct = 4,   // 0.30 x 0.30 m above top deck (or spine crawlway with rail)
    Riser = 5,        // vertical shaft, 0.40 m (or crawlway-sized), rungs every 0.25 m
    Chase = 6,        // behind a cabinet run, ~0.29 m lower road
    Ledge = 7,        // behind shallower mid-tier cabinets, ~0.15 m upper road
    SillDuct = 8,     // under a doorway (0.30 x 0.22 m) with flap valve
    PortBranch = 9,   // short spur from a duct/keel into a hatch, port or mount hoist
}

public sealed class NetNode
{
    public byte Id;
    public double X, Y, Z;       // ship local metres (respects Stacked axis swap via helpers)
    public NetNodeKind Kind;
    public int RoomId;           // 0 = void/outside rooms
    public int PieceId;          // 0 = none (for Hatch/Port/Nook tied to a piece or cabinet)
    public byte CompA, CompB;    // compartment ids for FlapValve (0xFF = void/outside)
    public bool UserPlaced;      // preserved across auto-route passes
    public string Label = "";    // ASCII stencil/map label, e.g. "Main nook", "PDC fwd"
}

public sealed class NetEdge
{
    public byte Id;
    public byte A, B;
    public NetEdgeClass Class;
    public float Width, Height;  // clear section in metres (e.g. 0.90 x 0.80 or 0.30 x 0.30)
    public float Length;         // Euclidean metres, cached at route time
    public bool HasRail;         // keel/spine rail or riser hoist (carries 20 kg totes)
    public bool HasTube;         // pneumatic tube (carries 3 kg carriers)
    public bool Shielded;        // true when shielded past a Reactor room
    public bool UserOverride;    // user marked crawlway or toggled rail
}

```

### Standard cross-sections (clear internal dimensions)

| Edge class | Width (m) | Height (m) | Shell gauge (m) | Default tube | Default rail / hoist |
| --- | --- | --- | --- | --- | --- |
| `KeelCrawlway` | 0.90 | 0.80 | 0.22 | Yes | Yes (port side) |
| `DoubleBottom` | 0.35 | 0.35 | 0.22 | No | No |
| `SideGallery` (duct) | 0.30 | 0.30 | 0.22 | Yes | No |
| `SideGallery` (crawlway) | 0.90 | 0.80 | 0.22 | Yes | Optional |
| `SoffitDuct` | 0.30 | 0.30 | 0.22 | Yes | No |
| `DorsalDuct` | 0.30 | 0.30 | 0.22 | Yes | Optional (spine rail when >= 0.9 m) |
| `Riser` | 0.40 (0.80 w/ hoist) | 0.40 (0.80) | 0.22 | Yes | Yes if connecting two rail levels |
| `Chase` | 0.29 (checked per col) | 0.45 | 0.22 | Yes | No |
| `Ledge` | 0.15 | 0.30 | 0.15 (walk only) | No | No |
| `SillDuct` | 0.30 | 0.22 | 0.22 | Yes | No |
| `PortBranch` | 0.30 | 0.30 | 0.22 | Yes | Yes for weapon mounts (hoist) |

### Design JSON schema (`ShipDesign.cs`)

Stored under `"network"` at the root of the design JSON, written and read by hand with `System.Text.Json.Nodes`:

```json
"network": {
  "auto": true,
  "overrides": [
    { "op": "nook", "x": 0, "y": -1.25, "z": 36.5, "label": "Main nook" },
    { "op": "riser", "x": 0, "z": 14.0, "fromDeck": 0, "toDeck": 1 },
    { "op": "crawlway", "side": -1, "deck": 1, "z0": 15, "z1": 33 },
    { "op": "rail", "edgeHint": "dorsal", "on": true }
  ],
  "nodes": [ /* serialised NetNode list for deterministic hash and zero-work load */ ],
  "edges": [ /* serialised NetEdge list */ ]
}

```

* Designs saved before B1 have no `"network"` property. On load, `DesignNetwork.Route(design)` runs automatically so every existing ship (including New Horizon, Zero Day cockpit window and Courier skiff) gets a valid network immediately.
* `DesignNetwork` is included in the design's geometry cache key (`Laid`, `Meshes`, `Parts`, `Checks`) whenever overrides or room/hull geometry change.

## 6.3 Auto-routing algorithm (`Source/ShipDesigner/DesignNetwork.Route.cs`)

Routing is deterministic, purely geometric, and runs only when the hull, rooms, doors, pieces, cabinets or network overrides change (never per drag tick unless the Service layer is open, and debounced/cached with a size cap of 16 entries).

All axis indexing uses `al = d.Stacked ? 1 : 2` and `up = d.Stacked ? 2 : 1`. For clarity, the steps below use `along` (Z on standard ships) and `up` (Y).

### Step 1: Spine and volume extraction

1. Sample the primary hull (hull 0; mirrored/paired secondary hulls get their own subgraphs joined across `joins` if a join's clear section is >= 0.4 m) at every room boundary `z` and every 4 m along the ship.
2. Compute `DesignScene.Outer` once per room (never `d.Box(r)` for `toHull` rooms).

### Step 2: Primary runs

1. **Keel crawlway:** measure `clear = lowestDeck.Floor - hullBottom(z)` across the room span. Where `clear >= 1.10 m` over a continuous run of at least 4 m, create a centreline `KeelCrawlway` (`x = 0`, `y = lowestDeck.Floor - 0.85 m`, `HasRail = true`, `HasTube = true`).
2. **Double bottom cross-runs:** where `clear >= 0.45 m` between the keel and a side gallery, add `DoubleBottom` transverse edges at bulkhead frames (and at most every 6 m) linking the keel to port and starboard galleries.
3. **Side galleries:** for each deck and each side (`-1` port, `+1` starboard), measure `gap = hullHalfWidth(z, y) - roomOuterEdge(z)`. Where `gap >= 0.35 m` along a room, lay a `SideGallery` duct at `x = side * (roomOuterEdge + 0.18 m)`, `y = deck.Floor + 0.20 m`. If `gap >= 1.0 m` and the user marked it (or on deck 1 where the hull flares), upgrade to crawlway (`0.90 x 0.80 m`).
4. **Cabinet chases and ledges (hook for B3):** where a hull cabinet run sits against the hull or an outboard room wall, its lower road behind the base tier (~0.29 m) becomes a `Chase` edge (broken wherever a column has `cutToHull: true`), and its upper road (~0.15 m) becomes a `Ledge` edge. Where a door breaks a cabinet run (such as the skiff's airlock door), insert a `SillDuct` under the door threshold (`y = deck.Floor - 0.15 m`).
5. **Corridor soffit:** for every `Corridor` room on deck 0 (and deck 1 if height >= 2.8 m), create a `SoffitDuct` along the corridor centreline at `y = deck.Floor + roomHeight - 0.18 m`.
6. **Dorsal duct:** above the highest deck (`topY = topDeck.Floor + topDeck.Height`), where `hullTop(z) - topY >= 0.45 m`, lay a `DorsalDuct` along `x = 0`, `y = topY + 0.25 m`. If clearance is `>= 0.95 m` and a turret or heavy dorsal weapon is present (as on Zero Day), upgrade to a spine crawlway (`HasRail = true`).

### Step 3: Risers

1. Place a `Riser` automatically at:
* Each `Shaft` room (e.g. Ladder shaft at `z = 14`),
* The forward bulkhead of `Engineering` (e.g. `z = 33.5` on Zero Day, `z = 34` on New Horizon),
* The aft bulkhead of `Engineering` / `Reactor` if the dorsal duct extends there,
* Plus any user-placed `riser` overrides.


2. Each riser connects the keel (or lowest gallery), every intermediate soffit/gallery at that `z`, and the dorsal duct. If a riser links two `HasRail` runs (keel and spine), set `HasRail = true` on the riser (hoist shaft).

### Step 4: Nooks, hatches and ports

1. **Nooks:** every `Shell bay` cabinet column (B3) becomes a `Nook` node. If a ship with a keel crawlway has no user-placed nook and no Shell bay, auto-place two default nooks: a `Main nook` on the keel under `Engineering` and a `Fwd nook` near the forward end of the keel (if keel length >= 20 m).
2. **Hull pieces and machines:** for every `Piece` that requires servicing or ammo (`Main drive`, `Small drive`, `Lift drive`, `Retro drive`, `RCS quad`, `Landing leg`, `Cargo hatch`, `Boarding hatch`, `Sensor mast`, `Radiator`, `PDC socket`, `Turret ring *`, `Torpedo sponson`, plus room Life Support Unit, Reactor, and Smart terminal), create a `Hatch` or `Port` node at its interior service point and connect it by a `PortBranch` edge to the nearest valid network node within 4 m (splitting that edge cleanly into two segments so all topologies remain proper graphs).
3. **Room ports:** every `Hold`, `Armoury`, `Workshop`, `Med bay`, `Mess`, and `Bridge` gets one `Port` node (wall tube port + skirting flap) on its nearest corridor soffit, gallery or keel edge.

### Step 5: Automatic compartment flap valves

Run the existing air compartment builder (`AirLayout` from `DesignParts.Air.cs`, UNVERIFIED exact namespace—must live in `Source/ShipDesigner` or share its compartment partitioner; if `AirLayout` is currently in `Source/Constructs`, extract the pure compartment-boundary query into `Source/ShipDesigner/DesignAirBounds.cs` so both game and web designer place identical flaps).

For every edge `(A, B)`:

* Sample `CompAt(A)` and `CompAt(B)` (and mid-point crossings of bulkhead planes).
* Whenever an edge crosses between two different compartments (or between a compartment and an unpressurised void), split the edge at the bulkhead plane and insert a `FlapValve` node with `CompA` and `CompB`.
* Result: no duct or tube can ever bridge two compartments without a flap-valve lock and tube gate. Users never place flaps by hand.

### Step 6: Reactor shielding tag

Any edge passing within 1.5 m of a `Reactor` room's walls is tagged `Shielded = false` by default unless it runs inside a shielded bulkhead/riser or is marked shielded; this feeds the reactor-shielding check below.

## 6.4 Worked examples on the attached designs

### Zero Day cockpit window (`designs/Zero Day 271126 cockpit window.json`)

* **Keel crawlway:** `z = 9.5..42.5`, `y = -1.25` (double bottom is 1.10 m from `z = 14..41.75`, tapering fore). `HasRail = true`, `HasTube = true`. Auto nooks at `z = 10` (Fwd) and `z = 36.5` (Main, under Engineering).
* **Spine crawlway / dorsal duct:** `z = 9.5..34.5`, `y = 6.15` (above deck 1 ceiling at `5.75`, under hull top `7.4`). Upgraded to `HasRail = true` to feed `PDC fwd` (`z = 9.5`) and `Turret ring M` (`z = 21.4`).
* **Soffit duct:** deck 0 corridor `z = 5..33`, `y = 2.25` (`HasTube = true`).
* **Risers:** at `z = 14` (Ladder shaft, `id: 5`) and `z = 33.5` (Engineering bulkhead, `id: 11`), both `HasRail = true` (hoists).
* **Flap valves:** automatically inserted at `z = 13` (forward bulkhead) and `z = 33.5` (Engineering bulkhead) on keel, soffit and spine.
* **Node count:** ~32 core nodes + ~18 hatch/port nodes = ~50 nodes, ~58 edges (matches the logistics prototype closely).

### Courier skiff (`designs/courier-skiff.json`)

* **Keel crawlway:** none (double bottom is 0.85 m < 1.10 m). No rail anywhere.
* **Chases:** port and starboard chases along `z = 3.25..11.25` behind the cabin's hull cabinets (`HasTube = true`).
* **Sill duct:** under the port airlock door gap (`z = 7.75..8.75`, `y = 0.10`), with an automatic `FlapValve` on the airlock boundary.
* **Nook:** one `Shell bay` column forward on starboard (`z = 4.25`).
* **Node count:** ~14 nodes, ~15 edges.

## 6.5 Service layer in Plan view (game and web designer)

Both editors call `DesignScene.PlanOf(design, deck, ...)` and must stay like-for-like.

* **Data from `DesignScene.PlanOf`:** add a `Service` block to the plan JSON/struct containing:
* Edges projected onto the current deck (plus risers shown as circles with cross-rungs), with `id`, `x0, z0, x1, z1`, `class`, `hasRail`, `hasTube`, `singlePathWarning`.
* Nodes with `id`, `x, z`, `kind`, `label`.
* Stats object: `lengthM`, `hatchesReached`, `hatchesTotal`, `longestTripS`, `roundTimeS`.


* **Visual language:**
* Service gold (`#c99700` light / `#f2c94c` dark): solid 3 px for crawlway/rail, solid 2 px for duct, dashed 7-5 for side gallery, dotted 2-4 for cabinet chase.
* Flap valves: perpendicular ink bar across the edge.
* Nooks: rounded gold rectangle; Hatches: 10 px gold square with ink outline.
* Single-path critical feeds: red highlight overlay when the check flags them.


* **Web designer (`tools/ship-designer/wwwroot/index.html`):** add `<input type="checkbox" id="pservice">` ("Service") beside `pgrid`, `plabels`, `phull`, `pperson`. When ticked, render the `Service` block in Plan and Plan Cutaway, and show the 4-stat strip plus tool buttons (`Add nook`, `Move riser`, `Toggle crawlway`, `Toggle rail`) sending commands through `DesignSession.Apply(...)`.
* **Game designer (`Source/UI/UiShipDesignerPlan.cs`):** add the identical "Service" checkbox, ImGui draw-list overlay, and click handlers calling the same `DesignSession.Apply(...)` commands.

## 6.6 Checks, stats and `--design-check FILE --network`

### Designer checks (`Source/ShipDesigner/DesignCheck.Network.cs`)

| Check | Condition | Severity | Message (ASCII) |
| --- | --- | --- | --- |
| Single-path critical feed | Removing any single non-branch edge disconnects Reactor power or Bridge data | Warning | `Single-path feed: <name> at frame <z>` |
| Unreachable hatch | Dijkstra from all `Nook` nodes cannot reach a `Hatch` node | Error | `Hatch unreachable from any nook: <label>` |
| Isolated compartment | A pressurised compartment has no `Port` or `Hatch` connected to the network | Warning | `Compartment <name> has no service access` |
| Riser without rungs | A `Riser` edge taller than 0.30 m has no rungs (should never happen from auto-route; guards bad overrides) | Error | `Riser at frame <z> has no rungs` |
| Unshielded reactor route | An edge within 1.5 m of a `Reactor` room has `Shielded == false` | Warning | `Unshielded service route past Reactor at frame <z>` |
| Pod capacity | Configured autonomous shell count > total Micro pod slots across all nooks | Warning | `More shells (<n>) than nook pod spaces (<m>)` |

### Stats (computed once per route pass, zero runtime cost)

* **Network length:** sum of `e.Length` across all edges (metres).
* **Hatches reached:** count of `Hatch` nodes reachable from any `Nook` / total `Hatch` nodes.
* **Longest trip from a nook:** `max over all hatches (min over all nooks Dijkstra(nook, hatch)) / 2.0 m/s` (seconds).
* **Round time:** nearest-neighbour tour length visiting every reachable `Hatch` starting and ending at `Main nook`, divided by `2.0 m/s`, plus 5 s service time per hatch (seconds).

### CLI check command

Extend `--design-check FILE` with `--network` (in `Source/DevTools/DesignCheck.cs`, C#, not a self-test section). It loads the design, runs `DesignNetwork.Route`, prints the node/edge counts, all 4 stats, every check warning/error, and returns non-zero if any Error check fails or if the graph exceeds 128 nodes/edges.

## 6.7 Host vs client, saves and cost per tick

* **Host vs client:** both peers hold the identical design JSON and run the deterministic `DesignNetwork.Route` on load, so node and edge indices (0..127) match identically on host and clients without sending the graph over the network. Any change to routing rules bumps `ServerBrowser.ProtocolVersion` because edge indices are wire bytes in B2/B4/B5.
* **Saves:** saved inside the design JSON (`"network"` block). No new save file.
* **Cost per tick:** **0 ms** on server and client ticks. Routing runs only on design load or editor edit (< 1 ms for an 80-node frigate, < 0.2 ms for the skiff). Dijkstra over 60 nodes on a flat array takes **< 15 microseconds** with zero heap allocations (fixed `stackalloc float[128]` and `stackalloc byte[128]`).

## 6.8 Build order and hand tests

1. Add `ShipNetwork.cs` (data types and hand JSON serialisation in `ShipDesign.cs`).
2. Extract pure compartment-boundary query (`DesignAirBounds.cs`) if `AirLayout` is not already in `Source/ShipDesigner`.
3. Implement `DesignNetwork.Route.cs` (both `along` and `stacked` layouts, `Outer` boxes, automatic `FlapValve` insertion, user overrides).
4. Implement `DesignCheck.Network.cs` (6 checks, 4 stats) and wire `--design-check FILE --network`.
5. Expose `Service` data in `DesignScene.PlanOf` and add the Service checkbox and override commands to both `UiShipDesignerPlan.cs` and `tools/ship-designer/wwwroot/index.html`.
6. Bump `ProtocolVersion`.

**Hand tests:**

* Run `--design-check "Zero Day 271126 cockpit window.json" --network`, `--design-check "New Horizon" --network`, and `--design-check "courier-skiff.json" --network`. Verify skiff has 0 keel crawlways, 2 chases, 1 sill duct; Zero Day has keel + spine rails, 2 risers, flaps at frames 13 and 33.5.
* Test a `stacked` ship design and a ship with mirrored/paired hulls to confirm axis indexing and mirroring carry through.
* Open the Service layer in both the game's Ship Designer and the WASM web designer: add a nook, move a riser, undo/redo, save and reload, and confirm both views match pixel-for-pixel.

## 6.9 Risks and open questions

* **Risks:**
* `toHull` rooms on curved hulls can leave variable side gaps that flicker around the 0.35 m threshold; smooth gap sampling over 1 m intervals with hysteresis (start >= 0.35 m, continue >= 0.28 m) to avoid fragmented 0.2 m gallery stubs.
* Extracting compartment boundaries into `Source/ShipDesigner` must not duplicate logic with `DesignParts.Air.cs`; both must call the same partitioner.
* Exceeding 128 nodes on huge capital ships: merge colinear `Junction` nodes with degree 2 and identical edge class during a post-pass so long corridors stay 1 edge.


* **Open questions (defaults taken):**
* Crawlway height: **0.80 m** (v9 decision, superseding 1.0 m in `shell-routes.html`).
* Riser cross-section: **0.40 x 0.40 m** for duct risers, **0.80 x 0.80 m** for hoist risers connecting rail levels.
* Do secondary joined hulls (e.g. Zero Day's `Pod pair` nacelles) get routed in B1? **Default:** yes, if the join's clear section is >= 0.40 m; otherwise only a `Hatch` spur at the join mouth.
