using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HarmonyLib;
using MuckAscendant.Bosses;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems.PostGame;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using MuckAscendant.WorldGen;
using UnityEngine;

namespace MuckAscendant.Systems
{
    /// <summary>
    /// The F8 panel. Every player sees the world code there, can enter it by hand and can save their progress. The test
    /// tools below it (also /ascendant_debug) are off unless enabled in MuckAscendant.cfg, and usable by the host only, so
    /// they can never be used to cheat in somebody else's lobby.
    /// </summary>
    public sealed class DebugTools : MonoBehaviour
    {
        private const string Command = "ascendant_debug";
        private const float PanelWidth = 560f;

        private static readonly AccessTools.FieldRef<Boat, Component[]> boatRepairs = GameRefs.Field<Boat, Component[]>("repairs");

        private static DebugTools instance;
        private static bool dayWasChanged;

        private readonly StringBuilder text = new StringBuilder(768);
        private bool open, invulnerable;
        private string info = "";
        private float nextInfo;
        private GUIStyle box, header, label, button, codeStyle, field;
        private string codeInput = "", codeMessage = "", syncMessage = "";
        private int tab;
        private static readonly string[] tabNames = { "World", "Multiplayer Sync Test" };

        private void Awake()
        {
            instance = this;
            Session.Starting += ResetState;
            Session.Ended += ResetState;
        }

        private void ResetState()
        {
            open = invulnerable = dayWasChanged = false;
        }

        private static bool Allowed { get { return ModConfig.DebugToolsEnabled.Value && Session.IsHost && Session.InGame; } }

        /// <summary>The panel itself (world code) is open to every player in a match.</summary>
        private static bool CanOpen { get { return Session.InGame; } }

        private void Update()
        {
            if (invulnerable && Allowed) StatusEffects.Protect(0.5f);
            // A choice or charm window takes over the screen and Escape: the panel steps aside instead of overlapping.
            if (open && OtherWindowOpen)
            {
                Toggle();
                return;
            }
            if (Input.GetKeyDown(ModConfig.DebugKey.Value) || (open && Input.GetKeyDown(KeyCode.Escape))) Toggle();
            if (!open) return;
            ModalLock.FreeCursor();
            if (Time.unscaledTime < nextInfo) return;
            nextInfo = Time.unscaledTime + 0.5f;
            info = tab == 1 ? DescribeSync() : Allowed ? Describe() : "";
        }

        private static bool OtherWindowOpen
        {
            get
            {
                return ChoiceWindow.Instance != null && ChoiceWindow.Instance.IsOpen
                    || PerkChoiceUI.Instance != null && PerkChoiceUI.Instance.IsOpen;
            }
        }

        public static void Toggle()
        {
            if (instance == null) return;
            if (instance.open)
            {
                instance.open = false;
                ModalLock.Release(instance);
                return;
            }
            if (!CanOpen || ModalLock.IsOpen) return;
            instance.open = true;
            instance.nextInfo = 0f;
            if (instance.codeInput.Length == 0 && WorldCode.Active != null) instance.codeInput = WorldCode.Active;
            instance.codeMessage = "";
            ModalLock.Acquire(instance, false);
        }

        // ---------------------------------------------------------------- actions

        /// <summary>Spawns an archetype in front of the player. The raid boss goes through its normal ritual.</summary>
        public static bool SpawnBoss(ArchetypeKind kind)
        {
            if (!Allowed) return false;
            if (kind == ArchetypeKind.VoidSovereign) return RaidBoss.Summon(PlayerMovement.Instance.transform.position);
            if (kind == ArchetypeKind.EnderBob) return SummonEnderBob();
            if (kind == ArchetypeKind.SkyWarden) return WardenFight.Summon();
            ArchetypeDef def = Archetypes.Get(kind);
            Vector3 spot;
            if (def == null || !GameRefs.TryFindSpawnPoint(PlayerMovement.Instance.transform.position, 12f, 24f, out spot)) return false;
            if (EliteSpawner.Spawn(def, spot, def.IsMiniBoss ? Mob.BossType.BossShrine : Mob.BossType.None) < 0) return false;
            if (def.IsMiniBoss) Banners.Everyone(def.Name, def.Warning, def.Tint);
            return true;
        }

