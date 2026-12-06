# Muck Ascendant 3.5.0 - Bugfix & Multiplayer Sync

> **Naming note:** this document has been updated to the names used since 4.0.0. The DLL is `MuckAscendant.dll`,
> the settings file is `MuckAscendant.cfg`, the embedded model bundle is `ascendantbundle` and every item uses its
> English in-game name. See the README for upgrading from 3.x.

3.5.0 adds no new content. It makes every feature work the same for the host and for connected players, and fixes the
problems below; everything else in this document (3.0.0) still applies. A release-ready summary is in
[PATCH_NOTES_3.5.0.md](PATCH_NOTES_3.5.0.md).

## Multiplayer synchronization

- **Chest choice for connected players:** before, only the host got the three-card window; everyone else silently got
  a random powerup. Now the host rolls three distinct powerups with the chest's own tier weights and sends them only
  to the player who opened it (`ChestOffer`). The player's pick comes back (`ChestPick`) and the host drops that
  powerup at the chest, where the game's own item sync hands it out. 60 s to answer; closing the window, no answer
  or leaving makes the host drop one of the three offered cards at random. Up to 4 choices per player can be
  open; further chests give the random powerup. The player's side queues offers and shows them one after the other.
- **Handshake:** each player sends `Hello` (protocol 2 and mod version) when the match starts. The host logs
  `<name> joined with Muck Ascendant 3.5.0 (protocol 2)` and warns about a version mismatch. A player that has not
  announced protocol 2 gets the game's random chest powerup instead of a window it could not answer. A new player in
  a slot is not trusted with the previous player's hello.
- **Resync:** on `Hello` the host resends the mini-boss shrines that are still unused and the Astral Crystal nodes that
  are still standing (with their current durability). Both are idempotent, so nothing is built twice.
- **Targeted sends:** `ModNet.SendTo` reaches one player; broadcasts are sent per player and skip empty slots, so one
  player who just left no longer breaks a broadcast for everyone else.
- **Host-authoritative raid immunity:** hits reported by any player during the Void Sovereign's intro or half-health
  transition are ignored on the host (`ServerHandle.PlayerDamageMob` guard). Before, only the hitting player's game
  checked this.
- **Void Sigil from a connected player:** a summon point more than 60 m from where the host sees that player is
  replaced by the player's real position.
- **Pickups:** a late pickup of an item that is already gone (two players, one drop) is dropped instead of throwing
  inside the game's packet loop (`ServerHandle.ItemPickedUp` guard).
- **Disconnects:** the progression scaler no longer throws every second after a player leaves (empty slot); an open
  chest choice of a player who left is paid out at once.

### Network hardening

- Packet ids 9001 (to players) and 9002 (to the host). The game's own ids end at 58.
- Every mod message is read through `Core/NetRead.cs`: length, ranges, finite numbers within +-5000 m, known enum
  values and string lengths are checked before anything is created. A bad message raises `NetFormatException`, is
  dropped with a warning (at most 3 per kind, then one summary line) and never stops the game's packet loop.
- Messages from an empty slot, and chest answers from anyone but the player the choice was offered to, are ignored.
- Per-player, per-message rate limits (token bucket): ability effects 60/s, chest answers 4/s, charm requests 2/s,
  everything else 1/s, each with a small burst.
- Boss attack areas: at most 384 per player; one that throws is removed without stopping the others.
- Charm requests are checked to be charms; effect relays carry the id of the player who caused them.

### Tested for 3.5.0

A temporary automatic tester (`QA_AutoTester`, removed again before the release build) started a real Steam lobby and
match in the installed game and simulated a second player: a real `Server.clients` slot whose outgoing Steam packets
were captured instead of sent, and whose answers were fed into the host's real packet handlers.
Result: **90 checks passed, 0 failed, 0 exceptions, 0 mod errors.**

