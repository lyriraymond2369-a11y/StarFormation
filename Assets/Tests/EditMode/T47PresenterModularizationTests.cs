using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Draft;
using StarGrid.Core.Effects;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using StarGrid.UI;
using StarGrid.UI.Rooms;
using UnityEngine;

namespace StarGrid.Tests.EditMode
{
    /// <summary>
    /// T47 GameSessionPresenter 拆分 4 个 sealed partial 文件的最小回归验收测试：
    /// 1) 类签名与全部关键 [SerializeField] 字段完整性；
    /// 2) 核心页面状态切换、ActivePageChanged 事件与种子化新局初始化；
    /// 3) 选关流转与房间会话激活/完成闭环；
    /// 4) 跨 partial 文件的静态规则、Buff 池、轨迹样式与前排保底辅助方法一致性。
    /// </summary>
    [TestFixture]
    public sealed class T47PresenterModularizationTests
    {
        private static readonly string SampleRoomsDirectory =
            Path.GetFullPath(Path.Combine("Assets", "Resources", "Data", "Rooms"));

        [TearDown]
        public void TearDown()
        {
            RoomDatabase.ResetDefault();
        }

        [Test]
        public void SerializedFieldsAndClassContract_PreservedAfterPartialSplit()
        {
            Type presenterType = typeof(GameSessionPresenter);
            Assert.AreEqual("StarGrid.UI", presenterType.Namespace);
            Assert.IsTrue(presenterType.IsPublic, "GameSessionPresenter must remain public.");
            Assert.IsTrue(presenterType.IsSealed, "GameSessionPresenter must remain sealed.");
            Assert.IsTrue(typeof(MonoBehaviour).IsAssignableFrom(presenterType), "GameSessionPresenter must inherit MonoBehaviour.");

            var expectedFields = new Dictionary<string, Type>(StringComparer.Ordinal)
            {
                { "mainBattleView", typeof(MainBattleView) },
                { "startPageView", typeof(StartPageView) },
                { "settingsPanelView", typeof(SettingsPanelView) },
                { "characterInfoPageView", typeof(CharacterInfoPageView) },
                { "enemyDetailPageView", typeof(EnemyDetailPageView) },
                { "mainPageRoot", typeof(GameObject) },
                { "nodeMapPageView", typeof(NodeMapPageView) },
                { "useLargeNodeMapByDefault", typeof(bool) },
                { "defaultMapConfigId", typeof(string) },
                { "nextNodeChoicePageView", typeof(NextNodeChoicePageView) },
                { "rewardPageView", typeof(RewardPageView) },
                { "eventPageView", typeof(EventPageView) },
                { "shopPageView", typeof(ShopPageView) },
                { "restPageView", typeof(RestPageView) },
                { "bgmController", typeof(BgmController) },
                { "mainMenuBgmClip", typeof(AudioClip) },
                { "sfxController", typeof(SfxController) },
                { "attackTrajectoryVfx", typeof(AttackTrajectoryVfx) },
                { "elementReactionVfx", typeof(ElementReactionVfx) },
                { "statusEffectVfx", typeof(StatusEffectVfx) },
                { "maxRoundsPerBattle", typeof(int) }
            };

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            foreach (KeyValuePair<string, Type> expected in expectedFields)
            {
                FieldInfo field = presenterType.GetField(expected.Key, flags);
                Assert.IsNotNull(field, $"Missing serialized field: {expected.Key}");
                Assert.AreEqual(expected.Value, field.FieldType, $"Unexpected field type for: {expected.Key}");
                Assert.IsTrue(
                    Attribute.IsDefined(field, typeof(SerializeField)),
                    $"Field must keep [SerializeField]: {expected.Key}");
            }
        }

