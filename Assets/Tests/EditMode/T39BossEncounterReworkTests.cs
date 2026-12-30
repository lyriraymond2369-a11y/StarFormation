using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Effects;
using StarGrid.Core.Keywords;
using StarGrid.Core.Rooms;
using StarGrid.Core.Stage;
using StarGrid.UI;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T39 EditMode 验收测试：
    /// 1) 【回合获取】【boss特性】词条注册（总数 64 -> 66）与审计器接入；
    /// 2) 【回合获取-X】单人/多人按本轮原顺位轮流出击额外小回合及阵亡清零；
    /// 3) 【boss特性】开战付与【伤害提升-15】【连击-1】【群攻-1】；
    /// 4) Boss 房间 Buff：开战生命提升-50/受伤降低-15/格挡强化-30、【齿轮相生】按存活人数灵盾-5、【齿轮协力】按存活人数每敌伤害提升-5 并阵亡动态衰减、Boss 出手协战【连携】；
    /// 5) 九重齿轮主脑 2 层【死亡复生-50】依次切入 P1（集中-全体）> P2（清除集中 + 战役激增-100）> P3（每次造成伤害后 +伤害提升-15 & +战役激增-50）；
    /// 6) 3 只齿轮小怪大招：破碎齿轮令具有【boss特性】的存活友方获得【生命恢复-5】、生锈齿轮获得【灵盾-5】、完整齿轮以 targetPattern=AllEnemies 攻击敌方全体（已移除【连携储备】），无 Boss 存活时安全跳过。
    /// </summary>
    [TestFixture]
    public sealed class T39BossEncounterReworkTests
    {
        private static string CharactersDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Characters");
        private static string KeywordsDirectory => Path.Combine(Application.dataPath, "Resources", "Data", "Keywords");
        private static string BossRoomPath => Path.Combine(
            Application.dataPath, "Resources", "Data", "Rooms", "Boss", "ROOM_BOSS_S3_九重齿轮主脑.json");
        private static string BossPhaseProfilePath => Path.Combine(
            Application.dataPath, "Resources", "Data", "BossPhases", "BOSS_PROFILE_NINE_GEAR_OVERMIND.json");

        private sealed class ZeroRollRandomSource : IRandomSource
        {
            public int NextInclusive(int minInclusive, int maxInclusive) => minInclusive;
            public double NextDouble() => 0.999999; // 避免随机暴击/格挡/破击干扰确定性数值断言
        }

        private static CharacterBase LoadCharacterFromDisk(string unitId, TeamSide teamSide, int slotIndex, IRandomSource random)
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
                blockRate: 0.0,
                pierceRate: 0.0,
                maxUltimatePointsOverride: def.MaxUltimatePoints);
        }

        [Test]
        public void T39_01_KeywordCatalog_RegistersExtraTurnAndBossTrait_Total66_AndAuditorPasses()
        {
            KeywordCatalog catalog = KeywordCatalog.CreateDefault();
            Assert.AreEqual(70, catalog.Count);
            Assert.AreEqual(70, KeywordCatalog.Default.Count);

            Assert.IsTrue(catalog.TryGetById(KeywordEffectIds.ExtraTurn, out KeywordDefinition extraTurn));
            Assert.AreEqual("回合获取", extraTurn.DisplayName);
            Assert.IsTrue(extraTurn.IsStackable);

            Assert.IsTrue(catalog.TryGetById(KeywordEffectIds.BossTrait, out KeywordDefinition bossTrait));
            Assert.AreEqual("boss特性", bossTrait.DisplayName);
            Assert.IsFalse(bossTrait.IsStackable);

            Assert.IsTrue(CharacterKeywordAuditor.Default.IsImplementedKeyword(KeywordEffectIds.ExtraTurn));
            Assert.IsTrue(CharacterKeywordAuditor.Default.IsImplementedKeyword(KeywordEffectIds.BossTrait));

            KeywordCatalog diskKeywords = KeywordDatabaseJsonLoader.LoadFromDirectoryWithDiagnostics(
                KeywordsDirectory,
                out IReadOnlyList<string> warnings);
            Assert.AreEqual(0, warnings.Count);
            Assert.AreEqual(70, diskKeywords.Count);
            Assert.IsTrue(diskKeywords.TryGetById("kw_extra_turn", out _));
            Assert.IsTrue(diskKeywords.TryGetById("kw_boss_trait", out _));
        }

        [Test]
        public void T39_02_ExtraTurn_SingleAndMultiUnits_FollowOriginalRoundOrder_AndClearOnDeath()
        {
            var random = new ZeroRollRandomSource();

            // 场景 A：多人同时持有【回合获取】，按本轮原有行动顺序轮流出手（各扣 1 层直至归零）
            var p1 = new CharacterBase(RoleType.Balanced, TeamSide.Player, 1, random, "P1", 1000, 20, 0, 20, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var e1 = new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 1, random, "E1", 1000, 20, 0, 10, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

            p1.AddExtraTurns(2);
            e1.AddExtraTurns(1);

            var pipeline = new BattlePipeline(GameConfig.Default, randomSource: random, targetSelector: null, damageCalculator: null, buffHook: null, effectResolver: null);
            pipeline.Initialize(new ICharacterBase[] { p1 }, new ICharacterBase[] { e1 });

            Assert.IsTrue(pipeline.StepRound());

            // 原顺位为 P1 -> E1；额外回合第 1 轮 P1 -> E1；额外回合第 2 轮 P1
            string[] actualActors = pipeline.ActionLog.Select(r => r.ActorId).ToArray();
            CollectionAssert.AreEqual(new[] { "P1", "E1", "P1", "E1", "P1" }, actualActors);
            Assert.AreEqual(0, p1.ExtraTurnStacks);
            Assert.AreEqual(0, e1.ExtraTurnStacks);

            // 场景 B：单位在回合内阵亡时，【回合获取】立即清零且不会在末尾出手
            var pKiller = new CharacterBase(RoleType.DPS, TeamSide.Player, 1, random, "P_KILLER", 1000, 500, 0, 25, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var eFragile = new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 1, random, "E_FRAGILE", 50, 10, 0, 10, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var eTank = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 2, random, "E_TANK", 1000, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

            eFragile.AddExtraTurns(2);
            Assert.AreEqual(2, eFragile.ExtraTurnStacks);

            var pipeline2 = new BattlePipeline(GameConfig.Default, randomSource: random, targetSelector: null, damageCalculator: null, buffHook: null, effectResolver: null);
            pipeline2.Initialize(new ICharacterBase[] { pKiller }, new ICharacterBase[] { eFragile, eTank });
            pipeline2.StepRound();

            Assert.IsFalse(eFragile.IsAlive);
            Assert.AreEqual(0, eFragile.ExtraTurnStacks);
            Assert.IsFalse(pipeline2.ActionLog.Any(r => r.ActorId == "E_FRAGILE"));
        }

        [Test]
        public void T39_03_BossTrait_GrantsDamageUp15_MultiHit1_AoeExtra1_AtBattleStart()
        {
            var random = new ZeroRollRandomSource();
            var boss = new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 1, random, "TEST_BOSS_TRAIT", 500, 40, 0, 20, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            boss.SetBossTrait(true);

            var p1 = new CharacterBase(RoleType.Tank, TeamSide.Player, 1, random, "P1", 500, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var p2 = new CharacterBase(RoleType.Tank, TeamSide.Player, 2, random, "P2", 500, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

            var pipeline = new BattlePipeline(GameConfig.Default, randomSource: random, targetSelector: null, damageCalculator: null, buffHook: null, effectResolver: null);
            pipeline.Initialize(new ICharacterBase[] { p1, p2 }, new ICharacterBase[] { boss });

            Assert.AreEqual(0.15, boss.DamageUpRate, 1e-9, "【boss特性】开战应获得【伤害提升-15】。");
            Assert.AreEqual(1, boss.BonusMultiHitCount, "【boss特性】开战应获得【连击-1】。");
            Assert.AreEqual(1, boss.BonusAoeExtraCount, "【boss特性】开战应获得【群攻-1】。");

            pipeline.StepRound();

            // Boss 先手出手：群攻-1 命中 P1 与 P2，连击-1 再对主目标 P1 追加 1 次攻击（共 3 次伤害记录）
            var bossActions = pipeline.ActionLog.Where(r => r.ActorId == "TEST_BOSS_TRAIT").ToList();
            Assert.AreEqual(3, bossActions.Count);
            Assert.AreEqual(2, bossActions.Count(r => r.TargetId == "P1"));
            Assert.AreEqual(1, bossActions.Count(r => r.TargetId == "P2"));
            // 伤害提升-15：40 * 1.15 = 46
            Assert.AreEqual(46, bossActions[0].ActualDamage);
        }

        [Test]
        public void T39_04_BossRoomBuffs_OpeningFortify_GearSynergyShield_AndDynamicGearCoordination()
        {
            var random = new ZeroRollRandomSource();
            string roomJson = File.ReadAllText(BossRoomPath);
            RoomDefinition bossRoom = RoomDatabaseJsonLoader.ParseRoomDefinitionWithDiagnostics(
                roomJson,
                out IReadOnlyList<string> loadWarnings,
                "ROOM_BOSS_S3_九重齿轮主脑.json");

            Assert.AreEqual(4, bossRoom.CombatPayload.EnemySlots.Count);
            Assert.AreEqual("S3_破碎的齿轮", bossRoom.CombatPayload.EnemySlots[0].EnemyUnitId);
            Assert.AreEqual(0, bossRoom.CombatPayload.EnemySlots[0].SlotIndex);
            Assert.AreEqual("S3_生锈的齿轮", bossRoom.CombatPayload.EnemySlots[1].EnemyUnitId);
            Assert.AreEqual(1, bossRoom.CombatPayload.EnemySlots[1].SlotIndex);
            Assert.AreEqual("S3_完整的齿轮", bossRoom.CombatPayload.EnemySlots[2].EnemyUnitId);
            Assert.AreEqual(2, bossRoom.CombatPayload.EnemySlots[2].SlotIndex);
            Assert.AreEqual("BOSS_九重齿轮主脑", bossRoom.CombatPayload.EnemySlots[3].EnemyUnitId);
            Assert.AreEqual(4, bossRoom.CombatPayload.EnemySlots[3].SlotIndex);
            Assert.IsFalse(loadWarnings.Any(w => w.Contains("齿轮共鸣")));

            // 使用独立测试敌方单位验证房间规则的精确数值，避免 Boss 集中转移干扰单杀测试
            var e1 = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, random, "E1", 100, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0.10, pierceRate: 0);
            var e2 = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 2, random, "E2", 100, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0.10, pierceRate: 0);
            var e3 = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 3, random, "E3", 100, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0.10, pierceRate: 0);
            var e4 = new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 5, random, "E4", 200, 10, 0, 5, critRate: 0, critResist: 0, blockRate: 0.10, pierceRate: 0);
            var p1 = new CharacterBase(RoleType.DPS, TeamSide.Player, 1, random, "P1", 5000, 1000, 0, 30, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 1.0);

            var hookBus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RoomRuleDispatcher();
            dispatcher.RegisterRules(hookBus, bossRoom.CombatPayload.Rules);

            var pipeline = new BattlePipeline(GameConfig.Default, randomSource: random, targetSelector: null, damageCalculator: null, buffHook: null, effectResolver: null);
            pipeline.SetEffectHookBus(hookBus);
            pipeline.Initialize(new ICharacterBase[] { p1 }, new ICharacterBase[] { e1, e2, e3, e4 });

            // 1) 开战（OnBattleStart）：生命提升-50 / 受伤降低-15 / 格挡强化-30
            Assert.AreEqual(150, e1.MaxHp);
            Assert.AreEqual(150, e1.CurrentHp);
            Assert.AreEqual(300, e4.MaxHp);
            Assert.AreEqual(0.15, e1.DamageTakenDownRate, 1e-9);
            Assert.AreEqual(0.40, e1.BlockRate, 1e-9);

            // 2) 【齿轮协力】开战 4 名存活敌人 -> 4 * 5% = 20%
            Assert.AreEqual(0.20, e1.DynamicDamageUpRate, 1e-9);
            Assert.AreEqual(0.20, e4.DynamicDamageUpRate, 1e-9);

            // 第 1 大回合开始（OnFullRoundStart）：【齿轮相生】4 存活敌人 -> 每人【灵盾-20】（e2 MaxHp 150 -> 30 盾，e4 MaxHp 300 -> 60 盾）
            // 且 P1 高攻秒杀前排 E1 后，存活敌人减为 3 -> 【齿轮协力】动态衰减至 3 * 5% = 15%
            pipeline.StepRound();

            Assert.IsFalse(e1.IsAlive, "P1 应击杀 E1 以触发减员衰减。");
            // T73: 开战 RULE_OVERMIND_GEAR_PLATING 为前排 E2(MaxHp=150) 赋予【灵盾-15】(23) + 回合1【齿轮相生】灵盾-20(30) = 53
            Assert.AreEqual(53, e2.CurrentShield, "前排 E2(MaxHp=150) 应累计开战【齿轮镀层】23 点灵盾与回合 1【齿轮相生】30 点灵盾（共 53）。");
            Assert.AreEqual(60, e4.CurrentShield, "4 存活敌人触发【齿轮相生】应为 E4(MaxHp=300) 赋予 20% = 60 点灵盾。");
            Assert.AreEqual(0.15, e2.DynamicDamageUpRate, 1e-9, "减员至 3 名存活敌人后，【齿轮协力】应自动衰减为 15%。");
            Assert.AreEqual(0.15, e4.DynamicDamageUpRate, 1e-9);
            Assert.AreEqual(0.0, e1.DynamicDamageUpRate, 1e-9, "阵亡单位动态伤害提升应归零。");
        }

        [Test]
        public void T39_05_BossRoomBuff_BossAssist_TriggersAssistOnSurvivingMinion_AndSkipsWhenAlone()
        {
            var random = new ZeroRollRandomSource();
            string roomJson = File.ReadAllText(BossRoomPath);
            RoomDefinition bossRoom = RoomDatabaseJsonLoader.ParseRoomDefinition(roomJson, "ROOM_BOSS_S3_九重齿轮主脑.json");

            var boss = new CharacterBase(RoleType.Balanced, TeamSide.Enemy, 5, random, "BOSS_ASSIST_TEST", 1000, 30, 10, 20, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            boss.SetBossTrait(true);
            var minionA = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, random, "MINION_A", 500, 15, 5, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var minionB = new CharacterBase(RoleType.Tank, TeamSide.Enemy, 2, random, "MINION_B", 500, 15, 5, 5, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var player = new CharacterBase(RoleType.Tank, TeamSide.Player, 1, random, "P_TANK", 5000, 10, 5, 10, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

            var hookBus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RoomRuleDispatcher();
            dispatcher.RegisterRules(hookBus, bossRoom.CombatPayload.Rules);

            var pipeline = new BattlePipeline(GameConfig.Default, randomSource: random, targetSelector: null, damageCalculator: null, buffHook: null, effectResolver: null);
            pipeline.SetEffectHookBus(hookBus);
            pipeline.Initialize(new ICharacterBase[] { player }, new ICharacterBase[] { minionA, minionB, boss });

            pipeline.StepRound();
            var assistRecordsR1 = pipeline.ActionLog
                .Where(r => r.RoundIndex == 1 && r.TriggerTags.Contains("连携"))
                .ToList();
            Assert.AreEqual(1, assistRecordsR1.Count, "Boss 第 1 回合出手后应触发 1 名存活小怪【连携】。");
            Assert.AreEqual("MINION_A", assistRecordsR1[0].ActorId);

            pipeline.StepRound();
            var assistRecordsR2 = pipeline.ActionLog
                .Where(r => r.RoundIndex == 2 && r.TriggerTags.Contains("连携"))
                .ToList();
            Assert.AreEqual(1, assistRecordsR2.Count, "Boss 第 2 回合出手后应轮转触发下一名存活小怪【连携】。");
            Assert.AreEqual("MINION_B", assistRecordsR2[0].ActorId);

            // 仅剩 Boss 存活时安全跳过，不触发自身连携也不报错
            minionA.TakeDamage(99999);
            minionB.TakeDamage(99999);
            pipeline.StepRound();
            var assistRecordsR3 = pipeline.ActionLog
                .Where(r => r.RoundIndex == 3 && r.TriggerTags.Contains("连携"))
                .ToList();
            Assert.AreEqual(0, assistRecordsR3.Count);
        }

        [Test]
        public void T39_06_OvermindBoss_TwoDeathRevives_TransitionsP1ToP2ToP3_WithExactEffects()
        {
            var random = new ZeroRollRandomSource();
            CharacterBase boss = LoadCharacterFromDisk("BOSS_九重齿轮主脑", TeamSide.Enemy, 5, random);

            // 校验 Boss 四维与技能名保持不变
            Assert.AreEqual(600, boss.MaxHp);
            Assert.AreEqual(34, boss.Attack);
            Assert.AreEqual(12, boss.Defense);
            Assert.AreEqual(15, boss.Speed);
            Assert.AreEqual("主脑射线", boss.Profile.BasicAttackName);
            Assert.AreEqual("九重星枢过载", boss.Profile.UltimateName);
            Assert.AreEqual("【坦克被动】【boss特性】", boss.Profile.PassiveRoleLayer);

            // 验证 BossPhaseProfile JSON 配置档按复生次数切阶段
            BossPhaseProfileDefinition phaseProfile = BossPhaseDatabaseJsonLoader.ParseBossPhaseProfile(
                File.ReadAllText(BossPhaseProfilePath),
                "BOSS_PROFILE_NINE_GEAR_OVERMIND.json");
            Assert.AreEqual(BossPhaseTransitionMode.DeathReviveCount, phaseProfile.PhaseConfig.TransitionMode);

            // 构造极高攻击我方单位以精确逐次触发 Boss 2 次死亡复生（Boss MaxHp 600，攻击需确保单次击穿）
            var pStriker = new CharacterBase(RoleType.DPS, TeamSide.Player, 1, random, "P_STRIKER", 5000, 1000, 0, 30, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

            var pipeline = new BattlePipeline(GameConfig.Default, randomSource: random, targetSelector: null, damageCalculator: null, buffHook: null, effectResolver: null);
            pipeline.Initialize(new ICharacterBase[] { pStriker }, new ICharacterBase[] { boss });

            // 阶段一初始状态：2 层【死亡复生-50】 + 【集中-全体】 + 【boss特性】
            Assert.AreEqual(1, pipeline.PassiveRuntime.GetOvermindBossPhase(boss));
            Assert.AreEqual(2, boss.DeathReviveStacks);
            Assert.AreEqual(FocusMode.All, boss.FocusMode);
            Assert.IsTrue(boss.HasBossTrait);
            Assert.AreEqual(0.15, boss.DamageUpRate, 1e-9);

            // Round 1：P_STRIKER 先手一击致死 -> Boss 第 1 次死亡复生切入 P2（清除【集中-全体】，获得【战役激增-100】）
            // 紧接着 Boss 在 Round 1 出手消耗【战役激增-100】
            pipeline.StepRound();
            Assert.AreEqual(2, pipeline.PassiveRuntime.GetOvermindBossPhase(boss));
            Assert.AreEqual(1, boss.DeathReviveStacks);
            Assert.AreEqual(FocusMode.None, boss.FocusMode, "进入阶段二后应清除阶段一【集中-全体】。");
            Assert.IsTrue(
                pipeline.CombatEvents.Any(e => e.EventKind == CombatEventKind.BossPhaseChanged && e.TriggerTags.Contains("战役激增-100")),
                "第 1 次死亡复生应记录切入阶段二并获得【战役激增-100】事件。");
            var bossR1Strike = pipeline.ActionLog.First(r => r.RoundIndex == 1 && r.ActorId == "BOSS_九重齿轮主脑");
            Assert.IsTrue(bossR1Strike.TriggerTags.Contains("战役激增-100"), "阶段二首次攻击应携带【战役激增-100】。");

            // Round 2：P_STRIKER 再次致死 -> Boss 第 2 次死亡复生切入 P3；随后 Boss 出手造成伤害后获得【伤害提升-15】与【战役激增-50】
            double dmgUpBeforeP3 = boss.DamageUpRate;
            pipeline.StepRound();
            Assert.AreEqual(3, pipeline.PassiveRuntime.GetOvermindBossPhase(boss));
            Assert.AreEqual(0, boss.DeathReviveStacks);
            Assert.Greater(boss.DamageUpRate, dmgUpBeforeP3, "阶段三造成伤害后应叠加【伤害提升-15】。");
            Assert.AreEqual(0.50, boss.BattleSurgeBonusRate, 1e-9, "阶段三最后一次造成伤害后应持有【战役激增-50】供下次出手使用。");

            // Round 3：P_STRIKER 第 3 次致死 -> Boss 无复生层数，正式阵亡
            pipeline.StepRound();
            Assert.IsFalse(boss.IsAlive);
            Assert.AreEqual(BattleOutcome.PlayerWin, pipeline.Outcome);
        }

        [Test]
        public void T39_07_ThreeGearMinions_Ultimates_HealShieldBoss_AndIntactGearHitsAllEnemies()
        {
            var random = new ZeroRollRandomSource();
            CharacterBase brokenGear = LoadCharacterFromDisk("S3_破碎的齿轮", TeamSide.Enemy, 1, random);
            CharacterBase rustyGear = LoadCharacterFromDisk("S3_生锈的齿轮", TeamSide.Enemy, 2, random);
            CharacterBase intactGear = LoadCharacterFromDisk("S3_完整的齿轮", TeamSide.Enemy, 3, random);
            CharacterBase boss = LoadCharacterFromDisk("BOSS_九重齿轮主脑", TeamSide.Enemy, 5, random);

            // 校验 3 只小怪元数据、索敌模式与词条审计零错误
            Assert.AreEqual("破碎的齿轮", brokenGear.Profile.DisplayName);
            Assert.AreEqual(ElementType.Pyro, brokenGear.Element);
            Assert.AreEqual(1.0, brokenGear.Profile.BasicAttackMultiplier, 1e-9);
            Assert.AreEqual(1.0, brokenGear.Profile.UltimateMultiplier, 1e-9);

            Assert.AreEqual("生锈的齿轮", rustyGear.Profile.DisplayName);
            Assert.AreEqual(ElementType.Hydro, rustyGear.Element);

            Assert.AreEqual("完整的齿轮", intactGear.Profile.DisplayName);
            Assert.AreEqual(ElementType.Dendro, intactGear.Element);
            Assert.AreEqual(AttackTargetPattern.AllEnemies, intactGear.Profile.UltimateTargetPattern, "完整的齿轮大招应攻击敌方全体。");
            Assert.IsFalse(intactGear.Profile.UltimateDescription.Contains("连携储备"), "完整的齿轮已移除【连携储备】。");

            foreach (CharacterBase minion in new[] { brokenGear, rustyGear, intactGear })
            {
                CharacterKeywordAuditReport report = CharacterKeywordAuditor.Default.AuditProfile(minion.InstanceId, minion.Profile);
                Assert.IsFalse(report.HasErrors, minion.InstanceId + " audit failed:\n" + report.FormatSummary());
            }

            // 满大招点数，让 3 只小怪在 Round 1 依次释放大招（先让 Boss 扣血 200 以便观测【生命恢复-5】）
            brokenGear.GainUltimatePoints(brokenGear.MaxUltimatePoints);
            rustyGear.GainUltimatePoints(rustyGear.MaxUltimatePoints);
            intactGear.GainUltimatePoints(intactGear.MaxUltimatePoints);
            boss.TakeDamage(200);
            int bossHpBeforeRound = boss.CurrentHp;
            Assert.AreEqual(400, bossHpBeforeRound, "Boss 基础 MaxHp 600 扣血 200 后应为 400。");

            var player = new CharacterBase(RoleType.Tank, TeamSide.Player, 1, random, "P_DUMMY", 5000, 1, 10, 1, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var player2 = new CharacterBase(RoleType.Tank, TeamSide.Player, 2, random, "P_DUMMY_2", 5000, 1, 10, 1, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);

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
            pipeline.Initialize(new ICharacterBase[] { player, player2 }, new ICharacterBase[] { brokenGear, rustyGear, intactGear, boss });
            pipeline.StepRound();

            // 0) 破碎的齿轮大招 -> 具有【boss特性】的 Boss 获得【生命恢复-5】= 600 * 5% = 30
            Assert.AreEqual(bossHpBeforeRound + 30, boss.CurrentHp, "破碎的齿轮大招应使具有【boss特性】的 Boss 获得【生命恢复-5】。");
            Assert.IsTrue(
                pipeline.CombatEvents.Any(e =>
                    e.TargetId == "BOSS_九重齿轮主脑"
                    && e.EventKind == CombatEventKind.Heal
                    && e.TriggerTags.Contains("生命恢复-5")),
                "破碎的齿轮大招应输出【生命恢复-5】治疗事件。");

            // 2) 生锈的齿轮大招 -> 具有【boss特性】的 Boss 获得【灵盾-5】= 600 * 5% = 30            Assert.AreEqual(30, boss.CurrentShield, "生锈的齿轮大招应使具有【boss特性】的 Boss 获得【灵盾-5】。");
            Assert.IsTrue(
                pipeline.CombatEvents.Any(e =>
                    e.TargetId == "BOSS_九重齿轮主脑"
                    && e.TriggerTags.Contains("灵盾-5")),
                "生锈的齿轮大招应输出【灵盾-5】加盾事件。");

            // 3) 完整的齿轮大招 -> targetPattern=AllEnemies 命中全部 2 名我方存活单位，且不再赋予【连携储备】
            var intactStrikes = pipeline.ActionLog
                .Where(r => r.ActorId == "S3_完整的齿轮" && r.TriggerTags != null && r.TriggerTags.Contains("大招"))
                .ToList();
            Assert.AreEqual(2, intactStrikes.Count, "完整的齿轮大招应命中我方全体 2 名存活单位。");
            CollectionAssert.AreEquivalent(new[] { "P_DUMMY", "P_DUMMY_2" }, intactStrikes.Select(r => r.TargetId).ToArray());
            Assert.IsFalse(
                pipeline.CombatEvents.Any(e => e.TargetId == "BOSS_九重齿轮主脑" && e.TriggerTags != null && e.TriggerTags.Contains("连携储备")),
                "完整的齿轮已移除【连携储备】。");

            // 边界场景：无具有【boss特性】的存活友方时，破碎/生锈大招安全跳过不报错，完整齿轮仍可正常群攻
            CharacterBase soloBroken = LoadCharacterFromDisk("S3_破碎的齿轮", TeamSide.Enemy, 1, random);
            CharacterBase soloRusty = LoadCharacterFromDisk("S3_生锈的齿轮", TeamSide.Enemy, 2, random);
            CharacterBase soloIntact = LoadCharacterFromDisk("S3_完整的齿轮", TeamSide.Enemy, 3, random);
            soloBroken.GainUltimatePoints(soloBroken.MaxUltimatePoints);
            soloRusty.GainUltimatePoints(soloRusty.MaxUltimatePoints);
            soloIntact.GainUltimatePoints(soloIntact.MaxUltimatePoints);

            var p3 = new CharacterBase(RoleType.Tank, TeamSide.Player, 1, random, "P_DUMMY_3", 5000, 1, 10, 1, critRate: 0, critResist: 0, blockRate: 0, pierceRate: 0);
            var pipelineNoBoss = new BattlePipeline(
                GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: random,
                ultimateHook: null,
                enableAutoUltimate: true);

            pipelineNoBoss.Initialize(new ICharacterBase[] { p3 }, new ICharacterBase[] { soloBroken, soloRusty, soloIntact });
            Assert.DoesNotThrow(() => pipelineNoBoss.StepRound());
            Assert.AreEqual(0, soloBroken.CurrentShield);
            Assert.AreEqual(0, soloRusty.CurrentShield);
            Assert.AreEqual(0, soloIntact.AssistReserveStacks);
            Assert.IsTrue(
                pipelineNoBoss.ActionLog.Any(r => r.ActorId == "S3_完整的齿轮" && r.TriggerTags != null && r.TriggerTags.Contains("大招")),
                "无 Boss 时完整的齿轮仍应正常释放全体大招。");
            Assert.Less(p3.CurrentHp, 5000, "无 Boss 时完整的齿轮全体大招仍应对我方造成伤害。");
        }

        [Test]
        public void T39_08_Stage3PresenterSimulation_WithoutInjectedRoomRules_AutoLoadsBossRoomRulesAndBoostsMaxHpTo900()
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

            RoomDatabase.ResetDefault();
            BossPhaseProfileCatalog.ResetDefault();

            var host = new GameObject("T40_Stage3BossFallbackTestHost");
            try
            {
                GameSessionPresenter presenter = host.AddComponent<GameSessionPresenter>();
                IGameConfig config = GameConfig.Default;
                var random = new ZeroRollRandomSource();
                var buffSystem = new BuffSystem(Array.Empty<BuffDefinition>(), random);
                var battleBuffRuntime = new BattleBuffRuntime(buffSystem);

                typeof(GameSessionPresenter).GetField("_config", privateInstance).SetValue(presenter, config);
                typeof(GameSessionPresenter).GetField("_random", privateInstance).SetValue(presenter, random);
                typeof(GameSessionPresenter).GetField("_buffSystem", privateInstance).SetValue(presenter, buffSystem);
                typeof(GameSessionPresenter).GetField("_battleBuffRuntime", privateInstance).SetValue(presenter, battleBuffRuntime);

                // 无 NodeMap 注入规则时，ActiveCombatRoomRules 为空
                Assert.IsEmpty(presenter.ActiveCombatRoomRules);

                // 构建第 3 关默认敌方阵容并校验已切换为 T39 三齿轮 + 九重齿轮主脑（无旧 S3_核心护盾A/B）
                MethodInfo buildEnemies = typeof(GameSessionPresenter).GetMethod("BuildEnemyUnitsForStage", privateInstance);
                Assert.IsNotNull(buildEnemies);
                buildEnemies.Invoke(presenter, new object[] { 3 });

                var enemyUnits = (List<ICharacterBase>)typeof(GameSessionPresenter).GetField("_enemyUnits", privateInstance).GetValue(presenter);
                var boss = (ICharacterBase)typeof(GameSessionPresenter).GetField("_currentBoss", privateInstance).GetValue(presenter);
                var phaseController = (BossPhaseController)typeof(GameSessionPresenter).GetField("_bossPhaseController", privateInstance).GetValue(presenter);

                Assert.AreEqual(4, enemyUnits.Count);
                Assert.AreEqual("S3_破碎的齿轮", enemyUnits[0].InstanceId);
                Assert.AreEqual(1, enemyUnits[0].SlotIndex);
                Assert.AreEqual("S3_生锈的齿轮", enemyUnits[1].InstanceId);
                Assert.AreEqual(2, enemyUnits[1].SlotIndex);
                Assert.AreEqual("S3_完整的齿轮", enemyUnits[2].InstanceId);
                Assert.AreEqual(3, enemyUnits[2].SlotIndex);
                Assert.AreEqual("BOSS_九重齿轮主脑", enemyUnits[3].InstanceId);
                Assert.AreEqual(5, enemyUnits[3].SlotIndex);
                Assert.IsFalse(enemyUnits.Any(u => u.InstanceId.Contains("核心护盾")));
                Assert.AreSame(boss, enemyUnits[3]);
                Assert.AreEqual(600, boss.MaxHp, "开战前 Boss 基础 MaxHp 应为 600。");
                Assert.AreEqual(BossPhaseProfileCatalog.DefaultNineGearOvermindProfileId, presenter.LastAppliedBossPhaseProfileId);
                Assert.AreEqual(BossPhaseTransitionMode.DeathReviveCount, phaseController.TransitionMode);

                // 准备 1 名高血量测试友方并走完整第 3 关模拟路径（无手动注入规则）
                var playerUnits = (List<ICharacterBase>)typeof(GameSessionPresenter).GetField("_playerUnits", privateInstance).GetValue(presenter);
                playerUnits.Clear();
                playerUnits.Add(new CharacterBase(
                    RoleType.Tank,
                    TeamSide.Player,
                    1,
                    random,
                    "P_T40_VERIFY",
                    maxHpOverride: 500,
                    attackOverride: 10,
                    defenseOverride: 5,
                    speedOverride: 1,
                    critRate: 0,
                    critResist: 0,
                    blockRate: 0,
                    pierceRate: 0));

                MethodInfo simulateBattle = typeof(GameSessionPresenter).GetMethod("SimulateCurrentStageBattle", privateInstance);
                Assert.IsNotNull(simulateBattle);
                var result = (BattleResult)simulateBattle.Invoke(presenter, null);

                // 1) 自动挂载 ROOM_BOSS_S3_九重齿轮主脑.json 的全部 4 条规则
                CollectionAssert.Contains(presenter.LastRegisteredRoomRuleHookIds, "room_rule:RULE_OVERMIND_OPENING_FORTIFY");
                CollectionAssert.Contains(presenter.LastRegisteredRoomRuleHookIds, "room_rule:RULE_OVERMIND_GEAR_SYNERGY");
                CollectionAssert.Contains(presenter.LastRegisteredRoomRuleHookIds, "room_rule:RULE_OVERMIND_GEAR_COORDINATION");
                CollectionAssert.Contains(presenter.LastRegisteredRoomRuleHookIds, "room_rule:RULE_OVERMIND_BOSS_ASSIST");

                // 2) 开战【生命提升-50】生效：Boss 600 -> 900，三只齿轮小怪同步 +50%
                Assert.AreEqual(900, boss.MaxHp, "第 3 关完整模拟路径下 Boss 开战 MaxHp 必须提升 50%（600 -> 900）。");
                Assert.AreEqual(248, enemyUnits[0].MaxHp);
                Assert.AreEqual(255, enemyUnits[1].MaxHp);
                Assert.AreEqual(233, enemyUnits[2].MaxHp);

                // 3) 统一事件流包含 Round 0 战前【生命提升-50】与【齿轮协力】快照，供 UI 血条与右侧面板同步
                BattleCombatEvent bossHpBoostEvent = result.CombatEvents.FirstOrDefault(e =>
                    e.RoundIndex == 0
                    && e.EventKind == CombatEventKind.BuffTriggered
                    && e.TargetId == "BOSS_九重齿轮主脑"
                    && e.TriggerTags.Contains("生命提升-50"));
                Assert.IsNotNull(bossHpBoostEvent, "开战应输出 Boss 生命提升-50 快照事件以同步 UI 血条上限。");
                Assert.AreEqual(900, bossHpBoostEvent.MaxHp);
                Assert.AreEqual(900, bossHpBoostEvent.RemainingHp);

                Assert.IsTrue(
                    result.CombatEvents.Any(e =>
                        e.EventKind == CombatEventKind.BuffTriggered
                        && e.TriggerTags.Contains("齿轮协力")),
                    "【齿轮协力】应触发并输出动态伤害提升事件。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                RoomDatabase.ResetDefault();
                BossPhaseProfileCatalog.ResetDefault();
            }
        }

        [Test]
        public void T39_09_EnemyStatusPanelAndBossTransitionMessage_ReflectT39RevivePhasesAndRoomRules()
        {
            const BindingFlags privateStatic = BindingFlags.Static | BindingFlags.NonPublic;

            RoomDefinition bossRoom = RoomDatabaseJsonLoader.ParseRoomDefinition(
                File.ReadAllText(BossRoomPath),
                "ROOM_BOSS_S3_九重齿轮主脑.json");

            MethodInfo buildStatusList = typeof(GameSessionPresenter).GetMethod("BuildEnemyStatusList", privateStatic);
            MethodInfo buildTransitionMsg = typeof(GameSessionPresenter).GetMethod("BuildBossTransitionMessage", privateStatic);
            Assert.IsNotNull(buildStatusList);
            Assert.IsNotNull(buildTransitionMsg);

            var p1Lines = (IReadOnlyList<string>)buildStatusList.Invoke(
                null,
                new object[] { 3, (BossPhase?)BossPhase.Phase1, 2, 4, bossRoom.CombatPayload.Rules });
            string p1Combined = string.Join("\n", p1Lines);
            StringAssert.Contains("剩余【死亡复生-50】×2", p1Combined);
            StringAssert.Contains("集中-全体", p1Combined);
            StringAssert.Contains("齿轮阵列强化", p1Combined);
            StringAssert.Contains("齿轮相生", p1Combined);
            StringAssert.Contains("齿轮协力", p1Combined);
            StringAssert.Contains("存活 3 枚非Boss齿轮，伤害+15%", p1Combined);
            StringAssert.Contains("主脑协战", p1Combined);
            StringAssert.DoesNotContain("相位偏移", p1Combined);
            StringAssert.DoesNotContain("HP ≤ 33%", p1Combined);

            var p2Lines = (IReadOnlyList<string>)buildStatusList.Invoke(
                null,
                new object[] { 3, (BossPhase?)BossPhase.Phase2, 1, 3, bossRoom.CombatPayload.Rules });
            string p2Combined = string.Join("\n", p2Lines);
            StringAssert.Contains("剩余【死亡复生-50】×1", p2Combined);
            StringAssert.Contains("战役激增-100", p2Combined);
            StringAssert.Contains("存活 2 枚非Boss齿轮，伤害+10%", p2Combined);

            var p3Lines = (IReadOnlyList<string>)buildStatusList.Invoke(
                null,
                new object[] { 3, (BossPhase?)BossPhase.Phase3, 0, 1, bossRoom.CombatPayload.Rules });
            string p3Combined = string.Join("\n", p3Lines);
            StringAssert.Contains("剩余【死亡复生-50】×0", p3Combined);
            StringAssert.Contains("存活 0 枚非Boss齿轮，伤害+0%", p3Combined);
            StringAssert.Contains("伤害提升-15", p3Combined);
            StringAssert.Contains("战役激增-50", p3Combined);
            StringAssert.DoesNotContain("过载", p3Combined);

            string p2Toast = (string)buildTransitionMsg.Invoke(null, new object[] { new BossPhaseTransition(BossPhase.Phase1, BossPhase.Phase2, 100) });
            string p3Toast = (string)buildTransitionMsg.Invoke(null, new object[] { new BossPhaseTransition(BossPhase.Phase2, BossPhase.Phase3, 100) });
            StringAssert.Contains("死亡复生-50", p2Toast);
            StringAssert.Contains("战役激增-100", p2Toast);
            StringAssert.DoesNotContain("相位偏移", p2Toast);
            StringAssert.Contains("死亡复生-50", p3Toast);
            StringAssert.Contains("伤害提升-15", p3Toast);
            StringAssert.DoesNotContain("过载", p3Toast);
        }
    }
}