| Area | Checked |
|---|---|
| Serialization | Round trips of every value type and of the chest offer; truncated, NaN, infinite, out-of-world, over-long and unknown values rejected |
| Handlers | 20 malformed messages (both directions) rejected, valid ones accepted, no handler threw |
| Host chest | Window with 3 distinct non-charm cards, nothing dropped before the choice, the chosen card dropped at the chest |
| Connected player's chest | Unannounced player gets the random powerup; after `Hello` an offer is sent, the same bytes open the window with the same cards, the answer reaches the host, the chosen card drops at the chest |
| Chest edge cases | Repeated, foreign and invalid answers; timeout; player leaving; queue of two offers; unknown powerup id |
| Resync | The 4 unused shrines resent to the new player and not built twice |
| Limits | 281 of 400 flooded effect messages dropped; message from an empty slot ignored; late pickup does not throw |
| Raid boss | Hits during intro and transition ignored by the host, hits in phase 1 and 2 applied; Arriving, Intro, Combat, Transition, Enraged and Fallen reached the second player |
| Final build | `Harmony: 37 patch classes applied, 0 failed.` in the installed game |

**Still not tested:** two real computers over Steam (latency, packet loss, a real second game instance).

## Bug fixes

- **Mini-boss shrines:** a shrine can only summon once, even if two requests reach the host in the same moment;
  holding the interact key no longer spams requests; the boss appears on the ground in front of the stone instead of
  inside, on top of or under it; the stone itself is settled onto the terrain; each shrine copies the statue of its
  own monster (sorted, so every player builds the same one); shrine messages that arrive while a player is still
  loading are built once the world exists instead of being lost; a duplicate message no longer creates a second stone.
- **Boss spawns:** every archetype spawn is snapped to the ground; a killed archetype can no longer drop its loot twice.
- **Choice window:** pressing 1/2/3 to pick a card no longer also switches the hotbar slot. Before, this made the
  Void Heart window close without giving a charm. The heart is now taken from the inventory even if it is no longer in
  hand. Chest cards roll their tier with the chest's own white/blue/gold weights. A window left open when the match
  ends no longer keeps the game frozen. A second chest opened while the window is open gives the normal random powerup.
- **Loot:** one drop-table line can produce at most 3 stacks after all multipliers; the progression bonus on archetype
  drops is capped at x2; the Void Sovereign drops one Void Heart per living player (was players + 1); ordinary-enemy
  Voidium no longer stacks on top of the archetypes' own Voidium lines; drops with an unregistered item id are skipped.
- **Armor slots:** the helmet/torso/pants/boots silhouettes are now hidden while a piece is equipped. The 3.0.0 fix
  changed the wrong image, so the silhouette showed around the Astral icons.
- **Cooldowns:** a timer can no longer wait longer than its own duration, invalid values are ignored, timers reset
  when a match ends, and a Rift Dash interrupted by death is cancelled.
- **Stability:** every Harmony patch body is wrapped in a null-checked try/catch that logs once and lets the game's
  own method run. A game error during world loading (objects that are not on the ground hitting themselves before the
  player exists) is filtered out.

# Muck Ascendant 3.0.0 - End-Game & Boss Overhaul

The plugin GUID, plugin name and assembly name were unchanged in 3.0.0; they were renamed in 4.0.0.
The version went from 2.0.0 to 3.0.0. The original 2.0.0 sources are kept in a local backup that is not part of this repository.

## 1. Install

1. Build: `dotnet build -c Release`
   (game in another folder: add `-p:MuckDir="D:\SteamLibrary\steamapps\common\Muck"`).
