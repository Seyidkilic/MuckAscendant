using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Systems;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>Turns a normal monster into an archetype: look, size, damage, boss bar and drops. Exists on every client.</summary>
    public sealed class EliteMob : MonoBehaviour
    {
        private static readonly Dictionary<int, EliteMob> live = new Dictionary<int, EliteMob>();

        public Mob Mob { get; private set; }
        public HitableMob Hitable { get; private set; }
        public ArchetypeDef Def { get; private set; }
        public float DamageMultiplier { get; private set; }

        private float scale;
        private bool prepared, killed;
        private float nextAura;
        private float haste = 1f, speed = 1f;
        private Light glow;
        private Color auraColor;
        private CustomBody body;

        public static IEnumerable<EliteMob> Living { get { return live.Values; } }

        public static void Init()
        {
            Session.Starting += live.Clear;
            Session.Ended += live.Clear;
            ModNet.OnClient(NetOp.MobBlink, (sender, packet) =>
            {
                EliteMob elite = Find(NetRead.Int(packet, 0, int.MaxValue, "mob"));
                Vector3 position = NetRead.Position(packet, "position");
                // An unknown id is a monster that already died here, or was never built: nothing to move.
                if (elite != null && elite.Mob != null) elite.BlinkTo(position);
            });
        }

        public static EliteMob Find(int mobId)
        {
            EliteMob elite;
            return live.TryGetValue(mobId, out elite) && elite != null ? elite : null;
        }

        public void Setup(Mob mob, ArchetypeDef def, float scaleFactor, float damage)
        {
            Mob = mob;
            Def = def;
            scale = scaleFactor;
            DamageMultiplier = damage;
            Hitable = mob.GetComponent<HitableMob>();
            if (Hitable != null) Hitable.entityName = def.Name;
            live[mob.GetId()] = this;

            foreach (HitboxDamage hitbox in GetComponentsInChildren<HitboxDamage>(true))
                if (hitbox != null) hitbox.baseDamage = Mathf.RoundToInt(hitbox.baseDamage * damage);

            if (def.Model != null) body = CustomBody.Prepare(mob, def);

            // The game's boss bar was filled in before the name changed, or not at all for ordinary monsters.
            BossUI bar = BossUI.Instance;
            if (bar == null || !def.IsMiniBoss) return;
            if (bar.currentBoss == null) bar.SetBoss(mob);
            if (bar.currentBoss == mob && bar.bossName != null) bar.bossName.text = def.Name.ToUpperInvariant();
        }

        // Runs after every Start() of the monster, because those read the spawn multipliers.
        private void Prepare()
        {
            prepared = true;
            transform.localScale *= scale;
            Mob.multiplier = DamageMultiplier;      // used by the game for the damage of attack effects and projectiles
            if (body != null) body.Attach();
            else Vfx.Tint(gameObject, Def.Tint, Def.TintAmount, Def.Emission);      // after Start(): Guardians pick their material there
            SetHaste(Def.AnimationSpeed);
            SetSpeed(1f);
            glow = Vfx.AddGlow(transform, Vector3.up * 2.2f, Def.Tint, 14f * scale, 1.3f);
            auraColor = Def.Tint;
            if (LocalClient.serverOwner) ArchetypeBrain.Attach(this);
            Vfx.Explosion(transform.position, Def.Tint, 5f);
        }

        /// <summary>Movement speed relative to the archetype's own.</summary>
        public void SetSpeed(float factor)
        {
            speed = factor;
            // Flying monsters (Bob) move without a navigation agent.
            if (Mob.agent != null) Mob.SetSpeed(Def.Speed * speed * Mathf.Sqrt(haste / Def.AnimationSpeed));
        }

        /// <summary>True while the boss cannot be hurt (raid boss intro and transition, Ender Bob between phases).</summary>
        public static bool IsImmune(EliteMob elite)
        {
            if (elite == null || elite.Def == null) return false;
            if (elite.Def.Kind == ArchetypeKind.VoidSovereign) return RaidBoss.Immune;
            if (elite.Def.Kind == ArchetypeKind.EnderBob) return EnderBob.Immune;
            if (elite.Def.Kind == ArchetypeKind.SkyWarden) return WardenFight.Immune;
            return false;
        }

        // Attack animations, and everything the game times by them, run faster.
        private void SetHaste(float factor)
        {
            if (factor <= 0f) factor = 1f;
            if (Mob.attackTimes != null)
                for (int i = 0; i < Mob.attackTimes.Length; i++) Mob.attackTimes[i] *= haste / factor;
            haste = factor;
            if (Mob.animator != null) Mob.animator.speed = factor;
        }

        public void Enrage(float factor, Color color)
        {
            SetHaste(Def.AnimationSpeed * factor);
            SetSpeed(1f);
            auraColor = color;
            if (glow != null) glow.color = color;
            if (body == null) Vfx.Tint(gameObject, color, 0.5f, 0.6f);
        }

        /// <summary>Host only: teleports the monster on every client.</summary>
        public void SendBlink(Vector3 position)
        {
            int id = Mob.GetId();
            ModNet.Broadcast(NetOp.MobBlink, p =>
            {
                p.Write(id);
                p.Write(position);
            });
        }

        private void BlinkTo(Vector3 position)
        {
            Vector3 from = transform.position, up = Vector3.up * (1.5f * scale);
            Vfx.Burst(from + up, auraColor, 30, 8f, 0.6f, 0.6f, 1.2f);
            Vfx.Puff(from + up, new Color(auraColor.r * 0.3f, auraColor.g * 0.3f, auraColor.b * 0.3f, 0.7f), 14, 2f, 2.2f, 0.9f, 1.5f);
            Vfx.Beam(from + up, position + up, auraColor, 0.7f, 0.3f);
            if (Mob.agent == null || !Mob.agent.isOnNavMesh || !Mob.agent.Warp(position)) transform.position = position;
            Vfx.Burst(position + up, auraColor, 30, 8f, 0.6f, 0.6f, 1.2f);
            Vfx.Flash(position + up, auraColor, 16f, 4f, 0.3f);
            Sfx.Play(Sfx.Whoosh, position, 1f, 0.7f, 80f);
            if (Mob.target == null) return;
            Vector3 look = Mob.target.position - position;
            look.y = 0f;
            if (look.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(look);
        }

        private void Update()
        {
            if (Mob == null || Def == null) return;
            if (!prepared && !Log.Guard("Preparing " + Def.Name, Prepare)) prepared = true;
            if (Time.time < nextAura) return;
            nextAura = Time.time + 0.12f;
            if (!Vfx.Near(transform.position, 70f)) return;
            Vector3 offset = Random.insideUnitSphere * (1.6f * scale);
            Vfx.Spark(transform.position + Vector3.up * (1.6f * scale) + offset, Vector3.up * 1.6f, auraColor, 0.4f, 0.9f);
        }

        private void OnDestroy()
        {
            EliteMob current;
            if (Mob != null && live.TryGetValue(Mob.GetId(), out current) && current == this) live.Remove(Mob.GetId());
        }

        // The kill can be reported more than once (two killing blows in the same moment), but drops only once.
        private void Killed()
        {
            if (killed) return;
            killed = true;
            live.Remove(Mob.GetId());
            if (body != null) body.Die();
            Vfx.Explosion(transform.position + Vector3.up, Def.Tint, 6f);
            Sfx.Play(Sfx.Shatter, transform.position, 1f, 0.8f, 110f);
            if (!LocalClient.serverOwner) return;
            EliteLoot.DropFor(this);
            if (Def.Kind == ArchetypeKind.VoidSovereign) RaidBoss.SetState(RaidState.Fallen, Mob.GetId(), transform.position);
            if (Def.Kind == ArchetypeKind.EnderBob) EnderBob.OnSlain(Mob.GetId(), transform.position);
            if (Def.Kind == ArchetypeKind.SkyWarden) WardenFight.OnSlain(transform.position);
        }

        // Runs in the attacking player's own game, before the damage is sent to the host.
        [HarmonyPatch(typeof(HitableMob), "Hit")]
        private static class ResistPatch
        {
            [HarmonyPriority(Priority.High)]
            private static void Prefix(HitableMob __instance, ref int damage)
            {
                try
                {
                    if (damage <= 0 || live.Count == 0 || __instance == null || __instance.mob == null) return;
                    EliteMob elite = Find(__instance.mob.GetId());
                    if (elite == null || elite.Def == null) return;
                    if (IsImmune(elite))
                    {
                        damage = 0;
                        elite.Say("IMMUNE", Color.white);
                    }
                    else if (elite.Def.PhysicalResist > 0f && !Combat.MagicHit)
                    {
                        damage = Mathf.Max(1, Mathf.RoundToInt(damage * (1f - elite.Def.PhysicalResist * (1f - (float)OpEffects.Penetration))));
                        if (elite.Def.PhysicalResist >= 0.2f) elite.Say("RESIST", elite.Def.Tint);
                    }
                }
                catch (System.Exception e) { Log.PatchFailed("HitableMob.Hit (resist)", e); }
            }
        }

        private float nextWord;

        private void Say(string word, Color color)
        {
            if (Time.time < nextWord) return;
            nextWord = Time.time + 1.1f;
            FloatingText.Show(GameRefs.BodyCenter(this) + Vector3.up * scale, word, Color.Lerp(color, Color.white, 0.3f), 1.1f);
        }

        [HarmonyPatch(typeof(HitableMob), "OnKill")]
        private static class OnKillPatch
        {
            private static void Prefix(HitableMob __instance)
            {
                try
                {
                    EliteMob elite = __instance != null && __instance.mob != null ? Find(__instance.mob.GetId()) : null;
                    if (elite != null) Log.Guard("Death of " + elite.Def.Name, elite.Killed);
                }
                catch (System.Exception e) { Log.PatchFailed("HitableMob.OnKill", e); }
            }
        }
    }
}
