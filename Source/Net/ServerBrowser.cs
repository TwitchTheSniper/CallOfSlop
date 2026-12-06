using System.Diagnostics;
using System.Text;
using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>
/// What a hosted game tells the world, answered automatically by RakNet to unconnected pings
/// (the "offline ping response"). Starts with a magic tag so it can be found inside RakNet's pong.
/// </summary>
public readonly record struct ServerInfo(string Name, string MapName, byte Players, byte MaxPlayers, byte Bots, MatchPhase Phase, ushort Port, ushort Version,
    GameMode Mode = GameMode.FreeForAll, PhysicsMode Physics = PhysicsMode.Classic, string Rotation = "",
    uint InstanceId = 0, string ListHost = "", ushort ListPort = 0, string Build = "", byte Gravity = 100)
{
    // (Build, the host's release version such as "0.2026.1022.5" (BuildInfo.cs; "" for dev builds and older hosts), rides
    // after the rotation as the tagged extension 'B', a length and ASCII (after 'I' and 'L', see Encode).
    // Older builds stop reading after the rotation, so it needs no version bump either; the browser uses it to say
    // "your build is older / newer" next to a game.)
    // 3: perks and melee (loadout and snapshot packets changed); 4: weapon files (weapon-set fingerprint in the Welcome);
    // 5: kill packet carries the weapon kit, killer HP and damage source; 6: kill streaks (loadout packet + streak messages);
    // 7: game modes and ready-up (mode state, ready and mode event packets, warmup phase, mode in the server info);
    // 8: per-streak stored kills in the streak state packet (using a streak empties it); 9: suicide request message;
    // 10: sprint speed 9 -> 13.5 m/s (shared movement sim);
    // 11: up to 32 players: quantised, split snapshots with a presence mask (Snapshot.cs), server-full message,
    //     per-map player limits (max players in this info is the map's), TDM kill limit in the mode state
    // 12: breakable props (prop break and prop state messages)
    // 13: physics mode (classic | swept movement) in the Welcome and at the end of this info
    // (Rotation, the host's map rotation such as "True Random", rides after the physics byte as an optional trailing string:
    // older builds stop reading before it and newer ones read "" from older hosts, so it needs no version bump.)
    // 14: terrain slope rules (SlopeRules: footprint slope, walkable to 45 degrees, slower uphill, grip and terrain steps,
    //     capped steerable slides) in both movers: client prediction must run the same movement as the server
    // 15: Last Stand shield charges and a regenerating flag in the snapshot's per-player flags byte, shield hit message
    // 16: Zombies preview: push carts (cart use, cart state messages) and per-run flags (run state message: weapon-slot upgrade)
    // 17: the push cart is a manned gun, not a turret: cart use carries tap / hold, cart state carries the gun's aim
    //     (yaw offset and pitch) instead of turret seconds, and mode 2 is "manned"
    // 18: the Zombies mode: game mode 5, zombie / run / event / parts / build / interact / workbench messages (ZUse..ZBench at
    //     the end of Msg), built weapons replicated to clients as build text, the window-opening collision layer (Clip)
    // 19: Zombies dropped builds: bleeding out drops your built weapons as pickups (ZPickup at the end of Msg: appear / gone)
    // 20: team selection: TeamPick / TeamReply at the end of Msg, the team rules and every player's pick at the end of the mode state
    // 21: score limits scale with the player count (ScoreLimits.cs): the mode state's last U16 is the current mode's score
    //     limit (free-for-all kills, team kills, hill points or captures), no longer only the TDM kill limit
    // 22: game modes are modules (Source/Game/Modes): the mode state no longer carries the hill and the flags for every
    //     mode; after the team picks comes the active mode's own tail (a version byte, a U16 length, then whatever the
    //     mode's GameModeModule.WriteState writes: KotH 7 bytes, CTF 36, others none). Game mode 6 is the Dev-only template.
    // 23: buildings (Buildings folder, the Building op with a "name"): BuildingUse / BuildingEvent / BuildingState at the end
    //     of Msg (doors open, shut, take damage and break, windows break; the join-in-progress state), the Doors physics layer
    // 24: prestige hats (GameCosmetics.cs): the Hello carries prestige and level after the name; every roster entry ends
    //     with prestige, level and hat (3 bytes)
    // 25: cosmetic loadout (GameCosmeticLoadout.cs): Msg.Loadout ends with the hat byte (after the kill streaks); the
    //     server keeps it only if the player's reported prestige unlocks it, and the roster carries it (protocol 24).
    // 26: frenzy per weapon class (Source/Game/Frenzy): every snapshot slow entry ends with the player's frenzy level
    //     and frenzy class (+ the host's frenzy-buffs bit), 2 bytes (Snapshot.SlowBytes 16 -> 18).
    // 27: tactical equipment (GameTactical.cs): ThrowableKind gains Flash .. Stim (Msg.Throw / Loadout bytes), and the
    //     new Msg.TacState (devices with the snapshots) and Msg.TacEvent (flash / stun, intercepts, pings...) at the end.
    // 28: ragdolls and blast knockback (Knockback.cs): Msg.Knock at the end of Msg (server -> the pushed client: input
    //     sequence + impulse, put into the prediction replay); blasts change living players' velocity on the server.
    // 29: eight more kill streaks (KillStreaksMore.cs): Msg.StreakState carries 16 earned-streak bits and armour (8 -> 12
    //     bytes), Msg.StreakEvent gains kinds 2-4 (effect ended, crate taken, streak blast), StreakIds 8-15 on the wire.
    // 30: launchers (Source/Game/Launchers): WeaponClass.Launcher weapons, the new Msg.RocketSpawn / RocketSync /
    //     RocketBoom / RocketDetonate at the end, and the Fire packet's trailing lock-on byte.
    // 31: landmines and prop respawns (GameMines.cs): Msg.PropBreak's kind byte gains Game.PropRestoreFlag (0x40, a prop
    //     placed with "respawn" is back), and kill id 254 (Game.LandmineKillId, "Landmine") for neutral blasts.
    // 32: the pre-match lobby room (PreMatchLobby.cs): MatchPhase.Lobby (4) in snapshots, the server info and MatchStart,
    //     and Msg.LobbyState / ChatSay / ChatLine at the end of Msg (lobby settings and pings, lobby chat).
    // 33: blood marks (BodyBlood.cs): every snapshot fast entry ends with the player's 32-bit blood word (hit body parts,
    //     generation, last hit direction; Snapshot.FastBytes 24 -> 28).
    // 34: meaty gibs (Gibs.cs, GameGibs.cs): bit 1 of Msg.Kill's headshot byte is "gibbed" (blown apart by a blast).
    // 35: destructible buildings (GameDestruction.cs): Msg.StructBreak / StructState at the end of Msg; destructible maps'
    //     fingerprints include their chunks (MapDestruction.Map.cs).
    // 36: in-match text chat and voice chat (LobbyChat.cs, GameVoice.cs): ChatSay gains a flags byte (team), ChatLine gains
    //     flags (team / dead / system) and the sender's team; Msg.VoiceUp / VoiceDown / VoiceCtl / VoiceInfo at the end of Msg.
    // 37: the Co-op mode (Source/Game/Pve, docs/archive/PVE-DESIGN.md): game mode 7, Msg.PEnts / PEvent at the end of Msg (enemy
    //     soldiers and co-op events), the Co-op module's mode-state tail (the objective panel), kill id 253 (killed by an enemy).
    // 38: the weapon workbench's barrels and Chain fire (docs/sandbox/WEAPON-BUILDER.md): barrels fit every receiver (the
    //     receiver sizes them), and a build text's style field is honoured again (volley / rotate = the Chain fire box).
    //     The text format is unchanged, but servers and clients must agree on what a build fires like and what fits.
    // 39: the Test Range mode (Source/Game/Modes/TestRange): game mode 8, free-for-all that never ends (an older build would
    //     show it as free-for-all with a score limit and a clock that never apply).
    // 40: Zombies milestone 3 (ZombiesPowerUps.cs, ZombiesAmmoEffects.cs): Msg.ZWorld ends with the floating power-ups
    //     and the Insta-Kill / Double Points timers; ZEventKind MaxAmmo and Fx (a position after the text); bits 6-7 of a
    //     zombie's state byte in Msg.ZEnts (burning, zapped).
    // 41: Zombies disassembly (ZombiesDisassemble.cs): Msg.ZBench kind 3 takes a slot's build apart; Msg.ZBuild flag 4 says
    //     the slot is empty (no text; an empty gun slot 1-2 holds "Empty hands"), also sent to joiners for empty slots.
    // 43: zombie animations (ZombieAnimNet.cs): in Msg.ZEnts a tearing or climbing zombie's yaw byte carries its animation
    //     byte (the board cycle / the climb's progress; it faces its window anyway), still 12 bytes a zombie.
    //     (42 is another feature's number.)
    // 44: the weapon workbench's Action parts (docs/sandbox/WEAPON-BUILDER.md, "Actions: the fire type is a part"): a new
    //     part category (network part ids of the older categories are unchanged; actions sort last), every receiver has
    //     an "action" socket and its fire type and rate come from the action in it. Build texts carry the actions; the
    //     server takes them as sent (no stock actions added), so both ends must agree on the part set and the rules.
    // 45: the APPEARANCE screen's look (Source/Cosmetics/Appearance.cs): 3 bytes after the profile in Msg.Loadout, and
    //     3 more per player after the hat in Msg.Roster (a nibble per axis, 0 = Auto; bots always Auto).
    // 46: attachment kits are 5 bits a slot (Source/Weapons/Attachments.cs: up to 31 attachments per slot; the optic slot
    //     was full at 15): kits are U32 instead of U24 in Msg.Loadout, Msg.Roster, the death cam and the rocket messages.
    // 47: the Zombies round flow (Source/Game/ZombiesFlow.cs): Msg.ZWorld's player flags gain bit 3 (ready for the next
    //     round) and bit 4 (counts for ready-up), and ZWorld ends with a byte (bit 0: the break waits for ready-up); Msg.Ready
    //     during a Zombies match means ready for the next round. Downed players crawl (same input bits, capped speed).
    // 48: the host's gravity setting (Source/Game/GameGravity.cs, 25-200%): a byte at the end of the Welcome and after the
    //     auto-start in Msg.LobbyState, so clients predict falls, jumps and grenades the host's way.
    // 49: the Zombies Infinite Ammo power-up (Source/Game/ZombiesPowerUps.cs): ZPowerKind 5 in Msg.ZWorld's floating
    //     power-ups, and a third timer (Infinite Ammo's tenths of a second left) after Insta-Kill's and Double Points'.
    // 50: zombie voices (Source/Audio/ZombieSounds.cs): bit 3 of a zombie's state byte in Msg.ZEnts is the head bit (a head
    //     hit in the last 4 ticks while alive, a headshot kill once dead); the state is the low 3 bits.
    // 51: Zombies slot machines (Source/Game/ZombiesSlots.cs): Msg.ZWorld ends with the machines (a count, then 11 bytes
    //     each: state, heat, owner, spin counter, three reel symbols, result / tier / auto-scrapped, the part, tenths left).
    // 52: lobby settings in the lobby room (Source/UI/UiLobbyRoom.cs): Msg.LobbyState's flags gain Destruction (32), Allow
    //     voice chat (64) and dead players' chat private (128), and a bot gear byte follows the gravity byte.
    // 53: Zombies answers (2026-10-26): a slot machine's result can be 4 (a melee build: its part field is then an index into
    //     the standard builds) and the reels gain the blade symbol (9).
    // 54: Zombies box disassembly fix (2026-10-26): Msg.ZBench kind 5 takes the mystery box's OFFERED build apart (the slot byte
    //     is ignored); kind 3 (a slot's build) now only works at a workbench.
    // 55: per-category Zombies slot machines (Source/Game/ZombiesSlotWin.cs): Msg.ZSlotWin (machine, player, result, part or
    //     melee build index, tier, flags) shows every win to everyone; a map's slot machine may name a part "category".
    // 56: Zombies without scrap (2026-10-27): Msg.ZRun loses its scrap count (just the loose parts); a slot machine result
    //     has no scrap value (0 nothing, 1 points, 2 part, 3 melee) and its reels no cog (0 skull, 1 coin, 2-7 gems, 8 blade);
    //     the result byte's bit 7 (and Msg.ZSlotWin's flag bit 0) now means a part you held plenty of paid points instead;
    //     Msg.ZBench kinds 1 and 2 (break down, craft) are gone.
    // 57: Zombies has 12 perks (seven new ones, 2026-10-27): the perk flags in Msg.ZWorld are 16 bits, and bit 5 of a
    //     player's flags says the armour plate (Bulwark Brew) is up.
    // 58: Zombie hordes (hundreds alive late game): Msg.ZEnts is sent to each client on its own, interest-managed (the
    //     zombies that matter most to that client, at most 80 a packet), with a 16-bit horde size and entry count; an
    //     entry carries the window byte only outside, at a window or swiping (11 or 12 bytes).
    // 59: Zombies start round and test kit (Source/Game/ZombiesStartRound.cs): Msg.LobbyState ends with the start round
    //     and a Zombies flags byte (bit 0: the test kit).
    // 60: Weapon tweak window (Source/UI/UiWeaponTweaks.cs): Msg.WeaponTweaks (class multipliers: count, then class, stat,
    //     value; per-weapon overrides: u16 count, then weapon id, field index, value), sent on a change and to joiners.
    // 61: map logic (Source/Game/GameLogic.cs, Maps/README.md "Map logic"): Msg.Logic at the end of Msg (a LogicMsgKind byte
    //     first: entity flags, a button or lever used, a mover's control clock as three doubles, a sound, a notice, the
    //     joiner's full flags); movers can be started and stopped, so their pose follows that clock.
    // 62: Grenades in Zombies (2026-10-27): every player entry in Msg.ZWorld ends with the grenade kind and how many
    //     are left (the server tops them up every round; ZombiesRules.json "grenades").
    // 63: Shots leave the muzzle that fired (Source/Game/GameMuzzle.cs): Msg.Shot from a built gun with several barrels
    //     ends with a count and each end's barrel index (one byte each), after the ends and the wall origin.
    // 64: independent receiver fire rates (Source/Game/GameFireGroups.cs): Msg.Fire ends with the lock-target byte (0xFF
    //     when none) and a u16 mask of the receivers that fired on a volley build (0 = all); the server budgets each one.
    // 65: Zombie dismemberment (Source/Game/ZombieLimbs.cs): zombie ids are 15 bits, and in Msg.ZEnts the top bit of an
    //     entry's id says a limbs byte follows the entry (bits 0-3: right arm, left arm, right leg, left leg lost; both legs is
    //     a crawler), 11-13 bytes a zombie.
    // 66: Zombies casino tables (Source/Game/ZombiesCasino.cs): Msg.ZCasino (a table's state, server -> all) and
    //     Msg.ZCasinoAct (a player's move, client -> server) at the end of Msg, after Msg.Logic.
    // 67: Modular grenades (Source/Game/GameGrenades.cs): builds in the Zombies grenade slot (Msg.ZBuild slot 5);
    //     ThrowableKind.Built; Msg.Throw of a built grenade ends with the cook time (1/50 s), Msg.ProjSpawn with what it is
    //     (thrown, bomblet, aftershock) and Msg.Explode with the payload, radius and duration (tenths) and that byte;
    //     Msg.ZGrenade at the end of Msg (remote detonation, a lure's closing bang).
    // 68: The Cathedral's bell siege (Source/Game/ZombiesClimb.cs): zombie state 7 (ZState.Scaling: on a climbable face)
    //     in Msg.ZEnts' state bits; map logic "zclimb" and Zombies areas with heights (map data, not the wire).
    // 69: Zombies slot consolations and unlimited loose parts (2026-10-27): Msg.ZRun is a u16 count of kinds, then each
    //     name and a u32 count (was a byte count of at most 200 kinds, 255 each); a slot machine's result byte in Msg.ZWorld
    //     uses bit 6 and Msg.ZSlotWin's flags bit 1 for a consolation part (a blank pays one: result 2, the reels' skull).
    // 70: Zombies drop items (Source/Game/ZombiesDropItems.cs): Msg.ZDropItem (client -> server: drop the gun in hand or
    //     loose parts) and Msg.ZPartDrop (server -> all: loose-part pickups) at the end of Msg; Msg.ZPickup's appear
    //     message ends with the round the dropped build lasts to (u16, 0 = time only).
    // 71: The mass horde's crowd (docs/sandbox/MASS-HORDE.md, Source/Game/ZombiesCrowdNet.cs): Msg.ZCrowd at the end of Msg
    //     (per-cell crowd counts and headings, changes or a keyframe), sent only on maps with a "crowd".
    // 72: The Zombies trader (Source/Game/ZombiesTrader.cs): Msg.ZTrader (the trader and his shelf, server -> all) and
    //     Msg.ZTraderBuy (a purchase: item, visit, count; no purchase limit, client -> server) at the end of Msg.
    // 73: Zombie types (Source/Game/ZombieTypes.cs): in Msg.ZEnts the limbs byte's top four bits are the zombie's type and a
    //     typed zombie carries a type state byte (plates, grabbing); Msg.ZWorld's player flags bit 6 is "held by a grabber".
    // 74: Back to lobby (Source/Game/GameHostBye.cs): Msg.HostBye at the end of Msg (server -> clients: why the host is
    //     closing the connection), and the protocol number at the end of Msg.Welcome and Msg.Hello: a different build is
    //     refused when it joins, with the reason, instead of misreading packets later.
    // 75: Active ragdolls (Source/Render/Ragdolls.cs): Msg.Kill ends with the death (the hit body part and its cause in one
    //     byte, the overkill in HP and as a share of the hit); a dead zombie's health byte in Msg.ZEnts is its death info
    //     (Game.ZDeathInfo: overkill share, head / melee / explosive).
    // 76: Steam (Phases 1 and 2, merged together; docs/steam/STEAM.md). Msg.SteamIds at the end of Msg (a client's own
    //     Steam ID after its Hello; the server's table of every Steam player's id with each roster, sent only when at least
    //     one player is on Steam) and Msg.SteamAuth after it (a client's Steam session ticket for the host; the host's
    //     refusal with a reason). Packets travel the same over RakNet and Steam sockets. A game without Steam sends nothing new.
    // 77: Sandbox mode and constructs (docs/sandbox/CONSTRUCTS.md): GameMode.Sandbox at the end of the modes; Msg.CBody,
    //     Msg.CPose and Msg.CAct at the end of Msg (construct structure and health, poses at 20 Hz, players' tool and edit
    //     actions); the Sandbox mode-state tail carries each player's tool, held part, seat and edit in progress.
    // 78: Sandbox constructs milestone 2 (docs/sandbox/CONSTRUCTS.md): construct structure carries each part's logic setting
    //     and signal, joint types, lock and wired flags, and the wires; poses carry joint speeds and the signal parts' values;
    //     Msg.CAct gains Wire, Unwire, Setting and SeatKeys; the Sandbox state tail's tool can be the linking tool (version 2).
    // 79: the Sandbox debug parts menu (docs/sandbox/CONSTRUCTS.md): CActKind.Rack carries a pick byte (0: the rack's next
    //     kind; n: part id n - 1, from the menu) and CActKind.Blueprint (a blueprint index) builds one in front of the player.
    // 80: seated Sandbox players (docs/sandbox/CONSTRUCTS.md "Seats"): a seated player's snapshot entry carries the seat
    //     (construct id and seat part, in the mantle extension with mantle ticks 0) and a yaw relative to the seat's facing.
    // 81: Sandbox salvage (docs/sandbox/CONSTRUCTS.md "Salvage and the inventory"): a construct's Msg.CBody carries its
    //     owner and a "damaged" flag; CBodyKind.Inventory sends a player their own inventory (part counts, scrap, materials).
    // 82: Sandbox construct weapons (docs/sandbox/CONSTRUCTS.md "Construct weapons"): Msg.CFire at the end of Msg (each tick's
    //     shots, blasts and cook-offs), CBodyKind.Ammo (rounds and fire changes), and a construct's structure ends with the
    //     parts holding rounds or on fire.
    // 83: Sandbox milestone 3 links and power (docs/sandbox/CONSTRUCTS.md "Milestone 3"): CBodyKind.Links (couplings and wires
    //     between constructs), the charge, power flags and gear in CBody and CPose (and the fuel in CPose), CAct.Wire's to-construct.
    // 84: Sandbox free placement (docs/sandbox/CONSTRUCTS.md "New constructs"): CAct.PlaceNew carries the surface normal, the
    //     part's Rot24 turn and grid/anchor flags; CAct.Join (weld two constructs into one); a construct's "pinned" flag in CBody.
    // 85: Sandbox physical storage (docs/sandbox/CONSTRUCTS.md "Physical storage"): a construct's structure lists its storage
    //     parts' store handles, CBodyKind.Store sends one container's contents, CActKind StoreIn / TakeStored / Bin;
    //     every player's backpack: CBodyKind.Pack (a player's pack contents), CActKind Stow / Draw.
    // 86: Sandbox drivetrain parts (docs/sandbox/CONSTRUCTS.md "Drivetrain parts"): the engine's rpm and the drive note in
    //     CBody and CPose.
    // 87: Sandbox glass (docs/sandbox/CONSTRUCTS.md "Glass"): CFireKind.Shatter in Msg.CFire (a glass part broke: where, its
    //     half size), so every PC bursts it into shards.
    // 88: Sandbox physics gun (docs/sandbox/CONSTRUCTS.md "The physics gun"): CActKind Grab / GrabSteer / GrabRelease /
    //     GrabFreeze / UnfreezeAll; CBody's frozen flag and who froze it; the mode-state tail (version 3) carries each
    //     player's held construct and grab point (the beam); the physics gun's tool byte (8).
    // 89: Sandbox configure tool (docs/sandbox/CONSTRUCTS.md "The configure tool"): CBody ends with the part settings off
    //     their defaults; CActKind.Configure (the settings of one or more parts of a kind); the configure tool's tool byte (4).
    // 90: Sandbox routed links (docs/sandbox/CONSTRUCTS.md "Routed links"): Msg.CBody carries a construct's routed links
    //     (data, power, pipe, shaft, chute: endpoints, junction, nodes on the 1 cm grid, segment health) in place of its wires;
    //     CAct.Route / RouteEdit at the end of CActKind; part ids are two bytes everywhere (CBody parts, stores, the inventory,
    //     the mode-state tail's held part, CAct.Rack's pick).
    // 91: Sandbox actuator sizes (docs/sandbox/CONSTRUCTS.md "Actuator sizes and strength"): Msg.CPose carries a byte per
    //     joint after its angle and speed, its load against its rating (hundredths), for the configure panel's bar and the
    //     overload tint; a construct may have 16 joints (was 8).
    // 92: Sandbox spawns (docs/sandbox/CONSTRUCTS.md "Spawning bots and zombies"): CAct.Spawn / ClearSpawns at the end of
    //     CActKind; routed data links may name a part's data port (0x80 | k: the Bot and Zombie Spawners' inputs and
    //     outputs); a part takes up to 12 settings (CAct.Configure); the Sandbox relays the zombie messages (ZEnts, ZEvent, ZCrowd).
    // 93: Sandbox cargo volumes (docs/sandbox/CONSTRUCTS.md "Cargo volumes"): CBody Full ends with the construct's carrier
    //     (u16, 0: free) and, when carried, its volume's segment (u8) and its pose there (vec, 4 x f32). No new messages.
    // 94: Sandbox snappy building (docs/sandbox/CONSTRUCTS.md "Snappy building"): CAct.Snap at the end of CActKind (undo the
    //     last placements, quick building on or off, pick a part off a construct, take a kind into the hands).
    // 95: World links and hoses (docs/sandbox/CONSTRUCTS.md "World links", "Hoses"; board item wl01): CBodyKind.WorldLinks
    //     at the end of CBodyKind (every world link and hose off its reel), CAct.WorldRoute / WorldRouteEdit at the end of
    //     CActKind, CFireKind.LinkSnap (a world link tearing off), and the hose parts' role.
    // 96: Sandbox Gun Workbench (GameSandboxBench.cs): CActKind.Bench (open, build, take apart, spawn a standard build); Msg.ZBuild and Msg.ZRun are routed in Sandbox (built weapons, the parts you have at the bench).
    // 97: Sandbox freeform welds (board item fw01, ConstructFreeform.cs): JointType.Fixed (wire byte 5) in CBody's joints and the
    //     welds' poses (joint, welded-on part, position, quaternion) at the end of CBody, CActKind.FreeformWeld / FreeformCut at the
    //     end of CActKind, and EditKind.Weld in the Sandbox hands tail.
    // 98: Sandbox one pipe (board item dev-sandbox-one-pipe-op01, decision 28): a routed link's type byte (CBody's links, CAct.Route,
    //     CAct.WorldRoute, the world links list) is the type alone; the high nibble that held a pipe style is gone (read and masked off).
    //     The fuel and water hose parts became one fluid hose (HoseCarry.Fluid in the part files, not on the wire).
    // 99: Sandbox three-step socket weld (board item sw01, SocketWeld.cs): CActKind.SocketWeld at the end of CActKind (the
    //     piece's socket, the target socket or face point, the angle) and EditKind.SocketWeld in the Sandbox hands tail.
    // 100: Sandbox paint tool (board item pp01, ConstructPaint.cs): the paint tool's tool byte (9), CBodyKind.Paint at the end of
    //     CBodyKind (paint changes), CActKind.Paint at the end of CActKind, and CBody Full ends with the painted parts and links.
    // 101: Sandbox body sync (board item pd01, ConstructNet.cs): a CBody Full carries the server tick of its pose (u32 after
    //      the id; a client keeps a newer pose), CBodyKind.Digest at the end of CBodyKind (every 2 s: each body's id,
    //      structure hash, sleep state and a sleeping one's pose, in chunks) and CActKind.Resync at the end of CActKind
    //      (u8 n, n x u16 body: those bodies whole again); CPose packets take turns among the moving bodies.
    // 102: Sandbox ride frame (board items rf01 and ba01, ConstructRide.cs): a player entry's extension may be a ride (kind 254:
    //     the construct, its segment and the feet in its frame), the own block carries the exact ride state, CPose adds
    //     each body's turn rate, and CfgKey.Grip at the end of CfgKey (panels and floors).
    // 103: Sandbox splitter muzzles (board item ms02, ConstructWeapons.cs): a CFire shot event carries a u8 muzzle (which of the
    //     gun's barrel tips the round left, 0 for a gun with one).
    // 104: Sandbox named link ports (board item np01, ConstructPorts.cs): the port bytes of a link keep their layout, but a shaft
    //     link's port is now one of the part's named shaft ports (an engine's "Drive out"...), and a pipe or power link may end at
    //     a part's k-th named port of its type (0x80 | k; the first is still 255). A host and client must agree on the part files.
    // 105: Sandbox remover tool (board item rt01, ConstructRemover.cs): the remover's tool byte (10) and CActKind.Remover at the end
    //     of CActKind (u16 n, n x (u16 body, u8 is-link, u8 part or link): the server deletes them outright, links and cut-off
    //     pieces following).
    // 106: Sandbox salvage haul (board item sh01, decision 31, ConstructRecycler.cs): no scrap: the inventory message drops its scrap u32,
    //     a store (CBody Store) ends with its material (u8, RecyclingTable id) and a busy flag (u8), and a wrecked bundle's Setting is a material.
    // 107: Sandbox point weld (board item pw01, PointWeld.cs): CActKind.PointWeld at the end of CActKind (u16 piece, u8 part, vec point,
    //     u8 facing, u16 construct, u8 part, vec point, u8 facing, u16 angle): the welder welds clicked points face to face.
    // 108: terrain destruction (Sandbox, decision 16, TerrainEdits.cs): Msg.TerrainDig at the end of Msg (u16 count, then u8 kind,
    //     vec centre, u16 radius in cm per op), sent on every crater and to each joiner (the match's whole log).
    // 109: the host's dev Infinite ammo (F7 window, GameDevAmmo.cs): bit 2 of the lobby state's Zombies flags byte.
    // 110: Sandbox gathering (ResourceField.cs, ConstructGatherer.cs): Msg.ResourceFell at the end of Msg (u16 count, u32 tree keys),
    //     sent as trees fall and to each joiner; the iron ore material joins the bulk ids.
    // 111: felled trees grow back: Msg.ResourceGrew at the end of Msg (u16 count, u32 tree keys), sent as they regrow.
    // 112: gathering modules and the Recycler gain a Run data input: a store's busy byte is now flags (1 busy, 2 held off by its wire).
    // 113: ground drill (GameSandboxSculpt.cs): ConstructTool.GroundDrill (7) on the wire, CActKind.Sculpt, DigKind.FillDirt, FillStone and FillSand.
    // 114: refining (ConstructRefining.cs): copper, gold and planks join the bulk ids; a store's flags byte gains 4: a production machine's input follows (u16 amount, u8 material, u8 refused material).
    // 115: Inventory Beacons (ConstructBeacons.cs): CBodyKind.Beacon (a player's own: their beacons' state, totals and the counts that changed, one bounded packet at a time),
    //     CActKind.BeaconMaterial, and a store's flags byte gains 32 (with Storage Volumes, 116): a beacon's network follows (u16 stores, u16 parts).
    // 116: Storage Volumes (ConstructStoreVolume.cs): a store's flags byte gains 8: the amount's top u16 follows, and 16: parts by kind follow (u16 kinds, then u16 part, u16 count); a chute link may name a chute port.
    // 117: drive shafts into drills (ConstructDrillDrive.cs): a store's flags byte gains 64: a shaft-driven drill's state follows (u8 ShaftState, u16 rpm, u8 share of its rate).
    // 118: Assemblers and mixed inputs (ConstructAssembling.cs): a store's flags byte's 64 now says a second flags byte follows (1: the shaft state above; 2: a mixed input follows (u8 materials, then u8 material, u16 amount)); 4: an Assembler's u8 blocked and u16 refused part; material ids go up to 63 (the arrays only).
    // 119: extrusions (ConstructExtrusion.cs, ConstructExtruder.cs): in a CBody Full's part list the part id 0xFFFE means a piece's key follows (u8 preset or 255 and a u64 section, u16 width, height and length in cm, u8 material with 128: on a die); CBodyKind.Extrude: (u16 id, u8 part, u16 length) a piece that changed length; the Extruder's stall reason rides in a store's refused byte.
    // 120: modular engines (ConstructEngine.cs): the top four bits of a construct's power flags are the engine's load (0 to 15), for the smoke and the sound.
    // 121: capital parts (Construct.MaxParts 8,000): every part index on the wire is u16 (CBody parts, extrusion lengths, stores, links, joints, routes, ammo, paint, config, health, CFire, couplings,
    //     wires, world links, hoses, a seat, every CAct), part positions and link nodes are 3 bytes a coordinate (+-83 km on the 1 cm grid), part health is u24; a pose's signals come
    //     in a window (u16 first, u8 count); CBodyKind.Patch sends a big body's structure as a byte patch on the one before.
    // 122: big drive (ConstructThrust.cs, ConstructPlant.cs): a CPose's fuel is a float (a capital tank holds millions of litres), a CPose and a CBody Full gain thrust and smoke bytes, and the power flags gain 16 (the hover hold): the engine's load moves to their top three bits (0 to 7).
    // 123: large systems: a coupling's chain length is a u16 in hundredths of a metre (a winch reels up to 64 m; ConstructLinks.cs).
    // 124: flexible joints (ConstructFlex.cs): JointType.Flex (wire byte 6) in CBody's joints: a part's ball is two or three joints in a row; a part's settings and the pose's angles carry the rest.
    // 125: the space bubble (GameSpace.cs, docs/space/SPACE.md): Msg.Space at the end of Msg: a map a star system's body names is
    //     played in that system; the host sends the bubble (map, system file and hash, body, clock), the clock (tick, time ns,
    //     warp) and its ships (tick, count, u16 id + 58-byte ShipState each).
    // 126: creative Sandbox's noclip (GameNoclip.cs, NoclipMove.cs): Msg.Input gains a trailer byte after the mover ticks (the wish, a bit per command); a snapshot's fast entry gains extension kind 253 (flying, no more bytes).
    // 127: Sandbox's Creative or Survival lobby option (GameSandboxSurvival.cs): Msg.Welcome ends with a survival byte, and bit 4 of Msg.LobbyState's second Zombies byte carries it.
    // 128: phase 6, the galaxy (Game/GameSpaceJump.cs): Msg.Space's Bubble ends with the galaxy's hash (u32); a Ships packet gains the system's galaxy index (u8) after the tick, and each ship the construct it pictures (u16) after its id.
    // 129: saved worlds (GameWorldSave.cs): Msg.Hello ends with the player's world key (u64), Msg.LobbyState with the world's name.
    // 130: build stations (ConstructBeacons.cs, BuildAids.cs): CActKind.BuildAid, CBodyKind.Aids (one player's aids and mirror plane); the selector's tool byte (11) and BuildAidOp.Select (GameSandboxSelect.cs: selections in chunks, group actions, pastes, a blueprint's text in chunks).
    // 131: the Hands tool (ConstructEditsHands.cs): its tool byte (12), CActKind.HandTake and CActKind.HandDrop.
    // 132: contraption space (ConstructRideMove.cs): Msg.Input gains a trailer after the noclip byte (a bit per command, then for each set bit the construct, u16, and the look in its frame, 2 x f32); a snapshot's ride extension gains the rider's up (3 x i8), the own block its up and velocity in the frame (2 x vec).
    // 133: the Analog Lever (AnalogLever.cs): CActKind.AnalogLever, CBodyKind.Analog ((u16 body, u16 part, u16 value) each); its value rides in a CBody's settings for joiners.
    // 134: ropes and springs (ConstructConnectors.cs): CBodyKind.Connectors (whole list or patch, u16 part indices), CActKind.Connector, CFireKind.ConnectorSnap (both ends, kind and size).
    // 135: linear rails (ConstructLinear.cs): joint type byte 7 (Slider); a pose's joint angle is in centimetres, not millimetres, on a sliding joint that reaches past 30 m.
    // 136: tracks (ConstructTracks.cs): a full body ends with its tracks (wheels, settings, health), CActKind.Track, the track tool's byte (13).
    // 137: free joints (ConstructGrab.cs, ConstructLinear.cs): joint type byte 8 (Swivel); CActKind.Grab gains u16 part (0xFFFF: the whole construct) and u8 "on its moving side"; the mode-state tail gains the held joint's segment after the grab point.
    // 138: Fluid Tanks (ConstructFluid.cs): CBodyKind.Fluid ((u16 body, u16 part, u8 fluid, f32 fill) each, 5 Hz while they change); what a tank holds rides in a CBody's settings for joiners.
    // 139: control modules (ConstructModules.cs): a seat drives or guns only through a Driving or Turret Module, worked out on each peer from the data links, so older peers would disagree on who drives; drive ports on engines, gearboxes, steering pivots, thrusters and hub motors shift no existing port.
    // 140: pieces of a mechanism frozen on their own (ConstructFreeChain.cs): CActKind.FreezePiece; a full body's joint flags gain 8 (frozen), and its frozen-by byte counts with no base frozen too.
    // 141: links have no length limit (ConstructRoutes.cs): a link's node counts and node indices are u16 (CBody's links, CBodyKind.WorldLinks, CActKind.Route's parent segment and count, CActKind.RouteEdit's node, CActKind.WorldRoute's count).
    // 142: modular shelves and the Smart Terminal (ConstructTerminal.cs): CBodyKind.Terminal, CActKind.TerminalPull; a stored pile counts to 48 in a shelf's slot; 1,024 store handles.
    // 143: the Wheel Former and round extrusions (ConstructExtrusion.cs): a piece's wire key has profile bytes 254 (round), 253 (pipe, then u16 wall) and 252 (wheel); CBodyKind.Extrude carries u16 width, height and length; the Cut-off Saws are gone (a logic kind, a part's Cut input moved to the machine).
    // 144: the Press and display panels (ConstructPress.cs, DisplayPanel.cs): a press's store sends its stall in Refused and its bay refusal in Blocked, which may now be any byte; ExtrudeStall.ChuteWaits; SocketKind.PressDie; new parts and materials in the tables.
    // 145: the story people speak (GameStoryTalk.cs): a ChatLine's flags gain Say (8: said aloud by a body, shown over its head, sent only to those near) and Radio (16: a broadcast, with System).
    // 146: free travel step 2 (GameTravel.cs): Msg.Travel hands a ship and a planetoid to a traveller's own game and back.
    // 147: free travel step 3 (GameTravelMeet.cs, RelayTransport.cs): Msg.Relay carries a keeper's and a visitor's games' packets through the host; Msg.Travel purposes 3-7 (a visitor's ship in and out).
    // 148: flame and harpoon (ConstructHarpoon.cs, GameSandboxHarpoon.cs): a connector ends with two u8s, its ends' players (id + 1, 0: none), and CActKind.Harpoon. A client now reads a CFire shot's part as the u16 the server always wrote (a u8 read dropped every shot packet as malformed, so clients drew no construct gun fire).
    // 149: the Smart Terminal's screen (ConstructTerminal.cs): a store's second flags byte gains 8: what a terminal is pulling follows (u16 id, u8 is-a-material, u8 pulls under way, u8 seconds).
    // 150: artillery (ConstructShells.cs): CFireKind.ShellOut and ShellLand in Msg.CFire.
    // 151: hydraulics (ConstructHydraulics.cs): ConnectorKind.Cylinder in the connector list (a size byte's 0x40 asks for the electric kind in CActKind.Connector). CActKind.Loom: the linking tool lays links along one run (ConstructRoutesLoom.cs).
    // 152: ammo feeds (ConstructAmmo.cs): RouteType.Feed (a link type byte), PartRole.AmmoSwitch, a new CfgKey; rounds drop and dig, on the server only.
    // 153: logic parts (LogicBlocks.cs, LogicDisplays.cs, LogicInputs.cs, LogicText.cs): CActKind.KeyPress and PartText, CBodyKind.Reading ((u16 body, u16 part, f32) each); a CBody ends its settings with the readings (u16 n, u16 part, f32) and the messages (u16 n, u16 part, u8 slot, text).
    // 154: no-collide pairs (ConstructNoCollide.cs): CBodyKind.NoCollide, CActKind.NoCollide.
    // 155: machine screens (MachineScreens.cs): a store's second flags byte has 16 for a job's progress, and CfgKey.Ink and Ramp.
    // 156: the Nudge tool (ConstructNudge.cs, GameSandboxNudge.cs): ConstructTool.Nudge (byte 14), CActKind.NudgeBegin, NudgeSteer and NudgeEnd.
    // 157: the no-collide tool (Program.SandboxNoCollide.cs): ConstructTool.NoCollide (byte 15); CActKind.NoCollide now needs it in hand, not the attach tool.
    // 158: the powder charge (PowderCharge.cs): CfgKey.Charge, a config slot on builder receivers; a build text's style field may end "@percent".
    // 159: talking to the story's people (GameStoryChat.cs): CActKind.Talk (u8 the person's body, u8 what is asked).
    // 160: doors: CfgKey.Pushable, a config slot on passive hinges, and their Push data port.
    // 161: player factions (GameSandboxFactions.cs): Msg.Factions (the table) and CActKind.Faction (found, invite, accept, leave, remove, give).
    // 162: free travel route 1 (GameTravel.cs, GameTravelPlace.cs): the host runs every planetoid; Msg.Travel is one packet (purpose 1 visit: world, map, place number; 2 home), Msg.Relay goes between a traveller and a planetoid's number on the host only.
    // 163: a steering differential takes a data link (DataIn "Steer": the link rules peers check against each other) and a config slot, CfgKey.SteerKind.
    // 164: a build text's length is a U32 (Msg.ZBuild, Msg.ZDrop text, CActKind.Bench): the Sandbox's builds have no part limit.
    // 165: flying rounds (ConstructRounds.cs): CFireKind.RoundOut in Msg.CFire.
    // 166: Video Screens and Music Players (ConstructMedia.cs): CActKind.Media, CfgKey.Loop, and a CBody's messages are followed by the media lists (u16 n; each u16 part, u8 state, u8 line, u8 by, u32 start tick, u32 seq, f32 paused at, u8 lines, the lines).
    // 167: touch panels and hands on a page (PanelTouch.cs, Program.SandboxPointer.cs): CActKind.PanelTouch, MediaOp.Seek, and a u8 mark in a CBody's media lists, after paused-at.
    // 168: speakers (ConstructSpeakers.cs): new CfgKeys, and a Video Screen or Music Player is a data output.
    // 169: Browser Screens (ConstructMedia.cs): MediaOp.Go, and a media line may be a web address, up to 300 characters.
    // 170: lift cells (ConstructLift.cs): new Fluids, CfgKey.Hole, CActKind.PatchCell, and CBodyKind.Fluid carries a hole (f32) on each entry.
    // 171: a seat's roll keys: CActKind.SeatKeys's byte gains roll left (8) and right (16), a Driving Module gains a "roll" output.
    // 172: Flight Stabilizers: CLogic.FlightStabilizer, 17 new CfgKeys, a part's settings up to 18, a Flight Panel's touch actions.
    // 173: wings and rotors (ConstructAero.cs, ConstructRotor.cs): a CPose carries rotors' speeds and control surfaces' angles after its joints, ExShape.Fan pieces in a Full's part list, new CfgKeys.
    // 174: rotors' blade counts and styles: a Fan piece's wall is kind, style and blades, ExShape.Blade pieces, CfgKey.BladeStyle, blade wear as masks.
    // 175: jets, rockets and repulsors (ConstructBoost.cs): Fluid.Oxidiser, CfgKey.Grain, CLogic.Decoupler and AntiGrav, thruster kinds, a decoupler splits a body into two live ones, CBodyKind.Flight, the Flight Stabilizer's "pattern" setting becomes "keys".
    // 176: carrier work and pilot gear (ConstructCarrier.cs, PilotGear.cs): CLogic.Mooring, a seat's hook and eject keys in CActKind.SeatKeys, the recipient's worn gear in its snapshot (flag 8).
    // 177: flight in survival: ExShape.Wing pieces and CfgKey.WingKind/WingChord/WingSpan (the Airframe Former), Assembler families' recipe lists, the levite materials
    // 178: air weapons (ConstructOrdnance.cs): CLogic.BombRack, ShellKinds Bomb to Flare, a rocket's or missile's flight in CFireKind.ShellOut, CFireKind.ShellStop and ShellSteer, CfgKey.Stabilised and FuseRange; a Flight Stabilizer's seventeenth output, so data ports reach 31 in a link's byte.
    // 179: flight tuning: new CfgKeys, a part's settings up to 64, a CBodyKind.Flight carries the loops' errors.
    // 180: modular ordnance (OrdnanceDesign.cs): a designed bomb or missile in a Full's part list, CActKind.Ordnance, the Ordnance Bench, a bomb's size in ShellOut.
    // 181: Browser Screens stay together (ConstructMedia.cs): CActKind.WebState, CBodyKind.WebState, a lead, scroll and in-page media in a CBody's media lists, and web lines up to 1024 characters with their query.
    // 182: the Flight Stabilizer's setting slots moved (CfgKey.HomeY, WaypointY: a point on a round world).
    // 183: modular ordnance in flight (OrdnanceFlight.cs): ShellOut's designed-weapon block (stages, steering, wings, aim), ShellSteer's aim, stage and guide updates, OrdKind.Spent in a Full's part list.
    // 184: the Modular Bomb Rack (ModularRack.cs): a rack of a shape no part file has in a Full's part list (a mark and three bytes), its settings (CfgKey.Stations to RackInterval) in a CBody, and part files that are its presets.
    // 185: bombs and missiles look like themselves in the air (ShellLooks.cs): ShellOut of a bomb, rocket or missile carries its model (a part file's id or a design's hash) and its turn on the rack.
    // 186: dynamic spawn of faction vehicles (GameSandboxVehicles.cs): CActKind.Vehicle asks the server to make one by style, shape and seed; the built vehicle comes as ordinary bodies.
    // 187: ordnance section lengths (OrdnanceDesign.cs): each section of a designed weapon on the wire carries its length (u16 mm at 25 cm).
    // 188: the Ordnance Rack (ModularRack.cs): a run-time rack shape in a Full's part list is a mark and nine bytes (layout and old size, rows or layers, columns or segments, count, max ordnance length and diameter in mm), CfgKey.RackRows to RackDiameter, part settings and sockets up to 56 stations.
    // 189: limits audit (docs/perf/LIMITS.md): a pose's rotor and control surface window starts at a u16 (it was a byte, which wrapped past 255 on a body with many control surfaces).
    // 190: parts a construct to 16,000 (docs/perf/LIMITS.md): Msg.Fragment carries a reliable message over Steam's 512 KB limit in pieces (SteamTransport.cs), since a capital construct's Full can pass it; a Full's part settings count is a u32 (a u16 wrapped past 4 settings a part at 16,000 parts); part indices and the link count were u16 already.
    // 191: faction vehicles by role and by convoy (GameSandboxVehicles.cs): CActKind.FactionVehicle asks the server for one by role and tier, or for a convoy, in front of the player.
    // 192: the texture paint tool (ConstructFinish.cs): tool byte 16, CActKind.Texture and CBodyKind.Finish at the ends of their enums, and a Full ends with the textured parts; a material always goes by its name, never its row.
    // 193: the fuse tool (ConstructFuse.cs): tool byte 17, CActKind.Fuse at the end of its enum, and a Full ends with the fused units (runs of parts with their u32 tag).
    // 194: vehicle kit phase 9, cargo and spares (VehicleCargo.cs): no message changed; a faction vehicle's saved brief is format 2 (its own cargo, VehicleBrief.Stowed), and a blueprint may stow parts in its containers' slots ("stored", filled on the server at spawn).
    // 195: the material painter (PartMaterials.cs): tool byte 18, CActKind.Material at the end of its enum, and in a Full a part of another material after Extrusion.WireMark (kind 246: its file part's id and the material's name, never a row).
    // 196: lofted hull bays (HullLoft.cs): a run-time part named by its key goes on the wire after Extrusion.WireMark as kind 245 and its name as text.
    // 197: massive ordnance (ConstructMegaBlast.cs, docs/sandbox/CONSTRUCTS.md "Massive blasts"): CFireKind.ShellLand ends with the blast's look (u8: 0 plain, 1 fission, 2 fusion, 3 antimatter); a DigOp whose kind byte has 0x80 set is one band of a sliced crater and carries its slice and slices (two u8).
    // 198: lofted bays' keys in their compact form ("~" and three characters a point, "=" for a back section that is the front's; HullLoft.Section.Key): a 196 peer reads them as stand-ins.
    // 199: the survival opening (GameSandboxOpening.cs, docs/story/OPENING.md): Msg.Opening (server -> one client, the beat) at the end of Msg, CActKind.OpeningSkip at the end of its enum.
    // 200: player factions' colours, tags, ranks, asks to join and stances (GameSandboxFactions.cs): Msg.Factions carries them and the story factions' standing; new FactionOps at the end of the enum.
    // 201: the warden's induction (GameTutorial.cs, docs/sandbox/TUTORIAL.md): Msg.Tutorial at the end of Msg.
    // 202: story factions' technologies (GameStoryTech.cs, the removed story (docs/removals-notes.md)): Msg.Factions carries each story faction's learnt technologies (a u8 after each standing) and its technology lines after the names; AsmBlock.Untaught (3) in an Assembler's blocked byte.
    // 203: faction jobs (GameStoryJobs.cs, the removed story (docs/removals-notes.md)): Msg.Jobs at the end of Msg (the jobs window to one client; a take or a drop from it).
    // 204: body styles phase 2 (docs/vehiclekit/BODY-STYLES.md): a lofted bay's key may reach 2 m of half width and 4 m of height, and the part a key names changed (its feet 12 cm in from its ends, its wall rows toned by height, a door bay's ends closed out to a wider section), so both ends must make the same part from it.
    // 205: body styles phase 3 (docs/vehiclekit/BODY-STYLES.md, section 9): lofted cabs, hoods and window panes named by their keys ("Hull Loft (cab...", "(hood...", "(pane..."; HullLoft.Cabs.cs) go on the wire as a lofted bay does; a 204 peer makes stand-ins of them.
    // 206: body styles phase 4 (docs/vehiclekit/BODY-STYLES.md, section 10): a faction's trim and fittings named by their keys ("Hull Loft (trim...", "(deco..."; HullLoft.Trim.cs) go on the wire as a lofted bay does, and the parts some phase-3 keys name changed (a capsule's side panes, a pane's shorter seal, a cage's ridge bar), so both ends must make the same part; a 205 peer makes stand-ins of the new ones.
    // 207: survival death options (GameSandboxDeath.cs, docs/sandbox/DEATH.md): a death byte after the survival byte in the Welcome, its bits in the lobby state's second Zombies byte, Msg.Fate at the end of Msg (where a player wakes, permadeath).
    // 208: the penal colony's lockdown (GameColonyLockdown.cs, docs/story/OPENING.md "Lockdown"): Msg.ColonyAlarm at the end of Msg.
    // 209: co-op story opening and induction (docs/story/OPENING.md, docs/sandbox/TUTORIAL.md "Together"): TutorialOp.Group (server to one client: their group's progress on the step) at the end of TutorialOp.
    // 210: corpses that pile up and that players walk over (GameCorpses.cs, docs/sandbox/CORPSES.md): Msg.Corpse at the end of Msg.
    // 211: the Joystick (AnalogLever.cs, an Analog Lever with "axes": 2): a u16 Y after CActKind.AnalogLever's flags, and after each value of CBodyKind.Analog.
    // 212: hundreds of Sandbox bots (GameSandboxSpawns.cs): player ids up to 223 (spawned bodies above the 32 lobby seats), the snapshot's presence mask a word count and 64-bit words (PlayerMask), up to 15 snapshot parts, and the Sandbox hands state sends people always and a spawned body only while its hand holds something.
    // 213: robot shells (GameRobotShell.cs, docs/sandbox/CONSTRUCTS.md "Robot shells"): Msg.Shell at the end of Msg, CActKind.ShellLeave at the end of CActKind.
    // 214: the Orbital Depot (GameDepot.cs, docs/story/DEPOT.md): Msg.Depot at the end of Msg.
    // 215: per-player tool upgrades (docs/sandbox/TOOL-UPGRADES.md): each player's levels after their hands in the Sandbox mode state (state version 4), CActKind.GrabThrow at the end of CActKind.
    // 216: the ground drill's shaping modes (TerrainEditsShape.cs, GroundShape.cs): DigKind.GradeDirt..SmoothSand at the end of DigKind; a grade's far end follows its op on the wire (Msg.TerrainDig) and its point in CActKind.Sculpt.
    // 217: body styles phase 5 (docs/vehiclekit/BODY-STYLES.md, section 11): lofted bays' keys take a fourth word (a cage's pattern, an open top, an upper floor and its hatch), and stairs and side pods are named by their keys ("Hull Loft (stair...", "(pod..."; HullLoft.Spaces.cs); all go on the wire as a lofted bay does, so both ends must make the same part; a 216 peer makes stand-ins of them.
    // 218: Msg.ZEnts ends with a gone list (a count and that many zombie ids): zombies a client was sent that the server put back into the crowd or freed, dropped at once (ZombiesNet.cs).
    // 219: body styles phase 6 (docs/vehiclekit/BODY-STYLES.md, section 12): balconies are named by their keys ("Hull Loft (balc..."; HullLoft.Balcony.cs) and go on the wire as a pod does; a 218 peer makes stand-ins of them.
    // 220: body styles phase 7a (docs/vehiclekit/BODY-STYLES.md, section 13): lofted bays' keys may carry a lining word (a faction's interior lining, HullLoft.Lining.cs); both ends must make the same part, so a 219 peer makes stand-ins of lined bays.
    // 221: body styles phase 7b (docs/vehiclekit/BODY-STYLES.md, section 14): a lined bay's lining word may carry a window letter (its walls cut, panes on "win" sockets; HullLoft.Lining.cs), so a 220 peer makes stand-ins of glazed bays.
    // 222: storylets (the removed story (docs/removals-notes.md)): Msg.TalkChoices at the end of Msg (a storylet's answers in a player's talk panel), and TalkAsk.Choose + n in CActKind.Talk's byte (the answer picked).
    // 223: body styles phase 7c (docs/vehiclekit/BODY-STYLES.md, section 15): upper storeys' and open decks' bays take a lining word (an open top's followed), closed ends are lined, and lined cabs of every kind draw a dash or console and a steering wheel, so a 222 peer makes other parts from the same keys.
    // 224: walker legs (docs/sandbox/GIANTS.md): role leg (12 part files in Constructs/Parts/Walkers, so part ids after them shift), a leg's drive port takes a Driving Module's link; the feet are posed on each peer, nothing new on the wire.
    // 225: walker legs phase 2 (docs/sandbox/GIANTS.md): leg parts gain a "drive" socket, an "Oil in" pipe port and a "Drive in" shaft port (socket and port indices on legs shift), and a leg works only when fed; a 224 peer would link and power them differently.
    // 226: event doors (ConstructDoors.cs, docs/sandbox/CONSTRUCTS.md "Event doors"): CBodyKind.Door ((u16 body, u16 part, u8 flags) each) at the end of CBodyKind, CfgKey.DoorOpen and DoorLocked at the end of CfgKey, and a door part's three data ports.
    // 227: CActKind.Blueprint's index is two bytes (281 shipped blueprints: those past 255 spawned the wrong one or none)
    // 228: story fragments (the removed story (docs/removals-notes.md)): Msg.Fragments at the end of Msg, CLogic.Cipher at the end of CLogic (the Data Centre Terminal, a new part file in Constructs/Parts/Office, so part ids after it shift).
    // 229: walker feet on the wire (ConstructNetWalk.cs, docs/sandbox/GIANTS.md "Walker feet on clients"): a pose's asleep byte gains bit 1, and a walker's pose carries its gait state and the feet that moved (plus a few in turn) after the rotors; a client no longer finds its own footholds.
    // 230: CActKind.Aircraft at the end of CActKind (docs/vehiclekit/AIRCRAFT.md "In the game"): a creative aircraft spawned flying with a bot pilot, by shape or by air role.
    // 231: dug ground's shape from the same ops (docs/sandbox/TERRAIN-DIGGING.md "Smooth tops"): a crater is open upwards and thin roofs fall in (TerrainEdits.CraterTop), a dug border column makes the cells beside it dug cells, and tops slope over steps up to 4 m (GroundTops.Near/Far, Middle). No message changed.
    // 232: the Logbook's Paths (the removed story (docs/removals-notes.md)): Msg.StoryPaths at the end of Msg. Joining a talk (the removed story (docs/removals-notes.md)): Msg.TalkInvite after it, TalkAsk.Join.
    // 233: STAND-IN: Msg.StandIn at the end of Msg (Source/StandIns: the story's placeholder craft, until the vehicle and ship redo).
    // 234: Msg.Shot carries a kinds byte after the end count (Game.ShotKindBuildOnly): a hit on a build only gets its own hit-marker colour.
    // 235: mains lamps (logic "mains", docs/sandbox/INTERIORS.md phase 11) are left out of a pose's signals: every peer lights them from the circuit (ConstructLamps.Lit).
    // 236: the first Ministry duty (docs/story/DUTIES.md): Msg.Quarry at the end of Msg, CActKind.QuarrySkip at the end of CActKind; stand-in craft gain a Duty purpose (host only).
    // 237: the talk panel's topics: TalkAsk.Place, Self and Advice (6-8) and TalkAsk.Choose moves up to 9.
    // 238: dug ground's shape from the same ops again: a roof thinner than 6 m falls in with a scoop or a crater (TerrainEdits.MinRoof), and side-by-side tops always share their corner height (GroundTops). No message changed.
    // 239: talk topics per person (the removed story (docs/removals-notes.md)): Msg.TalkTopics at the end of Msg, TalkAsk.Topic (13) in CActKind.Talk followed by a u16 (the topic's index).
    // 240: STAND-IN: Msg.StandIn gains a vec from and a 3-byte tint (the ambient traffic's legs, ships and stations: Source/StandIns/GameTraffic.cs).
    // 241: a walker's pose block's flags byte gains bit 8, the plant and the bank hold it below its set speed (Construct.WalkPowerHeld; ConstructNetWalk.cs).
    // 242: CActKind.MakeEngine (at the end of CActKind): creative "Make an engine", the Engine Kit's request (kW, tier, layout, boost, size, fit, seed) built in front of the player (GameSandboxEngines.cs).
    // 243: the version is two bytes everywhere (it would have broken at 255). The handshake (Msg.Welcome, Msg.Hello) already
    //      sent a u16; this server info sends VersionEscape in the old byte and the real version in the tagged extension 'V'
    //      (a u16, last), so a byte-version build reads 255, sees another build and greys the game out; invite codes keep
    //      the version's low byte (InviteCode.cs). No game message changed.
    // 244: conveyors (ConstructConveyor.cs): RouteType.Conveyor at the end of the link types, its width and height (u16 cm each) after a conveyor's bytes in a
    //      Full; CBodyKind.Riders (at the end) carries a body's riding pieces by key; RouteEditOp.Size (at the end) sets a conveyor's size; a store's slot and
    //      kind ids may be Extrusion.WireMark and a run-time piece's key; ExtrudeStall gains ConveyorSmall, ConveyorFull and ConveyorCut.
    // 245: conveyors, phase 2: a rider in CBodyKind.Riders sends its front as an f32 (below 0 while it crosses a junction) and a u8 after its paint (the link
    //      it came through, plus one); the CActKind.Bin act is unchanged (the server takes the aim from the player's look).
    // 246: work orders (WorkOrders.cs): CBodyKind.Orders (at the end) carries a body's queues and bills (u16 part, u8 flags, u16 orders, u32 pieces
    //      left, a note, u8 head count, then up to three 22-byte orders); ExtrudeStall gains NoOrders and OrderMaterial.
    // 247: a body's gear byte (pose and Full) carries in its top bit that its mains are off (ConstructPower.Mains: a wire into every battery, all off);
    //      a rider in CBodyKind.Riders is a store's def (a part id, or Extrusion.WireMark and a key: a press's stamped parts ride too); PressStall gains ConveyorFull, ConveyorSmall, ConveyorCut.
    // 248: a text panel's Text size setting (CfgKey.TextSize, the last setting of every part that shows text: its settings' slots change); CBodyKind.Orders
    //      sends up to 32 orders a list (WorkOrders.Sent), not 3, so a client's screen scrolls through a queue or a bill.
    // 249: a store's second flags byte gains 32: a Piece Rack's columns follow its kinds (ConstructRackPack.Write: u8 columns, each u8 kind,
    //      u16 place mm, u8 stacks, a u8 height each); CActKind gains RackDrop and Rider (pieces off racks and conveyors by hand).
    // 250: CActKind.LineRecipe (u16 body, u16 console, u16 machine, u16 recipe, u8 flags): the recipe picker sets a Line Console's machine's recipe.
    // 251: Assemblers take work orders for catalogue parts (WorkOrders.cs; CBodyKind.Orders unchanged, an order's part is its id) and gain an
    //      implicit Piece out conveyor port (its port bytes); AsmBlock gains ConveyorSmall, ConveyorFull and ConveyorCut (the store's Blocked byte).
    // 252: CBodyKind.Orders ends with the Line Consoles' Made counts (u8 n, each u16 part, u32 made); a Line Console gains the Stop after setting
    //      and the Data out, Alarm, Running and Made outputs (its settings' slots change); refiners, Assemblers, Presses and Piece Racks have a Data out.
    // 253: the Panel Former (feat/panel-former-1). A work order may name a formed panel: its shape byte is 255 (WorkOrders.NamedShape), then u8 material,
    //      u16 count, u16 made and the panel's name as text, in place of the 22 fixed bytes. A run-time part named "Formed Panel (...)" travels as a
    //      lofted hull part does (HullLoft.WireKind and its name). Two new part files (Panel Former, Medium Panel Former) move part ids; a new touch
    //      action, orders.preset.
    // 254: the Crafting Terminal (ConstructCrafting.cs): CActKind gains CraftOrder and CraftCancel; CBodyKind.Craft (at the end) carries a body's
    //      terminals' orders and its stores' reserved parts; a Piece Rack gains an implicit Piece out conveyor port (after its Piece in).
    // 255: the blueprint ghost (feat/blueprint-ghost). CActKind gains SpawnPrepare (u8 inner kind, then that spawn act's own fields: the host prepares
    //      it as a pending spawn), SpawnPlace (u16 token, vec point, f32 yaw), SpawnCancel (u16 token) and SpawnGhost (server -> one client: u8 status,
    //      u16 token, text name; ready: vec min, vec max, f32 low, u16 n boxes, each 3 x f32 centre, 3 x half-float size, 4 x i16 turn, 3 x u8 colour,
    //      u8 alpha, u8 shape).
    // 256: the Building Station (ConstructStation.cs): CActKind gains Station (at the end); CBodyKind.Station (at the end) carries a body's stations' jobs
    //      (state, the blueprint's name, counts, the frozen body, the last part fitted, a note); a new part file (Building Station) moves part ids; three
    //      new settings (bayWidth, bayDepth, bayHeight).
    // 257: uniforms (Source/Cosmetics/Uniforms.cs). The roster gains a u8 uniform per player after the look (bots too), and the look
    //      (PlayerLook.WireBytes) grows to 4 bytes: the fourth is the uniform choice (Issued Uniform or Own Clothes).
    // 258: the tutorial's play areas (Game/GameTutorialBounds.cs): Msg.Quarry gains a u8 after the buses, 1 while the person is
    //      outside their step's area (the panel says so; the marker already points back).
    // 259: pressed parts (the Press rework, phase 1; 258 is the tutorial's play areas, the Panel Designer takes 260): a run-time part named "Pressed Part (...)" travels as a
    //      formed panel does (HullLoft.WireKind and its name); a peer on an older protocol would refuse the name.
    // 260: the Panel Designer (feat/panel-designer-1). CActKind gains CraftNamed (u16 body, u16 terminal, u16 count, text name: a formed panel's order at
    //      a terminal) and PanelDesign (u8 op, text name, text key); CBodyKind.Designs (at the end): the world's shared panel designs, whole; an order
    //      in CBodyKind.Craft may be named (shape 255: u8 material, u16 count, text name, then the id and state as before).
    // 263: bent panels (feat/panel-designer-2; 261 is the Press phase 2's and 262 smart logistics'): a formed panel's name may be the bend kind, with three
    //      more words (a angle, p place, b radius: HullLoft.Panels.cs); a peer on an older protocol would refuse the name.
    // 264: smart logistics phase 1 (feat/smart-logistics-1; planned as 262, renumbered at the merge: main had passed it). CBodyKind.Riders: each rider
    //      gains u16 destination store handle, u16 order id and u8 LogiFlags after the link it came through (ConstructLogistics: the Conveyor
    //      Router's choice and the stuck state on clients).
    // 265: (planned as 261) a sized die (Bracket, Housing, Plate) presses a bay's whole piece into one part; BayRefuse.Bounds rides the press's Blocked byte;
    //      new die parts (Bracket and Plate in every class) move part ids.
    // 266: smart logistics phase 2 (feat/smart-logistics-2): every Assembler gains an implicit conveyor "Piece in" (a chained order's inputs ride in),
    //      so a conveyor link may end on a port an older build doesn't have. Chained orders themselves are server only (the order's note says it).
    // 267: the Press rework's phase 3: PressStall gains Bay2Short, BayRefuse gains Pattern, Hopper and Kit (both ride the press's store bytes);
    //      a press has a Pattern setting (its recipe key); bay 2 is a kit hopper (the store's mixed input and kinds); new die parts move part ids.
    // 268: smart logistics phase 2b: each crafting order in CBodyKind.Craft ends with its chain lines (u8 n, u8 more, each u8 depth,
    //      u16 kind, made, asked, maker part, dest part, stock claimed, a reason): the Orders tab's indented lines on both peers.
    // 270: lofted panels (feat/panel-designer-3; 269 left to the Press's phase 4): a formed panel's name may be the loft kind
    //      ("loft LxWxN tT bH,.. fH,.. MATERIAL": HullLoft.Panels.cs); a peer on an older protocol would refuse the name.
    // 271: the Press rework's phase 4 (269 on its branch, renumbered at the merge): work orders, crafting orders and CraftNamed carry a pressed part by its key ("Pressed Part (...)", the
    //      named shape 255 as a panel's); PressStall gains WantsOrder, BayRefuse gains Order (both ride the press's store bytes); a chain
    //      line's kind is written by ConstructStorage.WriteDef (a run-time piece by its key), not as a u16 id.
    // 272: Msg.Factions ends with each story technology's standing and, per player the story knows, their standings and the
    //      technologies they know (the build menu's locks).
    // 273: Msg.Objective (the "what next" goal line, GameObjectives.cs) at the end of Msg (269 on its branch, renumbered at the merge).
    // 274: CActKind.Celebrate (server -> one client: text title, name, line): the moment in the middle of the screen (GameCelebrate.cs).
    // 275: smart logistics phase 3 (272 on its branch, renumbered at the merge): the Logistics settings (routerSpill, routerHold, storeKeep, storePriority, storeTakes, feedPriority) are new
    //      CfgKeys and new setting slots on Routers, Piece Racks and Crafting Terminals (settings ride CBody by slot).
    // 276: the penal colony's convict labourers: Msg.Labour (every gang, to all and each joiner; GameLabour.cs).
    // 277: Press rework phase 5: the single-piece Assembling rows a die presses are "pressed" markers (they take nothing and build nothing),
    //      so what a peer's Assemblers can build changed. No new bytes: the recipe setting, orders and pressed keys ride as before.
    // 281: Press phase 5b: the 73 pressed marker rows left Assembling.json and the Frame Beam is pressed, so an Assembler's recipe value
    //      (1 + its row's place in its family's list) names another recipe than on 277. No new bytes.
    // 282: sized gun parts phase 1: the Barrel die (three die part files move part ids) and its plain pattern; a pressed barrel's gun
    //      numbers are derived from its key on every peer. No new bytes.
    // 283: Laser Cutter phase 1: cut parts, "Cut Panel (...)" and "Cut Plate (...)", travel as named run-time parts, and a run-time
    //      part's name may be 240 characters (was 128): older builds refuse both. No new bytes.
    // 284: CActKind.ExtruderSection (u16 body, u16 machine, u8 profile, u16 width, height, wall in cm, u64 mask): the Extruder's recipe
    //      picker sets its section and size in one act; Extruders have a Recipe button among their queue buttons.
    // 285: Building Station phase 2: the station part has a Fluid in pipe port (part data both peers must share); the build's tanks and ammo are filled from it and linked bins (no new bytes).
    // 286: Msg.LabourHands (u8 n, each u8 player, u8 scene): story people working among the convict labourers are drawn as one of
    //      the gang (GameLabourHands.cs; the break-out's convicts).
    // 287: Lifters phase 1: the Loader Arm part (Constructs/Parts/Lifters, ids move); CBodyKind.Lifts (at the end): a body's lifters, each its part, state, piece, path, age (ConstructLifters.Write).
    // 288: Msg.Breakout (u8 stage, u8 has a target, vec target, u32 ride tick, u16 hauler, u16 hauler): a player's place in the
    //      convicts' break-out and its ride (GameBreakout.cs).
    // 289: Building Station fill settings: the station part has four more settings (fillFuel, fillAmmo, fillCharge, fillWait; CfgKey at the end), part data both peers must share; no new bytes.
    // 290: Lifters phase 2: the Loader Arm in five tiers (Constructs/Parts/Lifters, ids move); CBodyKind.Lifts adds per lifter u16 carry rise (cm),
    //   u8 why, u16 step plus one, u16 station body, u16 moves (ConstructLifters.Write); CfgKey.LiftMode and CarryHeight (at the end).
    // 291: Smart logistics 4c: a Conveyor Router takes a name (its part text, TextSlots 1), so CBody's text tail may carry one; an older peer refuses it as malformed. No new bytes.
    // 292: run-time parts in the hands by key: the Sandbox hand state's held part is PartRef.WriteCached (a U16 id, or WireMark,
    //      u8 length and the key's bytes); docs/sandbox/design/inventory-run-time-parts.md phase 1.
    // 293: Sized parts phase 3: the Receiver die (two die part files, ids move); a pressed receiver sizes its gun by the merge's law (derived on each peer, no new bytes).
    // 294: Lifters phase 3 (a carried piece pushes players): CBodyKind.Lifts sends the move on the mover clock: u32 start tick, u32 held ticks and
    //   u32 the tick it waits at (0: it runs) in place of u16 age and u16 held (ConstructLifters.Write); LiftWhy gains Player, PlayerStuck.
    // 295: Msg.Breakout's stage gains 3 (away in the Ministry Courier, GameBreakoutShip.cs); no new bytes.
    // 296: Laser Cutter phase 3: the Laser Cutter and Medium Laser Cutter (two part files, ids move); ExtrudeStall.OffcutFull (16) in a
    //   machine's stall byte; a cutter's offcut tenths ride in the store's input amount (ConstructLaserCutter.cs).
    // 297: Laser Cutter phase 3 fixes: a store's second flags byte gains 64, a Laser Cutter's blank on its bed (no bytes; ConstructStorage.Write).
    // 298: Sized parts phase 4: the engine reads scale (ModularEngine.json /2, starterFrom); engine pieces of any sizes make one engine,
    //      each cylinder at its own bore's kW, a small fuel system or booster feeding its bank by the kW ratio (derived on each peer, no new bytes).
    // 299: Inventories phase 2 (made parts counted in the Tab inventory): CBodyKind.Inventory ends with u8 n and n made parts (PartRef, u16 count),
    //   at most 64 kinds, split over several messages past a packet's room; CActKind.TakeMade (a PartRef) sets one down in front of the player
    //   (docs/sandbox/design/inventory-run-time-parts.md; 298 on its branch).
    // 300: Lifters phase 4 (carrying between points; renumbered from the branch's 296): the Lay-down Pad parts (ids move); CBodyKind.Lifts sends the
    //   piece by PartRef (a run-time piece by its key) and, per lifter, u8 put point kind, u16 its part, u8 a press bay; LiftWhy gains NoPoint, NoTaker, Carrying.
    // 301: Inventories phase 3 (a network's made parts): CBodyKind.Beacon and Terminal end with the made list (u8 0 unchanged, or u8 1 whole /
    //   2 continued; a whole list then u16 the kinds it leaves out past 64; u8 n, n x (PartRef, u16 count); split past 12000 bytes); CActKind.TerminalPull flag 4 (a made part: its PartRef after the
    //   flags); a terminal store's pull goes u8 material then a material id (u16) or a part by PartRef (docs/sandbox/design/inventory-run-time-parts.md).
    // 302: Laser Cutter phase 4: CraftNamed carries a cut key ("Cut Panel (...)", "Cut Plate (...)") to a Crafting Terminal or a Panel Designer, and
    //   to a Laser Cutter itself (its Design button's pick, queued there); the cutters' screens gain a Design button (touch regions move).
    // 303: Smart logistics phase 5: CfgKey.FormerStrips (at the end), a new setting slot on Panel Formers (settings ride CBody by slot): a panel too wide
    //   for the network's Extruders is formed of strips only when the player turns it on.
    //   (Main took it as 301.)
    // 304: Sized parts phase 5 (engine pieces off the press): the Engine Die parts (ids move); the Cylinder die's presets on the files' bounds and the
    //   Engine die (Pressing.json); a pressed engine piece's scale and a cylinder's stroke ratio come from its key (derived on each peer, no new bytes).
    // 305: Laser Cutter phase 6 (the Pane): "Cut Pane (rA,B,C tT glass)" travels as a named run-time part (a name older builds refuse), in bodies,
    //   orders, racks and riders; and a formed glass sheet (its blank) is a part now (it threw before), so its key may ride too.
    // 306: Sized parts phase 6: Pressing.json gains 22 Receiver die patterns (the generated receivers with no recipe, never Auto's: a pattern's
    //      "auto": false) and their presets, and a like body's faces settle in Pressed.BuildLike (both peers make pressed parts from it);
    //      41 Assembling rows go (barrels and engine pieces); the recycler holds a preset part's yield to its press cost. No message changes.
    // 307: Inventories phase 4: the Line Layer's stroke and the Replacer's swap name their part by PartRef (a made part by its key), so a made
    //   part can be laid or fitted by kind.
    // 308: Extruder expansion pieces: Die Extensions and Run-out Tables (new part files, ids move), an outBed socket on the Extruders and
    //   SocketKind.RunOut; the grown die and length are read from the construct on each peer (no new bytes).
    // 309: Lifters phase 5b (on the logistics network): a lift word's put point may be a Crafting Terminal's tray (LiftPointKind.Tray, a new
    //   value at the end). The map's lifter edges are worked out on each peer from the parts (no new bytes).
    // 310: Arms and cranes phase 6 (the Bridge Crane): new part files (Crane Rail and Crane Bridge, Medium, Large and Capital) move part ids;
    //      LiftWhy gains NoRail and NoFarRail at the end. The crane's reach box is worked out from its rails on each peer and sends nothing.
    // 311: Bored cylinders: a pressed engine piece weighs what its size's catalogue piece does by metal, and a pressed cylinder's
    //   power follows its bore over the plain bore for its across, worked out from the key on each peer (no new bytes; mass and kW differ).
    // 312: Arms and cranes phase 7: hand orders. CActKind.Lifter (at the end): u16 body, u16 part, u8 op, u8 id, the kind (PartRef), u8 count,
    //   two points (u16 body, u16 part, u8 kind, u8 bay); each lifter in CBodyKind.Lifts gains u8 steered (phase 8: its Lifter Cab steers it, words
    //   at 10 Hz while it moves), u8 the order its carry serves, u8 n and its orders. A new part file (Lifter Cab) moves part ids; op Grab is F in a cab.
    // 313: Stroke power: a cylinder's kW is its bore's times its stroke ratio (its displacement), and an engine needs a starter by its crank's
    //   scale times the stroke's cube root, worked out on each peer (no new bytes; a long-stroke engine's kW, torque and starter differ).
    // 314: Errands (docs/story/DUTIES.md "Errands"): Msg.Errand at the end of Msg (u8 errand + 1, u8 step, u8 has a target, vec target),
    //   CActKind.ErrandDrop at the end of CActKind (no bytes).
    // 315: Msg.Shell carries the chair (u16 construct, u16 seat) after its on byte: every peer draws a shell wearer's body
    //   sitting in the chair (GameRobotShell.cs ShellBodyOf).
    // 316: The colony's day (docs/story/LABOUR.md "The day"): Msg.LabourDay at the end of Msg (u8 period + 1, u64 the scenes on shift);
    //   LabourKind gains Eat and Patrol at the end (Msg.Labour's kind byte).
    // 317: Incidents in the colony's gangs (docs/story/LABOUR.md "Incidents"): Msg.LabourIncident at the end of Msg (u8 scene, u8 kind,
    //   u8 inmate, u32 the tick it began).
    // 318: conveyors run at 1 m/s (ConstructConveyor.Speed, was 0.5): both peers step riders by it, so an older peer would draw them
    //   at half the speed between messages. No new bytes.
    // 319: each thruster's own level for its flame (CBodyKind.Thrust at the end of CBodyKind: u16 body, u16 n, u8 level each, 10 Hz while one
    //   changes; ConstructThrust.WriteShown), and the Flight Stabilizer's "keys" setting takes Ship (FlightPattern.Ship, 4).
    // 320: a craft's radar (docs/sandbox/constructs/weapons.md "Radar"): CActKind.RadarLock at the end of CActKind (u16 body,
    //   u16 target).
    // 321: the rust bucket's breakdowns (GameSandboxBreakdowns.cs): CActKind.Breakdown (server -> clients: u16 body, u16 part,
    //   u8 stage, u8 seconds, u8 say) and CActKind.Mend (u16 body, u16 part) at the end of CActKind, after RadarLock.
    // 322: the Flight Stabilizer's "aiCrew" setting (CfgKey.AiCrew, a new config slot on every stabilizer; ConstructShipAi.cs).
    // 323: orders from the command view (docs/space/COMMAND.md, GameNav.cs): Msg.Nav at the end of Msg (u16 construct, u8 kind, u8 body,
    //   u8 phase, u8 player, 3 x f64 point, f64 radius); CActKind.NavOrder at the end of CActKind (u16 construct, u8 kind, u8 body,
    //   3 x f64 point, f64 radius).
    // 324: sub-blueprints (docs/sandbox/design/sub-blueprints.md): a body's Full ends with its use table and runs of parts with their
    //   use (SubBlueprints.Write: a Patch carries a change); CBodyKind.Station gains after each job its role, a sub-job's header and
    //   its uses' rows (ConstructStationTree.Write); StationOp CancelUse at the end of StationOp; the Building Station's Sub-jobs
    //   setting (CfgKey.SubJobs, a new config slot).
    // 325: one frame per construct (docs/sandbox/design/construct-frame-notes.md): a player in contraption space rides the
    //   construct's body frame (RideSeg 0) and a moving segment under the feet carries them in it; SnapOwn's ride state gains
    //   u8 RideOn (that segment) after RideGrip.
    // 326: trips between planets (docs/space/COMMAND.md "Between planets", GameNavTrip.cs): Msg.Nav gains u64 arrival and u64 departure (space ns)
    //   and f32 dV after the radius, and NavPhase gains Depart, Coast, Correct, Brake, Short and Wait at its end; SpaceMsg.Clock gains a u8
    //   at its end, the host's fuel use in space (percent: ConstructPhysics.SpaceFuelScale).
    // 327: landing from the command view (docs/space/COMMAND.md "Landing", GameNavLand.cs): NavKind gains Land and Come, and NavPhase
    //   Descend and Landing, at their ends (CActKind.NavOrder and Msg.Nav carry them).
    // 328: linked logistics (docs/sandbox/design/linked-logistics.md): CBodyKind.Link at the end of CBodyKind (a body's link parts: ids,
    //   names, status lines as a u8 count then a str each, offers by PartRef, a port's manifest, a Route Computer's docks:
    //   LinkedLogistics.Write); CActKind.Link at the end of CActKind (u16 body, u16 part, u8 LinkOp, u32 a, u32 b, str text); the
    //   Building Station's Sub-jobs setting is a choice (Off, Auto, Linked).
    // 329: the bot brain's crews (docs/sandbox/design/bot-brain.md, phase 1; GameCrew.cs): Msg.CrewSeats at the end of Msg (u16 construct,
    //   u8 n, n x u16 seat part), the seats a crew member works with no body, drawn as stand-ins.
    // 330: the command view's logistics layer (docs/space/COMMAND.md "The logistics layer"): CBodyKind.Link gains, per part after its
    //   docks, u8 n then n x (u32 id, str world, u16 body, str name, u8 flags): an end's answering partners, a Route Computer's stops
    //   (LinkFar).
    // 331: ship works phase 5 (docs/sandbox/design/ship-works.md 8): a body's Full gains f32 Cap (its capacitors' kJ) after the charge; a pose's
    //   asleep byte gains bit 4 (PoseCap), and with it a u8 share of the capacitors after the walk block; GunFx gains Beam at its end.
    // 332: the bot brain's factions (bot-brain.md, phase 3; GameCrew.cs): Msg.CrewSeats gains u8 faction kind, u8 crew alive, u16 scuttle point
    //   (0xFFFF: none) and u8 its stage after its seats (the look line's "Raiders, crew of 4", a charge to disarm); crew bodies are named for
    //   their faction.
    //   Msg.CrewRoster and Msg.Credits at the end of Msg; CActKind.Crew at the end of CActKind (u16 body, u32 uid, u8 CrewOrder): crews, prisoners,
    //   credits (phases 5 and 6).
    // 333: faction relations through play (docs/sandbox/design/faction-controllers.md phase 1; GameCrewFactions.cs, Crew/CrewRelations.cs):
    //   Msg.Factions ends with u8 powers n, n x n x i8 (how each power sees each), u8 pacts k, k x (u8 kind, u8 a, u8 b, u16 minutes held,
    //   u16 minutes left: 0xFFFF none); Msg.PowerNews at the end of Msg. The NPC rows (and CrewSeats' faction byte) are powers, not kinds.
    // 334: no wire change: the factory kit's parts (Constructs/Parts/Factory: ore bunkers, Tipper Body, portal columns, rafters,
    //   roof sheets) move part ids, which both peers must share (docs/sandbox/design/factory-generator.md).
    // 335: machine sounds (SynthMachine.cs, GameMachineSounds.cs): a CPose whose asleep byte has bit 3 (PosePlant) ends with a u8 after
    //   the capacitors' byte, the share of its power plants' whole output they make (a reactor's hum follows it); Msg.MachineSound
    //   at the end of Msg (u8 Sfx, 3 x f32 where: a Robot Shell Dock's clamps).
    // 336: spacewalk gear (docs/sandbox/EVA.md, GameSandboxEva.cs): the roster carries a byte a player after the uniform, their
    //   Eva bits (a space suit, an MMU on it).
    // 337: robot shell wear (GameShellWear.cs, ShellWear.cs): Msg.Shell ends with 8 x u8, the shell's works' wear; CfgKey gains ShellWear0..3
    //   (a Robot Shell's hidden settings) at its end, and the six Shell spare parts move part ids.
    // 338: robot shells keep their damage (no self-heal): CfgKey gains ShellDamage at its end, a Robot Shell's hidden setting.
    // 339: engine generators (ConstructGenset.cs): a pose's plant block gains u8 GenState, and with a set f32 kW it can give, u8 its output's
    //   share and u8 the draw (0 to twice that); the four Generator Heads move part ids.
    // 340: inertia dampeners (a ship's seat key): CActKind.Dampeners (u16 body) at its end; CfgKey gains Dampeners at its end, a Flight Stabilizer setting.
    // 341: docking from the command view (GameNavDock.cs): NavKind.Dock and NavPhase.Docking/DockWait at their ends; CActKind.NavOrder ends
    //   with a u16 target construct, Msg.Nav with u16 target and u16 port (a part index).
    // 342: the Board order (Game/GameNavBoard.cs): NavKind gains Board (a pod flown to a ship's door or hull; Point: the target id, part, 1 for a door)
    //   at its end, and the Limpet boarding pod's 11 parts (Constructs/Parts/Limpet) move part ids.
    // 343: cargo parts (factory-generator-notes.md): CfgKey.Walls after Dampeners, a Storage Volume's walls setting; new part files (bunkers, the Tipping Grate, the Unloading Auger) shift part ids.
    // 344: noclip in a moving construct's frame (NoclipMove.cs, ConstructRide.NoclipFrame): a snapshot's fast entry gains extension kind 248
    //   (a ride's bytes, flying), and the PilotGear step stows a canopy in vacuum (Eva.Vacuum).
    // 345: ladders climbed with an animation (ConstructRideLadder.cs): SnapOwn's climb ends with u8 RideLadder, and when it is set u16 the
    //   ladder and 2 x vec the later legs' ends; a fast entry of kind 247 (RideLadderKind) is a ride entry and then u16 the ladder + 1.
    // 346: groups and admirals (docs/sandbox/design/faction-controllers.md phase 2; GameCrewFleet.cs): Msg.CrewSeats ends with u16 captain's name, u16
    //   admiral's name aboard (0xFFFF: none), u16 group number (0: none); Msg.Intel at the end of Msg; CrewOrder gains Interrogate, Ransom, Interrogator;
    //   Msg.CrewRoster's job byte has bit 7 for an officer prisoner.
    // 347: time speed to 1,000,000x (SpaceClock.MaxSpeed): Msg.Space's clock speed may pass 100,000, which an older client clamped, so its
    //   clock ran ten times slow between the host's clock packets.
    // 348: removals (docs/removals-notes.md). The penal colony went: Msg.Tutorial, ColonyAlarm,
    //   Depot, Quarry, Labour, LabourHands, Breakout, Errand, LabourDay, LabourIncident and Objective (the "what next" line) keep their slots as Removed*, never sent,
    //   and the colony's lore and building parts move part ids, as do the old factions' dressing parts (the Pipe Box and the
    //   rest). Levelling and prestige went: the roster entry loses prestige, level and hat (3 bytes, before the look), the
    //   Loadout message loses its hat byte and the prestige and level after it, and the Hello keeps two zero bytes where
    //   prestige and level were, so the protocol version after them stays where every build reads it.
    // 349: mouse steering key in a ship's seat: CActKind.MouseSteer (u16 body) at its end (flips the Flight Stabilizer's Mouse aim setting).
    // 350: the rendezvous order (Game/GameNavMeet.cs): NavKind gains Meet at its end (Target: the craft met, Radius: the gap kept, m).
    // 351: conveyor inclines: the 27 link support parts (Constructs/Parts/LinkSupports) move the part ids after them.
    // 352: a breaching cutter cuts a door-sized hole out of a hull piece (HullHoles.cs): a body's part may be a "Holed (...)" run-time
    //   part, sent as its key after Extrusion.WireMark and HullLoft.WireKind, which an older client refused as a malformed packet.
    // 353: the Mining Shell (docs/sandbox/design/mining-shell.md): Msg.Shell ends with u8 frame (Constructs/Shells.json), u8 hopper material, u16 hopper units.
    // 354: faction controllers (faction-controllers.md phase 3): Msg.Factions ends with u16 powers gone for good; pact kinds 4-6 (trade, tribute, vassalage); a relation of -100 is a blood feud.
    // 355: the Drill Rack (a new part file moves part ids; CfgKey.ToolsOut after Walls) and the crew's Miner job and Rack station (the roster's job byte).
    // 356: territory and the far layer (faction-controllers.md phase 4): Msg.FactionMap (planets' holders, the groups a player knows of), in the slot of the removed RemovedTutorial (Msg is full).
    // 357: a rack launch's straight run: ShellFlags.Boost, and a designed ShellOut with it carries its way off the rack (vec) and the age guidance takes over (u16).
    // 358: a worn MMU's roll (Karl, 2026-11-18: it rolls and pitches with the mouse): the input packet ends with an i16 roll per command (PilotGear.MmuAxes).
    // 359: players in the politics (faction-controllers.md phase 5): Msg.Factions ends with the pacts between powers and player factions, the powers'
    //   offers, the factions' proposals and blood feuds with factions; FactionOp gains Pact, PactAnswer, PactBreak, CallAllies, ContractTake and ContractDrop
    //   at its end; Msg.Contracts takes the slot of RemovedColonyAlarm (Msg is full).
    // 360: the Limpet's seal sleeve: a "Holed (...)" key may hold "s..." sleeve entries (HullHoles.Sleeve), which an older client can't make.
    // 361: stations (docs/sandbox/constructs/station.md): Msg.Stations takes the slot of RemovedDepot (Msg is full); FactionOp.StationSell (u16 ship) at its end.
    // 362: surrendered crew show their hands up (Karl, 2026-11-18): Msg.HandsUp in the slot of the removed RemovedQuarry (Msg is full).
    // 363: labelled switches (Karl, 2026-11-18): every logic part without messages takes one text slot, its label (ConstructPartDef.Labelled), so CBody's text tail may carry one on a switch; an older peer refuses it as malformed. No new bytes.
    // 364: a worn MMU's inertia dampeners (Karl, 2026-11-18): the input packet ends with a u8 of dampeners-off bits, one per command (InputCmd.MmuCoast).
    // 365: a worn MMU taken off anywhere (Karl, 2026-11-18): CActKind.MmuOff (no bytes) at its end.
    // 366: station haulers and buying: FactionOp.StationBuy (u16 ship, u8 good) at its end.
    // 367: landing leg pods (Karl, 2026-11-18): CActKind.LandingGear (u16 body) at its end; doors gain "held" poses and riding links (drawn, not sent).
    // 368: players as admirals (faction-controllers.md phase 6): CActKind.Fleet at the end of CActKind (a player's fleet group from the command
    //   view); Msg.FleetGroups takes the slot of RemovedObjective (Msg is full).
    // 369: noclip Board inside (creative Sandbox): the input packet ends with a u8 of board bits, one per command, then per set bit a u16 construct and 3 f32 (its rest-frame aim; InputCmd.NoclipBoard); a snapshot fast entry's ride kind 246 is a flyer held for a set-down inside (MoveState.NoclipHold).
    // 370: the Shell Gantry (docs/sandbox/design/mining-shell.md "Shell Gantry"): Constructs/Shells.json gains leg slots and module parts, so part ids move; Msg.Shell ends with a byte a module slot (the worn kit); CfgKey gains ShellKit0..2; Msg.Gantry (the slot of RemovedLabour) carries a gantry's swap; CActKind.Gantry at the end of CActKind.
    // 371: shell storage pods (docs/sandbox/design/shell-pod.md): six pod part files move part ids; CfgKey gains PodShell..PodOreUnits; Msg.ShellPod (the slot of RemovedLabourHands) carries a pod's fold or unfold.
    // 372: local-frame physics (docs/sandbox/design/local-frame-physics.md): a loose body in a moving construct's frame sends its pose in that frame
    //   (CPose: pose flag 16, then a u16 frame after the plants' block, and the pose's position, turn, velocity and spin are the frame's); a Full
    //   ends its carried block with a u16 frame and, when set, the frame pose (vec, 4 f32); a digest's sleeping entry flag 2: the pose is the frame's, a u16 frame follows.
    // 373: weld seams (user, 2026-11-19; ConstructSeams.cs): CActKind.SeamBreak (u16 body, u16 part, u16 other part) at the end of CActKind: the attach tool's RMB breaks one seam.
    // 374: the physics gun's speed build-up in flight (docs/sandbox/design/manipulators.md): a Sandbox hand holding a body sends a u8 boost after its GrabSeg (ConstructGrab.BoostByte).
    // 375: the 4x worlds (Karl, 2026-11-19): a snapshot's fast entry carries its world position and mantle target at 1/128 m (+-65 km), and
    //   its velocity at 1/50 m/s (+-655 m/s), so Glacier's 37 km sky and a 460 m/s orbit fit (Snapshot.WorldPosScale, VelScale).
    // 376: robot shell tool arms (Welder, Cutter, Grip and Sprayer Arm): four module part files move part ids; Shells.json modules gain
    //   "tool" kind (a module byte the wire already carries in Msg.Shell's kit).
    // 377: the Shell Gantry's swap animation (mining-shell.md "Swap animation"): Msg.Gantry carries the slot right after its on/off byte (an
    //   off names its swap: a gantry runs several, queued), and an on's seconds run is negative while it waits its turn.
    // 378: module sockets (docs/sandbox/design/module-sockets.md): new parts (Constructs/Parts/Modules: plates, plugs and stands) move the part ids;
    //   SocketKind.Module at the end; CfgKey ModKind, ModStyle, ModDepth, ModAbove, ModKeyed, ModPrimary at the end of the settings.
    // 379: module sockets phases 2 on: a socket's cutting ring (a hidden ModCut setting on the plate), and what later phases of the branch add.
    // 380: the Half Shell (docs/sandbox/design/half-shell.md): a new shell part file moves part ids; Shells.json gains frame 2 (Half, scale 0.5).
    // 381: module sockets phase 4 on: the Module Fitter S part (Constructs/Parts/Modules/Fitters) moves the part ids; CfgKey ModWeld at the end
    //   of the settings (a fitter's weld or seam cut on a plate); data, ammo and chute ports on plates and plugs.
    // 382: the Construction Shell (docs/sandbox/design/construction-shell.md): a new shell part file moves part ids; Shells.json gains frame 3 (Construction, scale 2.8).
    // 383: module sockets phase 6: plates gain a centre back socket "bc" and even-sided plugs a
    //   centre top "tc" (appended); the rust bucket's drives, engine block and sensor stand on module sockets, its roof's sensor socket moved.
    // 384: the capital ship (Karl, 2026-11-20): cut plates go to 64 x 32 m with openings to 32 m (HullLoft.CutPlateMaxCm), so keys every peer
    //   refused before are made; the Large and Capital Laser Cutters and the ship's own parts (Constructs/Parts/Mainframe) move the part ids.
    // 385: capital battles (docs/sandbox/design/capital-battles.md): CFireKind.Bore (a round's way through constructs, every PC marks the holes) and CFireKind.Scrap (a small part shot off a
    //   capital-sized body is drawn only, no wreck body);
    //   a gun's "pierce" budget (the Zero Day Railgun's file changes).
    // 386: the store pool's handles run to 4096, not 1024 (ConstructWorld.MaxStores: two Mainframes in one world, the capital duel start).
    // 387: the Mainframe capital ship and its parts removed (Karl, 2026-11-20: capital ships on the back burner): the part ids move.
    // 388: the Zero Day Autocannon (a new part file moves the part ids); heavy rounds bore by their calibre (ConstructBores.Implied; no message
    //   changes: the host decides, and more guns send the Bore events every PC already marks).
    // 389: barter and tabs, no credits (Karl, 2026-11-20; Game/GameTabs.cs): Msg.Credits became Msg.Tabs (u8 unlimited, u8 n, each u8 power, u64);
    //   station markets list parts after their goods (Msg.Stations' stock runs over both); FactionOp.StationSellPart (u16 ship, u8 good) at its end.
    // 390: in-wall bays on the module socket standard (Sean, 2026-11-21): CfgKey ModHide at the end (a Module Socket's Hide connector);
    //   new part files (Wall Bay Socket, three depths) shift part ids.
    // 391: the Extruder on the block system (Sean, 2026-11-21): one Extruder Core, Die Blocks and one Run-out Table replace the four
    //   Extruders, the Die Frames, the Die Extensions and the classed tables (part files go and come, ids move); the die is read from the blocks on each peer.
    // 392: round module sockets (Sean, 2026-11-21): new part files (Modules/Round: Round Module Socket, Plug and Stand 1-3 m) shift part ids.
    // 393: the see-through Opening socket style (Sean, 2026-11-21): ModStyle Through at the end of the Style choice; plugs gain rim sockets.
    // 394: the Mast Block (Sean, 2026-11-21): a new part file (Machines/MastBlock, the block machines' shared 2 m cube) shifts part ids.
    // 395: the Bake Oven on the block system (Sean, 2026-11-21): new part files (BakeOven: Bake Oven, Oven Bed Block) shift part ids.
    // 396: the Out Table (Sean, 2026-11-21): a new part file (Production/OutTable, the bed machines' far end) shifts part ids.
    // 397: the Panel Former on the block system (Sean, 2026-11-21): a new part file (PanelFormer/BedBlock) and the Medium Panel Former gone shift part ids.
    // 398: dressed hull sections (Sean, 2026-11-21): "Hull Section (...)" keys travel as run-time parts (HullLoft.Section.cs).
    // 399: the Laser Cutter on the block system (Sean, 2026-11-21): one Laser Cutter Core and Laser Bed Blocks replace the Medium, Large
    //   and Capital Laser Cutters (part files go and come, ids move); the bed, the heads and the bin are read from the blocks on each peer.
    // 400: the Press on the block system as a clamshell (Sean, 2026-11-21): the Medium, Large and Capital Press go (part ids shift), the
    //      Press Core's sockets change and the Press Block comes; PressStall gains SwingBlocked (it rides the press's store bytes).
    // 401: CActKind.ModControl (a module socket's eject button, lock slider and the physics gun's pull on a fitted module), CfgKey.ModLock, and a plate's Attach, Eject and Lock in, Attached and Locked out (module sockets, Sean 2026-11-21)
    // 402: the Building Station on the block system (Sean, 2026-11-21): a Core, Bay Blocks and masts replace its bay settings (a new part
    //   file shifts ids); a station's record carries its fitting arms (each arm's carry: its part, its target and its length).
    // 403: the clamshell Press (400 above) landed after 401 and 402, so the number moves on past them.
    // 407: Press part 2 (Sean, 2026-11-21): dies lose their size classes and one Die Lathe cuts them all (the Medium, Large and Capital dies,
    //      lathes and the Medium Die Rack go: part ids shift). 404 to 406 are kept for the Hall Crane, the Grow Former and the Laser Cutter's follow-up.
    // 408: cut plates fit the largest Laser Cutter bed (Sean, 2026-11-21): a plate key over 32 m, or over 16 m both ways, is refused (HullLoft.StockRefusal), so peers must agree.
    // 409: the Dibber Lander's 23 parts (Constructs/Parts/Dibber, Karl 2026-11-21): a new part folder shifts the ids after it.
    // 410: the Hall Crane (Sean, 2026-11-21): Crane Rail Block and Crane Core part files come (ids move); a hall crane's span, lift
    //   and drop are worked out from its rails on each peer.
    // 411: the Grow Former (Sean, 2026-11-21): one Grow Former Core and its Former Block replace the twelve Wheel, Fan and Airframe Formers
    //   (part files go and come, ids move); CfgKey GrowMakes at the end.
    // 412: Pad Tiles (Sean, 2026-11-21, drawing 23): Pad Tile and Rack Side part files come (ids move); tiles welded into a pad share
    //   their owner tile's store, worked out from the parts on each peer.
    // 413: Roller Tiles (Sean, 2026-11-21, drawing 23): Roller Tile and Turntable Tile part files come (ids move); a run's conveyor is
    //   an ordinary link the server lays from its tiles.
    // 414: the Grapnel Salvage Tug (Karl, 2026-11-21): its 61 part files come in a new folder, Constructs/Parts/Grapnel (ids move).
    // 415: the story engine removed (Karl, 2026-11-21): Msg.Jobs, TalkChoices, Fragments, StoryPaths, TalkInvite, StandIn and TalkTopics are Removed slots, CActKind.Talk unread, the Ministry uniforms gone (uniform indices shift), the Data Centre Terminal part gone (part ids shift).
    // 416: the Docket tug's 56 parts (Constructs/Parts/Docket, Karl 2026-11-21): a new part folder shifts the ids after it.
    // 417: the block machines' tier pieces (Sean, 2026-11-21, drawing 21): Power Coupling, Coolant Loop, Servo Rack and Plasma Conditioner part files come in Constructs/Parts/TierPieces (ids move), SocketKind.Tier; a Grow Former's bin goes with its bed and tier (read from the construct on each peer).
    // 418: shutting a craft down from its pilot's seat (Karl, 2026-11-21): CActKind.Reactor and CActKind.Thrusters (u16 body) at its end;
    //   CfgKey Shutdown in the unused Blade4's slot (the enum is full), a new setting on every power plant and thruster (ConstructShutdown.cs).
    // 419: the kill frenzy removed (Karl, 2026-11-21): snapshot slow entries lose the frenzy level and class (Snapshot.SlowBytes 20 -> 18),
    //   and the lobby state's frenzy-buffs flag (16) is no longer sent.
    // 420: the Extruder's Sheet profile (gap 3, 2026-11-21): a solid section 1 to 10 cm thick is now a valid key (Extrusion.MinSheetCm),
    //   so an older peer would refuse it; the Extruder's and Line Console's Profile gain a last option, Sheet.
    // 421: a Building Station's own pick pads (Sean 2026-11-21, the Zero Day works): each carrying arm in CBodyKind.Station's arms says
    //   whether it takes its part off a pick pad (u8) and, when it does, where the hook takes it (CmVec, the bay's frame).
    // 422: the Bake Oven's bake (Sean, 2026-11-21): CBodyKind.Baked carries a baked part's design (u32 bytes, its text) before any body that names
    //   it; "Baked (#hash)" keys travel as named run-time parts (BakedParts.cs); OvenStall gains CantBake, NotBaked and Failed at its end.
    // 423: the Panel Former takes one blank a panel (Sean, 2026-11-21): no stock bin, hopper or chute in; its bin is offcut with an Offcut
    //   chute port (a new port on the Core); its "Too wide: make strips" setting slot is gone (settings ride CBody by slot).
    // 424: an Extruder's run-out feeds a roller run (2026-11-21): new sockets appended on the Run-out Table ("roller"), Roller Tile
    //   ("-z table"), Panel Former and Laser Cutter Cores ("-z"); links carry socket indices past an old build's lists.
    // 425: hull dress (Sean, 2026-11-21, option B): run-time part kinds Hull Dress (...) and plain skins (Hull Section style -),
    //   the Building Station's Dress job ("Dress skins") and its settings dressStyle/dressSalt/dressExtras in the unused BayWidth/Depth/Height slots.
    // 426: the physics gun's pull on a fitted module is in each hand of the mode-state tail (Sean, 2026-11-21): u16 ship, then
    //   u16 plate, u16 module body, CmVec beam point and u8 shake, so everyone sees its beam and the module shake (ModulePullLook.cs).
    // 427: welded groups on pads (Sean, 2026-11-21): "Packed (#hash)" keys travel as named run-time parts, their designs as baked ones'
    //   do (CBodyKind.Baked); an older peer would make a Frame Beam of one (PackedGroups.cs).
    // 428: plain hull skins on the Panel Former (Sean, 2026-11-21): a plain skin (Hull Section style -) weighs its 4 cm steel plate, worked out
    //      from the key on each peer (no new bytes; mass differs), and its key is a Panel Former's order.
    // 429: the Assembler's Tool Bay (Assembler PR 3, Sean 2026-11-21): new parts Thruster Jig Block, Sewing Table Block and Block Rack
    //      (part ids shift) and three Assembling rows at the end of the table.
    // 430: more Assembler parts to the press (Sean 2026-11-22): 160 Assembling rows removed (recipe indices shift) and 55 die patterns
    //      and their presets added to Pressing.json, so a peer's recipe numbers and pressed keys differ from 429's.
    // 431: leg pod parts to the press (Sean 2026-11-22): 28 Assembling rows removed, 7 die patterns and their presets added.
    // 432: the Small bridge crane (Sean 2026-11-22): new parts Crane Rail Small 1 m and Small Crane Bridge (part ids shift) and their
    //      two Assembling rows at the end of the table; Crane Rail Blocks are "craneRail": "hall".
    // 433: lined holes (Sean 2026-11-22): a holed part's key may give a hole three more numbers, its lining (a socket well's walls), which
    //      432 refuses; a socket's well cut again replaces its old hole.
    // 434: supply lines on the station card (economy step 10): Msg.Stations gives each station its supply lines and the consignments
    //      bound for it as text lines after its moorings.
    // 435: hand-offs toward a building station (Sean 2026-11-22): a lifter's carry may end at a run's start (LiftPointKind.RunStart, a
    //      new byte in the lift word's put kind), which 434 can't read.
    // 436: an Assembler's order for a run-time Ordnance Rack or ordnance design goes by its key as a named order (AssembledParts), which
    //      435 refuses as a bad panel order; and 5 die patterns and 18 presets for the ship works in Pressing.json.
    // 437: the modular cockpit (cockpits.md): cell-class module sockets (Console Bays and Plugs, ModCells), the panel instruments and
    //      CfgKey 138 (the unused Blade5) as SeatFn, a cockpit switch's Function; new part files move part ids.
    // 438: Deck Hatches (Karl 2026-11-22: ladders between decks in shafts at the hull under flush hatches): four new event door parts
    //      move the part ids, and the ships' decks, ladders and blueprints changed with them.
    // 439: stations come and go (economy step 11b): Msg.Stations starts with the stations made in play (name, power, planet, state, kind,
    //      steps, goods) and every listed station's power and state, which 438 reads as markets.
    // 440: cockpit command stations (cockpits.md "Command stations"): every seat has a Station setting (its Setting, 0-5), crew jobs and
    //      station kinds for them (the roster's job byte), and the "Crew hold fire" Function.
    // 441: the Zero Day's Limpet shaft under a flush Deck Hatch 1.1 m with its own ladder (Karl 2026-11-22): new part files move
    //      part ids; a ladder climbs on through two open docking hatches into the docked craft's ladder (ConstructRide.Chained).
    // 442: stations come and go, part 2: Msg.Stations' station entries carry an owner (a player faction), storage and berth growth;
    //      FactionOp.StationPurchase (u16 ship) at its end.
    // 443: Roller Tile runs feed a Panel Former's or Laser Cutter's bed: their Cores gain an implicit conveyor "Bed in" (its point the bed's
    //      middle), and a Core beside its bed's corner may have its Out Tables on the bed's far end the other way (MachineBlocks.FindOut).
    // 444: ship gravity (ShipGravity.cs, a world option): the Welcome and the lobby state end with its byte, and the owner's ride state
    //      carries the felt pull (a flag byte, then a vector when on) after RideVel.
    // 445: a terminal's (a Building Station's) open orders go to 96 (ConstructCrafting.MaxOrders, was 32): a client reads up to that many.
    // 446: a lifter's lift record ends with Hand0 (3 x cm) and Fetch (u16 ticks): a loaded carry starts with the empty hand's way to
    //      the piece, so a crane travels between jobs instead of jumping (Sean 2026-11-23).
    // 447: an Assembler's blocked reason gains BedFull (its bed holds what it made, waiting to be lifted off): a client's look line reads it.
    // 448: the Press Bed Block (Sean 2026-11-23: parts roll into the big press bay and out): a new part file moves part ids, and a
    //      Press Core gains implicit conveyor ports "Bed in" and "Bed out" after its others.
    // 449: the owner's snapshot carries the pull they feel (own flag 16, a world-axes vector): the felt-g readout (UiVitalsPanel.cs);
    //      the input packet ends with a u8 of magnet-boots bits, one per command (InputCmd.MagBoots, GameSandboxMagBoots.cs).
    // 450: the Heavy, Shipyard and Long Loader Arms (Sean 2026-11-24: big arms that carry the yard's pieces into its bay): three new part
    //      files move part ids.
    // 451: the arm kit (Sean 2026-11-24, modular loader arms): LiftWhy gains Folding and ArmChain on the lift word, and new part files
    //      (Arm Core, Arm Pedestal, the arm pieces' like parts, the Arm Die) move part ids.
    // 452: the Smelter is a block machine (Core, Hearth Block, Casting Bed; Smelter T2-T5 gone): new part files move part ids, and a
    //      Core's rate, bins and chute load come from its squares, which each peer works out from the parts (MachineBlocks.Squares).
    // 453: the Foundry is a block machine (Core, Crucible Block, Mould Line; Foundry T2-T5 gone): new part files move part ids, and a
    //      Foundry Core's rate, bins and chute load come from its squares as the Smelter's do.
    // 454: the arm kit's heads (Sean 2026-11-24, part 2): the Spreader, Vacuum Head, Magnet Head, Fork, Fitter Head and Head Stand part files
    // move part ids, and an Arm Core's Head setting (CfgKey.ArmHead, the retired Stations key's byte) rides in its CBody.
    // 455: the arm kit's Knuckle and Rail Carriage (Sean 2026-11-24, part 3): the Arm Knuckle and Rail Carriage part files move part ids.
    // 456: engine trains (Sean 2026-11-24): the Drive Nozzle, Reaction Chamber and Fuel Injector XS part files (phase 1) move part ids, and
    //      their Press patterns take any blank size (phase 2), so a sized piece's key now names a part an older build refuses.
    // 457: the Sawmill is a block machine (Core, Saw Block, Plank Stacker; Sawmill T2-T5 gone): new part files move part ids, and a
    //      Sawmill Core's rate, bins and chute load come from its squares as the Smelter's and the Foundry's do.
    // 458: engine trains phase 3: the Train Spacer, Fuel Buffer and Cooling Jacket XS part files move part ids.
    // 459: engine trains phase 4: the Igniter and Sensor Ring XS part files move part ids.
    // 460: engine trains phase 5: the Throttle Valve and Mixture Controller XS part files move part ids.
    // 461: the Scrap Breaker (Breaker Core, Shredder Block) beside the Recycler: new part files move part ids, a Breaker's bin, chute load
    //      and job time come from its squares, and a store's second flags byte's 128 carries a Breaker's wreck under way (its def and cell).
    // 462: engine trains phase 6: the Reheat Ring and Fuel Filter XS part files move part ids.
    // 463: engine trains phase 7: the Gimbal Ring and Armour Collar XS part files move part ids.
    // 464: CBodyKind.Thrust carries each swung bell's gimbal angles after the levels (u16 count, then u16 index, s8 x, s8 y at 0.4 degree a step),
    //      so a client draws a bell swinging on its gimbal (ConstructThrust.WriteShown).
    // 465: engine trains: the Fuel Selector XS part file moves part ids.
    // 466: engine trains: the Bore Adapter XS part file moves part ids (and train pieces carry a bore).
    // 467: engine trains: the Turbopump Drive XS part file moves part ids (and a big train-fed pressed bell needs a fuel pump).
    // 468: the rover Building Station: a station's arms are rovers on the wire (dock count, rest poses, driving plans), the Dock Expansion part files move part ids.
    // 469: the Heavy Power Terminal part file moves part ids.
    // 470: Works II press lines: a block Assembler's bed has Bed in / Bed out ports (pieces roll through it and a low press bed), the Servo Motor is pressed (its Assembler row is gone, so recipe indexes move).
    // 471: ship designs as bodies (DesignParts.cs, Karl 2026-11-26): CBodyKind.ShipDesign carries a design's JSON (u32 bytes, its text) before
    //      any body that names its elements ("Design (#hash) element" keys travel as named run-time parts); CActKind.SpawnDesign (u32 bytes, the
    //      design's text) asks for one from the Creative parts menu, inside SpawnPrepare.
    // 472: the Ship Docking Station (GameSandboxDock.cs): its part file moves part ids, and CActKind.DockDesign (u16 station, u16 part,
    //      u16 ship, u32 bytes, the edited design's text) rebuilds the docked ship as the edited design.
    // 473: the Station Console (Constructs/Parts/Controls/StationConsole.json, a new part file: part ids after it shift; CLogic.StationConsole
    //      at the end of CLogic), a Building Station's screen at a desk by a watch link (ConstructStationConsole.cs).
    // 474: ship designs fly (DesignParts.cs, step 3): a design makes more elements than before (each RCS quad's four nozzles, its seats,
    //      its flight computer), so a design key names elements an older peer can't make; no message changed.
    // 475: walkable ship designs (DesignParts.*.cs split per kind): a design makes new and changed elements (hull boxes, doors,
    //      ladders, turned seats, segments and joints, wires), so a design key names elements an older peer builds differently; no message changed.
    // 476: walkable ship designs, doors, risers and systems (DesignParts.Doors/Systems.cs, DesignRisers.cs): a design makes door elements
    //      (airlock hatches, docking and cargo hatches, room doors, a floor cover), ladders and lift piston chains, guns with hidden ammo boxes
    //      and fire directors, lamps, hitches, clamps and relays on long wires, so a design key names elements an older peer can't make; no message changed.
    // 477: design wire relays have no collider, design ladders don't collide with people and an open boarding-hatch well gets a floor
    //      cover (DesignParts*.cs), so a design key builds different elements on an older peer; no message changed.
    // 478: a station rover's trip names the pick pad it carries its piece off (ConstructStationRoverJob.WriteArms), so a client's pad
    //      hides that piece while it is carried.
    // 479: design turrets on turntable and hinge joints, hangar bays as Hangar Bay parts with door, lift and ramp joints, landing legs as gear
    //      with a drop ladder at the boarding hatch, walled passages, lift passages and connector shafts, and hidden room lamp elements
    //      (DesignParts*.cs), so a design key builds different elements on an older peer; no message changed.
    // 480: CfgKey LineSplit in the retired RackSize's slot (the enum is full), a Building Station's "Line split" setting (a new config slot): how its extrusion orders are shared
    //      over its lines (ConstructCrafting.SplitAsk).
    // 481: design interior pieces (DesignFurnishings.cs: reactors, tanks, bunks, consoles and the rest) stand on room floors as piece
    //      elements, so a design holding one builds different elements on an older peer; no message changed.
    // 482: wraparound windows on design bodies (DesignWrapWindows.cs, DesignParts.WrapWindows.cs) are elements of their own, so a design
    //      holding one builds different elements on an older peer; no message changed.
    // 483: a design's lift platform collides as its deck alone and may stow flush with its room's floor (a longer piston, plated deck), so
    //      a design holding one builds different elements on an older peer; no message changed.
    // 484: a room out to the hull splits its floor and ceiling strips at a hole's edges (the floor beside a lift platform's well), so a design
    //      holding one builds different colliders on an older peer; no message changed.
    // 485: a Pad Tile pad's columns lie side by side as well as along it: each column on the wire carries its place across and its width
    //      (ConstructRackPack.Write).
    // 486: a station rover's trip holds up to 40 body keys (was 24), for drives round the parts already fitted (RoverPlan.MaxBase).
    // 487: a construct holds up to 1,000 links (Construct.MaxRoutes, was 254): a link's index is a u16 wherever it was a u8 (CBody's
    //      link count and each link's parent, the paint block's painted links, CBodyKind.Riders' link and junction, CActKind.Route's
    //      parent, CActKind.RouteEdit's link, CActKind.Loom's links, CActKind.Rider's conveyor); none is 65535 (CRoute.NoParent).
    // 488: retiring the Assembler, phase 4: the Decoupler's Assembler row went to a Button die pattern appended at the die's end (an
    //      Assembler's recipe choice, sent as a value, numbers its list anew past the Capital Rocket Engine; press pattern numbers keep),
    //      and cloth extrudes (a piece's material byte may be cloth).
    // 489: sub-kits (Assembler retirement): a work order or a crafting line may name a baked sub-assembly by its key ("Baked (#hash)",
    //      a Bake Oven's order; the named-order shape, its id this peer's own), and a split kit's bake reads its baked subparts as their designs.
    // 490: CActKind.ExtruderSection carries the piece's Cut every (u16 cm) and Order count (u16) after the mask, and a u8 that also queues
    //      one order of them (the Extruder picker's Length, Quantity and Queue).
    // 491: a Building Station rover's trip sends which body keys it drives on through (a curve through a corner: a U64 after its keys),
    //      and a trip keeps up to 64 body keys.
    // 492: retiring the Assembler, phase 5: the Server Rack, Robot Shell and MMU rows went to Housing die patterns appended at
    //      the die's end (an Assembler's recipe choice, sent as a value, numbers its list anew past each; press pattern numbers keep).
    // 493: the Bake Oven XL is a new part file, which moves part ids; kits that fit only the XL oven are split (their sub-kit
    //      keys go on the wire since 489).
    // 494: retiring the Assembler, phase 6: the Gantry Carriage, Overdrive Unit, Feed Buffer and the Tool Bay's blocks are retired
    //      stand-ins (no machine block, no recipe: rows mark 7), an Assembler builds only what no press or oven makes, and three new
    //      start blueprints move the blueprint indices a spawn sends.
    // 495: the old generated ships (Rust Bucket, Magpie, Roamer, Dray, Packet, Haywain, Satchel, Dibber, Grapnel, Docket, Cloche) and
    //      their parts removed (Karl, 2026-11-28: ships come from the Ship Designer): the part ids and blueprint indices move.
    // 496: the ship slicer's "Send pieces to works": CActKind.SlicePieces (u16 body, u16 part, u32 bytes, a sliced design's blueprint), and
    //      a Bake Oven's skin bake order ("Skin bake Hull Section (...)", its named order on the wire: BakeKits.Skins.cs).
    // 497: the ship slicer's decks: a Bake Oven's skin bake order may name a Laser Cutter's cut plate ("Skin bake Cut Plate (...)"), and a
    //      sliced blueprint's deck pieces are baked parts whose designs it carries ("bakedDesigns"; an oven takes them as sub-kits).
    // 498: room light switches on design bodies (DesignParts.Switches.cs: a switch, buttons and their relays per lit room), so a design
    //      with lit rooms builds different elements on an older peer; no message changed.
    // 499: a hand drop's spot goes in the rider's frame (CActKind.HandDrop: body, segment, point): a world point sent from the drawn or
    //      sampled eye dropped the piece aft on a ship in orbit.
    // 500: the free placements go in the rider's frame as the hand drop does (Game.WriteRiderPose: body, segment, point): PlaceNew's
    //      point and normal, SpawnPlace's point and a free paste's pose (BuildAidOp.Select). The host's input sees the tick's poses.
    // 501: designs build differently (Lift drive and Retro drive pieces, RCS nozzles at 0.15 MN, nozzles RCS by name in the flight mix):
    //      an older peer would fly the same design another way.
    // 502: reentry heat wears a design's cladding (ConstructHeat.cs): CBodyKind.Clad, u8 n and each u16 body and six bytes (its sides'
    //      wear), sent as it changes and after a joiner's Full.
    // 503: pressurised rooms (ShipRooms.cs): CBodyKind.Air (u16 body, u8 n, u16 each compartment's
    //      pressure in 1/40000 atm); design bodies get sliding leaves in every doorway the designer added and a door in each gangway and
    //      ladder socket, so a design builds different elements on an older peer; CfgKey.AirGas takes the retired FormerStrips slot.
    // 504: crew hiring (docs/sandbox/crew.md): Msg.CrewHall (in RemovedBreakout's slot), CrewOrder.Hall and Sign, a roster's berths and
    //      each member's seed, skill, experience, morale, loyalty and days unfed and dry; the crew console design piece.
    // 505: far haulers finished (docs/sandbox/constructs/station.md "Hauler records"): Msg.HaulTraffic (in RemovedStandIn's slot), the
    //      haulers on a leg as records for the command view.
    // 506: storage pieces in the Ship Designer (DesignParts.Storage.cs): a design's Shelf Bays, Smart Terminal and storage bin are storage
    //      parts with stores, and its terminals are chuted to its stores, which an older peer builds as plain structure.
    // 507: Ship Designer windows are pieces (DesignWindowPieces.cs): the Window piece is the Hull window with its own width, height and
    //      shape, and the room-wall hull windows and their elements are gone.
    // 508: machine service hatches (docs/sandbox/design/service-hatches.md): the Service Shell (a new shell part file moves part ids;
    //      Shells.json gains frame 4, Service, scale 0.1, with its "jump" and "climb" in the movers).
    // 509: missile batteries (weapon assemblies phase 4): three part files (Missile Box Shell, Missile Cell Door, Missile Cell Well) move part
    //      ids, Pressing.json gains their three patterns and presets, and a Reload Hoist gains its "Chute in" and "Chute out" ports.
    // 510: weapon looks (Neon's styling): two part files (Gun Trunnion S, M) move part ids, Pressing.json gains the gun trunnion
    //      pattern, and the Turret Ring, Floor and Trunk change their boxes.
    // 511: weapon looks step 3: two part files (Gunhouse S, M) move part ids, Pressing.json gains the gunhouse pattern, a Turret
    //      Floor gains its "house" socket and a Gun Trunnion its mantlet.
    // 512: the Planner Console (Constructs/Parts/Controls/PlannerConsole.json, a new part file: part ids after it shift; CLogic.PlannerConsole at
    //      the end of CLogic): the works planner's desk, its network by watch links (PlannerNet.cs); the Line Console gains a Role and the
    //      Bake Oven a Role setting (in the Mode and Operator keys: PlannerSettings.cs).
    // 513: the crew hiring bench (docs/sandbox/crew.md): CrewOrder.Bench on CActKind.Crew, followed by a u8 CrewBenchOp and an i32 value.
    // 514: the Ship Designer's Light switch piece (DesignSwitchPieces.cs): a design's room switches are laid on its walls as drawn and
    //      placed switch pieces replace the automatic ones, so a design body's switch elements differ from 513's.
    // 515: a design room's glass walls and canopy (DesignRoomGlass.cs, DesignRoomCanopy.cs, DesignParts.RoomGlass.cs) are an element of
    //      their own and the wraparound windows went (482), so a design holding either builds different elements on an older peer; no
    //      message changed.
    // 516: the Spider shell (frame 5) and its modules (13 to 18: leg bank, stinger, cutter laser, punch ram, battery, RC engine) in
    //      Constructs/Shells.json, so frame and module bytes in Msg.Shell, MoveState.Frame and a shell's kit mean more; its parts and pods
    //      move part ids. A spider's power rides its right-leg kit byte (no 7th slot); Msg.ShellPod carries the shell's kit, a byte a slot,
    //      after the seconds already run.
    // 517: the lap (fuel and power on designs, DesignParts.Power.cs): a design's fuel tanks, reactors and battery banks are working parts and
    //      its drives burn fuel, so its elements differ from 516's; FactionOp.StationRefuel (u16 ship) and StationBuyShip (u16 ship, u8 offer: a station's shipyard, GameShipyard.cs) at the end of FactionOp.
    // 518: FactionOp.StationBuy carries a u32 amount after its good (the station card's amount picker; 0: as much as fits).
    // 519: the shell service network's pieces and cables (phase B2, ShipNetworkState.cs, DesignService.cs): CBodyKind.Network (u16 body,
    //      u8 n, a cut-bits byte an edge of the design's network); a design body gains its "service" element (the network's runs and
    //      cables) and the Service furnishings, so its elements differ from 518's (516 to 518 are main's).
    // 520: CActKind.PlanBlueprint (u16 body, u16 part, u8 own, str name, [u32 bytes, JSON]): a Planner Console builds any blueprint; a sliced
    //      design's skin pieces are dressed baked parts (their designs in "bakedDesigns", an oven takes them as sub-kits).
    // 521: hull cabinets (B3, DesignCabinets.cs, DesignParts.Cabinets.cs): a design's columns and tiers are elements of their own, a tier
    //      swapped with F is a variant key ("cab{id}.{t}~FILL"), and the 17 Cabinet fill parts move the part ids after them; no message changed.
    // 522: the Spider walks any surface (ConstructRideCling.cs): the owner's snapshot carries MoveState.Cling (its grip state) after the
    //      ride's felt pull, and a clinging rider's RideFelt is always sent (the deck's 1 g along the construct's down, as a vector).
    // 523: CActKind.PlanBlueprint ends with u16 how many to build (the station's repeat + 1); a Weapon Designer Console sends its design's
    //      blueprint through it (UiWeaponDesigner.cs), and the Weapon Designer Console part moves the part ids after it.
    // 524: the Planner Console's Keep big lines setting (a new config slot in CfgKey.Threshold, last in its part file).
    // 525: the Spider's cutter (GameSpiderCutter.cs, ShellCutter.cs): CActKind.SpiderCut (u8 op), CBodyKind.SpiderCuts (a body's cut records),
    //      and a crawl through a cut hole rides a ladder climb's state (ConstructRideLadder.LadderCrawl; its part ConstructRide.CrawlPart).
    // 526: a design's fittings on a room's floor (seats, consoles, bunks) keep their whole collider (DesignParts.Hull.cs ClipHulls), so an older peer
    //      builds their parts differently; no message changed.
    // 527: a Spider's stinger holes a space suit: Player.Eva's Leak bit in the roster (GameSpiderSting.cs).
    // 528: round holes (HullHoles.Hole.Round, an "r" before a hole's entry in a holed or cut part's key): a round socket's well or opening is
    //      cut round, and a module socket cuts a ship design's skin too (ModuleCut); an older peer can't read the new keys. No message changed.
    // 529: a design's autonomous Service Shells (B4 part 2, NetShells.cs): CBodyKind.NetShells, CActKind.NetworkRounds (u16 body, u8 on).
    // 530: a design's module sockets (PR 961, 984: DesignParts.Turrets.cs) build different elements on an older peer: the socket's plate, its hidden
    //      ammo store ("<socket>.ammo", or welded in a Shell magazine) and the director's wire to the plate (the systems pass's relays renumber).
    // 531: a player drives a Service Shell (B4 part 3, GameNetworkDrive.cs): CActKind.NetworkLink and NetworkDrive; CBodyKind.NetShells has a driver byte a shell.
    // 532: fixed mounts (FixedMountParts.cs): the Casemate Cradle and Yoke S/M move the part ids after them, and the Pressing table gains their
    //      patterns; no message changed.
    // 533: ship logistics' rail totes (B5 step 1, RailTotes.cs, GameRailTotes.cs): CBodyKind.Totes (a design's totes and its guns' feed).
    // 534: missiles baked from sized segments (BakeKits.OrdnanceKit): the Shell and Bell dies' ordnance section patterns press any size (no longer
    //      presetsOnly), so both ends must make the same pressed parts and kits; no message changed.
    // 535: sized turret pieces (weapon assemblies sheet 11): the Pressing table's Turret Ring, Turret Trunk and Autoloader patterns press any
    //      size (likeBy nearest, curves), and a pressed joint's Speed and Torque settings scale with it (ConstructConfig.Rescaled); no message changed.
    // 536: pad roles and idle rovers tidying storage pads (ConstructStationTidy.cs): a pad's Pad role setting (a part setting more on every
    //      Lay-down Pad and Pad Tile), and a rover's tidy trip names its pad and kind with no step (WriteArms).
    // 537: fine and giant gun bores (Sean, 2026-12-01: 1 mm to 1.2 m): a receiver or barrel key may end "... 3mm bore)" (Pressed.FineBoreOf), a
    //      design's kit may say "boreMm", and a fine-bore gun's round is several shots (CGun.RoundShots), so both ends must read the same keys; no message changed.
    // 538: ground ops at scale (docs/sandbox/TERRAIN-DIGGING.md "Bench cuts", "Pit blocks"): DigKind.BenchCut (a level cut carrying its far end
    //      as a grade does) and DigKind.PitBlock (a block's folded columns: kind byte, key u32, blob length u32, blob) in Msg.TerrainDig.
    // 539: bulk belts (ore extraction kit, brief D): RouteType.Belt (a link type byte 7) writes its width (u16) after its health bytes, and
    //      CBodyKind.Belts (at the end) carries a body's belts' runs (BulkBelts.Write).
    // 540: trenchers (ore extraction kit, brief F): seven part files under Constructs/Parts/Trencher (every part id after them moves) and
    //      seven Press patterns appended to the Drive, Beam, Shaft, Plate and Bracket dies (pressed trencher keys); no message changed.
    // 541: the drill kit (ore extraction kit, brief E; 2026-12-01): its part files came in and the Drill Modules' and the Drill Dock's six
    //      went, so parts have new ids, and their Assembler rows went (rows mark 8); no message changed.
    // 542: the Trencher Pick went (the drill kit's Cutter Pick, pressed on the Bit die, is the chain's loose pick), so part ids after it move
    //      and the Bracket die's last pattern went; no message changed.
    // 543: the bucket wheel's and bucket ladder's nine part files came in (ore extraction kit, brief H), so part ids after them move and
    //      the Plate, Drive and Beam dies gained patterns at their ends; no message changed.
    // 544: ship logistics' tubes (B5 step 2, ShipTubes.cs, GameShipTubes.cs): CBodyKind.Tubes (a design's tube carriers and its machines' spares).
    // 545: Ship Designer engines (thrusters and their add-ons): a design with an engine piece builds its Hull Mount, nozzle and train as real
    //      parts, and design tanks feed thrusters and injectors with no pipe, so an older peer builds different elements; no message changed.
    // 546: the character's flashlight (Karl, 2026-12-02): CActKind.Flashlight (u8 on) at its end; a snapshot's fast entry ends its blood word with a u8 of lamp bits (Snapshot.FastBytes 28 -> 29).
    // 547: zombie types past 16 (the Tangle's biome types, 2026-12-02): Msg.ZEnts carries a typed zombie's type in a byte of its own (bit 4 of the limbs byte says it follows), ZombieTypeDef.MaxTypes 16 -> 64.
    // 548: the crowd on round worlds (HordeCrowd.Window.cs): Msg.ZCrowd's keyframe ends with a u8 windowed and, when 1, the window's origin (3 x f32).
    // 549: the crowd's zombie types (HordeCrowd.Kinds.cs): every Msg.ZCrowd carries, before its entries, the types the crowd holds (u8 n; per slot a u8 type and a u8 share).
    // 550: stability control (Karl, 2026-12-02): CActKind.Stability (u16 body) in RemovedTalk's slot (the enum is full), the seat's key for a ship's Stabilise level; dampeners off no longer hold a ship's weight.
    // 551: Ship Designer doors as pieces (Karl, 2026-12-02): a placed door can be hinged or two sliding leaves (a second element, door{id}.1),
    //      so an older peer builds different elements; no message changed.
    // 552: the wilds' ambushes (ZombiesAmbush.cs): Msg.ZEnts' type state byte carries a zombie's lurk in bits 3-5, and a walker
    //      lying in wait sends its type and type state bytes too (the type-follows bit set with type 0).
    // 553: pit plans (brief B, Sean 2026-12-02; TERRAIN-DIGGING.md "Pit plans"): Msg.PitPlans in RemovedJobs' slot (Msg is full); CActKind.Sculpt
    //      takes kind bytes 0xF0-0xF3 for the survey (add: u8 shape, 3 x vec stakes, 4 x f32 depth, bench height, bench width, ramp width;
    //      remove and guard: u16 plan id) and the hand bench (vec at).
    // 554: the wilds' nests (GameSandboxNests.cs): five part files in Constructs/Parts/Nests came in, so part ids after them move; no message changed.
    // 555: dug ground as state by block (brief F, 2026-12-02): a joiner gets a pit block for every dug block, nearest first, in place of the
    //      op log, and a pit block's blob may be layout 2 (a column still as built in one byte), which an older peer refuses; no message changed.
    // 556: weight and mixed loads (terrain brief C, 2026-12-02; gathering-and-salvage.md "Weight and mixed loads"): loose bulk at 100 units a
    //      cubic metre with new kg a unit (both peers must read the same Recycling and Digging tables), a scoop's or cutter's bin sends its mix
    //      list (as a machine's did), and a new part file (Small Ballast Slab) moves the ids of the parts loaded after it.
    // 557: hard rock and blasting (terrain brief G, 2026-12-02; TERRAIN-DIGGING.md "Hard rock", "Blasting"): the Blast Charge's part file came in
    //      (Constructs/Parts/DrillKit), so part ids after it move; no message changed (rubble is an ordinary FillStone op).
    // 558: rock layers in dug walls and a material per span (terrain brief L, 2026-12-02; TERRAIN-DIGGING.md "Material per span"): a pit
    //      block's blob may be layout 3 (a column's fills as bands by kind), which an older peer refuses; no message changed.
    // 559: floodlights (Ship Designer brief C, 2026-12-02): the Floodlight, Medium and Large are spots with two more config slots (Aim up
    //      and Aim round: CfgKey.Pitch and TargetHeading), so a body's floodlight settings no longer line up with an older peer's.
    // 560: the bore cut (brief K1, 2026-12-02; TERRAIN-DIGGING.md "Bores"): DigKind.Bore, BoreFlat, BoreHeld and BoreHeldFlat after PitBlock, each
    //      carrying its far end as a grade does (Msg.TerrainDig, the world save's GNDS); CActKind.Sculpt takes a bore with its far end (Creative only).
    // 561: core logs (underground brief K6, 2026-12-02): Msg.CoreLogs takes RemovedTalkChoices' slot, the world's core holes and what each met.
    // 562: ship heat (Ship Designer brief D, 2026-12-02; ConstructShipHeat.cs): a design body's pose carries its heat loop's fill and share
    //      (bit 32 of the asleep byte), and the Hull Radiator part.
    // 563: modular reactor stacks (Ship Designer brief D, 2026-12-02; ConstructReactor.cs): 21 new part files (Constructs/Parts/ReactorKit) move
    //      the ids of the parts loaded after them, and a body with a stack carries the plants' block in its pose (bit PosePlant).
    // 564: reactor damage (brief D, 2026-12-02; ConstructReactor.cs "damage rule"): a body's plants' block carries a count of its reactor
    //      stacks and each one's state and timer, and the Scram Valve and Control Collar part files (S, M, L) move the ids after them.
    // 565: the Reactor Designer Console (Reactor Designer, 2026-12-03; ShipDockParts.cs): a new part file moves the part ids after it, and its
    //      console sends a stack's blueprint up as the Weapon Designer Console does (GameSandboxPlanBlueprint.cs).
    // 566: reactor steam pipes and layouts (brief D, 2026-12-03; ConstructReactor.Plants): 3 new part files (Coolant Pump S/M/L) move
    //      later part ids, and the kit's cores, turners, domes and exchangers gain ports and sockets.
    // 567: curved wheel cuts (terrain brief M, 2026-12-03; TERRAIN-DIGGING.md "Wheel cuts"): DigKind.WheelCut after BoreHeldFlat, a bucket
    //      wheel's slewed slice (its disc swept along its axle) carrying its far end as a bore does (Msg.TerrainDig, the world save's GNDS).
    // 568: the road header (underground brief K3, 2026-12-03; gathering-and-salvage.md "Road headers"): the Cutter Drum and Gathering Apron part
    //      files came in (Constructs/Parts/RoadHeader) and the Ring Chute gained an In port, so part ids after them move; the Pressing table gained
    //      the drum and apron patterns. No message changed.
    // 569: Ship Designer brief E (2026-12-03; SHIP-DESIGNER.md "Thrusters"): designs build their drives, RCS and landing legs as the game's
    //      parts (Drive Nozzles, Retro Pods, RCS Thrusters, Leg Pod kits settled open), so a design's built elements differ; the RCS Thruster
    //      part files gain the rcs flag and the Leg Pod kit's part files came in, so part ids after them move.
    // 570: the Hot Tap (brief D layout F, 2026-12-03): 3 new part files (Hot Tap S/M/L) move later part ids, and Drive Cores and the
    //      Reaction Chamber XS gain a "Steam in" port.
    // 571: the reactor run add-ons (brief D, 2026-12-03): 27 new part files (Governor, Surge Ring, Confinement Sleeve, Capacitor Tap,
    //      Start Cell, Heat Sink, Core Fuel Buffer, Core Armour, Reactor Sensor Ring, S/M/L) move later part ids, and a stack's state byte
    //      in the pose carries 0x80 while a cold start waits for charge.
    // 572: the reactor Shaft Take-off and Baffle (2026-12-03): 6 new part files (S/M/L) move later part ids.
    // 573: the crash start (brief A, 2026-12-05): Msg.Fate's byte carries a start's spare sidearm magazines in bits 2-5 (count + 1;
    //      0 endless) and the respawn spot moves to bits 0-1.
    // 574: turret pieces made to their gun (Turret Piece (pivot|house|floor|spacer ...)) go on the wire by name (HullLoft.Read: TurretPieces), Weapon Designer brief 1.
    // 575: part-built bodies (brief V, 2026-12-05; ConstructPlans.cs): a body's Full ends with its missing parts (u8 count, each a part id
    //      or a made part's key, cm pos, turn, segment); CActKind.SpawnDesign gains a trailing string, the part-built entry
    //      (Constructs/PartBuilt.json) to place it as ("" whole).
    // 576: sidearm rounds from bulk ammo (survival brief F, 2026-12-05): Msg.Reload (client -> server) may end with a u8, the bulk ammo
    //      units the reload took into a counted sidearm reserve (GameSandboxSidearmAmmo.cs).
    // 577: the locator (survival brief L, 2026-12-05): Msg.Locator takes the slot of RemovedFragments (Msg is full); the Depot Wall Map part moves later part ids.
    // 578: turret pieces reshaped (Weapon Designer style rework, 2026-12-05): a Low mount house, a Faceted house and a ball mantlet's
    //      pivot build other boxes from the same name, so a host and client must agree on the generator.
    // 579: generated receivers' kick and mass follow their round (Sean, 2026-12-05; ConstructWeaponParts.KickAndMass): the same part
    //      weighs and kicks differently, so a host and client must agree on the rule.
    // 580: a module socket's Blanking cover setting (Sean, 2026-12-06): a new last setting (CfgKey.Walls, borrowed:
    //      the enum is full) on module socket plates with a cover, so their settings count changes.
    // 581: hull cabinets removed (Karl, 2026-12-06): the 17 Cabinet fill parts went, moving the part ids after them; a design's
    //      cabinet columns and tiers are no longer elements.
    // 582: solid hull windows (Sean, 2026-12-06; DesignParts.Windows.cs): a design's hull window copy is two elements, its glass (its own id,
    //      slab hulls on its panes) and its frame (id.frame), and glazed panes cut a room's shell colliders, so a host and client must agree.
    // 583: the Dynamic engine (Ship Designer, 2026-12-06): pressed round module sockets, plugs and stands (Plate die patterns
    //      roundsocket/roundplug/roundstand, any size in 0.1 m steps) and a pressed drive nozzle's thrust by blank area,
    //      so a host and client must agree on Pressing.json.
    // 584: launcher pieces made to their missile (Launcher Piece (box|well|door ...)) go on the wire by name (HullLoft.Read: LauncherPieces),
    //      fixed mounts brief L1, 2026-12-06.
    // 585: fixed mounts made to their guns (Weapon Designer brief G1, 2026-12-06): new Turret Piece kinds (bed, ccradle, cyoke, spinal)
    //      a client makes from their names, so a host and client must agree on the generator.
    // 586: ship logistics removed (Karl, 2026-12-06): the service network, its Service Shells, rail totes and tubes went, with
    //      CBodyKind Network, NetShells, Totes and Tubes and CActKind NetworkRounds, NetworkLink and NetworkDrive (the kinds after them move).
    // 587: hull dents (damage look brief 2, 2026-12-06): CBodyKind.Dents, a design body's dents as a whole list, u16 body, u8 n and
    //      10 bytes each (HullDents.Pack), sent when they change and to a joiner after its Full.
    // 588: the fittings catalogue (Ship Designer, wall fittings phase 4, 2026-12-06): a design's wall pieces are catalogue functions with a
    //      "maker" and "variant" (Fittings.cs), so a design sent between builds reads its pieces differently; the Medicine cabinet piece went.
    public const ushort ProtocolVersion = 588;

    /// <summary>The server info's old one-byte version field holds this: "the version is in the 'V' extension" (protocol 243).</summary>
    public const byte VersionEscape = 255;

    private static readonly byte[] Magic = "COS1"u8.ToArray();

    public byte[] Encode()
    {
        var name = Encoding.ASCII.GetBytes(Name.Length > 32 ? Name[..32] : Name);
        var map = Encoding.UTF8.GetBytes(MapName.Length > 40 ? MapName[..40] : MapName);
        var b = new List<byte>(Magic);
        b.AddRange([VersionEscape, (byte)Mode, Players, MaxPlayers, Bots, (byte)Phase, (byte)Port, (byte)(Port >> 8), (byte)name.Length]);
        b.AddRange(name);
        b.Add((byte)map.Length);
        b.AddRange(map);
        b.Add((byte)Physics);
        var rotation = Encoding.ASCII.GetBytes(Rotation.Length > 24 ? Rotation[..24] : Rotation);
        var build = Encoding.ASCII.GetBytes(Build.Length > 23 ? Build[..23] : Build);
        b.Add((byte)rotation.Length); // always: the 'V' extension below always follows it (protocol 243)
        b.AddRange(rotation);
        // Optional tagged extensions after the rotation (discovery only, so no protocol bump: older builds stop
        // reading after the rotation). 'I': this hosting's random id, so the browser shows a game found on the LAN and
        // through a server list once. 'L': the server list this host is on (port, then the host name; an empty name
        // means "on this host's own address"), so players who find the game learn the list (ListLearner).
        if (InstanceId != 0)
            b.AddRange([(byte)'I', (byte)InstanceId, (byte)(InstanceId >> 8), (byte)(InstanceId >> 16), (byte)(InstanceId >> 24)]);
        if (ListPort != 0)
        {
            var host = Encoding.ASCII.GetBytes(ListHost.Length > 64 ? ListHost[..64] : ListHost);
            b.AddRange([(byte)'L', (byte)ListPort, (byte)(ListPort >> 8), (byte)host.Length]);
            b.AddRange(host);
        }
        // 'B': the host's release version (BuildInfo.cs), for "your build is older" in the browser.
        if (build.Length > 0)
        {
            b.Add((byte)'B');
            b.Add((byte)build.Length);
            b.AddRange(build);
        }
        // 'G': the host's gravity setting in percent (GameGravity.cs), when not 100.
        if (Gravity != 100)
            b.AddRange([(byte)'G', Gravity]);
        // 'V' (protocol 243; last, since older builds stop at an unknown tag and still read the tags before it): the
        // protocol version as a u16. The old byte above holds VersionEscape.
        b.AddRange([(byte)'V', (byte)Version, (byte)(Version >> 8)]);
        return b.ToArray();
    }

    /// <summary>Finds and decodes server info anywhere in a packet (RakNet puts a header and timestamp before it).</summary>
    public static ServerInfo? Find(ReadOnlySpan<byte> packet)
    {
        var at = packet.IndexOf(Magic);
        if (at < 0)
            return null;
        var d = packet[(at + Magic.Length)..];
        if (d.Length < 9 || d.Length < 9 + d[8])
            return null;
        var name = Encoding.ASCII.GetString(d.Slice(9, d[8]));
        var rest = d[(9 + d[8])..];
        var map = rest.Length >= 1 && rest.Length >= 1 + rest[0] ? Encoding.UTF8.GetString(rest.Slice(1, rest[0])) : "?";
        var physics = rest.Length >= 1 && rest.Length >= 2 + rest[0] && rest[1 + rest[0]] == (byte)PhysicsMode.Swept ? PhysicsMode.Swept : PhysicsMode.Classic;
        var rotation = "";
        var build = "";
        uint instance = 0;
        var listHost = "";
        ushort listPort = 0;
        byte gravity = 100;
        ushort version = d[0]; // a byte-version host (protocol 242 or older) sends its version here; newer ones send VersionEscape and 'V'
        if (rest.Length >= 1 && rest.Length >= 3 + rest[0])
        {
            var tail = rest[(2 + rest[0])..]; // after the map name and the physics byte
            if (tail.Length >= 1 + tail[0])
            {
                rotation = Encoding.ASCII.GetString(tail.Slice(1, tail[0]));
                var ext = tail[(1 + tail[0])..];
                while (ext.Length > 0)
                {
                    if (ext[0] == (byte)'I' && ext.Length >= 5)
                    {
                        instance = (uint)(ext[1] | (ext[2] << 8) | (ext[3] << 16) | (ext[4] << 24));
                        ext = ext[5..];
                    }
                    else if (ext[0] == (byte)'L' && ext.Length >= 4 && ext.Length >= 4 + ext[3])
                    {
                        listPort = (ushort)(ext[1] | (ext[2] << 8));
                        listHost = Encoding.ASCII.GetString(ext.Slice(4, ext[3]));
                        ext = ext[(4 + ext[3])..];
                    }
                    else if (ext[0] == (byte)'B' && ext.Length >= 2 && ext.Length >= 2 + ext[1])
                    {
                        build = BuildInfo.ParseRelease(Encoding.ASCII.GetString(ext.Slice(2, ext[1])))?.ToString() ?? "";
                        ext = ext[(2 + ext[1])..];
                    }
                    else if (ext[0] == (byte)'G' && ext.Length >= 2)
                    {
                        gravity = ext[1] is >= Game.MinGravityPercent and <= Game.MaxGravityPercent ? ext[1] : (byte)100;
                        ext = ext[2..];
                    }
                    else if (ext[0] == (byte)'V' && ext.Length >= 3)
                    {
                        version = (ushort)(ext[1] | (ext[2] << 8));
                        ext = ext[3..];
                    }
                    else
                        break; // an unknown (newer) or cut-off extension: stop here
                }
            }
        }
        // Anyone can answer a ping: names are capped printable ASCII before the browser shows them.
        return new ServerInfo(NetSafety.CleanText(name, 32), NetSafety.CleanText(map, 40), d[2], d[3], d[4], (MatchPhase)d[5], (ushort)(d[6] | (d[7] << 8)), version,
            (GameMode)d[1], physics, NetSafety.CleanText(rotation, 24), instance, Settings.CleanAddress(NetSafety.CleanText(listHost, 64)), listPort, build, gravity);
    }
}