2. Copy `bin\Release\netstandard2.0\MuckAscendant.dll` to `Muck\BepInEx\plugins\` and overwrite the old file.
   **This was not done for you:** your installed game still has the old version.
3. Start the game once. It creates `Muck\BepInEx\config\MuckAscendant.cfg`.

`ascendantbundle` is embedded in the DLL, so no other file is needed.

**Multiplayer:** every player needs this same DLL. Config entries marked `[All]` must also be equal for everyone.

## 2. What was tested, and what was not

Tested in an isolated copy of the game (real game code, single player, automatic scenarios with screenshots):

| Area | Result |
|---|---|
| Harmony patches | 33 patch classes applied, 0 failed |
| Recipes | All 17 crafted through the game's own crafting code with exactly the listed ingredients |
| Smelting | Astral Crystal and Voidium Shard smelted in a real furnace |
| Weapons, set bonus, charms | Damage, cooldowns, shield, revive, lifesteal, speed and charm choice checked |
| Omni-Tool | Damages Astral Crystal and dark oak |
| Mini-bosses | All 4 spawned, used every ability, died and dropped loot |
| Raid boss | Sigil, ritual, immune intro, phase 1, transition, enrage, Voidlings, loot, natural arrival at night |
| Lifecycle | Left to the menu in the middle of the raid fight, then played a second match without leftovers |
| Performance | Idle garbage per frame is the same as without the mod's systems (about 0.8 KB). About 138 fps during a fight with 5 archetypes (141 idle) |

**Not tested:**

- **Multiplayer with two real computers.** Everything is synchronised by design, but only the host's side was exercised.
  (3.5.0 added a simulated second player; see the 3.5.0 section above.)
- **Pressing the real mouse and F8 keys.** The tests called the code behind them directly.
- **Balance over a full 12+ day run.** Numbers come from single fights at set days. Use the config to adjust.
- **Sound.** It ran muted, so volumes and pitches were chosen without listening.

## 3. Architecture

| Folder | Content |
|---|---|
| `Core/` | Plugin entry, log, config, match lifecycle (`Session`), network messages (`ModNet`, `NetRead`), guards for the game's own packet handlers (`VanillaGuards`), asset bundle loader, patch runner, cached game references |
| `Items/` | Item registry and recipes, legendary tools, gems, Phasium, Astral tier, charms, procedural models and icons |
| `Bosses/` | Archetype definitions, spawner, AI brains, hazards, drop tables, shrines, schedules, raid boss |
| `WorldGen/` | Structure multipliers, Astral Crystal starfall |
| `UI/` | HUD canvas, banners, boss bar, cooldown row, floating text, powerup choice window and chest choice routing (`ChestChoices`), armor slot fix |
| `Systems/` | Abilities, projectiles, combat hooks, set bonuses, status effects, cooldowns, scaler, particles, sound, test tools |

Principles:

- **Patches are isolated.** If a game update breaks one patch, the log names it and everything else keeps working.
- **The host decides, every client simulates.** Boss attacks are announced by the host. Each client shows them and checks only its own player, so you are hit only by what you see.
- **State is per match.** Everything resets when a match starts or ends.
- **Pools.** Particles, rings, lights, sounds and floating texts are reused, not created per hit.

### Bugs fixed from 2.0.0

- **Armor slots:** the grey silhouette no longer shows through equipped armor.
- **Titan Cleaver Axe:** it was based on a hidden joke item and dealt 45 damage. It now deals the intended 120.
- **Missing recipes:** axe and pickaxe recipes did not appear at the anvil.
- **Bundle loading:** a missing, empty or damaged bundle no longer breaks the mod. Simple replacement models are used.
- **Second match:** static data from the first match no longer leaks into the next one.
- **Phasium:** the set bonus now also counts in the host's damage calculation (62 armor in total).
- **Gem names:** they are now plain ASCII (Crimson Core, Frost Soul Crystal, Infernal Essence). The game's font has no glyphs for accented letters and showed boxes.

## 4. New items

### Resources

| Item | Source |
|---|---|
| Astral Crystal | Falls from the sky each morning from day 7 (4 per day, marked by a light beam). 4-8 per node. Needs an Adamantite Pickaxe, Starbreaker Pickaxe or Omni-Tool |
| Voidium Shard | Mini-bosses (3-7), crystal nodes (50%: 1-2), ordinary enemies from day 7 (6%), raid boss (8-14) |
| Shadow Essence | Shadow Assassin |
| Void Heart | Raid boss: one per living player, plus one |

### Smelting (furnace) and crafting (anvil)

| Result | Needs |
|---|---|
| Astral Bar | 1 Astral Crystal (smelt) |
| Voidium Bar | 1 Voidium Shard (smelt) |
| Phasium Bar | 1 Obamium bar + 1 Chunkium bar |
| **Astral Alloy** | 2 Astral Bar + 1 Voidium Bar + 1 Phasium Bar |
| Astral Helmet / Chestplate / Pants / Boots | 4 / 7 / 6 / 3 Astral Alloy |
| Astral Cleaver | 6 Astral Alloy + 1 Crimson Core + 20 Dark Oak Wood |
| Voidstorm Scepter | 5 Astral Alloy + 3 Voidium Bar + 1 Frost Soul Crystal + 1 Infernal Essence |
| Astral Omni-Tool | 5 Astral Alloy + 1 Adamantite Axe + 1 Adamantite Pickaxe |
| Void Sigil | 3 Voidium Bar + 1 Shadow Essence + 5 Phasium Bar |
| Phasium Helmet / Chestplate / Pants / Boots | 5 / 10 / 8 / 4 Phasium Bar |
| Soulrender Katana | 10 Ruby + 25 Dark Oak Wood + 1 Frost Soul Crystal |
| Titan Cleaver Axe | 10 Ruby + 25 Dark Oak Wood + 1 Infernal Essence |
| Starbreaker Pickaxe | 10 Ruby + 25 Dark Oak Wood + 1 Crimson Core |

### Astral armor (12 / 25 / 20 / 10 = 67 armor)

Full set bonus:

- **Astral Aegis:** a hit triggers a 60-point shield for 6 seconds, which already absorbs that hit, and a blast around you (150 damage, 9 m). Cooldown 14 s.
- **Astral Surge:** critical hits heal 3% of their damage (up to 25) and give +30% speed for 3 s.

### Legendary weapons

| Weapon | Attack | Right-click | Cooldown |
|---|---|---|---|
| Astral Cleaver | 180 damage, long reach | **Energy Wave:** a wide wave (260) through every enemy in front of you | 7 s |
| Voidstorm Scepter | Void bolts, 110 damage, hits up to 3 enemies in a line | **Chain Lightning:** an orb that jumps between up to 6 enemies (240, 12% less per jump) | 11 s |
| Eclipse Blade (raid boss only) | 210 damage, fast | **Rift Dash:** 16 m dash through enemies (330), you cannot be hurt | 6 s |

Ability damage grows with your strength powerups, can be critical and ignores physical resistance.
The cooldown row is at the bottom centre of the screen.

**Astral Omni-Tool:** harvests every ore and every tree (130 resource damage).

### Charms

They come from the Void Heart (right-click it, pick one of three). Mini-bosses also have a 15% chance to drop one.

| Charm | Effect | More than one |
|---|---|---|
| Phoenix Ember | A killing blow leaves you at 35% health and sets off a fire nova (300 damage, 12 m). Recharge 180 s | 15% shorter recharge each |
| Void Siphon | Kills heal 5% of maximum health and shorten all cooldowns by 1 s | +2% and +0.5 s each, at most 3 s |
| Starlight Prism | Critical hits send a star to a nearby enemy for 40% of the damage (20% if the target is alone) | +10% each |

## 5. Bosses

### Mini-bosses

They appear from beacon-lit shrines (one per type, single use), in raids on day 10 and every 5 days after, and with a 15% chance per night from day 8.
Coloured circles mark where an attack will land.

| Boss | Abilities | Unique drops |
|---|---|---|
| **Inferno Lord** | Meteor volley that leaves fire, fireball fans, a line of burning ground | Infernal Essence, coal, Obamium bars, Phoenix Ember |
| **Frost Warden** | Frost shockwave (slows you, **jump over it**), line of ice spikes. Weapon hits deal only 50%, abilities deal full damage | Frost Soul Crystal, Mithril and Adamantite bars, Starlight Prism |
| **Shadow Assassin** | Blinks behind you and strikes 4-6 times, triple blink, dagger fans. Slow for a moment after a combo | Shadow Essence, rubies, most coins, Void Siphon |
| **Ancient Colossus** | Ground slam that throws you far, tremor ring (**jump**), thrown boulders. Weapon hits deal 80% | Crimson Core, Chunkium and Obamium bars, any charm |

All of them also drop Voidium Shards and coins. Most attack more heavily when their health is low.

### Raid boss: Void Sovereign

- **How it comes:** use a Void Sigil (right-click), or wait for the night of day 12 and every 10 days after. A warning appears that morning.
- **Intro:** 4.5 s ritual with lightning, banner, then the boss. It is immune for a moment.
- **Phase 1:** void shot barrage, jumpable void nova, starfall, plus the Guardian's own melee, laser and lightning.
- **Transition at 50% health:** immune for 3.5 s while it charges a large explosion. Get away from it.
- **Phase 2, enraged:** attacks 65% faster. New attacks: void zones that slow and hurt, blink strikes, shot spiral. Summons Voidlings every 20 s (at most 5 alive).
- **No escape:** if you stay far away it teleports to you.
- **Health:** 8 times a Guardian of that day, +50% for each extra player.
- **Loot:** Eclipse Blade, Void Hearts, 10-20 Astral Crystals, 8-14 Voidium Shards, 250-400 coins and a powerup.

## 6. Progression scaling

This is added on top of the game's own difficulty curve and calculated by the host once per second.

| | per day after day 6 | per gear tier above 2 | limit |
|---|---|---|---|
| Enemy health | +2% | +6% | x2 |
| Enemy damage | +1% | +3% | x1.5 |
| Loot amount | +2% | +8% | x2 |

Gear tier (0-6) is the average of armor and best weapon held, over all living players. Astral armor with a legendary weapon is tier 6.
Example: day 14 at tier 6 gives health x1.40, damage x1.20, loot x1.48. Animals are not scaled.

## 7. Config: `BepInEx/config/MuckAscendant.cfg`

Every entry is explained in the file itself. `[Host]` means only the host's value counts, `[All]` means everyone needs the same value.

| Section | What you can change |
|---|---|
| 1 - General | Recipe unlocking, powerup choice on chests, verbose log |
| 2 - World Generation | Number of boss shrines, battle shrines and loot chests |
| 3 - Astral Ore | First day, crystals per day, rarity, maximum, durability, yield, Voidium chance |
| 4 - Mini-Bosses | Shrines, raid days, night chance, health, damage, ability pace, size |
| 5 - Raid Boss | Natural arrival, days, health, damage, enrage threshold and speed, minions |
| 6 - Progression Scaling | All values from the table above |
| 7 - Legendary Gear | Every cooldown, ability damage, Aegis, Surge, Phoenix |
| 8 - Audio and Visuals | HUD, texts, banners, particles, volume, screen shake |
| 9 - Developer Tools | Test panel on/off (**off by default**) and its key |

## 8. How to test it in the game

1. In `MuckAscendant.cfg` set `Enabled = true` under `[9 - Developer Tools]`. Start a single-player game.
2. Press **F8**, or type `/ascendant_debug` in chat. The panel shows the current multipliers.
   Chat also accepts `/ascendant_debug boss frost`, `gear`, `day 12` and `info`.
3. **Gear:** press *Astral set* and *Legendaries*, close the panel and equip the armor. Check the armor slots and the "ASTRAL SET COMPLETE" text.
4. **Abilities:** hold each weapon and right-click. Watch the cooldown row at the bottom.
5. **Set bonus:** press *Voidling* and let it hit you. The shield bursts.
6. **Crafting:** press *Materials*, open an anvil and craft. Put Astral Crystals and coal into a furnace (place it on flat ground: the game itself removes stations that do not stand properly).
7. **Ore:** press *Starfall*, follow a light beam and mine the crystal.
8. **Mini-bosses:** press each name. Jump over the rings and leave the circles.
9. **Raid boss:** press *Void Sovereign*. Use *Raid boss -25%* twice to reach phase 2.
10. **Charms:** hold a Void Heart, right-click and choose.
11. **Days:** *Day 12* and then *Night* triggers the natural arrival.

The panel works for the host only. Day changes made with it do not count towards your "longest survived" statistic, but kills and pickups do count as normal.
Switch `Enabled` back to `false` when you are done.

If something looks wrong, check `BepInEx/LogOutput.log`. A healthy start shows `Harmony: 37 patch classes applied, 0 failed.` (3.0.0: 33.)
