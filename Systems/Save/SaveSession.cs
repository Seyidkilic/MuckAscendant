using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.UI;
using MuckAscendant.WorldGen;
using UnityEngine;

namespace MuckAscendant.Systems.Save
{
    /// <summary>
    /// Runs saving and loading for one match.
    /// <para>Saving (host): every player is asked for their own state, the host adds the world and its systems, and
    /// the file is written atomically. Players that do not answer in time keep their last known state.</para>
    /// <para>Loading (host): the island is generated from the saved seed as usual, then restored in three stages:
    /// the world (clock, harvested objects, buildings, storage, ship, mod systems) and the host's own player; then each
    /// player as soon as their game announces itself; finally items on the ground, monsters and battle shrines, once
    /// everybody is in. A short grace period without damage follows.</para>
    /// </summary>
    public sealed class SaveSession : MonoBehaviour
    {
        private enum Phase { None, World, Players, Living, Done }

        private sealed class RosterEntry
        {
            public JsonObject Record;
            public int Client = -1;
            public Player Player;
            public bool Fresh;
            public bool Restored;
        }

        private sealed class OwedChoice
        {
            public int Client;
            public Player Player;
            public int Count;
            public Vector3 Position;
        }

        private const int RestoreDone = 1, RestoreFailed = 2;
        private const float WaitForPlayersSeconds = 12f;
        private const float ClientRestoreTimeout = 25f;
        private const float AutoSaveDelay = 3f;

        public static SaveSession Instance { get; private set; }

        // ---------------------------------------------------------------- chosen in the menu (host)

        /// <summary>Slot chosen with Continue; the next match this game hosts resumes it.</summary>
        public static string PendingSlot { get; private set; }
        public static JsonObject PendingDoc { get; private set; }

        public static int PendingDay
        {
            get { return PendingDoc != null && PendingDoc.Obj("meta") != null ? PendingDoc.Obj("meta").Int("day", 0) : 0; }
        }

        // ---------------------------------------------------------------- this match

        /// <summary>Slot this match saves into, null until the first save of a new match.</summary>
        public static string ActiveSlot { get; private set; }

        private static JsonObject loaded;           // the save this match was resumed from (host)
        private static JsonObject lastDocument;     // the save this match last wrote or loaded (keeps unknown data)
        private static bool slotLocked;             // the saved world did not match: never overwrite that slot
        private static Phase phase;
        private static readonly List<RosterEntry> roster = new List<RosterEntry>();
        private static readonly List<int> queuedPeers = new List<int>();
        private static readonly Dictionary<int, int> peerProtocols = new Dictionary<int, int>();
        private static readonly List<OwedChoice> owed = new List<OwedChoice>();
        private static float graceUntil;
        private static bool saving;
        private static int requestId;
        private static readonly HashSet<int> awaiting = new HashSet<int>();
        private static float autoSaveAt = -1f;

        // player side
        private static bool resumedMatch;       // the lobby announced a loaded save
        private static bool hostSupportsSaves;  // the lobby data or a save message from the host says so
        private static bool localReady;         // own state restored (or nothing to restore): snapshots may be sent
        private static bool clientRestoring;
        private static float clientRestoreDeadline = -1f;
        private float nextPush;

        /// <summary>True while a resumed match is still being put back together on this machine.</summary>
        public static bool Restoring
        {
            get
            {
                if (Session.IsHost) return loaded != null && phase != Phase.Done;
                return clientRestoring;
            }
        }

        /// <summary>Players take no damage while restoring and during the grace period after it.</summary>
        public static bool Protected { get { return Restoring || Time.unscaledTime < graceUntil; } }

        public static bool IsSaving { get { return saving; } }

        public static void Init()
        {
            Session.Starting += OnStarting;
            Session.Ended += OnEnded;
            ModNet.PeerReady += OnPeerReady;
            ModNet.OnClient(NetOp.SnapshotRequest, ReceiveSnapshotRequest);
            ModNet.OnClient(NetOp.RestoreState, ReceiveRestoreState);
            SaveTransfer.ReceivedByHost += ReceivedByHost;
            SaveTransfer.ReceivedByPlayer += ReceivedByPlayer;
        }

        private void Awake() { Instance = this; }

        // ---------------------------------------------------------------- menu

