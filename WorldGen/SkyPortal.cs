using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Bosses;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using UnityEngine;
using Random = UnityEngine.Random;

namespace MuckAscendant.WorldGen
{
    /// <summary>
    /// The Ancient Portal on the main island, the way back, and the progress of the Skyrealm. Walking through the ring
    /// travels alone; using a pillar takes everybody around it along. The host decides, each player's own game moves them.
    /// </summary>
    public sealed class SkyPortal : MonoBehaviour
    {
        private enum Request { Walk = 0, Group = 1, KnownPath = 2 }
        private enum StateKind { Portal = 0, Warden = 1 }

        private const float IslandScale = 0.7f, PlaceDelay = 5f;
        private const float WalkDelay = 0.35f, GroupDelay = 3f, GroupRadius = 16f, HostReach = 45f, TravelPause = 4f;
        private static readonly Color sky = new Color(0.45f, 0.85f, 1f);

        private static SkyPortal instance;
        private static GameObject portal, beacon, skyUse;
        private static Vector3 position;
        private static float yaw, playTime, lastTravel = -10f, travelEnds, nextFx, nextAsk;
        private static bool placed, travelling, travelUp;
        private static JsonObject progress;

        public static bool Unlocked { get; private set; }
        public static bool Exists { get { return portal != null; } }

        /// <summary>Sky Wardens slain in this world while this player was in the match.</summary>
        public static int WardensSlain { get; private set; }
        private static bool visited;

        private void Awake() { instance = this; }

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            SaveHooks.Register("skyrealm", CaptureSave, RestoreSave);
            ModNet.PeerReady += (client, protocol) =>
            {
                if (protocol < ModNet.SkyrealmProtocol || LocalClient.instance == null || client == LocalClient.instance.myId) return;
                if (placed) ModNet.SendTo(client, NetOp.SkyState, WritePortal);
                if (WardenFight.Current != null) ModNet.SendTo(client, NetOp.SkyState, p => WriteWarden(p, WardenFight.Current.Mob.GetId(), WardenFight.State, WardenFight.Current.transform.position));
            };
            ModNet.OnClient(NetOp.SkyState, (sender, packet) =>
            {
                if (NetRead.Enum<StateKind>(packet, "kind") == StateKind.Warden)
                {
                    int id = NetRead.Int(packet, -1, int.MaxValue, "mob");
                    var state = NetRead.Enum<RaidState>(packet, "state");
                    WardenFight.Enter(id, state, NetRead.Position(packet, "position"));
                    return;
                }
                Vector3 spot = NetRead.Position(packet, "position");
                float turn = NetRead.Float(packet, -3600f, 3600f, "rotation");
                Show(spot, turn, NetRead.Bool(packet, "unlocked"));
            });
            ModNet.OnHost(NetOp.SkyTravel, HandleRequest);
            ModNet.OnClient(NetOp.SkyTravel, (sender, packet) =>
            {
                bool up = NetRead.Bool(packet, "up");
                float seconds = NetRead.Float(packet, 0f, 10f, "seconds");
                int count = NetRead.Int(packet, 0, 64, "travellers");
                bool mine = false;
                for (int i = 0; i < count; i++) mine |= LocalClient.instance != null && NetRead.Int(packet, 0, 4096, "player") == LocalClient.instance.myId;
                if (instance != null && Session.InGame) instance.StartCoroutine(instance.Travel(up, seconds, mine));
            });
        }

        private static void ResetState()
        {
            if (instance != null) instance.StopAllCoroutines();
            if (portal != null) Destroy(portal);
            if (beacon != null) Destroy(beacon);
            portal = beacon = skyUse = null;
            playTime = travelEnds = nextFx = nextAsk = 0f;
            lastTravel = -10f;
            placed = travelling = Unlocked = visited = false;
            WardensSlain = 0;
            progress = null;
        }

        // ---------------------------------------------------------------- messages

        private static void WritePortal(Packet packet)
        {
            packet.Write((int)StateKind.Portal);
            packet.Write(position);
            packet.Write(yaw);
            packet.Write(Unlocked);
        }

        private static void WriteWarden(Packet packet, int id, RaidState state, Vector3 where)
        {
            packet.Write((int)StateKind.Warden);
            packet.Write(id);
            packet.Write((int)state);
            packet.Write(where);
        }

