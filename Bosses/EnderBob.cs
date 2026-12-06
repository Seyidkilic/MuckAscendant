using System.Collections;
using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using MuckAscendant.Systems.PostGame;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>Values are sent over the network: append only.</summary>
    public enum EnderBobState
    {
        None = 0,
        Summoning = 1,      // the call echoes over the ship, Ender Bob is not there yet
        Intro = 2,          // has appeared, cannot be hurt yet
        Combat = 3,         // phase 1
        Shift = 4,          // between phases: cannot be hurt, the deck erupts
        Abyss = 5,          // phase 2, from two thirds of its health
        Enraged = 6,        // phase 3, from one third of its health
        Fallen = 7
    }

    /// <summary>
    /// Ender Bob, the post-game superboss: an ascended Bob that hunts Muck in Endless Ascendant Mode. It is the game's own
    /// Bob (flying, landing on the ship, breathing fire) made into an archetype, so its look, health, boss bar and drops
    /// travel like every other boss of this mod; <see cref="EnderBobBrain"/> adds three phases of attacks on the host.
    /// It comes at nightfall every few days, or when an Abyssal Horn is blown, and always to the ship.
    /// </summary>
    public sealed class EnderBob : MonoBehaviour
    {
        private const float SummonSeconds = 6f;
        public static readonly Color Abyss = new Color(0.10f, 0.78f, 0.72f);
        public static readonly Color AbyssLight = new Color(0.62f, 1f, 0.92f);
        public static readonly Color Fury = new Color(0.95f, 0.22f, 0.55f);

        private static EnderBob instance;
        private static int mobId = -1;
        private static Vector3 ritualPosition;
        private static float stateStarted, nextRitualFx;

        // host schedule
        private static int nextDay = -1;
        private static int lastDay;
        private static bool duskPending;

        public static EnderBobState State { get; private set; }

        public static EliteMob Current
        {
            get { return State >= EnderBobState.Intro && State <= EnderBobState.Enraged ? EliteMob.Find(mobId) : null; }
        }

        public static bool Active { get { return State == EnderBobState.Summoning || Current != null; } }

        public static bool Immune { get { return State == EnderBobState.Intro || State == EnderBobState.Shift; } }

        /// <summary>Health fraction at which the next phase begins (for the boss bar), or a negative value.</summary>
        public static float NextThreshold
        {
            get
            {
                if (State == EnderBobState.Enraged) return -1f;
                if (State == EnderBobState.Abyss) return EnderBobBrain.PhaseThreeAt;
                return EnderBobBrain.PhaseTwoAt;
            }
        }

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            ModNet.OnClient(NetOp.EnderBobState, (sender, packet) =>
            {
                int id = NetRead.Int(packet, -1, int.MaxValue, "mob");
                var state = NetRead.Enum<EnderBobState>(packet, "state");
                Vector3 position = NetRead.Position(packet, "position");
                Enter(id, state, position);
            });
            ModNet.OnHost(NetOp.RequestEnderBob, (sender, packet) =>
            {
                Vector3 position = NetRead.Position(packet, "position");
                PlayerManager player;
                if (GameManager.players != null && GameManager.players.TryGetValue(sender, out player) && player != null
                    && (player.transform.position - position).sqrMagnitude > 60f * 60f) position = player.transform.position;
                string reason;
                if (CanSummon(out reason))
                {
                    Summon();
                    return;
                }
                // Nothing happened: the horn is handed back.
                EliteLoot.Drop(EnderContent.AbyssalHorn, 1, position);
                Banners.To(sender, "No Answer", reason, Abyss, 4f);
            });
        }

        private void Awake() { instance = this; }

        private static void ResetState()
        {
            State = EnderBobState.None;
            mobId = -1;
            nextDay = -1;
            lastDay = 0;
            duskPending = false;
            if (instance != null) instance.StopAllCoroutines();
        }

        // ---------------------------------------------------------------- host

        /// <summary>Host: Endless Ascendant Mode has begun; the first natural arrival is a few days later.</summary>
        public static void ScheduleFirst(int day)
        {
            if (nextDay < 0) nextDay = day + Mathf.Max(1, ModConfig.EnderBobFirstDelayDays.Value);
            lastDay = Mathf.Max(lastDay, day);
        }

        /// <summary>Host: why Ender Bob cannot come right now, as a player-facing sentence.</summary>
        public static bool CanSummon(out string reason)
        {
            reason = null;
            Boat boat = Boat.Instance;
            if (!LocalClient.serverOwner || instance == null || !Session.InGame) reason = "Not in a match";
            else if (!EndlessMode.Active) reason = "Ender Bob only answers in Endless Ascendant Mode";
            else if (Active) reason = "Ender Bob is already here";
            else if (EndlessMode.Phase != VoyagePhase.Ashore || boat == null || boat.status == Boat.BoatStatus.LeftIsland) reason = "The ship is at sea";
            else if (Dragon.Instance != null) reason = "Another wyrm is in the sky";
            else if (SaveSession.Restoring) reason = "The world is still being restored";
            else if (Archetypes.Get(ArchetypeKind.EnderBob).Mob == null || boat.dragonSpawnPos == null) reason = "Ender Bob cannot reach this island";
            return reason == null;
        }

        /// <summary>Host only. Starts the call over the ship. Returns false when Ender Bob cannot come.</summary>
        public static bool Summon()
        {
            string reason;
            if (!CanSummon(out reason))
            {
                Log.Info("Ender Bob cannot come: " + reason + ".");
                return false;
            }
            Boat boat = Boat.Instance;
            Vector3 spot = boat.wheel != null ? boat.wheel.transform.position : boat.transform.position;
            duskPending = false;
            SetState(EnderBobState.Summoning, -1, spot);
            Banners.Everyone("The Abyss Stirs", "Something vast circles the ship", Abyss, SummonSeconds);
            ServerSend.SendChatMessage(-1, "", "<color=#1fb8a8>A horn echoes across the sea. <color=white>Ender Bob is coming for the ship!");
            instance.StartCoroutine(instance.SpawnAfterCall());
            return true;
        }

        private IEnumerator SpawnAfterCall()
        {
            yield return new WaitForSeconds(SummonSeconds);
            int id = -1;
            Log.Guard("Spawning Ender Bob", () => id = Spawn());
            SetState(id >= 0 ? EnderBobState.Intro : EnderBobState.None, id, ritualPosition);
        }

        private static int Spawn()
        {
            ArchetypeDef def = Archetypes.Get(ArchetypeKind.EnderBob);
            Boat boat = Boat.Instance;
            if (def == null || def.Mob == null || boat == null || boat.dragonSpawnPos == null || MobManager.Instance == null || MobSpawner.Instance == null) return -1;
            int players = Mathf.Max(1, GameRefs.LivingPlayers());
            float health = ModConfig.EnderBobHpMultiplier.Value * (0.85f + 0.15f * players);
            float damage = ModConfig.EnderBobDamageMultiplier.Value * EndlessMode.DamageFactor;
            int id = MobManager.Instance.GetNextId();
            int code = EliteSpawner.Encode(ArchetypeKind.EnderBob, ModConfig.EnderBobScale.Value, damage);
            MobSpawner.Instance.ServerSpawnNewMob(id, def.Mob.id, boat.dragonSpawnPos.position, 1f, health, Mob.BossType.None, code);
            Log.Info("Ender Bob (mob " + id + ") arrives at ascension " + EndlessMode.Ascension + ", health x" + health + ", damage x" + damage + ".");
            return id;
        }

        public static void SetState(EnderBobState state, int id, Vector3 position)
        {
            ModNet.Broadcast(NetOp.EnderBobState, p =>
            {
                p.Write(id);
                p.Write((int)state);
                p.Write(position);
            });
        }

        /// <summary>Host: Ender Bob has been killed (called once, by its archetype).</summary>
        public static void OnSlain(int id, Vector3 position)
        {
            SetState(EnderBobState.Fallen, id, position);
            EndlessMode.RecordEnderBob();
            nextDay = Session.Day + ModConfig.EnderBobIntervalDays.Value;
            EndlessMode.Ascend("Ender Bob has fallen");
        }

        private void Update()
        {
            if (State == EnderBobState.Summoning) AnimateCall();
            if (!Session.IsHost || !Session.InGame || SaveSession.Restoring || !EndlessMode.Active) return;
            // A fight that never got its monster (it failed to spawn, or vanished) ends instead of blocking the next one.
            if (State >= EnderBobState.Intro && State <= EnderBobState.Enraged && EliteMob.Find(mobId) == null && Time.time - stateStarted > 3f)
                SetState(EnderBobState.None, -1, ritualPosition);

            int day = Session.Day;
            if (day > lastDay)
            {
                lastDay = day;
                if (nextDay < 0) ScheduleFirst(day);
                if (ModConfig.EnderBobNaturalSpawn.Value && day >= nextDay && !Active)
                {
                    duskPending = true;
                    ServerSend.SendChatMessage(-1, "", "<color=#1fb8a8>The tide is wrong today. <color=white>Ender Bob will come for the ship at nightfall...");
                    Banners.Everyone("An Omen", "Ender Bob comes at nightfall", Abyss, 6f);
                }
            }
            if (!duskPending || DayCycle.time < 0.55f || DayCycle.time > 0.95f) return;
            string reason;
            if (!CanSummon(out reason)) return;         // tried again later this night (a voyage, a fight in progress)
            nextDay = day + ModConfig.EnderBobIntervalDays.Value;
            Summon();
        }

        /// <summary>
        /// Test tools (host): the omen of a natural arrival, now. Ender Bob then comes at the next nightfall through the
        /// usual schedule (at once if it is already night). Returns why it cannot, or null.
        /// </summary>
        public static string ForceOmen()
        {
            if (!LocalClient.serverOwner || instance == null || !Session.InGame) return "Not in a match";
            if (!EndlessMode.Active) return "Ender Bob only answers in Endless Ascendant Mode";
            if (Active) return "Ender Bob is already here";
            if (duskPending) return "The omen has already been seen today";
            duskPending = true;
            lastDay = Mathf.Max(lastDay, Session.Day);
            Log.Info("Test tools: Ender Bob omen on day " + Session.Day + ".");
            ServerSend.SendChatMessage(-1, "", "<color=#1fb8a8>The tide is wrong today. <color=white>Ender Bob will come for the ship at nightfall...");
            Banners.Everyone("An Omen", "Ender Bob comes at nightfall", Abyss, 6f);
            return null;
        }

        /// <summary>Test tools: true while an omen waits for nightfall.</summary>
        public static bool OmenPending { get { return duskPending; } }

        // ---------------------------------------------------------------- save (host, inside extensions.postGame)

        public static JsonObject CaptureSave()
        {
            // A fight in progress is saved as "comes at nightfall": it starts again at the next dusk.
            return new JsonObject().Set("nextDay", nextDay).Set("lastDay", lastDay).Set("duskPending", duskPending || Active);
        }

        public static void RestoreSave(JsonObject data)
        {
            nextDay = data.Int("nextDay", -1);
            lastDay = Mathf.Max(0, data.Int("lastDay", 0));
            duskPending = data.Bool("duskPending", false);
        }

        // ---------------------------------------------------------------- every client

        private static void Enter(int id, EnderBobState state, Vector3 position)
        {
            State = state;
            stateStarted = Time.time;
            if (id >= 0) mobId = id;
            EliteMob boss = EliteMob.Find(mobId);
            switch (state)
            {
                case EnderBobState.Summoning:
                    mobId = -1;
                    ritualPosition = position;
                    nextRitualFx = 0f;
                    Vfx.Telegraph(position, Abyss, 14f, SummonSeconds);
                    Sfx.PlayFlat(Sfx.Titan, 0.8f, 0.6f);
                    Sfx.Play(Sfx.Wind, position, 1f, 0.5f, 250f);
                    break;
                case EnderBobState.Intro:
                    Banners.Local("Ender Bob", "Wyrm of the Last Tide", AbyssLight, 5f);
                    Vfx.Explosion(position, Abyss, 16f);
                    Vfx.Shake(position, 200f, 0.8f);
                    Sfx.PlayFlat(Sfx.Roar, 1f, 0.6f);
                    break;
                case EnderBobState.Shift:
                    Sfx.PlayFlat(Sfx.Roar, 0.9f, 0.75f);
                    Sfx.PlayFlat(Sfx.LaserCharge, 0.8f, 0.4f);
                    Vfx.Shake(position, 200f, 0.6f);
                    break;
                case EnderBobState.Abyss:
                    Banners.Local("The Abyss Opens", "Ender Bob drags the deep sea with it", Abyss, 4f);
                    Vfx.Explosion(position, Abyss, 14f);
                    break;
                case EnderBobState.Enraged:
                    Banners.Local("Enraged", "The last tide breaks", Fury, 4f);
                    Sfx.PlayFlat(Sfx.Roar, 1f, 0.5f);
                    Vfx.Explosion(position, Fury, 18f);
                    Vfx.Shake(position, 200f, 1f);
                    if (boss != null) boss.Enrage(ModConfig.EnderBobEnrageSpeed.Value, Fury);
                    break;
                case EnderBobState.Fallen:
                    Banners.Local("Ender Bob Slain", "The deep falls silent", AbyssLight, 6f);
                    Sfx.PlayFlat(Sfx.Reward, 1f, 0.7f);
                    Vfx.Explosion(position, Abyss, 20f);
                    Vfx.Beam(position, position + Vector3.up * 220f, AbyssLight, 10f, 2.5f);
                    Vfx.Shake(position, 200f, 1f);
                    break;
            }
        }

        private static void AnimateCall()
        {
            if (Time.time < nextRitualFx) return;
            float progress = Mathf.Clamp01((Time.time - stateStarted) / SummonSeconds);
            nextRitualFx = Time.time + Mathf.Lerp(0.45f, 0.12f, progress);
            Vector3 spot = ritualPosition + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(4f, 14f);
            Vfx.Beam(spot, spot + Vector3.up * 60f, AbyssLight, 0.8f, 0.5f);
            Vfx.Burst(spot, Abyss, 12, 8f, 0.6f, 0.7f);
            Vfx.Ring(ritualPosition + Vector3.up * 0.5f, Abyss, 2f, 16f, 1.2f, 0.4f);
            Sfx.Play(Sfx.Water, spot, 0.5f, 0.6f, 120f);
        }
    }

    /// <summary>
    /// Host-side phases of Ender Bob, on top of Bob's own flight, landings and fire. Every attack is aimed at the ground
    /// around a player (wherever the boss happens to fly), so it can be dodged on any client.
    /// </summary>
    public sealed class EnderBobBrain : ArchetypeBrain
    {
        public const float PhaseTwoAt = 0.66f, PhaseThreeAt = 0.33f;
        private const float IntroSeconds = 3f, ShiftSeconds = 3.5f, MinionInterval = 22f, MaxShotRange = 150f;

        private readonly List<int> minions = new List<int>();
        private EnderBobState state = EnderBobState.Intro, afterShift;
        private float stateEnds, nextCast, nextMinions;
        private bool casting;

        protected override float Cooldown { get { return 4.2f; } }
        protected override float AbilityPace { get { return 1f; } }

        private void Start()
        {
            stateEnds = Time.time + IntroSeconds;
            nextCast = stateEnds + 1.5f;
        }

        protected override void Update()
        {
            if (Elite == null || Elite.Hitable == null || Elite.Hitable.hp <= 0) return;
            switch (state)
            {
                case EnderBobState.Intro:
                    if (Time.time >= stateEnds) Change(EnderBobState.Combat);
                    return;
                case EnderBobState.Combat:
                    if (HealthFraction <= PhaseTwoAt) BeginShift(EnderBobState.Abyss);
                    break;
                case EnderBobState.Abyss:
                    if (HealthFraction <= PhaseThreeAt) BeginShift(EnderBobState.Enraged);
                    break;
                case EnderBobState.Shift:
                    if (Time.time >= stateEnds) EndShift();
                    return;
                case EnderBobState.Enraged:
                    if (Time.time >= nextMinions) SummonEnderlings();
                    break;
            }
            if (casting || Time.time < nextCast) return;
            PlayerManager target = GameRefs.RandomLivingPlayer();
            if (target == null)
            {
                nextCast = Time.time + 1f;
                return;
            }
            StartCoroutine(Cast(target));
        }

        private IEnumerator Cast(PlayerManager target)
        {
            casting = true;
            int ability = Choose(Vector3.Distance(transform.position, target.transform.position));
            IEnumerator steps = Perform(ability, target);
            // Stepped by hand: an error or a player who leaves mid-attack must not silence the boss for good.
            while (target != null && state != EnderBobState.Shift)
            {
                bool more = false;
                Log.Guard("Ender Bob ability " + ability, () => more = steps.MoveNext());
                if (!more) break;
                yield return steps.Current;
            }
            nextCast = Time.time + Cooldown * Random.Range(0.8f, 1.2f) / Haste;
            casting = false;
        }

        private void Change(EnderBobState next)
        {
            state = next;
            EnderBob.SetState(next, Mob.GetId(), transform.position);
        }

        private void BeginShift(EnderBobState next)
        {
            StopAllCoroutines();
            casting = false;
            afterShift = next;
            stateEnds = Time.time + ShiftSeconds;
            Change(EnderBobState.Shift);
            // Everyone is warned, then the ground around each of them erupts.
            foreach (PlayerManager player in Living())
                Hazards.Blast(HazardKind.VoidStrike, player.transform.position, 9f, ShiftSeconds - 0.3f, Damage(26f));
        }

        private void EndShift()
        {
            Change(afterShift);
            nextCast = Time.time + 1.5f;
            if (afterShift != EnderBobState.Enraged) return;
            Haste = ModConfig.EnderBobEnrageSpeed.Value;
            nextMinions = Time.time + 3f;
            foreach (PlayerManager player in Living())
                Hazards.Wave(HazardKind.VoidWave, player.transform.position + Random.insideUnitSphere * 6f, 30f, 0.8f, 15f, Damage(16f));
        }

        private void SummonEnderlings()
        {
            nextMinions = Time.time + MinionInterval;
            minions.RemoveAll(id => EliteMob.Find(id) == null);
            int count = Mathf.Min(2 + GameRefs.LivingPlayers(), ModConfig.EnderBobMaxMinions.Value - minions.Count);
            for (int i = 0; i < count; i++)
            {
                PlayerManager near = GameRefs.RandomLivingPlayer();
                Vector3 spot;
                if (near == null || !GameRefs.TryFindSpawnPoint(near.transform.position, 8f, 18f, out spot)) continue;
                int id = EliteSpawner.Spawn(Archetypes.Get(ArchetypeKind.Voidling), spot, Mob.BossType.None);
                if (id >= 0) minions.Add(id);
            }
        }

        private static List<PlayerManager> Living()
        {
            var list = new List<PlayerManager>();
            if (GameManager.players == null) return list;
            foreach (PlayerManager player in GameManager.players.Values)
                if (player != null && !player.dead && !player.disconnected) list.Add(player);
            return list;
        }

        protected override int Choose(float distance)
        {
            // 0 starfall, 1 abyssal barrage, 2 meteor line | phase 2: 3 tidal rings, 4 abyss pools | phase 3: 5 cataclysm
            int count = state == EnderBobState.Enraged ? 6 : state == EnderBobState.Abyss ? 5 : 3;
            int ability = Pick(count);
            return ability == 1 && distance > MaxShotRange ? 0 : ability;
        }

        protected override IEnumerator Perform(int ability, PlayerManager target)
        {
            bool enraged = state == EnderBobState.Enraged;
            switch (ability)
            {
                case 0:                                         // starfall
                    for (int i = 0; i < (enraged ? 12 : 8); i++)
                    {
                        PlayerManager victim = i % 4 == 3 ? GameRefs.RandomLivingPlayer() : target;
                        if (victim != null) Hazards.Blast(HazardKind.VoidStrike, Near(victim, i % 4 == 0 ? 0f : 7f), 4.5f, 1.4f, Damage(18f));
                        yield return Pause(0.3f);
                    }
                    break;

                case 1:                                         // abyssal barrage from the sky
                    for (int i = 0; i < (enraged ? 4 : 3); i++)
                    {
                        Vector3 origin = Chest;
                        Vector3 aim = (target.transform.position + Vector3.up * 0.5f - origin).normalized;
                        for (int s = -3; s <= 3; s++)
                            Hazards.Shot(HazardKind.VoidShot, origin, Quaternion.Euler(0f, s * 5f, 0f) * aim * 44f, 2.8f, Damage(12f));
                        yield return Pause(0.8f);
                    }
                    break;

                case 2:                                         // a line of meteors that walks through the target
                    {
                        Vector3 direction = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
                        Vector3 start = target.transform.position - direction * 12f;
                        for (int i = 0; i < 7; i++)
                        {
                            Vector3 spot = start + direction * (i * 4f);
                            Hazards.Blast(HazardKind.Meteor, spot, 4f, 1.3f, Damage(16f));
                            if (i % 2 == 0) StartCoroutine(LeaveFire(spot));
                            yield return Pause(0.22f);
                        }
                    }
                    break;

                case 3:                                         // tidal rings under every player
                    for (int i = 0; i < 2; i++)
                    {
                        foreach (PlayerManager player in Living())
                            Hazards.Wave(HazardKind.VoidWave, Near(player, 5f), 26f, i == 0 ? 1.1f : 0.6f, 14f, Damage(15f));
                        yield return Pause(1.6f);
                    }
                    break;

                case 4:                                         // the abyss seeps up
                    foreach (PlayerManager player in Living())
                    {
                        Hazards.Pool(HazardKind.VoidZone, player.transform.position, 5f, 7f, Damage(5f));
                        Hazards.Pool(HazardKind.VoidZone, Near(player, 10f), 4f, 7f, Damage(5f));
                    }
                    yield return Pause(0.8f);
                    break;

                default:                                        // cataclysm: the ground under everyone breaks, then the sky falls
                    foreach (PlayerManager player in Living())
                        Hazards.Blast(HazardKind.VoidStrike, player.transform.position, 9f, 2.2f, Damage(28f));
                    yield return Pause(2.4f);
                    for (int i = 0; i < 10; i++)
                    {
                        PlayerManager victim = GameRefs.RandomLivingPlayer();
                        if (victim != null) Hazards.Blast(HazardKind.Meteor, Near(victim, 9f), 4f, 1.2f, Damage(16f));
                        yield return Pause(0.2f);
                    }
                    break;
            }
        }

        private IEnumerator LeaveFire(Vector3 spot)
        {
            yield return new WaitForSeconds(1.4f);
            Hazards.Pool(HazardKind.FirePool, spot, 3.2f, 4.5f, Damage(4f));
        }
    }
}
