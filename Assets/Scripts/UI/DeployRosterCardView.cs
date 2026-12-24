using System;
using StarGrid.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 布阵弹窗备战池角色卡片视图（T15）：
    /// 1) 提供 SetDeployedBadge(bool) 控制「已上阵」角标状态同步（支持 Inspector 连线或运行时自动兜底生成）；
    /// 2) 实现拖拽发起与接收（IBeginDragHandler / IDragHandler / IEndDragHandler / IDropHandler），
    ///    并与原有点击选中布阵解耦防误触。
    /// </summary>
    public sealed class DeployRosterCardView : MonoBehaviour,
        IBeginDragHandler,
        IDragHandler,
        IEndDragHandler,
        IDropHandler
    {
        private const string DefaultDeployedBadgeText = "已上阵";

        [Header("Optional Badge & Visual References")]
        [SerializeField] private GameObject deployedBadgeRoot;
        [SerializeField] private TMP_Text deployedBadgeText;
        [SerializeField] private GameObject rarityBadgeRoot;
        [SerializeField] private TMP_Text rarityBadgeText;
        [SerializeField] private CanvasGroup cardCanvasGroup;
        [SerializeField] private string deployedBadgeLabel = DefaultDeployedBadgeText;

        private string _unitId;
        private string _displayName;
        private Sprite _portraitSprite;
        private RarityTier _rarity = RarityTier.OneStar;
        private bool _isDeployed;
        private bool _isDragging;
        private int _suppressClickUntilFrame = -1;
        private TMP_Text _referenceFontSource;

        /// <summary>当前绑定的角色 UnitId。</summary>
        public string UnitId => _unitId;

        /// <summary>当前绑定的角色显示名称。</summary>
        public string DisplayName => _displayName;

        /// <summary>当前绑定的角色立绘 Sprite（可空）。</summary>
        public Sprite PortraitSprite => _portraitSprite;

        /// <summary>当前绑定的角色星级。</summary>
        public RarityTier Rarity => _rarity;

        /// <summary>当前星级标签文本（如 "1星" / "2星" / "3星"）。</summary>
        public string DisplayedRarityLabel => rarityBadgeText != null
            ? rarityBadgeText.text
            : RarityTierUtility.FormatLabel(_rarity);

        /// <summary>当前「已上阵」角标是否显示。</summary>
        public bool IsDeployedBadgeVisible => _isDeployed;

        /// <summary>当前卡片是否正在被拖拽。</summary>
        public bool IsDragging => _isDragging;

        /// <summary>是否在拖拽期或拖拽刚结束同帧，用于屏蔽 Button.onClick 误触发。</summary>
        public bool ShouldSuppressClick => _isDragging || Time.frameCount <= _suppressClickUntilFrame;

        public event Action<DeployRosterCardView, PointerEventData> DragStarted;
        public event Action<DeployRosterCardView, PointerEventData> Dragging;
        public event Action<DeployRosterCardView, PointerEventData> DragEnded;
        public event Action<DeployRosterCardView, PointerEventData> DroppedOnCard;

        private void Awake()
        {
            if (deployedBadgeRoot != null && deployedBadgeText == null)
            {
                deployedBadgeText = deployedBadgeRoot.GetComponentInChildren<TMP_Text>(true);
            }

            if (deployedBadgeRoot != null && !_isDeployed)
            {
                deployedBadgeRoot.SetActive(false);
            }
        }

        private void OnDisable()
        {
            if (_isDragging)
            {
                _isDragging = false;
                RestoreCardAlpha();
                DragEnded?.Invoke(this, null);
            }
        }

        /// <summary>
        /// 配置可选外部角标节点与字体参考源（供 MainBattleView 在未逐卡挂组件时注入）。
        /// </summary>
        public void ConfigureBadgeFallback(GameObject externalBadgeRoot, TMP_Text referenceFontSource)
        {
            if (deployedBadgeRoot == null && externalBadgeRoot != null)
            {
                deployedBadgeRoot = externalBadgeRoot;
                if (deployedBadgeText == null)
                {
                    deployedBadgeText = deployedBadgeRoot.GetComponentInChildren<TMP_Text>(true);
                }
            }

            if (referenceFontSource != null)
            {
                _referenceFontSource = referenceFontSource;
            }
        }

        /// <summary>
        /// 绑定备战池角色数据并同步星级角标与「已上阵」角标。
        /// </summary>
        public void BindRosterUnit(
            string unitId,
            string displayName,
            Sprite portraitSprite,
            bool isDeployed,
            RarityTier rarity = RarityTier.OneStar)
        {
            _unitId = unitId ?? string.Empty;
            _displayName = !string.IsNullOrWhiteSpace(displayName) ? displayName : _unitId;
            _portraitSprite = portraitSprite;
            SetRarityBadge(rarity);
            SetDeployedBadge(isDeployed);
        }

        /// <summary>
        /// 清空当前绑定并隐藏角标。
        /// </summary>
        public void ClearBinding()
        {
            _unitId = string.Empty;
            _displayName = string.Empty;
            _portraitSprite = null;
            _rarity = RarityTier.OneStar;
            CancelDragVisual();
            SetDeployedBadge(false);
            if (rarityBadgeRoot != null)
            {
                rarityBadgeRoot.SetActive(false);
            }
        }

        /// <summary>
        /// 同步角色星级角标文案与底色（未在 Inspector 连线角标节点时按需生成左上角兜底角标）。
        /// </summary>
        public void SetRarityBadge(RarityTier rarity)
        {
            _rarity = RarityTierUtility.IsDefined(rarity) ? rarity : RarityTier.OneStar;

            if (rarityBadgeRoot == null)
            {
                rarityBadgeRoot = FindExistingRarityBadgeChild();
                if (rarityBadgeRoot != null && rarityBadgeText == null)
                {
                    rarityBadgeText = rarityBadgeRoot.GetComponentInChildren<TMP_Text>(true);
                }
            }

            if (rarityBadgeRoot == null && !string.IsNullOrEmpty(_unitId))
            {
                CreateRuntimeFallbackRarityBadge();
            }

            if (rarityBadgeText != null)
            {
                rarityBadgeText.text = RarityTierUtility.FormatLabel(_rarity);
            }

            if (rarityBadgeRoot != null)
            {
                Image bg = rarityBadgeRoot.GetComponent<Image>();
                if (bg != null)
                {
                    bg.color = ResolveRarityBadgeBackgroundColor(_rarity);
                }

                rarityBadgeRoot.SetActive(!string.IsNullOrEmpty(_unitId));
            }
        }

        /// <summary>
        /// 同步「已上阵」角标显隐状态（未在 Inspector 连线角标节点时自动查找或按需创建兜底角标）。
        /// </summary>
        public void SetDeployedBadge(bool isDeployed)
        {
            _isDeployed = isDeployed;

            if (deployedBadgeRoot == null)
            {
                deployedBadgeRoot = FindExistingBadgeChild();
                if (deployedBadgeRoot != null && deployedBadgeText == null)
                {
                    deployedBadgeText = deployedBadgeRoot.GetComponentInChildren<TMP_Text>(true);
                }
            }

            if (_isDeployed && deployedBadgeRoot == null)
            {
                CreateRuntimeFallbackBadge();
            }

            if (deployedBadgeText != null)
            {
                deployedBadgeText.text = string.IsNullOrWhiteSpace(deployedBadgeLabel)
                    ? DefaultDeployedBadgeText
                    : deployedBadgeLabel;
            }

            if (deployedBadgeRoot != null)
            {
                deployedBadgeRoot.SetActive(_isDeployed);
                if (_isDeployed)
                {
                    deployedBadgeRoot.transform.SetAsLastSibling();
                }
            }
        }

        /// <summary>
        /// 重置拖拽视觉态（弹窗关闭或强制取消拖拽时调用）。
        /// </summary>
        public void CancelDragVisual()
        {
            _isDragging = false;
            RestoreCardAlpha();
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (string.IsNullOrWhiteSpace(_unitId)
                || eventData == null
                || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            _isDragging = true;
            _suppressClickUntilFrame = Time.frameCount + 1;
            ApplyDraggingAlpha();
            DragStarted?.Invoke(this, eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_isDragging)
            {
                return;
            }

            _suppressClickUntilFrame = Time.frameCount + 1;
            Dragging?.Invoke(this, eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_isDragging)
            {
                return;
            }

            _isDragging = false;
            _suppressClickUntilFrame = Time.frameCount;
            RestoreCardAlpha();
            DragEnded?.Invoke(this, eventData);
        }

        public void OnDrop(PointerEventData eventData)
        {
            DroppedOnCard?.Invoke(this, eventData);
        }

        private GameObject FindExistingBadgeChild()
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                if (child == null)
                {
                    continue;
                }

                string childName = child.name;
                if (StringComparer.OrdinalIgnoreCase.Equals(childName, "DeployedBadge")
                    || StringComparer.OrdinalIgnoreCase.Equals(childName, "Badge_Deployed")
                    || childName.IndexOf("DeployedBadge", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return child.gameObject;
                }
            }

            return null;
        }

        private void CreateRuntimeFallbackBadge()
        {
            var badgeGo = new GameObject("DeployedBadge", typeof(RectTransform), typeof(Image));
            badgeGo.transform.SetParent(transform, false);

            RectTransform badgeRect = badgeGo.GetComponent<RectTransform>();
            badgeRect.anchorMin = new Vector2(1f, 1f);
            badgeRect.anchorMax = new Vector2(1f, 1f);
            badgeRect.pivot = new Vector2(1f, 1f);
            badgeRect.anchoredPosition = new Vector2(-4f, -4f);
            badgeRect.sizeDelta = new Vector2(68f, 22f);

            Image badgeBg = badgeGo.GetComponent<Image>();
            badgeBg.color = new Color(0.055f, 0.647f, 0.914f, 0.95f);
            badgeBg.raycastTarget = false;

            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(badgeGo.transform, false);

            RectTransform labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(4f, 1f);
            labelRect.offsetMax = new Vector2(-4f, -1f);

            TextMeshProUGUI tmp = labelGo.GetComponent<TextMeshProUGUI>();
            TMP_Text fontSource = _referenceFontSource != null
                ? _referenceFontSource
                : GetComponentInChildren<TMP_Text>(true);
            if (fontSource != null && fontSource != tmp)
            {
                if (fontSource.font != null)
                {
                    tmp.font = fontSource.font;
                }

                if (fontSource.fontSharedMaterial != null)
                {
                    tmp.fontSharedMaterial = fontSource.fontSharedMaterial;
                }
            }

            tmp.text = string.IsNullOrWhiteSpace(deployedBadgeLabel) ? DefaultDeployedBadgeText : deployedBadgeLabel;
            tmp.fontSize = 13f;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.raycastTarget = false;

            deployedBadgeRoot = badgeGo;
            deployedBadgeText = tmp;
        }

        private GameObject FindExistingRarityBadgeChild()
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform child = transform.GetChild(i);
                if (child == null)
                {
                    continue;
                }

                string childName = child.name;
                if (StringComparer.OrdinalIgnoreCase.Equals(childName, "RarityBadge")
                    || StringComparer.OrdinalIgnoreCase.Equals(childName, "Badge_Rarity")
                    || childName.IndexOf("RarityBadge", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return child.gameObject;
                }
            }

            return null;
        }

        private void CreateRuntimeFallbackRarityBadge()
        {
            var badgeGo = new GameObject("RarityBadge", typeof(RectTransform), typeof(Image));
            badgeGo.transform.SetParent(transform, false);

            RectTransform badgeRect = badgeGo.GetComponent<RectTransform>();
            badgeRect.anchorMin = new Vector2(0f, 1f);
            badgeRect.anchorMax = new Vector2(0f, 1f);
            badgeRect.pivot = new Vector2(0f, 1f);
            badgeRect.anchoredPosition = new Vector2(4f, -4f);
            badgeRect.sizeDelta = new Vector2(46f, 22f);

            Image badgeBg = badgeGo.GetComponent<Image>();
            badgeBg.color = ResolveRarityBadgeBackgroundColor(_rarity);
            badgeBg.raycastTarget = false;

            var labelGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelGo.transform.SetParent(badgeGo.transform, false);

            RectTransform labelRect = labelGo.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(3f, 1f);
            labelRect.offsetMax = new Vector2(-3f, -1f);

            TextMeshProUGUI tmp = labelGo.GetComponent<TextMeshProUGUI>();
            TMP_Text fontSource = _referenceFontSource != null
                ? _referenceFontSource
                : GetComponentInChildren<TMP_Text>(true);
            if (fontSource != null && fontSource != tmp)
            {
                if (fontSource.font != null)
                {
                    tmp.font = fontSource.font;
                }

                if (fontSource.fontSharedMaterial != null)
                {
                    tmp.fontSharedMaterial = fontSource.fontSharedMaterial;
                }
            }

            tmp.text = RarityTierUtility.FormatLabel(_rarity);
            tmp.fontSize = 13f;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.raycastTarget = false;

            rarityBadgeRoot = badgeGo;
            rarityBadgeText = tmp;
        }

        private static Color ResolveRarityBadgeBackgroundColor(RarityTier rarity)
        {
            switch (rarity)
            {
                case RarityTier.ThreeStar:
                    return new Color(0.851f, 0.569f, 0.047f, 0.95f);
                case RarityTier.TwoStar:
                    return new Color(0.055f, 0.529f, 0.851f, 0.95f);
                default:
                    return new Color(0.353f, 0.424f, 0.514f, 0.92f);
            }
        }

        private void ApplyDraggingAlpha()
        {
            if (cardCanvasGroup != null)
            {
                cardCanvasGroup.alpha = 0.6f;
            }
        }

        private void RestoreCardAlpha()
        {
            if (cardCanvasGroup != null)
            {
                cardCanvasGroup.alpha = 1f;
            }
        }
    }
}
