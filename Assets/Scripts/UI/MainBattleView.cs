using System;
using System.Collections.Generic;
using System.Text;
using StarGrid.Core;
using StarGrid.Core.Buff;
using StarGrid.Core.Draft;
using StarGrid.Core.Stage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 主界面与弹窗薄壳视图：
    /// 负责双棋盘 18 格槽位镜像绑定、速度/先手实时展示、双方 Buff/Debuff 竖条渲染以及 4 个弹窗开关。
    /// 不持有任何战斗规则逻辑，仅转发用户交互事件给 GameSessionPresenter。
    /// </summary>
    public sealed class MainBattleView : MonoBehaviour
    {
        [Header("Main Battle Grids (Row-Major 9 Slots Each)")]
        [SerializeField] private Transform playerGridRoot;
        [SerializeField] private UnitSlotView[] playerSlots;
        [SerializeField] private Transform enemyGridRoot;
        [SerializeField] private UnitSlotView[] enemySlots;

        [Header("HUD Badges & Header")]
        [SerializeField] private TMP_Text playerSpeedText;
        [SerializeField] private TMP_Text enemySpeedText;
        [SerializeField] private TMP_Text firstMoverText;
        [SerializeField] private TMP_Text headerStatusText;
        [SerializeField] private TMP_Text battleToastText;

        [Header("Side Buff / Debuff Bars")]
        [SerializeField] private TMP_Text playerBuffListText;
        [SerializeField] private TMP_Text enemyBuffListText;

        [Header("Primary Action Buttons")]
        [SerializeField] private Button deployButton;
        [SerializeField] private Button startBattleButton;
        [SerializeField] private Button stageRulesButton;

        [Header("Modal: Panel_Deploy")]
        [SerializeField] private GameObject panelDeploy;
        [SerializeField] private Transform deployGridRoot;
        [SerializeField] private UnitSlotView[] deploySlots;
        [SerializeField] private Button[] rosterButtons;
        [SerializeField] private TMP_Text[] rosterButtonLabels;
        [SerializeField] private TMP_Text deploySummaryText;
        [SerializeField] private Button deployConfirmButton;

        [Header("Modal: Panel_StageRules")]
        [SerializeField] private GameObject panelStageRules;
        [SerializeField] private TMP_Text stageRulesTitleText;
        [SerializeField] private TMP_Text stageRulesBodyText;
        [SerializeField] private Button stageRulesCloseButton;

        [Header("Modal: Panel_BuffDraft")]
        [SerializeField] private GameObject panelBuffDraft;
        [SerializeField] private TMP_Text buffDraftTitleText;
        [SerializeField] private Button[] buffChoiceButtons;
        [SerializeField] private TMP_Text[] buffChoiceLabels;

        [Header("Modal: Panel_Result")]
        [SerializeField] private GameObject panelResult;
        [SerializeField] private TMP_Text resultTitleText;
        [SerializeField] private TMP_Text resultSummaryText;
        [SerializeField] private Button restartButton;

        private readonly Dictionary<int, UnitSlotView> _playerSlotByIndex = new Dictionary<int, UnitSlotView>(GridSlotMapping.SlotCount);
        private readonly Dictionary<int, UnitSlotView> _enemySlotByIndex = new Dictionary<int, UnitSlotView>(GridSlotMapping.SlotCount);
        private readonly Dictionary<int, UnitSlotView> _deploySlotByIndex = new Dictionary<int, UnitSlotView>(GridSlotMapping.SlotCount);
        private readonly List<string> _rosterUnitIds = new List<string>();
        private readonly List<string> _buffChoiceIds = new List<string>();

        private bool _initialized;

        public event Action DeployRequested;
        public event Action StartBattleRequested;
        public event Action StageRulesRequested;
        public event Action StageRulesCloseRequested;
        public event Action DeployConfirmRequested;
        public event Action<int> DeploySlotClicked;
        public event Action<string> RosterUnitClicked;
        public event Action<string> BuffChoiceSelected;
        public event Action RestartRequested;

        private void Awake()
        {
            InitializeIfNeeded();
        }

        private void OnDestroy()
        {
            UnbindButtonListeners();
            UnbindSlotListeners(_playerSlotByIndex.Values);
            UnbindSlotListeners(_enemySlotByIndex.Values);
            UnbindSlotListeners(_deploySlotByIndex.Values);
        }

        /// <summary>
        /// 初始化所有槽位镜像映射与按钮监听（幂等）。
        /// </summary>
        public void InitializeIfNeeded()
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;

            ResolveAndConfigureGridSlots(TeamSide.Player, playerGridRoot, ref playerSlots, _playerSlotByIndex, false);
            ResolveAndConfigureGridSlots(TeamSide.Enemy, enemyGridRoot, ref enemySlots, _enemySlotByIndex, false);
            ResolveAndConfigureGridSlots(TeamSide.Player, deployGridRoot, ref deploySlots, _deploySlotByIndex, true);

            BindButtonListeners();
            HideAllModals();
            SetBattleToast(string.Empty);
        }

        /// <summary>
        /// 按阵营渲染当前棋盘上的全部单位（同时同步布阵弹窗中的我方 3×3 视图）。
        /// </summary>
        public void RenderBoard(
            TeamSide teamSide,
            IReadOnlyList<ICharacterBase> units,
            Func<ICharacterBase, string> titleSelector = null)
        {
            InitializeIfNeeded();

            Dictionary<int, UnitSlotView> targetLookup = teamSide == TeamSide.Player
                ? _playerSlotByIndex
                : _enemySlotByIndex;

            BindLookupToUnits(targetLookup, units, titleSelector);

            if (teamSide == TeamSide.Player && _deploySlotByIndex.Count > 0)
            {
                BindLookupToUnits(_deploySlotByIndex, units, titleSelector);
            }
        }

        /// <summary>
        /// 统一切换主棋盘全部 18 个槽位的回放模式。
        /// </summary>
        public void SetBattleReplayMode(bool isReplayMode)
        {
            foreach (UnitSlotView slot in _playerSlotByIndex.Values)
            {
                slot.SetReplayMode(isReplayMode);
            }

            foreach (UnitSlotView slot in _enemySlotByIndex.Values)
            {
                slot.SetReplayMode(isReplayMode);
            }
        }

        /// <summary>
        /// 获取主界面指定阵营与逻辑槽位（1..9）对应的槽位视图。
        /// </summary>
        public UnitSlotView GetMainSlotView(TeamSide teamSide, int slotIndex)
        {
            Dictionary<int, UnitSlotView> lookup = teamSide == TeamSide.Player
                ? _playerSlotByIndex
                : _enemySlotByIndex;

            lookup.TryGetValue(slotIndex, out UnitSlotView view);
            return view;
        }

        /// <summary>
        /// 清除主界面全部 18 格的出手高亮态。
        /// </summary>
        public void ClearAllActingHighlights()
        {
            foreach (UnitSlotView slot in _playerSlotByIndex.Values)
            {
                slot.SetActingHighlight(false);
            }

            foreach (UnitSlotView slot in _enemySlotByIndex.Values)
            {
                slot.SetActingHighlight(false);
            }
        }

        /// <summary>
        /// 更新双方存活速度总和与先手方标签（速度相同时显示我方先手）。
        /// </summary>
        public void UpdateSpeedAndFirstMover(int playerSpeedSum, int enemySpeedSum)
        {
            if (playerSpeedText != null)
            {
                playerSpeedText.text = $"我方速度：{playerSpeedSum}";
            }

            if (enemySpeedText != null)
            {
                enemySpeedText.text = $"敌方速度：{enemySpeedSum}";
            }

            TeamSide firstMover = playerSpeedSum >= enemySpeedSum ? TeamSide.Player : TeamSide.Enemy;
            if (firstMoverText != null)
            {
                firstMoverText.text = firstMover == TeamSide.Player ? "先手方：我方" : "先手方：敌方";
            }
        }

        /// <summary>
        /// 根据存活单位列表重算并刷新速度与先手显示。
        /// </summary>
        public void UpdateSpeedAndFirstMoverFromUnits(
            IReadOnlyList<ICharacterBase> playerUnits,
            IReadOnlyList<ICharacterBase> enemyUnits)
        {
            UpdateSpeedAndFirstMover(SumAliveSpeed(playerUnits), SumAliveSpeed(enemyUnits));
        }

        /// <summary>
        /// 更新顶部状态条（关号、回合数、Boss 阶段）。
        /// </summary>
        public void UpdateHeaderStatus(int stageIndex, int roundIndex, BossPhase? bossPhase = null)
        {
            if (headerStatusText == null)
            {
                return;
            }

            string stageText = stageIndex > 0 ? $"第 {stageIndex} 关" : "备战中";
            string roundText = $"回合 {Mathf.Max(0, roundIndex)}";

            if (bossPhase.HasValue)
            {
                string phaseLabel = FormatBossPhase(bossPhase.Value);
                headerStatusText.text = $"{stageText} | {roundText} | Boss 阶段 {phaseLabel}";
            }
            else
            {
                headerStatusText.text = $"{stageText} | {roundText}";
            }
        }

        /// <summary>
        /// 显示简短战况提示（如 Boss 阶段切换或过载伤害提示）。
        /// </summary>
        public void SetBattleToast(string message)
        {
            if (battleToastText == null)
            {
                return;
            }

            bool hasMessage = !string.IsNullOrEmpty(message);
            battleToastText.text = hasMessage ? message : string.Empty;
            battleToastText.gameObject.SetActive(hasMessage);
        }

        /// <summary>
        /// 渲染左侧我方永久 Buff 竖条。
        /// </summary>
        public void UpdatePlayerBuffBar(IReadOnlyList<BuffDefinition> activeBuffs)
        {
            if (playerBuffListText == null)
            {
                return;
            }

            if (activeBuffs == null || activeBuffs.Count == 0)
            {
                playerBuffListText.text = "暂无生效 Buff";
                return;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < activeBuffs.Count; i++)
            {
                BuffDefinition buff = activeBuffs[i];
                if (buff == null)
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.Append("• ").Append(buff.DisplayName);
                if (!string.IsNullOrWhiteSpace(buff.Description))
                {
                    sb.Append("\n  ").Append(buff.Description);
                }
            }

            playerBuffListText.text = sb.Length > 0 ? sb.ToString() : "暂无生效 Buff";
        }

        /// <summary>
        /// 渲染右侧敌方状态/Boss 机制竖条。
        /// </summary>
        public void UpdateEnemyBuffBar(IReadOnlyList<string> enemyStatuses)
        {
            if (enemyBuffListText == null)
            {
                return;
            }

            if (enemyStatuses == null || enemyStatuses.Count == 0)
            {
                enemyBuffListText.text = "暂无敌方增益";
                return;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < enemyStatuses.Count; i++)
            {
                string status = enemyStatuses[i];
                if (string.IsNullOrWhiteSpace(status))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.Append("• ").Append(status);
            }

            enemyBuffListText.text = sb.Length > 0 ? sb.ToString() : "暂无敌方增益";
        }

        /// <summary>
        /// 控制主按钮可交互状态（战斗中禁用布阵与开始战斗）。
        /// </summary>
        public void SetPrimaryButtonsInteractable(bool canDeploy, bool canStartBattle)
        {
            if (deployButton != null)
            {
                deployButton.interactable = canDeploy;
            }

            if (startBattleButton != null)
            {
                startBattleButton.interactable = canStartBattle;
            }
        }

        /// <summary>
        /// 打开或关闭布阵弹窗，并刷新右侧 Roster 列表与当前选中高亮。
        /// </summary>
        public void SetDeployModalVisible(bool visible)
        {
            if (panelDeploy != null)
            {
                panelDeploy.SetActive(visible);
            }
        }

        /// <summary>
        /// 刷新布阵弹窗中的可上阵角色列表与提示信息。
        /// </summary>
        public void RenderDeployRoster(
            IReadOnlyList<UnitTemplate> roster,
            IReadOnlyDictionary<int, string> deployedSnapshot,
            string selectedUnitId,
            int maxDeployedUnits)
        {
            _rosterUnitIds.Clear();

            var deployedUnitToSlot = new Dictionary<string, int>(StringComparer.Ordinal);
            if (deployedSnapshot != null)
            {
                foreach (KeyValuePair<int, string> entry in deployedSnapshot)
                {
                    if (!string.IsNullOrWhiteSpace(entry.Value))
                    {
                        deployedUnitToSlot[entry.Value] = entry.Key;
                    }
                }
            }

            int deployedCount = deployedUnitToSlot.Count;
            if (deploySummaryText != null)
            {
                string selectedHint = string.IsNullOrEmpty(selectedUnitId)
                    ? "点击右侧角色选中，再点击左侧格子放置/换位；未选中时点击已占格可移除。"
                    : $"当前选中：{selectedUnitId}（点击目标格放置或换位）";
                deploySummaryText.text = $"已上阵：{deployedCount} / {maxDeployedUnits}  |  {selectedHint}";
            }

            foreach (KeyValuePair<int, UnitSlotView> kvp in _deploySlotByIndex)
            {
                bool isSelectedSlot = !string.IsNullOrEmpty(selectedUnitId)
                    && kvp.Value.BoundUnit != null
                    && StringComparer.Ordinal.Equals(kvp.Value.BoundUnit.InstanceId, selectedUnitId);
                kvp.Value.SetSelectedHighlight(isSelectedSlot);
            }

            if (rosterButtons == null)
            {
                return;
            }

            int rosterCount = roster != null ? roster.Count : 0;
            for (int i = 0; i < rosterButtons.Length; i++)
            {
                Button btn = rosterButtons[i];
                if (btn == null)
                {
                    continue;
                }

                if (i < rosterCount && roster[i] != null)
                {
                    UnitTemplate unit = roster[i];
                    _rosterUnitIds.Add(unit.UnitId);
                    btn.gameObject.SetActive(true);

                    bool isDeployed = deployedUnitToSlot.TryGetValue(unit.UnitId, out int slotIdx);
                    bool isSelected = StringComparer.Ordinal.Equals(unit.UnitId, selectedUnitId);

                    if (rosterButtonLabels != null && i < rosterButtonLabels.Length && rosterButtonLabels[i] != null)
                    {
                        string roleName = UnitSlotView.FormatRoleShortName(unit.RoleType);
                        string stateTag = isDeployed ? $"[#{slotIdx}格]" : "[备战]";
                        string prefix = isSelected ? "▶ " : string.Empty;
                        rosterButtonLabels[i].text =
                            $"{prefix}{unit.UnitId} ({roleName}) {stateTag}\nHP {unit.MaxHp}  ATK {unit.Attack}  DEF {unit.Defense}  SPD {unit.Speed}";
                    }
                }
                else
                {
                    _rosterUnitIds.Add(string.Empty);
                    btn.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>
        /// 打开关卡规则说明弹窗。
        /// </summary>
        public void ShowStageRulesModal(string title, string body)
        {
            if (stageRulesTitleText != null)
            {
                stageRulesTitleText.text = title ?? string.Empty;
            }

            if (stageRulesBodyText != null)
            {
                stageRulesBodyText.text = body ?? string.Empty;
            }

            if (panelStageRules != null)
            {
                panelStageRules.SetActive(true);
            }
        }

        /// <summary>
        /// 关闭关卡规则说明弹窗。
        /// </summary>
        public void HideStageRulesModal()
        {
            if (panelStageRules != null)
            {
                panelStageRules.SetActive(false);
            }
        }

        /// <summary>
        /// 显示战后 3 选 1 永久 Buff 弹窗。
        /// </summary>
        public void ShowBuffDraftModal(int clearedStageIndex, IReadOnlyList<BuffDefinition> choices)
        {
            _buffChoiceIds.Clear();

            if (buffDraftTitleText != null)
            {
                buffDraftTitleText.text = $"第 {clearedStageIndex} 关胜利 — 选择 1 项永久强化 Buff";
            }

            if (buffChoiceButtons != null)
            {
                int choiceCount = choices != null ? choices.Count : 0;
                for (int i = 0; i < buffChoiceButtons.Length; i++)
                {
                    Button btn = buffChoiceButtons[i];
                    if (btn == null)
                    {
                        continue;
                    }

                    if (i < choiceCount && choices[i] != null)
                    {
                        BuffDefinition buff = choices[i];
                        _buffChoiceIds.Add(buff.BuffId);
                        btn.gameObject.SetActive(true);

                        if (buffChoiceLabels != null && i < buffChoiceLabels.Length && buffChoiceLabels[i] != null)
                        {
                            buffChoiceLabels[i].text = $"{buff.DisplayName}\n{buff.Description}";
                        }
                    }
                    else
                    {
                        _buffChoiceIds.Add(string.Empty);
                        btn.gameObject.SetActive(false);
                    }
                }
            }

            if (panelBuffDraft != null)
            {
                panelBuffDraft.SetActive(true);
            }
        }

        /// <summary>
        /// 隐藏战后 3 选 1 永久 Buff 弹窗。
        /// </summary>
        public void HideBuffDraftModal()
        {
            if (panelBuffDraft != null)
            {
                panelBuffDraft.SetActive(false);
            }
        }

        /// <summary>
        /// 显示通关胜利或挑战失败结算弹窗。
        /// </summary>
        public void ShowResultModal(bool isWin, string summary)
        {
            if (resultTitleText != null)
            {
                resultTitleText.text = isWin ? "通关胜利！" : "挑战失败";
            }

            if (resultSummaryText != null)
            {
                resultSummaryText.text = summary ?? string.Empty;
            }

            if (panelResult != null)
            {
                panelResult.SetActive(true);
            }
        }

        /// <summary>
        /// 隐藏全部弹窗。
        /// </summary>
        public void HideAllModals()
        {
            if (panelDeploy != null)
            {
                panelDeploy.SetActive(false);
            }

            if (panelStageRules != null)
            {
                panelStageRules.SetActive(false);
            }

            if (panelBuffDraft != null)
            {
                panelBuffDraft.SetActive(false);
            }

            if (panelResult != null)
            {
                panelResult.SetActive(false);
            }
        }

        public static int SumAliveSpeed(IReadOnlyList<ICharacterBase> units)
        {
            if (units == null)
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < units.Count; i++)
            {
                ICharacterBase unit = units[i];
                if (unit != null && unit.IsAlive && unit.CurrentHp > 0)
                {
                    total += unit.Speed;
                }
            }

            return total;
        }

        private void ResolveAndConfigureGridSlots(
            TeamSide side,
            Transform gridRoot,
            ref UnitSlotView[] slotArray,
            Dictionary<int, UnitSlotView> lookup,
            bool bindClickForDeploy)
        {
            lookup.Clear();

            if ((slotArray == null || slotArray.Length == 0) && gridRoot != null)
            {
                slotArray = gridRoot.GetComponentsInChildren<UnitSlotView>(true);
            }

            if (slotArray == null)
            {
                return;
            }

            int count = Mathf.Min(slotArray.Length, GridSlotMapping.SlotCount);
            for (int linearIndex = 0; linearIndex < count; linearIndex++)
            {
                UnitSlotView slotView = slotArray[linearIndex];
                if (slotView == null)
                {
                    continue;
                }

                int mappedSlotIndex = GridSlotMapping.ToSlotIndexFromLinearIndex(side, linearIndex);
                slotView.ConfigureSlot(side, mappedSlotIndex);
                lookup[mappedSlotIndex] = slotView;

                if (bindClickForDeploy)
                {
                    slotView.Clicked += HandleDeploySlotClicked;
                }
            }
        }

        private static void BindLookupToUnits(
            Dictionary<int, UnitSlotView> lookup,
            IReadOnlyList<ICharacterBase> units,
            Func<ICharacterBase, string> titleSelector)
        {
            var unitBySlot = new Dictionary<int, ICharacterBase>(GridSlotMapping.SlotCount);
            if (units != null)
            {
                for (int i = 0; i < units.Count; i++)
                {
                    ICharacterBase unit = units[i];
                    if (unit != null)
                    {
                        unitBySlot[unit.SlotIndex] = unit;
                    }
                }
            }

            foreach (KeyValuePair<int, UnitSlotView> kvp in lookup)
            {
                if (unitBySlot.TryGetValue(kvp.Key, out ICharacterBase unit))
                {
                    string title = titleSelector != null ? titleSelector(unit) : null;
                    kvp.Value.BindUnit(unit, title);
                }
                else
                {
                    kvp.Value.UnbindUnit();
                }
            }
        }

        private void BindButtonListeners()
        {
            if (deployButton != null)
            {
                deployButton.onClick.AddListener(HandleDeployButtonClicked);
            }

            if (startBattleButton != null)
            {
                startBattleButton.onClick.AddListener(HandleStartBattleClicked);
            }

            if (stageRulesButton != null)
            {
                stageRulesButton.onClick.AddListener(HandleStageRulesClicked);
            }

            if (stageRulesCloseButton != null)
            {
                stageRulesCloseButton.onClick.AddListener(HandleStageRulesCloseClicked);
            }

            if (deployConfirmButton != null)
            {
                deployConfirmButton.onClick.AddListener(HandleDeployConfirmClicked);
            }

            if (restartButton != null)
            {
                restartButton.onClick.AddListener(HandleRestartClicked);
            }

            if (rosterButtons != null)
            {
                for (int i = 0; i < rosterButtons.Length; i++)
                {
                    int capturedIndex = i;
                    if (rosterButtons[i] != null)
                    {
                        rosterButtons[i].onClick.AddListener(() => HandleRosterButtonClicked(capturedIndex));
                    }
                }
            }

            if (buffChoiceButtons != null)
            {
                for (int i = 0; i < buffChoiceButtons.Length; i++)
                {
                    int capturedIndex = i;
                    if (buffChoiceButtons[i] != null)
                    {
                        buffChoiceButtons[i].onClick.AddListener(() => HandleBuffChoiceClicked(capturedIndex));
                    }
                }
            }
        }

        private void UnbindButtonListeners()
        {
            if (deployButton != null)
            {
                deployButton.onClick.RemoveListener(HandleDeployButtonClicked);
            }

            if (startBattleButton != null)
            {
                startBattleButton.onClick.RemoveListener(HandleStartBattleClicked);
            }

            if (stageRulesButton != null)
            {
                stageRulesButton.onClick.RemoveListener(HandleStageRulesClicked);
            }

            if (stageRulesCloseButton != null)
            {
                stageRulesCloseButton.onClick.RemoveListener(HandleStageRulesCloseClicked);
            }

            if (deployConfirmButton != null)
            {
                deployConfirmButton.onClick.RemoveListener(HandleDeployConfirmClicked);
            }

            if (restartButton != null)
            {
                restartButton.onClick.RemoveListener(HandleRestartClicked);
            }

            if (rosterButtons != null)
            {
                for (int i = 0; i < rosterButtons.Length; i++)
                {
                    if (rosterButtons[i] != null)
                    {
                        rosterButtons[i].onClick.RemoveAllListeners();
                    }
                }
            }

            if (buffChoiceButtons != null)
            {
                for (int i = 0; i < buffChoiceButtons.Length; i++)
                {
                    if (buffChoiceButtons[i] != null)
                    {
                        buffChoiceButtons[i].onClick.RemoveAllListeners();
                    }
                }
            }
        }

        private void UnbindSlotListeners(IEnumerable<UnitSlotView> slots)
        {
            if (slots == null)
            {
                return;
            }

            foreach (UnitSlotView slot in slots)
            {
                if (slot != null)
                {
                    slot.Clicked -= HandleDeploySlotClicked;
                    slot.UnbindUnit();
                }
            }
        }

        private void HandleDeployButtonClicked() => DeployRequested?.Invoke();
        private void HandleStartBattleClicked() => StartBattleRequested?.Invoke();
        private void HandleStageRulesClicked() => StageRulesRequested?.Invoke();
        private void HandleStageRulesCloseClicked() => StageRulesCloseRequested?.Invoke();
        private void HandleDeployConfirmClicked() => DeployConfirmRequested?.Invoke();
        private void HandleRestartClicked() => RestartRequested?.Invoke();

        private void HandleDeploySlotClicked(UnitSlotView slotView)
        {
            if (slotView != null)
            {
                DeploySlotClicked?.Invoke(slotView.SlotIndex);
            }
        }

        private void HandleRosterButtonClicked(int index)
        {
            if (index >= 0 && index < _rosterUnitIds.Count && !string.IsNullOrEmpty(_rosterUnitIds[index]))
            {
                RosterUnitClicked?.Invoke(_rosterUnitIds[index]);
            }
        }

        private void HandleBuffChoiceClicked(int index)
        {
            if (index >= 0 && index < _buffChoiceIds.Count && !string.IsNullOrEmpty(_buffChoiceIds[index]))
            {
                BuffChoiceSelected?.Invoke(_buffChoiceIds[index]);
            }
        }

        private static string FormatBossPhase(BossPhase phase)
        {
            switch (phase)
            {
                case BossPhase.Phase1:
                    return "P1";
                case BossPhase.Phase2:
                    return "P2";
                case BossPhase.Phase3:
                    return "P3";
                default:
                    return phase.ToString();
            }
        }
    }
}
