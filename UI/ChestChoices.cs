using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Items;
using UnityEngine;

namespace MuckAscendant.UI
{
    /// <summary>
    /// "Pick one of three" for loot chests, for every player in the lobby.
    /// The host rolls three cards with the chest's own white/blue/gold weights and keeps the offer. The player who opened
    /// the chest gets the cards and picks on their own screen; only the index of the card goes back. The host then drops
    /// that powerup at the chest through the game's own item packets, so every player sees the same orb.
    /// Whatever goes wrong (an older mod version, a player who left, no answer, a malformed answer) ends in one of the
    /// rolled cards at the chest: a paid chest is never lost and never pays twice.
    /// </summary>
    public sealed class ChestChoices : MonoBehaviour
    {
        public const int Cards = 3;
        public const string Title = "Choose a Powerup";
        /// <summary>The player's window closes by itself after this long; the host then picks one of the cards.</summary>
        public const float AnswerSeconds = 60f;
        /// <summary>The host waits a little longer, for answers that are still on their way.</summary>
        public const float HostWaitSeconds = 75f;
        private const int MaxOpenPerPlayer = 4;
        private const int MaxQueued = 4;

        /// <summary>Content of a <see cref="NetOp.ChestOffer"/> message.</summary>
        public struct OfferMessage
        {
            public int Id;
            public int[] Powerups;
            public float Seconds;
        }

        private sealed class Offer
        {
            public int Id, Client;
            public Player Owner;
            public int[] Powerups;
            public Vector3 Position;
            public float Expires;
        }

        private sealed class Incoming
        {
            public int Id;
            public List<Powerup> Cards;
            public float Expires;
        }

        private static readonly Dictionary<int, Offer> offers = new Dictionary<int, Offer>();     // host
        private static readonly List<Offer> due = new List<Offer>();
        private static readonly List<Incoming> queue = new List<Incoming>();                     // the player who opened it
        private static Incoming showing;
        private static int nextOfferId = 1;                                                     // never reset: old answers stay stale
        private float nextCheck;

        /// <summary>Host: offers that still wait for an answer.</summary>
        public static int OpenOffers { get { return offers.Count; } }

        /// <summary>This player: offers waiting behind the window that is open now.</summary>
        public static int Queued { get { return queue.Count; } }

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            ModNet.OnClient(NetOp.ChestOffer, (sender, packet) =>
            {
                int id = 0;
                try { Receive(ReadOffer(packet, out id)); }
                catch (NetFormatException)
                {
                    if (id > 0) Answer(id, -1);     // the host settles it right away instead of waiting
                    throw;
                }
            });
            ModNet.OnHost(NetOp.ChestPick, ReceivePick);
        }

        private static void ResetState()
        {
            offers.Clear();
            queue.Clear();
            showing = null;
        }

        // ---------------------------------------------------------------- messages

        public static void WriteOffer(Packet packet, int id, int[] powerups, float seconds)
        {
            packet.Write(id);
            packet.Write(powerups.Length);
            foreach (int powerup in powerups) packet.Write(powerup);
            packet.Write(seconds);
        }

        /// <summary>Reads an offer; <paramref name="id"/> is set as soon as it is known, even if a later value is invalid.</summary>
        public static OfferMessage ReadOffer(Packet packet, out int id)
        {
            id = NetRead.Int(packet, 1, int.MaxValue, "offer");
            var message = new OfferMessage { Id = id };
            int count = NetRead.Int(packet, 1, Cards, "card count");
            message.Powerups = new int[count];
            for (int i = 0; i < count; i++) message.Powerups[i] = NetRead.Int(packet, 0, 65535, "powerup");
            message.Seconds = NetRead.Float(packet, 5f, 600f, "answer time");
            return message;
        }

        public static void WritePick(Packet packet, int id, int card)
        {
            packet.Write(id);
            packet.Write(card);
        }

        // ---------------------------------------------------------------- host

        /// <summary>Host: starts the choice for whoever opened the chest. False lets the game drop its random powerup.</summary>
        private static bool Open(LootContainerInteract chest, int fromClient)
        {
            List<Powerup> cards = RandomOptions(Cards, chest);
            if (cards.Count == 0) return false;
            Vector3 position = chest.transform.position;
            if (fromClient == LocalClient.instance.myId)
            {
                // The host's own chest. A second chest while the window is open gives the normal random powerup.
                if (PerkChoiceUI.Instance == null || !Session.LocalPlayerAlive) return false;
                return PerkChoiceUI.Instance.Show(Title, cards, p => PerkChoiceUI.DropPowerup(p.id, position));
            }
            return OfferTo(fromClient, cards, position);
        }

