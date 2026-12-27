using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace MuckAscendant.WorldGen
{
    /// <summary>
    /// Astral Crystals do not exist in the generated world: from the configured day on they fall from the sky each
    /// morning. The host picks the spots; every client plays the meteor and builds the same minable node.
    /// </summary>
    public static class AstralOre
    {
        private const int FirstId = 2000000;
        private const int MinimumPickaxeTier = 4;       // Adamantite Pickaxe, Starbreaker Pickaxe, Omni-Tool
        public const float FallSeconds = 2.2f;

        private const int MaxId = FirstId + 1000000;

        private static int nextId = FirstId;
        private static Mesh nodeMesh;
        private static Material nodeMaterial;
        // Host: where each node of this match landed, so a player who announces itself can be brought up to date.
        private static readonly Dictionary<int, Vector3> landed = new Dictionary<int, Vector3>();

        public static void Init()
        {
            Session.Starting += () =>
            {
                nextId = FirstId;
                landed.Clear();
            };
            Session.Ended += landed.Clear;
            ModNet.OnClient(NetOp.OreSpawn, (sender, packet) =>
            {
                int id = NetRead.Int(packet, FirstId, MaxId, "node");
                int hp = NetRead.Int(packet, 1, 100000000, "health");
                Vector3 position = NetRead.Position(packet, "position");
                float delay = NetRead.Float(packet, -10f, 600f, "delay");
                // A negative delay is a node that is already standing: built at once, without the falling star.
                if (delay < 0f) Log.Guard("Astral Crystal", () => Build(id, hp, position));
                else AstralShower.Begin(id, hp, position, delay);
            });
            ModNet.PeerReady += Resync;
            SaveHooks.PlayerRestored += client => Resync(client, ModNet.PeerProtocol(client));
            SaveHooks.Register("astralOre", CaptureSave, RestoreSave);
        }

        private static JsonObject CaptureSave()
        {
            var nodes = new JsonArray();
            ResourceManager resources = ResourceManager.Instance;
            if (resources != null)
                foreach (KeyValuePair<int, Vector3> node in landed)
                {
                    GameObject standing;
                    if (!resources.list.TryGetValue(node.Key, out standing) || standing == null) continue;
                    Hitable hitable = standing.GetComponent<Hitable>();
                    if (hitable == null || hitable.hp <= 0) continue;
                    nodes.Add(new JsonObject().Set("id", node.Key).Set("hp", hitable.hp).Set("maxHp", hitable.maxHp).Set("pos", SaveKeys.Vector(node.Value)));
                }
            return new JsonObject().Set("nextId", nextId).Set("nodes", nodes);
        }

        private static void RestoreSave(JsonObject data)
        {
            nextId = Mathf.Clamp(data.Int("nextId", FirstId), FirstId, MaxId);
            JsonArray nodes = data.Arr("nodes");
            if (nodes == null || ResourceManager.Instance == null) return;
            foreach (JsonNode item in nodes.Items)
            {
                JsonObject node = item as JsonObject;
                Vector3 position;
                if (node == null || !SaveKeys.ReadVector(node.Arr("pos"), out position)) continue;
                int id = node.Int("id", -1), hp = node.Int("hp", 0), maxHp = node.Int("maxHp", hp);
                if (id < FirstId || id >= MaxId || hp <= 0) continue;
                Build(id, hp, position);
                GameObject built;
                if (!ResourceManager.Instance.list.TryGetValue(id, out built) || built == null) continue;
                Hitable hitable = built.GetComponent<Hitable>();
                if (hitable != null) hitable.maxHp = Mathf.Max(hp, maxHp);
                landed[id] = position;
                if (id >= nextId) nextId = id + 1;
            }
        }

        /// <summary>Host only.</summary>
        public static void SpawnNode(Vector3 position, float delay)
        {
            if (nextId >= MaxId) return;
            int id = nextId++;
            landed[id] = position;
            Send(-1, id, ModConfig.AstralNodeHp.Value, position, delay);
        }

        // -1 = everyone. Building is idempotent on every client, so resending standing nodes can only fill a gap.
        private static void Send(int client, int id, int hp, Vector3 position, float delay)
        {
            Action<Packet> write = p =>
            {
                p.Write(id);
                p.Write(hp);
                p.Write(position);
                p.Write(delay);
            };
            if (client < 0) ModNet.Broadcast(NetOp.OreSpawn, write);
            else ModNet.SendTo(client, NetOp.OreSpawn, write);
        }

        private static void Resync(int client, int protocol)
        {
            if (LocalClient.instance == null || client == LocalClient.instance.myId || ResourceManager.Instance == null) return;
            foreach (KeyValuePair<int, Vector3> node in landed)
            {
                GameObject standing;
                if (!ResourceManager.Instance.list.TryGetValue(node.Key, out standing) || standing == null) continue;
                Hitable hitable = standing.GetComponent<Hitable>();
                if (hitable != null && hitable.hp > 0) Send(client, node.Key, hitable.hp, node.Value, -1f);
            }
        }

        public static int CountNodes()
        {
            int count = 0;
            if (ResourceManager.Instance == null) return 0;
            // Counted from the world and not from the id counter, which only the host advances.
            foreach (KeyValuePair<int, GameObject> entry in ResourceManager.Instance.list) if (entry.Key >= FirstId && entry.Key < MaxId && entry.Value != null) count++;
            return count;
        }

        public static void Build(int id, int hp, Vector3 position)
        {
            ResourceManager resources = ResourceManager.Instance;
            if (resources == null || resources.list == null || resources.list.ContainsKey(id) || AstralContent.AstralCrystal == null) return;
            HitableRock template = FindTemplate();
            if (template == null) return;

            GameObject node = Object.Instantiate(template.gameObject, position, Quaternion.Euler(0f, id * 77f % 360f, 0f));
            node.name = "Astral Crystal Node";
            node.SetActive(true);
            var rock = node.GetComponent<HitableRock>();
            if (rock == null)
            {
                Object.Destroy(node);
                return;
            }
            rock.entityName = "Astral Crystal";
            rock.SetId(id);
            rock.hp = rock.maxHp = hp;
            rock.compatibleItem = InventoryItem.ItemType.Pickaxe;
            rock.minTier = MinimumPickaxeTier;
            rock.dropItem = AstralContent.AstralCrystal;
            rock.dropTable = CreateLoot();

            if (nodeMesh == null)
            {
                MeshBuilder model = AstralModels.Crystal(AstralModels.Astral, AstralModels.AstralLight, AstralModels.AstralDeep);
                nodeMesh = model.ToMesh("AstralNode");
                nodeMaterial = model.ToMaterial("AstralNode", Shader.Find("Standard"), 0.6f);
            }
            Vector3 scale = Vector3.one * 2.6f;
            node.transform.localScale = scale;
            rock.SetDefaultScale(scale);
            var filter = node.GetComponentInChildren<MeshFilter>();
            var meshRenderer = node.GetComponentInChildren<MeshRenderer>();
            if (filter != null) filter.sharedMesh = nodeMesh;
            if (meshRenderer != null) meshRenderer.sharedMaterial = nodeMaterial;
            var body = node.GetComponent<SphereCollider>();
            if (body != null)
            {
                body.center = new Vector3(0f, 0.2f, 0f);
                body.radius = 0.75f;
            }
            node.transform.position = position + Vector3.up * 1.2f;
            resources.AddObject(id, node);

            // Beam and light are children, so they vanish with the mined crystal.
            GameObject beacon = Vfx.Beacon(position, AstralModels.Astral, 130f, 0.8f, 0.22f);
            beacon.transform.SetParent(node.transform, true);
        }

        private static LootDrop CreateLoot()
        {
            float yield = ModConfig.AstralYieldMultiplier.Value;
            var loot = ScriptableObject.CreateInstance<LootDrop>();
            loot.loot = new[]
            {
                new LootDrop.LootItems { item = AstralContent.AstralCrystal, amountMin = Mathf.Max(1, Mathf.RoundToInt(4f * yield)), amountMax = Mathf.Max(1, Mathf.RoundToInt(8f * yield)), dropChance = 1f },
                new LootDrop.LootItems { item = AstralContent.VoidiumShard, amountMin = 1, amountMax = 2, dropChance = 0.5f },
            };
            return loot;
        }

        // Any ore works as a template; Obamium is preferred because of its size.
        private static HitableRock FindTemplate()
        {
            HitableRock fallback = null;
            foreach (HitableRock rock in Resources.FindObjectsOfTypeAll<HitableRock>())
            {
                if (rock == null || rock.gameObject.scene.IsValid() || rock.GetComponent<MeshFilter>() == null) continue;
                if (rock.dropItem != null && string.Equals(rock.dropItem.name, "Obamium Ore", StringComparison.Ordinal)) return rock;
                if (rock.compatibleItem == InventoryItem.ItemType.Pickaxe) fallback = rock;
            }
            if (fallback == null) Log.Error("No ore prefab found, Astral Crystals cannot be created.");
            return fallback;
        }

        // Ordinary enemies rarely carry Voidium once the crystals have started to fall.
        [HarmonyPatch(typeof(LootExtra), "DropMobLoot")]
        private static class VoidiumDropPatch
        {
            private static void Postfix(Transform dropTransform)
            {
                try
                {
                    if (dropTransform == null || AstralContent.VoidiumShard == null) return;
                    if (Session.Day < ModConfig.AstralStartDay.Value || Random.value >= ModConfig.VoidiumDropChance.Value) return;
                    var mob = dropTransform.GetComponent<Mob>();
                    if (mob == null || mob.mobType == null || mob.mobType.behaviour == MobType.MobBehaviour.Neutral) return;
                    // Archetypes and Voidlings have their own Voidium lines; this would double them.
                    if (dropTransform.GetComponent<Bosses.EliteMob>() != null) return;
                    Bosses.EliteLoot.Drop(AstralContent.VoidiumShard, 1, dropTransform.position);
                }
                catch (Exception e) { Log.PatchFailed("LootExtra.DropMobLoot (Voidium)", e); }
            }
        }
    }

    /// <summary>Daily schedule (host) and the meteor animation (everyone).</summary>
    public sealed class AstralShower : MonoBehaviour
    {
        private sealed class Meteor
        {
            public int Id, Hp;
            public Vector3 Target, From;
            public float Start;
            public float NextTrail;
        }

        private static readonly List<Meteor> falling = new List<Meteor>();
        private int lastDay;

        private void Awake()
        {
            Session.Starting += () =>
            {
                falling.Clear();
                lastDay = 0;
            };
            Session.Ended += falling.Clear;
            SaveHooks.Register("astralShower", () => new JsonObject().Set("lastDay", lastDay), data => lastDay = Mathf.Max(0, data.Int("lastDay", 0)));
        }

        public static void Begin(int id, int hp, Vector3 target, float delay)
        {
            Vector2 slant = Random.insideUnitCircle.normalized * 60f;
            falling.Add(new Meteor { Id = id, Hp = hp, Target = target, From = target + new Vector3(slant.x, 160f, slant.y), Start = Time.time + delay });
        }

        private void Update()
        {
            if (falling.Count > 0) Animate();
            if (!Session.IsHost || !Session.InGame || SaveSession.Restoring || GameManager.gameSettings.gameMode != GameSettings.GameMode.Survival) return;
            int day = Session.Day;
            if (day <= lastDay) return;
            lastDay = day;
            if (day >= ModConfig.AstralStartDay.Value) Shower();
        }

        public static void Shower()
        {
            float expected = ModConfig.AstralNodesPerDay.Value * ModConfig.AstralRarity.Value;
            int count = Mathf.FloorToInt(expected) + (Random.value < expected - Mathf.Floor(expected) ? 1 : 0);
            count = Mathf.Min(count, ModConfig.AstralMaxNodes.Value - AstralOre.CountNodes());
            int landed = 0;
            for (int i = 0; i < count; i++)
            {
                // Every other crystal comes down within reach of a player, the rest anywhere on the island.
                PlayerManager player = Skyrealm.RandomIslander();
                Vector3 center = i % 2 == 0 && player != null ? player.transform.position : Vector3.zero;
                Vector3 spot;
                if (!GameRefs.TryFindSpawnPoint(center, i % 2 == 0 ? 60f : 0f, i % 2 == 0 ? 260f : 1200f, out spot)) continue;
                if (Physics.CheckSphere(spot + Vector3.up * 2f, 2f, 1 << GameRefs.ObjectLayer, QueryTriggerInteraction.Ignore)) continue;
                AstralOre.SpawnNode(spot, 1.5f + landed * 1.2f);
                landed++;
            }
            if (landed == 0) return;
            ServerSend.SendChatMessage(-1, "", "<color=#7fefff>" + landed + (landed == 1 ? " star has" : " stars have") + " fallen. Follow the beams of light!");
            Banners.Everyone("Starfall", "Astral Crystals have landed on the island", AstralModels.Astral);
        }

        private static void Animate()
        {
            for (int i = falling.Count - 1; i >= 0; i--)
            {
                Meteor meteor = falling[i];
                float t = (Time.time - meteor.Start) / AstralOre.FallSeconds;
                if (t < 0f) continue;
                if (t < 1f)
                {
                    if (Time.time < meteor.NextTrail) continue;
                    meteor.NextTrail = Time.time + 0.025f;
                    Vector3 position = Vector3.Lerp(meteor.From, meteor.Target, t * t);
                    Vfx.Spark(position, Random.insideUnitSphere * 2f, AstralModels.Astral, 5f, 1.1f);
                    Vfx.Spark(position, Random.insideUnitSphere, Color.white, 3f, 0.4f);
                    continue;
                }
                falling.RemoveAt(i);
                Log.Guard("Astral Crystal", () => AstralOre.Build(meteor.Id, meteor.Hp, meteor.Target));
                Vfx.Explosion(meteor.Target, AstralModels.Astral, 7f);
                Sfx.Play(Sfx.Rock, meteor.Target, 1f, 0.8f, 160f);
                Vfx.Shake(meteor.Target, 70f, 0.5f);
            }
        }
    }
}
