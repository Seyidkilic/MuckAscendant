using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>Values are sent over the network: append only.</summary>
    public enum HazardKind
    {
        Meteor = 0,
        FirePool = 1,
        Fireball = 2,
        FrostWave = 3,
        IceSpike = 4,
        Slash = 5,
        Dagger = 6,
        Slam = 7,
        Tremor = 8,
        Boulder = 9,
        VoidWave = 10,
        VoidZone = 11,
        VoidShot = 12,
        VoidStrike = 13,
        SkyBolt = 14,
        SkyStrike = 15,
        SkyWave = 16,
        SkyStorm = 17
    }

    /// <summary>
    /// Boss attacks in the world. The host announces each one; every client runs the same animation and checks only its
    /// own player, so what hits you is exactly what you see, whatever the ping.
    /// </summary>
    public sealed class Hazards : MonoBehaviour
    {
        private enum Shape { Blast, Pool, Wave, Shot }

        private sealed class Style
        {
            public Shape Shape;
            public Color Color;
            public float Knock;             // outwards push, m/s
            public float Lift;              // upwards push, m/s
            public float SlowFactor = 1f, SlowSeconds;
            public float Gravity;           // shots only
            public float BallSize = 1f;
            public string WarnSound, HitSound;
            public float Pitch = 1f;
        }

        private sealed class Hazard
        {
            public HazardKind Kind;
            public Style Style;
            public Vector3 A, B;
            public float Radius, Duration, Damage, Start, NextTick, NextFx;
            public bool HitLocal, Released;
            public GameObject Visual;
        }

        private const float PoolTick = 0.5f;
        private const int MaxActive = 384;              // far above any real fight; protects against a flood of messages
        private const float WaveThickness = 1.3f;
        private const float MeteorHeight = 45f;

        private static readonly Color fire = new Color(1f, 0.42f, 0.05f);
        private static readonly Color frost = new Color(0.35f, 0.75f, 1f);
        private static readonly Color shadow = new Color(0.60f, 0.22f, 0.95f);
        private static readonly Color stone = new Color(1f, 0.50f, 0.32f);
        private static readonly Color rock = new Color(0.38f, 0.33f, 0.30f);
        private static readonly Color heaven = new Color(0.45f, 0.85f, 1f);
        private static readonly Color radiance = new Color(1f, 0.84f, 0.40f);
        private static readonly Color voidColor = new Color(0.78f, 0.25f, 1f);

        private static readonly Dictionary<HazardKind, Style> styles = new Dictionary<HazardKind, Style>
        {
            { HazardKind.Meteor, new Style { Shape = Shape.Blast, Color = fire, Knock = 9f, Lift = 5f, BallSize = 2.2f, HitSound = Sfx.FireExplosion, Pitch = 0.85f } },
            { HazardKind.FirePool, new Style { Shape = Shape.Pool, Color = fire, HitSound = Sfx.FireImpact } },
            { HazardKind.Fireball, new Style { Shape = Shape.Shot, Color = fire, Knock = 5f, Lift = 2f, BallSize = 1.1f, WarnSound = Sfx.FireLaunch, HitSound = Sfx.FireImpact } },
            { HazardKind.FrostWave, new Style { Shape = Shape.Wave, Color = frost, SlowFactor = 0.45f, SlowSeconds = 3.5f, WarnSound = Sfx.SpikeCharge, HitSound = Sfx.Water, Pitch = 0.8f } },
            { HazardKind.IceSpike, new Style { Shape = Shape.Blast, Color = frost, Lift = 8f, SlowFactor = 0.6f, SlowSeconds = 1.5f, HitSound = Sfx.Spikes, Pitch = 1.3f } },
            { HazardKind.Slash, new Style { Shape = Shape.Blast, Color = shadow, Knock = 3f, HitSound = Sfx.Swing, Pitch = 1.3f } },
            { HazardKind.Dagger, new Style { Shape = Shape.Shot, Color = shadow, BallSize = 0.55f, WarnSound = Sfx.Whoosh, HitSound = Sfx.Swing, Pitch = 1.4f } },
            { HazardKind.Slam, new Style { Shape = Shape.Blast, Color = stone, Knock = 26f, Lift = 13f, WarnSound = Sfx.Charge, HitSound = Sfx.Slam, Pitch = 0.7f } },
            { HazardKind.Tremor, new Style { Shape = Shape.Wave, Color = stone, Knock = 7f, Lift = 11f, HitSound = Sfx.Rock, Pitch = 0.7f } },
            { HazardKind.Boulder, new Style { Shape = Shape.Shot, Color = rock, Knock = 18f, Lift = 8f, Gravity = 22f, BallSize = 2.6f, WarnSound = Sfx.Whoosh, HitSound = Sfx.Rock, Pitch = 0.8f } },
            { HazardKind.VoidWave, new Style { Shape = Shape.Wave, Color = voidColor, Knock = 8f, Lift = 6f, WarnSound = Sfx.LaserCharge, HitSound = Sfx.Electric, Pitch = 0.65f } },
            { HazardKind.VoidZone, new Style { Shape = Shape.Pool, Color = voidColor, SlowFactor = 0.6f, SlowSeconds = 0.8f, HitSound = Sfx.Electric, Pitch = 0.6f } },
            { HazardKind.VoidShot, new Style { Shape = Shape.Shot, Color = voidColor, Knock = 4f, BallSize = 1.2f, WarnSound = Sfx.Magic, HitSound = Sfx.LaserHit } },
            { HazardKind.VoidStrike, new Style { Shape = Shape.Blast, Color = voidColor, Knock = 16f, Lift = 8f, WarnSound = Sfx.LaserCharge, HitSound = Sfx.Shatter, Pitch = 0.8f } },
            { HazardKind.SkyBolt, new Style { Shape = Shape.Shot, Color = heaven, Knock = 5f, BallSize = 0.9f, WarnSound = Sfx.Magic, HitSound = Sfx.LaserHit, Pitch = 1.4f } },
            { HazardKind.SkyStrike, new Style { Shape = Shape.Blast, Color = radiance, Knock = 9f, Lift = 7f, HitSound = Sfx.Electric, Pitch = 1.2f } },
            { HazardKind.SkyWave, new Style { Shape = Shape.Wave, Color = heaven, Knock = 15f, Lift = 9f, WarnSound = Sfx.Whoosh, HitSound = Sfx.Whoosh, Pitch = 0.6f } },
            { HazardKind.SkyStorm, new Style { Shape = Shape.Pool, Color = heaven, SlowFactor = 0.65f, SlowSeconds = 0.8f, HitSound = Sfx.Electric, Pitch = 1.3f } },
        };

        // Inside a tower the ground is the floor below the point, not the island under the building.
        private static Vector3 Snap(Vector3 center)
        {
            RaycastHit floor;
            if (!WorldGen.Skyrealm.Contains(center)) return GameRefs.OnGround(center);
            return Physics.Raycast(center + Vector3.up * 1.5f, Vector3.down, out floor, 14f, GameRefs.SolidMask, QueryTriggerInteraction.Ignore) ? floor.point : center;
        }

        private static readonly List<Hazard> active = new List<Hazard>(32);
        private static Mesh ball;

        public static int ActiveCount { get { return active.Count; } }

        public static void Init()
        {
            Session.Starting += Clear;
            Session.Ended += Clear;
            ModNet.OnClient(NetOp.Hazard, (sender, packet) =>
            {
                var kind = NetRead.Enum<HazardKind>(packet, "hazard");
                Vector3 a = NetRead.Position(packet, "position");
                Vector3 b = NetRead.Vector(packet, 1000f, "motion");
                float radius = NetRead.Float(packet, 0f, 200f, "radius");
                float duration = NetRead.Float(packet, 0f, 60f, "duration");
                float damage = NetRead.Float(packet, 0f, 1000000f, "damage");
                // Announced while this player is still loading or has already left: nothing to show or to dodge.
                if (!Session.InGame || active.Count >= MaxActive) return;
                Begin(kind, a, b, radius, duration, damage);
            });
        }

        // ---------------------------------------------------------------- host side

        private static void Send(HazardKind kind, Vector3 a, Vector3 b, float radius, float duration, float damage)
        {
            ModNet.Broadcast(NetOp.Hazard, p =>
            {
                p.Write((int)kind);
                p.Write(a);
                p.Write(b);
                p.Write(radius);
                p.Write(duration);
                p.Write(damage);
            });
        }

        /// <summary>A circle on the ground that explodes after a delay.</summary>
        public static void Blast(HazardKind kind, Vector3 center, float radius, float delay, float damage)
        {
            Send(kind, Snap(center), Vector3.zero, radius, delay, damage);
        }

        /// <summary>Ground that hurts every half second while you stand on it.</summary>
        public static void Pool(HazardKind kind, Vector3 center, float radius, float seconds, float damagePerTick)
        {
            Send(kind, Snap(center), Vector3.zero, radius, seconds, damagePerTick);
        }

        /// <summary>A ring that runs outwards along the ground. Jump over it.</summary>
        public static void Wave(HazardKind kind, Vector3 center, float radius, float charge, float speed, float damage)
        {
            Send(kind, Snap(center), new Vector3(speed, 0f, 0f), radius, charge, damage);
        }

        public static void Shot(HazardKind kind, Vector3 origin, Vector3 velocity, float radius, float damage)
        {
            Send(kind, origin, velocity, radius, 4f, damage);
        }

        /// <summary>Throws in an arc that lands on the target after the given time.</summary>
        public static void Lob(HazardKind kind, Vector3 origin, Vector3 target, float seconds, float radius, float damage)
        {
            Vector3 velocity = (target - origin) / seconds + Vector3.up * (0.5f * styles[kind].Gravity * seconds);
            Shot(kind, origin, velocity, radius, damage);
        }

        // ---------------------------------------------------------------- every client

        private static void Begin(HazardKind kind, Vector3 a, Vector3 b, float radius, float duration, float damage)
        {
            Style style;
            if (!styles.TryGetValue(kind, out style)) return;
            var hazard = new Hazard { Kind = kind, Style = style, A = a, B = b, Radius = radius, Duration = duration, Damage = damage, Start = Time.time };
            if (style.WarnSound != null) Sfx.Play(style.WarnSound, a, 0.8f, style.Pitch, 90f);
            switch (style.Shape)
            {
                case Shape.Blast:
                    if (kind == HazardKind.Slash) break;
                    Vfx.Telegraph(a, style.Color, radius, duration);
                    if (kind == HazardKind.Meteor) hazard.Visual = CreateBall(a + Vector3.up * MeteorHeight, style);
                    break;
                case Shape.Pool:
                    hazard.NextTick = Time.time + 0.6f;      // time to step out
                    Vfx.Telegraph(a, style.Color, radius, duration);
                    break;
                case Shape.Wave:
                    if (duration > 0.05f) Vfx.Telegraph(a, style.Color, Mathf.Min(5f, radius * 0.3f), duration);
                    break;
                case Shape.Shot:
                    hazard.Visual = CreateBall(a, style);
                    break;
            }
            active.Add(hazard);
        }

        private static GameObject CreateBall(Vector3 position, Style style)
        {
            if (ball == null)
            {
                var builder = new MeshBuilder();
                AstralModels.Sphere(builder, Vector3.zero, 0.5f, builder.AddColor(Color.white), 0);
                ball = builder.ToMesh("HazardBall");
            }
            var root = new GameObject("HazardShot");
            root.transform.position = position;
            AddShell(root.transform, style.BallSize, Vfx.FlatMaterial(new Color(style.Color.r, style.Color.g, style.Color.b, 0.95f)));
            if (style.Gravity > 0f) return root;                // a boulder does not glow
            AddShell(root.transform, style.BallSize * 0.6f, Vfx.GlowMaterial(Color.Lerp(style.Color, Color.white, 0.4f)));
            Vfx.AddGlow(root.transform, Vector3.zero, style.Color, 9f * style.BallSize, 1.8f);
            return root;
        }

        private static void AddShell(Transform parent, float size, Material material)
        {
            var go = new GameObject("Shell");
            go.transform.SetParent(parent, false);
            go.transform.localScale = Vector3.one * size;
            go.AddComponent<MeshFilter>().sharedMesh = ball;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static void Clear()
        {
            foreach (Hazard hazard in active) if (hazard.Visual != null) Destroy(hazard.Visual);
            active.Clear();
        }

        private void Update()
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                if (i >= active.Count) continue;                // a hit ended the match and cleared the list
                Hazard hazard = active[i];
                bool running;
                // One broken hazard is removed; it must not stop every other one, every frame.
                try { running = Step(hazard, Time.time - hazard.Start); }
                catch (System.Exception e)
                {
                    Log.Limited("Hazard " + hazard.Kind, "Hazard " + hazard.Kind + " failed and was removed: " + e, true);
                    running = false;
                }
                if (running) continue;
                if (hazard.Visual != null) Destroy(hazard.Visual);
                active.Remove(hazard);
            }
        }

        // Returns false when the hazard is over.
        private static bool Step(Hazard hazard, float age)
        {
            switch (hazard.Style.Shape)
            {
                case Shape.Blast: return StepBlast(hazard, age);
                case Shape.Pool: return StepPool(hazard, age);
                case Shape.Wave: return StepWave(hazard, age);
                default: return StepShot(hazard, age);
            }
        }

        private static bool StepBlast(Hazard hazard, float age)
        {
            if (age < hazard.Duration)
            {
                if (hazard.Kind != HazardKind.Slash) Rim(hazard);
                if (hazard.Visual == null) return true;
                float t = age / hazard.Duration;
                hazard.Visual.transform.position = hazard.A + Vector3.up * (MeteorHeight * (1f - t * t));
                Trail(hazard, hazard.Visual.transform.position);
                return true;
            }
            Detonate(hazard, hazard.A);
            return false;
        }

        private static void Rim(Hazard hazard)
        {
            if (Time.time < hazard.NextTick || !Vfx.Near(hazard.A, 80f)) return;
            hazard.NextTick = Time.time + 0.04f;
            RimSpark(hazard);
        }

        private static void RimSpark(Hazard hazard)
        {
            float angle = Random.Range(0f, Mathf.PI * 2f);
            Vector3 edge = hazard.A + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * hazard.Radius + Vector3.up * 0.8f;
            Vfx.Spark(edge, Vector3.up * 2.5f, hazard.Style.Color, 0.55f, 0.5f);
        }

        private static void Detonate(Hazard hazard, Vector3 center)
        {
            Style style = hazard.Style;
            if (hazard.Kind == HazardKind.Slash)
            {
                Vector3 side = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * hazard.Radius;
                Vfx.Beam(center + Vector3.up * 0.6f - side, center + Vector3.up * 2.4f + side, style.Color, 0.9f, 0.25f);
                Vfx.Burst(center + Vector3.up * 1.5f, style.Color, 10, 8f, 0.35f, 0.35f);
            }
            else if (hazard.Kind == HazardKind.SkyStrike)
            {
                Vfx.Beam(center + Vector3.up * 30f, center, style.Color, hazard.Radius * 0.7f, 0.35f);
                Vfx.Burst(center + Vector3.up * 0.5f, style.Color, 16, 9f, 0.45f, 0.5f);
            }
            else if (hazard.Kind == HazardKind.IceSpike)
            {
                Vfx.Beam(center, center + Vector3.up * 4.5f, style.Color, 1.6f, 0.5f);
                Vfx.Beam(center, center + Vector3.up * 3.5f, Color.white, 0.7f, 0.4f);
                Vfx.Burst(center, style.Color, 12, 8f, 0.4f, 0.5f);
            }
            else
            {
                Vfx.Explosion(center, style.Color, hazard.Radius);
                if (hazard.Kind == HazardKind.Slam || hazard.Kind == HazardKind.Boulder)
                    Vfx.Puff(center, new Color(0.45f, 0.40f, 0.35f, 0.7f), 22, hazard.Radius, 2.4f, 1.4f, hazard.Radius * 0.7f);
                Vfx.Shake(center, 14f + hazard.Radius * 3f, hazard.Kind == HazardKind.Slam ? 0.9f : 0.4f);
            }
            Sfx.Play(style.HitSound, center, 0.9f, style.Pitch, 90f);
            if (Touches(center, hazard.Radius, 5f)) Hurt(hazard, center);
        }

        private static bool StepPool(Hazard hazard, float age)
        {
            if (age >= hazard.Duration) return false;
            if (Time.time >= hazard.NextFx && Vfx.Near(hazard.A, 80f))
            {
                hazard.NextFx = Time.time + 0.05f;
                RimSpark(hazard);
                for (int i = 0; i < 2; i++)
                {
                    Vector2 offset = Random.insideUnitCircle * hazard.Radius;
                    Vfx.Spark(hazard.A + new Vector3(offset.x, 0.2f, offset.y), Vector3.up * Random.Range(1.5f, 3.5f), hazard.Style.Color, Random.Range(0.7f, 1.4f), 0.7f);
                }
            }
            if (Time.time < hazard.NextTick || !Touches(hazard.A, hazard.Radius, 2.6f)) return true;
            hazard.NextTick = Time.time + PoolTick;
            Sfx.Play(hazard.Style.HitSound, hazard.A, 0.5f, hazard.Style.Pitch, 40f);
            Hurt(hazard, hazard.A);
            return true;
        }

        private static bool StepWave(Hazard hazard, float age)
        {
            if (age < hazard.Duration)
            {
                if (Time.time < hazard.NextFx) return true;
                hazard.NextFx = Time.time + 0.02f;
                Vector3 from = Random.onUnitSphere * 6f;
                from.y = Mathf.Abs(from.y);
                Vfx.Spark(hazard.A + Vector3.up * 1.5f + from, -from * 2.2f, hazard.Style.Color, 0.5f, 0.45f);
                return true;
            }
            float speed = Mathf.Max(1f, hazard.B.x);
            float radius = (age - hazard.Duration) * speed;
            if (!hazard.Released)
            {
                hazard.Released = true;
                Vfx.Ring(hazard.A, hazard.Style.Color, 0.5f, hazard.Radius, hazard.Radius / speed, 1.8f);
                Vfx.Ring(hazard.A, Color.white, 0.5f, hazard.Radius, hazard.Radius / speed, 0.5f);
                Vfx.Burst(hazard.A + Vector3.up, hazard.Style.Color, 40, 14f, 0.6f, 0.7f, 1f);
                Sfx.Play(hazard.Style.HitSound, hazard.A, 1f, hazard.Style.Pitch, 100f);
                Vfx.Shake(hazard.A, 40f, 0.45f);
            }
            if (radius >= hazard.Radius) return false;
            if (hazard.HitLocal || !Session.LocalPlayerAlive) return true;
            PlayerMovement player = PlayerMovement.Instance;
            Vector3 offset = player.transform.position - hazard.A;
            float height = Mathf.Abs(offset.y);
            offset.y = 0f;
            if (!player.grounded || height > 6f || Mathf.Abs(offset.magnitude - radius) > WaveThickness) return true;
            hazard.HitLocal = true;
            Hurt(hazard, hazard.A);
            return true;
        }

        private static bool StepShot(Hazard hazard, float age)
        {
            if (age >= hazard.Duration || hazard.Visual == null) return false;
            Vector3 from = hazard.Visual.transform.position;
            hazard.B += Vector3.down * (hazard.Style.Gravity * Time.deltaTime);
            Vector3 step = hazard.B * Time.deltaTime;
            RaycastHit wall;
            bool landed = Physics.Raycast(from, step, out wall, step.magnitude + 0.3f, GameRefs.SolidMask, QueryTriggerInteraction.Ignore);
            bool struck = Session.LocalPlayerAlive && (PlayerMovement.Instance.transform.position - from).sqrMagnitude < 2.2f * 2.2f;
            if (landed || struck)
            {
                Detonate(hazard, landed ? wall.point : from);
                return false;
            }
            hazard.Visual.transform.position = from + step;
            if (hazard.Style.Gravity > 0f) hazard.Visual.transform.Rotate(220f * Time.deltaTime, 140f * Time.deltaTime, 0f);
            Trail(hazard, from);
            return true;
        }

        private static void Trail(Hazard hazard, Vector3 position)
        {
            if (Time.time < hazard.NextFx || !Vfx.Near(position, 100f)) return;
            hazard.NextFx = Time.time + 0.03f;
            if (hazard.Style.Gravity > 0f) Vfx.Puff(position, new Color(0.45f, 0.40f, 0.35f, 0.5f), 1, 0.5f, 1.2f, 0.6f, 0.3f);
            else Vfx.Spark(position + Random.insideUnitSphere * (0.3f * hazard.Style.BallSize), Vector3.up, hazard.Style.Color, hazard.Style.BallSize, 0.5f);
        }

        // ---------------------------------------------------------------- effect on the local player

        private static bool Touches(Vector3 center, float radius, float height)
        {
            if (!Session.LocalPlayerAlive) return false;
            Vector3 offset = PlayerMovement.Instance.transform.position - center;
            if (Mathf.Abs(offset.y) > height) return false;
            offset.y = 0f;
            return offset.sqrMagnitude < radius * radius;
        }

        private static void Hurt(Hazard hazard, Vector3 center)
        {
            if (StatusEffects.Invulnerable || LocalClient.instance == null || !Session.LocalPlayerAlive) return;
            PlayerMovement player = PlayerMovement.Instance;
            Vector3 position = player.transform.position;
            Style style = hazard.Style;
            ClientSend.PlayerHit(Mathf.Max(1, Mathf.RoundToInt(hazard.Damage)), LocalClient.instance.myId, 0f, (int)HitEffect.Normal, position);

            if (style.SlowFactor < 1f)
            {
                if (!StatusEffects.Slowed) FloatingText.Show(Combat.InFrontOfPlayer(), style.Color == frost ? "FROZEN" : "SLOWED", style.Color, 1f);
                StatusEffects.Slow(style.SlowFactor, style.SlowSeconds);
            }
            else if (hazard.Kind == HazardKind.FirePool) FloatingText.Show(Combat.InFrontOfPlayer(), "BURNING", style.Color, 0.7f);

            if (style.Knock <= 0f && style.Lift <= 0f) return;
            Vector3 away = position - center;
            away.y = 0f;
            away = away.sqrMagnitude > 0.01f ? away.normalized : -player.orientation.forward;
            player.grounded = false;
            // Several hits in a row must not add up to a trip across the island.
            Rigidbody body = player.GetRb();
            if (body == null) return;
            body.velocity = Vector3.ClampMagnitude(body.velocity + away * style.Knock + Vector3.up * style.Lift, 30f);
            player.PushPlayer();
        }
    }
}
