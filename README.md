# Muck Ascendant

[![Version](https://img.shields.io/badge/version-4.0.0-8a5cf6)](https://github.com/Seyidkilic/MuckAscendant/releases)
[![BepInEx](https://img.shields.io/badge/BepInEx-5.4.23.2-2f6fdf)](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.2)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

An end-game and boss overhaul for [Muck](https://store.steampowered.com/app/1625450/Muck/), built on BepInEx 5.
Muck Ascendant adds a new alloy and armor tier, legendary tools and weapons, beacon-lit mini-boss shrines, a
two-phase raid boss and a choice of powerups at every loot chest, synchronized for every player in the lobby.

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
- **Chest powerup choice:** every player who opens a loot chest picks one of three powerups.
- **Progression scaling:** enemies and loot scale with elapsed days and the gear tier of the players.

Recipes, boss abilities, balance numbers and every config entry are documented in
[docs/MEGA_UPDATE_REPORT.md](docs/MEGA_UPDATE_REPORT.md). Release notes for 3.5.0 are in
[docs/PATCH_NOTES_3.5.0.md](docs/PATCH_NOTES_3.5.0.md).

## Installation

1. Download **BepInEx 5.4.23.2** (`BepInEx_win_x64_5.4.23.2.zip`) from the
   [BepInEx releases](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.2) and extract it into the Muck folder,
   next to `Muck.exe`.
2. Start the game once and close it, so that BepInEx creates its folders.
3. Copy `MuckAscendant.dll` into `Muck/BepInEx/plugins/`. The models are embedded, so no other file is needed.
4. Start the game. Settings are created in `Muck/BepInEx/config/MuckAscendant.cfg`.

**Multiplayer:** every player needs the same DLL version. Settings marked `[All]` must also match for everyone.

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
| `Items/` | Item registry, legendary tools, Phasium and Astral sets, gems, charms, models and icons |
| `Bosses/` | Mini-boss archetypes, shrines, hazards, encounters and the Void Sovereign raid boss |
| `Systems/` | Combat, weapon abilities, cooldowns, set bonuses, status effects, scaling, effects and debug tools |
| `UI/` | HUD, boss bar, cooldown view, floating text and the powerup choice window |
| `WorldGen/` | Astral Crystal ore and world structure generation |
| `Assets/` | `ascendantbundle`, the Unity asset bundle embedded in the DLL |
| `docs/` | Reference documentation and release notes |

## License

Muck Ascendant is released under the [MIT License](LICENSE). Muck is a game by Dani; this project is an unofficial,
fan-made modification and is not affiliated with its developer.
