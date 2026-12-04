using System;
using BepInEx.Logging;

namespace MuckIlkMod.Core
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

        /// <summary>Runs one isolated step; a failure is logged with context and never takes the rest of the mod down.</summary>
        public static bool Guard(string what, Action step)
        {
            try { step(); return true; }
            catch (Exception e) { Error(what + " failed: " + e); return false; }
        }
    }
}
