using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Bosses;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.UI;
using UnityEngine;
using Random = UnityEngine.Random;

namespace MuckAscendant.Systems
{
    /// <summary>
    /// Blocking and parrying with the shield in the left-hand slot. A hit is judged on the machine of the player it
    /// lands on, before it is reported to the host, so a parry never depends on the connection. The host stuns the
    /// attacker for everyone, and shows every player's raised shield to the others.
    /// </summary>
    public sealed class Shields : MonoBehaviour
    {
        private const float ReparryPause = 0.35f;       // a shield flickered up and down does not parry again at once
        private const float BreakSeconds = 2f;
        private const float BlockAngle = 110f;
        private const float BuffFactor = 1.35f, BuffSeconds = 3f;
        private const float ReachForStun = 14f, HostStunReach = 40f;
        private const float MoveWhileBlocking = 0.6f;

        private sealed class RemoteShield
        {
            public int Item = -1;
            public bool Raised;
        }

        private static readonly Dictionary<int, RemoteShield> remote = new Dictionary<int, RemoteShield>();
        private static float raisedAt, loweredAt = -10f, brokenUntil, buffUntil;
        private static bool parryArmed;
        private static int sentItem = -1;
        private static bool sentRaised;
        private static Mob hitSource;               // the monster whose hitbox is touching the player right now
        private static int lastOutcomeFrame;
        private static bool lastWasParry;

        public static bool Blocking { get; private set; }

        /// <summary>The shield in the left-hand slot, or null.</summary>
        public static ShieldDef Equipped { get; private set; }

        public static float MoveFactor { get { return Blocking ? MoveWhileBlocking : 1f; } }
        public static float AttackSpeedFactor { get { return Time.time < buffUntil ? BuffFactor : 1f; } }

        /// <summary>0..1: how far the shield is up, for the models.</summary>
        public static float SinceRaised { get { return Time.time - raisedAt; } }

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            ModNet.OnHost(NetOp.BlockState, (sender, packet) =>
            {
                int item = NetRead.Int(packet, -1, 65535, "shield");
                bool raised = NetRead.Bool(packet, "raised");
                if (item >= 0 && SkyContent.ShieldOf(item) == null) throw new NetFormatException("item " + item + " is not a shield");
                SendState(sender, item, raised);
            });
            ModNet.OnClient(NetOp.BlockState, (sender, packet) =>
            {
                int player = NetRead.Int(packet, 0, 4096, "player"), item = NetRead.Int(packet, -1, 65535, "shield");
                bool raised = NetRead.Bool(packet, "raised");
                RemoteShield state;
                if (!remote.TryGetValue(player, out state)) remote[player] = state = new RemoteShield();
                state.Item = item;
                state.Raised = raised;
            });
            ModNet.OnHost(NetOp.Parry, (sender, packet) => StunFor(sender, NetRead.Int(packet, 0, int.MaxValue, "mob")));
            ModNet.OnClient(NetOp.MobStun, (sender, packet) =>
            {
                int id = NetRead.Int(packet, 0, int.MaxValue, "mob");
                float seconds = NetRead.Float(packet, 0f, 10f, "seconds");
                Mob mob;
                if (MobManager.Instance != null && MobManager.Instance.mobs != null && MobManager.Instance.mobs.TryGetValue(id, out mob) && mob != null) StunEffect.Apply(mob, seconds);
            });
            // A player who joins learns which shields the others already carry.
            ModNet.PeerReady += (client, protocol) =>
            {
                if (protocol < ModNet.SkyrealmProtocol) return;
                foreach (KeyValuePair<int, RemoteShield> entry in remote)
                {
                    int player = entry.Key;
                    RemoteShield state = entry.Value;
                    if (player != client && state.Item >= 0) ModNet.SendTo(client, NetOp.BlockState, p => Write(p, player, state.Item, state.Raised));
                }
            };
        }

        private static void ResetState()
        {
            remote.Clear();
            Blocking = parryArmed = sentRaised = false;
            Equipped = null;
            sentItem = -1;
            raisedAt = buffUntil = brokenUntil = 0f;
            loweredAt = -10f;
            hitSource = null;
        }

        private static void Write(Packet packet, int player, int item, bool raised)
        {
            packet.Write(player);
            packet.Write(item);
            packet.Write(raised);
        }

        private static void SendState(int player, int item, bool raised) { ModNet.Broadcast(NetOp.BlockState, p => Write(p, player, item, raised)); }

