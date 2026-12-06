using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>Low-poly models of the end-game content. Icons are rendered from the same geometry.</summary>
    public static class AstralModels
    {
        public static readonly Color Astral = new Color(0.36f, 0.92f, 1.00f);
        public static readonly Color AstralLight = new Color(0.82f, 1.00f, 1.00f);
        public static readonly Color AstralDeep = new Color(0.12f, 0.46f, 0.80f);
        public static readonly Color Void = new Color(0.55f, 0.18f, 1.00f);
        public static readonly Color VoidLight = new Color(0.95f, 0.45f, 1.00f);
        public static readonly Color VoidDeep = new Color(0.17f, 0.07f, 0.34f);
        public static readonly Color Pearl = new Color(0.80f, 0.78f, 1.00f);
        public static readonly Color Gold = new Color(1.00f, 0.78f, 0.28f);
        public static readonly Color Iron = new Color(0.22f, 0.20f, 0.30f);

        // ------------------------------------------------------------ materials

        public static MeshBuilder Crystal(Color body, Color light, Color deep)
        {
            var b = new MeshBuilder();
            int a = b.AddColor(body, 0.45f), c = b.AddColor(light, 0.7f), d = b.AddColor(deep, 0.25f);
            Spike(b, new Vector3(0f, -0.55f, 0f), new Vector3(0.05f, 1f, 0f), 1.75f, 0.3f, a, c);
            Spike(b, new Vector3(0.12f, -0.5f, 0.05f), new Vector3(0.75f, 1f, 0.2f), 1.15f, 0.21f, c, a);
            Spike(b, new Vector3(-0.12f, -0.5f, 0.02f), new Vector3(-0.7f, 1f, -0.15f), 1.25f, 0.22f, a, d);
            Spike(b, new Vector3(0.02f, -0.5f, -0.12f), new Vector3(0.25f, 1f, -0.9f), 0.95f, 0.19f, d, a);
            Spike(b, new Vector3(-0.02f, -0.5f, 0.12f), new Vector3(-0.2f, 1f, 0.9f), 0.9f, 0.18f, d, c);
            return b;
        }

        private static void Spike(MeshBuilder b, Vector3 root, Vector3 direction, float length, float radius, int color, int alt)
        {
            direction.Normalize();
            Vector3 shoulder = root + direction * (length * 0.68f);
            b.Prism(root, shoulder, radius * 0.75f, radius, 6, color, alt);
            b.Prism(shoulder, root + direction * length, radius, 0f, 6, color, alt);
        }

        public static MeshBuilder Shard(Color body, Color light, Color deep)
        {
            var b = new MeshBuilder();
            int a = b.AddColor(body, 0.4f), c = b.AddColor(light, 0.75f), d = b.AddColor(deep, 0.2f);
            b.Prism(new Vector3(0f, 0.05f, 0f), new Vector3(0.16f, 0.95f, 0f), 0.36f, 0f, 5, a, c);
            b.Prism(new Vector3(0f, 0.05f, 0f), new Vector3(-0.1f, -0.75f, 0.05f), 0.36f, 0f, 5, d, a);
            b.Prism(new Vector3(0.42f, -0.25f, 0.1f), new Vector3(0.62f, 0.25f, 0.1f), 0.15f, 0f, 4, c, a);
            b.Prism(new Vector3(0.42f, -0.25f, 0.1f), new Vector3(0.36f, -0.62f, 0.1f), 0.15f, 0f, 4, d, a);
            return b;
        }

        public static MeshBuilder Ingot(Color top, Color side, Color inlay)
        {
            var b = new MeshBuilder();
            int t = b.AddColor(top, 0.12f), s = b.AddColor(side), g = b.AddColor(inlay, 0.85f);
            b.Prism(new Vector3(0f, -0.28f, 0f), new Vector3(0f, 0.28f, 0f), 1f, 0.78f, 4, s, t, Mathf.PI / 4f);
            b.Box(new Vector3(0f, 0.3f, 0f), new Vector3(0.95f, 0.05f, 0.95f), t);
            b.Box(new Vector3(0f, 0.35f, 0f), new Vector3(0.72f, 0.05f, 0.14f), g);
            b.Box(new Vector3(0f, 0.35f, 0f), new Vector3(0.14f, 0.05f, 0.72f), g);
            return b.Transform(Quaternion.identity, new Vector3(1.05f, 0.85f, 0.65f), Vector3.zero);
        }

        // ------------------------------------------------------------ weapons and tools

        public static MeshBuilder Cleaver()
        {
            var b = new MeshBuilder();
            int steel = b.AddColor(Pearl, 0.08f), edge = b.AddColor(Astral, 0.9f), core = b.AddColor(AstralLight, 1f);
            int dark = b.AddColor(Iron), gold = b.AddColor(Gold, 0.1f);
            b.Prism(new Vector3(0f, 0f, -0.75f), new Vector3(0f, 0f, 0.1f), 0.065f, 0.06f, 6, dark);
            b.Prism(new Vector3(0f, 0f, -0.75f), new Vector3(0f, 0f, -0.95f), 0.11f, 0f, 6, gold);
            for (int i = 0; i < 3; i++) b.Box(new Vector3(0f, 0f, -0.55f + i * 0.22f), new Vector3(0.15f, 0.15f, 0.05f), gold);
            b.Blade(new[] { new Vector2(0.06f, -0.42f), new Vector2(0.2f, -0.5f), new Vector2(0.3f, -0.1f), new Vector2(0.3f, 0.1f), new Vector2(0.2f, 0.5f), new Vector2(0.06f, 0.42f) }, 0.17f, 0.08f, gold, gold);
            b.Blade(new[]
            {
                new Vector2(0.28f, -0.17f), new Vector2(0.28f, 0.17f), new Vector2(0.75f, 0.3f), new Vector2(2.0f, 0.34f),
                new Vector2(2.75f, 0.02f), new Vector2(2.2f, -0.26f), new Vector2(0.75f, -0.24f)
            }, 0.13f, 0.02f, steel, edge, 0.28f);
            b.Prism(new Vector3(0.1f, 0.02f, 0.95f), new Vector3(-0.1f, 0.02f, 0.95f), 0.11f, 0.11f, 6, core);
            b.Box(new Vector3(0f, 0.02f, 1.5f), new Vector3(0.15f, 0.045f, 0.8f), core);
            return b;
        }

        public static MeshBuilder Scepter()
        {
            var b = new MeshBuilder();
            int dark = b.AddColor(Iron), vio = b.AddColor(Void, 0.35f), gold = b.AddColor(Gold, 0.1f), orb = b.AddColor(VoidLight, 1f), orb2 = b.AddColor(Void, 0.9f);
            b.Prism(new Vector3(0f, 0f, -0.9f), new Vector3(0f, 0f, 1.35f), 0.045f, 0.06f, 6, dark);
            b.Prism(new Vector3(0f, 0f, -0.9f), new Vector3(0f, 0f, -1.12f), 0.09f, 0f, 5, gold);
            b.Box(new Vector3(0f, 0f, 0.35f), new Vector3(0.13f, 0.13f, 0.06f), gold);
            b.Box(new Vector3(0f, 0f, 0.75f), new Vector3(0.14f, 0.14f, 0.06f), gold);
            b.Prism(new Vector3(0f, 0f, 1.25f), new Vector3(0f, 0f, 1.45f), 0.06f, 0.17f, 6, gold);
            for (int i = 0; i < 4; i++)
            {
                Quaternion turn = Quaternion.Euler(0f, 0f, i * 90f + 45f);
                Vector3 a = turn * new Vector3(0f, 0.15f, 1.42f), c = turn * new Vector3(0f, 0.4f, 1.72f), d = turn * new Vector3(0f, 0.17f, 2.18f);
                b.Prism(a, c, 0.06f, 0.065f, 4, vio, dark);
                b.Prism(c, d, 0.065f, 0f, 4, vio, dark);
            }
            Sphere(b, new Vector3(0f, 0f, 1.78f), 0.2f, orb, orb2);
            return b;
        }

        public static MeshBuilder EclipseBlade()
        {
            var b = new MeshBuilder();
            int black = b.AddColor(new Color(0.10f, 0.07f, 0.16f)), edge = b.AddColor(new Color(1f, 0.25f, 0.62f), 1f), gold = b.AddColor(Gold, 0.25f), grip = b.AddColor(Iron), sun = b.AddColor(new Color(1f, 0.86f, 0.55f), 1f);
            b.Prism(new Vector3(0f, 0f, -0.7f), new Vector3(0f, 0f, 0.15f), 0.06f, 0.055f, 6, grip);
            b.Prism(new Vector3(0f, 0f, -0.7f), new Vector3(0f, 0f, -0.88f), 0.1f, 0f, 6, gold);
            // Eclipse disc guard
            b.Prism(new Vector3(0.07f, 0f, 0.3f), new Vector3(-0.07f, 0f, 0.3f), 0.27f, 0.27f, 12, sun, gold);
            b.Prism(new Vector3(0.1f, 0.03f, 0.3f), new Vector3(-0.1f, 0.03f, 0.3f), 0.19f, 0.19f, 10, black);
            // Curved blade made of convex segments
            Vector2[] back = { new Vector2(0.45f, 0.13f), new Vector2(1.0f, 0.26f), new Vector2(1.6f, 0.30f), new Vector2(2.15f, 0.2f), new Vector2(2.7f, -0.12f) };
            Vector2[] front = { new Vector2(0.45f, -0.13f), new Vector2(1.0f, -0.08f), new Vector2(1.6f, -0.07f), new Vector2(2.15f, -0.12f), new Vector2(2.7f, -0.12f) };
            for (int i = 0; i < 4; i++)
            {
                Vector2 m0 = Vector2.Lerp(front[i], back[i], 0.3f), m1 = Vector2.Lerp(front[i + 1], back[i + 1], 0.3f);
                b.Blade(new[] { m0, back[i], back[i + 1], m1 }, 0.1f, 0.05f, black, black);
                b.Blade(new[] { front[i], m0, m1, front[i + 1] }, 0.08f, 0.015f, edge, edge);
            }
            b.Prism(new Vector3(0f, 0.25f, 1.0f), new Vector3(0f, 0.55f, 0.82f), 0.06f, 0f, 4, black, edge);
            b.Prism(new Vector3(0f, 0.28f, 1.55f), new Vector3(0f, 0.55f, 1.4f), 0.055f, 0f, 4, black, edge);
            return b;
        }

        public static MeshBuilder OmniTool()
        {
            var b = new MeshBuilder();
            int shaft = b.AddColor(Iron), gold = b.AddColor(Gold, 0.1f), steel = b.AddColor(Pearl, 0.08f), edge = b.AddColor(Astral, 0.9f), core = b.AddColor(AstralLight, 1f);
            b.Prism(new Vector3(0f, 0f, -0.65f), new Vector3(0f, 0f, 1.2f), 0.055f, 0.05f, 6, shaft);
            b.Prism(new Vector3(0f, 0f, -0.65f), new Vector3(0f, 0f, -0.8f), 0.09f, 0f, 6, gold);
            b.Box(new Vector3(0f, 0f, 0.6f), new Vector3(0.13f, 0.13f, 0.06f), gold);
            b.Box(new Vector3(0f, 0f, 1.05f), new Vector3(0.22f, 0.24f, 0.28f), gold);
            b.Prism(new Vector3(0.14f, 0f, 1.05f), new Vector3(-0.14f, 0f, 1.05f), 0.09f, 0.09f, 6, core);
            // Pick side, bent in two segments
            b.Prism(new Vector3(0f, 0.1f, 1.08f), new Vector3(0f, 0.5f, 1.0f), 0.11f, 0.08f, 4, steel, -1, Mathf.PI / 4f);
            b.Prism(new Vector3(0f, 0.5f, 1.0f), new Vector3(0f, 0.86f, 0.72f), 0.08f, 0f, 4, edge, -1, Mathf.PI / 4f);
            // Axe side
            b.Blade(new[] { new Vector2(0.93f, -0.1f), new Vector2(1.17f, -0.1f), new Vector2(1.32f, -0.34f), new Vector2(0.72f, -0.34f) }, 0.12f, 0.07f, steel, steel);
            b.Blade(new[] { new Vector2(1.32f, -0.33f), new Vector2(0.72f, -0.33f), new Vector2(0.58f, -0.5f), new Vector2(0.8f, -0.6f), new Vector2(1.2f, -0.62f), new Vector2(1.46f, -0.52f) }, 0.07f, 0.01f, edge, edge);
            // Crystal tip
            b.Prism(new Vector3(0f, 0f, 1.18f), new Vector3(0f, 0f, 1.5f), 0.08f, 0f, 6, core, edge);
            return b;
        }

        // ------------------------------------------------------------ trophies and consumables

        public static MeshBuilder ShadowEssence()
        {
            var b = new MeshBuilder();
            int dark = b.AddColor(new Color(0.20f, 0.10f, 0.36f), 0.2f), mid = b.AddColor(new Color(0.48f, 0.22f, 0.86f), 0.5f), eye = b.AddColor(new Color(0.96f, 0.76f, 1f), 1f);
            Sphere(b, new Vector3(0f, -0.2f, 0f), 0.48f, dark, mid);
            b.Prism(new Vector3(0f, 0.05f, 0f), new Vector3(0.1f, 1f, 0f), 0.38f, 0f, 7, mid, dark);
            b.Prism(new Vector3(0.25f, -0.1f, 0f), new Vector3(0.52f, 0.62f, 0f), 0.2f, 0f, 5, dark, mid);
            b.Prism(new Vector3(-0.25f, -0.1f, 0f), new Vector3(-0.46f, 0.5f, 0f), 0.2f, 0f, 5, dark, mid);
            b.Box(new Vector3(0.12f, -0.12f, -0.44f), new Vector3(0.17f, 0.09f, 0.12f), Quaternion.Euler(0f, 0f, 22f), eye);
            b.Box(new Vector3(-0.22f, -0.12f, -0.4f), new Vector3(0.17f, 0.09f, 0.12f), Quaternion.Euler(0f, 0f, -22f), eye);
            return b;
        }

        public static MeshBuilder VoidHeart()
        {
            var b = new MeshBuilder();
            int a = b.AddColor(new Color(0.78f, 0.20f, 0.95f), 0.55f), c = b.AddColor(VoidLight, 0.9f), d = b.AddColor(VoidDeep, 0.3f), gold = b.AddColor(Gold, 0.2f);
            var left = new[] { new Vector2(0f, 0.32f), new Vector2(-0.22f, 0.62f), new Vector2(-0.58f, 0.6f), new Vector2(-0.78f, 0.25f), new Vector2(-0.6f, -0.2f), new Vector2(0f, -0.85f) };
            Lobe(b, left, 1f, a, c);
            Lobe(b, left, -1f, a, d);
            b.Box(new Vector3(0f, -0.1f, 0f), new Vector3(0.1f, 0.95f, 0.5f), gold);
            b.Box(new Vector3(0f, 0.1f, 0f), new Vector3(1.4f, 0.09f, 0.46f), gold);
            return b;
        }

        // Heart halves lie in the XY plane, so the (Z, Y) blade outline is turned by 90 degrees.
        private static void Lobe(MeshBuilder b, Vector2[] outline, float side, int color, int rim)
        {
            var part = new MeshBuilder();
            part.AddColor(Color.white);
            var points = new Vector2[outline.Length];
            for (int i = 0; i < points.Length; i++) points[i] = new Vector2(outline[i].x * side, outline[i].y);
            part.Blade(points, 0.6f, 0.12f, 0, 0, 0.45f);
            part.Transform(Quaternion.Euler(0f, 90f, 0f), Vector3.one, Vector3.zero);
            for (int i = 0; i + 2 < part.Vertices.Count; i += 3)
                b.Triangle(part.Vertices[i], part.Vertices[i + 1], part.Vertices[i + 2], i / 3 % 3 == 0 ? rim : color);
        }

        public static MeshBuilder VoidSigil()
        {
            var b = new MeshBuilder();
            int stone = b.AddColor(Iron), rim = b.AddColor(Gold, 0.15f), glow = b.AddColor(VoidLight, 1f), iris = b.AddColor(Void, 0.8f);
            b.Prism(new Vector3(0f, 0f, 0.1f), new Vector3(0f, 0f, -0.1f), 0.95f, 0.95f, 6, rim);
            b.Prism(new Vector3(0f, 0f, 0.1f), new Vector3(0f, 0f, -0.14f), 0.8f, 0.78f, 6, stone);
            b.Prism(new Vector3(0f, 0f, -0.12f), new Vector3(0f, 0f, -0.2f), 0.34f, 0.28f, 10, glow);
            b.Prism(new Vector3(0f, 0f, -0.18f), new Vector3(0f, 0f, -0.25f), 0.17f, 0.12f, 8, iris);
            for (int i = 0; i < 6; i++)
            {
                Quaternion turn = Quaternion.Euler(0f, 0f, i * 60f);
                b.Box(turn * new Vector3(0f, 0.53f, -0.15f), new Vector3(0.07f, 0.24f, 0.06f), turn, glow);
            }
            return b;
        }

        // ------------------------------------------------------------ charms

        public static MeshBuilder PhoenixEmber()
        {
            var b = new MeshBuilder();
            int red = b.AddColor(new Color(1f, 0.24f, 0.08f), 0.7f), orange = b.AddColor(new Color(1f, 0.55f, 0.1f), 0.8f), yellow = b.AddColor(new Color(1f, 0.92f, 0.45f), 1f);
            b.Prism(new Vector3(0f, -0.35f, 0f), new Vector3(0.05f, 0.95f, 0f), 0.42f, 0f, 7, red, orange);
            b.Prism(new Vector3(0f, -0.35f, 0f), new Vector3(0f, -0.75f, 0f), 0.42f, 0f, 7, red, orange);
            foreach (float side in new[] { -1f, 1f })
            {
                b.Blade(new[] { new Vector2(0f, -0.35f), new Vector2(0f, 0.12f), new Vector2(0.5f * side, 0.62f), new Vector2(0.95f * side, 0.78f), new Vector2(0.62f * side, 0.05f) }, 0.2f, 0.05f, orange, red);
            }
            Sphere(b, new Vector3(0f, -0.2f, 0f), 0.3f, yellow, yellow);
            b.Transform(Quaternion.Euler(0f, 90f, 0f), Vector3.one, Vector3.zero);
            return b;
        }

        public static MeshBuilder VoidSiphon()
        {
            var b = new MeshBuilder();
            int dark = b.AddColor(VoidDeep, 0.2f), vio = b.AddColor(Void, 0.6f), glow = b.AddColor(new Color(0.5f, 1f, 0.75f), 1f);
            const int segments = 14;
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.PI * 2f / segments, a1 = (i + 1) * Mathf.PI * 2f / segments;
                b.Prism(new Vector3(Mathf.Cos(a0) * 0.75f, Mathf.Sin(a0) * 0.75f, 0f), new Vector3(Mathf.Cos(a1) * 0.75f, Mathf.Sin(a1) * 0.75f, 0f), 0.13f, 0.13f, 5, vio, dark);
            }
            for (int i = 0; i < 3; i++)
            {
                Quaternion turn = Quaternion.Euler(0f, 0f, i * 120f);
                b.Prism(turn * new Vector3(0f, 0.66f, 0f), turn * new Vector3(0.22f, 0.2f, 0f), 0.12f, 0f, 4, glow, vio);
            }
            Sphere(b, Vector3.zero, 0.2f, glow, glow);
            return b;
        }

        public static MeshBuilder StarlightPrism()
        {
            var b = new MeshBuilder();
            int white = b.AddColor(new Color(1f, 1f, 1f), 0.8f), cyan = b.AddColor(Astral, 0.7f), pink = b.AddColor(new Color(1f, 0.6f, 0.9f), 0.7f), gold = b.AddColor(new Color(1f, 0.9f, 0.5f), 0.8f);
            b.Prism(Vector3.zero, new Vector3(0f, 1f, 0f), 0.28f, 0f, 4, white, cyan);
            b.Prism(Vector3.zero, new Vector3(0f, -1f, 0f), 0.28f, 0f, 4, cyan, pink);
            b.Prism(Vector3.zero, new Vector3(0.8f, 0f, 0f), 0.25f, 0f, 4, white, gold);
            b.Prism(Vector3.zero, new Vector3(-0.8f, 0f, 0f), 0.25f, 0f, 4, pink, gold);
            foreach (float x in new[] { -1f, 1f })
                foreach (float y in new[] { -1f, 1f })
                    b.Prism(Vector3.zero, new Vector3(x * 0.42f, y * 0.42f, 0f), 0.18f, 0f, 4, gold, white);
            return b;
        }

        // ------------------------------------------------------------ helpers

        /// <summary>Faceted ball.</summary>
        public static void Sphere(MeshBuilder b, Vector3 center, float radius, int color, int alt)
        {
            const int rings = 5, sides = 8;
            for (int r = 0; r < rings; r++)
            {
                float v0 = Mathf.PI * r / rings - Mathf.PI / 2f, v1 = Mathf.PI * (r + 1) / rings - Mathf.PI / 2f;
                for (int s = 0; s < sides; s++)
                {
                    float u0 = Mathf.PI * 2f * s / sides, u1 = Mathf.PI * 2f * (s + 1) / sides;
                    Vector3 p00 = OnSphere(u0, v0), p10 = OnSphere(u1, v0), p01 = OnSphere(u0, v1), p11 = OnSphere(u1, v1);
                    int c = (r + s) % 2 == 0 ? color : alt;
                    b.Triangle(center + p00 * radius, center + p01 * radius, center + p11 * radius, c);
                    b.Triangle(center + p00 * radius, center + p11 * radius, center + p10 * radius, c);
                }
            }
        }

        private static Vector3 OnSphere(float u, float v)
        {
            return new Vector3(Mathf.Cos(v) * Mathf.Cos(u), Mathf.Sin(v), Mathf.Cos(v) * Mathf.Sin(u));
        }
    }
}
