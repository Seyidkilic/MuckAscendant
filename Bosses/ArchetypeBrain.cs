using System.Collections;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>
    /// Special attacks of an archetype, on top of the base monster's own walking and melee. Runs on the host only;
    /// everything it does reaches the clients as hazards, blinks and attack animations.
    /// </summary>
    public abstract class ArchetypeBrain : MonoBehaviour
    {
        protected const float SightRange = 48f;

        protected EliteMob Elite { get; private set; }
        protected Mob Mob { get { return Elite.Mob; } }
        /// <summary>Above 1 the boss attacks faster.</summary>
        protected float Haste = 1f;

        private float nextAbility;
        private int lastAbility = -1;
        private bool busy;

        protected float HealthFraction
        {
            get { return Elite.Hitable != null && Elite.Hitable.maxHp > 0 ? Elite.Hitable.hp / (float)Elite.Hitable.maxHp : 1f; }
        }

        public static void Attach(EliteMob elite)
        {
            ArchetypeBrain brain;
            switch (elite.Def.Kind)
            {
                case ArchetypeKind.InfernoLord: brain = elite.gameObject.AddComponent<InfernoBrain>(); break;
                case ArchetypeKind.FrostWarden: brain = elite.gameObject.AddComponent<FrostBrain>(); break;
                case ArchetypeKind.ShadowAssassin: brain = elite.gameObject.AddComponent<ShadowBrain>(); break;
                case ArchetypeKind.AncientColossus: brain = elite.gameObject.AddComponent<ColossusBrain>(); break;
                case ArchetypeKind.VoidSovereign: brain = elite.gameObject.AddComponent<SovereignBrain>(); break;
                case ArchetypeKind.EnderBob: brain = elite.gameObject.AddComponent<EnderBobBrain>(); break;
                case ArchetypeKind.SkySeraph: brain = elite.gameObject.AddComponent<SeraphBrain>(); break;
                case ArchetypeKind.TowerSentinel: brain = elite.gameObject.AddComponent<SentinelBrain>(); break;
                case ArchetypeKind.CrystalStalker: brain = elite.gameObject.AddComponent<StalkerBrain>(); break;
                case ArchetypeKind.SkyWarden: brain = elite.gameObject.AddComponent<WardenBrain>(); break;
                default: return;
            }
            brain.Elite = elite;
            brain.nextAbility = Time.time + 2.5f;
        }

        protected virtual void Update()
        {
            if (busy || Time.time < nextAbility || !Mob.ready || Elite.Hitable == null || Elite.Hitable.hp <= 0) return;
            float distance;
            PlayerManager target = GameRefs.ClosestLivingPlayer(transform.position, out distance);
            if (target == null || distance > SightRange)
            {
                nextAbility = Time.time + 1f;
                return;
            }
            StartCoroutine(Run(target, distance));
        }

        private IEnumerator Run(PlayerManager target, float distance)
        {
            busy = true;
            int ability = Choose(distance);
            lastAbility = ability;
            IEnumerator steps = Perform(ability, target);
            // Stepped by hand: an error or a player who leaves mid-attack must not silence the boss for good.
            while (target != null)
            {
                bool more = false;
                Log.Guard(Elite.Def.Name + " ability " + ability, () => more = steps.MoveNext());
                if (!more) break;
                yield return steps.Current;
            }
            Elite.SetSpeed(1f);
            nextAbility = Time.time + Cooldown * Random.Range(0.8f, 1.2f) * AbilityPace / Haste;
            busy = false;
        }

        /// <summary>Stops the current attack and waits before the next one.</summary>
        protected void Interrupt(float pause)
        {
            StopAllCoroutines();
            busy = false;
            nextAbility = Time.time + pause;
        }

        protected abstract float Cooldown { get; }
        protected virtual float AbilityPace { get { return ModConfig.MiniBossAbilityCooldown.Value; } }
        protected abstract int Choose(float distance);
        protected abstract IEnumerator Perform(int ability, PlayerManager target);

        // ---------------------------------------------------------------- shared moves

        /// <summary>A random ability out of the first n, but not the same one twice in a row.</summary>
        protected int Pick(int count)
        {
            int ability = Random.Range(0, count);
            return ability == lastAbility && count > 1 ? (ability + 1) % count : ability;
        }

        protected WaitForSeconds Pause(float seconds) { return new WaitForSeconds(seconds / Haste); }

        protected float Damage(float baseDamage) { return baseDamage * Elite.DamageMultiplier; }

        protected Vector3 Chest { get { return GameRefs.BodyCenter(this); } }

        /// <summary>Plays one of the monster's own attacks so the cast can be seen coming.</summary>
        protected void Gesture(PlayerManager target, int animation = 0)
        {
            if (Mob.IsAttacking() || Mob.attackAnimations.Length == 0) return;
            animation = Mathf.Clamp(animation, 0, Mob.attackAnimations.Length - 1);
            Mob.Attack(target.id, animation);
            ServerSend.MobAttack(Mob.GetId(), target.id, animation);
        }

        protected Vector3 Towards(PlayerManager target)
        {
            Vector3 direction = target.transform.position - transform.position;
            direction.y = 0f;
            return direction.sqrMagnitude > 0.01f ? direction.normalized : transform.forward;
        }

        protected static Vector3 Near(PlayerManager target, float spread)
        {
            Vector2 offset = Random.insideUnitCircle * spread;
            return target.transform.position + new Vector3(offset.x, 0f, offset.y);
        }

        /// <summary>A fan of shots aimed at the target.</summary>
        protected void Fan(HazardKind kind, PlayerManager target, int count, float angle, float speed, float radius, float damage)
        {
            Vector3 origin = Chest + Towards(target) * 2.5f;
            Vector3 aim = (target.transform.position + Vector3.up * 0.4f - origin).normalized;
            for (int i = 0; i < count; i++)
            {
                float turn = count > 1 ? Mathf.Lerp(-angle, angle, i / (float)(count - 1)) : 0f;
                Hazards.Shot(kind, origin, Quaternion.Euler(0f, turn, 0f) * aim * speed, radius, damage);
            }
        }

        /// <summary>Teleports to a free spot near a point. Returns false if there is none.</summary>
        protected bool Blink(Vector3 center, float minDistance, float maxDistance)
        {
            Vector3 spot;
            if (!GameRefs.TryFindSpawnPoint(center, minDistance, maxDistance, out spot) || Mathf.Abs(spot.y - center.y) > 12f) return false;
            Elite.SendBlink(spot);
            return true;
        }
    }

    /// <summary>Fire from above, fire in front, fire underfoot.</summary>
    public sealed class InfernoBrain : ArchetypeBrain
    {
        protected override float Cooldown { get { return 5.5f; } }

        protected override int Choose(float distance) { return Pick(3); }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            if (ability == 0)                                   // meteor volley
            {
                int count = HealthFraction < 0.5f ? 8 : 6;
                for (int i = 0; i < count; i++)
                {
                    Vector3 spot = Near(target, i == 0 ? 0f : 6f);
                    Hazards.Blast(HazardKind.Meteor, spot, 3.8f, 1.35f, Damage(13f));
                    if (i % 2 == 0) StartCoroutine(LeaveFire(spot));
                    yield return Pause(0.32f);
                }
            }
            else if (ability == 1)                              // fireball volleys
            {
                Gesture(target, Mob.attackAnimations.Length - 1);
                for (int i = 0; i < 3; i++)
                {
                    Fan(HazardKind.Fireball, target, 3 + i, 8f + 7f * i, 24f, 2.6f, Damage(10f));
                    yield return Pause(0.55f);
                }
            }
            else                                                // burning ground
            {
                Vector3 direction = Towards(target);
                for (int i = 0; i < 5; i++)
                {
                    Hazards.Pool(HazardKind.FirePool, transform.position + direction * (4f + i * 4.2f), 3.2f, 6f, Damage(4f));
                    yield return Pause(0.18f);
                }
                Hazards.Pool(HazardKind.FirePool, Near(target, 1f), 4f, 6f, Damage(4f));
            }
        }

        private IEnumerator LeaveFire(Vector3 spot)
        {
            yield return new WaitForSeconds(1.4f);
            Hazards.Pool(HazardKind.FirePool, spot, 3.2f, 4.5f, Damage(4f));
        }
    }

    /// <summary>Slow and armoured: shockwaves to jump over and a line of ice spikes to sidestep.</summary>
    public sealed class FrostBrain : ArchetypeBrain
    {
        protected override float Cooldown { get { return 5.5f; } }

        protected override int Choose(float distance) { return distance < 20f ? Pick(2) : 1; }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            if (ability == 0)
            {
                Gesture(target);
                int waves = HealthFraction < 0.5f ? 2 : 1;
                for (int i = 0; i < waves; i++)
                {
                    Hazards.Wave(HazardKind.FrostWave, transform.position, 24f, i == 0 ? 1.1f : 0.7f, 13f, Damage(13f));
                    yield return Pause(1.2f);
                }
            }
            else
            {
                Vector3 direction = Towards(target), start = transform.position;
                int lanes = HealthFraction < 0.5f ? 3 : 1;
                for (int i = 1; i <= 9; i++)
                {
                    for (int lane = 0; lane < lanes; lane++)
                    {
                        float angle = lane == 0 ? 0f : lane == 1 ? -24f : 24f;
                        Hazards.Blast(HazardKind.IceSpike, start + Quaternion.Euler(0f, angle, 0f) * direction * (2f + i * 2.9f), 2f, 0.75f, Damage(12f));
                    }
                    yield return Pause(0.11f);
                }
            }
        }
    }

    /// <summary>Appears behind its victim, strikes in quick succession, then needs a moment to recover.</summary>
    public sealed class ShadowBrain : ArchetypeBrain
    {
        protected override float Cooldown { get { return 3.4f; } }

        protected override int Choose(float distance) { return distance < 30f ? Pick(3) : 0; }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            if (ability == 1)                                   // daggers
            {
                for (int i = 0; i < 2; i++)
                {
                    Fan(HazardKind.Dagger, target, 5, 16f, 34f, 1.8f, Damage(7f));
                    yield return Pause(0.5f);
                }
                yield break;
            }

            // 0: one blink and a long combo. 2: three blinks, two strikes each.
            int blinks = ability == 0 ? 1 : 3;
            int strikes = ability != 0 ? 2 : HealthFraction < 0.5f ? 6 : 4;
            for (int b = 0; b < blinks; b++)
            {
                Vector3 behind = target.transform.position - target.transform.forward * 3f;
                if (!Blink(behind, 0f, 1.5f)) Blink(target.transform.position, 2f, 5f);
                yield return Pause(0.38f);                      // the moment to turn around or get away
                for (int i = 0; i < strikes; i++)
                {
                    float distance = Vector3.Distance(transform.position, target.transform.position);
                    if (distance > 9f) break;
                    if (distance > 3.2f) Elite.SendBlink(GameRefs.OnGround(target.transform.position - Towards(target) * 2.2f));
                    Gesture(target);
                    Hazards.Blast(HazardKind.Slash, transform.position + Towards(target) * 1.8f, 2.9f, 0.2f, Damage(7f));
                    yield return Pause(0.34f);
                }
            }
            Elite.SetSpeed(0.35f);
            yield return Pause(1.3f);
            Elite.SetSpeed(1f);
        }
    }

    /// <summary>Anything it touches flies.</summary>
    public sealed class ColossusBrain : ArchetypeBrain
    {
        protected override float Cooldown { get { return 5.5f; } }

        protected override int Choose(float distance) { return distance < 14f ? Pick(2) : 1; }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            if (ability == 0)                                   // slam, then a tremor runs outwards
            {
                Gesture(target);
                int slams = HealthFraction < 0.4f ? 2 : 1;
                for (int i = 0; i < slams; i++)
                {
                    Vector3 center = transform.position;
                    Hazards.Blast(HazardKind.Slam, center, 8.5f, 1.25f, Damage(20f));
                    yield return Pause(1.25f);
                    Hazards.Wave(HazardKind.Tremor, center, 28f, 0f, 17f, Damage(12f));
                    yield return Pause(0.6f);
                }
            }
            else                                                // boulders
            {
                int count = HealthFraction < 0.4f ? 5 : 3;
                for (int i = 0; i < count; i++)
                {
                    Vector3 origin = Chest + Vector3.up * 3f;
                    Vector3 spot = GameRefs.OnGround(Near(target, i == 0 ? 0f : 4f));
                    float flight = Mathf.Clamp(Vector3.Distance(spot, origin) / 17f, 1f, 2.2f);
                    Hazards.Lob(HazardKind.Boulder, origin, spot, flight, 4f, Damage(17f));
                    yield return Pause(0.5f);
                }
            }
        }
    }
}
