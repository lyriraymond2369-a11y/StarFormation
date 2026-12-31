using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Combat;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Map;
using StarGrid.Core.Relic;
using StarGrid.Core.Reward;
using StarGrid.Core.Rooms;
using StarGrid.Core.Stage;
using StarGrid.UI.Rooms;
using TMPro;
using UnityEngine;

namespace StarGrid.UI
{
    public sealed partial class GameSessionPresenter
    {
        /// <summary>
        /// 开启一轮全新的 T20 每层 2–3 选 1 闯关流程（主流程入口，取代原 DAG 路线图展示）。
        /// 第 1 层固定单起点 Battle，中间层每次产出 2–3 个不重复类型候选并内置 Event/Reward 保底计数器，末层固定唯一 Boss。
        /// </summary>
        public void StartStepChoiceRun(NextNodeChoiceConfig stepConfig = null)
        {
            NextNodeChoiceConfig effectiveConfig = stepConfig
                ?? NextNodeChoiceConfig.Default.WithSeed(Environment.TickCount ^ GetInstanceID());

            InitializeSessionCoreServices(effectiveConfig.Seed);

            _isNodeMapMode = false;
            _runMapController = null;
            _isStepChoiceMode = true;
            _runStepController = new RunStepController(effectiveConfig);
            _activeMapNode = null;
            _activeMapBattleContext = null;
            ClearActiveRoomState();
            _lastAppliedBattleSeed = 0;
            _shopPlaceholderCurrency = 120;

            nodeMapPageView?.SetVisible(false);
            EnsureIndependentPagesIfNeeded();
            RenderCurrentStepChoicesPage();
            SwitchActivePage(SessionPageType.NextNodeChoice);
        }

        /// <summary>
        /// 在 T20 每层选关模式下选中一个下一关候选节点并路由至对应的独立页面或战斗界面。
        /// </summary>
        public bool TrySelectNextNodeChoice(string nodeId)
        {
            if (!_isStepChoiceMode || _runStepController == null || _isBattlePlaying)
            {
                return false;
            }

            if (!_runStepController.TrySelectChoice(nodeId, out MapNodeData node))
            {
                return false;
            }

            _activeMapNode = node;
            StepChoiceNodeEntered?.Invoke(node);

            if (node.IsCombatNode)
            {
                MapBattleLaunchContext context = MapBattleLaunchContext.FromNode(node, _runStepController.TotalLayers);
                _activeMapBattleContext = context;
                _lastAppliedBattleSeed = context.BattleSeed;
                _random = new SeededRandomSource(context.BattleSeed);
                TryStartActiveRoom(node.NodeType, node.LayerIndex + 1, context.BattleSeed);

                MapBattleLaunching?.Invoke(context);

                SwitchActivePage(SessionPageType.Battle);
                PrepareMapCombatEncounter(context);
                return true;
            }

            _activeMapBattleContext = null;
            _random = new SeededRandomSource(node.BattleSeed);
            EnsureIndependentPagesIfNeeded();

            int layerNumber = node.LayerIndex + 1;
            int totalLayers = _runStepController.TotalLayers;

            switch (node.NodeType)
            {
                case MapNodeType.Reward:
                    TryStartActiveRoom(MapNodeType.Reward, layerNumber, node.BattleSeed);
                    OpenIndependentRewardPage(node.NodeType, layerNumber, totalLayers, "奖励节点", node);
                    return true;

                case MapNodeType.Event:
                    OpenEventRoomPage(layerNumber, totalLayers, node);
                    SwitchActivePage(SessionPageType.Event);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                case MapNodeType.Shop:
                    OpenShopRoomPage(layerNumber, totalLayers, node);
                    SwitchActivePage(SessionPageType.Shop);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                case MapNodeType.Rest:
                    OpenRestRoomPage(layerNumber, totalLayers, node);
                    SwitchActivePage(SessionPageType.Rest);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                default:
                    CompleteActiveStepNodeAndShowNextChoices();
                    return true;
            }
        }

        /// <summary>
        /// 完成当前 T20 每层选关节点并切换回独立选关页展示下一层 2–3 选 1 卡片。
        /// </summary>
        public bool CompleteActiveStepNodeAndShowNextChoices()
        {
            if (!_isStepChoiceMode || _runStepController == null || !_runStepController.IsNodeInProgress)
            {
                return false;
            }

            if (!_runStepController.CompleteCurrentNode())
            {
                return false;
            }

            CompleteActiveCombatRoomIfPending(victory: true);
            ClearActiveRoomState();
            _activeMapNode = null;
            _activeMapBattleContext = null;

            mainBattleView?.HideAllModals();
            attackTrajectoryVfx?.ClearAll();
            elementReactionVfx?.ClearAll();
            statusEffectVfx?.ClearAll();
            sfxController?.ClearAll();
            mainBattleView?.ResetAllCombatFeedback();
            mainBattleView?.SetCombatHudVisible(false);
            mainBattleView?.HideUnitHoverTooltip();
            mainBattleView?.ClearAllActingHighlights();

            EnsureIndependentPagesIfNeeded();
            RenderCurrentStepChoicesPage();
            SwitchActivePage(SessionPageType.NextNodeChoice);
            return true;
        }

        /// <summary>
        /// 按 MapConfigCatalog 中的 <paramref name="mapId"/> 开启一轮大地图闯关流程。
        /// </summary>
        public void StartNodeMapRunById(string mapId, int? seed = null)
        {
            int effectiveSeed = seed ?? (Environment.TickCount ^ GetInstanceID());
            IMapConfig resolved = !string.IsNullOrWhiteSpace(mapId)
                && MapConfigCatalog.Default.TryGetById(mapId, out MapConfigDefinition def)
                ? def.WithSeed(effectiveSeed)
                : ResolveDefaultMapConfig(effectiveSeed);

            StartNodeMapRun(resolved);
            if (!string.IsNullOrWhiteSpace(mapId))
            {
                _runProgression.TrySetCurrentActById(mapId);
            }
        }

        private IMapConfig ResolveDefaultMapConfig(int seed)
        {
            if (useLargeNodeMapByDefault
                && MapConfigCatalog.Default.TryGetById(defaultMapConfigId, out MapConfigDefinition def))
            {
                return def.WithSeed(seed);
            }

            return MapConfig.Default.WithSeed(seed);
        }

        /// <summary>
        /// 开启一轮全新的 T17/T32.1 Roguelike 节点地图闯关流程。
        /// 显式传入 <paramref name="mapConfig"/> 时严格使用该配置（完整兼容 6 层旧路径）；
        /// 未传入时按 <see cref="UseLargeNodeMapByDefault"/> 从 <see cref="MapConfigCatalog"/> 读取大地图配置或回退 6 层默认配置。
        /// </summary>
        public void StartNodeMapRun(IMapConfig mapConfig = null)
        {
            IMapConfig effectiveConfig = mapConfig
                ?? ResolveDefaultMapConfig(Environment.TickCount ^ GetInstanceID());

            InitializeSessionCoreServices(effectiveConfig.Seed);

            var generator = new RunMapGenerator();
            RunMapData mapData = generator.Generate(effectiveConfig);
            _runMapController = new RunMapController(mapData);
            _isNodeMapMode = true;
            _isStepChoiceMode = false;
            _runStepController = null;
            _activeMapNode = null;
            _activeMapBattleContext = null;
            ClearActiveRoomState();
            _lastAppliedBattleSeed = 0;

            HideAllIndependentPages();
            UpdateBgmForPage(SessionPageType.NextNodeChoice);
            mainBattleView?.SetBattleSceneHudVisible(false);
            SetMainPageRootVisibleForMap(false);
            if (nodeMapPageView != null)
            {
                nodeMapPageView.InitializeIfNeeded();
                nodeMapPageView.HidePlaceholderModal();
                nodeMapPageView.RenderMap(_runMapController);
                nodeMapPageView.SetVisible(true);
            }
        }

        /// <summary>
        /// 尝试进入节点地图中的目标节点：
        /// Battle / Elite / Boss 节点传递对应 battleSeed 并进入战斗准备界面；
        /// Reward 节点无需战斗，直接走 RewardPoolResolver 弹出 Buff 3 选 1 / 遗物奖励弹窗；
        /// Event / Rest / Shop 节点触发占位回调并弹出占位视图。
        /// </summary>
        public bool TrySelectMapNode(string nodeId)
        {
            if (!_isNodeMapMode || _runMapController == null || _isBattlePlaying)
            {
                return false;
            }

            if (!_runMapController.TryEnterNode(nodeId))
            {
                return false;
            }

            MapNodeData node = _runMapController.Map.GetNode(nodeId);
            _activeMapNode = node;

            if (node.IsCombatNode)
            {
                MapBattleLaunchContext context = MapBattleLaunchContext.FromNode(node, _runMapController.Map.LayerCount);
                _activeMapBattleContext = context;
                _lastAppliedBattleSeed = context.BattleSeed;
                _random = new SeededRandomSource(context.BattleSeed);
                TryStartActiveRoom(node.NodeType, node.LayerIndex + 1, context.BattleSeed);

                MapBattleLaunching?.Invoke(context);

                nodeMapPageView?.SetVisible(false);
                SetMainPageRootVisibleForMap(true);
                mainBattleView?.SetBattleSceneHudVisible(true);
                UpdateBgmForPage(SessionPageType.Battle, node.NodeType);
                PrepareMapCombatEncounter(context);
                return true;
            }

            if (node.NodeType == MapNodeType.Reward)
            {
                _activeMapBattleContext = null;
                _random = new SeededRandomSource(node.BattleSeed);
                TryStartActiveRoom(MapNodeType.Reward, node.LayerIndex + 1, node.BattleSeed);

                nodeMapPageView?.SetVisible(false);
                SetMainPageRootVisibleForMap(true);
                mainBattleView?.HideAllModals();
                mainBattleView?.SetCombatHudVisible(false);
                mainBattleView?.SetBattleSceneHudVisible(false);
                mainBattleView?.HideUnitHoverTooltip();
                mainBattleView?.SetPrimaryButtonsInteractable(false, false);

                UpdateBgmForPage(SessionPageType.Reward, node.NodeType);
                OpenRewardNodeDraft(node);
                return true;
            }

            _activeMapBattleContext = null;
            _random = new SeededRandomSource(node.BattleSeed);
            EnsureIndependentPagesIfNeeded();
            nodeMapPageView?.HidePlaceholderModal();
            nodeMapPageView?.SetVisible(false);
            SetMainPageRootVisibleForMap(false);

            int layerNumber = node.LayerIndex + 1;
            int totalLayers = _runMapController.Map.LayerCount;

            switch (node.NodeType)
            {
                case MapNodeType.Event:
                    OpenEventRoomPage(layerNumber, totalLayers, node);
                    SwitchActivePage(SessionPageType.Event);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                case MapNodeType.Shop:
                    OpenShopRoomPage(layerNumber, totalLayers, node);
                    SwitchActivePage(SessionPageType.Shop);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                case MapNodeType.Rest:
                    OpenRestRoomPage(layerNumber, totalLayers, node);
                    SwitchActivePage(SessionPageType.Rest);
                    MapPlaceholderNodeEntered?.Invoke(node);
                    return true;

                default:
                    CompleteActivePlaceholderNode();
                    return true;
            }
        }

        /// <summary>
        /// 完成当前处于非战斗独立页面（Event / Rest / Shop）的大地图节点并返回大地图可选下一跳状态。
        /// </summary>
        public bool CompleteActivePlaceholderNode()
        {
            if (!_isNodeMapMode
                || _runMapController == null
                || _activeMapNode == null
                || _activeMapNode.IsCombatNode
                || _activeMapNode.NodeType == MapNodeType.Reward
                || !_runMapController.IsCurrentNodeInProgress)
            {
                return false;
            }

            if (!_runMapController.CompleteCurrentNode())
            {
                return false;
            }

            ClearActiveRoomState();
            _activeMapNode = null;
            _activeMapBattleContext = null;
            HideAllIndependentPages();
            SetMainPageRootVisibleForMap(false);
            nodeMapPageView?.HidePlaceholderModal();
            nodeMapPageView?.RenderMap(_runMapController);
            nodeMapPageView?.SetVisible(true);
            UpdateBgmForPage(SessionPageType.NextNodeChoice);
            return true;
        }

