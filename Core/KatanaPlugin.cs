using BepInEx;
using HarmonyLib;
using MuckIlkMod.Bosses;
using MuckIlkMod.Items;
using MuckIlkMod.Systems;
using MuckIlkMod.UI;
using MuckIlkMod.WorldGen;
using UnityEngine;

namespace MuckIlkMod.Core
{
    /// <summary>Entry point. GUID and display name are unchanged since version 1, so existing setups keep working.</summary>
    [BepInPlugin(Guid, "Kyzanaa Ozel Esyalar", Version)]
    public class KatanaPlugin : BaseUnityPlugin
    {
        public const string Guid = "com.kyzanaa.muckkatana";
        public const string Version = "3.5.0";

        private void Awake()
        {
            Log.Bind(Logger);
            Log.Guard("Configuration", ModConfig.Init);
            Log.Guard("Model bundle", BundleLoader.Load);
            Log.Guard("Networking", ModNet.Init);
            Session.Init();

            // Registration order defines item ids. Never insert in the middle, only append.
            ItemRegistry.AddModule("Legendary tools", LegendaryTools.Register);
            ItemRegistry.AddModule("Boss gems", BossGems.Register);
            ItemRegistry.AddModule("Legendary tool recipes", LegendaryTools.RegisterRecipes);
            ItemRegistry.AddModule("Phasium", PhasiumSet.Register);
            ItemRegistry.AddModule("Astral tier", AstralContent.Register);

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

            CreateSystems();
            PatchRunner.Apply(new Harmony(Guid));
            Logger.LogInfo("Muck Ascendant " + Version + " ready. Settings: BepInEx/config/" + ModConfig.FileName);
        }

        private static void CreateSystems()
        {
            var host = new GameObject("MuckIlkMod") { hideFlags = HideFlags.HideAndDontSave };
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
        }
    }
}
