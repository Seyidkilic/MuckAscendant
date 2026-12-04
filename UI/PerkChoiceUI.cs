using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckIlkMod.Core;
using MuckIlkMod.Items;
using UnityEngine;

namespace MuckIlkMod.UI
{
    /// <summary>"Pick one of three" powerup window, used by loot chests (host) and by the Void Heart.</summary>
    public sealed class PerkChoiceUI : MonoBehaviour
    {
        public static PerkChoiceUI Instance { get; private set; }

        private const float OpenDelay = 0.35f;

        private readonly List<Powerup> choices = new List<Powerup>();
        private readonly GUIContent[] buttons = { new GUIContent("Seç (1)"), new GUIContent("Seç (2)"), new GUIContent("Seç (3)") };
        private string title;
        private Action<Powerup> onChosen;
        private bool open;
        private float openedAt;

        private GUIStyle titleStyle, nameStyle, descriptionStyle, buttonStyle;

        private void Awake()
        {
            Instance = this;
            enabled = false;
            Session.Starting += Abort;
            Session.Ended += Abort;
        }

        public bool IsOpen { get { return open; } }

        public bool Show(string heading, List<Powerup> options, Action<Powerup> chosen)
        {
            if (open || options == null || options.Count == 0) return false;
            choices.Clear();
            for (int i = 0; i < options.Count && i < buttons.Length; i++) choices.Add(options[i]);
            title = heading;
            onChosen = chosen;
            open = enabled = true;
            openedAt = Time.unscaledTime;
            ModalLock.Acquire(this, true);
            return true;
        }

        private void Abort()
        {
            open = enabled = false;
            choices.Clear();
            onChosen = null;
        }

        private void Update()
        {
            ModalLock.FreeCursor();
            if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) Choose(0);
            else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) Choose(1);
            else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) Choose(2);
        }

        public void Choose(int index)
        {
            // The short delay keeps a click that was meant for the fight from picking a card blindly.
            if (!open || index < 0 || index >= choices.Count || Time.unscaledTime - openedAt < OpenDelay) return;
            Powerup powerup = choices[index];
            Action<Powerup> callback = onChosen;
            Abort();
            ModalLock.Release(this);
            if (callback != null) Log.Guard("Powerup choice", () => callback(powerup));
        }

        private void OnGUI()
        {
            if (!open) return;
            EnsureStyles();
            float w = Screen.width, h = Screen.height;

            Fill(new Rect(0f, 0f, w, h), new Color(0f, 0f, 0f, 0.65f));
            GUI.Label(new Rect(0f, h * 0.08f, w, 60f), title, titleStyle);

            int n = choices.Count;
            const float gap = 30f, pad = 15f, buttonHeight = 48f;
            float cardW = Mathf.Min(300f, (w - 120f - gap * (n - 1)) / n);
            float cardH = Mathf.Min(430f, h * 0.65f);
            float x0 = (w - (n * cardW + (n - 1) * gap)) / 2f, y0 = h * 0.2f;

            for (int i = 0; i < n; i++)
            {
                Powerup powerup = choices[i];
                float x = x0 + i * (cardW + gap);
                Color tier = powerup.GetOutlineColor();
                Fill(new Rect(x - 3f, y0 - 3f, cardW + 6f, cardH + 6f), tier);
                Fill(new Rect(x, y0, cardW, cardH), new Color(0.1f, 0.1f, 0.12f, 1f));

                float icon = Mathf.Min(cardW * 0.45f, 128f);
                DrawSprite(new Rect(x + (cardW - icon) / 2f, y0 + pad, icon, icon), powerup.sprite);
                float nameY = y0 + pad + icon + 8f;
                nameStyle.normal.textColor = tier;
                GUI.Label(new Rect(x + pad, nameY, cardW - pad * 2f, 60f), powerup.name, nameStyle);
                float textY = nameY + 62f;
                GUI.Label(new Rect(x + pad, textY, cardW - pad * 2f, Mathf.Max(20f, y0 + cardH - textY - buttonHeight - pad * 2f)), powerup.description, descriptionStyle);

                if (!GUI.Button(new Rect(x + pad, y0 + cardH - buttonHeight - pad, cardW - pad * 2f, buttonHeight), buttons[i], buttonStyle)) continue;
                Choose(i);
                return;
            }
        }

        private void EnsureStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 36, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            titleStyle.normal.textColor = Color.white;
            nameStyle = new GUIStyle(GUI.skin.label) { fontSize = 24, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            descriptionStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.UpperCenter, wordWrap = true, richText = true };
            descriptionStyle.normal.textColor = Color.white;
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 20, fontStyle = FontStyle.Bold };
        }

        private static void Fill(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private static void DrawSprite(Rect rect, Sprite sprite)
        {
            if (sprite == null || sprite.texture == null) return;
            Texture2D texture = sprite.texture;
            Rect source = sprite.rect;
            GUI.DrawTextureWithTexCoords(rect, texture, new Rect(source.x / texture.width, source.y / texture.height, source.width / texture.width, source.height / texture.height));
        }

        /// <summary>Drops a powerup for everyone, the same way the game's chests do.</summary>
        public static void DropPowerup(int powerupId, Vector3 position)
        {
            int objectId = ItemManager.Instance.GetNextId();
            ItemManager.Instance.DropPowerupAtPosition(powerupId, position, objectId);
            ServerSend.DropPowerupAtPosition(powerupId, objectId, position);
        }

        // Chests opened by other players keep the game's random reward: the choice window needs the host's machine.
        [HarmonyPatch(typeof(LootContainerInteract), "ServerExecute")]
        private static class LootContainerPatch
        {
            private static bool Prefix(LootContainerInteract __instance, int fromClient)
            {
                if (!ModConfig.PerkChoiceOnChests.Value || !LocalClient.serverOwner || Instance == null || __instance.testPowerup) return true;
                if (LocalClient.instance == null || fromClient != LocalClient.instance.myId || ItemManager.Instance == null) return true;

                List<Powerup> options = RandomOptions(3);
                Vector3 position = __instance.transform.position;
                return !Instance.Show("Bir özellik seç", options, p => DropPowerup(p.id, position));
            }

            private static List<Powerup> RandomOptions(int count)
            {
                var pool = new List<Powerup>();
                foreach (Powerup powerup in ItemManager.Instance.allPowerups.Values)
                    if (powerup != null && !CharmRegistry.IsCharm(powerup)) pool.Add(powerup);
                var result = new List<Powerup>();
                while (result.Count < count && pool.Count > 0)
                {
                    int pick = UnityEngine.Random.Range(0, pool.Count);
                    result.Add(pool[pick]);
                    pool.RemoveAt(pick);
                }
                return result;
            }
        }
    }
}
