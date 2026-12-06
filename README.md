# Muck Ascendant (v3.5.0)

An end-game and boss overhaul mod for [Muck](https://store.steampowered.com/app/1625450/Muck/), built on BepInEx 5.
It adds a new alloy and armor tier, legendary tools, mini-boss shrines and a two-phase raid boss.

> The project was developed as `MuckIlkMod`. The DLL, config file and plugin GUID (`com.kyzanaa.muckkatana`) keep
> their original names so that existing installs and settings continue to work.

## Features

- **Phasium alloy and armor set:** fuse Obamium and Chunkium bars at the anvil and forge four armor pieces.
  The full set gives +20% defense and +20% movement speed.
- **Legendary tools**, crafted at the anvil from rubies, dark oak wood and a mini-boss gem:

  | Tool | Name in game | Highlights |
  |---|---|---|
  | Tek Atan Katana | Soulrender Katana | 150 damage, long reach |
  | Efsane Balta | Titan Cleaver Axe | 120 damage, cuts every tree |
  | Efsane Kazma | Starbreaker Pickaxe | 120 damage, mines every ore |

- **Beacon-lit mini-boss shrines:** one single-use shrine each for the Inferno Lord, Frost Warden, Shadow Assassin
  and Ancient Colossus, with their own abilities and drops.
- **Void Sovereign raid boss:** summon it with a Void Sigil, or face it on the night of day 12 and every 10 days after.
  It enrages at half health and drops the Eclipse Blade.
- **Astral tier:** mine fallen Astral Crystals from day 7 for stronger armor, weapons with right-click abilities
  and an Omni-Tool.

Recipes, boss abilities and balance numbers are in [MEGA_UPDATE_REPORT.md](MEGA_UPDATE_REPORT.md). That document still
uses the older Turkish names for the legendary tools and gems.

## Installation

1. Download **BepInEx 5.4.23.2** (`BepInEx_win_x64_5.4.23.2.zip`) from the
   [BepInEx releases](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.2) and extract it into the Muck folder,
   next to `Muck.exe`.
2. Start the game once and close it, so that BepInEx creates its folders.
3. Copy `MuckIlkMod.dll` into `Muck/BepInEx/plugins/`. The models are embedded, so no other file is needed.
4. Start the game. Settings are created in `Muck/BepInEx/config/MuckIlkMod.cfg`.

**Multiplayer:** every player needs the same DLL. Settings marked `[All]` must also match.
Since 3.5.0 the chest powerup choice, mini-boss shrines, boss phases, abilities and drops are synchronized for every
player, not only the host. This was tested with a simulated second player, not yet between two real computers.
See [PATCH_NOTES_3.5.0.md](PATCH_NOTES_3.5.0.md).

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

The result is `bin/Release/netstandard2.0/MuckIlkMod.dll`.

## Türkçe Özet

**Muck Ascendant**, Muck için BepInEx 5 tabanlı bir oyun sonu ve boss modudur.

- **İçerik:** Phasium alaşımı ve zırh seti, Tek Atan Katana, Efsane Balta, Efsane Kazma, ışık sütunlu mini boss
  sunakları ve Void Sovereign raid boss'u. Aletler oyunda İngilizce adlarıyla görünür (yukarıdaki tabloya bakın).
- **Kurulum:** BepInEx 5.4.23.2'yi (x64) Muck klasörüne çıkarın, oyunu bir kez açıp kapatın, ardından
  `MuckIlkMod.dll` dosyasını `BepInEx/plugins/` klasörüne kopyalayın.
- **Çok oyunculu:** Lobideki herkeste aynı DLL bulunmalıdır. 3.5.0 ile sandık seçimi, sunaklar, boss aşamaları ve
  yetenekler yalnızca host için değil, tüm oyuncular için senkronize çalışır.
- **Derleme:** `dotnet build -c Release`. Oyun başka bir klasördeyse `-p:MuckDir="..."` ekleyin.
