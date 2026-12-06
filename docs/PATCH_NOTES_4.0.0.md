# Muck Ascendant v4.0.0 - Saves and Continue

> **Release type:** feature · **Requires:** BepInEx 5.4.23.2 (x64) · **Lobby:** every player needs v4.0.0
> **Mod protocol:** 3 (save and load)

v4.0.0 is built in two phases. This document covers Phase 1, saving and loading. The post-game and Ender Bob overhaul
(Phase 2) will be added to these notes when it is released.

---

## Saving

- **Save Game** and **Save & Quit to Menu** are in the pause menu for the host. Other players see a disabled
  **Only Host Can Save** button.
- Every player's state is collected when the host saves:
  - inventory, armor, powerups and charms
  - health, shield, stamina, hunger and position
  - discovered recipes and ability cooldowns, including the Phoenix Ember recharge
  - unanswered chest choices

  A player who does not answer within a few seconds keeps their last known state. Every player sends an update once
  a minute and when leaving.
- The world is saved with:
  - the day and time, the night and boss-night state and the boss rotation
  - every harvested tree and rock, opened chest and used shrine
  - player buildings with their health, storage, furnace and cauldron contents and progress
  - the ship (marked, found, repaired parts, guardian markers)
  - items and powerup orbs on the ground
  - every monster with its health, including mini-bosses and the Void Sovereign mid-fight
  - battle shrines in progress
  - the Astral Crystals and archetype shrines of this mod, and the raid and encounter schedules
- "World saved (Day X)" is posted in chat. A manual save also shows a **World Saved** banner for everyone.
- **Auto-save** at the start of every day, for a match that already has a save slot.
- Saves cannot be made in Versus, after the game is over, after the ship has left, or while a saved world is still
  being restored.

## Continue

- A **Continue** button next to Play opens the save selection screen. Each save shows its name, day, difficulty, mode,
  time of saving and players, with **Load** and **Delete**. Delete asks for confirmation first.
- Loading opens a normal Steam lobby that shows **Loaded Save: Day X** to everyone. The seed and rules are the saved
  ones and cannot be changed. The host also sees which members do not have this exact version of the mod.
- Start Game generates the saved island and restores it in three stages:
  1. the world and the host
  2. each player as they finish loading
  3. items and monsters, once everybody is in

  A **Restoring saved world...** screen covers the wait. A 3-second grace period without damage follows.
- Players are recognized by Steam id, or by name when several players share one Steam account. Someone new to the save
  starts fresh. Players who are absent keep their saved state for a later session.

## Reliability

- Saves are written to a temporary file, verified, and swapped in atomically. The previous save is kept as a backup,
  and a damaged save can be restored from its backup in the Continue screen.
- Saves store items, powerups and monsters by name keys (`muck:wood`, `ascendant:astral_crystal`). Numeric ids are only
  a fallback, so later content updates do not shift old saves. Unknown data is kept, never dropped.
- If the island generates differently from the saved one (different mod or game version, different structure settings),
  nothing is restored and that slot is never overwritten.
- The structure multipliers (boss shrines, battle shrines, loot chests) are now taken from the host's lobby for every
  player. Different local settings can no longer generate different islands.

## New config entries (`[10 - Saves]`)

| Entry | Default | Meaning |
|---|---|---|
| `AutoSaveOnNewDay` | `true` | Save at the start of every day (matches that have a slot) |
| `MaxSlots` | `20` | Most save slots; a new world cannot be saved while all are used |
| `SnapshotTimeoutSeconds` | `4` | How long a save waits for the other players |
| `RestoreGraceSeconds` | `3` | Seconds without damage after a restore |
| `SnapshotPushSeconds` | `60` | Interval of the automatic player state updates |

## Network

- Protocol 3 adds four messages:
  - `SnapshotRequest` (14)
  - `SnapshotChunk` (15)
  - `RestoreChunk` (16)
  - `RestoreState` (17)

  Large documents are split into 16 KB chunks, checked on arrival and reassembled.
- Players on an older version can still join a resumed match, but their saved state is not restored. The host is told
  in chat.

## Format

See [SAVE_FORMAT.md](SAVE_FORMAT.md).
