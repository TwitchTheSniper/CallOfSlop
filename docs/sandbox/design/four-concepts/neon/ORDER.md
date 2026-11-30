# Recommended PR order (two machines in parallel)

Two machines build in parallel: **Machine 1** owns Track A (Spider Saboteur shell), **Machine 2** owns Track B (Service Network, Hull Cabinets, Ship Logistics). Each PR is one complete phase built by one agent in its own git worktree and branch, reviewed via `merge-reviewer` (and `look-critic` where visuals change).

## Dependency graph

```
Machine 1 (Track A: Spider)                Machine 2 (Track B: Ship Interiors)
===========================                ===================================
PR A1: Frame, modules, rig, pod            PR B1: Network data, routing, Service layer
  │                                          │
  ▼                                          ├──► PR B2: Network pieces, cables, EdgeCut ──┐
PR A2: Surface walking (constructs)          │                                              │
  │                                          └──► PR B3: Crew-vs-racks + Hull Cabinets      │
  ▼                                                 │                                       │
PR A3: Boom cutter, holes, crawl-through ◄──────────┼───────────────────────────────────────┘ (uses EdgeCut)
  │                                                 ▼
  ▼                                        PR B4: Service Shells on network + Services Map
PR A4: Spider HUD, keybinds, stingers,              │
       contact sensor, welded patches               ▼
  │                                        PR B5: Ship Logistics (tubes, rail totes, hoists)
  ▼
PR A5 (optional polish): Real Ship Designer skin mesh cutouts,
       Tiny Engine Kit knot, terrain clinging (A2b)

```

## Step-by-step parallel schedule

| Wave | Machine 1 (Track A) | Machine 2 (Track B) | Shared files / merge coordination |
| --- | --- | --- | --- |
| **Wave 1** | **PR A1:** Spider frame 5, 6 modules (Laser, Punch, Battery, RC Engine, Leg Bank, Stinger), 6-leg rig, Spider Shell Pod, recipes. | **PR B1:** `ShipNetwork.cs`, `DesignNetwork.Route.cs`, `DesignAirBounds.cs`, `DesignCheck.Network.cs` (`--network`), Service layer in game + web designer. | Zero file overlap except `ServerBrowser.ProtocolVersion`. Second to merge renumbers `ProtocolVersion`. |
| **Wave 2** | **PR A2:** Cling movement mode on constructs, grip vs felt pull, convex roll-over, 1P/3P spider camera, `--ride-check --cling`. *(Starts after A1 merges.)* | **PR B2:** `DesignService.cs` pieces, auto-generated crawlways/ducts/flaps/tube gate, `DesignNetwork.Cables.cs` (0.5 m brackets), `ShipNetworkState.cs` (`EdgeCut`, `ColumnUnplugged`, `Msg.NetworkCut`). *(Starts after B1 merges.)* | Zero file overlap except `ProtocolVersion` and `Net.cs` (`Msg`). **B2 should merge before A3 starts** so A3 writes directly to `ShipNetworkState.EdgeCut`. |
| **Wave 3** | **PR A3:** `ShellCutter.cs` (Laser & Punch on forward boom), `HullHoles` 0.3 m cuts, `SkinCuts` (Step 1 scorch + air + extra ways), scripted `SpiderCrawl` animation (works on Step 1 skin cuts too). *(Starts after A2 & B2 merge.)* | **PR B3:** `LeafRole` crew-vs-racks fix (first commit in branch), `Cabinets.json`, `DesignCabinets.cs` (17 fills, single-column placement, checks, finishes), `DesignParts.Cabinets.cs` working systems, game + web designer UI. *(Starts after B1 merges; can overlap late B2 if `DesignScene` edits are coordinated, or start right after B2.)* | Both touch `ProtocolVersion`, `Net.cs`, and `WorldSaveBodies`. Second to merge renumbers `ProtocolVersion` and appends its `Msg` entry. |
| **Wave 4** | **PR A4:** `UiSpiderHud.cs` (bottom-left HUD), 6 rebindable `Spider*` keybinds + `ShellButtons`, `GameShellStinger.cs` (cables, `PartShort`, `SuitLeak`), `Hull Contact Sensor`, welded hole patches. *(Starts after A3 merges.)* | **PR B4:** `GameNetworkFlap.cs` (3 s lock), linked Service Shell driving + zero-g magnetic feet, `GameNetworkShells.cs` (`NetShellDot[8]`, free-NPC gate, splice/spare/rounds), `UiServicesMap.cs` + shuttle `ShellLinkPanel`. *(Starts after B2 & B3 merge.)* | Both touch `ProtocolVersion`, `Net.cs`, `Keybinds` (A4 only), and `WorldSaveBodies`. No gameplay conflict: A4 cuts cables/unplugs columns via B2's `ShipNetworkState`, and B4's shells splice them. |
| **Wave 5** | **PR A5 (polish):** Real cutout geometry on Ship Designer `Look` meshes (Section 4.4 Step 2), optional Tiny Engine Kit knot, optional terrain clinging (A2b). *(Starts after A4 merges.)* | **PR B5:** `Logistics.json`, `ShipLogistics.cs` (tubes, rail totes, hoists, ready stocks, cut loss, far-ship timeline), Smart terminal real chutes, Recycler loop, Logistics tab on Engineer's panel. *(Starts after B4 merges.)* | Independent files except `ProtocolVersion` and `Net.cs`. |

## Why this order beats `specs/first-cut-plan.md`

1. **B2 lands before A3**, eliminating the throwaway link-break fallback and giving A3/A4 one authoritative `ShipNetworkState.EdgeCut` from day one.
2. **A3 enables full crawl-through on Ship Designer skin immediately** via scripted traverse over Step 1 `SkinCut` records, decoupling the core sabotage loop from the high-risk `Look` mesh cutter (moved to A5).
3. **Both Spider versions (Laser, Punch) and both power options (Battery, RC Engine)** land in A1/A3 as Karl directed, instead of being deferred to A5.
4. **B3 starts with the `LeafRole` crew-vs-racks fix** so no crewed ship ever ships with broken cabinet or bay interaction.