        /// <summary>
        /// T61 带开局 4 次「3 选 1」选角的 T20 选关闯关入口：先完成 4 轮开局选角，再进入第 1 层选关页。
        /// </summary>
        public void StartStepChoiceRunWithOpeningDraft(NextNodeChoiceConfig stepConfig = null)
        {
            NextNodeChoiceConfig effectiveConfig = stepConfig
                ?? NextNodeChoiceConfig.Default.WithSeed(Environment.TickCount ^ GetInstanceID());

            _useInteractiveCharacterDraft = true;
            InitializeSessionCoreServices(effectiveConfig.Seed, emptyStarterRoster: true);

            _isNodeMapMode = false;
            _runMapController = null;
            _isStepChoiceMode = true;
            _runStepController = new RunStepController(effectiveConfig);
            _activeMapNode = null;
            _activeMapBattleContext = null;
            ClearActiveRoomState();
            _lastAppliedBattleSeed = 0;
            _shopPlaceholderCurrency = 120;

            nodeMapPageView?.SetVisible(false);
            EnsureIndependentPagesIfNeeded();
            HideAllIndependentPages();

            BeginOpeningCharacterDraft(() =>
            {
                DeployInitialStarterFormation();
                RenderCurrentStepChoicesPage();
                SwitchActivePage(SessionPageType.NextNodeChoice);
            });
        }

        /// <summary>
        /// T61 带开局 4 次「3 选 1」选角的大地图闯关入口：先完成 4 轮开局选角，再进入大地图页面。
        /// </summary>
        public void StartNodeMapRunWithOpeningDraft(IMapConfig mapConfig = null)
        {
            IMapConfig effectiveConfig = mapConfig
                ?? ResolveDefaultMapConfig(Environment.TickCount ^ GetInstanceID());

            _useInteractiveCharacterDraft = true;
            InitializeSessionCoreServices(effectiveConfig.Seed, emptyStarterRoster: true);

            var generator = new RunMapGenerator();
            RunMapData mapData = generator.Generate(effectiveConfig);
            _runMapController = new RunMapController(mapData);
            _isNodeMapMode = true;
            _isStepChoiceMode = false;
            _runStepController = null;
            _activeMapNode = null;
            _activeMapBattleContext = null;
            ClearActiveRoomState();
            _lastAppliedBattleSeed = 0;

            HideAllIndependentPages();
            mainBattleView?.SetBattleSceneHudVisible(false);
            SetMainPageRootVisibleForMap(false);
            nodeMapPageView?.SetVisible(false);

            BeginOpeningCharacterDraft(() =>
            {
                DeployInitialStarterFormation();
                UpdateBgmForPage(SessionPageType.NextNodeChoice);
                if (nodeMapPageView != null)
                {
                    nodeMapPageView.InitializeIfNeeded();
                    nodeMapPageView.HidePlaceholderModal();
                    nodeMapPageView.RenderMap(_runMapController);
                    nodeMapPageView.SetVisible(true);
                }
            });
        }

        /// <summary>
        /// T61 在当前活跃选角流程（开局 4×3 选 1 或战后 3 选 1）中确认选择指定角色。
        /// </summary>
        public bool TrySelectDraftCharacter(string unitId)
        {
            if (_characterDraftService == null || !_characterDraftService.IsActive)
            {
                return false;
            }

            if (!_characterDraftService.TrySelectCandidate(
                    unitId,
                    out UnitTemplate selected,
                    out _,
                    targetRoster: _draftService))
            {
                return false;
            }

            if (selected != null)
            {
                CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(
                    selected.UnitId,
                    selected.RoleType,
                    TeamSide.Player);
                mainBattleView?.SetBattleToast(
                    $"新星灵【{profile.DisplayName} {RarityTierUtility.FormatBracketTag(selected.Rarity)}】已加入备战池！");
            }

            if (_characterDraftService.IsActive)
            {
                characterDraftView?.RenderState(_characterDraftService.State, _draftService?.Roster);
                return true;
            }

            CompleteActiveCharacterDraft();
            return true;
        }

        /// <summary>
        /// T61 尝试跳过当前选角流程（仅战后选角允许；开局 4 轮选角一律返回 false）。
        /// </summary>
        public bool TrySkipPostBattleDraft()
        {
            if (_characterDraftService == null || !_characterDraftService.IsActive)
            {
                return false;
            }

            if (!_characterDraftService.TrySkip(out _))
            {
                return false;
            }

            CompleteActiveCharacterDraft();
            return true;
        }

        private void BeginOpeningCharacterDraft(Action onCompleted)
        {
            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;
            IRandomSource rng = _random ?? new SeededRandomSource(_lastSessionSeed);
            _characterDraftService = new CharacterDraftService(catalog.CreateUnitTemplates(), rng);
            OpeningDraftState state = _characterDraftService.StartOpeningDraft(GetOwnedUnitIds());
            _pendingAfterCharacterDraftAction = onCompleted;

            if (state.IsCompleted)
            {
                CompleteActiveCharacterDraft();
                return;
            }

            EnsureCharacterDraftViewIfNeeded();
            characterDraftView?.RenderState(state, _draftService?.Roster);
            characterDraftView?.SetVisible(true);
        }

        private void BeginPostBattleCharacterDraft(
            Action onCompleted,
            MapNodeType sourceNodeType = MapNodeType.Battle)
        {
            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;
            IRandomSource rng = _random ?? new SeededRandomSource(_lastSessionSeed);
            _characterDraftService = new CharacterDraftService(catalog.CreateUnitTemplates(), rng);
            OpeningDraftState state = _characterDraftService.StartPostBattleDraft(
                GetOwnedUnitIds(),
                sourceNodeType);
            _pendingAfterCharacterDraftAction = onCompleted;

            if (state.IsCompleted)
            {
                CompleteActiveCharacterDraft();
                return;
            }

            EnsureCharacterDraftViewIfNeeded();
            characterDraftView?.RenderState(state, _draftService?.Roster);
            characterDraftView?.SetVisible(true);
        }

        private void CompleteActiveCharacterDraft()
        {
            characterDraftView?.SetVisible(false);
            Action callback = _pendingAfterCharacterDraftAction;
            _pendingAfterCharacterDraftAction = null;
            callback?.Invoke();
        }

        private void EnsureCharacterDraftViewIfNeeded()
        {
            TMP_Text fontSource = mainBattleView != null ? mainBattleView.FontSourceText : null;
            if (characterDraftView == null)
            {
                Transform parent = ResolveIndependentPageParent();
                var go = new GameObject("CharacterDraftView_Runtime", typeof(RectTransform));
                go.SetActive(false);
                go.transform.SetParent(parent, false);

                if (settingsPanelView != null && settingsPanelView.transform.parent == parent)
                {
                    go.transform.SetSiblingIndex(settingsPanelView.transform.GetSiblingIndex());
                }

                characterDraftView = go.AddComponent<CharacterDraftView>();
            }

            characterDraftView.SetFontSource(fontSource);
            characterDraftView.InitializeIfNeeded();
            BindCharacterDraftEvents();
            AttachUiButtonSfxToAllViews();
        }

        private void HandleCharacterDraftCandidateConfirmed(string unitId)
        {
            TrySelectDraftCharacter(unitId);
        }

        private void HandleCharacterDraftSkipRequested()
        {
            TrySkipPostBattleDraft();
        }

        private void HandleBuffChoiceSelected(string buffId)
        {
            if (_activeResonanceModalStage != null)
            {
                if (_buffSystem == null
                    || !_buffSystem.TryClaimPendingResonance(
                        buffId,
                        out BuffResonanceStageDefinition claimedStage,
                        out _))
                {
                    return;
                }

                _effectResolver = BuildEffectResolverFromActiveBuffs(_buffSystem.ActiveBuffs, _keywordParser);
                mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
                mainBattleView?.SetBattleToast(
                    $"> 已激活系列共鸣【{claimedStage.DisplayName}】（{TacticalUiTheme.GetBuffSeriesDisplayName(claimedStage.Series)} · {claimedStage.RequiredPoints}点）");
                _activeResonanceModalStage = null;

                if (_buffSystem.HasPendingResonanceChoices)
                {
                    TryShowNextPendingResonanceModal(onAllClaimed: null);
                    return;
                }

                mainBattleView?.HideBuffDraftModal();
                Action continuation = _pendingAfterResonanceAction;
                SessionPageType? returnPage = _resonanceReturnPage;
                _pendingAfterResonanceAction = null;
                _resonanceReturnPage = null;

                if (continuation != null)
                {
                    continuation.Invoke();
                }
                else if (returnPage.HasValue && returnPage.Value != _activePage)
                {
                    SwitchActivePage(returnPage.Value);
                }

                return;
            }

            if (_buffSystem == null || !_buffSystem.ApplyChoice(buffId))
            {
                return;
            }

            // T86 【虚无侵蚀度】联动：获取虚无系 Buff 时同步累计侵蚀度 (+1)
            IReadOnlyList<BuffDefinition> activeBuffsAfterPick = _buffSystem.ActiveBuffs;
            if (activeBuffsAfterPick.Count > 0
                && BuffSystem.ContainsSeries(activeBuffsAfterPick[activeBuffsAfterPick.Count - 1], BuffSeries.Void))
            {
                _runProgression?.AdjustVoidErosion(+1);
            }

            if (_activeRewardRoomAdapter != null && !_activeRewardRoomAdapter.IsCompleted)
            {
                _activeRewardRoomAdapter.ClaimReward(buffId);
            }

            _effectResolver = BuildEffectResolverFromActiveBuffs(_buffSystem.ActiveBuffs, _keywordParser);
            mainBattleView?.HideBuffDraftModal();
            mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);

            if (TryShowNextPendingResonanceModal(FinalizeRewardStepAndMaybeLaunchPostBattleDraft))
            {
                return;
            }

            FinalizeRewardStepAndMaybeLaunchPostBattleDraft();
        }

        /// <summary>
        /// T77：检查 <see cref="BuffSystem"/> 是否有待领取的 4 / 8 / 12 点系列共鸣。
        /// 若存在，复用现有「选择Buff」弹窗弹出单选项共鸣卡片（隐藏跳过），队列清空后再执行 <paramref name="onAllClaimed"/>。
        /// </summary>
        private bool TryShowNextPendingResonanceModal(Action onAllClaimed)
        {
            if (_buffSystem == null || !_buffSystem.HasPendingResonanceChoices)
            {
                return false;
            }

            BuffResonanceStageDefinition nextStage = _buffSystem.PeekPendingResonanceStage();
            if (nextStage == null)
            {
                return false;
            }

            _activeResonanceModalStage = nextStage;
            if (onAllClaimed != null)
            {
                _pendingAfterResonanceAction = onAllClaimed;
            }

            if (!_resonanceReturnPage.HasValue)
            {
                _resonanceReturnPage = _activePage;
            }

            BuffDefinition resonanceBuff = nextStage.ToBuffDefinition();
            string seriesName = TacticalUiTheme.GetBuffSeriesDisplayName(nextStage.Series);
            string modalTitle = $"系列共鸣 · {seriesName} ({nextStage.RequiredPoints}点)";

            if (mainBattleView != null)
            {
                if (_activePage != SessionPageType.Battle)
                {
                    HideAllIndependentPages();
                    if (mainPageRoot != null && !mainPageRoot.activeSelf)
                    {
                        mainPageRoot.SetActive(true);
                    }
                }

                mainBattleView.SetBattleToast($"> 触发系列共鸣【{nextStage.DisplayName}】，请确认领取");
                mainBattleView.ShowBuffDraftModal(
                    GetCurrentEncounterStageIndex(),
                    new[] { resonanceBuff },
                    _buffSystem.GetStackCount,
                    _buffSystem.CountOwnedUniqueSeriesBuffs,
                    allowSkip: false,
                    titleOverride: modalTitle);
            }

            return true;
        }

        /// <summary>
        /// 拒绝/跳过本轮 Buff 选择并正常进入下一阶段（供按钮回调或外部直接调用）。
        /// </summary>
        public void OnSkipBuffClicked()
        {
            HandleSkipBuffRequested();
        }

