using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace MuckAscendant.Core
{
    /// <summary>
    /// Loads the embedded "ascendantbundle". Every failure mode (missing resource, empty or truncated stream,
    /// wrong file type, incompatible Unity version, missing prefab) ends in a log line and an empty lookup;
    /// the item code then falls back to its built-in procedural models.
    /// </summary>
    public static class BundleLoader
    {
        private const string ResourceSuffix = "ascendantbundle";
        private const string BundleSignature = "UnityFS";
        private const int MinimumBundleSize = 64;

        private static readonly Dictionary<string, GameObject> prefabs =
            new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);

        private static bool attempted;

        public static int LoadedPrefabCount { get { return prefabs.Count; } }

        public static void Load()
        {
            if (attempted) return;
            attempted = true;

            byte[] data = ReadEmbedded(Assembly.GetExecutingAssembly());
            if (data != null) LoadFromBytes(data);
        }

        /// <summary>Returns null when the prefab is not available.</summary>
        public static GameObject GetPrefab(string name)
        {
            GameObject prefab;
            return !string.IsNullOrEmpty(name) && prefabs.TryGetValue(name, out prefab) && prefab != null ? prefab : null;
        }

        private static byte[] ReadEmbedded(Assembly assembly)
        {
            string resourceName = null;
            foreach (string candidate in assembly.GetManifestResourceNames())
            {
                if (!candidate.EndsWith(ResourceSuffix, StringComparison.Ordinal)) continue;
                resourceName = candidate;
                break;
            }
            if (resourceName == null)
            {
                Log.Error("Embedded resource 'ascendantbundle' is missing from the DLL; using built-in models.");
                return null;
            }

            try
            {
                using (Stream stream = assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null)
                    {
                        Log.Error("Embedded resource '" + resourceName + "' could not be opened; using built-in models.");
                        return null;
                    }
                    using (var buffer = new MemoryStream())
                    {
                        stream.CopyTo(buffer);
                        return buffer.ToArray();
                    }
                }
            }
            catch (Exception e)
            {
                Log.Error("Reading 'ascendantbundle' failed; using built-in models. " + e);
                return null;
            }
        }

        /// <summary>Public so that corrupt inputs can be exercised from a test harness. Returns false if nothing was loaded.</summary>
        public static bool LoadFromBytes(byte[] data)
        {
            if (!LooksLikeBundle(data))
            {
                Log.Error("'ascendantbundle' is empty, truncated or not a Unity asset bundle; using built-in models.");
                return false;
            }

            AssetBundle bundle = null;
            try
            {
                bundle = AssetBundle.LoadFromMemory(data);
                if (bundle == null)
                {
                    Log.Error("Unity rejected 'ascendantbundle' (corrupt or built for another Unity version); using built-in models.");
                    return false;
                }

                foreach (GameObject prefab in bundle.LoadAllAssets<GameObject>())
                {
                    if (prefab == null || prefabs.ContainsKey(prefab.name)) continue;
                    prefabs.Add(prefab.name, prefab);
                }
                Log.Info("ascendantbundle loaded, prefabs: " + string.Join(", ", new List<string>(prefabs.Keys).ToArray()));
                return prefabs.Count > 0;
            }
            catch (Exception e)
            {
                Log.Error("Loading 'ascendantbundle' failed; using built-in models. " + e);
                return false;
            }
            finally
            {
                // Keep the loaded objects, release the compressed archive.
                if (bundle != null) bundle.Unload(false);
            }
        }

        private static bool LooksLikeBundle(byte[] data)
        {
            if (data == null || data.Length < MinimumBundleSize) return false;
            return string.Equals(Encoding.ASCII.GetString(data, 0, BundleSignature.Length), BundleSignature, StringComparison.Ordinal);
        }
    }
}