/// <summary>How a listed game's build compares with ours (the server browser shows it and only lets compatible ones join).</summary>
public enum BuildCompat
{
    Same, // same protocol and the same (or an unknown) release
    OtherBuild, // same protocol, a different release: joinable
    ServerNewer, // newer protocol: update to join
    ServerOlder, // older protocol: the host must update
}

public static class BuildCompatText
{
    /// <summary>Compares a game's protocol and release (<see cref="ServerInfo.Build"/>, "" when unknown) with ours.</summary>
    public static BuildCompat Compare(ushort protocol, string build, ushort ourProtocol, Version? ourRelease)
    {
        var theirs = BuildInfo.ParseRelease(build);
        if (protocol != ourProtocol)
        {
            if (theirs != null && ourRelease != null && theirs != ourRelease)
                return theirs > ourRelease ? BuildCompat.ServerNewer : BuildCompat.ServerOlder;
            return protocol > ourProtocol ? BuildCompat.ServerNewer : BuildCompat.ServerOlder;
        }
        return theirs != null && ourRelease != null && theirs != ourRelease ? BuildCompat.OtherBuild : BuildCompat.Same;
    }

    /// <summary>The line under a game in the browser ("" for a game on our build).</summary>
    public static string Describe(BuildCompat c, string build) => c switch
    {
        BuildCompat.ServerNewer => $"Your build is older - update to join{(build.Length > 0 ? $" (host has v{build})" : "")}",
        BuildCompat.ServerOlder => $"The host's build is older{(build.Length > 0 ? $" (v{build})" : "")} - they must update before you can join",
        BuildCompat.OtherBuild => $"Host has v{build}, you have v{BuildInfo.Version} (compatible)",
        _ => "",
    };
}

