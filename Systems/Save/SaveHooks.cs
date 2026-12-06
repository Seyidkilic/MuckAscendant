using System;
using System.Collections.Generic;
using MuckAscendant.Core;

namespace MuckAscendant.Systems.Save
{
    /// <summary>
    /// Lets the mod's own systems (raid boss, encounters, astral ore, archetype shrines...) keep their state in a save.
    /// Each system owns one named section of the "ascendant" object. Sections of systems that no longer exist are kept
    /// in the file untouched, so a later version can read them again. Larger features that span the whole match (the
    /// post-game) own a section of the "extensions" object instead, with the same rules.
    /// </summary>
    public static class SaveHooks
    {
        private sealed class Section
        {
            public string Name;
            public Func<JsonObject> Capture;
            public Action<JsonObject> Restore;
        }

        private static readonly List<Section> sections = new List<Section>();
        private static readonly List<Section> extensions = new List<Section>();

        /// <summary>Host, after restored monsters exist: saved monster id to current monster id.</summary>
        public static event Action<Dictionary<int, int>> MobsRestored;

        /// <summary>
        /// Host: a player's restore was sent. Systems that resend their state when a player announces itself do it again
        /// here, because during a restore the announcement can arrive before the state exists.
        /// </summary>
        public static event Action<int> PlayerRestored;

        public static void RaisePlayerRestored(int client)
        {
            if (PlayerRestored == null) return;
            foreach (Delegate step in PlayerRestored.GetInvocationList())
            {
                var handler = (Action<int>)step;
                Log.Guard("Player restored -> " + handler.Method.DeclaringType?.Name, () => handler(client));
            }
        }

        /// <summary>
        /// Registers a section. <paramref name="capture"/> runs on the host when saving; <paramref name="restore"/> runs on
        /// the host once the saved world is back in place (before any monster is spawned again).
        /// </summary>
        public static void Register(string name, Func<JsonObject> capture, Action<JsonObject> restore)
        {
            if (string.IsNullOrEmpty(name) || capture == null || restore == null) return;
            sections.RemoveAll(s => s.Name == name);
            sections.Add(new Section { Name = name, Capture = capture, Restore = restore });
        }

        /// <summary>
        /// Registers a section of the "extensions" object. Same contract as <see cref="Register"/>: capture runs on the host
        /// when saving, restore once the saved world is back in place (right after the "ascendant" sections).
        /// </summary>
        public static void RegisterExtension(string name, Func<JsonObject> capture, Action<JsonObject> restore)
        {
            if (string.IsNullOrEmpty(name) || capture == null || restore == null) return;
            extensions.RemoveAll(s => s.Name == name);
            extensions.Add(new Section { Name = name, Capture = capture, Restore = restore });
        }

        public static JsonObject CaptureAll(JsonObject previous) { return Capture(sections, previous); }

        public static void RestoreAll(JsonObject saved) { Restore(sections, saved); }

        public static JsonObject CaptureExtensions(JsonObject previous) { return Capture(extensions, previous); }

        public static void RestoreExtensions(JsonObject saved) { Restore(extensions, saved); }

        private static JsonObject Capture(List<Section> list, JsonObject previous)
        {
            var result = new JsonObject();
            if (previous != null)
                foreach (KeyValuePair<string, JsonNode> entry in previous.Entries) result.Set(entry.Key, entry.Value);
            foreach (Section section in list)
            {
                JsonObject data = null;
                if (Log.Guard("Saving " + section.Name, () => data = section.Capture()) && data != null) result.Set(section.Name, data);
            }
            return result;
        }

        private static void Restore(List<Section> list, JsonObject saved)
        {
            if (saved == null) return;
            foreach (Section section in list)
            {
                JsonObject data = saved.Obj(section.Name);
                if (data != null) Log.Guard("Restoring " + section.Name, () => section.Restore(data));
            }
        }

        public static void RaiseMobsRestored(Dictionary<int, int> map)
        {
            if (MobsRestored == null) return;
            foreach (Delegate step in MobsRestored.GetInvocationList())
            {
                var handler = (Action<Dictionary<int, int>>)step;
                Log.Guard("Monsters restored -> " + handler.Method.DeclaringType?.Name, () => handler(map));
            }
        }
    }
}
