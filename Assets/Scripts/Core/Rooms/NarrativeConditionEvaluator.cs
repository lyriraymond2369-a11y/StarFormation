using System;
using System.Collections.Generic;
using System.Globalization;
using StarGrid.Core.Character;
using StarGrid.Core.Draft;

namespace StarGrid.Core.Rooms
{
    /// <summary>
    /// 叙事条件求值用的只读在队角色快照（纯 C#，零 UnityEngine 依赖）。
    /// </summary>
    public sealed class NarrativePartyUnitInfo
    {
        public string UnitId { get; }
        public RoleType RoleType { get; }
        public bool IsAlive { get; }
        public int CurrentHp { get; }
        public int MaxHp { get; }
        public string Faction { get; }
        public string OriginTag { get; }

        public NarrativePartyUnitInfo(
            string unitId,
            RoleType roleType = RoleType.Balanced,
            bool isAlive = true,
            int currentHp = 100,
            int maxHp = 100,
            string faction = null,
            string originTag = null)
        {
            UnitId = string.IsNullOrWhiteSpace(unitId) ? string.Empty : unitId.Trim();
            RoleType = roleType;
            IsAlive = isAlive;
            MaxHp = maxHp < 0 ? 0 : maxHp;
            CurrentHp = currentHp < 0 ? 0 : (currentHp > MaxHp && MaxHp > 0 ? MaxHp : currentHp);
            Faction = string.IsNullOrWhiteSpace(faction) ? null : faction.Trim();
            OriginTag = string.IsNullOrWhiteSpace(originTag) ? null : originTag.Trim();
        }

        public static NarrativePartyUnitInfo FromCharacter(ICharacterBase unit, CharacterDefinition definition = null)
        {
            if (unit == null)
            {
                throw new ArgumentNullException(nameof(unit));
            }

            return new NarrativePartyUnitInfo(
                unitId: unit.InstanceId,
                roleType: unit.RoleType,
                isAlive: unit.IsAlive,
                currentHp: unit.CurrentHp,
                maxHp: unit.MaxHp,
                faction: definition?.Faction,
                originTag: definition?.OriginTag);
        }
    }

    /// <summary>
    /// 叙事条件求值上下文快照（纯 C#，只读接收编队、遗物、Buff、货币、已见线程与自定义标签）。
    /// </summary>
    public sealed class NarrativeEvaluationContext
    {
        public static readonly NarrativeEvaluationContext Empty = new NarrativeEvaluationContext();

        public IReadOnlyList<NarrativePartyUnitInfo> PartyUnits { get; }
        public IReadOnlyCollection<string> OwnedRelicIds { get; }
        public IReadOnlyCollection<string> OwnedBuffIds { get; }
        public int Currency { get; }
        public IReadOnlyCollection<string> SeenThreadIds { get; }
        public IReadOnlyCollection<string> CustomTags { get; }

        public NarrativeEvaluationContext(
            IReadOnlyList<NarrativePartyUnitInfo> partyUnits = null,
            IEnumerable<string> ownedRelicIds = null,
            IEnumerable<string> ownedBuffIds = null,
            int currency = 0,
            IEnumerable<string> seenThreadIds = null,
            IEnumerable<string> customTags = null)
        {
            PartyUnits = CopyUnits(partyUnits);
            OwnedRelicIds = CopySet(ownedRelicIds);
            OwnedBuffIds = CopySet(ownedBuffIds);
            Currency = currency < 0 ? 0 : currency;
            SeenThreadIds = CopySet(seenThreadIds);
            CustomTags = CopySet(customTags);
        }

        private static IReadOnlyList<NarrativePartyUnitInfo> CopyUnits(IReadOnlyList<NarrativePartyUnitInfo> source)
        {
            if (source == null || source.Count == 0)
            {
                return Array.Empty<NarrativePartyUnitInfo>();
            }

            var list = new List<NarrativePartyUnitInfo>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                if (source[i] != null)
                {
                    list.Add(source[i]);
                }
            }

            return list.Count == 0 ? Array.Empty<NarrativePartyUnitInfo>() : Array.AsReadOnly(list.ToArray());
        }

        private static HashSet<string> CopySet(IEnumerable<string> source)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (source == null)
            {
                return set;
            }

            foreach (string item in source)
            {
                if (!string.IsNullOrWhiteSpace(item))
                {
                    set.Add(item.Trim());
                }
            }

