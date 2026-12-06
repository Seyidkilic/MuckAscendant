using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Items;
using UnityEngine;

namespace MuckAscendant.Systems
{
    public enum ProjectileKind { Wave, VoidBolt, StormOrb }

    /// <summary>Player-made projectile. Every client simulates the flight; only the owner's copy deals damage.</summary>
    public sealed class AbilityProjectile : MonoBehaviour
    {
        private const float WaveSpeed = 34f, WaveLife = 0.95f, WaveRadius = 3.2f, WaveDamage = 260f;
        private const float BoltSpeed = 62f, BoltLife = 0.9f, BoltRadius = 0.9f;
        private const float OrbSpeed = 38f, OrbLife = 1.3f, OrbRadius = 1.3f, ChainRange = 15f, ChainDamage = 240f;
        private const int BoltPierce = 3, ChainTargets = 6;

        private static Mesh waveMesh, ballMesh;

        private readonly List<HitableMob> struck = new List<HitableMob>(8);
        private readonly List<HitableMob> touching = new List<HitableMob>(8);
        private ProjectileKind kind;
        private Vector3 direction;
        private bool own;
        private float endTime, speed, radius, nextTrail;

        public static void Launch(ProjectileKind kind, Vector3 origin, Vector3 direction, bool own)
        {
            var go = new GameObject("Projectile " + kind);
            go.transform.position = origin;
            var projectile = go.AddComponent<AbilityProjectile>();
            projectile.kind = kind;
            projectile.own = own;
            projectile.Configure(direction.sqrMagnitude > 0.001f ? direction.normalized : Vector3.forward);
        }

        private void Configure(Vector3 dir)
        {
            EnsureMeshes();
            float life;
            switch (kind)
            {
                case ProjectileKind.Wave:
                    speed = WaveSpeed; life = WaveLife; radius = WaveRadius;
                    dir.y = 0f;
                    dir = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.forward;
                    AddMesh(waveMesh, new Color(0.12f, 0.62f, 1f, 0.85f), Vector3.one, Quaternion.identity, false);
                    AddMesh(waveMesh, new Color(0.35f, 0.75f, 0.85f), new Vector3(0.72f, 1f, 0.72f), Quaternion.Euler(0f, 0f, 12f));
                    Vfx.AddGlow(transform, Vector3.zero, new Color(0.36f, 0.92f, 1f), 12f, 2.5f);
                    break;
                case ProjectileKind.VoidBolt:
                    speed = BoltSpeed; life = BoltLife; radius = BoltRadius;
                    AddMesh(ballMesh, new Color(0.48f, 0.08f, 0.95f, 0.9f), new Vector3(0.7f, 0.7f, 2.2f), Quaternion.identity, false);
                    AddMesh(ballMesh, new Color(1f, 0.75f, 1f), new Vector3(0.36f, 0.36f, 1.4f), Quaternion.identity);
                    break;
                default:
                    speed = OrbSpeed; life = OrbLife; radius = OrbRadius;
                    AddMesh(ballMesh, new Color(0.45f, 0.08f, 0.95f, 0.8f), Vector3.one * 1.7f, Quaternion.identity, false);
                    AddMesh(ballMesh, new Color(1f, 0.80f, 1f), Vector3.one * 0.8f, Quaternion.identity);
                    Vfx.AddGlow(transform, Vector3.zero, new Color(0.72f, 0.32f, 1f), 16f, 3f);
                    break;
            }
            direction = dir;
            transform.rotation = Quaternion.LookRotation(dir);
            endTime = Time.time + life;
        }

