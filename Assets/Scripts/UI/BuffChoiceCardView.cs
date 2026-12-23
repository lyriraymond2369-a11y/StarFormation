using System;
using StarGrid.Core.Buff;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    /// <summary>
    /// 战后 3 选 1 永久 Buff 卡片视图（choosebuffpage 单张卡片元数据绑定）。
    /// </summary>
    public sealed class BuffChoiceCardView : MonoBehaviour
    {
        [Header("Card UI References")]
        [SerializeField] private Button selectButton;
        [SerializeField] private TMP_Text nameText;
        [SerializeField] private TMP_Text categoryBadgeText;
        [SerializeField] private TMP_Text scopeText;
        [SerializeField] private TMP_Text descriptionText;
        [SerializeField] private TMP_Text stackText;

        private string _boundBuffId;

        public event Action<string> Selected;

        private void Awake()
        {
            if (selectButton != null)
            {
                selectButton.onClick.AddListener(HandleClicked);
            }
        }

        private void OnDestroy()
        {
            if (selectButton != null)
            {
                selectButton.onClick.RemoveListener(HandleClicked);
            }
        }

        /// <summary>
        /// 绑定 Buff 定义元数据与当前已叠加层数。
        /// </summary>
        public void Bind(BuffDefinition buff, int currentStacks)
        {
            if (buff == null)
            {
                _boundBuffId = null;
                gameObject.SetActive(false);
                return;
            }

            _boundBuffId = buff.Id;
            gameObject.SetActive(true);

            if (nameText != null)
            {
                nameText.text = buff.DisplayName;
            }

            if (categoryBadgeText != null)
            {
                categoryBadgeText.text = BuffCatalog.FormatCategoryName(buff.Category);
            }

            if (scopeText != null)
            {
                scopeText.text = $"生效范围：{buff.ScopeText}";
            }

            if (descriptionText != null)
            {
                descriptionText.text = buff.Description;
            }

            if (stackText != null)
            {
                stackText.text = buff.MaxStacks > 0
                    ? $"层数：{currentStacks} / {buff.MaxStacks}"
                    : $"层数：{currentStacks} / 不限";
            }
        }

        private void HandleClicked()
        {
            if (!string.IsNullOrEmpty(_boundBuffId))
            {
                Selected?.Invoke(_boundBuffId);
            }
        }
    }
}
