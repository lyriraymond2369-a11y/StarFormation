using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using StarGrid.Core.Combat;

namespace StarGrid.Core.Relic
{
    /// <summary>
    /// 遗物触发效果类型枚举（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public enum RelicEffectType
    {
        /// <summary>未指定或空值。</summary>
        None = 0,

        /// <summary>施加词条/状态效果（如【暴击提升-15】【受伤降低-12】等）。</summary>
        ApplyKeywordStatus = 1,

        /// <summary>直接为目标施加固定护盾值。</summary>
        AddShield = 2,

        /// <summary>直接增减目标大招点数（正数增加，负数降低）。</summary>
        ModifyPoints = 3,

        /// <summary>未知或未来扩展效果类型（保留 rawEffectType 供前向兼容与诊断）。</summary>
        Custom = 4,

        /// <summary>按目标最大生命值比例施加护盾（支持 0.25 或 25 两种写法）。</summary>
        AddShieldPercent = 5,

        /// <summary>按目标最大生命值比例回复生命（支持 0.15 或 15 两种写法）。</summary>
        HealPercent = 6,

        /// <summary>按目标最大生命值比例造成直接伤害（支持 0.12 或 12；extraParams["bypassShield"]="true" 可无视护盾）。</summary>
        DealDamagePercent = 7
    }

    /// <summary>
    /// <see cref="RelicEffectType"/> 解析辅助类（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public static class RelicEffectTypeHelper
    {
        /// <summary>
        /// 将效果类型字符串解析为 <see cref="RelicEffectType"/>：
        /// 1. 大小写不敏感匹配标准枚举名（拒绝纯数字字符串误匹配）；
        /// 2. 空值映射为 <see cref="RelicEffectType.None"/> 并输出告警；
        /// 3. 未知值映射为 <see cref="RelicEffectType.Custom"/> 并输出可读告警，不抛异常。
        /// </summary>
        public static RelicEffectType ParseOrCustom(string raw, out string warning)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                warning = "Relic effectType is null or whitespace; mapped to RelicEffectType.None.";
                return RelicEffectType.None;
            }

            string trimmed = raw.Trim();
            if (!IsNumericToken(trimmed)
                && Enum.TryParse(trimmed, ignoreCase: true, out RelicEffectType parsed)
                && Enum.IsDefined(typeof(RelicEffectType), parsed))
            {
                warning = null;
                return parsed;
            }

