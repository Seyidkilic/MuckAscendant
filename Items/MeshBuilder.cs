using System.Collections.Generic;
using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>
    /// Builds flat-shaded low-poly meshes in the game's art style. Every face points at one cell of a small palette
    /// texture, so a model with many colours still needs a single sub-mesh and a single material. That matters because
    /// the game only ever assigns one material to held, dropped and previewed items.
    /// Weapon convention: handle at negative Z, tip at positive Z, flat side in the YZ plane.
    /// </summary>
    public sealed class MeshBuilder
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector3> normals = new List<Vector3>();
        private readonly List<int> colorIndex = new List<int>();
        private readonly List<Color> palette = new List<Color>();
        private readonly List<float> glows = new List<float>();

        // While a convex primitive is being added, its faces are wound to point away from this point.
        private Vector3? outwardFrom;

        public int TriangleCount { get { return vertices.Count / 3; } }
        public IList<Vector3> Vertices { get { return vertices; } }
        public IList<int> ColorIndices { get { return colorIndex; } }
        public IList<Color> Palette { get { return palette; } }

        /// <param name="glow">0 = lit normally, 1 = fully self-illuminated.</param>
        public int AddColor(Color color, float glow = 0f)
        {
            palette.Add(color);
            glows.Add(glow);
            return palette.Count - 1;
        }

        public float GlowOf(int color) { return glows[color]; }

        public MeshBuilder Triangle(Vector3 a, Vector3 b, Vector3 c, int color)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (normal.sqrMagnitude < 1e-12f) return this;
            normal.Normalize();
            if (outwardFrom.HasValue && Vector3.Dot(normal, (a + b + c) / 3f - outwardFrom.Value) < 0f)
            {
                Vector3 swap = b; b = c; c = swap;
                normal = -normal;
            }
            vertices.Add(a); vertices.Add(b); vertices.Add(c);
            for (int i = 0; i < 3; i++) { normals.Add(normal); colorIndex.Add(color); }
            return this;
        }

        public MeshBuilder Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int color)
        {
            return Triangle(a, b, c, color).Triangle(a, c, d, color);
        }

        public MeshBuilder Box(Vector3 center, Vector3 size, int color)
        {
            return Box(center, size, Quaternion.identity, color);
        }

        public MeshBuilder Box(Vector3 center, Vector3 size, Quaternion rotation, int color)
        {
            Vector3 h = size * 0.5f;
            var p = new Vector3[8];
            for (int i = 0; i < 8; i++)
                p[i] = center + rotation * new Vector3((i & 1) == 0 ? -h.x : h.x, (i & 2) == 0 ? -h.y : h.y, (i & 4) == 0 ? -h.z : h.z);
            outwardFrom = center;
            Quad(p[0], p[2], p[3], p[1], color).Quad(p[4], p[5], p[7], p[6], color);
            Quad(p[0], p[1], p[5], p[4], color).Quad(p[2], p[6], p[7], p[3], color);
            Quad(p[0], p[4], p[6], p[2], color).Quad(p[1], p[3], p[7], p[5], color);
            outwardFrom = null;
            return this;
        }

        /// <summary>Tapered prism between two points. A radius of 0 makes a pyramid. Sides alternate between two colours if given.</summary>
        public MeshBuilder Prism(Vector3 from, Vector3 to, float radiusFrom, float radiusTo, int sides, int color, int altColor = -1, float twist = 0f)
        {
            Vector3 axis = to - from;
            Quaternion look = Quaternion.LookRotation(axis, Mathf.Abs(axis.normalized.y) > 0.95f ? Vector3.forward : Vector3.up);
            outwardFrom = (from + to) * 0.5f;
            for (int i = 0; i < sides; i++)
            {
                Vector3 d0 = look * Direction(i, sides, twist);
                Vector3 d1 = look * Direction(i + 1, sides, twist);
                int c = altColor >= 0 && (i & 1) == 1 ? altColor : color;
                Vector3 a0 = from + d0 * radiusFrom, a1 = from + d1 * radiusFrom;
                Vector3 b0 = to + d0 * radiusTo, b1 = to + d1 * radiusTo;
                Triangle(a0, a1, b1, c).Triangle(a0, b1, b0, c);
                Triangle(from, a1, a0, color).Triangle(to, b0, b1, color);
            }
            outwardFrom = null;
            return this;
        }

        /// <summary>Extrudes a convex outline given in the (Z, Y) plane, with the rim thinner than the centre (a blade).</summary>
        public MeshBuilder Blade(Vector2[] outline, float thickness, float edgeThickness, int faceColor, int edgeColor, float ridgeInset = 0.35f)
        {
            Vector2 center = Vector2.zero;
            foreach (Vector2 point in outline) center += point;
            center /= outline.Length;

            outwardFrom = At(center, 0f);
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 p = outline[i], q = outline[(i + 1) % outline.Length];
                Vector2 pi = Vector2.Lerp(p, center, ridgeInset), qi = Vector2.Lerp(q, center, ridgeInset);
                for (int side = -1; side <= 1; side += 2)
                {
                    float rim = side * edgeThickness * 0.5f, body = side * thickness * 0.5f;
                    Vector3 a = At(p, rim), b = At(q, rim), c = At(qi, body), d = At(pi, body), m = At(center, body);
                    Quad(a, b, c, d, edgeColor).Triangle(d, c, m, faceColor);
                }
                if (edgeThickness > 0.001f)
                    Quad(At(p, -edgeThickness * 0.5f), At(p, edgeThickness * 0.5f), At(q, edgeThickness * 0.5f), At(q, -edgeThickness * 0.5f), edgeColor);
            }
            outwardFrom = null;
            return this;
        }

        /// <summary>Copies an existing readable mesh (one colour) into this builder.</summary>
        public MeshBuilder Append(Mesh mesh, int subMesh, Matrix4x4 matrix, int color)
        {
            Vector3[] source = mesh.vertices;
            int[] indices = mesh.GetTriangles(subMesh);
            bool mirrored = matrix.determinant < 0f;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                Vector3 a = matrix.MultiplyPoint3x4(source[indices[i]]);
                Vector3 b = matrix.MultiplyPoint3x4(source[indices[i + 1]]);
                Vector3 c = matrix.MultiplyPoint3x4(source[indices[i + 2]]);
                if (mirrored) Triangle(a, c, b, color); else Triangle(a, b, c, color);
            }
            return this;
        }

        public Bounds Bounds
        {
            get
            {
                if (vertices.Count == 0) return new Bounds();
                var bounds = new Bounds(vertices[0], Vector3.zero);
                foreach (Vector3 vertex in vertices) bounds.Encapsulate(vertex);
                return bounds;
            }
        }

        /// <summary>Rotates, then scales per axis, then moves everything built so far.</summary>
        public MeshBuilder Transform(Quaternion rotation, Vector3 scale, Vector3 offset)
        {
            for (int i = 0; i < vertices.Count; i++) vertices[i] = Vector3.Scale(rotation * vertices[i], scale) + offset;
            for (int i = 0; i + 2 < vertices.Count; i += 3)
            {
                Vector3 normal = Vector3.Cross(vertices[i + 1] - vertices[i], vertices[i + 2] - vertices[i]).normalized;
                normals[i] = normals[i + 1] = normals[i + 2] = normal;
            }
            return this;
        }

        public Mesh ToMesh(string name)
        {
            var uv = new Vector2[vertices.Count];
            var triangles = new int[vertices.Count];
            float cells = Mathf.Max(1, palette.Count);
            for (int i = 0; i < uv.Length; i++)
            {
                uv[i] = new Vector2((colorIndex[i] + 0.5f) / cells, 0.5f);
                triangles[i] = i;
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return ItemRegistry.Keep(mesh);
        }

        public Material ToMaterial(string name, Shader shader, float glossiness)
        {
            var material = new Material(shader) { name = name, mainTexture = PaletteTexture(name, false) };
            if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", glossiness);
            if (glows.Exists(g => g > 0f) && material.HasProperty("_EmissionMap"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetTexture("_EmissionMap", PaletteTexture(name + "_glow", true));
                material.SetColor("_EmissionColor", Color.white);
            }
            return ItemRegistry.Keep(material);
        }

        private Texture2D PaletteTexture(string name, bool glow)
        {
            var texture = new Texture2D(Mathf.Max(1, palette.Count), 1, TextureFormat.RGBA32, false)
            {
                name = name + "_palette", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            for (int i = 0; i < palette.Count; i++)
            {
                Color color = glow ? palette[i] * glows[i] : palette[i];
                color.a = 1f;
                texture.SetPixel(i, 0, color);
            }
            texture.Apply(false, false);
            return ItemRegistry.Keep(texture);
        }

        private static Vector3 Direction(int index, int sides, float twist)
        {
            float angle = (index / (float)sides) * Mathf.PI * 2f + twist;
            return new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
        }

        private static Vector3 At(Vector2 zy, float x) { return new Vector3(x, zy.y, zy.x); }
    }
}