        /// <summary>What another player carries. Returns false if they have no shield.</summary>
        public static bool TryGetRemote(int player, out int item, out bool raised)
        {
            RemoteShield state;
            bool known = remote.TryGetValue(player, out state) && state.Item >= 0;
            item = known ? state.Item : -1;
            raised = known && state.Raised;
            return known;
        }

        // ---------------------------------------------------------------- raising and lowering

        private void Update()
        {
            if (!Session.InGame) return;
            InventoryUI inventory = InventoryUI.Instance;
            InventoryItem worn = inventory != null && inventory.leftHand != null ? inventory.leftHand.currentItem : null;
            Equipped = worn != null && Session.LocalPlayerAlive ? SkyContent.ShieldOf(worn.id) : null;

            bool wanted = Equipped != null && Time.time >= brokenUntil && CanBlock && KeyHeld;
            if (wanted != Blocking)
            {
                Blocking = wanted;
                if (wanted)
                {
                    parryArmed = Time.time - loweredAt >= ReparryPause;
                    raisedAt = Time.time;
                    Sfx.PlayFlat(Sfx.Armor, 0.35f, 1.35f);
                }
                else loweredAt = Time.time;
            }
            if (Blocking) Drain(Equipped.HoldDrain * Time.deltaTime);

            int item = Equipped != null ? Equipped.Item.id : -1;
            if (item == sentItem && Blocking == sentRaised) return;
            sentItem = item;
            sentRaised = Blocking;
            bool raised = Blocking;
            ModNet.Request(NetOp.BlockState, p =>
            {
                p.Write(item);
                p.Write(raised);
            });
        }

        private static bool CanBlock
        {
            get
            {
                return Time.timeScale > 0f && OtherInput.Instance != null && !OtherInput.Instance.OtherUiActive()
                    && !OtherInput.Instance.IsAnyMenuOpen() && !ModalLock.IsOpen && PlayerStatus.Instance != null && PlayerStatus.Instance.stamina > 0f;
            }
        }

        // Right-click belongs to weapon abilities, consumables and building first; the block key works with anything in hand.
        private static bool KeyHeld
        {
            get
            {
                if (Input.GetKey(ModConfig.BlockKey.Value)) return true;
                if (!Input.GetKey(InputManager.rightClick)) return false;
                InventoryItem held = Hotbar.Instance != null ? Hotbar.Instance.currentItem : null;
                return held == null || !held.buildable && WeaponAbilities.HeldCooldown == null && !WeaponAbilities.HoldsConsumable;
            }
        }

        private static void Drain(float amount)
        {
            PlayerStatus status = PlayerStatus.Instance;
            status.stamina = Mathf.Max(0f, status.stamina - amount / Mathf.Max(0.1f, PowerupInventory.Instance.GetStaminaMultiplier(null)));
            if (status.stamina > 0f) return;
            Blocking = false;
            loweredAt = Time.time;
            brokenUntil = Time.time + BreakSeconds;
            FloatingText.Show(Combat.InFrontOfPlayer(), "GUARD BROKEN", new Color(1f, 0.35f, 0.3f), 1f);
            Sfx.PlayFlat(Sfx.Shatter, 0.5f, 1.3f);
        }

        // ---------------------------------------------------------------- incoming hits

        /// <summary>Returns the damage that is left of a hit after blocking; 0 after a perfect parry.</summary>
        private static int Judge(int damage, Vector3 from, Mob attacker)
        {
            ShieldDef shield = Equipped;
            if (!Blocking || shield == null || damage <= 0 || PlayerMovement.Instance == null) return damage;
            Transform view = PlayerMovement.Instance.orientation;
            Vector3 position = PlayerMovement.Instance.transform.position;
            Vector3 direction = (attacker != null ? attacker.transform.position : from) - position;
            direction.y = 0f;
            // A hit reported at the player's own position (ground effects) has no side to turn to.
            if (direction.sqrMagnitude > 1f && Vector3.Angle(view.forward, direction) > BlockAngle) return damage;
            Vector3 point = position + Vector3.up * 0.8f + view.forward * 1.1f;

            lastOutcomeFrame = Time.frameCount;
            lastWasParry = parryArmed && SinceRaised <= ModConfig.ParryWindow.Value + OpEffects.ParryBonus;
            if (lastWasParry)
            {
                Parried(shield, attacker, point, view.forward);
                return 0;
            }
            float share = damage * GameManager.instance.MobDamageMultiplier() / Mathf.Max(1f, PlayerStatus.Instance.MaxHpAndShield());
            Drain(Mathf.Max(3f, Mathf.Min(1.5f, share) * shield.HitDrain));
            PlayerFx.Play(PlayerFxKind.Block, point, view.forward);
            return Mathf.Max(1, Mathf.CeilToInt(damage * (1f - shield.Reduction)));
        }