/// <summary>Where the server browser heard about a game (a game can be found several ways; the row shows them all).</summary>
[Flags]
public enum ServerSource : byte
{
    None = 0,
    Lan = 1, // answered the LAN broadcast
    List = 2, // listed by a server list (master server)
    Steam = 4, // a Steam lobby (SteamLobbies.cs): joined over Steam sockets
}

/// <summary>
/// Finds games to join:
///   - on your network, by broadcasting an unconnected ping to the usual game ports;
///   - on the internet, by asking every server list (master server) in Settings, any shipped in masters.txt and any
///     running in this game, for their advertised games, then pinging each of them directly for live details and latency.
/// The same game found several ways (LAN and a list, or two lists) is shown once (<see cref="Merge"/>). Games from a
/// different build are shown greyed with their protocol version instead of being hidden.
/// </summary>
public sealed class ServerBrowser : IDisposable
{
    public sealed class Entry
    {
        public required string Address;
        public required ServerInfo Info;
        public int PingMs;
        public double LastSeen;
        public ServerSource Sources;

        public bool FromMaster => (Sources & ServerSource.List) != 0;
        public bool FromLan => (Sources & ServerSource.Lan) != 0;
        public bool FromSteam => (Sources & ServerSource.Steam) != 0;
        /// <summary>Only reachable over Steam (a lobby): joined through it, no ping to show.</summary>
        public bool SteamOnly => Sources == ServerSource.Steam;

