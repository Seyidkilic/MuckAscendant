using System.Collections.Generic;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Systems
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

        public bool Ready { get { return Remaining <= 0f; } }

        public float Remaining
        {
            get
            {
                float left = readyAt - Time.time;
                // A timer can never wait longer than its own duration; anything else is a stale value (clock jump,
                // a timer started in an earlier match) and would otherwise keep the ability locked for good.
                if (left > duration + 0.5f) readyAt = Time.time + duration;
                return Mathf.Max(0f, readyAt - Time.time);
            }
        }
        /// <summary>1 right after use, 0 when ready.</summary>
        public float Fraction { get { return Mathf.Clamp01(Remaining / duration); } }

        public void Start(float seconds)
        {
            if (float.IsNaN(seconds) || float.IsInfinity(seconds)) seconds = 1f;
            duration = Mathf.Clamp(seconds * OpEffects.CooldownFactor, 0.01f, 3600f);
            readyAt = Time.time + duration;
        }

        /// <summary>Length of the last start, in seconds.</summary>
        public float Duration { get { return duration; } }

        /// <summary>Puts a saved timer back: <paramref name="left"/> seconds of a <paramref name="total"/> second wait.</summary>
        public void Restore(float left, float total)
        {
            if (float.IsNaN(left) || float.IsNaN(total) || float.IsInfinity(left) || float.IsInfinity(total)) return;
            duration = Mathf.Clamp(total, 0.01f, 3600f);
            readyAt = Time.time + Mathf.Clamp(left, 0f, duration);
        }

        public void Reduce(float seconds) { if (seconds > 0f && !float.IsNaN(seconds)) readyAt -= seconds; }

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
        public static readonly Cooldown Wyrmfang = new Cooldown("Tidebreaker", "RMB", new Color(0.36f, 0.95f, 0.85f));

        private static readonly List<Cooldown> all = new List<Cooldown> { Cleaver, Scepter, Eclipse, Aegis, Phoenix, Wyrmfang };

        /// <summary>Every timer, in a fixed order (saves store them by <see cref="Cooldown.Name"/>).</summary>
        public static IList<Cooldown> All { get { return all.AsReadOnly(); } }

        public static void Init()
        {
            Session.Starting += ResetAll;
            Session.Ended += ResetAll;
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
