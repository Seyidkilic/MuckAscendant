using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;
using UnityEngine.UI;

namespace MuckAscendant.UI
{
    /// <summary>
    /// The dark helmet/torso/pants/boots/arrow/shield silhouettes are the background image of those slots themselves
    /// (the RawImage on the cell's own object; the cell's "slot" field is only the hover overlay above it). An equipped
    /// item's icon does not fill the whole slot, so the silhouette showed around it and looked like a misplaced second
    /// icon, which was very visible with the bright Astral pieces. While a slot is occupied its background is therefore
    /// switched to the plain inventory slot, and back to the silhouette when it is emptied.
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

        /// <summary>The background image that carries the silhouette, or null.</summary>
        private static RawImage Background(InventoryCell cell)
        {
            return cell != null ? cell.GetComponent<RawImage>() : null;
        }

        private static Texture PlainSlot()
        {
            if (plain != null) return plain;
            InventoryUI inventory = InventoryUI.Instance;
            if (inventory == null || inventory.cells == null) return null;
            foreach (InventoryCell cell in inventory.cells)
            {
                if (cell == null || IsTagged(cell) || cell.cellType != InventoryCell.CellType.Inventory) continue;
                RawImage background = Background(cell);
                if (background == null || background.texture == null) continue;
                plain = background.texture;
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
                try { Apply(__instance); }
                catch (Exception e) { Log.PatchFailed("InventoryCell.UpdateCell", e); }
            }
        }

        private static void Apply(InventoryCell cell)
        {
            // Only slots restricted to a kind of item (armor, arrows, left hand) have a silhouette.
            if (cell == null || !IsTagged(cell)) return;
            RawImage background = Background(cell);
            if (background == null) return;

            Texture original;
            if (!silhouettes.TryGetValue(cell, out original) || original == null)
            {
                original = background.texture;
                silhouettes[cell] = original;
            }
            Texture empty = cell.currentItem != null ? PlainSlot() : null;
            background.texture = empty != null ? empty : original;
        }
    }
}
