using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Items;
using UnityEngine;

namespace MuckAscendant.Systems.Save
{
    /// <summary>
    /// Every player's own progress, kept on their own PC and keyed by the world code:
    /// BepInEx/config/MuckAscendant/ClientSaves/&lt;WorldCode&gt;.json (plus a ".bak" of the previous write).
    /// <para>It holds the inventory and hotbar, worn armor, every powerup and charm stack, and health, shield, hunger
    /// and stamina. Items and powerups are stored by key and name together with their numeric id, so mod items resolve
    /// even when ids shift.</para>
    /// <para>Written when the world is saved, every few seconds of play (ClientAutoSaveSeconds), and when the player
    /// leaves the match or quits the game. Restored once per match, a moment after the player has spawned and the world
    /// has been put back together, as soon as the world code is known.</para>
    /// </summary>
    public sealed class ClientSaves : MonoBehaviour
    {
        public const string Format = "MuckAscendant.ClientSave";
        public const int Schema = 1;

        private const string Extension = ".json";
        private const float CaptureSeconds = 5f;

        public static ClientSaves Instance { get; private set; }

        private static bool restoreDone;        // this match: the local file was looked at (restored, missing or refused)
        private static bool restoring;
        private static string restoredCode;
        private static string lockedCode;       // a file of a newer format: never overwritten
        private static JsonObject pending;      // the latest capture that has not been written yet
        private static float inGameSince = -1f;
        private static float nextCapture, nextAutoSave;

        /// <summary>One line about the local progress file, for the F8 panel.</summary>
        public static string Status { get; private set; }

        public static bool Restored { get { return restoreDone; } }

        /// <summary>This match, the items and powerups of the local progress file were put on the player.</summary>
        public static bool RestoredFromFile { get; private set; }

        public static string Folder
        {
            get { return Path.Combine(Path.Combine(BepInEx.Paths.ConfigPath, "MuckAscendant"), "ClientSaves"); }
        }

        private static string MainPath(string code) { return Path.Combine(Folder, code + Extension); }
        private static string BackupPath(string code) { return MainPath(code) + ".bak"; }
        private static string TempPath(string code) { return MainPath(code) + ".tmp"; }

        public static void Init()
        {
            Session.Starting += ResetMatch;
            Session.Ended += () =>
            {
                Flush("left the match");
                ResetMatch();
            };
            WorldCode.Changed += OnCodeChanged;
            ResetMatch();
        }

        private void Awake() { Instance = this; }

        private static void ResetMatch()
        {
            if (Instance != null) Instance.StopAllCoroutines();
            restoreDone = restoring = RestoredFromFile = false;
            restoredCode = lockedCode = null;
            pending = null;
            inGameSince = -1f;
            nextCapture = nextAutoSave = 0f;
            Status = "Waiting for the world code.";
        }

        private static void OnCodeChanged(string code)
        {
            if (code == null || !restoreDone || code == restoredCode) return;
            // Restoring happens once per match; afterwards a new code only changes where progress is written.
            Log.Info("Local progress is now saved under world code " + code + ".");
            Status = "Saving progress under " + code + ".";
            nextAutoSave = 0f;
        }

        // ---------------------------------------------------------------- per frame

        private void Update()
        {
            if (!Session.InGame)
            {
                inGameSince = -1f;
                return;
            }
            float now = Time.unscaledTime;
            if (inGameSince < 0f) inGameSince = now;
            string code = WorldCode.Active;
            if (code == null) return;

            if (!restoreDone)
            {
                if (!restoring && ReadyToRestore(now)) StartCoroutine(RestoreRoutine(code));
                return;
            }
            if (now >= nextAutoSave)
            {
                nextAutoSave = now + ModConfig.ClientAutoSaveSeconds.Value;
                nextCapture = now + CaptureSeconds;
                Save(false);
            }
            else if (now >= nextCapture)
            {
                // Kept in memory, so a sudden disconnect (the host left) still writes recent progress.
                nextCapture = now + CaptureSeconds;
                JsonObject capture = Writable(code) ? Capture(code) : null;
                if (capture != null) pending = capture;
            }
        }

