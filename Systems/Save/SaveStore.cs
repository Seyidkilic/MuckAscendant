using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Systems.Save
{
    /// <summary>What the Continue screen shows about one save slot.</summary>
    public sealed class SaveSlotInfo
    {
        public string Id;
        public string Name = "";
        public int Day;
        public string Difficulty = "";
        public string Mode = "";
        public DateTime SavedUtc;
        public string Players = "";
        /// <summary>The world's six-character code ("CAG881"), or "" for a save made before world codes existed.</summary>
        public string WorldCode = "";
        /// <summary>Why the slot cannot be loaded, or null.</summary>
        public string Problem;
        /// <summary>Made by a newer Muck Ascendant: shown, but never loaded or overwritten.</summary>
        public bool Newer;
        /// <summary>The main file is unreadable but the backup is fine.</summary>
        public bool BackupOnly;
        public bool HasBackup;

        public bool Loadable { get { return Problem == null && !Newer; } }
    }

    /// <summary>
    /// Save files on disk. One slot is "&lt;id&gt;.json" plus "&lt;id&gt;.json.bak" (the previous save). A save is written to
    /// ".tmp", flushed, read back and checked, and only then swapped in, so a crash never leaves a half-written save.
    /// Files live outside the game and BepInEx folders, so reinstalling either keeps them.
    /// </summary>
    public static class SaveStore
    {
        public const string Format = "MuckAscendant.Save";
        public const int Schema = 1;

        private const string Extension = ".json";

        public static string Folder
        {
            get { return Path.Combine(Path.Combine(Application.persistentDataPath, "MuckAscendant"), "Saves"); }
        }

        private static string MainPath(string id) { return Path.Combine(Folder, id + Extension); }
        private static string BackupPath(string id) { return MainPath(id) + ".bak"; }
        private static string TempPath(string id) { return MainPath(id) + ".tmp"; }

        public static string NewSlotId()
        {
            string id = "world-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string unique = id;
            for (int i = 2; File.Exists(MainPath(unique)) || File.Exists(BackupPath(unique)); i++) unique = id + "-" + i;
            return unique;
        }

        /// <summary>Slot ids are created by this class; anything else (a path, "..") is refused.</summary>
        private static bool ValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
            foreach (char c in id)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')) return false;
            return true;
        }

        public static List<SaveSlotInfo> List()
        {
            var result = new List<SaveSlotInfo>();
            if (!Directory.Exists(Folder)) return result;
            var ids = new HashSet<string>();
            foreach (string file in Directory.GetFiles(Folder))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) ids.Add(name.Substring(0, name.Length - Extension.Length));
                else if (name.EndsWith(Extension + ".bak", StringComparison.OrdinalIgnoreCase)) ids.Add(name.Substring(0, name.Length - Extension.Length - 4));
            }
            foreach (string id in ids)
            {
                if (!ValidId(id)) continue;
                result.Add(Describe(id));
            }
            result.Sort((a, b) => b.SavedUtc.CompareTo(a.SavedUtc));
            return result;
        }

        public static int Count() { return List().Count; }

        private static SaveSlotInfo Describe(string id)
        {
            var info = new SaveSlotInfo { Id = id, Name = id, HasBackup = File.Exists(BackupPath(id)) };
            JsonObject document = null;
            string problem = null;
            if (File.Exists(MainPath(id))) document = TryRead(MainPath(id), out problem);
            else problem = "The save file is missing";
            if (document == null && info.HasBackup)
            {
                string backupProblem;
                JsonObject backup = TryRead(BackupPath(id), out backupProblem);
                if (backup != null)
                {
                    info.BackupOnly = true;
                    document = backup;
                }
            }
            if (document == null)
            {
                info.Problem = problem ?? "The save file cannot be read";
                return info;
            }
            if (info.BackupOnly) info.Problem = "The save file is damaged; its backup is intact";
            info.Newer = document.Int("schema", 0) > Schema;
            JsonObject meta = document.Obj("meta") ?? new JsonObject();
            info.Name = meta.Str("name", id);
            string code = document.Str("worldCode", "");
            info.WorldCode = WorldCode.IsValid(code) ? code : "";
            info.Day = meta.Int("day", 0);
            info.Difficulty = meta.Str("difficulty", "");
            info.Mode = meta.Str("mode", "");
            int ascension = meta.Int("ascension", 0);
            if (ascension > 0) info.Mode = (info.Mode.Length > 0 ? info.Mode + ", " : "") + "Ascension " + PostGame.EndlessMode.Numeral(ascension);
            DateTime saved;
            if (DateTime.TryParse(meta.Str("savedUtc", ""), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out saved)) info.SavedUtc = saved;
            var names = new List<string>();
            JsonArray players = meta.Arr("players");
            if (players != null)
                foreach (JsonNode node in players.Items)
                {
                    var value = node as JsonValue;
                    if (value != null) names.Add(value.Text(""));
                }
            info.Players = string.Join(", ", names.ToArray());
            return info;
        }

        private static JsonObject TryRead(string path, out string problem)
        {
            problem = null;
            try
            {
                JsonObject document = Json.ParseObject(File.ReadAllText(path, Encoding.UTF8));
                if (document.Str("format", "") != Format)
                {
                    problem = "Not a Muck Ascendant save";
                    return null;
                }
                return document;
            }
            catch (Exception e)
            {
                problem = e is JsonException ? "The save file is damaged" : "The save file cannot be read";
                Log.Warn("Save " + path + ": " + e.Message);
                return null;
            }
        }

        /// <summary>Reads a slot; falls back to its backup when the main file is damaged. Null when neither is readable.</summary>
        public static JsonObject Read(string id, out string problem)
        {
            problem = null;
            if (!ValidId(id))
            {
                problem = "Invalid save slot";
                return null;
            }
            JsonObject document = File.Exists(MainPath(id)) ? TryRead(MainPath(id), out problem) : null;
            if (document == null && File.Exists(BackupPath(id)))
            {
                string backupProblem;
                document = TryRead(BackupPath(id), out backupProblem);
                if (document != null) Log.Warn("Save " + id + ": the main file is unreadable, its backup was loaded instead.");
            }
            if (document == null)
            {
                if (problem == null) problem = "The save file cannot be read";
                return null;
            }
            if (document.Int("schema", 0) > Schema)
            {
                problem = "This save was made with a newer Muck Ascendant";
                return null;
            }
            return document;
        }

        /// <summary>Writes a slot atomically and keeps the previous file as backup. Returns null on success, else the reason.</summary>
        public static string Write(string id, JsonObject document)
        {
            if (!ValidId(id)) return "invalid slot";
            try
            {
                Directory.CreateDirectory(Folder);
                string text = Json.Write(document, true);
                string temp = TempPath(id), main = MainPath(id), backup = BackupPath(id);
                byte[] bytes = Encoding.ASCII.GetBytes(text);
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                // Verify what actually reached the disk before it replaces anything.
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
                Log.Error("Saving slot " + id + " failed: " + e);
                return e.Message;
            }
        }

        public static bool Delete(string id)
        {
            if (!ValidId(id)) return false;
            try
            {
                foreach (string path in new[] { MainPath(id), BackupPath(id), TempPath(id) })
                    if (File.Exists(path)) File.Delete(path);
                return true;
            }
            catch (Exception e)
            {
                Log.Error("Deleting save " + id + " failed: " + e.Message);
                return false;
            }
        }

        /// <summary>Puts the backup back in place of a damaged main file.</summary>
        public static bool RestoreBackup(string id)
        {
            if (!ValidId(id) || !File.Exists(BackupPath(id))) return false;
            try
            {
                File.Copy(BackupPath(id), MainPath(id), true);
                return true;
            }
            catch (Exception e)
            {
                Log.Error("Restoring the backup of " + id + " failed: " + e.Message);
                return false;
            }
        }
    }
}
