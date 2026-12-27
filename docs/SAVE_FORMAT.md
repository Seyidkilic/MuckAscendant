# Muck Ascendant save format

Reference for the save files written by Muck Ascendant 4.0.0 and later (schema 1).

## Where saves live

```
%USERPROFILE%\AppData\LocalLow\Dani\Muck\MuckAscendant\Saves\
```

This is Unity's `Application.persistentDataPath` for Muck, outside the game and BepInEx folders, so reinstalling
either keeps the saves. One slot is made of these files:

| File | Purpose |
|---|---|
| `<slot>.json` | The current save |
| `<slot>.json.bak` | The previous save of the same slot |
| `<slot>.json.tmp` | Exists only while a save is being written |

Slot ids look like `world-20261206-184512` and contain only letters, digits, `-` and `_`.

## Writing and safety

1. The document is written to `.tmp` as plain ASCII JSON and flushed to disk.
2. The `.tmp` file is read back and parsed. If it is not a valid Muck Ascendant save, nothing is replaced.
3. The `.tmp` file replaces the main file, and the old main file becomes `.bak`. The replace is atomic where the
   platform supports it, with a copy fallback otherwise.

On load, a damaged main file falls back to its `.bak`. The Continue screen shows such a slot as damaged and offers
**Use Backup**. A save with a higher `schema` than this version knows is listed but never loaded or overwritten.

## Forward compatibility

- **Keys, not ids.** Items, powerups and monsters are stored by key together with their numeric id:
  - Vanilla content uses `muck:<slug>`, for example `muck:wood`.
  - Mod content uses `ascendant:<slug>`, for example `ascendant:astral_crystal`.
  - Loading resolves the key first. The id is used only when the key is unknown, and that fallback is logged.
- **Unknown data is kept.** Top-level keys, `ascendant` sections and fields this version does not know are copied
  into the next save unchanged.