        /// <summary>Same build (protocol version) as this game: only these can be joined.</summary>
        public bool VersionOk => Info.Version == ServerInfo.ProtocolVersion;

        public string Key => $"{Address}:{Info.Port}";
    }

    private readonly NetPeer _net = NetPeer.Discovery();
    private readonly Dictionary<string, Entry> _servers = new();
    private readonly Dictionary<string, Entry> _steam = new(); // Steam lobbies, by "steam:lobby:ID" (SteamLobbies.cs)
    private readonly Dictionary<string, double> _pingSent = new(); // "ip:port" or ":port" (LAN broadcast) -> time
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _nextRefresh;
    private readonly HashSet<string> _fromMaster = new();
    private readonly HashSet<string> _listsReplied = new();
    private int _listsAsked, _listedGames;
    private List<Entry> _merged = new();
    private bool _dirty;

    /// <summary>Every game found, one row per game (see <see cref="Merge"/>): joinable ones first, then by ping.</summary>
    public IReadOnlyList<Entry> Servers
    {
        get
        {
            if (_dirty)
            {
                _merged = Merge(_servers.Values.Concat(_steam.Values));
                _dirty = false;
            }
            return _merged;
        }
    }

    public string MasterStatus { get; private set; } = "";
    public bool Searching => Now - _lastRefresh < 1.5;
    private double _lastRefresh = -10;

