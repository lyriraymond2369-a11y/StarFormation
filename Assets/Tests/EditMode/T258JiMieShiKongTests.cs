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
    /// T25.8 EditMode 验收测试：【寂灭·时空】（寂灭_时空）数据、词条与全部战斗钩子。
    /// 覆盖 7 组断言：
    /// a) Schema v2 数据加载（UTF-8 无 BOM / 四维 122-36-7-15 / 可空暴格破 / 8 点大招上限 / 普攻与大招 effects 往返无损）与词条审计零错误零告警；
    /// b) 开战常驻【破击提升-40】（0.20 -> 0.60 + 事件）与【元素摆脱-2】完整大回合清除边界；
    /// c) 普攻 2.0x 倍率与【元素附着-雷】隔离（未配置 basicAttack.effects 的旧角色行为不变）；
    /// d) 大招【破击蓄力-20】生命周期：判定期间 +0.20（0.60 -> 0.80），结算后无论是否破击均归零；
    /// e) 【时空断裂】三分支：未破击不触发 / 破击且主目标存活追加 100% 实际伤害 / 破击击杀主目标沿同横排顺延（4 或 7，后方无存活安全跳过）；
    /// f) 【时空流转】站位边界：前排受击时正后方存活持有者施加【点数汲取-1】，不同横排/间隔一列/自身在前排均不触发；
    /// g) 【时空追溯】达到 8/8 立即触发 1 次【连携】（普攻/受击/时空流转汲取回点），已满 8/8 不递归且单小回合连携数受 MaxAssistDepth(8) 限制。
    /// </summary>
    [TestFixture]
    public sealed class T258JiMieShiKongTests
    {
        private const string JiMieUnitId = "寂灭_时空";
        private const string JiMieDisplayName = "寂灭·时空";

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

        private static string JiMieJsonPath =>
            Path.Combine(Application.dataPath, "Resources", "Data", "Characters", JiMieUnitId + ".json");

        private static CharacterProfileDto LoadJiMieDto()
        {
            Assert.IsTrue(File.Exists(JiMieJsonPath), "缺少角色 JSON：" + JiMieJsonPath);
            byte[] bytes = File.ReadAllBytes(JiMieJsonPath);
            string text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
            return CharacterDatabaseJsonLoader.ParseProfileDto(text, JiMieUnitId + ".json");
        }

        private static CharacterDefinition LoadJiMieDefinition()
        {
            return LoadJiMieDto().ToCharacterDefinition();
        }

        private static CharacterBase CreateJiMie(CharacterDefinition def, TeamSide side, int slot)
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
        // a) 数据加载与审计
        // ==================================================================

        [Test]
        public void JiMieShiKong_DataFile_SchemaV2_StatsEffectsRoundTrip_AndAuditClean()
        {
            Assert.IsTrue(File.Exists(JiMieJsonPath), "缺少角色 JSON：" + JiMieJsonPath);

            byte[] bytes = File.ReadAllBytes(JiMieJsonPath);
            Assert.GreaterOrEqual(bytes.Length, 3, "JSON 文件内容过短。");
            Assert.IsFalse(
                bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF,
                "寂灭_时空.json 必须为 UTF-8 无 BOM。");
            string jsonText = new UTF8Encoding(false, true).GetString(bytes);

            CharacterProfileDto dto = CharacterDatabaseJsonLoader.ParseProfileDto(jsonText, JiMieUnitId + ".json");
            Assert.AreEqual(2, dto.SchemaVersion, "Schema 版本应为 2。");
            Assert.AreEqual(JiMieUnitId, dto.UnitId);
            Assert.AreEqual(JiMieDisplayName, dto.DisplayName);
            Assert.AreEqual("时空裁决", dto.Title);
            Assert.AreEqual(TeamSide.Player, dto.TeamSide);
            Assert.IsTrue(dto.IsPlayerRoster);
            Assert.AreEqual(RoleType.DPS, dto.RoleType);
            Assert.AreEqual(RarityTier.ThreeStar, dto.Rarity);
            Assert.AreEqual(ElementType.Electro, dto.Element);

            // 四维 122 / 36 / 7 / 15
            Assert.AreEqual(122, dto.MaxHp);
            Assert.AreEqual(36, dto.Attack);
            Assert.AreEqual(7, dto.Defense);
            Assert.AreEqual(15, dto.Speed);

            // 可空暴击/防暴/格挡/破击（回退 DPS 默认），大招上限 8
            Assert.IsNull(dto.CritRate);
            Assert.IsNull(dto.CritResist);
            Assert.IsNull(dto.BlockRate);
            Assert.IsNull(dto.PierceRate);
            Assert.AreEqual(8, dto.MaxUltimatePoints);

            // 普攻：2.0x + OnBasicAttackHit 附雷
            Assert.AreEqual("时空逆流倒转", dto.BasicAttack.Name);
            Assert.AreEqual(2.0, dto.BasicAttack.Multiplier, 1e-12);
            Assert.AreEqual(1, dto.BasicAttack.Effects.Count, "普攻应配置 1 条结构化效果。");
            Assert.AreEqual("OnBasicAttackHit", dto.BasicAttack.Effects[0].Trigger);
            Assert.AreEqual("PrimaryTarget", dto.BasicAttack.Effects[0].Target);
            Assert.AreEqual("ApplyElementAttachment", dto.BasicAttack.Effects[0].Effect);
            Assert.AreEqual(ElementType.Electro, dto.BasicAttack.Effects[0].Element);
            Assert.IsNull(dto.BasicAttack.Effects[0].Condition);

            // 大招：4.0x + 破击蓄力-20 + 附雷 + IsPierce 时空断裂
            Assert.AreEqual("虚空幻影镜破", dto.Ultimate.Name);
            Assert.AreEqual(4.0, dto.Ultimate.Multiplier, 1e-12);
            Assert.AreEqual(3, dto.Ultimate.Effects.Count, "大招应配置 3 条结构化效果。");
            CharacterEffectEntryDto ultStart = dto.Ultimate.Effects[0];
            Assert.AreEqual("OnUltimateStart", ultStart.Trigger);
            Assert.AreEqual("Self", ultStart.Target);
            Assert.AreEqual("ApplyPierceCharge", ultStart.Effect);
            Assert.AreEqual(20.0, ultStart.Value.Value);
            Assert.IsNull(ultStart.Condition);

            CharacterEffectEntryDto ultHitElement = dto.Ultimate.Effects[1];
            Assert.AreEqual("OnUltimateHit", ultHitElement.Trigger);
            Assert.AreEqual("PrimaryTarget", ultHitElement.Target);
            Assert.AreEqual("ApplyElementAttachment", ultHitElement.Effect);
            Assert.AreEqual(ElementType.Electro, ultHitElement.Element);

            CharacterEffectEntryDto ultHitRupture = dto.Ultimate.Effects[2];
            Assert.AreEqual("OnUltimateHit", ultHitRupture.Trigger);
            Assert.AreEqual("IsPierce", ultHitRupture.Condition);
            Assert.AreEqual("PrimaryTarget", ultHitRupture.Target);
            Assert.AreEqual("GrantKeywords", ultHitRupture.Effect);
            CollectionAssert.AreEqual(new[] { "时空断裂" }, ultHitRupture.Keywords.ToArray());

            // 被动三层与专有词条
            Assert.AreEqual("时空掌控", dto.Passive.Name);
            Assert.AreEqual("【主攻被动】【元素摆脱-2】", dto.Passive.RoleLayer);
            Assert.AreEqual("【破击提升-40】", dto.Passive.PersistentLayer);
            Assert.AreEqual("获得【时空流转】【时空追溯】", dto.Passive.TriggerLayer);
            CollectionAssert.AreEqual(
                new[] { "时空断裂", "时空流转", "时空追溯" },
                dto.CustomKeywords.Select(k => k.Name).ToArray());

            // basicAttack.effects / ultimate.effects 往返无损
            string exported = CharacterDatabaseJsonLoader.ToJson(dto, indented: true);
            CharacterProfileDto reparsed = CharacterDatabaseJsonLoader.ParseProfileDto(
                exported,
                JiMieUnitId + ".roundtrip.json");
            Assert.AreEqual(dto.SchemaVersion, reparsed.SchemaVersion);
            Assert.AreEqual(dto.UnitId, reparsed.UnitId);
            Assert.AreEqual(dto.BasicAttack.Multiplier, reparsed.BasicAttack.Multiplier, 1e-12);
            Assert.AreEqual(dto.Ultimate.Multiplier, reparsed.Ultimate.Multiplier, 1e-12);
            AssertEffectListsEqual(dto.BasicAttack.Effects, reparsed.BasicAttack.Effects, "roundtrip.basicAttack");
            AssertEffectListsEqual(dto.Ultimate.Effects, reparsed.Ultimate.Effects, "roundtrip.ultimate");
            Assert.AreEqual(exported, CharacterDatabaseJsonLoader.ToJson(reparsed, indented: true), "JSON 往返应为确定性的。");

            CharacterDefinition definition = dto.ToCharacterDefinition();
            AssertEffectListsEqual(dto.BasicAttack.Effects, definition.BasicAttackEffects, "definition.basicAttack");
            AssertEffectListsEqual(dto.Ultimate.Effects, definition.UltimateEffects, "definition.ultimate");
            CharacterProfile profile = definition.ToCharacterProfile();
            AssertEffectListsEqual(dto.BasicAttack.Effects, profile.BasicAttackEffects, "profile.basicAttack");
            AssertEffectListsEqual(dto.Ultimate.Effects, profile.UltimateEffects, "profile.ultimate");

            // 词条审计：零错误、零未知、零禁用符号、零裸词告警
            CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditDefinition(definition);
            string summary = report.FormatSummary();
            Assert.IsFalse(report.HasErrors, "词条审计不应有错误：\n" + summary);
            Assert.AreEqual(0, report.UnknownCount, "词条审计不应有未知令牌：\n" + summary);
            Assert.AreEqual(0, report.ForbiddenSymbolWarnings.Count, "不应包含禁用符号：\n" + summary);
            Assert.AreEqual(0, report.BareKeywordWarnings.Count, "不应包含裸关键词告警：\n" + summary);
        }

        // ==================================================================
        // b) 开战常驻【破击提升-40】与【元素摆脱-2】
        // ==================================================================

        [Test]
        public void JiMieShiKong_InitializeForBattle_BoostsPierceRate20To60WithEvent_AndElementClearMaxTurnsIs2()
        {
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 4);
            CharacterBase enemy = CreateSimpleUnit("T258_B_INIT_ENEMY", TeamSide.Enemy, slot: 1, hp: 100000, atk: 0, def: 0, spd: 1);

            Assert.AreEqual(0.20, jiMie.PierceRate, 1e-12, "开战前 DPS 默认破击率应为 0.20。");
            Assert.AreEqual(2, jiMie.ElementClearMaxTurns, "【元素摆脱-2】应使 ElementClearMaxTurns == 2。");

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
            pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy });

            Assert.AreEqual(0.60, jiMie.PierceRate, 1e-12, "开战常驻【破击提升-40】应使破击率 0.20 -> 0.60。");
            Assert.IsTrue(pipeline.PassiveRuntime.IsSpacetimeFlowActive(jiMie), "【时空流转】应已激活。");
            Assert.IsTrue(pipeline.PassiveRuntime.IsSpacetimeTraceActive(jiMie), "【时空追溯】应已激活。");

            BattleCombatEvent pierceEvent = pipeline.CombatEvents.FirstOrDefault(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && string.Equals(e.TargetId, JiMieUnitId, StringComparison.Ordinal)
                && HasTag(e, "破击提升-40"));
            Assert.IsNotNull(pierceEvent, "开战初始化应发出【破击提升-40】BuffTriggered 事件。");
            Assert.AreEqual(0, pierceEvent.RoundIndex);
            Assert.AreEqual(0, pierceEvent.TurnIndex);
            Assert.AreEqual(JiMieUnitId, pierceEvent.AttackerId);
            Assert.AreEqual(40, pierceEvent.RawAmount);
            Assert.AreEqual(40, pierceEvent.FinalAmount);
            Assert.AreEqual(122, pierceEvent.MaxHp);
            Assert.AreEqual(122, pierceEvent.RemainingHp);

            // 【元素摆脱-2】：第 1 个完整大回合结束不清除，第 2 个完整大回合结束清除
            jiMie.ApplyElementAttachment(ElementType.Electro);
            Assert.AreEqual(ElementType.Electro, jiMie.AttachedElement);
            Assert.AreEqual(2, jiMie.ElementClearRemainingTurns, "附着后应刷新为 2 个完整大回合倒计时。");

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(ElementType.Electro, jiMie.AttachedElement, "第 1 个完整大回合结束时不应清除附着。");
            Assert.AreEqual(1, jiMie.ElementClearRemainingTurns);
            Assert.IsTrue(jiMie.IsAlive && enemy.IsAlive);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(ElementType.None, jiMie.AttachedElement, "第 2 个完整大回合结束时【元素摆脱-2】应清除附着。");
            Assert.AreEqual(0, jiMie.ElementClearRemainingTurns);
        }

        // ==================================================================
        // c) 普攻附雷与 2.0x 倍率隔离
        // ==================================================================

        [Test]
        public void JiMieShiKong_BasicAttack_Deals2xAndAttachesElectro_LegacyBasicAttackUnaffected()
        {
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit("T258_C_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
            var actions = new List<BattleActionRecord>();
            ElementType enemyAttachedAtActionTime = ElementType.None;
            pipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    actions.Add(r);
                    enemyAttachedAtActionTime = enemy.AttachedElement;
                }
            };
            pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy });

            CharacterPassiveRuntime runtime = pipeline.PassiveRuntime;
            Assert.IsTrue(runtime.TryResolveStructuredBasicAttackMultiplier(jiMie, out double configuredMultiplier));
            Assert.AreEqual(2.0, configuredMultiplier, 1e-12);
            Assert.IsTrue(runtime.TryResolveStructuredBasicAttackElement(jiMie, out ElementType configuredElement));
            Assert.AreEqual(ElementType.Electro, configuredElement);

            Assert.AreEqual(0.60, jiMie.PierceRate, 1e-12);
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, actions.Count, "寂灭·时空本回合应仅出手 1 次。");
            BattleActionRecord action = actions[0];
            Assert.IsFalse(action.IsUltimate, "0 点大招点数时应使用普攻。");
            Assert.IsFalse(action.IsPierced, "随机值 9500 不应破击。");

            // 普攻 200% 攻击力：36 * 2.0 = 72
            Assert.AreEqual(72, action.RawDamage, "寂灭·时空普攻应按 2.0x 结算（36*2=72）。");
            Assert.AreEqual(72, action.ActualDamage);
            Assert.AreEqual(4928, enemy.CurrentHp);
            Assert.AreEqual(ElementType.Electro, action.AttachedElement, "普攻应携带结构化 Electro 元素。");
            Assert.IsTrue(HasTag(action, "元素附着-雷"), "普攻应附着雷元素标签。");
            Assert.AreEqual(ElementType.Electro, enemyAttachedAtActionTime, "命中瞬间目标应附着 Electro（完整大回合结束后按【元素摆脱-1】清除）。");

            // 旧角色（未配置 basicAttack.effects 且未覆写倍率）：保持默认 1.0x，不读取结构化元素
            var legacyProfile = new CharacterProfile(
                displayName: "T258 旧版角色",
                title: "旧版测试",
                basicAttackName: "旧普攻",
                basicAttackDescription: "攻击目标。",
                ultimateName: "旧大招",
                ultimateDescription: "旧大招（大招·待实装）。",
                passiveRoleLayer: "拥有【主攻被动】;",
                passivePersistentLayer: string.Empty,
                passiveTriggerLayer: string.Empty);
            CharacterBase legacy = CreateSimpleUnit(
                "T258_C_LEGACY",
                TeamSide.Player,
                slot: 1,
                hp: 1000,
                atk: 36,
                def: 7,
                spd: 10,
                role: RoleType.DPS,
                profile: legacyProfile);
            CharacterBase legacyEnemy = CreateSimpleUnit("T258_C_LEGACY_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);

            BattlePipeline legacyPipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
            var legacyActions = new List<BattleActionRecord>();
            legacyPipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, "T258_C_LEGACY", StringComparison.Ordinal))
                {
                    legacyActions.Add(r);
                }
            };
            legacyPipeline.Initialize(new ICharacterBase[] { legacy }, new ICharacterBase[] { legacyEnemy });

            // T25.9 起普攻倍率解析不再要求 basicAttack.effects 非空：旧角色未覆写倍率时解析为默认 1.0x
            Assert.IsTrue(
                legacyPipeline.PassiveRuntime.TryResolveStructuredBasicAttackMultiplier(legacy, out double legacyMultiplier),
                "T25.9 起未配置 basicAttack.effects 的角色仍应解析普攻倍率（默认 1.0x）。");
            Assert.AreEqual(1.0, legacyMultiplier, 1e-12, "旧角色未覆写倍率时应保持 1.0x。");
            Assert.IsFalse(legacyPipeline.PassiveRuntime.TryResolveStructuredBasicAttackElement(legacy, out _),
                "未配置 basicAttack.effects 的旧角色不应读取结构化普攻元素。");

            Assert.IsTrue(legacyPipeline.StepRound());
            Assert.AreEqual(1, legacyActions.Count);
            BattleActionRecord legacyAction = legacyActions[0];
            Assert.IsFalse(legacyAction.IsUltimate);
            Assert.AreEqual(36, legacyAction.RawDamage, "旧角色普攻应保持默认 1.0x（36）。");
            Assert.AreEqual(36, legacyAction.ActualDamage);
            Assert.AreEqual(ElementType.None, legacyAction.AttachedElement);
            Assert.AreEqual(ElementType.None, legacyEnemy.AttachedElement);
            Assert.IsFalse(HasTag(legacyAction, "元素附着-雷"));
        }

        // ==================================================================
        // d) 大招【破击蓄力-20】生命周期
        // ==================================================================

        [Test]
        public void JiMieShiKong_Ultimate_PierceCharge20_RaisesPierceDuringRoll_ThenClearsAfterResolution()
        {
            // 对照：同 7000 随机值下普攻（0.60）不破击
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase controlJiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
            CharacterBase controlEnemy = CreateSimpleUnit("T258_D_CONTROL_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);
            BattlePipeline controlPipeline = CreatePipeline(new ScriptedRandomSource(7000), enableAutoUltimate: false);
            var controlActions = new List<BattleActionRecord>();
            controlPipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    controlActions.Add(r);
                }
            };
            controlPipeline.Initialize(new ICharacterBase[] { controlJiMie }, new ICharacterBase[] { controlEnemy });
            Assert.IsTrue(controlPipeline.StepRound());
            Assert.AreEqual(1, controlActions.Count);
            Assert.IsFalse(controlActions[0].IsUltimate);
            Assert.IsFalse(controlActions[0].IsPierced, "7000 随机值在 0.60 破击率下不应破击（用于对照）。");
            Assert.AreEqual(0.60, controlJiMie.PierceRate, 1e-12);

            // 破击分支：7000 随机值在 0.60 + 0.20 = 0.80 下必破击
            CharacterBase piercedJiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
            CharacterBase piercedEnemy = CreateSimpleUnit("T258_D_PIERCE_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);
            BattlePipeline piercedPipeline = CreatePipeline(new ScriptedRandomSource(7000), enableAutoUltimate: true);
            var piercedActions = new List<BattleActionRecord>();
            piercedPipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    piercedActions.Add(r);
                }
            };
            double observedBonusDuringUltimateStart = -1.0;
            piercedPipeline.CombatEventRecorded += e =>
            {
                if (HasTag(e, "破击蓄力-20"))
                {
                    observedBonusDuringUltimateStart = piercedJiMie.PierceChargeBonusRate;
                }
            };
            piercedPipeline.Initialize(new ICharacterBase[] { piercedJiMie }, new ICharacterBase[] { piercedEnemy });
            Assert.AreEqual(0.60, piercedJiMie.PierceRate, 1e-12);
            Assert.AreEqual(0.0, piercedJiMie.PierceChargeBonusRate, 1e-12);
            piercedJiMie.GainUltimatePoints(8);
            Assert.IsTrue(piercedJiMie.IsUltimateReady);

            Assert.IsTrue(piercedPipeline.StepRound());
            Assert.AreEqual(1, piercedActions.Count, "本回合仅应结算大招主命中 1 次（时空断裂为后续伤害事件，不新增 ActionRecord）。");
            BattleActionRecord ultAction = piercedActions[0];
            Assert.IsTrue(ultAction.IsUltimate, "8/8 点数应释放大招。");
            Assert.IsTrue(ultAction.IsPierced, "大招判定期间破击率应为 0.60+0.20=0.80，7000 随机值（0.70）应破击。");
            Assert.AreEqual(0.20, observedBonusDuringUltimateStart, 1e-12, "【破击蓄力-20】应在判定前临时注入 +0.20 破击率。");
            Assert.AreEqual(0.60 + observedBonusDuringUltimateStart, 0.80, 1e-12, "判定期间有效破击率应由 0.60 提升至 0.80。");
            Assert.IsTrue(HasTag(ultAction, "破击蓄力"), "破击且消耗了破击蓄力应携带【破击蓄力】标签。");
            Assert.AreEqual(0.0, piercedJiMie.PierceChargeBonusRate, 1e-12, "大招结算后应解除【破击蓄力】，PierceChargeBonusRate 归零。");
            Assert.AreEqual(0.60, piercedJiMie.PierceRate, 1e-12, "临时破击蓄力不应修改常驻破击率。");

            BattleCombatEvent chargeEvent = piercedPipeline.CombatEvents.FirstOrDefault(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && string.Equals(e.AttackerId, JiMieUnitId, StringComparison.Ordinal)
                && string.Equals(e.TargetId, JiMieUnitId, StringComparison.Ordinal)
                && HasTag(e, "破击蓄力-20"));
            Assert.IsNotNull(chargeEvent, "大招开始应发出【破击蓄力-20】BuffTriggered 事件。");

            // 未破击分支：9500 随机值（0.95 >= 0.80）不破击，但【破击蓄力】同样必须清除
            CharacterBase missJiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
            CharacterBase missEnemy = CreateSimpleUnit("T258_D_MISS_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);
            BattlePipeline missPipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: true);
            var missActions = new List<BattleActionRecord>();
            missPipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    missActions.Add(r);
                }
            };
            double observedMissBonus = -1.0;
            missPipeline.CombatEventRecorded += e =>
            {
                if (HasTag(e, "破击蓄力-20"))
                {
                    observedMissBonus = missJiMie.PierceChargeBonusRate;
                }
            };
            missPipeline.Initialize(new ICharacterBase[] { missJiMie }, new ICharacterBase[] { missEnemy });
            missJiMie.GainUltimatePoints(8);

            Assert.IsTrue(missPipeline.StepRound());
            Assert.AreEqual(1, missActions.Count);
            Assert.IsTrue(missActions[0].IsUltimate);
            Assert.IsFalse(missActions[0].IsPierced, "9500 随机值在 0.80 破击率下不应破击。");
            Assert.AreEqual(0.20, observedMissBonus, 1e-12);
            Assert.IsFalse(HasTag(missActions[0], "破击蓄力"));
            Assert.AreEqual(0.0, missJiMie.PierceChargeBonusRate, 1e-12, "未破击时大招结算后也必须清除【破击蓄力】。");
            Assert.IsFalse(missPipeline.CombatEvents.Any(e => HasTag(e, "时空断裂")), "未破击不应触发【时空断裂】。");
        }

        // ==================================================================
        // e) 【时空断裂】三分支
        // ==================================================================

        [Test]
        public void JiMieShiKong_SpacetimeRupture_NotPierced_DoesNotTrigger()
        {
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit("T258_E1_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: true);
            var actions = new List<BattleActionRecord>();
            pipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    actions.Add(r);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy });
            jiMie.GainUltimatePoints(8);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, actions.Count);
            Assert.IsTrue(actions[0].IsUltimate);
            Assert.IsFalse(actions[0].IsPierced);
            Assert.AreEqual(5000 - actions[0].ActualDamage, enemy.CurrentHp, "未破击时只应承受大招本体伤害。");
            Assert.IsFalse(pipeline.CombatEvents.Any(e => HasTag(e, "时空断裂")), "大招未破击时不应触发【时空断裂】。");
        }

        [Test]
        public void JiMieShiKong_SpacetimeRupture_PiercedAliveTarget_DealsExtra100PercentActualDamage()
        {
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit("T258_E2_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(1000), enableAutoUltimate: true);
            var actions = new List<BattleActionRecord>();
            pipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    actions.Add(r);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy });
            jiMie.GainUltimatePoints(8);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, actions.Count);
            BattleActionRecord ultAction = actions[0];
            Assert.IsTrue(ultAction.IsUltimate);
            Assert.IsTrue(ultAction.IsPierced);
            Assert.Greater(ultAction.ActualDamage, 0);

            BattleCombatEvent ruptureEvent = pipeline.CombatEvents.FirstOrDefault(e =>
                e.EventKind == CombatEventKind.Attack
                && string.Equals(e.AttackerId, JiMieUnitId, StringComparison.Ordinal)
                && HasTag(e, "时空断裂"));
            Assert.IsNotNull(ruptureEvent, "破击且主目标存活时应追加【时空断裂】后续伤害事件。");
            Assert.AreEqual("T258_E2_ENEMY", ruptureEvent.TargetId);
            Assert.AreEqual(ultAction.ActualDamage, ruptureEvent.RawAmount, "后续伤害应为本次实际伤害的 100%。");
            Assert.AreEqual(ultAction.ActualDamage, ruptureEvent.FinalAmount, "后续伤害应为本次实际伤害的 100%。");
            Assert.AreEqual(5000 - (ultAction.ActualDamage * 2), enemy.CurrentHp);
            Assert.AreEqual(enemy.CurrentHp, ruptureEvent.RemainingHp);

            int mainEventIndex = -1;
            int ruptureEventIndex = -1;
            for (int i = 0; i < pipeline.CombatEvents.Count; i++)
            {
                BattleCombatEvent e = pipeline.CombatEvents[i];
                if (e.EventKind == CombatEventKind.Attack && string.Equals(e.AttackerId, JiMieUnitId, StringComparison.Ordinal))
                {
                    if (HasTag(e, "时空断裂"))
                    {
                        ruptureEventIndex = i;
                    }
                    else if (e.IsUltimate)
                    {
                        mainEventIndex = i;
                    }
                }
            }

            Assert.GreaterOrEqual(mainEventIndex, 0);
            Assert.Greater(ruptureEventIndex, mainEventIndex, "【时空断裂】应发生在大招本体伤害结算之后。");
        }

        [Test]
        public void JiMieShiKong_SpacetimeRupture_PiercedKillsPrimaryTarget_PushesToFirstAliveBehindOrSkipsSafely()
        {
            CharacterDefinition def = LoadJiMieDefinition();

            // 分支 1：击杀槽位 1，后方槽位 4 存活 -> 顺延命中槽位 4
            {
                CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
                CharacterBase primary = CreateSimpleUnit("T258_E3_FRONT", TeamSide.Enemy, slot: 1, hp: 100, atk: 0, def: 0, spd: 1);
                CharacterBase behind4 = CreateSimpleUnit("T258_E3_MID", TeamSide.Enemy, slot: 4, hp: 500, atk: 0, def: 0, spd: 1);
                BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(1000), enableAutoUltimate: true);
                pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { primary, behind4 });
                jiMie.GainUltimatePoints(8);

                Assert.DoesNotThrow(() => pipeline.StepRound());
                Assert.IsFalse(primary.IsAlive, "主目标（槽位 1）应被大招击杀。");
                Assert.IsTrue(behind4.IsAlive);
                BattleCombatEvent rupture = pipeline.CombatEvents.FirstOrDefault(e =>
                    e.EventKind == CombatEventKind.Attack && HasTag(e, "时空断裂"));
                Assert.IsNotNull(rupture, "击杀主目标后应顺延命中同横排槽位 4 存活目标。");
                Assert.AreEqual("T258_E3_MID", rupture.TargetId);
                Assert.AreEqual(100, rupture.RawAmount, "后续伤害应为本次对主目标造成的实际伤害（100）。");
                Assert.AreEqual(100, rupture.FinalAmount);
                Assert.AreEqual(400, behind4.CurrentHp);
            }

            // 分支 2：击杀槽位 1，槽位 4 已阵亡、槽位 7 存活 -> 继续顺延命中槽位 7
            {
                CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
                CharacterBase primary = CreateSimpleUnit("T258_E3B_FRONT", TeamSide.Enemy, slot: 1, hp: 100, atk: 0, def: 0, spd: 1);
                CharacterBase dead4 = CreateSimpleUnit("T258_E3B_MID_DEAD", TeamSide.Enemy, slot: 4, hp: 10, atk: 0, def: 0, spd: 1);
                dead4.TakeDamage(10);
                CharacterBase behind7 = CreateSimpleUnit("T258_E3B_BACK", TeamSide.Enemy, slot: 7, hp: 500, atk: 0, def: 0, spd: 1);
                BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(1000), enableAutoUltimate: true);
                pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { primary, dead4, behind7 });
                jiMie.GainUltimatePoints(8);

                Assert.DoesNotThrow(() => pipeline.StepRound());
                Assert.IsFalse(primary.IsAlive, "主目标（槽位 1）应被大招击杀。");
                Assert.IsFalse(dead4.IsAlive);
                BattleCombatEvent rupture = pipeline.CombatEvents.FirstOrDefault(e =>
                    e.EventKind == CombatEventKind.Attack && HasTag(e, "时空断裂"));
                Assert.IsNotNull(rupture, "槽位 4 已阵亡时应继续顺延到同横排槽位 7 的存活目标。");
                Assert.AreEqual("T258_E3B_BACK", rupture.TargetId);
                Assert.AreEqual(100, rupture.RawAmount);
                Assert.AreEqual(400, behind7.CurrentHp);
            }

            // 分支 3：击杀槽位 1 且同横排后方无存活目标 -> 安全跳过不抛异常
            {
                CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
                CharacterBase primary = CreateSimpleUnit("T258_E3C_FRONT", TeamSide.Enemy, slot: 1, hp: 100, atk: 0, def: 0, spd: 1);
                CharacterBase otherRow = CreateSimpleUnit("T258_E3C_OTHER_ROW", TeamSide.Enemy, slot: 2, hp: 500, atk: 0, def: 0, spd: 1);
                BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(1000), enableAutoUltimate: true);
                pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { primary, otherRow });
                jiMie.GainUltimatePoints(8);

                Assert.DoesNotThrow(() => pipeline.StepRound(), "后方无存活目标时【时空断裂】应安全跳过。");
                Assert.IsFalse(primary.IsAlive);
                Assert.AreEqual(500, otherRow.CurrentHp, "不同横排后方目标不应被顺延命中。");
                Assert.IsFalse(pipeline.CombatEvents.Any(e => HasTag(e, "时空断裂")), "无合法顺延目标时不应产生【时空断裂】事件。");
            }
        }

        // ==================================================================
        // f) 【时空流转】站位边界
        // ==================================================================

        [Test]
        public void JiMieShiKong_SpacetimeFlow_FrontAllyHit_BehindHolderDrainsOnePoint()
        {
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase frontAlly = CreateSimpleUnit("T258_F_FRONT", TeamSide.Player, slot: 1, hp: 500, atk: 0, def: 0, spd: 1);
            CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 4);
            CharacterBase enemy = CreateSimpleUnit("T258_F_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 20, def: 0, spd: 100);

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
            int holderPointsAtDrain = -1;
            int frontPointsAtDrain = -1;
            pipeline.CombatEventRecorded += e =>
            {
                if (HasTag(e, "时空流转") && HasTag(e, "点数汲取-1"))
                {
                    holderPointsAtDrain = jiMie.CurrentUltimatePoints;
                    frontPointsAtDrain = frontAlly.CurrentUltimatePoints;
                }
            };
            pipeline.Initialize(new ICharacterBase[] { frontAlly, jiMie }, new ICharacterBase[] { enemy });
            frontAlly.GainUltimatePoints(2);
            Assert.AreEqual(0, jiMie.CurrentUltimatePoints);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(480, frontAlly.CurrentHp, "前排友军应受到 20 点伤害。");
            List<BattleCombatEvent> flowEvents = pipeline.CombatEvents
                .Where(e => HasTag(e, "时空流转"))
                .ToList();
            Assert.AreEqual(1, flowEvents.Count, "前排友军受击时应触发 1 次【时空流转】。");
            BattleCombatEvent flowEvent = flowEvents[0];
            Assert.AreEqual(CombatEventKind.BuffTriggered, flowEvent.EventKind);
            Assert.AreEqual(JiMieUnitId, flowEvent.AttackerId, "【时空流转】施加者应为正后方槽位 4 的寂灭·时空。");
            Assert.AreEqual("T258_F_FRONT", flowEvent.TargetId, "【点数汲取-1】目标应为受击的前排友军。");
            Assert.AreEqual(1, flowEvent.RawAmount);
            Assert.AreEqual(1, flowEvent.FinalAmount, "前排友军持有 2 点时应被成功汲取 1 点。");
            Assert.IsTrue(HasTag(flowEvent, "点数汲取-1"));
            Assert.AreEqual(1, holderPointsAtDrain, "汲取结算瞬间寂灭·时空应获得 1 点（0 -> 1）。");
            Assert.AreEqual(2, frontPointsAtDrain, "汲取结算瞬间前排友军应为 2 + 受击1 - 汲取1 = 2 点。");
        }

        [Test]
        public void JiMieShiKong_SpacetimeFlow_DoesNotTrigger_OnInvalidPositions()
        {
            CharacterDefinition def = LoadJiMieDefinition();

            // 1) 不同横排：前排槽位 1 受击，持有者位于槽位 5（行 1 列 1）
            {
                CharacterBase frontAlly = CreateSimpleUnit("T258_F2A_FRONT", TeamSide.Player, slot: 1, hp: 500, atk: 0, def: 0, spd: 1);
                CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 5);
                CharacterBase enemy = CreateSimpleUnit("T258_F2A_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 20, def: 0, spd: 100);
                BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
                pipeline.Initialize(new ICharacterBase[] { frontAlly, jiMie }, new ICharacterBase[] { enemy });
                frontAlly.GainUltimatePoints(2);

                Assert.IsTrue(pipeline.StepRound());
                Assert.IsFalse(pipeline.CombatEvents.Any(e => HasTag(e, "时空流转")), "不同横排不应触发【时空流转】。");
                Assert.AreEqual(1, jiMie.CurrentUltimatePoints, "不同横排时寂灭·时空只应获得自身普攻的 1 点。");
            }

            // 2) 间隔一列：前排槽位 1 受击，持有者位于槽位 7（行 0 列 2），槽位 4 空
            {
                CharacterBase frontAlly = CreateSimpleUnit("T258_F2B_FRONT", TeamSide.Player, slot: 1, hp: 500, atk: 0, def: 0, spd: 1);
                CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 7);
                CharacterBase enemy = CreateSimpleUnit("T258_F2B_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 20, def: 0, spd: 100);
                BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
                pipeline.Initialize(new ICharacterBase[] { frontAlly, jiMie }, new ICharacterBase[] { enemy });
                frontAlly.GainUltimatePoints(2);

                Assert.IsTrue(pipeline.StepRound());
                Assert.IsFalse(pipeline.CombatEvents.Any(e => HasTag(e, "时空流转")), "间隔一列（槽位 4 为空）不应触发【时空流转】。");
                Assert.AreEqual(1, jiMie.CurrentUltimatePoints, "间隔一列时寂灭·时空只应获得自身普攻的 1 点。");
            }

            // 3) 自身在前排：持有者寂灭·时空位于槽位 1 且自身受击，槽位 4 为普通友军
            {
                CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
                CharacterBase midAlly = CreateSimpleUnit("T258_F2C_MID", TeamSide.Player, slot: 4, hp: 500, atk: 0, def: 0, spd: 1);
                CharacterBase enemy = CreateSimpleUnit("T258_F2C_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 10, def: 0, spd: 100);
                BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
                pipeline.Initialize(new ICharacterBase[] { jiMie, midAlly }, new ICharacterBase[] { enemy });
                jiMie.GainUltimatePoints(2);

                Assert.IsTrue(pipeline.StepRound());
                Assert.IsFalse(pipeline.CombatEvents.Any(e => HasTag(e, "时空流转")), "持有者自身在前排受击时不应触发【时空流转】。");
                Assert.AreEqual(4, jiMie.CurrentUltimatePoints, "自身在前排时寂灭·时空应保留点数（2 + 受击1 + 自身普攻1 = 4）。");
            }
        }

        // ==================================================================
        // g) 【时空追溯】与防死循环
        // ==================================================================

        [Test]
        public void JiMieShiKong_SpacetimeTrace_ReachingFull8PointsFromBasicAttack_TriggersSingleAssist()
        {
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit("T258_G1_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 0, def: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
            var actions = new List<BattleActionRecord>();
            pipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    actions.Add(r);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy });
            jiMie.GainUltimatePoints(7);
            Assert.AreEqual(7, jiMie.CurrentUltimatePoints);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(8, jiMie.CurrentUltimatePoints, "普攻获得 1 点后应达到 8/8。");

            BattleCombatEvent traceEvent = pipeline.CombatEvents.FirstOrDefault(e =>
                e.EventKind == CombatEventKind.BuffTriggered
                && HasTag(e, "时空追溯")
                && HasTag(e, "连携"));
            Assert.IsNotNull(traceEvent, "达到 8/8 时应发出【时空追溯】【连携】事件。");
            Assert.AreEqual(JiMieUnitId, traceEvent.AttackerId);

            List<BattleActionRecord> assists = actions.Where(r => HasTag(r, "连携")).ToList();
            Assert.AreEqual(1, assists.Count, "达到 8/8 应仅立即触发 1 次【连携】。");
            Assert.IsFalse(assists[0].IsUltimate, "【连携】应为普攻（不释放大招）。");
            Assert.LessOrEqual(assists.Count, BattlePipeline.MaxAssistDepth, "单小回合连携数不得超过 MaxAssistDepth(8)。");
            Assert.AreEqual(5000 - 72 - 72, enemy.CurrentHp, "普攻 + 连携普攻各造成 72 点伤害。");
        }

        [Test]
        public void JiMieShiKong_SpacetimeTrace_ReachingFull8PointsFromBeingHit_TriggersAssist()
        {
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit("T258_G2_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 10, def: 0, spd: 100);

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
            int pointsAtTraceEvent = -1;
            pipeline.CombatEventRecorded += e =>
            {
                if (HasTag(e, "时空追溯"))
                {
                    pointsAtTraceEvent = jiMie.CurrentUltimatePoints;
                }
            };
            var actions = new List<BattleActionRecord>();
            pipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    actions.Add(r);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy });
            jiMie.GainUltimatePoints(7);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(8, pointsAtTraceEvent, "受击回点达到 8/8 时应立即触发【时空追溯】。");
            Assert.AreEqual(8, jiMie.CurrentUltimatePoints, "连携普攻后点数仍应保持 8/8。");

            BattleCombatEvent traceEvent = pipeline.CombatEvents.FirstOrDefault(e => HasTag(e, "时空追溯") && HasTag(e, "连携"));
            Assert.IsNotNull(traceEvent, "受击达到 8/8 应发出【时空追溯】【连携】事件。");

            List<BattleActionRecord> assists = actions.Where(r => HasTag(r, "连携")).ToList();
            Assert.AreEqual(1, assists.Count, "受击达到 8/8 应仅立即触发 1 次【连携】。");
            Assert.IsTrue(assists[0].IsUltimate == false);
            Assert.GreaterOrEqual(actions.Count, 2, "受击连携先于自身本回合出手。");
            Assert.IsTrue(HasTag(actions[0], "连携"), "寂灭·时空首个动作应为受击触发的【连携】。");
            Assert.IsFalse(HasTag(actions[1], "连携"), "自身本回合普攻不应再次触发【连携】。");
        }

        [Test]
        public void JiMieShiKong_SpacetimeTrace_ReachingFull8PointsFromFlowDrain_TriggersAssist()
        {
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase frontAlly = CreateSimpleUnit("T258_G3_FRONT", TeamSide.Player, slot: 1, hp: 500, atk: 0, def: 0, spd: 1);
            CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 4);
            CharacterBase enemy = CreateSimpleUnit("T258_G3_ENEMY", TeamSide.Enemy, slot: 1, hp: 5000, atk: 10, def: 0, spd: 100);

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
            int pointsAtTraceEvent = -1;
            pipeline.CombatEventRecorded += e =>
            {
                if (HasTag(e, "时空追溯"))
                {
                    pointsAtTraceEvent = jiMie.CurrentUltimatePoints;
                }
            };
            var actions = new List<BattleActionRecord>();
            pipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    actions.Add(r);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { frontAlly, jiMie }, new ICharacterBase[] { enemy });
            frontAlly.GainUltimatePoints(3);
            jiMie.GainUltimatePoints(7);

            Assert.IsTrue(pipeline.StepRound());
            Assert.IsTrue(pipeline.CombatEvents.Any(e => HasTag(e, "时空流转") && HasTag(e, "点数汲取-1")),
                "前排受击应触发【时空流转】汲取。");
            Assert.AreEqual(8, pointsAtTraceEvent, "【时空流转】汲取回点达到 8/8 时应立即触发【时空追溯】。");
            BattleCombatEvent traceEvent = pipeline.CombatEvents.FirstOrDefault(e => HasTag(e, "时空追溯") && HasTag(e, "连携"));
            Assert.IsNotNull(traceEvent, "【时空流转】汲取达到 8/8 应发出【时空追溯】【连携】事件。");

            List<BattleActionRecord> assists = actions.Where(r => HasTag(r, "连携")).ToList();
            Assert.AreEqual(1, assists.Count, "【时空流转】达到 8/8 应仅立即触发 1 次【连携】。");
            Assert.IsTrue(assists[0].IsUltimate == false);
            Assert.IsTrue(HasTag(actions[0], "连携"), "寂灭·时空首个动作应为敌方回合内【时空流转】触发的【连携】。");
            Assert.AreEqual(8, jiMie.CurrentUltimatePoints);
        }

        [Test]
        public void JiMieShiKong_SpacetimeTrace_AlreadyFull8_DoesNotRecurseAndAssistCountCappedAtMaxAssistDepth()
        {
            CharacterDefinition def = LoadJiMieDefinition();
            CharacterBase jiMie = CreateJiMie(def, TeamSide.Player, slot: 1);
            CharacterBase enemy = CreateSimpleUnit("T258_G4_ENEMY", TeamSide.Enemy, slot: 1, hp: 100000, atk: 0, def: 0, spd: 1);

            BattlePipeline pipeline = CreatePipeline(new ScriptedRandomSource(9500), enableAutoUltimate: false);
            var actions = new List<BattleActionRecord>();
            pipeline.ActionExecuted += r =>
            {
                if (r != null && string.Equals(r.ActorId, JiMieUnitId, StringComparison.Ordinal))
                {
                    actions.Add(r);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { jiMie }, new ICharacterBase[] { enemy });
            jiMie.GainUltimatePoints(8);
            Assert.IsTrue(jiMie.IsUltimateReady);
            Assert.AreEqual(8, jiMie.CurrentUltimatePoints);

            Assert.IsTrue(pipeline.TriggerAssistAttack(jiMie), "首次【连携】普攻应成功执行。");
            Assert.AreEqual(1, actions.Count(r => HasTag(r, "连携")));
            Assert.AreEqual(8, jiMie.CurrentUltimatePoints, "8/8 时连携普攻不应消耗或增加大招点数。");
            Assert.AreEqual(0, pipeline.CombatEvents.Count(e => HasTag(e, "时空追溯")),
                "已满 8/8 时连携普攻不应再次触发【时空追溯】递归。");
            Assert.AreEqual(100000 - 72, enemy.CurrentHp, "应仅执行 1 次连携普攻（72 伤害）。");

            // 持续触发连携：T82 单角色每完整大回合连携数受 MaxAssistsPerUnitPerRound = 4 上限保护
            int additionalTriggered = 0;
            for (int i = 0; i < 20; i++)
            {
                if (pipeline.TriggerAssistAttack(jiMie))
                {
                    additionalTriggered++;
                }
            }

            int totalAssists = actions.Count(r => HasTag(r, "连携"));
            Assert.AreEqual(BattlePipeline.MaxAssistsPerUnitPerRound, totalAssists, "单角色每大回合连携数应被 MaxAssistsPerUnitPerRound(4) 精确截断。");
            Assert.AreEqual(BattlePipeline.MaxAssistsPerUnitPerRound - 1, additionalTriggered);
            Assert.LessOrEqual(totalAssists, BattlePipeline.MaxAssistsPerUnitPerRound, "单角色每大回合连携数不得超过 MaxAssistsPerUnitPerRound(4)。");
            Assert.AreEqual(BattlePipeline.MaxAssistsPerUnitPerRound, pipeline.GetUnitAssistCountInCurrentRound(JiMieUnitId));
            Assert.AreEqual(0, pipeline.CombatEvents.Count(e => HasTag(e, "时空追溯")),
                "8/8 状态下任何连携普攻均不应递归触发【时空追溯】。");
            Assert.AreEqual(8, jiMie.CurrentUltimatePoints);
            Assert.AreEqual(100000 - (72 * BattlePipeline.MaxAssistsPerUnitPerRound), enemy.CurrentHp);
        }
    }
}
