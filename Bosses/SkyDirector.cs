using System.Collections;
using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Systems.Save;
using MuckAscendant.WorldGen;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>
    /// Host: the life of the Skyrealm. Roaming creatures around the players, sentinels and traps inside the towers, and a
    /// free OP-Up chest on top of every tower that comes back after a few days.
    /// </summary>
    public sealed class SkyDirector : MonoBehaviour
    {
        private const int RefreshDays = 3, CrystalsPerGarden = 4;
        private const float WaveInterval = 6f, TowerSight = 70f, TrapReach = 16f;

        private static readonly int[] lootedDay = new int[Skyrealm.Towers];      // 0 = chest is up there, otherwise the day it was opened
        private static readonly bool[] guarded = new bool[Skyrealm.Towers];
        private static readonly float[] nextTrap = new float[Skyrealm.Towers * 2];
        private static readonly List<PlayerManager> visitors = new List<PlayerManager>();
        private static float nextWave, nextLook;
        private static int crystalDay;

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            OpChests.Opened += id =>
            {
                int tower = id - OpChests.TowerIds;
                if (tower >= 0 && tower < Skyrealm.Towers) lootedDay[tower] = Mathf.Max(1, Session.Day + 1);
            };
        }

        private static void ResetState()
        {
            for (int i = 0; i < Skyrealm.Towers; i++)
            {
                lootedDay[i] = 0;
                guarded[i] = false;
            }
            for (int i = 0; i < nextTrap.Length; i++) nextTrap[i] = 0f;
            nextWave = nextLook = 0f;
            crystalDay = -100;
        }

        public static JsonArray Capture()
        {
            var days = new JsonArray();
            foreach (int day in lootedDay) days.Add(new JsonObject().Set("day", day));
            return days;
        }

        public static void Restore(JsonArray days)
        {
            if (days == null) return;
            int index = 0;
            foreach (JsonNode node in days.Items)
            {
                JsonObject entry = node as JsonObject;
                if (entry != null && index < Skyrealm.Towers) lootedDay[index++] = Mathf.Max(0, entry.Int("day", 0));
            }
        }

        private void Update()
        {
            if (!Session.IsHost || !Session.InGame || SaveSession.Restoring || !Skyrealm.Navigable || Time.time < nextLook) return;
            nextLook = Time.time + 0.25f;
            visitors.Clear();
            foreach (PlayerManager player in GameManager.players.Values)
                if (player != null && !player.dead && Skyrealm.Contains(player.transform.position)) visitors.Add(player);
            for (int i = 0; i < Skyrealm.Towers; i++) KeepTower(i);
            if (visitors.Count == 0) return;
            KeepGardens();
            if (Time.time < nextWave) return;
            nextWave = Time.time + WaveInterval;
            SpawnRoamers();
        }

        private static bool SomeoneNear(Vector3 position, float reach, float height)
        {
            foreach (PlayerManager player in visitors)
            {
                Vector3 offset = player.transform.position - position;
                if (Mathf.Abs(offset.y) > height) continue;
                offset.y = 0f;
                if (offset.sqrMagnitude < reach * reach) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- towers

        private static void KeepTower(int index)
        {
            GameObject tower = Skyrealm.Tower(index);
            if (tower == null) return;
            if (lootedDay[index] > 0 && Session.Day + 1 - lootedDay[index] >= RefreshDays)
            {
                lootedDay[index] = 0;
                guarded[index] = false;
            }
            int id = OpChests.TowerIds + index;
            if (lootedDay[index] == 0 && !OpChests.Exists(id))
                OpChests.PlaceAt(id, ModelLibrary.Marker(tower, "chest", tower.transform.position + Vector3.up * 34f), tower.transform.eulerAngles.y, 0f);
            if (visitors.Count == 0) return;

            if (!guarded[index] && lootedDay[index] == 0 && SomeoneNear(tower.transform.position, TowerSight, 60f))
            {
                guarded[index] = true;
                ArchetypeDef sentinel = Archetypes.Get(ArchetypeKind.TowerSentinel);
                foreach (string post in new[] { "guard_1", "guard_2", "guard_top" })
                {
                    Transform marker = ModelLibrary.Find(tower, post);
                    if (marker != null) EliteSpawner.Spawn(sentinel, marker.position, Mob.BossType.None, true);
                }
            }
            for (int floor = 0; floor < 2; floor++)
            {
                int trap = index * 2 + floor;
                if (Time.time < nextTrap[trap]) continue;
                Transform marker = ModelLibrary.Find(tower, "trap_" + (floor + 1));
                if (marker == null || !SomeoneNear(marker.position, TrapReach, 7f)) continue;
                nextTrap[trap] = Time.time + 4.5f - floor;
                float damage = 9f + 3f * floor;
                foreach (PlayerManager player in visitors)
                {
                    Vector3 offset = player.transform.position - marker.position;
                    if (Mathf.Abs(offset.y) < 7f && new Vector2(offset.x, offset.z).magnitude < TrapReach)
                        Hazards.Blast(HazardKind.SkyStrike, player.transform.position, 3.2f, 1.25f, damage);
                }
                Vector2 random = Random.insideUnitCircle * 8f;
                Hazards.Blast(HazardKind.SkyStrike, marker.position + new Vector3(random.x, 1f, random.y), 3.6f, 1.25f, damage);
            }
        }

        // ---------------------------------------------------------------- islands

        // Astral Crystals are the reason to ride the wind to the two outer islands.
        private static void KeepGardens()
        {
            if (Session.Day - crystalDay < RefreshDays) return;
            crystalDay = Session.Day;
            if (AstralOre.CountNodes() > 60) return;
            foreach (Vector3 garden in Skyrealm.Gardens)
                for (int i = 0; i < CrystalsPerGarden; i++)
                {
                    Vector3 spot;
                    if (!GameRefs.TryFindSpawnPoint(garden, 6f, 28f, out spot) || Physics.CheckSphere(spot + Vector3.up * 3f, 2.5f, 1 << GameRefs.ObjectLayer, QueryTriggerInteraction.Ignore)) continue;
                    AstralOre.SpawnNode(spot, -1f);
                }
        }

        private static void SpawnRoamers()
        {
            int alive = 0;
            foreach (EliteMob elite in EliteMob.Living)
                if (elite != null && elite.Def != null && (elite.Def.Kind == ArchetypeKind.SkySeraph || elite.Def.Kind == ArchetypeKind.CrystalStalker)) alive++;
            int limit = Mathf.Min(16, 3 + visitors.Count * 2 + Session.Day / 4);
            if (WardenFight.Active) limit /= 2;
            if (alive >= limit) return;
            PlayerManager target = visitors[Random.Range(0, visitors.Count)];
            Vector3 spot;
            if (!GameRefs.TryFindSpawnPoint(target.transform.position, 24f, 55f, out spot)) return;
            // Arrivals get a moment of peace.
            if (Skyrealm.Portal != null && (spot - Skyrealm.Portal.transform.position).sqrMagnitude < 25f * 25f) return;
            bool garden = Mathf.Abs(spot.z - Skyrealm.Center.z) > 140f;
            ArchetypeKind kind = Random.value < (garden ? 0.75f : 0.45f) ? ArchetypeKind.CrystalStalker : ArchetypeKind.SkySeraph;
            EliteSpawner.Spawn(Archetypes.Get(kind), spot, Mob.BossType.None);
        }
    }

    /// <summary>Shared behaviour of the sky creatures: only attack what is on the same level and in reach.</summary>
    public abstract class SkyBrain : ArchetypeBrain
    {
        protected abstract float Reach { get; }
        protected override float AbilityPace { get { return 1f; } }

        protected override void Update()
        {
            float distance;
            PlayerManager target = GameRefs.ClosestLivingPlayer(transform.position, out distance);
            if (target == null || distance > Reach || Mathf.Abs(target.transform.position.y - transform.position.y) > 9f || GetComponent<Systems.StunEffect>() != null) return;
            base.Update();
        }

        protected override int Choose(float distance) { return distance < 9f ? 0 : 1; }
    }

    /// <summary>Feather bolts from a distance, a gust against anyone who comes close.</summary>
    public sealed class SeraphBrain : SkyBrain
    {
        protected override float Reach { get { return 38f; } }
        protected override float Cooldown { get { return 4.8f; } }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            Gesture(target, 0);
            yield return Pause(0.45f);
            if (ability == 0) Hazards.Wave(HazardKind.SkyWave, transform.position, 11f, 0.6f, 13f, Damage(8f));
            else
                for (int i = 0; i < 2; i++)
                {
                    Fan(HazardKind.SkyBolt, target, 1 + i * 2, 12f, 27f, 2.2f, Damage(8f));
                    yield return Pause(0.5f);
                }
        }
    }

    /// <summary>A heavy blow in front of it, and a shot down the hall.</summary>
    public sealed class SentinelBrain : SkyBrain
    {
        protected override float Reach { get { return 24f; } }
        protected override float Cooldown { get { return 5.2f; } }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            Gesture(target, 0);
            if (ability == 0) Hazards.Blast(HazardKind.SkyStrike, transform.position + Towards(target) * 3.5f, 5.5f, 0.95f, Damage(16f));
            else Fan(HazardKind.SkyBolt, target, 3, 16f, 22f, 2.4f, Damage(11f));
            yield return Pause(1f);
        }
    }

    /// <summary>Jumps behind its prey in a flash of crystal and leaves splinters where it stood.</summary>
    public sealed class StalkerBrain : SkyBrain
    {
        protected override float Reach { get { return 34f; } }
        protected override float Cooldown { get { return 6f; } }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            if (ability == 1)
            {
                Hazards.Pool(HazardKind.SkyStorm, transform.position, 3f, 3f, Damage(4f));
                Blink(target.transform.position, 3f, 6f);
                yield return Pause(0.5f);
            }
            Hazards.Blast(HazardKind.SkyStrike, transform.position, 4f, 0.8f, Damage(10f));
            yield return Pause(0.8f);
        }
    }
}