        private static bool OfferTo(int client, List<Powerup> cards, Vector3 position)
        {
            // A player without this protocol (older mod version, or not announced yet) gets the game's random powerup.
            Player owner = ModNet.PlayerOf(client);
            if (owner == null || ModNet.PeerProtocol(client) < ModNet.ChestChoiceProtocol) return false;
            int open = 0;
            foreach (Offer pending in offers.Values) if (pending.Client == client) open++;
            if (open >= MaxOpenPerPlayer) return false;

            var offer = new Offer
            {
                Id = nextOfferId++,
                Client = client,
                Owner = owner,
                Position = position,
                Powerups = cards.ConvertAll(p => p.id).ToArray(),
                Expires = Time.unscaledTime + HostWaitSeconds
            };
            offers[offer.Id] = offer;
            if (!ModNet.SendTo(client, NetOp.ChestOffer, p => WriteOffer(p, offer.Id, offer.Powerups, AnswerSeconds)))
            {
                offers.Remove(offer.Id);
                return false;
            }
            Log.Debug("Chest choice " + offer.Id + " offered to " + owner.username + ": " + string.Join(", ", offer.Powerups));
            return true;
        }

        /// <summary>
        /// Host: chest choices a player has not answered yet (saved with the player, so a save never swallows a chest).
        /// For the host itself this is its own open chest window.
        /// </summary>
        public static int OwedTo(int client)
        {
            int count = 0;
            foreach (Offer pending in offers.Values) if (pending.Client == client) count++;
            if (LocalClient.instance != null && client == LocalClient.instance.myId && PerkChoiceUI.Instance != null
                && PerkChoiceUI.Instance.Heading == Title) count++;
            return count;
        }

        /// <summary>
        /// Host: offers chest choices that were still open when the match was saved. The cards are rolled again from
        /// every common powerup; the chosen one drops at <paramref name="position"/>. Returns how many were offered.
        /// </summary>
        public static int OfferFresh(int client, int count, Vector3 position)
        {
            int offered = 0;
            for (int i = 0; i < count && i < MaxOpenPerPlayer; i++)
            {
                List<Powerup> cards = RandomOptions(Cards, null);
                if (cards.Count == 0) break;
                bool shown;
                if (LocalClient.instance != null && client == LocalClient.instance.myId)
                {
                    // The host has one window; anything beyond it drops one of the rolled cards right away.
                    Vector3 at = position;
                    shown = PerkChoiceUI.Instance != null && PerkChoiceUI.Instance.Show(Title, cards, p => PerkChoiceUI.DropPowerup(p.id, at));
                    if (!shown) PerkChoiceUI.DropPowerup(cards[UnityEngine.Random.Range(0, cards.Count)].id, position);
                }
                else
                {
                    shown = OfferTo(client, cards, position);
                    if (!shown) PerkChoiceUI.DropPowerup(cards[UnityEngine.Random.Range(0, cards.Count)].id, position);
                }
                offered++;
            }
            return offered;
        }

        private static void ReceivePick(int sender, Packet packet)
        {
            int id = NetRead.Int(packet, 1, int.MaxValue, "offer");
            int card = NetRead.Int(packet, -1, Cards - 1, "card");
            Offer offer;
            if (!offers.TryGetValue(id, out offer))
            {
                Log.Debug("Answer to chest choice " + id + " ignored: it was already settled.");
                return;
            }
            if (offer.Client != sender) throw new NetFormatException("chest choice " + id + " belongs to another player");
            offers.Remove(id);
            Settle(offer, card);
        }

        // Drops the chosen card, or one of the rolled cards at random when there was no valid choice.
        private static void Settle(Offer offer, int card)
        {
            bool chosen = card >= 0 && card < offer.Powerups.Length;
            int powerup = chosen ? offer.Powerups[card] : offer.Powerups[UnityEngine.Random.Range(0, offer.Powerups.Length)];
            if (!PerkChoiceUI.DropPowerup(powerup, offer.Position))
                Log.Warn("Chest choice " + offer.Id + ": powerup " + powerup + " could not be dropped.");
            else Log.Debug("Chest choice " + offer.Id + " settled with powerup " + powerup + (chosen ? " (chosen)." : " (random)."));
        }

        /// <summary>Host: settles offers whose player left or did not answer in time.</summary>
        public static void Tick(float now)
        {
            if (offers.Count == 0) return;
            due.Clear();
            foreach (Offer offer in offers.Values)
                if (now >= offer.Expires || ModNet.PlayerOf(offer.Client) != offer.Owner) due.Add(offer);
            foreach (Offer offer in due)
            {
                offers.Remove(offer.Id);
                Log.Info("Chest choice " + offer.Id + " of player " + offer.Client + " got no answer; a random card was dropped at the chest.");
                Settle(offer, -1);
            }
        }

