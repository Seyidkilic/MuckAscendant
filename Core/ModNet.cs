using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MuckAscendant.Core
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
        Status = 8,             // reserved, never sent
        PlayerFx = 9,
        MobBlink = 10,
        Hello = 11,             // player -> host, once per match: protocol version and mod version
        ChestOffer = 12,        // host -> the player who opened a loot chest: the three cards
        ChestPick = 13,         // that player -> host: the card that was chosen
        SnapshotRequest = 14,   // host -> players: send your player state for a save (protocol 3)
        SnapshotChunk = 15,     // player -> host: one piece of a player state transfer
        RestoreChunk = 16,      // host -> player: one piece of a world or player restore transfer
        RestoreState = 17,      // host -> players: a resumed match has finished restoring (grace period)
        PostGameState = 18,     // host -> players: Endless Ascendant Mode, ascension and voyage state (protocol 4)
        PostGameChoice = 19,    // player -> host: a choice made at the ship's wheel or after Bob has fallen
        RequestEnderBob = 20,   // player -> host: an Abyssal Horn was blown
        EnderBobState = 21,     // host -> players: Ender Bob encounter state
        SyncDigest = 22,        // host -> players, every few seconds: count and hash of all mobs and drops (protocol 5)
        SyncRequest = 23,       // player -> host: my world does not match the digest, send me the list
        SyncEntities = 24,      // host -> that player: one piece of the full list of mobs and drops
        SyncPing = 25,          // player -> host: latency probe on the reliable channel
        SyncPong = 26,          // host -> that player: the answer
        BlockState = 27,        // player -> host -> players: shield raised or lowered
        Parry = 28,             // player -> host: a hit was parried, stun this mob
        MobStun = 29,           // host -> players: a mob is stunned
        OpChestSpawn = 30,      // host -> players: an OP-Up chest stands here
        OpChestOpen = 31,       // player -> host: open this OP-Up chest (already paid for)
        OpChestResult = 32,     // host -> players: the chest was opened, or the payment goes back
        SkyState = 33,          // host -> players: portal, towers and Warden of the Skyrealm
        SkyTravel = 34,         // player -> host: use the portal; host -> players: who travels where
        SkySummon = 35          // player -> host: the Sky Warden's altar was used
    }

    /// <summary>
    /// One extra packet type in each direction on top of the game's own transport (Steam lobbies and LAN alike).
    /// The host decides; it can talk to everyone, to one player, and players can ask the host. Every message is checked
    /// when it arrives (sender, rate and every value), and a bad one is dropped without touching the game's packet loop.
    /// </summary>
    public static class ModNet
    {
        /// <summary>
        /// 1 = 3.0.0 and the first 3.5.0 builds (no handshake). 2 = handshake, chest choice for every player, world resync.
        /// 3 = save and load: player snapshots, world and player restore.
        /// 4 = post-game: Endless Ascendant Mode, voyage choices and the Ender Bob encounter.
        /// 5 = entity check and repair, shields, OP-Ups and the Skyrealm.
        /// </summary>
        public const int Protocol = 5;
        public const int ChestChoiceProtocol = 2;
        public const int SaveProtocol = 3;
        public const int PostGameProtocol = 4;
        public const int SkyrealmProtocol = 5;

        // The game's own packet ids end below 100 (ServerPackets 1-59, ClientPackets 1-34), so these never collide.
        public const int ToClientPacket = 9001;
        public const int ToServerPacket = 9002;

        public delegate void Handler(int sender, Packet packet);

        private delegate void SendToClient(int toClient, Packet packet);
        private delegate void SendToOthers(int exceptClient, Packet packet);
        private delegate void SendToServer(Packet packet);

        private sealed class Peer
        {
            public Player Player;       // the slot's player when it said hello; a new player in the slot must say it again
            public int Protocol;
            public string Version;
        }

        private sealed class Bucket
        {
            public float Tokens, Stamp;
        }

        private static readonly Dictionary<NetOp, Handler> clientHandlers = new Dictionary<NetOp, Handler>();
        private static readonly Dictionary<NetOp, Handler> hostHandlers = new Dictionary<NetOp, Handler>();
        private static readonly Dictionary<int, Peer> peers = new Dictionary<int, Peer>();
        private static readonly Dictionary<int, Bucket> buckets = new Dictionary<int, Bucket>();
        private static readonly List<int> recipients = new List<int>(16);
        private static SendToClient sendToClient;
        private static SendToOthers sendToOthers;
        private static SendToServer sendToServer;
        private static bool helloSent;

        /// <summary>Host: raised when a player's game has announced itself (arguments: player id, protocol).</summary>
        public static event Action<int, int> PeerReady;

        /// <summary>Messages dropped because they were malformed, out of range, too frequent or from a stranger.</summary>
        public static int Rejected { get; private set; }

        /// <summary>Mod messages handled by this game since the match started, in both directions.</summary>
        public static int Received { get; private set; }

        /// <summary>Messages whose handler threw. Should stay 0.</summary>
        public static int Failed { get; private set; }

        public static void Init()
        {
            sendToClient = Bind<SendToClient>(typeof(ServerSend), "SendTCPData", typeof(int), typeof(Packet));
            sendToOthers = Bind<SendToOthers>(typeof(ServerSend), "SendTCPDataToAll", typeof(int), typeof(Packet));
            sendToServer = Bind<SendToServer>(typeof(ClientSend), "SendTCPData", typeof(Packet));
            if (sendToClient == null || sendToServer == null) Log.Error("Networking: a game send method is missing, multiplayer features of this mod are limited.");

            OnHost(NetOp.Hello, ReceiveHello);
            Session.Starting += () =>
            {
                helloSent = false;
                Received = 0;
            };
            Session.Ended += () =>
            {
                helloSent = false;
                peers.Clear();
                buckets.Clear();
            };
        }

        private static T Bind<T>(Type type, string name, params Type[] arguments) where T : System.Delegate
        {
            try
            {
                var method = AccessTools.Method(type, name, arguments);
                return method != null ? AccessTools.MethodDelegate<T>(method) : null;
            }
            catch (Exception e)
            {
                Log.Error("Networking: " + type.Name + "." + name + " not usable: " + e.Message);
                return null;
            }
        }

        /// <summary>Handler for messages from the host (runs on the host as well). Sender is -1 for a remote host.</summary>
        public static void OnClient(NetOp op, Handler handler) { clientHandlers[op] = handler; }

        /// <summary>Handler for requests that players send to the host. Sender is the player's id.</summary>
        public static void OnHost(NetOp op, Handler handler) { hostHandlers[op] = handler; }

        private static int MyId { get { return LocalClient.instance != null ? LocalClient.instance.myId : -1; } }

        /// <summary>Host: the player object in a slot, or null if nobody is connected there (left, kicked, never joined).</summary>
        public static Player PlayerOf(int clientId)
        {
            Client client;
            return Server.clients != null && Server.clients.TryGetValue(clientId, out client) && client != null ? client.player : null;
        }

        /// <summary>
        /// Host: the protocol of a player's copy of this mod, 0 if it has not announced itself (an older version, or still
        /// loading). The host itself always has the current protocol.
        /// </summary>
        public static int PeerProtocol(int clientId)
        {
            if (clientId == MyId && LocalClient.serverOwner) return Protocol;
            Peer peer;
            Player player = PlayerOf(clientId);
            return player != null && peers.TryGetValue(clientId, out peer) && peer.Player == player ? peer.Protocol : 0;
        }

        // ---------------------------------------------------------------- sending

        /// <summary>Host only: runs the message on every machine including this one.</summary>
        public static void Broadcast(NetOp op, Action<Packet> write)
        {
            if (!LocalClient.serverOwner || LocalClient.instance == null || write == null) return;
            int me = MyId;
            byte[] content;
            using (var packet = new Packet(ToClientPacket))
            {
                packet.Write((int)op);
                write(packet);
                content = packet.CloneBytes();
                if (sendToClient != null)
                {
                    // One send per player: a player who left in the middle of the match only loses their own copy.
                    recipients.Clear();
                    if (Server.clients != null)
                        foreach (KeyValuePair<int, Client> entry in Server.clients)
                            if (entry.Key != me && entry.Value != null && entry.Value.player != null) recipients.Add(entry.Key);
                    foreach (int client in recipients) Send(client, op, packet);
                }
                else if (sendToOthers != null)
                {
                    try { sendToOthers(me, packet); }
                    catch (Exception e) { Log.Limited("Send " + op, "Sending " + op + " failed: " + e.Message, true); }
                }
            }
            DispatchLocal(clientHandlers, me, content);
        }

        /// <summary>Host only: sends the message to one player. Returns false if it could not be sent.</summary>
        public static bool SendTo(int clientId, NetOp op, Action<Packet> write)
        {
            if (!LocalClient.serverOwner || LocalClient.instance == null || write == null) return false;
            using (var packet = new Packet(ToClientPacket))
            {
                packet.Write((int)op);
                write(packet);
                if (clientId == MyId)
                {
                    DispatchLocal(clientHandlers, clientId, packet.CloneBytes());
                    return true;
                }
                if (PlayerOf(clientId) == null || sendToClient == null) return false;
                return Send(clientId, op, packet);
            }
        }

        /// <summary>
        /// Host only: shows a plain system line in one player's chat through the game's own chat message (packet
        /// <see cref="GameChatPacket"/>), so even players without this mod see it. The game sends chat on the unreliable
        /// channel; this goes on the reliable one, so the line is never lost. On the host itself it is appended directly.
        /// </summary>
        public static bool SendChatLine(int clientId, string text)
        {
            if (!LocalClient.serverOwner || LocalClient.instance == null || string.IsNullOrEmpty(text)) return false;
            if (clientId == MyId)
            {
                if (ChatBox.Instance == null) return false;
                ChatBox.Instance.AppendMessage(-1, text, "");
                return true;
            }
            if (PlayerOf(clientId) == null || sendToClient == null) return false;
            using (var packet = new Packet(GameChatPacket))
            {
                packet.Write(-1);       // from: the server
                packet.Write("");       // no user name
                packet.Write(text);
                try
                {
                    sendToClient(clientId, packet);
                    return true;
                }
                catch (Exception e)
                {
                    Log.Limited("Chat line", "Chat line to player " + clientId + " failed: " + e.Message, true);
                    return false;
                }
            }
        }

        /// <summary>The game's server-to-client chat packet id (ServerSend.SendChatMessage).</summary>
        public const int GameChatPacket = 40;

        private static bool Send(int clientId, NetOp op, Packet packet)
        {
            // The game copies the packet before adding the length, so the same packet can go to several players.
            try
            {
                sendToClient(clientId, packet);
                return true;
            }
            catch (Exception e)
            {
                Log.Limited("Send " + op, "Sending " + op + " to player " + clientId + " failed: " + e.Message, true);
                return false;
            }
        }

        /// <summary>Asks the host to do something. On the host itself the request is handled directly.</summary>
        public static void Request(NetOp op, Action<Packet> write)
        {
            if (LocalClient.instance == null || write == null) return;
            using (var packet = new Packet(ToServerPacket))
            {
                packet.Write((int)op);
                write(packet);
                if (LocalClient.serverOwner)
                {
                    DispatchLocal(hostHandlers, MyId, packet.CloneBytes());
                    return;
                }
                if (sendToServer == null) return;
                try { sendToServer(packet); }
                catch (Exception e) { Log.Limited("Request " + op, "Request " + op + " could not be sent: " + e.Message, true); }
            }
        }

        // ---------------------------------------------------------------- handshake

        /// <summary>Called every frame: each game announces itself to the host once per match, as soon as it is playing.</summary>
        public static void Tick()
        {
            if (helloSent || !Session.InGame || LocalClient.instance == null) return;
            helloSent = true;
            Request(NetOp.Hello, p =>
            {
                p.Write(Protocol);
                p.Write(AscendantPlugin.Version);
            });
        }

        private static void ReceiveHello(int sender, Packet packet)
        {
            int protocol = NetRead.Int(packet, 1, 1000, "protocol");
            string version = NetRead.Text(packet, 32, "version");
            Player player = PlayerOf(sender);
            peers[sender] = new Peer { Player = player, Protocol = protocol, Version = version };
            if (sender != MyId)
            {
                string name = player != null ? player.username : "Player " + sender;
                Log.Info(name + " joined with Muck Ascendant " + version + " (protocol " + protocol + ").");
                if (version != AscendantPlugin.Version)
                    Log.Warn(name + " uses Muck Ascendant " + version + ", the host " + AscendantPlugin.Version + ". Everyone should use the same version.");
            }
            if (PeerReady == null) return;
            foreach (Delegate step in PeerReady.GetInvocationList())
            {
                var handler = (Action<int, int>)step;
                Log.Guard("Peer ready -> " + handler.Method.DeclaringType?.Name, () => handler(sender, protocol));
            }
        }

        // ---------------------------------------------------------------- receiving

        private static void DispatchLocal(Dictionary<NetOp, Handler> handlers, int sender, byte[] content)
        {
            using (var local = new Packet(content))
            {
                local.ReadInt();        // packet id
                Dispatch(handlers, sender, local);
            }
        }

        // A malformed or unexpected message must never break the game's own packet loop.
        private static void Dispatch(Dictionary<NetOp, Handler> handlers, int sender, Packet packet)
        {
            NetOp op = 0;
            try
            {
                if (!NetRead.Has(packet, 4)) throw new NetFormatException("empty message");
                op = (NetOp)packet.ReadInt();
                Handler handler;
                if (!handlers.TryGetValue(op, out handler))
                {
                    Rejected++;
                    Log.Limited("Unknown " + (int)op, "Unknown mod message " + (int)op + " (different mod version in the lobby?)", false);
                    return;
                }
                if (handlers == hostHandlers && !Accept(sender, op)) return;
                handler(sender, packet);
                Received++;
            }
            catch (NetFormatException e)
            {
                Rejected++;
                Log.Limited("Rejected " + op, "Mod message " + op + " from " + Describe(sender) + " rejected: " + e.Message, false);
            }
            catch (Exception e)
            {
                Failed++;
                Log.Limited("Failed " + op, "Mod message " + op + " from " + Describe(sender) + " failed: " + e, true);
            }
        }

        private static string Describe(int sender) { return sender < 0 ? "the host" : "player " + sender; }

        // Requests only count from connected players, and each kind only at a sensible rate.
        private static bool Accept(int sender, NetOp op)
        {
            if (sender == MyId) return true;
            if (PlayerOf(sender) == null)
            {
                Rejected++;
                Log.Limited("Stranger " + op, "Mod message " + op + " from player " + sender + " ignored: not connected.", false);
                return false;
            }
            float rate, burst;
            Limit(op, out rate, out burst);
            float now = Time.unscaledTime;
            int key = sender * 64 + (int)op;
            Bucket bucket;
            if (!buckets.TryGetValue(key, out bucket)) buckets[key] = bucket = new Bucket { Tokens = burst, Stamp = now };
            bucket.Tokens = Mathf.Min(burst, bucket.Tokens + Mathf.Max(0f, now - bucket.Stamp) * rate);
            bucket.Stamp = now;
            if (bucket.Tokens >= 1f)
            {
                bucket.Tokens -= 1f;
                return true;
            }
            Rejected++;
            Log.Limited("Flood " + op, "Player " + sender + " sends " + op + " too often; extra messages are dropped.", false);
            return false;
        }

        // Messages per second and burst size per player. Effects are frequent (every Scepter shot, every chain jump);
        // the rest is a few per minute at most.
        private static void Limit(NetOp op, out float rate, out float burst)
        {
            switch (op)
            {
                case NetOp.PlayerFx: rate = 60f; burst = 120f; return;
                case NetOp.ChestPick: rate = 4f; burst = 12f; return;
                case NetOp.RequestCharm: rate = 2f; burst = 4f; return;
                case NetOp.SnapshotChunk: rate = 40f; burst = 80f; return;
                case NetOp.PostGameChoice: rate = 2f; burst = 4f; return;
                case NetOp.SyncPing: rate = 3f; burst = 6f; return;
                case NetOp.SyncRequest: rate = 0.2f; burst = 2f; return;
                case NetOp.BlockState: rate = 12f; burst = 24f; return;
                case NetOp.Parry: rate = 8f; burst = 16f; return;
                case NetOp.OpChestOpen: rate = 4f; burst = 8f; return;
                default: rate = 1f; burst = 4f; return;
            }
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

    /// <summary>Drives the per-frame part of <see cref="ModNet"/> (the handshake).</summary>
    public sealed class ModNetDriver : MonoBehaviour
    {
        private void Update() { ModNet.Tick(); }
    }
}
