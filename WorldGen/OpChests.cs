using System.Collections;
using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using MuckAscendant.Systems.Save;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.WorldGen
{
    /// <summary>
    /// OP-Up chests: a few on the island for a high price or a Celestial Key, and free ones on top of the sky towers. The
    /// host places them, decides who opened one first and drops the OP-Up; every machine builds and animates its own copy.
    /// </summary>
    public sealed class OpChests : MonoBehaviour
    {
        /// <summary>Ids up to here belong to the island, the following ones to the sky towers.</summary>
        public const int TowerIds = 1000;
        private const int MaxId = TowerIds + 100;
        private const float PlaceDelay = 6f, OpenReach = 16f, DropDelay = 1.1f, RemoveDelay = 7f;
        private const int FallbackPrice = 60;

        private sealed class Payment
        {
            public int Gold;
            public bool Key;
        }

        private static OpChests instance;
        private static readonly Dictionary<int, OpChest> chests = new Dictionary<int, OpChest>();
        private static readonly Dictionary<int, Payment> payments = new Dictionary<int, Payment>();
        private static int nextId, lastDay, normalPrice;
        private static float playTime;
        private static bool placed;

        /// <summary>Host: a chest was opened (its id).</summary>
        public static event System.Action<int> Opened;

        public static int Count { get { return chests.Count; } }

        private void Awake() { instance = this; }

        public static void Init()
        {
            Session.Starting += ResetState;
            Session.Ended += ResetState;
            SaveHooks.Register("opChests", CaptureSave, RestoreSave);
            ModNet.PeerReady += (client, protocol) => { if (protocol >= ModNet.SkyrealmProtocol) Resync(client); };
            ModNet.OnClient(NetOp.OpChestSpawn, (sender, packet) =>
            {
                int id = NetRead.Int(packet, 0, MaxId, "chest");
                Vector3 position = NetRead.Position(packet, "position");
                float yaw = NetRead.Float(packet, -3600f, 3600f, "rotation"), factor = NetRead.Float(packet, 0f, 10f, "price factor");
                if (GameManager.instance != null) Build(id, position, yaw, factor);
            });
            ModNet.OnHost(NetOp.OpChestOpen, (sender, packet) => Open(sender, NetRead.Int(packet, 0, MaxId, "chest")));
            ModNet.OnClient(NetOp.OpChestResult, (sender, packet) =>
            {
                int id = NetRead.Int(packet, 0, MaxId, "chest"), player = NetRead.Int(packet, 0, 4096, "player");
                Finish(id, player, NetRead.Bool(packet, "opened"));
            });
        }

        private static void ResetState()
        {
            if (instance != null) instance.StopAllCoroutines();
            foreach (OpChest chest in chests.Values) if (chest != null) Destroy(chest.gameObject);
            chests.Clear();
            payments.Clear();
            nextId = lastDay = normalPrice = 0;
            playTime = 0f;
            placed = false;
        }

        // ---------------------------------------------------------------- price

        /// <summary>Middle price of the game's own paid chests, before the day factor.</summary>
        private static int NormalPrice
        {
            get
            {
                if (normalPrice > 0) return normalPrice;
                var prices = new List<int>();
                foreach (LootContainerInteract chest in Resources.FindObjectsOfTypeAll<LootContainerInteract>())
                    if (chest != null && chest.price > 0 && !chest.gameObject.scene.IsValid()) prices.Add(chest.price);
                prices.Sort();
                return normalPrice = prices.Count > 0 ? prices[prices.Count / 2] : FallbackPrice;
            }
        }

        public static int Price(float factor)
        {
            if (factor <= 0f || GameManager.instance == null) return 0;
            return Mathf.Clamp(Mathf.RoundToInt(NormalPrice * factor * GameManager.instance.ChestPriceMultiplier()), 1, 1000000);
        }

        // ---------------------------------------------------------------- host

        private void Update()
        {
            if (!Session.IsHost || !Session.InGame || SaveSession.Restoring || GameManager.gameSettings.gameMode != GameSettings.GameMode.Survival) return;
            playTime += Time.deltaTime;
            if (!placed && playTime > PlaceDelay)
            {
                placed = true;
                lastDay = Session.Day;
                for (int i = 0; i < ModConfig.OpChests.Value; i++) PlaceOnIsland();
            }
            if (!placed || Session.Day <= lastDay) return;
            lastDay = Session.Day;
            int standing = 0;
            foreach (int id in chests.Keys) if (id < TowerIds) standing++;
            if (standing >= ModConfig.OpChests.Value * 2 || Random.value >= ModConfig.OpChestDailyChance.Value || !PlaceOnIsland()) return;
            ServerSend.SendChatMessage(-1, "", "<color=#ffd24a>Something golden glitters on the island...");
        }

        private static bool PlaceOnIsland()
        {
            var others = new List<Vector3>();
            foreach (OpChest chest in chests.Values) if (chest != null) others.Add(chest.transform.position);
            Vector3 spot;
            if (!Placement.TryFindClearSpot(3.5f, 120f, others, out spot))
            {
                Log.Warn("No suitable land found for an OP-Up chest.");
                return false;
            }
            Place(spot, Random.Range(0f, 360f), ModConfig.OpChestPriceFactor.Value);
            return true;
        }

        /// <summary>Host: puts a chest into the world. A price factor of 0 makes it free.</summary>
        public static int Place(Vector3 position, float yaw, float priceFactor)
        {
            while (chests.ContainsKey(nextId)) nextId++;
            if (nextId >= TowerIds) return -1;
            PlaceAt(nextId, position, yaw, priceFactor);
            return nextId++;
        }

        public static void PlaceAt(int id, Vector3 position, float yaw, float priceFactor)
        {
            ModNet.Broadcast(NetOp.OpChestSpawn, p => Write(p, id, position, yaw, priceFactor));
        }

        public static bool Exists(int id)
        {
            OpChest chest;
            return chests.TryGetValue(id, out chest) && chest != null;
        }

        private static void Write(Packet packet, int id, Vector3 position, float yaw, float factor)
        {
            packet.Write(id);
            packet.Write(position);
            packet.Write(yaw);
            packet.Write(factor);
        }

        private static void Resync(int client)
        {
            if (LocalClient.instance == null || client == LocalClient.instance.myId) return;
            foreach (KeyValuePair<int, OpChest> entry in chests)
            {
                OpChest chest = entry.Value;
                if (chest == null || chest.IsOpen) continue;
                int id = entry.Key;
                ModNet.SendTo(client, NetOp.OpChestSpawn, p => Write(p, id, chest.transform.position, chest.transform.eulerAngles.y, chest.PriceFactor));
            }
        }

        // Two players can pay for the same chest in the same moment: the first message wins, the other is paid back.
        private static void Open(int player, int id)
        {
            OpChest chest;
            PlayerManager opener;
            bool success = chests.TryGetValue(id, out chest) && chest != null && !chest.IsOpen
                && GameManager.players != null && GameManager.players.TryGetValue(player, out opener) && opener != null
                && (opener.transform.position - chest.transform.position).sqrMagnitude < OpenReach * OpenReach;
            Vector3 drop = success ? chest.transform.position + chest.transform.forward * 3.2f + Vector3.up * 1.6f : Vector3.zero;
            ModNet.Broadcast(NetOp.OpChestResult, p =>
            {
                p.Write(id);
                p.Write(player);
                p.Write(success);
            });
            if (!success) return;
            instance.StartCoroutine(DropLater(player, drop));
            if (Opened != null) Log.Guard("OP-Up chest opened", () => Opened(id));
        }

        private static IEnumerator DropLater(int player, Vector3 position)
        {
            yield return new WaitForSeconds(DropDelay);
            DropRandom(position, player);
        }

        /// <summary>Host: a random OP-Up as an orb, for whoever takes it.</summary>
        public static bool DropRandom(Vector3 position, int finder = -1)
        {
            OpUpDef def = OpUps.Random();
            if (def == null || def.Powerup == null || !PerkChoiceUI.DropPowerup(def.Powerup.id, position)) return false;
            PlayerManager player = null;
            if (GameManager.players != null) GameManager.players.TryGetValue(finder, out player);
            ServerSend.SendChatMessage(-1, "", (player != null ? "<color=orange>" + player.username + " found " : "<color=orange>Dropped: ") + "<color=#ffd24a>" + def.Name + "<color=orange>!");
            return true;
        }

        // ---------------------------------------------------------------- the opening player

        public static void TryOpen(OpChest chest)
        {
            if (payments.ContainsKey(chest.Id) || InventoryUI.Instance == null) return;
            int price = Price(chest.PriceFactor);
            var payment = new Payment();
            if (price > 0)
            {
                if (InventoryUI.Instance.GetMoney() >= price)
                {
                    InventoryUI.Instance.UseMoney(price);
                    payment.Gold = price;
                }
                else if (WeaponAbilities.TakeOne(SkyContent.CelestialKey)) payment.Key = true;
                else
                {
                    FloatingText.Show(chest.transform.position + Vector3.up * 5f, "NOT ENOUGH GOLD", new Color(1f, 0.4f, 0.35f), 1f);
                    Sfx.PlayFlat(Sfx.Swing, 0.3f, 1.8f);
                    return;
                }
                if (Hotbar.Instance != null) Hotbar.Instance.UpdateHotbar();
            }
            payments[chest.Id] = payment;
            int id = chest.Id;
            ModNet.Request(NetOp.OpChestOpen, p => p.Write(id));
        }

        private static void Finish(int id, int player, bool opened)
        {
            bool mine = LocalClient.instance != null && player == LocalClient.instance.myId;
            Payment payment;
            if (mine && payments.TryGetValue(id, out payment))
            {
                payments.Remove(id);
                if (!opened) Refund(payment);
            }
            OpChest chest;
            if (!opened || !chests.TryGetValue(id, out chest) || chest == null) return;
            chests.Remove(id);
            chest.PlayOpen(RemoveDelay);
        }

        private static void Refund(Payment payment)
        {
            if (InventoryUI.Instance == null) return;
            InventoryItem source = payment.Key ? SkyContent.CelestialKey : payment.Gold > 0 ? ItemRegistry.Find("Coin") : null;
            int left = payment.Key ? 1 : payment.Gold;
            while (source != null && left > 0)
            {
                InventoryItem stack = Instantiate(source);
                stack.amount = Mathf.Min(left, Mathf.Max(1, source.max));
                left -= stack.amount;
                InventoryUI.Instance.AddItemToInventory(stack);
            }
            FloatingText.Show(Combat.InFrontOfPlayer(), "PAID BACK", new Color(1f, 0.82f, 0.35f), 0.9f);
        }

        // ---------------------------------------------------------------- every machine

        private static void Build(int id, Vector3 position, float yaw, float factor)
        {
            if (Exists(id)) return;                 // a repeated message after joining
            var root = new GameObject("OP-Up Chest");
            root.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            var chest = root.AddComponent<OpChest>();
            chest.Setup(id, factor);
            chests[id] = chest;
        }

        // ---------------------------------------------------------------- saves (host)

        private static JsonObject CaptureSave()
        {
            var list = new JsonArray();
            foreach (KeyValuePair<int, OpChest> entry in chests)
                if (entry.Value != null && !entry.Value.IsOpen && entry.Key < TowerIds)
                    list.Add(new JsonObject().Set("id", entry.Key).Set("pos", SaveKeys.Vector(entry.Value.transform.position))
                        .Set("yaw", SaveKeys.Round(entry.Value.transform.eulerAngles.y)).Set("factor", SaveKeys.Round(entry.Value.PriceFactor)));
            return new JsonObject().Set("chests", list).Set("day", lastDay).Set("placed", placed);
        }

        private static void RestoreSave(JsonObject data)
        {
            placed = data.Bool("placed", true);
            lastDay = Mathf.Max(0, data.Int("day", 0));
            JsonArray list = data.Arr("chests");
            if (list == null) return;
            foreach (JsonNode node in list.Items)
            {
                JsonObject chest = node as JsonObject;
                Vector3 position;
                if (chest == null || !SaveKeys.ReadVector(chest.Arr("pos"), out position)) continue;
                int id = Mathf.Clamp(chest.Int("id", 0), 0, TowerIds - 1);
                PlaceAt(id, position, chest.Float("yaw", 0f), Mathf.Clamp(chest.Float("factor", ModConfig.OpChestPriceFactor.Value), 0f, 10f));
                nextId = Mathf.Max(nextId, id + 1);
            }
        }
    }

    /// <summary>One OP-Up chest in the world.</summary>
    public sealed class OpChest : MonoBehaviour, Interactable
    {
        private const float RequestPause = 1f;
        private static readonly Color gold = new Color(1f, 0.80f, 0.30f), purple = new Color(0.72f, 0.32f, 1f);

        public int Id { get; private set; }
        public float PriceFactor { get; private set; }
        public bool IsOpen { get; private set; }

        private Animation clips;
        private GameObject beacon, use;
        private float nextSpark, lastRequest = -10f;

        public void Setup(int id, float priceFactor)
        {
            Id = id;
            PriceFactor = priceFactor;
            GameObject model = ModelLibrary.Spawn("op_chest", transform.position, transform.rotation, GameRefs.ObjectLayer, transform);
            clips = model != null ? model.GetComponentInChildren<Animation>() : null;
            ModelLibrary.Play(clips, "Idle", 1f, 0f);

            var solid = new GameObject("Solid") { layer = GameRefs.ObjectLayer };
            solid.transform.SetParent(transform, false);
            var box = solid.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 1.6f, 0f);
            box.size = new Vector3(5.2f, 3.2f, 3.2f);
            use = Placement.AddInteraction(transform, new Vector3(0f, 1.8f, 0f), new Vector3(3.6f, 2f, 1.6f), this);
            Vfx.AddGlow(transform, Vector3.up * 3.5f, purple, 13f, 1.6f);
            if (priceFactor > 0f) beacon = Vfx.Beacon(transform.position, gold, 90f, 0.9f, 0.22f);
        }

        private void Update()
        {
            if (Time.time < nextSpark || !Vfx.Near(transform.position, 60f)) return;
            nextSpark = Time.time + (IsOpen ? 0.04f : 0.14f);
            Vector3 offset = new Vector3(Random.Range(-2.6f, 2.6f), Random.Range(0.3f, 3f), Random.Range(-1.6f, 1.6f));
            Vfx.Spark(transform.position + transform.rotation * offset, Vector3.up * (IsOpen ? 6f : 1.5f), Random.value < 0.5f ? gold : purple, 0.35f, 1f);
        }

        public void PlayOpen(float removeAfter)
        {
            if (IsOpen) return;
            IsOpen = true;
            if (use != null) Destroy(use);
            if (beacon != null) Destroy(beacon);
            ModelLibrary.Play(clips, "Open", 1f, 0.1f, true);
            Vector3 position = transform.position + Vector3.up * 2.5f;
            Vfx.Explosion(position, gold, 6f);
            Vfx.Beam(position, position + Vector3.up * 60f, purple, 2.5f, 1.6f);
            Vfx.Shake(position, 30f, 0.5f);
            Sfx.Play(Sfx.Shatter, position, 0.8f, 1.2f);
            Sfx.Play(Sfx.Reward, position, 1f, 0.7f, 90f);
            Destroy(gameObject, removeAfter);
        }

        private void OnDestroy() { if (beacon != null) Destroy(beacon); }

        public void Interact()
        {
            // Holding the key sends one request, not one per frame.
            if (IsOpen || Time.unscaledTime - lastRequest < RequestPause) return;
            lastRequest = Time.unscaledTime;
            OpChests.TryOpen(this);
        }

        public string GetName()
        {
            int price = OpChests.Price(PriceFactor);
            return price > 0 ? price + " Gold or a Celestial Key\n<size=75%>open OP-Up chest" : "Open OP-Up chest";
        }

        public void LocalExecute() { }
        public void AllExecute() { }
        public void ServerExecute(int fromClient) { }
        public void RemoveObject() { }
        public bool IsStarted() { return IsOpen; }
    }
}
