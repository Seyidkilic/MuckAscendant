using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.WorldGen
{
    /// <summary>
    /// Structure multipliers the world of this match is generated with. Normally the local settings; in a lobby the
    /// host publishes its own (or a loaded save's) values, so every player generates exactly the same island.
    /// </summary>
    public static class WorldGenSettings
    {
        private static bool overridden;
        private static float boss, battle, chest;

        public static float BossShrines { get { return overridden ? boss : ModConfig.BossShrineMultiplier.Value; } }
        public static float BattleShrines { get { return overridden ? battle : ModConfig.BattleShrineMultiplier.Value; } }
        public static float LootChests { get { return overridden ? chest : ModConfig.LootChestMultiplier.Value; } }

        public static bool Overridden { get { return overridden; } }

        public static void Init()
        {
            Session.Ended += Clear;
        }

        public static void Set(float bossShrines, float battleShrines, float lootChests)
        {
            overridden = true;
            boss = Mathf.Clamp(bossShrines, 1f, 20f);
            battle = Mathf.Clamp(battleShrines, 1f, 20f);
            chest = Mathf.Clamp(lootChests, 1f, 20f);
        }

        public static void Clear() { overridden = false; }

        /// <summary>"boss;battle;chest" with invariant numbers, as stored in lobby data.</summary>
        public static string Encode(float bossShrines, float battleShrines, float lootChests)
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            return bossShrines.ToString("R", culture) + ";" + battleShrines.ToString("R", culture) + ";" + lootChests.ToString("R", culture);
        }

        public static bool TryDecode(string text, out float bossShrines, out float battleShrines, out float lootChests)
        {
            bossShrines = battleShrines = lootChests = 1f;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Split(';');
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            const System.Globalization.NumberStyles style = System.Globalization.NumberStyles.Float;
            return parts.Length == 3
                && float.TryParse(parts[0], style, culture, out bossShrines) && !float.IsNaN(bossShrines)
                && float.TryParse(parts[1], style, culture, out battleShrines) && !float.IsNaN(battleShrines)
                && float.TryParse(parts[2], style, culture, out lootChests) && !float.IsNaN(lootChests);
        }
    }

    /// <summary>
    /// Raises the number of boss shrines, battle shrines and loot chests on the map. Any spawner that contains a
    /// coloured Guardian shrine is left completely alone (exactly one set of those is needed to finish the game).
    /// </summary>
    public static class StructureBoost
    {
        private enum Category { None, Boss, Battle, Chest, Guardian }

        private delegate GameObject SpawnTree(ResourceGenerator generator, Vector3 position);

        private static readonly HashSet<int> processed = new HashSet<int>();
        private static readonly Dictionary<int, float> forestPasses = new Dictionary<int, float>();

        private static readonly SpawnTree spawnTree = CreateSpawnTree();
        private static readonly AccessTools.FieldRef<ResourceGenerator, ConsistentRandom> randomGen = GameRefs.Field<ResourceGenerator, ConsistentRandom>("randomGen");
        private static readonly AccessTools.FieldRef<ResourceGenerator, int> density = GameRefs.Field<ResourceGenerator, int>("density");
        private static readonly AccessTools.FieldRef<ResourceGenerator, int> totalResources = GameRefs.Field<ResourceGenerator, int>("totalResources");

        public static void Init()
        {
            // Unity reuses instance ids between scenes, so stale entries could skip or double a generator.
            Session.Starting += () => { processed.Clear(); forestPasses.Clear(); };
            WorldGenSettings.Init();
        }

        private static SpawnTree CreateSpawnTree()
        {
            var method = AccessTools.Method(typeof(ResourceGenerator), "SpawnTree");
            return method == null ? null : AccessTools.MethodDelegate<SpawnTree>(method);
        }

        private static Category Classify(GameObject prefab)
        {
            if (prefab == null) return Category.None;
            if (prefab.GetComponentInChildren<ShrineGuardian>(true) != null) return Category.Guardian;
            if (prefab.GetComponentInChildren<ShrineBoss>(true) != null) return Category.Boss;
            if (prefab.GetComponentInChildren<ShrineInteractable>(true) != null) return Category.Battle;
            if (prefab.GetComponentInChildren<LootContainerInteract>(true) != null) return Category.Chest;
            return Category.None;
        }

        private static float MultiplierFor(Category category)
        {
            switch (category)
            {
                case Category.Boss: return WorldGenSettings.BossShrines;
                case Category.Battle: return WorldGenSettings.BattleShrines;
                case Category.Chest: return WorldGenSettings.LootChests;
                default: return 1f;
            }
        }

        // Calculates how much the total count has to grow so that every category grows by exactly its own factor,
        // and adjusts the spawn weights if the factors differ. Returns 1 when nothing should change.
        private static float Prepare(StructureSpawner.WeightedSpawn[] list, string owner)
        {
            if (list == null || list.Length == 0) return 1f;
            var factors = new float[list.Length];
            float weight = 0f, scaledWeight = 0f;
            bool relevant = false;
            for (int i = 0; i < list.Length; i++)
            {
                Category category = Classify(list[i] != null ? list[i].prefab : null);
                if (category == Category.Guardian) return 1f;
                relevant |= category != Category.None;
                factors[i] = MultiplierFor(category);
                if (list[i] == null) continue;
                weight += Mathf.Max(0f, list[i].weight);
                scaledWeight += Mathf.Max(0f, list[i].weight) * factors[i];
            }
            if (!relevant || weight <= 0f || scaledWeight <= 0f) return 1f;

            float ratio = scaledWeight / weight;
            if (ratio <= 1.001f) return 1f;
            for (int i = 0; i < list.Length; i++)
                if (list[i] != null) list[i].weight = Mathf.Max(0f, list[i].weight) * factors[i];
            Log.Debug("StructureBoost: " + owner + " x" + ratio.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            return ratio;
        }

        // Same loop as ResourceGenerator.GenerateForest, repeated for the requested number of passes. All random
        // numbers come from the generator's own seeded stream, so every client builds the same world.
        private static void GenerateForest(ResourceGenerator g, float passes)
        {
            int offset = g.forceSeedOffset != -1 ? g.forceSeedOffset : ResourceManager.GetNextGenOffset();
            float[,] heights = g.mapGenerator.GeneratePerlinNoiseMap(GameManager.GetSeed());
            float[,] noise = g.mapGenerator.GeneratePerlinNoiseMap(g.noiseData, GameManager.GetSeed() + offset, g.useFalloffMap);

            g.width = heights.GetLength(0);
            g.height = heights.GetLength(1);
            float left = (g.width - 1) / -2f, top = (g.height - 1) / 2f;
            AccessTools.PropertySetter(typeof(ResourceGenerator), "topLeftX").Invoke(g, new object[] { left });
            AccessTools.PropertySetter(typeof(ResourceGenerator), "topLeftZ").Invoke(g, new object[] { top });
            g.resources = new List<GameObject>[g.drawChunks.nChunks];
            for (int i = 0; i < g.resources.Length; i++) g.resources[i] = new List<GameObject>();

            int spawned = 0;
            try
            {
                int full = Mathf.Max(1, Mathf.FloorToInt(passes));
                for (int pass = 0; pass < full || (spawned < g.minSpawnAmount && pass < 100); pass++)
                    spawned += Pass(g, heights, noise, left, top, g.height);
                // A fractional factor scans only that fraction of the map once more.
                float rest = passes - Mathf.Floor(passes);
                if (rest > 0.001f) spawned += Pass(g, heights, noise, left, top, Mathf.CeilToInt(g.height * rest));
            }
            catch (Exception e)
            {
                // Objects placed so far already own ids: keep them instead of generating a second, overlapping set.
                Log.Error("Boosted world generation stopped early at '" + g.name + "': " + e);
            }

            totalResources(g) = spawned;
            g.drawChunks.InitChunks(g.resources);
            g.drawChunks.totalTrees = spawned;
        }

        private static int Pass(ResourceGenerator g, float[,] heights, float[,] noise, float left, float top, int rows)
        {
            ConsistentRandom random = randomGen(g);
            int step = Mathf.Max(1, density(g)), spawned = 0;
            for (int j = 0; j < g.height && j < rows; j += step)
                for (int k = 0; k < g.width; k += step)
                {
                    if (heights[k, j] < g.minSpawnHeight || heights[k, j] > g.maxSpawnHeight || noise[k, j] < g.spawnThreshold) continue;
                    float chance = (noise[k, j] - g.spawnThreshold) / (1f - g.spawnThreshold);
                    if (g.noiseDistribution.Evaluate((float)random.NextDouble()) <= 1f - chance) continue;

                    Vector3 position = new Vector3(left + k, 100f, top - j) * g.worldScale;
                    position += new Vector3(random.Next(-g.randPos, g.randPos), 0f, random.Next(-g.randPos, g.randPos));
                    RaycastHit hit;
                    if (!Physics.Raycast(position, Vector3.down, out hit, 1200f)) continue;
                    position.y = hit.point.y;
                    int chunk = Mathf.Min(g.drawChunks.FindChunk(k, j), g.drawChunks.nChunks - 1);
                    g.resources[chunk].Add(spawnTree(g, position));
                    spawned++;
                }
            return spawned;
        }

        [HarmonyPatch(typeof(StructureSpawner), "Start")]
        private static class StructureSpawnerPatch
        {
            private static void Prefix(StructureSpawner __instance)
            {
                if (!processed.Add(__instance.GetInstanceID())) return;
                Log.Guard("StructureBoost", () =>
                {
                    float ratio = Prepare(__instance.structurePrefabs, __instance.name);
                    __instance.nShrines = Mathf.RoundToInt(__instance.nShrines * ratio);
                });
            }
        }

        [HarmonyPatch(typeof(ResourceGenerator), "Start")]
        private static class ResourceGeneratorStartPatch
        {
            private static void Prefix(ResourceGenerator __instance)
            {
                if (spawnTree == null || randomGen == null || density == null || totalResources == null) return;
                if (!processed.Add(__instance.GetInstanceID())) return;
                Log.Guard("StructureBoost", () =>
                {
                    float ratio = Prepare(__instance.resourcePrefabs, __instance.name);
                    if (ratio > 1.001f) forestPasses[__instance.GetInstanceID()] = ratio;
                });
            }
        }

        [HarmonyPatch(typeof(ResourceGenerator), "GenerateForest")]
        private static class GenerateForestPatch
        {
            private static bool Prefix(ResourceGenerator __instance)
            {
                float passes;
                if (__instance == null || !forestPasses.TryGetValue(__instance.GetInstanceID(), out passes)) return true;
                // Failures inside the passes are handled there; a failure before the first object exists falls back
                // to the game's own generator, so the world is never left empty.
                if (__instance.mapGenerator == null || __instance.drawChunks == null) return true;
                try { GenerateForest(__instance, passes); }
                catch (Exception e)
                {
                    Log.PatchFailed("ResourceGenerator.GenerateForest", e);
                    return __instance.resources == null;
                }
                return false;
            }
        }
    }
}
