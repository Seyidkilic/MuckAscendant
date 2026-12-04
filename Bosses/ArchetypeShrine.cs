using System.Collections.Generic;
using MuckIlkMod.Core;
using MuckIlkMod.Systems;
using MuckIlkMod.UI;
using UnityEngine;

namespace MuckIlkMod.Bosses
{
    /// <summary>
    /// Single-use, beacon-lit shrine that calls one archetype. It is a recoloured copy of the normal boss shrine and
    /// takes part in the game's own interaction protocol, so any player in the lobby can use it.
    /// </summary>
    public sealed class ArchetypeShrine : MonoBehaviour, SharedObject, Interactable
    {
        private const float SummonDelay = 1.3f;

        public ArchetypeDef Def;
        public GameObject Beacon;
        public GameObject DestroyFx;

        private int id;
        private bool started;

        public void Interact() { if (!started) ClientSend.Interact(id); }
        public void LocalExecute() { }

        public void AllExecute()
        {
            if (started) return;
            started = true;
            PlayDestruction();
            Invoke(nameof(RemoveFromWorld), SummonDelay + 0.05f);
        }

        public void ServerExecute(int fromClient)
        {
            // The host runs ServerExecute and AllExecute, other players only AllExecute.
            PlayerManager player;
            string who = GameManager.players.TryGetValue(fromClient, out player) && player != null ? player.username : "Someone";
            ServerSend.SendChatMessage(-1, "", "<color=orange>" + who + " summoned " + Def.ColoredName);
            Banners.Everyone(Def.Name, Def.Warning, Def.Tint);
            Invoke(nameof(SpawnBoss), SummonDelay);
        }

        private void PlayDestruction()
        {
            if (Beacon != null) Destroy(Beacon);
            if (DestroyFx != null) Instantiate(DestroyFx, transform.position, DestroyFx.transform.rotation);
        }

        private void SpawnBoss() { EliteSpawner.Spawn(Def, transform.position); }

        private void RemoveFromWorld()
        {
            if (ResourceManager.Instance != null) ResourceManager.Instance.list.Remove(id);
            Destroy(transform.root.gameObject);
        }

        private void OnDestroy() { if (Beacon != null) Destroy(Beacon); }

        public void RemoveObject() { Destroy(transform.root.gameObject); }
        public string GetName() { return "Summon " + Def.Name; }
        public bool IsStarted() { return started; }
        public void SetId(int newId) { id = newId; }
        public int GetId() { return id; }
    }

    /// <summary>Places one shrine per mini-boss on dry, flat land, as far apart as possible (host decides, everyone builds).</summary>
    public static class ArchetypeShrines
    {
        private const int FirstId = 1500000;          // the world generator counts up from 0
        private const float SearchRadius = 1250f;
        private const float Spacing = 100f;
        private const int Candidates = 160;
        private const float MinFlatness = 0.866f;     // cos 30 degrees
        private const float ShrineScale = 1.4f;

        private static readonly List<Vector3> placed = new List<Vector3>();

        public static void Init()
        {
            Session.Starting += placed.Clear;
            ModNet.OnClient(NetOp.ShrineSpawn, (sender, packet) =>
                Build(packet.ReadInt(), (ArchetypeKind)packet.ReadInt(), packet.ReadVector3(), packet.ReadFloat()));
        }

        /// <summary>Host only. Returns how many shrines were placed.</summary>
        public static int PlaceAll()
        {
            foreach (ArchetypeDef def in Archetypes.All)
            {
                if (!def.IsMiniBoss) continue;
                Vector3 position;
                if (!FindSpot(out position))
                {
                    Log.Warn("No suitable land found for the " + def.Name + " shrine.");
                    continue;
                }
                placed.Add(position);
                int id = FirstId + (int)def.Kind;
                float yaw = Random.Range(0f, 360f);
                ModNet.Broadcast(NetOp.ShrineSpawn, p =>
                {
                    p.Write(id);
                    p.Write((int)def.Kind);
                    p.Write(position);
                    p.Write(yaw);
                });
            }
            return placed.Count;
        }

        private static bool FindSpot(out Vector3 best)
        {
            best = Vector3.zero;
            // Spacing is relaxed step by step, so small islands still get every shrine.
            for (float spacing = Spacing; spacing > 10f; spacing *= 0.6f)
            {
                float bestScore = -1f;
                for (int i = 0; i < Candidates; i++)
                {
                    Vector2 spot = Random.insideUnitCircle * SearchRadius;
                    Vector3 point, normal;
                    if (!GameRefs.GroundAt(new Vector3(spot.x, 0f, spot.y), out point, out normal)) continue;
                    if (point.y < GameRefs.WaterLevel + 1.5f || normal.y < MinFlatness) continue;
                    if (Physics.CheckSphere(point + Vector3.up * 2f, 2.5f, 1 << GameRefs.ObjectLayer, QueryTriggerInteraction.Ignore)) continue;
                    float nearest = 10000f;
                    foreach (Vector3 other in placed) nearest = Mathf.Min(nearest, Vector3.Distance(other, point));
                    if (nearest < spacing || nearest <= bestScore) continue;
                    bestScore = nearest;
                    best = point;
                    if (placed.Count == 0) return true;
                }
                if (bestScore >= 0f) return true;
            }
            return false;
        }

        private static void Build(int id, ArchetypeKind kind, Vector3 position, float yaw)
        {
            ArchetypeDef def = Archetypes.Get(kind);
            ShrineBoss template = FindTemplate();
            if (def == null || template == null || ResourceManager.Instance == null)
            {
                Log.Error("The shrine for " + kind + " could not be built (no boss shrine to copy).");
                return;
            }

            GameObject source = template.transform.root.gameObject;
            GameObject root = Object.Instantiate(source, position, Quaternion.Euler(0f, yaw, 0f) * source.transform.rotation);
            root.name = def.Name + " Shrine";
            root.transform.localScale = source.transform.localScale * ShrineScale;
            root.SetActive(true);

            var original = root.GetComponentInChildren<ShrineBoss>(true);
            var shrine = original.gameObject.AddComponent<ArchetypeShrine>();
            shrine.Def = def;
            shrine.DestroyFx = original.destroyShrineFx;
            Object.DestroyImmediate(original);
            shrine.SetId(id);
            ResourceManager.Instance.AddObject(id, root);

            Vfx.Tint(root, def.Tint, 0.7f, 0.5f);
            Vfx.AddGlow(root.transform, Vector3.up * 3f, def.Tint, 14f, 1.4f);
            shrine.Beacon = Vfx.Beacon(position, def.Tint, 220f, 1.6f, 0.35f);
            Log.Debug(def.Name + " shrine at " + position);
        }

        // Prefers the prefab asset: instances in the world may already be used up or deactivated.
        private static ShrineBoss FindTemplate()
        {
            ShrineBoss fallback = null;
            foreach (ShrineBoss shrine in Resources.FindObjectsOfTypeAll<ShrineBoss>())
            {
                if (shrine == null) continue;
                if (!shrine.gameObject.scene.IsValid()) return shrine;
                if (!shrine.IsStarted()) fallback = shrine;
            }
            return fallback;
        }
    }
}