        public static void SendWarden(int id, RaidState state, Vector3 where) { ModNet.Broadcast(NetOp.SkyState, p => WriteWarden(p, id, state, where)); }

        // ---------------------------------------------------------------- host

        /// <summary>Host: a boss has fallen; the first one opens the portal.</summary>
        public static void Unlock()
        {
            if (!LocalClient.serverOwner || Unlocked) return;
            Unlocked = true;
            if (!placed) return;                // announced when it is placed
            ModNet.Broadcast(NetOp.SkyState, WritePortal);
            Banners.Everyone("The Ancient Portal awakens", "Follow the blue light on the island", sky, 6f);
        }

        private static void PlaceOnIsland()
        {
            Vector3 spot = Vector3.zero;
            bool found = false;
            // The dais is six metres wide; on a rough island a slightly uneven place has to do.
            foreach (float footprint in new[] { 7f, 5f, 3.5f })
                if (found = Placement.TryFindClearSpot(footprint, 0f, null, out spot)) break;
            if (!found && !GameRefs.TryFindSpawnPoint(Vector3.zero, 0f, 500f, out spot))
            {
                Log.Warn("No place found for the Ancient Portal, trying again in a moment.");
                playTime = 0f;
                return;
            }
            placed = true;
            position = spot;
            yaw = Random.Range(0f, 360f);
            ModNet.Broadcast(NetOp.SkyState, WritePortal);
        }

        private static void HandleRequest(int sender, Packet packet)
        {
            var request = NetRead.Enum<Request>(packet, "request");
            bool up = NetRead.Bool(packet, "up");
            if (request == Request.KnownPath)
            {
                Unlock();
                return;
            }
            PlayerManager player;
            if (GameManager.players == null || !GameManager.players.TryGetValue(sender, out player) || player == null || player.dead) return;
            if (up && !Unlocked || !up && Skyrealm.Portal == null) return;
            Vector3 from = up ? position : Skyrealm.Portal.transform.position;
            if ((player.transform.position - from).sqrMagnitude > HostReach * HostReach) return;
            var travellers = new List<int> { sender };
            if (request == Request.Group)
                foreach (PlayerManager other in GameManager.players.Values)
                    if (other != null && !other.dead && other.id != sender && (other.transform.position - from).sqrMagnitude < GroupRadius * GroupRadius) travellers.Add(other.id);
            float seconds = request == Request.Group ? GroupDelay : WalkDelay;
            ModNet.Broadcast(NetOp.SkyTravel, p =>
            {
                p.Write(up);
                p.Write(seconds);
                p.Write(travellers.Count);
                foreach (int id in travellers) p.Write(id);
            });
        }

        // ---------------------------------------------------------------- every machine

        private static void Show(Vector3 spot, float turn, bool unlocked)
        {
            placed = true;
            position = spot;
            yaw = turn;
            bool awakened = unlocked && !Unlocked;
            Unlocked = unlocked;
            if (portal == null)
            {
                portal = ModelLibrary.Spawn("sky_portal", spot, Quaternion.Euler(0f, turn, 0f), GameRefs.ObjectLayer);
                if (portal == null) return;
                portal.transform.localScale = Vector3.one * IslandScale;
                AddUse(portal);
                Vfx.AddGlow(portal.transform, Vector3.up * 8.4f, sky, 20f, 1.4f);
            }
            Transform surface = ModelLibrary.Find(portal, "portal_surface");
            if (surface != null) surface.gameObject.SetActive(unlocked);
            Animation clips = portal.GetComponentInChildren<Animation>();
            if (unlocked)
            {
                ModelLibrary.Play(clips, "Active", 1f, 0.4f);
                if (beacon == null) beacon = Vfx.Beacon(spot, sky, 160f, 2.2f, 0.25f);
            }
            else if (clips != null) clips.Stop();
            if (!awakened || !Session.InGame) return;
            Vfx.Explosion(spot + Vector3.up * 6f, sky, 10f);
            Sfx.Play(Sfx.Magic, spot, 1f, 0.6f, 150f);
        }

        // The use triggers sit inside the two solid pillars.
        private static void AddUse(GameObject target)
        {
            for (int side = -1; side <= 1; side += 2) Placement.AddInteraction(target.transform, new Vector3(7f * side, 3.6f, 0f), new Vector3(1.7f, 2.6f, 1.7f), target.AddComponent<PortalUse>());
        }

