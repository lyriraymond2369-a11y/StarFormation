using StarGrid.Core;
using StarGrid.Core.Character;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    public sealed partial class CharacterInfoPageView
    {
        private TMP_Text ResolveFontSource()
        {
            if (statsSummaryText != null)
            {
                return statsSummaryText;
            }

            if (displayNameText != null)
            {
                return displayNameText;
            }

            if (titleText != null)
            {
                return titleText;
            }

            return basicAttackSlotLabel;
        }

        private RectTransform ResolveLeftPanelRect()
        {
            if (infoPanelRoot != null && infoPanelRoot.transform.parent is RectTransform infoParent)
            {
                return infoParent;
            }

            if (statsPanelRoot != null && statsPanelRoot.transform.parent is RectTransform statsParent)
            {
                return statsParent;
            }

            if (displayNameText != null && displayNameText.transform.parent is RectTransform nameParent)
            {
                return nameParent;
            }

            return null;
        }

        private void BuildModularLayoutIfNeeded()
        {
            if (_modularLayoutBuilt)
            {
                return;
            }

            RectTransform leftPanel = ResolveLeftPanelRect();
            if (leftPanel == null)
            {
                return;
            }

            _modularLayoutBuilt = true;
            TMP_Text fontSource = ResolveFontSource();

            // 1. 顶部核心指标条
            BuildTopMetricsBar(leftPanel, fontSource);

            // 2. 调整中部主内容容器尺寸，为右侧竖向 Tab 栏留出 114px 专属列宽
            ConfigureMainContentRect(infoPanelRoot != null ? infoPanelRoot.transform as RectTransform : null);
            ConfigureMainContentRect(statsPanelRoot != null ? statsPanelRoot.transform as RectTransform : null);

            // 3. 重构「信息」页签：左立绘框 + 右定位/专有词条卡
            BuildInfoTabLayout(fontSource);

            // 4. 构建「基础属性」3-2-1 模块化卡片网格
            BuildModularStatsGrid(fontSource);

            // 5. 构建「特殊属性」与「资讯」两个新增页签
            BuildSpecialStatsTab(leftPanel, fontSource);
            BuildDossierTab(leftPanel, fontSource);

            // 6. 构建右侧 4 格竖向 Tab 导航栏（位于主信息区与右侧角色池之间）
            BuildVerticalTabBar(leftPanel, fontSource);
        }

        private static void ConfigureMainContentRect(RectTransform contentRect)
        {
            if (contentRect == null)
            {
                return;
            }

            contentRect.anchorMin = Vector2.zero;
            contentRect.anchorMax = Vector2.one;
            contentRect.pivot = new Vector2(0.5f, 0.5f);
            contentRect.offsetMin = new Vector2(24f, 152f);
            contentRect.offsetMax = new Vector2(-134f, -138f);
        }

        private void BuildTopMetricsBar(RectTransform leftPanel, TMP_Text fontSource)
        {
            // 隐藏旧场景纯文本标题节点避免与顶部指标条重叠（渲染时仍继续更新其 text 保持兼容）
            if (displayNameText != null)
            {
                displayNameText.gameObject.SetActive(false);
            }

            if (titleText != null)
            {
                titleText.gameObject.SetActive(false);
            }

            Image barPanel = TacticalUiTheme.CreatePanel(
                "TopCoreMetricsBar",
                leftPanel,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.45f),
                1.5f);
            RectTransform barRect = barPanel.rectTransform;
            barRect.anchorMin = new Vector2(0f, 1f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(0.5f, 1f);
            barRect.offsetMin = new Vector2(24f, -126f);
            barRect.offsetMax = new Vector2(-24f, -12f);

            // 左侧发光饰条
            var accentGo = new GameObject("LeftAccentStripe", typeof(RectTransform), typeof(Image));
            accentGo.transform.SetParent(barPanel.transform, false);
            RectTransform accentRect = accentGo.GetComponent<RectTransform>();
            accentRect.anchorMin = new Vector2(0f, 0f);
            accentRect.anchorMax = new Vector2(0f, 1f);
            accentRect.pivot = new Vector2(0f, 0.5f);
            accentRect.offsetMin = Vector2.zero;
            accentRect.offsetMax = new Vector2(5f, 0f);
            Image accentImg = accentGo.GetComponent<Image>();
            accentImg.color = CyanAccent;
            accentImg.raycastTarget = false;

            // 左侧：角色名 + 定位/元素/星级标签
            _topUnitNameText = TacticalUiTheme.CreateText(
                "TopUnitName",
                barPanel.transform,
                fontSource,
                30f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform nameRect = _topUnitNameText.rectTransform;
            nameRect.anchorMin = new Vector2(0f, 0.5f);
            nameRect.anchorMax = new Vector2(0.46f, 1f);
            nameRect.offsetMin = new Vector2(22f, 2f);
            nameRect.offsetMax = new Vector2(-8f, -10f);
            _topUnitNameText.enableAutoSizing = true;
            _topUnitNameText.fontSizeMin = 20f;
            _topUnitNameText.fontSizeMax = 30f;
            _topUnitNameText.overflowMode = TextOverflowModes.Ellipsis;

            _topMetaTagsText = TacticalUiTheme.CreateText(
                "TopMetaTags",
                barPanel.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform metaRect = _topMetaTagsText.rectTransform;
            metaRect.anchorMin = new Vector2(0f, 0f);
            metaRect.anchorMax = new Vector2(0.46f, 0.5f);
            metaRect.offsetMin = new Vector2(22f, 10f);
            metaRect.offsetMax = new Vector2(-8f, -2f);
            _topMetaTagsText.enableAutoSizing = true;
            _topMetaTagsText.fontSizeMin = 14f;
            _topMetaTagsText.fontSizeMax = 18f;
            _topMetaTagsText.overflowMode = TextOverflowModes.Ellipsis;

            // 中右：综合评分徽章（琥珀金）
            Image ratingBadge = TacticalUiTheme.CreatePanel(
                "CombatRatingBadge",
                barPanel.transform,
                ElevatedCardBg,
                new Color(AmberAccent.r, AmberAccent.g, AmberAccent.b, 0.65f),
                1.5f);
            RectTransform ratingRect = ratingBadge.rectTransform;
            ratingRect.anchorMin = new Vector2(0.47f, 0f);
            ratingRect.anchorMax = new Vector2(0.63f, 1f);
            ratingRect.offsetMin = new Vector2(4f, 14f);
            ratingRect.offsetMax = new Vector2(-4f, -14f);

            _topCombatRatingText = TacticalUiTheme.CreateText(
                "CombatRatingText",
                ratingBadge.transform,
                fontSource,
                16f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            StretchRect(_topCombatRatingText.rectTransform, 8f, 6f);

            // 中右：【星律】上限徽章（青色，支持悬停解释）
            Image starLawBadge = TacticalUiTheme.CreatePanel(
                "StarLawCapBadge",
                barPanel.transform,
                ElevatedCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.70f),
                1.5f);
            RectTransform starLawRect = starLawBadge.rectTransform;
            starLawRect.anchorMin = new Vector2(0.64f, 0f);
            starLawRect.anchorMax = new Vector2(0.80f, 1f);
            starLawRect.offsetMin = new Vector2(4f, 14f);
            starLawRect.offsetMax = new Vector2(-4f, -14f);

            _topStarLawBadgeText = TacticalUiTheme.CreateText(
                "StarLawBadgeText",
                starLawBadge.transform,
                fontSource,
                16f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            StretchRect(_topStarLawBadgeText.rectTransform, 8f, 6f);
            AttachKeywordLinkHoverRelay(_topStarLawBadgeText);

            // 兼容并美化原有 ViewToggleButton（置顶对齐右上角）
            if (viewToggleButton != null)
            {
                RectTransform toggleRect = viewToggleButton.transform as RectTransform;
                if (toggleRect != null)
                {
                    toggleRect.SetParent(barPanel.transform, false);
                    toggleRect.anchorMin = new Vector2(0.81f, 0f);
                    toggleRect.anchorMax = new Vector2(1f, 1f);
                    toggleRect.pivot = new Vector2(0.5f, 0.5f);
                    toggleRect.offsetMin = new Vector2(8f, 22f);
                    toggleRect.offsetMax = new Vector2(-14f, -22f);
                }

                Image toggleBg = viewToggleButton.GetComponent<Image>();
                if (toggleBg != null)
                {
                    toggleBg.color = TacticalUiTheme.SecondaryButtonBg;
                }

                Outline toggleOutline = viewToggleButton.GetComponent<Outline>();
                if (toggleOutline == null)
                {
                    toggleOutline = viewToggleButton.gameObject.AddComponent<Outline>();
                }

                toggleOutline.effectColor = TacticalUiTheme.SlateBorder;
                toggleOutline.effectDistance = new Vector2(1.5f, -1.5f);
                if (viewToggleButtonLabel != null)
                {
                    viewToggleButtonLabel.fontSize = 17f;
                    viewToggleButtonLabel.color = TacticalUiTheme.TextPrimary;
                }
            }
        }

        private void BuildInfoTabLayout(TMP_Text fontSource)
        {
            if (infoPanelRoot == null)
            {
                return;
            }

            // 左侧立绘展示框（占 56% 宽）
            Image portraitFrame = TacticalUiTheme.CreatePanel(
                "PortraitShowcaseFrame",
                infoPanelRoot.transform,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.42f),
                1.5f);
            TacticalUiTheme.EnsureGridBackdropLayer(portraitFrame.transform, 0.40f);
            RectTransform pfRect = portraitFrame.rectTransform;
            pfRect.anchorMin = new Vector2(0f, 0f);
            pfRect.anchorMax = new Vector2(0.56f, 1f);
            pfRect.offsetMin = Vector2.zero;
            pfRect.offsetMax = new Vector2(-8f, 0f);

            if (portraitImage != null)
            {
                portraitImage.transform.SetParent(portraitFrame.transform, false);
                StretchRect(portraitImage.rectTransform, 18f, 18f);
                portraitImage.preserveAspect = true;
            }

            if (portraitFallbackNameText != null)
            {
                portraitFallbackNameText.transform.SetParent(portraitFrame.transform, false);
                StretchRect(portraitFallbackNameText.rectTransform, 24f, 24f);
                portraitFallbackNameText.color = TacticalUiTheme.TextPrimary;
            }

            // 右侧定位 + 专有词条列（占 44% 宽）
            var detailColGo = new GameObject("InfoDetailColumn", typeof(RectTransform), typeof(VerticalLayoutGroup));
            detailColGo.transform.SetParent(infoPanelRoot.transform, false);
            _infoDetailColumnRoot = detailColGo;
            RectTransform colRect = detailColGo.GetComponent<RectTransform>();
            colRect.anchorMin = new Vector2(0.56f, 0f);
            colRect.anchorMax = new Vector2(1f, 1f);
            colRect.offsetMin = new Vector2(8f, 0f);
            colRect.offsetMax = Vector2.zero;

            VerticalLayoutGroup colLayout = detailColGo.GetComponent<VerticalLayoutGroup>();
            colLayout.spacing = 12f;
            colLayout.childControlWidth = true;
            colLayout.childControlHeight = true;
            colLayout.childForceExpandWidth = true;
            colLayout.childForceExpandHeight = false;

            // 上卡：角色定位与星阵简介
            Image roleCard = TacticalUiTheme.CreatePanel(
                "InfoRoleSummaryCard",
                detailColGo.transform,
                DeepCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement roleCardLe = roleCard.gameObject.AddComponent<LayoutElement>();
            roleCardLe.minHeight = 168f;
            roleCardLe.preferredHeight = 186f;

            _infoRoleSummaryText = TacticalUiTheme.CreateText(
                "InfoRoleSummaryText",
                roleCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_infoRoleSummaryText.rectTransform, 16f, 14f);
            _infoRoleSummaryText.lineSpacing = 6f;
            AttachKeywordLinkHoverRelay(_infoRoleSummaryText);

            // 下卡：角色专有词条区
            Image customKeywordsPanel = TacticalUiTheme.CreatePanel(
                "InfoCustomKeywordsCard",
                detailColGo.transform,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.45f),
                1.5f);
            LayoutElement customPanelLe = customKeywordsPanel.gameObject.AddComponent<LayoutElement>();
            customPanelLe.flexibleHeight = 1f;
            customPanelLe.minHeight = 220f;

            VerticalLayoutGroup customVlg = customKeywordsPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            customVlg.padding = new RectOffset(16, 16, 14, 14);
            customVlg.spacing = 10f;
            customVlg.childControlWidth = true;
            customVlg.childControlHeight = true;
            customVlg.childForceExpandWidth = true;
            customVlg.childForceExpandHeight = false;

            TextMeshProUGUI customHeader = TacticalUiTheme.CreateText(
                "CustomKeywordsHeader",
                customKeywordsPanel.transform,
                fontSource,
                18f,
                CyanAccent,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            customHeader.text = "> 角色专有词条 // EXCLUSIVE";
            LayoutElement headerLe = customHeader.gameObject.AddComponent<LayoutElement>();
            headerLe.minHeight = 28f;
            headerLe.preferredHeight = 28f;

            var listGo = new GameObject("CustomKeywordsList", typeof(RectTransform), typeof(VerticalLayoutGroup));
            listGo.transform.SetParent(customKeywordsPanel.transform, false);
            VerticalLayoutGroup listVlg = listGo.GetComponent<VerticalLayoutGroup>();
            listVlg.spacing = 8f;
            listVlg.childControlWidth = true;
            listVlg.childControlHeight = true;
            listVlg.childForceExpandWidth = true;
            listVlg.childForceExpandHeight = false;
            LayoutElement listLe = listGo.AddComponent<LayoutElement>();
            listLe.flexibleHeight = 1f;
            _infoCustomKeywordListRoot = listGo.transform;
        }

        private void BuildModularStatsGrid(TMP_Text fontSource)
        {
            if (statsPanelRoot == null)
            {
                return;
            }

            if (statsSummaryText != null)
            {
                statsSummaryText.gameObject.SetActive(false);
            }

            var gridGo = new GameObject("ModularStatsGrid_3_2_1", typeof(RectTransform), typeof(VerticalLayoutGroup));
            gridGo.transform.SetParent(statsPanelRoot.transform, false);
            _modularStatsGridRoot = gridGo;
            StretchRect(gridGo.GetComponent<RectTransform>(), 0f, 0f);

            VerticalLayoutGroup rootVlg = gridGo.GetComponent<VerticalLayoutGroup>();
            rootVlg.spacing = 14f;
            rootVlg.childControlWidth = true;
            rootVlg.childControlHeight = true;
            rootVlg.childForceExpandWidth = true;
            rootVlg.childForceExpandHeight = false;

            // 第一排：3 张紧凑卡（HP / ATK / DEF）
            RectTransform row1 = CreateHorizontalRow("Row1_CoreTriad", gridGo.transform, 198f, 14f);
            _hpStatCard = CreateStatBarCard("StatCard_HP", row1, fontSource, "生命上限 // HP", HpBarColor);
            _atkStatCard = CreateStatBarCard("StatCard_ATK", row1, fontSource, "基础攻击 // ATK", AtkBarColor);
            _defStatCard = CreateStatBarCard("StatCard_DEF", row1, fontSource, "基础防御 // DEF", DefBarColor);

            // 第二排：2 张横卡（SPD + 【星律】上限）
            RectTransform row2 = CreateHorizontalRow("Row2_SpeedAndStarLaw", gridGo.transform, 198f, 14f);
            _spdStatCard = CreateStatBarCard("StatCard_SPD", row2, fontSource, "行动速度 // SPD", SpdBarColor);
            BuildStarLawCard(row2, fontSource);

            // 第三排：1 张全宽横卡（暴击率 / 防暴率 / 格挡率 / 破击率）
            Image row3Card = TacticalUiTheme.CreatePanel(
                "Row3_CombatRatesCard",
                gridGo.transform,
                DeepCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement row3Le = row3Card.gameObject.AddComponent<LayoutElement>();
            row3Le.minHeight = 188f;
            row3Le.flexibleHeight = 1f;

            VerticalLayoutGroup row3Vlg = row3Card.gameObject.AddComponent<VerticalLayoutGroup>();
            row3Vlg.padding = new RectOffset(18, 18, 14, 16);
            row3Vlg.spacing = 12f;
            row3Vlg.childControlWidth = true;
            row3Vlg.childControlHeight = true;
            row3Vlg.childForceExpandWidth = true;
            row3Vlg.childForceExpandHeight = false;

            TextMeshProUGUI ratesHeader = TacticalUiTheme.CreateText(
                "RatesHeader",
                row3Card.transform,
                fontSource,
                18f,
                CyanAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            ratesHeader.text = "> 战术对抗比率 // COMBAT RATES";
            LayoutElement ratesHeaderLe = ratesHeader.gameObject.AddComponent<LayoutElement>();
            ratesHeaderLe.minHeight = 26f;
            ratesHeaderLe.preferredHeight = 26f;

            RectTransform ratesRow = CreateHorizontalRow("RatesGridRow", row3Card.transform, 118f, 12f);
            LayoutElement ratesRowLe = ratesRow.GetComponent<LayoutElement>();
            ratesRowLe.flexibleHeight = 1f;

            _critRateBadge = CreateRateBadgeCell("Badge_CritRate", ratesRow, fontSource, "暴击率", AtkBarColor);
            _critResistBadge = CreateRateBadgeCell("Badge_CritResist", ratesRow, fontSource, "防暴率", DefBarColor);
            _blockRateBadge = CreateRateBadgeCell("Badge_BlockRate", ratesRow, fontSource, "格挡率", HpBarColor);
            _pierceRateBadge = CreateRateBadgeCell("Badge_PierceRate", ratesRow, fontSource, "破击率", AmberAccent);
        }

        private static RectTransform CreateHorizontalRow(string name, Transform parent, float preferredHeight, float spacing)
        {
            var rowGo = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            rowGo.transform.SetParent(parent, false);
            HorizontalLayoutGroup hlg = rowGo.GetComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            LayoutElement le = rowGo.GetComponent<LayoutElement>();
            le.minHeight = preferredHeight;
            le.preferredHeight = preferredHeight;
            return rowGo.GetComponent<RectTransform>();
        }

        private StatBarCardBinding CreateStatBarCard(
            string name,
            Transform parent,
            TMP_Text fontSource,
            string title,
            Color accentColor)
        {
            Image card = TacticalUiTheme.CreatePanel(
                name,
                parent,
                DeepCardBg,
                new Color(accentColor.r, accentColor.g, accentColor.b, 0.48f),
                1.5f);

            var topBar = new GameObject("TopAccent", typeof(RectTransform), typeof(Image));
            topBar.transform.SetParent(card.transform, false);
            RectTransform topRect = topBar.GetComponent<RectTransform>();
            topRect.anchorMin = new Vector2(0f, 1f);
            topRect.anchorMax = new Vector2(1f, 1f);
            topRect.pivot = new Vector2(0.5f, 1f);
            topRect.offsetMin = new Vector2(0f, -4f);
            topRect.offsetMax = Vector2.zero;
            Image topImg = topBar.GetComponent<Image>();
            topImg.color = accentColor;
            topImg.raycastTarget = false;

            TextMeshProUGUI titleTmp = TacticalUiTheme.CreateText(
                "Title",
                card.transform,
                fontSource,
                17f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform titleRect = titleTmp.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.offsetMin = new Vector2(18f, -40f);
            titleRect.offsetMax = new Vector2(-18f, -14f);
            titleTmp.text = title;

            TextMeshProUGUI valueTmp = TacticalUiTheme.CreateText(
                "Value",
                card.transform,
                fontSource,
                40f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform valRect = valueTmp.rectTransform;
            valRect.anchorMin = new Vector2(0f, 0.36f);
            valRect.anchorMax = new Vector2(1f, 0.78f);
            valRect.offsetMin = new Vector2(18f, 0f);
            valRect.offsetMax = new Vector2(-18f, 0f);

            TextMeshProUGUI subTmp = TacticalUiTheme.CreateText(
                "Sub",
                card.transform,
                fontSource,
                15f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Right,
                richText: false,
                wrap: false);
            RectTransform subRect = subTmp.rectTransform;
            subRect.anchorMin = new Vector2(0.45f, 0.38f);
            subRect.anchorMax = new Vector2(1f, 0.72f);
            subRect.offsetMin = new Vector2(0f, 0f);
            subRect.offsetMax = new Vector2(-18f, 0f);

            // 比例进度条
            var trackGo = new GameObject("BarTrack", typeof(RectTransform), typeof(Image));
            trackGo.transform.SetParent(card.transform, false);
            RectTransform trackRect = trackGo.GetComponent<RectTransform>();
            trackRect.anchorMin = new Vector2(0f, 0f);
            trackRect.anchorMax = new Vector2(1f, 0f);
            trackRect.pivot = new Vector2(0.5f, 0f);
            trackRect.offsetMin = new Vector2(18f, 22f);
            trackRect.offsetMax = new Vector2(-18f, 34f);
            Image trackImg = trackGo.GetComponent<Image>();
            trackImg.color = BarTrackBg;
            trackImg.raycastTarget = false;

            var fillGo = new GameObject("BarFill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(trackGo.transform, false);
            RectTransform fillRect = fillGo.GetComponent<RectTransform>();
            fillRect.anchorMin = new Vector2(0f, 0f);
            fillRect.anchorMax = new Vector2(0.5f, 1f);
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            Image fillImg = fillGo.GetComponent<Image>();
            fillImg.color = accentColor;
            fillImg.raycastTarget = false;

            return new StatBarCardBinding
            {
                ValueText = valueTmp,
                SubText = subTmp,
                BarFillRect = fillRect
            };
        }

        private void BuildStarLawCard(Transform parent, TMP_Text fontSource)
        {
            Image card = TacticalUiTheme.CreatePanel(
                "StatCard_StarLaw",
                parent,
                DeepCardBg,
                new Color(AmberAccent.r, AmberAccent.g, AmberAccent.b, 0.65f),
                1.5f);

            var topBar = new GameObject("TopAccent", typeof(RectTransform), typeof(Image));
            topBar.transform.SetParent(card.transform, false);
            RectTransform topRect = topBar.GetComponent<RectTransform>();
            topRect.anchorMin = new Vector2(0f, 1f);
            topRect.anchorMax = new Vector2(1f, 1f);
            topRect.pivot = new Vector2(0.5f, 1f);
            topRect.offsetMin = new Vector2(0f, -4f);
            topRect.offsetMax = Vector2.zero;
            Image topImg = topBar.GetComponent<Image>();
            topImg.color = AmberAccent;
            topImg.raycastTarget = false;

            _starLawCardLabelText = TacticalUiTheme.CreateText(
                "StarLawLabel",
                card.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform lblRect = _starLawCardLabelText.rectTransform;
            lblRect.anchorMin = new Vector2(0f, 1f);
            lblRect.anchorMax = new Vector2(1f, 1f);
            lblRect.offsetMin = new Vector2(18f, -42f);
            lblRect.offsetMax = new Vector2(-18f, -12f);
            _starLawCardLabelText.text = FormatKeywordRichText("【星律】上限 // STAR LAW", _keywordParser);
            AttachKeywordLinkHoverRelay(_starLawCardLabelText);

            _starLawCardValueText = TacticalUiTheme.CreateText(
                "StarLawValue",
                card.transform,
                fontSource,
                38f,
                AmberAccent,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform valRect = _starLawCardValueText.rectTransform;
            valRect.anchorMin = new Vector2(0f, 0.36f);
            valRect.anchorMax = new Vector2(0.45f, 0.78f);
            valRect.offsetMin = new Vector2(18f, 0f);
            valRect.offsetMax = new Vector2(0f, 0f);

            _starLawCardSubText = TacticalUiTheme.CreateText(
                "StarLawSub",
                card.transform,
                fontSource,
                15f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Right,
                richText: true,
                wrap: false);
            RectTransform subRect = _starLawCardSubText.rectTransform;
            subRect.anchorMin = new Vector2(0.42f, 0.36f);
            subRect.anchorMax = new Vector2(1f, 0.78f);
            subRect.offsetMin = new Vector2(0f, 0f);
            subRect.offsetMax = new Vector2(-18f, 0f);
            _starLawCardSubText.text = FormatKeywordRichText("充满【星频】释放终极技", _keywordParser);
            AttachKeywordLinkHoverRelay(_starLawCardSubText);

            // 可视化频率格（最多 8 格）
            var pipRowGo = new GameObject("StarLawFrequencyPips", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            pipRowGo.transform.SetParent(card.transform, false);
            RectTransform pipRect = pipRowGo.GetComponent<RectTransform>();
            pipRect.anchorMin = new Vector2(0f, 0f);
            pipRect.anchorMax = new Vector2(1f, 0f);
            pipRect.pivot = new Vector2(0.5f, 0f);
            pipRect.offsetMin = new Vector2(18f, 20f);
            pipRect.offsetMax = new Vector2(-18f, 38f);

            HorizontalLayoutGroup pipHlg = pipRowGo.GetComponent<HorizontalLayoutGroup>();
            pipHlg.spacing = 6f;
            pipHlg.childControlWidth = true;
            pipHlg.childControlHeight = true;
            pipHlg.childForceExpandWidth = true;
            pipHlg.childForceExpandHeight = true;

            _starLawPipImages.Clear();
            for (int i = 0; i < 8; i++)
            {
                Image pip = TacticalUiTheme.CreatePanel(
                    $"Pip_{i + 1}",
                    pipRowGo.transform,
                    BarTrackBg,
                    TacticalUiTheme.SlateBorder,
                    1f);
                _starLawPipImages.Add(pip);
            }
        }

        private RateBadgeBinding CreateRateBadgeCell(
            string name,
            Transform parent,
            TMP_Text fontSource,
            string label,
            Color accentColor)
        {
            Image cell = TacticalUiTheme.CreatePanel(
                name,
                parent,
                ElevatedCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);

            TextMeshProUGUI labelTmp = TacticalUiTheme.CreateText(
                "Label",
                cell.transform,
                fontSource,
                16f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            RectTransform lRect = labelTmp.rectTransform;
            lRect.anchorMin = new Vector2(0f, 0.65f);
            lRect.anchorMax = new Vector2(1f, 1f);
            lRect.offsetMin = new Vector2(6f, 0f);
            lRect.offsetMax = new Vector2(-6f, -8f);
            labelTmp.text = label;

            TextMeshProUGUI valueTmp = TacticalUiTheme.CreateText(
                "Value",
                cell.transform,
                fontSource,
                28f,
                accentColor,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            RectTransform vRect = valueTmp.rectTransform;
            vRect.anchorMin = new Vector2(0f, 0.24f);
            vRect.anchorMax = new Vector2(1f, 0.68f);
            vRect.offsetMin = new Vector2(6f, 0f);
            vRect.offsetMax = new Vector2(-6f, 0f);

            TextMeshProUGUI noteTmp = TacticalUiTheme.CreateText(
                "Note",
                cell.transform,
                fontSource,
                13f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            RectTransform nRect = noteTmp.rectTransform;
            nRect.anchorMin = new Vector2(0f, 0f);
            nRect.anchorMax = new Vector2(1f, 0.26f);
            nRect.offsetMin = new Vector2(6f, 6f);
            nRect.offsetMax = new Vector2(-6f, 0f);

            return new RateBadgeBinding
            {
                ValueText = valueTmp,
                NoteText = noteTmp,
                Border = cell.GetComponent<Outline>()
            };
        }

        private void BuildSpecialStatsTab(RectTransform leftPanel, TMP_Text fontSource)
        {
            var panelGo = new GameObject("SpecialStatsPanelRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(leftPanel, false);
            _specialStatsPanelRoot = panelGo;
            ConfigureMainContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // 上半区：元素相态 + 职业被动（2 张并列卡）
            RectTransform topRow = CreateHorizontalRow("SpecialTopRow", panelGo.transform, 212f, 12f);

            Image elementCard = TacticalUiTheme.CreatePanel(
                "SpecialElementCard",
                topRow,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.50f),
                1.5f);
            _specialElementCardText = TacticalUiTheme.CreateText(
                "SpecialElementText",
                elementCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_specialElementCardText.rectTransform, 16f, 14f);
            _specialElementCardText.lineSpacing = 6f;
            AttachKeywordLinkHoverRelay(_specialElementCardText);

            Image passiveCard = TacticalUiTheme.CreatePanel(
                "SpecialPassiveCard",
                topRow,
                DeepCardBg,
                new Color(AmberAccent.r, AmberAccent.g, AmberAccent.b, 0.50f),
                1.5f);
            _specialPassiveCardText = TacticalUiTheme.CreateText(
                "SpecialPassiveText",
                passiveCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_specialPassiveCardText.rectTransform, 16f, 14f);
            _specialPassiveCardText.lineSpacing = 6f;
            AttachKeywordLinkHoverRelay(_specialPassiveCardText);

            // 下半区：5 项核心概念词条速查卡（全部接入悬停解释）
            Image glossaryPanel = TacticalUiTheme.CreatePanel(
                "CoreConceptGlossaryPanel",
                panelGo.transform,
                DeepCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement glossaryLe = glossaryPanel.gameObject.AddComponent<LayoutElement>();
            glossaryLe.flexibleHeight = 1f;
            glossaryLe.minHeight = 320f;

            VerticalLayoutGroup glossaryVlg = glossaryPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            glossaryVlg.padding = new RectOffset(16, 16, 12, 14);
            glossaryVlg.spacing = 8f;
            glossaryVlg.childControlWidth = true;
            glossaryVlg.childControlHeight = true;
            glossaryVlg.childForceExpandWidth = true;
            glossaryVlg.childForceExpandHeight = false;

            TextMeshProUGUI glossaryHeader = TacticalUiTheme.CreateText(
                "GlossaryHeader",
                glossaryPanel.transform,
                fontSource,
                17f,
                CyanAccent,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            glossaryHeader.text = "> 星阵核心概念速查（悬停词条查看完整规则）";
            LayoutElement headerLe = glossaryHeader.gameObject.AddComponent<LayoutElement>();
            headerLe.minHeight = 26f;
            headerLe.preferredHeight = 26f;

            for (int i = 0; i < CoreConceptKeywordTokens.Length; i++)
            {
                string token = CoreConceptKeywordTokens[i];
                string shortDesc = ResolveConceptShortSummary(token);

                Image rowCard = TacticalUiTheme.CreatePanel(
                    $"ConceptCard_{i}",
                    glossaryPanel.transform,
                    ElevatedCardBg,
                    new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.30f),
                    1f);
                LayoutElement rowLe = rowCard.gameObject.AddComponent<LayoutElement>();
                rowLe.minHeight = 56f;
                rowLe.flexibleHeight = 1f;

                TextMeshProUGUI conceptTmp = TacticalUiTheme.CreateText(
                    "ConceptText",
                    rowCard.transform,
                    fontSource,
                    16f,
                    TacticalUiTheme.TextPrimary,
                    TextAlignmentOptions.MidlineLeft,
                    richText: true,
                    wrap: true);
                StretchRect(conceptTmp.rectTransform, 14f, 6f);
                conceptTmp.lineSpacing = 3f;
                conceptTmp.text = FormatKeywordRichText($"{token}  {shortDesc}", _keywordParser);
                AttachKeywordLinkHoverRelay(conceptTmp);
            }

            panelGo.SetActive(false);
        }

        private void BuildDossierTab(RectTransform leftPanel, TMP_Text fontSource)
        {
            var panelGo = new GameObject("DossierPanelRoot", typeof(RectTransform), typeof(VerticalLayoutGroup));
            panelGo.transform.SetParent(leftPanel, false);
            _dossierPanelRoot = panelGo;
            ConfigureMainContentRect(panelGo.GetComponent<RectTransform>());

            VerticalLayoutGroup vlg = panelGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 14f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // 顶部序列编号卡
            Image headerCard = TacticalUiTheme.CreatePanel(
                "DossierHeaderCard",
                panelGo.transform,
                DeepCardBg,
                new Color(CyanAccent.r, CyanAccent.g, CyanAccent.b, 0.55f),
                1.5f);
            LayoutElement headerLe = headerCard.gameObject.AddComponent<LayoutElement>();
            headerLe.minHeight = 112f;
            headerLe.preferredHeight = 112f;

            _dossierHeaderText = TacticalUiTheme.CreateText(
                "DossierHeaderText",
                headerCard.transform,
                fontSource,
                22f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.MidlineLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierHeaderText.rectTransform, 20f, 12f);
            _dossierHeaderText.lineSpacing = 6f;

            // 中部观测元数据卡
            Image metaCard = TacticalUiTheme.CreatePanel(
                "DossierMetaCard",
                panelGo.transform,
                ElevatedCardBg,
                TacticalUiTheme.SlateBorder,
                1.5f);
            LayoutElement metaLe = metaCard.gameObject.AddComponent<LayoutElement>();
            metaLe.minHeight = 156f;
            metaLe.preferredHeight = 164f;

            _dossierMetaText = TacticalUiTheme.CreateText(
                "DossierMetaText",
                metaCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierMetaText.rectTransform, 20f, 16f);
            _dossierMetaText.lineSpacing = 8f;
            AttachKeywordLinkHoverRelay(_dossierMetaText);

            // 底部背景档案占位卡（对齐世界观冷峻科幻风格）
            Image archiveCard = TacticalUiTheme.CreatePanel(
                "DossierArchiveCard",
                panelGo.transform,
                DeepCardBg,
                new Color(AmberAccent.r, AmberAccent.g, AmberAccent.b, 0.40f),
                1.5f);
            TacticalUiTheme.EnsureGridBackdropLayer(archiveCard.transform, 0.30f);
            LayoutElement archiveLe = archiveCard.gameObject.AddComponent<LayoutElement>();
            archiveLe.flexibleHeight = 1f;
            archiveLe.minHeight = 240f;

            _dossierArchiveBodyText = TacticalUiTheme.CreateText(
                "DossierArchiveBodyText",
                archiveCard.transform,
                fontSource,
                18f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.TopLeft,
                richText: true,
                wrap: true);
            StretchRect(_dossierArchiveBodyText.rectTransform, 20f, 18f);
            _dossierArchiveBodyText.lineSpacing = 8f;
            AttachKeywordLinkHoverRelay(_dossierArchiveBodyText);

            panelGo.SetActive(false);
        }

        private void BuildVerticalTabBar(RectTransform leftPanel, TMP_Text fontSource)
        {
            var barGo = new GameObject("VerticalDetailTabBar", typeof(RectTransform), typeof(VerticalLayoutGroup));
            barGo.transform.SetParent(leftPanel, false);
            RectTransform barRect = barGo.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(1f, 0f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(1f, 0.5f);
            barRect.offsetMin = new Vector2(-124f, 152f);
            barRect.offsetMax = new Vector2(-20f, -138f);

            VerticalLayoutGroup vlg = barGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = true;

            _verticalTabs.Clear();
            CreateVerticalTabButton(barGo.transform, fontSource, DetailTabKind.Info, "信息");
            CreateVerticalTabButton(barGo.transform, fontSource, DetailTabKind.BaseStats, "基础\n属性");
            CreateVerticalTabButton(barGo.transform, fontSource, DetailTabKind.SpecialStats, "特殊\n属性");
            CreateVerticalTabButton(barGo.transform, fontSource, DetailTabKind.Dossier, "资讯");
        }

        private void CreateVerticalTabButton(
            Transform parent,
            TMP_Text fontSource,
            DetailTabKind kind,
            string label)
        {
            var btnGo = new GameObject($"Tab_{kind}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            btnGo.transform.SetParent(parent, false);

            Image bg = btnGo.GetComponent<Image>();
            bg.color = TacticalUiTheme.InsetBg;

            Outline border = btnGo.GetComponent<Outline>();
            border.effectColor = TacticalUiTheme.SlateBorder;
            border.effectDistance = new Vector2(1.5f, -1.5f);

            var stripeGo = new GameObject("ActiveStripe", typeof(RectTransform), typeof(Image));
            stripeGo.transform.SetParent(btnGo.transform, false);
            RectTransform stripeRect = stripeGo.GetComponent<RectTransform>();
            stripeRect.anchorMin = new Vector2(0f, 0f);
            stripeRect.anchorMax = new Vector2(0f, 1f);
            stripeRect.pivot = new Vector2(0f, 0.5f);
            stripeRect.offsetMin = Vector2.zero;
            stripeRect.offsetMax = new Vector2(5f, 0f);
            Image stripeImg = stripeGo.GetComponent<Image>();
            stripeImg.color = CyanAccent;
            stripeImg.raycastTarget = false;

            TextMeshProUGUI labelTmp = TacticalUiTheme.CreateText(
                "Label",
                btnGo.transform,
                fontSource,
                20f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: true);
            StretchRect(labelTmp.rectTransform, 8f, 6f);
            labelTmp.text = label;

            Button btn = btnGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            DetailTabKind capturedKind = kind;
            btn.onClick.AddListener(() => SelectDetailTab(capturedKind));
            SfxController.AttachButtonSfx(btn);

            _verticalTabs.Add(new VerticalTabButtonBinding
            {
                Kind = kind,
                Button = btn,
                Background = bg,
                Border = border,
                AccentStripe = stripeImg,
                LabelText = labelTmp
            });
        }

        private void RefreshVerticalTabVisuals()
        {
            for (int i = 0; i < _verticalTabs.Count; i++)
            {
                VerticalTabButtonBinding tab = _verticalTabs[i];
                if (tab == null)
                {
                    continue;
                }

                bool active = tab.Kind == _currentDetailTab;
                if (tab.Background != null)
                {
                    tab.Background.color = active ? TacticalUiTheme.CardSelectedBg : TacticalUiTheme.InsetBg;
                }

                if (tab.Border != null)
                {
                    tab.Border.effectColor = active ? CyanAccent : TacticalUiTheme.SlateBorder;
                }

                if (tab.AccentStripe != null)
                {
                    tab.AccentStripe.gameObject.SetActive(active);
                }

                if (tab.LabelText != null)
                {
                    tab.LabelText.color = active ? TacticalUiTheme.TextPrimary : TacticalUiTheme.TextMuted;
                }
            }
        }

        private void EnhanceSkillSlotsVisuals()
        {
            if (_skillSlotsEnhanced)
            {
                return;
            }

            if (basicAttackSlot == null && passiveSlot == null && ultimateSlot == null)
            {
                return;
            }

            _skillSlotsEnhanced = true;
            TMP_Text fontSource = ResolveFontSource();

            ApplySkillSlotVisualChrome(
                basicAttackSlot,
                fontSource,
                "普攻 // ATK",
                CyanAccent,
                DeepCardBg,
                borderThickness: 1.5f);

            ApplySkillSlotVisualChrome(
                passiveSlot,
                fontSource,
                "被动 // PSV",
                HpBarColor,
                DeepCardBg,
                borderThickness: 1.5f);

            ApplySkillSlotVisualChrome(
                ultimateSlot,
                fontSource,
                "终极 // ULT",
                AmberAccent,
                new Color(0.118f, 0.086f, 0.047f, 0.96f),
                borderThickness: 2.2f);

            if (ultimateSlot != null)
            {
                _ultimateSlotCostBadgeText = TacticalUiTheme.CreateText(
                    "UltimateStarLawTag",
                    ultimateSlot,
                    fontSource,
                    14f,
                    AmberAccent,
                    TextAlignmentOptions.Right,
                    richText: true,
                    wrap: false);
                RectTransform costRect = _ultimateSlotCostBadgeText.rectTransform;
                costRect.anchorMin = new Vector2(0.5f, 1f);
                costRect.anchorMax = new Vector2(1f, 1f);
                costRect.offsetMin = new Vector2(0f, -28f);
                costRect.offsetMax = new Vector2(-12f, -6f);
                _ultimateSlotCostBadgeText.raycastTarget = false;
            }
        }

        private static void ApplySkillSlotVisualChrome(
            RectTransform slotRect,
            TMP_Text fontSource,
            string cornerBadge,
            Color accentColor,
            Color fillColor,
            float borderThickness)
        {
            if (slotRect == null)
            {
                return;
            }

            Image bg = slotRect.GetComponent<Image>();
            if (bg != null)
            {
                bg.color = fillColor;
                bg.raycastTarget = true;
            }

            Outline outline = slotRect.GetComponent<Outline>();
            if (outline == null)
            {
                outline = slotRect.gameObject.AddComponent<Outline>();
            }

            outline.effectColor = new Color(accentColor.r, accentColor.g, accentColor.b, 0.78f);
            outline.effectDistance = new Vector2(borderThickness, -borderThickness);

            Transform existingBar = slotRect.Find("SkillSlotTopAccent");
            if (existingBar == null)
            {
                var barGo = new GameObject("SkillSlotTopAccent", typeof(RectTransform), typeof(Image));
                barGo.transform.SetParent(slotRect, false);
                RectTransform barRect = barGo.GetComponent<RectTransform>();
                barRect.anchorMin = new Vector2(0f, 1f);
                barRect.anchorMax = new Vector2(1f, 1f);
                barRect.pivot = new Vector2(0.5f, 1f);
                barRect.offsetMin = new Vector2(0f, -4f);
                barRect.offsetMax = Vector2.zero;
                Image barImg = barGo.GetComponent<Image>();
                barImg.color = accentColor;
                barImg.raycastTarget = false;
            }

            Transform existingBadge = slotRect.Find("SkillSlotCornerBadge");
            if (existingBadge == null)
            {
                TextMeshProUGUI badge = TacticalUiTheme.CreateText(
                    "SkillSlotCornerBadge",
                    slotRect,
                    fontSource,
                    14f,
                    accentColor,
                    TextAlignmentOptions.Left,
                    richText: false,
                    wrap: false);
                RectTransform badgeRect = badge.rectTransform;
                badgeRect.anchorMin = new Vector2(0f, 1f);
                badgeRect.anchorMax = new Vector2(0.65f, 1f);
                badgeRect.offsetMin = new Vector2(12f, -28f);
                badgeRect.offsetMax = new Vector2(0f, -6f);
                badge.text = cornerBadge;
                badge.raycastTarget = false;
            }
        }

        private void ConfigurePassiveSlotMinimalDisplay()
        {
            if (passiveSlotLabel == null)
            {
                return;
            }

            bool hidSiblingHeader = false;
            if (passiveSlot != null)
            {
                TMP_Text[] childTexts = passiveSlot.GetComponentsInChildren<TMP_Text>(true);
                for (int i = 0; i < childTexts.Length; i++)
                {
                    TMP_Text childText = childTexts[i];
                    if (childText == null || childText == passiveSlotLabel)
                    {
                        continue;
                    }

                    childText.gameObject.SetActive(false);
                    hidSiblingHeader = true;
                }
            }

            if (hidSiblingHeader)
            {
                RectTransform labelRect = passiveSlotLabel.rectTransform;
                labelRect.anchorMin = Vector2.zero;
                labelRect.anchorMax = Vector2.one;
                labelRect.anchoredPosition = Vector2.zero;
                labelRect.sizeDelta = new Vector2(-16f, -16f);
                passiveSlotLabel.alignment = TextAlignmentOptions.Center;
            }

            passiveSlotLabel.text = PassiveSlotSimpleLabel;
        }

        private void BindSkillHoverSlot(RectTransform slotRect, TMP_Text fallbackLabel, SkillSlotKind kind)
        {
            RectTransform targetRect = slotRect != null
                ? slotRect
                : (fallbackLabel != null ? fallbackLabel.rectTransform : null);

            if (targetRect == null)
            {
                return;
            }

            EnsureRaycastableSlot(targetRect, fallbackLabel);

            SkillSlotHoverRelay relay = targetRect.GetComponent<SkillSlotHoverRelay>();
            if (relay == null)
            {
                relay = targetRect.gameObject.AddComponent<SkillSlotHoverRelay>();
            }

            relay.Bind(kind, HandleSkillSlotPointerEnter, HandleSkillSlotPointerExit);
        }

        private static void EnsureRaycastableSlot(RectTransform slotRect, TMP_Text fallbackLabel)
        {
            Graphic selfGraphic = slotRect.GetComponent<Graphic>();
            if (selfGraphic != null)
            {
                selfGraphic.raycastTarget = true;
                return;
            }

            Graphic[] childGraphics = slotRect.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < childGraphics.Length; i++)
            {
                if (childGraphics[i] != null && childGraphics[i].raycastTarget)
                {
                    return;
                }
            }

            if (fallbackLabel != null)
            {
                fallbackLabel.raycastTarget = true;
            }
        }

        private void ConfigureRosterGridLayout()
        {
            if (rosterGridLayout == null && rosterContentRoot != null)
            {
                rosterGridLayout = rosterContentRoot.GetComponent<GridLayoutGroup>();
            }

            if (rosterGridLayout != null)
            {
                rosterGridLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                rosterGridLayout.constraintCount = Mathf.Max(1, rosterColumnCount);
            }
        }

        private static void StretchRect(RectTransform rect, float padX, float padY)
        {
            if (rect == null)
            {
                return;
            }

            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(padX, padY);
            rect.offsetMax = new Vector2(-padX, -padY);
        }
    }
}
