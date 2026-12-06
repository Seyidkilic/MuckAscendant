using System;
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
    /// Adds "Save Game" and "Save &amp; Quit to Menu" to the pause menu for the host. Other players see a disabled
    /// "Only Host Can Save". The buttons are copies of the menu's own last button, so they match its look.
    /// </summary>
    public static class SavePauseButtons
    {
        private const string SaveName = "MuckAscendantSave", QuitName = "MuckAscendantSaveQuit";
        private static readonly Color Refused = new Color(1f, 0.45f, 0.35f);

        private static Button Template(GameObject pauseUi)
        {
            Button last = null;
            foreach (Button button in pauseUi.GetComponentsInChildren<Button>(true))
            {
                if (button.name == SaveName || button.name == QuitName) continue;
                last = button;
            }
            return last;
        }

        private static Button Ensure(GameObject pauseUi, Button template, string name, int offset)
        {
            Transform existing = template.transform.parent.Find(name);
            if (existing != null) return existing.GetComponent<Button>();
            GameObject copy = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
            copy.name = name;
            Button button = copy.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            if (template.transform.parent.GetComponent<LayoutGroup>() != null)
                copy.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + offset);
            else
            {
                var rect = (RectTransform)copy.transform;
                var source = (RectTransform)template.transform;
                rect.anchoredPosition = source.anchoredPosition - new Vector2(0f, (source.rect.height + 12f) * offset);
            }
            return button;
        }

        private static void Label(Button button, string text)
        {
            foreach (TextMeshProUGUI label in button.GetComponentsInChildren<TextMeshProUGUI>(true)) label.text = text;
            foreach (Text label in button.GetComponentsInChildren<Text>(true)) label.text = text;
        }

        private static void Refresh(OtherInput input)
        {
            if (input == null || input.pauseUi == null || GameManager.instance == null) return;
            Button template = Template(input.pauseUi);
            if (template == null)
            {
                Log.Limited("Pause buttons", "Pause menu: no button to copy, the save buttons are not shown.", false);
                return;
            }
            Button save = Ensure(input.pauseUi, template, SaveName, 1);
            Button quit = Ensure(input.pauseUi, template, QuitName, 2);
            save.onClick.RemoveAllListeners();
            quit.onClick.RemoveAllListeners();

            if (!Session.IsHost)
            {
                Label(save, "Only Host Can Save");
                save.interactable = false;
                quit.gameObject.SetActive(false);
                return;
            }
            Label(save, "Save Game");
            Label(quit, "Save & Quit to Menu");
            quit.gameObject.SetActive(true);
            string reason = SaveSession.BlockedReason(true);
            save.interactable = quit.interactable = reason == null;
            save.onClick.AddListener(new UnityAction(() => Run(false)));
            quit.onClick.AddListener(new UnityAction(() => Run(true)));
        }

        private static void Run(bool quit)
        {
            string reason = SaveSession.RequestSave(quit);
            if (reason != null) Banners.Local("Cannot Save", reason, Refused, 4f);
        }

        [HarmonyPatch(typeof(OtherInput), "Pause")]
        private static class PausePatch
        {
            private static void Postfix(OtherInput __instance)
            {
                try { Refresh(__instance); }
                catch (Exception e) { Log.PatchFailed("OtherInput.Pause", e); }
            }
        }
    }
}
