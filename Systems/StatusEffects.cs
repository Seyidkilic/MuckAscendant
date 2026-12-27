using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Systems
{
    /// <summary>Timed effects on the local player: slow, speed surge and brief invulnerability.</summary>
    public static class StatusEffects
    {
        private static float slowUntil, slowFactor = 1f;
        private static float surgeUntil, surgeFactor = 1f;
        private static float invulnerableUntil;

        public static void Init() { Session.Starting += Clear; }

        public static bool Invulnerable { get { return Time.time < invulnerableUntil; } }
        public static bool Slowed { get { return Time.time < slowUntil; } }
        public static bool Surging { get { return Time.time < surgeUntil; } }

        private static float SpeedFactor
        {
            get { return (Slowed ? slowFactor : 1f) * (Surging ? surgeFactor : 1f) * Shields.MoveFactor; }
        }

        public static void Slow(float factor, float seconds)
        {
            // The stronger slow wins, and a new one never shortens the old one.
            slowFactor = Slowed ? Mathf.Min(slowFactor, factor) : factor;
            slowUntil = Mathf.Max(slowUntil, Time.time + seconds);
        }

        public static void Surge(float extraSpeed, float seconds)
        {
            surgeFactor = 1f + extraSpeed;
            surgeUntil = Time.time + seconds;
        }

        public static void Protect(float seconds) { invulnerableUntil = Mathf.Max(invulnerableUntil, Time.time + seconds); }

        private static void Clear()
        {
            slowUntil = surgeUntil = invulnerableUntil = 0f;
            slowFactor = surgeFactor = 1f;
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetSpeedMultiplier")]
        private static class SpeedPatch
        {
            private static void Postfix(ref float __result)
            {
                float factor = SpeedFactor;
                if (factor > 0f && !float.IsNaN(factor)) __result *= factor;
            }
        }
    }
}
