using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Character;
using StarGrid.Core.Config;
using StarGrid.Core.Draft;
using StarGrid.Core.Grid;
using StarGrid.Core.Map;
using StarGrid.Core.Rooms;
using StarGrid.Core.Stage;
using TMPro;
using UnityEngine;

namespace StarGrid.UI
{
    public sealed partial class GameSessionPresenter
    {
        private void UpdateBgmForPage(SessionPageType targetPage, MapNodeType? explicitNodeType = null)
        {
            MapNodeType? nodeType = explicitNodeType ?? ResolveCurrentNodeTypeForBgm(targetPage);
            BgmTrackId? track = BgmController.ResolveTrackForPage(targetPage, nodeType);
            if (!track.HasValue)
            {
                return;
            }

            BgmController controller = EnsureBgmController();
            if (controller == null)
            {
                return;
            }

            if (track.Value == BgmTrackId.MainMenu && mainMenuBgmClip != null)
            {
                controller.PlayBgm(mainMenuBgmClip);
                return;
            }

            controller.PlayTrack(track);
        }

        private void PlayResultStinger(bool isVictory)
        {
            BgmController controller = EnsureBgmController();
            controller?.PlayStinger(isVictory ? BgmTrackId.StingerVictory : BgmTrackId.StingerDefeat);
        }

        private MapNodeType? ResolveCurrentNodeTypeForBgm(SessionPageType targetPage)
        {
            if (targetPage != SessionPageType.Battle)
            {
                return _activeMapNode != null ? (MapNodeType?)_activeMapNode.NodeType : null;
            }

            if (_activeMapNode != null)
            {
                return _activeMapNode.NodeType;
            }

            if (_activeMapBattleContext != null)
            {
                if (_activeMapBattleContext.IsBoss)
                {
                    return MapNodeType.Boss;
                }

                if (_activeMapBattleContext.IsElite)
                {
                    return MapNodeType.Elite;
                }

                return MapNodeType.Battle;
            }

            if (_stageManager != null && _config != null && _stageManager.CurrentStageIndex >= _config.TotalStages)
            {
                return MapNodeType.Boss;
            }

            return MapNodeType.Battle;
        }

        private BgmController EnsureBgmController()
        {
            if (bgmController == null)
            {
                bgmController = GetComponent<BgmController>();
                if (bgmController == null)
                {
                    bgmController = gameObject.AddComponent<BgmController>();
                }
            }

            if (bgmController != null && _currentSettings != null)
            {
                bgmController.SetVolume(_currentSettings.BgmVolume);
            }

            return bgmController;
        }

        private SfxController EnsureSfxController()
        {
            if (sfxController == null)
            {
                sfxController = GetComponent<SfxController>();
                if (sfxController == null)
                {
                    sfxController = gameObject.AddComponent<SfxController>();
                }
            }

            if (sfxController != null && _currentSettings != null)
            {
                sfxController.SetVolume(_currentSettings.SfxVolume);
            }

            return sfxController;
        }

