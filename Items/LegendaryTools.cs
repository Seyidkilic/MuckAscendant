using System;
using System.Collections.Generic;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>One tool modelled in the embedded bundle (katana, axe, pickaxe).</summary>
    public sealed class LegendaryToolDef
    {
        public string PrefabName;
        public string BaseItem;               // vanilla item that provides the defaults
        public string TabAnchor;
        public string Name;
        public string Description;

        public int AttackDamage;
        public int ResourceDamage;
        public float AttackSpeed;
        public float AttackRange;
        public float Sharpness;
        public bool MaxTier;                  // harvests every tier

        public Vector3 HoldRotation;
        public float RollZ;
        public float Length;                  // longest side of the finished model in game units
        public float Thickness = 1f;
        public Func<MeshBuilder> FallbackModel;

        public int GemIndex;                  // BossGems entry needed for the recipe

        public InventoryItem Item;
    }

    public static class LegendaryTools
    {
        private const string Station = "Anvil";
        private const int RubyCost = 10;
        private const int WoodCost = 25;

        public static readonly LegendaryToolDef Katana = new LegendaryToolDef
        {
            PrefabName = "katana", BaseItem = "Adamantite Sword", TabAnchor = "Adamantite Sword",
            Name = "Soulrender Katana", Description = "Forged from star-tempered steel. Cleaves through mortal flesh with devastating precision.",
            AttackDamage = 150, ResourceDamage = 450, AttackSpeed = 1f, AttackRange = 6f, Sharpness = 100f,
            HoldRotation = new Vector3(0f, 7f, 75f), RollZ = 90f, Length = 3.3f, Thickness = 1.5f,
            FallbackModel = FallbackModels.Katana, GemIndex = BossGems.Blue
        };

        // Stats come from the Adamantite Axe (40 damage, x3 as designed). The old automatic choice of the
        // "highest tier axe" picked the hidden joke item "milk", which made this axe deal 45 instead of 120.
        public static readonly LegendaryToolDef Axe = new LegendaryToolDef
        {
            PrefabName = "axe", BaseItem = "Adamantite Axe", TabAnchor = "Adamantite Axe",
            Name = "Titan Cleaver Axe", Description = "A razor-edged heavy war axe that fells ancient trees and shatters armor in a single swing.",
            AttackDamage = 120, ResourceDamage = 100, AttackSpeed = 1f, AttackRange = 0f, Sharpness = 0.8f, MaxTier = true,
            HoldRotation = new Vector3(0f, 7f, 75f), RollZ = 90f, Length = 2f,
            FallbackModel = FallbackModels.Axe, GemIndex = BossGems.Orange
        };

        public static readonly LegendaryToolDef Pickaxe = new LegendaryToolDef
        {
            PrefabName = "pickaxe", BaseItem = "Adamantite Pickaxe", TabAnchor = "Adamantite Pickaxe",
            Name = "Starbreaker Pickaxe", Description = "Reinforced with cosmic alloy. Pierces Obamium and Astral Crystals effortlessly.",
            AttackDamage = 120, ResourceDamage = 100, AttackSpeed = 0.8f, AttackRange = 0f, Sharpness = 0.2f, MaxTier = true,
            HoldRotation = Vector3.zero, RollZ = 0f, Length = 1.8f,
            FallbackModel = FallbackModels.Pickaxe, GemIndex = BossGems.Red
        };

        public static readonly LegendaryToolDef[] All = { Katana, Axe, Pickaxe };

        public static int HighestTier(ItemManager manager)
        {
            int top = 0;
            foreach (InventoryItem item in manager.allItems.Values)
                if (item != null && item.tier > top) top = item.tier;
            return top;
        }

        public static void Register(ItemManager manager)
        {
            foreach (LegendaryToolDef def in All)
            {
                if (def.Item == null) Log.Guard("Building '" + def.Name + "'", () => Build(manager, def));
                if (def.Item != null) ItemRegistry.Register(manager, def.Item, def.TabAnchor);
            }
        }

        /// <summary>Runs after the gems exist, because every tool needs one of them.</summary>
        public static void RegisterRecipes(ItemManager manager)
        {
            InventoryItem ruby = ItemRegistry.FindVanilla(manager, "Ruby");
            InventoryItem wood = ItemRegistry.FindVanilla(manager, "Dark Oak Wood");
            InventoryItem anvil = ItemRegistry.FindVanilla(manager, Station);
            foreach (LegendaryToolDef def in All)
            {
                if (def.Item == null) continue;
                ItemRegistry.SetRecipe(def.Item, anvil, 1,
                    ItemRegistry.Need(ruby, RubyCost),
                    ItemRegistry.Need(wood, WoodCost),
                    ItemRegistry.Need(BossGems.All[def.GemIndex].Item, 1));
            }
        }

        private static void Build(ItemManager manager, LegendaryToolDef def)
        {
            InventoryItem baseItem = ItemRegistry.FindVanilla(manager, def.BaseItem);
            if (baseItem == null) return;

            MeshBuilder model = BuildModel(def);
            Shader shader = baseItem.material != null ? baseItem.material.shader : Shader.Find("Standard");

            InventoryItem item = ItemRegistry.Keep(UnityEngine.Object.Instantiate(baseItem));
            item.name = def.Name;
            item.description = def.Description;
            item.scale = 1f;
            item.positionOffset = Vector3.zero;
            item.rotationOffset = def.HoldRotation;
            item.prefab = null;
            item.attackDamage = def.AttackDamage;
            item.resourceDamage = def.ResourceDamage;
            item.attackSpeed = def.AttackSpeed;
            item.attackRange = def.AttackRange;
            item.sharpness = def.Sharpness;
            item.swingFx = true;
            item.rarity = InventoryItem.ItemRarity.Rare;
            if (def.MaxTier) item.tier = HighestTier(manager);

            item.mesh = model.ToMesh(def.PrefabName + "_combined");
            item.material = model.ToMaterial(def.PrefabName, shader, 0.4f);
            item.sprite = IconFactory.RenderWeapon(def.Name, model, def.RollZ == 0f ? IconFactory.TopView : IconFactory.WeaponView, FallbackModels.Outline);
            def.Item = item;
        }

        private static MeshBuilder BuildModel(LegendaryToolDef def)
        {
            GameObject prefab = BundleLoader.GetPrefab(def.PrefabName);
            if (prefab != null)
            {
                MeshBuilder model = FromPrefab(prefab, def);
                if (model != null) return model;
            }
            Log.Warn("'" + def.Name + "' uses its built-in fallback model.");
            return def.FallbackModel();
        }

        // Merges all parts of the bundle prefab. Each part keeps its colour as one palette cell.
        private static MeshBuilder FromPrefab(GameObject prefab, LegendaryToolDef def)
        {
            var builder = new MeshBuilder();
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                var renderer = filter.GetComponent<MeshRenderer>();
                if (mesh == null || renderer == null) continue;
                if (!mesh.isReadable)
                {
                    Log.Error("Mesh '" + mesh.name + "' in the bundle is not readable (enable Read/Write in Unity).");
                    continue;
                }
                Material[] materials = renderer.sharedMaterials;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    Material material = materials.Length > 0 ? materials[Mathf.Min(sub, materials.Length - 1)] : null;
                    builder.Append(mesh, sub, toRoot * filter.transform.localToWorldMatrix, builder.AddColor(PartColor(material)));
                }
            }
            if (builder.TriangleCount == 0) return null;

            // The models stand upright (Y); the game expects weapons to point along Z.
            builder.Transform(Quaternion.Euler(0f, 0f, def.RollZ) * Quaternion.Euler(90f, 0f, 0f), Vector3.one, Vector3.zero);
            Vector3 size = builder.Bounds.size;
            float longest = Mathf.Max(size.x, size.y, size.z);
            float scale = longest > 0.00001f ? def.Length / longest : 1f;
            Vector3 factor = Vector3.one * (scale * def.Thickness);
            if (size.x >= size.y && size.x >= size.z) factor.x = scale;
            else if (size.y >= size.z) factor.y = scale;
            else factor.z = scale;
            return builder.Transform(Quaternion.identity, factor, Vector3.zero);
        }

        // Unpainted (white) or black materials get a colour from their name, as authored for this bundle.
        private static Color PartColor(Material material)
        {
            Color color = material != null && material.HasProperty("_Color") ? material.color : Color.white;
            float luminance = 0.299f * color.r + 0.587f * color.g + 0.114f * color.b;
            bool unpainted = luminance < 0.08f || (color.r > 0.95f && color.g > 0.95f && color.b > 0.95f);
            if (!unpainted) return new Color(color.r, color.g, color.b, 1f);

            string name = material != null ? material.name.ToLowerInvariant() : "";
            if (name.Contains("wood")) return FallbackModels.Wood;
            if (name.Contains("steel")) return FallbackModels.Steel;
            if (name.Contains("blade")) return FallbackModels.BladeSteel;
            if (name.Contains("grip") || name.Contains("handle")) return FallbackModels.Grip;
            if (name.Contains("gold")) return FallbackModels.Gold;
            return FallbackModels.Steel;
        }
    }
}

