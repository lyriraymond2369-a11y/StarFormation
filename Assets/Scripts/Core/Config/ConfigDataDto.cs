using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using StarGrid.Core.Buff;
using StarGrid.Core.Stage;
using StarGrid.Core.Grid;

namespace StarGrid.Core.Config
{
    /// <summary>
    /// 配置数据校验或反序列化失败时抛出的异常（纯 C#）。
    /// </summary>
    public sealed class ConfigValidationException : Exception
    {
        private readonly string _fieldPath;

        /// <summary>触发校验失败的字段路径（如 stages[0].enemies[1].slotIndex）。</summary>
        public string FieldPath => _fieldPath;

        public ConfigValidationException(string message, string fieldPath = "")
            : base(string.IsNullOrWhiteSpace(fieldPath) ? message : $"{fieldPath}: {message}")
        {
            _fieldPath = fieldPath ?? string.Empty;
        }

        public ConfigValidationException(string message, Exception innerException, string fieldPath = "")
            : base(string.IsNullOrWhiteSpace(fieldPath) ? message : $"{fieldPath}: {message}", innerException)
        {
            _fieldPath = fieldPath ?? string.Empty;
        }
    }

    /// <summary>
    /// Buff 列主序站位适用范围的数据化枚举（仅数据表达，不改变现有结算语义）。
    /// 列主序约定：前排 1/2/3（Col=0）、中排 4/5/6（Col=1）、后排 7/8/9（Col=2）。
    /// </summary>
    public enum BuffPositionScope
    {
        AllTeam = 0,
        AdjacentAllies = 1,
        FrontRow = 2,
        MidRow = 3,
        BackRow = 4
    }

    /// <summary>
    /// 全局网格与关卡规则只读配置 DTO。
    /// </summary>
    public sealed class GridRuleConfigDto
    {
        private readonly int _rows;
        private readonly int _cols;
        private readonly int _maxDeployedUnits;
        private readonly int _totalStages;
        private readonly int _maxRounds;

        public int Rows => _rows;
        public int Cols => _cols;
        public int MaxDeployedUnits => _maxDeployedUnits;
        public int TotalStages => _totalStages;
        public int MaxRounds => _maxRounds;

        public GridRuleConfigDto(
            int rows,
            int cols,
            int maxDeployedUnits,
            int totalStages,
            int maxRounds)
        {
            if (rows <= 0)
            {
                throw new ConfigValidationException("Rows must be greater than 0.", "gridRules.rows");
            }

            if (cols <= 0)
            {
                throw new ConfigValidationException("Cols must be greater than 0.", "gridRules.cols");
            }

            long totalSlots = (long)rows * cols;
            if (totalSlots > int.MaxValue)
            {
                throw new ConfigValidationException("Total slots (rows * cols) exceeds Int32.MaxValue.", "gridRules.cols");
            }

            if (maxDeployedUnits <= 0 || maxDeployedUnits > totalSlots)
            {
                throw new ConfigValidationException(
                    $"MaxDeployedUnits must be in range [1, {totalSlots}].",
                    "gridRules.maxDeployedUnits");
            }

            if (totalStages <= 0)
            {
                throw new ConfigValidationException("TotalStages must be greater than 0.", "gridRules.totalStages");
            }

            if (maxRounds < 0)
            {
                throw new ConfigValidationException("MaxRounds cannot be negative (0 means unlimited).", "gridRules.maxRounds");
            }

            _rows = rows;
            _cols = cols;
            _maxDeployedUnits = maxDeployedUnits;
            _totalStages = totalStages;
            _maxRounds = maxRounds;
        }

        /// <summary>转换为运行时只读 <see cref="GameConfig"/> 实例。</summary>
        public GameConfig ToGameConfig()
        {
            return new GameConfig(_rows, _cols, _maxDeployedUnits, _totalStages, _maxRounds);
        }
    }

    /// <summary>
    /// 单个敌方刷新点与列主序站位只读配置 DTO。
    /// </summary>
    public sealed class EnemySpawnConfigDto
    {
        private readonly string _unitId;
        private readonly RoleType _roleType;
        private readonly int _slotIndex;
        private readonly int _maxHp;
        private readonly int _attack;
        private readonly int _defense;
        private readonly int _speed;
        private readonly bool _isBoss;

        public string UnitId => _unitId;
        public RoleType RoleType => _roleType;