        /// <summary>Enters Endless Ascendant Mode if needed, then calls Ender Bob to the ship.</summary>
        private static bool SummonEnderBob()
        {
            if (!EndlessMode.Active) EndlessMode.Ascend("Test panel");
            string reason;
            if (EnderBob.CanSummon(out reason)) return EnderBob.Summon();
            Say("Ender Bob cannot come: " + reason + ".");
            return false;
        }

        private static void GiveEnderItems()
        {
            Give(EnderContent.EnderScale, 20);
            Give(EnderContent.AbyssalHorn, 2);
            Give(EnderContent.Wyrmfang, 1);
        }

        // ---------------------------------------------------------------- post-game actions (each returns a chat line)

        /// <summary>
        /// Marks and finds the ship, then repairs every part through the game's own repair (the host's half of an
        /// interaction, sent to every player) without taking materials. The host's ship check then raises the wheel.
        /// </summary>
        private static string ReadyShip()
        {
            Boat boat = Boat.Instance;
            if (boat == null) return "There is no ship on this island.";
            if (boat.status == Boat.BoatStatus.LeftIsland) return "The ship is already at sea.";
            if (boat.status == Boat.BoatStatus.Hidden)
            {
                boat.MarkShip();
                ClientSend.SendShipStatus(Boat.BoatPackets.MarkShip, -1);
            }
            if (boat.status == Boat.BoatStatus.Marked)
            {
                boat.FindShip();
                ClientSend.SendShipStatus(Boat.BoatPackets.FindShip, -1);
            }
            int repaired = 0;
            Component[] parts = boatRepairs != null ? boatRepairs(boat) : null;
            if (parts != null)
                foreach (Component part in parts)
                {
                    var repair = part as RepairInteract;
                    if (repair == null) continue;           // already repaired (the game destroys the component)
                    int id = repair.GetId();
                    repair.ServerExecute(-1);
                    repair.AllExecute();
                    ServerSend.Interact(id, -1);            // -1: nobody pays the materials
                    repaired++;
                }
            if (repaired > 0) Log.Info("Test tools: " + repaired + " ship part(s) repaired.");
            if (Voyage.WheelReady) return "The ship is ready to sail.";
            return repaired > 0 ? repaired + " ship part(s) repaired. The wheel rises in a moment." : "The ship is found; the wheel rises in a moment.";
        }

        private static string ToShip()
        {
            Boat boat = Boat.Instance;
            PlayerMovement movement = PlayerMovement.Instance;
            if (boat == null || movement == null) return "There is no ship on this island.";
            Vector3 deck = boat.wheel != null ? boat.wheel.transform.position + Vector3.up * 2.5f : boat.transform.position + Vector3.up * 6f;
            Rigidbody body = movement.GetRb();
            if (body != null)
            {
                body.velocity = Vector3.zero;
                body.position = deck;
            }
            movement.transform.position = deck;
            return "On deck.";
        }

        private static string SetSail()
        {
            string reason = Voyage.ForceSail();
            return reason != null ? "Cannot sail: " + reason + "." : "The ship sets sail.";
        }

