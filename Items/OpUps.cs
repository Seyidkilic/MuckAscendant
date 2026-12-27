using System;
using System.Collections.Generic;
using HarmonyLib;
using MuckAscendant.Core;
using MuckAscendant.Systems;
using MuckAscendant.Systems.Save;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MuckAscendant.Items
{
    /// <summary>One OP-Up: a supercharged version of a normal powerup.</summary>
    public sealed class OpUpDef
    {
        public string Name, Summary;
        public string[] Family;            // normal powerups that are consumed; the first one lends its model and icon
        public Func<string> Total;         // the exact effect right now, for the tooltip
        public Powerup Powerup;

        /// <summary>Stacks of this OP-Up the local player holds.</summary>
        public int Stacks { get { return OpUps.CountOf(PlayerState.LocalPowerups(), this); } }
        /// <summary>Normal powerups of the family this OP-Up has consumed.</summary>
        public int Consumed { get { return OpUps.ConsumedBy(this); } }

        /// <summary>
        /// Strength of the whole pile: every stack counts 1 and every consumed normal powerup 0.25, and each stack
        /// multiplies the total by 1.08. A double, limited to 1e9, so it never becomes infinite or NaN.
        /// </summary>
        public double Power { get { return OpUps.PowerOf(Stacks, Consumed); } }
    }

    /// <summary>
    /// The 14 OP-Ups. They are real powerups with ids after the charms, so drops, pickups, the host's bookkeeping and the
    /// saves work as for every other powerup. Picking one up consumes the normal powerups of its family; later normal
    /// pickups are consumed as well. A consumed powerup keeps its normal effect and adds to the OP-Up's power.
    /// </summary>
    public static class OpUps
    {
        public const double Growth = 1.08, ConsumedShare = 0.25, PowerLimit = 1e9;

        public static OpUpDef Dracula, Sneaker, Horseshoe, Juice, Dagger, Dumbbell, Hammer, Frog, Berserk, Scope, Adrenaline, Milk, Pill, Broccoli;

        private static readonly List<OpUpDef> all = new List<OpUpDef>();
        private static readonly AccessTools.FieldRef<PowerupUI, Dictionary<int, GameObject>> vanillaIcons = GameRefs.Field<PowerupUI, Dictionary<int, GameObject>>("powerups");
        private static int[] consumed = new int[0];
        private static int[] effective = new int[0];

        public static IList<OpUpDef> All { get { return all.AsReadOnly(); } }

        public static void Init()
        {
            Session.Starting += () => consumed = new int[0];
            Session.Ended += () => consumed = new int[0];
        }

        // ---------------------------------------------------------------- numbers

        public static bool IsOp(int id) { return Find(id) != null; }

        public static OpUpDef Find(int id)
        {
            foreach (OpUpDef def in all) if (def.Powerup != null && def.Powerup.id == id) return def;
            return null;
        }

        public static OpUpDef Random() { return all.Count > 0 ? all[UnityEngine.Random.Range(0, all.Count)] : null; }

        public static int CountOf(int[] owned, OpUpDef def)
        {
            return def != null && def.Powerup != null && owned != null && def.Powerup.id >= 0 && def.Powerup.id < owned.Length ? owned[def.Powerup.id] : 0;
        }

        private static int IdOf(string powerup)
        {
            int id;
            return ItemManager.Instance != null && ItemManager.Instance.stringToPowerupId.TryGetValue(powerup, out id) ? id : -1;
        }

        public static int ConsumedBy(OpUpDef def)
        {
            long sum = 0;
            if (def != null)
                foreach (string name in def.Family)
                {
                    int id = IdOf(name);
                    if (id >= 0 && id < consumed.Length) sum += consumed[id];
                }
            return (int)Math.Min(sum, SaveKeys.MaxStack);
        }

        public static double PowerOf(int stacks, int used)
        {
            if (stacks <= 0) return 0.0;
            // The exponent is limited first: Pow would reach infinity at about 9000 stacks.
            double growth = Math.Pow(Growth, Math.Min(stacks - 1, 300));
            return Math.Min(PowerLimit, (stacks + ConsumedShare * Math.Max(0, used)) * growth);
        }

        /// <summary>Linear up to the knee, logarithmic after it: always growing, never absurd.</summary>
        public static double Soft(double value, double knee) { return value <= knee ? value : knee + Math.Log(1.0 + value - knee); }

        /// <summary>
        /// The local player's powerups including the consumed ones, for the game's own formulas. The same array every
        /// time; null before the powerup inventory exists.
        /// </summary>
        public static int[] Effective()
        {
            int[] owned = PlayerState.LocalPowerups();
            if (owned == null) return null;
            if (effective.Length != owned.Length) effective = new int[owned.Length];
            for (int i = 0; i < owned.Length; i++) effective[i] = owned[i] + (i < consumed.Length ? consumed[i] : 0);
            return effective;
        }

        /// <summary>True if an array is the local player's own (see <see cref="Effective"/>).</summary>
        public static bool IsLocal(int[] powerups) { return ReferenceEquals(powerups, effective); }

        // ---------------------------------------------------------------- conversion

        /// <summary>Consumes the normal powerups of every OP-Up the local player holds. Returns how many were taken.</summary>
        public static int Convert()
        {
            int[] owned = PlayerState.LocalPowerups();
            if (owned == null) return 0;
            if (consumed.Length != owned.Length) Array.Resize(ref consumed, owned.Length);
            int taken = 0;
            foreach (OpUpDef def in all)
            {
                if (CountOf(owned, def) <= 0) continue;
                foreach (string name in def.Family)
                {
                    int id = IdOf(name);
                    if (id < 0 || id >= owned.Length || owned[id] <= 0) continue;
                    taken += owned[id];
                    consumed[id] = Math.Min(SaveKeys.MaxStack, consumed[id] + owned[id]);
                    owned[id] = 0;
                    RemoveIcon(id);
                }
            }
            return taken;
        }

        private static void RemoveIcon(int id)
        {
            Dictionary<int, GameObject> icons = PowerupUI.Instance != null && vanillaIcons != null ? vanillaIcons(PowerupUI.Instance) : null;
            GameObject icon;
            if (icons == null || !icons.TryGetValue(id, out icon)) return;
            icons.Remove(id);
            if (icon != null) Object.Destroy(icon);
        }

        // ---------------------------------------------------------------- saves

        public static JsonArray CaptureConsumed()
        {
            var list = new JsonArray();
            for (int id = 0; id < consumed.Length; id++)
                if (consumed[id] > 0) list.Add(new JsonObject().Set("key", SaveKeys.PowerupKey(id)).Set("id", id).Set("n", consumed[id]));
            return list;
        }

        public static int[] ReadConsumed(JsonArray list, int length)
        {
            var counts = new int[length];
            if (list == null) return counts;
            foreach (JsonNode node in list.Items)
            {
                JsonObject entry = node as JsonObject;
                if (entry == null) continue;
                int id = SaveKeys.ResolvePowerup(entry.Str("key", null), entry.Int("id", -1));
                if (id >= 0 && id < length && !IsOp(id)) counts[id] = Mathf.Clamp(counts[id] + entry.Int("n", 0), 0, SaveKeys.MaxStack);
            }
            return counts;
        }

        public static void RestoreConsumed(JsonArray list)
        {
            int[] owned = PlayerState.LocalPowerups();
            consumed = ReadConsumed(list, owned != null ? owned.Length : 0);
        }

        // ---------------------------------------------------------------- registration

        private static OpUpDef Add(string name, string summary, Func<string> total, params string[] family)
        {
            var def = new OpUpDef { Name = name, Summary = summary, Total = total, Family = family };
            all.Add(def);
            return def;
        }

        private static void CreateAll(ItemManager manager)
        {
            Dracula = Add("OP Dracula", "+800 max health per stack.", () => "+" + N(OpEffects.BonusHealth) + " max health", "Dracula");
            Sneaker = Add("OP Sneaker", "+35% movement speed per stack.", () => "x" + X(OpEffects.Speed) + " movement speed", "Sneaker");
            Horseshoe = Add("OP Horseshoe", "+25% critical chance and +50% critical damage per stack. Chance above 100% becomes critical damage.",
                () => "+" + P(OpEffects.CritChance) + " critical chance, x" + X(OpEffects.CritDamage) + " critical damage", "Horseshoe");
            Juice = Add("OP Orange Juice", "+40% attack speed per stack.", () => "x" + X(OpEffects.AttackSpeed) + " attack speed", "Orange Juice");
            Dagger = Add("OP Crimson Dagger", "+12% lifesteal per stack. Lifesteal above 100% becomes damage.", () => "+" + P(OpEffects.Lifesteal) + " lifesteal", "Crimson Dagger");
            Dumbbell = Add("OP Dumbbell", "+60% damage per stack.", () => "x" + X(OpEffects.Strength) + " damage", "Dumbbell");
            Hammer = Add("OP Knuts Hammer", "Weapon hits call lightning that jumps between enemies.",
                () => P(OpEffects.ProcChance) + " chance, " + P(OpEffects.ProcDamage) + " of the hit, " + OpEffects.ProcTargets + " targets", "Knuts Hammer");
            Frog = Add("OP Janniks Frog", "+2 jumps per stack. Hold jump in the air to fly.",
                () => "+" + N(OpEffects.ExtraJumps) + " jumps, " + X(OpEffects.FlightSeconds) + " s of flight", "Janniks Frog", "Jetpack");
            Berserk = Add("OP Berserk", "Weapon hits execute weakened enemies. Bosses only at a quarter of the threshold.",
                () => "executes below " + P(OpEffects.ExecuteThreshold) + " health", "Berserk");
            Scope = Add("OP Sniper Scope", "Hits ignore armor and resistances, and do +25% damage per stack.",
                () => P(OpEffects.Penetration) + " armor penetration, x" + X(OpEffects.Shred) + " damage", "Sniper Scope");
            Adrenaline = Add("OP Adrenaline", "Abilities recharge faster and the parry window grows.",
                () => "x" + X(1.0 / OpEffects.CooldownFactor) + " recharge speed, +" + X(OpEffects.ParryBonus) + " s parry window", "Adrenaline");
            Milk = Add("OP Danis Milk", "Every hit hurts less.", () => P(1.0 - OpEffects.DamageTaken) + " less damage taken", "Danis Milk");
            Pill = Add("OP Blue Pill", "+400 shield per stack.", () => "+" + N(OpEffects.BonusShield) + " shield", "Blue Pill");
            Broccoli = Add("OP Broccoli", "Restores a share of max health every second.", () => P(OpEffects.Regeneration) + " of max health per second", "Broccoli");

            foreach (OpUpDef def in all) def.Powerup = CreatePowerup(manager, def);
        }

        private static string N(double value) { return value.ToString("N0", System.Globalization.CultureInfo.InvariantCulture); }
        private static string X(double value) { return value.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture); }
        private static string P(double value) { return (value * 100.0).ToString("#,0.#", System.Globalization.CultureInfo.InvariantCulture) + "%"; }

        private static Powerup CreatePowerup(ItemManager manager, OpUpDef def)
        {
            int id;
            Powerup source = null;
            if (manager.stringToPowerupId.TryGetValue(def.Family[0], out id)) manager.allPowerups.TryGetValue(id, out source);
            if (source == null)
            {
                Log.Error("Powerup '" + def.Family[0] + "' not found, " + def.Name + " is not available.");
                return null;
            }
            var powerup = ItemRegistry.Keep(ScriptableObject.CreateInstance<Powerup>());
            powerup.name = def.Name;
            powerup.description = def.Summary + "\nConsumes " + string.Join(" and ", def.Family) + ".";
            powerup.tier = Powerup.PowerTier.Orange;
            powerup.mesh = source.mesh;
            var material = new Material(source.material) { name = def.Name };
            if (material.HasProperty("_Color")) material.color = new Color(1f, 0.82f, 0.35f);
            powerup.material = ItemRegistry.Keep(material);
            // Purple shadows and gold light over the original drawing.
            Color shadow = new Color(0.30f, 0.08f, 0.55f), light = new Color(1f, 0.86f, 0.36f);
            powerup.sprite = IconFactory.Recolor(def.Name, source.sprite, (c, u, v) => Color.Lerp(c, Color.Lerp(shadow, light, Mathf.Clamp01(c.grayscale * 1.4f)), 0.6f));
            return powerup;
        }

        [HarmonyPatch(typeof(ItemManager), "InitAllPowerups")]
        private static class InitAllPowerupsPatch
        {
            // After the charms: their ids must stay what they were in 4.x saves.
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(ItemManager __instance)
            {
                Log.Guard("OP-Ups", () =>
                {
                    if (all.Count == 0) CreateAll(__instance);
                    foreach (OpUpDef def in all)
                    {
                        if (def.Powerup == null) continue;
                        int id = __instance.allPowerups.Count;
                        while (__instance.allPowerups.ContainsKey(id)) id++;
                        def.Powerup.id = id;
                        __instance.allPowerups.Add(id, def.Powerup);
                        __instance.stringToPowerupId[def.Name] = id;
                    }
                });
            }
        }

        [HarmonyPatch(typeof(PowerupInventory), "AddPowerup")]
        private static class AddPowerupPatch
        {
            private static void Prefix(out int __state) { __state = PlayerStatus.Instance != null ? PlayerStatus.Instance.maxHp : 0; }

            private static void Postfix(int powerupId, int __state)
            {
                try
                {
                    int taken = Convert();
                    PlayerStatus status = PlayerStatus.Instance;
                    if (status == null) return;
                    status.UpdateStats();
                    OpUpDef def = Find(powerupId);
                    if (def == null) return;
                    // New health from OP Dracula arrives filled.
                    if (status.maxHp > __state && status.hp > 0f) status.hp = Mathf.Min(status.maxHp, status.hp + (status.maxHp - __state));
                    ClientSend.PlayerHp((int)status.hp, status.maxHp);
                    UI.FloatingText.Show(Combat.InFrontOfPlayer(), def.Name.ToUpperInvariant() + "!", new Color(1f, 0.82f, 0.35f), 1.5f);
                    Sfx.PlayFlat(Sfx.Reward, 0.9f, 0.8f);
                    if (taken > 0 && ChatBox.Instance != null)
                        ChatBox.Instance.AppendMessage(-1, "<color=#ffd24a>" + def.Name + " consumed " + taken + " normal powerup" + (taken == 1 ? "" : "s") + ".<color=white>", "");
                }
                catch (Exception e) { Log.PatchFailed("PowerupInventory.AddPowerup (OP-Ups)", e); }
            }
        }

        // OP-Ups have their own bar.
        [HarmonyPatch(typeof(PowerupUI), "AddPowerup")]
        private static class HidePatch
        {
            private static bool Prefix(int powerupId) { return !IsOp(powerupId); }
        }
    }
}
