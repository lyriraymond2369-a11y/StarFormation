using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

namespace StarGrid.UI
{
    /// <summary>
    /// 战斗界面鼠标悬停角色单格浮动窗（Hover Tooltip）：
    /// 展示角色基础属性、站位信息及当前生效的 Buff/Debuff 名称、层数与说明。
    /// </summary>
    public sealed class UnitHoverTooltipView : MonoBehaviour
    {
        [Header("UI References")]
        [SerializeField] private GameObject tooltipRoot;
        [SerializeField] private RectTransform tooltipRect;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text statsText;
        [SerializeField] private TMP_Text buffListText;

        [Header("Positioning")]
        [SerializeField] private Vector2 screenOffset = new Vector2(24f, -24f);
        [SerializeField] private float edgePadding = 16f;

        private Canvas _parentCanvas;

        private void Awake()
        {
            if (tooltipRoot == null)
            {
                tooltipRoot = gameObject;
            }

            if (tooltipRect == null && tooltipRoot != null)
            {
                tooltipRect = tooltipRoot.GetComponent<RectTransform>();
            }

            _parentCanvas = GetComponentInParent<Canvas>();
            Hide();
        }

        /// <summary>
        /// 显示角色属性与生效 Buff/Debuff 浮窗并定位到指针附近。
        /// </summary>
        public void Show(
            string title,
            string statsLine,
            IReadOnlyList<string> buffLines,
            Vector2 screenPosition)
        {
            if (titleText != null)
            {
                titleText.text = title ?? string.Empty;
            }

            if (statsText != null)
            {
                statsText.text = statsLine ?? string.Empty;
            }

            if (buffListText != null)
            {
                if (buffLines == null || buffLines.Count == 0)
                {
                    buffListText.text = "当前无生效 Buff / Debuff";
                }
                else
                {
                    var sb = new StringBuilder();
                    for (int i = 0; i < buffLines.Count; i++)
                    {
                        if (string.IsNullOrWhiteSpace(buffLines[i]))
                        {
                            continue;
                        }

                        if (sb.Length > 0)
                        {
                            sb.AppendLine();
                        }

                        sb.Append("• ").Append(buffLines[i]);
                    }

                    buffListText.text = sb.Length > 0 ? sb.ToString() : "当前无生效 Buff / Debuff";
                }
            }

            if (tooltipRoot != null)
            {
                tooltipRoot.SetActive(true);
            }

            UpdatePosition(screenPosition);
        }

        /// <summary>
        /// 隐藏悬停浮窗。
        /// </summary>
        public void Hide()
        {
            if (tooltipRoot != null)
            {
                tooltipRoot.SetActive(false);
            }
        }

        public void UpdatePosition(Vector2 screenPosition)
        {
            if (tooltipRect == null)
            {
                return;
            }

            Vector2 targetPos = screenPosition + screenOffset;

            if (_parentCanvas == null)
            {
                _parentCanvas = GetComponentInParent<Canvas>();
            }

            RectTransform canvasRect = _parentCanvas != null ? _parentCanvas.transform as RectTransform : null;
            if (canvasRect == null)
            {
                tooltipRect.position = targetPos;
                return;
            }

            Camera cam = _parentCanvas.renderMode == RenderMode.ScreenSpaceOverlay
                ? null
                : _parentCanvas.worldCamera;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, targetPos, cam, out Vector2 localPoint))
            {
                Vector2 halfCanvas = canvasRect.rect.size * 0.5f;
                Vector2 size = tooltipRect.rect.size;
                float minX = -halfCanvas.x + edgePadding;
                float maxX = halfCanvas.x - size.x - edgePadding;
                float minY = -halfCanvas.y + size.y + edgePadding;
                float maxY = halfCanvas.y - edgePadding;

                if (maxX >= minX)
                {
                    localPoint.x = Mathf.Clamp(localPoint.x, minX, maxX);
                }

                if (maxY >= minY)
                {
                    localPoint.y = Mathf.Clamp(localPoint.y, minY, maxY);
                }

                tooltipRect.anchoredPosition = localPoint;
            }
        }
    }
}
