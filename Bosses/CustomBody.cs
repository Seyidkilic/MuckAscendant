using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MuckAscendant.Bosses
{
    /// <summary>
    /// A model of this mod worn by a vanilla monster. The base monster keeps walking, attacking and synchronising as
    /// always; its own meshes are hidden and the model plays Idle, Walk, Attack, Cast or Death according to its state.
    /// </summary>
    public sealed class CustomBody : MonoBehaviour
    {
        private const float WalkSpeed = 0.6f, CorpseSeconds = 3.5f, SinkSeconds = 2f;

        private Mob mob;
        private ArchetypeDef def;
        private GameObject model;
        private Animation clips;
        private float busyUntil;
        private string current;
        private Vector3 lastPosition;
        private float speed;

        /// <summary>Hides the base monster. The model follows in <see cref="Attach"/>, after the monster has its final size.</summary>
        public static CustomBody Prepare(Mob mob, ArchetypeDef def)
        {
            if (BundleLoader.GetPrefab(def.Model) == null || ModelLibrary.Palette == null) return null;     // stays a tinted base monster
            foreach (Renderer renderer in mob.GetComponentsInChildren<Renderer>(true))
                if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer) renderer.enabled = false;
            // Attack hitboxes come from the base animations, which must keep running although nothing of them is visible.
            Animator animator = mob.GetComponent<Animator>();
            if (animator != null) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var body = mob.gameObject.AddComponent<CustomBody>();
            body.mob = mob;
            body.def = def;
            return body;
        }

        public void Attach()
        {
            Transform root = mob.transform;
            float baseOffset = mob.agent != null ? mob.agent.baseOffset * root.lossyScale.y : 0f;
            model = ModelLibrary.Spawn(def.Model, root.position + Vector3.down * baseOffset, root.rotation, GameRefs.EnemyLayer);
            if (model == null) return;
            model.transform.localScale = Vector3.one * def.ModelScale;
            Bounds bounds = ModelLibrary.BoundsOf(model);
            model.transform.SetParent(root, true);
            clips = model.GetComponentInChildren<Animation>();

            // The base monster's collider is smaller than the model, so the model gets its own to be hit where it is seen.
            var shape = model.AddComponent<CapsuleCollider>();
            float size = Mathf.Max(0.01f, model.transform.lossyScale.y);
            shape.height = bounds.size.y / size;
            shape.radius = Mathf.Min(bounds.size.y * 0.3f, Mathf.Min(bounds.size.x, bounds.size.z) * 0.5f) / size;
            shape.center = Vector3.up * ((bounds.center.y - model.transform.position.y) / size);
            shape.isTrigger = false;
            lastPosition = root.position;
            Show("Idle", 1f, 0f);
        }

        private void Show(string clip, float rate, float fade = 0.18f, bool restart = false)
        {
            if (clips == null || clips[clip] == null || clip == current && !restart) return;
            current = clip;
            ModelLibrary.Play(clips, clip, rate, fade, restart);
        }

        private void Update()
        {
            if (model == null || mob == null) return;
            // Measured from real movement, which is right for host and clients, blinks and knockback alike.
            float step = Time.deltaTime > 0f ? (transform.position - lastPosition).magnitude / Time.deltaTime : 0f;
            lastPosition = transform.position;
            speed = Mathf.Lerp(speed, Mathf.Min(step, 30f), Time.deltaTime * 8f);
            if (Time.time < busyUntil) return;
            if (speed > WalkSpeed) Show("Walk", Mathf.Clamp(speed / 6f, 0.7f, 2f));
            else Show("Idle", 1f);
        }

        private void OnAttack(int index)
        {
            if (clips == null || mob.attackTimes == null || index < 0 || index >= mob.attackTimes.Length) return;
            bool ranged = index >= mob.attackAnimations.Length - mob.nRangedAttacks;
            string clip = ranged && clips["Cast"] != null ? "Cast" : "Attack";
            AnimationState state = clips[clip];
            if (state == null) return;
            float seconds = Mathf.Clamp(mob.attackTimes[index], 0.4f, 3f);
            busyUntil = Time.time + seconds;
            Show(clip, state.length / seconds, 0.1f, true);
        }

        /// <summary>Leaves the model behind to play its death, sink into the ground and vanish.</summary>
        public void Die()
        {
            if (model == null) return;
            GameObject corpse = model;
            model = null;
            corpse.transform.SetParent(null, true);
            foreach (Collider shape in corpse.GetComponentsInChildren<Collider>()) Destroy(shape);
            float length = 0f;
            if (clips != null && clips["Death"] != null)
            {
                length = clips["Death"].length;
                ModelLibrary.Play(clips, "Death", 1f, 0.1f, true);
            }
            corpse.AddComponent<Corpse>().SinkAfter = length + CorpseSeconds;
        }

        private void OnDestroy() { if (model != null) Destroy(model); }

        private sealed class Corpse : MonoBehaviour
        {
            public float SinkAfter;
            private float age;

            private void Update()
            {
                age += Time.deltaTime;
                if (age < SinkAfter) return;
                transform.position += Vector3.down * (2.5f * Time.deltaTime);
                if (age > SinkAfter + SinkSeconds) Destroy(gameObject);
            }
        }

        [HarmonyPatch(typeof(Mob), "Attack")]
        private static class AttackPatch
        {
            private static void Postfix(Mob __instance, int attackAnimationIndex)
            {
                try
                {
                    CustomBody body = __instance != null ? __instance.GetComponent<CustomBody>() : null;
                    if (body != null) body.OnAttack(attackAnimationIndex);
                }
                catch (System.Exception e) { Log.PatchFailed("Mob.Attack (custom body)", e); }
            }
        }

        // The hidden base body must not fall out of the model as an invisible ragdoll.
        [HarmonyPatch(typeof(TestRagdoll), "MakeRagdoll")]
        private static class RagdollPatch
        {
            private static bool Prefix(TestRagdoll __instance)
            {
                return __instance == null || __instance.GetComponent<CustomBody>() == null;
            }
        }
    }
}