        private void Update()
        {
            if (!Session.InGame) return;
            if (progress != null) ApplyProgress();
            if (Session.IsHost && !placed && !SaveSession.Restoring && GameManager.gameSettings.gameMode != GameSettings.GameMode.Versus)
            {
                playTime += Time.deltaTime;
                if (playTime > PlaceDelay && BundleLoader.GetPrefab("sky_portal") != null) PlaceOnIsland();
            }
            if (Skyrealm.Portal != null && skyUse == null)
            {
                skyUse = Skyrealm.Portal;
                AddUse(skyUse);
                Vfx.AddGlow(skyUse.transform, Vector3.up * 8.4f, sky, 28f, 1.4f);
            }
            if (travelling && Time.time >= nextFx) Swirl();
            if (!Session.LocalPlayerAlive || travelling || Time.time - lastTravel < TravelPause || Time.time < nextAsk) return;
            bool above = Skyrealm.LocalPlayerInside;
            GameObject ring = above ? Skyrealm.Portal : Unlocked ? portal : null;
            if (ring == null) return;
            Vector3 local = ring.transform.InverseTransformPoint(PlayerMovement.Instance.transform.position);
            if (Mathf.Abs(local.x) > 3.8f || Mathf.Abs(local.z) > 1f || local.y < 2f || local.y > 13f) return;
            nextAsk = Time.time + 1.5f;
            Ask(Request.Walk, !above);
        }

        private static void Ask(Request request, bool up)
        {
            ModNet.Request(NetOp.SkyTravel, p =>
            {
                p.Write((int)request);
                p.Write(up);
            });
        }

        public static void UsePillar()
        {
            if (travelling || Time.time < nextAsk) return;
            nextAsk = Time.time + 1.5f;
            bool above = Skyrealm.LocalPlayerInside;
            if (!above && !Unlocked)
            {
                FloatingText.Show(Combat.InFrontOfPlayer(), "SEALED - SLAY A BOSS", new Color(0.8f, 0.85f, 0.95f), 1.1f);
                return;
            }
            Ask(Request.Group, !above);
        }

        private IEnumerator Travel(bool up, float seconds, bool mine)
        {
            GameObject from = up ? portal : Skyrealm.Portal;
            if (from == null) yield break;
            Animation clips = from.GetComponentInChildren<Animation>();
            ModelLibrary.Play(clips, "Travel", 1f, 0.3f);
            Sfx.Play(Sfx.Magic, from.transform.position, 1f, 0.8f, 90f);
            travelling = true;
            travelUp = up;
            travelEnds = Time.time + seconds;
            if (mine && seconds > 1f) Banners.Local(up ? "To the Skyrealm" : "Back to the island", "Stay close to the portal", sky, seconds);
            while (Time.time < travelEnds) yield return null;
            // This player's islands may still be under construction right after joining.
            for (float waited = 0f; mine && up && !Skyrealm.Ready && waited < 15f; waited += 0.25f) yield return new WaitForSeconds(0.25f);
            travelling = false;
            if (from != null)
            {
                Vector3 middle = from.transform.TransformPoint(Vector3.up * 8.4f);
                Vfx.Explosion(middle, sky, 7f);
                ModelLibrary.Play(clips, "Active", 1f, 0.6f);
            }
            if (!mine || from == null || !Session.LocalPlayerAlive || up && !Skyrealm.Ready) yield break;
            if ((PlayerMovement.Instance.transform.position - from.transform.position).sqrMagnitude > HostReach * HostReach) yield break;    // walked away
            Teleport(up);
        }

        private static void Swirl()
        {
            nextFx = Time.time + 0.03f;
            GameObject from = travelUp ? portal : Skyrealm.Portal;
            if (from == null) return;
            float angle = Time.time * 7f;
            Vector3 rim = from.transform.TransformPoint(new Vector3(Mathf.Cos(angle) * 5f, 8.4f + Mathf.Sin(angle) * 5f, 0f));
            Vfx.Spark(rim, (from.transform.TransformPoint(Vector3.up * 8.4f) - rim) * 1.5f, sky, 0.9f, 0.6f);
        }

