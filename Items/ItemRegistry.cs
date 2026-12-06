using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>
    /// Single place where custom items enter the game. ItemManager.InitAllItems runs once in the menu and once per
    /// match, always with an empty table, so items are built once and re-registered (in the same order, hence with
    /// the same ids on every client) each time.
    /// </summary>
    public static class ItemRegistry
    {
        private sealed class Entry
        {
            public InventoryItem Item;
            public string TabAnchor;
            public string Key;
        }

        private static readonly List<Entry> entries = new List<Entry>();
        private static readonly AccessTools.FieldRef<UiEvents, bool[]> unlockedSoft = GameRefs.Field<UiEvents, bool[]>("unlockedSoft");

        /// <summary>Content modules in registration order. The order defines the item ids: only ever append to it.</summary>
        public static readonly List<KeyValuePair<string, Action<ItemManager>>> Modules = new List<KeyValuePair<string, Action<ItemManager>>>();

        public static void AddModule(string name, Action<ItemManager> register)
        {
            Modules.Add(new KeyValuePair<string, Action<ItemManager>>(name, register));
        }

        public static bool IsCustom(InventoryItem item)
        {
            foreach (Entry entry in entries)
                if (ReferenceEquals(entry.Item, item)) return true;
            return false;
        }

        /// <summary>
        /// Stable save key of a custom item ("ascendant:..."), or null for a vanilla item. Save files refer to items by
        /// this key, never by display name or id alone.
        /// </summary>
        public static string KeyOf(InventoryItem item)
        {
            foreach (Entry entry in entries)
                if (ReferenceEquals(entry.Item, item)) return entry.Key;
            return null;
        }

        /// <summary>Every custom item with its save key.</summary>
        public static IEnumerable<KeyValuePair<string, InventoryItem>> Keyed()
        {
            foreach (Entry entry in entries)
                if (entry.Item != null && entry.Key != null) yield return new KeyValuePair<string, InventoryItem>(entry.Key, entry.Item);
        }

        /// <summary>Lower-case letters, digits and underscores only.</summary>
        public static string Slug(string name)
        {
            var builder = new System.Text.StringBuilder();
            foreach (char c in (name ?? "").ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) builder.Append(c);
                else if (builder.Length > 0 && builder[builder.Length - 1] != '_') builder.Append('_');
            }
            return builder.ToString().Trim('_');
        }

        /// <summary>
        /// Adds an item under the next free id. <paramref name="tabAnchor"/> is the vanilla item whose crafting tab the
        /// recipe joins (null = not craftable at a station). <paramref name="key"/> is the item's save key; when omitted it
        /// is made from the item's name at its first registration. An item that is renamed later must pass its old key
        /// here, otherwise existing save files no longer find it.
        /// </summary>
        public static void Register(ItemManager manager, InventoryItem item, string tabAnchor, string key = null)
        {
            if (item == null) return;
            if (item.requirements == null) item.requirements = new InventoryItem.CraftRequirement[0];

            int id = manager.allItems.Count;
            while (manager.allItems.ContainsKey(id)) id++;
            item.id = id;
            manager.allItems.Add(id, item);

            Entry known = entries.Find(e => ReferenceEquals(e.Item, item));
            if (known == null) entries.Add(new Entry { Item = item, TabAnchor = tabAnchor, Key = "ascendant:" + (key ?? Slug(item.name)) });
            else known.TabAnchor = tabAnchor;
            Log.Debug("Item registered: '" + item.name + "' id=" + id);
        }

        /// <summary>Exact, culture-independent lookup among the game's own items. Logs when nothing matches.</summary>
        public static InventoryItem FindVanilla(ItemManager manager, params string[] names)
        {
            foreach (string name in names)
                foreach (InventoryItem item in manager.allItems.Values)
                    if (item != null && item.name != null && !IsCustom(item)
                        && string.Equals(item.name, name, StringComparison.OrdinalIgnoreCase)) return item;

            Log.Error("Vanilla item not found: " + string.Join(" / ", names));
            return null;
        }

        /// <summary>Finds any item, including this mod's own.</summary>
        public static InventoryItem Find(string name)
        {
            if (ItemManager.Instance != null)
                foreach (InventoryItem item in ItemManager.Instance.allItems.Values)
                    if (item != null && string.Equals(item.name, name, StringComparison.OrdinalIgnoreCase)) return item;
            Log.Error("Item not found: " + name);
            return null;
        }

        public static InventoryItem.CraftRequirement Need(InventoryItem item, int amount)
        {
            return new InventoryItem.CraftRequirement { item = item, amount = amount };
        }

        /// <summary>
        /// Applies a recipe. If any ingredient is missing the item is left uncraftable instead of becoming cheaper.
        /// The first ingredient also decides which armor set a piece belongs to.
        /// </summary>
        public static bool SetRecipe(InventoryItem item, InventoryItem station, int craftAmount, params InventoryItem.CraftRequirement[] needs)
        {
            if (item == null)
            {
                Log.Error("A recipe was set for an item that could not be created.");
                return false;
            }
            if (needs == null) needs = new InventoryItem.CraftRequirement[0];
            foreach (InventoryItem.CraftRequirement need in needs)
            {
                if (need != null && need.item != null) continue;
                Log.Error("Recipe of '" + item.name + "' is incomplete, the item cannot be crafted.");
                item.requirements = new InventoryItem.CraftRequirement[0];
                item.craftable = false;
                return false;
            }
            item.requirements = needs;
            item.craftable = needs.Length > 0;
            item.craftAmount = craftAmount;
            item.unlockWithFirstRequirementOnly = true;
            item.stationRequirement = station;
            return item.craftable;
        }

        /// <summary>Keeps generated assets alive when the game unloads unused assets between scenes.</summary>
        public static T Keep<T>(T asset) where T : UnityEngine.Object
        {
            if (asset != null) asset.hideFlags = HideFlags.HideAndDontSave;
            return asset;
        }

        [HarmonyPatch(typeof(ItemManager), "InitAllItems")]
        private static class InitAllItemsPatch
        {
            private static void Postfix(ItemManager __instance)
            {
                int before = __instance.allItems.Count;
                foreach (KeyValuePair<string, Action<ItemManager>> module in Modules)
                    Log.Guard("Item module '" + module.Key + "'", () => module.Value(__instance));
                Log.Info("Items: " + before + " vanilla + " + (__instance.allItems.Count - before) + " custom.");
            }
        }

        [HarmonyPatch(typeof(CraftingUI), "Start")]
        private static class CraftingUiStartPatch
        {
            private static void Prefix(CraftingUI __instance)
            {
                try { AddRecipes(__instance); }
                catch (Exception e) { Log.PatchFailed("CraftingUI.Start", e); }
            }

            private static void AddRecipes(CraftingUI __instance)
            {
                string station = StationOf(__instance);
                if (__instance.tabs == null || station == null) return;
                foreach (Entry entry in entries)
                {
                    InventoryItem item = entry.Item;
                    if (item == null || !item.craftable || item.stationRequirement == null) continue;
                    if (!string.Equals(item.stationRequirement.name, station, StringComparison.OrdinalIgnoreCase)) continue;
                    CraftingUI.Tab tab = FindTab(__instance.tabs, entry.TabAnchor);
                    if (tab == null || Array.IndexOf(tab.items, item) >= 0) continue;
                    var items = new List<InventoryItem>(tab.items) { item };
                    tab.items = items.ToArray();
                }
            }

            private static string StationOf(CraftingUI ui)
            {
                OtherInput input = OtherInput.Instance;
                if (input == null) return null;
                if (input.anvil == ui) return "Anvil";
                if (input.workbench == ui) return "Workbench";
                if (input.fletch == ui) return "Fletching Table";
                return null;
            }

            // The tab that already holds the anchor item, otherwise the first one, so a recipe can never get lost.
            private static CraftingUI.Tab FindTab(CraftingUI.Tab[] tabs, string anchor)
            {
                CraftingUI.Tab first = null;
                foreach (CraftingUI.Tab tab in tabs)
                {
                    if (tab == null || tab.items == null) continue;
                    if (first == null) first = tab;
                    foreach (InventoryItem item in tab.items)
                        if (item != null && string.Equals(item.name, anchor, StringComparison.OrdinalIgnoreCase)) return tab;
                }
                return first;
            }
        }

        [HarmonyPatch(typeof(UiEvents), "Start")]
        private static class UiEventsStartPatch
        {
            private static void Postfix(UiEvents __instance)
            {
                if (!ModConfig.UnlockRecipesImmediately.Value || unlockedSoft == null || __instance == null) return;
                bool[] unlocked = unlockedSoft(__instance);
                if (unlocked == null) return;
                foreach (Entry entry in entries)
                    if (entry.Item != null && entry.Item.craftable && entry.Item.id >= 0 && entry.Item.id < unlocked.Length)
                        unlocked[entry.Item.id] = true;
            }
        }
    }
}