            warning = $"Unknown RelicEffectType '{trimmed}'; mapped to RelicEffectType.Custom (raw value preserved).";
            return RelicEffectType.Custom;
        }

        private static bool IsNumericToken(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            int start = (value[0] == '+' || value[0] == '-') ? 1 : 0;
            if (start >= value.Length)
            {
                return false;
            }

            for (int i = start; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// 遗物单条模块化触发效果定义（sealed 不可变只读值对象，纯 C#，零 UnityEngine 依赖）。
    /// 复用 <see cref="CombatTriggerTimingHelper.ParseOrCustom"/> 与 <see cref="CombatTargetSelectorHelper.ParseOrCustom"/>，
    /// 未知触发器/目标/效果类型均优雅降级为 Custom 并保留原始字符串。
    /// </summary>
    public sealed class RelicEffectEntry
    {
        private static readonly IReadOnlyDictionary<string, string> EmptyExtraParams =
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal));

        private readonly string _effectId;
        private readonly bool _isEnabled;
        private readonly CombatTriggerTiming _trigger;
        private readonly string _rawTrigger;
        private readonly CombatTargetSelector _targetScope;
        private readonly string _rawTargetScope;
        private readonly RelicEffectType _effectType;
        private readonly string _rawEffectType;
        private readonly string _keywordToken;
        private readonly double? _value;
        private readonly int? _duration;
        private readonly IReadOnlyDictionary<string, string> _extraParams;
        private readonly int? _roundMin;
        private readonly int? _roundMax;
        private readonly int? _roundEquals;
        private readonly int? _maxTriggersPerRound;
        private readonly int? _maxTriggersPerBattle;
        private readonly string _triggerSideFilter;

        /// <summary>效果条目在所属遗物内的唯一标识。</summary>
        public string EffectId => _effectId;

        /// <summary>是否启用该条效果（默认 true）。</summary>
        public bool IsEnabled => _isEnabled;

        /// <summary>解析后的战斗触发时机（未知时降级为 Custom）。</summary>
        public CombatTriggerTiming Trigger => _trigger;

        /// <summary>原始触发器字符串（便于前向兼容与诊断日志）。</summary>
        public string RawTrigger => _rawTrigger;

        /// <summary>解析后的空间目标选择器（未知时降级为 Custom）。</summary>
        public CombatTargetSelector TargetScope => _targetScope;

        /// <summary>原始目标范围字符串。</summary>
        public string RawTargetScope => _rawTargetScope;

        /// <summary>解析后的效果类型（未知时降级为 Custom）。</summary>
        public RelicEffectType EffectType => _effectType;

        /// <summary>原始效果类型字符串。</summary>
        public string RawEffectType => _rawEffectType;

        /// <summary>词条令牌（如【暴击提升-15】或 暴击提升-15，可选）。</summary>
        public string KeywordToken => _keywordToken;

        /// <summary>数值参数（可选，缺省时可由 keywordToken 中解析）。</summary>
        public double? Value => _value;

        /// <summary>持续回合/次数参数（可选，非负整数）。</summary>
        public int? Duration => _duration;

        /// <summary>扩展键值参数只读字典（默认空字典）。</summary>
        public IReadOnlyDictionary<string, string> ExtraParams => _extraParams;

        /// <summary>可选最小触发大回合序号（含，支持顶层或 extraParams["roundMin"]）。</summary>
        public int? RoundMin => _roundMin;

        /// <summary>可选最大触发大回合序号（含，支持顶层或 extraParams["roundMax"]）。</summary>
        public int? RoundMax => _roundMax;

        /// <summary>可选精确触发大回合序号（支持顶层或 extraParams["roundEquals"]）。</summary>
        public int? RoundEquals => _roundEquals;

        /// <summary>可选单大回合最大触发次数上限（支持顶层或 extraParams["maxTriggersPerRound"]）。</summary>
        public int? MaxTriggersPerRound => _maxTriggersPerRound;

        /// <summary>可选单场战斗最大触发次数上限（支持顶层或 extraParams["maxTriggersPerBattle"]）。</summary>
        public int? MaxTriggersPerBattle => _maxTriggersPerBattle;

        /// <summary>可选触发阵营过滤标识（如 PlayerOnly / EnemyOnly / PlayerAttacker / EnemyAttacker / Any）。</summary>
        public string TriggerSideFilter => _triggerSideFilter;

        public RelicEffectEntry(
            string effectId,
            CombatTriggerTiming trigger,
            CombatTargetSelector targetScope,
            RelicEffectType effectType,
            bool isEnabled = true,
            string rawTrigger = null,
            string rawTargetScope = null,
            string rawEffectType = null,
            string keywordToken = null,
            double? value = null,
            int? duration = null,
            IReadOnlyDictionary<string, string> extraParams = null,
            int? roundMin = null,
            int? roundMax = null,
            int? roundEquals = null,
            int? maxTriggersPerRound = null,
            int? maxTriggersPerBattle = null,
            string triggerSideFilter = null)
        {
            if (effectId == null)
            {
                throw new ArgumentNullException(nameof(effectId));
            }

            if (string.IsNullOrWhiteSpace(effectId))
            {
                throw new ArgumentException("EffectId cannot be empty or whitespace.", nameof(effectId));
            }

            if (!Enum.IsDefined(typeof(CombatTriggerTiming), trigger))
            {
                throw new ArgumentOutOfRangeException(nameof(trigger), trigger, "Invalid CombatTriggerTiming value.");
            }

            if (!Enum.IsDefined(typeof(CombatTargetSelector), targetScope))
            {
                throw new ArgumentOutOfRangeException(nameof(targetScope), targetScope, "Invalid CombatTargetSelector value.");
            }

            if (!Enum.IsDefined(typeof(RelicEffectType), effectType))
            {
                throw new ArgumentOutOfRangeException(nameof(effectType), effectType, "Invalid RelicEffectType value.");
            }

            if (value.HasValue && (double.IsNaN(value.Value) || double.IsInfinity(value.Value)))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "RelicEffectEntry value must be a finite number.");
            }

            if (duration.HasValue && duration.Value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(duration), duration, "RelicEffectEntry duration must be >= 0.");
            }

            if (roundMin.HasValue && roundMin.Value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(roundMin), roundMin, "RelicEffectEntry roundMin must be >= 1.");
            }

            if (roundMax.HasValue && roundMax.Value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(roundMax), roundMax, "RelicEffectEntry roundMax must be >= 1.");
            }

            if (roundMin.HasValue && roundMax.HasValue && roundMin.Value > roundMax.Value)
            {
                throw new ArgumentException("RelicEffectEntry roundMin cannot be greater than roundMax.", nameof(roundMin));
            }

            if (roundEquals.HasValue && roundEquals.Value < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(roundEquals), roundEquals, "RelicEffectEntry roundEquals must be >= 1.");
            }

            if (maxTriggersPerRound.HasValue && maxTriggersPerRound.Value < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxTriggersPerRound),
                    maxTriggersPerRound,
                    "RelicEffectEntry maxTriggersPerRound must be >= 0.");
            }

            if (maxTriggersPerBattle.HasValue && maxTriggersPerBattle.Value < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxTriggersPerBattle),
                    maxTriggersPerBattle,
                    "RelicEffectEntry maxTriggersPerBattle must be >= 0.");
            }

            _effectId = effectId.Trim();
            _isEnabled = isEnabled;
            _trigger = trigger;
            _rawTrigger = string.IsNullOrWhiteSpace(rawTrigger) ? trigger.ToString() : rawTrigger.Trim();
            _targetScope = targetScope;
            _rawTargetScope = string.IsNullOrWhiteSpace(rawTargetScope) ? targetScope.ToString() : rawTargetScope.Trim();
            _effectType = effectType;
            _rawEffectType = string.IsNullOrWhiteSpace(rawEffectType) ? effectType.ToString() : rawEffectType.Trim();
            _keywordToken = string.IsNullOrWhiteSpace(keywordToken) ? string.Empty : keywordToken.Trim();
            _value = value;
            _duration = duration;

            if (extraParams == null || extraParams.Count == 0)
            {
                _extraParams = EmptyExtraParams;
            }
            else
            {
                var copy = new Dictionary<string, string>(extraParams.Count, StringComparer.Ordinal);
                foreach (KeyValuePair<string, string> kv in extraParams)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key))
                    {
                        copy[kv.Key.Trim()] = kv.Value ?? string.Empty;
                    }
                }

                _extraParams = copy.Count == 0
                    ? EmptyExtraParams
                    : new ReadOnlyDictionary<string, string>(copy);
            }

            _roundMin = roundMin ?? TryParseExtraParamInt(_extraParams, "roundMin", minAllowed: 1);
            _roundMax = roundMax ?? TryParseExtraParamInt(_extraParams, "roundMax", minAllowed: 1);
            _roundEquals = roundEquals ?? TryParseExtraParamInt(_extraParams, "roundEquals", minAllowed: 1);
            _maxTriggersPerRound = maxTriggersPerRound ?? TryParseExtraParamInt(_extraParams, "maxTriggersPerRound", minAllowed: 0);
            _maxTriggersPerBattle = maxTriggersPerBattle ?? TryParseExtraParamInt(_extraParams, "maxTriggersPerBattle", minAllowed: 0);

            if (!string.IsNullOrWhiteSpace(triggerSideFilter))
            {
                _triggerSideFilter = triggerSideFilter.Trim();
            }
            else if (_extraParams.TryGetValue("triggerSideFilter", out string rawSide) && !string.IsNullOrWhiteSpace(rawSide))
            {
                _triggerSideFilter = rawSide.Trim();
            }
            else
            {
                _triggerSideFilter = string.Empty;
            }
        }

        private static int? TryParseExtraParamInt(
            IReadOnlyDictionary<string, string> extraParams,
            string key,
            int minAllowed)
        {
            if (extraParams == null || !extraParams.TryGetValue(key, out string raw) || string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
                && parsed >= minAllowed)
            {
                return parsed;
            }

            return null;
        }

        /// <summary>
        /// 从原始字符串构造 <see cref="RelicEffectEntry"/>，复用统一解析器对未知触发器/目标/效果优雅降级为 Custom 并输出诊断告警。
        /// </summary>
        public static RelicEffectEntry FromRaw(
            string effectId,
            string rawTrigger,
            string rawTargetScope,
            string rawEffectType,
            out IReadOnlyList<string> warnings,
            bool isEnabled = true,
            string keywordToken = null,
            double? value = null,
            int? duration = null,
            IReadOnlyDictionary<string, string> extraParams = null,
            int? roundMin = null,
            int? roundMax = null,
            int? roundEquals = null,
            int? maxTriggersPerRound = null,
            int? maxTriggersPerBattle = null,
            string triggerSideFilter = null)
        {
            var warningList = new List<string>();

            CombatTriggerTiming trigger = CombatTriggerTimingHelper.ParseOrCustom(rawTrigger, out string triggerWarning);
            if (!string.IsNullOrEmpty(triggerWarning))
            {
                warningList.Add(triggerWarning);
            }

            CombatTargetSelector targetScope = CombatTargetSelectorHelper.ParseOrCustom(rawTargetScope, out string targetWarning);
            if (!string.IsNullOrEmpty(targetWarning))
            {
                warningList.Add(targetWarning);
            }

            RelicEffectType effectType = RelicEffectTypeHelper.ParseOrCustom(rawEffectType, out string effectWarning);
            if (!string.IsNullOrEmpty(effectWarning))
            {
                warningList.Add(effectWarning);
            }

            warnings = warningList.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warningList.ToArray());

            return new RelicEffectEntry(
                effectId: effectId,
                trigger: trigger,
                targetScope: targetScope,
                effectType: effectType,
                isEnabled: isEnabled,
                rawTrigger: rawTrigger,
                rawTargetScope: rawTargetScope,
                rawEffectType: rawEffectType,
                keywordToken: keywordToken,
                value: value,
                duration: duration,
                extraParams: extraParams,
                roundMin: roundMin,
                roundMax: roundMax,
                roundEquals: roundEquals,
                maxTriggersPerRound: maxTriggersPerRound,
                maxTriggersPerBattle: maxTriggersPerBattle,
                triggerSideFilter: triggerSideFilter);
        }
    }
}
