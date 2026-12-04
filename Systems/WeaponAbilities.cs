using System.Collections.Generic;
using HarmonyLib;
using MuckIlkMod.Bosses;
using MuckIlkMod.Core;
using MuckIlkMod.Items;
using MuckIlkMod.UI;
using UnityEngine;

namespace MuckIlkMod.Systems
{
    /// <summary>Right-click abilities of the legendary weapons and the two consumables, and the Scepter's ranged attack.</summary>
    public sealed class WeaponAbilities : MonoBehaviour
    {
        private const float DashDistance = 16f, DashSeconds = 0.2f, DashRadius = 3.2f, DashDamage = 330f;

        public static WeaponAbilities Instance { get; private set; }

        private readonly List<HitableMob> dashHits = new List<HitableMob>(16);
        private readonly List<HitableMob> touching = new List<HitableMob>(16);
        private Vector3 dashVelocity;
        private float dashUntil;

        private void Awake()
        {
            Instance = this;
            Session.Starting += () => dashUntil = 0f;
        }

        private static int HeldId
        {
            get { return Hotbar.Instance != null && Hotbar.Instance.currentItem != null ? Hotbar.Instance.currentItem.id : -1; }
        }

        private static bool Holds(InventoryItem item) { return item != null && HeldId == item.id; }

        /// <summary>The ability belonging to the item in hand, or null.</summary>
        public static Cooldown HeldCooldown
        {
            get
            {
                if (Holds(AstralContent.Cleaver)) return Cooldowns.Cleaver;
                if (Holds(AstralContent.Scepter)) return Cooldowns.Scepter;
                if (Holds(AstralContent.EclipseBlade)) return Cooldowns.Eclipse;
                return null;
            }
        }

        private static bool CanAct
        {
            get
            {
                return Session.LocalPlayerAlive && Time.timeScale > 0f && OtherInput.Instance != null
                    && !OtherInput.Instance.OtherUiActive() && !OtherInput.Instance.IsAnyMenuOpen();
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(InputManager.rightClick) && CanAct) UseHeld();
        }

        /// <summary>Uses whatever is in hand. Returns false if it has no ability or is still recharging.</summary>
        public bool UseHeld()
        {
            if (Holds(AstralContent.VoidHeart)) return ConsumeHeart();
            if (Holds(AstralContent.VoidSigil)) return UseSigil();

            Cooldown cooldown = HeldCooldown;
            if (cooldown == null) return false;
            if (!cooldown.Ready)
            {
                Sfx.PlayFlat(Sfx.Swing, 0.2f, 1.9f);
                return false;
            }
            Transform camera = PlayerMovement.Instance.playerCam;
            float seconds;
            if (cooldown == Cooldowns.Cleaver)
            {
                seconds = ModConfig.CleaverCooldown.Value;
                PlayerFx.Play(PlayerFxKind.Wave, PlayerMovement.Instance.transform.position + camera.forward * 2f, camera.forward);
                Vfx.Shake(camera.position, 10f, 0.25f);
            }
            else if (cooldown == Cooldowns.Scepter)
            {
                seconds = ModConfig.ScepterCooldown.Value;
                PlayerFx.Play(PlayerFxKind.StormOrb, Muzzle(camera), camera.forward);
                Vfx.Shake(camera.position, 10f, 0.2f);
            }
            else
            {
                seconds = ModConfig.EclipseCooldown.Value;
                StartDash(camera);
            }
            cooldown.Start(seconds * ModConfig.AbilityCooldownMultiplier.Value);
            // The cast is also a normal swing, visible to everyone.
            if (UseInventory.Instance != null) UseInventory.Instance.Use();
            return true;
        }

        private static Vector3 Muzzle(Transform camera)
        {
            return camera.position + camera.forward * 1.6f + camera.right * 0.45f - camera.up * 0.25f;
        }

        // ---------------------------------------------------------------- Rift Dash

        private void StartDash(Transform camera)
        {
            PlayerMovement player = PlayerMovement.Instance;
            Vector3 direction = camera.forward;
            direction.y = Mathf.Clamp(direction.y, -0.15f, 0.35f);
            direction.Normalize();

            Vector3 from = player.transform.position;
            float distance = DashDistance;
            RaycastHit wall;
            if (Physics.SphereCast(from + Vector3.up * 0.5f, 0.6f, direction, out wall, DashDistance, GameRefs.SolidMask, QueryTriggerInteraction.Ignore))
                distance = Mathf.Max(2f, wall.distance);

            dashVelocity = direction * (distance / DashSeconds);
            dashUntil = Time.time + DashSeconds;
            dashHits.Clear();
            StatusEffects.Protect(DashSeconds + 0.25f);
            PlayerFx.Play(PlayerFxKind.RiftDash, from, from + direction * distance);
        }

