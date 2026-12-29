using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;
using StarGrid.Core.Rooms;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T42 EditMode 验收测试：
    /// 1) Boss 九重齿轮主脑 2 层【死亡复生-50】（900 -> 450 -> 450），保留 P1/P2/P3 阶段切换；
    /// 2) 房间规则【齿轮相生】与【齿轮协力】仅统计非 Boss 存活齿轮数（排除持有【boss特性】的单位，清光 3 齿轮后归 0）；
    /// 3) 新增词条 kw_heal_reduction【疗愈衰减】（词条总数 66 -> 67），对【生命补给】与【生命恢复】统一按百分比削减（上限 100% 减至 0，不扣血）；
    /// 4) 新增岩系角色「磐岩·摩羯」：大招对主目标无条件施加【点数降低-2】，仅对拥有【坦克被动】的主目标（含 RoleType=Tank 与被动层带【坦克被动】的九重齿轮主脑）施加【隐身】，普通均衡/主攻/速攻目标不施加【隐身】；且可使持有集中+隐身的 Boss P1 失去集中效果；
    /// 5) 新增岩系角色「磐岩·白羊」：开战【格挡强化-20】与【灵盾-30】，大招自身获得【灵盾-100】+【集中-横向】，正后方已阵亡时以 50% 最大生命值复生、存活时获得【灵盾-20】。
    /// </summary>
    [TestFixture]
    public sealed class T42BossTuningHealReductionAndGeoHeroesTests
    {
        private static string CharactersDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Characters");
        private static string KeywordsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Keywords");
        private static string BossRoomPath => Path.Combine(
            Application.dataPath, "Resources", "Data", "Rooms", "Boss", "ROOM_BOSS_S3_九重齿轮主脑.json");

        private sealed class DeterministicNoProcRandom : IRandomSource
        {
            public int NextInclusive(int minInclusive, int maxInclusive) => minInclusive;
            public double NextDouble() => 0.999999;
        }

        private static CharacterBase LoadCharacterFromDisk(
            string unitId,
            TeamSide teamSide,
            int slotIndex,
            IRandomSource random,
            double? blockRateOverride = null)
        {
            string path = Path.Combine(CharactersDirectory, unitId + ".json");
            Assert.IsTrue(File.Exists(path), "Missing character JSON: " + path);
            string json = File.ReadAllText(path);
            CharacterProfileDto dto = CharacterDatabaseJsonLoader.ParseProfileDto(json, unitId + ".json");
            CharacterDefinition def = dto.ToCharacterDefinition();
            CharacterProfile profile = def.ToCharacterProfile();

            return new CharacterBase(
                roleType: def.RoleType,
                teamSide: teamSide,
                slotIndex: slotIndex,
                randomSource: random,
                instanceId: def.UnitId,
                maxHpOverride: def.MaxHp,
                attackOverride: def.Attack,
                defenseOverride: def.Defense,
                speedOverride: def.Speed,
                profile: profile,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: blockRateOverride ?? def.BlockRate,
                pierceRate: 0.0,
                maxUltimatePointsOverride: def.MaxUltimatePoints);
        }

        private static bool HasPointLoss2Event(BattlePipeline pipeline, string targetId)
        {
            return pipeline.CombatEvents.Any(
                e => e.TargetId == targetId && e.TriggerTags.Contains("点数降低-2"));
        }

        private static BattlePipeline RunMoJieUltimateScenario(
            IRandomSource random,
            CharacterBase moJie,
            ICharacterBase[] allies,
            ICharacterBase[] enemies,
            Action<BattlePipeline> beforeStep = null)
        {
            var pipeline = new BattlePipeline(
                GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: random,
                ultimateHook: null,
                enableAutoUltimate: true);
            pipeline.SetElementReactionsEnabled(false);
            pipeline.Initialize(allies, enemies);
            beforeStep?.Invoke(pipeline);
            moJie.GainUltimatePoints(moJie.MaxUltimatePoints - moJie.CurrentUltimatePoints);
            pipeline.StepRound();
            return pipeline;
        }

        [Test]
        public void T42_01_Boss_TwoDeathRevive50_Restores450From900_AndPreservesP1P2P3Transitions()
        {
            var random = new DeterministicNoProcRandom();
            CharacterBase boss = LoadCharacterFromDisk("BOSS_九重齿轮主脑", TeamSide.Enemy, 5, random, blockRateOverride: 0.0);
            StringAssert.Contains("死亡复生-50", boss.Profile.PassivePersistentLayer);
            StringAssert.DoesNotContain("死亡复生-100", boss.Profile.PassivePersistentLayer);

            RoomDefinition bossRoom = RoomDatabaseJsonLoader.ParseRoomDefinition(
                File.ReadAllText(BossRoomPath),
                "ROOM_BOSS_S3_九重齿轮主脑.json");

            // 仅注册开战生命提升-50（600 -> 900）以精确观测 900 -> 450 -> 450
            var openingFortifyOnly = bossRoom.CombatPayload.Rules
                .Where(r => r.RuleId == "RULE_OVERMIND_OPENING_FORTIFY")
                .ToList();

            var hookBus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RoomRuleDispatcher();
            dispatcher.RegisterRules(hookBus, openingFortifyOnly);

            var striker = new CharacterBase(
                RoleType.DPS,
                TeamSide.Player,
                1,
                random,
                "P_STRIKER_T42",
                maxHpOverride: 9999,
                attackOverride: 3000,
                defenseOverride: 0,
                speedOverride: 30,
                critRate: 0.0,
                critResist: 0.0,
                blockRate: 0.0,
                pierceRate: 1.0);

            var pipeline = new BattlePipeline(
                GameConfig.Default,
                randomSource: random,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null);
            pipeline.SetEffectHookBus(hookBus);
            pipeline.Initialize(new ICharacterBase[] { striker }, new ICharacterBase[] { boss });

            Assert.AreEqual(900, boss.MaxHp, "开战【生命提升-50】后 Boss 最大生命值应为 900。");
            Assert.AreEqual(900, boss.CurrentHp);
            Assert.AreEqual(2, boss.DeathReviveStacks);
            Assert.AreEqual(1, pipeline.PassiveRuntime.GetOvermindBossPhase(boss));
            Assert.AreEqual(FocusMode.All, boss.FocusMode);

            // Round 1：第 1 次致死触发【死亡复生-50】-> 恢复至 450 HP，切入 P2（清除集中 + 战役激增-100）
            pipeline.StepRound();
            Assert.AreEqual(2, pipeline.PassiveRuntime.GetOvermindBossPhase(boss));
            Assert.AreEqual(1, boss.DeathReviveStacks);
            Assert.AreEqual(450, boss.CurrentHp, "第 1 次【死亡复生-50】应恢复至 900 * 50% = 450 HP。");
            Assert.AreEqual(FocusMode.None, boss.FocusMode);
            Assert.IsTrue(
                pipeline.CombatEvents.Any(e => e.TargetId == "BOSS_九重齿轮主脑" && e.TriggerTags.Contains("死亡复生-50")),
                "事件流应记录【死亡复生-50】。");

            // Round 2：第 2 次致死触发【死亡复生-50】-> 恢复至 450 HP，切入 P3
            pipeline.StepRound();
            Assert.AreEqual(3, pipeline.PassiveRuntime.GetOvermindBossPhase(boss));
            Assert.AreEqual(0, boss.DeathReviveStacks);
            Assert.AreEqual(450, boss.CurrentHp, "第 2 次【死亡复生-50】应恢复至 900 * 50% = 450 HP。");

            // Round 3：第 3 次致死，正式阵亡
            pipeline.StepRound();
            Assert.IsFalse(boss.IsAlive);
            Assert.AreEqual(BattleOutcome.PlayerWin, pipeline.Outcome);
        }

        [Test]
        public void T42_02_GearSynergyAndCoordination_CountOnlyNonBossAliveGears_ZeroWhenOnlyBossRemains()
        {
            var random = new DeterministicNoProcRandom();
            RoomDefinition bossRoom = RoomDatabaseJsonLoader.ParseRoomDefinition(
                File.ReadAllText(BossRoomPath),
                "ROOM_BOSS_S3_九重齿轮主脑.json");

            // 校验房间规则描述已更新为非 Boss 存活齿轮口径
            CombatRoomRuleDefinition synergyRule = bossRoom.CombatPayload.Rules.First(r => r.RuleId == "RULE_OVERMIND_GEAR_SYNERGY");
            CombatRoomRuleDefinition coordRule = bossRoom.CombatPayload.Rules.First(r => r.RuleId == "RULE_OVERMIND_GEAR_COORDINATION");
            StringAssert.Contains("非 Boss 齿轮", synergyRule.Description);
            StringAssert.Contains("非 Boss 齿轮", coordRule.Description);

            var g1 = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, random, "G1", 100, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var g2 = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 2, random, "G2", 100, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var g3 = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 3, random, "G3", 100, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var boss = new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 5, random, "TEST_OVERMIND_BOSS", 600, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            boss.SetBossTrait(true);

            var p1 = new CharacterBase(RoleType.DPS, TeamSide.Player, 1, random, "P1", 9999, 1000, 0, 30, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 1.0);

            var hookBus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RoomRuleDispatcher();
            dispatcher.RegisterRules(hookBus, bossRoom.CombatPayload.Rules);

            var pipeline = new BattlePipeline(GameConfig.Default, randomSource: random, targetSelector: null, damageCalculator: null, buffHook: null, effectResolver: null);
            pipeline.SetEffectHookBus(hookBus);
            pipeline.Initialize(new ICharacterBase[] { p1 }, new ICharacterBase[] { g1, g2, g3, boss });

            // 开战 3 枚非 Boss 齿轮 + 1 名 Boss -> 齿轮协力仅计 3 枚齿轮 = 15%（而非 4 敌 = 20%）
            Assert.AreEqual(0.15, g1.DynamicDamageUpRate, 1e-9, "3 枚非 Boss 存活齿轮应提供 15% 齿轮协力增伤。");
            Assert.AreEqual(0.15, boss.DynamicDamageUpRate, 1e-9, "Boss 自身不计入齿轮协力计数，增伤应为 15%。");

            // Round 1 开始：齿轮相生按 3 枚非 Boss 齿轮计算 = 灵盾-15（Boss MaxHp 900 -> 135 盾，而非 20% = 180 盾）
            // 同时 P1 击杀前排 G1 -> 剩余 2 枚非 Boss 齿轮 -> 齿轮协力衰减至 10%
            pipeline.StepRound();
            Assert.IsFalse(g1.IsAlive);
            Assert.AreEqual(135, boss.CurrentShield, "3 枚非 Boss 存活齿轮触发【齿轮相生】应为 Boss(MaxHp=900) 提供 15% = 135 灵盾。");
            Assert.AreEqual(0.10, boss.DynamicDamageUpRate, 1e-9, "击杀 1 枚齿轮后仅剩 2 枚非 Boss 齿轮，齿轮协力应衰减至 10%。");

            // 清光其余 2 枚齿轮，仅剩 Boss 1 人
            g2.TakeDamage(99999);
            g3.TakeDamage(99999);
            boss.ClearShield();

            // 下一个大回合开始（OnFullRoundStart）：非 Boss 存活齿轮为 0 -> 齿轮协力归 0 且齿轮相生不再送盾
            pipeline.StepRound();
            Assert.AreEqual(0.0, boss.DynamicDamageUpRate, 1e-9, "仅剩 Boss 时【齿轮协力】必须归 0。");
            Assert.AreEqual(0, boss.CurrentShield, "仅剩 Boss 时【齿轮相生】必须为 0，不再白送灵盾。");
        }

        [Test]
        public void T42_03_HealReductionKeyword_CatalogDiskAuditor_AndReducesSupplyAndRegenClampedTo100()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();
            Assert.AreEqual(69, catalog.Count);
            Assert.AreEqual(69, KeywordCatalog.Default.Count);
            Assert.IsTrue(catalog.TryGetById(KeywordEffectIds.HealReduction, out KeywordDefinition def));
            Assert.AreEqual("疗愈衰减", def.DisplayName);
            Assert.AreEqual(KeywordCategory.Control, def.Category);
            Assert.IsTrue(def.IsStackable);
            Assert.IsTrue(CharacterKeywordAuditor.Default.IsImplementedKeyword(KeywordEffectIds.HealReduction));

            KeywordCatalog diskKeywords = KeywordDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                KeywordsDirectory,
                out IReadOnlyList<string> warnings);
            Assert.AreEqual(0, warnings.Count);
            Assert.AreEqual(69, diskKeywords.Count);
            Assert.IsTrue(diskKeywords.TryGetById("kw_heal_reduction", out KeywordDefinition diskDef));
            Assert.AreEqual("疗愈衰减", diskDef.DisplayName);

            var random = new DeterministicNoProcRandom();
            var unit = new CharacterBase(RoleType.Tank, TeamSide.Player, 1, random, "HEAL_TEST", 200, 10, 0, 10);
            unit.TakeDamage(150); // 200 -> 50
            Assert.AreEqual(50, unit.CurrentHp);

            // 施加【疗愈衰减-30】：生命补给 100 -> 70；生命恢复 20% (raw 40) -> 28
            double delta1 = unit.ApplyHealReductionPercent(30);
            Assert.AreEqual(0.30, delta1, 1e-9);
            Assert.AreEqual(0.30, unit.HealReductionRate, 1e-9);

            int supplyHealed = unit.Heal(100);
            Assert.AreEqual(70, supplyHealed, "【疗愈衰减-30】下【生命补给-100】应恢复 70 点。");
            Assert.AreEqual(120, unit.CurrentHp);

            int regenHealed = unit.HealByMaxHpPercent(0.20);
            Assert.AreEqual(28, regenHealed, "【疗愈衰减-30】下 MaxHp=200 的【生命恢复-20】应恢复 28 点。");
            Assert.AreEqual(148, unit.CurrentHp);

            // 叠加上限钳制 100%：再加 50% + 60% -> 钳制为 1.0，治疗归 0 且绝不扣血
            unit.ApplyHealReductionPercent(50);
            unit.ApplyHealReductionPercent(60);
            Assert.AreEqual(1.0, unit.HealReductionRate, 1e-9);

            int zeroSupply = unit.Heal(100);
            int zeroRegen = unit.HealByMaxHpPercent(0.50);
            Assert.AreEqual(0, zeroSupply);
            Assert.AreEqual(0, zeroRegen);
            Assert.AreEqual(148, unit.CurrentHp, "100% 疗愈衰减应将治疗减至 0，且不会扣血。");
        }

        [Test]
        public void T42_04_PanYanMoJie_Ultimate_AlwaysDrainsPrimaryTarget_AndStealthsOnlyTankPassiveTarget()
        {
            var random = new DeterministicNoProcRandom();
            CharacterBase metaMoJie = LoadCharacterFromDisk("星灵_磐岩摩羯", TeamSide.Player, 1, random, blockRateOverride: 0.0);

            // 1) 档案与目录同步 + 审计器零错误
            Assert.AreEqual("磐岩·摩羯", metaMoJie.Profile.DisplayName);
            Assert.AreEqual("断律隐峰", metaMoJie.Profile.Title);
            Assert.AreEqual(RarityTier.TwoStar, metaMoJie.Profile.Rarity);
            Assert.AreEqual(RoleType.Balanced, metaMoJie.RoleType);
            Assert.AreEqual(ElementType.Geo, metaMoJie.Element);
            Assert.AreEqual(146, metaMoJie.MaxHp);
            Assert.AreEqual(23, metaMoJie.Attack);
            Assert.AreEqual(13, metaMoJie.Defense);
            Assert.AreEqual(13, metaMoJie.Speed);
            Assert.AreEqual(1.1, metaMoJie.Profile.BasicAttackMultiplier, 1e-9);
            Assert.AreEqual(1.5, metaMoJie.Profile.UltimateMultiplier, 1e-9);
            Assert.IsTrue(CharacterTemplateCatalog.Default.TryGetDefinition("星灵_磐岩摩羯", out _));
            CharacterKeywordAuditReport auditReport = CharacterKeywordAuditor.Default.AuditProfile(metaMoJie.InstanceId, metaMoJie.Profile);
            Assert.IsFalse(auditReport.HasErrors, auditReport.FormatSummary());

            // 2) 场景 A：主目标为存活 Tank（槽1，主目标），后排 DPS（槽4）非主目标
            CharacterBase moJieTank = LoadCharacterFromDisk("星灵_磐岩摩羯", TeamSide.Player, 1, random, blockRateOverride: 0.0);
            var enemyTank = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, random, "E_TANK", 500, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var enemyDpsBehind = new CharacterBase(RoleType.DPS, TeamSide.Enemy, 4, random, "E_DPS_BEHIND", 500, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

            BattlePipeline pipelineTank = RunMoJieUltimateScenario(
                random,
                moJieTank,
                new ICharacterBase[] { moJieTank },
                new ICharacterBase[] { enemyTank, enemyDpsBehind },
                beforeStep: p =>
                {
                    Assert.AreEqual(0.20, moJieTank.PierceRate, 1e-9, "磐岩·摩羯开战应激活【破击提升-20】。");
                    Assert.AreEqual(2, moJieTank.CurrentUltimatePoints, "磐岩·摩羯开战应激活【点数获取-2】。");
                });

            Assert.IsTrue(enemyTank.IsStealthed, "RoleType=Tank 的主目标应获得【隐身】。");
            Assert.IsTrue(HasPointLoss2Event(pipelineTank, "E_TANK"), "主目标 Tank 应获得【点数降低-2】。");
            Assert.IsFalse(enemyDpsBehind.IsStealthed, "非主目标 DPS 不应被误施加【隐身】。");
            Assert.IsFalse(HasPointLoss2Event(pipelineTank, "E_DPS_BEHIND"), "非主目标 DPS 不应被误施加【点数降低-2】。");

            // 3) 场景 B：主目标为 Boss P1（RoleType=Balanced，但被动层含【坦克被动】）+ 未隐身 DPS 队友
            CharacterBase moJieBoss = LoadCharacterFromDisk("星灵_磐岩摩羯", TeamSide.Player, 1, random, blockRateOverride: 0.0);
            CharacterBase bossP1 = LoadCharacterFromDisk("BOSS_九重齿轮主脑", TeamSide.Enemy, 1, random, blockRateOverride: 0.0);
            var enemyDps = new CharacterBase(RoleType.DPS, TeamSide.Enemy, 4, random, "E_DPS", 500, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            // 我方槽2（后出手）用于验证 Boss P1 隐身后不再被索敌/集中接管
            var followUpAttacker = new CharacterBase(RoleType.DPS, TeamSide.Player, 2, random, "P_FOLLOW", 500, 50, 0, 100, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

            BattlePipeline pipelineBoss = RunMoJieUltimateScenario(
                random,
                moJieBoss,
                new ICharacterBase[] { moJieBoss, followUpAttacker },
                new ICharacterBase[] { bossP1, enemyDps },
                beforeStep: p =>
                {
                    Assert.AreEqual(FocusMode.All, bossP1.FocusMode, "Boss P1 开战应持有【集中-全体】。");
                    Assert.AreEqual(RoleType.Balanced, bossP1.RoleType);
                    StringAssert.Contains("【坦克被动】", bossP1.Profile.PassiveRoleLayer, "九重齿轮主脑被动层应含【坦克被动】。");
                });

            Assert.IsTrue(bossP1.IsStealthed, "被动层含【坦克被动】的 Boss P1 主目标应获得【隐身】。");
            Assert.IsTrue(HasPointLoss2Event(pipelineBoss, "BOSS_九重齿轮主脑"), "Boss P1 主目标应获得【点数降低-2】。");
            Assert.IsFalse(enemyDps.IsStealthed, "非主目标 DPS 不应被误施加【隐身】。");
            Assert.IsFalse(HasPointLoss2Event(pipelineBoss, "E_DPS"), "非主目标 DPS 不应被误施加【点数降低-2】。");
            Assert.AreEqual(FocusMode.All, bossP1.FocusMode, "【隐身】不应清除 Boss P1 自身的【集中-全体】状态。");

            var followHit = pipelineBoss.ActionLog.First(r => r.RoundIndex == 1 && r.ActorId == "P_FOLLOW");
            Assert.AreEqual("E_DPS", followHit.TargetId, "Boss P1 获得【隐身】后无法被索敌/集中接管，攻击应直接命中未隐身的 E_DPS。");

            // 4) 场景 C：主目标为 DPS -> 仅【点数降低-2】，不施加【隐身】
            CharacterBase moJieDps = LoadCharacterFromDisk("星灵_磐岩摩羯", TeamSide.Player, 1, random, blockRateOverride: 0.0);
            var enemyDpsPrimary = new CharacterBase(RoleType.DPS, TeamSide.Enemy, 1, random, "E_DPS_PRIMARY", 500, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            BattlePipeline pipelineDps = RunMoJieUltimateScenario(
                random,
                moJieDps,
                new ICharacterBase[] { moJieDps },
                new ICharacterBase[] { enemyDpsPrimary });
            Assert.IsFalse(enemyDpsPrimary.IsStealthed, "主攻（DPS）主目标不应获得【隐身】。");
            Assert.IsTrue(HasPointLoss2Event(pipelineDps, "E_DPS_PRIMARY"), "主攻（DPS）主目标仍应无条件获得【点数降低-2】。");

            // 5) 场景 D：主目标为 Speedster -> 仅【点数降低-2】，不施加【隐身】
            CharacterBase moJieSpeedster = LoadCharacterFromDisk("星灵_磐岩摩羯", TeamSide.Player, 1, random, blockRateOverride: 0.0);
            var enemySpeedster = new CharacterBase(RoleType.Speedster, TeamSide.Enemy, 1, random, "E_SPD_PRIMARY", 500, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            BattlePipeline pipelineSpeedster = RunMoJieUltimateScenario(
                random,
                moJieSpeedster,
                new ICharacterBase[] { moJieSpeedster },
                new ICharacterBase[] { enemySpeedster });
            Assert.IsFalse(enemySpeedster.IsStealthed, "速攻（Speedster）主目标不应获得【隐身】。");
            Assert.IsTrue(HasPointLoss2Event(pipelineSpeedster, "E_SPD_PRIMARY"), "速攻（Speedster）主目标仍应无条件获得【点数降低-2】。");

            // 6) 场景 E：主目标为普通均衡（沧澜·水瓶，RoleType=Balanced，【均衡被动】）-> 仅【点数降低-2】，不施加【隐身】
            CharacterBase moJieBalanced = LoadCharacterFromDisk("星灵_磐岩摩羯", TeamSide.Player, 1, random, blockRateOverride: 0.0);
            CharacterBase normalBalanced = LoadCharacterFromDisk("星灵_沧澜水瓶", TeamSide.Enemy, 1, random, blockRateOverride: 0.0);
            Assert.AreEqual(RoleType.Balanced, normalBalanced.RoleType);
            StringAssert.Contains("【均衡被动】", normalBalanced.Profile.PassiveRoleLayer);
            StringAssert.DoesNotContain("【坦克被动】", normalBalanced.Profile.PassiveRoleLayer);
            BattlePipeline pipelineBalanced = RunMoJieUltimateScenario(
                random,
                moJieBalanced,
                new ICharacterBase[] { moJieBalanced },
                new ICharacterBase[] { normalBalanced });
            Assert.IsFalse(normalBalanced.IsStealthed, "普通均衡（无【坦克被动】）主目标不应获得【隐身】。");
            Assert.IsTrue(HasPointLoss2Event(pipelineBalanced, "星灵_沧澜水瓶"), "普通均衡主目标仍应无条件获得【点数降低-2】。");
        }

        [Test]
        public void T42_05_PanYanBaiYang_Ultimate_SelfShieldHorizontalFocus_AndBehindAllyReviveOrShield()
        {
            var random = new DeterministicNoProcRandom();
            CharacterBase baiYang = LoadCharacterFromDisk("星灵_磐岩白羊", TeamSide.Player, 1, random);

            // 1) 档案与目录同步 + 审计器零错误
            Assert.AreEqual("磐岩·白羊", baiYang.Profile.DisplayName);
            Assert.AreEqual("牧星庇佑", baiYang.Profile.Title);
            Assert.AreEqual(RarityTier.ThreeStar, baiYang.Profile.Rarity);
            Assert.AreEqual(RoleType.Tank, baiYang.RoleType);
            Assert.AreEqual(ElementType.Geo, baiYang.Element);
            Assert.AreEqual(192, baiYang.MaxHp);
            Assert.AreEqual(21, baiYang.Attack);
            Assert.AreEqual(17, baiYang.Defense);
            Assert.AreEqual(9, baiYang.Speed);
            Assert.AreEqual(1.0, baiYang.Profile.BasicAttackMultiplier, 1e-9);
            Assert.AreEqual(1.2, baiYang.Profile.UltimateMultiplier, 1e-9);
            Assert.IsTrue(CharacterTemplateCatalog.Default.TryGetDefinition("星灵_磐岩白羊", out _));
            CharacterKeywordAuditReport auditReport = CharacterKeywordAuditor.Default.AuditProfile(baiYang.InstanceId, baiYang.Profile);
            Assert.IsFalse(auditReport.HasErrors, auditReport.FormatSummary());

            // 2) 场景 A：正后方友方（槽 4，同横排 Row=0，下一列 Col=1）存活 -> 获得【灵盾-20】
            var behindAlive = new CharacterBase(RoleType.DPS, TeamSide.Player, 4, random, "ALLY_BEHIND_ALIVE", 100, 10, 5, 1, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var dummyEnemy = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, random, "E_DUMMY_A", 500, 1, 0, 1, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

            var pipelineA = new BattlePipeline(
                GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: random,
                ultimateHook: null,
                enableAutoUltimate: true);
            pipelineA.SetElementReactionsEnabled(false);
            pipelineA.Initialize(new ICharacterBase[] { baiYang, behindAlive }, new ICharacterBase[] { dummyEnemy });

            // 开战被动：格挡强化-20（坦克默认 0.25 -> 0.45）+ 灵盾-30（Round(192 * 0.30) = 58）
            Assert.AreEqual(0.45, baiYang.BlockRate, 1e-9, "磐岩·白羊开战应激活【格挡强化-20】（0.25 -> 0.45）。");
            Assert.AreEqual(58, baiYang.CurrentShield, "磐岩·白羊开战应获得【灵盾-30】（58 点）。");

            baiYang.ClearShield();
            baiYang.GainUltimatePoints(baiYang.MaxUltimatePoints);
            pipelineA.StepRound();

            Assert.AreEqual(FocusMode.Horizontal, baiYang.FocusMode, "磐岩·白羊大招应赋予自身【集中-横向】。");
            // 自身灵盾-100（192），受 dummyEnemy 1 点普攻（防御 17 减为 0 伤害）仍为 192
            Assert.AreEqual(192, baiYang.CurrentShield, "磐岩·白羊大招应赋予自身【灵盾-100】（192 点）。");
            Assert.AreEqual(20, behindAlive.CurrentShield, "正后方存活友方（MaxHp=100）应获得【灵盾-20】（20 点）。");

            // 3) 场景 B：正后方友方已阵亡 -> 以 50% 最大生命值复生
            CharacterBase baiYangB = LoadCharacterFromDisk("星灵_磐岩白羊", TeamSide.Player, 1, random);
            var behindDead = new CharacterBase(RoleType.DPS, TeamSide.Player, 4, random, "ALLY_BEHIND_DEAD", 121, 10, 5, 1, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var dummyEnemyB = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, random, "E_DUMMY_B", 500, 1, 0, 1, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

            var pipelineB = new BattlePipeline(
                GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: random,
                ultimateHook: null,
                enableAutoUltimate: true);
            pipelineB.SetElementReactionsEnabled(false);
            pipelineB.Initialize(new ICharacterBase[] { baiYangB, behindDead }, new ICharacterBase[] { dummyEnemyB });

            behindDead.TakeDamage(9999);
            Assert.IsFalse(behindDead.IsAlive);

            baiYangB.GainUltimatePoints(baiYangB.MaxUltimatePoints);
            pipelineB.StepRound();

            Assert.IsTrue(behindDead.IsAlive, "正后方已阵亡友方应被【牧星庇佑】复生。");
            Assert.AreEqual(61, behindDead.CurrentHp, "MaxHp=121 的阵亡友方复生后血量应为 Round(121 * 0.50) = 61。");
        }
    }
}
