using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Config;

namespace StarGrid.Core.Draft
{
    /// <summary>
    /// 只读精灵模板快照。进入本局选择池后属性即固定，不再重新浮动。
    /// </summary>
    public sealed class UnitTemplate
    {
        private readonly string _unitId;
        private readonly RoleType _roleType;
        private readonly AdvancedRoleFlags _advancedRoleFlags;
        private readonly int _maxHp;
        private readonly int _attack;
        private readonly int _defense;
        private readonly int _speed;
        private readonly RarityTier _rarity;
        private readonly ElementType _element;
        private readonly double? _critRate;
        private readonly double? _critResist;
        private readonly double? _blockRate;
        private readonly double? _pierceRate;
        private readonly int? _maxUltimatePoints;

        public string UnitId => _unitId;
        public RoleType RoleType => _roleType;

        /// <summary>高级职业位掩码（可与 RoleType 叠加，默认 None）。</summary>
        public AdvancedRoleFlags AdvancedRoleFlags => _advancedRoleFlags;
        public int MaxHp => _maxHp;
        public int Attack => _attack;
        public int Defense => _defense;
        public int Speed => _speed;

        /// <summary>角色模板星级（1星 / 2星 / 3星，默认 1星）。</summary>
        public RarityTier Rarity => _rarity;

        /// <summary>角色模板元素属性（默认 ElementType.None）。</summary>
        public ElementType Element => _element;

        /// <summary>暴击率显式覆写（[0.0, 1.0]；null 表示回退到职业默认值）。</summary>
        public double? CritRate => _critRate;

        /// <summary>防暴率显式覆写（[0.0, 1.0]；null 表示回退到职业默认值）。</summary>
        public double? CritResist => _critResist;

        /// <summary>格挡率显式覆写（[0.0, 1.0]；null 表示回退到职业默认值）。</summary>
        public double? BlockRate => _blockRate;

        /// <summary>破击率显式覆写（[0.0, 1.0]；null 表示回退到职业默认值）。</summary>
        public double? PierceRate => _pierceRate;

        /// <summary>大招点数上限显式覆写（>= 1；null 表示回退到职业默认值）。</summary>
        public int? MaxUltimatePoints => _maxUltimatePoints;

        public UnitTemplate(
            string unitId,
            RoleType roleType,
            int maxHp,
            int attack,
            int defense,
            int speed,
            RarityTier rarity = RarityTier.OneStar,
            ElementType element = ElementType.None,
            double? critRate = null,
            double? critResist = null,
            double? blockRate = null,
            double? pierceRate = null,
            int? maxUltimatePoints = null,
            AdvancedRoleFlags advancedRoleFlags = AdvancedRoleFlags.None)
        {
            if (unitId == null)
            {
                throw new ArgumentNullException(nameof(unitId));
            }

            if (string.IsNullOrWhiteSpace(unitId))
            {
                throw new ArgumentException("UnitId cannot be empty or whitespace.", nameof(unitId));
            }

            if (maxHp < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxHp), "MaxHp cannot be negative.");
            }

