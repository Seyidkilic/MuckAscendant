using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Systems
{
    /// <summary>Damage dealt by abilities, plus the hooks that set bonuses and charms listen to.</summary>
    public static class Combat
    {
        // Two buffers: a hit from the first loop can crit and search for a chain target while the loop still runs.
        private static readonly List<HitableMob> areaTargets = new List<HitableMob>(32);
        private static readonly List<HitableMob> chainTargets = new List<HitableMob>(32);
        private static float cachedStrength = 1f, strengthUntil;
        private static bool chaining;

        /// <summary>True while an ability (not a weapon swing or arrow) is hitting: ignores physical resistance.</summary>
        public static bool MagicHit { get; private set; }

        public static void Init() { Session.Starting += () => strengthUntil = 0f; }

        private static float Strength
        {
            get
            {
                // The game's getter writes to the log on each call; one lookup per cast is enough.
                if (Time.time > strengthUntil)
                {
                    cachedStrength = PowerupInventory.Instance != null ? PowerupInventory.Instance.GetStrengthMultiplier(null) : 1f;
                    strengthUntil = Time.time + 0.5f;
                }
                return cachedStrength;
            }
        }

        /// <summary>Hits a mob with ability damage: scaled by strength, can crit, half of the normal lifesteal.</summary>
        public static int Deal(HitableMob mob, float baseDamage, HitEffect look = HitEffect.Normal)
        {
            if (mob == null || mob.hp <= 0 || PowerupInventory.Instance == null) return 0;
            bool crit = Random.value < PowerupInventory.Instance.GetCritChance();
            double damage = (double)baseDamage * ModConfig.AbilityDamageMultiplier.Value * Strength * Random.Range(0.9f, 1.1f) * (crit ? 2.0 * OpEffects.CritDamage : 1.0);
            int amount = (int)System.Math.Max(1.0, System.Math.Min(OpEffects.MaxHit, damage));
            Strike(mob, amount, crit ? HitEffect.Crit : look);
            float lifesteal = PowerupInventory.Instance.GetLifestealMultiplier();
            if (lifesteal > 0f && PlayerStatus.Instance != null) PlayerStatus.Instance.Heal(Mathf.CeilToInt(amount * lifesteal * 0.5f));
            if (crit) PowerupInventory.Instance.StartJuice();
            return amount;
        }

        public static int DealAround(Vector3 center, float radius, float baseDamage, HitEffect look = HitEffect.Normal)
        {
            GameRefs.CollectMobs(center, radius, areaTargets);
            for (int i = 0; i < areaTargets.Count; i++) Deal(areaTargets[i], baseDamage, look);
            return areaTargets.Count;
        }

        private static readonly List<HitableMob> lightningTargets = new List<HitableMob>(32);

        /// <summary>Lightning that jumps from a struck enemy to the nearest others. Hits without critical or chain effects.</summary>
        public static void Chain(HitableMob from, int damage, int jumps)
        {
            var struck = new List<HitableMob> { from };
            HitableMob current = from;
            for (int i = 0; i < jumps; i++)
            {
                HitableMob next = null;
                float best = float.MaxValue;
                GameRefs.CollectMobs(current.transform.position, 14f, lightningTargets);
                foreach (HitableMob other in lightningTargets)
                {
                    float sqr = (other.transform.position - current.transform.position).sqrMagnitude;
                    if (struck.Contains(other) || sqr >= best) continue;
                    best = sqr;
                    next = other;
                }
                // Alone, the enemy is struck once itself.
                if (next == null && i > 0) return;
                Vector3 start = GameRefs.BodyCenter(current);
                if (next == null)
                {
                    next = from;
                    start += Vector3.up * 12f;
                }
                PlayerFx.Play(PlayerFxKind.Lightning, start, GameRefs.BodyCenter(next));
                Strike(next, damage, HitEffect.Electro);
                if (next == from) return;
                struck.Add(next);
                current = next;
            }
        }

        private static void Strike(HitableMob mob, int damage, HitEffect look)
        {
            bool previous = MagicHit;
            MagicHit = true;
            try { mob.Hit(damage, 1f, (int)look, GameRefs.BodyCenter(mob), (int)PlayerStatus.WeaponHitType.Melee); }
            finally { MagicHit = previous; }
        }

        private static void OnCrit(HitableMob mob, int damage)
        {
            SetBonuses.OnCrit(damage);
            int prisms = CharmRegistry.Owned(CharmRegistry.StarlightPrism);
            if (prisms <= 0 || chaining) return;

            chaining = true;
            try
            {
                HitableMob target = null;
                float best = float.MaxValue;
                GameRefs.CollectMobs(mob.transform.position, 14f, chainTargets);
                foreach (HitableMob other in chainTargets)
                {
                    float sqr = (other.transform.position - mob.transform.position).sqrMagnitude;
                    if (other == mob || sqr >= best) continue;
                    best = sqr;
                    target = other;
                }
                // Against a lone boss the star comes back at reduced strength instead of doing nothing.
                float share = (target != null ? 0.4f : 0.2f) + 0.1f * (prisms - 1);
                Vector3 from = GameRefs.BodyCenter(mob) + Vector3.up * 2f;
                if (target == null) target = mob;
                PlayerFx.Play(PlayerFxKind.Star, from, GameRefs.BodyCenter(target));
                Strike(target, Mathf.Max(1, Mathf.RoundToInt(damage * Mathf.Min(1f, share))), HitEffect.Electro);
            }
            finally { chaining = false; }
        }

        // Only the attacking player's own game calls Hit(); mob attacks use hitWeaponType -1.
        [HarmonyPatch(typeof(HitableMob), "Hit")]
        private static class MobHitPatch
        {
            private static void Postfix(HitableMob __instance, int damage, int hitEffect, int hitWeaponType)
            {
                if (__instance != null && hitEffect == (int)HitEffect.Crit && hitWeaponType >= 0 && damage > 0 && Session.InGame)
                    Log.Guard("Crit effects", () => OnCrit(__instance, damage));
            }
        }

        [HarmonyPatch(typeof(PlayerStatus), "AddKill")]
        private static class KillPatch
        {
            private static void Postfix(PlayerStatus __instance, Mob mob)
            {
                try
                {
                    if (__instance == null || !Session.LocalPlayerAlive) return;
                    int siphons = CharmRegistry.Owned(CharmRegistry.VoidSiphon);
                    if (siphons <= 0) return;
                    int heal = Mathf.CeilToInt(__instance.maxHp * (0.03f + 0.02f * siphons));
                    __instance.Heal(heal);
                    Cooldowns.ReduceAll(Mathf.Min(3f, 0.5f + 0.5f * siphons));
                    if (mob != null) PlayerFx.Play(PlayerFxKind.Siphon, GameRefs.BodyCenter(mob), PlayerMovement.Instance.transform.position);
                }
                catch (System.Exception e) { Log.PatchFailed("PlayerStatus.AddKill", e); }
            }
        }

        [HarmonyPatch(typeof(PlayerStatus), "HandleDamage")]
        private static class PlayerDamagePatch
        {
            private static bool Prefix(PlayerStatus __instance, ref int damageTaken, int damageType, int damageFromPlayer)
            {
                // On any failure the hit is handled by the game as usual: never lose or double a hit.
                int original = damageTaken;
                try
                {
                    if (__instance == null || damageTaken <= 0 || __instance.IsPlayerDead() || PlayerMovement.Instance == null) return true;
                    bool fromEnemy = damageType != (int)PlayerStatus.DamageType.Drown;
                    if (fromEnemy)
                    {
                        if (StatusEffects.Invulnerable)
                        {
                            FloatingText.Show(InFrontOfPlayer(), "IMMUNE", Color.white, 0.8f);
                            return false;
                        }
                        // The player's own id stands for monsters; those hits were judged before they were sent.
                        if (damageFromPlayer >= 0 && LocalClient.instance != null && damageFromPlayer != LocalClient.instance.myId)
                            damageTaken = Shields.JudgePlayerHit(damageTaken, damageFromPlayer);
                        if (damageTaken <= 0) return false;
                        damageTaken = SetBonuses.Absorb(damageTaken);
                        if (damageTaken <= 0) return false;
                    }
                    return damageTaken < __instance.hp + __instance.shield || !Charms.TryRevive(__instance);
                }
                catch (System.Exception e)
                {
                    Log.PatchFailed("PlayerStatus.HandleDamage", e);
                    damageTaken = original;
                    return true;
                }
            }
        }

        public static Vector3 InFrontOfPlayer()
        {
            Transform camera = PlayerMovement.Instance != null ? PlayerMovement.Instance.playerCam : null;
            if (camera == null) return PlayerMovement.Instance != null ? PlayerMovement.Instance.transform.position + Vector3.up * 2f : Vector3.zero;
            return camera.position + camera.forward * 4f + Vector3.up * 0.2f;
        }
    }

    public static class Charms
    {
        private const float NovaRadius = 12f, NovaDamage = 300f, ReviveHealth = 0.35f;

        /// <summary>Phoenix Ember: called when a hit would kill the player. Returns true if the hit was cancelled.</summary>
        public static bool TryRevive(PlayerStatus status)
        {
            int embers = CharmRegistry.Owned(CharmRegistry.PhoenixEmber);
            if (embers <= 0 || !Cooldowns.Phoenix.Ready) return false;
            Cooldowns.Phoenix.Start(ModConfig.PhoenixCooldown.Value * Mathf.Pow(0.85f, embers - 1));
            status.hp = Mathf.Max(1f, status.maxHp * ReviveHealth);
            StatusEffects.Protect(1.5f);
            Vector3 position = PlayerMovement.Instance.transform.position;
            PlayerFx.Play(PlayerFxKind.Phoenix, position, position);
            Combat.DealAround(position, NovaRadius, NovaDamage);
            FloatingText.Show(Combat.InFrontOfPlayer(), "REBORN!", Cooldowns.Phoenix.Accent, 1.4f);
            return true;
        }
    }
}