        /// <summary>
        /// The player has spawned and the game's own start-of-match setup is over: player, inventory and powerup
        /// inventory exist, the player is alive, a saved world has been put back together, and a short delay has passed.
        /// </summary>
        private static bool ReadyToRestore(float now)
        {
            if (now - inGameSince < ModConfig.ClientRestoreDelaySeconds.Value) return false;
            if (SaveSession.Restoring) return false;
            PlayerStatus status = PlayerStatus.Instance;
            InventoryUI inventory = InventoryUI.Instance;
            return status != null && !status.IsPlayerDead()
                && inventory != null && inventory.allCells != null
                && PowerupInventory.Instance != null && PlayerState.LocalPowerups() != null
                && PowerupUI.Instance != null && ItemManager.Instance != null;
        }

        private IEnumerator RestoreRoutine(string code)
        {
            restoring = true;
            yield return null;
            try
            {
                // The code may have changed or the match ended during the frame: the next Update starts over.
                if (!Session.InGame || WorldCode.Active != code) yield break;
                Status = "Restoring progress for " + code + "...";
                Restore(code);
                restoreDone = true;
                restoredCode = code;
                float now = Time.unscaledTime;
                nextAutoSave = now + ModConfig.ClientAutoSaveSeconds.Value;
                nextCapture = now + CaptureSeconds;
            }
            finally
            {
                restoring = false;
            }
        }

        private static void Restore(string code)
        {
            string problem;
            bool newer;
            JsonObject document = Read(code, out problem, out newer);
            if (document == null)
            {
                if (newer)
                {
                    lockedCode = code;
                    Status = "Progress for " + code + " was made with a newer Muck Ascendant; it is not loaded or overwritten.";
                    Notice(Status, true);
                }
                else if (problem != null)
                {
                    Status = "Progress for " + code + " could not be read (" + problem + "); starting fresh.";
                    Notice(Status, true);
                }
                else
                {
                    Status = "No saved progress for " + code + " on this PC yet; it is saved as you play.";
                    Log.Info("No local progress for world code " + code + ": this player starts fresh.");
                }
                return;
            }

            Log.Guard("Restore inventory", () => PlayerState.ApplyInventory(document));
            Log.Guard("Restore powerups", () => PlayerState.ApplyPowerups(document));
            Log.Guard("Restore vitals", () => PlayerState.ApplyVitals(document));
            RestoredFromFile = true;
            Log.Guard("Sync restored powerups", SyncPowerupsWithHost);
            if (document.Obj("skyrealm") != null) WorldGen.SkyPortal.RestoreProgress(document.Obj("skyrealm"));

            int items = Count(document.Arr("cells")) + Count(document.Arr("armor"));
            int powerups = 0;
            JsonArray stacks = document.Arr("powerups");
            if (stacks != null)
                foreach (JsonNode node in stacks.Items)
                {
                    JsonObject stack = node as JsonObject;
                    if (stack != null) powerups += Mathf.Max(0, stack.Int("n", 0));
                }
            Status = "Progress for " + code + " restored: " + items + " item stacks, " + powerups + " powerups.";
            Log.Info("Local progress for world code " + code + " restored (" + items + " item stacks, " + powerups + " powerups).");
            Notice("Progress restored (" + code + "): " + items + " item stacks, " + powerups + " powerups.", false);
        }

        /// <summary>
        /// The host keeps its own count of every player's powerups (used for knockback and player-versus-player defence).
        /// The host updates its own entry directly; a player tells the host with a state snapshot.
        /// </summary>
        private static void SyncPowerupsWithHost()
        {
            int[] counts = PlayerState.LocalPowerups();
            if (counts == null || LocalClient.instance == null) return;
            if (Session.IsHost)
            {
                Player own = ModNet.PlayerOf(LocalClient.instance.myId);
                if (own != null) own.powerups = (int[])(OpUps.Effective() ?? counts).Clone();
            }
            else SaveSession.PushSnapshot(true);
        }

        private static int Count(JsonArray array) { return array != null ? array.Count : 0; }

        // ---------------------------------------------------------------- saving

        private static bool Writable(string code) { return WorldCode.IsValid(code) && restoreDone && code != lockedCode; }

