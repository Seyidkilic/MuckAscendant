using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Items;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MuckAscendant.Systems.Save
{
    /// <summary>
    /// One player's own state: inventory, armor, powerups and charms, health, stamina, hunger, position, recipe unlocks
    /// and ability timers. Every game owns its player, so each machine captures and applies its own; the host only adds
    /// who the record belongs to, the end-of-game statistics and unanswered chest choices.
    /// </summary>
    public static class PlayerState
    {
        private static readonly AccessTools.FieldRef<PowerupInventory, int[]> ownedPowerups = GameRefs.Field<PowerupInventory, int[]>("powerups");
        private static readonly AccessTools.FieldRef<PowerupUI, Dictionary<int, GameObject>> powerupIcons = GameRefs.Field<PowerupUI, Dictionary<int, GameObject>>("powerups");
        private static readonly AccessTools.FieldRef<UiEvents, bool[]> unlockedHard = GameRefs.Field<UiEvents, bool[]>("unlockedHard");
        private static readonly AccessTools.FieldRef<UiEvents, bool[]> unlockedSoft = GameRefs.Field<UiEvents, bool[]>("unlockedSoft");
        private static readonly AccessTools.FieldRef<UiEvents, bool[]> stationsUnlocked = GameRefs.Field<UiEvents, bool[]>("stationsUnlocked");

        /// <summary>Lowest a restored position may lie below the water surface; deeper is treated as lost.</summary>
        private const float BelowWaterLimit = 2f;
        private const float MapLimit = 1400f;

        // ---------------------------------------------------------------- capture (on the player's own machine)

        /// <summary>The local player, or null when there is no player object to read.</summary>
        public static JsonObject CaptureLocal()
        {
            PlayerStatus status = PlayerStatus.Instance;
            PlayerMovement movement = PlayerMovement.Instance;
            InventoryUI inventory = InventoryUI.Instance;
            if (status == null || movement == null || inventory == null) return null;

            var record = new JsonObject();
            bool alive = !status.IsPlayerDead();
            record.Set("alive", alive);
            record.Set("pos", SaveKeys.Vector(movement.transform.position));
            if (movement.playerCam != null) record.Set("yaw", SaveKeys.Round(movement.playerCam.localEulerAngles.y));
            if (PlayerInput.Instance != null) record.Set("pitch", SaveKeys.Round(PlayerInput.Instance.GetMouseOffset()));
            CaptureVitals(record, status);
            CaptureInventory(record, inventory);
            CapturePowerups(record);

            UiEvents events = UiEvents.Instance;
            if (events != null)
                record.Set("unlocks", new JsonObject()
                    .Set("hard", Unlocks(unlockedHard, events))
                    .Set("soft", Unlocks(unlockedSoft, events))
                    .Set("stations", Unlocks(stationsUnlocked, events)));

            var timers = new JsonObject();
            foreach (Cooldown cooldown in Cooldowns.All)
            {
                float left = cooldown.Remaining;
                if (left > 0.05f) timers.Set(cooldown.Name, new JsonArray().Add(SaveKeys.Round(left)).Add(SaveKeys.Round(cooldown.Duration)));
            }
            record.Set("cooldowns", timers);
            return record;
        }

        /// <summary>Health, shield, stamina, hunger and Dracula stacks of the local player.</summary>
        public static void CaptureVitals(JsonObject record, PlayerStatus status)
        {
            record.Set("hp", SaveKeys.Round(status.hp));
            record.Set("shield", SaveKeys.Round(status.shield));
            record.Set("stamina", SaveKeys.Round(status.stamina));
            record.Set("hunger", SaveKeys.Round(status.hunger));
            record.Set("dracula", status.draculaStacks);
        }

        /// <summary>
        /// Inventory and hotbar stacks ("cells", c = index in <see cref="InventoryUI.allCells"/>) and worn armor ("armor",
        /// c = armor slot).
        /// </summary>
        public static void CaptureInventory(JsonObject record, InventoryUI inventory)
        {
            var cells = new JsonArray();
            var armor = new JsonArray();
            HashSet<InventoryCell> armorCells = new HashSet<InventoryCell>(inventory.armorCells ?? new InventoryCell[0]);
            if (inventory.allCells != null)
                for (int i = 0; i < inventory.allCells.Length; i++)
                {
                    InventoryCell cell = inventory.allCells[i];
                    if (cell == null || armorCells.Contains(cell)) continue;
                    JsonObject stack = SaveKeys.WriteStack(cell.currentItem);
                    if (stack != null) cells.Add(stack.Set("c", i));
                }
            if (inventory.armorCells != null)
                foreach (InventoryCell cell in inventory.armorCells)
                {
                    JsonObject stack = cell != null ? SaveKeys.WriteStack(cell.currentItem) : null;
                    if (stack != null) armor.Add(stack.Set("c", cell.transform.GetSiblingIndex()));
                }
            InventoryCell hand = inventory.leftHand;
            if (hand != null && (inventory.allCells == null || System.Array.IndexOf(inventory.allCells, hand) < 0))
            {
                JsonObject shield = SaveKeys.WriteStack(hand.currentItem);
                if (shield != null) record.Set("leftHand", shield);
            }
            record.Set("cells", cells);
            record.Set("armor", armor);
        }

        /// <summary>Stack counts of every powerup and charm the local player holds.</summary>
        public static void CapturePowerups(JsonObject record)
        {
            var powerups = new JsonArray();
            int[] owned = LocalPowerups();
            if (owned != null)
                for (int id = 0; id < owned.Length; id++)
                    if (owned[id] > 0) powerups.Add(new JsonObject().Set("key", SaveKeys.PowerupKey(id)).Set("id", id).Set("n", owned[id]));
            record.Set("powerups", powerups);
            record.Set("opConsumed", OpUps.CaptureConsumed());
        }

        /// <summary>The local player's powerup counts, or null before the powerup inventory has started.</summary>
        public static int[] LocalPowerups()
        {
            return PowerupInventory.Instance != null && ownedPowerups != null ? ownedPowerups(PowerupInventory.Instance) : null;
        }

        private static JsonArray Unlocks(AccessTools.FieldRef<UiEvents, bool[]> field, UiEvents events)
        {
            var keys = new JsonArray();
            bool[] flags = field != null ? field(events) : null;
            if (flags == null) return keys;
            for (int id = 0; id < flags.Length; id++)
            {
                string key = flags[id] ? SaveKeys.ItemKey(id) : null;
                if (key != null) keys.Add(key);
            }
            return keys;
        }

        /// <summary>Host: statistics the host keeps for a player (kills, deaths, ...).</summary>
        public static JsonObject CaptureStats(Player player)
        {
            var stats = new JsonObject();
            if (player == null || player.stats == null) return stats;
            foreach (KeyValuePair<string, int> entry in player.stats) stats.Set(entry.Key, entry.Value);
            return stats;
        }

        public static void ApplyStats(Player player, JsonObject stats)
        {
            if (player == null || player.stats == null || stats == null) return;
            foreach (string key in Player.allStats)
                if (stats.Has(key) && key != "Day") player.stats[key] = Mathf.Max(0, stats.Int(key, 0));
        }

        /// <summary>Host: the powerups a record holds, as the host's own per-player count array.</summary>
        public static int[] PowerupCounts(JsonObject record)
        {
            ItemManager items = ItemManager.Instance;
            if (record == null || items == null || items.allPowerups == null) return null;
            var counts = new int[items.allPowerups.Count];
            JsonArray powerups = record.Arr("powerups");
            if (powerups == null) return counts;
            foreach (JsonNode node in powerups.Items)
            {
                JsonObject entry = node as JsonObject;
                if (entry == null) continue;
                int id = SaveKeys.ResolvePowerup(entry.Str("key", null), entry.Int("id", -1));
                if (id >= 0 && id < counts.Length) counts[id] = Mathf.Clamp(counts[id] + entry.Int("n", 0), 0, SaveKeys.MaxStack);
            }
            return counts;
        }

        /// <summary>
        /// Host: like <see cref="PowerupCounts"/>, plus the powerups consumed by OP-Ups. The host never removes those from
        /// its own list, because their normal effect (armor from Danis Milk) stays.
        /// </summary>
        public static int[] HostPowerupCounts(JsonObject record)
        {
            int[] counts = PowerupCounts(record);
            if (counts == null) return null;
            int[] consumed = OpUps.ReadConsumed(record.Arr("opConsumed"), counts.Length);
            for (int i = 0; i < counts.Length; i++) counts[i] = Mathf.Min(SaveKeys.MaxStack, counts[i] + consumed[i]);
            return counts;
        }

        // ---------------------------------------------------------------- apply (on the player's own machine)

        /// <summary>False for a record that was created on the host without ever receiving the player's own state.</summary>
        public static bool HasInventory(JsonObject record) { return record != null && record.Arr("cells") != null; }

        /// <summary>
        /// Puts a saved record on the local player. Without <paramref name="belongings"/> the items, powerups and health
        /// stay as they are and only recipes, position and ability timers are taken over.
        /// </summary>
        public static void ApplyLocal(JsonObject record, bool belongings = true)
        {
            if (record == null || !Session.InGame) return;
            if (belongings)
            {
                Log.Guard("Restore inventory", () => ApplyInventory(record));
                Log.Guard("Restore powerups", () => ApplyPowerups(record));
            }
            Log.Guard("Restore recipes", () => ApplyUnlocks(record.Obj("unlocks")));
            if (belongings) Log.Guard("Restore vitals", () => ApplyVitals(record));
            Log.Guard("Restore position", () => ApplyPosition(record));
            Log.Guard("Restore ability timers", () => ApplyCooldowns(record.Obj("cooldowns")));
        }

        /// <summary>Replaces the local inventory, hotbar and armor with the record's stacks.</summary>
        public static void ApplyInventory(JsonObject record)
        {
            InventoryUI inventory = InventoryUI.Instance;
            PlayerStatus status = PlayerStatus.Instance;
            if (inventory == null || inventory.allCells == null) return;
            HashSet<InventoryCell> armorCells = new HashSet<InventoryCell>(inventory.armorCells ?? new InventoryCell[0]);
            foreach (InventoryCell cell in inventory.allCells)
            {
                if (cell == null || armorCells.Contains(cell)) continue;
                cell.currentItem = null;
            }
            JsonArray cells = record.Arr("cells");
            if (cells != null)
                foreach (JsonNode node in cells.Items)
                {
                    JsonObject entry = node as JsonObject;
                    int index = entry != null ? entry.Int("c", -1) : -1;
                    if (index < 0 || index >= inventory.allCells.Length || inventory.allCells[index] == null || armorCells.Contains(inventory.allCells[index])) continue;
                    InventoryItem stack = SaveKeys.ReadStack(entry);
                    if (stack != null) inventory.allCells[index].currentItem = stack;
                }
            foreach (InventoryCell cell in inventory.allCells) if (cell != null && !armorCells.Contains(cell)) cell.UpdateCell();

            InventoryCell hand = inventory.leftHand;
            if (hand != null && System.Array.IndexOf(inventory.allCells, hand) < 0)
            {
                hand.currentItem = record.Obj("leftHand") != null ? SaveKeys.ReadStack(record.Obj("leftHand")) : null;
                hand.UpdateCell();
            }

            if (inventory.armorCells != null && status != null)
            {
                var bySlot = new Dictionary<int, JsonObject>();
                JsonArray armor = record.Arr("armor");
                if (armor != null)
                    foreach (JsonNode node in armor.Items)
                    {
                        JsonObject entry = node as JsonObject;
                        if (entry != null) bySlot[entry.Int("c", -1)] = entry;
                    }
                foreach (InventoryCell cell in inventory.armorCells)
                {
                    if (cell == null) continue;
                    int slot = cell.transform.GetSiblingIndex();
                    JsonObject entry;
                    InventoryItem stack = bySlot.TryGetValue(slot, out entry) ? SaveKeys.ReadStack(entry) : null;
                    // Only real armor of the right kind goes into an armor slot.
                    if (stack != null && (cell.tags == null || cell.tags.Length == 0 || stack.tag != cell.tags[0]))
                    {
                        Object.Destroy(stack);
                        stack = null;
                    }
                    cell.currentItem = stack;
                    cell.UpdateCell();
                    if (slot >= 0 && slot < status.armor.Length) status.UpdateArmor(slot, stack != null ? stack.id : -1);
                }
            }
            if (Hotbar.Instance != null) Hotbar.Instance.UpdateHotbar();
        }

        /// <summary>Replaces the local powerup counts, rebuilds the powerup bar and recalculates max health and shield.</summary>
        public static void ApplyPowerups(JsonObject record)
        {
            PowerupInventory inventory = PowerupInventory.Instance;
            if (inventory == null || ownedPowerups == null) return;
            int[] counts = PowerupCounts(record);
            if (counts == null) return;
            ownedPowerups(inventory) = counts;
            OpUps.RestoreConsumed(record.Arr("opConsumed"));
            OpUps.Convert();

            PowerupUI ui = PowerupUI.Instance;
            Dictionary<int, GameObject> icons = ui != null && powerupIcons != null ? powerupIcons(ui) : null;
            if (icons != null)
            {
                foreach (GameObject icon in icons.Values) if (icon != null) Object.Destroy(icon);
                icons.Clear();
                for (int id = 0; id < counts.Length; id++)
                    for (int n = 0; n < counts[id] && n < 999; n++) ui.AddPowerup(id);
            }
            if (PlayerStatus.Instance != null) PlayerStatus.Instance.UpdateStats();
        }

        private static void ApplyUnlocks(JsonObject unlocks)
        {
            UiEvents events = UiEvents.Instance;
            if (unlocks == null || events == null) return;
            Merge(unlockedHard, events, unlocks.Arr("hard"));
            Merge(unlockedSoft, events, unlocks.Arr("soft"));
            Merge(stationsUnlocked, events, unlocks.Arr("stations"));
        }

        // Recipes are only ever added: anything already discovered in this match stays.
        private static void Merge(AccessTools.FieldRef<UiEvents, bool[]> field, UiEvents events, JsonArray keys)
        {
            bool[] flags = field != null ? field(events) : null;
            if (flags == null || keys == null) return;
            foreach (JsonNode node in keys.Items)
            {
                var value = node as JsonValue;
                InventoryItem item = value != null ? SaveKeys.ResolveItem(value.Text(null), -1) : null;
                if (item != null && item.id >= 0 && item.id < flags.Length) flags[item.id] = true;
            }
        }

        /// <summary>Health, shield, stamina and hunger, clamped to the current maximums (apply powerups first).</summary>
        public static void ApplyVitals(JsonObject record)
        {
            PlayerStatus status = PlayerStatus.Instance;
            if (status == null || status.IsPlayerDead()) return;
            if (!record.Bool("alive", true))
            {
                // Saved while dead: the player comes back with full health instead of as a spectator.
                status.hp = status.maxHp;
                status.shield = status.maxShield;
                status.stamina = status.maxStamina;
                status.hunger = status.maxHunger;
            }
            else
            {
                status.hp = Mathf.Clamp(record.Float("hp", status.maxHp), 1f, status.maxHp);
                status.shield = Mathf.Clamp(record.Float("shield", status.maxShield), 0f, status.maxShield);
                status.stamina = Mathf.Clamp(record.Float("stamina", status.maxStamina), 0f, status.maxStamina);
                status.hunger = Mathf.Clamp(record.Float("hunger", status.maxHunger), 0f, status.maxHunger);
                status.draculaStacks = Mathf.Clamp(record.Int("dracula", 0), 0, 100000);
            }
            ClientSend.PlayerHp((int)status.hp, status.maxHp);
        }

        /// <summary>
        /// The saved position is used only if it is still a safe place (on or above the ground, not deep in the sea,
        /// inside the map). Otherwise the player keeps the spawn point the game gave them.
        /// </summary>
        private static void ApplyPosition(JsonObject record)
        {
            PlayerMovement movement = PlayerMovement.Instance;
            Vector3 position;
            if (movement == null || !SaveKeys.ReadVector(record.Arr("pos"), out position)) return;
            if (!record.Bool("alive", true) || !SafePosition(position)) return;
            position += Vector3.up * 0.5f;
            Rigidbody body = movement.GetRb();
            if (body != null)
            {
                body.velocity = Vector3.zero;
                body.position = position;
            }
            movement.transform.position = position;
            if (movement.playerCam != null && record.Has("yaw"))
            {
                Vector3 angles = movement.playerCam.localEulerAngles;
                movement.playerCam.localRotation = Quaternion.Euler(angles.x, record.Float("yaw", angles.y), angles.z);
            }
            if (PlayerInput.Instance != null && record.Has("pitch"))
                PlayerInput.Instance.SetMouseOffset(Mathf.Clamp(record.Float("pitch", 0f), -90f, 90f));
        }

        private static bool SafePosition(Vector3 position)
        {
            if (Mathf.Abs(position.x) > MapLimit || Mathf.Abs(position.z) > MapLimit) return false;
            Vector3 ground, normal;
            if (!GameRefs.GroundAt(position, out ground, out normal)) return false;
            return position.y >= ground.y - 0.5f && position.y >= GameRefs.WaterLevel - BelowWaterLimit;
        }

        private static void ApplyCooldowns(JsonObject timers)
        {
            if (timers == null) return;
            foreach (Cooldown cooldown in Cooldowns.All)
            {
                JsonArray timer = timers.Arr(cooldown.Name);
                if (timer != null) cooldown.Restore((float)timer.Number(0, 0), (float)timer.Number(1, 1));
            }
        }
    }
}
