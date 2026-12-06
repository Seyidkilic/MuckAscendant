using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Systems
{
    /// <summary>
    /// Astral full set. Aegis: a hit triggers a nova and a temporary shield that already absorbs that hit.
    /// Surge: critical hits heal and speed you up for a moment.
    /// </summary>
    public static class SetBonuses
    {
        private const float NovaRadius = 9f, ShieldSeconds = 6f;
        private const int MaxHealPerCrit = 25;
        private static readonly Color aegisColor = new Color(0.62f, 0.85f, 1f);

        private static int shield;
        private static float shieldUntil;
        private static float nextSurgeText;

        /// <summary>True while the local player wears all four Astral pieces.</summary>
        public static bool AstralActive { get; private set; }

        public static int Shield { get { return Time.time < shieldUntil ? shield : 0; } }

        public static void Init()
        {
            Session.Starting += () =>
            {
                AstralActive = false;
                shield = 0;
                shieldUntil = nextSurgeText = 0f;
            };
        }

        /// <summary>Returns the damage that is left after the shield.</summary>
        public static int Absorb(int damage)
        {
            if (AstralActive && Cooldowns.Aegis.Ready) TriggerAegis();
            int available = Shield;
            if (available <= 0) return damage;
            int absorbed = Mathf.Min(available, damage);
            shield = available - absorbed;
            FloatingText.Show(Combat.InFrontOfPlayer(), "ABSORBED " + absorbed, aegisColor, 0.9f);
            if (shield <= 0) Sfx.PlayFlat(Sfx.Shatter, 0.35f, 1.6f);
            return damage - absorbed;
        }

        private static void TriggerAegis()
        {
            Cooldowns.Aegis.Start(ModConfig.AegisCooldown.Value);
            shield = Mathf.RoundToInt(ModConfig.AegisShield.Value);
            shieldUntil = Time.time + ShieldSeconds;
            if (PlayerMovement.Instance == null) return;
            Vector3 position = PlayerMovement.Instance.transform.position;
            PlayerFx.Play(PlayerFxKind.Aegis, position, position);
            Combat.DealAround(position, NovaRadius, ModConfig.AegisNovaDamage.Value, HitEffect.Electro);
        }

        public static void OnCrit(int damage)
        {
            if (!AstralActive || PlayerStatus.Instance == null) return;
            int heal = Mathf.Min(MaxHealPerCrit, Mathf.CeilToInt(damage * ModConfig.SurgeLifesteal.Value));
            if (heal > 0) PlayerStatus.Instance.Heal(heal);
            StatusEffects.Surge(ModConfig.SurgeSpeed.Value, ModConfig.SurgeDuration.Value);
            if (Time.time < nextSurgeText) return;
            nextSurgeText = Time.time + 1.5f;
            FloatingText.Show(Combat.InFrontOfPlayer(), "SURGE +" + heal, new Color(0.5f, 1f, 0.7f), 0.75f);
            Sfx.PlayFlat(Sfx.Whoosh, 0.3f, 1.7f);
        }

        [HarmonyPatch(typeof(PlayerStatus), "CheckArmorSetBonus")]
        private static class SetCheckPatch
        {
            private static void Postfix(PlayerStatus __instance)
            {
                try
                {
                    bool full = __instance != null && PhasiumSet.IsFullSet(AstralContent.Armor, __instance.armor);
                    if (full && !AstralActive && Session.InGame)
                    {
                        FloatingText.Show(Combat.InFrontOfPlayer(), "ASTRAL SET COMPLETE", aegisColor, 1f);
                        Sfx.PlayFlat(Sfx.Reward, 0.7f, 1.1f);
                    }
                    AstralActive = full;
                }
                catch (System.Exception e) { Log.PatchFailed("PlayerStatus.CheckArmorSetBonus (Astral)", e); }
            }
        }
    }
}
