using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using StarGrid.Core.Stage;
using StarGrid.UI;
using StarGrid.UI.Rooms;
using UnityEngine;
using UnityEngine.TestTools;

namespace StarGrid.Tests.EditMode
{
    [TestFixture]
    public sealed class T312RoomRuleAndBossPhaseIntegrationTests
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private GameObject _hostObject;
        private GameSessionPresenter _presenter;

        [SetUp]
        public void SetUp()
        {
            _hostObject = new GameObject("T312_GameSessionPresenterHost");
            _presenter = _hostObject.AddComponent<GameSessionPresenter>();

            IGameConfig config = GameConfig.Default;
            var random = new SeededRandomSource(20261227);
            var buffSystem = new BuffSystem(Array.Empty<BuffDefinition>(), random);
            var battleBuffRuntime = new BattleBuffRuntime(buffSystem);

            SetPrivateField(_presenter, "_config", config);
            SetPrivateField(_presenter, "_random", random);
            SetPrivateField(_presenter, "_buffSystem", buffSystem);
            SetPrivateField(_presenter, "_battleBuffRuntime", battleBuffRuntime);
        }

        [TearDown]
        public void TearDown()
        {
            if (_hostObject != null)
            {
                UnityEngine.Object.DestroyImmediate(_hostObject);
                _hostObject = null;
                _presenter = null;
            }

            RoomDatabase.ResetDefault();
            BossPhaseProfileCatalog.ResetDefault();
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}.");
            field.SetValue(target, value);
        }

        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, PrivateInstance);
            Assert.IsNotNull(field, $"Field '{fieldName}' not found on {target.GetType().Name}.");
            return (T)field.GetValue(target);
        }

        private static void InvokePrivateMethod(object target, string methodName, params object[] args)
        {
            MethodInfo method = target.GetType().GetMethod(methodName, PrivateInstance);
            Assert.IsNotNull(method, $"Method '{methodName}' not found on {target.GetType().Name}.");
            method.Invoke(target, args);
        }

        private static BattleResult InvokeSimulateBattle(GameSessionPresenter presenter)
        {
            MethodInfo method = typeof(GameSessionPresenter).GetMethod("SimulateCurrentStageBattle", PrivateInstance);
            Assert.IsNotNull(method, "Method 'SimulateCurrentStageBattle' not found on GameSessionPresenter.");
            return (BattleResult)method.Invoke(presenter, null);
        }

        private void SetupCombatRoomWithRules(
            string roomId,
            MapNodeType nodeType,
            IReadOnlyList<CombatRoomRuleDefinition> rules,
            string bossPhaseProfileId = null)
        {
            var payload = new CombatRoomPayload(
                enemySlots: new[] { new CombatEnemySlot(4, "BOSS_九重齿轮主脑") },
                rewardTier: nodeType,
                bossPhaseProfileId: bossPhaseProfileId,
                rules: rules);

            var room = new RoomDefinition(
                roomId: roomId,
                displayName: roomId,
                nodeType: nodeType,
                layerMin: 1,
                layerMax: 12,
                weight: 100,
                combatPayload: payload);

            var database = new RoomDatabase(new[] { room });
            var router = new RoomUiRouter(database, RoomRegistry.CreateDefault());
            _presenter.SetRoomUiRouter(router);

            Assert.IsTrue(router.TryStartRoom(nodeType, layer: 3, seed: 42, preferredRoomId: roomId, out RoomSession session));
            SetPrivateField(_presenter, "_activeRoomSession", session);
            SetPrivateField(_presenter, "_activeCombatRoomAdapter", new CombatRoomUiAdapter(session, router));
        }

        [Test]
        public void T312_01_SimulateCurrentStageBattle_AppliesActiveRoomRuleShieldToPlayers()
        {
            var shieldRule = new CombatRoomRuleDefinition(
                ruleId: "RULE_T312_OPENING_SHIELD",
                displayName: "测试开局护盾",
                trigger: CombatTriggerTiming.OnBattleStart,
                effectKind: RoomRuleEffectKind.ApplyShield,
                targetScope: "AllAliveAllies",
                value: 300.0,
                isEnabled: true);

            SetupCombatRoomWithRules("ROOM_T312_SHIELD", MapNodeType.Battle, new[] { shieldRule });

            var playerUnits = GetPrivateField<List<ICharacterBase>>(_presenter, "_playerUnits");
            var enemyUnits = GetPrivateField<List<ICharacterBase>>(_presenter, "_enemyUnits");
            var random = GetPrivateField<IRandomSource>(_presenter, "_random");

            playerUnits.Clear();
            enemyUnits.Clear();
            var player = new CharacterBase(RoleType.Tank, TeamSide.Player, 1, random, "P_T312", maxHpOverride: 100, attackOverride: 120, defenseOverride: 10, speedOverride: 20);
            var enemy = new CharacterBase(RoleType.DPS, TeamSide.Enemy, 1, random, "E_T312", maxHpOverride: 50, attackOverride: 25, defenseOverride: 5, speedOverride: 10);
            playerUnits.Add(player);
            enemyUnits.Add(enemy);

            BattleResult result = InvokeSimulateBattle(_presenter);

            Assert.AreEqual(BattleOutcome.PlayerWin, result.Outcome);
            Assert.AreEqual(1, _presenter.LastRegisteredRoomRuleHookIds.Count);
            Assert.AreEqual("room_rule:RULE_T312_OPENING_SHIELD", _presenter.LastRegisteredRoomRuleHookIds[0]);
            Assert.AreEqual(300, player.CurrentShield, "OnBattleStart ApplyShield room rule must grant 300 shield to player before enemy acts.");
            Assert.AreEqual(0, _presenter.LastRoomRuleDiagnostics.Count);
        }

        [Test]
        public void T312_02_SimulateCurrentStageBattle_UnimplementedRuleLogsDiagnosticWithoutThrowing()
        {
            var roomsDir = Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms"));
            RoomDatabase realDb = RoomDatabaseJsonLoader.LoadFromDirectory(roomsDir, "*.json", recursive: true);
            var router = new RoomUiRouter(realDb, RoomRegistry.CreateDefault());
            _presenter.SetRoomUiRouter(router);

            Assert.IsTrue(router.TryStartRoom(MapNodeType.Boss, layer: 3, seed: 99, preferredRoomId: "ROOM_BOSS_S3_九重齿轮主脑", out RoomSession bossSession));
            SetPrivateField(_presenter, "_activeRoomSession", bossSession);
            SetPrivateField(_presenter, "_activeCombatRoomAdapter", new CombatRoomUiAdapter(bossSession, router));

            var playerUnits = GetPrivateField<List<ICharacterBase>>(_presenter, "_playerUnits");
            var enemyUnits = GetPrivateField<List<ICharacterBase>>(_presenter, "_enemyUnits");
            var random = GetPrivateField<IRandomSource>(_presenter, "_random");

            playerUnits.Clear();
            enemyUnits.Clear();
            playerUnits.Add(new CharacterBase(RoleType.DPS, TeamSide.Player, 1, random, "P_T312_BOSS", maxHpOverride: 500, attackOverride: 600, defenseOverride: 10, speedOverride: 30));
            enemyUnits.Add(new CharacterBase(RoleType.Tank, TeamSide.Enemy, 1, random, "E_T312_BOSS", maxHpOverride: 100, attackOverride: 10, defenseOverride: 5, speedOverride: 5));

            LogAssert.ignoreFailingMessages = true;
            try
            {
                BattleResult result = InvokeSimulateBattle(_presenter);
                Assert.AreEqual(BattleOutcome.PlayerWin, result.Outcome);
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
            }

            Assert.AreEqual(1, _presenter.LastRegisteredRoomRuleHookIds.Count);
            Assert.AreEqual("room_rule:RULE_OVERMIND_GEAR_SYNC", _presenter.LastRegisteredRoomRuleHookIds[0]);
            Assert.GreaterOrEqual(_presenter.LastRoomRuleDiagnostics.Count, 1);
            StringAssert.Contains("RULE_OVERMIND_GEAR_SYNC", _presenter.LastRoomRuleDiagnostics[0]);
        }

        [Test]
        public void T312_03_BuildEnemyUnitsForStage_ResolvesCustomBossPhaseProfileFromCatalog()
        {
            var customDto = new BossPhaseConfigDto(
                bossUnitId: "BOSS_九重齿轮主脑",
                phase1MinHpRatio: 0.80,
                phase2MinHpRatio: 0.40,
                phase2DodgeOnEvenRounds: false,
                overloadStacksPerRound: 2,
                overloadDamageRatioPerStack: 0.10);

            var customCatalog = new BossPhaseProfileCatalog(new[]
            {
                new BossPhaseProfileDefinition("BOSS_PROFILE_CUSTOM_T312", "自定义测试档", "用于验证 T31.2 注入", customDto)
            });

            _presenter.SetBossPhaseCatalog(customCatalog);
            SetupCombatRoomWithRules(
                roomId: "ROOM_T312_CUSTOM_BOSS",
                nodeType: MapNodeType.Boss,
                rules: Array.Empty<CombatRoomRuleDefinition>(),
                bossPhaseProfileId: "BOSS_PROFILE_CUSTOM_T312");

            InvokePrivateMethod(_presenter, "BuildEnemyUnitsForStage", 3);

            Assert.AreEqual("BOSS_PROFILE_CUSTOM_T312", _presenter.LastAppliedBossPhaseProfileId);
            Assert.AreSame(customDto, _presenter.LastAppliedBossPhaseConfig);

            var controller = GetPrivateField<BossPhaseController>(_presenter, "_bossPhaseController");
            var boss = GetPrivateField<ICharacterBase>(_presenter, "_currentBoss");
            Assert.IsNotNull(controller);
            Assert.IsNotNull(boss);

            // 自定义 P1 下限为 0.80：扣掉 25% 血量后（剩余 75%），应立即进入 Phase2（默认 0.66 阈值下仍为 Phase1）
            boss.TakeDamage((int)(boss.MaxHp * 0.25));
            Assert.AreEqual(BossPhase.Phase2, controller.EvaluatePhase());
        }

        [Test]
        public void T312_04_BuildEnemyUnitsForStage_UnknownBossPhaseProfileFallsBackAndRecordsDiagnostic()
        {
            SetupCombatRoomWithRules(
                roomId: "ROOM_T312_MISSING_PROFILE",
                nodeType: MapNodeType.Boss,
                rules: Array.Empty<CombatRoomRuleDefinition>(),
                bossPhaseProfileId: "BOSS_PROFILE_DOES_NOT_EXIST");

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("BOSS_PROFILE_DOES_NOT_EXIST"));
            InvokePrivateMethod(_presenter, "BuildEnemyUnitsForStage", 3);

            Assert.AreEqual("BOSS_PROFILE_DOES_NOT_EXIST", _presenter.LastAppliedBossPhaseProfileId);
            Assert.IsNull(_presenter.LastAppliedBossPhaseConfig);
            Assert.GreaterOrEqual(_presenter.LastRoomRuleDiagnostics.Count, 1);
            StringAssert.Contains("BOSS_PROFILE_DOES_NOT_EXIST", _presenter.LastRoomRuleDiagnostics[0]);

            var controller = GetPrivateField<BossPhaseController>(_presenter, "_bossPhaseController");
            var boss = GetPrivateField<ICharacterBase>(_presenter, "_currentBoss");
            boss.TakeDamage((int)(boss.MaxHp * 0.25));
            Assert.AreEqual(BossPhase.Phase1, controller.EvaluatePhase(), "Unknown profile must fall back to default 0.66 threshold.");
        }
    }
}
