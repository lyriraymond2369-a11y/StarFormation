using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T10 纯 C# 基建 EditMode 单元测试：
    /// 1) GameSettings 设置 DTO、校验器、安全钳制与 JSON 往返序列化；
    /// 2) Revive(int hp) 复活语义边界与 BattlePipeline / RowPriorityTargetSelector / BattleBuffRuntime 联动验证。
    /// </summary>
    [TestFixture]
    public class T10GameSettingsAndReviveTests
    {
        private sealed class RawSettingsStub : IGameSettings
        {
            public float MasterVolume { get; set; }
            public float BgmVolume { get; set; }
            public float SfxVolume { get; set; }
            public int ResolutionWidth { get; set; }
            public int ResolutionHeight { get; set; }
            public bool IsFullscreen { get; set; }
            public int BattleSpeedMultiplier { get; set; }
        }

        private static ICharacterBase CreateFixedUnit(
            string id,
            TeamSide side,
            int slotIndex,
            int maxHp = 100,
            int attack = 20,
            int defense = 0,
            int speed = 10)
        {
            return new CharacterBase(
                RoleType.Balanced,
                side,
                slotIndex,
                randomSource: new SeededRandomSource(1001),
                instanceId: id,
                maxHpOverride: maxHp,
                attackOverride: attack,
                defenseOverride: defense,
                speedOverride: speed);
        }

        // ==================================================================
        // Part 1: GameSettings & GameSettingsValidator
        // ==================================================================

        [Test]
        public void GameSettings_Default_HasSafe16By10ValuesAndPassesValidation()
        {
            IGameSettings settings = GameSettings.Default;

            Assert.AreEqual(1f, settings.MasterVolume);
            Assert.AreEqual(0.8f, settings.BgmVolume);
            Assert.AreEqual(1f, settings.SfxVolume);
            Assert.AreEqual(1920, settings.ResolutionWidth);
            Assert.AreEqual(1200, settings.ResolutionHeight);
            Assert.IsFalse(settings.IsFullscreen);
            Assert.AreEqual(1, settings.BattleSpeedMultiplier);

            GameSettingsValidationResult validation = GameSettingsValidator.Validate(settings);
            Assert.IsTrue(validation.IsValid);
            Assert.AreEqual(0, validation.Errors.Count);
        }

        [Test]
        public void GameSettings_Supported16By10ResolutionsAndSpeeds_ArePreserved()
        {
            var compact = new GameSettings(
                masterVolume: 0.5f,
                bgmVolume: 0.25f,
                sfxVolume: 0.75f,
                resolutionWidth: 1440,
                resolutionHeight: 900,
                isFullscreen: true,
                battleSpeedMultiplier: 2);

            Assert.AreEqual(0.5f, compact.MasterVolume);
            Assert.AreEqual(0.25f, compact.BgmVolume);
            Assert.AreEqual(0.75f, compact.SfxVolume);
            Assert.AreEqual(1440, compact.ResolutionWidth);
            Assert.AreEqual(900, compact.ResolutionHeight);
            Assert.IsTrue(compact.IsFullscreen);
            Assert.AreEqual(2, compact.BattleSpeedMultiplier);
            Assert.IsTrue(GameSettingsValidator.Validate(compact).IsValid);

            GameSettings fast = compact.WithResolution(1920, 1200).WithBattleSpeed(4).WithFullscreen(false);
            Assert.AreEqual(1920, fast.ResolutionWidth);
            Assert.AreEqual(1200, fast.ResolutionHeight);
            Assert.AreEqual(4, fast.BattleSpeedMultiplier);
            Assert.IsFalse(fast.IsFullscreen);
            // 验证不可变性：原实例不受影响
            Assert.AreEqual(1440, compact.ResolutionWidth);
            Assert.AreEqual(2, compact.BattleSpeedMultiplier);
            Assert.IsTrue(compact.IsFullscreen);
        }

        [Test]
        public void GameSettings_OutOfRangeVolumes_AreClampedSafely()
        {
            var lowHigh = new GameSettings(
                masterVolume: -0.5f,
                bgmVolume: 2.5f,
                sfxVolume: float.NegativeInfinity);

            Assert.AreEqual(0f, lowHigh.MasterVolume);
            Assert.AreEqual(1f, lowHigh.BgmVolume);
            Assert.AreEqual(0f, lowHigh.SfxVolume);

            var special = new GameSettings(
                masterVolume: float.NaN,
                bgmVolume: float.PositiveInfinity,
                sfxVolume: float.NaN);

            Assert.AreEqual(GameSettingsValidator.DefaultMasterVolume, special.MasterVolume);
            Assert.AreEqual(1f, special.BgmVolume);
            Assert.AreEqual(GameSettingsValidator.DefaultSfxVolume, special.SfxVolume);
        }

        [TestCase(1920, 1080)]
        [TestCase(1280, 720)]
        [TestCase(800, 600)]
        [TestCase(0, 0)]
        [TestCase(-1920, 1200)]
        [TestCase(1920, 900)]
        public void GameSettings_UnsupportedResolution_FallsBackToDefault1920x1200(int width, int height)
        {
            Assert.IsFalse(GameSettingsValidator.IsSupportedResolution(width, height));

            var settings = new GameSettings(resolutionWidth: width, resolutionHeight: height);
            Assert.AreEqual(1920, settings.ResolutionWidth);
            Assert.AreEqual(1200, settings.ResolutionHeight);
        }

        [TestCase(-5, 1)]
        [TestCase(0, 1)]
        [TestCase(1, 1)]
        [TestCase(2, 2)]
        [TestCase(3, 2)]
        [TestCase(4, 4)]
        [TestCase(8, 4)]
        [TestCase(int.MaxValue, 4)]
        public void GameSettings_BattleSpeed_ClampsToAllowedTiers(int rawSpeed, int expected)
        {
            var settings = new GameSettings(battleSpeedMultiplier: rawSpeed);
            Assert.AreEqual(expected, settings.BattleSpeedMultiplier);
            Assert.AreEqual(expected, GameSettingsValidator.ClampBattleSpeed(rawSpeed));
        }

        [Test]
        public void GameSettingsValidator_ValidateRawAndSanitize_ReportsErrorsAndRepairsInvalidStub()
        {
            var rawInvalid = new RawSettingsStub
            {
                MasterVolume = -0.1f,
                BgmVolume = float.NaN,
                SfxVolume = 1.5f,
                ResolutionWidth = 1920,
                ResolutionHeight = 1080,
                IsFullscreen = true,
                BattleSpeedMultiplier = 3
            };

            GameSettingsValidationResult result = GameSettingsValidator.Validate(rawInvalid);
            Assert.IsFalse(result.IsValid);
            Assert.AreEqual(5, result.Errors.Count, "应检出全部 5 项违规（3 音量 + 分辨率 + 倍速）。");

            GameSettings sanitized = GameSettingsValidator.Sanitize(rawInvalid);
            Assert.AreEqual(0f, sanitized.MasterVolume);
            Assert.AreEqual(GameSettingsValidator.DefaultBgmVolume, sanitized.BgmVolume);
            Assert.AreEqual(1f, sanitized.SfxVolume);
            Assert.AreEqual(1920, sanitized.ResolutionWidth);
            Assert.AreEqual(1200, sanitized.ResolutionHeight);
            Assert.IsTrue(sanitized.IsFullscreen);
            Assert.AreEqual(2, sanitized.BattleSpeedMultiplier);
            Assert.IsTrue(GameSettingsValidator.Validate(sanitized).IsValid);

            Assert.IsFalse(GameSettingsValidator.Validate(null).IsValid);
            Assert.AreEqual(GameSettings.Default, GameSettingsValidator.Sanitize(null));
        }

        [Test]
        public void GameSettings_JsonRoundTrip_PreservesExactValues()
        {
            GameSettings[] cases =
            {
                GameSettings.Default,
                new GameSettings(0f, 0f, 0f, 1440, 900, true, 4),
                new GameSettings(0.35f, 0.625f, 0.9f, 1920, 1200, false, 2),
                new GameSettings(1f, 0.5f, 0.125f, 1440, 900, true, 1)
            };

            for (int i = 0; i < cases.Length; i++)
            {
                GameSettings original = cases[i];
                string json = original.ToJson();

                Assert.IsTrue(GameSettings.TryFromJson(json, out GameSettings restored), $"Case {i} should parse cleanly: {json}");
                Assert.AreEqual(original, restored);
                Assert.AreEqual(json, restored.ToJson(), "再次序列化结果应完全一致。");
            }
        }

        [Test]
        public void GameSettings_FromJson_ClampsOutOfRangeAndIgnoresUnknownFields()
        {
            const string json = "{"
                + "\"masterVolume\": 1.8, "
                + "\"bgmVolume\": -0.25, "
                + "\"resolutionWidth\": 1280, "
                + "\"resolutionHeight\": 720, "
                + "\"isFullscreen\": true, "
                + "\"battleSpeedMultiplier\": 9, "
                + "\"futureNested\": {\"a\": [1, 2, 3]}, "
                + "\"futureFlag\": \"ok\""
                + "}";

            Assert.IsTrue(GameSettings.TryFromJson(json, out GameSettings parsed));
            Assert.AreEqual(1f, parsed.MasterVolume);
            Assert.AreEqual(0f, parsed.BgmVolume);
            Assert.AreEqual(GameSettingsValidator.DefaultSfxVolume, parsed.SfxVolume, "缺失字段应回退安全默认值。");
            Assert.AreEqual(1920, parsed.ResolutionWidth);
            Assert.AreEqual(1200, parsed.ResolutionHeight);
            Assert.IsTrue(parsed.IsFullscreen);
            Assert.AreEqual(4, parsed.BattleSpeedMultiplier);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        [TestCase("not-json")]
        [TestCase("[]")]
        [TestCase("{\"masterVolume\": \"loud\"}")]
        [TestCase("{\"resolutionWidth\": 1920.5}")]
        [TestCase("{\"isFullscreen\": 1}")]
        [TestCase("{\"masterVolume\": 0.5")]
        public void GameSettings_MalformedJson_ReturnsFalseAndFallsBackToDefault(string malformed)
        {
            Assert.IsFalse(GameSettings.TryFromJson(malformed, out GameSettings parsed));
            Assert.AreEqual(GameSettings.Default, parsed);
            Assert.AreEqual(GameSettings.Default, GameSettings.FromJsonOrDefault(malformed));
        }

        [Test]
        public void GameSettings_EncapsulationAndZeroUnityEngineDependency_Holds()
        {
            Assembly coreAssembly = typeof(GameSettings).Assembly;
            Assert.AreEqual("StarGrid.Core", coreAssembly.GetName().Name);

            bool referencesUnityEngine = coreAssembly
                .GetReferencedAssemblies()
                .Any(a => a.Name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase));
            Assert.IsFalse(referencesUnityEngine, "StarGrid.Core 不得引用 UnityEngine。");

            FieldInfo[] fields = typeof(GameSettings).GetFields(
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (FieldInfo field in fields)
            {
                if (field.IsLiteral && !field.IsInitOnly)
                {
                    continue;
                }

                Assert.IsTrue(field.IsPrivate, $"GameSettings 字段 {field.Name} 必须为 private。");
            }

            PropertyInfo[] props = typeof(GameSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance);
            foreach (PropertyInfo prop in props)
            {
                Assert.IsNull(prop.GetSetMethod(nonPublic: false), $"GameSettings 属性 {prop.Name} 不应暴露 public setter。");
            }
        }

        // ==================================================================
        // Part 2: Revive(int hp) 语义边界（CharacterBase / IAttribute / ICharacterBase）
        // ==================================================================

        [TestCase(int.MinValue, 1)]
        [TestCase(-50, 1)]
        [TestCase(0, 1)]
        [TestCase(1, 1)]
        [TestCase(45, 45)]
        [TestCase(100, 100)]
        [TestCase(250, 100)]
        [TestCase(int.MaxValue, 100)]
        public void Revive_DeadUnit_RestoresAliveStateAndClampsHpToOneThroughMaxHp(int requestedHp, int expectedHp)
        {
            ICharacterBase unit = CreateFixedUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 100);
            unit.TakeDamage(100);
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(0, unit.CurrentHp);

            int hpChangedCount = 0;
            int prevHpCaptured = -1;
            int curHpCaptured = -1;
            int revivedCount = 0;
            int revivedHpCaptured = -1;
            int diedCount = 0;

            unit.HpChanged += (_, prev, cur) =>
            {
                hpChangedCount++;
                prevHpCaptured = prev;
                curHpCaptured = cur;
            };
            unit.Revived += (_, restored) =>
            {
                revivedCount++;
                revivedHpCaptured = restored;
            };
            unit.Died += _ => diedCount++;

            int actualRestored = unit.Revive(requestedHp);

            Assert.AreEqual(expectedHp, actualRestored);
            Assert.IsTrue(unit.IsAlive);
            Assert.AreEqual(expectedHp, unit.CurrentHp);
            Assert.AreEqual(1, hpChangedCount);
            Assert.AreEqual(0, prevHpCaptured);
            Assert.AreEqual(expectedHp, curHpCaptured);
            Assert.AreEqual(1, revivedCount);
            Assert.AreEqual(expectedHp, revivedHpCaptured);
            Assert.AreEqual(0, diedCount);
        }

        [TestCase(100, 50)]
        [TestCase(100, 0)]
        [TestCase(100, -10)]
        [TestCase(100, 999)]
        [TestCase(40, 80)]
        [TestCase(40, 10)]
        public void Revive_AliveUnit_HasNoSideEffects(int initialHp, int requestedHp)
        {
            ICharacterBase unit = CreateFixedUnit("p1", TeamSide.Player, slotIndex: 2, maxHp: 100);
            if (initialHp < 100)
            {
                unit.TakeDamage(100 - initialHp);
            }

            Assert.IsTrue(unit.IsAlive);
            Assert.AreEqual(initialHp, unit.CurrentHp);

            int hpChangedCount = 0;
            int revivedCount = 0;
            int diedCount = 0;
            unit.HpChanged += (_, __, ___) => hpChangedCount++;
            unit.Revived += (_, __) => revivedCount++;
            unit.Died += _ => diedCount++;

            int result = unit.Revive(requestedHp);

            Assert.AreEqual(0, result);
            Assert.IsTrue(unit.IsAlive);
            Assert.AreEqual(initialHp, unit.CurrentHp);
            Assert.AreEqual(0, hpChangedCount);
            Assert.AreEqual(0, revivedCount);
            Assert.AreEqual(0, diedCount);
        }

        [Test]
        public void Revive_RestoresTurnLifecycleHealAndSecondDeathNotification()
        {
            ICharacterBase unit = CreateFixedUnit("p1", TeamSide.Player, slotIndex: 3, maxHp: 100);

            int diedCount = 0;
            int turnStartedCount = 0;
            int turnEndedCount = 0;
            unit.Died += _ => diedCount++;
            unit.TurnStarted += _ => turnStartedCount++;
            unit.TurnEnded += _ => turnEndedCount++;

            // 第一次阵亡
            unit.TakeDamage(100);
            Assert.AreEqual(1, diedCount);
            unit.OnTurnStart();
            unit.OnTurnEnd();
            Assert.AreEqual(0, turnStartedCount);
            Assert.AreEqual(0, turnEndedCount);

            // 复活至 30 HP
            Assert.AreEqual(30, unit.Revive(30));
            Assert.AreEqual(20, unit.Heal(20));
            Assert.AreEqual(50, unit.CurrentHp);

            unit.OnTurnStart();
            unit.OnTurnEnd();
            Assert.AreEqual(1, turnStartedCount);
            Assert.AreEqual(1, turnEndedCount);

            // 再次阵亡应重新触发 Died
            unit.TakeDamage(50);
            Assert.IsFalse(unit.IsAlive);
            Assert.AreEqual(2, diedCount, "复活后再次阵亡应重新触发 Died 事件。");
        }

        [Test]
        public void Cleanup_RemovesRevivedSubscriptions()
        {
            ICharacterBase unit = CreateFixedUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 100);
            unit.TakeDamage(100);

            int revivedCount = 0;
            unit.Revived += (_, __) => revivedCount++;
            unit.Cleanup();

            Assert.AreEqual(50, unit.Revive(50));
            Assert.IsTrue(unit.IsAlive);
            Assert.AreEqual(0, revivedCount, "Cleanup 后不应再触发 Revived 事件。");
        }

        // ==================================================================
        // Part 3: Revive 与 BattlePipeline / RowPriorityTargetSelector / BattleBuffRuntime 集成
        // ==================================================================

        [Test]
        public void BattlePipeline_RevivedUnit_RejoinsNextRoundActionOrderTargetingAndAliveCheck_WithoutChangingFirstMover()
        {
            // 我方：
            // p_front（槽位 2，中横排前排，SPD=999，开战前已阵亡）
            // p_back（槽位 5，中横排中排，SPD=10，存活）
            // 敌方：
            // e_mid（槽位 5，中横排中排，SPD=50，存活，ATK=30）
            // 开战存活 SPD：我方=10，敌方=50 -> 本场固定 FirstMover = Enemy。
            ICharacterBase pFront = CreateFixedUnit("p_front", TeamSide.Player, slotIndex: 2, maxHp: 100, attack: 15, defense: 0, speed: 999);
            ICharacterBase pBack = CreateFixedUnit("p_back", TeamSide.Player, slotIndex: 5, maxHp: 50, attack: 10, defense: 0, speed: 10);
            ICharacterBase eMid = CreateFixedUnit("e_mid", TeamSide.Enemy, slotIndex: 5, maxHp: 300, attack: 30, defense: 0, speed: 50);

            pFront.TakeDamage(100);
            Assert.IsFalse(pFront.IsAlive);

            var pipeline = new BattlePipeline();
            pipeline.Initialize(new[] { pFront, pBack }, new[] { eMid });

            Assert.AreEqual(TeamSide.Enemy, pipeline.FirstMover, "开战时阵亡单位 999 SPD 不计入，应由敌方先手。");

            // Round 1：p_front 阵亡 -> e_mid 必须先手并打到 p_back（20 HP 剩余），随后仅 p_back 行动
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(1, pipeline.CurrentRound);
            Assert.AreEqual(TeamSide.Enemy, pipeline.FirstMover);

            List<BattleActionRecord> r1 = pipeline.ActionLog.Where(r => r.RoundIndex == 1).ToList();
            Assert.AreEqual(2, r1.Count);
            Assert.AreEqual("e_mid", r1[0].ActorId);
            Assert.AreEqual("p_back", r1[0].TargetId, "p_front 阵亡时，敌方槽位 5 应穿透命中我方槽位 5。");
            Assert.AreEqual("p_back", r1[1].ActorId);
            Assert.AreEqual(20, pBack.CurrentHp);

            // Round 1 与 Round 2 之间复活 p_front（SPD=999，槽位 2）
            Assert.AreEqual(60, pFront.Revive(60));
            Assert.IsTrue(pFront.IsAlive);

            // Round 2：
            // 1) FirstMover 绝不能被篡改（仍为 Enemy，尽管我方当前存活 SPD=1009 > 50）
            // 2) e_mid 先手攻击时，索敌器应重新命中复活后的前排槽位 2（p_front）
            // 3) 我方行动顺位按槽位升序恢复为 p_front(槽位 2) -> p_back(槽位 5)
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(2, pipeline.CurrentRound);
            Assert.AreEqual(TeamSide.Enemy, pipeline.FirstMover, "复活高 SPD 单位后绝不得篡改本场已固定的 FirstMover。");

            List<BattleActionRecord> r2 = pipeline.ActionLog.Where(r => r.RoundIndex == 2).ToList();
            Assert.AreEqual(3, r2.Count, "Round 2 应包含 e_mid、p_front、p_back 共 3 次出手。");
            Assert.AreEqual("e_mid", r2[0].ActorId, "敌方仍应保持先手。");
            Assert.AreEqual("p_front", r2[0].TargetId, "复活后的前排槽位 2 应立即重新参与索敌并承伤。");
            Assert.AreEqual(30, pFront.CurrentHp);
            Assert.AreEqual(20, pBack.CurrentHp, "p_back 不应在本回合受击。");
            Assert.AreEqual("p_front", r2[1].ActorId, "复活单位应按槽位升序排在槽位 5 之前出手。");
            Assert.AreEqual("p_back", r2[2].ActorId);
        }

        [Test]
        public void BattlePipeline_RevivedUnit_PreventsPrematureWipeoutWhenOtherAllyFalls()
        {
            // 我方 p1(槽位 1，HP 10) 与 p2(槽位 2，开战阵亡)，敌方 e1(槽位 1，ATK 20)
            ICharacterBase p1 = CreateFixedUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 40, attack: 5, defense: 0, speed: 50);
            ICharacterBase p2 = CreateFixedUnit("p2", TeamSide.Player, slotIndex: 2, maxHp: 100, attack: 5, defense: 0, speed: 1);
            ICharacterBase e1 = CreateFixedUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 200, attack: 20, defense: 0, speed: 10);

            p2.TakeDamage(100);
            var pipeline = new BattlePipeline();
            pipeline.Initialize(new[] { p1, p2 }, new[] { e1 });
            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover);

            // Round 1：p1 打 e1，e1 打 p1（p1 剩余 20 HP）
            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome);
            Assert.AreEqual(20, p1.CurrentHp);

            // 复活 p2（50 HP）
            Assert.AreEqual(50, p2.Revive(50));

            // Round 2：p1 打 e1 -> e1 击杀 p1（p1 阵亡）-> 因为 p2 已复活存活，战斗继续且 p2 出手
            Assert.IsTrue(pipeline.StepRound());
            Assert.IsFalse(p1.IsAlive);
            Assert.IsTrue(p2.IsAlive);
            Assert.AreEqual(BattleOutcome.Ongoing, pipeline.Outcome, "p2 复活存活，不应提前判定我方全灭。");

            List<BattleActionRecord> r2 = pipeline.ActionLog.Where(r => r.RoundIndex == 2).ToList();
            Assert.IsTrue(r2.Any(r => r.ActorId == "p2"), "p2 应在 Round 2 参与行动。");
        }

        [Test]
        public void BattlePipeline_EnemyReviveHighSpeed_DoesNotFlipPlayerFirstMover()
        {
            ICharacterBase p1 = CreateFixedUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 200, attack: 10, defense: 0, speed: 30);
            ICharacterBase e1 = CreateFixedUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 200, attack: 10, defense: 0, speed: 10);
            ICharacterBase e2 = CreateFixedUnit("e2", TeamSide.Enemy, slotIndex: 2, maxHp: 200, attack: 10, defense: 0, speed: 500);
            e2.TakeDamage(200);

            var pipeline = new BattlePipeline();
            pipeline.Initialize(new[] { p1 }, new[] { e1, e2 });
            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover);

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(120, e2.Revive(120));

            Assert.IsTrue(pipeline.StepRound());
            Assert.AreEqual(TeamSide.Player, pipeline.FirstMover, "敌方复活高 SPD 单位不得篡改我方先手。");

            List<BattleActionRecord> r2 = pipeline.ActionLog.Where(r => r.RoundIndex == 2).ToList();
            Assert.AreEqual("p1", r2[0].ActorId, "Round 2 仍应由我方先手。");
            Assert.IsTrue(r2.Any(r => r.ActorId == "e2"), "复活的敌方单位应在 Round 2 恢复出手。");
        }

        [Test]
        public void BattleBuffRuntime_RoundStartRegen_SkipsDeadUnitAndResumesAfterRevive()
        {
            var regenBuff = new BuffDefinition("test_regen_10", "回合续航", BuffEffectType.RoundStartRegenFlat, 10, "每回合回复 10 HP");
            var buffSystem = new BuffSystem(new[] { regenBuff }, new SeededRandomSource(42));
            buffSystem.RollChoices(1);
            Assert.IsTrue(buffSystem.ApplyChoice(regenBuff.BuffId));
            var runtime = new BattleBuffRuntime(buffSystem);

            ICharacterBase p1 = CreateFixedUnit("p1", TeamSide.Player, slotIndex: 1, maxHp: 100, attack: 5, defense: 0, speed: 20);
            ICharacterBase p2 = CreateFixedUnit("p2", TeamSide.Player, slotIndex: 2, maxHp: 100, attack: 5, defense: 0, speed: 10);
            ICharacterBase e1 = CreateFixedUnit("e1", TeamSide.Enemy, slotIndex: 1, maxHp: 300, attack: 1, defense: 0, speed: 5);

            p2.TakeDamage(100);
            var pipeline = new BattlePipeline(config: null, targetSelector: null, damageCalculator: null, buffHook: runtime);
            pipeline.Initialize(new[] { p1, p2 }, new[] { e1 });

            // Round 1：p2 阵亡，回合续航绝不能给 p2 回血
            Assert.IsTrue(pipeline.StepRound());
            Assert.IsFalse(p2.IsAlive);
            Assert.AreEqual(0, p2.CurrentHp);

            // 复活 p2 至 40 HP，Round 2 回合开始续航应恢复对其生效
            Assert.AreEqual(40, p2.Revive(40));
            Assert.IsTrue(pipeline.StepRound());
            Assert.Greater(p2.CurrentHp, 40, "复活后的单位应在下一回合恢复享受回合续航回血。");
        }
    }
}
