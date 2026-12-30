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
    public sealed partial class CharacterPassiveRuntime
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

            ApplyBattleStartPersistentPassivesForTeam(firstTeam, secondTeam, firstMover, emitEvent);
            ApplyBattleStartPersistentPassivesForTeam(secondTeam, firstTeam, firstMover, emitEvent);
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

        private void ApplyBattleStartPersistentPassivesForTeam(
            IReadOnlyList<ICharacterBase> teamUnits,
            IReadOnlyList<ICharacterBase> enemyTeamUnits,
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
                            applySpiritShackle: null,
                            enemyTeamUnits: enemyTeamUnits);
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
                            applySpiritShackle: null,
                            enemyTeamUnits: enemyTeamUnits);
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
                        unit.SetUncappedUltimatePoints(true);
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
