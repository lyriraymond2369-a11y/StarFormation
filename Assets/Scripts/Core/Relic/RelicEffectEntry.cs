using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
        Custom = 4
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
            IReadOnlyDictionary<string, string> extraParams = null)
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
            IReadOnlyDictionary<string, string> extraParams = null)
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
                extraParams: extraParams);
        }
    }
}