        /// <summary>Kills the Void Sovereign, Ender Bob or Bob outright, unless the boss is between phases.</summary>
        private static string KillBoss()
        {
            EliteMob elite = RaidBoss.Current;
            if (elite == null) elite = EnderBob.Current;
            if (elite == null) elite = WardenFight.Current;
            if (elite != null && elite.Hitable != null && elite.Hitable.hp > 0)
            {
                if (EliteMob.IsImmune(elite)) return elite.Def.Name + " is immune right now. Try again in a moment.";
                Strike(elite.Hitable, elite.Hitable.hp);
                return elite.Def.Name + " slain.";
            }
            Dragon dragon = Dragon.Instance;
            Mob mob = dragon != null ? dragon.transform.root.GetComponent<Mob>() : null;
            HitableMob bob = mob != null ? mob.hitable as HitableMob : null;
            if (bob == null || bob.hp <= 0) return "No Void Sovereign, Ender Bob, Sky Warden or Bob is alive.";
            Strike(bob, bob.hp);
            return "Bob slain.";
        }

        private static string Omen()
        {
            if (!EndlessMode.Active) EndlessMode.Ascend("Test panel");
            string reason = EnderBob.ForceOmen();
            return reason != null ? "No omen: " + reason + "." : "Ender Bob comes at the next nightfall.";
        }

        private static string SaveNow()
        {
            string reason = SaveSession.RequestSave(false);
            return reason != null ? "Cannot save: " + reason + "." : "Saving the match...";
        }

        /// <summary>Writes the local progress file; the host also saves the world when it can.</summary>
        private static string SaveProgress()
        {
            string local = ClientSaves.SaveNow();
            if (!Session.IsHost) return local;
            string blocked = SaveSession.RequestSave(false);
            return local + (blocked == null ? " Saving the world..." : " World not saved: " + blocked + ".");
        }

        private void DrawWorldCode()
        {
            GUILayout.Label("World Code", header);
            GUILayout.Label(WorldCode.Active ?? "------", codeStyle);
            GUILayout.Label(WorldCode.Active == null
                ? "Waiting for the host's World Code line. You can also enter the code below."
                : ClientSaves.Status ?? "", label);
            GUILayout.BeginHorizontal();
            codeInput = WorldCode.Clean(GUILayout.TextField(codeInput ?? "", WorldCode.Length, field, GUILayout.Width(150f), GUILayout.Height(34f)));
            Button("Apply Code", () => codeMessage = WorldCode.ApplyManual(codeInput));
            Button("Save Now", () => codeMessage = SaveProgress());
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(codeMessage)) GUILayout.Label(codeMessage, label);
        }

        private static string ShipStatus()
        {
            Boat boat = Boat.Instance;
            if (boat == null) return "Ship: none";
            int total = 0, repaired = 0;
            Component[] parts = boatRepairs != null ? boatRepairs(boat) : null;
            if (parts != null)
                foreach (Component part in parts)
                {
                    if (ReferenceEquals(part, null)) continue;
                    total++;
                    if (part == null) repaired++;
                }
            return "Ship: " + boat.status + "   parts " + repaired + " / " + total + "   wheel " + (Voyage.WheelReady ? "ready" : "not ready")
                + "   aboard " + Voyage.PlayersAboard + " / " + Voyage.PlayersInLobby + (EnderBob.OmenPending ? "   omen pending" : "");
        }

        private static void DamageRaidBoss()
        {
            EliteMob boss = RaidBoss.Current ?? EnderBob.Current ?? WardenFight.Current;
            if (boss == null || EliteMob.IsImmune(boss)) return;
            Strike(boss.Hitable, Mathf.CeilToInt(boss.Hitable.maxHp * 0.25f));
        }

        private static void KillEnemies()
        {
            var targets = new List<HitableMob>();
            GameRefs.CollectMobs(PlayerMovement.Instance.transform.position, 150f, targets);
            foreach (HitableMob mob in targets) Strike(mob, mob.hp);
        }

        private static void Strike(HitableMob mob, int damage)
        {
            if (mob == null || mob.hp <= 0) return;
            // Sent directly: resistances and crit effects should not distort a test command.
            ClientSend.PlayerDamageMob(mob.GetId(), damage, 1f, (int)HitEffect.Normal, GameRefs.BodyCenter(mob), (int)PlayerStatus.WeaponHitType.Melee);
        }

