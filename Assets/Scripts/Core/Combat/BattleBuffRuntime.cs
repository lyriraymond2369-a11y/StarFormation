using System;
using System.Collections.Generic;
using StarGrid.Core.Buff;

namespace StarGrid.Core.Combat
{
    /// <summary>
    /// 战斗管线局内 Buff 触发钩子接口（纯 C#，用于条件节奏与破防战意结算）。
    /// </summary>
    public interface IBattleBuffHook
    {
        /// <summary>新战斗开始时重置局内动态叠层状态。</summary>
        void ResetForBattle();

        /// <summary>每个大回合开始时触发（例如存活单位回合续航回血，严禁对阵亡单位回血）。</summary>
        void OnRoundStart(
            int roundIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent);

        /// <summary>在伤害正式结算前修正原始伤害并写入本步触发的 Buff 标签。</summary>
        int ModifyDamage(
            ICharacterBase attacker,
            ICharacterBase defender,
            int baseRawDamage,
            int roundIndex,
            TeamSide firstMover,
            List<string> triggerTags);

        /// <summary>单次攻击落地后触发（例如战意叠层在造成 >0 伤害后按上限递增）。</summary>
        void OnAttackResolved(
            ICharacterBase attacker,
            ICharacterBase defender,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            int actualDamage,
            Action<BattleCombatEvent> emitEvent);
    }

    /// <summary>
    /// 基于 BuffSystem 的战斗局内 Buff 运行时结算器：
    /// 负责先手突袭、低血护体、坚韧反击、回合续航（跳过阵亡）、破甲锋芒（DEF≥0）与战意叠层（有上限）。
    /// </summary>
    public sealed class BattleBuffRuntime : IBattleBuffHook
    {
        private readonly BuffSystem _buffSystem;
        private readonly Dictionary<string, int> _fervorStacksByUnitId = new Dictionary<string, int>(StringComparer.Ordinal);

        public BattleBuffRuntime(BuffSystem buffSystem)
        {
            _buffSystem = buffSystem ?? throw new ArgumentNullException(nameof(buffSystem));
        }

        /// <summary>返回当前已激活的 Buff 只读列表（供 BattlePipeline 自动挂载虚无/融合运行时）。</summary>
        public IReadOnlyList<BuffDefinition> ActiveBuffs => _buffSystem.ActiveBuffs;

        /// <summary>
        /// 查询指定单位本场已叠加的战意层数（只读查询，供 UI 悬停浮窗使用）。
        /// </summary>
        public int GetUnitFervorStacks(string unitInstanceId)
        {
            if (string.IsNullOrWhiteSpace(unitInstanceId))
            {
                return 0;
            }

            return _fervorStacksByUnitId.TryGetValue(unitInstanceId, out int stacks) ? stacks : 0;
        }

        /// <inheritdoc />
        public void ResetForBattle()
        {
            _fervorStacksByUnitId.Clear();
        }

        /// <inheritdoc />
        public void OnRoundStart(
            int roundIndex,
            TeamSide firstMover,
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits,
            Action<BattleCombatEvent> emitEvent)
        {
            if (playerUnits == null || playerUnits.Count == 0)
            {
                return;
            }

            int regenAmount = SumActiveBuffInt(BuffEffectType.RoundStartRegenFlat, out string regenTag);
            if (regenAmount <= 0)
            {
                return;
            }

            var aliveSorted = new List<ICharacterBase>(playerUnits.Count);
            for (int i = 0; i < playerUnits.Count; i++)
            {
                ICharacterBase unit = playerUnits[i];
                if (unit != null && unit.IsAlive && unit.CurrentHp > 0)
                {
                    aliveSorted.Add(unit);
                }
            }

            aliveSorted.Sort((a, b) => a.SlotIndex.CompareTo(b.SlotIndex));

            string tag = string.IsNullOrWhiteSpace(regenTag) ? "回合续航" : regenTag;
            for (int i = 0; i < aliveSorted.Count; i++)
            {
                ICharacterBase unit = aliveSorted[i];
                if (!unit.IsAlive || unit.CurrentHp <= 0)
                {
                    continue;
                }

                int actualHeal = unit.Heal(regenAmount);
                if (actualHeal > 0)
                {
                    emitEvent?.Invoke(new BattleCombatEvent(
                        roundIndex: roundIndex,
                        turnIndex: 0,
                        firstMover: firstMover,
                        eventKind: CombatEventKind.Heal,
                        attackerSide: TeamSide.Player,
                        attackerId: unit.InstanceId,
                        attackerSlot: unit.SlotIndex,
                        targetSide: TeamSide.Player,
                        targetId: unit.InstanceId,
                        targetSlot: unit.SlotIndex,
                        rawAmount: regenAmount,
                        finalAmount: actualHeal,
                        remainingHp: unit.CurrentHp,
                        maxHp: unit.MaxHp,
                        triggerTags: new[] { tag },
                        overloadStacks: 0,
                        detailText: $"{tag} +{actualHeal}",
                        shieldAmount: unit.CurrentShield,
                        shieldAbsorbed: 0,
                        shieldMax: unit.MaxShield));
                }
            }
        }

