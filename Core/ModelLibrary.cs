using System.Collections.Generic;
using MuckAscendant.Items;
using UnityEngine;

namespace MuckAscendant.Core
{
    /// <summary>
    /// Models of the Skyrealm bundle: instances in the world, baked meshes for inventory items and their legacy
    /// animations. All of them share one palette material.
    /// </summary>
    public static class ModelLibrary
    {
        private static readonly Dictionary<string, Mesh> baked = new Dictionary<string, Mesh>();
        private static Material palette;

        /// <summary>The shared palette material, or null if the bundle could not be loaded.</summary>
        public static Material Palette
        {
            get
            {
                if (palette != null) return palette;
                GameObject source = BundleLoader.GetPrefab("sky_crystal");
                Renderer renderer = source != null ? source.GetComponentInChildren<Renderer>(true) : null;
                if (renderer == null) return null;
                palette = renderer.sharedMaterial;
                // The copy of the shader inside a bundle lacks the game's fog variants, so the game's own one is used.
                Shader standard = Shader.Find("Standard");
                if (standard != null) palette.shader = standard;
                palette.EnableKeyword("_EMISSION");
                return palette;
            }
        }

        /// <summary>Creates a model in the world. Returns null (after a log line) when the bundle does not have it.</summary>
        public static GameObject Spawn(string name, Vector3 position, Quaternion rotation, int layer, Transform parent = null)
        {
            GameObject prefab = BundleLoader.GetPrefab(name);
            if (prefab == null || Palette == null)
            {
                Log.Limited("Model " + name, "Model '" + name + "' is not available.", true);
                return null;
            }
            GameObject model = Object.Instantiate(prefab, position, rotation, parent);
            model.name = name;
            foreach (Transform part in model.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = layer;
            return model;
        }

        /// <summary>All renderers of a model as one mesh, turned and scaled for use as an inventory item. Cached.</summary>
        public static Mesh Bake(string name, Quaternion rotation, float scale)
        {
            Mesh mesh;
            if (baked.TryGetValue(name, out mesh) && mesh != null) return mesh;
            GameObject prefab = BundleLoader.GetPrefab(name);
            if (prefab == null) return null;
            var parts = new List<CombineInstance>();
            Matrix4x4 root = Matrix4x4.TRS(Vector3.zero, rotation, Vector3.one * scale) * prefab.transform.worldToLocalMatrix;
            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                for (int i = 0; i < filter.sharedMesh.subMeshCount; i++)
                    parts.Add(new CombineInstance { mesh = filter.sharedMesh, subMeshIndex = i, transform = root * filter.transform.localToWorldMatrix });
            }
            if (parts.Count == 0) return null;
            mesh = new Mesh { name = name, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.CombineMeshes(parts.ToArray(), true, true);
            mesh.RecalculateBounds();
            baked[name] = ItemRegistry.Keep(mesh);
            return mesh;
        }

        /// <summary>Position of an empty marker object inside a model, in world space.</summary>
        public static Vector3 Marker(GameObject model, string name, Vector3 fallback)
        {
            Transform marker = Find(model, name);
            return marker != null ? marker.position : fallback;
        }

        public static Transform Find(GameObject model, string name)
        {
            if (model == null) return null;
            foreach (Transform part in model.GetComponentsInChildren<Transform>(true)) if (part.name == name) return part;
            return null;
        }

        /// <summary>Fades to a clip. Speed 0 or an unknown clip leaves the animation as it is.</summary>
        public static void Play(Animation animation, string clip, float speed = 1f, float fade = 0.15f, bool restart = false)
        {
            if (animation == null || speed <= 0f) return;
            AnimationState state = animation[clip];
            if (state == null) return;
            state.speed = speed;
            if (restart) state.time = 0f;
            animation.CrossFade(clip, fade);
        }

        public static Bounds BoundsOf(GameObject model)
        {
            var bounds = new Bounds(model.transform.position, Vector3.zero);
            bool any = false;
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>())
            {
                if (any) bounds.Encapsulate(renderer.bounds);
                else bounds = renderer.bounds;
                any = true;
            }
            return bounds;
        }
    }
}
