using System;
using HarmonyLib;
using UnityEngine;

namespace MuckAscendant.Core
{
    /// <summary>
    /// Guards for crashes in the game's own packet handling that this mod makes more likely (more generated structures,
    /// more drops on the ground and more players hitting at once). Each guard only peeks at the packet; when the game's
    /// method would throw, the message is dropped instead, which is what the exception did anyway.
    /// </summary>
    public static class VanillaGuards
    {
        // Objects that are not standing on the ground hit themselves while the match is still loading. The host then
        // looks up the attacking player (not spawned yet) or a Hitable on the registered root (sometimes only on a
        // child) and throws, and the object retries every second. Such hits are dropped instead.
        [HarmonyPatch(typeof(ServerHandle), "PlayerHitObject")]
        private static class PlayerHitObjectPatch
        {
            private static bool Prefix(int fromClient, Packet packet)
            {
                if (packet == null || GameRefs.PacketReadPos == null) return true;
                int start = GameRefs.PacketReadPos(packet);
                try
                {
                    if (!NetRead.Has(packet, 8)) return true;
                    packet.ReadInt(true);                 // damage
                    int objectId = packet.ReadInt(true);
                    PlayerManager player;
                    GameObject target;
                    if (ResourceManager.Instance == null || !ResourceManager.Instance.list.TryGetValue(objectId, out target)) return true;
                    if (target == null || target.GetComponent<Hitable>() == null) return false;
                    if (GameManager.players == null || !GameManager.players.TryGetValue(fromClient, out player) || player == null) return false;
                    if (PlayerMovement.Instance == null || PlayerMovement.Instance.playerCam == null) return false;
                    return true;
                }
                catch (Exception e)
                {
                    Log.PatchFailed("ServerHandle.PlayerHitObject", e);
                    return true;
                }
                finally { GameRefs.PacketReadPos(packet) = start; }
            }
        }

        // Two players walk over the same drop: the second pickup reaches the host after the item is gone (or after that
        // player left), and the game throws inside its packet loop. The late request is dropped instead; the first
        // player already has the item, and the second never received it, so nothing is lost or doubled.
        [HarmonyPatch(typeof(ServerHandle), "ItemPickedUp")]
        private static class ItemPickedUpPatch
        {
            private static bool Prefix(int fromClient, Packet packet)
            {
                if (packet == null || GameRefs.PacketReadPos == null) return true;
                int start = GameRefs.PacketReadPos(packet);
                try
                {
                    if (!NetRead.Has(packet, 4) || ItemManager.Instance == null || ItemManager.Instance.list == null) return true;
                    int objectId = packet.ReadInt(true);
                    GameObject item;
                    if (!ItemManager.Instance.list.TryGetValue(objectId, out item) || item == null)
                    {
                        Log.Debug("Pickup of item " + objectId + " by player " + fromClient + " ignored: it is already gone.");
                        return false;
                    }
                    return ModNet.PlayerOf(fromClient) != null;
                }
                catch (Exception e)
                {
                    Log.PatchFailed("ServerHandle.ItemPickedUp", e);
                    return true;
                }
                finally { GameRefs.PacketReadPos(packet) = start; }
            }
        }
    }
}
