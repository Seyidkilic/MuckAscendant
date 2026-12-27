using System.Collections.Generic;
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
    /// The OP-Up bar at the right edge: gold and purple frames with the stack count, separate from the normal powerups.
    /// While the cursor is free (inventory, map) pointing at an icon shows its exact totals.
    /// </summary>
    public sealed class OpBarView : MonoBehaviour
    {
        private const float Size = 60f, Gap = 10f, Margin = 20f;
        private const int Rows = 7;
        private static readonly Color gold = new Color(1f, 0.80f, 0.30f), purple = new Color(0.36f, 0.12f, 0.62f, 0.95f);

        private sealed class Slot
        {
            public OpUpDef Def;
            public RectTransform Root;
            public Image Frame, Icon;
            public TextMeshProUGUI Count;
            public int Shown = -1;
            public float Pulse;
        }

        private readonly List<Slot> slots = new List<Slot>();
        private HudCanvas hud;
        private RectTransform tip, fuelRoot, fuelFill;
        private TextMeshProUGUI tipTitle, tipText;
        private float nextRefresh;

        public void Build(HudCanvas owner)
        {
            hud = owner;
            // Its own layer above the game's windows, because the tooltip is read with the inventory open.
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 200;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;

            tip = HudCanvas.Place(HudCanvas.Panel("Tip", transform), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), Vector2.zero, new Vector2(470f, 190f));
            HudCanvas.AddImage("Edge", tip, gold);
            Image back = HudCanvas.AddImage("Back", tip, new Color(0.09f, 0.05f, 0.15f, 0.98f));
            back.rectTransform.offsetMin = new Vector2(3f, 3f);
            back.rectTransform.offsetMax = new Vector2(-3f, -3f);
            tipTitle = hud.AddText("Title", tip, 27f, gold, TextAlignmentOptions.TopLeft);
            tipTitle.rectTransform.offsetMin = new Vector2(16f, 10f);
            tipTitle.rectTransform.offsetMax = new Vector2(-16f, -12f);
            tipText = hud.AddText("Text", tip, 20f, Color.white, TextAlignmentOptions.TopLeft);
            tipText.rectTransform.offsetMin = new Vector2(16f, 10f);
            tipText.rectTransform.offsetMax = new Vector2(-16f, -48f);
            tipText.enableWordWrapping = true;
            tip.gameObject.SetActive(false);

            fuelRoot = HudCanvas.Place(HudCanvas.Panel("Flight", transform), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 168f), new Vector2(180f, 8f));
            HudCanvas.AddImage("Back", fuelRoot, new Color(0.09f, 0.05f, 0.15f, 0.85f));
            fuelFill = HudCanvas.AddImage("Fill", fuelRoot, gold).rectTransform;
            fuelRoot.gameObject.SetActive(false);
        }

        private Slot Create(OpUpDef def)
        {
            var slot = new Slot { Def = def };
            slot.Root = HudCanvas.Place(HudCanvas.Panel(def.Name, transform), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Size, Size));
            slot.Frame = HudCanvas.AddImage("Frame", slot.Root, gold);
            Inset(HudCanvas.AddImage("Inner", slot.Root, purple), 4f);
            slot.Icon = HudCanvas.AddImage("Icon", slot.Root, Color.white, def.Powerup.sprite);
            slot.Icon.preserveAspect = true;
            Inset(slot.Icon, 7f);
            slot.Count = hud.AddText("Count", slot.Root, 22f, Color.white, TextAlignmentOptions.BottomRight);
            slot.Count.rectTransform.offsetMin = new Vector2(0f, 1f);
            slot.Count.rectTransform.offsetMax = new Vector2(-6f, 0f);
            slot.Count.outlineWidth = 0.25f;
            slot.Count.outlineColor = new Color32(0, 0, 0, 255);
            tip.SetAsLastSibling();
            return slot;
        }

        private static void Inset(Image image, float border)
        {
            image.rectTransform.offsetMin = new Vector2(border, border);
            image.rectTransform.offsetMax = new Vector2(-border, -border);
        }

        private void Update()
        {
            if (Time.unscaledTime >= nextRefresh)
            {
                nextRefresh = Time.unscaledTime + 0.25f;
                Refresh();
            }
            foreach (Slot slot in slots)
            {
                slot.Pulse = Mathf.MoveTowards(slot.Pulse, 0f, Time.unscaledDeltaTime * 1.5f);
                slot.Root.localScale = Vector3.one * (1f + 0.35f * slot.Pulse);
                slot.Frame.color = Color.Lerp(gold, Color.white, Mathf.Max(slot.Pulse, 0.18f + 0.18f * Mathf.Sin(Time.unscaledTime * 2f)));
            }
            ShowTip();
            float fuel = OpEffects.FlightFuel;
            bool flight = fuel >= 0f && fuel < 0.999f;
            if (fuelRoot.gameObject.activeSelf != flight) fuelRoot.gameObject.SetActive(flight);
            if (flight) fuelFill.anchorMax = new Vector2(fuel, 1f);
        }

        private void Refresh()
        {
            bool changed = false;
            foreach (OpUpDef def in OpUps.All)
            {
                if (def.Powerup == null) continue;
                int stacks = Session.InGame ? def.Stacks : 0;
                Slot slot = slots.Find(s => s.Def == def);
                if (stacks <= 0)
                {
                    if (slot == null) continue;
                    Destroy(slot.Root.gameObject);
                    slots.Remove(slot);
                    changed = true;
                    continue;
                }
                if (slot == null)
                {
                    slots.Add(slot = Create(def));
                    changed = true;
                }
                if (slot.Shown == stacks) continue;
                slot.Shown = stacks;
                slot.Pulse = 1f;
                slot.Count.text = stacks.ToString(CultureInfo.InvariantCulture);
            }
            if (!changed) return;
            for (int i = 0; i < slots.Count; i++)
            {
                int column = i / Rows, row = i % Rows, rows = Mathf.Min(Rows, slots.Count - column * Rows);
                slots[i].Root.anchoredPosition = new Vector2(-Margin - Size * 0.5f - column * (Size + Gap), ((rows - 1) * 0.5f - row) * (Size + Gap));
            }
        }

        private void ShowTip()
        {
            Slot pointed = null;
            if (Cursor.lockState != CursorLockMode.Locked)
                foreach (Slot slot in slots)
                    if (RectTransformUtility.RectangleContainsScreenPoint(slot.Root, Input.mousePosition, null)) pointed = slot;
            if (tip.gameObject.activeSelf != (pointed != null)) tip.gameObject.SetActive(pointed != null);
            if (pointed == null) return;
            OpUpDef def = pointed.Def;
            tip.anchoredPosition = new Vector2(pointed.Root.anchoredPosition.x - Size * 0.5f - 12f, Mathf.Clamp(pointed.Root.anchoredPosition.y, -400f, 400f));
            tipTitle.text = def.Name + "  x" + def.Stacks;
            tipText.text = def.Summary + "\n<color=#ffcf5c>Total: " + def.Total() + "</color>\n<color=#c9a6ff>Consumed: " + def.Consumed + " " + string.Join(" / ", def.Family)
                + "   Power: " + def.Power.ToString("#,0.##", CultureInfo.InvariantCulture) + "</color>";
        }
    }
}
