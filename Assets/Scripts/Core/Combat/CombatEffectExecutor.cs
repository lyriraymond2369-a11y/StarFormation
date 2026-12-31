using System;
using System.Collections.Generic;
using System.Globalization;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// Core 通用战斗效果执行器（纯 C#，零 UnityEngine 依赖）：
    /// 收口并统一房间规则执行器、遗物效果执行器以及后续技能/事件系统共用的基础效果原语：
    /// 词条令牌解析与状态施加（ApplyKeywordStatus）、护盾施加（AddShield）、大招点数增减（ModifyPoints）、
    /// 治疗（HealUnit）与直接伤害（DealDirectDamage），并提供统一可读性事件输出辅助方法。
    /// </summary>
    public static class CombatEffectExecutor
    {
        /// <summary>T74 预留【插队】词条唯一 ID（待批量词条落盘时注册至 KeywordCatalog / kw_cut_in.json）。</summary>
        public const string CutInKeywordId = "kw_cut_in";

        /// <summary>T74 预留【插队】词条展示名。</summary>
        public const string CutInKeywordDisplayName = "插队";

        /// <summary>
        /// 构造【插队】标准词条定义（预留注册接口，不改变当前磁盘 70 份 Keywords/ 数量，供后续统一合入 KeywordCatalog）。
        /// </summary>
        public static KeywordDefinition CreateCutInKeywordDefinition()
        {
            return new KeywordDefinition(
                id: CutInKeywordId,
                displayName: CutInKeywordDisplayName,
                category: KeywordCategory.Special,
                shortDescription: "不可叠层（上限 1 层）：获得后在当前行动结算完毕、下一待行动角色开始前立刻置顶获得 1 个独立完整小回合，触发后立即消耗并正常结算自身回合类状态衰减。",
                isStackable: false,
                relatedKeywordIds: new[] { "kw_assist_attack", "kw_extra_turn" });
        }
        /// <summary>
        /// 解析【词条-数值】或“词条-数值”/纯词条令牌。
        /// 若令牌不含有效数值后缀，则回退到 fallbackValue（四舍五入取整，无回退时为 0）。
        /// </summary>
        public static bool TryParseKeywordToken(
            string rawToken,
            double? fallbackValue,
            out string keywordName,
            out int value)
        {
            string trimmed = rawToken == null ? string.Empty : rawToken.Trim();
            if (trimmed.Length >= 2 && trimmed[0] == '【' && trimmed[trimmed.Length - 1] == '】')
            {
                trimmed = trimmed.Substring(1, trimmed.Length - 2).Trim();
            }

            if (string.IsNullOrEmpty(trimmed))
            {
                keywordName = string.Empty;
                value = 0;
                return false;
            }

            int dashIndex = trimmed.IndexOf('-');
            if (dashIndex > 0 && dashIndex < trimmed.Length - 1)
            {
                string prefix = trimmed.Substring(0, dashIndex).Trim();
                string suffix = trimmed.Substring(dashIndex + 1).Trim();
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    keywordName = prefix;
                    value = parsed;
                    return !string.IsNullOrEmpty(keywordName);
                }
            }

            keywordName = trimmed;
            value = fallbackValue.HasValue
                ? (int)Math.Round(fallbackValue.Value, MidpointRounding.AwayFromZero)
                : 0;
            return !string.IsNullOrEmpty(keywordName);
        }

        /// <summary>
        /// 将百分比或小数比例统一归一化为 [0, +inf) 比例值（>1.0 视为百分数并除以 100；非法或非正数返回 0）。
        /// </summary>
        public static double NormalizePercentRatio(double rawValue)
        {
            if (double.IsNaN(rawValue) || double.IsInfinity(rawValue) || rawValue <= 0.0)
            {
                return 0.0;
            }

            return rawValue > 1.0 ? rawValue / 100.0 : rawValue;
        }

        /// <summary>
        /// 对目标列表解析并施加【词条-数值】效果。
        /// 返回 true 表示该词条已被通用执行器识别并处理；返回 false 表示令牌无法解析或词条尚未实现（供调用方记录降级告警）。
        /// onApplied 回调签名：(target, keywordName, rawAmount, finalAmount)，仅在单目标实际生效时触发。
        /// </summary>
        public static bool ApplyKeywordStatus(
            IReadOnlyList<ICharacterBase> targets,
            string rawKeywordToken,
            double? fallbackValue = null,
            CombatEffectContext context = null,
            Action<ICharacterBase, string, int, int> onApplied = null,
            int? valueOverride = null)
        {
            if (!TryParseKeywordToken(rawKeywordToken, fallbackValue, out string keywordName, out int parsedValue))
            {
                return false;
            }

            int effectiveValue = valueOverride ?? parsedValue;
            return ApplyParsedKeywordStatus(targets, keywordName, effectiveValue, context, onApplied);
        }

        /// <summary>判定指定词条名或 ID 是否属于“仅限战斗开始阶段（OnBattleStart）”的速度词条。</summary>
        public static bool IsBattleStartOnlySpeedKeyword(string keywordNameOrId)
        {
            if (string.IsNullOrWhiteSpace(keywordNameOrId))
            {
                return false;
            }

            string trimmed = keywordNameOrId.Trim();
            return StringComparer.Ordinal.Equals(trimmed, "速度提升")
                || StringComparer.Ordinal.Equals(trimmed, "速度降低")
                || StringComparer.Ordinal.Equals(trimmed, "kw_spd_up")
                || StringComparer.Ordinal.Equals(trimmed, "kw_spd_down");
        }

        /// <summary>
        /// 校验当前执行上下文是否允许施加【速度提升-X】/【速度降低-X】：
        /// 仅允许在战斗开始前/战斗开始时（<see cref="CombatTriggerTiming.OnBattleStart"/> 且 RoundIndex &lt;= 0）生效；
        /// 战斗进行中（回合内/受击/行动后）严禁动态获得。
        /// </summary>
        public static bool CanApplySpeedKeywordInContext(CombatEffectContext context)
        {
            if (context == null)
            {
                return true;
            }

            return context.Timing == CombatTriggerTiming.OnBattleStart && context.RoundIndex <= 0;
        }

        /// <summary>
        /// 对已解析的词条名与数值执行目标施加；返回 true 表示词条已支持，false 表示未实现。
        /// </summary>
        public static bool ApplyParsedKeywordStatus(
            IReadOnlyList<ICharacterBase> targets,
            string keywordName,
            int effectiveValue,
            CombatEffectContext context = null,
            Action<ICharacterBase, string, int, int> onApplied = null)
        {
            if (string.IsNullOrWhiteSpace(keywordName))
            {
                return false;
            }

            if (targets == null || targets.Count == 0)
            {
                return IsSupportedKeyword(keywordName);
            }

            if (StringComparer.Ordinal.Equals(keywordName, "攻击提升"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int delta = target.ApplyAttackUpFlat(effectiveValue);
                        if (delta > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, delta);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "攻击降低"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int delta = target.ApplyAttackDownFlat(effectiveValue);
                        if (delta > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, delta);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "防御提升"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int delta = target.ApplyDefenseUpFlat(effectiveValue);
                        if (delta > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, delta);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "防御降低"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int delta = target.ApplyDefenseDownFlat(effectiveValue);
                        if (delta > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, delta);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "速度提升"))
            {
                if (!CanApplySpeedKeywordInContext(context))
                {
                    context.ReportDiagnostic(
                        $"[CombatEffectExecutor] Keyword '{keywordName}' is battle-start-only (OnBattleStart, round 0) and forbidden during active combat (timing={context.Timing}, round={context.RoundIndex}); ignored.");
                    return true;
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int delta = target.ApplySpeedUpFlat(effectiveValue);
                        if (delta > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, delta);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "速度降低"))
            {
                if (!CanApplySpeedKeywordInContext(context))
                {
                    context.ReportDiagnostic(
                        $"[CombatEffectExecutor] Keyword '{keywordName}' is battle-start-only (OnBattleStart, round 0) and forbidden during active combat (timing={context.Timing}, round={context.RoundIndex}); ignored.");
                    return true;
                }

                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int delta = target.ApplySpeedDownFlat(effectiveValue);
                        if (delta > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, delta);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "固伤提升"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int delta = target.ApplyFlatDamageUp(effectiveValue);
                        if (delta > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, delta);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "固伤降低"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int delta = target.ApplyFlatDamageDown(effectiveValue);
                        if (delta > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, delta);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "暴击提升"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyCritRateBoostPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "暴伤提升"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyCritDamageBoostPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "破击提升"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyPierceRateBoostPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "伤害提升"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyDamageUpPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "受伤降低"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyDamageTakenDownPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "受伤提升"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyDamageTakenUpPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "伤害降低"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyDamageDownPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "暴击降低"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyCritRateDownPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "暴伤降低"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyCritDamageDownPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "暴击乏力"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        target.ApplyCritFatigue(effectiveValue);
                        onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "破击降低"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyPierceRateDownPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "破击乏力"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        target.ApplyPierceFatigue(effectiveValue);
                        onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "格挡削弱"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyBlockRateDownPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "疗愈衰减"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyHealReductionPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "格挡强化"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        double added = target.ApplyBlockRateBoostPercent(effectiveValue);
                        if (added > 0.0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "格挡之力"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        target.ApplyBlockPower(effectiveValue / 100.0);
                        onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "暴击蓄力"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        target.ApplyCritCharge(effectiveValue);
                        onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "破击蓄力"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        target.ApplyPierceCharge(effectiveValue / 100.0);
                        onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "战役激增"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        target.ApplyBattleSurge(effectiveValue);
                        onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "生命提升"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int hpBefore = target.MaxHp;
                        target.ApplyHpBoostPercent(effectiveValue);
                        int delta = Math.Max(0, target.MaxHp - hpBefore);
                        onApplied?.Invoke(target, keywordName, effectiveValue, delta);
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "生命补给"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int healed = HealUnit(target, effectiveValue);
                        if (healed > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, healed);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "生命恢复"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int healed = HealUnitByMaxHpPercent(target, effectiveValue / 100.0);
                        if (healed > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, healed);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "护盾"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int gained = AddShield(target, effectiveValue);
                        if (gained > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, gained);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "灵盾"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int shield = CharacterPassiveRuntime.CalculateSpiritShieldAmount(target.MaxHp, effectiveValue);
                        if (shield > 0)
                        {
                            int gained = AddShield(target, shield);
                            if (gained > 0)
                            {
                                onApplied?.Invoke(target, keywordName, effectiveValue, gained);
                            }
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "点数获取"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int gained = ModifyPoints(target, effectiveValue);
                        if (gained > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, gained);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "点数降低"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        int delta = ModifyPoints(target, -effectiveValue);
                        int lost = Math.Max(0, -delta);
                        if (lost > 0)
                        {
                            onApplied?.Invoke(target, keywordName, effectiveValue, lost);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "点数储备"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        target.ApplyPointReserve();
                        onApplied?.Invoke(target, keywordName, 1, 1);
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "连携"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        bool triggered = context?.TriggerAssistAttack?.Invoke(target, null) ?? false;
                        if (triggered)
                        {
                            onApplied?.Invoke(target, keywordName, 1, 1);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "连携储备"))
            {
                int stacks = effectiveValue > 0 ? effectiveValue : 1;
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        int added = target.AddAssistReserve(stacks);
                        if (added > 0)
                        {
                            onApplied?.Invoke(target, keywordName, stacks, added);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "枷锁抵抗"))
            {
                int stacks = effectiveValue > 0 ? effectiveValue : 1;
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        int added = target.AddShackleResist(stacks);
                        if (added > 0)
                        {
                            onApplied?.Invoke(target, keywordName, stacks, added);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "回合获取"))
            {
                int turns = effectiveValue > 0 ? effectiveValue : 1;
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        int added = target.AddExtraTurns(turns);
                        if (added > 0)
                        {
                            onApplied?.Invoke(target, keywordName, turns, added);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, CutInKeywordDisplayName)
                || StringComparer.Ordinal.Equals(keywordName, CutInKeywordId))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        bool applied = context?.ApplyCutIn != null
                            ? context.ApplyCutIn(target)
                            : target.ApplyCutIn();
                        if (applied)
                        {
                            onApplied?.Invoke(target, CutInKeywordDisplayName, 1, 1);
                        }
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "隐身"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive)
                    {
                        target.ApplyStealth();
                        onApplied?.Invoke(target, keywordName, 1, 1);
                    }
                }

                return true;
            }

            if (StringComparer.Ordinal.Equals(keywordName, "死亡复生"))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ICharacterBase target = targets[i];
                    if (target != null && target.IsAlive && effectiveValue > 0)
                    {
                        target.AddDeathRevive(effectiveValue);
                        onApplied?.Invoke(target, keywordName, effectiveValue, effectiveValue);
                    }
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// 按固定数值为单个存活目标施加护盾，返回实际获得的护盾值。
        /// </summary>
        public static int AddShield(
            ICharacterBase target,
            int fixedAmount,
            Action<ICharacterBase, int, int> onApplied = null)
        {
            if (target == null || !target.IsAlive || fixedAmount <= 0)
            {
                return 0;
            }

            int gained = target.GainShield(fixedAmount);
            if (gained > 0)
            {
                onApplied?.Invoke(target, fixedAmount, gained);
            }

            return gained;
        }

        /// <summary>
        /// 按固定数值为多个存活目标施加护盾，返回累计获得的护盾总量。
        /// </summary>
        public static int AddShield(
            IReadOnlyList<ICharacterBase> targets,
            int fixedAmount,
            Action<ICharacterBase, int, int> onApplied = null)
        {
            if (targets == null || targets.Count == 0 || fixedAmount <= 0)
            {
                return 0;
            }

            int totalGained = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                totalGained += AddShield(targets[i], fixedAmount, onApplied);
            }

            return totalGained;
        }

        /// <summary>
        /// 按最大生命值比例（支持 0.15 或 15 两种格式）为单个存活目标施加护盾，返回实际获得的护盾值。
        /// </summary>
        public static int AddShieldByMaxHpPercent(
            ICharacterBase target,
            double maxHpPercentOrRatio,
            Action<ICharacterBase, int, int> onApplied = null)
        {
            if (target == null || !target.IsAlive)
            {
                return 0;
            }

            double ratio = NormalizePercentRatio(maxHpPercentOrRatio);
            if (ratio <= 0.0)
            {
                return 0;
            }

            int shieldAmount = (int)Math.Round(target.MaxHp * ratio, MidpointRounding.AwayFromZero);
            if (shieldAmount <= 0)
            {
                return 0;
            }

            return AddShield(target, shieldAmount, onApplied);
        }

        /// <summary>
        /// 按最大生命值比例为多个存活目标施加护盾，返回累计获得的护盾总量。
        /// </summary>
        public static int AddShieldByMaxHpPercent(
            IReadOnlyList<ICharacterBase> targets,
            double maxHpPercentOrRatio,
            Action<ICharacterBase, int, int> onApplied = null)
        {
            if (targets == null || targets.Count == 0)
            {
                return 0;
            }

            double ratio = NormalizePercentRatio(maxHpPercentOrRatio);
            if (ratio <= 0.0)
            {
                return 0;
            }

            int totalGained = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                totalGained += AddShieldByMaxHpPercent(targets[i], ratio, onApplied);
            }

            return totalGained;
        }

        /// <summary>
        /// 为单个存活目标增减大招点数（正数增加，负数扣除），返回实际带符号变化量。
        /// onApplied 回调签名：(target, requestedDelta, actualSignedDelta)。
        /// </summary>
        public static int ModifyPoints(
            ICharacterBase target,
            int delta,
            Action<ICharacterBase, int, int> onApplied = null)
        {
            if (target == null || !target.IsAlive || delta == 0)
            {
                return 0;
            }

            if (delta > 0)
            {
                int gained = target.GainUltimatePoints(delta);
                if (gained > 0)
                {
                    onApplied?.Invoke(target, delta, gained);
                }

                return gained;
            }

            int lost = target.LoseUltimatePoints(-delta);
            if (lost > 0)
            {
                onApplied?.Invoke(target, delta, -lost);
            }

            return -lost;
        }

        /// <summary>
        /// 为多个存活目标增减大招点数，返回累计带符号变化量。
        /// </summary>
        public static int ModifyPoints(
            IReadOnlyList<ICharacterBase> targets,
            int delta,
            Action<ICharacterBase, int, int> onApplied = null)
        {
            if (targets == null || targets.Count == 0 || delta == 0)
            {
                return 0;
            }

            int totalDelta = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                totalDelta += ModifyPoints(targets[i], delta, onApplied);
            }

            return totalDelta;
        }

        /// <summary>
        /// 按固定数值治疗单个存活目标，返回实际恢复生命值。
        /// </summary>
        public static int HealUnit(
            ICharacterBase target,
            int fixedAmount,
            Action<ICharacterBase, int, int> onApplied = null)
        {
            if (target == null || !target.IsAlive || fixedAmount <= 0)
            {
                return 0;
            }

            int healed = target.Heal(fixedAmount);
            if (healed > 0)
            {
                onApplied?.Invoke(target, fixedAmount, healed);
            }

            return healed;
        }

        /// <summary>
        /// 按最大生命值比例（支持 0.15 或 15 两种格式）治疗单个存活目标，返回实际恢复生命值。
        /// </summary>
        public static int HealUnitByMaxHpPercent(
            ICharacterBase target,
            double maxHpPercentOrRatio,
            Action<ICharacterBase, int, int> onApplied = null)
        {
            if (target == null || !target.IsAlive)
            {
                return 0;
            }

            double ratio = NormalizePercentRatio(maxHpPercentOrRatio);
            if (ratio <= 0.0)
            {
                return 0;
            }

            int healed = target.HealByMaxHpPercent(ratio);
            if (healed > 0)
            {
                int rawPercent = (int)Math.Round(ratio * 100.0, MidpointRounding.AwayFromZero);
                onApplied?.Invoke(target, rawPercent, healed);
            }

            return healed;
        }

        /// <summary>
        /// 对单个存活目标造成直接伤害（默认先由护盾吸收，可选无视护盾），返回实际扣除的生命值。
        /// onApplied 回调签名：(target, rawDamage, shieldAbsorbed, actualHpDamage)。
        /// </summary>
        public static int DealDirectDamage(
            ICharacterBase target,
            int rawDamage,
            bool bypassShield = false,
            Action<ICharacterBase, int, int, int> onApplied = null)
        {
            if (target == null || !target.IsAlive || rawDamage <= 0)
            {
                return 0;
            }

            int absorbed = bypassShield ? 0 : target.AbsorbDamageWithShield(rawDamage);
            int hpDamage = Math.Max(0, rawDamage - absorbed);
            int actualDamage = hpDamage > 0 ? target.TakeDamage(hpDamage) : 0;
            onApplied?.Invoke(target, rawDamage, absorbed, actualDamage);
            return actualDamage;
        }

        /// <summary>
        /// 按最大生命值比例（支持 0.10 或 10 两种格式）对单个存活目标造成直接伤害，返回实际扣除的生命值。
        /// </summary>
        public static int DealDirectDamageByMaxHpPercent(
            ICharacterBase target,
            double maxHpPercentOrRatio,
            bool bypassShield = false,
            Action<ICharacterBase, int, int, int> onApplied = null)
        {
            if (target == null || !target.IsAlive)
            {
                return 0;
            }

            double ratio = NormalizePercentRatio(maxHpPercentOrRatio);
            if (ratio <= 0.0)
            {
                return 0;
            }

            int rawDamage = (int)Math.Round(target.MaxHp * ratio, MidpointRounding.AwayFromZero);
            if (rawDamage <= 0)
            {
                return 0;
            }

            return DealDirectDamage(target, rawDamage, bypassShield, onApplied);
        }

        /// <summary>
        /// 统一构造并派发一条 BuffTriggered 可读性事件（供房间规则、遗物及后续通用效果调用）。
        /// </summary>
        public static void EmitBuffTriggeredEvent(
            CombatEffectContext context,
            ICharacterBase target,
            int rawAmount,
            int finalAmount,
            IReadOnlyList<string> triggerTags,
            string detailText,
            int shieldAbsorbed = 0,
            CombatEventKind eventKind = CombatEventKind.BuffTriggered)
        {
            if (context?.EmitCombatEvent == null || target == null)
            {
                return;
            }

            context.EmitCombatEvent(new BattleCombatEvent(
                roundIndex: context.RoundIndex,
                turnIndex: 0,
                firstMover: context.FirstMover,
                eventKind: eventKind,
                attackerSide: target.TeamSide,
                attackerId: target.InstanceId,
                attackerSlot: target.SlotIndex,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: rawAmount,
                finalAmount: finalAmount,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                detailText: detailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: shieldAbsorbed,
                shieldMax: target.MaxShield,
                hasElementStateSnapshot: true,
                targetAttachedElement: target.AttachedElement,
                targetIsFrozen: target.IsFrozen,
                targetIsStealthed: target.IsStealthed,
                targetIsFocused: target.HasFocus,
                targetIsShackled: target.IsSpiritShackled));
        }

        /// <summary>
        /// T87：移除指定单位身上的单条可逆转负面状态（用于【融合】逆转前先清除原负面，再施加目标正面增益）。
        /// 返回 true 表示已识别并执行移除；对于一次性扣除类（如【点数降低】）亦返回 true 以允许正常逆转补偿。
        /// </summary>
        public static bool RemoveParsedKeywordDebuff(
            ICharacterBase target,
            string keywordName,
            int amount)
        {
            if (target == null || !target.IsAlive || string.IsNullOrWhiteSpace(keywordName) || amount <= 0)
            {
                return false;
            }

            switch (keywordName.Trim())
            {
                case "受伤提升":
                    target.RemoveDamageTakenUpPercent(amount);
                    return true;
                case "伤害降低":
                    target.RemoveDamageDownPercent(amount);
                    return true;
                case "攻击降低":
                    target.ApplyAttackUpFlat(amount);
                    return true;
                case "防御降低":
                    target.ApplyDefenseUpFlat(amount);
                    return true;
                case "速度降低":
                    target.ApplySpeedUpFlat(amount);
                    return true;
                case "暴击降低":
                    target.RemoveCritRateDownPercent(amount);
                    return true;
                case "暴伤降低":
                    target.RemoveCritDamageDownPercent(amount);
                    return true;
                case "暴击乏力":
                    target.RemoveCritFatigue(amount);
                    return true;
                case "破击降低":
                    target.RemovePierceRateDownPercent(amount);
                    return true;
                case "破击乏力":
                    target.RemovePierceFatigue(amount);
                    return true;
                case "格挡削弱":
                    target.RemoveBlockRateDownPercent(amount);
                    return true;
                case "疗愈衰减":
                    target.RemoveHealReductionPercent(amount);
                    return true;
                case "点数降低":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsSupportedKeyword(string keywordName)
        {
            switch (keywordName)
            {
                case "攻击提升":
                case "攻击降低":
                case "防御提升":
                case "防御降低":
                case "速度提升":
                case "速度降低":
                case "固伤提升":
                case "固伤降低":
                case "暴击提升":
                case "暴击降低":
                case "暴伤提升":
                case "暴伤降低":
                case "暴击乏力":
                case "破击提升":
                case "破击降低":
                case "破击乏力":
                case "伤害提升":
                case "伤害降低":
                case "受伤降低":
                case "受伤提升":
                case "格挡强化":
                case "格挡削弱":
                case "格挡之力":
                case "疗愈衰减":
                case "暴击蓄力":
                case "破击蓄力":
                case "战役激增":
                case "生命提升":
                case "生命补给":
                case "生命恢复":
                case "护盾":
                case "灵盾":
                case "点数获取":
                case "点数降低":
                case "点数储备":
                case "连携":
                case "连携储备":
                case "枷锁抵抗":
                case "回合获取":
                case CutInKeywordDisplayName:
                case CutInKeywordId:
                case "隐身":
                case "死亡复生":
                    return true;
                default:
                    return false;
            }
        }
    }
}
