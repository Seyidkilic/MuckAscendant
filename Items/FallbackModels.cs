using UnityEngine;

namespace MuckAscendant.Items
{
    /// <summary>Shared colours and the simple models used when the embedded bundle cannot be read.</summary>
    public static class FallbackModels
    {
        public static readonly Color Wood = new Color(0.45f, 0.28f, 0.12f);
        public static readonly Color Steel = new Color(0.78f, 0.82f, 0.86f);
        public static readonly Color BladeSteel = new Color(0.85f, 0.88f, 0.92f);
        public static readonly Color Grip = new Color(0.12f, 0.12f, 0.14f);
        public static readonly Color Gold = new Color(0.85f, 0.65f, 0.10f);
        public static readonly Color Outline = new Color(0.05f, 0.04f, 0.07f, 1f);

        public static MeshBuilder Katana()
        {
            var b = new MeshBuilder();
            int blade = b.AddColor(BladeSteel), edge = b.AddColor(Color.white), gold = b.AddColor(Gold), grip = b.AddColor(Grip);
            b.Prism(new Vector3(0f, 0f, -0.5f), new Vector3(0f, 0f, 0.25f), 0.09f, 0.08f, 6, grip);
            b.Box(new Vector3(0f, 0f, 0.28f), new Vector3(0.1f, 0.34f, 0.06f), gold);
            b.Blade(new[] { new Vector2(0.3f, -0.09f), new Vector2(0.3f, 0.09f), new Vector2(2.4f, 0.16f), new Vector2(2.75f, 0.2f), new Vector2(2.4f, -0.02f) }, 0.07f, 0.01f, blade, edge);
            return b;
        }

        public static MeshBuilder Axe()
        {
            var b = new MeshBuilder();
            int wood = b.AddColor(Wood), steel = b.AddColor(Steel), edge = b.AddColor(BladeSteel);
            b.Prism(new Vector3(0f, 0f, -0.6f), new Vector3(0f, 0f, 1.3f), 0.06f, 0.05f, 6, wood);
            b.Box(new Vector3(0f, 0f, 1.05f), new Vector3(0.14f, 0.26f, 0.34f), steel);
            b.Blade(new[] { new Vector2(0.95f, -0.1f), new Vector2(1.15f, -0.1f), new Vector2(1.4f, -0.5f), new Vector2(1.05f, -0.58f), new Vector2(0.7f, -0.5f) }, 0.12f, 0.02f, steel, edge);
            return b;
        }

        public static MeshBuilder Pickaxe()
        {
            var b = new MeshBuilder();
            int wood = b.AddColor(Wood), steel = b.AddColor(Steel);
            b.Prism(new Vector3(0f, 0f, -0.6f), new Vector3(0f, 0f, 1.1f), 0.06f, 0.05f, 6, wood);
            b.Box(new Vector3(0f, 0f, 1f), new Vector3(0.24f, 0.14f, 0.2f), steel);
            b.Prism(new Vector3(0.1f, 0f, 1f), new Vector3(0.68f, 0f, 0.8f), 0.1f, 0f, 4, steel);
            b.Prism(new Vector3(-0.1f, 0f, 1f), new Vector3(-0.68f, 0f, 0.8f), 0.1f, 0f, 4, steel);
            return b;
        }
    }
}
