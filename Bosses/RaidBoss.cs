using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>Values are sent over the network: append only.</summary>
    public enum RaidState
    {
        None = 0,
        Arriving = 1,       // ritual on the ground, boss not there yet
        Intro = 2,          // boss has appeared, cannot be hurt yet
        Combat = 3,
        Transition = 4,     // at half health: cannot be hurt, charges up
        Enraged = 5,
        Fallen = 6
    }

    /// <summary>
    /// The Void Sovereign encounter: how it is called, the state every client agrees on, and what each change of state
    /// looks and sounds like. The fighting itself is in <see cref="SovereignBrain"/>.
    /// </summary>
    public sealed class RaidBoss : MonoBehaviour
    {
        private const float RitualSeconds = 4.5f;

        private static RaidBoss instance;

        private static int mobId = -1;
        private static Vector3 ritualPosition;
        private static float stateStarted, nextRitualFx;
        private static int lastDay;
        private static bool duskPending;

        public static RaidState State { get; private set; }

        /// <summary>The living boss, or null.</summary>
        public static EliteMob Current
        {
            get { return State >= RaidState.Intro && State <= RaidState.Enraged ? EliteMob.Find(mobId) : null; }
        }

        public static bool Active { get { return State == RaidState.Arriving || Current != null; } }

        public static bool Immune { get { return State == RaidState.Intro || State == RaidState.Transition; } }

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            SaveHooks.Register("raidBoss", CaptureSave, RestoreSave);
            SaveHooks.MobsRestored += ResumeSovereign;
            ModNet.OnClient(NetOp.BossState, (sender, packet) =>
            {
                int id = NetRead.Int(packet, -1, int.MaxValue, "mob");
                var state = NetRead.Enum<RaidState>(packet, "state");
                Vector3 position = NetRead.Position(packet, "position");
                Enter(id, state, position);
            });
            ModNet.OnHost(NetOp.RequestSummon, (sender, packet) =>
            {
                Vector3 position = NetRead.Position(packet, "position");
                // The host's own view of that player wins over a position that is far off (lag, or a bad message).
                PlayerManager player;
                if (GameManager.players != null && GameManager.players.TryGetValue(sender, out player) && player != null
                    && (player.transform.position - position).sqrMagnitude > 60f * 60f) position = player.transform.position;
                if (Summon(position)) return;
                EliteLoot.Drop(AstralContent.VoidSigil, 1, position);       // nothing happened: hand the sigil back
            });
        }

        private void Awake() { instance = this; }

        private static void ResetState()
        {
            State = RaidState.None;
            mobId = -1;
            lastDay = 0;
            duskPending = false;
            savedMob = -1;
            if (instance != null) instance.StopAllCoroutines();
        }

        // ---------------------------------------------------------------- host

        /// <summary>Host only. Starts the ritual near a point. Returns false if the boss is already there.</summary>
        public static bool Summon(Vector3 near)
        {
            if (!LocalClient.serverOwner || Active || instance == null) return false;
            Vector3 spot;
            if (!GameRefs.TryFindSpawnPoint(near, 12f, 24f, out spot) && !GameRefs.TryFindSpawnPoint(near, 3f, 120f, out spot)) return false;
            SetState(RaidState.Arriving, -1, spot);
            Banners.Everyone("The Void opens", "Something ancient answers the call", AstralModels.Void, RitualSeconds + 0.5f);
            instance.StartCoroutine(instance.SpawnAfterRitual(spot));
            return true;
        }

        private IEnumerator SpawnAfterRitual(Vector3 spot)
        {
            yield return new WaitForSeconds(RitualSeconds);
            int id = EliteSpawner.Spawn(Archetypes.Get(ArchetypeKind.VoidSovereign), spot);
            SetState(id >= 0 ? RaidState.Intro : RaidState.None, id, spot);
        }

        public static void SetState(RaidState state, int id, Vector3 position)
        {
            ModNet.Broadcast(NetOp.BossState, p =>
            {
                p.Write(id);
                p.Write((int)state);
                p.Write(position);
            });
        }

        // ---------------------------------------------------------------- save and load (host)

        private static int savedMob = -1;
        private static RaidState savedState;

        private static JsonObject CaptureSave()
        {
            // A ritual in progress is saved as "comes at nightfall": it starts again at the next dusk.
            var data = new JsonObject().Set("lastDay", lastDay).Set("duskPending", duskPending || State == RaidState.Arriving);
            if (Current != null) data.Set("mob", mobId).Set("state", (int)State);
            return data;
        }

        private static void RestoreSave(JsonObject data)
        {
            lastDay = Mathf.Max(0, data.Int("lastDay", 0));
            duskPending = data.Bool("duskPending", false);
            savedMob = data.Int("mob", -1);
            savedState = (RaidState)Mathf.Clamp(data.Int("state", (int)RaidState.Combat), 0, (int)RaidState.Fallen);
        }

        private static void ResumeSovereign(Dictionary<int, int> mobIds)
        {
            int id;
            if (savedMob < 0 || instance == null || !mobIds.TryGetValue(savedMob, out id)) return;
            savedMob = -1;
            instance.StartCoroutine(instance.ResumeAfterSpawn(id, savedState));
        }

        // The restored boss sets itself up over a few frames (elite setup, brain, health), then continues its fight.
        private IEnumerator ResumeAfterSpawn(int id, RaidState state)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            EliteMob boss = EliteMob.Find(id);
            SovereignBrain brain = boss != null ? boss.GetComponent<SovereignBrain>() : null;
            if (brain != null) brain.ResumeAt(state);
        }

        private void Update()
        {
            if (State == RaidState.Arriving) AnimateRitual();
            if (!Session.IsHost || !Session.InGame || SaveSession.Restoring || GameManager.gameSettings.gameMode != GameSettings.GameMode.Survival) return;
            int day = Session.Day;
            if (day > lastDay)
            {
                lastDay = day;
                int first = ModConfig.RaidBossFirstDay.Value;
                if (ModConfig.RaidBossNaturalSpawn.Value && day >= first && (day - first) % ModConfig.RaidBossIntervalDays.Value == 0)
                {
                    duskPending = true;
                    ServerSend.SendChatMessage(-1, "", "<color=#d68bff>The sky feels wrong today. Something will come at nightfall...");
                    Banners.Everyone("An omen", "The Void Sovereign comes at nightfall", AstralModels.Void, 6f);
                }
            }
            if (!duskPending || DayCycle.time < 0.55f || DayCycle.time > 0.95f) return;
            PlayerManager target = WorldGen.Skyrealm.RandomIslander();
            if (target == null) return;
            duskPending = false;
            Summon(target.transform.position);
        }

        // ---------------------------------------------------------------- every client

        private static void Enter(int id, RaidState state, Vector3 position)
        {
            State = state;
            stateStarted = Time.time;
            if (id >= 0) mobId = id;
            EliteMob boss = EliteMob.Find(mobId);
            switch (state)
            {
                case RaidState.Arriving:
                    mobId = -1;
                    ritualPosition = position;
                    nextRitualFx = 0f;
                    Vfx.Telegraph(position, AstralModels.Void, 10f, RitualSeconds);
                    Sfx.PlayFlat(Sfx.Titan, 0.8f, 0.8f);
                    Sfx.Play(Sfx.LaserCharge, position, 1f, 0.5f, 200f);
                    break;
                case RaidState.Intro:
                    Banners.Local("Void Sovereign", "Devourer of Stars", AstralModels.VoidLight, 4.5f);
                    Vfx.Explosion(position, AstralModels.Void, 14f);
                    Vfx.Beam(position, position + Vector3.up * 150f, AstralModels.VoidLight, 7f, 1.2f);
                    Vfx.Shake(position, 120f, 0.8f);
                    Sfx.PlayFlat(Sfx.Roar, 0.9f, 0.7f);
                    if (MusicController.Instance != null) MusicController.Instance.PlaySong(MusicController.SongType.Boss, false);
                    break;
                case RaidState.Transition:
                    Sfx.PlayFlat(Sfx.LaserCharge, 0.9f, 0.45f);
                    Sfx.Play(Sfx.Shatter, position, 1f, 0.6f, 150f);
                    Vfx.Explosion(position, AstralModels.VoidLight, 9f);
                    Vfx.Shake(position, 80f, 0.6f);
                    break;
                case RaidState.Enraged:
                    Banners.Local("Enraged", "The Sovereign tears the world open", new Color(1f, 0.18f, 0.42f), 4f);
                    Sfx.PlayFlat(Sfx.Roar, 1f, 0.55f);
                    Vfx.Explosion(position, new Color(1f, 0.18f, 0.42f), 16f);
                    Vfx.Shake(position, 120f, 1f);
                    if (boss != null) boss.Enrage(ModConfig.RaidBossEnrageSpeed.Value, new Color(1f, 0.12f, 0.40f));
                    break;
                case RaidState.Fallen:
                    Banners.Local("Void Sovereign slain", "The stars are yours again", AstralModels.Astral, 6f);
                    Sfx.PlayFlat(Sfx.Reward, 1f, 0.8f);
                    Vfx.Explosion(position, AstralModels.Void, 18f);
                    Vfx.Beam(position, position + Vector3.up * 200f, AstralModels.Astral, 9f, 2.5f);
                    Vfx.Shake(position, 120f, 1f);
                    break;
            }
        }

        // Players stop hitting while a boss is immune, but a hit sent just before their game learned about the new state
        // still reaches the host. The host's state decides, so the Void Sovereign is never hurt during its intro or
        // transition, and Ender Bob never between its phases.
        [HarmonyPatch(typeof(ServerHandle), "PlayerDamageMob")]
        private static class HostImmunityPatch
        {
            private static bool Prefix(Packet packet)
            {
                if (!Immune && !EnderBob.Immune && !WardenFight.Immune || packet == null || GameRefs.PacketReadPos == null) return true;
                int start = GameRefs.PacketReadPos(packet);
                try
                {
                    if (!NetRead.Has(packet, 4)) return true;
                    return !EliteMob.IsImmune(EliteMob.Find(packet.ReadInt()));
                }
                catch (System.Exception e)
                {
                    Log.PatchFailed("ServerHandle.PlayerDamageMob (boss immunity)", e);
                    return true;
                }
                finally { GameRefs.PacketReadPos(packet) = start; }
            }
        }

        /// <summary>0..1 while the boss is charging up at half health.</summary>
        public static float TransitionProgress
        {
            get { return State == RaidState.Transition ? Mathf.Clamp01((Time.time - stateStarted) / SovereignBrain.TransitionSeconds) : 0f; }
        }

        private static void AnimateRitual()
        {
            if (Time.time < nextRitualFx) return;
            float progress = Mathf.Clamp01((Time.time - stateStarted) / RitualSeconds);
            nextRitualFx = Time.time + Mathf.Lerp(0.4f, 0.1f, progress);
            Vector3 spot = ritualPosition + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(3f, 10f);
            Vfx.Lightning(spot + Vector3.up * 45f, spot, AstralModels.VoidLight, 0.9f, 0.3f);
            Vfx.Burst(spot, AstralModels.Void, 12, 7f, 0.6f, 0.6f);
            Vfx.Flash(spot + Vector3.up * 2f, AstralModels.Void, 25f, 3f, 0.25f);
            Sfx.Play(Sfx.Electric, spot, 0.5f, 0.8f, 120f);
        }
    }

    /// <summary>
    /// Host-side state machine of the raid boss: Intro, Combat, a short untouchable Transition at half health, then
    /// Enraged with a faster rhythm, three extra attacks and Voidlings.
    /// </summary>
    public sealed class SovereignBrain : ArchetypeBrain
    {
        public const float TransitionSeconds = 3.5f;
        private const float IntroSeconds = 2.6f;
        private const float MinionInterval = 20f;
        private const float LeashDistance = 45f, LeashSeconds = 8f;

        private readonly List<int> minions = new List<int>();
        private RaidState state = RaidState.Intro;
        private float stateEnds, nextMinions, farSince;

        protected override float Cooldown { get { return 4.6f; } }
        protected override float AbilityPace { get { return 1f; } }

        private void Start()
        {
            stateEnds = Time.time + IntroSeconds;
            Interrupt(IntroSeconds + 1f);
        }

        protected override void Update()
        {
            if (Elite.Hitable == null || Elite.Hitable.hp <= 0) return;
            switch (state)
            {
                case RaidState.Intro:
                    if (Time.time >= stateEnds) Change(RaidState.Combat);
                    return;
                case RaidState.Combat:
                    if (HealthFraction <= ModConfig.RaidBossEnrageThreshold.Value) BeginTransition();
                    break;
                case RaidState.Transition:
                    if (Time.time >= stateEnds) BeginEnrage();
                    return;
                case RaidState.Enraged:
                    if (Time.time >= nextMinions) SummonMinions();
                    break;
            }
            Leash();
            base.Update();
        }

        /// <summary>Host, for a boss restored from a save: continues in combat, or enraged if it was before.</summary>
        public void ResumeAt(RaidState saved)
        {
            if (saved == RaidState.Enraged || saved == RaidState.Transition && HealthFraction <= ModConfig.RaidBossEnrageThreshold.Value)
            {
                state = RaidState.Enraged;
                Haste = ModConfig.RaidBossEnrageSpeed.Value;
                Elite.SetSpeed(1f);
                nextMinions = Time.time + MinionInterval / 2f;
                RaidBoss.SetState(RaidState.Enraged, Mob.GetId(), transform.position);
                return;
            }
            Change(RaidState.Combat);
        }

        private void Change(RaidState next)
        {
            state = next;
            RaidBoss.SetState(next, Mob.GetId(), transform.position);
        }

        private void BeginTransition()
        {
            Interrupt(TransitionSeconds + 1.5f);
            stateEnds = Time.time + TransitionSeconds;
            Elite.SetSpeed(0.02f);
            Change(RaidState.Transition);
            // Gives everyone time to run, then punishes those who stayed.
            Hazards.Blast(HazardKind.VoidStrike, transform.position, 13f, TransitionSeconds - 0.1f, Damage(24f));
        }

        private void BeginEnrage()
        {
            Change(RaidState.Enraged);
            Haste = ModConfig.RaidBossEnrageSpeed.Value;
            Elite.SetSpeed(1f);
            nextMinions = Time.time + 3f;
            Hazards.Wave(HazardKind.VoidWave, transform.position, 34f, 0.4f, 16f, Damage(14f));
        }

        private void SummonMinions()
        {
            nextMinions = Time.time + MinionInterval;
            minions.RemoveAll(id => EliteMob.Find(id) == null);
            int count = Mathf.Min(2 + GameRefs.LivingPlayers(), ModConfig.RaidBossMaxMinions.Value - minions.Count);
            for (int i = 0; i < count; i++)
            {
                Vector3 spot;
                // Wider if the boss stands in water or between rocks.
                if (!GameRefs.TryFindSpawnPoint(transform.position, 4f, 12f, out spot) && !GameRefs.TryFindSpawnPoint(transform.position, 10f, 60f, out spot)) continue;
                int id = EliteSpawner.Spawn(Archetypes.Get(ArchetypeKind.Voidling), spot, Mob.BossType.None);
                if (id >= 0) minions.Add(id);
            }
        }

        // Water, walls and cliffs are no escape.
        private void Leash()
        {
            float distance;
            PlayerManager target = GameRefs.ClosestLivingPlayer(transform.position, out distance);
            if (target == null || distance < LeashDistance)
            {
                farSince = 0f;
                return;
            }
            if (farSince <= 0f) farSince = Time.time;
            if (Time.time - farSince < LeashSeconds) return;
            farSince = 0f;
            if (!Blink(target.transform.position, 8f, 18f)) Blink(target.transform.position, 4f, 60f);
        }

        protected override int Choose(float distance)
        {
            // 0 barrage, 1 nova, 2 starfall | enraged: 3 void zones, 4 blink strike, 5 spiral
            return Pick(state == RaidState.Enraged ? 6 : 3);
        }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            bool enraged = state == RaidState.Enraged;
            switch (ability)
            {
                case 0:
                    for (int i = 0; i < (enraged ? 4 : 3); i++)
                    {
                        Fan(HazardKind.VoidShot, target, i % 2 == 0 ? 7 : 6, 36f, 25f, 2.6f, Damage(11f));
                        yield return Pause(0.7f);
                    }
                    break;

                case 1:
                    for (int i = 0; i < (enraged ? 3 : 1); i++)
                    {
                        Hazards.Wave(HazardKind.VoidWave, transform.position, 32f, i == 0 ? 1.2f : 0.5f, 15f, Damage(15f));
                        yield return Pause(i == 0 ? 1.8f : 1.1f);
                    }
                    break;

                case 2:
                    for (int i = 0; i < (enraged ? 12 : 8); i++)
                    {
                        PlayerManager victim = i % 3 == 0 ? GameRefs.RandomLivingPlayer() : target;
                        if (victim != null) Hazards.Blast(HazardKind.VoidStrike, Near(victim, i % 3 == 0 ? 0f : 8f), 4f, 1.3f, Damage(16f));
                        yield return Pause(0.28f);
                    }
                    break;

                case 3:
                    foreach (PlayerManager player in new List<PlayerManager>(GameManager.players.Values))
                    {
                        if (player == null || player.dead) continue;
                        Hazards.Pool(HazardKind.VoidZone, player.transform.position, 5f, 8f, Damage(5f));
                        Hazards.Pool(HazardKind.VoidZone, Near(player, 11f), 4f, 8f, Damage(5f));
                    }
                    yield return Pause(0.8f);
                    break;

                case 4:
                    for (int i = 0; i < 3; i++)
                    {
                        if (!Blink(target.transform.position, 2f, 5f)) break;
                        Hazards.Blast(HazardKind.VoidStrike, transform.position, 7f, 0.85f, Damage(20f));
                        yield return Pause(1.7f);
                    }
                    break;

                default:
                    for (int i = 0; i < 36; i++)
                    {
                        Vector3 direction = Quaternion.Euler(0f, i * 25f, 0f) * Vector3.forward;
                        Vector3 origin = transform.position + Vector3.up * 1.4f + direction * 3f;
                        Hazards.Shot(HazardKind.VoidShot, origin, direction * 17f, 2.4f, Damage(10f));
                        if (i % 2 == 1) yield return Pause(0.14f);
                    }
                    break;
            }
        }
    }
}