        private static void Parried(ShieldDef shield, Mob attacker, Vector3 point, Vector3 forward)
        {
            // One raise parries every hit of the same instant, then the shield has to go down first.
            buffUntil = Time.time + BuffSeconds;
            PlayerStatus status = PlayerStatus.Instance;
            status.stamina = Mathf.Min(status.maxStamina, status.stamina + 20f);
            PlayerFx.Play(PlayerFxKind.Parry, point, forward);
            FloatingText.Show(Combat.InFrontOfPlayer(), "PERFECT PARRY", shield.Accent, 1.2f);
            if (CameraShaker.Instance != null) CameraShaker.Instance.DamageShake(0.25f);
            if (attacker == null) attacker = ClosestMob(ReachForStun);
            if (attacker == null) return;
            int id = attacker.GetId();
            ModNet.Request(NetOp.Parry, p => p.Write(id));
        }

        private static Mob ClosestMob(float reach)
        {
            var near = new List<HitableMob>();
            Vector3 position = PlayerMovement.Instance.transform.position;
            GameRefs.CollectMobs(position, reach, near);
            Mob best = null;
            float bestSqr = float.MaxValue;
            foreach (HitableMob mob in near)
            {
                float sqr = (mob.transform.position - position).sqrMagnitude;
                if (sqr >= bestSqr || mob.mob == null) continue;
                bestSqr = sqr;
                best = mob.mob;
            }
            return best;
        }

        /// <summary>Host: a player parried this monster.</summary>
        private static void StunFor(int sender, int id)
        {
            Mob mob;
            PlayerManager player;
            if (MobManager.Instance == null || MobManager.Instance.mobs == null || !MobManager.Instance.mobs.TryGetValue(id, out mob) || mob == null) return;
            if (GameManager.players == null || !GameManager.players.TryGetValue(sender, out player) || player == null) return;
            if ((player.transform.position - mob.transform.position).sqrMagnitude > HostStunReach * HostStunReach) return;
            int item;
            bool raised;
            ShieldDef shield = TryGetRemote(sender, out item, out raised) ? SkyContent.ShieldOf(item) : null;
            if (shield == null) return;
            EliteMob elite = EliteMob.Find(id);
            if (EliteMob.IsImmune(elite)) return;
            bool boss = mob.mobType.boss || elite != null && (elite.Def.IsMiniBoss || elite.Def.Kind == ArchetypeKind.SkyWarden);
            float seconds = shield.StunSeconds * (boss ? 0.5f : 1f);
            ModNet.Broadcast(NetOp.MobStun, p =>
            {
                p.Write(id);
                p.Write(seconds);
            });
        }

        // Every hit a monster or a hazard lands on the local player passes here on that player's own machine.
        [HarmonyPatch(typeof(ClientSend), "PlayerHit")]
        private static class IncomingHitPatch
        {
            private static bool Prefix(ref int damage, int hurtPlayer, Vector3 pos)
            {
                int original = damage;
                try
                {
                    if (LocalClient.instance == null || hurtPlayer != LocalClient.instance.myId || damage <= 0) return true;
                    damage = OpEffects.ReduceIncoming(damage);
                    damage = Judge(damage, pos, hitSource);
                    return damage > 0;
                }
                catch (Exception e)
                {
                    Log.PatchFailed("ClientSend.PlayerHit (shield)", e);
                    damage = original;
                    return true;
                }
            }
        }

        /// <summary>A hit from another player (versus, friendly fire) reaches its victim only with the host's answer.</summary>
        public static int JudgePlayerHit(int damage, int attackerId)
        {
            PlayerManager attacker;
            if (!Blocking || GameManager.players == null || !GameManager.players.TryGetValue(attackerId, out attacker) || attacker == null) return damage;
            return Judge(damage, attacker.transform.position, null);
        }

