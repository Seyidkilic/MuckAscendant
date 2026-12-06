using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Bosses;
using MuckAscendant.Core;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Systems.PostGame
{
    /// <summary>Choices sent with <see cref="NetOp.PostGameChoice"/>. Values are part of the protocol: append only.</summary>
    public enum VoyageChoice
    {
        SetSail = 1,        // anyone at the wheel: leave Muck, the island sinks and Bob attacks
        Ascend = 2,         // anyone at the wheel: stay on Muck in Endless Ascendant Mode
        ReturnToMuck = 3,   // host, after Bob has fallen: the sea recedes and the run continues
        SailHome = 4        // host, after Bob has fallen: the game's own victory
    }

    /// <summary>
    /// The ship's wheel and the end of the voyage.
    /// <para>The wheel opens a choice instead of leaving at once: set sail (the game's own ending, with every player
    /// aboard) or stay on Muck in Endless Ascendant Mode. The leave itself is the game's, except that the wheel is put
    /// away instead of destroyed, so the ship can sail again later.</para>
    /// <para>When Bob falls the host chooses: sail home (the game's victory screen) or return to Muck. Returning lowers
    /// the sea back to its old level, sets the ship down where it lay, revives the fallen and starts the island's own
    /// monster spawns again, one ascension higher.</para>
    /// </summary>
    public sealed class Voyage : MonoBehaviour
    {
        private static readonly Color sea = new Color(0.36f, 0.95f, 0.85f), gold = new Color(1f, 0.8f, 0.3f);

        private static readonly AccessTools.FieldRef<Boat, bool> sinking = GameRefs.Field<Boat, bool>("sinking");
        private static readonly AccessTools.FieldRef<Boat, Rigidbody> boatBody = GameRefs.Field<Boat, Rigidbody>("rb");
        private static readonly AccessTools.FieldRef<Boat, FinishGameInteract> wheelInteract = GameRefs.Field<Boat, FinishGameInteract>("wheelInteract");

        private static Voyage instance;

        // The island as it was before the sea rose, recorded on every machine.
        private static bool shoreKnown;
        private static float shoreWater;
        private static Vector3 shorePosition;
        private static Quaternion shoreRotation;

        private static float decisionAt = -1f;      // host: when the post-Bob window opens
        private static float returnEndsAt = -1f;    // host: when the return is complete

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            ModNet.OnHost(NetOp.PostGameChoice, ReceiveChoice);
            EndlessMode.PhaseChanged += OnPhaseChanged;
        }

        private void Awake() { instance = this; }

        private static void ResetState()
        {
            shoreKnown = false;
            decisionAt = returnEndsAt = -1f;
            if (instance != null) instance.StopAllCoroutines();
        }

        private static int MyId { get { return LocalClient.instance != null ? LocalClient.instance.myId : -1; } }

        public static int PlayersAboard
        {
            get
            {
                Boat boat = Boat.Instance;
                return boat != null && boat.countPlayers != null && boat.countPlayers.players != null ? boat.countPlayers.players.Count : 0;
            }
        }

        public static int PlayersInLobby { get { return GameManager.instance != null ? GameManager.instance.GetPlayersInLobby() : 1; } }

        public static bool WheelReady
        {
            get
            {
                Boat boat = Boat.Instance;
                FinishGameInteract wheel = boat != null && wheelInteract != null ? wheelInteract(boat) : null;
                return wheel != null && wheel.gameObject.activeInHierarchy && boat.status != Boat.BoatStatus.LeftIsland;
            }
        }

        // ---------------------------------------------------------------- the wheel (local player)

        private static void OpenWheelChoice()
        {
            if (ChoiceWindow.Instance == null) return;
            int aboard = PlayersAboard, lobby = PlayersInLobby;
            var options = new List<ChoiceOption>();
            var sail = new ChoiceOption
            {
                Heading = "Set Sail",
                Description = "Leave Muck behind. The sea rises, the island sinks and Bob attacks the ship.\n\n"
                    + "Defeat Bob, then return to the island or sail home." + (EndlessMode.Active ? "\n\nBob grows stronger with every ascension." : ""),
                Accent = gold,
                Chosen = () => SendChoice(VoyageChoice.SetSail)
            };
            if (aboard < lobby) sail.Locked = "Every player must be aboard (" + aboard + "/" + lobby + ")";
            else if (EnderBob.Active) sail.Locked = "Ender Bob bars the way";
            options.Add(sail);
            if (!EndlessMode.Active)
                options.Add(new ChoiceOption
                {
                    Heading = "Stay and Ascend",
                    Description = "Remain on Muck in Endless Ascendant Mode. Enemies grow stronger with every ascension, "
                        + "and Ender Bob begins to hunt the island.\n\nThe ship will wait for you.",
                    Accent = sea,
                    Chosen = () => SendChoice(VoyageChoice.Ascend)
                });
            string detail = EndlessMode.Active ? "Ascension " + EndlessMode.Numeral(EndlessMode.Ascension) + " - the sea calls again." : "The ship is repaired. Where does the journey lead?";
            if (ChoiceWindow.Instance.Show("The Ship Is Ready", detail, options, true)) Sfx.PlayFlat(Sfx.Wind, 0.6f, 0.8f);
        }

        private static void SendChoice(VoyageChoice choice)
        {
            ModNet.Request(NetOp.PostGameChoice, p => p.Write((int)choice));
        }

        // ---------------------------------------------------------------- host: choices

        private static void ReceiveChoice(int sender, Packet packet)
        {
            var choice = NetRead.Enum<VoyageChoice>(packet, "choice");
            if (!EndlessMode.HostAllows || !Session.InGame) return;
            switch (choice)
            {
                case VoyageChoice.SetSail: SetSail(sender); break;
                case VoyageChoice.Ascend: StayAndAscend(sender); break;
                case VoyageChoice.ReturnToMuck:
                case VoyageChoice.SailHome:
                    if (sender != MyId) throw new NetFormatException("only the host decides the end of a voyage");
                    Decide(choice);
                    break;
            }
        }

        private static string NameOf(int client)
        {
            Player player = ModNet.PlayerOf(client);
            return player != null ? Save.SaveSession.Sanitize(player.username, "A player") : "The host";
        }

        private static void SetSail(int sender)
        {
            Boat boat = Boat.Instance;
            if (EndlessMode.Phase != VoyagePhase.Ashore || boat == null || !WheelReady || EnderBob.Active) return;
            if (PlayersAboard < PlayersInLobby)
            {
                Banners.To(sender, "Not Everyone Is Aboard", PlayersAboard + "/" + PlayersInLobby + " players on the ship", gold, 4f);
                return;
            }
            Log.Info(NameOf(sender) + " set sail (ascension " + EndlessMode.Ascension + ").");
            // The game's own leave: sent like a press of the wheel, so every machine runs it the usual way.
            ClientSend.Interact(wheelInteract(boat).GetId());
        }

        /// <summary>
        /// Test tools (host): leaves the island at once through the game's own leave, without waiting for every player
        /// to be aboard. Returns why it cannot, or null.
        /// </summary>
        public static string ForceSail()
        {
            Boat boat = Boat.Instance;
            if (!Session.IsHost || !Session.InGame) return "Only the host can sail, and only during a match";
            if (boat == null) return "There is no ship on this island";
            if (EndlessMode.Phase != VoyagePhase.Ashore || boat.status == Boat.BoatStatus.LeftIsland) return "The ship is already at sea";
            if (!WheelReady) return "The ship is not repaired yet (use Ready ship first)";
            if (EnderBob.Active) return "Ender Bob bars the way";
            if (ChoiceWindow.Instance != null) ChoiceWindow.Instance.Cancel();
            Log.Info("Test tools: set sail (ascension " + EndlessMode.Ascension + ", " + PlayersAboard + "/" + PlayersInLobby + " aboard).");
            ClientSend.Interact(wheelInteract(boat).GetId());
            return null;
        }

        private static void StayAndAscend(int sender)
        {
            if (EndlessMode.Active || EndlessMode.Phase != VoyagePhase.Ashore || !WheelReady) return;
            ServerSend.SendChatMessage(-1, "", "<color=#5cf2d9>" + NameOf(sender) + "<color=white> chose to stay on Muck.");
            EndlessMode.Ascend("The ship can wait");
        }

        private static void Decide(VoyageChoice choice)
        {
            if (EndlessMode.Phase != VoyagePhase.Deciding) return;
            decisionAt = -1f;
            if (choice == VoyageChoice.SailHome)
            {
                Log.Info("The crew sails home.");
                EndlessMode.SetPhase(VoyagePhase.AtSea);
                GameManager.instance.GameOver(-3, 4f);
                ServerSend.GameOver(-3);
                return;
            }
            EndlessMode.RecordVoyage();
            float seconds = ModConfig.ReturnSeconds.Value;
            float water = shoreKnown ? shoreWater : GameRefs.WaterLevel;
            returnEndsAt = Time.unscaledTime + seconds + 1f;
            Log.Info("The crew returns to Muck.");
            ServerSend.SendChatMessage(-1, "", "<color=#5cf2d9>The sea recedes. <color=white>Muck rises from the deep once more...");
            EndlessMode.SetPhase(VoyagePhase.Returning, water, seconds);
            EndlessMode.Ascend(EndlessMode.Active ? "Voyage " + EndlessMode.Voyages + " complete" : "Bob has fallen");
        }

        private void Update()
        {
            if (!Session.IsHost || GameManager.instance == null) return;
            if (decisionAt > 0f && Time.unscaledTime >= decisionAt && EndlessMode.Phase == VoyagePhase.Deciding) OpenDecision();
            if (returnEndsAt > 0f && Time.unscaledTime >= returnEndsAt)
            {
                returnEndsAt = -1f;
                EndlessMode.SetPhase(VoyagePhase.Ashore);
                RestartSpawns();
            }
        }

        // Retried every frame until it opens: another window (a chest choice) may be in the way.
        private static void OpenDecision()
        {
            if (ChoiceWindow.Instance == null || ChoiceWindow.Instance.IsOpen || PerkChoiceUI.Instance != null && PerkChoiceUI.Instance.IsOpen) return;
            int next = EndlessMode.Active ? EndlessMode.Ascension + 1 : 1;
            var options = new List<ChoiceOption>
            {
                new ChoiceOption
                {
                    Heading = "Return to Muck",
                    Description = "The sea recedes and the island rises again. Fallen friends return.\n\n"
                        + "Continue in Endless Ascendant Mode at Ascension " + EndlessMode.Numeral(Mathf.Max(EndlessMode.Ascension, Mathf.Min(next, ModConfig.MaxAscension.Value))) + ". Ender Bob awaits.",
                    Accent = sea,
                    Chosen = () => SendChoice(VoyageChoice.ReturnToMuck)
                },
                new ChoiceOption
                {
                    Heading = "Sail Home",
                    Description = "End the run here and claim your victory.",
                    Accent = gold,
                    Chosen = () => SendChoice(VoyageChoice.SailHome)
                }
            };
            // The window cannot be dismissed by the host, but it can still be closed from outside (the match state
            // changing, another system cancelling it). The decision is then offered again instead of being lost.
            if (ChoiceWindow.Instance.Show("Bob Has Fallen", "The sea is calm. Where does the voyage lead?", options, false, OnDecisionCancelled))
                decisionAt = -1f;
        }

        private static void OnDecisionCancelled()
        {
            if (Session.IsHost && EndlessMode.Phase == VoyagePhase.Deciding) decisionAt = Time.unscaledTime + 1.5f;
        }

        /// <summary>Host: Bob died at sea. Returns true when the post-game takes over from the game's victory.</summary>
        private static bool OnBobFallen()
        {
            if (!EndlessMode.HostAllows || EndlessMode.Phase != VoyagePhase.AtSea) return false;
            EndlessMode.RecordBob();
            EndlessMode.SetPhase(VoyagePhase.Deciding);
            decisionAt = Time.unscaledTime + ModConfig.DecisionDelaySeconds.Value;
            ServerSend.SendChatMessage(-1, "", "<color=orange>Bob has fallen! <color=white>The host decides: return to Muck or sail home.");
            Log.Info("Bob has fallen; waiting for the host's decision.");
            return true;
        }

        private static void OnPhaseChanged(VoyagePhase old, VoyagePhase phase)
        {
            if (phase == VoyagePhase.Deciding)
            {
                Banners.Local("Bob Has Fallen", Session.IsHost ? "Choose the crew's fate" : "The host chooses: return to Muck or sail home", gold, 6f);
                Sfx.PlayFlat(Sfx.Reward, 1f, 0.7f);
            }
            else if (phase == VoyagePhase.Returning && instance != null)
            {
                instance.StopAllCoroutines();
                instance.StartCoroutine(Return(EndlessMode.ReturnWater, EndlessMode.ReturnSeconds));
            }
        }

        // ---------------------------------------------------------------- returning (every machine)

        private static IEnumerator Return(float targetWater, float seconds)
        {
            Boat boat = Boat.Instance;
            World world = World.Instance;
            if (boat == null || world == null || world.water == null)
            {
                Log.Warn("Returning to Muck: the ship or the sea is missing.");
                yield break;
            }
            if (sinking != null) sinking(boat) = false;
            if (shoreKnown) targetWater = shoreWater;
            Sfx.PlayFlat(Sfx.Water, 0.9f, 0.6f);
            StatusEffects.Protect(seconds + 4f);

            Rigidbody body = boatBody != null ? boatBody(boat) : null;
            bool wasKinematic = body != null && body.isKinematic;
            if (body != null) body.isKinematic = true;
            float fromWater = world.water.position.y;
            Vector3 fromPosition = body != null ? body.position : boat.transform.position;
            Quaternion fromRotation = body != null ? body.rotation : boat.transform.rotation;
            Vector3 toPosition = shoreKnown ? shorePosition : fromPosition - Vector3.up * Mathf.Max(0f, fromWater - targetWater);
            Quaternion toRotation = shoreKnown ? shoreRotation : fromRotation;

            float started = Time.time;
            while (Time.time - started < seconds)
            {
                float t = Mathf.SmoothStep(0f, 1f, (Time.time - started) / seconds);
                Vector3 water = world.water.position;
                world.water.position = new Vector3(water.x, Mathf.Lerp(fromWater, targetWater, t), water.z);
                if (body != null)
                {
                    body.MovePosition(Vector3.Lerp(fromPosition, toPosition, t));
                    body.MoveRotation(Quaternion.Slerp(fromRotation, toRotation, t));
                }
                yield return new WaitForFixedUpdate();
            }
            Vector3 level = world.water.position;
            world.water.position = new Vector3(level.x, targetWater, level.z);
            if (body != null)
            {
                body.MovePosition(toPosition);
                body.MoveRotation(toRotation);
                yield return new WaitForFixedUpdate();
                body.isKinematic = wasKinematic;
                if (!wasKinematic)
                {
                    body.velocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }
            Log.Guard("Restoring the shore", () => RestoreShore(boat));
        }

        private static void RestoreShore(Boat boat)
        {
            boat.status = Boat.BoatStatus.Found;
            GameManager.instance.boatLeft = false;
            FinishGameInteract wheel = wheelInteract != null ? wheelInteract(boat) : null;
            if (wheel != null) wheel.gameObject.SetActive(true);
            if (boat.wheelPing != null) boat.wheelPing.gameObject.SetActive(true);
            if (boat.waterSfx != null) boat.waterSfx.SetActive(false);

            PlayerStatus status = PlayerStatus.Instance;
            if (status != null)
            {
                if (status.windParticles != null) status.windParticles.SetActive(false);
                ParticleSystem leaves = status.leafParticles != null ? status.leafParticles.GetComponent<ParticleSystem>() : null;
                if (leaves != null)
                {
                    ParticleSystem.EmissionModule emission = leaves.emission;
                    emission.enabled = true;
                }
            }
            ReviveFallen(boat);
            if (MusicController.Instance != null) MusicController.Instance.PlaySong(MusicController.SongType.Day, false);
            // Bob was beaten: the game would have counted the win on its victory screen.
            if (AchievementManager.Instance != null) Log.Guard("Victory statistics", () => AchievementManager.Instance.CheckGameOverAchievements(-3));
            Banners.Local("Muck Endures", "Ascension " + EndlessMode.Numeral(EndlessMode.Ascension), sea, 5f);
        }

        // Without graves at sea the game cannot revive anybody, so the fallen stand up on the deck. Runs on every machine
        // for every player, like the game's own respawn.
        private static void ReviveFallen(Boat boat)
        {
            if (GameManager.players == null) return;
            Vector3 deck = boat.wheel != null ? boat.wheel.transform.position + Vector3.up * 2.5f : boat.transform.position + Vector3.up * 6f;
            foreach (PlayerManager player in new List<PlayerManager>(GameManager.players.Values))
            {
                if (player == null || !player.dead || player.disconnected) continue;
                player.dead = false;
                Client client;
                if (Session.IsHost && Server.clients != null && Server.clients.TryGetValue(player.id, out client) && client != null && client.player != null)
                    client.player.dead = false;
                if (player.id == MyId && PlayerMovement.Instance != null)
                {
                    PlayerMovement.Instance.transform.position = deck;
                    PlayerMovement.Instance.gameObject.SetActive(true);
                    if (PlayerStatus.Instance != null) PlayerStatus.Instance.Respawn();
                }
                else player.gameObject.SetActive(true);
            }
        }

        private static void RestartSpawns()
        {
            GameLoop loop = GameLoop.Instance;
            if (loop == null) return;
            loop.CancelInvoke("CheckMobSpawns");
            loop.Invoke("CheckMobSpawns", 6f);
        }

        // ---------------------------------------------------------------- patches

        private static void RecordShore(Boat boat)
        {
            if (boat == null || World.Instance == null || World.Instance.water == null || boat.status == Boat.BoatStatus.LeftIsland) return;
            Rigidbody body = boatBody != null ? boatBody(boat) : null;
            shoreWater = World.Instance.water.position.y;
            shorePosition = body != null ? body.position : boat.transform.position;
            shoreRotation = body != null ? body.rotation : boat.transform.rotation;
            shoreKnown = true;
        }

        [HarmonyPatch(typeof(Boat), "Start")]
        private static class BoatStartPatch
        {
            private static void Postfix(Boat __instance)
            {
                try { RecordShore(__instance); }
                catch (Exception e) { Log.PatchFailed("Boat.Start", e); }
            }
        }

        /// <summary>
        /// The game's leave, with one difference: the wheel and its marker are put away instead of destroyed, so the ship
        /// can sail again after a return. Runs on every machine (the leave arrives as a wheel interaction everywhere).
        /// </summary>
        [HarmonyPatch(typeof(Boat), "LeaveIsland")]
        private static class LeaveIslandPatch
        {
            private static bool Prefix(Boat __instance)
            {
                if (sinking == null || wheelInteract == null || __instance == null) return true;
                try
                {
                    if (__instance.status == Boat.BoatStatus.LeftIsland) return false;
                    RecordShore(__instance);
                    __instance.status = Boat.BoatStatus.LeftIsland;
                    GameManager.instance.boatLeft = true;
                    sinking(__instance) = true;
                    FinishGameInteract wheel = wheelInteract(__instance);
                    if (wheel != null) wheel.gameObject.SetActive(false);
                    if (__instance.wheelPing != null) __instance.wheelPing.gameObject.SetActive(false);
                    if (PlayerStatus.Instance != null) PlayerStatus.Instance.EnterOcean();
                    if (AchievementManager.Instance != null) AchievementManager.Instance.LeaveMuck();
                    if (ChoiceWindow.Instance != null) ChoiceWindow.Instance.Cancel();
                    EndlessMode.NoteLeftIsland();
                    return false;
                }
                catch (Exception e)
                {
                    // Half done: the game's own version finishes the leave (it skips nothing that already happened twice).
                    Log.PatchFailed("Boat.LeaveIsland", e);
                    return __instance.status != Boat.BoatStatus.LeftIsland;
                }
            }
        }

        // The wheel opens the voyage choice when the host runs the post-game.
        [HarmonyPatch(typeof(FinishGameInteract), "Interact")]
        private static class WheelInteractPatch
        {
            private static bool Prefix()
            {
                try
                {
                    if (!EndlessMode.HostEnabled || EndlessMode.Phase != VoyagePhase.Ashore || ChoiceWindow.Instance == null) return true;
                    OpenWheelChoice();
                    return false;
                }
                catch (Exception e)
                {
                    Log.PatchFailed("FinishGameInteract.Interact", e);
                    return true;
                }
            }
        }

        [HarmonyPatch(typeof(FinishGameInteract), "GetName")]
        private static class WheelNamePatch
        {
            private static void Postfix(ref string __result)
            {
                try
                {
                    if (!EndlessMode.HostEnabled || EndlessMode.Phase != VoyagePhase.Ashore) return;
                    int aboard = PlayersAboard, lobby = PlayersInLobby;
                    __result = "Press " + InputManager.interact + " to take the helm" + (aboard < lobby ? "\nSailing needs every player aboard" : "")
                        + "\n(" + aboard + "/" + lobby + ")";
                }
                catch (Exception e) { Log.PatchFailed("FinishGameInteract.GetName", e); }
            }
        }

        /// <summary>
        /// Bob's death ends the game on the host. Ender Bob never does; Bob at sea leaves the decision to the host when
        /// the post-game runs. A Bob destroyed with the scene (leaving the match) changes nothing.
        /// </summary>
        [HarmonyPatch(typeof(Dragon), "OnDestroy")]
        private static class DragonDeathPatch
        {
            private static bool Prefix(Dragon __instance)
            {
                try
                {
                    if (__instance == null || !LocalClient.serverOwner) return true;
                    Mob mob = __instance.transform.root.GetComponent<Mob>();
                    EliteMob elite = mob != null ? mob.GetComponent<EliteMob>() : null;
                    bool killed = mob != null && mob.hitable != null && mob.hitable.hp <= 0;
                    if (elite != null && elite.Def != null && elite.Def.Kind == ArchetypeKind.EnderBob)
                    {
                        if (killed && __instance.roar != null) UnityEngine.Object.Instantiate(__instance.roar, __instance.transform.position, Quaternion.identity);
                        return false;
                    }
                    if (!killed || !OnBobFallen()) return true;
                    if (__instance.roar != null) UnityEngine.Object.Instantiate(__instance.roar, __instance.transform.position, Quaternion.identity);
                    return false;
                }
                catch (Exception e)
                {
                    Log.PatchFailed("Dragon.OnDestroy", e);
                    return true;
                }
            }
        }
    }
}
