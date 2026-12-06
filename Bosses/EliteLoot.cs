using System.Collections.Generic;
using MuckAscendant.Core;
using MuckAscendant.Items;
using MuckAscendant.Systems;
using MuckAscendant.UI;
using UnityEngine;

namespace MuckAscendant.Bosses
{
    /// <summary>One line of an archetype's drop table.</summary>
    public sealed class EliteDrop
    {
        public string Item;
        public int Min, Max;
        public float Chance;

        public EliteDrop(string item, int min, int max, float chance = 1f)
        {
            Item = item;
            Min = min;
            Max = max;
            Chance = chance;
        }
    }

    /// <summary>Host-side drops of the archetypes, in addition to the base monster's own loot table.</summary>
    public static class EliteLoot
    {
        // Upper limit for one line of a drop table after every multiplier, in stacks. Larger rolls are merged
        // into fewer, fuller stacks instead of a fountain of single items.
        private const int MaxStacksPerDrop = 3;

        public static void DropFor(EliteMob elite)
        {
            if (elite == null || elite.Def == null) return;
            ArchetypeDef def = elite.Def;
            Vector3 position = elite.transform.position;
            Vector3 shore;
            if (position.y < GameRefs.WaterLevel + 0.5f && GameRefs.TryFindSpawnPoint(position, 0f, 60f, out shore)) position = shore;
            InventoryItem gem = def.Gem != null ? def.Gem() : null;
            if (gem != null) Drop(gem, 1, position);

            foreach (EliteDrop drop in def.Drops)
            {
                if (Random.value >= drop.Chance) continue;
                InventoryItem item = ItemRegistry.Find(drop.Item);
                if (item != null) Drop(item, Roll(drop), position);
            }

            if (def.Kind == ArchetypeKind.VoidSovereign)
            {
                DropRaidRewards(position);
                return;
            }
            if (!def.IsMiniBoss) return;

            Powerup charm = def.Charm != null ? def.Charm() : CharmRegistry.Random();
            bool lucky = charm != null && Random.value < def.CharmChance;
            if (lucky) PerkChoiceUI.DropPowerup(charm.id, position + Vector3.up * 1.5f);
            ServerSend.SendChatMessage(-1, "", def.ColoredName + " <color=orange>has fallen" + (gem != null ? " and dropped " + gem.name : "")
                + (lucky ? " and <color=#ffd24a>" + charm.name + "</color>" : "") + "!");
        }

        /// <summary>Amount of one roll of a table line, with the progression bonus for stackable materials.</summary>
        private static int Roll(EliteDrop drop)
        {
            int min = Mathf.Max(0, Mathf.Min(drop.Min, drop.Max)), max = Mathf.Max(drop.Min, drop.Max);
            float bonus = max > 1 ? Mathf.Clamp(ProgressionScaler.Loot, 1f, 2f) : 1f;
            return Mathf.RoundToInt(Random.Range(min, max + 1) * bonus);
        }

        /// <summary>Void Hearts dropped by the Void Sovereign: one for every player who was alive for the kill.</summary>
        private static int RaidHearts() { return Mathf.Clamp(GameRefs.LivingPlayers(), 1, 8); }

        private static void DropRaidRewards(Vector3 position)
        {
            Drop(AstralContent.EclipseBlade, 1, position);
            int hearts = RaidHearts();
            for (int i = 0; i < hearts; i++) Drop(AstralContent.VoidHeart, 1, position);
            Drop(AstralContent.AstralCrystal, Random.Range(10, 21), position);
            Drop(AstralContent.VoidiumShard, Random.Range(8, 15), position);
            ServerSend.SendChatMessage(-1, "", "<color=#d68bff>The Void Sovereign has been slain! <color=#ffd24a>Its blade and hearts lie on the ground.");
        }

        /// <summary>Drops a stack next to a point, visible for everyone.</summary>
        public static void Drop(InventoryItem item, int amount, Vector3 position)
        {
            if (item == null || amount <= 0 || ItemManager.Instance == null || !LocalClient.serverOwner) return;
            if (item.id < 0 || !ItemManager.Instance.allItems.ContainsKey(item.id))
            {
                Log.Error("Drop of '" + item.name + "' skipped: the item id " + item.id + " is not registered.");
                return;
            }
            int perStack = Mathf.Max(1, item.max);
            amount = Mathf.Min(amount, perStack * MaxStacksPerDrop);
            Vector2 offset = Random.insideUnitCircle * 1.6f;
            Vector3 spot = position + new Vector3(offset.x, 1.5f, offset.y);
            while (amount > 0)
            {
                int stack = Mathf.Min(amount, perStack);
                int objectId = ItemManager.Instance.GetNextId();
                ItemManager.Instance.DropItemAtPosition(item.id, stack, spot, objectId);
                ServerSend.DropItemAtPosition(item.id, stack, objectId, spot);
                amount -= stack;
                spot += Vector3.up * 0.6f;
            }
        }
    }
}