        /// <summary>
        /// T49 奖励房间“放弃奖励换取资源/恢复”通用保底入口。
        /// </summary>
        public RewardFallbackResult OnRewardFallbackExchangeClicked(RewardFallbackOptionKind kind)
        {
            RewardFallbackResult result = RewardFallbackService.ApplyFallback(
                kind,
                _playerUnits,
                ref _shopPlaceholderCurrency);
            mainBattleView?.SetBattleToast($"> {result.Summary}");
            HandleSkipBuffRequested(applyDefaultFallback: false);
            return result;
        }

        private void HandleSkipBuffRequested()
        {
            HandleSkipBuffRequested(applyDefaultFallback: true);
        }

        private void HandleSkipBuffRequested(bool applyDefaultFallback)
        {
            if (_activeResonanceModalStage != null)
            {
                return;
            }

            if (_stageManager == null || _isBattlePlaying)
            {
                return;
            }

            _buffSystem?.SkipCurrentChoices();
            if (_activeRewardRoomAdapter != null
                && !_activeRewardRoomAdapter.IsCompleted
                && _activeRewardRoomAdapter.AllowSkip)
            {
                _activeRewardRoomAdapter.SkipReward();
            }

            if (applyDefaultFallback)
            {
                RewardFallbackResult fallback = RewardFallbackService.ApplyFallback(
                    RewardFallbackOptionKind.Currency,
                    _playerUnits,
                    ref _shopPlaceholderCurrency);
                mainBattleView?.SetBattleToast($"> {fallback.Summary}");
            }
            mainBattleView?.HideBuffDraftModal();
            mainBattleView?.UpdatePlayerBuffBar(_buffSystem?.ActiveBuffs, OwnedRelics);

            FinalizeRewardStepAndMaybeLaunchPostBattleDraft();
        }

        private void FinalizeRewardStepAndMaybeLaunchPostBattleDraft()
        {
            MapNodeType currentNodeType = GetCurrentRewardNodeType();
            bool isCombatNode = currentNodeType == MapNodeType.Battle
                || currentNodeType == MapNodeType.Elite
                || currentNodeType == MapNodeType.Boss;

            if (!isCombatNode)
            {
                // T61 全渠道硬收口：普通 Reward 节点严禁获取角色
                _pendingRewardBundle = null;
                AdvanceAfterRewardOrPostBattleDraft();
                return;
            }

            if (_useInteractiveCharacterDraft || characterDraftView != null)
            {
                _pendingRewardBundle = null;
                BeginPostBattleCharacterDraft(AdvanceAfterRewardOrPostBattleDraft, currentNodeType);
                return;
            }

            TryRecruitNewRosterUnit(GetCurrentEncounterStageIndex());
            AdvanceAfterRewardOrPostBattleDraft();
        }

        private void AdvanceAfterRewardOrPostBattleDraft()
        {
            if (_isStepChoiceMode)
            {
                CompleteActiveStepNodeAndShowNextChoices();
                return;
            }

            if (_isNodeMapMode)
            {
                CompleteActiveCombatNodeAndReturnToMap();
                return;
            }

            _stageManager.AdvanceAfterBattle(BattleOutcome.PlayerWin);
        }

        private void HandleBuffDraftCloseRequested()
        {
            HandleSkipBuffRequested();
        }

        private MapNodeType GetCurrentRewardNodeType()
        {
            return (_isNodeMapMode || _isStepChoiceMode) && _activeMapNode != null
                ? _activeMapNode.NodeType
                : MapNodeType.Battle;
        }

        private void EnsureIndependentPagesIfNeeded()
        {
            Transform parent = ResolveIndependentPageParent();
            TMP_Text fontSource = mainBattleView != null ? mainBattleView.FontSourceText : null;

            if (nextNodeChoicePageView == null)
            {
                nextNodeChoicePageView = CreateRuntimePage<NextNodeChoicePageView>("NextNodeChoicePage_Runtime", parent, fontSource);
            }
            else
            {
                nextNodeChoicePageView.SetFontSource(fontSource);
                nextNodeChoicePageView.InitializeIfNeeded();
            }

            if (rewardPageView == null)
            {
                rewardPageView = CreateRuntimePage<RewardPageView>("RewardPage_Runtime", parent, fontSource);
            }
            else
            {
                rewardPageView.SetFontSource(fontSource);
                rewardPageView.InitializeIfNeeded();
            }

            if (eventPageView == null)
            {
                eventPageView = CreateRuntimePage<EventPageView>("EventPage_Runtime", parent, fontSource);
            }
            else
            {
                eventPageView.SetFontSource(fontSource);
                eventPageView.InitializeIfNeeded();
            }

            if (shopPageView == null)
            {
                shopPageView = CreateRuntimePage<ShopPageView>("ShopPage_Runtime", parent, fontSource);
            }
            else
            {
                shopPageView.SetFontSource(fontSource);
                shopPageView.InitializeIfNeeded();
            }

            if (restPageView == null)
            {
                restPageView = CreateRuntimePage<RestPageView>("RestPage_Runtime", parent, fontSource);
            }
            else
            {
                restPageView.SetFontSource(fontSource);
                restPageView.InitializeIfNeeded();
            }

            BindIndependentPageEvents();
            AttachUiButtonSfxToAllViews();
        }

        private T CreateRuntimePage<T>(string objectName, Transform parent, TMP_Text fontSource) where T : MonoBehaviour
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.SetActive(false);
            go.transform.SetParent(parent, false);

            // 若与 SettingsPanel 同级，则把独立页面放在 SettingsPanel 之前，确保设置弹窗始终盖在最顶层
            if (settingsPanelView != null && settingsPanelView.transform.parent == parent)
            {
                go.transform.SetSiblingIndex(settingsPanelView.transform.GetSiblingIndex());
            }

            // 先保持 inactive 再 AddComponent，确保先注入中文字体源再执行 InitializeIfNeeded 构建 TMP_Text，
            // 彻底避免 Awake 早于 SetFontSource 导致 FooterStatusText 等节点使用 LiberationSans SDF 报缺字黄字。
            T view = go.AddComponent<T>();
            if (view is NextNodeChoicePageView choiceView)
            {
                choiceView.SetFontSource(fontSource);
                choiceView.InitializeIfNeeded();
            }
            else if (view is RewardPageView rewardView)
            {
                rewardView.SetFontSource(fontSource);
                rewardView.InitializeIfNeeded();
            }
            else if (view is EventPageView eventView)
            {
                eventView.SetFontSource(fontSource);
                eventView.InitializeIfNeeded();
            }
            else if (view is ShopPageView shopView)
            {
                shopView.SetFontSource(fontSource);
                shopView.InitializeIfNeeded();
            }
            else if (view is RestPageView restView)
            {
                restView.SetFontSource(fontSource);
                restView.InitializeIfNeeded();
            }

