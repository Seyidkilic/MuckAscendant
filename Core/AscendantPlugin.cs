using BepInEx;
using HarmonyLib;
using MuckAscendant.Bosses;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using MuckAscendant.Systems.PostGame;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using MuckAscendant.WorldGen;
using UnityEngine;

namespace MuckAscendant.Core
{
    /// <summary>
    /// Entry point. Since 4.0.0 the plugin uses its own GUID; a leftover 3.x DLL (old GUID) in the plugins folder would
    /// patch the game a second time, so BepInEx refuses to load both together and names the conflict in its log.
    /// </summary>
    [BepInPlugin(Guid, Name, Version)]
    [BepInIncompatibility(LegacyGuid)]
    public class AscendantPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.seyidkilic.muckascendant";
        public const string Name = "Muck Ascendant";
        public const string Version = "5.0.1";

        /// <summary>GUID used up to 3.5.0.</summary>
        public const string LegacyGuid = "com.kyzanaa.muckkatana";

        private void Awake()
        {
            Log.Bind(Logger);
            Log.Guard("Configuration", ModConfig.Init);
            Log.Guard("Model bundle", BundleLoader.Load);
            Log.Guard("Networking", ModNet.Init);
            Session.Init();
            ItemManagerRepair.Init();
            PacketGuard.Init();
            EntitySync.Init();

            // Registration order defines item ids. Never insert in the middle, only append.
            ItemRegistry.AddModule("Legendary tools", LegendaryTools.Register);
            ItemRegistry.AddModule("Boss gems", BossGems.Register);
            ItemRegistry.AddModule("Legendary tool recipes", LegendaryTools.RegisterRecipes);
            ItemRegistry.AddModule("Phasium", PhasiumSet.Register);
            ItemRegistry.AddModule("Astral tier", AstralContent.Register);
            ItemRegistry.AddModule("Post-game", EnderContent.Register);
            ItemRegistry.AddModule("Skyrealm", SkyContent.Register);

            StructureBoost.Init();
            ArmorSlotFix.Init();
            ModalLock.Init();
            ChestChoices.Init();
            Banners.Init();
            EliteMob.Init();
            ArchetypeShrines.Init();
            Hazards.Init();
            RaidBoss.Init();
            AstralOre.Init();
            Cooldowns.Init();
            StatusEffects.Init();
            SetBonuses.Init();
            Combat.Init();
            PlayerFx.Init();
            WeaponAbilities.Init();
            Shields.Init();
            OpUps.Init();
            OpChests.Init();
            Skyrealm.Init();
            SkyPortal.Init();
            SkyDirector.Init();
            WardenFight.Init();
            SaveTransfer.Init();
            WorldState.Init();
            SaveSession.Init();
            WorldCode.Init();
            ClientSaves.Init();
            EndlessMode.Init();
            Voyage.Init();
            EnderBob.Init();

            CreateSystems();
            PatchRunner.Apply(new Harmony(Guid));
            Logger.LogInfo(Name + " " + Version + " ready. Settings: BepInEx/config/" + ModConfig.FileName);
        }

        private static void CreateSystems()
        {
            var host = new GameObject("MuckAscendant") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(host);
            host.AddComponent<Vfx>();
            host.AddComponent<Sfx>();
            host.AddComponent<FloatingText>();
            host.AddComponent<HudSpawner>();
            host.AddComponent<WeaponAbilities>();
            host.AddComponent<Hazards>();
            host.AddComponent<RaidBoss>();
            host.AddComponent<ProgressionScaler>();
            host.AddComponent<DebugTools>();
            host.AddComponent<AstralShower>();
            host.AddComponent<PerkChoiceUI>();
            host.AddComponent<ChestChoices>();
            host.AddComponent<EncounterDirector>();
            host.AddComponent<ModNetDriver>();
            host.AddComponent<EntitySync>();
            host.AddComponent<SaveSession>();
            host.AddComponent<ClientSaves>();
            host.AddComponent<SaveMenu>();
            host.AddComponent<RestoreOverlay>();
            host.AddComponent<ChoiceWindow>();
            host.AddComponent<EndlessMode>();
            host.AddComponent<Voyage>();
            host.AddComponent<EnderBob>();
            host.AddComponent<Shields>();
            host.AddComponent<OpEffects>();
            host.AddComponent<OpChests>();
            host.AddComponent<Skyrealm>();
            host.AddComponent<SkyAtmosphere>();
            host.AddComponent<SkyPortal>();
            host.AddComponent<SkyDirector>();
            host.AddComponent<WardenFight>();
            host.AddComponent<ShieldVisuals>();
        }
    }
}