        private void AttachUiButtonSfxToAllViews()
        {
            SfxController sfx = EnsureSfxController();
            if (sfx == null)
            {
                return;
            }

            SfxController.AttachButtonsUnder(startPageView != null ? startPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(mainBattleView != null ? mainBattleView.transform : null, sfx);
            SfxController.AttachButtonsUnder(settingsPanelView != null ? settingsPanelView.transform : null, sfx);
            SfxController.AttachButtonsUnder(characterInfoPageView != null ? characterInfoPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(enemyDetailPageView != null ? enemyDetailPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(nodeMapPageView != null ? nodeMapPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(nextNodeChoicePageView != null ? nextNodeChoicePageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(rewardPageView != null ? rewardPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(eventPageView != null ? eventPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(shopPageView != null ? shopPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(restPageView != null ? restPageView.transform : null, sfx);
            SfxController.AttachButtonsUnder(dialogueBoxView != null ? dialogueBoxView.transform : null, sfx);
            SfxController.AttachButtonsUnder(characterDraftView != null ? characterDraftView.transform : null, sfx);
        }

        private void HandleDeployRequested()
        {
            if (_isBattlePlaying || _playerFormation == null || _playerFormationStorage.IsLocked)
            {
                return;
            }

            CaptureDeployBackupSnapshot();
            _selectedRosterUnitId = null;
            mainBattleView.HideUnitHoverTooltip();
            mainBattleView.SetDeployModalVisible(true);
            RefreshDeployModalView();
        }

        private void HandleDeployConfirmRequested()
        {
            _deployBackupSnapshot.Clear();
            _selectedRosterUnitId = null;
            mainBattleView.SetDeployModalVisible(false);
            if (_playerUnits.Count == 0)
            {
                mainBattleView.SetBattleToast(EmptyFormationPromptText);
            }
            else
            {
                mainBattleView.SetBattleToast($"已上阵 {_playerUnits.Count} 名角色，可点击“开始战斗”");
            }

            RefreshPrimaryButtonsState();
        }

        private void HandleDeployExitRequested()
        {
            RestoreDeployBackupSnapshot();
            _selectedRosterUnitId = null;
            mainBattleView.SetDeployModalVisible(false);
            SyncAfterFormationEdited();
        }

        private void HandleRosterUnitClicked(string unitId)
        {
            if (_isBattlePlaying || _playerFormationStorage.IsLocked)
            {
                return;
            }

            _selectedRosterUnitId = StringComparer.Ordinal.Equals(_selectedRosterUnitId, unitId)
                ? null
                : unitId;

            RefreshDeployModalView();
        }

        private void HandleDeploySlotClicked(int slotIndex)
        {
            if (_isBattlePlaying || _playerFormationStorage.IsLocked)
            {
                return;
            }

            bool hasOccupant = _playerFormation.TryGetUnitAt(slotIndex, out string occupantId);

            if (string.IsNullOrEmpty(_selectedRosterUnitId))
            {
                if (hasOccupant)
                {
                    _playerFormation.TryRemove(slotIndex);
                    SyncAfterFormationEdited();
                }

                return;
            }

            int selectedCurrentSlot = FindDeployedSlot(_selectedRosterUnitId);

            if (hasOccupant && StringComparer.Ordinal.Equals(occupantId, _selectedRosterUnitId))
            {
                _playerFormation.TryRemove(slotIndex);
                _selectedRosterUnitId = null;
                SyncAfterFormationEdited();
                return;
            }

            if (!hasOccupant)
            {
                if (selectedCurrentSlot > 0)
                {
                    _playerFormation.TryRemove(selectedCurrentSlot);
                }

                if (!_playerFormation.TryDeploy(_selectedRosterUnitId, slotIndex) && selectedCurrentSlot > 0)
                {
                    _playerFormation.TryDeploy(_selectedRosterUnitId, selectedCurrentSlot);
                }
            }
            else
            {
                _playerFormation.TryRemove(slotIndex);
                if (selectedCurrentSlot > 0)
                {
                    _playerFormation.TryRemove(selectedCurrentSlot);
                    _playerFormation.TryDeploy(_selectedRosterUnitId, slotIndex);
                    _playerFormation.TryDeploy(occupantId, selectedCurrentSlot);
                }
                else
                {
                    if (!_playerFormation.TryDeploy(_selectedRosterUnitId, slotIndex))
                    {
                        _playerFormation.TryDeploy(occupantId, slotIndex);
                    }
                }
            }

            _selectedRosterUnitId = null;
            SyncAfterFormationEdited();
        }

        private void HandleRosterUnitDroppedOnDeploySlot(string unitId, int targetSlotIndex)
        {
            if (_isBattlePlaying
                || _playerFormation == null
                || _playerFormationStorage == null
                || _playerFormationStorage.IsLocked
                || string.IsNullOrWhiteSpace(unitId))
            {
                return;
            }

            if (targetSlotIndex < GridSlotMapping.MinSlotIndex || targetSlotIndex > GridSlotMapping.MaxSlotIndex)
            {
                return;
            }

            if (!BuildRosterLookup().ContainsKey(unitId))
            {
                return;
            }

            int sourceSlot = FindDeployedSlot(unitId);
            bool hasOccupant = _playerFormation.TryGetUnitAt(targetSlotIndex, out string occupantId);

            if (hasOccupant && StringComparer.Ordinal.Equals(occupantId, unitId))
            {
                _selectedRosterUnitId = null;
                RefreshDeployModalView();
                return;
            }

            if (!hasOccupant)
            {
                if (sourceSlot > 0)
                {
                    _playerFormation.TryRemove(sourceSlot);
                    if (!_playerFormation.TryDeploy(unitId, targetSlotIndex))
                    {
                        _playerFormation.TryDeploy(unitId, sourceSlot);
                    }
                }
                else
                {
                    if (!_playerFormation.TryDeploy(unitId, targetSlotIndex))
                    {
                        mainBattleView.SetBattleToast(
                            $"已达最大上阵人数（{_playerFormation.MaxDeployedUnits}/{_playerFormation.MaxDeployedUnits}），可拖至已占格替换或先下阵角色。");
                        _selectedRosterUnitId = null;
                        RefreshDeployModalView();
                        return;
                    }
                }
            }
            else
            {
                _playerFormation.TryRemove(targetSlotIndex);
                if (sourceSlot > 0)
                {
                    _playerFormation.TryRemove(sourceSlot);
                    bool deployedDragged = _playerFormation.TryDeploy(unitId, targetSlotIndex);
                    bool deployedOccupant = _playerFormation.TryDeploy(occupantId, sourceSlot);
                    if (!deployedDragged || !deployedOccupant)
                    {
                        _playerFormation.TryRemove(targetSlotIndex);
                        _playerFormation.TryRemove(sourceSlot);
                        _playerFormation.TryDeploy(occupantId, targetSlotIndex);
                        _playerFormation.TryDeploy(unitId, sourceSlot);
                    }
                }
                else
                {
                    if (!_playerFormation.TryDeploy(unitId, targetSlotIndex))
                    {
                        _playerFormation.TryDeploy(occupantId, targetSlotIndex);
                    }
                }
            }

            _selectedRosterUnitId = null;
            SyncAfterFormationEdited();
        }

        private void HandleDeploySlotDroppedOnDeploySlot(int sourceSlotIndex, int targetSlotIndex)
        {
            if (_isBattlePlaying
                || _playerFormation == null
                || _playerFormationStorage == null
                || _playerFormationStorage.IsLocked)
            {
                return;
            }

            if (sourceSlotIndex == targetSlotIndex
                || sourceSlotIndex < GridSlotMapping.MinSlotIndex
                || sourceSlotIndex > GridSlotMapping.MaxSlotIndex
                || targetSlotIndex < GridSlotMapping.MinSlotIndex
                || targetSlotIndex > GridSlotMapping.MaxSlotIndex)
            {
                return;
            }

            if (!_playerFormation.TryGetUnitAt(sourceSlotIndex, out string sourceUnitId)
                || string.IsNullOrWhiteSpace(sourceUnitId))
            {
                return;
            }

            bool hasTargetOccupant = _playerFormation.TryGetUnitAt(targetSlotIndex, out string targetUnitId);
            _playerFormation.TryRemove(sourceSlotIndex);

            if (!hasTargetOccupant)
            {
                if (!_playerFormation.TryDeploy(sourceUnitId, targetSlotIndex))
                {
                    _playerFormation.TryDeploy(sourceUnitId, sourceSlotIndex);
                }
            }
            else
            {
                _playerFormation.TryRemove(targetSlotIndex);
                bool deployedSource = _playerFormation.TryDeploy(sourceUnitId, targetSlotIndex);
                bool deployedTarget = _playerFormation.TryDeploy(targetUnitId, sourceSlotIndex);
                if (!deployedSource || !deployedTarget)
                {
                    _playerFormation.TryRemove(targetSlotIndex);
                    _playerFormation.TryRemove(sourceSlotIndex);
                    _playerFormation.TryDeploy(sourceUnitId, sourceSlotIndex);
                    _playerFormation.TryDeploy(targetUnitId, targetSlotIndex);
                }
            }

            _selectedRosterUnitId = null;
            SyncAfterFormationEdited();
        }

        private void HandleDeploySlotDraggedOutToRoster(int sourceSlotIndex)
        {
            if (_isBattlePlaying
                || _playerFormation == null
                || _playerFormationStorage == null
                || _playerFormationStorage.IsLocked)
            {
                return;
            }

            if (sourceSlotIndex < GridSlotMapping.MinSlotIndex || sourceSlotIndex > GridSlotMapping.MaxSlotIndex)
            {
                return;
            }

            if (_playerFormation.TryRemove(sourceSlotIndex))
            {
                _selectedRosterUnitId = null;
                SyncAfterFormationEdited();
            }
        }

        private void HandleStageRulesRequested()
        {
            int stageIndex = GetCurrentEncounterStageIndex();
            string title = $"第 {stageIndex} 关规则说明";
            string roomDisplayName = ResolveCurrentStageRulesRoomDisplayName(stageIndex);
            IReadOnlyList<CombatRoomRuleDefinition> roomRules = ResolveEffectiveCombatRoomRules(stageIndex);
            string body = BuildStageRulesDescription(stageIndex, roomDisplayName, roomRules, _enemyUnits);
            mainBattleView.ShowStageRulesModal(title, body);
        }

        private string ResolveCurrentStageRulesRoomDisplayName(int stageIndex)
        {
            if (_activeRoomSession?.Room != null && !string.IsNullOrWhiteSpace(_activeRoomSession.Room.DisplayName))
            {
                return _activeRoomSession.Room.DisplayName.Trim();
            }

            if (stageIndex >= 3 || _currentBoss != null)
            {
                RoomDefinition defaultBossRoom = ResolveDefaultStage3BossRoom();
                if (defaultBossRoom != null && !string.IsNullOrWhiteSpace(defaultBossRoom.DisplayName))
                {
                    return defaultBossRoom.DisplayName.Trim();
                }
            }

            return null;
        }

        private void HandleStageRulesCloseRequested()
        {
            mainBattleView.HideStageRulesModal();
        }

        private void HandleCharacterInfoRequested()
        {
            if (_isBattlePlaying
                || (_playerFormationStorage != null && _playerFormationStorage.IsLocked)
                || _draftService == null
                || characterInfoPageView == null)
            {
                return;
            }

            mainBattleView.HideUnitHoverTooltip();
            UnitHoverTooltipView sharedTooltip = mainBattleView.HoverTooltipView;
            if (sharedTooltip != null
                && (sharedTooltip.transform.parent == null || sharedTooltip.transform.parent.gameObject.activeInHierarchy))
            {
                characterInfoPageView.SetHoverTooltipViewIfMissing(sharedTooltip);
            }

            characterInfoPageView.Open(_draftService.Roster);
        }

        private void HandleCharacterInfoCloseRequested()
        {
            characterInfoPageView?.Close();
        }

        private void HandleEnemyDetailRequested()
        {
            if (_isBattlePlaying || (_playerFormationStorage != null && _playerFormationStorage.IsLocked))
            {
                return;
            }

            if (_enemyUnits.Count == 0)
            {
                mainBattleView?.SetBattleToast("当前暂无在阵敌军可查看。");
                return;
            }

            mainBattleView?.HideUnitHoverTooltip();
            EnsureEnemyDetailPageIfNeeded();
            if (enemyDetailPageView == null)
            {
                return;
            }

            UnitHoverTooltipView sharedTooltip = mainBattleView != null ? mainBattleView.HoverTooltipView : null;
            // 仅当共享浮窗与敌人详情页处于同一父节点下时才注入，避免跨父级（MainPageRoot vs MainCanvas）被全屏背景遮挡
            if (sharedTooltip != null
                && sharedTooltip.transform.parent == enemyDetailPageView.transform.parent
                && (sharedTooltip.transform.parent == null || sharedTooltip.transform.parent.gameObject.activeInHierarchy))
            {
                enemyDetailPageView.SetHoverTooltipViewIfMissing(sharedTooltip);
            }

            var placements = new List<UnitPlacementInfo>(_enemyUnits.Count);
            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase unit = _enemyUnits[i];
                if (unit == null)
                {
                    continue;
                }

                bool isBoss = _currentBoss != null && ReferenceEquals(unit, _currentBoss);
                placements.Add(UnitPlacementInfo.FromCharacter(unit, isBoss: isBoss));
            }

            string stageTitle = BuildEnemyDetailStageTitle();
            enemyDetailPageView.Open(stageTitle, placements, ResolveEnemyProfileForDetail);
        }

        private void HandleEnemyDetailCloseRequested()
        {
            enemyDetailPageView?.Close();
        }

        private void EnsureEnemyDetailPageIfNeeded()
        {
            if (enemyDetailPageView == null)
            {
                Transform parent = ResolveIndependentPageParent();
                TMP_Text fontSource = mainBattleView != null ? mainBattleView.FontSourceText : null;
                var go = new GameObject("EnemyDetailPage_Runtime", typeof(RectTransform));
                go.SetActive(false);
                go.transform.SetParent(parent, false);

                if (settingsPanelView != null && settingsPanelView.transform.parent == parent)
                {
                    go.transform.SetSiblingIndex(settingsPanelView.transform.GetSiblingIndex());
                }

                enemyDetailPageView = go.AddComponent<EnemyDetailPageView>();
                enemyDetailPageView.SetFontSource(fontSource);
                enemyDetailPageView.InitializeIfNeeded();
            }
            else
            {
                enemyDetailPageView.SetFontSource(mainBattleView != null ? mainBattleView.FontSourceText : null);
                enemyDetailPageView.InitializeIfNeeded();
            }

            BindEnemyDetailPageEvents();
            AttachUiButtonSfxToAllViews();
        }

        private void BindEnemyDetailPageEvents()
        {
            if (_enemyDetailEventsBound || enemyDetailPageView == null)
            {
                return;
            }

            enemyDetailPageView.CloseRequested += HandleEnemyDetailCloseRequested;
            _enemyDetailEventsBound = true;
        }

        private void UnbindEnemyDetailPageEvents()
        {
            if (!_enemyDetailEventsBound || enemyDetailPageView == null)
            {
                return;
            }

            enemyDetailPageView.CloseRequested -= HandleEnemyDetailCloseRequested;
            _enemyDetailEventsBound = false;
        }

        private string BuildEnemyDetailStageTitle()
        {
            if ((_isNodeMapMode || _isStepChoiceMode) && _activeMapNode != null)
            {
                string nodeLabel = IndependentPageUiHelper.FormatNodeDisplayName(_activeMapNode.NodeType);
                return $"第 {_activeMapNode.LayerIndex + 1} 层 · {nodeLabel} · 敌方详情";
            }

            int stageIndex = _stageManager != null && _stageManager.CurrentStageIndex > 0
                ? _stageManager.CurrentStageIndex
                : 1;
            return $"第 {stageIndex} 关 · 敌方星阵详情";
        }

        private CharacterProfile ResolveEnemyProfileForDetail(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
            {
                return null;
            }

            for (int i = 0; i < _enemyUnits.Count; i++)
            {
                ICharacterBase unit = _enemyUnits[i];
                if (unit != null && StringComparer.Ordinal.Equals(unit.InstanceId, unitId))
                {
                    return CharacterProfileCatalog.ResolveForUnit(unit);
                }
            }

            return CharacterProfileCatalog.Default.Resolve(unitId, RoleType.Balanced, TeamSide.Enemy);
        }

        private void HandleStartGameRequested()
        {
            settingsPanelView?.Close();
            startPageView?.HideGameRulesModal();
            startPageView?.SetVisible(false);

            if (useLargeNodeMapByDefault && nodeMapPageView != null)
            {
                StartNodeMapRunWithOpeningDraft();
                return;
            }

            StartStepChoiceRunWithOpeningDraft();
        }

        private void HandleGameRulesRequested()
        {
            startPageView?.ShowGameRulesModal(GameRulesModalTitle, BuildGameRulesDescription());
        }

        private void HandleReturnToStartRequested()
        {
            if (startPageView != null)
            {
                EnterStartPage();
                return;
            }

            StartNewRun();
        }

        private void HandleSettingsRequested()
        {
            OpenSettings();
        }

        private void HandleSettingsSaveRequested(GameSettings newSettings)
        {
            bool saved = ApplyAndSaveSettings(newSettings);
            settingsPanelView?.ShowStatusMessage(saved ? "已保存并应用" : "已应用（本地保存失败）");
        }

        private void HandleSettingsCloseRequested()
        {
            CloseSettings();
        }

        private void HandleSettingsDraftChanged(GameSettings draftSettings)
        {
            GameSettingsStorage.ApplyAudioToControllers(draftSettings, bgmController, sfxController);
        }

        private void HandleQuitGameRequested()
        {
            StartPageView.QuitApplication();
        }

        private void HandleSlotHovered(UnitSlotView slotView, Vector2 screenPosition)
        {
            if (slotView == null || slotView.BoundUnit == null || mainBattleView == null)
            {
                return;
            }

            ICharacterBase unit = slotView.BoundUnit;
            CharacterProfile profile = CharacterProfileCatalog.ResolveForUnit(unit);
            string rowName = FormatColumnName(unit.Col);
            string rarityTag = RarityTierUtility.FormatBracketTag(profile.Rarity);
            string title = $"{profile.DisplayName} {rarityTag} · {profile.Title} ({rowName} #{unit.SlotIndex})";
            string statsLine = UnitHoverTooltipView.BuildUnitStatsLine(
                unit,
                slotView.DisplayHp,
                slotView.DisplayMaxHp,
                slotView.DisplayShield);

            var buffLines = new List<string>();
            if (unit.TeamSide == TeamSide.Player && _buffSystem != null)
            {
                IReadOnlyDictionary<int, string> snapshot = _playerFormation != null
                    ? _playerFormation.GetDeployedSnapshot()
                    : null;
                IReadOnlyList<BuffStackSummary> summaries = _buffSystem.GetApplicableBuffSummariesForUnit(unit, snapshot, _config.Rows);
                for (int i = 0; i < summaries.Count; i++)
                {
                    BuffStackSummary s = summaries[i];
                    string stackTag = s.Definition.MaxStacks > 0
                        ? $"({s.Stacks}/{s.Definition.MaxStacks})"
                        : $"(x{s.Stacks})";
                    buffLines.Add($"{s.Definition.DisplayName} {stackTag}：{s.Definition.Description}");
                }

                if (_battleBuffRuntime != null)
                {
                    int fervorStacks = _battleBuffRuntime.GetUnitFervorStacks(unit.InstanceId);
                    if (fervorStacks > 0)
                    {
                        buffLines.Add($"本场战意叠层：x{fervorStacks}");
                    }
                }

                if (_displayedOverloadStacks > 0)
                {
                    buffLines.Add($"[Debuff] Boss 过载 x{_displayedOverloadStacks}：每回合承受 {5 * _displayedOverloadStacks}% 最大生命跳伤");
                }
            }
            else if (unit.TeamSide == TeamSide.Enemy && _currentBoss != null && ReferenceEquals(unit, _currentBoss))
            {
                int encounterStage = GetCurrentEncounterStageIndex();
                IReadOnlyList<string> bossStatuses = BuildEnemyStatusList(
                    encounterStage,
                    _displayedBossPhase,
                    _displayedBossDeathReviveStacks,
                    _displayedAliveEnemyCount,
                    ResolveEffectiveCombatRoomRules(encounterStage));
                for (int i = 0; i < bossStatuses.Count; i++)
                {
                    buffLines.Add(bossStatuses[i]);
                }
            }

            if (unit.IsAlive && unit.IsBurning)
            {
                buffLines.Add("[Debuff] 【燃烧】：每个完整小回合扣除最大生命值 5%，受到水或冰元素附着或新的完整大回合开始时解除");
            }

            mainBattleView.ShowUnitHoverTooltip(title, statsLine, profile, buffLines, screenPosition);
        }

        private void HandleSlotHoverExited(UnitSlotView slotView)
        {
            mainBattleView?.RequestHideUnitHoverTooltip();
        }

        private void BindNodeMapViewEvents()
        {
            if (nodeMapPageView == null || _nodeMapEventsBound)
            {
                return;
            }

            nodeMapPageView.NodeSelected += HandleMapNodeSelected;
            nodeMapPageView.PlaceholderContinueRequested += HandleMapPlaceholderContinueRequested;
            nodeMapPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            nodeMapPageView.SettingsRequested += HandleSettingsRequested;
            _nodeMapEventsBound = true;
        }

        private void UnbindNodeMapViewEvents()
        {
            if (nodeMapPageView == null || !_nodeMapEventsBound)
            {
                return;
            }

            nodeMapPageView.NodeSelected -= HandleMapNodeSelected;
            nodeMapPageView.PlaceholderContinueRequested -= HandleMapPlaceholderContinueRequested;
            nodeMapPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            nodeMapPageView.SettingsRequested -= HandleSettingsRequested;
            _nodeMapEventsBound = false;
        }

        private void HandleMapNodeSelected(string nodeId)
        {
            TrySelectMapNode(nodeId);
        }

        private void HandleMapPlaceholderContinueRequested()
        {
            CompleteActivePlaceholderNode();
        }

        private void SetMainPageRootVisibleForMap(bool visible)
        {
            if (mainPageRoot == null)
            {
                return;
            }

            if (!visible && nodeMapPageView != null && nodeMapPageView.transform.IsChildOf(mainPageRoot.transform))
            {
                return;
            }

            mainPageRoot.SetActive(visible);
        }

        private void BindIndependentPageEvents()
        {
            BindNextNodeChoiceEvents();
            BindRewardPageEvents();
            BindEventPageEvents();
            BindShopPageEvents();
            BindRestPageEvents();
            BindCharacterDraftEvents();
        }

        private void UnbindIndependentPageEvents()
        {
            UnbindNextNodeChoiceEvents();
            UnbindRewardPageEvents();
            UnbindEventPageEvents();
            UnbindShopPageEvents();
            UnbindRestPageEvents();
            UnbindCharacterDraftEvents();
        }

        private void BindNextNodeChoiceEvents()
        {
            if (nextNodeChoicePageView == null || _nextNodeChoiceEventsBound)
            {
                return;
            }

            nextNodeChoicePageView.ChoiceSelected += HandleNextNodeChoiceSelected;
            nextNodeChoicePageView.SettingsRequested += HandleSettingsRequested;
            nextNodeChoicePageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _nextNodeChoiceEventsBound = true;
        }

        private void UnbindNextNodeChoiceEvents()
        {
            if (nextNodeChoicePageView == null || !_nextNodeChoiceEventsBound)
            {
                return;
            }

            nextNodeChoicePageView.ChoiceSelected -= HandleNextNodeChoiceSelected;
            nextNodeChoicePageView.SettingsRequested -= HandleSettingsRequested;
            nextNodeChoicePageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _nextNodeChoiceEventsBound = false;
        }

        private void BindRewardPageEvents()
        {
            if (rewardPageView == null || _rewardPageEventsBound)
            {
                return;
            }

            rewardPageView.BuffSelected += HandleBuffChoiceSelected;
            rewardPageView.SkipRequested += HandleSkipBuffRequested;
            rewardPageView.SettingsRequested += HandleSettingsRequested;
            rewardPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _rewardPageEventsBound = true;
        }

        private void UnbindRewardPageEvents()
        {
            if (rewardPageView == null || !_rewardPageEventsBound)
            {
                return;
            }

            rewardPageView.BuffSelected -= HandleBuffChoiceSelected;
            rewardPageView.SkipRequested -= HandleSkipBuffRequested;
            rewardPageView.SettingsRequested -= HandleSettingsRequested;
            rewardPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _rewardPageEventsBound = false;
        }

        private void BindEventPageEvents()
        {
            if (eventPageView == null || _eventPageEventsBound)
            {
                return;
            }

            eventPageView.OptionSelected += HandleEventOptionSelected;
            eventPageView.DialogueAdvanceRequested += HandleEventDialogueAdvanceRequested;
            eventPageView.ContinueRequested += HandleIndependentNonCombatContinueRequested;
            eventPageView.SettingsRequested += HandleSettingsRequested;
            eventPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _eventPageEventsBound = true;
        }

        private void UnbindEventPageEvents()
        {
            if (eventPageView == null || !_eventPageEventsBound)
            {
                return;
            }

            eventPageView.OptionSelected -= HandleEventOptionSelected;
            eventPageView.DialogueAdvanceRequested -= HandleEventDialogueAdvanceRequested;
            eventPageView.ContinueRequested -= HandleIndependentNonCombatContinueRequested;
            eventPageView.SettingsRequested -= HandleSettingsRequested;
            eventPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _eventPageEventsBound = false;
        }

        private void BindShopPageEvents()
        {
            if (shopPageView == null || _shopPageEventsBound)
            {
                return;
            }

            shopPageView.ItemPurchaseRequested += HandleShopItemPurchaseRequested;
            shopPageView.FeaturedRelicPurchaseRequested += HandleShopFeaturedRelicPurchaseRequested;
            shopPageView.FusionPanelOpenRequested += HandleShopFusionPanelOpenRequested;
            shopPageView.FusionConfirmed += HandleShopFusionConfirmed;
            shopPageView.RefreshRequested += HandleShopRefreshRequested;
            shopPageView.ContinueRequested += HandleIndependentNonCombatContinueRequested;
            shopPageView.SettingsRequested += HandleSettingsRequested;
            shopPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _shopPageEventsBound = true;
        }

        private void UnbindShopPageEvents()
        {
            if (shopPageView == null || !_shopPageEventsBound)
            {
                return;
            }

            shopPageView.ItemPurchaseRequested -= HandleShopItemPurchaseRequested;
            shopPageView.FeaturedRelicPurchaseRequested -= HandleShopFeaturedRelicPurchaseRequested;
            shopPageView.FusionPanelOpenRequested -= HandleShopFusionPanelOpenRequested;
            shopPageView.FusionConfirmed -= HandleShopFusionConfirmed;
            shopPageView.RefreshRequested -= HandleShopRefreshRequested;
            shopPageView.ContinueRequested -= HandleIndependentNonCombatContinueRequested;
            shopPageView.SettingsRequested -= HandleSettingsRequested;
            shopPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _shopPageEventsBound = false;
        }

        private void BindRestPageEvents()
        {
            if (restPageView == null || _restPageEventsBound)
            {
                return;
            }

            restPageView.OptionSelected += HandleRestOptionSelected;
            restPageView.FusionConfirmed += HandleRestFusionConfirmed;
            restPageView.ContinueRequested += HandleIndependentNonCombatContinueRequested;
            restPageView.SettingsRequested += HandleSettingsRequested;
            restPageView.ReturnToStartRequested += HandleReturnToStartRequested;
            _restPageEventsBound = true;
        }

        private void UnbindRestPageEvents()
        {
            if (restPageView == null || !_restPageEventsBound)
            {
                return;
            }

            restPageView.OptionSelected -= HandleRestOptionSelected;
            restPageView.FusionConfirmed -= HandleRestFusionConfirmed;
            restPageView.ContinueRequested -= HandleIndependentNonCombatContinueRequested;
            restPageView.SettingsRequested -= HandleSettingsRequested;
            restPageView.ReturnToStartRequested -= HandleReturnToStartRequested;
            _restPageEventsBound = false;
        }

        private void BindCharacterDraftEvents()
        {
            if (characterDraftView == null || _characterDraftEventsBound)
            {
                return;
            }

            characterDraftView.CandidateConfirmed += HandleCharacterDraftCandidateConfirmed;
            characterDraftView.SkipRequested += HandleCharacterDraftSkipRequested;
            _characterDraftEventsBound = true;
        }

        private void UnbindCharacterDraftEvents()
        {
            if (characterDraftView == null || !_characterDraftEventsBound)
            {
                return;
            }

            characterDraftView.CandidateConfirmed -= HandleCharacterDraftCandidateConfirmed;
            characterDraftView.SkipRequested -= HandleCharacterDraftSkipRequested;
            _characterDraftEventsBound = false;
        }

        private void SyncAfterFormationEdited()
        {
            RebuildPlayerUnitsFromFormation();
            mainBattleView.RenderBoard(TeamSide.Player, _playerUnits, FormatUnitTitle);
            mainBattleView.UpdateSpeedAndFirstMoverFromUnits(_playerUnits, _enemyUnits);
            if (_playerUnits.Count == 0 && !_isBattlePlaying)
            {
                mainBattleView.SetBattleToast(EmptyFormationPromptText);
            }

            RefreshDeployModalView();
            RefreshPrimaryButtonsState();
        }

        private void RefreshDeployModalView()
        {
            if (mainBattleView == null || _draftService == null || _playerFormation == null)
            {
                return;
            }

            mainBattleView.UpdatePlayerBuffBar(_buffSystem.ActiveBuffs, OwnedRelics);
            mainBattleView.RenderDeployRoster(
                _draftService.Roster,
                _playerFormation.GetDeployedSnapshot(),
                _selectedRosterUnitId,
                _playerFormation.MaxDeployedUnits);
        }

        private void RefreshPrimaryButtonsState()
        {
            bool canDeploy = !_isBattlePlaying && _playerFormationStorage != null && !_playerFormationStorage.IsLocked;
            bool canStart = canDeploy && _playerUnits.Count > 0;
            mainBattleView.SetPrimaryButtonsInteractable(canDeploy, canStart);
        }

        private void CaptureDeployBackupSnapshot()
        {
            _deployBackupSnapshot.Clear();
            IReadOnlyDictionary<int, string> current = _playerFormation.GetDeployedSnapshot();
            foreach (KeyValuePair<int, string> kvp in current)
            {
                _deployBackupSnapshot[kvp.Key] = kvp.Value;
            }
        }

        private void RestoreDeployBackupSnapshot()
        {
            if (_playerFormation == null || _playerFormationStorage.IsLocked)
            {
                return;
            }

            IReadOnlyDictionary<int, string> current = _playerFormation.GetDeployedSnapshot();
            var slotsToClear = new List<int>(current.Keys);
            for (int i = 0; i < slotsToClear.Count; i++)
            {
                _playerFormation.TryRemove(slotsToClear[i]);
            }

            foreach (KeyValuePair<int, string> kvp in _deployBackupSnapshot)
            {
                _playerFormation.TryDeploy(kvp.Value, kvp.Key);
            }

            _deployBackupSnapshot.Clear();
        }
    }
}
