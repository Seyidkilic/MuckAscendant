using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Bosses;
using MuckAscendant.Core;
using MuckAscendant.Systems;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace MuckAscendant.WorldGen
{
    /// <summary>
    /// The floating islands. They lie far outside the main island, high above the sea, in the same scene, so the game's
    /// own position, mob and item packets work there unchanged. Every machine builds the same place from fixed numbers;
    /// nothing about the landscape has to be sent.
    /// </summary>
    public sealed class Skyrealm : MonoBehaviour
    {
        public static readonly Vector3 Center = new Vector3(2800f, 700f, 0f);
        public const float Ceiling = 1000f;
        public const int Towers = 3;

        private const float SatelliteX = 190f, SatelliteZ = 200f, FallDepth = 75f;
        private const int Seed = 50217;

        // Everything with a foundation stands in the level middle of its island.
        private static readonly Vector3 portalSpot = new Vector3(0f, 0f, -35f), altarSpot = new Vector3(0f, 0f, -10f), mainTowerSpot = new Vector3(0f, 0f, 28f);

        private static Skyrealm instance;
        private static readonly GameObject[] towers = new GameObject[Towers];
        private static readonly List<Transform> clouds = new List<Transform>();
        private static readonly List<WindStream> streams = new List<WindStream>();
        private static readonly List<NavMeshDataInstance> navigation = new List<NavMeshDataInstance>();
        private static readonly List<Vector3> gardens = new List<Vector3>();
        private static GameObject root;
        private static bool building;

        /// <summary>True once the islands can be stood on.</summary>
        public static bool Ready { get; private set; }

        /// <summary>True once monsters can walk there.</summary>
        public static bool Navigable { get; private set; }

        public static GameObject Portal { get; private set; }
        public static Vector3 Altar { get { return Center + altarSpot; } }
        public static Vector3 Arrival { get { return ModelLibrary.Marker(Portal, "arrival", Center + portalSpot + new Vector3(0f, 1.5f, 11f)) + Vector3.up * 1.5f; } }
        /// <summary>Middle of the two islands without a tower.</summary>
        public static IList<Vector3> Gardens { get { return gardens; } }

        private sealed class WindStream
        {
            public Vector3 From, To;
            public float NextFx;

            public Vector3 At(float t)
            {
                Vector3 middle = (From + To) * 0.5f + Vector3.up * 14f;
                return Vector3.Lerp(Vector3.Lerp(From, middle, t), Vector3.Lerp(middle, To, t), t);
            }
        }

        public static bool Contains(Vector3 position) { return position.x > 2000f; }

        public static bool LocalPlayerInside
        {
            get { return Session.InGame && Contains(PlayerMovement.Instance.transform.position); }
        }

        public static GameObject Tower(int index) { return index >= 0 && index < Towers ? towers[index] : null; }

        public static void Init()
        {
            Session.Starting += Clear;
            Session.Ended += Clear;
        }

        private void Awake() { instance = this; }

        private static void Clear()
        {
            if (instance != null) instance.StopAllCoroutines();
            foreach (NavMeshDataInstance data in navigation) if (data.valid) data.Remove();
            navigation.Clear();
            clouds.Clear();
            streams.Clear();
            gardens.Clear();
            if (root != null) Destroy(root);
            root = null;
            Portal = null;
            for (int i = 0; i < Towers; i++) towers[i] = null;
            Ready = Navigable = building = false;
        }

        // ---------------------------------------------------------------- building

        private void Update()
        {
            if (!Session.InGame) return;
            if (!building)
            {
                building = true;
                StartCoroutine(Build());
            }
            if (!Ready) return;
            DriftClouds();
            ShowStreams();
            CatchFall();
        }

        private static GameObject Place(string model, Vector3 local, float yaw, int layer, float scale = 1f)
        {
            GameObject go = ModelLibrary.Spawn(model, Center + local, Quaternion.Euler(0f, yaw, 0f), layer, root.transform);
            if (go != null && scale != 1f) go.transform.localScale = Vector3.one * scale;
            return go;
        }

        private IEnumerator Build()
        {
            root = new GameObject("Skyrealm");
            int ground = 9, solid = GameRefs.ObjectLayer;
            if (Place("sky_island_main", Vector3.zero, 0f, ground) == null)
            {
                Log.Error("The Skyrealm models are missing; the Skyrealm is not available.");
                yield break;
            }
            yield return null;
            var satellites = new[] { new Vector3(SatelliteX, 0f, 0f), new Vector3(-SatelliteX, 0f, 0f), new Vector3(0f, -6f, SatelliteZ), new Vector3(0f, 6f, -SatelliteZ) };
            for (int i = 0; i < satellites.Length; i++) Place("sky_island_small", satellites[i], i * 90f, ground);
            gardens.Add(Center + satellites[2]);
            gardens.Add(Center + satellites[3]);
            yield return null;

            Portal = Place("sky_portal", portalSpot, 0f, solid);
            ModelLibrary.Play(Portal != null ? Portal.GetComponentInChildren<Animation>() : null, "Active", 1f, 0f);
            GameObject altar = Place("sky_altar", altarSpot, 0f, solid);
            if (altar != null)
            {
                altar.AddComponent<WardenAltar>();
                Vfx.AddGlow(altar.transform, Vector3.up * 6f, new Color(0.6f, 0.9f, 1f), 26f, 1.4f);
            }
            // The gate faces +Z in the model: it is turned towards the altar and, on the satellites, towards the bridge.
            towers[0] = Place("sky_tower", mainTowerSpot, 180f, solid);
            yield return null;
            towers[1] = Place("sky_tower", satellites[0], -90f, solid);
            towers[2] = Place("sky_tower", satellites[1], 90f, solid);
            yield return null;
            Physics.SyncTransforms();
            Bridge(Vector3.right);
            Bridge(Vector3.left);
            Stream(satellites[2], -8f);
            Stream(satellites[3], 8f);
            Physics.SyncTransforms();
            Decorate(satellites);
            Ready = true;
            yield return null;
            yield return BuildNavigation();
        }

        private static bool Ground(Vector3 local, out Vector3 point, out Vector3 normal)
        {
            return GameRefs.GroundAt(Center + local, out point, out normal);
        }

        // From the rim of the main island to the rim of the satellite, found with rays because the rims are uneven.
        private static void Bridge(Vector3 direction)
        {
            float from, to;
            if (!Gap(direction, 0f, SatelliteX, out from, out to)) return;
            from -= 4f;
            to += 4f;
            int count = Mathf.Max(1, Mathf.CeilToInt((to - from) / 12f));
            float length = (to - from) / count;
            for (int i = 0; i < count; i++)
            {
                // A little above the rims, so the surfaces do not flicker where they overlap.
                GameObject part = Place("sky_bridge", direction * (from + length * (i + 0.5f)) + Vector3.up * 0.06f, 90f, 9);
                if (part != null) part.transform.localScale = new Vector3(1f, 1f, length / 12f);
            }
        }

        private static bool Gap(Vector3 direction, float side, float limit, out float from, out float to)
        {
            Vector3 across = new Vector3(direction.z, 0f, direction.x) * side, point, normal;
            from = 80f;
            while (from < limit && Ground(direction * from + across, out point, out normal)) from += 0.5f;
            to = from + 1f;
            while (to < limit && !Ground(direction * to + across, out point, out normal)) to += 0.5f;
            return to < limit;
        }

        private static void Stream(Vector3 satellite, float side)
        {
            Vector3 direction = new Vector3(0f, 0f, Mathf.Sign(satellite.z));
            for (int lane = -1; lane <= 1; lane += 2)
            {
                float from, to;
                Vector3 across = new Vector3(direction.z, 0f, direction.x) * (side * lane), near, far, normal;
                if (!Gap(direction, side * lane, SatelliteZ, out from, out to)) continue;
                if (!Ground(direction * (from - 6f) + across, out near, out normal) || !Ground(direction * (to + 7f) + across, out far, out normal)) continue;
                Vector3 up = Vector3.up * 1.8f;
                streams.Add(lane < 0 ? new WindStream { From = near + up, To = far + up } : new WindStream { From = far + up, To = near + up });
            }
        }

        private static void Decorate(Vector3[] satellites)
        {
            // A fixed seed: trees and crystals are solid, so they must stand in the same place for everyone.
            var random = new System.Random(Seed);
            Func<float, float, float> range = (min, max) => min + (float)random.NextDouble() * (max - min);
            var taken = new List<Vector3>();
            Action<string, Vector3, float, float, int, float, float> scatter = (model, middle, inner, outer, count, minScale, maxScale) =>
            {
                for (int i = 0, tries = 0; i < count && tries < count * 12; tries++)
                {
                    float angle = range(0f, 360f), distance = range(inner, outer), yaw = range(0f, 360f), scale = range(minScale, maxScale);
                    Vector3 local = middle + Quaternion.Euler(0f, angle, 0f) * Vector3.forward * distance, point, normal;
                    if (Reserved(local, middle) || !Ground(local, out point, out normal) || normal.y < 0.85f || point.y < Center.y - 20f) continue;
                    bool free = true;
                    foreach (Vector3 other in taken) free &= (other - point).sqrMagnitude > 7f * 7f;
                    if (!free) continue;
                    taken.Add(point);
                    GameObject go = Place(model, point - Center, yaw, GameRefs.ObjectLayer, scale);
                    if (go != null && model == "sky_crystal" && i % 3 == 0) Vfx.AddGlow(go.transform, Vector3.up * 3f, new Color(0.45f, 0.85f, 1f), 18f, 1.1f);
                    i++;
                }
            };
            scatter("sky_tree", Vector3.zero, 48f, 98f, 42, 0.9f, 1.7f);
            scatter("sky_crystal", Vector3.zero, 40f, 100f, 18, 0.7f, 1.5f);
            for (int i = 0; i < satellites.Length; i++)
            {
                bool garden = i >= 2;
                scatter("sky_tree", satellites[i], garden ? 8f : 25f, 34f, garden ? 6 : 5, 0.8f, 1.3f);
                scatter("sky_crystal", satellites[i], garden ? 6f : 24f, 33f, garden ? 9 : 3, 0.6f, 1.3f);
            }
            for (int i = 0; i < 22; i++)
            {
                Vector3 local = Quaternion.Euler(0f, i * 360f / 22f + range(-6f, 6f), 0f) * Vector3.forward * range(120f, 330f);
                local.y = i % 4 == 0 ? range(55f, 95f) : range(-75f, -28f);
                GameObject cloud = Place("sky_cloud", local, range(0f, 360f), 0, range(1.2f, 3.4f));
                if (cloud == null) continue;
                foreach (Renderer renderer in cloud.GetComponentsInChildren<Renderer>()) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                clouds.Add(cloud.transform);
            }
        }

        // Bridges, wind currents and the way between them stay clear.
        private static bool Reserved(Vector3 local, Vector3 middle)
        {
            Vector3 offset = local - middle;
            bool satellite = middle.sqrMagnitude > 1f;
            if (Mathf.Abs(local.z) < 9f && (!satellite || Mathf.Abs(middle.x) > 1f)) return true;
            if (Mathf.Abs(local.x) < 15f && (!satellite || Mathf.Abs(middle.z) > 1f && Mathf.Abs(offset.z) > 12f)) return true;
            return false;
        }

        // Monsters use the same agents as on the main island, so they need walkable surfaces for each agent type.
        private IEnumerator BuildNavigation()
        {
            var types = new List<int>();
            foreach (ArchetypeDef def in Archetypes.All)
            {
                if (!def.Skyborn || def.Mob == null || def.Mob.mobPrefab == null) continue;
                NavMeshAgent agent = def.Mob.mobPrefab.GetComponent<NavMeshAgent>();
                if (agent != null && !types.Contains(agent.agentTypeID)) types.Add(agent.agentTypeID);
            }
            var sources = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(root.transform, GameRefs.SolidMask, NavMeshCollectGeometry.PhysicsColliders, 0, new List<NavMeshBuildMarkup>(), sources);
            var bounds = new Bounds(Center + Vector3.up * 10f, new Vector3(520f, 130f, 560f));
            foreach (int type in types)
            {
                NavMeshBuildSettings settings = NavMesh.GetSettingsByID(type);
                if (settings.agentTypeID != type) continue;
                // Coarser than usual: the islands are large, and every gate and ramp is at least five metres wide.
                settings.overrideVoxelSize = true;
                settings.voxelSize = Mathf.Max(0.25f, settings.agentRadius / 3f);
                var data = new NavMeshData(type);
                navigation.Add(NavMesh.AddNavMeshData(data));
                AsyncOperation work = NavMeshBuilder.UpdateNavMeshDataAsync(data, settings, sources, bounds);
                while (work != null && !work.isDone) yield return null;
            }
            Navigable = types.Count > 0;
            Log.Info("Skyrealm ready: " + sources.Count + " surfaces, " + types.Count + " kind(s) of walker.");
        }

        // ---------------------------------------------------------------- every frame

        private static void DriftClouds()
        {
            if (!LocalPlayerInside) return;
            foreach (Transform cloud in clouds)
                if (cloud != null) cloud.RotateAround(Center, Vector3.up, 0.35f * Time.deltaTime);
        }

        private static void ShowStreams()
        {
            foreach (WindStream stream in streams)
            {
                if (Time.time < stream.NextFx || !Vfx.Near(stream.At(0.5f), 130f)) continue;
                stream.NextFx = Time.time + 0.05f;
                float t = Random.value;
                Vector3 point = stream.At(t), ahead = stream.At(Mathf.Min(1f, t + 0.05f)) - point;
                Vfx.Spark(point + Random.insideUnitSphere * 2.4f, ahead.normalized * 26f, new Color(0.75f, 0.95f, 1f), 0.55f, 0.8f);
                Vfx.Spark(stream.From + Random.insideUnitSphere * 2f, Vector3.up * 5f, new Color(0.45f, 0.85f, 1f), 0.5f, 0.7f);
            }
        }

        private void FixedUpdate()
        {
            if (settleSteps > 0) Settle();
            if (!Ready || !Session.LocalPlayerAlive || !LocalPlayerInside) return;
            Rigidbody body = PlayerMovement.Instance.GetRb();
            if (body == null) return;
            foreach (WindStream stream in streams)
            {
                float t = Closest(stream, body.position);
                if (t > 0.97f || (stream.At(t) - body.position).sqrMagnitude > 3.4f * 3.4f) continue;
                Vector3 ahead = stream.At(Mathf.Min(1f, t + 0.09f)) - body.position;
                PlayerMovement.Instance.grounded = false;
                body.velocity = ahead.normalized * 27f;
                PlayerMovement.Instance.PushPlayer();
                return;
            }
        }

        private static float Closest(WindStream stream, Vector3 position)
        {
            float best = 0f, bestSqr = float.MaxValue;
            for (int i = 0; i <= 40; i++)
            {
                float sqr = (stream.At(i / 40f) - position).sqrMagnitude;
                if (sqr >= bestSqr) continue;
                bestSqr = sqr;
                best = i / 40f;
            }
            return best;
        }

        // Falling off costs health but never kills, and never the inventory.
        private static void CatchFall()
        {
            if (!Session.LocalPlayerAlive || !LocalPlayerInside || PlayerMovement.Instance.transform.position.y > Center.y - FallDepth) return;
            MovePlayer(Arrival);
            PlayerStatus status = PlayerStatus.Instance;
            status.hp = Mathf.Max(1f, status.hp - status.maxHp * 0.15f);
            ClientSend.PlayerHp((int)status.hp, status.maxHp);
            Sfx.PlayFlat(Sfx.Whoosh, 0.9f, 0.6f);
            UI.FloatingText.Show(Combat.InFrontOfPlayer(), "THE WIND CARRIES YOU BACK", new Color(0.6f, 0.9f, 1f), 1.1f);
        }

        /// <summary>Moves the local player. Others follow through the game's own position packets.</summary>
        public static void MovePlayer(Vector3 position)
        {
            PlayerMovement movement = PlayerMovement.Instance;
            if (movement == null) return;
            Rigidbody body = movement.GetRb();
            if (body != null)
            {
                // The game makes a player who stands still kinematic. Moving a kinematic body counts as motion, and the
                // physics engine would keep that as speed (a launch into the sky) once the body is dynamic again.
                body.isKinematic = false;
                body.velocity = Vector3.zero;
                body.position = position;
            }
            movement.transform.position = position;
            settleSteps = 3;
        }

        private static int settleSteps;

        // The first physics steps after a teleport start from rest, whatever the engine made of the jump.
        private static void Settle()
        {
            settleSteps--;
            Rigidbody body = PlayerMovement.Instance != null ? PlayerMovement.Instance.GetRb() : null;
            if (body != null && !body.isKinematic) body.velocity = Vector3.zero;
        }

        // ---------------------------------------------------------------- the two places do not disturb each other

        /// <summary>A random living player on the main island, or null.</summary>
        public static PlayerManager RandomIslander()
        {
            var list = new List<PlayerManager>();
            if (GameManager.players != null)
                foreach (PlayerManager player in GameManager.players.Values)
                    if (player != null && !player.dead && !Contains(player.transform.position)) list.Add(player);
            return list.Count > 0 ? list[Random.Range(0, list.Count)] : null;
        }

        // A monster never walks towards somebody in the other place, and sky creatures keep to their surroundings.
        [HarmonyPatch(typeof(MobServerEnemy), "FindNextPosition")]
        private static class LeashPatch
        {
            private static bool Prefix(MobServerEnemy __instance, ref Vector3 __result)
            {
                try
                {
                    Mob mob = __instance.GetComponent<Mob>();
                    if (mob == null || GameManager.players == null) return true;
                    Vector3 position = mob.transform.position;
                    bool sky = Contains(position);
                    EliteMob elite = EliteMob.Find(mob.GetId());
                    bool sentinel = elite != null && elite.Def.Kind == ArchetypeKind.TowerSentinel;
                    float reach = !sky ? float.MaxValue : sentinel ? 34f : elite != null && elite.Def.Kind == ArchetypeKind.SkyWarden ? 160f : 75f;
                    bool someone = false;
                    foreach (PlayerManager player in GameManager.players.Values)
                    {
                        if (player == null || player.dead || Contains(player.transform.position) != sky) continue;
                        Vector3 offset = player.transform.position - position;
                        if (sentinel && Mathf.Abs(offset.y) > 9f) continue;
                        if (offset.magnitude <= reach) someone = true;
                    }
                    if (someone) return true;
                    // The original schedules its own next call; without it the monster would stop for good.
                    __instance.Invoke("SyncFindNextPosition", 1.5f);
                    mob.target = null;
                    __result = Vector3.zero;
                    return false;
                }
                catch (Exception e)
                {
                    Log.PatchFailed("MobServerEnemy.FindNextPosition", e);
                    return true;
                }
            }
        }

        // The night's monsters and bosses belong to the main island.
        [HarmonyPatch(typeof(GameLoop), "FindRandomAlivePlayer")]
        private static class NightTargetPatch
        {
            private static void Postfix(ref int __result)
            {
                PlayerManager target;
                if (__result < 0 || GameManager.players == null || !GameManager.players.TryGetValue(__result, out target) || target == null
                    || !Contains(target.transform.position)) return;
                PlayerManager islander = RandomIslander();
                __result = islander != null ? islander.id : -1;
            }
        }

        // With nobody on the island a night boss appears near its middle; the game itself would fail on the missing player.
        [HarmonyPatch(typeof(GameLoop), "FindPositionAroundPlayer")]
        private static class NightPositionPatch
        {
            private static bool Prefix(int selectedPlayerId, ref Vector3 __result)
            {
                if (selectedPlayerId >= 0) return true;
                Vector3 spot;
                __result = GameRefs.TryFindSpawnPoint(Vector3.zero, 0f, 350f, out spot) ? spot : Vector3.zero;
                return false;
            }
        }

        [HarmonyPatch(typeof(MobManager), "GetActiveEnemies")]
        private static class EnemyCountPatch
        {
            private static void Postfix(ref int __result)
            {
                foreach (EliteMob elite in EliteMob.Living)
                    if (elite != null && elite.Def != null && elite.Def.Skyborn) __result--;
                __result = Mathf.Max(0, __result);
            }
        }

        // Another player's figure glides to its new position; from one place to the other it jumps.
        [HarmonyPatch(typeof(OnlinePlayer), "FixedUpdate")]
        private static class RemoteTravelPatch
        {
            private static void Prefix(OnlinePlayer __instance)
            {
                if (__instance == null || __instance.rb == null || (__instance.desiredPos - __instance.rb.position).sqrMagnitude < 300f * 300f) return;
                __instance.rb.position = __instance.desiredPos;
                __instance.transform.position = __instance.desiredPos;
            }
        }
    }

    /// <summary>Fog, sky and light of the Skyrealm, only for a camera that is there.</summary>
    [DefaultExecutionOrder(3000)]
    public sealed class SkyAtmosphere : MonoBehaviour
    {
        private static readonly Color dayFog = new Color(0.62f, 0.82f, 0.98f), nightFog = new Color(0.16f, 0.12f, 0.34f);
        private static readonly Color daySun = new Color(1f, 0.93f, 0.78f), dayAmbient = new Color(0.72f, 0.80f, 0.95f), nightAmbient = new Color(0.42f, 0.38f, 0.66f);

        private DayCycle cycle;
        private Color sunColor, skyTint;
        private Material tinted;
        private bool active;

        private void LateUpdate()
        {
            Camera eye = Session.InGame && MoveCamera.Instance != null ? MoveCamera.Instance.mainCam : null;
            bool inside = eye != null && Skyrealm.Contains(eye.transform.position);
            if (inside != active)
            {
                active = inside;
                if (inside) Enter();
                else Leave();
            }
            if (!inside) return;
            float night = Mathf.Clamp01(DayCycle.time < 0.45f ? 0f : DayCycle.time < 0.55f ? (DayCycle.time - 0.45f) * 10f : DayCycle.time > 0.95f ? (1f - DayCycle.time) * 20f : 1f);
            // Written after the game's own day cycle, which sets the island's values again as soon as this stops.
            RenderSettings.fogDensity = 0.0021f;
            RenderSettings.fogColor = Color.Lerp(dayFog, nightFog, night);
            RenderSettings.ambientSkyColor = Color.Lerp(dayAmbient, nightAmbient, night);
            if (cycle != null && cycle.sunLight != null) cycle.sunLight.color = daySun;
            if (tinted != null) tinted.SetColor("_Tint", Color.Lerp(new Color(0.42f, 0.55f, 0.72f), new Color(0.40f, 0.30f, 0.66f), night));
            if (Vfx.Instance == null || Random.value > 0.35f) return;
            Vector3 drift = eye.transform.position + new Vector3(Random.Range(-35f, 35f), Random.Range(-6f, 16f), Random.Range(-35f, 35f));
            Vfx.Spark(drift, new Vector3(1.6f, 0.5f, 0.6f), night > 0.5f ? new Color(0.78f, 0.5f, 1f) : new Color(1f, 0.95f, 0.75f), 0.22f, 3.5f);
        }

        private void Enter()
        {
            cycle = FindObjectOfType<DayCycle>();
            if (cycle == null) return;
            if (cycle.sunLight != null) sunColor = cycle.sunLight.color;
            tinted = cycle.skybox != null && cycle.skybox.HasProperty("_Tint") ? cycle.skybox : null;
            if (tinted != null) skyTint = tinted.GetColor("_Tint");
        }

        private void Leave()
        {
            // The skybox is a shared asset: its colour would survive the match.
            if (tinted != null) tinted.SetColor("_Tint", skyTint);
            if (cycle != null && cycle.sunLight != null) cycle.sunLight.color = sunColor;
            tinted = null;
            cycle = null;
        }
    }
}