- **Quarantine.** Saved entries that refer to content the running version does not know go to `world.quarantine`
  (or a player record's `quarantine`) instead of being lost.
- **Extensions.** Features that span the whole match own a section of `extensions`. `extensions.postGame` holds
  Endless Ascendant Mode and the Ender Bob schedule (see below). Fields inside it that this version does not know are
  kept as well.

## Document layout

```jsonc
{
  "format": "MuckAscendant.Save",    // fixed marker
  "schema": 1,                       // layout version; a newer schema is never loaded
  "modVersion": "4.0.0",
  "protocol": 4,                     // mod network protocol of the writer
  "gameVersion": "...",
  "worldCode": "CAG881",             // the world's code (see "World codes"); missing in older saves
  "meta": {                          // what the Continue screen shows
    "name": "Host's Island", "savedUtc": "2026-12-06T18:45:12.0000000Z",
    "day": 9, "difficulty": "Normal", "mode": "Survival", "ascension": 0, "players": ["Host", "Friend"]
  },
  "settings": { "seed": 123, "gameMode": 0, "friendlyFire": 0, "difficulty": 1, "gameLength": 3 },
  "worldGen": {                      // the island must be generated identically to be restored
    "end": 4123, "count": 3980, "hash": 2166136261,
    "bossShrines": 3, "battleShrines": 3, "lootChests": 3
  },
  "world": {
    "clock": { "day": 9, "time": 0.31, "total": 9.31, "night": false, "bossNight": false, "bossRotation": ["muck:..."] },
    "removed": [[12, 40], [77, 77]], // generated object ids that are gone (harvested, opened, used), as ranges
    "damaged": [[310, 45]],          // [id, hp] of generated objects that were hit but still stand
    "builds": [{ "id": 20001, "key": "muck:wood_wall", "item": 51, "pos": [1, 2, 3], "rot": 90, "hp": 120 }],
    "chests": [{ "id": 20005, "build": true, "cells": [{ "c": 0, "key": "muck:coal", "id": 8, "n": 12 }], "progress": 1.4 }],
    "boat": { "status": 1, "gems": true, "repaired": [5012, 5013] },
    "items": [{ "key": "muck:rock", "id": 3, "n": 4, "pos": [0, 0, 0] }, { "powerup": "muck:dumbbell", "pid": 2, "pos": [0, 0, 0] }],
    "mobs": [{ "id": 55, "key": "muck:cow", "type": 3, "pos": [0, 0, 0], "hp": 80, "maxHp": 100,
               "mult": 1, "bossMult": 1, "bossType": 0, "guardian": -1 }],
    "shrines": [{ "id": 1200, "mobs": [55, 56, 57] }],
    "events": {},                    // reserved for world events
    "quarantine": []
  },
  "ascendant": {                     // one section per mod system
    "raidBoss": { "lastDay": 12, "duskPending": false, "mob": 90, "state": 5 },
    "encounters": { "lastDay": 9, "lastNight": 8, "shrinesDone": true },
    "astralOre": { "nextId": 2000004, "nodes": [{ "id": 2000002, "hp": 300, "maxHp": 400, "pos": [0, 0, 0] }] },
    "astralShower": { "lastDay": 9 },
    "archetypeShrines": { "shrines": [{ "kind": "InfernoLord", "kindId": 0, "pos": [0, 0, 0], "yaw": 45 }] }
  },
  "players": [ /* player records, see below */ ],
  "extensions": { "postGame": { /* see below */ } }
}
```

### Post-game section

```jsonc
"postGame": {
  "version": 1,
  "endless": true,          // Endless Ascendant Mode is running
  "ascension": 3,           // 1 when it begins; +1 per completed voyage and per Ender Bob slain
  "enteredDay": 14,         // day on which Endless Ascendant Mode began
  "voyages": 1,             // voyages that ended with a return to Muck
  "bobSlain": 1,            // Bob fights won at sea
  "enderBobSlain": 1,
  "enderBob": {
    "nextDay": 21,          // next day on which Ender Bob comes by itself (-1 = not scheduled yet)
    "lastDay": 19,          // last day the schedule looked at
    "duskPending": false    // Ender Bob comes at the next nightfall (also set for a fight in progress)
  }
}
```

A save written before Phase 2 has an empty `postGame` object and starts outside Endless Ascendant Mode. The Continue
screen shows the ascension next to the game mode.

### Player record

```jsonc
{
  "steamId": "7656119...", "name": "Friend", "lastSeenUtc": "...",
  "alive": true, "pos": [10, 20, 30], "yaw": 180, "pitch": 5,
  "hp": 90, "shield": 10, "stamina": 100, "hunger": 80, "dracula": 0,
  "cells": [{ "c": 3, "key": "muck:wood", "id": 1, "n": 40 }],   // c = inventory cell index
  "armor": [{ "c": 0, "key": "ascendant:astral_helmet", "id": 201, "n": 1 }],  // c = armor slot
  "powerups": [{ "key": "muck:dumbbell", "id": 2, "n": 3 }, { "key": "ascendant:phoenix_ember", "id": 40, "n": 1 }],
  "unlocks": { "hard": ["muck:..."], "soft": ["muck:..."], "stations": ["muck:..."] },
  "cooldowns": { "Phoenix Ember": [42.5, 180] },                // [seconds left, total]
  "owed": 1,                                                    // chest choices not answered when saved
  "stats": { "Kills": 12, "Deaths": 1 }
}
```

## Identity

Players are matched to their records when they join a resumed match:

1. **Steam id.** Used when it is unique both in the save and among the connected players.
2. **Name.** Case-insensitive, among records nobody has claimed yet. This covers several players on one Steam account.
3. **Fresh start.** A player with no matching record starts fresh and gets a new record.

Records of absent players are kept untouched. Identity fields are always set by the host and are never taken from the
file or from a player's message.

## Restore order

The host restores in three stages:

1. **World and host.** First the generation fingerprint is checked. On a mismatch nothing is restored and the slot is
   never overwritten. Otherwise these are restored:
   - the clock (the game's own new-day logic runs for the saved day)
   - removed and damaged objects
   - buildings, which get new ids
   - storage and furnaces, two frames later
   - the ship
   - the `ascendant` sections
   - the host's own player
2. **Players.** As each player's game announces itself, it receives the host's live world (idempotent) and then its own
   record. Players without the save protocol (older versions) keep their fresh state, and the host is told.
3. **Living things.** Once every player has been restored, or after 12 seconds:
   - Items and powerup orbs are dropped again and monsters respawn with new ids.
   - Battle shrines are relinked to their monsters, and the Void Sovereign resumes its fight.
   - Monster health is applied a moment later.
   - Everyone then gets `RestoreState` and a short grace period without damage.

## World codes

Added in 4.1.0. Every world has a six-character code: three letters `A-Z` followed by three digits, for example `CAG881`.

- **Choosing it (host).** A loaded save keeps its `worldCode`. A new world, or a save made before world codes existed,
  gets a fresh random code that no save slot and no local progress file on the host's PC uses yet. It is written into
  the world save with the next save.
- **Announcing it.** The host shows the plain chat line `World Code: CAG881` to each player as soon as their game is
  playing, once more to everyone after a saved world has been restored, and in every `World saved` line. The line goes
  through the game's own chat message on the reliable channel.
- **Picking it up (players).** Every game reads the chat. `World Code: XXX000` anywhere in a line, or a message that is
  exactly a code, is taken from system lines, from the host, and from the player's own typing. Codes typed by other
  players are ignored. A code the host types itself becomes the world's code and is announced again.
- **By hand.** The F8 panel shows the active code to every player in a match, with a six-character field,
  **Apply Code** and **Save Now**. The test tools below it stay host-only and need `[9 - Developer Tools] Enabled`.

## Local progress files

Added in 4.1.0. Every player also keeps their own progress on their own PC, keyed by the world code:

```
BepInEx\config\MuckAscendant\ClientSaves\<WorldCode>.json      (+ .json.bak, the previous write)
```

Files are written like world saves (temporary file, read back and checked, then swapped in; damaged files fall back to
the backup; a file with a newer `schema` is never loaded or overwritten).

```jsonc
{
  "format": "MuckAscendant.ClientSave", "schema": 1, "modVersion": "4.1.0",
  "worldCode": "CAG881", "savedUtc": "...", "player": "Friend", "day": 9, "alive": true,
  "hp": 90, "shield": 10, "stamina": 100, "hunger": 80, "dracula": 0, "maxHp": 140, "maxShield": 20,
  "cells": [{ "key": "ascendant:astral_cleaver", "id": 201, "n": 1, "c": 34, "name": "Astral Cleaver", "hotbar": true }],
  "armor": [{ "key": "ascendant:phasium_helmet", "id": 180, "n": 1, "c": 0, "name": "Phasium Helmet" }],
  "powerups": [{ "key": "muck:dumbbell", "id": 2, "n": 3, "name": "Dumbbell" }]
}
```

`cells`, `armor` and `powerups` use the same keys and ids as a player record; `name` and `hotbar` are only there to
make the file readable.

**Written** when the world is saved (host and every player), every `ClientAutoSaveSeconds` (30 by default) while a code
is active, and when the player leaves the match or quits the game. The state is also captured in memory every
5 seconds, so a player whose host leaves still keeps recent progress. Nothing is written while the player is dead (the
inventory lies on the ground then); the last living state is kept.

**Restored** once per match, `ClientRestoreDelaySeconds` (3 by default) after the player has spawned, as soon as a code
is known, the player is alive and a resumed world has finished restoring. Inventory, hotbar, armor and powerups are
replaced by the file's, max health and shield are recalculated, the powerup bar is rebuilt, and health, shield, hunger
and stamina are set. The host updates its own per-player powerup count directly; a player sends a state snapshot that
makes the host do the same. The local file is applied after the host's player record, so it wins where both exist.

## Not saved

- Hazards in flight, projectiles, status effects and particle effects.
- Mobs from mob zones (they respawn by themselves).
- A Void Sovereign ritual in progress: it starts again at the next dusk.
- Bob and Ender Bob. An Ender Bob call or fight in progress is saved as `duskPending`: Ender Bob returns at the next
  nightfall. Saves cannot be made while the ship is at sea, so a voyage is never saved half-way.
- Battle shrines whose trigger object was already destroyed when the save was made.

## Additions in 5.0.0

Player records and local progress files may contain two more keys, both optional, so older files still load:

- `leftHand`: the shield in the left-hand slot, stored like an item stack.
- `opConsumed`: normal powerups absorbed by OP-Ups. The OP-Ups themselves are ordinary entries in `powerups`.

Local progress files also contain `skyrealm` with `unlocked`, `visited` and `wardens` (Sky Wardens slain). The world save has its
own `skyrealm` section with the portal state and the tower chests. Creatures of the Skyrealm are not saved; they return when players do.