        /// <summary>Chooses a slot to resume in the next hosted match. False (with the reason) if it cannot be loaded.</summary>
        public static bool SelectForLoad(string id, out string problem)
        {
            JsonObject document = SaveStore.Read(id, out problem);
            if (document == null) return false;
            PendingSlot = id;
            PendingDoc = document;
            Log.Info("Save " + id + " selected (day " + PendingDay + ").");
            return true;
        }

        public static void CancelPending()
        {
            if (PendingDoc == null) return;
            PendingSlot = null;
            PendingDoc = null;
            Log.Info("Loading a save was cancelled.");
        }

        // ---------------------------------------------------------------- match lifecycle

        private static void OnStarting()
        {
            ResetMatch();
            if (LocalClient.serverOwner)
            {
                if (PendingDoc != null)
                {
                    loaded = lastDocument = PendingDoc;
                    ActiveSlot = PendingSlot;
                    LoadRoster(loaded);
                    Log.Info("Resuming save " + ActiveSlot + ".");
                }
                PendingSlot = null;
                PendingDoc = null;
                hostSupportsSaves = true;
                WorldCode.BeginMatch(true, loaded);
            }
            else
            {
                // A player who picked a slot and then joined somebody else's lobby does not keep that choice.
                PendingSlot = null;
                PendingDoc = null;
                resumedMatch = !string.IsNullOrEmpty(SaveLobby.Get(SaveLobby.SaveKey));
                int protocol;
                hostSupportsSaves = int.TryParse(SaveLobby.Get(SaveLobby.ProtocolKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out protocol)
                    && protocol >= ModNet.SaveProtocol;
                clientRestoring = resumedMatch && hostSupportsSaves;
                localReady = !clientRestoring;
                WorldCode.BeginMatch(false, null);
            }
            float boss, battle, chest;
            if (SaveLobby.TryWorldGen(out boss, out battle, out chest)) WorldGenSettings.Set(boss, battle, chest);
        }

        private static void OnEnded()
        {
            ResetMatch();
            ActiveSlot = null;
        }

        private static void ResetMatch()
        {
            if (Instance != null) Instance.StopAllCoroutines();
            loaded = null;
            lastDocument = null;
            slotLocked = false;
            phase = Phase.None;
            roster.Clear();
            queuedPeers.Clear();
            peerProtocols.Clear();
            owed.Clear();
            graceUntil = 0f;
            saving = false;
            awaiting.Clear();
            autoSaveAt = -1f;
            resumedMatch = false;
            hostSupportsSaves = false;
            localReady = true;
            clientRestoring = false;
            clientRestoreDeadline = -1f;
            WorldState.ClearPending();
        }

        private void Update()
        {
            WorldState.TickMobHealth();
            if (!Session.InGame) return;
            float now = Time.unscaledTime;

            if (Session.IsHost)
            {
                if (loaded != null && phase == Phase.None && WorldState.GenerationEnd >= 0) StartCoroutine(RestoreWorld());
                if (phase == Phase.Done || loaded == null) OfferOwedChoices();
                if (autoSaveAt > 0f && now >= autoSaveAt)
                {
                    autoSaveAt = -1f;
                    string reason = BlockedReason(false);
                    if (reason == null) StartCoroutine(SaveRoutine(false, false));
                    else Log.Info("Auto-save skipped: " + reason + ".");
                }
                return;
            }

            if (clientRestoring)
            {
                if (clientRestoreDeadline < 0f) clientRestoreDeadline = now + ClientRestoreTimeout;
                else if (now >= clientRestoreDeadline)
                {
                    Log.Warn("The host did not finish restoring the saved world in time; playing on.");
                    clientRestoring = false;
                    localReady = true;
                }
            }
            if (localReady && hostSupportsSaves && now >= nextPush)
            {
                if (nextPush > 0f) PushSnapshot();
                nextPush = now + ModConfig.SnapshotPushSeconds.Value;
            }
        }

        // ---------------------------------------------------------------- roster

        private static void LoadRoster(JsonObject document)
        {
            roster.Clear();
            JsonArray players = document.Arr("players");
            if (players == null) return;
            foreach (JsonNode node in players.Items)
            {
                JsonObject record = node as JsonObject;
                if (record != null) roster.Add(new RosterEntry { Record = record });
            }
        }

        private static bool Connected(RosterEntry entry)
        {
            return entry.Client >= 0 && entry.Player != null && ModNet.PlayerOf(entry.Client) == entry.Player;
        }

        private static RosterEntry EntryOf(int client)
        {
            Player player = ModNet.PlayerOf(client);
            if (player == null) return null;
            foreach (RosterEntry entry in roster) if (entry.Client == client && entry.Player == player) return entry;
            return null;
        }

        private static string SteamIdOf(Player player)
        {
            ulong value = player != null ? player.steamId.Value : 0UL;
            return value != 0UL ? value.ToString(CultureInfo.InvariantCulture) : "";
        }

        /// <summary>
        /// Finds the saved record of a player: by Steam id when it is unique on both sides, otherwise by name. A player
        /// with no record starts fresh and gets a new one.
        /// </summary>
        private static RosterEntry Claim(int client)
        {
            RosterEntry existing = EntryOf(client);
            if (existing != null) return existing;
            Player player = ModNet.PlayerOf(client);
            if (player == null) return null;
            string steamId = SteamIdOf(player);

            RosterEntry match = null;
            if (steamId.Length > 0)
            {
                int connectedSame = 0;
                if (Server.clients != null)
                    foreach (Client other in Server.clients.Values)
                        if (other != null && other.player != null && SteamIdOf(other.player) == steamId) connectedSame++;
                int savedSame = 0;
                RosterEntry candidate = null;
                foreach (RosterEntry entry in roster)
                {
                    if (entry.Record.Str("steamId", "") != steamId) continue;
                    savedSame++;
                    if (!Connected(entry)) candidate = entry;
                }
                if (connectedSame == 1 && savedSame == 1) match = candidate;
            }
            if (match == null)
            {
                string name = player.username ?? "";
                foreach (RosterEntry entry in roster)
                {
                    if (Connected(entry) || !string.Equals(entry.Record.Str("name", ""), name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (match == null || entry.Record.Str("steamId", "") == steamId) match = entry;
                }
            }
            if (match == null)
            {
                match = new RosterEntry { Record = new JsonObject(), Fresh = true };
                roster.Add(match);
            }
            match.Client = client;
            match.Player = player;
            // Identity is always the host's view of the player, never what a file or a player claims.
            match.Record.Set("steamId", steamId);
            match.Record.Set("name", Sanitize(player.username, "Player"));
            return match;
        }

        // ---------------------------------------------------------------- host: restore

        private static void OnPeerReady(int client, int protocol)
        {
            if (!Session.IsHost) return;
            peerProtocols[client] = protocol;
            if (LocalClient.instance != null && client == LocalClient.instance.myId)
            {
                if (loaded == null)
                {
                    RosterEntry own = Claim(client);
                    if (own != null) own.Restored = true;
                }
                return;
            }
            if (loaded != null && (phase == Phase.None || phase == Phase.World))
            {
                if (!queuedPeers.Contains(client)) queuedPeers.Add(client);
                return;
            }
            RestorePlayer(client, protocol);
        }

        private static void RestorePlayer(int client, int protocol)
        {
            RosterEntry entry = Claim(client);
            if (entry == null) return;
            if (loaded == null)
            {
                entry.Restored = true;
                return;
            }
            if (slotLocked)
            {
                entry.Restored = true;
                if (protocol >= ModNet.SaveProtocol) SendRestoreState(client, RestoreFailed);
                return;
            }
            if (protocol < ModNet.SaveProtocol)
            {
                entry.Restored = true;
                LocalNotice(entry.Player.username + " uses an older Muck Ascendant; their saved state was not restored.");
                return;
            }

            SaveTransfer.SendToPlayer(client, TransferKind.WorldSync, Json.Write(WorldState.CaptureSync(phase == Phase.Done), false));
            // A record without an inventory was written when the player's state never reached the host. Sending it would
            // empty the player's inventory, so they are treated like a new player and keep what they have.
            bool unknown = entry.Fresh || !PlayerState.HasInventory(entry.Record);
            if (unknown && !entry.Fresh) Log.Warn("The save holds no items for " + entry.Player.username + "; their own progress file is used.");
            JsonObject restore = unknown ? new JsonObject().Set("fresh", true) : entry.Record;
            SaveTransfer.SendToPlayer(client, TransferKind.PlayerRestore, Json.Write(restore, false));
            if (!entry.Fresh)
            {
                int[] counts = unknown ? null : PlayerState.HostPowerupCounts(entry.Record);
                if (counts != null) entry.Player.powerups = counts;
                PlayerState.ApplyStats(entry.Player, entry.Record.Obj("stats"));
                QueueOwed(entry);
            }
            SaveHooks.RaisePlayerRestored(client);
            if (phase == Phase.Done) SendRestoreState(client, RestoreDone);
            entry.Restored = true;
            Log.Info("Restored " + entry.Player.username + (entry.Fresh ? " (new to this save, starts fresh)." : "."));
        }

        private static void QueueOwed(RosterEntry entry)
        {
            int count = Mathf.Clamp(entry.Record.Int("owed", 0), 0, 4);
            if (count == 0) return;
            Vector3 position;
            if (!SaveKeys.ReadVector(entry.Record.Arr("pos"), out position)) position = entry.Player.pos;
            owed.Add(new OwedChoice { Client = entry.Client, Player = entry.Player, Count = count, Position = position });
        }

        private static void OfferOwedChoices()
        {
            if (owed.Count == 0) return;
            var ready = owed.ToArray();
            owed.Clear();
            foreach (OwedChoice choice in ready)
                if (ModNet.PlayerOf(choice.Client) == choice.Player)
                    Log.Guard("Owed chest choices", () => ChestChoices.OfferFresh(choice.Client, choice.Count, choice.Position));
        }

        private IEnumerator RestoreWorld()
        {
            phase = Phase.World;
            JsonObject document = loaded;
            string mismatch = WorldState.CompareFingerprint(document.Obj("worldGen"));
            if (mismatch != null)
            {
                slotLocked = true;
                phase = Phase.Done;
                Log.Error("The saved world does not match the generated one (" + mismatch + "). Nothing was restored and this slot will not be overwritten.");
                Banners.Local("Save Not Restored", "The island generated differently. Saving to this slot is disabled.", new Color(1f, 0.35f, 0.3f), 8f);
                ModNet.Broadcast(NetOp.RestoreState, p => { p.Write(RestoreFailed); p.Write(0f); });
                WorldCode.AnnounceToAll();
                yield break;
            }

            JsonObject world = document.Obj("world") ?? new JsonObject();
            var quarantine = world.Arr("quarantine") ?? new JsonArray();
            Log.Guard("Restore clock", () => WorldState.ApplyClock(world.Obj("clock"), true));
            Log.Guard("Restore removed objects", () => WorldState.ApplyRemoved(world.Arr("removed")));
            Log.Guard("Restore damaged objects", () => WorldState.ApplyDamaged(world.Arr("damaged")));
            Dictionary<int, int> buildIds = new Dictionary<int, int>();
            Log.Guard("Restore buildings", () => buildIds = WorldState.ApplyBuilds(world.Arr("builds"), true, quarantine));
            // Storage and furnaces set themselves up in Start(), one frame after they were built.
            yield return null;
            yield return null;
            Log.Guard("Restore storage", () => WorldState.ApplyChests(world.Arr("chests"), buildIds, quarantine));
            Log.Guard("Restore ship", () => WorldState.ApplyBoat(world.Obj("boat")));
            if (quarantine.Count > 0)
            {
                world.Set("quarantine", quarantine);
                Log.Warn("Restore: " + quarantine.Count + " saved entries refer to content this version does not know; they are kept in the file.");
            }
            SaveHooks.RestoreAll(document.Obj("ascendant"));
            SaveHooks.RestoreExtensions(document.Obj("extensions"));

            if (LocalClient.instance != null)
            {
                RosterEntry own = Claim(LocalClient.instance.myId);
                if (own != null)
                {
                    if (!own.Fresh)
                    {
                        PlayerState.ApplyLocal(own.Record);
                        int[] counts = PlayerState.HostPowerupCounts(own.Record);
                        if (counts != null) own.Player.powerups = counts;
                        PlayerState.ApplyStats(own.Player, own.Record.Obj("stats"));
                        QueueOwed(own);
                    }
                    own.Restored = true;
                }
            }

            phase = Phase.Players;
            foreach (int client in queuedPeers.ToArray())
            {
                int protocol;
                peerProtocols.TryGetValue(client, out protocol);
                Log.Guard("Restore player " + client, () => RestorePlayer(client, protocol));
            }
            queuedPeers.Clear();

            float until = Time.unscaledTime + WaitForPlayersSeconds;
            while (Time.unscaledTime < until && !EveryoneRestored()) yield return null;

            phase = Phase.Living;
            var health = new List<JsonArray>();
            Dictionary<int, int> mobIds = new Dictionary<int, int>();
            Log.Guard("Restore items and monsters", () => mobIds = WorldState.SpawnLiving(world, health));
            SaveHooks.RaiseMobsRestored(mobIds);
            JsonArray list = health.Count > 0 ? health[0] : new JsonArray();
            WorldState.QueueMobHealth(list);
            string mobHealth = Json.Write(new JsonObject().Set("list", list), false);
            foreach (RosterEntry entry in roster)
            {
                if (!Connected(entry) || entry.Client == LocalClient.instance.myId) continue;
                int protocol;
                if (peerProtocols.TryGetValue(entry.Client, out protocol) && protocol >= ModNet.SaveProtocol)
                    SaveTransfer.SendToPlayer(entry.Client, TransferKind.MobHealth, mobHealth);
            }
            yield return new WaitForSecondsRealtime(1f);

            phase = Phase.Done;
            float grace = ModConfig.RestoreGraceSeconds.Value;
            ModNet.Broadcast(NetOp.RestoreState, p => { p.Write(RestoreDone); p.Write(grace); });
            Banners.Local("World Restored", "Day " + Session.Day, new Color(0.5f, 0.95f, 1f), 4f);
            WorldCode.AnnounceToAll();
            Log.Info("Save " + ActiveSlot + " restored: day " + Session.Day + ", " + mobIds.Count + " monsters.");
        }

        private static bool EveryoneRestored()
        {
            if (Server.clients == null) return true;
            int me = LocalClient.instance != null ? LocalClient.instance.myId : -1;
            foreach (KeyValuePair<int, Client> entry in Server.clients)
            {
                if (entry.Key == me || entry.Value == null || entry.Value.player == null) continue;
                RosterEntry known = EntryOf(entry.Key);
                if (known == null || !known.Restored) return false;
            }
            return true;
        }

        private static void SendRestoreState(int client, int state)
        {
            float grace = ModConfig.RestoreGraceSeconds.Value;
            ModNet.SendTo(client, NetOp.RestoreState, p => { p.Write(state); p.Write(grace); });
        }

        // ---------------------------------------------------------------- player: restore

        private static void ReceiveRestoreState(int sender, Packet packet)
        {
            int state = NetRead.Int(packet, RestoreDone, RestoreFailed, "restore state");
            float grace = NetRead.Float(packet, 0f, 30f, "grace");
            graceUntil = Time.unscaledTime + grace;
            if (Session.IsHost) return;
            hostSupportsSaves = true;
            clientRestoring = false;
            localReady = true;
            if (state == RestoreFailed) Banners.Local("Save Not Restored", "The host could not restore the saved world.", new Color(1f, 0.35f, 0.3f), 6f);
            else Banners.Local("World Restored", "Day " + Session.Day, new Color(0.5f, 0.95f, 1f), 4f);
        }

        private static void ReceivedByPlayer(TransferKind kind, string text)
        {
            if (Session.IsHost) return;
            hostSupportsSaves = true;
            JsonObject document = Json.ParseObject(text);
            switch (kind)
            {
                case TransferKind.WorldSync:
                    WorldState.ApplySync(document);
                    if (Instance != null) Instance.StartCoroutine(ApplyContentsLater(document));
                    else WorldState.ApplySyncContents(document);
                    break;
                case TransferKind.PlayerRestore:
                    // The player's own file is newer than the host's save: if it was applied already, its items stay.
                    if (!document.Bool("fresh", false) && PlayerState.HasInventory(document)) PlayerState.ApplyLocal(document, !ClientSaves.RestoredFromFile);
                    localReady = true;
                    break;
                case TransferKind.MobHealth:
                    WorldState.QueueMobHealth(document.Arr("list"));
                    break;
            }
        }

        private static IEnumerator ApplyContentsLater(JsonObject world)
        {
            yield return null;
            yield return null;
            WorldState.ApplySyncContents(world);
        }

        // ---------------------------------------------------------------- snapshots

        private static void ReceiveSnapshotRequest(int sender, Packet packet)
        {
            NetRead.Int(packet, 0, int.MaxValue, "request");
            if (Session.IsHost) return;
            // The request itself proves that the host saves, even when Steam's lobby data could not be read.
            hostSupportsSaves = true;
            if (!localReady || !Session.InGame) return;
            PushSnapshot();
            ClientSaves.OnWorldSaved();
        }

        /// <summary>
        /// Player: sends the own state to the host (on request, every few minutes, and when leaving). After the local
        /// progress file was restored (<paramref name="localRestore"/>) the host also takes over the restored powerups.
        /// </summary>
        public static void PushSnapshot(bool localRestore = false)
        {
            if (Session.IsHost || !hostSupportsSaves || !localReady) return;
            JsonObject record = PlayerState.CaptureLocal();
            if (record == null) return;
            if (localRestore) record.Set("localRestore", true);
            SaveTransfer.SendToHost(TransferKind.PlayerSnapshot, Json.Write(record, false));
        }

        private static void ReceivedByHost(int sender, TransferKind kind, string text)
        {
            if (kind != TransferKind.PlayerSnapshot || !Session.IsHost) return;
            RosterEntry entry = EntryOf(sender);
            if (entry == null || !entry.Restored)
            {
                Log.Debug("Player state from " + sender + " ignored: that player has not been restored yet.");
                return;
            }
            JsonObject snapshot = Json.ParseObject(text);
            bool localRestore = snapshot.Bool("localRestore", false);
            foreach (string identity in new[] { "steamId", "name", "stats", "owed", "lastSeenUtc", "localRestore" }) snapshot.Remove(identity);
            JsonArray quarantine = entry.Record.Arr("quarantine");
            if (quarantine != null) snapshot.Set("quarantine", quarantine);
            snapshot.Set("steamId", SteamIdOf(entry.Player));
            snapshot.Set("name", Sanitize(entry.Player.username, "Player"));
            entry.Record = snapshot;
            entry.Fresh = false;
            awaiting.Remove(sender);
            if (localRestore)
            {
                // The player restored their own progress file: the host's per-player powerup count follows it.
                int[] counts = PlayerState.HostPowerupCounts(snapshot);
                if (counts != null) entry.Player.powerups = counts;
                Log.Info(entry.Player.username + " restored their saved progress for world code " + (WorldCode.Active ?? "-") + ".");
            }
        }

        // ---------------------------------------------------------------- saving

        /// <summary>Why the match cannot be saved right now, or null.</summary>
        public static string BlockedReason(bool manual)
        {
            if (!Session.IsHost) return "Only the host can save";
            if (!Session.InGame) return "Not in a match";
            if (saving) return "Already saving";
            if (Restoring) return "The world is still being restored";
            if (slotLocked) return "This save does not match the generated world";
            if (GameManager.state == GameManager.GameState.GameOver) return "The match is over";
            if (GameManager.gameSettings != null && GameManager.gameSettings.gameMode == GameSettings.GameMode.Versus) return "Versus matches cannot be saved";
            if (Boat.Instance != null && Boat.Instance.status == Boat.BoatStatus.LeftIsland || PostGame.EndlessMode.Phase != PostGame.VoyagePhase.Ashore)
                return "The ship has left the island";
            if (ActiveSlot == null && SaveStore.Count() >= ModConfig.MaxSaveSlots.Value)
                return "All " + ModConfig.MaxSaveSlots.Value + " save slots are used; delete one under Continue";
            return null;
        }

        /// <summary>Host: saves the match (and leaves it afterwards when <paramref name="quit"/>). Returns why it cannot, or null.</summary>
        public static string RequestSave(bool quit)
        {
            string reason = BlockedReason(true);
            if (reason != null || Instance == null) return reason ?? "Saving is not available";
            Instance.StartCoroutine(Instance.SaveRoutine(true, quit));
            return null;
        }

        private IEnumerator SaveRoutine(bool manual, bool quit)
        {
            saving = true;
            int request = ++requestId;
            awaiting.Clear();
            int me = LocalClient.instance.myId;
            foreach (RosterEntry entry in roster)
            {
                int protocol;
                if (Connected(entry) && entry.Client != me && entry.Restored
                    && peerProtocols.TryGetValue(entry.Client, out protocol) && protocol >= ModNet.SaveProtocol) awaiting.Add(entry.Client);
            }
            if (awaiting.Count > 0) ModNet.Broadcast(NetOp.SnapshotRequest, p => p.Write(request));
            float until = Time.unscaledTime + ModConfig.SnapshotTimeoutSeconds.Value;
            while (awaiting.Count > 0 && Time.unscaledTime < until) yield return null;
            if (awaiting.Count > 0) Log.Warn("Save: " + awaiting.Count + " player(s) did not send their state in time; their last known state is saved.");

            string error = null;
            int day = Session.Day;
            try
            {
                if (ActiveSlot == null) ActiveSlot = SaveStore.NewSlotId();
                JsonObject document = BuildDocument();
                error = SaveStore.Write(ActiveSlot, document);
                if (error == null) lastDocument = document;
            }
            catch (Exception e)
            {
                error = e.Message;
                Log.Error("Save failed: " + e);
            }
            saving = false;

            if (error != null)
            {
                Banners.Local("Save Failed", Sanitize(error, "Unknown error"), new Color(1f, 0.35f, 0.3f), 6f);
                yield break;
            }
            Log.Info("World saved to " + ActiveSlot + " (day " + day + ", world code " + WorldCode.Active + (manual ? "" : ", auto-save") + ").");
            ClientSaves.OnWorldSaved();
            ServerSend.SendChatMessage(-1, "", "<color=#7fefff>World saved (Day " + day + ") - " + WorldCode.Line(WorldCode.Active) + "<color=white>");
            if (manual) Banners.Everyone("World Saved", "Day " + day, new Color(0.5f, 0.95f, 1f), 3f);
            if (quit && GameManager.instance != null)
            {
                Time.timeScale = 1f;
                GameManager.instance.LeaveGame();
            }
        }

        private static JsonObject BuildDocument()
        {
            JsonObject previous = lastDocument ?? new JsonObject();
            var document = new JsonObject();
            // Unknown top-level data of a newer minor version stays in the file.
            foreach (KeyValuePair<string, JsonNode> entry in previous.Entries) document.Set(entry.Key, entry.Value);

            GameSettings settings = GameManager.gameSettings;
            int me = LocalClient.instance.myId;
            string hostName = GameManager.players.ContainsKey(me) && GameManager.players[me] != null ? GameManager.players[me].username : "Host";

            document.Set("format", SaveStore.Format);
            document.Set("schema", SaveStore.Schema);
            document.Set("modVersion", AscendantPlugin.Version);
            document.Set("protocol", ModNet.Protocol);
            document.Set("gameVersion", Sanitize(Application.version, ""));
            if (WorldCode.IsValid(WorldCode.Active)) document.Set("worldCode", WorldCode.Active);

            JsonObject previousMeta = previous.Obj("meta");
            var names = new JsonArray();
            var players = new JsonArray();
            RosterEntry own = Claim(me);
            if (own != null)
            {
                JsonObject record = PlayerState.CaptureLocal();
                if (record != null)
                {
                    record.Set("steamId", own.Record.Str("steamId", ""));
                    record.Set("name", own.Record.Str("name", "Host"));
                    JsonArray quarantine = own.Record.Arr("quarantine");
                    if (quarantine != null) record.Set("quarantine", quarantine);
                    own.Record = record;
                    own.Fresh = false;
                }
            }
            string now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            foreach (RosterEntry entry in roster)
            {
                if (entry.Fresh && !Connected(entry)) continue;
                if (Connected(entry))
                {
                    entry.Record.Set("stats", PlayerState.CaptureStats(entry.Player));
                    entry.Record.Set("owed", ChestChoices.OwedTo(entry.Client));
                    entry.Record.Set("lastSeenUtc", now);
                }
                players.Add(entry.Record);
                names.Add(entry.Record.Str("name", "Player"));
            }

            document.Set("meta", new JsonObject()
                .Set("name", previousMeta != null ? previousMeta.Str("name", null) ?? Sanitize(hostName, "Host") + "'s Island" : Sanitize(hostName, "Host") + "'s Island")
                .Set("savedUtc", now)
                .Set("day", Session.Day)
                .Set("difficulty", settings != null ? settings.difficulty.ToString() : "")
                .Set("mode", settings != null ? settings.gameMode.ToString() : "")
                .Set("ascension", PostGame.EndlessMode.Active ? PostGame.EndlessMode.Ascension : 0)
                .Set("players", names));
            if (settings != null)
                document.Set("settings", new JsonObject()
                    .Set("seed", settings.Seed)
                    .Set("gameMode", (int)settings.gameMode)
                    .Set("friendlyFire", (int)settings.friendlyFire)
                    .Set("difficulty", (int)settings.difficulty)
                    .Set("gameLength", (int)settings.gameLength));
            document.Set("worldGen", WorldState.Fingerprint()
                .Set("bossShrines", WorldGenSettings.BossShrines)
                .Set("battleShrines", WorldGenSettings.BattleShrines)
                .Set("lootChests", WorldGenSettings.LootChests));
            document.Set("world", WorldState.Capture(previous.Obj("world")));
            document.Set("ascendant", SaveHooks.CaptureAll(previous.Obj("ascendant")));
            document.Set("players", players);
            JsonObject extensions = SaveHooks.CaptureExtensions(previous.Obj("extensions"));
            if (extensions.Obj("postGame") == null) extensions.Set("postGame", new JsonObject());
            document.Set("extensions", extensions);
            return document;
        }

        /// <summary>
        /// Test tools: builds a save of the running match, writes it, parses it, writes it again and compares, then does
        /// the same through a scratch slot on disk (deleted afterwards). Returns a one-line result.
        /// </summary>
        public static string RoundTrip()
        {
            if (!Session.IsHost || !Session.InGame) return "Round-trip needs the host in a match.";
            JsonObject document = BuildDocument();
            string first = Json.Write(document, true);
            string second = Json.Write(Json.ParseObject(first), true);
            if (first != second) return "Round-trip FAILED: the document changed after parsing (" + first.Length + " / " + second.Length + " chars).";
            const string scratch = "debug-roundtrip";
            string error = SaveStore.Write(scratch, document);
            if (error != null) return "Round-trip FAILED writing to disk: " + error;
            string problem;
            JsonObject reread = SaveStore.Read(scratch, out problem);
            SaveStore.Delete(scratch);
            if (reread == null) return "Round-trip FAILED reading from disk: " + problem;
            if (Json.Write(reread, true) != first) return "Round-trip FAILED: the file on disk differs from the document.";
            JsonObject world = document.Obj("world") ?? new JsonObject();
            Func<string, int> count = key => world.Arr(key) != null ? world.Arr(key).Count : 0;
            return "Round-trip OK: " + first.Length / 1024 + " KB, " + count("builds") + " buildings, " + count("chests") + " storages, "
                + count("mobs") + " monsters, " + count("items") + " items, " + document.Arr("players").Count + " players.";
        }

        /// <summary>Printable ASCII only, no rich-text tags, at most 40 characters.</summary>
        public static string Sanitize(string text, string fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            var builder = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (builder.Length >= 40) break;
                if (c >= 32 && c < 127 && c != '<' && c != '>') builder.Append(c);
            }
            string result = builder.ToString().Trim();
            return result.Length > 0 ? result : fallback;
        }

        private static void LocalNotice(string message)
        {
            Log.Warn(message);
            if (ChatBox.Instance != null) ChatBox.Instance.AppendMessage(-1, "<color=orange>" + message + "<color=white>", "");
        }

        // ---------------------------------------------------------------- patches

        // Auto-save shortly after a new day starts (only for a match that already has a save slot).
        [HarmonyPatch(typeof(GameLoop), "NewDay")]
        private static class NewDayPatch
        {
            private static void Postfix(int day)
            {
                if (!LocalClient.serverOwner || day <= 0 || ActiveSlot == null || Restoring) return;
                if (ModConfig.AutoSaveOnNewDay.Value) autoSaveAt = Time.unscaledTime + AutoSaveDelay;
            }
        }

        // No damage while the world is put back together and for a moment afterwards.
        [HarmonyPatch(typeof(PlayerStatus), "HandleDamage")]
        private static class DamagePatch
        {
            private static bool Prefix() { return !Protected; }
        }

        // A player who leaves sends their latest state first, so the host's next save has it.
        [HarmonyPatch(typeof(GameManager), "LeaveGame")]
        private static class LeaveGamePatch
        {
            private static void Prefix()
            {
                try { if (Session.InGame) PushSnapshot(); }
                catch (Exception e) { Log.PatchFailed("GameManager.LeaveGame", e); }
            }
        }
    }
}
