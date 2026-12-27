using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>
    /// The end-game tier above Phasium.
    /// Astral Crystal -> furnace -> Astral Bar; Voidium Shard -> furnace -> Voidium Bar;
    /// 2 Astral Bar + 1 Voidium Bar + 1 Phasium Bar -> anvil -> Astral Alloy -> armor, weapons and the Omni-Tool.
    /// </summary>
    public static class AstralContent
    {
        private const string MaterialTab = "Coin", ArmorTab = "Obamium Helmet", WeaponTab = "Adamantite Sword", ToolTab = "Adamantite Axe";
        private const string AbilityColor = "<color=#00648c>";
        private const string VoidColor = "<color=#7a1fb8>";
        private const string SetBonusText =
            "\n" + AbilityColor + "Full set - Astral Aegis</color>\n" +
            "Taking a hit releases a shield burst that absorbs damage and blasts nearby enemies.\n" +
            "Critical hits heal you and grant a burst of speed.";

        public static InventoryItem AstralCrystal, AstralBar, VoidiumShard, VoidiumBar, AstralAlloy;
        public static InventoryItem Cleaver, Scepter, EclipseBlade, OmniTool;
        public static InventoryItem ShadowEssence, VoidHeart, VoidSigil;

        public static readonly ArmorPieceDef[] Armor =
        {
            new ArmorPieceDef { Name = "Astral Helmet", Description = "Woven from fallen starlight.", BaseItem = "Obamium Helmet", Cost = 4, Armor = 12 },
            new ArmorPieceDef { Name = "Astral Chestplate", Description = "Woven from fallen starlight.", BaseItem = "Obamium Chestplate", Cost = 7, Armor = 25 },
            new ArmorPieceDef { Name = "Astral Pants", Description = "Woven from fallen starlight.", BaseItem = "Obamium Pants", Cost = 6, Armor = 20 },
            new ArmorPieceDef { Name = "Astral Boots", Description = "Woven from fallen starlight.", BaseItem = "Obamium Boots", Cost = 3, Armor = 10 },
        };

        public static void Register(ItemManager manager)
        {
            if (AstralCrystal == null) Create(manager);
            if (AstralCrystal == null) return;

            InventoryItem anvil = ItemRegistry.FindVanilla(manager, "Anvil");
            InventoryItem darkOak = ItemRegistry.FindVanilla(manager, "Dark Oak Wood");
            InventoryItem axe = ItemRegistry.FindVanilla(manager, "Adamantite Axe");
            InventoryItem pickaxe = ItemRegistry.FindVanilla(manager, "Adamantite Pickaxe");
            InventoryItem red = BossGems.All[BossGems.Red].Item, blue = BossGems.All[BossGems.Blue].Item, orange = BossGems.All[BossGems.Orange].Item;

            ItemRegistry.SetRecipe(AstralAlloy, anvil, 1, Need(AstralBar, 2), Need(VoidiumBar, 1), Need(PhasiumSet.Bar, 1));
            foreach (ArmorPieceDef piece in Armor) ItemRegistry.SetRecipe(piece.Item, anvil, 1, Need(AstralAlloy, piece.Cost));
            ItemRegistry.SetRecipe(Cleaver, anvil, 1, Need(AstralAlloy, 6), Need(red, 1), Need(darkOak, 20));
            ItemRegistry.SetRecipe(Scepter, anvil, 1, Need(AstralAlloy, 5), Need(VoidiumBar, 3), Need(blue, 1), Need(orange, 1));
            ItemRegistry.SetRecipe(OmniTool, anvil, 1, Need(AstralAlloy, 5), Need(axe, 1), Need(pickaxe, 1));
            ItemRegistry.SetRecipe(VoidSigil, anvil, 1, Need(VoidiumBar, 3), Need(ShadowEssence, 1), Need(PhasiumSet.Bar, 5));

            // Append only: this order defines the item ids.
            ItemRegistry.Register(manager, AstralCrystal, null);
            ItemRegistry.Register(manager, AstralBar, null);
            ItemRegistry.Register(manager, VoidiumShard, null);
            ItemRegistry.Register(manager, VoidiumBar, null);
            ItemRegistry.Register(manager, AstralAlloy, MaterialTab);
            foreach (ArmorPieceDef piece in Armor) ItemRegistry.Register(manager, piece.Item, ArmorTab);
            ItemRegistry.Register(manager, Cleaver, WeaponTab);
            ItemRegistry.Register(manager, Scepter, WeaponTab);
            ItemRegistry.Register(manager, EclipseBlade, null);
            ItemRegistry.Register(manager, OmniTool, ToolTab);
            ItemRegistry.Register(manager, ShadowEssence, null);
            ItemRegistry.Register(manager, VoidHeart, null);
            ItemRegistry.Register(manager, VoidSigil, MaterialTab);
        }

        private static InventoryItem.CraftRequirement Need(InventoryItem item, int amount) { return ItemRegistry.Need(item, amount); }

        private static void Create(ItemManager manager)
        {
            InventoryItem ore = ItemRegistry.FindVanilla(manager, "Obamium Ore");
            InventoryItem bar = ItemRegistry.FindVanilla(manager, "Obamium bar");
            InventoryItem sword = ItemRegistry.FindVanilla(manager, "Adamantite Sword");
            InventoryItem pickaxe = ItemRegistry.FindVanilla(manager, "Adamantite Pickaxe");
            InventoryItem ruby = ItemRegistry.FindVanilla(manager, "Ruby");
            if (ore == null || bar == null || sword == null || pickaxe == null || ruby == null) return;

            AstralBar = Material(bar, "Astral Bar", "Starlight, hammered flat.", AstralModels.Ingot(AstralModels.Astral, AstralModels.AstralDeep, AstralModels.AstralLight));
            AstralCrystal = Material(ore, "Astral Crystal", "Fell from the sky on a late day. Still humming.\nSmelt it in a furnace.",
                AstralModels.Crystal(AstralModels.Astral, AstralModels.AstralLight, AstralModels.AstralDeep));
            Smelts(AstralCrystal, AstralBar, 10f);

            VoidiumBar = Material(bar, "Voidium Bar", "Heavier on the inside than on the outside.", AstralModels.Ingot(AstralModels.Void, AstralModels.VoidDeep, AstralModels.VoidLight));
            VoidiumShard = Material(ore, "Voidium Shard", "A splinter of nothing, left behind by powerful enemies.\nSmelt it in a furnace.",
                AstralModels.Shard(AstralModels.Void, AstralModels.VoidLight, AstralModels.VoidDeep));
            Smelts(VoidiumShard, VoidiumBar, 14f);

            AstralAlloy = Material(bar, "Astral Alloy", "Star, void and Phasium in one bar. Legendary gear starts here.",
                AstralModels.Ingot(AstralModels.Pearl, new Color(0.46f, 0.40f, 0.72f), AstralModels.Gold));

            foreach (ArmorPieceDef piece in Armor) piece.Item = CreateArmor(manager, piece);

            Cleaver = Weapon(sword, "Astral Cleaver", "Cuts the air itself.\n" + AbilityColor + "Right-click: Energy Wave</color>\nA wide wave that passes through every enemy in front of you.",
                AstralModels.Cleaver(), 180, 0.95f, 4f);
            Scepter = Weapon(sword, "Voidstorm Scepter", "Attacks fire piercing void bolts.\n" + VoidColor + "Right-click: Chain Lightning</color>\nAn orb that bursts into lightning, jumping between up to 6 enemies.",
                AstralModels.Scepter(), 110, 1.15f, 0f);
            Scepter.swingFx = false;
            EclipseBlade = Weapon(sword, "Eclipse Blade", "Torn from the Void Sovereign.\n" + VoidColor + "Right-click: Rift Dash</color>\nDash through enemies, cutting them all. You cannot be hurt while dashing.",
                AstralModels.EclipseBlade(), 210, 1.3f, 3f);
            EclipseBlade.craftable = false;

            OmniTool = Weapon(pickaxe, "Astral Omni-Tool", "Axe, pickaxe and everything in between.\nHarvests every ore and every tree at full speed.", AstralModels.OmniTool(), 90, 1.15f, 1f);
            OmniTool.type = InventoryItem.ItemType.Pickaxe;
            OmniTool.tier = LegendaryTools.HighestTier(manager);
            OmniTool.resourceDamage = 130;
            OmniTool.rotationOffset = sword.rotationOffset;

            ShadowEssence = Trophy(ruby, "Shadow Essence", "It moves when you are not looking.\nDropped by the Shadow Assassin.", AstralModels.ShadowEssence());
            VoidHeart = Trophy(ruby, "Void Heart", "It still beats.\n" + VoidColor + "Right-click: consume</color>\nChoose one of three legendary charms.", AstralModels.VoidHeart());
            VoidSigil = Trophy(ruby, "Void Sigil", "Something is looking back through it.\n" + VoidColor + "Right-click: break the seal</color>\nSummons the Void Sovereign. Single use.", AstralModels.VoidSigil());
        }

        internal static InventoryItem Clone(InventoryItem source, string name, string description)
        {
            InventoryItem item = ItemRegistry.Keep(Object.Instantiate(source));
            item.name = name;
            item.description = description;
            item.prefab = null;
            item.buildable = false;
            item.processable = false;
            item.processedItem = null;
            item.craftable = false;
            item.requirements = new InventoryItem.CraftRequirement[0];
            item.rarity = InventoryItem.ItemRarity.Rare;
            return item;
        }

        private static void ApplyModel(InventoryItem item, MeshBuilder model, float gloss)
        {
            item.mesh = model.ToMesh(item.name);
            item.material = model.ToMaterial(item.name, Shader.Find("Standard"), gloss);
        }

        private static InventoryItem Material(InventoryItem source, string name, string description, MeshBuilder model)
        {
            InventoryItem item = Clone(source, name, description);
            item.scale = 1f;
            item.type = InventoryItem.ItemType.Item;
            item.max = 69;
            ApplyModel(item, model, 0.55f);
            item.sprite = IconFactory.Render(name, model, IconFactory.ObjectView, 0f, FallbackModels.Outline);
            return item;
        }

        internal static InventoryItem Trophy(InventoryItem source, string name, string description, MeshBuilder model)
        {
            InventoryItem item = Material(source, name, description, model);
            item.sprite = IconFactory.Render(name, model, Quaternion.Euler(-8f, 14f, 0f), 0f, FallbackModels.Outline);
            item.important = true;                 // never despawns on the ground
            return item;
        }

        private static void Smelts(InventoryItem ore, InventoryItem result, float seconds)
        {
            ore.processable = true;
            ore.processType = InventoryItem.ProcessType.Smelt;
            ore.processedItem = result;
            ore.processTime = seconds;
        }

        internal static InventoryItem Weapon(InventoryItem source, string name, string description, MeshBuilder model, int damage, float speed, float range)
        {
            InventoryItem item = Clone(source, name, description);
            item.scale = 1f;
            item.positionOffset = Vector3.zero;
            item.attackDamage = damage;
            item.attackSpeed = speed;
            item.attackRange = range;
            item.sharpness = 1f;
            item.swingFx = true;
            item.attackTypes = new MobType.Weakness[0];
            ApplyModel(item, model, 0.5f);
            item.sprite = IconFactory.RenderWeapon(name, model, IconFactory.WeaponView, FallbackModels.Outline);
            return item;
        }

        private static InventoryItem CreateArmor(ItemManager manager, ArmorPieceDef piece)
        {
            InventoryItem source = ItemRegistry.FindVanilla(manager, piece.BaseItem);
            if (source == null) return null;
            InventoryItem item = Clone(source, piece.Name, piece.Description);
            item.armor = piece.Armor;
            item.armorComponent = PhasiumSet.CreateSetText(SetBonusText);

            var material = new Material(source.material) { name = piece.Name };
            if (material.HasProperty("_Color")) material.color = new Color(0.86f, 0.84f, 1f);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", null);
            if (material.HasProperty("_EmissionColor"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", new Color(0.10f, 0.16f, 0.34f));
            }
            item.material = ItemRegistry.Keep(material);

            // Dark indigo shadows, pearl midtones, icy highlights.
            Color shadow = new Color(0.20f, 0.14f, 0.46f), middle = new Color(0.68f, 0.62f, 1f), light = new Color(0.86f, 1f, 1f);
            item.sprite = IconFactory.Recolor(piece.Name, source.sprite, (c, u, v) =>
            {
                float value = Mathf.Clamp01(Mathf.Max(c.r, Mathf.Max(c.g, c.b)) * 1.5f);
                return value < 0.5f ? Color.Lerp(shadow, middle, value * 2f) : Color.Lerp(middle, light, value * 2f - 1f);
            });
            return item;
        }
    }
}
