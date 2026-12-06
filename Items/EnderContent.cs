using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>
    /// Post-game items. Ender Scales drop from Ender Bob; an Abyssal Horn made from them calls Ender Bob to the ship;
    /// Wyrmfang is its trophy blade.
    /// </summary>
    public static class EnderContent
    {
        private const string MaterialTab = "Coin";
        private const string AbyssColor = "<color=#1fb8a8>";

        public static InventoryItem EnderScale, AbyssalHorn, Wyrmfang;

        public static void Register(ItemManager manager)
        {
            if (EnderScale == null) Create(manager);
            if (EnderScale == null) return;

            InventoryItem anvil = ItemRegistry.FindVanilla(manager, "Anvil");
            ItemRegistry.SetRecipe(AbyssalHorn, anvil, 1, ItemRegistry.Need(EnderScale, 4), ItemRegistry.Need(AstralContent.AstralAlloy, 2), ItemRegistry.Need(AstralContent.VoidiumBar, 3));

            // Append only: this order defines the item ids.
            ItemRegistry.Register(manager, EnderScale, null);
            ItemRegistry.Register(manager, AbyssalHorn, MaterialTab);
            ItemRegistry.Register(manager, Wyrmfang, null);
        }

        private static void Create(ItemManager manager)
        {
            InventoryItem ruby = ItemRegistry.FindVanilla(manager, "Ruby");
            InventoryItem sword = ItemRegistry.FindVanilla(manager, "Adamantite Sword");
            if (ruby == null || sword == null || AstralContent.AstralAlloy == null) return;

            EnderScale = AstralContent.Trophy(ruby, "Ender Scale", "Shed by Ender Bob. Cold as the deep sea, and twice as old.", EnderModels.Scale());
            AbyssalHorn = AstralContent.Trophy(ruby, "Abyssal Horn",
                "Its call carries across the whole sea.\n" + AbyssColor + "Right-click: blow the horn</color>\nCalls Ender Bob to the ship. Endless Ascendant Mode only. Single use.",
                EnderModels.Horn());
            Wyrmfang = AstralContent.Weapon(sword, "Wyrmfang",
                "A fang of Ender Bob, set in bone.\n" + AbyssColor + "Right-click: Tidebreaker</color>\nThree waves in a fan that pass through every enemy in their path.",
                EnderModels.Wyrmfang(), 240, 1.2f, 4f);
            Wyrmfang.craftable = false;
        }
    }
}
