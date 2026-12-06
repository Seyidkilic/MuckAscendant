using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Systems
{
    /// <summary>
    /// Host-side difficulty on top of the game's own curve. Health, damage and loot grow with the days that have passed
    /// and with the equipment of the living players, so a well geared group meets stronger but more rewarding enemies.
    /// </summary>
    public sealed class ProgressionScaler : MonoBehaviour
    {
        public const float MaxTier = 6f;
        private const float FreeTier = 2f;                          // up to steel gear nothing changes
        private const float ArmorPerTier = 11f, DamagePerTier = 30f; // Astral armor and the legendary weapons are tier 6

        private static readonly Dictionary<int, int> bestWeapon = new Dictionary<int, int>();
        private static float nextUpdate;

        public static float GearTier { get; private set; }
        public static float Health { get; private set; } = 1f;
        public static float Damage { get; private set; } = 1f;
        public static float Loot { get; private set; } = 1f;

        private void Awake() { Session.Starting += ResetState; }

        private static void ResetState()
        {
            bestWeapon.Clear();
            GearTier = 0f;
            Health = Damage = Loot = 1f;
            nextUpdate = 0f;
        }

        private void Update()
        {
            if (Time.unscaledTime < nextUpdate) return;
            nextUpdate = Time.unscaledTime + 1f;
            if (Session.IsHost && Session.InGame) Recalculate();
        }

        public static void Recalculate()
        {
            GearTier = AverageTier();
            bool active = ModConfig.ScalingEnabled.Value && GameManager.gameSettings.gameMode == GameSettings.GameMode.Survival;
            float days = active ? Mathf.Max(0, Session.Day - ModConfig.ScalingStartDay.Value) : 0f;
            float gear = active ? Mathf.Max(0f, GearTier - FreeTier) : 0f;
            Health = Mathf.Clamp(1f + days * ModConfig.HpPerDay.Value + gear * ModConfig.HpPerGearTier.Value, 1f, ModConfig.MaxHpScale.Value);
            Damage = Mathf.Clamp(1f + days * ModConfig.DamagePerDay.Value + gear * ModConfig.DamagePerGearTier.Value, 1f, ModConfig.MaxDamageScale.Value);
            Loot = Mathf.Clamp(1f + days * ModConfig.LootPerDay.Value + gear * ModConfig.LootPerGearTier.Value, 1f, ModConfig.MaxLootScale.Value);
            // Endless Ascendant Mode goes beyond the progression limits.
            Health *= PostGame.EndlessMode.HealthFactor;
            Damage *= PostGame.EndlessMode.DamageFactor;
            Loot *= PostGame.EndlessMode.LootFactor;
        }

        // The average of the living players: one fully equipped friend does not make the night deadly for a newcomer.
        private static float AverageTier()
        {
            float sum = 0f;
            int count = 0;
            if (GameManager.players == null || Server.clients == null) return 0f;
            foreach (PlayerManager player in GameManager.players.Values)
            {
                Client client;
                // A player who left in the middle of the match leaves an empty (null) slot behind.
                if (player == null || player.dead || !Server.clients.TryGetValue(player.id, out client) || client == null || client.player == null) continue;
                int weapon;
                bestWeapon.TryGetValue(player.id, out weapon);
                float armorTier = Mathf.Clamp(client.player.totalArmor / ArmorPerTier, 0f, MaxTier);
                float weaponTier = Mathf.Clamp(weapon / DamagePerTier, 0f, MaxTier);
                sum += (armorTier + weaponTier) * 0.5f;
                count++;
            }
            return count > 0 ? sum / count : 0f;
        }

        // The best weapon a player has held, because putting it away must not make enemies weaker.
        [HarmonyPatch(typeof(ServerSend), "WeaponInHand")]
        private static class WeaponPatch
        {
            private static void Postfix(int fromClient, int objectID)
            {
                try
                {
                    InventoryItem item;
                    if (ItemManager.Instance == null || !ItemManager.Instance.allItems.TryGetValue(objectID, out item) || item == null) return;
                    int known;
                    if (!bestWeapon.TryGetValue(fromClient, out known) || item.attackDamage > known) bestWeapon[fromClient] = item.attackDamage;
                }
                catch (System.Exception e) { Log.PatchFailed("ServerSend.WeaponInHand", e); }
            }
        }

        // Scaled here, before the spawn is sent, so clients create the mob with exactly the same health.
        [HarmonyPatch(typeof(MobSpawner), "ServerSpawnNewMob")]
        private static class HealthPatch
        {
            private static void Prefix(MobSpawner __instance, int mobType, ref float bossMultiplier)
            {
                try
                {
                    if (Health <= 1f || __instance == null || __instance.allMobs == null || mobType < 0 || mobType >= __instance.allMobs.Length) return;
                    MobType type = __instance.allMobs[mobType];
                    if (type != null && type.behaviour != MobType.MobBehaviour.Neutral) bossMultiplier *= Health;
                }
                catch (System.Exception e) { Log.PatchFailed("MobSpawner.ServerSpawnNewMob", e); }
            }
        }

        // The host applies this multiplier to every hit by an enemy, for all players.
        [HarmonyPatch(typeof(GameManager), "MobDamageMultiplier")]
        private static class DamagePatch
        {
            private static void Postfix(ref float __result) { if (Damage > 0f) __result *= Damage; }
        }

        [HarmonyPatch(typeof(LootExtra), "DropMobLoot")]
        private static class LootPatch
        {
            private static void Prefix(ref float buffMultiplier) { buffMultiplier *= Mathf.Clamp(Loot, 1f, 10f); }
        }
    }
}