            return view;
        }

        private Transform ResolveIndependentPageParent()
        {
            if (mainPageRoot != null && mainPageRoot.transform.parent != null)
            {
                return mainPageRoot.transform.parent;
            }

            if (startPageView != null && startPageView.transform.parent != null)
            {
                return startPageView.transform.parent;
            }

            if (nodeMapPageView != null && nodeMapPageView.transform.parent != null)
            {
                return nodeMapPageView.transform.parent;
            }

            Canvas canvas = mainBattleView != null ? mainBattleView.GetComponentInParent<Canvas>() : GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                return canvas.transform;
            }

            return transform;
        }

        private void HideAllIndependentPages()
        {
            nextNodeChoicePageView?.SetVisible(false);
            rewardPageView?.SetVisible(false);
            eventPageView?.SetVisible(false);
            shopPageView?.SetVisible(false);
            restPageView?.SetVisible(false);
        }

        private void RenderCurrentStepChoicesPage()
        {
            if (_runStepController == null || nextNodeChoicePageView == null)
            {
                return;
            }

            int layerNumber = Mathf.Clamp(_runStepController.NextLayerIndex + 1, 1, _runStepController.TotalLayers);
            nextNodeChoicePageView.RenderChoices(
                layerNumber,
                _runStepController.TotalLayers,
                _runStepController.CurrentChoices);
        }

        private void OpenIndependentRewardPage(
            MapNodeType rewardTier,
            int layerNumber,
            int totalLayers,
            string pageTitle,
            MapNodeData sourceNode)
        {
            EnsureIndependentPagesIfNeeded();
            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;

            if (_rewardPoolResolver != null && _random != null && _buffSystem != null)
            {
                double baseRelicChance = _activeRewardRoomAdapter != null ? _activeRewardRoomAdapter.RelicChance : 0.35;
                double partyBonusRelicChance = HasAlivePartyUnit("星灵_磐岩黄金") ? 0.15 : 0.0;
                _pendingRewardBundle = _rewardPoolResolver.ResolveRewardsWithAntiRepeatAndPity(
                    rewardTier,
                    _buffSystem,
                    _random,
                    _relicInventory?.OwnedRelicIds,
                    catalog.CreateUnitTemplates(),
                    GetOwnedUnitIds(),
                    recentOfferedBuffIds: _recentOfferedBuffIds,
                    baseRelicChance: baseRelicChance,
                    noRelicStreakCount: _noRelicStreakCount,
                    bonusRelicChance: partyBonusRelicChance);
                UpdateRewardAntiRepeatAndPity(_pendingRewardBundle);
            }
            else
            {
                int choiceCount = _activeRewardRoomAdapter != null && _activeRewardRoomAdapter.BuffChoiceCount > 0
                    ? _activeRewardRoomAdapter.BuffChoiceCount
                    : 3;
                IReadOnlyList<BuffDefinition> rolledBuffs = _buffSystem != null
                    ? _buffSystem.RollChoices(choiceCount)
                    : Array.Empty<BuffDefinition>();
                _pendingRewardBundle = new NodeRewardBundle(rewardTier, rolledBuffs);
            }

            RelicDefinition grantedRelic = _pendingRewardBundle.GuaranteedRelic
                ?? (_pendingRewardBundle.RelicChoices.Count > 0 ? _pendingRewardBundle.RelicChoices[0] : null);
            bool addedRelic = grantedRelic != null && _relicInventory != null && _relicInventory.TryAdd(grantedRelic);

            mainBattleView?.UpdatePlayerBuffBar(_buffSystem?.ActiveBuffs, OwnedRelics);

            bool hasBuffChoices = _pendingRewardBundle.BuffChoices != null && _pendingRewardBundle.BuffChoices.Count > 0;
            string emptyBuffBanner = !hasBuffChoices && !addedRelic
                ? "[提示] 当前暂无可用 Buff，可点击右下 SKIP ALL > 直接跳过继续"
                : null;
            Func<string, int> stackCountProvider = _buffSystem != null
                ? (Func<string, int>)_buffSystem.GetStackCount
                : _ => 0;
            Func<BuffSeries, int> seriesOwnedCountProvider = _buffSystem != null
                ? (Func<BuffSeries, int>)_buffSystem.CountOwnedUniqueSeriesBuffs
                : _ => 0;

            if (!hasBuffChoices)
            {
                mainBattleView?.SetBattleToast(addedRelic
                    ? $"> 获得遗物【{grantedRelic.DisplayName}】，当前暂无可用 Buff（可点击跳过继续）"
                    : "> 当前暂无可用 Buff，可点击跳过继续下一步");
            }

            if (_activeRewardRoomAdapter != null)
            {
                IReadOnlyList<string> roomIntroLines = _activeRewardRoomAdapter.ExtractIntroDialogueLines();
                string effectiveRoomTitle = !string.IsNullOrWhiteSpace(_activeRewardRoomAdapter.RoomTitle)
                    ? _activeRewardRoomAdapter.RoomTitle
                    : pageTitle;

                rewardPageView?.RenderRewards(
                    layerNumber,
                    totalLayers,
                    effectiveRoomTitle,
                    _pendingRewardBundle.BuffChoices,
                    stackCountProvider,
                    addedRelic ? grantedRelic : null,
                    bannerOverride: emptyBuffBanner,
                    introDialogue: null,
                    seriesOwnedCountProvider: seriesOwnedCountProvider);

                if (roomIntroLines.Count > 0)
                {
                    rewardPageView?.ShowIntroDialogueBeforeRewards(effectiveRoomTitle, roomIntroLines);
                }
            }
            else
            {
                string introDialogue = rewardTier == MapNodeType.Reward
                    ? "检测到残存信标补给信号……恒星钟盘已锁定漂浮于星轨间的星尘与祝福核心。"
                    : "敌方阵列已瓦解，恒星钟盘正在回收逸散的星尘与战术祝福……";

                rewardPageView?.RenderRewards(
                    layerNumber,
                    totalLayers,
                    pageTitle,
                    _pendingRewardBundle.BuffChoices,
                    stackCountProvider,
                    addedRelic ? grantedRelic : null,
                    bannerOverride: emptyBuffBanner,
                    introDialogue: introDialogue,
                    seriesOwnedCountProvider: seriesOwnedCountProvider);
            }

            SwitchActivePage(SessionPageType.Reward);

            if (sourceNode != null && sourceNode.NodeType == MapNodeType.Reward)
            {
                MapRewardNodeEntered?.Invoke(sourceNode, _pendingRewardBundle);
            }
        }

        private void HandleNextNodeChoiceSelected(string nodeId)
        {
            TrySelectNextNodeChoice(nodeId);
        }

        private void OpenEventRoomPage(int layerNumber, int totalLayers, MapNodeData node)
        {
            int seed = node != null ? node.BattleSeed : 1;
            bool started = TryStartActiveRoom(MapNodeType.Event, layerNumber, seed);
            _activeEventLayerNumber = layerNumber;
            _activeEventTotalLayers = totalLayers;
            _activeEventNode = node;

            if (started && _activeEventRoomAdapter != null)
            {
                RenderActiveEventPageState();
                return;
            }

            eventPageView?.RenderEvent(layerNumber, totalLayers, node);
        }

        private void RenderActiveEventPageState()
        {
            if (eventPageView == null || _activeEventRoomAdapter == null)
            {
                return;
            }

            int layerNumber = _activeEventLayerNumber > 0 ? _activeEventLayerNumber : 1;
            int totalLayers = _activeEventTotalLayers > 0 ? _activeEventTotalLayers : 6;
            NarrativeEvaluationContext liveContext = BuildNarrativeEvaluationContext();

            if (_activeEventRoomAdapter.IsWaitingForChoice)
            {
                eventPageView.RenderEventChoices(
                    layerNumber,
                    totalLayers,
                    _activeEventNode,
                    _activeEventRoomAdapter.RoomTitle,
                    _activeEventRoomAdapter.CurrentBodyText,
                    _activeEventRoomAdapter.GetCurrentChoices(liveContext),
                    _activeEventRoomAdapter.CurrentSpeakerName);
                return;
            }

            if (_activeEventRoomAdapter.CanAdvanceDialogue)
            {
                string stepTag = _activeEventRoomAdapter.HasNextDialogueNode
                    ? _activeEventRoomAdapter.FormatDialogueProgressTag()
                    : "[事件对话尾声]  点击继续完成当前事件";
                string buttonLabel = _activeEventRoomAdapter.HasNextDialogueNode
                    ? "继续 >"
                    : "完成事件 >";

                eventPageView.RenderDialogueStep(
                    layerNumber,
                    totalLayers,
                    _activeEventNode,
                    _activeEventRoomAdapter.RoomTitle,
                    _activeEventRoomAdapter.CurrentSpeakerName,
                    _activeEventRoomAdapter.CurrentBodyText,
                    stepTagText: stepTag,
                    buttonLabel: buttonLabel);
                return;
            }

            eventPageView.RenderEventChoices(
                layerNumber,
                totalLayers,
                _activeEventNode,
                _activeEventRoomAdapter.RoomTitle,
                _activeEventRoomAdapter.CurrentBodyText,
                Array.Empty<EventChoiceViewItem>(),
                _activeEventRoomAdapter.CurrentSpeakerName);
            eventPageView.ShowOutcomeSequence(
                string.IsNullOrWhiteSpace(_activeEventRoomAdapter.CurrentBodyText)
                    ? Array.Empty<string>()
                    : new[] { _activeEventRoomAdapter.CurrentBodyText },
                rewardBanner: null,
                speakerNames: string.IsNullOrWhiteSpace(_activeEventRoomAdapter.CurrentSpeakerName)
                    ? null
                    : new[] { _activeEventRoomAdapter.CurrentSpeakerName });
        }

        private void HandleActiveEventIntroDialogueCompleted()
        {
            if (_activePage != SessionPageType.Event || _activeEventRoomAdapter == null)
            {
                return;
            }

            if (_activeEventRoomAdapter.UsesDialogueTree
                && !_activeEventRoomAdapter.IsWaitingForChoice
                && !_activeEventRoomAdapter.IsCompleted)
            {
                _activeEventRoomAdapter.AdvanceToChoiceOrEndNode();
                RenderActiveEventPageState();
            }
        }

        private void HandleEventDialogueAdvanceRequested()
        {
            if (_activeEventRoomAdapter == null || !_activeEventRoomAdapter.CanAdvanceDialogue)
            {
                return;
            }

            if (_activeEventRoomAdapter.AdvanceDialogue())
            {
                RenderActiveEventPageState();
                return;
            }

            HandleIndependentNonCombatContinueRequested();
        }

        private void HandleEventOptionSelected(int optionIndex)
        {
            if (_activeEventRoomAdapter != null && _activeEventRoomAdapter.IsWaitingForChoice)
            {
                NarrativeEvaluationContext liveContext = BuildNarrativeEvaluationContext();
                RelicCatalog relicCatalog = _relicCatalog ?? RelicCatalog.Default;
                EventOutcomeExecutionReport execReport;
                NarrativeConditionResult condResult;
                bool executed;

                if (_activeEventRoomAdapter.TryGetCurrentDialogueChoice(optionIndex, out DialogueChoiceNode treeChoice))
                {
                    executed = EventOutcomeExecutor.TryExecuteChoice(
                        treeChoice,
                        liveContext,
                        _playerUnits,
                        _buffSystem,
                        _relicInventory,
                        ref _shopPlaceholderCurrency,
                        out execReport,
                        out condResult,
                        relicCatalog,
                        rosterService: _draftService,
                        characterCatalog: _characterCatalog);
                }
                else if (_activeEventRoomAdapter.TryGetCurrentLegacyChoice(optionIndex, out EventChoiceDefinition legacyChoice))
                {
                    executed = EventOutcomeExecutor.TryExecuteChoice(
                        legacyChoice,
                        liveContext,
                        _playerUnits,
                        _buffSystem,
                        _relicInventory,
                        ref _shopPlaceholderCurrency,
                        out execReport,
                        out condResult,
                        relicCatalog,
                        rosterService: _draftService,
                        characterCatalog: _characterCatalog);
                }
                else
                {
                    return;
                }

                if (!executed)
                {
                    string reason = !string.IsNullOrWhiteSpace(condResult?.PrimaryReason)
                        ? condResult.PrimaryReason
                        : "条件未满足";
                    eventPageView?.SetOutcomeBody(
                        $"> 该分支尚未解锁：{reason}",
                        disableOptions: false);
                    return;
                }

                EventRoomResolution resolution = _activeEventRoomAdapter.SelectChoice(optionIndex);

                if (execReport.GrantedBuffIds.Count > 0 || execReport.GrantedRelicIds.Count > 0)
                {
                    if (_buffSystem != null)
                    {
                        _effectResolver = BuildEffectResolverFromActiveBuffs(_buffSystem.ActiveBuffs, _keywordParser);
                    }

                    mainBattleView?.UpdatePlayerBuffBar(_buffSystem?.ActiveBuffs, OwnedRelics);
                }

                if (resolution.HasRedirect)
                {
                    _pendingRedirectRoomId = resolution.RedirectTargetRoomId;
                }

                PresentEventChoiceResolution(resolution);

                if (execReport.GrantedBuffIds.Count > 0
                    && _buffSystem != null
                    && _buffSystem.HasPendingResonanceChoices)
                {
                    TryShowNextPendingResonanceModal(onAllClaimed: () => SwitchActivePage(SessionPageType.Event));
                }

                return;
            }

            string[] dialogueLines;
            string rewardBanner;

            switch (optionIndex)
            {
                case 0:
                    dialogueLines = new[]
                    {
                        "> 已选择事件分支 1：恒星钟盘完成共振解码，残存星御阵列向编队同步了旧时代战术铭文。"
                    };
                    rewardBanner = "> 获得：战术强化记录（恒星钟盘解析完成）";
                    break;

                case 1:
                    dialogueLines = new[]
                    {
                        "> 已选择事件分支 2：采集艇沿星轨外缘回收了高纯度星尘结晶，未惊动遗迹防卫脉冲。"
                    };
                    rewardBanner = "> 获得：+50 星尘补给记录";
                    break;

                default:
                    dialogueLines = new[]
                    {
                        $"> 已选择事件分支 {optionIndex + 1}：舰队校准恒星钟盘航向并标记遗迹坐标，维持星御稳态安全绕行。"
                    };
                    rewardBanner = "> 状态：编队星御完好，已安全通过星域";
                    break;
            }

            eventPageView?.ShowOutcomeSequence(dialogueLines, rewardBanner);
        }

        private void PresentEventChoiceResolution(EventRoomResolution resolution)
        {
            if (resolution == null)
            {
                return;
            }

            if (resolution.HasFollowUpChoices)
            {
                if (dialogueBoxView != null && resolution.ResultNodes.Count > 0)
                {
                    IReadOnlyList<DialogueLineData> bridgeLines = BuildDialogueLinesFromNodes(resolution.ResultNodes);
                    if (TryPlayNarrativeDialogue(bridgeLines, RenderActiveEventPageState))
                    {
                        return;
                    }
                }

                RenderActiveEventPageState();
                return;
            }

            IReadOnlyList<string> speakers = resolution.GetResultSpeakerNames();
            if (dialogueBoxView != null && resolution.ResultNodes.Count > 0)
            {
                IReadOnlyList<DialogueLineData> postLines = BuildDialogueLinesFromNodes(resolution.ResultNodes);
                int lastIdx = resolution.ResultLines.Count - 1;
                IReadOnlyList<string> finalLine = lastIdx >= 0
                    ? new[] { resolution.ResultLines[lastIdx] }
                    : Array.Empty<string>();
                IReadOnlyList<string> finalSpeaker = speakers != null && lastIdx >= 0 && lastIdx < speakers.Count
                    ? new[] { speakers[lastIdx] }
                    : null;

                eventPageView?.ShowOutcomeSequence(finalLine, resolution.RewardBanner, finalSpeaker);
                if (TryPlayNarrativeDialogue(postLines))
                {
                    return;
                }
            }

            eventPageView?.ShowOutcomeSequence(resolution.ResultLines, resolution.RewardBanner, speakers);
        }

        private static IReadOnlyList<DialogueLineData> BuildDialogueLinesFromNodes(
            IReadOnlyList<DialogueNodeDefinition> nodes)
        {
            if (nodes == null || nodes.Count == 0)
            {
                return Array.Empty<DialogueLineData>();
            }

            var lines = new List<DialogueLineData>(nodes.Count);
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i] != null && !string.IsNullOrWhiteSpace(nodes[i].Text))
                {
                    lines.Add(DialogueLineData.FromDialogueNode(nodes[i], CharacterDatabase.Default));
                }
            }

            return lines.Count == 0 ? Array.Empty<DialogueLineData>() : lines.AsReadOnly();
        }

        private void HandleShopItemPurchaseRequested(int slotIndex)
        {
            if (_activeShopRoomController != null)
            {
                IReadOnlyList<ShopItemOfferDefinition> offers = _activeShopRoomController.ActiveOffers;
                if (slotIndex >= 0 && slotIndex < offers.Count)
                {
                    RelicCatalog relicCatalog = _relicCatalog ?? RelicCatalog.Default;
                    ShopPurchaseResult result = _activeShopRoomController.TryPurchase(
                        offers[slotIndex].OfferId,
                        ref _shopPlaceholderCurrency,
                        _playerUnits,
                        BuildNarrativeEvaluationContext(),
                        _buffSystem,
                        _relicInventory,
                        relicCatalog,
                        _random);

                    if (!result.Success)
                    {
                        shopPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
                        shopPageView?.SetStatusMessage($"> 无法购买：{result.Message}");
                        return;
                    }

                    if (_buffSystem != null)
                    {
                        _effectResolver = BuildEffectResolverFromActiveBuffs(_buffSystem.ActiveBuffs, _keywordParser);
                        mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
                    }

                    shopPageView?.MarkItemPurchased(slotIndex, $"> {result.Message}");
                    SyncActiveShopViewStates();

                    if (_buffSystem != null && _buffSystem.HasPendingResonanceChoices)
                    {
                        TryShowNextPendingResonanceModal(onAllClaimed: () =>
                        {
                            SwitchActivePage(SessionPageType.Shop);
                            SyncActiveShopViewStates();
                        });
                    }

                    return;
                }
            }

            int fallbackPrice = slotIndex == 0 ? 50 : (slotIndex == 1 ? 90 : 40);
            int price = shopPageView != null && shopPageView.GetItemPrice(slotIndex) > 0
                ? shopPageView.GetItemPrice(slotIndex)
                : fallbackPrice;

            if (shopPageView != null && shopPageView.GetRemainingStock(slotIndex) <= 0)
            {
                shopPageView.SetStatusMessage($"> 商店槽位 {slotIndex + 1} 商品已售罄。");
                return;
            }

            if (_shopPlaceholderCurrency < price)
            {
                shopPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
                shopPageView?.SetStatusMessage(
                    $"> 星尘不足：购买槽位 {slotIndex + 1} 需要 {price} 星尘，当前仅持有 {_shopPlaceholderCurrency} 星尘。");
                return;
            }

            _shopPlaceholderCurrency -= price;
            shopPageView?.MarkItemPurchased(
                slotIndex,
                $"> 已选购商店槽位 {slotIndex + 1}（消耗 {price} 星尘），剩余 {_shopPlaceholderCurrency} 星尘。");
            shopPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
        }

        private void HandleShopFeaturedRelicPurchaseRequested(RelicDefinition relic)
        {
            if (relic == null)
            {
                return;
            }

            ShopPurchaseResult result;
            if (_activeShopRoomController != null)
            {
                result = _activeShopRoomController.TryPurchaseDirectRelic(
                    relic,
                    ref _shopPlaceholderCurrency,
                    _relicInventory);
            }
            else
            {
                int price = ShopRoomController.GetBaseRelicPrice(relic.Rarity);
                if (relic.Rarity == RarityTier.ThreeStar)
                {
                    result = new ShopPurchaseResult(
                        false,
                        ShopPurchaseFailureKind.ConditionNotMet,
                        "3★ 特殊机制遗物仅限 Boss 战奖励获取，常规商店不直接出售。",
                        0,
                        _shopPlaceholderCurrency);
                }
                else if (_relicInventory != null && _relicInventory.Contains(relic.RelicId))
                {
                    result = new ShopPurchaseResult(
                        false,
                        ShopPurchaseFailureKind.AlreadyOwned,
                        $"已达上限（已持有遗物【{relic.DisplayName}】）",
                        0,
                        _shopPlaceholderCurrency);
                }
                else if (_shopPlaceholderCurrency < price)
                {
                    result = new ShopPurchaseResult(
                        false,
                        ShopPurchaseFailureKind.InsufficientCurrency,
                        $"金币不足（需要 {price}，当前 {_shopPlaceholderCurrency}）",
                        0,
                        _shopPlaceholderCurrency);
                }
                else
                {
                    _shopPlaceholderCurrency -= price;
                    _relicInventory?.TryAdd(relic);
                    result = new ShopPurchaseResult(
                        true,
                        ShopPurchaseFailureKind.None,
                        $"已购买遗物【{relic.DisplayName}】（消耗 {price} 星尘，剩余 {_shopPlaceholderCurrency} 星尘）。",
                        price,
                        _shopPlaceholderCurrency,
                        0,
                        relic.RelicId);
                }
            }

            if (!result.Success)
            {
                shopPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
                shopPageView?.SetStatusMessage($"> 无法购买：{result.Message}");
                return;
            }

            if (_buffSystem != null)
            {
                mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
            }

            shopPageView?.SetStatusMessage($"> {result.Message}");
            SyncActiveShopViewStates();
        }

        private void HandleShopRefreshRequested()
        {
            if (_activeShopRoomController == null)
            {
                shopPageView?.SetStatusMessage("> 当前商店暂不支持动态刷新。");
                return;
            }

            RelicCatalog relicCatalog = _relicCatalog ?? RelicCatalog.Default;
            IRandomSource rng = _random ?? new SeededRandomSource(Environment.TickCount ^ GetInstanceID());
            int layer = _activeShopLayerNumber > 0 ? _activeShopLayerNumber : 1;

            bool refreshed = _activeShopRoomController.TryRefreshWithDynamicRelics(
                ref _shopPlaceholderCurrency,
                relicCatalog,
                _relicInventory?.OwnedRelicIds,
                layer,
                rng,
                out _,
                out string message);

            if (!refreshed)
            {
                shopPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
                shopPageView?.SetStatusMessage($"> 无法刷新：{message}");
                return;
            }

            RenderActiveShopView(
                layer,
                _activeShopTotalLayers > 0 ? _activeShopTotalLayers : 6,
                _activeShopNode);
            shopPageView?.SetStatusMessage($"> {message}");
        }

        private void HandleShopFusionPanelOpenRequested()
        {
            if (shopPageView == null)
            {
                return;
            }

            IReadOnlyList<ShopBuffFusionRecipeEvaluation> evaluations = BuildShopFusionEvaluations();
            int currentCost = _activeShopRoomController != null
                ? _activeShopRoomController.CurrentFusionCost
                : _shopBuffFusionService.CurrentFusionCost;

            shopPageView.ShowFusionPanel(
                evaluations,
                _shopPlaceholderCurrency,
                currentCost,
                ResolvePoolBuffById,
                GetOwnedUniqueSeriesBuffCount);
        }

        private void HandleShopFusionConfirmed(string targetFusionBuffId)
        {
            ShopBuffFusionResult result;
            if (_activeShopRoomController != null)
            {
                result = _activeShopRoomController.TryFuseBuff(
                    targetFusionBuffId,
                    ref _shopPlaceholderCurrency,
                    _buffSystem);
            }
            else if (_buffSystem != null)
            {
                var workingActive = new List<BuffDefinition>(_buffSystem.ActiveBuffs);
                int currencyBefore = _shopPlaceholderCurrency;
                result = _shopBuffFusionService.TryFuse(
                    targetFusionBuffId,
                    ref _shopPlaceholderCurrency,
                    workingActive,
                    _buffSystem.Pool,
                    isFree: false);
                if (result.Success)
                {
                    var consumedIds = new string[result.ConsumedSourceBuffs.Count];
                    for (int i = 0; i < result.ConsumedSourceBuffs.Count; i++)
                    {
                        consumedIds[i] = result.ConsumedSourceBuffs[i].BuffId;
                    }

                    if (!_buffSystem.TryApplyFusionResult(consumedIds, result.TargetRecipe))
                    {
                        _shopPlaceholderCurrency = currencyBefore;
                        result = new ShopBuffFusionResult(
                            false,
                            ShopBuffFusionFailureKind.InvalidArguments,
                            "融合状态回写 BuffSystem 失败，已取消扣款。",
                            result.TargetRecipe,
                            Array.Empty<BuffDefinition>(),
                            result.InheritedSeriesPoints,
                            Array.Empty<string>(),
                            result.RequiredCost,
                            0,
                            _shopPlaceholderCurrency,
                            _shopBuffFusionService.CompletedFusionsCount,
                            _shopBuffFusionService.CurrentFusionCost,
                            isFreeFusion: false);
                    }
                }
            }
            else
            {
                return;
            }

            if (!result.Success)
            {
                shopPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
                shopPageView?.SetStatusMessage($"> 无法融合：{result.Message}");
                shopPageView?.FusionPanelView?.SetStatusMessage($"> 无法融合：{result.Message}");
                return;
            }

            if (_buffSystem != null)
            {
                _effectResolver = BuildEffectResolverFromActiveBuffs(_buffSystem.ActiveBuffs, _keywordParser);
                mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
            }

            shopPageView?.SetStatusMessage($"> {result.Message}");
            SyncActiveShopViewStates();

            IReadOnlyList<ShopBuffFusionRecipeEvaluation> refreshedEvaluations = BuildShopFusionEvaluations();
            int nextCost = _activeShopRoomController != null
                ? _activeShopRoomController.CurrentFusionCost
                : _shopBuffFusionService.CurrentFusionCost;
            shopPageView?.ShowFusionPanel(
                refreshedEvaluations,
                _shopPlaceholderCurrency,
                nextCost,
                ResolvePoolBuffById,
                GetOwnedUniqueSeriesBuffCount,
                statusMessage: $"> {result.Message}");

            if (_buffSystem != null && _buffSystem.HasPendingResonanceChoices)
            {
                shopPageView?.HideFusionPanel();
                TryShowNextPendingResonanceModal(onAllClaimed: () =>
                {
                    SwitchActivePage(SessionPageType.Shop);
                    SyncActiveShopViewStates();
                });
            }
        }

        private void HandleRestOptionSelected(int optionIndex)
        {
            if (_activeRestRoomController == null)
            {
                _activeRestRoomController = new RestRoomController(null, _shopBuffFusionService);
                _activeRestRoomController.GenerateOptions(_relicInventory, _buffSystem, _random);
            }

            if (!_activeRestRoomController.IsResolved
                && optionIndex >= 0
                && optionIndex < _activeRestRoomController.GeneratedOptions.Count
                && _activeRestRoomController.GeneratedOptions[optionIndex].Kind == RestPreparationOptionKind.FreeBuffFusion
                && restPageView != null)
            {
                IReadOnlyList<ShopBuffFusionRecipeEvaluation> evaluations =
                    _activeRestRoomController.GetAvailableFusionEvaluations(_buffSystem);
                if (evaluations.Count > 0)
                {
                    restPageView.ShowFusionPanel(
                        evaluations,
                        _shopPlaceholderCurrency,
                        ResolvePoolBuffById,
                        GetOwnedUniqueSeriesBuffCount);
                    return;
                }
            }

            RestExecutionResult result = _activeRestRoomController.ExecuteOption(
                optionIndex,
                ref _shopPlaceholderCurrency,
                _nextBattlePrepState,
                _relicInventory,
                _buffSystem,
                _random);

            if (!result.Success)
            {
                restPageView?.SetRestFeedback($"> {result.Summary}", disableActionButtons: _activeRestRoomController.IsResolved);
                return;
            }

            if (result.GrantedBuff != null || result.TemperedRelic != null)
            {
                if (_buffSystem != null)
                {
                    _effectResolver = BuildEffectResolverFromActiveBuffs(_buffSystem.ActiveBuffs, _keywordParser);
                }

                mainBattleView?.UpdatePlayerBuffBar(_buffSystem?.ActiveBuffs, OwnedRelics);
            }

            restPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
            restPageView?.SetRestFeedback(
                $"> {result.Summary}（当前星尘：{_shopPlaceholderCurrency}）请点击“SKIP / LEAVE >”前往下一层。",
                disableActionButtons: true);

            if (result.GrantedBuff != null && _buffSystem != null && _buffSystem.HasPendingResonanceChoices)
            {
                TryShowNextPendingResonanceModal(onAllClaimed: () => SwitchActivePage(SessionPageType.Rest));
            }
        }

        private void HandleRestFusionConfirmed(string targetFusionBuffId)
        {
            if (_activeRestRoomController == null)
            {
                _activeRestRoomController = new RestRoomController(null, _shopBuffFusionService);
                _activeRestRoomController.GenerateOptions(_relicInventory, _buffSystem, _random);
            }

            RestExecutionResult result = _activeRestRoomController.TryExecuteFreeFusion(
                targetFusionBuffId,
                ref _shopPlaceholderCurrency,
                _buffSystem);

            if (!result.Success)
            {
                restPageView?.FusionPanelView?.SetStatusMessage($"> 无法免费融合：{result.Summary}");
                return;
            }

            if (_buffSystem != null)
            {
                _effectResolver = BuildEffectResolverFromActiveBuffs(_buffSystem.ActiveBuffs, _keywordParser);
                mainBattleView?.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
            }

            restPageView?.HideFusionPanel();
            restPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
            restPageView?.SetRestFeedback(
                $"> {result.Summary}（当前星尘：{_shopPlaceholderCurrency}）请点击“SKIP / LEAVE >”前往下一层。",
                disableActionButtons: true);

            if (_buffSystem != null && _buffSystem.HasPendingResonanceChoices)
            {
                TryShowNextPendingResonanceModal(onAllClaimed: () => SwitchActivePage(SessionPageType.Rest));
            }
        }

        private void OpenRestRoomPage(int layerNumber, int totalLayers, MapNodeData node)
        {
            _activeRestRoomController = null;
            IRoomDatabase db = GetOrCreateRoomUiRouter().Database;
            RoomDefinition restRoom = null;
            if (db != null && db.TrySelectRoom(MapNodeType.Rest, layerNumber, node != null ? node.BattleSeed : 1, out RoomDefinition selected))
            {
                restRoom = selected;
                if (!string.IsNullOrEmpty(restRoom.EventThreadId))
                {
                    _seenNarrativeThreads.Add(restRoom.EventThreadId);
                }
            }

            _activeRestRoomController = new RestRoomController(restRoom, _shopBuffFusionService);
            IReadOnlyList<RestPreparationOption> options = _activeRestRoomController.GenerateOptions(
                _relicInventory,
                _buffSystem,
                _random);
            restPageView?.RenderRestOptions(
                layerNumber,
                totalLayers,
                node,
                options,
                _shopPlaceholderCurrency,
                restRoom?.DisplayName);
        }

        private void HandleIndependentNonCombatContinueRequested()
        {
            if (_isNodeMapMode)
            {
                CompleteActivePlaceholderNode();
                return;
            }

            CompleteActiveStepNodeAndShowNextChoices();
        }

        private RelicDefinition ResolveAndGrantBossVictoryReward()
        {
            if (_rewardPoolResolver == null || _buffSystem == null || _random == null)
            {
                return null;
            }

            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;
            _pendingRewardBundle = _rewardPoolResolver.ResolveRewards(
                MapNodeType.Boss,
                _buffSystem,
                _random,
                _relicInventory?.OwnedRelicIds,
                catalog.CreateUnitTemplates(),
                GetOwnedUnitIds());

            RelicDefinition grantedRelic = _pendingRewardBundle.GuaranteedRelic
                ?? (_pendingRewardBundle.RelicChoices.Count > 0 ? _pendingRewardBundle.RelicChoices[0] : null);
            if (grantedRelic != null && _relicInventory != null)
            {
                _relicInventory.TryAdd(grantedRelic);
            }

            return grantedRelic;
        }

        /// <summary>
        /// T85 关底 Boss 胜利流转：发放主线遗物（Act 1/2 发放星盘·碎片，Act 3 发放星盘）、
        /// 推进至下一幕（保留编队/遗物/Buff/星尘）或输出黑匣子终局结局结算。
        /// </summary>
        private void HandleActBossVictoryForMapOrStepMode(bool isStepChoiceMode)
        {
            string completedActId = _runProgression.CurrentActId;
            string defeatedBossRoomId = _activeRoomSession?.Room?.RoomId ?? BossUnitId;
            _runProgression.RecordDefeatedBossRoom(defeatedBossRoomId);

            bool isFinalAct = _runProgression.IsFinalAct;
            string mainlineRelicId = isFinalAct
                ? RunProgressionState.AstrolabeCoreRelicId
                : RunProgressionState.AstrolabeShardRelicId;

            RelicDefinition grantedMainline = TryGrantMainlineRelic(mainlineRelicId);
            RelicDefinition bossBonusRelic = ResolveAndGrantBossVictoryReward();
            _runProgression.SyncOwnedRelics(_relicInventory?.OwnedRelicIds);

            if (isStepChoiceMode)
            {
                _runStepController?.CompleteCurrentNode();
            }
            else
            {
                _runMapController?.CompleteCurrentNode();
            }

            CompleteActiveCombatRoomIfPending(victory: true);
            ClearActiveRoomState();
            _activeMapNode = null;
            _activeMapBattleContext = null;
            _pendingNextStageAfterResultModal = false;

            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
            mainBattleView.SetPrimaryButtonsInteractable(false, false);
            if (isStepChoiceMode)
            {
                SwitchActivePage(SessionPageType.Result);
            }

            PlayResultStinger(true);

            if (!isFinalAct && _runProgression.TryAdvanceToNextAct(out string nextActId))
            {
                _pendingNextActAfterResultModal = true;
                _pendingNextActMapId = nextActId;

                string blackboxText = RunProgressionState.GetActTransitionBlackboxText(
                    completedActId,
                    nextActId,
                    grantedMainline != null ? grantedMainline.DisplayName : null);
                string bonusLine = bossBonusRelic != null
                    ? $"\n额外 Boss 遗物：{bossBonusRelic.DisplayName} {RarityTierUtility.FormatBracketTag(bossBonusRelic.Rarity)}"
                    : string.Empty;
                string summaryLine = $"\n生效 Buff 数：{_buffSystem.ActiveBuffs.Count}  |  已持有遗物：{OwnedRelics.Count}  |  星尘：{_shopPlaceholderCurrency}";

                mainBattleView.ShowResultModal(
                    true,
                    $"{blackboxText}{bonusLine}{summaryLine}",
                    "前往下一幕");
                return;
            }

            _pendingNextActAfterResultModal = false;
            _pendingNextActMapId = null;

            RunEndingType ending = ResolveRunEnding(defeatedHiddenBoss: false);
            string endingTitle = RunProgressionState.GetEndingDisplayName(ending);
            string endingBlackbox = RunProgressionState.GetEndingBlackboxText(ending);
            string coreLine = grantedMainline != null
                ? $"\n已拼合主线遗物：【{grantedMainline.DisplayName}】"
                : string.Empty;
            string extraLine = bossBonusRelic != null
                ? $"\n获得 Boss 遗物：{bossBonusRelic.DisplayName} {RarityTierUtility.FormatBracketTag(bossBonusRelic.Rarity)}"
                : string.Empty;

            mainBattleView.ShowResultModal(
                true,
                $"【终局达成：{endingTitle}】\n{endingBlackbox}{coreLine}{extraLine}\n生效 Buff 数：{_buffSystem.ActiveBuffs.Count}  |  已持有遗物：{OwnedRelics.Count}  |  星尘：{_shopPlaceholderCurrency}",
                "重新开始");
        }

        /// <summary>T85 结局判定入口（支持隐藏 Boss 击败与终局毁盘抉择参数）。</summary>
        public RunEndingType ResolveRunEnding(bool defeatedHiddenBoss, bool chooseDestroyAstrolabe = false)
        {
            _runProgression.SyncOwnedRelics(_relicInventory?.OwnedRelicIds);
            _runProgression.SetChooseDestroyAstrolabe(chooseDestroyAstrolabe);
            return _runProgression.ResolveEnding(defeatedHiddenBoss);
        }

        /// <summary>
        /// T85 切换至下一幕地图并从 L1 重新出发，完整保留当前编队、遗物、Buff、星尘与多幕进度。
        /// </summary>
        public void AdvanceToNextActMap(string nextActMapId)
        {
            string targetActId = string.IsNullOrWhiteSpace(nextActMapId)
                ? _runProgression.CurrentActId
                : nextActMapId.Trim();
            _runProgression.TrySetCurrentActById(targetActId);

            int actSeed = _lastSessionSeed + ((_runProgression.CurrentActIndex + 1) * 7919);
            IMapConfig nextConfig = MapConfigCatalog.Default.TryGetById(targetActId, out MapConfigDefinition def)
                ? def.WithSeed(actSeed)
                : ResolveDefaultMapConfig(actSeed);

            _activeMapNode = null;
            _activeMapBattleContext = null;
            ClearActiveRoomState();
            _lastAppliedBattleSeed = 0;
            _playerFormationStorage?.UnlockFormation();

            if (_isStepChoiceMode)
            {
                NextNodeChoiceConfig nextStepConfig = new NextNodeChoiceConfig(
                    totalLayers: nextConfig.LayerCount,
                    seed: actSeed);
                _runStepController = new RunStepController(nextStepConfig);
                EnsureIndependentPagesIfNeeded();
                RenderCurrentStepChoicesPage();
                SwitchActivePage(SessionPageType.NextNodeChoice);
                return;
            }

            if (_isNodeMapMode)
            {
                RunMapData mapData = new RunMapGenerator().Generate(nextConfig);
                _runMapController = new RunMapController(mapData);
                HideAllIndependentPages();
                UpdateBgmForPage(SessionPageType.NextNodeChoice);
                mainBattleView?.SetBattleSceneHudVisible(false);
                SetMainPageRootVisibleForMap(false);
                if (nodeMapPageView != null)
                {
                    nodeMapPageView.InitializeIfNeeded();
                    nodeMapPageView.HidePlaceholderModal();
                    nodeMapPageView.RenderMap(_runMapController);
                    nodeMapPageView.SetVisible(true);
                }
            }
        }

        private RelicDefinition TryGrantMainlineRelic(string relicId)
        {
            if (string.IsNullOrWhiteSpace(relicId) || _relicInventory == null)
            {
                return null;
            }

            if (_relicInventory.Contains(relicId))
            {
                return null;
            }

            RelicCatalog catalog = _relicCatalog ?? RelicCatalog.Default;
            if (!catalog.TryGetById(relicId, out RelicDefinition relic))
            {
                return null;
            }

            bool added = _relicInventory.TryAdd(relic);
            if (added
                && relic.EventOnly
                && StringComparer.OrdinalIgnoreCase.Equals(relic.Faction, "oblivion_arbiter"))
            {
                _runProgression?.AdjustVoidErosion(+1);
            }

            return added ? relic : null;
        }

        private void OpenRewardNodeDraft(MapNodeData node)
        {
            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;

            if (_rewardPoolResolver != null && _random != null && _buffSystem != null)
            {
                _pendingRewardBundle = _rewardPoolResolver.ResolveRewards(
                    MapNodeType.Reward,
                    _buffSystem,
                    _random,
                    _relicInventory?.OwnedRelicIds,
                    catalog.CreateUnitTemplates(),
                    GetOwnedUnitIds());
            }
            else
            {
                int choiceCount = _activeRewardRoomAdapter != null && _activeRewardRoomAdapter.BuffChoiceCount > 0
                    ? _activeRewardRoomAdapter.BuffChoiceCount
                    : 3;
                IReadOnlyList<BuffDefinition> rolled = _buffSystem != null
                    ? _buffSystem.RollChoices(choiceCount)
                    : Array.Empty<BuffDefinition>();
                _pendingRewardBundle = new NodeRewardBundle(MapNodeType.Reward, rolled);
            }

            RelicDefinition grantedRelic = _pendingRewardBundle.GuaranteedRelic
                ?? (_pendingRewardBundle.RelicChoices.Count > 0 ? _pendingRewardBundle.RelicChoices[0] : null);
            bool addedRelic = grantedRelic != null && _relicInventory != null && _relicInventory.TryAdd(grantedRelic);

            mainBattleView?.UpdatePlayerBuffBar(_buffSystem?.ActiveBuffs, OwnedRelics);

            string roomIntro = _activeRoomSession != null
                ? GetOrCreateRoomUiRouter().ResolveIntroDialogue(_activeRoomSession)
                : string.Empty;

            if (_pendingRewardBundle.BuffChoices == null || _pendingRewardBundle.BuffChoices.Count == 0)
            {
                string emptyToast = addedRelic
                    ? $"> 奖励节点 {node.NodeId}：获得遗物【{grantedRelic.DisplayName} {RarityTierUtility.FormatBracketTag(grantedRelic.Rarity)}】，当前暂无可用 Buff，已自动跳过"
                    : $"> 奖励节点 {node.NodeId}：当前暂无可用 Buff，已自动跳过";
                mainBattleView?.SetBattleToast(emptyToast);
                MapRewardNodeEntered?.Invoke(node, _pendingRewardBundle);
                if (_activeRewardRoomAdapter != null
                    && !_activeRewardRoomAdapter.IsCompleted
                    && _activeRewardRoomAdapter.AllowSkip)
                {
                    _activeRewardRoomAdapter.SkipReward();
                }

                FinalizeRewardStepAndMaybeLaunchPostBattleDraft();
                return;
            }

            string toast = addedRelic
                ? $"> 奖励节点 {node.NodeId}：获得遗物【{grantedRelic.DisplayName} {RarityTierUtility.FormatBracketTag(grantedRelic.Rarity)}】，请选择 1 项永久 Buff"
                : (!string.IsNullOrWhiteSpace(roomIntro)
                    ? $"> 奖励节点 {node.NodeId}：{roomIntro}"
                    : $"> 奖励节点 {node.NodeId}：请选择 1 项永久强化 Buff");
            mainBattleView?.SetBattleToast(toast);
            mainBattleView?.ShowBuffDraftModal(
                node.LayerIndex + 1,
                _pendingRewardBundle.BuffChoices,
                _buffSystem != null ? (Func<string, int>)_buffSystem.GetStackCount : _ => 0,
                _buffSystem != null ? (Func<BuffSeries, int>)_buffSystem.CountOwnedUniqueSeriesBuffs : _ => 0);
            MapRewardNodeEntered?.Invoke(node, _pendingRewardBundle);
        }

        private RoomUiRouter GetOrCreateRoomUiRouter()
        {
            if (_roomUiRouter == null)
            {
                _roomUiRouter = new RoomUiRouter(RoomDatabase.Default, RoomRegistry.CreateDefault());
            }

            return _roomUiRouter;
        }

        private void ClearActiveRoomState()
        {
            _activeRoomSession = null;
            _activeCombatRoomAdapter = null;
            _activeEventRoomAdapter = null;
            _activeEventLayerNumber = 0;
            _activeEventTotalLayers = 0;
            _activeEventNode = null;
            _activeRewardRoomAdapter = null;
            _activeShopRoomController = null;
            _activeShopLayerNumber = 0;
            _activeShopTotalLayers = 0;
            _activeShopNode = null;
            _activeRestRoomController = null;
            _activeRoomBgmKey = null;
            _pendingRedirectRoomId = null;
        }

        private bool TryStartActiveRoom(MapNodeType nodeType, int layer, int seed, string preferredRoomId = null)
        {
            ClearActiveRoomState();

            RoomUiRouter router = GetOrCreateRoomUiRouter();
            string resolvedPreferredRoomId = preferredRoomId;
            if (string.IsNullOrWhiteSpace(resolvedPreferredRoomId))
            {
                resolvedPreferredRoomId = TryResolveActStageRoomId(router.Database, nodeType, layer, seed);
            }

            if (!router.TryStartRoom(nodeType, layer, seed, resolvedPreferredRoomId, out RoomSession session))
            {
                return false;
            }

            _activeRoomSession = session;
            _activeRoomBgmKey = router.ResolveBgmKey(session);
            if (!string.IsNullOrEmpty(session.Room.EventThreadId))
            {
                _seenNarrativeThreads.Add(session.Room.EventThreadId);
            }

            if (session.Room.IsCombatRoom)
            {
                _activeCombatRoomAdapter = new CombatRoomUiAdapter(session, router);
            }
            else if (session.NodeType == MapNodeType.Event)
            {
                _activeEventRoomAdapter = new EventRoomUiAdapter(session, router, BuildNarrativeEvaluationContext());
            }
            else if (session.NodeType == MapNodeType.Reward)
            {
                _activeRewardRoomAdapter = new RewardRoomUiAdapter(session, router);
            }

            return true;
        }

        private string TryResolveActStageRoomId(IRoomDatabase roomDatabase, MapNodeType nodeType, int layer, int seed)
        {
            if (roomDatabase == null || _runProgression == null)
            {
                return null;
            }

            StageDatabase stageDb = StageDatabase.Default;
            if (stageDb == null || stageDb.Count == 0)
            {
                return null;
            }

            if (!stageDb.TryGetStageForLayer(layer, out StageDefinition stage, _runProgression.CurrentActId))
            {
                return null;
            }

            var candidates = new List<RoomDefinition>();
            int totalWeight = 0;
            for (int i = 0; i < stage.RoomPoolIds.Count; i++)
            {
                if (!roomDatabase.TryGetRoom(stage.RoomPoolIds[i], out RoomDefinition room))
                {
                    continue;
                }

                if (room.NodeType != nodeType
                    || room.Weight <= 0
                    || layer < room.LayerMin
                    || layer > room.LayerMax)
                {
                    continue;
                }

                candidates.Add(room);
                totalWeight += room.Weight;
            }

            if (candidates.Count == 0 || totalWeight <= 0)
            {
                return null;
            }

            var rng = new SeededRandomSource(seed);
            int roll = rng.NextInclusive(1, totalWeight);
            int cumulative = 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                cumulative += candidates[i].Weight;
                if (roll <= cumulative)
                {
                    return candidates[i].RoomId;
                }
            }

            return candidates[candidates.Count - 1].RoomId;
        }

        private void OpenShopRoomPage(int layerNumber, int totalLayers, MapNodeData node)
        {
            _activeShopRoomController = null;
            _activeShopLayerNumber = layerNumber;
            _activeShopTotalLayers = totalLayers;
            _activeShopNode = node;

            IRoomDatabase db = GetOrCreateRoomUiRouter().Database;
            if (db != null && db.TrySelectRoom(MapNodeType.Shop, layerNumber, node != null ? node.BattleSeed : 1, out RoomDefinition shopRoom))
            {
                if (!string.IsNullOrEmpty(shopRoom.EventThreadId))
                {
                    _seenNarrativeThreads.Add(shopRoom.EventThreadId);
                }

                _activeShopRoomController = new ShopRoomController(shopRoom, fusionService: _shopBuffFusionService);
                RenderActiveShopView(layerNumber, totalLayers, node);
                return;
            }

            shopPageView?.RenderShop(layerNumber, totalLayers, node, _shopPlaceholderCurrency);
            shopPageView?.UpdateFeaturedRelicStates(
                id => _relicInventory != null && _relicInventory.Contains(id),
                relic => relic != null && relic.Rarity != RarityTier.ThreeStar);
            SyncShopFusionServiceSummary();
        }

        private void RenderActiveShopView(int layerNumber, int totalLayers, MapNodeData node)
        {
            if (_activeShopRoomController == null)
            {
                return;
            }

            RelicCatalog relicCatalog = _relicCatalog ?? RelicCatalog.Default;
            IReadOnlyList<ShopOfferRuntimeState> states = _activeShopRoomController.GetAllOfferStates(
                _shopPlaceholderCurrency,
                BuildNarrativeEvaluationContext(),
                _buffSystem,
                _relicInventory,
                relicCatalog);

            var slotItems = new ShopPageView.ShopItemSlotData[states.Count];
            var featuredRelics = new List<RelicDefinition>(3);
            var featuredIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < states.Count; i++)
            {
                ShopOfferRuntimeState st = states[i];
                RelicDefinition resolvedRelic = null;
                if (st.Section == ShopSectionKind.Relic
                    && !string.IsNullOrWhiteSpace(st.Definition.TargetId)
                    && relicCatalog.TryGetById(st.Definition.TargetId, out RelicDefinition foundRelic))
                {
                    resolvedRelic = foundRelic;
                    if (featuredRelics.Count < 3
                        && foundRelic.Rarity != RarityTier.ThreeStar
                        && !foundRelic.BossOnly
                        && !foundRelic.EventOnly
                        && featuredIds.Add(foundRelic.RelicId))
                    {
                        featuredRelics.Add(foundRelic);
                    }
                }

                string desc = FormatShopOfferDescription(st);
                bool nonCurrencyEligible = IsOfferEligibleIgnoringCurrency(st);
                slotItems[i] = new ShopPageView.ShopItemSlotData(
                    st.Definition.DisplayName,
                    st.EffectivePrice,
                    desc,
                    st.RemainingStock,
                    resolvedRelic,
                    st.LoreText,
                    nonCurrencyEligible,
                    nonCurrencyEligible ? string.Empty : st.UnpurchasableReason);
            }

            // 中排陈列 3 件未持有 1★/2★ 常规可购遗物（严格隔离 3★ 特殊机制遗物）
            if (featuredRelics.Count < 3)
            {
                IReadOnlyList<RelicDefinition> unowned = relicCatalog.GetUnowned(_relicInventory?.OwnedRelicIds);
                RarityTier[] regularTiers = { RarityTier.OneStar, RarityTier.TwoStar };
                for (int t = 0; t < regularTiers.Length && featuredRelics.Count < 3; t++)
                {
                    for (int u = 0; u < unowned.Count && featuredRelics.Count < 3; u++)
                    {
                        RelicDefinition candidate = unowned[u];
                        if (candidate != null
                            && !candidate.BossOnly
                            && !candidate.EventOnly
                            && candidate.Rarity == regularTiers[t]
                            && featuredIds.Add(candidate.RelicId))
                        {
                            featuredRelics.Add(candidate);
                            break;
                        }
                    }
                }

                for (int u = 0; u < unowned.Count && featuredRelics.Count < 3; u++)
                {
                    RelicDefinition candidate = unowned[u];
                    if (candidate != null
                        && !candidate.BossOnly
                        && !candidate.EventOnly
                        && candidate.Rarity != RarityTier.ThreeStar
                        && featuredIds.Add(candidate.RelicId))
                    {
                        featuredRelics.Add(candidate);
                    }
                }
            }

            shopPageView?.RenderShop(layerNumber, totalLayers, node, _shopPlaceholderCurrency, slotItems, featuredRelics);
            shopPageView?.UpdateRefreshCost(_activeShopRoomController.CurrentRefreshCost);
            shopPageView?.UpdateFeaturedRelicStates(
                id => _relicInventory != null && _relicInventory.Contains(id),
                relic => relic != null && relic.Rarity != RarityTier.ThreeStar);
            SyncShopFusionServiceSummary();
            shopPageView?.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
        }

        private void SyncActiveShopViewStates()
        {
            if (shopPageView == null)
            {
                return;
            }

            if (_activeShopRoomController != null)
            {
                RelicCatalog relicCatalog = _relicCatalog ?? RelicCatalog.Default;
                IReadOnlyList<ShopOfferRuntimeState> states = _activeShopRoomController.GetAllOfferStates(
                    _shopPlaceholderCurrency,
                    BuildNarrativeEvaluationContext(),
                    _buffSystem,
                    _relicInventory,
                    relicCatalog);

                for (int i = 0; i < states.Count; i++)
                {
                    ShopOfferRuntimeState st = states[i];
                    bool nonCurrencyEligible = IsOfferEligibleIgnoringCurrency(st);
                    shopPageView.UpdateSlotPurchaseState(
                        i,
                        nonCurrencyEligible,
                        nonCurrencyEligible ? string.Empty : st.UnpurchasableReason,
                        FormatShopOfferDescription(st));
                }

                shopPageView.UpdateRefreshCost(_activeShopRoomController.CurrentRefreshCost);
            }

            shopPageView.UpdateFeaturedRelicStates(
                id => _relicInventory != null && _relicInventory.Contains(id),
                relic => relic != null && relic.Rarity != RarityTier.ThreeStar);
            SyncShopFusionServiceSummary();
            shopPageView.UpdateCurrencyDisplay(_shopPlaceholderCurrency);
        }

        private void SyncShopFusionServiceSummary()
        {
            if (shopPageView == null)
            {
                return;
            }

            int currentCost = _activeShopRoomController != null
                ? _activeShopRoomController.CurrentFusionCost
                : _shopBuffFusionService.CurrentFusionCost;
            int availableCount = _activeShopRoomController != null
                ? _activeShopRoomController.GetAvailableFusionRecipes(_buffSystem).Count
                : (_buffSystem != null
                    ? _shopBuffFusionService.GetAvailableFusionRecipes(_buffSystem.ActiveBuffs, _buffSystem.Pool).Count
                    : 0);

            shopPageView.UpdateFusionServiceSummary(currentCost, availableCount);
        }

        private IReadOnlyList<ShopBuffFusionRecipeEvaluation> BuildShopFusionEvaluations()
        {
            if (_activeShopRoomController != null)
            {
                return _activeShopRoomController.GetAvailableFusionEvaluations(_shopPlaceholderCurrency, _buffSystem);
            }

            if (_buffSystem == null)
            {
                return Array.Empty<ShopBuffFusionRecipeEvaluation>();
            }

            IReadOnlyList<BuffDefinition> available = _shopBuffFusionService.GetAvailableFusionRecipes(
                _buffSystem.ActiveBuffs,
                _buffSystem.Pool);
            if (available.Count == 0)
            {
                return Array.Empty<ShopBuffFusionRecipeEvaluation>();
            }

            var evals = new ShopBuffFusionRecipeEvaluation[available.Count];
            for (int i = 0; i < available.Count; i++)
            {
                evals[i] = _shopBuffFusionService.EvaluateRecipe(
                    available[i].BuffId,
                    _shopPlaceholderCurrency,
                    _buffSystem.ActiveBuffs,
                    _buffSystem.Pool,
                    isFree: false);
            }

            return Array.AsReadOnly(evals);
        }

        private BuffDefinition ResolvePoolBuffById(string buffId)
        {
            if (_buffSystem != null && _buffSystem.TryGetPoolBuff(buffId, out BuffDefinition def))
            {
                return def;
            }

            return null;
        }

        private int GetOwnedUniqueSeriesBuffCount(BuffSeries series)
        {
            return _buffSystem != null ? _buffSystem.CountOwnedUniqueSeriesBuffs(series) : 0;
        }

        private static bool IsOfferEligibleIgnoringCurrency(ShopOfferRuntimeState state)
        {
            if (state == null)
            {
                return false;
            }

            return state.CanPurchase || state.FailureKind == ShopPurchaseFailureKind.InsufficientCurrency;
        }

        private static string FormatShopOfferDescription(ShopOfferRuntimeState st)
        {
            string sectionTag = $"[{ShopRoomController.GetSectionDisplayName(st.Section)}]";
            return st.CanPurchase
                ? $"{sectionTag} {st.Definition.Description}"
                : $"{sectionTag} {st.Definition.Description}\n[不可购：{st.UnpurchasableReason}]";
        }

        private NarrativeEvaluationContext BuildNarrativeEvaluationContext()
        {
            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;
            var party = new List<NarrativePartyUnitInfo>(_playerUnits.Count);
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase unit = _playerUnits[i];
                if (unit == null)
                {
                    continue;
                }

                catalog.TryGetDefinition(unit.InstanceId, out CharacterDefinition def);
                party.Add(NarrativePartyUnitInfo.FromCharacter(unit, def));
            }

            var ownedBuffIds = new List<string>();
            if (_buffSystem != null)
            {
                IReadOnlyList<BuffDefinition> active = _buffSystem.ActiveBuffs;
                for (int i = 0; i < active.Count; i++)
                {
                    ownedBuffIds.Add(active[i].BuffId);
                }
            }

            return new NarrativeEvaluationContext(
                partyUnits: party,
                ownedRelicIds: _relicInventory?.OwnedRelicIds,
                ownedBuffIds: ownedBuffIds,
                currency: _shopPlaceholderCurrency,
                seenThreadIds: _seenNarrativeThreads);
        }

        private bool HasAlivePartyUnit(string unitId)
        {
            for (int i = 0; i < _playerUnits.Count; i++)
            {
                ICharacterBase unit = _playerUnits[i];
                if (unit != null && unit.IsAlive && StringComparer.Ordinal.Equals(unit.InstanceId, unitId))
                {
                    return true;
                }
            }

            return false;
        }

        private void UpdateRewardAntiRepeatAndPity(NodeRewardBundle bundle)
        {
            if (bundle == null)
            {
                return;
            }

            if (bundle.HasRelicReward)
            {
                _noRelicStreakCount = 0;
            }
            else
            {
                _noRelicStreakCount++;
            }

            if (_recentOfferedBuffIds.Count >= 9)
            {
                _recentOfferedBuffIds.Clear();
            }

            for (int i = 0; i < bundle.BuffChoices.Count; i++)
            {
                _recentOfferedBuffIds.Add(bundle.BuffChoices[i].BuffId);
            }
        }

        private void CompleteActiveCombatRoomIfPending(bool victory)
        {
            if (_activeCombatRoomAdapter == null || _activeCombatRoomAdapter.IsCompleted)
            {
                return;
            }

            _activeCombatRoomAdapter.CompleteCombat(victory);
        }

        private void OpenPostStageBuffChoice(int clearedStageIndex)
        {
            MapNodeType nodeType = GetCurrentRewardNodeType();
            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;

            if (_rewardPoolResolver != null && _random != null && _buffSystem != null)
            {
                _pendingRewardBundle = _rewardPoolResolver.ResolveRewards(
                    nodeType,
                    _buffSystem,
                    _random,
                    _relicInventory?.OwnedRelicIds,
                    catalog.CreateUnitTemplates(),
                    GetOwnedUnitIds());
            }
            else
            {
                IReadOnlyList<BuffDefinition> rolled = _buffSystem != null
                    ? _buffSystem.RollChoices(3)
                    : Array.Empty<BuffDefinition>();
                _pendingRewardBundle = new NodeRewardBundle(nodeType, rolled);
            }

            RelicDefinition grantedRelic = _pendingRewardBundle.GuaranteedRelic
                ?? (_pendingRewardBundle.RelicChoices.Count > 0 ? _pendingRewardBundle.RelicChoices[0] : null);
            bool addedRelic = grantedRelic != null && _relicInventory != null && _relicInventory.TryAdd(grantedRelic);

            mainBattleView?.UpdatePlayerBuffBar(_buffSystem?.ActiveBuffs, OwnedRelics);

            string tierLabel = FormatRewardNodeTierLabel(nodeType);
            if (_pendingRewardBundle.BuffChoices == null || _pendingRewardBundle.BuffChoices.Count == 0)
            {
                string emptyToast = addedRelic
                    ? $"{tierLabel}胜利！获得遗物【{grantedRelic.DisplayName} {RarityTierUtility.FormatBracketTag(grantedRelic.Rarity)}】，当前暂无可用 Buff，已自动跳过"
                    : $"第 {clearedStageIndex} 关（{tierLabel}）胜利！当前暂无可用 Buff，已自动跳过";
                mainBattleView?.SetBattleToast(emptyToast);
                FinalizeRewardStepAndMaybeLaunchPostBattleDraft();
                return;
            }

            string toast = addedRelic
                ? $"{tierLabel}胜利！获得遗物【{grantedRelic.DisplayName} {RarityTierUtility.FormatBracketTag(grantedRelic.Rarity)}】，请选择 1 项永久 Buff"
                : $"第 {clearedStageIndex} 关（{tierLabel}）胜利！请选择 1 项永久强化 Buff";
            mainBattleView?.SetBattleToast(toast);
            mainBattleView?.ShowBuffDraftModal(
                clearedStageIndex,
                _pendingRewardBundle.BuffChoices,
                _buffSystem != null ? (Func<string, int>)_buffSystem.GetStackCount : _ => 0,
                _buffSystem != null ? (Func<BuffSeries, int>)_buffSystem.CountOwnedUniqueSeriesBuffs : _ => 0);
        }

        private void TryRecruitNewRosterUnit(int clearedStageIndex)
        {
            if (_draftService == null)
            {
                return;
            }

            CharacterTemplateCatalog catalog = _characterCatalog ?? CharacterTemplateCatalog.Default;
            RewardPoolResolver resolver = _rewardPoolResolver ?? new RewardPoolResolver(_relicCatalog ?? RelicCatalog.Default);
            IReadOnlyList<string> ownedIds = GetOwnedUnitIds();

            MapNodeType nodeType = GetCurrentRewardNodeType();
            if (nodeType != MapNodeType.Battle
                && nodeType != MapNodeType.Elite
                && nodeType != MapNodeType.Boss)
            {
                _pendingRewardBundle = null;
                return;
            }

            UnitTemplate newRecruit = _pendingRewardBundle?.RecruitCandidate;
            if (newRecruit == null || ContainsUnitId(ownedIds, newRecruit.UnitId))
            {
                newRecruit = resolver.RollRecruitCandidate(
                    nodeType,
                    catalog.CreateUnitTemplates(),
                    ownedIds,
                    _random);
            }

            _pendingRewardBundle = null;

            if (newRecruit != null && CharacterAcquisitionGuard.TryAcquireUnit(
                _draftService,
                newRecruit,
                CharacterAcquisitionContext.ForPostBattleDraft(isPostBattleSettlement: true),
                out _))
            {
                CharacterProfile profile = CharacterProfileCatalog.Default.Resolve(
                    newRecruit.UnitId,
                    newRecruit.RoleType,
                    TeamSide.Player);
                mainBattleView?.SetBattleToast(
                    $"新援军【{profile.DisplayName} {RarityTierUtility.FormatBracketTag(newRecruit.Rarity)}】已加入备战池！可点击“布阵”编入阵型。");
            }
        }

        /// <summary>
        /// 从单点角色目录经 SpriteDraftService.RollUniqueCandidates 无放回随机抽取开局角色，
        /// 并保证至少包含 1 名 Tank 或 Balanced（避免纯脆皮开局），全程走注入的 IRandomSource。
        /// </summary>
        public static IReadOnlyList<UnitTemplate> RollStarterRosterWithFrontlineGuarantee(
            IReadOnlyList<UnitTemplate> fullPool,
            IRandomSource random,
            IGameConfig config = null,
            int starterCount = StarterTeamSize)
        {
            if (fullPool == null)
            {
                throw new ArgumentNullException(nameof(fullPool));
            }

            if (random == null)
            {
                throw new ArgumentNullException(nameof(random));
            }

            if (starterCount <= 0 || fullPool.Count == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            var poolDraft = new SpriteDraftService(fullPool, random, config);
            IReadOnlyList<UnitTemplate> rolled = poolDraft.RollUniqueCandidates(starterCount);
            if (rolled.Count == 0)
            {
                return Array.Empty<UnitTemplate>();
            }

            var selected = new List<UnitTemplate>(rolled.Count);
            bool hasFrontline = false;
            var selectedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rolled.Count; i++)
            {
                UnitTemplate unit = rolled[i];
                selected.Add(unit);
                selectedIds.Add(unit.UnitId);
                if (IsFrontlineRole(unit.RoleType))
                {
                    hasFrontline = true;
                }
            }

            if (!hasFrontline)
            {
                var remainingFrontline = new List<UnitTemplate>();
                for (int i = 0; i < fullPool.Count; i++)
                {
                    UnitTemplate candidate = fullPool[i];
                    if (candidate != null
                        && !selectedIds.Contains(candidate.UnitId)
                        && IsFrontlineRole(candidate.RoleType))
                    {
                        remainingFrontline.Add(candidate);
                    }
                }

                if (remainingFrontline.Count > 0)
                {
                    int pickIndex = random.NextInclusive(0, remainingFrontline.Count - 1);
                    selected[selected.Count - 1] = remainingFrontline[pickIndex];
                }
            }

            return selected.AsReadOnly();
        }

        private static bool IsFrontlineRole(RoleType roleType)
        {
            return roleType == RoleType.Tank || roleType == RoleType.Balanced;
        }

        private IReadOnlyList<string> GetOwnedUnitIds()
        {
            if (_draftService == null || _draftService.Roster.Count == 0)
            {
                return Array.Empty<string>();
            }

            IReadOnlyList<UnitTemplate> roster = _draftService.Roster;
            var ids = new string[roster.Count];
            for (int i = 0; i < roster.Count; i++)
            {
                ids[i] = roster[i].UnitId;
            }

            return ids;
        }

        private static bool ContainsUnitId(IReadOnlyList<string> ids, string unitId)
        {
            if (ids == null || string.IsNullOrWhiteSpace(unitId))
            {
                return false;
            }

            for (int i = 0; i < ids.Count; i++)
            {
                if (StringComparer.Ordinal.Equals(ids[i], unitId))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FormatRewardNodeTierLabel(MapNodeType nodeType)
        {
            switch (nodeType)
            {
                case MapNodeType.Elite:
                    return "精英节点";
                case MapNodeType.Boss:
                    return "Boss 节点";
                case MapNodeType.Reward:
                    return "奖励节点";
                default:
                    return "普通战斗";
            }
        }

        private Dictionary<string, UnitTemplate> BuildRosterLookup()
        {
            IReadOnlyList<UnitTemplate> roster = _draftService.Roster;
            var map = new Dictionary<string, UnitTemplate>(roster.Count, StringComparer.Ordinal);
            for (int i = 0; i < roster.Count; i++)
            {
                map[roster[i].UnitId] = roster[i];
            }

            return map;
        }
    }
}
