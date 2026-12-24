using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StarGrid.Core.Map
{
    /// <summary>
    /// 每层 2–3 选 1 下一关选项生成配置（不可变值对象，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class NextNodeChoiceConfig
    {
        public const int MinSupportedLayers = 2;
        public const int DefaultTotalLayers = 6;
        public const int DefaultMinChoicesPerStep = 2;
        public const int DefaultMaxChoicesPerStep = 3;
        public const int MaxSupportedDistinctTypes = 6;
        public const int DefaultSeed = 20260401;

        public const int DefaultBattleWeight = 35;
        public const int DefaultEliteWeight = 15;
        public const int DefaultEventWeight = 18;
        public const int DefaultRewardWeight = 15;
        public const int DefaultShopWeight = 9;
        public const int DefaultRestWeight = 8;

        public static NextNodeChoiceConfig Default { get; } = new NextNodeChoiceConfig();

        private readonly int _totalLayers;
        private readonly int _minChoicesPerStep;
        private readonly int _maxChoicesPerStep;
        private readonly int _seed;
        private readonly int _battleWeight;
        private readonly int _eliteWeight;
        private readonly int _eventWeight;
        private readonly int _rewardWeight;
        private readonly int _shopWeight;
        private readonly int _restWeight;
        private readonly bool _guaranteeEventAndRewardBeforeBoss;
        private readonly bool _ensureCombatOption;
        private readonly bool _forbidConsecutiveElite;
        private readonly bool _forbidConsecutiveShop;
        private readonly IReadOnlyDictionary<MapNodeType, int> _typeWeights;

        public int TotalLayers => _totalLayers;
        public int MinChoicesPerStep => _minChoicesPerStep;
        public int MaxChoicesPerStep => _maxChoicesPerStep;
        public int Seed => _seed;
        public int BattleWeight => _battleWeight;
        public int EliteWeight => _eliteWeight;
        public int EventWeight => _eventWeight;
        public int RewardWeight => _rewardWeight;
        public int ShopWeight => _shopWeight;
        public int RestWeight => _restWeight;
        public bool GuaranteeEventAndRewardBeforeBoss => _guaranteeEventAndRewardBeforeBoss;
        public bool EnsureCombatOption => _ensureCombatOption;
        public bool ForbidConsecutiveElite => _forbidConsecutiveElite;
        public bool ForbidConsecutiveShop => _forbidConsecutiveShop;
        public IReadOnlyDictionary<MapNodeType, int> TypeWeights => _typeWeights;

        public NextNodeChoiceConfig(
            int totalLayers = DefaultTotalLayers,
            int minChoicesPerStep = DefaultMinChoicesPerStep,
            int maxChoicesPerStep = DefaultMaxChoicesPerStep,
            int seed = DefaultSeed,
            int battleWeight = DefaultBattleWeight,
            int eliteWeight = DefaultEliteWeight,
            int eventWeight = DefaultEventWeight,
            int rewardWeight = DefaultRewardWeight,
            int shopWeight = DefaultShopWeight,
            int restWeight = DefaultRestWeight,
            bool guaranteeEventAndRewardBeforeBoss = true,
            bool ensureCombatOption = true,
            bool forbidConsecutiveElite = true,
            bool forbidConsecutiveShop = true)
        {
            if (totalLayers < MinSupportedLayers)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(totalLayers),
                    totalLayers,
                    $"TotalLayers must be >= {MinSupportedLayers}.");
            }

            if (minChoicesPerStep < 1 || minChoicesPerStep > MaxSupportedDistinctTypes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(minChoicesPerStep),
                    minChoicesPerStep,
                    $"MinChoicesPerStep must be in [1, {MaxSupportedDistinctTypes}].");
            }

            if (maxChoicesPerStep < minChoicesPerStep || maxChoicesPerStep > MaxSupportedDistinctTypes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxChoicesPerStep),
                    maxChoicesPerStep,
                    $"MaxChoicesPerStep must be in [{minChoicesPerStep}, {MaxSupportedDistinctTypes}].");
            }

            ValidateWeight(battleWeight, nameof(battleWeight));
            ValidateWeight(eliteWeight, nameof(eliteWeight));
            ValidateWeight(eventWeight, nameof(eventWeight));
            ValidateWeight(rewardWeight, nameof(rewardWeight));
            ValidateWeight(shopWeight, nameof(shopWeight));
            ValidateWeight(restWeight, nameof(restWeight));

            long totalWeight = (long)battleWeight
                + eliteWeight
                + eventWeight
                + rewardWeight
                + shopWeight
                + restWeight;
            if (totalWeight <= 0)
            {
                throw new ArgumentException("At least one node type weight must be positive.");
            }

            _totalLayers = totalLayers;
            _minChoicesPerStep = minChoicesPerStep;
            _maxChoicesPerStep = maxChoicesPerStep;
            _seed = seed;
            _battleWeight = battleWeight;
            _eliteWeight = eliteWeight;
            _eventWeight = eventWeight;
            _rewardWeight = rewardWeight;
            _shopWeight = shopWeight;
            _restWeight = restWeight;
            _guaranteeEventAndRewardBeforeBoss = guaranteeEventAndRewardBeforeBoss;
            _ensureCombatOption = ensureCombatOption;
            _forbidConsecutiveElite = forbidConsecutiveElite;
            _forbidConsecutiveShop = forbidConsecutiveShop;

            var weights = new Dictionary<MapNodeType, int>(6)
            {
                [MapNodeType.Battle] = battleWeight,
                [MapNodeType.Elite] = eliteWeight,
                [MapNodeType.Event] = eventWeight,
                [MapNodeType.Reward] = rewardWeight,
                [MapNodeType.Shop] = shopWeight,
                [MapNodeType.Rest] = restWeight
            };
            _typeWeights = new ReadOnlyDictionary<MapNodeType, int>(weights);
        }

        /// <summary>返回仅替换 Seed 的新不可变配置实例。</summary>
        public NextNodeChoiceConfig WithSeed(int newSeed)
        {
            return new NextNodeChoiceConfig(
                totalLayers: _totalLayers,
                minChoicesPerStep: _minChoicesPerStep,
                maxChoicesPerStep: _maxChoicesPerStep,
                seed: newSeed,
                battleWeight: _battleWeight,
                eliteWeight: _eliteWeight,
                eventWeight: _eventWeight,
                rewardWeight: _rewardWeight,
                shopWeight: _shopWeight,
                restWeight: _restWeight,
                guaranteeEventAndRewardBeforeBoss: _guaranteeEventAndRewardBeforeBoss,
                ensureCombatOption: _ensureCombatOption,
                forbidConsecutiveElite: _forbidConsecutiveElite,
                forbidConsecutiveShop: _forbidConsecutiveShop);
        }

        private static void ValidateWeight(int weight, string paramName)
        {
            if (weight < 0)
            {
                throw new ArgumentOutOfRangeException(paramName, weight, "Node type weight must be >= 0.");
            }
        }
    }

    /// <summary>
    /// 每层选关推进状态的不可变只读快照（零 UnityEngine 依赖）。
    /// </summary>
    public sealed class RunStepState
    {
        private readonly int _totalLayers;
        private readonly int _currentLayerIndex;
        private readonly int _nextLayerIndex;
        private readonly MapNodeData _currentNode;
        private readonly bool _isNodeInProgress;
        private readonly bool _isRunCompleted;
        private readonly bool _hasVisitedEvent;
        private readonly bool _hasVisitedReward;
        private readonly bool _hasOfferedEvent;
        private readonly bool _hasOfferedReward;
        private readonly int _eventVisitedCount;
        private readonly int _rewardVisitedCount;
        private readonly int _eventOfferedCount;
        private readonly int _rewardOfferedCount;
        private readonly IReadOnlyList<MapNodeData> _currentChoices;
        private readonly IReadOnlyList<MapNodeData> _clearedNodes;

        public int TotalLayers => _totalLayers;
        public int CurrentLayerIndex => _currentLayerIndex;
        public int NextLayerIndex => _nextLayerIndex;
        public MapNodeData CurrentNode => _currentNode;
        public bool IsNodeInProgress => _isNodeInProgress;
        public bool IsRunCompleted => _isRunCompleted;
        public bool HasVisitedEvent => _hasVisitedEvent;
        public bool HasVisitedReward => _hasVisitedReward;
        public bool HasOfferedEvent => _hasOfferedEvent;
        public bool HasOfferedReward => _hasOfferedReward;
        public int EventVisitedCount => _eventVisitedCount;
        public int RewardVisitedCount => _rewardVisitedCount;
        public int EventOfferedCount => _eventOfferedCount;
        public int RewardOfferedCount => _rewardOfferedCount;
        public int ClearedLayerCount => _clearedNodes.Count;
        public IReadOnlyList<MapNodeData> CurrentChoices => _currentChoices;
        public IReadOnlyList<MapNodeData> ClearedNodes => _clearedNodes;

        public RunStepState(
            int totalLayers,
            int currentLayerIndex,
            int nextLayerIndex,
            MapNodeData currentNode,
            bool isNodeInProgress,
            bool isRunCompleted,
            bool hasVisitedEvent,
            bool hasVisitedReward,
            bool hasOfferedEvent,
            bool hasOfferedReward,
            int eventVisitedCount,
            int rewardVisitedCount,
            int eventOfferedCount,
            int rewardOfferedCount,
            IReadOnlyList<MapNodeData> currentChoices,
            IReadOnlyList<MapNodeData> clearedNodes)
        {
            _totalLayers = totalLayers;
            _currentLayerIndex = currentLayerIndex;
            _nextLayerIndex = nextLayerIndex;
            _currentNode = currentNode;
            _isNodeInProgress = isNodeInProgress;
            _isRunCompleted = isRunCompleted;
            _hasVisitedEvent = hasVisitedEvent;
            _hasVisitedReward = hasVisitedReward;
            _hasOfferedEvent = hasOfferedEvent;
            _hasOfferedReward = hasOfferedReward;
            _eventVisitedCount = eventVisitedCount;
            _rewardVisitedCount = rewardVisitedCount;
            _eventOfferedCount = eventOfferedCount;
            _rewardOfferedCount = rewardOfferedCount;
            _currentChoices = CopyNodes(currentChoices);
            _clearedNodes = CopyNodes(clearedNodes);
        }

        private static IReadOnlyList<MapNodeData> CopyNodes(IReadOnlyList<MapNodeData> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<MapNodeData>();
            }

            var copy = new MapNodeData[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                copy[i] = source[i];
            }

            return Array.AsReadOnly(copy);
        }
    }

    /// <summary>
    /// 每层 2–3 选 1 下一关选项生成器契约。
    /// </summary>
    public interface INextNodeChoiceGenerator
    {
        IReadOnlyList<MapNodeData> GenerateChoices(
            int layerIndex,
            NextNodeChoiceConfig config,
            IRandomSource random,
            bool hasVisitedEvent = false,
            bool hasVisitedReward = false,
            MapNodeType? previousNodeType = null);
    }

    /// <summary>
    /// 纯 C# 确定性每层选关生成器：
    /// 1) 第 1 层（Layer 0）固定单一起点 Battle；第 TotalLayers 层（末层）固定唯一 Boss；
    /// 2) 中间层每次生成 2–3 个不重复 MapNodeType 的候选（默认权重 Battle:35/Elite:15/Event:18/Reward:15/Shop:9/Rest:8）；
    /// 3) 剩余中间层数 &lt;= 2 时依据局内保底计数器强制补出尚未遇过的 Event / Reward；
    /// 4) 默认确保中间层至少给 1 个战斗类候选（Battle / Elite）且绝不出现全部选项同为一种非战斗类型；
    /// 5) 全程仅依赖注入的 IRandomSource（SeededRandomSource），同 seed 完全可复现。
    /// </summary>
    public sealed class NextNodeChoiceGenerator : INextNodeChoiceGenerator
    {
        private static readonly MapNodeType[] StandardPoolOrder =
        {
            MapNodeType.Battle,
            MapNodeType.Elite,
            MapNodeType.Event,
            MapNodeType.Reward,
            MapNodeType.Shop,
            MapNodeType.Rest
        };

        private readonly struct WeightedType
        {
            public readonly MapNodeType Type;
            public readonly int Weight;

            public WeightedType(MapNodeType type, int weight)
            {
                Type = type;
                Weight = weight;
            }
        }

        public IReadOnlyList<MapNodeData> GenerateChoices(
            int layerIndex,
            NextNodeChoiceConfig config,
            IRandomSource random,
            bool hasVisitedEvent = false,
            bool hasVisitedReward = false,
            MapNodeType? previousNodeType = null)
        {
            NextNodeChoiceConfig cfg = config ?? NextNodeChoiceConfig.Default;
            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            if (layerIndex < 0 || layerIndex >= cfg.TotalLayers)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(layerIndex),
                    layerIndex,
                    $"LayerIndex must be in [0, {cfg.TotalLayers - 1}].");
            }

            // 第 1 层固定单一起点 Battle
            if (layerIndex == 0)
            {
                int startSeed = random.NextInclusive(1, int.MaxValue);
                return Array.AsReadOnly(new[]
                {
                    new MapNodeData(
                        nodeId: "L0_N0",
                        layerIndex: 0,
                        columnIndex: 0,
                        normalizedX: 0.5f,
                        nodeType: MapNodeType.Battle,
                        battleSeed: startSeed)
                });
            }

            // 末层固定唯一 Boss
            if (layerIndex == cfg.TotalLayers - 1)
            {
                int bossSeed = random.NextInclusive(1, int.MaxValue);
                return Array.AsReadOnly(new[]
                {
                    new MapNodeData(
                        nodeId: $"L{layerIndex}_BOSS",
                        layerIndex: layerIndex,
                        columnIndex: 0,
                        normalizedX: 0.5f,
                        nodeType: MapNodeType.Boss,
                        battleSeed: bossSeed)
                });
            }

            // 中间层（Layer 1 .. TotalLayers - 2）：剩余中间层数（含当前即将生成的层）
            int remainingMiddleLayers = (cfg.TotalLayers - 1) - layerIndex;
            var mandatoryTypes = new List<MapNodeType>(2);

            if (cfg.GuaranteeEventAndRewardBeforeBoss && remainingMiddleLayers <= 2)
            {
                if (!hasVisitedEvent)
                {
                    mandatoryTypes.Add(MapNodeType.Event);
                }

                if (!hasVisitedReward)
                {
                    mandatoryTypes.Add(MapNodeType.Reward);
                }
            }

            int targetCount = random.NextInclusive(cfg.MinChoicesPerStep, cfg.MaxChoicesPerStep);
            if (mandatoryTypes.Count > targetCount)
            {
                targetCount = Math.Min(cfg.MaxChoicesPerStep, mandatoryTypes.Count);
            }

            bool hasCombatWeight = cfg.BattleWeight > 0 || cfg.EliteWeight > 0;
            bool needCombatSlot = cfg.EnsureCombatOption
                && hasCombatWeight
                && !ContainsCombatType(mandatoryTypes);
            if (needCombatSlot && targetCount <= mandatoryTypes.Count && targetCount < cfg.MaxChoicesPerStep)
            {
                targetCount = Math.Min(cfg.MaxChoicesPerStep, mandatoryTypes.Count + 1);
            }

            var selectedTypes = new List<MapNodeType>(targetCount);
            var selectedSet = new HashSet<MapNodeType>();

            // 1) 写入保底必出类型（Event / Reward）
            for (int i = 0; i < mandatoryTypes.Count && selectedTypes.Count < targetCount; i++)
            {
                if (selectedSet.Add(mandatoryTypes[i]))
                {
                    selectedTypes.Add(mandatoryTypes[i]);
                }
            }

            // 2) 若开启 EnsureCombatOption 且尚未包含战斗类，则按 Battle/Elite 权重保底抽取 1 个战斗类
            if (needCombatSlot && selectedTypes.Count < targetCount)
            {
                MapNodeType combatType = RollCombatType(cfg, previousNodeType, random);
                if (selectedSet.Add(combatType))
                {
                    selectedTypes.Add(combatType);
                }
            }

            // 3) 剩余槽位按配置权重无放回抽取不重复类型（优先遵循禁止连续 Elite / Shop）
            FillRemainingByWeight(selectedTypes, selectedSet, targetCount, cfg, previousNodeType, respectConsecutiveBan: true, random);

            // 4) 若因禁用连续 Elite/Shop 导致槽位未满，放宽连续限制继续按权重无放回抽取
            if (selectedTypes.Count < targetCount)
            {
                FillRemainingByWeight(selectedTypes, selectedSet, targetCount, cfg, previousNodeType, respectConsecutiveBan: false, random);
            }

            // 5) 极端退化权重兜底（例如仅配置了 1 种类型有权重）：从标准池补足不重复类型，避免所有选项重复
            if (selectedTypes.Count < targetCount)
            {
                for (int i = 0; i < StandardPoolOrder.Length && selectedTypes.Count < targetCount; i++)
                {
                    MapNodeType fallbackType = StandardPoolOrder[i];
                    if (selectedSet.Add(fallbackType))
                    {
                        selectedTypes.Add(fallbackType);
                    }
                }
            }

            // 6) 使用注入随机源确定性洗牌，避免保底类型始终固定在最左侧卡片
            for (int i = selectedTypes.Count - 1; i > 0; i--)
            {
                int swapIndex = random.NextInclusive(0, i);
                MapNodeType temp = selectedTypes[i];
                selectedTypes[i] = selectedTypes[swapIndex];
                selectedTypes[swapIndex] = temp;
            }

            var choices = new MapNodeData[selectedTypes.Count];
            for (int col = 0; col < selectedTypes.Count; col++)
            {
                float normalizedX = selectedTypes.Count == 1
                    ? 0.5f
                    : (col + 0.5f) / selectedTypes.Count;
                int battleSeed = random.NextInclusive(1, int.MaxValue);
                choices[col] = new MapNodeData(
                    nodeId: $"L{layerIndex}_C{col}",
                    layerIndex: layerIndex,
                    columnIndex: col,
                    normalizedX: normalizedX,
                    nodeType: selectedTypes[col],
                    battleSeed: battleSeed);
            }

            return Array.AsReadOnly(choices);
        }

        private static bool ContainsCombatType(List<MapNodeType> types)
        {
            for (int i = 0; i < types.Count; i++)
            {
                if (types[i] == MapNodeType.Battle || types[i] == MapNodeType.Elite)
                {
                    return true;
                }
            }

            return false;
        }

        private static MapNodeType RollCombatType(
            NextNodeChoiceConfig cfg,
            MapNodeType? previousNodeType,
            IRandomSource random)
        {
            int battleW = cfg.BattleWeight;
            bool banElite = cfg.ForbidConsecutiveElite && previousNodeType == MapNodeType.Elite;
            int eliteW = banElite && battleW > 0 ? 0 : cfg.EliteWeight;

            int sum = battleW + eliteW;
            if (sum <= 0)
            {
                return MapNodeType.Battle;
            }

            int roll = random.NextInclusive(1, sum);
            return roll <= battleW ? MapNodeType.Battle : MapNodeType.Elite;
        }

        private static void FillRemainingByWeight(
            List<MapNodeType> selectedTypes,
            HashSet<MapNodeType> selectedSet,
            int targetCount,
            NextNodeChoiceConfig cfg,
            MapNodeType? previousNodeType,
            bool respectConsecutiveBan,
            IRandomSource random)
        {
            var pool = new List<WeightedType>(StandardPoolOrder.Length);
            for (int i = 0; i < StandardPoolOrder.Length; i++)
            {
                MapNodeType type = StandardPoolOrder[i];
                if (selectedSet.Contains(type))
                {
                    continue;
                }

                if (respectConsecutiveBan)
                {
                    if (type == MapNodeType.Elite && cfg.ForbidConsecutiveElite && previousNodeType == MapNodeType.Elite)
                    {
                        continue;
                    }

                    if (type == MapNodeType.Shop && cfg.ForbidConsecutiveShop && previousNodeType == MapNodeType.Shop)
                    {
                        continue;
                    }
                }

                int weight = GetConfiguredWeight(cfg, type);
                if (weight > 0)
                {
                    pool.Add(new WeightedType(type, weight));
                }
            }

            while (selectedTypes.Count < targetCount && pool.Count > 0)
            {
                int totalWeight = 0;
                for (int i = 0; i < pool.Count; i++)
                {
                    totalWeight += pool[i].Weight;
                }

                int roll = random.NextInclusive(1, totalWeight);
                int cumulative = 0;
                int pickedIndex = pool.Count - 1;
                for (int i = 0; i < pool.Count; i++)
                {
                    cumulative += pool[i].Weight;
                    if (roll <= cumulative)
                    {
                        pickedIndex = i;
                        break;
                    }
                }

                MapNodeType chosen = pool[pickedIndex].Type;
                pool.RemoveAt(pickedIndex);
                if (selectedSet.Add(chosen))
                {
                    selectedTypes.Add(chosen);
                }
            }
        }

        private static int GetConfiguredWeight(NextNodeChoiceConfig cfg, MapNodeType type)
        {
            switch (type)
            {
                case MapNodeType.Battle:
                    return cfg.BattleWeight;
                case MapNodeType.Elite:
                    return cfg.EliteWeight;
                case MapNodeType.Event:
                    return cfg.EventWeight;
                case MapNodeType.Reward:
                    return cfg.RewardWeight;
                case MapNodeType.Shop:
                    return cfg.ShopWeight;
                case MapNodeType.Rest:
                    return cfg.RestWeight;
                default:
                    return 0;
            }
        }
    }

    /// <summary>
    /// 每层选关轻量推进控制器对外契约。
    /// </summary>
    public interface IRunStepController
    {
        NextNodeChoiceConfig Config { get; }
        int TotalLayers { get; }
        int CurrentLayerIndex { get; }
        int NextLayerIndex { get; }
        MapNodeData CurrentNode { get; }
        bool IsNodeInProgress { get; }
        bool IsRunCompleted { get; }
        bool HasVisitedEvent { get; }
        bool HasVisitedReward { get; }
        bool HasOfferedEvent { get; }
        bool HasOfferedReward { get; }
        int EventVisitedCount { get; }
        int RewardVisitedCount { get; }
        int EventOfferedCount { get; }
        int RewardOfferedCount { get; }
        IReadOnlyList<MapNodeData> CurrentChoices { get; }
        IReadOnlyList<MapNodeData> ClearedNodes { get; }

        bool CanSelectChoice(string nodeId);
        bool TrySelectChoice(string nodeId, out MapNodeData selectedNode);
        bool CompleteCurrentNode();
        RunStepState GetStateSnapshot();

        event Action<MapNodeData> ChoiceSelected;
        event Action<MapNodeData> NodeCompleted;
        event Action<RunStepState> StateChanged;
    }

    /// <summary>
    /// 每层 2–3 选 1 推进控制器（纯 C#、确定性 SeededRandomSource、可变状态全部 private）。
    /// </summary>
    public sealed class RunStepController : IRunStepController
    {
        private readonly NextNodeChoiceConfig _config;
        private readonly INextNodeChoiceGenerator _generator;
        private readonly IRandomSource _random;
        private readonly List<MapNodeData> _clearedNodes;

        private int _currentLayerIndex;
        private int _nextLayerIndex;
        private MapNodeData _currentNode;
        private MapNodeType? _lastEnteredNodeType;
        private bool _isNodeInProgress;
        private bool _isRunCompleted;
        private int _eventVisitedCount;
        private int _rewardVisitedCount;
        private int _eventOfferedCount;
        private int _rewardOfferedCount;
        private IReadOnlyList<MapNodeData> _currentChoices;

        public NextNodeChoiceConfig Config => _config;
        public int TotalLayers => _config.TotalLayers;
        public int CurrentLayerIndex => _currentLayerIndex;
        public int NextLayerIndex => _nextLayerIndex;
        public MapNodeData CurrentNode => _currentNode;
        public bool IsNodeInProgress => _isNodeInProgress;
        public bool IsRunCompleted => _isRunCompleted;
        public bool HasVisitedEvent => _eventVisitedCount > 0;
        public bool HasVisitedReward => _rewardVisitedCount > 0;
        public bool HasOfferedEvent => _eventOfferedCount > 0;
        public bool HasOfferedReward => _rewardOfferedCount > 0;
        public int EventVisitedCount => _eventVisitedCount;
        public int RewardVisitedCount => _rewardVisitedCount;
        public int EventOfferedCount => _eventOfferedCount;
        public int RewardOfferedCount => _rewardOfferedCount;
        public IReadOnlyList<MapNodeData> CurrentChoices => _currentChoices;
        public IReadOnlyList<MapNodeData> ClearedNodes =>
            _clearedNodes.Count == 0
                ? Array.Empty<MapNodeData>()
                : Array.AsReadOnly(_clearedNodes.ToArray());

        public event Action<MapNodeData> ChoiceSelected;
        public event Action<MapNodeData> NodeCompleted;
        public event Action<RunStepState> StateChanged;

        public RunStepController(
            NextNodeChoiceConfig config = null,
            INextNodeChoiceGenerator generator = null,
            IRandomSource random = null)
        {
            _config = config ?? NextNodeChoiceConfig.Default;
            _generator = generator ?? new NextNodeChoiceGenerator();
            _random = random ?? new SeededRandomSource(_config.Seed);
            _clearedNodes = new List<MapNodeData>(_config.TotalLayers);

            _currentLayerIndex = -1;
            _nextLayerIndex = 0;
            _currentNode = null;
            _lastEnteredNodeType = null;
            _isNodeInProgress = false;
            _isRunCompleted = false;
            _eventVisitedCount = 0;
            _rewardVisitedCount = 0;
            _eventOfferedCount = 0;
            _rewardOfferedCount = 0;

            GenerateChoicesForNextLayer();
        }

        public bool CanSelectChoice(string nodeId)
        {
            if (_isRunCompleted || _isNodeInProgress || string.IsNullOrWhiteSpace(nodeId))
            {
                return false;
            }

            string normalizedId = nodeId.Trim();
            for (int i = 0; i < _currentChoices.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_currentChoices[i].NodeId, normalizedId))
                {
                    return true;
                }
            }

            return false;
        }

        public bool TrySelectChoice(string nodeId, out MapNodeData selectedNode)
        {
            selectedNode = null;
            if (_isRunCompleted || _isNodeInProgress || string.IsNullOrWhiteSpace(nodeId))
            {
                return false;
            }

            string normalizedId = nodeId.Trim();
            for (int i = 0; i < _currentChoices.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_currentChoices[i].NodeId, normalizedId))
                {
                    selectedNode = _currentChoices[i];
                    break;
                }
            }

            if (selectedNode == null)
            {
                return false;
            }

            _currentNode = selectedNode;
            _currentLayerIndex = selectedNode.LayerIndex;
            _lastEnteredNodeType = selectedNode.NodeType;
            _isNodeInProgress = true;
            _currentChoices = Array.Empty<MapNodeData>();

            if (selectedNode.NodeType == MapNodeType.Event)
            {
                _eventVisitedCount++;
            }
            else if (selectedNode.NodeType == MapNodeType.Reward)
            {
                _rewardVisitedCount++;
            }

            ChoiceSelected?.Invoke(selectedNode);
            StateChanged?.Invoke(GetStateSnapshot());
            return true;
        }

        public bool CompleteCurrentNode()
        {
            if (!_isNodeInProgress || _currentNode == null)
            {
                return false;
            }

            MapNodeData completedNode = _currentNode;
            _clearedNodes.Add(completedNode);
            _isNodeInProgress = false;
            _nextLayerIndex = completedNode.LayerIndex + 1;

            if (completedNode.NodeType == MapNodeType.Boss || _nextLayerIndex >= _config.TotalLayers)
            {
                _isRunCompleted = true;
                _currentChoices = Array.Empty<MapNodeData>();
            }
            else
            {
                GenerateChoicesForNextLayer();
            }

            NodeCompleted?.Invoke(completedNode);
            StateChanged?.Invoke(GetStateSnapshot());
            return true;
        }

        public RunStepState GetStateSnapshot()
        {
            return new RunStepState(
                totalLayers: _config.TotalLayers,
                currentLayerIndex: _currentLayerIndex,
                nextLayerIndex: _nextLayerIndex,
                currentNode: _currentNode,
                isNodeInProgress: _isNodeInProgress,
                isRunCompleted: _isRunCompleted,
                hasVisitedEvent: HasVisitedEvent,
                hasVisitedReward: HasVisitedReward,
                hasOfferedEvent: HasOfferedEvent,
                hasOfferedReward: HasOfferedReward,
                eventVisitedCount: _eventVisitedCount,
                rewardVisitedCount: _rewardVisitedCount,
                eventOfferedCount: _eventOfferedCount,
                rewardOfferedCount: _rewardOfferedCount,
                currentChoices: _currentChoices,
                clearedNodes: _clearedNodes);
        }

        private void GenerateChoicesForNextLayer()
        {
            IReadOnlyList<MapNodeData> choices = _generator.GenerateChoices(
                layerIndex: _nextLayerIndex,
                config: _config,
                random: _random,
                hasVisitedEvent: HasVisitedEvent,
                hasVisitedReward: HasVisitedReward,
                previousNodeType: _lastEnteredNodeType);

            _currentChoices = choices ?? Array.Empty<MapNodeData>();
            for (int i = 0; i < _currentChoices.Count; i++)
            {
                MapNodeType type = _currentChoices[i].NodeType;
                if (type == MapNodeType.Event)
                {
                    _eventOfferedCount++;
                }
                else if (type == MapNodeType.Reward)
                {
                    _rewardOfferedCount++;
                }
            }
        }
    }
}