        public static void Give(InventoryItem item, int amount)
        {
            if (item == null || !Allowed) return;
            // Dropped at the feet, so a full inventory loses nothing.
            EliteLoot.Drop(item, amount, PlayerMovement.Instance.transform.position);
        }

        private static string SpawnOpChest()
        {
            Transform player = PlayerMovement.Instance.transform;
            Vector3 forward = PlayerMovement.Instance.orientation.forward, spot = player.position + forward * 7f;
            RaycastHit floor;
            // Straight down from the player's height, so it also works on a tower floor.
            if (!Physics.Raycast(spot + Vector3.up * 3f, Vector3.down, out floor, 30f, GameRefs.SolidMask, QueryTriggerInteraction.Ignore)) return "No ground in front of you.";
            int id = OpChests.Place(floor.point, Quaternion.LookRotation(-forward).eulerAngles.y, ModConfig.OpChestPriceFactor.Value);
            return id >= 0 ? "OP-Up chest " + id + " placed." : "Too many OP-Up chests.";
        }

        private static string AddOpUp()
        {
            OpUpDef def = OpUps.Random();
            return def != null && def.Powerup != null && PerkChoiceUI.DropPowerup(def.Powerup.id, PlayerMovement.Instance.transform.position + Vector3.up)
                ? def.Name + " dropped at your feet." : "OP-Ups are not available.";
        }

        private static string ToSkyrealm()
        {
            if (Skyrealm.LocalPlayerInside) return SkyPortal.Teleport(false) ? "Back on the island." : "The portal on the island is not placed yet.";
            return SkyPortal.Teleport(true) ? "Welcome to the Skyrealm." : "The Skyrealm is not ready yet.";
        }

        private static string SpawnWarden()
        {
            if (WardenFight.Active) return "The Sky Warden is already awake.";
            return WardenFight.Summon() ? "The Sky Warden wakes at the altar." : "The Skyrealm is not ready yet.";
        }

        private static void GiveShields()
        {
            foreach (ShieldDef shield in SkyContent.Shields) Give(shield.Item, 1);
        }

        private static void GiveSkyMaterials()
        {
            Give(SkyContent.SkyShard, 30);
            Give(SkyContent.CelestialKey, 3);
            Give(SkyContent.WardenCore, 1);
        }

        private static void GiveArmor(ArmorPieceDef[] pieces)
        {
            foreach (ArmorPieceDef piece in pieces) Give(piece.Item, 1);
        }

        public static void GiveWeapons()
        {
            Give(AstralContent.Cleaver, 1);
            Give(AstralContent.Scepter, 1);
            Give(AstralContent.EclipseBlade, 1);
            Give(AstralContent.OmniTool, 1);
        }

        private static void GiveMaterials()
        {
            foreach (InventoryItem item in new[] { AstralContent.AstralCrystal, AstralContent.AstralBar, AstralContent.VoidiumShard, AstralContent.VoidiumBar, AstralContent.AstralAlloy, PhasiumSet.Bar })
                Give(item, 40);
            foreach (BossGemDef gem in BossGems.All) Give(gem.Item, 3);
            Give(AstralContent.ShadowEssence, 3);
            Give(AstralContent.VoidSigil, 1);
            Give(AstralContent.VoidHeart, 2);
            Give(ItemRegistry.Find("Dark Oak Wood"), 60);
            Give(ItemRegistry.Find("Coal"), 60);
        }

        private static void GiveCharms()
        {
            foreach (Powerup charm in CharmRegistry.Choices()) PerkChoiceUI.DropPowerup(charm.id, PlayerMovement.Instance.transform.position + Vector3.up);
        }

        /// <summary>Jumps to the morning of a day. The game then runs its own "new day" logic.</summary>
        public static void SetDay(int day)
        {
            if (!Allowed) return;
            var loop = FindObjectOfType<GameLoop>();
            if (loop == null) return;
            day = Mathf.Max(0, day);
            dayWasChanged = true;
            loop.currentDay = day - 1;
            SetClock(day, 0.02f);
        }

