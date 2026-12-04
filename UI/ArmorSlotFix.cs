using System.Collections.Generic;
using HarmonyLib;
using MuckIlkMod.Core;
using UnityEngine;

namespace MuckIlkMod.UI
{
    /// <summary>
    /// The dark helmet/shirt/pants/boots/arrow/shield silhouettes are not separate images: they are painted into the
    /// background texture of those slots, so an equipped item's icon can only cover them by accident. While a slot is
    /// occupied its background is therefore switched to the plain inventory slot, and back when it is emptied.
    /// </summary>
    public static class ArmorSlotFix
    {
        private static readonly Dictionary<InventoryCell, Texture> silhouettes = new Dictionary<InventoryCell, Texture>();
        private static Texture plain;

        public static void Init()
        {
            Session.Starting += Clear;
            Session.Ended += Clear;
        }

        private static void Clear()
        {
            silhouettes.Clear();
            plain = null;
        }

        private static Texture PlainSlot()
        {
            if (plain != null) return plain;
            InventoryUI inventory = InventoryUI.Instance;
            if (inventory == null || inventory.cells == null) return null;
            foreach (InventoryCell cell in inventory.cells)
            {
                if (cell == null || cell.slot == null || cell.slot.texture == null || IsTagged(cell)) continue;
                plain = cell.slot.texture;
                break;
            }
            return plain;
        }

        private static bool IsTagged(InventoryCell cell) { return cell.tags != null && cell.tags.Length > 0; }

        [HarmonyPatch(typeof(InventoryCell), "UpdateCell")]
        private static class UpdateCellPatch
        {
            private static void Postfix(InventoryCell __instance)
            {
                // Only slots restricted to a kind of item (armor, arrows, left hand) have a silhouette.
                if (__instance.slot == null || !IsTagged(__instance)) return;

                Texture original;
                if (!silhouettes.TryGetValue(__instance, out original))
                {
                    original = __instance.slot.texture;
                    silhouettes.Add(__instance, original);
                }
                Texture empty = __instance.currentItem != null ? PlainSlot() : null;
                __instance.slot.texture = empty != null ? empty : original;
            }
        }
    }
}
