# Muck Ascendant v4.0.0 - Saves and Continue

> **Release type:** feature · **Requires:** BepInEx 5.4.23.2 (x64) · **Lobby:** every player needs v4.0.0
> **Mod protocol:** 4 (save and load, post-game)

v4.0.0 is built in two phases: Phase 1 adds saving and loading, Phase 2 the post-game with Endless Ascendant Mode and
Ender Bob. Both are covered here.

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

---

# Phase 2 - Post-Game and Ender Bob

## The ship's wheel

- Once the ship is repaired, its wheel shows **Press E to take the helm** and opens a choice instead of leaving at once:
  - **Set Sail:** the game's own ending. The sea rises, the island sinks and Bob attacks. Needs every player aboard;
    the card says how many are missing.
  - **Stay and Ascend:** remain on Muck and begin Endless Ascendant Mode. The ship waits; it can still sail later.
- **Esc** closes the choice without deciding.

## After Bob falls

- Bob's death no longer ends the match at once. Everyone sees **Bob Has Fallen**, and after a few seconds the host
  chooses:
  - **Sail Home:** the game's own victory screen.
  - **Return to Muck:** the sea recedes over a few seconds and the ship settles where it lay. Fallen players stand up
    on the deck, the island's monsters return and the ascension rises by one. Nobody takes damage while the sea drops.
- Returning counts as a victory for the game's own statistics, like the victory screen would.
- The wheel is back after a return, so the crew can set sail again. Every voyage is harder than the last.

## Endless Ascendant Mode

- Starts at **Ascension I**, either by staying at the wheel or by returning after Bob.
- The ascension rises by one for every voyage completed and every Ender Bob slain, and is shown at the top left of the
  screen.
- Each ascension adds enemy health, damage and loot on top of progression scaling (beyond its usual limits), and makes
  mini-bosses more likely to walk the night.
- Saved in the save file (`extensions.postGame`) and shown on the Continue screen.

## Ender Bob

- A three-phase superboss: Bob, ascended. It comes to the ship:
  - by itself at nightfall, a few days after Endless Ascendant Mode begins and every few days after that (an omen in the
    morning warns of it)
  - when an **Abyssal Horn** is blown (right-click)
- **Phase 1:** Bob's own flight, landings and fire, plus starfall strikes, abyssal barrages from the sky and lines of
  meteors.
- **Phase 2** (two thirds of its health): tidal rings and abyss pools under every player.
- **Phase 3** (one third): enraged, faster, a cataclysm that breaks the ground under everyone, and Enderlings.
- Between phases it cannot be hurt for a few seconds while the ground around every player erupts.
- Its health bar shows the phase and a marker at the next threshold.
- It never ends the match, cannot come while the ship is at sea, and blocks setting sail while it lives.
- A fight in progress is not saved; Ender Bob comes back at the next nightfall instead.

## New items

| Item | Source | Use |
|---|---|---|
| Ender Scale | Ender Bob, 6-10 for every player alive for the kill | Abyssal Horn recipe |
| Abyssal Horn | Anvil: 4 Ender Scale, 2 Astral Alloy, 3 Voidium Bar | Right-click: calls Ender Bob (Endless Ascendant Mode only). Given back if Ender Bob cannot come |
| Wyrmfang | Ender Bob: always the first time, then 35% | Greatsword, 240 damage. Right-click **Tidebreaker**: three waves in a fan |

Ender Bob also drops a Void Heart, Astral Crystals, Voidium Shards, coins and sometimes a legendary charm. Its hoard lands
on the shore next to the ship.

## New config entries

`[11 - Post-Game]`

| Entry | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Wheel choice, return after Bob and Endless Ascendant Mode. If false the ending is unchanged |
| `MaxAscension` | `50` | Highest ascension level |
| `HealthPerAscension` | `0.2` | Extra enemy health per ascension |
| `DamagePerAscension` | `0.1` | Extra enemy damage per ascension |
| `LootPerAscension` | `0.15` | Extra enemy loot per ascension |
| `NightSpawnPerAscension` | `0.05` | Extra chance of a night mini-boss per ascension (at most 75%) |
| `ReturnSeconds` | `12` | How long the sea takes to recede |
| `DecisionDelaySeconds` | `4` | Pause between Bob's fall and the host's choice |

`[12 - Ender Bob]`

| Entry | Default | Meaning |
|---|---|---|
| `NaturalSpawn` | `true` | Ender Bob also comes by itself at nightfall |
| `FirstDelayDays` | `2` | Days after Endless Ascendant Mode begins before the first natural arrival |
| `IntervalDays` | `5` | Days between natural arrivals |
| `HealthMultiplier` | `2.5` | Health relative to the Bob fought at sea, before ascension and scaling |
| `DamageMultiplier` | `1.3` | Damage of attacks and abilities |
| `Scale` | `1.15` | Size relative to Bob |
| `EnrageAttackSpeed` | `1.5` | Attack speed in phase 3 |
| `MaxMinions` | `6` | Most Enderlings alive at once |

`[7 - Legendary Gear]` gains `WyrmfangCooldown` (default `9` seconds).

## Network

- Protocol 4 adds four messages:
  - `PostGameState` (18): Endless Ascendant Mode, ascension and voyage state, host to players
  - `PostGameChoice` (19): a choice at the wheel or after Bob, player to host
  - `RequestEnderBob` (20): an Abyssal Horn was blown, player to host
  - `EnderBobState` (21): Ender Bob encounter state, host to players
- The host checks every choice: only a player in the match can choose at the wheel, setting sail needs every player
  aboard, and only the host decides the end of a voyage.
- Players whose game does not announce protocol 4 keep the game's own wheel.

## Test panel

- New buttons **Ascend**, **Ender Bob** and **Ender items**; the chat command takes `ascend` and `boss ender`.
