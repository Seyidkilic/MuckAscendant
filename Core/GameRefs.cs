using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MuckAscendant.Core
{
    /// <summary>Layer ids, typed accessors for private game members and small world queries shared by all systems.</summary>
    public static class GameRefs
    {
        public static readonly int GroundMask = 1 << 9;      // Ground
        public static readonly int ObjectLayer = 10;         // Object (trees, rocks, builds)
        public static readonly int EnemyLayer = 13;          // Enemy
        public static readonly int EnemyMask = 1 << 13;
        public static readonly int SolidMask = (1 << 9) | (1 << 10);

        /// <summary>Read position of a game packet, so a guard can peek at a value and leave the packet as it was.</summary>
        public static readonly AccessTools.FieldRef<Packet, int> PacketReadPos = Field<Packet, int>("readPos");

        private const float FallbackWaterLevel = 9.3f;
        private const float TerrainCeiling = 400f;
        private static readonly Collider[] overlapBuffer = new Collider[256];

        /// <summary>Returns null (and logs) instead of throwing when a field disappears in a game update.</summary>
        public static AccessTools.FieldRef<T, F> Field<T, F>(string name)
        {
            try { return AccessTools.FieldRefAccess<T, F>(name); }
            catch (Exception e)
            {
                Log.Error("Field " + typeof(T).Name + "." + name + " not found: " + e.Message);
                return null;
            }
        }

        public static float WaterLevel
        {
            get
            {
                World world = World.Instance;
                return world != null && world.water != null ? world.water.position.y : FallbackWaterLevel;
            }
        }

        /// <summary>Projects a point onto the terrain. Returns false above the void outside the map.</summary>
        public static bool GroundAt(Vector3 position, out Vector3 point, out Vector3 normal)
        {
            RaycastHit hit;
            float ceiling = WorldGen.Skyrealm.Contains(position) ? WorldGen.Skyrealm.Ceiling : TerrainCeiling;
            if (Physics.Raycast(new Vector3(position.x, ceiling, position.z), Vector3.down, out hit, TerrainCeiling * 2f, GroundMask, QueryTriggerInteraction.Ignore))
            {
                point = hit.point;
                normal = hit.normal;
                return true;
            }
            point = position;
            normal = Vector3.up;
            return false;
        }

        public static Vector3 OnGround(Vector3 position)
        {
            Vector3 point, normal;
            return GroundAt(position, out point, out normal) ? point : position;
        }

        /// <summary>Random dry, reasonably flat point in a ring around <paramref name="center"/>.</summary>
        public static bool TryFindSpawnPoint(Vector3 center, float minDistance, float maxDistance, out Vector3 point)
        {
            for (int i = 0; i < 24; i++)
            {
                float angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                float distance = UnityEngine.Random.Range(minDistance, maxDistance);
                Vector3 candidate = center + new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
                Vector3 normal;
                if (GroundAt(candidate, out point, out normal) && point.y > WaterLevel + 0.5f && normal.y > 0.75f) return true;
            }
            point = center;
            return false;
        }

        /// <summary>Collects each living mob whose body is within <paramref name="radius"/> exactly once.</summary>
        public static void CollectMobs(Vector3 center, float radius, List<HitableMob> result)
        {
            result.Clear();
            int count = Physics.OverlapSphereNonAlloc(center, radius, overlapBuffer, EnemyMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider collider = overlapBuffer[i];
                overlapBuffer[i] = null;
                if (collider == null) continue;
                var mob = collider.transform.root.GetComponent<HitableMob>();
                if (mob != null && mob.hp > 0 && !result.Contains(mob)) result.Add(mob);
            }
        }

        public static Vector3 BodyCenter(Component mob)
        {
            var collider = mob.GetComponentInChildren<Collider>();
            return collider != null && collider.enabled ? collider.bounds.center : mob.transform.position + Vector3.up * 1.5f;
        }

        public static PlayerManager RandomLivingPlayer()
        {
            int alive = LivingPlayers();
            if (alive == 0 || GameManager.players == null) return null;
            int pick = UnityEngine.Random.Range(0, alive);
            foreach (PlayerManager player in GameManager.players.Values)
            {
                if (player == null || player.dead) continue;
                if (pick-- == 0) return player;
            }
            return null;
        }

        public static PlayerManager ClosestLivingPlayer(Vector3 position, out float distance)
        {
            PlayerManager best = null;
            float bestSqr = float.MaxValue;
            distance = float.MaxValue;
            if (GameManager.players == null) return null;
            foreach (PlayerManager player in GameManager.players.Values)
            {
                if (player == null || player.dead) continue;
                float sqr = (player.transform.position - position).sqrMagnitude;
                if (sqr >= bestSqr) continue;
                bestSqr = sqr;
                best = player;
            }
            distance = best != null ? Mathf.Sqrt(bestSqr) : float.MaxValue;
            return best;
        }

        // GameManager.GetPlayersAlive() prints to the log on every call, so count here instead.
        public static int LivingPlayers()
        {
            int alive = 0;
            if (GameManager.players == null) return 0;
            foreach (PlayerManager player in GameManager.players.Values)
                if (player != null && !player.dead) alive++;
            return alive;
        }
    }
}
