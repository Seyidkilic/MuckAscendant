using System;
using MuckAscendant.Core;
using MuckAscendant.Systems.Save;
using UnityEngine;

namespace MuckAscendant.UI
{
    /// <summary>"Restoring saved world..." on top of a resumed match until it is back together. Input is held meanwhile.</summary>
    public sealed class RestoreOverlay : MonoBehaviour
    {
        private bool shown;
        private GUIStyle style, detailStyle;

        private void Awake()
        {
            Session.Starting += ResetShown;
            Session.Ended += ResetShown;
        }

        private void OnDestroy()
        {
            Session.Starting -= ResetShown;
            Session.Ended -= ResetShown;
        }

        // A match left (or a new one started) mid-restore must not carry the overlay over. The input lock itself is
        // dropped by ModalLock on the same events, so it is not released here: that would lock the menu's cursor.
        private void ResetShown() { shown = false; }

        private void Update()
        {
            bool wanted = Session.InGame && SaveSession.Restoring;
            if (wanted == shown) return;
            shown = wanted;
            if (shown) ModalLock.Acquire(this, false);
            else ModalLock.Release(this);
        }

        private void OnDisable()
        {
            if (!shown) return;
            shown = false;
            ModalLock.Release(this);
        }

        private void OnGUI()
        {
            if (!shown) return;
            try
            {
                if (style == null)
                {
                    style = new GUIStyle(GUI.skin.label) { fontSize = 34, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                    style.normal.textColor = Color.white;
                    detailStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
                    detailStyle.normal.textColor = new Color(0.75f, 0.85f, 0.95f);
                }
                Color previous = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.7f);
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = previous;
                int dots = 1 + (int)(Time.unscaledTime * 2f) % 3;
                GUI.Label(new Rect(0f, Screen.height * 0.42f, Screen.width, 50f), "Restoring saved world" + new string('.', dots), style);
                GUI.Label(new Rect(0f, Screen.height * 0.42f + 52f, Screen.width, 30f), "Waiting for every player to load", detailStyle);
            }
            catch (Exception e) { Log.PatchFailed("RestoreOverlay.OnGUI", e); }
        }
    }
}
