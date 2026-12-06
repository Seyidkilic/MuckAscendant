using System;
using System.Collections.Generic;
using MuckAscendant.Core;
using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>
    /// Creates inventory icons at runtime: a small software renderer draws the item's own model with an outline
    /// (so icon and model always match), and <see cref="Recolor"/> derives icons from existing game sprites.
    /// </summary>
    public static class IconFactory
    {
        public const int Size = 128;
        private const int Supersample = 3;
        private const float PixelsPerUnit = 100f;

        public static readonly Quaternion WeaponView = Quaternion.Euler(0f, 90f, 0f);
        public static readonly Quaternion TopView = Quaternion.Euler(90f, 0f, 0f);
        public static readonly Quaternion ObjectView = Quaternion.Euler(-24f, 34f, 0f);
        private static readonly Vector3 lightDirection = new Vector3(-0.45f, 0.75f, -0.6f).normalized;

        /// <summary>Icon of a held item: laid along the diagonal with the handle at the bottom left.</summary>
        public static Sprite RenderWeapon(string name, MeshBuilder model, Quaternion view, Color outline)
        {
            Vector3 tip = view * Vector3.forward;
            return Render(name, model, view, 45f - Mathf.Atan2(tip.y, tip.x) * Mathf.Rad2Deg, outline);
        }

        /// <param name="view">Rotates the model into view space (X right, Y up, camera looks along +Z).</param>
        /// <param name="roll">Extra rotation in the image plane, e.g. 45 to lay a sword along the diagonal.</param>
        public static Sprite Render(string name, MeshBuilder model, Quaternion view, float roll, Color outline)
        {
            int n = Size * Supersample;
            var color = new Color[n * n];
            var depth = new float[n * n];
            for (int i = 0; i < depth.Length; i++) depth[i] = float.MaxValue;

            Quaternion rotation = Quaternion.Euler(0f, 0f, roll) * view;
            IList<Vector3> vertices = model.Vertices;
            var points = new Vector3[vertices.Count];
            Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = rotation * vertices[i];
                min = Vector3.Min(min, points[i]);
                max = Vector3.Max(max, points[i]);
            }

            const float margin = 0.09f;
            float extent = Mathf.Max(max.x - min.x, max.y - min.y, 0.0001f);
            float scale = n * (1f - margin * 2f) / extent;
            Vector3 center = (min + max) * 0.5f;
            for (int i = 0; i < points.Length; i++)
                points[i] = new Vector3((points[i].x - center.x) * scale + n * 0.5f, (points[i].y - center.y) * scale + n * 0.5f, points[i].z);

            for (int i = 0; i + 2 < points.Length; i += 3)
            {
                Vector3 a = rotation * vertices[i], b = rotation * vertices[i + 1], c = rotation * vertices[i + 2];
                Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
                if (normal.z > 0f) normal = -normal;
                float light = 0.52f + 0.62f * Mathf.Clamp01(Vector3.Dot(normal, lightDirection));
                int paint = model.ColorIndices[i];
                Color face = model.Palette[paint] * Mathf.Lerp(light, Mathf.Max(light, 1.05f), model.GlowOf(paint));
                face.a = 1f;
                Rasterize(points[i], points[i + 1], points[i + 2], face, color, depth, n);
            }
            return Finish(name, color, n, outline);
        }

        private static void Rasterize(Vector3 a, Vector3 b, Vector3 c, Color face, Color[] color, float[] depth, int n)
        {
            float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
            if (Mathf.Abs(area) < 0.0001f) return;
            int x0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, b.x, c.x)), 0, n - 1);
            int x1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, b.x, c.x)), 0, n - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, b.y, c.y)), 0, n - 1);
            int y1 = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, b.y, c.y)), 0, n - 1);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float u = ((b.x - px) * (c.y - py) - (b.y - py) * (c.x - px)) / area;
                    float v = ((c.x - px) * (a.y - py) - (c.y - py) * (a.x - px)) / area;
                    float w = 1f - u - v;
                    if (u < 0f || v < 0f || w < 0f) continue;
                    float z = u * a.z + v * b.z + w * c.z;
                    int index = y * n + x;
                    if (z >= depth[index]) continue;
                    depth[index] = z;
                    color[index] = face;
                }
        }

        // Downsamples, then puts an anti-aliased outline behind the silhouette.
        private static Sprite Finish(string name, Color[] source, int n, Color outline)
        {
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float r = 0f, g = 0f, b = 0f, a = 0f;
                    for (int sy = 0; sy < Supersample; sy++)
                        for (int sx = 0; sx < Supersample; sx++)
                        {
                            Color s = source[(y * Supersample + sy) * n + x * Supersample + sx];
                            r += s.r * s.a; g += s.g * s.a; b += s.b * s.a; a += s.a;
                        }
                    pixels[y * Size + x] = a <= 0f ? Color.clear : new Color(r / a, g / a, b / a, a / (Supersample * Supersample));
                }
            AddOutline(pixels, Size, Size, outline, 3.2f);
            return ToSprite(name, pixels, Size, Size, new Vector2(0.5f, 0.5f), PixelsPerUnit, Vector4.zero);
        }

        private static void AddOutline(Color[] pixels, int width, int height, Color outline, float radius)
        {
            var alpha = new float[pixels.Length];
            for (int i = 0; i < alpha.Length; i++) alpha[i] = pixels[i].a;
            int reach = Mathf.CeilToInt(radius);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int index = y * width + x;
                    if (alpha[index] >= 1f) continue;
                    float cover = 0f;
                    for (int dy = -reach; dy <= reach; dy++)
                        for (int dx = -reach; dx <= reach; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                            float near = alpha[ny * width + nx];
                            if (near <= 0f) continue;
                            cover = Mathf.Max(cover, near * Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(dx * dx + dy * dy)));
                        }
                    if (cover <= 0f) continue;
                    Color front = pixels[index];
                    float backAlpha = cover * outline.a * (1f - front.a);
                    float total = front.a + backAlpha;
                    Color mixed = (front * front.a + outline * backAlpha) / total;
                    mixed.a = total;
                    pixels[index] = mixed;
                }
        }

        /// <summary>
        /// Copies a game sprite pixel by pixel through <paramref name="map"/> (arguments: colour, u, v). Rect, pivot,
        /// pixels-per-unit and border stay identical, so the copy sits in UI slots exactly like the original.
        /// </summary>
        public static Sprite Recolor(string name, Sprite source, Func<Color, float, float, Color> map)
        {
            if (source == null || source.texture == null) return source;
            try
            {
                Texture2D texture = source.texture;
                Rect rect = source.rect;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(rect.x)), y0 = Mathf.Max(0, Mathf.FloorToInt(rect.y));
                int width = Mathf.Min(texture.width - x0, Mathf.CeilToInt(rect.xMax) - x0);
                int height = Mathf.Min(texture.height - y0, Mathf.CeilToInt(rect.yMax) - y0);

                // The game's textures are not readable from script; a render texture round trip is.
                RenderTexture target = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                RenderTexture previous = RenderTexture.active;
                var copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
                try
                {
                    Graphics.Blit(texture, target);
                    RenderTexture.active = target;
                    copy.ReadPixels(new Rect(x0, y0, width, height), 0, 0);
                }
                finally
                {
                    RenderTexture.active = previous;
                    RenderTexture.ReleaseTemporary(target);
                }

                Color[] pixels = copy.GetPixels();
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        Color c = pixels[y * width + x];
                        if (c.a <= 0f) continue;
                        Color mapped = map(c, x / (float)width, y / (float)height);
                        mapped.a = c.a;
                        pixels[y * width + x] = mapped;
                    }
                UnityEngine.Object.Destroy(copy);
                var pivot = new Vector2(source.pivot.x / rect.width, source.pivot.y / rect.height);
                return ToSprite(name, pixels, width, height, pivot, source.pixelsPerUnit, source.border);
            }
            catch (Exception e)
            {
                Log.Warn("Icon '" + name + "' could not be recoloured, the original is used: " + e.Message);
                return source;
            }
        }

        public static Sprite ToSprite(string name, Color[] pixels, int width, int height, Vector2 pivot, float pixelsPerUnit, Vector4 border)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name + "_icon", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            ItemRegistry.Keep(texture);
            Sprite sprite = Sprite.Create(texture, new Rect(0, 0, width, height), pivot, pixelsPerUnit, 0, SpriteMeshType.FullRect, border);
            sprite.name = name;
            return ItemRegistry.Keep(sprite);
        }
    }
}