    private double Now => _clock.Elapsed.TotalSeconds;

    public ServerBrowser()
    {
        CallOfSlop.Platform.Steam.SteamPlatform.Lobby.ListChanged += OnSteamLobbies;
    }

    /// <summary>Steam's public lobbies of this game arrived: one row each, joined through the lobby (no address, no ping).</summary>
    private void OnSteamLobbies()
    {
        _steam.Clear();
        foreach (var l in CallOfSlop.Platform.Steam.SteamPlatform.Lobby.Listed)
            _steam[l.Address] = new Entry { Address = l.Address, Info = l.Info, PingMs = 0, LastSeen = Now, Sources = ServerSource.Steam };
        _dirty = true;
    }

    /// <summary>
    /// One row per game: entries with the same hosting id (<see cref="ServerInfo.InstanceId"/>) are one game reached by
    /// different addresses (LAN and internet, loopback); the row keeps the lowest-ping address and every source.
    /// </summary>
    public static List<Entry> Merge(IEnumerable<Entry> entries)
    {
        var rows = new List<Entry>();
        foreach (var g in entries.GroupBy(e => e.Info.InstanceId != 0 ? $"#{e.Info.InstanceId:x8}" : e.Key))
        {
            var best = g.OrderBy(e => e.SteamOnly ? 1 : 0).ThenBy(e => e.PingMs).First(); // a direct address before the Steam lobby of the same game
            var sources = g.Aggregate(ServerSource.None, (a, e) => a | e.Sources);
            rows.Add(sources == best.Sources ? best : new Entry { Address = best.Address, Info = best.Info, PingMs = best.PingMs, LastSeen = best.LastSeen, Sources = sources });
        }
        return rows.OrderByDescending(e => e.VersionOk).ThenBy(e => e.PingMs).ToList();
    }

