using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;

namespace StarGrid.Core.Reward
{
    /// <summary>
    /// 单个战斗节点档位（Battle / Elite / Boss）的奖励权重与保底配置（不可变只读）。
    /// </summary>
    public sealed class NodeRewardTierProfile
    {
        private readonly MapNodeType _nodeType;
        private readonly int _buffChoiceCount;
        private readonly IReadOnlyDictionary<RarityTier, int> _buffRarityWeights;
        private readonly RarityTier? _guaranteedMinBuffRarity;
        private readonly int _relicChoiceCount;
        private readonly bool _guaranteesRelic;
        private readonly IReadOnlyDictionary<RarityTier, int> _relicRarityWeights;
        private readonly RarityTier? _guaranteedMinRelicRarity;
        private readonly IReadOnlyDictionary<RarityTier, int> _recruitRarityWeights;
        private readonly RarityTier? _guaranteedMinRecruitRarity;

        public MapNodeType NodeType => _nodeType;
        public int BuffChoiceCount => _buffChoiceCount;
        public IReadOnlyDictionary<RarityTier, int> BuffRarityWeights => _buffRarityWeights;
        public RarityTier? GuaranteedMinBuffRarity => _guaranteedMinBuffRarity;
        public int RelicChoiceCount => _relicChoiceCount;
        public bool GuaranteesRelic => _guaranteesRelic;
        public IReadOnlyDictionary<RarityTier, int> RelicRarityWeights => _relicRarityWeights;
        public RarityTier? GuaranteedMinRelicRarity => _guaranteedMinRelicRarity;
        public IReadOnlyDictionary<RarityTier, int> RecruitRarityWeights => _recruitRarityWeights;
        public RarityTier? GuaranteedMinRecruitRarity => _guaranteedMinRecruitRarity;

        public NodeRewardTierProfile(
            MapNodeType nodeType,
            int buffChoiceCount,
            IReadOnlyDictionary<RarityTier, int> buffRarityWeights,
            RarityTier? guaranteedMinBuffRarity,
            int relicChoiceCount,
            bool guaranteesRelic,
            IReadOnlyDictionary<RarityTier, int> relicRarityWeights,
            IReadOnlyDictionary<RarityTier, int> recruitRarityWeights,
            RarityTier? guaranteedMinRecruitRarity = null,
            RarityTier? guaranteedMinRelicRarity = null)
        {
            if (buffChoiceCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(buffChoiceCount), "BuffChoiceCount cannot be negative.");
            }

            if (relicChoiceCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(relicChoiceCount), "RelicChoiceCount cannot be negative.");
            }

            if (guaranteesRelic && relicChoiceCount <= 0)
            {
                throw new ArgumentException("RelicChoiceCount must be positive when GuaranteesRelic is true.", nameof(relicChoiceCount));
            }

            if (guaranteedMinBuffRarity.HasValue)
            {
                RarityTierUtility.Validate(guaranteedMinBuffRarity.Value, nameof(guaranteedMinBuffRarity));
            }

            if (guaranteedMinRecruitRarity.HasValue)
            {
                RarityTierUtility.Validate(guaranteedMinRecruitRarity.Value, nameof(guaranteedMinRecruitRarity));
            }

            if (guaranteedMinRelicRarity.HasValue)
            {
                RarityTierUtility.Validate(guaranteedMinRelicRarity.Value, nameof(guaranteedMinRelicRarity));
            }

