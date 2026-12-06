using System;
using System.Globalization;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.WorldGen;
using Steamworks;
using Steamworks.Data;
using UnityEngine;
using UnityEngine.UI;

namespace MuckAscendant.Systems.Save
{
    /// <summary>
    /// What the host's Steam lobby tells every member: whether a save is being resumed ("Loaded Save: Day X"), the
    /// host's save protocol, and the structure multipliers the island is generated with. While a save is chosen the
    /// lobby settings (seed, difficulty, mode, friendly fire) are the saved ones and cannot be changed.
    /// </summary>
    public static class SaveLobby
    {
        public const string SaveKey = "ma.save";
        public const string ProtocolKey = "ma.protocol";
        public const string WorldGenKey = "ma.worldgen";
        public const string VersionKey = "ma.version";

        private static readonly AccessTools.FieldRef<SteamLobby, Lobby> steamLobby = GameRefs.Field<SteamLobby, Lobby>("currentLobby");

        private static bool TryLobby(out Lobby lobby)
        {
            lobby = default(Lobby);
            try
            {
                if (SteamManager.Instance != null && SteamManager.Instance.currentLobby.Id.Value != 0UL)
                {
                    lobby = SteamManager.Instance.currentLobby;
                    return true;
                }
                if (SteamLobby.Instance != null && steamLobby != null && steamLobby(SteamLobby.Instance).Id.Value != 0UL)
                {
                    lobby = steamLobby(SteamLobby.Instance);
                    return true;
                }
            }
            catch (Exception e) { Log.Debug("Lobby not available: " + e.Message); }
            return false;
        }

        /// <summary>Lobby data of the current lobby, "" if there is none.</summary>
        public static string Get(string key)
        {
            Lobby lobby;
            if (!TryLobby(out lobby)) return "";
            try { return lobby.GetData(key) ?? ""; }
            catch { return ""; }
        }

        public static bool TryWorldGen(out float boss, out float battle, out float chest)
        {
            return WorldGenSettings.TryDecode(Get(WorldGenKey), out boss, out battle, out chest);
        }

        /// <summary>Members whose game does not report this exact mod version (host view of the lobby).</summary>
        public static string MismatchedMembers()
        {
            Lobby lobby;
            if (!TryLobby(out lobby)) return "";
            var names = new System.Collections.Generic.List<string>();
            try
            {
                foreach (Friend member in lobby.Members)
                {
                    if (member.Id.Value == SteamClient.SteamId.Value) continue;
                    if (lobby.GetMemberData(member, VersionKey) != AscendantPlugin.Version) names.Add(SaveSession.Sanitize(member.Name, "?"));
                }
            }
            catch (Exception e) { Log.Debug("Lobby members not readable: " + e.Message); }
            return string.Join(", ", names.ToArray());
        }

        /// <summary>Host: publishes the lobby data for the current choice (a save or a new island).</summary>
        public static void Publish()
        {
            Lobby lobby;
            if (!TryLobby(out lobby)) return;
            try
            {
                if (lobby.Owner.Id.Value != SteamClient.SteamId.Value) return;
                lobby.SetData(ProtocolKey, ModNet.Protocol.ToString(CultureInfo.InvariantCulture));
                JsonObject document = SaveSession.PendingDoc;
                JsonObject worldGen = document != null ? document.Obj("worldGen") : null;
                if (worldGen != null)
                    lobby.SetData(WorldGenKey, WorldGenSettings.Encode(worldGen.Float("bossShrines", 1f), worldGen.Float("battleShrines", 1f), worldGen.Float("lootChests", 1f)));
                else
                    lobby.SetData(WorldGenKey, WorldGenSettings.Encode(ModConfig.BossShrineMultiplier.Value, ModConfig.BattleShrineMultiplier.Value, ModConfig.LootChestMultiplier.Value));
                if (document != null) lobby.SetData(SaveKey, "Day " + SaveSession.PendingDay);
                else lobby.DeleteData(SaveKey);
            }
            catch (Exception e) { Log.Warn("Lobby data could not be set: " + e.Message); }
        }

        // ---------------------------------------------------------------- lobby settings

        private static void SetChoice(UiSettings setting, int value)
        {
            if (setting == null) return;
            Log.Guard("Lobby setting", () => AccessTools.Method(typeof(UiSettings), "UpdateSetting").Invoke(setting, new object[] { value }));
        }