        /// <summary>Moves the local player through at once. Returns false if the other side does not exist (yet).</summary>
        public static bool Teleport(bool up)
        {
            if (!Session.LocalPlayerAlive || up && !Skyrealm.Ready || !up && portal == null) return false;
            Vector3 target = up ? Skyrealm.Arrival : ModelLibrary.Marker(portal, "arrival", position + Vector3.up * 2f) + (up ? Vector3.zero : Vector3.up * 1.5f);
            if (!up)
            {
                // Uneven ground in front of the dais.
                Vector3 ground, normal;
                if (GameRefs.GroundAt(target, out ground, out normal)) target.y = Mathf.Max(target.y, ground.y + 1.6f);
            }
            // Several travellers do not land inside each other.
            int slot = LocalClient.instance != null ? LocalClient.instance.myId % 8 : 0;
            target += Quaternion.Euler(0f, slot * 45f, 0f) * Vector3.forward * (slot == 0 ? 0f : 1.6f);
            Skyrealm.MovePlayer(target);
            lastTravel = Time.time;
            if (up && !visited)
            {
                visited = true;
                Banners.Local("The Skyrealm", "Climb the towers. Wake the Warden.", sky, 6f);
            }
            Vfx.Flash(target, sky, 20f, 4f, 0.4f);
            Sfx.PlayFlat(Sfx.Whoosh, 0.9f, 0.8f);
            return true;
        }

        public static void CountWarden() { WardensSlain++; }

        // ---------------------------------------------------------------- saves

        private static JsonObject CaptureSave()
        {
            var data = new JsonObject().Set("placed", placed).Set("unlocked", Unlocked).Set("wardens", WardensSlain).Set("towers", SkyDirector.Capture());
            if (placed) data.Set("pos", SaveKeys.Vector(position)).Set("yaw", SaveKeys.Round(yaw));
            return data;
        }

        private static void RestoreSave(JsonObject data)
        {
            Unlocked = data.Bool("unlocked", false);
            WardensSlain = Mathf.Max(0, data.Int("wardens", 0));
            SkyDirector.Restore(data.Arr("towers"));
            Vector3 spot;
            if (!data.Bool("placed", false) || !SaveKeys.ReadVector(data.Arr("pos"), out spot)) return;
            position = spot;
            yaw = data.Float("yaw", 0f);
            placed = true;
            ModNet.Broadcast(NetOp.SkyState, WritePortal);
        }

        /// <summary>This player's own Skyrealm progress for the local file of the world code.</summary>
        public static JsonObject CaptureProgress()
        {
            return new JsonObject().Set("unlocked", Unlocked).Set("visited", visited).Set("wardens", WardensSlain);
        }

        public static void RestoreProgress(JsonObject data) { progress = data; }

        // A world whose host has no save of it still opens the portal for somebody who had opened it before.
        private static void ApplyProgress()
        {
            if (!placed) return;
            visited |= progress.Bool("visited", false);
            WardensSlain = Mathf.Max(WardensSlain, progress.Int("wardens", 0));
            if (progress.Bool("unlocked", false) && !Unlocked) Ask(Request.KnownPath, true);
            progress = null;
        }

        // Boss monsters of the game itself count as well.
        [HarmonyPatch(typeof(HitableMob), "OnKill")]
        private static class BossKillPatch
        {
            private static void Postfix(HitableMob __instance)
            {
                try
                {
                    if (!LocalClient.serverOwner || Unlocked || __instance == null || __instance.mob == null) return;
                    EliteMob elite = __instance.GetComponent<EliteMob>();
                    if (__instance.mob.mobType.boss || elite != null && elite.Def != null && elite.Def.IsMiniBoss) Unlock();
                }
                catch (System.Exception e) { Log.PatchFailed("HitableMob.OnKill (portal)", e); }
            }
        }
    }

    /// <summary>The pillars of both portals.</summary>
    public sealed class PortalUse : MonoBehaviour, Interactable
    {
        public void Interact() { SkyPortal.UsePillar(); }

        public string GetName()
        {
            if (Skyrealm.LocalPlayerInside) return "Return to the island\n<size=75%>everyone nearby comes along";
            return SkyPortal.Unlocked ? "Travel to the Skyrealm\n<size=75%>everyone nearby comes along" : "Ancient Portal (sealed)\n<size=75%>slay a boss or mini-boss to wake it";
        }

        public void LocalExecute() { }
        public void AllExecute() { }
        public void ServerExecute(int fromClient) { }
        public void RemoveObject() { }
        public bool IsStarted() { return false; }
    }
}