        private void AddMesh(Mesh mesh, Color color, Vector3 scale, Quaternion rotation, bool glow = true)
        {
            var go = new GameObject("Visual");
            go.transform.SetParent(transform, false);
            go.transform.localScale = scale;
            go.transform.localRotation = rotation;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = glow ? Vfx.GlowMaterial(color) : Vfx.FlatMaterial(color);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private void FixedUpdate()
        {
            if (Time.time >= endTime)
            {
                Finish();
                return;
            }

            Vector3 from = transform.position, step = direction * (speed * Time.fixedDeltaTime);
            if (kind == ProjectileKind.Wave)
            {
                // Hugs the terrain instead of vanishing into every small hill.
                Vector3 next = from + step;
                RaycastHit ground;
                if (Physics.Raycast(next + Vector3.up * 4f, Vector3.down, out ground, 12f, GameRefs.GroundMask, QueryTriggerInteraction.Ignore))
                    next.y = Mathf.MoveTowards(from.y, ground.point.y + 1.3f, 30f * Time.fixedDeltaTime);
                transform.position = next;
            }
            else
            {
                RaycastHit wall;
                if (Physics.Raycast(from, direction, out wall, step.magnitude + 0.2f, GameRefs.SolidMask, QueryTriggerInteraction.Ignore))
                {
                    transform.position = wall.point - direction * 0.3f;
                    Finish();
                    return;
                }
                transform.position = from + step;
            }
            Trail();
            TouchMobs();
        }

        private void Trail()
        {
            if (Time.time < nextTrail) return;
            nextTrail = Time.time + 0.03f;
            if (!Vfx.Near(transform.position, 80f)) return;
            if (kind == ProjectileKind.Wave)
            {
                Vector3 side = transform.right * Random.Range(-2.6f, 2.6f);
                Vfx.Spark(transform.position + side, Vector3.up * 1.5f + side * 0.4f, new Color(0.45f, 0.95f, 1f), 0.45f, 0.5f);
            }
            else
            {
                Vfx.Spark(transform.position, Random.insideUnitSphere * 1.5f, new Color(0.72f, 0.32f, 1f), kind == ProjectileKind.StormOrb ? 0.8f : 0.4f, 0.4f);
            }
        }

        private void TouchMobs()
        {
            GameRefs.CollectMobs(transform.position, radius, touching);
            foreach (HitableMob mob in touching)
            {
                if (struck.Contains(mob)) continue;
                struck.Add(mob);
                Vector3 point = GameRefs.BodyCenter(mob);
                if (kind == ProjectileKind.StormOrb)
                {
                    transform.position = point;
                    Finish();
                    return;
                }
                PlayerFx.Impact(kind, point);
                if (own) Combat.Deal(mob, kind == ProjectileKind.Wave ? WaveDamage : AstralContent.Scepter.attackDamage);
                if (kind == ProjectileKind.VoidBolt && struck.Count >= BoltPierce)
                {
                    Destroy(gameObject);
                    return;
                }
            }
        }

        private void Finish()
        {
            enabled = false;
            if (kind == ProjectileKind.StormOrb)
            {
                Vfx.Explosion(transform.position, new Color(0.72f, 0.32f, 1f), 4f);
                Sfx.Play(Sfx.Electric, transform.position, 1f, 0.8f);
                if (own) Chain(transform.position);
            }
            else if (kind == ProjectileKind.VoidBolt) PlayerFx.Impact(kind, transform.position);
            Destroy(gameObject);
        }

        // Jumps from enemy to enemy, always to the closest one that was not hit yet.
        private void Chain(Vector3 from)
        {
            struck.Clear();
            float damage = ChainDamage;
            for (int jump = 0; jump < ChainTargets; jump++)
            {
                GameRefs.CollectMobs(from, ChainRange, touching);
                HitableMob target = null;
                float best = float.MaxValue;
                foreach (HitableMob mob in touching)
                {
                    float sqr = (mob.transform.position - from).sqrMagnitude;
                    if (struck.Contains(mob) || sqr >= best) continue;
                    best = sqr;
                    target = mob;
                }
                if (target == null) break;
                struck.Add(target);
                Vector3 point = GameRefs.BodyCenter(target);
                PlayerFx.Play(PlayerFxKind.Lightning, from, point);
                Combat.Deal(target, damage, HitEffect.Electro);
                damage *= 0.88f;
                from = point;
            }
        }

        private static void EnsureMeshes()
        {
            if (waveMesh != null) return;
            var wave = new MeshBuilder();
            int color = wave.AddColor(Color.white);
            const int segments = 14;
            const float outer = 3.1f;
            for (int i = 0; i < segments; i++)
            {
                float a0 = Mathf.Lerp(-72f, 72f, i / (float)segments), a1 = Mathf.Lerp(-72f, 72f, (i + 1) / (float)segments);
                Vector3 o0 = Arc(a0, outer), o1 = Arc(a1, outer);
                Vector3 i0 = Arc(a0, outer - Thickness(a0)), i1 = Arc(a1, outer - Thickness(a1));
                wave.Quad(i0, o0, o1, i1, color);
                // A second, vertical sheet so the crescent is visible from eye height.
                Vector3 up0 = Vector3.up * (Thickness(a0) * 0.45f), up1 = Vector3.up * (Thickness(a1) * 0.45f);
                wave.Quad(o0 - up0, o0 + up0, o1 + up1, o1 - up1, color);
            }
            waveMesh = wave.ToMesh("EnergyWave");

            var ball = new MeshBuilder();
            AstralModels.Sphere(ball, Vector3.zero, 0.5f, ball.AddColor(Color.white), 0);
            ballMesh = ball.ToMesh("EnergyBall");
        }

        private static Vector3 Arc(float degrees, float distance)
        {
            return Quaternion.Euler(0f, degrees, 0f) * Vector3.forward * distance + Vector3.back * 2f;
        }

        private static float Thickness(float degrees) { return 1.5f * Mathf.Cos(degrees / 72f * Mathf.PI * 0.5f) + 0.02f; }
    }
}
