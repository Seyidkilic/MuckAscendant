using System.Globalization;
using MuckAscendant.Bosses;
using MuckAscendant.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MuckAscendant.UI
{
    /// <summary>
    /// Wide health bar of the raid boss at the top of the screen: name and phase, a pale trail showing recent damage, a
    /// marker at the enrage threshold and a pulse while the boss cannot be hurt. Replaces the game's own boss bar.
    /// </summary>
    public sealed class BossBarView : MonoBehaviour
    {
        private const float Width = 860f, Height = 30f;
        private static readonly Color calm = new Color(0.62f, 0.22f, 1f), angry = new Color(1f, 0.16f, 0.36f), shielded = new Color(0.65f, 0.68f, 0.78f);

        private CanvasGroup group;
        private RectTransform fill, trail, marker;
        private Image fillImage, frame;
        private TextMeshProUGUI title, phase, numbers;
        private CanvasGroup vanilla;
        private float trailValue = 1f, shownHp = -1f;
        private RaidState shownState = RaidState.None;

        public void Build(HudCanvas hud)
        {
            RectTransform root = HudCanvas.Place(HudCanvas.Panel("Content", transform), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -26f), new Vector2(Width, 100f));
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;

            title = hud.AddText("Name", root, 40f, Color.white, TextAlignmentOptions.Center);
            HudCanvas.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(Width, 46f));
            title.fontStyle = FontStyles.Bold;
            title.characterSpacing = 8f;
            title.outlineWidth = 0.16f;
            title.outlineColor = new Color32(0, 0, 0, 255);

            RectTransform bar = HudCanvas.Place(HudCanvas.Panel("Bar", root), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -50f), new Vector2(Width, Height));
            frame = HudCanvas.AddImage("Frame", bar, calm);
            frame.rectTransform.offsetMin = new Vector2(-4f, -4f);
            frame.rectTransform.offsetMax = new Vector2(4f, 4f);
            HudCanvas.AddImage("Back", bar, new Color(0.07f, 0.04f, 0.11f, 1f));
            trail = HudCanvas.AddImage("Trail", bar, new Color(1f, 0.92f, 0.75f, 0.9f)).rectTransform;
            fillImage = HudCanvas.AddImage("Fill", bar, calm);
            fill = fillImage.rectTransform;
            Image shine = HudCanvas.AddImage("Shine", bar, new Color(1f, 1f, 1f, 0.12f));
            shine.rectTransform.anchorMin = new Vector2(0f, 0.55f);
            marker = HudCanvas.AddImage("Marker", bar, new Color(1f, 1f, 1f, 0.9f)).rectTransform;

            numbers = hud.AddText("Numbers", bar, 23f, Color.white, TextAlignmentOptions.Center);
            numbers.fontStyle = FontStyles.Bold;
            numbers.outlineWidth = 0.12f;
            numbers.outlineColor = new Color32(0, 0, 0, 255);
            phase = hud.AddText("Phase", root, 25f, Color.white, TextAlignmentOptions.Center);
            HudCanvas.Place(phase.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -86f), new Vector2(Width, 32f));
            phase.fontStyle = FontStyles.Bold;
            phase.outlineWidth = 0.1f;
            phase.outlineColor = new Color32(0, 0, 0, 255);
            SetSpan(fill, 1f);
            SetSpan(trail, 1f);
        }

        private static void SetSpan(RectTransform rect, float value)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(Mathf.Clamp01(value), 1f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private void Update()
        {
            EliteMob boss = RaidBoss.Current;
            bool visible = boss != null && boss.Hitable != null;
            group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, Time.unscaledDeltaTime * 2f);
            HideVanilla(visible);
            if (!visible)
            {
                shownState = RaidState.None;
                shownHp = -1f;
                return;
            }

            RaidState state = RaidBoss.State;
            if (state != shownState) ShowState(state);

            float value = Mathf.Clamp01(boss.Hitable.hp / (float)Mathf.Max(1, boss.Hitable.maxHp));
            SetSpan(fill, value);
            trailValue = trailValue < value ? value : Mathf.MoveTowards(trailValue, value, Time.deltaTime * Mathf.Max(0.04f, (trailValue - value) * 1.5f));
            SetSpan(trail, trailValue);
            if (boss.Hitable.hp != shownHp)
            {
                shownHp = boss.Hitable.hp;
                numbers.text = boss.Hitable.hp.ToString("N0", CultureInfo.InvariantCulture) + " / " + boss.Hitable.maxHp.ToString("N0", CultureInfo.InvariantCulture);
            }
            if (RaidBoss.Immune) fillImage.color = Color.Lerp(shielded * 0.7f, shielded, 0.5f + 0.5f * Mathf.Sin(Time.time * 9f));
        }

        private void ShowState(RaidState state)
        {
            if (shownState == RaidState.None) trailValue = 1f;
            shownState = state;
            bool enraged = state == RaidState.Enraged;
            Color color = enraged ? angry : calm;
            title.text = RaidBoss.Current.Def.Name.ToUpperInvariant();
            title.color = Color.Lerp(color, Color.white, 0.55f);
            frame.color = Color.Lerp(color, Color.black, 0.25f);
            fillImage.color = color;
            phase.color = Color.Lerp(color, Color.white, 0.5f);
            phase.text = state == RaidState.Transition ? "IMMUNE - GET AWAY!" : enraged ? "ENRAGED" : state == RaidState.Intro ? "AWAKENING" : "PHASE 1";

            float threshold = ModConfig.RaidBossEnrageThreshold.Value;
            marker.gameObject.SetActive(!enraged);
            marker.anchorMin = new Vector2(threshold, 0f);
            marker.anchorMax = new Vector2(threshold, 1f);
            marker.offsetMin = new Vector2(-1.5f, -6f);
            marker.offsetMax = new Vector2(1.5f, 6f);
        }

        // The game fades its bar by scaling it every frame, so it is hidden through its own group instead.
        private void HideVanilla(bool hide)
        {
            if (vanilla == null)
            {
                if (!hide || BossUI.Instance == null || BossUI.Instance.layout == null) return;
                GameObject layout = BossUI.Instance.layout.gameObject;
                vanilla = layout.GetComponent<CanvasGroup>();
                if (vanilla == null) vanilla = layout.AddComponent<CanvasGroup>();
            }
            float alpha = hide ? 0f : 1f;
            if (vanilla.alpha != alpha) vanilla.alpha = alpha;
        }
    }
}
