using System.Globalization;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MuckAscendant.UI
{
    /// <summary>
    /// Round ability icons at the bottom centre: the held weapon's ability, the Astral set bonus and the Phoenix Ember.
    /// A dark sweep and a number show the remaining time; the coloured ring lights up when the ability is ready.
    /// </summary>
    public sealed class CooldownView : MonoBehaviour
    {
        private const int SlotCount = 3;
        private const float SlotSize = 78f, SlotGap = 66f;

        private sealed class Slot
        {
            public RectTransform Root;
            public Image Ring, Icon, Sweep;
            public GameObject KeyBack;
            public TextMeshProUGUI Time, Name, Key, Badge;
            public Cooldown Shown;
            public int ShownSeconds = -1, ShownBadge = -1;
            public bool WasReady;
            public float ReadyFlash;
        }

        private static Sprite disc, ring;

        private readonly Slot[] slots = new Slot[SlotCount];
        private readonly Cooldown[] wanted = new Cooldown[SlotCount];
        private bool ownsPhoenix;
        private float nextCharmCheck;

        public void Build(HudCanvas hud)
        {
            if (disc == null) CreateSprites();
            for (int i = 0; i < SlotCount; i++) slots[i] = CreateSlot(hud, i);
        }

        private Slot CreateSlot(HudCanvas hud, int index)
        {
            var slot = new Slot();
            var middle = new Vector2(0.5f, 0.5f);
            slot.Root = HudCanvas.Place(HudCanvas.Panel("Slot" + index, transform), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 46f), new Vector2(SlotSize, SlotSize));

            HudCanvas.AddImage("Back", slot.Root, new Color(0.06f, 0.05f, 0.10f, 0.85f), disc);
            slot.Icon = HudCanvas.AddImage("Icon", slot.Root, Color.white);
            HudCanvas.Place(slot.Icon.rectTransform, middle, middle, Vector2.zero, Vector2.one * (SlotSize * 0.74f));
            slot.Icon.preserveAspect = true;
            slot.Sweep = HudCanvas.AddImage("Sweep", slot.Root, new Color(0f, 0f, 0f, 0.72f), disc);
            slot.Sweep.type = Image.Type.Filled;
            slot.Sweep.fillMethod = Image.FillMethod.Radial360;
            slot.Sweep.fillOrigin = (int)Image.Origin360.Top;
            slot.Sweep.fillClockwise = false;
            slot.Ring = HudCanvas.AddImage("Ring", slot.Root, Color.white, ring);

            slot.Time = hud.AddText("Time", slot.Root, 34f, Color.white, TextAlignmentOptions.Center);
            slot.Time.outlineWidth = 0.2f;
            slot.Time.outlineColor = new Color32(0, 0, 0, 255);
            slot.Name = hud.AddText("Name", slot.Root, 18f, Color.white, TextAlignmentOptions.Top);
            slot.Name.outlineWidth = 0.18f;
            slot.Name.outlineColor = new Color32(0, 0, 0, 255);
            HudCanvas.Place(slot.Name.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(0f, -3f), new Vector2(170f, 24f));
            Image keyBack = HudCanvas.AddImage("KeyBack", slot.Root, new Color(0.95f, 0.95f, 1f, 0.95f));
            HudCanvas.Place(keyBack.rectTransform, new Vector2(0.5f, 1f), middle, new Vector2(0f, 2f), new Vector2(44f, 20f));
            slot.KeyBack = keyBack.gameObject;
            slot.Key = hud.AddText("Key", keyBack.transform, 16f, new Color(0.08f, 0.07f, 0.12f), TextAlignmentOptions.Center);
            slot.Badge = hud.AddText("Badge", slot.Root, 22f, Color.white, TextAlignmentOptions.BottomRight);
            slot.Badge.outlineWidth = 0.25f;
            slot.Badge.outlineColor = new Color32(0, 0, 0, 255);
            slot.Root.gameObject.SetActive(false);
            return slot;
        }

        private void Update()
        {
            int count = Session.LocalPlayerAlive && ModConfig.ShowCooldownHud.Value ? Collect() : 0;
            float width = count * SlotSize + (count - 1) * SlotGap;
            for (int i = 0; i < SlotCount; i++)
            {
                Slot slot = slots[i];
                bool visible = i < count;
                if (slot.Root.gameObject.activeSelf != visible) slot.Root.gameObject.SetActive(visible);
                if (!visible) { slot.Shown = null; continue; }
                slot.Root.anchoredPosition = new Vector2(-width * 0.5f + SlotSize * 0.5f + i * (SlotSize + SlotGap), 46f);
                Refresh(slot, wanted[i]);
            }
        }

        private int Collect()
        {
            if (Time.unscaledTime > nextCharmCheck)
            {
                nextCharmCheck = Time.unscaledTime + 0.5f;
                ownsPhoenix = CharmRegistry.Owned(CharmRegistry.PhoenixEmber) > 0;
            }
            int count = 0;
            Cooldown held = WeaponAbilities.HeldCooldown;
            if (held != null) wanted[count++] = held;
            if (SetBonuses.AstralActive)
            {
                Cooldowns.Aegis.Badge = SetBonuses.Shield;
                wanted[count++] = Cooldowns.Aegis;
            }
            if (ownsPhoenix) wanted[count++] = Cooldowns.Phoenix;
            return count;
        }

        private static Sprite IconOf(Cooldown cooldown)
        {
            if (cooldown == Cooldowns.Cleaver) return AstralContent.Cleaver.sprite;
            if (cooldown == Cooldowns.Scepter) return AstralContent.Scepter.sprite;
            if (cooldown == Cooldowns.Eclipse) return AstralContent.EclipseBlade.sprite;
            if (cooldown == Cooldowns.Aegis) return AstralContent.Armor[1].Item.sprite;
            if (cooldown == Cooldowns.Wyrmfang) return EnderContent.Wyrmfang != null ? EnderContent.Wyrmfang.sprite : null;
            return CharmRegistry.PhoenixEmber.sprite;
        }

        private static void Refresh(Slot slot, Cooldown cooldown)
        {
            if (slot.Shown != cooldown)
            {
                slot.Shown = cooldown;
                slot.Icon.sprite = IconOf(cooldown);
                slot.Name.text = cooldown.Name;
                slot.Name.color = Color.Lerp(cooldown.Accent, Color.white, 0.35f);
                slot.Key.text = cooldown.Key;
                slot.KeyBack.SetActive(cooldown.Key.Length > 0);
                slot.ShownSeconds = slot.ShownBadge = -1;
                slot.WasReady = cooldown.Ready;
                slot.ReadyFlash = 0f;
            }

            bool ready = cooldown.Ready;
            if (ready && !slot.WasReady)
            {
                slot.ReadyFlash = 1f;
                Sfx.PlayFlat(Sfx.Armor, 0.25f, 1.7f);
            }
            slot.WasReady = ready;
            slot.ReadyFlash = Mathf.MoveTowards(slot.ReadyFlash, 0f, Time.unscaledDeltaTime * 2.5f);

            slot.Sweep.fillAmount = cooldown.Fraction;
            slot.Ring.color = ready ? Color.Lerp(cooldown.Accent, Color.white, slot.ReadyFlash) : new Color(0.42f, 0.42f, 0.48f, 0.9f);
            slot.Root.localScale = Vector3.one * (1f + 0.18f * slot.ReadyFlash);

            // Texts are only rebuilt when the number changes, so the HUD creates no garbage per frame.
            int seconds = ready ? 0 : Mathf.CeilToInt(cooldown.Remaining);
            if (seconds != slot.ShownSeconds)
            {
                slot.ShownSeconds = seconds;
                slot.Time.text = seconds > 0 ? seconds.ToString(CultureInfo.InvariantCulture) : "";
            }
            if (cooldown.Badge != slot.ShownBadge)
            {
                slot.ShownBadge = cooldown.Badge;
                slot.Badge.text = cooldown.Badge > 0 ? cooldown.Badge.ToString(CultureInfo.InvariantCulture) : "";
            }
        }

        private static void CreateSprites()
        {
            const int size = 128;
            var full = new Color[size * size];
            var edge = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = new Vector2(x - 63.5f, y - 63.5f).magnitude;
                    full[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(62f - d));
                    edge[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(63f - d) * Mathf.Clamp01(d - 55f));
                }
            disc = IconFactory.ToSprite("CooldownDisc", full, size, size, new Vector2(0.5f, 0.5f), 100f, Vector4.zero);
            ring = IconFactory.ToSprite("CooldownRing", edge, size, size, new Vector2(0.5f, 0.5f), 100f, Vector4.zero);
        }
    }
}
