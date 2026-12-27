using MuckAscendant.Core;
using MuckAscendant.Items;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MuckAscendant.UI
{
    /// <summary>
    /// Root of this mod's on-screen elements. It lives in the match scene (so it disappears with it), uses the game's
    /// own fonts and never blocks clicks. All elements are laid out for 1920x1080 and scale with the screen.
    /// </summary>
    public sealed class HudCanvas : MonoBehaviour
    {
        private static HudCanvas instance;

        public Canvas Canvas { get; private set; }
        public BannerView Banner { get; private set; }
        public CooldownView Cooldowns { get; private set; }

        private TMP_FontAsset heavy;

        /// <summary>Null outside a match.</summary>
        public static HudCanvas Get()
        {
            if (instance != null) return instance;
            if (BossUI.Instance == null) return null;
            var go = new GameObject("MuckAscendant HUD", typeof(RectTransform));
            instance = go.AddComponent<HudCanvas>();
            instance.Build();
            return instance;
        }

        private void Build()
        {
            Canvas = gameObject.AddComponent<Canvas>();
            Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Behind the game's own HUD: banners never cover menus, the boss bar or the chat.
            UiController ui = UiController.Instance;
            Canvas.sortingOrder = (ui != null && ui.canvas != null ? ui.canvas.sortingOrder : 0) - 1;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            heavy = BossUI.Instance.bossName != null ? BossUI.Instance.bossName.font : TMP_Settings.defaultFontAsset;
            Banner = Panel("Banner", transform).gameObject.AddComponent<BannerView>();
            Banner.Build(this);
            Cooldowns = Panel("Cooldowns", transform).gameObject.AddComponent<CooldownView>();
            Cooldowns.Build(this);
            Panel("BossBar", transform).gameObject.AddComponent<BossBarView>().Build(this);
            Panel("OpUps", transform).gameObject.AddComponent<OpBarView>().Build(this);
        }

        private void Update()
        {
            // Follows the game's own "hide HUD" shortcut.
            UiController ui = UiController.Instance;
            bool visible = ui == null || ui.canvas == null || ui.canvas.enabled;
            if (Canvas.enabled != visible) Canvas.enabled = visible;
        }

        private void OnDestroy() { if (instance == this) instance = null; }

        /// <summary>A child that fills its parent.</summary>
        public static RectTransform Panel(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return rect;
        }

        public static RectTransform Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        public static Image AddImage(string name, Transform parent, Color color, Sprite sprite = null)
        {
            var image = Panel(name, parent).gameObject.AddComponent<Image>();
            image.color = color;
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }

        public TextMeshProUGUI AddText(string name, Transform parent, float size, Color color, TextAlignmentOptions alignment)
        {
            var text = Panel(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            if (heavy != null) text.font = heavy;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.raycastTarget = false;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }
    }

    /// <summary>Creates the HUD as soon as a match is running.</summary>
    public sealed class HudSpawner : MonoBehaviour
    {
        private float nextCheck;

        private void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 1f;
            if (Session.InGame) HudCanvas.Get();
        }
    }

    /// <summary>Cinematic announcement: letterbox bars slide in, a title with an accent line fades through the centre.</summary>
    public sealed class BannerView : MonoBehaviour
    {
        private const float SlideTime = 0.45f;
        private const float BarHeight = 92f;

        private RectTransform top, bottom, line;
        private Image lineImage;
        private CanvasGroup textGroup;
        private TextMeshProUGUI title, subtitle;
        private float started, duration;

        public void Build(HudCanvas hud)
        {
            top = Bar("Top", 1f);
            bottom = Bar("Bottom", 0f);

            RectTransform group = HudCanvas.Panel("Text", transform);
            HudCanvas.Place(group, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 215f), new Vector2(1600f, 220f));
            textGroup = group.gameObject.AddComponent<CanvasGroup>();

            // Soft dark band, so the text stays readable in front of a bright sky.
            Image band = HudCanvas.AddImage("Band", group, new Color(0f, 0f, 0f, 0.5f), SoftBand());
            HudCanvas.Place(band.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 30f), new Vector2(1500f, 240f));

            title = hud.AddText("Title", group, 74f, Color.white, TextAlignmentOptions.Center);
            HudCanvas.Place(title.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(1600f, 100f));
            title.fontStyle = FontStyles.Bold;
            title.characterSpacing = 6f;

            lineImage = HudCanvas.AddImage("Line", group, Color.white);
            line = HudCanvas.Place(lineImage.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 0.5f), new Vector2(0f, -112f), new Vector2(0f, 4f));

            subtitle = hud.AddText("Subtitle", group, 32f, new Color(0.92f, 0.92f, 0.95f), TextAlignmentOptions.Center);
            HudCanvas.Place(subtitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -126f), new Vector2(1600f, 50f));
            gameObject.SetActive(false);
        }

        private static Sprite softBand;

        private static Sprite SoftBand()
        {
            if (softBand != null) return softBand;
            const int width = 128, height = 32;
            var pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    pixels[y * width + x] = new Color(1f, 1f, 1f, Mathf.Sin(Mathf.PI * (x + 0.5f) / width) * Mathf.Sin(Mathf.PI * (y + 0.5f) / height));
            return softBand = IconFactory.ToSprite("BannerBand", pixels, width, height, new Vector2(0.5f, 0.5f), 100f, Vector4.zero);
        }

        private RectTransform Bar(string name, float side)
        {
            Image bar = HudCanvas.AddImage(name, transform, new Color(0f, 0f, 0f, 0.82f));
            RectTransform rect = bar.rectTransform;
            rect.anchorMin = new Vector2(0f, side);
            rect.anchorMax = new Vector2(1f, side);
            rect.pivot = new Vector2(0.5f, side);
            rect.sizeDelta = new Vector2(0f, BarHeight);
            return rect;
        }

        public void Show(string heading, string detail, Color accent, float seconds)
        {
            // Invariant on purpose: a Turkish system turns i into a dotted capital that the game's font does not have.
            title.text = heading.ToUpperInvariant();
            title.color = Color.Lerp(accent, Color.white, 0.15f);
            title.outlineWidth = 0.18f;
            title.outlineColor = new Color32(0, 0, 0, 230);
            subtitle.text = detail ?? "";
            lineImage.color = accent;
            started = Time.unscaledTime;
            duration = Mathf.Max(seconds, SlideTime * 2f + 0.5f);
            gameObject.SetActive(true);
            Apply(0f);
        }

        private void Update()
        {
            float time = Time.unscaledTime - started;
            if (time >= duration) gameObject.SetActive(false);
            else Apply(time);
        }

        private void Apply(float time)
        {
            float visible = Mathf.SmoothStep(0f, 1f, Mathf.Min(time, duration - time) / SlideTime);
            float hidden = (1f - visible) * BarHeight;
            top.anchoredPosition = new Vector2(0f, hidden);
            bottom.anchoredPosition = new Vector2(0f, -hidden);
            textGroup.alpha = visible;
            line.sizeDelta = new Vector2(760f * Mathf.SmoothStep(0f, 1f, time / (SlideTime * 2f)), 4f);
            title.rectTransform.localScale = Vector3.one * (1f + 0.035f * time / duration);
        }
    }

    public static class Banners
    {
        public static void Init()
        {
            ModNet.OnClient(NetOp.Banner, (sender, packet) =>
            {
                string heading = NetRead.Text(packet, 80, "heading"), detail = NetRead.Text(packet, 160, "detail");
                Vector3 rgb = NetRead.Vector(packet, 4f, "colour");
                float seconds = NetRead.Float(packet, 0f, 60f, "duration");
                if (Session.InGame) Local(heading, detail, new Color(rgb.x, rgb.y, rgb.z), seconds);
            });
        }

        /// <summary>Host: shows a banner to every player. ASCII text only (the game's packets are ASCII).</summary>
        public static void Everyone(string heading, string detail, Color accent, float seconds = 5f)
        {
            ModNet.Broadcast(NetOp.Banner, p =>
            {
                p.Write(heading);
                p.Write(detail ?? "");
                p.Write(new Vector3(accent.r, accent.g, accent.b));
                p.Write(seconds);
            });
        }

        /// <summary>Host: shows a banner to one player (the host included). ASCII text only.</summary>
        public static void To(int client, string heading, string detail, Color accent, float seconds = 5f)
        {
            ModNet.SendTo(client, NetOp.Banner, p =>
            {
                p.Write(heading);
                p.Write(detail ?? "");
                p.Write(new Vector3(accent.r, accent.g, accent.b));
                p.Write(seconds);
            });
        }

        public static void Local(string heading, string detail, Color accent, float seconds = 5f)
        {
            if (!ModConfig.ShowBanners.Value) return;
            HudCanvas hud = HudCanvas.Get();
            if (hud != null) hud.Banner.Show(heading, detail, accent, seconds);
        }
    }
}
