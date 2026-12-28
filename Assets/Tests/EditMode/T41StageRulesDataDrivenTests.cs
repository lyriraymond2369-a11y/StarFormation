using System;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Rooms;
using StarGrid.UI;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T41 EditMode 定向测试：验证「关卡规则说明」数据驱动重载直读房间规则与敌方角色档案，
    /// 不再出现旧硬编码文案漂移，并在空数据入参时安全回退至静态默认说明。
    /// </summary>
    [TestFixture]
    public sealed class T41StageRulesDataDrivenTests
    {
        private sealed class FixedRandomSource : IRandomSource
        {
            public int NextInclusive(int minInclusive, int maxInclusive) => minInclusive;
            public double NextDouble() => 0.999999;
        }

        [Test]
        public void T41_01_BuildStageRulesDescription_UsesRoomRulesAndEnemyProfiles_WithoutLegacyHardcoding()
        {
            var random = new FixedRandomSource();

            var rules = new[]
            {
                new CombatRoomRuleDefinition(
                    ruleId: "RULE_T41_CUSTOM_ACTIVE",
                    displayName: "定制齿轮律动",
                    trigger: CombatTriggerTiming.OnFullRoundStart,
                    effectKind: RoomRuleEffectKind.GrantKeywords,
                    description: "每个【完整大回合】开始时，所有存活敌人获得【灵盾-7】与【伤害提升-9】。",
                    keywords: new[] { "灵盾-7", "伤害提升-9" },
                    isEnabled: true),
                new CombatRoomRuleDefinition(
                    ruleId: "RULE_T41_DISABLED",
                    displayName: "停用规则占位",
                    trigger: CombatTriggerTiming.OnBattleStart,
                    effectKind: RoomRuleEffectKind.GrantKeywords,
                    description: "不应出现的停用规则【灵盾-99】。",
                    isEnabled: false)
            };

            var bossProfile = new CharacterProfile(
                displayName: "试作主脑核心",
                title: "测试首领",
                basicAttackName: "脉冲斩击",
                basicAttackDescription: "造成常规伤害。",
                ultimateName: "定制终焉律令",
                ultimateDescription: "对全体敌方造成重击并施加【受伤提升-22】。",
                passiveRoleLayer: "【平衡被动】",
                passivePersistentLayer: "常驻【受伤降低-12】;",
                passiveTriggerLayer: "每回合结束时恢复自身【灵盾-6】;");

            var guardProfile = new CharacterProfile(
                displayName: "试作前排齿轮",
                title: "测试护卫",
                basicAttackName: "齿轮撞击",
                basicAttackDescription: "撞击单体目标。",
                ultimateName: "定制熔芯修补",
                ultimateDescription: "使首领核心获得【生命恢复-8】。",
                passiveRoleLayer: "【坦克被动】",
                passivePersistentLayer: "拥有【格挡强化-18】;",
                passiveTriggerLayer: "阵亡前持续护卫主脑;");

            // 故意乱序传入槽位（5 -> 1 -> 2）且槽位 1/2 同名，验证按槽位升序输出并去重
            ICharacterBase[] enemies =
            {
                new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 5, random, "T41_BOSS", 400, 30, 10, 15, profile: bossProfile),
                new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, random, "T41_GUARD_A", 180, 18, 12, 9, profile: guardProfile),
                new CharacterBase(RoleType.Tank, TeamSide.Enemy, 2, random, "T41_GUARD_B", 180, 18, 12, 9, profile: guardProfile)
            };

            string result = GameSessionPresenter.BuildStageRulesDescription(
                stageIndex: 3,
                roomDisplayName: "定制机械圣殿",
                roomRules: rules,
                enemyUnits: enemies);

            Assert.IsFalse(string.IsNullOrWhiteSpace(result));
            Assert.IsTrue(result.StartsWith("> 第 3 关：定制机械圣殿", StringComparison.Ordinal));
            Assert.IsFalse(result.Contains("\u25B6"), "Output must not contain U+25B6.");

            // 环境规则与自定义文案完全一致，停用规则被跳过
            StringAssert.Contains("定制齿轮律动：每个【完整大回合】开始时，所有存活敌人获得【灵盾-7】与【伤害提升-9】。", result);
            StringAssert.DoesNotContain("停用规则占位", result);
            StringAssert.DoesNotContain("【灵盾-99】", result);

            // 敌方阵容与大招包含自定义被动三层与大招描述
            StringAssert.Contains("试作前排齿轮", result);
            StringAssert.Contains("【坦克被动】；拥有【格挡强化-18】；阵亡前持续护卫主脑", result);
            StringAssert.Contains("大招（定制熔芯修补）：使首领核心获得【生命恢复-8】。", result);

            StringAssert.Contains("试作主脑核心", result);
            StringAssert.Contains("【平衡被动】；常驻【受伤降低-12】；每回合结束时恢复自身【灵盾-6】", result);
            StringAssert.Contains("大招（定制终焉律令）：对全体敌方造成重击并施加【受伤提升-22】。", result);

            // 槽位升序验证：槽位 1 的前排齿轮应排在槽位 5 的主脑之前
            int guardIndex = result.IndexOf("试作前排齿轮", StringComparison.Ordinal);
            int bossIndex = result.IndexOf("试作主脑核心", StringComparison.Ordinal);
            Assert.Greater(guardIndex, 0);
            Assert.Greater(bossIndex, guardIndex, "Enemies should be listed in ascending SlotIndex order.");

            // 同名敌方去重验证：试作前排齿轮仅出现一次
            int secondGuardIndex = result.IndexOf("试作前排齿轮", guardIndex + 1, StringComparison.Ordinal);
            Assert.AreEqual(-1, secondGuardIndex, "Duplicate enemy displayName should be deduplicated.");

            // 严禁残留旧静态硬编码数字/文案
            StringAssert.DoesNotContain("灵盾-10", result);
            StringAssert.DoesNotContain("伤害提升-15", result);
            StringAssert.DoesNotContain("九重齿轮主脑（终局 Boss 战）", result);
        }

        [Test]
        public void T41_02_BuildStageRulesDescription_EmptyOrNullInputs_FallBackSafelyAndOmitEmptyRulesSection()
        {
            string fallbackNullStage1 = GameSessionPresenter.BuildStageRulesDescription(1, null, null, null);
            Assert.AreEqual(GameSessionPresenter.BuildStageRulesDescription(1), fallbackNullStage1);

            string fallbackEmptyStage3 = GameSessionPresenter.BuildStageRulesDescription(
                3,
                "   ",
                Array.Empty<CombatRoomRuleDefinition>(),
                Array.Empty<ICharacterBase>());
            Assert.AreEqual(GameSessionPresenter.BuildStageRulesDescription(3), fallbackEmptyStage3);

            // 仅传入敌方阵容且房间规则为空时：省略环境规则段落，标题回退默认关卡名
            var random = new FixedRandomSource();
            var soloProfile = new CharacterProfile(
                displayName: "独立哨兵",
                title: "测试单位",
                basicAttackName: "普攻",
                basicAttackDescription: "基础攻击。",
                ultimateName: "哨戒齐射",
                ultimateDescription: "造成伤害并附加【元素附着】。",
                passiveRoleLayer: "【坦克被动】");
            ICharacterBase[] soloEnemy =
            {
                new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, random, "T41_SOLO", 120, 15, 10, 8, profile: soloProfile)
            };

            string noRuleResult = GameSessionPresenter.BuildStageRulesDescription(
                stageIndex: 1,
                roomDisplayName: null,
                roomRules: Array.Empty<CombatRoomRuleDefinition>(),
                enemyUnits: soloEnemy);

            Assert.IsTrue(noRuleResult.StartsWith("> 第 1 关：前哨巡逻队", StringComparison.Ordinal));
            StringAssert.DoesNotContain("> 环境规则", noRuleResult);
            StringAssert.Contains("> 敌方阵容与大招", noRuleResult);
            StringAssert.Contains("独立哨兵", noRuleResult);
            StringAssert.Contains("大招（哨戒齐射）：造成伤害并附加【元素附着】。", noRuleResult);
            Assert.IsFalse(noRuleResult.Contains("\u25B6"));
        }
    }
}
