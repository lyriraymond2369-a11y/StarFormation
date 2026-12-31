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
        private readonly SpecialKeywordModuleRegistry _specialKeywordRegistry;

        /// <summary>当前运行时使用的特殊词条模块化注册与分发器。</summary>
        public SpecialKeywordModuleRegistry SpecialKeywordRegistry => _specialKeywordRegistry;

        /// <summary>默认构造（自动装配全部内置特殊词条模块）。</summary>
        public CharacterPassiveRuntime()
            : this(null)
        {
        }

        /// <summary>支持注入自定义特殊词条注册表的构造函数（传入 null 时使用默认内置注册表）。</summary>
        public CharacterPassiveRuntime(SpecialKeywordModuleRegistry specialKeywordRegistry)
        {
            _specialKeywordRegistry = specialKeywordRegistry ?? SpecialKeywordModuleRegistry.CreateDefault();
        }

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
        /// 单位触发【死亡复生】后调用：委托【boss特性】特殊词条模块驱动【九重齿轮主脑】阶段转换（P1 -> P2 -> P3）。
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

            var context = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterDamaged,
                applierKind: SpecialKeywordApplierKind.BossSystem,
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                actor: unit,
                target: unit,
                allyTeam: teamUnits,
                eventEmitter: emitEvent,
                passiveRuntime: this,
                isDeathRevived: true);

            _specialKeywordRegistry.TryDispatchModule(SpecialKeywordModuleIds.BossTrait, context);
        }

        /// <summary>
        /// 单位造成伤害后调用：委托【boss特性】特殊词条模块驱动【九重齿轮主脑】阶段三触发被动（每次造成伤害后获得【伤害提升-15】与【战役激增-50】）。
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

            var context = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnAfterDamaged,
                applierKind: SpecialKeywordApplierKind.BossSystem,
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                actor: attacker,
                target: receiver,
                attacker: attacker,
                eventEmitter: emitEvent,
                passiveRuntime: this,
                damageAmount: dealtDamage,
                isDeathRevived: false);

            _specialKeywordRegistry.TryDispatchModule(SpecialKeywordModuleIds.BossTrait, context);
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

            var context = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnUnitDefeated,
                applierKind: SpecialKeywordApplierKind.AllyTeam,
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                actor: defeatedUnit,
                allyTeam: teamUnits,
                playerUnits: playerUnits,
                enemyUnits: enemyUnits,
                eventEmitter: emitEvent,
                passiveRuntime: this);

            _specialKeywordRegistry.TryDispatchModule(SpecialKeywordModuleIds.GoldenShieldGlow, context);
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

                // T39/T89【boss特性】：委托特殊词条模块施加开战【伤害提升-15】【连击-1】【群攻-1】
                var bossTraitInitContext = new SpecialKeywordContext(
                    timing: CombatTriggerTiming.OnBattleStart,
                    applierKind: SpecialKeywordApplierKind.BossSystem,
                    roundIndex: 0,
                    turnIndex: 0,
                    firstMover: firstMover,
                    actor: unit,
                    allyTeam: teamUnits,
                    enemyTeam: enemyTeamUnits,
                    eventEmitter: emitEvent,
                    passiveRuntime: this,
                    subAction: BossTraitSpecialKeywordModule.SubActionTraitInit);
                _specialKeywordRegistry.TryDispatchModule(SpecialKeywordModuleIds.BossTrait, bossTraitInitContext);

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

                // T39/T42/T89【九重齿轮主脑】：委托【boss特性】模块确保开战 2 层【死亡复生-50】与阶段一【集中-全体】
                var overmindInitContext = new SpecialKeywordContext(
                    timing: CombatTriggerTiming.OnBattleStart,
                    applierKind: SpecialKeywordApplierKind.BossSystem,
                    roundIndex: 0,
                    turnIndex: 0,
                    firstMover: firstMover,
                    actor: unit,
                    allyTeam: teamUnits,
                    enemyTeam: enemyTeamUnits,
                    eventEmitter: emitEvent,
                    passiveRuntime: this,
                    subAction: BossTraitSpecialKeywordModule.SubActionOvermindInit);
                _specialKeywordRegistry.TryDispatchModule(SpecialKeywordModuleIds.BossTrait, overmindInitContext);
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

            var goldenShieldScanContext = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnBattleStart,
                applierKind: SpecialKeywordApplierKind.AllyTeam,
                roundIndex: 0,
                turnIndex: 0,
                allyTeam: teamUnits,
                passiveRuntime: this);
            _specialKeywordRegistry.TryDispatchModule(SpecialKeywordModuleIds.GoldenShieldGlow, goldenShieldScanContext);

            for (int i = 0; i < teamUnits.Count; i++)
            {
                ICharacterBase unit = teamUnits[i];
                if (!IsUnitAlive(unit))
                {
                    continue;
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
            var context = new SpecialKeywordContext(
                timing: CombatTriggerTiming.OnFullRoundStart,
                applierKind: SpecialKeywordApplierKind.AllyTeam,
                roundIndex: roundIndex,
                turnIndex: 0,
                firstMover: firstMover,
                allyTeam: teamUnits,
                eventEmitter: emitEvent,
                passiveRuntime: this);

            _specialKeywordRegistry.TryDispatchModule(SpecialKeywordModuleIds.GoldenShieldGlow, context);
        }

        internal bool TryActivateGoldenShieldGlow(ICharacterBase unit)
        {
            if (!IsUnitAlive(unit)
                || !IsPanYanHuangJin(unit)
                || unit.Col != 0
                || string.IsNullOrWhiteSpace(unit.InstanceId))
            {
                return false;
            }

            return _goldenShieldGlowUnitIds.Add(unit.InstanceId);
        }

        internal bool TryRegisterBossTraitUnit(string unitInstanceId)
        {
            return !string.IsNullOrWhiteSpace(unitInstanceId) && _bossTraitUnitIds.Add(unitInstanceId);
        }

        internal void SetOvermindBossPhase(string unitInstanceId, int phase)
        {
            if (!string.IsNullOrWhiteSpace(unitInstanceId))
            {
                _overmindPhaseByUnitId[unitInstanceId] = phase;
            }
        }

        internal bool TryGetOvermindBossPhase(string unitInstanceId, out int phase)
        {
            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                phase = 0;
                return false;
            }

            return _overmindPhaseByUnitId.TryGetValue(unitInstanceId, out phase);
        }

        internal static List<ICharacterBase> SortAliveUnitsBySlot(IReadOnlyList<ICharacterBase> units)
        {
            return BuildSortedAliveList(units);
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
