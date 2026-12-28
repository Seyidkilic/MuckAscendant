using System.Reflection;
using HarmonyLib;
using UnityEngine.SceneManagement;

namespace MuckAscendant.Core
{
    /// <summary>
    /// Every return to the menu creates a second copy of the game's network object, which the game destroys at once. The
    /// copy's ItemManager has already made itself <see cref="ItemManager.Instance"/> by then, so from the second match on
    /// the instance is a destroyed object: the game keeps using its tables, but every "Instance == null" check says there
    /// is no item manager. Saves then restored nothing. Here the surviving ItemManager takes over the copy's fresh tables
    /// and becomes the instance again.
    /// </summary>
    public static class ItemManagerRepair
    {
        public static void Init()
        {
            SceneManager.sceneLoaded += (scene, mode) => Log.Guard("Item manager repair", Repair);
        }

        private static void Repair()
        {
            ItemManager fresh = ItemManager.Instance;
            if (NetworkController.Instance == null || ReferenceEquals(fresh, null)) return;
            var living = NetworkController.Instance.GetComponent<ItemManager>();
            if (living == null || ReferenceEquals(living, fresh)) return;
            foreach (FieldInfo field in AccessTools.GetDeclaredFields(typeof(ItemManager)))
                if (!field.IsStatic) field.SetValue(living, field.GetValue(fresh));
            ItemManager.Instance = living;
            Log.Debug("Item manager: the living instance is used again.");
        }
    }
}
