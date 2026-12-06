using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace MuckAscendant.Core
{
    /// <summary>
    /// Applies every [HarmonyPatch] class on its own instead of PatchAll(), so one signature that changed in a
    /// game update disables only its own feature and is reported by name.
    /// </summary>
    public static class PatchRunner
    {
        public static readonly List<string> Failed = new List<string>();
        public static int Applied { get; private set; }

        public static void Apply(Harmony harmony)
        {
            foreach (Type type in AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly()))
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), true).Length == 0) continue;
                try
                {
                    List<MethodInfo> patched = harmony.CreateClassProcessor(type).Patch();
                    if (patched == null || patched.Count == 0) throw new MissingMethodException("no target method was patched");
                    Applied++;
                }
                catch (Exception e)
                {
                    Failed.Add(type.Name);
                    Log.Error("Harmony patch '" + type.FullName + "' could not be applied, that feature is disabled: " + e.Message);
                }
            }
            Log.Info("Harmony: " + Applied + " patch classes applied, " + Failed.Count + " failed.");
        }
    }
}
