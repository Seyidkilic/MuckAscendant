using System;
using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>
    /// Spawns archetypes through the game's own mob packets. What the mob is travels inside the "guardianType" number,
    /// which is unused for everything except Guardian shrines, so host and clients always build the same creature.
    /// </summary>
    public static class EliteSpawner
    {
        // code = (kind + 1) * 100,000,000 + scale% * 100,000 + damage%
        private const int KindUnit = 100000000;
        private const int ScaleUnit = 100000;

        /// <summary>
        /// Host only. Returns the mob id, or -1 if nothing was spawned. <paramref name="exact"/> keeps the given height
        /// (a floor inside a tower) instead of moving the monster to the ground.
        /// </summary>
        public static int Spawn(ArchetypeDef def, Vector3 position, Mob.BossType bossType = Mob.BossType.BossShrine, bool exact = false)
        {
            if (!LocalClient.serverOwner || def == null || MobManager.Instance == null || MobSpawner.Instance == null || def.Mob == null) return -1;

            // Every caller passes a point near the ground; snapping it keeps bosses from appearing inside the terrain
            // (they would fall through it) or in mid-air on top of trees and buildings.
            Vector3 ground, normal;
            if (!exact && GameRefs.GroundAt(position, out ground, out normal) && Mathf.Abs(ground.y - position.y) < 25f) position = ground + Vector3.up * 0.2f;

            bool raid = def.Kind == ArchetypeKind.VoidSovereign;
            raid |= def.Kind == ArchetypeKind.SkyWarden;
            float health = def.Health * (raid ? RaidHealth() : def.IsMiniBoss ? MiniBossHealth() : 1f);
            float damage = def.IsMiniBoss ? ModConfig.MiniBossDamageMultiplier.Value : ModConfig.RaidBossDamageMultiplier.Value;
            int id = MobManager.Instance.GetNextId();
            int code = Encode(def.Kind, ModConfig.MiniBossScale.Value * def.Scale, damage);
            MobSpawner.Instance.ServerSpawnNewMob(id, def.Mob.id, position, 1f, health, bossType, code);
            Log.Debug("Spawned " + def.Name + " (mob " + id + ") at " + position + ", health x" + health);
            return id;
        }

        private static float MiniBossHealth()
        {
            return HealthCurve() * ModConfig.MiniBossHpMultiplier.Value * (0.85f + 0.15f * Mathf.Max(1, GameRefs.LivingPlayers()));
        }

        private static float RaidHealth()
        {
            return ModConfig.RaidBossHpMultiplier.Value * (0.5f + 0.5f * Mathf.Max(1, GameRefs.LivingPlayers()));
        }

        // The game's own health curve gets steep after day 10, so the mini-boss factor on top of it shrinks.
        private static float HealthCurve()
        {
            int day = Session.Day;
            return day >= 15 ? 2f : day >= 10 ? 2.75f : 3.75f;
        }

        public static int Encode(ArchetypeKind kind, float scale, float damage)
        {
            return ((int)kind + 1) * KindUnit
                + Mathf.Clamp(Mathf.RoundToInt(scale * 100f), 10, 999) * ScaleUnit
                + Mathf.Clamp(Mathf.RoundToInt(damage * 100f), 1, ScaleUnit - 1);
        }

        private static bool TryDecode(int code, out ArchetypeKind kind, out float scale, out float damage)
        {
            kind = default(ArchetypeKind);
            scale = damage = 1f;
            if (code < KindUnit) return false;
            kind = (ArchetypeKind)(code / KindUnit - 1);
            scale = code % KindUnit / ScaleUnit / 100f;
            damage = code % ScaleUnit / 100f;
            return true;
        }

        [HarmonyPatch(typeof(MobSpawner), "SpawnMob")]
        private static class SpawnMobPatch
        {
            // Must never throw: the game would then not create the mob at all and lose track of its id.
            private static void Prefix(ref int guardianType, out int __state)
            {
                __state = guardianType;
                if (guardianType >= KindUnit) guardianType = -1;
            }

            private static void Postfix(int mobId, int __state)
            {
                try
                {
                    ArchetypeKind kind;
                    float scale, damage;
                    Mob mob;
                    if (!TryDecode(__state, out kind, out scale, out damage) || MobManager.Instance == null || MobManager.Instance.mobs == null
                        || !MobManager.Instance.mobs.TryGetValue(mobId, out mob) || mob == null) return;
                    ArchetypeDef def = Archetypes.Get(kind);
                    if (def == null)
                    {
                        Log.Warn("Unknown archetype " + (int)kind + " (different mod version in the lobby?)");
                        return;
                    }
                    if (mob.GetComponent<EliteMob>() != null) return;
                    Log.Guard("Creating " + def.Name, () => mob.gameObject.AddComponent<EliteMob>().Setup(mob, def, scale, damage));
                }
                catch (Exception e) { Log.PatchFailed("MobSpawner.SpawnMob", e); }
            }
        }
    }
}