        /// <inheritdoc />
        public int ModifyDamage(
            ICharacterBase attacker,
            ICharacterBase defender,
            int baseRawDamage,
            int roundIndex,
            TeamSide firstMover,
            List<string> triggerTags)
        {
            if (attacker == null || defender == null)
            {
                return Math.Max(0, baseRawDamage);
            }

            int damage = Math.Max(0, baseRawDamage);

            // 若外部伤害计算器因免疫/闪避（如 Boss P2 偶数回合相位偏移）将本应 >0 的攻击清零，则不绕过免疫。
            bool externallyImmune = baseRawDamage == 0 && attacker.Attack > defender.Defense;
            if (externallyImmune)
            {
                return 0;
            }

            if (attacker.TeamSide == TeamSide.Player)
            {
                int armorPierce = SumActiveBuffInt(BuffEffectType.ArmorPierceFlat, out string pierceTag);
                if (armorPierce > 0 && defender.Defense > 0)
                {
                    int effectiveDef = Math.Max(0, defender.Defense - armorPierce);
                    int piercedDamage = Math.Max(0, attacker.Attack - effectiveDef);
                    if (piercedDamage > damage)
                    {
                        damage = piercedDamage;
                        AddUniqueTag(triggerTags, string.IsNullOrWhiteSpace(pierceTag) ? "破甲锋芒" : pierceTag);
                    }
                }

                if (roundIndex == 1 && firstMover == TeamSide.Player)
                {
                    int firstStrikeBonus = SumActiveBuffInt(BuffEffectType.FirstMoverStrikeBonus, out string strikeTag);
                    if (firstStrikeBonus > 0)
                    {
                        damage += firstStrikeBonus;
                        AddUniqueTag(triggerTags, string.IsNullOrWhiteSpace(strikeTag) ? "先手突袭" : strikeTag);
                    }
                }

                if (IsLowHp(attacker))
                {
                    int counterBonus = SumActiveBuffInt(BuffEffectType.LowHpCounterAttackBonus, out string counterTag);
                    if (counterBonus > 0)
                    {
                        damage += counterBonus;
                        AddUniqueTag(triggerTags, string.IsNullOrWhiteSpace(counterTag) ? "坚韧反击" : counterTag);
                    }
                }

                int fervorPerStack = SumFervorPerStack(out int _, out string fervorTag);
                if (fervorPerStack > 0
                    && _fervorStacksByUnitId.TryGetValue(attacker.InstanceId, out int currentFervor)
                    && currentFervor > 0)
                {
                    damage += fervorPerStack * currentFervor;
                    AddUniqueTag(triggerTags, string.IsNullOrWhiteSpace(fervorTag) ? "战意叠层" : fervorTag);
                }
            }

            if (defender.TeamSide == TeamSide.Player)
            {
                if (defender.Col == 0)
                {
                    int frontReduction = SumActiveBuffInt(BuffEffectType.FrontRowDamageReductionFlat, out string frontTag);
                    if (frontReduction > 0 && damage > 0)
                    {
                        damage = Math.Max(0, damage - frontReduction);
                        AddUniqueTag(triggerTags, string.IsNullOrWhiteSpace(frontTag) ? "前排壁垒" : frontTag);
                    }
                }

                if (IsLowHp(defender))
                {
                    int lowHpGuard = SumActiveBuffInt(BuffEffectType.LowHpGuardReduction, out string guardTag);
                    if (lowHpGuard > 0 && damage > 0)
                    {
                        damage = Math.Max(0, damage - lowHpGuard);
                        AddUniqueTag(triggerTags, string.IsNullOrWhiteSpace(guardTag) ? "低血护体" : guardTag);
                    }
                }
            }

            return Math.Max(0, damage);
        }

