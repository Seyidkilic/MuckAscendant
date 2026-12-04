using System;
using System.Collections.Generic;
using HarmonyLib;

namespace MuckIlkMod.Core
{
    /// <summary>Messages of this mod. Values are part of the protocol: append only.</summary>
    public enum NetOp
    {
        ShrineSpawn = 1,
        Banner = 2,
        OreSpawn = 3,
        Hazard = 4,
        BossState = 5,
        RequestCharm = 6,
        RequestSummon = 7,
        Status = 8,
        PlayerFx = 9,
        MobBlink = 10
    }

    /// <summary>
    /// One extra packet type on top of the game's own transport (works for Steam lobbies and LAN alike).
    /// Every player in the lobby needs the mod; that was already the case because of the custom item ids.
    /// </summary>
    public static class ModNet
    {
        // Far above the game's own packet ids (which end below 100).
        private const int ToClientPacket = 9001;
        private const int ToServerPacket = 9002;

        public delegate void Handler(int sender, Packet packet);

        private delegate void SendToOthers(int exceptClient, Packet packet);
        private delegate void SendToServer(Packet packet);

        private static readonly Dictionary<NetOp, Handler> clientHandlers = new Dictionary<NetOp, Handler>();
        private static readonly Dictionary<NetOp, Handler> hostHandlers = new Dictionary<NetOp, Handler>();
        private static SendToOthers sendToOthers;
        private static SendToServer sendToServer;

        public static void Init()
        {
            sendToOthers = AccessTools.MethodDelegate<SendToOthers>(
                AccessTools.Method(typeof(ServerSend), "SendTCPDataToAll", new[] { typeof(int), typeof(Packet) }));
            sendToServer = AccessTools.MethodDelegate<SendToServer>(
                AccessTools.Method(typeof(ClientSend), "SendTCPData", new[] { typeof(Packet) }));
        }

        /// <summary>Handler for messages the host sends to everyone (runs on the host as well).</summary>
        public static void OnClient(NetOp op, Handler handler) { clientHandlers[op] = handler; }

        /// <summary>Handler for requests that players send to the host.</summary>
        public static void OnHost(NetOp op, Handler handler) { hostHandlers[op] = handler; }

        /// <summary>Host only: runs the message on every machine including this one.</summary>
        public static void Broadcast(NetOp op, Action<Packet> write)
        {
            if (!LocalClient.serverOwner || LocalClient.instance == null) return;
            int me = LocalClient.instance.myId;
            byte[] content;
            using (var packet = new Packet(ToClientPacket))
            {
                packet.Write((int)op);
                write(packet);
                content = packet.CloneBytes();
                try { if (sendToOthers != null) sendToOthers(me, packet); }
                catch (Exception e) { Log.Error("Sending " + op + " failed: " + e.Message); }
            }
            using (var local = new Packet(content))
            {
                local.ReadInt();
                Dispatch(clientHandlers, me, local);
            }
        }

        /// <summary>Asks the host to do something. On the host itself the request is handled directly.</summary>
        public static void Request(NetOp op, Action<Packet> write)
        {
            if (LocalClient.instance == null) return;
            using (var packet = new Packet(ToServerPacket))
            {
                packet.Write((int)op);
                write(packet);
                if (!LocalClient.serverOwner)
                {
                    if (sendToServer != null) sendToServer(packet);
                    return;
                }
                using (var local = new Packet(packet.CloneBytes()))
                {
                    local.ReadInt();
                    Dispatch(hostHandlers, LocalClient.instance.myId, local);
                }
            }
        }

        // A malformed or unexpected message must never break the game's own packet loop.
        private static void Dispatch(Dictionary<NetOp, Handler> handlers, int sender, Packet packet)
        {
            try
            {
                var op = (NetOp)packet.ReadInt();
                Handler handler;
                if (handlers.TryGetValue(op, out handler)) handler(sender, packet);
                else Log.Warn("Unknown mod message " + (int)op + " (different mod version in the lobby?)");
            }
            catch (Exception e) { Log.Error("Mod message failed: " + e); }
        }

        [HarmonyPatch(typeof(LocalClient), "InitializeClientData")]
        private static class ClientPacketPatch
        {
            private static void Postfix()
            {
                if (LocalClient.packetHandlers != null)
                    LocalClient.packetHandlers[ToClientPacket] = packet => Dispatch(clientHandlers, -1, packet);
            }
        }

        [HarmonyPatch(typeof(Server), "InitializeServerPackets")]
        private static class ServerPacketPatch
        {
            private static void Postfix()
            {
                if (Server.PacketHandlers != null)
                    Server.PacketHandlers[ToServerPacket] = (from, packet) => Dispatch(hostHandlers, from, packet);
            }
        }
    }
}
