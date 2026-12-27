using System.IO;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace MuckAscendant.Core
{
    /// <summary>
    /// All tunables, stored in BepInEx/config/MuckAscendant.cfg (created on first launch).
    /// [Host] settings are read on the host only; [All] settings must be identical for every player in a lobby.
    /// </summary>
    public static class ModConfig
    {
        public const string FileName = "MuckAscendant.cfg";

        /// <summary>Config file name used up to 3.5.0; its settings are carried over once.</summary>
        public const string LegacyFileName = "MuckIlkMod.cfg";

        // General
        public static ConfigEntry<bool> VerboseLogging, UnlockRecipesImmediately, PerkChoiceOnChests;

        // World generation
        public static ConfigEntry<float> BossShrineMultiplier, BattleShrineMultiplier, LootChestMultiplier;

        // Ore
        public static ConfigEntry<int> AstralStartDay, AstralNodesPerDay, AstralMaxNodes, AstralNodeHp;
        public static ConfigEntry<float> AstralRarity, VoidiumDropChance, AstralYieldMultiplier;

        // Mini-bosses
        public static ConfigEntry<bool> ArchetypeShrines, ArchetypeRaids;
        public static ConfigEntry<int> RaidStartDay, RaidIntervalDays;
        public static ConfigEntry<float> NightSpawnChance;
        public static ConfigEntry<int> NightSpawnStartDay;
        public static ConfigEntry<float> MiniBossHpMultiplier, MiniBossDamageMultiplier, MiniBossAbilityCooldown, MiniBossScale;

        // Raid boss
        public static ConfigEntry<bool> RaidBossNaturalSpawn;
        public static ConfigEntry<int> RaidBossFirstDay, RaidBossIntervalDays, RaidBossMaxMinions;
        public static ConfigEntry<float> RaidBossHpMultiplier, RaidBossDamageMultiplier, RaidBossEnrageThreshold, RaidBossEnrageSpeed;

        // Scaling
        public static ConfigEntry<bool> ScalingEnabled;
        public static ConfigEntry<int> ScalingStartDay;
        public static ConfigEntry<float> HpPerDay, DamagePerDay, LootPerDay, HpPerGearTier, DamagePerGearTier, LootPerGearTier;
        public static ConfigEntry<float> MaxHpScale, MaxDamageScale, MaxLootScale;

        // Player gear
        public static ConfigEntry<float> AbilityCooldownMultiplier, AbilityDamageMultiplier;
        public static ConfigEntry<float> CleaverCooldown, ScepterCooldown, EclipseCooldown;
        public static ConfigEntry<float> AegisCooldown, AegisShield, AegisNovaDamage, SurgeLifesteal, SurgeSpeed, SurgeDuration;
        public static ConfigEntry<float> PhoenixCooldown, WyrmfangCooldown;

        // Presentation
        public static ConfigEntry<bool> ShowCooldownHud, ShowFloatingText, ShowBanners;
        public static ConfigEntry<float> ParticleDensity, EffectVolume, ScreenShake;

        // Saves
        public static ConfigEntry<bool> AutoSaveOnNewDay;
        public static ConfigEntry<int> MaxSaveSlots;
        public static ConfigEntry<float> SnapshotTimeoutSeconds, RestoreGraceSeconds, SnapshotPushSeconds;
        public static ConfigEntry<float> ClientAutoSaveSeconds, ClientRestoreDelaySeconds;

        // Post-game
        public static ConfigEntry<bool> PostGameEnabled;
        public static ConfigEntry<int> MaxAscension;
        public static ConfigEntry<float> AscensionHealth, AscensionDamage, AscensionLoot, AscensionNightSpawn;
        public static ConfigEntry<float> ReturnSeconds, DecisionDelaySeconds;

        // Ender Bob
        public static ConfigEntry<bool> EnderBobNaturalSpawn;
        public static ConfigEntry<int> EnderBobFirstDelayDays, EnderBobIntervalDays, EnderBobMaxMinions;
        public static ConfigEntry<float> EnderBobHpMultiplier, EnderBobDamageMultiplier, EnderBobScale, EnderBobEnrageSpeed;
        // Debug
        public static ConfigEntry<bool> DebugToolsEnabled;
        public static ConfigEntry<KeyCode> DebugKey;
        public static ConfigEntry<KeyCode> BlockKey;
        public static ConfigEntry<float> ParryWindow;
        public static ConfigEntry<int> OpChests;
        public static ConfigEntry<float> OpChestDailyChance, OpChestPriceFactor;

        private static ConfigFile file;

        /// <summary>
        /// Copies the 3.x settings file to the new name when no new file exists yet. The old file is left in place as a
        /// backup; section and key names are unchanged, so every value carries over.
        /// </summary>
        private static void MigrateLegacyFile(string path)
        {
            string legacy = Path.Combine(Paths.ConfigPath, LegacyFileName);
            if (File.Exists(path) || !File.Exists(legacy)) return;
            try
            {
                File.Copy(legacy, path);
                Log.Info("Settings carried over from " + LegacyFileName + " to " + FileName + ". The old file can be deleted.");
            }
            catch (IOException e)
            {
                Log.Warn("Could not carry over " + LegacyFileName + "; default settings are used. " + e.Message);
            }
            catch (System.UnauthorizedAccessException e)
            {
                Log.Warn("Could not carry over " + LegacyFileName + "; default settings are used. " + e.Message);
            }
        }

        public static void Init()
        {
            string path = Path.Combine(Paths.ConfigPath, FileName);
            MigrateLegacyFile(path);
            file = new ConfigFile(path, true);

            const string general = "1 - General";
            UnlockRecipesImmediately = Bind(general, "UnlockRecipesImmediately", true,
                "Show this mod's recipes in the crafting stations from the start. If false they unlock when you first pick up an ingredient.");
            PerkChoiceOnChests = Bind(general, "PerkChoiceOnChests", true,
                "[Host] Whoever opens a loot chest (host or connected player) picks one of three powerups instead of receiving a random one. Players with an older mod version get the random one.");
            VerboseLogging = Bind(general, "VerboseLogging", false,
                "Write item tables, recipes and spawn positions to BepInEx/LogOutput.log.");

            const string world = "2 - World Generation";
            const string same = " [Host] The host's value is sent through the lobby and used by every player, so all players generate the same island.";
            BossShrineMultiplier = Bind(world, "BossShrineMultiplier", 3f, "Number of normal boss shrines (Big Chunk, Gronk, Chief)." + same, 1f, 20f);
            BattleShrineMultiplier = Bind(world, "BattleShrineMultiplier", 3f, "Number of three-mob battle shrines." + same, 1f, 20f);
            LootChestMultiplier = Bind(world, "LootChestMultiplier", 3f, "Number of loot chests. Coloured Guardian shrines are never changed." + same, 1f, 20f);

            const string ore = "3 - Astral Ore";
            AstralStartDay = Bind(ore, "StartDay", 7, "[Host] First day on which Astral Crystals fall from the sky.", 0, 100);
            AstralNodesPerDay = Bind(ore, "NodesPerDay", 4, "[Host] Crystals that land at the start of each day, before Rarity is applied.", 0, 40);
            AstralRarity = Bind(ore, "Rarity", 1f, "[Host] Multiplier for the number of crystals per day. 0.5 = half as many, 2 = twice as many.", 0f, 10f);
            AstralMaxNodes = Bind(ore, "MaxNodes", 20, "[Host] No new crystals land while this many are still standing.", 0, 100);
            AstralNodeHp = Bind(ore, "NodeHealth", 2500, "[Host] Durability of one crystal. For comparison: an Obamium rock has 1500.", 100, 100000);
            AstralYieldMultiplier = Bind(ore, "YieldMultiplier", 1f, "[Host] Multiplier for the Astral Crystals gained per node (base 4-8).", 0.1f, 10f);
            VoidiumDropChance = Bind(ore, "VoidiumDropChance", 0.06f, "[Host] Chance that an ordinary enemy drops a Voidium Shard once crystals have started falling.", 0f, 1f);

            const string mini = "4 - Mini-Bosses";
            ArchetypeShrines = Bind(mini, "SpawnBeaconShrines", true, "[Host] Place one beacon-lit, single-use shrine per mini-boss archetype.");
            ArchetypeRaids = Bind(mini, "RaidsEnabled", true, "[Host] Periodic raids in which a random archetype hunts the players.");
            RaidStartDay = Bind(mini, "RaidStartDay", 10, "[Host] First raid day.", 1, 200);
            RaidIntervalDays = Bind(mini, "RaidIntervalDays", 5, "[Host] Days between raids.", 1, 100);
            NightSpawnStartDay = Bind(mini, "NightSpawnStartDay", 8, "[Host] First night on which an archetype can appear on its own.", 1, 200);
            NightSpawnChance = Bind(mini, "NightSpawnChance", 0.15f, "[Host] Chance per night (from NightSpawnStartDay) that one random archetype appears.", 0f, 1f);
            MiniBossHpMultiplier = Bind(mini, "HealthMultiplier", 1f, "[Host] Mini-boss health multiplier.", 0.1f, 20f);
            MiniBossDamageMultiplier = Bind(mini, "DamageMultiplier", 1.25f, "[Host] Mini-boss damage multiplier (attacks and abilities).", 0.1f, 10f);
            MiniBossAbilityCooldown = Bind(mini, "AbilityCooldownMultiplier", 1f, "[Host] Time between mini-boss abilities. Lower = more aggressive.", 0.25f, 5f);
            MiniBossScale = Bind(mini, "Scale", 1.45f, "[All] Size of a mini-boss relative to the normal monster.", 1f, 3f);

            const string raid = "5 - Raid Boss";
            RaidBossNaturalSpawn = Bind(raid, "NaturalSpawn", true, "[Host] The Void Sovereign also arrives on its own. If false it only comes when a Void Sigil is used.");
            RaidBossFirstDay = Bind(raid, "FirstDay", 12, "[Host] Night on which the Void Sovereign first arrives by itself.", 1, 500);
            RaidBossIntervalDays = Bind(raid, "IntervalDays", 10, "[Host] Days between natural arrivals.", 1, 500);
            RaidBossHpMultiplier = Bind(raid, "HealthMultiplier", 1f, "[Host] Raid boss health multiplier.", 0.1f, 20f);
            RaidBossDamageMultiplier = Bind(raid, "DamageMultiplier", 1f, "[Host] Raid boss damage multiplier.", 0.1f, 10f);
            RaidBossEnrageThreshold = Bind(raid, "EnrageThreshold", 0.5f, "[All] Health fraction at which phase 2 starts. The host decides; clients use it for the marker on the boss bar.", 0.05f, 0.95f);
            RaidBossEnrageSpeed = Bind(raid, "EnrageAttackSpeed", 1.65f, "[All] How much faster the boss attacks in phase 2. The host decides; clients use it for the animation speed.", 1f, 4f);
            RaidBossMaxMinions = Bind(raid, "MaxMinions", 5, "[Host] Most Voidlings alive at the same time in phase 2.", 0, 20);

            const string scaling = "6 - Progression Scaling";
            ScalingEnabled = Bind(scaling, "Enabled", true, "[Host] Scale enemies and loot by elapsed days and by the gear tier (0-6) of the living players.");
            ScalingStartDay = Bind(scaling, "StartDay", 6, "[Host] Day scaling is added for every day after this one. The game's own difficulty curve stays active underneath.", 0, 200);
            HpPerDay = Bind(scaling, "HealthPerDay", 0.02f, "[Host] Extra enemy health per day.", 0f, 1f);
            DamagePerDay = Bind(scaling, "DamagePerDay", 0.01f, "[Host] Extra enemy damage per day.", 0f, 1f);
            LootPerDay = Bind(scaling, "LootPerDay", 0.02f, "[Host] Extra enemy loot per day.", 0f, 1f);
            HpPerGearTier = Bind(scaling, "HealthPerGearTier", 0.06f, "[Host] Extra enemy health per gear tier above 2.", 0f, 1f);
            DamagePerGearTier = Bind(scaling, "DamagePerGearTier", 0.03f, "[Host] Extra enemy damage per gear tier above 2.", 0f, 1f);
            LootPerGearTier = Bind(scaling, "LootPerGearTier", 0.08f, "[Host] Extra enemy loot per gear tier above 2.", 0f, 1f);
            MaxHpScale = Bind(scaling, "MaxHealthScale", 2f, "[Host] Upper limit of the health scaler.", 1f, 20f);
            MaxDamageScale = Bind(scaling, "MaxDamageScale", 1.5f, "[Host] Upper limit of the damage scaler.", 1f, 10f);
            MaxLootScale = Bind(scaling, "MaxLootScale", 2f, "[Host] Upper limit of the loot scaler.", 1f, 10f);

            const string gear = "7 - Legendary Gear";
            AbilityCooldownMultiplier = Bind(gear, "AbilityCooldownMultiplier", 1f, "Multiplier for every weapon ability cooldown below.", 0.05f, 10f);
            AbilityDamageMultiplier = Bind(gear, "AbilityDamageMultiplier", 1f, "Multiplier for every weapon ability's damage.", 0.1f, 10f);
            CleaverCooldown = Bind(gear, "AstralCleaverCooldown", 7f, "Seconds between Astral Cleaver energy waves (right click).", 0.5f, 120f);
            ScepterCooldown = Bind(gear, "VoidstormScepterCooldown", 11f, "Seconds between Voidstorm chain-lightning casts (right click).", 0.5f, 120f);
            EclipseCooldown = Bind(gear, "EclipseBladeCooldown", 6f, "Seconds between Eclipse Blade rift dashes (right click).", 0.5f, 120f);
            AegisCooldown = Bind(gear, "AstralAegisCooldown", 14f, "Astral set bonus: seconds between shield bursts.", 1f, 300f);
            AegisShield = Bind(gear, "AstralAegisShield", 60f, "Astral set bonus: damage absorbed by one shield burst.", 0f, 1000f);
            AegisNovaDamage = Bind(gear, "AstralAegisNovaDamage", 150f, "Astral set bonus: damage dealt to enemies around you by the burst.", 0f, 10000f);
            SurgeLifesteal = Bind(gear, "AstralSurgeLifesteal", 0.03f, "Astral set bonus: fraction of critical-hit damage returned as health.", 0f, 1f);
            SurgeSpeed = Bind(gear, "AstralSurgeSpeed", 0.3f, "Astral set bonus: extra movement speed after a critical hit.", 0f, 2f);
            SurgeDuration = Bind(gear, "AstralSurgeDuration", 3f, "Astral set bonus: seconds the speed surge lasts.", 0f, 60f);
            PhoenixCooldown = Bind(gear, "PhoenixEmberCooldown", 180f, "Seconds before the Phoenix Ember charm can save you again (each extra stack shortens it by 15%).", 5f, 3600f);
            WyrmfangCooldown = Bind(gear, "WyrmfangCooldown", 9f, "Seconds between Wyrmfang Tidebreaker casts (right click).", 0.5f, 120f);

            const string opups = "14 - OP-Ups";
            OpChests = Bind(opups, "IslandChests", 3, "[Host] OP-Up chests on the island at the start of a match.", 0, 12);
            OpChestDailyChance = Bind(opups, "DailyChestChance", 0.4f, "[Host] Chance every morning that another OP-Up chest appears, up to twice the starting number.", 0f, 1f);
            OpChestPriceFactor = Bind(opups, "PriceFactor", 8f, "[Host] Price of an OP-Up chest compared with a normal chest of the same day.", 5f, 10f);

            const string shields = "13 - Shields";
            BlockKey = file.Bind(shields, "BlockKey", KeyCode.LeftAlt, "Key that raises the shield whatever is in hand. Right-click also does, unless the held item uses it (weapon abilities, consumables, building).");
            ParryWindow = Bind(shields, "ParryWindow", 0.25f, "Seconds after raising the shield in which a hit is parried perfectly.", 0.05f, 1f);

            const string look = "8 - Audio and Visuals";
            ShowCooldownHud = Bind(look, "ShowCooldownHud", true, "Show the ability cooldown indicator at the bottom centre of the screen.");
            ShowFloatingText = Bind(look, "ShowFloatingText", true, "Show coloured status texts (RESIST, SLOWED, AEGIS...) in the world.");
            ShowBanners = Bind(look, "ShowBanners", true, "Show cinematic announcement banners.");
            ParticleDensity = Bind(look, "ParticleDensity", 1f, "Amount of particles used by this mod. Lower it on slow machines.", 0f, 2f);
            EffectVolume = Bind(look, "EffectVolume", 0.8f, "Volume of this mod's sound effects, on top of the game's volume.", 0f, 1f);
            ScreenShake = Bind(look, "ScreenShake", 1f, "Strength of screen shake caused by this mod (the game's own camera-shake option still applies).", 0f, 1f);

            const string saves = "10 - Saves";
            AutoSaveOnNewDay = Bind(saves, "AutoSaveOnNewDay", true, "[Host] Save automatically at the start of every day. Only for a match that already has a save slot (it was loaded, or saved once from the pause menu).");
            MaxSaveSlots = Bind(saves, "MaxSlots", 20, "[Host] Most save slots kept in the Continue screen. A new world cannot be saved while all are used.", 1, 200);
            SnapshotTimeoutSeconds = Bind(saves, "SnapshotTimeoutSeconds", 4f, "[Host] How long a save waits for the other players to send their state. A player who does not answer in time keeps their last known state.", 1f, 30f);
            RestoreGraceSeconds = Bind(saves, "RestoreGraceSeconds", 3f, "[Host] Seconds without any damage after a saved world has been restored.", 0f, 30f);
            SnapshotPushSeconds = Bind(saves, "SnapshotPushSeconds", 60f, "Seconds between the automatic player state updates every player sends to the host, so a player who leaves keeps their progress.", 15f, 600f);
            ClientAutoSaveSeconds = Bind(saves, "ClientAutoSaveSeconds", 30f, "Seconds between automatic writes of your own progress file (BepInEx/config/MuckAscendant/ClientSaves/<WorldCode>.json) while a world code is active. It is also written on every world save and when you leave or quit.", 10f, 600f);
            ClientRestoreDelaySeconds = Bind(saves, "ClientRestoreDelaySeconds", 3f, "Seconds after spawning before your progress file for the active world code is restored.", 0f, 30f);

            const string post = "11 - Post-Game";
            PostGameEnabled = Bind(post, "Enabled", true,
                "[Host] Endless Ascendant Mode. The ship's wheel offers a choice between setting sail and staying on Muck, and after Bob falls the crew can return to the island instead of ending the run. If false the ending is unchanged.");
            MaxAscension = Bind(post, "MaxAscension", 50, "[Host] Highest ascension level. Every voyage completed and every Ender Bob slain raises it by one.", 1, 999);
            AscensionHealth = Bind(post, "HealthPerAscension", 0.2f, "[Host] Extra enemy health per ascension level, on top of progression scaling.", 0f, 5f);
            AscensionDamage = Bind(post, "DamagePerAscension", 0.1f, "[Host] Extra enemy damage per ascension level, on top of progression scaling.", 0f, 5f);
            AscensionLoot = Bind(post, "LootPerAscension", 0.15f, "[Host] Extra enemy loot per ascension level, on top of progression scaling.", 0f, 5f);
            AscensionNightSpawn = Bind(post, "NightSpawnPerAscension", 0.05f, "[Host] Extra chance per ascension level that a mini-boss walks the night (added to NightSpawnChance, at most 75%).", 0f, 1f);
            ReturnSeconds = Bind(post, "ReturnSeconds", 12f, "[Host] How long the sea takes to recede when the crew returns to Muck.", 3f, 60f);
            DecisionDelaySeconds = Bind(post, "DecisionDelaySeconds", 4f, "[Host] Seconds between Bob's fall and the host's choice to return or sail home.", 0f, 30f);

            const string ender = "12 - Ender Bob";
            EnderBobNaturalSpawn = Bind(ender, "NaturalSpawn", true, "[Host] In Endless Ascendant Mode Ender Bob also arrives on its own at nightfall. If false it only comes when an Abyssal Horn is blown.");
            EnderBobFirstDelayDays = Bind(ender, "FirstDelayDays", 2, "[Host] Days after entering Endless Ascendant Mode before Ender Bob first arrives by itself.", 0, 100);
            EnderBobIntervalDays = Bind(ender, "IntervalDays", 5, "[Host] Days between natural arrivals.", 1, 100);
            EnderBobHpMultiplier = Bind(ender, "HealthMultiplier", 2.5f, "[Host] Ender Bob health relative to the Bob fought at sea, before ascension and progression scaling.", 0.1f, 50f);
            EnderBobDamageMultiplier = Bind(ender, "DamageMultiplier", 1.3f, "[Host] Ender Bob damage multiplier (attacks and abilities).", 0.1f, 10f);
            EnderBobScale = Bind(ender, "Scale", 1.15f, "[Host] Size of Ender Bob relative to Bob.", 0.5f, 2f);
            EnderBobEnrageSpeed = Bind(ender, "EnrageAttackSpeed", 1.5f, "[Host] How much faster Ender Bob attacks in its last phase.", 1f, 4f);
            EnderBobMaxMinions = Bind(ender, "MaxMinions", 6, "[Host] Most Enderlings alive at the same time in the last phase.", 0, 20);

            const string debug = "9 - Developer Tools";
            DebugToolsEnabled = Bind(debug, "Enabled", false,
                "Enable the testing panel and the chat command /ascendant_debug (spawn bosses, grant gear, change the day). Spawning needs host rights.");
            DebugKey = file.Bind(debug, "ToggleKey", KeyCode.F8, "Key that opens the panel: the world code and progress saving for every player, plus the test tools for the host when Enabled is true.");
        }

        /// <summary>Re-reads the file, so edits made while the game runs can be applied from the debug panel.</summary>
        public static void Reload() { file.Reload(); }

        private static ConfigEntry<bool> Bind(string section, string key, bool value, string text)
        {
            return file.Bind(section, key, value, text);
        }

        private static ConfigEntry<float> Bind(string section, string key, float value, string text, float min, float max)
        {
            return file.Bind(section, key, value, new ConfigDescription(text, new AcceptableValueRange<float>(min, max)));
        }

        private static ConfigEntry<int> Bind(string section, string key, int value, string text, int min, int max)
        {
            return file.Bind(section, key, value, new ConfigDescription(text, new AcceptableValueRange<int>(min, max)));
        }
    }
}