        /// <summary>列主序槽位号（默认 3×3 下：前排 1/2/3、中排 4/5/6、后排 7/8/9）。</summary>
        public int SlotIndex => _slotIndex;

        public int MaxHp => _maxHp;
        public int Attack => _attack;
        public int Defense => _defense;
        public int Speed => _speed;
        public bool IsBoss => _isBoss;

        public EnemySpawnConfigDto(
            string unitId,
            RoleType roleType,
            int slotIndex,
            int maxHp,
            int attack,
            int defense,
            int speed,
            bool isBoss = false)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                throw new ConfigValidationException("UnitId cannot be null or whitespace.", "enemy.unitId");
            }

            if (!Enum.IsDefined(typeof(RoleType), roleType))
            {
                throw new ConfigValidationException($"Unsupported RoleType '{roleType}'.", "enemy.roleType");
            }

            if (slotIndex < 1)
            {
                throw new ConfigValidationException("SlotIndex must be >= 1.", "enemy.slotIndex");
            }

            if (maxHp <= 0)
            {
                throw new ConfigValidationException("MaxHp must be > 0.", "enemy.maxHp");
            }

            if (attack < 0)
            {
                throw new ConfigValidationException("Attack cannot be negative.", "enemy.attack");
            }

            if (defense < 0)
            {
                throw new ConfigValidationException("Defense cannot be negative.", "enemy.defense");
            }

            if (speed < 0)
            {
                throw new ConfigValidationException("Speed cannot be negative.", "enemy.speed");
            }

