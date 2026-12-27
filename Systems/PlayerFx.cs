using MuckAscendant.Core;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Systems
{
    /// <summary>Values are sent over the network: append only.</summary>
    public enum PlayerFxKind
    {
        Wave = 0,
        VoidBolt = 1,
        StormOrb = 2,
        Lightning = 3,
        RiftDash = 4,
        Aegis = 5,
        Phoenix = 6,
        Star = 7,
        Siphon = 8,
        Block = 9,
        Parry = 10
    }

    /// <summary>
    /// Look and sound of everything players do. Shown at once on the acting player's screen and relayed by the host to
    /// everyone else. Purely visual: damage is always dealt by the acting player's own game.
    /// </summary>
    public static class PlayerFx
    {
        private static readonly Color astral = new Color(0.36f, 0.92f, 1f);
        private static readonly Color violet = new Color(0.72f, 0.32f, 1f);
        private static readonly Color rose = new Color(1f, 0.30f, 0.65f);
        private static readonly Color fire = new Color(1f, 0.45f, 0.08f);
        private static readonly Color star = new Color(0.95f, 0.95f, 0.75f);
        private static readonly Color siphon = new Color(0.35f, 1f, 0.65f);

        public static void Init()
        {
            // The host checks the effect and relays it with the sender's id, so nobody can show effects in another's name.
            ModNet.OnHost(NetOp.PlayerFx, (sender, packet) =>
            {
                var kind = NetRead.Enum<PlayerFxKind>(packet, "effect");
                Vector3 a = NetRead.Position(packet, "from"), b = NetRead.Position(packet, "to");
                ModNet.Broadcast(NetOp.PlayerFx, p =>
                {
                    p.Write(sender);
                    p.Write((int)kind);
                    p.Write(a);
                    p.Write(b);
                });
            });
            ModNet.OnClient(NetOp.PlayerFx, (sender, packet) =>
            {
                int actor = NetRead.Int(packet, 0, 4096, "player");
                var kind = NetRead.Enum<PlayerFxKind>(packet, "effect");
                Vector3 a = NetRead.Position(packet, "from"), b = NetRead.Position(packet, "to");
                // Purely visual, so it is skipped while loading; the acting player already saw it.
                if (Session.InGame && LocalClient.instance != null && actor != LocalClient.instance.myId) Show(kind, a, b, false);
            });
        }

        /// <summary>For projectiles a = origin, b = direction; for the rest a = from, b = to.</summary>
        public static void Play(PlayerFxKind kind, Vector3 a, Vector3 b)
        {
            Show(kind, a, b, true);
            ModNet.Request(NetOp.PlayerFx, p =>
            {
                p.Write((int)kind);
                p.Write(a);
                p.Write(b);
            });
        }

        private static void Show(PlayerFxKind kind, Vector3 a, Vector3 b, bool own)
        {
            switch (kind)
            {
                case PlayerFxKind.Wave:
                    AbilityProjectile.Launch(ProjectileKind.Wave, a, b, own);
                    Vfx.Flash(a, astral, 16f, 4f, 0.35f);
                    Sfx.Play(Sfx.Spin, a, 0.9f, 0.85f);
                    Sfx.Play(Sfx.Magic, a, 0.7f, 0.9f);
                    break;
                case PlayerFxKind.VoidBolt:
                    AbilityProjectile.Launch(ProjectileKind.VoidBolt, a, b, own);
                    Sfx.Play(Sfx.Magic, a, 0.45f, 1.45f, 45f);
                    break;
                case PlayerFxKind.StormOrb:
                    AbilityProjectile.Launch(ProjectileKind.StormOrb, a, b, own);
                    Vfx.Flash(a, violet, 18f, 4f, 0.4f);
                    Sfx.Play(Sfx.LaserCharge, a, 0.6f, 1.6f);
                    break;
                case PlayerFxKind.Lightning:
                    Vfx.Lightning(a, b, violet, 0.55f, 0.45f);
                    Vfx.Lightning(a, b, Color.white, 0.2f, 0.3f);
                    Vfx.Burst(b, violet, 16, 8f, 0.4f, 0.5f);
                    Vfx.Flash(b, violet, 14f, 4f, 0.3f);
                    Sfx.Play(Sfx.Electric, b, 0.6f, 1.15f);
                    break;
                case PlayerFxKind.RiftDash:
                    Vfx.Beam(a + Vector3.up, b + Vector3.up, rose, 1.5f, 0.5f);
                    Vfx.Beam(a + Vector3.up, b + Vector3.up, Color.white, 0.4f, 0.35f);
                    for (float t = 0f; t <= 1f; t += 0.14f) Vfx.Burst(Vector3.Lerp(a, b, t) + Vector3.up, rose, 5, 4f, 0.45f, 0.6f, 0.8f);
                    Sfx.Play(Sfx.Whoosh, b, 1f, 1.25f);
                    Sfx.Play(Sfx.Swing, b, 0.8f, 0.8f);
                    break;
                case PlayerFxKind.Aegis:
                    Vfx.Ring(a, astral, 1f, 9f, 0.5f, 0.9f);
                    Vfx.Ring(a, Color.white, 0.5f, 7f, 0.4f, 0.35f);
                    Vfx.Burst(a + Vector3.up * 1.5f, astral, 50, 18f, 0.35f, 0.6f, 3f);
                    Vfx.Flash(a + Vector3.up * 2f, astral, 26f, 5f, 0.5f);
                    Sfx.Play(Sfx.Armor, a, 1f, 0.8f);
                    Sfx.Play(Sfx.Electric, a, 0.6f, 0.7f);
                    break;
                case PlayerFxKind.Phoenix:
                    Vfx.Explosion(a + Vector3.up, fire, 12f);
                    for (int i = 0; i < 24; i++)
                        Vfx.Spark(a + Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward * 1.5f, Vector3.up * Random.Range(5f, 12f), fire, 0.9f, 1.4f);
                    Sfx.Play(Sfx.FireExplosion, a, 1f, 0.7f);
                    Sfx.Play(Sfx.Roar, a, 0.4f, 1.8f);
                    break;
                case PlayerFxKind.Star:
                    Vfx.Beam(a, b, star, 0.5f, 0.35f);
                    Vfx.Burst(a, star, 8, 3f, 0.3f, 0.4f);
                    Vfx.Burst(b, star, 14, 7f, 0.4f, 0.5f);
                    Sfx.Play(Sfx.Crit, b, 0.5f, 1.5f, 45f);
                    break;
                case PlayerFxKind.Block:
                case PlayerFxKind.Parry:
                    Shields.ShowImpact(a, b, kind == PlayerFxKind.Parry);
                    if (own) ShieldVisuals.Strike(kind == PlayerFxKind.Parry);
                    break;
                case PlayerFxKind.Siphon:
                    for (int i = 0; i < 10; i++) Vfx.Spark(a + Random.insideUnitSphere, (b + Vector3.up - a) * 1.6f + Random.insideUnitSphere * 2f, siphon, 0.45f, 0.6f);
                    break;
            }
        }

        public static void Impact(ProjectileKind kind, Vector3 position)
        {
            Color color = kind == ProjectileKind.Wave ? astral : violet;
            Vfx.Burst(position, color, 14, 8f, 0.4f, 0.5f);
            Vfx.Flash(position, color, 10f, 3f, 0.25f);
            Sfx.Play(kind == ProjectileKind.Wave ? Sfx.Wind : Sfx.LaserHit, position, 0.5f, 1.2f, 50f);
        }
    }
}
