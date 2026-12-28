using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Keywords;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T38 Core 索敌枚举 + 隐身硬过滤（含 隐身 > 集中）+ 合计倍率池 + 群攻倍率延伸 + 集中倍率化 + 角色 JSON 兼容 EditMode 单元测试。
    /// 九宫格列主序坐标对照：
    /// - 横排 0：{1(Col0), 4(Col1), 7(Col2)}
    /// - 横排 1：{2(Col0), 5(Col1), 8(Col2)}
    /// - 横排 2：{3(Col0), 6(Col1), 9(Col2)}
    /// </summary>
    [TestFixture]
    public sealed class T38AttackTargetAndMultiplierPoolTests
    {
        // ==================================================================
        // 1. 第 2 排攻击者 2-1-3 横排顺序验证
        // ==================================================================

        [Test]
        public void Row2Attacker_FrontAndBackPatterns_Follow213RowPriority()
        {
            // 攻击者在槽位 2（Row=1，第 2 横排），顺序应为 Row1 -> Row0 -> Row2（即 2-1-3）
            CharacterBase attacker = CreateUnit("P_R2", TeamSide.Player, slot: 2);

            // 场景 1：第 2 排有 1 人（slot 5, Col1），第 1 排有 2 人（slot 1 Col0, slot 7 Col2），第 3 排有 1 人（slot 3 Col0）
            var e5 = CreateUnit("E5", TeamSide.Enemy, slot: 5);
            var e1 = CreateUnit("E1", TeamSide.Enemy, slot: 1);
            var e7 = CreateUnit("E7", TeamSide.Enemy, slot: 7);
            var e3 = CreateUnit("E3", TeamSide.Enemy, slot: 3);
            var enemies = new ICharacterBase[] { e3, e7, e1, e5 };

            // FrontOne: Row1 -> E5
            CollectionAssert.AreEqual(
                new[] { "E5" },
                ResolveIds(AttackTargetPattern.FrontOne, attacker, enemies));

            // FrontTwo: Row1(E5) 顺延到 Row0 最前(E1)
            CollectionAssert.AreEqual(
                new[] { "E5", "E1" },
                ResolveIds(AttackTargetPattern.FrontTwo, attacker, enemies));

            // BackOne: Row1 -> E5
            CollectionAssert.AreEqual(
                new[] { "E5" },
                ResolveIds(AttackTargetPattern.BackOne, attacker, enemies));

            // BackTwo: Row1(E5) 顺延到 Row0 最后(E7)
            CollectionAssert.AreEqual(
                new[] { "E5", "E7" },
                ResolveIds(AttackTargetPattern.BackTwo, attacker, enemies));

            // FrontRow / BackRow：先选中 Row1(E5)，命中 Row1 整排（仅 E5）
            CollectionAssert.AreEqual(
                new[] { "E5" },
                ResolveIds(AttackTargetPattern.FrontRow, attacker, enemies));
            CollectionAssert.AreEqual(
                new[] { "E5" },
                ResolveIds(AttackTargetPattern.BackRow, attacker, enemies));

            // 场景 2：第 2 排为空时，应优先打第 1 排（Row0）而非第 3 排（Row2）
            var enemiesNoRow1 = new ICharacterBase[] { e3, e7, e1 };
            CollectionAssert.AreEqual(
                new[] { "E1" },
                ResolveIds(AttackTargetPattern.FrontOne, attacker, enemiesNoRow1));
            CollectionAssert.AreEqual(
                new[] { "E1", "E7" },
                ResolveIds(AttackTargetPattern.FrontTwo, attacker, enemiesNoRow1));
            CollectionAssert.AreEqual(
                new[] { "E1", "E7" },
                ResolveIds(AttackTargetPattern.FrontRow, attacker, enemiesNoRow1));
            CollectionAssert.AreEqual(
                new[] { "E7" },
                ResolveIds(AttackTargetPattern.BackOne, attacker, enemiesNoRow1));
            CollectionAssert.AreEqual(
                new[] { "E7", "E1" },
                ResolveIds(AttackTargetPattern.BackTwo, attacker, enemiesNoRow1));
            CollectionAssert.AreEqual(
                new[] { "E7", "E1" },
                ResolveIds(AttackTargetPattern.BackRow, attacker, enemiesNoRow1));

            // 场景 3：仅剩 1 人时 FrontTwo/BackTwo 有多少取多少
            var singleEnemy = new ICharacterBase[] { e3 };
            CollectionAssert.AreEqual(
                new[] { "E3" },
                ResolveIds(AttackTargetPattern.FrontTwo, attacker, singleEnemy));
            CollectionAssert.AreEqual(
                new[] { "E3" },
                ResolveIds(AttackTargetPattern.BackTwo, attacker, singleEnemy));
        }

        // ==================================================================
        // 2. FrontColumn / BackColumn 空列顺延
        // ==================================================================

        [Test]
        public void FrontColumnAndBackColumn_SkipEmptyColumns()
        {
            CharacterBase attacker = CreateUnit("P_COL", TeamSide.Player, slot: 1);

            // Col0（前排 1/2/3）为空，Col1（中排）有 slot 4, 6，Col2（后排）有 slot 8
            var e4 = CreateUnit("E4", TeamSide.Enemy, slot: 4);
            var e6 = CreateUnit("E6", TeamSide.Enemy, slot: 6);
            var e8 = CreateUnit("E8", TeamSide.Enemy, slot: 8);
            var enemies = new ICharacterBase[] { e8, e6, e4 };

            CollectionAssert.AreEqual(
                new[] { "E4", "E6" },
                ResolveIds(AttackTargetPattern.FrontColumn, attacker, enemies),
                "前排空列时 FrontColumn 应顺延命中中排全部存活敌方");

            CollectionAssert.AreEqual(
                new[] { "E8" },
                ResolveIds(AttackTargetPattern.BackColumn, attacker, enemies),
                "BackColumn 应命中后排全部存活敌方");

            // Col2（后排）为空，仅剩 Col0（前排 1, 3）
            var e1 = CreateUnit("E1", TeamSide.Enemy, slot: 1);
            var e3 = CreateUnit("E3", TeamSide.Enemy, slot: 3);
            var onlyFrontCol = new ICharacterBase[] { e3, e1 };

            CollectionAssert.AreEqual(
                new[] { "E1", "E3" },
                ResolveIds(AttackTargetPattern.BackColumn, attacker, onlyFrontCol),
                "后排与中排均空时 BackColumn 应顺延命中前排");
        }

        // ==================================================================
        // 3. FirstEnemy / LastEnemy / LowestHpEnemy / HighestAtkEnemy
        // ==================================================================

        [Test]
        public void FirstAndLastEnemy_IgnoreAttackerRow_UseSlotOrder1To9And9To1()
        {
            // 攻击者在 Row2（槽位 3），依然忽略自身横排
            CharacterBase attacker = CreateUnit("P_R3", TeamSide.Player, slot: 3);
            var e2 = CreateUnit("E2", TeamSide.Enemy, slot: 2);
            var e5 = CreateUnit("E5", TeamSide.Enemy, slot: 5);
            var e9 = CreateUnit("E9", TeamSide.Enemy, slot: 9);
            var enemies = new ICharacterBase[] { e9, e5, e2 };

            CollectionAssert.AreEqual(
                new[] { "E2" },
                ResolveIds(AttackTargetPattern.FirstEnemy, attacker, enemies));
            CollectionAssert.AreEqual(
                new[] { "E9" },
                ResolveIds(AttackTargetPattern.LastEnemy, attacker, enemies));
            CollectionAssert.AreEqual(
                new[] { "E2", "E5", "E9" },
                ResolveIds(AttackTargetPattern.AllEnemies, attacker, enemies));
        }

        [Test]
        public void LowestHpAndHighestAtkEnemy_TieBreakBySlotAscending()
        {
            CharacterBase attacker = CreateUnit("P_STAT", TeamSide.Player, slot: 1);
            var e2 = CreateUnit("E2", TeamSide.Enemy, slot: 2, maxHp: 1000, atk: 120);
            var e4 = CreateUnit("E4", TeamSide.Enemy, slot: 4, maxHp: 1000, atk: 120);
            var e6 = CreateUnit("E6", TeamSide.Enemy, slot: 6, maxHp: 1000, atk: 80);

            e4.TakeDamage(500); // 50%
            e6.TakeDamage(500); // 50%

            var enemies = new ICharacterBase[] { e6, e4, e2 };

            CollectionAssert.AreEqual(
                new[] { "E4" },
                ResolveIds(AttackTargetPattern.LowestHpEnemy, attacker, enemies),
                "血量比例平局时应按 SlotIndex 升序取 E4");

            CollectionAssert.AreEqual(
                new[] { "E2" },
                ResolveIds(AttackTargetPattern.HighestAtkEnemy, attacker, enemies),
                "攻击力平局时应按 SlotIndex 升序取 E2");
        }

        // ==================================================================
        // 4. 隐身硬过滤（存在非隐身时完全排除隐身；全隐身时正常回退）
        // ==================================================================

        [Test]
        public void StealthHardFilter_ExcludesStealthedWhenAnyVisibleExists_AndFallsBackWhenAllStealthed()
        {
            CharacterBase attacker = CreateUnit("P_ST", TeamSide.Player, slot: 1);

            var e1Stealth = CreateUnit("E1_S", TeamSide.Enemy, slot: 1);
            var e2Stealth = CreateUnit("E2_S", TeamSide.Enemy, slot: 2);
            var e4Visible = CreateUnit("E4_V", TeamSide.Enemy, slot: 4);
            var e7Visible = CreateUnit("E7_V", TeamSide.Enemy, slot: 7);
            e1Stealth.ApplyStealth();
            e2Stealth.ApplyStealth();

            var mixed = new ICharacterBase[] { e1Stealth, e2Stealth, e4Visible, e7Visible };

            Assert.IsTrue(AttackTargetPatternResolver.IsShieldedByStealth(e1Stealth, mixed));
            Assert.IsFalse(AttackTargetPatternResolver.IsShieldedByStealth(e4Visible, mixed));

            CollectionAssert.AreEqual(
                new[] { "E4_V", "E7_V" },
                ResolveIds(AttackTargetPattern.AllEnemies, attacker, mixed),
                "存在非隐身敌方时 AllEnemies 不得命中隐身单位");

            CollectionAssert.AreEqual(
                new[] { "E4_V", "E7_V" },
                ResolveIds(AttackTargetPattern.FrontRow, attacker, mixed),
                "存在非隐身敌方时 FrontRow 不得命中同排隐身单位");

            CollectionAssert.AreEqual(
                new[] { "E4_V" },
                ResolveIds(AttackTargetPattern.FrontColumn, attacker, mixed),
                "前排全隐身且存在非隐身敌方时 FrontColumn 应跳过前排命中中排非隐身单位");

            CollectionAssert.AreEqual(
                new[] { "E4_V", "E7_V" },
                ResolveIds(AttackTargetPattern.FrontTwo, attacker, mixed),
                "存在非隐身敌方时 FrontTwo 不得命中隐身单位");

            // 全隐身时正常回退
            e4Visible.ApplyStealth();
            e7Visible.ApplyStealth();

            Assert.IsFalse(AttackTargetPatternResolver.IsShieldedByStealth(e1Stealth, mixed));
            CollectionAssert.AreEqual(
                new[] { "E1_S", "E2_S", "E4_V", "E7_V" },
                ResolveIds(AttackTargetPattern.AllEnemies, attacker, mixed),
                "全员隐身时 AllEnemies 应回退命中全部隐身敌方");
            CollectionAssert.AreEqual(
                new[] { "E1_S", "E2_S" },
                ResolveIds(AttackTargetPattern.FrontColumn, attacker, mixed),
                "全员隐身时 FrontColumn 应回退命中前排隐身敌方");
        }

        // ==================================================================
        // 5. 合计倍率均摊（SplitTotal）：600% 打 3=200x3，打 2=300x2，打 1=600
        // ==================================================================

        [Test]
        public void SplitTotalMultiplier_DividesEvenlyAcross3Or2Or1Targets()
        {
            CharacterProfile splitProfile = CreateProfile(
                basicMultiplier: 6.0,
                basicPattern: AttackTargetPattern.AllEnemies,
                basicMode: SkillMultiplierMode.SplitTotal);

            // 3 名敌方：600% / 3 = 200% 每人（atk=100, def=0 -> 每人 200 伤害）
            AssertSplitTotalScenario(splitProfile, enemyCount: 3, expectedEachDamage: 200);
            // 2 名敌方：600% / 2 = 300% 每人
            AssertSplitTotalScenario(splitProfile, enemyCount: 2, expectedEachDamage: 300);
            // 1 名敌方：600% / 1 = 600%
            AssertSplitTotalScenario(splitProfile, enemyCount: 1, expectedEachDamage: 600);
        }

        // ==================================================================
        // 6. 群攻倍率延伸：200% + 群攻-2 打 3=200/200/200，打 2=前方400+另一200，打 1=600
        // ==================================================================

        [Test]
        public void AoeExtraMultiplierExtension_ExtendsAndOverflowsToFrontmostTarget()
        {
            CharacterProfile aoeProfile = CreateProfile(basicMultiplier: 2.0);

            // 打 3 人：200 / 200 / 200
            {
                CharacterBase actor = CreateUnit("AOE3_P", TeamSide.Player, slot: 1, maxHp: 1000, atk: 100, def: 0, spd: 30, profile: aoeProfile);
                var e1 = CreateUnit("AOE3_E1", TeamSide.Enemy, slot: 1, maxHp: 5000, atk: 0, def: 0, spd: 1);
                var e2 = CreateUnit("AOE3_E2", TeamSide.Enemy, slot: 2, maxHp: 5000, atk: 0, def: 0, spd: 1);
                var e3 = CreateUnit("AOE3_E3", TeamSide.Enemy, slot: 3, maxHp: 5000, atk: 0, def: 0, spd: 1);

                BattlePipeline pipeline = CreateZeroRngPipeline();
                pipeline.SetUnitAoeExtraCount("AOE3_P", 2);
                pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { e1, e2, e3 });
                pipeline.StepRound();

                Assert.AreEqual(4800, e1.CurrentHp);
                Assert.AreEqual(4800, e2.CurrentHp);
                Assert.AreEqual(4800, e3.CurrentHp);
            }

            // 打 2 人：最前方 400 + 另一 200
            {
                CharacterBase actor = CreateUnit("AOE2_P", TeamSide.Player, slot: 1, maxHp: 1000, atk: 100, def: 0, spd: 30, profile: aoeProfile);
                var e1 = CreateUnit("AOE2_E1", TeamSide.Enemy, slot: 1, maxHp: 5000, atk: 0, def: 0, spd: 1);
                var e4 = CreateUnit("AOE2_E4", TeamSide.Enemy, slot: 4, maxHp: 5000, atk: 0, def: 0, spd: 1);

                BattlePipeline pipeline = CreateZeroRngPipeline();
                pipeline.SetUnitAoeExtraCount("AOE2_P", 2);
                pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { e1, e4 });
                pipeline.StepRound();

                Assert.AreEqual(4600, e1.CurrentHp, "2 名敌方时最前方应吸收溢出倍率承受 400 伤害");
                Assert.AreEqual(4800, e4.CurrentHp, "另一敌方承受 200 伤害");
            }

            // 打 1 人：600
            {
                CharacterBase actor = CreateUnit("AOE1_P", TeamSide.Player, slot: 1, maxHp: 1000, atk: 100, def: 0, spd: 30, profile: aoeProfile);
                var e1 = CreateUnit("AOE1_E1", TeamSide.Enemy, slot: 1, maxHp: 5000, atk: 0, def: 0, spd: 1);

                BattlePipeline pipeline = CreateZeroRngPipeline();
                pipeline.SetUnitAoeExtraCount("AOE1_P", 2);
                pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { e1 });
                pipeline.StepRound();

                Assert.AreEqual(4400, e1.CurrentHp, "1 名敌方时应承受全部 600% = 600 伤害");
                BattleActionRecord[] actorRecords = pipeline.ActionLog.Where(r => r.ActorId == "AOE1_P").ToArray();
                Assert.AreEqual(1, actorRecords.Length, "溢出倍率合并后应只结算 1 次伤害");
                Assert.AreEqual(600, actorRecords[0].ActualDamage);
            }
        }

        // ==================================================================
        // 7. 集中倍率化：800% 合计全体 + 【集中-全体】 / 横向 / 纵向
        // ==================================================================

        [Test]
        public void FocusMultiplierMerge_AllHorizontalVertical_MergesCoveredSharesIntoSingleStrike()
        {
            CharacterProfile splitAll800 = CreateProfile(
                basicMultiplier: 8.0,
                basicPattern: AttackTargetPattern.AllEnemies,
                basicMode: SkillMultiplierMode.SplitTotal);

            // 7a: 【集中-全体】 -> 集中者独自承受 800%（1 次结算，队友不受伤）
            {
                CharacterBase actor = CreateUnit("FA_P", TeamSide.Player, slot: 1, maxHp: 1000, atk: 100, def: 0, spd: 30, profile: splitAll800);
                var tank = CreateUnit("FA_TANK", TeamSide.Enemy, slot: 1, maxHp: 5000, atk: 0, def: 0, spd: 1);
                var ally1 = CreateUnit("FA_A1", TeamSide.Enemy, slot: 4, maxHp: 5000, atk: 0, def: 0, spd: 1);
                var ally2 = CreateUnit("FA_A2", TeamSide.Enemy, slot: 2, maxHp: 5000, atk: 0, def: 0, spd: 1);
                tank.ApplyFocus(FocusMode.All);

                BattlePipeline pipeline = CreateZeroRngPipeline();
                pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { tank, ally1, ally2 });
                pipeline.StepRound();

                Assert.AreEqual(4200, tank.CurrentHp, "【集中-全体】持有者应独自承受 800% = 800 伤害");
                Assert.AreEqual(5000, ally1.CurrentHp);
                Assert.AreEqual(5000, ally2.CurrentHp);

                BattleActionRecord[] records = pipeline.ActionLog.Where(r => r.ActorId == "FA_P").ToArray();
                Assert.AreEqual(1, records.Length, "集中合并后对集中者只执行 1 次伤害结算");
                Assert.AreEqual("FA_TANK", records[0].TargetId);
                Assert.AreEqual(800, records[0].ActualDamage);
                Assert.IsTrue(records[0].TriggerTags.Contains("集中转移"));
            }

            // 7b: 【集中-横向】 -> 仅接管同行队友倍率份（600% 打 3 人：slot1 与 slot4 同行，slot2 不同行）
            CharacterProfile splitAll600 = CreateProfile(
                basicMultiplier: 6.0,
                basicPattern: AttackTargetPattern.AllEnemies,
                basicMode: SkillMultiplierMode.SplitTotal);
            {
                CharacterBase actor = CreateUnit("FH_P", TeamSide.Player, slot: 1, maxHp: 1000, atk: 100, def: 0, spd: 30, profile: splitAll600);
                var tank = CreateUnit("FH_TANK", TeamSide.Enemy, slot: 1, maxHp: 5000, atk: 0, def: 0, spd: 1);   // Row0, Col0
                var sameRow = CreateUnit("FH_ROW", TeamSide.Enemy, slot: 4, maxHp: 5000, atk: 0, def: 0, spd: 1); // Row0, Col1
                var otherRow = CreateUnit("FH_OTHER", TeamSide.Enemy, slot: 2, maxHp: 5000, atk: 0, def: 0, spd: 1); // Row1, Col0
                tank.ApplyFocus(FocusMode.Horizontal);

                BattlePipeline pipeline = CreateZeroRngPipeline();
                pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { tank, sameRow, otherRow });
                pipeline.StepRound();

                Assert.AreEqual(4600, tank.CurrentHp, "横向集中持有者应承受自身 200% + 同行队友 200% = 400 伤害");
                Assert.AreEqual(5000, sameRow.CurrentHp, "同行队友应受保护满血");
                Assert.AreEqual(4800, otherRow.CurrentHp, "非同行队友应各自承受 200 伤害");
            }

            // 7c: 【集中-纵向】 -> 仅接管同列队友倍率份（600% 打 3 人：slot1 与 slot2 同列，slot4 不同列）
            {
                CharacterBase actor = CreateUnit("FV_P", TeamSide.Player, slot: 1, maxHp: 1000, atk: 100, def: 0, spd: 30, profile: splitAll600);
                var tank = CreateUnit("FV_TANK", TeamSide.Enemy, slot: 1, maxHp: 5000, atk: 0, def: 0, spd: 1);   // Row0, Col0
                var sameCol = CreateUnit("FV_COL", TeamSide.Enemy, slot: 2, maxHp: 5000, atk: 0, def: 0, spd: 1); // Row1, Col0
                var otherCol = CreateUnit("FV_OTHER", TeamSide.Enemy, slot: 4, maxHp: 5000, atk: 0, def: 0, spd: 1); // Row0, Col1
                tank.ApplyFocus(FocusMode.Vertical);

                BattlePipeline pipeline = CreateZeroRngPipeline();
                pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { tank, sameCol, otherCol });
                pipeline.StepRound();

                Assert.AreEqual(4600, tank.CurrentHp, "纵向集中持有者应承受自身 200% + 同列队友 200% = 400 伤害");
                Assert.AreEqual(5000, sameCol.CurrentHp, "同列队友应受保护满血");
                Assert.AreEqual(4800, otherCol.CurrentHp, "非同列队友应各自承受 200 伤害");
            }
        }

        // ==================================================================
        // 8. 规则修订（隐身 > 集中）反制用例
        // ==================================================================

        [Test]
        public void StealthOverridesFocus_800PercentSplitAll_StealthedFocusTankTakesZero_TwoVisibleSquishiesTake400Each()
        {
            CharacterProfile splitAll800 = CreateProfile(
                basicMultiplier: 8.0,
                basicPattern: AttackTargetPattern.AllEnemies,
                basicMode: SkillMultiplierMode.SplitTotal);

            CharacterBase actor = CreateUnit("SOF_P", TeamSide.Player, slot: 1, maxHp: 1000, atk: 100, def: 0, spd: 30, profile: splitAll800);
            var tank = CreateUnit("SOF_TANK", TeamSide.Enemy, slot: 1, maxHp: 5000, atk: 0, def: 0, spd: 1);
            var squishy1 = CreateUnit("SOF_SQ1", TeamSide.Enemy, slot: 4, maxHp: 5000, atk: 0, def: 0, spd: 1);
            var squishy2 = CreateUnit("SOF_SQ2", TeamSide.Enemy, slot: 7, maxHp: 5000, atk: 0, def: 0, spd: 1);

            tank.ApplyFocus(FocusMode.All);
            tank.ApplyStealth();

            BattlePipeline pipeline = CreateZeroRngPipeline();
            pipeline.Initialize(new ICharacterBase[] { actor }, new ICharacterBase[] { tank, squishy1, squishy2 });
            pipeline.StepRound();

            Assert.AreEqual(5000, tank.CurrentHp, "坦克同时持有隐身与集中且存在未隐身队友时，坦克不得吃倍率");
            Assert.AreEqual(4600, squishy1.CurrentHp, "2 名未隐身脆皮应平分 800% 各吃 400% = 400 伤害");
            Assert.AreEqual(4600, squishy2.CurrentHp, "2 名未隐身脆皮应平分 800% 各吃 400% = 400 伤害");

            BattleActionRecord[] records = pipeline.ActionLog.Where(r => r.ActorId == "SOF_P").ToArray();
            Assert.AreEqual(2, records.Length);
            CollectionAssert.AreEquivalent(new[] { "SOF_SQ1", "SOF_SQ2" }, records.Select(r => r.TargetId).ToArray());
        }

        // ==================================================================
        // 9. 角色 JSON 兼容（可选 targetPattern 与 multiplierMode）
        // ==================================================================

        [Test]
        public void CharacterJsonLoader_ParsesOptionalTargetPatternAndMultiplierMode_AndDefaultsSafely()
        {
            const string jsonWithFields = @"{
  ""schemaVersion"": 2,
  ""unitId"": ""T38_TEST_UNIT"",
  ""displayName"": ""测试星灵"",
  ""title"": ""索敌测试"",
  ""roleType"": ""DPS"",
  ""rarity"": ""TwoStar"",
  ""maxHp"": 1000,
  ""attack"": 100,
  ""defense"": 10,
  ""speed"": 20,
  ""basicAttack"": {
    ""name"": ""横排斩"",
    ""description"": ""攻击整条横排敌方"",
    ""multiplier"": 1.5,
    ""targetPattern"": ""FrontRow"",
    ""multiplierMode"": ""PerTarget""
  },
  ""ultimate"": {
    ""name"": ""星爆"",
    ""description"": ""全体合计 800% 伤害"",
    ""multiplier"": 8.0,
    ""targetPattern"": ""AllEnemies"",
    ""multiplierMode"": ""SplitTotal""
  }
}";

            CharacterProfileDto dto = CharacterDatabaseJsonLoader.ParseProfileDto(jsonWithFields, "t38_test.json");
            Assert.AreEqual(AttackTargetPattern.FrontRow, dto.BasicAttack.TargetPattern);
            Assert.AreEqual(SkillMultiplierMode.PerTarget, dto.BasicAttack.MultiplierMode);
            Assert.AreEqual(AttackTargetPattern.AllEnemies, dto.Ultimate.TargetPattern);
            Assert.AreEqual(SkillMultiplierMode.SplitTotal, dto.Ultimate.MultiplierMode);

            CharacterDefinition def = dto.ToCharacterDefinition();
            CharacterProfile profile = def.ToCharacterProfile();
            Assert.AreEqual(AttackTargetPattern.FrontRow, profile.BasicAttackTargetPattern);
            Assert.AreEqual(SkillMultiplierMode.PerTarget, profile.BasicAttackMultiplierMode);
            Assert.AreEqual(AttackTargetPattern.AllEnemies, profile.UltimateTargetPattern);
            Assert.AreEqual(SkillMultiplierMode.SplitTotal, profile.UltimateMultiplierMode);

            // JSON 往返无损
            string roundTripJson = CharacterDatabaseJsonLoader.ToJson(dto, indented: true);
            CharacterProfileDto reparsed = CharacterDatabaseJsonLoader.ParseProfileDto(roundTripJson, "roundtrip.json");
            Assert.AreEqual(AttackTargetPattern.FrontRow, reparsed.BasicAttack.TargetPattern);
            Assert.AreEqual(AttackTargetPattern.AllEnemies, reparsed.Ultimate.TargetPattern);
            Assert.AreEqual(SkillMultiplierMode.SplitTotal, reparsed.Ultimate.MultiplierMode);

            // 省略字段时缺省为 null / PerTarget，且序列化不写入多余字段
            const string jsonWithoutFields = @"{
  ""schemaVersion"": 2,
  ""unitId"": ""T38_LEGACY_UNIT"",
  ""displayName"": ""旧版星灵"",
  ""title"": ""兼容测试"",
  ""roleType"": ""Balanced"",
  ""rarity"": ""OneStar"",
  ""maxHp"": 800,
  ""attack"": 80,
  ""defense"": 10,
  ""speed"": 15,
  ""basicAttack"": { ""name"": ""普攻"", ""description"": ""造成伤害"", ""multiplier"": 1.0 },
  ""ultimate"": { ""name"": ""大招"", ""description"": ""造成高额伤害"", ""multiplier"": 2.0 }
}";

            CharacterProfileDto legacyDto = CharacterDatabaseJsonLoader.ParseProfileDto(jsonWithoutFields, "legacy.json");
            Assert.IsNull(legacyDto.BasicAttack.TargetPattern);
            Assert.AreEqual(SkillMultiplierMode.PerTarget, legacyDto.BasicAttack.MultiplierMode);
            Assert.IsNull(legacyDto.Ultimate.TargetPattern);
            Assert.AreEqual(SkillMultiplierMode.PerTarget, legacyDto.Ultimate.MultiplierMode);

            string legacyRoundTrip = CharacterDatabaseJsonLoader.ToJson(legacyDto, indented: false);
            StringAssert.DoesNotContain("targetPattern", legacyRoundTrip);
            StringAssert.DoesNotContain("multiplierMode", legacyRoundTrip);
        }

        // ==================================================================
        // 10. 词条说明同步校验
        // ==================================================================

        [Test]
        public void KeywordCatalog_AoeAndFocusDescriptions_ReflectT38MultiplierPoolRules()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();
            Assert.IsTrue(catalog.TryGetById("kw_aoe_extra", out KeywordDefinition aoeDef));
            Assert.IsTrue(catalog.TryGetById("kw_focus_redirect", out KeywordDefinition focusDef));

            StringAssert.Contains("倍率延伸", aoeDef.ShortDescription);
            StringAssert.Contains("倍率分担", focusDef.ShortDescription);
            StringAssert.Contains("隐身", focusDef.ShortDescription);
        }

        // ==================================================================
        // Helpers
        // ==================================================================

        private static string[] ResolveIds(
            AttackTargetPattern pattern,
            ICharacterBase attacker,
            IReadOnlyList<ICharacterBase> candidates)
        {
            return AttackTargetPatternResolver
                .ResolveTargets(pattern, attacker, candidates)
                .Select(u => u.InstanceId)
                .ToArray();
        }

        private static void AssertSplitTotalScenario(
            CharacterProfile splitProfile,
            int enemyCount,
            int expectedEachDamage)
        {
            CharacterBase actor = CreateUnit(
                "ST_P_" + enemyCount,
                TeamSide.Player,
                slot: 1,
                maxHp: 1000,
                atk: 100,
                def: 0,
                spd: 30,
                profile: splitProfile);

            var enemies = new ICharacterBase[enemyCount];
            for (int i = 0; i < enemyCount; i++)
            {
                enemies[i] = CreateUnit(
                    $"ST_E{i + 1}_{enemyCount}",
                    TeamSide.Enemy,
                    slot: i + 1,
                    maxHp: 5000,
                    atk: 0,
                    def: 0,
                    spd: 1);
            }

            BattlePipeline pipeline = CreateZeroRngPipeline();
            pipeline.Initialize(new ICharacterBase[] { actor }, enemies);
            pipeline.StepRound();

            for (int i = 0; i < enemyCount; i++)
            {
                Assert.AreEqual(
                    5000 - expectedEachDamage,
                    enemies[i].CurrentHp,
                    $"600% SplitTotal 打 {enemyCount} 人时，每名目标应承受 {expectedEachDamage} 伤害");
            }
        }

        private static BattlePipeline CreateZeroRngPipeline()
        {
            return new BattlePipeline(
                GameConfig.Default,
                new RowPriorityTargetSelector(GameConfig.Default),
                new DefaultDamageCalculator(),
                buffHook: null,
                effectResolver: null,
                randomSource: new SeededRandomSource(3801));
        }

        private static CharacterProfile CreateProfile(
            double basicMultiplier = 1.0,
            AttackTargetPattern? basicPattern = null,
            SkillMultiplierMode basicMode = SkillMultiplierMode.PerTarget,
            double ultimateMultiplier = 2.0,
            AttackTargetPattern? ultimatePattern = null,
            SkillMultiplierMode ultimateMode = SkillMultiplierMode.PerTarget)
        {
            return new CharacterProfile(
                displayName: "测试星灵",
                title: "测试",
                basicAttackName: "普攻",
                basicAttackDescription: "造成伤害",
                ultimateName: "大招",
                ultimateDescription: "造成大招伤害",
                basicAttackMultiplier: basicMultiplier,
                ultimateMultiplier: ultimateMultiplier,
                basicAttackTargetPattern: basicPattern,
                basicAttackMultiplierMode: basicMode,
                ultimateTargetPattern: ultimatePattern,
                ultimateMultiplierMode: ultimateMode);
        }

        private static CharacterBase CreateUnit(
            string instanceId,
            TeamSide side,
            int slot,
            int maxHp = 500,
            int atk = 100,
            int def = 0,
            int spd = 20,
            CharacterProfile profile = null)
        {
            return new CharacterBase(
                roleType: RoleType.Balanced,
                teamSide: side,
                slotIndex: slot,
                randomSource: null,
                instanceId: instanceId,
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