        private static void Lock(Component control, bool locked)
        {
            if (control == null) return;
            foreach (Selectable selectable in control.GetComponentsInChildren<Selectable>(true)) selectable.interactable = !locked;
        }

        /// <summary>Shows the saved settings in the lobby and locks them, or unlocks them again.</summary>
        public static void ApplyLobbySettings()
        {
            LobbySettings settings = LobbySettings.Instance;
            if (settings == null) return;
            JsonObject document = SaveSession.PendingDoc;
            JsonObject saved = document != null ? document.Obj("settings") : null;
            bool locked = saved != null;
            if (locked)
            {
                SetChoice(settings.difficultySetting, Mathf.Clamp(saved.Int("difficulty", 1), 0, 2));
                SetChoice(settings.friendlyFireSetting, Mathf.Clamp(saved.Int("friendlyFire", 0), 0, 1));
                SetChoice(settings.gamemodeSetting, Mathf.Clamp(saved.Int("gameMode", 0), 0, 2));
                if (settings.seed != null) settings.seed.text = saved.Int("seed", 0).ToString(CultureInfo.InvariantCulture);
            }
            Lock(settings.difficultySetting, locked);
            Lock(settings.friendlyFireSetting, locked);
            Lock(settings.gamemodeSetting, locked);
            if (settings.seed != null) settings.seed.interactable = !locked;
        }

        private static void Cancel()
        {
            if (GameManager.instance != null || SaveSession.PendingDoc == null) return;
            SaveSession.CancelPending();
            ApplyLobbySettings();
        }

        // ---------------------------------------------------------------- patches

        [HarmonyPatch(typeof(SteamLobby), "StartLobby")]
        private static class StartLobbyPatch
        {
            private static void Postfix()
            {
                try
                {
                    Publish();
                    ApplyLobbySettings();
                }
                catch (Exception e) { Log.PatchFailed("SteamLobby.StartLobby", e); }
            }
        }

        [HarmonyPatch(typeof(LobbyVisuals), "OpenLobby")]
        private static class OpenLobbyPatch
        {
            private static void Postfix(Lobby lobby)
            {
                try
                {
                    lobby.SetMemberData(VersionKey, AscendantPlugin.Version);
                    ApplyLobbySettings();
                }
                catch (Exception e) { Log.PatchFailed("LobbyVisuals.OpenLobby", e); }
            }
        }

        // The resumed match uses the saved seed and rules whatever the lobby shows.
        [HarmonyPatch(typeof(SteamLobby), "MakeSettings")]
        private static class MakeSettingsPatch
        {
            private static void Postfix(GameSettings __result)
            {
                try
                {
                    JsonObject saved = SaveSession.PendingDoc != null ? SaveSession.PendingDoc.Obj("settings") : null;
                    if (saved == null || __result == null) return;
                    __result.Seed = saved.Int("seed", __result.Seed);
                    __result.difficulty = (GameSettings.Difficulty)Mathf.Clamp(saved.Int("difficulty", (int)__result.difficulty), 0, 2);
                    __result.friendlyFire = (GameSettings.FriendlyFire)Mathf.Clamp(saved.Int("friendlyFire", (int)__result.friendlyFire), 0, 1);
                    __result.gameMode = (GameSettings.GameMode)Mathf.Clamp(saved.Int("gameMode", (int)__result.gameMode), 0, 2);
                    int length = saved.Int("gameLength", (int)__result.gameLength);
                    if (Enum.IsDefined(typeof(GameSettings.GameLength), length)) __result.gameLength = (GameSettings.GameLength)length;
                    // The world generator reads the lobby's multipliers; publish them once more right before the start.
                    Publish();
                }
                catch (Exception e) { Log.PatchFailed("SteamLobby.MakeSettings", e); }
            }
        }

        [HarmonyPatch(typeof(SteamManager), "leaveLobby")]
        private static class LeaveLobbyPatch
        {
            private static void Postfix() { Cancel(); }
        }

        [HarmonyPatch(typeof(MenuUI), "LeaveLobby")]
        private static class MenuLeaveLobbyPatch
        {
            private static void Postfix() { Cancel(); }
        }
    }
}