        private static void SetClock(int day, float time)
        {
            DayCycle.time = time;
            AccessTools.PropertySetter(typeof(DayCycle), "totalTime").Invoke(null, new object[] { day + time });
        }

        private static void Heal()
        {
            PlayerStatus status = PlayerStatus.Instance;
            status.hp = status.maxHp;
            status.shield = status.maxShield;
            status.hunger = status.maxHunger;
            Cooldowns.ResetAll();
        }

        private string Describe()
        {
            ProgressionScaler.Recalculate();
            text.Length = 0;
            text.Append("Day ").Append(Session.Day).Append("   time ").Append(F(DayCycle.time)).Append(DayCycle.time > 0.5f ? " (night)" : " (day)")
                .Append("   difficulty ").Append(GameManager.gameSettings.difficulty).Append('\n');
            text.Append("Gear tier ").Append(F(ProgressionScaler.GearTier)).Append(" / ").Append(F(ProgressionScaler.MaxTier))
                .Append("   mod scaling: health x").Append(F(ProgressionScaler.Health)).Append("  damage x").Append(F(ProgressionScaler.Damage))
                .Append("  loot x").Append(F(ProgressionScaler.Loot)).Append('\n');
            text.Append("Total enemy health x").Append(F(GameManager.instance.MobHpMultiplier() * ProgressionScaler.Health))
                .Append("  damage x").Append(F(GameManager.instance.MobDamageMultiplier())).Append('\n');
            text.Append("Raid boss: ").Append(RaidBoss.State).Append("   hazards ").Append(Hazards.ActiveCount)
                .Append("   crystals ").Append(AstralOre.CountNodes()).Append('\n');
            text.Append("Post-game: ").Append(EndlessMode.Active ? "Endless, ascension " + EndlessMode.Ascension : "not started")
                .Append("   voyage ").Append(EndlessMode.Phase).Append("   Ender Bob ").Append(EnderBob.State).Append('\n');
            text.Append(ShipStatus()).Append('\n');
            foreach (EliteMob elite in EliteMob.Living)
                if (elite != null && elite.Hitable != null)
                    text.Append("  ").Append(elite.Def.Name).Append("  ").Append(elite.Hitable.hp).Append(" / ").Append(elite.Hitable.maxHp).Append('\n');
            text.Append("Patches ").Append(PatchRunner.Applied).Append(" applied, ").Append(PatchRunner.Failed.Count).Append(" failed");
            return text.ToString();
        }

        // ---------------------------------------------------------------- multiplayer sync test

        private string DescribeSync()
        {
            text.Length = 0;
            text.Append("Role: ").Append(Session.IsHost ? "host" : "player").Append("   mod protocol ").Append(ModNet.Protocol)
                .Append("   players ").Append(GameManager.players != null ? GameManager.players.Count : 0).Append('\n');
            float latency = EntitySync.Latency;
            text.Append("Latency (mod message round trip): ").Append(latency < 0f ? "no answer from the host yet" : F(latency) + " ms")
                .Append("   game ping ").Append(NetStatus.GetPing()).Append(" ms\n\n");

            text.Append("Mobs: ").Append(EntitySync.LocalMobs).Append(" here / ").Append(EntitySync.HostMobs).Append(" on the host\n");
            text.Append("Drops: ").Append(EntitySync.LocalItems).Append(" here / ").Append(EntitySync.HostItems).Append(" on the host\n");
            int elites = 0;
            foreach (EliteMob elite in EliteMob.Living) if (elite != null) elites++;
            text.Append("Custom entities: ").Append(elites).Append(" bosses and mobs, ").Append(AstralOre.CountNodes()).Append(" crystals, ")
                .Append(OpChests.Count).Append(" OP-Up chests, portal ").Append(!SkyPortal.Exists ? "missing" : SkyPortal.Unlocked ? "open" : "sealed").Append('\n');
            text.Append("World check: ").Append(EntitySync.LastDigest <= 0f ? "waiting for the first check" : EntitySync.Matches ? "ids match the host" : "ids differ, repair pending")
                .Append("   repairs ").Append(EntitySync.Repairs).Append(" (+").Append(EntitySync.Added).Append(" / -").Append(EntitySync.Removed).Append(")\n\n");

            text.Append("Mod messages: ").Append(ModNet.Received).Append(" handled, ").Append(ModNet.Rejected).Append(" rejected, ").Append(ModNet.Failed).Append(" failed\n");
            text.Append("Game packets: ").Append(PacketGuard.Isolated).Append(" isolated errors, ").Append(PacketGuard.UnknownMobs).Append(" for unknown mobs, ")
                .Append(PacketGuard.Duplicates).Append(" duplicate ids\n\n");

            text.Append("World code: ").Append(WorldCode.Active ?? "------").Append("   restored: ").Append(ClientSaves.Restored ? "yes" : "no").Append('\n');
            text.Append(ClientSaves.Status ?? "");
            return text.ToString();
        }

