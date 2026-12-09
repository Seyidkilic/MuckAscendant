using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Systems.Save
{
    /// <summary>
    /// The six-character code of the current world: three letters A-Z followed by three digits ("CAG881"). The host
    /// chooses it (the loaded save's code, or a fresh one for a new world), keeps it in the world save, and announces it
    /// as a plain chat line "World Code: CAG881". Every player's game reads that line from the chat and keys its own
    /// local progress file by the code (see <see cref="ClientSaves"/>). The code can also be seen and entered by hand in
    /// the F8 panel.
    /// </summary>
    public static class WorldCode
    {
        public const int Length = 6;
        public const string LinePrefix = "World Code: ";

        /// <summary>Lobby slot of the host: the lobby's creator is always given the first free slot.</summary>
        private const int HostClientId = 0;

        private static readonly Regex Exact = new Regex("^[A-Z]{3}[0-9]{3}$", RegexOptions.CultureInvariant);
        private static readonly Regex Announced = new Regex(@"World Code:\s*([A-Z]{3}[0-9]{3})(?![A-Za-z0-9])", RegexOptions.CultureInvariant);
        private static readonly Regex Tags = new Regex("<[^>]*>", RegexOptions.CultureInvariant);

        private static readonly System.Random random = new System.Random(Guid.NewGuid().GetHashCode());

        /// <summary>Code of the running world, or null when none is known yet (a player before the host's line arrived).</summary>
        public static string Active { get; private set; }

        /// <summary>Raised when <see cref="Active"/> changes (argument: the new code).</summary>
        public static event Action<string> Changed;

        public static void Init()
        {
            Session.Ended += () => Set(null, null);
            ModNet.PeerReady += OnPeerReady;
        }

        public static bool IsValid(string code) { return code != null && Exact.IsMatch(code); }

        /// <summary>Upper-case letters and digits only, at most six characters (for an input field).</summary>
        public static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var result = new System.Text.StringBuilder(Length);
            foreach (char c in text.ToUpperInvariant())
            {
                if (result.Length >= Length) break;
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) result.Append(c);
            }
            return result.ToString();
        }

        /// <summary>A random code that no world save and no local progress file on this machine uses yet.</summary>
        public static string Generate()
        {
            var taken = new HashSet<string>(StringComparer.Ordinal);
            Log.Guard("Collect world codes", () =>
            {
                foreach (SaveSlotInfo slot in SaveStore.List()) if (IsValid(slot.WorldCode)) taken.Add(slot.WorldCode);
                foreach (string code in ClientSaves.Codes()) taken.Add(code);
            });
            var chars = new char[Length];
            for (int attempt = 0; ; attempt++)
            {
                for (int i = 0; i < 3; i++) chars[i] = (char)('A' + random.Next(26));
                for (int i = 3; i < Length; i++) chars[i] = (char)('0' + random.Next(10));
                string code = new string(chars);
                if (!taken.Contains(code) || attempt > 1000) return code;
            }
        }

        private static void Set(string code, string source)
        {
            if (code == Active) return;
            Active = code;
            if (code != null) Log.Info("World code " + code + " (" + source + ").");
            if (Changed == null) return;
            foreach (Delegate step in Changed.GetInvocationList())
            {
                var handler = (Action<string>)step;
                Log.Guard("World code -> " + handler.Method.DeclaringType?.Name, () => handler(code));
            }
        }

        // ---------------------------------------------------------------- host

        /// <summary>
        /// Host, as the match starts: the loaded save's code, or a fresh one for a new world (also for a save written
        /// before world codes existed; it is stored with the next save). Players forget any code from an earlier match.
        /// </summary>
        public static void BeginMatch(bool host, JsonObject loadedSave)
        {
            Active = null;
            if (!host) return;
            string saved = loadedSave != null ? loadedSave.Str("worldCode", null) : null;
            if (IsValid(saved)) Set(saved, "loaded save");
            else Set(Generate(), loadedSave != null ? "new code for an older save" : "new world");
        }

        public static string Line(string code) { return LinePrefix + code; }

        // Each player is told the code as soon as their game is playing; the host shows it to itself the same way.
        private static void OnPeerReady(int client, int protocol)
        {
            if (!Session.IsHost || !IsValid(Active)) return;
            ModNet.SendChatLine(client, Line(Active));
        }

        /// <summary>Host: shows the code line to every player whose game is playing (after a saved world is restored).</summary>
        public static void AnnounceToAll()
        {
            if (!Session.IsHost || !IsValid(Active) || Server.clients == null) return;
            var targets = new List<int>();
            foreach (KeyValuePair<int, Client> entry in Server.clients)
                if (entry.Value != null && entry.Value.player != null && ModNet.PeerProtocol(entry.Key) > 0) targets.Add(entry.Key);
            int me = LocalClient.instance != null ? LocalClient.instance.myId : -1;
            if (!targets.Contains(me)) targets.Add(me);
            foreach (int client in targets) ModNet.SendChatLine(client, Line(Active));
        }

        /// <summary>
        /// The F8 panel's "Apply Code". The host gives the world a new code (kept in the next world save) and tells
        /// everyone; a player locks onto the code, and their progress for it is restored if that has not happened yet in
        /// this match. Returns a line for the panel.
        /// </summary>
        public static string ApplyManual(string text)
        {
            string code = Clean(text);
            if (!IsValid(code)) return "A world code is 3 letters and 3 digits, for example CAG881.";
            if (!Session.InGame) return "Join a match first.";
            if (code == Active) return "World code " + code + " is already active.";
            Set(code, "entered by hand");
            if (Session.IsHost) AnnounceToAll();
            return "World code " + code + " applied.";
        }

        // ---------------------------------------------------------------- players: reading the chat

        /// <summary>
        /// Looks for the code in a chat line: "World Code: XXX000" anywhere in the line, or a message that is just a code.
        /// Players take it from system lines (only the host can send those), from the host, and from their own typing
        /// (the game echoes a player's own message locally as user 0, the host's slot). Codes typed by other players are
        /// ignored, so nobody can redirect everyone else's progress. The host takes only a code it typed itself, and then
        /// announces it, so the world and every player stay on the same code.
        /// </summary>
        private static void Detect(int fromUser, string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            bool host = Session.IsHost;
            bool trusted = host ? fromUser == HostClientId : fromUser == -1 || fromUser == HostClientId;
            if (!trusted) return;
            string plain = Tags.Replace(message, "").Trim();
            string code = null;
            Match match = Announced.Match(plain);
            if (match.Success) code = match.Groups[1].Value;
            else if (Exact.IsMatch(plain)) code = plain;
            if (code == null || code == Active) return;
            Set(code, "chat");
            if (host && Session.InGame) AnnounceToAll();
        }

        [HarmonyPatch(typeof(ChatBox), "AppendMessage")]
        private static class AppendMessagePatch
        {
            private static void Postfix(int fromUser, string message)
            {
                try { Detect(fromUser, message); }
                catch (Exception e) { Log.PatchFailed("ChatBox.AppendMessage", e); }
            }
        }
    }
}
