using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MuckAscendant.Core
{
    /// <summary>
    /// Makes sure every player has the same mobs and the same drops under the same ids. The host regularly sends a digest
    /// (count and hash of the ids). A player whose world keeps disagreeing asks for the full list, adds what is missing
    /// and removes what the host no longer has. In a healthy match only the small digest is ever sent.
    /// </summary>
    public sealed class EntitySync : MonoBehaviour
    {
        private const float DigestSeconds = 4f;
        private const float PingSeconds = 1f;
        private const float RequestPause = 12f;
        private const int MismatchLimit = 3;            // digests in a row: a spawn that is still on its way is no error
        private const int EntriesPerPacket = 200;
        private const int MaxEntities = 20000;

        private struct SpawnInfo
        {
            public float Multiplier, BossMultiplier;
            public int GuardianType;
        }

        private struct MobRecord
        {
            public int Id, Type, Guardian, Hp, MaxHp;
            public Vector3 Position;
            public float Multiplier, BossMultiplier;
        }

        private struct ItemRecord
        {
            public int Id, Content, Amount;             // Amount 0 = a powerup
            public Vector3 Position;
        }

        // Host: how each mob was announced, so the same announcement can be repeated for one player.
        private static readonly Dictionary<int, SpawnInfo> spawns = new Dictionary<int, SpawnInfo>();
        private static readonly List<MobRecord> mobsIn = new List<MobRecord>();
        private static readonly List<ItemRecord> itemsIn = new List<ItemRecord>();
        private static readonly LinkedList<float> latencies = new LinkedList<float>();
        private static int mismatches, listId, pingToken;
        private static float nextDigest, nextPing, nextRequest;

        // ---------------------------------------------------------------- read by the F8 panel

        public static int HostMobs { get; private set; }
        public static int HostItems { get; private set; }
        public static bool Matches { get; private set; }
        public static float LastDigest { get; private set; }
        public static int Repairs { get; private set; }
        public static int Added { get; private set; }
        public static int Removed { get; private set; }

        public static int LocalMobs { get { return MobManager.Instance != null && MobManager.Instance.mobs != null ? MobManager.Instance.mobs.Count : 0; } }
        public static int LocalItems { get { return ItemManager.Instance != null && ItemManager.Instance.list != null ? ItemManager.Instance.list.Count : 0; } }

        /// <summary>Round trip of a mod message to the host and back, in milliseconds; 0 on the host, -1 = no answer yet.</summary>
        public static float Latency
        {
            get
            {
                if (Session.IsHost) return 0f;
                if (latencies.Count == 0) return -1f;
                float sum = 0f;
                foreach (float value in latencies) sum += value;
                return sum / latencies.Count;
            }
        }

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            ModNet.OnClient(NetOp.SyncDigest, ReceiveDigest);
            ModNet.OnHost(NetOp.SyncRequest, (sender, packet) => SendAll(sender));
            ModNet.OnClient(NetOp.SyncEntities, ReceiveEntities);
            ModNet.OnHost(NetOp.SyncPing, (sender, packet) =>
            {
                int token = NetRead.Int(packet, 0, int.MaxValue, "token");
                float sent = NetRead.Float(packet, 0f, float.MaxValue, "time");
                ModNet.SendTo(sender, NetOp.SyncPong, p =>
                {
                    p.Write(token);
                    p.Write(sent);
                });
            });
            ModNet.OnClient(NetOp.SyncPong, (sender, packet) =>
            {
                NetRead.Int(packet, 0, int.MaxValue, "token");
                float sent = NetRead.Float(packet, 0f, float.MaxValue, "time");
                latencies.AddFirst(Mathf.Clamp((Time.realtimeSinceStartup - sent) * 1000f, 0f, 60000f));
                if (latencies.Count > 5) latencies.RemoveLast();
            });
        }

        private static void ResetState()
        {
            spawns.Clear();
            mobsIn.Clear();
            itemsIn.Clear();
            latencies.Clear();
            mismatches = Repairs = Added = Removed = HostMobs = HostItems = 0;
            nextDigest = nextPing = nextRequest = LastDigest = 0f;
            Matches = true;
        }

        private void Update()
        {
            if (!Session.InGame) return;
            float now = Time.unscaledTime;
            if (Session.IsHost)
            {
                if (now < nextDigest) return;
                nextDigest = now + DigestSeconds;
                Prune();
                int mobs = LocalMobs, items = LocalItems, mobHash = Hash(MobManager.Instance.mobs.Keys), itemHash = Hash(ItemManager.Instance.list.Keys);
                ModNet.Broadcast(NetOp.SyncDigest, p =>
                {
                    p.Write(mobs);
                    p.Write(mobHash);
                    p.Write(items);
                    p.Write(itemHash);
                });
                return;
            }
            if (now < nextPing) return;
            nextPing = now + PingSeconds;
            pingToken = pingToken == int.MaxValue ? 0 : pingToken + 1;
            ModNet.Request(NetOp.SyncPing, p =>
            {
                p.Write(pingToken);
                p.Write(Time.realtimeSinceStartup);
            });
        }

        // Order-independent, because dictionaries of two machines are filled in a different order.
        private static int Hash(IEnumerable<int> ids)
        {
            unchecked
            {
                uint sum = 0, mix = 0;
                foreach (int id in ids)
                {
                    uint value = (uint)id * 2654435761u + 0x9E3779B9u;
                    value ^= value >> 15;
                    sum += value * 2246822519u;
                    mix ^= value;
                }
                return (int)(sum ^ (mix << 1));
            }
        }

        private static readonly List<int> gone = new List<int>();

        // Objects destroyed by the game without telling its own dictionaries, and spawn notes of dead mobs.
        private static void Prune()
        {
            gone.Clear();
            foreach (KeyValuePair<int, Mob> entry in MobManager.Instance.mobs) if (entry.Value == null) gone.Add(entry.Key);
            foreach (int id in gone) MobManager.Instance.mobs.Remove(id);
            gone.Clear();
            foreach (KeyValuePair<int, GameObject> entry in ItemManager.Instance.list) if (entry.Value == null) gone.Add(entry.Key);
            foreach (int id in gone) ItemManager.Instance.list.Remove(id);
            gone.Clear();
            foreach (int id in spawns.Keys) if (!MobManager.Instance.mobs.ContainsKey(id)) gone.Add(id);
            foreach (int id in gone) spawns.Remove(id);
        }

        private static void ReceiveDigest(int sender, Packet packet)
        {
            int mobs = NetRead.Int(packet, 0, MaxEntities, "mobs"), mobHash = NetRead.Int(packet, int.MinValue, int.MaxValue, "mob hash");
            int items = NetRead.Int(packet, 0, MaxEntities, "drops"), itemHash = NetRead.Int(packet, int.MinValue, int.MaxValue, "drop hash");
            HostMobs = mobs;
            HostItems = items;
            LastDigest = Time.unscaledTime;
            if (Session.IsHost || !Session.InGame || MobManager.Instance == null || ItemManager.Instance == null) return;
            Prune();
            Matches = mobs == LocalMobs && items == LocalItems
                && mobHash == Hash(MobManager.Instance.mobs.Keys) && itemHash == Hash(ItemManager.Instance.list.Keys);
            mismatches = Matches ? 0 : mismatches + 1;
            if (mismatches >= MismatchLimit) RequestRepair();
        }

        /// <summary>Asks the host for the full list. Returns a line for the panel.</summary>
        public static string RequestRepair()
        {
            if (!Session.InGame) return "No match is running.";
            if (Session.IsHost) return "You are the host: your world is the reference.";
            if (Time.unscaledTime < nextRequest) return "A repair was requested a moment ago.";
            nextRequest = Time.unscaledTime + RequestPause;
            mismatches = 0;
            Log.Info("World check: host has " + HostMobs + " mobs and " + HostItems + " drops, this game " + LocalMobs + " and " + LocalItems + ". Requesting the list.");
            ModNet.Request(NetOp.SyncRequest, p => p.Write(LocalMobs));
            return "Full list requested from the host.";
        }

        // ---------------------------------------------------------------- host: the list

        private static void SendAll(int client)
        {
            if (MobManager.Instance == null || ItemManager.Instance == null || LocalClient.instance == null || client == LocalClient.instance.myId) return;
            Prune();
            var mobs = new List<MobRecord>();
            foreach (KeyValuePair<int, Mob> entry in MobManager.Instance.mobs)
            {
                Mob mob = entry.Value;
                SpawnInfo info;
                bool known = spawns.TryGetValue(entry.Key, out info);
                Hitable hitable = mob.hitable;
                mobs.Add(new MobRecord
                {
                    Id = entry.Key, Type = known && mob.mobType != null ? mob.mobType.id : -1, Position = mob.transform.position,
                    Multiplier = info.Multiplier, BossMultiplier = info.BossMultiplier, Guardian = info.GuardianType,
                    Hp = hitable != null ? hitable.hp : 1, MaxHp = hitable != null ? hitable.maxHp : 1
                });
            }
            var items = new List<ItemRecord>();
            foreach (KeyValuePair<int, GameObject> entry in ItemManager.Instance.list)
            {
                Item item = entry.Value.GetComponent<Item>();
                if (item == null || item.item == null && item.powerup == null) continue;
                items.Add(new ItemRecord
                {
                    Id = entry.Key, Content = item.powerup != null ? item.powerup.id : item.item.id,
                    Amount = item.powerup != null ? 0 : Mathf.Max(1, item.item.amount), Position = entry.Value.transform.position
                });
            }
            int list = listId = listId == int.MaxValue ? 1 : listId + 1;
            int pieces = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(mobs.Count, items.Count) / (float)EntriesPerPacket));
            for (int piece = 0; piece < pieces; piece++)
            {
                int index = piece, from = piece * EntriesPerPacket;
                int mobCount = Mathf.Clamp(mobs.Count - from, 0, EntriesPerPacket), itemCount = Mathf.Clamp(items.Count - from, 0, EntriesPerPacket);
                ModNet.SendTo(client, NetOp.SyncEntities, p =>
                {
                    p.Write(list);
                    p.Write(index);
                    p.Write(pieces);
                    p.Write(mobCount);
                    for (int i = from; i < from + mobCount; i++)
                    {
                        MobRecord mob = mobs[i];
                        p.Write(mob.Id);
                        p.Write(mob.Type);
                        p.Write(mob.Position);
                        p.Write(mob.Multiplier);
                        p.Write(mob.BossMultiplier);
                        p.Write(mob.Guardian);
                        p.Write(mob.Hp);
                        p.Write(mob.MaxHp);
                    }
                    p.Write(itemCount);
                    for (int i = from; i < from + itemCount; i++)
                    {
                        ItemRecord item = items[i];
                        p.Write(item.Id);
                        p.Write(item.Content);
                        p.Write(item.Amount);
                        p.Write(item.Position);
                    }
                });
            }
        }

        // ---------------------------------------------------------------- player: the repair

        private static int receivingList, nextPiece;

        private static void ReceiveEntities(int sender, Packet packet)
        {
            int list = NetRead.Int(packet, 1, int.MaxValue, "list"), index = NetRead.Int(packet, 0, 1000, "piece"), pieces = NetRead.Int(packet, 1, 1000, "pieces");
            if (index == 0)
            {
                receivingList = list;
                nextPiece = 0;
                mobsIn.Clear();
                itemsIn.Clear();
            }
            if (list != receivingList || index != nextPiece) throw new NetFormatException("piece " + index + " of list " + list + " is out of order");
            nextPiece++;
            int mobCount = NetRead.Int(packet, 0, EntriesPerPacket, "mob count");
            for (int i = 0; i < mobCount; i++)
                mobsIn.Add(new MobRecord
                {
                    Id = NetRead.Int(packet, 0, int.MaxValue, "mob"), Type = NetRead.Int(packet, -1, 10000, "mob type"), Position = NetRead.Position(packet, "mob position"),
                    Multiplier = NetRead.Float(packet, 0f, 1e9f, "multiplier"), BossMultiplier = NetRead.Float(packet, 0f, 1e9f, "boss multiplier"),
                    Guardian = NetRead.Int(packet, -1, int.MaxValue, "variant"), Hp = NetRead.Int(packet, int.MinValue, int.MaxValue, "health"), MaxHp = NetRead.Int(packet, int.MinValue, int.MaxValue, "max health")
                });
            int itemCount = NetRead.Int(packet, 0, EntriesPerPacket, "drop count");
            for (int i = 0; i < itemCount; i++)
                itemsIn.Add(new ItemRecord
                {
                    Id = NetRead.Int(packet, 0, int.MaxValue, "drop"), Content = NetRead.Int(packet, 0, 65535, "content"),
                    Amount = NetRead.Int(packet, 0, 1000000, "amount"), Position = NetRead.Position(packet, "drop position")
                });
            if (nextPiece < pieces) return;
            receivingList = 0;
            Log.Guard("World repair", Repair);
        }

        private static void Repair()
        {
            if (Session.IsHost || !Session.InGame || MobManager.Instance == null || ItemManager.Instance == null || MobSpawner.Instance == null) return;
            int added = 0, removed = 0;
            var keep = new HashSet<int>();
            foreach (MobRecord record in mobsIn)
            {
                keep.Add(record.Id);
                Mob mob;
                if (!MobManager.Instance.mobs.TryGetValue(record.Id, out mob) || mob == null)
                {
                    if (record.Type < 0) continue;
                    MobRecord missing = record;
                    if (!Log.Guard("Missing mob " + record.Id, () => MobSpawner.Instance.SpawnMob(missing.Position, missing.Type, missing.Id, missing.Multiplier, missing.BossMultiplier, Mob.BossType.None, missing.Guardian))) continue;
                    added++;
                    if (!MobManager.Instance.mobs.TryGetValue(record.Id, out mob) || mob == null) continue;
                    // Start() fills in full health at the end of this frame, so the real value is set after it.
                    mob.gameObject.AddComponent<LateHealth>().Set(record.Hp, record.MaxHp);
                    continue;
                }
                mob.SetPosition(record.Position);
                if (mob.hitable == null || record.Hp <= 0) continue;
                mob.hitable.maxHp = Mathf.Max(1, record.MaxHp);
                mob.hitable.hp = record.Hp;
            }
            gone.Clear();
            foreach (int id in MobManager.Instance.mobs.Keys) if (!keep.Contains(id)) gone.Add(id);
            foreach (int id in gone)
            {
                Mob ghost = MobManager.Instance.mobs[id];
                MobManager.Instance.RemoveMob(id);
                if (ghost != null) Destroy(ghost.gameObject);
                removed++;
            }

            keep.Clear();
            foreach (ItemRecord record in itemsIn)
            {
                keep.Add(record.Id);
                if (ItemManager.Instance.list.ContainsKey(record.Id)) continue;
                ItemRecord missing = record;
                bool known = record.Amount == 0 ? ItemManager.Instance.allPowerups.ContainsKey(record.Content) : ItemManager.Instance.allItems.ContainsKey(record.Content);
                if (!known) continue;
                if (Log.Guard("Missing drop " + record.Id, () =>
                {
                    if (missing.Amount == 0) ItemManager.Instance.DropPowerupAtPosition(missing.Content, missing.Position, missing.Id);
                    else ItemManager.Instance.DropItemAtPosition(missing.Content, missing.Amount, missing.Position, missing.Id);
                })) added++;
            }
            gone.Clear();
            foreach (int id in ItemManager.Instance.list.Keys) if (!keep.Contains(id)) gone.Add(id);
            foreach (int id in gone)
            {
                GameObject ghost = ItemManager.Instance.list[id];
                ItemManager.Instance.list.Remove(id);
                if (ghost != null) Destroy(ghost);
                removed++;
            }
            mobsIn.Clear();
            itemsIn.Clear();
            Repairs++;
            Added += added;
            Removed += removed;
            Log.Info("World repaired from the host's list: " + added + " added, " + removed + " removed.");
        }

        /// <summary>Applies the host's health after the mob's own Start().</summary>
        private sealed class LateHealth : MonoBehaviour
        {
            private int hp, maxHp, frames;

            public void Set(int current, int maximum)
            {
                hp = current;
                maxHp = maximum;
            }

            private void LateUpdate()
            {
                if (++frames < 2) return;
                var mob = GetComponent<HitableMob>();
                if (mob != null && hp > 0)
                {
                    mob.maxHp = Mathf.Max(1, maxHp);
                    mob.hp = hp;
                }
                Destroy(this);
            }
        }

        // ServerSend.MobSpawn is the exact announcement the other players get, whoever spawned the mob.
        [HarmonyPatch(typeof(ServerSend), "MobSpawn")]
        private static class MobSpawnPatch
        {
            private static void Prefix(int mobId, float multiplier, float bossMultiplier, int guardianType)
            {
                spawns[mobId] = new SpawnInfo { Multiplier = multiplier, BossMultiplier = bossMultiplier, GuardianType = guardianType };
            }
        }
    }
}