        /// <inheritdoc />
        public void OnAttackResolved(
            ICharacterBase attacker,
            ICharacterBase defender,
            int roundIndex,
            int turnIndex,
            TeamSide firstMover,
            int actualDamage,
            Action<BattleCombatEvent> emitEvent)
        {
            if (attacker == null
                || attacker.TeamSide != TeamSide.Player
                || !attacker.IsAlive
                || attacker.CurrentHp <= 0
                || actualDamage <= 0)
            {
                return;
            }

            int fervorPerStack = SumFervorPerStack(out int stackCap, out string fervorTag);
            if (fervorPerStack <= 0 || stackCap <= 0)
            {
                return;
            }

            int currentStacks = GetUnitFervorStacks(attacker.InstanceId);
            if (currentStacks >= stackCap)
            {
                return;
            }

            int nextStacks = currentStacks + 1;
            _fervorStacksByUnitId[attacker.InstanceId] = nextStacks;

            string tag = string.IsNullOrWhiteSpace(fervorTag) ? "战意叠层" : fervorTag;
            emitEvent?.Invoke(new BattleCombatEvent(
                roundIndex: roundIndex,
                turnIndex: turnIndex,
                firstMover: firstMover,
                eventKind: CombatEventKind.BuffTriggered,
                attackerSide: TeamSide.Player,
                attackerId: attacker.InstanceId,
                attackerSlot: attacker.SlotIndex,
                targetSide: TeamSide.Player,
                targetId: attacker.InstanceId,
                targetSlot: attacker.SlotIndex,
                rawAmount: nextStacks,
                finalAmount: nextStacks,
                remainingHp: attacker.CurrentHp,
                maxHp: attacker.MaxHp,
                triggerTags: new[] { tag },
                overloadStacks: 0,
                detailText: $"{tag} {nextStacks}/{stackCap}",
                shieldAmount: attacker.CurrentShield,
                shieldAbsorbed: 0,
                shieldMax: attacker.MaxShield));
        }

        private int SumActiveBuffInt(BuffEffectType effectType, out string triggerTag)
        {
            triggerTag = string.Empty;
            IReadOnlyList<BuffDefinition> active = _buffSystem.ActiveBuffs;
            int total = 0;

            for (int i = 0; i < active.Count; i++)
            {
                BuffDefinition buff = active[i];
                if (buff != null && buff.EffectType == effectType)
                {
                    total += (int)Math.Round(buff.Value, MidpointRounding.AwayFromZero);
                    if (string.IsNullOrEmpty(triggerTag) && !string.IsNullOrWhiteSpace(buff.TriggerTag))
                    {
                        triggerTag = buff.TriggerTag;
                    }
                }
            }

            return total;
        }

        private int SumFervorPerStack(out int stackCap, out string triggerTag)
        {
            stackCap = 0;
            triggerTag = string.Empty;
            IReadOnlyList<BuffDefinition> active = _buffSystem.ActiveBuffs;
            int perStack = 0;

            for (int i = 0; i < active.Count; i++)
            {
                BuffDefinition buff = active[i];
                if (buff != null && buff.EffectType == BuffEffectType.BattleFervorPerHit)
                {
                    perStack += (int)Math.Round(buff.Value, MidpointRounding.AwayFromZero);
                    int cap = buff.ParameterCap > 0 ? buff.ParameterCap : 5;
                    if (cap > stackCap)
                    {
                        stackCap = cap;
                    }

                    if (string.IsNullOrEmpty(triggerTag) && !string.IsNullOrWhiteSpace(buff.TriggerTag))
                    {
                        triggerTag = buff.TriggerTag;
                    }
                }
            }

            return perStack;
        }

        private static bool IsLowHp(ICharacterBase unit)
        {
            return unit != null && unit.IsAlive && unit.MaxHp > 0 && (long)unit.CurrentHp * 2L <= unit.MaxHp;
        }

        private static void AddUniqueTag(List<string> tags, string tag)
        {
            if (tags == null || string.IsNullOrWhiteSpace(tag))
            {
                return;
            }

            for (int i = 0; i < tags.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(tags[i], tag))
                {
                    return;
                }
            }

            tags.Add(tag);
        }
    }
}
