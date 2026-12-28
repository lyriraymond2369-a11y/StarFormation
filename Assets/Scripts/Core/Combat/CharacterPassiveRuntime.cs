using System;
using System.Collections.Generic;
using System.Globalization;
using StarGrid.Core.Character;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 角色专有被动与通用【生命提升-X】/【灵盾-X】战斗运行时挂钩（纯 C#，零 UnityEngine 依赖）：
    /// 1) 战斗初始化阶段扫描双方存活单位：
    ///    - 为位于前排第一纵列（槽位 1/2/3，Col == 0）的【磐岩·黄金】（星灵_磐岩黄金）激活【金盾鎏辉】；
    ///    - 解析角色被动长期层（PassivePersistentLayer）中的【生命提升-X】并同步提升 MaxHp / CurrentHp（严格早于第 1 大回合【灵盾-20】），
    ///      同时发出携带最新 RemainingHp / MaxHp 的 <see cref="CombatEventKind.BuffTriggered"/> 事件供 UI 快照同步；
    /// 2) 提供通用【灵盾-X】加盾结算并统一发出携带 ShieldAmount / ShieldMax 的 <see cref="CombatEventKind.BuffTriggered"/> 事件；
    /// 3) 响应第 1 个【完整大回合】开始与单位阵亡两个触发点，并预留大招后置结算扩展入口。
    /// </summary>
    public sealed class CharacterPassiveRuntime
    {
        /// <summary>【磐岩·黄金】标准角色 UnitId。</summary>
        public const string PanYanHuangJinUnitId = "星灵_磐岩黄金";

        /// <summary>【磐岩·黄金】标准展示名称。</summary>
        public const string PanYanHuangJinDisplayName = "磐岩·黄金";

        /// <summary>【磐岩·黄金】专有词条名称。</summary>
        public const string GoldenShieldGlowTag = "金盾鎏辉";

        /// <summary>【金盾鎏辉】触发时施加的【灵盾-X】百分比。</summary>
        public const int GoldenShieldGlowSpiritShieldPercent = 20;

        /// <summary>【寂灭·时空】标准角色 UnitId。</summary>
        public const string JiMieShiKongUnitId = "寂灭_时空";

        /// <summary>【寂灭·时空】标准展示名称。</summary>
        public const string JiMieShiKongDisplayName = "寂灭·时空";

        /// <summary>【寂灭·时空】专有词条：时空断裂。</summary>
        public const string SpacetimeRuptureTag = "时空断裂";

        /// <summary>【寂灭·时空】专有词条：时空流转。</summary>
        public const string SpacetimeFlowTag = "时空流转";

        /// <summary>【寂灭·时空】专有词条：时空追溯。</summary>
        public const string SpacetimeTraceTag = "时空追溯";

        /// <summary>【九重齿轮主脑】Boss 标准 UnitId。</summary>
        public const string NineGearOvermindUnitId = "BOSS_九重齿轮主脑";

        /// <summary>【九重齿轮主脑】Boss 标准显示名。</summary>
        public const string NineGearOvermindDisplayName = "九重齿轮主脑";

        /// <summary>【boss特性】正式词条名称。</summary>
        public const string BossTraitTag = "boss特性";

        private readonly HashSet<string> _goldenShieldGlowUnitIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _spacetimeFlowUnitIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _spacetimeTraceUnitIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _bossTraitUnitIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _overmindPhaseByUnitId = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly KeywordTextParser _keywordParser = new KeywordTextParser(KeywordCatalog.Default);

        /// <summary>当前战斗中是否有任意单位激活了【金盾鎏辉】。</summary>
        public bool HasAnyActiveGoldenShieldGlow => _goldenShieldGlowUnitIds.Count > 0;

        /// <summary>
        /// 战斗开始时扫描双方参战单位并初始化本场角色被动激活状态与开战常驻数值被动（向后兼容 2 参重载）。
        /// </summary>
        public void InitializeForBattle(
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits)
        {
            InitializeForBattle(playerUnits, enemyUnits, TeamSide.Player, emitEvent: null);
        }

        /// <summary>
        /// 战斗开始时扫描双方参战单位，初始化本场角色被动激活状态，
        /// 并在第 1 大回合开始前结算被动长期层（PassivePersistentLayer）中的【生命提升-X】。
        /// </summary>
        public void InitializeForBattle(
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent)
        {
            _goldenShieldGlowUnitIds.Clear();
            _spacetimeFlowUnitIds.Clear();
            _spacetimeTraceUnitIds.Clear();
            _bossTraitUnitIds.Clear();
            _overmindPhaseByUnitId.Clear();
            ScanTeamForBattleStartPassives(playerUnits);
            ScanTeamForBattleStartPassives(enemyUnits);

            IReadOnlyList<ICharacterBase> firstTeam = firstMover == TeamSide.Player ? playerUnits : enemyUnits;
            IReadOnlyList<ICharacterBase> secondTeam = firstMover == TeamSide.Player ? enemyUnits : playerUnits;

            ApplyBattleStartPersistentPassivesForTeam(firstTeam, firstMover, emitEvent);
            ApplyBattleStartPersistentPassivesForTeam(secondTeam, firstMover, emitEvent);
        }

        /// <summary>查询【九重齿轮主脑】当前局内阶段（1/2/3；未登记时返回 0）。</summary>
        public int GetOvermindBossPhase(ICharacterBase unit)
        {
            return unit != null ? GetOvermindBossPhase(unit.InstanceId) : 0;
        }

        /// <summary>按 InstanceId 查询【九重齿轮主脑】当前局内阶段（1/2/3；未登记时返回 0）。</summary>
        public int GetOvermindBossPhase(string unitInstanceId)
        {
            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                return 0;
            }

            return _overmindPhaseByUnitId.TryGetValue(unitInstanceId, out int phase) ? phase : 0;
        }

        /// <summary>判断目标单位是否具有【boss特性】（运行时标记或被动文案声明）。</summary>
        public static bool HasBossTrait(ICharacterBase unit)
        {
            if (unit == null)
            {
                return false;
            }

            if (unit.HasBossTrait)
            {
                return true;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null)
            {
                return false;
            }

            const string Token = "【boss特性】";
            if (!string.IsNullOrEmpty(profile.PassiveRoleLayer)
                && profile.PassiveRoleLayer.IndexOf(Token, StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            if (!string.IsNullOrEmpty(profile.PassivePersistentLayer)
                && profile.PassivePersistentLayer.IndexOf(Token, StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            // 仅未配置结构化三层被动的旧档案才回退扫描整段被动描述，避免将“为具有【boss特性】的友方提供支援”等目标引用误判为自身持有
            return !profile.HasStructuredPassive
                && !string.IsNullOrEmpty(profile.PassiveDescription)
                && profile.PassiveDescription.IndexOf(Token, StringComparison.Ordinal) >= 0;
        }

        /// <summary>判断目标单位是否为【九重齿轮主脑】Boss。</summary>
        public static bool IsNineGearOvermindBoss(ICharacterBase unit)
        {
            if (unit == null)
            {
                return false;
            }

            if (StringComparer.Ordinal.Equals(unit.InstanceId, NineGearOvermindUnitId))
            {
                return true;
            }

            if (unit is CharacterBase characterBase
                && characterBase.Profile != null
                && StringComparer.Ordinal.Equals(characterBase.Profile.DisplayName, NineGearOvermindDisplayName))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// 单位触发【死亡复生】后调用：驱动【九重齿轮主脑】阶段转换（P1 -> P2 -> P3）。
        /// </summary>
        public void OnUnitDeathRevived(
            ICharacterBase unit,
            IReadOnlyList<ICharacterBase> teamUnits,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent)
        {
            if (!IsUnitAlive(unit) || string.IsNullOrWhiteSpace(unit.InstanceId))
            {
                return;
            }

            if (!_overmindPhaseByUnitId.TryGetValue(unit.InstanceId, out int currentPhase))
            {
                if (!IsNineGearOvermindBoss(unit))
                {
                    return;
                }

                currentPhase = 1;
            }

            if (currentPhase <= 1)
            {
                _overmindPhaseByUnitId[unit.InstanceId] = 2;
                unit.ClearFocus();
                unit.ApplyBattleSurge(100);

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BossPhaseChanged,
                    attackerSide: unit.TeamSide,
                    attackerId: unit.InstanceId,
                    attackerSlot: unit.SlotIndex,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: 100,
                    finalAmount: 2,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: new[] { "阶段二", "战役激增-100" },
                    detailText: "死亡复生切换至阶段二：清除集中-全体，获得战役激增-100",
                    shieldAmount: unit.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: unit.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: unit.AttachedElement,
                    targetIsFrozen: unit.IsFrozen,
                    targetIsStealthed: unit.IsStealthed,
                    targetIsFocused: unit.HasFocus,
                    targetIsShackled: unit.IsSpiritShackled));
            }
            else if (currentPhase == 2)
            {
                _overmindPhaseByUnitId[unit.InstanceId] = 3;

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BossPhaseChanged,
                    attackerSide: unit.TeamSide,
                    attackerId: unit.InstanceId,
                    attackerSlot: unit.SlotIndex,
                    targetSide: unit.TeamSide,
                    targetId: unit.InstanceId,
                    targetSlot: unit.SlotIndex,
                    rawAmount: 100,
                    finalAmount: 3,
                    remainingHp: unit.CurrentHp,
                    maxHp: unit.MaxHp,
                    triggerTags: new[] { "阶段三" },
                    detailText: "死亡复生切换至阶段三：每次造成伤害后获得伤害提升-15与战役激增-50",
                    shieldAmount: unit.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: unit.MaxShield,
                    hasElementStateSnapshot: true,
                    targetAttachedElement: unit.AttachedElement,
                    targetIsFrozen: unit.IsFrozen,
                    targetIsStealthed: unit.IsStealthed,
                    targetIsFocused: unit.HasFocus,
                    targetIsShackled: unit.IsSpiritShackled));
            }
        }

        /// <summary>
        /// 单位造成伤害后调用：驱动【九重齿轮主脑】阶段三触发被动（每次造成伤害后获得【伤害提升-15】与【战役激增-50】）。
        /// </summary>
        public void OnAfterDamageDealt(
            ICharacterBase attacker,
            ICharacterBase receiver,
            int dealtDamage,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent)
        {
            if (!IsUnitAlive(attacker) || dealtDamage <= 0 || string.IsNullOrWhiteSpace(attacker.InstanceId))
            {
                return;
            }

            if (!_overmindPhaseByUnitId.TryGetValue(attacker.InstanceId, out int phase) || phase < 3)
            {
                return;
            }

            ApplyDamageUp(
                source: attacker,
                target: attacker,
                percent: 15,
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                emitEvent: emitEvent,
                sourcePassiveTag: "阶段三");

            attacker.ApplyBattleSurge(50);
            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: attacker.TeamSide,
                attackerId: attacker.InstanceId,
                attackerSlot: attacker.SlotIndex,
                targetSide: attacker.TeamSide,
                targetId: attacker.InstanceId,
                targetSlot: attacker.SlotIndex,
                rawAmount: 50,
                finalAmount: 50,
                remainingHp: attacker.CurrentHp,
                maxHp: attacker.MaxHp,
                triggerTags: new[] { "阶段三", "战役激增-50" },
                detailText: "阶段三 战役激增-50",
                shieldAmount: attacker.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: attacker.MaxShield));
        }

        /// <summary>
        /// 查询指定单位在本场战斗中是否已激活【金盾鎏辉】。
        /// </summary>
        public bool IsGoldenShieldGlowActive(ICharacterBase unit)
        {
            return unit != null && IsGoldenShieldGlowActive(unit.InstanceId);
        }

        /// <summary>
        /// 按 InstanceId 查询指定单位在本场战斗中是否已激活【金盾鎏辉】。
        /// </summary>
        public bool IsGoldenShieldGlowActive(string unitInstanceId)
        {
            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                return false;
            }

            return _goldenShieldGlowUnitIds.Contains(unitInstanceId);
        }

        /// <summary>查询指定单位在本场战斗中是否已激活【时空流转】。</summary>
        public bool IsSpacetimeFlowActive(ICharacterBase unit)
        {
            return unit != null && IsSpacetimeFlowActive(unit.InstanceId);
        }

        /// <summary>按 InstanceId 查询指定单位在本场战斗中是否已激活【时空流转】。</summary>
        public bool IsSpacetimeFlowActive(string unitInstanceId)
        {
            return !string.IsNullOrWhiteSpace(unitInstanceId) && _spacetimeFlowUnitIds.Contains(unitInstanceId);
        }

        /// <summary>查询指定单位在本场战斗中是否已激活【时空追溯】。</summary>
        public bool IsSpacetimeTraceActive(ICharacterBase unit)
        {
            return unit != null && IsSpacetimeTraceActive(unit.InstanceId);
        }

        /// <summary>按 InstanceId 查询指定单位在本场战斗中是否已激活【时空追溯】。</summary>
        public bool IsSpacetimeTraceActive(string unitInstanceId)
        {
            return !string.IsNullOrWhiteSpace(unitInstanceId) && _spacetimeTraceUnitIds.Contains(unitInstanceId);
        }

        /// <summary>
        /// 判断目标单位是否为【磐岩·黄金】（按 UnitId/InstanceId 或角色档案展示名识别）。
        /// </summary>
        public static bool IsPanYanHuangJin(ICharacterBase unit)
        {
            if (unit == null)
            {
                return false;
            }

            if (StringComparer.Ordinal.Equals(unit.InstanceId, PanYanHuangJinUnitId))
            {
                return true;
            }

            if (unit is CharacterBase characterBase
                && characterBase.Profile != null
                && StringComparer.Ordinal.Equals(characterBase.Profile.DisplayName, PanYanHuangJinDisplayName))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【生命提升-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractHpBoostPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.HpBoost)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【暴击提升-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractCritRateBoostPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.CritRateUp)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【伤害提升-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractDamageUpPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.DamageUp)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【破击提升-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractPierceRateBoostPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.PierceRateUp)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【受伤降低-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractDamageTakenDownPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.DamageTakenDown)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 从指定文案中提取所有有效【格挡强化-X】（X &gt; 0）的累计百分比。
        /// </summary>
        public static int ExtractBlockRateBoostPercent(string text, KeywordTextParser parser = null)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0;
            }

            KeywordTextParser activeParser = parser ?? new KeywordTextParser(KeywordCatalog.Default);
            KeywordParseResult parsed = activeParser.Parse(text, maxExpandDepth: 0);
            long totalPercent = 0;

            for (int i = 0; i < parsed.Tokens.Count; i++)
            {
                KeywordTextToken token = parsed.Tokens[i];
                if (token.IsKeyword
                    && StringComparer.Ordinal.Equals(token.Keyword.Id, KeywordEffectIds.BlockRateUp)
                    && token.NumericValue.HasValue
                    && token.NumericValue.Value > 0)
                {
                    totalPercent += token.NumericValue.Value;
                }
            }

            if (totalPercent <= 0)
            {
                return 0;
            }

            return totalPercent >= int.MaxValue ? int.MaxValue : (int)totalPercent;
        }

        /// <summary>
        /// 检测文案中是否声明了对指定词条的免疫（如“免疫【点数汲取】【点数降低】”、“免疫【点数汲取】、【点数降低】”）。
        /// </summary>
        public static bool HasImmunityToKeyword(string text, string keywordName)
        {
            if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(keywordName))
            {
                return false;
            }

            string targetKeyword = keywordName.Trim();
            int searchIndex = 0;
            while (searchIndex < text.Length)
            {
                int immunePos = text.IndexOf("免疫", searchIndex, StringComparison.Ordinal);
                if (immunePos < 0)
                {
                    return false;
                }

                int cursor = immunePos + 2;
                while (cursor < text.Length)
                {
                    char c = text[cursor];
                    if (char.IsWhiteSpace(c) || c == '、' || c == '/' || c == '和' || c == '与' || c == '及')
                    {
                        cursor++;
                        continue;
                    }

                    if (c == '【')
                    {
                        int closeIndex = text.IndexOf('】', cursor + 1);
                        if (closeIndex < 0)
                        {
                            break;
                        }

                        string tokenContent = text.Substring(cursor + 1, closeIndex - cursor - 1).Trim();
                        if (StringComparer.Ordinal.Equals(tokenContent, targetKeyword))
                        {
                            return true;
                        }

                        cursor = closeIndex + 1;
                        continue;
                    }

                    break;
                }

                searchIndex = immunePos + 2;
            }

            return false;
        }

        /// <summary>
        /// 通用常驻【暴击提升-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyCritRateBoostPercent"/> 常驻提升暴击率，
        /// 并发出 BuffTriggered 事件。
        /// </summary>
        public static double ApplyCritRateBoost(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0.0;
            }

            double appliedDelta = target.ApplyCritRateBoostPercent(percent);
            if (appliedDelta <= 0.0)
            {
                return 0.0;
            }

            int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
            string critTag = $"暴击提升-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { critTag }
                : new[] { sourcePassiveTag, critTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? critTag
                    : $"{sourcePassiveTag} {critTag}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: percent,
                finalAmount: appliedPercent,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 通用常驻【伤害提升-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyDamageUpPercent"/> 常驻提升造成伤害比例，
        /// 并发出 BuffTriggered 事件。
        /// </summary>
        public static double ApplyDamageUp(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0.0;
            }

            double appliedDelta = target.ApplyDamageUpPercent(percent);
            if (appliedDelta <= 0.0)
            {
                return 0.0;
            }

            int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
            string dmgTag = $"伤害提升-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { dmgTag }
                : new[] { sourcePassiveTag, dmgTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? dmgTag
                    : $"{sourcePassiveTag} {dmgTag}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: percent,
                finalAmount: appliedPercent,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 通用常驻【受伤降低-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyDamageTakenDownPercent"/> 叠加受击减伤比例，
        /// 并发出 BuffTriggered 事件。
        /// </summary>
        public static double ApplyDamageTakenDown(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0.0;
            }

            double appliedDelta = target.ApplyDamageTakenDownPercent(percent);
            if (appliedDelta <= 0.0)
            {
                return 0.0;
            }

            int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
            string tag = $"受伤降低-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { tag }
                : new[] { sourcePassiveTag, tag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? tag
                    : $"{sourcePassiveTag} {tag}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: percent,
                finalAmount: appliedPercent,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 通用【破击提升-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyPierceRateBoostPercent"/> 常驻提升破击率，
        /// 并发出 BuffTriggered 事件。
        /// </summary>
        public static double ApplyPierceRateBoost(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0.0;
            }

            double appliedDelta = target.ApplyPierceRateBoostPercent(percent);
            if (appliedDelta <= 0.0)
            {
                return 0.0;
            }

            int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
            string pierceTag = $"破击提升-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { pierceTag }
                : new[] { sourcePassiveTag, pierceTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? pierceTag
                    : $"{sourcePassiveTag} {pierceTag}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: percent,
                finalAmount: appliedPercent,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 通用【生命提升-X】结算辅助方法：
        /// 对存活目标调用 <see cref="ICharacterBase.ApplyHpBoostPercent"/> 同步提升 MaxHp 与 CurrentHp，
        /// 并发出携带最新 RemainingHp / MaxHp / ShieldAmount / ShieldMax 的 BuffTriggered 事件。
        /// </summary>
        public static int ApplyHpBoost(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0;
            }

            int appliedDelta = target.ApplyHpBoostPercent(percent);
            if (appliedDelta <= 0)
            {
                return 0;
            }

            string hpBoostTag = $"生命提升-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { hpBoostTag }
                : new[] { sourcePassiveTag, hpBoostTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? $"{hpBoostTag} +{appliedDelta}"
                    : $"{sourcePassiveTag} 生命+{appliedDelta}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: appliedDelta,
                finalAmount: appliedDelta,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return appliedDelta;
        }

        /// <summary>
        /// 计算【灵盾-X】的护盾数值：按目标最大生命值的 X% 四舍五入（AwayFromZero）。
        /// </summary>
        public static int CalculateSpiritShieldAmount(int maxHp, int percent)
        {
            if (maxHp <= 0 || percent <= 0)
            {
                return 0;
            }

            return (int)Math.Round(maxHp * (percent / 100.0), MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// 通用【灵盾-X】加盾结算辅助方法：
        /// 对存活目标施加按最大生命值百分比计算的护盾，并发出携带最新 ShieldAmount / ShieldMax 的 BuffTriggered 事件。
        /// </summary>
        public static int ApplySpiritShield(
            ICharacterBase source,
            ICharacterBase target,
            int percent,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            string sourcePassiveTag = null,
            string detailText = null)
        {
            if (!IsUnitAlive(target) || percent <= 0)
            {
                return 0;
            }

            int shieldGain = CalculateSpiritShieldAmount(target.MaxHp, percent);
            if (shieldGain <= 0)
            {
                return 0;
            }

            int actualGained = target.GainShield(shieldGain);
            if (actualGained <= 0)
            {
                return 0;
            }

            string spiritShieldTag = $"灵盾-{percent}";
            string[] triggerTags = string.IsNullOrWhiteSpace(sourcePassiveTag)
                ? new[] { spiritShieldTag }
                : new[] { sourcePassiveTag, spiritShieldTag };

            string resolvedDetailText = !string.IsNullOrWhiteSpace(detailText)
                ? detailText
                : (string.IsNullOrWhiteSpace(sourcePassiveTag)
                    ? $"{spiritShieldTag} +{actualGained}"
                    : $"{sourcePassiveTag} 灵盾+{actualGained}");

            TeamSide sourceSide = source != null ? source.TeamSide : target.TeamSide;
            string sourceId = source != null ? source.InstanceId : target.InstanceId;
            int sourceSlot = source != null ? source.SlotIndex : target.SlotIndex;

            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: sourceSide,
                attackerId: sourceId,
                attackerSlot: sourceSlot,
                targetSide: target.TeamSide,
                targetId: target.InstanceId,
                targetSlot: target.SlotIndex,
                rawAmount: shieldGain,
                finalAmount: actualGained,
                remainingHp: target.CurrentHp,
                maxHp: target.MaxHp,
                triggerTags: triggerTags,
                overloadStacks: 0,
                detailText: resolvedDetailText,
                shieldAmount: target.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: target.MaxShield));

            return actualGained;
        }

        /// <summary>
        /// 大回合开始触发点：仅在第 1 个【完整大回合】开始时触发已激活的【金盾鎏辉】，
        /// 为己方所有存活单位（含自身）施加【灵盾-20】。
        /// </summary>
        public void OnRoundStart(
            int roundIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent)
        {
            if (roundIndex != 1 || _goldenShieldGlowUnitIds.Count == 0)
            {
                return;
            }

            IReadOnlyList<ICharacterBase> firstTeam = firstMover == TeamSide.Player ? playerUnits : enemyUnits;
            IReadOnlyList<ICharacterBase> secondTeam = firstMover == TeamSide.Player ? enemyUnits : playerUnits;

            TriggerRoundOneGoldenShieldGlowForTeam(firstTeam, roundIndex, firstMover, emitEvent);
            TriggerRoundOneGoldenShieldGlowForTeam(secondTeam, roundIndex, firstMover, emitEvent);
        }

        /// <summary>
        /// 单位阵亡触发点：在发出 UnitDefeated 之后调用；若阵亡者激活了【金盾鎏辉】，
        /// 为己方所有存活单位施加【灵盾-20】（阵亡者自身已死不加盾）。
        /// </summary>
        public void OnUnitDefeated(
            ICharacterBase defeatedUnit,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent)
        {
            if (defeatedUnit == null || !IsGoldenShieldGlowActive(defeatedUnit))
            {
                return;
            }

            IReadOnlyList<ICharacterBase> teamUnits = defeatedUnit.TeamSide == TeamSide.Player
                ? playerUnits
                : enemyUnits;

            ApplyTeamGoldenShieldGlow(defeatedUnit, teamUnits, roundIndex, turnIndex, firstMover, emitEvent);
        }

        /// <summary>
        /// 从角色 Schema v2 结构化普攻效果中解析命中附着元素（trigger == OnBasicAttackHit 且 effect == ApplyElementAttachment）。
        /// 仅当角色显式配置了 basicAttack.effects 时生效，不影响默认普攻无附着的其他角色。
        /// </summary>
        public bool TryResolveStructuredBasicAttackElement(ICharacterBase actor, out ElementType element)
        {
            element = ElementType.None;
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return false;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            if (TryFindStructuredHitElement(profile.BasicAttackEffects, "OnBasicAttackHit", actor, actorHasShield, out element))
            {
                return true;
            }

            return TryFindStructuredHitElement(profile.Effects, "OnBasicAttackHit", actor, actorHasShield, out element);
        }

        /// <summary>
        /// 解析角色档案中的普攻伤害倍率：不再要求 basicAttack.effects 非空；
        /// 只要显式配置了大于 0 的有限倍率即返回 true，无档案或 <= 0 时回退 1.0 并返回 false。
        /// </summary>
        public bool TryResolveStructuredBasicAttackMultiplier(ICharacterBase actor, out double multiplier)
        {
            multiplier = 1.0;
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null
                || double.IsNaN(profile.BasicAttackMultiplier)
                || double.IsInfinity(profile.BasicAttackMultiplier)
                || profile.BasicAttackMultiplier <= 0.0)
            {
                return false;
            }

            multiplier = profile.BasicAttackMultiplier;
            return true;
        }

        /// <summary>
        /// 从角色 Schema v2 结构化大招效果中解析命中附着元素（trigger == OnUltimateHit 且 effect == ApplyElementAttachment）。
        /// 无需解析中文技能描述；未配置时返回 false。
        /// </summary>
        public bool TryResolveStructuredUltimateAttackElement(ICharacterBase actor, out ElementType element)
        {
            element = ElementType.None;
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return false;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            if (TryFindStructuredHitElement(profile.UltimateEffects, "OnUltimateHit", actor, actorHasShield, out element))
            {
                return true;
            }

            return TryFindStructuredHitElement(profile.Effects, "OnUltimateHit", actor, actorHasShield, out element);
        }

        /// <summary>
        /// 角色大招攻击判定前入口：执行 Schema v2 结构化 <c>trigger == OnUltimateStart</c> 效果（如【破击蓄力-20】）。
        /// </summary>
        public void OnUltimateStart(
            ICharacterBase actor,
            ICharacterBase target,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent)
        {
            if (!IsUnitAlive(actor))
            {
                return;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return;
            }

            bool hasUltimateEffects = profile.UltimateEffects != null && profile.UltimateEffects.Count > 0;
            bool hasRootEffects = profile.Effects != null && profile.Effects.Count > 0;
            if (!hasUltimateEffects && !hasRootEffects)
            {
                return;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            IReadOnlyList<ICharacterBase> allyTeamUnits = actor.TeamSide == TeamSide.Player
                ? playerUnits
                : enemyUnits;

            if (hasUltimateEffects)
            {
                ExecuteStructuredTriggeredEffects(
                    profile.UltimateEffects,
                    "OnUltimateStart",
                    profile.UltimateName,
                    actor,
                    target,
                    actorHasShield,
                    isPierced: false,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack: null);
            }

            if (hasRootEffects)
            {
                ExecuteStructuredTriggeredEffects(
                    profile.Effects,
                    "OnUltimateStart",
                    profile.UltimateName,
                    actor,
                    target,
                    actorHasShield,
                    isPierced: false,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack: null,
                    applySpiritShackle: null);
            }
        }

        /// <summary>
        /// 角色大招命中后置入口：执行 Schema v2 结构化 <c>trigger == OnUltimateHit</c> 效果（如给受击方附加【灵力枷锁】）。
        /// </summary>
        public void OnUltimateHit(
            ICharacterBase actor,
            ICharacterBase target,
            bool isPierced,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> applySpiritShackle = null)
        {
            if (actor == null || !IsUnitAlive(target))
            {
                return;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return;
            }

            bool hasUltimateEffects = profile.UltimateEffects != null && profile.UltimateEffects.Count > 0;
            bool hasRootEffects = profile.Effects != null && profile.Effects.Count > 0;
            if (!hasUltimateEffects && !hasRootEffects)
            {
                return;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            IReadOnlyList<ICharacterBase> allyTeamUnits = actor.TeamSide == TeamSide.Player
                ? playerUnits
                : enemyUnits;

            if (hasUltimateEffects)
            {
                ExecuteStructuredTriggeredEffects(
                    profile.UltimateEffects,
                    "OnUltimateHit",
                    profile.UltimateName,
                    actor,
                    target,
                    actorHasShield,
                    isPierced,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack: null,
                    applySpiritShackle: applySpiritShackle);
            }

            if (hasRootEffects)
            {
                ExecuteStructuredTriggeredEffects(
                    profile.Effects,
                    "OnUltimateHit",
                    profile.UltimateName,
                    actor,
                    target,
                    actorHasShield,
                    isPierced,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack: null,
                    applySpiritShackle: applySpiritShackle);
            }
        }

        /// <summary>
        /// 查询角色大招命中后（按当前是否破击）是否应施加【时空断裂】。
        /// </summary>
        public bool ShouldApplySpacetimeRuptureOnUltimateHit(ICharacterBase actor, bool isPierced)
        {
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return false;
            }

            bool actorHasShield = actor.CurrentShield > 0;
            return HasStructuredUltimateHitKeyword(profile.UltimateEffects, actor, actorHasShield, isPierced, SpacetimeRuptureTag)
                || HasStructuredUltimateHitKeyword(profile.Effects, actor, actorHasShield, isPierced, SpacetimeRuptureTag);
        }

        /// <summary>
        /// 当角色配置了 Schema v2 结构化大招效果时，返回其大招伤害倍率（用于未注入自定义 ultimateHook 时的默认结算）。
        /// 未配置结构化效果的 v1 角色返回 false，以保持既有默认倍率兼容。
        /// </summary>
        public bool TryResolveStructuredUltimateMultiplier(ICharacterBase actor, out double multiplier)
        {
            multiplier = 1.0;
            if (actor == null)
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null || profile.UltimateEffects.Count == 0)
            {
                return false;
            }

            multiplier = profile.UltimateMultiplier;
            return true;
        }

        /// <summary>
        /// 角色大招结算后置入口（8 参兼容重载，无连携回调）。
        /// </summary>
        public void OnUltimateResolved(
            ICharacterBase actor,
            ICharacterBase target,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent)
        {
            OnUltimateResolved(
                actor,
                target,
                roundIndex,
                turnIndex,
                firstMover,
                playerUnits,
                enemyUnits,
                emitEvent,
                triggerAssistAttack: null);
        }

        /// <summary>
        /// 角色大招结算后置入口：按 Schema v2 结构化 <c>ultimate.effects</c>（及根节点 <c>effects</c>）
        /// 执行 <c>trigger == OnUltimateResolved</c> 的效果（如【鎏金敕令】有盾给友军【点数储备】+【连携】/无盾自加【灵盾-20】）。
        /// 找不到符合条件的存活友军时静默跳过，不抛异常。
        /// </summary>
        public void OnUltimateResolved(
            ICharacterBase actor,
            ICharacterBase target,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack)
        {
            if (!IsUnitAlive(actor))
            {
                return;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(actor);
            if (profile == null)
            {
                return;
            }

            bool hasUltimateEffects = profile.UltimateEffects != null && profile.UltimateEffects.Count > 0;
            bool hasRootEffects = profile.Effects != null && profile.Effects.Count > 0;
            if (!hasUltimateEffects && !hasRootEffects)
            {
                return;
            }

            bool actorHadShield = actor.CurrentShield > 0;
            IReadOnlyList<ICharacterBase> allyTeamUnits = actor.TeamSide == TeamSide.Player
                ? playerUnits
                : enemyUnits;
            IReadOnlyList<ICharacterBase> enemyTeamUnits = actor.TeamSide == TeamSide.Player
                ? enemyUnits
                : playerUnits;

            if (hasUltimateEffects)
            {
                ExecuteStructuredUltimateResolvedEffects(
                    profile.UltimateEffects,
                    profile.UltimateName,
                    actor,
                    target,
                    actorHadShield,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack,
                    enemyTeamUnits);
            }

            if (hasRootEffects)
            {
                ExecuteStructuredUltimateResolvedEffects(
                    profile.Effects,
                    profile.UltimateName,
                    actor,
                    target,
                    actorHadShield,
                    roundIndex,
                    turnIndex,
                    firstMover,
                    allyTeamUnits,
                    emitEvent,
                    triggerAssistAttack,
                    enemyTeamUnits);
            }
        }

        private static bool TryFindStructuredHitElement(
            IReadOnlyList<CharacterEffectEntryDto> effects,
            string expectedTrigger,
            ICharacterBase actor,
            bool actorHasShield,
            out ElementType element)
        {
            element = ElementType.None;
            if (effects == null || effects.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                CharacterEffectEntryDto entry = effects[i];
                if (entry == null)
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Trigger, expectedTrigger))
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Effect, "ApplyElementAttachment"))
                {
                    continue;
                }

                if (entry.Element == ElementType.None)
                {
                    continue;
                }

                if (!EvaluateEffectCondition(entry.Condition, actor, actorHasShield))
                {
                    continue;
                }

                element = entry.Element;
                return true;
            }

            return false;
        }

        private static bool HasStructuredUltimateHitKeyword(
            IReadOnlyList<CharacterEffectEntryDto> effects,
            ICharacterBase actor,
            bool actorHasShield,
            bool isPierced,
            string keywordName)
        {
            if (effects == null || effects.Count == 0 || string.IsNullOrWhiteSpace(keywordName))
            {
                return false;
            }

            for (int i = 0; i < effects.Count; i++)
            {
                CharacterEffectEntryDto entry = effects[i];
                if (entry == null)
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Trigger, "OnUltimateHit"))
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Effect, "GrantKeywords"))
                {
                    continue;
                }

                if (!EvaluateEffectCondition(entry.Condition, actor, actorHasShield, isPierced))
                {
                    continue;
                }

                for (int k = 0; k < entry.Keywords.Count; k++)
                {
                    if (StringComparer.Ordinal.Equals(entry.Keywords[k], keywordName))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static void ExecuteStructuredUltimateResolvedEffects(
            IReadOnlyList<CharacterEffectEntryDto> effects,
            string sourceSkillTag,
            ICharacterBase actor,
            ICharacterBase primaryTarget,
            bool actorHadShield,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack,
            IReadOnlyList<ICharacterBase> enemyTeamUnits = null)
        {
            ExecuteStructuredTriggeredEffects(
                effects,
                "OnUltimateResolved",
                sourceSkillTag,
                actor,
                primaryTarget,
                actorHadShield,
                isPierced: false,
                roundIndex,
                turnIndex,
                firstMover,
                allyTeamUnits,
                emitEvent,
                triggerAssistAttack,
                applySpiritShackle: null,
                enemyTeamUnits: enemyTeamUnits);
        }

        private static void ExecuteStructuredTriggeredEffects(
            IReadOnlyList<CharacterEffectEntryDto> effects,
            string expectedTrigger,
            string sourceSkillTag,
            ICharacterBase actor,
            ICharacterBase primaryTarget,
            bool actorHadShield,
            bool isPierced,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack,
            Func<ICharacterBase, ICharacterBase, bool> applySpiritShackle = null,
            IReadOnlyList<ICharacterBase> enemyTeamUnits = null)
        {
            for (int i = 0; i < effects.Count; i++)
            {
                CharacterEffectEntryDto entry = effects[i];
                if (entry == null)
                {
                    continue;
                }

                if (!StringComparer.OrdinalIgnoreCase.Equals(entry.Trigger, expectedTrigger))
                {
                    continue;
                }

                if (!EvaluateEffectCondition(entry.Condition, actor, actorHadShield, isPierced, primaryTarget))
                {
                    continue;
                }

                List<ICharacterBase> resolvedTargets = ResolveEffectTargets(
                    entry.Target,
                    actor,
                    primaryTarget,
                    allyTeamUnits,
                    enemyTeamUnits);

                if (resolvedTargets.Count == 0)
                {
                    continue;
                }

                bool allowsDeadTarget = StringComparer.OrdinalIgnoreCase.Equals(entry.Effect, "ReviveOrGrantSpiritShield");

                for (int t = 0; t < resolvedTargets.Count; t++)
                {
                    ICharacterBase effectTarget = resolvedTargets[t];
                    if (effectTarget == null || (!allowsDeadTarget && !IsUnitAlive(effectTarget)))
                    {
                        continue;
                    }

                    ExecuteSingleStructuredEffect(
                        entry,
                        sourceSkillTag,
                        actor,
                        effectTarget,
                        allyTeamUnits,
                        roundIndex,
                        turnIndex,
                        firstMover,
                        emitEvent,
                        triggerAssistAttack,
                        applySpiritShackle);
                }
            }
        }

        private static bool EvaluateEffectCondition(
            string condition,
            ICharacterBase actor,
            bool actorHadShield,
            bool isPierced = false,
            ICharacterBase target = null)
        {
            if (string.IsNullOrWhiteSpace(condition))
            {
                return true;
            }

            string normalized = condition.Trim();
            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "SelfHasShield"))
            {
                return actorHadShield;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "SelfHasNoShield"))
            {
                return !actorHadShield;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "SelfInFrontColumn")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "InColumn1"))
            {
                return actor != null && actor.Col == 0;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "IsPierce")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "IsPierced"))
            {
                return isPierced;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "TargetHasTankPassive"))
            {
                return HasTankPassive(target);
            }

            return false;
        }

        private static bool HasTankPassive(ICharacterBase unit)
        {
            if (unit == null)
            {
                return false;
            }

            if (unit.RoleType == RoleType.Tank)
            {
                return true;
            }

            CharacterProfile profile = CharacterProfileCatalog.ResolveForUnit(unit);
            return profile != null
                && !string.IsNullOrWhiteSpace(profile.PassiveRoleLayer)
                && profile.PassiveRoleLayer.Contains("【坦克被动】", StringComparison.Ordinal);
        }

        private static List<ICharacterBase> ResolveEffectTargets(
            string targetSelector,
            ICharacterBase actor,
            ICharacterBase primaryTarget,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            IReadOnlyList<ICharacterBase> enemyTeamUnits = null)
        {
            var targets = new List<ICharacterBase>();
            if (string.IsNullOrWhiteSpace(targetSelector))
            {
                return targets;
            }

            string normalized = targetSelector.Trim();
            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "Self"))
            {
                if (IsUnitAlive(actor))
                {
                    targets.Add(actor);
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "PrimaryTarget")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "Target"))
            {
                if (IsUnitAlive(primaryTarget))
                {
                    targets.Add(primaryTarget);
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "AllAliveAllies"))
            {
                return BuildSortedAliveList(allyTeamUnits);
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "NextAliveAllyDpsOrSpeedster")
                || StringComparer.OrdinalIgnoreCase.Equals(normalized, "NextAliveAllyWithDpsOrSpeedsterPassive"))
            {
                ICharacterBase nextAlly = FindNextAliveAllyWithDpsOrSpeedsterPassive(actor, allyTeamUnits);
                if (nextAlly != null)
                {
                    targets.Add(nextAlly);
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "AllyWithBossTrait"))
            {
                List<ICharacterBase> aliveAllies = BuildSortedAliveList(allyTeamUnits);
                for (int i = 0; i < aliveAllies.Count; i++)
                {
                    if (HasBossTrait(aliveAllies[i]))
                    {
                        targets.Add(aliveAllies[i]);
                    }
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "AllAliveEnemyTankOrBalanced"))
            {
                List<ICharacterBase> aliveEnemies = BuildSortedAliveList(enemyTeamUnits);
                for (int i = 0; i < aliveEnemies.Count; i++)
                {
                    ICharacterBase enemy = aliveEnemies[i];
                    if (enemy.RoleType == RoleType.Tank || enemy.RoleType == RoleType.Balanced)
                    {
                        targets.Add(enemy);
                    }
                }

                return targets;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(normalized, "DirectlyBehindAlly"))
            {
                if (actor != null && allyTeamUnits != null)
                {
                    int targetRow = actor.Row;
                    int targetCol = actor.Col + 1;
                    if (targetCol < CharacterBase.GridColumns)
                    {
                        for (int i = 0; i < allyTeamUnits.Count; i++)
                        {
                            ICharacterBase ally = allyTeamUnits[i];
                            if (ally != null
                                && ally.Row == targetRow
                                && ally.Col == targetCol
                                && !StringComparer.Ordinal.Equals(ally.InstanceId, actor.InstanceId))
                            {
                                targets.Add(ally);
                                break;
                            }
                        }
                    }
                }

                return targets;
            }

            return targets;
        }

        private static ICharacterBase FindNextAliveAllyWithDpsOrSpeedsterPassive(
            ICharacterBase actor,
            IReadOnlyList<ICharacterBase> allyTeamUnits)
        {
            List<ICharacterBase> aliveAllies = BuildSortedAliveList(allyTeamUnits);
            if (aliveAllies.Count == 0)
            {
                return null;
            }

            int actorSlot = actor != null ? actor.SlotIndex : 0;
            string actorId = actor != null ? actor.InstanceId : string.Empty;

            // 先按槽位顺位查找位于施法者之后的存活友军
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase candidate = aliveAllies[i];
                if (candidate.SlotIndex > actorSlot
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, actorId)
                    && HasDpsOrSpeedsterPassive(candidate))
                {
                    return candidate;
                }
            }

            // 环绕回头部槽位查找下一顺位存活友军
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase candidate = aliveAllies[i];
                if (candidate.SlotIndex < actorSlot
                    && !StringComparer.Ordinal.Equals(candidate.InstanceId, actorId)
                    && HasDpsOrSpeedsterPassive(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static bool HasDpsOrSpeedsterPassive(ICharacterBase unit)
        {
            if (unit == null)
            {
                return false;
            }

            if (unit.RoleType == RoleType.DPS || unit.RoleType == RoleType.Speedster)
            {
                return true;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null || string.IsNullOrEmpty(profile.PassiveRoleLayer))
            {
                return false;
            }

            return profile.PassiveRoleLayer.IndexOf("【主攻被动】", StringComparison.Ordinal) >= 0
                || profile.PassiveRoleLayer.IndexOf("【速攻被动】", StringComparison.Ordinal) >= 0;
        }

        private static void ExecuteSingleStructuredEffect(
            CharacterEffectEntryDto entry,
            string sourceSkillTag,
            ICharacterBase actor,
            ICharacterBase effectTarget,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack,
            Func<ICharacterBase, ICharacterBase, bool> applySpiritShackle = null)
        {
            string effectType = entry.Effect;

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ApplySpiritShield"))
            {
                int percent = entry.Value.HasValue
                    ? (int)Math.Round(entry.Value.Value, MidpointRounding.AwayFromZero)
                    : 0;
                if (percent > 0)
                {
                    ApplySpiritShield(
                        source: actor,
                        target: effectTarget,
                        percent: percent,
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        emitEvent: emitEvent,
                        sourcePassiveTag: sourceSkillTag);
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ApplyHpBoost"))
            {
                int percent = entry.Value.HasValue
                    ? (int)Math.Round(entry.Value.Value, MidpointRounding.AwayFromZero)
                    : 0;
                if (percent > 0)
                {
                    ApplyHpBoost(
                        source: actor,
                        target: effectTarget,
                        percent: percent,
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        emitEvent: emitEvent,
                        sourcePassiveTag: sourceSkillTag);
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ApplyBlockPower"))
            {
                double percentValue = entry.Value ?? 0.0;
                if (percentValue > 0.0)
                {
                    int displayPercent = (int)Math.Round(percentValue, MidpointRounding.AwayFromZero);
                    effectTarget.ApplyBlockPower(percentValue / 100.0);
                    string blockTag = $"格挡之力-{displayPercent}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { blockTag }
                        : new[] { sourceSkillTag, blockTag };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? blockTag
                        : $"{sourceSkillTag} {blockTag}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: displayPercent,
                        finalAmount: displayPercent,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ApplyPierceCharge"))
            {
                double percentValue = entry.Value ?? 0.0;
                if (percentValue > 0.0)
                {
                    int displayPercent = (int)Math.Round(percentValue, MidpointRounding.AwayFromZero);
                    effectTarget.ApplyPierceCharge(percentValue / 100.0);
                    string pierceTag = $"破击蓄力-{displayPercent}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { pierceTag }
                        : new[] { sourceSkillTag, pierceTag };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? pierceTag
                        : $"{sourceSkillTag} {pierceTag}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: displayPercent,
                        finalAmount: displayPercent,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "ReviveOrGrantSpiritShield"))
            {
                if (!effectTarget.IsAlive)
                {
                    double revivePercent = entry.Value ?? 50.0;
                    int reviveHp = Math.Max(
                        1,
                        (int)Math.Round(effectTarget.MaxHp * (revivePercent / 100.0), MidpointRounding.AwayFromZero));
                    int restoredHp = effectTarget.Revive(reviveHp);
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { "复生" }
                        : new[] { sourceSkillTag, "复生" };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? $"复生 +{restoredHp}"
                        : $"{sourceSkillTag} 复生+{restoredHp}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.Heal,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: reviveHp,
                        finalAmount: restoredHp,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }
                else
                {
                    int shieldPercent = 20;
                    if (entry.Keywords != null && entry.Keywords.Count > 0 && !string.IsNullOrWhiteSpace(entry.Keywords[0]))
                    {
                        shieldPercent = ParseStructuredKeywordIntAmount(
                            entry.Keywords[0].Trim(),
                            "灵盾-",
                            value: null,
                            defaultAmount: 20);
                    }

                    if (shieldPercent > 0)
                    {
                        ApplySpiritShield(
                            source: actor,
                            target: effectTarget,
                            percent: shieldPercent,
                            roundIndex: roundIndex,
                            turnIndex: turnIndex,
                            firstMover: firstMover,
                            emitEvent: emitEvent,
                            sourcePassiveTag: sourceSkillTag);
                    }
                }

                return;
            }

            if (StringComparer.OrdinalIgnoreCase.Equals(effectType, "GrantKeywords"))
            {
                if (entry.Keywords == null || entry.Keywords.Count == 0)
                {
                    return;
                }

                for (int k = 0; k < entry.Keywords.Count; k++)
                {
                    string keyword = entry.Keywords[k];
                    if (string.IsNullOrWhiteSpace(keyword) || !IsUnitAlive(effectTarget))
                    {
                        continue;
                    }

                    GrantStructuredKeyword(
                        keyword.Trim(),
                        entry.Value,
                        sourceSkillTag,
                        actor,
                        effectTarget,
                        allyTeamUnits,
                        roundIndex,
                        turnIndex,
                        firstMover,
                        emitEvent,
                        triggerAssistAttack,
                        applySpiritShackle);
                }
            }
        }

        private static void GrantStructuredKeyword(
            string keyword,
            double? value,
            string sourceSkillTag,
            ICharacterBase actor,
            ICharacterBase effectTarget,
            IReadOnlyList<ICharacterBase> allyTeamUnits,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent,
            Func<ICharacterBase, ICharacterBase, bool> triggerAssistAttack,
            Func<ICharacterBase, ICharacterBase, bool> applySpiritShackle = null)
        {
            if (StringComparer.Ordinal.Equals(keyword, "点数储备"))
            {
                effectTarget.ApplyPointReserve();
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { "点数储备" }
                    : new[] { sourceSkillTag, "点数储备" };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? "点数储备"
                    : $"{sourceSkillTag} 点数储备";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: 1,
                    finalAmount: 1,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "点数汲取")
                || keyword.StartsWith("点数汲取-", StringComparison.Ordinal))
            {
                int drainAmount = ParseStructuredPointDrainAmount(keyword, value);
                if (drainAmount <= 0
                    || actor == null
                    || !IsUnitAlive(actor)
                    || effectTarget == null
                    || effectTarget.IsImmuneToPointDrain)
                {
                    return;
                }

                UltimatePointEffectResult drainResult = EffectResolver.ResolvePointDrain(actor, effectTarget, drainAmount);
                string drainTag = $"点数汲取-{drainAmount}";
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { drainTag }
                    : new[] { sourceSkillTag, drainTag };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? drainTag
                    : $"{sourceSkillTag} {drainTag}";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: drainAmount,
                    finalAmount: drainResult.SourcePointsGained,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "连携"))
            {
                triggerAssistAttack?.Invoke(effectTarget, null);
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "连携储备"))
            {
                int stacks = value.HasValue
                    ? Math.Max(1, (int)Math.Round(value.Value, MidpointRounding.AwayFromZero))
                    : 1;
                int added = effectTarget.AddAssistReserve(stacks);
                if (added > 0)
                {
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { "连携储备" }
                        : new[] { sourceSkillTag, "连携储备" };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? $"连携储备 +{added}"
                        : $"{sourceSkillTag} 连携储备+{added}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: stacks,
                        finalAmount: added,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "枷锁抵抗"))
            {
                int stacks = value.HasValue
                    ? Math.Max(1, (int)Math.Round(value.Value, MidpointRounding.AwayFromZero))
                    : 1;
                int added = effectTarget.AddShackleResist(stacks);
                if (added > 0)
                {
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { "枷锁抵抗" }
                        : new[] { sourceSkillTag, "枷锁抵抗" };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? $"枷锁抵抗 +{added}"
                        : $"{sourceSkillTag} 枷锁抵抗+{added}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: stacks,
                        finalAmount: added,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "灵力枷锁"))
            {
                if (applySpiritShackle != null)
                {
                    applySpiritShackle(actor, effectTarget);
                    return;
                }

                bool hadResist = effectTarget.ShackleResistStacks > 0;
                bool applied = effectTarget.ApplySpiritShackle();
                if (!applied && hadResist)
                {
                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: 0,
                        finalAmount: 0,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: new[] { "枷锁抵抗", "灵力枷锁" },
                        detailText: "枷锁抵抗",
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }
                else if (applied)
                {
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { "灵力枷锁" }
                        : new[] { sourceSkillTag, "灵力枷锁" };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? "灵力枷锁"
                        : $"{sourceSkillTag} 灵力枷锁";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: 1,
                        finalAmount: 1,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "点数获取")
                || keyword.StartsWith("点数获取-", StringComparison.Ordinal))
            {
                int gainAmount = ParseStructuredKeywordIntAmount(keyword, "点数获取-", value, defaultAmount: 1);
                if (gainAmount <= 0)
                {
                    return;
                }

                UltimatePointEffectResult gainResult = EffectResolver.ResolvePointGain(effectTarget, gainAmount);
                string gainTag = $"点数获取-{gainAmount}";
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { gainTag }
                    : new[] { sourceSkillTag, gainTag };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? gainTag
                    : $"{sourceSkillTag} {gainTag}";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: gainAmount,
                    finalAmount: gainResult.SourcePointsGained,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "点数降低")
                || keyword.StartsWith("点数降低-", StringComparison.Ordinal))
            {
                int lossAmount = ParseStructuredKeywordIntAmount(keyword, "点数降低-", value, defaultAmount: 1);
                if (lossAmount <= 0 || effectTarget.IsImmuneToPointLoss)
                {
                    return;
                }

                UltimatePointEffectResult lossResult = EffectResolver.ResolvePointLoss(effectTarget, lossAmount);
                string lossTag = $"点数降低-{lossAmount}";
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { lossTag }
                    : new[] { sourceSkillTag, lossTag };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? lossTag
                    : $"{sourceSkillTag} {lossTag}";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: lossAmount,
                    finalAmount: lossResult.TargetPointsLost,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "疗愈衰减")
                || keyword.StartsWith("疗愈衰减-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "疗愈衰减-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                double appliedDelta = effectTarget.ApplyHealReductionPercent(percent);
                if (appliedDelta > 0.0)
                {
                    int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
                    string healRedTag = $"疗愈衰减-{percent}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { healRedTag }
                        : new[] { sourceSkillTag, healRedTag };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? healRedTag
                        : $"{sourceSkillTag} {healRedTag}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: percent,
                        finalAmount: appliedPercent,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "隐身"))
            {
                effectTarget.ApplyStealth();
                if (effectTarget.IsStealthed)
                {
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { "隐身" }
                        : new[] { sourceSkillTag, "隐身" };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? "隐身"
                        : $"{sourceSkillTag} 隐身";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: 1,
                        finalAmount: 1,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield,
                        hasElementStateSnapshot: true,
                        targetAttachedElement: effectTarget.AttachedElement,
                        targetIsFrozen: effectTarget.IsFrozen,
                        targetIsStealthed: effectTarget.IsStealthed,
                        targetIsFocused: effectTarget.HasFocus,
                        targetIsShackled: effectTarget.IsSpiritShackled));
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "生命恢复")
                || keyword.StartsWith("生命恢复-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "生命恢复-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                double ratio = percent / 100.0;
                int rawHeal = ElementReactionResolver.ScaleReactionAmount(effectTarget.MaxHp, ratio);
                int actualHeal = effectTarget.HealByMaxHpPercent(ratio);
                string regenTag = $"生命恢复-{percent}";
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { regenTag }
                    : new[] { sourceSkillTag, regenTag };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? $"生命恢复 +{actualHeal}"
                    : $"{sourceSkillTag} 生命恢复+{actualHeal}";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.Heal,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: rawHeal,
                    finalAmount: actualHeal,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "暴击蓄力")
                || keyword.StartsWith("暴击蓄力-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "暴击蓄力-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                effectTarget.ApplyCritCharge(percent);
                string critChargeTag = $"暴击蓄力-{percent}";
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { critChargeTag }
                    : new[] { sourceSkillTag, critChargeTag };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? critChargeTag
                    : $"{sourceSkillTag} {critChargeTag}";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: percent,
                    finalAmount: percent,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "受伤提升")
                || keyword.StartsWith("受伤提升-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "受伤提升-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                double appliedDelta = effectTarget.ApplyDamageTakenUpPercent(percent);
                if (appliedDelta > 0.0)
                {
                    int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
                    string vulnTag = $"受伤提升-{percent}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { vulnTag }
                        : new[] { sourceSkillTag, vulnTag };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? vulnTag
                        : $"{sourceSkillTag} {vulnTag}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: percent,
                        finalAmount: appliedPercent,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "灵盾")
                || keyword.StartsWith("灵盾-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "灵盾-", value, defaultAmount: 0);
                if (percent > 0)
                {
                    ApplySpiritShield(
                        source: actor,
                        target: effectTarget,
                        percent: percent,
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        emitEvent: emitEvent,
                        sourcePassiveTag: sourceSkillTag);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "生命补给")
                || keyword.StartsWith("生命补给-", StringComparison.Ordinal))
            {
                int healAmount = ParseStructuredKeywordIntAmount(keyword, "生命补给-", value, defaultAmount: 0);
                if (healAmount <= 0)
                {
                    return;
                }

                int actualHeal = effectTarget.Heal(healAmount);
                string supplyTag = $"生命补给-{healAmount}";
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { supplyTag }
                    : new[] { sourceSkillTag, supplyTag };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? $"生命补给 +{actualHeal}"
                    : $"{sourceSkillTag} 生命补给+{actualHeal}";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.Heal,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: healAmount,
                    finalAmount: actualHeal,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "护盾")
                || keyword.StartsWith("护盾-", StringComparison.Ordinal))
            {
                int shieldAmount = ParseStructuredKeywordIntAmount(keyword, "护盾-", value, defaultAmount: 0);
                if (shieldAmount <= 0)
                {
                    return;
                }

                int actualShield = effectTarget.GainShield(shieldAmount);
                string shieldTag = $"护盾-{shieldAmount}";
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { shieldTag }
                    : new[] { sourceSkillTag, shieldTag };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? $"护盾 +{actualShield}"
                    : $"{sourceSkillTag} 护盾+{actualShield}";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: shieldAmount,
                    finalAmount: actualShield,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "伤害提升")
                || keyword.StartsWith("伤害提升-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "伤害提升-", value, defaultAmount: 0);
                if (percent > 0)
                {
                    ApplyDamageUp(actor, effectTarget, percent, roundIndex, turnIndex, firstMover, emitEvent, sourceSkillTag);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "受伤降低")
                || keyword.StartsWith("受伤降低-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "受伤降低-", value, defaultAmount: 0);
                if (percent > 0)
                {
                    ApplyDamageTakenDown(actor, effectTarget, percent, roundIndex, turnIndex, firstMover, emitEvent, sourceSkillTag);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "生命提升")
                || keyword.StartsWith("生命提升-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "生命提升-", value, defaultAmount: 0);
                if (percent > 0)
                {
                    ApplyHpBoost(actor, effectTarget, percent, roundIndex, turnIndex, firstMover, emitEvent, sourceSkillTag);
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "格挡强化")
                || keyword.StartsWith("格挡强化-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "格挡强化-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                double appliedDelta = effectTarget.ApplyBlockRateBoostPercent(percent);
                if (appliedDelta > 0.0)
                {
                    int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
                    string blockUpTag = $"格挡强化-{percent}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { blockUpTag }
                        : new[] { sourceSkillTag, blockUpTag };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? blockUpTag
                        : $"{sourceSkillTag} {blockUpTag}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: percent,
                        finalAmount: appliedPercent,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "死亡复生")
                || keyword.StartsWith("死亡复生-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "死亡复生-", value, defaultAmount: 100);
                if (percent <= 0)
                {
                    return;
                }

                effectTarget.AddDeathRevive(percent);
                string reviveTag = $"死亡复生-{percent}";
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { reviveTag }
                    : new[] { sourceSkillTag, reviveTag };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? reviveTag
                    : $"{sourceSkillTag} {reviveTag}";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: percent,
                    finalAmount: effectTarget.DeathReviveStacks,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "战役激增")
                || keyword.StartsWith("战役激增-", StringComparison.Ordinal))
            {
                int percent = ParseStructuredKeywordIntAmount(keyword, "战役激增-", value, defaultAmount: 0);
                if (percent <= 0)
                {
                    return;
                }

                effectTarget.ApplyBattleSurge(percent);
                string surgeTag = $"战役激增-{percent}";
                string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? new[] { surgeTag }
                    : new[] { sourceSkillTag, surgeTag };
                string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                    ? surgeTag
                    : $"{sourceSkillTag} {surgeTag}";

                emitEvent?.Invoke(new BattleCombatEvent(
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    eventKind: CombatEventKind.BuffTriggered,
                    attackerSide: actor.TeamSide,
                    attackerId: actor.InstanceId,
                    attackerSlot: actor.SlotIndex,
                    targetSide: effectTarget.TeamSide,
                    targetId: effectTarget.InstanceId,
                    targetSlot: effectTarget.SlotIndex,
                    rawAmount: percent,
                    finalAmount: percent,
                    remainingHp: effectTarget.CurrentHp,
                    maxHp: effectTarget.MaxHp,
                    triggerTags: tags,
                    detailText: detail,
                    shieldAmount: effectTarget.CurrentShield,
                    shieldAbsorbed: 0,
                    shieldMax: effectTarget.MaxShield));
                return;
            }

            if (StringComparer.Ordinal.Equals(keyword, "回合获取")
                || keyword.StartsWith("回合获取-", StringComparison.Ordinal))
            {
                int turns = ParseStructuredKeywordIntAmount(keyword, "回合获取-", value, defaultAmount: 1);
                if (turns <= 0)
                {
                    return;
                }

                int added = effectTarget.AddExtraTurns(turns);
                if (added > 0)
                {
                    string extraTurnTag = $"回合获取-{turns}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { extraTurnTag }
                        : new[] { sourceSkillTag, extraTurnTag };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? extraTurnTag
                        : $"{sourceSkillTag} {extraTurnTag}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: turns,
                        finalAmount: added,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield));
                }

                return;
            }

            if (keyword.StartsWith("集中-", StringComparison.Ordinal))
            {
                string modeSuffix = keyword.Substring("集中-".Length).Trim();
                FocusMode focusMode = FocusMode.None;
                if (StringComparer.Ordinal.Equals(modeSuffix, "全体"))
                {
                    focusMode = FocusMode.All;
                }
                else if (StringComparer.Ordinal.Equals(modeSuffix, "横向"))
                {
                    focusMode = FocusMode.Horizontal;
                }
                else if (StringComparer.Ordinal.Equals(modeSuffix, "纵向"))
                {
                    focusMode = FocusMode.Vertical;
                }

                if (focusMode != FocusMode.None)
                {
                    CharacterBase.ApplyTeamFocus(effectTarget, focusMode, allyTeamUnits);
                    string focusTag = $"集中-{modeSuffix}";
                    string[] tags = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? new[] { "集中", focusTag }
                        : new[] { sourceSkillTag, "集中", focusTag };
                    string detail = string.IsNullOrWhiteSpace(sourceSkillTag)
                        ? focusTag
                        : $"{sourceSkillTag} {focusTag}";

                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: turnIndex,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: actor.TeamSide,
                        attackerId: actor.InstanceId,
                        attackerSlot: actor.SlotIndex,
                        targetSide: effectTarget.TeamSide,
                        targetId: effectTarget.InstanceId,
                        targetSlot: effectTarget.SlotIndex,
                        rawAmount: 1,
                        finalAmount: 1,
                        remainingHp: effectTarget.CurrentHp,
                        maxHp: effectTarget.MaxHp,
                        triggerTags: tags,
                        detailText: detail,
                        shieldAmount: effectTarget.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: effectTarget.MaxShield,
                        hasElementStateSnapshot: true,
                        targetAttachedElement: effectTarget.AttachedElement,
                        targetIsFrozen: effectTarget.IsFrozen,
                        targetIsStealthed: effectTarget.IsStealthed,
                        targetIsFocused: effectTarget.HasFocus,
                        targetIsShackled: effectTarget.IsSpiritShackled));
                }
            }
        }

        private static int ParseStructuredKeywordIntAmount(
            string keyword,
            string prefix,
            double? value,
            int defaultAmount)
        {
            if (!string.IsNullOrEmpty(keyword) && keyword.StartsWith(prefix, StringComparison.Ordinal))
            {
                string suffix = keyword.Substring(prefix.Length).Trim();
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    return parsed > 0 ? parsed : 0;
                }
            }

            if (value.HasValue)
            {
                int rounded = (int)Math.Round(value.Value, MidpointRounding.AwayFromZero);
                return rounded > 0 ? rounded : 0;
            }

            return defaultAmount;
        }

        private static int ParseStructuredPointDrainAmount(string keyword, double? value)
        {
            const string Prefix = "点数汲取-";
            if (!string.IsNullOrEmpty(keyword) && keyword.StartsWith(Prefix, StringComparison.Ordinal))
            {
                string suffix = keyword.Substring(Prefix.Length).Trim();
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                {
                    return parsed > 0 ? parsed : 0;
                }
            }

            if (value.HasValue)
            {
                int rounded = (int)Math.Round(value.Value, MidpointRounding.AwayFromZero);
                return rounded > 0 ? rounded : 0;
            }

            return 1;
        }

        private void ApplyBattleStartPersistentPassivesForTeam(
            IReadOnlyList<ICharacterBase> teamUnits,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent)
        {
            List<ICharacterBase> aliveSorted = BuildSortedAliveList(teamUnits);
            for (int i = 0; i < aliveSorted.Count; i++)
            {
                ICharacterBase unit = aliveSorted[i];

                // T39【boss特性】：开战自动获得【伤害提升-15】【连击-1】【群攻-1】
                if (HasBossTrait(unit) && !string.IsNullOrWhiteSpace(unit.InstanceId) && _bossTraitUnitIds.Add(unit.InstanceId))
                {
                    unit.SetBossTrait(true);
                    ApplyDamageUp(
                        source: unit,
                        target: unit,
                        percent: 15,
                        roundIndex: 0,
                        turnIndex: 0,
                        firstMover: firstMover,
                        emitEvent: emitEvent,
                        sourcePassiveTag: BossTraitTag);

                    unit.AddMultiHitBonus(1);
                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: 0,
                        turnIndex: 0,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: unit.TeamSide,
                        attackerId: unit.InstanceId,
                        attackerSlot: unit.SlotIndex,
                        targetSide: unit.TeamSide,
                        targetId: unit.InstanceId,
                        targetSlot: unit.SlotIndex,
                        rawAmount: 1,
                        finalAmount: 1,
                        remainingHp: unit.CurrentHp,
                        maxHp: unit.MaxHp,
                        triggerTags: new[] { BossTraitTag, "连击-1" },
                        detailText: "boss特性 连击-1",
                        shieldAmount: unit.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: unit.MaxShield));

                    unit.AddAoeExtraBonus(1);
                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: 0,
                        turnIndex: 0,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.BuffTriggered,
                        attackerSide: unit.TeamSide,
                        attackerId: unit.InstanceId,
                        attackerSlot: unit.SlotIndex,
                        targetSide: unit.TeamSide,
                        targetId: unit.InstanceId,
                        targetSlot: unit.SlotIndex,
                        rawAmount: 1,
                        finalAmount: 1,
                        remainingHp: unit.CurrentHp,
                        maxHp: unit.MaxHp,
                        triggerTags: new[] { BossTraitTag, "群攻-1" },
                        detailText: "boss特性 群攻-1",
                        shieldAmount: unit.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: unit.MaxShield));
                }

                int hpBoostPercent = ResolvePersistentHpBoostPercent(unit);
                if (hpBoostPercent > 0)
                {
                    ApplyHpBoost(
                        source: unit,
                        target: unit,
                        percent: hpBoostPercent,
                        roundIndex: 0,
                        turnIndex: 0,
                        firstMover: firstMover,
                        emitEvent: emitEvent);
                }

                int critBoostPercent = ResolvePersistentCritRateBoostPercent(unit);
                if (critBoostPercent > 0)
                {
                    ApplyCritRateBoost(
                        source: unit,
                        target: unit,
                        percent: critBoostPercent,
                        roundIndex: 0,
                        turnIndex: 0,
                        firstMover: firstMover,
                        emitEvent: emitEvent);
                }

                int damageUpPercent = ResolvePersistentDamageUpPercent(unit);
                if (damageUpPercent > 0)
                {
                    ApplyDamageUp(
                        source: unit,
                        target: unit,
                        percent: damageUpPercent,
                        roundIndex: 0,
                        turnIndex: 0,
                        firstMover: firstMover,
                        emitEvent: emitEvent);
                }

                int pierceBoostPercent = ResolvePersistentPierceBoostPercent(unit);
                if (pierceBoostPercent > 0)
                {
                    ApplyPierceRateBoost(
                        source: unit,
                        target: unit,
                        percent: pierceBoostPercent,
                        roundIndex: 0,
                        turnIndex: 0,
                        firstMover: firstMover,
                        emitEvent: emitEvent);
                }

                int damageTakenDownPercent = ResolvePersistentDamageTakenDownPercent(unit);
                if (damageTakenDownPercent > 0)
                {
                    ApplyDamageTakenDown(
                        source: unit,
                        target: unit,
                        percent: damageTakenDownPercent,
                        roundIndex: 0,
                        turnIndex: 0,
                        firstMover: firstMover,
                        emitEvent: emitEvent);
                }

                int blockRateBoostPercent = ResolvePersistentBlockRateBoostPercent(unit);
                if (blockRateBoostPercent > 0)
                {
                    double appliedDelta = unit.ApplyBlockRateBoostPercent(blockRateBoostPercent);
                    if (appliedDelta > 0.0)
                    {
                        int appliedPercent = (int)Math.Round(appliedDelta * 100.0, MidpointRounding.AwayFromZero);
                        string blockTag = $"格挡强化-{blockRateBoostPercent}";
                        emitEvent?.Invoke(new BattleCombatEvent(
                            roundIndex: 0,
                            turnIndex: 0,
                            firstMover: firstMover,
                            eventKind: CombatEventKind.BuffTriggered,
                            attackerSide: unit.TeamSide,
                            attackerId: unit.InstanceId,
                            attackerSlot: unit.SlotIndex,
                            targetSide: unit.TeamSide,
                            targetId: unit.InstanceId,
                            targetSlot: unit.SlotIndex,
                            rawAmount: blockRateBoostPercent,
                            finalAmount: appliedPercent,
                            remainingHp: unit.CurrentHp,
                            maxHp: unit.MaxHp,
                            triggerTags: new[] { blockTag },
                            detailText: blockTag,
                            shieldAmount: unit.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: unit.MaxShield));
                    }
                }

                CharacterProfile profile = ResolveProfileForPassiveScan(unit);
                if (profile != null)
                {
                    string persistentText = profile.HasStructuredPassive
                        ? profile.PassivePersistentLayer
                        : profile.PassiveDescription;
                    if (HasImmunityToKeyword(persistentText, "点数汲取"))
                    {
                        unit.SetPointDrainImmunity(true);
                    }

                    if (HasImmunityToKeyword(persistentText, "点数降低"))
                    {
                        unit.SetPointLossImmunity(true);
                    }

                    bool unitHasShield = unit.CurrentShield > 0;
                    if (profile.PassiveEffects != null && profile.PassiveEffects.Count > 0)
                    {
                        ExecuteStructuredTriggeredEffects(
                            profile.PassiveEffects,
                            "OnBattleStart",
                            profile.PassiveName,
                            unit,
                            unit,
                            unitHasShield,
                            isPierced: false,
                            roundIndex: 0,
                            turnIndex: 0,
                            firstMover: firstMover,
                            allyTeamUnits: teamUnits,
                            emitEvent: emitEvent,
                            triggerAssistAttack: null,
                            applySpiritShackle: null);
                    }

                    if (profile.Effects != null && profile.Effects.Count > 0)
                    {
                        ExecuteStructuredTriggeredEffects(
                            profile.Effects,
                            "OnBattleStart",
                            profile.PassiveName,
                            unit,
                            unit,
                            unitHasShield,
                            isPierced: false,
                            roundIndex: 0,
                            turnIndex: 0,
                            firstMover: firstMover,
                            allyTeamUnits: teamUnits,
                            emitEvent: emitEvent,
                            triggerAssistAttack: null,
                            applySpiritShackle: null);
                    }
                }

                // T39/T42【九重齿轮主脑】：开战确保 2 层【死亡复生-50】与阶段一【集中-全体】
                if (IsNineGearOvermindBoss(unit) && !string.IsNullOrWhiteSpace(unit.InstanceId))
                {
                    _overmindPhaseByUnitId[unit.InstanceId] = 1;
                    if (unit.DeathReviveStacks == 0)
                    {
                        unit.AddDeathRevive(50);
                        unit.AddDeathRevive(50);
                    }

                    if (!unit.HasFocus)
                    {
                        CharacterBase.ApplyTeamFocus(unit, FocusMode.All, teamUnits);
                        emitEvent?.Invoke(new BattleCombatEvent(
                            roundIndex: 0,
                            turnIndex: 0,
                            firstMover: firstMover,
                            eventKind: CombatEventKind.BuffTriggered,
                            attackerSide: unit.TeamSide,
                            attackerId: unit.InstanceId,
                            attackerSlot: unit.SlotIndex,
                            targetSide: unit.TeamSide,
                            targetId: unit.InstanceId,
                            targetSlot: unit.SlotIndex,
                            rawAmount: 1,
                            finalAmount: 1,
                            remainingHp: unit.CurrentHp,
                            maxHp: unit.MaxHp,
                            triggerTags: new[] { "阶段一", "集中", "集中-全体" },
                            detailText: "阶段一 集中-全体",
                            shieldAmount: unit.CurrentShield,
                            shieldAbsorbed: 0,
                            shieldMax: unit.MaxShield,
                            hasElementStateSnapshot: true,
                            targetAttachedElement: unit.AttachedElement,
                            targetIsFrozen: unit.IsFrozen,
                            targetIsStealthed: unit.IsStealthed,
                            targetIsFocused: unit.HasFocus,
                            targetIsShackled: unit.IsSpiritShackled));
                    }
                }
            }
        }

        private int ResolvePersistentHpBoostPercent(ICharacterBase unit)
        {
            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null || string.IsNullOrWhiteSpace(profile.PassivePersistentLayer))
            {
                return 0;
            }

            return ExtractHpBoostPercent(profile.PassivePersistentLayer, _keywordParser);
        }

        private int ResolvePersistentCritRateBoostPercent(ICharacterBase unit)
        {
            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null || string.IsNullOrWhiteSpace(profile.PassivePersistentLayer))
            {
                return 0;
            }

            return ExtractCritRateBoostPercent(profile.PassivePersistentLayer, _keywordParser);
        }

        private int ResolvePersistentDamageUpPercent(ICharacterBase unit)
        {
            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null || string.IsNullOrWhiteSpace(profile.PassivePersistentLayer))
            {
                return 0;
            }

            return ExtractDamageUpPercent(profile.PassivePersistentLayer, _keywordParser);
        }

        private int ResolvePersistentPierceBoostPercent(ICharacterBase unit)
        {
            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null || string.IsNullOrWhiteSpace(profile.PassivePersistentLayer))
            {
                return 0;
            }

            return ExtractPierceRateBoostPercent(profile.PassivePersistentLayer, _keywordParser);
        }

        private int ResolvePersistentDamageTakenDownPercent(ICharacterBase unit)
        {
            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null || string.IsNullOrWhiteSpace(profile.PassivePersistentLayer))
            {
                return 0;
            }

            return ExtractDamageTakenDownPercent(profile.PassivePersistentLayer, _keywordParser);
        }

        private int ResolvePersistentBlockRateBoostPercent(ICharacterBase unit)
        {
            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null || string.IsNullOrWhiteSpace(profile.PassivePersistentLayer))
            {
                return 0;
            }

            return ExtractBlockRateBoostPercent(profile.PassivePersistentLayer, _keywordParser);
        }

        private static bool HasTriggerPassiveToken(ICharacterBase unit, string keywordName)
        {
            if (unit == null || string.IsNullOrWhiteSpace(keywordName))
            {
                return false;
            }

            CharacterProfile profile = ResolveProfileForPassiveScan(unit);
            if (profile == null)
            {
                return false;
            }

            string bracketed = $"【{keywordName}】";
            if (!string.IsNullOrEmpty(profile.PassiveTriggerLayer)
                && profile.PassiveTriggerLayer.IndexOf(bracketed, StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            return !string.IsNullOrEmpty(profile.PassiveDescription)
                && profile.PassiveDescription.IndexOf(bracketed, StringComparison.Ordinal) >= 0;
        }

        private static CharacterProfile ResolveProfileForPassiveScan(ICharacterBase unit)
        {
            if (unit == null)
            {
                return null;
            }

            if (unit is CharacterBase characterBase && characterBase.Profile != null)
            {
                return characterBase.Profile;
            }

            if (CharacterProfileCatalog.Default.TryGetProfile(unit.InstanceId, out CharacterProfile catalogProfile))
            {
                return catalogProfile;
            }

            return null;
        }

        private void ScanTeamForBattleStartPassives(IReadOnlyList<ICharacterBase> teamUnits)
        {
            if (teamUnits == null || teamUnits.Count == 0)
            {
                return;
            }

            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase unit = teamUnits[i];
                if (!IsUnitAlive(unit))
                {
                    continue;
                }

                if (IsPanYanHuangJin(unit) && unit.Col == 0 && !string.IsNullOrWhiteSpace(unit.InstanceId))
                {
                    _goldenShieldGlowUnitIds.Add(unit.InstanceId);
                }

                if (!string.IsNullOrWhiteSpace(unit.InstanceId))
                {
                    if (HasTriggerPassiveToken(unit, SpacetimeFlowTag))
                    {
                        _spacetimeFlowUnitIds.Add(unit.InstanceId);
                    }

                    if (HasTriggerPassiveToken(unit, SpacetimeTraceTag))
                    {
                        _spacetimeTraceUnitIds.Add(unit.InstanceId);
                    }
                }
            }
        }

        private void TriggerRoundOneGoldenShieldGlowForTeam(
            IReadOnlyList<ICharacterBase> teamUnits,
            int roundIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent)
        {
            List<ICharacterBase> aliveSorted = BuildSortedAliveList(teamUnits);
            for (int i = 0; i < aliveSorted.Count; i++)
            {
                ICharacterBase holder = aliveSorted[i];
                if (!IsGoldenShieldGlowActive(holder))
                {
                    continue;
                }

                ApplyTeamGoldenShieldGlow(holder, teamUnits, roundIndex, turnIndex: 0, firstMover, emitEvent);
            }
        }

        private static void ApplyTeamGoldenShieldGlow(
            ICharacterBase source,
            IReadOnlyList<ICharacterBase> teamUnits,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            Action<BattleCombatEvent> emitEvent)
        {
            List<ICharacterBase> aliveAllies = BuildSortedAliveList(teamUnits);
            for (int i = 0; i < aliveAllies.Count; i++)
            {
                ICharacterBase ally = aliveAllies[i];
                ApplySpiritShield(
                    source: source,
                    target: ally,
                    percent: GoldenShieldGlowSpiritShieldPercent,
                    roundIndex: roundIndex,
                    turnIndex: turnIndex,
                    firstMover: firstMover,
                    emitEvent: emitEvent,
                    sourcePassiveTag: GoldenShieldGlowTag);
            }
        }

        private static List<ICharacterBase> BuildSortedAliveList(IReadOnlyList<ICharacterBase> units)
        {
            if (units == null || units.Count == 0)
            {
                return new List<ICharacterBase>(0);
            }

            var alive = new List<ICharacterBase>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (IsUnitAlive(unit))
                {
                    alive.Add(unit);
                }
            }

            alive.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));
            return alive;
        }

        private static bool IsUnitAlive(ICharacterBase unit)
        {
            return unit != null && unit.IsAlive && unit.CurrentHp > 0;
        }
    }
}
