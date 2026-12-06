using System.Collections.Generic;
using MuckAscendant.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace MuckAscendant.Systems
{
    /// <summary>
    /// All particles, rings, beams and light flashes of the mod. Two shared particle systems and fixed pools are used for
    /// everything, so effects cost no instantiation, no extra materials and no per-frame garbage.
    /// </summary>
    public sealed class Vfx : MonoBehaviour
    {
        public static Vfx Instance { get; private set; }

        private const int RingPoints = 40;
        private const float RingHeight = 0.95f;         // just above the tall grass, which would hide anything lower
        private const int LinePoolSize = 72;
        private const int LightPoolSize = 12;

        private enum LineKind { Free, Ring, Beam }

        private sealed class LineFx
        {
            public LineRenderer Line;
            public LineKind Kind;
            public float Start, Duration, Width;
            public float FromRadius, ToRadius;
            public bool Hold;                  // constant brightness (telegraph) instead of fading out
            public Vector3 Center;
            public Color Color;
        }

        private sealed class LightFx
        {
            public Light Light;
            public float Start, Duration, Intensity;
        }

        private ParticleSystem glow, smoke;
        private readonly List<LineFx> lines = new List<LineFx>(LinePoolSize);
        private readonly List<LightFx> lights = new List<LightFx>(LightPoolSize);
        private readonly Vector3[] ringBuffer = new Vector3[RingPoints];
        private static Vector3[] unitCircle;

        private static Texture2D softDot;
        private static Material additive, alphaBlend;

        public static Material Additive { get { EnsureMaterials(); return additive; } }
        private static Material lineSolid;

        private static Material LineSolid
        {
            get
            {
                if (lineSolid == null) lineSolid = new Material(AlphaBlend) { name = "MuckAscendant_line", hideFlags = HideFlags.HideAndDontSave, mainTexture = Texture2D.whiteTexture };
                return lineSolid;
            }
        }

        public static Material AlphaBlend { get { EnsureMaterials(); return alphaBlend; } }

        private void Awake()
        {
            Instance = this;
            EnsureMaterials();
            glow = CreateParticles("Glow", additive, 3000);
            smoke = CreateParticles("Smoke", alphaBlend, 1000);
            for (int i = 0; i < LinePoolSize; i++) lines.Add(new LineFx { Line = CreateLine("Line" + i) });
            for (int i = 0; i < LightPoolSize; i++) lights.Add(new LightFx { Light = CreateLight("Flash" + i) });
            Session.Ended += Clear;
            Session.Starting += Clear;
        }

        private void Clear()
        {
            glow.Clear();
            smoke.Clear();
            foreach (LineFx fx in lines) { fx.Kind = LineKind.Free; fx.Line.enabled = false; }
            foreach (LightFx fx in lights) { fx.Duration = 0f; fx.Light.enabled = false; }
        }

        // ---------------------------------------------------------------- resources

        private static void EnsureMaterials()
        {
            if (additive != null) return;
            softDot = new Texture2D(64, 64, TextureFormat.RGBA32, true) { name = "MuckAscendant_dot", wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[64 * 64];
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float d = Mathf.Clamp01(1f - new Vector2(x - 31.5f, y - 31.5f).magnitude / 31.5f);
                    pixels[y * 64 + x] = new Color(1f, 1f, 1f, d * d * (3f - 2f * d));
                }
            softDot.SetPixels(pixels);
            softDot.Apply(true, true);

            Shader sprites = Shader.Find("Sprites/Default");
            additive = new Material(Shader.Find("Legacy Shaders/Particles/Additive") ?? sprites) { name = "MuckAscendant_additive", mainTexture = softDot };
            alphaBlend = new Material(sprites) { name = "MuckAscendant_alpha", mainTexture = softDot };
            softDot.hideFlags = additive.hideFlags = alphaBlend.hideFlags = HideFlags.HideAndDontSave;
        }

        private ParticleSystem CreateParticles(string name, Material material, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var system = go.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            main.playOnAwake = false;
            main.loop = true;
            main.startSpeed = 0f;
            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            ParticleSystem.ShapeModule shape = system.shape;
            shape.enabled = false;

            ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.8f, 0.45f), new GradientAlphaKey(0f, 1f) });
            color.color = gradient;
            ParticleSystem.SizeOverLifetimeModule size = system.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));
            ParticleSystem.LimitVelocityOverLifetimeModule drag = system.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.limit = 1.5f;
            drag.dampen = 0.06f;

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            system.Play();
            return system;
        }

        private LineRenderer CreateLine(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = additive;
            line.useWorldSpace = true;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.numCapVertices = 2;
            line.enabled = false;
            return line;
        }

        private Light CreateLight(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.shadows = LightShadows.None;
            light.enabled = false;
            return light;
        }

        // ---------------------------------------------------------------- public effects

        public static bool Near(Vector3 position, float distance)
        {
            PlayerMovement player = PlayerMovement.Instance;
            return player != null && (player.transform.position - position).sqrMagnitude < distance * distance;
        }

        private static int Scaled(int count) { return Mathf.RoundToInt(count * ModConfig.ParticleDensity.Value); }

        /// <summary>Glowing sparks flying outwards from a point.</summary>
        public static void Burst(Vector3 position, Color color, int count, float speed, float size, float life, float spread = 0.3f)
        {
            if (Instance != null) Emit(Instance.glow, position, color, Scaled(count), speed, size, life, spread, 0f);
        }

        /// <summary>Slow, larger, non-glowing puffs.</summary>
        public static void Puff(Vector3 position, Color color, int count, float speed, float size, float life, float spread = 1f)
        {
            if (Instance != null) Emit(Instance.smoke, position, color, Scaled(count), speed, size, life, spread, 0.6f);
        }

        private static void Emit(ParticleSystem system, Vector3 position, Color color, int count, float speed, float size, float life, float spread, float lift)
        {
            if (count <= 0 || !Near(position, 160f)) return;
            var particle = new ParticleSystem.EmitParams();
            for (int i = 0; i < count; i++)
            {
                Vector3 direction = Random.onUnitSphere;
                particle.position = position + direction * (spread * Random.value);
                particle.velocity = direction * (speed * Random.Range(0.35f, 1f)) + Vector3.up * (lift + speed * 0.15f);
                particle.startColor = Color.Lerp(color, Color.white, Random.value * 0.25f);
                particle.startSize = size * Random.Range(0.6f, 1.25f);
                particle.startLifetime = life * Random.Range(0.6f, 1.15f);
                system.Emit(particle, 1);
            }
        }

        /// <summary>One particle with an exact velocity: trails, rising embers, converging charge-up sparks.</summary>
        public static void Spark(Vector3 position, Vector3 velocity, Color color, float size, float life)
        {
            if (Instance == null || ModConfig.ParticleDensity.Value <= 0f) return;
            var particle = new ParticleSystem.EmitParams
            {
                position = position, velocity = velocity, startColor = color, startSize = size, startLifetime = life
            };
            Instance.glow.Emit(particle, 1);
        }

        /// <summary>A ring lying on the terrain that grows from one radius to another while fading out.</summary>
        public static void Ring(Vector3 center, Color color, float fromRadius, float toRadius, float seconds, float width)
        {
            StartRing(center, color, fromRadius, toRadius, seconds, width, false);
        }

        /// <summary>Warning circle: full size at once, constant brightness, gone when the attack lands.</summary>
        public static void Telegraph(Vector3 center, Color color, float radius, float seconds)
        {
            StartRing(center, color, radius, radius, seconds, 0.4f, true);
            StartRing(center, color, 0.2f, radius, seconds, 0.3f, true);
        }

        private static void StartRing(Vector3 center, Color color, float from, float to, float seconds, float width, bool hold)
        {
            LineFx fx = Take(center);
            if (fx == null) return;
            fx.Kind = LineKind.Ring;
            fx.Center = center;
            fx.Color = color;
            fx.FromRadius = from;
            fx.ToRadius = to;
            fx.Duration = seconds;
            fx.Width = width;
            fx.Hold = hold;
            // Warnings must also be readable in front of a bright background, where glow alone disappears.
            fx.Line.sharedMaterial = hold ? LineSolid : additive;
            fx.Line.loop = true;
            fx.Line.positionCount = RingPoints;
            Instance.LayRing(fx, from);
            Instance.Paint(fx, 0f);
        }

        public static void Beam(Vector3 from, Vector3 to, Color color, float width, float seconds)
        {
            LineFx fx = Take(from);
            if (fx == null) return;
            StartBeam(fx, color, width, seconds);
            fx.Line.positionCount = 2;
            fx.Line.SetPosition(0, from);
            fx.Line.SetPosition(1, to);
            Instance.Paint(fx, 0f);
        }

        /// <summary>Jagged bolt between two points.</summary>
        public static void Lightning(Vector3 from, Vector3 to, Color color, float width, float seconds)
        {
            LineFx fx = Take(from);
            if (fx == null) return;
            StartBeam(fx, color, width, seconds);
            float length = Vector3.Distance(from, to);
            int points = Mathf.Clamp(Mathf.CeilToInt(length / 1.2f) + 1, 3, 24);
            fx.Line.positionCount = points;
            for (int i = 0; i < points; i++)
            {
                Vector3 point = Vector3.Lerp(from, to, i / (float)(points - 1));
                if (i > 0 && i < points - 1) point += Random.insideUnitSphere * Mathf.Min(0.9f, length * 0.12f);
                fx.Line.SetPosition(i, point);
            }
            Instance.Paint(fx, 0f);
        }

        private static void StartBeam(LineFx fx, Color color, float width, float seconds)
        {
            fx.Kind = LineKind.Beam;
            fx.Color = color;
            fx.Width = width;
            fx.Duration = seconds;
            fx.Hold = false;
            fx.Line.loop = false;
            fx.Line.sharedMaterial = additive;
        }

        public static void Flash(Vector3 position, Color color, float range, float intensity, float seconds)
        {
            if (Instance == null || !Near(position, 160f)) return;
            foreach (LightFx fx in Instance.lights)
            {
                if (fx.Light.enabled) continue;
                fx.Light.transform.position = position;
                fx.Light.color = color;
                fx.Light.range = range;
                fx.Light.intensity = fx.Intensity = intensity;
                fx.Duration = seconds;
                fx.Start = Time.time;
                fx.Light.enabled = true;
                return;
            }
        }

        /// <summary>Standard explosion look: flash, sparks, smoke and a shock ring.</summary>
        public static void Explosion(Vector3 position, Color color, float radius)
        {
            Flash(position + Vector3.up, color, radius * 4f, 5f, 0.45f);
            Burst(position, color, 36, radius * 3.2f, 0.55f, 0.7f, radius * 0.3f);
            Puff(position, new Color(color.r * 0.35f, color.g * 0.35f, color.b * 0.35f, 0.5f), 10, radius * 0.8f, radius * 0.7f, 1.1f, radius * 0.5f);
            Ring(position, color, radius * 0.25f, radius, 0.4f, 0.6f);
        }

        public static void Shake(Vector3 source, float reach, float strength)
        {
            float amount = strength * ModConfig.ScreenShake.Value;
            if (amount <= 0.01f || CameraShaker.Instance == null || PlayerMovement.Instance == null) return;
            float distance = Vector3.Distance(PlayerMovement.Instance.transform.position, source);
            if (distance < reach) CameraShaker.Instance.DamageShake(Mathf.Clamp01(amount * (1f - distance / reach)));
        }

        /// <summary>Permanent pillar of light. The caller owns (and destroys) the returned object.</summary>
        public static GameObject Beacon(Vector3 basePosition, Color color, float height, float width, float alpha)
        {
            var root = new GameObject("Beacon");
            root.transform.position = basePosition;
            for (int i = 0; i < 2; i++)
            {
                GameObject pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pillar.name = i == 0 ? "Outer" : "Core";
                DestroyImmediate(pillar.GetComponent<Collider>());
                pillar.transform.SetParent(root.transform, false);
                float w = width * (i == 0 ? 1f : 0.4f);
                pillar.transform.localScale = new Vector3(w, height * 0.5f, w);
                pillar.transform.localPosition = Vector3.up * (height * 0.5f);
                var renderer = pillar.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = PillarMaterial(color, i == 0 ? alpha : Mathf.Min(1f, alpha + 0.4f));
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            AddGlow(root.transform, Vector3.up * 6f, color, 30f, 1.3f);
            return root;
        }

        private static readonly Dictionary<Color, Material> glowMaterials = new Dictionary<Color, Material>();

        /// <summary>Shared unlit, additive material for solid effect meshes.</summary>
        public static Material GlowMaterial(Color color)
        {
            Material material;
            if (glowMaterials.TryGetValue(color, out material) && material != null) return material;
            material = new Material(Additive) { name = "Glow", hideFlags = HideFlags.HideAndDontSave, mainTexture = Texture2D.whiteTexture };
            if (material.HasProperty("_TintColor")) material.SetColor("_TintColor", new Color(color.r, color.g, color.b, 1f) * 0.5f);
            glowMaterials[color] = material;
            return material;
        }

        /// <summary>Like <see cref="GlowMaterial"/>, but keeps its colour in front of a bright sky.</summary>
        public static Material FlatMaterial(Color color)
        {
            Material material;
            if (flatMaterials.TryGetValue(color, out material) && material != null) return material;
            material = new Material(AlphaBlend) { name = "Flat", hideFlags = HideFlags.HideAndDontSave, mainTexture = Texture2D.whiteTexture, color = color };
            flatMaterials[color] = material;
            return material;
        }

        private static readonly Dictionary<Color, Material> flatMaterials = new Dictionary<Color, Material>();
        private static readonly Dictionary<Color, Material> pillarMaterials = new Dictionary<Color, Material>();

        private static Material PillarMaterial(Color color, float alpha)
        {
            color.a = alpha;
            Material material;
            if (pillarMaterials.TryGetValue(color, out material) && material != null) return material;
            material = new Material(Shader.Find("Sprites/Default")) { name = "Beacon", color = color, renderQueue = 3000, hideFlags = HideFlags.HideAndDontSave };
            pillarMaterials[color] = material;
            return material;
        }

        public static Light AddGlow(Transform parent, Vector3 localPosition, Color color, float range, float intensity)
        {
            var go = new GameObject("Glow");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
            return light;
        }

        /// <summary>Recolours an object. The material instances this creates are freed by <see cref="OwnedMaterials"/>.</summary>
        public static void Tint(GameObject root, Color tint, float amount, float emission)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                // Per renderer, because a dying mob's body is detached and outlives the mob object as a ragdoll.
                var owned = renderer.GetComponent<OwnedMaterials>();
                if (owned == null) owned = renderer.gameObject.AddComponent<OwnedMaterials>();
                foreach (Material material in renderer.materials)
                {
                    if (material == null) continue;
                    owned.Add(material);
                    // Multiplying a dark green skin with purple gives black, so the skin is reduced to its brightness first.
                    if (material.HasProperty("_MainTex") && material.GetTexture("_MainTex") != null) material.SetTexture("_MainTex", Grayscale(material.GetTexture("_MainTex")));
                    if (material.HasProperty("_Color"))
                    {
                        Color own = material.GetColor("_Color");
                        Color shaded = tint * Mathf.Lerp(0.7f, 1.25f, own.grayscale);
                        shaded.a = own.a;
                        material.SetColor("_Color", Color.Lerp(own, shaded, amount));
                    }
                    if (!material.HasProperty("_EmissionColor")) continue;
                    material.EnableKeyword("_EMISSION");
                    material.SetColor("_EmissionColor", tint * emission);
                }
            }
        }

        private static readonly Dictionary<Texture, Texture2D> grayscale = new Dictionary<Texture, Texture2D>();

        private static Texture Grayscale(Texture source)
        {
            Texture2D result;
            if (grayscale.TryGetValue(source, out result) && result != null) return result;
            if (grayscale.ContainsValue(source as Texture2D)) return source;      // already converted (second tint)

            int width = Mathf.Min(source.width, 256), height = Mathf.Min(source.height, 256);
            RenderTexture target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            RenderTexture previous = RenderTexture.active;
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            result = new Texture2D(width, height, TextureFormat.RGBA32, true) { name = source.name + "_gray", filterMode = source.filterMode, wrapMode = source.wrapMode, hideFlags = HideFlags.HideAndDontSave };
            result.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);

            Color[] pixels = result.GetPixels();
            for (int i = 0; i < pixels.Length; i++)
            {
                float value = Mathf.Max(pixels[i].r, Mathf.Max(pixels[i].g, pixels[i].b));
                value = 0.45f + 0.55f * value;
                pixels[i] = new Color(value, value, value, pixels[i].a);
            }
            result.SetPixels(pixels);
            result.Apply(true, true);
            grayscale[source] = result;
            return result;
        }

        // ---------------------------------------------------------------- animation

        private static LineFx Take(Vector3 position)
        {
            if (Instance == null || !Near(position, 200f)) return null;
            LineFx oldest = null;
            foreach (LineFx fx in Instance.lines)
            {
                if (fx.Kind == LineKind.Free) { oldest = fx; break; }
                if (!fx.Hold && (oldest == null || fx.Start < oldest.Start)) oldest = fx;
            }
            if (oldest == null) return null;
            oldest.Start = Time.time;
            oldest.Line.enabled = true;
            return oldest;
        }

        private void Update()
        {
            float now = Time.time;
            for (int i = 0; i < lines.Count; i++)
            {
                LineFx fx = lines[i];
                if (fx.Kind == LineKind.Free) continue;
                float t = (now - fx.Start) / fx.Duration;
                if (t >= 1f)
                {
                    fx.Kind = LineKind.Free;
                    fx.Line.enabled = false;
                    continue;
                }
                if (fx.Kind == LineKind.Ring && !Mathf.Approximately(fx.FromRadius, fx.ToRadius))
                    LayRing(fx, Mathf.Lerp(fx.FromRadius, fx.ToRadius, t));
                Paint(fx, t);
            }
            for (int i = 0; i < lights.Count; i++)
            {
                LightFx fx = lights[i];
                if (!fx.Light.enabled) continue;
                float t = (now - fx.Start) / fx.Duration;
                if (t >= 1f) fx.Light.enabled = false;
                else fx.Light.intensity = fx.Intensity * (1f - t);
            }
        }

        private void Paint(LineFx fx, float t)
        {
            Color color = fx.Color;
            color.a = fx.Hold ? 0.85f : 1f - t * t;
            fx.Line.startColor = fx.Line.endColor = color;
            fx.Line.widthMultiplier = fx.Kind == LineKind.Beam ? fx.Width * (1f - t) : fx.Width;
        }

        private void LayRing(LineFx fx, float radius)
        {
            if (unitCircle == null)
            {
                unitCircle = new Vector3[RingPoints];
                for (int i = 0; i < RingPoints; i++)
                {
                    float angle = i * Mathf.PI * 2f / RingPoints;
                    unitCircle[i] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                }
            }
            for (int i = 0; i < RingPoints; i++)
            {
                Vector3 point = fx.Center + unitCircle[i] * radius;
                RaycastHit hit;
                if (Physics.Raycast(point + Vector3.up * 12f, Vector3.down, out hit, 30f, GameRefs.GroundMask, QueryTriggerInteraction.Ignore)) point.y = hit.point.y;
                point.y += RingHeight;
                ringBuffer[i] = point;
            }
            fx.Line.SetPositions(ringBuffer);
        }
    }

    /// <summary>Destroys the material instances created for an object together with it (Unity does not do this itself).</summary>
    public sealed class OwnedMaterials : MonoBehaviour
    {
        private readonly List<Material> items = new List<Material>();

        public void Add(Material material)
        {
            if (!items.Contains(material)) items.Add(material);
        }

        private void OnDestroy()
        {
            foreach (Material material in items) if (material != null) Destroy(material);
            items.Clear();
        }
    }
}