        // Remembers whose hitbox it is, and softens the push of a blocked hit.
        [HarmonyPatch(typeof(HitboxDamage), "OnTriggerEnter")]
        private static class HitboxPatch
        {
            private static void Prefix(HitboxDamage __instance, out Vector3 __state)
            {
                __state = Vector3.zero;
                try
                {
                    hitSource = __instance.transform.root.GetComponent<Mob>();
                    Rigidbody body = PlayerMovement.Instance != null ? PlayerMovement.Instance.GetRb() : null;
                    if (body != null) __state = body.velocity;
                }
                catch (Exception e) { Log.PatchFailed("HitboxDamage.OnTriggerEnter", e); }
            }

            private static void Postfix(Vector3 __state)
            {
                hitSource = null;
                if (lastOutcomeFrame != Time.frameCount || !Blocking && !lastWasParry) return;
                Rigidbody body = PlayerMovement.Instance != null ? PlayerMovement.Instance.GetRb() : null;
                if (body != null) body.velocity = lastWasParry ? __state : Vector3.Lerp(__state, body.velocity, 0.35f);
            }
        }

        // ---------------------------------------------------------------- the player's own actions

        [HarmonyPatch(typeof(UseInventory), "Use")]
        private static class UsePatch
        {
            private static bool Prefix() { return !Blocking; }
        }

        [HarmonyPatch(typeof(PowerupInventory), "GetAttackSpeedMultiplier")]
        private static class AttackSpeedPatch
        {
            private static void Postfix(ref float __result) { __result *= AttackSpeedFactor; }
        }

        [HarmonyPatch(typeof(MobServerEnemy), "TryAttack")]
        private static class StunnedAttackPatch
        {
            private static bool Prefix(MobServerEnemy __instance)
            {
                return __instance == null || __instance.GetComponent<StunEffect>() == null;
            }
        }

        /// <summary>Metallic impact, for everyone.</summary>
        public static void ShowImpact(Vector3 point, Vector3 forward, bool parry)
        {
            Color steel = new Color(0.80f, 0.88f, 1f), gold = new Color(1f, 0.85f, 0.40f);
            if (!parry)
            {
                for (int i = 0; i < 8; i++) Vfx.Spark(point, forward * Random.Range(1f, 4f) + Random.insideUnitSphere * 5f, steel, 0.22f, 0.3f);
                Sfx.Play(Sfx.Armor, point, 0.8f, Random.Range(0.85f, 1f), 50f);
                return;
            }
            for (int i = 0; i < 34; i++) Vfx.Spark(point, forward * Random.Range(2f, 9f) + Random.insideUnitSphere * 9f, i % 3 == 0 ? Color.white : gold, Random.Range(0.2f, 0.5f), Random.Range(0.25f, 0.6f));
            Vfx.Ring(point, gold, 0.3f, 3.2f, 0.3f, 0.5f);
            Vfx.Flash(point, gold, 14f, 5f, 0.25f);
            Sfx.Play(Sfx.Armor, point, 1f, 1.9f, 70f);
            Sfx.Play(Sfx.Crit, point, 0.8f, 1.6f, 70f);
        }
    }

    /// <summary>A stunned monster: stands still, does not attack, and stars circle above it. Present on every machine.</summary>
    public sealed class StunEffect : MonoBehaviour
    {
        private Mob mob;
        private float until, nextStar, height;
        private bool stopped;

        public static void Apply(Mob mob, float seconds)
        {
            StunEffect effect = mob.GetComponent<StunEffect>();
            if (effect == null)
            {
                effect = mob.gameObject.AddComponent<StunEffect>();
                effect.mob = mob;
                effect.stopped = mob.ready;
                mob.ready = false;
                Collider shape = mob.GetComponentInChildren<Collider>();
                effect.height = shape != null ? shape.bounds.max.y - mob.transform.position.y + 0.5f : 3f;
            }
            effect.until = Mathf.Max(effect.until, Time.time + seconds);
        }

        private void Update()
        {
            if (mob.agent != null && mob.agent.isOnNavMesh) mob.agent.isStopped = true;
            if (Time.time >= until)
            {
                // Removed at once, so an attack in this same frame is allowed again.
                DestroyImmediate(this);
                return;
            }
            if (Time.time < nextStar) return;
            nextStar = Time.time + 0.09f;
            float angle = Time.time * 6f;
            Vfx.Spark(transform.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 1.1f + Vector3.up * height, Vector3.up * 0.4f, new Color(1f, 0.92f, 0.4f), 0.45f, 0.5f);
        }

        private void OnDestroy()
        {
            if (mob == null) return;
            if (stopped) mob.ready = true;
            if (mob.agent != null && mob.agent.isActiveAndEnabled && mob.agent.isOnNavMesh) mob.agent.isStopped = false;
        }
    }
}
