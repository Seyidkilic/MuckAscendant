using System;
using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Systems;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace MuckAscendant.Bosses
{
    /// <summary>
    /// Single-use, beacon-lit shrine that calls one archetype. It is a recoloured copy of the normal boss shrine and
    /// takes part in the game's own interaction protocol, so any player in the lobby can use it.
    /// </summary>
    public sealed class ArchetypeShrine : MonoBehaviour, SharedObject, Interactable
    {
        private const float SummonDelay = 1.3f;
        private const float RequestCooldown = 0.75f;

        public ArchetypeDef Def;
        public GameObject Beacon;
        public GameObject DestroyFx;

        private int id;
        private bool started;      // set on every machine once the shrine was used
        private bool summoned;     // host only: ServerExecute ran, the boss is on its way
        private float lastRequest = -10f;

        public void Interact()
        {
            // Holding the interact key would otherwise send one request per frame until the host answers.
            if (started || summoned || Time.unscaledTime - lastRequest < RequestCooldown) return;
            lastRequest = Time.unscaledTime;
            ClientSend.Interact(id);
        }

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
            // The host runs ServerExecute and AllExecute, other players only AllExecute. Two players using the shrine
            // in the same frame both reach the host before either AllExecute arrives, so the host keeps its own flag.
            if (summoned || Def == null) return;
            summoned = true;
            PlayerManager player;
            string who = GameManager.players != null && GameManager.players.TryGetValue(fromClient, out player) && player != null ? player.username : "Someone";
            ServerSend.SendChatMessage(-1, "", "<color=orange>" + who + " summoned " + Def.ColoredName);
            Banners.Everyone(Def.Name, Def.Warning, Def.Tint);
            Invoke(nameof(SpawnBoss), SummonDelay);
        }

        private void PlayDestruction()
        {
            if (Beacon != null) Destroy(Beacon);
            if (DestroyFx != null) Instantiate(DestroyFx, transform.position, DestroyFx.transform.rotation);
        }

        private void SpawnBoss()
        {
            Log.Guard("Shrine summon " + (Def != null ? Def.Name : "?"), () => EliteSpawner.Spawn(Def, ArchetypeShrines.SummonPoint(transform.root)));
        }

        private void RemoveFromWorld()
        {
            if (ResourceManager.Instance != null) ResourceManager.Instance.list.Remove(id);
            Destroy(transform.root.gameObject);
        }

        private void OnDestroy() { if (Beacon != null) Destroy(Beacon); }

        public void RemoveObject() { Destroy(transform.root.gameObject); }
        public string GetName() { return Def != null ? "Summon " + Def.Name : "Shrine"; }
        public bool IsStarted() { return started || summoned; }
        public void SetId(int newId) { id = newId; }
        public int GetId() { return id; }
    }

    /// <summary>Places one shrine per mini-boss on dry, flat land, as far apart as possible (host decides, everyone builds).</summary>
    public static class ArchetypeShrines
    {
        private const int FirstId = 1500000;           // the world generator counts up from 0
        private const float SearchRadius = 1250f;
        private const float Spacing = 100f;
        private const int Candidates = 160;
        private const float MinFlatness = 0.866f;     // cos 30 degrees
        private const float ShrineScale = 1.4f;
        private const float SinkDepth = 0.15f;        // hides the gap under the base on slightly uneven ground

        private sealed class PendingBuild
        {
            public int Id;
            public ArchetypeKind Kind;
            public Vector3 Position;
            public float Yaw;
        }

        private static readonly List<Vector3> placed = new List<Vector3>();
        // Shrine messages that arrived while this client was still loading the match.
        private static readonly List<PendingBuild> pending = new List<PendingBuild>();
        // Host: every shrine sent this match, so a player who announces itself can be brought up to date.
        private static readonly List<PendingBuild> sent = new List<PendingBuild>();

        public static void Init()
        {
            Session.Starting += () =>
            {
                placed.Clear();
                sent.Clear();
                if (pending.Count == 0) return;
                var waiting = new List<PendingBuild>(pending);
                pending.Clear();
                foreach (PendingBuild build in waiting) Build(build.Id, build.Kind, build.Position, build.Yaw);
            };
            Session.Ended += () =>
            {
                pending.Clear();
                sent.Clear();
            };
            ModNet.OnClient(NetOp.ShrineSpawn, (sender, packet) =>
            {
                int id = NetRead.Int(packet, FirstId, FirstId + 99, "shrine");
                var kind = NetRead.Enum<ArchetypeKind>(packet, "archetype");
                Vector3 position = NetRead.Position(packet, "position");
                float yaw = NetRead.Float(packet, -3600f, 3600f, "rotation");
                Build(id, kind, position, yaw);
            });
            ModNet.PeerReady += Resync;
            SaveHooks.PlayerRestored += client => Resync(client, ModNet.PeerProtocol(client));
            SaveHooks.Register("archetypeShrines", CaptureSave, RestoreSave);
        }

        // Unused shrines that still stand. A shrine that was used is gone for good, as in the match that was saved.
        private static JsonObject CaptureSave()
        {
            var shrines = new JsonArray();
            if (ResourceManager.Instance != null)
                foreach (PendingBuild shrine in sent)
                {
                    GameObject root;
                    if (!ResourceManager.Instance.list.TryGetValue(shrine.Id, out root) || root == null) continue;
                    ArchetypeShrine stone = root.GetComponentInChildren<ArchetypeShrine>();
                    if (stone == null || stone.IsStarted()) continue;
                    shrines.Add(new JsonObject()
                        .Set("kind", shrine.Kind.ToString())
                        .Set("kindId", (int)shrine.Kind)
                        .Set("pos", SaveKeys.Vector(shrine.Position))
                        .Set("yaw", SaveKeys.Round(shrine.Yaw)));
                }
            return new JsonObject().Set("shrines", shrines);
        }

        private static void RestoreSave(JsonObject data)
        {
            JsonArray shrines = data.Arr("shrines");
            if (shrines == null) return;
            foreach (JsonNode item in shrines.Items)
            {
                JsonObject shrine = item as JsonObject;
                Vector3 position;
                if (shrine == null || !SaveKeys.ReadVector(shrine.Arr("pos"), out position)) continue;
                ArchetypeKind kind;
                ArchetypeDef def = null;
                try { def = Archetypes.Get((ArchetypeKind)Enum.Parse(typeof(ArchetypeKind), shrine.Str("kind", ""), false)); }
                catch (ArgumentException) { }
                if (def == null && Enum.IsDefined(typeof(ArchetypeKind), shrine.Int("kindId", -1)))
                {
                    kind = (ArchetypeKind)shrine.Int("kindId", -1);
                    def = Archetypes.Get(kind);
                }
                if (def == null || !def.IsMiniBoss) continue;
                placed.Add(position);
                Broadcast(def, position, shrine.Float("yaw", 0f));
            }
        }

        // Building is idempotent on every client, so resending the unused shrines can only fill a gap.
        private static void Resync(int client, int protocol)
        {
            if (LocalClient.instance == null || client == LocalClient.instance.myId || ResourceManager.Instance == null) return;
            foreach (PendingBuild shrine in sent)
            {
                // Only shrines that still stand and are not being used right now (they vanish a moment after use).
                GameObject root;
                if (!ResourceManager.Instance.list.TryGetValue(shrine.Id, out root) || root == null) continue;
                ArchetypeShrine stone = root.GetComponentInChildren<ArchetypeShrine>();
                if (stone != null && !stone.IsStarted()) Send(client, shrine);
            }
        }

        private static void Write(Packet packet, PendingBuild shrine)
        {
            packet.Write(shrine.Id);
            packet.Write((int)shrine.Kind);
            packet.Write(shrine.Position);
            packet.Write(shrine.Yaw);
        }

        private static void Send(int client, PendingBuild shrine) { ModNet.SendTo(client, NetOp.ShrineSpawn, p => Write(p, shrine)); }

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
                Broadcast(def, position, Random.Range(0f, 360f));
            }
            return placed.Count;
        }

        private static void Broadcast(ArchetypeDef def, Vector3 position, float yaw)
        {
            var shrine = new PendingBuild { Id = FirstId + (int)def.Kind, Kind = def.Kind, Position = position, Yaw = yaw };
            sent.RemoveAll(s => s.Id == shrine.Id);
            sent.Add(shrine);
            ModNet.Broadcast(NetOp.ShrineSpawn, p => Write(p, shrine));
        }

        /// <summary>
        /// Where the boss of a shrine appears: on the ground in front of the stone, never inside its collider, on top of
        /// it or under the terrain.
        /// </summary>
        public static Vector3 SummonPoint(Transform shrine)
        {
            Vector3 center = shrine.position, point;
            if (GameRefs.TryFindSpawnPoint(center, 5f, 9f, out point)) return point + Vector3.up * 0.2f;
            Vector3 front = center + shrine.forward * 6f, normal;
            return (GameRefs.GroundAt(front, out point, out normal) ? point : GameRefs.OnGround(center)) + Vector3.up * 0.2f;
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
            if (def == null || !def.IsMiniBoss)
            {
                Log.Warn("Unknown shrine archetype " + (int)kind + " (different mod version in the lobby?)");
                return;
            }
            if (ResourceManager.Instance == null)
            {
                // Still loading: build it as soon as this client's world exists.
                pending.RemoveAll(p => p.Id == id);
                pending.Add(new PendingBuild { Id = id, Kind = kind, Position = position, Yaw = yaw });
                return;
            }
            if (ResourceManager.Instance.list.ContainsKey(id))
            {
                Log.Debug(def.Name + " shrine already exists, duplicate message ignored.");
                return;
            }

            ShrineBoss template = FindTemplate(def);
            if (template == null)
            {
                Log.Error("The shrine for " + def.Name + " could not be built (no boss shrine to copy).");
                return;
            }

            GameObject source = template.transform.root.gameObject;
            GameObject root = Object.Instantiate(source, position, Quaternion.Euler(0f, yaw, 0f) * source.transform.rotation);
            root.name = def.Name + " Shrine";
            root.transform.localScale = source.transform.localScale * ShrineScale;
            root.SetActive(true);

            var original = root.GetComponentInChildren<ShrineBoss>(true);
            if (original == null)
            {
                Object.Destroy(root);
                Log.Error("The shrine copy for " + def.Name + " has no ShrineBoss component.");
                return;
            }
            var shrine = original.gameObject.AddComponent<ArchetypeShrine>();
            shrine.Def = def;
            shrine.DestroyFx = original.destroyShrineFx;
            // The copied ShrineBoss would answer the interaction instead of the archetype shrine.
            Object.DestroyImmediate(original);
            shrine.SetId(id);
            SettleOnGround(root, position);
            ResourceManager.Instance.AddObject(id, root);

            Vfx.Tint(root, def.Tint, 0.7f, 0.5f);
            Vfx.AddGlow(root.transform, Vector3.up * 3f, def.Tint, 14f, 1.4f);
            shrine.Beacon = Vfx.Beacon(position, def.Tint, 220f, 1.6f, 0.35f);
            Log.Debug(def.Name + " shrine at " + root.transform.position);
        }

        // The prefab's pivot is not guaranteed to be at the bottom of the stone and the copy is scaled up, so the base
        // is measured and put on the terrain: no floating stones on slopes, none buried up to the top.
        private static void SettleOnGround(GameObject root, Vector3 ground)
        {
            bool any = false;
            float bottom = 0f;
            foreach (Collider collider in root.GetComponentsInChildren<Collider>())
            {
                if (collider == null || !collider.enabled || collider.isTrigger) continue;
                bottom = any ? Mathf.Min(bottom, collider.bounds.min.y) : collider.bounds.min.y;
                any = true;
            }
            if (!any)
            {
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
                {
                    if (renderer == null || renderer is ParticleSystemRenderer) continue;
                    bottom = any ? Mathf.Min(bottom, renderer.bounds.min.y) : renderer.bounds.min.y;
                    any = true;
                }
            }
            if (!any) return;
            float lift = ground.y - SinkDepth - bottom;
            if (Mathf.Abs(lift) > 0.01f && Mathf.Abs(lift) < 15f) root.transform.position += Vector3.up * lift;
        }

        // Prefers the prefab asset whose boss matches the archetype's body, then any prefab (sorted, so every client
        // copies the same statue), and only then an unused shrine in the world.
        private static ShrineBoss FindTemplate(ArchetypeDef def)
        {
            ShrineBoss matching = null, anyPrefab = null, inWorld = null;
            foreach (ShrineBoss shrine in Resources.FindObjectsOfTypeAll<ShrineBoss>())
            {
                if (shrine == null || shrine.GetComponent<ArchetypeShrine>() != null) continue;
                if (shrine.gameObject.scene.IsValid())
                {
                    if (!shrine.IsStarted() && inWorld == null) inWorld = shrine;
                    continue;
                }
                if (shrine.boss != null && string.Equals(shrine.boss.name, def.MobName, StringComparison.OrdinalIgnoreCase)
                    && (matching == null || string.CompareOrdinal(shrine.transform.root.name, matching.transform.root.name) < 0)) matching = shrine;
                if (anyPrefab == null || string.CompareOrdinal(shrine.transform.root.name, anyPrefab.transform.root.name) < 0) anyPrefab = shrine;
            }
            return matching ?? anyPrefab ?? inWorld;
        }
    }
}
