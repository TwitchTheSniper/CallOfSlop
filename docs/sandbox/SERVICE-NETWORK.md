# The shell service network (phase B1, 2026-11-30)

The design's runs that service shells walk, routed from the hull and rooms by the Ship Designer itself. The design is under
`docs/sandbox/design/four-concepts/` on the project-thread branch (DECISIONS.md wins; neon/06-network-data-routing.md). B1 is the
network as data, its routing, its checks and stats, and the Service layer. Shells walking it come later (B2); the hull cabinets' chases,
ledges, sill ducts and shell bay nooks are B3 (`CABINETS.md`, `DesignNetwork.Cabinets.cs`).

## In play

In the Ship Designer (game or web page), open the Interior tab in Plan (Top or Cutaway), then tick **Show > Service network**. The deck's
runs are drawn in gold at the cut:

- crawlways and rails are strong lines;
- ducts are plain lines and side galleries dashed;
- spurs to hatches are faint;
- a single-path feed is red;
- bars are flap valves, squares are nooks, hatches and ports, and rings are risers.

The left panel shows the network's length, the hatches reached, the longest trip from a nook, a nook round's time and its node and edge
count (128 of each at most). Below them are the findings and four tools that click on the deck: **Add nook** (a click on the player's own
nook takes it out), **Move riser** (click its ring, then the new spot), **Toggle crawlway** (on a side gallery) and **Toggle rail** (on
every run of the clicked kind). The panel also sets how many autonomous shells are carried. Esc puts a tool away.

A spawned design carries its network: `DesignParts.AirOf(hash).Network`, routed with the air layout from the same design.

## Data and routing

- `ShipNetwork.cs`: nodes (junction, hatch, nook, flap valve, port, ...), edges (keel crawlway, double bottom, side gallery, soffit,
  dorsal, riser, port branch, ...), stats and issues. `NetworkSpec` (`ShipDesign.Network`) holds only the player's overrides (nooks,
  risers, crawlways, rails) and the shell count. It is saved only when not default, so older designs keep their hash.
- `DesignNetwork.Route.cs`: deterministic from the design. Every peer and the page route the same network, so nothing goes on the wire
  (no protocol bump in B1). Its order is:
  1. a keel crawlway where it is clear 1.1 m, otherwise an underfloor duct;
  2. side galleries, corridor soffits and a dorsal run per ceiling level;
  3. risers at shafts and engineering bulkheads;
  4. stitching, nooks, ports and hatch spurs;
  5. flap valves where a run crosses an air zone;
  6. merging, then the 128-node and 128-edge cap, with a lean re-route when it is passed.
- `DesignNetwork.Checks.cs`: hatches unreachable from a nook (error), single-path power and bridge feeds, compartments with no access,
  risers without rungs, an unshielded reactor and more shells than pods (warnings).
- `DesignAirBounds.cs`: the compartment query shared by the game's air layout and the network.
- `DesignNetwork.Service.cs` / `DesignScene.Service.cs`: the page's `service` block (sent only while the layer is on, cached per design
  in the session's `BuildContext`) and the editor ops `netNook`, `netRiser`, `netCrawlway`, `netRail`, `netShells`.
- The game's layer is `UI/UiShipDesignerService.cs`. The page's is `drawService`, `serviceClick` and `servicePanel` in
  `tools/ship-designer/wwwroot/index.html`.

## Checking

`--design-check FILE|NAME --network [--network-list]` routes twice and compares (determinism), then prints counts, stats and findings.
It fails on an error, an overflow, or a game ship whose network differs from the designer's.
