using System.Collections.Generic;
using MuckIlkMod.Core;
using MuckIlkMod.Items;
using MuckIlkMod.Systems;
using MuckIlkMod.UI;
using UnityEngine;

namespace MuckIlkMod.Bosses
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
        public static void DropFor(EliteMob elite)
        {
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
                if (item != null) Drop(item, Mathf.RoundToInt(Random.Range(drop.Min, drop.Max + 1) * (drop.Max > 1 ? ProgressionScaler.Loot : 1f)), position);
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

        private static void DropRaidRewards(Vector3 position)
        {
            int players = Mathf.Max(1, GameRefs.LivingPlayers());
            Drop(AstralContent.EclipseBlade, 1, position);
            for (int i = 0; i < players + 1; i++) Drop(AstralContent.VoidHeart, 1, position);
            Drop(AstralContent.AstralCrystal, Random.Range(10, 21), position);
            Drop(AstralContent.VoidiumShard, Random.Range(8, 15), position);
            ServerSend.SendChatMessage(-1, "", "<color=#d68bff>The Void Sovereign has been slain! <color=#ffd24a>Its blade and hearts lie on the ground.");
        }

        /// <summary>Drops a stack next to a point, visible for everyone.</summary>
        public static void Drop(InventoryItem item, int amount, Vector3 position)
        {
            if (item == null || amount <= 0 || ItemManager.Instance == null || !LocalClient.serverOwner) return;
            Vector2 offset = Random.insideUnitCircle * 1.6f;
            Vector3 spot = position + new Vector3(offset.x, 1.5f, offset.y);
            while (amount > 0)
            {
                int stack = Mathf.Min(amount, Mathf.Max(1, item.max));
                int objectId = ItemManager.Instance.GetNextId();
                ItemManager.Instance.DropItemAtPosition(item.id, stack, spot, objectId);
                ServerSend.DropItemAtPosition(item.id, stack, objectId, spot);
                amount -= stack;
                spot += Vector3.up * 0.6f;
            }
        }
    }
}
