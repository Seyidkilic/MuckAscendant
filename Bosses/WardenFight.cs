using System.Collections;
using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using MuckAscendant.UI;
using MuckAscendant.WorldGen;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>
    /// The Sky Warden encounter: called at the altar in front of the main tower for three Sky Shards. The host runs the
    /// fight (<see cref="WardenBrain"/>); the state is shared so every player sees the same phase and immunity.
    /// </summary>
    public sealed class WardenFight : MonoBehaviour
    {
        public const int Price = 3;
        private const float RitualSeconds = 4f;
        private static readonly Color gold = new Color(1f, 0.84f, 0.36f), sky = new Color(0.45f, 0.85f, 1f), fury = new Color(1f, 0.42f, 0.22f);

        private static WardenFight instance;
        private static int mobId = -1;
        private static float stateStarted, nextFx;

        public static RaidState State { get; private set; }

        /// <summary>The living Warden, or null.</summary>
        public static EliteMob Current
        {
            get { return State >= RaidState.Intro && State <= RaidState.Enraged ? EliteMob.Find(mobId) : null; }
        }

        public static bool Active { get { return State == RaidState.Arriving || Current != null; } }
        public static bool Immune { get { return State == RaidState.Intro || State == RaidState.Transition; } }

        private void Awake() { instance = this; }

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            ModNet.OnHost(NetOp.SkySummon, (sender, packet) =>
            {
                NetRead.Int(packet, 0, 1, "reserved");
                PlayerManager player;
                bool near = GameManager.players != null && GameManager.players.TryGetValue(sender, out player) && player != null
                    && (player.transform.position - Skyrealm.Altar).sqrMagnitude < 40f * 40f;
                // Two players at the altar in the same moment: the second one gets the shards back.
                if (!near || !Summon()) EliteLoot.Drop(SkyContent.SkyShard, Price, near ? Skyrealm.Altar + Vector3.back * 10f : PositionOf(sender));
            });
        }

        private static Vector3 PositionOf(int id)
        {
            PlayerManager player;
            return GameManager.players != null && GameManager.players.TryGetValue(id, out player) && player != null ? player.transform.position : Skyrealm.Arrival;
        }

        private static void ResetState()
        {
            State = RaidState.None;
            mobId = -1;
            if (instance != null) instance.StopAllCoroutines();
        }

        /// <summary>Host: starts the ritual. Returns false if the Warden is already there or the islands are not ready.</summary>
        public static bool Summon()
        {
            if (!LocalClient.serverOwner || Active || instance == null || !Skyrealm.Navigable) return false;
            SkyPortal.SendWarden(-1, RaidState.Arriving, Skyrealm.Altar);
            Banners.Everyone("The altar answers", "The Sky Warden wakes above the towers", gold, RitualSeconds + 0.5f);
            instance.StartCoroutine(instance.SpawnAfterRitual());
            return true;
        }

        private IEnumerator SpawnAfterRitual()
        {
            yield return new WaitForSeconds(RitualSeconds);
            Vector3 spot = Skyrealm.Altar + new Vector3(24f, 0f, 0f);
            int id = EliteSpawner.Spawn(Archetypes.Get(ArchetypeKind.SkyWarden), spot);
            SkyPortal.SendWarden(id, id >= 0 ? RaidState.Intro : RaidState.None, spot);
        }

        private void Update()
        {
            if (State != RaidState.Arriving || Time.time < nextFx || !Session.InGame) return;
            nextFx = Time.time + 0.12f;
            float progress = Mathf.Clamp01((Time.time - stateStarted) / RitualSeconds);
            Vector3 rim = Skyrealm.Altar + Quaternion.Euler(0f, Time.time * 200f, 0f) * Vector3.forward * Mathf.Lerp(16f, 3f, progress) + Vector3.up * 2f;
            Vfx.Beam(rim, rim + Vector3.up * 40f, gold, 0.8f, 0.3f);
            Vfx.Burst(rim, sky, 6, 6f, 0.5f, 0.6f);
        }

        /// <summary>Every machine: the fight has entered a new state.</summary>
        public static void Enter(int id, RaidState state, Vector3 position)
        {
            State = state;
            stateStarted = Time.time;
            if (id >= 0) mobId = id;
            // Players on the main island learn about it from the banner; the thunder is for those who are there.
            bool here = Skyrealm.LocalPlayerInside;
            switch (state)
            {
                case RaidState.Arriving:
                    mobId = -1;
                    if (here) Sfx.PlayFlat(Sfx.Titan, 0.8f, 1.1f);
                    break;
                case RaidState.Intro:
                    if (!here) break;
                    Banners.Local("Sky Warden", "Keeper of the high towers", gold, 4.5f);
                    Vfx.Explosion(position, gold, 14f);
                    Vfx.Beam(position, position + Vector3.up * 150f, gold, 7f, 1.2f);
                    Vfx.Shake(position, 120f, 0.8f);
                    Sfx.PlayFlat(Sfx.Roar, 0.9f, 1f);
                    if (MusicController.Instance != null) MusicController.Instance.PlaySong(MusicController.SongType.Boss, false);
                    break;
                case RaidState.Transition:
                    Vfx.Explosion(position, sky, 9f);
                    Sfx.Play(Sfx.LaserCharge, position, 1f, 0.7f, 150f);
                    break;
                case RaidState.Enraged:
                    EliteMob boss = EliteMob.Find(mobId);
                    if (boss != null) boss.Enrage(ModConfig.RaidBossEnrageSpeed.Value, fury);
                    if (!here) break;
                    Banners.Local("The storm breaks", "The Warden calls the heights down on you", fury, 4f);
                    Sfx.PlayFlat(Sfx.Roar, 1f, 0.8f);
                    Vfx.Explosion(position, fury, 16f);
                    Vfx.Shake(position, 120f, 1f);
                    break;
                case RaidState.Fallen:
                    SkyPortal.CountWarden();
                    Banners.Local("Sky Warden slain", "The heights are yours", gold, 6f);
                    Sfx.PlayFlat(Sfx.Reward, 1f, 0.9f);
                    Vfx.Explosion(position, gold, 18f);
                    Vfx.Beam(position, position + Vector3.up * 200f, gold, 9f, 2.5f);
                    break;
            }
        }

        /// <summary>Host: the Warden's treasure. A core and a key for every player, so nobody has to fight over them.</summary>
        public static void OnSlain(Vector3 position)
        {
            SkyPortal.SendWarden(mobId, RaidState.Fallen, position);
            // It can die above the edge of the island.
            Vector3 ground, normal;
            if (!GameRefs.GroundAt(position, out ground, out normal)) ground = Skyrealm.Altar + new Vector3(14f, 0f, 0f);
            position = ground + Vector3.up;
            int players = Mathf.Clamp(GameRefs.LivingPlayers(), 1, 8);
            for (int i = 0; i < players; i++)
            {
                EliteLoot.Drop(SkyContent.WardenCore, 1, position);
                EliteLoot.Drop(SkyContent.CelestialKey, 1, position);
            }
            EliteLoot.Drop(SkyContent.SkyShard, Random.Range(15, 26), position);
            EliteLoot.Drop(AstralContent.AstralCrystal, Random.Range(6, 13), position);
            OpChests.DropRandom(position + Vector3.up * 1.5f);
            if (Random.value < 0.35f) OpChests.DropRandom(position + new Vector3(2f, 1.5f, 0f));
            ServerSend.SendChatMessage(-1, "", "<color=#ffd76a>The Sky Warden has fallen! <color=orange>Its core and keys lie on the ground.");
        }
    }

    /// <summary>The altar in front of the main tower.</summary>
    public sealed class WardenAltar : MonoBehaviour, Interactable
    {
        private float lastUse = -10f;

        private void Start()
        {
            // Inside the solid pillar in the middle.
            Placement.AddInteraction(transform, new Vector3(0f, 3.4f, 0f), new Vector3(1.8f, 2f, 1.8f), this);
        }

        public void Interact()
        {
            if (WardenFight.Active || Time.time - lastUse < 2f || InventoryUI.Instance == null) return;
            lastUse = Time.time;
            int owned = 0;
            foreach (InventoryCell cell in InventoryUI.Instance.cells)
                if (cell != null && cell.currentItem != null && SkyContent.SkyShard != null && cell.currentItem.id == SkyContent.SkyShard.id) owned += cell.currentItem.amount;
            if (owned < WardenFight.Price)
            {
                FloatingText.Show(Combat.InFrontOfPlayer(), "NEEDS " + WardenFight.Price + " SKY SHARDS", new Color(0.6f, 0.9f, 1f), 1.1f);
                return;
            }
            for (int i = 0; i < WardenFight.Price; i++) WeaponAbilities.TakeOne(SkyContent.SkyShard);
            ModNet.Request(NetOp.SkySummon, p => p.Write(0));
        }

        public string GetName()
        {
            return WardenFight.Active ? "The Warden is awake" : "Wake the Sky Warden\n<size=75%>" + WardenFight.Price + " Sky Shards";
        }

        public void LocalExecute() { }
        public void AllExecute() { }
        public void ServerExecute(int fromClient) { }
        public void RemoveObject() { }
        public bool IsStarted() { return false; }
    }

    /// <summary>
    /// Host-side fight of the Sky Warden. Phase one: feather fans, gale rings to jump over and light falling in crosses.
    /// At half health it is untouchable for a moment, then adds a spiral, storm fields with Seraphs and dives.
    /// </summary>
    public sealed class WardenBrain : ArchetypeBrain
    {
        private const float IntroSeconds = 2.6f, TransitionSeconds = 3.5f, ArenaRadius = 85f, SeraphLimit = 4;

        private RaidState state = RaidState.Intro;
        private float stateEnds, farSince;
        private readonly List<int> seraphs = new List<int>();

        protected override float Cooldown { get { return 4.4f; } }
        protected override float AbilityPace { get { return 1f; } }

        private void Start()
        {
            stateEnds = Time.time + IntroSeconds;
            Interrupt(IntroSeconds + 1f);
        }

        private void Change(RaidState next)
        {
            state = next;
            SkyPortal.SendWarden(Mob.GetId(), next, transform.position);
        }

        protected override void Update()
        {
            if (Elite.Hitable == null || Elite.Hitable.hp <= 0) return;
            if (state == RaidState.Intro)
            {
                if (Time.time >= stateEnds) Change(RaidState.Combat);
                return;
            }
            if (state == RaidState.Transition)
            {
                if (Time.time < stateEnds) return;
                Change(RaidState.Enraged);
                Haste = ModConfig.RaidBossEnrageSpeed.Value;
                Elite.SetSpeed(1f);
                Hazards.Wave(HazardKind.SkyWave, transform.position, 36f, 0.4f, 17f, Damage(13f));
                return;
            }
            if (state == RaidState.Combat && HealthFraction <= 0.5f)
            {
                Interrupt(TransitionSeconds + 1.5f);
                stateEnds = Time.time + TransitionSeconds;
                Elite.SetSpeed(0.02f);
                Change(RaidState.Transition);
                Hazards.Blast(HazardKind.SkyStrike, transform.position, 13f, TransitionSeconds - 0.1f, Damage(22f));
                return;
            }
            Leash();
            base.Update();
        }

        // Bridges and towers are no escape, and the Warden cannot be lured off its island.
        private void Leash()
        {
            float distance;
            PlayerManager target = GameRefs.ClosestLivingPlayer(transform.position, out distance);
            Vector3 home = transform.position - Skyrealm.Center;
            home.y = 0f;
            if (home.magnitude > ArenaRadius)
            {
                Blink(Skyrealm.Altar, 12f, 24f);
                return;
            }
            bool fighting = target != null && Skyrealm.Contains(target.transform.position);
            if (!fighting || distance < 42f)
            {
                farSince = 0f;
                return;
            }
            if (farSince <= 0f) farSince = Time.time;
            if (Time.time - farSince < 7f) return;
            farSince = 0f;
            Vector3 prey = target.transform.position - Skyrealm.Center;
            prey.y = 0f;
            if (prey.magnitude < ArenaRadius) Blink(target.transform.position, 8f, 18f);
        }

        // 0 feather fans, 1 gale, 2 crosses | enraged: 3 spiral, 4 storm and Seraphs, 5 dives
        protected override int Choose(float distance) { return Pick(state == RaidState.Enraged ? 6 : 3); }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            bool enraged = state == RaidState.Enraged;
            Gesture(target, ability == 1 ? 0 : 1);
            yield return Pause(0.35f);
            switch (ability)
            {
                case 0:
                    for (int i = 0; i < (enraged ? 4 : 3); i++)
                    {
                        Fan(HazardKind.SkyBolt, target, 5 + i % 2, 30f, 27f, 2.5f, Damage(11f));
                        yield return Pause(0.6f);
                    }
                    break;

                case 1:
                    for (int i = 0; i < (enraged ? 4 : 2); i++)
                    {
                        Hazards.Wave(HazardKind.SkyWave, transform.position, 34f, i == 0 ? 1.1f : 0.45f, 15f, Damage(13f));
                        yield return Pause(i == 0 ? 1.7f : 1f);
                    }
                    break;

                case 2:
                    // A cross of light through the target, then the same cross turned by 45 degrees: step into the gaps.
                    for (int round = 0; round < (enraged ? 3 : 2); round++)
                    {
                        Vector3 middle = target.transform.position;
                        Hazards.Blast(HazardKind.SkyStrike, middle, 3.6f, 1.3f, Damage(15f));
                        for (int arm = 0; arm < 4; arm++)
                            for (int step = 1; step <= 3; step++)
                                Hazards.Blast(HazardKind.SkyStrike, middle + Quaternion.Euler(0f, arm * 90f + round * 45f, 0f) * Vector3.forward * (step * 6.2f), 3.2f, 1.3f + step * 0.12f, Damage(13f));
                        yield return Pause(1.5f);
                    }
                    break;

                case 3:
                    for (int i = 0; i < 40; i++)
                    {
                        // Two arms that turn against each other leave gaps that wander.
                        for (int arm = -1; arm <= 1; arm += 2)
                        {
                            Vector3 direction = Quaternion.Euler(0f, i * 17f * arm, 0f) * Vector3.forward;
                            Hazards.Shot(HazardKind.SkyBolt, transform.position + Vector3.up * 1.4f + direction * 3.5f, direction * 18f, 2.2f, Damage(9f));
                        }
                        yield return Pause(0.12f);
                    }
                    break;

                case 4:
                    foreach (PlayerManager player in new List<PlayerManager>(GameManager.players.Values))
                        if (player != null && !player.dead && Skyrealm.Contains(player.transform.position))
                            Hazards.Pool(HazardKind.SkyStorm, player.transform.position, 5f, 7f, Damage(5f));
                    seraphs.RemoveAll(id => EliteMob.Find(id) == null);
                    for (int i = seraphs.Count; i < SeraphLimit && i < 2 + GameRefs.LivingPlayers(); i++)
                    {
                        Vector3 spot;
                        if (!GameRefs.TryFindSpawnPoint(transform.position, 5f, 16f, out spot)) continue;
                        int id = EliteSpawner.Spawn(Archetypes.Get(ArchetypeKind.SkySeraph), spot, Mob.BossType.None);
                        if (id >= 0) seraphs.Add(id);
                    }
                    yield return Pause(1f);
                    break;

                default:
                    for (int i = 0; i < 3; i++)
                    {
                        Vector3 prey = target.transform.position - Skyrealm.Center;
                        prey.y = 0f;
                        if (prey.magnitude > ArenaRadius || !Blink(target.transform.position, 2f, 5f)) break;
                        Hazards.Blast(HazardKind.SkyStrike, transform.position, 7f, 0.85f, Damage(18f));
                        yield return Pause(0.9f);
                        Hazards.Wave(HazardKind.SkyWave, transform.position, 14f, 0.1f, 16f, Damage(9f));
                        yield return Pause(0.8f);
                    }
                    break;
            }
        }
    }
}
