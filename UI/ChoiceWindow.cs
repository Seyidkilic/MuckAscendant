using System;
using System.Collections.Generic;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.UI
{
    /// <summary>One card of a <see cref="ChoiceWindow"/>.</summary>
    public sealed class ChoiceOption
    {
        public string Heading;
        public string Description;
        public Color Accent = Color.white;
        /// <summary>Shown instead of the button when the option cannot be taken right now.</summary>
        public string Locked;
        public Action Chosen;
    }

    /// <summary>
    /// A decision with a few large cards (the ship's wheel, the end of a voyage). Keys 1 to n pick a card; a window that
    /// can be cancelled also closes with Escape. Only one window is open at a time.
    /// </summary>
    public sealed class ChoiceWindow : MonoBehaviour
    {
        public static ChoiceWindow Instance { get; private set; }

        private const float OpenDelay = 0.4f;
        private const int MaxOptions = 3;

        private readonly List<ChoiceOption> options = new List<ChoiceOption>();
        private string title, subtitle;
        private bool cancellable, open;
        private Action onCancelled;
        private float openedAt;
        private GUIStyle titleStyle, subtitleStyle, headingStyle, textStyle, buttonStyle, lockedStyle, hintStyle;

        private void Awake()
        {
            Instance = this;
            enabled = false;
            Session.Starting += Abort;
            Session.Ended += Abort;
        }

        public bool IsOpen { get { return open; } }

        /// <summary>Opens the window. Returns false if it is already open or there is nothing to choose.</summary>
        public bool Show(string heading, string detail, IList<ChoiceOption> choices, bool canCancel, Action cancelled = null)
        {
            if (open || choices == null || choices.Count == 0 || PerkChoiceUI.Instance != null && PerkChoiceUI.Instance.IsOpen) return false;
            options.Clear();
            for (int i = 0; i < choices.Count && i < MaxOptions; i++) options.Add(choices[i]);
            title = heading;
            subtitle = detail;
            cancellable = canCancel;
            onCancelled = cancelled;
            open = enabled = true;
            openedAt = Time.unscaledTime;
            ModalLock.Acquire(this, true);
            return true;
        }

        private void Abort()
        {
            open = enabled = false;
            options.Clear();
            onCancelled = null;
        }

        /// <summary>Closes the window without a choice.</summary>
        public void Cancel()
        {
            if (!open) return;
            Action callback = onCancelled;
            Abort();
            ModalLock.Release(this);
            if (callback != null) Log.Guard("Choice cancelled", callback);
        }

        private void Update()
        {
            if (!open) return;
            if (GameManager.instance == null || GameManager.state != GameManager.GameState.Playing)
            {
                Cancel();
                return;
            }
            ModalLock.FreeCursor();
            if (cancellable && Input.GetKeyDown(KeyCode.Escape)) Cancel();
            else if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1)) Choose(0);
            else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2)) Choose(1);
            else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3)) Choose(2);
        }

        public void Choose(int index)
        {
            if (!open || index < 0 || index >= options.Count || Time.unscaledTime - openedAt < OpenDelay) return;
            ChoiceOption option = options[index];
            if (option == null || option.Locked != null) return;
            Abort();
            ModalLock.Release(this);
            if (option.Chosen != null) Log.Guard("Choice '" + option.Heading + "'", option.Chosen);
        }

        private void OnGUI()
        {
            if (!open) return;
            try { Draw(); }
            catch (Exception e) { Log.PatchFailed("ChoiceWindow.OnGUI", e); }
        }

        private void Draw()
        {
            EnsureStyles();
            float w = Screen.width, h = Screen.height;
            Fill(new Rect(0f, 0f, w, h), new Color(0f, 0f, 0f, 0.7f));
            GUI.Label(new Rect(0f, h * 0.08f, w, 60f), title, titleStyle);
            if (!string.IsNullOrEmpty(subtitle)) GUI.Label(new Rect(w * 0.15f, h * 0.08f + 58f, w * 0.7f, 50f), subtitle, subtitleStyle);

            int n = options.Count;
            const float gap = 34f, pad = 18f, buttonHeight = 50f;
            float cardW = Mathf.Min(360f, (w - 120f - gap * (n - 1)) / n);
            float cardH = Mathf.Min(360f, h * 0.55f);
            float x0 = (w - (n * cardW + (n - 1) * gap)) / 2f, y0 = h * 0.26f;

            for (int i = 0; i < n; i++)
            {
                ChoiceOption option = options[i];
                float x = x0 + i * (cardW + gap);
                bool locked = option.Locked != null;
                Color accent = locked ? Color.Lerp(option.Accent, Color.gray, 0.65f) : option.Accent;
                Fill(new Rect(x - 3f, y0 - 3f, cardW + 6f, cardH + 6f), accent);
                Fill(new Rect(x, y0, cardW, cardH), new Color(0.07f, 0.07f, 0.1f, 1f));
                Fill(new Rect(x, y0, cardW, 6f), accent);

                headingStyle.normal.textColor = Color.Lerp(accent, Color.white, 0.35f);
                GUI.Label(new Rect(x + pad, y0 + pad + 6f, cardW - pad * 2f, 70f), option.Heading, headingStyle);
                float textY = y0 + pad + 84f;
                GUI.Label(new Rect(x + pad, textY, cardW - pad * 2f, y0 + cardH - textY - buttonHeight - pad * 2f), option.Description, textStyle);

                var button = new Rect(x + pad, y0 + cardH - buttonHeight - pad, cardW - pad * 2f, buttonHeight);
                if (locked)
                {
                    GUI.Label(button, option.Locked, lockedStyle);
                    continue;
                }
                if (!GUI.Button(button, "Choose [" + (i + 1) + "]", buttonStyle)) continue;
                Choose(i);
                return;
            }
            if (cancellable) GUI.Label(new Rect(0f, y0 + cardH + 24f, w, 30f), "Esc - not yet", hintStyle);
        }

        private void EnsureStyles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 38, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            titleStyle.normal.textColor = Color.white;
            subtitleStyle = new GUIStyle(GUI.skin.label) { fontSize = 19, alignment = TextAnchor.UpperCenter, wordWrap = true };
            subtitleStyle.normal.textColor = new Color(0.85f, 0.85f, 0.9f);
            headingStyle = new GUIStyle(GUI.skin.label) { fontSize = 27, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            textStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, alignment = TextAnchor.UpperCenter, wordWrap = true, richText = true };
            textStyle.normal.textColor = Color.white;
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 20, fontStyle = FontStyle.Bold };
            lockedStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Italic, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            lockedStyle.normal.textColor = new Color(1f, 0.6f, 0.5f);
            hintStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter };
            hintStyle.normal.textColor = new Color(0.75f, 0.75f, 0.8f);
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