    /// <summary>Ask again now (also happens every few seconds on its own).</summary>
    public void Refresh(Settings s)
    {
        _lastRefresh = Now;
        _nextRefresh = Now + 6;
        CallOfSlop.Platform.Steam.SteamPlatform.Lobby.RequestList(); // Steam lobbies (nothing without Steam)
        // LAN: the game port people use plus a few next to it
        foreach (var port in new[] { s.Port, Program.DefaultPort, (ushort)(Program.DefaultPort + 1), (ushort)(Program.DefaultPort + 2) }.Distinct())
        {
            _pingSent[$":{port}"] = Now;
            _net.PingHost("255.255.255.255", port);
        }
        // Internet: every server list we know (names are looked up in the background, never on this thread)
        var lists = s.AllMasters;
        _listsAsked = lists.Count;
        _listsReplied.Clear();
        _listedGames = 0;
        foreach (var (host, port) in lists)
            if (HostNames.TryResolve(host) is { } ip)
                _net.Advertise(ip, port, MasterServerApp.ListQuery);
        MasterStatus = lists.Count == 0 ? "" : $"Asking {lists.Count} server list(s) for games...";
        // Re-ping everything we already know so pings and player counts stay fresh
        foreach (var e in _servers.Values.ToList())
            PingServer(e.Address, e.Info.Port);
        // Forget games that stopped answering
        foreach (var gone in _servers.Where(kv => Now - kv.Value.LastSeen > 15).Select(kv => kv.Key).ToList())
        {
            _servers.Remove(gone);
            _dirty = true;
        }
    }