            return set;
        }
    }

    /// <summary>
    /// 叙事条件求值结果（含是否满足、中文未满足原因及未知前缀的非阻断告警）。
    /// </summary>
    public sealed class NarrativeConditionResult
    {
        public static readonly NarrativeConditionResult Satisfied =
            new NarrativeConditionResult(true, Array.Empty<string>(), Array.Empty<string>());

        public bool IsSatisfied { get; }
        public IReadOnlyList<string> UnsatisfiedReasons { get; }
        public IReadOnlyList<string> Warnings { get; }
        public string PrimaryReason => UnsatisfiedReasons.Count > 0 ? UnsatisfiedReasons[0] : string.Empty;

        public NarrativeConditionResult(
            bool isSatisfied,
            IReadOnlyList<string> unsatisfiedReasons,
            IReadOnlyList<string> warnings)
        {
            IsSatisfied = isSatisfied;
            UnsatisfiedReasons = unsatisfiedReasons ?? Array.Empty<string>();
            Warnings = warnings ?? Array.Empty<string>();
        }
    }

    /// <summary>
    /// T49 统一叙事条件求值器（纯 C#，零 UnityEngine 依赖）：
    /// 解析 conditionTags 的 key:value 语法（多标签默认 AND），并向后兼容旧单字符串 requirementTag（含 has_scout）。
    /// 对未知前缀安全求值为 false 并产出可读 warning，绝不抛异常阻断流程。
    /// </summary>
    public static class NarrativeConditionEvaluator
    {
        public const string LegacyScoutTag = "has_scout";
        private const string LegacyScoutUnitId = "星灵_疾风落叶";

        /// <summary>
        /// 求值一组 conditionTags（可选叠加旧 requirementTag），全部满足返回 IsSatisfied == true。
        /// </summary>
        public static NarrativeConditionResult Evaluate(
            NarrativeEvaluationContext context,
            IReadOnlyList<string> conditionTags,
            string legacyRequirementTag = null)
        {
            var merged = new List<string>();
            if (!string.IsNullOrWhiteSpace(legacyRequirementTag))
            {
                merged.Add(legacyRequirementTag.Trim());
            }

            if (conditionTags != null)
            {
                for (int i = 0; i < conditionTags.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(conditionTags[i]))
                    {
                        merged.Add(conditionTags[i].Trim());
                    }
                }
            }

            if (merged.Count == 0)
            {
                return NarrativeConditionResult.Satisfied;
            }

            NarrativeEvaluationContext effectiveContext = context ?? NarrativeEvaluationContext.Empty;
            var reasons = new List<string>();
            var warnings = new List<string>();

            for (int i = 0; i < merged.Count; i++)
            {
                string tag = merged[i];
                if (!EvaluateSingleTag(effectiveContext, tag, out string reason, out string warning))
                {
                    reasons.Add(reason);
                }

                if (!string.IsNullOrEmpty(warning))
                {
                    warnings.Add(warning);
                }
            }

            if (reasons.Count == 0 && warnings.Count == 0)
            {
                return NarrativeConditionResult.Satisfied;
            }

            return new NarrativeConditionResult(
                isSatisfied: reasons.Count == 0,
                unsatisfiedReasons: reasons.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(reasons.ToArray()),
                warnings: warnings.Count == 0 ? Array.Empty<string>() : Array.AsReadOnly(warnings.ToArray()));
        }

        /// <summary>快捷布尔求值入口。</summary>
        public static bool IsSatisfied(
            NarrativeEvaluationContext context,
            IReadOnlyList<string> conditionTags,
            string legacyRequirementTag = null)
        {
            return Evaluate(context, conditionTags, legacyRequirementTag).IsSatisfied;
        }

        private static bool EvaluateSingleTag(
            NarrativeEvaluationContext ctx,
            string tag,
            out string unsatisfiedReason,
            out string warning)
        {
            unsatisfiedReason = string.Empty;
            warning = string.Empty;

            // 0. T61 特殊事件角色获取授权词条（allow_recruit / grant_character）属于事件能力声明而非玩家门槛，直接放行
            if (CharacterAcquisitionGuard.IsSpecialRecruitTag(tag))
            {
                return true;
            }

            // 1. 兼容旧标签 has_scout：显式标签或存活编队中含任意 Speedster / 星灵_疾风落叶
            if (StringComparer.Ordinal.Equals(tag, LegacyScoutTag))
            {
                if (ContainsInCollection(ctx.CustomTags, LegacyScoutTag) || HasAliveScout(ctx.PartyUnits))
                {
                    return true;
                }

                unsatisfiedReason = "需要编队中存在存活的高速侦察星灵（如疾风·落叶）";
                return false;
            }

            int colonIndex = tag.IndexOf(':');
            if (colonIndex <= 0 || colonIndex >= tag.Length - 1)
            {
                // 兼容其它无冒号旧自定义标签（存在于 CustomTags 即放行）
                if (ContainsInCollection(ctx.CustomTags, tag))
                {
                    return true;
                }

                warning = $"Unknown or malformed conditionTag '{tag}'; evaluated as false.";
                unsatisfiedReason = $"未满足条件标签：{tag}";
                return false;
            }

            string key = tag.Substring(0, colonIndex).Trim();
            string value = tag.Substring(colonIndex + 1).Trim();

            switch (key)
            {
                case "unit_in_party":
                    if (HasAliveUnit(ctx.PartyUnits, value))
                    {
                        return true;
                    }

                    unsatisfiedReason = $"需要【{value}】在队且存活";
                    return false;

                case "faction_in_party":
                    if (HasAliveFaction(ctx.PartyUnits, value))
                    {
                        return true;
                    }

                    unsatisfiedReason = $"需要阵营【{value}】角色在队";
                    return false;

                case "origin_in_party":
                    if (HasAliveOrigin(ctx.PartyUnits, value))
                    {
                        return true;
                    }

                    unsatisfiedReason = $"需要同源构体【{value}】在队";
                    return false;

                case "has_relic":
                    if (ContainsInCollection(ctx.OwnedRelicIds, value))
                    {
                        return true;
                    }

                    unsatisfiedReason = $"需要持有遗物【{value}】";
                    return false;

                case "has_buff":
                    if (ContainsInCollection(ctx.OwnedBuffIds, value))
                    {
                        return true;
                    }

                    unsatisfiedReason = $"需要已激活祝福【{value}】";
                    return false;

                case "party_avg_hp_below":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double threshold)
                        || double.IsNaN(threshold)
                        || double.IsInfinity(threshold))
                    {
                        warning = $"Invalid numeric threshold in conditionTag '{tag}'; evaluated as false.";
                        unsatisfiedReason = $"条件阈值格式无效：{tag}";
                        return false;
                    }

                    if (TryComputeAliveAverageHpRatio(ctx.PartyUnits, out double avgRatio) && avgRatio < threshold)
                    {
                        return true;
                    }

                    int pct = (int)Math.Round(threshold * 100.0, MidpointRounding.AwayFromZero);
                    unsatisfiedReason = $"需要存活编队平均生命低于 {pct}%";
                    return false;

                case "currency_at_least":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int requiredAmount))
                    {
                        warning = $"Invalid integer amount in conditionTag '{tag}'; evaluated as false.";
                        unsatisfiedReason = $"货币条件数值无效：{tag}";
                        return false;
                    }

                    if (ctx.Currency >= requiredAmount)
                    {
                        return true;
                    }

                    unsatisfiedReason = $"需要至少 {requiredAmount} 星尘货币（当前 {ctx.Currency}）";
                    return false;

                case "thread_seen":
                    if (ContainsInCollection(ctx.SeenThreadIds, value))
                    {
                        return true;
                    }

                    unsatisfiedReason = $"尚未触发前置线索【{value}】";
                    return false;

                default:
                    warning = $"Unknown conditionTag prefix '{key}' in '{tag}'; evaluated as false.";
                    unsatisfiedReason = $"未知条件标签：{tag}";
                    return false;
            }
        }

        private static bool HasAliveScout(IReadOnlyList<NarrativePartyUnitInfo> units)
        {
            for (int i = 0; i < units.Count; i++)
            {
                NarrativePartyUnitInfo u = units[i];
                if (u.IsAlive
                    && (u.RoleType == RoleType.Speedster
                        || StringComparer.Ordinal.Equals(u.UnitId, LegacyScoutUnitId)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAliveUnit(IReadOnlyList<NarrativePartyUnitInfo> units, string unitId)
        {
            for (int i = 0; i < units.Count; i++)
            {
                NarrativePartyUnitInfo u = units[i];
                if (u.IsAlive && StringComparer.Ordinal.Equals(u.UnitId, unitId))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAliveFaction(IReadOnlyList<NarrativePartyUnitInfo> units, string faction)
        {
            for (int i = 0; i < units.Count; i++)
            {
                NarrativePartyUnitInfo u = units[i];
                if (u.IsAlive && StringComparer.Ordinal.Equals(u.Faction, faction))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAliveOrigin(IReadOnlyList<NarrativePartyUnitInfo> units, string originTag)
        {
            for (int i = 0; i < units.Count; i++)
            {
                NarrativePartyUnitInfo u = units[i];
                if (u.IsAlive && StringComparer.Ordinal.Equals(u.OriginTag, originTag))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryComputeAliveAverageHpRatio(IReadOnlyList<NarrativePartyUnitInfo> units, out double averageRatio)
        {
            double sum = 0.0;
            int count = 0;
            for (int i = 0; i < units.Count; i++)
            {
                NarrativePartyUnitInfo u = units[i];
                if (u.IsAlive && u.MaxHp > 0)
                {
                    sum += (double)u.CurrentHp / u.MaxHp;
                    count++;
                }
            }

            if (count == 0)
            {
                averageRatio = 1.0;
                return false;
            }

            averageRatio = sum / count;
            return true;
        }

        private static bool ContainsInCollection(IReadOnlyCollection<string> collection, string target)
        {
            if (collection == null || collection.Count == 0 || string.IsNullOrEmpty(target))
            {
                return false;
            }

            foreach (string item in collection)
            {
                if (StringComparer.Ordinal.Equals(item, target))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
