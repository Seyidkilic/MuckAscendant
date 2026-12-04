using System.Collections.Generic;
using MuckIlkMod.Core;
using UnityEngine;

namespace MuckIlkMod.Systems
{
    /// <summary>State of one ability timer. Times are game time, so pausing single player also pauses cooldowns.</summary>
    public sealed class Cooldown
    {
        public readonly string Name;
        public readonly string Key;            // "RMB" for abilities, "" for passives
        public readonly Color Accent;
        public Sprite Icon;
        public int Badge;                      // small number on the icon (remaining shield); 0 = hidden

        private float duration = 1f, readyAt;

        public Cooldown(string name, string key, Color accent)
        {
            Name = name;
            Key = key;
            Accent = accent;
        }

        public bool Ready { get { return Time.time >= readyAt; } }
        public float Remaining { get { return Mathf.Max(0f, readyAt - Time.time); } }
        /// <summary>1 right after use, 0 when ready.</summary>
        public float Fraction { get { return Mathf.Clamp01(Remaining / duration); } }

        public void Start(float seconds)
        {
            duration = Mathf.Max(0.01f, seconds);
            readyAt = Time.time + duration;
        }

        public void Reduce(float seconds) { readyAt -= seconds; }

        public void Reset()
        {
            readyAt = 0f;
            Badge = 0;
        }
    }

    public static class Cooldowns
    {
        public static readonly Cooldown Cleaver = new Cooldown("Energy Wave", "RMB", new Color(0.36f, 0.92f, 1f));
        public static readonly Cooldown Scepter = new Cooldown("Chain Lightning", "RMB", new Color(0.80f, 0.42f, 1f));
        public static readonly Cooldown Eclipse = new Cooldown("Rift Dash", "RMB", new Color(1f, 0.36f, 0.68f));
        public static readonly Cooldown Aegis = new Cooldown("Astral Aegis", "", new Color(0.70f, 0.75f, 1f));
        public static readonly Cooldown Phoenix = new Cooldown("Phoenix Ember", "", new Color(1f, 0.55f, 0.15f));

        private static readonly List<Cooldown> all = new List<Cooldown> { Cleaver, Scepter, Eclipse, Aegis, Phoenix };

        public static void Init()
        {
            Session.Starting += ResetAll;
        }

        public static void ResetAll()
        {
            foreach (Cooldown cooldown in all) cooldown.Reset();
        }

        public static void ReduceAll(float seconds)
        {
            foreach (Cooldown cooldown in all) cooldown.Reduce(seconds);
        }
    }
}