            if (attack < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(attack), "Attack cannot be negative.");
            }

            if (defense < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(defense), "Defense cannot be negative.");
            }

            if (speed < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(speed), "Speed cannot be negative.");
            }

            RarityTierUtility.Validate(rarity, nameof(rarity));
            ElementTypeUtility.Validate(element, nameof(element));
            AdvancedRoleFlagsUtility.Validate(advancedRoleFlags, nameof(advancedRoleFlags));
            ValidateOptionalProbabilityRate(critRate, nameof(critRate));
            ValidateOptionalProbabilityRate(critResist, nameof(critResist));
            ValidateOptionalProbabilityRate(blockRate, nameof(blockRate));
            ValidateOptionalProbabilityRate(pierceRate, nameof(pierceRate));
            ValidateOptionalMaxUltimatePoints(maxUltimatePoints, nameof(maxUltimatePoints));

            _unitId = unitId;
            _roleType = roleType;
            _advancedRoleFlags = advancedRoleFlags;
            _maxHp = maxHp;
            _attack = attack;
            _defense = defense;
            _speed = speed;
            _rarity = rarity;
            _element = element;
            _critRate = critRate;
            _critResist = critResist;
            _blockRate = blockRate;
            _pierceRate = pierceRate;
            _maxUltimatePoints = maxUltimatePoints;
        }

        private static void ValidateOptionalProbabilityRate(double? rate, string paramName)
        {
            if (!rate.HasValue)
            {
                return;
            }

            double value = rate.Value;
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0.0 || value > 1.0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    $"{paramName} must be a finite probability within [0.0, 1.0].");
            }
        }

        private static void ValidateOptionalMaxUltimatePoints(int? maxUltimatePoints, string paramName)
        {
            if (maxUltimatePoints.HasValue && maxUltimatePoints.Value < 1)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    maxUltimatePoints.Value,
                    $"{paramName} must be at least 1.");
            }
        }
    }

    /// <summary>
    /// 纯随机选精灵服务：负责无放回不重复候选抽取，以及限额、防重的精灵选择管理。
    /// </summary>
    public sealed class SpriteDraftService
    {
        public const int DefaultMaxSelectionCount = 5;

        private readonly List<UnitTemplate> _pool;
        private readonly Dictionary<string, UnitTemplate> _poolById;
        private readonly List<UnitTemplate> _selectedUnits;
        private readonly HashSet<string> _selectedIds;
        private readonly IRandomSource _random;

        public IReadOnlyList<UnitTemplate> Roster => Array.AsReadOnly(_pool.ToArray());
        public IReadOnlyList<UnitTemplate> SelectedUnits => Array.AsReadOnly(_selectedUnits.ToArray());
        public int MaxSelectionCount { get; }

        public SpriteDraftService(
            IReadOnlyList<UnitTemplate> pool,
            IRandomSource random = null,
            IGameConfig config = null)
        {
            if (pool == null)
            {
                throw new ArgumentNullException(nameof(pool));
            }

            int maxSelectionCount = config?.MaxDeployedUnits ?? DefaultMaxSelectionCount;
            if (maxSelectionCount < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(config),
                    "MaxDeployedUnits cannot be negative.");
            }

            _pool = new List<UnitTemplate>(pool.Count);
            _poolById = new Dictionary<string, UnitTemplate>(pool.Count, StringComparer.Ordinal);

            for (int i = 0; i < pool.Count; i++)
            {
                UnitTemplate template = pool[i];
                if (template == null)
                {
                    throw new ArgumentException("Pool cannot contain null UnitTemplate.", nameof(pool));
                }

                if (_poolById.ContainsKey(template.UnitId))
                {
                    throw new ArgumentException(
                        $"Duplicate UnitId '{template.UnitId}' detected in draft pool.",
                        nameof(pool));
                }

                _pool.Add(template);
                _poolById.Add(template.UnitId, template);
            }

            MaxSelectionCount = maxSelectionCount;
            _random = random ?? new DefaultRandomSource();
            _selectedUnits = new List<UnitTemplate>(Math.Min(maxSelectionCount, _pool.Count));
            _selectedIds = new HashSet<string>(StringComparer.Ordinal);
        }

        /// <summary>
        /// 向持有角色池追加新角色模板；重复 UnitId 返回 false 且不覆盖原快照。
        /// </summary>
        public bool TryAddToPool(UnitTemplate template)
        {
            if (template == null)
            {
                throw new ArgumentNullException(nameof(template));
            }

            if (_poolById.ContainsKey(template.UnitId))
            {
                return false;
            }

            _pool.Add(template);
            _poolById.Add(template.UnitId, template);
            return true;
        }

        /// <summary>
        /// 从尚未选中的池中无放回随机抽取 min(count, 可用数) 个不重复 UnitId 候选。
        /// </summary>
        public IReadOnlyList<UnitTemplate> RollUniqueCandidates(int count)
        {
            if (count < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(count), "Candidate count cannot be negative.");
            }

            if (count == 0 || _pool.Count == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            var available = new List<UnitTemplate>(_pool.Count - _selectedIds.Count);
            for (int i = 0; i < _pool.Count; i++)
            {
                UnitTemplate candidate = _pool[i];
                if (!_selectedIds.Contains(candidate.UnitId))
                {
                    available.Add(candidate);
                }
            }

            int targetCount = Math.Min(count, available.Count);
            if (targetCount == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            var result = new UnitTemplate[targetCount];
            for (int i = 0; i < targetCount; i++)
            {
                int swapIndex = _random.NextInclusive(i, available.Count - 1);
                UnitTemplate chosen = available[swapIndex];
                available[swapIndex] = available[i];
                available[i] = chosen;
                result[i] = chosen;
            }

            return Array.AsReadOnly(result);
        }

        /// <summary>
        /// 未满 MaxSelectionCount、在池内且未被选过时加入已选列表并返回 true；否则返回 false。
        /// </summary>
        public bool TryPick(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return false;
            }

            if (_selectedUnits.Count >= MaxSelectionCount)
            {
                return false;
            }

            if (!_poolById.TryGetValue(unitId, out UnitTemplate template))
            {
                return false;
            }

            if (!_selectedIds.Add(unitId))
            {
                return false;
            }

            _selectedUnits.Add(template);
            return true;
        }

        /// <summary>
        /// 从已选列表中移除指定 unitId；若不存在返回 false。
        /// </summary>
        public bool TryRemove(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return false;
            }

            if (!_selectedIds.Remove(unitId))
            {
                return false;
            }

            for (int i = 0; i < _selectedUnits.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(_selectedUnits[i].UnitId, unitId))
                {
                    _selectedUnits.RemoveAt(i);
                    break;
                }
            }

            return true;
        }

        /// <summary>
        /// 清空当前所有已选精灵。
        /// </summary>
        public void Clear()
        {
            _selectedIds.Clear();
            _selectedUnits.Clear();
        }

        private sealed class DefaultRandomSource : IRandomSource
        {
            private readonly Random _random = new Random();

            public int NextInclusive(int min, int max)
            {
                if (min > max)
                {
                    throw new ArgumentOutOfRangeException(nameof(min), "min cannot be greater than max.");
                }

                if (min == max)
                {
                    return min;
                }

                return _random.Next(min, max + 1);
            }
        }
    }
}
