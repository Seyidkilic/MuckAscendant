using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>One tier of shield.</summary>
    public sealed class ShieldDef
    {
        public string Name, Description, Model;
        public float Reduction;            // share of a blocked hit that never reaches the player
        public float HoldDrain;            // stamina per second while raised
        public float HitDrain;             // stamina for a blocked hit worth all of the player's health
        public float StunSeconds;          // attacker's stun after a perfect parry
        public Color Accent;
        public InventoryItem Item;
    }

    /// <summary>Items of version 5: three shields and the materials of the Skyrealm.</summary>
    public static class SkyContent
    {
        private const string MaterialTab = "Coin", ShieldTab = "Obamium Helmet";
        private const string SkyColor = "<color=#00648c>";

        public static InventoryItem CelestialKey, SkyShard, WardenCore;

        public static readonly ShieldDef[] Shields =
        {
            new ShieldDef { Name = "Wooden Shield", Description = "Planks, iron and good intentions.", Model = "shield_wooden",
                Reduction = 0.60f, HoldDrain = 5f, HitDrain = 95f, StunSeconds = 1.2f, Accent = new Color(1f, 0.80f, 0.45f) },
            new ShieldDef { Name = "Phasium Shield", Description = "Bends a blow around you.", Model = "shield_phasium",
                Reduction = 0.78f, HoldDrain = 4f, HitDrain = 70f, StunSeconds = 1.8f, Accent = new Color(0.45f, 0.75f, 1f) },
            new ShieldDef { Name = "Celestial Shield", Description = "Forged from the heart of the Sky Warden.", Model = "shield_celestial",
                Reduction = 0.95f, HoldDrain = 3f, HitDrain = 45f, StunSeconds = 2.5f, Accent = new Color(1f, 0.90f, 0.50f) },
        };

        /// <summary>The shield behind an inventory item, or null.</summary>
        public static ShieldDef ShieldOf(int itemId)
        {
            foreach (ShieldDef shield in Shields) if (shield.Item != null && shield.Item.id == itemId) return shield;
            return null;
        }

        public static void Register(ItemManager manager)
        {
            if (SkyShard == null) Create(manager);
            if (SkyShard == null) return;

            InventoryItem anvil = ItemRegistry.FindVanilla(manager, "Anvil"), bench = ItemRegistry.FindVanilla(manager, "Workbench");
            InventoryItem wood = ItemRegistry.FindVanilla(manager, "Wood"), iron = ItemRegistry.FindVanilla(manager, "Iron bar");
            InventoryItem wooden = Shields[0].Item, phasium = Shields[1].Item, celestial = Shields[2].Item;
            ItemRegistry.SetRecipe(wooden, bench, 1, ItemRegistry.Need(wood, 20), ItemRegistry.Need(iron, 5));
            ItemRegistry.SetRecipe(phasium, anvil, 1, ItemRegistry.Need(PhasiumSet.Bar, 8), ItemRegistry.Need(wooden, 1));
            ItemRegistry.SetRecipe(celestial, anvil, 1, ItemRegistry.Need(WardenCore, 1), ItemRegistry.Need(SkyShard, 12), ItemRegistry.Need(AstralContent.AstralAlloy, 4), ItemRegistry.Need(phasium, 1));
            ItemRegistry.SetRecipe(CelestialKey, anvil, 1, ItemRegistry.Need(SkyShard, 8), ItemRegistry.Need(AstralContent.AstralBar, 2));

            // Append only: this order defines the item ids.
            foreach (ShieldDef shield in Shields) ItemRegistry.Register(manager, shield.Item, ShieldTab);
            ItemRegistry.Register(manager, SkyShard, null);
            ItemRegistry.Register(manager, WardenCore, null);
            ItemRegistry.Register(manager, CelestialKey, MaterialTab);
        }

        private static void Create(ItemManager manager)
        {
            InventoryItem ruby = ItemRegistry.FindVanilla(manager, "Ruby");
            if (ruby == null || AstralContent.AstralAlloy == null || PhasiumSet.Bar == null) return;

            foreach (ShieldDef shield in Shields)
            {
                string percent = Mathf.RoundToInt(shield.Reduction * 100f) + "%";
                InventoryItem item = FromModel(ruby, shield.Name, shield.Description + "\n" + SkyColor + "Left-hand slot. Hold right-click to block</color>\nStops " + percent
                    + " of the damage for stamina. Raise it at the last moment for a perfect parry: no damage, and the attacker is stunned.",
                    shield.Model, 0.55f, AstralModels.Ingot(shield.Accent, AstralModels.Iron, AstralModels.Gold));
                item.tag = InventoryItem.ItemTag.LeftHanded;
                item.type = InventoryItem.ItemType.Shield;
                item.stackable = false;
                item.max = 1;
                shield.Item = item;
            }
            SkyShard = FromModel(ruby, "Sky Shard", "A splinter of the floating islands. It weighs less than nothing.\nDropped by the creatures of the Skyrealm.",
                "sky_shard", 0.7f, AstralModels.Crystal(AstralModels.Astral, AstralModels.AstralLight, AstralModels.AstralDeep));
            WardenCore = FromModel(ruby, "Warden Core", "The Sky Warden's heart, still turning.\nNeeded for the Celestial Shield.",
                "warden_core", 0.7f, AstralModels.VoidHeart());
            CelestialKey = FromModel(ruby, "Celestial Key", "Opens any OP-Up chest without gold.",
                "celestial_key", 0.7f, AstralModels.Shard(AstralModels.Gold, AstralModels.Pearl, AstralModels.Astral));
        }

        // Without the bundle the item still exists, with a simple generated model.
        private static InventoryItem FromModel(InventoryItem source, string name, string description, string model, float scale, MeshBuilder fallback)
        {
            InventoryItem item = AstralContent.Trophy(source, name, description, fallback);
            // The gem tag would put a marker on the map for every drop.
            item.tag = InventoryItem.ItemTag.None;
            Mesh mesh = ModelLibrary.Bake(model, Quaternion.identity, scale);
            if (mesh == null || ModelLibrary.Palette == null) return item;
            item.mesh = mesh;
            item.material = ModelLibrary.Palette;
            Sprite icon = BundleLoader.GetSprite(model + "_icon");
            if (icon != null) item.sprite = icon;
            return item;
        }
    }
}