            _nodeType = nodeType;
            _buffChoiceCount = buffChoiceCount;
            _buffRarityWeights = CopyAndValidateWeights(buffRarityWeights, nameof(buffRarityWeights));
            _guaranteedMinBuffRarity = guaranteedMinBuffRarity;
            _relicChoiceCount = relicChoiceCount;
            _guaranteesRelic = guaranteesRelic;
            _relicRarityWeights = CopyAndValidateWeights(relicRarityWeights, nameof(relicRarityWeights));
            _guaranteedMinRelicRarity = guaranteedMinRelicRarity;
            _recruitRarityWeights = CopyAndValidateWeights(recruitRarityWeights, nameof(recruitRarityWeights));
            _guaranteedMinRecruitRarity = guaranteedMinRecruitRarity;
        }

        private static IReadOnlyDictionary<RarityTier, int> CopyAndValidateWeights(
            IReadOnlyDictionary<RarityTier, int> weights,
            string paramName)
        {
            if (weights == null)
            {
                throw new ArgumentNullException(paramName);
            }

            var copy = new Dictionary<RarityTier, int>(3);
            foreach (KeyValuePair<RarityTier, int> kvp in weights)
            {
                RarityTierUtility.Validate(kvp.Key, paramName);
                if (kvp.Value < 0)
                {
                    throw new ArgumentOutOfRangeException(paramName, kvp.Value, $"Weight for {kvp.Key} cannot be negative.");
                }

                copy[kvp.Key] = kvp.Value;
            }

            return new ReadOnlyDictionary<RarityTier, int>(copy);
        }
    }

    /// <summary>
    /// 节点战斗胜利后的结构化奖励包（不可变只读）：
    /// 包含按节点档位抽取的 Buff 候选、遗物候选/必得遗物与可选援军候选。
    /// </summary>
    public sealed class NodeRewardBundle
    {
        private readonly MapNodeType _nodeType;
        private readonly IReadOnlyList<BuffDefinition> _buffChoices;
        private readonly IReadOnlyList<RelicDefinition> _relicChoices;
        private readonly RelicDefinition _guaranteedRelic;
        private readonly UnitTemplate _recruitCandidate;

        public MapNodeType NodeType => _nodeType;
        public IReadOnlyList<BuffDefinition> BuffChoices => _buffChoices;
        public IReadOnlyList<RelicDefinition> RelicChoices => _relicChoices;

        /// <summary>Boss 节点必得遗物（无剩余未持有遗物或非必得档位时为 null）。</summary>
        public RelicDefinition GuaranteedRelic => _guaranteedRelic;

        /// <summary>可选援军候选（全员已持有或未提供角色池时为 null）。</summary>
        public UnitTemplate RecruitCandidate => _recruitCandidate;

        /// <summary>当前奖励包是否包含至少 1 件遗物（必得或候选）。</summary>
        public bool HasRelicReward => _guaranteedRelic != null || _relicChoices.Count > 0;

        public NodeRewardBundle(
            MapNodeType nodeType,
            IReadOnlyList<BuffDefinition> buffChoices,
            IReadOnlyList<RelicDefinition> relicChoices = null,
            RelicDefinition guaranteedRelic = null,
            UnitTemplate recruitCandidate = null)
        {
            _nodeType = nodeType;
            _buffChoices = buffChoices != null ? CopyList(buffChoices) : Array.Empty<BuffDefinition>();
            _relicChoices = relicChoices != null ? CopyList(relicChoices) : Array.Empty<RelicDefinition>();
            _guaranteedRelic = guaranteedRelic;
            _recruitCandidate = recruitCandidate;
        }

        private static IReadOnlyList<T> CopyList<T>(IReadOnlyList<T> source)
        {
            if (source.Count == 0)
            {
                return Array.Empty<T>();
            }

            var arr = new T[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                arr[i] = source[i];
            }

            return Array.AsReadOnly(arr);
        }
    }

    /// <summary>
    /// 节点分档奖励解析器（零 UnityEngine 依赖）：
    /// 按 Battle / Elite / Boss 区分 Buff 星级权重、最低星级保底、遗物奖励与援军星级权重。
    /// </summary>
    public sealed class RewardPoolResolver
    {
        private readonly RelicCatalog _relicCatalog;
        private readonly IReadOnlyDictionary<MapNodeType, NodeRewardTierProfile> _profiles;

        public RelicCatalog RelicCatalog => _relicCatalog;

        public RewardPoolResolver(
            RelicCatalog relicCatalog = null,
            IReadOnlyDictionary<MapNodeType, NodeRewardTierProfile> customProfiles = null)
        {
            _relicCatalog = relicCatalog ?? RelicCatalog.Default;
            _profiles = customProfiles != null
                ? BuildCustomProfiles(customProfiles)
                : CreateDefaultProfiles();
        }

        /// <summary>创建默认三档（Battle / Elite / Boss）只读奖励权重配置。</summary>
        public static IReadOnlyDictionary<MapNodeType, NodeRewardTierProfile> CreateDefaultProfiles()
        {
            var map = new Dictionary<MapNodeType, NodeRewardTierProfile>
            {
                [MapNodeType.Battle] = new NodeRewardTierProfile(
                    nodeType: MapNodeType.Battle,
                    buffChoiceCount: 3,
                    buffRarityWeights: new Dictionary<RarityTier, int>
                    {
                        [RarityTier.OneStar] = 65,
                        [RarityTier.TwoStar] = 30,
                        [RarityTier.ThreeStar] = 5
                    },
                    guaranteedMinBuffRarity: null,
                    relicChoiceCount: 0,
                    guaranteesRelic: false,
                    relicRarityWeights: new Dictionary<RarityTier, int>
                    {
                        [RarityTier.OneStar] = 80,
                        [RarityTier.TwoStar] = 20,
                        [RarityTier.ThreeStar] = 0
                    },
                    recruitRarityWeights: new Dictionary<RarityTier, int>
                    {
                        [RarityTier.OneStar] = 65,
                        [RarityTier.TwoStar] = 30,
                        [RarityTier.ThreeStar] = 5
                    },
                    guaranteedMinRecruitRarity: null),

                [MapNodeType.Elite] = new NodeRewardTierProfile(
                    nodeType: MapNodeType.Elite,
                    buffChoiceCount: 3,
                    buffRarityWeights: new Dictionary<RarityTier, int>
                    {
                        [RarityTier.OneStar] = 20,
                        [RarityTier.TwoStar] = 55,
                        [RarityTier.ThreeStar] = 25
                    },
                    guaranteedMinBuffRarity: RarityTier.TwoStar,
                    relicChoiceCount: 1,
                    guaranteesRelic: false,
                    relicRarityWeights: new Dictionary<RarityTier, int>
                    {
                        [RarityTier.OneStar] = 45,
                        [RarityTier.TwoStar] = 55,
                        [RarityTier.ThreeStar] = 0
                    },
                    recruitRarityWeights: new Dictionary<RarityTier, int>
                    {
                        [RarityTier.OneStar] = 15,
                        [RarityTier.TwoStar] = 55,
                        [RarityTier.ThreeStar] = 30
                    },
                    guaranteedMinRecruitRarity: RarityTier.TwoStar),

                [MapNodeType.Boss] = new NodeRewardTierProfile(
                    nodeType: MapNodeType.Boss,
                    buffChoiceCount: 3,
                    buffRarityWeights: new Dictionary<RarityTier, int>
                    {
                        [RarityTier.OneStar] = 0,
                        [RarityTier.TwoStar] = 40,
                        [RarityTier.ThreeStar] = 60
                    },
                    guaranteedMinBuffRarity: RarityTier.ThreeStar,
                    relicChoiceCount: 1,
                    guaranteesRelic: true,
                    relicRarityWeights: new Dictionary<RarityTier, int>
                    {
                        [RarityTier.OneStar] = 0,
                        [RarityTier.TwoStar] = 35,
                        [RarityTier.ThreeStar] = 65
                    },
                    recruitRarityWeights: new Dictionary<RarityTier, int>
                    {
                        [RarityTier.OneStar] = 0,
                        [RarityTier.TwoStar] = 35,
                        [RarityTier.ThreeStar] = 65
                    },
                    guaranteedMinRecruitRarity: RarityTier.ThreeStar)
            };

            return new ReadOnlyDictionary<MapNodeType, NodeRewardTierProfile>(map);
        }

        /// <summary>获取指定节点类型对应的奖励档位配置（Reward 复用 Elite 档位，其余非战斗节点回退至 Battle 档位）。</summary>
        public NodeRewardTierProfile GetTierProfile(MapNodeType nodeType)
        {
            if (_profiles.TryGetValue(nodeType, out NodeRewardTierProfile profile))
            {
                return profile;
            }

            if (nodeType == MapNodeType.Reward
                && _profiles.TryGetValue(MapNodeType.Elite, out NodeRewardTierProfile eliteProfile))
            {
                return eliteProfile;
            }

            return _profiles[MapNodeType.Battle];
        }

        /// <summary>
        /// 按节点类型解析结构化奖励方案（Buff 候选 + 遗物候选/必得遗物 + 可选未持有援军），全程使用注入的 IRandomSource。
        /// </summary>
        public NodeRewardBundle ResolveRewards(
            MapNodeType nodeType,
            BuffSystem buffSystem,
            IRandomSource random,
            IEnumerable<string> ownedRelicIds = null,
            IReadOnlyList<UnitTemplate> allPlayerTemplates = null,
            IEnumerable<string> ownedUnitIds = null)
        {
            if (buffSystem == null)
            {
                throw new ArgumentNullException(nameof(buffSystem));
            }

            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            NodeRewardTierProfile profile = GetTierProfile(nodeType);

            IReadOnlyList<BuffDefinition> buffChoices = buffSystem.RollChoicesByWeights(
                profile.BuffChoiceCount,
                profile.BuffRarityWeights,
                profile.GuaranteedMinBuffRarity,
                randomOverride: random);

            IReadOnlyList<RelicDefinition> relicChoices = RollRelicChoices(profile, ownedRelicIds, random);
            RelicDefinition guaranteedRelic = profile.GuaranteesRelic && relicChoices.Count > 0
                ? relicChoices[0]
                : null;

            UnitTemplate recruitCandidate = allPlayerTemplates != null && allPlayerTemplates.Count > 0
                ? RollRecruitCandidate(nodeType, allPlayerTemplates, ownedUnitIds, random)
                : null;

            return new NodeRewardBundle(
                nodeType: nodeType,
                buffChoices: buffChoices,
                relicChoices: relicChoices,
                guaranteedRelic: guaranteedRelic,
                recruitCandidate: recruitCandidate);
        }

        /// <summary>
        /// 计算叠加保底连续未出遗物次数与队伍额外加成后的有效遗物掉落概率（钳制在 [0.0, 1.0]）。
        /// 连续未出遗物达到 <paramref name="pityGuaranteedStreak"/> 时保底必出（1.0）。
        /// </summary>
        public static double ComputeEffectiveRelicChance(
            double baseChance,
            int noRelicStreakCount,
            double bonusChance = 0.0,
            double pityBonusPerStreak = 0.15,
            int pityGuaranteedStreak = 3)
        {
            if (pityGuaranteedStreak > 0 && noRelicStreakCount >= pityGuaranteedStreak)
            {
                return 1.0;
            }

            double clampedBase = double.IsNaN(baseChance) || double.IsInfinity(baseChance) ? 0.0 : Math.Max(0.0, baseChance);
            double clampedBonus = double.IsNaN(bonusChance) || double.IsInfinity(bonusChance) ? 0.0 : Math.Max(0.0, bonusChance);
            double streakBonus = noRelicStreakCount > 0 && pityBonusPerStreak > 0.0
                ? noRelicStreakCount * pityBonusPerStreak
                : 0.0;

            return Math.Min(1.0, clampedBase + clampedBonus + streakBonus);
        }

        /// <summary>
        /// T49 增强奖励解析：支持近期 Buff 防重复排除池（<paramref name="recentOfferedBuffIds"/>）
        /// 与遗物保底概率权重（连续未出遗物递增并在阈值保底必出）。
        /// </summary>
        public NodeRewardBundle ResolveRewardsWithAntiRepeatAndPity(
            MapNodeType nodeType,
            BuffSystem buffSystem,
            IRandomSource random,
            IEnumerable<string> ownedRelicIds = null,
            IReadOnlyList<UnitTemplate> allPlayerTemplates = null,
            IEnumerable<string> ownedUnitIds = null,
            IEnumerable<string> recentOfferedBuffIds = null,
            double baseRelicChance = 0.35,
            int noRelicStreakCount = 0,
            double bonusRelicChance = 0.0,
            int pityGuaranteedStreak = 3)
        {
            if (buffSystem == null)
            {
                throw new ArgumentNullException(nameof(buffSystem));
            }

            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            NodeRewardTierProfile profile = GetTierProfile(nodeType);

            IReadOnlyList<BuffDefinition> buffChoices = buffSystem.RollChoicesByWeights(
                profile.BuffChoiceCount,
                profile.BuffRarityWeights,
                profile.GuaranteedMinBuffRarity,
                randomOverride: random,
                excludedBuffIds: recentOfferedBuffIds);

            IReadOnlyList<RelicDefinition> relicChoices = Array.Empty<RelicDefinition>();
            RelicDefinition guaranteedRelic = null;

            double effectiveRelicChance = profile.GuaranteesRelic
                ? 1.0
                : ComputeEffectiveRelicChance(
                    baseRelicChance,
                    noRelicStreakCount,
                    bonusRelicChance,
                    pityBonusPerStreak: 0.15,
                    pityGuaranteedStreak: pityGuaranteedStreak);

            bool shouldRollRelic = profile.GuaranteesRelic
                || effectiveRelicChance >= 1.0
                || (effectiveRelicChance > 0.0 && (random.NextInclusive(0, 9999) / 10000.0) < effectiveRelicChance);

            if (shouldRollRelic)
            {
                int rollCount = Math.Max(1, profile.RelicChoiceCount);
                relicChoices = RollRelicChoices(profile, ownedRelicIds, random, relicCountOverride: rollCount);
                if (relicChoices.Count > 0 && (profile.GuaranteesRelic || effectiveRelicChance >= 1.0))
                {
                    guaranteedRelic = relicChoices[0];
                }
            }

            UnitTemplate recruitCandidate = allPlayerTemplates != null && allPlayerTemplates.Count > 0
                ? RollRecruitCandidate(nodeType, allPlayerTemplates, ownedUnitIds, random)
                : null;

            return new NodeRewardBundle(
                nodeType: nodeType,
                buffChoices: buffChoices,
                relicChoices: relicChoices,
                guaranteedRelic: guaranteedRelic,
                recruitCandidate: recruitCandidate);
        }

        /// <summary>
        /// 从尚未持有的我方角色池中按当前节点奖励档位（星级权重与可选保底）随机抽取 1 名援军。
        /// T61 全渠道硬收口：仅限战斗节点（Battle / Elite / Boss）战后结算抽样；
        /// 普通 Reward / Shop / Rest / Event 渠道一律经由 <see cref="CharacterAcquisitionGuard"/> 拦截并返回 null。
        /// </summary>
        public UnitTemplate RollRecruitCandidate(
            MapNodeType nodeType,
            IReadOnlyList<UnitTemplate> allPlayerTemplates,
            IEnumerable<string> ownedUnitIds,
            IRandomSource random)
        {
            if (allPlayerTemplates == null)
            {
                throw new ArgumentNullException(nameof(allPlayerTemplates));
            }

            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            if (nodeType != MapNodeType.Battle
                && nodeType != MapNodeType.Elite
                && nodeType != MapNodeType.Boss)
            {
                CharacterAcquisitionContext blockedContext = nodeType == MapNodeType.Shop
                    ? CharacterAcquisitionContext.ForShop()
                    : (nodeType == MapNodeType.Rest
                        ? CharacterAcquisitionContext.ForRest()
                        : (nodeType == MapNodeType.Event
                            ? CharacterAcquisitionContext.ForEvent(null)
                            : CharacterAcquisitionContext.ForReward()));
                CharacterAcquisitionGuard.Evaluate(blockedContext);
                return null;
            }

            var ownedSet = new HashSet<string>(StringComparer.Ordinal);
            if (ownedUnitIds != null)
            {
                foreach (string id in ownedUnitIds)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        ownedSet.Add(id.Trim());
                    }
                }
            }

            var unowned = new List<UnitTemplate>(allPlayerTemplates.Count);
            for (int i = 0; i < allPlayerTemplates.Count; i++)
            {
                UnitTemplate candidate = allPlayerTemplates[i];
                if (candidate != null && !ownedSet.Contains(candidate.UnitId))
                {
                    unowned.Add(candidate);
                }
            }

            if (unowned.Count == 0)
            {
                return null;
            }

            NodeRewardTierProfile profile = GetTierProfile(nodeType);
            List<UnitTemplate> eligible = unowned;

            if (profile.GuaranteedMinRecruitRarity.HasValue)
            {
                var highRarity = new List<UnitTemplate>(unowned.Count);
                for (int i = 0; i < unowned.Count; i++)
                {
                    if (unowned[i].Rarity >= profile.GuaranteedMinRecruitRarity.Value)
                    {
                        highRarity.Add(unowned[i]);
                    }
                }

                if (highRarity.Count > 0)
                {
                    eligible = highRarity;
                }
            }

            return PickOneByRarityWeights(eligible, u => u.Rarity, profile.RecruitRarityWeights, random);
        }

        private IReadOnlyList<RelicDefinition> RollRelicChoices(
            NodeRewardTierProfile profile,
            IEnumerable<string> ownedRelicIds,
            IRandomSource random,
            int? relicCountOverride = null)
        {
            int requestedCount = relicCountOverride ?? profile.RelicChoiceCount;
            if (requestedCount <= 0)
            {
                return Array.Empty<RelicDefinition>();
            }

            IReadOnlyList<RelicDefinition> unownedReadOnly = _relicCatalog.GetUnowned(ownedRelicIds);
            if (unownedReadOnly.Count == 0)
            {
                return Array.Empty<RelicDefinition>();
            }

            // 严格 3 星隔离 + Boss 专属遗物隔离 + EventOnly 事件遗物隔离：
            // 1) 当该节点档位配置 ThreeStar 权重为 0（如 Battle / Elite / Reward）时，即使 1~2 星池抽空也禁止泄漏 3 星遗物；
            // 2) 标记 bossOnly: true 的主线遗物（如星盘·碎片 / 星盘）严禁进入非 Boss 常规奖励池；
            // 3) 标记 eventOnly: true 的事件专属遗物（如纯负面【虚无】诅咒遗物）严禁进入任何常规战斗/精英/Boss/奖励随机池。
            bool allowThreeStar = profile.RelicRarityWeights.TryGetValue(RarityTier.ThreeStar, out int threeStarWeight)
                && threeStarWeight > 0;
            bool allowBossOnly = profile.NodeType == MapNodeType.Boss;

            var available = new List<RelicDefinition>(unownedReadOnly.Count);
            for (int i = 0; i < unownedReadOnly.Count; i++)
            {
                RelicDefinition relic = unownedReadOnly[i];
                if (relic.EventOnly || relic.EasterEggOnly)
                {
                    continue;
                }

                if (!allowThreeStar && relic.Rarity == RarityTier.ThreeStar)
                {
                    continue;
                }

                if (!allowBossOnly && relic.BossOnly)
                {
                    continue;
                }

                available.Add(relic);
            }

            if (available.Count == 0)
            {
                return Array.Empty<RelicDefinition>();
            }

            int targetCount = Math.Min(requestedCount, available.Count);
            var picked = new RelicDefinition[targetCount];
            for (int i = 0; i < targetCount; i++)
            {
                List<RelicDefinition> candidatePool = available;
                if (profile.GuaranteedMinRelicRarity.HasValue)
                {
                    var minMatched = new List<RelicDefinition>(available.Count);
                    for (int j = 0; j < available.Count; j++)
                    {
                        if (available[j].Rarity >= profile.GuaranteedMinRelicRarity.Value)
                        {
                            minMatched.Add(available[j]);
                        }
                    }

                    if (minMatched.Count > 0)
                    {
                        candidatePool = minMatched;
                    }
                }

                RelicDefinition chosen = PickRelicByRarityWeights(
                    candidatePool,
                    profile.RelicRarityWeights,
                    random);
                picked[i] = chosen;
                available.Remove(chosen);
            }

            return Array.AsReadOnly(picked);
        }

        private static RelicDefinition PickRelicByRarityWeights(
            List<RelicDefinition> candidates,
            IReadOnlyDictionary<RarityTier, int> weights,
            IRandomSource random)
        {
            var tiers = new List<RarityTier>(3);
            var tierWeights = new List<int>(3);
            int totalWeight = 0;

            RarityTier[] orderedTiers = { RarityTier.OneStar, RarityTier.TwoStar, RarityTier.ThreeStar };
            for (int t = 0; t < orderedTiers.Length; t++)
            {
                RarityTier tier = orderedTiers[t];
                bool hasTierItem = false;
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (candidates[i].Rarity == tier)
                    {
                        hasTierItem = true;
                        break;
                    }
                }

                if (!hasTierItem)
                {
                    continue;
                }

                int weight = weights.TryGetValue(tier, out int configured) ? configured : 0;
                if (weight > 0)
                {
                    tiers.Add(tier);
                    tierWeights.Add(weight);
                    totalWeight += weight;
                }
            }

            if (totalWeight <= 0)
            {
                // 平滑降级（如 Boss 池 3★ 与 2★ 均已持有时平滑降级到 1★，优先高星向下回退）
                RarityTier[] descending = { RarityTier.ThreeStar, RarityTier.TwoStar, RarityTier.OneStar };
                for (int d = 0; d < descending.Length; d++)
                {
                    var tierPool = new List<RelicDefinition>();
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (candidates[i].Rarity == descending[d])
                        {
                            tierPool.Add(candidates[i]);
                        }
                    }

                    if (tierPool.Count > 0)
                    {
                        return tierPool[random.NextInclusive(0, tierPool.Count - 1)];
                    }
                }

                return candidates[random.NextInclusive(0, candidates.Count - 1)];
            }

            int roll = random.NextInclusive(1, totalWeight);
            int cumulative = 0;
            RarityTier selectedTier = tiers[tiers.Count - 1];
            for (int i = 0; i < tiers.Count; i++)
            {
                cumulative += tierWeights[i];
                if (roll <= cumulative)
                {
                    selectedTier = tiers[i];
                    break;
                }
            }

            var matching = new List<RelicDefinition>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Rarity == selectedTier)
                {
                    matching.Add(candidates[i]);
                }
            }

            return matching[random.NextInclusive(0, matching.Count - 1)];
        }

        private static T PickOneByRarityWeights<T>(
            List<T> candidates,
            Func<T, RarityTier> raritySelector,
            IReadOnlyDictionary<RarityTier, int> weights,
            IRandomSource random)
        {
            var tiers = new List<RarityTier>(3);
            var tierWeights = new List<int>(3);
            int totalWeight = 0;

            RarityTier[] orderedTiers = { RarityTier.OneStar, RarityTier.TwoStar, RarityTier.ThreeStar };
            for (int t = 0; t < orderedTiers.Length; t++)
            {
                RarityTier tier = orderedTiers[t];
                bool hasTierItem = false;
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (raritySelector(candidates[i]) == tier)
                    {
                        hasTierItem = true;
                        break;
                    }
                }

                if (!hasTierItem)
                {
                    continue;
                }

                int weight = weights.TryGetValue(tier, out int configured) ? configured : 0;
                if (weight > 0)
                {
                    tiers.Add(tier);
                    tierWeights.Add(weight);
                    totalWeight += weight;
                }
            }

            if (totalWeight <= 0)
            {
                int fallbackIndex = random.NextInclusive(0, candidates.Count - 1);
                return candidates[fallbackIndex];
            }

            int roll = random.NextInclusive(1, totalWeight);
            int cumulative = 0;
            RarityTier selectedTier = tiers[tiers.Count - 1];
            for (int i = 0; i < tiers.Count; i++)
            {
                cumulative += tierWeights[i];
                if (roll <= cumulative)
                {
                    selectedTier = tiers[i];
                    break;
                }
            }

            var matching = new List<T>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                if (raritySelector(candidates[i]) == selectedTier)
                {
                    matching.Add(candidates[i]);
                }
            }

            int pickIndex = random.NextInclusive(0, matching.Count - 1);
            return matching[pickIndex];
        }

        private static IReadOnlyDictionary<MapNodeType, NodeRewardTierProfile> BuildCustomProfiles(
            IReadOnlyDictionary<MapNodeType, NodeRewardTierProfile> customProfiles)
        {
            var merged = new Dictionary<MapNodeType, NodeRewardTierProfile>();
            IReadOnlyDictionary<MapNodeType, NodeRewardTierProfile> defaults = CreateDefaultProfiles();
            foreach (KeyValuePair<MapNodeType, NodeRewardTierProfile> kvp in defaults)
            {
                merged[kvp.Key] = kvp.Value;
            }

            foreach (KeyValuePair<MapNodeType, NodeRewardTierProfile> kvp in customProfiles)
            {
                if (kvp.Value == null)
                {
                    throw new ArgumentException($"Tier profile for {kvp.Key} cannot be null.", nameof(customProfiles));
                }

                merged[kvp.Key] = kvp.Value;
            }

            return new ReadOnlyDictionary<MapNodeType, NodeRewardTierProfile>(merged);
        }
    }

    /// <summary>
    /// 奖励房间放弃祝福/遗物时的通用保底换取类型。
    /// </summary>
    public enum RewardFallbackOptionKind
    {
        Currency = 0,
        HealPercent = 1
    }

    /// <summary>
    /// 放弃奖励换取资源/恢复的执行结果快照（不可变只读）。
    /// </summary>
    public sealed class RewardFallbackResult
    {
        public RewardFallbackOptionKind Kind { get; }
        public int GrantedCurrency { get; }
        public int TotalHealed { get; }
        public string Summary { get; }

        public RewardFallbackResult(
            RewardFallbackOptionKind kind,
            int grantedCurrency,
            int totalHealed,
            string summary)
        {
            Kind = kind;
            GrantedCurrency = grantedCurrency;
            TotalHealed = totalHealed;
            Summary = summary ?? string.Empty;
        }
    }

    /// <summary>
    /// T49 奖励房间“放弃奖励换取资源/恢复”通用保底结算器（纯 C#，复用 <see cref="CombatEffectExecutor"/>）。
    /// </summary>
    public static class RewardFallbackService
    {
        public const int DefaultFallbackCurrency = 35;
        public const double DefaultFallbackHealPercent = 0.25;

        public static RewardFallbackResult ApplyFallback(
            RewardFallbackOptionKind kind,
            IReadOnlyList<ICharacterBase> partyUnits,
            ref int currency,
            int fallbackCurrencyAmount = DefaultFallbackCurrency,
            double fallbackHealPercent = DefaultFallbackHealPercent)
        {
            if (kind == RewardFallbackOptionKind.Currency)
            {
                int gained = Math.Max(0, fallbackCurrencyAmount);
                currency = Math.Max(0, currency + gained);
                return new RewardFallbackResult(
                    kind,
                    grantedCurrency: gained,
                    totalHealed: 0,
                    summary: $"放弃奖励，回收 +{gained} 星尘货币（当前 {currency}）。");
            }

            int totalHealed = 0;
            if (partyUnits != null)
            {
                for (int i = 0; i < partyUnits.Count; i++)
                {
                    ICharacterBase unit = partyUnits[i];
                    if (unit != null && unit.IsAlive)
                    {
                        totalHealed += CombatEffectExecutor.HealUnitByMaxHpPercent(unit, fallbackHealPercent);
                    }
                }
            }

            int pct = (int)Math.Round(CombatEffectExecutor.NormalizePercentRatio(fallbackHealPercent) * 100.0, MidpointRounding.AwayFromZero);
            return new RewardFallbackResult(
                kind,
                grantedCurrency: 0,
                totalHealed: totalHealed,
                summary: $"放弃奖励，为存活编队恢复 {pct}% 生命（共回复 {totalHealed} HP）。");
        }
    }
}
