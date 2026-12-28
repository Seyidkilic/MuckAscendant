# Changelog

## v5.0.2 - Icon

- The package icon shows the current version. The gameplay is the same as in 5.0.1, and both versions can play together.

## v5.0.1 - Multiplayer saves

Every player in the lobby should update. The mod protocol is unchanged at 5, and existing saves keep working.

- Fixed the items, armor and powerups of friends missing from the host's world save. The host rejected every inventory it
  received from another player, so only their position and statistics were stored.
- Fixed "Continue" not giving friends their belongings back. The restore message was rejected in the same way.
- Fixed saves and restores going wrong from the second match on without restarting the game. After returning to the menu
  the item table was treated as missing: saved items were set aside as unknown and local progress was not written.
- An old save without a friend's items no longer empties that friend's inventory; their local progress is used instead.
- World saves no longer depend on Steam delivering the lobby data in time.

## v5.0.0 - Skyrealm & OP-Up Expansion

**Every player in the lobby needs v5.0.0.** The mod protocol is now 5. Settings and saves from 4.x carry over.

Multiplayer:

- Fixed the causes of players drifting apart: one unreadable packet no longer holds up the ones behind it, updates for
  monsters that have not arrived yet are skipped, position corrections work in every direction, drops get the same id
  for everybody, and duplicate ids no longer leave ghost monsters or ghost items.
- The host compares its monsters and drops with every player's and repairs differences automatically.
- F8 panel: new "Multiplayer Sync Test" tab with latency, entity counts, repairs and a "Repair now" button.
- Monsters whose target left the match no longer raise an error every frame.

New:

- The Skyrealm: Ancient Portal, five floating islands, bridges, wind streams, three guarded towers, three new monsters.
- The Sky Warden, a two-phase boss called at the altar for 3 Sky Shards.
- Shields: Wooden, Phasium and Celestial, with blocking, stamina cost and a perfect parry.
- 14 OP-Ups with their own chests, key, scaling and HUD bar.
- New models and animations for all of the above.
- Local `XXX000` progress and world saves include the shield, OP-Ups and Skyrealm progress.
- Settings sections `13 - Shields` and `14 - OP-Ups`.
- Host test tools (F8 and `/ascendant_debug`): Spawn OP Chest, Give All Shields, Teleport to Skyrealm, Spawn Sky Boss,
  Add Random OP-Up.

## v4.1.1

- Updated the release icon (`icon.png`) that shipped with v4.1.0; it is now the new 256x256 Muck Ascendant icon.
- Release packaging fix: the Thunderstore package is rebuilt with `manifest.json`, `README.md`, `CHANGELOG.md`,
  `icon.png` and `plugins/MuckAscendant.dll` at the zip root, using forward-slash paths.
- No gameplay, save format or protocol changes (the mod protocol is unchanged at 4). Every player in a lobby should
  still use the same version, v4.1.1.

## v4.1.0

- World codes: every world has a 6-character `XXX000` code (3 letters A-Z and 3 digits, for example `CAG881`). It is
  stored in the host's world save, a new world gets a fresh code, and the host announces it as a plain chat line
  `World Code: CAG881` that every player's game picks up automatically.
- Client-side save persistence: every player keeps their own inventory and hotbar, armor, powerup stacks (vanilla and
  Muck Ascendant), health, shield, hunger and stamina in `BepInEx/config/MuckAscendant/ClientSaves/<WorldCode>.json`.
  Items and powerups are stored by key and name next to their id, so mod items resolve reliably.
- The progress file is written on every world save, every `ClientAutoSaveSeconds` (default 30) and when a player
  leaves the match or quits the game.
- Automatic post-spawn restore: `ClientRestoreDelaySeconds` (default 3) after spawning, inventory, hotbar, armor and
  powerups are restored once per match, max health and shield are recalculated and the powerup bar is refreshed. The
  host's own powerup tracking follows the restored stacks.
- F8 panel for every player: shows the active world code, with a 6-character input, Apply Code and Save Now. The test
  tools stay host-only.
- The Continue menu shows each save's world code.
- Every player in a lobby should use v4.1.0 (the mod protocol is unchanged at 4).

**Note on multiplayer saves:** I couldn't pinpoint the exact root cause behind the multiplayer save reset issue in
earlier versions, so in v4.1.0 I switched to this new client-side save system built on 6-character `XXX000` world
codes: every player now keeps their own progress on their own PC, keyed by the world's code. If you run into any bugs
or issues, please reach out to me directly through GitHub Issues
(https://github.com/Seyidkilic/MuckAscendant/issues).

## v4.0.0

- Save and load system: Save Game and Save & Quit to Menu for the host, a Continue menu, and a daily auto-save.
- Post-game: Endless Ascendant Mode and the Ender Bob boss.
- Mod protocol bumped to 4. Every player in a lobby needs v4.0.0.
- Plugin identity and files renamed to MuckAscendant (MuckAscendant.dll, embedded ascendantbundle).
- Post-game fixes and host-only post-game test tools.

Full details: docs/PATCH_NOTES_4.0.0.md in the repository.

## v3.5.0

- Full multiplayer sync, client chest choices, and stability fixes. See docs/PATCH_NOTES_3.5.0.md.
