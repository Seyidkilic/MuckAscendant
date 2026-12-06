using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>Procedural models of the post-game items: abyssal teal and deep violet, with bone-white accents.</summary>
    public static class EnderModels
    {
        public static readonly Color Abyss = new Color(0.10f, 0.78f, 0.72f);
        public static readonly Color AbyssLight = new Color(0.62f, 1.00f, 0.92f);
        public static readonly Color AbyssDeep = new Color(0.03f, 0.18f, 0.24f);
        public static readonly Color Bone = new Color(0.92f, 0.88f, 0.78f);
        public static readonly Color Ember = new Color(0.62f, 0.22f, 1.00f);

        /// <summary>A hexagonal dragon scale with a raised spine.</summary>
        public static MeshBuilder Scale()
        {
            var b = new MeshBuilder();
            int plate = b.AddColor(Abyss, 0.35f), deep = b.AddColor(AbyssDeep, 0.1f), rim = b.AddColor(AbyssLight, 0.9f), spine = b.AddColor(Bone, 0.05f);
            b.Prism(new Vector3(0f, 0f, 0.07f), new Vector3(0f, 0f, -0.07f), 0.9f, 0.82f, 6, rim);
            b.Prism(new Vector3(0f, 0f, 0.09f), new Vector3(0f, 0f, -0.11f), 0.74f, 0.7f, 6, plate, deep);
            b.Prism(new Vector3(0f, -0.6f, -0.1f), new Vector3(0f, 0.68f, -0.1f), 0.12f, 0.03f, 4, spine, rim);
            for (int i = 0; i < 3; i++)
            {
                float y = -0.35f + i * 0.32f;
                b.Box(new Vector3(0.3f, y, -0.12f), new Vector3(0.24f, 0.05f, 0.05f), Quaternion.Euler(0f, 0f, 28f), rim);
                b.Box(new Vector3(-0.3f, y, -0.12f), new Vector3(0.24f, 0.05f, 0.05f), Quaternion.Euler(0f, 0f, -28f), rim);
            }
            return b;
        }

        /// <summary>A curled war horn carved from a scale of Bob, banded in gold, glowing at the mouth.</summary>
        public static MeshBuilder Horn()
        {
            var b = new MeshBuilder();
            int bone = b.AddColor(Bone, 0.05f), shade = b.AddColor(new Color(0.62f, 0.56f, 0.48f)), gold = b.AddColor(AstralModels.Gold, 0.2f);
            int glow = b.AddColor(AbyssLight, 1f), deep = b.AddColor(AbyssDeep, 0.3f);
            const int segments = 8;
            Vector3 previous = Point(0f);
            for (int i = 1; i <= segments; i++)
            {
                float t = i / (float)segments;
                Vector3 next = Point(t);
                float from = Mathf.Lerp(0.42f, 0.05f, (i - 1) / (float)segments), to = Mathf.Lerp(0.42f, 0.05f, t);
                b.Prism(previous, next, from, to, 8, i % 3 == 0 ? gold : bone, i % 3 == 0 ? gold : shade);
                previous = next;
            }
            Vector3 mouth = Point(0f), inward = (Point(0.08f) - mouth).normalized;
            b.Prism(mouth - inward * 0.04f, mouth + inward * 0.06f, 0.47f, 0.45f, 10, gold);
            b.Prism(mouth - inward * 0.05f, mouth + inward * 0.2f, 0.36f, 0.2f, 10, glow, deep);
            return b;
        }

        // Spiral path of the horn, from the mouth (t = 0) to the tip (t = 1).
        private static Vector3 Point(float t)
        {
            float angle = Mathf.Lerp(-0.4f, 2.6f, t);
            float radius = Mathf.Lerp(1.05f, 0.55f, t);
            return new Vector3(Mathf.Sin(angle) * radius, Mathf.Cos(angle) * radius - 0.2f, t * 0.35f);
        }

        /// <summary>A long serrated greatsword: a dragon fang set into a bone hilt.</summary>
        public static MeshBuilder Wyrmfang()
        {
            var b = new MeshBuilder();
            int grip = b.AddColor(AstralModels.Iron), bone = b.AddColor(Bone, 0.06f), fang = b.AddColor(new Color(0.85f, 0.95f, 0.93f), 0.15f);
            int edge = b.AddColor(Abyss, 0.95f), core = b.AddColor(AbyssLight, 1f), ember = b.AddColor(Ember, 0.8f);
            b.Prism(new Vector3(0f, 0f, -0.85f), new Vector3(0f, 0f, 0.12f), 0.065f, 0.06f, 6, grip);
            b.Prism(new Vector3(0f, 0f, -0.85f), new Vector3(0f, 0f, -1.05f), 0.12f, 0f, 6, bone);
            for (int i = 0; i < 4; i++) b.Box(new Vector3(0f, 0f, -0.68f + i * 0.22f), new Vector3(0.15f, 0.15f, 0.05f), bone);
            // Guard: two curved fangs pointing forward.
            for (int side = -1; side <= 1; side += 2)
            {
                b.Prism(new Vector3(0f, 0.04f * side, 0.2f), new Vector3(0f, 0.42f * side, 0.3f), 0.09f, 0.06f, 5, bone);
                b.Prism(new Vector3(0f, 0.42f * side, 0.3f), new Vector3(0f, 0.5f * side, 0.62f), 0.06f, 0f, 5, fang);
            }
            b.Prism(new Vector3(0.1f, 0f, 0.3f), new Vector3(-0.1f, 0f, 0.3f), 0.13f, 0.13f, 8, ember);
            // Blade: smooth front edge, serrated back, glowing fuller.
            b.Blade(new[]
            {
                new Vector2(0.3f, -0.17f), new Vector2(0.3f, 0.17f), new Vector2(1.2f, 0.24f), new Vector2(2.4f, 0.2f),
                new Vector2(3.0f, 0.02f), new Vector2(2.5f, -0.16f), new Vector2(1.2f, -0.2f)
            }, 0.13f, 0.02f, fang, edge, 0.3f);
            for (int i = 0; i < 5; i++)
            {
                float z = 0.75f + i * 0.38f;
                b.Prism(new Vector3(0f, 0.2f, z), new Vector3(0f, 0.36f, z + 0.16f), 0.05f, 0f, 4, fang, edge);
            }
            b.Box(new Vector3(0f, 0.01f, 1.55f), new Vector3(0.15f, 0.05f, 1.6f), core);
            return b;
        }
    }
}