            _unitId = unitId;
            _roleType = roleType;
            _slotIndex = slotIndex;
            _maxHp = maxHp;
            _attack = attack;
            _defense = defense;
            _speed = speed;
            _isBoss = isBoss;
        }

        /// <summary>按列主序计算该敌人的棋盘坐标（Col: 0=前排、1=中排、2=后排）。</summary>
        public GridCoord GetGridCoord(int rows = GameConfig.DefaultRows)
        {
            if (rows <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(rows), rows, "Rows must be greater than 0.");
            }

            return new GridCoord(_slotIndex, rows);
        }
    }

    /// <summary>
    /// 单关卡波次与敌方站位只读配置 DTO。
    /// </summary>
    public sealed class StageWaveConfigDto
    {
        private readonly int _stageIndex;
        private readonly string _stageName;
        private readonly string _description;
        private readonly ReadOnlyCollection<EnemySpawnConfigDto> _enemies;

        public int StageIndex => _stageIndex;
        public string StageName => _stageName;
        public string Description => _description;
        public IReadOnlyList<EnemySpawnConfigDto> Enemies => _enemies;

        public StageWaveConfigDto(
            int stageIndex,
            string stageName,
            string description,
            IReadOnlyList<EnemySpawnConfigDto> enemies)
        {
            if (stageIndex <= 0)
            {
                throw new ConfigValidationException("StageIndex must be >= 1.", "stage.stageIndex");
            }

            if (string.IsNullOrWhiteSpace(stageName))
            {
                throw new ConfigValidationException("StageName cannot be null or whitespace.", $"stages[{stageIndex}].stageName");
            }

            if (enemies == null || enemies.Count == 0)
            {
                throw new ConfigValidationException("Stage must contain at least one enemy.", $"stages[{stageIndex}].enemies");
            }

            var copy = new List<EnemySpawnConfigDto>(enemies.Count);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenSlots = new HashSet<int>();

            for (int i = 0; i < enemies.Count; i++)
            {
                EnemySpawnConfigDto enemy = enemies[i];
                if (enemy == null)
                {
                    throw new ConfigValidationException(
                        "Enemy entry cannot be null.",
                        $"stages[{stageIndex}].enemies[{i}]");
                }

                if (!seenIds.Add(enemy.UnitId))
                {
                    throw new ConfigValidationException(
                        $"Duplicate enemy UnitId '{enemy.UnitId}' in stage {stageIndex}.",
                        $"stages[{stageIndex}].enemies[{i}].unitId");
                }

                if (!seenSlots.Add(enemy.SlotIndex))
                {
                    throw new ConfigValidationException(
                        $"Duplicate enemy SlotIndex {enemy.SlotIndex} in stage {stageIndex}.",
                        $"stages[{stageIndex}].enemies[{i}].slotIndex");
                }

                copy.Add(enemy);
            }

            _stageIndex = stageIndex;
            _stageName = stageName;
            _description = description ?? string.Empty;
            _enemies = new ReadOnlyCollection<EnemySpawnConfigDto>(copy);
        }
    }

    /// <summary>
    /// Boss 三阶段阈值与 P3 过载参数只读配置 DTO。
    /// </summary>
    public sealed class BossPhaseConfigDto
    {
        private readonly string _bossUnitId;
        private readonly double _phase1MinHpRatio;
        private readonly double _phase2MinHpRatio;
        private readonly bool _phase2DodgeOnEvenRounds;
        private readonly int _overloadStacksPerRound;
        private readonly double _overloadDamageRatioPerStack;
        private readonly BossPhaseTransitionMode _transitionMode;

        /// <summary>Boss 单位唯一标识。</summary>
        public string BossUnitId => _bossUnitId;

        /// <summary>P1 下限血量比例（hpRatio &gt; Phase1MinHpRatio 处于 P1，默认 0.66）。</summary>
        public double Phase1MinHpRatio => _phase1MinHpRatio;

        /// <summary>P2 下限血量比例（Phase2MinHpRatio &lt; hpRatio &lt;= Phase1MinHpRatio 处于 P2，&lt;= Phase2MinHpRatio 处于 P3，默认 0.33）。</summary>
        public double Phase2MinHpRatio => _phase2MinHpRatio;

        /// <summary>P2 是否在正偶数回合激活【相位偏移】闪避（默认 true）。</summary>
        public bool Phase2DodgeOnEvenRounds => _phase2DodgeOnEvenRounds;

        /// <summary>P3 每回合叠加的【过载】层数（默认 1）。</summary>
        public int OverloadStacksPerRound => _overloadStacksPerRound;

        /// <summary>P3 每层【过载】按各自 MaxHp 计算的伤害比例（默认 0.05）。</summary>
        public double OverloadDamageRatioPerStack => _overloadDamageRatioPerStack;

        /// <summary>Boss 阶段切换模式（默认按血量比例，T39 支持按死亡复生次数切换）。</summary>
        public BossPhaseTransitionMode TransitionMode => _transitionMode;

        public BossPhaseConfigDto(
            string bossUnitId,
            double phase1MinHpRatio,
            double phase2MinHpRatio,
            bool phase2DodgeOnEvenRounds,
            int overloadStacksPerRound,
            double overloadDamageRatioPerStack,
            BossPhaseTransitionMode transitionMode = BossPhaseTransitionMode.HpRatio)
        {
            if (string.IsNullOrWhiteSpace(bossUnitId))
            {
                throw new ConfigValidationException("BossUnitId cannot be null or whitespace.", "bossPhase.bossUnitId");
            }

            if (double.IsNaN(phase1MinHpRatio) || double.IsInfinity(phase1MinHpRatio)
                || phase1MinHpRatio <= 0.0 || phase1MinHpRatio >= 1.0)
            {
                throw new ConfigValidationException(
                    "Phase1MinHpRatio must be a finite number in (0, 1).",
                    "bossPhase.phase1MinHpRatio");
            }

            if (double.IsNaN(phase2MinHpRatio) || double.IsInfinity(phase2MinHpRatio)
                || phase2MinHpRatio <= 0.0 || phase2MinHpRatio >= 1.0)
            {
                throw new ConfigValidationException(
                    "Phase2MinHpRatio must be a finite number in (0, 1).",
                    "bossPhase.phase2MinHpRatio");
            }

            if (phase2MinHpRatio >= phase1MinHpRatio)
            {
                throw new ConfigValidationException(
                    $"Phase2MinHpRatio ({phase2MinHpRatio}) must be strictly less than Phase1MinHpRatio ({phase1MinHpRatio}).",
                    "bossPhase.phase2MinHpRatio");
            }

            if (overloadStacksPerRound <= 0)
            {
                throw new ConfigValidationException(
                    "OverloadStacksPerRound must be >= 1.",
                    "bossPhase.overloadStacksPerRound");
            }

            if (double.IsNaN(overloadDamageRatioPerStack) || double.IsInfinity(overloadDamageRatioPerStack)
                || overloadDamageRatioPerStack <= 0.0 || overloadDamageRatioPerStack > 1.0)
            {
                throw new ConfigValidationException(
                    "OverloadDamageRatioPerStack must be a finite number in (0, 1].",
                    "bossPhase.overloadDamageRatioPerStack");
            }

            _bossUnitId = bossUnitId;
            _phase1MinHpRatio = phase1MinHpRatio;
            _phase2MinHpRatio = phase2MinHpRatio;
            _phase2DodgeOnEvenRounds = phase2DodgeOnEvenRounds;
            _overloadStacksPerRound = overloadStacksPerRound;
            _overloadDamageRatioPerStack = overloadDamageRatioPerStack;
            _transitionMode = Enum.IsDefined(typeof(BossPhaseTransitionMode), transitionMode)
                ? transitionMode
                : BossPhaseTransitionMode.HpRatio;
        }
    }

    /// <summary>
    /// 单条永久 Buff 的只读配置 DTO（仅数据化表达，不改变现有 BuffSystem / BattleBuffRuntime 结算语义）。
    /// </summary>
    public sealed class BuffConfigDto
    {
        private readonly string _id;
        private readonly string _displayName;
        private readonly BuffEffectType _effectType;
        private readonly double _value;
        private readonly string _description;
        private readonly BuffCategory _category;
        private readonly BuffPositionScope _positionScope;
        private readonly string _scopeText;
        private readonly int _maxStacks;
        private readonly string _triggerTag;
        private readonly int _parameterCap;

        public string Id => _id;
        public string DisplayName => _displayName;
        public BuffEffectType EffectType => _effectType;
        public double Value => _value;
        public string Description => _description;
        public BuffCategory Category => _category;
        public BuffPositionScope PositionScope => _positionScope;
        public string ScopeText => _scopeText;
        public int MaxStacks => _maxStacks;
        public string TriggerTag => _triggerTag;
        public int ParameterCap => _parameterCap;

        public BuffConfigDto(
            string id,
            string displayName,
            BuffEffectType effectType,
            double value,
            string description,
            BuffCategory category,
            BuffPositionScope positionScope,
            string scopeText,
            int maxStacks,
            string triggerTag = "",
            int parameterCap = 0)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ConfigValidationException("Buff Id cannot be null or whitespace.", "buff.id");
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                throw new ConfigValidationException($"Buff '{id}' DisplayName cannot be null or whitespace.", $"buffs[{id}].displayName");
            }

            if (!Enum.IsDefined(typeof(BuffEffectType), effectType))
            {
                throw new ConfigValidationException($"Unsupported BuffEffectType '{effectType}'.", $"buffs[{id}].effectType");
            }

            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ConfigValidationException($"Buff '{id}' Value must be a finite number.", $"buffs[{id}].value");
            }

            if (!Enum.IsDefined(typeof(BuffCategory), category))
            {
                throw new ConfigValidationException($"Unsupported BuffCategory '{category}'.", $"buffs[{id}].category");
            }

            if (!Enum.IsDefined(typeof(BuffPositionScope), positionScope))
            {
                throw new ConfigValidationException($"Unsupported BuffPositionScope '{positionScope}'.", $"buffs[{id}].positionScope");
            }

            BuffPositionScope expectedScope = ResolvePositionScope(effectType);
            if (positionScope != expectedScope)
            {
                throw new ConfigValidationException(
                    $"Buff '{id}' PositionScope '{positionScope}' conflicts with EffectType '{effectType}' (expected '{expectedScope}').",
                    $"buffs[{id}].positionScope");
            }

            if (string.IsNullOrWhiteSpace(scopeText))
            {
                throw new ConfigValidationException($"Buff '{id}' ScopeText cannot be null or whitespace.", $"buffs[{id}].scopeText");
            }

            if (maxStacks < 0)
            {
                throw new ConfigValidationException($"Buff '{id}' MaxStacks cannot be negative.", $"buffs[{id}].maxStacks");
            }

            if (parameterCap < 0)
            {
                throw new ConfigValidationException($"Buff '{id}' ParameterCap cannot be negative.", $"buffs[{id}].parameterCap");
            }

            _id = id;
            _displayName = displayName;
            _effectType = effectType;
            _value = value;
            _description = description ?? string.Empty;
            _category = category;
            _positionScope = positionScope;
            _scopeText = scopeText;
            _maxStacks = maxStacks;
            _triggerTag = triggerTag ?? string.Empty;
            _parameterCap = parameterCap;
        }

        /// <summary>按现有结算语义推断效果类型对应的列主序站位适用范围。</summary>
        public static BuffPositionScope ResolvePositionScope(BuffEffectType effectType)
        {
            switch (effectType)
            {
                case BuffEffectType.AdjacentDefenseFlat:
                    return BuffPositionScope.AdjacentAllies;
                case BuffEffectType.FrontRowDefenseFlat:
                case BuffEffectType.FrontRowDamageReductionFlat:
                    return BuffPositionScope.FrontRow;
                case BuffEffectType.MidRowAttackFlat:
                case BuffEffectType.MidRowSpeedFlat:
                    return BuffPositionScope.MidRow;
                case BuffEffectType.BackRowAttackFlat:
                    return BuffPositionScope.BackRow;
                default:
                    return BuffPositionScope.AllTeam;
            }
        }

        /// <summary>从现有 <see cref="BuffDefinition"/> 构造只读配置 DTO。</summary>
        public static BuffConfigDto FromBuffDefinition(BuffDefinition definition)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            return new BuffConfigDto(
                id: definition.BuffId,
                displayName: definition.DisplayName,
                effectType: definition.EffectType,
                value: definition.Value,
                description: definition.Description,
                category: definition.Category,
                positionScope: ResolvePositionScope(definition.EffectType),
                scopeText: definition.ScopeText,
                maxStacks: definition.MaxStacks,
                triggerTag: definition.TriggerTag,
                parameterCap: definition.ParameterCap);
        }

        /// <summary>转换为运行时 <see cref="BuffDefinition"/>。</summary>
        public BuffDefinition ToBuffDefinition()
        {
            return new BuffDefinition(
                buffId: _id,
                displayName: _displayName,
                effectType: _effectType,
                value: _value,
                description: _description,
                category: _category,
                scopeText: _scopeText,
                maxStacks: _maxStacks,
                triggerTag: _triggerTag,
                parameterCap: _parameterCap);
        }
    }

    /// <summary>
    /// 关卡、Boss 与全量 Buff 的只读配置根快照 DTO（纯 C#，不可变）。
    /// </summary>
    public sealed class ConfigDataDto
    {
        public const int CurrentSchemaVersion = 1;

        private readonly int _schemaVersion;
        private readonly GridRuleConfigDto _gridRules;
        private readonly ReadOnlyCollection<StageWaveConfigDto> _stages;
        private readonly BossPhaseConfigDto _bossPhase;
        private readonly ReadOnlyCollection<BuffConfigDto> _buffs;

        public int SchemaVersion => _schemaVersion;
        public GridRuleConfigDto GridRules => _gridRules;
        public IReadOnlyList<StageWaveConfigDto> Stages => _stages;
        public BossPhaseConfigDto BossPhase => _bossPhase;
        public IReadOnlyList<BuffConfigDto> Buffs => _buffs;

        public ConfigDataDto(
            int schemaVersion,
            GridRuleConfigDto gridRules,
            IReadOnlyList<StageWaveConfigDto> stages,
            BossPhaseConfigDto bossPhase,
            IReadOnlyList<BuffConfigDto> buffs)
        {
            if (schemaVersion != CurrentSchemaVersion)
            {
                throw new ConfigValidationException(
                    $"Unsupported SchemaVersion {schemaVersion}. Expected {CurrentSchemaVersion}.",
                    "schemaVersion");
            }

            if (gridRules == null)
            {
                throw new ConfigValidationException("GridRules cannot be null.", "gridRules");
            }

            if (bossPhase == null)
            {
                throw new ConfigValidationException("BossPhase cannot be null.", "bossPhase");
            }

            if (stages == null || stages.Count == 0)
            {
                throw new ConfigValidationException("Stages cannot be null or empty.", "stages");
            }

            if (stages.Count != gridRules.TotalStages)
            {
                throw new ConfigValidationException(
                    $"Stages count ({stages.Count}) must match GridRules.TotalStages ({gridRules.TotalStages}).",
                    "stages");
            }

            if (buffs == null || buffs.Count == 0)
            {
                throw new ConfigValidationException("Buffs cannot be null or empty.", "buffs");
            }

            int maxSlotIndex = gridRules.Rows * gridRules.Cols;
            var stagesCopy = new List<StageWaveConfigDto>(stages.Count);
            var seenStageIndices = new HashSet<int>();
            bool foundConfiguredBoss = false;

            for (int i = 0; i < stages.Count; i++)
            {
                StageWaveConfigDto stage = stages[i];
                if (stage == null)
                {
                    throw new ConfigValidationException("Stage entry cannot be null.", $"stages[{i}]");
                }

                if (!seenStageIndices.Add(stage.StageIndex))
                {
                    throw new ConfigValidationException(
                        $"Duplicate StageIndex {stage.StageIndex}.",
                        $"stages[{i}].stageIndex");
                }

                if (stage.StageIndex < 1 || stage.StageIndex > gridRules.TotalStages)
                {
                    throw new ConfigValidationException(
                        $"StageIndex {stage.StageIndex} must be in range [1, {gridRules.TotalStages}].",
                        $"stages[{i}].stageIndex");
                }

                for (int j = 0; j < stage.Enemies.Count; j++)
                {
                    EnemySpawnConfigDto enemy = stage.Enemies[j];
                    if (enemy.SlotIndex < 1 || enemy.SlotIndex > maxSlotIndex)
                    {
                        throw new ConfigValidationException(
                            $"Enemy '{enemy.UnitId}' SlotIndex {enemy.SlotIndex} is out of grid range [1, {maxSlotIndex}].",
                            $"stages[{i}].enemies[{j}].slotIndex");
                    }

                    if (enemy.IsBoss)
                    {
                        if (!StringComparer.Ordinal.Equals(enemy.UnitId, bossPhase.BossUnitId))
                        {
                            throw new ConfigValidationException(
                                $"Boss enemy UnitId '{enemy.UnitId}' does not match BossPhase.BossUnitId '{bossPhase.BossUnitId}'.",
                                $"stages[{i}].enemies[{j}].unitId");
                        }

                        foundConfiguredBoss = true;
                    }
                }

                stagesCopy.Add(stage);
            }

            for (int expectedStage = 1; expectedStage <= gridRules.TotalStages; expectedStage++)
            {
                if (!seenStageIndices.Contains(expectedStage))
                {
                    throw new ConfigValidationException(
                        $"Missing contiguous StageIndex {expectedStage}.",
                        "stages");
                }
            }

            if (!foundConfiguredBoss)
            {
                throw new ConfigValidationException(
                    $"No enemy with IsBoss=true and UnitId='{bossPhase.BossUnitId}' was found in any stage.",
                    "bossPhase.bossUnitId");
            }

            var buffsCopy = new List<BuffConfigDto>(buffs.Count);
            var seenBuffIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < buffs.Count; i++)
            {
                BuffConfigDto buff = buffs[i];
                if (buff == null)
                {
                    throw new ConfigValidationException("Buff entry cannot be null.", $"buffs[{i}]");
                }

                if (!seenBuffIds.Add(buff.Id))
                {
                    throw new ConfigValidationException(
                        $"Duplicate Buff Id '{buff.Id}'.",
                        $"buffs[{i}].id");
                }

                buffsCopy.Add(buff);
            }

            _schemaVersion = schemaVersion;
            _gridRules = gridRules;
            _stages = new ReadOnlyCollection<StageWaveConfigDto>(stagesCopy);
            _bossPhase = bossPhase;
            _buffs = new ReadOnlyCollection<BuffConfigDto>(buffsCopy);
        }

        public bool TryGetStage(int stageIndex, out StageWaveConfigDto stage)
        {
            for (int i = 0; i < _stages.Count; i++)
            {
                if (_stages[i].StageIndex == stageIndex)
                {
                    stage = _stages[i];
                    return true;
                }
            }

            stage = null;
            return false;
        }

        public bool TryGetBuff(string buffId, out BuffConfigDto buff)
        {
            if (!string.IsNullOrWhiteSpace(buffId))
            {
                for (int i = 0; i < _buffs.Count; i++)
                {
                    if (StringComparer.Ordinal.Equals(_buffs[i].Id, buffId))
                    {
                        buff = _buffs[i];
                        return true;
                    }
                }
            }

            buff = null;
            return false;
        }

        public GameConfig ToGameConfig()
        {
            return _gridRules.ToGameConfig();
        }

        public IReadOnlyList<BuffDefinition> CreateBuffPool()
        {
            var definitions = new List<BuffDefinition>(_buffs.Count);
            for (int i = 0; i < _buffs.Count; i++)
            {
                definitions.Add(_buffs[i].ToBuffDefinition());
            }

            return new ReadOnlyCollection<BuffDefinition>(definitions);
        }
    }
}
