# Muck Ascendant

[![Version](https://img.shields.io/badge/version-5.0.2-8a5cf6)](https://github.com/Seyidkilic/MuckAscendant/releases)
[![BepInEx](https://img.shields.io/badge/BepInEx-5.4.23.2-2f6fdf)](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.2)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

An end-game and boss overhaul for [Muck](https://store.steampowered.com/app/1625450/Muck/), built on BepInEx 5.
Muck Ascendant adds a new alloy and armor tier, legendary tools and weapons, beacon-lit mini-boss shrines, a
two-phase raid boss, a choice of powerups at every loot chest, shields with a perfect parry, overpowered OP-Ups, a
realm of floating islands and an endless post-game with its own superboss, synchronized for every player in the lobby.

## Features

- **Phasium alloy and armor set:** fuse Obamium and Chunkium bars at the anvil and forge four armor pieces.
  The full set grants +20% defense and +20% movement speed.
- **Legendary tools**, forged at the anvil from rubies, Dark Oak Wood and a mini-boss gem:

  | Tool | Highlights |
  |---|---|
  | Soulrender Katana | 150 damage, long reach |
  | Titan Cleaver Axe | 120 damage, fells every tree |
  | Starbreaker Pickaxe | 120 damage, mines every ore |

- **Mini-boss shrines:** one single-use shrine each for the Inferno Lord, Frost Warden, Shadow Assassin and
  Ancient Colossus, each with its own abilities and trophy drops.
- **Void Sovereign raid boss:** summon it with a Void Sigil, or face it on the night of day 12 and every 10 days after.
  It enrages at half health and drops the Eclipse Blade.
- **Astral tier:** mine fallen Astral Crystals from day 7 for stronger armor, weapons with right-click abilities,
  legendary charms and the Astral Omni-Tool.
- **The Skyrealm:** slay any boss or mini-boss to wake the Ancient Portal, then walk through it alone or use a pillar to
  take everybody nearby along. A main island and four satellites, linked by bridges and wind streams, hold three
  guarded towers with a free OP-Up chest on every roof, Astral Crystals, three new monsters and the **Sky Warden**,
  a two-phase boss called at the altar for 3 Sky Shards.
- **Shields:** wear one in the left hand and hold right-click (or `BlockKey`, Left Alt) to block. A hit within 0.25 s of
  raising the shield is a perfect parry: no damage, a stunned attacker and +35% attack speed for 3 seconds.

  | Shield | Blocks | Parry stun | Recipe |
  |---|---|---|---|
  | Wooden Shield | 60% | 1.2 s | 20 Wood, 5 Iron bar (workbench) |
  | Phasium Shield | 78% | 1.8 s | 8 Phasium Bar, Wooden Shield (anvil) |
  | Celestial Shield | 95% | 2.5 s | Warden Core, 12 Sky Shard, 4 Astral Alloy, Phasium Shield (anvil) |

- **OP-Ups:** 14 powerups far beyond the normal ones, such as OP Dracula with +800 max health per stack. They absorb the
  normal powerups of their family, grow stronger with every stack and have their own gold and purple bar. Find them in
  OP-Up chests, which cost 8 times a normal chest or one Celestial Key (8 Sky Shard, 2 Astral bars).
- **Chest powerup choice:** every player who opens a loot chest picks one of three powerups.
- **Progression scaling:** enemies and loot scale with elapsed days and the gear tier of the players.
- **Endless Ascendant Mode:** the repaired ship's wheel offers a choice: set sail and face Bob, or stay on Muck. After
  Bob falls the crew can return to the island instead of ending the run. Every voyage and every Ender Bob raises the
  ascension, making enemies tougher and loot richer.
- **Ender Bob:** a three-phase post-game superboss that circles the ship at nightfall, or when an Abyssal Horn is blown.
  It drops Ender Scales, Void Hearts and the Wyrmfang greatsword.
- **Saves and Continue:** the host saves the whole match from the pause menu, including every player's inventory,
  powerups and position, buildings, storage, the ship, monsters and boss fights. **Continue** in the main menu
  resumes it in a new lobby with the same friends.
- **World codes and local progress:** every world has a 6-character code such as `CAG881`. Each player keeps their
  own inventory, hotbar, armor, powerups and vitals on their own PC under that code and gets them back automatically
  a moment after spawning.

Recipes, boss abilities, balance numbers and every config entry are documented in
[docs/MEGA_UPDATE_REPORT.md](docs/MEGA_UPDATE_REPORT.md). Changes per version are in
[CHANGELOG.md](CHANGELOG.md); detailed release notes are in [docs/PATCH_NOTES_4.0.0.md](docs/PATCH_NOTES_4.0.0.md)
and [docs/PATCH_NOTES_3.5.0.md](docs/PATCH_NOTES_3.5.0.md).

> **Note on multiplayer saves (v4.1.0):**
> I couldn't pinpoint the exact root cause behind the multiplayer save reset issue in earlier versions, so in v4.1.0 I
> switched to a new client-side save system built on 6-character `XXX000` world codes: every player now keeps their
> own progress on their own PC, keyed by the world's code. If you run into any bugs or issues, please reach out to me
> directly through [GitHub Issues](https://github.com/Seyidkilic/MuckAscendant/issues).

## Saving and loading

- **Save:** press Esc during a match and choose **Save Game** or **Save & Quit to Menu**. Only the host can save.
  The match also saves itself at the start of every day once it has a save slot.
- **Load:** choose **Continue** in the main menu, pick a save and press **Load**. A lobby opens showing
  **Loaded Save: Day X**. Invite the same friends and press Start Game.
- Players are recognized by their Steam account (or by name when friends share one). Anyone new starts fresh.
- Saves are kept in `%USERPROFILE%\AppData\LocalLow\Dani\Muck\MuckAscendant\Saves\`, each with a backup of the
  previous save. The file format is described in [docs/SAVE_FORMAT.md](docs/SAVE_FORMAT.md).
- Saving needs every player on the same Muck Ascendant version. Players on an older version keep a fresh state.

### World codes and local progress (v4.1.0)

- **World code:** every world has a 6-character code, three letters and three digits such as `CAG881`. A loaded save
  keeps its code; a new world gets a fresh one, so items and powerups never carry over into a new run. The host
  announces it in chat as `World Code: CAG881` when a player joins and after a saved world is restored, and every
  player's game picks it up automatically.
- **Local progress:** each player's own inventory and hotbar, armor, powerup stacks, health, shield, hunger and stamina
  are kept on their own PC in `Muck/BepInEx/config/MuckAscendant/ClientSaves/<WorldCode>.json`. The file is written
  on every world save, every `ClientAutoSaveSeconds` (30 by default) and when you leave or quit.
- **Automatic restore:** a few seconds after you spawn (`ClientRestoreDelaySeconds`, 3 by default) your progress for
  the active code is restored once per match, including max health and shield and the powerup bar.
- **New in 5.0.0:** the shield in the left hand, OP-Ups with everything they absorbed, and Skyrealm progress are stored too.
- **F8 panel:** every player can press F8 in a match to see the active code, type a code into the 6-character field
  and press **Apply Code**, or press **Save Now** to write their progress immediately.
- Both settings are under `[10 - Saves]` in `MuckAscendant.cfg`.

## Installation

1. Download **BepInEx 5.4.23.2** (`BepInEx_win_x64_5.4.23.2.zip`) from the
   [BepInEx releases](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.2) and extract it into the Muck folder,
   next to `Muck.exe`.
2. Start the game once and close it, so that BepInEx creates its folders.
3. Copy `MuckAscendant.dll` into `Muck/BepInEx/plugins/`. The models are embedded, so no other file is needed.
4. Start the game. Settings are created in `Muck/BepInEx/config/MuckAscendant.cfg`.

**Multiplayer:** every player needs the same DLL version. Settings marked `[All]` must also match for everyone.

### Upgrading from 4.x

Replace `MuckAscendant.dll` with the new one; settings and saves carry over. A 4.0.0 save gets a world code the first
time it is loaded and keeps it from its next save on. **Every player in the lobby needs 5.0.0:** the mod protocol
changed, and older versions do not know the new items, monsters and islands.

### Upgrading from 3.x

Version 4.0.0 renames the mod's files and plugin identity.

1. **Delete** `Muck/BepInEx/plugins/MuckIlkMod.dll`, then copy in `MuckAscendant.dll`. If the old DLL is left in place,
   BepInEx refuses to load the two together and reports the conflict in `BepInEx/LogOutput.log`.
2. Your settings carry over automatically: on first launch `MuckIlkMod.cfg` is copied to `MuckAscendant.cfg`.
   The old file can be deleted afterwards.
3. The developer chat command is now `/ascendant_debug`.

## Building from source

You need the .NET SDK (8.0 is known to work) and a Muck install that already has BepInEx, because the project
references the game's own assemblies. They are not included in this repository.

```
dotnet build -c Release
```

If Muck is not in the default Steam folder, pass its location:

```
dotnet build -c Release -p:MuckDir="D:\SteamLibrary\steamapps\common\Muck"
```

The result is `bin/Release/netstandard2.0/MuckAscendant.dll`.

## Project structure

| Path | Contents |
|---|---|
| `Core/` | Plugin entry point, configuration, networking, logging and Harmony patch runner |
| `Items/` | Item registry, legendary tools, Phasium and Astral sets, shields, OP-Ups, gems, charms, models and icons |
| `Bosses/` | Mini-boss archetypes, shrines, hazards, encounters, the Void Sovereign raid boss, Ender Bob, the creatures of the Skyrealm and the Sky Warden |
| `Systems/` | Combat, shields, OP-Up effects, weapon abilities, cooldowns, set bonuses, status effects, scaling, effects and debug tools |
| `Systems/Save/` | Save files, world and player state, save transfer and the save and restore flow |
| `Systems/PostGame/` | Endless Ascendant Mode, the ship's wheel choice, the end of a voyage and the return to Muck |
| `UI/` | HUD, boss bar, cooldown view, floating text, powerup and voyage choice windows, Continue screen and save buttons |
| `WorldGen/` | Astral Crystal ore, OP-Up chests, the Ancient Portal and the Skyrealm |
| `Assets/` | `ascendantbundle` and `skyrealmbundle`, the Unity asset bundles embedded in the DLL |
| `Art/` | Blender and Unity scripts that build `skyrealmbundle` |
| `docs/` | Reference documentation and release notes |

## License

Muck Ascendant is released under the [MIT License](LICENSE). Muck is a game by Dani; this project is an unofficial,
fan-made modification and is not affiliated with its developer.
