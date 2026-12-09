using System;
using System.Collections.Generic;
using StarFormation.Config;

namespace StarFormation.Battle
{
    public readonly struct StarChainLink
    {
        public int SlotA { get; }
        public int SlotB { get; }
        public StarChainLink(int slotA, int slotB) { SlotA = slotA; SlotB = slotB; }
    }

    public sealed class StarChainResult
    {
        public IReadOnlyList<StarChainLink> Links { get; }
        public IReadOnlyDictionary<int, int> LinkCounts { get; }
        public IReadOnlyDictionary<int, float> AttackBonuses { get; }
        public StarChainResult(IReadOnlyList<StarChainLink> links, IReadOnlyDictionary<int, int> counts, IReadOnlyDictionary<int, float> bonuses)
        { Links = links; LinkCounts = counts; AttackBonuses = bonuses; }
    }

    public static class StarChainCalculator
    {
        public static StarChainResult Calculate(IReadOnlyDictionary<int, ElementType> occupiedSlots, float baseLinkBonus)
        {
            if (occupiedSlots == null) throw new ArgumentNullException(nameof(occupiedSlots));
            if (baseLinkBonus < 0f) throw new ArgumentOutOfRangeException(nameof(baseLinkBonus));
            var links = new List<StarChainLink>();
            var counts = new Dictionary<int, int>();
            foreach (var pair in occupiedSlots)
            {
                ValidateSlot(pair.Key);
                counts[pair.Key] = 0;
            }
            foreach (var pair in occupiedSlots)
            {
                int right = pair.Key % 3 == 0 ? -1 : pair.Key + 1;
                int down = pair.Key + 3;
                TryAdd(pair.Key, right, pair.Value, occupiedSlots, links, counts);
                TryAdd(pair.Key, down, pair.Value, occupiedSlots, links, counts);
            }
            var bonuses = new Dictionary<int, float>();
            foreach (var pair in counts)
            {
                int linkCount = pair.Value;
                float perLink = linkCount == 0 ? 0f : baseLinkBonus * (1f + 0.5f * (linkCount - 1));
                bonuses[pair.Key] = linkCount * perLink;
            }
            return new StarChainResult(links, counts, bonuses);
        }

        private static void TryAdd(int a, int b, ElementType element, IReadOnlyDictionary<int, ElementType> occupied,
            List<StarChainLink> links, Dictionary<int, int> counts)
        {
            if (b < 1 || b > 6 || !occupied.TryGetValue(b, out ElementType other) || other != element) return;
            links.Add(new StarChainLink(a, b)); counts[a]++; counts[b]++;
        }

        private static void ValidateSlot(int slot)
        { if (slot < 1 || slot > 6) throw new ArgumentOutOfRangeException(nameof(slot), "Slot must be 1-6."); }
    }
}
