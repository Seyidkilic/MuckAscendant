using System.Globalization;
using MuckAscendant.Bosses;
using MuckAscendant.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MuckAscendant.UI
{
    /// <summary>
    /// Wide health bar of the raid bosses (Void Sovereign, Ender Bob, Sky Warden) at the top of the screen: name and phase, a pale
    /// trail showing recent damage, a marker at the next phase threshold and a pulse while the boss cannot be hurt.
    /// Replaces the game's own boss bar.
    /// </summary>
    public sealed class BossBarView : MonoBehaviour
    {
        private const float Width = 860f, Height = 30f;
        private static readonly Color calm = new Color(0.62f, 0.22f, 1f), angry = new Color(1f, 0.16f, 0.36f), shielded = new Color(0.65f, 0.68f, 0.78f);
        private static readonly Color heaven = new Color(1f, 0.76f, 0.26f);
        private static readonly Color abyss = new Color(0.10f, 0.78f, 0.72f);

        private CanvasGroup group;
        private RectTransform fill, trail, marker;
        private Image fillImage, frame;
        private TextMeshProUGUI title, phase, numbers;
        private CanvasGroup vanilla;
        private float trailValue = 1f, shownHp = -1f;
        private int shownState = -1;
        private EliteMob shownBoss;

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

        private static bool EnderShown { get { return RaidBoss.Current == null && EnderBob.Current != null; } }

        private void Update()
        {
            EliteMob boss = RaidBoss.Current ?? EnderBob.Current ?? (WorldGen.Skyrealm.LocalPlayerInside ? WardenFight.Current : null);
            bool visible = boss != null && boss.Hitable != null;
            group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, Time.unscaledDeltaTime * 2f);
            HideVanilla(visible);
            if (!visible)
            {
                shownState = -1;
                shownBoss = null;
                shownHp = -1f;
                return;
            }

            int state = EnderShown ? 100 + (int)EnderBob.State : (int)(boss == RaidBoss.Current ? RaidBoss.State : WardenFight.State);
            if (state != shownState || boss != shownBoss) ShowState(boss, state);

            float value = Mathf.Clamp01(boss.Hitable.hp / (float)Mathf.Max(1, boss.Hitable.maxHp));
            SetSpan(fill, value);
            trailValue = trailValue < value ? value : Mathf.MoveTowards(trailValue, value, Time.deltaTime * Mathf.Max(0.04f, (trailValue - value) * 1.5f));
            SetSpan(trail, trailValue);
            if (boss.Hitable.hp != shownHp)
            {
                shownHp = boss.Hitable.hp;
                numbers.text = boss.Hitable.hp.ToString("N0", CultureInfo.InvariantCulture) + " / " + boss.Hitable.maxHp.ToString("N0", CultureInfo.InvariantCulture);
            }
            if (EliteMob.IsImmune(boss)) fillImage.color = Color.Lerp(shielded * 0.7f, shielded, 0.5f + 0.5f * Mathf.Sin(Time.time * 9f));
        }

        private void ShowState(EliteMob boss, int state)
        {
            if (shownState < 0 || boss != shownBoss) trailValue = 1f;
            shownState = state;
            shownBoss = boss;
            bool enraged;
            Color color;
            float threshold;
            if (EnderShown)
            {
                EnderBobState ender = EnderBob.State;
                enraged = ender == EnderBobState.Enraged;
                color = enraged ? angry : ender == EnderBobState.Abyss ? Color.Lerp(abyss, calm, 0.45f) : abyss;
                threshold = EnderBob.NextThreshold;
                phase.text = ender == EnderBobState.Shift ? "IMMUNE - THE TIDE TURNS" : enraged ? "PHASE 3 - ENRAGED"
                    : ender == EnderBobState.Abyss ? "PHASE 2 - THE ABYSS" : ender == EnderBobState.Intro ? "AWAKENING" : "PHASE 1";
            }
            else
            {
                bool warden = boss.Def.Kind == ArchetypeKind.SkyWarden;
                RaidState raid = warden ? WardenFight.State : RaidBoss.State;
                enraged = raid == RaidState.Enraged;
                color = enraged ? angry : warden ? heaven : calm;
                threshold = enraged ? -1f : warden ? 0.5f : ModConfig.RaidBossEnrageThreshold.Value;
                phase.text = raid == RaidState.Transition ? "IMMUNE - GET AWAY!" : enraged ? "ENRAGED" : raid == RaidState.Intro ? "AWAKENING" : "PHASE 1";
            }
            title.text = boss.Def.Name.ToUpperInvariant();
            title.color = Color.Lerp(color, Color.white, 0.55f);
            frame.color = Color.Lerp(color, Color.black, 0.25f);
            fillImage.color = color;
            phase.color = Color.Lerp(color, Color.white, 0.5f);

            marker.gameObject.SetActive(threshold > 0f);
            if (threshold <= 0f) return;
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
