using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Keywords;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T26.1 EditMode 验收测试：【疾风·落叶】（星灵_疾风落叶）数据、词条与战斗钩子。
    /// 覆盖 4 组断言：
    /// a) JSON 加载与词条审计：Schema v2 档案（TwoStar / Speedster / Anemo，四维 104-25-7-21，customKeywords 为空）
    ///    经 CharacterDatabaseJsonLoader 正确加载（含目录批量加载），CharacterKeywordAuditor 零错误、零警告；
    /// b) 开战【点数储备】与常驻【破击提升-20】：Initialize 后 HasPointReserve == true，PierceRate 0.25 -> 0.45 且只叠加一次；
    /// c) 大招【点数汲取-1】与免疫校验：命中持点存活目标触发 BuffTriggered 事件（目标 -1 / 自身 +1），
    ///    目标 SetPointDrainImmunity(true) 时不扣点、不加点且不发汲取事件；
    /// d) 大招风附着反应与【连携】：大招命中预先附着火/水/雷/冰元素的目标时 AttachedElement == Anemo 且触发 Swirl（扩散），
    ///    结算后由 NextAliveAllyDpsOrSpeedster 选中的顺位存活主攻/速攻队友立即执行 1 次带【连携】标签的追加攻击。
    /// </summary>
    [TestFixture]
    public sealed class T261JiFengLuoYeTests
    {
        private const string JiFengUnitId = "星灵_疾风落叶";
        private const string JiFengDisplayName = "疾风·落叶";

        private sealed class ScriptedRandomSource : IRandomSource
        {
            private readonly Queue<int> _rolls;

            public ScriptedRandomSource(params int[] rolls)
            {
                _rolls = new Queue<int>(rolls ?? Array.Empty<int>());
            }

            public int NextInclusive(int min, int max)
            {
                int value = _rolls.Count > 0 ? _rolls.Dequeue() : max;
                return Math.Min(max, Math.Max(min, value));
            }
        }

        private static string JiFengJsonPath =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Characters", JiFengUnitId + ".json");

        private static string CharactersDirectory =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Characters");

        private static CharacterProfileDto LoadJiFengDto()
        {
            Assert.IsTrue(File.Exists(JiFengJsonPath), "缺少角色 JSON：" + JiFengJsonPath);
            byte[] bytes = File.ReadAllBytes(JiFengJsonPath);
            string text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            return CharacterDatabaseJsonLoader.ParseProfileDto(text, JiFengUnitId + ".json");
        }

        private static CharacterDefinition LoadJiFengDefinition()
        {
            return LoadJiFengDto().ToCharacterDefinition();
        }

        private static CharacterBase CreateJiFeng(CharacterDefinition def, TeamSide side, int slot)
        {
            return new CharacterBase(
                roleType: def.RoleType,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: def.UnitId,
                maxHpOverride: def.MaxHp,
                attackOverride: def.Attack,
                defenseOverride: def.Defense,
                speedOverride: def.Speed,
                profile: def.ToCharacterProfile(),
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: def.PierceRate,
                maxUltimatePointsOverride: def.MaxUltimatePoints);
        }

        private static CharacterBase CreateSimpleUnit(
            string id,
            TeamSide side,
            int slot,
            int hp = 1000,
            int atk = 0,
            int def = 0,
            int spd = 1,
            RoleType role = RoleType.Tank,
            int? maxUltimatePoints = null,
            CharacterProfile profile = null)
        {
            return new CharacterBase(
                roleType: role,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: id,
                maxHpOverride: hp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                profile: profile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0,
                maxUltimatePointsOverride: maxUltimatePoints);
        }

        private static BattlePipeline CreatePipeline(IRandomSource randomSource, bool enableAutoUltimate = false)
        {
            return new BattlePipeline(
                config: GameConfig.Default,
                targetSelector: new RowPriorityTargetSelector(GameConfig.Default),
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: randomSource,
                ultimateHook: null,
                enableAutoUltimate: enableAutoUltimate);
        }

        private static bool HasTag(BattleActionRecord record, string tag)
        {
            return record != null
                && record.TriggerTags != null
                && record.TriggerTags.Any(t => string.Equals(t, tag, StringComparison.Ordinal));
        }

        private static bool HasTag(BattleCombatEvent combatEvent, string tag)
        {
            return combatEvent != null
                && combatEvent.TriggerTags != null
                && combatEvent.TriggerTags.Any(t => string.Equals(t, tag, StringComparison.Ordinal));
        }

        private static void AssertEffectListsEqual(
            IReadOnlyList<CharacterEffectEntryDto> expected,
            IReadOnlyList<CharacterEffectEntryDto> actual,
            string context)
        {
            Assert.IsNotNull(actual, context + " effects 不应为 null。");
            Assert.AreEqual(expected.Count, actual.Count, context + " effects 数量不一致。");
            for (int i = 0; i < expected.Count; i++)
            {
                CharacterEffectEntryDto e = expected[i];
                CharacterEffectEntryDto a = actual[i];
                Assert.AreEqual(e.Trigger, a.Trigger, $"{context}[{i}].trigger");
                Assert.AreEqual(e.Condition, a.Condition, $"{context}[{i}].condition");
                Assert.AreEqual(e.Target, a.Target, $"{context}[{i}].target");
                Assert.AreEqual(e.Effect, a.Effect, $"{context}[{i}].effect");
                Assert.AreEqual(e.Value, a.Value, $"{context}[{i}].value");
                Assert.AreEqual(e.Element, a.Element, $"{context}[{i}].element");
                Assert.AreEqual(e.Keywords.Count, a.Keywords.Count, $"{context}[{i}].keywords 数量");
                for (int k = 0; k < e.Keywords.Count; k++)
                {
                    Assert.AreEqual(e.Keywords[k], a.Keywords[k], $"{context}[{i}].keywords[{k}]");
                }
            }
        }

        // ==================================================================
        // a) JSON 加载与词条审计
        // ==================================================================

        [Test]
        public void JiFengLuoYe_DataFile_SchemaV2_LoadsThroughLoader_AndAuditClean()
        {
            Assert.IsTrue(File.Exists(JiFengJsonPath), "缺少角色 JSON：" + JiFengJsonPath);

            byte[] bytes = File.ReadAllBytes(JiFengJsonPath);
            Assert.GreaterOrEqual(bytes.Length, 3, "JSON 文件内容过短。");
            Assert.IsFalse(
                bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                "星灵_疾风落叶.json 必须为 UTF-8 无 BOM。");
            string jsonText = new UTF8Encoding(false, true).GetString(bytes);

            CharacterProfileDto dto = CharacterDatabaseJsonLoader.ParseProfileDto(jsonText, JiFengUnitId + ".json");
            Assert.AreEqual(2, dto.SchemaVersion, "Schema 版本应为 2。");
            Assert.AreEqual(JiFengUnitId, dto.UnitId);
            Assert.AreEqual(JiFengDisplayName, dto.DisplayName);
            Assert.AreEqual("疾风·落叶", dto.Title);
            Assert.AreEqual(TeamSide.Player, dto.TeamSide);
            Assert.IsTrue(dto.IsPlayerRoster);
            Assert.AreEqual(RoleType.Speedster, dto.RoleType);
            Assert.AreEqual(RarityTier.TwoStar, dto.Rarity);
            Assert.AreEqual(ElementType.Anemo, dto.Element);

            // 四维 104 / 25 / 7 / 21
            Assert.AreEqual(104, dto.MaxHp);
            Assert.AreEqual(25, dto.Attack);
            Assert.AreEqual(7, dto.Defense);
            Assert.AreEqual(21, dto.Speed);

            // 可空暴击/防暴/格挡/破击/大招上限回退职业默认
            Assert.IsNull(dto.CritRate);
            Assert.IsNull(dto.CritResist);
            Assert.IsNull(dto.BlockRate);
            Assert.IsNull(dto.PierceRate);
            Assert.IsNull(dto.MaxUltimatePoints);

            // 不声明任何专有词条
            Assert.AreEqual(0, dto.CustomKeywords.Count, "疾风·落叶不应声明专有词条。");

            // 普攻：掠风截击 1.5x（2★ 统一速攻倍率），无结构化附效
            Assert.AreEqual("掠风截击", dto.BasicAttack.Name);
            Assert.AreEqual(1.5, dto.BasicAttack.Multiplier, 1e-12);
            Assert.AreEqual(0, dto.BasicAttack.Effects.Count, "普攻不应配置结构化效果。");

            // 大招：裂空追刃 3.0x（2★ 统一速攻倍率），3 条结构化效果（附风 / 点数汲取-1 / 连携）
            Assert.AreEqual("裂空追刃", dto.Ultimate.Name);
            Assert.AreEqual(3.0, dto.Ultimate.Multiplier, 1e-12);
            Assert.AreEqual(3, dto.Ultimate.Effects.Count, "大招应配置 3 条结构化效果。");

            CharacterEffectEntryDto ultHitElement = dto.Ultimate.Effects[0];
            Assert.AreEqual("OnUltimateHit", ultHitElement.Trigger);
            Assert.IsNull(ultHitElement.Condition);
            Assert.AreEqual("PrimaryTarget", ultHitElement.Target);
            Assert.AreEqual("ApplyElementAttachment", ultHitElement.Effect);
            Assert.AreEqual(ElementType.Anemo, ultHitElement.Element);

            CharacterEffectEntryDto ultResolvedDrain = dto.Ultimate.Effects[1];
            Assert.AreEqual("OnUltimateResolved", ultResolvedDrain.Trigger);
            Assert.IsNull(ultResolvedDrain.Condition);
            Assert.AreEqual("PrimaryTarget", ultResolvedDrain.Target);
            Assert.AreEqual("GrantKeywords", ultResolvedDrain.Effect);
            Assert.AreEqual(1.0, ultResolvedDrain.Value.Value, 1e-12);
            CollectionAssert.AreEqual(new[] { "点数汲取-1" }, ultResolvedDrain.Keywords.ToArray());

            CharacterEffectEntryDto ultResolvedAssist = dto.Ultimate.Effects[2];
            Assert.AreEqual("OnUltimateResolved", ultResolvedAssist.Trigger);
            Assert.IsNull(ultResolvedAssist.Condition);
            Assert.AreEqual("NextAliveAllyDpsOrSpeedster", ultResolvedAssist.Target);
            Assert.AreEqual("GrantKeywords", ultResolvedAssist.Effect);
            Assert.IsNull(ultResolvedAssist.Value);
            CollectionAssert.AreEqual(new[] { "连携" }, ultResolvedAssist.Keywords.ToArray());

            // 被动：风刃流光【速攻被动】/【破击提升-20】/ 开战【点数储备】
            Assert.AreEqual("风刃流光", dto.Passive.Name);
            Assert.AreEqual("【速攻被动】", dto.Passive.RoleLayer);
            Assert.AreEqual("【破击提升-20】", dto.Passive.PersistentLayer);
            Assert.AreEqual("战斗开始时，获得【点数储备】", dto.Passive.TriggerLayer);
            Assert.AreEqual(1, dto.Passive.Effects.Count, "被动应配置 1 条 OnBattleStart 结构化效果。");
            Assert.AreEqual("OnBattleStart", dto.Passive.Effects[0].Trigger);
            Assert.IsNull(dto.Passive.Effects[0].Condition);
            Assert.AreEqual("Self", dto.Passive.Effects[0].Target);
            Assert.AreEqual("GrantKeywords", dto.Passive.Effects[0].Effect);
            CollectionAssert.AreEqual(new[] { "点数储备" }, dto.Passive.Effects[0].Keywords.ToArray());

            // JSON 往返无损 + ToCharacterDefinition / ToCharacterProfile 透传
            string exported = CharacterDatabaseJsonLoader.ToJson(dto, indented: true);
            CharacterProfileDto reparsed = CharacterDatabaseJsonLoader.ParseProfileDto(
                exported,
                JiFengUnitId + ".roundtrip.json");
            Assert.AreEqual(dto.SchemaVersion, reparsed.SchemaVersion);
            Assert.AreEqual(dto.UnitId, reparsed.UnitId);
            Assert.AreEqual(dto.BasicAttack.Multiplier, reparsed.BasicAttack.Multiplier, 1e-12);
            Assert.AreEqual(dto.Ultimate.Multiplier, reparsed.Ultimate.Multiplier, 1e-12);
            AssertEffectListsEqual(dto.Ultimate.Effects, reparsed.Ultimate.Effects, "roundtrip.ultimate");
            AssertEffectListsEqual(dto.Passive.Effects, reparsed.Passive.Effects, "roundtrip.passive");
            Assert.AreEqual(exported, CharacterDatabaseJsonLoader.ToJson(reparsed, indented: true), "JSON 往返应为确定性的。");

            CharacterDefinition definition = dto.ToCharacterDefinition();
            AssertEffectListsEqual(dto.Ultimate.Effects, definition.UltimateEffects, "definition.ultimate");
            AssertEffectListsEqual(dto.Passive.Effects, definition.PassiveEffects, "definition.passive");
            CharacterProfile profile = definition.ToCharacterProfile();
            AssertEffectListsEqual(dto.Ultimate.Effects, profile.UltimateEffects, "profile.ultimate");
            AssertEffectListsEqual(dto.Passive.Effects, profile.PassiveEffects, "profile.passive");
            Assert.AreEqual(ElementType.Anemo, profile.Element);
            Assert.AreEqual(RarityTier.TwoStar, profile.Rarity);

            // 目录批量加载（Resources/Data/Characters）也能正确载入
            CharacterDatabase diskDatabase = CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
            Assert.IsTrue(diskDatabase.Contains(JiFengUnitId), "目录加载应包含 星灵_疾风落叶。");
            CharacterDefinition loadedDefinition = diskDatabase.GetById(JiFengUnitId);
            Assert.IsNotNull(loadedDefinition);
            Assert.AreEqual(RoleType.Speedster, loadedDefinition.RoleType);
            Assert.AreEqual(RarityTier.TwoStar, loadedDefinition.Rarity);
            Assert.AreEqual(ElementType.Anemo, loadedDefinition.Element);
            Assert.AreEqual(104, loadedDefinition.MaxHp);
            Assert.AreEqual(25, loadedDefinition.Attack);
            Assert.AreEqual(7, loadedDefinition.Defense);
            Assert.AreEqual(21, loadedDefinition.Speed);
            Assert.AreEqual(0, loadedDefinition.CustomKeywords.Count);
            AssertEffectListsEqual(dto.Ultimate.Effects, loadedDefinition.UltimateEffects, "disk.ultimate");
            AssertEffectListsEqual(dto.Passive.Effects, loadedDefinition.PassiveEffects, "disk.passive");

            // 词条审计：零错误、零警告
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditDefinition(definition);
            string summary = report.FormatSummary();
            Assert.IsFalse(report.HasErrors, "词条审计不应有错误：\n" + summary);
            Assert.AreEqual(0, report.UnknownCount, "词条审计不应有未知令牌：\n" + summary);
            Assert.AreEqual(0, report.ForbiddenSymbolWarnings.Count, "不应包含禁用符号：\n" + summary);
            Assert.AreEqual(0, report.BareKeywordWarnings.Count, "不应包含裸关键词告警：\n" + summary);
        }

        // ==================================================================
        // b) 开战【点数储备】与常驻【破击提升-20】
        // ==================================================================

        [Test]
        public void JiFengLuoYe_InitializeForBattle_GrantsPointReserve_AndRaisesPierceRate25To45Once()
        {
            CharacterDefinition def = LoadJiFengDefinition();
            CharacterBase jiFeng = CreateJiFeng(def, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit("T261_B_ENEMY", TeamSide.Enemy, slot: 1, hp: 100000, atk: 0, def: 0, spd: 1);

            // 速攻职业基础破击率 0.25；开战前不应持有【点数储备】
            Assert.AreEqual(0.25, jiFeng.PierceRate, 1e-12, "速攻职业基础破击率应为 0.25。");
            Assert.IsFalse(jiFeng.HasPointReserve, "开战前不应已持有【点数储备】。");

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
            pipeline.Initialize(new ICharacterBase[] { jiFeng }, new ICharacterBase[] { enemy });

            Assert.IsTrue(jiFeng.HasPointReserve, "开战被动应授予【点数储备】。");
            Assert.AreEqual(0.45, jiFeng.PierceRate, 1e-12, "常驻【破击提升-20】应把破击率由 0.25 提升至 0.45，且只叠加一次。");

            List<BattleCombatEvent> pierceEvents = pipeline.CombatEvents
                .Where(e => e.EventKind == CombatEventKind.BuffTriggered && HasTag(e, "破击提升-20"))
                .ToList();
            Assert.AreEqual(1, pierceEvents.Count, "【破击提升-20】开战只应结算 1 次，不得重复叠加。");
            BattleCombatEvent pierceEvent = pierceEvents[0];
            Assert.AreEqual(0, pierceEvent.RoundIndex);
            Assert.AreEqual(0, pierceEvent.TurnIndex);
            Assert.AreEqual(JiFengUnitId, pierceEvent.AttackerId);
            Assert.AreEqual(JiFengUnitId, pierceEvent.TargetId);
            Assert.AreEqual(20, pierceEvent.RawAmount);
            Assert.AreEqual(20, pierceEvent.FinalAmount);

            List<BattleCombatEvent> reserveEvents = pipeline.CombatEvents
                .Where(e => e.EventKind == CombatEventKind.BuffTriggered && HasTag(e, "点数储备"))
                .ToList();
            Assert.AreEqual(1, reserveEvents.Count, "开战【点数储备】应结算 1 次并发出 BuffTriggered 事件。");
            Assert.AreEqual(JiFengUnitId, reserveEvents[0].TargetId);
        }

        // ==================================================================
        // c) 大招【点数汲取-1】与免疫校验
        // ==================================================================

        [Test]
        public void JiFengLuoYe_UltimateHit_DrainsOnePointFromTarget_AndGainsOneWithEvent()
        {
            CharacterDefinition def = LoadJiFengDefinition();
            CharacterBase jiFeng = CreateJiFeng(def, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit(
                "T261_C_ENEMY",
                TeamSide.Enemy,
                slot: 1,
                hp: 5000,
                atk: 0,
                def: 0,
                spd: 1,
                maxUltimatePoints: 4);

            var actions = new List<BattleActionRecord>();
            int attackerPointsAtDrain = -1;
            int targetPointsAtDrain = -1;
            int drainEventCount = 0;
            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: true);
            pipeline.ActionExecuted += r => { if (r != null) { actions.Add(r); } };
            pipeline.CombatEventRecorded += e =>
            {
                if (e.EventKind == CombatEventKind.BuffTriggered && HasTag(e, "点数汲取-1"))
                {
                    drainEventCount++;
                    attackerPointsAtDrain = jiFeng.CurrentUltimatePoints;
                    targetPointsAtDrain = enemy.CurrentUltimatePoints;
                }
            };
            pipeline.Initialize(new ICharacterBase[] { jiFeng }, new ICharacterBase[] { enemy });

            // 目标预先持有 2 点大招点数
            enemy.GainUltimatePoints(2);
            Assert.AreEqual(2, enemy.CurrentUltimatePoints);
            Assert.IsTrue(jiFeng.HasPointReserve, "开战【点数储备】应已就绪。");

            Assert.IsTrue(pipeline.StepRound());

            BattleActionRecord ultAction = actions.FirstOrDefault(a => a.ActorId == JiFengUnitId && a.IsUltimate);
            Assert.IsNotNull(ultAction, "【点数储备】应在首回合将大招点数充满并释放大招。");
            Assert.AreEqual("T261_C_ENEMY", ultAction.TargetId);
            Assert.IsTrue(enemy.IsAlive, "目标应存活以承接大招后置效果。");

            Assert.AreEqual(1, drainEventCount, "大招命中持点存活目标应触发 1 次【点数汲取-1】事件。");
            BattleCombatEvent drainEvent = pipeline.CombatEvents.Single(
                e => e.EventKind == CombatEventKind.BuffTriggered && HasTag(e, "点数汲取-1"));
            Assert.AreEqual(JiFengUnitId, drainEvent.AttackerId, "【点数汲取-1】施放者应为疾风·落叶。");
            Assert.AreEqual("T261_C_ENEMY", drainEvent.TargetId, "【点数汲取-1】目标应为大招主目标。");
            Assert.AreEqual(1, drainEvent.RawAmount);
            Assert.AreEqual(1, drainEvent.FinalAmount, "汲取成功时自身应获得 1 点大招点数。");

            // 事件结算瞬间：自身 4 -> 0（大招消耗）-> 1（汲取）；目标 2 + 1（受击回点）- 1（汲取）= 2
            Assert.AreEqual(1, attackerPointsAtDrain, "大招消耗后 0 点，【点数汲取-1】应使自身 +1 点。");
            Assert.AreEqual(2, targetPointsAtDrain, "目标 2 点 + 受击 1 点 - 汲取 1 点 = 2 点。");

            // 回合结束：目标 2 + 受击 1 - 汲取 1 + 自身普攻回点 1 = 3；自身 汲取 1 + 被敌方普攻命中回点 1 = 2
            Assert.AreEqual(3, enemy.CurrentUltimatePoints, "目标最终应为 2 + 受击 1 - 汲取 1 + 自身普攻 1 = 3 点（净扣 1 点）。");
            Assert.AreEqual(2, jiFeng.CurrentUltimatePoints, "自身最终应为 汲取 1 + 被命中回点 1 = 2 点。");
        }

        [Test]
        public void JiFengLuoYe_UltimateHit_TargetImmuneToPointDrain_NoDrainNoGainNoEvent()
        {
            CharacterDefinition def = LoadJiFengDefinition();
            CharacterBase jiFeng = CreateJiFeng(def, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit(
                "T261_C2_ENEMY",
                TeamSide.Enemy,
                slot: 1,
                hp: 5000,
                atk: 0,
                def: 0,
                spd: 1,
                maxUltimatePoints: 4);

            var actions = new List<BattleActionRecord>();
            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: true);
            pipeline.ActionExecuted += r => { if (r != null) { actions.Add(r); } };
            pipeline.Initialize(new ICharacterBase[] { jiFeng }, new ICharacterBase[] { enemy });

            enemy.GainUltimatePoints(2);
            enemy.SetPointDrainImmunity(true);
            Assert.IsTrue(enemy.IsImmuneToPointDrain);

            Assert.IsTrue(pipeline.StepRound());

            BattleActionRecord ultAction = actions.FirstOrDefault(a => a.ActorId == JiFengUnitId && a.IsUltimate);
            Assert.IsNotNull(ultAction, "疾风·落叶仍应正常释放大招。");
            Assert.AreEqual("T261_C2_ENEMY", ultAction.TargetId);
            Assert.IsTrue(enemy.IsAlive);

            Assert.IsFalse(
                pipeline.CombatEvents.Any(e => e.EventKind == CombatEventKind.BuffTriggered && HasTag(e, "点数汲取-1")),
                "目标免疫【点数汲取】时不应发出汲取事件。");
            Assert.AreEqual(4, enemy.CurrentUltimatePoints, "目标 2 点 + 受击 1 点 + 自身普攻 1 点，未被汲取应保持 4 点。");
            Assert.AreEqual(1, jiFeng.CurrentUltimatePoints, "大招清空后未汲取到点数，仅被敌方命中回 1 点。");
        }

        // ==================================================================
        // d) 大招风附着反应（扩散）与【连携】
        // ==================================================================

        [Test]
        public void JiFengLuoYe_UltimateHit_TriggersAnemoSwirlOnFireHydroElectroIce_AndTriggersAllyAssist()
        {
            // 火 / 水 / 雷：直接附着在目标身上
            AssertSwirlAndAssistForElement(ElementType.Pyro, useFreezeForCryoBase: false, suffix: "Pyro");
            AssertSwirlAndAssistForElement(ElementType.Hydro, useFreezeForCryoBase: false, suffix: "Hydro");
            AssertSwirlAndAssistForElement(ElementType.Electro, useFreezeForCryoBase: false, suffix: "Electro");

            // 冰：T21.1 起冰不可直接附着，以【冻结】提供冰底（EffectiveAttachedElement == Cryo）
            AssertSwirlAndAssistForElement(ElementType.Cryo, useFreezeForCryoBase: true, suffix: "CryoFrozen");
        }

        private static void AssertSwirlAndAssistForElement(ElementType baseElement, bool useFreezeForCryoBase, string suffix)
        {
            CharacterDefinition def = LoadJiFengDefinition();
            string allyId = "T261_D_ALLY_" + suffix;
            string enemyId = "T261_D_ENEMY_" + suffix;

            CharacterBase jiFeng = CreateJiFeng(def, TeamSide.Player, slot: 1);
            CharacterBase ally = CreateSimpleUnit(allyId, TeamSide.Player, slot: 2, hp: 1000, atk: 0, def: 0, spd: 1, role: RoleType.DPS);
            CharacterBase enemy = CreateSimpleUnit(enemyId, TeamSide.Enemy, slot: 1, hp: 50000, atk: 0, def: 0, spd: 1);

            var actions = new List<BattleActionRecord>();
            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: true);
            pipeline.ActionExecuted += r => { if (r != null) { actions.Add(r); } };
            pipeline.Initialize(new ICharacterBase[] { jiFeng, ally }, new ICharacterBase[] { enemy });

            if (useFreezeForCryoBase)
            {
                enemy.ApplyFreeze();
                Assert.IsTrue(enemy.IsFrozen, suffix + "：目标应处于冻结（视同冰底）。");
            }
            else
            {
                enemy.ApplyElementAttachment(baseElement);
            }

            Assert.AreEqual(
                useFreezeForCryoBase ? ElementType.Cryo : baseElement,
                enemy.EffectiveAttachedElement,
                suffix + "：命中前目标应持有预期底元素。");

            Assert.IsTrue(pipeline.StepRound());

            // 1) 大招本体：攻击元素 Anemo，触发扩散
            BattleActionRecord ultRecord = actions.FirstOrDefault(r => r.ActorId == JiFengUnitId && r.IsUltimate);
            Assert.IsNotNull(ultRecord, suffix + "：疾风·落叶应释放大招。");
            Assert.AreEqual(ElementType.Anemo, ultRecord.AttachedElement, suffix + "：大招攻击元素应为 Anemo。");
            Assert.AreEqual(ElementReactionType.Swirl, ultRecord.ReactionType, suffix + "：风 + 底元素应触发 Swirl 扩散。");
            Assert.IsTrue(HasTag(ultRecord, "扩散"), suffix + "：大招行动记录应携带【扩散】标签。");

            BattleCombatEvent ultEvent = pipeline.CombatEvents.FirstOrDefault(
                e => e.AttackerId == JiFengUnitId && e.IsUltimate && !e.IsReactionSecondary);
            Assert.IsNotNull(ultEvent, suffix + "：应发出大招本体事件。");
            Assert.AreEqual(ElementType.Anemo, ultEvent.AttachedElement);
            Assert.AreEqual(ElementReactionType.Swirl, ultEvent.ReactionType);

            // 扩散消耗底元素/冻结
            Assert.AreEqual(ElementType.None, enemy.AttachedElement, suffix + "：扩散后目标附着应被清空。");
            Assert.IsFalse(enemy.IsFrozen, suffix + "：扩散后目标冻结应被解除。");

            // 2) 大招结算后：【连携】由顺位存活主攻/速攻队友立即执行 1 次追加攻击
            List<BattleActionRecord> assists = actions.Where(r => HasTag(r, "连携")).ToList();
            Assert.AreEqual(1, assists.Count, suffix + "：顺位主攻/速攻队友应执行 1 次【连携】追加攻击。");
            Assert.AreEqual(allyId, assists[0].ActorId, suffix + "：应由 NextAliveAllyDpsOrSpeedster 选中的主攻队友执行。");
            Assert.IsFalse(assists[0].IsUltimate, suffix + "：【连携】追加攻击不应为大招。");
            Assert.AreEqual(enemyId, assists[0].TargetId, suffix + "：【连携】追加攻击目标应为大招主目标。");

            int ultIndex = actions.IndexOf(ultRecord);
            int assistIndex = actions.IndexOf(assists[0]);
            Assert.Greater(assistIndex, ultIndex, suffix + "：【连携】应发生在大招结算之后。");
        }
    }
}
