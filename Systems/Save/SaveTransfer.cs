using System;
using System.Collections.Generic;
using System.Text;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Systems.Save
{
    /// <summary>What a save transfer carries. Values are part of the protocol: append only.</summary>
    public enum TransferKind
    {
        PlayerSnapshot = 1,     // player -> host
        WorldSync = 2,          // host -> player
        PlayerRestore = 3,      // host -> player
        MobHealth = 4           // host -> player
    }

    /// <summary>
    /// Sends JSON documents that are too large for one network message: the text is cut into chunks that travel as
    /// <see cref="NetOp.SnapshotChunk"/> (to the host) or <see cref="NetOp.RestoreChunk"/> (to a player) and are put
    /// together again on arrival. Every chunk is checked like any other mod message; an incomplete transfer expires.
    /// </summary>
    public static class SaveTransfer
    {
        public const int ChunkSize = 16 * 1024;
        public const int MaxChunks = 64;           // 1 MB per document
        private const float ExpireSeconds = 30f;
        private const int MaxOpenPerSender = 4;

        private sealed class Incoming
        {
            public TransferKind Kind;
            public byte[][] Parts;
            public int Received;
            public float Started;
        }

        private static readonly Dictionary<long, Incoming> incoming = new Dictionary<long, Incoming>();
        private static readonly List<long> expired = new List<long>();
        private static int nextTransfer = 1;

        /// <summary>Host: a complete document from a player (sender id, kind, text).</summary>
        public static event Action<int, TransferKind, string> ReceivedByHost;

        /// <summary>Player: a complete document from the host.</summary>
        public static event Action<TransferKind, string> ReceivedByPlayer;

        public static void Init()
        {
            ModNet.OnHost(NetOp.SnapshotChunk, (sender, packet) => Receive(sender, packet, true));
            ModNet.OnClient(NetOp.RestoreChunk, (sender, packet) => Receive(sender, packet, false));
            Session.Ended += incoming.Clear;
            Session.Starting += incoming.Clear;
        }

        private static List<byte[]> Split(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
            var parts = new List<byte[]>();
            for (int offset = 0; offset < bytes.Length || parts.Count == 0; offset += ChunkSize)
            {
                int length = Mathf.Min(ChunkSize, bytes.Length - offset);
                var part = new byte[Mathf.Max(0, length)];
                if (length > 0) Buffer.BlockCopy(bytes, offset, part, 0, length);
                parts.Add(part);
            }
            return parts;
        }

        private static void WriteChunk(Packet packet, int transfer, TransferKind kind, int index, int count, byte[] part)
        {
            packet.Write(transfer);
            packet.Write((int)kind);
            packet.Write(index);
            packet.Write(count);
            packet.Write(part.Length);
            packet.Write(part);
        }

        /// <summary>Player: sends a document to the host. False if it is too large.</summary>
        public static bool SendToHost(TransferKind kind, string text)
        {
            List<byte[]> parts = Split(text);
            if (parts.Count > MaxChunks)
            {
                Log.Error("Save transfer " + kind + " is too large (" + parts.Count + " chunks).");
                return false;
            }
            int transfer = nextTransfer++;
            for (int i = 0; i < parts.Count; i++)
            {
                int index = i;
                ModNet.Request(NetOp.SnapshotChunk, p => WriteChunk(p, transfer, kind, index, parts.Count, parts[index]));
            }
            return true;
        }

        /// <summary>Host: sends a document to one player. False if it could not be sent.</summary>
        public static bool SendToPlayer(int clientId, TransferKind kind, string text)
        {
            List<byte[]> parts = Split(text);
            if (parts.Count > MaxChunks)
            {
                Log.Error("Save transfer " + kind + " to player " + clientId + " is too large (" + parts.Count + " chunks).");
                return false;
            }
            int transfer = nextTransfer++;
            for (int i = 0; i < parts.Count; i++)
            {
                int index = i;
                if (!ModNet.SendTo(clientId, NetOp.RestoreChunk, p => WriteChunk(p, transfer, kind, index, parts.Count, parts[index]))) return false;
            }
            return true;
        }

        private static void Receive(int sender, Packet packet, bool atHost)
        {
            int transfer = NetRead.Int(packet, 1, int.MaxValue, "transfer");
            var kind = NetRead.Enum<TransferKind>(packet, "kind");
            // Same order as WriteChunk: the chunk's number, then how many there are.
            int index = NetRead.Int(packet, 0, MaxChunks - 1, "chunk");
            int count = NetRead.Int(packet, index + 1, MaxChunks, "chunk count");
            int length = NetRead.Int(packet, 0, ChunkSize, "chunk length");
            if (!NetRead.Has(packet, length)) throw new NetFormatException("chunk is shorter than announced");
            byte[] part = packet.ReadBytes(length);
            bool playerKind = kind == TransferKind.PlayerSnapshot;
            if (playerKind != atHost) throw new NetFormatException("transfer " + kind + " in the wrong direction");

            ExpireOld();
            long key = ((long)(sender + 1) << 32) | (uint)transfer;
            Incoming open;
            if (!incoming.TryGetValue(key, out open))
            {
                int fromSender = 0;
                foreach (long existing in incoming.Keys) if ((existing >> 32) == sender + 1) fromSender++;
                if (fromSender >= MaxOpenPerSender) throw new NetFormatException("too many open transfers");
                open = new Incoming { Kind = kind, Parts = new byte[count][], Started = Time.unscaledTime };
                incoming[key] = open;
            }
            if (open.Kind != kind || open.Parts.Length != count) throw new NetFormatException("transfer changed its shape");
            if (open.Parts[index] == null) open.Received++;
            open.Parts[index] = part;
            if (open.Received < count) return;

            incoming.Remove(key);
            int total = 0;
            foreach (byte[] piece in open.Parts) total += piece.Length;
            var all = new byte[total];
            int offset = 0;
            foreach (byte[] piece in open.Parts)
            {
                Buffer.BlockCopy(piece, 0, all, offset, piece.Length);
                offset += piece.Length;
            }
            string text = Encoding.UTF8.GetString(all);
            if (atHost)
            {
                if (ReceivedByHost != null) ReceivedByHost(sender, kind, text);
            }
            else if (ReceivedByPlayer != null) ReceivedByPlayer(kind, text);
        }

        private static void ExpireOld()
        {
            expired.Clear();
            foreach (KeyValuePair<long, Incoming> entry in incoming)
                if (Time.unscaledTime - entry.Value.Started > ExpireSeconds) expired.Add(entry.Key);
            foreach (long key in expired) incoming.Remove(key);
        }
    }
}
