using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.UI;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MuckAscendant.Systems.Save
{
    /// <summary>
    /// The world part of a save. Every machine builds the island from the seed, and objects are known by the id the
    /// generator gave them, so harvested trees, opened chests and used shrines are stored as "generated ids that are
    /// gone". Player buildings, storage, furnaces, the ship, items on the ground and monsters are stored in full.
    /// The host restores from the file; every other player then receives the host's live world (<see cref="CaptureSync"/>),
    /// which is idempotent and does not depend on when that player finished loading.
    /// </summary>
    public static class WorldState
    {
        private struct BuildRecord
        {
            public int Item, YRotation;
        }

        private struct MobSpawn
        {
            public int Type, Guardian, BossType;
            public float Multiplier, BossMultiplier;
        }

        // ---------------------------------------------------------------- generation tracking (every machine)

        /// <summary>First id the world generator did not use, recorded when this machine finished loading. -1 before.</summary>
        public static int GenerationEnd { get; private set; } = -1;
        public static int GenerationCount { get; private set; }
        public static uint GenerationHash { get; private set; }

        private static readonly HashSet<int> generated = new HashSet<int>();
        private static readonly HashSet<int> interactive = new HashSet<int>();
        private static readonly Dictionary<int, BuildRecord> builds = new Dictionary<int, BuildRecord>();
        private static readonly Dictionary<int, MobSpawn> spawns = new Dictionary<int, MobSpawn>();

        private static readonly AccessTools.FieldRef<GameLoop, bool> nightStarted = GameRefs.Field<GameLoop, bool>("nightStarted");
        private static readonly AccessTools.FieldRef<GameLoop, bool> bossNight = GameRefs.Field<GameLoop, bool>("bossNight");
        private static readonly AccessTools.FieldRef<GameLoop, List<MobType>> bossRotation = GameRefs.Field<GameLoop, List<MobType>>("bossRotation");
        private static readonly AccessTools.FieldRef<Boat, Component[]> boatRepairs = GameRefs.Field<Boat, Component[]>("repairs");
        private static readonly AccessTools.FieldRef<Boat, bool> boatGems = GameRefs.Field<Boat, bool>("gemsDiscovered");
        private static readonly AccessTools.FieldRef<ShrineInteractable, int[]> shrineMobs = GameRefs.Field<ShrineInteractable, int[]>("mobIds");
        private static readonly AccessTools.FieldRef<FurnaceSync, bool> furnaceProcessing = GameRefs.Field<FurnaceSync, bool>("processing");
        private static readonly AccessTools.FieldRef<FurnaceSync, float> furnaceTime = GameRefs.Field<FurnaceSync, float>("currentProcessTime");
        private static readonly AccessTools.FieldRef<FurnaceSync, float> furnaceTarget = GameRefs.Field<FurnaceSync, float>("timeToProcess");
        private static readonly AccessTools.FieldRef<CauldronSync, bool> cauldronProcessing = GameRefs.Field<CauldronSync, bool>("processing");
        private static readonly AccessTools.FieldRef<CauldronSync, float> cauldronTime = GameRefs.Field<CauldronSync, float>("currentProcessTime");
        private static readonly AccessTools.FieldRef<CauldronSync, float> cauldronTarget = GameRefs.Field<CauldronSync, float>("timeToProcess");

        public static void Init()
        {
            Session.Starting += Reset;
            Session.Ended += Reset;
        }

        private static void Reset()
        {
            GenerationEnd = -1;
            GenerationCount = 0;
            GenerationHash = 0;
            generated.Clear();
            interactive.Clear();
            builds.Clear();
            spawns.Clear();
        }

        private static void RecordGeneration()
        {
            ResourceManager resources = ResourceManager.Instance;
            if (resources == null || resources.list == null || GenerationEnd >= 0) return;
            GenerationEnd = ResourceManager.globalId;
            var ids = new List<int>();
            foreach (KeyValuePair<int, GameObject> entry in resources.list)
            {
                if (entry.Key < 0 || entry.Key >= GenerationEnd || entry.Value == null) continue;
                generated.Add(entry.Key);
                ids.Add(entry.Key);
                if (entry.Value.GetComponentInChildren<Interactable>(true) != null) interactive.Add(entry.Key);
            }
            ids.Sort();
            uint hash = 2166136261u;
            foreach (int id in ids)
                unchecked { hash = (hash ^ (uint)id) * 16777619u; }
            GenerationCount = ids.Count;
            GenerationHash = unchecked(hash ^ (uint)GenerationEnd);
            Log.Debug("World generation: " + GenerationCount + " objects, ids below " + GenerationEnd + ", fingerprint " + GenerationHash + ".");
        }

        [HarmonyPatch(typeof(ClientSend), "PlayerFinishedLoading")]
        private static class FinishedLoadingPatch
        {
            private static void Prefix()
            {
                try { RecordGeneration(); }
                catch (Exception e) { Log.PatchFailed("ClientSend.PlayerFinishedLoading", e); }
            }
        }

        [HarmonyPatch(typeof(BuildManager), "BuildItem")]
        private static class BuildItemPatch
        {
            private static void Postfix(int itemID, int yRotation, GameObject __result)
            {
                try
                {
                    Hitable hitable = __result != null ? __result.GetComponent<Hitable>() : null;
                    if (hitable != null) builds[hitable.GetId()] = new BuildRecord { Item = itemID, YRotation = yRotation };
                }
                catch (Exception e) { Log.PatchFailed("BuildManager.BuildItem", e); }
            }
        }

        [HarmonyPatch(typeof(MobSpawner), "SpawnMob")]
        private static class SpawnMobPatch
        {
            // First: sees the archetype code before the elite spawner rewrites it.
            [HarmonyPriority(Priority.First)]
            private static void Prefix(int mobType, int mobId, float multiplier, float bossMultiplier, Mob.BossType bossType, int guardianType)
            {
                spawns[mobId] = new MobSpawn { Type = mobType, Guardian = guardianType, BossType = (int)bossType, Multiplier = multiplier, BossMultiplier = bossMultiplier };
            }
        }

        // ---------------------------------------------------------------- queries

        private static HashSet<int> RepairIds()
        {
            var ids = new HashSet<int>();
            Boat boat = Boat.Instance;
            Component[] parts = boat != null && boatRepairs != null ? boatRepairs(boat) : null;
            if (parts == null) return ids;
            foreach (Component part in parts)
                if (!ReferenceEquals(part, null)) ids.Add(((RepairInteract)part).GetId());
            return ids;
        }

        /// <summary>Generated objects that no longer exist (harvested, opened, used, picked up).</summary>
        private static List<int> RemovedIds()
        {
            var removed = new List<int>();
            ResourceManager resources = ResourceManager.Instance;
            if (resources == null || GenerationEnd < 0) return removed;
            HashSet<int> repairs = RepairIds();
            foreach (int id in generated)
            {
                if (repairs.Contains(id)) continue;
                GameObject go;
                bool gone = !resources.list.TryGetValue(id, out go) || go == null
                    || (interactive.Contains(id) && go.GetComponentInChildren<Interactable>(true) == null);
                if (gone) removed.Add(id);
            }
            removed.Sort();
            return removed;
        }

        private static JsonArray Ranges(List<int> sorted)
        {
            var ranges = new JsonArray();
            for (int i = 0; i < sorted.Count;)
            {
                int start = sorted[i], end = start;
                while (i + 1 < sorted.Count && sorted[i + 1] == end + 1) end = sorted[++i];
                i++;
                ranges.Add(new JsonArray().Add(start).Add(end));
            }
            return ranges;
        }

        private static IEnumerable<int> ReadRanges(JsonArray ranges, int limit)
        {
            if (ranges == null) yield break;
            foreach (JsonNode node in ranges.Items)
            {
                JsonArray range = node as JsonArray;
                if (range == null) continue;
                int start = (int)range.Number(0, -1), end = (int)range.Number(1, start);
                if (start < 0 || end < start || end - start > 1000000) continue;
                for (int id = start; id <= end && id < limit; id++) yield return id;
            }
        }

        // ---------------------------------------------------------------- capture

        public static JsonObject Fingerprint()
        {
            return new JsonObject().Set("end", GenerationEnd).Set("count", GenerationCount).Set("hash", GenerationHash);
        }

        /// <summary>Null if the saved world matches the one generated now, otherwise what differs.</summary>
        public static string CompareFingerprint(JsonObject saved)
        {
            if (saved == null) return "the save has no world fingerprint";
            if (GenerationEnd < 0) return "the world has not finished generating";
            if (saved.Int("end", -2) != GenerationEnd || saved.Int("count", -2) != GenerationCount || (uint)saved.Num("hash", -1) != GenerationHash)
                return "saved world " + saved.Int("count", 0) + "/" + saved.Int("end", 0) + ", generated now " + GenerationCount + "/" + GenerationEnd;
            return null;
        }

        /// <summary>Host: the complete world for a save file.</summary>
        public static JsonObject Capture(JsonObject previous)
        {
            JsonObject world = CaptureSync(false);
            world.Set("items", CaptureItems());
            world.Set("mobs", CaptureMobs());
            world.Set("shrines", CaptureShrines());
            world.Set("events", previous != null && previous.Obj("events") != null ? previous.Obj("events") : new JsonObject());
            if (previous != null && previous.Arr("quarantine") != null) world.Set("quarantine", previous.Arr("quarantine"));
            return world;
        }

        /// <summary>
        /// Host: the static part of the world (clock, removed objects, buildings, storage, ship). Sent to every player
        /// after they announce themselves; <paramref name="withMobHealth"/> adds the health of restored monsters.
        /// </summary>
        public static JsonObject CaptureSync(bool withMobHealth)
        {
            var world = new JsonObject();
            world.Set("clock", CaptureClock());
            world.Set("removed", Ranges(RemovedIds()));
            world.Set("damaged", CaptureDamaged());
            world.Set("builds", CaptureBuilds());
            world.Set("chests", CaptureChests());
            world.Set("boat", CaptureBoat());
            if (withMobHealth) world.Set("mobHealth", CaptureMobHealth());
            return world;
        }

        private static JsonObject CaptureClock()
        {
            var clock = new JsonObject()
                .Set("day", Session.Day)
                .Set("time", SaveKeys.Round(DayCycle.time))
                .Set("total", Math.Round(DayCycle.totalTime, 4));
            GameLoop loop = GameLoop.Instance;
            if (loop == null) return clock;
            if (nightStarted != null) clock.Set("night", nightStarted(loop));
            if (bossNight != null) clock.Set("bossNight", bossNight(loop));
            List<MobType> rotation = bossRotation != null ? bossRotation(loop) : null;
            if (rotation != null)
            {
                var names = new JsonArray();
                foreach (MobType boss in rotation) if (boss != null) names.Add("muck:" + Items.ItemRegistry.Slug(boss.name));
                clock.Set("bossRotation", names);
            }
            return clock;
        }

        private static JsonArray CaptureDamaged()
        {
            var damaged = new JsonArray();
            ResourceManager resources = ResourceManager.Instance;
            if (resources == null) return damaged;
            foreach (int id in generated)
            {
                GameObject go;
                if (!resources.list.TryGetValue(id, out go) || go == null) continue;
                Hitable hitable = go.GetComponent<Hitable>();
                if (hitable != null && hitable.hp > 0 && hitable.hp < hitable.maxHp) damaged.Add(new JsonArray().Add(id).Add(hitable.hp));
            }
            return damaged;
        }

        private static JsonArray CaptureBuilds()
        {
            var list = new JsonArray();
            ResourceManager resources = ResourceManager.Instance;
            if (resources == null || resources.builds == null) return list;
            foreach (KeyValuePair<int, GameObject> entry in resources.builds)
            {
                BuildRecord record;
                if (entry.Value == null || !builds.TryGetValue(entry.Key, out record)) continue;
                Hitable hitable = entry.Value.GetComponent<Hitable>();
                if (hitable != null && hitable.hp <= 0) continue;
                list.Add(new JsonObject()
                    .Set("id", entry.Key)
                    .Set("key", SaveKeys.ItemKey(record.Item))
                    .Set("item", record.Item)
                    .Set("pos", SaveKeys.Vector(entry.Value.transform.position))
                    .Set("rot", record.YRotation)
                    .Set("hp", hitable != null ? hitable.hp : 0));
            }
            return list;
        }

        private static JsonArray CaptureChests()
        {
            var list = new JsonArray();
            ChestManager chests = ChestManager.Instance;
            ResourceManager resources = ResourceManager.Instance;
            if (chests == null || chests.chests == null) return list;
            foreach (KeyValuePair<int, Chest> entry in chests.chests)
            {
                Chest chest = entry.Value;
                if (chest == null || chest.cells == null) continue;
                var cells = new JsonArray();
                for (int i = 0; i < chest.cells.Length; i++)
                {
                    JsonObject stack = SaveKeys.WriteStack(chest.cells[i]);
                    if (stack != null) cells.Add(stack.Set("c", i));
                }
                var record = new JsonObject()
                    .Set("id", entry.Key)
                    .Set("build", resources != null && resources.builds != null && resources.builds.ContainsKey(entry.Key))
                    .Set("cells", cells);
                float progress;
                if (Progress(chest, out progress)) record.Set("progress", SaveKeys.Round(progress));
                list.Add(record);
            }
            return list;
        }

        private static bool Progress(Chest chest, out float seconds)
        {
            seconds = 0f;
            var furnace = chest as FurnaceSync;
            if (furnace != null && furnaceProcessing != null && furnaceProcessing(furnace))
            {
                seconds = furnaceTime(furnace);
                return true;
            }
            var cauldron = chest as CauldronSync;
            if (cauldron != null && cauldronProcessing != null && cauldronProcessing(cauldron))
            {
                seconds = cauldronTime(cauldron);
                return true;
            }
            return false;
        }

        private static JsonObject CaptureBoat()
        {
            var record = new JsonObject();
            Boat boat = Boat.Instance;
            if (boat == null) return record;
            record.Set("status", (int)boat.status);
            if (boatGems != null) record.Set("gems", boatGems(boat));
            var repaired = new JsonArray();
            Component[] parts = boatRepairs != null ? boatRepairs(boat) : null;
            if (parts != null)
                foreach (Component part in parts)
                    if (!ReferenceEquals(part, null) && part == null) repaired.Add(((RepairInteract)part).GetId());
            record.Set("repaired", repaired);
            return record;
        }

        private static JsonArray CaptureItems()
        {
            var list = new JsonArray();
            ItemManager items = ItemManager.Instance;
            if (items == null || items.list == null) return list;
            foreach (GameObject go in items.list.Values)
            {
                if (go == null) continue;
                Item item = go.GetComponent<Item>();
                if (item == null) continue;
                if (item.powerup != null)
                {
                    list.Add(new JsonObject()
                        .Set("powerup", SaveKeys.PowerupKey(item.powerup.id))
                        .Set("pid", item.powerup.id)
                        .Set("pos", SaveKeys.Vector(go.transform.position)));
                    continue;
                }
                JsonObject stack = SaveKeys.WriteStack(item.item);
                if (stack != null) list.Add(stack.Set("pos", SaveKeys.Vector(go.transform.position)));
            }
            return list;
        }

        private static bool Restorable(Mob mob, out MobSpawn spawn)
        {
            spawn = default(MobSpawn);
            if (mob == null || mob.hitable == null || mob.hitable.hp <= 0 || mob.CompareTag("DontCount")) return false;
            // Bob (at sea or as Ender Bob) flies around the ship on its own schedule; a fight in progress is saved by
            // the post-game as "comes back at nightfall" instead of as a monster.
            if (mob is BobMob) return false;
            // Creatures of the Skyrealm come back on their own when somebody goes there.
            Bosses.EliteMob elite = Bosses.EliteMob.Find(mob.GetId());
            if (elite != null && elite.Def != null && elite.Def.Skyborn) return false;
            return spawns.TryGetValue(mob.GetId(), out spawn);
        }

        private static JsonArray CaptureMobs()
        {
            var list = new JsonArray();
            MobManager mobs = MobManager.Instance;
            if (mobs == null || mobs.mobs == null) return list;
            foreach (KeyValuePair<int, Mob> entry in mobs.mobs)
            {
                MobSpawn spawn;
                if (!Restorable(entry.Value, out spawn)) continue;
                Mob mob = entry.Value;
                list.Add(new JsonObject()
                    .Set("id", entry.Key)
                    .Set("key", SaveKeys.MobKey(spawn.Type))
                    .Set("type", spawn.Type)
                    .Set("pos", SaveKeys.Vector(mob.transform.position))
                    .Set("hp", mob.hitable.hp)
                    .Set("maxHp", mob.hitable.maxHp)
                    .Set("mult", SaveKeys.Round(spawn.Multiplier))
                    .Set("bossMult", SaveKeys.Round(spawn.BossMultiplier))
                    .Set("bossType", spawn.BossType)
                    .Set("guardian", spawn.Guardian));
            }
            return list;
        }

        private static JsonArray CaptureMobHealth()
        {
            var list = new JsonArray();
            MobManager mobs = MobManager.Instance;
            if (mobs == null || mobs.mobs == null) return list;
            foreach (KeyValuePair<int, Mob> entry in mobs.mobs)
            {
                MobSpawn spawn;
                if (Restorable(entry.Value, out spawn))
                    list.Add(new JsonArray().Add(entry.Key).Add(entry.Value.hitable.hp).Add(entry.Value.hitable.maxHp));
            }
            return list;
        }

        private static JsonArray CaptureShrines()
        {
            var list = new JsonArray();
            ResourceManager resources = ResourceManager.Instance;
            if (resources == null || shrineMobs == null) return list;
            foreach (int id in generated)
            {
                GameObject go;
                if (!resources.list.TryGetValue(id, out go) || go == null) continue;
                ShrineInteractable shrine = go.GetComponentInChildren<ShrineInteractable>(true);
                int[] mobIds = shrine != null && shrine.started ? shrineMobs(shrine) : null;
                if (mobIds == null) continue;
                var ids = new JsonArray();
                foreach (int mob in mobIds) ids.Add(mob);
                list.Add(new JsonObject().Set("id", id).Set("mobs", ids));
            }
            return list;
        }

        // ---------------------------------------------------------------- restore: every machine

        /// <summary>Sets the clock. On the host the game's own day logic runs for the saved day.</summary>
        public static void ApplyClock(JsonObject clock, bool host)
        {
            if (clock == null) return;
            int day = Mathf.Clamp(clock.Int("day", 0), 0, 100000);
            float time = Mathf.Repeat(clock.Float("time", 0f), 1f);
            float total = Mathf.Max(day + time, clock.Float("total", day + time));
            if (Mathf.FloorToInt(total) != day) total = day + time;
            DayCycle.time = time;
            AccessTools.PropertySetter(typeof(DayCycle), "totalTime").Invoke(null, new object[] { total });
            if (!host)
            {
                if (GameManager.instance != null && GameManager.instance.currentDay != day) GameManager.instance.UpdateDay(day);
                return;
            }
            GameLoop loop = GameLoop.Instance;
            if (loop == null) return;
            // The game's own "new day": spawn weights, monster cap, the day shown to everyone. It resets the night flags,
            // so they are applied afterwards.
            AccessTools.Method(typeof(GameLoop), "NewDay").Invoke(loop, new object[] { day });
            DayCycle.time = time;
            if (bossNight != null) bossNight(loop) = clock.Bool("bossNight", false);
            JsonArray rotation = clock.Arr("bossRotation");
            if (rotation != null && bossRotation != null && loop.bosses != null)
            {
                var restored = new List<MobType>();
                foreach (JsonNode node in rotation.Items)
                {
                    var value = node as JsonValue;
                    string key = value != null ? value.Text(null) : null;
                    MobType boss = Array.Find(loop.bosses, b => b != null && "muck:" + Items.ItemRegistry.Slug(b.name) == key);
                    if (boss != null) restored.Add(boss);
                }
                if (restored.Count > 0) bossRotation(loop) = restored;
            }
            if (nightStarted != null && clock.Bool("night", false) && time > 0.5f)
            {
                // The night (and its boss) already began before the save: it is not started a second time, but monsters
                // keep coming as they would have.
                nightStarted(loop) = true;
                loop.Invoke("CheckMobSpawns", 3f);
            }
        }

        public static void ApplyRemoved(JsonArray ranges)
        {
            ResourceManager resources = ResourceManager.Instance;
            if (resources == null || ranges == null || GenerationEnd < 0) return;
            HashSet<int> repairs = RepairIds();
            int count = 0;
            foreach (int id in ReadRanges(ranges, GenerationEnd))
            {
                if (repairs.Contains(id)) continue;
                GameObject go;
                if (!resources.list.TryGetValue(id, out go)) continue;
                resources.list.Remove(id);
                if (resources.builds != null) resources.builds.Remove(id);
                // Removed quietly: no drops, no particles, no sound.
                if (go != null) Object.Destroy(go);
                count++;
            }
            Log.Debug("Restore: " + count + " harvested or used objects removed.");
        }

        public static void ApplyDamaged(JsonArray damaged)
        {
            ResourceManager resources = ResourceManager.Instance;
            if (resources == null || damaged == null) return;
            foreach (JsonNode node in damaged.Items)
            {
                JsonArray pair = node as JsonArray;
                if (pair == null) continue;
                int id = (int)pair.Number(0, -1), hp = (int)pair.Number(1, 0);
                GameObject go;
                if (id < 0 || id >= GenerationEnd || !resources.list.TryGetValue(id, out go) || go == null) continue;
                Hitable hitable = go.GetComponent<Hitable>();
                if (hitable != null && hp > 0) hitable.hp = Mathf.Min(hp, hitable.maxHp);
            }
        }

        /// <summary>
        /// Builds the stored pieces. The host gives each piece a new id (old ids can be taken by then) and returns the
        /// mapping; a player builds with the host's ids and skips pieces it already has.
        /// </summary>
        public static Dictionary<int, int> ApplyBuilds(JsonArray list, bool host, JsonArray quarantine)
        {
            var map = new Dictionary<int, int>();
            ResourceManager resources = ResourceManager.Instance;
            if (resources == null || BuildManager.Instance == null || list == null) return map;
            foreach (JsonNode node in list.Items)
            {
                JsonObject record = node as JsonObject;
                Vector3 position;
                if (record == null || !SaveKeys.ReadVector(record.Arr("pos"), out position)) continue;
                InventoryItem template = SaveKeys.ResolveItem(record.Str("key", null), record.Int("item", -1));
                if (template == null || template.prefab == null || !template.buildable)
                {
                    if (quarantine != null) quarantine.Add(record);
                    continue;
                }
                int oldId = record.Int("id", -1);
                int id = host ? resources.GetNextId() : oldId;
                if (id < 0 || (!host && resources.list.ContainsKey(id))) continue;
                GameObject built = null;
                int rotation = record.Int("rot", 0);
                if (!Log.Guard("Rebuilding " + template.name, () => built = BuildManager.Instance.BuildItem(-1, template.id, id, position, rotation))) continue;
                map[oldId] = id;
                Hitable hitable = built != null ? built.GetComponent<Hitable>() : null;
                int hp = record.Int("hp", 0);
                if (hitable != null && hp > 0) hitable.hp = Mathf.Min(hp, Mathf.Max(hitable.maxHp, hp));
            }
            return map;
        }

        /// <summary>Fills storage, furnaces and cauldrons. <paramref name="buildIds"/> maps saved building ids to current ones.</summary>
        public static void ApplyChests(JsonArray list, Dictionary<int, int> buildIds, JsonArray quarantine)
        {
            ChestManager chests = ChestManager.Instance;
            if (chests == null || chests.chests == null || list == null) return;
            foreach (JsonNode node in list.Items)
            {
                JsonObject record = node as JsonObject;
                if (record == null) continue;
                int id = record.Int("id", -1);
                if (record.Bool("build", false) && buildIds != null && !buildIds.TryGetValue(id, out id)) continue;
                Chest chest;
                if (!chests.chests.TryGetValue(id, out chest) || chest == null) continue;
                int size = Mathf.Max(1, chest.chestSize);
                chest.cells = new InventoryItem[size];
                JsonArray cells = record.Arr("cells");
                if (cells != null)
                    foreach (JsonNode cellNode in cells.Items)
                    {
                        JsonObject cell = cellNode as JsonObject;
                        int index = cell != null ? cell.Int("c", -1) : -1;
                        if (index < 0 || index >= size) continue;
                        InventoryItem stack = SaveKeys.ReadStack(cell);
                        if (stack != null) chest.cells[index] = stack;
                        else if (quarantine != null) quarantine.Add(cell);
                    }
                if (chest.locked == null || chest.locked.Length != size) chest.locked = new bool[size];
                Log.Guard("Storage contents", chest.UpdateCraftables);
                SetProgress(chest, record.Float("progress", -1f));
            }
        }

        private static void SetProgress(Chest chest, float seconds)
        {
            if (seconds <= 0f) return;
            var furnace = chest as FurnaceSync;
            if (furnace != null && furnaceProcessing != null && furnaceProcessing(furnace))
                furnaceTime(furnace) = Mathf.Min(seconds, Mathf.Max(0f, furnaceTarget(furnace) - 0.05f));
            var cauldron = chest as CauldronSync;
            if (cauldron != null && cauldronProcessing != null && cauldronProcessing(cauldron))
                cauldronTime(cauldron) = Mathf.Min(seconds, Mathf.Max(0f, cauldronTarget(cauldron) - 0.05f));
        }

        public static void ApplyBoat(JsonObject record)
        {
            Boat boat = Boat.Instance;
            if (boat == null || record == null || !record.Has("status")) return;
            var status = (Boat.BoatStatus)Mathf.Clamp(record.Int("status", 0), 0, (int)Boat.BoatStatus.Found);
            if (status >= Boat.BoatStatus.Marked && boat.status == Boat.BoatStatus.Hidden) Log.Guard("Ship marker", boat.MarkShip);
            if (status >= Boat.BoatStatus.Found && boat.status < Boat.BoatStatus.Found) Log.Guard("Ship found", boat.FindShip);
            if (record.Bool("gems", false) && boatGems != null && !boatGems(boat))
                Log.Guard("Guardian markers", () => AccessTools.Method(typeof(Boat), "MarkGems").Invoke(boat, null));
            JsonArray repaired = record.Arr("repaired");
            ResourceManager resources = ResourceManager.Instance;
            if (repaired == null || resources == null) return;
            foreach (JsonNode node in repaired.Items)
            {
                var value = node as JsonValue;
                int id = value != null ? (int)value.Number(-1) : -1;
                GameObject go;
                if (id < 0 || !resources.list.TryGetValue(id, out go) || go == null) continue;
                RepairInteract part = go.GetComponent<RepairInteract>();
                if (part != null) Log.Guard("Ship part", () => Repair(part));
            }
        }

        // Same result as RepairInteract.AllExecute, without the effect and sound and without taking any materials.
        private static void Repair(RepairInteract part)
        {
            if (part.replace)
            {
                if (part.fixedObject != null) part.fixedObject.SetActive(true);
                part.gameObject.SetActive(false);
            }
            else
            {
                var render = part.GetComponent<MeshRenderer>();
                if (render != null)
                {
                    if (part.fixedMaterial != null) render.material = part.fixedMaterial;
                    render.shadowCastingMode = ShadowCastingMode.On;
                }
                part.gameObject.layer = LayerMask.NameToLayer("Object");
                foreach (Collider collider in part.GetComponents<Collider>())
                {
                    if (collider.isTrigger) Object.Destroy(collider);
                    else collider.enabled = true;
                }
            }
            if (part.toActive != null) foreach (GameObject go in part.toActive) if (go != null) go.SetActive(true);
            if (part.toInactive != null) foreach (GameObject go in part.toInactive) if (go != null) go.SetActive(false);
            Object.Destroy(part);
        }

        /// <summary>Player: applies the host's world, part one (clock, removed and damaged objects, buildings).</summary>
        public static void ApplySync(JsonObject world)
        {
            if (world == null) return;
            if (GenerationEnd < 0) RecordGeneration();
            Log.Guard("Restore clock", () => ApplyClock(world.Obj("clock"), false));
            Log.Guard("Restore removed objects", () => ApplyRemoved(world.Arr("removed")));
            Log.Guard("Restore damaged objects", () => ApplyDamaged(world.Arr("damaged")));
            Log.Guard("Restore buildings", () => ApplyBuilds(world.Arr("builds"), false, null));
        }

        /// <summary>Player: part two, a couple of frames later when new storage has set itself up (storage, ship, monster health).</summary>
        public static void ApplySyncContents(JsonObject world)
        {
            if (world == null) return;
            // A player keeps the host's ids, so every building id maps to itself.
            var identity = new Dictionary<int, int>();
            JsonArray buildList = world.Arr("builds");
            if (buildList != null)
                foreach (JsonNode node in buildList.Items)
                {
                    JsonObject record = node as JsonObject;
                    if (record != null) identity[record.Int("id", -1)] = record.Int("id", -1);
                }
            Log.Guard("Restore storage", () => ApplyChests(world.Arr("chests"), identity, null));
            Log.Guard("Restore ship", () => ApplyBoat(world.Obj("boat")));
            JsonArray health = world.Arr("mobHealth");
            if (health != null) QueueMobHealth(health);
        }

        // ---------------------------------------------------------------- restore: host only, once players are in

        /// <summary>Host: items, powerup orbs and monsters, sent with the game's own packets. Returns old to new mob ids.</summary>
        public static Dictionary<int, int> SpawnLiving(JsonObject world, List<JsonArray> health)
        {
            var map = new Dictionary<int, int>();
            if (world == null) return map;
            JsonArray items = world.Arr("items");
            ItemManager itemManager = ItemManager.Instance;
            if (items != null && itemManager != null)
                foreach (JsonNode node in items.Items)
                {
                    JsonObject record = node as JsonObject;
                    Vector3 position;
                    if (record == null || !SaveKeys.ReadVector(record.Arr("pos"), out position)) continue;
                    position += Vector3.up * 0.3f;
                    if (record.Has("powerup") || record.Has("pid"))
                    {
                        int powerup = SaveKeys.ResolvePowerup(record.Str("powerup", null), record.Int("pid", -1));
                        if (powerup >= 0) PerkChoiceUI.DropPowerup(powerup, position);
                        continue;
                    }
                    InventoryItem stack = SaveKeys.ReadStack(record);
                    if (stack == null) continue;
                    int objectId = itemManager.GetNextId();
                    int itemId = stack.id, amount = stack.amount;
                    Object.Destroy(stack);
                    if (Log.Guard("Restore item", () => itemManager.DropItemAtPosition(itemId, amount, position, objectId)))
                        ServerSend.DropItemAtPosition(itemId, amount, objectId, position);
                }

            JsonArray mobs = world.Arr("mobs");
            if (mobs == null || MobManager.Instance == null || MobSpawner.Instance == null) return map;
            var restoredHealth = new JsonArray();
            foreach (JsonNode node in mobs.Items)
            {
                JsonObject record = node as JsonObject;
                Vector3 position;
                if (record == null || !SaveKeys.ReadVector(record.Arr("pos"), out position)) continue;
                int type = SaveKeys.ResolveMob(record.Str("key", null), record.Int("type", -1));
                if (type < 0) continue;
                int id = MobManager.Instance.GetNextId();
                int guardian = record.Int("guardian", -1);
                var bossType = (Mob.BossType)Mathf.Clamp(record.Int("bossType", 0), 0, 2);
                float multiplier = Mathf.Clamp(record.Float("mult", 1f), 0.01f, 100f);
                float bossMultiplier = Mathf.Clamp(record.Float("bossMult", 1f), 0.01f, 1000f);
                if (!Log.Guard("Restore monster", () => MobSpawner.Instance.ServerSpawnNewMob(id, type, position, multiplier, bossMultiplier, bossType, guardian))) continue;
                map[record.Int("id", -1)] = id;
                restoredHealth.Add(new JsonArray().Add(id).Add(record.Int("hp", 0)).Add(record.Int("maxHp", 0)));
            }
            health.Add(restoredHealth);

            JsonArray shrines = world.Arr("shrines");
            ResourceManager resources = ResourceManager.Instance;
            if (shrines != null && resources != null)
                foreach (JsonNode node in shrines.Items)
                {
                    JsonObject record = node as JsonObject;
                    GameObject go;
                    if (record == null || !resources.list.TryGetValue(record.Int("id", -1), out go) || go == null) continue;
                    ShrineInteractable shrine = go.GetComponentInChildren<ShrineInteractable>(true);
                    JsonArray oldIds = record.Arr("mobs");
                    if (shrine == null || shrine.started || oldIds == null) continue;
                    var ids = new int[oldIds.Count];
                    for (int i = 0; i < ids.Length; i++)
                    {
                        int mapped;
                        ids[i] = map.TryGetValue((int)oldIds.Number(i, -1), out mapped) ? mapped : -1;
                    }
                    int shrineId = record.Int("id", -1);
                    if (Log.Guard("Restore battle shrine", () => shrine.StartShrine(ids))) ServerSend.ShrineStart(ids, shrineId);
                }
            return map;
        }

        // ---------------------------------------------------------------- monster health

        private sealed class PendingHealth
        {
            public float Due;
            public JsonArray List;
        }

        private static readonly List<PendingHealth> pendingHealth = new List<PendingHealth>();

        /// <summary>
        /// Health is applied a moment later: a monster sets its health in Start(), one frame after it was created, and
        /// would otherwise overwrite the restored value.
        /// </summary>
        public static void QueueMobHealth(JsonArray list)
        {
            if (list != null && list.Count > 0) pendingHealth.Add(new PendingHealth { Due = Time.unscaledTime + 0.6f, List = list });
        }

        public static void TickMobHealth()
        {
            for (int i = pendingHealth.Count - 1; i >= 0; i--)
            {
                if (Time.unscaledTime < pendingHealth[i].Due) continue;
                JsonArray list = pendingHealth[i].List;
                pendingHealth.RemoveAt(i);
                ApplyMobHealth(list);
            }
        }

        public static void ClearPending() { pendingHealth.Clear(); }

        private static void ApplyMobHealth(JsonArray list)
        {
            MobManager mobs = MobManager.Instance;
            if (mobs == null || mobs.mobs == null) return;
            foreach (JsonNode node in list.Items)
            {
                JsonArray entry = node as JsonArray;
                Mob mob;
                if (entry == null || !mobs.mobs.TryGetValue((int)entry.Number(0, -1), out mob) || mob == null || mob.hitable == null) continue;
                int hp = (int)entry.Number(1, 0), maxHp = (int)entry.Number(2, 0);
                if (maxHp > 0) mob.hitable.maxHp = maxHp;
                if (hp > 0) mob.hitable.hp = Mathf.Min(hp, mob.hitable.maxHp);
            }
        }
    }
}
