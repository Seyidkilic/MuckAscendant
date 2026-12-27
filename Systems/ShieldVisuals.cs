using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Items;
using UnityEngine;

namespace MuckAscendant.Systems
{
    /// <summary>
    /// Shield models: at the left edge of the own view, and on the left arm of every other player. Raising, holding and
    /// being struck are animated in code from the block state.
    /// </summary>
    [DefaultExecutionOrder(2000)]        // after the camera and the player animations have moved
    public sealed class ShieldVisuals : MonoBehaviour
    {
        private static readonly Vector3 lowered = new Vector3(-0.86f, -0.58f, 1.15f), raised = new Vector3(-0.30f, -0.24f, 1.0f);
        private static readonly Vector3 armLowered = new Vector3(-0.75f, 0.35f, 0.15f), armRaised = new Vector3(-0.25f, 0.75f, 0.85f);

        private sealed class Carried
        {
            public GameObject Model;
            public int Item = -1;
            public float Lift;
        }

        private static float struckAt = -10f;
        private static bool struckParry;

        private readonly Carried own = new Carried();
        private readonly Dictionary<int, Carried> others = new Dictionary<int, Carried>();
        private readonly List<int> gone = new List<int>();

        private void Awake()
        {
            Session.Starting += Clear;
            Session.Ended += Clear;
        }

        /// <summary>The own shield was hit.</summary>
        public static void Strike(bool parry)
        {
            struckAt = Time.time;
            struckParry = parry;
        }

        private void Clear()
        {
            Remove(own);
            foreach (Carried carried in others.Values) Remove(carried);
            others.Clear();
        }

        private static void Remove(Carried carried)
        {
            if (carried.Model != null) Destroy(carried.Model);
            carried.Model = null;
            carried.Item = -1;
            carried.Lift = 0f;
        }

        // Returns false when there is nothing to show.
        private static bool Ensure(Carried carried, int item, int layer, float scale)
        {
            ShieldDef shield = item >= 0 ? SkyContent.ShieldOf(item) : null;
            if (shield == null)
            {
                if (carried.Item >= 0) Remove(carried);
                return false;
            }
            if (carried.Item == item && carried.Model != null) return true;
            Remove(carried);
            carried.Item = item;
            carried.Model = ModelLibrary.Spawn(shield.Model, Vector3.zero, Quaternion.identity, layer);
            if (carried.Model == null) return false;
            carried.Model.transform.localScale = Vector3.one * scale;
            foreach (Renderer renderer in carried.Model.GetComponentsInChildren<Renderer>()) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return true;
        }

        private void LateUpdate()
        {
            if (!Session.InGame)
            {
                if (own.Item >= 0 || others.Count > 0) Clear();
                return;
            }
            ShowOwn();
            ShowOthers();
        }

        private void ShowOwn()
        {
            MoveCamera view = MoveCamera.Instance;
            UseInventory hands = UseInventory.Instance;
            Camera eye = view != null ? view.gunCamera != null ? view.gunCamera : view.mainCam : null;
            ShieldDef shield = Shields.Equipped;
            bool visible = eye != null && hands != null && hands.renderTransform != null && Session.LocalPlayerAlive && view.state == MoveCamera.CameraState.Player;
            if (!Ensure(own, visible && shield != null ? shield.Item.id : -1, visible ? hands.renderTransform.gameObject.layer : 0, 0.21f)) return;

            own.Lift = Mathf.MoveTowards(own.Lift, Shields.Blocking ? 1f : 0f, Time.deltaTime * 9f);
            float lift = Mathf.SmoothStep(0f, 1f, own.Lift);
            // A blocked hit pushes the shield towards the face, a parry snaps it outwards.
            float age = Time.time - struckAt, kick = age < 0.3f ? Mathf.Sin(age / 0.3f * Mathf.PI) : 0f;
            Vector3 offset = Vector3.Lerp(lowered, raised, lift);
            offset += struckParry ? new Vector3(0.10f, 0.12f, 0.30f) * kick : new Vector3(-0.04f, -0.05f, -0.22f) * kick;
            offset.y += Mathf.Sin(Time.time * 1.7f) * 0.008f;
            Transform camera = eye.transform;
            own.Model.transform.position = camera.TransformPoint(offset);
            Quaternion rest = Quaternion.Euler(12f, -48f, 14f), up = Quaternion.Euler(-4f, -10f, 3f);
            own.Model.transform.rotation = camera.rotation * Quaternion.Slerp(rest, up, lift) * Quaternion.Euler(struckParry ? -22f * kick : 14f * kick, 0f, 0f);
        }

        private void ShowOthers()
        {
            if (GameManager.players == null) return;
            foreach (KeyValuePair<int, PlayerManager> entry in GameManager.players)
            {
                PlayerManager player = entry.Value;
                if (player == null || player.onlinePlayer == null) continue;
                int item;
                bool blocking;
                bool known = Shields.TryGetRemote(entry.Key, out item, out blocking) && !player.dead && player.gameObject.activeInHierarchy;
                Carried carried;
                if (!others.TryGetValue(entry.Key, out carried))
                {
                    if (!known) continue;
                    others[entry.Key] = carried = new Carried();
                }
                if (!Ensure(carried, known ? item : -1, player.gameObject.layer, 0.75f)) continue;
                carried.Lift = Mathf.MoveTowards(carried.Lift, blocking ? 1f : 0f, Time.deltaTime * 7f);
                float lift = Mathf.SmoothStep(0f, 1f, carried.Lift);
                Transform body = player.onlinePlayer.transform;
                carried.Model.transform.position = body.position + body.rotation * Vector3.Lerp(armLowered, armRaised, lift);
                carried.Model.transform.rotation = body.rotation * Quaternion.Slerp(Quaternion.Euler(0f, -80f, 0f), Quaternion.Euler(0f, -8f, 0f), lift);
            }
            gone.Clear();
            foreach (KeyValuePair<int, Carried> entry in others)
            {
                PlayerManager player;
                if (GameManager.players.TryGetValue(entry.Key, out player) && player != null) continue;
                Remove(entry.Value);
                gone.Add(entry.Key);
            }
            foreach (int id in gone) others.Remove(id);
        }
    }
}