    private void PingServer(string ip, ushort port)
    {
        if (_pingSent.Count > 512)
            _pingSent.Clear(); // a hostile list can't make this grow without bound
        _pingSent[$"{ip}:{port}"] = Now;
        _net.PingHost(ip, port);
    }

    public void Tick(Settings s)
    {
        if (Now >= _nextRefresh)
            Refresh(s);
        _net.PollRaw((from, data) =>
        {
            try
            {
                OnBrowserPacket(from, data);
            }
            catch (Exception ex)
            {
                NetSafety.Drop("a server-browser reply", data, ex); // a bad reply is dropped, the browser keeps going
            }
        });
    }

    private void OnBrowserPacket(SystemAddress from, ReadOnlySpan<byte> data)
    {
        var ip = from.ToString(false, '|');
        switch ((DefaultMessageIDTypes)data[0])
        {
            case DefaultMessageIDTypes.UnconnectedPong when ServerInfo.Find(data) is { } info:
            {
                var key = $"{ip}:{info.Port}";
                var lan = !_pingSent.ContainsKey(key) && _pingSent.ContainsKey($":{info.Port}");
                var sent = _pingSent.TryGetValue(key, out var t) ? t : _pingSent.GetValueOrDefault($":{info.Port}", _lastRefresh);
                var ping = (int)Math.Clamp((Now - sent) * 1000, 1, 9999);
                if (!_servers.TryGetValue(key, out var e))
                {
                    if (_servers.Count >= 256)
                        break;
                    _servers[key] = e = new Entry { Address = ip, Info = info };
                }
                e.Info = info;
                e.PingMs = ping;
                e.LastSeen = Now;
                e.Sources |= (lan ? ServerSource.Lan : ServerSource.None) | (_fromMaster.Contains(key) ? ServerSource.List : ServerSource.None);
                if (e.Sources == ServerSource.None)
                    e.Sources = NetAddr.IsLocal(ip) ? ServerSource.Lan : ServerSource.List;
                _dirty = true;
                break;
            }
            case DefaultMessageIDTypes.AdvertiseSystem when MasterServerApp.ParseList(data) is { } list:
            {
                if (_listsReplied.Add($"{ip}:{from.DebugPort}"))
                    _listedGames += list.Count;
                MasterStatus = _listedGames == 0
                    ? $"No games on your server list(s) right now ({_listsReplied.Count} of {_listsAsked} answered)."
                    : $"{_listedGames} game(s) on {_listsReplied.Count} of {_listsAsked} server list(s).";
                foreach (var (addr, port) in list.Take(64))
                {
                    if (_fromMaster.Count > 512)
                        _fromMaster.Clear();
                    _fromMaster.Add($"{addr}:{port}");
                    PingServer(addr, port);
                }
                break;
            }
        }
    }

