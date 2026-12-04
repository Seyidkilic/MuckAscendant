using MuckIlkMod.Core;
using UnityEngine;

namespace MuckIlkMod.Items
{
    public sealed class BossGemDef
    {
        public string Name;
        public string Description;
        public Color Tint;
        public InventoryItem Item;
    }

    /// <summary>
    /// Trophy gems dropped by the mini-bosses. Names are plain ASCII because the game's fonts have no Turkish
    /// glyphs (they showed as boxes) and its chat packets are ASCII encoded (they showed as question marks).
    /// </summary>
    public static class BossGems
    {
        public const int Red = 0, Blue = 1, Orange = 2;

        public static readonly BossGemDef[] All =
        {
            new BossGemDef { Name = "Crimson Core", Description = "The still-beating molten heart torn from the Ancient Colossus.", Tint = new Color(0.95f, 0.10f, 0.10f) },
            new BossGemDef { Name = "Frost Soul Crystal", Description = "The eternal frozen essence of the Frost Warden.", Tint = new Color(0.15f, 0.45f, 1.00f) },
            new BossGemDef { Name = "Inferno Ancient Essence", Description = "An unquenchable ember core left behind by the Inferno Lord.", Tint = new Color(1.00f, 0.55f, 0.05f) },
        };

        public static void Register(ItemManager manager)
        {
            InventoryItem ruby = ItemRegistry.FindVanilla(manager, "Ruby");
            if (ruby == null) return;
            foreach (BossGemDef def in All)
            {
                if (def.Item == null) def.Item = CreateGem(ruby, def.Name, def.Description, def.Tint);
                ItemRegistry.Register(manager, def.Item, null);
            }
        }

        /// <summary>A recoloured, uncraftable copy of the Ruby.</summary>
        public static InventoryItem CreateGem(InventoryItem ruby, string name, string description, Color tint)
        {
            InventoryItem gem = ItemRegistry.Keep(Object.Instantiate(ruby));
            gem.name = name;
            gem.description = description;
            gem.material = TintMaterial(ruby.material, name, tint);
            gem.sprite = IconFactory.Render(name, AstralModels.Shard(tint, Color.Lerp(tint, Color.white, 0.55f), tint * 0.45f), Quaternion.Euler(-8f, 14f, 0f), 0f, FallbackModels.Outline);
            gem.craftable = false;
            gem.requirements = new InventoryItem.CraftRequirement[0];
            gem.rarity = InventoryItem.ItemRarity.Rare;
            return gem;
        }

        private static Material TintMaterial(Material source, string name, Color tint)
        {
            var material = source != null ? new Material(source) : new Material(Shader.Find("Standard"));
            material.name = name;
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", null);
            if (material.HasProperty("_Color")) material.SetColor("_Color", tint);
            if (material.HasProperty("_EmissionColor"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", tint * 0.45f);
            }
            return ItemRegistry.Keep(material);
        }
    }
}

