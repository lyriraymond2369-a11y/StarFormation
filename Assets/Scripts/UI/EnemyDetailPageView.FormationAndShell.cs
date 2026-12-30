using System;
using System.Collections.Generic;
using StarGrid.Core;
using StarGrid.Core.Character;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace StarGrid.UI
{
    public sealed partial class EnemyDetailPageView
    {
        private void BuildLayout()
        {
            RectTransform rootRect = TacticalUiTheme.EnsureFullScreenTacticalRoot(gameObject, addGridBackdrop: true);
            Image rootBg = GetComponent<Image>();
            if (rootBg != null)
            {
                rootBg.color = new Color(0.031f, 0.051f, 0.094f, 0.98f);
            }

            // 1. 顶部标题栏（88px 高，左关卡名 + 右上角关闭按钮）
            BuildHeaderBar(rootRect);

            // 2. 主内容容器（扣除顶部栏与四周留白）
            var bodyGo = new GameObject("EnemyDetailBody", typeof(RectTransform));
            bodyGo.transform.SetParent(rootRect, false);
            RectTransform bodyRect = bodyGo.GetComponent<RectTransform>();
            bodyRect.anchorMin = Vector2.zero;
            bodyRect.anchorMax = Vector2.one;
            bodyRect.offsetMin = new Vector2(28f, 24f);
            bodyRect.offsetMax = new Vector2(-28f, -(TacticalUiTheme.TopBarHeight + 20f));

            // 3. 左侧区域（38.5% 宽）：敌方 3x3 九宫格阵法面板
            Image leftPanel = TacticalUiTheme.CreatePanel(
                "LeftEnemyFormationPanel",
                bodyRect,
                DeepBlueBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.45f),
                1.5f);
            RectTransform leftRect = leftPanel.rectTransform;
            leftRect.anchorMin = new Vector2(0f, 0f);
            leftRect.anchorMax = new Vector2(0.385f, 1f);
            leftRect.offsetMin = Vector2.zero;
            leftRect.offsetMax = new Vector2(-12f, 0f);
            BuildLeftFormationPanel(leftRect);

            // 4. 右侧区域（61.5% 宽）：模块化敌人详情框
            Image rightPanel = TacticalUiTheme.CreatePanel(
                "RightEnemyDetailPanel",
                bodyRect,
                DeepBlueBg,
                new Color(EnemyCrimsonAccent.r, EnemyCrimsonAccent.g, EnemyCrimsonAccent.b, 0.40f),
                1.5f);
            RectTransform rightRect = rightPanel.rectTransform;
            rightRect.anchorMin = new Vector2(0.385f, 0f);
            rightRect.anchorMax = new Vector2(1f, 1f);
            rightRect.offsetMin = new Vector2(12f, 0f);
            rightRect.offsetMax = Vector2.zero;
            BuildRightDetailPanel(rightRect);
        }

        private void BuildHeaderBar(RectTransform rootRect)
        {
            var headerGo = new GameObject("HeaderBar", typeof(RectTransform), typeof(Image));
            headerGo.transform.SetParent(rootRect, false);
            RectTransform headerRect = headerGo.GetComponent<RectTransform>();
            headerRect.anchorMin = new Vector2(0f, 1f);
            headerRect.anchorMax = new Vector2(1f, 1f);
            headerRect.pivot = new Vector2(0.5f, 1f);
            headerRect.anchoredPosition = Vector2.zero;
            headerRect.sizeDelta = new Vector2(0f, TacticalUiTheme.TopBarHeight);
            headerGo.GetComponent<Image>().color = TacticalUiTheme.TopBarBg;

            // 底部分割线（敌方红橙发光线）
            var dividerGo = new GameObject("HeaderBottomLine", typeof(RectTransform), typeof(Image));
            dividerGo.transform.SetParent(headerGo.transform, false);
            RectTransform dRect = dividerGo.GetComponent<RectTransform>();
            dRect.anchorMin = new Vector2(0f, 0f);
            dRect.anchorMax = new Vector2(1f, 0f);
            dRect.pivot = new Vector2(0.5f, 0f);
            dRect.anchoredPosition = Vector2.zero;
            dRect.sizeDelta = new Vector2(0f, 2f);
            Image dImg = dividerGo.GetComponent<Image>();
            dImg.color = new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.70f);
            dImg.raycastTarget = false;

            _headerTitleText = TacticalUiTheme.CreateText(
                "HeaderTitleText",
                headerGo.transform,
                fontSourceText,
                30f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform titleRect = _headerTitleText.rectTransform;
            titleRect.anchorMin = new Vector2(0f, 0.5f);
            titleRect.anchorMax = new Vector2(0.75f, 1f);
            titleRect.offsetMin = new Vector2(36f, 0f);
            titleRect.offsetMax = new Vector2(-16f, -10f);
            _headerTitleText.text = "> 敌方星阵详情";

            _headerSubText = TacticalUiTheme.CreateText(
                "HeaderSubText",
                headerGo.transform,
                fontSourceText,
                17f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform subRect = _headerSubText.rectTransform;
            subRect.anchorMin = new Vector2(0f, 0f);
            subRect.anchorMax = new Vector2(0.75f, 0.5f);
            subRect.offsetMin = new Vector2(36f, 10f);
            subRect.offsetMax = new Vector2(-16f, 0f);
            _headerSubText.text = "ENEMY FORMATION INTEL";

            _closeButton = TacticalUiTheme.CreateStyledButton(
                "Btn_CloseEnemyDetail",
                headerGo.transform,
                fontSourceText,
                "关闭",
                21f,
                new Color(0.247f, 0.086f, 0.114f, 0.96f),
                EnemyCrimsonAccent,
                new Vector2(128f, 48f),
                out _,
                1.8f);
            RectTransform closeRect = _closeButton.GetComponent<RectTransform>();
            closeRect.anchorMin = new Vector2(1f, 0.5f);
            closeRect.anchorMax = new Vector2(1f, 0.5f);
            closeRect.pivot = new Vector2(1f, 0.5f);
            closeRect.anchoredPosition = new Vector2(-28f, 0f);
            _closeButton.onClick.AddListener(HandleCloseClicked);
        }

        private void BuildLeftFormationPanel(RectTransform leftPanel)
        {
            // 顶部标题条
            var topHeader = new GameObject("FormationHeader", typeof(RectTransform), typeof(Image));
            topHeader.transform.SetParent(leftPanel, false);
            RectTransform topRect = topHeader.GetComponent<RectTransform>();
            topRect.anchorMin = new Vector2(0f, 1f);
            topRect.anchorMax = new Vector2(1f, 1f);
            topRect.pivot = new Vector2(0.5f, 1f);
            topRect.offsetMin = new Vector2(18f, -86f);
            topRect.offsetMax = new Vector2(-18f, -16f);
            topHeader.GetComponent<Image>().color = ElevatedCardBg;

            Outline headerOutline = topHeader.AddComponent<Outline>();
            headerOutline.effectColor = new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.45f);
            headerOutline.effectDistance = new Vector2(1.2f, -1.2f);

            TextMeshProUGUI panelTitle = TacticalUiTheme.CreateText(
                "FormationTitle",
                topHeader.transform,
                fontSourceText,
                22f,
                EnemyAmberAccent,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform ptRect = panelTitle.rectTransform;
            ptRect.anchorMin = new Vector2(0f, 0.5f);
            ptRect.anchorMax = new Vector2(1f, 1f);
            ptRect.offsetMin = new Vector2(16f, 0f);
            ptRect.offsetMax = new Vector2(-16f, -6f);
            panelTitle.text = "<b>> 敌方 3×3 阵法编组</b>";

            _formationSummaryText = TacticalUiTheme.CreateText(
                "FormationSummary",
                topHeader.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: false,
                wrap: false);
            RectTransform psRect = _formationSummaryText.rectTransform;
            psRect.anchorMin = new Vector2(0f, 0f);
            psRect.anchorMax = new Vector2(1f, 0.5f);
            psRect.offsetMin = new Vector2(16f, 6f);
            psRect.offsetMax = new Vector2(-16f, 0f);
            _formationSummaryText.text = "前排 1-3 · 中排 4-6 · 后排 7-9";

            // 列标题栏（列主序：敌方左侧为前排 1-3，中间中排 4-6，右侧后排 7-9）
            var colHeaderRow = new GameObject("ColumnHeaderRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            colHeaderRow.transform.SetParent(leftPanel, false);
            RectTransform chrRect = colHeaderRow.GetComponent<RectTransform>();
            chrRect.anchorMin = new Vector2(0f, 1f);
            chrRect.anchorMax = new Vector2(1f, 1f);
            chrRect.pivot = new Vector2(0.5f, 1f);
            chrRect.offsetMin = new Vector2(18f, -128f);
            chrRect.offsetMax = new Vector2(-18f, -96f);

            HorizontalLayoutGroup chrLayout = colHeaderRow.GetComponent<HorizontalLayoutGroup>();
            chrLayout.spacing = 12f;
            chrLayout.childControlWidth = true;
            chrLayout.childControlHeight = true;
            chrLayout.childForceExpandWidth = true;
            chrLayout.childForceExpandHeight = true;

            string[] columnTitles = { "前排 (1-3)", "中排 (4-6)", "后排 (7-9)" };
            Color[] columnColors = { EnemyCrimsonAccent, EnemyOrangeAccent, EnemyAmberAccent };
            for (int col = 0; col < 3; col++)
            {
                Image badge = TacticalUiTheme.CreatePanel(
                    $"ColBadge_{col}",
                    colHeaderRow.transform,
                    TacticalUiTheme.InsetBg,
                    new Color(columnColors[col].r, columnColors[col].g, columnColors[col].b, 0.50f),
                    1f);
                TextMeshProUGUI colTxt = TacticalUiTheme.CreateText(
                    "Label",
                    badge.transform,
                    fontSourceText,
                    16f,
                    columnColors[col],
                    TextAlignmentOptions.Center,
                    richText: false,
                    wrap: false);
                StretchRect(colTxt.rectTransform, 4f, 2f);
                colTxt.text = columnTitles[col];
            }

            // 3x3 网格容器（严格使用 3 列垂直堆叠，按敌方列主序：第 0 列 1/2/3、第 1 列 4/5/6、第 2 列 7/8/9）
            var gridContainer = new GameObject("EnemyFormationGrid_3x3", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            gridContainer.transform.SetParent(leftPanel, false);
            RectTransform gridRect = gridContainer.GetComponent<RectTransform>();
            gridRect.anchorMin = Vector2.zero;
            gridRect.anchorMax = Vector2.one;
            gridRect.offsetMin = new Vector2(18f, 68f);
            gridRect.offsetMax = new Vector2(-18f, -138f);

            HorizontalLayoutGroup colsLayout = gridContainer.GetComponent<HorizontalLayoutGroup>();
            colsLayout.spacing = 12f;
            colsLayout.childControlWidth = true;
            colsLayout.childControlHeight = true;
            colsLayout.childForceExpandWidth = true;
            colsLayout.childForceExpandHeight = true;

            _gridCells.Clear();
            for (int col = 0; col < 3; col++)
            {
                var colGo = new GameObject($"Column_{col}", typeof(RectTransform), typeof(VerticalLayoutGroup));
                colGo.transform.SetParent(gridContainer.transform, false);
                VerticalLayoutGroup colVlg = colGo.GetComponent<VerticalLayoutGroup>();
                colVlg.spacing = 12f;
                colVlg.childControlWidth = true;
                colVlg.childControlHeight = true;
                colVlg.childForceExpandWidth = true;
                colVlg.childForceExpandHeight = true;

                for (int row = 0; row < 3; row++)
                {
                    int slotIndex = (col * 3) + row + 1; // 列主序：1,2,3 | 4,5,6 | 7,8,9
                    GridCellBinding cell = CreateFormationGridCell(colGo.transform, slotIndex);
                    _gridCells[slotIndex] = cell;
                }
            }

            // 底部提示栏
            Image footerHint = TacticalUiTheme.CreatePanel(
                "FormationFooterHint",
                leftPanel,
                TacticalUiTheme.InsetBg,
                TacticalUiTheme.SlateBorder,
                1f);
            RectTransform fhRect = footerHint.rectTransform;
            fhRect.anchorMin = new Vector2(0f, 0f);
            fhRect.anchorMax = new Vector2(1f, 0f);
            fhRect.pivot = new Vector2(0.5f, 0f);
            fhRect.offsetMin = new Vector2(18f, 16f);
            fhRect.offsetMax = new Vector2(-18f, 56f);

            TextMeshProUGUI hintTxt = TacticalUiTheme.CreateText(
                "HintText",
                footerHint.transform,
                fontSourceText,
                15f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: false);
            StretchRect(hintTxt.rectTransform, 10f, 4f);
            hintTxt.text = "点击任意在阵敌方格位，右侧即时切换该目标详细情报";
        }

        private GridCellBinding CreateFormationGridCell(Transform parent, int slotIndex)
        {
            var cellGo = new GameObject($"EnemySlot_{slotIndex}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            cellGo.transform.SetParent(parent, false);

            Image bg = cellGo.GetComponent<Image>();
            bg.color = EnemyEmptyFill;

            Outline border = cellGo.GetComponent<Outline>();
            border.effectColor = EnemyEmptyBorder;
            border.effectDistance = new Vector2(1.5f, -1.5f);

            Button btn = cellGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            int capturedSlot = slotIndex;
            btn.onClick.AddListener(() => HandleGridCellClicked(capturedSlot));
            SfxController.AttachButtonSfx(btn);

            // 顶部高亮细条
            var accentGo = new GameObject("TopAccent", typeof(RectTransform), typeof(Image));
            accentGo.transform.SetParent(cellGo.transform, false);
            RectTransform accentRect = accentGo.GetComponent<RectTransform>();
            accentRect.anchorMin = new Vector2(0f, 1f);
            accentRect.anchorMax = new Vector2(1f, 1f);
            accentRect.pivot = new Vector2(0.5f, 1f);
            accentRect.offsetMin = new Vector2(0f, -4f);
            accentRect.offsetMax = Vector2.zero;
            Image accentImg = accentGo.GetComponent<Image>();
            accentImg.color = EnemyEmptyBorder;
            accentImg.raycastTarget = false;

            // 可选立绘背景图（淡化叠加，无图时隐藏）
            var portraitGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
            portraitGo.transform.SetParent(cellGo.transform, false);
            RectTransform pRect = portraitGo.GetComponent<RectTransform>();
            pRect.anchorMin = new Vector2(0.08f, 0.24f);
            pRect.anchorMax = new Vector2(0.92f, 0.84f);
            pRect.offsetMin = Vector2.zero;
            pRect.offsetMax = Vector2.zero;
            Image portraitImg = portraitGo.GetComponent<Image>();
            portraitImg.preserveAspect = true;
            portraitImg.color = new Color(1f, 1f, 1f, 0.28f);
            portraitImg.raycastTarget = false;
            portraitGo.SetActive(false);

            // 左上角槽位号 + 星级/Boss 徽标
            TextMeshProUGUI slotTag = TacticalUiTheme.CreateText(
                "SlotTag",
                cellGo.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextMuted,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform stRect = slotTag.rectTransform;
            stRect.anchorMin = new Vector2(0f, 0.78f);
            stRect.anchorMax = new Vector2(1f, 1f);
            stRect.offsetMin = new Vector2(10f, 0f);
            stRect.offsetMax = new Vector2(-10f, -8f);

            // 中部敌人名称
            TextMeshProUGUI nameTxt = TacticalUiTheme.CreateText(
                "EnemyName",
                cellGo.transform,
                fontSourceText,
                20f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: true);
            RectTransform nRect = nameTxt.rectTransform;
            nRect.anchorMin = new Vector2(0f, 0.44f);
            nRect.anchorMax = new Vector2(1f, 0.80f);
            nRect.offsetMin = new Vector2(8f, 0f);
            nRect.offsetMax = new Vector2(-8f, 0f);
            nameTxt.enableAutoSizing = true;
            nameTxt.fontSizeMin = 14f;
            nameTxt.fontSizeMax = 20f;

            // 职业 + 元素标签
            TextMeshProUGUI metaTxt = TacticalUiTheme.CreateText(
                "EnemyMeta",
                cellGo.transform,
                fontSourceText,
                14f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            RectTransform mRect = metaTxt.rectTransform;
            mRect.anchorMin = new Vector2(0f, 0.25f);
            mRect.anchorMax = new Vector2(1f, 0.46f);
            mRect.offsetMin = new Vector2(6f, 0f);
            mRect.offsetMax = new Vector2(-6f, 0f);

            // 底部 HP 文本 + 血条
            TextMeshProUGUI hpTxt = TacticalUiTheme.CreateText(
                "EnemyHp",
                cellGo.transform,
                fontSourceText,
                14f,
                EnemyCrimsonAccent,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: false);
            RectTransform hRect = hpTxt.rectTransform;
            hRect.anchorMin = new Vector2(0f, 0.11f);
            hRect.anchorMax = new Vector2(1f, 0.26f);
            hRect.offsetMin = new Vector2(6f, 0f);
            hRect.offsetMax = new Vector2(-6f, 0f);

            var hpBarGo = new GameObject("HpBarTrack", typeof(RectTransform), typeof(Image));
            hpBarGo.transform.SetParent(cellGo.transform, false);
            RectTransform trackRect = hpBarGo.GetComponent<RectTransform>();
            trackRect.anchorMin = new Vector2(0f, 0f);
            trackRect.anchorMax = new Vector2(1f, 0f);
            trackRect.pivot = new Vector2(0.5f, 0f);
            trackRect.offsetMin = new Vector2(10f, 10f);
            trackRect.offsetMax = new Vector2(-10f, 18f);
            Image trackImg = hpBarGo.GetComponent<Image>();
            trackImg.color = BarTrackBg;
            trackImg.raycastTarget = false;

            var hpFillGo = new GameObject("HpBarFill", typeof(RectTransform), typeof(Image));
            hpFillGo.transform.SetParent(hpBarGo.transform, false);
            RectTransform fillRect = hpFillGo.GetComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            Image fillImg = hpFillGo.GetComponent<Image>();
            fillImg.color = HpBarColor;
            fillImg.raycastTarget = false;

            return new GridCellBinding
            {
                SlotIndex = slotIndex,
                Button = btn,
                Background = bg,
                Border = border,
                AccentBar = accentImg,
                PortraitImage = portraitImg,
                SlotTagText = slotTag,
                NameText = nameTxt,
                MetaText = metaTxt,
                HpText = hpTxt,
                HpBarFill = fillRect,
                HpBarRoot = hpBarGo
            };
        }

        private void BuildRightDetailPanel(RectTransform rightPanel)
        {
            // 1. 顶部核心指标条
            BuildTopMetricsBar(rightPanel);

            // 2. 中部 4 页签内容区（右侧预留 118px 给竖向 Tab 栏，底部预留 150px 给 3 技能槽）
            BuildInfoTab(rightPanel);
            BuildBaseStatsTab(rightPanel);
            BuildSpecialStatsTab(rightPanel);
            BuildDossierTab(rightPanel);

            // 3. 右侧竖向 4 格 Tab 导航栏
            BuildVerticalTabBar(rightPanel);

            // 4. 底部突出技能槽栏（普攻 / 被动 / 大招）
            BuildBottomSkillSlotsBar(rightPanel);
        }

        private void BuildTopMetricsBar(RectTransform rightPanel)
        {
            Image barPanel = TacticalUiTheme.CreatePanel(
                "TopCoreMetricsBar",
                rightPanel,
                ElevatedCardBg,
                new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.55f),
                1.5f);
            RectTransform barRect = barPanel.rectTransform;
            barRect.anchorMin = new Vector2(0f, 1f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(0.5f, 1f);
            barRect.offsetMin = new Vector2(20f, -124f);
            barRect.offsetMax = new Vector2(-20f, -16f);

            // 左侧敌方红橙发光饰条
            var stripeGo = new GameObject("LeftAccentStripe", typeof(RectTransform), typeof(Image));
            stripeGo.transform.SetParent(barPanel.transform, false);
            RectTransform sRect = stripeGo.GetComponent<RectTransform>();
            sRect.anchorMin = new Vector2(0f, 0f);
            sRect.anchorMax = new Vector2(0f, 1f);
            sRect.pivot = new Vector2(0f, 0.5f);
            sRect.offsetMin = Vector2.zero;
            sRect.offsetMax = new Vector2(6f, 0f);
            Image sImg = stripeGo.GetComponent<Image>();
            sImg.color = EnemyOrangeAccent;
            sImg.raycastTarget = false;

            // 敌人名称
            _topEnemyNameText = TacticalUiTheme.CreateText(
                "TopEnemyName",
                barPanel.transform,
                fontSourceText,
                30f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform nameRect = _topEnemyNameText.rectTransform;
            nameRect.anchorMin = new Vector2(0f, 0.5f);
            nameRect.anchorMax = new Vector2(0.64f, 1f);
            nameRect.offsetMin = new Vector2(22f, 2f);
            nameRect.offsetMax = new Vector2(-8f, -10f);
            _topEnemyNameText.enableAutoSizing = true;
            _topEnemyNameText.fontSizeMin = 20f;
            _topEnemyNameText.fontSizeMax = 30f;
            _topEnemyNameText.overflowMode = TextOverflowModes.Ellipsis;

            // 职业 / 元素 / 星级徽章行
            _topMetaBadgesText = TacticalUiTheme.CreateText(
                "TopMetaBadges",
                barPanel.transform,
                fontSourceText,
                18f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Left,
                richText: true,
                wrap: false);
            RectTransform metaRect = _topMetaBadgesText.rectTransform;
            metaRect.anchorMin = new Vector2(0f, 0f);
            metaRect.anchorMax = new Vector2(0.64f, 0.5f);
            metaRect.offsetMin = new Vector2(22f, 10f);
            metaRect.offsetMax = new Vector2(-8f, -2f);
            _topMetaBadgesText.enableAutoSizing = true;
            _topMetaBadgesText.fontSizeMin = 13f;
            _topMetaBadgesText.fontSizeMax = 18f;

            // 右侧醒目【星律】上限徽章（接入 <link> 悬停弹窗）
            Image starLawBadge = TacticalUiTheme.CreatePanel(
                "TopStarLawBadge",
                barPanel.transform,
                new Color(0.165f, 0.106f, 0.047f, 0.96f),
                EnemyAmberAccent,
                1.8f);
            RectTransform slRect = starLawBadge.rectTransform;
            slRect.anchorMin = new Vector2(0.66f, 0.14f);
            slRect.anchorMax = new Vector2(1f, 0.86f);
            slRect.offsetMin = new Vector2(0f, 0f);
            slRect.offsetMax = new Vector2(-18f, 0f);

            _topStarLawBadgeText = TacticalUiTheme.CreateText(
                "TopStarLawBadgeText",
                starLawBadge.transform,
                fontSourceText,
                20f,
                TacticalUiTheme.TextPrimary,
                TextAlignmentOptions.Center,
                richText: true,
                wrap: true);
            StretchRect(_topStarLawBadgeText.rectTransform, 12f, 6f);
            AttachKeywordLinkHoverRelay(_topStarLawBadgeText);
        }

        private void BuildVerticalTabBar(RectTransform rightPanel)
        {
            var barGo = new GameObject("VerticalDetailTabBar", typeof(RectTransform), typeof(VerticalLayoutGroup));
            barGo.transform.SetParent(rightPanel, false);
            RectTransform barRect = barGo.GetComponent<RectTransform>();
            barRect.anchorMin = new Vector2(1f, 0f);
            barRect.anchorMax = new Vector2(1f, 1f);
            barRect.pivot = new Vector2(1f, 0.5f);
            barRect.offsetMin = new Vector2(-120f, 152f);
            barRect.offsetMax = new Vector2(-20f, -138f);

            VerticalLayoutGroup vlg = barGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = true;

            _verticalTabs.Clear();
            CreateVerticalTabButton(barGo.transform, DetailTab.Info, "信息");
            CreateVerticalTabButton(barGo.transform, DetailTab.BaseStats, "基础\n属性");
            CreateVerticalTabButton(barGo.transform, DetailTab.SpecialStats, "特殊\n属性");
            CreateVerticalTabButton(barGo.transform, DetailTab.Dossier, "资讯");
        }

        private void CreateVerticalTabButton(Transform parent, DetailTab tab, string label)
        {
            var btnGo = new GameObject($"Tab_{tab}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(Outline));
            btnGo.transform.SetParent(parent, false);

            Image bg = btnGo.GetComponent<Image>();
            bg.color = TacticalUiTheme.InsetBg;

            Outline border = btnGo.GetComponent<Outline>();
            border.effectColor = TacticalUiTheme.SlateBorder;
            border.effectDistance = new Vector2(1.5f, -1.5f);

            var stripeGo = new GameObject("ActiveStripe", typeof(RectTransform), typeof(Image));
            stripeGo.transform.SetParent(btnGo.transform, false);
            RectTransform sRect = stripeGo.GetComponent<RectTransform>();
            sRect.anchorMin = new Vector2(0f, 0f);
            sRect.anchorMax = new Vector2(0f, 1f);
            sRect.pivot = new Vector2(0f, 0.5f);
            sRect.offsetMin = Vector2.zero;
            sRect.offsetMax = new Vector2(5f, 0f);
            Image stripeImg = stripeGo.GetComponent<Image>();
            stripeImg.color = EnemyOrangeAccent;
            stripeImg.raycastTarget = false;

            TextMeshProUGUI lbl = TacticalUiTheme.CreateText(
                "Label",
                btnGo.transform,
                fontSourceText,
                19f,
                TacticalUiTheme.TextSecondary,
                TextAlignmentOptions.Center,
                richText: false,
                wrap: true);
            StretchRect(lbl.rectTransform, 8f, 6f);
            lbl.text = label;

            Button btn = btnGo.GetComponent<Button>();
            btn.targetGraphic = bg;
            DetailTab captured = tab;
            btn.onClick.AddListener(() => SwitchTab(captured));
            SfxController.AttachButtonSfx(btn);

            _verticalTabs.Add(new VerticalTabBinding
            {
                Tab = tab,
                Button = btn,
                Background = bg,
                Border = border,
                ActiveStripe = stripeImg,
                LabelText = lbl
            });
        }

        private void RefreshFormationGrid()
        {
            for (int slotIndex = GridSlotMapping.MinSlotIndex; slotIndex <= GridSlotMapping.MaxSlotIndex; slotIndex++)
            {
                if (!_gridCells.TryGetValue(slotIndex, out GridCellBinding cell) || cell == null)
                {
                    continue;
                }

                _placementBySlot.TryGetValue(slotIndex, out UnitPlacementInfo enemy);
                cell.BoundEnemy = enemy;

                if (enemy == null)
                {
                    cell.Button.interactable = false;
                    cell.PortraitImage.gameObject.SetActive(false);
                    cell.SlotTagText.text = $"<color=#64748B>#{slotIndex}</color>";
                    cell.NameText.text = "<color=#475569>空位</color>";
                    cell.MetaText.text = string.Empty;
                    cell.HpText.text = string.Empty;
                    cell.HpBarRoot.SetActive(false);
                    continue;
                }

                cell.Button.interactable = true;
                CharacterProfile profile = ResolveProfile(enemy);
                string roleShort = UnitSlotView.FormatRoleShortName(enemy.RoleType);
                string elementName = ElementTypeUtility.FormatDisplayName(enemy.Element);
                string elementHex = GetElementColorHex(enemy.Element);
                string starTag = RarityTierUtility.FormatLabel(enemy.Rarity);
                string bossPrefix = enemy.IsBoss ? "<color=#F59E0B><b>[BOSS]</b></color> " : string.Empty;

                Sprite cellAvatar = enemy.PortraitSprite != null
                    ? enemy.PortraitSprite
                    : CharacterPortraitLibrary.LoadAvatar(enemy.UnitId);
                if (cellAvatar != null)
                {
                    cell.PortraitImage.preserveAspect = true;
                    cell.PortraitImage.sprite = cellAvatar;
                    cell.PortraitImage.gameObject.SetActive(true);
                }
                else
                {
                    cell.PortraitImage.sprite = null;
                    cell.PortraitImage.gameObject.SetActive(false);
                }

                cell.SlotTagText.text = $"{bossPrefix}<color=#94A3B8>#{slotIndex}</color>  <color=#F59E0B>{starTag}</color>";
                cell.NameText.text = enemy.IsAlive
                    ? $"<b>{profile.DisplayName}</b>"
                    : $"<color=#64748B><s>{profile.DisplayName}</s> (阵亡)</color>";
                cell.MetaText.text = $"{roleShort} · <color={elementHex}>{elementName}</color>";
                cell.HpText.text = enemy.CurrentShield > 0
                    ? $"HP {enemy.CurrentHp}/{enemy.MaxHp} <color=#38BDF8>+{enemy.CurrentShield}</color>"
                    : $"HP {enemy.CurrentHp}/{enemy.MaxHp}";

                cell.HpBarRoot.SetActive(true);
                float ratio = enemy.MaxHp > 0 ? Mathf.Clamp01((float)enemy.CurrentHp / enemy.MaxHp) : 0f;
                cell.HpBarFill.anchorMax = new Vector2(enemy.IsAlive ? Mathf.Max(0.04f, ratio) : 0f, 1f);
            }

            RefreshFormationGridSelectionVisuals();
        }

        private void RefreshFormationGridSelectionVisuals()
        {
            foreach (KeyValuePair<int, GridCellBinding> entry in _gridCells)
            {
                GridCellBinding cell = entry.Value;
                if (cell == null)
                {
                    continue;
                }

                UnitPlacementInfo enemy = cell.BoundEnemy;
                if (enemy == null)
                {
                    cell.Background.color = EnemyEmptyFill;
                    cell.Border.effectColor = EnemyEmptyBorder;
                    cell.Border.effectDistance = new Vector2(1.2f, -1.2f);
                    cell.AccentBar.color = EnemyEmptyBorder;
                    continue;
                }

                bool selected = StringComparer.Ordinal.Equals(enemy.UnitId, _selectedUnitId);
                if (selected)
                {
                    cell.Background.color = EnemySelectedFill;
                    cell.Border.effectColor = EnemyAmberAccent;
                    cell.Border.effectDistance = new Vector2(2.6f, -2.6f);
                    cell.AccentBar.color = EnemyAmberAccent;
                }
                else
                {
                    cell.Background.color = enemy.IsBoss ? EnemyBossFill : EnemyOccupiedFill;
                    cell.Border.effectColor = enemy.IsBoss
                        ? new Color(EnemyCrimsonAccent.r, EnemyCrimsonAccent.g, EnemyCrimsonAccent.b, 0.75f)
                        : new Color(EnemyOrangeAccent.r, EnemyOrangeAccent.g, EnemyOrangeAccent.b, 0.45f);
                    cell.Border.effectDistance = new Vector2(1.5f, -1.5f);
                    cell.AccentBar.color = enemy.IsBoss ? EnemyCrimsonAccent : EnemyOrangeAccent;
                }
            }
        }

        private void RefreshVerticalTabVisuals()
        {
            for (int i = 0; i < _verticalTabs.Count; i++)
            {
                VerticalTabBinding tab = _verticalTabs[i];
                if (tab == null)
                {
                    continue;
                }

                bool active = tab.Tab == _currentTab;
                if (tab.Background != null)
                {
                    tab.Background.color = active ? EnemySelectedFill : TacticalUiTheme.InsetBg;
                }

                if (tab.Border != null)
                {
                    tab.Border.effectColor = active ? EnemyOrangeAccent : TacticalUiTheme.SlateBorder;
                }

                if (tab.ActiveStripe != null)
                {
                    tab.ActiveStripe.gameObject.SetActive(active);
                }

                if (tab.LabelText != null)
                {
                    tab.LabelText.color = active ? TacticalUiTheme.TextPrimary : TacticalUiTheme.TextMuted;
                }
            }
        }

        private void RenderSelectedEnemyDetail()
        {
            UnitPlacementInfo enemy = FindEnemyById(_selectedUnitId);
            if (enemy == null)
            {
                RenderEmptyDetail();
                return;
            }

            CharacterProfile profile = ResolveProfile(enemy);
            string roleName = UnitSlotView.FormatRoleShortName(enemy.RoleType);
            string elementName = ElementTypeUtility.FormatDisplayName(enemy.Element);
            string elementHex = GetElementColorHex(enemy.Element);
            string rowLabel = FormatDepthRowLabel(enemy.SlotIndex);

            // 顶部核心指标条
            if (_topEnemyNameText != null)
            {
                string bossTag = enemy.IsBoss ? "<color=#F59E0B>[BOSS]</color> " : string.Empty;
                _topEnemyNameText.text = $"{bossTag}<b>{profile.DisplayName}</b>";
            }

            if (_topMetaBadgesText != null)
            {
                string statusTag = enemy.IsAlive ? "<color=#34D399>作战中</color>" : "<color=#94A3B8>已击破</color>";
                _topMetaBadgesText.text =
                    $"<color=#F97316>[{roleName}]</color>  |  <color={elementHex}>[{elementName}]</color>  |  "
                    + $"<color=#F59E0B>{RarityTierUtility.FormatLabel(enemy.Rarity)}</color>  |  {rowLabel} #{enemy.SlotIndex}  |  {statusTag}";
            }

            if (_topStarLawBadgeText != null)
            {
                string starLawRaw = $"【星律】上限  <b>{enemy.MaxUltimatePoints}</b> 格\n<size=13><color=#CBD5E1>悬停查看规则</color></size>";
                _topStarLawBadgeText.text = FormatKeywordRichText(starLawRaw, _keywordParser);
            }

            // 1. 信息页签
            RenderInfoTab(enemy, profile, roleName, rowLabel);

            // 2. 基础属性页签
            RenderBaseStatsTab(enemy);

            // 3. 特殊属性页签
            RenderSpecialStatsTab(enemy, profile);

            // 4. 资讯页签
            RenderDossierTab(enemy, profile, roleName, elementName, rowLabel);

            // 5. 底部 3 个技能槽
            RenderBottomSkillSlots(enemy, profile);
        }

        private void RenderEmptyDetail()
        {
            if (_topEnemyNameText != null)
            {
                _topEnemyNameText.text = "<color=#94A3B8>暂无在阵敌军</color>";
            }

            if (_topMetaBadgesText != null)
            {
                _topMetaBadgesText.text = string.Empty;
            }

            if (_topStarLawBadgeText != null)
            {
                _topStarLawBadgeText.text = string.Empty;
            }

            if (_infoPositioningText != null)
            {
                _infoPositioningText.text = "当前关卡暂无可查看的敌方单位。";
            }

            ClearInfoCustomKeywordCards();
        }
    }
}
