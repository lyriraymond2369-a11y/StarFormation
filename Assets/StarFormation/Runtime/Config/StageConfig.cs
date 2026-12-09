using System;
using UnityEngine;

namespace StarFormation.Config
{
    [Serializable]
    public struct EnemyEntry
    {
        public StarSpiritConfig spirit;
        [Min(1)] public int level;
        [Range(1, 6)] public int slot;
    }

    [Serializable]
    public struct RewardEntry
    {
        public string rewardId;
        [Min(1)] public int amount;
    }

    [CreateAssetMenu(menuName = "StarFormation/Config/Stage", fileName = "Stage_")]
    public sealed class StageConfig : ScriptableObject
    {
        [SerializeField] private string id;
        [SerializeField] private string displayName;
        [SerializeField, Range(1, 6)] private int deployLimit = 3;
        [SerializeField] private EnemyEntry[] enemies = Array.Empty<EnemyEntry>();
        [SerializeField, Min(0)] private int recommendedPower;
        [SerializeField] private RewardEntry[] firstClearRewards = Array.Empty<RewardEntry>();
        [SerializeField] private RewardEntry[] repeatRewards = Array.Empty<RewardEntry>();
        [SerializeField] private string unlockNextId;

        public string Id => id;
        public string DisplayName => displayName;
        public int DeployLimit => deployLimit;
        public EnemyEntry[] Enemies => enemies;
        public int RecommendedPower => recommendedPower;
        public RewardEntry[] FirstClearRewards => firstClearRewards;
        public RewardEntry[] RepeatRewards => repeatRewards;
        public string UnlockNextId => unlockNextId;
    }
}
