using MuckAscendant.Core;
using TMPro;
using UnityEngine;

namespace MuckAscendant.UI
{
    /// <summary>Coloured status words in the world (RESIST, SLOWED, AEGIS...). Pooled, always facing the camera.</summary>
    public sealed class FloatingText : MonoBehaviour
    {
        private const int PoolSize = 24;
        private const float Life = 1.15f;

        private sealed class Entry
        {
            public TextMeshPro Text;
            public Transform Transform;
            public float Start;
            public Vector3 Origin;
            public float Size;
            public Color Color;
        }

        private static FloatingText instance;

        private readonly Entry[] pool = new Entry[PoolSize];
        private int next;
        private TMP_FontAsset font;

        private void Awake()
        {
            instance = this;
            Session.Ended += HideAll;
            Session.Starting += HideAll;
        }

        private void HideAll()
        {
            foreach (Entry entry in pool) if (entry != null && entry.Text != null) entry.Text.gameObject.SetActive(false);
        }

        public static void Show(Vector3 position, string message, Color color, float size = 1f)
        {
            if (instance == null || !ModConfig.ShowFloatingText.Value || PlayerMovement.Instance == null) return;
            if ((PlayerMovement.Instance.transform.position - position).sqrMagnitude > 90f * 90f) return;
            instance.ShowInternal(position, message, color, size);
        }

        private void ShowInternal(Vector3 position, string message, Color color, float size)
        {
            Entry entry = pool[next];
            if (entry == null || entry.Text == null) entry = pool[next] = Create(next);
            next = (next + 1) % PoolSize;
            entry.Origin = position + Random.insideUnitSphere * 0.35f;
            entry.Start = Time.time;
            entry.Size = size;
            entry.Color = color;
            entry.Text.text = message;
            entry.Text.gameObject.SetActive(true);
            Animate(entry, 0f);
        }

        private Entry Create(int index)
        {
            var go = new GameObject("Text" + index);
            go.transform.SetParent(transform, false);
            var text = go.AddComponent<TextMeshPro>();
            if (font == null && BossUI.Instance != null && BossUI.Instance.bossName != null) font = BossUI.Instance.bossName.font;
            if (font != null) text.font = font;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.fontSize = 5f;
            text.fontStyle = FontStyles.Bold;
            text.outlineWidth = 0.12f;
            text.outlineColor = new Color32(0, 0, 0, 255);
            return new Entry { Text = text, Transform = go.transform };
        }

        private void LateUpdate()
        {
            float now = Time.time;
            for (int i = 0; i < PoolSize; i++)
            {
                Entry entry = pool[i];
                if (entry == null || entry.Text == null || !entry.Text.gameObject.activeSelf) continue;
                float t = (now - entry.Start) / Life;
                if (t >= 1f) entry.Text.gameObject.SetActive(false);
                else Animate(entry, t);
            }
        }

        private void Animate(Entry entry, float t)
        {
            if (PlayerMovement.Instance == null) return;
            Transform camera = PlayerMovement.Instance.playerCam;
            Vector3 position = entry.Origin + Vector3.up * (1.6f * (1f - (1f - t) * (1f - t)));
            float distance = Vector3.Distance(camera.position, position);
            float pop = t < 0.12f ? Mathf.Lerp(0.4f, 1.15f, t / 0.12f) : 1f;
            entry.Transform.position = position;
            entry.Transform.rotation = camera.rotation;
            entry.Transform.localScale = Vector3.one * (entry.Size * pop * Mathf.Clamp(distance * 0.09f, 0.45f, 4f));
            Color color = entry.Color;
            color.a = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
            entry.Text.color = color;
        }
    }
}
