# Decisions and corrections (Karl, 2026-11-30 18:42) — these win over every other file here
- Spider speed: 1.5 m/s floor dart (Shells.json speed 0.25 with WalkSpeed 6), 1.2 m/s on walls and ceilings.
- Punch ram: stays where the mock-up has it for now (not moved onto the boom). Laser cuts on the forward boom, never under the drone.
- Accept the real air maths: a 0.3 m hole vents a 30 m3 cabin to half pressure in about 2.5 s (ShipRooms.Choke = 119).
- Real cut-out geometry for holes ships in the cutter phase (A3), not deferred: cutting code exists (Source/Constructs/HullHoles.cs, ConstructBores.Cut, ConstructBreach.OpenHole).
- Both versions (Laser, Punch) and both power options (Battery, RC Engine) ship. Do NOT add a 7th shell slot (about 190 SlotCount readers): use a Spider-only power setting instead.
- Corrections to Neon: keybinds are `GameAction` in Source/App/Keybinds.cs (no KeybindAction enum); the air compartment code is game-side (Source/Constructs/DesignParts.Air.cs), so the network must move the pure boundary query into Source/ShipDesigner first; the cause of crews pulling racks open is unverified, so find it in the crew code (Source/Game/GameCrew*.cs) before fixing; DesignScene.PlanOf returns a tuple, so the Service layer needs its own data function.
- Build order: neon/ORDER.md (Track A spider, Track B network -> cabinets -> shells -> logistics), with the changes above.
- Karl 18:48: every phase must be playable in a normal game with real gameplay, not just data or a check command: reachable in Survival and Creative (catalogue, recipes in existing tables), usable through the player's own input, with consequences (power lost, air vented, ammo short) and feedback (sounds, lamps, HUD lines). Each PR says how a player meets it in play.
