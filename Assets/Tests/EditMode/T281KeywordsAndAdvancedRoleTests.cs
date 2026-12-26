using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T28.1 Core 词条重构与高级职业落位 EditMode 验收测试：
    /// 1) 【元素附着】随 EffectiveElement 变化（原生水附着水；施加【元素转化-火】后附着火；完整大回合结束后恢复为水）；
    /// 2) CharacterKeywordAuditor 拦截旧【元素附着-水】并放行【元素附着】及 T28.1 新词条；
    /// 3) 【死亡复生-30】单层与双层叠加触发（致死不判负、按百分比回血且至少 1 HP、消耗层数正确、耗尽后正常死亡）；
    /// 4) 【战役激增-25】提升本次出手攻击力倍率并在出手后自动移除；
    /// 5) AdvancedRoleFlags 可与四大 RoleType 叠加位运算，缺省 JSON 反序列化为 None，且【星启】/【星视】已注册为概念词条。
    /// </summary>
    [TestFixture]
    public sealed class T281KeywordsAndAdvancedRoleTests
    {
        // ==================================================================
        // 1. 【元素附着】随 EffectiveElement 与 【元素转化-X】变化
        // ==================================================================

        [Test]
        public void ElementAttach_FollowsEffectiveElement_ConvertsToPyroAndRevertsAfterFullRound()
        {
            CharacterProfile hydroProfile = CreateProfile(
                basicAttackDescription: "造成伤害并附加【元素附着】。",
                ultimateDescription: "终结技并附加【元素附着】。",
                element: ElementType.Hydro);

            CharacterBase attacker = CreateUnit(
                "T281_HYDRO_ATK",
                RoleType.DPS,
                TeamSide.Player,
                slotIndex: 1,
                maxHp: 500,
                atk: 20,
                def: 0,
                spd: 20,
                profile: hydroProfile);
            CharacterBase target = CreateUnit(
                "T281_TGT",
                RoleType.Tank,
                TeamSide.Enemy,
                slotIndex: 1,
                maxHp: 500,
                atk: 5,
                def: 0,
                spd: 1);

            Assert.AreEqual(ElementType.Hydro, attacker.Element);
            Assert.AreEqual(ElementType.None, attacker.ConvertedElement);
            Assert.AreEqual(ElementType.Hydro, attacker.EffectiveElement);

            BattlePipeline pipeline = CreateDeterministicPipeline();
            var attachedOnHit = new List<ElementType>();
            pipeline.ActionExecuted += record =>
            {
                if (string.Equals(record.ActorId, attacker.InstanceId, StringComparison.Ordinal))
                {
                    attachedOnHit.Add(target.AttachedElement);
                }
            };
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            // Round 1: 原生水元素 -> 命中附着水
            Assert.IsTrue(pipeline.StepRound());
            BattleActionRecord round1Record = pipeline.ActionLog.First(r => r.RoundIndex == 1 && r.ActorId == attacker.InstanceId);
            Assert.AreEqual(ElementType.Hydro, round1Record.AttachedElement);
            Assert.AreEqual(ElementType.Hydro, attachedOnHit[0]);
            Assert.IsTrue(round1Record.TriggerTags.Contains("元素附着-水"));
            Assert.AreEqual(ElementType.None, target.AttachedElement, "完整大回合结束清空目标附着");

            // Round 2: 施加【元素转化-火】-> EffectiveElement 变为火 -> 命中附着火，且完整大回合结束后解除转化恢复为水
            attacker.ApplyElementConvert(ElementType.Pyro);
            Assert.AreEqual(ElementType.Pyro, attacker.ConvertedElement);
            Assert.AreEqual(1, attacker.ElementConvertRemainingRounds);
            Assert.AreEqual(ElementType.Pyro, attacker.EffectiveElement);

            Assert.IsTrue(pipeline.StepRound());
            BattleActionRecord round2Record = pipeline.ActionLog.First(r => r.RoundIndex == 2 && r.ActorId == attacker.InstanceId);
            Assert.AreEqual(ElementType.Pyro, round2Record.AttachedElement);
            Assert.AreEqual(ElementType.Pyro, attachedOnHit[1]);
            Assert.IsTrue(round2Record.TriggerTags.Contains("元素附着-火"));
            Assert.AreEqual(ElementType.None, attacker.ConvertedElement, "1 个完整大回合结束后【元素转化】应自动解除");
            Assert.AreEqual(0, attacker.ElementConvertRemainingRounds);
            Assert.AreEqual(ElementType.Hydro, attacker.EffectiveElement, "解除转化后 EffectiveElement 应恢复为原生水");

            // Round 3: 恢复原生水元素 -> 命中再次附着水
            Assert.IsTrue(pipeline.StepRound());
            BattleActionRecord round3Record = pipeline.ActionLog.First(r => r.RoundIndex == 3 && r.ActorId == attacker.InstanceId);
            Assert.AreEqual(ElementType.Hydro, round3Record.AttachedElement);
            Assert.AreEqual(ElementType.Hydro, attachedOnHit[2]);
            Assert.IsTrue(round3Record.TriggerTags.Contains("元素附着-水"));
        }

        [Test]
        public void ElementConvert_ReapplyOverwritesElementAndRefreshesDuration_IndependentFromElementClear()
        {
            CharacterBase unit = CreateUnit(
                "T281_CONVERT_UNIT",
                RoleType.Balanced,
                TeamSide.Player,
                slotIndex: 1,
                maxHp: 200,
                atk: 20,
                def: 5,
                spd: 10,
                profile: CreateProfile(element: ElementType.Hydro));

            // 设置【元素摆脱-3】，验证【元素转化】与【元素摆脱】不共用计时器
            unit.SetElementClearTurns(3);
            unit.ApplyElementAttachment(ElementType.Hydro);
            unit.ApplyElementConvert(ElementType.Pyro);

            // 重新施加【元素转化-雷】覆盖并刷新回合数为 1
            unit.ApplyElementConvert(ElementType.Electro);
            Assert.AreEqual(ElementType.Electro, unit.ConvertedElement);
            Assert.AreEqual(1, unit.ElementConvertRemainingRounds);
            Assert.AreEqual(ElementType.Electro, unit.EffectiveElement);

            // 独立推进完整大回合结束：转化归零解除，但【元素摆脱-3】附着仍保留（剩余 2 回合）
            Assert.IsFalse(unit.TickFullRoundEnd());
            Assert.IsTrue(unit.TickElementConvertFullRoundEnd());
            Assert.AreEqual(ElementType.None, unit.ConvertedElement);
            Assert.AreEqual(ElementType.Hydro, unit.EffectiveElement);
            Assert.AreEqual(ElementType.Hydro, unit.AttachedElement);
            Assert.AreEqual(2, unit.ElementClearRemainingTurns);
        }

        // ==================================================================
        // 2. CharacterKeywordAuditor 拦截旧【元素附着-X】并放行【元素附着】
        // ==================================================================

        [Test]
        public void KeywordAuditor_RejectsLegacyElementAttachSuffix_AndAcceptsParameterlessElementAttach()
        {
            CharacterKeywordAuditReport legacyReport = CharacterKeywordAuditor.Default.AuditText(
                "攻击目标并附加【元素附着-水】。",
                fieldName: "普攻");

            Assert.IsTrue(legacyReport.HasErrors, "旧写法【元素附着-水】必须被拦截报错");
            Assert.AreEqual(1, legacyReport.UnknownCount);
            Assert.AreEqual(0, legacyReport.ImplementedCount);
            Assert.AreEqual(KeywordAuditStatus.UnknownToken, legacyReport.Findings[0].Status);
            Assert.AreEqual("【元素附着-水】", legacyReport.Findings[0].RawToken);
            CollectionAssert.Contains(legacyReport.Findings[0].Suggestions, "元素附着");

            CharacterKeywordAuditReport modernReport = CharacterKeywordAuditor.Default.AuditText(
                "攻击目标并附加【元素附着】，随后自身获得【元素转化-火】、【死亡复生-30】与【战役激增-25】。",
                fieldName: "大招");

            Assert.IsFalse(modernReport.HasErrors, "新词条合法写法应全部放行：" + modernReport.FormatSummary());
            Assert.AreEqual(0, modernReport.UnknownCount);
            Assert.AreEqual(4, modernReport.ImplementedCount);
            CollectionAssert.AreEqual(
                new[]
                {
                    KeywordEffectIds.ElementAttach,
                    KeywordEffectIds.ElementConvert,
                    KeywordEffectIds.DeathRevive,
                    KeywordEffectIds.BattleSurge
                },
                modernReport.Findings.Select(f => f.KeywordId).ToArray());

            // 校验非法参数拦截（非正数 / 非法元素）
            Assert.IsTrue(CharacterKeywordAuditor.Default.AuditText("获得【死亡复生-0】。", "被动").HasErrors);
            Assert.IsTrue(CharacterKeywordAuditor.Default.AuditText("获得【战役激增-0】。", "被动").HasErrors);
            Assert.IsTrue(CharacterKeywordAuditor.Default.AuditText("获得【元素转化-光】。", "被动").HasErrors);
            Assert.IsTrue(CharacterKeywordAuditor.Default.AuditText("获得【元素转化】。", "被动").HasErrors);
        }

        // ==================================================================
        // 3. 【死亡复生-30】单层与双层叠加触发
        // ==================================================================

        [Test]
        public void DeathRevive_SingleAndStackedLayers_InterceptLethalDamageAndDieAfterExhausted()
        {
            CharacterBase attacker = CreateUnit(
                "T281_KILLER",
                RoleType.DPS,
                TeamSide.Enemy,
                slotIndex: 1,
                maxHp: 1000,
                atk: 200,
                def: 0,
                spd: 30);
            CharacterBase defender = CreateUnit(
                "T281_SURVIVOR",
                RoleType.Tank,
                TeamSide.Player,
                slotIndex: 1,
                maxHp: 100,
                atk: 1,
                def: 0,
                spd: 1);

            // 叠加两层（FIFO）：第 1 层 30%（恢复至 30 HP），第 2 层 1%（100 * 1% = 1 HP，至少 1 HP）
            defender.AddDeathRevive(30);
            defender.AddDeathRevive(1);
            Assert.AreEqual(2, defender.DeathReviveStacks);
            Assert.IsTrue(defender.HasDeathRevive);

            int diedEventCount = 0;
            defender.Died += _ => diedEventCount++;

            BattlePipeline pipeline = CreateDeterministicPipeline();
            pipeline.Initialize(new ICharacterBase[] { defender }, new ICharacterBase[] { attacker });

            // Round 1: 致死伤害 200 -> 消耗第 1 层【死亡复生-30】，恢复至 30 HP，不判负，不触发 Died
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
            Assert.IsTrue(defender.IsAlive);
            Assert.AreEqual(30, defender.CurrentHp);
            Assert.AreEqual(1, defender.DeathReviveStacks);
            Assert.AreEqual(0, diedEventCount, "被死亡复生拦截时不得触发 Died 事件");
            Assert.IsFalse(pipeline.CombatEvents.Any(e => e.EventKind == CombatEventKind.UnitDefeated));
            Assert.IsTrue(pipeline.ActionLog.Any(r => r.RoundIndex == 1 && r.TriggerTags.Contains("死亡复生-30")));

            // Round 2: 再次致死伤害 200 -> 消耗第 2 层【死亡复生-1】，恢复至 1 HP（至少 1 HP），仍存活不判负
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
            Assert.IsTrue(defender.IsAlive);
            Assert.AreEqual(1, defender.CurrentHp);
            Assert.AreEqual(0, defender.DeathReviveStacks);
            Assert.IsFalse(defender.HasDeathRevive);
            Assert.AreEqual(0, diedEventCount);
            Assert.IsTrue(pipeline.ActionLog.Any(r => r.RoundIndex == 2 && r.TriggerTags.Contains("死亡复生-1")));

            // Round 3: 层数已耗尽 -> 再次致死伤害正常死亡并判负
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(BattleOutcome.EnemyWin, pipeline.Outcome);
            Assert.IsFalse(defender.IsAlive);
            Assert.AreEqual(0, defender.CurrentHp);
            Assert.AreEqual(1, diedEventCount);
            Assert.IsTrue(pipeline.CombatEvents.Any(e => e.EventKind == CombatEventKind.UnitDefeated && e.TargetId == defender.InstanceId));
        }

        [Test]
        public void DeathRevive_TinyMaxHp_RestoresAtLeastOneHp()
        {
            CharacterBase tiny = CreateUnit(
                "T281_TINY",
                RoleType.DPS,
                TeamSide.Player,
                slotIndex: 1,
                maxHp: 3,
                atk: 10,
                def: 0,
                spd: 10);
            tiny.AddDeathRevive(1); // 3 * 1% = 0.03 -> 必须钳制为至少 1 HP

            tiny.TakeDamage(50);

            Assert.IsTrue(tiny.IsAlive);
            Assert.AreEqual(1, tiny.CurrentHp);
            Assert.AreEqual(0, tiny.DeathReviveStacks);
        }

        // ==================================================================
        // 4. 【战役激增-25】单次攻击力倍率加成与出手后自动移除
        // ==================================================================

        [Test]
        public void BattleSurge25_IncreasesAttackMultiplierForSingleStrikeAndAutoRemoves()
        {
            CharacterBase attacker = CreateUnit(
                "T281_SURGE_ATK",
                RoleType.DPS,
                TeamSide.Player,
                slotIndex: 1,
                maxHp: 500,
                atk: 100,
                def: 0,
                spd: 20);
            CharacterBase target = CreateUnit(
                "T281_SURGE_TGT",
                RoleType.Tank,
                TeamSide.Enemy,
                slotIndex: 1,
                maxHp: 1000,
                atk: 1,
                def: 20,
                spd: 1);

            var resolver = new EffectResolver();
            resolver.AddKeywordEffect(KeywordEffectIds.BattleSurge, attacker.InstanceId, percentPerStack: 0.25);
            Assert.AreEqual(1, resolver.Count);

            // 验证 EffectDefinition 标记 isOneShot: true
            IReadOnlyDictionary<string, EffectDefinition> allDefs = EffectDefinition.CreateAllEffectDefinitions();
            Assert.IsTrue(allDefs.ContainsKey(KeywordEffectIds.BattleSurge));
            Assert.IsTrue(allDefs[KeywordEffectIds.BattleSurge].IsOneShot);

            BattlePipeline pipeline = CreateDeterministicPipeline(effectResolver: resolver);
            pipeline.Initialize(new ICharacterBase[] { attacker }, new ICharacterBase[] { target });

            // Round 1: 攻击力 100 * (1 + 25%) = 125，扣除目标防御 20 -> 造成 105 点伤害，且出手后自动移除
            Assert.IsTrue(pipeline.StepRound());
            BattleActionRecord round1Hit = pipeline.ActionLog.First(r => r.RoundIndex == 1 && r.ActorId == attacker.InstanceId);
            Assert.AreEqual(105, round1Hit.ActualDamage, "战役激增-25 应将攻击力 100 提升至 125，对 20 防御造成 105 伤害");
            Assert.IsTrue(round1Hit.TriggerTags.Contains("战役激增"));
            Assert.AreEqual(0, resolver.Count, "单次效果【战役激增】出手后必须自动移除");

            // Round 2: 效果已移除 -> 恢复 100 - 20 = 80 点伤害
            Assert.IsTrue(pipeline.StepRound());
            BattleActionRecord round2Hit = pipeline.ActionLog.First(r => r.RoundIndex == 2 && r.ActorId == attacker.InstanceId);
            Assert.AreEqual(80, round2Hit.ActualDamage, "移除后次轮伤害应恢复为基准 80");
            Assert.IsFalse(round2Hit.TriggerTags.Contains("战役激增"));
        }

        // ==================================================================
        // 5. 高级职业位掩码落位 AdvancedRoleFlags 与缺省 JSON 反序列化
        // ==================================================================

        [Test]
        public void AdvancedRoleFlags_CombinesWithAllFourRoleTypes_AndDefaultsToNoneOnJsonDeserialization()
        {
            AdvancedRoleFlags both = AdvancedRoleFlags.StarAwakener | AdvancedRoleFlags.StarSeer;
            Assert.IsTrue(both.HasFlag(AdvancedRoleFlags.StarAwakener));
            Assert.IsTrue(both.HasFlag(AdvancedRoleFlags.StarSeer));
            Assert.AreEqual(3, (int)both);

            RoleType[] allRoles = { RoleType.Tank, RoleType.DPS, RoleType.Balanced, RoleType.Speedster };
            for (int i = 0; i < allRoles.Length; i++)
            {
                RoleType role = allRoles[i];
                var unit = new CharacterBase(
                    roleType: role,
                    teamSide: TeamSide.Player,
                    slotIndex: 1,
                    randomSource: new NoProcRandomSource(),
                    instanceId: $"T281_ROLE_{role}",
                    maxHpOverride: 100,
                    attackOverride: 20,
                    defenseOverride: 10,
                    speedOverride: 10,
                    advancedRoleFlags: both);

                Assert.AreEqual(role, unit.RoleType);
                Assert.AreEqual(both, unit.AdvancedRoleFlags);
                Assert.IsTrue(unit.AdvancedRoleFlags.HasFlag(AdvancedRoleFlags.StarAwakener));
                Assert.IsTrue(unit.AdvancedRoleFlags.HasFlag(AdvancedRoleFlags.StarSeer));
            }

            // 缺省 JSON（不含 advancedRoleFlags 字段）反序列化必须保持 AdvancedRoleFlags.None
            const string legacyJson = @"
{
  ""schemaVersion"": 2,
  ""unitId"": ""T281_DEFAULT_JSON"",
  ""displayName"": ""测试星灵"",
  ""title"": ""默认无高级职业"",
  ""teamSide"": ""Player"",
  ""isPlayerRoster"": true,
  ""roleType"": ""DPS"",
  ""rarity"": ""TwoStar"",
  ""element"": ""Hydro"",
  ""maxHp"": 120,
  ""attack"": 30,
  ""defense"": 10,
  ""speed"": 15,
  ""basicAttack"": {
    ""name"": ""水弹"",
    ""description"": ""造成 100% 攻击力伤害并附加【元素附着】。"",
    ""multiplier"": 1.0
  },
  ""ultimate"": {
    ""name"": ""潮涌"",
    ""description"": ""造成 200% 攻击力伤害并附加【元素附着】。"",
    ""multiplier"": 2.0
  }
}";
            CharacterProfileDto defaultDto = CharacterDatabaseJsonLoader.ParseProfileDto(legacyJson, "T281_DEFAULT_JSON.json");
            Assert.AreEqual(AdvancedRoleFlags.None, defaultDto.AdvancedRoleFlags);
            CharacterDefinition defaultDef = defaultDto.ToCharacterDefinition();
            Assert.AreEqual(AdvancedRoleFlags.None, defaultDef.AdvancedRoleFlags);
            Assert.AreEqual(AdvancedRoleFlags.None, defaultDef.ToUnitTemplate().AdvancedRoleFlags);
            Assert.AreEqual(AdvancedRoleFlags.None, defaultDef.ToCharacterProfile().AdvancedRoleFlags);
            CharacterBase defaultUnit = CharacterBase.FromTemplate(
                defaultDef.ToUnitTemplate(),
                TeamSide.Player,
                slotIndex: 1,
                profile: defaultDef.ToCharacterProfile());
            Assert.AreEqual(AdvancedRoleFlags.None, defaultUnit.AdvancedRoleFlags);

            // 带 advancedRoleFlags 的 DTO JSON 往返验证
            var flaggedDto = new CharacterProfileDto(
                unitId: "T281_FLAGGED_JSON",
                displayName: "星启星视测试",
                title: "双高级职业",
                roleType: RoleType.Balanced,
                rarity: RarityTier.ThreeStar,
                maxHp: 150,
                attack: 35,
                defense: 15,
                speed: 18,
                basicAttack: new BasicAttackDto("普攻", "造成伤害并附加【元素附着】。"),
                ultimate: new UltimateDto("大招", "造成伤害并附加【元素附着】。"),
                advancedRoleFlags: both);
            string serialized = CharacterDatabaseJsonLoader.ToJson(flaggedDto, indented: false);
            CharacterProfileDto roundTripped = CharacterDatabaseJsonLoader.ParseProfileDto(serialized, "T281_FLAGGED_JSON.json");
            Assert.AreEqual(both, roundTripped.AdvancedRoleFlags);

            // 只读概念词条【星启】与【星视】已注册在 KeywordCatalog
            Assert.IsTrue(KeywordCatalog.Default.TryGetByDisplayName("星启", out KeywordDefinition awakenerKw));
            Assert.IsTrue(KeywordCatalog.Default.TryGetByDisplayName("星视", out KeywordDefinition seerKw));
            Assert.AreEqual(KeywordCategory.Special, awakenerKw.Category);
            Assert.AreEqual(KeywordCategory.Special, seerKw.Category);
            Assert.IsFalse(awakenerKw.IsStackable);
            Assert.IsFalse(seerKw.IsStackable);
        }

        // ==================================================================
        // 辅助方法
        // ==================================================================

        private sealed class NoProcRandomSource : IRandomSource
        {
            public int NextInclusive(int min, int max) => max;
        }

        private static BattlePipeline CreateDeterministicPipeline(IEffectResolver effectResolver = null)
        {
            return new BattlePipeline(
                config: new GameConfig(),
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: effectResolver,
                randomSource: new NoProcRandomSource(),
                ultimateHook: null,
                enableAutoUltimate: false);
        }

        private static CharacterProfile CreateProfile(
            string basicAttackDescription = "造成 100% 攻击力伤害。",
            string ultimateDescription = "造成 100% 攻击力伤害。",
            ElementType element = ElementType.None)
        {
            return new CharacterProfile(
                displayName: "测试角色",
                title: "测试",
                basicAttackName: "普通攻击",
                basicAttackDescription: basicAttackDescription,
                ultimateName: "终极技",
                ultimateDescription: ultimateDescription,
                element: element);
        }

        private static CharacterBase CreateUnit(
            string id,
            RoleType role,
            TeamSide side,
            int slotIndex,
            int maxHp,
            int atk,
            int def,
            int spd,
            CharacterProfile profile = null)
        {
            return new CharacterBase(
                roleType: role,
                teamSide: side,
                slotIndex: slotIndex,
                randomSource: new NoProcRandomSource(),
                instanceId: id,
                maxHpOverride: maxHp,
                attackOverride: atk,
                defenseOverride: def,
                speedOverride: spd,
                profile: profile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 0.0);
        }
    }
}
