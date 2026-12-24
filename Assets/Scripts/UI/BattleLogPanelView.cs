using System.Collections.Generic;
using System.Text;
using StarGrid.Core;
using StarGrid.Core.Combat;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 可折叠战斗日志面板（纯表现层，订阅 BattleCombatEvent 渲染可读战报）。
    /// </summary>
    public sealed class BattleLogPanelView : MonoBehaviour
    {
        [Header("UI References")]
        [SerializeField] private GameObject logBodyRoot;
        [SerializeField] private Button toggleButton;
        [SerializeField] private TMP_Text toggleButtonLabel;
        [SerializeField] private TMP_Text logContentText;
        [SerializeField] private ScrollRect logScrollRect;

        [Header("Settings")]
        [SerializeField] private bool startCollapsed = true;
        [SerializeField, Min(10)] private int maxLines = 120;

        private readonly List<string> _lines = new List<string>();
        private bool _isCollapsed;

        private void Awake()
        {
            _isCollapsed = startCollapsed;
            if (toggleButton != null)
            {
                toggleButton.onClick.AddListener(ToggleCollapsed);
            }

            ApplyCollapseState();
        }

        private void OnDestroy()
        {
            if (toggleButton != null)
            {
                toggleButton.onClick.RemoveListener(ToggleCollapsed);
            }
        }

        public void ClearLog()
        {
            _lines.Clear();
            RefreshText();
        }

        public void AppendEvent(BattleCombatEvent combatEvent)
        {
            if (combatEvent == null)
            {
                return;
            }

            string formatted = FormatEventLine(combatEvent);
            if (string.IsNullOrEmpty(formatted))
            {
                return;
            }

            _lines.Add(formatted);
            while (_lines.Count > maxLines)
            {
                _lines.RemoveAt(0);
            }

            RefreshText();
        }

        public void ToggleCollapsed()
        {
            _isCollapsed = !_isCollapsed;
            ApplyCollapseState();
        }

        private void ApplyCollapseState()
        {
            if (logBodyRoot != null)
            {
                logBodyRoot.SetActive(!_isCollapsed);
            }

            if (toggleButtonLabel != null)
            {
                toggleButtonLabel.text = _isCollapsed ? "展开战报" : "收起战报";
            }
        }

        private void RefreshText()
        {
            if (logContentText == null)
            {
                return;
            }

            if (_lines.Count == 0)
            {
                logContentText.text = "暂无战斗记录";
                return;
            }

            var sb = new StringBuilder();
            for (int i = 0; i < _lines.Count; i++)
            {
                if (i > 0)
                {
                    sb.AppendLine();
                }

                sb.Append(_lines[i]);
            }

            logContentText.text = sb.ToString();

            if (logScrollRect != null)
            {
                Canvas.ForceUpdateCanvases();
                logScrollRect.verticalNormalizedPosition = 0f;
            }
        }

        public static string FormatEventLine(BattleCombatEvent e)
        {
            string tags = FormatTags(e.TriggerTags);
            string reactionBadge = FormatReactionBadge(e);
            string actorTeam = e.AttackerSide == TeamSide.Player ? "我方" : "敌方";
            string targetTeam = e.TargetSide == TeamSide.Player ? "我方" : "敌方";

            switch (e.EventKind)
            {
                case CombatEventKind.Attack:
                    string attackDetail = e.IsReactionSecondary && !string.IsNullOrWhiteSpace(e.DetailText)
                        ? $" ({e.DetailText})"
                        : string.Empty;
                    return $"[R{e.RoundIndex}#{e.TurnIndex}] {actorTeam}#{e.AttackerSlot} → {targetTeam}#{e.TargetSlot} 伤害 <color=#F87171>-{e.FinalAmount}</color>{attackDetail} (HP {e.RemainingHp}/{e.MaxHp}){reactionBadge}{tags}";

                case CombatEventKind.ZeroDamage:
                    string zeroNote = string.IsNullOrEmpty(e.DetailText) ? "0 伤格挡" : e.DetailText;
                    return $"[R{e.RoundIndex}#{e.TurnIndex}] {actorTeam}#{e.AttackerSlot} → {targetTeam}#{e.TargetSlot} <color=#CBD5E1>{zeroNote}</color>{reactionBadge}{tags}";

                case CombatEventKind.Heal:
                    return $"[R{e.RoundIndex}] {targetTeam}#{e.TargetSlot} 回复 <color=#34D399>+{e.FinalAmount}</color> (HP {e.RemainingHp}/{e.MaxHp}){reactionBadge}{tags}";

                case CombatEventKind.BuffTriggered:
                    return $"[R{e.RoundIndex}#{e.TurnIndex}] {targetTeam}#{e.TargetSlot} <color=#FBBF24>{e.DetailText}</color>{reactionBadge}{tags}";

                case CombatEventKind.BossPhaseChanged:
                    return $"[R{e.RoundIndex}] <color=#C084FC>Boss 阶段切换：{e.DetailText}</color>";

                case CombatEventKind.OverloadTick:
                    return $"[R{e.RoundIndex}] <color=#C084FC>过载 x{e.OverloadStacks}</color> → {targetTeam}#{e.TargetSlot} -{e.FinalAmount} (HP {e.RemainingHp}/{e.MaxHp})";

                case CombatEventKind.UnitDefeated:
                    return $"[R{e.RoundIndex}#{e.TurnIndex}] <color=#94A3B8>{targetTeam}#{e.TargetSlot} 阵亡</color>";

                default:
                    return string.Empty;
            }
        }

        private static string FormatReactionBadge(BattleCombatEvent e)
        {
            if (e == null || e.ReactionType == ElementReactionType.None)
            {
                return string.Empty;
            }

            string reactionName = ElementReactionTypeUtility.FormatDisplayName(e.ReactionType);
            if (e.TriggerTags != null)
            {
                for (int i = 0; i < e.TriggerTags.Count; i++)
                {
                    if (string.Equals(e.TriggerTags[i], reactionName, System.StringComparison.Ordinal))
                    {
                        return string.Empty;
                    }
                }
            }

            return $" <color=#38BDF8>[{reactionName}]</color>";
        }

        private static string FormatTags(IReadOnlyList<string> tags)
        {
            if (tags == null || tags.Count == 0)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            sb.Append(" <color=#FBBF24>[");
            for (int i = 0; i < tags.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append('/');
                }

                sb.Append(tags[i]);
            }

            sb.Append("]</color>");
            return sb.ToString();
        }
    }
}
