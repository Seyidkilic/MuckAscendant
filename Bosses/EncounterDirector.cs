using MuckAscendant.Core;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>Host-side schedule: beacon shrines at the start, archetype raids and rare night-time archetypes later.</summary>
    public sealed class EncounterDirector : MonoBehaviour
    {
        private const float ShrineDelay = 4f;
        private const float RaidMinDistance = 28f, RaidMaxDistance = 45f;

        private float playTime;
        private int shrineAttempts;
        private bool shrinesDone;
        private int lastDay;
        private int lastNight;

        private void Awake()
        {
            Session.Starting += ResetState;
            SaveHooks.Register("encounters", CaptureSave, RestoreSave);
        }

        private JsonObject CaptureSave()
        {
            return new JsonObject().Set("lastDay", lastDay).Set("lastNight", lastNight).Set("shrinesDone", shrinesDone);
        }

        // The archetype shrines themselves are restored by their own section; they are never placed a second time.
        private void RestoreSave(JsonObject data)
        {
            lastDay = Mathf.Max(0, data.Int("lastDay", 0));
            lastNight = Mathf.Max(0, data.Int("lastNight", 0));
            shrinesDone = true;
        }

        private void ResetState()
        {
            playTime = 0f;
            shrineAttempts = 0;
            shrinesDone = false;
            lastDay = lastNight = 0;
        }

        private void Update()
        {
            if (!Session.IsHost || !Session.InGame || SaveSession.Restoring || GameManager.gameSettings.gameMode != GameSettings.GameMode.Survival) return;
            playTime += Time.deltaTime;
            if (!shrinesDone && playTime > ShrineDelay + shrineAttempts * 3f) PlaceShrines();

            int day = Session.Day;
            if (day > lastDay)
            {
                lastDay = day;
                OnNewDay(day);
            }
            if (day > lastNight && DayCycle.time > 0.55f && DayCycle.time < 0.95f)
            {
                lastNight = day;
                OnNight(day);
            }
        }

        private void PlaceShrines()
        {
            shrineAttempts++;
            shrinesDone = !ModConfig.ArchetypeShrines.Value || ArchetypeShrines.PlaceAll() > 0 || shrineAttempts >= 10;
        }

        private static void OnNewDay(int day)
        {
            int first = ModConfig.RaidStartDay.Value;
            if (!ModConfig.ArchetypeRaids.Value || day < first || (day - first) % ModConfig.RaidIntervalDays.Value != 0) return;
            ArchetypeDef def = Archetypes.RandomMiniBoss();
            if (!SpawnNearPlayer(def)) return;
            ServerSend.SendChatMessage(-1, "", "<color=red>RAID! " + def.ColoredName + " <color=red>is hunting you! (Day " + day + ")");
            Banners.Everyone("Raid: " + def.Name, def.Warning, def.Tint, 7f);
        }

        private static void OnNight(int day)
        {
            float chance = Mathf.Min(Mathf.Max(ModConfig.NightSpawnChance.Value, 0.75f), ModConfig.NightSpawnChance.Value + Systems.PostGame.EndlessMode.NightSpawnBonus);
            if (day < ModConfig.NightSpawnStartDay.Value || Random.value >= chance) return;
            ArchetypeDef def = Archetypes.RandomMiniBoss();
            if (!SpawnNearPlayer(def)) return;
            ServerSend.SendChatMessage(-1, "", def.ColoredName + " <color=orange>walks the night...");
            Banners.Everyone(def.Name, def.Warning, def.Tint);
        }

        public static bool SpawnNearPlayer(ArchetypeDef def)
        {
            PlayerManager target = WorldGen.Skyrealm.RandomIslander();
            if (target == null) return false;
            Vector3 position;
            // At sea or on a cliff: land next to the player instead of not coming at all.
            if (!GameRefs.TryFindSpawnPoint(target.transform.position, RaidMinDistance, RaidMaxDistance, out position)
                && !GameRefs.TryFindSpawnPoint(target.transform.position, 5f, 200f, out position)) return false;
            return EliteSpawner.Spawn(def, position) >= 0;
        }
    }
}
