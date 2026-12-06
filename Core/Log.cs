using System;
using BepInEx.Logging;

namespace MuckAscendant.Core
{
    /// <summary>Central logger. Everything the mod prints goes through BepInEx's own log source.</summary>
    public static class Log
    {
        private static ManualLogSource source;

        public static void Bind(ManualLogSource logSource) { source = logSource; }

        public static void Info(string message) { source?.LogInfo(message); }
        public static void Warn(string message) { source?.LogWarning(message); }
        public static void Error(string message) { source?.LogError(message); }

        /// <summary>Verbose diagnostics (item tables, spawn positions...). Off by default, see [General] VerboseLogging.</summary>
        public static void Debug(string message)
        {
            if (ModConfig.VerboseLogging != null && ModConfig.VerboseLogging.Value) source?.LogInfo(message);
        }

        private static readonly System.Collections.Generic.Dictionary<string, int> patchFailures = new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>
        /// Reports an exception thrown inside a Harmony patch body. The patch then behaves as if it were not there,
        /// so the game's own method always keeps running. Repeats are limited, so a per-frame patch cannot flood the log.
        /// </summary>
        public static void PatchFailed(string patch, Exception e)
        {
            int count;
            patchFailures.TryGetValue(patch, out count);
            patchFailures[patch] = ++count;
            if (count <= 3) Error("Patch " + patch + " failed (" + count + "): " + e);
            else if (count == 4) Error("Patch " + patch + " keeps failing; further errors are not logged.");
        }

        private static readonly System.Collections.Generic.Dictionary<string, int> limited = new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>
        /// A problem that can repeat many times (for example malformed network messages from one player): the first
        /// three of each key are logged, then one note that further ones are suppressed.
        /// </summary>
        public static void Limited(string key, string message, bool error)
        {
            int count;
            limited.TryGetValue(key, out count);
            limited[key] = ++count;
            if (count > 4) return;
            if (count == 4) message = key + ": keeps happening; further messages are not logged.";
            if (error) Error(message);
            else Warn(message);
        }

        /// <summary>Runs one isolated step; a failure is logged with context and never takes the rest of the mod down.</summary>
        public static bool Guard(string what, Action step)
        {
            try { step(); return true; }
            catch (Exception e) { Error(what + " failed: " + e); return false; }
        }
    }
}
