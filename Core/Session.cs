using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MuckAscendant.Core
{
    /// <summary>
    /// Lifecycle of one match. The game resets its own static id counters every time the game scene loads, so any
    /// state this mod keeps per match has to be dropped at the same moment.
    /// </summary>
    public static class Session
    {
        /// <summary>Raised while the game scene is being built, before any world generator runs.</summary>
        public static event Action Starting;

        /// <summary>Raised whenever a scene other than the match is entered (menu, after leaving a game).</summary>
        public static event Action Ended;

        private static bool active;

        public static void Init()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        /// <summary>True while the match runs and the local player object exists.</summary>
        public static bool InGame
        {
            get
            {
                return active && GameManager.state == GameManager.GameState.Playing
                    && GameManager.instance != null && PlayerMovement.Instance != null && PlayerStatus.Instance != null;
            }
        }

        public static bool IsHost { get { return LocalClient.serverOwner; } }

        public static int Day { get { return GameManager.instance != null ? GameManager.instance.currentDay : 0; } }

        public static bool LocalPlayerAlive
        {
            get { return InGame && !PlayerStatus.Instance.IsPlayerDead(); }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive || ResourceManager.Instance != null || !active) return;
            active = false;
            Raise(Ended, "Session.Ended");
        }

        private static void Raise(Action handlers, string name)
        {
            if (handlers == null) return;
            foreach (Delegate handler in handlers.GetInvocationList())
            {
                var step = (Action)handler;
                Log.Guard(name + " -> " + step.Method.DeclaringType?.Name, step);
            }
        }

        [HarmonyPatch(typeof(ResourceManager), "Awake")]
        private static class ResourceManagerAwakePatch
        {
            private static void Postfix()
            {
                active = true;
                Raise(Starting, "Session.Starting");
            }
        }
    }
}
