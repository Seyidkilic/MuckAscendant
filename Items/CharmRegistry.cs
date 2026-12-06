using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>
    /// Three legendary charms. They are real powerups (they stack, show in the powerup bar and drop as orbs) but never
    /// appear in chests: the only sources are the Void Heart and, rarely, mini-bosses.
    /// </summary>
    public static class CharmRegistry
    {
        public static Powerup PhoenixEmber { get; private set; }
        public static Powerup VoidSiphon { get; private set; }
        public static Powerup StarlightPrism { get; private set; }

        private static readonly List<Powerup> all = new List<Powerup>();

        public static List<Powerup> Choices() { return new List<Powerup>(all); }

        public static Powerup Random() { return all.Count > 0 ? all[UnityEngine.Random.Range(0, all.Count)] : null; }

        public static bool IsCharm(Powerup powerup) { return all.Contains(powerup); }

        /// <summary>How many of a charm the local player owns.</summary>
        public static int Owned(Powerup charm)
        {
            PowerupInventory inventory = PowerupInventory.Instance;
            ItemManager items = ItemManager.Instance;
            if (charm == null || inventory == null || items == null || !items.stringToPowerupId.ContainsKey(charm.name)) return 0;
            return inventory.GetAmount(charm.name);
        }

        private static void CreateAll()
        {
            PhoenixEmber = Create("Phoenix Ember", "Survive a killing blow and erupt in flames. Recharges over time; extra charms recharge it faster.", AstralModels.PhoenixEmber(), new Color(0.22f, 0.04f, 0.02f));
            VoidSiphon = Create("Void Siphon", "Kills heal you and shorten your ability cooldowns.", AstralModels.VoidSiphon(), FallbackModels.Outline);
            StarlightPrism = Create("Starlight Prism", "Critical hits launch a star at another enemy nearby.", AstralModels.StarlightPrism(), FallbackModels.Outline);
        }

        private static Powerup Create(string name, string description, MeshBuilder model, Color outline)
        {
            var charm = ItemRegistry.Keep(ScriptableObject.CreateInstance<Powerup>());
            charm.name = name;
            charm.description = description;
            charm.tier = Powerup.PowerTier.Orange;
            charm.mesh = model.ToMesh(name);
            charm.material = model.ToMaterial(name, Shader.Find("Standard"), 0.5f);
            charm.sprite = IconFactory.Render(name, model, Quaternion.Euler(-6f, name == "Phoenix Ember" ? 0f : 16f, 0f), 0f, outline);
            all.Add(charm);
            return charm;
        }

        [HarmonyPatch(typeof(ItemManager), "InitAllPowerups")]
        private static class InitAllPowerupsPatch
        {
            private static void Postfix(ItemManager __instance)
            {
                Log.Guard("Charms", () =>
                {
                    if (all.Count == 0) CreateAll();
                    foreach (Powerup charm in all)
                    {
                        if (charm == null) continue;
                        int id = __instance.allPowerups.Count;
                        while (__instance.allPowerups.ContainsKey(id)) id++;
                        charm.id = id;
                        __instance.allPowerups.Add(id, charm);
                        __instance.stringToPowerupId[charm.name] = id;
                    }
                });
            }
        }
    }
}
