using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MuckAscendant.Core
{
    /// <summary>
    /// Keeps one bad packet from hurting the packets behind it. The game reads all waiting Steam packets in one loop and
    /// has no error handling there: an exception in one handler (a mob update that arrives before the mob, a message from
    /// a player who has just left) ended the loop for that frame and delayed everything still in the queue. Mob updates
    /// travel on the unreliable channel and spawns on the reliable one, so with many custom mobs this happened all the
    /// time and is the main reason why players drifted apart.
    /// </summary>
    public static class PacketGuard
    {
        /// <summary>Packets whose handler threw; each one only lost itself.</summary>
        public static int Isolated { get; private set; }

        /// <summary>Client: updates for mobs that do not exist here (yet).</summary>
        public static int UnknownMobs { get; private set; }

        /// <summary>Spawn or drop messages for an id that already exists here.</summary>
        public static int Duplicates { get; private set; }

        public static void Init()
        {
            Session.Starting += () => Isolated = UnknownMobs = Duplicates = 0;
        }

        [HarmonyPatch(typeof(SteamPacketManager), "HandlePacket")]
        private static class HandlePacketPatch
        {
            private static Exception Finalizer(Exception __exception, int channel)
            {
                if (__exception == null) return null;
                Isolated++;
                Log.Limited("Packet " + (channel == 0 ? "from the host" : "from a player") + " (" + __exception.GetType().Name + ")",
                    "A game packet could not be handled and was skipped: " + __exception, false);
                return null;
            }
        }

        private static bool MobExists(Packet packet)
        {
            if (packet == null || GameRefs.PacketReadPos == null || !NetRead.Has(packet, 4)) return true;
            int id = packet.ReadInt(false);
            Mob mob;
            MobManager manager = MobManager.Instance;
            if (manager != null && manager.mobs != null && manager.mobs.TryGetValue(id, out mob) && mob != null) return true;
            UnknownMobs++;
            return false;
        }

        [HarmonyPatch(typeof(ClientHandle), "MobMove")]
        private static class MobMovePatch { private static bool Prefix(Packet packet) { return MobExists(packet); } }

        [HarmonyPatch(typeof(ClientHandle), "MobSetDestination")]
        private static class MobSetDestinationPatch { private static bool Prefix(Packet packet) { return MobExists(packet); } }

        [HarmonyPatch(typeof(ClientHandle), "MobSetTarget")]
        private static class MobSetTargetPatch { private static bool Prefix(Packet packet) { return MobExists(packet); } }

        [HarmonyPatch(typeof(ClientHandle), "MobAttack")]
        private static class MobAttackPatch { private static bool Prefix(Packet packet) { return MobExists(packet); } }

        // The arrow would be created first and then throw while looking for its owner.
        [HarmonyPatch(typeof(ProjectileController), "SpawnMobProjectile")]
        private static class MobProjectilePatch
        {
            private static bool Prefix(int mobObjectId)
            {
                MobManager manager = MobManager.Instance;
                Mob mob;
                if (manager == null || manager.mobs == null || (manager.mobs.TryGetValue(mobObjectId, out mob) && mob != null)) return true;
                UnknownMobs++;
                return false;
            }
        }

        // A monster whose target has left the match threw every frame and stood still until it found somebody else.
        [HarmonyPatch(typeof(MobServerEnemy), "TryAttack")]
        private static class LostTargetPatch
        {
            private static bool Prefix(MobServerEnemy __instance)
            {
                Mob mob = __instance.GetComponent<Mob>();
                if (mob == null || mob.targetPlayerId == -1 || GameManager.players == null || GameManager.players.ContainsKey(mob.targetPlayerId)) return true;
                mob.target = null;
                return false;
            }
        }

        // A second object under an existing id would be created first and only then rejected by the game's dictionary: it
        // stayed in the world as a ghost that nobody can hit, pick up or remove.
        [HarmonyPatch(typeof(MobSpawner), "SpawnMob")]
        private static class SpawnMobPatch
        {
            [HarmonyPriority(Priority.First)]
            private static bool Prefix(int mobId, int mobType)
            {
                MobManager manager = MobManager.Instance;
                if (manager == null || manager.mobs == null) return true;
                Mob existing;
                if (manager.mobs.TryGetValue(mobId, out existing))
                {
                    if (existing != null)
                    {
                        Duplicates++;
                        return false;
                    }
                    manager.mobs.Remove(mobId);
                }
                MobType[] all = MobSpawner.Instance != null ? MobSpawner.Instance.allMobs : null;
                if (all != null && (mobType < 0 || mobType >= all.Length))
                {
                    Log.Limited("Mob type", "Mob " + mobId + " has the unknown type " + mobType + " (different mods in the lobby?).", false);
                    return false;
                }
                return true;
            }
        }

        private static bool FreeItemId(int objectId)
        {
            ItemManager manager = ItemManager.Instance;
            if (manager == null || manager.list == null || !manager.list.ContainsKey(objectId)) return true;
            if (manager.list[objectId] == null)
            {
                manager.list.Remove(objectId);
                return true;
            }
            Duplicates++;
            return false;
        }

        [HarmonyPatch(typeof(ItemManager), "DropItem")]
        private static class DropItemPatch { private static bool Prefix(int objectID) { return FreeItemId(objectID); } }

        [HarmonyPatch(typeof(ItemManager), "DropItemAtPosition")]
        private static class DropItemAtPositionPatch { private static bool Prefix(int objectID) { return FreeItemId(objectID); } }

        [HarmonyPatch(typeof(ItemManager), "DropPowerupAtPosition")]
        private static class DropPowerupPatch { private static bool Prefix(int objectID) { return FreeItemId(objectID); } }

        // The game registers these drops under the item's kind instead of their object id on the host only: the host and
        // the other players then disagree about the object, and a second drop of the same kind throws.
        [HarmonyPatch(typeof(ServerHandle), "ItemDroppedAtPosition")]
        private static class ItemDroppedAtPositionPatch
        {
            private static bool Prefix(int fromClient, Packet packet)
            {
                ItemManager manager = ItemManager.Instance;
                if (manager == null || ModNet.PlayerOf(fromClient) == null || !NetRead.Has(packet, 20)) return false;
                int itemId = packet.ReadInt(true), amount = packet.ReadInt(true);
                Vector3 position = packet.ReadVector3(true);
                if (!manager.allItems.ContainsKey(itemId) || amount < 1 || !NetRead.Finite(position)) return false;
                int objectId = manager.GetNextId();
                manager.DropItemAtPosition(itemId, amount, position, objectId);
                ServerSend.DropItemAtPosition(itemId, amount, objectId, position);
                return false;
            }
        }

        // The game counts a powerup picked up by the host twice in the host's own table (used for knockback and loot).
        [HarmonyPatch(typeof(ServerHandle), "ItemPickedUp")]
        private static class HostPowerupCountPatch
        {
            private static void Prefix(int fromClient, Packet packet, out int __state)
            {
                __state = -1;
                try
                {
                    if (LocalClient.instance == null || fromClient != LocalClient.instance.myId || !NetRead.Has(packet, 4)) return;
                    GameObject drop;
                    if (!ItemManager.Instance.list.TryGetValue(packet.ReadInt(false), out drop) || drop == null) return;
                    Item item = drop.GetComponent<Item>();
                    if (item != null && item.powerup != null) __state = item.powerup.id;
                }
                catch (Exception e) { Log.PatchFailed("ServerHandle.ItemPickedUp (count)", e); }
            }

            private static void Postfix(int fromClient, int __state)
            {
                Player player = __state >= 0 ? ModNet.PlayerOf(fromClient) : null;
                if (player != null && player.powerups != null && __state < player.powerups.Length && player.powerups[__state] > 1) player.powerups[__state]--;
            }
        }

        // The game only applied position corrections that point to positive X and dropped the rest, so on the other
        // players' screens every mob slowly drifted away from where the host has it.
        [HarmonyPatch(typeof(Mob), "UpdateOffsetPosition")]
        private static class OffsetPatch
        {
            private const float Snap = 14f, MinimumSpeed = 5f;
            private static readonly AccessTools.FieldRef<Mob, Vector3> offset = GameRefs.Field<Mob, Vector3>("offsetPosition");

            private static bool Prefix(Mob __instance)
            {
                if (offset == null) return true;
                Vector3 left = offset(__instance);
                float distance = left.magnitude;
                if (distance < 0.01f) return false;
                if (distance > Snap)
                {
                    Vector3 goal = __instance.transform.position + left;
                    if (__instance.agent == null || !__instance.agent.isOnNavMesh || !__instance.agent.Warp(goal)) __instance.transform.position = goal;
                    offset(__instance) = Vector3.zero;
                    return false;
                }
                Vector3 step = left / distance * Mathf.Min(distance, Mathf.Max(MinimumSpeed, distance * 2f) * Time.deltaTime);
                offset(__instance) = left - step;
                __instance.transform.position += step;
                return false;
            }
        }
    }
}
