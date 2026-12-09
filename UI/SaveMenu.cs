using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Systems.Save;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace MuckAscendant.UI
{
    /// <summary>
    /// Main menu: a Continue button next to Play that opens the save selection screen, and in the lobby a banner that
    /// shows which save is being resumed (and, for the host, who is missing this version of the mod).
    /// </summary>
    public sealed class SaveMenu : MonoBehaviour
    {
        public static SaveMenu Instance { get; private set; }

        private static MenuUI menu;
        private bool open;
        private List<SaveSlotInfo> slots = new List<SaveSlotInfo>();
        private string confirmDelete;
        private string message;
        private Vector2 scroll;
        private float nextLobbyCheck;
        private string lobbySave = "", lobbyMissing = "";
        private GUIStyle titleStyle, nameStyle, detailStyle, buttonStyle, bannerStyle, messageStyle;

        private void Awake() { Instance = this; }

        // ---------------------------------------------------------------- Continue button

        private static void AddContinueButton(MenuUI ui)
        {
            menu = ui;
            if (ui == null || ui.mainUi == null) return;
            Button play = null;
            foreach (Button button in ui.mainUi.GetComponentsInChildren<Button>(true))
            {
                for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                    if (button.onClick.GetPersistentMethodName(i) == "StartLobby") play = button;
                if (play != null) break;
            }
            if (play == null)
            {
                Log.Warn("Main menu: the Play button was not found, so the Continue button is not shown. Saves stay on disk.");
                return;
            }
            if (play.transform.parent.Find("MuckAscendantContinue") != null) return;

            GameObject copy = Instantiate(play.gameObject, play.transform.parent);
            copy.name = "MuckAscendantContinue";
            Button continueButton = copy.GetComponent<Button>();
            continueButton.onClick = new Button.ButtonClickedEvent();
            continueButton.onClick.AddListener(new UnityAction(() => { if (Instance != null) Instance.Open(); }));
            foreach (TextMeshProUGUI text in copy.GetComponentsInChildren<TextMeshProUGUI>(true)) text.text = "Continue";
            foreach (Text text in copy.GetComponentsInChildren<Text>(true)) text.text = "Continue";

            if (play.transform.parent.GetComponent<LayoutGroup>() != null)
                copy.transform.SetSiblingIndex(play.transform.GetSiblingIndex() + 1);
            else
            {
                var playRect = (RectTransform)play.transform;
                var rect = (RectTransform)copy.transform;
                rect.anchoredPosition = playRect.anchoredPosition + new Vector2(playRect.rect.width + 20f, 0f);
            }
        }

        [HarmonyPatch(typeof(MenuUI), "Start")]
        private static class MenuStartPatch
        {
            private static void Postfix(MenuUI __instance)
            {
                try { AddContinueButton(__instance); }
                catch (Exception e) { Log.PatchFailed("MenuUI.Start", e); }
            }
        }

        // ---------------------------------------------------------------- selection screen

        public void Open()
        {
            slots = SaveStore.List();
            confirmDelete = null;
            message = null;
            scroll = Vector2.zero;
            open = true;
            // The menu underneath would otherwise still take the clicks.
            if (menu != null && menu.mainUi != null) menu.mainUi.SetActive(false);
        }

        private void Close()
        {
            open = false;
            if (menu != null && menu.mainUi != null && GameManager.instance == null) menu.mainUi.SetActive(true);
        }

        private void Load(SaveSlotInfo slot)
        {
            string problem;
            if (!SaveSession.SelectForLoad(slot.Id, out problem))
            {
                message = problem ?? "This save cannot be loaded.";
                return;
            }
            Close();
            if (menu != null) menu.StartLobby();
            else if (SteamManager.Instance != null) SteamManager.Instance.StartLobby();
        }

        private void Update()
        {
            if (open && (GameManager.instance != null || menu == null)) open = false;
            if (Time.unscaledTime < nextLobbyCheck) return;
            nextLobbyCheck = Time.unscaledTime + 1f;
            bool inLobby = GameManager.instance == null && menu != null && menu.lobbyUi != null && menu.lobbyUi.activeInHierarchy;
            lobbySave = inLobby ? SaveLobby.Get(SaveLobby.SaveKey) : "";
            lobbyMissing = inLobby && SaveSession.PendingDoc != null ? SaveLobby.MismatchedMembers() : "";
        }

        private void OnGUI()
        {
            try
            {
                if (open) DrawScreen();
                else if (lobbySave.Length > 0) DrawLobbyBanner();
            }
            catch (Exception e) { Log.PatchFailed("SaveMenu.OnGUI", e); }
        }

        private void EnsureStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            titleStyle.normal.textColor = Color.white;
            nameStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            nameStyle.normal.textColor = Color.white;
            detailStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
            detailStyle.normal.textColor = new Color(0.8f, 0.8f, 0.85f);
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 17, fontStyle = FontStyle.Bold };
            bannerStyle = new GUIStyle(GUI.skin.label) { fontSize = 24, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            bannerStyle.normal.textColor = new Color(0.5f, 0.95f, 1f);
            messageStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            messageStyle.normal.textColor = new Color(1f, 0.55f, 0.45f);
        }

        private void DrawLobbyBanner()
        {
            EnsureStyles();
            float w = Screen.width;
            float height = lobbyMissing.Length > 0 ? 74f : 44f;
            Fill(new Rect(w / 2f - 320f, 12f, 640f, height), new Color(0f, 0f, 0f, 0.6f));
            GUI.Label(new Rect(w / 2f - 310f, 14f, 620f, 40f), "Loaded Save: " + lobbySave, bannerStyle);
            if (lobbyMissing.Length > 0)
                GUI.Label(new Rect(w / 2f - 310f, 50f, 620f, 30f), "Not on Muck Ascendant " + AscendantPlugin.Version + ": " + lobbyMissing, messageStyle);
        }

        private void DrawScreen()
        {
            EnsureStyles();
            float w = Screen.width, h = Screen.height;
            Fill(new Rect(0f, 0f, w, h), new Color(0f, 0f, 0f, 0.8f));
            float panelW = Mathf.Min(900f, w - 80f), panelH = Mathf.Min(680f, h - 80f);
            float x = (w - panelW) / 2f, y = (h - panelH) / 2f;
            Fill(new Rect(x, y, panelW, panelH), new Color(0.1f, 0.1f, 0.12f, 0.97f));
            GUI.Label(new Rect(x, y + 12f, panelW, 50f), "Continue", titleStyle);

            float listTop = y + 72f, listHeight = panelH - 72f - 80f;
            if (slots.Count == 0)
                GUI.Label(new Rect(x + 20f, listTop + 40f, panelW - 40f, 80f), "No saved worlds yet. Host a match and use Save Game in the pause menu.", messageStyle);
            else
            {
                const float rowH = 96f;
                Rect view = new Rect(0f, 0f, panelW - 60f, slots.Count * (rowH + 8f));
                scroll = GUI.BeginScrollView(new Rect(x + 20f, listTop, panelW - 40f, listHeight), scroll, view);
                for (int i = 0; i < slots.Count; i++)
                    if (DrawSlot(slots[i], new Rect(0f, i * (rowH + 8f), view.width, rowH))) break;
                GUI.EndScrollView();
            }
            if (!string.IsNullOrEmpty(message)) GUI.Label(new Rect(x + 20f, y + panelH - 76f, panelW - 200f, 60f), message, messageStyle);
            if (GUI.Button(new Rect(x + panelW - 160f, y + panelH - 60f, 140f, 44f), "Close", buttonStyle)) Close();
        }

        /// <summary>One save; returns true when the list changed and drawing must stop for this frame.</summary>
        private bool DrawSlot(SaveSlotInfo slot, Rect row)
        {
            Fill(row, new Color(0.16f, 0.16f, 0.19f, 1f));
            string title = slot.Name + (slot.Day > 0 || slot.Problem == null ? "   -   Day " + slot.Day : "");
            GUI.Label(new Rect(row.x + 12f, row.y + 6f, row.width - 300f, 30f), title, nameStyle);
            var details = new List<string>();
            if (slot.WorldCode.Length > 0) details.Add("Code " + slot.WorldCode);
            if (slot.Difficulty.Length > 0) details.Add(slot.Difficulty);
            if (slot.Mode.Length > 0) details.Add(slot.Mode);
            if (slot.SavedUtc != default(DateTime)) details.Add("Saved " + slot.SavedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            if (slot.Players.Length > 0) details.Add("Players: " + slot.Players);
            string detail = string.Join("   |   ", details.ToArray());
            if (slot.Newer) detail = "Made with a newer Muck Ascendant. Update the mod to load it.";
            else if (slot.Problem != null) detail = slot.Problem + ".";
            GUI.Label(new Rect(row.x + 12f, row.y + 38f, row.width - 300f, 54f), detail, detailStyle);

            float bx = row.x + row.width - 280f, by = row.y + 24f;
            if (confirmDelete == slot.Id)
            {
                GUI.Label(new Rect(bx - 150f, by - 18f, 420f, 20f), "Delete this save and its backup for good?", detailStyle);
                if (GUI.Button(new Rect(bx, by + 4f, 130f, 44f), "Delete", buttonStyle))
                {
                    if (!SaveStore.Delete(slot.Id)) message = "The save could not be deleted.";
                    confirmDelete = null;
                    slots = SaveStore.List();
                    return true;
                }
                if (GUI.Button(new Rect(bx + 140f, by + 4f, 130f, 44f), "Keep", buttonStyle)) confirmDelete = null;
                return false;
            }
            if (slot.Loadable)
            {
                if (GUI.Button(new Rect(bx, by, 130f, 44f), "Load", buttonStyle)) { Load(slot); return true; }
            }
            else if (slot.BackupOnly && slot.HasBackup && !slot.Newer)
            {
                if (GUI.Button(new Rect(bx, by, 130f, 44f), "Use Backup", buttonStyle))
                {
                    message = SaveStore.RestoreBackup(slot.Id) ? "The backup was restored." : "The backup could not be restored.";
                    slots = SaveStore.List();
                    return true;
                }
            }
            if (GUI.Button(new Rect(bx + 140f, by, 130f, 44f), "Delete", buttonStyle)) confirmDelete = slot.Id;
            return false;
        }

        private static void Fill(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