        /// <summary>The local player's progress for a world code, or null when there is nothing to read (or the player is dead).</summary>
        private static JsonObject Capture(string code)
        {
            PlayerStatus status = PlayerStatus.Instance;
            InventoryUI inventory = InventoryUI.Instance;
            // While dead the inventory lies on the ground: the last living state is kept instead.
            if (status == null || inventory == null || inventory.allCells == null || status.IsPlayerDead() || PlayerState.LocalPowerups() == null) return null;

            int me = LocalClient.instance != null ? LocalClient.instance.myId : -1;
            string name = GameManager.players != null && GameManager.players.ContainsKey(me) && GameManager.players[me] != null ? GameManager.players[me].username : null;
            var document = new JsonObject()
                .Set("format", Format)
                .Set("schema", Schema)
                .Set("modVersion", AscendantPlugin.Version)
                .Set("worldCode", code)
                .Set("savedUtc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture))
                .Set("player", SaveSession.Sanitize(name, "Player"))
                .Set("day", Session.Day)
                .Set("alive", true);
            PlayerState.CaptureVitals(document, status);
            document.Set("maxHp", status.maxHp).Set("maxShield", status.maxShield);
            PlayerState.CaptureInventory(document, inventory);
            PlayerState.CapturePowerups(document);
            document.Set("skyrealm", WorldGen.SkyPortal.CaptureProgress());
            AddNames(document, inventory);
            return document;
        }

        /// <summary>Readable names next to keys and ids, and which stacks sit on the hotbar.</summary>
        private static void AddNames(JsonObject document, InventoryUI inventory)
        {
            var hotbar = new HashSet<InventoryCell>(inventory.hotkeyCells ?? new InventoryCell[0]);
            foreach (string list in new[] { "cells", "armor" })
            {
                JsonArray stacks = document.Arr(list);
                if (stacks == null) continue;
                foreach (JsonNode node in stacks.Items)
                {
                    JsonObject stack = node as JsonObject;
                    if (stack == null) continue;
                    InventoryItem item = SaveKeys.ResolveItem(stack.Str("key", null), stack.Int("id", -1));
                    if (item != null) stack.Set("name", SaveSession.Sanitize(item.name, ""));
                    int cell = stack.Int("c", -1);
                    if (list == "cells" && cell >= 0 && cell < inventory.allCells.Length && hotbar.Contains(inventory.allCells[cell])) stack.Set("hotbar", true);
                }
            }
            JsonArray powerups = document.Arr("powerups");
            ItemManager manager = ItemManager.Instance;
            if (powerups == null || manager == null || manager.allPowerups == null) return;
            foreach (JsonNode node in powerups.Items)
            {
                JsonObject stack = node as JsonObject;
                Powerup powerup;
                if (stack != null && manager.allPowerups.TryGetValue(stack.Int("id", -1), out powerup) && powerup != null)
                    stack.Set("name", SaveSession.Sanitize(powerup.name, ""));
            }
        }

        /// <summary>Saves the local progress now. Returns a line for the panel, or null when it was saved quietly.</summary>
        private static string Save(bool manual)
        {
            string code = WorldCode.Active;
            if (code == null) return "No world code yet. Wait for the host's World Code line or enter the code.";
            if (!restoreDone) return "Your saved progress for " + code + " is restored first; try again in a moment.";
            if (code == lockedCode) return "Progress for " + code + " was made with a newer Muck Ascendant and is not overwritten.";
            JsonObject document = Capture(code);
            if (document == null) return "Progress is not saved while you are dead.";
            string error = Write(code, document);
            if (error != null)
            {
                Status = "Saving progress for " + code + " failed: " + error;
                return Status;
            }
            pending = null;
            Status = "Progress for " + code + " saved at " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + ".";
            if (!manual) Log.Debug(Status);
            return manual ? Status : null;
        }

        /// <summary>F8 panel and world saves: writes the local progress file now. Returns a line describing the result.</summary>
        public static string SaveNow() { return Save(true); }

        /// <summary>The world was saved: the local progress is written at the same moment.</summary>
        public static void OnWorldSaved()
        {
            string problem = Save(false);
            if (problem != null) Log.Debug("Local progress not written with the world save: " + problem);
        }

        /// <summary>Leaving or quitting: writes the current state, or the last one captured when the player is gone already.</summary>
        public static void Flush(string reason)
        {
            try
            {
                string code = WorldCode.Active;
                JsonObject document = Session.InGame && Writable(code) ? Capture(code) : null;
                if (document == null) document = pending;
                pending = null;
                if (document == null) return;
                string target = document.Str("worldCode", null);
                if (!WorldCode.IsValid(target) || target == lockedCode) return;
                if (Write(target, document) == null) Log.Info("Local progress for world code " + target + " saved (" + reason + ").");
            }
            catch (Exception e) { Log.Error("Saving local progress failed (" + reason + "): " + e); }
        }

        private void OnApplicationQuit() { Flush("quitting the game"); }

        private void OnDestroy() { Flush("shutting down"); }

        // ---------------------------------------------------------------- files

        /// <summary>World codes that have a progress file on this PC.</summary>
        public static List<string> Codes()
        {
            var codes = new List<string>();
            if (!Directory.Exists(Folder)) return codes;
            foreach (string file in Directory.GetFiles(Folder, "*" + Extension))
            {
                string code = Path.GetFileNameWithoutExtension(file);
                if (WorldCode.IsValid(code)) codes.Add(code);
            }
            return codes;
        }

        private static JsonObject TryRead(string path, out string problem, out bool newer)
        {
            problem = null;
            newer = false;
            try
            {
                JsonObject document = Json.ParseObject(File.ReadAllText(path, Encoding.UTF8));
                if (document.Str("format", "") != Format)
                {
                    problem = "not a Muck Ascendant progress file";
                    return null;
                }
                if (document.Int("schema", 0) > Schema)
                {
                    newer = true;
                    return null;
                }
                return document;
            }
            catch (Exception e)
            {
                problem = e is JsonException ? "the file is damaged" : "the file cannot be read";
                Log.Warn("Progress file " + path + ": " + e.Message);
                return null;
            }
        }

        /// <summary>The progress file of a code, its backup when the main file is damaged, or null (problem null: no file).</summary>
        private static JsonObject Read(string code, out string problem, out bool newer)
        {
            problem = null;
            newer = false;
            if (!WorldCode.IsValid(code)) return null;
            bool hasMain = File.Exists(MainPath(code)), hasBackup = File.Exists(BackupPath(code));
            if (!hasMain && !hasBackup) return null;
            JsonObject document = hasMain ? TryRead(MainPath(code), out problem, out newer) : null;
            if (document != null || newer || !hasBackup) return document;
            string backupProblem;
            bool backupNewer;
            document = TryRead(BackupPath(code), out backupProblem, out backupNewer);
            if (document != null)
            {
                Log.Warn("Progress file " + code + ": the main file is unreadable, its backup was loaded instead.");
                problem = null;
            }
            else if (problem == null) problem = backupProblem;
            return document;
        }

        /// <summary>Writes atomically (temporary file, checked, then swapped in) and keeps the previous file as backup.</summary>
        private static string Write(string code, JsonObject document)
        {
            if (!WorldCode.IsValid(code)) return "invalid world code";
            try
            {
                Directory.CreateDirectory(Folder);
                string temp = TempPath(code), main = MainPath(code), backup = BackupPath(code);
                byte[] bytes = Encoding.ASCII.GetBytes(Json.Write(document, true));
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                JsonObject check = Json.ParseObject(File.ReadAllText(temp, Encoding.ASCII));
                if (check.Str("format", "") != Format) throw new IOException("verification failed");
                if (!File.Exists(main))
                {
                    File.Move(temp, main);
                    return null;
                }
                try { File.Replace(temp, main, backup, true); }
                catch (Exception replaceFailed)
                {
                    Log.Debug("File.Replace is not available (" + replaceFailed.Message + "), copying instead.");
                    File.Copy(main, backup, true);
                    File.Copy(temp, main, true);
                    File.Delete(temp);
                }
                return null;
            }
            catch (Exception e)
            {
                Log.Error("Saving local progress for " + code + " failed: " + e.Message);
                return e.Message;
            }
        }

        private static void Notice(string message, bool warning)
        {
            if (warning) Log.Warn(message);
            if (ChatBox.Instance != null)
                ChatBox.Instance.AppendMessage(-1, (warning ? "<color=orange>" : "<color=#7fefff>") + message + "<color=white>", "");
        }

        // ---------------------------------------------------------------- patches

        // Leaving through the menu: written while the player still exists (the scene is unloaded right after).
        [HarmonyPatch(typeof(GameManager), "LeaveGame")]
        private static class LeaveGamePatch
        {
            [HarmonyPriority(Priority.First)]
            private static void Prefix() { Flush("leaving the match"); }
        }
    }
}