        /// <summary>
        /// Three different powerups. Each card rolls its tier with the chest's own white/blue/gold weights, so a cheap
        /// chest still offers mostly common powerups instead of three random legendaries. Charms are never offered.
        /// </summary>
        public static List<Powerup> RandomOptions(int count, LootContainerInteract chest)
        {
            var result = new List<Powerup>();
            ItemManager items = ItemManager.Instance;
            if (items == null) return result;
            for (int attempt = 0; attempt < count * 8 && result.Count < count; attempt++)
            {
                Powerup powerup = chest != null ? items.GetRandomPowerup(chest.white, chest.blue, chest.gold) : null;
                if (powerup == null || (CharmRegistry.IsCharm(powerup) || OpUps.IsOp(powerup.id)) || result.Contains(powerup)) continue;
                result.Add(powerup);
            }
            if (result.Count == count || items.allPowerups == null) return result;

            // Fallback (chest without weights): any distinct non-charm powerups.
            var pool = new List<Powerup>();
            foreach (Powerup powerup in items.allPowerups.Values)
                if (powerup != null && !(CharmRegistry.IsCharm(powerup) || OpUps.IsOp(powerup.id)) && !result.Contains(powerup)) pool.Add(powerup);
            while (result.Count < count && pool.Count > 0)
            {
                int pick = UnityEngine.Random.Range(0, pool.Count);
                result.Add(pool[pick]);
                pool.RemoveAt(pick);
            }
            return result;
        }

        // ---------------------------------------------------------------- the player who opened the chest

        private static void Receive(OfferMessage message)
        {
            var cards = new List<Powerup>(message.Powerups.Length);
            ItemManager items = ItemManager.Instance;
            foreach (int id in message.Powerups)
            {
                Powerup powerup;
                if (items == null || items.allPowerups == null || !items.allPowerups.TryGetValue(id, out powerup) || powerup == null) break;
                cards.Add(powerup);
            }
            // Cards this game does not know (different version), no match to show them in, or too many waiting: the host picks.
            if (cards.Count != message.Powerups.Length || !Session.InGame || queue.Count >= MaxQueued)
            {
                Answer(message.Id, -1);
                return;
            }
            queue.Add(new Incoming { Id = message.Id, Cards = cards, Expires = Time.unscaledTime + message.Seconds });
            ShowNext();
        }

        private static void ShowNext()
        {
            PerkChoiceUI window = PerkChoiceUI.Instance;
            while (showing == null && queue.Count > 0 && window != null && !window.IsOpen)
            {
                Incoming next = queue[0];
                queue.RemoveAt(0);
                if (Time.unscaledTime >= next.Expires)
                {
                    Answer(next.Id, -1);
                    continue;
                }
                // Another window (the Void Heart) can be open; then this one waits in the queue.
                if (!window.Show(Title, next.Cards, p => Answer(next.Id, next.Cards.IndexOf(p)), () => Answer(next.Id, -1)))
                {
                    queue.Insert(0, next);
                    return;
                }
                showing = next;
            }
        }

        private static void Answer(int id, int card)
        {
            if (showing != null && showing.Id == id) showing = null;
            ModNet.Request(NetOp.ChestPick, p => WritePick(p, id, card));
        }

        private void Update()
        {
            PerkChoiceUI window = PerkChoiceUI.Instance;
            if (showing != null)
            {
                // Out of time: the window closes and the host picks. Closed by anything else: tell the host as well.
                if (window != null && window.IsOpen && Time.unscaledTime >= showing.Expires) window.Cancel();
                else if (window == null || !window.IsOpen) Answer(showing.Id, -1);
            }
            for (int i = queue.Count - 1; i >= 0; i--)
            {
                if (Time.unscaledTime < queue[i].Expires) continue;
                int id = queue[i].Id;
                queue.RemoveAt(i);
                Answer(id, -1);
            }
            if (showing == null && queue.Count > 0) ShowNext();

            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.5f;
            if (LocalClient.serverOwner) Tick(Time.unscaledTime);
        }

        [HarmonyPatch(typeof(LootContainerInteract), "ServerExecute")]
        private static class LootContainerPatch
        {
            private static bool Prefix(LootContainerInteract __instance, int fromClient)
            {
                // Any problem before an offer exists falls back to the game's own random powerup.
                try
                {
                    if (!ModConfig.PerkChoiceOnChests.Value || !LocalClient.serverOwner || LocalClient.instance == null || __instance == null
                        || __instance.testPowerup || ItemManager.Instance == null) return true;
                    return !Open(__instance, fromClient);
                }
                catch (Exception e)
                {
                    Log.PatchFailed("LootContainerInteract.ServerExecute", e);
                    return true;
                }
            }
        }
    }
}