        [Test]
        public void CoreStateAndPageRouting_PreservesEventsAndSeededRunInitialization()
        {
            var host = new GameObject("T47_Presenter_CoreState");
            try
            {
                GameSessionPresenter presenter = host.AddComponent<GameSessionPresenter>();
                var transitions = new List<(SessionPageType From, SessionPageType To)>();
                presenter.ActivePageChanged += (from, to) => transitions.Add((from, to));

                presenter.EnterStartPage();
                Assert.AreEqual(SessionPageType.Start, presenter.ActivePage);

                presenter.SwitchActivePage(SessionPageType.Battle);
                Assert.AreEqual(SessionPageType.Battle, presenter.ActivePage);
                Assert.GreaterOrEqual(transitions.Count, 1);
                Assert.AreEqual((SessionPageType.Start, SessionPageType.Battle), transitions[transitions.Count - 1]);

                presenter.StartStepChoiceRun(NextNodeChoiceConfig.Default.WithSeed(2026047));
                Assert.AreEqual(2026047, presenter.LastSessionSeed);
                Assert.AreEqual(GameSessionPresenter.StarterTeamSize, presenter.PlayerRoster.Count);
                Assert.IsTrue(presenter.IsStepChoiceMode);
                Assert.IsFalse(presenter.IsNodeMapMode);
                Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void StepChoiceAndRoomFlow_StartsCombatRoomAndTransitionsToNextChoices()
        {
            Assert.IsTrue(Directory.Exists(SampleRoomsDirectory), $"Missing rooms directory: {SampleRoomsDirectory}");
            RoomDatabase db = RoomDatabaseJsonLoader.LoadFromDirectory(SampleRoomsDirectory, "*.json", recursive: true);

            var host = new GameObject("T47_Presenter_RoomFlow");
            try
            {
                GameSessionPresenter presenter = host.AddComponent<GameSessionPresenter>();
                presenter.SetRoomUiRouter(new RoomUiRouter(db, RoomRegistry.CreateDefault()));

                presenter.StartStepChoiceRun(NextNodeChoiceConfig.Default.WithSeed(4701));
                Assert.IsTrue(presenter.IsStepChoiceMode);
                Assert.IsNotNull(presenter.RunStepController);
                Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);
                Assert.AreEqual(1, presenter.RunStepController.CurrentChoices.Count);

                MapNodeData layer1Node = presenter.RunStepController.CurrentChoices[0];
                Assert.AreEqual(MapNodeType.Battle, layer1Node.NodeType);
                Assert.IsTrue(presenter.TrySelectNextNodeChoice(layer1Node.NodeId));
                Assert.AreEqual(SessionPageType.Battle, presenter.ActivePage);
                Assert.IsNotNull(presenter.ActiveRoomSession);
                Assert.IsNotNull(presenter.ActiveCombatRoomAdapter);

                RoomSession activeSession = presenter.ActiveRoomSession;
                Assert.IsTrue(presenter.CompleteActiveStepNodeAndShowNextChoices());
                Assert.IsTrue(activeSession.IsCompleted);
                Assert.IsNull(presenter.ActiveRoomSession);
                Assert.AreEqual(SessionPageType.NextNodeChoice, presenter.ActivePage);
                Assert.GreaterOrEqual(presenter.RunStepController.CurrentChoices.Count, 2);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void BattleFlowAndStaticHelpers_RemainConsistentAcrossPartialFiles()
        {
            string gameRules = GameSessionPresenter.BuildGameRulesDescription();
            Assert.IsFalse(string.IsNullOrWhiteSpace(gameRules));
            StringAssert.Contains("核心对战规则", gameRules);

            string stage1Rules = GameSessionPresenter.BuildStageRulesDescription(1);
            Assert.IsFalse(string.IsNullOrWhiteSpace(stage1Rules));

            IReadOnlyList<BuffDefinition> buffPool = GameSessionPresenter.BuildSessionBuffPool();
            Assert.IsNotNull(buffPool);
            Assert.GreaterOrEqual(buffPool.Count, 18);

            EffectResolver resolver = GameSessionPresenter.BuildEffectResolverFromActiveBuffs(new[] { buffPool[0] });
            Assert.IsNotNull(resolver);

            Assert.AreEqual(AttackTrajectoryStyle.PlayerBasic, GameSessionPresenter.ResolveAttackTrajectoryStyle(null));

            IReadOnlyList<UnitTemplate> starter = GameSessionPresenter.RollStarterRosterWithFrontlineGuarantee(
                CharacterTemplateCatalog.Default.CreateUnitTemplates(),
                new SeededRandomSource(4747),
                config: null,
                starterCount: GameSessionPresenter.StarterTeamSize);
            Assert.AreEqual(GameSessionPresenter.StarterTeamSize, starter.Count);
        }
    }
}
