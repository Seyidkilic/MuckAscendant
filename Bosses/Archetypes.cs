using System;
using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Items;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>Values are sent over the network: append only.</summary>
    public enum ArchetypeKind
    {
        InfernoLord = 0,
        FrostWarden = 1,
        ShadowAssassin = 2,
        AncientColossus = 3,
        VoidSovereign = 4,
        Voidling = 5,
        EnderBob = 6,
        SkySeraph = 7,
        TowerSentinel = 8,
        CrystalStalker = 9,
        SkyWarden = 10
    }

    public sealed class ArchetypeDef
    {
        public ArchetypeKind Kind;
        public string Name;
        public string Warning;             // banner subtitle
        public string MobName;             // game monster whose body and animations are used
        public Color Tint;
        public float TintAmount = 0.65f;
        public float Emission = 0.35f;     // glow of the body; dark monster textures need more
        public string ChatColor;
        public float Health = 1f;          // relative to the base monster, on top of the day curve
        public float Scale = 1f;           // relative to MiniBossScale
        public float Speed = 1f;
        public float PhysicalResist;       // 0.5 = weapon hits deal half
        public bool IsMiniBoss = true;
        public float AnimationSpeed = 1f;
        public float CharmChance;
        public Func<InventoryItem> Gem;
        public Func<Powerup> Charm;        // null = any charm
        public EliteDrop[] Drops = new EliteDrop[0];
        /// <summary>Model of the Skyrealm bundle worn over the base monster's body, or null for a tinted base monster.</summary>
        public string Model;
        public float ModelScale = 1f;
        /// <summary>Lives in the Skyrealm: never chosen as a mini-boss, keeps out of the island's enemy count.</summary>
        public bool Skyborn;
        /// <summary>Finds the base monster when it is not looked up by <see cref="MobName"/> (Bob comes from the ship).</summary>
        public Func<MobType> MobSource;

        private MobType mob;

        public MobType Mob
        {
            get
            {
                if (mob != null) return mob;
                if (MobSource != null)
                {
                    mob = MobSource();
                    if (mob == null) Log.Error("Monster of " + Name + " not found, it cannot spawn.");
                    return mob;
                }
                MobSpawner spawner = MobSpawner.Instance;
                if (spawner == null || spawner.allMobs == null) return null;
                foreach (MobType type in spawner.allMobs)
                    if (type != null && string.Equals(type.name, MobName, StringComparison.OrdinalIgnoreCase)) return mob = type;
                Log.Error("Monster '" + MobName + "' not found, " + Name + " cannot spawn.");
                return null;
            }
        }

        public string ColoredName { get { return "<color=" + ChatColor + ">" + Name + "</color>"; } }
    }

    public static class Archetypes
    {
        private static readonly ArchetypeDef[] all =
        {
            new ArchetypeDef
            {
                Kind = ArchetypeKind.InfernoLord, Name = "Inferno Lord", Warning = "Keep moving - the ground itself will burn",
                MobName = "Gronk", Tint = new Color(1.00f, 0.42f, 0.04f), ChatColor = "#ff7a1a", Emission = 0.5f,
                Gem = () => BossGems.All[BossGems.Orange].Item, Charm = () => CharmRegistry.PhoenixEmber, CharmChance = 0.15f,
                Drops = new[] { new EliteDrop("Voidium Shard", 3, 6), new EliteDrop("Coal", 10, 20), new EliteDrop("Obamium bar", 2, 5, 0.7f), new EliteDrop("Coin", 30, 60) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.FrostWarden, Name = "Frost Warden", Warning = "Its ice armor shrugs off steel - use magic",
                MobName = "Chief", Tint = new Color(0.25f, 0.60f, 1.00f), ChatColor = "#5aa9ff", PhysicalResist = 0.5f, Health = 0.8f,
                Gem = () => BossGems.All[BossGems.Blue].Item, Charm = () => CharmRegistry.StarlightPrism, CharmChance = 0.15f,
                Drops = new[] { new EliteDrop("Voidium Shard", 3, 6), new EliteDrop("Mithril bar", 6, 12), new EliteDrop("Adamantite bar", 3, 7, 0.7f), new EliteDrop("Coin", 30, 60) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.ShadowAssassin, Name = "Shadow Assassin", Warning = "Watch your back",
                MobName = "Goblin", Tint = new Color(0.34f, 0.10f, 0.62f), TintAmount = 0.8f, Emission = 0.6f, ChatColor = "#b06bff",
                Health = 8.5f, Scale = 1.3f, Speed = 2.1f, AnimationSpeed = 1.7f,
                Gem = () => AstralContent.ShadowEssence, Charm = () => CharmRegistry.VoidSiphon, CharmChance = 0.15f,
                Drops = new[] { new EliteDrop("Voidium Shard", 4, 7), new EliteDrop("Ruby", 2, 4), new EliteDrop("Coin", 60, 120) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.AncientColossus, Name = "Ancient Colossus", Warning = "When it raises its arms, jump",
                MobName = "Big Chunk", Tint = new Color(0.80f, 0.10f, 0.08f), ChatColor = "#ff4a3d", PhysicalResist = 0.2f, Health = 1.15f, Scale = 1.1f,
                Gem = () => BossGems.All[BossGems.Red].Item, CharmChance = 0.15f,
                Drops = new[] { new EliteDrop("Voidium Shard", 3, 6), new EliteDrop("Chunkium bar", 3, 6), new EliteDrop("Obamium bar", 1, 3, 0.5f), new EliteDrop("Coin", 30, 60) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.VoidSovereign, Name = "Void Sovereign", Warning = "Devourer of Stars",
                MobName = "Guardian", Tint = new Color(0.42f, 0.10f, 0.80f), TintAmount = 0.75f, ChatColor = "#d68bff",
                Health = 8f, Scale = 1.35f, Speed = 1.1f, PhysicalResist = 0.15f, IsMiniBoss = false,
                Drops = new[] { new EliteDrop("Coin", 250, 400) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.Voidling, Name = "Voidling", Warning = "",
                MobName = "Goblin", Tint = new Color(0.55f, 0.12f, 0.95f), TintAmount = 0.9f, Emission = 0.7f, ChatColor = "#d68bff",
                Health = 1.4f, Scale = 0.75f, Speed = 1.7f, AnimationSpeed = 1.2f, IsMiniBoss = false,
                Drops = new[] { new EliteDrop("Voidium Shard", 1, 1, 0.15f) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.EnderBob, Name = "Ender Bob", Warning = "Wyrm of the Last Tide",
                MobName = "Bob", MobSource = () => Boat.Instance != null ? Boat.Instance.dragonBoss : null,
                Tint = new Color(0.10f, 0.78f, 0.72f), TintAmount = 0.55f, Emission = 0.45f, ChatColor = "#1fb8a8",
                IsMiniBoss = false,
                Drops = new[] { new EliteDrop("Coin", 300, 500) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.SkySeraph, Name = "Sky Seraph", Warning = "",
                MobName = "Goblin", Tint = new Color(0.55f, 0.92f, 1f), ChatColor = "#8fe9ff", Model = "sky_seraph", Skyborn = true,
                Health = 2.6f, Scale = 1.1f, Speed = 1.35f, IsMiniBoss = false,
                Drops = new[] { new EliteDrop("Sky Shard", 1, 2, 0.75f), new EliteDrop("Coin", 15, 30), new EliteDrop("Astral Crystal", 1, 1, 0.2f) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.TowerSentinel, Name = "Tower Sentinel", Warning = "",
                MobName = "Goblin", Tint = new Color(1f, 0.76f, 0.28f), ChatColor = "#ffc247", Model = "tower_sentinel", Skyborn = true,
                Health = 6.5f, Scale = 1.45f, Speed = 0.85f, PhysicalResist = 0.25f, AnimationSpeed = 0.85f, IsMiniBoss = false,
                Drops = new[] { new EliteDrop("Sky Shard", 2, 4), new EliteDrop("Coin", 40, 80), new EliteDrop("Obamium bar", 1, 2, 0.4f) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.CrystalStalker, Name = "Crystal Stalker", Warning = "",
                MobName = "Goblin", Tint = new Color(0.78f, 0.36f, 1f), ChatColor = "#c77dff", Model = "crystal_stalker", Skyborn = true,
                Health = 1.9f, Scale = 1f, Speed = 2.1f, AnimationSpeed = 1.4f, IsMiniBoss = false,
                Drops = new[] { new EliteDrop("Sky Shard", 1, 2, 0.6f), new EliteDrop("Voidium Shard", 1, 1, 0.3f), new EliteDrop("Coin", 10, 25) }
            },
            new ArchetypeDef
            {
                Kind = ArchetypeKind.SkyWarden, Name = "Sky Warden", Warning = "Keeper of the high towers",
                MobName = "Guardian", Tint = new Color(1f, 0.84f, 0.36f), ChatColor = "#ffd76a", Model = "sky_warden", Skyborn = true,
                Health = 7f, Scale = 1.3f, Speed = 1.15f, PhysicalResist = 0.1f, IsMiniBoss = false,
                Drops = new[] { new EliteDrop("Coin", 300, 450) }
            },
        };

        public static IReadOnlyList<ArchetypeDef> All { get { return all; } }

        public static ArchetypeDef Get(ArchetypeKind kind)
        {
            foreach (ArchetypeDef def in all) if (def.Kind == kind) return def;
            return null;
        }

        public static ArchetypeDef RandomMiniBoss()
        {
            var pool = new List<ArchetypeDef>();
            foreach (ArchetypeDef def in all) if (def.IsMiniBoss) pool.Add(def);
            return pool[UnityEngine.Random.Range(0, pool.Count)];
        }
    }
}
