using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.UI
{
    /// <summary>
    /// Gives a window of this mod exclusive input: cursor free, camera and player controls off, and the world frozen in
    /// single player. Everything is restored when the window closes, and also when the match ends while it is open.
    /// </summary>
    public static class ModalLock
    {
        private static readonly List<object> owners = new List<object>();
        private static bool froze;

        public static bool IsOpen { get { return owners.Count > 0; } }

        public static void Init()
        {
            Session.Starting += ForceRelease;
            Session.Ended += ForceRelease;
        }

        public static void Acquire(object owner, bool freeze)
        {
            if (owners.Contains(owner)) return;
            owners.Add(owner);
            if (freeze && !froze && GameManager.gameSettings != null && GameManager.gameSettings.multiplayer == GameSettings.Multiplayer.Off)
            {
                froze = true;
                Time.timeScale = 0f;
            }
            OtherInput.lockCamera = true;
            FreeCursor();
        }

        public static void Release(object owner)
        {
            if (!owners.Remove(owner) || owners.Count > 0) return;
            Unfreeze();
            // An inventory or pause menu underneath keeps its own cursor and camera lock.
            bool menuOpen = OtherInput.Instance != null && InventoryUI.Instance != null
                && (OtherInput.Instance.IsAnyMenuOpen() || OtherInput.Instance.paused);
            OtherInput.lockCamera = menuOpen;
            if (menuOpen) return;
            Cursor.visible = false;
            Cursor.lockState = CursorLockMode.Locked;
        }

        public static void FreeCursor()
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        private static void ForceRelease()
        {
            if (owners.Count > 0) OtherInput.lockCamera = false;
            owners.Clear();
            Unfreeze();
        }

        private static void Unfreeze()
        {
            if (!froze) return;
            froze = false;
            Time.timeScale = 1f;
        }

        // The game already ignores player input while this returns true.
        [HarmonyPatch(typeof(OtherInput), "OtherUiActive")]
        private static class OtherUiActivePatch
        {
            private static void Postfix(ref bool __result) { __result |= IsOpen; }
        }

        // Keeps Escape, Tab, map and interact from opening something underneath the window.
        [HarmonyPatch(typeof(OtherInput), "Update")]
        private static class OtherInputUpdatePatch
        {
            private static bool Prefix() { return !IsOpen; }
        }

        // The number keys pick a card in the choice window. The hotbar listens to the same keys (and the mouse wheel),
        // so without this the selected slot changed under the window and the Void Heart was no longer "in hand".
        [HarmonyPatch(typeof(Hotbar), "Update")]
        private static class HotbarUpdatePatch
        {
            private static bool Prefix() { return !IsOpen; }
        }
    }
}