    public void Dispose()
    {
        CallOfSlop.Platform.Steam.SteamPlatform.Lobby.ListChanged -= OnSteamLobbies;
        _net.Dispose();
    }
}

/// <summary>Address helpers for discovery: what kind of address an IPv4 string is.</summary>
public static class NetAddr
{
    public enum Kind
    {
        Public,
        Private, // 10/8, 172.16/12, 192.168/16, 169.254/16 and carrier-grade NAT 100.64/10
        Loopback,
        Invalid,
    }

    public static Kind KindOf(string? ip)
    {
        if (!System.Net.IPAddress.TryParse(ip, out var a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
            return Kind.Invalid;
        var b = a.GetAddressBytes();
        if (b[0] == 127)
            return Kind.Loopback;
        if (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254)
            || (b[0] == 100 && b[1] >= 64 && b[1] <= 127))
            return Kind.Private;
        return Kind.Public;
    }

    /// <summary>Loopback or a private (LAN) address.</summary>
    public static bool IsLocal(string? ip) => KindOf(ip) is Kind.Loopback or Kind.Private;
}

/// <summary>
/// Host names (server lists typed as names, e.g. "mylist.example.com") looked up in the background, so the UI and the
/// game loop never wait on DNS. <see cref="TryResolve"/> returns the IPv4 address once known (literal addresses at once).
/// </summary>
public static class HostNames
{
    private static readonly Dictionary<string, (string? Ip, DateTime Until)> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string? TryResolve(string host)
    {
        if (System.Net.IPAddress.TryParse(host, out var lit))
            return lit.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? lit.ToString() : null;
        lock (Cache)
        {
            if (Cache.TryGetValue(host, out var c) && DateTime.UtcNow < c.Until)
                return c.Ip;
            if (Cache.Count > 64)
                Cache.Clear();
            Cache[host] = (c.Ip, DateTime.UtcNow.AddSeconds(30)); // one lookup at a time per name
        }
        _ = Task.Run(async () =>
        {
            string? ip = null;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                ip = (await System.Net.Dns.GetHostAddressesAsync(host, System.Net.Sockets.AddressFamily.InterNetwork, cts.Token)).FirstOrDefault()?.ToString();
            }
            catch (Exception)
            {
                // unknown name or no network: try again later
            }
            lock (Cache)
                Cache[host] = (ip, DateTime.UtcNow.AddSeconds(ip != null ? 300 : 30));
        });
        return null;
    }
}

/// <summary>
/// The master server (a "server list"): keeps the list of advertised games. Hosts send it a heartbeat every 20 s from
/// their game socket; browsers ask it for the list. It only stores addresses: everything else (name, map, players,
/// ping) comes straight from each game when the browser pings it.
/// It runs three ways: the dedicated "CallOfSlop.exe --master [port]" (tools\RunServerList.bat in the release), the
/// in-game "Run a server list for friends" option, or automatically inside a host's game when none of its lists answers
/// (<see cref="ListServer"/>, <see cref="HostListing"/>).
/// </summary>
public static class MasterServerApp
{
    public const ushort DefaultPort = 27050;
    public static readonly byte[] ListQuery = "COLQ"u8.ToArray();
    private static readonly byte[] HeartbeatTag = "COHB"u8.ToArray();
    private static readonly byte[] ListTag = "COLS"u8.ToArray();
    private static readonly byte[] IdTag = "LSID"u8.ToArray();

    /// <summary>The most games one list keeps (heartbeats from new addresses beyond this are ignored).</summary>
    public const int MaxGames = 512;

    /// <summary>List queries answered per second for one address (more are ignored: a reply is bigger than the query).</summary>
    public const int MaxQueriesPerSecond = 4;

    /// <summary>How a list server describes itself in its replies, and what it knows about its own addresses.</summary>
    public sealed class Options
    {
        /// <summary>0: dedicated or started by hand (preferred); 1: started automatically by a host (hands over to a 0, or to a lower id).</summary>
        public byte Rank;

        /// <summary>A random id, so a host can tell its own list from others and lists can agree which one stays.</summary>
        public uint Id = (uint)Random.Shared.Next(1, int.MaxValue);

        /// <summary>This PC's public IPv4 (STUN / UPnP), used for games that registered from this PC or its LAN.</summary>
        public volatile string? PublicIp;

        /// <summary>This PC's LAN IPv4, used for games that registered from this PC (loopback) when a LAN browser asks.</summary>
        public volatile string? LanIp;

        internal readonly Dictionary<string, (long Second, int Count)> Queries = new();
    }

    /// <summary>Heartbeat payload a host sends (its game port).</summary>
    public static byte[] Heartbeat(ushort gamePort) => [.. HeartbeatTag, (byte)gamePort, (byte)(gamePort >> 8)];

    public static List<(string Address, ushort Port)>? ParseList(ReadOnlySpan<byte> packet) => ParseListFull(packet, out _, out _);

    /// <summary>The list in a reply, plus the list server's rank and id (0, 0 from an older list server).</summary>
    public static List<(string Address, ushort Port)>? ParseListFull(ReadOnlySpan<byte> packet, out byte rank, out uint id)
    {
        rank = 0;
        id = 0;
        var at = packet.IndexOf(ListTag);
        if (at < 0)
            return null;
        var d = packet[(at + ListTag.Length)..];
        if (d.Length < 1)
            return null;
        var list = new List<(string, ushort)>();
        var count = d[0];
        var p = 1;
        var complete = true;
        for (var i = 0; i < count; i++)
        {
            if (p >= d.Length)
            {
                complete = false;
                break;
            }
            int len = d[p++];
            if (p + len + 2 > d.Length)
            {
                complete = false;
                break;
            }
            var addr = NetSafety.CleanText(Encoding.ASCII.GetString(d.Slice(p, len)), 64);
            p += len;
            var port = (ushort)(d[p] | (d[p + 1] << 8));
            p += 2;
            list.Add((addr, port));
        }
        if (complete && d.Length >= p + IdTag.Length + 5 && d.Slice(p, IdTag.Length).SequenceEqual(IdTag))
        {
            rank = d[p + 4];
            id = (uint)(d[p + 5] | (d[p + 6] << 8) | (d[p + 7] << 16) | (d[p + 8] << 24));
        }
        return list;
    }

    /// <summary>
    /// The address to hand a browser at <paramref name="querierIp"/> for a game that registered from <paramref name="entryIp"/>:
    /// a game on the list's own PC (loopback) or its LAN can't be reached at that address from outside, so outsiders get
    /// the list PC's public address (and LAN browsers its LAN address for a loopback game). Unknown addresses: unchanged.
    /// </summary>
    public static string AddressFor(string entryIp, string querierIp, string? publicIp, string? lanIp)
    {
        var entry = NetAddr.KindOf(entryIp);
        var q = NetAddr.KindOf(querierIp);
        if (entry == NetAddr.Kind.Loopback)
            return q == NetAddr.Kind.Loopback ? entryIp : q == NetAddr.Kind.Private ? lanIp ?? entryIp : publicIp ?? entryIp;
        if (entry == NetAddr.Kind.Private && q == NetAddr.Kind.Public)
            return publicIp ?? entryIp;
        return entryIp;
    }

    /// <summary>Handles everything waiting on the master's socket: heartbeats from hosts and list queries from browsers.</summary>
    public static void Pump(NetPeer net, Dictionary<string, (string Ip, ushort Port, DateTime Seen)> games, Options? options = null)
    {
        // A list runs this every 15 ms (in a host's own list, on its thread): one handler per thread, made once, instead
        // of a closure and a delegate every call.
        var p = _pumper ??= new Pumper();
        (p.Net, p.Games, p.Options) = (net, games, options ?? (p.Default ??= new Options()));
        net.PollRaw(p.Handler);
    }

    [ThreadStatic] private static Pumper? _pumper;

    private sealed class Pumper
    {
        public NetPeer? Net;
        public Dictionary<string, (string Ip, ushort Port, DateTime Seen)>? Games;
        public Options? Options, Default;
        public readonly NetPeer.RawPacketHandler Handler;

        public Pumper() => Handler = OnPacket;

        private void OnPacket(SystemAddress from, ReadOnlySpan<byte> data)
        {
            try
            {
                OnMasterPacket(Net!, Games!, Options!, from, data);
            }
            catch (Exception ex)
            {
                NetSafety.Drop("a master-server message", data, ex);
            }
        }
    }

    private static void OnMasterPacket(NetPeer net, Dictionary<string, (string Ip, ushort Port, DateTime Seen)> games, Options options, SystemAddress from, ReadOnlySpan<byte> data)
    {
        if ((DefaultMessageIDTypes)data[0] != DefaultMessageIDTypes.AdvertiseSystem)
            return;
        var ip = from.ToString(false, '|');
        var hb = data.IndexOf(HeartbeatTag);
        if (hb >= 0 && data.Length >= hb + 6)
        {
            var gamePort = (ushort)(data[hb + 4] | (data[hb + 5] << 8));
            if (gamePort == 0)
                return;
            var key = $"{ip}:{gamePort}";
            if (!games.ContainsKey(key))
            {
                if (games.Count >= MaxGames)
                    return;
                Console.WriteLine($"[master] + {key}");
            }
            games[key] = (ip, gamePort, DateTime.UtcNow);
            return;
        }
        if (data.IndexOf(ListQuery) >= 0)
        {
            var second = Environment.TickCount64 / 1000;
            var q = options.Queries.GetValueOrDefault(ip);
            q = q.Second == second ? (second, q.Count + 1) : (second, 1);
            if (options.Queries.Count > 1024)
                options.Queries.Clear();
            options.Queries[ip] = q;
            if (q.Count > MaxQueriesPerSecond)
                return;
            var reply = new List<byte>(ListTag);
            var live = games.Values.Where(g => DateTime.UtcNow - g.Seen < TimeSpan.FromSeconds(60)).Take(60).ToList();
            reply.Add((byte)live.Count);
            foreach (var g in live)
            {
                var a = Encoding.ASCII.GetBytes(AddressFor(g.Ip, ip, options.PublicIp, options.LanIp));
                reply.Add((byte)a.Length);
                reply.AddRange(a);
                reply.Add((byte)g.Port);
                reply.Add((byte)(g.Port >> 8));
            }
            reply.AddRange(IdTag);
            reply.Add(options.Rank);
            reply.AddRange([(byte)options.Id, (byte)(options.Id >> 8), (byte)(options.Id >> 16), (byte)(options.Id >> 24)]);
            net.Advertise(ip, from.DebugPort, reply.ToArray());
        }
    }

    /// <summary>Drops games whose last heartbeat is over a minute old; returns their keys.</summary>
    public static List<string> Expire(Dictionary<string, (string Ip, ushort Port, DateTime Seen)> games)
    {
        // (Runs every 15 ms in a list: a loop, and no list at all while nothing expires.)
        List<string>? dead = null;
        var now = DateTime.UtcNow;
        foreach (var kv in games)
            if (now - kv.Value.Seen > TimeSpan.FromSeconds(60))
                (dead ??= new List<string>()).Add(kv.Key);
        if (dead == null)
            return NoneExpired;
        foreach (var k in dead)
            games.Remove(k);
        return dead;
    }

    private static readonly List<string> NoneExpired = new(); // (always empty: callers only read it)

    public static int Run(string[] args)
    {
        var port = args.SkipWhile(a => a != "--master").Skip(1).Select(a => ushort.TryParse(a, out var p) ? p : (ushort)0).FirstOrDefault(p => p > 0);
        if (port == 0)
            port = DefaultPort;
        MasterConsole.Attach(); // a console window to watch it in (tools\RunServerList.bat); the log is serverlist.log
        Console.WriteLine($"[master] Call of Slop server list on UDP {port}. Close this window to stop it.");
        Console.WriteLine("[master] Friends add this PC's public address (shown below once known) in Settings > Multiplayer > Server lists.");
        using var upnp = UpnpMapping.TryCreate(port, Console.WriteLine);
        using var net = NetPeer.Host(port, 1);
        var options = new Options { Rank = 0, LanIp = UpnpMapping.GetLocalIPv4()?.ToString() };
        if (upnp is { ExternalIp: { } ext, BehindSecondNat: false })
            options.PublicIp = ext;
        if (!args.Any(a => a.Equals("--no-stun", StringComparison.OrdinalIgnoreCase)))
            _ = Task.Run(async () =>
            {
                if (await Stun.QueryAsync(Stun.DefaultServers, TimeSpan.FromSeconds(3)) is { } ep)
                {
                    options.PublicIp = ep.Address.ToString();
                    Console.WriteLine($"[master] public address {ep.Address} (STUN): tell friends to add {ep.Address}{(port == DefaultPort ? "" : $":{port}")} as a server list");
                }
            });
        var games = new Dictionary<string, (string Ip, ushort Port, DateTime Seen)>();
        var lastLog = DateTime.MinValue;
        while (true)
        {
            Pump(net, games, options);
            foreach (var dead in Expire(games))
                Console.WriteLine($"[master] - {dead}");
            if (DateTime.UtcNow - lastLog > TimeSpan.FromMinutes(5))
            {
                lastLog = DateTime.UtcNow;
                Console.WriteLine($"[master] {games.Count} game(s) listed");
            }
            Thread.Sleep(20);
        }
    }
}
