using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Items;
using UnityEngine;

namespace MuckAscendant.Systems.Save
{
    /// <summary>
    /// Forward-compatible names for everything a save refers to. Items, powerups and monsters are stored by key
    /// ("muck:wood", "ascendant:astral_bar") together with their numeric id; loading resolves the key first and falls back
    /// to the id only when the key is unknown. New content in a later version therefore never shifts old saves.
    /// </summary>
    public static class SaveKeys
    {
        private static ItemManager indexed;
        private static readonly Dictionary<string, int> itemByKey = new Dictionary<string, int>();
        private static readonly Dictionary<int, string> keyOfItem = new Dictionary<int, string>();
        private static readonly Dictionary<string, int> powerupByKey = new Dictionary<string, int>();
        private static readonly Dictionary<int, string> keyOfPowerup = new Dictionary<int, string>();

        private static void Index()
        {
            ItemManager manager = ItemManager.Instance;
            if (manager == null || manager == indexed) return;
            indexed = manager;
            itemByKey.Clear();
            keyOfItem.Clear();
            powerupByKey.Clear();
            keyOfPowerup.Clear();
            if (manager.allItems != null)
            {
                foreach (KeyValuePair<int, InventoryItem> entry in manager.allItems)
                {
                    if (entry.Value == null) continue;
                    string key = ItemRegistry.KeyOf(entry.Value) ?? "muck:" + ItemRegistry.Slug(entry.Value.name);
                    keyOfItem[entry.Key] = key;
                    if (itemByKey.ContainsKey(key)) Log.Debug("Save key " + key + " is used by more than one item; the first one is used.");
                    else itemByKey[key] = entry.Key;
                }
            }
            if (manager.allPowerups != null)
            {
                foreach (KeyValuePair<int, Powerup> entry in manager.allPowerups)
                {
                    if (entry.Value == null) continue;
                    string key = (CharmRegistry.IsCharm(entry.Value) ? "ascendant:" : "muck:") + ItemRegistry.Slug(entry.Value.name);
                    keyOfPowerup[entry.Key] = key;
                    if (!powerupByKey.ContainsKey(key)) powerupByKey[key] = entry.Key;
                }
            }
        }

        public static string ItemKey(int id)
        {
            Index();
            string key;
            return keyOfItem.TryGetValue(id, out key) ? key : null;
        }

        /// <summary>Template of a stored item, or null when neither the key nor the id is known.</summary>
        public static InventoryItem ResolveItem(string key, int id)
        {
            Index();
            ItemManager manager = ItemManager.Instance;
            if (manager == null || manager.allItems == null) return null;
            int found;
            InventoryItem item;
            if (key != null && itemByKey.TryGetValue(key, out found) && manager.allItems.TryGetValue(found, out item)) return item;
            // The id is only trusted when the key is missing or belongs to no item at all.
            if (id >= 0 && manager.allItems.TryGetValue(id, out item) && item != null)
            {
                if (key != null) Log.Warn("Saved item '" + key + "' is unknown; id " + id + " (" + item.name + ") is used instead.");
                return item;
            }
            return null;
        }

        public static string PowerupKey(int id)
        {
            Index();
            string key;
            return keyOfPowerup.TryGetValue(id, out key) ? key : null;
        }

        /// <summary>Current id of a stored powerup, or -1.</summary>
        public static int ResolvePowerup(string key, int id)
        {
            Index();
            ItemManager manager = ItemManager.Instance;
            if (manager == null || manager.allPowerups == null) return -1;
            int found;
            if (key != null && powerupByKey.TryGetValue(key, out found)) return found;
            if (id >= 0 && manager.allPowerups.ContainsKey(id))
            {
                if (key != null) Log.Warn("Saved powerup '" + key + "' is unknown; id " + id + " is used instead.");
                return id;
            }
            return -1;
        }

        public static string MobKey(int typeIndex)
        {
            MobSpawner spawner = MobSpawner.Instance;
            if (spawner == null || spawner.allMobs == null || typeIndex < 0 || typeIndex >= spawner.allMobs.Length || spawner.allMobs[typeIndex] == null) return null;
            return "muck:" + ItemRegistry.Slug(spawner.allMobs[typeIndex].name);
        }

        public static int ResolveMob(string key, int typeIndex)
        {
            MobSpawner spawner = MobSpawner.Instance;
            if (spawner == null || spawner.allMobs == null) return -1;
            for (int i = 0; i < spawner.allMobs.Length; i++)
                if (spawner.allMobs[i] != null && key != null && "muck:" + ItemRegistry.Slug(spawner.allMobs[i].name) == key) return i;
            return key == null && typeIndex >= 0 && typeIndex < spawner.allMobs.Length ? typeIndex : -1;
        }

        // ---------------------------------------------------------------- stacks

        /// <summary>Largest stack a save may hold; anything above is a corrupt or edited file.</summary>
        public const int MaxStack = 100000;

        /// <summary>{ "key", "id", "n" } plus any extra fields the caller adds.</summary>
        public static JsonObject WriteStack(InventoryItem item)
        {
            if (item == null || item.amount <= 0) return null;
            return new JsonObject().Set("key", ItemKey(item.id)).Set("id", item.id).Set("n", item.amount);
        }

        /// <summary>A fresh copy of a stored stack, or null when the item is unknown or the amount is invalid.</summary>
        public static InventoryItem ReadStack(JsonObject stack)
        {
            if (stack == null) return null;
            int amount = stack.Int("n", 0);
            InventoryItem template = ResolveItem(stack.Str("key", null), stack.Int("id", -1));
            if (template == null || amount <= 0) return null;
            InventoryItem copy = Object.Instantiate(template);
            copy.amount = Mathf.Clamp(amount, 1, MaxStack);
            return copy;
        }

        public static JsonArray Vector(Vector3 value)
        {
            return new JsonArray().Add(Round(value.x)).Add(Round(value.y)).Add(Round(value.z));
        }

        public static bool ReadVector(JsonArray array, out Vector3 value)
        {
            value = Vector3.zero;
            if (array == null || array.Count < 3) return false;
            value = new Vector3((float)array.Number(0, double.NaN), (float)array.Number(1, double.NaN), (float)array.Number(2, double.NaN));
            return NetRead.Finite(value) && Mathf.Abs(value.x) < NetRead.WorldLimit && Mathf.Abs(value.y) < NetRead.WorldLimit && Mathf.Abs(value.z) < NetRead.WorldLimit;
        }

        public static double Round(float value) { return System.Math.Round(value, 3); }
    }
}
