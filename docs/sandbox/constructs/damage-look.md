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
rounds from 80 m out would, looks only, and can put the eye D m out on the shooting side (negative: the far side).