        private void DrawSync()
        {
            GUILayout.Label("Multiplayer Sync Test", header);
            GUILayout.Label(info, label);
            GUILayout.BeginHorizontal();
            Button("Repair now", () => syncMessage = EntitySync.RequestRepair());
            Button("Save progress", () => syncMessage = SaveProgress());
            GUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(syncMessage)) GUILayout.Label(syncMessage, label);
            GUILayout.Label("Close: " + ModConfig.DebugKey.Value + " or Esc.", label);
        }

        private static string F(float value) { return value.ToString("0.##", CultureInfo.InvariantCulture); }

        // ---------------------------------------------------------------- panel

        private void OnGUI()
        {
            if (!open) return;
            if (!CanOpen)
            {
                Toggle();
                return;
            }
            EnsureStyles();
            float scale = Screen.height / 1080f;
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            bool tools = Allowed;
            GUILayout.BeginArea(new Rect(30f, 60f, PanelWidth, tab == 1 ? 640f : tools ? 1010f : 380f), box);
            GUILayout.Label("Muck Ascendant " + AscendantPlugin.Version + (tools ? " - test panel" : ""), header);
            int chosen = GUILayout.Toolbar(tab, tabNames, button, GUILayout.Height(30f));
            if (chosen != tab)
            {
                tab = chosen;
                nextInfo = 0f;
                info = "";
            }
            if (tab == 1)
            {
                DrawSync();
                GUILayout.EndArea();
                GUI.matrix = previous;
                return;
            }
            DrawWorldCode();
            if (!tools)
            {
                GUILayout.Label("Close: " + ModConfig.DebugKey.Value + " or Esc.", label);
                GUILayout.EndArea();
                GUI.matrix = previous;
                return;
            }
            GUILayout.Label(info, label);

            GUILayout.Label("Bosses", header);
            GUILayout.BeginHorizontal();
            foreach (ArchetypeDef def in Archetypes.All)
                if (def.IsMiniBoss) Button(def.Name, () => SpawnBoss(def.Kind));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            Button("Void Sovereign", () => SpawnBoss(ArchetypeKind.VoidSovereign));
            Button("Voidling", () => SpawnBoss(ArchetypeKind.Voidling));
            Button("Boss -25%", DamageRaidBoss);
            Button("Kill enemies", KillEnemies);
            GUILayout.EndHorizontal();

            GUILayout.Label("Post-game", header);
            GUILayout.BeginHorizontal();
            Button("Ready ship", () => Say(ReadyShip()));
            Button("To ship", () => Say(ToShip()));
            Button("Set sail", () => Say(SetSail()));
            Button("Kill boss", () => Say(KillBoss()));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            Button("Ascend", () => EndlessMode.Ascend("Test panel"));
            Button("Ender Bob", () => SummonEnderBob());
            Button("Omen", () => Say(Omen()));
            Button("Ender items", GiveEnderItems);
            Button("Save now", () => Say(SaveNow()));
            GUILayout.EndHorizontal();

            GUILayout.Label("Skyrealm and OP-Ups", header);
            GUILayout.BeginHorizontal();
            Button("Spawn OP Chest", () => Say(SpawnOpChest()));
            Button("Give All Shields", GiveShields);
            Button("Add Random OP-Up", () => Say(AddOpUp()));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            Button(Skyrealm.LocalPlayerInside ? "Leave Skyrealm" : "Teleport to Skyrealm", () => Say(ToSkyrealm()));
            Button("Spawn Sky Boss", () => Say(SpawnWarden()));
            Button("Sky materials", GiveSkyMaterials);
            GUILayout.EndHorizontal();

            GUILayout.Label("Gear (dropped at your feet)", header);
            GUILayout.BeginHorizontal();
            Button("Phasium set", () => GiveArmor(PhasiumSet.Pieces));
            Button("Astral set", () => GiveArmor(AstralContent.Armor));
            Button("Legendaries", GiveWeapons);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            Button("Materials", GiveMaterials);
            Button("Charms", GiveCharms);
            Button("Heal + cooldowns", Heal);
            Button(invulnerable ? "God mode: ON" : "God mode: off", () => invulnerable = !invulnerable);
            GUILayout.EndHorizontal();

            GUILayout.Label("World", header);
            GUILayout.BeginHorizontal();
            Button("Day -1", () => SetDay(Session.Day - 1));
            Button("Day +1", () => SetDay(Session.Day + 1));
            Button("Day 7", () => SetDay(7));
            Button("Day 10", () => SetDay(10));
            Button("Day 12", () => SetDay(12));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            Button("Morning", () => SetClock(Session.Day, 0.05f));
            Button("Night", () => SetClock(Session.Day, 0.56f));
            Button("Starfall", AstralShower.Shower);
            Button("Reload config", ModConfig.Reload);
            Button("Save round-trip", () =>
            {
                string result = SaveSession.RoundTrip();
                Log.Info(result);
                Say(result);
            });
            GUILayout.EndHorizontal();
            GUILayout.Label("Close: " + ModConfig.DebugKey.Value + " or Esc.  Time changes are only seen by the host.", label);
            GUILayout.EndArea();
            GUI.matrix = previous;
        }

        private void Button(string caption, Action action)
        {
            if (!GUILayout.Button(caption, button, GUILayout.Height(34f))) return;
            Log.Guard("Debug: " + caption, action);
            nextInfo = 0f;
        }

        private void EnsureStyles()
        {
            if (box != null) return;
            var background = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            background.SetPixel(0, 0, new Color(0.06f, 0.05f, 0.10f, 0.93f));
            background.Apply();
            box = new GUIStyle { normal = { background = background }, padding = new RectOffset(16, 16, 12, 12) };
            header = new GUIStyle(GUI.skin.label) { fontSize = 19, fontStyle = FontStyle.Bold, normal = { textColor = new Color(0.55f, 0.92f, 1f) }, margin = new RectOffset(0, 0, 10, 4) };
            label = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true, normal = { textColor = new Color(0.92f, 0.92f, 0.96f) } };
            button = new GUIStyle(GUI.skin.button) { fontSize = 15 };
            codeStyle = new GUIStyle(GUI.skin.label) { fontSize = 40, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.85f, 0.4f) } };
            field = new GUIStyle(GUI.skin.textField) { fontSize = 22, alignment = TextAnchor.MiddleCenter };
        }

        // ---------------------------------------------------------------- chat command

        private static void Run(string[] words)
        {
            if (!ModConfig.DebugToolsEnabled.Value)
            {
                Say("Test tools are off. Set Enabled = true under [9 - Developer Tools] in BepInEx/config/MuckAscendant.cfg");
                return;
            }
            if (!Allowed)
            {
                Say("Only the host can use the test tools, and only during a match.");
                return;
            }
            string verb = words.Length > 1 ? words[1].ToLowerInvariant() : "";
            string argument = words.Length > 2 ? words[2].ToLowerInvariant() : "";
            int day;
            if (verb.Length == 0) Toggle();
            else if (verb == "boss")
            {
                foreach (ArchetypeDef def in Archetypes.All)
                {
                    if (argument.Length == 0 || def.Name.ToLowerInvariant().IndexOf(argument, StringComparison.Ordinal) < 0) continue;
                    Say(SpawnBoss(def.Kind) ? def.Name + " spawned." : def.Name + " could not be spawned here.");
                    return;
                }
                Say("Bosses: inferno, frost, shadow, colossus, sovereign, voidling, ender, seraph, sentinel, stalker");
            }
            else if (verb == "gear")
            {
                GiveArmor(AstralContent.Armor);
                GiveWeapons();
                Say("Astral set and legendaries dropped.");
            }
            else if (verb == "day" && int.TryParse(argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out day)) SetDay(day);
            else if (verb == "ascend")
            {
                EndlessMode.Ascend("Test command");
                Say("Ascension " + EndlessMode.Ascension + ".");
            }
            else if (verb == "ship")
            {
                if (argument == "deck") Say(ToShip());
                else if (argument == "status") Say(ShipStatus());
                else Say(ReadyShip());
            }
            else if (verb == "sky") Say(ToSkyrealm());
            else if (verb == "warden") Say(SpawnWarden());
            else if (verb == "opchest") Say(SpawnOpChest());
            else if (verb == "opup") Say(AddOpUp());
            else if (verb == "shields") GiveShields();
            else if (verb == "sail") Say(SetSail());
            else if (verb == "kill") Say(KillBoss());
            else if (verb == "omen") Say(Omen());
            else if (verb == "save") Say(SaveNow());
            else if (verb == "info")
            {
                // One message per line, because the chat cuts long messages off.
                foreach (string line in instance.Describe().Split('\n')) Say(line);
            }
            else
            {
                Say("/" + Command + " [boss <name> | gear | day <n> | ascend | info]");
                Say("/" + Command + " [ship [deck | status] | sail | kill | omen | save]");
                Say("/" + Command + " [sky | warden | opchest | opup | shields]");
            }
        }

        private static void Say(string message)
        {
            if (ChatBox.Instance != null) ChatBox.Instance.AppendMessage(-1, "<color=#7fefff>" + message + "<color=white>", "");
        }

        [HarmonyPatch(typeof(ChatBox), "ChatCommand")]
        private static class ChatCommandPatch
        {
            private static bool Prefix(ChatBox __instance, string message)
            {
                if (string.IsNullOrEmpty(message) || __instance == null) return true;
                string[] words = message.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 0 || !string.Equals(words[0], "/" + Command, StringComparison.OrdinalIgnoreCase)) return true;
                if (clearMessage != null) Log.Guard("Clear chat", () => clearMessage(__instance));
                Log.Guard("Debug command", () => Run(words));
                return false;
            }
        }

        private static readonly Action<ChatBox> clearMessage = CreateClearMessage();

        // A static field initializer that throws would break the whole class, so a missing method only disables this.
        private static Action<ChatBox> CreateClearMessage()
        {
            try
            {
                var method = AccessTools.Method(typeof(ChatBox), "ClearMessage");
                return method != null ? AccessTools.MethodDelegate<Action<ChatBox>>(method) : null;
            }
            catch (Exception e)
            {
                Log.Warn("ChatBox.ClearMessage not available: " + e.Message);
                return null;
            }
        }

        // A day reached with the panel must not end up in the player's "longest survived" statistic.
        [HarmonyPatch(typeof(AchievementManager), "NewDay")]
        private static class DayStatisticPatch
        {
            private static bool Prefix() { return !dayWasChanged; }
        }
    }
}
