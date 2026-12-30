using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Grid;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T73 战斗/精英/Boss 房间调优与 S2_重甲卫士B 回归验收测试：
    /// 1) 3 份战斗类房间 JSON 零报错加载，所有敌方模板 ID 存在于角色库、槽位唯一且在 0..8 范围内；
    /// 2) ROOM_BTL_S1_哨站巡逻 调整为三角错列阵（1/3/8）并具备 OnBattleStart 轻度防护/提速规则；
    /// 3) ROOM_ELT_S2_裂隙守卫 补入 S2_重甲卫士B（0/2/4/8 双翼护炮阵）并具备 3 条 OnBattleStart 规则；
    /// 4) ROOM_BOSS_S3_九重齿轮主脑 保留原有 4 条规则骨架并补齐速度提升-7、前排镀层与主脑枷锁抵抗-2；
    /// 5) 全量校验 3 份房间中所有速度类词条均严格限定在 OnBattleStart 阶段且零禁用字符 U+25B6。
    /// </summary>
    public sealed class T73BattleEliteBossTuningTests
    {
        private static readonly string RoomsRootDirectory = Path.Combine(
            Application.dataPath, "Resources", "Data", "Rooms");

        private static readonly string CharactersDirectory = Path.Combine(
            Application.dataPath, "Resources", "Data", "Characters");

        private static readonly string BattleRoomPath = Path.Combine(
            RoomsRootDirectory, "Battle", "ROOM_BTL_S1_哨站巡逻.json");

        private static readonly string EliteRoomPath = Path.Combine(
            RoomsRootDirectory, "Elite", "ROOM_ELT_S2_裂隙守卫.json");

        private static readonly string BossRoomPath = Path.Combine(
            RoomsRootDirectory, "Boss", "ROOM_BOSS_S3_九重齿轮主脑.json");

        private sealed class ZeroRollRandomSource : IRandomSource
        {
            public int NextInclusive(int min, int max) => min;
        }

        private static CharacterDatabase LoadDiskCharacterDatabase()
        {
            Assert.IsTrue(Directory.Exists(CharactersDirectory), $"Characters directory not found: {CharactersDirectory}");
            return CharacterDatabaseJsonLoader.LoadFromDirectory(CharactersDirectory);
        }

        private static List<ICharacterBase> BuildEnemyUnitsFromRoom(
            RoomDefinition room,
            CharacterDatabase characterDb,
            IRandomSource random)
        {
            var units = new List<ICharacterBase>();
            for (int i = 0; i < room.CombatPayload.EnemySlots.Count; i++)
            {
                CombatEnemySlot slot = room.CombatPayload.EnemySlots[i];
                Assert.IsTrue(
                    characterDb.TryGetById(slot.EnemyUnitId, out CharacterDefinition def),
                    $"Missing character template '{slot.EnemyUnitId}' referenced by room '{room.RoomId}'.");

                // Room JSON uses 0-based slotIndex (0..8); CharacterBase uses 1-based slotIndex (1..9).
                int oneBasedSlot = slot.SlotIndex + 1;
                var unit = new CharacterBase(
                    roleType: def.RoleType,
                    teamSide: TeamSide.Enemy,
                    slotIndex: oneBasedSlot,
                    randomSource: random,
                    instanceId: def.UnitId,
                    maxHpOverride: def.MaxHp,
                    attackOverride: def.Attack,
                    defenseOverride: def.Defense,
                    speedOverride: def.Speed,
                    profile: def.ToCharacterProfile(),
                    critRate: def.CritRate,
                    critResist: def.CritResist,
                    blockRate: def.BlockRate,
                    pierceRate: def.PierceRate,
                    maxUltimatePointsOverride: def.MaxUltimatePoints);
                if (StringComparer.Ordinal.Equals(def.UnitId, "BOSS_九重齿轮主脑"))
                {
                    unit.SetBossTrait(true);
                }

                units.Add(unit);
            }

            return units;
        }

        [Test]
        public void T73_01_AllThreeCombatRooms_LoadZeroErrors_ValidEnemyTemplates_AndUniqueSlotsInBounds()
        {
            CharacterDatabase characterDb = LoadDiskCharacterDatabase();
            RoomDatabase db = RoomDatabaseJsonLoader.LoadFromDirectory(RoomsRootDirectory, "*.json", recursive: true);

            string[] targetRoomIds =
            {
                "ROOM_BTL_S1_哨站巡逻",
                "ROOM_ELT_S2_裂隙守卫",
                "ROOM_BOSS_S3_九重齿轮主脑"
            };

            for (int i = 0; i < targetRoomIds.Length; i++)
            {
                string roomId = targetRoomIds[i];
                Assert.IsTrue(db.TryGetRoom(roomId, out RoomDefinition room), $"Room '{roomId}' should load cleanly.");
                Assert.IsNotNull(room.CombatPayload, $"Room '{roomId}' must contain CombatPayload.");
                Assert.Greater(room.CombatPayload.EnemySlots.Count, 0, $"Room '{roomId}' must have enemy slots.");

                var seenSlots = new HashSet<int>();
                var seenUnitIds = new HashSet<string>(StringComparer.Ordinal);
                for (int s = 0; s < room.CombatPayload.EnemySlots.Count; s++)
                {
                    CombatEnemySlot slot = room.CombatPayload.EnemySlots[s];
                    Assert.GreaterOrEqual(slot.SlotIndex, 0, $"{roomId}: slotIndex must be >= 0.");
                    Assert.LessOrEqual(slot.SlotIndex, 8, $"{roomId}: slotIndex must be <= 8.");
                    Assert.IsTrue(seenSlots.Add(slot.SlotIndex), $"{roomId}: duplicate slotIndex {slot.SlotIndex}.");
                    Assert.IsTrue(
                        seenUnitIds.Add(slot.EnemyUnitId),
                        $"{roomId}: duplicate enemyUnitId '{slot.EnemyUnitId}'.");
                    Assert.IsTrue(
                        characterDb.Contains(slot.EnemyUnitId),
                        $"{roomId}: enemyUnitId '{slot.EnemyUnitId}' not found in disk CharacterDatabase.");
                }
            }
        }

        [Test]
        public void T73_02_BattleRoom_S1Patrol_UsesStaggeredTriangleFormation_AndAppliesOnBattleStartRules()
        {
            CharacterDatabase characterDb = LoadDiskCharacterDatabase();
            RoomDefinition battleRoom = RoomDatabaseJsonLoader.ParseRoomDefinitionWithDiagnostics(
                File.ReadAllText(BattleRoomPath),
                out IReadOnlyList<string> loadWarnings,
                "ROOM_BTL_S1_哨站巡逻.json");

            Assert.AreEqual(0, loadWarnings.Count, "Battle room JSON should parse with 0 warnings.");
            Assert.AreEqual(MapNodeType.Battle, battleRoom.NodeType);
            Assert.AreEqual(3, battleRoom.CombatPayload.EnemySlots.Count);

            // 校验三角错列阵（1 / 3 / 8，横跨前中后三列与上中下三横排）
            Assert.AreEqual(1, battleRoom.CombatPayload.EnemySlots[0].SlotIndex);
            Assert.AreEqual("S1_铁盾哨兵", battleRoom.CombatPayload.EnemySlots[0].EnemyUnitId);
            Assert.AreEqual(3, battleRoom.CombatPayload.EnemySlots[1].SlotIndex);
            Assert.AreEqual("S1_齿轮步兵", battleRoom.CombatPayload.EnemySlots[1].EnemyUnitId);
            Assert.AreEqual(8, battleRoom.CombatPayload.EnemySlots[2].SlotIndex);
            Assert.AreEqual("S1_星火射手", battleRoom.CombatPayload.EnemySlots[2].EnemyUnitId);

            // 校验含 OnBattleStart 轻度规则并可零告警执行
            IReadOnlyList<CombatRoomRuleDefinition> rules = battleRoom.CombatPayload.Rules;
            Assert.GreaterOrEqual(rules.Count, 2, "Battle room should configure OnBattleStart guard and alert rules.");
            Assert.IsTrue(rules.All(r => r.IsEnabled && r.Trigger == CombatTriggerTiming.OnBattleStart));

            var random = new ZeroRollRandomSource();
            List<ICharacterBase> enemies = BuildEnemyUnitsFromRoom(battleRoom, characterDb, random);
            int baseTotalSpeed = enemies.Sum(u => u.Speed);
            int sentryBaseMaxHp = enemies[0].MaxHp;
            double sentryBaseBlockRate = enemies[0].BlockRate;

            var player = new CharacterBase(RoleType.Tank, TeamSide.Player, 1, random, "P_T73_BTL", 500, 30, 10, 20);
            var hookBus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RoomRuleDispatcher();
            dispatcher.RegisterRules(hookBus, rules);

            var pipeline = new BattlePipeline(
                GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: random);
            pipeline.SetEffectHookBus(hookBus);
            pipeline.Initialize(new ICharacterBase[] { player }, enemies);

            Assert.AreEqual(0, dispatcher.Diagnostics.Count, "Battle room rules must execute with 0 diagnostics.");
            Assert.AreEqual(baseTotalSpeed + 3 * enemies.Count, enemies.Sum(u => u.Speed), "All 3 enemies should gain +3 speed at battle start (30 -> 39).");
            Assert.AreEqual((int)Math.Round(sentryBaseMaxHp * 1.15, MidpointRounding.AwayFromZero), enemies[0].MaxHp, "Front-row sentry should gain +15% MaxHp.");
            Assert.AreEqual(Math.Min(1.0, sentryBaseBlockRate + 0.15), enemies[0].BlockRate, 1e-9, "Front-row sentry should gain +15% block rate.");
        }

        [Test]
        public void T73_03_EliteRoom_S2RiftGuards_IncludesHeavyGuardB_TwinWingFormation_AndThreeOnBattleStartRules()
        {
            CharacterDatabase characterDb = LoadDiskCharacterDatabase();
            RoomDefinition eliteRoom = RoomDatabaseJsonLoader.ParseRoomDefinitionWithDiagnostics(
                File.ReadAllText(EliteRoomPath),
                out IReadOnlyList<string> loadWarnings,
                "ROOM_ELT_S2_裂隙守卫.json");

            Assert.AreEqual(0, loadWarnings.Count, "Elite room JSON should parse with 0 warnings.");
            Assert.AreEqual(MapNodeType.Elite, eliteRoom.NodeType);
            Assert.AreEqual(4, eliteRoom.CombatPayload.EnemySlots.Count);

            // 校验 0 / 2 / 4 / 8 双翼护炮阵，确认 S2_重甲卫士A 与 S2_重甲卫士B 同场且无槽位冲突
            Assert.AreEqual(0, eliteRoom.CombatPayload.EnemySlots[0].SlotIndex);
            Assert.AreEqual("S2_重甲卫士A", eliteRoom.CombatPayload.EnemySlots[0].EnemyUnitId);
            Assert.AreEqual(2, eliteRoom.CombatPayload.EnemySlots[1].SlotIndex);
            Assert.AreEqual("S2_重甲卫士B", eliteRoom.CombatPayload.EnemySlots[1].EnemyUnitId);
            Assert.AreEqual(4, eliteRoom.CombatPayload.EnemySlots[2].SlotIndex);
            Assert.AreEqual("S2_裂隙炮手", eliteRoom.CombatPayload.EnemySlots[2].EnemyUnitId);
            Assert.AreEqual(8, eliteRoom.CombatPayload.EnemySlots[3].SlotIndex);
            Assert.AreEqual("S2_脉冲斥候", eliteRoom.CombatPayload.EnemySlots[3].EnemyUnitId);

            // 校验精确 3 条 OnBattleStart 规则
            IReadOnlyList<CombatRoomRuleDefinition> rules = eliteRoom.CombatPayload.Rules;
            Assert.AreEqual(3, rules.Count, "Elite room should define exactly 3 OnBattleStart rules.");
            Assert.IsTrue(rules.All(r => r.IsEnabled && r.Trigger == CombatTriggerTiming.OnBattleStart));
            CollectionAssert.AreEqual(
                new[] { "RULE_S2_RIFT_INITIATIVE", "RULE_S2_RIFT_TWIN_AEGIS", "RULE_S2_RIFT_CANNON_LOCK" },
                rules.Select(r => r.RuleId).ToArray());

            var random = new ZeroRollRandomSource();
            List<ICharacterBase> enemies = BuildEnemyUnitsFromRoom(eliteRoom, characterDb, random);
            int baseTotalSpeed = enemies.Sum(u => u.Speed);
            Assert.AreEqual(51, baseTotalSpeed, "Base total speed of 4 S2 elite units should be 9+9+13+20 = 51.");

            var player = new CharacterBase(RoleType.Tank, TeamSide.Player, 1, random, "P_T73_ELT", 500, 30, 10, 40);
            var hookBus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RoomRuleDispatcher();
            dispatcher.RegisterRules(hookBus, rules);

            var pipeline = new BattlePipeline(
                GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: random);
            pipeline.SetEffectHookBus(hookBus);
            pipeline.Initialize(new ICharacterBase[] { player }, enemies);

            Assert.AreEqual(0, dispatcher.Diagnostics.Count, "Elite room rules must execute with 0 diagnostics.");
            Assert.AreEqual(67, enemies.Sum(u => u.Speed), "All 4 elite enemies should gain +4 speed at battle start (51 -> 67).");
            Assert.AreEqual(TeamSide.Enemy, pipeline.FirstMover, "Enemy team (67) should outspeed slow player (40) via OnBattleStart speed boost.");

            // 前排双翼重甲卫士：生命提升-25 / 灵盾-20 / 固伤降低-4
            ICharacterBase guardA = enemies[0];
            ICharacterBase guardB = enemies[1];
            ICharacterBase cannon = enemies[2];
            ICharacterBase scout = enemies[3];

            int expectedGuardHp = (int)Math.Round(175 * 1.25, MidpointRounding.AwayFromZero);
            int expectedGuardShield = CharacterPassiveRuntime.CalculateSpiritShieldAmount(expectedGuardHp, 20);
            Assert.AreEqual(expectedGuardHp, guardA.MaxHp);
            Assert.AreEqual(expectedGuardHp, guardB.MaxHp);
            Assert.AreEqual(expectedGuardShield, guardA.CurrentShield);
            Assert.AreEqual(expectedGuardShield, guardB.CurrentShield);
            Assert.AreEqual(4, guardA.FlatDamageDownAmount);
            Assert.AreEqual(4, guardB.FlatDamageDownAmount);

            // 中排裂隙炮手：生命提升-20 / 点数获取-1
            int expectedCannonHp = (int)Math.Round(115 * 1.20, MidpointRounding.AwayFromZero);
            Assert.AreEqual(expectedCannonHp, cannon.MaxHp);
            Assert.AreEqual(1, cannon.CurrentUltimatePoints);

            // 后排斥候不应被误施加前排/中排规则
            Assert.AreEqual(100, scout.MaxHp);
            Assert.AreEqual(0, scout.FlatDamageDownAmount);
            Assert.AreEqual(0, scout.CurrentUltimatePoints);
        }

        [Test]
        public void T73_04_BossRoom_Overmind_PreservesCoreRules_AndAppliesSpeedPlatingAndShackleResist()
        {
            CharacterDatabase characterDb = LoadDiskCharacterDatabase();
            RoomDefinition bossRoom = RoomDatabaseJsonLoader.ParseRoomDefinition(
                File.ReadAllText(BossRoomPath),
                "ROOM_BOSS_S3_九重齿轮主脑.json");

            Assert.AreEqual(MapNodeType.Boss, bossRoom.NodeType);
            Assert.AreEqual("BOSS_PROFILE_NINE_GEAR_OVERMIND", bossRoom.CombatPayload.BossPhaseProfileId);
            Assert.AreEqual(6, bossRoom.CombatPayload.Rules.Count);

            string[] ruleIds = bossRoom.CombatPayload.Rules.Select(r => r.RuleId).ToArray();
            CollectionAssert.Contains(ruleIds, "RULE_OVERMIND_OPENING_FORTIFY");
            CollectionAssert.Contains(ruleIds, "RULE_OVERMIND_GEAR_SYNERGY");
            CollectionAssert.Contains(ruleIds, "RULE_OVERMIND_GEAR_COORDINATION");
            CollectionAssert.Contains(ruleIds, "RULE_OVERMIND_BOSS_ASSIST");
            CollectionAssert.Contains(ruleIds, "RULE_OVERMIND_GEAR_PLATING");
            CollectionAssert.Contains(ruleIds, "RULE_OVERMIND_CORE_IMMUNITY");

            var random = new ZeroRollRandomSource();
            List<ICharacterBase> enemies = BuildEnemyUnitsFromRoom(bossRoom, characterDb, random);
            int baseTotalSpeed = enemies.Sum(u => u.Speed);
            double bossBasePierceRate = enemies[3].PierceRate;
            Assert.AreEqual(44, baseTotalSpeed, "Base total speed of Boss + 3 gears should be 9+9+11+15 = 44.");

            var player = new CharacterBase(RoleType.Tank, TeamSide.Player, 1, random, "P_T73_BOSS", 500, 30, 10, 50);
            var hookBus = new CombatEffectHookBus(strictMode: true);
            var dispatcher = new RoomRuleDispatcher();
            dispatcher.RegisterRules(hookBus, bossRoom.CombatPayload.Rules);

            var pipeline = new BattlePipeline(
                GameConfig.Default,
                targetSelector: null,
                damageCalculator: null,
                buffHook: null,
                effectResolver: null,
                randomSource: random);
            pipeline.SetEffectHookBus(hookBus);
            pipeline.Initialize(new ICharacterBase[] { player }, enemies);

            Assert.AreEqual(0, dispatcher.Diagnostics.Count, "Boss room rules must execute with 0 diagnostics.");
            Assert.AreEqual(72, enemies.Sum(u => u.Speed), "All 4 Boss room units should gain +7 speed at battle start (44 -> 72).");
            Assert.AreEqual(TeamSide.Enemy, pipeline.FirstMover, "Boss room (72) should outspeed 50-speed player.");

            ICharacterBase gear0 = enemies[0];
            ICharacterBase gear1 = enemies[1];
            ICharacterBase gear2 = enemies[2];
            ICharacterBase boss = enemies[3];

            // 原有开战强化保留（生命提升-50 -> Boss 600->900）
            Assert.AreEqual(900, boss.MaxHp);

            // 前排 3 枚齿轮：齿轮镀层【灵盾-15】【固伤降低-5】
            foreach (ICharacterBase gear in new[] { gear0, gear1, gear2 })
            {
                int expectedPlatingShield = CharacterPassiveRuntime.CalculateSpiritShieldAmount(gear.MaxHp, 15);
                Assert.AreEqual(expectedPlatingShield, gear.CurrentShield, $"{gear.InstanceId} should receive OnBattleStart 【灵盾-15】.");
                Assert.AreEqual(5, gear.FlatDamageDownAmount, $"{gear.InstanceId} should receive OnBattleStart 【固伤降低-5】.");
                Assert.AreEqual(0, gear.ShackleResistStacks, "Front-row gears should not receive mid-row shackle resist.");
            }

            // 中排 Boss：主脑抗枷【枷锁抵抗-2】【破击提升-15】
            Assert.AreEqual(2, boss.ShackleResistStacks, "Boss should receive 【枷锁抵抗-2】 at battle start.");
            Assert.AreEqual(Math.Min(1.0, bossBasePierceRate + 0.15), boss.PierceRate, 1e-9, "Boss should receive 【破击提升-15】 at battle start.");
            Assert.AreEqual(0, boss.FlatDamageDownAmount, "Mid-row Boss should not receive front-row flat damage reduction.");
        }

        [Test]
        public void T73_05_AllThreeCombatRooms_SpeedKeywordsOnlyOnBattleStart_AndZeroForbiddenTriangle()
        {
            string[] roomPaths = { BattleRoomPath, EliteRoomPath, BossRoomPath };
            int speedKeywordRuleCount = 0;

            for (int i = 0; i < roomPaths.Length; i++)
            {
                string rawJson = File.ReadAllText(roomPaths[i]);
                Assert.IsFalse(rawJson.Contains("\u25B6"), $"Forbidden U+25B6 found in {roomPaths[i]}.");

                RoomDefinition room = RoomDatabaseJsonLoader.ParseRoomDefinition(rawJson, Path.GetFileName(roomPaths[i]));
                Assert.IsNotNull(room.CombatPayload);

                for (int r = 0; r < room.CombatPayload.Rules.Count; r++)
                {
                    CombatRoomRuleDefinition rule = room.CombatPayload.Rules[r];
                    bool hasSpeedKeyword = false;

                    for (int k = 0; k < rule.Keywords.Count; k++)
                    {
                        if (CombatEffectExecutor.TryParseKeywordToken(rule.Keywords[k], rule.Value, out string kwName, out _)
                            && CombatEffectExecutor.IsBattleStartOnlySpeedKeyword(kwName))
                        {
                            hasSpeedKeyword = true;
                        }
                    }

                    if (!string.IsNullOrEmpty(rule.Description)
                        && (rule.Description.Contains("速度提升")
                            || rule.Description.Contains("速度降低")
                            || rule.Description.Contains("kw_spd_up")
                            || rule.Description.Contains("kw_spd_down")))
                    {
                        hasSpeedKeyword = true;
                    }

                    if (hasSpeedKeyword)
                    {
                        speedKeywordRuleCount++;
                        Assert.AreEqual(
                            CombatTriggerTiming.OnBattleStart,
                            rule.Trigger,
                            $"Speed rule '{rule.RuleId}' in '{room.RoomId}' MUST trigger strictly on OnBattleStart.");
                    }
                }
            }

            Assert.AreEqual(3, speedKeywordRuleCount, "Expected exactly 3 speed rules across Battle/Elite/Boss rooms, all on OnBattleStart.");
        }
    }
}
