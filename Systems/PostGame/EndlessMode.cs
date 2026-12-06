using System;
using System.Collections.Generic;
using System.Text;
using MuckAscendant.Bosses;
using MuckAscendant.Core;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Systems.PostGame
{
    /// <summary>Where the crew is in the post-game. Values are sent over the network: append only.</summary>
    public enum VoyagePhase
    {
        Ashore = 0,         // on the island (before the first voyage, or after returning)
        AtSea = 1,          // the ship has left: the island sinks and Bob attacks
        Deciding = 2,       // Bob has fallen; the host chooses between returning and sailing home
        Returning = 3       // the sea recedes and the island rises again
    }

    /// <summary>
    /// Endless Ascendant Mode: the run continues after the ship is repaired (or after Bob has fallen) and the island grows
    /// harder with every ascension. The host owns the state, keeps it in the save under <c>extensions.postGame</c> and
    /// sends it to every player; enemies are scaled on the host through <see cref="ProgressionScaler"/>.
    /// </summary>
    public sealed class EndlessMode : MonoBehaviour
    {
        public const int DataVersion = 1;
        private static readonly Color accent = new Color(0.36f, 0.95f, 0.85f);

        /// <summary>The host's post-game setting, as announced to this machine. Off until the host has said otherwise.</summary>
        public static bool HostEnabled { get; private set; }
        public static bool Active { get; private set; }
        public static int Ascension { get; private set; }
        public static VoyagePhase Phase { get; private set; }
        public static int Voyages { get; private set; }
        public static int BobSlain { get; private set; }
        public static int EnderBobSlain { get; private set; }
        /// <summary>Host: day on which Endless Ascendant Mode began, -1 before.</summary>
        public static int EnteredDay { get; private set; } = -1;

        /// <summary>Target water level and duration of the current return (sent with <see cref="VoyagePhase.Returning"/>).</summary>
        public static float ReturnWater { get; private set; }
        public static float ReturnSeconds { get; private set; }

        /// <summary>Raised on every machine when the phase changes (old phase, new phase).</summary>
        public static event Action<VoyagePhase, VoyagePhase> PhaseChanged;

        private static JsonObject loadedData;       // keeps fields a newer version wrote
        private GUIStyle hudStyle, hudShadow;

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            SaveHooks.RegisterExtension("postGame", Capture, Restore);
            ModNet.OnClient(NetOp.PostGameState, Receive);
            ModNet.PeerReady += (client, protocol) => SendTo(client);
            SaveHooks.PlayerRestored += SendTo;
        }

        private static void ResetState()
        {
            HostEnabled = Active = false;
            Ascension = Voyages = BobSlain = EnderBobSlain = 0;
            EnteredDay = -1;
            Phase = VoyagePhase.Ashore;
            ReturnWater = ReturnSeconds = 0f;
            loadedData = null;
        }

        /// <summary>True in a survival match on the host when the post-game is switched on.</summary>
        public static bool HostAllows
        {
            get
            {
                return Session.IsHost && ModConfig.PostGameEnabled.Value && GameManager.gameSettings != null
                    && GameManager.gameSettings.gameMode == GameSettings.GameMode.Survival;
            }
        }

        // ---------------------------------------------------------------- scaling (host)

        public static float HealthFactor { get { return Active ? 1f + Ascension * ModConfig.AscensionHealth.Value : 1f; } }
        public static float DamageFactor { get { return Active ? 1f + Ascension * ModConfig.AscensionDamage.Value : 1f; } }
        public static float LootFactor { get { return Active ? 1f + Ascension * ModConfig.AscensionLoot.Value : 1f; } }
        public static float NightSpawnBonus { get { return Active ? Ascension * ModConfig.AscensionNightSpawn.Value : 0f; } }

        // ---------------------------------------------------------------- host actions

        /// <summary>Host: starts Endless Ascendant Mode (ascension I), or raises the ascension when it already runs.</summary>
        public static void Ascend(string reason)
        {
            if (!Session.IsHost) return;
            if (!Active)
            {
                Active = true;
                Ascension = 1;
                EnteredDay = Session.Day;
                EnderBob.ScheduleFirst(Session.Day);
                Log.Info("Endless Ascendant Mode began on day " + Session.Day + " (" + reason + ").");
                ServerSend.SendChatMessage(-1, "", "<color=#5cf2d9>Endless Ascendant Mode has begun. <color=white>Muck grows stronger with every ascension.");
                Banners.Everyone("Endless Ascendant Mode", "Ascension I - " + reason, accent, 6f);
            }
            else
            {
                // A save may hold an ascension above the current cap (the cap was lowered since): never go down.
                Ascension = Mathf.Max(Ascension, Mathf.Min(Ascension + 1, ModConfig.MaxAscension.Value));
                Log.Info("Ascension " + Ascension + " (" + reason + ").");
                ServerSend.SendChatMessage(-1, "", "<color=#5cf2d9>Ascension " + Numeral(Ascension) + "<color=white> - " + reason + ".");
                Banners.Everyone("Ascension " + Numeral(Ascension), reason, accent, 5f);
            }
            ProgressionScaler.Recalculate();
            Broadcast();
        }

        public static void RecordVoyage() { Voyages++; }
        public static void RecordBob() { BobSlain++; }
        public static void RecordEnderBob() { EnderBobSlain++; }

        /// <summary>Host: changes the phase on every machine.</summary>
        public static void SetPhase(VoyagePhase phase, float returnWater = 0f, float returnSeconds = 0f)
        {
            if (!Session.IsHost) return;
            ReturnWater = returnWater;
            ReturnSeconds = returnSeconds;
            ChangePhase(phase);
            Broadcast();
        }

        /// <summary>Every machine: the ship has left the island (the game's own leave runs everywhere at once).</summary>
        public static void NoteLeftIsland() { ChangePhase(VoyagePhase.AtSea); }

        private static void ChangePhase(VoyagePhase phase)
        {
            if (Phase == phase) return;
            VoyagePhase old = Phase;
            Phase = phase;
            if (PhaseChanged == null) return;
            foreach (Delegate step in PhaseChanged.GetInvocationList())
            {
                var handler = (Action<VoyagePhase, VoyagePhase>)step;
                Log.Guard("Voyage phase -> " + handler.Method.DeclaringType?.Name, () => handler(old, phase));
            }
        }

        // ---------------------------------------------------------------- network

        private static void Write(Packet p)
        {
            p.Write(HostAllows);
            p.Write(Active);
            p.Write(Ascension);
            p.Write((int)Phase);
            p.Write(Voyages);
            p.Write(BobSlain);
            p.Write(EnderBobSlain);
            p.Write(ReturnWater);
            p.Write(ReturnSeconds);
        }

        public static void Broadcast()
        {
            if (Session.IsHost) ModNet.Broadcast(NetOp.PostGameState, Write);
        }

        private static void SendTo(int client)
        {
            if (Session.IsHost && ModNet.PeerProtocol(client) >= ModNet.PostGameProtocol) ModNet.SendTo(client, NetOp.PostGameState, Write);
        }

        private static void Receive(int sender, Packet packet)
        {
            bool enabled = NetRead.Bool(packet, "enabled");
            bool active = NetRead.Bool(packet, "endless");
            int ascension = NetRead.Int(packet, 0, 999, "ascension");
            var phase = NetRead.Enum<VoyagePhase>(packet, "phase");
            int voyages = NetRead.Int(packet, 0, 100000, "voyages");
            int bob = NetRead.Int(packet, 0, 100000, "bob");
            int ender = NetRead.Int(packet, 0, 100000, "ender bob");
            float water = NetRead.Float(packet, -NetRead.WorldLimit, NetRead.WorldLimit, "water");
            float seconds = NetRead.Float(packet, 0f, 120f, "seconds");
            if (Session.IsHost) return;      // the host's own copy of the message: its state is already current
            bool rose = active && ascension > Ascension && Active;
            HostEnabled = enabled;
            Active = active;
            Ascension = ascension;
            Voyages = voyages;
            BobSlain = bob;
            EnderBobSlain = ender;
            ReturnWater = water;
            ReturnSeconds = seconds;
            ChangePhase(phase);
            if (rose) Log.Info("Ascension " + Ascension + ".");
        }

        // ---------------------------------------------------------------- save (host)

        private static JsonObject Capture()
        {
            var data = new JsonObject();
            CopyInto(data, loadedData);
            // Ender Bob's record is merged the same way, so fields a newer version wrote inside it survive as well.
            var ender = new JsonObject();
            CopyInto(ender, loadedData != null ? loadedData.Obj("enderBob") : null);
            CopyInto(ender, EnderBob.CaptureSave());
            data.Set("version", DataVersion)
                .Set("endless", Active)
                .Set("ascension", Ascension)
                .Set("enteredDay", EnteredDay)
                .Set("voyages", Voyages)
                .Set("bobSlain", BobSlain)
                .Set("enderBobSlain", EnderBobSlain)
                .Set("enderBob", ender);
            return data;
        }

        private static void CopyInto(JsonObject target, JsonObject source)
        {
            if (source == null) return;
            foreach (KeyValuePair<string, JsonNode> entry in source.Entries) target.Set(entry.Key, entry.Value);
        }

        private static void Restore(JsonObject data)
        {
            loadedData = data;
            Active = data.Bool("endless", false);
            Ascension = Active ? Mathf.Clamp(data.Int("ascension", 1), 1, 999) : 0;
            EnteredDay = Active ? Mathf.Max(0, data.Int("enteredDay", Session.Day)) : -1;
            Voyages = Mathf.Max(0, data.Int("voyages", 0));
            BobSlain = Mathf.Max(0, data.Int("bobSlain", 0));
            EnderBobSlain = Mathf.Max(0, data.Int("enderBobSlain", 0));
            Phase = VoyagePhase.Ashore;
            JsonObject ender = data.Obj("enderBob");
            if (ender != null) EnderBob.RestoreSave(ender);
            ProgressionScaler.Recalculate();
            Broadcast();
            if (Active) Log.Info("Endless Ascendant Mode restored at ascension " + Ascension + ".");
        }

        // ---------------------------------------------------------------- HUD

        private void Update()
        {
            // The host's own view of the setting follows its config (it can be reloaded from the test panel); players
            // learn about a change at once.
            if (!Session.IsHost || !Session.InGame) return;
            bool allows = HostAllows;
            if (allows == HostEnabled) return;
            HostEnabled = allows;
            Broadcast();
        }

        private void OnGUI()
        {
            if (!Active || !Session.InGame || Event.current.type != EventType.Repaint || ModalLock.IsOpen) return;
            if (hudStyle == null)
            {
                hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperLeft };
                hudStyle.normal.textColor = new Color(accent.r, accent.g, accent.b, 0.92f);
                hudShadow = new GUIStyle(hudStyle);
                hudShadow.normal.textColor = new Color(0f, 0f, 0f, 0.7f);
            }
            float scale = Screen.height / 1080f;
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            string text = "ASCENSION " + Numeral(Ascension);
            GUI.Label(new Rect(22f, 18f, 400f, 30f), text, hudShadow);
            GUI.Label(new Rect(20f, 16f, 400f, 30f), text, hudStyle);
            GUI.matrix = previous;
        }

        // ---------------------------------------------------------------- text

        private static readonly int[] numeralValues = { 1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1 };
        private static readonly string[] numeralSymbols = { "M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I" };

        /// <summary>Roman numeral (ASCII) for 1 to 3999, the plain number otherwise.</summary>
        public static string Numeral(int value)
        {
            if (value <= 0 || value >= 4000) return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var builder = new StringBuilder();
            for (int i = 0; i < numeralValues.Length; i++)
                while (value >= numeralValues[i])
                {
                    builder.Append(numeralSymbols[i]);
                    value -= numeralValues[i];
                }
            return builder.ToString();
        }
    }
}
