# How damage looks

Sean chose every damage look on 2026-12-06 (review page https://claude.ai/artifact/8XtSEt3BmsbQCQNajhputh, briefs in the
project's `damage-look/BRIEFS.md`): impact marks, dents, torn holes and loose plates. His two rules hold for all of them:
**deformation is visual only** (no collider, physics, room, air or light-bake change; only real openings, which the hole system
already has, touch those), and **a round through a ship marks every skin it crosses, both sides**, pushed in where it went in and
bulged out where it came out.

## The hit list (ConstructHits.cs)

Every PC keeps `ConstructWorld.HullHits`: where rounds and blasts struck parts, each in its part's segment frame (found again by
the part's `Pos` and the file part it was made from, as bore marks are), with the face's normal, **the round's way** and whether
the round went **in** or came **out** of that face (`Exit`). It is filled from the fire events every PC already gets, so nothing
new goes on the wire and nothing is saved (as the window cracks and bore marks):

- a construct gun's `CFireKind.Shot`: this PC walks the line from the gun's muzzle to the round's end through its own copy of the
  constructs (`AddShotHits`), a hit where the round went into each face and, for a `Through` shot, where it came out of each (not
  on the face it stopped in, nor on glass, which cracks). A pierce gun's bore is marked from its own `Bore` event in
  `ConstructBores.Mark` (kind `Bore`, the hole drawn by Program.SandboxBores.cs);
- a hand gun's rounds (`Game.ShotCracks`): the face struck;
- `Blast`, `CookOff` and `ShellLand` (not smoke, not a massive blast): soot on the faces 14 rays from the blast meet (`AddBlastHits`).

Caps: `MaxHullHits` (2048) in the ring, the oldest going first; `MaxHitsPerBody` (384), a body's own oldest going first; hits
close together on one face merge into one (a burst on one spot darkens and spreads a little); `MaxWalksPerFrame` (48) lines or
blasts walked a frame, the rest left unmarked (`HullHitWalksDropped`).

## The marks (Render/HitMarks.cs)

One instanced draw after the opaque world and the ambient occlusion, before the fog volume. Each mark is a projected decal: a
thin box round the spot whose pixels read the depth drawn so far (`PostFx.FreshDepth`) and change the surface found there, so
curved skin, box parts, machines and reactors all take marks, and nothing is drawn on the face to z-fight it. A pixel whose
surface faces away from the mark's face is left alone: a mark on a skin's outside never shows on its inside, and a person standing
at the hull isn't painted. The colour is multiplied into the surface as it was lit (blend `DST_COLOR, SRC_ALPHA`: up to 2x), so a
mark takes the ship's own light inside and the sun outside: a dark pit (its wall on the sun's far side lit), lighter bare metal
where the paint chipped (an exit's larger, torn outward into petals along the round's way) and soot round it; a blast leaves
streaked soot and a few flecks. Marks fade out by 300 m (`HitMarks.Seen`) and are skipped under a pixel. `--no-hit-marks` turns
them off. The window tool's `hits PART [N] [SIDE] [dDAMAGE] [through|blast] [eyeD]` (Program.WindowShotBores.cs) lays marks as
rounds from 80 m out would, looks only, and can put the eye D m out on the shooting side (negative: the far side); `eyeD,S` moves it S m to the side as well, for a glancing look along the skin. It also prints the dents and how many bands were meshed again.

## Dents (Constructs/HullDents.cs, Render/ConstructRenderDents.cs)

The server dents a ship design's skin where a big hit lands on a still hull band (`ConstructWorld.AddHit` calls `HullDents.FromHit`
when the world is the server's, `DentsMade`): a blast always, a bore, and a round whose struck spot is at least `RoundFrom` (6 cm).
A dent is a place and a way in the body's rest frame (where the design mesh is merged), a radius and a depth: pushed along the
round's way, so in where it went in and out where it came out. It merges into a dent near it that pushes the same way (deeper, a
little wider). Depth is capped at `MaxIn` (4.5 cm, under the 5 cm plate behind the skin, so nothing reaches a room) and `MaxOut`
(6 cm) for an exit's bulge, all dents on a spot together. A body keeps at most 64.

Dents are kept and the same on every PC: 10 bytes each (`HullDents.Pack`: place on 2 cm steps, way in two bytes, radius in cm,
depth in mm with the top bit for an exit), sent as `CBodyKind.Dents` (the whole list, when it changes and to a joiner; protocol
587) and saved in the body's DENT block. The server's own dents go through the same steps, so it draws what its clients do.

Drawn: a band a dent reaches is meshed again on a worker from its look (at most `DentStartsPerFrame` a frame over every body).
Each edge is cut in two by its two ends alone, so a band and its neighbour cut a shared edge alike and no crack opens; points
are moved by a bowl with an uneven outline and a slight raised crease round it, the paint is darker at its middle, and normals
are worked out flat again. Skin within 15 to 45 cm of glass, or of a piece or armour set in the skin (a window, a hatch, a
socket), stays put. The band is drawn on its own and its range in the merged mesh is zeroed (`Renderer.HideDesignRange`), so
nothing else of the ship is merged or sent again. Looks only: colliders, rooms, air and the light bake are untouched.
`--no-dents` draws the bands whole (dents are still kept).

Not done yet: a piece broken off keeps no dents; a dent's step against a deck or piece edge that is not a band can show a thin
seam.
