using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using MuckAscendant.Bosses;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Systems
{
    /// <summary>
    /// What the local player's OP-Ups do. Every number is computed as a double from <see cref="OpUpDef.Power"/> and
    /// limited before it reaches the game's int and float values, so no pile of stacks can overflow them.
    /// </summary>
    public sealed class OpEffects : MonoBehaviour
    {
        // The game adds base health, OP health, collected Dracula health and shield as int: together they stay below 2^31.
        private const double MaxHealth = 1e9, MaxShield = 4e8, MaxDracula = 4e8;
        private const float MaxDamageFactor = 500000f;         // times the strongest arrow or blade this stays below int.MaxValue
        public const int MaxHit = 1000000000;
        private const float FlightDelay = 0.3f, FlightSpeed = 9f;

        private static double Power(OpUpDef def) { return def != null ? def.Power : 0.0; }

        // ---------------------------------------------------------------- totals

        public static double BonusHealth { get { return HealthOf(PlayerDraculas, OpUps.ConsumedBy(OpUps.Dracula)); } }
        private static int PlayerDraculas { get { return OpUps.Dracula != null ? OpUps.Dracula.Stacks : 0; } }

        private static double HealthOf(int stacks, int consumed)
        {
            if (stacks <= 0) return 0.0;
            double growth = Math.Pow(OpUps.Growth, Math.Min(stacks - 1, 300));
            return Math.Min(MaxHealth, (800.0 * stacks + 50.0 * consumed) * growth);
        }

        private static double ShieldOf(int stacks, int consumed)
        {
            if (stacks <= 0) return 0.0;
            double growth = Math.Pow(OpUps.Growth, Math.Min(stacks - 1, 300));
            return Math.Min(MaxShield, (400.0 * stacks + 25.0 * consumed) * growth);
        }

        public static double BonusShield { get { return ShieldOf(OpUps.Pill != null ? OpUps.Pill.Stacks : 0, OpUps.ConsumedBy(OpUps.Pill)); } }
        public static double Speed { get { return Math.Min(8.0, OpUps.Soft(1.0 + 0.35 * Power(OpUps.Sneaker), 3.0)); } }
        public static double AttackSpeed { get { return Math.Min(10.0, OpUps.Soft(1.0 + 0.4 * Power(OpUps.Juice), 4.0)); } }
        public static double CritChance { get { return 0.25 * Power(OpUps.Horseshoe); } }
        public static double CritDamage
        {
            get
            {
                double power = Power(OpUps.Horseshoe);
                return 1.0 + 0.5 * power + Math.Max(0.0, 0.25 * power - 1.0);
            }
        }
        public static double Lifesteal { get { return 0.12 * Power(OpUps.Dagger); } }
        public static double Strength { get { return 1.0 + 0.6 * Power(OpUps.Dumbbell); } }
        public static double Shred { get { return 1.0 + 0.25 * Power(OpUps.Scope); } }
        /// <summary>0..0.95: share of armor and resistance that is ignored.</summary>
        public static double Penetration { get { return Math.Min(0.95, 1.0 - 1.0 / (1.0 + 0.6 * Power(OpUps.Scope))); } }
        public static double ProcChance { get { double power = Power(OpUps.Hammer); return power <= 0.0 ? 0.0 : Math.Min(1.0, 0.25 + 0.05 * power); } }
        public static double ProcDamage { get { return 0.4 * Power(OpUps.Hammer); } }
        public static int ProcTargets { get { return Power(OpUps.Hammer) <= 0.0 ? 0 : (int)Math.Min(8.0, 2.0 + Power(OpUps.Hammer)); } }
        public static double ExtraJumps { get { return OpUps.Frog != null ? Math.Min(1000.0, 2.0 * OpUps.Frog.Stacks) : 0.0; } }
        public static double FlightSeconds { get { double power = Power(OpUps.Frog); return power <= 0.0 ? 0.0 : OpUps.Soft(1.0 + 0.75 * power, 12.0); } }
        public static double ExecuteThreshold { get { double power = Power(OpUps.Berserk); return power <= 0.0 ? 0.0 : 0.5 * (1.0 - 1.0 / (1.0 + 0.2 * power)); } }
        public static float CooldownFactor { get { return (float)Math.Max(0.05, 1.0 / (1.0 + 0.3 * Power(OpUps.Adrenaline))); } }
        public static float ParryBonus { get { return (float)Math.Min(0.35, 0.05 * Power(OpUps.Adrenaline)); } }
        public static double DamageTaken { get { return Math.Max(0.001, 1.0 / (1.0 + 0.25 * Power(OpUps.Milk))); } }
        public static double Regeneration { get { return Math.Min(0.25, OpUps.Soft(0.004 * Power(OpUps.Broccoli), 0.1)); } }

        public static int ReduceIncoming(int damage)
        {
            return damage <= 0 ? damage : Mathf.Max(1, (int)Math.Ceiling(damage * DamageTaken));
        }

        /// <summary>A finite value inside the limits; anything broken becomes the lower limit.</summary>
        private static float Safe(double value, float min, float max)
        {
            return double.IsNaN(value) ? min : (float)Math.Max(min, Math.Min(max, value));
        }

        // ---------------------------------------------------------------- the game's formulas

        // The game reads the player's own powerups when no array is given. Consumed powerups are added back there, so the
        // normal effect of a consumed powerup is never lost.
        [HarmonyPatch]
        private static class OwnPowerupsPatch
        {
            private static IEnumerable<MethodBase> TargetMethods()
            {
                foreach (MethodInfo method in typeof(PowerupInventory).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    foreach (ParameterInfo parameter in method.GetParameters())
                        if (parameter.Name == "playerPowerups" && parameter.ParameterType == typeof(int[])) yield return method;
            }

            [HarmonyPriority(Priority.First)]
            private static void Prefix(ref int[] playerPowerups)
            {
                if (playerPowerups == null) playerPowerups = OpUps.Effective();
            }
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetHpMultiplier")]
        private static class HealthPatch
        {
            // Also used by the host for the health bars of other players; their consumed powerups are in their own array.
            private static void Postfix(int[] playerPowerups, ref int __result)
            {
                int stacks = OpUps.CountOf(playerPowerups, OpUps.Dracula);
                if (stacks > 0) __result = (int)Safe(__result + HealthOf(stacks, OpUps.IsLocal(playerPowerups) ? OpUps.ConsumedBy(OpUps.Dracula) : 0), 0f, (float)MaxHealth);
            }
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetShield")]
        private static class ShieldPatch
        {
            private static void Postfix(int[] playerPowerups, ref int __result)
            {
                int stacks = OpUps.CountOf(playerPowerups, OpUps.Pill);
                if (stacks > 0) __result = (int)Safe(__result + ShieldOf(stacks, OpUps.IsLocal(playerPowerups) ? OpUps.ConsumedBy(OpUps.Pill) : 0), 0f, (float)MaxShield);
            }
        }

        // Consumed Draculas keep the health they already collected, and go on collecting.
        [HarmonyPatch(typeof(PowerupInventory), "GetMaxDraculaStacks")]
        private static class DraculaLimitPatch
        {
            private static void Postfix(ref int __result) { __result = (int)Math.Min(MaxDracula, __result + 40.0 * OpUps.ConsumedBy(OpUps.Dracula)); }
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetSpeedMultiplier")]
        private static class SpeedPatch
        {
            private static void Postfix(ref float __result) { __result = Safe(__result * Speed, 0f, 20f); }
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetAttackSpeedMultiplier")]
        private static class AttackSpeedPatch
        {
            private static void Postfix(ref float __result) { __result = Safe(__result * AttackSpeed, 0.05f, 30f); }
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetCritChance")]
        private static class CritPatch
        {
            private static void Postfix(ref float __result) { __result = Safe(__result + CritChance, 0f, 1f); }
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetLifestealMultiplier")]
        private static class LifestealPatch
        {
            private static void Postfix(ref float __result) { __result = Safe(__result + Lifesteal, 0f, 1f); }
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetStrengthMultiplier")]
        private static class StrengthPatch
        {
            private static void Postfix(ref float __result)
            {
                double surplus = Math.Max(0.0, Lifesteal - 1.0);
                __result = Safe(__result * Strength * Shred * (1.0 + surplus * 0.25), 0f, MaxDamageFactor);
            }
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetExtraJumps")]
        private static class JumpPatch
        {
            private static void Postfix(ref int __result) { __result += (int)ExtraJumps; }
        }

        [HarmonyPatch(typeof(PowerupCalculations), "GetDamageMultiplier")]
        private static class DamagePatch
        {
            private static void Postfix(PowerupCalculations.DamageResult __result)
            {
                if (__result == null) return;
                __result.damageMultiplier = Safe(__result.damageMultiplier * (__result.crit ? CritDamage : 1.0), 0f, MaxDamageFactor);
            }
        }

        // ---------------------------------------------------------------- hits on monsters

        // Runs on the attacker's machine, after resistances (priority High) and before the damage is sent.
        [HarmonyPatch(typeof(HitableMob), "Hit")]
        private static class HitPatch
        {
            private static void Prefix(HitableMob __instance, ref int damage, int hitWeaponType)
            {
                try
                {
                    if (damage <= 0 || hitWeaponType < 0 || __instance == null || __instance.mob == null || __instance.hp <= 0) return;
                    double value = damage;
                    double pierce = Penetration;
                    if (pierce > 0.0)
                    {
                        // The host subtracts the monster's armor; what is pierced is added here beforehand.
                        double armor = Mathf.Clamp(__instance.mob.mobType.defense, 0f, 98f);
                        value *= (100.0 - armor * (1.0 - pierce)) / (100.0 - armor);
                    }
                    double threshold = ExecuteThreshold;
                    if (threshold > 0.0)
                    {
                        EliteMob elite = EliteMob.Find(__instance.mob.GetId());
                        if (__instance.mob.mobType.boss || elite != null && (elite.Def.IsMiniBoss || elite.Def.Kind == ArchetypeKind.SkyWarden)) threshold *= 0.25;
                        if (!EliteMob.IsImmune(elite) && __instance.hp - value > 0.0 && (__instance.hp - value) / Math.Max(1, __instance.maxHp) < threshold)
                        {
                            value = __instance.hp * 60.0;           // enough for the strongest armor the game knows
                            FloatingText.Show(GameRefs.BodyCenter(__instance) + Vector3.up, "EXECUTED", new Color(1f, 0.30f, 0.25f), 1.2f);
                        }
                    }
                    damage = (int)Safe(value, 1f, MaxHit);
                }
                catch (Exception e) { Log.PatchFailed("HitableMob.Hit (OP-Ups)", e); }
            }

            private static void Postfix(HitableMob __instance, int damage, int hitWeaponType)
            {
                if (damage <= 0 || hitWeaponType < 0 || Combat.MagicHit || __instance == null || !Session.InGame) return;
                double chance = ProcChance;
                if (chance <= 0.0 || Time.time < nextProc || UnityEngine.Random.value >= chance) return;
                nextProc = Time.time + 0.12f;
                Log.Guard("OP lightning", () => Combat.Chain(__instance, (int)Safe(damage * ProcDamage, 1f, MaxHit), ProcTargets));
            }
        }

        private static float nextProc;

        // ---------------------------------------------------------------- per frame: regeneration and flight

        private float fuel, airborneSince;
        private bool flying;

        /// <summary>0..1, or -1 without OP Janniks Frog.</summary>
        public static float FlightFuel { get; private set; }

        private void Update()
        {
            if (!Session.LocalPlayerAlive || PlayerStatus.Instance == null)
            {
                FlightFuel = -1f;
                flying = false;
                return;
            }
            PlayerStatus status = PlayerStatus.Instance;
            double regeneration = Regeneration;
            if (regeneration > 0.0 && status.hp > 0f && status.hp < status.maxHp && status.hunger > 0f)
                status.hp = Mathf.Min(status.maxHp, status.hp + (float)(status.maxHp * regeneration * Time.deltaTime));

            float seconds = (float)FlightSeconds;
            PlayerMovement player = PlayerMovement.Instance;
            if (seconds <= 0f)
            {
                FlightFuel = -1f;
                flying = false;
                return;
            }
            if (player.grounded)
            {
                fuel = Mathf.Min(seconds, fuel + seconds * Time.deltaTime * 2f);
                airborneSince = Time.time;
            }
            bool menu = OtherInput.Instance == null || OtherInput.Instance.OtherUiActive() || OtherInput.Instance.IsAnyMenuOpen();
            flying = !player.grounded && fuel > 0f && !menu && Input.GetKey(InputManager.jump) && Time.time - airborneSince > FlightDelay && !player.IsUnderWater();
            if (flying)
            {
                fuel -= Time.deltaTime;
                Vector3 feet = player.transform.position + Vector3.down * 1.4f;
                Vfx.Spark(feet + UnityEngine.Random.insideUnitSphere * 0.3f, Vector3.down * 4f, new Color(1f, 0.82f, 0.35f), 0.5f, 0.4f);
            }
            FlightFuel = Mathf.Clamp01(fuel / seconds);
        }

        private void FixedUpdate()
        {
            if (!flying || !Session.LocalPlayerAlive) return;
            Rigidbody body = PlayerMovement.Instance.GetRb();
            if (body == null) return;
            Vector3 velocity = body.velocity;
            velocity.y = Mathf.MoveTowards(velocity.y, FlightSpeed, 45f * Time.fixedDeltaTime);
            body.velocity = velocity;
        }
    }
}
