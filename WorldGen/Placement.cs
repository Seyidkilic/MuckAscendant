using System.Collections.Generic;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.WorldGen
{
    /// <summary>Free, level places on the island, and the invisible part of things players can use.</summary>
    public static class Placement
    {
        private const float SearchRadius = 1100f;

        /// <summary>
        /// A dry spot whose whole footprint is level and free of trees, rocks and buildings. The distance to
        /// <paramref name="others"/> is relaxed step by step on small islands.
        /// </summary>
        public static bool TryFindClearSpot(float footprint, float spacing, List<Vector3> others, out Vector3 spot)
        {
            for (int round = 0; round < 4; round++, spacing *= 0.5f)
                for (int i = 0; i < 150; i++)
                {
                    Vector2 pick = Random.insideUnitCircle * SearchRadius;
                    if (!IsClear(new Vector3(pick.x, 0f, pick.y), footprint, out spot)) continue;
                    bool free = true;
                    if (others != null) foreach (Vector3 other in others) free &= (other - spot).sqrMagnitude > spacing * spacing;
                    if (free) return true;
                }
            spot = Vector3.zero;
            return false;
        }

        private static bool IsClear(Vector3 position, float footprint, out Vector3 spot)
        {
            Vector3 normal;
            if (!GameRefs.GroundAt(position, out spot, out normal) || spot.y < GameRefs.WaterLevel + 1.5f || normal.y < 0.94f) return false;
            float lowest = spot.y;
            for (int i = 0; i < 6; i++)
            {
                Vector3 edge = spot + Quaternion.Euler(0f, i * 60f, 0f) * Vector3.forward * footprint, point;
                if (!GameRefs.GroundAt(edge, out point, out normal) || Mathf.Abs(point.y - spot.y) > footprint * 0.22f) return false;
                lowest = Mathf.Min(lowest, point.y);
            }
            if (Physics.CheckSphere(spot + Vector3.up * footprint, footprint * 1.1f, 1 << GameRefs.ObjectLayer, QueryTriggerInteraction.Ignore)) return false;
            spot.y = lowest;                    // sinks the uphill side a little instead of leaving a gap below
            return true;
        }

        private static int InteractLayer
        {
            get
            {
                int mask = DetectInteractables.Instance != null ? DetectInteractables.Instance.whatIsInteractable.value : 0;
                for (int layer = 0; layer < 32; layer++) if ((mask & (1 << layer)) != 0) return layer;
                int named = LayerMask.NameToLayer("Interact");
                return named >= 0 ? named : 0;
            }
        }

        /// <summary>
        /// A trigger that offers the game's interact key. The game looks for the component on the collider's own object,
        /// so a relay there passes everything on to <paramref name="target"/>. It must be smaller than the solid object
        /// around it: the game's sphere cast does not see a trigger the player already touches.
        /// </summary>
        public static GameObject AddInteraction(Transform parent, Vector3 center, Vector3 size, Interactable target)
        {
            var go = new GameObject("Use") { layer = InteractLayer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            go.AddComponent<InteractionRelay>().Target = target;
            return go;
        }
    }

    public sealed class InteractionRelay : MonoBehaviour, Interactable
    {
        public Interactable Target;

        public void Interact() { Target.Interact(); }
        public void LocalExecute() { Target.LocalExecute(); }
        public void AllExecute() { Target.AllExecute(); }
        public void ServerExecute(int fromClient) { Target.ServerExecute(fromClient); }
        public void RemoveObject() { Target.RemoveObject(); }
        public string GetName() { return Target.GetName(); }
        public bool IsStarted() { return Target.IsStarted(); }
    }
}
