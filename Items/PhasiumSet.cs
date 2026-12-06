using System;
using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Items
{
    public sealed class ArmorPieceDef
    {
        public string Name;
        public string Description;
        public string BaseItem;
        public int Cost;
        public int Armor;                     // 0 = same as the base item
        public InventoryItem Item;
    }

    /// <summary>
    /// Phasium: an Obamium + Chunkium alloy (1 + 1 bars at the Anvil) and its four-piece armor.
    /// Piece armor equals Obamium (9 / 20 / 16 / 7 = 52); the full set adds 20% defence and 20% speed.
    /// </summary>
    public static class PhasiumSet
    {
        public const float SetDefenseBonus = 0.20f;
        public const float SetSpeedBonus = 0.20f;
        public const int MaxTotalArmor = 90;
        private const string SetBonusText = "Full set - Phasium Resonance: +20% Defense and +20% Movement Speed.";
        private const string TabAnchor = "Obamium Helmet";

        private static readonly Color purple = new Color(0.62f, 0.25f, 0.95f);
        private static readonly Color turquoise = new Color(0.10f, 0.90f, 0.95f);
        private static readonly Color materialTone = new Color(0.45f, 0.85f, 1.00f);

        public static InventoryItem Bar;

        // Order = armor slots used by the game: helmet, torso, legs, feet.
        public static readonly ArmorPieceDef[] Pieces =
        {
            new ArmorPieceDef { Name = "Phasium Helmet", Description = "Forged from a luminous Obamium and Chunkium alloy.", BaseItem = "Obamium Helmet", Cost = 5 },
            new ArmorPieceDef { Name = "Phasium Chestplate", Description = "Heavy cosmic-alloy breastplate built to deflect crushing blows.", BaseItem = "Obamium Chestplate", Cost = 10 },
            new ArmorPieceDef { Name = "Phasium Pants", Description = "Reinforced alloy greaves engineered for agility in battle.", BaseItem = "Obamium Pants", Cost = 8 },
            new ArmorPieceDef { Name = "Phasium Boots", Description = "Lightweight alloy boots that accelerate every stride.", BaseItem = "Obamium Boots", Cost = 4 },
        };

        private static readonly AccessTools.FieldRef<PlayerStatus, float> armorTotal = GameRefs.Field<PlayerStatus, float>("armorTotal");

        public static void Register(ItemManager manager)
        {
            InventoryItem obamium = ItemRegistry.FindVanilla(manager, "Obamium bar");
            InventoryItem chunkium = ItemRegistry.FindVanilla(manager, "Chunkium bar");
            InventoryItem anvil = ItemRegistry.FindVanilla(manager, "Anvil");
            if (obamium == null || chunkium == null) return;

            if (Bar == null)
            {
                Bar = Copy(obamium, "Phasium Bar", "Luminous cosmic alloy forged from Obamium and Chunkium.");
                Bar.armor = 0;
            }
            ItemRegistry.SetRecipe(Bar, anvil, 1, ItemRegistry.Need(obamium, 1), ItemRegistry.Need(chunkium, 1));
            ItemRegistry.Register(manager, Bar, TabAnchor);

            foreach (ArmorPieceDef piece in Pieces)
            {
                InventoryItem baseItem = ItemRegistry.FindVanilla(manager, piece.BaseItem);
                if (baseItem == null) continue;
                if (piece.Item == null)
                {
                    piece.Item = Copy(baseItem, piece.Name, piece.Description);
                    piece.Item.armor = baseItem.armor;
                    piece.Item.armorComponent = CreateSetText(SetBonusText);
                }
                // The first ingredient identifies the set for the game's own set-bonus check.
                ItemRegistry.SetRecipe(piece.Item, anvil, 1, ItemRegistry.Need(Bar, piece.Cost));
                ItemRegistry.Register(manager, piece.Item, TabAnchor);
            }
        }

        public static ArmorComponent CreateSetText(string text)
        {
            var component = ItemRegistry.Keep(ScriptableObject.CreateInstance<ArmorComponent>());
            component.setBonus = text;
            return component;
        }

        /// <summary>Allocation-free check of the four equipped ids against a set.</summary>
        public static bool IsFullSet(ArmorPieceDef[] pieces, int helmet, int torso, int legs, int feet)
        {
            return Matches(pieces[0], helmet) && Matches(pieces[1], torso) && Matches(pieces[2], legs) && Matches(pieces[3], feet);
        }

        public static bool IsFullSet(ArmorPieceDef[] pieces, InventoryItem[] worn)
        {
            if (worn == null || worn.Length < 4) return false;
            for (int i = 0; i < 4; i++)
                if (worn[i] == null || !Matches(pieces[i], worn[i].id)) return false;
            return true;
        }

        private static bool Matches(ArmorPieceDef piece, int id) { return piece.Item != null && piece.Item.id == id; }

        public static int BoostedArmor(int baseArmor)
        {
            return Mathf.Max(baseArmor, Mathf.Min(MaxTotalArmor, Mathf.RoundToInt(baseArmor * (1f + SetDefenseBonus))));
        }

        private static InventoryItem Copy(InventoryItem source, string name, string description)
        {
            InventoryItem item = ItemRegistry.Keep(UnityEngine.Object.Instantiate(source));
            item.name = name;
            item.description = description;
            item.processable = false;
            item.processedItem = null;
            item.rarity = InventoryItem.ItemRarity.Rare;

            var material = source.material != null ? new Material(source.material) : new Material(Shader.Find("Standard"));
            material.name = name;
            if (material.HasProperty("_Color")) material.color = materialTone;
            item.material = ItemRegistry.Keep(material);

            float hue0, hue1, s, v;
            Color.RGBToHSV(purple, out hue0, out s, out v);
            Color.RGBToHSV(turquoise, out hue1, out s, out v);
            item.sprite = IconFactory.Recolor(name, source.sprite, (c, u, w) =>
            {
                float hue, saturation, value;
                Color.RGBToHSV(c, out hue, out saturation, out value);
                // Same shading as the original, purple to turquoise across the icon, slightly lifted for contrast.
                return Color.HSVToRGB(Mathf.Lerp(hue0, hue1, Mathf.Clamp01(u * 0.6f + w * 0.4f)), Mathf.Lerp(saturation, 0.7f, 0.7f), Mathf.Clamp01(value * 1.5f + 0.14f));
            });
            return item;
        }

        // The game computes incoming damage on the host from Player.totalArmor; the bonus has to be applied there.
        // (Previously only the HUD value was raised, so the advertised +20% defence did nothing.)
        [HarmonyPatch(typeof(Player), "UpdateArmor")]
        private static class ServerArmorPatch
        {
            private static void Postfix(Player __instance)
            {
                try
                {
                    int[] worn = __instance != null ? __instance.armor : null;
                    if (worn != null && worn.Length >= 4 && IsFullSet(Pieces, worn[0], worn[1], worn[2], worn[3]))
                        __instance.totalArmor = BoostedArmor(__instance.totalArmor);
                }
                catch (System.Exception e) { Log.PatchFailed("Player.UpdateArmor (Phasium)", e); }
            }
        }

        [HarmonyPatch(typeof(PlayerStatus), "CheckArmorSetBonus")]
        private static class LocalSetBonusPatch
        {
            private static void Postfix(PlayerStatus __instance)
            {
                try
                {
                    if (__instance == null || !IsFullSet(Pieces, __instance.armor)) return;
                    __instance.currentSpeedArmorMultiplier = 1f + SetSpeedBonus;
                    // Keeps the armor bar and the stats page in line with what the host calculates.
                    if (armorTotal != null) armorTotal(__instance) = BoostedArmor(Mathf.RoundToInt(armorTotal(__instance)));
                }
                catch (System.Exception e) { Log.PatchFailed("PlayerStatus.CheckArmorSetBonus (Phasium)", e); }
            }
        }
    }
}

