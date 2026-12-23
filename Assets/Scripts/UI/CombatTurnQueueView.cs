using System.Collections.Generic;
using System.Text;
using StarGrid.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 战斗界面顶部三段式行动队列视图（combatpage）：
    /// 左：我方存活角色攻击队列 | 中：完整大回合数 R{n} 与先手方标识 | 右：敌方存活角色攻击队列。
    /// 自动剔除阵亡单位并高亮当前正在出手的单位。
    /// </summary>
    public sealed class CombatTurnQueueView : MonoBehaviour
    {
        [Header("Center Round & FirstMover")]
        [SerializeField] private TMP_Text roundCounterText;
        [SerializeField] private TMP_Text firstMoverBadgeText;

        [Header("Player Attack Queue (Left)")]
        [SerializeField] private TMP_Text playerQueueText;
        [SerializeField] private TMP_Text[] playerQueueItemTexts;
        [SerializeField] private Image[] playerQueueItemBackgrounds;

        [Header("Enemy Attack Queue (Right)")]
        [SerializeField] private TMP_Text enemyQueueText;
        [SerializeField] private TMP_Text[] enemyQueueItemTexts;
        [SerializeField] private Image[] enemyQueueItemBackgrounds;

        [Header("Palette")]
        [SerializeField] private Color normalItemColor = new Color(0.118f, 0.161f, 0.231f, 0.85f);
        [SerializeField] private Color activeItemColor = new Color(0.992f, 0.878f, 0.278f, 0.95f);

        /// <summary>
        /// 刷新顶部大回合数与先手方。
        /// </summary>
        public void UpdateRoundAndFirstMover(int roundIndex, TeamSide firstMover)
        {
            if (roundCounterText != null)
            {
                roundCounterText.text = $"R{Mathf.Max(0, roundIndex)}";
            }

            if (firstMoverBadgeText != null)
            {
                firstMoverBadgeText.text = firstMover == TeamSide.Player ? "先手：我方" : "先手：敌方";
            }
        }

        /// <summary>
        /// 按槽位升序刷新左右双侧存活攻击队列，并高亮当前行动槽位。
        /// </summary>
        public void UpdateQueues(
            IReadOnlyList<QueueUnitEntry> alivePlayerEntries,
            IReadOnlyList<QueueUnitEntry> aliveEnemyEntries,
            TeamSide? activeTeam = null,
            int activeSlot = 0)
        {
            RenderSideQueue(
                alivePlayerEntries,
                activeTeam.HasValue && activeTeam.Value == TeamSide.Player ? activeSlot : 0,
                playerQueueText,
                playerQueueItemTexts,
                playerQueueItemBackgrounds,
                "我方队列");

            RenderSideQueue(
                aliveEnemyEntries,
                activeTeam.HasValue && activeTeam.Value == TeamSide.Enemy ? activeSlot : 0,
                enemyQueueText,
                enemyQueueItemTexts,
                enemyQueueItemBackgrounds,
                "敌方队列");
        }

        private void RenderSideQueue(
            IReadOnlyList<QueueUnitEntry> entries,
            int activeSlot,
            TMP_Text fallbackText,
            TMP_Text[] itemTexts,
            Image[] itemBgs,
            string emptyPrefix)
        {
            int count = entries != null ? entries.Count : 0;

            if (itemTexts != null && itemTexts.Length > 0)
            {
                for (int i = 0; i < itemTexts.Length; i++)
                {
                    TMP_Text txt = itemTexts[i];
                    if (txt == null)
                    {
                        continue;
                    }

                    bool hasEntry = i < count;
                    GameObject itemRoot = (itemBgs != null && i < itemBgs.Length && itemBgs[i] != null)
                        ? itemBgs[i].gameObject
                        : txt.gameObject;
                    itemRoot.SetActive(hasEntry);

                    if (!hasEntry)
                    {
                        continue;
                    }

                    QueueUnitEntry entry = entries[i];
                    bool isActive = activeSlot > 0 && entry.SlotIndex == activeSlot;
                    txt.text = isActive ? $"> #{entry.SlotIndex} {entry.ShortLabel}" : $"#{entry.SlotIndex} {entry.ShortLabel}";

                    if (itemBgs != null && i < itemBgs.Length && itemBgs[i] != null)
                    {
                        itemBgs[i].color = isActive ? activeItemColor : normalItemColor;
                    }
                }
            }

            if (fallbackText != null)
            {
                if (count == 0)
                {
                    fallbackText.text = $"{emptyPrefix}：无存活";
                    return;
                }

                var sb = new StringBuilder();
                for (int i = 0; i < count; i++)
                {
                    QueueUnitEntry entry = entries[i];
                    if (i > 0)
                    {
                        sb.Append(" → ");
                    }

                    bool isActive = activeSlot > 0 && entry.SlotIndex == activeSlot;
                    if (isActive)
                    {
                        sb.Append("<color=#FDE047>[#").Append(entry.SlotIndex).Append(' ').Append(entry.ShortLabel).Append("]</color>");
                    }
                    else
                    {
                        sb.Append('#').Append(entry.SlotIndex).Append(' ').Append(entry.ShortLabel);
                    }
                }

                fallbackText.text = sb.ToString();
            }
        }

        public readonly struct QueueUnitEntry
        {
            public int SlotIndex { get; }
            public string ShortLabel { get; }

            public QueueUnitEntry(int slotIndex, string shortLabel)
            {
                SlotIndex = slotIndex;
                ShortLabel = shortLabel ?? string.Empty;
            }
        }
    }
}