        private void FixedUpdate()
        {
            if (dashUntil <= 0f || !Session.LocalPlayerAlive) return;
            Rigidbody body = PlayerMovement.Instance.GetRb();
            if (Time.time >= dashUntil)
            {
                dashUntil = 0f;
                body.velocity = dashVelocity.normalized * 12f;
                return;
            }
            PlayerMovement.Instance.grounded = false;
            body.velocity = dashVelocity;
            GameRefs.CollectMobs(PlayerMovement.Instance.transform.position, DashRadius, touching);
            foreach (HitableMob mob in touching)
            {
                if (dashHits.Contains(mob)) continue;
                dashHits.Add(mob);
                Vfx.Burst(GameRefs.BodyCenter(mob), Cooldowns.Eclipse.Accent, 18, 9f, 0.45f, 0.5f);
                Combat.Deal(mob, DashDamage);
            }
        }

        // ---------------------------------------------------------------- consumables

        private static bool ConsumeHeart()
        {
            if (PerkChoiceUI.Instance == null) return false;
            InventoryItem heart = Hotbar.Instance.currentItem;
            // The heart is only used up once a charm was picked.
            bool shown = PerkChoiceUI.Instance.Show("Choose a legendary charm", CharmRegistry.Choices(), charm =>
            {
                if (!Session.LocalPlayerAlive || Hotbar.Instance.currentItem != heart || heart == null || heart.amount < 1) return;
                Hotbar.Instance.UseItem(1);
                ModNet.Request(NetOp.RequestCharm, p => p.Write(charm.id));
            });
            if (shown) Sfx.PlayFlat(Sfx.Reward, 0.7f, 0.7f);
            return shown;
        }

        private static bool UseSigil()
        {
            if (RaidBoss.Active)
            {
                FloatingText.Show(Combat.InFrontOfPlayer(), "ALREADY AWAKE", Cooldowns.Scepter.Accent);
                return false;
            }
            // The host gives the sigil back if the boss cannot appear here.
            Hotbar.Instance.UseItem(1);
            ModNet.Request(NetOp.RequestSummon, p => p.Write(PlayerMovement.Instance.transform.position));
            return true;
        }

        public static void Init()
        {
            ModNet.OnHost(NetOp.RequestCharm, (sender, packet) =>
            {
                int charmId = packet.ReadInt();
                Powerup charm;
                PlayerManager player;
                if (!ItemManager.Instance.allPowerups.TryGetValue(charmId, out charm) || !CharmRegistry.IsCharm(charm)) return;
                if (!GameManager.players.TryGetValue(sender, out player) || player == null) return;
                PerkChoiceUI.DropPowerup(charmId, player.transform.position + Vector3.up);
            });
        }

        // ---------------------------------------------------------------- Scepter attack

        [HarmonyPatch(typeof(HitBox), "UseHitbox")]
        private static class ScepterAttackPatch
        {
            private static bool Prefix()
            {
                if (!Holds(AstralContent.Scepter) || !Session.LocalPlayerAlive) return true;
                Transform camera = PlayerMovement.Instance.playerCam;
                // Aim from the weapon at whatever is under the crosshair.
                RaycastHit hit;
                Vector3 target = Physics.Raycast(camera.position, camera.forward, out hit, 90f, GameRefs.SolidMask | GameRefs.EnemyMask, QueryTriggerInteraction.Ignore)
                    && hit.distance > 4f ? hit.point : camera.position + camera.forward * 60f;
                Vector3 muzzle = Muzzle(camera);
                PlayerFx.Play(PlayerFxKind.VoidBolt, muzzle, (target - muzzle).normalized);
                return false;
            }
        }
    }

    /// <summary>The Omni-Tool counts as the right tool, of the right tier, for every resource.</summary>
    [HarmonyPatch(typeof(HitableResource), "Hit")]
    internal static class OmniToolPatch
    {
        private static void Prefix(ref int damage, int hitWeaponType)
        {
            if (damage > 0 || hitWeaponType != (int)PlayerStatus.WeaponHitType.Melee || PowerupInventory.Instance == null) return;
            InventoryItem tool = AstralContent.OmniTool;
            if (tool == null || Hotbar.Instance == null || Hotbar.Instance.currentItem == null || Hotbar.Instance.currentItem.id != tool.id) return;
            damage = Mathf.RoundToInt(tool.resourceDamage * Random.Range(0.8f, 1.2f) * PowerupInventory.Instance.GetResourceMultiplier(null));
            CameraShaker.Instance.DamageShake(0.1f);
        }
    }
}
