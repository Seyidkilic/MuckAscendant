# Muck Ascendant v3.5.0 — Bugfix & Multiplayer Sync

> **Naming note:** this document has been updated to the names used since 4.0.0. The DLL is `MuckAscendant.dll`,
> the settings file is `MuckAscendant.cfg`, the embedded model bundle is `ascendantbundle` and every item uses its
> English in-game name. See the README for upgrading from 3.x.

> **Release type:** stability and multiplayer · **New content:** none · **New config entries:** none
> **Requires:** BepInEx 5.4.23.2 (x64) · **Lobby:** every player needs v3.5.0 · **Mod protocol:** 2

v3.0.0 was built and tested from the host's point of view. In a real lobby that showed: connected players silently got
a random powerup instead of the three-card chest choice, a player leaving made the host throw an exception every
second, a lagging player could hurt the Void Sovereign while it was immune, players who were still loading never saw
some shrines and crystals, and the mod trusted every network message it received.

v3.5.0 fixes all of that and makes the host the single authority for every multiplayer decision. The chest choice,
shrines, boss phases, abilities and loot now work and stay in sync for every player, not only the host.

---

## Contents

- [At a glance](#at-a-glance)
- [Upgrade and compatibility](#upgrade-and-compatibility)
- [1. Chest powerup choice for every player](#1-chest-powerup-choice-for-every-player)
- [2. Handshake](#2-handshake)
- [3. Disconnects: no more exception loop in the progression scaler](#3-disconnects-no-more-exception-loop-in-the-progression-scaler)
- [4. Void Sovereign: immunity enforced by the host](#4-void-sovereign-immunity-enforced-by-the-host)
- [5. Players who load late: shrine and Astral Crystal resync](#5-players-who-load-late-shrine-and-astral-crystal-resync)
- [6. Two players, one drop (VanillaGuards)](#6-two-players-one-drop-vanillaguards)
- [7. Network hardening](#7-network-hardening)
- [8. Mini-boss shrines](#8-mini-boss-shrines)
- [9. Chests, charms and the choice window](#9-chests-charms-and-the-choice-window)
- [10. Loot and balance caps](#10-loot-and-balance-caps)
- [11. Armor UI and cooldowns](#11-armor-ui-and-cooldowns)
- [12. Stability](#12-stability)
- [Quality assurance: 90 of 90 checks passed](#quality-assurance-90-of-90-checks-passed)
- [Install](#install)
- [Reporting problems](#reporting-problems)

---

## At a glance

| Area | v3.0.0 | v3.5.0 |
|---|---|---|
| Chest choice | Host only; connected players silently got a random powerup | Every player picks on their own screen; host-authoritative, paid out exactly once |
| Player leaves mid-match | Host threw a `NullReferenceException` every second; scaling froze | Empty slots are skipped everywhere; open chest choices of the leaver are paid out |
| Void Sovereign immunity | Checked only on the attacking player's game | Enforced on the host; hits during intro and transition are dropped |
| Late or loading players | Missed shrines and crystals announced before their world existed | Buffered while loading, resent after the handshake, never built twice |
| Same drop, two players | Exception inside the host's packet handling | Late pickup dropped; nothing lost, nothing doubled |
| Incoming mod messages | Read raw, no limits | Length, range, world-bounds and enum checks; per-player rate limits |
| Harmony patches | An exception could break the game's own method | Each patch body isolated; the game's method keeps running |

---

## Upgrade and compatibility

1. Replace the mod DLL in `BepInEx/plugins/`. Your settings file and existing worlds keep working; there are no new
   config entries.
2. **Everyone in the lobby needs v3.5.0.** Config entries marked `[All]` must still match.

Mixed versions are not supported, but they degrade instead of breaking:

| Host | Connected player | Result |
|---|---|---|
| 3.5.0 | 3.5.0 | Full feature set. |
| 3.5.0 | 3.0.0 | The old game never sends the handshake, so the host treats it as "protocol 0": its chests give the game's normal random powerup (never a window it could not answer) and it gets no resync. Everything else behaves as in 3.0.0. |
| 3.0.0 | 3.5.0 | The old host does not know the handshake message; it logs `Unknown mod message 11` and ignores it. Chests stay random for connected players, as in 3.0.0. |

---

## 1. Chest powerup choice for every player

### What changed

Before, only the host could pick one of three powerups from a loot chest. Now the player who opens a chest gets the
three-card window (`Choose a Powerup`) on their own screen, wherever they are in the lobby.

### Root cause

The choice was started in a Harmony prefix on `LootContainerInteract.ServerExecute`, which only runs on the host. The
prefix opened the host's own local window and stepped aside whenever `fromClient` was not the host, so the game's
vanilla `ServerExecute` dropped a random powerup for everybody else. There was no network message that could carry
three cards to another machine, or carry the answer back.

### How it works now

1. A player opens a chest. The game routes the interaction to the host (`LootContainerInteract.ServerExecute`).
2. The host rolls **three distinct, non-charm powerups** with that chest's own white/blue/gold weights
   (`ItemManager.GetRandomPowerup(chest.white, chest.blue, chest.gold)`, up to 24 attempts; a chest without weights
   falls back to any distinct non-charm powerup). The offer (id, the owner's `Player` object, the three powerup ids,
   chest position and deadline) is stored **on the host only**. Nothing is dropped yet.
3. The host sends `ChestOffer` (mod message 12) **to that player only** (`ModNet.SendTo`), inside the mod's to-player
   packet **9001**.
4. The player's game checks the offer, maps the ids to its own powerups and opens the window.
5. The answer, `ChestPick` (mod message 13: offer id and card index, or `-1` for "no choice"), goes back inside the
   mod's to-host packet **9002**.
6. The host checks the answer and drops the chosen powerup at the chest with the game's own
   `DropPowerupAtPosition` / `ServerSend.DropPowerupAtPosition`. Every player sees the same orb, and the game's normal
   pickup sync hands it out.

**About the 9001/9002 bridge:** these are the mod's two packet ids (unchanged since 3.0.0), registered next to the
game's handlers in `LocalClient.packetHandlers` and `Server.PacketHandlers`. The game's own packet ids are all below
100, so they can never collide. Inside each packet the first value is the mod's message type; types are append-only,
so older messages keep their numbers (`Hello` = 11, `ChestOffer` = 12, `ChestPick` = 13).

### Closing the window, Escape and the queue

- While the window is open it owns the input (`ModalLock`): Escape, Tab, map and interact are blocked, so the pause
  menu or the inventory cannot open underneath it. Escape therefore does **not** dismiss the window; it closes through
  a choice, the timeout or the end of the match.
- In multiplayer the world keeps running while the window is open (only single player pauses), which is why every
  offer has a deadline.
- Any close without a choice (timeout, match ended, window cancelled) immediately sends `-1` to the host. The host
  never waits for an answer that cannot come.
- Several chests in a row are **queued on the player's side** (up to 4 waiting) and shown one after the other. If the
  Void Heart window is open, the chest offer waits behind it. An offer that expires while still queued is answered
  with `-1` without being shown.
- The host accepts **at most 4 open offers per player**. A fifth chest while four are open gives the game's random
  powerup.
- The host's own chests use the local window as before. A second chest opened while the host's window is open gives
  the normal random powerup.

### Timeout and disconnect fallback

- The player has **60 seconds**. Then the window closes itself and answers `-1`.
- The host waits **75 seconds**: 15 seconds of grace for an answer that is still on its way. Offers are checked every
  0.5 seconds.
- When the deadline passes, or the slot no longer holds the player the offer was made to (left, kicked, or a new
  player took the slot), the host drops **one of the three offered cards** at random at the chest.
- An offer is removed from the host's table *before* it is paid out, and offer ids are never reused, not even across
  matches. A late, repeated or replayed answer finds no offer and is ignored.

### What this prevents

- **A paid chest that gives nothing:** the player closed the window, timed out, alt-tabbed, crashed or disconnected.
- **A chest that pays twice:** a double answer, an answer that arrives after the timeout payout, a repeated packet.
- **Answering someone else's chest:** an answer from any other slot is rejected as a malformed message.
- **Invalid answers:** only card indexes `-1..2` are accepted; a powerup id the player's game does not know (another
  version) makes that player answer `-1` at once, and the host picks.
- **A stuck offer:** a malformed offer whose id could still be read is answered with `-1` immediately, so the host
  settles it instead of waiting 75 seconds.
- **A window that can never be answered:** a player whose mod has not announced protocol 2 (older version, or still
  loading) gets the game's random powerup instead.

---

## 2. Handshake

- **What:** when a match starts, each player's game sends `Hello` (mod message 11) once, with protocol `2` and its mod
  version. The host logs `<name> joined with Muck Ascendant 3.5.0 (protocol 2)` and warns when the versions differ.
- **Why it was needed:** in 3.0.0 the host had no way to know what a player's copy of the mod could handle, so any new
  message type could reach a game that does not understand it. The chest choice and the resync are only used with
  players that have announced protocol 2.
- **Slot reuse:** the handshake is bound to the player object, not only the slot number. A new player who takes over a
  slot is not trusted with the previous player's handshake and must announce itself again.

---

## 3. Disconnects: no more exception loop in the progression scaler

### Root cause

When a player leaves in the middle of a match, `Server.clients` keeps the slot's key while the slot itself is empty
(a null `Client`, or a `Client` without a `player`), and the leaver can still be listed in `GameManager.players`. The
progression scaler runs on the host once per second. Its `AverageTier()` looked the player up with
`Server.clients.TryGetValue(...)`, which succeeds for that stale key, and then read `client.player`, which threw a
`NullReferenceException`.

### What it caused in 3.0.0

- The exception came from `Recalculate()` *before* the new health, damage and loot multipliers were assigned. From the
  moment one player left, the multipliers **froze** at their last value for the rest of the match: passing days and
  gear upgrades no longer changed difficulty or loot.
- A full stack trace was written **every second** (about 3,600 per hour), which made `LogOutput.log` grow without
  limit and buried every other error.

### Fix

- `GameManager.players`, `Server.clients` and the slot's `Client` are null-checked; a slot without a connected player
  is skipped, so the average is taken over the players who are really there.
- Across the mod, `ModNet.PlayerOf(id)` is now the single "is this slot really connected?" check. Broadcasts, chest
  offers, the pickup guard and the rate limiter all use it.
- **Broadcasts:** 3.0.0 handed every broadcast to the game's `SendTCPDataToAll`, one loop over all slots. If the send
  to a slot that had just emptied threw, the loop ended there: the players after it missed that message (a shrine, a
  boss attack, a phase change) while the host had already applied it. Now the host sends to each connected player
  separately, skips empty slots, and a failed send only costs that one player their copy.
- An open chest choice of a player who left is paid out at the chest within 0.5 seconds (see section 1).

---

## 4. Void Sovereign: immunity enforced by the host

### Root cause

In Muck the attacking player's game decides that a hit landed and sends `PlayerDamageMob` to the host, which applies
it. In 3.0.0 the Void Sovereign's immunity during its intro and its half-health transition was a `HitableMob.Hit`
prefix that set the damage to 0, but only on the **attacker's own game**, and only once that game had learned the
boss was immune. The phase change (`BossState`) reaches each player with their own latency. A hit sent inside that
window, or by a player whose game missed the message, was applied on the host in full.

### What it caused in 3.0.0

The boss lost health while every player saw `IMMUNE`. The transition at 50% health (3.5 seconds while it charges its
explosion) could be used to cut into its phase-2 health before the enraged phase even began, so the fight's pacing
depended on each player's ping.

### Fix

- A Harmony prefix on `ServerHandle.PlayerDamageMob`. While the raid is in **Intro** or **Transition**, the host peeks
  at the mob id in the packet; if it is the Void Sovereign, the hit is dropped.
- The peek restores the packet's read position in a `finally` block, so the game always reads the packet from the
  start. Hits on any other monster, and hits on the boss in phase 1 and phase 2, are untouched.
- If the guard itself fails, it logs the error and lets the game's handler run (fail-open), so it can never block
  normal combat.

### Related

- **Void Sigil from a connected player:** if the reported summon point is more than 60 m from where the host sees that
  player (lag, or a bad message), the boss is summoned at the player's real position.
- Boss phases and health bar, boss attacks (ground circles, rings, projectiles), mini-boss blinks and the effects of
  Energy Wave, Chain Lightning, void bolts, Rift Dash, Astral Aegis, Phoenix Ember, Starlight Prism and Void Siphon are
  validated before they are shown. Effects are relayed with the id of the player who caused them, so that player does
  not see them twice.

---

## 5. Players who load late: shrine and Astral Crystal resync

### Root cause

In 3.0.0 mini-boss shrines and Astral Crystal nodes were announced **exactly once**, by broadcast, at the moment they
were created (shrines during world generation, crystal nodes at each morning's starfall). A player whose game was
still loading at that moment had no `ResourceManager` yet: the shrine build failed with "could not be built" and the
message was gone for good. That player never saw the object, although it existed on the host and for everyone else.

### Fix

- **Buffer while loading:** a shrine message that arrives before the player's world exists is kept and built as soon
  as the world is ready, instead of being lost.
- **Resync after the handshake:** the host remembers every shrine and crystal node it announced. When a player's
  `Hello` arrives, the host sends that player only:
  - shrines whose object still exists and which are **not in use**. A shrine counts as used from the moment the host
    accepts the summon, although the stone only vanishes 1.3 seconds later, so a shrine in the middle of a summon is
    not resent and cannot reappear for the late player;
  - crystal nodes that are still standing (`hp > 0`), with their **current** durability, flagged to be built at once
    without replaying the falling-star animation.
- **Idempotent building:** if an object with that network id is already registered, the message is ignored. A resend,
  a duplicate or a message that arrives twice cannot create a second stone or node.
- **Validation:** shrine ids must be inside the shrines' reserved range (1,500,000 to 1,500,099) and the type must be
  one of the four mini-bosses; crystal node ids, durability and delay are range-checked.

### What this prevents

- Invisible shrines and crystals for players who loaded slowly or announced themselves late.
- Two objects competing for one network id (a duplicate stone or node that cannot be used or mined correctly).
- A used shrine reappearing, or a half-mined crystal coming back at full durability, on one player's game.

---

## 6. Two players, one drop (VanillaGuards)

### Root cause

When two players walk over the same item, both games send `ItemPickedUp`. The host handles the first one, removes the
item from `ItemManager.list` and tells everyone. The second request then refers to an object id that no longer
exists, and the game's own `ServerHandle.ItemPickedUp` threw inside the host's packet handling. The mod makes this
race much more common: boss loot, more chests and crystal drops put more items on the ground near several players.

### Fix

- A guard in front of `ServerHandle.ItemPickedUp` peeks at the object id (and restores the packet's read position).
  If the item is already gone, or the request comes from a slot with no connected player, the request is dropped with
  a debug note instead of throwing.
- The first player keeps the item and the second never received it: **nothing is lost and nothing is duplicated.**
- If the guard itself fails, the game's handler runs as before.

### Also guarded: `ServerHandle.PlayerHitObject`

While a match is still loading, objects that are not standing on the ground hit themselves. The host then looked up
the attacking player (not spawned yet), or a `Hitable` on the registered root object when it sits on a child, threw,
and the object retried every second. Those hits are now dropped.

---

## 7. Network hardening

### Length and value checks (`Core/NetRead.cs`)

**Root cause:** 3.0.0 handlers read values raw (`packet.ReadInt()`, `ReadVector3()`) and cast numbers straight to
enum types. A short message threw halfway through reading; a NaN, infinite or far-off coordinate went straight into
object creation, transforms and physics; an unknown type value (a newer version in the lobby) was used blindly; and
an absurd radius or duration in a boss attack could cover the whole island for minutes.

**Now every value of every mod message is checked before anything is created:**

- **Length:** enough unread bytes must be present before each read (4 for numbers, 1 for flags, 12 for vectors).
  Strings must have a length prefix between 0 and their limit and may not be longer than the bytes left (the version
  string is at most 32 characters).
- **Ranges:** every number has a range, for example boss attack radius 0–200 m and duration 0–60 s, chest answer time
  5–600 s, card index `-1..2`. NaN and infinity are always rejected.
- **World bounds:** positions must be finite and within **±5,000 m** on every axis (the island is about 2.5 km wide);
  motion vectors within ±1,000.
- **Types:** boss, attack, effect and raid-phase values must be known values.

A failed check raises `NetFormatException`: the whole message is discarded, counted (`ModNet.Rejected`) and logged at
most three times per message kind, followed by a single "keeps happening" line. Any other exception inside a handler
is caught and counted (`ModNet.Failed`). Neither can reach the game's own packet loop.

### Sender checks

- Messages to the host from a slot with no connected player are ignored.
- Chest answers are accepted only from the player the offer was made to.
- Unknown message types are rejected with a hint about a different mod version in the lobby.
- Charm requests from a Void Heart are range-checked and must name a charm; anything else is counted as a rejected
  message.

### Per-player rate limits

**Root cause:** 3.0.0 accepted requests at any rate. Ability effects are relayed by the host to every player, so each
message one player sent was multiplied by the size of the lobby. A buggy or modified client could flood every
player's connection and frame time.

**Now** each player has a token bucket per message type (measured in real time, unaffected by pauses):

| Message | Sustained | Burst |
|---|---|---|
| Ability effects | 60 / s | 120 |
| Chest answers | 4 / s | 12 |
| Charm requests | 2 / s | 4 |
| Everything else (handshake, Void Sigil summon, …) | 1 / s | 4 |

The host's own requests are not limited. In testing, 281 of 400 flooded messages were dropped while normal play was
unaffected.

### Boss attack areas

- Each player simulates at most **384** attack areas at once, far above any real fight. Attacks announced while a
  player is still loading, or after the match ended for them, are ignored.
- Each area is updated on its own. In 3.0.0 one broken area threw every frame and stopped every area after it from
  being simulated, including their damage checks. Now the broken one is removed and logged, and the others keep
  running.

---

## 8. Mini-boss shrines

- **Summons only once.** *Root cause:* the "used" flag was set in `AllExecute`, which reaches the host after
  `ServerExecute`. Two players using the stone in the same moment both passed the check and summoned two bosses. The
  host now keeps its own flag, set in `ServerExecute`.
- **No request spam.** *Root cause:* holding the interact key sent one request per frame until the host answered. Now
  there is a 0.75-second cooldown and no request at all once the shrine is used.
- **The boss appears on the ground in front of the stone.** *Root cause:* it was spawned at the stone's own position,
  so it could end up inside the collider, on top of the stone or under the terrain. Now it uses a free spawn point
  5–9 m around the stone, or 6 m in front of it snapped to the ground.
- **The stone is settled onto the terrain.** *Root cause:* the copied prefab's pivot is not at its base and the copy
  is scaled ×1.4, so stones floated on slopes or were buried. The base is now measured and placed on the ground.
- **Each shrine shows its own monster's statue, and every player builds the same one.** *Root cause:* the first shrine
  prefab found was used, and the search order is not guaranteed to be the same on every machine. The prefab whose boss
  matches the mini-boss is now preferred, sorted by name.
- The copied vanilla `ShrineBoss` component is removed, so it can no longer answer the interaction instead of the
  mini-boss shrine.
- A shrine message that arrives while a player is loading is built once their world exists; a duplicate message no
  longer creates a second stone (see section 5).
- Every archetype spawn is snapped to the ground.

---

## 9. Chests, charms and the choice window

- **Pressing 1/2/3 no longer also switches the hotbar.** *Root cause:* the game's hotbar listens to the same number
  keys and the mouse wheel. The selected slot changed under the window, the Void Heart was no longer "in hand", and the
  window closed without giving a charm. The hotbar is now paused while the window is open, and the Void Heart is taken
  from the inventory even if it is no longer in hand.
- **Chest cards use the chest's tier weights.** *Root cause:* 3.0.0 picked three powerups uniformly from the whole
  list, so a cheap chest could offer three legendary powerups.
- **A window left open when the match ends no longer freezes the game.** *Root cause:* the window kept its input lock
  (and, in single player, the paused time) after the match ended. It now cancels itself as soon as the match is over,
  and the input lock is force-released when a match starts or ends.
- **A drawing error can no longer leave a frozen game.** An exception while drawing the window would repeat every frame
  and leave the game paused without clickable buttons; it is now caught and logged.
- A choice with a powerup this game does not know is handed back to the host, which picks for you.
- Charms are registered on free powerup ids only, so they can never overwrite another powerup's id.

---

## 10. Loot and balance caps

- **One drop-table line produces at most 3 stacks** after all multipliers. *Root cause:* a large roll times the
  progression bonus was split into as many full stacks as needed, each one its own network object, which produced item
  fountains and network spikes on big kills.
- **The progression bonus on archetype drops is capped at ×2.** It used to follow the scaler's loot multiplier without
  a limit of its own. The game's own monster loot multiplier is kept between ×1 and ×10.
- **The Void Sovereign drops one Void Heart per living player** (at least 1, at most 8). Before: players + 1.
- **Voidium from ordinary enemies no longer stacks on top of the archetypes' own Voidium lines.** *Root cause:* the
  generic "ordinary enemy" Voidium drop also fired for mini-bosses and Voidlings, which already have their own lines.
- **A killed archetype can no longer drop its loot twice.** *Root cause:* two killing blows in the same moment
  reported the death twice; the loot now drops only on the first.
- **Drops with an unregistered item id are skipped** with one clear log line instead of causing an error on every
  player's game.
- Drop-table lines with a minimum larger than their maximum are corrected instead of producing odd amounts.

---

## 11. Armor UI and cooldowns

- **Armor silhouettes are hidden while a piece is equipped.** *Root cause:* the helmet, torso, pants and boots
  silhouettes are the background image of the slot itself, while the slot's `slot` field is only the hover overlay
  above it. The 3.0.0 fix swapped the overlay, so the silhouette still showed around the equipped icon, very visibly
  with the bright Astral pieces. The slot's own background is now switched to a plain inventory slot while it holds an
  item, and restored when it is emptied.
- **A cooldown can no longer wait longer than its own duration.** *Root cause:* a stale timer (a clock jump, or a timer
  started in an earlier match) could keep an ability locked for good. Invalid durations (NaN, infinite, negative) are
  ignored or clamped, and a negative "reduce cooldown" value can no longer extend one.
- **All cooldowns reset when a match ends**, not only when the next one starts.
- **A Rift Dash interrupted by death is cancelled.**

---

## 12. Stability

- **Harmony patch isolation.** *Root cause:* an exception inside a Harmony prefix or postfix propagates into the
  game's own method. In a per-frame method it repeats every frame; in a packet handler it aborts the game's own
  handling of that message. Every non-trivial patch body is now null-checked and wrapped in `try/catch`. On failure it
  logs the patch name (at most three times, then one summary line) and behaves as if the patch were not there, so the
  game's own method always runs.
- **Packet guards never change the packet.** The guards that peek at game packets restore the read position in a
  `finally` block, so the game reads every packet exactly as it would without the mod.
- **World-loading error filtered.** Objects that are not on the ground hitting themselves before the player exists no
  longer throw on the host every second (see section 6).
- **No log flooding.** Repeating network, patch and boss-attack errors are logged at most three times per kind, then
  summarized in one line.
- **Healthy start:** the log now shows `Harmony: 37 patch classes applied, 0 failed.` (3.0.0: 33.)

---

## Quality assurance: 90 of 90 checks passed

Tested in the installed game (a real Steam lobby and match) with a temporary automatic tester that simulated a second
player: a real player slot on the host whose outgoing Steam packets were captured instead of sent, and whose answers
were fed through the host's real packet handlers. The tester was removed before the release build.

**Result: 90 checks passed, 0 failed, 0 exceptions, 0 mod errors.**

| Area | Checked |
|---|---|
| Serialization | Round trips of every value type and of the chest offer; truncated, NaN, infinite, out-of-world, over-long and unknown values rejected |
| Handlers | 20 malformed messages (to players and to the host) rejected, valid ones accepted, no handler threw |
| Host chest | Window with 3 distinct non-charm cards, nothing dropped before the choice, the chosen card dropped at the chest |
| Connected player's chest | Unannounced player gets the random powerup; after the handshake the offer is sent, the same bytes open the window with the same cards, the answer reaches the host, the chosen card drops at the chest |
| Chest edge cases | Repeated, foreign and invalid answers; timeout; player leaving; queue of two offers; unknown powerup id |
| Resync | The 4 unused shrines resent to the new player and not built twice |
| Limits | 281 of 400 flooded effect messages dropped; message from an empty slot ignored; late pickup does not throw |
| Raid boss | Hits during intro and transition ignored by the host, hits in phase 1 and 2 applied; Arriving, Intro, Combat, Transition, Enraged and Fallen reached the second player |
| Release build | 0 warnings, 0 errors; `Harmony: 37 patch classes applied, 0 failed.` in the installed game |

**Not yet tested:** two real computers over Steam (real latency, packet loss and a real second game instance). The
fixes above are designed for exactly those conditions, but they have only been exercised with a simulated second
player.

---

## Install

1. Install BepInEx 5.4.23.2 (x64) into the Muck folder and start the game once.
2. Copy `MuckAscendant.dll` into `Muck/BepInEx/plugins/`, overwriting the old file.
3. Make sure every player in the lobby uses the same v3.5.0 DLL. Config entries marked `[All]` must also match.
4. Start the game and check `BepInEx/LogOutput.log` for `Harmony: 37 patch classes applied, 0 failed.`

## Reporting problems

Please report anything odd in multiplayer together with **both** players' `BepInEx/LogOutput.log`. Useful lines to
look for:

- `<name> joined with Muck Ascendant <version> (protocol <n>)`: the handshake worked; a version warning right after it
  means the lobby is mixed.
- `Chest choice <id> of player <n> got no answer`: an offer timed out or its player left, and a random card was dropped.
- `Mod message <type> from player <n> rejected` / `sends <type> too often`: a message failed validation or a rate
  limit.
- `Patch <name> failed`: a game method changed or something unexpected happened; the game's own method still ran.
